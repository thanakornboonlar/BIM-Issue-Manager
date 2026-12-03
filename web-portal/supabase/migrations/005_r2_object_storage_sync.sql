-- 005_r2_object_storage_sync.sql
-- Hybrid Cloudflare R2 + Supabase Sync Architecture:
-- Stores large .bimsync packages & daily .ifc/.frag models in Cloudflare R2,
-- while keeping lightweight metadata, permissions, and realtime logs in PostgreSQL.

-- 1. Upgrade cloud_sync_packages to reference R2 object keys (keeping inline package_base64 optional)
alter table if exists public.cloud_sync_packages
  add column if not exists storage_provider text not null default 'inline';

alter table if exists public.cloud_sync_packages
  add column if not exists storage_key text;

alter table if exists public.cloud_sync_packages
  add column if not exists byte_size bigint not null default 0;

do $$
begin
  if exists (
    select 1
    from information_schema.columns
    where table_schema = 'public'
      and table_name = 'cloud_sync_packages'
      and column_name = 'package_base64'
  ) then
    alter table public.cloud_sync_packages
      alter column package_base64 set default '';
  end if;
end $$;

-- 2. Cloud Federated 3D Models (.ifc / .bimfrag stored in R2, synced daily across all browsers)
create table if not exists public.cloud_building_models (
  id text primary key,
  project_id text not null,
  building_id text not null,
  file_name text not null,
  discipline text not null default 'FEDERATED',
  source_kind text not null default 'ifc',
  storage_key text not null,
  file_hash text not null default '',
  size_bytes bigint not null default 0,
  version_tag text not null default '',
  uploaded_by text not null default 'Coordinator',
  updated_at_utc timestamptz not null default now(),
  is_active boolean not null default true,
  constraint uq_cloud_building_models_slot unique (project_id, building_id, file_name)
);

create index if not exists idx_cloud_building_models_proj_bld_active
  on public.cloud_building_models (project_id, building_id, is_active);

alter table public.cloud_building_models enable row level security;

drop policy if exists "cloud_building_models_read" on public.cloud_building_models;
create policy "cloud_building_models_read"
  on public.cloud_building_models for select
  using (auth.role() = 'authenticated');

-- 3. Enable Supabase Realtime for cloud_building_models
do $$
begin
  if exists (select 1 from pg_publication where pubname = 'supabase_realtime') then
    begin
      alter publication supabase_realtime add table public.cloud_building_models;
    exception when duplicate_object then null;
    end;
  end if;
end $$;

-- 4. Grant explicit Data API privileges to service_role and authenticated
-- (Required on fresh Supabase projects where "Grant API access to new tables automatically" is off;
-- row-level security policies still enforce strict per-user access for authenticated clients.)
grant usage on schema public to anon, authenticated, service_role;
grant all privileges on all tables in schema public to service_role;
grant all privileges on all sequences in schema public to service_role;
grant select, insert, update, delete on all tables in schema public to authenticated;
grant usage, select on all sequences in schema public to authenticated;
alter default privileges in schema public grant all privileges on tables to service_role;
alter default privileges in schema public grant select, insert, update, delete on tables to authenticated;
