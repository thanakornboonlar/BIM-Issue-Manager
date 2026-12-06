BEGIN;

DO $$
DECLARE
  add_position boolean := NOT EXISTS (
    SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
      AND table_name = 'project_members' AND column_name = 'directory_role');
  add_department boolean := NOT EXISTS (
    SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
      AND table_name = 'project_members' AND column_name = 'department');
  add_discipline boolean := NOT EXISTS (
    SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
      AND table_name = 'project_members' AND column_name = 'discipline_code');
  add_rules boolean := NOT EXISTS (
    SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
      AND table_name = 'projects' AND column_name = 'clash_auto_assign_rules_json');
BEGIN
  ALTER TABLE public.project_members
    ADD COLUMN IF NOT EXISTS directory_role text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS department text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS discipline_code text NOT NULL DEFAULT '';

  ALTER TABLE public.projects
    ADD COLUMN IF NOT EXISTS role_presets_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    ADD COLUMN IF NOT EXISTS clash_auto_assign_rules_json jsonb NOT NULL DEFAULT '[]'::jsonb;

  -- Seed fields only when they are introduced. Re-running the migration preserves edits and clears.
  IF add_position OR add_department OR add_discipline THEN
    WITH legacy AS (
      SELECT DISTINCT ON (project.id, lower(btrim(entry->>'email')))
        project.id, lower(btrim(entry->>'email')) AS email, entry AS metadata
      FROM public.projects AS project
      CROSS JOIN LATERAL jsonb_array_elements(
        CASE WHEN jsonb_typeof(project.team_members_json) = 'array' THEN project.team_members_json ELSE '[]'::jsonb END
      ) WITH ORDINALITY AS roster(entry, ordering)
      WHERE btrim(entry->>'email') <> ''
      ORDER BY project.id, lower(btrim(entry->>'email')), ordering
    )
    UPDATE public.project_members AS member
    SET directory_role = CASE WHEN add_position THEN COALESCE(btrim(legacy.metadata->>'role'), '') ELSE member.directory_role END,
        department = CASE WHEN add_department THEN COALESCE(btrim(legacy.metadata->>'department'), '') ELSE member.department END,
        discipline_code = CASE WHEN add_discipline THEN COALESCE(upper(btrim(legacy.metadata->>'disciplineCode')), '') ELSE member.discipline_code END
    FROM legacy
    WHERE member.project_id = legacy.id AND lower(btrim(member.email)) = legacy.email AND NOT member.is_suspended;
  END IF;

  IF add_rules THEN
    WITH latest AS (
      SELECT DISTINCT ON (project_id) project_id, last_sync_json->'clashAutoAssignRules' AS rules
      FROM public.cloud_building_issue_snapshots
      WHERE jsonb_typeof(last_sync_json->'clashAutoAssignRules') = 'array'
      ORDER BY project_id, watermark_created_utc DESC NULLS LAST, updated_at_utc DESC, building_id
    )
    UPDATE public.projects AS project
    SET clash_auto_assign_rules_json = latest.rules
    FROM latest WHERE project.id = latest.project_id;
  END IF;
END $$;

CREATE OR REPLACE FUNCTION public.fn_update_cloud_team_directory(
  p_project_id uuid, p_members jsonb, p_presets jsonb DEFAULT NULL, p_rules jsonb DEFAULT NULL
) RETURNS boolean LANGUAGE plpgsql SET search_path = '' AS $$
BEGIN
  PERFORM 1 FROM public.projects WHERE id = p_project_id FOR UPDATE;
  IF NOT FOUND THEN RETURN false; END IF;

  UPDATE public.project_members AS member
  SET display_name = COALESCE(change->>'displayName', member.display_name),
      directory_role = COALESCE(change->>'directoryRole', member.directory_role),
      department = COALESCE(change->>'department', member.department),
      discipline_code = COALESCE(change->>'disciplineCode', member.discipline_code)
  FROM pg_catalog.jsonb_array_elements(p_members) AS change
  WHERE member.project_id = p_project_id AND NOT member.is_suspended
    AND lower(member.email) = lower(change->>'email');

  IF p_presets IS NOT NULL OR p_rules IS NOT NULL THEN
    UPDATE public.projects
    SET role_presets_json = COALESCE(p_presets, role_presets_json),
        clash_auto_assign_rules_json = COALESCE(p_rules, clash_auto_assign_rules_json)
    WHERE id = p_project_id;
  END IF;
  RETURN true;
END $$;
REVOKE ALL ON FUNCTION public.fn_update_cloud_team_directory(uuid, jsonb, jsonb, jsonb) FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.fn_update_cloud_team_directory(uuid, jsonb, jsonb, jsonb) TO service_role;
COMMIT;
