-- Unified BIM Platform Migration 003
-- Option A: Global Super Admin (app_admins) + OAuth First-Login Auto-Binding + Last-Admin Lockout Guard

-- 1. Global Super Admin table (only Super Admins may create/delete Projects or appoint other Super Admins)
CREATE TABLE IF NOT EXISTS app_admins (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    email           TEXT NOT NULL UNIQUE,
    user_id         UUID,
    display_name    TEXT NOT NULL DEFAULT '',
    notes           TEXT NOT NULL DEFAULT '',
    created_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_app_admins_email_lower
    ON app_admins (lower(email));

CREATE INDEX IF NOT EXISTS idx_project_members_email_lower
    ON project_members (lower(email), project_id);

-- 2. Super Admin check helper for RLS
CREATE OR REPLACE FUNCTION fn_is_super_admin()
RETURNS BOOLEAN AS $$
BEGIN
    RETURN EXISTS (
        SELECT 1
        FROM app_admins aa
        WHERE (auth.uid() IS NOT NULL AND aa.user_id = auth.uid())
           OR (auth.jwt() ->> 'email' IS NOT NULL AND lower(aa.email) = lower(auth.jwt() ->> 'email'))
    );
END;
$$ LANGUAGE plpgsql STABLE SECURITY DEFINER;

-- 3. Update project access helper so Super Admins automatically have full access across projects
CREATE OR REPLACE FUNCTION fn_user_has_project_access(
    target_project UUID,
    allowed_roles  TEXT[] DEFAULT ARRAY['TeamAdmin', 'Assignee', 'Watcher']
)
RETURNS BOOLEAN AS $$
BEGIN
    IF fn_is_super_admin() THEN
        RETURN TRUE;
    END IF;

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

-- 4. RLS on app_admins & strict Project creation (Option A)
ALTER TABLE app_admins ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS p_app_admins_super_select ON app_admins;
CREATE POLICY p_app_admins_super_select ON app_admins
    FOR SELECT USING (fn_is_super_admin());

DROP POLICY IF EXISTS p_app_admins_super_write ON app_admins;
CREATE POLICY p_app_admins_super_write ON app_admins
    FOR ALL USING (fn_is_super_admin());

DROP POLICY IF EXISTS p_projects_super_admin_insert ON projects;
CREATE POLICY p_projects_super_admin_insert ON projects
    FOR INSERT WITH CHECK (fn_is_super_admin());

-- 5. Claim matching memberships immediately after Google / Microsoft OAuth sign-in
CREATE OR REPLACE FUNCTION fn_claim_my_memberships()
RETURNS JSONB AS $$
DECLARE
    jwt_email TEXT;
    uid UUID;
    bound_admins INTEGER := 0;
    bound_members INTEGER := 0;
BEGIN
    uid := auth.uid();
    jwt_email := lower(COALESCE(auth.jwt() ->> 'email', ''));
    IF uid IS NULL OR jwt_email = '' THEN
        RETURN jsonb_build_object('boundAdmins', 0, 'boundMembers', 0);
    END IF;

    UPDATE app_admins
    SET user_id = uid
    WHERE lower(email) = jwt_email
      AND (user_id IS NULL OR user_id = uid);
    GET DIAGNOSTICS bound_admins = ROW_COUNT;

    UPDATE project_members
    SET user_id = uid
    WHERE lower(email) = jwt_email
      AND (user_id IS NULL OR user_id = uid);
    GET DIAGNOSTICS bound_members = ROW_COUNT;

    RETURN jsonb_build_object('boundAdmins', bound_admins, 'boundMembers', bound_members);
END;
$$ LANGUAGE plpgsql SECURITY DEFINER;

-- 6. Prevent removing or demoting the last TeamAdmin while the project still exists
CREATE OR REPLACE FUNCTION fn_prevent_last_project_admin_removal()
RETURNS TRIGGER AS $$
DECLARE
    remaining_admins INTEGER;
    project_still_exists BOOLEAN;
BEGIN
    IF OLD.role = 'TeamAdmin' AND (TG_OP = 'DELETE' OR (TG_OP = 'UPDATE' AND NEW.role <> 'TeamAdmin')) THEN
        SELECT EXISTS (SELECT 1 FROM projects WHERE id = OLD.project_id)
        INTO project_still_exists;

        IF project_still_exists THEN
            SELECT COUNT(*)
            INTO remaining_admins
            FROM project_members
            WHERE project_id = OLD.project_id
              AND role = 'TeamAdmin'
              AND id <> OLD.id;

            IF remaining_admins = 0 THEN
                RAISE EXCEPTION 'Cannot remove or demote the last TeamAdmin of a project.';
            END IF;
        END IF;
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_last_project_admin ON project_members;
CREATE TRIGGER trg_prevent_last_project_admin
    BEFORE DELETE OR UPDATE OF role ON project_members
    FOR EACH ROW
    EXECUTE FUNCTION fn_prevent_last_project_admin_removal();

-- 7. Seed Built-In Global Super Admin Accounts (Idempotent)
INSERT INTO app_admins (email, display_name, notes)
VALUES
    ('thanakorn.boonlar@gmail.com', 'Thanakorn Boonlar', 'Built-in Super Admin (Gmail)'),
    ('bol1.2@hotmail.com',          'Thanakorn Boonlar', 'Built-in Super Admin (Hotmail / Outlook)'),
    ('thanakbo@cn-thai.co.th',      'Thanakorn Boonlar', 'Built-in Super Admin (CN-Thai Corporate)')
ON CONFLICT (email) DO NOTHING;
