using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class CloudPickerTarget
    {
        public string ApiBaseUrl { get; set; } = string.Empty;
        public string ProjectId { get; set; } = string.Empty;
        public string BuildingId { get; set; } = string.Empty;
        public string ProjectCode { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public string BuildingCode { get; set; } = string.Empty;
        public string BuildingName { get; set; } = string.Empty;
        public string CoordinateMode { get; set; } = "Shared";
        public string EffectiveRole { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public bool AutoSyncEnabled { get; set; } = true;
        public bool IsManualCode { get; set; }
    }

    internal sealed class CloudProjectPickerControl : UserControl
    {
        private sealed class ProjectChoiceItem
        {
            public CloudCatalogProjectDto Project { get; set; }
            public override string ToString()
            {
                if (Project == null) return string.Empty;
                var code = (Project.ProjectCode ?? string.Empty).Trim();
                var name = (Project.ProjectName ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(name))
                {
                    return code + " · " + name;
                }
                return !string.IsNullOrEmpty(code) ? code : (!string.IsNullOrEmpty(name) ? name : Project.Id);
            }
        }

        private sealed class BuildingChoiceItem
        {
            public CloudCatalogBuildingDto Building { get; set; }
            public override string ToString()
            {
                if (Building == null) return string.Empty;
                var code = (Building.BuildingCode ?? string.Empty).Trim();
                var name = (Building.BuildingName ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(name))
                {
                    return code + " · " + name;
                }
                return !string.IsNullOrEmpty(code) ? code : (!string.IsNullOrEmpty(name) ? name : Building.Id);
            }
        }

        private readonly string _hostAppName;
        private readonly CoordinateSystemMode? _hostCoordinateMode;
        private readonly Panel _coordinateWarning;
        private readonly Label _coordinateWarningLabel;
        private CloudSyncBinding _existingBinding;
        private readonly List<CloudCatalogProjectDto> _catalogProjects = new List<CloudCatalogProjectDto>();
        private bool _isLoading;
        private bool _isOffline;
        private string _offlineError = string.Empty;
        private bool _suppressSelectionEvents;
        private ToolTip _activeToolTip;
        private readonly CloudClientUpdateNotice _clientUpdateNotice;
        private int _handshakeGeneration;

        // Top banners & account strip
        private readonly Panel _offlineBanner;
        private readonly Label _offlineTitleLabel;
        private readonly Label _offlineDescLabel;
        private readonly Button _retryButton;

        private readonly Panel _signedOutBanner;
        private readonly Label _signedOutTitleLabel;
        private readonly Label _signedOutDescLabel;
        private readonly Button _signInButton;

        private readonly Panel _accountStrip;
        private readonly Label _accountPrimaryLabel;
        private readonly Label _accountMetaLabel;
        private readonly Button _refreshButton;
        private readonly Button _switchAccountButton;

        // Mode toggle
        private readonly RadioButton _modeCloudRadio;
        private readonly RadioButton _modeManualRadio;

        // Picker mode section
        private readonly Panel _pickerPanel;
        private readonly Label _searchLabel;
        private readonly Label _searchCountLabel;
        private readonly TextBox _searchBox;
        private readonly Button _clearSearchButton;
        private readonly Label _projectLabel;
        private readonly ComboBox _projectCombo;
        private readonly Label _buildingLabel;
        private readonly ComboBox _buildingCombo;

        private readonly Panel _emptyPanel;
        private readonly Label _emptyTitleLabel;
        private readonly Label _emptyDescLabel;
        private readonly Button _emptyManualButton;

        private readonly Panel _summaryCard;
        private readonly Label _summaryTitleLabel;
        private readonly PillLabel _rolePill;
        private readonly Label _sumProjectValueLabel;
        private readonly Label _sumBuildingValueLabel;
        private readonly PillLabel _sumCoordPill;
        private readonly Label _sumStatsValueLabel;

        private readonly Panel _viewerBanner;
        private readonly Label _viewerTitleLabel;
        private readonly Label _viewerDescLabel;

        private readonly Panel _switchWarnBanner;
        private readonly Label _switchWarnTitleLabel;
        private readonly Label _switchWarnDescLabel;

        // Manual mode section
        private readonly Panel _manualPanel;
        private readonly Label _manualCaptionLabel;
        private readonly TextBox _manualCodeBox;
        private readonly Label _manualValidationLabel;

        // Shared auto-sync check
        private readonly CheckBox _autoSyncCheck;

        public event EventHandler SelectionStateChanged;

        public CloudProjectPickerControl(string hostAppName, CloudSyncBinding existingBinding = null, CoordinateSystemMode? hostCoordinateMode = null)
        {
            _hostAppName = string.IsNullOrWhiteSpace(hostAppName) ? "Navisworks" : hostAppName.Trim();
            _existingBinding = existingBinding?.Clone();
            _hostCoordinateMode = hostCoordinateMode;

            BackColor = UiTheme.Surface;
            Font = UiTheme.BodyFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = UiTheme.Surface
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // 1. Offline banner
            _offlineBanner = CreateBannerPanel(UiTheme.DangerSoft, UiTheme.Danger);
            _offlineBanner.Visible = false;
            var offlineGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = UiTheme.DangerSoft
            };
            offlineGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            offlineGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var offlineTextStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.DangerSoft
            };
            _offlineTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Danger,
                UseMnemonic = false
            };
            _offlineDescLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(440, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Danger,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            offlineTextStack.Controls.Add(_offlineTitleLabel, 0, 0);
            offlineTextStack.Controls.Add(_offlineDescLabel, 0, 1);
            _retryButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = new Padding(8, 2, 0, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_retryButton);
            _retryButton.Click += (s, e) => LoadCatalogAsync();
            offlineGrid.Controls.Add(offlineTextStack, 0, 0);
            offlineGrid.Controls.Add(_retryButton, 1, 0);
            _offlineBanner.Controls.Add(offlineGrid);

            // 2. Signed-out banner
            _signedOutBanner = CreateBannerPanel(UiTheme.BrandSoft, UiTheme.Brand);
            _signedOutBanner.Visible = false;
            var signedOutGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = UiTheme.BrandSoft
            };
            signedOutGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            signedOutGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var soTextStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.BrandSoft
            };
            _signedOutTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                UseMnemonic = false
            };
            _signedOutDescLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(410, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.BrandDark,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            soTextStack.Controls.Add(_signedOutTitleLabel, 0, 0);
            soTextStack.Controls.Add(_signedOutDescLabel, 0, 1);
            _signInButton = new Button
            {
                AutoSize = true,
                Height = 30,
                Margin = new Padding(8, 2, 0, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_signInButton);
            _signInButton.Click += SignInButton_Click;
            signedOutGrid.Controls.Add(soTextStack, 0, 0);
            signedOutGrid.Controls.Add(_signInButton, 1, 0);
            _signedOutBanner.Controls.Add(signedOutGrid);

            // 3. Account strip
            _accountStrip = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10, 8, 10, 8),
                Margin = new Padding(0, 0, 0, 8)
            };
            var accGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = UiTheme.SurfaceAlt
            };
            accGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            accGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var accLeft = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.SurfaceAlt
            };
            _accountPrimaryLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _accountMetaLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            accLeft.Controls.Add(_accountPrimaryLabel, 0, 0);
            accLeft.Controls.Add(_accountMetaLabel, 0, 1);

            var accButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.SurfaceAlt,
                Margin = Padding.Empty,
                Padding = new Padding(6, 2, 0, 0)
            };
            _refreshButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = new Padding(0, 0, 6, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_refreshButton);
            _refreshButton.Click += (s, e) => LoadCatalogAsync();

            _switchAccountButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_switchAccountButton);
            _switchAccountButton.Click += SwitchAccountButton_Click;

            accButtons.Controls.Add(_refreshButton);
            accButtons.Controls.Add(_switchAccountButton);
            accGrid.Controls.Add(accLeft, 0, 0);
            accGrid.Controls.Add(accButtons, 1, 0);
            _accountStrip.Controls.Add(accGrid);

            // 4. Mode toggle
            var modeBox = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 5, 8, 5),
                Margin = new Padding(0, 0, 0, 8)
            };
            var modeFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = UiTheme.SurfaceAlt,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _modeCloudRadio = new RadioButton
            {
                AutoSize = true,
                Checked = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                Margin = new Padding(2, 2, 16, 2),
                UseMnemonic = false
            };
            _modeManualRadio = new RadioButton
            {
                AutoSize = true,
                Checked = false,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(2, 2, 2, 2),
                UseMnemonic = false
            };
            _modeCloudRadio.CheckedChanged += ModeRadio_CheckedChanged;
            _modeManualRadio.CheckedChanged += ModeRadio_CheckedChanged;
            modeFlow.Controls.Add(_modeCloudRadio);
            modeFlow.Controls.Add(_modeManualRadio);
            modeBox.Controls.Add(modeFlow);

            // 5. Picker section (Search -> Project -> Building stacked vertically)
            _pickerPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = UiTheme.Surface
            };
            ((TableLayoutPanel)_pickerPanel).ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var searchHeaderGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 3)
            };
            searchHeaderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchHeaderGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _searchCountLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                UseMnemonic = false
            };
            searchHeaderGrid.Controls.Add(_searchLabel, 0, 0);
            searchHeaderGrid.Controls.Add(_searchCountLabel, 1, 0);

            var searchInputGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 30,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 8)
            };
            searchInputGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchInputGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _searchBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Height = 28,
                Margin = new Padding(0, 1, 4, 1)
            };
            UiTheme.StyleInput(_searchBox);
            _searchBox.TextChanged += (s, e) => ApplyFilterAndRefreshCombos();
            _clearSearchButton = new Button
            {
                Text = "✕",
                Width = 28,
                Height = 28,
                Visible = false,
                Margin = Padding.Empty,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_clearSearchButton);
            _clearSearchButton.Click += (s, e) => _searchBox.Text = string.Empty;
            searchInputGrid.Controls.Add(_searchBox, 0, 0);
            searchInputGrid.Controls.Add(_clearSearchButton, 1, 0);

            _projectLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 3),
                UseMnemonic = false
            };
            _projectCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Height = 30,
                Margin = new Padding(0, 0, 0, 8)
            };
            UiTheme.StyleInput(_projectCombo);
            _projectCombo.SelectedIndexChanged += ProjectCombo_SelectedIndexChanged;

            _buildingLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 3),
                UseMnemonic = false
            };
            _buildingCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Height = 30,
                Margin = new Padding(0, 0, 0, 8)
            };
            UiTheme.StyleInput(_buildingCombo);
            _buildingCombo.SelectedIndexChanged += BuildingCombo_SelectedIndexChanged;

            // Empty projects card
            _emptyPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.RowAlternate,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(12),
                Margin = new Padding(0, 2, 0, 8),
                Visible = false
            };
            var emptyStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.RowAlternate
            };
            _emptyTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _emptyDescLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 4, 0, 8),
                UseMnemonic = false
            };
            _emptyManualButton = new Button
            {
                AutoSize = true,
                Height = 28,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_emptyManualButton);
            _emptyManualButton.Click += (s, e) => _modeManualRadio.Checked = true;
            emptyStack.Controls.Add(_emptyTitleLabel, 0, 0);
            emptyStack.Controls.Add(_emptyDescLabel, 0, 1);
            emptyStack.Controls.Add(_emptyManualButton, 0, 2);
            _emptyPanel.Controls.Add(emptyStack);

            // Target Summary Card
            _summaryCard = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10, 8, 10, 8),
                Margin = new Padding(0, 0, 0, 8)
            };
            var sumOuter = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.SurfaceAlt
            };
            sumOuter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var sumHead = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 6),
                BackColor = UiTheme.SurfaceAlt
            };
            sumHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            sumHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _summaryTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _rolePill = new PillLabel
            {
                Margin = Padding.Empty
            };
            sumHead.Controls.Add(_summaryTitleLabel, 0, 0);
            sumHead.Controls.Add(_rolePill, 1, 0);

            var sumGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                BackColor = UiTheme.SurfaceAlt
            };
            sumGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            sumGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            var sumProjK = CreateCaptionLabel(Loc.Get("CloudPicker.SummaryProject"));
            var sumBldK = CreateCaptionLabel(Loc.Get("CloudPicker.SummaryBuilding"));
            var sumCoordK = CreateCaptionLabel(Loc.Get("CloudPicker.SummaryCoord"));
            var sumStatsK = CreateCaptionLabel(Loc.Get("CloudPicker.SummaryStats"));

            _sumProjectValueLabel = CreateValueLabel();
            _sumBuildingValueLabel = CreateValueLabel();
            _sumCoordPill = new PillLabel
            {
                Margin = new Padding(0, 2, 0, 4)
            };
            _sumStatsValueLabel = CreateValueLabel();

            sumGrid.Controls.Add(sumProjK, 0, 0);
            sumGrid.Controls.Add(sumBldK, 1, 0);
            sumGrid.Controls.Add(_sumProjectValueLabel, 0, 1);
            sumGrid.Controls.Add(_sumBuildingValueLabel, 1, 1);
            sumGrid.Controls.Add(sumCoordK, 0, 2);
            sumGrid.Controls.Add(sumStatsK, 1, 2);
            sumGrid.Controls.Add(_sumCoordPill, 0, 3);
            sumGrid.Controls.Add(_sumStatsValueLabel, 1, 3);

            sumOuter.Controls.Add(sumHead, 0, 0);
            sumOuter.Controls.Add(sumGrid, 0, 1);
            _summaryCard.Controls.Add(sumOuter);

            // Viewer Pull-Only banner
            _viewerBanner = CreateBannerPanel(UiTheme.InfoSoft, UiTheme.Info);
            _viewerBanner.Visible = false;
            var viewerStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.InfoSoft
            };
            _viewerTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Info,
                UseMnemonic = false
            };
            _viewerDescLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(540, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Info,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            viewerStack.Controls.Add(_viewerTitleLabel, 0, 0);
            viewerStack.Controls.Add(_viewerDescLabel, 0, 1);
            _viewerBanner.Controls.Add(viewerStack);

            // Switch Building Warning banner
            _switchWarnBanner = CreateBannerPanel(UiTheme.WarnSoft, UiTheme.Warn);
            _switchWarnBanner.Visible = false;
            var warnStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.WarnSoft
            };
            _switchWarnTitleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                UseMnemonic = false
            };
            _switchWarnDescLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(540, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Warn,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            warnStack.Controls.Add(_switchWarnTitleLabel, 0, 0);
            warnStack.Controls.Add(_switchWarnDescLabel, 0, 1);
            _switchWarnBanner.Controls.Add(warnStack);

            var pickerLayout = (TableLayoutPanel)_pickerPanel;
            pickerLayout.Controls.Add(searchHeaderGrid, 0, 0);
            pickerLayout.Controls.Add(searchInputGrid, 0, 1);
            pickerLayout.Controls.Add(_projectLabel, 0, 2);
            pickerLayout.Controls.Add(_projectCombo, 0, 3);
            pickerLayout.Controls.Add(_buildingLabel, 0, 4);
            pickerLayout.Controls.Add(_buildingCombo, 0, 5);
            pickerLayout.Controls.Add(_emptyPanel, 0, 6);
            pickerLayout.Controls.Add(_summaryCard, 0, 7);
            pickerLayout.Controls.Add(_viewerBanner, 0, 8);
            pickerLayout.Controls.Add(_switchWarnBanner, 0, 9);

            _coordinateWarning = CreateBannerPanel(UiTheme.WarnSoft, UiTheme.Warn);
            _coordinateWarningLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                MaximumSize = new Size(540, 0),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                UseMnemonic = false
            };
            _coordinateWarning.Controls.Add(_coordinateWarningLabel);
            _coordinateWarning.Visible = false;
            pickerLayout.RowCount = 11;
            pickerLayout.Controls.Add(_coordinateWarning, 0, 10);

            // 6. Manual bimcloud:// panel
            _manualPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                Visible = false,
                BackColor = UiTheme.Surface
            };
            ((TableLayoutPanel)_manualPanel).ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _manualCaptionLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 4),
                UseMnemonic = false
            };
            _manualCodeBox = new TextBox
            {
                Dock = DockStyle.Top,
                Multiline = true,
                Height = 68,
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 0, 0, 6)
            };
            UiTheme.StyleInput(_manualCodeBox);
            _manualCodeBox.TextChanged += (s, e) => UpdateManualValidation();
            _manualValidationLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(540, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 0, 0, 8),
                UseMnemonic = false
            };
            ((TableLayoutPanel)_manualPanel).Controls.Add(_manualCaptionLabel, 0, 0);
            ((TableLayoutPanel)_manualPanel).Controls.Add(_manualCodeBox, 0, 1);
            ((TableLayoutPanel)_manualPanel).Controls.Add(_manualValidationLabel, 0, 2);

            // 7. Auto-sync checkbox
            _autoSyncCheck = new CheckBox
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Checked = existingBinding?.AutoSyncEnabled ?? true,
                Margin = new Padding(0, 2, 0, 4),
                UseMnemonic = false
            };

            root.Controls.Add(_offlineBanner, 0, 0);
            root.Controls.Add(_signedOutBanner, 0, 1);
            _clientUpdateNotice = new CloudClientUpdateNotice();
            root.Controls.Add(_clientUpdateNotice, 0, 2);
            root.Controls.Add(_accountStrip, 0, 3);
            root.Controls.Add(modeBox, 0, 4);
            root.Controls.Add(_pickerPanel, 0, 5);
            root.Controls.Add(_manualPanel, 0, 6);
            root.Controls.Add(_autoSyncCheck, 0, 7);

            Controls.Add(root);

            DesktopAuthService.SessionChanged += DesktopAuthService_SessionChanged;
            ApplyLocalizedTexts();
            SyncFromBinding(_existingBinding);
        }

        public bool AutoSyncEnabled
        {
            get => _autoSyncCheck.Checked;
            set => _autoSyncCheck.Checked = value;
        }

        public bool CanConnect
        {
            get
            {
                if (_modeManualRadio.Checked)
                {
                    return CloudSyncBinding.TryParseConnectionCode(
                        _manualCodeBox.Text,
                        out _,
                        out _,
                        out _,
                        out _);
                }

                return DesktopAuthService.TryGetActiveSession(out _)
                    && !_isLoading
                    && GetSelectedProject() != null
                    && GetSelectedBuilding() != null;
            }
        }

        public bool IsSwitchingTarget { get; private set; }
        public string SwitchFromDisplay { get; private set; } = string.Empty;
        public string SwitchToDisplay { get; private set; } = string.Empty;
        public bool IsPullOnlySelection { get; private set; }

        public void SyncFromBinding(CloudSyncBinding binding)
        {
            if (binding == null && _existingBinding != null) ApplyClientHandshake(null);
            _existingBinding = binding?.Clone();
            _autoSyncCheck.Checked = binding?.AutoSyncEnabled ?? true;
            if (binding != null && binding.UsesPairingToken)
            {
                _manualCodeBox.Text = binding.BuildConnectionCode();
            }
            else if (binding == null)
            {
                _manualCodeBox.Text = string.Empty;
            }

            if (binding != null && !binding.UsesPairingToken)
            {
                _modeCloudRadio.Checked = true;
            }
            else if (binding != null && binding.UsesPairingToken && !DesktopAuthService.TryGetActiveSession(out _))
            {
                _modeManualRadio.Checked = true;
            }

            UpdateVisualState();
        }

        public void ApplyLocalizedTexts()
        {
            _clientUpdateNotice.ApplyLocalizedTexts();
            _offlineTitleLabel.Text = Loc.Get("CloudPicker.OfflineTitle");
            _retryButton.Text = "↻ " + Loc.Get("CloudPicker.Retry");
            _signedOutTitleLabel.Text = Loc.Get("CloudPicker.NotSignedInTitle");
            _signedOutDescLabel.Text = Loc.Get("CloudPicker.NotSignedInDesc");
            _signInButton.Text = Loc.Get("CloudPicker.SignInNow");
            _refreshButton.Text = "↻ " + Loc.Get("CloudPicker.AccountRefresh");
            _switchAccountButton.Text = Loc.Get("CloudPicker.SwitchAccount");

            _modeCloudRadio.Text = Loc.Get("CloudPicker.ModeCloud");
            _modeManualRadio.Text = Loc.Get("CloudPicker.ModeManual");

            _searchLabel.Text = Loc.Get("CloudPicker.SearchLabel");
            _projectLabel.Text = Loc.Get("CloudPicker.ProjectLabel");
            _buildingLabel.Text = Loc.Get("CloudPicker.BuildingLabel");

            _emptyTitleLabel.Text = Loc.Get("CloudPicker.EmptyTitle");
            _emptyDescLabel.Text = Loc.Get("CloudPicker.EmptyDesc");
            _emptyManualButton.Text = Loc.Get("CloudPicker.SwitchToManualButton");

            _summaryTitleLabel.Text = Loc.Get("CloudPicker.SummaryTitle");
            _viewerTitleLabel.Text = Loc.Get("CloudPicker.ViewerBannerTitle");
            _viewerDescLabel.Text = Loc.Get("CloudPicker.ViewerBannerDesc");

            _manualCaptionLabel.Text = Loc.Get("CloudSync.CodeLabel");
            _autoSyncCheck.Text = string.Equals(_hostAppName, "Revit", StringComparison.OrdinalIgnoreCase)
                ? Loc.Get("Revit.CloudAutoSyncCheck")
                : Loc.Get("CloudSync.AutoSyncCheck");

            UpdateManualValidation();
            UpdateVisualState();
            if (_activeToolTip != null)
            {
                ApplyToolTips(_activeToolTip);
            }
        }

        public void ApplyToolTips(ToolTip tip)
        {
            if (tip == null)
            {
                return;
            }

            _activeToolTip = tip;
            _clientUpdateNotice.ApplyToolTips(tip);
            tip.SetToolTip(_retryButton, Loc.Get("Tip.CloudPicker.Retry"));
            tip.SetToolTip(_signInButton, Loc.Get("Tip.CloudPicker.SignIn"));
            tip.SetToolTip(_refreshButton, Loc.Get("Tip.CloudPicker.Refresh"));
            tip.SetToolTip(_switchAccountButton, Loc.Get("Tip.CloudPicker.SwitchAccount"));
            tip.SetToolTip(_modeCloudRadio, Loc.Get("Tip.CloudPicker.ModeCloud"));
            tip.SetToolTip(_modeManualRadio, Loc.Get("Tip.CloudPicker.ModeManual"));
            tip.SetToolTip(_searchBox, Loc.Get("Tip.CloudPicker.Search"));
            tip.SetToolTip(_projectCombo, Loc.Get("Tip.CloudPicker.Project"));
            tip.SetToolTip(_buildingCombo, Loc.Get("Tip.CloudPicker.Building"));
            tip.SetToolTip(_coordinateWarningLabel, Loc.Get("Tip.CloudPicker.CoordinateMismatch"));
            tip.SetToolTip(_manualCodeBox, Loc.Get("Tip.CloudPicker.ManualCode"));
            tip.SetToolTip(_autoSyncCheck, Loc.Get("Tip.CloudSync.AutoSync"));
        }

        internal void ApplyClientHandshake(CloudPingResponseDto ping)
        {
            _handshakeGeneration++;
            _clientUpdateNotice.ApplyPing(ping);
        }

        private async Task RefreshBoundClientHandshakeAsync()
        {
            var binding = _existingBinding;
            var generation = ++_handshakeGeneration;
            if (binding?.IsConfigured != true) return;
            try
            {
                var ping = await Task.Run(() => CloudSyncClient.Ping(binding.ApiBaseUrl, binding.ProjectId, binding.BuildingId, binding.Token));
                if (generation == _handshakeGeneration && !IsDisposed && !Disposing && ping.Ok)
                    ApplyClientHandshake(ping);
            }
            catch { /* A disconnected portal does not change the existing catalog or binding. */ }
        }

        public void LoadCatalogAsync()
        {
            if (IsDisposed || Disposing)
            {
                return;
            }
            _ = RefreshBoundClientHandshakeAsync();

            if (!DesktopAuthService.TryGetActiveSession(out var session) || session == null)
            {
                _catalogProjects.Clear();
                _isLoading = false;
                _isOffline = false;
                _offlineError = string.Empty;
                UpdateVisualState();
                return;
            }

            var portalUrl = !string.IsNullOrWhiteSpace(session.PortalBaseUrl)
                ? session.PortalBaseUrl
                : DesktopAuthService.ResolveDefaultPortalUrl();

            if (string.IsNullOrWhiteSpace(portalUrl))
            {
                _catalogProjects.Clear();
                _isLoading = false;
                _isOffline = true;
                _offlineError = Loc.Get("Auth.UrlRequired");
                UpdateVisualState();
                return;
            }

            _isLoading = true;
            _isOffline = false;
            _offlineError = string.Empty;
            UpdateVisualState();

            Task.Run(() => CloudSyncClient.FetchCatalog(portalUrl)).ContinueWith(t =>
            {
                Action apply = () =>
                {
                    if (IsDisposed || Disposing)
                    {
                        return;
                    }

                    _isLoading = false;
                    if (t.IsFaulted)
                    {
                        _isOffline = true;
                        _offlineError = t.Exception?.GetBaseException().Message ?? "Cloud server error.";
                        UpdateVisualState();
                        return;
                    }

                    var res = t.Result;
                    if (res == null || !res.Ok)
                    {
                        _isOffline = true;
                        _offlineError = res?.Error ?? "Could not reach BIM Portal.";
                        UpdateVisualState();
                        return;
                    }

                    _isOffline = false;
                    _offlineError = string.Empty;
                    _catalogProjects.Clear();
                    if (res.Projects != null)
                    {
                        _catalogProjects.AddRange(res.Projects.Where(p => p != null));
                    }

                    ApplyFilterAndRefreshCombos();
                };

                if (!IsHandleCreated)
                {
                    return;
                }

                try
                {
                    BeginInvoke(apply);
                }
                catch
                {
                }
            });
        }

        public bool TryBuildSelectedTarget(out CloudPickerTarget target, out string error)
        {
            target = null;
            error = string.Empty;

            if (_modeManualRadio.Checked)
            {
                if (!CloudSyncBinding.TryParseConnectionCode(
                    _manualCodeBox.Text,
                    out var apiBaseUrl,
                    out var projectId,
                    out var buildingId,
                    out var token))
                {
                    error = Loc.Get("CloudSync.CodeInvalid");
                    return false;
                }

                target = new CloudPickerTarget
                {
                    ApiBaseUrl = apiBaseUrl,
                    ProjectId = projectId,
                    BuildingId = buildingId,
                    Token = token,
                    AutoSyncEnabled = _autoSyncCheck.Checked,
                    IsManualCode = true
                };
                return true;
            }

            if (!DesktopAuthService.TryGetActiveSession(out var session) || session == null)
            {
                error = Loc.Get("CloudPicker.NotSignedInTitle");
                return false;
            }

            var proj = GetSelectedProject();
            var bld = GetSelectedBuilding();
            var coordinateMismatch = CloudSyncCoordinator.HasCoordinateModeMismatch(_hostCoordinateMode, bld?.CoordinateMode);
            _coordinateWarning.Visible = coordinateMismatch;
            if (coordinateMismatch)
                _coordinateWarningLabel.Text = Loc.Format("CloudPicker.CoordinateMismatch", _hostCoordinateMode, bld.CoordinateMode);

            if (proj == null || bld == null)
            {
                error = Loc.Get("CloudPicker.SummaryEmpty");
                return false;
            }

            var portalUrl = !string.IsNullOrWhiteSpace(session.PortalBaseUrl)
                ? CloudSyncBinding.NormalizeApiBaseUrl(session.PortalBaseUrl)
                : CloudSyncBinding.NormalizeApiBaseUrl(DesktopAuthService.ResolveDefaultPortalUrl());
            if (string.IsNullOrWhiteSpace(portalUrl))
            {
                error = Loc.Get("Auth.UrlRequired");
                return false;
            }

            var pCode = (proj.ProjectCode ?? string.Empty).Trim();
            var bCode = (bld.BuildingCode ?? string.Empty).Trim();
            var label = !string.IsNullOrEmpty(pCode) && !string.IsNullOrEmpty(bCode)
                ? pCode + " / " + bCode
                : (!string.IsNullOrEmpty(bCode) ? bCode : bld.BuildingName);

            target = new CloudPickerTarget
            {
                ApiBaseUrl = portalUrl,
                ProjectId = proj.Id,
                BuildingId = bld.Id,
                ProjectCode = proj.ProjectCode ?? string.Empty,
                ProjectName = proj.ProjectName ?? string.Empty,
                BuildingCode = bld.BuildingCode ?? string.Empty,
                BuildingName = bld.BuildingName ?? string.Empty,
                CoordinateMode = string.IsNullOrWhiteSpace(bld.CoordinateMode) ? "Shared" : bld.CoordinateMode,
                EffectiveRole = proj.EffectiveRole ?? string.Empty,
                Label = label ?? string.Empty,
                Token = string.Empty,
                AutoSyncEnabled = _autoSyncCheck.Checked,
                IsManualCode = false
            };
            return true;
        }

        private void DesktopAuthService_SessionChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        LoadCatalogAsync();
                    }
                }));
            }
            catch
            {
            }
        }

        private void SignInButton_Click(object sender, EventArgs e)
        {
            var portalUrl = DesktopAuthService.ResolveDefaultPortalUrl();
            using (var dlg = new DesktopSignInForm(_hostAppName, portalUrl))
            {
                dlg.ShowDialog(FindForm());
            }

            LoadCatalogAsync();
        }

        private void SwitchAccountButton_Click(object sender, EventArgs e)
        {
            var portalUrl = DesktopAuthService.ResolveDefaultPortalUrl();
            DesktopAuthService.SignOut();
            using (var dlg = new DesktopSignInForm(_hostAppName, portalUrl))
            {
                dlg.ShowDialog(FindForm());
            }

            LoadCatalogAsync();
        }

        private void ModeRadio_CheckedChanged(object sender, EventArgs e)
        {
            var isManual = _modeManualRadio.Checked;
            _pickerPanel.Visible = !isManual;
            _manualPanel.Visible = isManual;

            _modeCloudRadio.Font = isManual ? UiTheme.SmallFont : UiTheme.SmallBoldFont;
            _modeCloudRadio.ForeColor = isManual ? UiTheme.Ink2 : UiTheme.BrandDark;
            _modeManualRadio.Font = isManual ? UiTheme.SmallBoldFont : UiTheme.SmallFont;
            _modeManualRadio.ForeColor = isManual ? UiTheme.BrandDark : UiTheme.Ink2;

            SelectionStateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ProjectCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressSelectionEvents)
            {
                return;
            }

            PopulateBuildingCombo(GetSelectedProject(), _existingBinding?.BuildingId);
            UpdateTargetSummaryAndWarnings();
            SelectionStateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void BuildingCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressSelectionEvents)
            {
                return;
            }

            UpdateTargetSummaryAndWarnings();
            SelectionStateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ApplyFilterAndRefreshCombos()
        {
            var query = (_searchBox.Text ?? string.Empty).Trim();
            _clearSearchButton.Visible = query.Length > 0;

            var filtered = _catalogProjects.Where(p =>
            {
                if (string.IsNullOrEmpty(query))
                {
                    return true;
                }

                if ((p.ProjectCode ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || (p.ProjectName ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                return p.Buildings != null && p.Buildings.Any(b =>
                    (b.BuildingCode ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || (b.BuildingName ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }).ToList();

            _searchCountLabel.Text = Loc.Format("CloudPicker.SearchCount", filtered.Count, _catalogProjects.Count);

            var currentSelectedProjId = GetSelectedProject()?.Id ?? _existingBinding?.ProjectId;
            var currentSelectedBldId = GetSelectedBuilding()?.Id ?? _existingBinding?.BuildingId;

            _suppressSelectionEvents = true;
            try
            {
                _projectCombo.Items.Clear();
                foreach (var proj in filtered)
                {
                    _projectCombo.Items.Add(new ProjectChoiceItem { Project = proj });
                }

                var matchIdx = -1;
                if (!string.IsNullOrWhiteSpace(currentSelectedProjId))
                {
                    matchIdx = filtered.FindIndex(p => string.Equals(p.Id, currentSelectedProjId, StringComparison.Ordinal));
                }

                if (matchIdx >= 0)
                {
                    _projectCombo.SelectedIndex = matchIdx;
                }
                else if (_projectCombo.Items.Count > 0)
                {
                    _projectCombo.SelectedIndex = 0;
                }

                PopulateBuildingCombo(GetSelectedProject(), currentSelectedBldId);
            }
            finally
            {
                _suppressSelectionEvents = false;
            }

            UpdateVisualState();
        }

        private void PopulateBuildingCombo(CloudCatalogProjectDto project, string preferredBuildingId)
        {
            _suppressSelectionEvents = true;
            try
            {
                _buildingCombo.Items.Clear();
                if (project?.Buildings == null || project.Buildings.Count == 0)
                {
                    _buildingCombo.Enabled = false;
                    return;
                }

                foreach (var bld in project.Buildings)
                {
                    if (bld != null)
                    {
                        _buildingCombo.Items.Add(new BuildingChoiceItem { Building = bld });
                    }
                }

                var matchIdx = -1;
                if (!string.IsNullOrWhiteSpace(preferredBuildingId))
                {
                    matchIdx = project.Buildings.FindIndex(b => b != null && string.Equals(b.Id, preferredBuildingId, StringComparison.Ordinal));
                }

                if (matchIdx >= 0 && matchIdx < _buildingCombo.Items.Count)
                {
                    _buildingCombo.SelectedIndex = matchIdx;
                }
                else if (_buildingCombo.Items.Count > 0)
                {
                    _buildingCombo.SelectedIndex = 0;
                }

                _buildingCombo.Enabled = _buildingCombo.Items.Count > 0;
            }
            finally
            {
                _suppressSelectionEvents = false;
            }
        }

        private void UpdateVisualState()
        {
            var isSignedIn = DesktopAuthService.TryGetActiveSession(out var session) && session != null;

            _offlineBanner.Visible = isSignedIn && _isOffline;
            if (_offlineBanner.Visible)
            {
                _offlineDescLabel.Text = string.IsNullOrWhiteSpace(_offlineError)
                    ? Loc.Get("CloudPicker.OfflineTitle")
                    : _offlineError;
            }

            _signedOutBanner.Visible = !isSignedIn;
            _accountStrip.Visible = isSignedIn;

            if (isSignedIn)
            {
                var disp = !string.IsNullOrWhiteSpace(session.DisplayName) ? session.DisplayName : session.Email;
                _accountPrimaryLabel.Text = "● " + disp + (string.IsNullOrWhiteSpace(session.Email) ? string.Empty : " (" + session.Email + ")");
                var portal = string.IsNullOrWhiteSpace(session.PortalBaseUrl)
                    ? DesktopAuthService.ResolveDefaultPortalUrl()
                    : session.PortalBaseUrl;
                var countText = _isLoading
                    ? Loc.Get("CloudPicker.LoadingCatalog")
                    : Loc.Format("CloudPicker.ProjectsCountFormat", _catalogProjects.Count);
                _accountMetaLabel.Text = (portal ?? string.Empty) + " · " + countText;
                _refreshButton.Enabled = !_isLoading;
            }

            var hasCatalog = isSignedIn && _catalogProjects.Count > 0;
            _searchBox.Enabled = hasCatalog && !_isLoading;
            _projectCombo.Enabled = hasCatalog && _projectCombo.Items.Count > 0 && !_isLoading;
            _buildingCombo.Enabled = hasCatalog && _buildingCombo.Items.Count > 0 && !_isLoading;

            _emptyPanel.Visible = isSignedIn && !_isLoading && !_isOffline && _catalogProjects.Count == 0;
            _summaryCard.Visible = isSignedIn && _catalogProjects.Count > 0;

            UpdateTargetSummaryAndWarnings();
            SelectionStateChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool ConfirmCoordinateMode(IWin32Window owner, string title, string targetMode)
        {
            return !CloudSyncCoordinator.HasCoordinateModeMismatch(_hostCoordinateMode, targetMode)
                || MessageBox.Show(owner,
                    Loc.Format("CloudPicker.CoordinateMismatchConfirm", _hostCoordinateMode, targetMode),
                    title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void UpdateTargetSummaryAndWarnings()
        {
            IsSwitchingTarget = false;
            SwitchFromDisplay = string.Empty;
            SwitchToDisplay = string.Empty;
            IsPullOnlySelection = false;

            var proj = GetSelectedProject();
            var bld = GetSelectedBuilding();
            var coordinateMismatch = CloudSyncCoordinator.HasCoordinateModeMismatch(_hostCoordinateMode, bld?.CoordinateMode);
            _coordinateWarning.Visible = coordinateMismatch;
            if (coordinateMismatch)
                _coordinateWarningLabel.Text = Loc.Format("CloudPicker.CoordinateMismatch", _hostCoordinateMode, bld.CoordinateMode);

            if (proj == null || bld == null)
            {
                _sumProjectValueLabel.Text = Loc.Get("CloudPicker.SummaryEmpty");
                _sumBuildingValueLabel.Text = "—";
                _sumStatsValueLabel.Text = "—";
                _sumCoordPill.Visible = false;
                _rolePill.Visible = false;
                _viewerBanner.Visible = false;
                _switchWarnBanner.Visible = false;
                return;
            }

            var pCode = (proj.ProjectCode ?? string.Empty).Trim();
            var pName = (proj.ProjectName ?? string.Empty).Trim();
            _sumProjectValueLabel.Text = !string.IsNullOrEmpty(pCode) ? (pCode + " · " + pName) : pName;

            var bCode = (bld.BuildingCode ?? string.Empty).Trim();
            var bName = (bld.BuildingName ?? string.Empty).Trim();
            _sumBuildingValueLabel.Text = !string.IsNullOrEmpty(bCode) ? (bCode + " · " + bName) : bName;

            var coordText = string.Equals(bld.CoordinateMode, "ProjectInternal", StringComparison.OrdinalIgnoreCase)
                ? "Project Internal"
                : "Shared Coordinates";
            _sumCoordPill.SetPill(
                coordText,
                string.Equals(bld.CoordinateMode, "ProjectInternal", StringComparison.OrdinalIgnoreCase) ? UiTheme.Warn : UiTheme.Info,
                string.Equals(bld.CoordinateMode, "ProjectInternal", StringComparison.OrdinalIgnoreCase) ? UiTheme.WarnSoft : UiTheme.InfoSoft);

            var lastSyncDisplay = FormatShortLastSync(bld.LastSyncAtUtc);
            _sumStatsValueLabel.Text = Loc.Format("CloudPicker.StatsFormat", bld.IssueCount, bld.ModelCount, lastSyncDisplay);

            var role = (proj.EffectiveRole ?? string.Empty).Trim();
            IsPullOnlySelection = string.Equals(role, "Watcher", StringComparison.OrdinalIgnoreCase);

            string roleText;
            if (string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
                roleText = Loc.Get("CloudPicker.RoleSuperAdmin");
            else if (string.Equals(role, "TeamAdmin", StringComparison.OrdinalIgnoreCase))
                roleText = Loc.Get("CloudPicker.RoleTeamAdmin");
            else if (IsPullOnlySelection)
                roleText = Loc.Get("CloudPicker.RoleWatcher");
            else
                roleText = Loc.Get("CloudPicker.RoleAssignee");

            _rolePill.SetPill(
                roleText,
                IsPullOnlySelection ? UiTheme.Info : UiTheme.Success,
                IsPullOnlySelection ? UiTheme.InfoSoft : UiTheme.SuccessSoft);

            _viewerBanner.Visible = IsPullOnlySelection;

            if (_existingBinding != null
                && _existingBinding.IsConfigured
                && (!string.Equals(_existingBinding.ProjectId, proj.Id, StringComparison.Ordinal)
                    || !string.Equals(_existingBinding.BuildingId, bld.Id, StringComparison.Ordinal)))
            {
                IsSwitchingTarget = true;
                SwitchFromDisplay = _existingBinding.ShortTargetTag;
                SwitchToDisplay = (!string.IsNullOrEmpty(pCode) && !string.IsNullOrEmpty(bCode))
                    ? (pCode + "/" + bCode)
                    : bld.Id;
                _switchWarnTitleLabel.Text = Loc.Format("CloudPicker.SwitchWarningTitle", SwitchFromDisplay, SwitchToDisplay);
                _switchWarnDescLabel.Text = Loc.Format("CloudPicker.SwitchWarningDesc", SwitchFromDisplay);
                _switchWarnBanner.Visible = true;
            }
            else
            {
                _switchWarnBanner.Visible = false;
            }
        }

        private void UpdateManualValidation()
        {
            var raw = (_manualCodeBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw))
            {
                _manualValidationLabel.ForeColor = UiTheme.Ink3;
                _manualValidationLabel.Text = Loc.Get("CloudPicker.ManualInvalid");
            }
            else if (CloudSyncBinding.TryParseConnectionCode(raw, out var ep, out var pId, out var bId, out _))
            {
                _manualValidationLabel.ForeColor = UiTheme.Success;
                _manualValidationLabel.Text = Loc.Format("CloudPicker.ManualValid", ep, pId, bId);
            }
            else
            {
                _manualValidationLabel.ForeColor = UiTheme.Danger;
                _manualValidationLabel.Text = Loc.Get("CloudPicker.ManualInvalid");
            }

            SelectionStateChanged?.Invoke(this, EventArgs.Empty);
        }

        private CloudCatalogProjectDto GetSelectedProject()
        {
            return (_projectCombo.SelectedItem as ProjectChoiceItem)?.Project;
        }

        private CloudCatalogBuildingDto GetSelectedBuilding()
        {
            return (_buildingCombo.SelectedItem as BuildingChoiceItem)?.Building;
        }

        private static string FormatShortLastSync(string utcIso)
        {
            if (string.IsNullOrWhiteSpace(utcIso))
            {
                return Loc.Get("CloudPicker.NeverSynced");
            }

            if (DateTime.TryParse(
                utcIso,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var dt))
            {
                return Loc.FormatLocalDateTime(dt);
            }

            return utcIso;
        }

        private static Panel CreateBannerPanel(Color backColor, Color borderColor)
        {
            var p = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = backColor,
                Padding = new Padding(10, 8, 10, 8),
                Margin = new Padding(0, 0, 0, 8)
            };
            p.Paint += (s, e) =>
            {
                using (var pen = new Pen(borderColor, 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, p.Width - 1), Math.Max(0, p.Height - 1));
                }
            };
            return p;
        }

        private static Label CreateCaptionLabel(string text)
        {
            return new Label
            {
                AutoSize = true,
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.Ink3,
                Text = (text ?? string.Empty).ToUpperInvariant(),
                Margin = new Padding(0, 0, 8, 1),
                UseMnemonic = false
            };
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoSize = true,
                MaximumSize = new Size(250, 0),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 8, 5),
                UseMnemonic = false
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DesktopAuthService.SessionChanged -= DesktopAuthService_SessionChanged;
            }

            base.Dispose(disposing);
        }
    }
}
