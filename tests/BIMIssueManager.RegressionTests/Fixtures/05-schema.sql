-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
CREATE TABLE IssueImages
    (
        Id TEXT NOT NULL PRIMARY KEY,
        IssueId TEXT NOT NULL,
        RelativePath TEXT NOT NULL UNIQUE,
        CreatedAtUtc TEXT NOT NULL
    );
    CREATE INDEX IX_IssueImages_IssueId_CreatedAtUtc
    ON IssueImages (IssueId, CreatedAtUtc);
    UPDATE SchemaInfo SET Version = 5 WHERE Id = 1;

