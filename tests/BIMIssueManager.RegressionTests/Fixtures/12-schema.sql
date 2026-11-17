-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues ADD COLUMN RootCause TEXT NOT NULL DEFAULT '';
ALTER TABLE Issues ADD COLUMN PinX REAL NULL;
ALTER TABLE Issues ADD COLUMN PinY REAL NULL;
ALTER TABLE Issues ADD COLUMN PinZ REAL NULL;
CREATE TABLE IF NOT EXISTS IssueComments
(
    Id TEXT NOT NULL PRIMARY KEY,
    IssueId TEXT NOT NULL,
    Author TEXT NOT NULL CHECK (length(trim(Author)) > 0),
    Body TEXT NOT NULL CHECK (length(trim(Body)) > 0),
    CreatedAtUtc TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_IssueComments_IssueId_CreatedAtUtc
ON IssueComments (IssueId, CreatedAtUtc);
UPDATE SchemaInfo SET Version = 12 WHERE Id = 1;

