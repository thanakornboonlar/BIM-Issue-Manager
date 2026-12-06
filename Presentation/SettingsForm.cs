using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SettingsForm : Form
    {
        private static readonly double?[] DistanceOptionValues =
        {
            null,
            15.0,
            30.0,
            50.0,
            100.0
        };

        private AppLanguage _selectedLanguage;
        private DateCalendarMode _selectedDateMode;
        private bool _selectedShowUnsavedNwfReminder;
        private bool _selectedAutoSaveNwfEnabled;
        private NwfAutoSaveMode _selectedAutoSaveNwfMode;
        private bool _selectedAutoSaveEditorDraft;
        private string _selectedUserDisplayName;
        private string _selectedUserEmail;
        private string _selectedUserRole;
        private string _selectedUserDepartment;
        private string _selectedUserDisciplineCode;
        private string _selectedSideAColorHex;
        private string _selectedSideBColorHex;
        private ClashIsolateMode _selectedIsolateMode;
        private int _selectedDimPercent;
        private bool _selectedShowPushpins;
        private double? _selectedPushpinDistance;
        private PushpinShapeStyle _selectedPinShapeStyle;
        private PushpinSizePreset _selectedPinSizePreset;
        private PushpinLabelFormat _selectedPinLabelFormat;
        private bool _selectedPinShowCrosshair;
        private bool _selectedPinBillboard;
        private string _selectedPinStatusOpenHex;
        private string _selectedPinStatusInProgressHex;
        private string _selectedPinStatusInReviewHex;
        private string _selectedPinStatusPendingHex;
        private string _selectedPinStatusClosedHex;
        private bool _pinPreviewSelectedState = true;
        private IssueStatus _pinPreviewHeroStatus = IssueStatus.Open;
        private int _initialTabIndex;
        private bool _updatingLanguageSelection;
        private bool _updatingDisplayControls;
        private bool _updatingTeamControls;

        private TabControl _tabControl;
        private TabPage _generalTab;
        private TabPage _displayTab;
        private TabPage _pushpinsTab;
        private TabPage _teamTab;

        private Panel _englishCard;
        private Panel _thaiCard;
        private RadioButton _englishRadio;
        private RadioButton _thaiRadio;
        private RadioButton _gregorianRadio;
        private RadioButton _thaiBeRadio;
        private Label _headingLabel;
        private Label _subheadingLabel;
        private Label _langSectionLabel;
        private Label _dateSectionLabel;
        private Label _nwfSaveSectionLabel;
        private CheckBox _autoSaveEditorDraftCheckBox;
        private CheckBox _showLegacyOneDriveSyncCheckBox;
#if !BIM_REVIT_ADDIN
        private CheckBox _showUnsavedNwfReminderCheckBox;
        private CheckBox _autoSaveNwfEnabledCheckBox;
        private Label _autoSaveNwfDelayLabel;
        private ComboBox _autoSaveNwfModeComboBox;
        private Label _autoSaveNwfHintLabel;
#endif
        private Label _previewSectionLabel;
        private PillLabel _previewStatusPill;
        private PillLabel _previewPriorityPill;
        private Label _previewMetaLabel;

        private Label _clashSectionLabel;
        private Label _sideALabel;
        private Panel _sideASwatch;
        private Label _sideAHexLabel;
        private Button _sideAChooseButton;
        private Label _sideBLabel;
        private Panel _sideBSwatch;
        private Label _sideBHexLabel;
        private Button _sideBChooseButton;
        private Label _isolateModeLabel;
        private RadioButton _hideOthersRadio;
        private RadioButton _dimOthersRadio;
        private Label _dimTransparencyLabel;
        private NumericUpDown _dimTransparencyNumeric;
        private Label _clashPreviewSectionLabel;
        private Label _clashPreviewReadoutLabel;
        private Panel _clashPreviewCanvas;

        private Label _pinStyleSectionLabel;
        private Panel _shapeLollipopCard;
        private Panel _shapeTeardropCard;
        private Panel _shapeHexagonCard;
        private Panel _shapePillCard;
        private Label _shapeLollipopLabel;
        private Label _shapeTeardropLabel;
        private Label _shapeHexagonLabel;
        private Label _shapePillLabel;
        private Label _pinSizeCaptionLabel;
        private Button _pinSizeSButton;
        private Button _pinSizeMButton;
        private Button _pinSizeLButton;
        private Label _pinLabelFormatCaptionLabel;
        private ComboBox _pinLabelFormatComboBox;
        private CheckBox _pinCrosshairCheckBox;
        private CheckBox _pinBillboardCheckBox;

        private Label _pushpinsSectionLabel;
        private CheckBox _defaultShowPushpinsCheckBox;
        private Label _defaultDistanceLabel;
        private ComboBox _defaultDistanceComboBox;
        private Label _pinStatusColorsLabel;
        private Panel _pinOpenSwatch;
        private Panel _pinInProgressSwatch;
        private Panel _pinInReviewSwatch;
        private Panel _pinPendingSwatch;
        private Panel _pinClosedSwatch;

        private Label _pinLivePreviewSectionLabel;
        private Button _pinPreviewSelectedButton;
        private Button _pinPreviewNormalButton;
        private Panel _pinPreviewCanvas;
        private Label _pinPreviewHintLabel;

        private Label _noteLabel;
        private Button _resetDisplayButton;
        private Button _saveButton;
        private Button _cancelButton;

        private Label _selfSectionLabel;
        private Label _winUserLabel;
        private TextBox _winUserTextBox;
        private Label _teamDisplayNameLabel;
        private TextBox _teamDisplayNameTextBox;
        private Label _selfEmailLabel;
        private TextBox _selfEmailTextBox;
        private Label _selfRoleLabel;
        private ComboBox _selfRoleComboBox;
        private Label _selfDeptLabel;
        private TextBox _selfDeptTextBox;
        private Label _selfCodeLabel;
        private TextBox _selfCodeTextBox;
        private Label _teamDirectoryCaptionLabel;
        private Label _teamGovernanceHintLabel;
        private Label _cloudAccountStatusLabel;
        private Button _cloudAccountButton;
        private Button _manageTeamButton;
        private DataGridView _teamReadOnlyGrid;
        private IList<RoleDirectoryEntry> _cachedRolePresets = new List<RoleDirectoryEntry>();
        private readonly string _teamSyncFolder;
        private readonly ToolTip _toolTip = new ToolTip();

        public AppSettings ResultSettings { get; private set; }

        internal TabControl MainTabControlForTest => _tabControl;
        internal Button PinPreviewSelectedButtonForTest => _pinPreviewSelectedButton;
        internal Button PinPreviewNormalButtonForTest => _pinPreviewNormalButton;
        internal Button ManageTeamButtonForTest => _manageTeamButton;
        internal RadioButton GregorianRadioForTest => _gregorianRadio;
        internal RadioButton ThaiBeRadioForTest => _thaiBeRadio;
        internal TextBox WinUserTextBoxForTest => _winUserTextBox;
        internal CheckBox AutoSaveEditorDraftCheckBoxForTest => _autoSaveEditorDraftCheckBox;
#if !BIM_REVIT_ADDIN
        internal ComboBox AutoSaveNwfModeComboBoxForTest => _autoSaveNwfModeComboBox;
#endif

        public SettingsForm(int initialTabIndex = 0, string teamSyncFolder = null)
        {
            _initialTabIndex = initialTabIndex;
            _teamSyncFolder = teamSyncFolder;
            AppSettings current = Loc.GetCurrentSettings();
            _selectedLanguage = current.Language;
            _selectedDateMode = current.DateCalendarMode;
            _selectedShowUnsavedNwfReminder = current.ShowUnsavedNwfReminder;
            _selectedAutoSaveNwfEnabled = current.AutoSaveNwfEnabled;
            _selectedAutoSaveNwfMode = current.AutoSaveNwfMode;
            _selectedAutoSaveEditorDraft = current.AutoSaveEditorDraft;
            _selectedUserDisplayName = current.UserDisplayName ?? string.Empty;
            _selectedUserEmail = current.UserEmail ?? string.Empty;
            _selectedUserRole = current.UserRole ?? string.Empty;
            _selectedUserDepartment = current.UserDepartment ?? string.Empty;
            _selectedUserDisciplineCode = current.UserDisciplineCode ?? string.Empty;
            _selectedSideAColorHex = current.ClashSideAColorHex;
            _selectedSideBColorHex = current.ClashSideBColorHex;
            _selectedIsolateMode = current.DefaultClashIsolateMode;
            _selectedDimPercent = current.ClashDimTransparencyPercent;
            _selectedShowPushpins = current.DefaultShowPushpins;
            _selectedPushpinDistance = current.DefaultPushpinDistanceMeters;
            _selectedPinShapeStyle = current.PinShapeStyle;
            _selectedPinSizePreset = current.PinSizePreset;
            _selectedPinLabelFormat = current.PinLabelFormat;
            _selectedPinShowCrosshair = current.PinShowCrosshairReticle;
            _selectedPinBillboard = current.PinBillboardFaceCamera;
            _selectedPinStatusOpenHex = current.PinStatusOpenColorHex;
            _selectedPinStatusInProgressHex = current.PinStatusInProgressColorHex;
            _selectedPinStatusInReviewHex = current.PinStatusInReviewColorHex;
            _selectedPinStatusPendingHex = current.PinStatusPendingColorHex;
            _selectedPinStatusClosedHex = current.PinStatusClosedColorHex;

            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 760;
            Height = 716;
            DoubleBuffered = true;
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            BuildLayout();
            LoadTeamDirectoryTabData();
            SyncDisplayControlsFromState();
            UpdatePreviewAndLabels();

            if (_initialTabIndex >= 0 && _initialTabIndex < _tabControl.TabPages.Count)
            {
                _tabControl.SelectedIndex = _initialTabIndex;
            }
            UpdateResetButtonVisibilityAndText();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip?.Dispose();
            }

            base.Dispose(disposing);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 14, 16, 14),
                RowCount = 4
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

            // 0. Header
            var headerPanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 2
            };
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _headingLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _subheadingLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            headerPanel.Controls.Add(_headingLabel, 0, 0);
            headerPanel.Controls.Add(_subheadingLabel, 0, 1);

            // 1. TabControl
            _tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 6, 0, 4)
            };

            _generalTab = new TabPage { BackColor = UiTheme.Canvas, Padding = new Padding(8) };
            _displayTab = new TabPage { BackColor = UiTheme.Canvas, Padding = new Padding(8) };
            _pushpinsTab = new TabPage { BackColor = UiTheme.Canvas, Padding = new Padding(8) };
            _teamTab = new TabPage { BackColor = UiTheme.Canvas, Padding = new Padding(8) };

            BuildGeneralTab(_generalTab);
            BuildDisplayTab(_displayTab);
            BuildPushpinsTab(_pushpinsTab);
            BuildTeamTab(_teamTab);

            _tabControl.TabPages.Add(_generalTab);
            _tabControl.TabPages.Add(_displayTab);
            _tabControl.TabPages.Add(_pushpinsTab);
            _tabControl.TabPages.Add(_teamTab);
            _tabControl.SelectedIndexChanged += (sender, args) =>
            {
                UpdateResetButtonVisibilityAndText();
                _clashPreviewCanvas?.Invalidate();
                _pinPreviewCanvas?.Invalidate();
            };

            // 2. Note
            _noteLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(2, 4, 2, 0),
                TextAlign = ContentAlignment.TopLeft,
                UseMnemonic = false
            };

            // 3. Footer buttons
            var footerLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            footerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var leftButtonFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0),
                WrapContents = false
            };
            _resetDisplayButton = new Button
            {
                AutoSize = true,
                MinimumSize = new Size(130, 28),
                Visible = false
            };
            UiTheme.StyleActionButton(_resetDisplayButton);
            _resetDisplayButton.Click += (sender, args) =>
            {
                var defaults = new AppSettings();
                if (_tabControl != null && _tabControl.SelectedTab == _pushpinsTab)
                {
                    _selectedShowPushpins = defaults.DefaultShowPushpins;
                    _selectedPushpinDistance = defaults.DefaultPushpinDistanceMeters;
                    _selectedPinShapeStyle = defaults.PinShapeStyle;
                    _selectedPinSizePreset = defaults.PinSizePreset;
                    _selectedPinLabelFormat = defaults.PinLabelFormat;
                    _selectedPinShowCrosshair = defaults.PinShowCrosshairReticle;
                    _selectedPinBillboard = defaults.PinBillboardFaceCamera;
                    _selectedPinStatusOpenHex = defaults.PinStatusOpenColorHex;
                    _selectedPinStatusInProgressHex = defaults.PinStatusInProgressColorHex;
                    _selectedPinStatusInReviewHex = defaults.PinStatusInReviewColorHex;
                    _selectedPinStatusPendingHex = defaults.PinStatusPendingColorHex;
                    _selectedPinStatusClosedHex = defaults.PinStatusClosedColorHex;
                    _pinPreviewSelectedState = true;
                    _pinPreviewHeroStatus = IssueStatus.Open;
                }
                else
                {
                    _selectedSideAColorHex = defaults.ClashSideAColorHex;
                    _selectedSideBColorHex = defaults.ClashSideBColorHex;
                    _selectedIsolateMode = defaults.DefaultClashIsolateMode;
                    _selectedDimPercent = defaults.ClashDimTransparencyPercent;
                }

                SyncDisplayControlsFromState();
            };
            leftButtonFlow.Controls.Add(_resetDisplayButton);

            var rightButtonFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0),
                WrapContents = false
            };
            _saveButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.OK,
                MinimumSize = new Size(92, 28)
            };
            UiTheme.StylePrimaryButton(_saveButton);
            _saveButton.Click += (sender, args) =>
            {
                var next = Loc.GetCurrentSettings().Clone();
                next.Language = _selectedLanguage;
                next.DateCalendarMode = _selectedDateMode;
                next.ShowUnsavedNwfReminder = _selectedShowUnsavedNwfReminder;
                next.AutoSaveNwfEnabled = _selectedAutoSaveNwfEnabled;
                next.AutoSaveNwfMode = _selectedAutoSaveNwfMode;
                next.AutoSaveEditorDraft = _selectedAutoSaveEditorDraft;
                next.ShowLegacyOneDriveSync = _showLegacyOneDriveSyncCheckBox.Checked;
                next.UserDisplayName = (_teamDisplayNameTextBox?.Text ?? _selectedUserDisplayName ?? string.Empty).Trim();
                next.UserEmail = (_selfEmailTextBox?.Text ?? _selectedUserEmail ?? string.Empty).Trim();
                next.UserRole = (_selfRoleComboBox?.SelectedItem as string ?? _selfRoleComboBox?.Text ?? _selectedUserRole ?? string.Empty).Trim();
                next.UserDepartment = (_selfDeptTextBox?.Text ?? _selectedUserDepartment ?? string.Empty).Trim();
                next.UserDisciplineCode = (_selfCodeTextBox?.Text ?? _selectedUserDisciplineCode ?? string.Empty).Trim().ToUpperInvariant();
                if (MeetingStandardDirectory.TryFindPresetByRole(next.UserRole, _cachedRolePresets, out var matchedPreset))
                {
                    next.UserRole = matchedPreset.RoleName;
                    next.UserDepartment = matchedPreset.DepartmentName;
                    next.UserDisciplineCode = matchedPreset.DisciplineCode;
                }
                else if (string.IsNullOrWhiteSpace(next.UserDisciplineCode) && !string.IsNullOrWhiteSpace(next.UserRole))
                {
                    next.UserDisciplineCode = MeetingStandardDirectory.InferDisciplineCode(next.UserRole, next.UserDepartment);
                }
                next.ClashSideAColorHex = _selectedSideAColorHex;
                next.ClashSideBColorHex = _selectedSideBColorHex;
                next.DefaultClashIsolateMode = _selectedIsolateMode;
                next.ClashDimTransparencyPercent = _selectedDimPercent;
                next.DefaultShowPushpins = _selectedShowPushpins;
                next.DefaultPushpinDistanceMeters = _selectedPushpinDistance;
                next.PinShapeStyle = _selectedPinShapeStyle;
                next.PinSizePreset = _selectedPinSizePreset;
                next.PinLabelFormat = _selectedPinLabelFormat;
                next.PinShowCrosshairReticle = _selectedPinShowCrosshair;
                next.PinBillboardFaceCamera = _selectedPinBillboard;
                next.PinStatusOpenColorHex = _selectedPinStatusOpenHex;
                next.PinStatusInProgressColorHex = _selectedPinStatusInProgressHex;
                next.PinStatusInReviewColorHex = _selectedPinStatusInReviewHex;
                next.PinStatusPendingColorHex = _selectedPinStatusPendingHex;
                next.PinStatusClosedColorHex = _selectedPinStatusClosedHex;
                ResultSettings = next;
                Loc.ApplySettings(ResultSettings, persist: true);
                PersistSelfProfileToTeamDirectory(ResultSettings);
                DialogResult = DialogResult.OK;
                Close();
            };

            _cancelButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Margin = new Padding(0, 1, 8, 1),
                MinimumSize = new Size(86, 28)
            };
            UiTheme.StyleActionButton(_cancelButton);

            rightButtonFlow.Controls.Add(_saveButton);
            rightButtonFlow.Controls.Add(_cancelButton);

            footerLayout.Controls.Add(leftButtonFlow, 0, 0);
            footerLayout.Controls.Add(rightButtonFlow, 1, 0);

            AcceptButton = _saveButton;
            CancelButton = _cancelButton;

            root.Controls.Add(headerPanel, 0, 0);
            root.Controls.Add(_tabControl, 0, 1);
            root.Controls.Add(_noteLabel, 0, 2);
            root.Controls.Add(footerLayout, 0, 3);

            Controls.Add(root);
        }

        private void BuildGeneralTab(TabPage page)
        {
            page.AutoScroll = false;
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 4
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 124f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 98f));
#if BIM_REVIT_ADDIN
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100f));
#else
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 180f));
#endif
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // 1. Language section
            var langCard = CreateSectionCard(out _langSectionLabel, out TableLayoutPanel langContainer);
            var langColumns = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 1
            };
            langColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            langColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            langColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _englishCard = CreateLanguageOptionCard(
                "English",
                "Standard English interface for BIM coordination.",
                isRight: false,
                onSelect: () => SelectLanguage(AppLanguage.English),
                out _englishRadio);
            _thaiCard = CreateLanguageOptionCard(
                "ภาษาไทย (Thai)",
                "แสดงเมนู หน้าต่าง ตาราง และแดชบอร์ดเป็นภาษาไทย",
                isRight: true,
                onSelect: () => SelectLanguage(AppLanguage.Thai),
                out _thaiRadio);

            _updatingLanguageSelection = true;
            try
            {
                _englishRadio.Checked = _selectedLanguage == AppLanguage.English;
                _thaiRadio.Checked = _selectedLanguage == AppLanguage.Thai;
            }
            finally
            {
                _updatingLanguageSelection = false;
            }

            _englishRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingLanguageSelection && _englishRadio.Checked)
                {
                    SelectLanguage(AppLanguage.English);
                }
            };
            _thaiRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingLanguageSelection && _thaiRadio.Checked)
                {
                    SelectLanguage(AppLanguage.Thai);
                }
            };

            langColumns.Controls.Add(_englishCard, 0, 0);
            langColumns.Controls.Add(_thaiCard, 1, 0);
            langContainer.Controls.Add(langColumns, 0, 1);

            // 2. Date calendar mode section
            var dateCard = CreateSectionCard(out _dateSectionLabel, out TableLayoutPanel dateContainer);
            var dateStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
                RowCount = 2
            };
            dateStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            dateStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            _gregorianRadio = new RadioButton
            {
                AutoSize = true,
                Checked = _selectedDateMode == DateCalendarMode.GregorianCE,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _thaiBeRadio = new RadioButton
            {
                AutoSize = true,
                Checked = _selectedDateMode == DateCalendarMode.ThaiSystemBE,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _gregorianRadio.CheckedChanged += (sender, args) =>
            {
                if (_gregorianRadio.Checked)
                {
                    _selectedDateMode = DateCalendarMode.GregorianCE;
                    UpdatePreviewAndLabels();
                }
            };
            _thaiBeRadio.CheckedChanged += (sender, args) =>
            {
                if (_thaiBeRadio.Checked)
                {
                    _selectedDateMode = DateCalendarMode.ThaiSystemBE;
                    UpdatePreviewAndLabels();
                }
            };
            dateStack.Controls.Add(_gregorianRadio, 0, 0);
            dateStack.Controls.Add(_thaiBeRadio, 0, 1);
            dateContainer.Controls.Add(dateStack, 0, 1);

            // 3. Unsaved Viewpoint Reminder, Auto-Save & Draft Recovery section
            var nwfCard = CreateSectionCard(out _nwfSaveSectionLabel, out TableLayoutPanel nwfContainer);
            var nwfStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
#if BIM_REVIT_ADDIN
                RowCount = 2
#else
                RowCount = 5
#endif
            };
            nwfStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            _autoSaveEditorDraftCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = _selectedAutoSaveEditorDraft,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _autoSaveEditorDraftCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedAutoSaveEditorDraft = _autoSaveEditorDraftCheckBox.Checked;
                }
            };

