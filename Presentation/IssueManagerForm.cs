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
        private readonly ComboBox _statusFilter;
        private readonly ComboBox _priorityFilter;
        private readonly ComboBox _assigneeFilter;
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
            _editButton = new Button
            {
                Text = "Edit",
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
            _statusFilter = CreateFilterCombo(120);
            _priorityFilter = CreateFilterCombo(115);
            _assigneeFilter = CreateFilterCombo(150);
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
            Height = 680;
            MinimumSize = new System.Drawing.Size(850, 500);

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

            _statusFilter.Items.Add("All statuses");
            _statusFilter.Format += (sender, args) =>
            {
                if (args.ListItem is IssueStatus status)
                {
                    args.Value = IssueStatusDisplay.GetDisplayName(status);
                }
            };
            foreach (IssueStatus status in Enum.GetValues(typeof(IssueStatus)))
            {
                _statusFilter.Items.Add(status);
            }

            _priorityFilter.Items.Add("All priorities");
            foreach (IssuePriority priority in Enum.GetValues(typeof(IssuePriority)))
            {
                _priorityFilter.Items.Add(priority);
            }

            _assigneeFilter.Items.Add("All assignees");
            _statusFilter.SelectedIndex = 0;
            _priorityFilter.SelectedIndex = 0;
            _assigneeFilter.SelectedIndex = 0;

            _searchTextBox.TextChanged += (sender, args) => ApplyFilters();
            _statusFilter.SelectedIndexChanged += (sender, args) => ApplyFilters();
            _priorityFilter.SelectedIndexChanged += (sender, args) => ApplyFilters();
            _assigneeFilter.SelectedIndexChanged += (sender, args) => ApplyFilters();

            var filterToolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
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

            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                Size = new System.Drawing.Size(1080, 580),
                SplitterDistance = 650,
                Panel1MinSize = 360,
                Panel2MinSize = 280
            };
            splitContainer.Panel1.Controls.Add(_issuesGrid);
            splitContainer.Panel2.Controls.Add(CreateDetailsPanel());

            var statusStrip = new StatusStrip();
            statusStrip.Items.Add(_countLabel);

            Controls.Add(splitContainer);
            Controls.Add(filterToolbar);
            Controls.Add(toolbar);
            Controls.Add(statusStrip);
            MainMenuStrip = null;

            _issuesGrid.SelectionChanged += (sender, args) => ShowSelectedIssue();
            _bindingSource.CurrentChanged += (sender, args) => ShowSelectedIssue();
        }

        private static ComboBox CreateFilterCombo(int width)
        {
            return new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FormattingEnabled = true,
                Width = width
            };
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
                ColumnCount = 2,
                RowCount = 11,
                Padding = new Padding(12)
            };
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
            details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            AddDetail(details, "Title", _titleValue, 0);
            AddDetail(details, "Status", _statusValue, 1);
            AddDetail(details, "Priority", _priorityValue, 2);
            AddDetail(details, "Assignee", _assigneeValue, 3);
            AddDetail(details, "Created", _createdValue, 4);
            AddDetail(details, "Updated", _updatedValue, 5);
            AddDetail(details, "Source", _sourceValue, 6);
            AddDetail(details, "Due date", _dueDateValue, 7);
            AddDetail(details, "Description", _descriptionValue, 8);
            var viewpointActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            viewpointActions.Controls.Add(_saveViewpointButton);
            viewpointActions.Controls.Add(_goToViewpointButton);
            details.Controls.Add(new Label
            {
                Text = "Viewpoint",
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            }, 0, 9);
            details.Controls.Add(viewpointActions, 1, 9);
            details.Controls.Add(new Label
            {
                Text = "Images",
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            }, 0, 10);
            details.Controls.Add(_issueImagesButton, 1, 10);
            return details;
        }

        private static void AddDetail(
            TableLayoutPanel layout,
            string labelText,
            Control value,
            int row)
        {
            var label = new Label
            {
                Text = labelText,
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
            value.Dock = DockStyle.Fill;
            layout.Controls.Add(label, 0, row);
            layout.Controls.Add(value, 1, row);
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

        private static DataGridView CreateIssuesGrid()
        {
            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                Dock = DockStyle.Fill,
                MultiSelect = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };

            grid.Columns.Add(CreateColumn("Title", "Title", DataGridViewAutoSizeColumnMode.Fill));
            grid.Columns.Add(CreateColumn("Status", "Status", DataGridViewAutoSizeColumnMode.AllCells));
            grid.CellFormatting += FormatStatusCell;
            grid.Columns.Add(CreateColumn("Priority", "Priority", DataGridViewAutoSizeColumnMode.AllCells));
            grid.Columns.Add(CreateColumn("Assignee", "Assignee", DataGridViewAutoSizeColumnMode.AllCells));
            grid.Columns.Add(CreateColumn("Due date", "DueDate", DataGridViewAutoSizeColumnMode.AllCells));
            grid.Columns.Add(CreateColumn("Source", "SourceType", DataGridViewAutoSizeColumnMode.AllCells));
            grid.DataSource = null;
            return grid;
        }

        private static void FormatStatusCell(
            object sender,
            DataGridViewCellFormattingEventArgs args)
        {
            if (args.RowIndex < 0
                || args.ColumnIndex != 1
                || !(args.Value is IssueStatus))
            {
                return;
            }

            args.Value = IssueStatusDisplay.GetDisplayName((IssueStatus)args.Value);
            args.FormattingApplied = true;
        }

        private static DataGridViewTextBoxColumn CreateColumn(
            string header,
            string property,
            DataGridViewAutoSizeColumnMode sizing)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                DataPropertyName = property,
                AutoSizeMode = sizing,
                SortMode = DataGridViewColumnSortMode.Automatic
            };
        }

        private void ReloadIssues()
        {
            RunStorageAction(() =>
            {
                _allIssues = _database.GetAll();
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
            var selectedAssignee = _assigneeFilter.SelectedIndex > 0
                ? _assigneeFilter.SelectedItem as string
                : null;

            _assigneeFilter.BeginUpdate();
            try
            {
                _assigneeFilter.Items.Clear();
                _assigneeFilter.Items.Add("All assignees");

                foreach (var assignee in _allIssues
                    .Select(issue => issue.Assignee)
                    .Where(assignee => !string.IsNullOrWhiteSpace(assignee))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(assignee => assignee, StringComparer.OrdinalIgnoreCase))
                {
                    _assigneeFilter.Items.Add(assignee);
                }

                var selectedIndex = selectedAssignee == null
                    ? 0
                    : _assigneeFilter.Items.IndexOf(selectedAssignee);
                _assigneeFilter.SelectedIndex = selectedIndex < 0
                    ? 0
                    : selectedIndex;
            }
            finally
            {
                _assigneeFilter.EndUpdate();
            }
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

            if (_statusFilter.SelectedIndex > 0)
            {
                var status = (IssueStatus)_statusFilter.SelectedItem;
                filteredIssues = filteredIssues.Where(issue => issue.Status == status);
            }

            if (_priorityFilter.SelectedIndex > 0)
            {
                var priority = (IssuePriority)_priorityFilter.SelectedItem;
                filteredIssues = filteredIssues.Where(issue => issue.Priority == priority);
            }

            if (_assigneeFilter.SelectedIndex > 0)
            {
                var assignee = (string)_assigneeFilter.SelectedItem;
                filteredIssues = filteredIssues.Where(issue =>
                    string.Equals(
                        issue.Assignee,
                        assignee,
                        StringComparison.OrdinalIgnoreCase));
            }

            var results = filteredIssues.ToList();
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
            _statusFilter.SelectedIndex = 0;
            _priorityFilter.SelectedIndex = 0;
            _assigneeFilter.SelectedIndex = 0;
        }

        private void ShowSelectedIssue()
        {
            var issue = _bindingSource.Current as Issue;
            _editButton.Enabled = issue != null;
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

            try
            {
                using (var dialog = new IssueImagesForm(
                    issue,
                    _modelKey,
                    _imageService))
                {
                    dialog.ShowDialog(this);
                }

                ReloadIssues();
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
            using (var dialog = new IssueEditorForm())
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    _database.Add(dialog.ResultIssue);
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

            using (var dialog = new IssueEditorForm(issue))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    _database.Update(dialog.ResultIssue);
                    ReloadIssues();
                });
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
                    _excelService.Export(
                        _bindingSource.List.Cast<Issue>().ToList(),
                        dialog.FileName);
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
