using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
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
        private readonly string _sourceHostLabel;
        private readonly CoordinateSystemMode _coordinateMode;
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

        /// <summary>
        /// Building-scoped Cloud channel shared with the Web Portal and other Desktop peers (R11).
        /// See <see cref="CloudChannelIdentity"/> for the cross-language rule.
        /// </summary>
        internal Guid? CloudChannelId => CloudChannelIdentity.FromBuildingId(_binding.BuildingId);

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
            bool enableBackgroundTimers = true,
            string sourceHostLabel = null,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _binding = (binding ?? throw new ArgumentNullException(nameof(binding))).Clone();
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
#if BIM_REVIT_ADDIN
            _sourceHostLabel = string.IsNullOrWhiteSpace(sourceHostLabel) ? "Revit" : sourceHostLabel.Trim();
#else
            _sourceHostLabel = string.IsNullOrWhiteSpace(sourceHostLabel) ? "Navisworks" : sourceHostLabel.Trim();
#endif
            _coordinateMode = coordinateMode;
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
            if (!_binding.IsConfigured)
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

                // 1. Pull pending packages from Web Portal / Modeler with contiguous watermark tracking
                var pullResp = CloudSyncClient.PullPackages(_binding, _binding.LastPullWatermarkUtc);
                var watermarkTracker = new CloudPullWatermarkTracker(_binding.LastPullWatermarkUtc);
                var orderedPackages = (pullResp.Packages ?? new List<CloudPullPackageDto>())
                    .Where(pkg => pkg != null)
                    .Select((pkg, idx) => new
                    {
                        Package = pkg,
                        Index = idx,
                        CreatedUtc = TryParseUtc(pkg.CreatedAtUtc)
                    })
                    .OrderBy(item => item.CreatedUtc ?? DateTime.MaxValue)
                    .ThenBy(item => item.Index)
                    .ToList();

                foreach (var entry in orderedPackages)
                {
                    var pkg = entry.Package;
                    var pkgId = string.IsNullOrWhiteSpace(pkg.PackageId) ? "#" + entry.Index : pkg.PackageId;

                    // Pre-download dedup: skip packages already exported or imported by this local database
                    if (Guid.TryParse(pkg.PackageId, out var parsedPkgId) && _database.HasRecordedSyncPackage(parsedPkgId))
                    {
                        watermarkTracker.RecordSuccess(entry.CreatedUtc);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(pkg.DownloadUrl) && string.IsNullOrWhiteSpace(pkg.PackageBase64))
                    {
                        watermarkTracker.RecordFailure(pkgId, "Cloud package payload is empty.");
                        continue;
                    }

                    byte[] bytes;
                    try
                    {
                        // Network/HTTP failures propagate to outer catch; corrupt base64 records failure so watermark halts
                        bytes = CloudSyncClient.ResolvePackageBytes(pkg);
                    }
                    catch (FormatException ex)
                    {
                        watermarkTracker.RecordFailure(pkgId, ex.Message);
                        continue;
                    }

                    if (bytes == null || bytes.Length == 0)
                    {
                        watermarkTracker.RecordFailure(pkgId, "Resolved package payload is empty.");
                        continue;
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
                            expectedChannelId: CloudChannelId,
                            lastChannelSyncUtc: _binding.LastPullWatermarkUtc,
                            isCloudChannel: true);
                        analysis.CrossModelApproved = true;

                        var alreadyImported = _database.TryGetSyncPackageDigest(analysis.Manifest.PackageId, out var existingDigest)
                            && string.Equals(existingDigest, analysis.ContentDigest, StringComparison.Ordinal)
                            && _database.HasCompletedSyncImport(analysis.Manifest.PackageId);

                        if (!alreadyImported)
                        {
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

                        watermarkTracker.RecordSuccess(entry.CreatedUtc);
                    }
                    catch (Exception ex)
                    {
                        watermarkTracker.RecordFailure(pkgId, ex.Message);
                    }
                    finally
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                        TryDeleteFile(tempPkg);
                    }
                }

                watermarkTracker.FinalizeWithServerTime(TryParseUtc(pullResp.ServerTimeUtc));

                if (watermarkTracker.CurrentWatermarkUtc.HasValue
                    && (!_binding.LastPullWatermarkUtc.HasValue || watermarkTracker.CurrentWatermarkUtc.Value > _binding.LastPullWatermarkUtc.Value))
                {
                    _binding.LastPullWatermarkUtc = watermarkTracker.CurrentWatermarkUtc;
                    bindingUpdated = true;
                }

                // 2. Push local delta (or full initial sync) if writable and needed
                var isPullOnly = _binding.IsReadOnlyPullOnly;
                if (!isPullOnly
                    && DesktopAuthService.TryGetActiveSessionForPortal(_binding.ApiBaseUrl, out var activeSession)
                    && activeSession != null)
                {
                    var sessionRole = activeSession.GetProjectRole(_binding.ProjectId);
                    if (string.Equals(sessionRole, "Watcher", StringComparison.OrdinalIgnoreCase))
                    {
                        isPullOnly = true;
                    }
                }

                if (isPullOnly)
                {
                    Interlocked.Exchange(ref _pendingLocalChanges, 0);
                }

                var shouldPush = !_database.IsReadOnly
                    && !isPullOnly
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
                            channelId: CloudChannelId,
                            coordinateMode: _coordinateMode,
                            isCloudChannel: true);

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
                                "{0} issue(s) synced from {1} ({2})",
                                manifest.Issues.Count,
                                _sourceHostLabel,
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

                if (watermarkTracker.HasFailure)
                {
                    runResult.ErrorMessage = string.Format(
                        CultureInfo.InvariantCulture,
                        "Failed to import {0} cloud package(s); will retry next sync ({1}).",
                        watermarkTracker.FailedPackageIds.Count,
                        watermarkTracker.FirstErrorMessage);
                }

                var finalStatus = !_binding.AutoSyncEnabled
                    ? ChannelAutoSyncStatus.Disabled
                    : (watermarkTracker.HasFailure
                        ? ChannelAutoSyncStatus.Error
                        : (runResult.ConflictsDeferred > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced));
                PublishSnapshot(finalStatus, DateTime.UtcNow, runResult.ErrorMessage ?? string.Empty);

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

        private static DateTime? TryParseUtc(string rawUtc)
        {
            if (string.IsNullOrWhiteSpace(rawUtc))
            {
                return null;
            }

            if (DateTime.TryParse(rawUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
            }

            return null;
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

    /// <summary>
    /// Tracks contiguous pull watermark progression so transient package import failures
    /// never advance the sync cursor past an unapplied package.
    /// </summary>
    internal sealed class CloudPullWatermarkTracker
    {
        public DateTime? CurrentWatermarkUtc { get; private set; }
        public bool HasFailure { get; private set; }
        public List<string> FailedPackageIds { get; } = new List<string>();
        public string FirstErrorMessage { get; private set; } = string.Empty;

        public CloudPullWatermarkTracker(DateTime? initialWatermarkUtc)
        {
            CurrentWatermarkUtc = initialWatermarkUtc;
        }

        public void RecordSuccess(DateTime? packageCreatedUtc)
        {
            if (HasFailure || !packageCreatedUtc.HasValue)
            {
                return;
            }

            var utc = packageCreatedUtc.Value.Kind == DateTimeKind.Utc
                ? packageCreatedUtc.Value
                : packageCreatedUtc.Value.ToUniversalTime();
            if (!CurrentWatermarkUtc.HasValue || utc > CurrentWatermarkUtc.Value)
            {
                CurrentWatermarkUtc = utc;
            }
        }

        public void RecordFailure(string packageId, string errorMessage)
        {
            HasFailure = true;
            if (!string.IsNullOrWhiteSpace(packageId) && !FailedPackageIds.Contains(packageId))
            {
                FailedPackageIds.Add(packageId);
            }

            if (string.IsNullOrEmpty(FirstErrorMessage))
            {
                FirstErrorMessage = errorMessage ?? "Package import failed.";
            }
        }

        public void FinalizeWithServerTime(DateTime? serverTimeUtc)
        {
            if (HasFailure || !serverTimeUtc.HasValue)
            {
                return;
            }

            var utc = serverTimeUtc.Value.Kind == DateTimeKind.Utc
                ? serverTimeUtc.Value
                : serverTimeUtc.Value.ToUniversalTime();
            if (!CurrentWatermarkUtc.HasValue || utc > CurrentWatermarkUtc.Value)
            {
                CurrentWatermarkUtc = utc;
            }
        }
    }
}
