using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// "Views to Issues": batch-convert Navisworks Saved Viewpoints into issues.
    /// </summary>
    internal sealed class BatchViewpointImportForm : Form
    {
        private const int EmSetCueBanner = 0x1501;

        private static string GetAllFoldersText()
        {
            return Loc.Text("All Folders", "ทุกโฟลเดอร์");
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int msg,
            IntPtr wParam,
            string lParam);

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

        private readonly ComboBox _folderSelector;
        private readonly TextBox _searchBox;
        private readonly CheckBox _hideImportedCheckBox;
        private readonly Button _selectAllButton;
        private readonly Button _selectNoneButton;
        private readonly Label _summaryLabel;
        private readonly DataGridView _grid;

        private readonly ComboBox _issueStatusSelector;
        private readonly ComboBox _prioritySelector;
        private readonly TextBox _assigneeTextBox;
        private readonly Button _pickAssigneeButton;
        private readonly TextBox _watchersTextBox;
        private readonly Button _pickWatchersButton;
        private readonly CheckBox _dueDateCheckBox;
        private readonly DateTimePicker _dueDatePicker;
        private readonly CheckBox _captureSnapshotCheckBox;
        private ContextMenuStrip _assigneePickerMenu;
        private ContextMenuStrip _watchersPickerMenu;

        private readonly ProgressBar _progressBar;
        private readonly Label _progressLabel;
        private readonly Button _importButton;
        private readonly Button _cancelButton;

        private List<ViewpointImportCandidate> _allCandidates =
            new List<ViewpointImportCandidate>();
        private List<ViewpointImportCandidate> _visibleCandidates =
            new List<ViewpointImportCandidate>();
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

        public BatchViewpointImportForm(Document document, IssueDatabase database, string teamSyncFolder = null)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _teamSyncFolder = teamSyncFolder;

            Text = Loc.Text(
                "Views to Issues — Import Saved Viewpoints (BIM Track Workflow)",
                "แปลงมุมมองเป็นประเด็น — นำเข้า Saved Viewpoints (Batch Import)");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1040;
            Height = 640;
            MinimumSize = new Size(820, 500);
            UiTheme.ApplyForm(this);

            _folderSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 260
            };
            UiTheme.StyleInput(_folderSelector);

            _searchBox = new TextBox { Width = 220 };
            UiTheme.StyleInput(_searchBox);
            _searchBox.HandleCreated += (s, e) =>
                SendMessage(
                    _searchBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Text("Search views...", "ค้นหามุมมอง..."));

            _hideImportedCheckBox = new CheckBox
            {
                Text = Loc.Text("Hide already imported", "ซ่อนรายการที่นำเข้าแล้ว"),
                AutoSize = true,
                Checked = true,
                ForeColor = UiTheme.Ink
            };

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

            _grid = CreateGrid();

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

            _assigneeTextBox = new TextBox { Width = 155 };
            UiTheme.StyleInput(_assigneeTextBox);
            _assigneeTextBox.HandleCreated += (s, e) =>
                SendMessage(
                    _assigneeTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Get("Common.Unassigned"));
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
                    clearLabel: Loc.Get("Common.Unassigned"),
                    syncFolder: _teamSyncFolder);
            };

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
                ForeColor = UiTheme.Ink
            };
            _dueDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Width = 110,
                Enabled = false,
                Value = DateTime.Today.AddDays(7)
            };

            _captureSnapshotCheckBox = new CheckBox
            {
                Text = Loc.Text("Capture 3D snapshot from Viewpoint", "บันทึกรูปภาพ 3D จาก Viewpoint"),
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
                ForeColor = UiTheme.Ink2
            };

            _importButton = new Button
            {
                Text = Loc.Text("Import Selected (0)", "นำเข้าที่เลือก (0)"),
                Enabled = false
            };
            UiTheme.StylePrimaryButton(_importButton);

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(_cancelButton);

            BuildLayout();
            WireEvents();
            ReloadCandidates();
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

            var row1 = CreateFlow();
            row1.Controls.Add(CreateInlineLabel(Loc.Text("Folder:", "โฟลเดอร์:")));
            _folderSelector.Margin = new Padding(0, 2, 16, 0);
            row1.Controls.Add(_folderSelector);
            row1.Controls.Add(CreateInlineLabel(Loc.Text("Search:", "ค้นหา:")));
            _searchBox.Margin = new Padding(0, 3, 16, 0);
            row1.Controls.Add(_searchBox);
            _hideImportedCheckBox.Margin = new Padding(0, 5, 0, 0);
            row1.Controls.Add(_hideImportedCheckBox);

            var row2 = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _summaryLabel.Margin = new Padding(0, 6, 0, 0);
            var summaryFlow = CreateFlow();
            summaryFlow.Controls.Add(_summaryLabel);

            var selectionFlow = CreateFlow();
            selectionFlow.AutoSize = true;
            _selectAllButton.Margin = new Padding(0, 1, 4, 0);
            _selectNoneButton.Margin = new Padding(0, 1, 0, 0);
            selectionFlow.Controls.Add(_selectAllButton);
            selectionFlow.Controls.Add(_selectNoneButton);

            row2.Controls.Add(summaryFlow, 0, 0);
            row2.Controls.Add(selectionFlow, 1, 0);

            topTable.Controls.Add(row1, 0, 0);
            topTable.Controls.Add(row2, 0, 1);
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

            var defaults = CreateFlow();
            defaults.Controls.Add(CreateInlineLabel(Loc.Text("Issue Status:", "สถานะประเด็น:")));
            _issueStatusSelector.Margin = new Padding(0, 3, 12, 0);
            defaults.Controls.Add(_issueStatusSelector);
            defaults.Controls.Add(CreateInlineLabel(Loc.Text("Priority:", "ความสำคัญ:")));
            _prioritySelector.Margin = new Padding(0, 3, 12, 0);
            defaults.Controls.Add(_prioritySelector);
            defaults.Controls.Add(CreateInlineLabel(Loc.Text("Default Assignee:", "ผู้รับผิดชอบเริ่มต้น:")));
            _assigneeTextBox.Margin = new Padding(0, 3, 4, 0);
            defaults.Controls.Add(_assigneeTextBox);
            _pickAssigneeButton.Margin = new Padding(0, 3, 12, 0);
            defaults.Controls.Add(_pickAssigneeButton);

            var defaultsRow2 = CreateFlow();
            defaultsRow2.Controls.Add(CreateInlineLabel(Loc.Get("Editor.FieldWatchers") + ":"));
            _watchersTextBox.Margin = new Padding(0, 3, 4, 0);
            defaultsRow2.Controls.Add(_watchersTextBox);
            _pickWatchersButton.Margin = new Padding(0, 3, 14, 0);
            defaultsRow2.Controls.Add(_pickWatchersButton);
            _dueDateCheckBox.Margin = new Padding(0, 6, 4, 0);
            defaultsRow2.Controls.Add(_dueDateCheckBox);
            _dueDatePicker.Margin = new Padding(0, 3, 14, 0);
            defaultsRow2.Controls.Add(_dueDatePicker);
            _captureSnapshotCheckBox.Margin = new Padding(0, 6, 0, 0);
            defaultsRow2.Controls.Add(_captureSnapshotCheckBox);

            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var progressFlow = CreateFlow();
            _progressBar.Margin = new Padding(0, 10, 10, 0);
            _progressLabel.Margin = new Padding(0, 11, 0, 0);
            progressFlow.Controls.Add(_progressBar);
            progressFlow.Controls.Add(_progressLabel);

            var buttons = CreateFlow();
            buttons.AutoSize = true;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            _cancelButton.Margin = new Padding(6, 5, 0, 0);
            _importButton.Margin = new Padding(0, 5, 0, 0);
            UiTheme.AlignButtonRow(_importButton, _cancelButton);
            buttons.Controls.Add(_cancelButton);
            buttons.Controls.Add(_importButton);

            actions.Controls.Add(progressFlow, 0, 0);
            actions.Controls.Add(buttons, 1, 0);

            bottomTable.Controls.Add(defaults, 0, 0);
            bottomTable.Controls.Add(defaultsRow2, 0, 1);
            bottomTable.Controls.Add(actions, 0, 2);
            bottomPanel.Controls.Add(bottomTable);

            var gridHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface
            };
            gridHost.Controls.Add(_grid);

            Controls.Add(gridHost);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            CancelButton = _cancelButton;
        }

        private static FlowLayoutPanel CreateFlow()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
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

        private DataGridView CreateGrid()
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
                ColumnHeadersHeightSizeMode =
                    DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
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
                HeaderText = string.Empty,
                DataPropertyName = nameof(ViewpointImportCandidate.IsSelected),
                Width = 36,
                Resizable = DataGridViewTriState.False
            });
            grid.Columns.Add(CreateTextColumn(Loc.Text("Folder", "โฟลเดอร์"), nameof(ViewpointImportCandidate.FolderDisplay), 170));
            grid.Columns.Add(CreateTextColumn(Loc.Text("View Name", "ชื่อมุมมอง"), nameof(ViewpointImportCandidate.Title), 220));
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.Level"), nameof(ViewpointImportCandidate.Level), 110));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Grid Location", "ตำแหน่งกริด"), nameof(ViewpointImportCandidate.Location), 105));
            grid.Columns.Add(CreateTextColumn(Loc.Get("Detail.Comments"), nameof(ViewpointImportCandidate.CommentPreview), 230));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Import Status", "สถานะนำเข้า"), nameof(ViewpointImportCandidate.StateDisplay), 115));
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
            _folderSelector.SelectedIndexChanged += (s, e) =>
            {
                if (!_isLoading) ApplyFilter();
            };
            _searchBox.TextChanged += (s, e) => ApplyFilter();
            _hideImportedCheckBox.CheckedChanged += (s, e) => ApplyFilter();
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
                if (e.RowIndex >= 0
                    && e.RowIndex < _visibleCandidates.Count
                    && _visibleCandidates[e.RowIndex].IsAlreadyImported)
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
                nameof(ViewpointImportCandidate.StateDisplay),
                StringComparison.Ordinal))
            {
                e.CellStyle.ForeColor = UiTheme.Success;
            }
        }

        private void ReloadCandidates()
        {
            Cursor = Cursors.WaitCursor;
            _isLoading = true;
            try
            {
                _allCandidates = ViewpointIntegrationService
                    .LoadCandidates(_document, _database)
                    .ToList();

                var previous = _folderSelector.SelectedItem as string;
                _folderSelector.Items.Clear();
                _folderSelector.Items.Add(GetAllFoldersText());
                foreach (var folder in _allCandidates
                    .Select(c => c.FolderDisplay)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    _folderSelector.Items.Add(folder);
                }

                var index = previous == null ? 0 : _folderSelector.Items.IndexOf(previous);
                _folderSelector.SelectedIndex = index < 0 ? 0 : index;
            }
            finally
            {
                _isLoading = false;
                Cursor = Cursors.Default;
            }

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var folder = _folderSelector.SelectedItem as string;
            var filterFolder = _folderSelector.SelectedIndex > 0
                && !string.IsNullOrEmpty(folder);
            var search = (_searchBox.Text ?? string.Empty).Trim();
            var hideImported = _hideImportedCheckBox.Checked;

            _visibleCandidates = _allCandidates
                .Where(c => !(hideImported && c.IsAlreadyImported))
                .Where(c => !filterFolder
                    || string.Equals(c.FolderDisplay, folder, StringComparison.OrdinalIgnoreCase))
                .Where(c => search.Length == 0
                    || Contains(c.Title, search)
                    || Contains(c.FolderPath, search)
                    || Contains(c.CommentPreview, search))
                .ToList();

            _bindingSource.DataSource =
                new BindingList<ViewpointImportCandidate>(_visibleCandidates);
            UpdateSummaryAndButtons();
        }

        private static bool Contains(string source, string value)
        {
            return source != null
                && source.IndexOf(value, StringComparison.CurrentCultureIgnoreCase) >= 0;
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
            var alreadyImported = _allCandidates.Count(c => c.IsAlreadyImported);

            _summaryLabel.Text = Loc.TextFormat(
                "Showing {0} of {1} views · {2} selected · {3} already imported",
                "แสดง {0} จาก {1} มุมมอง · เลือก {2} รายการ · นำเข้าแล้ว {3} รายการ",
                _visibleCandidates.Count,
                _allCandidates.Count,
                selectedCount,
                alreadyImported);

            _importButton.Text = Loc.TextFormat(
                "Import Selected ({0})",
                "นำเข้าที่เลือก ({0})",
                selectedCount);
            _importButton.Enabled = selectedCount > 0;
        }

        private IReadOnlyList<string> GetKnownTeamNames()
        {
            var issues = _database.GetAll();
            return Issue.NormalizeWatchers(
                issues.Select(i => i.Assignee)
                    .Concat(issues.SelectMany(i => i.Watchers ?? Array.Empty<string>())));
        }

        private void SetControlsBusy(bool busy)
        {
            _folderSelector.Enabled = !busy;
            _searchBox.Enabled = !busy;
            _hideImportedCheckBox.Enabled = !busy;
            _selectAllButton.Enabled = !busy;
            _selectNoneButton.Enabled = !busy;
            _grid.Enabled = !busy;
            _issueStatusSelector.Enabled = !busy;
            _prioritySelector.Enabled = !busy;
            _assigneeTextBox.Enabled = !busy;
            _pickAssigneeButton.Enabled = !busy;
            _watchersTextBox.Enabled = !busy;
            _pickWatchersButton.Enabled = !busy;
            _dueDateCheckBox.Enabled = !busy;
            _dueDatePicker.Enabled = !busy && _dueDateCheckBox.Checked;
            _captureSnapshotCheckBox.Enabled = !busy;
            _importButton.Enabled = !busy
                && _visibleCandidates.Any(c => c.IsSelected && !c.IsAlreadyImported);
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
                .Where(c => _database.FindDeletedSourceTombstone(IssueSourceType.Viewpoint, c.SourceReference) != null)
                .ToList();
            var allowDeletedReuse = false;
            if (deletedMatches.Count > 0)
            {
                var choice = MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "{0} selected viewpoint item(s) previously had deleted issues.{1}Yes: Create new issues for them too.{1}No: Skip previously deleted items and import the rest.",
                        "มีรายการ Viewpoint ที่เลือก {0} รายการที่เคยถูกลบประเด็นไปแล้ว{1}Yes: สร้างประเด็นใหม่สำหรับรายการเหล่านั้นด้วย{1}No: ข้ามรายการที่เคยลบและนำเข้าเฉพาะรายการอื่น",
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
                    var deletedSet = new HashSet<ViewpointImportCandidate>(deletedMatches);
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
            var assignee = string.IsNullOrWhiteSpace(_assigneeTextBox.Text)
                ? null
                : _assigneeTextBox.Text.Trim();
            DateTime? dueDate = _dueDateCheckBox.Checked
                ? _dueDatePicker.Value.Date
                : (DateTime?)null;
            var captureSnapshot = _captureSnapshotCheckBox.Checked;

            var imageService = new IssueImageService(_database);
            var warnings = new List<string>();
            var imported = 0;
            _modifiedViewpointIssueIds.Clear();

            // Snapshot capture jumps the camera; remember the user's view so we
            // can put it back when the batch is finished.
            Viewpoint previousView = null;
            try
            {
                previousView = _document.ActiveView == null
                    ? null
                    : _document.ActiveView.CreateViewpointCopy();
            }
            catch (Exception exception) when (ViewpointExceptionFilter(exception))
            {
            }

            _isImporting = true;
            SetControlsBusy(true);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = selected.Count;
            _progressBar.Value = 0;
            Cursor = Cursors.WaitCursor;

            IList<TeamMemberEntry> teamMembers = null;
            try
            {
                teamMembers = TeamDirectoryService.Load(_teamSyncFolder)?.Members;
            }
            catch
            {
                teamMembers = null;
            }

            if (!string.IsNullOrWhiteSpace(assignee) && teamMembers != null)
            {
                assignee = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, assignee, out _);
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
                    DocumentRecovery.Key(_database, _document);
                    using var write = _database.BeginWrite();

                    Units activeUnits = _document != null && !_document.IsClear
                        ? _document.Units
                        : Units.Meters;
                    double? pinX = null;
                    double? pinY = null;
                    double? pinZ = null;
                    if (IssuePinOverlayStore.TryComputeViewpointFocusPoint(
                        candidate.SavedViewpoint?.Viewpoint,
                        activeUnits,
                        out double computedX,
                        out double computedY,
                        out double computedZ))
                    {
                        pinX = computedX;
                        pinY = computedY;
                        pinZ = computedZ;
                    }

                    NavisworksSpatialExtractor.TryConvertPointToMeters(
                        _document,
                        pinX,
                        pinY,
                        pinZ,
                        out double? pinMetersX,
                        out double? pinMetersY,
                        out double? pinMetersZ);
                    var vpCamera = NavisworksSpatialExtractor.ExtractCameraPose(
                        _document,
                        candidate.SavedViewpoint?.Viewpoint,
                        pinMetersX,
                        pinMetersY,
                        pinMetersZ);

                    var issue = new Issue(
                        candidate.Title,
                        candidate.Description,
                        defaultStatus,
                        defaultPriority,
                        assignee: assignee,
                        sourceType: IssueSourceType.Viewpoint,
                        sourceReference: candidate.SourceReference,
                        dueDate: dueDate,
                        level: candidate.Level,
                        location: candidate.Location,
                        pinX: pinX,
                        pinY: pinY,
                        pinZ: pinZ,
                        watchers: defaultWatchers,
                        coordinateMode: batchCoordMode,
                        pinMetersX: pinMetersX,
                        pinMetersY: pinMetersY,
                        pinMetersZ: pinMetersZ,
                        cameraPose: vpCamera);

                    if (!_database.AddFromSource(issue, null, allowDeletedReuse))
                    {
                        candidate.IsAlreadyImported = true;
                        candidate.IsSelected = false;
                        _progressBar.Value = index + 1;
                        continue;
                    }

                    imported++;
                    candidate.IsAlreadyImported = true;
                    candidate.IsSelected = false;

                    string viewpointError;
                    if (!ViewpointIntegrationService.TryLinkViewpointCopy(
                        _database,
                        _document,
                        candidate.SavedViewpoint,
                        issue,
                        out viewpointError))
                    {
                        warnings.Add(candidate.Title + " (viewpoint): " + viewpointError);
                    }
                    else
                    {
                        _modifiedViewpointIssueIds.Add(issue.Id);
                    }

                    if (captureSnapshot)
                    {
                        try
                        {
                            using (var snapshot = ViewpointIntegrationService.CaptureSnapshot(
                                _document,
                                candidate.SavedViewpoint))
                            {
                                imageService.AddSnapshot(issue.Id, snapshot);
                            }
                        }
                        catch (Exception exception)
                            when (ClashIntegrationService.IsImageOperationError(exception))
                        {
                            warnings.Add(candidate.Title + " (snapshot): " + exception.Message);
                        }
                    }

                    _progressBar.Value = index + 1;
                }

                ImportedCount += imported;
            }
            catch (Exception exception)
            {
                ImportedCount += imported;
                MessageBox.Show(
                    this,
                    Loc.TextFormat("Import stopped due to an error: {0}", "หยุดการนำเข้าเนื่องจากเกิดข้อผิดพลาด: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                try
                {
                    if (_document == Autodesk.Navisworks.Api.Application.ActiveDocument) RestoreView(previousView);
                }
                finally { previousView?.Dispose(); }
                _isImporting = false;
                if (!IsDisposed && !Disposing)
                {
                    Cursor = Cursors.Default;
                    SetControlsBusy(false);
                    _progressLabel.Text = string.Empty;
                    ApplyFilter();
                }
            }

            if (warnings.Count > 0)
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "Imported {0} issues with {1} warning(s):{2}{3}",
                        "นำเข้า {0} ประเด็น โดยมีคำเตือน {1} รายการ:{2}{3}",
                        imported,
                        warnings.Count,
                        Environment.NewLine,
                        string.Join(Environment.NewLine, warnings.Take(8))),
                    Loc.Text("Views to Issues — Completed with Warnings", "แปลงมุมมองเป็นประเด็น — เสร็จสิ้นโดยมีคำเตือน"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            else
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "Imported {0} issues from Saved Viewpoints.",
                        "นำเข้า {0} ประเด็นจาก Saved Viewpoints สำเร็จ",
                        imported),
                    Loc.Text("Views to Issues", "แปลงมุมมองเป็นประเด็น"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            if (imported > 0)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void RestoreView(Viewpoint previousView)
        {
            if (previousView == null || _document.ActiveView == null)
            {
                return;
            }

            try
            {
                _document.ActiveView.CopyViewpointFrom(previousView, ViewChange.JumpCut);
            }
            catch (Exception exception) when (ViewpointExceptionFilter(exception))
            {
            }
        }

        private static bool ViewpointExceptionFilter(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is ExternalException;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _assigneePickerMenu?.Dispose();
                _assigneePickerMenu = null;
                _watchersPickerMenu?.Dispose();
                _watchersPickerMenu = null;
            }

            base.Dispose(disposing);
        }
    }
}
