using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Templates;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private bool CanCurrentUserContributeToIssue(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanContributeToIssue(
                IsCurrentUserTeamAdmin(),
                issue,
                LoadKnownTeamDirectoryMembersSafe(),
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserChangeIssueStatus(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanChangeStatusInNavisworks(
                IsCurrentUserTeamAdmin(),
                issue,
                LoadKnownTeamDirectoryMembersSafe(),
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserEditIssueMetadata(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanEditIssueMetadata(
                IsCurrentUserTeamAdmin(),
                issue,
                LoadKnownTeamDirectoryMembersSafe(),
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserChangeIssueVisibility(Issue issue, bool targetPublished)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanChangeIssueVisibility(
                IsCurrentUserTeamAdmin(),
                issue,
                targetPublished,
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserPublishDraft(Issue issue)
        {
            return issue != null && !issue.IsPublished && CanCurrentUserChangeIssueVisibility(issue, true);
        }

        private bool CanCurrentUserDeleteIssue(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanDeleteIssueInNavisworks(
                IsCurrentUserTeamAdmin(),
                issue,
                GetCurrentUserIdentityTokens());
        }

        private void ConfigureOneDriveAutoSync()
        {
            DisposeOneDriveAutoSync();
            if (_database == null)
            {
                UpdateSyncStatusBadge(null);
                return;
            }

            // R4: never run Cloud + OneDrive auto-sync together (Cloud wins; OneDrive becomes manual).
            ShowSyncTransportNotice(SyncTransportPrompt.EnforceOnStartup(_database));

            var binding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || binding.ChannelId == Guid.Empty || string.IsNullOrWhiteSpace(binding.FolderPath))
            {
                UpdateSyncStatusBadge(null);
                return;
            }

            TryBackfillMissingClashElementIdsOnUiThread();

            var coordinator = new OneDriveAutoSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName ?? _modelKey,
                updated =>
                {
                    lock (_oneDriveBindingSaveGate)
                    {
                        var settings = Loc.GetCurrentSettings();
                        SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                        settings.UpsertOneDriveBinding(updated);
                        Loc.ApplySettings(settings, true);
                    }
                },
                enableBackgroundTimers: true);

            coordinator.StatusChanged += OnOneDriveSyncStatusChanged;
            coordinator.RemoteChangesApplied += OnOneDriveRemoteChangesApplied;
            _oneDriveSyncCoordinator = coordinator;
            UpdateSyncStatusBadge(coordinator.CurrentSnapshot);
        }

        private void DisposeOneDriveAutoSync()
        {
            _attemptedElementIdBackfillIds.Clear();
            var coordinator = _oneDriveSyncCoordinator;
            _oneDriveSyncCoordinator = null;
            if (coordinator != null)
            {
                coordinator.StatusChanged -= OnOneDriveSyncStatusChanged;
                coordinator.RemoteChangesApplied -= OnOneDriveRemoteChangesApplied;
                coordinator.Dispose();
            }

            UpdateSyncStatusBadge(null);
        }

        private void OnOneDriveSyncStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsControlDisposingOrDisposed())
                        {
                            UpdateSyncStatusBadge();
                        }
                    }));
                }
                catch
                {
                }
                return;
            }

            UpdateSyncStatusBadge();
        }

        private void ConfigureCloudAutoSync()
        {
            DisposeCloudAutoSync();
            if (_database == null || _syncService == null)
            {
                return;
            }

            // R4: a dual auto-sync left in settings downgrades OneDrive; restart it in manual mode.
            var transportNotice = SyncTransportPrompt.EnforceOnStartup(_database);
            if (transportNotice != null)
            {
                ShowSyncTransportNotice(transportNotice);
                if (_oneDriveSyncCoordinator != null)
                {
                    ConfigureOneDriveAutoSync();
                }
            }

            var binding = Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || !binding.IsConfigured)
            {
                return;
            }

            var coordinator = new CloudSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName ?? _modelKey,
                updated =>
                {
                    lock (_cloudBindingSaveGate)
                    {
                        var settings = Loc.GetCurrentSettings();
                        SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                        settings.UpsertCloudSyncBinding(updated);
                        Loc.ApplySettings(settings, throwOnSaveFailure: true);
                    }
                },
                enableBackgroundTimers: true);

            coordinator.RemoteChangesApplied += OnCloudRemoteChangesApplied;
            coordinator.StatusChanged += OnCloudStatusChanged;
            _cloudSyncCoordinator = coordinator;
            UpdateCloudConflictBadge(coordinator.CurrentSnapshot);
            UpdateSyncStatusBadge();
            SetDocumentControlsEnabled(_database != null);
            ShowSelectedIssue();
        }

        private void DisposeCloudAutoSync()
        {
            var coordinator = _cloudSyncCoordinator;
            _cloudSyncCoordinator = null;
            if (coordinator != null)
            {
                coordinator.RemoteChangesApplied -= OnCloudRemoteChangesApplied;
                coordinator.StatusChanged -= OnCloudStatusChanged;
                coordinator.Dispose();
            }

            UpdateCloudConflictBadge(null);
            UpdateSyncStatusBadge();
            if (!IsControlDisposingOrDisposed() && _database != null)
            {
                SetDocumentControlsEnabled(true);
            }
        }

        /// <summary>R4: non-blocking notice when only one auto-sync transport was kept running.</summary>
        private void ShowSyncTransportNotice(string notice)
        {
            if (!string.IsNullOrWhiteSpace(notice) && _statusInfoLabel != null && !IsControlDisposingOrDisposed())
            {
                _statusInfoLabel.Text = notice;
            }
        }

        private void OnCloudStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (!IsControlDisposingOrDisposed() && ReferenceEquals(sender, _cloudSyncCoordinator))
                {
                    UpdateCloudConflictBadge(snapshot);
                    UpdateSyncStatusBadge();
                    UpdateToolsButtonVisualState();
                    UpdateToolsButtonTooltip();
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        /// <summary>R3: shows the clickable Cloud conflict badge while retained conflict packages exist.</summary>
        private void UpdateCloudConflictBadge(ChannelSyncSnapshot snapshot)
        {
            if (_statusCloudConflictLabel == null || IsControlDisposingOrDisposed())
            {
                return;
            }

            var count = snapshot?.PendingConflictFiles?.Count ?? 0;
            _statusCloudConflictLabel.Visible = count > 0 && _cloudSyncCoordinator != null;
            _statusCloudConflictLabel.Text = count > 0 ? Loc.Format("CloudSync.ConflictBadge", count) : string.Empty;
            _statusCloudConflictLabel.ToolTipText = Loc.Get("Tip.CloudSync.ReviewConflicts");
        }

        private void RefreshCloudConflictBadge()
        {
            var coordinator = _cloudSyncCoordinator;
            UpdateCloudConflictBadge(coordinator == null
                ? null
                : new ChannelSyncSnapshot { PendingConflictFiles = coordinator.PendingConflictPackagePaths.ToList() });
        }

        private void ShowCloudConflictBadgeToolTip()
        {
            var owner = _statusCloudConflictLabel?.Owner;
            if (_toolTipDisposed || _toolTip == null || owner == null || owner.IsDisposed || !_statusCloudConflictLabel.Visible)
            {
                return;
            }

            var bounds = _statusCloudConflictLabel.Bounds;
            // Rich UiTheme tooltip (owner-drawn); placed above the status strip so it stays on screen.
            _toolTip.Show(Loc.Get("Tip.CloudSync.ReviewConflicts"), owner, bounds.Left, bounds.Top - 96, 8000);
        }

        private void HideCloudConflictBadgeToolTip()
        {
            var owner = _statusCloudConflictLabel?.Owner;
            if (!_toolTipDisposed && _toolTip != null && owner != null && !owner.IsDisposed)
            {
                _toolTip.Hide(owner);
            }
        }

        /// <summary>
        /// R3: opens the oldest retained Cloud conflict package in Sync Conflict Preview (Keep Local /
        /// Accept Incoming), then lets the coordinator clean up resolved packages and schedule a push.
        /// </summary>
        private void ResolveNextCloudConflict()
        {
            HideCloudConflictBadgeToolTip();
            var coordinator = _cloudSyncCoordinator;
            if (coordinator == null || _syncService == null || _database == null)
            {
                return;
            }

            var path = coordinator.PendingConflictPackagePaths.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(path))
            {
                coordinator.CompleteConflictResolution(null);
                if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Get("CloudSync.ConflictsNoneLeft");
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = coordinator.AnalyzePendingConflict(path);
                if (!analysis.Items.Any(item => item.Kind == SyncItemActionKind.Conflict))
                {
                    var left = coordinator.CompleteConflictResolution(null);
                    if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Format("CloudSync.ConflictsReviewedNotice", left);
                    return;
                }

                using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                    DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                {
                    if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                        analysis = null;
                        var remaining = coordinator.CompleteConflictResolution(mergeDialog.MergeResult);
                        ReloadIssues();
                        if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Format("CloudSync.ConflictsReviewedNotice", remaining);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private void OnCloudRemoteChangesApplied(object sender, ChannelSyncRunResult runResult)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (IsControlDisposingOrDisposed() || _database == null)
                {
                    return;
                }

                ReloadIssues();
                if (_statusInfoLabel != null && runResult != null)
                {
                    var conflictSuffix = runResult.ConflictsDeferred > 0
                        ? " · " + Loc.Format("Channel.StatusConflicts", runResult.ConflictsDeferred)
                        : string.Empty;
                    _statusInfoLabel.Text = Loc.Format(
                        "CloudSync.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix);
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        private void OnOneDriveRemoteChangesApplied(object sender, ChannelSyncRunResult runResult)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (IsControlDisposingOrDisposed() || _database == null)
                {
                    return;
                }

                ReloadIssues();
                if (_statusInfoLabel != null && runResult != null)
                {
                    var conflictSuffix = runResult.ConflictsDeferred > 0
                        ? " · " + Loc.Format("Channel.StatusConflicts", runResult.PendingConflictFiles.Count)
                        : string.Empty;
                    var highlightSuffix = runResult.ActorHighlights != null && runResult.ActorHighlights.Count > 0
                        ? " · " + string.Join(", ", runResult.ActorHighlights.Take(3))
                        : string.Empty;
                    _statusInfoLabel.Text = Loc.Format(
                        "Channel.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix) + highlightSuffix;
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        private void UpdateSyncStatusBadge(ChannelSyncSnapshot snapshot = null)
        {
            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (_statusSyncLabel != null)
            {
                var cloudCoordinator = _cloudSyncCoordinator;
                var cloudSnap = cloudCoordinator?.CurrentSnapshot;
                if (_database != null && cloudCoordinator != null && cloudSnap != null)
                {
                    _statusSyncLabel.Visible = true;
                    switch (cloudSnap.Status)
                    {
                        case ChannelAutoSyncStatus.Syncing:
                            _statusSyncLabel.Text = Loc.Get("Revit.CloudBadgeSyncing");
                            _statusSyncLabel.LinkColor = UiTheme.BrandDark;
                            _statusSyncLabel.ForeColor = UiTheme.BrandDark;
                            break;
                        case ChannelAutoSyncStatus.Conflict:
                            _statusSyncLabel.Text = Loc.Format("Revit.CloudBadgeConflicts", Math.Max(1, cloudSnap.PendingConflictFiles.Count));
                            _statusSyncLabel.LinkColor = UiTheme.Warn;
                            _statusSyncLabel.ForeColor = UiTheme.Warn;
                            break;
                        case ChannelAutoSyncStatus.Error:
                            _statusSyncLabel.Text = Loc.Get("Revit.CloudBadgeError");
                            _statusSyncLabel.LinkColor = UiTheme.Danger;
                            _statusSyncLabel.ForeColor = UiTheme.Danger;
                            break;
                        case ChannelAutoSyncStatus.Offline:
                            _statusSyncLabel.Text = cloudSnap.PendingOutboxCount > 0
                                ? Loc.Format("CloudSync.OfflinePendingSummary", cloudSnap.PendingOutboxCount)
                                : Loc.Get("Revit.CloudBadgeOffline");
                            _statusSyncLabel.LinkColor = cloudSnap.PendingOutboxCount > 0 ? UiTheme.Warn : UiTheme.Ink3;
                            _statusSyncLabel.ForeColor = cloudSnap.PendingOutboxCount > 0 ? UiTheme.Warn : UiTheme.Ink3;
                            break;
                        case ChannelAutoSyncStatus.Disabled:
                            _statusSyncLabel.Text = Loc.Get("CloudSync.StatusBarManual");
                            _statusSyncLabel.LinkColor = UiTheme.Ink3;
                            _statusSyncLabel.ForeColor = UiTheme.Ink3;
                            break;
                        default:
                            var cloudTime = cloudSnap.LastSyncedAtUtc.HasValue
                                ? cloudSnap.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                                : "OK";
                            var revPart = cloudSnap.LastSnapshotRevision > 0
                                ? "rev #" + cloudSnap.LastSnapshotRevision.ToString(CultureInfo.InvariantCulture) + " · "
                                : string.Empty;
                            var targetTag = cloudCoordinator.Binding?.ShortTargetTag;
                            var syncedArg = !string.IsNullOrWhiteSpace(targetTag)
                                ? targetTag + " · " + revPart + cloudTime
                                : revPart + cloudTime;
                            _statusSyncLabel.Text = Loc.Format("Revit.CloudBadgeSynced", syncedArg);
                            _statusSyncLabel.LinkColor = UiTheme.Success;
                            _statusSyncLabel.ForeColor = UiTheme.Success;
                            break;
                    }

                    _statusSyncLabel.ToolTipText = string.Empty;
                }
                else
                {
                    var odSnap = _oneDriveSyncCoordinator != null
                        ? (snapshot ?? _oneDriveSyncCoordinator.CurrentSnapshot)
                        : null;
                    if (_database == null || _oneDriveSyncCoordinator == null || odSnap == null)
                    {
                        _statusSyncLabel.Visible = false;
                        _statusSyncLabel.Text = string.Empty;
                        _statusSyncLabel.ToolTipText = string.Empty;
                    }
                    else
                    {
                        _statusSyncLabel.Visible = true;
                        var timeText = odSnap.LastSyncedAtUtc.HasValue
                            ? odSnap.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                            : string.Empty;

                        switch (odSnap.Status)
                        {
                            case ChannelAutoSyncStatus.Syncing:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusSyncing");
                                _statusSyncLabel.LinkColor = UiTheme.BrandDark;
                                _statusSyncLabel.ForeColor = UiTheme.BrandDark;
                                break;
                            case ChannelAutoSyncStatus.Conflict:
                                _statusSyncLabel.Text = Loc.Format("Channel.StatusConflicts", Math.Max(1, odSnap.PendingConflictFiles.Count));
                                _statusSyncLabel.LinkColor = UiTheme.Warn;
                                _statusSyncLabel.ForeColor = UiTheme.Warn;
                                break;
                            case ChannelAutoSyncStatus.Offline:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusOffline");
                                _statusSyncLabel.LinkColor = UiTheme.Ink3;
                                _statusSyncLabel.ForeColor = UiTheme.Ink3;
                                break;
                            case ChannelAutoSyncStatus.Disabled:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusManual");
                                _statusSyncLabel.LinkColor = UiTheme.Ink3;
                                _statusSyncLabel.ForeColor = UiTheme.Ink3;
                                break;
                            case ChannelAutoSyncStatus.Error:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusError");
                                _statusSyncLabel.LinkColor = UiTheme.Danger;
                                _statusSyncLabel.ForeColor = UiTheme.Danger;
                                break;
                            default:
                                _statusSyncLabel.Text = Loc.Format("Channel.StatusSynced", timeText).Trim();
                                _statusSyncLabel.LinkColor = UiTheme.Success;
                                _statusSyncLabel.ForeColor = UiTheme.Success;
                                break;
                        }

                        _statusSyncLabel.ToolTipText = string.Empty;
                    }
                }
            }

            UpdateToolsButtonVisualState();
            UpdateToolsButtonTooltip();
        }

        private void ShowSyncStatusBadgeToolTip()
        {
            var owner = _statusSyncLabel?.Owner;
            if (_toolTipDisposed || _toolTip == null || owner == null || owner.IsDisposed || !_statusSyncLabel.Visible)
            {
                return;
            }

            string tip = null;
            if (_cloudSyncCoordinator != null)
            {
                GetSyncIndicatorState(out _, out var statusLine);
                var cloudSnap = _cloudSyncCoordinator.CurrentSnapshot;
                var detail = statusLine;
                if (!string.IsNullOrWhiteSpace(cloudSnap?.LastError) &&
                    (string.IsNullOrWhiteSpace(detail) || !detail.Contains(cloudSnap.LastError)))
                {
                    detail = string.IsNullOrWhiteSpace(detail)
                        ? cloudSnap.LastError
                        : detail + " · " + cloudSnap.LastError;
                }

                tip = Loc.Get("Tip.CloudDirectStatus");
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    tip += Environment.NewLine + "💡 " + detail;
                }
            }
            else if (_oneDriveSyncCoordinator != null)
            {
                var odSnap = _oneDriveSyncCoordinator.CurrentSnapshot;
                var detail = string.IsNullOrWhiteSpace(odSnap?.LastError)
                    ? (_oneDriveSyncCoordinator.Binding?.FolderPath ?? string.Empty)
                    : odSnap.LastError;
                tip = Loc.Get("Tip.OneDriveStatusBadge");
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    tip += Environment.NewLine + "💡 " + detail;
                }
            }

            if (string.IsNullOrWhiteSpace(tip))
            {
                return;
            }

            var bounds = _statusSyncLabel.Bounds;
            _toolTip.Show(tip, owner, Math.Max(4, bounds.Left), bounds.Top - 104, 8000);
        }

        private void HideSyncStatusBadgeToolTip()
        {
            var owner = _statusSyncLabel?.Owner;
            if (!_toolTipDisposed && _toolTip != null && owner != null && !owner.IsDisposed)
            {
                _toolTip.Hide(owner);
            }
        }
    }
}