#if BIM_REVIT_ADDIN
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            nwfStack.Controls.Add(_autoSaveEditorDraftCheckBox, 0, 0);
#else
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));

            _showUnsavedNwfReminderCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = _selectedShowUnsavedNwfReminder,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _showUnsavedNwfReminderCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedShowUnsavedNwfReminder = _showUnsavedNwfReminderCheckBox.Checked;
                }
            };

            var autoSaveRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            autoSaveRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            autoSaveRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            autoSaveRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 195f));

            _autoSaveNwfEnabledCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = _selectedAutoSaveNwfEnabled,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 3, 8, 0),
                UseMnemonic = false
            };
            _autoSaveNwfDelayLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 5, 6, 0),
                TextAlign = ContentAlignment.MiddleRight,
                UseMnemonic = false
            };
            _autoSaveNwfModeComboBox = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 2, 0, 2)
            };
            UiTheme.StyleInput(_autoSaveNwfModeComboBox);
            _autoSaveNwfEnabledCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedAutoSaveNwfEnabled = _autoSaveNwfEnabledCheckBox.Checked;
                }
                if (_autoSaveNwfModeComboBox != null)
                {
                    _autoSaveNwfModeComboBox.Enabled = _selectedAutoSaveNwfEnabled;
                }
                if (_autoSaveNwfDelayLabel != null)
                {
                    _autoSaveNwfDelayLabel.Enabled = _selectedAutoSaveNwfEnabled;
                }
            };
            _autoSaveNwfModeComboBox.SelectedIndexChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls
                    && _autoSaveNwfModeComboBox.SelectedIndex >= 0
                    && _autoSaveNwfModeComboBox.SelectedIndex <= (int)NwfAutoSaveMode.BatchOnly)
                {
                    _selectedAutoSaveNwfMode = (NwfAutoSaveMode)_autoSaveNwfModeComboBox.SelectedIndex;
                }
            };

            autoSaveRow.Controls.Add(_autoSaveNwfEnabledCheckBox, 0, 0);
            autoSaveRow.Controls.Add(_autoSaveNwfDelayLabel, 1, 0);
            autoSaveRow.Controls.Add(_autoSaveNwfModeComboBox, 2, 0);

            _autoSaveNwfHintLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(2, 2, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            nwfStack.Controls.Add(_showUnsavedNwfReminderCheckBox, 0, 0);
            nwfStack.Controls.Add(autoSaveRow, 0, 1);
            nwfStack.Controls.Add(_autoSaveEditorDraftCheckBox, 0, 2);
            nwfStack.Controls.Add(_autoSaveNwfHintLabel, 0, 3);
#endif
            _showLegacyOneDriveSyncCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = Loc.GetCurrentSettings().ShowLegacyOneDriveSync,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            nwfStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            nwfStack.Controls.Add(_showLegacyOneDriveSyncCheckBox, 0, nwfStack.RowCount - 1);
            nwfContainer.Controls.Add(nwfStack, 0, 1);

            // 4. Live preview section
            var previewCard = CreateSectionCard(out _previewSectionLabel, out TableLayoutPanel previewContainer);
            var previewFlow = new FlowLayoutPanel
            {
                AutoSize = false,
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 4, 0, 0),
                Padding = new Padding(10, 8, 10, 6),
                WrapContents = true
            };
            _previewStatusPill = new PillLabel { Margin = new Padding(0, 1, 6, 0) };
            _previewPriorityPill = new PillLabel { Margin = new Padding(0, 1, 10, 0) };
            _previewMetaLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 3, 0, 0),
                UseMnemonic = false
            };
            previewFlow.Controls.Add(_previewStatusPill);
            previewFlow.Controls.Add(_previewPriorityPill);
            previewFlow.Controls.Add(_previewMetaLabel);
            previewContainer.Controls.Add(previewFlow, 0, 1);

            layout.Controls.Add(langCard, 0, 0);
            layout.Controls.Add(dateCard, 0, 1);
            layout.Controls.Add(nwfCard, 0, 2);
            layout.Controls.Add(previewCard, 0, 3);
            page.Controls.Add(layout);
        }

        private void BuildDisplayTab(TabPage page)
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 204f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // 1. Clash Highlighting & Isolate card
            var clashCard = CreateSectionCard(out _clashSectionLabel, out TableLayoutPanel clashContainer);
            var clashBody = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 2
            };
            clashBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 70f));
            clashBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var sideACard = CreateColorPickerTile(
                isRight: false,
                out _sideALabel,
                out _sideASwatch,
                out _sideAHexLabel,
                out _sideAChooseButton,
                () => PickColor(ref _selectedSideAColorHex));
            var sideBCard = CreateColorPickerTile(
                isRight: true,
                out _sideBLabel,
                out _sideBSwatch,
                out _sideBHexLabel,
                out _sideBChooseButton,
                () => PickColor(ref _selectedSideBColorHex));

            // Isolate mode selector
            var isolatePanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 8, 0),
                RowCount = 2
            };
            isolatePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            isolatePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _isolateModeLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            var isolateRadioFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            _hideOthersRadio = new RadioButton
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 4, 16, 0),
                UseMnemonic = false
            };
            _dimOthersRadio = new RadioButton
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 4, 0, 0),
                UseMnemonic = false
            };
            _hideOthersRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls && _hideOthersRadio.Checked)
                {
                    _selectedIsolateMode = ClashIsolateMode.HideOthers;
                    SyncDisplayControlsFromState();
                }
            };
            _dimOthersRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls && _dimOthersRadio.Checked)
                {
                    _selectedIsolateMode = ClashIsolateMode.DimOthers;
                    SyncDisplayControlsFromState();
                }
            };
            isolateRadioFlow.Controls.Add(_hideOthersRadio);
            isolateRadioFlow.Controls.Add(_dimOthersRadio);
            isolatePanel.Controls.Add(_isolateModeLabel, 0, 0);
            isolatePanel.Controls.Add(isolateRadioFlow, 0, 1);

            // Dim transparency %
            var dimPanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 8, 0, 0),
                RowCount = 2
            };
            dimPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            dimPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _dimTransparencyLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _dimTransparencyNumeric = new NumericUpDown
            {
                Font = UiTheme.BodyFont,
                Increment = 5,
                Margin = new Padding(0, 3, 0, 0),
                Maximum = AppSettings.MaxClashDimTransparencyPercent,
                Minimum = AppSettings.MinClashDimTransparencyPercent,
                Width = 90
            };
            _dimTransparencyNumeric.ValueChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedDimPercent = (int)_dimTransparencyNumeric.Value;
                    UpdateClashPreviewReadout();
                    _clashPreviewCanvas?.Invalidate();
                }
            };
            dimPanel.Controls.Add(_dimTransparencyLabel, 0, 0);
            dimPanel.Controls.Add(_dimTransparencyNumeric, 0, 1);

            clashBody.Controls.Add(sideACard, 0, 0);
            clashBody.Controls.Add(sideBCard, 1, 0);
            clashBody.Controls.Add(isolatePanel, 0, 1);
            clashBody.Controls.Add(dimPanel, 1, 1);
            clashContainer.Controls.Add(clashBody, 0, 1);

            // 2. Clash Isolate Live Preview card
            var clashPreviewCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                Padding = new Padding(12, 8, 12, 10)
            };
            var clashPreviewLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            clashPreviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashPreviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashPreviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            clashPreviewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _clashPreviewSectionLabel = UiTheme.CreateFieldCaption(string.Empty);
            _clashPreviewSectionLabel.UseMnemonic = false;
            _clashPreviewReadoutLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                TextAlign = ContentAlignment.MiddleRight,
                UseMnemonic = false
            };

            _clashPreviewCanvas = new BufferedPanel
            {
                BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0)
            };
            _clashPreviewCanvas.Paint += (sender, args) =>
            {
                var dict = _selectedLanguage == AppLanguage.Thai ? StringsTh.All : StringsEn.All;
                string othersCaption = _selectedIsolateMode == ClashIsolateMode.HideOthers
                    ? dict["Settings.ClashPreviewOthersHidden"]
                    : string.Format(CultureInfo.CurrentCulture, dict["Settings.ClashPreviewOthersDimmed"], _selectedDimPercent);
                PushpinPreviewPainter.DrawClashIsolatePreview(
                    args.Graphics,
                    _clashPreviewCanvas.ClientRectangle,
                    ParseDrawingColor(_selectedSideAColorHex, Color.FromArgb(0xEB, 0x38, 0x38)),
                    ParseDrawingColor(_selectedSideBColorHex, Color.FromArgb(0x29, 0xB8, 0x57)),
                    _selectedIsolateMode,
                    _selectedDimPercent,
                    othersCaption);
            };
            clashPreviewLayout.SetColumnSpan(_clashPreviewCanvas, 2);

            clashPreviewLayout.Controls.Add(_clashPreviewSectionLabel, 0, 0);
            clashPreviewLayout.Controls.Add(_clashPreviewReadoutLabel, 1, 0);
            clashPreviewLayout.Controls.Add(_clashPreviewCanvas, 0, 1);
            clashPreviewCard.Controls.Add(clashPreviewLayout);

            layout.Controls.Add(clashCard, 0, 0);
            layout.Controls.Add(clashPreviewCard, 0, 1);
            page.Controls.Add(layout);
        }

        private void BuildPushpinsTab(TabPage page)
        {
            var rootSplit = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            rootSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            rootSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            rootSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Left column: 1) Shape & Proportions + 2) Startup & Status Colors
            var leftStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 6, 0),
                RowCount = 2
            };
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 240f));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Card 1: Pin Shape & Proportions
            var shapeCard = CreateSectionCard(out _pinStyleSectionLabel, out TableLayoutPanel shapeContainer);
            var shapeBody = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 3
            };
            shapeBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            shapeBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 78f));
            shapeBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
            shapeBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // 4 Shape Cards Grid
            var shapeGrid = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            for (int c = 0; c < 4; c++)
            {
                shapeGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            }
            shapeGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _shapeLollipopCard = CreatePinShapeSelectorTile(PushpinShapeStyle.Lollipop, 0, out _shapeLollipopLabel);
            _shapeTeardropCard = CreatePinShapeSelectorTile(PushpinShapeStyle.Teardrop, 1, out _shapeTeardropLabel);
            _shapeHexagonCard = CreatePinShapeSelectorTile(PushpinShapeStyle.Hexagon, 2, out _shapeHexagonLabel);
            _shapePillCard = CreatePinShapeSelectorTile(PushpinShapeStyle.Pill, 3, out _shapePillLabel);

            shapeGrid.Controls.Add(_shapeLollipopCard, 0, 0);
            shapeGrid.Controls.Add(_shapeTeardropCard, 1, 0);
            shapeGrid.Controls.Add(_shapeHexagonCard, 2, 0);
            shapeGrid.Controls.Add(_shapePillCard, 3, 0);

            // Row 1: Pin Size S/M/L + Number Label Format
            var sizeAndLabelRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                RowCount = 2
            };
            sizeAndLabelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            sizeAndLabelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            sizeAndLabelRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
            sizeAndLabelRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _pinSizeCaptionLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _pinLabelFormatCaptionLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(6, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var sizeBtnFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 2, 0, 0),
                WrapContents = false
            };
            _pinSizeSButton = CreatePinSizeChipButton("S", PushpinSizePreset.Small);
            _pinSizeMButton = CreatePinSizeChipButton("M", PushpinSizePreset.Medium);
            _pinSizeLButton = CreatePinSizeChipButton("L", PushpinSizePreset.Large);
            sizeBtnFlow.Controls.Add(_pinSizeSButton);
            sizeBtnFlow.Controls.Add(_pinSizeMButton);
            sizeBtnFlow.Controls.Add(_pinSizeLButton);

            _pinLabelFormatComboBox = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Margin = new Padding(6, 3, 0, 0)
            };
            _pinLabelFormatComboBox.SelectedIndexChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls && _pinLabelFormatComboBox.SelectedIndex >= 0 && _pinLabelFormatComboBox.SelectedIndex <= 2)
                {
                    _selectedPinLabelFormat = (PushpinLabelFormat)_pinLabelFormatComboBox.SelectedIndex;
                    RefreshPushpinPreviewSurfaces();
                }
            };

            sizeAndLabelRow.Controls.Add(_pinSizeCaptionLabel, 0, 0);
            sizeAndLabelRow.Controls.Add(_pinLabelFormatCaptionLabel, 1, 0);
            sizeAndLabelRow.Controls.Add(sizeBtnFlow, 0, 1);
            sizeAndLabelRow.Controls.Add(_pinLabelFormatComboBox, 1, 1);

            // Row 2: Crosshair reticle (+) & Billboard (Face Camera)
            var togglesRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 1
            };
            togglesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            togglesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            togglesRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _pinCrosshairCheckBox = new CheckBox
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _pinCrosshairCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedPinShowCrosshair = _pinCrosshairCheckBox.Checked;
                    RefreshPushpinPreviewSurfaces();
                }
            };

            _pinBillboardCheckBox = new CheckBox
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(6, 0, 0, 0),
                UseMnemonic = false
            };
            _pinBillboardCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedPinBillboard = _pinBillboardCheckBox.Checked;
                    RefreshPushpinPreviewSurfaces();
                }
            };

            togglesRow.Controls.Add(_pinCrosshairCheckBox, 0, 0);
            togglesRow.Controls.Add(_pinBillboardCheckBox, 1, 0);

            shapeBody.Controls.Add(shapeGrid, 0, 0);
            shapeBody.Controls.Add(sizeAndLabelRow, 0, 1);
            shapeBody.Controls.Add(togglesRow, 0, 2);
            shapeContainer.Controls.Add(shapeBody, 0, 1);

            // Card 2: Startup Visibility & Status Colors
            var pushpinCard = CreateSectionCard(out _pushpinsSectionLabel, out TableLayoutPanel pushpinContainer);
            var pushpinBody = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 3
            };
            pushpinBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            pushpinBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            pushpinBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            pushpinBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            pushpinBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _defaultShowPushpinsCheckBox = new CheckBox
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _defaultShowPushpinsCheckBox.CheckedChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedShowPushpins = _defaultShowPushpinsCheckBox.Checked;
                }
            };
            pushpinBody.SetColumnSpan(_defaultShowPushpinsCheckBox, 2);

            _defaultDistanceLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _defaultDistanceComboBox = new ComboBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 4, 0, 4)
            };
            _defaultDistanceComboBox.SelectedIndexChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls && _defaultDistanceComboBox.SelectedIndex >= 0
                    && _defaultDistanceComboBox.SelectedIndex < DistanceOptionValues.Length)
                {
                    _selectedPushpinDistance = DistanceOptionValues[_defaultDistanceComboBox.SelectedIndex];
                }
            };

            // Status Colors Strip
            var statusColorBar = new BufferedPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                Padding = new Padding(0, 6, 0, 0)
            };
            statusColorBar.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawLine(pen, 0, 0, statusColorBar.ClientSize.Width, 0);
                }
            };
            var statusColorTable = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            statusColorTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            statusColorTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusColorTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _pinStatusColorsLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var swatchFlow = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(6, 0, 0, 0),
                Padding = new Padding(0),
                WrapContents = false
            };
            _pinOpenSwatch = CreatePinStatusSwatch(IssueStatus.Open, () => PickPinStatusColor(IssueStatus.Open));
            _pinInProgressSwatch = CreatePinStatusSwatch(IssueStatus.InProgress, () => PickPinStatusColor(IssueStatus.InProgress));
            _pinInReviewSwatch = CreatePinStatusSwatch(IssueStatus.InReview, () => PickPinStatusColor(IssueStatus.InReview));
            _pinPendingSwatch = CreatePinStatusSwatch(IssueStatus.Pending, () => PickPinStatusColor(IssueStatus.Pending));
            _pinClosedSwatch = CreatePinStatusSwatch(IssueStatus.Closed, () => PickPinStatusColor(IssueStatus.Closed));

            swatchFlow.Controls.Add(_pinOpenSwatch);
            swatchFlow.Controls.Add(_pinInProgressSwatch);
            swatchFlow.Controls.Add(_pinInReviewSwatch);
            swatchFlow.Controls.Add(_pinPendingSwatch);
            swatchFlow.Controls.Add(_pinClosedSwatch);

            statusColorTable.Controls.Add(_pinStatusColorsLabel, 0, 0);
            statusColorTable.Controls.Add(swatchFlow, 1, 0);
            statusColorBar.Controls.Add(statusColorTable);
            pushpinBody.SetColumnSpan(statusColorBar, 2);

            pushpinBody.Controls.Add(_defaultShowPushpinsCheckBox, 0, 0);
            pushpinBody.Controls.Add(_defaultDistanceLabel, 0, 1);
            pushpinBody.Controls.Add(_defaultDistanceComboBox, 1, 1);
            pushpinBody.Controls.Add(statusColorBar, 0, 2);
            pushpinContainer.Controls.Add(pushpinBody, 0, 1);

            leftStack.Controls.Add(shapeCard, 0, 0);
            leftStack.Controls.Add(pushpinCard, 0, 1);

            // Right column: Live Pin Preview Card
            var rightPreviewCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 6, 0, 0),
                Padding = new Padding(12, 8, 12, 10)
            };
            var rightPreviewLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            rightPreviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            rightPreviewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rightPreviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
            rightPreviewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            rightPreviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));

            _pinLivePreviewSectionLabel = UiTheme.CreateFieldCaption(string.Empty);
            _pinLivePreviewSectionLabel.AutoEllipsis = true;
            _pinLivePreviewSectionLabel.TextAlign = ContentAlignment.MiddleLeft;
            _pinLivePreviewSectionLabel.UseMnemonic = false;

            var pvToggleFlow = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(6, 0, 0, 0),
                Padding = new Padding(0),
                WrapContents = false
            };
            _pinPreviewSelectedButton = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Height = 25,
                Margin = new Padding(0, 1, 4, 1),
                MinimumSize = new Size(64, 25),
                UseMnemonic = false
            };
            _pinPreviewNormalButton = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Height = 25,
                Margin = new Padding(0, 1, 0, 1),
                MinimumSize = new Size(60, 25),
                UseMnemonic = false
            };
            _pinPreviewSelectedButton.Click += (sender, args) =>
            {
                _pinPreviewSelectedState = true;
                SyncPinPreviewStateButtons();
                _pinPreviewCanvas?.Invalidate();
            };
            _pinPreviewNormalButton.Click += (sender, args) =>
            {
                _pinPreviewSelectedState = false;
                SyncPinPreviewStateButtons();
                _pinPreviewCanvas?.Invalidate();
            };
            pvToggleFlow.Controls.Add(_pinPreviewSelectedButton);
            pvToggleFlow.Controls.Add(_pinPreviewNormalButton);

            _pinPreviewCanvas = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 6)
            };
            _pinPreviewCanvas.Paint += (sender, args) =>
            {
#if BIM_REVIT_ADDIN
                const bool isRevit = true;
#else
                const bool isRevit = false;
#endif
                PushpinPreviewPainter.DrawScenePreview(
                    args.Graphics,
                    _pinPreviewCanvas.ClientRectangle,
                    _selectedPinShapeStyle,
                    _selectedPinSizePreset,
                    _selectedPinLabelFormat,
                    _selectedPinShowCrosshair,
                    _selectedPinBillboard,
                    _pinPreviewSelectedState,
                    _pinPreviewHeroStatus,
                    ParseDrawingColor(_selectedPinStatusOpenHex, Color.FromArgb(0xDC, 0x26, 0x26)),
                    ParseDrawingColor(_selectedPinStatusInProgressHex, Color.FromArgb(0xEA, 0x58, 0x0C)),
                    ParseDrawingColor(_selectedPinStatusInReviewHex, Color.FromArgb(0xCA, 0x8A, 0x04)),
                    ParseDrawingColor(_selectedPinStatusPendingHex, Color.FromArgb(0x16, 0xA3, 0x4A)),
                    ParseDrawingColor(_selectedPinStatusClosedHex, Color.FromArgb(0x64, 0x74, 0x8B)),
                    isRevit);
            };
            rightPreviewLayout.SetColumnSpan(_pinPreviewCanvas, 2);

            var hintBox = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(8, 6, 8, 4)
            };
            hintBox.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, hintBox.ClientSize.Width - 1, hintBox.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 5))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };
            _pinPreviewHintLabel = new Label
            {
                AutoEllipsis = true,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            hintBox.Controls.Add(_pinPreviewHintLabel);
            rightPreviewLayout.SetColumnSpan(hintBox, 2);

            rightPreviewLayout.Controls.Add(_pinLivePreviewSectionLabel, 0, 0);
            rightPreviewLayout.Controls.Add(pvToggleFlow, 1, 0);
            rightPreviewLayout.Controls.Add(_pinPreviewCanvas, 0, 1);
            rightPreviewLayout.Controls.Add(hintBox, 0, 2);
            rightPreviewCard.Controls.Add(rightPreviewLayout);

            rootSplit.Controls.Add(leftStack, 0, 0);
            rootSplit.Controls.Add(rightPreviewCard, 1, 0);
            page.Controls.Add(rootSplit);
        }

        private void BuildTeamTab(TabPage page)
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 184F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // 1. Self Profile Card (editable in both Revit and Navisworks)
            var selfCard = CreateSectionCard(out _selfSectionLabel, out TableLayoutPanel selfContainer);
            var selfGrid = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                Padding = Padding.Empty,
                RowCount = 4
            };
            selfGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124F));
            selfGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            selfGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124F));
            selfGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            selfGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            for (var r = 0; r < 3; r++)
            {
                selfGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            }
            selfGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _winUserLabel = CreateTeamFormLabel();
            _winUserTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                ReadOnly = true,
                Enabled = false,
                TabStop = false,
                Margin = new Padding(0, 0, 18, 0),
                Text = TeamDirectoryService.GetCurrentWindowsUser()
            };
            UiTheme.StyleInput(_winUserTextBox);
            _winUserTextBox.ReadOnly = true;
            _winUserTextBox.Enabled = false;
            _winUserTextBox.TabStop = false;
            _winUserTextBox.BackColor = UiTheme.SurfaceAlt;
            _winUserTextBox.ForeColor = UiTheme.Ink2;

            _teamDisplayNameLabel = CreateTeamFormLabel();
            _teamDisplayNameTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                MaxLength = 80,
                Margin = Padding.Empty,
                Text = _selectedUserDisplayName ?? string.Empty
            };
            UiTheme.StyleInput(_teamDisplayNameTextBox);
            _teamDisplayNameTextBox.TextChanged += (s, e) =>
            {
                if (_updatingTeamControls)
                {
                    return;
                }

                _selectedUserDisplayName = _teamDisplayNameTextBox.Text ?? string.Empty;
            };

            _selfEmailLabel = CreateTeamFormLabel();
            _selfEmailTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                MaxLength = 120,
                Margin = new Padding(0, 0, 18, 0),
                Text = _selectedUserEmail ?? string.Empty
            };
            UiTheme.StyleInput(_selfEmailTextBox);

            _selfCodeLabel = CreateTeamFormLabel();
            _selfCodeTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                MaxLength = 16,
                ReadOnly = true,
                TabStop = false,
                Margin = Padding.Empty,
                Text = _selectedUserDisciplineCode ?? string.Empty
            };
            UiTheme.StyleInput(_selfCodeTextBox);
            _selfCodeTextBox.BackColor = UiTheme.SurfaceAlt;
            _selfCodeTextBox.ForeColor = UiTheme.Ink2;

            _selfRoleLabel = CreateTeamFormLabel();
            _selfRoleComboBox = new ComboBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 0, 18, 0)
            };
            UiTheme.StyleInput(_selfRoleComboBox);
            _selfRoleComboBox.FlatStyle = FlatStyle.Standard;
            _selfRoleComboBox.SelectedIndexChanged += (s, e) => AutoFillSelfRoleFromPreset();

            _selfDeptLabel = CreateTeamFormLabel();
            _selfDeptTextBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                MaxLength = 160,
                ReadOnly = true,
                TabStop = false,
                Margin = Padding.Empty,
                Text = _selectedUserDepartment ?? string.Empty
            };
            UiTheme.StyleInput(_selfDeptTextBox);
            _selfDeptTextBox.BackColor = UiTheme.SurfaceAlt;
            _selfDeptTextBox.ForeColor = UiTheme.Ink2;

            selfGrid.Controls.Add(_winUserLabel, 0, 0);
            selfGrid.Controls.Add(_winUserTextBox, 1, 0);
            selfGrid.Controls.Add(_teamDisplayNameLabel, 2, 0);
            selfGrid.Controls.Add(_teamDisplayNameTextBox, 3, 0);
            selfGrid.Controls.Add(_selfEmailLabel, 0, 1);
            selfGrid.Controls.Add(_selfEmailTextBox, 1, 1);
            selfGrid.Controls.Add(_selfCodeLabel, 2, 1);
            selfGrid.Controls.Add(_selfCodeTextBox, 3, 1);
            selfGrid.Controls.Add(_selfRoleLabel, 0, 2);
            selfGrid.Controls.Add(_selfRoleComboBox, 1, 2);
            selfGrid.Controls.Add(_selfDeptLabel, 2, 2);
            selfGrid.Controls.Add(_selfDeptTextBox, 3, 2);

            var cloudStrip = new TableLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                Padding = new Padding(8, 2, 4, 2),
                RowCount = 1
            };
            cloudStrip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            cloudStrip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cloudStrip.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _cloudAccountStatusLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            _cloudAccountButton = new Button
            {
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(8, 0, 0, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_cloudAccountButton);
            _cloudAccountButton.Padding = new Padding(10, 1, 10, 1);
            _cloudAccountButton.Click += (s, e) => OpenCloudAccountFromSettings();

            cloudStrip.Controls.Add(_cloudAccountStatusLabel, 0, 0);
            cloudStrip.Controls.Add(_cloudAccountButton, 1, 0);
            selfGrid.Controls.Add(cloudStrip, 0, 3);
            selfGrid.SetColumnSpan(cloudStrip, 4);

            selfContainer.Controls.Add(selfGrid, 0, 1);

            // 2. Shared Team Directory Card (Full manager in Navisworks vs Read-Only teammate table in Revit)
            var dirCard = CreateSectionCard(out _teamDirectoryCaptionLabel, out TableLayoutPanel dirContainer);
            var dirLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 2
            };
            dirLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            dirLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var dirTopBar = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 6),
                RowCount = 1
            };
            dirTopBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dirTopBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dirTopBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _teamGovernanceHintLabel = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 0, 8, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            _manageTeamButton = new Button
            {
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(8, 2, 2, 2),
                UseMnemonic = false,
                Visible = false
            };
            UiTheme.StylePrimaryButton(_manageTeamButton);
            UiTheme.AlignButtonRow(_manageTeamButton);
            _manageTeamButton.Padding = new Padding(10, 2, 10, 2);

