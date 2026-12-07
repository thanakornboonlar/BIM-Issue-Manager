-- 016_rls_and_suspend_hardening.sql
-- Hardens Supabase Row Level Security across multi-tenant tables, restores Super Admin access
-- in fn_user_has_project_access, enforces global account suspension inside RLS, locks down
-- server-only Cloud Sync and legacy Migration 001 tables, and restricts project deletion to Super Admins.

BEGIN;

-- 1. Harden fn_is_super_admin() and fn_user_has_project_access()
CREATE OR REPLACE FUNCTION public.fn_is_super_admin()
RETURNS BOOLEAN
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = ''
AS $$
BEGIN
  IF COALESCE(auth.jwt() -> 'app_metadata' -> 'bim_account_suspended', 'false'::jsonb) = 'true'::jsonb THEN
    RETURN FALSE;
  END IF;

  IF lower(COALESCE(auth.jwt() ->> 'email', '')) IN (
    'thanakorn.boonlar@gmail.com',
    'bol1.2@hotmail.com',
    'thanakbo@cn-thai.co.th'
  ) THEN
    RETURN TRUE;
  END IF;

  RETURN EXISTS (
    SELECT 1
    FROM public.app_admins aa
    WHERE (auth.uid() IS NOT NULL AND aa.user_id = auth.uid())
       OR (auth.jwt() ->> 'email' IS NOT NULL AND lower(aa.email) = lower(auth.jwt() ->> 'email'))
  );
END;
$$;

CREATE OR REPLACE FUNCTION public.fn_user_has_project_access(
  target_project UUID,
  allowed_roles  TEXT[] DEFAULT ARRAY['TeamAdmin', 'Assignee', 'Watcher']
)
RETURNS BOOLEAN
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = ''
AS $$
BEGIN
  IF COALESCE(auth.jwt() -> 'app_metadata' -> 'bim_account_suspended', 'false'::jsonb) = 'true'::jsonb THEN
    RETURN FALSE;
  END IF;

  IF public.fn_is_super_admin() THEN
    RETURN TRUE;
  END IF;

  RETURN EXISTS (
    SELECT 1
    FROM public.project_members pm
    WHERE pm.project_id = target_project
      AND pm.role = ANY(allowed_roles)
      AND COALESCE(pm.is_suspended, FALSE) = FALSE
      AND (
        (auth.uid() IS NOT NULL AND pm.user_id = auth.uid())
        OR (auth.jwt() ->> 'email' IS NOT NULL AND lower(pm.email) = lower(auth.jwt() ->> 'email'))
      )
  );
END;
$$;

-- 2. Lock down server-only Cloud Sync & Model tables (service_role only) and trim unused Realtime publications
DROP POLICY IF EXISTS "cloud_sync_tokens_read" ON public.cloud_sync_tokens;
DROP POLICY IF EXISTS "cloud_sync_packages_read" ON public.cloud_sync_packages;
DROP POLICY IF EXISTS "cloud_sync_logs_read" ON public.cloud_sync_logs;
DROP POLICY IF EXISTS "cloud_building_models_read" ON public.cloud_building_models;

DO $$
DECLARE
  server_only_table TEXT;
BEGIN
  FOREACH server_only_table IN ARRAY ARRAY[
    'cloud_sync_tokens',
    'cloud_sync_packages',
    'cloud_sync_logs',
    'cloud_building_models'
  ] LOOP
    IF EXISTS (
      SELECT 1 FROM information_schema.tables
      WHERE table_schema = 'public' AND table_name = server_only_table
    ) THEN
      EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', server_only_table);
      EXECUTE format('REVOKE ALL ON public.%I FROM anon, authenticated', server_only_table);
      EXECUTE format('GRANT ALL ON public.%I TO service_role', server_only_table);
    END IF;
  END LOOP;
END $$;

DO $$
DECLARE
  pub_table TEXT;
