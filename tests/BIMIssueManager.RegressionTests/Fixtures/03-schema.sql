-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues
    ADD COLUMN ViewpointReference TEXT NULL;
    CREATE UNIQUE INDEX UX_Issues_ViewpointReference
    ON Issues (ViewpointReference)
    WHERE ViewpointReference IS NOT NULL;
    UPDATE SchemaInfo SET Version = 3 WHERE Id = 1;

