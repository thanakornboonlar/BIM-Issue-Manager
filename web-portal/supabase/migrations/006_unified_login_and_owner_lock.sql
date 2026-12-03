-- 006_unified_login_and_owner_lock.sql
-- Unified Login Hub (Web + Navisworks + Revit) & Locked System Owner Super Admins

-- 1. Add is_locked_owner flag on app_admins and lock the 3 system-owner emails
alter table if exists public.app_admins
  add column if not exists is_locked_owner boolean not null default false;

insert into public.app_admins (email, display_name, notes, is_locked_owner)
values
  ('thanakorn.boonlar@gmail.com', 'Thanakorn Boonlar', 'Locked System Owner Super Admin (Gmail)', true),
  ('bol1.2@hotmail.com',          'Thanakorn Boonlar', 'Locked System Owner Super Admin (Hotmail / Outlook)', true),
  ('thanakbo@cn-thai.co.th',      'Thanakorn Boonlar', 'Locked System Owner Super Admin (CN-Thai Corporate)', true)
on conflict (email) do update
set is_locked_owner = true;

-- Ensure existing rows for those 3 emails (regardless of case) are flagged locked
update public.app_admins
set is_locked_owner = true
where lower(email) in (
  'thanakorn.boonlar@gmail.com',
  'bol1.2@hotmail.com',
  'thanakbo@cn-thai.co.th'
);

-- 2. Trigger preventing deletion, email mutation, or unlock of locked owner Super Admins
create or replace function public.fn_protect_locked_super_admins()
returns trigger as $$
declare
  locked_emails text[] := array[
    'thanakorn.boonlar@gmail.com',
    'bol1.2@hotmail.com',
    'thanakbo@cn-thai.co.th'
  ];
  is_protected boolean;
begin
  is_protected := coalesce(old.is_locked_owner, false)
                  or lower(coalesce(old.email, '')) = any(locked_emails);

  if tg_op = 'DELETE' then
    if is_protected then
      raise exception 'System Owner Super Admin (%) is permanently locked and cannot be deleted.', old.email;
    end if;
    return old;
  end if;

  if tg_op = 'UPDATE' and is_protected then
    if lower(coalesce(new.email, '')) <> lower(coalesce(old.email, '')) then
      raise exception 'System Owner Super Admin email (%) is permanently locked and cannot be changed.', old.email;
    end if;
    if coalesce(new.is_locked_owner, false) = false then
      raise exception 'System Owner Super Admin lock cannot be disabled for %.', old.email;
    end if;
  end if;

  return new;
end;
$$ language plpgsql;

drop trigger if exists trg_protect_locked_super_admins on public.app_admins;
create trigger trg_protect_locked_super_admins
  before delete or update on public.app_admins
  for each row
  execute function public.fn_protect_locked_super_admins();

-- 3. Desktop Device-Code Auth Sessions (short-lived browser sign-in approval for Navisworks / Revit)
create table if not exists public.desktop_auth_sessions (
  id                     uuid primary key default gen_random_uuid(),
  device_code_hash       text not null unique,
  user_code              text not null,
  host_app               text not null default 'Navisworks',
  machine_name           text not null default '',
  windows_user           text not null default '',
  status                 text not null default 'pending' check (status in ('pending', 'approved', 'consumed', 'denied', 'expired')),
  user_id                uuid,
  email                  text,
  display_name           text,
  provider               text,
  is_super_admin         boolean not null default false,
  is_locked_owner        boolean not null default false,
  encrypted_handoff_token text,
  token_expires_at_utc   timestamptz,
  created_at_utc         timestamptz not null default now(),
  expires_at_utc         timestamptz not null,
  approved_at_utc        timestamptz,
  consumed_at_utc        timestamptz
);

create index if not exists idx_desktop_auth_sessions_user_code_status
  on public.desktop_auth_sessions (user_code, status);

create index if not exists idx_desktop_auth_sessions_expires_at
  on public.desktop_auth_sessions (expires_at_utc);

-- 4. Desktop User Tokens (long-lived per-user tokens stored encrypted via DPAPI on Windows)
create table if not exists public.desktop_user_tokens (
  id                uuid primary key default gen_random_uuid(),
  user_id           uuid not null,
  email             text not null,
  display_name      text not null default '',
  provider          text not null default 'email',
  host_app          text not null default 'Navisworks',
  machine_name      text not null default '',
  windows_user      text not null default '',
  token_hash        text not null unique,
  token_prefix      text not null,
  is_revoked        boolean not null default false,
  created_at_utc    timestamptz not null default now(),
  last_used_at_utc  timestamptz,
  expires_at_utc    timestamptz not null
);

create index if not exists idx_desktop_user_tokens_user_revoked
  on public.desktop_user_tokens (user_id, is_revoked);

create index if not exists idx_desktop_user_tokens_email_lower
  on public.desktop_user_tokens (lower(email));

-- 5. Lock down RLS on desktop auth tables (server service_role access only)
alter table public.desktop_auth_sessions enable row level security;
alter table public.desktop_user_tokens enable row level security;

revoke all on table public.desktop_auth_sessions from anon, authenticated;
revoke all on table public.desktop_user_tokens from anon, authenticated;

grant all privileges on table public.desktop_auth_sessions to service_role;
grant all privileges on table public.desktop_user_tokens to service_role;
grant select, insert, update, delete on table public.app_admins to authenticated, service_role;
