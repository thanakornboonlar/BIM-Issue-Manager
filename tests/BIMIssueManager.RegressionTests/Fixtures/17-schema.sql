-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
DROP INDEX IF EXISTS UX_Issues_Source;
DROP INDEX IF EXISTS UX_Issues_ViewpointReference;
DROP INDEX IF EXISTS UX_Issues_IssueNumber;
CREATE TABLE Issues_v17
(
    Id TEXT NOT NULL PRIMARY KEY,
    Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
    Description TEXT NOT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Pending', 'InReview', 'Closed')),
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
    IssueNumber INTEGER NOT NULL DEFAULT 0,
    RootCause TEXT NOT NULL DEFAULT '',
    PinX REAL NULL,
    PinY REAL NULL,
    PinZ REAL NULL,
    IssueType TEXT NOT NULL DEFAULT '',
    IssueSubtype TEXT NOT NULL DEFAULT '',
    StartDate TEXT NULL,
    IsPublished INTEGER NOT NULL DEFAULT 1
);
INSERT INTO Issues_v17
(Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
 SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
 IssueNumber, RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished)
SELECT Id, Title, Description,
       CASE WHEN Status = 'Resolved' THEN 'Closed' ELSE Status END,
       Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
       IssueNumber, RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished
FROM Issues;
DROP TABLE Issues;
ALTER TABLE Issues_v17 RENAME TO Issues;
CREATE UNIQUE INDEX UX_Issues_Source
ON Issues (SourceType, SourceReference);
CREATE UNIQUE INDEX UX_Issues_ViewpointReference
ON Issues (ViewpointReference)
WHERE ViewpointReference IS NOT NULL;
CREATE UNIQUE INDEX UX_Issues_IssueNumber
ON Issues (IssueNumber);
CREATE TABLE IF NOT EXISTS ClashTestSnapshots
(
    TestOrder INTEGER NOT NULL,
    TestGuid TEXT NOT NULL PRIMARY KEY,
    TestName TEXT NOT NULL DEFAULT '',
    ClashType TEXT NOT NULL DEFAULT 'Hard',
    ToleranceMm REAL NOT NULL DEFAULT 0,
    Priority TEXT NOT NULL DEFAULT 'Medium',
    NewCount INTEGER NOT NULL DEFAULT 0,
    ActiveCount INTEGER NOT NULL DEFAULT 0,
    ReviewedCount INTEGER NOT NULL DEFAULT 0,
    ApprovedCount INTEGER NOT NULL DEFAULT 0,
    ResolvedCount INTEGER NOT NULL DEFAULT 0,
    CapturedAtUtc TEXT NOT NULL
);
UPDATE SchemaInfo SET Version = 17 WHERE Id = 1;

