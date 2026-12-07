using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal sealed class OneDriveAutoSyncCoordinator : IDisposable
    {
        private const int PushDebounceMs = 4000;
        private const int PullWatcherDebounceMs = 1500;
        private const int PullPollIntervalMs = 15000;
        private const int PullInitialDelayMs = 2000;

        private readonly IssueDatabase _database;
        private readonly IssueSyncService _syncService;
        private readonly OneDriveSyncBinding _binding;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly Action<OneDriveSyncBinding> _persistBinding;
        private readonly object _syncGate = new object();
        private readonly HashSet<string> _processedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private FileSystemWatcher _watcher;
        private Timer _pushDebounceTimer;
        private Timer _pullWatcherDebounceTimer;
        private Timer _pullPollTimer;
        private long _localMutationSeq;
        private long _pushedMutationSeq;
        private volatile bool _disposed;
        private ChannelSyncSnapshot _snapshot;

        internal bool HasPendingPushSequence => Interlocked.Read(ref _localMutationSeq) > Interlocked.Read(ref _pushedMutationSeq);

        private static void AdvanceSequenceToAtLeast(ref long target, long minValue)
        {
            while (true)
            {
                var current = Interlocked.Read(ref target);
                if (current >= minValue)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref target, minValue, current) == current)
                {
                    return;
                }
            }
        }

        public event EventHandler<ChannelSyncSnapshot> StatusChanged;
        public event EventHandler<ChannelSyncRunResult> RemoteChangesApplied;

        public OneDriveSyncBinding Binding => _binding;

        public ChannelSyncSnapshot CurrentSnapshot
        {
            get
            {
                lock (_syncGate)
                {
                    return new ChannelSyncSnapshot
                    {
                        Status = _snapshot.Status,
                        LastSyncedAtUtc = _snapshot.LastSyncedAtUtc,
                        SummaryText = _snapshot.SummaryText,
                        LastError = _snapshot.LastError,
                        PendingConflictFiles = _snapshot.PendingConflictFiles.ToList()
                    };
                }
            }
        }

        public OneDriveAutoSyncCoordinator(
            IssueDatabase database,
            IssueSyncService syncService,
            OneDriveSyncBinding binding,
            string modelKey,
            string modelDisplayName,
            Action<OneDriveSyncBinding> persistBinding,
            bool enableBackgroundTimers = true)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _binding = (binding ?? throw new ArgumentNullException(nameof(binding))).Clone();
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _persistBinding = persistBinding;

            _snapshot = new ChannelSyncSnapshot
            {
                Status = _binding.AutoSyncEnabled ? ChannelAutoSyncStatus.Synced : ChannelAutoSyncStatus.Disabled
            };

            _database.LocalDataMutated += OnLocalDataMutated;

            if (enableBackgroundTimers && _binding.AutoSyncEnabled)
            {
                var hasUnpushed = HasPendingLocalChanges();
                if (hasUnpushed)
                {
                    Interlocked.Increment(ref _localMutationSeq);
                }

                _pushDebounceTimer = new Timer(
                    _ => TryBackgroundPush(),
                    null,
                    hasUnpushed ? PullInitialDelayMs : Timeout.Infinite,
                    Timeout.Infinite);
                _pullWatcherDebounceTimer = new Timer(_ => TryBackgroundPull(), null, Timeout.Infinite, Timeout.Infinite);
                _pullPollTimer = new Timer(_ => TryBackgroundPull(), null, PullInitialDelayMs, PullPollIntervalMs);
                StartFileWatcher();
            }
        }

        internal bool HasPendingLocalChanges()
        {
            if (_disposed || _database.IsReadOnly)
            {
                return false;
            }

            try
            {
                var all = _database.GetAll();
                if (!_binding.LastPushWatermarkUtc.HasValue)
                {
                    if (all.Any(i => i.IsPublished))
                    {
                        return true;
                    }
                }
                else
                {
                    var wm = _binding.LastPushWatermarkUtc.Value;
                    if (all.Any(i => i.IsPublished && i.UpdatedAtUtc > wm))
                    {
                        return true;
                    }
                }

                var modelId = _database.Owner?.ModelId.ToString("D") ?? string.Empty;
                var dbId = _database.Owner?.DatabaseId.ToString("D") ?? string.Empty;
                var tombstones = _database.GetDeletedIssueTombstones(_binding.LastPushWatermarkUtc);
                return tombstones.Any(t => t != null && t.OriginDatabase == dbId && t.OriginModel == modelId) ||
                    _syncService.FindLocallyHiddenIssues(all, _binding.LastPushWatermarkUtc).Count > 0;
            }
            catch
            {
                return false;
            }
        }

        public ChannelSyncRunResult SyncNow(bool forceFullBaselinePush = false)
        {
            var pullResult = PullPendingNow();
            if (!forceFullBaselinePush && !string.IsNullOrWhiteSpace(pullResult.ErrorMessage))
            {
                return pullResult;
            }

            if (PushPendingNow(forceFullBaselinePush))
            {
                pullResult.PushedDelta = true;
            }
            else if (string.IsNullOrWhiteSpace(pullResult.ErrorMessage))
            {
                var snap = CurrentSnapshot;
                if (!string.IsNullOrWhiteSpace(snap.LastError))
                {
                    pullResult.ErrorMessage = snap.LastError;
                }
            }

            return pullResult;
        }

        public ChannelSyncRunResult PullPendingNow()
        {
            var runResult = new ChannelSyncRunResult();
            var raiseRemote = false;

            lock (_syncGate)
            {
                if (_disposed)
                {
                    return runResult;
                }

                if (!Directory.Exists(_binding.FolderPath))
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Offline, null, null, Array.Empty<string>());
                    runResult.ErrorMessage = "OneDrive sync folder is currently unreachable.";
                    return runResult;
                }

                if (_database.IsReadOnly)
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Error, null, "Database is read-only.", Array.Empty<string>());
                    runResult.ErrorMessage = _database.ReadOnlyReason;
                    return runResult;
                }

                UpdateSnapshotLocked(ChannelAutoSyncStatus.Syncing, null, null, _snapshot.PendingConflictFiles);
                var pullStartedUtc = DateTime.UtcNow;
                var hadUnpushedLocalBeforePull = HasPendingLocalChanges();

                try
                {
                    try { TeamDirectoryService.SyncWithChannelFolder(_binding.FolderPath); }
                    catch { }

                    string lastPackageError = null;
                    var packageFiles = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(_binding.FolderPath);
                    foreach (var file in packageFiles)
                    {
                        if (_disposed)
                        {
                            return runResult;
                        }

                        if (_processedFiles.Contains(file))
                        {
                            continue;
                        }

                        if (!TryCanOpenRead(file))
                        {
                            continue;
                        }

                        try
                        {
                            var applyResult = _syncService.TryAutoApplyChannelPackage(
                                file,
                                _modelKey,
                                _modelDisplayName,
                                _binding.ChannelId,
                                _binding.LastPushWatermarkUtc);

                            switch (applyResult.Status)
                            {
                                case ChannelPackageApplyStatus.SkippedOwnPackage:
                                case ChannelPackageApplyStatus.AlreadyApplied:
                                    _processedFiles.Add(file);
                                    break;

                                case ChannelPackageApplyStatus.WrongChannel:
                                    _processedFiles.Add(file);
                                    break;

                                case ChannelPackageApplyStatus.ConflictDeferred:
                                    runResult.ConflictsDeferred += applyResult.ConflictCount;
                                    runResult.PendingConflictFiles.Add(file);
                                    if (applyResult.MergeResult != null)
                                    {
                                        var partialChanges = applyResult.MergeResult.AddedCount
                                            + applyResult.MergeResult.UpdatedCount
                                            + applyResult.MergeResult.DeletedCount
                                            + applyResult.MergeResult.CommentsAppended
                                            + applyResult.MergeResult.ImagesAdded
                                            + applyResult.MergeResult.AttachmentsAdded;
                                        if (partialChanges > 0)
                                        {
                                            runResult.PackagesApplied++;
                                            AccumulateMergeResult(runResult, applyResult.MergeResult);
                                        }
                                    }
                                    break;

                                case ChannelPackageApplyStatus.Applied:
                                    _processedFiles.Add(file);
                                    runResult.PackagesApplied++;
                                    if (applyResult.MergeResult != null)
                                    {
                                        AccumulateMergeResult(runResult, applyResult.MergeResult);
                                    }
                                    break;
                            }
                        }
                        catch (IOException)
                        {
                            // OneDrive client may still be downloading or finalizing this package.
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                        catch (Exception ex)
                        {
                            // Isolate per-package errors so one corrupt/invalid package never blocks newer packages.
                            lastPackageError = ex.Message;
                        }
                    }

                    if (runResult.PackagesApplied > 0 && !HasPendingPushSequence && !hadUnpushedLocalBeforePull)
                    {
                        if (!_binding.LastPushWatermarkUtc.HasValue || pullStartedUtc > _binding.LastPushWatermarkUtc.Value)
                        {
                            _binding.LastPushWatermarkUtc = pullStartedUtc;
                            PersistBindingSafe();
                        }
                    }

                    raiseRemote = runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                        + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0;

                    if (!string.IsNullOrWhiteSpace(lastPackageError))
                    {
                        runResult.ErrorMessage = lastPackageError;
                    }

                    var status = runResult.PendingConflictFiles.Count > 0
                        ? ChannelAutoSyncStatus.Conflict
                        : (!string.IsNullOrWhiteSpace(lastPackageError)
                            ? ChannelAutoSyncStatus.Error
                            : (_binding.AutoSyncEnabled ? ChannelAutoSyncStatus.Synced : ChannelAutoSyncStatus.Disabled));

                    UpdateSnapshotLocked(status, DateTime.UtcNow, lastPackageError, runResult.PendingConflictFiles);
                }
                catch (Exception ex)
                {
                    runResult.ErrorMessage = ex.Message;
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Error, null, ex.Message, runResult.PendingConflictFiles);
                }
            }

            if (raiseRemote)
            {
                try { RemoteChangesApplied?.Invoke(this, runResult); }
                catch { }
            }

            return runResult;
        }

        internal int CompactChannel()
        {
            lock (_syncGate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(OneDriveAutoSyncCoordinator));
                var pull = PullPendingNow();
                if (!string.IsNullOrWhiteSpace(pull.ErrorMessage))
                    throw new IOException(pull.ErrorMessage);
                if (pull.PendingConflictFiles.Count > 0)
                    throw new InvalidOperationException("Resolve pending sync conflicts before compacting the channel.");
                var remaining = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(_binding.FolderPath);
                if (remaining.Any(path => !_processedFiles.Contains(path)))
                    throw new IOException("OneDrive is still downloading sync packages. Try compaction again after they are available.");

                return OneDriveSyncChannelStore.CompactProcessedPackages(_binding.FolderPath, _syncService,
                    _modelDisplayName, _modelKey, _binding.ChannelId, _binding.CoordinateMode, _processedFiles);
            }
        }

        private static void AccumulateMergeResult(ChannelSyncRunResult runResult, SyncMergeResult mergeResult)
        {
            runResult.AddedCount += mergeResult.AddedCount;
            runResult.UpdatedCount += mergeResult.UpdatedCount;
            runResult.DeletedCount += mergeResult.DeletedCount;
            runResult.CommentsAppended += mergeResult.CommentsAppended;
            runResult.ImagesAdded += mergeResult.ImagesAdded;
            runResult.AttachmentsAdded += mergeResult.AttachmentsAdded;
            foreach (var highlight in mergeResult.ActorHighlights)
            {
                if (runResult.ActorHighlights.Count < 4
                    && !string.IsNullOrWhiteSpace(highlight)
                    && !runResult.ActorHighlights.Contains(highlight))
                {
                    runResult.ActorHighlights.Add(highlight);
                }
            }
        }

        public bool PushPendingNow(bool forceFullBaseline = false)
        {
            lock (_syncGate)
            {
                if (_disposed || _database.IsReadOnly)
                {
                    return false;
                }

                if (!Directory.Exists(_binding.FolderPath))
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Offline, null, null, _snapshot.PendingConflictFiles);
                    return false;
                }

                try
                {
                    try { TeamDirectoryService.SyncWithChannelFolder(_binding.FolderPath); }
                    catch { }

                    var pushSeqSnapshot = Interlocked.Read(ref _localMutationSeq);
                    var scope = forceFullBaseline ? SyncExportScope.AllPublished : SyncExportScope.IncrementalDelta;
                    var sinceUtc = forceFullBaseline ? (DateTime?)null : _binding.LastPushWatermarkUtc;
                    var preview = _syncService.BuildExportManifest(
                        scope,
                        null,
                        sinceUtc,
                        false,
                        false,
                        true,
                        _modelDisplayName,
                        _modelKey,
                        _binding.ChannelId,
                        _binding.CoordinateMode);

                    if (preview.Issues.Count == 0 && preview.Tombstones.Count == 0 && preview.HiddenIssues.Count == 0)
                    {
                        AdvanceSequenceToAtLeast(ref _pushedMutationSeq, pushSeqSnapshot);
                        UpdateSnapshotLocked(
                            _snapshot.PendingConflictFiles.Count > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced,
                            DateTime.UtcNow,
                            null,
                            _snapshot.PendingConflictFiles);
                        return false;
                    }

                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Syncing, null, null, _snapshot.PendingConflictFiles);
                    var outputPath = OneDriveSyncChannelStore.BuildDeltaPackagePath(
                        _binding.FolderPath,
                        Environment.UserName,
                        preview.PackageId,
                        DateTime.UtcNow);

                    var exported = _syncService.ExportPackage(
                        outputPath,
                        scope,
                        null,
                        sinceUtc,
                        true,
                        true,
                        true,
                        _modelDisplayName,
                        _modelKey,
                        _binding.ChannelId,
                        _binding.CoordinateMode);

                    _processedFiles.Add(outputPath);
                    var nextWatermark = exported.CreatedAtUtc;
                    foreach (var rec in exported.Issues)
                    {
                        if (rec?.Issue != null && rec.Issue.UpdatedAtUtc > nextWatermark)
                        {
                            nextWatermark = rec.Issue.UpdatedAtUtc;
                        }
                    }

                    _binding.LastPushWatermarkUtc = nextWatermark;
                    AdvanceSequenceToAtLeast(ref _pushedMutationSeq, pushSeqSnapshot);
                    PersistBindingSafe();
                    if (HasPendingPushSequence && _binding.AutoSyncEnabled && !_disposed)
                    {
                        try
                        {
                            _pushDebounceTimer?.Change(PushDebounceMs, Timeout.Infinite);
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }

                    UpdateSnapshotLocked(
                        _snapshot.PendingConflictFiles.Count > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced,
                        DateTime.UtcNow,
                        null,
                        _snapshot.PendingConflictFiles);
                    return true;
                }
                catch (IOException ex)
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Offline, null, ex.Message, _snapshot.PendingConflictFiles);
                    return false;
                }
                catch (UnauthorizedAccessException ex)
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Error, null, ex.Message, _snapshot.PendingConflictFiles);
                    return false;
                }
                catch (Exception ex)
                {
                    UpdateSnapshotLocked(ChannelAutoSyncStatus.Error, null, ex.Message, _snapshot.PendingConflictFiles);
                    return false;
                }
            }
        }

        public void MarkLocalDirtyAndSchedulePush()
        {
            if (_disposed)
            {
                return;
            }

            Interlocked.Increment(ref _localMutationSeq);
            if (!_binding.AutoSyncEnabled)
                return;
            try
            {
                _pushDebounceTimer?.Change(PushDebounceMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void OnLocalDataMutated(object sender, EventArgs e)
        {
            MarkLocalDirtyAndSchedulePush();
        }

        private void StartFileWatcher()
        {
            try
            {
                var packagesDir = Path.Combine(_binding.FolderPath, OneDriveSyncChannelStore.PackagesDirectoryName);
                if (!Directory.Exists(packagesDir))
                {
                    return;
                }

                _watcher = new FileSystemWatcher(packagesDir, "*.bimsync")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true
                };
                _watcher.Created += OnPackageFileEvent;
                _watcher.Changed += OnPackageFileEvent;
                _watcher.Renamed += OnPackageFileEvent;
            }
            catch
            {
                DisposeWatcher();
            }
        }

        private void OnPackageFileEvent(object sender, FileSystemEventArgs e)
        {
            if (_disposed || !_binding.AutoSyncEnabled)
            {
                return;
            }

            try
            {
                _pullWatcherDebounceTimer?.Change(PullWatcherDebounceMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void TryBackgroundPull()
        {
            if (_disposed || !_binding.AutoSyncEnabled)
            {
                return;
            }

            try
            {
                PullPendingNow();
            }
            catch
            {
            }

            if (HasPendingPushSequence && !_disposed && _binding.AutoSyncEnabled)
            {
                TryBackgroundPush();
            }
        }

        private void TryBackgroundPush()
        {
            if (_disposed || !_binding.AutoSyncEnabled || !HasPendingPushSequence)
            {
                return;
            }

            try
            {
                PushPendingNow(false);
            }
            catch
            {
            }
        }

        private void PersistBindingSafe()
        {
            try
            {
                _persistBinding?.Invoke(_binding.Clone());
            }
            catch
            {
            }
        }

        private void UpdateSnapshotLocked(
            ChannelAutoSyncStatus status,
            DateTime? syncedAtUtc,
            string error,
            IEnumerable<string> conflictFiles)
        {
            _snapshot = new ChannelSyncSnapshot
            {
                Status = status,
                LastSyncedAtUtc = syncedAtUtc ?? _snapshot?.LastSyncedAtUtc,
                LastError = error ?? string.Empty,
                PendingConflictFiles = (conflictFiles ?? Array.Empty<string>()).ToList()
            };

            var copy = new ChannelSyncSnapshot
            {
                Status = _snapshot.Status,
                LastSyncedAtUtc = _snapshot.LastSyncedAtUtc,
                LastError = _snapshot.LastError,
                PendingConflictFiles = _snapshot.PendingConflictFiles.ToList()
            };

            try { StatusChanged?.Invoke(this, copy); }
            catch { }
        }

        private static bool TryCanOpenRead(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    return stream.Length > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private void DisposeWatcher()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Created -= OnPackageFileEvent;
                _watcher.Changed -= OnPackageFileEvent;
                _watcher.Renamed -= OnPackageFileEvent;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            lock (_syncGate)
            {
                _database.LocalDataMutated -= OnLocalDataMutated;
                StatusChanged = null;
                RemoteChangesApplied = null;
                try { DisposeWatcher(); } catch (IOException) { }
                _pushDebounceTimer?.Dispose();
                _pushDebounceTimer = null;
                _pullWatcherDebounceTimer?.Dispose();
                _pullWatcherDebounceTimer = null;
                _pullPollTimer?.Dispose();
                _pullPollTimer = null;
            }
        }
    }
}