#if !BIM_REVIT_ADDIN
            _manageTeamButton.Visible = true;
            _manageTeamButton.Click += (s, e) =>
            {
                using (var mgr = new TeamDirectoryManagerForm(allowPick: false, initialTabIndex: 0, explicitSyncFolder: _teamSyncFolder))
                {
                    if (mgr.ShowDialog(this) == DialogResult.OK)
                    {
                        LoadTeamDirectoryTabData();
                    }
                }
            };
#endif

            dirTopBar.Controls.Add(_teamGovernanceHintLabel, 0, 0);
            dirTopBar.Controls.Add(_manageTeamButton, 1, 0);

            _teamReadOnlyGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                AutoGenerateColumns = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 26,
                EnableHeadersVisualStyles = false,
                GridColor = UiTheme.Line,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            _teamReadOnlyGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink3,
                Font = UiTheme.SmallBoldFont
            };
            _teamReadOnlyGrid.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                SelectionBackColor = UiTheme.BrandSoft,
                SelectionForeColor = UiTheme.Ink
            };

            dirLayout.Controls.Add(dirTopBar, 0, 0);
            dirLayout.Controls.Add(_teamReadOnlyGrid, 0, 1);
            dirContainer.Controls.Add(dirLayout, 0, 1);

            layout.Controls.Add(selfCard, 0, 0);
            layout.Controls.Add(dirCard, 0, 1);
            page.Controls.Add(layout);
        }

        private static Label CreateTeamFormLabel()
        {
            return new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 0, 8, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
        }

        private void LoadTeamDirectoryTabData()
        {
            var doc = TeamDirectoryService.Load(_teamSyncFolder);
            _cachedRolePresets = (doc.RolePresets != null && doc.RolePresets.Count > 0)
                ? doc.RolePresets
                : MeetingStandardDirectory.CreateDefaultRolesDirectory();

            _updatingTeamControls = true;
            try
            {
                var self = TeamDirectoryService.FindSelfMember(doc);

                if (_winUserTextBox != null)
                {
                    _winUserTextBox.Text = TeamDirectoryService.GetCurrentWindowsUser();
                }

                if (self != null)
                {
                    if (string.IsNullOrWhiteSpace(_teamDisplayNameTextBox.Text))
                    {
                        _teamDisplayNameTextBox.Text = self.DisplayName;
                        _selectedUserDisplayName = self.DisplayName;
                    }
                    if (string.IsNullOrWhiteSpace(_selfEmailTextBox.Text)) _selfEmailTextBox.Text = self.Email;
                }

                var currentRole = (_selfRoleComboBox.SelectedItem as string ?? _selectedUserRole ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(currentRole) && self != null)
                {
                    currentRole = (self.Role ?? string.Empty).Trim();
                }

                _selfRoleComboBox.Items.Clear();
                foreach (var p in _cachedRolePresets)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.RoleName) && !_selfRoleComboBox.Items.Contains(p.RoleName.Trim()))
                    {
                        _selfRoleComboBox.Items.Add(p.RoleName.Trim());
                    }
                }

                if (!string.IsNullOrWhiteSpace(currentRole))
                {
                    if (MeetingStandardDirectory.TryFindPresetByRole(currentRole, _cachedRolePresets, out var matchedPreset))
                    {
                        var idx = _selfRoleComboBox.Items.IndexOf(matchedPreset.RoleName.Trim());
                        if (idx < 0)
                        {
                            idx = _selfRoleComboBox.Items.Add(matchedPreset.RoleName.Trim());
                        }
                        _selfRoleComboBox.SelectedIndex = idx;
                        _selfDeptTextBox.Text = matchedPreset.DepartmentName;
                        _selfCodeTextBox.Text = matchedPreset.DisciplineCode;
                    }
                    else
                    {
                        // Preserve legacy/custom role if not found in current presets
                        var idx = _selfRoleComboBox.Items.IndexOf(currentRole);
                        if (idx < 0)
                        {
                            idx = _selfRoleComboBox.Items.Add(currentRole);
                        }
                        _selfRoleComboBox.SelectedIndex = idx;
                        if (string.IsNullOrWhiteSpace(_selfDeptTextBox.Text) && self != null)
                        {
                            _selfDeptTextBox.Text = self.Department;
                        }
                        if (string.IsNullOrWhiteSpace(_selfCodeTextBox.Text) && self != null)
                        {
                            _selfCodeTextBox.Text = self.DisciplineCode;
                        }
                    }
                }
                else
                {
                    _selfRoleComboBox.SelectedIndex = -1;
                    if (string.IsNullOrWhiteSpace(_selfDeptTextBox.Text) && self != null)
                    {
                        _selfDeptTextBox.Text = self.Department;
                    }
                    if (string.IsNullOrWhiteSpace(_selfCodeTextBox.Text) && self != null)
                    {
                        _selfCodeTextBox.Text = self.DisciplineCode;
                    }
                }

                if (_teamReadOnlyGrid != null)
                {
                    _teamReadOnlyGrid.DataSource = (doc.Members ?? new List<TeamMemberEntry>())
                        .Select(m => new
                        {
                            Name = m.DisplayName,
                            Role = m.Role,
                            Department = m.Department,
                            Email = m.Email,
                            Code = m.DisciplineCode,
                            Admin = m.IsAdmin ? "Admin" : string.Empty,
                            WinUser = m.WindowsUser
                        })
                        .ToList();
                }
            }
            finally
            {
                _updatingTeamControls = false;
            }
        }

        private void AutoFillSelfRoleFromPreset()
        {
            if (_updatingTeamControls)
            {
                return;
            }

            var selectedRole = (_selfRoleComboBox?.SelectedItem as string ?? string.Empty).Trim();
            _updatingTeamControls = true;
            try
            {
                if (MeetingStandardDirectory.TryFindPresetByRole(
                        selectedRole,
                        _cachedRolePresets,
                        out var matched))
                {
                    if (_selfDeptTextBox != null) _selfDeptTextBox.Text = matched.DepartmentName;
                    if (_selfCodeTextBox != null) _selfCodeTextBox.Text = matched.DisciplineCode;
                }
                else if (string.IsNullOrWhiteSpace(selectedRole))
                {
                    if (_selfDeptTextBox != null) _selfDeptTextBox.Clear();
                    if (_selfCodeTextBox != null) _selfCodeTextBox.Clear();
                }
            }
            finally
            {
                _updatingTeamControls = false;
            }
        }

        private void PersistSelfProfileToTeamDirectory(AppSettings savedSettings)
        {
            if (savedSettings == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(savedSettings.UserDisplayName)
                && string.IsNullOrWhiteSpace(savedSettings.UserEmail)
                && string.IsNullOrWhiteSpace(savedSettings.UserRole)
                && string.IsNullOrWhiteSpace(savedSettings.UserDepartment))
            {
                return;
            }

            var selfEntry = new TeamMemberEntry
            {
                DisplayName = string.IsNullOrWhiteSpace(savedSettings.UserDisplayName)
                    ? Environment.UserName
                    : savedSettings.UserDisplayName.Trim(),
                Email = savedSettings.UserEmail ?? string.Empty,
                Role = savedSettings.UserRole ?? string.Empty,
                Department = savedSettings.UserDepartment ?? string.Empty,
                DisciplineCode = savedSettings.UserDisciplineCode ?? string.Empty,
                WindowsUser = TeamDirectoryService.GetCurrentWindowsUser()
            };

#if BIM_REVIT_ADDIN
            TeamDirectoryService.UpsertSelfFromRevit(selfEntry, _teamSyncFolder);
#else
            TeamDirectoryService.UpsertSelfFromNavisworks(selfEntry, _teamSyncFolder);
#endif
        }

        private Panel CreateColorPickerTile(
            bool isRight,
            out Label titleLabel,
            out Panel swatchPanel,
            out Label hexLabel,
            out Button chooseButton,
            Action onChoose)
        {
            var tile = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(isRight ? 6 : 0, 2, isRight ? 0 : 6, 2),
                Padding = new Padding(10, 8, 10, 8)
            };

            var tileLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            tileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32f));
            tileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tileLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));
            tileLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));

            var localSwatch = new Panel
            {
                BorderStyle = BorderStyle.FixedSingle,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 8, 2)
            };
            tileLayout.SetRowSpan(localSwatch, 2);

            titleLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            hexLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            chooseButton = new Button
            {
                AutoSize = true,
                Margin = new Padding(6, 6, 0, 6),
                MinimumSize = new Size(80, 28)
            };
            UiTheme.StyleActionButton(chooseButton);
            tileLayout.SetRowSpan(chooseButton, 2);

            localSwatch.Click += (sender, args) => onChoose?.Invoke();
            chooseButton.Click += (sender, args) => onChoose?.Invoke();

            tile.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, tile.ClientSize.Width - 1, tile.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            tileLayout.Controls.Add(localSwatch, 0, 0);
            tileLayout.Controls.Add(titleLabel, 1, 0);
            tileLayout.Controls.Add(hexLabel, 1, 1);
            tileLayout.Controls.Add(chooseButton, 2, 0);
            tile.Controls.Add(tileLayout);

            swatchPanel = localSwatch;
            return tile;
        }

        private void PickColor(ref string targetHex)
        {
            Color initial = ParseDrawingColor(targetHex, Color.Red);
            using (var dialog = new ColorDialog
            {
                AllowFullOpen = true,
                AnyColor = true,
                Color = initial,
                FullOpen = true
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    targetHex = AppSettings.FormatHexColor(
                        dialog.Color.R,
                        dialog.Color.G,
                        dialog.Color.B);
                    SyncDisplayControlsFromState();
                }
            }
        }

        private Panel CreatePinShapeSelectorTile(
            PushpinShapeStyle shape,
            int columnIndex,
            out Label captionLabel)
        {
            var tile = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Fill,
                Margin = new Padding(columnIndex == 0 ? 0 : 3, 0, columnIndex == 3 ? 0 : 3, 0),
                Padding = new Padding(2, 2, 2, 2)
            };

            var lbl = new Label
            {
                AutoEllipsis = true,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Bottom,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Height = 18,
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false
            };

            void SelectThisShape()
            {
                if (_selectedPinShapeStyle != shape)
                {
                    _selectedPinShapeStyle = shape;
                    RefreshPushpinPreviewSurfaces();
                }
            }

            tile.Click += (sender, args) => SelectThisShape();
            lbl.Click += (sender, args) => SelectThisShape();

            tile.Paint += (sender, args) =>
            {
                bool active = _selectedPinShapeStyle == shape;
                var rect = new Rectangle(0, 0, tile.ClientSize.Width - 1, tile.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    args.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var fill = new SolidBrush(active ? UiTheme.BrandSoft : UiTheme.SurfaceAlt))
                    using (var pen = new Pen(active ? UiTheme.Brand : UiTheme.Line, active ? 1.5f : 1f))
                    {
                        args.Graphics.FillPath(fill, path);
                        args.Graphics.DrawPath(pen, path);
                    }
                }

                float cx = tile.ClientSize.Width * 0.5f;
                float ay = Math.Max(34f, tile.ClientSize.Height - 23f);
                PushpinPreviewPainter.DrawPinGdi(
                    args.Graphics,
                    cx,
                    ay,
                    shape,
                    ParseDrawingColor(_selectedPinStatusOpenHex, Color.FromArgb(0xDC, 0x26, 0x26)),
                    "#1",
                    scale: 0.68f,
                    isSelected: active,
                    showCrosshair: true);
            };

            tile.Controls.Add(lbl);
            captionLabel = lbl;
            return tile;
        }

        private Button CreatePinSizeChipButton(string text, PushpinSizePreset preset)
        {
            var btn = new Button
            {
                Text = text,
                MinimumSize = new Size(34, 26),
                Height = 26,
                Margin = new Padding(0, 0, 4, 0)
            };
            UiTheme.StyleFilterButton(btn, _selectedPinSizePreset == preset);
            btn.MinimumSize = new Size(34, 26);
            btn.Click += (sender, args) =>
            {
                _selectedPinSizePreset = preset;
                SyncPinSizeChipButtons();
                RefreshPushpinPreviewSurfaces();
            };
            return btn;
        }

        private Panel CreatePinStatusSwatch(IssueStatus status, Action onClick)
        {
            var swatch = new BufferedPanel
            {
                Cursor = Cursors.Hand,
                Height = 20,
                Margin = new Padding(5, 0, 0, 0),
                Width = 20
            };
            swatch.Click += (sender, args) =>
            {
                _pinPreviewHeroStatus = status;
                _pinPreviewCanvas?.Invalidate();
                onClick?.Invoke();
            };
            swatch.MouseEnter += (sender, args) =>
            {
                if (_pinPreviewHeroStatus != status)
                {
                    _pinPreviewHeroStatus = status;
                    _pinPreviewCanvas?.Invalidate();
                }
            };
            swatch.Paint += (sender, args) =>
            {
                args.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var rect = new Rectangle(0, 0, swatch.ClientSize.Width - 1, swatch.ClientSize.Height - 1);
                using (var path = UiTheme.CreateRoundedRectangle(rect, 4))
                using (var fill = new SolidBrush(swatch.BackColor))
                using (var pen = new Pen(Color.FromArgb(70, 15, 23, 42), 1f))
                {
                    args.Graphics.FillPath(fill, path);
                    args.Graphics.DrawPath(pen, path);
                }
            };
            return swatch;
        }

        private void PickPinStatusColor(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    PickColor(ref _selectedPinStatusOpenHex);
                    break;
                case IssueStatus.InProgress:
                    PickColor(ref _selectedPinStatusInProgressHex);
                    break;
                case IssueStatus.InReview:
                    PickColor(ref _selectedPinStatusInReviewHex);
                    break;
                case IssueStatus.Pending:
                    PickColor(ref _selectedPinStatusPendingHex);
                    break;
                default:
                    PickColor(ref _selectedPinStatusClosedHex);
                    break;
            }
        }

        private void SyncPinSizeChipButtons()
        {
            if (_pinSizeSButton != null)
            {
                UiTheme.StyleFilterButton(_pinSizeSButton, _selectedPinSizePreset == PushpinSizePreset.Small);
                _pinSizeSButton.MinimumSize = new Size(34, 26);
            }
            if (_pinSizeMButton != null)
            {
                UiTheme.StyleFilterButton(_pinSizeMButton, _selectedPinSizePreset == PushpinSizePreset.Medium);
                _pinSizeMButton.MinimumSize = new Size(34, 26);
            }
            if (_pinSizeLButton != null)
            {
                UiTheme.StyleFilterButton(_pinSizeLButton, _selectedPinSizePreset == PushpinSizePreset.Large);
                _pinSizeLButton.MinimumSize = new Size(34, 26);
            }
        }

        private void SyncPinPreviewStateButtons()
        {
            if (_pinPreviewSelectedButton != null)
            {
                UiTheme.StyleFilterButton(_pinPreviewSelectedButton, _pinPreviewSelectedState);
                _pinPreviewSelectedButton.UseMnemonic = false;
                _pinPreviewSelectedButton.Height = 25;
                _pinPreviewSelectedButton.MinimumSize = new Size(64, 25);
                _pinPreviewSelectedButton.Margin = new Padding(0, 1, 4, 1);
                _pinPreviewSelectedButton.Padding = new Padding(8, 0, 8, 0);
            }
            if (_pinPreviewNormalButton != null)
            {
                UiTheme.StyleFilterButton(_pinPreviewNormalButton, !_pinPreviewSelectedState);
                _pinPreviewNormalButton.UseMnemonic = false;
                _pinPreviewNormalButton.Height = 25;
                _pinPreviewNormalButton.MinimumSize = new Size(60, 25);
                _pinPreviewNormalButton.Margin = new Padding(0, 1, 0, 1);
                _pinPreviewNormalButton.Padding = new Padding(8, 0, 8, 0);
            }
        }

        private void RefreshPushpinPreviewSurfaces()
        {
            if (_shapeLollipopLabel != null)
            {
                _shapeLollipopLabel.ForeColor = _selectedPinShapeStyle == PushpinShapeStyle.Lollipop ? UiTheme.BrandDark : UiTheme.Ink;
            }
            if (_shapeTeardropLabel != null)
            {
                _shapeTeardropLabel.ForeColor = _selectedPinShapeStyle == PushpinShapeStyle.Teardrop ? UiTheme.BrandDark : UiTheme.Ink;
            }
            if (_shapeHexagonLabel != null)
            {
                _shapeHexagonLabel.ForeColor = _selectedPinShapeStyle == PushpinShapeStyle.Hexagon ? UiTheme.BrandDark : UiTheme.Ink;
            }
            if (_shapePillLabel != null)
            {
                _shapePillLabel.ForeColor = _selectedPinShapeStyle == PushpinShapeStyle.Pill ? UiTheme.BrandDark : UiTheme.Ink;
            }

            _shapeLollipopCard?.Invalidate();
            _shapeTeardropCard?.Invalidate();
            _shapeHexagonCard?.Invalidate();
            _shapePillCard?.Invalidate();
            _pinPreviewCanvas?.Invalidate();
        }

        private void UpdateClashPreviewReadout()
        {
            if (_clashPreviewReadoutLabel == null)
            {
                return;
            }

            var dict = _selectedLanguage == AppLanguage.Thai ? StringsTh.All : StringsEn.All;
            _clashPreviewReadoutLabel.Text = _selectedIsolateMode == ClashIsolateMode.HideOthers
                ? dict["Settings.ClashPreviewModeHide"]
                : string.Format(CultureInfo.CurrentCulture, dict["Settings.ClashPreviewModeDim"], _selectedDimPercent);
        }

        private void UpdateResetButtonVisibilityAndText()
        {
            if (_resetDisplayButton == null || _tabControl == null)
            {
                return;
            }

            var dict = _selectedLanguage == AppLanguage.Thai ? StringsTh.All : StringsEn.All;
            if (_tabControl.SelectedTab == _displayTab)
            {
                _resetDisplayButton.Visible = true;
                _resetDisplayButton.Text = dict["Settings.ResetClashDefaults"];
            }
            else if (_tabControl.SelectedTab == _pushpinsTab)
            {
                _resetDisplayButton.Visible = true;
                _resetDisplayButton.Text = dict["Settings.ResetPushpinDefaults"];
            }
            else
            {
                _resetDisplayButton.Visible = false;
            }
        }

        private void SyncDisplayControlsFromState()
        {
            _updatingDisplayControls = true;
            try
            {
                _sideASwatch.BackColor = ParseDrawingColor(
                    _selectedSideAColorHex,
                    Color.FromArgb(0xEB, 0x38, 0x38));
                _sideAHexLabel.Text = _selectedSideAColorHex;

                _sideBSwatch.BackColor = ParseDrawingColor(
                    _selectedSideBColorHex,
                    Color.FromArgb(0x29, 0xB8, 0x57));
                _sideBHexLabel.Text = _selectedSideBColorHex;

                _hideOthersRadio.Checked = _selectedIsolateMode == ClashIsolateMode.HideOthers;
                _dimOthersRadio.Checked = _selectedIsolateMode == ClashIsolateMode.DimOthers;
                _dimTransparencyNumeric.Value = AppSettings.ClampDimTransparencyPercent(_selectedDimPercent);
                _dimTransparencyNumeric.Enabled = _selectedIsolateMode == ClashIsolateMode.DimOthers;

                _defaultShowPushpinsCheckBox.Checked = _selectedShowPushpins;
                SelectDistanceComboItem(_selectedPushpinDistance);

                if (_pinCrosshairCheckBox != null) _pinCrosshairCheckBox.Checked = _selectedPinShowCrosshair;
                if (_pinBillboardCheckBox != null) _pinBillboardCheckBox.Checked = _selectedPinBillboard;
                if (_pinLabelFormatComboBox != null && _pinLabelFormatComboBox.Items.Count == 3)
                {
                    int idx = (int)_selectedPinLabelFormat;
                    if (idx >= 0 && idx < 3 && _pinLabelFormatComboBox.SelectedIndex != idx)
                    {
                        _pinLabelFormatComboBox.SelectedIndex = idx;
                    }
                }

                if (_pinOpenSwatch != null) _pinOpenSwatch.BackColor = ParseDrawingColor(_selectedPinStatusOpenHex, Color.FromArgb(0xDC, 0x26, 0x26));
                if (_pinInProgressSwatch != null) _pinInProgressSwatch.BackColor = ParseDrawingColor(_selectedPinStatusInProgressHex, Color.FromArgb(0xEA, 0x58, 0x0C));
                if (_pinInReviewSwatch != null) _pinInReviewSwatch.BackColor = ParseDrawingColor(_selectedPinStatusInReviewHex, Color.FromArgb(0xCA, 0x8A, 0x04));
                if (_pinPendingSwatch != null) _pinPendingSwatch.BackColor = ParseDrawingColor(_selectedPinStatusPendingHex, Color.FromArgb(0x16, 0xA3, 0x4A));
                if (_pinClosedSwatch != null) _pinClosedSwatch.BackColor = ParseDrawingColor(_selectedPinStatusClosedHex, Color.FromArgb(0x64, 0x74, 0x8B));

                SyncPinSizeChipButtons();
                SyncPinPreviewStateButtons();
                UpdateClashPreviewReadout();
                _clashPreviewCanvas?.Invalidate();
                RefreshPushpinPreviewSurfaces();
            }
            finally
            {
                _updatingDisplayControls = false;
            }
        }

        private void SelectDistanceComboItem(double? distanceMeters)
        {
            if (_defaultDistanceComboBox.Items.Count == 0)
            {
                return;
            }

            int targetIndex = 0;
            if (distanceMeters.HasValue)
            {
                for (int i = 1; i < DistanceOptionValues.Length; i++)
                {
                    if (DistanceOptionValues[i].HasValue
                        && Math.Abs(DistanceOptionValues[i].Value - distanceMeters.Value) < 1e-6)
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }

            if (_defaultDistanceComboBox.SelectedIndex != targetIndex)
            {
                _defaultDistanceComboBox.SelectedIndex = targetIndex;
            }
        }

        private static Color ParseDrawingColor(string hex, Color fallback)
        {
            return AppSettings.TryParseHexColorBytes(hex, out byte r, out byte g, out byte b)
                ? Color.FromArgb(r, g, b)
                : fallback;
        }

        private static Control CreateSectionCard(
            out Label captionLabel,
            out TableLayoutPanel innerLayout)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                Padding = new Padding(12, 8, 12, 8)
            };
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            captionLabel = UiTheme.CreateFieldCaption(string.Empty);
            captionLabel.UseMnemonic = false;
            layout.Controls.Add(captionLabel, 0, 0);
            card.Controls.Add(layout);

            innerLayout = layout;
            return card;
        }

        private static Panel CreateLanguageOptionCard(
            string title,
            string subtitle,
            bool isRight,
            Action onSelect,
            out RadioButton radio)
        {
            var panel = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Fill,
                Margin = new Padding(isRight ? 5 : 0, 2, isRight ? 0 : 5, 2),
                Padding = new Padding(10, 8, 10, 8)
            };

            var r = new RadioButton
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                Location = new Point(10, 8),
                Text = title,
                UseMnemonic = false
            };
            var desc = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                BackColor = Color.Transparent,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Location = new Point(28, 32),
                Size = new Size(195, 36),
                Text = subtitle,
                UseMnemonic = false
            };

            panel.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, panel.ClientSize.Width - 1, panel.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(r.Checked ? UiTheme.Brand : UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            panel.Resize += (sender, args) =>
            {
                desc.Width = Math.Max(80, panel.ClientSize.Width - 36);
            };
            desc.Click += (sender, args) => onSelect?.Invoke();
            panel.Click += (sender, args) => onSelect?.Invoke();

            panel.Controls.Add(r);
            panel.Controls.Add(desc);
            radio = r;
            return panel;
        }

        private void SelectLanguage(AppLanguage language)
        {
            if (_updatingLanguageSelection)
            {
                return;
            }

            _updatingLanguageSelection = true;
            try
            {
                _selectedLanguage = language;
                bool isThai = language == AppLanguage.Thai;
                if (_englishRadio.Checked != !isThai)
                {
                    _englishRadio.Checked = !isThai;
                }

                if (_thaiRadio.Checked != isThai)
                {
                    _thaiRadio.Checked = isThai;
                }

                UpdatePreviewAndLabels();
            }
            finally
            {
                _updatingLanguageSelection = false;
            }
        }

        private void OpenCloudAccountFromSettings()
        {
#if BIM_REVIT_ADDIN
            const string host = "Revit";
#else
            const string host = "Navisworks";
#endif
            using (var dlg = new DesktopSignInForm(host))
            {
                dlg.ShowDialog(this);
                if (dlg.SessionChangedByDialog && DesktopAuthService.TryGetActiveSession(out var session))
                {
                    _updatingTeamControls = true;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(session.DisplayName))
                        {
                            _selectedUserDisplayName = session.DisplayName;
                            if (_teamDisplayNameTextBox != null) _teamDisplayNameTextBox.Text = session.DisplayName;
                        }
                        if (!string.IsNullOrWhiteSpace(session.Email))
                        {
                            _selectedUserEmail = session.Email;
                            if (_selfEmailTextBox != null) _selfEmailTextBox.Text = session.Email;
                        }
                    }
                    finally
                    {
                        _updatingTeamControls = false;
                    }
                }
            }

            UpdatePreviewAndLabels();
        }

        private void RefreshCloudAccountStripLabels(System.Collections.Generic.IReadOnlyDictionary<string, string> dict)
        {
            if (_cloudAccountStatusLabel == null)
            {
                return;
            }

            if (DesktopAuthService.TryGetActiveSession(out var session))
            {
                var roleSuffix = session.EffectiveIsSuperAdmin
                    ? " · ★ Super Admin (Locked)"
                    : string.Empty;
                _cloudAccountStatusLabel.Text = string.Format(
                    CultureInfo.CurrentCulture,
                    dict["Auth.SettingsSignedInFormat"],
                    session.Email,
                    roleSuffix);
                _cloudAccountStatusLabel.ForeColor = session.EffectiveIsSuperAdmin ? UiTheme.Gold : UiTheme.BrandDark;
            }
            else
            {
                _cloudAccountStatusLabel.Text = dict["Auth.SettingsNotSignedIn"];
                _cloudAccountStatusLabel.ForeColor = UiTheme.Ink2;
            }
        }

        private void UpdatePreviewAndLabels()
        {
            bool thai = _selectedLanguage == AppLanguage.Thai;
            var dict = thai ? StringsTh.All : StringsEn.All;

            Text = dict["Settings.WindowTitle"];
            _headingLabel.Text = dict["Settings.Heading"];
            _subheadingLabel.Text = dict["Settings.Subheading"];
            _generalTab.Text = dict["Settings.TabGeneral"];
            _displayTab.Text = dict["Settings.TabDisplay"];
            if (_pushpinsTab != null) _pushpinsTab.Text = dict["Settings.TabPushpins"];
            if (_teamTab != null) _teamTab.Text = dict["Settings.TabTeam"];

            if (_selfSectionLabel != null) _selfSectionLabel.Text = dict["Settings.UserSection"];
            if (_winUserLabel != null) _winUserLabel.Text = dict["Settings.WinUserLabel"];
            if (_teamDisplayNameLabel != null) _teamDisplayNameLabel.Text = dict["Settings.UserDisplayNameLabel"];
            if (_selfEmailLabel != null) _selfEmailLabel.Text = dict["Settings.UserEmailLabel"];
            if (_selfRoleLabel != null) _selfRoleLabel.Text = dict["Settings.UserRoleLabel"];
            if (_selfDeptLabel != null) _selfDeptLabel.Text = dict["Settings.UserDeptLabel"];
            if (_selfCodeLabel != null) _selfCodeLabel.Text = dict["Settings.UserCodeLabel"];
            if (_selfRoleComboBox != null) _toolTip.SetToolTip(_selfRoleComboBox, dict["Tip.TeamDir.RoleInput"]);
            if (_selfDeptTextBox != null) _toolTip.SetToolTip(_selfDeptTextBox, dict["Tip.TeamDir.DeptAuto"]);
            if (_selfCodeTextBox != null) _toolTip.SetToolTip(_selfCodeTextBox, dict["Tip.TeamDir.CodeInput"]);
            if (_teamDirectoryCaptionLabel != null) _teamDirectoryCaptionLabel.Text = dict["Settings.TabTeam"];
            if (_cloudAccountButton != null)
            {
                _cloudAccountButton.Text = dict["Auth.SettingsAccountButton"];
                _toolTip.SetToolTip(_cloudAccountButton, dict["Tip.Auth.SettingsAccount"]);
            }
            RefreshCloudAccountStripLabels(dict);
            if (_manageTeamButton != null) _manageTeamButton.Text = dict["Settings.ManageTeamButton"];
            if (_teamGovernanceHintLabel != null)
            {
#if BIM_REVIT_ADDIN
                _teamGovernanceHintLabel.Text = dict["Settings.RevitTeamLockHint"];
#else
                _teamGovernanceHintLabel.Text = TeamDirectoryService.IsCurrentUserAdmin(explicitSyncFolder: _teamSyncFolder)
                    ? dict["Settings.NavisTeamManageHint"]
                    : Loc.Text(
                        "Non-Admin mode: Full team management is locked to Team Admins. You can view the directory and edit only your own profile above.",
                        "โหมดสมาชิกทั่วไป (Non-Admin): การจัดการทำเนียบทีมและ Role ตั้งต้นล็อกไว้เฉพาะ Team Admin คุณสามารถดูรายชื่อและแก้ไขได้เฉพาะโปรไฟล์ของตัวเองด้านบน");
#endif
            }

            _langSectionLabel.Text = dict["Settings.LanguageSection"];
            _dateSectionLabel.Text = dict["Settings.DateSection"];
            if (_nwfSaveSectionLabel != null) _nwfSaveSectionLabel.Text = dict["Settings.NwfSaveSection"];
            if (_autoSaveEditorDraftCheckBox != null) _autoSaveEditorDraftCheckBox.Text = dict["Settings.AutoSaveEditorDraft"];
            _showLegacyOneDriveSyncCheckBox.Text = dict["Settings.ShowLegacyOneDriveSync"];
            _toolTip.SetToolTip(_showLegacyOneDriveSyncCheckBox, dict["Tip.Settings.ShowLegacyOneDriveSync"]);
#if !BIM_REVIT_ADDIN
            if (_showUnsavedNwfReminderCheckBox != null) _showUnsavedNwfReminderCheckBox.Text = dict["Settings.ShowUnsavedNwfReminder"];
            if (_autoSaveNwfEnabledCheckBox != null) _autoSaveNwfEnabledCheckBox.Text = dict["Settings.AutoSaveNwfEnabled"];
            if (_autoSaveNwfDelayLabel != null)
            {
                _autoSaveNwfDelayLabel.Text = dict["Settings.AutoSaveNwfDelayLabel"];
                _autoSaveNwfDelayLabel.Enabled = _selectedAutoSaveNwfEnabled;
            }
            if (_autoSaveNwfHintLabel != null) _autoSaveNwfHintLabel.Text = dict["Settings.AutoSaveNwfHint"];
#endif
            _previewSectionLabel.Text = dict["Settings.PreviewSection"];
            _gregorianRadio.Text = dict["Settings.DateGregorian"];
            _thaiBeRadio.Text = dict["Settings.DateThaiBE"];

            _clashSectionLabel.Text = dict["Settings.ClashSection"];
            _sideALabel.Text = dict["Settings.ClashSideAColor"];
            _sideBLabel.Text = dict["Settings.ClashSideBColor"];
            _sideAChooseButton.Text = dict["Settings.ChooseColor"];
            _sideBChooseButton.Text = dict["Settings.ChooseColor"];
            _isolateModeLabel.Text = dict["Settings.DefaultIsolateMode"];
            _hideOthersRadio.Text = dict["Settings.IsolateHide"];
            _dimOthersRadio.Text = dict["Settings.IsolateDim"];
            _dimTransparencyLabel.Text = dict["Settings.DimTransparency"];
            if (_clashPreviewSectionLabel != null) _clashPreviewSectionLabel.Text = dict["Settings.ClashPreviewSection"];
            UpdateClashPreviewReadout();

            if (_pinStyleSectionLabel != null) _pinStyleSectionLabel.Text = dict["Settings.PinStyleSection"];
            if (_shapeLollipopLabel != null) _shapeLollipopLabel.Text = dict["Settings.PinShapeLollipop"];
            if (_shapeTeardropLabel != null) _shapeTeardropLabel.Text = dict["Settings.PinShapeTeardrop"];
            if (_shapeHexagonLabel != null) _shapeHexagonLabel.Text = dict["Settings.PinShapeHexagon"];
            if (_shapePillLabel != null) _shapePillLabel.Text = dict["Settings.PinShapePill"];
            if (_pinSizeCaptionLabel != null) _pinSizeCaptionLabel.Text = dict["Settings.PinSizeLabel"];
            if (_pinLabelFormatCaptionLabel != null) _pinLabelFormatCaptionLabel.Text = dict["Settings.PinLabelFormatLabel"];
            if (_pinCrosshairCheckBox != null) _pinCrosshairCheckBox.Text = dict["Settings.PinCrosshairReticle"];
            if (_pinBillboardCheckBox != null) _pinBillboardCheckBox.Text = dict["Settings.PinBillboardCamera"];
            if (_pinStatusColorsLabel != null) _pinStatusColorsLabel.Text = dict["Settings.PinStatusColorsLabel"];
            if (_pinLivePreviewSectionLabel != null) _pinLivePreviewSectionLabel.Text = dict["Settings.PinLivePreviewSection"];
            if (_pinPreviewSelectedButton != null) _pinPreviewSelectedButton.Text = dict["Settings.PinPreviewSelected"];
            if (_pinPreviewNormalButton != null) _pinPreviewNormalButton.Text = dict["Settings.PinPreviewNormal"];
            if (_pinPreviewHintLabel != null) _pinPreviewHintLabel.Text = dict["Settings.PinPreviewHint"];

            _pushpinsSectionLabel.Text = dict["Settings.PushpinsSection"];
            _defaultShowPushpinsCheckBox.Text = dict["Settings.DefaultShowPushpins"];
            _defaultDistanceLabel.Text = dict["Settings.DefaultPushpinDistance"];

            _updatingDisplayControls = true;
            try
            {
                _defaultDistanceComboBox.Items.Clear();
                foreach (double? value in DistanceOptionValues)
                {
                    string itemText = value.HasValue
                        ? string.Format(CultureInfo.CurrentCulture, dict["Menu.View.DistanceMeters"], (int)value.Value)
                        : dict["Menu.View.DistanceAll"];
                    _defaultDistanceComboBox.Items.Add(itemText);
                }

                SelectDistanceComboItem(_selectedPushpinDistance);

                if (_pinLabelFormatComboBox != null)
                {
                    _pinLabelFormatComboBox.Items.Clear();
                    _pinLabelFormatComboBox.Items.Add(dict["Settings.PinLabelShort"]);
                    _pinLabelFormatComboBox.Items.Add(dict["Settings.PinLabelFull"]);
                    _pinLabelFormatComboBox.Items.Add(dict["Settings.PinLabelNone"]);
                    int fmtIdx = Math.Max(0, Math.Min(2, (int)_selectedPinLabelFormat));
                    _pinLabelFormatComboBox.SelectedIndex = fmtIdx;
                }

#if !BIM_REVIT_ADDIN
                if (_autoSaveNwfModeComboBox != null)
                {
                    _autoSaveNwfModeComboBox.Items.Clear();
                    _autoSaveNwfModeComboBox.Items.Add(dict["Settings.AutoSaveNwfMode15s"]);
                    _autoSaveNwfModeComboBox.Items.Add(dict["Settings.AutoSaveNwfMode30s"]);
                    _autoSaveNwfModeComboBox.Items.Add(dict["Settings.AutoSaveNwfMode60s"]);
                    _autoSaveNwfModeComboBox.Items.Add(dict["Settings.AutoSaveNwfModeBatchOnly"]);
                    int modeIdx = Math.Max(0, Math.Min(3, (int)_selectedAutoSaveNwfMode));
                    _autoSaveNwfModeComboBox.SelectedIndex = modeIdx;
                    _autoSaveNwfModeComboBox.Enabled = _selectedAutoSaveNwfEnabled;
                }
#endif
            }
            finally
            {
                _updatingDisplayControls = false;
            }

            _noteLabel.Text = dict["Settings.CompatibilityNote"];
            UpdateResetButtonVisibilityAndText();
            SyncPinPreviewStateButtons();
            _saveButton.Text = dict["Common.Save"];
            _cancelButton.Text = dict["Common.Cancel"];

            _englishCard.BackColor = !thai ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;
            _thaiCard.BackColor = thai ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;

            string statusText = dict["Enum.Status.InProgress"];
            string priorityText = dict["Enum.Priority.High"];
            _previewStatusPill.SetPill(
                statusText,
                UiTheme.GetStatusForeColor(IssueStatus.InProgress),
                UiTheme.GetStatusBackColor(IssueStatus.InProgress));
            _previewPriorityPill.SetPill(
                priorityText,
                UiTheme.GetPriorityForeColor(IssuePriority.High),
                UiTheme.GetPriorityBackColor(IssuePriority.High));

            DateTime sampleDate = DateTime.Today;
            int year = _selectedDateMode == DateCalendarMode.ThaiSystemBE
                ? sampleDate.Year + 543
                : sampleDate.Year;
            string dateStr = string.Format(
                CultureInfo.InvariantCulture,
                "{0:D2}/{1:D2}/{2:D4}",
                sampleDate.Day,
                sampleDate.Month,
                year);
            _previewMetaLabel.Text = string.Format(
                CultureInfo.CurrentCulture,
                "ISSUE-001 · {0} · {1}: {2}",
                dict["RootCause.DesignConflict"],
                dict["Detail.DueDate"],
                dateStr);

            Invalidate(true);
        }
    }
}
