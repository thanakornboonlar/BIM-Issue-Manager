-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues
    ADD COLUMN SourceType TEXT NOT NULL DEFAULT 'Manual'
        CHECK (SourceType IN ('Manual', 'Clash'));
    ALTER TABLE Issues
    ADD COLUMN SourceReference TEXT NULL;
    CREATE UNIQUE INDEX UX_Issues_Source
    ON Issues (SourceType, SourceReference);
    UPDATE SchemaInfo SET Version = 2 WHERE Id = 1;

