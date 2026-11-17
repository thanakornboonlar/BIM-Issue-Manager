-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
CREATE TABLE IssueHistory
    (
        Id TEXT NOT NULL PRIMARY KEY,
        IssueId TEXT NOT NULL,
        Action TEXT NOT NULL
            CHECK (Action IN ('Created', 'Updated', 'ViewpointSaved')),
        Actor TEXT NOT NULL CHECK (length(trim(Actor)) > 0),
        OccurredAtUtc TEXT NOT NULL
    );
    CREATE TABLE IssueHistoryChanges
    (
        HistoryId TEXT NOT NULL,
        FieldName TEXT NOT NULL,
        PreviousValue TEXT NULL,
        NewValue TEXT NULL,
        PRIMARY KEY (HistoryId, FieldName)
    );
    CREATE INDEX IX_IssueHistory_IssueId_OccurredAtUtc
    ON IssueHistory (IssueId, OccurredAtUtc);
    UPDATE SchemaInfo SET Version = 4 WHERE Id = 1;

