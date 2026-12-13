CREATE TABLE IF NOT EXISTS QuarantinedCloudMutations
(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    MutationId TEXT NOT NULL,
    ProjectId TEXT NOT NULL DEFAULT '',
    BuildingId TEXT NOT NULL DEFAULT '',
    IssueId TEXT NOT NULL,
    Kind TEXT NOT NULL,
    ChangedFieldsJson TEXT NULL,
    PayloadJson TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    QuarantinedAtUtc TEXT NOT NULL,
    Reason TEXT NULL,
    Scope TEXT NOT NULL DEFAULT 'IssueRbac'
);
CREATE INDEX IF NOT EXISTS IX_QuarantinedCloudMutations_Binding
ON QuarantinedCloudMutations (ProjectId, BuildingId, IssueId);
CREATE TABLE IF NOT EXISTS PendingMediaDownloads
(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ProjectId TEXT NOT NULL DEFAULT '',
    BuildingId TEXT NOT NULL DEFAULT '',
    IssueId TEXT NOT NULL,
    MediaId TEXT NOT NULL,
    Kind TEXT NOT NULL CHECK (Kind IN ('image', 'attachment')),
    MediaUrl TEXT NOT NULL DEFAULT '',
    ImageRole TEXT NULL,
    DisplayOrder INTEGER NOT NULL DEFAULT 0,
    FileName TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    AttemptCount INTEGER NOT NULL DEFAULT 0,
    LastError TEXT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    UNIQUE (ProjectId, BuildingId, IssueId, MediaId, Kind)
);
CREATE INDEX IF NOT EXISTS IX_PendingMediaDownloads_Binding
ON PendingMediaDownloads (ProjectId, BuildingId, AttemptCount);
UPDATE SchemaInfo SET Version = 24 WHERE Id = 1;
