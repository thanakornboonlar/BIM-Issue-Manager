-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues ADD COLUMN DueDate TEXT NULL;
    UPDATE SchemaInfo SET Version = 7 WHERE Id = 1;

