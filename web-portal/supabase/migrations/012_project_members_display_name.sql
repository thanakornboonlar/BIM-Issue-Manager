-- Unified BIM Platform Migration 012
-- Persist the member profile display name on project_members.
--
-- The Web Portal `@Mention` picker, activity timeline actors and assignee pickers must follow the
-- profile that was saved in the database. Before this column existed, the only persisted name was
-- the one baked into the desktop `.bimsync` team snapshot (projects.team_members_json), so a member
-- who renamed their profile kept showing the old name (e.g. `@BestBall`) in mention suggestions.

ALTER TABLE IF EXISTS public.project_members
    ADD COLUMN IF NOT EXISTS display_name TEXT NOT NULL DEFAULT '';

COMMENT ON COLUMN public.project_members.display_name IS
    'Display name saved from the member profile (auth.users.user_metadata.bim_display_name). Takes precedence over the synced .bimsync team directory name.';

CREATE INDEX IF NOT EXISTS idx_project_members_email_lower
    ON public.project_members (LOWER(email));

-- Backfill 1/2: rows already bound to an auth user take the saved profile name (never the stale
-- `.bimsync` snapshot name, so a renamed profile is respected immediately).
UPDATE public.project_members pm
SET display_name = BTRIM(u.raw_user_meta_data ->> 'bim_display_name')
FROM auth.users u
WHERE pm.user_id = u.id
  AND COALESCE(BTRIM(pm.display_name), '') = ''
  AND COALESCE(BTRIM(u.raw_user_meta_data ->> 'bim_display_name'), '') <> '';

-- Backfill 2/2: invited members that were not yet bound by user_id (matched by email instead).
UPDATE public.project_members pm
SET display_name = BTRIM(u.raw_user_meta_data ->> 'bim_display_name')
FROM (
    SELECT DISTINCT ON (LOWER(email)) LOWER(email) AS email_key, raw_user_meta_data
    FROM auth.users
    WHERE COALESCE(BTRIM(email), '') <> ''
    ORDER BY LOWER(email), created_at DESC
) u
WHERE LOWER(BTRIM(pm.email)) = u.email_key
  AND COALESCE(BTRIM(pm.display_name), '') = ''
  AND COALESCE(BTRIM(u.raw_user_meta_data ->> 'bim_display_name'), '') <> '';
