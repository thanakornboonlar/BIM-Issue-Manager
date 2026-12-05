-- Unified BIM Platform Migration 009
-- Protect Super Admin accounts in project_members from being modified or removed by non-SuperAdmin TeamAdmins.

CREATE OR REPLACE FUNCTION fn_protect_super_admin_project_members()
RETURNS TRIGGER AS $$
DECLARE
    target_is_super BOOLEAN;
BEGIN
    IF current_user IN ('postgres', 'supabase_admin', 'service_role')
       OR COALESCE(auth.role(), '') = 'service_role' THEN
        IF TG_OP = 'DELETE' THEN
            RETURN OLD;
        END IF;
        RETURN NEW;
    END IF;

    SELECT (
        lower(OLD.email) IN (
            'thanakorn.boonlar@gmail.com',
            'bol1.2@hotmail.com',
            'thanakbo@cn-thai.co.th'
        )
        OR EXISTS (
            SELECT 1 FROM public.app_admins aa
            WHERE lower(aa.email) = lower(OLD.email)
               OR (OLD.user_id IS NOT NULL AND aa.user_id = OLD.user_id)
        )
    ) INTO target_is_super;

    IF target_is_super AND NOT fn_is_super_admin() THEN
        RAISE EXCEPTION 'TeamAdmin cannot modify role or remove a Super Admin member.';
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_protect_super_admin_project_members ON public.project_members;
CREATE TRIGGER trg_protect_super_admin_project_members
    BEFORE UPDATE OR DELETE ON public.project_members
    FOR EACH ROW
    EXECUTE FUNCTION fn_protect_super_admin_project_members();
