-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
DROP INDEX UX_Issues_Source;
    DROP INDEX UX_Issues_ViewpointReference;
    CREATE TABLE Issues_v6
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
            CHECK (SourceType IN ('Manual', 'Clash', 'Bcf')),
        SourceReference TEXT NULL,
        ViewpointReference TEXT NULL
    );
    INSERT INTO Issues_v6
    (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
     SourceType, SourceReference, ViewpointReference)
    SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
           SourceType, SourceReference, ViewpointReference
    FROM Issues;
    DROP TABLE Issues;
    ALTER TABLE Issues_v6 RENAME TO Issues;
    CREATE UNIQUE INDEX UX_Issues_Source
    ON Issues (SourceType, SourceReference);
    CREATE UNIQUE INDEX UX_Issues_ViewpointReference
    ON Issues (ViewpointReference)
    WHERE ViewpointReference IS NOT NULL;
    UPDATE SchemaInfo SET Version = 6 WHERE Id = 1;

