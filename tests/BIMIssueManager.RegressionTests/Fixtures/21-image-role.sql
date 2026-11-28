ALTER TABLE IssueImages ADD COLUMN ImageRole TEXT NOT NULL DEFAULT '';
UPDATE IssueImages
SET ImageRole = 'Before'
WHERE Id = (
    SELECT i2.Id
    FROM IssueImages i2
    WHERE i2.IssueId = IssueImages.IssueId
    ORDER BY i2.CreatedAtUtc ASC, i2.DisplayOrder DESC, i2.Id ASC
    LIMIT 1
);
UPDATE IssueImages
SET ImageRole = 'After'
WHERE Id = (
    SELECT i2.Id
    FROM IssueImages i2
    WHERE i2.IssueId = IssueImages.IssueId
      AND i2.ImageRole != 'Before'
    ORDER BY i2.CreatedAtUtc DESC, i2.DisplayOrder ASC, i2.Id DESC
    LIMIT 1
);
UPDATE SchemaInfo SET Version = 21 WHERE Id = 1;
