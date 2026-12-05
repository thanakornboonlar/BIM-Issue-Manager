BEGIN;

CREATE TABLE IF NOT EXISTS public.cloud_issues (
  project_id uuid NOT NULL,
  building_id uuid NOT NULL,
  issue_id text NOT NULL,
  snapshot_revision bigint NOT NULL,
  display_id text NOT NULL,
  status text NOT NULL,
  updated_at_utc timestamptz,
  payload_json jsonb NOT NULL,
  PRIMARY KEY (project_id, building_id, issue_id),
  FOREIGN KEY (project_id, building_id) REFERENCES public.buildings (project_id, id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS idx_cloud_issues_status ON public.cloud_issues (project_id, building_id, status);
CREATE INDEX IF NOT EXISTS idx_cloud_issues_updated ON public.cloud_issues (project_id, building_id, updated_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_cloud_issues_display_id ON public.cloud_issues (project_id, building_id, display_id);

CREATE TABLE IF NOT EXISTS public.cloud_issue_timeline (
  project_id uuid NOT NULL,
  building_id uuid NOT NULL,
  issue_id text NOT NULL,
  position integer NOT NULL CHECK (position >= 0),
  entry_id text NOT NULL,
  payload_json jsonb NOT NULL,
  PRIMARY KEY (project_id, building_id, issue_id, position),
  FOREIGN KEY (project_id, building_id, issue_id)
    REFERENCES public.cloud_issues (project_id, building_id, issue_id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS public.cloud_issue_media (
  project_id uuid NOT NULL,
  building_id uuid NOT NULL,
  issue_id text NOT NULL,
  kind text NOT NULL CHECK (kind IN ('image', 'attachment')),
  position integer NOT NULL CHECK (position >= 0),
  media_id text NOT NULL,
  payload_json jsonb NOT NULL,
  PRIMARY KEY (project_id, building_id, issue_id, kind, position),
  FOREIGN KEY (project_id, building_id, issue_id)
    REFERENCES public.cloud_issues (project_id, building_id, issue_id) ON DELETE CASCADE
);

DO $$
DECLARE table_name text;
BEGIN
  FOREACH table_name IN ARRAY ARRAY['cloud_issues', 'cloud_issue_timeline', 'cloud_issue_media'] LOOP
    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', table_name);
    EXECUTE format('REVOKE ALL ON public.%I FROM anon, authenticated', table_name);
    EXECUTE format('GRANT SELECT ON public.%I TO authenticated', table_name);
    EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON public.%I TO service_role', table_name);
    EXECUTE format('DROP POLICY IF EXISTS project_members_read_issues ON public.%I', table_name);
    EXECUTE format($policy$
      CREATE POLICY project_members_read_issues ON public.%I FOR SELECT TO authenticated USING (
        public.fn_user_has_project_access(project_id)
        AND COALESCE(auth.jwt() -> 'app_metadata' -> 'bim_account_suspended', 'false'::jsonb) <> 'true'::jsonb
      )
    $policy$, table_name);
  END LOOP;
END $$;

-- The snapshot remains authoritative. The row lock makes validation and projection atomic.
CREATE OR REPLACE FUNCTION public.fn_sync_relational_cloud_issues(
  p_project_id uuid, p_building_id uuid, p_revision bigint,
  p_issues jsonb, p_timeline jsonb, p_media jsonb, p_tombstones jsonb
)
RETURNS boolean LANGUAGE plpgsql SET search_path = '' AS $$
DECLARE current_revision bigint;
BEGIN
  SELECT revision INTO current_revision FROM public.cloud_building_issue_snapshots
  WHERE project_id = p_project_id AND building_id = p_building_id FOR UPDATE;
  IF current_revision IS DISTINCT FROM p_revision THEN RETURN false; END IF;

  INSERT INTO public.cloud_issues AS target
    (project_id, building_id, issue_id, snapshot_revision, display_id, status, updated_at_utc, payload_json)
  SELECT p_project_id, p_building_id, row.issue_id, p_revision, row.display_id, row.status, row.updated_at_utc, row.payload_json
  FROM pg_catalog.jsonb_to_recordset(p_issues) AS row(issue_id text, display_id text, status text, updated_at_utc timestamptz, payload_json jsonb)
  ON CONFLICT (project_id, building_id, issue_id) DO UPDATE SET snapshot_revision = EXCLUDED.snapshot_revision,
    display_id = EXCLUDED.display_id, status = EXCLUDED.status,
    updated_at_utc = EXCLUDED.updated_at_utc, payload_json = EXCLUDED.payload_json;

  DELETE FROM public.cloud_issues AS target
  WHERE target.project_id = p_project_id AND target.building_id = p_building_id
    AND (target.snapshot_revision <> p_revision OR p_tombstones ? lower(target.issue_id));

  INSERT INTO public.cloud_issue_timeline AS target
    (project_id, building_id, issue_id, position, entry_id, payload_json)
  SELECT p_project_id, p_building_id, row.issue_id, row.position, row.entry_id, row.payload_json
  FROM pg_catalog.jsonb_to_recordset(p_timeline) AS row(issue_id text, position integer, entry_id text, payload_json jsonb)
  ON CONFLICT (project_id, building_id, issue_id, position) DO UPDATE SET
    entry_id = EXCLUDED.entry_id, payload_json = EXCLUDED.payload_json
  WHERE (target.entry_id, target.payload_json) IS DISTINCT FROM (EXCLUDED.entry_id, EXCLUDED.payload_json);

  DELETE FROM public.cloud_issue_timeline AS target
  WHERE target.project_id = p_project_id AND target.building_id = p_building_id
    AND NOT EXISTS (SELECT 1 FROM pg_catalog.jsonb_to_recordset(p_timeline) AS row(issue_id text, position integer)
      WHERE row.issue_id = target.issue_id AND row.position = target.position);

  INSERT INTO public.cloud_issue_media AS target
    (project_id, building_id, issue_id, kind, position, media_id, payload_json)
  SELECT p_project_id, p_building_id, row.issue_id, row.kind, row.position, row.media_id, row.payload_json
  FROM pg_catalog.jsonb_to_recordset(p_media) AS row(issue_id text, kind text, position integer, media_id text, payload_json jsonb)
  ON CONFLICT (project_id, building_id, issue_id, kind, position) DO UPDATE SET
    media_id = EXCLUDED.media_id, payload_json = EXCLUDED.payload_json
  WHERE (target.media_id, target.payload_json) IS DISTINCT FROM (EXCLUDED.media_id, EXCLUDED.payload_json);

  DELETE FROM public.cloud_issue_media AS target
  WHERE target.project_id = p_project_id AND target.building_id = p_building_id
    AND NOT EXISTS (SELECT 1 FROM pg_catalog.jsonb_to_recordset(p_media) AS row(issue_id text, kind text, position integer)
      WHERE row.issue_id = target.issue_id AND row.kind = target.kind AND row.position = target.position);
  RETURN true;
END $$;

REVOKE ALL ON FUNCTION public.fn_sync_relational_cloud_issues(uuid, uuid, bigint, jsonb, jsonb, jsonb, jsonb)
  FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.fn_sync_relational_cloud_issues(uuid, uuid, bigint, jsonb, jsonb, jsonb, jsonb)
  TO service_role;

DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_catalog.pg_publication WHERE pubname = 'supabase_realtime')
    AND NOT EXISTS (
      SELECT 1 FROM pg_catalog.pg_publication_tables
      WHERE pubname = 'supabase_realtime' AND schemaname = 'public' AND tablename = 'cloud_building_issue_snapshots'
    )
  THEN
    ALTER PUBLICATION supabase_realtime ADD TABLE public.cloud_building_issue_snapshots;
  END IF;
END $$;
COMMIT;
