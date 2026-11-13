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
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed class IssueManagerForm : Form
    {
        private readonly IssueDatabase _database;
        private readonly string _modelKey;
        private readonly BindingSource _bindingSource;
        private readonly DataGridView _issuesGrid;
        private readonly Button _editButton;
        private readonly Button _deleteButton;
        private readonly Button _historyButton;
        private readonly Button _importExcelButton;
        private readonly Button _exportExcelButton;
        private readonly Button _exportExcelTemplateButton;
        private readonly Button _importBcfButton;
        private readonly Button _exportBcfButton;
        private readonly Button _dashboardButton;
        private readonly Button _backupButton;
        private readonly Button _restoreButton;
        private readonly Button _saveViewpointButton;
        private readonly Button _goToViewpointButton;
        private readonly Button _issueImagesButton;
        private readonly ToolStripStatusLabel _countLabel;
        private readonly TextBox _searchTextBox;
        private readonly ComboBox _gridSizeSelector;
        private readonly ComboBox _rowSizeSelector;
        private readonly Button _statusFilter;
        private readonly Button _priorityFilter;
        private readonly Button _assigneeFilter;
        private readonly Label _titleValue;
        private readonly Label _statusValue;
        private readonly Label _priorityValue;
        private readonly Label _assigneeValue;
        private readonly Label _createdValue;
        private readonly Label _updatedValue;
        private readonly Label _sourceValue;
        private readonly Label _dueDateValue;
        private readonly TextBox _descriptionValue;
        private readonly IssueExcelService _excelService;
        private readonly IssueBackupService _backupService;
        private readonly BcfService _bcfService;
        private readonly IssueImageService _imageService;
        private IList<Issue> _allIssues = new List<Issue>();
        private readonly HashSet<IssueStatus> _selectedStatuses =
            new HashSet<IssueStatus>();
        private readonly HashSet<IssuePriority> _selectedPriorities =
            new HashSet<IssuePriority>();
        private readonly HashSet<string> _selectedAssignees =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private IList<string> _availableAssignees = new List<string>();
        private readonly Dictionary<Guid, Image> _issueThumbnails =
            new Dictionary<Guid, Image>();
        private Font _gridViewFont;
        private Font _gridHeaderFont;
        private string _sortColumnName = "Issue ID";
        private bool _sortDescending = true;

        public IssueManagerForm(
            IssueDatabase database,
            string modelName,
            string modelKey)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _excelService = new IssueExcelService();
            _bcfService = new BcfService();
            _imageService = new IssueImageService(database);
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                throw new ArgumentException("Model key is required.", nameof(modelKey));
            }

            _modelKey = modelKey;
            _backupService = new IssueBackupService(database, modelKey);
            _bindingSource = new BindingSource();
            _issuesGrid = CreateIssuesGrid();
            _issuesGrid.ColumnHeaderMouseClick += IssuesGrid_ColumnHeaderMouseClick;
            _issuesGrid.CellDoubleClick += IssuesGrid_CellDoubleClick;
            UpdateSortGlyph();
            ConfigureIssueContextMenu();
            _issuesGrid.CellFormatting += FormatThumbnailCell;
            _issuesGrid.DataBindingComplete += IssuesGrid_DataBindingComplete;
            _issuesGrid.CurrentCellDirtyStateChanged +=
                IssuesGrid_CurrentCellDirtyStateChanged;
            _issuesGrid.CellEndEdit += IssuesGrid_CellEndEdit;
            FormClosed += (sender, args) =>
            {
                ClearIssueThumbnails();
                DisposeGridViewFonts();
            };
            _editButton = new Button
            {
                Text = "Edit",
                AutoSize = true,
                Enabled = false
            };
            _deleteButton = new Button
            {
                Text = "Delete",
                AutoSize = true,
                Enabled = false
            };
            _historyButton = new Button
            {
                Text = "History",
                AutoSize = true,
                Enabled = false
            };
            _importExcelButton = new Button
            {
                Text = "Import Excel",
                AutoSize = true
            };
            _exportExcelButton = new Button
            {
                Text = "Export Excel",
                AutoSize = true
            };
            _exportExcelTemplateButton = new Button
            {
                Text = "Excel template",
                AutoSize = true
            };
            _importBcfButton = new Button
            {
                Text = "Import BCF",
                AutoSize = true
            };
            _exportBcfButton = new Button
            {
                Text = "Export BCF",
                AutoSize = true
            };
            _dashboardButton = new Button
            {
                Text = "Dashboard",
                AutoSize = true
            };
            _backupButton = new Button
            {
                Text = "Backup...",
                AutoSize = true
            };
            _restoreButton = new Button
            {
                Text = "Restore...",
                AutoSize = true
            };
            _saveViewpointButton = new Button
            {
                Text = "Save viewpoint",
                AutoSize = true,
                Enabled = false
            };
            _goToViewpointButton = new Button
            {
                Text = "Go to viewpoint",
                AutoSize = true,
                Enabled = false
            };
            _issueImagesButton = new Button
            {
                Text = "Manage images...",
                AutoSize = true,
                Enabled = false
            };
            _countLabel = new ToolStripStatusLabel("0 issues");
            _searchTextBox = new TextBox { Width = 170 };
            _gridSizeSelector = CreateViewSizeSelector();
            _rowSizeSelector = CreateViewSizeSelector();
            _statusFilter = CreateFilterButton(120, "All statuses");
            _priorityFilter = CreateFilterButton(115, "All priorities");
            _assigneeFilter = CreateFilterButton(150, "All assignees");
            _titleValue = CreateValueLabel();
            _statusValue = CreateValueLabel();
            _priorityValue = CreateValueLabel();
            _assigneeValue = CreateValueLabel();
            _createdValue = CreateValueLabel();
            _updatedValue = CreateValueLabel();
            _sourceValue = CreateValueLabel();
            _dueDateValue = CreateValueLabel();
            _saveViewpointButton.Click += SaveViewpointButton_Click;
            _goToViewpointButton.Click += GoToViewpointButton_Click;
            _issueImagesButton.Click += IssueImagesButton_Click;
            _descriptionValue = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill
            };

            Text = "BIM Issue Manager - " + modelName;
            StartPosition = FormStartPosition.CenterScreen;
            Width = 1120;
            Height = 760;
            MinimumSize = new System.Drawing.Size(850, 600);

            BuildLayout();
            ReloadIssues();
        }

        private void BuildLayout()
        {
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(6),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true
            };
            var newButton = new Button
            {
                Text = "New Issue",
                AutoSize = true
            };
            var refreshButton = new Button
            {
                Text = "Refresh",
                AutoSize = true
            };
            newButton.Click += NewButton_Click;
            _editButton.Click += EditButton_Click;
            _deleteButton.Click += DeleteButton_Click;
            _historyButton.Click += HistoryButton_Click;
            _importExcelButton.Click += ImportExcelButton_Click;
            _exportExcelButton.Click += ExportExcelButton_Click;
            _exportExcelTemplateButton.Click += ExportExcelTemplateButton_Click;
            _importBcfButton.Click += ImportBcfButton_Click;
            _exportBcfButton.Click += ExportBcfButton_Click;
            _dashboardButton.Click += DashboardButton_Click;
            _backupButton.Click += BackupButton_Click;
            _restoreButton.Click += RestoreButton_Click;
            refreshButton.Click += (sender, args) => ReloadIssues();
            toolbar.Controls.Add(newButton);
            toolbar.Controls.Add(_editButton);
            toolbar.Controls.Add(_deleteButton);
            toolbar.Controls.Add(_historyButton);
            toolbar.Controls.Add(_importExcelButton);
            toolbar.Controls.Add(_exportExcelButton);
            toolbar.Controls.Add(_exportExcelTemplateButton);
            toolbar.Controls.Add(_importBcfButton);
            toolbar.Controls.Add(_exportBcfButton);
            toolbar.Controls.Add(_dashboardButton);
            toolbar.Controls.Add(_backupButton);
            toolbar.Controls.Add(_restoreButton);
            toolbar.Controls.Add(refreshButton);

            _searchTextBox.TextChanged += (sender, args) => ApplyFilters();
            _statusFilter.Click += StatusFilter_Click;
            _priorityFilter.Click += PriorityFilter_Click;
            _assigneeFilter.Click += AssigneeFilter_Click;

            var viewToolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(6, 3, 6, 0),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            AddFilterField(viewToolbar, "Grid size", _gridSizeSelector, 66);
            AddFilterField(viewToolbar, "Row height", _rowSizeSelector, 72);

            var filterToolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Height = 76,
                Padding = new Padding(6),
                FlowDirection = FlowDirection.LeftToRight
            };
            AddFilterField(filterToolbar, "Search", _searchTextBox, 48);
            AddFilterField(filterToolbar, "Status", _statusFilter, 48);
            AddFilterField(filterToolbar, "Priority", _priorityFilter, 55);
            AddFilterField(filterToolbar, "Assignee", _assigneeFilter, 62);

            var clearFiltersButton = new Button
            {
                Text = "Clear filters",
                AutoSize = true
            };
            clearFiltersButton.Click += ClearFiltersButton_Click;
            filterToolbar.Controls.Add(clearFiltersButton);
            var viewAndFilterToolbar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 118,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            viewAndFilterToolbar.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 100));
            viewAndFilterToolbar.RowStyles.Add(
                new RowStyle(SizeType.Absolute, 42));
            viewAndFilterToolbar.RowStyles.Add(
                new RowStyle(SizeType.Percent, 100));
            viewAndFilterToolbar.Controls.Add(viewToolbar, 0, 0);
            viewAndFilterToolbar.Controls.Add(filterToolbar, 0, 1);
            _gridSizeSelector.SelectedIndexChanged +=
                (sender, args) => ApplyGridSize();
            _rowSizeSelector.SelectedIndexChanged +=
                (sender, args) => ApplyRowSize();
            ApplyGridSize();
            ApplyRowSize();

            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Size = new System.Drawing.Size(1080, 620),
                Panel1MinSize = 160,
                Panel2MinSize = 220,
                SplitterDistance = 360
            };
            splitContainer.Panel1.Controls.Add(_issuesGrid);
            splitContainer.Panel2.Controls.Add(CreateDetailsPanel());

            var statusStrip = new StatusStrip();
            statusStrip.Items.Add(_countLabel);

            Controls.Add(splitContainer);
            Controls.Add(viewAndFilterToolbar);
            Controls.Add(toolbar);
            Controls.Add(statusStrip);
            MainMenuStrip = null;

            _issuesGrid.SelectionChanged += (sender, args) => ShowSelectedIssue();
            _bindingSource.CurrentChanged += (sender, args) => ShowSelectedIssue();
        }

        private void ConfigureIssueContextMenu()
        {
            var contextMenu = new ContextMenuStrip();
            var editItem = contextMenu.Items.Add("Edit");
            var deleteItem = contextMenu.Items.Add("Delete");
            editItem.Click += EditButton_Click;
            deleteItem.Click += DeleteButton_Click;
            contextMenu.Opening += (sender, args) =>
            {
                if (_bindingSource.Current as Issue == null)
                {
                    args.Cancel = true;
                }
            };

            _issuesGrid.ContextMenuStrip = contextMenu;
            _issuesGrid.MouseDown += IssuesGrid_MouseDown;
        }

        private void IssuesGrid_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }

            var hit = _issuesGrid.HitTest(e.X, e.Y);
            if (hit.RowIndex < 0)
            {
                _issuesGrid.ClearSelection();
                _issuesGrid.CurrentCell = null;
                return;
            }

            _issuesGrid.ClearSelection();
            var row = _issuesGrid.Rows[hit.RowIndex];
            row.Selected = true;
            _issuesGrid.CurrentCell = row.Cells[
                hit.ColumnIndex >= 0 ? hit.ColumnIndex : 0];
        }

        private static Button CreateFilterButton(int width, string text)
        {
            return new Button
            {
                Text = text,
                Width = width,
                Height = 24,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
        }

        private void StatusFilter_Click(object sender, EventArgs e)
        {
            var options = Enum.GetValues(typeof(IssueStatus))
                .Cast<IssueStatus>()
                .Select(status => new FilterOption<IssueStatus>(
                    status,
                    IssueStatusDisplay.GetDisplayName(status)))
                .ToList();
            var selected = ShowMultiSelectDialog(
                this,
                "Filter by status",
                options,
                _selectedStatuses);
            if (selected == null)
            {
                return;
            }

            _selectedStatuses.Clear();
            foreach (var status in selected)
            {
                _selectedStatuses.Add(status);
            }

            UpdateFilterButtonText(
                _statusFilter,
                "All statuses",
                _selectedStatuses.Count,
                options.Count);
            ApplyFilters();
        }

        private void PriorityFilter_Click(object sender, EventArgs e)
        {
            var options = Enum.GetValues(typeof(IssuePriority))
                .Cast<IssuePriority>()
                .Select(priority => new FilterOption<IssuePriority>(
                    priority,
                    priority.ToString()))
                .ToList();
            var selected = ShowMultiSelectDialog(
                this,
                "Filter by priority",
                options,
                _selectedPriorities);
            if (selected == null)
            {
                return;
            }

            _selectedPriorities.Clear();
            foreach (var priority in selected)
            {
                _selectedPriorities.Add(priority);
            }

            UpdateFilterButtonText(
                _priorityFilter,
                "All priorities",
                _selectedPriorities.Count,
                options.Count);
            ApplyFilters();
        }

        private void AssigneeFilter_Click(object sender, EventArgs e)
        {
            var options = GetAssigneeFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                "Filter by assignee",
                options,
                _selectedAssignees);
            if (selected == null)
            {
                return;
            }

            _selectedAssignees.Clear();
            foreach (var assignee in selected)
            {
                _selectedAssignees.Add(assignee);
            }

            UpdateFilterButtonText(
                _assigneeFilter,
                "All assignees",
                _selectedAssignees.Count,
                options.Count);
            ApplyFilters();
        }

        private static IList<T> ShowMultiSelectDialog<T>(
            IWin32Window owner,
            string title,
            IList<FilterOption<T>> options,
            ISet<T> selectedValues)
        {
            using (var dialog = new Form
            {
                Text = title,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new System.Drawing.Size(340, 300)
            })
            {
                var checkedList = new CheckedListBox
                {
                    CheckOnClick = true,
                    DisplayMember = "DisplayName",
                    Dock = DockStyle.Fill,
                    IntegralHeight = false
                };
                foreach (var option in options)
                {
                    var index = checkedList.Items.Add(option);
                    checkedList.SetItemChecked(
                        index,
                        selectedValues.Contains(option.Value));
                }

                var buttons = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    Height = 42,
                    FlowDirection = FlowDirection.RightToLeft,
                    Padding = new Padding(4),
                    WrapContents = false
                };
                var applyButton = new Button
                {
                    Text = "Apply",
                    DialogResult = DialogResult.OK,
                    AutoSize = true
                };
                var cancelButton = new Button
                {
                    Text = "Cancel",
                    DialogResult = DialogResult.Cancel,
                    AutoSize = true
                };
                var clearButton = new Button
                {
                    Text = "Clear",
                    AutoSize = true
                };
                var selectAllButton = new Button
                {
                    Text = "Select all",
                    AutoSize = true
                };
                clearButton.Click += (sender, args) =>
                {
                    for (var index = 0; index < checkedList.Items.Count; index++)
                    {
                        checkedList.SetItemChecked(index, false);
                    }
                };
                selectAllButton.Click += (sender, args) =>
                {
                    for (var index = 0; index < checkedList.Items.Count; index++)
                    {
                        checkedList.SetItemChecked(index, true);
                    }
                };

                buttons.Controls.Add(applyButton);
                buttons.Controls.Add(cancelButton);
                buttons.Controls.Add(clearButton);
                buttons.Controls.Add(selectAllButton);
                dialog.Controls.Add(checkedList);
                dialog.Controls.Add(buttons);
                dialog.AcceptButton = applyButton;
                dialog.CancelButton = cancelButton;

                if (dialog.ShowDialog(owner) != DialogResult.OK)
                {
                    return null;
                }

                return checkedList.CheckedItems
                    .Cast<FilterOption<T>>()
                    .Select(option => option.Value)
                    .ToList();
            }
        }

        private IList<FilterOption<string>> GetAssigneeFilterOptions()
        {
            var options = new List<FilterOption<string>>
            {
                new FilterOption<string>(string.Empty, "Unassigned")
            };
            options.AddRange(_availableAssignees.Select(assignee =>
                new FilterOption<string>(assignee, assignee)));
            return options;
        }

        private static void UpdateFilterButtonText(
            Button button,
            string allText,
            int selectedCount,
            int optionCount)
        {
            button.Text = selectedCount == 0 || selectedCount == optionCount
                ? allText
                : selectedCount.ToString(CultureInfo.CurrentCulture) + " selected";
        }

        private static void AddFilterField(
            FlowLayoutPanel toolbar,
            string labelText,
            Control control,
            int labelWidth)
        {
            var field = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Height = 30,
                WrapContents = false
            };
            var label = new Label
            {
                Text = labelText,
                Width = labelWidth,
                Height = 24,
                Margin = new Padding(0, 3, 3, 3),
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
            control.Margin = new Padding(0, 3, 0, 3);
            field.Controls.Add(label);
            field.Controls.Add(control);
            toolbar.Controls.Add(field);
        }

        private Control CreateDetailsPanel()
        {
            var details = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 8,
                RowCount = 5,
                Padding = new Padding(8)
            };
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

            AddDetail(details, "Title", _titleValue, 0, 1, 7);
            AddDetail(details, "Status", _statusValue, 1, 1);
            AddDetail(details, "Priority", _priorityValue, 1, 3);
            AddDetail(details, "Assignee", _assigneeValue, 1, 5);
            AddDetail(details, "Due date", _dueDateValue, 1, 7);
            AddDetail(details, "Created", _createdValue, 2, 1);
            AddDetail(details, "Updated", _updatedValue, 2, 3);
            AddDetail(details, "Source", _sourceValue, 2, 5);
            AddDetail(details, "Description", _descriptionValue, 3, 1, 7);
            var viewpointActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            viewpointActions.Controls.Add(_saveViewpointButton);
            viewpointActions.Controls.Add(_goToViewpointButton);
            AddDetail(details, "Viewpoint", viewpointActions, 4, 1, 3);
            AddDetail(details, "Images", _issueImagesButton, 4, 5, 3);
            return details;
        }

        private static void AddDetail(
            TableLayoutPanel layout,
            string labelText,
            Control value,
            int row,
            int valueColumn,
            int valueColumnSpan = 1)
        {
            var label = new Label
            {
                Text = labelText,
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
            value.Dock = DockStyle.Fill;
            layout.Controls.Add(label, valueColumn - 1, row);
            layout.Controls.Add(value, valueColumn, row);
            if (valueColumnSpan > 1)
            {
                layout.SetColumnSpan(value, valueColumnSpan);
            }
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
        }

        private static ComboBox CreateViewSizeSelector()
        {
            var selector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 92
            };
            selector.Items.AddRange(new object[] { "Small", "Medium", "Large" });
            selector.SelectedIndex = 1;
            return selector;
        }

        private static DataGridView CreateIssuesGrid()
        {
            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                Dock = DockStyle.Fill,
                MultiSelect = false,
                ReadOnly = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowTemplate = { Height = 64 }
            };

            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Issue ID",
                HeaderText = "ISSUE ID",
                DataPropertyName = nameof(Issue.DisplayId),
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(new DataGridViewImageColumn
            {
                Name = "Thumbnail",
                HeaderText = "Image",
                ValueType = typeof(Image),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 82,
                ToolTipText = "Double-click to view all issue snapshots",
                ReadOnly = true,
                ImageLayout = DataGridViewImageCellLayout.Zoom,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(CreateColumn("Title", "Title", DataGridViewAutoSizeColumnMode.Fill));
            grid.Columns.Add(CreateEditableTextColumn(
                "Level",
                DataGridViewAutoSizeColumnMode.AllCells));
            grid.Columns.Add(CreateEditableTextColumn(
                "Location",
                DataGridViewAutoSizeColumnMode.AllCells));
            grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                Name = "Status",
                HeaderText = "Status",
                ValueType = typeof(IssueStatus),
                DataSource = Enum.GetValues(typeof(IssueStatus))
                    .Cast<IssueStatus>()
                    .Select(status => new KeyValuePair<IssueStatus, string>(
                        status,
                        IssueStatusDisplay.GetDisplayName(status)))
                    .ToList(),
                ValueMember = "Key",
                DisplayMember = "Value",
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
                FlatStyle = FlatStyle.Flat,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                Name = "Priority",
                HeaderText = "Priority",
                ValueType = typeof(IssuePriority),
                DataSource = Enum.GetValues(typeof(IssuePriority))
                    .Cast<IssuePriority>()
                    .Select(priority => new KeyValuePair<IssuePriority, string>(
                        priority,
                        priority.ToString()))
                    .ToList(),
                ValueMember = "Key",
                DisplayMember = "Value",
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
                FlatStyle = FlatStyle.Flat,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(new DataGridViewComboBoxColumn
            {
                Name = "Assignee",
                HeaderText = "Assignee",
                ValueType = typeof(string),
                DataSource = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>(string.Empty, "Unassigned")
                },
                ValueMember = "Key",
                DisplayMember = "Value",
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
                FlatStyle = FlatStyle.Flat,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(new DataGridViewDateTimePickerColumn
            {
                Name = "Due date",
                HeaderText = "Due date",
                ValueType = typeof(DateTime),
                DefaultCellStyle =
                {
                    Format = "d",
                    NullValue = "(none)"
                },
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(CreateColumn("Source", "SourceType", DataGridViewAutoSizeColumnMode.AllCells));
            grid.DataSource = null;
            return grid;
        }

        private void ApplyGridSize()
        {
            var sizeIndex = Math.Max(0, _gridSizeSelector.SelectedIndex);
            var scale = sizeIndex == 0 ? 0.85 : sizeIndex == 2 ? 1.2 : 1.0;
            var fontSize = sizeIndex == 0 ? 8.0f : sizeIndex == 2 ? 10.0f : 9.0f;
            var font = new Font(Font.FontFamily, fontSize, FontStyle.Regular);
            var headerFont = new Font(Font.FontFamily, fontSize, FontStyle.Bold);
            var previousFont = _gridViewFont;
            var previousHeaderFont = _gridHeaderFont;
            _gridViewFont = font;
            _gridHeaderFont = headerFont;

            _issuesGrid.Font = font;
            _issuesGrid.ColumnHeadersDefaultCellStyle.Font = headerFont;
            _issuesGrid.Columns["Issue ID"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Issue ID"].Width = ScaleColumnWidth(96, scale);
            _issuesGrid.Columns["Thumbnail"].Width = ScaleColumnWidth(82, scale);
            _issuesGrid.Columns["Title"].MinimumWidth = ScaleColumnWidth(170, scale);
            _issuesGrid.Columns["Level"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Level"].Width = ScaleColumnWidth(130, scale);
            _issuesGrid.Columns["Location"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Location"].Width = ScaleColumnWidth(130, scale);
            _issuesGrid.Columns["Status"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Status"].Width = ScaleColumnWidth(115, scale);
            _issuesGrid.Columns["Priority"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Priority"].Width = ScaleColumnWidth(90, scale);
            _issuesGrid.Columns["Assignee"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Assignee"].Width = ScaleColumnWidth(130, scale);
            _issuesGrid.Columns["Due date"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Due date"].Width = ScaleColumnWidth(105, scale);
            _issuesGrid.Columns["Source"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Source"].Width = ScaleColumnWidth(95, scale);

            LoadIssueThumbnails(_bindingSource.List.Cast<Issue>());
            _issuesGrid.Invalidate();
            if (previousFont != null)
            {
                previousFont.Dispose();
            }

            if (previousHeaderFont != null)
            {
                previousHeaderFont.Dispose();
            }
        }

        private static int ScaleColumnWidth(int width, double scale)
        {
            return Math.Max(48, (int)Math.Round(width * scale));
        }

        private void ApplyRowSize()
        {
            var rowHeights = new[] { 48, 64, 84 };
            var rowHeight = rowHeights[Math.Max(0, _rowSizeSelector.SelectedIndex)];
            _issuesGrid.RowTemplate.Height = rowHeight;
            foreach (DataGridViewRow row in _issuesGrid.Rows)
            {
                row.Height = rowHeight;
            }
        }

        private void DisposeGridViewFonts()
        {
            _issuesGrid.Font = Font;
            _issuesGrid.ColumnHeadersDefaultCellStyle.Font = Font;
            if (_gridViewFont != null)
            {
                _gridViewFont.Dispose();
                _gridViewFont = null;
            }

            if (_gridHeaderFont != null)
            {
                _gridHeaderFont.Dispose();
                _gridHeaderFont = null;
            }
        }

        private void FormatThumbnailCell(
            object sender,
            DataGridViewCellFormattingEventArgs args)
        {
            if (args.RowIndex < 0
                || args.ColumnIndex < 0
                || _issuesGrid.Columns[args.ColumnIndex].Name != "Thumbnail")
            {
                return;
            }

            var issue = _issuesGrid.Rows[args.RowIndex].DataBoundItem as Issue;
            Image thumbnail;
            if (issue == null
                || !_issueThumbnails.TryGetValue(issue.Id, out thumbnail))
            {
                return;
            }

            args.Value = thumbnail;
            args.FormattingApplied = true;
        }

        private void IssuesGrid_CellDoubleClick(
            object sender,
            DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0
                || e.ColumnIndex < 0
                || _issuesGrid.Columns[e.ColumnIndex].Name != "Thumbnail")
            {
                return;
            }

            var issue = _issuesGrid.Rows[e.RowIndex].DataBoundItem as Issue;
            if (issue != null)
            {
                OpenIssueImages(issue, true);
            }
        }

        private void LoadIssueThumbnails(IEnumerable<Issue> issues)
        {
            ClearIssueThumbnails();
            foreach (var issue in issues)
            {
                try
                {
                    var primaryImage = _imageService.GetIssueImages(issue.Id).FirstOrDefault();
                    if (primaryImage == null)
                    {
                        continue;
                    }

                    var imagePath = _imageService.GetImagePath(primaryImage);
                    if (!File.Exists(imagePath))
                    {
                        continue;
                    }

                    using (var source = Image.FromFile(imagePath))
                    {
                        var sizeIndex = Math.Max(0, _gridSizeSelector.SelectedIndex);
                        var dimensions = sizeIndex == 0
                            ? new System.Drawing.Size(56, 42)
                            : sizeIndex == 2
                                ? new System.Drawing.Size(96, 72)
                                : new System.Drawing.Size(72, 54);
                        var width = dimensions.Width;
                        var height = dimensions.Height;
                        var thumbnail = new Bitmap(width, height);
                        using (var graphics = System.Drawing.Graphics.FromImage(thumbnail))
                        {
                            graphics.Clear(System.Drawing.Color.WhiteSmoke);
                            graphics.InterpolationMode =
                                System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            var scale = Math.Min(
                                (double)width / source.Width,
                                (double)height / source.Height);
                            var drawWidth = Math.Max(1, (int)(source.Width * scale));
                            var drawHeight = Math.Max(1, (int)(source.Height * scale));
                            var destination = new Rectangle(
                                (width - drawWidth) / 2,
                                (height - drawHeight) / 2,
                                drawWidth,
                                drawHeight);
                            graphics.DrawImage(source, destination);
                        }

                        _issueThumbnails[issue.Id] = thumbnail;
                    }
                }
                catch (Exception exception) when (IsImageOperationError(exception))
                {
                    // Keep the issue visible even when one snapshot is unavailable or invalid.
                }
            }
        }

        private void ClearIssueThumbnails()
        {
            foreach (var thumbnail in _issueThumbnails.Values)
            {
                thumbnail.Dispose();
            }

            _issueThumbnails.Clear();
        }

        private static DataGridViewTextBoxColumn CreateColumn(
            string header,
            string property,
            DataGridViewAutoSizeColumnMode sizing)
        {
            return new DataGridViewTextBoxColumn
            {
                Name = header,
                HeaderText = header,
                DataPropertyName = property,
                ReadOnly = true,
                AutoSizeMode = sizing,
                SortMode = DataGridViewColumnSortMode.Programmatic
            };
        }

        private static DataGridViewTextBoxColumn CreateEditableTextColumn(
            string name,
            DataGridViewAutoSizeColumnMode sizing)
        {
            return new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = name,
                AutoSizeMode = sizing,
                SortMode = DataGridViewColumnSortMode.Programmatic
            };
        }

        private void IssuesGrid_DataBindingComplete(
            object sender,
            DataGridViewBindingCompleteEventArgs e)
        {
            foreach (DataGridViewRow row in _issuesGrid.Rows)
            {
                var issue = row.DataBoundItem as Issue;
                if (issue == null)
                {
                    continue;
                }

                row.Cells["Status"].Value = issue.Status;
                row.Cells["Priority"].Value = issue.Priority;
                row.Cells["Level"].Value = issue.Level;
                row.Cells["Location"].Value = issue.Location;
                row.Cells["Assignee"].Value = issue.Assignee;
                row.Cells["Due date"].Value = issue.DueDate.HasValue
                    ? (object)issue.DueDate.Value.Date
                    : null;
            }

            ApplyRowSize();
        }

        private void IssuesGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (_issuesGrid.IsCurrentCellDirty
                && (_issuesGrid.CurrentCell is DataGridViewComboBoxCell
                    || _issuesGrid.CurrentCell is DataGridViewDateTimePickerCell))
            {
                _issuesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        private void IssuesGrid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0
                || e.ColumnIndex < 0
                || (_issuesGrid.Columns[e.ColumnIndex].Name != "Status"
                    && _issuesGrid.Columns[e.ColumnIndex].Name != "Priority"
                    && _issuesGrid.Columns[e.ColumnIndex].Name != "Assignee"
                    && _issuesGrid.Columns[e.ColumnIndex].Name != "Due date"
                    && _issuesGrid.Columns[e.ColumnIndex].Name != "Level"
                    && _issuesGrid.Columns[e.ColumnIndex].Name != "Location"))
            {
                return;
            }

            var row = _issuesGrid.Rows[e.RowIndex];
            var issue = row.DataBoundItem as Issue;
            var statusValue = row.Cells["Status"].Value;
            var priorityValue = row.Cells["Priority"].Value;
            var assigneeValue = row.Cells["Assignee"].Value as string ?? string.Empty;
            var dueDateValue = row.Cells["Due date"].Value;
            var levelValue = row.Cells["Level"].Value as string ?? string.Empty;
            var locationValue = row.Cells["Location"].Value as string ?? string.Empty;
            if (issue == null
                || !(statusValue is IssueStatus)
                || !(priorityValue is IssuePriority)
                || (dueDateValue != null
                    && dueDateValue != DBNull.Value
                    && !(dueDateValue is DateTime)))
            {
                return;
            }

            var status = (IssueStatus)statusValue;
            var priority = (IssuePriority)priorityValue;
            var dueDate = dueDateValue is DateTime
                ? (DateTime?)((DateTime)dueDateValue).Date
                : null;
            if (issue.Status == status
                && issue.Priority == priority
                && string.Equals(issue.Assignee, assigneeValue, StringComparison.Ordinal)
                && issue.DueDate == dueDate
                && string.Equals(issue.Level, levelValue, StringComparison.Ordinal)
                && string.Equals(issue.Location, locationValue, StringComparison.Ordinal))
            {
                return;
            }

            var updatedIssue = new Issue(
                issue.Id,
                issue.Title,
                issue.Description,
                status,
                priority,
                assigneeValue,
                issue.CreatedAtUtc,
                DateTime.UtcNow,
                issue.SourceType,
                issue.SourceReference,
                issue.ViewpointReference,
                dueDate,
                levelValue,
                locationValue,
                issue.IssueNumber);

            BeginInvoke(new Action(() => SaveIssueGridChanges(updatedIssue)));
        }

        private void SaveIssueGridChanges(Issue updatedIssue)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            RunStorageAction(() =>
            {
                try
                {
                    _database.Update(updatedIssue);
                }
                finally
                {
                    ReloadIssues();
                }
            });
        }

        private void ReloadIssues()
        {
            RunStorageAction(() =>
            {
                var issues = _database.GetAll();
                _issuesGrid.DataSource = null;
                _bindingSource.DataSource = null;
                _allIssues = issues;
                LoadIssueThumbnails(_allIssues);
                RefreshAssigneeFilter();
                ApplyFilters();
            });
        }

        internal void RefreshIssues()
        {
            ReloadIssues();
        }

        private void RefreshAssigneeFilter()
        {
            var assignees = _allIssues
                .Select(issue => issue.Assignee)
                .Where(assignee => !string.IsNullOrWhiteSpace(assignee))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(assignee => assignee, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _availableAssignees = assignees;
            var availableAssignees = new HashSet<string>(
                assignees,
                StringComparer.OrdinalIgnoreCase);
            _selectedAssignees.RemoveWhere(assignee =>
                assignee.Length > 0 && !availableAssignees.Contains(assignee));

            var assigneeOptions = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(string.Empty, "Unassigned")
            };
            assigneeOptions.AddRange(assignees.Select(assignee =>
                new KeyValuePair<string, string>(assignee, assignee)));
            ((DataGridViewComboBoxColumn)_issuesGrid.Columns["Assignee"]).DataSource =
                assigneeOptions;
            UpdateFilterButtonText(
                _assigneeFilter,
                "All assignees",
                _selectedAssignees.Count,
                GetAssigneeFilterOptions().Count);
        }

        private void DashboardButton_Click(object sender, EventArgs e)
        {
            IList<Issue> issues = null;
            RunStorageAction(() => issues = _database.GetAll());
            if (issues == null)
            {
                return;
            }

            using (var dashboard = new DashboardForm(issues))
            {
                dashboard.ShowDialog(this);
            }
        }

        private async void BackupButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "bimbackup",
                FileName = "BIMIssueManager.bimbackup",
                Filter = "BIM Issue Manager backup (*.bimbackup)|*.bimbackup",
                OverwritePrompt = true,
                Title = "Back up BIM Issue Manager data"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previousCountText = _countLabel.Text;
                Exception operationError = null;
                Enabled = false;
                UseWaitCursor = true;
                _countLabel.Text = "Creating backup...";
                try
                {
                    var destination = dialog.FileName;
                    await Task.Run(() => _backupService.CreateBackup(destination));
                }
                catch (Exception exception) when (IsBackupOperationError(exception))
                {
                    operationError = exception;
                }
                finally
                {
                    Enabled = true;
                    UseWaitCursor = false;
                    _countLabel.Text = previousCountText;
                }

                if (operationError != null)
                {
                    ShowBackupError(operationError);
                    return;
                }

                MessageBox.Show(
                    this,
                    "The issue database and attached snapshots were backed up successfully.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private async void RestoreButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                DefaultExt = "bimbackup",
                Filter = "BIM Issue Manager backup (*.bimbackup)|*.bimbackup",
                Title = "Restore BIM Issue Manager data"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var confirmation = MessageBox.Show(
                    this,
                    "Restoring this backup will replace all current issues and attached snapshots for this model. "
                        + "The current data will first be saved to a safety backup in the model data folder. "
                        + "Continue?",
                    "Confirm restore",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirmation != DialogResult.Yes)
                {
                    return;
                }

                var previousCountText = _countLabel.Text;
                Exception operationError = null;
                string safetyBackup = null;
                Enabled = false;
                UseWaitCursor = true;
                _countLabel.Text = "Restoring backup...";
                try
                {
                    var source = dialog.FileName;
                    safetyBackup = await Task.Run(
                        () => _backupService.RestoreBackup(source));
                }
                catch (Exception exception) when (IsBackupOperationError(exception))
                {
                    operationError = exception;
                }
                finally
                {
                    Enabled = true;
                    UseWaitCursor = false;
                    _countLabel.Text = previousCountText;
                }

                if (operationError != null)
                {
                    ShowBackupError(operationError);
                    return;
                }

                ReloadIssues();
                MessageBox.Show(
                    this,
                    "The backup was restored successfully."
                        + Environment.NewLine
                        + "Safety backup: "
                        + safetyBackup,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private void IssuesGrid_ColumnHeaderMouseClick(
            object sender,
            DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 0)
            {
                return;
            }

            var columnName = _issuesGrid.Columns[e.ColumnIndex].Name;
            if (columnName == "Thumbnail")
            {
                return;
            }

            if (string.Equals(
                    _sortColumnName,
                    columnName,
                    StringComparison.Ordinal))
            {
                _sortDescending = !_sortDescending;
            }
            else
            {
                _sortColumnName = columnName;
                _sortDescending = false;
            }

            UpdateSortGlyph();
            ApplyFilters();
        }

        private void UpdateSortGlyph()
        {
            foreach (DataGridViewColumn column in _issuesGrid.Columns)
            {
                if (column.SortMode != DataGridViewColumnSortMode.Programmatic)
                {
                    continue;
                }

                column.HeaderCell.SortGlyphDirection =
                    string.Equals(
                        column.Name,
                        _sortColumnName,
                        StringComparison.Ordinal)
                        ? (_sortDescending
                            ? SortOrder.Descending
                            : SortOrder.Ascending)
                        : SortOrder.None;
            }
        }

        private IEnumerable<Issue> SortIssues(IEnumerable<Issue> issues)
        {
            switch (_sortColumnName)
            {
                case "Issue ID":
                    return OrderIssues(issues, issue => issue.IssueNumber);
                case "Title":
                    return OrderIssues(
                        issues,
                        issue => issue.Title,
                        StringComparer.CurrentCultureIgnoreCase);
                case "Level":
                    return OrderIssues(
                        issues,
                        issue => issue.Level,
                        StringComparer.CurrentCultureIgnoreCase);
                case "Location":
                    return OrderIssues(
                        issues,
                        issue => issue.Location,
                        StringComparer.CurrentCultureIgnoreCase);
                case "Status":
                    return OrderIssues(
                        issues,
                        issue => IssueStatusDisplay.GetDisplayName(issue.Status),
                        StringComparer.CurrentCultureIgnoreCase);
                case "Priority":
                    return OrderIssues(
                        issues,
                        issue => issue.Priority.ToString(),
                        StringComparer.CurrentCultureIgnoreCase);
                case "Assignee":
                    return OrderIssues(
                        issues,
                        issue => issue.Assignee,
                        StringComparer.CurrentCultureIgnoreCase);
                case "Due date":
                    return _sortDescending
                        ? issues.OrderBy(issue => !issue.DueDate.HasValue)
                            .ThenByDescending(issue => issue.DueDate)
                        : issues.OrderBy(issue => !issue.DueDate.HasValue)
                            .ThenBy(issue => issue.DueDate);
                case "Source":
                    return OrderIssues(
                        issues,
                        issue => issue.SourceType.ToString(),
                        StringComparer.CurrentCultureIgnoreCase);
                default:
                    return issues;
            }
        }

        private IEnumerable<Issue> OrderIssues<TKey>(
            IEnumerable<Issue> issues,
            Func<Issue, TKey> keySelector,
            IComparer<TKey> comparer = null)
        {
            return _sortDescending
                ? issues.OrderByDescending(keySelector, comparer)
                : issues.OrderBy(keySelector, comparer);
        }

        private void ApplyFilters()
        {
            var searchText = _searchTextBox.Text.Trim();
            IEnumerable<Issue> filteredIssues = _allIssues;

            if (searchText.Length > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    ContainsText(issue.Title, searchText)
                    || ContainsText(issue.Description, searchText)
                    || ContainsText(issue.Assignee, searchText));
            }

            if (_selectedStatuses.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedStatuses.Contains(issue.Status));
            }

            if (_selectedPriorities.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedPriorities.Contains(issue.Priority));
            }

            if (_selectedAssignees.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedAssignees.Contains(issue.Assignee));
            }

            var results = SortIssues(filteredIssues).ToList();
            _bindingSource.DataSource = results;
            _issuesGrid.DataSource = _bindingSource;
            _countLabel.Text = results.Count == _allIssues.Count
                ? string.Format(CultureInfo.CurrentCulture, "{0} issues", results.Count)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} of {1} issues",
                    results.Count,
                    _allIssues.Count);
            ShowSelectedIssue();
        }

        private static bool ContainsText(string value, string searchText)
        {
            return !string.IsNullOrEmpty(value)
                && value.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ClearFiltersButton_Click(object sender, EventArgs e)
        {
            _searchTextBox.Clear();
            _selectedStatuses.Clear();
            _selectedPriorities.Clear();
            _selectedAssignees.Clear();
            UpdateFilterButtonText(_statusFilter, "All statuses", 0, 0);
            UpdateFilterButtonText(_priorityFilter, "All priorities", 0, 0);
            UpdateFilterButtonText(
                _assigneeFilter,
                "All assignees",
                0,
                GetAssigneeFilterOptions().Count);
            ApplyFilters();
        }

        private void ShowSelectedIssue()
        {
            var issue = _bindingSource.Current as Issue;
            _editButton.Enabled = issue != null;
            _deleteButton.Enabled = issue != null;
            _historyButton.Enabled = issue != null;
            _saveViewpointButton.Enabled = issue != null;
            _issueImagesButton.Enabled = issue != null;
            _goToViewpointButton.Enabled = issue != null
                && !string.IsNullOrWhiteSpace(issue.ViewpointReference);

            if (issue == null)
            {
                _titleValue.Text = string.Empty;
                _statusValue.Text = string.Empty;
                _priorityValue.Text = string.Empty;
                _assigneeValue.Text = string.Empty;
                _createdValue.Text = string.Empty;
                _updatedValue.Text = string.Empty;
                _sourceValue.Text = string.Empty;
                _dueDateValue.Text = string.Empty;
                _descriptionValue.Text = string.Empty;
                return;
            }

            _titleValue.Text = issue.Title;
            _statusValue.Text = IssueStatusDisplay.GetDisplayName(issue.Status);
            _priorityValue.Text = issue.Priority.ToString();
            _assigneeValue.Text = issue.Assignee;
            _createdValue.Text = issue.CreatedAtUtc.ToLocalTime().ToString(
                "g",
                CultureInfo.CurrentCulture);
            _updatedValue.Text = issue.UpdatedAtUtc.ToLocalTime().ToString(
                "g",
                CultureInfo.CurrentCulture);
            _dueDateValue.Text = issue.DueDate.HasValue
                ? issue.DueDate.Value.ToString("d", CultureInfo.CurrentCulture)
                : "Not set";
            _sourceValue.Text = issue.SourceType == IssueSourceType.Manual
                ? "Manual"
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} - {1}",
                    issue.SourceType,
                    issue.SourceReference);
            _descriptionValue.Text = issue.Description;
        }

        private void SaveViewpointButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (document.ActiveView == null)
            {
                MessageBox.Show(
                    this,
                    "Navisworks does not have an active view.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var savedViewpoints = document.SavedViewpoints;
            Guid previousViewpointId;
            var hasPreviousViewpointId = Guid.TryParse(
                issue.ViewpointReference,
                out previousViewpointId);
            SavedViewpoint newViewpoint = null;

            try
            {
                var capturedViewpoint = savedViewpoints.CaptureRuntimeOverrides();
                if (capturedViewpoint == null)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not return a viewpoint for the current view.");
                }

                var newIndex = savedViewpoints.Value.Count;
                savedViewpoints.AddCopy(capturedViewpoint);
                if (savedViewpoints.Value.Count <= newIndex)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not add the new saved viewpoint.");
                }

                newViewpoint = savedViewpoints.Value[newIndex] as SavedViewpoint;
                if (newViewpoint == null)
                {
                    throw new InvalidOperationException(
                        "Navisworks added an unsupported saved viewpoint.");
                }

                savedViewpoints.EditDisplayName(
                    newViewpoint,
                    "BIM Issue Manager - " + issue.Title);
            }
            catch (ArgumentException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowViewpointError(exception);
                return;
            }
            catch (InvalidOperationException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowViewpointError(exception);
                return;
            }

            try
            {
                if (newViewpoint.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign an identifier to the saved viewpoint.");
                }

                _database.UpdateViewpointReference(
                    issue.Id,
                    newViewpoint.Guid.ToString("D"));
            }
            catch (DbException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }
            catch (InvalidDataException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }
            catch (UnauthorizedAccessException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }
            catch (BadImageFormatException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }
            catch (IOException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }
            catch (InvalidOperationException exception)
            {
                RemoveUnreferencedViewpoint(savedViewpoints, newViewpoint);
                ShowStorageError(exception);
                return;
            }

            if (hasPreviousViewpointId && previousViewpointId != newViewpoint.Guid)
            {
                RemovePreviousViewpoint(savedViewpoints, previousViewpointId);
            }

            ReloadIssues();
            MessageBox.Show(
                this,
                "The viewpoint is linked to this issue. Save the Navisworks document to keep it available after closing the model.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void GoToViewpointButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            Guid viewpointId;
            if (!Guid.TryParse(issue.ViewpointReference, out viewpointId))
            {
                ShowMissingViewpointMessage();
                return;
            }

            try
            {
                var savedViewpoint =
                    document.SavedViewpoints.ResolveGuid(viewpointId) as SavedViewpoint;
                if (savedViewpoint == null)
                {
                    ShowMissingViewpointMessage();
                    return;
                }

                if (document.ActiveView == null)
                {
                    MessageBox.Show(
                        this,
                        "Navisworks does not have an active view.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                document.SavedViewpoints.CurrentSavedViewpoint = savedViewpoint;
            }
            catch (ArgumentException exception)
            {
                ShowViewpointError(exception);
            }
            catch (InvalidOperationException exception)
            {
                ShowViewpointError(exception);
            }
        }

        private void IssueImagesButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            OpenIssueImages(issue, false);
        }

        private void OpenIssueImages(Issue issue, bool viewOnly)
        {
            try
            {
                using (var dialog = new IssueImagesForm(
                    issue,
                    _modelKey,
                    _imageService,
                    viewOnly))
                {
                    dialog.ShowDialog(this);
                }

                if (!viewOnly)
                {
                    ReloadIssues();
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                MessageBox.Show(
                    this,
                    "The issue images could not be opened." + Environment.NewLine + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static bool IsImageOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is ExternalException
                || exception is OutOfMemoryException;
        }

        private Document GetActiveDocumentForModel()
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null
                || document.IsClear
                || string.IsNullOrWhiteSpace(document.FileName))
            {
                MessageBox.Show(
                    this,
                    "Please open and save a Navisworks document before using viewpoints.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            if (!string.Equals(
                document.FileName,
                _modelKey,
                StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    this,
                    "The active Navisworks document does not match the model linked to this issue list.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            return document;
        }

        private void RemoveUnreferencedViewpoint(
            Autodesk.Navisworks.Api.DocumentParts.DocumentSavedViewpoints savedViewpoints,
            SavedViewpoint viewpoint)
        {
            if (viewpoint == null)
            {
                return;
            }

            try
            {
                if (!savedViewpoints.Remove(viewpoint))
                {
                    ShowViewpointCleanupWarning(
                        "Navisworks did not remove the unlinked saved viewpoint from the model.");
                }
            }
            catch (ArgumentException exception)
            {
                ShowViewpointCleanupWarning(exception.Message);
            }
            catch (InvalidOperationException exception)
            {
                ShowViewpointCleanupWarning(exception.Message);
            }
        }

        private void ShowViewpointCleanupWarning(string detail)
        {
            MessageBox.Show(
                this,
                "The operation could not clean up an unlinked saved viewpoint."
                    + Environment.NewLine
                    + detail,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void RemovePreviousViewpoint(
            Autodesk.Navisworks.Api.DocumentParts.DocumentSavedViewpoints savedViewpoints,
            Guid viewpointId)
        {
            try
            {
                var previousViewpoint =
                    savedViewpoints.ResolveGuid(viewpointId) as SavedViewpoint;
                if (previousViewpoint != null
                    && !savedViewpoints.Remove(previousViewpoint))
                {
                    MessageBox.Show(
                        this,
                        "The new viewpoint is saved, but the previous saved viewpoint could not be removed from the model.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            catch (ArgumentException exception)
            {
                ShowViewpointError(exception);
            }
            catch (InvalidOperationException exception)
            {
                ShowViewpointError(exception);
            }
        }

        private void ShowViewpointError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The Navisworks viewpoint operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void ShowMissingViewpointMessage()
        {
            MessageBox.Show(
                this,
                "The saved viewpoint is not available in the active Navisworks document. Save a new viewpoint for this issue.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void NewButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new IssueEditorForm(null, true, _modelKey))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    var issue = dialog.ResultIssue;
                    _database.Add(issue);
                    AttachEditorImages(issue.Id, dialog.CapturedSnapshots);
                    ReloadIssues();
                });
            }
        }

        private void EditButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            using (var dialog = new IssueEditorForm(issue, false, _modelKey))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    _database.Update(dialog.ResultIssue);
                    AttachEditorImages(
                        dialog.ResultIssue.Id,
                        dialog.CapturedSnapshots);
                    ReloadIssues();
                });
            }
        }

        private void AttachEditorImages(Guid issueId, IList<Bitmap> snapshots)
        {
            var failures = new List<string>();
            for (var index = 0; index < snapshots.Count; index++)
            {
                try
                {
                    _imageService.AddSnapshot(issueId, snapshots[index]);
                }
                catch (Exception exception) when (IsImageOperationError(exception))
                {
                    failures.Add(
                        "Captured view " + (index + 1) + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                MessageBox.Show(
                    this,
                    "The issue was saved, but some captured views could not be attached:"
                        + Environment.NewLine
                        + string.Join(Environment.NewLine, failures),
                    "Image attachment warning",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void HistoryButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            IList<IssueHistoryEntry> history = null;
            RunStorageAction(() => history = _database.GetHistory(issue.Id));
            if (history == null)
            {
                return;
            }

            using (var dialog = new IssueHistoryForm(issue.Title, history))
            {
                dialog.ShowDialog(this);
            }
        }

        private void DeleteButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            var confirmation = MessageBox.Show(
                this,
                "Delete issue \"" + issue.Title + "\"? Its history and attached images will also be deleted. "
                    + "Any saved viewpoint in the Navisworks model will remain.",
                "Delete issue",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            RunStorageAction(() =>
            {
                try
                {
                    _imageService.DeleteIssue(issue.Id);
                }
                finally
                {
                    ReloadIssues();
                }
            });
        }

        private void ExportExcelButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xlsx",
                FileName = "BIM-Issues-" + DateTime.Now.ToString(
                    "yyyyMMdd-HHmm",
                    CultureInfo.InvariantCulture) + ".xlsx",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                OverwritePrompt = true,
                Title = "Export filtered issues"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var issues = _bindingSource.List.Cast<Issue>().ToList();
                    var imagesByIssueId = new Dictionary<Guid, byte[]>();
                    foreach (var issue in issues)
                    {
                        var primaryImage = _imageService
                            .GetIssueImages(issue.Id)
                            .FirstOrDefault();
                        if (primaryImage == null)
                        {
                            continue;
                        }

                        var imagePath = _imageService.GetImagePath(primaryImage);
                        if (!File.Exists(imagePath))
                        {
                            throw new FileNotFoundException(
                                "The primary image for "
                                    + issue.DisplayId
                                    + " could not be found.",
                                imagePath);
                        }

                        imagesByIssueId.Add(issue.Id, File.ReadAllBytes(imagePath));
                    }

                    var imageMode = ExcelImageExportMode.FloatingInCell;
                    if (imagesByIssueId.Count > 0)
                    {
                        using (var options = new ExcelImageExportOptionsForm())
                        {
                            if (options.ShowDialog(this) != DialogResult.OK)
                            {
                                return;
                            }

                            imageMode = options.ImageMode;
                        }
                    }

                    _excelService.Export(
                        issues,
                        imagesByIssueId,
                        dialog.FileName,
                        imageMode);
                    MessageBox.Show(
                        this,
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "Exported {0} filtered issue(s).",
                            _bindingSource.Count),
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (DbException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }
            }
        }

        private void ImportExcelButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                Multiselect = false,
                Title = "Import issues from Excel"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                IList<IssueExcelImportRow> previewRows = null;
                try
                {
                    previewRows = _excelService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll());
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidDataException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (DbException exception)
                {
                    ShowStorageError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }

                if (previewRows == null)
                {
                    return;
                }

                using (var preview = new IssueExcelImportPreviewForm(previewRows))
                {
                    if (preview.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var skippedDuplicates = 0;
                    var importedCount = -1;
                    RunStorageAction(() =>
                    {
                        importedCount = _database.AddImportedIssues(
                            preview.ImportableIssues,
                            out skippedDuplicates);
                    });

                    if (importedCount < 0)
                    {
                        return;
                    }

                    ReloadIssues();
                    MessageBox.Show(
                        this,
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "Imported {0} issue(s). Skipped {1} duplicate source row(s).",
                            importedCount,
                            skippedDuplicates),
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
        }

        private void ExportExcelTemplateButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xlsx",
                FileName = "BIM-Issue-Template.xlsx",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                OverwritePrompt = true,
                Title = "Save Excel import template"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    _excelService.ExportTemplate(dialog.FileName);
                    MessageBox.Show(
                        this,
                        "The standard Excel import template was saved.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }
            }
        }

        private void ExportBcfButton_Click(object sender, EventArgs e)
        {
            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "bcf",
                FileName = "BIM-Issues-" + DateTime.Now.ToString(
                    "yyyyMMdd-HHmm",
                    CultureInfo.InvariantCulture) + ".bcf",
                Filter = "BCF 2.1 file (*.bcf)|*.bcf",
                OverwritePrompt = true,
                Title = "Export filtered issues to BCF 2.1"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    int topicCount;
                    int viewpointCount;
                    int snapshotCount;
                    int skippedCount;
                    _bcfService.Export(
                        _bindingSource.List.Cast<Issue>().ToList(),
                        dialog.FileName,
                        document,
                        _imageService,
                        out topicCount,
                        out viewpointCount,
                        out snapshotCount,
                        out skippedCount);
                    MessageBox.Show(
                        this,
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "Exported {0} filtered topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} unavailable attachment(s).",
                            topicCount,
                            viewpointCount,
                            snapshotCount,
                            skippedCount),
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        skippedCount == 0
                            ? MessageBoxIcon.Information
                            : MessageBoxIcon.Warning);
                }
                catch (Exception exception) when (IsBcfOperationError(exception))
                {
                    ShowBcfError(exception);
                }
            }
        }

        private void ImportBcfButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = "BCF 2.1 file (*.bcf)|*.bcf",
                Multiselect = false,
                Title = "Import issues from BCF 2.1"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                IList<BcfImportRow> previewRows;
                try
                {
                    previewRows = _bcfService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll());
                }
                catch (Exception exception) when (IsBcfOperationError(exception))
                {
                    ShowBcfError(exception);
                    return;
                }

                using (var preview = new BcfImportPreviewForm(previewRows))
                {
                    if (preview.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var document = GetActiveDocumentForModel();
                    if (document == null)
                    {
                        return;
                    }

                    var importedCount = 0;
                    var skippedCount = previewRows.Count(row => !row.IsImportable);
                    var viewpointCount = 0;
                    var snapshotCount = 0;
                    var warnings = new List<string>();
                    foreach (var row in preview.ImportableTopics)
                    {
                        try
                        {
                            if (!_database.AddFromSource(row.Issue))
                            {
                                skippedCount++;
                                continue;
                            }

                            importedCount++;
                        }
                        catch (Exception exception) when (IsBcfStorageError(exception))
                        {
                            skippedCount++;
                            AddBcfWarning(
                                warnings,
                                row.Title + ": issue could not be saved. " + exception.Message);
                            continue;
                        }

                        if (row.Camera != null)
                        {
                            try
                            {
                                SaveImportedBcfViewpoint(document, row);
                                viewpointCount++;
                            }
                            catch (Exception exception) when (IsBcfOperationError(exception))
                            {
                                AddBcfWarning(
                                    warnings,
                                    row.Title + ": viewpoint was skipped. " + exception.Message);
                            }
                        }

                        foreach (var snapshot in row.Snapshots)
                        {
                            try
                            {
                                using (var stream = new MemoryStream(snapshot, false))
                                using (var image = Image.FromStream(stream))
                                using (var bitmap = new Bitmap(image))
                                {
                                    _imageService.AddSnapshot(row.Issue.Id, bitmap);
                                }

                                snapshotCount++;
                            }
                            catch (Exception exception) when (IsImageOperationError(exception))
                            {
                                AddBcfWarning(
                                    warnings,
                                    row.Title + ": snapshot was skipped. " + exception.Message);
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(row.Details))
                        {
                            AddBcfWarning(warnings, row.Title + ": " + row.Details);
                        }
                    }

                    ReloadIssues();
                    var message = string.Format(
                        CultureInfo.CurrentCulture,
                        "Imported {0} topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} duplicate or invalid topic(s).",
                        importedCount,
                        viewpointCount,
                        snapshotCount,
                        skippedCount);
                    if (viewpointCount > 0)
                    {
                        message += Environment.NewLine
                            + "Save the Navisworks document to keep the imported viewpoints.";
                    }

                    if (warnings.Count > 0)
                    {
                        message += Environment.NewLine
                            + Environment.NewLine
                            + "Some items need attention:"
                            + Environment.NewLine
                            + string.Join(Environment.NewLine, warnings);
                    }

                    MessageBox.Show(
                        this,
                        message,
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        warnings.Count == 0
                            ? MessageBoxIcon.Information
                            : MessageBoxIcon.Warning);
                }
            }
        }

        private void SaveImportedBcfViewpoint(Document document, BcfImportRow row)
        {
            var savedViewpoints = document.SavedViewpoints;
            var viewpoint = BcfService.CreateNavisworksViewpoint(document, row.Camera);
            var previousCount = savedViewpoints.Value.Count;
            savedViewpoints.AddCopy(new SavedViewpoint(viewpoint));
            if (savedViewpoints.Value.Count <= previousCount)
            {
                throw new InvalidOperationException(
                    "Navisworks did not add the imported viewpoint.");
            }

            var savedViewpoint =
                savedViewpoints.Value[previousCount] as SavedViewpoint;
            if (savedViewpoint == null)
            {
                throw new InvalidOperationException(
                    "Navisworks added an unsupported imported viewpoint.");
            }

            try
            {
                if (savedViewpoint.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign a GUID to the imported viewpoint.");
                }

                savedViewpoints.EditDisplayName(
                    savedViewpoint,
                    "BIM Issue Manager - BCF - " + row.Title);
                _database.UpdateViewpointReference(
                    row.Issue.Id,
                    savedViewpoint.Guid.ToString("D"));
            }
            catch (Exception exception) when (IsBcfOperationError(exception))
            {
                var removed = savedViewpoints.Remove(savedViewpoint);
                if (!removed)
                {
                    throw new InvalidOperationException(
                        "The imported viewpoint could not be linked or removed from the model.",
                        exception);
                }

                throw;
            }
        }

        private static void AddBcfWarning(IList<string> warnings, string warning)
        {
            if (warnings.Count < 20)
            {
                warnings.Add(warning);
            }
        }

        private static bool IsBcfStorageError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is BadImageFormatException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException;
        }

        private static bool IsBcfOperationError(Exception exception)
        {
            return IsBcfStorageError(exception)
                || exception is ExternalException
                || exception is OutOfMemoryException
                || exception is NotSupportedException;
        }

        private void ShowBcfError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The BCF operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void ShowExcelError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The Excel operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static bool IsBackupOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is ArgumentException
                || exception is InvalidOperationException
                || exception is System.Xml.XmlException
                || exception is FormatException;
        }

        private void ShowBackupError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The backup operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void RunStorageAction(Action action)
        {
            try
            {
                action();
            }
            catch (DbException exception)
            {
                ShowStorageError(exception);
            }
            catch (InvalidDataException exception)
            {
                ShowStorageError(exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                ShowStorageError(exception);
            }
            catch (BadImageFormatException exception)
            {
                ShowStorageError(exception);
            }
            catch (IOException exception)
            {
                ShowStorageError(exception);
            }
            catch (InvalidOperationException exception)
            {
                ShowStorageError(exception);
            }
        }

        private sealed class FilterOption<T>
        {
            public T Value { get; }
            public string DisplayName { get; }

            public FilterOption(T value, string displayName)
            {
                Value = value;
                DisplayName = displayName;
            }
        }

        private void ShowStorageError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The issue database operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
