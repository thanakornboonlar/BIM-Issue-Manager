using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Backup
{
    internal sealed class IssueBackupService
    {
        private const int BackupFormatVersion = 2;
        private const int DatabaseSchemaVersion = IssueDatabase.CurrentSchemaVersion;
        private const int MaximumArchiveEntries = 100000;
        private const long MaximumEntryBytes = 1024L * 1024 * 1024;
        private const long MaximumExpandedBytes = 4L * 1024 * 1024 * 1024;
        private const long MaximumManifestBytes = 1024L * 1024;

        private readonly IssueDatabase _database;
        private readonly string _modelKeyHash;
        private readonly string _legacyPathHash;

        internal Domain.CloudSyncRecoveryResetResult LastRestoreSyncReset { get; private set; }

        public IssueBackupService(IssueDatabase database, string modelKey)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _modelKeyHash = IssueDatabase.GetModelKeyHash(modelKey);
            _legacyPathHash = DatabaseStorageResolver.LegacyPathHash(modelKey);
            if (_modelKeyHash != database.ModelKeyHash) throw new InvalidDataException("Wrong model for backup service.");
        }

        public void CreateBackup(string filePath)
        {
            using var operation = _database.BeginWrite();
            var fullPath = GetBackupPath(filePath);
            var directory = Path.GetDirectoryName(fullPath);
            Directory.CreateDirectory(directory);

            var temporaryDirectory = Path.Combine(
                directory,
                ".bimissue-backup-" + Guid.NewGuid().ToString("N"));
            var temporaryArchive = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var databaseSnapshot = Path.Combine(temporaryDirectory, "issues.db");
                CreateDatabaseSnapshot(databaseSnapshot);
                ValidateAttachmentReferences(
                    databaseSnapshot,
                    _database.ImageStorageDirectory);
                var attachmentFiles = GetAttachmentFiles();
                var totalBytes = new FileInfo(databaseSnapshot).Length;
                ValidateEntrySize(totalBytes, "The SQLite database");
                foreach (var attachment in attachmentFiles)
                {
                    var length = new FileInfo(attachment).Length;
                    ValidateEntrySize(length, "An attachment");
                    AddExpandedBytes(ref totalBytes, length);
                }

                if (attachmentFiles.Count + 2 > MaximumArchiveEntries)
                {
                    throw new InvalidDataException(
                        "The backup contains too many files.");
                }

                using (var file = new FileStream(
                    temporaryArchive,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false))
                {
                    var hashes = new SortedDictionary<string,string>(StringComparer.Ordinal);
                    hashes.Add("issues.db", AddFileEntry(archive, "issues.db", databaseSnapshot));
                    foreach (var attachment in attachmentFiles)
                    {
                        var name = GetAttachmentEntryName(attachment);
                        hashes.Add(name, AddFileEntry(archive, name, attachment));
                    }
                    WriteManifest(archive, attachmentFiles.Count, Signature(hashes));
                }

                _database.EnsureWritable();
                if (File.Exists(fullPath))
                {
                    File.Replace(temporaryArchive, fullPath, null);
                }
                else
                {
                    File.Move(temporaryArchive, fullPath);
                }
            }
            finally
            {
                if (File.Exists(temporaryArchive))
                {
                    File.Delete(temporaryArchive);
                }

                if (Directory.Exists(temporaryDirectory))
                {
                    Directory.Delete(temporaryDirectory, true);
                }
            }
        }

        public string RestoreBackup(string filePath)
        {
            using var operation = _database.BeginWrite();
            Infrastructure.Viewpoints.DocumentRecovery.RequireTerminal(_database);
            var fullPath = GetBackupPath(filePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    "The selected backup file was not found.",
                    fullPath);
            }

            var dataDirectory = Path.GetDirectoryName(_database.DatabasePath);
            var restoreDirectory = Path.Combine(
                dataDirectory,
                ".bimissue-restore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(restoreDirectory);
            bool replacing = false;
            try
            {
                StorageRecovery.Prepare(restoreDirectory, _database.DatabasePath, _database.RecoverySession, _database.Owner);
                var stagedDatabase = Path.Combine(restoreDirectory, "issues.db");
                var stagedAttachments = Path.Combine(restoreDirectory, "attachments");
                Directory.CreateDirectory(stagedAttachments);
                ExtractAndValidateBackup(
                    fullPath,
                    stagedDatabase,
                    stagedAttachments);
                // R10: Clear stale Cloud sync revisions, outbox, quarantine, and expired media retry queues
                // inside the staged DB before swap while preserving (ProjectId, BuildingId) for R01 checks.
                LastRestoreSyncReset = IssueDatabase.ResetCloudSyncRecoveryStateOnFile(
                    stagedDatabase,
                    clearBindingOrigin: false);

                var safetyBackup = Path.Combine(
                    dataDirectory,
                    "pre-restore-"
                        + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture)
                        + "-"
                        + Guid.NewGuid().ToString("N").Substring(0, 8)
                        + ".bimbackup");
                CreateBackup(safetyBackup);
                replacing = true;
                ReplaceCurrentData(
                    stagedDatabase,
                    stagedAttachments,
                    restoreDirectory);
                try
                {
                    _database.EnsureWritable();
                    StorageRecovery.Finish(restoreDirectory);
                }
                catch (Exception cleanup) when (IsBackupOperationError(cleanup))
                {
                    throw new RecoveryDataException("Restored data passed validation. Cleanup pending in " + dataDirectory +
                        ". Safety backup: " + safetyBackup, cleanup);
                }
                return safetyBackup;
            }
            catch (Exception exception) when (IsBackupOperationError(exception))
            {
                if (replacing || exception is RecoveryDataException)
                {
                    throw;
                }

                if (Directory.Exists(restoreDirectory))
                {
                    try
                    {
                        Directory.Delete(restoreDirectory, true);
                    }
                    catch (Exception cleanupException) when (
                        cleanupException is IOException
                        || cleanupException is UnauthorizedAccessException)
                    {
                        throw new IOException(
                            "Backup restoration failed and temporary recovery files remain at "
                                + restoreDirectory,
                            new AggregateException(exception, cleanupException));
                    }
                }

                throw;
            }
        }

        private void CreateDatabaseSnapshot(string destinationPath)
        {
            using (var source = new SQLiteConnection(
                new SQLiteConnectionStringBuilder { DataSource = _database.DatabasePath,
                    Version = 3, ReadOnly = true, FailIfMissing = true }.ToString()))
            using (var destination = new SQLiteConnection(
                CreateConnectionString(destinationPath)))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(
                    destination,
                    "main",
                    "main",
                    -1,
                    null,
                    0);
            }

            ValidateDatabase(destinationPath, DatabaseSchemaVersion);
        }

        private void ExtractAndValidateBackup(
            string filePath,
            string databasePath,
            string attachmentDirectory)
        {
            using (var file = File.OpenRead(filePath))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read, false))
            {
                if (archive.Entries.Count > MaximumArchiveEntries)
                {
                    throw new InvalidDataException("The backup contains too many files.");
                }

                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ZipArchiveEntry manifestEntry = null;
                ZipArchiveEntry databaseEntry = null;
                var attachmentEntries = new List<ZipArchiveEntry>();
                long totalExpandedBytes = 0;
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.Length == 0
                        || entry.FullName.Contains("\\")
                        || entry.FullName.StartsWith("/", StringComparison.Ordinal)
                        || entry.FullName.Split('/').Any(part =>
                            part.Length == 0 || part == "." || part == "..")
                        || !names.Add(entry.FullName))
                    {
                        throw new InvalidDataException(
                            "The backup contains an invalid or duplicate file path.");
                    }

                    ValidateEntrySize(entry.Length, "A backup entry");
                    AddExpandedBytes(ref totalExpandedBytes, entry.Length);
                    if (string.Equals(entry.FullName, "manifest.xml", StringComparison.Ordinal))
                    {
                        manifestEntry = entry;
                    }
                    else if (string.Equals(entry.FullName, "issues.db", StringComparison.Ordinal))
                    {
                        databaseEntry = entry;
                    }
                    else if (entry.FullName.StartsWith(
                        "attachments/",
                        StringComparison.Ordinal))
                    {
                        attachmentEntries.Add(entry);
                    }
                    else
                    {
                        throw new InvalidDataException(
                            "The backup contains an unsupported file.");
                    }
                }

                if (manifestEntry == null || databaseEntry == null)
                {
                    throw new InvalidDataException(
                        "The selected file is not a valid BIM Issue Manager backup.");
                }

                var manifestSchemaVersion =
                    ValidateManifest(manifestEntry, attachmentEntries.Count, out var signature, out var manifestModel);
                var hashes = new SortedDictionary<string,string>(StringComparer.Ordinal);
                CopyEntry(databaseEntry, databasePath);
                hashes.Add("issues.db", Domain.ContentIdentity.DigestFile(databasePath));
                foreach (var entry in attachmentEntries)
                {
                    var relativePath = entry.FullName.Substring("attachments/".Length);
                    var destination = GetSafeAttachmentPath(
                        attachmentDirectory,
                        relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    CopyEntry(entry, destination);
                    hashes.Add(entry.FullName, Domain.ContentIdentity.DigestFile(destination));
                }

                if (signature != null && signature != Signature(hashes)) throw new InvalidDataException("Backup content checksum mismatch.");
                ValidateDatabase(databasePath, manifestSchemaVersion, _database.Owner);
                using var check = new SQLiteConnection(CreateConnectionString(databasePath));
                check.Open();
                var installed = DatabaseOwner.Read(check);
                if (installed.ModelId != _database.Owner.ModelId || installed.DatabaseId != _database.Owner.DatabaseId ||
                    installed.ModelPathHash != (signature == null ? _modelKeyHash : manifestModel))
                    throw new InvalidDataException("Backup manifest and database ownership differ.");
                using var bind = check.CreateCommand();
                bind.CommandText = "UPDATE DatabaseOwner SET ModelPathHash=@model,StorageHash=@storage";
                bind.Parameters.AddWithValue("@model", _database.ModelKeyHash);
                bind.Parameters.AddWithValue("@storage", _database.Owner.StorageHash);
                bind.ExecuteNonQuery();
            }

            ValidateAttachmentReferences(databasePath, attachmentDirectory);
        }

        private int ValidateManifest(
            ZipArchiveEntry entry,
            int attachmentCount, out string signature, out string manifestModel)
        {
            if (entry.Length > MaximumManifestBytes)
            {
                throw new InvalidDataException("The backup manifest is too large.");
            }

            XDocument document;
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumManifestBytes
            }))
            {
                document = XDocument.Load(reader);
            }

            var root = document.Root;
            manifestModel = (string)root?.Element("ModelKeyHash");
            int formatVersion;
            int databaseVersion;
            int declaredAttachmentCount;
            if (root == null
                || !string.Equals(
                    root.Name.LocalName,
                    "BimIssueManagerBackup",
                    StringComparison.Ordinal)
                || !int.TryParse(
                    (string)root.Attribute("FormatVersion"),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out formatVersion)
                || !int.TryParse(
                    ChildValue(root, "DatabaseSchemaVersion"),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out databaseVersion)
                || !int.TryParse(
                    ChildValue(root, "AttachmentCount"),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out declaredAttachmentCount)
                || declaredAttachmentCount != attachmentCount)
            {
                throw new InvalidDataException(
                    "Corrupt backup manifest or incorrect attachment count.");
            }

            if ((formatVersion != 1 && formatVersion != BackupFormatVersion) || !IsSupportedDatabaseSchemaVersion(databaseVersion) ||
                (formatVersion == 1 && databaseVersion >= 18) || (formatVersion == 2 && databaseVersion < 18))
                throw new InvalidDataException("Unsupported backup format or schema version.");
            if ((formatVersion == 1 && manifestModel != _modelKeyHash && manifestModel != _legacyPathHash) ||
                (formatVersion == 2 && (string)root.Element("ModelId") != _database.Owner.ModelId.ToString("D")))
                throw new InvalidDataException("Wrong model for this backup.");
            if (formatVersion == 2 && (!DateTime.TryParseExact((string)root.Element("CreatedAtUtc"), "O",
                CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created) || created.Kind != DateTimeKind.Utc))
                throw new InvalidDataException("Invalid backup creation time.");
            signature = null;
            if (formatVersion >= 2 || databaseVersion >= 18)
            {
                signature = (string)root.Element("ContentDigest");
                if (formatVersion != 2 || string.IsNullOrEmpty(signature)) throw new InvalidDataException("Missing backup checksum.");
            }
            if (databaseVersion >= 18 && ((string)root.Element("DatabaseId") != _database.Owner.DatabaseId.ToString("D") ||
                (string)root.Element("ModelId") != _database.Owner.ModelId.ToString("D")))
                throw new InvalidDataException("Backup belongs to another database.");
            return databaseVersion;
        }

        internal static void ValidateDatabase(
            string filePath,
            int expectedSchemaVersion, DatabaseOwner legacyOwner = null)
        {
            using (var connection = new SQLiteConnection(CreateConnectionString(filePath)))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "PRAGMA integrity_check;";
                    var integrity = Convert.ToString(
                        command.ExecuteScalar(),
                        CultureInfo.InvariantCulture);
                    if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException(
                            "The backup database failed SQLite integrity validation.");
                    }

                    command.CommandText =
                        "SELECT Version FROM SchemaInfo WHERE Id = 1;";
                    var version = Convert.ToInt32(
                        command.ExecuteScalar(),
                        CultureInfo.InvariantCulture);
                    if (version != expectedSchemaVersion
                        || !IsSupportedDatabaseSchemaVersion(version))
                    {
                        throw new InvalidDataException(
                            "The backup database schema version does not match its manifest or is not supported.");
                    }
                }

                IssueDatabaseMigrator.Migrate(connection, legacyOwner);
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT Version FROM SchemaInfo WHERE Id = 1;";
                    if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture)
                        != IssueDatabase.CurrentSchemaVersion)
                    {
                        throw new InvalidDataException("The restored database did not reach the current schema version.");
                    }
                }

                var requiredColumns = new Dictionary<string, string[]>
                {
                    { "SchemaInfo", new[] { "Id", "Version" } },
                    { "DatabaseOwner", new[] { "Id", "DatabaseId", "ModelId", "ModelPathHash", "StorageHash" } },
                    { "OwnedViewpoints", new[] { "IssueId", "ViewpointId" } },
                    { "IdentityHistory", new[] { "Id", "Kind", "PreviousDatabaseId", "PreviousModelId", "PreviousStorage", "CreatedUtc" } },
                    { "StorageTransfer", new[] { "Id", "Destination", "TargetModel", "Published" } },
                    { "SyncPackages", new[] { "Id", "Digest" } },
                    { "BcfTopics", new[] { "Id", "Digest" } },
                    {
                        "Issues",
                        new[]
                        {
                            "Id", "Title", "Description", "Status", "Priority", "Assignee",
                            "CreatedAtUtc", "UpdatedAtUtc", "SourceType", "SourceReference",
                            "ViewpointReference", "DueDate", "Level", "Location", "IssueNumber",
                            "RootCause", "PinX", "PinY", "PinZ",
                            "IssueType", "IssueSubtype", "StartDate", "IsPublished",
                            "CoordinateMode", "PinMetersX", "PinMetersY", "PinMetersZ",
                            "CameraJson", "ElementRefsJson",
                            "CreatedBy", "UpdatedBy", "ClosedBy", "ClosedAtUtc"
                        }
                    },
                    {
                        "IssueNumberSequence",
                        new[] { "Id", "NextNumber" }
                    },
                    {
                        "IssueHistory",
                        new[] { "Id", "IssueId", "Action", "Actor", "OccurredAtUtc" }
                    },
                    {
                        "IssueHistoryChanges",
                        new[] { "HistoryId", "FieldName", "PreviousValue", "NewValue" }
                    },
                    {
                        "IssueImages",
                        new[]
                        {
                            "Id", "IssueId", "RelativePath", "CreatedAtUtc", "DisplayOrder", "ImageRole"
                        }
                    },
                    {
                        "IssueComments",
                        new[] { "Id", "IssueId", "Author", "Body", "CreatedAtUtc" }
                    },
                    {
                        "ClashTestSnapshots",
                        new[]
                        {
                            "TestOrder", "TestGuid", "TestName", "ClashType", "ToleranceMm",
                            "Priority", "NewCount", "ActiveCount", "ReviewedCount",
                            "ApprovedCount", "ResolvedCount", "CapturedAtUtc"
                        }
                    },
                    {
                        "IssueWatchers",
                        new[] { "IssueId", "WatcherName" }
                    },
                    {
                        "CustomFieldDefinitions",
                        new[] { "Id", "Name", "FieldType", "OptionsText", "DisplayOrder", "IsRequired", "IsActive", "CreatedAtUtc" }
                    },
                    {
                        "IssueCustomFieldValues",
                        new[] { "IssueId", "FieldId", "ValueText" }
                    },
                    {
                        "IssueAttachments",
                        new[] { "Id", "IssueId", "OriginalFileName", "RelativePath", "FileSizeBytes", "CreatedAtUtc" }
                    },
                    {
                        "SavedFilterViews",
                        new[]
                        {
                            "Id", "Name", "IconTag", "SearchText", "StatusesCsv", "PrioritiesCsv",
                            "AssigneesCsv", "DueFiltersCsv", "SourcesCsv", "TypesCsv",
                            "VisibilityCsv", "WatchersCsv", "DisplayOrder", "CreatedAtUtc"
                        }
                    },
                    {
                        "SyncHistoryLog",
                        new[]
                        {
                            "Id", "Direction", "PartnerOrFile", "PackageId", "OccurredAtUtc", "ItemSummary", "WatermarkUtc"
                        }
                    },
                    {
                        "DeletedIssueTombstones",
                        new[]
                        {
                            "IssueId", "Title", "DisplayId", "DeletedBy", "DeletedAtUtc", "SourceType", "SourceReference", "OriginDatabase", "OriginModel"
                        }
                    },
                    {
                        "CloudSyncState",
                        new[] { "Id", "ProjectId", "BuildingId", "LastRevision", "LastPushedRevision", "LastSyncedAtUtc" }
                    },
                    {
                        "PendingCloudMutations",
                        new[]
                        {
                            "Seq", "MutationId", "ProjectId", "BuildingId", "IssueId", "Kind",
                            "State", "InFlightBatchId", "MutationVersion", "ChangedFieldsJson",
                            "PayloadJson", "CreatedAtUtc", "AttemptCount", "LastError"
                        }
                    },
                    {
                        "QuarantinedCloudMutations",
                        new[]
                        {
                            "Id", "MutationId", "ProjectId", "BuildingId", "IssueId", "Kind",
                            "ChangedFieldsJson", "PayloadJson", "CreatedAtUtc", "QuarantinedAtUtc",
                            "Reason", "Scope"
                        }
                    },
                    {
                        "PendingMediaDownloads",
                        new[]
                        {
                            "Id", "ProjectId", "BuildingId", "IssueId", "MediaId", "Kind",
                            "MediaUrl", "ImageRole", "DisplayOrder", "FileName",
                            "CreatedAtUtc", "AttemptCount", "LastError", "UpdatedAtUtc"
                        }
                    }
                };
                foreach (var table in requiredColumns)
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "PRAGMA table_info(" + table.Key + ");";
                        using (var reader = command.ExecuteReader())
                        {
                            var actualColumns = new HashSet<string>(
                                StringComparer.OrdinalIgnoreCase);
                            while (reader.Read())
                            {
                                actualColumns.Add(reader.GetString(1));
                            }

                            if (table.Value.Any(column => !actualColumns.Contains(column)))
                            {
                                throw new InvalidDataException(
                                    "The backup database is missing required tables or columns.");
                            }
                        }
                    }
                }
            }
        }

        private static bool IsSupportedDatabaseSchemaVersion(int version)
        {
            return version >= 8
                && version <= DatabaseSchemaVersion;
        }

        internal static void ValidateAttachmentReferences(
            string databasePath,
            string attachmentDirectory)
        {
            using (var connection = new SQLiteConnection(CreateConnectionString(databasePath)))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText =
                        "SELECT Id, IssueId, RelativePath FROM IssueImages;";
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            Guid imageId;
                            Guid issueId;
                            if (!Guid.TryParse(reader.GetString(0), out imageId)
                                || !Guid.TryParse(reader.GetString(1), out issueId)
                                || !string.Equals(
                                    reader.GetString(2),
                                    IssueDatabase.GetRelativeImagePath(issueId, imageId),
                                    StringComparison.Ordinal))
                            {
                                throw new InvalidDataException(
                                    "The backup contains an invalid issue image reference.");
                            }

                            var imagePath = Path.Combine(
                                attachmentDirectory,
                                "images",
                                issueId.ToString("D"),
                                imageId.ToString("D") + ".png");
                            if (!File.Exists(imagePath))
                            {
                                throw new InvalidDataException(
                                    "A snapshot referenced by the database is missing from the backup.");
                            }
                        }
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.CommandText =
                        "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'IssueAttachments';";
                    if (command.ExecuteScalar() != null)
                    {
                        command.CommandText =
                            "SELECT Id, IssueId, OriginalFileName, RelativePath FROM IssueAttachments;";
                        using (var reader = command.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                Guid attId;
                                Guid issueId;
                                var origName = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                                var relPath = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                                var ext = Path.GetExtension(origName) ?? string.Empty;
                                if (!Guid.TryParse(reader.GetString(0), out attId)
                                    || !Guid.TryParse(reader.GetString(1), out issueId)
                                    || !string.Equals(
                                        relPath,
                                        IssueDatabase.GetRelativeAttachmentPath(issueId, attId, ext),
                                        StringComparison.Ordinal))
                                {
                                    throw new InvalidDataException(
                                        "The backup contains an invalid issue attachment reference.");
                                }

                                var attPath = Path.Combine(
                                    attachmentDirectory,
                                    "files",
                                    issueId.ToString("D"),
                                    attId.ToString("D") + ext.ToLowerInvariant());
                                if (!File.Exists(attPath))
                                {
                                    throw new InvalidDataException(
                                        "An attachment file referenced by the database is missing from the backup.");
                                }
                            }
                        }
                    }
                }
            }
        }

        private void ReplaceCurrentData(
            string stagedDatabase,
            string stagedAttachments,
            string restoreDirectory)
        {
            var oldDatabase = Path.Combine(restoreDirectory, "previous-issues.db");
            var oldAttachments = Path.Combine(restoreDirectory, "previous-attachments");
            var currentAttachments = _database.ImageStorageDirectory;
            try
            {
                _database.EnsureWritable();
                StorageRecovery.Mark(restoreDirectory, "swap.intent", Directory.Exists(currentAttachments) ? "restore-with-files" : "restore");
                _database.EnsureStorageOwnership();
                StorageRecovery.TestCheckpoint?.Invoke("restore.intent");
                File.Move(_database.DatabasePath, oldDatabase);
                StorageRecovery.TestCheckpoint?.Invoke("restore.old");
                _database.EnsureStorageOwnership();
                if (Directory.Exists(currentAttachments))
                {
                    Directory.Move(currentAttachments, oldAttachments);
                    StorageRecovery.TestCheckpoint?.Invoke("restore.old-files");
                }

                _database.EnsureStorageOwnership();
                File.Move(stagedDatabase, _database.DatabasePath);
                StorageRecovery.TestCheckpoint?.Invoke("restore.new");
                _database.EnsureStorageOwnership();
                Directory.Move(stagedAttachments, currentAttachments);
                StorageRecovery.TestCheckpoint?.Invoke("restore.files");

                // Validate the installed files before discarding the originals. Any failure
                // stays inside this rollback boundary and restores both database and attachments.
                ValidateDatabase(_database.DatabasePath, DatabaseSchemaVersion);
                ValidateAttachmentReferences(_database.DatabasePath, currentAttachments);
                _database.EnsureWritable();
                StorageRecovery.Mark(restoreDirectory, "validated", "v" + DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture));
                StorageRecovery.TestCheckpoint?.Invoke("restore.validated");
            }
            catch (Exception exception) when (IsBackupOperationError(exception))
            {
                try
                {
                    _database.EnsureStorageOwnership();
                    if (!File.Exists(Path.Combine(restoreDirectory, "validated")))
                        StorageRecovery.UndoRestore(_database.DatabasePath, restoreDirectory,
                            File.ReadAllText(Path.Combine(restoreDirectory, "swap.intent")) == "restore-with-files", _database.EnsureStorageOwnership);
                }
                catch (Exception rollbackException) when (
                    IsBackupOperationError(rollbackException))
                {
                    throw new RecoveryDataException(
                        "Restoration failed and the previous database could not be fully recovered. "
                            + "Recovery files remain at "
                            + restoreDirectory,
                        new AggregateException(exception, rollbackException));
                }

                throw;
            }
        }

        private IList<string> GetAttachmentFiles()
        {
            if (!Directory.Exists(_database.ImageStorageDirectory))
            {
                return new List<string>();
            }

            return Directory.GetFiles(
                    _database.ImageStorageDirectory,
                    "*",
                    SearchOption.AllDirectories)
                .Where(path =>
                {
                    var fileName = Path.GetFileName(path);
                    return !fileName.StartsWith("~$", StringComparison.OrdinalIgnoreCase)
                        && !fileName.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
                        && !fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
                        && !fileName.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
                        && (!fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                            || Guid.TryParse(Path.GetFileNameWithoutExtension(fileName), out _));
                })
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string Signature(SortedDictionary<string,string> hashes) =>
            Convert.ToBase64String(Domain.ContentIdentity.HashFields("backup", hashes.SelectMany(p => new[] { p.Key, p.Value })));

        private void WriteManifest(ZipArchive archive, int attachmentCount, string digest)
        {
            var entry = archive.CreateEntry("manifest.xml", CompressionLevel.Optimal);
            var document = new XDocument(
                new XElement(
                    "BimIssueManagerBackup",
                    new XAttribute("FormatVersion", BackupFormatVersion),
                    new XElement("DatabaseSchemaVersion", DatabaseSchemaVersion),
                    new XElement("ContentDigest", digest),
                    new XElement("DatabaseId", _database.Owner.DatabaseId),
                    new XElement("ModelId", _database.Owner.ModelId),
                    new XElement("ModelKeyHash", _modelKeyHash),
                    new XElement("CreatedAtUtc", DateTime.UtcNow.ToString(
                        "o",
                        CultureInfo.InvariantCulture)),
                    new XElement("AttachmentCount", attachmentCount)));
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(false),
                Indent = true
            }))
            {
                document.Save(writer);
            }
        }

        private string AddFileEntry(
            ZipArchive archive,
            string entryName,
            string filePath)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var source = File.OpenRead(filePath))
            using (var destination = entry.Open())
            {
                source.CopyTo(destination);
                source.Position = 0;
                return Domain.ContentIdentity.Digest(source);
            }
        }

        private static void CopyEntry(ZipArchiveEntry entry, string destinationPath)
        {
            using (var source = entry.Open())
            using (var destination = new FileStream(
                destinationPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                var buffer = new byte[81920];
                long copiedBytes = 0;
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (read > entry.Length - copiedBytes)
                    {
                        throw new InvalidDataException(
                            "A backup entry expands beyond its declared size.");
                    }

                    destination.Write(buffer, 0, read);
                    copiedBytes += read;
                }

                if (copiedBytes != entry.Length)
                {
                    throw new InvalidDataException(
                        "A backup entry has an unexpected length.");
                }
            }
        }

        private string GetAttachmentEntryName(string filePath)
        {
            var root = Path.GetFullPath(_database.ImageStorageDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(filePath);
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "An attachment path is outside the image storage directory.");
            }

            return "attachments/"
                + fullPath.Substring(root.Length).Replace('\\', '/');
        }

        private static string GetSafeAttachmentPath(
            string attachmentDirectory,
            string relativePath)
        {
            var destination = Path.GetFullPath(Path.Combine(
                attachmentDirectory,
                relativePath.Replace('/', Path.DirectorySeparatorChar)));
            var root = Path.GetFullPath(attachmentDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "The backup contains an attachment path outside its folder.");
            }

            return destination;
        }

        private string GetBackupPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("A backup file path is required.", nameof(filePath));
            }

            var fullPath = Path.GetFullPath(filePath);
            if (string.Equals(
                fullPath,
                Path.GetFullPath(_database.DatabasePath),
                StringComparison.OrdinalIgnoreCase)
                || IsPathWithin(fullPath, _database.ImageStorageDirectory))
            {
                throw new ArgumentException(
                    "The backup file cannot replace the active database or be stored in its attachment folder.",
                    nameof(filePath));
            }

            return fullPath;
        }

        private static bool IsPathWithin(string path, string directory)
        {
            var root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(
                root,
                StringComparison.OrdinalIgnoreCase);
        }

        private static string CreateConnectionString(string filePath)
        {
            return new SQLiteConnectionStringBuilder
            {
                DataSource = filePath,
                Version = 3
            }.ToString();
        }

        private static string ChildValue(XElement parent, string name)
        {
            var child = parent.Elements().FirstOrDefault(element =>
                string.Equals(element.Name.LocalName, name, StringComparison.Ordinal));
            return child == null ? string.Empty : child.Value.Trim();
        }

        private static void ValidateEntrySize(long length, string description)
        {
            if (length < 0 || length > MaximumEntryBytes)
            {
                throw new InvalidDataException(
                    description + " exceeds the 1 GB backup entry limit.");
            }
        }

        private static void AddExpandedBytes(ref long total, long length)
        {
            if (length > MaximumExpandedBytes - total)
            {
                throw new InvalidDataException(
                    "The backup exceeds the 4 GB expanded size limit.");
            }

            total += length;
        }

        private static bool IsBackupOperationError(Exception exception)
        {
            return exception is SQLiteException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is ArgumentException
                || exception is InvalidOperationException
                || exception is XmlException
                || exception is FormatException;
        }

        private sealed class RecoveryDataException : IOException
        {
            public RecoveryDataException(string message, Exception innerException)
                : base(message, innerException)
            {
            }
        }
    }
}
