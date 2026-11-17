-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
PRAGMA journal_mode = DELETE;
CREATE TABLE IF NOT EXISTS SchemaInfo
(
    Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
    Version INTEGER NOT NULL
);
INSERT OR IGNORE INTO SchemaInfo (Id, Version) VALUES (1, 1);
CREATE TABLE IF NOT EXISTS Issues
(
    Id TEXT NOT NULL PRIMARY KEY,
    Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
    Description TEXT NOT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Resolved', 'Closed')),
    Priority TEXT NOT NULL CHECK (Priority IN ('Low', 'Normal', 'High', 'Critical')),
    Assignee TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL
);

