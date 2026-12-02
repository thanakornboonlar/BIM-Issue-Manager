-- Unified BIM Platform Schema (Supabase / PostgreSQL 15+)
-- Merges BIM-Room-Clash-Planner v3.1.0 (Projects, Buildings, Floors, Rooms_Schedule)
-- with BIM Issue Manager v3.6.1.0 (SQLite Schema v21 + .bimsync + team_directory.json)

CREATE EXTENSION IF NOT EXISTS "pgcrypto";

-- A. Spatial Hierarchy (from BIM-Room-Clash-Planner)
CREATE TABLE IF NOT EXISTS projects (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    legacy_sheet_id    TEXT UNIQUE,
    project_code       TEXT NOT NULL,
    project_name       TEXT NOT NULL,
    client             TEXT NOT NULL DEFAULT '',
    status             TEXT NOT NULL DEFAULT 'Active',
    legacy_drive_id    TEXT NOT NULL DEFAULT '',
    channel_id         UUID UNIQUE,
    revision           INTEGER NOT NULL DEFAULT 1,
    created_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by         TEXT NOT NULL DEFAULT ''
);

CREATE TABLE IF NOT EXISTS buildings (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    legacy_sheet_id    TEXT UNIQUE,
    project_id         UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_code      TEXT NOT NULL,
    building_name      TEXT NOT NULL,
    sort_order         INTEGER NOT NULL DEFAULT 1,
    legacy_drive_id    TEXT NOT NULL DEFAULT '',
    revision           INTEGER NOT NULL DEFAULT 1,
    updated_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by         TEXT NOT NULL DEFAULT '',
    UNIQUE (project_id, building_code)
);

CREATE TABLE IF NOT EXISTS floors (
    id                    UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    legacy_sheet_id       TEXT UNIQUE,
    project_id            UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_id           UUID NOT NULL REFERENCES buildings(id) ON DELETE CASCADE,
    floor_code            TEXT NOT NULL,
    floor_name            TEXT NOT NULL,
    sort_order            INTEGER NOT NULL DEFAULT 1,
    plan_image_key        TEXT NOT NULL DEFAULT '',
    legacy_drive_file_id  TEXT NOT NULL DEFAULT '',
    scale_json            JSONB NOT NULL DEFAULT '{}'::jsonb,
    plan_calibration_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    elevation_meters      DOUBLE PRECISION,
    updated_at_utc        TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by            TEXT NOT NULL DEFAULT '',
    UNIQUE (building_id, floor_code)
);

CREATE TABLE IF NOT EXISTS rooms (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    legacy_sheet_id    TEXT UNIQUE,
    project_id         UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_id        UUID NOT NULL REFERENCES buildings(id) ON DELETE CASCADE,
    floor_id           UUID NOT NULL REFERENCES floors(id) ON DELETE CASCADE,
    code               TEXT NOT NULL,
    room_name          TEXT NOT NULL,
    color              TEXT NOT NULL DEFAULT '#0F6CBD',
    x_pct              DOUBLE PRECISION NOT NULL DEFAULT 0,
    y_pct              DOUBLE PRECISION NOT NULL DEFAULT 0,
    w_pct              DOUBLE PRECISION NOT NULL DEFAULT 0,
    h_pct              DOUBLE PRECISION NOT NULL DEFAULT 0,
    grid_line          TEXT NOT NULL DEFAULT '',
    phase              TEXT NOT NULL DEFAULT '',
    zone               TEXT NOT NULL DEFAULT '',
    manual_status      TEXT NOT NULL DEFAULT 'Pending',
    checklist_notes    TEXT NOT NULL DEFAULT '',
    polygons_json      JSONB NOT NULL DEFAULT '[]'::jsonb,
    check_items_json   JSONB NOT NULL DEFAULT '[]'::jsonb,
    review_json        JSONB NOT NULL DEFAULT '{}'::jsonb,
    schedule_json      JSONB NOT NULL DEFAULT '{}'::jsonb,
    area_json          JSONB NOT NULL DEFAULT '{}'::jsonb,
    updated_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by         TEXT NOT NULL DEFAULT '',
    UNIQUE (floor_id, code)
);

