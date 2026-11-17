-- Frozen historical schema SQL, captured before the central runner refactor.
-- Used only to construct old backups; tests never call production migrations to prepare inputs.
ALTER TABLE IssueImages
ADD COLUMN DisplayOrder INTEGER NOT NULL DEFAULT 0;
UPDATE IssueImages
SET DisplayOrder =
    (SELECT COUNT(*)
     FROM IssueImages AS newer
     WHERE newer.IssueId = IssueImages.IssueId
       AND (newer.CreatedAtUtc > IssueImages.CreatedAtUtc
            OR (newer.CreatedAtUtc = IssueImages.CreatedAtUtc
                AND newer.rowid > IssueImages.rowid)));
CREATE INDEX IX_IssueImages_IssueId_DisplayOrder
ON IssueImages (IssueId, DisplayOrder);
UPDATE SchemaInfo SET Version = 10 WHERE Id = 1;

