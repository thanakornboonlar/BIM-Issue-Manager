-- 007_strict_owner_lock_and_desktop_expiry.sql
-- Strict 3-Owner-Only Super Admin Lock + Same-Row Email+UID Binding + Read-Only app_admins Client Access

-- 1. Remove any non-owner rows and enforce only the 3 built-in system owner emails
drop trigger if exists trg_protect_locked_super_admins on public.app_admins;

delete from public.app_admins
where lower(email) not in (
  'thanakorn.boonlar@gmail.com',
  'bol1.2@hotmail.com',
  'thanakbo@cn-thai.co.th'
);

insert into public.app_admins (email, display_name, notes, is_locked_owner)
values
  ('thanakorn.boonlar@gmail.com', 'Thanakorn Boonlar', 'Locked System Owner Super Admin (Gmail)', true),
  ('bol1.2@hotmail.com',          'Thanakorn Boonlar', 'Locked System Owner Super Admin (Hotmail / Outlook)', true),
  ('thanakbo@cn-thai.co.th',      'Thanakorn Boonlar', 'Locked System Owner Super Admin (CN-Thai Corporate)', true)
on conflict (email) do update
set is_locked_owner = true;

-- 2. Strict trigger preventing INSERT of non-owners, DELETE of any row, email/lock mutation, or UID rebinding
create or replace function public.fn_protect_locked_super_admins()
returns trigger as $$
declare
  locked_emails text[] := array[
    'thanakorn.boonlar@gmail.com',
    'bol1.2@hotmail.com',
    'thanakbo@cn-thai.co.th'
  ];
begin
  if tg_op = 'INSERT' then
    if not (lower(coalesce(new.email, '')) = any(locked_emails)) then
      raise exception 'Super Admin directory is permanently locked to the 3 system owner accounts (% cannot be added).', new.email;
    end if;
    new.email := lower(trim(new.email));
    new.is_locked_owner := true;
    return new;
  end if;

  if tg_op = 'DELETE' then
    raise exception 'System Owner Super Admin (%) is permanently locked and cannot be deleted.', old.email;
  end if;

  if tg_op = 'UPDATE' then
    if lower(coalesce(new.email, '')) <> lower(coalesce(old.email, '')) then
      raise exception 'System Owner Super Admin email (%) is permanently locked and cannot be changed.', old.email;
    end if;
    if not (lower(coalesce(old.email, '')) = any(locked_emails)) then
      raise exception 'Non-owner Super Admin row (%) is not permitted.', old.email;
    end if;
    if coalesce(new.is_locked_owner, false) = false then
      raise exception 'System Owner Super Admin lock cannot be disabled for %.', old.email;
    end if;
    if old.user_id is not null and new.user_id is distinct from old.user_id then
      raise exception 'Bound user_id for System Owner Super Admin (%) cannot be reassigned.', old.email;
    end if;
    new.is_locked_owner := true;
  end if;

  return new;
end;
$$ language plpgsql;

create trigger trg_protect_locked_super_admins
  before insert or update or delete on public.app_admins
  for each row
  execute function public.fn_protect_locked_super_admins();

-- 3. Revoke all direct write access to app_admins from anon & authenticated clients
drop policy if exists p_app_admins_super_write on public.app_admins;
revoke insert, update, delete on table public.app_admins from anon, authenticated;
grant select on table public.app_admins to authenticated;
grant select, insert, update, delete on table public.app_admins to service_role;

-- 4. Require same-row email + bound user_id (or unbound NULL user_id) match on locked owner rows
create or replace function public.fn_is_super_admin()
returns boolean as $$
declare
  uid uuid := auth.uid();
  jwt_email text := lower(coalesce(auth.jwt() ->> 'email', ''));
begin
  if uid is null or jwt_email = '' then
    return false;
  end if;

  return exists (
    select 1
    from public.app_admins aa
    where aa.is_locked_owner = true
      and lower(aa.email) = jwt_email
      and (aa.user_id is null or aa.user_id = uid)
  );
end;
$$ language plpgsql stable security definer;

-- 5. Restrict first-login claim RPC so app_admins only binds NULL user_id on locked owner rows
create or replace function public.fn_claim_my_memberships()
returns jsonb as $$
declare
  jwt_email text;
  uid uuid;
  bound_admins integer := 0;
  bound_members integer := 0;
begin
  uid := auth.uid();
  jwt_email := lower(coalesce(auth.jwt() ->> 'email', ''));
  if uid is null or jwt_email = '' then
    return jsonb_build_object('boundAdmins', 0, 'boundMembers', 0);
  end if;

  update public.app_admins
  set user_id = uid
  where is_locked_owner = true
    and lower(email) = jwt_email
    and user_id is null;
  get diagnostics bound_admins = row_count;

  update public.project_members
  set user_id = uid
  where lower(email) = jwt_email
    and (user_id is null or user_id = uid);
  get diagnostics bound_members = row_count;

  return jsonb_build_object('boundAdmins', bound_admins, 'boundMembers', bound_members);
end;
$$ language plpgsql security definer;
