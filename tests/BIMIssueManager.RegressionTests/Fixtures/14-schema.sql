-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
CREATE TABLE IF NOT EXISTS CustomFieldDefinitions
(
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE CHECK (length(trim(Name)) > 0),
    FieldType TEXT NOT NULL CHECK (FieldType IN ('Text', 'Dropdown', 'Number', 'Date', 'Checkbox')),
    OptionsText TEXT NOT NULL DEFAULT '',
    DisplayOrder INTEGER NOT NULL DEFAULT 0,
    IsRequired INTEGER NOT NULL DEFAULT 0,
    IsActive INTEGER NOT NULL DEFAULT 1,
    CreatedAtUtc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS IssueCustomFieldValues
(
    IssueId TEXT NOT NULL,
    FieldId TEXT NOT NULL,
    ValueText TEXT NOT NULL DEFAULT '',
    PRIMARY KEY (IssueId, FieldId)
);
CREATE INDEX IF NOT EXISTS IX_IssueCustomFieldValues_FieldId
ON IssueCustomFieldValues (FieldId);
CREATE TABLE IF NOT EXISTS IssueAttachments
(
    Id TEXT NOT NULL PRIMARY KEY,
    IssueId TEXT NOT NULL,
    OriginalFileName TEXT NOT NULL CHECK (length(trim(OriginalFileName)) > 0),
    RelativePath TEXT NOT NULL,
    FileSizeBytes INTEGER NOT NULL CHECK (FileSizeBytes >= 0),
    CreatedAtUtc TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_IssueAttachments_IssueId
ON IssueAttachments (IssueId, CreatedAtUtc);
UPDATE SchemaInfo SET Version = 14 WHERE Id = 1;

