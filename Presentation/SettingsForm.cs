using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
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
        private string _selectedUserDisplayName;
        private string _selectedSideAColorHex;
        private string _selectedSideBColorHex;
        private ClashIsolateMode _selectedIsolateMode;
        private int _selectedDimPercent;
        private bool _selectedShowPushpins;
        private double? _selectedPushpinDistance;
        private bool _updatingLanguageSelection;
        private bool _updatingDisplayControls;

        private TabControl _tabControl;
        private TabPage _generalTab;
        private TabPage _displayTab;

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
        private Label _userSectionLabel;
        private Label _userDisplayNameLabel;
        private TextBox _userDisplayNameTextBox;
        private Label _userDisplayNameHintLabel;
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

        private Label _pushpinsSectionLabel;
        private CheckBox _defaultShowPushpinsCheckBox;
        private Label _defaultDistanceLabel;
        private ComboBox _defaultDistanceComboBox;

        private Label _noteLabel;
        private Button _resetDisplayButton;
        private Button _saveButton;
        private Button _cancelButton;

        public AppSettings ResultSettings { get; private set; }

        public SettingsForm()
        {
            AppSettings current = Loc.GetCurrentSettings();
            _selectedLanguage = current.Language;
            _selectedDateMode = current.DateCalendarMode;
            _selectedUserDisplayName = current.UserDisplayName ?? string.Empty;
            _selectedSideAColorHex = current.ClashSideAColorHex;
            _selectedSideBColorHex = current.ClashSideBColorHex;
            _selectedIsolateMode = current.DefaultClashIsolateMode;
            _selectedDimPercent = current.ClashDimTransparencyPercent;
            _selectedShowPushpins = current.DefaultShowPushpins;
            _selectedPushpinDistance = current.DefaultPushpinDistanceMeters;

            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 650;
            Height = 650;
            DoubleBuffered = true;
            UiTheme.ApplyForm(this);

            BuildLayout();
            SyncDisplayControlsFromState();
            UpdatePreviewAndLabels();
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

            BuildGeneralTab(_generalTab);
            BuildDisplayTab(_displayTab);

            _tabControl.TabPages.Add(_generalTab);
            _tabControl.TabPages.Add(_displayTab);
            _tabControl.SelectedIndexChanged += (sender, args) =>
            {
                if (_resetDisplayButton != null)
                {
                    _resetDisplayButton.Visible = _tabControl.SelectedIndex == 1;
                }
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
                _selectedSideAColorHex = defaults.ClashSideAColorHex;
                _selectedSideBColorHex = defaults.ClashSideBColorHex;
                _selectedIsolateMode = defaults.DefaultClashIsolateMode;
                _selectedDimPercent = defaults.ClashDimTransparencyPercent;
                _selectedShowPushpins = defaults.DefaultShowPushpins;
                _selectedPushpinDistance = defaults.DefaultPushpinDistanceMeters;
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
                next.UserDisplayName = (_userDisplayNameTextBox?.Text ?? _selectedUserDisplayName ?? string.Empty).Trim();
                next.ClashSideAColorHex = _selectedSideAColorHex;
                next.ClashSideBColorHex = _selectedSideBColorHex;
                next.DefaultClashIsolateMode = _selectedIsolateMode;
                next.ClashDimTransparencyPercent = _selectedDimPercent;
                next.DefaultShowPushpins = _selectedShowPushpins;
                next.DefaultPushpinDistanceMeters = _selectedPushpinDistance;
                ResultSettings = next;
                Loc.ApplySettings(ResultSettings, persist: true);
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
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 4
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 128f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 94f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96f));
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

            // 3. User identity section
            var userCard = CreateSectionCard(out _userSectionLabel, out TableLayoutPanel userContainer);
            var userStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
                RowCount = 2
            };
            userStack.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            userStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            userStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            userStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _userDisplayNameLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 4, 8, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _userDisplayNameTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 2),
                MaxLength = 80,
                Text = _selectedUserDisplayName ?? string.Empty
            };
            UiTheme.StyleInput(_userDisplayNameTextBox);
            _userDisplayNameTextBox.TextChanged += (sender, args) =>
            {
                _selectedUserDisplayName = _userDisplayNameTextBox.Text ?? string.Empty;
                UpdateUserIdentityHint();
            };

            _userDisplayNameHintLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 3, 0, 0),
                TextAlign = ContentAlignment.TopLeft,
                UseMnemonic = false
            };

            userStack.Controls.Add(_userDisplayNameLabel, 0, 0);
            userStack.Controls.Add(_userDisplayNameTextBox, 1, 0);
            userStack.Controls.Add(_userDisplayNameHintLabel, 0, 1);
            userStack.SetColumnSpan(_userDisplayNameHintLabel, 2);
            userContainer.Controls.Add(userStack, 0, 1);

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
            layout.Controls.Add(userCard, 0, 2);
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
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 214f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // 1. Clash Highlighting card
            var clashCard = CreateSectionCard(out _clashSectionLabel, out TableLayoutPanel clashContainer);
            var clashBody = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 3
            };
            clashBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            clashBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 70f));
            clashBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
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
                Margin = new Padding(0, 6, 8, 0),
                RowCount = 2
            };
            isolatePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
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
                Margin = new Padding(0, 3, 14, 0),
                UseMnemonic = false
            };
            _dimOthersRadio = new RadioButton
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 3, 0, 0),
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
                Margin = new Padding(8, 6, 0, 0),
                RowCount = 2
            };
            dimPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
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
                Margin = new Padding(0, 2, 0, 0),
                Maximum = AppSettings.MaxClashDimTransparencyPercent,
                Minimum = AppSettings.MinClashDimTransparencyPercent,
                Width = 84
            };
            _dimTransparencyNumeric.ValueChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls)
                {
                    _selectedDimPercent = (int)_dimTransparencyNumeric.Value;
                }
            };
            dimPanel.Controls.Add(_dimTransparencyLabel, 0, 0);
            dimPanel.Controls.Add(_dimTransparencyNumeric, 0, 1);

            clashBody.Controls.Add(sideACard, 0, 0);
            clashBody.Controls.Add(sideBCard, 1, 0);
            clashBody.Controls.Add(isolatePanel, 0, 1);
            clashBody.Controls.Add(dimPanel, 1, 1);
            clashContainer.Controls.Add(clashBody, 0, 1);

            // 2. 3D Pushpins startup defaults card
            var pushpinCard = CreateSectionCard(out _pushpinsSectionLabel, out TableLayoutPanel pushpinContainer);
            var pushpinBody = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                RowCount = 2
            };
            pushpinBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            pushpinBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
            pushpinBody.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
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
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 4, 0, 0)
            };
            _defaultDistanceComboBox.SelectedIndexChanged += (sender, args) =>
            {
                if (!_updatingDisplayControls && _defaultDistanceComboBox.SelectedIndex >= 0
                    && _defaultDistanceComboBox.SelectedIndex < DistanceOptionValues.Length)
                {
                    _selectedPushpinDistance = DistanceOptionValues[_defaultDistanceComboBox.SelectedIndex];
                }
            };

            pushpinBody.Controls.Add(_defaultShowPushpinsCheckBox, 0, 0);
            pushpinBody.Controls.Add(_defaultDistanceLabel, 0, 1);
            pushpinBody.Controls.Add(_defaultDistanceComboBox, 1, 1);
            pushpinContainer.Controls.Add(pushpinBody, 0, 1);

            layout.Controls.Add(clashCard, 0, 0);
            layout.Controls.Add(pushpinCard, 0, 1);
            page.Controls.Add(layout);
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

        private void UpdatePreviewAndLabels()
        {
            bool thai = _selectedLanguage == AppLanguage.Thai;
            var dict = thai ? StringsTh.All : StringsEn.All;

            Text = dict["Settings.WindowTitle"];
            _headingLabel.Text = dict["Settings.Heading"];
            _subheadingLabel.Text = dict["Settings.Subheading"];
            _generalTab.Text = dict["Settings.TabGeneral"];
            _displayTab.Text = dict["Settings.TabDisplay"];

            _langSectionLabel.Text = dict["Settings.LanguageSection"];
            _dateSectionLabel.Text = dict["Settings.DateSection"];
            _userSectionLabel.Text = dict["Settings.UserSection"];
            _userDisplayNameLabel.Text = dict["Settings.UserDisplayNameLabel"];
            _previewSectionLabel.Text = dict["Settings.PreviewSection"];
            _gregorianRadio.Text = dict["Settings.DateGregorian"];
            _thaiBeRadio.Text = dict["Settings.DateThaiBE"];
            UpdateUserIdentityHint();

            _clashSectionLabel.Text = dict["Settings.ClashSection"];
            _sideALabel.Text = dict["Settings.ClashSideAColor"];
            _sideBLabel.Text = dict["Settings.ClashSideBColor"];
            _sideAChooseButton.Text = dict["Settings.ChooseColor"];
            _sideBChooseButton.Text = dict["Settings.ChooseColor"];
            _isolateModeLabel.Text = dict["Settings.DefaultIsolateMode"];
            _hideOthersRadio.Text = dict["Settings.IsolateHide"];
            _dimOthersRadio.Text = dict["Settings.IsolateDim"];
            _dimTransparencyLabel.Text = dict["Settings.DimTransparency"];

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
            }
            finally
            {
                _updatingDisplayControls = false;
            }

            _noteLabel.Text = dict["Settings.CompatibilityNote"];
            _resetDisplayButton.Text = dict["Settings.ResetDisplayDefaults"];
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

        private void UpdateUserIdentityHint()
        {
            if (_userDisplayNameHintLabel == null)
            {
                return;
            }

            bool thai = _selectedLanguage == AppLanguage.Thai;
            var dict = thai ? StringsTh.All : StringsEn.All;
            var typed = (_userDisplayNameTextBox?.Text ?? _selectedUserDisplayName ?? string.Empty).Trim();
            var winUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "User" : Environment.UserName.Trim();
            var effective = string.IsNullOrWhiteSpace(typed) ? winUser : typed;
            _userDisplayNameHintLabel.Text = string.Format(
                CultureInfo.CurrentCulture,
                dict["Settings.UserDisplayNameHint"],
                effective,
                winUser);
        }
    }
}
