-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
CREATE TABLE IF NOT EXISTS SavedFilterViews
(
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE CHECK (length(trim(Name)) > 0),
    IconTag TEXT NOT NULL DEFAULT '',
    SearchText TEXT NOT NULL DEFAULT '',
    StatusesCsv TEXT NOT NULL DEFAULT '',
    PrioritiesCsv TEXT NOT NULL DEFAULT '',
    AssigneesCsv TEXT NOT NULL DEFAULT '',
    DueFiltersCsv TEXT NOT NULL DEFAULT '',
    SourcesCsv TEXT NOT NULL DEFAULT '',
    TypesCsv TEXT NOT NULL DEFAULT '',
    VisibilityCsv TEXT NOT NULL DEFAULT '',
    WatchersCsv TEXT NOT NULL DEFAULT '',
    DisplayOrder INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc TEXT NOT NULL
);
UPDATE SchemaInfo SET Version = 15 WHERE Id = 1;

