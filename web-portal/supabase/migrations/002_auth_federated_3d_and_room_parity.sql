-- Unified BIM Platform Migration 002
-- Production Hardening: Hybrid Supabase Auth + RLS + Guest Share Links + Federated Multi-File 3D Models + Cache Busting

-- 1. Floor Revisioning (BIM-Room-Clash-Planner v3.2.0 Optimistic Lock Parity)
ALTER TABLE floors
    ADD COLUMN IF NOT EXISTS revision INTEGER NOT NULL DEFAULT 1;

-- 2. Federated Multi-File 3D Models (.ifc / .frag / .bimfrag) + Revision & Cache Busting
ALTER TABLE bim_models
    ADD COLUMN IF NOT EXISTS floor_id           UUID REFERENCES floors(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS discipline         TEXT NOT NULL DEFAULT 'FEDERATED',
    ADD COLUMN IF NOT EXISTS element_index_ref  TEXT NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS file_hash          TEXT NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS file_size_bytes    BIGINT NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS version_tag        TEXT NOT NULL DEFAULT 'V1',
    ADD COLUMN IF NOT EXISTS is_active          BOOLEAN NOT NULL DEFAULT TRUE;

CREATE INDEX IF NOT EXISTS idx_bim_models_project_floor
    ON bim_models (project_id, floor_id, is_active);

-- 3. Hybrid Supabase Auth: Project Members linked to team_directory.json
CREATE TABLE IF NOT EXISTS project_members (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id      UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    user_id         UUID,
    email           TEXT NOT NULL,
    team_member_id  UUID REFERENCES team_members(id) ON DELETE SET NULL,
    role            TEXT NOT NULL DEFAULT 'Assignee'
                        CHECK (role IN ('TeamAdmin', 'Assignee', 'Watcher')),
    created_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (project_id, email)
);

CREATE INDEX IF NOT EXISTS idx_project_members_user
    ON project_members (user_id, project_id);

-- 4. Read-Only Guest Share Links (?mode=view&token=...)
CREATE TABLE IF NOT EXISTS project_share_links (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id      UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_id     UUID REFERENCES buildings(id) ON DELETE CASCADE,
    floor_id        UUID REFERENCES floors(id) ON DELETE CASCADE,
    token           TEXT NOT NULL UNIQUE,
    label           TEXT NOT NULL DEFAULT '',
    passcode_hash   TEXT NOT NULL DEFAULT '',
    is_active       BOOLEAN NOT NULL DEFAULT TRUE,
    expires_at_utc  TIMESTAMPTZ,
    created_by      TEXT NOT NULL DEFAULT '',
    created_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- 5. Project Access Helper Function for Row Level Security
CREATE OR REPLACE FUNCTION fn_user_has_project_access(
    target_project UUID,
    allowed_roles  TEXT[] DEFAULT ARRAY['TeamAdmin', 'Assignee', 'Watcher']
)
RETURNS BOOLEAN AS $$
BEGIN
    RETURN EXISTS (
        SELECT 1
        FROM project_members pm
        WHERE pm.project_id = target_project
          AND pm.role = ANY(allowed_roles)
          AND (
              (auth.uid() IS NOT NULL AND pm.user_id = auth.uid())
              OR (auth.jwt() ->> 'email' IS NOT NULL AND lower(pm.email) = lower(auth.jwt() ->> 'email'))
          )
    );
END;
$$ LANGUAGE plpgsql STABLE SECURITY DEFINER;

-- 6. Enable Row Level Security (RLS) across Multi-Project Workspace Tables
ALTER TABLE projects             ENABLE ROW LEVEL SECURITY;
ALTER TABLE buildings            ENABLE ROW LEVEL SECURITY;
ALTER TABLE floors               ENABLE ROW LEVEL SECURITY;
ALTER TABLE rooms                ENABLE ROW LEVEL SECURITY;
ALTER TABLE bim_models           ENABLE ROW LEVEL SECURITY;
ALTER TABLE issues               ENABLE ROW LEVEL SECURITY;
ALTER TABLE project_members      ENABLE ROW LEVEL SECURITY;
ALTER TABLE project_share_links  ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS p_projects_select ON projects;
CREATE POLICY p_projects_select ON projects
    FOR SELECT USING (fn_user_has_project_access(id));

DROP POLICY IF EXISTS p_projects_admin_write ON projects;
CREATE POLICY p_projects_admin_write ON projects
    FOR ALL USING (fn_user_has_project_access(id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_buildings_select ON buildings;
CREATE POLICY p_buildings_select ON buildings
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_buildings_admin_write ON buildings;
CREATE POLICY p_buildings_admin_write ON buildings
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_floors_select ON floors;
CREATE POLICY p_floors_select ON floors
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_floors_write ON floors;
CREATE POLICY p_floors_write ON floors
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin', 'Assignee']));

DROP POLICY IF EXISTS p_rooms_select ON rooms;
CREATE POLICY p_rooms_select ON rooms
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_rooms_write ON rooms;
CREATE POLICY p_rooms_write ON rooms
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin', 'Assignee']));

DROP POLICY IF EXISTS p_bim_models_select ON bim_models;
CREATE POLICY p_bim_models_select ON bim_models
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_bim_models_admin_write ON bim_models;
CREATE POLICY p_bim_models_admin_write ON bim_models
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_issues_select ON issues;
CREATE POLICY p_issues_select ON issues
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_issues_write ON issues;
CREATE POLICY p_issues_write ON issues
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin', 'Assignee']));

DROP POLICY IF EXISTS p_project_members_select ON project_members;
CREATE POLICY p_project_members_select ON project_members
    FOR SELECT USING (fn_user_has_project_access(project_id));

DROP POLICY IF EXISTS p_project_members_admin_write ON project_members;
CREATE POLICY p_project_members_admin_write ON project_members
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));

DROP POLICY IF EXISTS p_share_links_admin ON project_share_links;
CREATE POLICY p_share_links_admin ON project_share_links
    FOR ALL USING (fn_user_has_project_access(project_id, ARRAY['TeamAdmin']));
