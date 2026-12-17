-- Migration 017: Lock down direct authenticated reads on raw issue snapshots & relational issue tables
-- (which contain Closed issues and unpublished Drafts), and publish only revision signals to Realtime.
BEGIN;

CREATE TABLE IF NOT EXISTS public.cloud_building_revision_signals (
  project_id uuid NOT NULL,
  building_id uuid NOT NULL,
  revision bigint NOT NULL DEFAULT 0,
  updated_at_utc timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (project_id, building_id),
  FOREIGN KEY (project_id, building_id) REFERENCES public.buildings (project_id, id) ON DELETE CASCADE
);

ALTER TABLE public.cloud_building_revision_signals ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON public.cloud_building_revision_signals FROM anon, authenticated;
GRANT SELECT ON public.cloud_building_revision_signals TO authenticated;
GRANT ALL ON public.cloud_building_revision_signals TO service_role;

DROP POLICY IF EXISTS project_members_read_revision_signals ON public.cloud_building_revision_signals;
CREATE POLICY project_members_read_revision_signals ON public.cloud_building_revision_signals
  FOR SELECT TO authenticated USING (
    public.fn_user_has_project_access(project_id)
    AND COALESCE(auth.jwt() -> 'app_metadata' -> 'bim_account_suspended', 'false'::jsonb) <> 'true'::jsonb
  );

CREATE OR REPLACE FUNCTION public.fn_sync_building_revision_signal()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = '' AS $$
BEGIN
  INSERT INTO public.cloud_building_revision_signals (project_id, building_id, revision, updated_at_utc)
  VALUES (NEW.project_id, NEW.building_id, NEW.revision, NEW.updated_at_utc)
  ON CONFLICT (project_id, building_id) DO UPDATE SET
    revision = EXCLUDED.revision,
    updated_at_utc = EXCLUDED.updated_at_utc;
  RETURN NEW;
END $$;

REVOKE ALL ON FUNCTION public.fn_sync_building_revision_signal() FROM PUBLIC, anon, authenticated;

DROP TRIGGER IF EXISTS trg_sync_building_revision_signal ON public.cloud_building_issue_snapshots;
CREATE TRIGGER trg_sync_building_revision_signal
  AFTER INSERT OR UPDATE OF revision ON public.cloud_building_issue_snapshots
  FOR EACH ROW EXECUTE FUNCTION public.fn_sync_building_revision_signal();

INSERT INTO public.cloud_building_revision_signals (project_id, building_id, revision, updated_at_utc)
SELECT project_id, building_id, revision, updated_at_utc
FROM public.cloud_building_issue_snapshots
ON CONFLICT (project_id, building_id) DO UPDATE SET
  revision = EXCLUDED.revision,
  updated_at_utc = EXCLUDED.updated_at_utc;

-- Remove raw snapshot table from Realtime and subscribe clients to revision-only signals instead.
DO $$
BEGIN
  IF EXISTS (
    SELECT 1 FROM pg_catalog.pg_publication_tables
    WHERE pubname = 'supabase_realtime' AND schemaname = 'public' AND tablename = 'cloud_building_issue_snapshots'
  ) THEN
    ALTER PUBLICATION supabase_realtime DROP TABLE public.cloud_building_issue_snapshots;
  END IF;

  IF EXISTS (SELECT 1 FROM pg_catalog.pg_publication WHERE pubname = 'supabase_realtime')
    AND NOT EXISTS (
      SELECT 1 FROM pg_catalog.pg_publication_tables
      WHERE pubname = 'supabase_realtime' AND schemaname = 'public' AND tablename = 'cloud_building_revision_signals'
    )
  THEN
    ALTER PUBLICATION supabase_realtime ADD TABLE public.cloud_building_revision_signals;
  END IF;
END $$;

-- Revoke direct authenticated SELECT on raw unfiltered snapshot/issue tables (all API reads use service_role with RBAC filtering).
DROP POLICY IF EXISTS project_members_read_issue_snapshots ON public.cloud_building_issue_snapshots;
REVOKE ALL ON public.cloud_building_issue_snapshots FROM anon, authenticated;

DO $$
DECLARE table_name text;
BEGIN
  FOREACH table_name IN ARRAY ARRAY['cloud_issues', 'cloud_issue_timeline', 'cloud_issue_media'] LOOP
    EXECUTE format('DROP POLICY IF EXISTS project_members_read_issues ON public.%I', table_name);
    EXECUTE format('REVOKE ALL ON public.%I FROM anon, authenticated', table_name);
  END LOOP;
END $$;

COMMIT;
