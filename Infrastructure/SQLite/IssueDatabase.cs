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
    public sealed class IssueDatabase : IDisposable
    {
        internal const int CurrentSchemaVersion = 24;
        internal bool CloudOutboxEnabled { get; set; }
        internal string CloudOutboxProjectId { get; set; } = string.Empty;
        internal string CloudOutboxBuildingId { get; set; } = string.Empty;
        private readonly string _connectionString;
        private readonly string _readOnlyConnectionString;
        private readonly object _gate = new object();
        private SharedWriterLock _writer;
        private System.Threading.Timer _timer;
        private bool _disposed;
        private bool _initialized;
        private int _writeDepth;
        private readonly System.Threading.AsyncLocal<int> _suppressMutationDepth = new System.Threading.AsyncLocal<int>();
        private bool _localWriteOccurredInScope;
        private FileStream _localOperationLock;
        internal event EventHandler LocalDataMutated;
        internal string RecoverySession { get; } = Guid.NewGuid().ToString("N");

        internal DatabaseOwner Owner { get; private set; }
        internal string ModelKeyHash { get; }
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
            : this(modelKey, overrideMode, overrideSharedRoot, null)
        {
            // Retained for binary compatibility. Shared mode always requires a writer lock.
        }

        internal IssueDatabase(string modelKey, DatabaseStorageMode? overrideMode, string overrideSharedRoot,
            DatabaseLocationInfo resolvedLocation)
        {
            AppSettings loadedSettings = null;
            if (!overrideMode.HasValue)
            {
                loadedSettings = AppSettingsService.Load();
            }

            var requestedMode = overrideMode ?? loadedSettings?.StorageMode ?? DatabaseStorageMode.LocalAppData;
            var customRoot = overrideSharedRoot ?? loadedSettings?.SharedStorageRootPath ?? string.Empty;
            var location = resolvedLocation ?? DatabaseStorageResolver.Resolve(modelKey, requestedMode, customRoot);

            ModelKeyHash = GetModelKeyHash(modelKey);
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

            if (IsFallbackToLocal)
                throw new IOException("Shared storage is unavailable. Choose a reachable folder or explicitly select local storage.");
            try
            {
                RefreshLockStatus();
                if (IsReadOnly) { Initialize(); LoadOwner(); }
                else using (BeginWrite())
                {
                    StorageRecovery.Recover(DatabasePath, EnsureStorageOwnership, ModelKeyHash);
                    var storage = Path.GetDirectoryName(DatabasePath);
                    if (!File.Exists(DatabasePath) && new[] { "attachments", ".bim-document", ".bim-recovery" }
                        .Select(name => Path.Combine(storage, name)).Any(path => Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()))
                        throw new InvalidDataException("Database missing from existing storage. Preserve its files for recovery.");
                    if (File.Exists(DatabasePath))
                    {
                        using var existing = OpenConnection();
                        using var query = existing.CreateCommand();
                        query.CommandText = "SELECT 1 FROM sqlite_master WHERE name='DatabaseOwner'";
                        if (query.ExecuteScalar() != null) LoadOwner();
                        else
                        {
                            var directory = Path.GetDirectoryName(DatabasePath);
                            foreach (var name in new[] { ".bim-recovery", ".bim-document" })
                            {
                                var journal = Path.Combine(directory, name);
                                if (Directory.Exists(journal) && Directory.EnumerateFileSystemEntries(journal).Any())
                                    throw new InvalidDataException("Legacy identity requires adoption after pending recovery is reconciled.");
                            }
                            if (EffectiveStorageMode == DatabaseStorageMode.SharedSiblingFolder &&
                                File.Exists(Path.ChangeExtension(modelKey, ".nwf")) && File.Exists(Path.ChangeExtension(modelKey, ".nwd")))
                                throw new InvalidDataException("Legacy identity requires adoption: sibling NWF and NWD both exist.");
                        }
                    }
                    Initialize();
                    LoadOwner();
                    ResolveTransfer();
                    _initialized = true;
                    Infrastructure.Viewpoints.DocumentRecovery.VerifyScope(this);
                    MediaJournal.Recover(this);
                    ManagedMediaFiles.Recover(this);
                }
                _initialized = true;
            }
            catch { Dispose(); throw; }
        }

        public void RefreshLockStatus() => TryAcquireWriteLock();

        public bool TryAcquireWriteLock(bool forceTakeOver = false)
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(IssueDatabase));
                if (_writer != null) return CheckHeartbeat();
                try
                {
                    if (EffectiveStorageMode != DatabaseStorageMode.LocalAppData && IsCloudSyncWarning)
                        throw new IOException("Cloud-synced replicas cannot coordinate writer locks. Use a shared network folder for editing.");
                    if (!DatabaseStorageResolver.ProbeWriteAccess(DatabasePath, out var reason))
                        throw new IOException(reason);
                    if (EffectiveStorageMode != DatabaseStorageMode.LocalAppData)
                    {
                        _writer = SharedWriterLock.Acquire(DatabasePath);
                        HoldsWriteLock = true;
                        _timer = new System.Threading.Timer(Heartbeat, null, 30000, 30000);
                    }
                    IsReadOnly = false;
                    ReadOnlyReason = "";
                    if (_initialized)
                        using (BeginWrite()) { VerifyRecoverySchema(); ManagedMediaFiles.Recover(this); }
                    LockOwnerDisplay = Environment.UserName;
                    return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException
                    || e is InvalidDataException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
                {
                    IsReadOnly = true;
                    if (_writer != null) ReleaseWriteLock();
                    ReadOnlyReason = e.Message;
                    LockOwnerDisplay = SharedWriterLock.Describe(DatabasePath);
                    return false;
                }
            }
        }

        private void Heartbeat(object state)
        {
            lock (_gate) { if (_writer != null) CheckHeartbeat(); }
        }

        private bool CheckHeartbeat(bool checkDatabase = true)
        {
            try
            {
                if (checkDatabase && _initialized && !File.Exists(DatabasePath)) throw new IOException("Database is unavailable.");
                _writer.Beat();
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                IsReadOnly = true;
                HoldsWriteLock = false;
                ReadOnlyReason = "Lost access to shared storage: " + e.Message;
                LockOwnerDisplay = "";
                _timer?.Dispose();
                _timer = null;
                try { _writer.Abandon(); }
                catch (IOException closeError) { ReadOnlyReason += " " + closeError.Message; }
                finally { _writer = null; }
                return false;
            }
        }

        public void ReleaseWriteLock()
        {
            lock (_gate)
            {
                IsReadOnly = true;
                HoldsWriteLock = false;
                LockOwnerDisplay = "";
                ReadOnlyReason = "Writer session closed.";
                _timer?.Dispose();
                _timer = null;
                try { _writer?.Dispose(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                { ReadOnlyReason = e.Message; }
                finally { _writer = null; }
            }
        }

        public void Dispose()
        {
            lock (_gate) { _disposed = true; ReleaseWriteLock(); }
            try { SQLiteConnection.ClearAllPools(); } catch { }
        }

        private void LoadOwner()
        {
            using var connection = OpenConnection();
            var current = DatabaseOwner.Read(connection);
            if (current.ModelPathHash != ModelKeyHash) throw new InvalidDataException("Wrong model for this database.");
            if (current.StorageHash != GetModelKeyHash(DatabasePath)) throw new InvalidDataException("Wrong storage location for this database.");
            if (Owner != null) current.Verify(Owner);
            Owner = current;
        }

        internal void EnsureWritable()
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(IssueDatabase));
                if (IsReadOnly || (_writer != null && !CheckHeartbeat()))
                    throw new InvalidOperationException("Database is read-only: " + ReadOnlyReason);
                if (_initialized) LoadOwner();
            }
        }

        internal void EnsureStorageOwnership()
        {
            if (_disposed || IsReadOnly || (_writer != null && !CheckHeartbeat(false)))
                throw new InvalidOperationException("Writer ownership lost: " + ReadOnlyReason);
        }

        internal IDisposable BeginWrite()
        {
            System.Threading.Monitor.Enter(_gate);
            try
            {
                EnsureStorageOwnership();
                if (_writeDepth == 0)
                {
                    if (EffectiveStorageMode == DatabaseStorageMode.LocalAppData)
                        _localOperationLock = OpenOperationLockWithRetry(DatabasePath + ".operation");
                    if (_initialized)
                    {
                        StorageRecovery.Recover(DatabasePath, EnsureStorageOwnership, ModelKeyHash);
                        EnsureWritable();
                        if (!File.Exists(DatabasePath)) throw new IOException("Database is unavailable.");
                        ResolveTransfer();
                        Infrastructure.Viewpoints.DocumentRecovery.VerifyScope(this);
                        MediaJournal.Recover(this);
                    }
                }
                else EnsureWritable();
                _writeDepth++;
                return new Operation(this);
            }
            catch
            {
                if (_writeDepth == 0) { _localOperationLock?.Dispose(); _localOperationLock = null; }
                System.Threading.Monitor.Exit(_gate);
                throw;
            }
        }

        internal static FileStream OpenOperationLockWithRetry(string lockPath, int maxAttempts = 10, int initialDelayMs = 15)
        {
            if (string.IsNullOrWhiteSpace(lockPath))
            {
                throw new ArgumentException("Lock path is required.", nameof(lockPath));
            }

            if (maxAttempts < 1)
            {
                maxAttempts = 1;
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                }
                catch (Exception ex) when (attempt < maxAttempts && (ex is IOException || ex is UnauthorizedAccessException))
                {
                    var parentDir = Path.GetDirectoryName(lockPath);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        throw;
                    }

                    System.Threading.Thread.Sleep(Math.Min(150, initialDelayMs * attempt));
                }
            }
        }

        internal IDisposable SuppressLocalMutationNotifications()
        {
            _suppressMutationDepth.Value = _suppressMutationDepth.Value + 1;
            return new MutationSuppressionScope(this);
        }

        private sealed class MutationSuppressionScope : IDisposable
        {
            private IssueDatabase _db;
            internal MutationSuppressionScope(IssueDatabase database) { _db = database; }
            public void Dispose()
            {
                var db = System.Threading.Interlocked.Exchange(ref _db, null);
                if (db != null)
                {
                    db._suppressMutationDepth.Value = Math.Max(0, db._suppressMutationDepth.Value - 1);
                }
            }
        }

        private sealed class Operation : IDisposable
        {
            private IssueDatabase db;
            internal Operation(IssueDatabase database) { db = database; }
            public void Dispose()
            {
                if (db == null) return;
                var database = db;
                var raiseMutated = false;
                try
                {
                    if (--database._writeDepth == 0)
                    {
                        database._localOperationLock?.Dispose();
                        database._localOperationLock = null;
                        raiseMutated = database._localWriteOccurredInScope && !database._disposed;
                        database._localWriteOccurredInScope = false;
                    }
                }
                finally
                {
                    System.Threading.Monitor.Exit(database._gate);
                    db = null;
                }

                if (raiseMutated)
                {
                    try { database.LocalDataMutated?.Invoke(database, EventArgs.Empty); }
                    catch { }
                }
            }
        }

        internal void VerifyRecoverySchema()
        {
            using var connection = OpenConnection();
            using var query = connection.CreateCommand();
            query.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1";
            if (Convert.ToInt32(query.ExecuteScalar(), CultureInfo.InvariantCulture) != CurrentSchemaVersion)
                throw new InvalidDataException("Unexpected schema version. Recovery requires schema v" + CurrentSchemaVersion);
        }

        internal bool HasMediaReference(bool image, Guid issue, Guid media, string relative)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = image
                ? "SELECT IssueId, RelativePath FROM IssueImages WHERE Id=@id"
                : "SELECT IssueId, RelativePath FROM IssueAttachments WHERE Id=@id";
            command.Parameters.AddWithValue("@issue", issue.ToString("D"));
            command.Parameters.AddWithValue("@id", media.ToString("D"));
            using var row = command.ExecuteReader();
            if (!row.Read()) return false;
            if (Guid.Parse(row.GetString(0)) != issue || row.GetString(1) != relative)
                throw new InvalidDataException("Media identity conflict for " + media);
            return true;
        }

        internal bool HistoryExists(Guid issue, Guid operation)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM IssueHistory WHERE IssueId=@issue AND Id=@id";
            command.Parameters.AddWithValue("@issue", issue.ToString("D"));
            command.Parameters.AddWithValue("@id", operation.ToString("D"));
            return command.ExecuteScalar() != null;
        }

        public void CopyDatabaseTo(string destinationDatabasePath) => CopyStorage(destinationDatabasePath, ModelKeyHash, false);

        internal void CloneForModel(string destinationDatabasePath, string targetModelKey)
        {
            if (!DatabaseStorageResolver.IsAbsoluteModelPath(targetModelKey)) throw new InvalidDataException("Select a saved model.");
            var key = GetModelKeyHash(targetModelKey);
            if (key == ModelKeyHash) throw new InvalidDataException("Clone requires a different model.");
            CopyStorage(destinationDatabasePath, key, true);
        }

        internal void RebindForModel(string destinationDatabasePath, string targetModelKey)
        {
            if (!DatabaseStorageResolver.IsAbsoluteModelPath(targetModelKey)) throw new InvalidDataException("Select a saved model.");
            CopyStorage(destinationDatabasePath, GetModelKeyHash(targetModelKey), false);
        }

        private void ResolveTransfer()
        {
            string destination, model;
            using (var c = OpenConnection())
            using (var q = c.CreateCommand())
            {
                q.CommandText = "SELECT Destination,TargetModel,Published FROM StorageTransfer WHERE Id=1";
                using var row = q.ExecuteReader();
                if (!row.Read()) return;
                destination = row.GetString(0);
                model = row.GetString(1);
                if (row.GetInt32(2) == 1) throw new InvalidOperationException("Storage was moved. Open the destination database: " + destination);
            }
            DatabaseStorageResolver.CheckDistinctStorage(DatabasePath, destination);
            if (!Directory.Exists(Path.GetDirectoryName(destination))) throw new IOException("Move destination unavailable. Reconnect its storage.");
            using var writer = SharedWriterLock.Acquire(destination);
            using var guard = File.Open(destination + ".operation", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            StorageRecovery.Recover(destination, writer.Beat, model);
            try
            {
                File.GetAttributes(destination);
                throw new InvalidOperationException("Storage was moved. Open the destination database: " + destination);
            }
            catch (FileNotFoundException) { }
            EnsureStorageOwnership();
            using var source = new SQLiteConnection(_connectionString);
            source.Open();
            using var clear = source.CreateCommand();
            clear.CommandText = "DELETE FROM StorageTransfer WHERE Id=1";
            clear.ExecuteNonQuery();
        }

        private void CopyStorage(string destinationDatabasePath, string targetHash, bool clone)
        {
            if (string.IsNullOrWhiteSpace(destinationDatabasePath))
            {
                throw new ArgumentException("Destination path is required.", nameof(destinationDatabasePath));
            }

            using var operation = BeginWrite();
            Infrastructure.Viewpoints.DocumentRecovery.RequireTerminal(this);
            destinationDatabasePath = DatabaseStorageResolver.CanonicalPath(destinationDatabasePath);
            var dir = Path.GetDirectoryName(destinationDatabasePath);
            DatabaseStorageResolver.CheckDistinctStorage(DatabasePath, destinationDatabasePath);
            var sourceMedia = Path.GetFullPath(ImageStorageDirectory).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(dir, sourceMedia, StringComparison.OrdinalIgnoreCase) ||
                dir.StartsWith(sourceMedia + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Destination must be outside source attachments.");
            if (DatabaseStorageResolver.IsCloudSyncFolder(dir, out _))
                throw new IOException("Select a destination outside cloud-synced storage.");
            Directory.CreateDirectory(dir);
            using var destinationLock = SharedWriterLock.Acquire(destinationDatabasePath);
            using var destinationOperation = File.Open(destinationDatabasePath + ".operation",
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            StorageRecovery.Recover(destinationDatabasePath, destinationLock.Beat, targetHash);
            var attachments = Path.Combine(dir, "attachments");
            if (clone && File.Exists(destinationDatabasePath))
            {
                using var existing = new SQLiteConnection(new SQLiteConnectionStringBuilder
                    { DataSource = destinationDatabasePath, ReadOnly = true, FailIfMissing = true }.ToString());
                existing.Open();
                var owner = DatabaseOwner.Read(existing);
                if (owner.ModelPathHash == targetHash && owner.StorageHash == GetModelKeyHash(destinationDatabasePath))
                {
                    using var history = existing.CreateCommand();
                    history.CommandText = "SELECT 1 FROM IdentityHistory WHERE Kind='Clone' AND PreviousDatabaseId=@db AND PreviousModelId=@model AND PreviousStorage=@storage ORDER BY CreatedUtc DESC LIMIT 1";
                    history.Parameters.AddWithValue("@db", Owner.DatabaseId.ToString("D"));
                    history.Parameters.AddWithValue("@model", Owner.ModelId.ToString("D"));
                    history.Parameters.AddWithValue("@storage", Owner.StorageHash);
                    if (history.ExecuteScalar() != null) return;
                }
            }
            if (File.Exists(destinationDatabasePath) || Directory.Exists(attachments))
                throw new IOException("Destination database or attachments already exist.");
            var stage = Path.Combine(dir, ".copy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            var stagedDatabase = Path.Combine(stage, "issues.db");
            var stagedFiles = Path.Combine(stage, "attachments");
            try
            {
                var targetOwner = new DatabaseOwner(clone ? Guid.NewGuid() : Owner.ModelId,
                    clone ? Guid.NewGuid() : Owner.DatabaseId, targetHash, GetModelKeyHash(destinationDatabasePath));
                StorageRecovery.Prepare(stage, destinationDatabasePath, RecoverySession, targetOwner);
                using (var source = OpenConnection())
                using (var dest = new SQLiteConnection(new SQLiteConnectionStringBuilder
                    { DataSource = stagedDatabase, Version = 3 }.ToString()))
                {
                    dest.Open();
                    source.BackupDatabase(dest, "main", "main", -1, null, 0);
                    using var tx = dest.BeginTransaction();
                    DatabaseOwner.Read(dest, tx).Verify(Owner);
                    using var update = dest.CreateCommand();
                    update.Transaction = tx;
                    update.CommandText = "DELETE FROM DatabaseOwner";
                    update.ExecuteNonQuery();
                    targetOwner.Write(dest, tx);
                    update.CommandText = "INSERT INTO IdentityHistory VALUES(@id,@kind,@db,@model,@storage,@utc)";
                    update.Parameters.AddWithValue("@id", Guid.NewGuid().ToString("D"));
                    update.Parameters.AddWithValue("@kind", clone ? "Clone" : targetHash == ModelKeyHash ? "Move" : "Rebind");
                    update.Parameters.AddWithValue("@db", Owner.DatabaseId.ToString("D"));
                    update.Parameters.AddWithValue("@model", Owner.ModelId.ToString("D"));
                    update.Parameters.AddWithValue("@storage", Owner.StorageHash);
                    update.Parameters.AddWithValue("@utc", FormatUtc(DateTime.UtcNow));
                    update.ExecuteNonQuery();
                    if (clone)
                    {
                        update.CommandText = @"DELETE FROM OwnedViewpoints; DELETE FROM ClashTestSnapshots; DELETE FROM SyncPackages;
                            UPDATE Issues SET ViewpointReference=NULL;
                            UPDATE Issues SET SourceType='Manual', SourceReference=NULL WHERE SourceType IN ('Clash','Viewpoint');";
                        update.ExecuteNonQuery();
                        ResetCloudSyncRecoveryState(dest, tx, clearBindingOrigin: true);
                    }
                    EnsureWritable();
                    destinationLock.Beat();
                    tx.Commit();
                }
                Directory.CreateDirectory(stagedFiles);
                DatabaseStorageResolver.CopyDirectoryContents(ImageStorageDirectory, stagedFiles);
                Infrastructure.Backup.IssueBackupService.ValidateDatabase(stagedDatabase, CurrentSchemaVersion);
                Infrastructure.Backup.IssueBackupService.ValidateAttachmentReferences(stagedDatabase, stagedFiles);
                EnsureWritable();
                destinationLock.Beat();
                StorageRecovery.Mark(stage, "swap.intent", "copy");
                if (!clone)
                {
                    using var c = OpenWriteConnection();
                    using var transfer = c.CreateCommand();
                    transfer.CommandText = "INSERT INTO StorageTransfer(Id,Destination,TargetModel) VALUES(1,@destination,@model)";
                    transfer.Parameters.AddWithValue("@destination", destinationDatabasePath);
                    transfer.Parameters.AddWithValue("@model", targetHash);
                    transfer.ExecuteNonQuery();
                }
                EnsureWritable();
                destinationLock.Beat();
                Directory.Move(stagedFiles, attachments);
                StorageRecovery.TestCheckpoint?.Invoke("copy.files");
                EnsureWritable();
                destinationLock.Beat();
                File.Move(stagedDatabase, destinationDatabasePath);
                if (!clone)
                {
                    using var c = OpenWriteConnection();
                    using var complete = c.CreateCommand();
                    complete.CommandText = "UPDATE StorageTransfer SET Published=1 WHERE Id=1";
                    complete.ExecuteNonQuery();
                }
                destinationLock.Beat();
                StorageRecovery.Finish(stage);
            }
            catch
            {
                // The destination writer reconciles the two renames from durable evidence.
                destinationLock.Beat();
                StorageRecovery.Recover(destinationDatabasePath, destinationLock.Beat, targetHash);
                throw;
            }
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
                var actor = GetActorName();
                issue.StampActorsForCreate(actor);
                var issueNumber = InsertIssue(connection, transaction, issue);
                var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Created,
                    issue.CreatedBy,
                    issue.CreatedAtUtc,
                    CreateCreationChanges(issue, fieldNames));
                EnqueueCloudMutationInTransaction(connection, transaction, issue.Id, "Upsert");
                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
            }
        }

        public bool AddFromSource(Issue issue, IList<IssueHistoryChange> importSteps = null) =>
            AddFromSource(issue, importSteps, false);

        internal bool AddFromSource(
            Issue issue,
            IList<IssueHistoryChange> importSteps,
            bool allowDeletedSourceReuse)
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
                if (ContainsSourceReference(connection, transaction, issue.SourceType, issue.SourceReference))
                {
                    transaction.Commit();
                    return false;
                }

                if (allowDeletedSourceReuse)
                {
                    ReleaseDeletedSourceTombstone(
                        connection,
                        transaction,
                        issue.SourceType,
                        issue.SourceReference);
                }

                var actor = GetActorName();
                issue.StampActorsForCreate(actor);
                var issueNumber = InsertIssue(connection, transaction, issue);
                var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                var creation = CreateCreationChanges(issue, fieldNames).ToList();
                if (importSteps != null) creation.AddRange(importSteps);
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Created,
                    issue.CreatedBy,
                    issue.CreatedAtUtc,
                    creation);
                EnqueueCloudMutationInTransaction(connection, transaction, issue.Id, "Upsert");

                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
                return true;
            }
        }

        internal HashSet<Guid> GetPendingClashImports()
        {
            using var connection = OpenConnection();
            return GetPendingClashImports(connection, null);
        }

        private static HashSet<Guid> GetPendingClashImports(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            var pending = new HashSet<Guid>();
            using var query = connection.CreateCommand();
            query.Transaction = transaction;
            query.CommandText = @"SELECT h.IssueId FROM IssueHistory h JOIN IssueHistoryChanges c ON c.HistoryId=h.Id
                WHERE c.FieldName='Clash import' GROUP BY h.IssueId
                HAVING MAX(CASE WHEN c.NewValue IN ('Pending capture','Pending push') THEN 1 ELSE 0 END)=1
                AND MAX(CASE WHEN c.NewValue='Completed' THEN 1 ELSE 0 END)=0";
            using var rows = query.ExecuteReader();
            while (rows.Read()) pending.Add(Guid.Parse(rows.GetString(0)));
            return pending;
        }

        internal bool VerifySyncPackage(Guid package, string digest, bool register) =>
            VerifyDigest("SyncPackages", package, digest, register, "Package ID already belongs to different content.");

        internal bool TryGetSyncPackageDigest(Guid package, out string digest)
        {
            digest = null;
            if (package == Guid.Empty)
            {
                return false;
            }

            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Digest FROM SyncPackages WHERE Id = @id LIMIT 1;";
            command.Parameters.AddWithValue("@id", package.ToString("D"));
            digest = command.ExecuteScalar() as string;
            return digest != null;
        }

        internal bool HasCompletedSyncImport(Guid package)
        {
            if (package == Guid.Empty)
            {
                return false;
            }

            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM SyncHistoryLog WHERE Direction = 'Import' AND PackageId = @PackageId LIMIT 1;";
            command.Parameters.AddWithValue("@PackageId", package.ToString("D"));
            return command.ExecuteScalar() != null;
        }

        internal bool HasRecordedSyncPackage(Guid package)
        {
            if (package == Guid.Empty)
            {
                return false;
            }

            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM SyncHistoryLog WHERE PackageId = @PackageId AND Direction IN ('Export', 'Import') LIMIT 1;";
            command.Parameters.AddWithValue("@PackageId", package.ToString("D"));
            return command.ExecuteScalar() != null;
        }

        internal void VerifyBcfTopic(Guid topic, string digest, bool register) =>
            VerifyDigest("BcfTopics", topic, digest, register, "BCF topic identity conflict for " + topic);

        private bool VerifyDigest(string table, Guid id, string digest, bool register, string conflict)
        {
            using var connection = register ? OpenWriteConnection() : OpenConnection();
            using var command = connection.CreateCommand();
            command.Parameters.AddWithValue("@id", id.ToString("D"));
            if (register)
            {
                command.Parameters.AddWithValue("@digest", digest);
                command.CommandText = $"INSERT OR IGNORE INTO {table}(Id,Digest) VALUES(@id,@digest)";
                command.ExecuteNonQuery();
            }
            command.CommandText = $"SELECT Digest FROM {table} WHERE Id=@id";
            var stored = command.ExecuteScalar() as string;
            if (stored != null && stored != digest) throw new InvalidDataException(conflict);
            return stored != null;
        }

        internal void CompleteBcfImport(Guid issue)
        {
            RecordImportStep(issue, "BCF import", "Completed", ImportIdentity.For("BCF completed", issue.ToString("D")));
        }

        internal void RecordImportStep(Guid issue, string field, string value, Guid receipt)
        {
            using var operation = BeginWrite();
            if (HistoryExists(issue, receipt)) return;
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            InsertHistory(connection, transaction, issue, IssueHistoryAction.Updated, GetActorName(), DateTime.UtcNow,
                new[] { new IssueHistoryChange(field, "", value) }, receipt);
            transaction.Commit();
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
                    using var known = connection.CreateCommand();
                    known.Transaction = transaction;
                    known.CommandText = "SELECT 1 FROM Issues WHERE Id=@id";
                    known.Parameters.AddWithValue("@id", issue.Id.ToString("D"));
                    if (known.ExecuteScalar() != null)
                    {
                        var previous = GetIssue(connection, transaction, issue.Id);
                        var diffs = CreateUpdateChanges(previous, issue);
                        if (string.IsNullOrEmpty(issue.ViewpointReference))
                        {
                            diffs = diffs
                                .Where(d => !string.Equals(d.FieldName, "ViewpointReference", StringComparison.Ordinal))
                                .ToList();
                        }

                        if (diffs.Count > 0)
                            throw new InvalidDataException("Issue identity conflict for " + issue.Id);
                        skippedDuplicates++;
                        continue;
                    }
                    known.CommandText = "SELECT 1 FROM DeletedIssueTombstones WHERE IssueId=@id";
                    if (known.ExecuteScalar() != null) { skippedDuplicates++; continue; }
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
                            || FindDeletedSourceTombstone(connection, transaction, issue.SourceType, issue.SourceReference) != null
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

                    issue.StampActorsForCreate(GetActorName());
                    var issueNumber = InsertIssue(connection, transaction, issue);
                    var fieldNames = issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0
                        ? LoadCustomFieldNamesById(connection, transaction)
                        : null;
                    InsertHistory(
                        connection,
                        transaction,
                        issue.Id,
                        IssueHistoryAction.Created,
                        issue.CreatedBy,
                        issue.CreatedAtUtc,
                        CreateCreationChanges(issue, fieldNames));
                    EnqueueCloudMutationInTransaction(connection, transaction, issue.Id, "Upsert");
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

            using var connection = OpenConnection();
            return ContainsSourceReference(connection, null, sourceType, sourceReference);
        }

        public void Update(Issue issue) => Update(issue, null, null);

        internal void RelinkClash(Issue expected, Guid test, Guid item, bool group, Guid? confirmedDeletedIssue = null)
        {
            var target = SourceIdentity.Clash(test, item, group);
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var current = GetIssue(connection, transaction, expected.Id);
            if (current.SourceType != IssueSourceType.Clash || current.SourceReference != expected.SourceReference)
                throw new InvalidOperationException("The clash link changed. Refresh the issue and select the target again.");
            if (current.SourceReference == target) return;
            if (GetPendingClashImports(connection, transaction).Contains(current.Id))
                throw new InvalidOperationException("Complete the pending clash import before changing its link.");

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("@id", current.Id.ToString("D"));
            command.Parameters.AddWithValue("@SourceType", IssueSourceType.Clash.ToString());
            command.Parameters.AddWithValue("@SourceReference", target);
            command.CommandText = "SELECT IssueNumber FROM Issues WHERE Id <> @id AND " + SourceMatchPredicate() + " LIMIT 1";
            var other = command.ExecuteScalar();
            if (other != null)
                throw new InvalidOperationException("Clash already linked to " + Issue.FormatDisplayId(Convert.ToInt64(other)) + ".");

            var deleted = FindDeletedSourceTombstone(connection, transaction, IssueSourceType.Clash, target);
            if (deleted != null)
            {
                if (deleted.IssueId != confirmedDeletedIssue)
                    throw new InvalidOperationException("Confirm reuse of the clash from deleted issue " + deleted.DisplayId + ".");
                ReleaseDeletedSourceTombstone(connection, transaction, IssueSourceType.Clash, target);
            }

            var now = DateTime.UtcNow;
            var actor = GetActorName();
            command.CommandText = "UPDATE Issues SET SourceReference=@SourceReference, UpdatedAtUtc=@now, UpdatedBy=@UpdatedBy WHERE Id=@id";
            command.Parameters.AddWithValue("@now", FormatUtc(now));
            command.Parameters.AddWithValue("@UpdatedBy", actor);
            command.ExecuteNonQuery();
            InsertHistory(connection, transaction, current.Id, IssueHistoryAction.Updated, actor, now,
                new[] { new IssueHistoryChange("SourceReference", current.SourceReference, target) });
            EnqueueCloudMutationInTransaction(connection, transaction, current.Id, "Patch", new[] { "SourceReference" });
            transaction.Commit();
        }

        internal void Update(Issue issue, Guid? receipt, string actorOverride = null)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var fieldNames = LoadCustomFieldNamesById(connection, transaction);
                var effectiveActor = string.IsNullOrWhiteSpace(actorOverride) ? GetActorName() : actorOverride.Trim();
                UpdateIssueInTransaction(connection, transaction, issue, fieldNames, effectiveActor, receipt);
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

        internal void RecordLocalSyncResolution(Guid issueId, Guid receipt, string opposingDatabase, DateTime opposingUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var now = DateTime.UtcNow;
            UpdateIssueImageTimestamp(connection, transaction, issueId, now);
            InsertHistory(connection, transaction, issueId, IssueHistoryAction.Updated,
                GetActorName(), now, new[] { new IssueHistoryChange("SyncConflictResolution", opposingDatabase, FormatUtc(opposingUtc)) }, receipt);
            transaction.Commit();
        }

        private void UpdateIssueInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue,
            IDictionary<Guid, string> fieldNames,
            string actor, Guid? receipt = null)
        {
            var previousIssue = GetIssue(connection, transaction, issue.Id);
            issue.StampActorsForUpdate(previousIssue, actor);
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
                          IsPublished = @IsPublished,
                          CoordinateMode = @CoordinateMode,
                          PinMetersX = @PinMetersX,
                          PinMetersY = @PinMetersY,
                          PinMetersZ = @PinMetersZ,
                          CameraJson = @CameraJson,
                          ElementRefsJson = @ElementRefsJson,
                          CreatedBy = @CreatedBy,
                          UpdatedBy = @UpdatedBy,
                          ClosedBy = @ClosedBy,
                          ClosedAtUtc = @ClosedAtUtc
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

            if (changes.Count > 0 || receipt.HasValue)
            {
                InsertHistory(
                    connection,
                    transaction,
                    issue.Id,
                    IssueHistoryAction.Updated,
                    actor,
                    issue.UpdatedAtUtc,
                    changes, receipt);
            }

            var outboxFields = changes.Select(c => c.FieldName).ToList();
            if (previousIssue.CoordinateMode != issue.CoordinateMode)
            {
                outboxFields.Add("CoordinateMode");
            }
            if (previousIssue.PinMetersX != issue.PinMetersX || previousIssue.PinMetersY != issue.PinMetersY || previousIssue.PinMetersZ != issue.PinMetersZ)
            {
                outboxFields.Add("PinMeters");
            }
            if (!SpatialMetadataSerializer.CameraEquals(previousIssue.CameraPose, issue.CameraPose))
            {
                outboxFields.Add("CameraPose");
            }
            if (!SpatialMetadataSerializer.ElementRefsEqual(previousIssue.ElementRefs, issue.ElementRefs))
            {
                outboxFields.Add("ElementRefs");
            }

            if (outboxFields.Count > 0)
            {
                EnqueueCloudMutationInTransaction(
                    connection,
                    transaction,
                    issue.Id,
                    "Patch",
                    outboxFields);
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

        internal void ApplySyncTombstone(DeletedIssueTombstone tombstone)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            if (GetIssue(connection, transaction, tombstone.IssueId, required: false) != null)
            {
                DeleteIssueInTransaction(connection, transaction, tombstone.IssueId, new List<IssueImage>(), tombstone);
                SyncIssueNumberSequenceAfterDelete(connection, transaction);
            }
            else
            {
                RecordSyncTombstone(connection, transaction, tombstone, null);
            }
            transaction.Commit();
        }

        private static void RecordSyncTombstone(SQLiteConnection connection, SQLiteTransaction transaction,
            DeletedIssueTombstone tombstone, Issue victim)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"INSERT OR IGNORE INTO DeletedIssueTombstones
                (IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, SourceType, SourceReference, OriginDatabase, OriginModel)
                VALUES (@Id, @Title, @Display, @Actor, @Utc, @SourceType, @SourceReference, @Database, @Model);";
            command.Parameters.AddWithValue("@Id", tombstone.IssueId.ToString("D"));
            command.Parameters.AddWithValue("@Title", tombstone.Title ?? string.Empty);
            command.Parameters.AddWithValue("@Display", tombstone.DisplayId ?? string.Empty);
            command.Parameters.AddWithValue("@Actor", tombstone.DeletedBy ?? string.Empty);
            command.Parameters.AddWithValue("@Utc", FormatUtc(tombstone.DeletedAtUtc));
            var useLocalSource = victim != null && !string.IsNullOrWhiteSpace(victim.SourceReference);
            var sourceType = useLocalSource ? victim.SourceType : tombstone.SourceType;
            var sourceReference = useLocalSource ? victim.SourceReference : tombstone.SourceReference;
            command.Parameters.AddWithValue("@SourceType", (object)sourceType?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("@SourceReference",
                sourceType.HasValue && !string.IsNullOrWhiteSpace(sourceReference)
                    ? (object)SourceIdentity.Normalize(sourceType.Value, sourceReference)
                    : DBNull.Value);
            command.Parameters.AddWithValue("@Database", (object)tombstone.OriginDatabase ?? DBNull.Value);
            command.Parameters.AddWithValue("@Model", (object)tombstone.OriginModel ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        private void DeleteIssueInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            List<IssueImage> images,
            DeletedIssueTombstone incomingTombstone = null)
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

            if (incomingTombstone != null)
                RecordSyncTombstone(connection, transaction, incomingTombstone, GetIssue(connection, transaction, issueId));
            else using (var tombCmd = connection.CreateCommand())
            {
                tombCmd.Transaction = transaction;
                tombCmd.CommandText =
                    @"INSERT OR REPLACE INTO DeletedIssueTombstones
                      (IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, SourceType, SourceReference, OriginDatabase, OriginModel)
                      SELECT @IssueId, @Title, @DisplayId, @DeletedBy, @DeletedAtUtc, SourceType, SourceReference, (SELECT DatabaseId FROM DatabaseOwner), (SELECT ModelId FROM DatabaseOwner) FROM Issues WHERE Id=@IssueId;";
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

            if (incomingTombstone == null)
            {
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Delete");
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

                        UpdateIssueImageTimestamp(connection, transaction, issueIds[index], occurredAtUtc);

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

        internal void ApplyIssueNumbersFromSync(IDictionary<Guid, long> requested)
        {
            var existing = GetAll().ToDictionary(issue => issue.IssueNumber, issue => issue.Id);
            var numbers = requested.GroupBy(pair => pair.Value).Where(group => group.Count() == 1).SelectMany(group => group)
                .Where(pair => !existing.TryGetValue(pair.Value, out var owner) || owner != pair.Key)
                .ToDictionary(pair => pair.Key, pair => pair.Value);

            while (true)
            {
                var blocked = numbers.Where(pair => existing.TryGetValue(pair.Value, out var owner) && !numbers.ContainsKey(owner))
                    .Select(pair => pair.Key).ToList();
                if (blocked.Count == 0)
                    break;
                foreach (var issueId in blocked)
                    numbers.Remove(issueId);
            }
            if (numbers.Count == 0)
                return;

            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE Issues SET IssueNumber = -1 - rowid WHERE Id = @Id;";
            var id = command.Parameters.AddWithValue("@Id", string.Empty);
            foreach (var issueId in numbers.Keys)
            {
                id.Value = issueId.ToString("D");
                command.ExecuteNonQuery();
            }
            command.CommandText = "UPDATE Issues SET IssueNumber = @Number WHERE Id = @Id;";
            var number = command.Parameters.AddWithValue("@Number", 0L);
            foreach (var pair in numbers)
            {
                id.Value = pair.Key.ToString("D");
                number.Value = pair.Value;
                command.ExecuteNonQuery();
            }
            SyncIssueNumberSequenceAfterDelete(connection, transaction);
            transaction.Commit();
        }

        internal bool OwnsViewpoint(Guid issue, Guid viewpoint)
        {
            using var c = OpenConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM OwnedViewpoints WHERE IssueId=@issue AND ViewpointId=@view";
            cmd.Parameters.AddWithValue("@issue", issue.ToString("D"));
            cmd.Parameters.AddWithValue("@view", viewpoint.ToString("D"));
            return cmd.ExecuteScalar() != null;
        }

        public void UpdateViewpointReference(Guid issueId, string viewpointReference)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            Guid viewpointId;
            if (!Guid.TryParse(viewpointReference, out viewpointId) || viewpointId == Guid.Empty)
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
                using (var own = connection.CreateCommand())
                {
                    own.Transaction = transaction;
                    own.CommandText = "DELETE FROM OwnedViewpoints WHERE IssueId=@issue; INSERT INTO OwnedViewpoints VALUES(@issue,@view)";
                    own.Parameters.AddWithValue("@issue", issueId.ToString("D"));
                    own.Parameters.AddWithValue("@view", newReference);
                    own.ExecuteNonQuery();
                }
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
                    EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Patch", new[] { "ViewpointReference" });
                }

                transaction.Commit();
            }
        }

        public void UpdateSpatialMetadata(
            Guid issueId,
            CoordinateSystemMode? coordinateMode = null,
            double? pinMetersX = null,
            double? pinMetersY = null,
            double? pinMetersZ = null,
            bool updatePinMeters = false,
            IssueCameraPose cameraPose = null,
            bool updateCameraPose = false,
            IEnumerable<IssueElementRef> elementRefs = null,
            bool updateElementRefs = false,
            bool touchUpdatedAt = true)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (!coordinateMode.HasValue && !updatePinMeters && !updateCameraPose && !updateElementRefs)
            {
                return;
            }

            var clauses = new List<string>();
            if (coordinateMode.HasValue)
            {
                clauses.Add("CoordinateMode = @CoordinateMode");
            }

            if (updatePinMeters)
            {
                clauses.Add("PinMetersX = @PinMetersX");
                clauses.Add("PinMetersY = @PinMetersY");
                clauses.Add("PinMetersZ = @PinMetersZ");
            }

            if (updateCameraPose)
            {
                clauses.Add("CameraJson = @CameraJson");
            }

            if (updateElementRefs)
            {
                clauses.Add("ElementRefsJson = @ElementRefsJson");
            }

            if (touchUpdatedAt)
            {
                clauses.Add("UpdatedAtUtc = @UpdatedAtUtc");
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        "UPDATE Issues SET " + string.Join(", ", clauses) + " WHERE Id = @Id;";
                    command.Parameters.AddWithValue("@Id", issueId.ToString("D"));

                    if (coordinateMode.HasValue)
                    {
                        var mode = Enum.IsDefined(typeof(CoordinateSystemMode), coordinateMode.Value)
                            ? coordinateMode.Value
                            : CoordinateSystemMode.Shared;
                        command.Parameters.AddWithValue("@CoordinateMode", mode.ToString());
                    }

                    if (updatePinMeters)
                    {
                        var validPin = pinMetersX.HasValue && pinMetersY.HasValue && pinMetersZ.HasValue
                            && IssueCameraPose.IsFinite(pinMetersX.Value)
                            && IssueCameraPose.IsFinite(pinMetersY.Value)
                            && IssueCameraPose.IsFinite(pinMetersZ.Value);
                        command.Parameters.AddWithValue("@PinMetersX", validPin ? (object)pinMetersX.Value : DBNull.Value);
                        command.Parameters.AddWithValue("@PinMetersY", validPin ? (object)pinMetersY.Value : DBNull.Value);
                        command.Parameters.AddWithValue("@PinMetersZ", validPin ? (object)pinMetersZ.Value : DBNull.Value);
                    }

                    if (updateCameraPose)
                    {
                        var camJson = SpatialMetadataSerializer.SerializeCamera(cameraPose);
                        command.Parameters.AddWithValue("@CameraJson", string.IsNullOrEmpty(camJson) ? (object)DBNull.Value : camJson);
                    }

                    if (updateElementRefs)
                    {
                        var normalizedRefs = SpatialMetadataSerializer.NormalizeElementRefs(elementRefs);
                        var refsJson = SpatialMetadataSerializer.SerializeElementRefs(normalizedRefs);
                        command.Parameters.AddWithValue("@ElementRefsJson", string.IsNullOrEmpty(refsJson) ? (object)DBNull.Value : refsJson);
                    }

                    if (touchUpdatedAt)
                    {
                        command.Parameters.AddWithValue("@UpdatedAtUtc", FormatUtc(DateTime.UtcNow));
                    }

                    command.ExecuteNonQuery();
                }

                var spatialFields = new List<string>();
                if (coordinateMode.HasValue) spatialFields.Add("CoordinateMode");
                if (updatePinMeters) spatialFields.Add("PinMeters");
                if (updateCameraPose) spatialFields.Add("CameraPose");
                if (updateElementRefs) spatialFields.Add("ElementRefs");
                if (spatialFields.Count > 0)
                {
                    EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Patch", spatialFields);
                }

                transaction.Commit();
            }
        }

        public IssueImage AddIssueImage(Guid issueId, Guid imageId, IssueImageRole? roleOverride = null)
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
            IssueImageRole effectiveRole;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                int existingCount;
                bool hasExistingBefore;
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.Transaction = transaction;
                    countCmd.CommandText =
                        @"SELECT COUNT(*),
                                 COALESCE(SUM(CASE WHEN ImageRole = 'Before' THEN 1 ELSE 0 END), 0)
                          FROM IssueImages
                          WHERE IssueId = @IssueId;";
                    countCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using (var r = countCmd.ExecuteReader())
                    {
                        r.Read();
                        existingCount = Convert.ToInt32(r.GetValue(0), CultureInfo.InvariantCulture);
                        hasExistingBefore = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture) > 0;
                    }
                }

                effectiveRole = roleOverride.HasValue
                    ? roleOverride.Value
                    : (existingCount == 0 ? IssueImageRole.Before : IssueImageRole.After);
                var roleStr = IssueImageRoleHelper.ToStorageString(effectiveRole);

                if (effectiveRole == IssueImageRole.After && existingCount > 0 && !hasExistingBefore)
                {
                    using (var ensureBeforeCmd = connection.CreateCommand())
                    {
                        ensureBeforeCmd.Transaction = transaction;
                        ensureBeforeCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = 'Before'
                              WHERE Id = (
                                  SELECT Id FROM IssueImages
                                  WHERE IssueId = @IssueId
                                  ORDER BY CreatedAtUtc ASC, DisplayOrder DESC, rowid ASC
                                  LIMIT 1
                              );";
                        ensureBeforeCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        ensureBeforeCmd.ExecuteNonQuery();
                    }
                }

                if (effectiveRole == IssueImageRole.Before || effectiveRole == IssueImageRole.After)
                {
                    using (var clearRoleCmd = connection.CreateCommand())
                    {
                        clearRoleCmd.Transaction = transaction;
                        clearRoleCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = ''
                              WHERE IssueId = @IssueId AND ImageRole = @Role;";
                        clearRoleCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        clearRoleCmd.Parameters.AddWithValue("@Role", roleStr);
                        clearRoleCmd.ExecuteNonQuery();
                    }
                }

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
                              (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, 0, @ImageRole
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@RelativePath", relativePath);
                    command.Parameters.AddWithValue(
                        "@CreatedAtUtc",
                        FormatUtc(createdAtUtc));
                    command.Parameters.AddWithValue("@ImageRole", roleStr);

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
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
                transaction.Commit();
            }

            return new IssueImage(imageId, issueId, relativePath, createdAtUtc, 0, effectiveRole);
        }

        public bool SetIssueImageRole(Guid issueId, Guid imageId, IssueImageRole role)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            var newRoleStr = IssueImageRoleHelper.ToStorageString(role);
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                string prevRoleStr = null;
                using (var readCmd = connection.CreateCommand())
                {
                    readCmd.Transaction = transaction;
                    readCmd.CommandText =
                        "SELECT COALESCE(ImageRole, '') FROM IssueImages WHERE IssueId = @IssueId AND Id = @ImageId;";
                    readCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    readCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    var scalar = readCmd.ExecuteScalar();
                    if (scalar == null || scalar == DBNull.Value)
                    {
                        transaction.Commit();
                        return false;
                    }

                    prevRoleStr = IssueImageRoleHelper.NormalizeStorageString(Convert.ToString(scalar, CultureInfo.InvariantCulture));
                }

                if (string.Equals(prevRoleStr, newRoleStr, StringComparison.Ordinal))
                {
                    transaction.Commit();
                    return true;
                }

                if (role == IssueImageRole.Before || role == IssueImageRole.After)
                {
                    using (var clearCmd = connection.CreateCommand())
                    {
                        clearCmd.Transaction = transaction;
                        clearCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = ''
                              WHERE IssueId = @IssueId AND ImageRole = @Role AND Id <> @ImageId;";
                        clearCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        clearCmd.Parameters.AddWithValue("@Role", newRoleStr);
                        clearCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                        clearCmd.ExecuteNonQuery();
                    }
                }

                using (var updateCmd = connection.CreateCommand())
                {
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText =
                        @"UPDATE IssueImages
                          SET ImageRole = @Role
                          WHERE IssueId = @IssueId AND Id = @ImageId;";
                    updateCmd.Parameters.AddWithValue("@Role", newRoleStr);
                    updateCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    updateCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    updateCmd.ExecuteNonQuery();
                }

                var nowUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, nowUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    nowUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageRole",
                            prevRoleStr,
                            imageId.ToString("D") + ":" + newRoleStr)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
                transaction.Commit();
                return true;
            }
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
                    @"SELECT Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole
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

                        var role = reader.IsDBNull(5)
                            ? IssueImageRole.None
                            : IssueImageRoleHelper.ParseStorageString(reader.GetString(5));

                        images.Add(new IssueImage(
                            imageId,
                            storedIssueId,
                            relativePath,
                            ParseUtc(reader.GetString(3)),
                            reader.GetInt32(4),
                            role));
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
                if (requestedOrder.Count > 0)
                {
                    EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: "order");
                }
                transaction.Commit();
                return true;
            }
        }

        public void UpdateIssueImage(Guid issueId, Guid imageId) => UpdateIssueImage(issueId, imageId, Guid.NewGuid());

        internal void ReplaceIssueImageIdentity(Guid issueId, Guid previousId, Guid newId, Guid operationId)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"UPDATE IssueImages SET Id = @NewId, RelativePath = @Path
                    WHERE IssueId = @Issue AND Id = @OldId;";
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                command.Parameters.AddWithValue("@OldId", previousId.ToString("D"));
                command.Parameters.AddWithValue("@NewId", newId.ToString("D"));
                command.Parameters.AddWithValue("@Path", GetRelativeImagePath(issueId, newId));
                if (command.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("The image to replace no longer exists.");
            }
            var now = DateTime.UtcNow;
            UpdateIssueImageTimestamp(connection, transaction, issueId, now);
            InsertHistory(connection, transaction, issueId, IssueHistoryAction.Updated, GetActorName(), now,
                new[] { new IssueHistoryChange("ImageEdited", previousId.ToString("D"), newId.ToString("D")) }, operationId);
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "image:" + previousId.ToString("D"));
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: newId.ToString("D"));
            transaction.Commit();
        }

        internal void UpdateIssueImage(Guid issueId, Guid imageId, Guid operationId)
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
                    }, operationId);
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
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
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "image:" + imageId.ToString("D"));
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
                var hasRootCauseCol = HasTableColumn(connection, null, "SavedFilterViews", "RootCausesCsv");
                command.CommandText = hasRootCauseCol
                    ? @"SELECT Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                               AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                               VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc, RootCausesCsv
                        FROM SavedFilterViews
                        ORDER BY DisplayOrder, CreatedAtUtc;"
                    : @"SELECT Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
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
                            CreatedAtUtc = ParseUtc(reader.GetString(13)),
                            RootCausesCsv = hasRootCauseCol && !reader.IsDBNull(14) ? reader.GetString(14) : string.Empty
                        });
                    }
                }
            }

            return result;
        }

        private static bool HasTableColumn(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            string tableName,
            string columnName)
        {
            using (var check = connection.CreateCommand())
            {
                check.Transaction = transaction;
                check.CommandText = "PRAGMA table_info(" + tableName + ");";
                using (var reader = check.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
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
                        "SELECT Id, DisplayOrder FROM SavedFilterViews WHERE LOWER(Name) = LOWER(@Name) OR Id = @Id ORDER BY Id <> @Id DESC LIMIT 1;";
                    check.Parameters.AddWithValue("@Name", name);
                    check.Parameters.AddWithValue("@Id", view.Id.ToString("D"));
                    using (var reader = check.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            view.Id = Guid.Parse(reader.GetString(0));
                            view.DisplayOrder = reader.GetInt32(1);
                        }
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

                var hasRootCauseCol = HasTableColumn(connection, transaction, "SavedFilterViews", "RootCausesCsv");
                if (!hasRootCauseCol && !string.IsNullOrEmpty(view.RootCausesCsv))
                {
                    using (var alter = connection.CreateCommand())
                    {
                        alter.Transaction = transaction;
                        alter.CommandText = "ALTER TABLE SavedFilterViews ADD COLUMN RootCausesCsv TEXT NOT NULL DEFAULT '';";
                        alter.ExecuteNonQuery();
                    }

                    hasRootCauseCol = true;
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText = hasRootCauseCol
                        ? @"INSERT OR REPLACE INTO SavedFilterViews
                            (Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                             AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv, RootCausesCsv,
                             VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc)
                            VALUES
                            (@Id, @Name, @IconTag, @SearchText, @StatusesCsv, @PrioritiesCsv,
                             @AssigneesCsv, @DueFiltersCsv, @SourcesCsv, @TypesCsv, @RootCausesCsv,
                             @VisibilityCsv, @WatchersCsv, @DisplayOrder, @CreatedAtUtc);"
                        : @"INSERT OR REPLACE INTO SavedFilterViews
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
                    if (hasRootCauseCol)
                    {
                        cmd.Parameters.AddWithValue("@RootCausesCsv", view.RootCausesCsv ?? string.Empty);
                    }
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
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: attachmentId.ToString("D"));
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
                        new IssueHistoryChange("Attachments", attachment.OriginalFileName, null),
                        new IssueHistoryChange("AttachmentRemovedId", attachment.Id.ToString("D"), null)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "attachment:" + attachment.Id.ToString("D"));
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
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Comment", payloadJson: comment.Id.ToString("D"));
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
                                 IssueType, IssueSubtype, StartDate, IsPublished,
                                 CoordinateMode, PinMetersX, PinMetersY, PinMetersZ, CameraJson, ElementRefsJson,
                                 CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc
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

        public IList<TeamActivityItem> GetRecentTeamActivity(int maxItems = 300)
        {
            var limit = Math.Max(1, maxItems);
            var issuesById = GetAll()
                .ToDictionary(i => i.Id, i => i);

            var items = new List<TeamActivityItem>();
            if (issuesById.Count == 0)
            {
                return items;
            }

            using (var connection = OpenConnection())
            {
                using (var command = connection.CreateCommand())
                {
                    command.CommandText =
                        @"WITH RecentHistory AS (
                              SELECT rowid AS SortId, Id, IssueId, Action, Actor, OccurredAtUtc
                              FROM IssueHistory
                              WHERE Action IN ('Created', 'ViewpointSaved') OR EXISTS (
                                  SELECT 1 FROM IssueHistoryChanges WHERE HistoryId = IssueHistory.Id)
                              ORDER BY OccurredAtUtc DESC, rowid DESC LIMIT @Limit
                          )
                          SELECT h.Id, h.IssueId, h.Action, h.Actor, h.OccurredAtUtc,
                                 c.FieldName, c.PreviousValue, c.NewValue
                          FROM RecentHistory h
                          LEFT JOIN IssueHistoryChanges c ON c.HistoryId = h.Id
                          ORDER BY h.OccurredAtUtc DESC, h.SortId DESC, c.FieldName;";
                    command.Parameters.AddWithValue("@Limit", limit);

                    Guid currentEntryId = Guid.Empty;
                    Guid currentIssueId = Guid.Empty;
                    IssueHistoryAction currentAction = IssueHistoryAction.Updated;
                    string currentActor = string.Empty;
                    DateTime currentUtc = DateTime.MinValue;
                    var currentChanges = new List<IssueHistoryChange>();

                    Action flushEntry = () =>
                    {
                        if (currentEntryId == Guid.Empty || !issuesById.TryGetValue(currentIssueId, out var issue))
                        {
                            return;
                        }

                        var actor = string.IsNullOrWhiteSpace(currentActor)
                            ? (!string.IsNullOrWhiteSpace(issue.UpdatedBy) ? issue.UpdatedBy : issue.CreatedBy)
                            : currentActor;

                        if (currentAction == IssueHistoryAction.Created)
                        {
                            items.Add(new TeamActivityItem
                            {
                                ActivityId = currentEntryId,
                                IssueId = issue.Id,
                                IssueNumber = issue.IssueNumber,
                                IssueDisplayId = issue.DisplayId,
                                IssueTitle = issue.Title,
                                CurrentStatus = issue.Status,
                                CurrentPriority = issue.Priority,
                                Kind = TeamActivityKind.Created,
                                Actor = string.IsNullOrWhiteSpace(issue.CreatedBy) ? actor : issue.CreatedBy,
                                OccurredAtUtc = currentUtc,
                                NewStatus = issue.Status.ToString()
                            });
                            return;
                        }

                        var emitted = 0;
                        var statusChange = currentChanges.FirstOrDefault(
                            c => string.Equals(c.FieldName, "Status", StringComparison.OrdinalIgnoreCase));
                        if (statusChange != null)
                        {
                            items.Add(new TeamActivityItem
                            {
                                ActivityId = emitted == 0 ? currentEntryId : CreateDerivedGuid(currentEntryId, "Status"),
                                IssueId = issue.Id,
                                IssueNumber = issue.IssueNumber,
                                IssueDisplayId = issue.DisplayId,
                                IssueTitle = issue.Title,
                                CurrentStatus = issue.Status,
                                CurrentPriority = issue.Priority,
                                Kind = TeamActivityKind.StatusChanged,
                                Actor = actor,
                                OccurredAtUtc = currentUtc,
                                PreviousStatus = statusChange.PreviousValue ?? string.Empty,
                                NewStatus = statusChange.NewValue ?? string.Empty
                            });
                            emitted++;
                        }

                        var commentChange = currentChanges.FirstOrDefault(
                            c => string.Equals(c.FieldName, "Comment", StringComparison.OrdinalIgnoreCase)
                                && !string.IsNullOrWhiteSpace(c.NewValue));
                        if (commentChange != null)
                        {
                            items.Add(new TeamActivityItem
                            {
                                ActivityId = emitted == 0 ? currentEntryId : CreateDerivedGuid(currentEntryId, "Comment"),
                                IssueId = issue.Id,
                                IssueNumber = issue.IssueNumber,
                                IssueDisplayId = issue.DisplayId,
                                IssueTitle = issue.Title,
                                CurrentStatus = issue.Status,
                                CurrentPriority = issue.Priority,
                                Kind = TeamActivityKind.CommentAdded,
                                Actor = actor,
                                OccurredAtUtc = currentUtc,
                                CommentBody = commentChange.NewValue ?? string.Empty
                            });
                            emitted++;
                        }

                        if (emitted == 0 && (currentChanges.Count > 0 || currentAction == IssueHistoryAction.ViewpointSaved))
                        {
                            var summary = currentChanges.Count > 0
                                ? string.Join(", ", currentChanges.Select(c => c.FieldName).Distinct(StringComparer.Ordinal))
                                : "Viewpoint";
                            var prevVal = currentChanges.Count == 1 ? (currentChanges[0].PreviousValue ?? string.Empty) : string.Empty;
                            var newVal = currentChanges.Count == 1 ? (currentChanges[0].NewValue ?? string.Empty) : string.Empty;
                            items.Add(new TeamActivityItem
                            {
                                ActivityId = currentEntryId,
                                IssueId = issue.Id,
                                IssueNumber = issue.IssueNumber,
                                IssueDisplayId = issue.DisplayId,
                                IssueTitle = issue.Title,
                                CurrentStatus = issue.Status,
                                CurrentPriority = issue.Priority,
                                Kind = TeamActivityKind.Updated,
                                Actor = actor,
                                OccurredAtUtc = currentUtc,
                                ChangedFieldsSummary = summary,
                                FieldChangePreviousValue = prevVal,
                                FieldChangeNewValue = newVal
                            });
                        }
                    };

                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            if (!Guid.TryParse(reader.IsDBNull(0) ? string.Empty : reader.GetString(0), out var entryId))
                            {
                                continue;
                            }

                            if (entryId != currentEntryId)
                            {
                                flushEntry();
                                if (!Guid.TryParse(reader.IsDBNull(1) ? string.Empty : reader.GetString(1), out var parsedIssueId))
                                {
                                    currentEntryId = Guid.Empty;
                                    continue;
                                }

                                currentEntryId = entryId;
                                currentIssueId = parsedIssueId;
                                var rawAction = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                                currentAction = Enum.TryParse(rawAction, true, out IssueHistoryAction parsedAction)
                                    ? parsedAction
                                    : IssueHistoryAction.Updated;
                                currentActor = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                                currentUtc = reader.IsDBNull(4) ? DateTime.UtcNow : ParseUtc(reader.GetString(4));
                                currentChanges = new List<IssueHistoryChange>();
                            }

                            if (!reader.IsDBNull(5) && !string.IsNullOrWhiteSpace(reader.GetString(5)))
                            {
                                currentChanges.Add(new IssueHistoryChange(
                                    reader.GetString(5),
                                    reader.IsDBNull(6) ? null : reader.GetString(6),
                                    reader.IsDBNull(7) ? null : reader.GetString(7)));
                            }
                        }
                    }

                    flushEntry();
                }

                // Supplement with IssueComments rows (covers comments imported via sync that lack a separate IssueHistory row).
                using (var commentCommand = connection.CreateCommand())
                {
                    commentCommand.CommandText =
                        @"SELECT Id, IssueId, Author, Body, CreatedAtUtc
                          FROM IssueComments
                          ORDER BY CreatedAtUtc DESC, rowid DESC
                          LIMIT @Limit;";
                    commentCommand.Parameters.AddWithValue("@Limit", Math.Max(limit * 2, 400));

                    using (var reader = commentCommand.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            var commentId = Guid.Parse(reader.GetString(0));
                            var issueId = Guid.Parse(reader.GetString(1));
                            if (!issuesById.TryGetValue(issueId, out var issue))
                            {
                                continue;
                            }

                            var author = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                            var body = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                            var createdUtc = ParseUtc(reader.GetString(4));

                            var trimmedBody = (body ?? string.Empty).Trim();
                            var alreadyFromHistory = items.Any(existing =>
                                existing.IssueId == issueId
                                && existing.Kind == TeamActivityKind.CommentAdded
                                && string.Equals((existing.CommentBody ?? string.Empty).Trim(), trimmedBody, StringComparison.Ordinal)
                                && Math.Abs((existing.OccurredAtUtc - createdUtc).TotalSeconds) <= 5.0);

                            if (!alreadyFromHistory)
                            {
                                items.Add(new TeamActivityItem
                                {
                                    ActivityId = commentId,
                                    IssueId = issue.Id,
                                    IssueNumber = issue.IssueNumber,
                                    IssueDisplayId = issue.DisplayId,
                                    IssueTitle = issue.Title,
                                    CurrentStatus = issue.Status,
                                    CurrentPriority = issue.Priority,
                                    Kind = TeamActivityKind.CommentAdded,
                                    Actor = author,
                                    OccurredAtUtc = createdUtc,
                                    CommentBody = body ?? string.Empty
                                });
                            }
                        }
                    }
                }
            }

            // Ensure every issue has a Created entry even if imported/seeded without IssueHistory.
            var issuesWithCreated = new HashSet<Guid>(
                items.Where(i => i.Kind == TeamActivityKind.Created).Select(i => i.IssueId));
            foreach (var issue in issuesById.Values)
            {
                if (!issuesWithCreated.Contains(issue.Id))
                {
                    items.Add(new TeamActivityItem
                    {
                        ActivityId = issue.Id,
                        IssueId = issue.Id,
                        IssueNumber = issue.IssueNumber,
                        IssueDisplayId = issue.DisplayId,
                        IssueTitle = issue.Title,
                        CurrentStatus = issue.Status,
                        CurrentPriority = issue.Priority,
                        Kind = TeamActivityKind.Created,
                        Actor = issue.CreatedBy,
                        OccurredAtUtc = issue.CreatedAtUtc,
                        NewStatus = issue.Status.ToString()
                    });
                }
            }

            return items
                .OrderByDescending(i => i.OccurredAtUtc)
                .ThenBy(i => (int)i.Kind)
                .ThenByDescending(i => i.IssueNumber)
                .Take(limit)
                .ToList();
        }

        public IDictionary<Guid, IssueLatestActivitySummary> GetLatestActivityByIssue(
            IList<TeamActivityItem> preloadedActivities = null)
        {
            var activities = preloadedActivities ?? GetRecentTeamActivity(400);
            var map = new Dictionary<Guid, IssueLatestActivitySummary>();
            if (activities == null)
            {
                return map;
            }

            foreach (var group in activities.GroupBy(a => a.IssueId))
            {
                var ordered = group
                    .OrderByDescending(a => a.OccurredAtUtc)
                    .ThenBy(a => (int)a.Kind)
                    .ToList();
                var createdEvent = ordered.FirstOrDefault(a => a.Kind == TeamActivityKind.Created);
                var best = ordered.FirstOrDefault(a => !a.IsCreationSetupNoise(createdEvent))
                    ?? ordered.FirstOrDefault();
                if (best != null)
                {
                    map[group.Key] = new IssueLatestActivitySummary
                    {
                        IssueId = best.IssueId,
                        Kind = best.Kind,
                        Actor = best.Actor,
                        OccurredAtUtc = best.OccurredAtUtc,
                        PreviousStatus = best.PreviousStatus,
                        NewStatus = best.NewStatus,
                        CommentBody = best.CommentBody
                    };
                }
            }

            return map;
        }

        private static Guid CreateDerivedGuid(Guid baseGuid, string salt)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(baseGuid.ToString("N") + ":" + salt));
                var guidBytes = new byte[16];
                Array.Copy(bytes, 0, guidBytes, 0, 16);
                return new Guid(guidBytes);
            }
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

            using (var connection = OpenWriteConnection())
            {
                IssueDatabaseMigrator.Migrate(connection, new DatabaseOwner(Guid.NewGuid(), Guid.NewGuid(), ModelKeyHash, GetModelKeyHash(DatabasePath)), EnsureStorageOwnership);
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

        public void AddFromSync(Issue issue, string remoteDisplayId) => AddFromSync(issue, remoteDisplayId, null, null, null, false);

        internal void AddFromSync(
            Issue issue,
            string remoteDisplayId,
            Guid? receipt,
            long? preferredIssueNumber = null,
            string actorOverride = null,
            bool allowDeletedSourceReuse = false)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                if (allowDeletedSourceReuse
                    && issue.SourceType != IssueSourceType.Manual
                    && !string.IsNullOrWhiteSpace(issue.SourceReference))
                {
                    // Allow a peer's brand-new Issue GUID to reuse a Clash/Viewpoint source
                    // whose prior issue was deleted, while keeping the old GUID tombstone intact.
                    ReleaseDeletedSourceTombstone(
                        connection,
                        transaction,
                        issue.SourceType,
                        issue.SourceReference);

                    // If a stale local issue (different GUID) still holds the same source link
                    // because its tombstone was never received, detach its source link so the
                    // recreated peer issue can be inserted cleanly without UX_Issues_Source failure.
                    using (var detachCmd = connection.CreateCommand())
                    {
                        detachCmd.Transaction = transaction;
                        detachCmd.CommandText =
                            @"UPDATE Issues
                              SET SourceType = 'Manual',
                                  SourceReference = NULL
                              WHERE Id <> @Id
                                AND " + SourceMatchPredicate() + ";";
                        detachCmd.Parameters.AddWithValue("@Id", issue.Id.ToString("D"));
                        detachCmd.Parameters.AddWithValue("@SourceType", issue.SourceType.ToString());
                        detachCmd.Parameters.AddWithValue(
                            "@SourceReference",
                            SourceIdentity.Normalize(issue.SourceType, issue.SourceReference));
                        detachCmd.ExecuteNonQuery();
                    }
                }

                var issueToInsert = issue;
                if (allowDeletedSourceReuse && !string.IsNullOrWhiteSpace(issueToInsert.ViewpointReference))
                {
                    using (var vpCheck = connection.CreateCommand())
                    {
                        vpCheck.Transaction = transaction;
                        vpCheck.CommandText = "SELECT 1 FROM Issues WHERE Id <> @Id AND ViewpointReference = @ViewpointReference LIMIT 1;";
                        vpCheck.Parameters.AddWithValue("@Id", issueToInsert.Id.ToString("D"));
                        vpCheck.Parameters.AddWithValue("@ViewpointReference", issueToInsert.ViewpointReference);
                        if (vpCheck.ExecuteScalar() != null)
                        {
                            issueToInsert = new Issue(
                                issueToInsert.Id,
                                issueToInsert.Title,
                                issueToInsert.Description,
                                issueToInsert.Status,
                                issueToInsert.Priority,
                                issueToInsert.Assignee,
                                issueToInsert.CreatedAtUtc,
                                issueToInsert.UpdatedAtUtc,
                                issueToInsert.SourceType,
                                issueToInsert.SourceReference,
                                null,
                                issueToInsert.DueDate,
                                issueToInsert.Level,
                                issueToInsert.Location,
                                issueToInsert.IssueNumber,
                                issueToInsert.RootCause,
                                issueToInsert.PinX,
                                issueToInsert.PinY,
                                issueToInsert.PinZ,
                                issueToInsert.IssueType,
                                issueToInsert.IssueSubtype,
                                issueToInsert.StartDate,
                                issueToInsert.IsPublished,
                                issueToInsert.Watchers,
                                issueToInsert.CustomFieldValues,
                                issueToInsert.CoordinateMode,
                                issueToInsert.PinMetersX,
                                issueToInsert.PinMetersY,
                                issueToInsert.PinMetersZ,
                                issueToInsert.CameraPose,
                                issueToInsert.ElementRefs,
                                issueToInsert.CreatedBy,
                                issueToInsert.UpdatedBy,
                                issueToInsert.ClosedBy,
                                issueToInsert.ClosedAtUtc);
                        }
                    }
                }

                var effectiveActor = !string.IsNullOrWhiteSpace(actorOverride)
                    ? actorOverride.Trim()
                    : (!string.IsNullOrWhiteSpace(issueToInsert.CreatedBy) ? issueToInsert.CreatedBy.Trim() : GetActorName());
                issueToInsert.StampActorsForCreate(effectiveActor);
                var issueNumber = InsertIssueWithOptionalNumber(connection, transaction, issueToInsert, preferredIssueNumber);
                var fieldNames = issueToInsert.CustomFieldValues != null && issueToInsert.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                var changes = CreateCreationChanges(issueToInsert, fieldNames);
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
                    issueToInsert.Id,
                    IssueHistoryAction.Created,
                    issueToInsert.CreatedBy,
                    issueToInsert.CreatedAtUtc,
                    changes, receipt);
                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
                if (!ReferenceEquals(issueToInsert, issue))
                {
                    issueToInsert.AssignIssueNumber(issueNumber);
                }
            }
        }

        internal int ImportHistoryFromSync(Guid issueId, IEnumerable<IssueHistoryEntry> entries)
        {
            if (issueId == Guid.Empty || entries == null)
            {
                return 0;
            }

            var ordered = entries
                .Where(e => e != null && e.IssueId == issueId && e.Action != IssueHistoryAction.Created)
                .OrderBy(e => e.OccurredAtUtc)
                .ToList();
            if (ordered.Count == 0)
            {
                return 0;
            }

            int importedCount = 0;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var issueExistsCmd = connection.CreateCommand())
                {
                    issueExistsCmd.Transaction = transaction;
                    issueExistsCmd.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId LIMIT 1;";
                    issueExistsCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (issueExistsCmd.ExecuteScalar() == null)
                    {
                        transaction.Commit();
                        return 0;
                    }
                }

                foreach (var entry in ordered)
                {
                    var stamp = FormatUtc(entry.OccurredAtUtc);
                    using (var existsCmd = connection.CreateCommand())
                    {
                        existsCmd.Transaction = transaction;
                        existsCmd.CommandText =
                            @"SELECT 1 FROM IssueHistory
                              WHERE Id = @Id
                                 OR (IssueId = @IssueId AND Action = @Action AND Actor = @Actor AND OccurredAtUtc = @OccurredAtUtc)
                              LIMIT 1;";
                        existsCmd.Parameters.AddWithValue("@Id", entry.Id.ToString("D"));
                        existsCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        existsCmd.Parameters.AddWithValue("@Action", entry.Action.ToString());
                        existsCmd.Parameters.AddWithValue("@Actor", entry.Actor);
                        existsCmd.Parameters.AddWithValue("@OccurredAtUtc", stamp);
                        if (existsCmd.ExecuteScalar() != null)
                        {
                            continue;
                        }
                    }

                    InsertHistory(
                        connection,
                        transaction,
                        issueId,
                        entry.Action,
                        entry.Actor,
                        entry.OccurredAtUtc,
                        entry.Changes ?? Array.Empty<IssueHistoryChange>(),
                        entry.Id);
                    importedCount++;
                }

                transaction.Commit();
            }

            return importedCount;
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
                    check.CommandText = "SELECT IssueId,Author,Body,Id FROM IssueComments WHERE Id IN (@Id,@legacy) ORDER BY Id=@Id DESC LIMIT 1;";
                    check.Parameters.AddWithValue("@legacy", (object)comment.LegacyImportId?.ToString("D") ?? DBNull.Value);
                    check.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    using var existing = check.ExecuteReader();
                    if (existing.Read())
                    {
                        if (existing.GetString(0) != comment.IssueId.ToString("D") || (existing.GetString(1) != comment.Author && !(existing.GetString(3) == comment.LegacyImportId?.ToString("D") && comment.Author == "BCF")) || existing.GetString(2) != comment.Body)
                            throw new InvalidDataException("Conflicting comment identity.");
                        existing.Close();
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

        internal void ApplyMediaDeletionsFromSync(Guid issueId, ISet<Guid> images, ISet<Guid> attachments,
            string actor, DateTime occurredAtUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            foreach (var deletion in images.Select(id => (Id: id, Image: true)).Concat(attachments.Select(id => (Id: id, Image: false))))
            {
                var field = deletion.Image ? "Images" : "AttachmentRemovedId";
                var receipt = ContentIdentity.Id("sync-media-delete", issueId.ToString("D"), field, deletion.Id.ToString("D"));
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT 1 FROM IssueHistory WHERE Id = @Receipt AND IssueId = @Issue;";
                command.Parameters.AddWithValue("@Receipt", receipt.ToString("D"));
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                if (command.ExecuteScalar() != null)
                    continue;
                command.CommandText = "DELETE FROM " + (deletion.Image ? "IssueImages" : "IssueAttachments") +
                    " WHERE Id = @Media AND IssueId = @Issue;";
                command.Parameters.AddWithValue("@Media", deletion.Id.ToString("D"));
                command.ExecuteNonQuery();
                InsertHistory(connection, transaction, issueId, IssueHistoryAction.Updated,
                    string.IsNullOrWhiteSpace(actor) ? "Sync" : actor, occurredAtUtc,
                    new[] { new IssueHistoryChange(field, deletion.Id.ToString("D"), null) }, receipt);
            }
            transaction.Commit();
        }

        internal void ApplyImageOrderFromSync(Guid issueId, IDictionary<Guid, int> orders, DateTime incomingUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var issue = GetIssue(connection, transaction, issueId);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE IssueImages SET DisplayOrder = @Position WHERE IssueId = @Issue AND Id = @Media;";
            command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
            var position = command.Parameters.AddWithValue("@Position", 0);
            var id = command.Parameters.AddWithValue("@Media", string.Empty);
            foreach (var pair in orders)
            {
                position.Value = pair.Value;
                id.Value = pair.Key.ToString("D");
                command.ExecuteNonQuery();
            }
            if (incomingUtc > issue.UpdatedAtUtc)
                UpdateIssueImageTimestamp(connection, transaction, issueId, incomingUtc);
            transaction.Commit();
        }

        internal void ApplyImageRolesFromSync(Guid issueId, IDictionary<Guid, string> roles, DateTime incomingUtc)
        {
            if (roles == null || roles.Count == 0)
            {
                return;
            }

            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var issue = GetIssue(connection, transaction, issueId);

            foreach (var pair in roles)
            {
                var normalized = IssueImageRoleHelper.NormalizeStorageString(pair.Value);
                if (normalized == "Before" || normalized == "After")
                {
                    using var clearCmd = connection.CreateCommand();
                    clearCmd.Transaction = transaction;
                    clearCmd.CommandText =
                        "UPDATE IssueImages SET ImageRole = '' WHERE IssueId = @Issue AND ImageRole = @Role AND Id <> @Media;";
                    clearCmd.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                    clearCmd.Parameters.AddWithValue("@Role", normalized);
                    clearCmd.Parameters.AddWithValue("@Media", pair.Key.ToString("D"));
                    clearCmd.ExecuteNonQuery();
                }

                using var updateCmd = connection.CreateCommand();
                updateCmd.Transaction = transaction;
                updateCmd.CommandText = "UPDATE IssueImages SET ImageRole = @Role WHERE IssueId = @Issue AND Id = @Media;";
                updateCmd.Parameters.AddWithValue("@Role", normalized);
                updateCmd.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                updateCmd.Parameters.AddWithValue("@Media", pair.Key.ToString("D"));
                updateCmd.ExecuteNonQuery();
            }

            if (incomingUtc > issue.UpdatedAtUtc)
            {
                UpdateIssueImageTimestamp(connection, transaction, issueId, incomingUtc);
            }

            transaction.Commit();
        }

        public bool ImportImageFromSync(Guid issueId, Guid imageId, DateTime createdAtUtc, int? displayOrder = null, string imageRole = null)
        {
            if (issueId == Guid.Empty || imageId == Guid.Empty)
            {
                return false;
            }

            var relativePath = GetRelativeImagePath(issueId, imageId);
            var normalizedRole = IssueImageRoleHelper.NormalizeStorageString(imageRole);
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT IssueId,RelativePath FROM IssueImages WHERE Id=@Id";
                    check.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    using var found = check.ExecuteReader();
                    var exists = found.Read();
                    if (exists && (found.GetString(0) != issueId.ToString("D") || found.GetString(1) != relativePath))
                        throw new InvalidDataException("Sync image owner or path conflict.");
                    found.Close();
                    if (exists)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                long nextOrder = 0;
                bool hasBefore = false;
                bool hasAfter = false;
                using (var ordCmd = connection.CreateCommand())
                {
                    ordCmd.Transaction = transaction;
                    ordCmd.CommandText =
                        @"SELECT COALESCE(MAX(DisplayOrder), -1) + 1,
                                 COALESCE(SUM(CASE WHEN ImageRole = 'Before' THEN 1 ELSE 0 END), 0),
                                 COALESCE(SUM(CASE WHEN ImageRole = 'After' THEN 1 ELSE 0 END), 0)
                          FROM IssueImages
                          WHERE IssueId = @IssueId;";
                    ordCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using var r = ordCmd.ExecuteReader();
                    r.Read();
                    nextOrder = Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture);
                    hasBefore = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture) > 0;
                    hasAfter = Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture) > 0;
                }

                if ((normalizedRole == "Before" && hasBefore) || (normalizedRole == "After" && hasAfter))
                {
                    // Avoid clearing another peer's existing role on simple insert; ApplyImageRolesFromSync resolves winner explicitly.
                    normalizedRole = string.Empty;
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueImages (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, @DisplayOrder, @ImageRole
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@RelativePath", relativePath);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));
                    cmd.Parameters.AddWithValue("@DisplayOrder", displayOrder ?? nextOrder);
                    cmd.Parameters.AddWithValue("@ImageRole", normalizedRole);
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
                    check.CommandText = "SELECT IssueId,RelativePath,OriginalFileName,FileSizeBytes FROM IssueAttachments WHERE Id=@Id";
                    check.Parameters.AddWithValue("@Id", attachment.Id.ToString("D"));
                    using var found = check.ExecuteReader();
                    var exists = found.Read();
                    if (exists && (found.GetString(0) != attachment.IssueId.ToString("D") || found.GetString(1) != relativePath ||
                        found.GetString(2) != attachment.OriginalFileName || found.GetInt64(3) != attachment.FileSizeBytes))
                        throw new InvalidDataException("Sync attachment identity conflict.");
                    found.Close();
                    if (exists)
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
                      WHERE PackageId NOT LIKE 'visibility:%'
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

        internal bool HasSyncReceipt(Guid id)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM SyncHistoryLog WHERE Id=@id AND Direction='Import'";
            command.Parameters.AddWithValue("@id", id.ToString("D"));
            return command.ExecuteScalar() != null;
        }

        internal IDictionary<Guid, DateTime> GetSyncedHiddenIssues(Guid channelId)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ItemSummary, OccurredAtUtc FROM SyncHistoryLog WHERE PackageId = @Channel;";
            command.Parameters.AddWithValue("@Channel", "visibility:" + channelId.ToString("D"));
            using var reader = command.ExecuteReader();
            var result = new Dictionary<Guid, DateTime>();
            while (reader.Read())
                result.Add(Guid.Parse(reader.GetString(0)), ParseUtc(reader.GetString(1)));
            return result;
        }

        internal bool HideIssueFromSync(Guid channelId, Guid issueId, DateTime hiddenUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT OR REPLACE INTO SyncHistoryLog
                    (Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary)
                    SELECT @Receipt, 'Import', '', @Channel, @Hidden, @Issue
                    WHERE NOT EXISTS (SELECT 1 FROM SyncHistoryLog WHERE Id = @Receipt AND OccurredAtUtc >= @Hidden);";
                command.Parameters.AddWithValue("@Receipt", ContentIdentity.Id("sync-visibility", channelId.ToString("D"), issueId.ToString("D")).ToString("D"));
                command.Parameters.AddWithValue("@Channel", "visibility:" + channelId.ToString("D"));
                command.Parameters.AddWithValue("@Hidden", FormatUtc(hiddenUtc));
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                command.ExecuteNonQuery();

                command.CommandText = "UPDATE Issues SET IsPublished = 0, UpdatedAtUtc = @Hidden WHERE Id = @Issue AND IsPublished = 1 AND UpdatedAtUtc <= @Hidden;";
                var changed = command.ExecuteNonQuery() != 0;
                transaction.Commit();
                return changed;
            }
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
                    ? @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel, SourceType, SourceReference
                        FROM DeletedIssueTombstones
                        WHERE DeletedAtUtc > @SinceUtc
                        ORDER BY DeletedAtUtc DESC;"
                    : @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel, SourceType, SourceReference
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
                            OriginDatabase = reader.IsDBNull(5) ? null : reader.GetString(5),
                            OriginModel = reader.IsDBNull(6) ? null : reader.GetString(6),
                            SourceType = reader.IsDBNull(7) ? null : DeletedIssueTombstone.ParseSourceType(reader.GetString(7)),
                            SourceReference = reader.IsDBNull(8) ? null : reader.GetString(8),
                            DeletedAtUtc = ParseUtc(reader.GetString(4))
                        });
                    }
                }
            }

            return result;
        }

        internal DeletedIssueTombstone FindDeletedSourceTombstone(
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (sourceType == IssueSourceType.Manual || string.IsNullOrWhiteSpace(sourceReference))
            {
                return null;
            }

            using var connection = OpenConnection();
            return FindDeletedSourceTombstone(connection, null, sourceType, sourceReference);
        }

        private static DeletedIssueTombstone FindDeletedSourceTombstone(SQLiteConnection connection,
            SQLiteTransaction transaction, IssueSourceType sourceType, string sourceReference)
        {
            var normalized = SourceIdentity.Normalize(sourceType, sourceReference);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel
                      FROM DeletedIssueTombstones
                      WHERE " + SourceMatchPredicate() + @"
                      ORDER BY DeletedAtUtc DESC
                      LIMIT 1;";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", normalized);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        return null;
                    }

                    return new DeletedIssueTombstone
                    {
                        IssueId = Guid.Parse(reader.GetString(0)),
                        Title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                        DisplayId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        DeletedBy = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                        OriginDatabase = reader.IsDBNull(5) ? null : reader.GetString(5),
                        OriginModel = reader.IsDBNull(6) ? null : reader.GetString(6),
                        SourceType = sourceType,
                        SourceReference = normalized,
                        DeletedAtUtc = ParseUtc(reader.GetString(4))
                    };
                }
            }
        }

        private static void ReleaseDeletedSourceTombstone(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (sourceType == IssueSourceType.Manual || string.IsNullOrWhiteSpace(sourceReference))
            {
                return;
            }

            var normalized = SourceIdentity.Normalize(sourceType, sourceReference);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                // Keep IssueId in DeletedIssueTombstones so the deleted GUID cannot be
                // resurrected, while allowing an explicit new issue for the same source.
                command.CommandText =
                    @"UPDATE DeletedIssueTombstones
                      SET SourceType = NULL,
                          SourceReference = NULL
                      WHERE " + SourceMatchPredicate() + ";";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", normalized);
                command.ExecuteNonQuery();
            }
        }

        private static string SourceMatchPredicate()
        {
            return @"(SourceReference <> ''
                      AND SourceType = @SourceType
                      AND (SourceReference = @SourceReference
                           OR (@SourceType = 'Clash'
                               AND @SourceReference LIKE 'ClashGroup/%'
                               AND SourceReference = 'Clash/' || substr(@SourceReference, 12))
                           OR (@SourceType = 'Clash'
                               AND @SourceReference LIKE 'Clash/%'
                               AND SourceReference = 'ClashGroup/' || substr(@SourceReference, 7))))";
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

        private static long InsertIssueWithOptionalNumber(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue,
            long? preferredIssueNumber)
        {
            return InsertIssueCore(connection, transaction, issue, preferredIssueNumber);
        }

        private static long InsertIssue(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue)
        {
            return InsertIssueCore(connection, transaction, issue, null);
        }

        private static long InsertIssueCore(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Issue issue,
            long? preferredIssueNumber)
        {
            if (issue.IssueNumber != 0)
            {
                throw new InvalidOperationException(
                    "An issue number is assigned only when a new issue is saved.");
            }

            long issueNumber = 0;
            if (preferredIssueNumber.HasValue && preferredIssueNumber.Value > 0)
            {
                using (var existsCmd = connection.CreateCommand())
                {
                    existsCmd.Transaction = transaction;
                    existsCmd.CommandText = "SELECT 1 FROM Issues WHERE IssueNumber = @IssueNumber LIMIT 1;";
                    existsCmd.Parameters.AddWithValue("@IssueNumber", preferredIssueNumber.Value);
                    if (existsCmd.ExecuteScalar() == null)
                    {
                        issueNumber = preferredIssueNumber.Value;
                        using (var advanceCmd = connection.CreateCommand())
                        {
                            advanceCmd.Transaction = transaction;
                            advanceCmd.CommandText =
                                @"UPDATE IssueNumberSequence
                                  SET NextNumber = CASE WHEN NextNumber <= @MinNext THEN @MinNext ELSE NextNumber END
                                  WHERE Id = 1;";
                            advanceCmd.Parameters.AddWithValue("@MinNext", issueNumber + 1);
                            advanceCmd.ExecuteNonQuery();
                        }
                    }
                }
            }

            if (issueNumber <= 0)
            {
                issueNumber = AllocateIssueNumber(connection, transaction);
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"INSERT INTO Issues
                      (Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                       SourceType, SourceReference, ViewpointReference, DueDate, Level, Location, IssueNumber,
                       RootCause, PinX, PinY, PinZ, IssueType, IssueSubtype, StartDate, IsPublished,
                       CoordinateMode, PinMetersX, PinMetersY, PinMetersZ, CameraJson, ElementRefsJson,
                       CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc)
                      VALUES
                      (@Id, @Title, @Description, @Status, @Priority, @Assignee, @CreatedAtUtc, @UpdatedAtUtc,
                       @SourceType, @SourceReference, @ViewpointReference, @DueDate, @Level, @Location,
                       @IssueNumber, @RootCause, @PinX, @PinY, @PinZ, @IssueType, @IssueSubtype, @StartDate, @IsPublished,
                       @CoordinateMode, @PinMetersX, @PinMetersY, @PinMetersZ, @CameraJson, @ElementRefsJson,
                       @CreatedBy, @UpdatedBy, @ClosedBy, @ClosedAtUtc);";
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
            Guid issueId,
            bool required = true)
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
                             IssueType, IssueSubtype, StartDate, IsPublished,
                             CoordinateMode, PinMetersX, PinMetersY, PinMetersZ, CameraJson, ElementRefsJson,
                             CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc
                      FROM Issues
                      WHERE Id = @Id;";
                command.Parameters.AddWithValue("@Id", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        if (!required)
                            return null;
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
                      WHERE " + SourceMatchPredicate() + " LIMIT 1;";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", SourceIdentity.Normalize(sourceType, sourceReference));
                return command.ExecuteScalar() != null;
            }
        }

        private static Issue ReadIssue(
            SQLiteDataReader reader,
            IEnumerable<string> watchers = null,
            IEnumerable<KeyValuePair<Guid, string>> customFieldValues = null)
        {
            var coordMode = CoordinateSystemMode.Shared;
            double? pinMetersX = null;
            double? pinMetersY = null;
            double? pinMetersZ = null;
            IssueCameraPose cameraPose = null;
            IReadOnlyList<IssueElementRef> elementRefs = null;
            string createdBy = string.Empty;
            string updatedBy = string.Empty;
            string closedBy = string.Empty;
            DateTime? closedAtUtc = null;

            if (reader.FieldCount >= 29)
            {
                if (!reader.IsDBNull(23))
                {
                    var modeText = reader.GetString(23);
                    if (Enum.TryParse<CoordinateSystemMode>(modeText, true, out var parsedMode)
                        && Enum.IsDefined(typeof(CoordinateSystemMode), parsedMode))
                    {
                        coordMode = parsedMode;
                    }
                }

                pinMetersX = reader.IsDBNull(24) ? (double?)null : Convert.ToDouble(reader.GetValue(24), CultureInfo.InvariantCulture);
                pinMetersY = reader.IsDBNull(25) ? (double?)null : Convert.ToDouble(reader.GetValue(25), CultureInfo.InvariantCulture);
                pinMetersZ = reader.IsDBNull(26) ? (double?)null : Convert.ToDouble(reader.GetValue(26), CultureInfo.InvariantCulture);
                cameraPose = reader.IsDBNull(27) ? null : SpatialMetadataSerializer.DeserializeCamera(reader.GetString(27));
                elementRefs = reader.IsDBNull(28) ? null : SpatialMetadataSerializer.DeserializeElementRefs(reader.GetString(28));
            }

            if (reader.FieldCount >= 33)
            {
                createdBy = reader.IsDBNull(29) ? string.Empty : reader.GetString(29);
                updatedBy = reader.IsDBNull(30) ? string.Empty : reader.GetString(30);
                closedBy = reader.IsDBNull(31) ? string.Empty : reader.GetString(31);
                if (!reader.IsDBNull(32))
                {
                    var closedText = reader.GetString(32);
                    if (!string.IsNullOrWhiteSpace(closedText))
                    {
                        closedAtUtc = ParseUtc(closedText);
                    }
                }
            }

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
                customFieldValues,
                coordMode,
                pinMetersX,
                pinMetersY,
                pinMetersZ,
                cameraPose,
                elementRefs,
                createdBy,
                updatedBy,
                closedBy,
                closedAtUtc);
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
            IList<IssueHistoryChange> changes, Guid? operationId = null)
        {
            var historyId = operationId ?? Guid.NewGuid();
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
            return BIMIssueManager.AddIn.Presentation.Localization.Loc.ResolveActorName();
        }

        private SQLiteConnection OpenConnection()
        {
            var connection = new SQLiteConnection(_readOnlyConnectionString);
            connection.Open();
            return connection;
        }

        private SQLiteConnection OpenWriteConnection()
        {
            var operation = BeginWrite();
            try
            {
                var connection = new SQLiteConnection(_connectionString);
                connection.Open();
                if (_suppressMutationDepth.Value == 0)
                {
                    _localWriteOccurredInScope = true;
                }
                connection.Disposed += (sender, args) => operation.Dispose();
                return connection;
            }
            catch { operation.Dispose(); throw; }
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
            command.Parameters.AddWithValue("@CoordinateMode", issue.CoordinateMode.ToString());
            command.Parameters.AddWithValue(
                "@PinMetersX",
                issue.HasPinMeters ? (object)issue.PinMetersX.Value : DBNull.Value);
            command.Parameters.AddWithValue(
                "@PinMetersY",
                issue.HasPinMeters ? (object)issue.PinMetersY.Value : DBNull.Value);
            command.Parameters.AddWithValue(
                "@PinMetersZ",
                issue.HasPinMeters ? (object)issue.PinMetersZ.Value : DBNull.Value);
            var cameraJson = SpatialMetadataSerializer.SerializeCamera(issue.CameraPose);
            command.Parameters.AddWithValue(
                "@CameraJson",
                string.IsNullOrEmpty(cameraJson) ? (object)DBNull.Value : cameraJson);
            var elementRefsJson = SpatialMetadataSerializer.SerializeElementRefs(issue.ElementRefs);
            command.Parameters.AddWithValue(
                "@ElementRefsJson",
                string.IsNullOrEmpty(elementRefsJson) ? (object)DBNull.Value : elementRefsJson);
            command.Parameters.AddWithValue("@CreatedBy", issue.CreatedBy ?? string.Empty);
            command.Parameters.AddWithValue("@UpdatedBy", issue.UpdatedBy ?? string.Empty);
            command.Parameters.AddWithValue(
                "@ClosedBy",
                string.IsNullOrWhiteSpace(issue.ClosedBy) ? (object)DBNull.Value : issue.ClosedBy);
            command.Parameters.AddWithValue(
                "@ClosedAtUtc",
                issue.ClosedAtUtc.HasValue ? (object)FormatUtc(issue.ClosedAtUtc.Value) : DBNull.Value);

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

            using var write = BeginWrite();
            var incoming = snapshots.Where(s => s != null).OrderBy(s => s.TestOrder).ToList();
            var existing = GetClashTestSnapshots();
            if (incoming.Count == existing.Count && incoming.Zip(existing, SameClashTestSnapshot).All(matches => matches))
                return;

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
                    foreach (var snap in incoming)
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

        private static bool SameClashTestSnapshot(ClashTestSnapshot left, ClashTestSnapshot right) =>
            left.TestOrder == right.TestOrder && left.TestGuid == right.TestGuid && left.TestName == right.TestName &&
            left.ClashType == right.ClashType && left.ToleranceMm == right.ToleranceMm && left.Priority == right.Priority &&
            left.NewCount == right.NewCount && left.ActiveCount == right.ActiveCount && left.ReviewedCount == right.ReviewedCount &&
            left.ApprovedCount == right.ApprovedCount && left.ResolvedCount == right.ResolvedCount;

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
            IDictionary<Guid, string> afterImageRelativePaths;
            return ReadIssuesFromFileReadOnly(
                databasePath,
                out attachmentRootDirectory,
                out latestCommentsByIssueId,
                out primaryImageRelativePaths,
                out afterImageRelativePaths);
        }

        internal static IList<Issue> ReadIssuesFromFileReadOnly(
            string databasePath,
            out string attachmentRootDirectory,
            out IDictionary<Guid, string> latestCommentsByIssueId,
            out IDictionary<Guid, string> primaryImageRelativePaths,
            out IDictionary<Guid, string> afterImageRelativePaths)
        {
            attachmentRootDirectory = string.Empty;
            latestCommentsByIssueId = new Dictionary<Guid, string>();
            primaryImageRelativePaths = new Dictionary<Guid, string>();
            afterImageRelativePaths = new Dictionary<Guid, string>();

            if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            {
                return new List<Issue>();
            }

            var dbDir = Path.GetDirectoryName(databasePath) ?? string.Empty;
            attachmentRootDirectory = Path.Combine(dbDir, "attachments");

            var issues = new List<Issue>();
            using (var connection = OpenExternalReadOnlyConnection(databasePath))
            {
                var watchersByIssueId = new Dictionary<Guid, List<string>>();
                if (TableExists(connection, "IssueWatchers"))
                {
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = "SELECT IssueId, WatcherName FROM IssueWatchers;";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                Guid iid;
                                if (!reader.IsDBNull(0) && Guid.TryParse(reader.GetString(0), out iid) && !reader.IsDBNull(1))
                                {
                                    var w = reader.GetString(1);
                                    if (!string.IsNullOrWhiteSpace(w))
                                    {
                                        List<string> list;
                                        if (!watchersByIssueId.TryGetValue(iid, out list))
                                        {
                                            list = new List<string>();
                                            watchersByIssueId[iid] = list;
                                        }
                                        list.Add(w.Trim());
                                    }
                                }
                            }
                        }
                    }
                }

                var hasActorColumns = HasColumn(connection, "Issues", "CreatedBy");
                var hasSpatialColumns = hasActorColumns || HasColumn(connection, "Issues", "CoordinateMode");
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = hasActorColumns
                        ? @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                   SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                                   IssueNumber, RootCause, PinX, PinY, PinZ,
                                   IssueType, IssueSubtype, StartDate, IsPublished,
                                   CoordinateMode, PinMetersX, PinMetersY, PinMetersZ, CameraJson, ElementRefsJson,
                                   CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc
                            FROM Issues
                            ORDER BY IssueNumber ASC;"
                        : (hasSpatialColumns
                        ? @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                   SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                                   IssueNumber, RootCause, PinX, PinY, PinZ,
                                   IssueType, IssueSubtype, StartDate, IsPublished,
                                   CoordinateMode, PinMetersX, PinMetersY, PinMetersZ, CameraJson, ElementRefsJson
                            FROM Issues
                            ORDER BY IssueNumber ASC;"
                        : @"SELECT Id, Title, Description, Status, Priority, Assignee, CreatedAtUtc, UpdatedAtUtc,
                                   SourceType, SourceReference, ViewpointReference, DueDate, Level, Location,
                                   IssueNumber, RootCause, PinX, PinY, PinZ,
                                   IssueType, IssueSubtype, StartDate, IsPublished
                            FROM Issues
                            ORDER BY IssueNumber ASC;");
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            Guid iid;
                            List<string> watchers = null;
                            if (!reader.IsDBNull(0) && Guid.TryParse(reader.GetString(0), out iid))
                            {
                                watchersByIssueId.TryGetValue(iid, out watchers);
                            }

                            issues.Add(ReadIssue(reader, watchers));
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
                    var hasImageRole = HasColumn(connection, "IssueImages", "ImageRole");
                    var imagesByIssue = new Dictionary<Guid, List<IssueImage>>();
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = hasImageRole
                            ? @"SELECT Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole
                                FROM IssueImages
                                ORDER BY DisplayOrder ASC, CreatedAtUtc DESC, rowid DESC;"
                            : @"SELECT Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder
                                FROM IssueImages
                                ORDER BY DisplayOrder ASC, CreatedAtUtc DESC, rowid DESC;";
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                Guid imgId;
                                Guid iid;
                                if (!Guid.TryParse(reader.GetString(0), out imgId)
                                    || !Guid.TryParse(reader.GetString(1), out iid))
                                {
                                    continue;
                                }

                                var rel = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                                if (string.IsNullOrWhiteSpace(rel))
                                {
                                    continue;
                                }

                                var createdUtc = reader.IsDBNull(3) ? DateTime.UtcNow : ParseUtc(reader.GetString(3));
                                var orderVal = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture);
                                var roleVal = hasImageRole && !reader.IsDBNull(5)
                                    ? IssueImageRoleHelper.ParseStorageString(reader.GetString(5))
                                    : IssueImageRole.None;

                                List<IssueImage> list;
                                if (!imagesByIssue.TryGetValue(iid, out list))
                                {
                                    list = new List<IssueImage>();
                                    imagesByIssue[iid] = list;
                                }

                                list.Add(new IssueImage(imgId, iid, rel, createdUtc, orderVal, roleVal));
                            }
                        }
                    }

                    foreach (var kvp in imagesByIssue)
                    {
                        IssueImage beforeImg;
                        IssueImage afterImg;
                        IssueImageRoleHelper.ResolveBeforeAfter(kvp.Value, out beforeImg, out afterImg);
                        if (beforeImg != null)
                        {
                            primaryImageRelativePaths[kvp.Key] = beforeImg.RelativePath;
                        }

                        if (afterImg != null)
                        {
                            afterImageRelativePaths[kvp.Key] = afterImg.RelativePath;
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

        private static bool HasColumn(SQLiteConnection connection, string tableName, string columnName)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(" + tableName + ");";
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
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
            if (value.Kind == DateTimeKind.Local)
                value = value.ToUniversalTime();
            else if (value.Kind == DateTimeKind.Unspecified)
                value = DateTime.SpecifyKind(value, DateTimeKind.Utc);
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

            if (result.Kind == DateTimeKind.Local && DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var legacyOffset))
                return legacyOffset.UtcDateTime;
            if (result.Kind != DateTimeKind.Utc)
            {
                throw new InvalidDataException("The database contains a non-UTC timestamp.");
            }

            return result;
        }

        // ---------------- Cloud-Direct Sync State & Outbox (Schema v22/v23) ----------------

        internal void GetCloudSyncState(out string projectId, out string buildingId, out long lastRevision, out DateTime? lastSyncedAtUtc)
        {
            GetCloudSyncState(out projectId, out buildingId, out lastRevision, out _, out lastSyncedAtUtc);
        }

        internal void GetCloudSyncState(
            out string projectId,
            out string buildingId,
            out long lastAppliedRevision,
            out long lastPushedRevision,
            out DateTime? lastSyncedAtUtc)
        {
            projectId = string.Empty;
            buildingId = string.Empty;
            lastAppliedRevision = 0;
            lastPushedRevision = 0;
            lastSyncedAtUtc = null;

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc FROM CloudSyncState WHERE Id = 1 LIMIT 1;";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return;
            projectId = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            buildingId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            lastAppliedRevision = reader.IsDBNull(2) ? 0L : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture);
            lastPushedRevision = reader.IsDBNull(3) ? 0L : Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture);
            if (!reader.IsDBNull(4))
            {
                var stamp = reader.GetString(4);
                if (!string.IsNullOrWhiteSpace(stamp))
                {
                    lastSyncedAtUtc = ParseUtc(stamp);
                }
            }
        }

        internal void SetCloudSyncState(string projectId, string buildingId, long lastRevision, DateTime? lastSyncedAtUtc)
        {
            if (IsReadOnly) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"INSERT INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc)
                      VALUES (1, @ProjectId, @BuildingId, @LastRevision, @LastRevision, @LastSyncedAtUtc)
                      ON CONFLICT(Id) DO UPDATE SET
                          ProjectId = excluded.ProjectId,
                          BuildingId = excluded.BuildingId,
                          LastRevision = excluded.LastRevision,
                          LastPushedRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN MAX(CloudSyncState.LastPushedRevision, excluded.LastRevision)
                              ELSE excluded.LastRevision
                          END,
                          LastSyncedAtUtc = excluded.LastSyncedAtUtc;";
                cmd.Parameters.AddWithValue("@ProjectId", (projectId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@BuildingId", (buildingId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@LastRevision", Math.Max(0L, lastRevision));
                cmd.Parameters.AddWithValue("@LastSyncedAtUtc", lastSyncedAtUtc.HasValue ? (object)FormatUtc(lastSyncedAtUtc.Value) : DBNull.Value);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void SetCloudLastPushedRevision(string projectId, string buildingId, long pushedRevision, DateTime? pushedAtUtc)
        {
            if (IsReadOnly) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                // R03: Never advance LastRevision (LastAppliedRevision) on Push ACK.
                cmd.CommandText =
                    @"INSERT INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc)
                      VALUES (1, @ProjectId, @BuildingId, 0, @LastPushedRevision, @LastSyncedAtUtc)
                      ON CONFLICT(Id) DO UPDATE SET
                          ProjectId = excluded.ProjectId,
                          BuildingId = excluded.BuildingId,
                          LastRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN CloudSyncState.LastRevision
                              ELSE 0
                          END,
                          LastPushedRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN MAX(CloudSyncState.LastPushedRevision, excluded.LastPushedRevision)
                              ELSE excluded.LastPushedRevision
                          END,
                          LastSyncedAtUtc = COALESCE(excluded.LastSyncedAtUtc, CloudSyncState.LastSyncedAtUtc);";
                cmd.Parameters.AddWithValue("@ProjectId", (projectId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@BuildingId", (buildingId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@LastPushedRevision", Math.Max(0L, pushedRevision));
                cmd.Parameters.AddWithValue("@LastSyncedAtUtc", pushedAtUtc.HasValue ? (object)FormatUtc(pushedAtUtc.Value) : DBNull.Value);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal int GetPendingCloudMutationCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingCloudMutations WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingCloudMutations;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<PendingCloudMutation> GetPendingCloudMutations(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            var result = new List<PendingCloudMutation>();
            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = scoped
                ? @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                           ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                    FROM PendingCloudMutations
                    WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                    ORDER BY Seq ASC;"
                : @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                           ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                    FROM PendingCloudMutations
                    ORDER BY Seq ASC;";
            if (scoped)
            {
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var parsed = ReadPendingCloudMutation(reader);
                if (parsed != null) result.Add(parsed);
            }
            return result;
        }

        private static PendingCloudMutation ReadPendingCloudMutation(SQLiteDataReader reader)
        {
            if (!Guid.TryParse(reader.GetString(1), out var mutationId)) return null;
            if (!Guid.TryParse(reader.GetString(4), out var issueId)) return null;
            return new PendingCloudMutation
            {
                Seq = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                MutationId = mutationId,
                ProjectId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                BuildingId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                IssueId = issueId,
                Kind = reader.GetString(5),
                State = reader.IsDBNull(6) ? "Pending" : reader.GetString(6),
                InFlightBatchId = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                MutationVersion = reader.IsDBNull(8) ? 1L : Convert.ToInt64(reader.GetValue(8), CultureInfo.InvariantCulture),
                ChangedFields = DeserializeStringList(reader.IsDBNull(9) ? null : reader.GetString(9)),
                PayloadJson = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                CreatedAtUtc = ParseUtc(reader.GetString(11)),
                AttemptCount = reader.IsDBNull(12) ? 0 : Convert.ToInt32(reader.GetValue(12), CultureInfo.InvariantCulture),
                LastError = reader.IsDBNull(13) ? string.Empty : reader.GetString(13)
            };
        }

        internal IList<PendingCloudMutation> ClaimPendingCloudMutations(string projectId, string buildingId, string batchId, int maxIssues = 0)
        {
            if (IsReadOnly) return new List<PendingCloudMutation>();
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var cleanBatch = (batchId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld) || string.IsNullOrEmpty(cleanBatch))
            {
                return new List<PendingCloudMutation>();
            }

            var claimed = new List<PendingCloudMutation>();
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                // 1. Recover any stale InFlight rows left by an aborted/crashed sync run for this building.
                using (var recover = connection.CreateCommand())
                {
                    recover.Transaction = transaction;
                    recover.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending', InFlightBatchId = NULL
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'InFlight';";
                    recover.Parameters.AddWithValue("@ProjectId", proj);
                    recover.Parameters.AddWithValue("@BuildingId", bld);
                    recover.ExecuteNonQuery();
                }

                // 2. Adopt legacy unscoped rows ONLY when the database has not previously bound to a different building.
                string stateProj = string.Empty, stateBld = string.Empty;
                using (var stateCmd = connection.CreateCommand())
                {
                    stateCmd.Transaction = transaction;
                    stateCmd.CommandText = "SELECT ProjectId, BuildingId FROM CloudSyncState WHERE Id = 1 LIMIT 1;";
                    using var sr = stateCmd.ExecuteReader();
                    if (sr.Read())
                    {
                        stateProj = sr.IsDBNull(0) ? string.Empty : sr.GetString(0);
                        stateBld = sr.IsDBNull(1) ? string.Empty : sr.GetString(1);
                    }
                }

                var canAdoptUnscoped =
                    (string.IsNullOrWhiteSpace(stateProj) && string.IsNullOrWhiteSpace(stateBld))
                    || (string.Equals(stateProj, proj, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(stateBld, bld, StringComparison.OrdinalIgnoreCase));
                if (canAdoptUnscoped)
                {
                    using var adopt = connection.CreateCommand();
                    adopt.Transaction = transaction;
                    adopt.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET ProjectId = @ProjectId, BuildingId = @BuildingId, State = 'Pending', InFlightBatchId = NULL
                          WHERE ProjectId = '' AND BuildingId = '';";
                    adopt.Parameters.AddWithValue("@ProjectId", proj);
                    adopt.Parameters.AddWithValue("@BuildingId", bld);
                    adopt.ExecuteNonQuery();
                }

                // R04: When chunking, cap distinct IssueIds claimed per batch without splitting one issue across batches.
                HashSet<Guid> allowedIssueIds = null;
                if (maxIssues > 0)
                {
                    allowedIssueIds = new HashSet<Guid>();
                    using var capCmd = connection.CreateCommand();
                    capCmd.Transaction = transaction;
                    capCmd.CommandText =
                        @"SELECT IssueId
                          FROM PendingCloudMutations
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending'
                          GROUP BY IssueId
                          ORDER BY MIN(Seq) ASC
                          LIMIT @MaxIssues;";
                    capCmd.Parameters.AddWithValue("@ProjectId", proj);
                    capCmd.Parameters.AddWithValue("@BuildingId", bld);
                    capCmd.Parameters.AddWithValue("@MaxIssues", maxIssues);
                    using var cr = capCmd.ExecuteReader();
                    while (cr.Read())
                    {
                        if (Guid.TryParse(cr.GetString(0), out var gid) && gid != Guid.Empty)
                        {
                            allowedIssueIds.Add(gid);
                        }
                    }

                    if (allowedIssueIds.Count == 0)
                    {
                        transaction.Commit();
                        return claimed;
                    }
                }

                // 3. Read Pending rows for this exact binding and atomically mark them InFlight.
                using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText =
                        @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                                 ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                          FROM PendingCloudMutations
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending'
                          ORDER BY Seq ASC;";
                    select.Parameters.AddWithValue("@ProjectId", proj);
                    select.Parameters.AddWithValue("@BuildingId", bld);
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var parsed = ReadPendingCloudMutation(reader);
                        if (parsed != null && (allowedIssueIds == null || allowedIssueIds.Contains(parsed.IssueId)))
                        {
                            claimed.Add(parsed);
                        }
                    }
                }

                if (claimed.Count > 0)
                {
                    using var mark = connection.CreateCommand();
                    mark.Transaction = transaction;
                    mark.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'InFlight', InFlightBatchId = @BatchId
                          WHERE Seq = @Seq AND State = 'Pending';";
                    mark.Parameters.AddWithValue("@BatchId", cleanBatch);
                    var pSeq = mark.Parameters.AddWithValue("@Seq", 0L);
                    foreach (var row in claimed)
                    {
                        pSeq.Value = row.Seq;
                        mark.ExecuteNonQuery();
                        row.State = "InFlight";
                        row.InFlightBatchId = cleanBatch;
                    }
                }

                transaction.Commit();
            }

            return claimed;
        }

        internal void CompleteInFlightCloudMutations(string batchId, IEnumerable<PendingCloudMutation> claimedRows)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId) || claimedRows == null) return;
            var targets = claimedRows.Where(r => r != null && r.Seq > 0).ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                // R02: Delete ONLY the exact MutationVersion acknowledged for this batch.
                cmd.CommandText =
                    @"DELETE FROM PendingCloudMutations
                      WHERE Seq = @Seq
                        AND State = 'InFlight'
                        AND InFlightBatchId = @BatchId
                        AND MutationVersion = @MutationVersion;";
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                var pVer = cmd.Parameters.AddWithValue("@MutationVersion", 1L);
                foreach (var row in targets)
                {
                    pSeq.Value = row.Seq;
                    pVer.Value = row.MutationVersion;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void ReleaseInFlightCloudMutations(string batchId, string error, bool incrementAttempts)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId)) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                if (incrementAttempts)
                {
                    cmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending',
                              InFlightBatchId = NULL,
                              AttemptCount = AttemptCount + 1,
                              LastError = @Err
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight';";
                    cmd.Parameters.AddWithValue("@Err", (error ?? string.Empty).Trim());
                }
                else
                {
                    cmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending',
                              InFlightBatchId = NULL
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight';";
                }
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void DeleteInFlightCloudMutationsForIssue(string batchId, Guid issueId)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId) || issueId == Guid.Empty) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingCloudMutations
                      WHERE InFlightBatchId = @BatchId
                        AND State = 'InFlight'
                        AND IssueId = @IssueId;";
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        // ---------------- R05: 403 Quarantine & Recovery (Schema v24) ----------------

        internal int QuarantineInFlightCloudMutations(string batchId, IEnumerable<Guid> issueIds, string reason, string scope)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId)) return 0;
            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var cleanBatch = batchId.Trim();
            var cleanReason = (reason ?? string.Empty).Trim();
            var cleanScope = string.IsNullOrWhiteSpace(scope) ? "IssueRbac" : scope.Trim();
            var quarantinedAt = FormatUtc(DateTime.UtcNow);
            var candidates = new List<PendingCloudMutation>();

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText =
                        @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                                 ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                          FROM PendingCloudMutations
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight'
                          ORDER BY Seq ASC;";
                    select.Parameters.AddWithValue("@BatchId", cleanBatch);
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var row = ReadPendingCloudMutation(reader);
                        if (row != null && (filter == null || filter.Contains(row.IssueId)))
                        {
                            candidates.Add(row);
                        }
                    }
                }

                if (candidates.Count == 0)
                {
                    transaction.Commit();
                    return 0;
                }

                using (var ins = connection.CreateCommand())
                {
                    ins.Transaction = transaction;
                    ins.CommandText =
                        @"INSERT INTO QuarantinedCloudMutations
                          (MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope)
                          VALUES (@MutationId, @ProjectId, @BuildingId, @IssueId, @Kind, @ChangedFieldsJson, @PayloadJson, @CreatedAtUtc, @QuarantinedAtUtc, @Reason, @Scope);";
                    var pMutId = ins.Parameters.AddWithValue("@MutationId", string.Empty);
                    var pProj = ins.Parameters.AddWithValue("@ProjectId", string.Empty);
                    var pBld = ins.Parameters.AddWithValue("@BuildingId", string.Empty);
                    var pIss = ins.Parameters.AddWithValue("@IssueId", string.Empty);
                    var pKind = ins.Parameters.AddWithValue("@Kind", string.Empty);
                    var pFields = ins.Parameters.AddWithValue("@ChangedFieldsJson", (object)DBNull.Value);
                    var pPayload = ins.Parameters.AddWithValue("@PayloadJson", (object)DBNull.Value);
                    var pCreated = ins.Parameters.AddWithValue("@CreatedAtUtc", string.Empty);
                    ins.Parameters.AddWithValue("@QuarantinedAtUtc", quarantinedAt);
                    ins.Parameters.AddWithValue("@Reason", string.IsNullOrEmpty(cleanReason) ? (object)DBNull.Value : cleanReason);
                    ins.Parameters.AddWithValue("@Scope", cleanScope);

                    using var del = connection.CreateCommand();
                    del.Transaction = transaction;
                    del.CommandText = "DELETE FROM PendingCloudMutations WHERE Seq = @Seq AND State = 'InFlight' AND InFlightBatchId = @BatchId;";
                    del.Parameters.AddWithValue("@BatchId", cleanBatch);
                    var pDelSeq = del.Parameters.AddWithValue("@Seq", 0L);

                    foreach (var row in candidates)
                    {
                        var cfJson = row.ChangedFields != null && row.ChangedFields.Count > 0
                            ? SerializeStringList(row.ChangedFields)
                            : null;
                        pMutId.Value = row.MutationId.ToString("D");
                        pProj.Value = row.ProjectId ?? string.Empty;
                        pBld.Value = row.BuildingId ?? string.Empty;
                        pIss.Value = row.IssueId.ToString("D");
                        pKind.Value = row.Kind ?? string.Empty;
                        pFields.Value = string.IsNullOrEmpty(cfJson) ? (object)DBNull.Value : cfJson;
                        pPayload.Value = string.IsNullOrEmpty(row.PayloadJson) ? (object)DBNull.Value : row.PayloadJson;
                        pCreated.Value = FormatUtc(row.CreatedAtUtc);
                        ins.ExecuteNonQuery();

                        pDelSeq.Value = row.Seq;
                        del.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }

            return candidates.Count;
        }

        internal int GetQuarantinedCloudMutationCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM QuarantinedCloudMutations WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM QuarantinedCloudMutations;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<QuarantinedCloudMutation> GetQuarantinedCloudMutations(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            var result = new List<QuarantinedCloudMutation>();
            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = scoped
                ? @"SELECT Id, MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope
                    FROM QuarantinedCloudMutations
                    WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                    ORDER BY Id ASC;"
                : @"SELECT Id, MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope
                    FROM QuarantinedCloudMutations
                    ORDER BY Id ASC;";
            if (scoped)
            {
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(1), out var mutId)) continue;
                if (!Guid.TryParse(reader.GetString(4), out var issueId)) continue;
                result.Add(new QuarantinedCloudMutation
                {
                    Id = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                    MutationId = mutId,
                    ProjectId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    BuildingId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    IssueId = issueId,
                    Kind = reader.GetString(5),
                    ChangedFields = DeserializeStringList(reader.IsDBNull(6) ? null : reader.GetString(6)),
                    PayloadJson = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    CreatedAtUtc = ParseUtc(reader.GetString(8)),
                    QuarantinedAtUtc = ParseUtc(reader.GetString(9)),
                    Reason = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                    Scope = reader.IsDBNull(11) ? "IssueRbac" : reader.GetString(11)
                });
            }
            return result;
        }

        internal int RequeueQuarantinedCloudMutations(string projectId, string buildingId, IEnumerable<Guid> issueIds = null)
        {
            if (IsReadOnly) return 0;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return 0;

            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var toRestore = GetQuarantinedCloudMutations(proj, bld)
                .Where(q => filter == null || filter.Contains(q.IssueId))
                .ToList();
            if (toRestore.Count == 0) return 0;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using var del = connection.CreateCommand();
                del.Transaction = transaction;
                del.CommandText = "DELETE FROM QuarantinedCloudMutations WHERE Id = @Id;";
                var pDelId = del.Parameters.AddWithValue("@Id", 0L);

                foreach (var q in toRestore)
                {
                    var cfJson = q.ChangedFields != null && q.ChangedFields.Count > 0
                        ? SerializeStringList(q.ChangedFields)
                        : null;
                    InsertOutboxRow(
                        connection,
                        transaction,
                        q.ProjectId,
                        q.BuildingId,
                        q.IssueId.ToString("D"),
                        q.Kind,
                        cfJson,
                        q.PayloadJson,
                        FormatUtc(q.CreatedAtUtc));

                    pDelId.Value = q.Id;
                    del.ExecuteNonQuery();
                }

                transaction.Commit();
            }

            return toRestore.Count;
        }

        internal int DiscardQuarantinedCloudMutations(string projectId, string buildingId, IEnumerable<Guid> issueIds = null)
        {
            if (IsReadOnly) return 0;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return 0;

            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var targets = GetQuarantinedCloudMutations(proj, bld)
                .Where(q => filter == null || filter.Contains(q.IssueId))
                .ToList();
            if (targets.Count == 0) return 0;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM QuarantinedCloudMutations WHERE Id = @Id;";
                var pId = cmd.Parameters.AddWithValue("@Id", 0L);
                foreach (var t in targets)
                {
                    pId.Value = t.Id;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            return targets.Count;
        }

        // ---------------- R06: Persistent Media Download Retry Queue (Schema v24) ----------------

        internal void UpsertPendingMediaDownload(PendingMediaDownload item)
        {
            if (IsReadOnly || item == null || item.IssueId == Guid.Empty || item.MediaId == Guid.Empty) return;
            var proj = (item.ProjectId ?? string.Empty).Trim();
            var bld = (item.BuildingId ?? string.Empty).Trim();
            var kind = string.Equals(item.Kind, "attachment", StringComparison.OrdinalIgnoreCase) ? "attachment" : "image";
            var nowText = FormatUtc(DateTime.UtcNow);
            var createdText = FormatUtc(item.CreatedAtUtc == default ? DateTime.UtcNow : item.CreatedAtUtc);

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"INSERT INTO PendingMediaDownloads
                      (ProjectId, BuildingId, IssueId, MediaId, Kind, MediaUrl, ImageRole, DisplayOrder, FileName, CreatedAtUtc, AttemptCount, LastError, UpdatedAtUtc)
                      VALUES (@ProjectId, @BuildingId, @IssueId, @MediaId, @Kind, @MediaUrl, @ImageRole, @DisplayOrder, @FileName, @CreatedAtUtc, 1, @LastError, @UpdatedAtUtc)
                      ON CONFLICT(ProjectId, BuildingId, IssueId, MediaId, Kind) DO UPDATE SET
                          MediaUrl = CASE WHEN excluded.MediaUrl <> '' THEN excluded.MediaUrl ELSE PendingMediaDownloads.MediaUrl END,
                          ImageRole = CASE WHEN excluded.ImageRole IS NOT NULL AND excluded.ImageRole <> '' THEN excluded.ImageRole ELSE PendingMediaDownloads.ImageRole END,
                          DisplayOrder = excluded.DisplayOrder,
                          FileName = CASE WHEN excluded.FileName IS NOT NULL AND excluded.FileName <> '' THEN excluded.FileName ELSE PendingMediaDownloads.FileName END,
                          AttemptCount = PendingMediaDownloads.AttemptCount + 1,
                          LastError = excluded.LastError,
                          UpdatedAtUtc = excluded.UpdatedAtUtc;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", item.IssueId.ToString("D"));
                cmd.Parameters.AddWithValue("@MediaId", item.MediaId.ToString("D"));
                cmd.Parameters.AddWithValue("@Kind", kind);
                cmd.Parameters.AddWithValue("@MediaUrl", (item.MediaUrl ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@ImageRole", string.IsNullOrWhiteSpace(item.ImageRole) ? (object)DBNull.Value : item.ImageRole.Trim());
                cmd.Parameters.AddWithValue("@DisplayOrder", item.DisplayOrder);
                cmd.Parameters.AddWithValue("@FileName", string.IsNullOrWhiteSpace(item.FileName) ? (object)DBNull.Value : item.FileName.Trim());
                cmd.Parameters.AddWithValue("@CreatedAtUtc", createdText);
                cmd.Parameters.AddWithValue("@LastError", string.IsNullOrWhiteSpace(item.LastError) ? (object)DBNull.Value : item.LastError.Trim());
                cmd.Parameters.AddWithValue("@UpdatedAtUtc", nowText);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void RemovePendingMediaDownload(string projectId, string buildingId, Guid issueId, Guid mediaId, string kind)
        {
            if (IsReadOnly || issueId == Guid.Empty || mediaId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var cleanKind = string.Equals(kind, "attachment", StringComparison.OrdinalIgnoreCase) ? "attachment" : "image";

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingMediaDownloads
                      WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND IssueId = @IssueId
                        AND MediaId = @MediaId
                        AND Kind = @Kind;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.Parameters.AddWithValue("@MediaId", mediaId.ToString("D"));
                cmd.Parameters.AddWithValue("@Kind", cleanKind);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void RemovePendingMediaDownloadsForIssue(string projectId, string buildingId, Guid issueId)
        {
            if (IsReadOnly || issueId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingMediaDownloads
                      WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND IssueId = @IssueId;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal int GetPendingMediaDownloadCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingMediaDownloads WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingMediaDownloads;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<PendingMediaDownload> GetPendingMediaDownloads(string projectId, string buildingId)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var result = new List<PendingMediaDownload>();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return result;

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                @"SELECT Id, ProjectId, BuildingId, IssueId, MediaId, Kind, MediaUrl, ImageRole, DisplayOrder, FileName, CreatedAtUtc, AttemptCount, LastError, UpdatedAtUtc
                  FROM PendingMediaDownloads
                  WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                  ORDER BY AttemptCount ASC, Id ASC;";
            cmd.Parameters.AddWithValue("@ProjectId", proj);
            cmd.Parameters.AddWithValue("@BuildingId", bld);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(3), out var issueId)) continue;
                if (!Guid.TryParse(reader.GetString(4), out var mediaId)) continue;
                result.Add(new PendingMediaDownload
                {
                    Id = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                    ProjectId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    BuildingId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    IssueId = issueId,
                    MediaId = mediaId,
                    Kind = reader.GetString(5),
                    MediaUrl = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    ImageRole = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    DisplayOrder = reader.IsDBNull(8) ? 0 : Convert.ToInt32(reader.GetValue(8), CultureInfo.InvariantCulture),
                    FileName = reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                    CreatedAtUtc = ParseUtc(reader.GetString(10)),
                    AttemptCount = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader.GetValue(11), CultureInfo.InvariantCulture),
                    LastError = reader.IsDBNull(12) ? string.Empty : reader.GetString(12),
                    UpdatedAtUtc = ParseUtc(reader.GetString(13))
                });
            }
            return result;
        }

        internal void RemovePendingCloudMutations(IEnumerable<long> seqs)
        {
            if (IsReadOnly || seqs == null) return;
            var targets = seqs.Where(s => s > 0).Distinct().ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingCloudMutations WHERE Seq = @Seq;";
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                foreach (var seq in targets)
                {
                    pSeq.Value = seq;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void DeletePendingCloudMutationsForIssue(Guid issueId, string projectId = null, string buildingId = null)
        {
            if (IsReadOnly || issueId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = scoped
                    ? "DELETE FROM PendingCloudMutations WHERE IssueId = @IssueId AND UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId) AND State = 'Pending';"
                    : "DELETE FROM PendingCloudMutations WHERE IssueId = @IssueId AND State = 'Pending';";
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                if (scoped)
                {
                    cmd.Parameters.AddWithValue("@ProjectId", proj);
                    cmd.Parameters.AddWithValue("@BuildingId", bld);
                }
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void IncrementPendingMutationAttempts(IEnumerable<long> seqs, string error)
        {
            if (IsReadOnly || seqs == null) return;
            var targets = seqs.Where(s => s > 0).Distinct().ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "UPDATE PendingCloudMutations SET AttemptCount = AttemptCount + 1, LastError = @Err WHERE Seq = @Seq;";
                cmd.Parameters.AddWithValue("@Err", (error ?? string.Empty).Trim());
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                foreach (var seq in targets)
                {
                    pSeq.Value = seq;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void EnqueueCloudUpsert(Guid issueId, string projectId = null, string buildingId = null)
        {
            if (IsReadOnly || issueId == Guid.Empty || !CloudOutboxEnabled) return;
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Upsert", forceWhenSuppressed: false, projectIdOverride: projectId, buildingIdOverride: buildingId);
            transaction.Commit();
        }

        internal void UpdateIssueFromCloudSnapshot(Issue issue)
        {
            if (issue == null) throw new ArgumentNullException(nameof(issue));
            if (IsReadOnly) return;

            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var previous = GetIssue(connection, transaction, issue.Id, required: false);
            if (previous == null)
            {
                transaction.Commit();
                return;
            }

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
                          IsPublished = @IsPublished,
                          CoordinateMode = @CoordinateMode,
                          PinMetersX = @PinMetersX,
                          PinMetersY = @PinMetersY,
                          PinMetersZ = @PinMetersZ,
                          CameraJson = @CameraJson,
                          ElementRefsJson = @ElementRefsJson,
                          CreatedBy = @CreatedBy,
                          UpdatedBy = @UpdatedBy,
                          ClosedBy = @ClosedBy,
                          ClosedAtUtc = @ClosedAtUtc
                      WHERE Id = @Id;";
                AddIssueParameters(command, issue, false);
                command.ExecuteNonQuery();
            }

            ReplaceWatchers(connection, transaction, issue.Id, issue.Watchers);
            ReplaceCustomFieldValues(connection, transaction, issue.Id, issue.CustomFieldValues);
            transaction.Commit();
        }

        private void EnqueueCloudMutationInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            string kind,
            IEnumerable<string> changedFields = null,
            string payloadJson = null,
            bool forceWhenSuppressed = false,
            string projectIdOverride = null,
            string buildingIdOverride = null)
        {
            if (!CloudOutboxEnabled || issueId == Guid.Empty) return;
            if (!forceWhenSuppressed && _suppressMutationDepth.Value > 0) return;

            var proj = (projectIdOverride ?? CloudOutboxProjectId ?? string.Empty).Trim();
            var bld = (buildingIdOverride ?? CloudOutboxBuildingId ?? string.Empty).Trim();
            var issueKey = issueId.ToString("D");
            var nowText = FormatUtc(DateTime.UtcNow);
            var cleanPayload = payloadJson ?? string.Empty;

            if (kind == "Delete")
            {
                using (var del = connection.CreateCommand())
                {
                    del.Transaction = transaction;
                    del.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending';";
                    del.Parameters.AddWithValue("@IssueId", issueKey);
                    del.Parameters.AddWithValue("@ProjectId", proj);
                    del.Parameters.AddWithValue("@BuildingId", bld);
                    del.ExecuteNonQuery();
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Delete", null, cleanPayload, nowText);
                return;
            }

            if (kind == "Upsert")
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText =
                        @"SELECT 1 FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Upsert'
                            AND State = 'Pending'
                          LIMIT 1;";
                    check.Parameters.AddWithValue("@IssueId", issueKey);
                    check.Parameters.AddWithValue("@ProjectId", proj);
                    check.Parameters.AddWithValue("@BuildingId", bld);
                    if (check.ExecuteScalar() != null) return;
                }

                using (var delPatch = connection.CreateCommand())
                {
                    delPatch.Transaction = transaction;
                    delPatch.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Patch'
                            AND State = 'Pending';";
                    delPatch.Parameters.AddWithValue("@IssueId", issueKey);
                    delPatch.Parameters.AddWithValue("@ProjectId", proj);
                    delPatch.Parameters.AddWithValue("@BuildingId", bld);
                    delPatch.ExecuteNonQuery();
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Upsert", null, cleanPayload, nowText);
                return;
            }

            if (kind == "Patch")
            {
                var normalizedFields = (changedFields ?? Array.Empty<string>())
                    .Where(f => !string.IsNullOrWhiteSpace(f))
                    .Select(f => f.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (normalizedFields.Count == 0) return;

                using (var upsertCheck = connection.CreateCommand())
                {
                    upsertCheck.Transaction = transaction;
                    upsertCheck.CommandText =
                        @"SELECT 1 FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind IN ('Upsert', 'Delete')
                            AND State = 'Pending'
                          LIMIT 1;";
                    upsertCheck.Parameters.AddWithValue("@IssueId", issueKey);
                    upsertCheck.Parameters.AddWithValue("@ProjectId", proj);
                    upsertCheck.Parameters.AddWithValue("@BuildingId", bld);
                    if (upsertCheck.ExecuteScalar() != null) return;
                }

                long existingSeq = 0;
                List<string> mergedFields = null;
                using (var patchCheck = connection.CreateCommand())
                {
                    patchCheck.Transaction = transaction;
                    patchCheck.CommandText =
                        @"SELECT Seq, ChangedFieldsJson FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Patch'
                            AND State = 'Pending'
                          ORDER BY Seq ASC
                          LIMIT 1;";
                    patchCheck.Parameters.AddWithValue("@IssueId", issueKey);
                    patchCheck.Parameters.AddWithValue("@ProjectId", proj);
                    patchCheck.Parameters.AddWithValue("@BuildingId", bld);
                    using var r = patchCheck.ExecuteReader();
                    if (r.Read())
                    {
                        existingSeq = Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture);
                        mergedFields = DeserializeStringList(r.IsDBNull(1) ? null : r.GetString(1));
                    }
                }

                if (existingSeq > 0)
                {
                    foreach (var f in normalizedFields)
                    {
                        if (!mergedFields.Contains(f, StringComparer.OrdinalIgnoreCase))
                        {
                            mergedFields.Add(f);
                        }
                    }

                    using var updateCmd = connection.CreateCommand();
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET ChangedFieldsJson = @Fields,
                              CreatedAtUtc = @Utc,
                              MutationVersion = MutationVersion + 1
                          WHERE Seq = @Seq AND State = 'Pending';";
                    updateCmd.Parameters.AddWithValue("@Fields", SerializeStringList(mergedFields));
                    updateCmd.Parameters.AddWithValue("@Utc", nowText);
                    updateCmd.Parameters.AddWithValue("@Seq", existingSeq);
                    updateCmd.ExecuteNonQuery();
                    return;
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Patch", SerializeStringList(normalizedFields), cleanPayload, nowText);
                return;
            }

            // Comment, Media, MediaDelete: skip if issue itself is marked Delete (Pending).
            using (var delCheck = connection.CreateCommand())
            {
                delCheck.Transaction = transaction;
                delCheck.CommandText =
                    @"SELECT 1 FROM PendingCloudMutations
                      WHERE IssueId = @IssueId
                        AND UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND Kind = 'Delete'
                        AND State = 'Pending'
                      LIMIT 1;";
                delCheck.Parameters.AddWithValue("@IssueId", issueKey);
                delCheck.Parameters.AddWithValue("@ProjectId", proj);
                delCheck.Parameters.AddWithValue("@BuildingId", bld);
                if (delCheck.ExecuteScalar() != null) return;
            }

            if (kind == "MediaDelete" && cleanPayload.IndexOf(':') > 0)
            {
                var rawId = cleanPayload.Substring(cleanPayload.IndexOf(':') + 1);
                if (!string.IsNullOrEmpty(rawId))
                {
                    using var cleanQueuedMedia = connection.CreateCommand();
                    cleanQueuedMedia.Transaction = transaction;
                    cleanQueuedMedia.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Media'
                            AND State = 'Pending'
                            AND PayloadJson = @RawId;";
                    cleanQueuedMedia.Parameters.AddWithValue("@IssueId", issueKey);
                    cleanQueuedMedia.Parameters.AddWithValue("@ProjectId", proj);
                    cleanQueuedMedia.Parameters.AddWithValue("@BuildingId", bld);
                    cleanQueuedMedia.Parameters.AddWithValue("@RawId", rawId);
                    cleanQueuedMedia.ExecuteNonQuery();
                }
            }

            if (kind == "Media" && !string.IsNullOrEmpty(cleanPayload))
            {
                using var dupMedia = connection.CreateCommand();
                dupMedia.Transaction = transaction;
                dupMedia.CommandText =
                    @"SELECT 1 FROM PendingCloudMutations
                      WHERE IssueId = @IssueId
                        AND UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND Kind = 'Media'
                        AND State = 'Pending'
                        AND PayloadJson = @Payload
                      LIMIT 1;";
                dupMedia.Parameters.AddWithValue("@IssueId", issueKey);
                dupMedia.Parameters.AddWithValue("@ProjectId", proj);
                dupMedia.Parameters.AddWithValue("@BuildingId", bld);
                dupMedia.Parameters.AddWithValue("@Payload", cleanPayload);
                if (dupMedia.ExecuteScalar() != null) return;
            }

            InsertOutboxRow(connection, transaction, proj, bld, issueKey, kind, null, cleanPayload, nowText);
        }

        private static void InsertOutboxRow(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            string projectId,
            string buildingId,
            string issueId,
            string kind,
            string changedFieldsJson,
            string payloadJson,
            string createdAtUtc)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText =
                @"INSERT INTO PendingCloudMutations
                  (MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion, ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError)
                  VALUES (@MutationId, @ProjectId, @BuildingId, @IssueId, @Kind, 'Pending', NULL, 1, @ChangedFieldsJson, @PayloadJson, @CreatedAtUtc, 0, NULL);";
            cmd.Parameters.AddWithValue("@MutationId", Guid.NewGuid().ToString("D"));
            cmd.Parameters.AddWithValue("@ProjectId", projectId ?? string.Empty);
            cmd.Parameters.AddWithValue("@BuildingId", buildingId ?? string.Empty);
            cmd.Parameters.AddWithValue("@IssueId", issueId);
            cmd.Parameters.AddWithValue("@Kind", kind);
            cmd.Parameters.AddWithValue("@ChangedFieldsJson", string.IsNullOrEmpty(changedFieldsJson) ? (object)DBNull.Value : changedFieldsJson);
            cmd.Parameters.AddWithValue("@PayloadJson", string.IsNullOrEmpty(payloadJson) ? (object)DBNull.Value : payloadJson);
            cmd.Parameters.AddWithValue("@CreatedAtUtc", createdAtUtc);
            cmd.ExecuteNonQuery();
        }

        // ---------------- R10: Backup Restore / Clone Sync Recovery Reset ----------------

        internal Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryState(bool clearBindingOrigin = false)
        {
            if (IsReadOnly) return new Domain.CloudSyncRecoveryResetResult();
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var result = ResetCloudSyncRecoveryState(connection, transaction, clearBindingOrigin);
                transaction.Commit();
                return result;
            }
        }

        internal static Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryStateOnFile(
            string databasePath,
            bool clearBindingOrigin = false)
        {
            if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            {
                return new Domain.CloudSyncRecoveryResetResult();
            }

            var connStr = new SQLiteConnectionStringBuilder
            {
                DataSource = databasePath,
                Version = 3,
                FailIfMissing = true,
                Pooling = false,
                BusyTimeout = 5000
            }.ToString();

            using var connection = new SQLiteConnection(connStr);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var result = ResetCloudSyncRecoveryState(connection, transaction, clearBindingOrigin);
            transaction.Commit();
            return result;
        }

        internal static Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryState(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            bool clearBindingOrigin)
        {
            var result = new Domain.CloudSyncRecoveryResetResult
            {
                BindingOriginCleared = clearBindingOrigin
            };
            if (connection == null) return result;

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = clearBindingOrigin
                    ? "DELETE FROM CloudSyncState;"
                    : "UPDATE CloudSyncState SET LastRevision = 0, LastPushedRevision = 0, LastSyncedAtUtc = NULL;";
                result.CloudSyncStateReset = cmd.ExecuteNonQuery() > 0;
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingCloudMutations;";
                result.PendingMutationsCleared = cmd.ExecuteNonQuery();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM QuarantinedCloudMutations;";
                result.QuarantinedMutationsCleared = cmd.ExecuteNonQuery();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingMediaDownloads;";
                result.PendingMediaDownloadsCleared = cmd.ExecuteNonQuery();
            }

            return result;
        }

        private static string SerializeStringList(List<string> items)
        {
            var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(List<string>));
            using var ms = new MemoryStream();
            serializer.WriteObject(ms, items ?? new List<string>());
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static List<string> DeserializeStringList(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<string>();
            try
            {
                var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(List<string>));
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
                return (serializer.ReadObject(ms) as List<string>) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }
    }
}
