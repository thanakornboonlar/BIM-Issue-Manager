using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SyncHubForm : Form
    {
        private readonly IssueDatabase _database;
        private readonly IssueSyncService _syncService;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly IList<Issue> _filteredIssues;

        private readonly RadioButton _deltaRadio;
        private readonly RadioButton _filteredRadio;
        private readonly RadioButton _allRadio;
        private readonly CheckBox _includeImagesCheck;
        private readonly CheckBox _includeAttachmentsCheck;
        private readonly CheckBox _includeTombstonesCheck;
        private readonly TextBox _manifestSummaryBox;
        private readonly ListView _historyListView;
        private readonly RadioButton _localModeRadio;
        private readonly RadioButton _siblingModeRadio;
        private readonly RadioButton _customModeRadio;
        private readonly TextBox _customRootTextBox;
        private readonly Button _browseRootButton;
        private readonly Label _storagePreviewLabel;
        private readonly Panel _storageAlertPanel;
        private readonly Label _storageAlertLabel;
        private readonly Button _tryUnlockButton;
        private readonly Button _forceUnlockButton;
        private readonly OneDriveAutoSyncCoordinator _activeCoordinator;
        private readonly CloudSyncCoordinator _activeCloudCoordinator;
        private readonly Button _applyStorageButton;
        private readonly Button _exportButton;
        private readonly Button _importButton;
        private readonly Button _closeButton;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Font _manifestFont = new Font("Consolas", 9F);
        private CloudProjectPickerControl _cloudPicker;
        private TabControl _syncSourceTabs;
        private TabPage _legacyChannelTab;
        private Label _cloudStatusLabel;
        private CloudQuarantineNotice _cloudQuarantineNotice;
        private bool _retryingCloudQuarantine;
        private bool _cloudSyncBusy;
        private bool _closeAfterCloudCancel;
        private CancellationTokenSource _cloudSyncCts;
        private Button _cloudConnectButton;
        private Button _cloudSyncNowButton;
        private Button _cloudReviewConflictsButton;
        private Button _cloudDisconnectButton;

        private bool IsCloudOperationBusy => _cloudSyncBusy || _retryingCloudQuarantine;
        private TextBox _channelFolderTextBox;
        private Button _channelBrowseButton;
        private CheckBox _channelAutoSyncCheck;
        private Label _channelStatusLabel;
        private Button _channelConnectButton;
        private Button _channelSyncNowButton;
        private Button _channelCompactButton;
        private Button _channelDisconnectButton;

        private DateTime? _lastExportUtc;

        public bool DatabaseModified { get; private set; }
        public bool StorageConfigChanged { get; private set; }
        public bool ChannelConfigChanged { get; private set; }
        public bool CloudConfigChanged { get; private set; }

        public SyncHubForm(
            IssueDatabase database,
            IssueSyncService syncService,
            string modelKey,
            string modelDisplayName,
            IList<Issue> filteredIssues,
            OneDriveAutoSyncCoordinator activeCoordinator = null,
            CloudSyncCoordinator activeCloudCoordinator = null)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _filteredIssues = filteredIssues ?? new List<Issue>();
            _activeCoordinator = activeCoordinator;
            _activeCloudCoordinator = activeCloudCoordinator;
            _lastExportUtc = _database.GetLastSyncWatermarkUtc("Export");

            Text = Loc.Get("Sync.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(940, 740);
            ClientSize = new Size(1060, 820);
            Icon = UiTheme.GetAppIcon();
            UiTheme.ConfigureRichToolTip(_toolTip);

            var publishedAll = _database.GetAll().Count(i => i.IsPublished);
            var publishedFiltered = _filteredIssues.Count(i => i != null && i.IsPublished);

            _deltaRadio = CreateRadio(Loc.Get("Sync.ScopeDelta"), true);
            _filteredRadio = CreateRadio(Loc.Format("Sync.ScopeFiltered", publishedFiltered), false);
            _allRadio = CreateRadio(Loc.Format("Sync.ScopeAll", publishedAll), false);

            _includeImagesCheck = CreateCheck(Loc.Get("Sync.IncludeImages"), true);
            _includeAttachmentsCheck = CreateCheck(Loc.Get("Sync.IncludeAttachments"), true);
            _includeTombstonesCheck = CreateCheck(Loc.Get("Sync.IncludeTombstones"), true);

            _manifestSummaryBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Height = 112,
                Dock = DockStyle.Top,
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                ForeColor = Color.FromArgb(0xE2, 0xE8, 0xF0),
                BorderStyle = BorderStyle.FixedSingle,
                Font = _manifestFont
            };

            _historyListView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.SmallFont
            };
            _historyListView.Columns.Add(Loc.Get("Sync.ColWhen"), 108);
            _historyListView.Columns.Add(Loc.Get("Sync.ColDirection"), 76);
            _historyListView.Columns.Add(Loc.Get("Sync.ColPartner"), 130);
            _historyListView.Columns.Add(Loc.Get("Sync.ColSummary"), 142);
            _historyListView.SizeChanged += (s, e) => ResizeHistoryColumns();

            var currentSettings = Loc.GetCurrentSettings();
            _localModeRadio = CreateRadio(Loc.Get("Storage.ModeLocal"), currentSettings.StorageMode == DatabaseStorageMode.LocalAppData);
            _siblingModeRadio = CreateRadio(Loc.Get("Storage.ModeSibling"), currentSettings.StorageMode == DatabaseStorageMode.SharedSiblingFolder);
            _customModeRadio = CreateRadio(Loc.Get("Storage.ModeCustom"), currentSettings.StorageMode == DatabaseStorageMode.CustomSharedFolder);
            _customRootTextBox = new TextBox
            {
                Width = 315,
                Font = UiTheme.SmallFont,
                Text = currentSettings.SharedStorageRootPath ?? string.Empty
            };
            _browseRootButton = new Button
            {
                Text = Loc.Get("Storage.Browse"),
                AutoSize = true,
                Height = 25
            };
            _browseRootButton.Click += BrowseRootButton_Click;

            _storagePreviewLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 4, 0, 4),
                UseMnemonic = false
            };

            _storageAlertPanel = new Panel
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                BackColor = UiTheme.WarnSoft,
                Padding = new Padding(10, 7, 10, 7),
                Margin = new Padding(0, 2, 0, 6),
                Visible = false
            };
            var alertStack = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false
            };
            _storageAlertLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(420, 0),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                UseMnemonic = false
            };
            _tryUnlockButton = new Button
            {
                Text = Loc.Get("Storage.TryUnlock"),
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 6, 6, 0),
                Visible = false
            };
            _tryUnlockButton.Click += (s, e) => TryAcquireLockFromUi(false);
            _forceUnlockButton = new Button
            {
                Text = Loc.Get("Storage.ForceUnlock"),
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 6, 0, 0),
                Visible = false
            };
            _forceUnlockButton.Click += (s, e) => TryAcquireLockFromUi(true);
            var alertBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0)
            };
            alertBtns.Controls.Add(_tryUnlockButton);
            alertBtns.Controls.Add(_forceUnlockButton);
            alertStack.Controls.Add(_storageAlertLabel);
            alertStack.Controls.Add(alertBtns);
            _storageAlertPanel.Controls.Add(alertStack);

            _applyStorageButton = new Button
            {
                Text = Loc.Get("Storage.ApplyMode"),
                AutoSize = true,
                Height = 30
            };
            _applyStorageButton.Click += ApplyStorageButton_Click;

            _exportButton = new Button
            {
                Text = Loc.Get("Sync.ExportButton"),
                AutoSize = true,
                MinimumSize = new Size(155, 32),
                Height = 32
            };
            _exportButton.Click += ExportButton_Click;

            _importButton = new Button
            {
                Text = Loc.Get("Sync.ImportButton"),
                AutoSize = true,
                MinimumSize = new Size(165, 30),
                Height = 30
            };
            _importButton.Click += ImportButton_Click;

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                AutoSize = true,
                Height = 32
            };
            _closeButton.Click += CloseButton_Click;

            var existingCloudBinding = Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            _cloudPicker = new CloudProjectPickerControl("Navisworks", existingCloudBinding,
                BIMIssueManager.AddIn.Infrastructure.Spatial.NavisworksSpatialExtractor.ResolveCoordinateMode(_database));
            _cloudPicker.SelectionStateChanged += (s, e) => UpdateCloudFooterButtons();
            _cloudStatusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            _cloudConnectButton = new Button
            {
                Text = Loc.Get("CloudPicker.ConnectAndSyncButton"),
                AutoSize = true,
                Height = 28,
                UseMnemonic = false
            };
            _cloudConnectButton.Click += ConnectCloudButton_Click;
            _cloudSyncNowButton = new Button
            {
                Text = Loc.Get("CloudSync.SyncNowButton"),
                AutoSize = true,
                Height = 28,
                UseMnemonic = false
            };
            _cloudSyncNowButton.Click += SyncNowCloudButton_Click;
            _cloudReviewConflictsButton = new Button
            {
                Text = Loc.Format("CloudSync.ReviewConflictsButton", 0),
                AutoSize = true,
                Height = 28,
                UseMnemonic = false,
                Visible = false
            };
            _cloudReviewConflictsButton.Click += ReviewCloudConflictsButton_Click;
            _cloudDisconnectButton = new Button
            {
                Text = Loc.Get("CloudSync.DisconnectButton"),
                AutoSize = true,
                Height = 28,
                UseMnemonic = false
            };
            _cloudDisconnectButton.Click += DisconnectCloudButton_Click;

            var existingBinding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            _channelFolderTextBox = new TextBox
            {
                Font = UiTheme.SmallFont,
                Text = existingBinding?.FolderPath ?? string.Empty
            };
            _channelBrowseButton = new Button
            {
                Text = Loc.Get("Storage.Browse"),
                AutoSize = true,
                Height = 25
            };
            _channelBrowseButton.Click += BrowseChannelButton_Click;

            _channelAutoSyncCheck = CreateCheck(Loc.Get("Channel.AutoSyncCheck"), existingBinding == null || existingBinding.AutoSyncEnabled);
            _channelAutoSyncCheck.Font = UiTheme.SmallFont;

            _channelStatusLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = Padding.Empty,
                UseMnemonic = false
            };

            _channelConnectButton = new Button
            {
                Text = Loc.Get("Channel.ConnectButton"),
                AutoSize = true,
                Height = 28
            };
            _channelConnectButton.Click += ConnectChannelButton_Click;

            _channelSyncNowButton = new Button
            {
                Text = Loc.Get("Channel.SyncNowButton"),
                AutoSize = true,
                Height = 28
            };
            _channelSyncNowButton.Click += SyncNowChannelButton_Click;

            _channelCompactButton = new Button
            {
                Text = Loc.Get("Channel.CompactButton"),
                AutoSize = true,
                Height = 28
            };
            _channelCompactButton.Click += CompactChannelButton_Click;

            _channelDisconnectButton = new Button
            {
                Text = Loc.Get("Channel.DisconnectButton"),
                AutoSize = true,
                Height = 28
            };
            _channelDisconnectButton.Click += DisconnectChannelButton_Click;

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_exportButton);
            UiTheme.StylePrimaryButton(_importButton);
            UiTheme.StylePrimaryButton(_cloudConnectButton);
            UiTheme.StyleActionButton(_cloudSyncNowButton);
            UiTheme.StyleActionButton(_cloudReviewConflictsButton);
            _cloudReviewConflictsButton.ForeColor = UiTheme.Warn;
            UiTheme.StyleActionButton(_cloudDisconnectButton);
            UiTheme.StylePrimaryButton(_channelConnectButton);
            UiTheme.StyleActionButton(_channelBrowseButton);
            UiTheme.StyleActionButton(_channelSyncNowButton);
            UiTheme.StyleActionButton(_channelCompactButton);
            UiTheme.StyleActionButton(_channelDisconnectButton);
            UiTheme.StyleActionButton(_applyStorageButton);
            UiTheme.StyleActionButton(_browseRootButton);
            UiTheme.StyleActionButton(_tryUnlockButton);
            UiTheme.StyleActionButton(_forceUnlockButton);
            UiTheme.StyleActionButton(_closeButton);

            _cloudPicker.ApplyToolTips(_toolTip);
            _toolTip.SetToolTip(_cloudConnectButton, Loc.Get("Tip.CloudSync.Connect"));
            _toolTip.SetToolTip(_cloudSyncNowButton, Loc.Get("Tip.CloudSync.SyncNow"));
            _toolTip.SetToolTip(_cloudReviewConflictsButton, Loc.Get("Tip.CloudSync.ReviewConflicts"));
            _toolTip.SetToolTip(_cloudDisconnectButton, Loc.Get("Tip.CloudSync.Disconnect"));
            _toolTip.SetToolTip(_channelAutoSyncCheck, Loc.Get("Tip.Channel.AutoSync"));

            BuildLayout();
            WireEvents();
            RefreshCloudState();
            RefreshChannelState();
            RefreshManifestPreview();
            RefreshStoragePreview();
            RefreshHistoryList();
            ResizeHistoryColumns();
            FormClosing += SyncHubForm_FormClosing;
            Shown += (s, e) => _cloudPicker.LoadCatalogAsync();
            CancelButton = _closeButton;
        }

        private static RadioButton CreateRadio(string text, bool isChecked)
        {
            return new RadioButton
            {
                AutoSize = true,
                Checked = isChecked,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Text = text,
                UseMnemonic = false,
                Margin = new Padding(0, 4, 0, 1)
            };
        }

        private static CheckBox CreateCheck(string text, bool isChecked)
        {
            return new CheckBox
            {
                AutoSize = true,
                Checked = isChecked,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Text = text,
                UseMnemonic = false,
                Margin = new Padding(0, 3, 0, 2)
            };
        }

        private void WireEvents()
        {
            _deltaRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _filteredRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _allRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeImagesCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeAttachmentsCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeTombstonesCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _localModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _siblingModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _customModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _customRootTextBox.TextChanged += (s, e) => RefreshStoragePreview();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 12),
                Height = 64
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Sync.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Sync.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Left Pane: 1. Tabbed Sync Source (Direct Cloud Sync / OneDrive Auto-Sync) + 2. Manual Export
            var leftPane = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                AutoScroll = true,
                Margin = new Padding(0, 0, 8, 0)
            };
            leftPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftPane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _syncSourceTabs = new TabControl
            {
                Dock = DockStyle.Top,
                Height = 430,
                Font = UiTheme.SmallBoldFont,
                Margin = new Padding(0, 0, 0, 8)
            };

            var cloudTab = new TabPage(Loc.Get("CloudPicker.TabCloud"))
            {
                BackColor = UiTheme.Surface,
                Padding = new Padding(10)
            };
            var cloudLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            cloudLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            cloudLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            cloudLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cloudLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cloudLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _cloudPicker.Dock = DockStyle.Top;
            var cloudPickerScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 6)
            };
            cloudPickerScroll.Controls.Add(_cloudPicker);

            var cloudInfoBox = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 4, 8, 4),
                Margin = new Padding(0, 2, 0, 6)
            };
            _cloudStatusLabel.Dock = DockStyle.Fill;
            cloudInfoBox.Controls.Add(_cloudStatusLabel);

            var cloudBtnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _cloudConnectButton.Margin = new Padding(0, 0, 6, 2);
            _cloudSyncNowButton.Margin = new Padding(0, 0, 6, 2);
            _cloudReviewConflictsButton.Margin = new Padding(0, 0, 6, 2);
            _cloudDisconnectButton.Margin = new Padding(0, 0, 0, 2);
            cloudBtnFlow.Controls.Add(_cloudConnectButton);
            cloudBtnFlow.Controls.Add(_cloudSyncNowButton);
            cloudBtnFlow.Controls.Add(_cloudReviewConflictsButton);
            cloudBtnFlow.Controls.Add(_cloudDisconnectButton);

            cloudLayout.Controls.Add(cloudPickerScroll, 0, 0);
            cloudLayout.Controls.Add(cloudInfoBox, 0, 1);
            _cloudQuarantineNotice = new CloudQuarantineNotice(_toolTip);
            _cloudQuarantineNotice.RetryRequested += RetryCloudQuarantine_Click;
            if (_activeCloudCoordinator != null)
            {
                _activeCloudCoordinator.StatusChanged += OnCloudQuarantineStatusChanged;
                Disposed += (s, e) => _activeCloudCoordinator.StatusChanged -= OnCloudQuarantineStatusChanged;
            }
            cloudLayout.Controls.Add(_cloudQuarantineNotice, 0, 2);
            cloudLayout.Controls.Add(cloudBtnFlow, 0, 3);
            cloudTab.Controls.Add(cloudLayout);
            cloudTab.SizeChanged += (s, e) =>
            {
                var maxCloudWidth = Math.Max(260, cloudTab.ClientSize.Width - 42);
                _cloudStatusLabel.MaximumSize = new Size(maxCloudWidth, 0);
            };

            var channelTab = new TabPage(Loc.Get("CloudPicker.TabOneDrive"))
            {
                BackColor = UiTheme.Surface,
                Padding = new Padding(10)
            };
            var channelLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 6,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            channelLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int r = 0; r < 6; r++)
            {
                channelLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            var channelCap = UiTheme.CreateFieldCaption(Loc.Get("Channel.SectionTitle"));
            channelCap.AutoSize = true;
            channelCap.Margin = new Padding(0, 0, 0, 4);

            var channelFolderLbl = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Channel.FolderLabel"),
                Margin = new Padding(0, 0, 0, 2),
                UseMnemonic = false
            };

            var channelFolderRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4),
                Padding = Padding.Empty
            };
            channelFolderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            channelFolderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _channelFolderTextBox.Dock = DockStyle.Fill;
            _channelFolderTextBox.Margin = new Padding(0, 1, 6, 1);
            _channelBrowseButton.Margin = Padding.Empty;
            channelFolderRow.Controls.Add(_channelFolderTextBox, 0, 0);
            channelFolderRow.Controls.Add(_channelBrowseButton, 1, 0);

            var channelInfoBox = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 5, 8, 5),
                Margin = new Padding(0, 2, 0, 6)
            };
            _channelStatusLabel.Dock = DockStyle.Fill;
            channelInfoBox.Controls.Add(_channelStatusLabel);

            var channelBtnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _channelConnectButton.Margin = new Padding(0, 0, 6, 2);
            _channelSyncNowButton.Margin = new Padding(0, 0, 6, 2);
            _channelCompactButton.Margin = new Padding(0, 0, 6, 2);
            _channelDisconnectButton.Margin = new Padding(0, 0, 0, 2);
            channelBtnFlow.Controls.Add(_channelConnectButton);
            channelBtnFlow.Controls.Add(_channelSyncNowButton);
            channelBtnFlow.Controls.Add(_channelCompactButton);
            channelBtnFlow.Controls.Add(_channelDisconnectButton);

            channelLayout.Controls.Add(channelCap, 0, 0);
            channelLayout.Controls.Add(channelFolderLbl, 0, 1);
            channelLayout.Controls.Add(channelFolderRow, 0, 2);
            channelLayout.Controls.Add(_channelAutoSyncCheck, 0, 3);
            channelLayout.Controls.Add(channelInfoBox, 0, 4);
            channelLayout.Controls.Add(channelBtnFlow, 0, 5);
            channelTab.Controls.Add(channelLayout);
            channelTab.SizeChanged += (s, e) =>
            {
                var maxChannelWidth = Math.Max(260, channelTab.ClientSize.Width - 42);
                _channelStatusLabel.MaximumSize = new Size(maxChannelWidth, 0);
            };

            _syncSourceTabs.TabPages.Add(cloudTab);
            _legacyChannelTab = channelTab;
            var existingCloudForTab = GetCurrentCloudBinding();
            var existingOneDriveForTab = GetCurrentChannelBinding();
            if (SyncTransportPolicy.ShouldShowLegacyOneDriveUi(Loc.GetCurrentSettings(), existingOneDriveForTab))
                _syncSourceTabs.TabPages.Add(channelTab);
            if ((existingCloudForTab == null || !existingCloudForTab.IsConfigured)
                && existingOneDriveForTab?.IsConfigured == true)
            {
                _syncSourceTabs.SelectedTab = channelTab;
            }

            leftPane.Controls.Add(_syncSourceTabs, 0, 0);

            var exportCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(12),
                Margin = Padding.Empty
            };
            var exportLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5
            };
            exportLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var expCap = UiTheme.CreateFieldCaption(Loc.Get("Channel.ManualExportSection"));
            expCap.Height = 20;
            exportLayout.Controls.Add(expCap, 0, 0);

            var scopeFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 0, 0, 4)
            };
            var deltaDesc = _lastExportUtc.HasValue
                ? Loc.Format("Sync.ScopeDeltaDesc", Loc.FormatLocalDateTime(_lastExportUtc.Value))
                : Loc.Get("Sync.ScopeDeltaFirst");
            scopeFlow.Controls.Add(_deltaRadio);
            scopeFlow.Controls.Add(CreateHint(deltaDesc));
            scopeFlow.Controls.Add(_filteredRadio);
            scopeFlow.Controls.Add(CreateHint(Loc.Get("Sync.ScopeFilteredDesc")));
            scopeFlow.Controls.Add(_allRadio);
            scopeFlow.Controls.Add(CreateHint(Loc.Get("Sync.ScopeAllDesc")));
            exportLayout.Controls.Add(scopeFlow, 0, 1);

            var chkFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 2, 0, 4)
            };
            chkFlow.Controls.Add(_includeImagesCheck);
            chkFlow.Controls.Add(_includeAttachmentsCheck);
            chkFlow.Controls.Add(_includeTombstonesCheck);
            exportLayout.Controls.Add(chkFlow, 0, 2);

            _manifestSummaryBox.MinimumSize = new Size(0, 48);
            _manifestSummaryBox.Height = 68;
            _manifestSummaryBox.Dock = DockStyle.Fill;
            exportLayout.Controls.Add(_manifestSummaryBox, 0, 3);

            var expBtnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 8, 0, 0)
            };
            expBtnRow.Controls.Add(_exportButton);
            exportLayout.Controls.Add(expBtnRow, 0, 4);

            exportCard.Controls.Add(exportLayout);
            leftPane.Controls.Add(exportCard, 0, 1);
            body.Controls.Add(leftPane, 0, 0);

            // Right Pane: Storage guidance + Import + History
            var rightPane = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(8, 0, 0, 0)
            };
            rightPane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rightPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var storageCard = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(14),
                Margin = new Padding(0, 0, 0, 10)
            };
            var storeLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 9,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            storeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int r = 0; r < 9; r++)
            {
                storeLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            var storeCap = UiTheme.CreateFieldCaption(Loc.Get("Storage.SectionTitle"));
            storeCap.AutoSize = true;
            storeCap.Margin = new Padding(0, 0, 0, 2);

            var customRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(18, 3, 0, 4),
                Padding = Padding.Empty
            };
            customRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            customRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _customRootTextBox.Dock = DockStyle.Fill;
            _customRootTextBox.Margin = new Padding(0, 1, 6, 1);
            _browseRootButton.Margin = Padding.Empty;
            customRow.Controls.Add(_customRootTextBox, 0, 0);
            customRow.Controls.Add(_browseRootButton, 1, 0);

            var previewBox = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 6, 8, 6),
                Margin = new Padding(0, 2, 0, 6)
            };
            _storagePreviewLabel.Dock = DockStyle.Fill;
            _storagePreviewLabel.Margin = Padding.Empty;
            _storagePreviewLabel.ForeColor = UiTheme.Ink2;
            previewBox.Controls.Add(_storagePreviewLabel);

            _storageAlertPanel.Dock = DockStyle.Fill;

            // Row 1 of buttons: Apply Storage Mode (left) + Import .bimsync Package... (right)
            var primaryActionRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 2, 0, 0),
                Padding = Padding.Empty
            };
            primaryActionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            primaryActionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _applyStorageButton.Margin = Padding.Empty;
            _applyStorageButton.Height = 30;
            _importButton.Margin = Padding.Empty;
            _importButton.Height = 30;
            primaryActionRow.Controls.Add(_applyStorageButton, 0, 0);
            primaryActionRow.Controls.Add(_importButton, 1, 0);

            // Row 2 of buttons: Compact Model / DB Maintenance Tools with clear separator
            var toolsRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Height = 36,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 8, 0, 0),
                Padding = new Padding(0, 8, 0, 0)
            };
            toolsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolsRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            toolsRow.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, toolsRow.ClientSize.Width, 0);
                }
            };

            var toolsLabel = new Label
            {
                Text = Loc.Text("Model / DB:", "จัดการโมเดล:"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 6, 0),
                UseMnemonic = false
            };

            var toolsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Height = 28,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(0, 1, 0, 0)
            };

            var clone = CreateCompactToolButton(
                Loc.Text("Clone Model…", "โคลนให้โมเดลอื่น…"),
                Loc.Text("Clone this issue database for another Navisworks model", "โคลนฐานข้อมูลประเด็นนี้ไปยังไฟล์โมเดล Navisworks อื่น"));
            clone.Click += (sender, args) =>
            {
                using var picker = new OpenFileDialog { Filter = "Navisworks model|*.nwf;*.nwd", Title = "Select the model that will own the cloned database" };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var location = DatabaseStorageResolver.Resolve(picker.FileName, GetSelectedStorageMode(), _customRootTextBox.Text.Trim());
                    if (location.IsFallbackToLocal) throw new IOException("Selected storage is unavailable.");
                    _database.CloneForModel(location.DatabasePath, picker.FileName);
                    MessageBox.Show(this, "Clone created at " + location.DatabasePath, Text);
                }
                catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };

            var rebind = CreateCompactToolButton(
                Loc.Text("Move / Rename…", "ย้ายไปโมเดลใหม่…"),
                Loc.Text("Transfer ownership when this model file is moved or renamed", "ย้ายความเป็นเจ้าของฐานข้อมูลเมื่อไฟล์โมเดลถูกย้ายหรือเปลี่ยนชื่อ"));
            rebind.Click += (sender, args) =>
            {
                using var picker = new OpenFileDialog { Filter = "Navisworks model|*.nwf;*.nwd", Title = "Select the same model at its new location" };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var location = DatabaseStorageResolver.Resolve(picker.FileName, GetSelectedStorageMode(), _customRootTextBox.Text.Trim());
                    if (location.IsFallbackToLocal) throw new IOException("Selected storage is unavailable.");
                    if (MessageBox.Show(this, "Transfer this issue database to " + picker.FileName + "? Future writes use the destination.",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    _database.RebindForModel(location.DatabasePath, picker.FileName);
                    MessageBox.Show(this, "Open the renamed model using the destination storage.", Text);
                    Close();
                }
                catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };

            var recoverMove = CreateCompactToolButton(
                Loc.Text("Reconnect Moved…", "เชื่อมโมเดลที่ย้าย…"),
                Loc.Text("Reconnect an existing database from a previous model location", "เชื่อมฐานข้อมูลเดิมจากตำแหน่งไฟล์โมเดลเก่าเข้ากับโมเดลนี้"));
            recoverMove.Click += ReconnectMovedModel;

            // RightToLeft FlowLayoutPanel adds right-most first -> visual left-to-right order: Clone | Move | Reconnect
            toolsFlow.Controls.Add(recoverMove);
            toolsFlow.Controls.Add(rebind);
            toolsFlow.Controls.Add(clone);
            toolsRow.Controls.Add(toolsLabel, 0, 0);
            toolsRow.Controls.Add(toolsFlow, 1, 0);

            storeLayout.Controls.Add(storeCap, 0, 0);
            storeLayout.Controls.Add(_localModeRadio, 0, 1);
            storeLayout.Controls.Add(_siblingModeRadio, 0, 2);
            storeLayout.Controls.Add(_customModeRadio, 0, 3);
            storeLayout.Controls.Add(customRow, 0, 4);
            storeLayout.Controls.Add(previewBox, 0, 5);
            storeLayout.Controls.Add(_storageAlertPanel, 0, 6);
            storeLayout.Controls.Add(primaryActionRow, 0, 7);
            storeLayout.Controls.Add(toolsRow, 0, 8);
            storageCard.Controls.Add(storeLayout);

            storageCard.SizeChanged += (s, e) =>
            {
                var maxTextWidth = Math.Max(260, storageCard.ClientSize.Width - 52);
                _storagePreviewLabel.MaximumSize = new Size(maxTextWidth, 0);
                _storageAlertPanel.MaximumSize = new Size(maxTextWidth + 16, 0);
                _storageAlertLabel.MaximumSize = new Size(maxTextWidth, 0);
            };
            rightPane.Controls.Add(storageCard, 0, 0);

            var historyCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(14)
            };
            var histLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            histLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            histLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            var histCap = UiTheme.CreateFieldCaption(Loc.Get("Sync.HistorySection"));
            histCap.AutoSize = true;
            histCap.Padding = new Padding(0, 0, 0, 4);
            histLayout.Controls.Add(histCap, 0, 0);
            histLayout.Controls.Add(_historyListView, 0, 1);
            historyCard.Controls.Add(histLayout);
            rightPane.Controls.Add(historyCard, 0, 1);

            body.Controls.Add(rightPane, 1, 0);
            root.Controls.Add(body, 0, 1);

            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 50
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };
            _closeButton.Dock = DockStyle.Right;
            footer.Controls.Add(_closeButton);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private static Label CreateHint(string text)
        {
            return new Label
            {
                AutoSize = true,
                MaximumSize = new Size(380, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = text,
                Margin = new Padding(18, 0, 0, 5),
                UseMnemonic = false
            };
        }

        private Button CreateCompactToolButton(string text, string tooltipText)
        {
            var button = new Button
            {
                Text = text,
                Enabled = !_database.IsReadOnly
            };
            UiTheme.StyleActionButton(button);
            button.Font = UiTheme.SmallFont;
            button.MinimumSize = new Size(0, 26);
            button.MaximumSize = new Size(220, 26);
            button.Height = 26;
            button.Padding = new Padding(7, 0, 7, 0);
            button.Margin = new Padding(6, 0, 0, 0);
            _toolTip.SetToolTip(button, tooltipText);
            return button;
        }

        private void ResizeHistoryColumns()
        {
            if (_historyListView == null || _historyListView.Columns.Count < 4)
            {
                return;
            }

            var avail = _historyListView.ClientSize.Width;
            if (avail <= 240)
            {
                return;
            }

            int col0 = Math.Max(95, (int)Math.Round(avail * 0.25));
            int col1 = Math.Max(74, (int)Math.Round(avail * 0.17));
            int col2 = Math.Max(110, (int)Math.Round(avail * 0.27));
            int col3 = Math.Max(100, avail - col0 - col1 - col2);
            _historyListView.Columns[0].Width = col0;
            _historyListView.Columns[1].Width = col1;
            _historyListView.Columns[2].Width = col2;
            _historyListView.Columns[3].Width = col3;
        }

        private SyncExportScope GetSelectedScope()
        {
            if (_filteredRadio.Checked) return SyncExportScope.FilteredSubset;
            if (_allRadio.Checked) return SyncExportScope.AllPublished;
            return SyncExportScope.IncrementalDelta;
        }

        private void RefreshManifestPreview()
        {
            var manifest = _syncService.BuildExportManifest(
                GetSelectedScope(),
                _filteredIssues,
                _lastExportUtc,
                _includeImagesCheck.Checked,
                _includeAttachmentsCheck.Checked,
                _includeTombstonesCheck.Checked,
                _modelDisplayName,
                _modelKey,
                coordinateMode: BIMIssueManager.AddIn.Infrastructure.Spatial.NavisworksSpatialExtractor.ResolveCoordinateMode(_database));

            var totalImgs = manifest.Issues.Sum(r => r.Images.Count);
            var totalAtts = manifest.Issues.Sum(r => r.Attachments.Count);
            var totalCmts = manifest.Issues.Sum(r => r.Comments.Count);

            var sb = new StringBuilder();
            sb.AppendLine("sync-manifest.xml (ZIP Package Preview)");
            sb.AppendLine("  Scope        : " + GetSelectedScope());
            sb.AppendLine("  Issues       : " + manifest.Issues.Count);
            sb.AppendLine("  Comments     : " + totalCmts);
            sb.AppendLine("  Images (PNG) : " + (_includeImagesCheck.Checked ? totalImgs.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            sb.AppendLine("  Attachments  : " + (_includeAttachmentsCheck.Checked ? totalAtts.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            sb.Append("  Tombstones   : " + (_includeTombstonesCheck.Checked ? manifest.Tombstones.Count.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            _manifestSummaryBox.Text = sb.ToString();
        }

        private void RefreshHistoryList()
        {
            _lastExportUtc = _database.GetLastSyncWatermarkUtc("Export");
            var entries = _database.GetSyncHistoryLog(25);
            _historyListView.BeginUpdate();
            _historyListView.Items.Clear();
            foreach (var entry in entries)
            {
                var item = new ListViewItem(Loc.FormatLocalDateTime(entry.OccurredAtUtc));
                item.SubItems.Add(entry.Direction == "Import" ? Loc.Get("Sync.DirImport") : Loc.Get("Sync.DirExport"));
                item.SubItems.Add(entry.PartnerOrFile);
                item.SubItems.Add(entry.ItemSummary);
                _historyListView.Items.Add(item);
            }
            _historyListView.EndUpdate();
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            var safeModel = string.IsNullOrWhiteSpace(_modelDisplayName)
                ? "BIM_Issues"
                : Path.GetFileNameWithoutExtension(_modelDisplayName);
            using (var dialog = new SaveFileDialog
            {
                Filter = "BIM Sync Package (*.bimsync)|*.bimsync",
                FileName = safeModel + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".bimsync",
                Title = Loc.Get("Sync.ExportButton")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var manifest = _syncService.ExportPackage(
                        dialog.FileName,
                        GetSelectedScope(),
                        _filteredIssues,
                        _lastExportUtc,
                        _includeImagesCheck.Checked,
                        _includeAttachmentsCheck.Checked,
                        _includeTombstonesCheck.Checked,
                        _modelDisplayName,
                        _modelKey,
                        coordinateMode: BIMIssueManager.AddIn.Infrastructure.Spatial.NavisworksSpatialExtractor.ResolveCoordinateMode(_database));
                    RefreshHistoryList();
                    RefreshManifestPreview();
                    MessageBox.Show(
                        this,
                        Loc.Format("Sync.ExportedNotice", manifest.Issues.Count, manifest.Tombstones.Count),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "BIM Sync Package (*.bimsync)|*.bimsync|All Files (*.*)|*.*",
                Title = Loc.Get("Sync.ImportButton")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                SyncPackageAnalysis analysis = null;
                try
                {
                    analysis = _syncService.AnalyzePackage(dialog.FileName, _modelKey, _modelDisplayName);
                    if (!analysis.IsExactModelHashMatch)
                    {
                        var confirm = MessageBox.Show(
                            this,
                            Loc.Format("Merge.ModelMismatchConfirm", analysis.Manifest.SourceModelName, _modelDisplayName),
                            Text,
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning);
                        if (confirm != DialogResult.Yes)
                        {
                            return;
                        }
                        analysis.CrossModelApproved = true;
                    }

                    using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                        BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                    {
                        if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                        {
                            DatabaseModified = true;
                            RefreshHistoryList();
                            RefreshManifestPreview();
                            MessageBox.Show(
                                this,
                                Loc.Format(
                                    "Merge.CompletedNotice",
                                    mergeDialog.MergeResult.AddedCount,
                                    mergeDialog.MergeResult.UpdatedCount,
                                    mergeDialog.MergeResult.DeletedCount),
                                Text,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                }
            }
        }

        private void ReconnectMovedModel(object sender, EventArgs args)
        {
            using var picker = new OpenFileDialog { CheckFileExists = false, CheckPathExists = false,
                Filter = "Navisworks model|*.nwf;*.nwd", Title = "Enter the model's former full path" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var settings = Loc.GetCurrentSettings();
                var former = DatabaseStorageResolver.Resolve(picker.FileName, settings.StorageMode, settings.SharedStorageRootPath);
                if (former.IsFallbackToLocal || !File.Exists(former.DatabasePath))
                    throw new IOException("The former model's database is unavailable in the current storage mode.");
                var mode = GetSelectedStorageMode();
                var target = DatabaseStorageResolver.Resolve(_modelKey, mode, _customRootTextBox.Text.Trim());
                if (target.IsFallbackToLocal || File.Exists(target.DatabasePath))
                    throw new IOException("Select an unused storage location in Sync Hub for the transferred database. Existing databases are preserved.");
                if (MessageBox.Show(this, "Transfer the previous model's database to " + target.DatabasePath +
                    " and switch this model to that storage location?", Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes) return;
                using (var previous = new IssueDatabase(picker.FileName, settings.StorageMode, settings.SharedStorageRootPath, former))
                    previous.RebindForModel(target.DatabasePath, _modelKey);
                settings.StorageMode = mode;
                settings.SharedStorageRootPath = _customRootTextBox.Text.Trim();
                Loc.ApplySettings(settings, true);
                StorageConfigChanged = true;
                Close();
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private DatabaseStorageMode GetSelectedStorageMode()
        {
            if (_siblingModeRadio.Checked) return DatabaseStorageMode.SharedSiblingFolder;
            if (_customModeRadio.Checked) return DatabaseStorageMode.CustomSharedFolder;
            return DatabaseStorageMode.LocalAppData;
        }

        private void RefreshStoragePreview()
        {
            var mode = GetSelectedStorageMode();
            _customRootTextBox.Enabled = mode == DatabaseStorageMode.CustomSharedFolder;
            _browseRootButton.Enabled = mode == DatabaseStorageMode.CustomSharedFolder;

            var locInfo = DatabaseStorageResolver.Resolve(_modelKey, mode, _customRootTextBox.Text);
            var previewText = "DB: " + locInfo.DatabasePath;
            if (locInfo.IsFallbackToLocal)
            {
                previewText += Environment.NewLine + Loc.Get("Storage.FallbackNote");
            }
            _storagePreviewLabel.Text = previewText + Environment.NewLine + "Model " + _database.Owner.ModelId.ToString("N").Substring(0,8)
                + " / Database " + _database.Owner.DatabaseId.ToString("N").Substring(0,8);

            var current = Loc.GetCurrentSettings();
            var modeDirty = mode != current.StorageMode
                || (mode == DatabaseStorageMode.CustomSharedFolder
                    && !string.Equals((_customRootTextBox.Text ?? string.Empty).Trim(), current.SharedStorageRootPath ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            _applyStorageButton.Enabled = modeDirty;

            _importButton.Enabled = !_database.IsReadOnly;
            if (locInfo.IsCloudSyncPath)
            {
                _storageAlertPanel.BackColor = UiTheme.WarnSoft;
                _storageAlertLabel.ForeColor = UiTheme.Warn;
                _storageAlertLabel.Text = Loc.Format("Storage.CloudWarning", locInfo.CloudProviderName);
                _tryUnlockButton.Visible = false;
                _forceUnlockButton.Visible = false;
                _storageAlertPanel.Visible = true;
            }
            else if (_database.IsReadOnly)
            {
                _storageAlertPanel.BackColor = UiTheme.DangerSoft;
                _storageAlertLabel.ForeColor = UiTheme.Danger;
                _storageAlertLabel.Text = Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason);
                _tryUnlockButton.Visible = true;
                _forceUnlockButton.Visible = !string.IsNullOrWhiteSpace(_database.LockOwnerDisplay);
                _storageAlertPanel.Visible = true;
            }
            else
            {
                _tryUnlockButton.Visible = false;
                _forceUnlockButton.Visible = false;
                _storageAlertPanel.Visible = false;
            }
        }

        private void BrowseRootButton_Click(object sender, EventArgs e)
        {
            using (var folderDialog = new FolderBrowserDialog
            {
                Description = Loc.Get("Storage.BrowseTitle"),
                SelectedPath = Directory.Exists(_customRootTextBox.Text) ? _customRootTextBox.Text : string.Empty
            })
            {
                if (folderDialog.ShowDialog(this) == DialogResult.OK)
                {
                    _customModeRadio.Checked = true;
                    _customRootTextBox.Text = folderDialog.SelectedPath;
                }
            }
        }

        private void TryAcquireLockFromUi(bool forceTakeOver)
        {
            if (forceTakeOver)
            {
                var confirm = MessageBox.Show(
                    this,
                    Loc.Format("Storage.ForceUnlockConfirm", _database.LockOwnerDisplay, _database.ReadOnlyReason),
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            if (_database.TryAcquireWriteLock(forceTakeOver))
            {
                DatabaseModified = true;
                RefreshStoragePreview();
                MessageBox.Show(this, Loc.Get("Storage.ForceUnlockSuccess"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                RefreshStoragePreview();
                MessageBox.Show(
                    this,
                    Loc.Format("Storage.ForceUnlockFailed", _database.ReadOnlyReason),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void ApplyStorageButton_Click(object sender, EventArgs e)
        {
            var mode = GetSelectedStorageMode();
            var customRoot = (_customRootTextBox.Text ?? string.Empty).Trim();
            if (mode == DatabaseStorageMode.CustomSharedFolder
                && (string.IsNullOrWhiteSpace(customRoot) || !Path.IsPathRooted(customRoot)))
            {
                MessageBox.Show(this, Loc.Get("Storage.CustomPathRequired"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var target = DatabaseStorageResolver.Resolve(_modelKey, mode, customRoot);
            if (target.IsFallbackToLocal)
            {
                MessageBox.Show(this, "Shared storage is unavailable. Select a reachable folder.", Text);
                return;
            }
            if (target.IsCloudSyncPath)
            {
                var cloudConfirm = MessageBox.Show(
                    this,
                    Loc.Format("Storage.CloudWarning", target.CloudProviderName),
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (cloudConfirm != DialogResult.Yes)
                {
                    return;
                }
            }

            try
            {
                if (!string.Equals(target.DatabasePath, _database.DatabasePath, StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(target.DatabasePath)
                    && _database.GetAll().Count > 0)
                {
                    var migrate = MessageBox.Show(
                        this,
                        Loc.Format("Storage.MigratePrompt", target.DatabasePath),
                        Text,
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);
                    if (migrate == DialogResult.Cancel)
                    {
                        return;
                    }

                    if (migrate == DialogResult.Yes)
                    {
                        _database.CopyDatabaseTo(target.DatabasePath);
                    }
                }

                var updated = Loc.GetCurrentSettings();
                updated.StorageMode = mode;
                updated.SharedStorageRootPath = customRoot;
                Loc.ApplySettings(updated, true);

                StorageConfigChanged = true;
                DatabaseModified = true;
                MessageBox.Show(this, Loc.Get("Storage.ModeApplied"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private CloudSyncBinding GetCurrentCloudBinding()
        {
            return Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
        }

        private void UpdateCloudFooterButtons()
        {
            var binding = GetCurrentCloudBinding();
            var isConnected = binding != null && binding.IsConfigured;
            var canWrite = !_database.IsReadOnly;

            _cloudPicker.Enabled = !IsCloudOperationBusy;
            _cloudConnectButton.Text = _cloudSyncBusy
                ? Loc.Get("CloudSync.SyncingButton")
                : Loc.Get("CloudPicker.ConnectAndSyncButton");
            _cloudConnectButton.Enabled = canWrite && !IsCloudOperationBusy && _cloudPicker.CanConnect;
            _cloudSyncNowButton.Enabled = isConnected && canWrite && !IsCloudOperationBusy;
            _cloudDisconnectButton.Enabled = isConnected && !IsCloudOperationBusy;

            // R3: retained Cloud conflict packages are reviewable from here as well as from the pane badge.
            var snapshot = isConnected ? WithCloudCoordinator(binding, c => c.CurrentSnapshot) : null;
            var pendingConflicts = snapshot?.PendingConflictFiles.Count ?? 0;
            _cloudQuarantineNotice?.UpdateNotice(snapshot, canWrite && !IsCloudOperationBusy);
            _cloudReviewConflictsButton.Text = Loc.Format("CloudSync.ReviewConflictsButton", pendingConflicts);
            _cloudReviewConflictsButton.Visible = pendingConflicts > 0;
            _cloudReviewConflictsButton.Enabled = pendingConflicts > 0 && canWrite && !IsCloudOperationBusy;
            if (!_cloudSyncBusy)
            {
                _closeButton.Enabled = true;
            }
        }

        private void SetCloudSyncBusy(bool busy, string statusText = null)
        {
            _cloudSyncBusy = busy;
            UseWaitCursor = busy;
            UpdateCloudFooterButtons();
            if (busy)
            {
                _closeButton.Enabled = true;
                if (!string.IsNullOrWhiteSpace(statusText))
                {
                    _cloudStatusLabel.Text = statusText;
                }
            }
        }

        private void RequestCancelCloudSync(bool closeWhenDone)
        {
            if (!_cloudSyncBusy)
            {
                return;
            }

            if (closeWhenDone)
            {
                _closeAfterCloudCancel = true;
            }

            _closeButton.Enabled = false;
            _cloudStatusLabel.Text = Loc.Get("CloudSync.CancellingStatus");
            try
            {
                _cloudSyncCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void CloseButton_Click(object sender, EventArgs e)
        {
            if (_cloudSyncBusy)
            {
                RequestCancelCloudSync(closeWhenDone: false);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private void SyncHubForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_cloudSyncBusy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                RequestCancelCloudSync(closeWhenDone: true);
            }
        }

        /// <summary>Runs <paramref name="action"/> on the pane's live Cloud coordinator for this binding, or a short-lived one.</summary>
        private T WithCloudCoordinator<T>(CloudSyncBinding binding, Func<CloudSyncCoordinator, T> action)
        {
            var sameActive = _activeCloudCoordinator != null
                && string.Equals(_activeCloudCoordinator.Binding.ProjectId, binding.ProjectId, StringComparison.Ordinal)
                && string.Equals(_activeCloudCoordinator.Binding.BuildingId, binding.BuildingId, StringComparison.Ordinal);
            if (sameActive)
            {
                return action(_activeCloudCoordinator);
            }

            using (var coordinator = new CloudSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName,
                updated =>
                {
                    var settings = Loc.GetCurrentSettings();
                    SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                    settings.UpsertCloudSyncBinding(updated);
                    Loc.ApplySettings(settings, throwOnSaveFailure: true);
                },
                enableBackgroundTimers: false))
            {
                return action(coordinator);
            }
        }

        private void OnCloudQuarantineStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((Action)UpdateCloudFooterButtons); }
            catch (InvalidOperationException) { }
        }

        private async void RetryCloudQuarantine_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentCloudBinding();
            if (_retryingCloudQuarantine || _database.IsReadOnly || binding?.IsConfigured != true ||
                !EnsureSignedInForCloudSync(binding.ApiBaseUrl)) return;
            _retryingCloudQuarantine = true;
            UpdateCloudFooterButtons();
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
                _retryingCloudQuarantine = false;
                if (!IsDisposed) RefreshCloudState();
            }
        }

        private void ReviewCloudConflictsButton_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentCloudBinding();
            if (binding == null || !binding.IsConfigured)
            {
                return;
            }

            try
            {
                WithCloudCoordinator(binding, coordinator =>
                {
                    var path = coordinator.PendingConflictPackagePaths.FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        coordinator.CompleteConflictResolution(null);
                        return 0;
                    }

                    SyncPackageAnalysis analysis = null;
                    try
                    {
                        analysis = coordinator.AnalyzePendingConflict(path);
                        if (!analysis.Items.Any(item => item.Kind == SyncItemActionKind.Conflict))
                        {
                            return coordinator.CompleteConflictResolution(null);
                        }

                        using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                            BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                        {
                            if (mergeDialog.ShowDialog(this) != DialogResult.OK || mergeDialog.MergeResult == null)
                            {
                                return coordinator.PendingConflictCount;
                            }

                            IssueSyncService.CleanupAnalysis(analysis);
                            analysis = null;
                            DatabaseModified = true;
                            return coordinator.CompleteConflictResolution(mergeDialog.MergeResult);
                        }
                    }
                    finally
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            RefreshCloudState();
            RefreshHistoryList();
        }

        private void RefreshCloudState()
        {
            var binding = GetCurrentCloudBinding();
            var isConnected = binding != null && binding.IsConfigured;
            UpdateCloudFooterButtons();

            if (isConnected)
            {
                var line = Loc.Format("CloudSync.ConnectedInfo", binding.ApiBaseUrl, binding.DisplayTargetLabel, binding.ShortTargetTag);
                if (binding.IsReadOnlyPullOnly)
                {
                    line += " · Viewer (Pull-Only)";
                }
                if (_activeCloudCoordinator != null
                    && string.Equals(_activeCloudCoordinator.Binding.ProjectId, binding.ProjectId, StringComparison.Ordinal)
                    && string.Equals(_activeCloudCoordinator.Binding.BuildingId, binding.BuildingId, StringComparison.Ordinal))
                {
                    var snap = _activeCloudCoordinator.CurrentSnapshot;
                    if (!string.IsNullOrWhiteSpace(snap.LastError))
                    {
                        line += Environment.NewLine + snap.LastError;
                    }
                    else if (snap.PendingOutboxCount > 0)
                    {
                        line += Environment.NewLine + Loc.Format("CloudSync.OfflinePendingSummary", snap.PendingOutboxCount);
                    }
                    else if (snap.LastSnapshotRevision > 0)
                    {
                        var stampText = snap.LastSyncedAtUtc.HasValue
                            ? " · " + Loc.FormatLocalDateTime(snap.LastSyncedAtUtc.Value)
                            : string.Empty;
                        line += Environment.NewLine + Loc.Format("CloudSync.DirectSyncedSummary", snap.LastSnapshotRevision) + stampText;
                    }
                    else if (snap.LastSyncedAtUtc.HasValue)
                    {
                        line += Environment.NewLine + Loc.Format("Channel.StatusSynced", Loc.FormatLocalDateTime(snap.LastSyncedAtUtc.Value));
                    }
                }

                _cloudStatusLabel.Text = line;
            }
            else
            {
                _cloudStatusLabel.Text = Loc.Get("CloudSync.NotConnected");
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
                using (var dlg = new DesktopSignInForm("Navisworks", candidatePortalUrl))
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

            using (var dlg = new DesktopSignInForm("Navisworks", candidatePortalUrl))
            {
                dlg.ShowDialog(this);
            }

            return DesktopAuthService.TryGetActiveSessionForPortal(candidatePortalUrl, out _);
        }

        private async void ConnectCloudButton_Click(object sender, EventArgs e)
        {
            if (IsCloudOperationBusy)
            {
                return;
            }

            if (!_cloudPicker.TryBuildSelectedTarget(out var target, out var err))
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
            _cloudSyncCts = new CancellationTokenSource();
            var ct = _cloudSyncCts.Token;
            SetCloudSyncBusy(true, Loc.Get("CloudSync.ConnectingStatus"));

            try
            {
                var ping = await Task.Run(
                    () => CloudSyncClient.Ping(target.ApiBaseUrl, target.ProjectId, target.BuildingId, target.Token, ct),
                    ct);
                if (IsDisposed || Disposing)
                {
                    return;
                }

                _cloudPicker.ApplyClientHandshake(ping);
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
                if (!_cloudPicker.ConfirmCoordinateMode(this, Text, targetCoordinateMode))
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
                    _channelAutoSyncCheck.Checked = false;
                    RefreshChannelState();
                }

                UseWaitCursor = true;
                _cloudStatusLabel.Text = Loc.Get("CloudSync.SyncingStatus");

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
                        enableBackgroundTimers: false))
                    {
                        var isFirstEverBind = existing == null || !existing.IsConfigured;
                        var res = coordinator.SyncNow(
                            forceFullPush: isFirstEverBind && !binding.LastPushWatermarkUtc.HasValue,
                            allowLocalUploadOnBindingSwitch: false,
                            cancellationToken: ct);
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

                _cloudPicker.SyncFromBinding(binding);
                SetCloudSyncBusy(false);
                RefreshCloudState();
                RefreshHistoryList();
                RefreshManifestPreview();

                if (!string.IsNullOrWhiteSpace(runResult.ErrorMessage))
                {
                    MessageBox.Show(this, runResult.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var noticeKey = binding.IsReadOnlyPullOnly
                    ? "CloudPicker.ConnectedPullOnlyNotice"
                    : "CloudSync.ConnectedNotice";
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
                _cloudSyncCts?.Dispose();
                _cloudSyncCts = null;
                if (!IsDisposed && !Disposing)
                {
                    SetCloudSyncBusy(false);
                    if (_closeAfterCloudCancel)
                    {
                        _closeAfterCloudCancel = false;
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    else if (cancelled)
                    {
                        _cloudStatusLabel.Text = Loc.Get("CloudSync.CancelledStatus");
                    }
                    else
                    {
                        RefreshCloudState();
                    }
                }
                else
                {
                    _closeAfterCloudCancel = false;
                }
            }
        }

        private async void SyncNowCloudButton_Click(object sender, EventArgs e)
        {
            if (IsCloudOperationBusy)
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
            _cloudSyncCts = new CancellationTokenSource();
            var ct = _cloudSyncCts.Token;
            SetCloudSyncBusy(true, Loc.Get("CloudSync.SyncingStatus"));

            try
            {
                var runResult = await Task.Run(() =>
                {
                    var sameActive = _activeCloudCoordinator != null
                        && string.Equals(_activeCloudCoordinator.Binding.ProjectId, binding.ProjectId, StringComparison.Ordinal)
                        && string.Equals(_activeCloudCoordinator.Binding.BuildingId, binding.BuildingId, StringComparison.Ordinal);

                    if (sameActive)
                    {
                        return _activeCloudCoordinator.SyncNow(false, ct);
                    }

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
                        return coordinator.SyncNow(false, ct);
                    }
                }, ct);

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

                SetCloudSyncBusy(false);
                RefreshCloudState();
                RefreshHistoryList();
                RefreshManifestPreview();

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
                _cloudSyncCts?.Dispose();
                _cloudSyncCts = null;
                if (!IsDisposed && !Disposing)
                {
                    SetCloudSyncBusy(false);
                    if (_closeAfterCloudCancel)
                    {
                        _closeAfterCloudCancel = false;
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    else if (cancelled)
                    {
                        _cloudStatusLabel.Text = Loc.Get("CloudSync.CancelledStatus");
                    }
                    else
                    {
                        RefreshCloudState();
                    }
                }
                else
                {
                    _closeAfterCloudCancel = false;
                }
            }
        }

        private void DisconnectCloudButton_Click(object sender, EventArgs e)
        {
            var settings = Loc.GetCurrentSettings();
            if (settings.RemoveCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash))
            {
                Loc.ApplySettings(settings, true);
                CloudConfigChanged = true;
            }

            _cloudPicker.SyncFromBinding(null);
            RefreshCloudState();
        }

        private OneDriveSyncBinding GetCurrentChannelBinding()
        {
            return Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
        }

        private void RefreshChannelState()
        {
            var binding = GetCurrentChannelBinding();
            var isConnected = binding != null && binding.ChannelId != Guid.Empty && !string.IsNullOrWhiteSpace(binding.FolderPath);
            var canWrite = !_database.IsReadOnly;

            _channelConnectButton.Enabled = canWrite;
            _channelBrowseButton.Enabled = canWrite;
            _channelSyncNowButton.Enabled = isConnected && canWrite;
            _channelCompactButton.Enabled = isConnected && canWrite;
            _channelDisconnectButton.Enabled = isConnected;

            var statusLines = new List<string>();
            if (isConnected)
            {
                var shortChannel = binding.ChannelId.ToString("N").Substring(0, 8);
                statusLines.Add(Loc.Format("Channel.ConnectedInfo", shortChannel, binding.CoordinateMode.ToString()));
                if (_activeCoordinator != null && _activeCoordinator.Binding.ChannelId == binding.ChannelId)
                {
                    var snap = _activeCoordinator.CurrentSnapshot;
                    if (snap.PendingConflictFiles.Count > 0)
                    {
                        statusLines.Add(Loc.Format("Channel.StatusConflicts", snap.PendingConflictFiles.Count));
                    }
                    else if (!string.IsNullOrWhiteSpace(snap.LastError))
                    {
                        statusLines.Add(snap.LastError);
                    }
                }
            }
            else
            {
                statusLines.Add(Loc.Get("Channel.NotConnected"));
            }

            if (_database.EffectiveStorageMode != DatabaseStorageMode.LocalAppData)
            {
                statusLines.Add(Loc.Get("Channel.LocalRecommendedNote"));
            }

            _channelStatusLabel.Text = string.Join(Environment.NewLine, statusLines);
        }

        private void BrowseChannelButton_Click(object sender, EventArgs e)
        {
            using (var folderDialog = new FolderBrowserDialog
            {
                Description = Loc.Get("Channel.BrowseTitle"),
                SelectedPath = Directory.Exists(_channelFolderTextBox.Text) ? _channelFolderTextBox.Text : string.Empty
            })
            {
                if (folderDialog.ShowDialog(this) == DialogResult.OK)
                {
                    _channelFolderTextBox.Text = folderDialog.SelectedPath;
                }
            }
        }

        private void ConnectChannelButton_Click(object sender, EventArgs e)
        {
            var folder = (_channelFolderTextBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
            {
                MessageBox.Show(this, Loc.Get("Channel.FolderRequired"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // R4: only one auto-sync transport per model; Cloud Sync must switch to Manual first.
            if (!SyncTransportPrompt.ConfirmSingleAutoSyncTransport(this, Text, _database, SyncTransportKind.OneDrive, _channelAutoSyncCheck.Checked, out var switchedCloud))
            {
                return;
            }

            if (switchedCloud)
            {
                CloudConfigChanged = true;
                _cloudPicker.AutoSyncEnabled = false;
                RefreshCloudState();
            }

            try
            {
                var projectName = string.IsNullOrWhiteSpace(_modelDisplayName)
                    ? Path.GetFileName(folder)
                    : Path.GetFileNameWithoutExtension(_modelDisplayName);
                var metadata = OneDriveSyncChannelStore.CreateOrOpenChannel(
                    folder,
                    projectName,
                    CoordinateSystemMode.Shared,
                    Environment.UserName);

                var existingPackages = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(folder);
                var isBrandNewEmpty = existingPackages.Count == 0;

                var existingBinding = GetCurrentChannelBinding();
                var binding = new OneDriveSyncBinding
                {
                    DatabaseId = _database.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = _database.ModelKeyHash,
                    ChannelId = metadata.ChannelId,
                    FolderPath = folder,
                    AutoSyncEnabled = _channelAutoSyncCheck.Checked,
                    CoordinateMode = metadata.CoordinateMode,
                    LastPushWatermarkUtc = existingBinding != null && existingBinding.ChannelId == metadata.ChannelId
                        ? existingBinding.LastPushWatermarkUtc
                        : null
                };

                ChannelSyncRunResult runResult;
                using (var coordinator = new OneDriveAutoSyncCoordinator(
                    _database,
                    _syncService,
                    binding,
                    _modelKey,
                    _modelDisplayName,
                    updated => binding.LastPushWatermarkUtc = updated.LastPushWatermarkUtc,
                    enableBackgroundTimers: false))
                {
                    runResult = coordinator.PullPendingNow();
                    if (coordinator.PushPendingNow(isBrandNewEmpty))
                    {
                        runResult.PushedDelta = true;
                    }
                    binding.LastPushWatermarkUtc = coordinator.Binding.LastPushWatermarkUtc;
                }

                var settings = Loc.GetCurrentSettings();
                settings.UpsertOneDriveBinding(binding);
                Loc.ApplySettings(settings, true);

                ChannelConfigChanged = true;
                if (runResult.AddedCount + runResult.UpdatedCount + runResult.DeletedCount + runResult.CommentsAppended + runResult.ImagesAdded + runResult.AttachmentsAdded > 0
                    || runResult.PushedDelta)
                {
                    DatabaseModified = true;
                }

                RefreshChannelState();
                RefreshHistoryList();
                RefreshManifestPreview();

                MessageBox.Show(
                    this,
                    Loc.Format(
                        "Channel.ConnectedNotice",
                        metadata.ProjectName,
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                if (runResult.PendingConflictFiles.Count > 0)
                {
                    OpenChannelConflictPreview(runResult.PendingConflictFiles[0], binding);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SyncNowChannelButton_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentChannelBinding();
            if (binding == null)
            {
                return;
            }

            try
            {
                ChannelSyncRunResult runResult;
                if (_activeCoordinator != null
                    && _activeCoordinator.Binding.ChannelId == binding.ChannelId
                    && string.Equals(_activeCoordinator.Binding.FolderPath, binding.FolderPath, StringComparison.OrdinalIgnoreCase))
                {
                    runResult = _activeCoordinator.SyncNow(false);
                }
                else
                {
                    using (var coordinator = new OneDriveAutoSyncCoordinator(
                        _database,
                        _syncService,
                        binding,
                        _modelKey,
                        _modelDisplayName,
                        updated =>
                        {
                            var s = Loc.GetCurrentSettings();
                            s.UpsertOneDriveBinding(updated);
                            Loc.ApplySettings(s, true);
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

                RefreshChannelState();
                RefreshHistoryList();
                RefreshManifestPreview();

                var conflictSuffix = runResult.ConflictsDeferred > 0
                    ? " · " + Loc.Format("Channel.StatusConflicts", runResult.PendingConflictFiles.Count)
                    : string.Empty;
                MessageBox.Show(
                    this,
                    Loc.Format(
                        "Channel.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                if (runResult.PendingConflictFiles.Count > 0)
                {
                    OpenChannelConflictPreview(runResult.PendingConflictFiles[0], GetCurrentChannelBinding() ?? binding);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CompactChannelButton_Click(object sender, EventArgs e)
        {
            var binding = GetCurrentChannelBinding();
            if (binding == null)
            {
                return;
            }

            if (MessageBox.Show(this, Loc.Get("Channel.CompactConfirm"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            try
            {
                var archiveWithActiveCoordinator = _activeCoordinator != null &&
                    _activeCoordinator.Binding.ChannelId == binding.ChannelId &&
                    string.Equals(_activeCoordinator.Binding.FolderPath, binding.FolderPath, StringComparison.OrdinalIgnoreCase);
                var archivedCount = archiveWithActiveCoordinator ? _activeCoordinator.CompactChannel() : OneDriveSyncChannelStore.CompactChannel(
                    binding.FolderPath,
                    _syncService,
                    _modelDisplayName,
                    _modelKey,
                    binding.ChannelId,
                    binding.CoordinateMode);
                RefreshHistoryList();
                RefreshManifestPreview();
                MessageBox.Show(this, Loc.Format("Channel.CompactDone", archivedCount), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DisconnectChannelButton_Click(object sender, EventArgs e)
        {
            var settings = Loc.GetCurrentSettings();
            if (settings.RemoveOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash))
            {
                Loc.ApplySettings(settings, true);
                ChannelConfigChanged = true;
            }

            if (!SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings, GetCurrentChannelBinding()))
                _syncSourceTabs.TabPages.Remove(_legacyChannelTab);
            RefreshChannelState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    _cloudSyncCts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                _cloudSyncCts?.Dispose();
                _cloudSyncCts = null;
                _toolTip.Dispose();
                _manifestFont.Dispose();
                if (_legacyChannelTab?.Parent == null)
                    _legacyChannelTab?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OpenChannelConflictPreview(string conflictFilePath, OneDriveSyncBinding binding)
        {
            if (string.IsNullOrWhiteSpace(conflictFilePath) || !File.Exists(conflictFilePath) || binding == null)
            {
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = _syncService.AnalyzePackage(
                    conflictFilePath,
                    _modelKey,
                    _modelDisplayName,
                    binding.ChannelId,
                    binding.LastPushWatermarkUtc);
                if (analysis.IsSameChannelPeer)
                {
                    analysis.CrossModelApproved = true;
                }

                using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                    BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                {
                    if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                    {
                        if (mergeDialog.MergeResult.LocalResolutions > 0)
                            _activeCoordinator?.MarkLocalDirtyAndSchedulePush();
                        _activeCoordinator?.PullPendingNow();
                        if (mergeDialog.MergeResult.LocalResolutions > 0)
                            _activeCoordinator?.PushPendingNow();
                        DatabaseModified = true;
                        RefreshHistoryList();
                        RefreshManifestPreview();
                        RefreshChannelState();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }
    }
}
