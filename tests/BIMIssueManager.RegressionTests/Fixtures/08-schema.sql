-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE Issues ADD COLUMN Level TEXT NOT NULL DEFAULT '';
    ALTER TABLE Issues ADD COLUMN Location TEXT NOT NULL DEFAULT '';
    UPDATE SchemaInfo SET Version = 8 WHERE Id = 1;

