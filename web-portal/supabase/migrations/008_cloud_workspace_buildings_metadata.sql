-- 008_cloud_workspace_buildings_metadata.sql
-- Migrates Web Portal project & building workspace metadata to 100% Supabase Cloud storage
-- (removing dependency on IndexedDB local-db).

ALTER TABLE IF EXISTS public.projects
    ADD COLUMN IF NOT EXISTS team_members_json JSONB NOT NULL DEFAULT '[]'::jsonb;

ALTER TABLE IF EXISTS public.buildings
    ADD COLUMN IF NOT EXISTS setup_state_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    ADD COLUMN IF NOT EXISTS origin_offset_json JSONB NOT NULL DEFAULT '{"x":0,"y":0,"z":0,"rotDeg":0}'::jsonb,
    ADD COLUMN IF NOT EXISTS ifc_grid_axes_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    ADD COLUMN IF NOT EXISTS ifc_storeys_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    ADD COLUMN IF NOT EXISTS ifc_bounds_json JSONB,
    ADD COLUMN IF NOT EXISTS ifc_mesh_count INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS ifc_unit_label TEXT NOT NULL DEFAULT '';

-- Ensure authenticated & service_role have schema/table grants for workspace persistence
GRANT USAGE ON SCHEMA public TO anon, authenticated, service_role;
GRANT ALL PRIVILEGES ON TABLE public.projects, public.buildings, public.project_members TO service_role;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.projects, public.buildings, public.project_members TO authenticated;
