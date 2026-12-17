using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Templates;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    internal sealed partial class RevitIssueManagerControl : UserControl
    {
        private enum QuickViewMode
        {
            All = 0,
            MyIssues = 1,
            Open = 2,
            InReview = 3,
            Watching = 4
        }

        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private readonly IHostViewerBridge _bridge;
        private readonly SynchronizationContext _uiSyncContext;
        private readonly Dictionary<Guid, Image> _thumbnailCache = new Dictionary<Guid, Image>();
        private readonly List<Issue> _allIssues = new List<Issue>();
        private readonly List<Issue> _filteredIssues = new List<Issue>();
        private Dictionary<Guid, int> _commentCounts = new Dictionary<Guid, int>();
        private IList<TeamActivityItem> _recentActivities = new List<TeamActivityItem>();
        private IDictionary<Guid, IssueLatestActivitySummary> _latestActivityByIssue = new Dictionary<Guid, IssueLatestActivitySummary>();
        private ActivityReadStateStore _activityReadStore;
        private ActivityNotificationPopoverHost _activityPopoverHost;

        private string _modelKey = string.Empty;
        private string _modelDisplayName = string.Empty;
        private IssueDatabase _database;
        private IssueImageService _imageService;
        private IssueAttachmentService _attachmentService;
        private IssueSyncService _syncService;
        private OneDriveAutoSyncCoordinator _syncCoordinator;
        private CloudSyncCoordinator _cloudSyncCoordinator;
        private readonly object _cloudBindingSaveGate = new object();

        private QuickViewMode _activeQuickView = QuickViewMode.All;
        private bool _suppressFilterEvents;
        private bool _suppressSelectionEvents;
        private Guid? _selectedIssueId;
        private Issue _pressedViewpointIssue;
        private System.Windows.Forms.Timer _toastClearTimer;
        private readonly System.Windows.Forms.Timer _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 175 };
        private sealed class Win32OwnerWindow : IWin32Window
        {
            public IntPtr Handle { get; }
            public Win32OwnerWindow(IntPtr handle) => Handle = handle;
        }

        private IWin32Window ResolveDialogOwner()
        {
            var form = FindForm();
            if (form != null && !form.IsDisposed)
            {
                return form;
            }

            try
            {
                var mainHandle = Process.GetCurrentProcess().MainWindowHandle;
                if (mainHandle != IntPtr.Zero)
                {
                    return new Win32OwnerWindow(mainHandle);
                }
            }
            catch
            {
            }

            return null;
        }

        private volatile bool _needsRefreshOnShow;
        private volatile bool _syncNowInFlight;
        private object _activeSyncRunToken;
        private bool _isSectionBoxActive;
        private Guid? _sectionBoxIssueId;
        private double _lastSectionBoxRadiusMeters = 3.0;
        private bool _lastSectionBoxFitElements;
        private MentionAutocompleteHelper _replyMentionHelper;

        public Issue SelectedIssue
        {
            get
            {
                if (!_selectedIssueId.HasValue)
                {
                    return null;
                }

                return _filteredIssues.FirstOrDefault(i => i.Id == _selectedIssueId.Value)
                    ?? _allIssues.FirstOrDefault(i => i.Id == _selectedIssueId.Value);
            }
        }

        public RevitIssueManagerControl(IHostViewerBridge bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _uiSyncContext = SynchronizationContext.Current;
            Loc.EnsureInitialized();

            BuildLayout();
            _replyMentionHelper = new MentionAutocompleteHelper(
                _replyBox,
                () => TeamDirectoryScope);
            _searchDebounceTimer.Tick += (s, e) =>
            {
                _searchDebounceTimer.Stop();
                RefreshFilteredList();
            };
            PopulateFilterCombos();
            DesktopAuthService.Initialize();
            DesktopAuthService.SessionChanged += OnDesktopAuthSessionChanged;
            ApplyLocalizedTexts();
            ApplyResponsiveLayouts();

            Loc.LanguageChanged += OnLanguageChanged;
            HandleCreated += (s, e) => FlushDeferredRefreshOnShow();
            VisibleChanged += (s, e) =>
            {
                if (Visible)
                {
                    FlushDeferredRefreshOnShow();
                }
            };

            _toastClearTimer = new System.Windows.Forms.Timer { Interval = 4500 };
            _toastClearTimer.Tick += (s, e) =>
            {
                _toastClearTimer.Stop();
                if (_toastLabel != null)
                {
                    _toastLabel.Visible = false;
                }
            };

            AttachToDocument(string.Empty, string.Empty);
        }

        public void AttachToDocument(string modelKey, string modelDisplayName)
        {
            var normalizedKey = modelKey ?? string.Empty;
            var normalizedName = modelDisplayName ?? string.Empty;

            if (_database != null
                && string.Equals(_modelKey, normalizedKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_modelDisplayName, normalizedName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DetachCurrentDatabase();

            _modelKey = normalizedKey;
            _modelDisplayName = normalizedName;

            if (string.IsNullOrWhiteSpace(_modelKey))
            {
                _docNameLabel.Text = string.IsNullOrWhiteSpace(_modelDisplayName) ? "—" : _modelDisplayName;
                UpdateDocNameTooltip();
                _connectBannerLabel.Text = Loc.Get("Revit.SaveModelHint");
                _connectBannerButton.Visible = false;
                _connectBannerPanel.Visible = true;
                SetInteractiveEnabled(false);
                UpdateSyncBadges(null, null);
                RefreshIssuesFromDatabase();
                return;
            }

            try
            {
                _docNameLabel.Text = string.IsNullOrWhiteSpace(_modelDisplayName)
                    ? Path.GetFileName(_modelKey)
                    : _modelDisplayName;
                UpdateDocNameTooltip();

                _database = new IssueDatabase(_modelKey, DatabaseStorageMode.LocalAppData, null, true);
                _imageService = new IssueImageService(_database);
                _attachmentService = new IssueAttachmentService(_database);
                _syncService = new IssueSyncService(_database, _imageService, _attachmentService);

                SetInteractiveEnabled(true);
                InitializeSyncCoordinator();
                InitializeCloudSyncCoordinator();
                RefreshIssuesFromDatabase();
            }
            catch (Exception ex)
            {
                DetachCurrentDatabase();
                SetInteractiveEnabled(false);
                _connectBannerLabel.Text = ex.Message;
                _connectBannerButton.Visible = false;
                _connectBannerPanel.Visible = true;
                UpdateSyncBadges(null, null);
                RefreshIssuesFromDatabase();
            }
        }

        public async void TriggerSyncNow(bool showFeedbackDialog)
        {
            if (_database == null)
            {
                if (showFeedbackDialog)
                {
                    MessageBox.Show(ResolveDialogOwner(), Loc.Get("Revit.SaveModelHint"), Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                return;
            }

            if (_syncCoordinator == null && _cloudSyncCoordinator == null)
            {
                ShowCloudSyncDialog();
                return;
            }

            if (_syncNowInFlight)
            {
                return;
            }

            _syncNowInFlight = true;
            var expectedDatabase = _database;
            var expectedModelKey = _modelKey;
            var runToken = new object();
            _activeSyncRunToken = runToken;
            var oneDriveCoordinator = _syncCoordinator;
            var cloudCoordinator = _cloudSyncCoordinator;
            ShowToast(Loc.Get("CloudSync.SyncingStatus"), isWarning: false);

            try
            {
                var result = await Task.Run(() =>
                {
                    var added = 0;
                    var updated = 0;
                    var deleted = 0;
                    var comments = 0;
                    var images = 0;
                    var attachments = 0;
                    var conflicts = 0;
                    var conflictFiles = new List<string>();
                    var actorHighlights = new List<string>();
                    var errors = new List<string>();

                    if (oneDriveCoordinator != null)
                    {
                        var oneDriveRes = oneDriveCoordinator.SyncNow(false);
                        if (!string.IsNullOrWhiteSpace(oneDriveRes.ErrorMessage))
                        {
                            errors.Add(oneDriveRes.ErrorMessage);
                        }
                        else
                        {
                            added += oneDriveRes.AddedCount;
                            updated += oneDriveRes.UpdatedCount;
                            deleted += oneDriveRes.DeletedCount;
                            comments += oneDriveRes.CommentsAppended;
                            images += oneDriveRes.ImagesAdded;
                            attachments += oneDriveRes.AttachmentsAdded;
                            conflicts += oneDriveRes.ConflictsDeferred;
                            if (oneDriveRes.PendingConflictFiles != null)
                            {
                                conflictFiles.AddRange(oneDriveRes.PendingConflictFiles);
                            }
                            if (oneDriveRes.ActorHighlights != null)
                            {
                                actorHighlights.AddRange(oneDriveRes.ActorHighlights);
                            }
                        }
                    }

                    if (cloudCoordinator != null)
                    {
                        var cloudRes = cloudCoordinator.SyncNow(false);
                        if (!string.IsNullOrWhiteSpace(cloudRes.ErrorMessage))
                        {
                            errors.Add(cloudRes.ErrorMessage);
                        }
                        else
                        {
                            added += cloudRes.AddedCount;
                            updated += cloudRes.UpdatedCount;
                            deleted += cloudRes.DeletedCount;
                            comments += cloudRes.CommentsAppended;
                            images += cloudRes.ImagesAdded;
                            attachments += cloudRes.AttachmentsAdded;
                            conflicts += cloudRes.ConflictsDeferred;
                            if (cloudRes.PendingConflictFiles != null)
                            {
                                conflictFiles.AddRange(cloudRes.PendingConflictFiles);
                            }
                            if (cloudRes.ActorHighlights != null)
                            {
                                actorHighlights.AddRange(cloudRes.ActorHighlights);
                            }
                        }
                    }

                    return new
                    {
                        Added = added,
                        Updated = updated,
                        Deleted = deleted,
                        Comments = comments,
                        Images = images,
                        Attachments = attachments,
                        Conflicts = conflicts,
                        ConflictFiles = conflictFiles,
                        ActorHighlights = actorHighlights,
                        Errors = errors
                    };
                });

                if (IsDisposed
                    || Disposing
                    || !ReferenceEquals(_activeSyncRunToken, runToken)
                    || !ReferenceEquals(_database, expectedDatabase)
                    || !string.Equals(_modelKey, expectedModelKey, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                InvokeIfRequired(() =>
                {
                    if (IsDisposed
                        || Disposing
                        || !ReferenceEquals(_activeSyncRunToken, runToken)
                        || !ReferenceEquals(_database, expectedDatabase)
                        || !string.Equals(_modelKey, expectedModelKey, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    if (result.Errors.Count > 0 && result.Added + result.Updated + result.Deleted + result.Comments + result.Images + result.Attachments == 0)
                    {
                        var combinedErr = string.Join(Environment.NewLine, result.Errors);
                        ShowToast(combinedErr, isWarning: true);
                        if (showFeedbackDialog)
                        {
                            MessageBox.Show(ResolveDialogOwner(), combinedErr, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }

                        return;
                    }

                    if (result.Added + result.Updated + result.Deleted + result.Comments + result.Images + result.Attachments > 0)
                    {
                        RefreshIssuesFromDatabase();
                    }
                    else
                    {
                        RefreshSyncBadges();
                    }

                    var conflictSuffix = result.Conflicts > 0
                        ? " · " + Loc.Format("Channel.StatusConflicts", Math.Max(result.Conflicts, result.ConflictFiles.Count))
                        : string.Empty;
                    var distinctActors = result.ActorHighlights
                        .Where(a => !string.IsNullOrWhiteSpace(a))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(3)
                        .ToList();
                    var highlightSuffix = distinctActors.Count > 0
                        ? " · " + string.Join(", ", distinctActors)
                        : string.Empty;
                    var msg = Loc.Format("Channel.SyncedNotice", result.Added, result.Updated, result.Deleted, conflictSuffix) + highlightSuffix;
                    if (result.Errors.Count > 0)
                    {
                        msg += Environment.NewLine + string.Join("; ", result.Errors);
                    }

                    ShowToast(msg, isWarning: result.Conflicts > 0 || result.Errors.Count > 0);

                    if (showFeedbackDialog)
                    {
                        MessageBox.Show(ResolveDialogOwner(), msg, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }

                    if (result.ConflictFiles.Count > 0)
                    {
                        OpenConflictReview(result.ConflictFiles[0]);
                    }
                });
            }
            catch (Exception ex)
            {
                if (!IsDisposed
                    && !Disposing
                    && !(ex is OperationCanceledException)
                    && ReferenceEquals(_activeSyncRunToken, runToken)
                    && ReferenceEquals(_database, expectedDatabase)
                    && string.Equals(_modelKey, expectedModelKey, StringComparison.OrdinalIgnoreCase))
                {
                    InvokeIfRequired(() =>
                    {
                        if (IsDisposed
                            || Disposing
                            || !ReferenceEquals(_activeSyncRunToken, runToken)
                            || !ReferenceEquals(_database, expectedDatabase)
                            || !string.Equals(_modelKey, expectedModelKey, StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        ShowToast(ex.Message, isWarning: true);
                        if (showFeedbackDialog)
                        {
                            MessageBox.Show(ResolveDialogOwner(), ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    });
                }
            }
            finally
            {
                if (ReferenceEquals(_activeSyncRunToken, runToken))
                {
                    _activeSyncRunToken = null;
                    _syncNowInFlight = false;
                }
            }
        }

        public void ShowCloudSyncDialog()
        {
            if (_database == null || _syncService == null)
            {
                MessageBox.Show(this, Loc.Get("Revit.SaveModelHint"), Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new RevitCloudSyncDialog(
                _database,
                _syncService,
                _modelKey,
                _modelDisplayName,
                _cloudSyncCoordinator,
                _bridge.ActiveCoordinateMode))
            {
                dialog.ShowDialog(ResolveDialogOwner());
                if (dialog.ChannelConfigChanged)
                {
                    // R4: OneDrive was switched to Manual so Cloud Auto-Sync could be enabled.
                    InitializeSyncCoordinator();
                    ShowToast(Loc.Get("SyncTransport.SwitchedOneDriveToManualNotice"), isWarning: false);
                }

                if (dialog.CloudConfigChanged)
                {
                    SyncActiveCoordinateModeFromBindings();
                    InitializeCloudSyncCoordinator();
                }

                if (dialog.DatabaseModified)
                {
                    RefreshIssuesFromDatabase();
                }
            }
        }

        private string TeamDirectoryScope => TeamDirectoryService.GetDirectoryScope(
            _database == null ? null : Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash),
            _syncCoordinator?.Binding?.FolderPath);

        public void ShowOneDriveChannelDialog()
        {
            if (_database == null)
            {
                MessageBox.Show(this, Loc.Get("Revit.SaveModelHint"), Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var settingsForUi = Loc.GetCurrentSettings();
            var currentBinding = settingsForUi.FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (!SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settingsForUi, currentBinding))
                return;
            using (var dialog = new RevitOneDriveChannelDialog(currentBinding))
            {
                if (dialog.ShowDialog(ResolveDialogOwner()) != DialogResult.OK)
                {
                    return;
                }

                if (dialog.DisconnectRequested)
                {
                    DisconnectChannelBinding();
                    return;
                }

                ConnectChannelFolder(
                    dialog.ResultFolderPath,
                    dialog.ResultCoordinateMode,
                    dialog.ResultAutoSyncEnabled);
            }
        }

        public void NotifyExternalJumpResult(HostJumpResult result, Guid? requestedIssueId = null, string documentKey = null)
        {
            if (result == null)
            {
                return;
            }

            InvokeIfRequired(() =>
            {
                if (documentKey != null && !string.Equals(documentKey, _bridge.ActiveDocumentKey, StringComparison.OrdinalIgnoreCase))
                    return;
                _isSectionBoxActive = result.IsSectionBoxActive;
                _sectionBoxIssueId = result.IsSectionBoxActive ? requestedIssueId ?? _sectionBoxIssueId : null;
                UpdateSectionBoxButtonStyle();
                ShowToast(result.Message, isWarning: !result.Succeeded);
            });
        }

        private void ConnectChannelFolder(string folderPath, CoordinateSystemMode coordMode, bool autoSync)
        {
            // R4: only one auto-sync transport per model; Cloud Sync must switch to Manual first.
            if (!SyncTransportPrompt.ConfirmSingleAutoSyncTransport(ResolveDialogOwner(), Loc.Get("Revit.PaneTitle"), _database, SyncTransportKind.OneDrive, autoSync, out var switchedCloud))
            {
                return;
            }

            if (switchedCloud)
            {
                InitializeCloudSyncCoordinator();
                ShowToast(Loc.Get("SyncTransport.SwitchedCloudToManualNotice"), isWarning: false);
            }

            try
            {
                var projectName = string.IsNullOrWhiteSpace(_modelDisplayName)
                    ? Path.GetFileName(folderPath)
                    : Path.GetFileNameWithoutExtension(_modelDisplayName);

                var metadata = OneDriveSyncChannelStore.CreateOrOpenChannel(
                    folderPath,
                    projectName,
                    coordMode,
                    Loc.ResolveActorName());

                var existingPackages = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(folderPath);
                var existingBinding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);

                var binding = new OneDriveSyncBinding
                {
                    DatabaseId = _database.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = _database.ModelKeyHash,
                    ChannelId = metadata.ChannelId,
                    FolderPath = folderPath,
                    AutoSyncEnabled = autoSync,
                    CoordinateMode = coordMode,
                    LastPushWatermarkUtc = existingBinding != null && existingBinding.ChannelId == metadata.ChannelId
                        ? existingBinding.LastPushWatermarkUtc
                        : null
                };

                var settings = Loc.GetCurrentSettings();
                settings.UpsertOneDriveBinding(binding);
                Loc.ApplySettings(settings, true);

                try
                {
                    TeamDirectoryService.SyncWithChannelFolder(folderPath, applyMatchedSelfToSettings: true);
                }
                catch
                {
                }

                InitializeSyncCoordinator();

                ChannelSyncRunResult initialRun = null;
                if (_syncCoordinator != null)
                {
                    initialRun = _syncCoordinator.PullPendingNow();
                    if (existingPackages.Count == 0 && _database.GetAll().Any(i => i.IsPublished))
                    {
                        if (_syncCoordinator.PushPendingNow(forceFullBaseline: true))
                        {
                            initialRun.PushedDelta = true;
                        }
                    }
                }

                RefreshIssuesFromDatabase();

                if (initialRun != null)
                {
                    var notice = Loc.Format(
                        "Channel.ConnectedNotice",
                        metadata.ProjectName,
                        initialRun.AddedCount,
                        initialRun.UpdatedCount,
                        initialRun.DeletedCount);
                    ShowToast(notice, isWarning: initialRun.PendingConflictFiles.Count > 0);
                    if (initialRun.PendingConflictFiles.Count > 0)
                    {
                        OpenConflictReview(initialRun.PendingConflictFiles[0]);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DisconnectChannelBinding()
        {
            if (_database == null)
            {
                return;
            }

            DisposeSyncCoordinator();
            var settings = Loc.GetCurrentSettings();
            settings.RemoveOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            Loc.ApplySettings(settings, true);

            SyncActiveCoordinateModeFromBindings();
            RefreshSyncBadges();
            ApplyConnectBannerVisibility();
            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
        }

        private void SyncActiveCoordinateModeFromBindings()
        {
            if (_database == null)
            {
                _bridge.ActiveCoordinateMode = CoordinateSystemMode.Shared;
                return;
            }

            var settings = Loc.GetCurrentSettings();
            var cloudBinding = settings.FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (cloudBinding != null
                && cloudBinding.IsConfigured
                && !string.IsNullOrWhiteSpace(cloudBinding.CoordinateMode)
                && Enum.TryParse<CoordinateSystemMode>(cloudBinding.CoordinateMode.Trim(), true, out var cloudMode))
            {
                _bridge.ActiveCoordinateMode = cloudMode;
                return;
            }

            var oneDriveBinding = settings.FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (oneDriveBinding != null
                && oneDriveBinding.ChannelId != Guid.Empty
                && !string.IsNullOrWhiteSpace(oneDriveBinding.FolderPath))
            {
                _bridge.ActiveCoordinateMode = oneDriveBinding.CoordinateMode;
                return;
            }

            _bridge.ActiveCoordinateMode = CoordinateSystemMode.Shared;
        }

        private void InitializeCloudSyncCoordinator()
        {
            DisposeCloudSyncCoordinator();
            if (_database == null || _syncService == null)
            {
                RefreshSyncBadges();
                ApplyConnectBannerVisibility();
                return;
            }

            // R4: a dual auto-sync left in settings downgrades OneDrive; restart it in manual mode.
            var transportNotice = SyncTransportPrompt.EnforceOnStartup(_database);
            if (transportNotice != null)
            {
                ShowToast(transportNotice, isWarning: true);
                if (_syncCoordinator != null)
                {
                    InitializeSyncCoordinator();
                }
            }

            SyncActiveCoordinateModeFromBindings();

            var binding = Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || !binding.IsConfigured)
            {
                SetInteractiveEnabled(_database != null);
                RenderSelectedIssueDetails();
                RefreshSyncBadges();
                ApplyConnectBannerVisibility();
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
                        try
                        {
                            var settings = Loc.GetCurrentSettings();
                            SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                            settings.UpsertCloudSyncBinding(updated);
                            Loc.ApplySettings(settings, throwOnSaveFailure: true);
                        }
                        catch
                        {
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(updated?.CoordinateMode)
                        && Enum.TryParse<CoordinateSystemMode>(updated.CoordinateMode.Trim(), true, out var syncedMode)
                        && _bridge.ActiveCoordinateMode != syncedMode)
                    {
                        _bridge.ActiveCoordinateMode = syncedMode;
                        InvokeIfRequired(() =>
                        {
                            RefreshSyncBadges();
                            RenderSelectedIssueDetails();
                            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
                        });
                    }
                },
                enableBackgroundTimers: true,
                sourceHostLabel: "Revit",
                coordinateMode: _bridge.ActiveCoordinateMode);

            coordinator.StatusChanged += CloudSyncCoordinator_StatusChanged;
            coordinator.RemoteChangesApplied += CloudSyncCoordinator_RemoteChangesApplied;
            _cloudSyncCoordinator = coordinator;
            SetInteractiveEnabled(_database != null);
            RenderSelectedIssueDetails();
            RefreshSyncBadges();
            ApplyConnectBannerVisibility();
            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
        }

        private void DisposeCloudSyncCoordinator()
        {
            var coordinator = _cloudSyncCoordinator;
            _cloudSyncCoordinator = null;
            if (coordinator == null)
            {
                return;
            }

            coordinator.StatusChanged -= CloudSyncCoordinator_StatusChanged;
            coordinator.RemoteChangesApplied -= CloudSyncCoordinator_RemoteChangesApplied;
            try
            {
                coordinator.Dispose();
            }
            catch
            {
            }
        }

        private void CloudSyncCoordinator_StatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            InvokeIfRequired(RefreshSyncBadges);
        }

        private void CloudSyncCoordinator_RemoteChangesApplied(object sender, ChannelSyncRunResult result)
        {
            if (!IsHandleCreated && _uiSyncContext == null)
            {
                _needsRefreshOnShow = true;
                return;
            }

            InvokeIfRequired(() =>
            {
                _needsRefreshOnShow = false;
                RefreshIssuesFromDatabase();
                if (result != null && result.AddedCount + result.UpdatedCount + result.DeletedCount + result.CommentsAppended > 0)
                {
                    var highlightSuffix = result.ActorHighlights != null && result.ActorHighlights.Count > 0
                        ? " · " + string.Join(", ", result.ActorHighlights.Take(3))
                        : string.Empty;
                    ShowToast(Loc.Format(
                        "CloudSync.SyncedNotice",
                        result.AddedCount,
                        result.UpdatedCount,
                        result.DeletedCount,
                        string.Empty) + highlightSuffix);
                }
            });
        }

        private void InitializeSyncCoordinator()
        {
            DisposeSyncCoordinator();
            if (_database == null || _syncService == null)
            {
                UpdateSyncBadges(null, null);
                ApplyConnectBannerVisibility();
                return;
            }

            // R4: never run Cloud + OneDrive auto-sync together (Cloud wins; OneDrive becomes manual).
            var transportNotice = SyncTransportPrompt.EnforceOnStartup(_database);
            if (transportNotice != null)
            {
                ShowToast(transportNotice, isWarning: true);
            }

            var binding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || binding.ChannelId == Guid.Empty || string.IsNullOrWhiteSpace(binding.FolderPath))
            {
                UpdateSyncBadges(null, null);
                ApplyConnectBannerVisibility();
                return;
            }

            _bridge.ActiveCoordinateMode = binding.CoordinateMode;

            _syncCoordinator = new OneDriveAutoSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName,
                updated =>
                {
                    try
                    {
                        var s = Loc.GetCurrentSettings();
                        SyncTransportPolicy.PreserveStoredAutoSyncMode(s, updated);
                        s.UpsertOneDriveBinding(updated);
                        Loc.ApplySettings(s, true);
                    }
                    catch
                    {
                    }
                },
                enableBackgroundTimers: true);

            _syncCoordinator.StatusChanged += SyncCoordinator_StatusChanged;
            _syncCoordinator.RemoteChangesApplied += SyncCoordinator_RemoteChangesApplied;
            RefreshSyncBadges();
            ApplyConnectBannerVisibility();
        }

        private void SyncCoordinator_StatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            InvokeIfRequired(RefreshSyncBadges);
        }

        private void SyncCoordinator_RemoteChangesApplied(object sender, ChannelSyncRunResult result)
        {
            if (!IsHandleCreated && _uiSyncContext == null)
            {
                _needsRefreshOnShow = true;
                return;
            }

            InvokeIfRequired(() =>
            {
                _needsRefreshOnShow = false;
                RefreshIssuesFromDatabase();
                if (result != null && result.AddedCount + result.UpdatedCount + result.DeletedCount + result.CommentsAppended > 0)
                {
                    var highlightSuffix = result.ActorHighlights != null && result.ActorHighlights.Count > 0
                        ? " · " + string.Join(", ", result.ActorHighlights.Take(3))
                        : string.Empty;
                    ShowToast(Loc.Format(
                        "Channel.SyncedNotice",
                        result.AddedCount,
                        result.UpdatedCount,
                        result.DeletedCount,
                        string.Empty) + highlightSuffix);
                }
            });
        }

        private void FlushDeferredRefreshOnShow()
        {
            if (!_needsRefreshOnShow || IsDisposed || Disposing)
            {
                return;
            }

            _needsRefreshOnShow = false;
            RefreshIssuesFromDatabase();
        }

        private void DetachCurrentDatabase()
        {
            _activeSyncRunToken = null;
            _syncNowInFlight = false;
            _searchDebounceTimer.Stop();
            _isSectionBoxActive = false;
            _sectionBoxIssueId = null;
            UpdateSectionBoxButtonStyle();
            DisposeSyncCoordinator();
            DisposeCloudSyncCoordinator();
            ClearThumbnailCache();
            _recentActivities = new List<TeamActivityItem>();
            _latestActivityByIssue = new Dictionary<Guid, IssueLatestActivitySummary>();
            _activityReadStore = null;
            UpdateActivityButtonBadge();
            _syncService = null;
            _attachmentService = null;
            _imageService = null;
            if (_database != null)
            {
                try
                {
                    _database.Dispose();
                }
                catch
                {
                }

                _database = null;
            }
        }

        private void DisposeSyncCoordinator()
        {
            if (_syncCoordinator == null)
            {
                return;
            }

            _syncCoordinator.StatusChanged -= SyncCoordinator_StatusChanged;
            _syncCoordinator.RemoteChangesApplied -= SyncCoordinator_RemoteChangesApplied;
            try
            {
                _syncCoordinator.Dispose();
            }
            catch
            {
            }

            _syncCoordinator = null;
        }

        private void RefreshIssuesFromDatabase()
        {
            ClearThumbnailCache();
            _allIssues.Clear();
            _commentCounts.Clear();

            if (_database != null)
            {
                try
                {
                    var items = _database.GetAll() ?? new List<Issue>();
                    foreach (var issue in items.OrderByDescending(i => i.IssueNumber).ThenByDescending(i => i.CreatedAtUtc))
                    {
                        _allIssues.Add(issue);
                    }

                    var counts = _database.GetCommentCounts();
                    if (counts != null)
                    {
                        _commentCounts = new Dictionary<Guid, int>(counts);
                    }

                    EnsureActivityReadStore();
                    _recentActivities = _database.GetRecentTeamActivity(300);
                    _latestActivityByIssue = _database.GetLatestActivityByIssue(_recentActivities);
                }
                catch
                {
                }
            }

            UpdateActivityButtonBadge();
            UpdateQuickPillCounts();
            RefreshFilteredList();
        }

        private string[] ResolveCurrentUserIdentityTokens()
        {
            var settings = Loc.GetCurrentSettings();
            DesktopAuthService.TryGetActiveSession(out var cloudSession);
            var tokens = new List<string>
            {
                Environment.UserName,
                Loc.ResolveActorName(),
                cloudSession?.DisplayName,
                cloudSession?.Email,
                settings?.UserDisplayName,
                settings?.UserEmail
            };

            try
            {
                var doc = TeamDirectoryService.Load(TeamDirectoryScope);
                var self = TeamDirectoryService.FindSelfMember(doc);
                if (self != null)
                {
                    tokens.Add(self.DisplayName);
                    tokens.Add(self.Email);
                    tokens.Add(TeamDirectoryService.GetShortWindowsUser(self.WindowsUser));
                }
            }
            catch
            {
            }

            return tokens
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private IList<TeamMemberEntry> LoadTeamDirectoryMembersSafe()
        {
            try
            {
                return TeamDirectoryService.Load(TeamDirectoryScope)?.Members
                    ?? new List<TeamMemberEntry>();
            }
            catch
            {
                return Array.Empty<TeamMemberEntry>();
            }
        }

        private IssueParticipantRole ResolveCurrentUserRoleForIssue(
            Issue issue,
            IList<TeamMemberEntry> cachedMembers = null,
            bool? cachedIsAdmin = null,
            string[] cachedTokens = null)
        {
            var members = cachedMembers ?? LoadTeamDirectoryMembersSafe();
            var isAdmin = cachedIsAdmin ?? IsCurrentUserTeamAdmin();
            var tokens = cachedTokens ?? ResolveCurrentUserIdentityTokens();
            return RevitCoordinateMath.GetUserIssueRole(issue, members, isAdmin, tokens);
        }

        private bool IsCurrentUserTeamAdmin() => TeamDirectoryService.IsCurrentUserAdmin(null, TeamDirectoryScope);

        private bool IsCloudPullOnlyViewer()
        {
            if (_database == null)
            {
                return false;
            }

            var binding = _cloudSyncCoordinator?.Binding
                ?? Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            return SyncTransportPolicy.IsCloudBindingPullOnly(binding);
        }

        private bool IsEffectivelyReadOnly => _database == null || _database.IsReadOnly || IsCloudPullOnlyViewer();

        private bool CanPublishIssueInRevit(Issue issue)
        {
            return issue != null
                && !issue.IsPublished
                && !IsEffectivelyReadOnly
                && RevitCoordinateMath.CanChangeIssueVisibility(
                    IsCurrentUserTeamAdmin(),
                    issue,
                    true,
                    ResolveCurrentUserIdentityTokens());
        }

        private bool CanEditIssueInRevit(Issue issue)
        {
            return issue != null
                && !IsEffectivelyReadOnly
                && RevitCoordinateMath.CanEditIssueMetadata(
                    IsCurrentUserTeamAdmin(),
                    issue,
                    LoadTeamDirectoryMembersSafe(),
                    ResolveCurrentUserIdentityTokens());
        }

        private bool CanDeleteIssueInRevit(Issue issue)
        {
            return issue != null
                && !IsEffectivelyReadOnly
                && RevitCoordinateMath.CanDeleteIssueInNavisworks(
                    IsCurrentUserTeamAdmin(),
                    issue,
                    ResolveCurrentUserIdentityTokens());
        }

        private bool CanAttachMedia(Issue issue, IssueParticipantRole? role = null) => issue != null && !IsEffectivelyReadOnly &&
            (RevitCoordinateMath.CanAttachMediaInRevit(role ?? ResolveCurrentUserRoleForIssue(issue), IsCurrentUserTeamAdmin()) ||
             (!issue.IsPublished && RevitCoordinateMath.IsIssueDraftCreator(issue, ResolveCurrentUserIdentityTokens())));

        private void UpdateQuickPillCounts()
        {
            var allCount = _allIssues.Count;
            var teamMembers = LoadTeamDirectoryMembersSafe();
            var isAdmin = IsCurrentUserTeamAdmin();
            var userTokens = ResolveCurrentUserIdentityTokens();
            var myCount = _allIssues.Count(i =>
                RevitCoordinateMath.GetUserIssueRole(i, teamMembers, isAdmin, userTokens) == IssueParticipantRole.Assignee);
            var watchingCount = _allIssues.Count(i =>
                RevitCoordinateMath.GetUserIssueRole(i, teamMembers, isAdmin, userTokens) == IssueParticipantRole.Watcher);
            var openCount = _allIssues.Count(i => i.Status == IssueStatus.Open || i.Status == IssueStatus.InProgress);
            var reviewCount = _allIssues.Count(i => i.Status == IssueStatus.InReview);

            _quickAllButton.Text = $"{Loc.Get("Revit.QuickAll")} ({allCount})";
            _quickMineButton.Text = $"{Loc.Get("Revit.QuickMyIssues")} ({myCount})";
            _quickWatchingButton.Text = $"{Loc.Get("Revit.QuickWatching")} ({watchingCount})";
            _quickOpenButton.Text = $"{Loc.Get("Revit.QuickOpen")} ({openCount})";
            _quickReviewButton.Text = $"{Loc.Get("Revit.QuickInReview")} ({reviewCount})";
            ArrangeQuickViewOverflow();
        }

        private void SetQuickView(QuickViewMode mode)
        {
            _activeQuickView = mode;
            UiTheme.StyleFilterButton(_quickAllButton, mode == QuickViewMode.All);
            UiTheme.StyleFilterButton(_quickMineButton, mode == QuickViewMode.MyIssues);
            UiTheme.StyleFilterButton(_quickWatchingButton, mode == QuickViewMode.Watching);
            UiTheme.StyleFilterButton(_quickOpenButton, mode == QuickViewMode.Open);
            UiTheme.StyleFilterButton(_quickReviewButton, mode == QuickViewMode.InReview);
            RefreshFilteredList();
        }

        private void RefreshFilteredList()
        {
            var previousId = _selectedIssueId;
            _filteredIssues.Clear();

            var query = (_searchBox.Text ?? string.Empty).Trim();
            var cleanIdQuery = query.StartsWith("#", StringComparison.Ordinal) ? query.Substring(1).Trim() : query;
            var statusIndex = _statusFilterCombo.SelectedIndex;
            var priorityIndex = _priorityFilterCombo.SelectedIndex;
            var sourceIndex = _sourceFilterCombo.SelectedIndex;
            var needsRoleCache = _activeQuickView == QuickViewMode.MyIssues || _activeQuickView == QuickViewMode.Watching;
            var cachedMembers = needsRoleCache ? LoadTeamDirectoryMembersSafe() : null;
            var cachedIsAdmin = needsRoleCache ? IsCurrentUserTeamAdmin() : false;
            var cachedTokens = needsRoleCache ? ResolveCurrentUserIdentityTokens() : null;

            foreach (var issue in _allIssues)
            {
                if (!MatchesQuickView(issue, cachedMembers, cachedIsAdmin, cachedTokens))
                {
                    continue;
                }

                if (statusIndex > 0 && issue.Status != (IssueStatus)(statusIndex - 1))
                {
                    continue;
                }

                if (priorityIndex > 0 && issue.Priority != (IssuePriority)(priorityIndex - 1))
                {
                    continue;
                }

                if (sourceIndex > 0 && issue.SourceType != (IssueSourceType)(sourceIndex - 1))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(query) && !MatchesSearch(issue, query, cleanIdQuery))
                {
                    continue;
                }

                _filteredIssues.Add(issue);
            }

            _suppressSelectionEvents = true;
            try
            {
                _issueCardList.BeginUpdate();
                _issueCardList.Items.Clear();
                var restoreIndex = -1;
                for (var i = 0; i < _filteredIssues.Count; i++)
                {
                    _issueCardList.Items.Add(_filteredIssues[i]);
                    if (previousId.HasValue && _filteredIssues[i].Id == previousId.Value)
                    {
                        restoreIndex = i;
                    }
                }

                if (restoreIndex >= 0)
                {
                    _issueCardList.SelectedIndex = restoreIndex;
                }
                else if (_filteredIssues.Count > 0)
                {
                    _issueCardList.SelectedIndex = 0;
                    _selectedIssueId = _filteredIssues[0].Id;
                }
                else
                {
                    _selectedIssueId = null;
                }

                _issueCardList.EndUpdate();
            }
            finally
            {
                _suppressSelectionEvents = false;
            }

            UpdateCountStatusLabel();
            RenderSelectedIssueDetails();
            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
        }

        private bool MatchesQuickView(
            Issue issue,
            IList<TeamMemberEntry> cachedMembers = null,
            bool cachedIsAdmin = false,
            string[] cachedTokens = null)
        {
            switch (_activeQuickView)
            {
                case QuickViewMode.MyIssues:
                    return ResolveCurrentUserRoleForIssue(issue, cachedMembers, cachedIsAdmin, cachedTokens) == IssueParticipantRole.Assignee;
                case QuickViewMode.Watching:
                    return ResolveCurrentUserRoleForIssue(issue, cachedMembers, cachedIsAdmin, cachedTokens) == IssueParticipantRole.Watcher;
                case QuickViewMode.Open:
                    return issue.Status == IssueStatus.Open || issue.Status == IssueStatus.InProgress;
                case QuickViewMode.InReview:
                    return issue.Status == IssueStatus.InReview;
                default:
                    return true;
            }
        }

        private static bool MatchesSearch(Issue issue, string query, string cleanIdQuery)
        {
            if (issue == null)
            {
                return false;
            }

            var comp = StringComparison.OrdinalIgnoreCase;
            if ((!string.IsNullOrEmpty(issue.DisplayId) && issue.DisplayId.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.Title) && issue.Title.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.Description) && issue.Description.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.Assignee) && issue.Assignee.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.Level) && issue.Level.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.Location) && issue.Location.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.RootCause) && issue.RootCause.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.CreatedBy) && issue.CreatedBy.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.UpdatedBy) && issue.UpdatedBy.IndexOf(query, comp) >= 0)
                || (!string.IsNullOrEmpty(issue.ClosedBy) && issue.ClosedBy.IndexOf(query, comp) >= 0))
            {
                return true;
            }

            if (issue.ElementRefs != null)
            {
                foreach (var elemRef in issue.ElementRefs)
                {
                    if (elemRef == null)
                    {
                        continue;
                    }

                    if (elemRef.RevitElementId.HasValue
                        && !string.IsNullOrEmpty(cleanIdQuery)
                        && elemRef.RevitElementId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            .IndexOf(cleanIdQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }

                    if (!string.IsNullOrEmpty(elemRef.RevitUniqueId)
                        && elemRef.RevitUniqueId.IndexOf(query, comp) >= 0)
                    {
                        return true;
                    }

                    if (!string.IsNullOrEmpty(elemRef.SourceModelFile)
                        && elemRef.SourceModelFile.IndexOf(query, comp) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void OnSelectedIssueChanged()
        {
            if (_suppressSelectionEvents)
            {
                return;
            }

            var selected = _issueCardList.SelectedItem as Issue;
            _selectedIssueId = selected?.Id;
            if (selected != null && _activityReadStore != null && _activityReadStore.MarkIssueRead(selected.Id))
            {
                UpdateActivityButtonBadge();
                _issueCardList.Invalidate();
            }

            RenderSelectedIssueDetails();
            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
        }

        private void ToggleActivityPopover()
        {
            if (IsDisposed || Disposing || _activityBellButton == null)
            {
                return;
            }

            if (_activityPopoverHost != null && _activityPopoverHost.ShouldSuppressReopenToggle(_activityBellButton))
            {
                return;
            }

            if (_database == null)
            {
                MessageBox.Show(this, Loc.Get("Revit.SaveModelHint"), Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                EnsureActivityReadStore();
                _recentActivities = _database.GetRecentTeamActivity(300);
                _latestActivityByIssue = _database.GetLatestActivityByIssue(_recentActivities);
                UpdateActivityButtonBadge();

                if (_activityPopoverHost == null)
                {
                    _activityPopoverHost = new ActivityNotificationPopoverHost();
                }

                _activityPopoverHost.Show(
                    _activityBellButton,
                    this,
                    _recentActivities,
                    _allIssues,
                    _activityReadStore,
                    ResolveCurrentUserIdentityTokens(),
                    onReadStateChanged: () =>
                    {
                        UpdateActivityButtonBadge();
                        _issueCardList.Invalidate();
                    },
                    onJumpToIssue: issueId =>
                    {
                        UpdateActivityButtonBadge();
                        _issueCardList.Invalidate();
                        SelectIssueById(issueId);
                        JumpToSelectedIssue();
                    },
                    onOpenCenter: initialIssueId => OpenTeamActivityDialog(initialIssueId),
                    teamSyncFolder: TeamDirectoryScope);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OpenTeamActivityDialog(Guid? initialIssueId = null)
        {
            if (_database == null)
            {
                MessageBox.Show(this, Loc.Get("Revit.SaveModelHint"), Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                EnsureActivityReadStore();
                _recentActivities = _database.GetRecentTeamActivity(300);
                _latestActivityByIssue = _database.GetLatestActivityByIssue(_recentActivities);
                Guid? jumpIssueId = null;
                var readChanged = false;

                using (var form = new TeamActivityForm(
                    _recentActivities,
                    _allIssues,
                    _activityReadStore,
                    ResolveCurrentUserIdentityTokens(),
                    GetIssueThumbnail,
                    GetIssuePrimaryImagePath,
                    initialIssueId,
                    TeamDirectoryScope))
                {
                    if (form.ShowDialog(ResolveDialogOwner()) == DialogResult.OK && form.SelectedJumpIssueId.HasValue)
                    {
                        jumpIssueId = form.SelectedJumpIssueId.Value;
                    }

                    readChanged = form.AnyReadStateChanged;
                }

                if (readChanged)
                {
                    UpdateActivityButtonBadge();
                    _issueCardList.Invalidate();
                }

                if (jumpIssueId.HasValue)
                {
                    SelectIssueById(jumpIssueId.Value);
                    JumpToSelectedIssue();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void EnsureActivityReadStore()
        {
            if (_database == null)
            {
                _activityReadStore = null;
                return;
            }

            if (_activityReadStore == null)
            {
                _activityReadStore = new ActivityReadStateStore(_database.ModelKeyHash);
            }
        }

        private IssueLatestActivitySummary GetIssueLatestActivity(Guid issueId)
        {
            return _latestActivityByIssue != null && _latestActivityByIssue.TryGetValue(issueId, out var summary)
                ? summary
                : null;
        }

        private IssueUnreadBadgeKind GetIssueUnreadBadge(Guid issueId)
        {
            if (_activityReadStore == null || _recentActivities == null)
            {
                return IssueUnreadBadgeKind.None;
            }

            return _activityReadStore.GetIssueBadge(issueId, _recentActivities, ResolveCurrentUserIdentityTokens());
        }

        private void UpdateActivityButtonBadge()
        {
            if (_activityBellButton == null || IsDisposed || Disposing)
            {
                return;
            }

            var unreadCount = (_database != null && _activityReadStore != null && _recentActivities != null)
                ? _activityReadStore.CountUnreadIssues(_recentActivities, ResolveCurrentUserIdentityTokens())
                : 0;

            _activityBellButton.SetUnreadCount(unreadCount);
            if (_toolTip != null)
            {
                _toolTip.SetToolTip(
                    _activityBellButton,
                    unreadCount > 0
                        ? Loc.Format("Tip.ActivityBellUnread", unreadCount)
                        : Loc.Get("Tip.ToolbarActivity"));
            }

            ArrangeHeaderBadges();
        }

        private void RenderSelectedIssueDetails()
        {
            var issue = SelectedIssue;
            if (issue == null)
            {
                _detailContentPanel.Visible = false;
                _detailEmptyPanel.Visible = true;
                return;
            }

            _detailEmptyPanel.Visible = false;
            _detailContentPanel.Visible = true;

            _detailIdLabel.Text = string.IsNullOrWhiteSpace(issue.DisplayId) ? "ISSUE" : issue.DisplayId;
            _detailTitleLabel.Text = issue.Title ?? string.Empty;

            var participantRole = ResolveCurrentUserRoleForIssue(issue);
            var isTeamAdmin = IsCurrentUserTeamAdmin();
            var userTokens = ResolveCurrentUserIdentityTokens();
            var isOwnDraft = RevitCoordinateMath.IsIssueDraftCreator(issue, userTokens);
            var canChangeStatus = !IsEffectivelyReadOnly && RevitCoordinateMath.CanChangeStatusInRevit(participantRole, isTeamAdmin, isOwnDraft);
            var canPublishDraft = CanPublishIssueInRevit(issue);
            var canEditIssue = CanEditIssueInRevit(issue);
            var canDeleteIssue = CanDeleteIssueInRevit(issue);
            var canAttachMedia = CanAttachMedia(issue, participantRole);

            if (_detailDraftPill != null)
            {
                if (!issue.IsPublished)
                {
                    _detailDraftPill.SetPill(
                        Loc.Get("Card.DraftBadge"),
                        UiTheme.Warn,
                        UiTheme.WarnSoft);
                    _detailDraftPill.Cursor = canPublishDraft ? Cursors.Hand : Cursors.Default;
                    _detailDraftPill.Visible = true;
                }
                else
                {
                    _detailDraftPill.Visible = false;
                }
            }

            _detailStatusPill.SetPill(
                canChangeStatus
                    ? Loc.Status(issue.Status) + " ▾"
                    : "🔒 " + Loc.Status(issue.Status),
                UiTheme.GetStatusForeColor(issue.Status),
                UiTheme.GetStatusBackColor(issue.Status));
            _detailStatusPill.Cursor = canChangeStatus ? Cursors.Hand : Cursors.No;
            _detailPriorityPill.SetPill(
                Loc.Priority(issue.Priority),
                UiTheme.GetPriorityForeColor(issue.Priority),
                UiTheme.GetPriorityBackColor(issue.Priority));
            PositionTitlePills(_detailContentPanel.ClientSize.Width);

            var imageCount = 0;
            var hasAfterImage = false;
            var attachmentCount = 0;
            IList<IssueComment> comments = new List<IssueComment>();
            if (_database != null)
            {
                try
                {
                    var issueImages = _database.GetIssueImages(issue.Id);
                    imageCount = issueImages.Count;
                    IssueImageRoleHelper.ResolveBeforeAfter(issueImages, out _, out var afterImage);
                    hasAfterImage = afterImage != null;
                    attachmentCount = _database.GetIssueAttachments(issue.Id).Count;
                    comments = _database.GetComments(issue.Id);
                }
                catch
                {
                }
            }

            _photosButton.Text = hasAfterImage
                ? Loc.Format("Revit.ActionSnapshotsReady", imageCount)
                : Loc.Format("Revit.ActionSnapshots", imageCount);
            _photosButton.Enabled = _database != null;
            _attachmentsButton.Text = Loc.Format("Revit.ActionAttachments", attachmentCount);
            if (_publishDraftButton != null)
            {
                _publishDraftButton.Visible = !issue.IsPublished;
                _publishDraftButton.Enabled = canPublishDraft;
            }
            if (_editIssueButton != null)
            {
                _editIssueButton.Enabled = canEditIssue;
            }
            if (_deleteIssueButton != null)
            {
                _deleteIssueButton.Enabled = canDeleteIssue;
                _deleteIssueButton.ForeColor = canDeleteIssue ? UiTheme.Danger : UiTheme.Ink3;
            }
            var hasElementRefs = issue.ElementRefs != null && issue.ElementRefs.Count > 0;
            _selectElementsButton.Enabled = hasElementRefs;
            _copyIdsButton.Enabled = hasElementRefs;
            _historyButton.Enabled = _database != null;
            _capture3dButton.Text = imageCount >= 1
                ? Loc.Get("Revit.Capture3DAfterButton")
                : Loc.Get("Revit.Capture3DButton");
            _capture3dButton.Enabled = _database != null && canAttachMedia;
            _attachPhotoButton.Text = imageCount >= 1
                ? Loc.Get("Revit.AttachPhotoAfterButton")
                : Loc.Get("Revit.AttachPhotoButton");
            _attachPhotoButton.Enabled = _database != null && canAttachMedia;
            _replyBox.Enabled = _database != null && canAttachMedia;
            _sendReplyButton.Enabled = _database != null && canAttachMedia;
            if (_toolTip != null && !IsDisposed && !Disposing)
            {
                _toolTip.SetToolTip(_capture3dButton, Loc.Get(imageCount >= 1 ? "Tip.Images.CaptureAfter" : "Tip.Revit.Capture3D"));
                _toolTip.SetToolTip(_attachPhotoButton, Loc.Get(imageCount >= 1 ? "Tip.Images.AddFile" : "Tip.Revit.AttachPhoto"));
            }
            ArrangeDetailActionOverflow();

            RenderElementChips(issue);
            RenderMetaAndComments(issue, comments, participantRole);
        }

        private void RenderElementChips(Issue issue)
        {
            var refs = issue.ElementRefs;
            var count = refs?.Count ?? 0;
            _elementsCaptionLabel.Text = Loc.Format("Revit.ElementsSectionTitle", count);

            _elementChipsFlow.SuspendLayout();
            while (_elementChipsFlow.Controls.Count > 0)
            {
                var ctrl = _elementChipsFlow.Controls[0];
                _elementChipsFlow.Controls.RemoveAt(0);
                ctrl.Dispose();
            }

            if (count == 0)
            {
                _elementChipsFlow.Visible = false;
                _noElementsLabel.Visible = true;
                _elementChipsFlow.ResumeLayout(true);
                return;
            }

            _noElementsLabel.Visible = false;
            _elementChipsFlow.Visible = true;

            foreach (var elemRef in refs)
            {
                if (elemRef == null || !elemRef.HasIdentity)
                {
                    continue;
                }

                var chipText = elemRef.RevitElementId.HasValue
                    ? $"#{elemRef.RevitElementId.Value}"
                    : elemRef.RevitUniqueId;
                if (!string.IsNullOrWhiteSpace(elemRef.CategoryName))
                {
                    chipText += $" · {elemRef.CategoryName}";
                }

                var modelShort = string.IsNullOrWhiteSpace(elemRef.SourceModelFile)
                    ? string.Empty
                    : Path.GetFileNameWithoutExtension(elemRef.SourceModelFile);
                if (!string.IsNullOrWhiteSpace(modelShort))
                {
                    var compactModel = modelShort.Length > 20
                        ? modelShort.Substring(0, 19) + "…"
                        : modelShort;
                    chipText += $" ({compactModel})";
                }

                var chipBtn = new Button
                {
                    Text = chipText,
                    Tag = elemRef,
                    Margin = new Padding(0, 1, 5, 1)
                };
                UiTheme.StyleActionButton(chipBtn);
                chipBtn.Font = UiTheme.SmallBoldFont;
                chipBtn.Padding = new Padding(6, 1, 6, 1);
                chipBtn.MaximumSize = new Size(340, 24);
                chipBtn.Height = 24;
                var fullTipParts = new List<string>();
                if (elemRef.RevitElementId.HasValue) fullTipParts.Add($"Element ID: #{elemRef.RevitElementId.Value}");
                if (!string.IsNullOrWhiteSpace(elemRef.RevitUniqueId)) fullTipParts.Add($"GUID: {elemRef.RevitUniqueId}");
                if (!string.IsNullOrWhiteSpace(elemRef.CategoryName)) fullTipParts.Add($"Category: {elemRef.CategoryName}");
                if (!string.IsNullOrWhiteSpace(elemRef.ElementName)) fullTipParts.Add($"Name: {elemRef.ElementName}");
                if (!string.IsNullOrWhiteSpace(elemRef.SourceModelFile)) fullTipParts.Add($"Model: {elemRef.SourceModelFile}");
                if (_toolTip != null && fullTipParts.Count > 0)
                {
                    _toolTip.SetToolTip(chipBtn, string.Join(Environment.NewLine, fullTipParts));
                }
                chipBtn.Click += (s, e) =>
                {
                    var clickedRef = (s as Button)?.Tag as IssueElementRef;
                    if (clickedRef != null)
                    {
                        _bridge.SelectElementIds(new[] { clickedRef }, matched =>
                        {
                            InvokeIfRequired(() => ShowToast(
                                matched > 0
                                    ? $"Selected {clickedRef.RevitElementId?.ToString() ?? clickedRef.RevitUniqueId}"
                                    : "Element could not be selected in the active host view (may reside in a link or be hidden).",
                                isWarning: matched == 0));
                        });
                    }
                };
                _elementChipsFlow.Controls.Add(chipBtn);
            }

            _elementChipsFlow.ResumeLayout(true);
        }

        private void RenderMetaAndComments(Issue issue, IList<IssueComment> comments, IssueParticipantRole participantRole)
        {
            var metaParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(issue.Level)) metaParts.Add($"Lvl: {issue.Level}");
            if (!string.IsNullOrWhiteSpace(issue.Location)) metaParts.Add($"Loc: {issue.Location}");
            if (!string.IsNullOrWhiteSpace(issue.Assignee)) metaParts.Add($"@{issue.Assignee}");
            if (!string.IsNullOrWhiteSpace(issue.WatchersDisplay)) metaParts.Add($"Watchers: {issue.WatchersDisplay}");
            if (!string.IsNullOrWhiteSpace(issue.CreatedBy)) metaParts.Add(Loc.Format("Revit.CreatedByShort", issue.CreatedBy));
            if (issue.Status == IssueStatus.Closed)
            {
                var closedBy = !string.IsNullOrWhiteSpace(issue.ClosedBy) ? issue.ClosedBy : issue.UpdatedBy;
                if (!string.IsNullOrWhiteSpace(closedBy)) metaParts.Add(Loc.Format("Revit.ClosedByShort", closedBy));
            }
            else if (!string.IsNullOrWhiteSpace(issue.UpdatedBy) && !string.Equals(issue.UpdatedBy, issue.CreatedBy, StringComparison.Ordinal))
            {
                metaParts.Add(Loc.Format("Revit.UpdatedByShort", issue.UpdatedBy));
            }
            if (issue.DueDate.HasValue) metaParts.Add($"Due: {Loc.FormatShortDate(issue.DueDate.Value)}");
            metaParts.Add(Loc.Format("Revit.CoordsLabel", _bridge.ActiveCoordinateMode == CoordinateSystemMode.ProjectInternal ? "Internal" : "Shared"));
            var roleKey = participantRole == IssueParticipantRole.Assignee
                ? "Revit.RoleBadgeAssignee"
                : (participantRole == IssueParticipantRole.Watcher ? "Revit.RoleBadgeWatcher" : "Revit.RoleBadgeViewer");
            metaParts.Add(Loc.Get(roleKey));
            _detailMetaLabel.Text = string.Join(" · ", metaParts);
            if (_toolTip != null)
            {
                var watcherTip = (issue.Watchers != null && issue.Watchers.Count > 0)
                    ? WatcherDisciplineResolver.FormatWatchersTooltip(issue.Watchers, LoadTeamDirectoryMembersSafe())
                    : string.Empty;
                _toolTip.SetToolTip(_detailMetaLabel, watcherTip ?? string.Empty);
            }

            _detailDescriptionBox.Text = string.IsNullOrWhiteSpace(issue.Description)
                ? "—"
                : issue.Description;

            var commentList = comments ?? new List<IssueComment>();
            _commentsCaptionLabel.Text = Loc.Format("Revit.CommentsHeader", commentList.Count);
            if (commentList.Count == 0)
            {
                _commentsFeedBox.Text = Loc.Get("Revit.NoComments");
                _commentsFeedBox.ForeColor = UiTheme.Ink3;
            }
            else
            {
                _commentsFeedBox.ForeColor = UiTheme.Ink;
                var lines = commentList.Select(c =>
                    $"[{Loc.FormatLocalDateTime(c.CreatedAtUtc)}] {c.Author}: {c.Body}");
                _commentsFeedBox.Text = string.Join(Environment.NewLine + Environment.NewLine, lines);
                _commentsFeedBox.SelectionStart = _commentsFeedBox.TextLength;
                _commentsFeedBox.ScrollToCaret();
            }
        }

        private void ShowStatusChangeMenu()
        {
            var issue = SelectedIssue;
            if (issue == null || _database == null)
            {
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            var role = ResolveCurrentUserRoleForIssue(issue);
            var isOwnDraft = RevitCoordinateMath.IsIssueDraftCreator(issue, ResolveCurrentUserIdentityTokens());
            if (_database.IsReadOnly || !RevitCoordinateMath.CanChangeStatusInRevit(role, IsCurrentUserTeamAdmin(), isOwnDraft))
            {
                ShowToast(
                    Loc.Get(role == IssueParticipantRole.Watcher
                        ? "Revit.WatcherStatusLockedNotice"
                        : "Revit.NonAssigneeStatusLockedNotice"),
                    isWarning: true);
                return;
            }

            _statusChangeMenu.Items.Clear();
            foreach (IssueStatus st in Enum.GetValues(typeof(IssueStatus)))
            {
                var item = new ToolStripMenuItem(Loc.Status(st))
                {
                    Checked = issue.Status == st,
                    Tag = st
                };
                item.Click += (s, e) =>
                {
                    if ((s as ToolStripMenuItem)?.Tag is IssueStatus nextStatus)
                    {
                        ApplyStatusChange(issue, nextStatus);
                    }
                };
                _statusChangeMenu.Items.Add(item);
            }

            _statusChangeMenu.Show(_detailStatusPill, new Point(0, _detailStatusPill.Height + 2));
        }

        private void ApplyStatusChange(Issue issue, IssueStatus nextStatus)
        {
            if (issue == null || _database == null || issue.Status == nextStatus)
            {
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            var role = ResolveCurrentUserRoleForIssue(issue);
            var isOwnDraft = RevitCoordinateMath.IsIssueDraftCreator(issue, ResolveCurrentUserIdentityTokens());
            if (_database.IsReadOnly || !RevitCoordinateMath.CanChangeStatusInRevit(role, IsCurrentUserTeamAdmin(), isOwnDraft))
            {
                ShowToast(
                    Loc.Get(role == IssueParticipantRole.Watcher
                        ? "Revit.WatcherStatusLockedNotice"
                        : "Revit.NonAssigneeStatusLockedNotice"),
                    isWarning: true);
                return;
            }

            try
            {
                issue.Update(
                    issue.Title,
                    issue.Description,
                    nextStatus,
                    issue.Priority,
                    issue.Assignee,
                    issue.DueDate,
                    issue.Level,
                    issue.Location,
                    issue.RootCause);
                _database.Update(issue);
                _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                RefreshIssuesFromDatabase();
                ShowToast(Loc.Format("Revit.StatusUpdatedNotice", issue.DisplayId, Loc.Status(nextStatus)));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ReplyBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Enter && (_replyMentionHelper == null || !_replyMentionHelper.IsPopupOpen))
            {
                e.SuppressKeyPress = true;
                SubmitReply();
            }
        }

        private void SubmitReply()
        {
            var issue = SelectedIssue;
            if (issue == null || _database == null)
            {
                return;
            }

            if (!CanAttachMedia(issue))
            {
                ShowToast(Loc.Get("Revit.ReadOnlyAttachNotice"), isWarning: true);
                return;
            }

            var body = (_replyBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(body))
            {
                return;
            }

            try
            {
                _database.AddComment(issue.Id, body, Loc.ResolveActorName());
                _replyBox.Text = string.Empty;
                _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                RefreshIssuesFromDatabase();
                ShowToast(Loc.Format("Revit.ReplyPostedNotice", issue.DisplayId));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void IssueCardList_MouseDown(object sender, MouseEventArgs e)
        {
            _pressedViewpointIssue = null;
            if (e.Button == MouseButtons.Right)
            {
                var idx = _issueCardList.IndexFromPoint(e.Location);
                if (idx >= 0 && idx < _issueCardList.Items.Count && _issueCardList.SelectedIndex != idx)
                {
                    _issueCardList.SelectedIndex = idx;
                }
                return;
            }

            if (e.Button != MouseButtons.Left || e.Clicks != 1)
            {
                return;
            }

            _issueCardList.TryHitViewpointButton(e.Location, out _pressedViewpointIssue);
        }

        private void CardContextMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var issue = SelectedIssue;
            if (issue == null || _database == null || _issueCardList.ShouldCancelContextMenu())
            {
                e.Cancel = true;
                return;
            }

            UiTheme.AttachMenuRichToolTips(_cardContextMenu);
            _cardContextMenu.Items.Clear();

            var zoomItem = new ToolStripMenuItem(Loc.Get("Revit.ActionZoom3D"), null, (s, args) => JumpToIssue(issue))
            {
                ToolTipText = Loc.Get("Tip.Revit.Zoom3D")
            };
            _cardContextMenu.Items.Add(zoomItem);

            if (!issue.IsPublished)
            {
                var canPublish = CanPublishIssueInRevit(issue);
                var publishItem = new ToolStripMenuItem(Loc.Get("Action.Publish"), null, (s, args) => PublishIssueFromRevit(issue))
                {
                    Enabled = canPublish,
                    ToolTipText = Loc.Get("Tip.Revit.PublishDraft")
                };
                _cardContextMenu.Items.Add(publishItem);
            }

            var canEdit = CanEditIssueInRevit(issue);
            var editItem = new ToolStripMenuItem(Loc.Get("Action.Edit"), null, (s, args) => EditIssueFromRevit(issue))
            {
                Enabled = canEdit,
                ToolTipText = Loc.Get("Tip.Revit.EditIssue")
            };
            _cardContextMenu.Items.Add(editItem);

            var photosItem = new ToolStripMenuItem(_photosButton?.Text ?? Loc.Format("Revit.ActionSnapshots", 0), null, (s, args) => OpenIssuePhotosDialog())
            {
                Enabled = _database != null,
                ToolTipText = Loc.Get("Tip.Revit.Photos")
            };
            _cardContextMenu.Items.Add(photosItem);

            var filesItem = new ToolStripMenuItem(_attachmentsButton?.Text ?? Loc.Format("Revit.ActionAttachments", 0), null, (s, args) => OpenIssueAttachmentsDialog())
            {
                Enabled = _database != null,
                ToolTipText = Loc.Get("Tip.Revit.Attachments")
            };
            _cardContextMenu.Items.Add(filesItem);

            var historyItem = new ToolStripMenuItem(Loc.Get("Revit.ActionHistory"), null, (s, args) => OpenIssueHistoryDialog())
            {
                Enabled = _database != null,
                ToolTipText = Loc.Get("Tip.Revit.History")
            };
            _cardContextMenu.Items.Add(historyItem);

            _cardContextMenu.Items.Add(new ToolStripSeparator());

            var canDelete = CanDeleteIssueInRevit(issue);
            var deleteItem = new ToolStripMenuItem(Loc.Get("Action.Delete"), null, (s, args) => DeleteIssueFromRevit(issue))
            {
                Enabled = canDelete,
                ForeColor = canDelete ? UiTheme.Danger : SystemColors.GrayText,
                ToolTipText = Loc.Get("Tip.Revit.DeleteIssue")
            };
            _cardContextMenu.Items.Add(deleteItem);
        }

        private List<string> BuildKnownRevitAssignees()
        {
            var knownAssignees = new List<string>();
            try
            {
                var teamMembers = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
                if (teamMembers != null)
                {
                    knownAssignees.AddRange(teamMembers
                        .Where(m => m != null && !string.IsNullOrWhiteSpace(m.DisplayName))
                        .Select(m => m.DisplayName.Trim()));
                }
            }
            catch
            {
            }

            knownAssignees.AddRange(_allIssues.Select(i => i.Assignee).Where(a => !string.IsNullOrWhiteSpace(a)));
            return knownAssignees
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void PublishIssueFromRevit(Issue issue)
        {
            if (issue == null || _database == null || issue.IsPublished)
            {
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            if (_database.IsReadOnly || !CanPublishIssueInRevit(issue))
            {
                ShowToast(Loc.Get("Revit.DraftPublishLockedNotice"), isWarning: true);
                return;
            }

            try
            {
                issue.SetPublished(true);
                _database.Update(issue);
                _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                RefreshIssuesFromDatabase();
                ShowToast(Loc.Format("Revit.DraftPublishedToast", issue.DisplayId));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ResolveDialogOwner(), ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void EditIssueFromRevit(Issue issue)
        {
            if (issue == null || _database == null)
            {
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            if (_database.IsReadOnly || !CanEditIssueInRevit(issue))
            {
                ShowToast(Loc.Get("Revit.DraftEditLockedNotice"), isWarning: true);
                return;
            }

            var knownAssignees = BuildKnownRevitAssignees();
            var isTeamAdmin = IsCurrentUserTeamAdmin();
            var userTokens = ResolveCurrentUserIdentityTokens();
            var participantRole = ResolveCurrentUserRoleForIssue(issue);
            var isOwnDraft = RevitCoordinateMath.IsIssueDraftCreator(issue, userTokens);
            var canChangeStatus = !IsEffectivelyReadOnly && RevitCoordinateMath.CanChangeStatusInRevit(participantRole, isTeamAdmin, isOwnDraft);
            var canToggleVisibility = RevitCoordinateMath.CanChangeIssueVisibility(
                isTeamAdmin,
                issue,
                !issue.IsPublished,
                userTokens);
            var customFields = _database.GetCustomFieldDefinitions(activeOnly: true);

            using (var dlg = new RevitNewIssueForm(
                issue,
                TeamDirectoryScope,
                knownAssignees,
                canToggleVisibility,
                canChangeStatus,
                _modelKey,
                customFields,
                _attachmentService))
            {
                if (dlg.ShowDialog(ResolveDialogOwner()) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var assignee = dlg.Assignee;
                    IList<TeamMemberEntry> teamMembers = null;
                    try
                    {
                        teamMembers = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
                        if (teamMembers != null && !string.IsNullOrWhiteSpace(assignee))
                        {
                            assignee = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, assignee, out _);
                        }
                    }
                    catch
                    {
                    }

                    var watchers = WatcherDisciplineResolver.CanonicalizeWatchers(dlg.Watchers, teamMembers);
                    var targetStatus = canChangeStatus ? dlg.Status : issue.Status;
                    issue.Update(
                        dlg.IssueTitle,
                        dlg.IssueDescription,
                        targetStatus,
                        dlg.Priority,
                        assignee,
                        dlg.DueDate,
                        dlg.Level,
                        dlg.LocationText,
                        dlg.RootCause);
                    issue.SetTypeAndSubtype(dlg.IssueType, dlg.IssueSubtype);
                    issue.SetStartDate(dlg.StartDate);
                    issue.SetWatchers(watchers);
                    issue.SetCustomFieldValues(dlg.CustomFieldValues);

                    var targetPublished = !dlg.CreateAsDraft;
                    if (RevitCoordinateMath.CanChangeIssueVisibility(isTeamAdmin, issue, targetPublished, userTokens))
                    {
                        issue.SetPublished(targetPublished);
                    }

                    _database.Update(issue);

                    if (_attachmentService != null)
                    {
                        foreach (var removed in dlg.PendingAttachmentRemovals)
                        {
                            _attachmentService.RemoveAttachment(issue.Id, removed);
                        }

                        foreach (var path in dlg.PendingAttachmentPaths)
                        {
                            _attachmentService.AddAttachment(issue.Id, path);
                        }
                    }

                    _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    _selectedIssueId = issue.Id;
                    RefreshIssuesFromDatabase();
                    ShowToast(Loc.Format("Revit.IssueUpdatedToast", issue.DisplayId));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ResolveDialogOwner(), ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void DeleteIssueFromRevit(Issue issue)
        {
            if (issue == null || _database == null || _imageService == null)
            {
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            if (_database.IsReadOnly || !CanDeleteIssueInRevit(issue))
            {
                ShowToast(Loc.Get("Revit.DeleteLockedNotice"), isWarning: true);
                return;
            }

            var confirmation = MessageBox.Show(
                ResolveDialogOwner(),
                Loc.Format("Revit.DeleteConfirm", issue.Title),
                Loc.Get("Action.Delete"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            try
            {
                var deletedDisplayId = issue.DisplayId;
                _imageService.DeleteIssues(new[] { issue.Id });
                _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                RefreshIssuesFromDatabase();
                ShowToast(Loc.Format("Revit.IssueDeletedToast", deletedDisplayId));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ResolveDialogOwner(), ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void IssueCardList_MouseUp(object sender, MouseEventArgs e)
        {
            var pressed = _pressedViewpointIssue;
            _pressedViewpointIssue = null;
            if (e.Button != MouseButtons.Left || pressed == null)
            {
                return;
            }

            if (!_issueCardList.TryHitViewpointButton(e.Location, out var hitIssue)
                || hitIssue == null
                || hitIssue.Id != pressed.Id)
            {
                return;
            }

            if (!ReferenceEquals(_issueCardList.SelectedItem, hitIssue))
            {
                var idx = _filteredIssues.FindIndex(i => i.Id == hitIssue.Id);
                if (idx >= 0 && idx < _issueCardList.Items.Count)
                {
                    _issueCardList.SelectedIndex = idx;
                }
            }

            JumpToIssue(hitIssue);
        }

        private void IssueCardList_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left
                || !_issueCardList.HasItemAt(e.Location)
                || _issueCardList.TryHitViewpointButton(e.Location, out _))
            {
                return;
            }

            JumpToSelectedIssue();
        }

        private void JumpToSelectedIssue()
        {
            var issue = SelectedIssue;
            if (issue == null)
            {
                return;
            }

            JumpToIssue(issue);
        }

        internal void JumpToIssue(Issue issue, JumpToIssueOptions options = null)
        {
            var key = _bridge.ActiveDocumentKey;
            var sectionBoxIssueId = options?.SectionBoxMode == HostSectionBoxMode.Apply ? issue.Id : (Guid?)null;
            _bridge.JumpToIssue(issue, options, result => NotifyExternalJumpResult(result, sectionBoxIssueId, key));
        }

        private void ToggleSectionBoxForSelectedIssue()
        {
            var issue = SelectedIssue;
            if (issue == null)
            {
                return;
            }

            if (_isSectionBoxActive && _sectionBoxIssueId == issue.Id)
            {
                ClearActiveSectionBox();
            }
            else
            {
                ApplySectionBoxForSelectedIssue(_lastSectionBoxRadiusMeters, _lastSectionBoxFitElements);
            }
        }

        private void ApplySectionBoxForSelectedIssue(double radiusMeters, bool fitElements)
        {
            var issue = SelectedIssue;
            if (issue == null)
            {
                return;
            }

            _lastSectionBoxRadiusMeters = radiusMeters;
            _lastSectionBoxFitElements = fitElements;
            JumpToIssue(
                issue,
                new JumpToIssueOptions
                {
                    SectionBoxMode = HostSectionBoxMode.Apply,
                    SectionBoxPaddingMeters = radiusMeters,
                    FitMatchedElementsBounds = fitElements,
                    UseActive3DViewIfAvailable = false
                });
        }

        private void ClearActiveSectionBox()
        {
            var key = _bridge.ActiveDocumentKey;
            _bridge.ClearActiveSectionBox(result => NotifyExternalJumpResult(result, documentKey: key));
        }

        private void ShowSectionBoxMenu()
        {
            if (_sectionBoxMenu == null || _sectionBoxButton == null)
            {
                return;
            }

            _sectionBoxMenu.Items.Clear();

            AddSectionPresetMenuItem(
                Loc.Get("Revit.SectionBoxCrop15"),
                checkedState: !_lastSectionBoxFitElements && Math.Abs(_lastSectionBoxRadiusMeters - 1.5) < 0.05,
                onClick: () => ApplySectionBoxForSelectedIssue(1.5, fitElements: false));
            AddSectionPresetMenuItem(
                Loc.Get("Revit.SectionBoxCrop30"),
                checkedState: !_lastSectionBoxFitElements && Math.Abs(_lastSectionBoxRadiusMeters - 3.0) < 0.05,
                onClick: () => ApplySectionBoxForSelectedIssue(3.0, fitElements: false));
            AddSectionPresetMenuItem(
                Loc.Get("Revit.SectionBoxCrop50"),
                checkedState: !_lastSectionBoxFitElements && Math.Abs(_lastSectionBoxRadiusMeters - 5.0) < 0.05,
                onClick: () => ApplySectionBoxForSelectedIssue(5.0, fitElements: false));
            AddSectionPresetMenuItem(
                Loc.Get("Revit.SectionBoxFitElements"),
                checkedState: _lastSectionBoxFitElements,
                onClick: () => ApplySectionBoxForSelectedIssue(_lastSectionBoxRadiusMeters, fitElements: true));

            _sectionBoxMenu.Items.Add(new ToolStripSeparator());

            var clearItem = new ToolStripMenuItem(Loc.Get("Revit.SectionBoxOff"))
            {
                ForeColor = UiTheme.Danger
            };
            clearItem.Click += (s, e) => ClearActiveSectionBox();
            _sectionBoxMenu.Items.Add(clearItem);

            var anchor = _sectionBoxButton.Visible ? (Control)_sectionBoxButton : _actionMoreButton;
            _sectionBoxMenu.Show(anchor, new Point(0, anchor.Height + 2));
        }

        private void AddSectionPresetMenuItem(string text, bool checkedState, Action onClick)
        {
            var item = new ToolStripMenuItem(text)
            {
                Checked = checkedState
            };
            item.Click += (s, e) => onClick?.Invoke();
            _sectionBoxMenu.Items.Add(item);
        }

        private void UpdateSectionBoxButtonStyle()
        {
            if (_sectionBoxButton == null || _sectionBoxDropdownButton == null)
            {
                return;
            }

            UiTheme.StyleActionButton(_sectionBoxButton);
            UiTheme.StyleActionButton(_sectionBoxDropdownButton);
            _sectionBoxDropdownButton.AutoSize = false;
            _sectionBoxDropdownButton.Padding = Padding.Empty;
            _sectionBoxDropdownButton.Size = new Size(22, 26);

            if (_isSectionBoxActive)
            {
                foreach (var btn in new[] { _sectionBoxButton, _sectionBoxDropdownButton })
                {
                    btn.BackColor = UiTheme.InfoSoft;
                    btn.ForeColor = UiTheme.Info;
                    btn.FlatAppearance.BorderColor = UiTheme.Info;
                    btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xD4, 0xF0, 0xF6);
                    btn.Font = UiTheme.SmallBoldFont;
                }
            }
        }

        private void SelectAllIssueElements()
        {
            var issue = SelectedIssue;
            if (issue == null || issue.ElementRefs == null || issue.ElementRefs.Count == 0)
            {
                return;
            }

            _bridge.SelectElementIds(issue.ElementRefs, matched =>
            {
                InvokeIfRequired(() => ShowToast(
                    matched > 0
                        ? $"Selected {matched} element reference(s)."
                        : "No matching elements found in active Revit host/link documents.",
                    isWarning: matched == 0));
            });
        }

        private void OpenIssuePhotosDialog()
        {
            var issue = SelectedIssue;
            if (issue == null || _imageService == null)
            {
                return;
            }

            var canAttachMedia = CanAttachMedia(issue);
            var captureRequested = false;
            using (var form = new RevitImageGalleryForm(issue, _imageService, allowCapture3D: canAttachMedia, allowAttachPhoto: canAttachMedia))
            {
                form.ShowDialog(ResolveDialogOwner());
                captureRequested = form.Capture3DRequested;
                if (form.ImagesAdded)
                {
                    _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    RefreshIssuesFromDatabase();
                    ShowToast(Loc.Get("Revit.ImagesAddedNotice"));
                }
            }

            if (captureRequested)
            {
                CaptureSnapshotForSelectedIssue();
            }
        }

        public void TogglePushpins()
        {
            var next = !_bridge.PushpinsVisible;
            _bridge.SetPushpinsEnabled(next, enabled =>
            {
                InvokeIfRequired(() =>
                {
                    UpdatePushpinsButtonVisual();
                    if (enabled)
                    {
                        _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
                        if (_bridge is BIMIssueManager.AddIn.Revit.Spatial.RevitCoordinateBridge revitBridge
                            && revitBridge.LastActiveViewWasRealistic)
                        {
                            ShowToast(
                                Loc.Text(
                                    "Revit Realistic mode hides 3D overlay pins — switch view to Shaded, Consistent Colors, Textures, Hidden Line, or Wireframe.",
                                    "โหมด Realistic ของ Revit ซ่อนหมุด 3D Overlay — กรุณาสลับมุมมองเป็น Shaded, Consistent Colors, Textures, Hidden Line หรือ Wireframe"),
                                isWarning: true);
                        }
                    }
                });
            });
        }

        public void PickPushpinFromViewport()
        {
            _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
            _bridge.PickPushpinInViewport(result =>
            {
                InvokeIfRequired(() =>
                {
                    UpdatePushpinsButtonVisual();
                    if (result.Canceled)
                        return;
                    var pickedId = result.IssueId;
                    if (!pickedId.HasValue || pickedId.Value == Guid.Empty)
                    {
                        ShowToast(Loc.Get("Revit.PinPickNoneNotice"), isWarning: true);
                        return;
                    }

                    SelectIssueById(pickedId.Value);
                });
            });
        }

        public void CaptureSnapshotForSelectedIssue()
        {
            var issue = SelectedIssue;
            if (issue == null || _imageService == null)
            {
                ShowToast(Loc.Get("Revit.NoSelectionHint"), isWarning: true);
                return;
            }

            if (!CanAttachMedia(issue))
            {
                ShowToast(Loc.Get("Revit.ReadOnlyAttachNotice"), isWarning: true);
                return;
            }

            var issueId = issue.Id;
            var modelKey = _modelKey;
            var imageService = _imageService;
            var syncCoordinator = _syncCoordinator;
            var cloudSyncCoordinator = _cloudSyncCoordinator;
            _bridge.CaptureActiveViewSnapshot((tempPngPath, error) =>
            {
                if (IsDisposed || Disposing)
                {
                    DeleteTemporarySnapshot(tempPngPath);
                    return;
                }
                InvokeIfRequired(() =>
                {
                    try
                    {
                        if (!ReferenceEquals(imageService, _imageService) || !string.Equals(modelKey, _modelKey, StringComparison.OrdinalIgnoreCase))
                            return;
                        if (string.IsNullOrWhiteSpace(tempPngPath) || !File.Exists(tempPngPath))
                        {
                            if (!string.IsNullOrWhiteSpace(error))
                                ShowToast(error, isWarning: true);
                            return;
                        }
                        using (var loaded = Image.FromFile(tempPngPath))
                        using (var bitmap = new Bitmap(loaded))
                        {
                            imageService.AddSnapshot(issueId, bitmap);
                        }

                        syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                        cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                        RefreshIssuesFromDatabase();
                        ShowToast(Loc.Get("Revit.Capture3DSuccess"));
                    }
                    catch (Exception ex)
                    {
                        ShowToast(ex.Message, isWarning: true);
                    }
                    finally
                    {
                        DeleteTemporarySnapshot(tempPngPath);
                    }
                });
            });
        }

        public void StartNewIssueFromRevit()
        {
            StartNewIssueFromRevit(HostNewIssueCaptureMode.SmartAuto, null);
        }

        public void StartNewIssueFromRevit(HostNewIssueCaptureMode mode, IssueTemplate template = null)
        {
            if (_database == null)
            {
                ShowToast(Loc.Get("Revit.SaveModelHint"), isWarning: true);
                return;
            }

            if (IsCloudPullOnlyViewer())
            {
                ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                return;
            }

            if (_database.IsReadOnly)
            {
                ShowToast(Loc.Get("RevitNew.ReadOnlyBlocked"), isWarning: true);
                return;
            }

            var db = _database;
            var imageService = _imageService;
            var attachmentService = _attachmentService;
            var syncCoordinator = _syncCoordinator;
            var cloudSyncCoordinator = _cloudSyncCoordinator;
            var modelKey = _modelKey;
            var activeTemplate = template?.Clone();
            _bridge.CaptureNewIssueContext(mode, context =>
            {
                if (IsDisposed || Disposing)
                {
                    DeleteTemporarySnapshot(context?.SnapshotPngPath);
                    return;
                }

                InvokeIfRequired(() =>
                {
                    try
                    {
                        if (!ReferenceEquals(db, _database) || !string.Equals(modelKey, _modelKey, StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        if (context != null && context.Canceled)
                        {
                            return;
                        }

                        if (IsCloudPullOnlyViewer())
                        {
                            ShowToast(Loc.Get("CloudPicker.ViewerBannerTitle"), isWarning: true);
                            return;
                        }

                        if (_database.IsReadOnly)
                        {
                            ShowToast(Loc.Get("RevitNew.ReadOnlyBlocked"), isWarning: true);
                            return;
                        }

                        if (context == null || !context.Succeeded)
                        {
                            ShowToast(context?.Message ?? Loc.Get("Revit.SaveModelHint"), isWarning: true);
                            return;
                        }

                        var knownAssignees = BuildKnownRevitAssignees();
                        var customFields = db.GetCustomFieldDefinitions(activeOnly: true);

                        using (var dlg = new RevitNewIssueForm(
                            context,
                            TeamDirectoryScope,
                            knownAssignees,
                            activeTemplate,
                            modelKey,
                            customFields,
                            attachmentService))
                        {
                            if (dlg.ShowDialog(ResolveDialogOwner()) != DialogResult.OK)
                            {
                                return;
                            }

                            var assignee = dlg.Assignee;
                            IList<TeamMemberEntry> teamMembers = null;
                            try
                            {
                                teamMembers = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
                                if (teamMembers != null && !string.IsNullOrWhiteSpace(assignee))
                                {
                                    assignee = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, assignee, out _);
                                }
                            }
                            catch
                            {
                            }

                            var watchers = WatcherDisciplineResolver.CanonicalizeWatchers(dlg.Watchers, teamMembers);
                            var now = DateTime.UtcNow;
                            var actor = Loc.ResolveActorName();
                            var createdIssue = new Issue(
                                Guid.NewGuid(),
                                dlg.IssueTitle,
                                dlg.IssueDescription,
                                dlg.Status,
                                dlg.Priority,
                                assignee,
                                now,
                                now,
                                IssueSourceType.Manual,
                                null,
                                null,
                                dlg.DueDate,
                                dlg.Level,
                                dlg.LocationText,
                                0,
                                string.IsNullOrWhiteSpace(dlg.RootCause) ? null : dlg.RootCause,
                                context.PinX,
                                context.PinY,
                                context.PinZ,
                                string.IsNullOrWhiteSpace(dlg.IssueType) ? null : dlg.IssueType,
                                string.IsNullOrWhiteSpace(dlg.IssueSubtype) ? null : dlg.IssueSubtype,
                                dlg.StartDate,
                                !dlg.CreateAsDraft,
                                watchers,
                                dlg.CustomFieldValues,
                                context.CoordinateMode,
                                context.PinMetersX,
                                context.PinMetersY,
                                context.PinMetersZ,
                                context.CameraPose,
                                context.ElementRefs,
                                actor,
                                actor);

                            _database.Add(createdIssue);
                            if (imageService != null && dlg.StagedSnapshots.Count > 0)
                            {
                                foreach (var snap in dlg.StagedSnapshots)
                                {
                                    if (snap != null)
                                    {
                                        imageService.AddSnapshot(createdIssue.Id, snap);
                                    }
                                }
                            }

                            if (attachmentService != null && dlg.PendingAttachmentPaths.Count > 0)
                            {
                                foreach (var path in dlg.PendingAttachmentPaths)
                                {
                                    attachmentService.AddAttachment(createdIssue.Id, path);
                                }
                            }

                            syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                            cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                            RefreshIssuesFromDatabase();
                            SelectIssueById(createdIssue.Id);
                            ShowToast(Loc.Format("RevitNew.CreatedToast", createdIssue.DisplayId));
                        }
                    }
                    catch (Exception ex)
                    {
                        ShowToast(ex.Message, isWarning: true);
                    }
                    finally
                    {
                        DeleteTemporarySnapshot(context?.SnapshotPngPath);
                    }
                });
            });
        }

        private static void DeleteTemporarySnapshot(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                var directory = Path.GetDirectoryName(path);
                var name = Path.GetFileName(directory);
                const string prefix = "BIMIssueSnap_";
                if (name.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(name.Substring(prefix.Length), "N", out _) &&
                    string.Equals(Path.GetDirectoryName(directory), Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(directory, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void SelectIssueById(Guid issueId)
        {
            var index = _filteredIssues.FindIndex(i => i.Id == issueId);
            if (index < 0)
            {
                var target = _allIssues.FirstOrDefault(i => i.Id == issueId);
                if (target != null)
                {
                    SetQuickView(QuickViewMode.All);
                    _searchBox.Text = string.Empty;
                    index = _filteredIssues.FindIndex(i => i.Id == issueId);
                }
            }

            if (index >= 0 && index < _issueCardList.Items.Count)
            {
                _issueCardList.SelectedIndex = index;
                _selectedIssueId = issueId;
                RenderSelectedIssueDetails();
                _bridge.UpdatePushpins(_filteredIssues, _selectedIssueId);
                ShowToast(Loc.Format("Revit.PinPickedNotice", _filteredIssues[index].DisplayId));
            }
            else
            {
                ShowToast(Loc.Get("Revit.PinPickNoneNotice"), isWarning: true);
            }
        }

        private void UpdatePushpinsButtonVisual()
        {
            if (_pushpinsButton == null)
            {
                return;
            }

            var visible = _bridge.PushpinsVisible;
            _pushpinsButton.Text = Loc.Get(visible ? "Revit.PushpinsOnButton" : "Revit.PushpinsOffButton");
            UiTheme.StyleFilterButton(_pushpinsButton, visible);
            ArrangeToolbarOverflow();
        }

        private void OpenIssueAttachmentsDialog()
        {
            var issue = SelectedIssue;
            if (issue == null || _attachmentService == null)
            {
                return;
            }

            var canAttach = CanAttachMedia(issue);
            using (var form = new IssueAttachmentsForm(issue, _attachmentService, viewOnly: !canAttach))
            {
                form.ShowDialog(ResolveDialogOwner());
                if (form.AttachmentsChanged)
                {
                    _syncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    RefreshIssuesFromDatabase();
                }
            }
        }

        private void OpenIssueHistoryDialog()
        {
            var issue = SelectedIssue;
            if (issue == null || _database == null)
            {
                return;
            }

            try
            {
                var history = _database.GetHistory(issue.Id);
                using (var dialog = new IssueHistoryForm(issue.Title, history))
                {
                    dialog.ShowDialog(ResolveDialogOwner());
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CopySelectedElementIds()
        {
            var issue = SelectedIssue;
            if (issue?.ElementRefs == null || issue.ElementRefs.Count == 0)
            {
                return;
            }

            var ids = issue.ElementRefs
                .Where(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0)
                .Select(r => r.RevitElementId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Distinct()
                .ToList();
            if (ids.Count == 0)
            {
                return;
            }

            Clipboard.SetText(string.Join(",", ids));
            ShowToast(Loc.Format("Revit.CopiedIdsNotice", ids.Count));
        }

        internal void OpenSettingsDialog()
        {
            AppSettings before = Loc.GetCurrentSettings().Clone();
            using (var form = new SettingsForm(teamSyncFolder: TeamDirectoryScope))
            {
                if (form.ShowDialog(ResolveDialogOwner()) == DialogResult.OK && form.ResultSettings != null)
                {
                    Loc.ApplySettings(form.ResultSettings, true);
                    if (before.DefaultShowPushpins != form.ResultSettings.DefaultShowPushpins)
                    {
                        _bridge.SetPushpinsEnabled(
                            form.ResultSettings.DefaultShowPushpins,
                            _ =>
                            {
                                if (!IsDisposed)
                                {
                                    BeginInvoke(new Action(UpdatePushpinsButtonVisual));
                                }
                            });
                    }

                    RefreshIssuesFromDatabase();
                }
            }
        }

        private void OpenConflictReview(string packageFile)
        {
            if (_database == null || _syncService == null || string.IsNullOrWhiteSpace(packageFile) || !File.Exists(packageFile))
            {
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                var coordinator = _syncCoordinator;
                var binding = coordinator?.Binding;
                analysis = _syncService.AnalyzePackage(
                    packageFile,
                    _modelKey,
                    _modelDisplayName,
                    binding?.ChannelId,
                    binding?.LastPushWatermarkUtc);
                using (var form = new SyncMergePreviewForm(_syncService, analysis))
                {
                    if (form.ShowDialog(ResolveDialogOwner()) == DialogResult.OK && form.MergeResult != null)
                    {
                        if (form.MergeResult.LocalResolutions > 0)
                            coordinator?.MarkLocalDirtyAndSchedulePush();
                        coordinator?.PullPendingNow();
                        if (form.MergeResult.LocalResolutions > 0)
                            coordinator?.PushPendingNow();
                        RefreshIssuesFromDatabase();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        /// <summary>
        /// R3: opens the oldest retained Cloud conflict package in Sync Conflict Preview (Keep Local /
        /// Accept Incoming); the coordinator then cleans up resolved packages and schedules a push.
        /// </summary>
        private void ResolveNextCloudConflict()
        {
            var coordinator = _cloudSyncCoordinator;
            if (coordinator == null || _database == null || _syncService == null)
            {
                return;
            }

            var path = coordinator.PendingConflictPackagePaths.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(path))
            {
                coordinator.CompleteConflictResolution(null);
                ShowToast(Loc.Get("CloudSync.ConflictsNoneLeft"), isWarning: false);
                RefreshSyncBadges();
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = coordinator.AnalyzePendingConflict(path);
                if (!analysis.Items.Any(item => item.Kind == SyncItemActionKind.Conflict))
                {
                    var left = coordinator.CompleteConflictResolution(null);
                    ShowToast(Loc.Format("CloudSync.ConflictsReviewedNotice", left), isWarning: left > 0);
                    RefreshSyncBadges();
                    return;
                }

                using (var form = new SyncMergePreviewForm(_syncService, analysis))
                {
                    if (form.ShowDialog(ResolveDialogOwner()) == DialogResult.OK && form.MergeResult != null)
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                        analysis = null;
                        var remaining = coordinator.CompleteConflictResolution(form.MergeResult);
                        RefreshIssuesFromDatabase();
                        ShowToast(Loc.Format("CloudSync.ConflictsReviewedNotice", remaining), isWarning: remaining > 0);
                        RefreshSyncBadges();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Revit.PaneTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private string GetIssuePrimaryImagePath(Guid issueId)
        {
            if (_imageService == null || issueId == Guid.Empty)
            {
                return null;
            }

            try
            {
                var first = _imageService.GetIssueImages(issueId).FirstOrDefault();
                if (first == null)
                {
                    return null;
                }

                var path = _imageService.GetImagePath(first);
                return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        private Image GetIssueThumbnail(Guid issueId)
        {
            if (_imageService == null || issueId == Guid.Empty)
            {
                return null;
            }

            if (_thumbnailCache.TryGetValue(issueId, out var cached))
            {
                return cached;
            }

            try
            {
                var first = _imageService.GetIssueImages(issueId).FirstOrDefault();
                if (first == null)
                {
                    _thumbnailCache[issueId] = null;
                    return null;
                }

                var path = _imageService.GetImagePath(first);
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    _thumbnailCache[issueId] = null;
                    return null;
                }

                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(fs))
                {
                    var thumb = new Bitmap(img, new Size(64, 48));
                    _thumbnailCache[issueId] = thumb;
                    return thumb;
                }
            }
            catch
            {
                return null;
            }
        }

        private int GetIssueCommentCount(Guid issueId)
        {
            return _commentCounts.TryGetValue(issueId, out var count) ? count : 0;
        }

        private void ClearThumbnailCache()
        {
            foreach (var img in _thumbnailCache.Values)
            {
                try
                {
                    img?.Dispose();
                }
                catch
                {
                }
            }

            _thumbnailCache.Clear();
        }

        private void SetInteractiveEnabled(bool enabled)
        {
            if (_newIssueButton != null)
            {
                _newIssueButton.Enabled = enabled && !IsEffectivelyReadOnly;
            }
            if (_newIssueDropdownButton != null)
            {
                _newIssueDropdownButton.Enabled = _newIssueButton != null ? _newIssueButton.Enabled : (enabled && !IsEffectivelyReadOnly);
            }
            _syncNowButton.Enabled = enabled;
            _oneDriveButton.Enabled = enabled;
            if (_activityBellButton != null) _activityBellButton.Enabled = enabled;
            _pushpinsButton.Enabled = enabled;
            _pickPinButton.Enabled = enabled;
            var selectedIssue = SelectedIssue;
            var canAttach = CanAttachMedia(selectedIssue);
            if (_publishDraftButton != null) _publishDraftButton.Enabled = enabled && CanPublishIssueInRevit(selectedIssue);
            if (_editIssueButton != null) _editIssueButton.Enabled = enabled && CanEditIssueInRevit(selectedIssue);
            if (_deleteIssueButton != null) _deleteIssueButton.Enabled = enabled && CanDeleteIssueInRevit(selectedIssue);
            _capture3dButton.Enabled = enabled && canAttach;
            _historyButton.Enabled = enabled && selectedIssue != null;
            _quickAllButton.Enabled = enabled;
            _quickMineButton.Enabled = enabled;
            _quickWatchingButton.Enabled = enabled;
            _quickOpenButton.Enabled = enabled;
            _quickReviewButton.Enabled = enabled;
            _searchBox.Enabled = enabled;
            _statusFilterCombo.Enabled = enabled;
            _priorityFilterCombo.Enabled = enabled;
            _sourceFilterCombo.Enabled = enabled;
            _issueCardList.Enabled = enabled;
            _sendReplyButton.Enabled = enabled && canAttach;
            _attachPhotoButton.Enabled = enabled && canAttach;
            _replyBox.Enabled = enabled && canAttach;
        }

        private void RefreshSyncBadges()
        {
            UpdateSyncBadges(_syncCoordinator?.Binding, _syncCoordinator?.CurrentSnapshot);
        }

        private void UpdateSyncBadges(OneDriveSyncBinding binding, ChannelSyncSnapshot snapshot)
        {
            ArrangeToolbarOverflow();
            if (_cloudSyncButton != null)
            {
                UiTheme.StyleFilterButton(_cloudSyncButton, _cloudSyncCoordinator != null);
            }

            if (_cloudSyncCoordinator != null)
            {
                var coordMode = binding?.CoordinateMode ?? _bridge.ActiveCoordinateMode;
                if (Enum.TryParse<CoordinateSystemMode>(_cloudSyncCoordinator.Binding?.CoordinateMode, true, out var cloudCoordMode))
                {
                    coordMode = cloudCoordMode;
                }
                var coordText = coordMode == CoordinateSystemMode.ProjectInternal
                    ? Loc.Get("Revit.CoordInternalShort")
                    : Loc.Get("Revit.CoordSharedShort");
                _coordBadge.SetPill(coordText, UiTheme.BrandDark, UiTheme.BrandSoft);

                var cloudSnap = _cloudSyncCoordinator.CurrentSnapshot;
                var cloudStatus = cloudSnap?.Status ?? ChannelAutoSyncStatus.Disabled;
                switch (cloudStatus)
                {
                    case ChannelAutoSyncStatus.Syncing:
                        _syncBadge.SetPill(Loc.Get("Revit.CloudBadgeSyncing"), UiTheme.BrandDark, UiTheme.BrandSoft);
                        break;
                    case ChannelAutoSyncStatus.Synced:
                        var stamp = cloudSnap?.LastSyncedAtUtc.HasValue == true
                            ? cloudSnap.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm")
                            : "OK";
                        var revPart = (cloudSnap?.LastSnapshotRevision ?? 0) > 0
                            ? "rev #" + cloudSnap.LastSnapshotRevision.ToString(CultureInfo.InvariantCulture) + " · "
                            : string.Empty;
                        var targetTag = _cloudSyncCoordinator.Binding?.ShortTargetTag;
                        var syncedBadgeArg = !string.IsNullOrWhiteSpace(targetTag)
                            ? targetTag + " · " + revPart + stamp
                            : revPart + stamp;
                        _syncBadge.SetPill(Loc.Format("Revit.CloudBadgeSynced", syncedBadgeArg), UiTheme.Success, UiTheme.SuccessSoft);
                        break;
                    case ChannelAutoSyncStatus.Conflict:
                        // R3: clickable — opens the retained Cloud conflict package for review.
                        _syncBadge.SetPill(
                            Loc.Format("Revit.CloudBadgeConflicts", Math.Max(1, cloudSnap?.PendingConflictFiles?.Count ?? 1)),
                            UiTheme.Danger,
                            UiTheme.DangerSoft);
                        break;
                    case ChannelAutoSyncStatus.Error:
                        _syncBadge.SetPill(Loc.Get("Revit.CloudBadgeError"), UiTheme.Danger, UiTheme.DangerSoft);
                        break;
                    case ChannelAutoSyncStatus.Disabled:
                        _syncBadge.SetPill(Loc.Get("CloudSync.StatusBarManual"), UiTheme.Ink2, UiTheme.NeutralSoft);
                        break;
                    default:
                        var pendingOutbox = cloudSnap?.PendingOutboxCount ?? 0;
                        _syncBadge.SetPill(
                            pendingOutbox > 0
                                ? Loc.Format("CloudSync.OfflinePendingSummary", pendingOutbox)
                                : Loc.Get("Revit.CloudBadgeOffline"),
                            UiTheme.Warn,
                            UiTheme.WarnSoft);
                        break;
                }

                _toolTip?.SetToolTip(_syncBadge, Loc.Get(
                    (cloudSnap?.PendingConflictFiles?.Count ?? 0) > 0 ? "Tip.Revit.CloudConflictBadge" : "Tip.CloudDirectStatus"));
                ArrangeHeaderBadges();
                return;
            }

            if (binding == null)
            {
                _coordBadge.SetPill(Loc.Get("Revit.CoordSharedShort"), UiTheme.Ink2, UiTheme.NeutralSoft);
                _syncBadge.SetPill(Loc.Get("Channel.StatusOffline"), UiTheme.Warn, UiTheme.WarnSoft);
                ArrangeHeaderBadges();
                return;
            }

            var oneDriveCoord = binding.CoordinateMode == CoordinateSystemMode.ProjectInternal
                ? Loc.Get("Revit.CoordInternalShort")
                : Loc.Get("Revit.CoordSharedShort");
            _coordBadge.SetPill(oneDriveCoord, UiTheme.BrandDark, UiTheme.BrandSoft);

            var status = snapshot?.Status ?? ChannelAutoSyncStatus.Disabled;
            switch (status)
            {
                case ChannelAutoSyncStatus.Syncing:
                    _syncBadge.SetPill(Loc.Get("Channel.StatusSyncing"), UiTheme.BrandDark, UiTheme.BrandSoft);
                    break;
                case ChannelAutoSyncStatus.Synced:
                    var stamp = snapshot?.LastSyncedAtUtc.HasValue == true
                        ? snapshot.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm")
                        : "OK";
                    _syncBadge.SetPill(Loc.Format("Channel.StatusSynced", stamp), UiTheme.Success, UiTheme.SuccessSoft);
                    break;
                case ChannelAutoSyncStatus.Conflict:
                    _syncBadge.SetPill(
                        Loc.Format("Channel.StatusConflicts", snapshot?.PendingConflictFiles?.Count ?? 1),
                        UiTheme.Danger,
                        UiTheme.DangerSoft);
                    break;
                case ChannelAutoSyncStatus.Error:
                    _syncBadge.SetPill(Loc.Get("Channel.StatusError"), UiTheme.Danger, UiTheme.DangerSoft);
                    break;
                default:
                    _syncBadge.SetPill(Loc.Get("Channel.StatusOffline"), UiTheme.Warn, UiTheme.WarnSoft);
                    break;
            }

            ArrangeHeaderBadges();
        }

        private void ApplyConnectBannerVisibility()
        {
            if (_database == null)
            {
                return;
            }

            if (_syncCoordinator == null && _cloudSyncCoordinator == null)
            {
                _connectBannerLabel.Text = Loc.Get("Revit.ConnectBannerCloudText");
                _connectBannerButton.Text = Loc.Get("Revit.ConnectBannerCloudButton");
                _connectBannerButton.Visible = true;
                _connectBannerPanel.Visible = true;
            }
            else
            {
                _connectBannerPanel.Visible = false;
            }
        }

        private void UpdateCountStatusLabel()
        {
            var coordLabel = Loc.Format(
                "Revit.CoordsLabel",
                _bridge.ActiveCoordinateMode == CoordinateSystemMode.ProjectInternal
                    ? Loc.Get("Revit.CoordInternalShort")
                    : Loc.Get("Revit.CoordSharedShort"));
            _countStatusLabel.Text = Loc.TextFormat("{0} / {1} issues · {2}", "{0} / {1} ประเด็น · {2}",
                _filteredIssues.Count, _allIssues.Count, coordLabel);
        }

        private void ShowToast(string message, bool isWarning = false)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            _toastLabel.Text = message;
            _toastLabel.ForeColor = isWarning ? UiTheme.Warn : UiTheme.Success;
            _toastLabel.Visible = true;
            _toastClearTimer.Stop();
            _toastClearTimer.Start();
        }

        private void PopulateFilterCombos()
        {
            _suppressFilterEvents = true;
            try
            {
                var stIndex = Math.Max(0, _statusFilterCombo.SelectedIndex);
                var prIndex = Math.Max(0, _priorityFilterCombo.SelectedIndex);
                var srIndex = Math.Max(0, _sourceFilterCombo.SelectedIndex);

                _statusFilterCombo.Items.Clear();
                _statusFilterCombo.Items.Add(Loc.Get("Revit.FilterAllStatuses"));
                foreach (IssueStatus st in Enum.GetValues(typeof(IssueStatus)))
                {
                    _statusFilterCombo.Items.Add(Loc.Status(st));
                }

                _priorityFilterCombo.Items.Clear();
                _priorityFilterCombo.Items.Add(Loc.Get("Revit.FilterAllPriorities"));
                foreach (IssuePriority pr in Enum.GetValues(typeof(IssuePriority)))
                {
                    _priorityFilterCombo.Items.Add(Loc.Priority(pr));
                }

                _sourceFilterCombo.Items.Clear();
                _sourceFilterCombo.Items.Add(Loc.Get("Revit.FilterAllSources"));
                foreach (IssueSourceType src in Enum.GetValues(typeof(IssueSourceType)))
                {
                    _sourceFilterCombo.Items.Add(Loc.Source(src));
                }

                _statusFilterCombo.SelectedIndex = Math.Min(stIndex, _statusFilterCombo.Items.Count - 1);
                _priorityFilterCombo.SelectedIndex = Math.Min(prIndex, _priorityFilterCombo.Items.Count - 1);
                _sourceFilterCombo.SelectedIndex = Math.Min(srIndex, _sourceFilterCombo.Items.Count - 1);
            }
            finally
            {
                _suppressFilterEvents = false;
            }
        }

        private void ApplyLocalizedTexts()
        {
            if (_languageToggleButton != null)
            {
                _languageToggleButton.Text = Loc.ShortLanguageCode;
            }
            UpdateAccountBadge();
            if (_newIssueButton != null) _newIssueButton.Text = Loc.Get("RevitNew.Button");
            _syncNowButton.Text = Loc.Get("Revit.SyncNowButton");
            if (_cloudSyncButton != null) _cloudSyncButton.Text = Loc.Get("Revit.CloudSyncButton");
            _oneDriveButton.Text = Loc.Get("Revit.OneDriveFolderButton");
            UpdateActivityButtonBadge();
            _pushpinsButton.Text = Loc.Get(_bridge.PushpinsVisible ? "Revit.PushpinsOnButton" : "Revit.PushpinsOffButton");
            _pickPinButton.Text = Loc.Get("Revit.PickPinButton");
            _settingsButton.Text = Loc.Get("Revit.SettingsButton");
            _toolbarMoreButton.Text = Loc.Get("Revit.MoreButton");
            _connectBannerButton.Text = Loc.Get("Revit.ConnectBannerCloudButton");
            if (string.IsNullOrWhiteSpace(_modelKey))
                _connectBannerLabel.Text = Loc.Get("Revit.SaveModelHint");
            else
                ApplyConnectBannerVisibility();
            ApplyPlaceholder(_searchBox, Loc.Get("Revit.SearchPlaceholder"));
            ApplyPlaceholder(_replyBox, Loc.Get("Revit.ReplyPlaceholder"));
            _zoom3dButton.Text = Loc.Get("Revit.ActionZoom3D");
            _sectionBoxButton.Text = Loc.Get("Revit.ActionSectionBox");
            UpdateSectionBoxButtonStyle();
            if (_publishDraftButton != null) _publishDraftButton.Text = Loc.Get("Action.Publish");
            if (_editIssueButton != null) _editIssueButton.Text = Loc.Get("Action.Edit");
            _selectElementsButton.Text = Loc.Get("Revit.ActionSelect");
            _capture3dButton.Text = Loc.Get("Revit.Capture3DButton");
            _copyIdsButton.Text = Loc.Get("Revit.ActionCopyIds");
            _historyButton.Text = Loc.Get("Revit.ActionHistory");
            if (_deleteIssueButton != null) _deleteIssueButton.Text = Loc.Get("Action.Delete");
            _attachPhotoButton.Text = Loc.Get("Revit.AttachPhotoButton");
            _sendReplyButton.Text = Loc.Get("Revit.SendReplyButton");
            _detailEmptyLabel.Text = Loc.Get("Revit.NoSelectionHint");
            _noElementsLabel.Text = Loc.Get("Revit.NoElementsRecorded");

            PopulateFilterCombos();
            UpdateQuickPillCounts();
            UpdateCountStatusLabel();
            UpdateSyncBadges(_syncCoordinator?.Binding, _syncCoordinator?.CurrentSnapshot);
            RenderSelectedIssueDetails();
            _issueCardList.Invalidate();
            ApplyButtonToolTips();
            ApplyResponsiveLayouts();
        }

        private void ApplyButtonToolTips()
        {
            if (_toolTip == null || IsDisposed || Disposing)
            {
                return;
            }

            void SetTip(Control control, string key)
            {
                if (control != null && !control.IsDisposed)
                {
                    _toolTip.SetToolTip(control, Loc.Get(key));
                }
            }

            SetTip(_accountButton, "Tip.Auth.HeaderButton");
            SetTip(_languageToggleButton, "Header.LangToggleTooltip");
            UpdateDocNameTooltip();
            SetTip(_coordBadge, ShouldShowLegacyOneDriveUi() ? "Tip.Revit.CoordBadge" : "Tip.Revit.CloudSync");
            SetTip(_syncBadge, _cloudSyncCoordinator != null ? "Tip.CloudDirectStatus" : "Tip.Revit.SyncBadge");
            SetTip(_newIssueButton, "RevitNew.ButtonTip");
            SetTip(_newIssueDropdownButton, "Tip.RevitNew.Dropdown");
            SetTip(_syncNowButton, "Tip.Revit.SyncNow");
            SetTip(_cloudSyncButton, "Tip.Revit.CloudSync");
            SetTip(_oneDriveButton, "Tip.Revit.OneDriveFolder");
            SetTip(_pushpinsButton, "Tip.Revit.Pushpins");
            SetTip(_pickPinButton, "Tip.Revit.PickPin");
            SetTip(_settingsButton, "Tip.Revit.Settings");
            SetTip(_toolbarMoreButton, "Tip.Revit.ToolbarMore");
            SetTip(_connectBannerButton, "Tip.Revit.ConnectBannerCloud");

            SetTip(_quickAllButton, "Tip.Revit.QuickAll");
            SetTip(_quickMineButton, "Tip.Revit.QuickMine");
            SetTip(_quickWatchingButton, "Tip.Revit.QuickWatching");
            SetTip(_quickOpenButton, "Tip.Revit.QuickOpen");
            SetTip(_quickReviewButton, "Tip.Revit.QuickReview");
            SetTip(_quickMoreButton, "Tip.Revit.QuickMore");

            SetTip(_searchBox, "Tip.Revit.Search");
            SetTip(_clearSearchButton, "Tip.Revit.ClearSearch");
            SetTip(_statusFilterCombo, "Tip.Revit.StatusFilter");
            SetTip(_priorityFilterCombo, "Tip.Revit.PriorityFilter");
            SetTip(_sourceFilterCombo, "Tip.Revit.SourceFilter");

            SetTip(_detailDraftPill, "Tip.Revit.DraftPill");
            SetTip(_detailStatusPill, "Tip.Revit.StatusPill");
            SetTip(_detailPriorityPill, "Tip.Revit.PriorityPill");
            SetTip(_zoom3dButton, "Tip.Revit.Zoom3D");
            SetTip(_sectionBoxButton, "Tip.Revit.SectionBox");
            SetTip(_sectionBoxDropdownButton, "Tip.Revit.SectionBoxDrop");
            SetTip(_publishDraftButton, "Tip.Revit.PublishDraft");
            SetTip(_editIssueButton, "Tip.Revit.EditIssue");
            SetTip(_selectElementsButton, "Tip.Revit.SelectElements");
            var hasBeforeImage = _capture3dButton != null
                && string.Equals(_capture3dButton.Text, Loc.Get("Revit.Capture3DAfterButton"), StringComparison.Ordinal);
            SetTip(_capture3dButton, hasBeforeImage ? "Tip.Images.CaptureAfter" : "Tip.Revit.Capture3D");
            SetTip(_photosButton, "Tip.Revit.Photos");
            SetTip(_attachmentsButton, "Tip.Revit.Attachments");
            SetTip(_copyIdsButton, "Tip.Revit.CopyIds");
            SetTip(_historyButton, "Tip.Revit.History");
            SetTip(_deleteIssueButton, "Tip.Revit.DeleteIssue");
            SetTip(_actionMoreButton, "Tip.Revit.ActionMore");

            SetTip(_replyBox, "Tip.Revit.ReplyBox");
            SetTip(_attachPhotoButton, hasBeforeImage ? "Tip.Images.AddFile" : "Tip.Revit.AttachPhoto");
            SetTip(_sendReplyButton, "Tip.Revit.SendReply");
        }

        private void ApplyResponsiveLayouts()
        {
            ArrangeHeaderBadges();
            ArrangeToolbarOverflow();
            ArrangeQuickViewOverflow();
            ArrangeDetailActionOverflow();
        }

        internal bool ShouldShowLegacyOneDriveUi()
        {
            var settings = Loc.GetCurrentSettings();
            var binding = _database == null ? null : settings.FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            return SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings, binding);
        }

        private void ArrangeToolbarOverflow()
        {
            if (_toolbarPanel == null)
            {
                return;
            }

            var showLegacy = ShouldShowLegacyOneDriveUi();
            BIMIssueManagerRevitApp.UpdateOneDriveRibbonVisibility(showLegacy);
            _toolTip?.SetToolTip(_coordBadge, Loc.Get(showLegacy ? "Tip.Revit.CoordBadge" : "Tip.Revit.CloudSync"));
            if (!showLegacy)
                _oneDriveButton.Visible = false;

            if (_toolbarPanel == null || _newIssueButton == null || _newIssueDropdownButton == null || _toolbarMoreButton == null)
            {
                return;
            }

            var secondaryButtons = new[] { _syncNowButton, _cloudSyncButton, _oneDriveButton, _pushpinsButton, _pickPinButton, _settingsButton }
                .Where(button => button != null && (showLegacy || button != _oneDriveButton))
                .ToArray();

            const int gap = 4;
            const int widthBuffer = 10;
            const int dropWidth = 22;
            var leftPad = _toolbarPanel.Padding.Left;
            var rightPad = _toolbarPanel.Padding.Right;
            var barWidth = _toolbarPanel.ClientSize.Width;
            if (barWidth <= 20)
            {
                return;
            }

            _toolbarMoreButton.AutoSize = true;
            var moreWidth = Math.Max(34, _toolbarMoreButton.PreferredSize.Width + 6);
            var y = Math.Max(2, (_toolbarPanel.ClientSize.Height - 26) / 2);

            var mainWidth = _newIssueButton.PreferredSize.Width + widthBuffer;
            _newIssueButton.Visible = true;
            _newIssueButton.SetBounds(leftPad, y, mainWidth, 26);

            _newIssueDropdownButton.Visible = true;
            _newIssueDropdownButton.SetBounds(_newIssueButton.Right + 1, y, dropWidth, 26);

            var x = _newIssueDropdownButton.Right + gap;
            var maxRight = barWidth - rightPad - moreWidth - gap;
            for (var i = 0; i < secondaryButtons.Length; i++)
            {
                var btn = secondaryButtons[i];
                var btnWidth = btn.PreferredSize.Width + widthBuffer;
                if (x + btnWidth <= maxRight)
                {
                    btn.Visible = true;
                    btn.SetBounds(x, y, btnWidth, 26);
                    x += btnWidth + gap;
                }
                else
                {
                    btn.Visible = false;
                }
            }

            _toolbarMoreButton.Visible = true;
            _toolbarMoreButton.SetBounds(Math.Max(_newIssueDropdownButton.Right + gap, barWidth - rightPad - moreWidth), y, moreWidth, 26);
        }

        private void ShowNewIssueMenu()
        {
            if (_newIssueMenu == null || _newIssueButton == null || _newIssueButton.IsDisposed)
            {
                return;
            }

            UiTheme.AttachMenuRichToolTips(_newIssueMenu);
            _newIssueMenu.Items.Clear();

            var canCreate = _newIssueButton.Enabled;
            var pickPinItem = new ToolStripMenuItem(
                Loc.Get("RevitNew.MenuPickPin").Replace("&", "&&"),
                null,
                (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.PickPin))
            {
                Enabled = canCreate,
                ToolTipText = Loc.Get("Tip.RevitNew.MenuPickPin")
            };

            var fromSelItem = new ToolStripMenuItem(
                Loc.Get("RevitNew.MenuFromSelection").Replace("&", "&&"),
                null,
                (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.FromSelection))
            {
                Enabled = canCreate,
                ToolTipText = Loc.Get("Tip.RevitNew.MenuFromSelection")
            };

            var directFormItem = new ToolStripMenuItem(
                Loc.Get("RevitNew.MenuDirectForm").Replace("&", "&&"),
                null,
                (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.DirectForm))
            {
                Enabled = canCreate,
                ToolTipText = Loc.Get("Tip.RevitNew.MenuDirectForm")
            };

            var fromTemplateMenu = new ToolStripMenuItem(Loc.Get("Menu.New.FromTemplate").Replace("&", "&&"))
            {
                ToolTipText = Loc.Get("Tip.RevitNew.MenuFromTemplate")
            };

            var templates = IssueTemplateService.LoadAll();
            foreach (var tpl in templates)
            {
                var selectedTemplate = tpl.Clone();
                var tplItem = new ToolStripMenuItem((selectedTemplate.Name ?? string.Empty).Replace("&", "&&"));

                var tplPickItem = new ToolStripMenuItem(
                    Loc.Get("RevitNew.MenuPickPin").Replace("&", "&&"),
                    null,
                    (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.PickPin, selectedTemplate))
                {
                    Enabled = canCreate,
                    ToolTipText = Loc.Get("Tip.RevitNew.MenuPickPin")
                };

                var tplSelItem = new ToolStripMenuItem(
                    Loc.Get("RevitNew.MenuFromSelection").Replace("&", "&&"),
                    null,
                    (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.FromSelection, selectedTemplate))
                {
                    Enabled = canCreate,
                    ToolTipText = Loc.Get("Tip.RevitNew.MenuFromSelection")
                };

                var tplDirectItem = new ToolStripMenuItem(
                    Loc.Get("RevitNew.MenuDirectForm").Replace("&", "&&"),
                    null,
                    (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.DirectForm, selectedTemplate))
                {
                    Enabled = canCreate,
                    ToolTipText = Loc.Get("Tip.RevitNew.MenuDirectForm")
                };

                tplItem.DropDownItems.Add(tplPickItem);
                tplItem.DropDownItems.Add(tplSelItem);
                tplItem.DropDownItems.Add(tplDirectItem);
                fromTemplateMenu.DropDownItems.Add(tplItem);
            }

            fromTemplateMenu.Enabled = canCreate && templates.Count > 0;

            var manageTemplatesItem = new ToolStripMenuItem(
                Loc.Get("Menu.New.ManageTemplates").Replace("&", "&&"),
                null,
                (s, e) => OpenTemplateManagerFromRevit())
            {
                ToolTipText = Loc.Get("Tip.RevitNew.MenuManageTemplates")
            };

            _newIssueMenu.Items.Add(pickPinItem);
            _newIssueMenu.Items.Add(fromSelItem);
            _newIssueMenu.Items.Add(directFormItem);
            _newIssueMenu.Items.Add(new ToolStripSeparator());
            _newIssueMenu.Items.Add(fromTemplateMenu);
            _newIssueMenu.Items.Add(manageTemplatesItem);

            _newIssueMenu.Show(_newIssueButton, new Point(0, _newIssueButton.Height));
        }

        private void OpenTemplateManagerFromRevit()
        {
            using (var dialog = new TemplateManagerForm(BuildKnownRevitAssignees(), TeamDirectoryScope))
            {
                dialog.ShowDialog(ResolveDialogOwner());
            }
        }

        private void ArrangeQuickViewOverflow()
        {
            if (_quickViewPanel == null)
            {
                return;
            }

            var buttons = new[] { _quickAllButton, _quickMineButton, _quickWatchingButton, _quickOpenButton, _quickReviewButton };
            ArrangePriorityPlusBar(_quickViewPanel, buttons, _quickMoreButton, alwaysKeepMoreVisible: false);
        }

        private void ArrangeDetailActionOverflow()
        {
            if (_actionBarPanel == null || _zoom3dButton == null || _sectionBoxButton == null || _sectionBoxDropdownButton == null || _actionMoreButton == null)
            {
                return;
            }

            const int gap = 4;
            const int widthBuffer = 10;
            var leftPad = _actionBarPanel.Padding.Left;
            var rightPad = _actionBarPanel.Padding.Right;
            var barWidth = _actionBarPanel.ClientSize.Width;
            if (barWidth <= 20)
            {
                return;
            }

            _actionMoreButton.AutoSize = true;
            var moreWidth = Math.Max(34, _actionMoreButton.PreferredSize.Width + 6);
            var y = Math.Max(2, (_actionBarPanel.ClientSize.Height - 26) / 2);

            var showPublishButton = _publishDraftButton != null && SelectedIssue != null && !SelectedIssue.IsPublished;
            if (_publishDraftButton != null && !showPublishButton)
            {
                _publishDraftButton.Visible = false;
            }

            var secondaryList = new List<Button>(9);
            if (showPublishButton)
            {
                secondaryList.Add(_publishDraftButton);
            }
            if (_editIssueButton != null)
            {
                secondaryList.Add(_editIssueButton);
            }
            secondaryList.Add(_selectElementsButton);
            secondaryList.Add(_capture3dButton);
            secondaryList.Add(_photosButton);
            secondaryList.Add(_attachmentsButton);
            secondaryList.Add(_copyIdsButton);
            secondaryList.Add(_historyButton);
            if (_deleteIssueButton != null)
            {
                secondaryList.Add(_deleteIssueButton);
            }

            var secondaryButtons = secondaryList.ToArray();
            var zoomWidth = _zoom3dButton.PreferredSize.Width + widthBuffer;
            var secMainWidth = _sectionBoxButton.PreferredSize.Width + widthBuffer;
            const int secDropWidth = 22;
            var secSplitTotalWidth = secMainWidth + secDropWidth - 1;

            var totalAllWidth = zoomWidth + gap + secSplitTotalWidth;
            for (var i = 0; i < secondaryButtons.Length; i++)
            {
                totalAllWidth += gap + secondaryButtons[i].PreferredSize.Width + widthBuffer;
            }

            var needMore = leftPad + totalAllWidth + rightPad > barWidth;
            var maxRight = barWidth - rightPad - (needMore ? moreWidth + gap : 0);

            var x = leftPad;
            _zoom3dButton.Visible = true;
            _zoom3dButton.SetBounds(x, y, zoomWidth, 26);
            x += zoomWidth + gap;

            var anyHidden = false;
            if (x + secSplitTotalWidth <= maxRight)
            {
                _sectionBoxButton.Visible = true;
                _sectionBoxDropdownButton.Visible = true;
                _sectionBoxButton.SetBounds(x, y, secMainWidth, 26);
                _sectionBoxDropdownButton.SetBounds(_sectionBoxButton.Right - 1, y, secDropWidth, 26);
                x = _sectionBoxDropdownButton.Right + gap;
            }
            else
            {
                _sectionBoxButton.Visible = false;
                _sectionBoxDropdownButton.Visible = false;
                anyHidden = true;
            }

            for (var i = 0; i < secondaryButtons.Length; i++)
            {
                var btn = secondaryButtons[i];
                var btnWidth = btn.PreferredSize.Width + widthBuffer;
                if (x + btnWidth <= maxRight)
                {
                    btn.Visible = true;
                    btn.SetBounds(x, y, btnWidth, 26);
                    x += btnWidth + gap;
                }
                else
                {
                    btn.Visible = false;
                    anyHidden = true;
                }
            }

            if (anyHidden)
            {
                _actionMoreButton.Visible = true;
                _actionMoreButton.SetBounds(Math.Max(leftPad + zoomWidth + gap, barWidth - rightPad - moreWidth), y, moreWidth, 26);
            }
            else
            {
                _actionMoreButton.Visible = false;
            }
        }

        private static void ArrangePriorityPlusBar(
            Panel host,
            Button[] orderedButtons,
            Button moreButton,
            bool alwaysKeepMoreVisible)
        {
            if (host == null || orderedButtons == null || orderedButtons.Length == 0 || moreButton == null)
            {
                return;
            }

            const int gap = 4;
            const int widthBuffer = 10;
            var leftPad = host.Padding.Left;
            var rightPad = host.Padding.Right;
            var barWidth = host.ClientSize.Width;
            if (barWidth <= 20)
            {
                return;
            }

            moreButton.AutoSize = true;
            var moreWidth = Math.Max(34, moreButton.PreferredSize.Width + 6);
            var y = Math.Max(2, (host.ClientSize.Height - 26) / 2);

            // Calculate which secondary buttons fit when reserving space for More button.
            var totalAllWidth = orderedButtons.Sum(b => b.PreferredSize.Width + widthBuffer) + (gap * (orderedButtons.Length - 1));
            var needMore = alwaysKeepMoreVisible || (leftPad + totalAllWidth + rightPad > barWidth);
            var maxRight = barWidth - rightPad - (needMore ? moreWidth + gap : 0);

            var x = leftPad;
            var anyHidden = false;
            for (var i = 0; i < orderedButtons.Length; i++)
            {
                var btn = orderedButtons[i];
                var btnWidth = btn.PreferredSize.Width + widthBuffer;
                if (i == 0 || x + btnWidth <= maxRight)
                {
                    btn.Visible = true;
                    btn.SetBounds(x, y, btnWidth, 26);
                    x += btnWidth + gap;
                }
                else
                {
                    btn.Visible = false;
                    anyHidden = true;
                }
            }

            if (anyHidden || alwaysKeepMoreVisible)
            {
                moreButton.Visible = true;
                moreButton.SetBounds(Math.Max(leftPad + orderedButtons[0].Width + gap, barWidth - rightPad - moreWidth), y, moreWidth, 26);
            }
            else
            {
                moreButton.Visible = false;
            }
        }

        private void ShowToolbarOverflowMenu()
        {
            UiTheme.AttachMenuRichToolTips(_toolbarOverflowMenu);
            _toolbarOverflowMenu.Items.Clear();
            if (_newIssueButton != null && !_newIssueButton.Visible)
            {
                var newItem = new ToolStripMenuItem(_newIssueButton.Text, null, (s, e) => StartNewIssueFromRevit())
                {
                    Enabled = _newIssueButton.Enabled,
                    ToolTipText = Loc.Get("RevitNew.ButtonTip")
                };
                _toolbarOverflowMenu.Items.Add(newItem);
            }

            if (!_syncNowButton.Visible)
            {
                var syncItem = new ToolStripMenuItem(_syncNowButton.Text, null, (s, e) => TriggerSyncNow(showFeedbackDialog: false))
                {
                    Enabled = _syncNowButton.Enabled,
                    ToolTipText = Loc.Get("Tip.Revit.SyncNow")
                };
                _toolbarOverflowMenu.Items.Add(syncItem);
            }

            if (_cloudSyncButton != null && !_cloudSyncButton.Visible)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripMenuItem(_cloudSyncButton.Text, null, (s, e) => ShowCloudSyncDialog())
                {
                    ToolTipText = Loc.Get("Tip.Revit.CloudSync")
                });
            }

            if (ShouldShowLegacyOneDriveUi() && !_oneDriveButton.Visible)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripMenuItem(_oneDriveButton.Text, null, (s, e) => ShowOneDriveChannelDialog())
                {
                    ToolTipText = Loc.Get("Tip.Revit.OneDriveFolder")
                });
            }

            if (!_pushpinsButton.Visible)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripMenuItem(_pushpinsButton.Text, null, (s, e) => TogglePushpins())
                {
                    ToolTipText = Loc.Get("Tip.Revit.Pushpins")
                });
            }

            if (!_pickPinButton.Visible)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripMenuItem(_pickPinButton.Text, null, (s, e) => PickPushpinFromViewport())
                {
                    ToolTipText = Loc.Get("Tip.Revit.PickPin")
                });
            }

            if (!_settingsButton.Visible)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripMenuItem(_settingsButton.Text, null, (s, e) => OpenSettingsDialog())
                {
                    ToolTipText = Loc.Get("Tip.Revit.Settings")
                });
            }

            if (_toolbarOverflowMenu.Items.Count > 0)
            {
                _toolbarOverflowMenu.Items.Add(new ToolStripSeparator());
            }

            var folderPath = _syncCoordinator?.Binding?.FolderPath;
            var openFolderItem = new ToolStripMenuItem(Loc.Get("Revit.OpenSyncFolderMenu"))
            {
                Enabled = !string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath),
                ToolTipText = Loc.Get("Tip.Revit.OpenSyncFolder")
            };
            openFolderItem.Click += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true });
                }
                catch
                {
                }
            };
            if (ShouldShowLegacyOneDriveUi())
                _toolbarOverflowMenu.Items.Add(openFolderItem);
            else
                openFolderItem.Dispose();

            var conflictFiles = _syncCoordinator?.CurrentSnapshot?.PendingConflictFiles;
            var cloudConflictCount = _cloudSyncCoordinator?.PendingConflictCount ?? 0;
            var conflictItem = new ToolStripMenuItem(Loc.Get("Revit.ReviewConflictsMenu"))
            {
                Enabled = (conflictFiles != null && conflictFiles.Count > 0) || cloudConflictCount > 0,
                ToolTipText = Loc.Get(cloudConflictCount > 0 ? "Tip.CloudSync.ReviewConflicts" : "Tip.Revit.ReviewConflicts")
            };
            conflictItem.Click += (s, e) =>
            {
                if (_cloudSyncCoordinator != null && _cloudSyncCoordinator.PendingConflictCount > 0)
                {
                    ResolveNextCloudConflict();
                }
                else if (conflictFiles != null && conflictFiles.Count > 0)
                {
                    OpenConflictReview(conflictFiles[0]);
                }
            };
            _toolbarOverflowMenu.Items.Add(conflictItem);

            _toolbarOverflowMenu.Show(_toolbarMoreButton, new Point(0, _toolbarMoreButton.Height + 2));
        }

        private void ShowQuickOverflowMenu()
        {
            UiTheme.AttachMenuRichToolTips(_quickOverflowMenu);
            _quickOverflowMenu.Items.Clear();
            foreach (var btn in new[] { _quickAllButton, _quickMineButton, _quickWatchingButton, _quickOpenButton, _quickReviewButton })
            {
                if (btn.Visible || !(btn.Tag is QuickViewMode mode))
                {
                    continue;
                }

                var item = new ToolStripMenuItem(btn.Text)
                {
                    Checked = _activeQuickView == mode,
                    ToolTipText = _toolTip?.GetToolTip(btn) ?? string.Empty
                };
                item.Click += (s, e) => SetQuickView(mode);
                _quickOverflowMenu.Items.Add(item);
            }

            if (_quickOverflowMenu.Items.Count > 0)
            {
                _quickOverflowMenu.Show(_quickMoreButton, new Point(0, _quickMoreButton.Height + 2));
            }
        }

        private void ShowActionOverflowMenu()
        {
            UiTheme.AttachMenuRichToolTips(_actionOverflowMenu);
            _actionOverflowMenu.Items.Clear();
            if (_sectionBoxButton != null && !_sectionBoxButton.Visible)
            {
                var cropLabel = _lastSectionBoxFitElements ? Loc.Get("Revit.SectionBoxFitElements") :
                    Loc.TextFormat("{0} (±{1:0.0} m)", "{0} (±{1:0.0} ม.)", Loc.Get("Revit.ActionSectionBox"), _lastSectionBoxRadiusMeters);
                var cropItem = new ToolStripMenuItem(cropLabel)
                {
                    ToolTipText = Loc.Get("Tip.Revit.SectionBox")
                };
                cropItem.Click += (s, e) => ApplySectionBoxForSelectedIssue(_lastSectionBoxRadiusMeters, _lastSectionBoxFitElements);
                _actionOverflowMenu.Items.Add(cropItem);

                var offItem = new ToolStripMenuItem(Loc.Get("Revit.SectionBoxOff"))
                {
                    ToolTipText = Loc.Get("Tip.Revit.SectionBoxDrop")
                };
                offItem.Click += (s, e) => ClearActiveSectionBox();
                _actionOverflowMenu.Items.Add(offItem);

                _actionOverflowMenu.Items.Add(new ToolStripSeparator());
            }

            var showPublishButton = _publishDraftButton != null && SelectedIssue != null && !SelectedIssue.IsPublished;
            var candidateList = new List<Button>(9);
            if (showPublishButton)
            {
                candidateList.Add(_publishDraftButton);
            }
            if (_editIssueButton != null)
            {
                candidateList.Add(_editIssueButton);
            }
            candidateList.Add(_selectElementsButton);
            candidateList.Add(_capture3dButton);
            candidateList.Add(_photosButton);
            candidateList.Add(_attachmentsButton);
            candidateList.Add(_copyIdsButton);
            candidateList.Add(_historyButton);
            if (_deleteIssueButton != null)
            {
                candidateList.Add(_deleteIssueButton);
            }

            foreach (var btn in candidateList)
            {
                if (btn == null || btn.Visible)
                {
                    continue;
                }

                var captured = btn;
                var item = new ToolStripMenuItem(btn.Text)
                {
                    Enabled = btn.Enabled,
                    ForeColor = ReferenceEquals(btn, _deleteIssueButton)
                        ? (btn.Enabled ? UiTheme.Danger : SystemColors.GrayText)
                        : _actionOverflowMenu.ForeColor,
                    ToolTipText = _toolTip?.GetToolTip(btn) ?? string.Empty
                };
                item.Click += (s, e) => captured.PerformClick();
                _actionOverflowMenu.Items.Add(item);
            }

            if (_actionOverflowMenu.Items.Count > 0)
            {
                _actionOverflowMenu.Show(_actionMoreButton, new Point(0, _actionMoreButton.Height + 2));
            }
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            InvokeIfRequired(ApplyLocalizedTexts);
        }

        private void InvokeIfRequired(Action action)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (IsHandleCreated)
            {
                if (InvokeRequired)
                {
                    BeginInvoke(action);
                }
                else
                {
                    action();
                }
            }
            else if (_uiSyncContext != null)
            {
                _uiSyncContext.Post(_ =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        action();
                    }
                }, null);
            }
        }

        private static void ApplyPlaceholder(TextBox textBox, string placeholder)
        {
            if (textBox == null)
            {
                return;
            }

            if (textBox.IsHandleCreated)
            {
                SendMessage(textBox.Handle, EM_SETCUEBANNER, IntPtr.Zero, placeholder ?? string.Empty);
            }
            else
            {
                EventHandler onCreated = null;
                onCreated = (s, e) =>
                {
                    textBox.HandleCreated -= onCreated;
                    if (!textBox.IsDisposed)
                    {
                        SendMessage(textBox.Handle, EM_SETCUEBANNER, IntPtr.Zero, placeholder ?? string.Empty);
                    }
                };
                textBox.HandleCreated += onCreated;
            }
        }

        private void OpenDesktopSignInDialog()
        {
            using (var dlg = new DesktopSignInForm("Revit"))
            {
                dlg.ShowDialog(ResolveDialogOwner());
                if (dlg.SessionChangedByDialog)
                {
                    UpdateAccountBadge();
                    SetInteractiveEnabled(_database != null);
                    UpdateQuickPillCounts();
                    RenderSelectedIssueDetails();
                    ArrangeHeaderBadges();
                }
            }
        }

        private void OnDesktopAuthSessionChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnDesktopAuthSessionChanged(sender, e))); } catch { }
                return;
            }

            UpdateAccountBadge();
            SetInteractiveEnabled(_database != null);
            UpdateQuickPillCounts();
            RenderSelectedIssueDetails();
            ArrangeHeaderBadges();
        }

        private void UpdateDocNameTooltip()
        {
            if (_toolTip == null || _docNameLabel == null || _docNameLabel.IsDisposed || IsDisposed || Disposing)
            {
                return;
            }

            var docText = string.IsNullOrWhiteSpace(_docNameLabel.Text) ? "—" : _docNameLabel.Text;
            _toolTip.SetToolTip(_docNameLabel, Loc.Format("Tip.Revit.DocName", docText));
        }

        private void UpdateAccountBadge()
        {
            if (_accountButton == null || _accountButton.IsDisposed)
            {
                return;
            }

            if (DesktopAuthService.TryGetActiveSession(out var session))
            {
                var labelSource = !string.IsNullOrWhiteSpace(session.DisplayName)
                    ? session.DisplayName.Trim()
                    : (session.Email ?? string.Empty).Split('@')[0];
                if (labelSource.Length > 14)
                {
                    labelSource = labelSource.Substring(0, 13) + "…";
                }

                var initials = DockHeaderLayoutMath.ExtractCompactInitials(session.DisplayName, session.Email);
                var prefix = session.EffectiveIsSuperAdmin ? "★ " : "● ";
                _accountFullText = prefix + labelSource;
                _accountCompactText = prefix + initials;
                _accountButton.Text = _accountFullText;

                if (session.EffectiveIsSuperAdmin)
                {
                    _accountButton.BackColor = UiTheme.GoldSoft;
                    _accountButton.ForeColor = UiTheme.Gold;
                    _accountButton.FlatAppearance.BorderColor = UiTheme.Gold;
                }
                else
                {
                    _accountButton.BackColor = UiTheme.BrandSoft;
                    _accountButton.ForeColor = UiTheme.BrandDark;
                    _accountButton.FlatAppearance.BorderColor = UiTheme.Brand;
                }
            }
            else
            {
                _accountFullText = Loc.Get("Auth.HeaderSignInPill");
                _accountCompactText = _accountFullText;
                _accountButton.Text = _accountFullText;
                _accountButton.BackColor = UiTheme.Surface;
                _accountButton.ForeColor = UiTheme.BrandDark;
                _accountButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            }

            ArrangeHeaderBadges();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { DesktopAuthService.SessionChanged -= OnDesktopAuthSessionChanged; } catch { }
                Loc.LanguageChanged -= OnLanguageChanged;
                _sectionBoxMenu?.Dispose();
                _sectionBoxMenu = null;
                _cardContextMenu?.Dispose();
                _cardContextMenu = null;
                _toolbarOverflowMenu?.Dispose();
                _newIssueMenu?.Dispose();
                _newIssueMenu = null;
                _quickOverflowMenu?.Dispose();
                _actionOverflowMenu?.Dispose();
                _statusChangeMenu?.Dispose();
                _activityPopoverHost?.Dispose();
                _activityPopoverHost = null;
                _replyMentionHelper?.Dispose();
                _replyMentionHelper = null;
                _toastClearTimer?.Stop();
                _toastClearTimer?.Dispose();
                _toastClearTimer = null;
                DetachCurrentDatabase();
                _searchDebounceTimer.Dispose();
                _toolTip?.Dispose();
                _toolTip = null;
            }

            base.Dispose(disposing);
        }
    }
}
