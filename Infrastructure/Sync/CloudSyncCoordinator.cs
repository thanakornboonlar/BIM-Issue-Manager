using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal sealed class CloudSyncCoordinator : IDisposable
    {
        private const int PushDebounceMs = 4000;
        private const int PullPollIntervalMs = 15000;

        private readonly IssueDatabase _database;
        private readonly IssueSyncService _syncService;
        private readonly CloudSyncBinding _binding;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly Action<CloudSyncBinding> _persistBinding;
        private readonly object _syncGate = new object();
        private readonly System.Threading.Timer _pushDebounceTimer;
        private readonly System.Threading.Timer _pullPollTimer;

        private ChannelSyncSnapshot _currentSnapshot = new ChannelSyncSnapshot();
        private int _syncInFlight;
        private int _pendingLocalChanges;
        private bool _disposed;

        public event EventHandler<ChannelSyncSnapshot> StatusChanged;
        public event EventHandler<ChannelSyncRunResult> RemoteChangesApplied;

        public CloudSyncBinding Binding => _binding;

        public ChannelSyncSnapshot CurrentSnapshot
        {
            get
            {
                lock (_syncGate)
                {
                    return new ChannelSyncSnapshot
                    {
                        Status = _currentSnapshot.Status,
                        LastSyncedAtUtc = _currentSnapshot.LastSyncedAtUtc,
                        SummaryText = _currentSnapshot.SummaryText,
                        LastError = _currentSnapshot.LastError
                    };
                }
            }
        }

        public CloudSyncCoordinator(
            IssueDatabase database,
            IssueSyncService syncService,
            CloudSyncBinding binding,
            string modelKey,
            string modelDisplayName,
            Action<CloudSyncBinding> persistBinding = null,
            bool enableBackgroundTimers = true)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _binding = (binding ?? throw new ArgumentNullException(nameof(binding))).Clone();
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _persistBinding = persistBinding;

            if (!_binding.LastPushWatermarkUtc.HasValue)
            {
                _pendingLocalChanges = 1;
            }

            _database.LocalDataMutated += OnLocalDataMutated;

            if (enableBackgroundTimers && _binding.AutoSyncEnabled)
            {
                _pushDebounceTimer = new System.Threading.Timer(OnPushDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
                _pullPollTimer = new System.Threading.Timer(OnPullPollElapsed, null, 2500, PullPollIntervalMs);
                PublishSnapshot(ChannelAutoSyncStatus.Synced, null, string.Empty);
            }
            else
            {
                PublishSnapshot(
                    _binding.AutoSyncEnabled ? ChannelAutoSyncStatus.Synced : ChannelAutoSyncStatus.Disabled,
                    null,
                    string.Empty);
            }
        }

        public bool HasPendingLocalChanges => Interlocked.CompareExchange(ref _pendingLocalChanges, 0, 0) != 0;

        public void MarkLocalDirtyAndSchedulePush()
        {
            if (_disposed || _database.IsReadOnly)
            {
                return;
            }

            Interlocked.Exchange(ref _pendingLocalChanges, 1);
            if (_binding.AutoSyncEnabled && _pushDebounceTimer != null)
            {
                try
                {
                    _pushDebounceTimer.Change(PushDebounceMs, Timeout.Infinite);
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        public ChannelSyncRunResult SyncNow(bool forceFullPush = false)
        {
            if (_disposed)
            {
                return new ChannelSyncRunResult();
            }

            if (Interlocked.CompareExchange(ref _syncInFlight, 1, 0) != 0)
            {
                return new ChannelSyncRunResult();
            }

            try
            {
                return ExecuteSyncInternal(forceFullPush);
            }
            finally
            {
                Interlocked.Exchange(ref _syncInFlight, 0);
            }
        }

        private ChannelSyncRunResult ExecuteSyncInternal(bool forceFullPush)
        {
            var runResult = new ChannelSyncRunResult();
            if (string.IsNullOrWhiteSpace(_binding.ApiBaseUrl)
                || string.IsNullOrWhiteSpace(_binding.ProjectId)
                || string.IsNullOrWhiteSpace(_binding.BuildingId)
                || string.IsNullOrWhiteSpace(_binding.Token))
            {
                var err = "Cloud Sync binding is incomplete.";
                PublishSnapshot(ChannelAutoSyncStatus.Error, _binding.LastPushWatermarkUtc, err);
                runResult.ErrorMessage = err;
                return runResult;
            }

            PublishSnapshot(ChannelAutoSyncStatus.Syncing, _binding.LastPushWatermarkUtc, string.Empty);

            try
            {
                var bindingUpdated = false;

                // 1. Pull pending packages from Web Portal / Modeler
                var pullResp = CloudSyncClient.PullPackages(_binding, _binding.LastPullWatermarkUtc);
                DateTime? newestPullUtc = _binding.LastPullWatermarkUtc;

                foreach (var pkg in pullResp.Packages ?? new List<CloudPullPackageDto>())
                {
                    if (pkg == null
                        || (string.IsNullOrWhiteSpace(pkg.DownloadUrl) && string.IsNullOrWhiteSpace(pkg.PackageBase64)))
                    {
                        continue;
                    }

                    byte[] bytes;
                    try
                    {
                        // Download from R2 presigned URL (network/HTTP failures throw to outer catch so watermark isn't advanced)
                        bytes = CloudSyncClient.ResolvePackageBytes(pkg);
                    }
                    catch (FormatException)
                    {
                        continue;
                    }

                    if (bytes == null || bytes.Length == 0)
                    {
                        continue;
                    }

                    if (DateTime.TryParse(pkg.CreatedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var createdUtc))
                    {
                        var utc = createdUtc.Kind == DateTimeKind.Utc ? createdUtc : createdUtc.ToUniversalTime();
                        if (!newestPullUtc.HasValue || utc > newestPullUtc.Value)
                        {
                            newestPullUtc = utc;
                        }
                    }

                    var tempPkg = Path.Combine(
                        Path.GetTempPath(),
                        "BIMCloudPull_" + Guid.NewGuid().ToString("N") + ".bimsync");
                    SyncPackageAnalysis analysis = null;
                    try
                    {
                        File.WriteAllBytes(tempPkg, bytes);
                        analysis = _syncService.AnalyzePackage(
                            tempPkg,
                            _modelKey,
                            _modelDisplayName,
                            null,
                            _binding.LastPullWatermarkUtc);
                        analysis.CrossModelApproved = true;

                        if (_database.TryGetSyncPackageDigest(analysis.Manifest.PackageId, out var existingDigest)
                            && string.Equals(existingDigest, analysis.ContentDigest, StringComparison.Ordinal)
                            && _database.HasCompletedSyncImport(analysis.Manifest.PackageId))
                        {
                            continue;
                        }

                        var actionableCount = analysis.Items.Count(item =>
                            item.Included && item.Decision != SyncResolutionDecision.Skip);
                        var conflictCount = analysis.Items.Count(item =>
                            item.Kind == SyncItemActionKind.Conflict);
                        if (actionableCount > 0)
                        {
                            var mergeResult = _syncService.ApplyMerge(analysis, isPartialAutoApply: conflictCount > 0);
                            runResult.PackagesApplied++;
                            runResult.AddedCount += mergeResult.AddedCount;
                            runResult.UpdatedCount += mergeResult.UpdatedCount;
                            runResult.DeletedCount += mergeResult.DeletedCount;
                            runResult.CommentsAppended += mergeResult.CommentsAppended;
                            runResult.ImagesAdded += mergeResult.ImagesAdded;
                            runResult.AttachmentsAdded += mergeResult.AttachmentsAdded;
                            foreach (var actor in mergeResult.ActorHighlights)
                            {
                                if (!runResult.ActorHighlights.Contains(actor, StringComparer.OrdinalIgnoreCase))
                                {
                                    runResult.ActorHighlights.Add(actor);
                                }
                            }
                        }

                        runResult.ConflictsDeferred += conflictCount;
                    }
                    catch
                    {
                        // Skip malformed package safely so healthy queue continues
                    }
                    finally
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                        TryDeleteFile(tempPkg);
                    }
                }

                if (DateTime.TryParse(pullResp.ServerTimeUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var srvUtc))
                {
                    var u = srvUtc.Kind == DateTimeKind.Utc ? srvUtc : srvUtc.ToUniversalTime();
                    if (!newestPullUtc.HasValue || u > newestPullUtc.Value)
                    {
                        newestPullUtc = u;
                    }
                }

                if (newestPullUtc.HasValue && (!_binding.LastPullWatermarkUtc.HasValue || newestPullUtc.Value > _binding.LastPullWatermarkUtc.Value))
                {
                    _binding.LastPullWatermarkUtc = newestPullUtc;
                    bindingUpdated = true;
                }

                // 2. Push local Navisworks delta (or full initial sync) if needed
                var shouldPush = !_database.IsReadOnly
                    && (forceFullPush || HasPendingLocalChanges || !_binding.LastPushWatermarkUtc.HasValue);
                if (shouldPush)
                {
                    var useFull = forceFullPush || !_binding.LastPushWatermarkUtc.HasValue;
                    var since = useFull ? (DateTime?)null : _binding.LastPushWatermarkUtc;
                    var scope = useFull ? SyncExportScope.AllPublished : SyncExportScope.IncrementalDelta;

                    var tempPush = Path.Combine(
                        Path.GetTempPath(),
                        "BIMCloudPush_" + Guid.NewGuid().ToString("N") + ".bimsync");
                    try
                    {
                        var manifest = _syncService.ExportPackage(
                            tempPush,
                            scope,
                            null,
                            since,
                            includeImages: true,
                            includeAttachments: true,
                            includeTombstones: true,
                            modelDisplayName: _modelDisplayName,
                            modelKey: _modelKey,
                            channelId: null,
                            coordinateMode: CoordinateSystemMode.Shared);

                        var hasPayload = forceFullPush
                            || !_binding.LastPushWatermarkUtc.HasValue
                            || manifest.Issues.Count > 0
                            || manifest.Tombstones.Count > 0;

                        if (hasPayload)
                        {
                            var afterCount = manifest.Issues.Sum(rec => rec.Images.Count(img =>
                                string.Equals(img.ImageRole, "After", StringComparison.OrdinalIgnoreCase)));
                            var actor = Loc.ResolveActorName();
                            var summary = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} issue(s) synced from Navisworks ({1})",
                                manifest.Issues.Count,
                                actor);

                            CloudSyncClient.PushPackage(
                                _binding,
                                tempPush,
                                _modelDisplayName,
                                actor,
                                manifest.Issues.Count,
                                afterCount,
                                summary,
                                manifest.PackageId.ToString("D"));
                            runResult.PushedDelta = true;
                        }

                        _binding.LastPushWatermarkUtc = manifest.CreatedAtUtc;
                        Interlocked.Exchange(ref _pendingLocalChanges, 0);
                        bindingUpdated = true;
                    }
                    finally
                    {
                        TryDeleteFile(tempPush);
                    }
                }

                if (bindingUpdated)
                {
                    _persistBinding?.Invoke(_binding.Clone());
                }

                var finalStatus = !_binding.AutoSyncEnabled
                    ? ChannelAutoSyncStatus.Disabled
                    : (runResult.ConflictsDeferred > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced);
                PublishSnapshot(finalStatus, DateTime.UtcNow, string.Empty);

                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                    + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0)
                {
                    RemoteChangesApplied?.Invoke(this, runResult);
                }

                return runResult;
            }
            catch (Exception ex)
            {
                runResult.ErrorMessage = ex.Message;
                PublishSnapshot(ChannelAutoSyncStatus.Offline, _binding.LastPushWatermarkUtc, ex.Message);
                return runResult;
            }
        }

        private void OnLocalDataMutated(object sender, EventArgs e)
        {
            MarkLocalDirtyAndSchedulePush();
        }

        private void OnPushDebounceElapsed(object state)
        {
            if (_disposed || !_binding.AutoSyncEnabled)
            {
                return;
            }

            SyncNow(false);
        }

        private void OnPullPollElapsed(object state)
        {
            if (_disposed || !_binding.AutoSyncEnabled)
            {
                return;
            }

            SyncNow(false);
        }

        private void PublishSnapshot(ChannelAutoSyncStatus status, DateTime? lastSyncedAtUtc, string errorText)
        {
            ChannelSyncSnapshot snapshot;
            lock (_syncGate)
            {
                _currentSnapshot = new ChannelSyncSnapshot
                {
                    Status = status,
                    LastSyncedAtUtc = lastSyncedAtUtc ?? _currentSnapshot.LastSyncedAtUtc,
                    LastError = errorText ?? string.Empty,
                    SummaryText = status.ToString()
                };
                snapshot = new ChannelSyncSnapshot
                {
                    Status = _currentSnapshot.Status,
                    LastSyncedAtUtc = _currentSnapshot.LastSyncedAtUtc,
                    LastError = _currentSnapshot.LastError,
                    SummaryText = _currentSnapshot.SummaryText
                };
            }

            StatusChanged?.Invoke(this, snapshot);
        }

        private static void TryDeleteFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _database.LocalDataMutated -= OnLocalDataMutated;
            _pushDebounceTimer?.Dispose();
            _pullPollTimer?.Dispose();
        }
    }
}
