using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class BatchClashImportForm : Form
    {
        private const int EmSetCueBanner = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int msg,
            IntPtr wParam,
            string lParam);

        private sealed class ClashTestOption
        {
            public ClashTestOption(Guid testGuid, string displayName)
            {
                TestGuid = testGuid;
                DisplayName = displayName;
            }

            public Guid TestGuid { get; }
            public string DisplayName { get; }

            public override string ToString()
            {
                return DisplayName;
            }
        }

        private sealed class StatusOption
        {
            public StatusOption(IssueStatus value)
            {
                Value = value;
            }

            public IssueStatus Value { get; }

            public override string ToString()
            {
                return IssueStatusDisplay.GetDisplayName(Value);
            }
        }

        private readonly Document _document;
        private readonly IssueDatabase _database;
        private readonly string _teamSyncFolder;
        private readonly BindingSource _bindingSource = new BindingSource();

        private readonly ComboBox _testSelector;
        private readonly ComboBox _groupingSelector;
        private readonly CheckBox _hideImportedCheckBox;

        private readonly CheckBox _statusNewCheckBox;
        private readonly CheckBox _statusActiveCheckBox;
        private readonly CheckBox _statusReviewedCheckBox;
        private readonly CheckBox _statusApprovedCheckBox;
        private readonly CheckBox _statusResolvedCheckBox;
        private readonly Button _selectAllButton;
        private readonly Button _selectNoneButton;
        private readonly Label _summaryLabel;

        private readonly DataGridView _grid;

        private readonly ComboBox _issueStatusSelector;
        private readonly ComboBox _prioritySelector;
        private readonly TextBox _assigneeTextBox;
        private readonly Button _pickAssigneeButton;
        private readonly CheckBox _applyAutoAssignRulesCheck;
        private readonly Button _autoAssignRulesButton;
        private readonly bool _canEditAutoAssignRules;
        private readonly ToolTip _autoAssignToolTip = new ToolTip();
        private readonly TextBox _watchersTextBox;
        private readonly Button _pickWatchersButton;
        private readonly CheckBox _dueDateCheckBox;
        private readonly DateTimePicker _dueDatePicker;
        private readonly CheckBox _captureViewpointCheckBox;
        private ContextMenuStrip _assigneePickerMenu;
        private ContextMenuStrip _watchersPickerMenu;

        private readonly ProgressBar _progressBar;
        private readonly Label _progressLabel;
        private readonly Button _importButton;
        private readonly Button _cancelButton;

        private List<ClashImportCandidate> _allCandidates = new List<ClashImportCandidate>();
        private List<ClashImportCandidate> _visibleCandidates = new List<ClashImportCandidate>();
        private readonly List<Guid> _modifiedViewpointIssueIds = new List<Guid>();
        private bool _isLoading;
        private bool _isImporting;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isImporting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }

            base.OnFormClosing(e);
        }

        public int ImportedCount { get; private set; }
        public IReadOnlyList<Guid> ModifiedViewpointIssueIds => _modifiedViewpointIssueIds.AsReadOnly();

        public BatchClashImportForm(Document document, IssueDatabase database, string teamSyncFolder = null)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _teamSyncFolder = teamSyncFolder;
            if (TeamDirectoryService.IsCloudScope(_teamSyncFolder))
            {
                var directory = TeamDirectoryService.Load(_teamSyncFolder);
                _canEditAutoAssignRules = directory.CloudSchemaReady && TeamDirectoryService.IsCurrentUserAdmin(directory, _teamSyncFolder);
            }
            else
            {
                _canEditAutoAssignRules = true;
            }

            Text = Loc.Text(
                "Clashes to Issues — Batch Convert (BIM Track Workflow)",
                "แปลง Clash เป็นประเด็นแบบกลุ่ม (Batch Import)");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1040;
            Height = 640;
            MinimumSize = new Size(820, 500);
            UiTheme.ApplyForm(this);

            _testSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 240
            };
            UiTheme.StyleInput(_testSelector);

            _groupingSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 210
            };
            _groupingSelector.Items.Add(Loc.Text("Groups & Ungrouped Clashes", "กลุ่ม Clash และรายการเดี่ยว"));
            _groupingSelector.Items.Add(Loc.Text("Groups Only", "เฉพาะกลุ่ม Clash"));
            _groupingSelector.Items.Add(Loc.Text("All Individual Clashes", "รายการ Clash เดี่ยวทั้งหมด"));
            _groupingSelector.SelectedIndex = 0;
            UiTheme.StyleInput(_groupingSelector);

            _hideImportedCheckBox = new CheckBox
            {
                Text = Loc.Text("Hide already imported", "ซ่อนรายการที่นำเข้าแล้ว"),
                AutoSize = true,
                Checked = true,
                ForeColor = UiTheme.Ink
            };

            _statusNewCheckBox = CreateStatusCheckBox("New", true);
            _statusActiveCheckBox = CreateStatusCheckBox("Active", true);
            _statusReviewedCheckBox = CreateStatusCheckBox("Reviewed", true);
            _statusApprovedCheckBox = CreateStatusCheckBox("Approved", false);
            _statusResolvedCheckBox = CreateStatusCheckBox("Resolved", false);

            _selectAllButton = new Button { Text = Loc.Text("Select All", "เลือกทั้งหมด") };
            UiTheme.StyleFilterButton(_selectAllButton, false);

            _selectNoneButton = new Button { Text = Loc.Text("Select None", "ไม่เลือกเลย") };
            UiTheme.StyleFilterButton(_selectNoneButton, false);

            _summaryLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _grid = CreateCandidatesGrid();

            _issueStatusSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 120
            };
            foreach (IssueStatus status in Enum.GetValues(typeof(IssueStatus)))
            {
                _issueStatusSelector.Items.Add(new StatusOption(status));
            }
            _issueStatusSelector.SelectedIndex = 0;
            UiTheme.StyleInput(_issueStatusSelector);

            _prioritySelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FormattingEnabled = true,
                Width = 105
            };
            _prioritySelector.Format += (s, e) =>
            {
                if (e.ListItem is IssuePriority priority)
                {
                    e.Value = Loc.Priority(priority);
                }
            };
            foreach (IssuePriority priority in Enum.GetValues(typeof(IssuePriority)))
            {
                _prioritySelector.Items.Add(priority);
            }
            _prioritySelector.SelectedItem = IssuePriority.Normal;
            UiTheme.StyleInput(_prioritySelector);

            _assigneeTextBox = new TextBox { Width = 145 };
            UiTheme.StyleInput(_assigneeTextBox);
            _assigneeTextBox.HandleCreated += (s, e) =>
                SendMessage(
                    _assigneeTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Text("Keep clash assignee", "ใช้ผู้รับผิดชอบจาก Clash"));
            _pickAssigneeButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickAssigneeButton.Click += (s, e) =>
            {
                TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                    ref _assigneePickerMenu,
                    _pickAssigneeButton,
                    _assigneeTextBox.Text,
                    GetKnownTeamNames(),
                    (matched, name) => _assigneeTextBox.Text = name,
                    includeClearOption: true,
                    clearLabel: Loc.Text("Keep clash assignee", "ใช้ผู้รับผิดชอบจาก Clash"));
            };

            _applyAutoAssignRulesCheck = new CheckBox
            {
                Text = Loc.Get("AutoAssign.ApplyCheck"),
                AutoSize = true,
                Checked = true,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont
            };
            _applyAutoAssignRulesCheck.CheckedChanged += (s, e) => UpdateSummaryAndButtons();

            _autoAssignRulesButton = new Button
            {
                Text = "⚙ " + Loc.Get("AutoAssign.RulesButton"),
                AutoSize = true,
                UseMnemonic = false,
                Enabled = _canEditAutoAssignRules
            };
            UiTheme.StyleActionButton(_autoAssignRulesButton);
            UiTheme.ConfigureRichToolTip(_autoAssignToolTip);
            _autoAssignToolTip.SetToolTip(_autoAssignRulesButton, Loc.Get("Tip.TeamDir.CloudAutoAssignRules"));
            _autoAssignRulesButton.Click += AutoAssignRulesButton_Click;

            _watchersTextBox = new TextBox { Width = 155 };
            UiTheme.StyleInput(_watchersTextBox);
            _watchersTextBox.HandleCreated += (s, e) =>
                SendMessage(
                    _watchersTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Text("Optional watchers", "ผู้ติดตาม (ถ้ามี)"));
            _pickWatchersButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickWatchersButton.Click += (s, e) =>
            {
                TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                    ref _watchersPickerMenu,
                    _pickWatchersButton,
                    () => _watchersTextBox.Text,
                    updated => _watchersTextBox.Text = updated,
                    GetKnownTeamNames(),
                    _teamSyncFolder);
            };

            _dueDateCheckBox = new CheckBox
            {
                Text = Loc.Text("Due Date:", "กำหนดเสร็จ:"),
                AutoSize = true,
                Checked = false,
                ForeColor = UiTheme.Ink
            };

            _dueDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Width = 110,
                Enabled = false,
                Value = DateTime.Today.AddDays(7)
            };

            _captureViewpointCheckBox = new CheckBox
            {
                Text = Loc.Text("Capture 3D snapshot & save Viewpoint", "บันทึกรูปภาพ 3D และสร้าง Viewpoint"),
                AutoSize = true,
                Checked = true,
                ForeColor = UiTheme.Ink
            };

            _progressBar = new ProgressBar
            {
                Width = 220,
                Height = 18,
                Visible = false,
                Style = ProgressBarStyle.Continuous
            };

            _progressLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = string.Empty
            };

            _importButton = new Button
            {
                Text = Loc.Text("Import Selected (0)", "นำเข้าที่เลือก (0)"),
                Enabled = false
            };
            UiTheme.StylePrimaryButton(_importButton);

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(_cancelButton);

            BuildLayout();
            WireEvents();
            PopulateTests();
            ReloadCandidatesFromDocument();
        }

        private static CheckBox CreateStatusCheckBox(string text, bool isChecked)
        {
            return new CheckBox
            {
                Text = text,
                AutoSize = true,
                Checked = isChecked,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                Margin = new Padding(0, 4, 8, 0)
            };
        }

        private void BuildLayout()
        {
            var topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 84,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 8, 12, 6)
            };
            topPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topPanel.ClientSize);

            var topTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

            var row1 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            row1.Controls.Add(CreateInlineLabel(Loc.Text("Clash Test:", "ชุดทดสอบ Clash:")));
            _testSelector.Margin = new Padding(0, 2, 16, 0);
            row1.Controls.Add(_testSelector);

            row1.Controls.Add(CreateInlineLabel(Loc.Text("Grouping:", "การจัดกลุ่ม:")));
            _groupingSelector.Margin = new Padding(0, 2, 16, 0);
            row1.Controls.Add(_groupingSelector);

            _hideImportedCheckBox.Margin = new Padding(0, 5, 0, 0);
            row1.Controls.Add(_hideImportedCheckBox);

            var row2Table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            row2Table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row2Table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var statusFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            statusFlow.Controls.Add(CreateInlineLabel(Loc.Text("Clash Status:", "สถานะ Clash:")));
            statusFlow.Controls.Add(_statusNewCheckBox);
            statusFlow.Controls.Add(_statusActiveCheckBox);
            statusFlow.Controls.Add(_statusReviewedCheckBox);
            statusFlow.Controls.Add(_statusApprovedCheckBox);
            statusFlow.Controls.Add(_statusResolvedCheckBox);
            _summaryLabel.Margin = new Padding(12, 5, 0, 0);
            statusFlow.Controls.Add(_summaryLabel);

            var selectionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _selectAllButton.Margin = new Padding(0, 1, 4, 0);
            _selectNoneButton.Margin = new Padding(0, 1, 0, 0);
            selectionFlow.Controls.Add(_selectAllButton);
            selectionFlow.Controls.Add(_selectNoneButton);

            row2Table.Controls.Add(statusFlow, 0, 0);
            row2Table.Controls.Add(selectionFlow, 1, 0);

            topTable.Controls.Add(row1, 0, 0);
            topTable.Controls.Add(row2Table, 0, 1);
            topPanel.Controls.Add(topTable);

            var bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 136,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 8, 12, 10)
            };
            bottomPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, bottomPanel.ClientSize.Width, 0);
                }
            };

            var bottomTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Surface
            };
            bottomTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            bottomTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            bottomTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            var defaultsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            defaultsFlow.Controls.Add(CreateInlineLabel(Loc.Text("Issue Status:", "สถานะประเด็น:")));
            _issueStatusSelector.Margin = new Padding(0, 3, 12, 0);
            defaultsFlow.Controls.Add(_issueStatusSelector);

            defaultsFlow.Controls.Add(CreateInlineLabel(Loc.Text("Priority:", "ความสำคัญ:")));
            _prioritySelector.Margin = new Padding(0, 3, 12, 0);
            defaultsFlow.Controls.Add(_prioritySelector);

            defaultsFlow.Controls.Add(CreateInlineLabel(Loc.Text("Default Assignee:", "ผู้รับผิดชอบเริ่มต้น:")));
            _assigneeTextBox.Margin = new Padding(0, 3, 4, 0);
            defaultsFlow.Controls.Add(_assigneeTextBox);
            _pickAssigneeButton.Margin = new Padding(0, 3, 12, 0);
            defaultsFlow.Controls.Add(_pickAssigneeButton);

            _applyAutoAssignRulesCheck.Margin = new Padding(0, 6, 6, 0);
            defaultsFlow.Controls.Add(_applyAutoAssignRulesCheck);
            _autoAssignRulesButton.Margin = new Padding(0, 3, 0, 0);
            defaultsFlow.Controls.Add(_autoAssignRulesButton);

            var defaultsRow2Flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            defaultsRow2Flow.Controls.Add(CreateInlineLabel(Loc.Get("Editor.FieldWatchers") + ":"));
            _watchersTextBox.Margin = new Padding(0, 3, 4, 0);
            defaultsRow2Flow.Controls.Add(_watchersTextBox);
            _pickWatchersButton.Margin = new Padding(0, 3, 14, 0);
            defaultsRow2Flow.Controls.Add(_pickWatchersButton);

            _dueDateCheckBox.Margin = new Padding(0, 6, 4, 0);
            defaultsRow2Flow.Controls.Add(_dueDateCheckBox);
            _dueDatePicker.Margin = new Padding(0, 3, 14, 0);
            defaultsRow2Flow.Controls.Add(_dueDatePicker);

            _captureViewpointCheckBox.Margin = new Padding(0, 6, 0, 0);
            defaultsRow2Flow.Controls.Add(_captureViewpointCheckBox);

            var actionsTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            actionsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionsTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var progressFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _progressBar.Margin = new Padding(0, 10, 10, 0);
            _progressLabel.Margin = new Padding(0, 11, 0, 0);
            progressFlow.Controls.Add(_progressBar);
            progressFlow.Controls.Add(_progressLabel);

            var buttonsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _cancelButton.Margin = new Padding(6, 5, 0, 0);
            _importButton.Margin = new Padding(0, 5, 0, 0);
            UiTheme.AlignButtonRow(_importButton, _cancelButton);
            buttonsFlow.Controls.Add(_cancelButton);
            buttonsFlow.Controls.Add(_importButton);

            actionsTable.Controls.Add(progressFlow, 0, 0);
            actionsTable.Controls.Add(buttonsFlow, 1, 0);

            bottomTable.Controls.Add(defaultsFlow, 0, 0);
            bottomTable.Controls.Add(defaultsRow2Flow, 0, 1);
            bottomTable.Controls.Add(actionsTable, 0, 2);
            bottomPanel.Controls.Add(bottomTable);

            var gridHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0),
                BackColor = UiTheme.Surface
            };
            gridHost.Controls.Add(_grid);

            Controls.Add(gridHost);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            CancelButton = _cancelButton;
        }

        private static Label CreateInlineLabel(string text)
        {
            return new Label
            {
                AutoSize = true,
                Text = text,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 6, 6, 0)
            };
        }

        private DataGridView CreateCandidatesGrid()
        {
            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                BackColor = UiTheme.Surface,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 32,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    Alignment = DataGridViewContentAlignment.MiddleLeft,
                    BackColor = UiTheme.SurfaceAlt,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink3,
                    Padding = new Padding(6, 0, 0, 0),
                    SelectionBackColor = UiTheme.SurfaceAlt,
                    SelectionForeColor = UiTheme.Ink3
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = UiTheme.Surface,
                    Font = UiTheme.BodyFont,
                    ForeColor = UiTheme.Ink,
                    Padding = new Padding(6, 0, 0, 0),
                    SelectionBackColor = UiTheme.BrandSoft,
                    SelectionForeColor = UiTheme.Ink
                },
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = UiTheme.RowAlternate,
                    SelectionBackColor = UiTheme.BrandSoft,
                    SelectionForeColor = UiTheme.Ink
                },
                Dock = DockStyle.Fill,
                EnableHeadersVisualStyles = false,
                GridColor = UiTheme.Line,
                MultiSelect = false,
                ReadOnly = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowTemplate = { Height = 28 },
                DataSource = _bindingSource
            };

            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "IsSelected",
                HeaderText = "",
                DataPropertyName = nameof(ClashImportCandidate.IsSelected),
                Width = 36,
                ReadOnly = false,
                Resizable = DataGridViewTriState.False
            });
            grid.Columns.Add(CreateTextColumn(Loc.Text("Type", "ประเภท"), nameof(ClashImportCandidate.TypeDisplay), 88));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Test", "ชุดทดสอบ Clash"), nameof(ClashImportCandidate.TestName), 150));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash / Group Name", "ชื่อ Clash / กลุ่ม"), nameof(ClashImportCandidate.Title), 175));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Status", "สถานะ Clash"), nameof(ClashImportCandidate.ClashStatusDisplay), 90));
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.Level"), nameof(ClashImportCandidate.Level), 100));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Grid Location", "ตำแหน่งกริด"), nameof(ClashImportCandidate.Location), 105));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Distance", "ระยะชน"), nameof(ClashImportCandidate.DistanceDisplay), 76));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Assignee", "ผู้รับผิดชอบ Clash"), nameof(ClashImportCandidate.ClashAssignee), 105));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Import Status", "สถานะนำเข้า"), nameof(ClashImportCandidate.StateDisplay), 115));

            return grid;
        }

        private static DataGridViewTextBoxColumn CreateTextColumn(
            string headerText,
            string dataPropertyName,
            int width)
        {
            return new DataGridViewTextBoxColumn
            {
                Name = dataPropertyName,
                HeaderText = headerText,
                DataPropertyName = dataPropertyName,
                Width = width,
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.Automatic
            };
        }

        private void WireEvents()
        {
            _testSelector.SelectedIndexChanged += (s, e) =>
            {
                if (!_isLoading) ReloadCandidatesFromDocument();
            };
            _groupingSelector.SelectedIndexChanged += (s, e) =>
            {
                if (!_isLoading) ReloadCandidatesFromDocument();
            };

            _hideImportedCheckBox.CheckedChanged += (s, e) => ApplyFilter();
            _statusNewCheckBox.CheckedChanged += (s, e) => ApplyFilter();
            _statusActiveCheckBox.CheckedChanged += (s, e) => ApplyFilter();
            _statusReviewedCheckBox.CheckedChanged += (s, e) => ApplyFilter();
            _statusApprovedCheckBox.CheckedChanged += (s, e) => ApplyFilter();
            _statusResolvedCheckBox.CheckedChanged += (s, e) => ApplyFilter();

            _selectAllButton.Click += (s, e) => SetAllVisibleSelected(true);
            _selectNoneButton.Click += (s, e) => SetAllVisibleSelected(false);

            _dueDateCheckBox.CheckedChanged += (s, e) =>
                _dueDatePicker.Enabled = _dueDateCheckBox.Checked;

            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                {
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };

            _grid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                {
                    UpdateSummaryAndButtons();
                }
            };

            _grid.CellBeginEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _visibleCandidates.Count)
                {
                    return;
                }

                if (_visibleCandidates[e.RowIndex].IsAlreadyImported)
                {
                    e.Cancel = true;
                }
            };

            _grid.CellFormatting += Grid_CellFormatting;
            _importButton.Click += ImportButton_Click;
        }

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _visibleCandidates.Count)
            {
                return;
            }

            var candidate = _visibleCandidates[e.RowIndex];
            if (candidate.IsAlreadyImported)
            {
                e.CellStyle.ForeColor = UiTheme.Ink3;
                e.CellStyle.SelectionForeColor = UiTheme.Ink3;
            }
            else if (string.Equals(
                _grid.Columns[e.ColumnIndex].Name,
                nameof(ClashImportCandidate.StateDisplay),
                StringComparison.Ordinal))
            {
                e.CellStyle.ForeColor = UiTheme.Success;
            }
        }

        private void PopulateTests()
        {
            _isLoading = true;
            try
            {
                _testSelector.Items.Clear();
                _testSelector.Items.Add(new ClashTestOption(Guid.Empty, Loc.Text("All Clash Tests", "ชุดทดสอบ Clash ทั้งหมด")));

                var tests = ClashIntegrationService.GetClashTests(_document);
                foreach (var test in tests)
                {
                    var name = string.IsNullOrWhiteSpace(test.DisplayName)
                        ? "Clash Test"
                        : test.DisplayName.Trim();
                    _testSelector.Items.Add(new ClashTestOption(test.Guid, name));
                }

                _testSelector.SelectedIndex = 0;
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void ReloadCandidatesFromDocument()
        {
            var selectedTest = _testSelector.SelectedItem as ClashTestOption;
            Guid? filterGuid = selectedTest == null || selectedTest.TestGuid == Guid.Empty
                ? (Guid?)null
                : selectedTest.TestGuid;

            var groupingMode = (ClashGroupingMode)Math.Max(0, _groupingSelector.SelectedIndex);

            Cursor = Cursors.WaitCursor;
            try
            {
                _allCandidates = ClashIntegrationService
                    .LoadCandidates(_document, _database, filterGuid, groupingMode)
                    .ToList();
                ApplyFilter();
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void ApplyFilter()
        {
            var hideImported = _hideImportedCheckBox.Checked;
            var filtered = new List<ClashImportCandidate>();

            foreach (var candidate in _allCandidates)
            {
                if (hideImported && candidate.IsAlreadyImported)
                {
                    continue;
                }

                if (!MatchesStatusFilter(candidate.ClashStatus))
                {
                    continue;
                }

                filtered.Add(candidate);
            }

            _visibleCandidates = filtered;
            _bindingSource.DataSource = new BindingList<ClashImportCandidate>(_visibleCandidates);
            UpdateSummaryAndButtons();
        }

        private bool MatchesStatusFilter(ClashResultStatus status)
        {
            switch (status)
            {
                case ClashResultStatus.New:
                    return _statusNewCheckBox.Checked;
                case ClashResultStatus.Active:
                    return _statusActiveCheckBox.Checked;
                case ClashResultStatus.Reviewed:
                    return _statusReviewedCheckBox.Checked;
                case ClashResultStatus.Approved:
                    return _statusApprovedCheckBox.Checked;
                case ClashResultStatus.Resolved:
                    return _statusResolvedCheckBox.Checked;
                default:
                    return true;
            }
        }

        private void SetAllVisibleSelected(bool selected)
        {
            foreach (var candidate in _visibleCandidates)
            {
                if (!candidate.IsAlreadyImported)
                {
                    candidate.IsSelected = selected;
                }
            }

            _grid.Refresh();
            UpdateSummaryAndButtons();
        }

        private void UpdateSummaryAndButtons()
        {
            var selectedCount = _visibleCandidates.Count(c => c.IsSelected && !c.IsAlreadyImported);
            var alreadyImportedCount = _allCandidates.Count(c => c.IsAlreadyImported);
            var matchedByRule = 0;
            if (_applyAutoAssignRulesCheck != null && _applyAutoAssignRulesCheck.Checked && selectedCount > 0)
            {
                try
                {
                    var activeRules = TeamDirectoryService.Load(_teamSyncFolder).AutoAssignRules;
                    matchedByRule = _visibleCandidates.Count(c =>
                        c.IsSelected && !c.IsAlreadyImported && ClashAutoAssignMatcher.Match(c.TestName, activeRules) != null);
                }
                catch
                {
                    matchedByRule = 0;
                }
            }

            var baseSummary = Loc.TextFormat(
                "Showing {0} items · {1} selected · {2} already imported",
                "แสดง {0} รายการ · เลือก {1} รายการ · นำเข้าแล้ว {2} รายการ",
                _visibleCandidates.Count,
                selectedCount,
                alreadyImportedCount);
            _summaryLabel.Text = matchedByRule > 0
                ? baseSummary + " · " + Loc.Format("AutoAssign.MatchedSummary", matchedByRule)
                : baseSummary;

            _importButton.Text = Loc.TextFormat(
                "Import Selected ({0})",
                "นำเข้าที่เลือก ({0})",
                selectedCount);
            _importButton.Enabled = selectedCount > 0;
        }

        private void AutoAssignRulesButton_Click(object sender, EventArgs e)
        {
            var testNames = _allCandidates
                .Select(c => c.TestName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            using (var dlg = new ClashAutoAssignRulesForm(_teamSyncFolder, testNames))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    UpdateSummaryAndButtons();
                }
            }
        }

        private IReadOnlyList<string> GetKnownTeamNames()
        {
            var issues = _database.GetAll();
            return Issue.NormalizeWatchers(
                issues.Select(i => i.Assignee)
                    .Concat(issues.SelectMany(i => i.Watchers ?? Array.Empty<string>()))
                    .Concat(_allCandidates.Select(c => c.ClashAssignee)));
        }

        private void SetControlsBusy(bool busy)
        {
            _testSelector.Enabled = !busy;
            _groupingSelector.Enabled = !busy;
            _hideImportedCheckBox.Enabled = !busy;
            _statusNewCheckBox.Enabled = !busy;
            _statusActiveCheckBox.Enabled = !busy;
            _statusReviewedCheckBox.Enabled = !busy;
            _statusApprovedCheckBox.Enabled = !busy;
            _statusResolvedCheckBox.Enabled = !busy;
            _selectAllButton.Enabled = !busy;
            _selectNoneButton.Enabled = !busy;
            _grid.Enabled = !busy;
            _issueStatusSelector.Enabled = !busy;
            _prioritySelector.Enabled = !busy;
            _assigneeTextBox.Enabled = !busy;
            _pickAssigneeButton.Enabled = !busy;
            if (_applyAutoAssignRulesCheck != null) _applyAutoAssignRulesCheck.Enabled = !busy;
            if (_autoAssignRulesButton != null) _autoAssignRulesButton.Enabled = !busy && _canEditAutoAssignRules;
            _watchersTextBox.Enabled = !busy;
            _pickWatchersButton.Enabled = !busy;
            _dueDateCheckBox.Enabled = !busy;
            _dueDatePicker.Enabled = !busy && _dueDateCheckBox.Checked;
            _captureViewpointCheckBox.Enabled = !busy;
            _importButton.Enabled = !busy && _visibleCandidates.Any(c => c.IsSelected && !c.IsAlreadyImported);
            _cancelButton.Enabled = !busy;
            _progressBar.Visible = busy;
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            if (_isImporting || IsDisposed || Disposing)
            {
                return;
            }

            var selected = _visibleCandidates
                .Where(c => c.IsSelected && !c.IsAlreadyImported)
                .ToList();

            if (selected.Count == 0)
            {
                return;
            }

            var deletedMatches = selected
                .Where(c => _database.FindDeletedSourceTombstone(IssueSourceType.Clash, c.SourceReference) != null)
                .ToList();
            var allowDeletedReuse = false;
            if (deletedMatches.Count > 0)
            {
                var choice = MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "{0} selected clash item(s) previously had deleted issues.{1}Yes: Create new issues for them too.{1}No: Skip previously deleted items and import the rest.",
                        "มีรายการ Clash ที่เลือก {0} รายการที่เคยถูกลบประเด็นไปแล้ว{1}Yes: สร้างประเด็นใหม่สำหรับรายการเหล่านั้นด้วย{1}No: ข้ามรายการที่เคยลบและนำเข้าเฉพาะรายการอื่น",
                        deletedMatches.Count,
                        Environment.NewLine),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);
                if (choice == DialogResult.Cancel)
                {
                    return;
                }

                allowDeletedReuse = choice == DialogResult.Yes;
                if (!allowDeletedReuse)
                {
                    var deletedSet = new HashSet<ClashImportCandidate>(deletedMatches);
                    foreach (var item in deletedMatches)
                    {
                        item.IsSelected = false;
                    }

                    selected = selected.Where(c => !deletedSet.Contains(c)).ToList();
                    if (selected.Count == 0)
                    {
                        _grid.Refresh();
                        UpdateSummaryAndButtons();
                        return;
                    }
                }
            }

            var statusOption = _issueStatusSelector.SelectedItem as StatusOption;
            var defaultStatus = statusOption != null ? statusOption.Value : IssueStatus.Open;
            var defaultPriority = _prioritySelector.SelectedItem is IssuePriority priority
                ? priority
                : IssuePriority.Normal;
            var overrideAssignee = string.IsNullOrWhiteSpace(_assigneeTextBox.Text)
                ? null
                : _assigneeTextBox.Text.Trim();
            DateTime? dueDate = _dueDateCheckBox.Checked ? _dueDatePicker.Value.Date : (DateTime?)null;
            var captureViewpoint = _captureViewpointCheckBox.Checked;

            var warnings = new List<string>();
            var imported = 0;
            _modifiedViewpointIssueIds.Clear();

            _isImporting = true;
            SetControlsBusy(true);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = selected.Count;
            _progressBar.Value = 0;
            Cursor = Cursors.WaitCursor;

            IList<TeamMemberEntry> teamMembers = null;
            IList<ClashAutoAssignRule> autoAssignRules = Array.Empty<ClashAutoAssignRule>();
            try
            {
                var teamDoc = TeamDirectoryService.Load(_teamSyncFolder);
                teamMembers = teamDoc?.Members;
                if (_applyAutoAssignRulesCheck != null && _applyAutoAssignRulesCheck.Checked && teamDoc?.AutoAssignRules != null)
                {
                    autoAssignRules = teamDoc.AutoAssignRules;
                }
            }
            catch
            {
                teamMembers = null;
            }

            if (!string.IsNullOrWhiteSpace(overrideAssignee) && teamMembers != null)
            {
                overrideAssignee = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, overrideAssignee, out _);
            }

            var defaultWatchers = WatcherDisciplineResolver.ParseAndCanonicalizeWatchers(
                _watchersTextBox.Text,
                teamMembers).ToList();

            try
            {
                var batchCoordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);
                for (var index = 0; index < selected.Count; index++)
                {
                    var candidate = selected[index];
                    _progressLabel.Text = Loc.TextFormat(
                        "Importing {0} / {1}: {2}",
                        "กำลังนำเข้า {0} / {1}: {2}",
                        index + 1,
                        selected.Count,
                        candidate.Title);
                    _progressLabel.Refresh();
                    _progressBar.Refresh();
                    Infrastructure.Viewpoints.DocumentRecovery.Key(_database, _document);
                    using var operation = _database.BeginWrite();
                    var clashItem = ClashIntegrationService.FindClashResultByReference(_document, candidate.SourceReference);
                    if (clashItem == null)
                    {
                        warnings.Add(candidate.Title + ": " + Loc.Text("Linked clash was not found.", "ไม่พบ Clash ที่เชื่อมโยง"));
                        _progressBar.Value = index + 1;
                        continue;
                    }

                    var matchedRule = ClashAutoAssignMatcher.Match(candidate.TestName, autoAssignRules);
                    var rawAssignee = overrideAssignee
                        ?? (!string.IsNullOrWhiteSpace(matchedRule?.Assignee)
                            ? matchedRule.Assignee
                            : (string.IsNullOrWhiteSpace(candidate.ClashAssignee) ? null : candidate.ClashAssignee));
                    var assignee = teamMembers != null && !string.IsNullOrWhiteSpace(rawAssignee)
                        ? TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, rawAssignee, out _)
                        : rawAssignee;
                    var effectivePriority = matchedRule?.DefaultPriority ?? defaultPriority;

                    ClashHighlightService.TryGetClashCenter(
                        clashItem,
                        out double? pinX,
                        out double? pinY,
                        out double? pinZ);
                    NavisworksSpatialExtractor.TryConvertPointToMeters(
                        _document,
                        pinX,
                        pinY,
                        pinZ,
                        out double? pinMetersX,
                        out double? pinMetersY,
                        out double? pinMetersZ);
                    using var clashViewpoint = ClashIntegrationService.GetClashViewpoint(_document, clashItem);
                    var clashCamera = NavisworksSpatialExtractor.ExtractCameraPose(
                        _document,
                        clashViewpoint,
                        pinMetersX,
                        pinMetersY,
                        pinMetersZ,
                        ClashHighlightService.GetPreferredBounds(clashItem));
                    var clashElementRefs = NavisworksSpatialExtractor.ExtractFromClashResult(clashItem);

                    var issue = new Issue(
                        candidate.Title,
                        candidate.Description,
                        defaultStatus,
                        effectivePriority,
                        assignee: assignee,
                        sourceType: IssueSourceType.Clash,
                        sourceReference: candidate.SourceReference,
                        dueDate: dueDate,
                        level: candidate.Level,
                        location: candidate.Location,
                        pinX: pinX,
                        pinY: pinY,
                        pinZ: pinZ,
                        issueType: candidate.IssueType,
                        issueSubtype: candidate.IssueSubtype,
                        watchers: defaultWatchers,
                        coordinateMode: batchCoordMode,
                        pinMetersX: pinMetersX,
                        pinMetersY: pinMetersY,
                        pinMetersZ: pinMetersZ,
                        cameraPose: clashCamera,
                        elementRefs: clashElementRefs);

                    if (_database.AddFromSource(
                        issue,
                        ClashImportRecovery.Intent(clashItem, captureViewpoint, 0),
                        allowDeletedReuse))
                        imported++;
                    else
                    {
                        issue = _database.GetAll().First(i => i.SourceType == IssueSourceType.Clash &&
                            i.SourceReference == candidate.SourceReference);
                        if (!ClashImportRecovery.IsPending(_database, issue))
                        {
                            candidate.IsAlreadyImported = true;
                            candidate.IsSelected = false;
                            _progressBar.Value = index + 1;
                            continue;
                        }
                    }
                    var pending = ClashImportRecovery.Resume(_database, _document, clashItem, issue);
                    if (captureViewpoint && !string.IsNullOrWhiteSpace(issue.ViewpointReference))
                    {
                        _modifiedViewpointIssueIds.Add(issue.Id);
                    }
                    foreach (var detail in pending) warnings.Add(candidate.Title + ": " + detail);
                    candidate.IsAlreadyImported = pending.Count == 0;
                    candidate.IsSelected = false;
                    _progressBar.Value = index + 1;
                }

                ImportedCount = imported;

                if (warnings.Count > 0)
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Imported {0} issues with {1} minor warning(s):{2}{3}",
                            "นำเข้า {0} ประเด็น โดยมีคำเตือนเล็กน้อย {1} รายการ:{2}{3}",
                            imported,
                            warnings.Count,
                            Environment.NewLine,
                            string.Join(Environment.NewLine, warnings.Take(8))),
                        Loc.Text("Batch Import Completed with Warnings", "การนำเข้าแบบกลุ่มเสร็จสิ้นโดยมีคำเตือน"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "Batch import stopped due to an error: {0}",
                        "การนำเข้าแบบกลุ่มหยุดลงเนื่องจากเกิดข้อผิดพลาด: {0}",
                        exception.Message),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                ImportedCount = imported;
                ApplyFilter();
            }
            finally
            {
                _isImporting = false;
                if (!IsDisposed && !Disposing)
                {
                    Cursor = Cursors.Default;
                    SetControlsBusy(false);
                    _progressLabel.Text = string.Empty;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _autoAssignToolTip.Dispose();
                _assigneePickerMenu?.Dispose();
                _assigneePickerMenu = null;
                _watchersPickerMenu?.Dispose();
                _watchersPickerMenu = null;
            }

            base.Dispose(disposing);
        }
    }
}
