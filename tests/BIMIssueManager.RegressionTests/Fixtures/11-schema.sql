-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
DROP INDEX IF EXISTS UX_Issues_Source;
DROP INDEX IF EXISTS UX_Issues_ViewpointReference;
DROP INDEX IF EXISTS UX_Issues_IssueNumber;
CREATE TABLE Issues_v11
(
    Id TEXT NOT NULL PRIMARY KEY,
    Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
    Description TEXT NOT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Resolved', 'Closed')),
    Priority TEXT NOT NULL CHECK (Priority IN ('Low', 'Normal', 'High', 'Critical')),
    Assignee TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    SourceType TEXT NOT NULL DEFAULT 'Manual'
        CHECK (SourceType IN ('Manual', 'Clash', 'Bcf', 'Viewpoint')),
    SourceReference TEXT NULL,
    ViewpointReference TEXT NULL,
    DueDate TEXT NULL,
    Level TEXT NOT NULL DEFAULT '',
    Location TEXT NOT NULL DEFAULT '',
    IssueNumber INTEGER NOT NULL DEFAULT 0
);
INSERT INTO Issues_v11
(Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
 SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber)
SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber
FROM Issues;
DROP TABLE Issues;
ALTER TABLE Issues_v11 RENAME TO Issues;
CREATE UNIQUE INDEX UX_Issues_Source
ON Issues (SourceType, SourceReference);
CREATE UNIQUE INDEX UX_Issues_ViewpointReference
ON Issues (ViewpointReference)
WHERE ViewpointReference IS NOT NULL;
CREATE UNIQUE INDEX UX_Issues_IssueNumber
ON Issues (IssueNumber);
UPDATE SchemaInfo SET Version = 11 WHERE Id = 1;

