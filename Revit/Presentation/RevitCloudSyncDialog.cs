using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    internal sealed class RevitCloudSyncDialog : Form
    {
        private readonly IssueDatabase _database;
        private readonly IssueSyncService _syncService;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly CloudSyncCoordinator _activeCloudCoordinator;
        private readonly CoordinateSystemMode _hostCoordinateMode;
        private readonly ToolTip _toolTip = new ToolTip();

        private readonly CloudProjectPickerControl _picker;
        private readonly PillLabel _boundBadge;
        private readonly Label _statusLabel;
        private readonly CloudQuarantineNotice _quarantineNotice;
        private bool _retryingQuarantine;
        private bool _isSyncBusy;
        private bool _closeAfterCancel;
        private CancellationTokenSource _activeOperationCts;
        private readonly Button _connectButton;
        private readonly Button _syncNowButton;
        private readonly Button _disconnectButton;
        private readonly Button _closeButton;

        private bool IsOperationBusy => _isSyncBusy || _retryingQuarantine;

        public bool CloudConfigChanged { get; private set; }

        /// <summary>R4: the OneDrive Channel binding was switched to Manual during this dialog.</summary>
        public bool ChannelConfigChanged { get; private set; }
        public bool DatabaseModified { get; private set; }

        public RevitCloudSyncDialog(
            IssueDatabase database,
            IssueSyncService syncService,
            string modelKey,
            string modelDisplayName,
            CloudSyncCoordinator activeCloudCoordinator = null,
            CoordinateSystemMode? hostCoordinateMode = null)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _activeCloudCoordinator = activeCloudCoordinator;
            _hostCoordinateMode = hostCoordinateMode ?? CoordinateSystemMode.Shared;

            Text = Loc.Get("Revit.CloudSyncDialogTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            MinimumSize = new Size(580, 520);
            ClientSize = new Size(640, 620);
            Icon = UiTheme.GetAppIcon();
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 1. Hero Header
            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 10)
            };
            headerPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, headerPanel.ClientSize);

            var headerGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = UiTheme.Surface
            };
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var headerTextStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.Surface
            };
            var headingLabel = new Label
            {
                Text = Loc.Get("Revit.CloudSyncDialogHeading"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 3),
                UseMnemonic = false
            };
            var subLabel = new Label
            {
                Text = Loc.Get("Revit.CloudSyncDialogSub"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                MaximumSize = new Size(460, 0),
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            headerTextStack.Controls.Add(headingLabel, 0, 0);
            headerTextStack.Controls.Add(subLabel, 0, 1);

            _boundBadge = new PillLabel
            {
                Margin = new Padding(8, 2, 0, 0)
            };

            headerGrid.Controls.Add(headerTextStack, 0, 0);
            headerGrid.Controls.Add(_boundBadge, 1, 0);
            headerPanel.Controls.Add(headerGrid);

            // 2. Scrollable Body with CloudProjectPickerControl
            var existing = GetCurrentCloudBinding();
            _picker = new CloudProjectPickerControl("Revit", existing, hostCoordinateMode)
            {
                Dock = DockStyle.Top
            };
            _picker.SelectionStateChanged += (s, e) => UpdateFooterButtons();

            var bodyScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 8)
            };
            bodyScroll.Controls.Add(_picker);

            // 3. Status Strip
            var statusPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(16, 8, 16, 8)
            };
            statusPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line, 1f))
                {
                    e.Graphics.DrawLine(pen, 0, 0, statusPanel.Width, 0);
                }
            };
            _statusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(590, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.BrandDark,
                UseMnemonic = false
            };
            statusPanel.Controls.Add(_statusLabel);

            // 4. Footer Bar
            var footerBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(16, 8, 16, 8)
            };
            footerBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line, 1f))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footerBar.Width, 0);
                }
            };

            var leftActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.SurfaceAlt,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _disconnectButton = new Button
            {
                Text = Loc.Get("CloudSync.DisconnectButton"),
                AutoSize = true,
                Height = 30,
                Margin = new Padding(0, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StyleDangerButton(_disconnectButton);
            _disconnectButton.Click += DisconnectButton_Click;

            _syncNowButton = new Button
            {
                Text = Loc.Get("CloudSync.SyncNowButton"),
                AutoSize = true,
                Height = 30,
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_syncNowButton);
            _syncNowButton.Click += SyncNowButton_Click;

            leftActions.Controls.Add(_disconnectButton);
            leftActions.Controls.Add(_syncNowButton);

            var rightActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.SurfaceAlt,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                AutoSize = true,
                Height = 30,
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_closeButton);
            _closeButton.Click += CloseButton_Click;

            _connectButton = new Button
            {
                Text = Loc.Get("CloudPicker.ConnectAndSyncButton"),
                AutoSize = true,
                Height = 30,
                Margin = new Padding(0, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_connectButton);
            _connectButton.Click += ConnectButton_Click;

            rightActions.Controls.Add(_closeButton);
            rightActions.Controls.Add(_connectButton);

            footerBar.Controls.Add(rightActions);
            footerBar.Controls.Add(leftActions);

            root.Controls.Add(headerPanel, 0, 0);
            root.Controls.Add(bodyScroll, 0, 1);
            root.Controls.Add(statusPanel, 0, 2);
            _quarantineNotice = new CloudQuarantineNotice(_toolTip);
            _quarantineNotice.RetryRequested += RetryQuarantine_Click;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(_quarantineNotice, 0, 3);
            root.Controls.Add(footerBar, 0, 4);
            if (_activeCloudCoordinator != null)
            {
                _activeCloudCoordinator.StatusChanged += OnCloudQuarantineStatusChanged;
                Disposed += (s, e) => _activeCloudCoordinator.StatusChanged -= OnCloudQuarantineStatusChanged;
            }

            Controls.Add(root);
            AcceptButton = _connectButton;
            CancelButton = _closeButton;

            ApplyToolTips();
            RefreshCloudState();
            FormClosing += RevitCloudSyncDialog_FormClosing;
            Shown += (s, e) => _picker.LoadCatalogAsync();
        }

        private void ApplyToolTips()
        {
            _picker.ApplyToolTips(_toolTip);
            _toolTip.SetToolTip(_connectButton, Loc.Get("Tip.CloudSync.Connect"));
            _toolTip.SetToolTip(_syncNowButton, Loc.Get("Tip.CloudSync.SyncNow"));
            _toolTip.SetToolTip(_disconnectButton, Loc.Get("Tip.CloudSync.Disconnect"));
        }

        private CloudSyncBinding GetCurrentCloudBinding()
        {
            return Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
        }

        private void UpdateFooterButtons()
        {
            var binding = GetCurrentCloudBinding();
            var hasBinding = binding != null && binding.IsConfigured;

            _picker.Enabled = !IsOperationBusy;
            _connectButton.Text = _isSyncBusy
                ? Loc.Get("CloudSync.SyncingButton")
                : Loc.Get("CloudPicker.ConnectAndSyncButton");
            _connectButton.Enabled = !_database.IsReadOnly && !IsOperationBusy && _picker.CanConnect;
            _syncNowButton.Visible = hasBinding;
            _syncNowButton.Enabled = hasBinding && !_database.IsReadOnly && !IsOperationBusy;
            _disconnectButton.Visible = hasBinding;
            _disconnectButton.Enabled = hasBinding && !IsOperationBusy;
            if (!_isSyncBusy)
            {
                _closeButton.Enabled = true;
            }
        }

        private void SetSyncBusy(bool busy, string statusText = null)
        {
            _isSyncBusy = busy;
            UseWaitCursor = busy;
            UpdateFooterButtons();
            if (busy)
            {
                _closeButton.Enabled = true;
                if (!string.IsNullOrWhiteSpace(statusText))
                {
                    _statusLabel.ForeColor = UiTheme.BrandDark;
                    _statusLabel.Text = statusText;
                }
            }
        }

        private void RequestCancelActiveSync(bool closeWhenDone)
        {
            if (!_isSyncBusy)
            {
                return;
            }

            if (closeWhenDone)
            {
                _closeAfterCancel = true;
            }

            _closeButton.Enabled = false;
            _statusLabel.ForeColor = UiTheme.BrandDark;
            _statusLabel.Text = Loc.Get("CloudSync.CancellingStatus");
            try
            {
                _activeOperationCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void CloseButton_Click(object sender, EventArgs e)
        {
            if (_isSyncBusy)
            {
                RequestCancelActiveSync(closeWhenDone: false);
                return;
            }

            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void RevitCloudSyncDialog_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_isSyncBusy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                RequestCancelActiveSync(closeWhenDone: true);
            }
        }

        private void RefreshCloudState()
        {
            var binding = GetCurrentCloudBinding();
            var hasBinding = binding != null && binding.IsConfigured;

            UpdateFooterButtons();
            _quarantineNotice.UpdateNotice(hasBinding ? WithCloudCoordinator(binding, coordinator => coordinator.CurrentSnapshot) : null,
                !_database.IsReadOnly && !IsOperationBusy);

            if (hasBinding)
            {
                _boundBadge.SetPill(
                    Loc.Format("CloudPicker.StatusBoundTag", binding.ShortTargetTag),
                    UiTheme.Success,
                    UiTheme.SuccessSoft);

                var line = Loc.Format(
                    "CloudSync.ConnectedInfo",
                    binding.DisplayTargetLabel,
                    binding.ApiBaseUrl,
                    binding.AutoSyncEnabled ? Loc.Get("Channel.AutoOn") : Loc.Get("Channel.AutoOff"));
                if (binding.IsReadOnlyPullOnly)
                {
                    line += " · Viewer (Pull-Only)";
                }

                var snap = _activeCloudCoordinator?.CurrentSnapshot;
                if (snap != null)
                {
                    if (!string.IsNullOrWhiteSpace(snap.LastError))
                    {
                        line += Environment.NewLine + snap.LastError;
                    }
                    else if (snap.LastSyncedAtUtc.HasValue)
                    {
                        line += Environment.NewLine + Loc.Format("Channel.StatusSynced", Loc.FormatLocalDateTime(snap.LastSyncedAtUtc.Value));
                    }
                }

                _statusLabel.ForeColor = UiTheme.BrandDark;
                _statusLabel.Text = line;
            }
            else
            {
                _boundBadge.SetPill(
                    Loc.Get("CloudPicker.StatusUnboundTag"),
                    UiTheme.Ink2,
                    UiTheme.NeutralSoft);
                _statusLabel.ForeColor = UiTheme.Ink2;
                _statusLabel.Text = Loc.Get("CloudSync.NotConnected");
            }
        }

        private bool EnsureSignedInForCloudSync(string candidatePortalUrl)
        {
            if (DesktopAuthService.TryGetActiveSessionForPortal(candidatePortalUrl, out _))
            {
                return true;
            }

            if (DesktopAuthService.TryGetActiveSession(out var currentSession))
            {
                var switchAnswer = MessageBox.Show(
                    this,
                    Loc.Format("Auth.CloudPortalMismatch", currentSession.PortalBaseUrl, candidatePortalUrl),
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (switchAnswer != DialogResult.Yes)
                {
                    return false;
                }

                DesktopAuthService.SignOut();
                using (var dlg = new DesktopSignInForm("Revit", candidatePortalUrl))
                {
                    dlg.ShowDialog(this);
                }

                return DesktopAuthService.TryGetActiveSessionForPortal(candidatePortalUrl, out _);
            }

            var answer = MessageBox.Show(
                this,
                Loc.Get("Auth.CloudSignInRequired"),
                Text,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (answer != DialogResult.Yes)
            {
                return false;
            }

            using (var dlg = new DesktopSignInForm("Revit", candidatePortalUrl))
            {
                dlg.ShowDialog(this);
            }

            return DesktopAuthService.TryGetActiveSessionForPortal(candidatePortalUrl, out _);
        }

        private async void ConnectButton_Click(object sender, EventArgs e)
        {
            if (IsOperationBusy)
            {
                return;
            }

            if (!_picker.TryBuildSelectedTarget(out var target, out var err))
            {
                MessageBox.Show(this, string.IsNullOrWhiteSpace(err) ? Loc.Get("CloudSync.CodeInvalid") : err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!EnsureSignedInForCloudSync(target.ApiBaseUrl))
            {
                return;
            }

            var existing = GetCurrentCloudBinding();
            var sameTarget = existing != null
                && string.Equals(existing.ApiBaseUrl, target.ApiBaseUrl, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.ProjectId, target.ProjectId, StringComparison.Ordinal)
                && string.Equals(existing.BuildingId, target.BuildingId, StringComparison.Ordinal);

            if (existing != null && existing.IsConfigured && !sameTarget)
            {
                var toLabel = !string.IsNullOrWhiteSpace(target.ProjectCode) && !string.IsNullOrWhiteSpace(target.BuildingCode)
                    ? target.ProjectCode + "/" + target.BuildingCode
                    : target.BuildingId;
                var pendingOldCount = _database.GetPendingCloudMutationCount(existing.ProjectId, existing.BuildingId);
                var switchMsg = pendingOldCount > 0
                    ? Loc.Format("CloudPicker.SwitchConfirmWithPendingMessage", existing.ShortTargetTag, toLabel, pendingOldCount)
                    : Loc.Format("CloudPicker.SwitchConfirmCleanMessage", existing.ShortTargetTag, toLabel);
                var confirmSwitch = MessageBox.Show(
                    this,
                    switchMsg,
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirmSwitch != DialogResult.Yes)
                {
                    return;
                }
            }

            var cancelled = false;
            var succeeded = false;
            _activeOperationCts = new CancellationTokenSource();
            var ct = _activeOperationCts.Token;
            SetSyncBusy(true, Loc.Get("CloudSync.ConnectingStatus"));

            try
            {
                var ping = await Task.Run(
                    () => CloudSyncClient.Ping(target.ApiBaseUrl, target.ProjectId, target.BuildingId, target.Token, ct),
                    ct);
                if (IsDisposed || Disposing)
                {
                    return;
                }

                _picker.ApplyClientHandshake(ping);
                if (!ping.Ok)
                {
                    UseWaitCursor = false;
                    MessageBox.Show(
                        this,
                        string.IsNullOrWhiteSpace(ping.Error) ? Loc.Get("CloudSync.CodeInvalid") : ping.Error,
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                var targetCoordinateMode = !string.IsNullOrWhiteSpace(ping.CoordinateMode) ? ping.CoordinateMode : target.CoordinateMode;
                UseWaitCursor = false;
                if (!_picker.ConfirmCoordinateMode(this, Text, targetCoordinateMode))
                {
                    return;
                }

                // R4: only one auto-sync transport per model; OneDrive must switch to Manual first.
                if (!SyncTransportPrompt.ConfirmSingleAutoSyncTransport(this, Text, _database, SyncTransportKind.Cloud, target.AutoSyncEnabled, out var switchedOneDrive))
                {
                    return;
                }

                if (switchedOneDrive)
                {
                    ChannelConfigChanged = true;
                }

                UseWaitCursor = true;
                _statusLabel.ForeColor = UiTheme.BrandDark;
                _statusLabel.Text = Loc.Get("CloudSync.SyncingStatus");

                var effectiveRole = !string.IsNullOrWhiteSpace(ping.EffectiveRole)
                    ? ping.EffectiveRole
                    : target.EffectiveRole;
                if (ping.CanWrite.HasValue && !ping.CanWrite.Value && string.IsNullOrWhiteSpace(effectiveRole))
                {
                    effectiveRole = "Watcher";
                }

                var binding = new CloudSyncBinding
                {
                    DatabaseId = _database.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = _database.ModelKeyHash,
                    ApiBaseUrl = target.ApiBaseUrl,
                    ProjectId = target.ProjectId,
                    BuildingId = target.BuildingId,
                    ProjectCode = !string.IsNullOrWhiteSpace(ping.ProjectCode) ? ping.ProjectCode : target.ProjectCode,
                    ProjectName = !string.IsNullOrWhiteSpace(ping.ProjectName) ? ping.ProjectName : target.ProjectName,
                    BuildingCode = !string.IsNullOrWhiteSpace(ping.BuildingCode) ? ping.BuildingCode : target.BuildingCode,
                    BuildingName = !string.IsNullOrWhiteSpace(ping.BuildingName) ? ping.BuildingName : target.BuildingName,
                    CoordinateMode = targetCoordinateMode,
                    EffectiveRole = effectiveRole ?? string.Empty,
                    Token = target.Token ?? string.Empty,
                    Label = !string.IsNullOrWhiteSpace(ping.Label) ? ping.Label : target.Label,
                    AutoSyncEnabled = target.AutoSyncEnabled,
                    LastPushWatermarkUtc = sameTarget ? existing.LastPushWatermarkUtc : null,
                    LastPullWatermarkUtc = sameTarget ? existing.LastPullWatermarkUtc : null
                };

                var runResult = await Task.Run(() =>
                {
                    using (var coordinator = new CloudSyncCoordinator(
                        _database,
                        _syncService,
                        binding,
                        _modelKey,
                        _modelDisplayName,
                        updated =>
                        {
                            binding.LastPushWatermarkUtc = updated.LastPushWatermarkUtc;
                            binding.LastPullWatermarkUtc = updated.LastPullWatermarkUtc;
                        },
                        enableBackgroundTimers: false,
                        sourceHostLabel: "Revit",
                        coordinateMode: _hostCoordinateMode))
                    {
                        var res = coordinator.SyncNow(forceFullPush: false, allowLocalUploadOnBindingSwitch: false, cancellationToken: ct);
                        binding.LastPushWatermarkUtc = coordinator.Binding.LastPushWatermarkUtc;
                        binding.LastPullWatermarkUtc = coordinator.Binding.LastPullWatermarkUtc;
                        return res;
                    }
                }, ct);

                if (IsDisposed || Disposing)
                {
                    return;
                }

                var settings = Loc.GetCurrentSettings();
                settings.UpsertCloudSyncBinding(binding);
                Loc.ApplySettings(settings, true);

                CloudConfigChanged = true;
                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                    + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0
                    || runResult.PushedDelta)
                {
                    DatabaseModified = true;
                }

                _picker.SyncFromBinding(binding);
                SetSyncBusy(false);
                RefreshCloudState();

                if (!string.IsNullOrWhiteSpace(runResult.ErrorMessage))
                {
                    MessageBox.Show(this, runResult.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var noticeKey = binding.IsReadOnlyPullOnly
                    ? "CloudPicker.ConnectedPullOnlyNotice"
                    : "CloudSync.ConnectedNotice";
                succeeded = true;
                MessageBox.Show(
                    this,
                    Loc.Format(
                        noticeKey,
                        binding.ShortTargetTag,
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    UseWaitCursor = false;
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _activeOperationCts?.Dispose();
                _activeOperationCts = null;
                if (!IsDisposed && !Disposing)
                {
                    SetSyncBusy(false);
                    if (_closeAfterCancel)
                    {
                        _closeAfterCancel = false;
                        DialogResult = DialogResult.Cancel;
                        Close();
                    }
                    else if (cancelled)
                    {
                        _statusLabel.ForeColor = UiTheme.Ink2;
                        _statusLabel.Text = Loc.Get("CloudSync.CancelledStatus");
                    }
                    else if (!succeeded)
                    {
                        RefreshCloudState();
                    }
                }
                else
                {
                    _closeAfterCancel = false;
                }
            }
        }

        private async void SyncNowButton_Click(object sender, EventArgs e)
        {
            if (IsOperationBusy)
            {
                return;
            }

            var binding = GetCurrentCloudBinding();
            if (binding == null || !binding.IsConfigured)
            {
                return;
            }

            if (!EnsureSignedInForCloudSync(binding.ApiBaseUrl))
            {
                return;
            }

            var cancelled = false;
            _activeOperationCts = new CancellationTokenSource();
            var ct = _activeOperationCts.Token;
            SetSyncBusy(true, Loc.Get("CloudSync.SyncingStatus"));

            try
            {
                var runResult = await Task.Run(
                    () => WithCloudCoordinator(binding, coordinator => coordinator.SyncNow(false, ct)),
                    ct);
                if (IsDisposed || Disposing)
                {
                    return;
                }

                if (!string.IsNullOrWhiteSpace(runResult.ErrorMessage))
                {
                    UseWaitCursor = false;
                    MessageBox.Show(this, runResult.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                    + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0)
                {
                    DatabaseModified = true;
                }

                SetSyncBusy(false);
                RefreshCloudState();

                var conflictSuffix = runResult.ConflictsDeferred > 0
                    ? " · " + Loc.Format("Channel.StatusConflicts", runResult.ConflictsDeferred)
                    : string.Empty;
                var syncNoticeKey = binding.IsReadOnlyPullOnly
                    ? "CloudPicker.SyncedPullOnlyNotice"
                    : "CloudSync.SyncedNotice";
                MessageBox.Show(
                    this,
                    Loc.Format(
                        syncNoticeKey,
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    UseWaitCursor = false;
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _activeOperationCts?.Dispose();
                _activeOperationCts = null;
                if (!IsDisposed && !Disposing)
                {
                    SetSyncBusy(false);
                    if (_closeAfterCancel)
                    {
                        _closeAfterCancel = false;
                        DialogResult = DialogResult.Cancel;
                        Close();
                    }
                    else if (cancelled)
                    {
                        _statusLabel.ForeColor = UiTheme.Ink2;
                        _statusLabel.Text = Loc.Get("CloudSync.CancelledStatus");
                    }
                    else
                    {
                        RefreshCloudState();
                    }
                }
                else
                {
                    _closeAfterCancel = false;
                }
            }
        }

        private T WithCloudCoordinator<T>(CloudSyncBinding binding, Func<CloudSyncCoordinator, T> action)
        {
            if (_activeCloudCoordinator != null
                && string.Equals(_activeCloudCoordinator.Binding.ProjectId, binding.ProjectId, StringComparison.Ordinal)
                && string.Equals(_activeCloudCoordinator.Binding.BuildingId, binding.BuildingId, StringComparison.Ordinal))
                return action(_activeCloudCoordinator);

            using var coordinator = new CloudSyncCoordinator(_database, _syncService, binding, _modelKey, _modelDisplayName,
                updated =>
                {
                    var settings = Loc.GetCurrentSettings();
                    SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                    settings.UpsertCloudSyncBinding(updated);
                    Loc.ApplySettings(settings, throwOnSaveFailure: true);
                },
                enableBackgroundTimers: false,
                sourceHostLabel: "Revit",
                coordinateMode: _hostCoordinateMode);
            return action(coordinator);
        }

        private void OnCloudQuarantineStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((Action)RefreshCloudState); }
            catch (InvalidOperationException) { }
        }

        private async void RetryQuarantine_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentCloudBinding();
            if (_retryingQuarantine || _database.IsReadOnly || binding?.IsConfigured != true ||
                !EnsureSignedInForCloudSync(binding.ApiBaseUrl)) return;
            _retryingQuarantine = true;
            RefreshCloudState();
            try
            {
                var result = await System.Threading.Tasks.Task.Run(() => WithCloudCoordinator(binding, c => c.RetryQuarantinedPackages()));
                DatabaseModified |= result.AddedCount + result.UpdatedCount + result.DeletedCount +
                    result.CommentsAppended + result.ImagesAdded + result.AttachmentsAdded > 0;
                if (!IsDisposed && !string.IsNullOrWhiteSpace(result.ErrorMessage))
                    MessageBox.Show(this, result.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                if (!IsDisposed) MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _retryingQuarantine = false;
                if (!IsDisposed) RefreshCloudState();
            }
        }

        private void DisconnectButton_Click(object sender, EventArgs e)
        {
            var settings = Loc.GetCurrentSettings();
            if (settings.RemoveCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash))
            {
                Loc.ApplySettings(settings, true);
                CloudConfigChanged = true;
            }

            _picker.SyncFromBinding(null);
            RefreshCloudState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    _activeOperationCts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                _activeOperationCts?.Dispose();
                _activeOperationCts = null;
                _toolTip?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
