-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues
ADD COLUMN IssueNumber INTEGER NOT NULL DEFAULT 0;
UPDATE Issues
SET IssueNumber =
    (SELECT COUNT(*)
     FROM Issues AS earlier
     WHERE earlier.CreatedAtUtc < Issues.CreatedAtUtc
        OR (earlier.CreatedAtUtc = Issues.CreatedAtUtc
            AND earlier.rowid <= Issues.rowid));
CREATE UNIQUE INDEX UX_Issues_IssueNumber
ON Issues (IssueNumber);
CREATE TABLE IssueNumberSequence
(
    Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
    NextNumber INTEGER NOT NULL CHECK (NextNumber > 0)
);
INSERT INTO IssueNumberSequence (Id, NextNumber)
SELECT 1, COALESCE(MAX(IssueNumber), 0) + 1
FROM Issues;
UPDATE SchemaInfo SET Version = 9 WHERE Id = 1;

