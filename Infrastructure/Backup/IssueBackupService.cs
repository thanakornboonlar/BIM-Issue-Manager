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
        private const int BackupFormatVersion = 1;
        private const int DatabaseSchemaVersion = IssueDatabase.CurrentSchemaVersion;
        private const int MaximumArchiveEntries = 100000;
        private const long MaximumEntryBytes = 1024L * 1024 * 1024;
        private const long MaximumExpandedBytes = 4L * 1024 * 1024 * 1024;
        private const long MaximumManifestBytes = 1024L * 1024;

        private readonly IssueDatabase _database;
        private readonly string _modelKeyHash;

        public IssueBackupService(IssueDatabase database, string modelKey)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _modelKeyHash = IssueDatabase.GetModelKeyHash(modelKey);
        }

        public void CreateBackup(string filePath)
        {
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
                    WriteManifest(archive, attachmentFiles.Count);
                    AddFileEntry(archive, "issues.db", databaseSnapshot);
                    foreach (var attachment in attachmentFiles)
                    {
                        AddFileEntry(
                            archive,
                            GetAttachmentEntryName(attachment),
                            attachment);
                    }
                }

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
            try
            {
                var stagedDatabase = Path.Combine(restoreDirectory, "issues.db");
                var stagedAttachments = Path.Combine(restoreDirectory, "attachments");
                Directory.CreateDirectory(stagedAttachments);
                ExtractAndValidateBackup(
                    fullPath,
                    stagedDatabase,
                    stagedAttachments);

                var safetyBackup = Path.Combine(
                    dataDirectory,
                    "pre-restore-"
                        + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture)
                        + "-"
                        + Guid.NewGuid().ToString("N").Substring(0, 8)
                        + ".bimbackup");
                CreateBackup(safetyBackup);
                ReplaceCurrentData(
                    stagedDatabase,
                    stagedAttachments,
                    restoreDirectory);
                Directory.Delete(restoreDirectory, true);
                return safetyBackup;
            }
            catch (Exception exception) when (IsBackupOperationError(exception))
            {
                if (exception is RecoveryDataException)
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
                CreateConnectionString(_database.DatabasePath)))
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
                    ValidateManifest(manifestEntry, attachmentEntries.Count);
                CopyEntry(databaseEntry, databasePath);
                foreach (var entry in attachmentEntries)
                {
                    var relativePath = entry.FullName.Substring("attachments/".Length);
                    var destination = GetSafeAttachmentPath(
                        attachmentDirectory,
                        relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    CopyEntry(entry, destination);
                }

                ValidateDatabase(databasePath, manifestSchemaVersion);
            }

            ValidateAttachmentReferences(databasePath, attachmentDirectory);
        }

        private int ValidateManifest(
            ZipArchiveEntry entry,
            int attachmentCount)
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
                || formatVersion != BackupFormatVersion
                || !int.TryParse(
                    ChildValue(root, "DatabaseSchemaVersion"),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out databaseVersion)
                || !IsSupportedDatabaseSchemaVersion(databaseVersion)
                || !string.Equals(
                    ChildValue(root, "ModelKeyHash"),
                    _modelKeyHash,
                    StringComparison.Ordinal)
                || !int.TryParse(
                    ChildValue(root, "AttachmentCount"),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out declaredAttachmentCount)
                || declaredAttachmentCount != attachmentCount)
            {
                throw new InvalidDataException(
                    "The backup is invalid, from another model, or uses an unsupported version.");
            }

            return databaseVersion;
        }

        private void ValidateDatabase(
            string filePath,
            int expectedSchemaVersion)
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

                    if (version == 8)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion8To9(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 9)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion9To10(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 10)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion10To11(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 11)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion11To12(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 12)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion12To13(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 13)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion13To14(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 14)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion14To15(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }

                    if (version == 15)
                    {
                        using (var transaction = connection.BeginTransaction())
                        {
                            IssueDatabase.MigrateVersion15To16(connection, transaction);
                            transaction.Commit();
                        }

                        version++;
                    }
                }

                var requiredColumns = new Dictionary<string, string[]>
                {
                    { "SchemaInfo", new[] { "Id", "Version" } },
                    {
                        "Issues",
                        new[]
                        {
                            "Id", "Title", "Description", "Status", "Priority", "Assignee",
                            "CreatedAtUtc", "UpdatedAtUtc", "SourceType", "SourceReference",
                            "ViewpointReference", "DueDate", "Level", "Location", "IssueNumber",
                            "RootCause", "PinX", "PinY", "PinZ",
                            "IssueType", "IssueSubtype", "StartDate", "IsPublished"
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
                            "Id", "IssueId", "RelativePath", "CreatedAtUtc", "DisplayOrder"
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
                            "IssueId", "Title", "DisplayId", "DeletedBy", "DeletedAtUtc"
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

        private static void ValidateAttachmentReferences(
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
            var databaseMoved = false;
            var attachmentsMoved = false;
            var restoredDatabaseMoved = false;
            var restoredAttachmentsMoved = false;
            try
            {
                File.Move(_database.DatabasePath, oldDatabase);
                databaseMoved = true;
                if (Directory.Exists(currentAttachments))
                {
                    Directory.Move(currentAttachments, oldAttachments);
                    attachmentsMoved = true;
                }

                File.Move(stagedDatabase, _database.DatabasePath);
                restoredDatabaseMoved = true;
                Directory.Move(stagedAttachments, currentAttachments);
                restoredAttachmentsMoved = true;
            }
            catch (Exception exception) when (IsBackupOperationError(exception))
            {
                try
                {
                    if (restoredAttachmentsMoved)
                    {
                        Directory.Move(currentAttachments, stagedAttachments);
                    }

                    if (restoredDatabaseMoved)
                    {
                        File.Move(_database.DatabasePath, stagedDatabase);
                    }

                    if (attachmentsMoved)
                    {
                        Directory.Move(oldAttachments, currentAttachments);
                    }

                    if (databaseMoved)
                    {
                        File.Move(oldDatabase, _database.DatabasePath);
                    }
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
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void WriteManifest(ZipArchive archive, int attachmentCount)
        {
            var entry = archive.CreateEntry("manifest.xml", CompressionLevel.Optimal);
            var document = new XDocument(
                new XElement(
                    "BimIssueManagerBackup",
                    new XAttribute("FormatVersion", BackupFormatVersion),
                    new XElement("DatabaseSchemaVersion", DatabaseSchemaVersion),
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

        private void AddFileEntry(
            ZipArchive archive,
            string entryName,
            string filePath)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var source = File.OpenRead(filePath))
            using (var destination = entry.Open())
            {
                source.CopyTo(destination);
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
