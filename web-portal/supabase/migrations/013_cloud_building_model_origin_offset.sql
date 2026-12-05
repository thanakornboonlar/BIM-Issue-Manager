alter table public.cloud_building_models
  add column if not exists origin_offset_json jsonb;
