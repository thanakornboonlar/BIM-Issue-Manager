ALTER TABLE CloudSyncState ADD COLUMN LastPushedRevision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE PendingCloudMutations ADD COLUMN ProjectId TEXT NOT NULL DEFAULT '';
ALTER TABLE PendingCloudMutations ADD COLUMN BuildingId TEXT NOT NULL DEFAULT '';
ALTER TABLE PendingCloudMutations ADD COLUMN State TEXT NOT NULL DEFAULT 'Pending' CHECK (State IN ('Pending', 'InFlight'));
ALTER TABLE PendingCloudMutations ADD COLUMN InFlightBatchId TEXT NULL;
ALTER TABLE PendingCloudMutations ADD COLUMN MutationVersion INTEGER NOT NULL DEFAULT 1;
CREATE INDEX IF NOT EXISTS IX_PendingCloudMutations_BindingState
ON PendingCloudMutations (ProjectId, BuildingId, State, Seq);
UPDATE PendingCloudMutations
SET ProjectId = COALESCE((SELECT ProjectId FROM CloudSyncState WHERE Id = 1), ''),
    BuildingId = COALESCE((SELECT BuildingId FROM CloudSyncState WHERE Id = 1), '')
WHERE ProjectId = '' AND BuildingId = '';
UPDATE SchemaInfo SET Version = 23 WHERE Id = 1;
