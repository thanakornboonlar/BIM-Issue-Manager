-- Unified BIM Platform Migration 010
-- Member Online/Last-Seen Presence & Hybrid Temporary Suspension (Project-level & Global Account-level)

ALTER TABLE public.project_members
    ADD COLUMN IF NOT EXISTS is_suspended     BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS suspended_at_utc TIMESTAMPTZ,
    ADD COLUMN IF NOT EXISTS suspended_reason TEXT NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS suspended_by     TEXT NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS last_seen_at_utc TIMESTAMPTZ,
    ADD COLUMN IF NOT EXISTS last_seen_client TEXT NOT NULL DEFAULT '';

CREATE INDEX IF NOT EXISTS idx_project_members_suspended
    ON public.project_members (project_id, is_suspended);

CREATE INDEX IF NOT EXISTS idx_project_members_last_seen
    ON public.project_members (last_seen_at_utc DESC);

-- Enforce project-level suspension inside Row Level Security access check
CREATE OR REPLACE FUNCTION fn_user_has_project_access(
    target_project UUID,
    allowed_roles  TEXT[] DEFAULT ARRAY['TeamAdmin', 'Assignee', 'Watcher']
)
RETURNS BOOLEAN AS $$
BEGIN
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
$$ LANGUAGE plpgsql STABLE SECURITY DEFINER;

-- Prevent deleting, demoting, or suspending the last active TeamAdmin of a project
CREATE OR REPLACE FUNCTION fn_prevent_last_project_admin_removal()
RETURNS TRIGGER AS $$
DECLARE
    remaining_admins INTEGER;
    project_still_exists BOOLEAN;
BEGIN
    IF OLD.role = 'TeamAdmin'
       AND COALESCE(OLD.is_suspended, FALSE) = FALSE
       AND (
           TG_OP = 'DELETE'
           OR (TG_OP = 'UPDATE' AND (NEW.role <> 'TeamAdmin' OR COALESCE(NEW.is_suspended, FALSE) = TRUE))
       )
    THEN
        SELECT EXISTS (SELECT 1 FROM public.projects WHERE id = OLD.project_id)
        INTO project_still_exists;

        IF project_still_exists THEN
            SELECT COUNT(*)
            INTO remaining_admins
            FROM public.project_members
            WHERE project_id = OLD.project_id
              AND role = 'TeamAdmin'
              AND COALESCE(is_suspended, FALSE) = FALSE
              AND id <> OLD.id;

            IF remaining_admins = 0 THEN
                RAISE EXCEPTION 'Cannot remove, demote, or suspend the last active TeamAdmin of a project.';
            END IF;
        END IF;
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_last_project_admin ON public.project_members;
CREATE TRIGGER trg_prevent_last_project_admin
    BEFORE DELETE OR UPDATE OF role, is_suspended ON public.project_members
    FOR EACH ROW
    EXECUTE FUNCTION fn_prevent_last_project_admin_removal();