BEGIN
  IF EXISTS (SELECT 1 FROM pg_publication WHERE pubname = 'supabase_realtime') THEN
    FOREACH pub_table IN ARRAY ARRAY['cloud_sync_packages', 'cloud_sync_logs', 'cloud_building_models'] LOOP
      IF EXISTS (
        SELECT 1 FROM pg_publication_tables
        WHERE pubname = 'supabase_realtime' AND schemaname = 'public' AND tablename = pub_table
      ) THEN
        EXECUTE format('ALTER PUBLICATION supabase_realtime DROP TABLE public.%I', pub_table);
      END IF;
    END LOOP;
  END IF;
END $$;

-- 3. Drop cross-tenant UPDATE policy on public.issues and enforce project-scoped WITH CHECK
DO $$
BEGIN
  IF EXISTS (
    SELECT 1 FROM information_schema.tables
    WHERE table_schema = 'public' AND table_name = 'issues'
  ) THEN
    EXECUTE 'DROP POLICY IF EXISTS "issues_assignee_or_member_update" ON public.issues';
    EXECUTE 'DROP POLICY IF EXISTS p_issues_write ON public.issues';
    EXECUTE $policy$
      CREATE POLICY p_issues_write ON public.issues
        FOR ALL TO authenticated
        USING (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin', 'Assignee']))
        WITH CHECK (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin', 'Assignee']))
    $policy$;
  END IF;
END $$;

-- 4. Enable RLS & revoke direct anon/authenticated privileges on all 12 unprotected Migration 001 tables
DO $$
DECLARE
  legacy_table TEXT;
BEGIN
  FOREACH legacy_table IN ARRAY ARRAY[
    'issue_images',
    'issue_comments',
    'issue_history',
    'issue_history_changes',
    'issue_attachments',
    'custom_field_definitions',
    'issue_custom_field_values',
    'deleted_issue_tombstones',
    'clash_test_snapshots',
    'role_presets',
    'team_members',
    'sync_packages'
  ] LOOP
    IF EXISTS (
      SELECT 1 FROM information_schema.tables
      WHERE table_schema = 'public' AND table_name = legacy_table
    ) THEN
      EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', legacy_table);
      EXECUTE format('REVOKE ALL ON public.%I FROM anon, authenticated', legacy_table);
      EXECUTE format('GRANT ALL ON public.%I TO service_role', legacy_table);
    END IF;
  END LOOP;
END $$;

-- Prevent future public tables/sequences from automatically inheriting anon/authenticated DML grants
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM anon, authenticated;

-- 5. Restrict project DELETE strictly to Super Admins and enforce WITH CHECK on admin write policies
DROP POLICY IF EXISTS p_projects_admin_write ON public.projects;
DROP POLICY IF EXISTS p_projects_admin_update ON public.projects;
DROP POLICY IF EXISTS p_projects_super_admin_delete ON public.projects;

CREATE POLICY p_projects_admin_update ON public.projects
  FOR UPDATE TO authenticated
  USING (public.fn_user_has_project_access(id, ARRAY['TeamAdmin']))
  WITH CHECK (public.fn_user_has_project_access(id, ARRAY['TeamAdmin']));

CREATE POLICY p_projects_super_admin_delete ON public.projects
  FOR DELETE TO authenticated
  USING (public.fn_is_super_admin());

DROP POLICY IF EXISTS p_buildings_admin_write ON public.buildings;
CREATE POLICY p_buildings_admin_write ON public.buildings
  FOR ALL TO authenticated
  USING (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']))
  WITH CHECK (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_project_members_admin_write ON public.project_members;
CREATE POLICY p_project_members_admin_write ON public.project_members
  FOR ALL TO authenticated
  USING (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']))
  WITH CHECK (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_share_links_admin ON public.project_share_links;
CREATE POLICY p_share_links_admin ON public.project_share_links
  FOR ALL TO authenticated
  USING (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']))
  WITH CHECK (public.fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

COMMIT;
