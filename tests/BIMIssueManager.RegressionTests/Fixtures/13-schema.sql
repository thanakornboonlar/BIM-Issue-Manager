-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues ADD COLUMN IssueType TEXT NOT NULL DEFAULT '';
ALTER TABLE Issues ADD COLUMN IssueSubtype TEXT NOT NULL DEFAULT '';
ALTER TABLE Issues ADD COLUMN StartDate TEXT NULL;
ALTER TABLE Issues ADD COLUMN IsPublished INTEGER NOT NULL DEFAULT 1;
CREATE TABLE IF NOT EXISTS IssueWatchers
(
    IssueId TEXT NOT NULL,
    WatcherName TEXT NOT NULL CHECK (length(trim(WatcherName)) > 0),
    PRIMARY KEY (IssueId, WatcherName)
);
CREATE INDEX IF NOT EXISTS IX_IssueWatchers_WatcherName
ON IssueWatchers (WatcherName);
UPDATE SchemaInfo SET Version = 13 WHERE Id = 1;

