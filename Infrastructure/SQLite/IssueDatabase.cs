using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Settings;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    public sealed class IssueDatabase
    {
        internal const int CurrentSchemaVersion = 17;
        private readonly string _connectionString;
        private readonly string _readOnlyConnectionString;
        private readonly string _sessionId = Guid.NewGuid().ToString("N");
        private readonly DateTime _sessionStartedUtc = DateTime.UtcNow;
        private readonly bool _enableSharedLock;
        private DateTime _lastHeartbeatUtc = DateTime.MinValue;

        public string DatabasePath { get; }
        public string ImageStorageDirectory { get; }
        public DatabaseStorageMode RequestedStorageMode { get; }
        public DatabaseStorageMode EffectiveStorageMode { get; }
        public bool IsFallbackToLocal { get; }
        public bool IsCloudSyncWarning { get; }
        public string CloudSyncProvider { get; }
        public bool IsNetworkUncPath { get; }
        public bool IsReadOnly { get; private set; }
        public bool HoldsWriteLock { get; private set; }
        public string ReadOnlyReason { get; private set; } = string.Empty;
        public string LockOwnerDisplay { get; private set; } = string.Empty;

        public IssueDatabase(string modelKey)
            : this(modelKey, null, null, true)
        {
        }

        public IssueDatabase(
            string modelKey,
            DatabaseStorageMode? overrideMode,
            string overrideSharedRoot = null,
            bool enableSharedLock = true)
        {
            _enableSharedLock = enableSharedLock;
            AppSettings loadedSettings = null;
            if (!overrideMode.HasValue)
            {
                loadedSettings = AppSettingsService.Load();
            }

            var requestedMode = overrideMode ?? loadedSettings?.StorageMode ?? DatabaseStorageMode.LocalAppData;
            var customRoot = overrideSharedRoot ?? loadedSettings?.SharedStorageRootPath ?? string.Empty;
            var location = DatabaseStorageResolver.Resolve(modelKey, requestedMode, customRoot);

            DatabasePath = location.DatabasePath;
            RequestedStorageMode = location.RequestedMode;
            EffectiveStorageMode = location.EffectiveMode;
            IsFallbackToLocal = location.IsFallbackToLocal;
            IsCloudSyncWarning = location.IsCloudSyncPath;
            CloudSyncProvider = location.CloudProviderName;
            IsNetworkUncPath = location.IsNetworkUncPath;

            ImageStorageDirectory = Path.Combine(
                Path.GetDirectoryName(DatabasePath),
                "attachments");

            var rwBuilder = new SQLiteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Version = 3,
                BusyTimeout = 5000
            };
            _connectionString = rwBuilder.ToString();

            var roBuilder = new SQLiteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Version = 3,
                ReadOnly = true,
                BusyTimeout = 5000
            };
            _readOnlyConnectionString = roBuilder.ToString();

            RefreshLockStatus();
            if (!IsReadOnly)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath));
            }

            Initialize();
        }

        public void RefreshLockStatus()
        {
            TryAcquireWriteLock(false);
        }

        public bool TryAcquireWriteLock(bool forceTakeOver = false)
        {
            if (HoldsWriteLock)
            {
                if (!DatabaseStorageResolver.ProbeWriteAccess(DatabasePath, out var stillFail))
                {
                    HoldsWriteLock = false;
                    IsReadOnly = true;
                    ReadOnlyReason = stillFail;
                    LockOwnerDisplay = string.Empty;
                    return false;
                }

                TouchLockHeartbeat(true);
                return true;
            }

            if (!DatabaseStorageResolver.ProbeWriteAccess(DatabasePath, out var writeFailReason))
            {
                IsReadOnly = true;
                HoldsWriteLock = false;
                ReadOnlyReason = writeFailReason;
                LockOwnerDisplay = string.Empty;
                return false;
            }

            var useCooperativeLock = _enableSharedLock && EffectiveStorageMode != DatabaseStorageMode.LocalAppData;
            if (useCooperativeLock)
            {
                var existing = DatabaseStorageResolver.TryReadActiveLock(DatabasePath);
                if (existing != null
                    && !string.Equals(existing.SessionId, _sessionId, StringComparison.Ordinal)
                    && !forceTakeOver)
                {
                    IsReadOnly = true;
                    HoldsWriteLock = false;
                    LockOwnerDisplay = string.IsNullOrWhiteSpace(existing.Machine)
                        ? existing.Owner
                        : existing.Owner + " (" + existing.Machine + ")";
                    ReadOnlyReason = string.Format(
                        CultureInfo.InvariantCulture,
                        "Locked by {0} since {1}",
                        LockOwnerDisplay,
                        existing.AcquiredAtUtc.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.InvariantCulture));
                    return false;
                }

                try
                {
                    DatabaseStorageResolver.WriteLockFile(DatabasePath, _sessionId, _sessionStartedUtc);
                    _lastHeartbeatUtc = DateTime.UtcNow;
                    HoldsWriteLock = true;
                }
                catch (Exception ex)
                {
                    IsReadOnly = true;
                    HoldsWriteLock = false;
                    ReadOnlyReason = ex.Message;
                    LockOwnerDisplay = string.Empty;
                    return false;
                }
            }

            IsReadOnly = false;
            ReadOnlyReason = string.Empty;
            LockOwnerDisplay = Environment.UserName;
            return true;
        }

        public void ReleaseWriteLock()
        {
            if (HoldsWriteLock)
            {
                DatabaseStorageResolver.TryDeleteOwnLockFile(DatabasePath, _sessionId);
                HoldsWriteLock = false;
            }
        }

        private void EnsureWritable()
        {
            if (IsReadOnly)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(ReadOnlyReason)
                        ? "Database is open in Read-Only mode."
                        : "Database is open in Read-Only mode (" + ReadOnlyReason + ").");
            }
        }

        private void TouchLockHeartbeat(bool force = false)
        {
            if (!HoldsWriteLock)
            {
                return;
            }

            var now = DateTime.UtcNow;
            if (!force && (now - _lastHeartbeatUtc).TotalSeconds < 60)
            {
                return;
            }

            try
            {
                DatabaseStorageResolver.WriteLockFile(DatabasePath, _sessionId, _sessionStartedUtc);
                _lastHeartbeatUtc = now;
            }
            catch
            {
            }
        }

        public void CopyDatabaseTo(string destinationDatabasePath)
        {
            if (string.IsNullOrWhiteSpace(destinationDatabasePath))
            {
                throw new ArgumentException("Destination path is required.", nameof(destinationDatabasePath));
            }

            var destDir = Path.GetDirectoryName(destinationDatabasePath);
            Directory.CreateDirectory(destDir);

            using (var source = OpenConnection())
            using (var dest = new SQLiteConnection(new SQLiteConnectionStringBuilder
            {
                DataSource = destinationDatabasePath,
                Version = 3,
                BusyTimeout = 5000
            }.ToString()))
            {
                dest.Open();
                source.BackupDatabase(dest, "main", "main", -1, null, 0);
            }

            var destAttachmentsDir = Path.Combine(destDir, "attachments");
            DatabaseStorageResolver.CopyDirectoryContents(ImageStorageDirectory, destAttachmentsDir);
        }

        public void Add(Issue issue)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var issueNumber = InsertIssue(connection, transaction, issue);
                var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Created,
                    GetActorName(),
                    issue.CreatedAtUtc,
                    CreateCreationChanges(issue, fieldNames));
                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
            }
        }

        public bool AddFromSource(Issue issue)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            if (string.IsNullOrWhiteSpace(issue.SourceReference))
            {
                throw new ArgumentException(
                    "A source reference is required for imported issues.",
                    nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT 1
                          FROM Issues
                          WHERE SourceType = @SourceType
                            AND SourceReference = @SourceReference
                          LIMIT 1;";
                    command.Parameters.AddWithValue(
                        "@SourceType",
                        issue.SourceType.ToString());
                    command.Parameters.AddWithValue(
                        "@SourceReference",
                        issue.SourceReference);

                    if (command.ExecuteScalar() != null)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                var issueNumber = InsertIssue(connection, transaction, issue);
                var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Created,
                    GetActorName(),
                    issue.CreatedAtUtc,
                    CreateCreationChanges(issue, fieldNames));

                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
                return true;
            }
        }

        public int AddImportedIssues(
            IEnumerable<Issue> importedIssues,
            out int skippedDuplicates)
        {
            if (importedIssues == null)
            {
                throw new ArgumentNullException(nameof(importedIssues));
            }

            var issues = importedIssues.ToList();
            if (issues.Any(issue => issue == null))
            {
                throw new ArgumentException(
                    "The imported issue collection contains an empty entry.",
                    nameof(importedIssues));
            }

            skippedDuplicates = 0;
            if (issues.Count == 0)
            {
                return 0;
            }

            var addedCount = 0;
            var importedSources = new HashSet<string>(StringComparer.Ordinal);
            var insertedIssueNumbers = new List<KeyValuePair<Issue, long>>();
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var issue in issues)
                {
                    if (issue.SourceType == IssueSourceType.Manual)
                    {
                        if (!string.IsNullOrWhiteSpace(issue.SourceReference))
                        {
                            throw new ArgumentException(
                                "Manual issues cannot have a source reference.",
                                nameof(importedIssues));
                        }
                    }
                    else if (string.IsNullOrWhiteSpace(issue.SourceReference))
                    {
                        throw new ArgumentException(
                            "An imported source reference is required.",
                            nameof(importedIssues));
                    }

                    if (issue.SourceType != IssueSourceType.Manual)
                    {
                        var sourceKey = issue.SourceType + "\0" + issue.SourceReference;
                        if (!importedSources.Add(sourceKey)
                            || ContainsSourceReference(
                                connection,
                                transaction,
                                issue.SourceType,
                                issue.SourceReference))
                        {
                            skippedDuplicates++;
                            continue;
                        }
                    }

                    var issueNumber = InsertIssue(connection, transaction, issue);
                    var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                        ? LoadCustomFieldNamesById(connection, transaction)
                        : null;
                    InsertHistory(
                        connection,
                        transaction,
                        issue.Id,
                        IssueHistoryAction.Created,
                        GetActorName(),
                        issue.CreatedAtUtc,
                        CreateCreationChanges(issue, fieldNames));
                    insertedIssueNumbers.Add(
                        new KeyValuePair<Issue, long>(issue, issueNumber));
                    addedCount++;
                }

                transaction.Commit();
            }

            foreach (var insertedIssue in insertedIssueNumbers)
            {
                insertedIssue.Key.AssignIssueNumber(insertedIssue.Value);
            }

            return addedCount;
        }

        public bool ContainsSourceReference(
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (!Enum.IsDefined(typeof(IssueSourceType), sourceType))
            {
                throw new ArgumentOutOfRangeException(nameof(sourceType));
            }

            if (string.IsNullOrWhiteSpace(sourceReference))
            {
                throw new ArgumentException(
                    "A source reference is required.",
                    nameof(sourceReference));
            }

            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT 1
                      FROM Issues
                      WHERE SourceType = @SourceType
                        AND SourceReference = @SourceReference
                      LIMIT 1;";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", sourceReference);
                return command.ExecuteScalar() != null;
            }
        }

        public void Update(Issue issue)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var fieldNames = LoadCustomFieldNamesById(connection, transaction);
                UpdateIssueInTransaction(connection, transaction, issue, fieldNames, GetActorName());
                transaction.Commit();
            }
        }

        public int BatchUpdateIssues(IEnumerable<Issue> issues)
        {
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            var list = issues.Where(item => item != null).ToList();
            if (list.Count == 0)
            {
                return 0;
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var fieldNames = LoadCustomFieldNamesById(connection, transaction);
                var actor = GetActorName();
                foreach (var issue in list)
                {
                    UpdateIssueInTransaction(connection, transaction, issue, fieldNames, actor);
                }

                transaction.Commit();
            }

            return list.Count;
        }

        private static void UpdateIssueInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue,
            IDictionary<Guid, string> fieldNames,
            string actor)
        {
            var previousIssue = GetIssue(connection, transaction, issue.Id);
            var changes = CreateUpdateChanges(previousIssue, issue, fieldNames);

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"UPDATE Issues
                      SET Title = @Title,
                          Description = @Description,
                          Status = @Status,
                          Priority = @Priority,
                          Assignee = @Assignee,
                          UpdatedAtUtc = @UpdatedAtUtc,
                          SourceType = @SourceType,
                          SourceReference = @SourceReference,
                          ViewpointReference = @ViewpointReference,
                          DueDate = @DueDate,
                          Level = @Level,
                          Location = @Location,
                          RootCause = @RootCause,
                          PinX = @PinX,
                          PinY = @PinY,
                          PinZ = @PinZ,
                          IssueType = @IssueType,
                          IssueSubtype = @IssueSubtype,
                          StartDate = @StartDate,
                          IsPublished = @IsPublished
                      WHERE Id = @Id;";
                AddIssueParameters(command, issue, false);

                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException(
                        "The issue could not be updated because it does not exist.");
                }
            }

            ReplaceWatchers(connection, transaction, issue.Id, issue.Watchers);
            ReplaceCustomFieldValues(connection, transaction, issue.Id, issue.CustomFieldValues);

            if (changes.Count > 0)
            {
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Updated,
                    actor,
                    issue.UpdatedAtUtc,
                    changes);
            }
        }

        public IList<IssueImage> DeleteIssue(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            return BatchDeleteIssues(new[] { issueId });
        }

        public IList<IssueImage> BatchDeleteIssues(IEnumerable<Guid> issueIds)
        {
            if (issueIds == null)
            {
                throw new ArgumentNullException(nameof(issueIds));
            }

            var targets = issueIds.Where(id => id != Guid.Empty).Distinct().ToList();
            var images = new List<IssueImage>();
            if (targets.Count == 0)
            {
                return images;
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var issueId in targets)
                {
                    DeleteIssueInTransaction(connection, transaction, issueId, images);
                }

                SyncIssueNumberSequenceAfterDelete(connection, transaction);
                transaction.Commit();
            }

            return images;
        }

        private static void DeleteIssueInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            List<IssueImage> images)
        {
            string deletedTitle = null;
            long deletedNumber = 0;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT Title, IssueNumber FROM Issues WHERE Id = @IssueId;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        throw new InvalidOperationException(
                            "The issue could not be deleted because it no longer exists.");
                    }

                    deletedTitle = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                    deletedNumber = reader.IsDBNull(1)
                        ? 0L
                        : Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture);
                }
            }

            using (var tombCmd = connection.CreateCommand())
            {
                tombCmd.Transaction = transaction;
                tombCmd.CommandText =
                    @"INSERT OR REPLACE INTO DeletedIssueTombstones
                      (IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc)
                      VALUES (@IssueId, @Title, @DisplayId, @DeletedBy, @DeletedAtUtc);";
                tombCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                tombCmd.Parameters.AddWithValue("@Title", deletedTitle ?? string.Empty);
                tombCmd.Parameters.AddWithValue("@DisplayId", deletedNumber > 0 ? Issue.FormatDisplayId(deletedNumber) : string.Empty);
                tombCmd.Parameters.AddWithValue("@DeletedBy", GetActorName());
                tombCmd.Parameters.AddWithValue("@DeletedAtUtc", FormatUtc(DateTime.UtcNow));
                tombCmd.ExecuteNonQuery();
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT Id, RelativePath, CreatedAtUtc
                      FROM IssueImages
                      WHERE IssueId = @IssueId;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var imageId = Guid.Parse(reader.GetString(0));
                        var relativePath = reader.GetString(1);
                        if (!string.Equals(
                            relativePath,
                            GetRelativeImagePath(issueId, imageId),
                            StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid issue image path.");
                        }

                        images.Add(new IssueImage(
                            imageId,
                            issueId,
                            relativePath,
                            ParseUtc(reader.GetString(2))));
                    }
                }
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"DELETE FROM IssueHistoryChanges
                      WHERE HistoryId IN
                          (SELECT Id FROM IssueHistory WHERE IssueId = @IssueId);
                      DELETE FROM IssueHistory WHERE IssueId = @IssueId;
                      DELETE FROM IssueImages WHERE IssueId = @IssueId;
                      DELETE FROM IssueComments WHERE IssueId = @IssueId;
                      DELETE FROM IssueWatchers WHERE IssueId = @IssueId;
                      DELETE FROM IssueCustomFieldValues WHERE IssueId = @IssueId;
                      DELETE FROM IssueAttachments WHERE IssueId = @IssueId;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                command.ExecuteNonQuery();
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM Issues WHERE Id = @IssueId;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException(
                        "The issue could not be deleted because it no longer exists.");
                }
            }
        }

        /// <summary>
        /// Aligns the sequence counter with the highest remaining issue number
        /// so deleting the latest issue(s) lets the next created issue reuse
        /// the trailing number, and restarts at 1 when no issues remain.
        /// </summary>
        private static void SyncIssueNumberSequenceAfterDelete(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"UPDATE IssueNumberSequence
                      SET NextNumber = COALESCE(
                          (SELECT MAX(IssueNumber) FROM Issues WHERE IssueNumber > 0),
                          0) + 1
                      WHERE Id = 1;";
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidDataException(
                        "The issue number sequence is missing or invalid.");
                }
            }
        }

        /// <summary>
        /// Renumbers every issue to 1..N in creation order so a list that lost
        /// issues can show ISSUE-001 again without deleting the remaining
        /// issues. Attached images, history and viewpoints are kept.
        /// </summary>
        /// <returns>The number of issues whose identifier changed.</returns>
        public int RenumberIssues()
        {
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var issueIds = new List<Guid>();
                var currentNumbers = new List<long>();
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT Id, IssueNumber
                          FROM Issues
                          ORDER BY CreatedAtUtc, rowid;";
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            issueIds.Add(Guid.Parse(reader.GetString(0)));
                            currentNumbers.Add(Convert.ToInt64(
                                reader.GetValue(1),
                                CultureInfo.InvariantCulture));
                        }
                    }
                }

                var changed = 0;
                for (var index = 0; index < issueIds.Count; index++)
                {
                    if (currentNumbers[index] != index + 1)
                    {
                        changed++;
                    }
                }

                if (changed > 0)
                {
                    // Park every number outside the target range first, otherwise
                    // the unique index collides while the numbers are shuffled.
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText =
                            "UPDATE Issues SET IssueNumber = -1 - rowid;";
                        command.ExecuteNonQuery();
                    }

                    var actor = GetActorName();
                    var occurredAtUtc = DateTime.UtcNow;
                    for (var index = 0; index < issueIds.Count; index++)
                    {
                        var issueNumber = (long)index + 1;
                        using (var command = connection.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText =
                                @"UPDATE Issues
                                  SET IssueNumber = @IssueNumber
                                  WHERE Id = @Id;";
                            command.Parameters.AddWithValue("@IssueNumber", issueNumber);
                            command.Parameters.AddWithValue(
                                "@Id",
                                issueIds[index].ToString("D"));
                            if (command.ExecuteNonQuery() != 1)
                            {
                                throw new InvalidOperationException(
                                    "An issue could not be renumbered because it no longer exists.");
                            }
                        }

                        if (currentNumbers[index] == issueNumber)
                        {
                            continue;
                        }

                        var changes = new List<IssueHistoryChange>
                        {
                            new IssueHistoryChange(
                                "IssueNumber",
                                FormatIssueNumber(currentNumbers[index]),
                                FormatIssueNumber(issueNumber))
                        };
                        InsertHistory(
                            connection,
                            transaction,
                            issueIds[index],
                            IssueHistoryAction.Updated,
                            actor,
                            occurredAtUtc,
                            changes);
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"UPDATE IssueNumberSequence
                          SET NextNumber = @NextNumber
                          WHERE Id = 1;";
                    command.Parameters.AddWithValue(
                        "@NextNumber",
                        (long)issueIds.Count + 1);
                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidDataException(
                            "The issue number sequence is missing or invalid.");
                    }
                }

                transaction.Commit();
                return changed;
            }
        }

        private static string FormatIssueNumber(long issueNumber)
        {
            return issueNumber <= 0
                ? string.Empty
                : "ISSUE-" + issueNumber.ToString("D3", CultureInfo.InvariantCulture);
        }

        public void UpdateViewpointReference(Guid issueId, string viewpointReference)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            Guid viewpointId;
            if (!Guid.TryParse(viewpointReference, out viewpointId))
            {
                throw new ArgumentException(
                    "A valid Navisworks viewpoint reference is required.",
                    nameof(viewpointReference));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                string previousReference;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        "SELECT ViewpointReference FROM Issues WHERE Id = @Id;";
                    command.Parameters.AddWithValue("@Id", issueId.ToString("D"));
                    var value = command.ExecuteScalar();
                    if (value == null)
                    {
                        throw new InvalidOperationException(
                            "The viewpoint could not be saved because the issue no longer exists.");
                    }

                    previousReference = value == DBNull.Value
                        ? null
                        : Convert.ToString(value, CultureInfo.InvariantCulture);
                }

                var newReference = viewpointId.ToString("D");
                var occurredAtUtc = DateTime.UtcNow;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"UPDATE Issues
                          SET ViewpointReference = @ViewpointReference,
                              UpdatedAtUtc = @UpdatedAtUtc
                          WHERE Id = @Id;";
                    command.Parameters.AddWithValue("@Id", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@ViewpointReference", newReference);
                    command.Parameters.AddWithValue(
                        "@UpdatedAtUtc",
                        FormatUtc(occurredAtUtc));

                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The viewpoint could not be saved because the issue no longer exists.");
                    }
                }

                if (!string.Equals(
                    previousReference,
                    newReference,
                    StringComparison.Ordinal))
                {
                    InsertHistory(
                        connection,
                        transaction,
                        issueId,
                        IssueHistoryAction.ViewpointSaved,
                        GetActorName(),
                        occurredAtUtc,
                        new List<IssueHistoryChange>
                        {
                            new IssueHistoryChange(
                                "ViewpointReference",
                                previousReference,
                                newReference)
                        });
                }

                transaction.Commit();
            }
        }

        public IssueImage AddIssueImage(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            var relativePath = GetRelativeImagePath(issueId, imageId);
            var createdAtUtc = DateTime.UtcNow;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"UPDATE IssueImages
                          SET DisplayOrder = DisplayOrder + 1
                          WHERE IssueId = @IssueId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.ExecuteNonQuery();
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueImages
                              (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, 0
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@RelativePath", relativePath);
                    command.Parameters.AddWithValue(
                        "@CreatedAtUtc",
                        FormatUtc(createdAtUtc));

                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The snapshot could not be attached because the issue no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, createdAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    createdAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Images", null, imageId.ToString("D"))
                    });
                transaction.Commit();
            }

            return new IssueImage(imageId, issueId, relativePath, createdAtUtc);
        }

        public IList<IssueImage> GetIssueImages(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var images = new List<IssueImage>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, RelativePath, CreatedAtUtc
                      FROM IssueImages
                      WHERE IssueId = @IssueId
                      ORDER BY DisplayOrder, CreatedAtUtc DESC, rowid DESC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var imageId = Guid.Parse(reader.GetString(0));
                        var storedIssueId = Guid.Parse(reader.GetString(1));
                        var relativePath = reader.GetString(2);
                        if (!string.Equals(
                            relativePath,
                            GetRelativeImagePath(storedIssueId, imageId),
                            StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid issue image path.");
                        }

                        images.Add(new IssueImage(
                            imageId,
                            storedIssueId,
                            relativePath,
                            ParseUtc(reader.GetString(3))));
                    }
                }
            }

            return images;
        }

        public bool ReorderIssueImages(
            Guid issueId,
            IList<Guid> orderedImageIds)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (orderedImageIds == null)
            {
                throw new ArgumentNullException(nameof(orderedImageIds));
            }

            var requestedOrder = orderedImageIds.ToList();
            if (requestedOrder.Any(imageId => imageId == Guid.Empty)
                || requestedOrder.Distinct().Count() != requestedOrder.Count)
            {
                throw new ArgumentException(
                    "Image order must contain unique, non-empty image IDs.",
                    nameof(orderedImageIds));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (command.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "Images could not be reordered because the issue no longer exists.");
                    }
                }

                var currentOrder = new List<Guid>();
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT Id
                          FROM IssueImages
                          WHERE IssueId = @IssueId
                          ORDER BY DisplayOrder, CreatedAtUtc DESC, rowid DESC;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            currentOrder.Add(Guid.Parse(reader.GetString(0)));
                        }
                    }
                }

                if (currentOrder.Count != requestedOrder.Count
                    || !new HashSet<Guid>(currentOrder).SetEquals(requestedOrder))
                {
                    throw new InvalidOperationException(
                        "The issue's image list changed. Reload the images and try again.");
                }

                if (currentOrder.SequenceEqual(requestedOrder))
                {
                    transaction.Commit();
                    return false;
                }

                for (var index = 0; index < requestedOrder.Count; index++)
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText =
                            @"UPDATE IssueImages
                              SET DisplayOrder = @DisplayOrder
                              WHERE IssueId = @IssueId AND Id = @ImageId;";
                        command.Parameters.AddWithValue("@DisplayOrder", index);
                        command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        command.Parameters.AddWithValue(
                            "@ImageId",
                            requestedOrder[index].ToString("D"));
                        if (command.ExecuteNonQuery() != 1)
                        {
                            throw new InvalidOperationException(
                                "An issue image could not be reordered because it no longer exists.");
                        }
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageOrder",
                            FormatImageOrder(currentOrder),
                            FormatImageOrder(requestedOrder))
                    });
                transaction.Commit();
                return true;
            }
        }

        public void UpdateIssueImage(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT 1
                          FROM IssueImages
                          WHERE IssueId = @IssueId AND Id = @ImageId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    if (command.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "The image could not be updated because it no longer exists.");
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageEdited",
                            null,
                            imageId.ToString("D"))
                    });
                transaction.Commit();
            }
        }

        public IssueImage RemoveIssueImage(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                IssueImage image;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT RelativePath, CreatedAtUtc
                          FROM IssueImages
                          WHERE IssueId = @IssueId AND Id = @Id;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));

                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            throw new InvalidOperationException(
                                "The snapshot could not be removed because it no longer exists.");
                        }

                        var relativePath = reader.GetString(0);
                        if (!string.Equals(
                            relativePath,
                            GetRelativeImagePath(issueId, imageId),
                            StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid issue image path.");
                        }

                        image = new IssueImage(
                            imageId,
                            issueId,
                            relativePath,
                            ParseUtc(reader.GetString(1)));
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        "DELETE FROM IssueImages WHERE IssueId = @IssueId AND Id = @Id;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The snapshot could not be removed because it no longer exists.");
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Images", imageId.ToString("D"), null)
                    });
                transaction.Commit();
                return image;
            }
        }

        public static string GetRelativeImagePath(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            return "images/"
                + issueId.ToString("D")
                + "/"
                + imageId.ToString("D")
                + ".png";
        }

        public static string GetRelativeAttachmentPath(
            Guid issueId,
            Guid attachmentId,
            string fileExtension)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            var ext = (fileExtension ?? string.Empty).Trim().ToLowerInvariant();
            if (ext.Length > 0 && !ext.StartsWith(".", StringComparison.Ordinal))
            {
                ext = "." + ext;
            }

            if (ext.IndexOf('/') >= 0 || ext.IndexOf('\\') >= 0)
            {
                throw new ArgumentException("Invalid file extension.", nameof(fileExtension));
            }

            return "files/"
                + issueId.ToString("D")
                + "/"
                + attachmentId.ToString("D")
                + ext;
        }

        public IList<SavedFilterView> GetSavedFilterViews()
        {
            var result = new List<SavedFilterView>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                             AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                             VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc
                      FROM SavedFilterViews
                      ORDER BY DisplayOrder, CreatedAtUtc;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new SavedFilterView
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Name = reader.GetString(1),
                            IconTag = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            SearchText = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            StatusesCsv = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                            PrioritiesCsv = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                            AssigneesCsv = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                            DueFiltersCsv = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                            SourcesCsv = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                            TypesCsv = reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                            VisibilityCsv = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                            WatchersCsv = reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
                            DisplayOrder = Convert.ToInt32(reader.GetValue(12), CultureInfo.InvariantCulture),
                            CreatedAtUtc = ParseUtc(reader.GetString(13))
                        });
                    }
                }
            }

            return result;
        }

        public void SaveFilterView(SavedFilterView view)
        {
            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            var name = (view.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Saved view name is required.", nameof(view));
            }

            if (view.Id == Guid.Empty)
            {
                view.Id = Guid.NewGuid();
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText =
                        "SELECT Id FROM SavedFilterViews WHERE LOWER(Name) = LOWER(@Name) AND Id <> @Id LIMIT 1;";
                    check.Parameters.AddWithValue("@Name", name);
                    check.Parameters.AddWithValue("@Id", view.Id.ToString("D"));
                    var existingId = check.ExecuteScalar() as string;
                    if (!string.IsNullOrWhiteSpace(existingId) && Guid.TryParse(existingId, out var parsedId))
                    {
                        view.Id = parsedId;
                    }
                }

                if (view.DisplayOrder <= 0)
                {
                    using (var maxCmd = connection.CreateCommand())
                    {
                        maxCmd.Transaction = transaction;
                        maxCmd.CommandText = "SELECT COALESCE(MAX(DisplayOrder), 0) + 1 FROM SavedFilterViews;";
                        view.DisplayOrder = Convert.ToInt32(maxCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                    }
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT OR REPLACE INTO SavedFilterViews
                          (Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                           AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                           VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc)
                          VALUES
                          (@Id, @Name, @IconTag, @SearchText, @StatusesCsv, @PrioritiesCsv,
                           @AssigneesCsv, @DueFiltersCsv, @SourcesCsv, @TypesCsv,
                           @VisibilityCsv, @WatchersCsv, @DisplayOrder, @CreatedAtUtc);";
                    cmd.Parameters.AddWithValue("@Id", view.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@Name", name);
                    cmd.Parameters.AddWithValue("@IconTag", view.IconTag ?? string.Empty);
                    cmd.Parameters.AddWithValue("@SearchText", view.SearchText ?? string.Empty);
                    cmd.Parameters.AddWithValue("@StatusesCsv", view.StatusesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@PrioritiesCsv", view.PrioritiesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@AssigneesCsv", view.AssigneesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@DueFiltersCsv", view.DueFiltersCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@SourcesCsv", view.SourcesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@TypesCsv", view.TypesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@VisibilityCsv", view.VisibilityCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@WatchersCsv", view.WatchersCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@DisplayOrder", view.DisplayOrder);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(view.CreatedAtUtc == default(DateTime) ? DateTime.UtcNow : view.CreatedAtUtc));
                    cmd.ExecuteNonQuery();
                }

                transaction.Commit();
            }
        }

        public void DeleteSavedFilterView(Guid viewId)
        {
            if (viewId == Guid.Empty)
            {
                return;
            }

            using (var connection = OpenWriteConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM SavedFilterViews WHERE Id = @Id;";
                command.Parameters.AddWithValue("@Id", viewId.ToString("D"));
                command.ExecuteNonQuery();
            }
        }

        public IList<CustomFieldDefinition> GetCustomFieldDefinitions(bool activeOnly = false)
        {
            var result = new List<CustomFieldDefinition>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = activeOnly
                    ? @"SELECT Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc
                        FROM CustomFieldDefinitions
                        WHERE IsActive = 1
                        ORDER BY DisplayOrder, Name;"
                    : @"SELECT Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc
                        FROM CustomFieldDefinitions
                        ORDER BY DisplayOrder, Name;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new CustomFieldDefinition
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Name = reader.GetString(1),
                            FieldType = ParseEnum<CustomFieldType>(reader.GetString(2)),
                            Options = CustomFieldDefinition.ParseOptionsText(
                                reader.IsDBNull(3) ? string.Empty : reader.GetString(3)).ToList(),
                            DisplayOrder = Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture),
                            IsRequired = Convert.ToInt64(reader.GetValue(5), CultureInfo.InvariantCulture) != 0,
                            IsActive = Convert.ToInt64(reader.GetValue(6), CultureInfo.InvariantCulture) != 0,
                            CreatedAtUtc = ParseUtc(reader.GetString(7))
                        });
                    }
                }
            }

            return result;
        }

        public void SaveCustomFieldDefinitions(IList<CustomFieldDefinition> definitions)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            var normalized = new List<CustomFieldDefinition>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < definitions.Count; index++)
            {
                var item = definitions[index];
                if (item == null || string.IsNullOrWhiteSpace(item.Name))
                {
                    throw new ArgumentException("Each custom field must have a name.", nameof(definitions));
                }

                var trimmedName = item.Name.Trim();
                if (!seenNames.Add(trimmedName))
                {
                    throw new ArgumentException(
                        "Duplicate custom field name: " + trimmedName,
                        nameof(definitions));
                }

                var clone = item.Clone();
                clone.Name = trimmedName;
                clone.DisplayOrder = index;
                if (clone.CreatedAtUtc.Kind != DateTimeKind.Utc)
                {
                    clone.CreatedAtUtc = DateTime.UtcNow;
                }

                normalized.Add(clone);
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var keepIds = new HashSet<Guid>(normalized.Select(d => d.Id));
                var existingIds = new List<Guid>();
                using (var selectCmd = connection.CreateCommand())
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText = "SELECT Id FROM CustomFieldDefinitions;";
                    using (var reader = selectCmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            existingIds.Add(Guid.Parse(reader.GetString(0)));
                        }
                    }
                }

                foreach (var oldId in existingIds)
                {
                    if (!keepIds.Contains(oldId))
                    {
                        using (var delValCmd = connection.CreateCommand())
                        {
                            delValCmd.Transaction = transaction;
                            delValCmd.CommandText =
                                @"DELETE FROM IssueCustomFieldValues WHERE FieldId = @FieldId;
                                  DELETE FROM CustomFieldDefinitions WHERE Id = @FieldId;";
                            delValCmd.Parameters.AddWithValue("@FieldId", oldId.ToString("D"));
                            delValCmd.ExecuteNonQuery();
                        }
                    }
                }

                foreach (var def in normalized)
                {
                    using (var upsertCmd = connection.CreateCommand())
                    {
                        upsertCmd.Transaction = transaction;
                        upsertCmd.CommandText =
                            @"INSERT INTO CustomFieldDefinitions
                                  (Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc)
                              VALUES
                                  (@Id, @Name, @FieldType, @OptionsText, @DisplayOrder, @IsRequired, @IsActive, @CreatedAtUtc)
                              ON CONFLICT(Id) DO UPDATE SET
                                  Name = excluded.Name,
                                  FieldType = excluded.FieldType,
                                  OptionsText = excluded.OptionsText,
                                  DisplayOrder = excluded.DisplayOrder,
                                  IsRequired = excluded.IsRequired,
                                  IsActive = excluded.IsActive;";
                        upsertCmd.Parameters.AddWithValue("@Id", def.Id.ToString("D"));
                        upsertCmd.Parameters.AddWithValue("@Name", def.Name);
                        upsertCmd.Parameters.AddWithValue("@FieldType", def.FieldType.ToString());
                        upsertCmd.Parameters.AddWithValue("@OptionsText", def.OptionsText);
                        upsertCmd.Parameters.AddWithValue("@DisplayOrder", def.DisplayOrder);
                        upsertCmd.Parameters.AddWithValue("@IsRequired", def.IsRequired ? 1 : 0);
                        upsertCmd.Parameters.AddWithValue("@IsActive", def.IsActive ? 1 : 0);
                        upsertCmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(def.CreatedAtUtc));
                        upsertCmd.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
        }

        public IssueAttachment AddIssueAttachment(
            Guid issueId,
            Guid attachmentId,
            string originalFileName,
            long fileSizeBytes)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            if (string.IsNullOrWhiteSpace(originalFileName))
            {
                throw new ArgumentException("File name is required.", nameof(originalFileName));
            }

            var safeName = Path.GetFileName(originalFileName.Trim());
            var relativePath = GetRelativeAttachmentPath(
                issueId,
                attachmentId,
                Path.GetExtension(safeName));
            var createdAtUtc = DateTime.UtcNow;

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueAttachments
                              (Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc)
                          SELECT @Id, @IssueId, @OriginalFileName, @RelativePath, @FileSizeBytes, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    command.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@OriginalFileName", safeName);
                    command.Parameters.AddWithValue("@RelativePath", relativePath);
                    command.Parameters.AddWithValue("@FileSizeBytes", fileSizeBytes);
                    command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));

                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The file could not be attached because the issue no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, createdAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    createdAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Attachments", null, safeName)
                    });
                transaction.Commit();
            }

            return new IssueAttachment(
                attachmentId,
                issueId,
                safeName,
                relativePath,
                fileSizeBytes,
                createdAtUtc);
        }

        public IList<IssueAttachment> GetIssueAttachments(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var list = new List<IssueAttachment>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc
                      FROM IssueAttachments
                      WHERE IssueId = @IssueId
                      ORDER BY CreatedAtUtc DESC, rowid DESC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var attId = Guid.Parse(reader.GetString(0));
                        var storedIssueId = Guid.Parse(reader.GetString(1));
                        var origName = reader.GetString(2);
                        var relPath = reader.GetString(3);
                        var expected = GetRelativeAttachmentPath(
                            storedIssueId,
                            attId,
                            Path.GetExtension(origName));
                        if (!string.Equals(relPath, expected, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid attachment path.");
                        }

                        list.Add(new IssueAttachment(
                            attId,
                            storedIssueId,
                            origName,
                            relPath,
                            Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture),
                            ParseUtc(reader.GetString(5))));
                    }
                }
            }

            return list;
        }

        public IDictionary<Guid, int> GetAttachmentCounts()
        {
            var counts = new Dictionary<Guid, int>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT IssueId, COUNT(*)
                      FROM IssueAttachments
                      GROUP BY IssueId;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        Guid issueId;
                        if (Guid.TryParse(reader.GetString(0), out issueId))
                        {
                            counts[issueId] = Convert.ToInt32(
                                reader.GetValue(1),
                                CultureInfo.InvariantCulture);
                        }
                    }
                }
            }

            return counts;
        }

        public IssueAttachment DeleteIssueAttachment(Guid issueId, Guid attachmentId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            var occurredAtUtc = DateTime.UtcNow;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                IssueAttachment attachment = null;
                using (var selectCmd = connection.CreateCommand())
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText =
                        @"SELECT OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc
                          FROM IssueAttachments
                          WHERE IssueId = @IssueId AND Id = @Id;";
                    selectCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    selectCmd.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    using (var reader = selectCmd.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            throw new InvalidOperationException(
                                "The attachment could not be deleted because it no longer exists.");
                        }

                        var origName = reader.GetString(0);
                        var relPath = reader.GetString(1);
                        var expected = GetRelativeAttachmentPath(
                            issueId,
                            attachmentId,
                            Path.GetExtension(origName));
                        if (!string.Equals(relPath, expected, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid attachment path.");
                        }

                        attachment = new IssueAttachment(
                            attachmentId,
                            issueId,
                            origName,
                            relPath,
                            Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture),
                            ParseUtc(reader.GetString(3)));
                    }
                }

                using (var delCmd = connection.CreateCommand())
                {
                    delCmd.Transaction = transaction;
                    delCmd.CommandText =
                        "DELETE FROM IssueAttachments WHERE IssueId = @IssueId AND Id = @Id;";
                    delCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    delCmd.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    if (delCmd.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The attachment could not be deleted because it no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Attachments", attachment.OriginalFileName, null)
                    });
                transaction.Commit();
                return attachment;
            }
        }

        public IssueComment AddComment(
            Guid issueId,
            string body,
            string author = null,
            DateTime? createdAtUtc = null)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                throw new ArgumentException("Comment text is required.", nameof(body));
            }

            var resolvedAuthor = string.IsNullOrWhiteSpace(author)
                ? GetActorName()
                : author.Trim();
            var timestampUtc = createdAtUtc.HasValue
                ? (createdAtUtc.Value.Kind == DateTimeKind.Utc
                    ? createdAtUtc.Value
                    : createdAtUtc.Value.ToUniversalTime())
                : DateTime.UtcNow;
            var comment = new IssueComment(
                Guid.NewGuid(),
                issueId,
                resolvedAuthor,
                body,
                timestampUtc);

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var existsCommand = connection.CreateCommand())
                {
                    existsCommand.Transaction = transaction;
                    existsCommand.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId;";
                    existsCommand.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (existsCommand.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "The comment could not be saved because the issue no longer exists.");
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueComments (Id, IssueId, Author, Body, CreatedAtUtc)
                          VALUES (@Id, @IssueId, @Author, @Body, @CreatedAtUtc);";
                    command.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", comment.IssueId.ToString("D"));
                    command.Parameters.AddWithValue("@Author", comment.Author);
                    command.Parameters.AddWithValue("@Body", comment.Body);
                    command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(comment.CreatedAtUtc));
                    command.ExecuteNonQuery();
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, timestampUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    resolvedAuthor,
                    timestampUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Comment", null, comment.Body)
                    });
                transaction.Commit();
            }

            return comment;
        }

        public IList<IssueComment> GetComments(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var comments = new List<IssueComment>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, Author, Body, CreatedAtUtc
                      FROM IssueComments
                      WHERE IssueId = @IssueId
                      ORDER BY CreatedAtUtc ASC, rowid ASC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        comments.Add(new IssueComment(
                            Guid.Parse(reader.GetString(0)),
                            Guid.Parse(reader.GetString(1)),
                            reader.GetString(2),
                            reader.GetString(3),
                            ParseUtc(reader.GetString(4))));
                    }
                }
            }

            return comments;
        }

        public IDictionary<Guid, int> GetCommentCounts()
        {
            var counts = new Dictionary<Guid, int>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT IssueId, COUNT(*)
                      FROM IssueComments
                      GROUP BY IssueId;";

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var issueId = Guid.Parse(reader.GetString(0));
                        var count = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture);
                        counts[issueId] = count;
                    }
                }
            }

            return counts;
        }

        public IList<Issue> GetAll()
        {
            var issues = new List<Issue>();

            using (var connection = OpenConnection())
            {
                var watchersByIssue = LoadAllWatchers(connection);
                var customValuesByIssue = LoadAllCustomFieldValues(connection);
                using (var command = connection.CreateCommand())
                {
                    command.CommandText =
                        @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                 SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                                 IssueNumber, RootCause, PinX, PinY, PinZ,
                                 IssueType, IssueSubtype, StartDate, IsPublished
                          FROM Issues
                          ORDER BY IssueNumber DESC;";

                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            Guid id = Guid.Parse(reader.GetString(0));
                            List<string> watchers;
                            watchersByIssue.TryGetValue(id, out watchers);
                            Dictionary<Guid, string> cfValues;
                            customValuesByIssue.TryGetValue(id, out cfValues);
                            issues.Add(ReadIssue(reader, watchers, cfValues));
                        }
                    }
                }
            }

            return issues;
        }

        public IList<IssueHistoryEntry> GetHistory(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var history = new List<IssueHistoryEntry>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT h.Id, h.IssueId, h.Action, h.Actor, h.OccurredAtUtc,
                             c.FieldName, c.PreviousValue, c.NewValue
                      FROM IssueHistory h
                      LEFT JOIN IssueHistoryChanges c ON c.HistoryId = h.Id
                      WHERE h.IssueId = @IssueId
                      ORDER BY h.OccurredAtUtc DESC, h.rowid DESC, c.FieldName;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    IssueHistoryEntry currentEntry = null;
                    string currentEntryId = null;
                    while (reader.Read())
                    {
                        var entryId = reader.GetString(0);
                        if (!string.Equals(
                            currentEntryId,
                            entryId,
                            StringComparison.Ordinal))
                        {
                            currentEntry = new IssueHistoryEntry(
                                Guid.Parse(entryId),
                                Guid.Parse(reader.GetString(1)),
                                ParseEnum<IssueHistoryAction>(reader.GetString(2)),
                                reader.GetString(3),
                                ParseUtc(reader.GetString(4)));
                            history.Add(currentEntry);
                            currentEntryId = entryId;
                        }

                        if (!reader.IsDBNull(5))
                        {
                            currentEntry.AddChange(new IssueHistoryChange(
                                reader.GetString(5),
                                reader.IsDBNull(6) ? null : reader.GetString(6),
                                reader.IsDBNull(7) ? null : reader.GetString(7)));
                        }
                    }
                }
            }

            return history;
        }

        private void Initialize()
        {
            if (IsReadOnly)
            {
                if (!File.Exists(DatabasePath))
                {
                    throw new UnauthorizedAccessException(
                        string.IsNullOrWhiteSpace(ReadOnlyReason)
                            ? "The shared database does not exist and cannot be created in Read-Only mode."
                            : ReadOnlyReason);
                }

                int roVersion;
                using (var connection = OpenConnection())
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT Version FROM SchemaInfo WHERE Id = 1;";
                    roVersion = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                if (roVersion != CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Database schema v{0} requires upgrade to v{1}, which cannot run in Read-Only mode.",
                            roVersion,
                            CurrentSchemaVersion));
                }

                return;
            }

            using (var connection = OpenWriteConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"PRAGMA journal_mode = DELETE;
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
                      );";
                command.ExecuteNonQuery();
            }

            int version;
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT Version FROM SchemaInfo WHERE Id = 1;";
                version = Convert.ToInt32(
                    command.ExecuteScalar(),
                    CultureInfo.InvariantCulture);
            }

            if (version == 1)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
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
                    transaction.Commit();
                }

                version = 2;
            }

            if (version == 2)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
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
                    transaction.Commit();
                }

                version = 3;
            }

            if (version == 3)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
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
                    transaction.Commit();
                }

                version = 4;
            }

            if (version == 4)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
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
                    transaction.Commit();
                }

                version = 5;
            }

            if (version == 5)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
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
                    transaction.Commit();
                }

                version = 6;
            }

            if (version == 6)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"ALTER TABLE Issues ADD COLUMN DueDate TEXT NULL;
                          UPDATE SchemaInfo SET Version = 7 WHERE Id = 1;";
                    command.ExecuteNonQuery();
                    transaction.Commit();
                }

                version = 7;
            }

            if (version == 7)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"ALTER TABLE Issues ADD COLUMN Level TEXT NOT NULL DEFAULT '';
                          ALTER TABLE Issues ADD COLUMN Location TEXT NOT NULL DEFAULT '';
                          UPDATE SchemaInfo SET Version = 8 WHERE Id = 1;";
                    command.ExecuteNonQuery();
                    transaction.Commit();
                }

                version = 8;
            }

            if (version == 8)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion8To9(connection, transaction);
                    transaction.Commit();
                }

                version = 9;
            }

            if (version == 9)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion9To10(connection, transaction);
                    transaction.Commit();
                }

                version = 10;
            }

            if (version == 10)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion10To11(connection, transaction);
                    transaction.Commit();
                }

                version = 11;
            }

            if (version == 11)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion11To12(connection, transaction);
                    transaction.Commit();
                }

                version = 12;
            }

            if (version == 12)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion12To13(connection, transaction);
                    transaction.Commit();
                }

                version = 13;
            }

            if (version == 13)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion13To14(connection, transaction);
                    transaction.Commit();
                }

                version = 14;
            }

            if (version == 14)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion14To15(connection, transaction);
                    transaction.Commit();
                }

                version = 15;
            }

            if (version == 15)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion15To16(connection, transaction);
                    transaction.Commit();
                }

                version = 16;
            }

            if (version == 16)
            {
                using (var connection = OpenConnection())
                using (var transaction = connection.BeginTransaction())
                {
                    MigrateVersion16To17(connection, transaction);
                    transaction.Commit();
                }

                version = 17;
            }

            if (version != CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Unsupported issue database schema version: {0}.",
                        version));
            }
        }

        internal static void MigrateVersion8To9(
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

        internal static void MigrateVersion9To10(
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
        internal static void MigrateVersion10To11(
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
        internal static void MigrateVersion11To12(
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
        internal static void MigrateVersion12To13(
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
        internal static void MigrateVersion13To14(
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
        internal static void MigrateVersion14To15(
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
        internal static void MigrateVersion15To16(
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
        internal static void MigrateVersion16To17(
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

        public long PeekNextIssueNumber()
        {
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COALESCE(NextNumber, 1) FROM IssueNumberSequence WHERE Id = 1;";
                var scalar = command.ExecuteScalar();
                return scalar == null || scalar == DBNull.Value
                    ? 1L
                    : Math.Max(1L, Convert.ToInt64(scalar, CultureInfo.InvariantCulture));
            }
        }

        public void AddFromSync(Issue issue, string remoteDisplayId)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var delTomb = connection.CreateCommand())
                {
                    delTomb.Transaction = transaction;
                    delTomb.CommandText = "DELETE FROM DeletedIssueTombstones WHERE IssueId = @IssueId;";
                    delTomb.Parameters.AddWithValue("@IssueId", issue.Id.ToString("D"));
                    delTomb.ExecuteNonQuery();
                }

                var issueNumber = InsertIssue(connection, transaction, issue);
                var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                var changes = CreateCreationChanges(issue, fieldNames);
                if (!string.IsNullOrWhiteSpace(remoteDisplayId))
                {
                    changes.Add(new IssueHistoryChange(
                        "IssueId",
                        remoteDisplayId,
                        Issue.FormatDisplayId(issueNumber)));
                }

                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Created,
                    GetActorName(),
                    DateTime.UtcNow,
                    changes);
                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
            }
        }

        public bool ImportCommentFromSync(IssueComment comment)
        {
            if (comment == null)
            {
                throw new ArgumentNullException(nameof(comment));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT 1 FROM IssueComments WHERE Id = @Id LIMIT 1;";
                    check.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    if (check.ExecuteScalar() != null)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueComments (Id, IssueId, Author, Body, CreatedAtUtc)
                          SELECT @Id, @IssueId, @Author, @Body, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", comment.IssueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@Author", comment.Author);
                    cmd.Parameters.AddWithValue("@Body", comment.Body);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(comment.CreatedAtUtc));
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        public bool ImportImageFromSync(Guid issueId, Guid imageId, DateTime createdAtUtc)
        {
            if (issueId == Guid.Empty || imageId == Guid.Empty)
            {
                return false;
            }

            var relativePath = GetRelativeImagePath(issueId, imageId);
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT 1 FROM IssueImages WHERE Id = @Id LIMIT 1;";
                    check.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    if (check.ExecuteScalar() != null)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                long nextOrder = 0;
                using (var ordCmd = connection.CreateCommand())
                {
                    ordCmd.Transaction = transaction;
                    ordCmd.CommandText =
                        "SELECT COALESCE(MAX(DisplayOrder), -1) + 1 FROM IssueImages WHERE IssueId = @IssueId;";
                    ordCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    nextOrder = Convert.ToInt64(ordCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueImages (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, @DisplayOrder
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@RelativePath", relativePath);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));
                    cmd.Parameters.AddWithValue("@DisplayOrder", nextOrder);
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        public bool ImportAttachmentFromSync(IssueAttachment attachment)
        {
            if (attachment == null)
            {
                throw new ArgumentNullException(nameof(attachment));
            }

            var relativePath = GetRelativeAttachmentPath(
                attachment.IssueId,
                attachment.Id,
                Path.GetExtension(attachment.OriginalFileName));
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT 1 FROM IssueAttachments WHERE Id = @Id LIMIT 1;";
                    check.Parameters.AddWithValue("@Id", attachment.Id.ToString("D"));
                    if (check.ExecuteScalar() != null)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueAttachments
                              (Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc)
                          SELECT @Id, @IssueId, @OriginalFileName, @RelativePath, @FileSizeBytes, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", attachment.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", attachment.IssueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@OriginalFileName", attachment.OriginalFileName);
                    cmd.Parameters.AddWithValue("@RelativePath", relativePath);
                    cmd.Parameters.AddWithValue("@FileSizeBytes", attachment.FileSizeBytes);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(attachment.CreatedAtUtc));
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        public IList<SyncHistoryEntry> GetSyncHistoryLog(int limit = 25)
        {
            var list = new List<SyncHistoryEntry>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary, WatermarkUtc
                      FROM SyncHistoryLog
                      ORDER BY OccurredAtUtc DESC
                      LIMIT @Limit;";
                command.Parameters.AddWithValue("@Limit", Math.Max(1, limit));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new SyncHistoryEntry
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Direction = reader.GetString(1),
                            PartnerOrFile = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            PackageId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            OccurredAtUtc = ParseUtc(reader.GetString(4)),
                            ItemSummary = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                            WatermarkUtc = reader.IsDBNull(6) || string.IsNullOrWhiteSpace(reader.GetString(6))
                                ? (DateTime?)null
                                : ParseUtc(reader.GetString(6))
                        });
                    }
                }
            }

            return list;
        }

        public void RecordSyncLogEntry(SyncHistoryEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            using (var connection = OpenWriteConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"INSERT INTO SyncHistoryLog
                      (Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary, WatermarkUtc)
                      VALUES
                      (@Id, @Direction, @PartnerOrFile, @PackageId, @OccurredAtUtc, @ItemSummary, @WatermarkUtc);";
                command.Parameters.AddWithValue("@Id", (entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id).ToString("D"));
                command.Parameters.AddWithValue("@Direction", entry.Direction == "Import" ? "Import" : "Export");
                command.Parameters.AddWithValue("@PartnerOrFile", entry.PartnerOrFile ?? string.Empty);
                command.Parameters.AddWithValue("@PackageId", entry.PackageId ?? string.Empty);
                command.Parameters.AddWithValue("@OccurredAtUtc", FormatUtc(entry.OccurredAtUtc));
                command.Parameters.AddWithValue("@ItemSummary", entry.ItemSummary ?? string.Empty);
                command.Parameters.AddWithValue(
                    "@WatermarkUtc",
                    entry.WatermarkUtc.HasValue ? (object)FormatUtc(entry.WatermarkUtc.Value) : DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        public DateTime? GetLastSyncWatermarkUtc(string direction)
        {
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT WatermarkUtc
                      FROM SyncHistoryLog
                      WHERE Direction = @Direction AND WatermarkUtc IS NOT NULL
                      ORDER BY OccurredAtUtc DESC
                      LIMIT 1;";
                command.Parameters.AddWithValue("@Direction", direction);
                var scalar = command.ExecuteScalar() as string;
                return string.IsNullOrWhiteSpace(scalar) ? (DateTime?)null : ParseUtc(scalar);
            }
        }

        public IList<DeletedIssueTombstone> GetDeletedIssueTombstones(DateTime? sinceUtc = null)
        {
            var result = new List<DeletedIssueTombstone>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sinceUtc.HasValue
                    ? @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc
                        FROM DeletedIssueTombstones
                        WHERE DeletedAtUtc > @SinceUtc
                        ORDER BY DeletedAtUtc DESC;"
                    : @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc
                        FROM DeletedIssueTombstones
                        ORDER BY DeletedAtUtc DESC;";
                if (sinceUtc.HasValue)
                {
                    command.Parameters.AddWithValue("@SinceUtc", FormatUtc(sinceUtc.Value));
                }

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new DeletedIssueTombstone
                        {
                            IssueId = Guid.Parse(reader.GetString(0)),
                            Title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                            DisplayId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            DeletedBy = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            DeletedAtUtc = ParseUtc(reader.GetString(4))
                        });
                    }
                }
            }

            return result;
        }

        private static string FormatImageOrder(IEnumerable<Guid> imageIds)
        {
            return string.Join(
                ",",
                imageIds.Select(imageId => imageId.ToString("D")));
        }

        private static void UpdateIssueImageTimestamp(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            DateTime occurredAtUtc)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    "UPDATE Issues SET UpdatedAtUtc = @UpdatedAtUtc WHERE Id = @IssueId;";
                command.Parameters.AddWithValue(
                    "@UpdatedAtUtc",
                    FormatUtc(occurredAtUtc));
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException(
                        "The issue could not be updated because it no longer exists.");
                }
            }
        }

        private static long InsertIssue(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue)
        {
            if (issue.IssueNumber != 0)
            {
                throw new InvalidOperationException(
                    "An issue number is assigned only when a new issue is saved.");
            }

            var issueNumber = AllocateIssueNumber(connection, transaction);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"INSERT INTO Issues
                      (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber,
                       RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished)
                      VALUES
                      (@Id, @Title, @Description, @Status, @Priority, @Assignee, @CreatedAtUtc, @UpdatedAtUtc,
                       @SourceType, @SourceReference, @ViewpointReference, @DueDate, @Level, @Location,
                       @IssueNumber, @RootCause, @PinX, @PinY, @PinZ, @IssueType, @IssueSubtype, @StartDate, @IsPublished);";
                AddIssueParameters(command, issue, true);
                command.Parameters.AddWithValue("@IssueNumber", issueNumber);
                command.ExecuteNonQuery();
            }

            ReplaceWatchers(connection, transaction, issue.Id, issue.Watchers);
            ReplaceCustomFieldValues(connection, transaction, issue.Id, issue.CustomFieldValues);
            return issueNumber;
        }

        private static long AllocateIssueNumber(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"UPDATE IssueNumberSequence
                      SET NextNumber = NextNumber + 1
                      WHERE Id = 1;";
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidDataException(
                        "The issue number sequence is missing or invalid.");
                }

                command.CommandText =
                    "SELECT NextNumber - 1 FROM IssueNumberSequence WHERE Id = 1;";
                var issueNumber = Convert.ToInt64(
                    command.ExecuteScalar(),
                    CultureInfo.InvariantCulture);
                if (issueNumber <= 0)
                {
                    throw new InvalidDataException(
                        "The issue number sequence contains an invalid value.");
                }

                return issueNumber;
            }
        }

        private static Issue GetIssue(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId)
        {
            var watchers = GetWatchers(connection, transaction, issueId);
            var customValues = GetCustomFieldValues(connection, transaction, issueId);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                             SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                             IssueNumber, RootCause, PinX, PinY, PinZ,
                             IssueType, IssueSubtype, StartDate, IsPublished
                      FROM Issues
                      WHERE Id = @Id;";
                command.Parameters.AddWithValue("@Id", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        throw new InvalidOperationException(
                            "The issue could not be updated because it does not exist.");
                    }

                    return ReadIssue(reader, watchers, customValues);
                }
            }
        }

        private static bool ContainsSourceReference(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            IssueSourceType sourceType,
            string sourceReference)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT 1
                      FROM Issues
                      WHERE SourceType = @SourceType
                        AND SourceReference = @SourceReference
                      LIMIT 1;";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", sourceReference);
                return command.ExecuteScalar() != null;
            }
        }

        private static Issue ReadIssue(
            SQLiteDataReader reader,
            IEnumerable<string> watchers = null,
            IEnumerable<KeyValuePair<Guid, string>> customFieldValues = null)
        {
            return new Issue(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                ParseEnum<IssueStatus>(reader.GetString(3)),
                ParseEnum<IssuePriority>(reader.GetString(4)),
                reader.GetString(5),
                ParseUtc(reader.GetString(6)),
                ParseUtc(reader.GetString(7)),
                ParseEnum<IssueSourceType>(reader.GetString(8)),
                reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                reader.IsDBNull(11) ? (DateTime?)null : ParseDueDate(reader.GetString(11)),
                reader.GetString(12),
                reader.GetString(13),
                reader.GetInt64(14),
                reader.IsDBNull(15) ? string.Empty : reader.GetString(15),
                reader.IsDBNull(16) ? (double?)null : Convert.ToDouble(reader.GetValue(16), CultureInfo.InvariantCulture),
                reader.IsDBNull(17) ? (double?)null : Convert.ToDouble(reader.GetValue(17), CultureInfo.InvariantCulture),
                reader.IsDBNull(18) ? (double?)null : Convert.ToDouble(reader.GetValue(18), CultureInfo.InvariantCulture),
                reader.IsDBNull(19) ? string.Empty : reader.GetString(19),
                reader.IsDBNull(20) ? string.Empty : reader.GetString(20),
                reader.IsDBNull(21) ? (DateTime?)null : ParseDueDate(reader.GetString(21)),
                reader.IsDBNull(22) || Convert.ToInt64(reader.GetValue(22), CultureInfo.InvariantCulture) != 0,
                watchers,
                customFieldValues);
        }

        private static Dictionary<Guid, Dictionary<Guid, string>> LoadAllCustomFieldValues(
            SQLiteConnection connection)
        {
            var result = new Dictionary<Guid, Dictionary<Guid, string>>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT IssueId, FieldId, ValueText FROM IssueCustomFieldValues;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        Guid issueId = Guid.Parse(reader.GetString(0));
                        Guid fieldId = Guid.Parse(reader.GetString(1));
                        string val = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                        Dictionary<Guid, string> map;
                        if (!result.TryGetValue(issueId, out map))
                        {
                            map = new Dictionary<Guid, string>();
                            result.Add(issueId, map);
                        }

                        map[fieldId] = val;
                    }
                }
            }

            return result;
        }

        private static Dictionary<Guid, string> GetCustomFieldValues(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId)
        {
            var result = new Dictionary<Guid, string>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT FieldId, ValueText
                      FROM IssueCustomFieldValues
                      WHERE IssueId = @IssueId;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result[Guid.Parse(reader.GetString(0))] =
                            reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    }
                }
            }

            return result;
        }

        private static void ReplaceCustomFieldValues(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            IReadOnlyDictionary<Guid, string> values)
        {
            using (var delCmd = connection.CreateCommand())
            {
                delCmd.Transaction = transaction;
                delCmd.CommandText =
                    "DELETE FROM IssueCustomFieldValues WHERE IssueId = @IssueId;";
                delCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                delCmd.ExecuteNonQuery();
            }

            if (values == null || values.Count == 0)
            {
                return;
            }

            foreach (var pair in values)
            {
                if (pair.Key == Guid.Empty || string.IsNullOrWhiteSpace(pair.Value))
                {
                    continue;
                }

                using (var insCmd = connection.CreateCommand())
                {
                    insCmd.Transaction = transaction;
                    insCmd.CommandText =
                        @"INSERT INTO IssueCustomFieldValues (IssueId, FieldId, ValueText)
                          VALUES (@IssueId, @FieldId, @ValueText);";
                    insCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    insCmd.Parameters.AddWithValue("@FieldId", pair.Key.ToString("D"));
                    insCmd.Parameters.AddWithValue("@ValueText", pair.Value.Trim());
                    insCmd.ExecuteNonQuery();
                }
            }
        }

        private static Dictionary<Guid, string> LoadCustomFieldNamesById(
            SQLiteConnection connection,
            SQLiteTransaction transaction)
        {
            var names = new Dictionary<Guid, string>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT Id, Name FROM CustomFieldDefinitions;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        names[Guid.Parse(reader.GetString(0))] = reader.GetString(1);
                    }
                }
            }

            return names;
        }

        private static Dictionary<Guid, List<string>> LoadAllWatchers(SQLiteConnection connection)
        {
            var result = new Dictionary<Guid, List<string>>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT IssueId, WatcherName
                      FROM IssueWatchers
                      ORDER BY rowid;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        Guid issueId = Guid.Parse(reader.GetString(0));
                        string name = reader.GetString(1);
                        List<string> list;
                        if (!result.TryGetValue(issueId, out list))
                        {
                            list = new List<string>();
                            result.Add(issueId, list);
                        }

                        list.Add(name);
                    }
                }
            }

            return result;
        }

        private static List<string> GetWatchers(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId)
        {
            var list = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT WatcherName
                      FROM IssueWatchers
                      WHERE IssueId = @IssueId
                      ORDER BY rowid;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(reader.GetString(0));
                    }
                }
            }

            return list;
        }

        private static void ReplaceWatchers(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            IReadOnlyList<string> watchers)
        {
            using (var deleteCommand = connection.CreateCommand())
            {
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText =
                    "DELETE FROM IssueWatchers WHERE IssueId = @IssueId;";
                deleteCommand.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                deleteCommand.ExecuteNonQuery();
            }

            if (watchers == null || watchers.Count == 0)
            {
                return;
            }

            foreach (var watcher in watchers)
            {
                if (string.IsNullOrWhiteSpace(watcher))
                {
                    continue;
                }

                using (var insertCommand = connection.CreateCommand())
                {
                    insertCommand.Transaction = transaction;
                    insertCommand.CommandText =
                        @"INSERT OR IGNORE INTO IssueWatchers (IssueId, WatcherName)
                          VALUES (@IssueId, @WatcherName);";
                    insertCommand.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    insertCommand.Parameters.AddWithValue("@WatcherName", watcher.Trim());
                    insertCommand.ExecuteNonQuery();
                }
            }
        }

        private static void InsertHistory(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            IssueHistoryAction action,
            string actor,
            DateTime occurredAtUtc,
            IList<IssueHistoryChange> changes)
        {
            var historyId = Guid.NewGuid();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"INSERT INTO IssueHistory (Id, IssueId, Action, Actor, OccurredAtUtc)
                      VALUES (@Id, @IssueId, @Action, @Actor, @OccurredAtUtc);";
                command.Parameters.AddWithValue("@Id", historyId.ToString("D"));
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                command.Parameters.AddWithValue("@Action", action.ToString());
                command.Parameters.AddWithValue("@Actor", actor);
                command.Parameters.AddWithValue("@OccurredAtUtc", FormatUtc(occurredAtUtc));
                command.ExecuteNonQuery();
            }

            foreach (var change in changes)
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueHistoryChanges
                          (HistoryId, FieldName, PreviousValue, NewValue)
                          VALUES (@HistoryId, @FieldName, @PreviousValue, @NewValue);";
                    command.Parameters.AddWithValue("@HistoryId", historyId.ToString("D"));
                    command.Parameters.AddWithValue("@FieldName", change.FieldName);
                    command.Parameters.AddWithValue(
                        "@PreviousValue",
                        change.PreviousValue == null
                            ? (object)DBNull.Value
                            : change.PreviousValue);
                    command.Parameters.AddWithValue(
                        "@NewValue",
                        change.NewValue == null
                            ? (object)DBNull.Value
                            : change.NewValue);
                    command.ExecuteNonQuery();
                }
            }
        }

        private static IList<IssueHistoryChange> CreateCreationChanges(
            Issue issue,
            IDictionary<Guid, string> customFieldNames = null)
        {
            var changes = new List<IssueHistoryChange>
            {
                new IssueHistoryChange("Title", null, issue.Title),
                new IssueHistoryChange("Description", null, issue.Description),
                new IssueHistoryChange("Status", null, issue.Status.ToString()),
                new IssueHistoryChange("Priority", null, issue.Priority.ToString()),
                new IssueHistoryChange("Assignee", null, issue.Assignee),
                new IssueHistoryChange("SourceType", null, issue.SourceType.ToString()),
                new IssueHistoryChange("SourceReference", null, issue.SourceReference),
                new IssueHistoryChange("ViewpointReference", null, issue.ViewpointReference),
                new IssueHistoryChange(
                    "DueDate",
                    null,
                    issue.DueDate.HasValue
                        ? FormatDueDate(issue.DueDate.Value)
                        : null),
                new IssueHistoryChange("Level", null, issue.Level),
                new IssueHistoryChange("Location", null, issue.Location),
                new IssueHistoryChange("RootCause", null, issue.RootCause),
                new IssueHistoryChange("IssueType", null, issue.IssueType),
                new IssueHistoryChange("IssueSubtype", null, issue.IssueSubtype),
                new IssueHistoryChange(
                    "StartDate",
                    null,
                    issue.StartDate.HasValue
                        ? FormatDueDate(issue.StartDate.Value)
                        : null),
                new IssueHistoryChange(
                    "IsPublished",
                    null,
                    issue.IsPublished ? "Published" : "Draft"),
                new IssueHistoryChange("Watchers", null, issue.WatchersDisplay)
            };

            if (issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0)
            {
                foreach (var pair in issue.CustomFieldValues)
                {
                    if (string.IsNullOrWhiteSpace(pair.Value))
                    {
                        continue;
                    }

                    string label = customFieldNames != null && customFieldNames.TryGetValue(pair.Key, out string n)
                        ? "CF:" + n
                        : "CF:" + pair.Key.ToString("D");
                    changes.Add(new IssueHistoryChange(label, null, pair.Value));
                }
            }

            return changes;
        }

        private static IList<IssueHistoryChange> CreateUpdateChanges(
            Issue previousIssue,
            Issue updatedIssue,
            IDictionary<Guid, string> customFieldNames = null)
        {
            var changes = new List<IssueHistoryChange>();
            AddChangeIfDifferent(changes, "Title", previousIssue.Title, updatedIssue.Title);
            AddChangeIfDifferent(
                changes,
                "Description",
                previousIssue.Description,
                updatedIssue.Description);
            AddChangeIfDifferent(
                changes,
                "Status",
                previousIssue.Status.ToString(),
                updatedIssue.Status.ToString());
            AddChangeIfDifferent(
                changes,
                "Priority",
                previousIssue.Priority.ToString(),
                updatedIssue.Priority.ToString());
            AddChangeIfDifferent(
                changes,
                "Assignee",
                previousIssue.Assignee,
                updatedIssue.Assignee);
            AddChangeIfDifferent(
                changes,
                "SourceType",
                previousIssue.SourceType.ToString(),
                updatedIssue.SourceType.ToString());
            AddChangeIfDifferent(
                changes,
                "SourceReference",
                previousIssue.SourceReference,
                updatedIssue.SourceReference);
            AddChangeIfDifferent(
                changes,
                "ViewpointReference",
                previousIssue.ViewpointReference,
                updatedIssue.ViewpointReference);
            AddChangeIfDifferent(
                changes,
                "DueDate",
                previousIssue.DueDate.HasValue
                    ? FormatDueDate(previousIssue.DueDate.Value)
                    : null,
                updatedIssue.DueDate.HasValue
                    ? FormatDueDate(updatedIssue.DueDate.Value)
                    : null);
            AddChangeIfDifferent(changes, "Level", previousIssue.Level, updatedIssue.Level);
            AddChangeIfDifferent(changes, "Location", previousIssue.Location, updatedIssue.Location);
            AddChangeIfDifferent(changes, "RootCause", previousIssue.RootCause, updatedIssue.RootCause);
            AddChangeIfDifferent(changes, "IssueType", previousIssue.IssueType, updatedIssue.IssueType);
            AddChangeIfDifferent(changes, "IssueSubtype", previousIssue.IssueSubtype, updatedIssue.IssueSubtype);
            AddChangeIfDifferent(
                changes,
                "StartDate",
                previousIssue.StartDate.HasValue
                    ? FormatDueDate(previousIssue.StartDate.Value)
                    : null,
                updatedIssue.StartDate.HasValue
                    ? FormatDueDate(updatedIssue.StartDate.Value)
                    : null);
            AddChangeIfDifferent(
                changes,
                "IsPublished",
                previousIssue.IsPublished ? "Published" : "Draft",
                updatedIssue.IsPublished ? "Published" : "Draft");
            AddChangeIfDifferent(changes, "Watchers", previousIssue.WatchersDisplay, updatedIssue.WatchersDisplay);

            var allFieldIds = new HashSet<Guid>();
            if (previousIssue.CustomFieldValues != null)
            {
                foreach (var k in previousIssue.CustomFieldValues.Keys) allFieldIds.Add(k);
            }

            if (updatedIssue.CustomFieldValues != null)
            {
                foreach (var k in updatedIssue.CustomFieldValues.Keys) allFieldIds.Add(k);
            }

            foreach (var fieldId in allFieldIds)
            {
                string prevVal = previousIssue.GetCustomFieldValue(fieldId);
                string nextVal = updatedIssue.GetCustomFieldValue(fieldId);
                string label = customFieldNames != null && customFieldNames.TryGetValue(fieldId, out string n)
                    ? "CF:" + n
                    : "CF:" + fieldId.ToString("D");
                AddChangeIfDifferent(changes, label, prevVal, nextVal);
            }

            return changes;
        }

        private static void AddChangeIfDifferent(
            IList<IssueHistoryChange> changes,
            string fieldName,
            string previousValue,
            string newValue)
        {
            if (!string.Equals(previousValue, newValue, StringComparison.Ordinal))
            {
                changes.Add(new IssueHistoryChange(
                    fieldName,
                    previousValue,
                    newValue));
            }
        }

        private static string GetActorName()
        {
            var actor = Environment.UserName;
            if (string.IsNullOrWhiteSpace(actor))
            {
                throw new InvalidOperationException(
                    "The current Windows user name could not be determined.");
            }

            return actor;
        }

        private SQLiteConnection OpenConnection()
        {
            var connection = new SQLiteConnection(IsReadOnly ? _readOnlyConnectionString : _connectionString);
            connection.Open();
            return connection;
        }

        private SQLiteConnection OpenWriteConnection()
        {
            EnsureWritable();
            TouchLockHeartbeat();
            var connection = new SQLiteConnection(_connectionString);
            connection.Open();
            return connection;
        }

        private static string GetDatabasePath(string modelKey)
        {
            return DatabaseStorageResolver.GetLocalAppDataDatabasePath(modelKey);
        }

        internal static string GetModelKeyHash(string modelKey)
        {
            return DatabaseStorageResolver.GetModelKeyHash(modelKey);
        }

        private static void AddIssueParameters(
            SQLiteCommand command,
            Issue issue,
            bool includeCreatedAt)
        {
            command.Parameters.AddWithValue("@Id", issue.Id.ToString("D"));
            command.Parameters.AddWithValue("@Title", issue.Title);
            command.Parameters.AddWithValue("@Description", issue.Description);
            command.Parameters.AddWithValue("@Status", issue.Status.ToString());
            command.Parameters.AddWithValue("@Priority", issue.Priority.ToString());
            command.Parameters.AddWithValue("@Assignee", issue.Assignee);
            command.Parameters.AddWithValue("@SourceType", issue.SourceType.ToString());
            command.Parameters.AddWithValue(
                "@SourceReference",
                string.IsNullOrWhiteSpace(issue.SourceReference)
                    ? (object)DBNull.Value
                    : issue.SourceReference);
            command.Parameters.AddWithValue(
                "@ViewpointReference",
                string.IsNullOrWhiteSpace(issue.ViewpointReference)
                    ? (object)DBNull.Value
                    : issue.ViewpointReference);
            command.Parameters.AddWithValue(
                "@DueDate",
                issue.DueDate.HasValue
                    ? (object)FormatDueDate(issue.DueDate.Value)
                    : DBNull.Value);
            command.Parameters.AddWithValue("@Level", issue.Level);
            command.Parameters.AddWithValue("@Location", issue.Location);
            command.Parameters.AddWithValue("@RootCause", issue.RootCause ?? string.Empty);
            command.Parameters.AddWithValue(
                "@PinX",
                issue.PinX.HasValue ? (object)issue.PinX.Value : DBNull.Value);
            command.Parameters.AddWithValue(
                "@PinY",
                issue.PinY.HasValue ? (object)issue.PinY.Value : DBNull.Value);
            command.Parameters.AddWithValue(
                "@PinZ",
                issue.PinZ.HasValue ? (object)issue.PinZ.Value : DBNull.Value);
            command.Parameters.AddWithValue("@IssueType", issue.IssueType ?? string.Empty);
            command.Parameters.AddWithValue("@IssueSubtype", issue.IssueSubtype ?? string.Empty);
            command.Parameters.AddWithValue(
                "@StartDate",
                issue.StartDate.HasValue
                    ? (object)FormatDueDate(issue.StartDate.Value)
                    : DBNull.Value);
            command.Parameters.AddWithValue("@IsPublished", issue.IsPublished ? 1 : 0);

            if (includeCreatedAt)
            {
                command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(issue.CreatedAtUtc));
            }

            command.Parameters.AddWithValue("@UpdatedAtUtc", FormatUtc(issue.UpdatedAtUtc));
        }

        internal void SaveClashTestSnapshots(IList<ClashTestSnapshot> snapshots)
        {
            if (IsReadOnly || snapshots == null)
            {
                return;
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var deleteCmd = connection.CreateCommand())
                {
                    deleteCmd.Transaction = transaction;
                    deleteCmd.CommandText = "DELETE FROM ClashTestSnapshots;";
                    deleteCmd.ExecuteNonQuery();
                }

                using (var insertCmd = connection.CreateCommand())
                {
                    insertCmd.Transaction = transaction;
                    insertCmd.CommandText =
                        @"INSERT INTO ClashTestSnapshots
                          (TestOrder, TestGuid, TestName, ClashType, ToleranceMm, Priority,
                           NewCount, ActiveCount, ReviewedCount, ApprovedCount, ResolvedCount, CapturedAtUtc)
                          VALUES
                          (@TestOrder, @TestGuid, @TestName, @ClashType, @ToleranceMm, @Priority,
                           @NewCount, @ActiveCount, @ReviewedCount, @ApprovedCount, @ResolvedCount, @CapturedAtUtc);";
                    foreach (var snap in snapshots)
                    {
                        if (snap == null)
                        {
                            continue;
                        }

                        insertCmd.Parameters.Clear();
                        insertCmd.Parameters.AddWithValue("@TestOrder", snap.TestOrder);
                        insertCmd.Parameters.AddWithValue("@TestGuid", string.IsNullOrWhiteSpace(snap.TestGuid) ? Guid.NewGuid().ToString("D") : snap.TestGuid);
                        insertCmd.Parameters.AddWithValue("@TestName", snap.TestName ?? string.Empty);
                        insertCmd.Parameters.AddWithValue("@ClashType", snap.ClashType ?? "Hard");
                        insertCmd.Parameters.AddWithValue("@ToleranceMm", snap.ToleranceMm);
                        insertCmd.Parameters.AddWithValue("@Priority", snap.Priority ?? "Medium");
                        insertCmd.Parameters.AddWithValue("@NewCount", snap.NewCount);
                        insertCmd.Parameters.AddWithValue("@ActiveCount", snap.ActiveCount);
                        insertCmd.Parameters.AddWithValue("@ReviewedCount", snap.ReviewedCount);
                        insertCmd.Parameters.AddWithValue("@ApprovedCount", snap.ApprovedCount);
                        insertCmd.Parameters.AddWithValue("@ResolvedCount", snap.ResolvedCount);
                        insertCmd.Parameters.AddWithValue("@CapturedAtUtc", FormatUtc(snap.CapturedAtUtc));
                        insertCmd.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
        }

        internal IList<ClashTestSnapshot> GetClashTestSnapshots()
        {
            using (var connection = OpenConnection())
            {
                return ReadClashSnapshotsFromConnection(connection);
            }
        }

        internal static IList<ClashTestSnapshot> ReadClashSnapshotsFromFileReadOnly(string databasePath)
        {
            if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            {
                return new List<ClashTestSnapshot>();
            }

            using (var connection = OpenExternalReadOnlyConnection(databasePath))
            {
                return ReadClashSnapshotsFromConnection(connection);
            }
        }

        internal static IList<Issue> ReadIssuesFromFileReadOnly(
            string databasePath,
            out string attachmentRootDirectory,
            out IDictionary<Guid, string> latestCommentsByIssueId,
            out IDictionary<Guid, string> primaryImageRelativePaths)
        {
            attachmentRootDirectory = string.Empty;
            latestCommentsByIssueId = new Dictionary<Guid, string>();
            primaryImageRelativePaths = new Dictionary<Guid, string>();

            if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            {
                return new List<Issue>();
            }

            var dbDir = Path.GetDirectoryName(databasePath) ?? string.Empty;
            attachmentRootDirectory = Path.Combine(dbDir, "attachments");

            var issues = new List<Issue>();
            using (var connection = OpenExternalReadOnlyConnection(databasePath))
            {
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText =
                        @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                 SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                                 IssueNumber, RootCause, PinX, PinY, PinZ,
                                 IssueType, IssueSubtype, StartDate, IsPublished
                          FROM Issues
                          ORDER BY IssueNumber ASC;";
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            issues.Add(ReadIssue(reader));
                        }
                    }
                }

                if (TableExists(connection, "IssueComments"))
                {
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText =
                            @"SELECT IssueId, Body
                              FROM IssueComments
                              ORDER BY CreatedAtUtc ASC;";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                Guid iid;
                                if (Guid.TryParse(reader.GetString(0), out iid))
                                {
                                    latestCommentsByIssueId[iid] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                                }
                            }
                        }
                    }
                }

                if (TableExists(connection, "IssueImages"))
                {
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText =
                            @"SELECT IssueId, RelativePath
                              FROM IssueImages
                              ORDER BY DisplayOrder ASC, CreatedAtUtc ASC;";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                Guid iid;
                                if (Guid.TryParse(reader.GetString(0), out iid) && !primaryImageRelativePaths.ContainsKey(iid))
                                {
                                    primaryImageRelativePaths[iid] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                                }
                            }
                        }
                    }
                }
            }

            return issues;
        }

        private static SQLiteConnection OpenExternalReadOnlyConnection(string databasePath)
        {
            var conn = new SQLiteConnection(new SQLiteConnectionStringBuilder
            {
                DataSource = databasePath,
                Version = 3,
                ReadOnly = true,
                BusyTimeout = 5000
            }.ToString());
            conn.Open();
            return conn;
        }

        private static bool TableExists(SQLiteConnection connection, string tableName)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @Name LIMIT 1;";
                cmd.Parameters.AddWithValue("@Name", tableName);
                return cmd.ExecuteScalar() != null;
            }
        }

        private static IList<ClashTestSnapshot> ReadClashSnapshotsFromConnection(SQLiteConnection connection)
        {
            var list = new List<ClashTestSnapshot>();
            if (!TableExists(connection, "ClashTestSnapshots"))
            {
                return list;
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    @"SELECT TestOrder, TestGuid, TestName, ClashType, ToleranceMm, Priority,
                             NewCount, ActiveCount, ReviewedCount, ApprovedCount, ResolvedCount, CapturedAtUtc
                      FROM ClashTestSnapshots
                      ORDER BY TestOrder ASC;";
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new ClashTestSnapshot(
                            reader.GetInt32(0),
                            reader.GetString(1),
                            reader.GetString(2),
                            reader.GetString(3),
                            Convert.ToDouble(reader.GetValue(4), CultureInfo.InvariantCulture),
                            reader.GetString(5),
                            reader.GetInt32(6),
                            reader.GetInt32(7),
                            reader.GetInt32(8),
                            reader.GetInt32(9),
                            reader.GetInt32(10),
                            ParseUtc(reader.GetString(11))));
                    }
                }
            }

            return list;
        }

        private static TEnum ParseEnum<TEnum>(string value)
            where TEnum : struct
        {
            if (typeof(TEnum) == typeof(IssueStatus))
            {
                IssueStatus parsedStatus;
                if (IssueStatusDisplay.TryParseFlexible(value, out parsedStatus))
                {
                    return (TEnum)(object)parsedStatus;
                }

                throw new InvalidDataException("The database contains an unsupported issue value.");
            }

            TEnum result;
            if (!Enum.TryParse(value, false, out result)
                || !Enum.IsDefined(typeof(TEnum), result))
            {
                throw new InvalidDataException("The database contains an unsupported issue value.");
            }

            return result;
        }

        private static string FormatUtc(DateTime value)
        {
            return value.ToString("o", CultureInfo.InvariantCulture);
        }

        private static string FormatDueDate(DateTime value)
        {
            return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static DateTime ParseDueDate(string value)
        {
            return DateTime.ParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None);
        }

        private static DateTime ParseUtc(string value)
        {
            var result = DateTime.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);

            if (result.Kind != DateTimeKind.Utc)
            {
                throw new InvalidDataException("The database contains a non-UTC timestamp.");
            }

            return result;
        }
    }
}
