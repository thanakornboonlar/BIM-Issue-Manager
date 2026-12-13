using System;
using System.Data.SQLite;
using System.Globalization;
using System.IO;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    /// <summary>Upgrades an existing database atomically to the application's current schema.</summary>
    internal static class IssueDatabaseMigrator
    {
        internal static void Migrate(SQLiteConnection connection, DatabaseOwner owner = null, Action fence = null)
        {
            // One transaction covers every step, including table rebuilds and the version stamp.
            // A failed upgrade leaves the original schema and data available for recovery.
            using (var transaction = connection.BeginTransaction())
            {
                var version = ReadVersion(connection, transaction);
                if (version < 1 || version > IssueDatabase.CurrentSchemaVersion)
                {
                    throw new InvalidDataException("Unsupported issue database schema version: " + version + ".");
                }

                while (version < IssueDatabase.CurrentSchemaVersion)
                {
                    switch (version)
                    {
                        case 1: MigrateVersion1To2(connection, transaction); break;
                        case 2: MigrateVersion2To3(connection, transaction); break;
                        case 3: MigrateVersion3To4(connection, transaction); break;
                        case 4: MigrateVersion4To5(connection, transaction); break;
                        case 5: MigrateVersion5To6(connection, transaction); break;
                        case 6: MigrateVersion6To7(connection, transaction); break;
                        case 7: MigrateVersion7To8(connection, transaction); break;
                        case 8: MigrateVersion8To9(connection, transaction); break;
                        case 9: MigrateVersion9To10(connection, transaction); break;
                        case 10: MigrateVersion10To11(connection, transaction); break;
                        case 11: MigrateVersion11To12(connection, transaction); break;
                        case 12: MigrateVersion12To13(connection, transaction); break;
                        case 13: MigrateVersion13To14(connection, transaction); break;
                        case 14: MigrateVersion14To15(connection, transaction); break;
                        case 15: MigrateVersion15To16(connection, transaction); break;
                        case 16: MigrateVersion16To17(connection, transaction); break;
                        case 17: MigrateVersion17To18(connection, transaction, owner); break;
                        case 18: MigrateVersion18To19(connection, transaction); break;
                        case 19: MigrateVersion19To20(connection, transaction); break;
                        case 20: MigrateVersion20To21(connection, transaction); break;
                        case 21: MigrateVersion21To22(connection, transaction); break;
                        case 22: MigrateVersion22To23(connection, transaction); break;
                        case 23: MigrateVersion23To24(connection, transaction); break;
                        default:
                            throw new InvalidDataException("No migration exists for schema version " + version + ".");
                    }

                    var migratedVersion = ReadVersion(connection, transaction);
                    if (migratedVersion != version + 1)
                    {
                        throw new InvalidDataException("Migration did not advance the schema to the expected version.");
                    }

                    version = migratedVersion;
                }

                if (ReadVersion(connection, transaction) != IssueDatabase.CurrentSchemaVersion)
                {
                    throw new InvalidDataException("Migration did not reach the current database schema.");
                }

                fence?.Invoke();
                transaction.Commit();
            }
        }

        private static void MigrateVersion17To18(SQLiteConnection connection, SQLiteTransaction transaction, DatabaseOwner owner)
        {
            if (owner == null) throw new InvalidDataException("Legacy database requires a model binding.");
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = @"CREATE TABLE DatabaseOwner(Id INTEGER PRIMARY KEY CHECK(Id=1), ModelId TEXT NOT NULL, DatabaseId TEXT NOT NULL, ModelPathHash TEXT NOT NULL, StorageHash TEXT NOT NULL);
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
                    UPDATE SchemaInfo SET Version=18 WHERE Id=1;";
                cmd.ExecuteNonQuery();
            }
            NormalizeSources(connection, transaction);
            owner.Write(connection, transaction);
            using (var origins = connection.CreateCommand())
            {
                origins.Transaction = transaction;
                origins.CommandText = "UPDATE DeletedIssueTombstones SET OriginDatabase=(SELECT DatabaseId FROM DatabaseOwner), OriginModel=(SELECT ModelId FROM DatabaseOwner)";
                origins.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v19: Adds cross-application spatial metadata columns on Issues
        /// (CoordinateMode, normalized PinMetersX/Y/Z, CameraJson, ElementRefsJson).
        /// </summary>
        private static void MigrateVersion18To19(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN CoordinateMode TEXT NOT NULL DEFAULT 'Shared';
                      ALTER TABLE Issues ADD COLUMN PinMetersX REAL NULL;
                      ALTER TABLE Issues ADD COLUMN PinMetersY REAL NULL;
                      ALTER TABLE Issues ADD COLUMN PinMetersZ REAL NULL;
                      ALTER TABLE Issues ADD COLUMN CameraJson TEXT NULL;
                      ALTER TABLE Issues ADD COLUMN ElementRefsJson TEXT NULL;
                      UPDATE SchemaInfo SET Version = 19 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v20: Adds actor attribution columns (CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc)
        /// on Issues and backfills existing rows from IssueHistory / IssueHistoryChanges.
        /// </summary>
        private static void MigrateVersion19To20(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN CreatedBy TEXT NOT NULL DEFAULT '';
                      ALTER TABLE Issues ADD COLUMN UpdatedBy TEXT NOT NULL DEFAULT '';
                      ALTER TABLE Issues ADD COLUMN ClosedBy TEXT NULL;
                      ALTER TABLE Issues ADD COLUMN ClosedAtUtc TEXT NULL;
                      UPDATE Issues
                      SET CreatedBy = COALESCE(
                              (SELECT h.Actor FROM IssueHistory h
                               WHERE h.IssueId = Issues.Id AND h.Action = 'Created'
                               ORDER BY h.OccurredAtUtc ASC, h.rowid ASC
                               LIMIT 1),
                              ''),
                          UpdatedBy = COALESCE(
                              (SELECT h.Actor FROM IssueHistory h
                               WHERE h.IssueId = Issues.Id
                               ORDER BY h.OccurredAtUtc DESC, h.rowid DESC
                               LIMIT 1),
                              ''),
                          ClosedBy = CASE
                              WHEN Status = 'Closed' THEN
                                  COALESCE(
                                      (SELECT h.Actor
                                       FROM IssueHistory h
                                       JOIN IssueHistoryChanges c ON c.HistoryId = h.Id
                                       WHERE h.IssueId = Issues.Id AND c.FieldName = 'Status' AND c.NewValue = 'Closed'
                                       ORDER BY h.OccurredAtUtc DESC, h.rowid DESC
                                       LIMIT 1),
                                      (SELECT h.Actor FROM IssueHistory h
                                       WHERE h.IssueId = Issues.Id AND h.Action = 'Created'
                                       ORDER BY h.OccurredAtUtc ASC, h.rowid ASC
                                       LIMIT 1))
                              ELSE NULL
                          END,
                          ClosedAtUtc = CASE
                              WHEN Status = 'Closed' THEN
                                  COALESCE(
                                      (SELECT h.OccurredAtUtc
                                       FROM IssueHistory h
                                       JOIN IssueHistoryChanges c ON c.HistoryId = h.Id
                                       WHERE h.IssueId = Issues.Id AND c.FieldName = 'Status' AND c.NewValue = 'Closed'
                                       ORDER BY h.OccurredAtUtc DESC, h.rowid DESC
                                       LIMIT 1),
                                      UpdatedAtUtc)
                              ELSE NULL
                          END;
                      UPDATE SchemaInfo SET Version = 20 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v21: Adds ImageRole column ('Before', 'After', or '') on IssueImages and
        /// backfills earliest image as 'Before' and latest distinct image as 'After'.
        /// </summary>
        private static void MigrateVersion20To21(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"ALTER TABLE IssueImages ADD COLUMN ImageRole TEXT NOT NULL DEFAULT '';
                      UPDATE IssueImages
                      SET ImageRole = 'Before'
                      WHERE Id = (
                          SELECT i2.Id
                          FROM IssueImages i2
                          WHERE i2.IssueId = IssueImages.IssueId
                          ORDER BY i2.CreatedAtUtc ASC, i2.DisplayOrder DESC, i2.rowid ASC
                          LIMIT 1
                      );
                      UPDATE IssueImages
                      SET ImageRole = 'After'
                      WHERE ImageRole = ''
                        AND Id = (
                          SELECT i2.Id
                          FROM IssueImages i2
                          WHERE i2.IssueId = IssueImages.IssueId
                            AND i2.ImageRole <> 'Before'
                          ORDER BY i2.CreatedAtUtc DESC, i2.DisplayOrder ASC, i2.rowid DESC
                          LIMIT 1
                      );
                      UPDATE SchemaInfo SET Version = 21 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v22: Adds CloudSyncState (single-row Cloud-Direct revision tracker) and
        /// PendingCloudMutations transactional outbox table for offline/field-level mutations.
        /// </summary>
        private static void MigrateVersion21To22(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS CloudSyncState
                      (
                          Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
                          ProjectId TEXT NOT NULL DEFAULT '',
                          BuildingId TEXT NOT NULL DEFAULT '',
                          LastRevision INTEGER NOT NULL DEFAULT 0,
                          LastSyncedAtUtc TEXT NULL
                      );
                      INSERT OR IGNORE INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastSyncedAtUtc)
                      VALUES (1, '', '', 0, NULL);
                      CREATE TABLE IF NOT EXISTS PendingCloudMutations
                      (
                          Seq INTEGER PRIMARY KEY AUTOINCREMENT,
                          MutationId TEXT NOT NULL UNIQUE,
                          IssueId TEXT NOT NULL,
                          Kind TEXT NOT NULL CHECK (Kind IN ('Upsert', 'Patch', 'Delete', 'Comment', 'Media', 'MediaDelete')),
                          ChangedFieldsJson TEXT NULL,
                          PayloadJson TEXT NULL,
                          CreatedAtUtc TEXT NOT NULL,
                          AttemptCount INTEGER NOT NULL DEFAULT 0,
                          LastError TEXT NULL
                      );
                      CREATE INDEX IF NOT EXISTS IX_PendingCloudMutations_IssueId
                      ON PendingCloudMutations (IssueId);
                      UPDATE SchemaInfo SET Version = 22 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v23: Separates LastPushedRevision from LastRevision (applied), scopes
        /// PendingCloudMutations by ProjectId/BuildingId, and tracks Pending vs InFlight
        /// batch state + MutationVersion to eliminate concurrent outbox edit loss.
        /// </summary>
        private static void MigrateVersion22To23(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"ALTER TABLE CloudSyncState ADD COLUMN LastPushedRevision INTEGER NOT NULL DEFAULT 0;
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
                      UPDATE SchemaInfo SET Version = 23 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v24: Adds QuarantinedCloudMutations (R05 recovery for 403 RBAC/suspended offline work)
        /// and PendingMediaDownloads (R06 durable retry queue for failed image/attachment downloads).
        /// </summary>
        private static void MigrateVersion23To24(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS QuarantinedCloudMutations
                      (
                          Id INTEGER PRIMARY KEY AUTOINCREMENT,
                          MutationId TEXT NOT NULL,
                          ProjectId TEXT NOT NULL DEFAULT '',
                          BuildingId TEXT NOT NULL DEFAULT '',
                          IssueId TEXT NOT NULL,
                          Kind TEXT NOT NULL,
                          ChangedFieldsJson TEXT NULL,
                          PayloadJson TEXT NULL,
                          CreatedAtUtc TEXT NOT NULL,
                          QuarantinedAtUtc TEXT NOT NULL,
                          Reason TEXT NULL,
                          Scope TEXT NOT NULL DEFAULT 'IssueRbac'
                      );
                      CREATE INDEX IF NOT EXISTS IX_QuarantinedCloudMutations_Binding
                      ON QuarantinedCloudMutations (ProjectId, BuildingId, IssueId);
                      CREATE TABLE IF NOT EXISTS PendingMediaDownloads
                      (
                          Id INTEGER PRIMARY KEY AUTOINCREMENT,
                          ProjectId TEXT NOT NULL DEFAULT '',
                          BuildingId TEXT NOT NULL DEFAULT '',
                          IssueId TEXT NOT NULL,
                          MediaId TEXT NOT NULL,
                          Kind TEXT NOT NULL CHECK (Kind IN ('image', 'attachment')),
                          MediaUrl TEXT NOT NULL DEFAULT '',
                          ImageRole TEXT NULL,
                          DisplayOrder INTEGER NOT NULL DEFAULT 0,
                          FileName TEXT NULL,
                          CreatedAtUtc TEXT NOT NULL,
                          AttemptCount INTEGER NOT NULL DEFAULT 0,
                          LastError TEXT NULL,
                          UpdatedAtUtc TEXT NOT NULL,
                          UNIQUE (ProjectId, BuildingId, IssueId, MediaId, Kind)
                      );
                      CREATE INDEX IF NOT EXISTS IX_PendingMediaDownloads_Binding
                      ON PendingMediaDownloads (ProjectId, BuildingId, AttemptCount);
                      UPDATE SchemaInfo SET Version = 24 WHERE Id = 1;";
                cmd.ExecuteNonQuery();
            }
        }

        private static void NormalizeSources(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using var select = connection.CreateCommand();
            select.Transaction = transaction;
            select.CommandText = "SELECT Id,SourceType,SourceReference FROM Issues WHERE SourceReference IS NOT NULL";
            var changes = new System.Collections.Generic.Dictionary<string,string>();
            using (var rows = select.ExecuteReader())
                while (rows.Read())
                {
                    if (!Enum.TryParse(rows.GetString(1), out Domain.IssueSourceType type)) continue;
                    var old = rows.GetString(2);
                    var key = Domain.SourceIdentity.Normalize(type, old);
                    if (old != key) changes.Add(rows.GetString(0), key);
                }
            foreach (var change in changes)
            {
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE Issues SET SourceReference=@key WHERE Id=@id";
                update.Parameters.AddWithValue("@id", change.Key);
                update.Parameters.AddWithValue("@key", change.Value);
                update.ExecuteNonQuery();
            }
        }

        private static int ReadVersion(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT Version FROM SchemaInfo WHERE Id = 1;";
                return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private static void MigrateVersion1To2(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues
                          ADD COLUMN SourceType TEXT NOT NULL DEFAULT 'Manual'
                              CHECK (SourceType IN ('Manual', 'Clash'));
                          ALTER TABLE Issues
                          ADD COLUMN SourceReference TEXT NULL;
                          CREATE UNIQUE INDEX UX_Issues_Source
                          ON Issues (SourceType, SourceReference);
                          UPDATE SchemaInfo SET Version = 2 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion2To3(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues
                          ADD COLUMN ViewpointReference TEXT NULL;
                          CREATE UNIQUE INDEX UX_Issues_ViewpointReference
                          ON Issues (ViewpointReference)
                          WHERE ViewpointReference IS NOT NULL;
                          UPDATE SchemaInfo SET Version = 3 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion3To4(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"CREATE TABLE IssueHistory
                          (
                              Id TEXT NOT NULL PRIMARY KEY,
                              IssueId TEXT NOT NULL,
                              Action TEXT NOT NULL
                                  CHECK (Action IN ('Created', 'Updated', 'ViewpointSaved')),
                              Actor TEXT NOT NULL CHECK (length(trim(Actor)) > 0),
                              OccurredAtUtc TEXT NOT NULL
                          );
                          CREATE TABLE IssueHistoryChanges
                          (
                              HistoryId TEXT NOT NULL,
                              FieldName TEXT NOT NULL,
                              PreviousValue TEXT NULL,
                              NewValue TEXT NULL,
                              PRIMARY KEY (HistoryId, FieldName)
                          );
                          CREATE INDEX IX_IssueHistory_IssueId_OccurredAtUtc
                          ON IssueHistory (IssueId, OccurredAtUtc);
                          UPDATE SchemaInfo SET Version = 4 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion4To5(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"CREATE TABLE IssueImages
                          (
                              Id TEXT NOT NULL PRIMARY KEY,
                              IssueId TEXT NOT NULL,
                              RelativePath TEXT NOT NULL UNIQUE,
                              CreatedAtUtc TEXT NOT NULL
                          );
                          CREATE INDEX IX_IssueImages_IssueId_CreatedAtUtc
                          ON IssueImages (IssueId, CreatedAtUtc);
                          UPDATE SchemaInfo SET Version = 5 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion5To6(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"DROP INDEX UX_Issues_Source;
                          DROP INDEX UX_Issues_ViewpointReference;
                          CREATE TABLE Issues_v6
                          (
                              Id TEXT NOT NULL PRIMARY KEY,
                              Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
                              Description TEXT NOT NULL,
                              Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Resolved', 'Closed')),
                              Priority TEXT NOT NULL CHECK (Priority IN ('Low', 'Normal', 'High', 'Critical')),
                              Assignee TEXT NOT NULL,
                              CreatedAtUtc TEXT NOT NULL,
                              UpdatedAtUtc TEXT NOT NULL,
                              SourceType TEXT NOT NULL DEFAULT 'Manual'
                                  CHECK (SourceType IN ('Manual', 'Clash', 'Bcf')),
                              SourceReference TEXT NULL,
                              ViewpointReference TEXT NULL
                          );
                          INSERT INTO Issues_v6
                          (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                           SourceType, SourceReference, ViewpointReference)
                          SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                 SourceType, SourceReference, ViewpointReference
                          FROM Issues;
                          DROP TABLE Issues;
                          ALTER TABLE Issues_v6 RENAME TO Issues;
                          CREATE UNIQUE INDEX UX_Issues_Source
                          ON Issues (SourceType, SourceReference);
                          CREATE UNIQUE INDEX UX_Issues_ViewpointReference
                          ON Issues (ViewpointReference)
                          WHERE ViewpointReference IS NOT NULL;
                          UPDATE SchemaInfo SET Version = 6 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion6To7(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN DueDate TEXT NULL;
                          UPDATE SchemaInfo SET Version = 7 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion7To8(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN Level TEXT NOT NULL DEFAULT '';
                          ALTER TABLE Issues ADD COLUMN Location TEXT NOT NULL DEFAULT '';
                          UPDATE SchemaInfo SET Version = 8 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion8To9(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues
                      ADD COLUMN IssueNumber INTEGER NOT NULL DEFAULT 0;
                      UPDATE Issues
                      SET IssueNumber =
                          (SELECT COUNT(*)
                           FROM Issues AS earlier
                           WHERE earlier.CreatedAtUtc < Issues.CreatedAtUtc
                              OR (earlier.CreatedAtUtc = Issues.CreatedAtUtc
                                  AND earlier.rowid <= Issues.rowid));
                      CREATE UNIQUE INDEX UX_Issues_IssueNumber
                      ON Issues (IssueNumber);
                      CREATE TABLE IssueNumberSequence
                      (
                          Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
                          NextNumber INTEGER NOT NULL CHECK (NextNumber > 0)
                      );
                      INSERT INTO IssueNumberSequence (Id, NextNumber)
                      SELECT 1, COALESCE(MAX(IssueNumber), 0) + 1
                      FROM Issues;
                      UPDATE SchemaInfo SET Version = 9 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        private static void MigrateVersion9To10(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE IssueImages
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
                      UPDATE SchemaInfo SET Version = 10 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Rebuilds the Issues table so SourceType accepts 'Viewpoint'
        /// (issues created from Navisworks Saved Viewpoints).
        /// </summary>
        private static void MigrateVersion10To11(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"DROP INDEX IF EXISTS UX_Issues_Source;
                      DROP INDEX IF EXISTS UX_Issues_ViewpointReference;
                      DROP INDEX IF EXISTS UX_Issues_IssueNumber;
                      CREATE TABLE Issues_v11
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
                          Description TEXT NOT NULL,
                          Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Resolved', 'Closed')),
                          Priority TEXT NOT NULL CHECK (Priority IN ('Low', 'Normal', 'High', 'Critical')),
                          Assignee TEXT NOT NULL,
                          CreatedAtUtc TEXT NOT NULL,
                          UpdatedAtUtc TEXT NOT NULL,
                          SourceType TEXT NOT NULL DEFAULT 'Manual'
                              CHECK (SourceType IN ('Manual', 'Clash', 'Bcf', 'Viewpoint')),
                          SourceReference TEXT NULL,
                          ViewpointReference TEXT NULL,
                          DueDate TEXT NULL,
                          Level TEXT NOT NULL DEFAULT '',
                          Location TEXT NOT NULL DEFAULT '',
                          IssueNumber INTEGER NOT NULL DEFAULT 0
                      );
                      INSERT INTO Issues_v11
                      (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber)
                      SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                             SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber
                      FROM Issues;
                      DROP TABLE Issues;
                      ALTER TABLE Issues_v11 RENAME TO Issues;
                      CREATE UNIQUE INDEX UX_Issues_Source
                      ON Issues (SourceType, SourceReference);
                      CREATE UNIQUE INDEX UX_Issues_ViewpointReference
                      ON Issues (ViewpointReference)
                      WHERE ViewpointReference IS NOT NULL;
                      CREATE UNIQUE INDEX UX_Issues_IssueNumber
                      ON Issues (IssueNumber);
                      UPDATE SchemaInfo SET Version = 11 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Adds RootCause, 3D pushpin coordinates, and the IssueComments table.
        /// </summary>
        private static void MigrateVersion11To12(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN RootCause TEXT NOT NULL DEFAULT '';
                      ALTER TABLE Issues ADD COLUMN PinX REAL NULL;
                      ALTER TABLE Issues ADD COLUMN PinY REAL NULL;
                      ALTER TABLE Issues ADD COLUMN PinZ REAL NULL;
                      CREATE TABLE IF NOT EXISTS IssueComments
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          IssueId TEXT NOT NULL,
                          Author TEXT NOT NULL CHECK (length(trim(Author)) > 0),
                          Body TEXT NOT NULL CHECK (length(trim(Body)) > 0),
                          CreatedAtUtc TEXT NOT NULL
                      );
                      CREATE INDEX IF NOT EXISTS IX_IssueComments_IssueId_CreatedAtUtc
                      ON IssueComments (IssueId, CreatedAtUtc);
                      UPDATE SchemaInfo SET Version = 12 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Adds IssueType, IssueSubtype, StartDate, IsPublished and the IssueWatchers table.
        /// </summary>
        private static void MigrateVersion12To13(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"ALTER TABLE Issues ADD COLUMN IssueType TEXT NOT NULL DEFAULT '';
                      ALTER TABLE Issues ADD COLUMN IssueSubtype TEXT NOT NULL DEFAULT '';
                      ALTER TABLE Issues ADD COLUMN StartDate TEXT NULL;
                      ALTER TABLE Issues ADD COLUMN IsPublished INTEGER NOT NULL DEFAULT 1;
                      CREATE TABLE IF NOT EXISTS IssueWatchers
                      (
                          IssueId TEXT NOT NULL,
                          WatcherName TEXT NOT NULL CHECK (length(trim(WatcherName)) > 0),
                          PRIMARY KEY (IssueId, WatcherName)
                      );
                      CREATE INDEX IF NOT EXISTS IX_IssueWatchers_WatcherName
                      ON IssueWatchers (WatcherName);
                      UPDATE SchemaInfo SET Version = 13 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Adds CustomFieldDefinitions, IssueCustomFieldValues, and IssueAttachments tables.
        /// </summary>
        private static void MigrateVersion13To14(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"CREATE TABLE IF NOT EXISTS CustomFieldDefinitions
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          Name TEXT NOT NULL UNIQUE CHECK (length(trim(Name)) > 0),
                          FieldType TEXT NOT NULL CHECK (FieldType IN ('Text', 'Dropdown', 'Number', 'Date', 'Checkbox')),
                          OptionsText TEXT NOT NULL DEFAULT '',
                          DisplayOrder INTEGER NOT NULL DEFAULT 0,
                          IsRequired INTEGER NOT NULL DEFAULT 0,
                          IsActive INTEGER NOT NULL DEFAULT 1,
                          CreatedAtUtc TEXT NOT NULL
                      );
                      CREATE TABLE IF NOT EXISTS IssueCustomFieldValues
                      (
                          IssueId TEXT NOT NULL,
                          FieldId TEXT NOT NULL,
                          ValueText TEXT NOT NULL DEFAULT '',
                          PRIMARY KEY (IssueId, FieldId)
                      );
                      CREATE INDEX IF NOT EXISTS IX_IssueCustomFieldValues_FieldId
                      ON IssueCustomFieldValues (FieldId);
                      CREATE TABLE IF NOT EXISTS IssueAttachments
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          IssueId TEXT NOT NULL,
                          OriginalFileName TEXT NOT NULL CHECK (length(trim(OriginalFileName)) > 0),
                          RelativePath TEXT NOT NULL,
                          FileSizeBytes INTEGER NOT NULL CHECK (FileSizeBytes >= 0),
                          CreatedAtUtc TEXT NOT NULL
                      );
                      CREATE INDEX IF NOT EXISTS IX_IssueAttachments_IssueId
                      ON IssueAttachments (IssueId, CreatedAtUtc);
                      UPDATE SchemaInfo SET Version = 14 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v15: SavedFilterViews table for persistent one-click filter presets.
        /// </summary>
        private static void MigrateVersion14To15(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"CREATE TABLE IF NOT EXISTS SavedFilterViews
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
                      UPDATE SchemaInfo SET Version = 15 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v16: SyncHistoryLog &amp; DeletedIssueTombstones for .bimsync delta exchange.
        /// </summary>
        private static void MigrateVersion15To16(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"CREATE TABLE IF NOT EXISTS SyncHistoryLog
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          Direction TEXT NOT NULL CHECK (Direction IN ('Export', 'Import')),
                          PartnerOrFile TEXT NOT NULL DEFAULT '',
                          PackageId TEXT NOT NULL DEFAULT '',
                          OccurredAtUtc TEXT NOT NULL,
                          ItemSummary TEXT NOT NULL DEFAULT '',
                          WatermarkUtc TEXT NULL
                      );
                      CREATE INDEX IF NOT EXISTS IX_SyncHistoryLog_OccurredAtUtc
                      ON SyncHistoryLog (OccurredAtUtc DESC);
                      CREATE TABLE IF NOT EXISTS DeletedIssueTombstones
                      (
                          IssueId TEXT NOT NULL PRIMARY KEY,
                          Title TEXT NOT NULL DEFAULT '',
                          DisplayId TEXT NOT NULL DEFAULT '',
                          DeletedBy TEXT NOT NULL DEFAULT '',
                          DeletedAtUtc TEXT NOT NULL
                      );
                      UPDATE SchemaInfo SET Version = 16 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Schema v17: Updates Issues.Status constraint to the 5 workflow statuses
        /// (Open, InProgress, Pending, InReview, Closed), converts legacy 'Resolved' rows
        /// to 'Closed', and adds ClashTestSnapshots for multi-building Meeting Packs.
        /// </summary>
        private static void MigrateVersion16To17(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"DROP INDEX IF EXISTS UX_Issues_Source;
                      DROP INDEX IF EXISTS UX_Issues_ViewpointReference;
                      DROP INDEX IF EXISTS UX_Issues_IssueNumber;
                      CREATE TABLE Issues_v17
                      (
                          Id TEXT NOT NULL PRIMARY KEY,
                          Title TEXT NOT NULL CHECK (length(trim(Title)) > 0),
                          Description TEXT NOT NULL,
                          Status TEXT NOT NULL CHECK (Status IN ('Open', 'InProgress', 'Pending', 'InReview', 'Closed')),
                          Priority TEXT NOT NULL CHECK (Priority IN ('Low', 'Normal', 'High', 'Critical')),
                          Assignee TEXT NOT NULL,
                          CreatedAtUtc TEXT NOT NULL,
                          UpdatedAtUtc TEXT NOT NULL,
                          SourceType TEXT NOT NULL DEFAULT 'Manual'
                              CHECK (SourceType IN ('Manual', 'Clash', 'Bcf', 'Viewpoint')),
                          SourceReference TEXT NULL,
                          ViewpointReference TEXT NULL,
                          DueDate TEXT NULL,
                          Level TEXT NOT NULL DEFAULT '',
                          Location TEXT NOT NULL DEFAULT '',
                          IssueNumber INTEGER NOT NULL DEFAULT 0,
                          RootCause TEXT NOT NULL DEFAULT '',
                          PinX REAL NULL,
                          PinY REAL NULL,
                          PinZ REAL NULL,
                          IssueType TEXT NOT NULL DEFAULT '',
                          IssueSubtype TEXT NOT NULL DEFAULT '',
                          StartDate TEXT NULL,
                          IsPublished INTEGER NOT NULL DEFAULT 1
                      );
                      INSERT INTO Issues_v17
                      (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                       IssueNumber, RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished)
                      SELECT Id, Title, Description,
                             CASE WHEN Status = 'Resolved' THEN 'Closed' ELSE Status END,
                             Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                             SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                             IssueNumber, RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished
                      FROM Issues;
                      DROP TABLE Issues;
                      ALTER TABLE Issues_v17 RENAME TO Issues;
                      CREATE UNIQUE INDEX UX_Issues_Source
                      ON Issues (SourceType, SourceReference);
                      CREATE UNIQUE INDEX UX_Issues_ViewpointReference
                      ON Issues (ViewpointReference)
                      WHERE ViewpointReference IS NOT NULL;
                      CREATE UNIQUE INDEX UX_Issues_IssueNumber
                      ON Issues (IssueNumber);
                      CREATE TABLE IF NOT EXISTS ClashTestSnapshots
                      (
                          TestOrder INTEGER NOT NULL,
                          TestGuid TEXT NOT NULL PRIMARY KEY,
                          TestName TEXT NOT NULL DEFAULT '',
                          ClashType TEXT NOT NULL DEFAULT 'Hard',
                          ToleranceMm REAL NOT NULL DEFAULT 0,
                          Priority TEXT NOT NULL DEFAULT 'Medium',
                          NewCount INTEGER NOT NULL DEFAULT 0,
                          ActiveCount INTEGER NOT NULL DEFAULT 0,
                          ReviewedCount INTEGER NOT NULL DEFAULT 0,
                          ApprovedCount INTEGER NOT NULL DEFAULT 0,
                          ResolvedCount INTEGER NOT NULL DEFAULT 0,
                          CapturedAtUtc TEXT NOT NULL
                      );
                      UPDATE SchemaInfo SET Version = 17 WHERE Id = 1;";
                command.ExecuteNonQuery();
            }
        }
    }
}

