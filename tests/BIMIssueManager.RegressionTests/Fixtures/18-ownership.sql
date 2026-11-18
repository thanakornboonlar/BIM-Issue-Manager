-- Frozen ownership schema. The test supplies the owner of its temporary directory.
CREATE TABLE DatabaseOwner(Id INTEGER PRIMARY KEY CHECK(Id=1), ModelId TEXT NOT NULL, DatabaseId TEXT NOT NULL, ModelPathHash TEXT NOT NULL, StorageHash TEXT NOT NULL);
CREATE TABLE StorageTransfer(Id INTEGER PRIMARY KEY CHECK(Id=1), Destination TEXT NOT NULL, TargetModel TEXT NOT NULL, Published INTEGER NOT NULL DEFAULT 0);
CREATE TABLE IdentityHistory(Id TEXT PRIMARY KEY, Kind TEXT NOT NULL, PreviousDatabaseId TEXT NOT NULL, PreviousModelId TEXT NOT NULL, PreviousStorage TEXT NOT NULL, CreatedUtc TEXT NOT NULL);
CREATE TABLE OwnedViewpoints(IssueId TEXT PRIMARY KEY, ViewpointId TEXT NOT NULL UNIQUE);
CREATE TABLE BcfTopics(Id TEXT PRIMARY KEY, Digest TEXT NOT NULL);
CREATE TABLE SyncPackages(Id TEXT PRIMARY KEY, Digest TEXT NOT NULL);
ALTER TABLE DeletedIssueTombstones ADD COLUMN OriginDatabase TEXT;
ALTER TABLE DeletedIssueTombstones ADD COLUMN OriginModel TEXT;
ALTER TABLE DeletedIssueTombstones ADD COLUMN SourceType TEXT;
ALTER TABLE DeletedIssueTombstones ADD COLUMN SourceReference TEXT;
CREATE TRIGGER PreventIssueResurrection BEFORE INSERT ON Issues WHEN EXISTS
(SELECT 1 FROM DeletedIssueTombstones WHERE IssueId=NEW.Id OR
(SourceReference<>'' AND SourceType=NEW.SourceType AND (SourceReference=NEW.SourceReference OR
                                    (SourceType='Clash' AND NEW.SourceReference LIKE 'ClashGroup/%' AND SourceReference='Clash/' || substr(NEW.SourceReference,12)))))
BEGIN SELECT RAISE(ABORT,'Deleted issue identity cannot be reused'); END;
UPDATE SchemaInfo SET Version=18 WHERE Id=1;
