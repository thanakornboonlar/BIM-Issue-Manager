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
        internal static bool HasCoordinateModeMismatch(CoordinateSystemMode? hostMode, string targetMode)
        {
            if (!hostMode.HasValue || !Enum.IsDefined(typeof(CoordinateSystemMode), hostMode.Value))
                return false;

            if (string.Equals(targetMode?.Trim(), nameof(CoordinateSystemMode.Shared), StringComparison.OrdinalIgnoreCase))
                return hostMode.Value != CoordinateSystemMode.Shared;
            if (string.Equals(targetMode?.Trim(), nameof(CoordinateSystemMode.ProjectInternal), StringComparison.OrdinalIgnoreCase))
                return hostMode.Value != CoordinateSystemMode.ProjectInternal;
            return false;
        }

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
        private readonly object _runGate = new object();
        private readonly System.Threading.Timer _pushDebounceTimer;
        private readonly System.Threading.Timer _pullPollTimer;
        private readonly object _conflictGate = new object();
        private readonly string _conflictDirectory;
        private readonly CloudSyncQuarantineStore _quarantine;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();

        private ChannelSyncSnapshot _currentSnapshot = new ChannelSyncSnapshot();
        private int _syncInFlight;
        private long _localMutationSeq;
        private long _pushedMutationSeq;
        private volatile bool _disposed;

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
                        LastError = _currentSnapshot.LastError,
                        PendingConflictFiles = _currentSnapshot.PendingConflictFiles.ToList(),
                        QuarantinedPackages = _currentSnapshot.QuarantinedPackages.ToList()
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
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared,
            string conflictRetentionRoot = null,
            CloudSyncQuarantineStore quarantineStore = null)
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
            _conflictDirectory = ResolveConflictDirectory(conflictRetentionRoot, _database, _binding);
            var scopeId = ContentIdentity.Id("cloud-package-quarantine", (_database.Owner?.DatabaseId ?? Guid.Empty).ToString("D"),
                _database.ModelKeyHash, _binding.ApiBaseUrl, _binding.ProjectId, _binding.BuildingId);
            _quarantine = quarantineStore ?? new CloudSyncQuarantineStore(Path.Combine(_conflictDirectory, "quarantine-" + scopeId.ToString("N") + ".json"), scopeId);

            if (!_binding.LastPushWatermarkUtc.HasValue)
            {
                _localMutationSeq = 1;
            }

            _database.LocalDataMutated += OnLocalDataMutated;

            if (enableBackgroundTimers && _binding.AutoSyncEnabled)
            {
                _pushDebounceTimer = new System.Threading.Timer(OnPushDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
                _pullPollTimer = new System.Threading.Timer(OnPullPollElapsed, null, 2500, PullPollIntervalMs);
                PublishSnapshot(PendingConflictCount > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced, null, string.Empty);
            }
            else
            {
                PublishSnapshot(
                    _binding.AutoSyncEnabled
                        ? (PendingConflictCount > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced)
                        : ChannelAutoSyncStatus.Disabled,
                    null,
                    string.Empty);
            }
        }

        public bool HasPendingLocalChanges => Interlocked.Read(ref _localMutationSeq) > Interlocked.Read(ref _pushedMutationSeq);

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

        public void MarkLocalDirtyAndSchedulePush()
        {
            if (_disposed || _database.IsReadOnly)
            {
                return;
            }

            Interlocked.Increment(ref _localMutationSeq);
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

        public ChannelSyncRunResult SyncNow(bool forceFullPush = false, CancellationToken cancellationToken = default)
        {
            if (_disposed || _disposeCts.IsCancellationRequested)
            {
                return new ChannelSyncRunResult();
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (Interlocked.CompareExchange(ref _syncInFlight, 1, 0) != 0)
            {
                return new ChannelSyncRunResult();
            }

            try
            {
                using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token))
                {
                    lock (_runGate)
                    {
                        if (_disposed || _disposeCts.IsCancellationRequested)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            return new ChannelSyncRunResult();
                        }

                        linkedCts.Token.ThrowIfCancellationRequested();
                        return ExecuteSyncInternal(forceFullPush, linkedCts.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && (_disposed || _disposeCts.IsCancellationRequested))
            {
                return new ChannelSyncRunResult();
            }
            finally
            {
                Interlocked.Exchange(ref _syncInFlight, 0);
            }
        }

        private ChannelSyncRunResult ExecuteSyncInternal(bool forceFullPush, CancellationToken cancellationToken = default)
        {
            var runResult = new ChannelSyncRunResult();
            if (!_binding.IsConfigured)
            {
                var err = "Cloud Sync binding is incomplete.";
                PublishSnapshot(ChannelAutoSyncStatus.Error, _binding.LastPushWatermarkUtc, err);
                runResult.ErrorMessage = err;
                return runResult;
            }

            cancellationToken.ThrowIfCancellationRequested();
            PublishSnapshot(ChannelAutoSyncStatus.Syncing, _binding.LastPushWatermarkUtc, string.Empty);

            try
            {
                var bindingUpdated = false;

                // R3: drop retained conflict packages that were resolved (e.g. by another pane or session).
                ReconcilePendingConflicts();

                // 1. Pull pending packages from Web Portal / Modeler with contiguous watermark tracking
                cancellationToken.ThrowIfCancellationRequested();
                var pullResp = CloudSyncClient.PullPackages(_binding, _binding.LastPullWatermarkUtc, cancellationToken: cancellationToken);
                var watermarkTracker = new CloudPullWatermarkTracker(_binding.LastPullWatermarkUtc);
                var strikes = _quarantine.Read().ToDictionary(item => item.PackageId, StringComparer.OrdinalIgnoreCase);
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
                    cancellationToken.ThrowIfCancellationRequested();
                    var pkg = entry.Package;
                    var pkgId = string.IsNullOrWhiteSpace(pkg.PackageId) ? "#" + entry.Index : pkg.PackageId;

                    // Pre-download dedup: skip packages already exported or imported by this local database
                    if (Guid.TryParse(pkg.PackageId, out var parsedPkgId) && _database.HasRecordedSyncPackage(parsedPkgId))
                    {
                        if (strikes.ContainsKey(pkgId)) _quarantine.ClearPackage(pkgId);
                        watermarkTracker.RecordSuccess(entry.CreatedUtc);
                        continue;
                    }

                    if (strikes.TryGetValue(pkgId, out var existingFailure) && existingFailure.IsQuarantined)
                    {
                        watermarkTracker.RecordQuarantinedSkip(entry.CreatedUtc);
                        continue;
                    }

                    var tempPkg = Path.Combine(
                        Path.GetTempPath(),
                        "BIMCloudPull_" + Guid.NewGuid().ToString("N") + ".bimsync");
                    try
                    {
                        var bytes = CloudSyncClient.ResolvePackageBytes(pkg, cancellationToken);
                        if (bytes == null || bytes.Length == 0)
                            throw new InvalidDataException("Cloud package payload is empty.");
                        File.WriteAllBytes(tempPkg, bytes);
                        ProcessPulledPackageFile(tempPkg, runResult);
                        if (strikes.ContainsKey(pkgId)) _quarantine.ClearPackage(pkgId);
                        watermarkTracker.RecordSuccess(entry.CreatedUtc);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (!CloudSyncQuarantinePolicy.IsPermanentPackageError(ex))
                        {
                            watermarkTracker.RecordFailure(pkgId, ex.Message, entry.CreatedUtc);
                            break;
                        }
                        if (!string.IsNullOrWhiteSpace(pkg.PackageId) &&
                            _quarantine.RecordPermanentFailure(pkgId, entry.CreatedUtc, ex.Message, DateTime.UtcNow).IsQuarantined)
                        {
                            watermarkTracker.RecordQuarantinedSkip(entry.CreatedUtc);
                        }
                        else
                        {
                            watermarkTracker.RecordFailure(pkgId, ex.Message, entry.CreatedUtc);
                        }
                    }
                    finally
                    {
                        TryDeleteFile(tempPkg);
                    }
                }

                // R2: adopt server-canonical display ids (no local mutation event, so no re-push loop).
                runResult.UpdatedCount += ApplyCanonicalDisplayIds(pullResp.CanonicalDisplayIds);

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
                    AdvanceSequenceToAtLeast(ref _pushedMutationSeq, Interlocked.Read(ref _localMutationSeq));
                }

                var useFull = forceFullPush || !_binding.LastPushWatermarkUtc.HasValue;
                var shouldPush = !_database.IsReadOnly
                    && !isPullOnly
                    && !watermarkTracker.HasFailure
                    && (useFull || HasPendingLocalChanges)
                    && (_binding.LastPushWatermarkUtc.HasValue || (runResult.ConflictsDeferred == 0 && PendingConflictCount == 0));
                if (shouldPush)
                {
                    var pushSeqSnapshot = Interlocked.Read(ref _localMutationSeq);
                    var since = useFull ? (DateTime?)null : _binding.LastPushWatermarkUtc;
                    var scope = useFull ? SyncExportScope.AllPublished : SyncExportScope.IncrementalDelta;

                    var tempPush = Path.Combine(
                        Path.GetTempPath(),
                        "BIMCloudPush_" + Guid.NewGuid().ToString("N") + ".bimsync");
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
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
                            cancellationToken.ThrowIfCancellationRequested();
                            var afterCount = manifest.Issues.Sum(rec => rec.Images.Count(img =>
                                string.Equals(img.ImageRole, "After", StringComparison.OrdinalIgnoreCase)));
                            var actor = Loc.ResolveActorName();
                            var summary = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} issue(s) synced from {1} ({2})",
                                manifest.Issues.Count,
                                _sourceHostLabel,
                                actor);

                            var pushResp = CloudSyncClient.PushPackage(
                                _binding,
                                tempPush,
                                _modelDisplayName,
                                actor,
                                manifest.Issues.Count,
                                afterCount,
                                summary,
                                manifest.PackageId.ToString("D"),
                                cancellationToken: cancellationToken);
                            runResult.PushedDelta = true;
                            // R2: the push itself may have been renumbered by the server projection.
                            runResult.UpdatedCount += ApplyCanonicalDisplayIds(pushResp?.CanonicalDisplayIds);
                        }

                        _binding.LastPushWatermarkUtc = manifest.CreatedAtUtc;
                        AdvanceSequenceToAtLeast(ref _pushedMutationSeq, pushSeqSnapshot);
                        if (HasPendingLocalChanges && _binding.AutoSyncEnabled && !_disposed && _pushDebounceTimer != null)
                        {
                            try
                            {
                                _pushDebounceTimer.Change(PushDebounceMs, Timeout.Infinite);
                            }
                            catch (ObjectDisposedException)
                            {
                            }
                        }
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

                foreach (var retained in PendingConflictPackagePaths)
                {
                    if (!runResult.PendingConflictFiles.Contains(retained, StringComparer.OrdinalIgnoreCase))
                    {
                        runResult.PendingConflictFiles.Add(retained);
                    }
                }

                var hasPendingConflicts = runResult.ConflictsDeferred > 0 || runResult.PendingConflictFiles.Count > 0;
                var finalStatus = !_binding.AutoSyncEnabled
                    ? ChannelAutoSyncStatus.Disabled
                    : (watermarkTracker.HasFailure
                        ? ChannelAutoSyncStatus.Error
                        : (hasPendingConflicts ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced));
                PublishSnapshot(finalStatus, DateTime.UtcNow, runResult.ErrorMessage ?? string.Empty);
                runResult.QuarantinedPackages = CurrentSnapshot.QuarantinedPackages;
                if (string.IsNullOrEmpty(runResult.ErrorMessage))
                {
                    try
                    {
                        var previousFolder = Loc.GetCurrentSettings()
                            .FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash)?.FolderPath;
                        TeamDirectoryService.RefreshCloudTeamDirectory(_binding, previousFolder);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                        || ex is System.Net.Http.HttpRequestException || ex is OperationCanceledException
                        || ex is InvalidOperationException || ex is FormatException || ex is ArgumentException)
                    {
                        // Issue sync and its watermark have already succeeded. The last directory cache remains available.
                    }
                }

                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                    + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0)
                {
                    RemoteChangesApplied?.Invoke(this, runResult);
                }

                return runResult;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                var cancelledStatus = !_binding.AutoSyncEnabled
                    ? ChannelAutoSyncStatus.Disabled
                    : (PendingConflictCount > 0 ? ChannelAutoSyncStatus.Conflict : ChannelAutoSyncStatus.Synced);
                PublishSnapshot(cancelledStatus, _binding.LastPushWatermarkUtc, string.Empty);
                throw;
            }
            catch (Exception ex)
            {
                runResult.ErrorMessage = ex.Message;
                PublishSnapshot(ChannelAutoSyncStatus.Offline, _binding.LastPushWatermarkUtc, ex.Message);
                runResult.QuarantinedPackages = CurrentSnapshot.QuarantinedPackages;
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
            var pending = PendingConflictPackagePaths;
            var quarantined = _quarantine.Read().Where(item => item.IsQuarantined).OrderByDescending(item => item.LastFailedAtUtc).ToList();
            lock (_syncGate)
            {
                _currentSnapshot = new ChannelSyncSnapshot
                {
                    Status = status,
                    LastSyncedAtUtc = lastSyncedAtUtc ?? _currentSnapshot.LastSyncedAtUtc,
                    LastError = errorText ?? string.Empty,
                    SummaryText = pending.Count > 0
                        ? Loc.Format("CloudSync.ConflictPendingSummary", pending.Count)
                        : status.ToString(),
                    PendingConflictFiles = pending.ToList(),
                    QuarantinedPackages = quarantined
                };
                snapshot = new ChannelSyncSnapshot
                {
                    Status = _currentSnapshot.Status,
                    LastSyncedAtUtc = _currentSnapshot.LastSyncedAtUtc,
                    LastError = _currentSnapshot.LastError,
                    SummaryText = _currentSnapshot.SummaryText,
                    PendingConflictFiles = _currentSnapshot.PendingConflictFiles.ToList(),
                    QuarantinedPackages = quarantined
                };
            }

            if (!_disposed)
            {
                StatusChanged?.Invoke(this, snapshot);
            }
        }

        public ChannelSyncRunResult RetryQuarantinedPackages()
        {
            try
            {
                return RetryQuarantinedPackages(() => ExecuteSyncInternal(forceFullPush: false, _disposeCts.Token));
            }
            catch (OperationCanceledException) when (_disposed || _disposeCts.IsCancellationRequested)
            {
                return new ChannelSyncRunResult();
            }
        }

        internal ChannelSyncRunResult RetryQuarantinedPackages(Func<ChannelSyncRunResult> sync)
        {
            lock (_runGate)
            {
                if (_disposed || _database.IsReadOnly) return new ChannelSyncRunResult();
                var previous = _binding.LastPullWatermarkUtc;
                var cleared = _quarantine.ClearQuarantine(rewind =>
                {
                    if (previous.HasValue && (!rewind.HasValue || rewind.Value < previous.Value))
                    {
                        _binding.LastPullWatermarkUtc = rewind;
                        try { _persistBinding?.Invoke(_binding.Clone()); }
                        catch { _binding.LastPullWatermarkUtc = previous; throw; }
                    }
                });
                return cleared ? sync() : new ChannelSyncRunResult();
            }
        }

        /// <summary>
        /// Analyzes and auto-applies one pulled Cloud package (R11 peer rules). Conflicting issues are
        /// left for review and the package is retained (R3) so the conflict survives the watermark advance.
        /// Returns the number of conflicting items.
        /// </summary>
        internal int ProcessPulledPackageFile(string packagePath, ChannelSyncRunResult runResult)
        {
            if (runResult == null) throw new ArgumentNullException(nameof(runResult));
            var analysisBasisUtc = _binding.LastPullWatermarkUtc;
            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = AnalyzeCloudPackage(packagePath, analysisBasisUtc);
                var alreadyImported = _database.TryGetSyncPackageDigest(analysis.Manifest.PackageId, out var existingDigest)
                    && string.Equals(existingDigest, analysis.ContentDigest, StringComparison.Ordinal)
                    && _database.HasCompletedSyncImport(analysis.Manifest.PackageId);
                if (alreadyImported)
                {
                    return 0;
                }

                var actionableCount = analysis.Items.Count(item =>
                    item.Included && item.Decision != SyncResolutionDecision.Skip);
                var conflictCount = analysis.Items.Count(item =>
                    item.Kind == SyncItemActionKind.Conflict);
                if (actionableCount > 0)
                {
                    SyncMergeResult mergeResult;
                    try { mergeResult = _syncService.ApplyMerge(analysis, isPartialAutoApply: conflictCount > 0); }
                    catch (InvalidDataException ex)
                    {
                        // Local state can change between analyze and apply. Do not quarantine a valid archive for it.
                        throw new InvalidOperationException(ex.Message, ex);
                    }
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

                if (conflictCount > 0)
                {
                    runResult.ConflictsDeferred += conflictCount;
                    var retained = RetainConflictPackage(packagePath, analysis.Manifest.PackageId, analysisBasisUtc);
                    if (!string.IsNullOrEmpty(retained)
                        && !runResult.PendingConflictFiles.Contains(retained, StringComparer.OrdinalIgnoreCase))
                    {
                        runResult.PendingConflictFiles.Add(retained);
                    }
                }

                return conflictCount;
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private SyncPackageAnalysis AnalyzeCloudPackage(string packagePath, DateTime? lastChannelSyncUtc)
        {
            var analysis = _syncService.AnalyzePackage(
                packagePath,
                _modelKey,
                _modelDisplayName,
                expectedChannelId: CloudChannelId,
                lastChannelSyncUtc: lastChannelSyncUtc,
                isCloudChannel: true);
            analysis.CrossModelApproved = true;
            return analysis;
        }

        // ---------------- R2: canonical display ids ----------------

        /// <summary>
        /// Applies server-canonical display ids (lowercase GUID -> "ISSUE-033") to local issues through
        /// <see cref="IssueDatabase.ApplyIssueNumbersFromSync"/> with mutation notifications suppressed,
        /// so the renumber neither marks the database dirty nor triggers a re-push. Returns the number
        /// of issues whose number was requested to change.
        /// </summary>
        internal int ApplyCanonicalDisplayIds(IDictionary<string, string> canonicalDisplayIds)
        {
            if (canonicalDisplayIds == null || canonicalDisplayIds.Count == 0 || _database.IsReadOnly)
            {
                return 0;
            }

            var requested = BuildCanonicalIssueNumberRequests(_database.GetAll(), canonicalDisplayIds);
            if (requested.Count == 0)
            {
                return 0;
            }

            using (_database.SuppressLocalMutationNotifications())
            {
                _database.ApplyIssueNumbersFromSync(requested);
            }

            return requested.Count;
        }

        /// <summary>Pure mapping step of <see cref="ApplyCanonicalDisplayIds"/>: only local issues whose number differs.</summary>
        internal static Dictionary<Guid, long> BuildCanonicalIssueNumberRequests(
            IEnumerable<Issue> localIssues,
            IDictionary<string, string> canonicalDisplayIds)
        {
            var result = new Dictionary<Guid, long>();
            if (localIssues == null || canonicalDisplayIds == null)
            {
                return result;
            }

            var byId = new Dictionary<Guid, long>();
            foreach (var pair in canonicalDisplayIds)
            {
                if (Guid.TryParse(pair.Key, out var id))
                {
                    var number = ParseCanonicalIssueNumber(pair.Value);
                    if (number > 0)
                    {
                        byId[id] = number;
                    }
                }
            }

            foreach (var issue in localIssues)
            {
                if (issue != null && byId.TryGetValue(issue.Id, out var number) && issue.IssueNumber != number)
                {
                    result[issue.Id] = number;
                }
            }

            return result;
        }

        /// <summary>Mirrors Web <c>parseIssueDisplayNumber</c>: "ISSUE-032" / "ISS-032" -> 32, otherwise 0.</summary>
        internal static long ParseCanonicalIssueNumber(string displayId)
        {
            var text = (displayId ?? string.Empty).Trim();
            var dash = text.IndexOf('-');
            if (dash <= 0)
            {
                return 0;
            }

            var prefix = text.Substring(0, dash);
            if (!string.Equals(prefix, "ISSUE", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prefix, "ISS", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var digits = text.Substring(dash + 1);
            if (digits.Length == 0 || !digits.All(ch => ch >= '0' && ch <= '9'))
            {
                return 0;
            }

            return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
                ? number
                : 0;
        }

        // ---------------- R3: conflict package retention ----------------

        private const string ConflictPackageExtension = ".bimsync";
        private const string ConflictBasisExtension = ".basis";

        /// <summary>Folder holding retained Cloud conflict packages for this database + building channel.</summary>
        internal string ConflictDirectory => _conflictDirectory;

        public int PendingConflictCount => PendingConflictPackagePaths.Count;

        public IReadOnlyList<string> PendingConflictPackagePaths
        {
            get
            {
                lock (_conflictGate)
                {
                    try
                    {
                        if (!Directory.Exists(_conflictDirectory))
                        {
                            return Array.Empty<string>();
                        }

                        return Directory.GetFiles(_conflictDirectory, "*" + ConflictPackageExtension)
                            .OrderBy(path => File.GetLastWriteTimeUtc(path))
                            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                            .ToList();
                    }
                    catch
                    {
                        return Array.Empty<string>();
                    }
                }
            }
        }

        private static string ResolveConflictDirectory(string root, IssueDatabase database, CloudSyncBinding binding)
        {
            var baseRoot = string.IsNullOrWhiteSpace(root)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMIssueManager",
                    "CloudConflicts")
                : root;
            var databaseKey = database.Owner != null && database.Owner.DatabaseId != Guid.Empty
                ? database.Owner.DatabaseId.ToString("N")
                : SanitizePathSegment(database.ModelKeyHash);
            var channel = CloudChannelIdentity.FromBuildingId(binding.BuildingId);
            var buildingKey = channel.HasValue ? channel.Value.ToString("N") : SanitizePathSegment(binding.BuildingId);
            return Path.Combine(baseRoot, databaseKey, buildingKey);
        }

        private static string SanitizePathSegment(string value)
        {
            var text = string.IsNullOrWhiteSpace(value) ? "default" : value.Trim();
            foreach (var ch in Path.GetInvalidFileNameChars())
            {
                text = text.Replace(ch, '_');
            }

            return text.Length > 64 ? text.Substring(0, 64) : text;
        }

        /// <summary>Copies a conflicting package (and the watermark it was analyzed against) into the retention folder.</summary>
        internal string RetainConflictPackage(string packagePath, Guid packageId, DateTime? analysisBasisUtc)
        {
            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
            {
                return null;
            }

            lock (_conflictGate)
            {
                Directory.CreateDirectory(_conflictDirectory);
                var name = (packageId == Guid.Empty ? Guid.NewGuid() : packageId).ToString("D");
                var target = Path.Combine(_conflictDirectory, name + ConflictPackageExtension);
                var staging = target + ".tmp";
                File.Copy(packagePath, staging, true);
                File.WriteAllText(
                    Path.Combine(_conflictDirectory, name + ConflictBasisExtension),
                    analysisBasisUtc.HasValue
                        ? analysisBasisUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
                        : string.Empty);
                if (File.Exists(target))
                {
                    File.Delete(target);
                }

                File.Move(staging, target);
                return target;
            }
        }

        /// <summary>
        /// Opens a retained conflict package for the Sync Conflict Preview using the same watermark basis
        /// it was originally analyzed with, so a later watermark advance cannot turn it into a fast-forward.
        /// Callers own the analysis and must call <see cref="IssueSyncService.CleanupAnalysis"/>.
        /// </summary>
        internal SyncPackageAnalysis AnalyzePendingConflict(string retainedPackagePath)
        {
            return AnalyzeCloudPackage(retainedPackagePath, ReadConflictBasis(retainedPackagePath));
        }

        private static DateTime? ReadConflictBasis(string retainedPackagePath)
        {
            try
            {
                var basisPath = Path.ChangeExtension(retainedPackagePath, ConflictBasisExtension);
                if (!File.Exists(basisPath))
                {
                    return null;
                }

                var text = File.ReadAllText(basisPath).Trim();
                return TryParseUtc(text);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Re-analyzes every retained package and removes those that no longer carry a conflict
        /// (resolved with Keep Local / Accept Incoming, or the issue was deleted). Returns the count left.
        /// </summary>
        internal int ReconcilePendingConflicts()
        {
            foreach (var path in PendingConflictPackagePaths)
            {
                SyncPackageAnalysis analysis = null;
                var resolved = false;
                try
                {
                    analysis = AnalyzePendingConflict(path);
                    resolved = !analysis.Items.Any(item => item.Kind == SyncItemActionKind.Conflict);
                }
                catch (InvalidDataException)
                {
                    // Structurally unusable (wrong channel, corrupt archive): it can never be reviewed.
                    resolved = true;
                }
                catch
                {
                    // Transient (locked file / database busy): keep it for the next pass.
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                }

                if (resolved)
                {
                    DeleteRetainedConflict(path);
                }
            }

            return PendingConflictCount;
        }

        private void DeleteRetainedConflict(string path)
        {
            lock (_conflictGate)
            {
                TryDeleteFile(path);
                TryDeleteFile(Path.ChangeExtension(path, ConflictBasisExtension));
            }
        }

        /// <summary>
        /// Called by the UI after the Sync Conflict Preview closed with OK: schedules a push for local
        /// resolutions, cleans up resolved packages and republishes the status. Returns conflicts left.
        /// </summary>
        internal int CompleteConflictResolution(SyncMergeResult mergeResult)
        {
            if (mergeResult != null && mergeResult.LocalResolutions > 0)
            {
                MarkLocalDirtyAndSchedulePush();
            }

            var remaining = ReconcilePendingConflicts();
            var current = CurrentSnapshot;
            var status = remaining > 0
                ? ChannelAutoSyncStatus.Conflict
                : (_binding.AutoSyncEnabled
                    ? (current.Status == ChannelAutoSyncStatus.Conflict ? ChannelAutoSyncStatus.Synced : current.Status)
                    : ChannelAutoSyncStatus.Disabled);
            PublishSnapshot(status, null, current.LastError);
            return remaining;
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
            try
            {
                _disposeCts.Cancel();
            }
            catch
            {
            }
            _pushDebounceTimer?.Dispose();
            _pullPollTimer?.Dispose();
            // In-flight HTTP transfers abort immediately via _disposeCts; drain any active SQLite apply before returning.
            lock (_runGate) { }
            _disposeCts.Dispose();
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

        public void RecordQuarantinedSkip(DateTime? packageCreatedUtc) => RecordSuccess(packageCreatedUtc);

        public void RecordFailure(string packageId, string errorMessage, DateTime? packageCreatedUtc = null)
        {
            // The server cursor is exclusive. Preserve other packages sharing the failed timestamp.
            if (!HasFailure && packageCreatedUtc.HasValue && CurrentWatermarkUtc == packageCreatedUtc)
                CurrentWatermarkUtc = packageCreatedUtc.Value.Ticks >= TimeSpan.TicksPerMillisecond
                    ? packageCreatedUtc.Value.AddMilliseconds(-1) : (DateTime?)null;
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
