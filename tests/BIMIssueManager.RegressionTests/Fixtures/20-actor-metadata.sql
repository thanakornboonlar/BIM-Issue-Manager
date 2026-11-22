ALTER TABLE Issues ADD COLUMN CreatedBy TEXT NOT NULL DEFAULT '';
ALTER TABLE Issues ADD COLUMN UpdatedBy TEXT NOT NULL DEFAULT '';
ALTER TABLE Issues ADD COLUMN ClosedBy TEXT NULL;
ALTER TABLE Issues ADD COLUMN ClosedAtUtc TEXT NULL;
UPDATE Issues
SET CreatedBy = COALESCE((SELECT h.Actor FROM IssueHistory h WHERE h.IssueId = Issues.Id AND h.Action = 'Created' ORDER BY h.OccurredAtUtc ASC, h.rowid ASC LIMIT 1), ''),
    UpdatedBy = COALESCE((SELECT h.Actor FROM IssueHistory h WHERE h.IssueId = Issues.Id ORDER BY h.OccurredAtUtc DESC, h.rowid DESC LIMIT 1), ''),
    ClosedBy = CASE WHEN Status = 'Closed' THEN COALESCE((SELECT h.Actor FROM IssueHistory h JOIN IssueHistoryChanges c ON c.HistoryId = h.Id WHERE h.IssueId = Issues.Id AND c.FieldName = 'Status' AND c.NewValue = 'Closed' ORDER BY h.OccurredAtUtc DESC, h.rowid DESC LIMIT 1), (SELECT h.Actor FROM IssueHistory h WHERE h.IssueId = Issues.Id AND h.Action = 'Created' ORDER BY h.OccurredAtUtc ASC, h.rowid ASC LIMIT 1)) ELSE NULL END,
    ClosedAtUtc = CASE WHEN Status = 'Closed' THEN COALESCE((SELECT h.OccurredAtUtc FROM IssueHistory h JOIN IssueHistoryChanges c ON c.HistoryId = h.Id WHERE h.IssueId = Issues.Id AND c.FieldName = 'Status' AND c.NewValue = 'Closed' ORDER BY h.OccurredAtUtc DESC, h.rowid DESC LIMIT 1), UpdatedAtUtc) ELSE NULL END;
UPDATE SchemaInfo SET Version = 20 WHERE Id = 1;