-- B. BIM Models & Issues Core (from BIM Issue Manager SQLite Schema v21)
CREATE TABLE IF NOT EXISTS bim_models (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id         UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_id        UUID REFERENCES buildings(id) ON DELETE SET NULL,
    model_id_guid      UUID,
    database_id_guid   UUID,
    model_key_hash     TEXT NOT NULL,
    model_name         TEXT NOT NULL,
    coordinate_mode    TEXT NOT NULL DEFAULT 'Shared'
                           CHECK (coordinate_mode IN ('Shared', 'ProjectInternal')),
    viewer_type        TEXT NOT NULL DEFAULT 'ifc_frag'
                           CHECK (viewer_type IN ('ifc_frag', 'aps_nwd', 'none')),
    model_asset_ref    TEXT NOT NULL DEFAULT '',
    origin_offset_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    next_issue_number  BIGINT NOT NULL DEFAULT 1,
    created_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (project_id, model_key_hash)
);

CREATE TABLE IF NOT EXISTS issues (
    id                   UUID PRIMARY KEY,
    project_id           UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    building_id          UUID REFERENCES buildings(id) ON DELETE SET NULL,
    floor_id             UUID REFERENCES floors(id) ON DELETE SET NULL,
    room_id              UUID REFERENCES rooms(id) ON DELETE SET NULL,
    model_id             UUID NOT NULL REFERENCES bim_models(id) ON DELETE CASCADE,
    issue_number         BIGINT NOT NULL DEFAULT 0,
    display_id           TEXT NOT NULL DEFAULT '',
    title                TEXT NOT NULL CHECK (length(btrim(title)) > 0),
    description          TEXT NOT NULL DEFAULT '',
    status               TEXT NOT NULL DEFAULT 'Open'
                             CHECK (status IN ('Open', 'InProgress', 'Pending', 'InReview', 'Closed')),
    priority             TEXT NOT NULL DEFAULT 'Normal'
                             CHECK (priority IN ('Low', 'Normal', 'High', 'Critical')),
    assignee             TEXT NOT NULL DEFAULT '',
    watchers             TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[],
    due_date             DATE,
    start_date           DATE,
    level_label          TEXT NOT NULL DEFAULT '',
    location_label       TEXT NOT NULL DEFAULT '',
    root_cause           TEXT NOT NULL DEFAULT '',
    issue_type           TEXT NOT NULL DEFAULT '',
    issue_subtype        TEXT NOT NULL DEFAULT '',
    source_type          TEXT NOT NULL DEFAULT 'Manual',
    source_reference     TEXT NOT NULL DEFAULT '',
    viewpoint_reference  TEXT NOT NULL DEFAULT '',
    is_published         BOOLEAN NOT NULL DEFAULT TRUE,
    pin_x                DOUBLE PRECISION,
    pin_y                DOUBLE PRECISION,
    pin_z                DOUBLE PRECISION,
    coordinate_mode      TEXT NOT NULL DEFAULT 'Shared'
                             CHECK (coordinate_mode IN ('Shared', 'ProjectInternal')),
    pin_meters_x         DOUBLE PRECISION,
    pin_meters_y         DOUBLE PRECISION,
    pin_meters_z         DOUBLE PRECISION,
    pin_2d_x_pct         DOUBLE PRECISION,
    pin_2d_y_pct         DOUBLE PRECISION,
    camera_json          JSONB,
    element_refs_json    JSONB NOT NULL DEFAULT '[]'::jsonb,
    created_by           TEXT NOT NULL DEFAULT '',
    updated_by           TEXT NOT NULL DEFAULT '',
    closed_by            TEXT,
    created_at_utc       TIMESTAMPTZ NOT NULL,
    updated_at_utc       TIMESTAMPTZ NOT NULL,
    closed_at_utc        TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS idx_issues_model_status   ON issues (model_id, status);
CREATE INDEX IF NOT EXISTS idx_issues_room_status    ON issues (room_id, status);
CREATE INDEX IF NOT EXISTS idx_issues_floor          ON issues (floor_id);
CREATE INDEX IF NOT EXISTS idx_issues_updated_at     ON issues (updated_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_issues_watchers_gin   ON issues USING GIN (watchers);

CREATE TABLE IF NOT EXISTS issue_images (
    id                   UUID PRIMARY KEY,
    issue_id             UUID NOT NULL REFERENCES issues(id) ON DELETE CASCADE,
    storage_key          TEXT NOT NULL,
    image_role           TEXT NOT NULL DEFAULT ''
                             CHECK (image_role IN ('', 'Before', 'After')),
    display_order        INTEGER NOT NULL DEFAULT 0,
    created_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_issue_images_single_role
    ON issue_images (issue_id, image_role)
    WHERE image_role IN ('Before', 'After');

CREATE TABLE IF NOT EXISTS issue_comments (
    id                   UUID PRIMARY KEY,
    issue_id             UUID NOT NULL REFERENCES issues(id) ON DELETE CASCADE,
    author               TEXT NOT NULL,
    body                 TEXT NOT NULL,
    created_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_issue_comments_issue_time ON issue_comments (issue_id, created_at_utc);

CREATE TABLE IF NOT EXISTS issue_history (
    id                   UUID PRIMARY KEY,
    issue_id             UUID NOT NULL REFERENCES issues(id) ON DELETE CASCADE,
    action               TEXT NOT NULL,
    actor                TEXT NOT NULL DEFAULT '',
    occurred_at_utc      TIMESTAMPTZ NOT NULL
);

CREATE TABLE IF NOT EXISTS issue_history_changes (
    id                   BIGSERIAL PRIMARY KEY,
    history_id           UUID NOT NULL REFERENCES issue_history(id) ON DELETE CASCADE,
    field_name           TEXT NOT NULL,
    previous_value       TEXT,
    new_value            TEXT
);

CREATE TABLE IF NOT EXISTS issue_attachments (
    id                   UUID PRIMARY KEY,
    issue_id             UUID NOT NULL REFERENCES issues(id) ON DELETE CASCADE,
    original_file_name   TEXT NOT NULL,
    storage_key          TEXT NOT NULL,
    file_size_bytes      BIGINT NOT NULL DEFAULT 0,
    created_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS custom_field_definitions (
    id                   UUID PRIMARY KEY,
    model_id             UUID NOT NULL REFERENCES bim_models(id) ON DELETE CASCADE,
    name                 TEXT NOT NULL,
    field_type           TEXT NOT NULL,
    options_text         TEXT NOT NULL DEFAULT '',
    display_order        INTEGER NOT NULL DEFAULT 0,
    is_required          BOOLEAN NOT NULL DEFAULT FALSE,
    is_active            BOOLEAN NOT NULL DEFAULT TRUE,
    created_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS issue_custom_field_values (
    issue_id             UUID NOT NULL REFERENCES issues(id) ON DELETE CASCADE,
    field_id             UUID NOT NULL REFERENCES custom_field_definitions(id) ON DELETE CASCADE,
    value_text           TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (issue_id, field_id)
);

CREATE TABLE IF NOT EXISTS deleted_issue_tombstones (
    issue_id             UUID NOT NULL,
    model_id             UUID NOT NULL REFERENCES bim_models(id) ON DELETE CASCADE,
    display_id           TEXT NOT NULL DEFAULT '',
    title                TEXT NOT NULL DEFAULT '',
    source_type          TEXT NOT NULL DEFAULT '',
    source_reference     TEXT NOT NULL DEFAULT '',
    deleted_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    deleted_by           TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (model_id, issue_id)
);

CREATE OR REPLACE FUNCTION fn_prevent_issue_resurrection()
RETURNS TRIGGER AS $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM deleted_issue_tombstones
        WHERE model_id = NEW.model_id AND issue_id = NEW.id
    ) THEN
        RAISE EXCEPTION 'Issue % is tombstoned in model % and cannot be recreated.', NEW.id, NEW.model_id;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_issue_resurrection ON issues;
CREATE TRIGGER trg_prevent_issue_resurrection
    BEFORE INSERT ON issues
    FOR EACH ROW EXECUTE FUNCTION fn_prevent_issue_resurrection();

CREATE TABLE IF NOT EXISTS clash_test_snapshots (
    id                   BIGSERIAL PRIMARY KEY,
    model_id             UUID NOT NULL REFERENCES bim_models(id) ON DELETE CASCADE,
    test_order           INTEGER NOT NULL,
    test_guid            TEXT NOT NULL,
    test_name            TEXT NOT NULL,
    clash_type           TEXT NOT NULL DEFAULT '',
    tolerance_mm         DOUBLE PRECISION NOT NULL DEFAULT 0,
    priority             TEXT NOT NULL DEFAULT 'Normal',
    new_count            INTEGER NOT NULL DEFAULT 0,
    active_count         INTEGER NOT NULL DEFAULT 0,
    reviewed_count       INTEGER NOT NULL DEFAULT 0,
    approved_count       INTEGER NOT NULL DEFAULT 0,
    resolved_count       INTEGER NOT NULL DEFAULT 0,
    captured_at_utc      TIMESTAMPTZ NOT NULL
);

-- C. Team Directory & Sync Packages
CREATE TABLE IF NOT EXISTS role_presets (
    id                   UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id           UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    role_name            TEXT NOT NULL,
    department_name      TEXT NOT NULL DEFAULT '',
    discipline_code      TEXT NOT NULL DEFAULT '',
    can_manage_team      BOOLEAN NOT NULL DEFAULT FALSE,
    UNIQUE (project_id, role_name)
);

CREATE TABLE IF NOT EXISTS team_members (
    id                   UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id           UUID NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    auth_user_id         UUID,
    display_name         TEXT NOT NULL,
    email                TEXT NOT NULL DEFAULT '',
    role                 TEXT NOT NULL DEFAULT '',
    department           TEXT NOT NULL DEFAULT '',
    discipline_code      TEXT NOT NULL DEFAULT '',
    is_admin             BOOLEAN NOT NULL DEFAULT FALSE,
    windows_accounts     TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[],
    updated_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (project_id, display_name)
);

CREATE TABLE IF NOT EXISTS sync_packages (
    package_id           UUID NOT NULL,
    model_id             UUID NOT NULL REFERENCES bim_models(id) ON DELETE CASCADE,
    digest               TEXT NOT NULL,
    source_host_app      TEXT NOT NULL DEFAULT 'Navisworks',
    created_by           TEXT NOT NULL DEFAULT '',
    applied_at_utc       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (model_id, package_id)
);

-- D. Auto-Rollup View for Room Clearance
CREATE OR REPLACE VIEW v_room_clearance_rollup AS
SELECT
    r.id,
    r.project_id,
    r.building_id,
    r.floor_id,
    r.code,
    r.room_name,
    r.zone,
    r.manual_status,
    COUNT(i.id) FILTER (WHERE i.is_published)                              AS total_linked_issues,
    COUNT(i.id) FILTER (WHERE i.is_published AND i.status <> 'Closed')     AS active_issue_count,
    COUNT(i.id) FILTER (WHERE i.is_published AND i.status = 'InReview')    AS in_review_issue_count,
    COUNT(img.id) FILTER (WHERE img.image_role = 'After')                  AS verified_after_count,
    CASE
        WHEN COUNT(i.id) FILTER (WHERE i.is_published AND i.status IN ('Open', 'InProgress', 'Pending')) > 0
            THEN 'Hold'
        WHEN r.manual_status = 'Hold'
            THEN 'Hold'
        WHEN COUNT(i.id) FILTER (WHERE i.is_published AND i.status = 'InReview') > 0
            THEN 'In Review'
        ELSE r.manual_status
    END AS effective_status
FROM rooms r
LEFT JOIN issues i ON i.room_id = r.id
LEFT JOIN issue_images img ON img.issue_id = i.id AND img.image_role = 'After'
GROUP BY r.id;
