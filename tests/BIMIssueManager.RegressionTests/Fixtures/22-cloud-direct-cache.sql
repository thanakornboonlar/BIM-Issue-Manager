CREATE TABLE IF NOT EXISTS CloudSyncState
(
    Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
    ProjectId TEXT NOT NULL DEFAULT '',
    BuildingId TEXT NOT NULL DEFAULT '',
    LastRevision INTEGER NOT NULL DEFAULT 0,
    LastSyncedAtUtc TEXT NULL
);
INSERT OR IGNORE INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastSyncedAtUtc)
VALUES (1, '', '', 0, NULL);
CREATE TABLE IF NOT EXISTS PendingCloudMutations
(
    Seq INTEGER PRIMARY KEY AUTOINCREMENT,
    MutationId TEXT NOT NULL UNIQUE,
    IssueId TEXT NOT NULL,
    Kind TEXT NOT NULL CHECK (Kind IN ('Upsert', 'Patch', 'Delete', 'Comment', 'Media', 'MediaDelete')),
    ChangedFieldsJson TEXT NULL,
    PayloadJson TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    AttemptCount INTEGER NOT NULL DEFAULT 0,
    LastError TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_PendingCloudMutations_IssueId
ON PendingCloudMutations (IssueId);
UPDATE SchemaInfo SET Version = 22 WHERE Id = 1;
