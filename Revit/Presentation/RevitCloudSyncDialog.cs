using System;
using System.Drawing;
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
        private readonly ToolTip _toolTip = new ToolTip();

        private readonly TextBox _codeTextBox;
        private readonly CheckBox _autoSyncCheck;
        private readonly Label _statusLabel;
        private readonly Button _connectButton;
        private readonly Button _syncNowButton;
        private readonly Button _disconnectButton;
        private readonly Button _closeButton;

        public bool CloudConfigChanged { get; private set; }
        public bool DatabaseModified { get; private set; }

        public RevitCloudSyncDialog(
            IssueDatabase database,
            IssueSyncService syncService,
            string modelKey,
            string modelDisplayName,
            CloudSyncCoordinator activeCloudCoordinator = null)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _activeCloudCoordinator = activeCloudCoordinator;

            Text = Loc.Get("Revit.CloudSyncDialogTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(600, 325);
            Icon = UiTheme.GetAppIcon();
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(16, 14, 16, 14),
                BackColor = UiTheme.Surface
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var headingLabel = new Label
            {
                Text = Loc.Get("Revit.CloudSyncDialogHeading"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 4),
                UseMnemonic = false
            };

            var subLabel = new Label
            {
                Text = Loc.Get("Revit.CloudSyncDialogSub"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                Margin = new Padding(0, 0, 0, 10),
                UseMnemonic = false
            };

            var existing = GetCurrentCloudBinding();

            var codePanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };

            var codeCaption = UiTheme.CreateFieldCaption(Loc.Get("CloudSync.CodeLabel"));
            codeCaption.Height = 16;
            codePanel.Controls.Add(codeCaption, 0, 0);

            _codeTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                Font = UiTheme.BodyFont,
                Text = existing?.BuildConnectionCode() ?? string.Empty,
                Margin = new Padding(0, 4, 0, 8)
            };
            UiTheme.StyleInput(_codeTextBox);
            codePanel.Controls.Add(_codeTextBox, 0, 1);

            _autoSyncCheck = new CheckBox
            {
                Text = Loc.Get("Revit.CloudAutoSyncCheck"),
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Checked = existing?.AutoSyncEnabled ?? true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, 4)
            };
            codePanel.Controls.Add(_autoSyncCheck, 0, 2);

            _statusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.BrandDark,
                Margin = new Padding(0, 4, 0, 8),
                UseMnemonic = false
            };

            var footerPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 8, 0, 0)
            };

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Padding = new Padding(12, 4, 12, 4),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_closeButton);

            _connectButton = new Button
            {
                Text = Loc.Get("CloudSync.ConnectButton"),
                AutoSize = true,
                Padding = new Padding(14, 4, 14, 4),
                Margin = new Padding(0, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_connectButton);
            _connectButton.Click += ConnectButton_Click;

            _syncNowButton = new Button
            {
                Text = Loc.Get("CloudSync.SyncNowButton"),
                AutoSize = true,
                Padding = new Padding(12, 4, 12, 4),
                Margin = new Padding(0, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_syncNowButton);
            _syncNowButton.Click += SyncNowButton_Click;

            _disconnectButton = new Button
            {
                Text = Loc.Get("CloudSync.DisconnectButton"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StyleDangerButton(_disconnectButton);
            _disconnectButton.Click += DisconnectButton_Click;

            footerPanel.Controls.Add(_closeButton);
            footerPanel.Controls.Add(_connectButton);
            footerPanel.Controls.Add(_syncNowButton);
            footerPanel.Controls.Add(_disconnectButton);

            root.Controls.Add(headingLabel, 0, 0);
            root.Controls.Add(subLabel, 0, 1);
            root.Controls.Add(codePanel, 0, 2);
            root.Controls.Add(_statusLabel, 0, 3);
            root.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 4);
            root.Controls.Add(footerPanel, 0, 5);

            Controls.Add(root);
            AcceptButton = _connectButton;
            CancelButton = _closeButton;

            ApplyToolTips();
            RefreshCloudState();
        }

        private void ApplyToolTips()
        {
            _toolTip.SetToolTip(_codeTextBox, Loc.Get("Tip.CloudSync.Code"));
            _toolTip.SetToolTip(_autoSyncCheck, Loc.Get("Tip.CloudSync.AutoSync"));
            _toolTip.SetToolTip(_connectButton, Loc.Get("Tip.CloudSync.Connect"));
            _toolTip.SetToolTip(_syncNowButton, Loc.Get("Tip.CloudSync.SyncNow"));
            _toolTip.SetToolTip(_disconnectButton, Loc.Get("Tip.CloudSync.Disconnect"));
        }

        private CloudSyncBinding GetCurrentCloudBinding()
        {
            return Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
        }

        private void RefreshCloudState()
        {
            var binding = GetCurrentCloudBinding();
            var hasBinding = binding != null
                && !string.IsNullOrWhiteSpace(binding.ApiBaseUrl)
                && !string.IsNullOrWhiteSpace(binding.ProjectId)
                && !string.IsNullOrWhiteSpace(binding.BuildingId)
                && !string.IsNullOrWhiteSpace(binding.Token);

            _syncNowButton.Visible = hasBinding;
            _disconnectButton.Visible = hasBinding;

            if (hasBinding)
            {
                var line = Loc.Format(
                    "CloudSync.ConnectedInfo",
                    string.IsNullOrWhiteSpace(binding.Label) ? binding.BuildingId : binding.Label,
                    binding.ApiBaseUrl,
                    binding.AutoSyncEnabled ? Loc.Get("Channel.AutoOn") : Loc.Get("Channel.AutoOff"));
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

        private void ConnectButton_Click(object sender, EventArgs e)
        {
            if (!CloudSyncBinding.TryParseConnectionCode(
                _codeTextBox.Text,
                out var apiBaseUrl,
                out var projectId,
                out var buildingId,
                out var token))
            {
                MessageBox.Show(this, Loc.Get("CloudSync.CodeInvalid"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!EnsureSignedInForCloudSync(apiBaseUrl))
            {
                return;
            }

            try
            {
                var ping = CloudSyncClient.Ping(apiBaseUrl, projectId, buildingId, token);
                if (!ping.Ok)
                {
                    MessageBox.Show(
                        this,
                        string.IsNullOrWhiteSpace(ping.Error) ? Loc.Get("CloudSync.CodeInvalid") : ping.Error,
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                var existing = GetCurrentCloudBinding();
                var sameTarget = existing != null
                    && string.Equals(existing.ApiBaseUrl, apiBaseUrl, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.ProjectId, projectId, StringComparison.Ordinal)
                    && string.Equals(existing.BuildingId, buildingId, StringComparison.Ordinal);

                var binding = new CloudSyncBinding
                {
                    DatabaseId = _database.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = _database.ModelKeyHash,
                    ApiBaseUrl = apiBaseUrl,
                    ProjectId = projectId,
                    BuildingId = buildingId,
                    Token = token,
                    Label = ping.Label ?? string.Empty,
                    AutoSyncEnabled = _autoSyncCheck.Checked,
                    LastPushWatermarkUtc = sameTarget ? existing.LastPushWatermarkUtc : null,
                    LastPullWatermarkUtc = sameTarget ? existing.LastPullWatermarkUtc : null
                };

                ChannelSyncRunResult runResult;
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
                    enableBackgroundTimers: false))
                {
                    runResult = coordinator.SyncNow(forceFullPush: false);
                    binding.LastPushWatermarkUtc = coordinator.Binding.LastPushWatermarkUtc;
                    binding.LastPullWatermarkUtc = coordinator.Binding.LastPullWatermarkUtc;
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

                RefreshCloudState();

                if (!string.IsNullOrWhiteSpace(runResult.ErrorMessage))
                {
                    MessageBox.Show(this, runResult.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                MessageBox.Show(
                    this,
                    Loc.Format(
                        "CloudSync.ConnectedNotice",
                        string.IsNullOrWhiteSpace(ping.Label) ? buildingId : ping.Label,
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SyncNowButton_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentCloudBinding();
            if (binding == null)
            {
                return;
            }

            if (!EnsureSignedInForCloudSync(binding.ApiBaseUrl))
            {
                return;
            }

            try
            {
                ChannelSyncRunResult runResult;
                var sameActive = _activeCloudCoordinator != null
                    && string.Equals(_activeCloudCoordinator.Binding.ProjectId, binding.ProjectId, StringComparison.Ordinal)
                    && string.Equals(_activeCloudCoordinator.Binding.BuildingId, binding.BuildingId, StringComparison.Ordinal);

                if (sameActive)
                {
                    runResult = _activeCloudCoordinator.SyncNow(false);
                }
                else
                {
                    using (var coordinator = new CloudSyncCoordinator(
                        _database,
                        _syncService,
                        binding,
                        _modelKey,
                        _modelDisplayName,
                        updated =>
                        {
                            var settings = Loc.GetCurrentSettings();
                            settings.UpsertCloudSyncBinding(updated);
                            Loc.ApplySettings(settings, true);
                        },
                        enableBackgroundTimers: false))
                    {
                        runResult = coordinator.SyncNow(false);
                    }
                }

                if (!string.IsNullOrWhiteSpace(runResult.ErrorMessage))
                {
                    MessageBox.Show(this, runResult.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount
                    + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0)
                {
                    DatabaseModified = true;
                }

                RefreshCloudState();

                var conflictSuffix = runResult.ConflictsDeferred > 0
                    ? " · " + Loc.Format("Channel.StatusConflicts", runResult.ConflictsDeferred)
                    : string.Empty;
                MessageBox.Show(
                    this,
                    Loc.Format(
                        "CloudSync.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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

            _codeTextBox.Text = string.Empty;
            RefreshCloudState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
