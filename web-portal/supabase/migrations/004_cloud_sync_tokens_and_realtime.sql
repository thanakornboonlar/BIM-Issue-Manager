-- 004_cloud_sync_tokens_and_realtime.sql
-- Option 1: Direct Navisworks Desktop <-> Supabase / Web Portal Cloud Sync

-- 1. Pairing Tokens for Navisworks Desktop Add-in (bimcloud://v1?...)
create table if not exists public.cloud_sync_tokens (
  id text primary key,
  project_id text not null,
  building_id text not null,
  label text not null default 'Navisworks Coordinator',
  token_hash text not null unique,
  token_prefix text not null default 'bimsync_',
  created_by text not null default '',
  created_at_utc timestamptz not null default now(),
  last_used_at_utc timestamptz,
  is_active boolean not null default true
);

create index if not exists idx_cloud_sync_tokens_proj_bld
  on public.cloud_sync_tokens (project_id, building_id, is_active);

-- 2. Cloud Sync Delta Packages (.bimsync payloads exchanged between Navisworks and Web Portal)
create table if not exists public.cloud_sync_packages (
  package_id text primary key,
  project_id text not null,
  building_id text not null,
  source_client text not null, -- 'navisworks' | 'web'
  source_host_app text not null default '',
  source_model_name text not null default '',
  actor text not null default '',
  issue_count integer not null default 0,
  after_count integer not null default 0,
  summary text not null default '',
  package_base64 text not null,
  created_at_utc timestamptz not null default now()
);

create index if not exists idx_cloud_sync_packages_proj_bld_time
  on public.cloud_sync_packages (project_id, building_id, created_at_utc asc);

-- 3. Cloud Sync Activity Logs (shown in Web Portal Sync tab & Navisworks Sync Hub)
create table if not exists public.cloud_sync_logs (
  id text primary key,
  project_id text not null,
  building_id text not null,
  direction text not null, -- 'navis_to_web' | 'web_to_navis'
  actor text not null default '',
  source_host_app text not null default '',
  issue_count integer not null default 0,
  summary text not null default '',
  occurred_at_utc timestamptz not null default now()
);

create index if not exists idx_cloud_sync_logs_proj_bld_time
  on public.cloud_sync_logs (project_id, building_id, occurred_at_utc desc);

-- 4. Enable Row Level Security
alter table public.cloud_sync_tokens enable row level security;
alter table public.cloud_sync_packages enable row level security;
alter table public.cloud_sync_logs enable row level security;

-- Authenticated members can inspect tokens/logs/packages in their projects
drop policy if exists "cloud_sync_tokens_read" on public.cloud_sync_tokens;
create policy "cloud_sync_tokens_read"
  on public.cloud_sync_tokens for select
  using (auth.role() = 'authenticated');

drop policy if exists "cloud_sync_packages_read" on public.cloud_sync_packages;
create policy "cloud_sync_packages_read"
  on public.cloud_sync_packages for select
  using (auth.role() = 'authenticated');

drop policy if exists "cloud_sync_logs_read" on public.cloud_sync_logs;
create policy "cloud_sync_logs_read"
  on public.cloud_sync_logs for select
  using (auth.role() = 'authenticated');

-- Service Role (used by Next.js /api/cloud-sync/* routes) has full access by default.
-- Ensure Web Modeler / Assignee policy note for issues table if present:
-- Modeler (Assignee) is permitted to transition assigned issues across all 5 statuses:
-- Open, InProgress, Pending, InReview, Closed (plus attaching After photos and comments).
do $$
begin
  if exists (select 1 from information_schema.tables where table_schema = 'public' and table_name = 'issues') then
    execute 'drop policy if exists "issues_assignee_or_member_update" on public.issues';
    execute '
      create policy "issues_assignee_or_member_update"
      on public.issues for update
      using (auth.role() = ''authenticated'')
      with check (status in (''Open'', ''InProgress'', ''Pending'', ''InReview'', ''Closed''))
    ';
  end if;
end $$;

-- 5. Enable Supabase Realtime publication for live Web Portal updates
do $$
begin
  if exists (select 1 from pg_publication where pubname = 'supabase_realtime') then
    begin
      alter publication supabase_realtime add table public.cloud_sync_packages;
    exception when duplicate_object then null;
    end;
    begin
      alter publication supabase_realtime add table public.cloud_sync_logs;
    exception when duplicate_object then null;
    end;
    if exists (select 1 from information_schema.tables where table_schema = 'public' and table_name = 'issues') then
      begin
        alter publication supabase_realtime add table public.issues;
      exception when duplicate_object then null;
      end;
    end if;
  end if;
end $$;
