-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
CREATE TABLE IF NOT EXISTS SyncHistoryLog
(
    Id TEXT NOT NULL PRIMARY KEY,
    Direction TEXT NOT NULL CHECK (Direction IN ('Export', 'Import')),
    PartnerOrFile TEXT NOT NULL DEFAULT '',
    PackageId TEXT NOT NULL DEFAULT '',
    OccurredAtUtc TEXT NOT NULL,
    ItemSummary TEXT NOT NULL DEFAULT '',
    WatermarkUtc TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_SyncHistoryLog_OccurredAtUtc
ON SyncHistoryLog (OccurredAtUtc DESC);
CREATE TABLE IF NOT EXISTS DeletedIssueTombstones
(
    IssueId TEXT NOT NULL PRIMARY KEY,
    Title TEXT NOT NULL DEFAULT '',
    DisplayId TEXT NOT NULL DEFAULT '',
    DeletedBy TEXT NOT NULL DEFAULT '',
    DeletedAtUtc TEXT NOT NULL
);
UPDATE SchemaInfo SET Version = 16 WHERE Id = 1;

