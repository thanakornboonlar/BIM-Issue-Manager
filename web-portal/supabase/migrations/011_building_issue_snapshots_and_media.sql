BEGIN;
-- Projection is indexed by the workspace identities, while transport keeps its text IDs.
CREATE UNIQUE INDEX IF NOT EXISTS idx_buildings_project_id_id ON public.buildings (project_id, id);

CREATE TABLE IF NOT EXISTS public.cloud_building_issue_snapshots (
  project_id uuid NOT NULL,
  building_id uuid NOT NULL,
  revision bigint NOT NULL DEFAULT 1,
  package_cursor bigint NOT NULL DEFAULT 0,
  watermark_package_id text NOT NULL DEFAULT '',
  watermark_created_utc timestamptz,
  issues_json jsonb NOT NULL DEFAULT '[]',
  tombstones_json jsonb NOT NULL DEFAULT '[]',
  team_members_json jsonb NOT NULL DEFAULT '[]',
  last_sync_json jsonb,
  issue_summary_json jsonb NOT NULL DEFAULT '{}',
  updated_at_utc timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (project_id, building_id),
  FOREIGN KEY (project_id, building_id) REFERENCES public.buildings (project_id, id) ON DELETE CASCADE
);

ALTER TABLE public.cloud_building_issue_snapshots ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON public.cloud_building_issue_snapshots FROM anon, authenticated;
GRANT SELECT ON public.cloud_building_issue_snapshots TO authenticated;
GRANT ALL ON public.cloud_building_issue_snapshots TO service_role;
DROP POLICY IF EXISTS project_members_read_issue_snapshots ON public.cloud_building_issue_snapshots;
CREATE POLICY project_members_read_issue_snapshots ON public.cloud_building_issue_snapshots
  FOR SELECT TO authenticated USING (
    public.fn_user_has_project_access(project_id)
    AND COALESCE(auth.jwt() -> 'app_metadata' -> 'bim_account_suspended', 'false'::jsonb) <> 'true'::jsonb
  );

ALTER TABLE public.cloud_sync_packages ADD COLUMN IF NOT EXISTS is_full_snapshot boolean NOT NULL DEFAULT false;
ALTER TABLE public.cloud_sync_packages ADD COLUMN IF NOT EXISTS projection_cursor bigint;
CREATE SEQUENCE IF NOT EXISTS public.cloud_sync_projection_cursor;

-- Assign historical rows in replay order. Keep the write lock until the trigger is installed.
LOCK TABLE public.cloud_sync_packages IN SHARE ROW EXCLUSIVE MODE;
SELECT setval('public.cloud_sync_projection_cursor',
  GREATEST((SELECT COALESCE(max(projection_cursor), 0) FROM public.cloud_sync_packages),
    (SELECT last_value FROM public.cloud_sync_projection_cursor)), true);
WITH historical AS MATERIALIZED (
  SELECT package_id, nextval('public.cloud_sync_projection_cursor') AS cursor
  FROM (SELECT package_id FROM public.cloud_sync_packages WHERE projection_cursor IS NULL
        ORDER BY created_at_utc, package_id) AS ordered
)
UPDATE public.cloud_sync_packages p SET projection_cursor = historical.cursor
  FROM historical WHERE p.package_id = historical.package_id;

CREATE OR REPLACE FUNCTION public.fn_order_cloud_sync_projection()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = '' AS $$
BEGIN
  IF TG_OP = 'UPDATE' AND (OLD.project_id, OLD.building_id) IS DISTINCT FROM (NEW.project_id, NEW.building_id) THEN
    RAISE EXCEPTION 'Cannot move a Cloud Sync package to another workspace';
  END IF;
  -- Per building, allocate after the previous writer has committed or rolled back.
  PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(
    NEW.project_id || '/' || NEW.building_id, 0));
  NEW.projection_cursor := pg_catalog.nextval('public.cloud_sync_projection_cursor');
  RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS cloud_sync_projection_order ON public.cloud_sync_packages;
CREATE TRIGGER cloud_sync_projection_order BEFORE INSERT OR UPDATE ON public.cloud_sync_packages
  FOR EACH ROW EXECUTE FUNCTION public.fn_order_cloud_sync_projection();
ALTER TABLE public.cloud_sync_packages ALTER COLUMN projection_cursor SET NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS idx_cloud_sync_package_projection
  ON public.cloud_sync_packages (project_id, building_id, projection_cursor);

-- CAS prevents competing projectors from losing updates. Publish the Hub summary atomically.
CREATE OR REPLACE FUNCTION public.fn_commit_building_issue_snapshot(expected_revision bigint, payload jsonb)
RETURNS boolean LANGUAGE plpgsql SET search_path = '' AS $$
DECLARE
  snapshot public.cloud_building_issue_snapshots;
BEGIN
  snapshot := pg_catalog.jsonb_populate_record(NULL::public.cloud_building_issue_snapshots, payload);
  INSERT INTO public.cloud_building_issue_snapshots AS current_snapshot
  SELECT snapshot.*
  ON CONFLICT (project_id, building_id) DO UPDATE SET
    revision = EXCLUDED.revision, package_cursor = EXCLUDED.package_cursor,
    watermark_package_id = EXCLUDED.watermark_package_id,
    watermark_created_utc = EXCLUDED.watermark_created_utc,
    issues_json = EXCLUDED.issues_json, tombstones_json = EXCLUDED.tombstones_json,
    team_members_json = EXCLUDED.team_members_json, last_sync_json = EXCLUDED.last_sync_json,
    issue_summary_json = EXCLUDED.issue_summary_json, updated_at_utc = EXCLUDED.updated_at_utc
  WHERE current_snapshot.revision = expected_revision
    AND current_snapshot.package_cursor <= EXCLUDED.package_cursor;
  IF NOT FOUND THEN RETURN false; END IF;

  IF snapshot.watermark_package_id <> '' THEN
    UPDATE public.buildings
      SET setup_state_json = COALESCE(setup_state_json, '{}'::jsonb)
        || pg_catalog.jsonb_build_object('issueSummary', snapshot.issue_summary_json)
      WHERE project_id = snapshot.project_id AND id = snapshot.building_id;
  END IF;
  RETURN true;
END $$;
REVOKE ALL ON FUNCTION public.fn_commit_building_issue_snapshot(bigint, jsonb) FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.fn_commit_building_issue_snapshot(bigint, jsonb) TO service_role;
COMMIT;
