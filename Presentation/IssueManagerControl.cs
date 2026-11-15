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
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl : UserControl
    {
        private enum IssueListLayoutMode
        {
            Auto,
            Table,
            Cards
        }

        private const int NarrowLayoutWidthThreshold = 680;
        private const int CompactHeaderWidthThreshold = 460;

        private IssueDatabase _database;
        private string _modelKey;
        private string _modelDisplayName;
        private readonly BindingSource _bindingSource;
        private readonly DataGridView _issuesGrid;
        private readonly IssueCardListBox _issueCardList;
        private ContextMenuStrip _issueContextMenu;
        private IssueListLayoutMode _layoutMode = IssueListLayoutMode.Auto;
        private bool _isCompactDetailsLayout;
        private bool _detailsBodyArranged;
        private bool _isApplyingResponsiveLayout;
        private Control _headerStorageBadge;
        private ToolStripStatusLabel _statusStorageLabel;
        private FlowLayoutPanel _toolbarBar;
        private FlowLayoutPanel _filterOptionsRow;
        private SplitContainer _splitContainer;
        private Panel _detailsContainer;
        private TableLayoutPanel _detailsRootTable;
        private TableLayoutPanel _detailsHeaderTable;
        private FlowLayoutPanel _detailsActionsFlow;
        private TableLayoutPanel _detailsBodyTable;
        private Control _levelField;
        private Control _locationField;
        private Control _assigneeField;
        private Control _dueDateField;
        private Control _createdField;
        private Control _updatedField;
        private Control _sourceField;
        private Control _rootCauseField;
        private Control _descriptionField;
        private Control _commentsField;
        private readonly Button _newButton;
        private readonly Button _editButton;
        private readonly Button _deleteButton;
        private readonly Button _historyButton;
        private readonly Button _importExcelButton;
        private readonly Button _exportExcelButton;
        private readonly Button _exportExcelTemplateButton;
        private readonly Button _importBcfButton;
        private readonly Button _exportBcfButton;
        private readonly Button _importButton;
        private ContextMenuStrip _importMenu;
        private readonly Button _exportButton;
        private ContextMenuStrip _exportMenu;
        private readonly Button _dashboardButton;
        private readonly Button _toolsButton;
        private ContextMenuStrip _toolsMenu;
        private readonly Button _viewMenuButton;
        private ContextMenuStrip _viewMenu;
        private readonly Button _resetFiltersButton;
        private Label _clearSearchLabel;
        private readonly Button _saveViewpointButton;
        private readonly Button _goToViewpointButton;
        private readonly Button _issueImagesButton;
        private readonly Button _highlightClashButton;
        private readonly Button _isolateClashButton;
        private readonly Button _setPinButton;
        private ContextMenuStrip _isolateMenu;
        private readonly ClashHighlightService _clashHighlightService = new ClashHighlightService();
        private readonly Button _refreshButton;
        private readonly ToolStripStatusLabel _countLabel;
        private ToolStripStatusLabel _statusInfoLabel;
        private readonly TextBox _searchTextBox;
        private readonly ComboBox _gridSizeSelector;
        private readonly ComboBox _rowSizeSelector;
        private readonly Button _statusFilter;
        private readonly Button _priorityFilter;
        private readonly Button _assigneeFilter;
        private readonly Button _dueFilter;
        private readonly Button _sourceFilter;
        private readonly Label _titleValue;
        private readonly Label _statusValue;
        private readonly Label _priorityValue;
        private readonly Label _assigneeValue;
        private readonly Label _createdValue;
        private readonly Label _updatedValue;
        private readonly Label _sourceValue;
        private readonly Label _dueDateValue;
        private readonly Label _levelValue;
        private readonly Label _locationValue;
        private readonly PillLabel _statusPill;
        private readonly PillLabel _priorityPill;
        private readonly TextBox _descriptionValue;
        private readonly ComboBox _rootCauseComboBox;
        private Label _commentsCaptionLabel;
        private readonly TextBox _commentsHistoryBox;
        private readonly TextBox _commentInputTextBox;
        private readonly Button _postCommentButton;
        private ContextMenuStrip _quickFieldMenu;
        private bool _suppressRootCauseCommit;
        private readonly IssueExcelService _excelService;
        private IssueBackupService _backupService;
        private readonly BcfService _bcfService;
        private IssueImageService _imageService;
        private Label _modelLabel;
        private IList<Issue> _allIssues = new List<Issue>();
        private readonly HashSet<IssueStatus> _selectedStatuses =
            new HashSet<IssueStatus>();
        private readonly HashSet<IssuePriority> _selectedPriorities =
            new HashSet<IssuePriority>();
        private readonly HashSet<string> _selectedAssignees =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<DueDateFilterOption> _selectedDueFilters =
            new HashSet<DueDateFilterOption>();
        private readonly HashSet<IssueSourceType> _selectedSources =
            new HashSet<IssueSourceType>();
        private IDictionary<Guid, int> _commentCounts =
            new Dictionary<Guid, int>();
        private IList<string> _availableAssignees = new List<string>();
        private readonly Dictionary<Guid, Image> _issueThumbnails =
            new Dictionary<Guid, Image>();
        private Font _gridViewFont;
        private Font _gridHeaderFont;
        private string _sortColumnName = "Issue ID";
        private bool _sortDescending = true;

        public IssueManagerControl()
        {
            _excelService = new IssueExcelService();
            _bcfService = new BcfService();
            _bindingSource = new BindingSource();
            _issuesGrid = CreateIssuesGrid();
            _issueCardList = new IssueCardListBox(GetIssueThumbnail, GetIssueCommentCount)
            {
                Dock = DockStyle.Fill,
                Visible = false
            };
            _issueCardList.DoubleClick += IssueCardList_DoubleClick;
            _issueCardList.MouseUp += IssueCardList_MouseUp;
            _issuesGrid.ColumnHeaderMouseClick += IssuesGrid_ColumnHeaderMouseClick;
            _issuesGrid.CellDoubleClick += IssuesGrid_CellDoubleClick;
            UpdateSortGlyph();
            ConfigureIssueContextMenu();
            _issuesGrid.CellFormatting += FormatThumbnailCell;
            _issuesGrid.CellPainting += IssuesGrid_CellPainting;
            _issuesGrid.DataBindingComplete += IssuesGrid_DataBindingComplete;
            _issuesGrid.CurrentCellDirtyStateChanged +=
                IssuesGrid_CurrentCellDirtyStateChanged;
            _issuesGrid.CellEndEdit += IssuesGrid_CellEndEdit;

            _newButton = new Button
            {
                Text = "➕ New",
                AutoSize = true
            };
            _refreshButton = new Button
            {
                Text = "🔄",
                AutoSize = false,
                Size = new Size(28, 26),
                MinimumSize = new Size(24, 26),
                MaximumSize = new Size(32, 26)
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
            _importButton = new Button
            {
                Text = "Import ▾",
                AutoSize = true
            };
            _exportButton = new Button
            {
                Text = "Export ▾",
                AutoSize = true
            };
            _dashboardButton = new Button
            {
                Text = "Dashboard",
                AutoSize = true
            };
            _toolsButton = new Button
            {
                Text = "Tools ▾",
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
            _highlightClashButton = new Button
            {
                Text = "Highlight clash",
                AutoSize = true,
                Enabled = false
            };
            _isolateClashButton = new Button
            {
                Text = "Isolate ▾",
                AutoSize = true,
                Enabled = false
            };
            _setPinButton = new Button
            {
                Text = "📍 Set pin",
                AutoSize = true,
                Enabled = false
            };
            _countLabel = new ToolStripStatusLabel("0 issues");
            _searchTextBox = new TextBox { Width = 170 };
            _gridSizeSelector = CreateViewSizeSelector();
            _rowSizeSelector = CreateViewSizeSelector();
            _statusFilter = CreateFilterButton("Status ▾");
            _priorityFilter = CreateFilterButton("Priority ▾");
            _assigneeFilter = CreateFilterButton("Assignee ▾");
            _dueFilter = CreateFilterButton("Due ▾");
            _sourceFilter = CreateFilterButton("Source ▾");
            _viewMenuButton = new Button
            {
                Text = "⚙️ View ▾",
                AutoSize = true
            };
            _resetFiltersButton = new Button
            {
                Text = "Reset",
                AutoSize = true
            };

            var toolTip = new ToolTip();
            toolTip.SetToolTip(_refreshButton, "Reload issues from model");
            toolTip.SetToolTip(_resetFiltersButton, "Reset all filters");
            toolTip.SetToolTip(_viewMenuButton, "Layout, sort, 3D pushpins & density settings");
            toolTip.SetToolTip(_highlightClashButton, "Highlight clashing Side A (Red) and Side B (Green)");
            toolTip.SetToolTip(_isolateClashButton, "Isolate clashing items (Hide others or Dim 85%)");
            toolTip.SetToolTip(_setPinButton, "Set or update 3D pushpin location from selection, viewport target, or camera focus");

            _titleValue = CreateValueLabel();
            _statusValue = CreateValueLabel();
            _priorityValue = CreateValueLabel();
            _assigneeValue = CreateValueLabel();
            _createdValue = CreateValueLabel();
            _updatedValue = CreateValueLabel();
            _sourceValue = CreateValueLabel();
            _dueDateValue = CreateValueLabel();
            _levelValue = CreateValueLabel();
            _locationValue = CreateValueLabel();
            _statusPill = new PillLabel();
            _priorityPill = new PillLabel();
            toolTip.SetToolTip(_statusPill, "Click to change status");
            toolTip.SetToolTip(_priorityPill, "Click to change priority");
            _statusPill.Click += (sender, args) => ShowQuickFieldMenuForPill(_statusPill, true);
            _priorityPill.Click += (sender, args) => ShowQuickFieldMenuForPill(_priorityPill, false);
            _saveViewpointButton.Click += SaveViewpointButton_Click;
            _goToViewpointButton.Click += GoToViewpointButton_Click;
            _issueImagesButton.Click += IssueImagesButton_Click;
            _highlightClashButton.Click += HighlightClashButton_Click;
            _isolateClashButton.Click += IsolateClashButton_Click;
            _setPinButton.Click += SetPinButton_Click;
            _descriptionValue = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill
            };
            _rootCauseComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Enabled = false
            };
            _rootCauseComboBox.Items.Add(string.Empty);
            foreach (var preset in IssueRootCausePresets.All)
            {
                _rootCauseComboBox.Items.Add(preset);
            }
            UiTheme.StyleInput(_rootCauseComboBox);
            toolTip.SetToolTip(_rootCauseComboBox, "Select or type a root cause");
            _rootCauseComboBox.SelectionChangeCommitted += (sender, args) =>
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(new Action(CommitSelectedIssueRootCause));
                }
            };
            _rootCauseComboBox.Leave += (sender, args) => CommitSelectedIssueRootCause();
            _rootCauseComboBox.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    CommitSelectedIssueRootCause();
                }
            };
            _commentsHistoryBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill
            };
            _commentInputTextBox = new TextBox
            {
                Enabled = false
            };
            _commentInputTextBox.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    PostCommentButton_Click(sender, EventArgs.Empty);
                }
            };
            _postCommentButton = new Button
            {
                Text = "Post",
                AutoSize = true,
                Enabled = false
            };
            _postCommentButton.Click += PostCommentButton_Click;

            MinimumSize = new System.Drawing.Size(320, 240);
            UiTheme.ApplyControl(this);
            StyleButtons();
            WireButtonEvents();
            ConfigureToolsMenu();
            ConfigureImportMenu();
            ConfigureExportMenu();
            ConfigureIsolateMenu();
            ConfigureViewMenu();

            BuildLayout();

            try
            {
                Autodesk.Navisworks.Api.Application.ActiveDocumentChanged += OnActiveDocumentChanged;
            }
            catch { }

            VisibleChanged += (s, e) =>
            {
                if (Visible && _database == null)
                {
                    AttachToActiveDocument();
                }
            };

            AttachToActiveDocument();
        }

        public IssueManagerControl(
            IssueDatabase database,
            string modelName,
            string modelKey)
            : this()
        {
            if (database != null && !string.IsNullOrWhiteSpace(modelKey))
            {
                AttachExplicitDocument(database, modelName, modelKey);
            }
        }

        public void AttachToActiveDocument()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(AttachToActiveDocument));
                return;
            }

            Document document = null;
            try
            {
                document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            }
            catch { }

            var modelKey = ResolveDocumentKey(document);
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                DetachDocument();
                return;
            }

            var modelName = ResolveDocumentDisplayName(document, modelKey);

            if (_database != null && string.Equals(_modelKey, modelKey, StringComparison.OrdinalIgnoreCase))
            {
                ReloadIssues();
                return;
            }

            try
            {
                BIMIssueManagerPlugin.EnsureSqliteReady();
                _database = new IssueDatabase(modelKey);
                _modelKey = modelKey;
                _modelDisplayName = modelName;
                _imageService = new IssueImageService(_database);
                _backupService = new IssueBackupService(_database, modelKey);

                UpdateModelDisplay(modelName);
                SetDocumentControlsEnabled(true);
                ReloadIssues();
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = "Connected";
                }
            }
            catch (Exception ex)
            {
                DetachDocument();
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = "Database error: " + ex.Message;
                }
            }
        }

        private static string ResolveDocumentKey(Document document)
        {
            if (document == null)
            {
                return null;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(document.FileName))
                {
                    return document.FileName;
                }
            }
            catch { }

            try
            {
                if (!string.IsNullOrWhiteSpace(document.CurrentFileName))
                {
                    return document.CurrentFileName;
                }
            }
            catch { }

            try
            {
                if (!string.IsNullOrWhiteSpace(document.SuggestedFileName))
                {
                    return document.SuggestedFileName;
                }
            }
            catch { }

            try
            {
                if (document.Models != null && document.Models.Count > 0)
                {
                    foreach (var model in document.Models)
                    {
                        if (!string.IsNullOrWhiteSpace(model.FileName))
                        {
                            return model.FileName;
                        }
                    }
                }
            }
            catch { }

            try
            {
                if (!string.IsNullOrWhiteSpace(document.Title))
                {
                    return document.Title;
                }
            }
            catch { }

            return null;
        }

        private static string ResolveDocumentDisplayName(Document document, string fallback)
        {
            if (document != null)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(document.Title))
                    {
                        return document.Title;
                    }
                }
                catch { }

                try
                {
                    if (!string.IsNullOrWhiteSpace(document.CurrentFileName))
                    {
                        return Path.GetFileName(document.CurrentFileName);
                    }
                }
                catch { }

                try
                {
                    if (!string.IsNullOrWhiteSpace(document.FileName))
                    {
                        return Path.GetFileName(document.FileName);
                    }
                }
                catch { }
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(fallback))
                {
                    return Path.GetFileName(fallback);
                }
            }
            catch { }

            return fallback ?? "No document open";
        }

        private void AttachExplicitDocument(IssueDatabase database, string modelName, string modelKey)
        {
            _clashHighlightService.Clear();
            IssuePinOverlayStore.Clear();
            _database = database;
            _modelKey = modelKey;
            _modelDisplayName = string.IsNullOrWhiteSpace(modelName) ? modelKey : modelName;
            _imageService = new IssueImageService(database);
            _backupService = new IssueBackupService(database, modelKey);

            UpdateModelDisplay(_modelDisplayName);
            SetDocumentControlsEnabled(true);
            ReloadIssues();
        }

        public void DetachDocument()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(DetachDocument));
                return;
            }

            _clashHighlightService.Clear();
            IssuePinOverlayStore.Clear();
            _database = null;
            _modelKey = null;
            _modelDisplayName = null;
            _imageService = null;
            _backupService = null;

            UpdateModelDisplay("No document open");
            _allIssues.Clear();
            _commentCounts = new Dictionary<Guid, int>();
            _issueCardList.DataSource = null;
            _issuesGrid.DataSource = null;
            _bindingSource.DataSource = null;
            _issueCardList.Invalidate();
            _countLabel.Text = "0 issues";
            if (_statusInfoLabel != null)
            {
                _statusInfoLabel.Text = "Please open a Navisworks document to manage issues.";
            }
            SetDocumentControlsEnabled(false);
            ShowSelectedIssue();
        }

        private void UpdateModelDisplay(string text)
        {
            if (_modelLabel != null)
            {
                _modelLabel.Text = "📁 " + text;
            }
        }

        private void OnActiveDocumentChanged(object sender, EventArgs e)
        {
            AttachToActiveDocument();
        }

        private void SetDocumentControlsEnabled(bool enabled)
        {
            // Core toolbar buttons always remain enabled so the user can interact
            // or trigger auto-connect when clicking them.
            if (_newButton != null) _newButton.Enabled = true;
            if (_importExcelButton != null) _importExcelButton.Enabled = true;
            if (_exportExcelButton != null) _exportExcelButton.Enabled = true;
            if (_exportExcelTemplateButton != null) _exportExcelTemplateButton.Enabled = true;
            if (_importBcfButton != null) _importBcfButton.Enabled = true;
            if (_exportBcfButton != null) _exportBcfButton.Enabled = true;
            if (_importButton != null) _importButton.Enabled = true;
            if (_exportButton != null) _exportButton.Enabled = true;
            if (_dashboardButton != null) _dashboardButton.Enabled = true;
            if (_toolsButton != null) _toolsButton.Enabled = true;
            if (_refreshButton != null) _refreshButton.Enabled = true;
            if (_viewMenuButton != null) _viewMenuButton.Enabled = true;
            if (_resetFiltersButton != null) _resetFiltersButton.Enabled = true;

            if (_searchTextBox != null) _searchTextBox.Enabled = enabled;
            if (_statusFilter != null) _statusFilter.Enabled = enabled;
            if (_priorityFilter != null) _priorityFilter.Enabled = enabled;
            if (_assigneeFilter != null) _assigneeFilter.Enabled = enabled;
            if (_dueFilter != null) _dueFilter.Enabled = enabled;
            if (_sourceFilter != null) _sourceFilter.Enabled = enabled;

            if (!enabled)
            {
                if (_editButton != null) _editButton.Enabled = false;
                if (_deleteButton != null) _deleteButton.Enabled = false;
                if (_historyButton != null) _historyButton.Enabled = false;
                if (_saveViewpointButton != null) _saveViewpointButton.Enabled = false;
                if (_goToViewpointButton != null) _goToViewpointButton.Enabled = false;
                if (_issueImagesButton != null) _issueImagesButton.Enabled = false;
                if (_highlightClashButton != null) _highlightClashButton.Enabled = false;
                if (_isolateClashButton != null) _isolateClashButton.Enabled = false;
                if (_setPinButton != null) _setPinButton.Enabled = false;
                if (_rootCauseComboBox != null) _rootCauseComboBox.Enabled = false;
                if (_commentInputTextBox != null) _commentInputTextBox.Enabled = false;
                if (_postCommentButton != null) _postCommentButton.Enabled = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    Autodesk.Navisworks.Api.Application.ActiveDocumentChanged -= OnActiveDocumentChanged;
                }
                catch { }

                _clashHighlightService.Clear();
                IssuePinOverlayStore.Clear();
                ClearIssueThumbnails();
                DisposeGridViewFonts();
                DisposeIssueContextMenu();
                DisposeQuickFieldMenu();
                DisposeToolsMenu();
                DisposeImportMenu();
                DisposeExportMenu();
                DisposeIsolateMenu();
                DisposeViewMenu();
            }

            base.Dispose(disposing);
        }

        private void WireButtonEvents()
        {
            _newButton.Click += NewButton_Click;
            _refreshButton.Click += (sender, args) =>
            {
                AttachToActiveDocument();
                ReloadIssues();
            };
            _editButton.Click += EditButton_Click;
            _deleteButton.Click += DeleteButton_Click;
            _historyButton.Click += HistoryButton_Click;
            _importExcelButton.Click += ImportExcelButton_Click;
            _exportExcelButton.Click += ExportExcelButton_Click;
            _exportExcelTemplateButton.Click += ExportExcelTemplateButton_Click;
            _importBcfButton.Click += ImportBcfButton_Click;
            _exportBcfButton.Click += ExportBcfButton_Click;
            _importButton.Click += ImportButton_Click;
            _exportButton.Click += ExportButton_Click;
            _dashboardButton.Click += DashboardButton_Click;
            _toolsButton.Click += ToolsButton_Click;
            _viewMenuButton.Click += ViewMenuButton_Click;
            _resetFiltersButton.Click += ClearFiltersButton_Click;
        }

        private void StyleButtons()
        {
            UiTheme.StylePrimaryButton(_newButton);
            UiTheme.StyleFilterButton(_refreshButton, false);
            _refreshButton.AutoSize = false;
            _refreshButton.Size = new Size(28, 26);
            _refreshButton.MinimumSize = new Size(26, 26);
            _refreshButton.MaximumSize = new Size(500, 26);
            _refreshButton.Height = 26;
            _refreshButton.Padding = new Padding(0);
            _refreshButton.Margin = new Padding(0);
            _refreshButton.Font = UiTheme.BodyFont;
            _refreshButton.TextAlign = ContentAlignment.MiddleCenter;
            UiTheme.StyleActionButton(_editButton);
            UiTheme.StyleActionButton(_deleteButton);
            UiTheme.StyleActionButton(_historyButton);
            UiTheme.StyleActionButton(_importExcelButton);
            UiTheme.StyleActionButton(_exportExcelButton);
            UiTheme.StyleActionButton(_exportExcelTemplateButton);
            UiTheme.StyleActionButton(_importBcfButton);
            UiTheme.StyleActionButton(_exportBcfButton);
            UiTheme.StyleActionButton(_importButton);
            UiTheme.StyleActionButton(_exportButton);
            UiTheme.StyleActionButton(_dashboardButton);
            UiTheme.StyleActionButton(_toolsButton);
            UiTheme.StyleActionButton(_saveViewpointButton);
            UiTheme.StyleActionButton(_goToViewpointButton);
            UiTheme.StyleActionButton(_issueImagesButton);
            UiTheme.StyleActionButton(_highlightClashButton);
            UiTheme.StyleActionButton(_isolateClashButton);
            UiTheme.StyleActionButton(_setPinButton);
            UpdateClashOverrideButtons();
            UiTheme.StyleFilterButton(_statusFilter, false);
            UiTheme.StyleFilterButton(_priorityFilter, false);
            UiTheme.StyleFilterButton(_assigneeFilter, false);
            UiTheme.StyleFilterButton(_dueFilter, false);
            UiTheme.StyleFilterButton(_sourceFilter, false);
            UiTheme.StyleFilterButton(_viewMenuButton, false);
            UiTheme.StyleFilterButton(_resetFiltersButton, false);
            _statusFilter.Text = "Status ▾";
            _priorityFilter.Text = "Priority ▾";
            _assigneeFilter.Text = "Assignee ▾";
            _dueFilter.Text = "Due ▾";
            _sourceFilter.Text = "Source ▾";
            _exportExcelTemplateButton.Text = "Template";
            _importButton.Text = "Import ▾";
            _exportButton.Text = "Export ▾";
            _toolsButton.Text = "Tools ▾";
            _viewMenuButton.Text = "⚙️ View ▾";
            _resetFiltersButton.Text = "Reset";
            _issueImagesButton.Text = "Images...";
        }

        private void ConfigureIssueContextMenu()
        {
            _issueContextMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };
            var editItem = _issueContextMenu.Items.Add("Edit");
            var deleteItem = _issueContextMenu.Items.Add("Delete");
            editItem.Click += EditButton_Click;
            deleteItem.Click += DeleteButton_Click;

            var setStatusItem = new ToolStripMenuItem("Set status");
            foreach (IssueStatus status in Enum.GetValues(typeof(IssueStatus)))
            {
                var targetStatus = status;
                var statusOption = new ToolStripMenuItem(
                    IssueStatusDisplay.GetDisplayName(targetStatus))
                {
                    Tag = targetStatus
                };
                statusOption.Click += (sender, args) => QuickUpdateIssueStatusOrPriority(
                    _bindingSource.Current as Issue,
                    targetStatus,
                    null);
                setStatusItem.DropDownItems.Add(statusOption);
            }

            var setPriorityItem = new ToolStripMenuItem("Set priority");
            foreach (IssuePriority priority in Enum.GetValues(typeof(IssuePriority)))
            {
                var targetPriority = priority;
                var priorityOption = new ToolStripMenuItem(targetPriority.ToString())
                {
                    Tag = targetPriority
                };
                priorityOption.Click += (sender, args) => QuickUpdateIssueStatusOrPriority(
                    _bindingSource.Current as Issue,
                    null,
                    targetPriority);
                setPriorityItem.DropDownItems.Add(priorityOption);
            }

            _issueContextMenu.Items.Add(new ToolStripSeparator());
            _issueContextMenu.Items.Add(setStatusItem);
            _issueContextMenu.Items.Add(setPriorityItem);

            _issueContextMenu.Opening += (sender, args) =>
            {
                var currentIssue = _bindingSource.Current as Issue;
                if (currentIssue == null
                    || (_issueContextMenu.SourceControl == _issuesGrid
                        && _issuesGrid.SelectedRows.Count == 0)
                    || (_issueContextMenu.SourceControl == _issueCardList
                        && _issueCardList.ShouldCancelContextMenu()))
                {
                    args.Cancel = true;
                    return;
                }

                var canMutate = _database != null;
                setStatusItem.Enabled = canMutate;
                setPriorityItem.Enabled = canMutate;
                foreach (ToolStripItem item in setStatusItem.DropDownItems)
                {
                    var menuItem = item as ToolStripMenuItem;
                    if (menuItem != null && menuItem.Tag is IssueStatus)
                    {
                        menuItem.Checked = (IssueStatus)menuItem.Tag == currentIssue.Status;
                    }
                }

                foreach (ToolStripItem item in setPriorityItem.DropDownItems)
                {
                    var menuItem = item as ToolStripMenuItem;
                    if (menuItem != null && menuItem.Tag is IssuePriority)
                    {
                        menuItem.Checked = (IssuePriority)menuItem.Tag == currentIssue.Priority;
                    }
                }
            };

            _issuesGrid.ContextMenuStrip = _issueContextMenu;
            _issuesGrid.MouseDown += IssuesGrid_MouseDown;
            _issueCardList.ContextMenuStrip = _issueContextMenu;
        }

        private void DisposeIssueContextMenu()
        {
            if (_issueContextMenu != null)
            {
                _issueContextMenu.Dispose();
                _issueContextMenu = null;
            }
        }

        private void DisposeQuickFieldMenu()
        {
            if (_quickFieldMenu != null)
            {
                _quickFieldMenu.Dispose();
                _quickFieldMenu = null;
            }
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

        private static Button CreateFilterButton(string text)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                AutoEllipsis = true,
                Padding = new Padding(6, 2, 6, 2)
            };
            UiTheme.StyleFilterButton(button, false);
            return button;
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
                "Status",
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
                "Priority",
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
                "Assignee",
                _selectedAssignees.Count,
                options.Count);
            ApplyFilters();
        }

        private void DueFilter_Click(object sender, EventArgs e)
        {
            var options = GetDueDateFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                "Filter by due date",
                options,
                _selectedDueFilters);
            if (selected == null)
            {
                return;
            }

            _selectedDueFilters.Clear();
            foreach (var dueOption in selected)
            {
                _selectedDueFilters.Add(dueOption);
            }

            UpdateFilterButtonText(
                _dueFilter,
                "Due",
                _selectedDueFilters.Count,
                options.Count);
            ApplyFilters();
        }

        private void SourceFilter_Click(object sender, EventArgs e)
        {
            var options = Enum.GetValues(typeof(IssueSourceType))
                .Cast<IssueSourceType>()
                .Select(source => new FilterOption<IssueSourceType>(
                    source,
                    FormatSourceDisplayName(source)))
                .ToList();
            var selected = ShowMultiSelectDialog(
                this,
                "Filter by source",
                options,
                _selectedSources);
            if (selected == null)
            {
                return;
            }

            _selectedSources.Clear();
            foreach (var source in selected)
            {
                _selectedSources.Add(source);
            }

            UpdateFilterButtonText(
                _sourceFilter,
                "Source",
                _selectedSources.Count,
                options.Count);
            ApplyFilters();
        }

        private static string FormatSourceDisplayName(IssueSourceType sourceType)
        {
            return sourceType == IssueSourceType.Bcf
                ? "BCF"
                : sourceType.ToString();
        }

        private static IList<FilterOption<DueDateFilterOption>> GetDueDateFilterOptions()
        {
            return new List<FilterOption<DueDateFilterOption>>
            {
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.Overdue,
                    "Overdue (Past due & active)"),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.DueToday,
                    "Due today"),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.DueThisWeek,
                    "Due within 7 days"),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.Upcoming,
                    "Upcoming (After 7 days)"),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.NoDueDate,
                    "No due date")
            };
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
                ShowIcon = false,
                ShowInTaskbar = false
            })
            {
                UiTheme.ApplyForm(dialog);

                var checkedList = new CheckedListBox
                {
                    CheckOnClick = true,
                    DisplayMember = "DisplayName",
                    Dock = DockStyle.Fill,
                    IntegralHeight = false,
                    Margin = new Padding(0)
                };
                UiTheme.StyleInput(checkedList);
                checkedList.Font = UiTheme.BodyFont;
                foreach (var option in options)
                {
                    var index = checkedList.Items.Add(option);
                    checkedList.SetItemChecked(
                        index,
                        selectedValues.Contains(option.Value));
                }

                var header = new Panel
                {
                    BackColor = UiTheme.Surface,
                    Dock = DockStyle.Fill,
                    Padding = new Padding(14, 6, 14, 6)
                };
                header.Paint += (sender, args) => UiTheme.DrawBottomBorder(
                    args.Graphics,
                    header.ClientSize);
                var headerLayout = new TableLayoutPanel
                {
                    BackColor = UiTheme.Surface,
                    ColumnCount = 1,
                    Dock = DockStyle.Fill,
                    RowCount = 2
                };
                headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                headerLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
                headerLayout.Controls.Add(
                    new Label
                    {
                        AutoEllipsis = true,
                        Dock = DockStyle.Fill,
                        Font = UiTheme.TitleFont,
                        ForeColor = UiTheme.Ink,
                        Text = title,
                        TextAlign = ContentAlignment.MiddleLeft
                    },
                    0,
                    0);
                headerLayout.Controls.Add(
                    new Label
                    {
                        AutoEllipsis = true,
                        Dock = DockStyle.Fill,
                        Font = UiTheme.SmallFont,
                        ForeColor = UiTheme.Ink3,
                        Text = "Selecting nothing shows every value.",
                        TextAlign = ContentAlignment.MiddleLeft
                    },
                    0,
                    1);
                header.Controls.Add(headerLayout);

                var listHost = new Panel
                {
                    BackColor = UiTheme.Canvas,
                    Dock = DockStyle.Fill,
                    Padding = new Padding(14, 10, 14, 10)
                };
                listHost.Controls.Add(checkedList);

                var applyButton = new Button
                {
                    Text = "Apply",
                    DialogResult = DialogResult.OK
                };
                UiTheme.StylePrimaryButton(applyButton);
                applyButton.Margin = new Padding(0, 4, 6, 4);
                var cancelButton = new Button
                {
                    Text = "Cancel",
                    DialogResult = DialogResult.Cancel
                };
                UiTheme.StyleActionButton(cancelButton);
                cancelButton.Margin = new Padding(0, 4, 0, 4);
                var clearButton = new Button { Text = "Clear" };
                UiTheme.StyleFilterButton(clearButton, false);
                var selectAllButton = new Button { Text = "Select all" };
                UiTheme.StyleFilterButton(selectAllButton, false);
                clearButton.Margin = new Padding(0, 4, 6, 4);
                selectAllButton.Margin = new Padding(0, 4, 6, 4);
                UiTheme.AlignButtonRow(applyButton, cancelButton, clearButton, selectAllButton);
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

                var footer = new Panel
                {
                    BackColor = UiTheme.Surface,
                    Dock = DockStyle.Fill,
                    Padding = new Padding(14, 4, 14, 4)
                };
                footer.Paint += (sender, args) =>
                {
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawLine(
                            pen,
                            0,
                            0,
                            footer.ClientSize.Width,
                            0);
                    }
                };
                var footerLayout = new TableLayoutPanel
                {
                    BackColor = UiTheme.Surface,
                    ColumnCount = 5,
                    Dock = DockStyle.Fill,
                    RowCount = 1
                };
                footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

                selectAllButton.Margin = new Padding(0, 0, 6, 0);
                clearButton.Margin = new Padding(0);
                applyButton.Margin = new Padding(0, 0, 6, 0);
                cancelButton.Margin = new Padding(0);
                foreach (var button in new[]
                {
                    selectAllButton,
                    clearButton,
                    applyButton,
                    cancelButton
                })
                {
                    button.Anchor = AnchorStyles.None;
                }

                footerLayout.Controls.Add(selectAllButton, 0, 0);
                footerLayout.Controls.Add(clearButton, 1, 0);
                footerLayout.Controls.Add(applyButton, 3, 0);
                footerLayout.Controls.Add(cancelButton, 4, 0);
                footer.Controls.Add(footerLayout);

                var shell = new TableLayoutPanel
                {
                    BackColor = UiTheme.Canvas,
                    ColumnCount = 1,
                    Dock = DockStyle.Fill,
                    RowCount = 3
                };
                shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
                shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
                shell.Controls.Add(header, 0, 0);
                shell.Controls.Add(listHost, 0, 1);
                shell.Controls.Add(footer, 0, 2);

                dialog.Controls.Add(shell);
                dialog.AcceptButton = applyButton;
                dialog.CancelButton = cancelButton;

                // Grow with the option count so short lists do not leave dead space.
                var rowHeight = Math.Max(24, checkedList.ItemHeight + 8);
                dialog.ClientSize = new System.Drawing.Size(
                    360,
                    Math.Min(460, Math.Max(240, 132 + (rowHeight * checkedList.Items.Count))));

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
            string caption,
            int selectedCount,
            int optionCount)
        {
            var isAll = selectedCount == 0 || selectedCount == optionCount;
            button.Text = isAll
                ? caption + " ▾"
                : caption + " (" + selectedCount.ToString(CultureInfo.CurrentCulture) + ") ▾";
            UiTheme.StyleFilterButton(button, !isAll);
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
            // Owner draw keeps the control height equal to the filter chips.
            var selector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 24,
                Width = 92
            };
            selector.Items.AddRange(new object[] { "Small", "Medium", "Large" });
            selector.SelectedIndex = 1;
            selector.DrawItem += (sender, args) =>
            {
                if (args.Index < 0)
                {
                    return;
                }

                args.DrawBackground();
                TextRenderer.DrawText(
                    args.Graphics,
                    selector.Items[args.Index].ToString(),
                    UiTheme.SmallFont,
                    new Rectangle(
                        args.Bounds.X + 4,
                        args.Bounds.Y,
                        Math.Max(0, args.Bounds.Width - 4),
                        args.Bounds.Height),
                    UiTheme.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                if ((args.State & DrawItemState.Focus) == DrawItemState.Focus)
                {
                    args.DrawFocusRectangle();
                }
            };
            return selector;
        }

        private static DataGridView CreateIssuesGrid()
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
                ColumnHeadersHeight = 36,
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
                RowTemplate = { Height = 60 }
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
            _issuesGrid.Columns["Issue ID"].Width = ScaleColumnWidth(92, scale);
            _issuesGrid.Columns["Thumbnail"].Width = ScaleColumnWidth(76, scale);
            _issuesGrid.Columns["Title"].MinimumWidth = ScaleColumnWidth(190, scale);
            _issuesGrid.Columns["Level"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Level"].Width = ScaleColumnWidth(90, scale);
            _issuesGrid.Columns["Location"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Location"].Width = ScaleColumnWidth(110, scale);
            _issuesGrid.Columns["Status"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Status"].Width = ScaleColumnWidth(132, scale);
            _issuesGrid.Columns["Priority"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Priority"].Width = ScaleColumnWidth(100, scale);
            _issuesGrid.Columns["Assignee"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Assignee"].Width = ScaleColumnWidth(150, scale);
            _issuesGrid.Columns["Due date"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Due date"].Width = ScaleColumnWidth(110, scale);
            _issuesGrid.Columns["Source"].AutoSizeMode =
                DataGridViewAutoSizeColumnMode.None;
            _issuesGrid.Columns["Source"].Width = ScaleColumnWidth(90, scale);

            LoadIssueThumbnails(_bindingSource.List.Cast<Issue>());
            _issuesGrid.Invalidate();
            _issueCardList?.Invalidate();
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
            var rowHeights = new[] { 48, 60, 76 };
            var densityIndex = Math.Max(0, _rowSizeSelector.SelectedIndex);
            var rowHeight = rowHeights[densityIndex];
            _issuesGrid.RowTemplate.Height = rowHeight;
            foreach (DataGridViewRow row in _issuesGrid.Rows)
            {
                row.Height = rowHeight;
            }

            _issueCardList?.SetDensity(densityIndex);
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

        private void IssueCardList_DoubleClick(object sender, EventArgs e)
        {
            var clientPoint = _issueCardList.PointToClient(
                System.Windows.Forms.Cursor.Position);
            if (!_issueCardList.HasItemAt(clientPoint))
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            if (_issueCardList.IsPointOnThumbnail(clientPoint))
            {
                OpenIssueImages(issue, true);
                return;
            }

            EditButton_Click(sender, e);
        }

        private Image GetIssueThumbnail(Guid issueId)
        {
            Image thumbnail;
            return _issueThumbnails.TryGetValue(issueId, out thumbnail) ? thumbnail : null;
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
                issue.IssueNumber,
                issue.RootCause,
                issue.PinX,
                issue.PinY,
                issue.PinZ);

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
                    TrySyncIssueToClashDetective(updatedIssue);
                }
                finally
                {
                    ReloadIssues();
                }
            });
        }

        public void ReloadIssues()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(ReloadIssues));
                return;
            }

            if (_database == null)
            {
                _issuesGrid.DataSource = null;
                _issueCardList.DataSource = null;
                _bindingSource.DataSource = null;
                _allIssues = new List<Issue>();
                _commentCounts = new Dictionary<Guid, int>();
                _countLabel.Text = "0 issues";
                _issueCardList.Invalidate();
                ShowSelectedIssue();
                return;
            }

            var currentIssue = _bindingSource.Current as Issue;
            var selectedIssueId = currentIssue != null ? currentIssue.Id : (Guid?)null;

            RunStorageAction(() =>
            {
                var issues = _database.GetAll();
                _commentCounts = _database.GetCommentCounts();
                _issuesGrid.DataSource = null;
                _issueCardList.DataSource = null;
                _bindingSource.DataSource = null;
                _allIssues = issues;
                LoadIssueThumbnails(_allIssues);
                RefreshAssigneeFilter();
                ApplyFilters(selectedIssueId);
            });
        }

        private int GetIssueCommentCount(Guid issueId)
        {
            int count;
            return _commentCounts != null && _commentCounts.TryGetValue(issueId, out count)
                ? count
                : 0;
        }

        private void IssueCardList_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _database == null)
            {
                return;
            }

            Issue issue;
            Rectangle pillScreenBounds;
            bool isStatusPill;
            if (!_issueCardList.TryHitPill(
                e.Location,
                out issue,
                out pillScreenBounds,
                out isStatusPill))
            {
                return;
            }

            ShowQuickFieldMenu(
                issue,
                new Point(pillScreenBounds.Left, pillScreenBounds.Bottom + 2),
                isStatusPill);
        }

        private void ShowQuickFieldMenuForPill(PillLabel pill, bool isStatusPill)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null || _database == null || pill == null || !pill.Visible)
            {
                return;
            }

            var screenPoint = pill.PointToScreen(new Point(0, pill.Height + 2));
            ShowQuickFieldMenu(issue, screenPoint, isStatusPill);
        }

        private void ShowQuickFieldMenu(Issue issue, Point screenLocation, bool isStatusPill)
        {
            if (issue == null || _database == null)
            {
                return;
            }

            DisposeQuickFieldMenu();
            _quickFieldMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };

            if (isStatusPill)
            {
                foreach (IssueStatus status in Enum.GetValues(typeof(IssueStatus)))
                {
                    var targetStatus = status;
                    var item = new ToolStripMenuItem(
                        IssueStatusDisplay.GetDisplayName(targetStatus))
                    {
                        Checked = issue.Status == targetStatus
                    };
                    item.Click += (sender, args) =>
                        QuickUpdateIssueStatusOrPriority(issue, targetStatus, null);
                    _quickFieldMenu.Items.Add(item);
                }
            }
            else
            {
                foreach (IssuePriority priority in Enum.GetValues(typeof(IssuePriority)))
                {
                    var targetPriority = priority;
                    var item = new ToolStripMenuItem(targetPriority.ToString())
                    {
                        Checked = issue.Priority == targetPriority
                    };
                    item.Click += (sender, args) =>
                        QuickUpdateIssueStatusOrPriority(issue, null, targetPriority);
                    _quickFieldMenu.Items.Add(item);
                }
            }

            _quickFieldMenu.Show(screenLocation);
        }

        private void QuickUpdateIssueStatusOrPriority(
            Issue issue,
            IssueStatus? newStatus,
            IssuePriority? newPriority)
        {
            if (issue == null || _database == null)
            {
                return;
            }

            var targetStatus = newStatus ?? issue.Status;
            var targetPriority = newPriority ?? issue.Priority;
            if (issue.Status == targetStatus && issue.Priority == targetPriority)
            {
                return;
            }

            var updatedIssue = new Issue(
                issue.Id,
                issue.Title,
                issue.Description,
                targetStatus,
                targetPriority,
                issue.Assignee,
                issue.CreatedAtUtc,
                DateTime.UtcNow,
                issue.SourceType,
                issue.SourceReference,
                issue.ViewpointReference,
                issue.DueDate,
                issue.Level,
                issue.Location,
                issue.IssueNumber,
                issue.RootCause,
                issue.PinX,
                issue.PinY,
                issue.PinZ);
            SaveIssueGridChanges(updatedIssue);
        }

        private void CommitSelectedIssueRootCause()
        {
            if (_suppressRootCauseCommit
                || _database == null
                || _rootCauseComboBox == null
                || !_rootCauseComboBox.Enabled)
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null
                || !(_rootCauseComboBox.Tag is Guid)
                || (Guid)_rootCauseComboBox.Tag != issue.Id)
            {
                return;
            }

            var newRootCause = (_rootCauseComboBox.Text ?? string.Empty).Trim();
            var currentRootCause = (issue.RootCause ?? string.Empty).Trim();
            if (string.Equals(newRootCause, currentRootCause, StringComparison.Ordinal))
            {
                return;
            }

            var updatedIssue = new Issue(
                issue.Id,
                issue.Title,
                issue.Description,
                issue.Status,
                issue.Priority,
                issue.Assignee,
                issue.CreatedAtUtc,
                DateTime.UtcNow,
                issue.SourceType,
                issue.SourceReference,
                issue.ViewpointReference,
                issue.DueDate,
                issue.Level,
                issue.Location,
                issue.IssueNumber,
                newRootCause,
                issue.PinX,
                issue.PinY,
                issue.PinZ);
            SaveIssueGridChanges(updatedIssue);
        }

        private void PostCommentButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            var body = (_commentInputTextBox.Text ?? string.Empty).Trim();
            if (body.Length == 0)
            {
                _commentInputTextBox.Focus();
                return;
            }

            RunStorageAction(() =>
            {
                try
                {
                    _database.AddComment(issue.Id, body, Environment.UserName);
                    _commentInputTextBox.Clear();
                }
                finally
                {
                    ReloadIssues();
                }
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
                "Assignee",
                _selectedAssignees.Count,
                GetAssigneeFilterOptions().Count);
        }

        private void DashboardButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        "Please open a Navisworks model before opening Dashboard.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            IList<Issue> issues = null;
            RunStorageAction(() => issues = _database.GetAll());
            if (issues == null)
            {
                return;
            }

            using (var dashboard = new DashboardForm(issues, _modelDisplayName))
            {
                dashboard.ShowDialog(this);
            }
        }

        private void ConfigureToolsMenu()
        {
            _toolsMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                Font = UiTheme.BodyFont
            };

            var syncClashItem = _toolsMenu.Items.Add("Sync with Clash Detective...");
            syncClashItem.Click += SyncClashButton_Click;

            _toolsMenu.Items.Add(new ToolStripSeparator());

            var backupItem = _toolsMenu.Items.Add("Backup...");
            backupItem.Click += BackupButton_Click;

            var restoreItem = _toolsMenu.Items.Add("Restore...");
            restoreItem.Click += RestoreButton_Click;

            _toolsMenu.Items.Add(new ToolStripSeparator());

            var renumberItem = _toolsMenu.Items.Add("Renumber issues...");
            renumberItem.Click += RenumberButton_Click;

            if (_toolsButton != null)
            {
                _toolsButton.ContextMenuStrip = _toolsMenu;
            }
        }

        private void DisposeToolsMenu()
        {
            if (_toolsMenu != null)
            {
                _toolsMenu.Dispose();
                _toolsMenu = null;
            }
        }

        private void ConfigureImportMenu()
        {
            _importMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                Font = UiTheme.BodyFont
            };

            var clashItem = _importMenu.Items.Add("From Clash Detective (Batch)...");
            clashItem.Click += ImportFromClashButton_Click;

            var viewpointItem = _importMenu.Items.Add("From Saved Viewpoints (Views to Issues)...");
            viewpointItem.Click += ImportFromViewpointsButton_Click;

            _importMenu.Items.Add(new ToolStripSeparator());

            var excelItem = _importMenu.Items.Add("Import from Excel (.xlsx)...");
            excelItem.Click += ImportExcelButton_Click;

            var bcfItem = _importMenu.Items.Add("Import from BCF (.bcfzip)...");
            bcfItem.Click += ImportBcfButton_Click;

            if (_importButton != null)
            {
                _importButton.ContextMenuStrip = _importMenu;
            }
        }

        private void DisposeImportMenu()
        {
            if (_importMenu != null)
            {
                _importMenu.Dispose();
                _importMenu = null;
            }
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            if (_importMenu == null || _importMenu.IsDisposed)
            {
                return;
            }

            try
            {
                if (_importMenu.Visible)
                {
                    _importMenu.Close();
                    return;
                }

                _importMenu.Show(_importButton, new Point(0, _importButton.Height));
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "Could not open Import menu: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void ConfigureExportMenu()
        {
            _exportMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                Font = UiTheme.BodyFont
            };

            var excelItem = _exportMenu.Items.Add("Export to Excel (.xlsx)...");
            excelItem.Click += ExportExcelButton_Click;

            var bcfItem = _exportMenu.Items.Add("Export to BCF (.bcfzip)...");
            bcfItem.Click += ExportBcfButton_Click;

            _exportMenu.Items.Add(new ToolStripSeparator());

            var templateItem = _exportMenu.Items.Add("Download Excel template...");
            templateItem.Click += ExportExcelTemplateButton_Click;

            if (_exportButton != null)
            {
                _exportButton.ContextMenuStrip = _exportMenu;
            }
        }

        private void DisposeExportMenu()
        {
            if (_exportMenu != null)
            {
                _exportMenu.Dispose();
                _exportMenu = null;
            }
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            if (_exportMenu == null || _exportMenu.IsDisposed)
            {
                return;
            }

            try
            {
                if (_exportMenu.Visible)
                {
                    _exportMenu.Close();
                    return;
                }

                _exportMenu.Show(_exportButton, new Point(0, _exportButton.Height));
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "Could not open Export menu: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void ConfigureViewMenu()
        {
            _viewMenu = new ContextMenuStrip
            {
                ShowImageMargin = true,
                Font = UiTheme.BodyFont
            };

            var layoutMenu = new ToolStripMenuItem("Layout");
            var autoLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add("Auto (Cards when narrow)");
            var tableLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add("Table");
            var cardLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add("Cards");

            autoLayout.Click += (s, e) =>
            {
                _layoutMode = IssueListLayoutMode.Auto;
                UpdateResponsiveLayout();
            };
            tableLayout.Click += (s, e) =>
            {
                _layoutMode = IssueListLayoutMode.Table;
                UpdateResponsiveLayout();
            };
            cardLayout.Click += (s, e) =>
            {
                _layoutMode = IssueListLayoutMode.Cards;
                UpdateResponsiveLayout();
            };

            var sortMenu = new ToolStripMenuItem("Sort By");
            var sortFields = new[]
            {
                "Issue ID",
                "Title",
                "Status",
                "Priority",
                "Assignee",
                "Due date",
                "Level",
                "Location",
                "Source"
            };
            var sortFieldItems = new List<ToolStripMenuItem>();
            foreach (var field in sortFields)
            {
                var columnName = field;
                var item = (ToolStripMenuItem)sortMenu.DropDownItems.Add(columnName);
                item.Tag = columnName;
                item.Click += (s, e) =>
                {
                    if (string.Equals(_sortColumnName, columnName, StringComparison.Ordinal))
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
                };
                sortFieldItems.Add(item);
            }

            sortMenu.DropDownItems.Add(new ToolStripSeparator());
            var sortAsc = (ToolStripMenuItem)sortMenu.DropDownItems.Add("Ascending");
            var sortDesc = (ToolStripMenuItem)sortMenu.DropDownItems.Add("Descending");
            sortAsc.Click += (s, e) =>
            {
                _sortDescending = false;
                UpdateSortGlyph();
                ApplyFilters();
            };
            sortDesc.Click += (s, e) =>
            {
                _sortDescending = true;
                UpdateSortGlyph();
                ApplyFilters();
            };

            var gridMenu = new ToolStripMenuItem("Grid Size");
            var smallGrid = gridMenu.DropDownItems.Add("Small (Compact)");
            var mediumGrid = gridMenu.DropDownItems.Add("Medium (Normal)");
            var largeGrid = gridMenu.DropDownItems.Add("Large");

            smallGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 0; };
            mediumGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 1; };
            largeGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 2; };

            var rowMenu = new ToolStripMenuItem("Row Density");
            var compactRow = rowMenu.DropDownItems.Add("Compact");
            var normalRow = rowMenu.DropDownItems.Add("Normal");
            var relaxedRow = rowMenu.DropDownItems.Add("Relaxed");

            compactRow.Click += (s, e) => { _rowSizeSelector.SelectedIndex = 0; };
            normalRow.Click += (s, e) => { _rowSizeSelector.SelectedIndex = 1; };
            relaxedRow.Click += (s, e) => { _rowSizeSelector.SelectedIndex = 2; };

            _viewMenu.Opening += (s, e) =>
            {
                autoLayout.Checked = _layoutMode == IssueListLayoutMode.Auto;
                tableLayout.Checked = _layoutMode == IssueListLayoutMode.Table;
                cardLayout.Checked = _layoutMode == IssueListLayoutMode.Cards;

                foreach (var item in sortFieldItems)
                {
                    item.Checked = string.Equals(
                        _sortColumnName,
                        item.Tag as string,
                        StringComparison.Ordinal);
                }

                sortAsc.Checked = !_sortDescending;
                sortDesc.Checked = _sortDescending;

                ((ToolStripMenuItem)smallGrid).Checked = _gridSizeSelector.SelectedIndex == 0;
                ((ToolStripMenuItem)mediumGrid).Checked = _gridSizeSelector.SelectedIndex == 1;
                ((ToolStripMenuItem)largeGrid).Checked = _gridSizeSelector.SelectedIndex == 2;

                ((ToolStripMenuItem)compactRow).Checked = _rowSizeSelector.SelectedIndex == 0;
                ((ToolStripMenuItem)normalRow).Checked = _rowSizeSelector.SelectedIndex == 1;
                ((ToolStripMenuItem)relaxedRow).Checked = _rowSizeSelector.SelectedIndex == 2;
            };

            _viewMenu.Items.Add(layoutMenu);
            _viewMenu.Items.Add(sortMenu);
            _viewMenu.Items.Add(new ToolStripSeparator());
            _viewMenu.Items.Add(gridMenu);
            _viewMenu.Items.Add(rowMenu);
            _viewMenu.Items.Add(new ToolStripSeparator());
            _viewMenu.Items.Add(CreatePushpinsViewMenu());
            _viewMenu.Items.Add(new ToolStripSeparator());

            var resetItem = _viewMenu.Items.Add("Reset all filters");
            resetItem.Click += ClearFiltersButton_Click;

            if (_viewMenuButton != null)
            {
                _viewMenuButton.ContextMenuStrip = _viewMenu;
            }
        }

        private ToolStripMenuItem CreatePushpinsViewMenu()
        {
            var pushpinsMenu = new ToolStripMenuItem("3D pushpins");
            var showPinsItem = new ToolStripMenuItem("Show 3D pushpins");
            showPinsItem.Click += (sender, args) =>
            {
                IssuePinOverlayStore.IsEnabled = !IssuePinOverlayStore.IsEnabled;
                if (IssuePinOverlayStore.IsEnabled)
                {
                    SyncPushpinOverlayStore(_bindingSource.DataSource as IEnumerable<Issue> ?? _allIssues);
                }
                else
                {
                    IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));
                }
            };

            var pickPinsItem = new ToolStripMenuItem("Pick issue pins in 3D view");
            pickPinsItem.Click += (sender, args) =>
            {
                Document doc = GetActiveDocumentForModel(true);
                if (doc == null)
                {
                    return;
                }

                bool nextActive = !IssuePinOverlayStore.IsPinToolActive(doc);
                if (nextActive && !IssuePinOverlayStore.IsEnabled)
                {
                    IssuePinOverlayStore.IsEnabled = true;
                    SyncPushpinOverlayStore(_bindingSource.DataSource as IEnumerable<Issue> ?? _allIssues);
                }

                if (IssuePinOverlayStore.SetPinToolActive(doc, nextActive))
                {
                    if (_statusInfoLabel != null)
                    {
                        _statusInfoLabel.Text = nextActive
                            ? "3D Pin Picker active — hover or click any pushpin badge in the 3D scene (press Esc to exit)."
                            : "Returned to Navisworks Select tool.";
                    }
                }
            };

            var distanceOptions = new (string Label, double? DistanceMeters)[]
            {
                ("Distance: All (no limit)", null),
                ("Distance: 15 m", 15.0),
                ("Distance: 30 m", 30.0),
                ("Distance: 50 m", 50.0),
                ("Distance: 100 m", 100.0)
            };

            var distanceMenuItems = new List<(ToolStripMenuItem Item, double? DistanceMeters)>();
            foreach (var option in distanceOptions)
            {
                double? distanceValue = option.DistanceMeters;
                var item = new ToolStripMenuItem(option.Label);
                item.Click += (sender, args) =>
                {
                    IssuePinOverlayStore.MaxDistanceMeters = distanceValue;
                    IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));
                };
                distanceMenuItems.Add((item, distanceValue));
            }

            pushpinsMenu.DropDownOpening += (sender, args) =>
            {
                showPinsItem.Checked = IssuePinOverlayStore.IsEnabled;
                pickPinsItem.Checked = IssuePinOverlayStore.IsPinToolActive(GetActiveDocumentForModel(false));

                double? activeDistance = IssuePinOverlayStore.MaxDistanceMeters;
                foreach (var entry in distanceMenuItems)
                {
                    entry.Item.Checked = (!activeDistance.HasValue && !entry.DistanceMeters.HasValue) ||
                                         (activeDistance.HasValue &&
                                          entry.DistanceMeters.HasValue &&
                                          Math.Abs(activeDistance.Value - entry.DistanceMeters.Value) < 1e-6);
                }
            };

            pushpinsMenu.DropDownItems.Add(showPinsItem);
            pushpinsMenu.DropDownItems.Add(pickPinsItem);
            pushpinsMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (var entry in distanceMenuItems)
            {
                pushpinsMenu.DropDownItems.Add(entry.Item);
            }

            return pushpinsMenu;
        }

        private void ConfigureIsolateMenu()
        {
            _isolateMenu = new ContextMenuStrip
            {
                ShowImageMargin = false
            };

            var hideOthersItem = new ToolStripMenuItem("Hide other elements");
            hideOthersItem.Click += (sender, args) => ToggleIsolateMode(ClashIsolateMode.HideOthers);

            var dimOthersItem = new ToolStripMenuItem("Dim other elements (85% transparent)");
            dimOthersItem.Click += (sender, args) => ToggleIsolateMode(ClashIsolateMode.DimOthers);

            var highlightToggleItem = new ToolStripMenuItem("Include clash highlight (Red / Green)");
            highlightToggleItem.Click += HighlightClashButton_Click;

            var clearItem = new ToolStripMenuItem("Reset model appearance");
            clearItem.Click += (sender, args) =>
            {
                _clashHighlightService.Clear(GetActiveDocumentForModel(false));
                UpdateClashOverrideButtons(_bindingSource.Current as Issue);
            };

            _isolateMenu.Opening += (sender, args) =>
            {
                bool active = _clashHighlightService.IsIsolated &&
                              _clashHighlightService.ActiveIssueId == (_bindingSource.Current as Issue)?.Id;
                hideOthersItem.Checked = active && _clashHighlightService.IsolateMode == ClashIsolateMode.HideOthers;
                dimOthersItem.Checked = active && _clashHighlightService.IsolateMode == ClashIsolateMode.DimOthers;
                highlightToggleItem.Checked = _clashHighlightService.IsHighlighted &&
                                              _clashHighlightService.ActiveIssueId == (_bindingSource.Current as Issue)?.Id;
                clearItem.Enabled = _clashHighlightService.HasActiveOverride;
            };

            _isolateMenu.Items.Add(hideOthersItem);
            _isolateMenu.Items.Add(dimOthersItem);
            _isolateMenu.Items.Add(new ToolStripSeparator());
            _isolateMenu.Items.Add(highlightToggleItem);
            _isolateMenu.Items.Add(clearItem);

            if (_isolateClashButton != null)
            {
                _isolateClashButton.ContextMenuStrip = _isolateMenu;
            }
        }

        private void DisposeIsolateMenu()
        {
            if (_isolateMenu != null)
            {
                _isolateMenu.Dispose();
                _isolateMenu = null;
            }
        }

        private void DisposeViewMenu()
        {
            if (_viewMenu != null)
            {
                _viewMenu.Dispose();
                _viewMenu = null;
            }
        }

        private void ViewMenuButton_Click(object sender, EventArgs e)
        {
            if (_viewMenu == null || _viewMenu.IsDisposed)
            {
                return;
            }

            try
            {
                if (_viewMenu.Visible)
                {
                    _viewMenu.Close();
                    return;
                }

                _viewMenu.Show(_viewMenuButton, new Point(0, _viewMenuButton.Height));
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "Could not open View menu: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private async void BackupButton_Click(object sender, EventArgs e)
        {
            try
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
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "An unexpected error occurred during backup: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void ToolsButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            if (_toolsMenu == null || _toolsMenu.IsDisposed)
            {
                return;
            }

            try
            {
                if (_toolsMenu.Visible)
                {
                    _toolsMenu.Close();
                    return;
                }

                _toolsMenu.Show(_toolsButton, new Point(0, _toolsButton.Height));
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "Could not open Tools menu: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void TrySyncIssueToClashDetective(Issue issue)
        {
            if (issue == null || issue.SourceType != IssueSourceType.Clash)
            {
                return;
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || document.IsClear)
            {
                return;
            }

            string error;
            ClashIntegrationService.TryPushIssueToClash(document, issue, out error);
        }

        private void SyncClashButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        "Please open a Navisworks model before synchronizing clashes.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    "Please open a Navisworks model before synchronizing clashes.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new ClashSyncForm(document, _database))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SyncedCount > 0)
                {
                    ReloadIssues();
                }
            }
        }

        private void RenumberButton_Click(object sender, EventArgs e)
        {
            try
            {
                var confirmation = MessageBox.Show(
                    this,
                    "Renumber every issue as ISSUE-001, ISSUE-002, ... in creation order?"
                        + Environment.NewLine
                        + Environment.NewLine
                        + "Issue numbers will change, so references in e-mails, Excel files or BCF topics may point to a different number. "
                        + "Attached images and history are kept, but saved viewpoints keep their current names.",
                    "Renumber issues",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirmation != DialogResult.Yes)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    var changed = _database.RenumberIssues();
                    ReloadIssues();
                    MessageBox.Show(
                        this,
                        changed == 0
                            ? "The issue numbers are already ISSUE-001 and up, in order."
                            : "Renumbered " + changed + " issue(s). The list now starts at ISSUE-001.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                });
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "An error occurred while renumbering issues: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async void RestoreButton_Click(object sender, EventArgs e)
        {
            try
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
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    "An unexpected error occurred during restore: " + exception.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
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
            ApplyFilters(null);
        }

        private void ApplyFilters(Guid? preferredIssueId)
        {
            var searchText = _searchTextBox.Text.Trim();
            IEnumerable<Issue> filteredIssues = _allIssues;

            if (searchText.Length > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    MatchesSearch(issue, searchText));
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

            if (_selectedDueFilters.Count > 0)
            {
                var today = DateTime.Today;
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedDueFilters.Any(option =>
                        MatchesDueDateFilter(issue, option, today)));
            }

            if (_selectedSources.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedSources.Contains(issue.SourceType));
            }

            var results = SortIssues(filteredIssues).ToList();
            _bindingSource.DataSource = results;
            _issuesGrid.DataSource = _bindingSource;
            _issueCardList.DataSource = _bindingSource;
            if (preferredIssueId.HasValue)
            {
                var targetIndex = results.FindIndex(item => item.Id == preferredIssueId.Value);
                if (targetIndex >= 0 && _bindingSource.Position != targetIndex)
                {
                    _bindingSource.Position = targetIndex;
                }
            }

            SyncCardListSelection();
            _issueCardList.Invalidate();
            _countLabel.Text = results.Count == _allIssues.Count
                ? string.Format(CultureInfo.CurrentCulture, "{0} issues", results.Count)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} of {1} issues",
                    results.Count,
                    _allIssues.Count);
            SyncPushpinOverlayStore(results);
            ShowSelectedIssue();
        }

        private static bool MatchesSearch(Issue issue, string searchText)
        {
            return ContainsText(issue.Title, searchText)
                || ContainsText(issue.Description, searchText)
                || ContainsText(issue.Assignee, searchText)
                || ContainsText(issue.DisplayId, searchText)
                || (issue.IssueNumber > 0
                    && ContainsText(
                        issue.IssueNumber.ToString(CultureInfo.InvariantCulture),
                        searchText))
                || ContainsText(issue.Level, searchText)
                || ContainsText(issue.Location, searchText)
                || ContainsText(issue.RootCause, searchText);
        }

        private static bool MatchesDueDateFilter(
            Issue issue,
            DueDateFilterOption option,
            DateTime today)
        {
            switch (option)
            {
                case DueDateFilterOption.Overdue:
                    return IsOverdue(issue);
                case DueDateFilterOption.DueToday:
                    return issue.DueDate.HasValue
                        && issue.DueDate.Value.Date == today;
                case DueDateFilterOption.DueThisWeek:
                    return issue.DueDate.HasValue
                        && issue.DueDate.Value.Date >= today
                        && issue.DueDate.Value.Date <= today.AddDays(7);
                case DueDateFilterOption.Upcoming:
                    return issue.DueDate.HasValue
                        && issue.DueDate.Value.Date > today.AddDays(7);
                case DueDateFilterOption.NoDueDate:
                    return !issue.DueDate.HasValue;
                default:
                    return true;
            }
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
            _selectedDueFilters.Clear();
            _selectedSources.Clear();
            UpdateFilterButtonText(_statusFilter, "Status", 0, 0);
            UpdateFilterButtonText(_priorityFilter, "Priority", 0, 0);
            UpdateFilterButtonText(
                _assigneeFilter,
                "Assignee",
                0,
                GetAssigneeFilterOptions().Count);
            UpdateFilterButtonText(_dueFilter, "Due", 0, 0);
            UpdateFilterButtonText(_sourceFilter, "Source", 0, 0);
            ApplyFilters();
        }

        private void ShowSelectedIssue()
        {
            var issue = _bindingSource.Current as Issue;
            if (_clashHighlightService.HasActiveOverride &&
                _clashHighlightService.ActiveIssueId != issue?.Id)
            {
                _clashHighlightService.Clear(GetActiveDocumentForModel(false));
            }

            IssuePinOverlayStore.SelectedIssueId = issue?.Id;
            IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));

            _editButton.Enabled = issue != null;
            _deleteButton.Enabled = issue != null;
            _historyButton.Enabled = issue != null;
            _saveViewpointButton.Enabled = issue != null;
            _issueImagesButton.Enabled = issue != null;
            _goToViewpointButton.Enabled = issue != null
                && !string.IsNullOrWhiteSpace(issue.ViewpointReference);
            if (_setPinButton != null)
            {
                _setPinButton.Enabled = issue != null;
                _setPinButton.Text = issue != null && issue.HasPinPosition
                    ? "📍 Update pin"
                    : "📍 Set pin";
            }

            UpdateClashOverrideButtons(issue);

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
                _levelValue.Text = string.Empty;
                _locationValue.Text = string.Empty;
                _descriptionValue.Text = string.Empty;
                _statusPill.SetPill(string.Empty, UiTheme.Ink2, UiTheme.NeutralSoft);
                _priorityPill.SetPill(string.Empty, UiTheme.Ink2, UiTheme.NeutralSoft);

                _suppressRootCauseCommit = true;
                try
                {
                    _rootCauseComboBox.Tag = null;
                    _rootCauseComboBox.Text = string.Empty;
                    _rootCauseComboBox.Enabled = false;
                }
                finally
                {
                    _suppressRootCauseCommit = false;
                }

                _commentsHistoryBox.Text = string.Empty;
                _commentInputTextBox.Text = string.Empty;
                _commentInputTextBox.Enabled = false;
                _postCommentButton.Enabled = false;
                if (_commentsCaptionLabel != null)
                {
                    _commentsCaptionLabel.Text = "Comments";
                }

                return;
            }

            _titleValue.Text = issue.Title;
            _statusValue.Text = IssueStatusDisplay.GetDisplayName(issue.Status);
            _priorityValue.Text = issue.Priority.ToString();
            _statusPill.SetPill(
                _statusValue.Text + " ▾",
                UiTheme.GetStatusForeColor(issue.Status),
                UiTheme.GetStatusBackColor(issue.Status));
            _priorityPill.SetPill(
                _priorityValue.Text + " ▾",
                UiTheme.GetPriorityForeColor(issue.Priority),
                UiTheme.GetPriorityBackColor(issue.Priority));
            _assigneeValue.Text = string.IsNullOrWhiteSpace(issue.Assignee)
                ? "Unassigned"
                : issue.Assignee;
            _levelValue.Text = string.IsNullOrWhiteSpace(issue.Level)
                ? "Not set"
                : issue.Level;
            _locationValue.Text = string.IsNullOrWhiteSpace(issue.Location)
                ? "Not set"
                : issue.Location;
            _createdValue.Text = issue.CreatedAtUtc.ToLocalTime().ToString(
                "g",
                CultureInfo.CurrentCulture);
            _updatedValue.Text = issue.UpdatedAtUtc.ToLocalTime().ToString(
                "g",
                CultureInfo.CurrentCulture);
            _dueDateValue.Text = issue.DueDate.HasValue
                ? issue.DueDate.Value.ToString("d", CultureInfo.CurrentCulture)
                : "Not set";
            _dueDateValue.ForeColor = IsOverdue(issue)
                ? UiTheme.Danger
                : UiTheme.Ink;
            _dueDateValue.Font = IsOverdue(issue)
                ? UiTheme.EmphasizedFont
                : UiTheme.BodyFont;
            _sourceValue.Text = issue.SourceType == IssueSourceType.Manual
                ? "Manual"
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} - {1}",
                    issue.SourceType,
                    issue.SourceReference);
            _descriptionValue.Text = issue.Description;

            var previousIssueId = _rootCauseComboBox.Tag as Guid?;
            if (previousIssueId.HasValue && previousIssueId.Value != issue.Id)
            {
                _commentInputTextBox.Clear();
            }

            _suppressRootCauseCommit = true;
            try
            {
                _rootCauseComboBox.Tag = issue.Id;
                _rootCauseComboBox.Text = issue.RootCause ?? string.Empty;
                _rootCauseComboBox.Enabled = _database != null;
            }
            finally
            {
                _suppressRootCauseCommit = false;
            }

            _commentInputTextBox.Enabled = _database != null;
            _postCommentButton.Enabled = _database != null;

            IList<IssueComment> comments = new List<IssueComment>();
            if (_database != null)
            {
                RunStorageAction(() => comments = _database.GetComments(issue.Id));
            }

            if (_commentsCaptionLabel != null)
            {
                _commentsCaptionLabel.Text = comments.Count > 0
                    ? string.Format(CultureInfo.CurrentCulture, "Comments ({0})", comments.Count)
                    : "Comments";
            }

            _commentsHistoryBox.Text = FormatCommentsThread(comments);
        }

        private static string FormatCommentsThread(IList<IssueComment> comments)
        {
            if (comments == null || comments.Count == 0)
            {
                return "No comments yet.";
            }

            var entries = new List<string>(comments.Count);
            foreach (var comment in comments)
            {
                if (comment == null)
                {
                    continue;
                }

                var author = string.IsNullOrWhiteSpace(comment.Author)
                    ? "Unknown"
                    : comment.Author;
                var timestamp = comment.CreatedAtUtc.ToLocalTime().ToString(
                    "g",
                    CultureInfo.CurrentCulture);
                entries.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "[{0}] {1}:{2}{3}",
                    timestamp,
                    author,
                    Environment.NewLine,
                    comment.Body));
            }

            return entries.Count == 0
                ? "No comments yet."
                : string.Join(Environment.NewLine + Environment.NewLine, entries);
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

            Guid previousViewpointId;
            var hasPreviousViewpointId = Guid.TryParse(
                issue.ViewpointReference,
                out previousViewpointId);
            var name = ViewpointLibrary.CreateIssueName(issue);
            SavedViewpoint savedViewpoint = null;
            var created = false;

            try
            {
                if (hasPreviousViewpointId)
                {
                    // Updating in place keeps the name and folder position of the
                    // viewpoint that was created with the issue.
                    savedViewpoint = ViewpointLibrary.ReplaceFromCurrentView(
                        document,
                        previousViewpointId,
                        name);
                }

                if (savedViewpoint == null)
                {
                    savedViewpoint = ViewpointLibrary.SaveFromCurrentView(document, name);
                    created = true;
                }

                if (savedViewpoint.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign an identifier to the saved viewpoint.");
                }

                TryAutoSetIssuePinFromViewpoint(document, issue, savedViewpoint.Viewpoint);
                _database.UpdateViewpointReference(
                    issue.Id,
                    savedViewpoint.Guid.ToString("D"));
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                if (created && savedViewpoint != null)
                {
                    ViewpointLibrary.TryRemove(document, savedViewpoint.Guid);
                }

                ShowViewpointError(exception);
                return;
            }

            ReloadIssues();
            MessageBox.Show(
                this,
                "The viewpoint is linked to this issue. Save the Navisworks document to keep it available after closing the model.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        /// <summary>
        /// Gives a new issue its own viewpoint in the "BIM Issue Manager" folder.
        /// The issue is already stored, so a failure here only warns the user.
        /// </summary>
        private void SaveCreatedIssueViewpoint(Issue issue, Viewpoint viewpoint)
        {
            var document = GetActiveDocumentForModel(false);
            if (document == null)
            {
                ShowViewpointNotSavedWarning(
                    "The active Navisworks document is not available for this model.");
                return;
            }

            SavedViewpoint savedViewpoint = null;
            try
            {
                var name = ViewpointLibrary.CreateIssueName(issue);
                savedViewpoint = viewpoint == null
                    ? ViewpointLibrary.SaveFromCurrentView(document, name)
                    : ViewpointLibrary.SaveFromViewpoint(document, viewpoint, name);

                if (savedViewpoint.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign an identifier to the saved viewpoint.");
                }

                TryAutoSetIssuePinFromViewpoint(document, issue, savedViewpoint.Viewpoint ?? viewpoint);
                _database.UpdateViewpointReference(
                    issue.Id,
                    savedViewpoint.Guid.ToString("D"));
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                if (savedViewpoint != null)
                {
                    ViewpointLibrary.TryRemove(document, savedViewpoint.Guid);
                }

                ShowViewpointNotSavedWarning(exception.Message);
            }
        }

        private void HighlightClashButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (!ClashHighlightService.CanHighlightIssue(issue))
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            bool nextHighlight = !(_clashHighlightService.IsHighlighted &&
                                   _clashHighlightService.ActiveIssueId == issue.Id);
            bool keepIsolate = _clashHighlightService.IsIsolated &&
                               _clashHighlightService.ActiveIssueId == issue.Id;

            if (!_clashHighlightService.ApplyState(
                document,
                issue,
                nextHighlight,
                keepIsolate,
                _clashHighlightService.IsolateMode,
                out string failureReason))
            {
                MessageBox.Show(
                    this,
                    failureReason ?? "Unable to highlight clash items.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            UpdateClashOverrideButtons(issue);
            if (_statusInfoLabel != null && string.IsNullOrEmpty(failureReason))
            {
                _statusInfoLabel.Text = _clashHighlightService.HasActiveOverride
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        "Clash {0}: Highlight={1}, Isolate={2}.",
                        issue.DisplayId,
                        _clashHighlightService.IsHighlighted ? "On" : "Off",
                        _clashHighlightService.IsIsolated ? _clashHighlightService.IsolateMode.ToString() : "Off")
                    : "Cleared clash highlight & isolate.";
            }
        }

        private void IsolateClashButton_Click(object sender, EventArgs e)
        {
            if (_isolateMenu == null || _isolateClashButton == null)
            {
                return;
            }

            _isolateMenu.Show(_isolateClashButton, new Point(0, _isolateClashButton.Height));
        }

        private void ToggleIsolateMode(ClashIsolateMode mode)
        {
            var issue = _bindingSource.Current as Issue;
            if (!ClashHighlightService.CanHighlightIssue(issue))
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            bool alreadySameMode = _clashHighlightService.IsIsolated &&
                                 _clashHighlightService.ActiveIssueId == issue.Id &&
                                 _clashHighlightService.IsolateMode == mode;
            bool nextIsolate = !alreadySameMode;
            bool keepHighlight = _clashHighlightService.IsHighlighted &&
                                 _clashHighlightService.ActiveIssueId == issue.Id;

            if (!_clashHighlightService.ApplyState(
                document,
                issue,
                keepHighlight,
                nextIsolate,
                mode,
                out string failureReason))
            {
                MessageBox.Show(
                    this,
                    failureReason ?? "Unable to isolate clash items.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            UpdateClashOverrideButtons(issue);
            if (_statusInfoLabel != null && string.IsNullOrEmpty(failureReason))
            {
                _statusInfoLabel.Text = _clashHighlightService.HasActiveOverride
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        "Clash {0}: {1}.",
                        issue.DisplayId,
                        nextIsolate
                            ? (mode == ClashIsolateMode.HideOthers ? "Hid other elements" : "Dimmed other elements (85%)")
                            : "Isolate cleared")
                    : "Cleared clash highlight & isolate.";
            }
        }

        private void UpdateClashOverrideButtons(Issue issue = null)
        {
            if (_highlightClashButton == null || _isolateClashButton == null)
            {
                return;
            }

            bool canHighlight = ClashHighlightService.CanHighlightIssue(issue);
            bool activeOnIssue = canHighlight &&
                                 _clashHighlightService.ActiveIssueId == issue.Id;
            bool isHighlighted = activeOnIssue && _clashHighlightService.IsHighlighted;
            bool isIsolated = activeOnIssue && _clashHighlightService.IsIsolated;

            _highlightClashButton.Enabled = canHighlight;
            _highlightClashButton.Text = isHighlighted ? "Highlight clash ✓" : "Highlight clash";
            StyleToggleActionButton(_highlightClashButton, isHighlighted);

            _isolateClashButton.Enabled = canHighlight;
            if (isIsolated)
            {
                _isolateClashButton.Text = _clashHighlightService.IsolateMode == ClashIsolateMode.HideOthers
                    ? "Isolating: Hide ▾"
                    : "Isolating: Dim ▾";
            }
            else
            {
                _isolateClashButton.Text = "Isolate ▾";
            }

            StyleToggleActionButton(_isolateClashButton, isIsolated);
        }

        private static void StyleToggleActionButton(Button button, bool active)
        {
            if (button == null)
            {
                return;
            }

            UiTheme.StyleActionButton(button);
            button.Margin = new Padding(0, 2, 6, 2);
            if (active)
            {
                button.BackColor = UiTheme.BrandSoft;
                button.ForeColor = UiTheme.BrandDark;
                button.FlatAppearance.BorderColor = UiTheme.Brand;
                button.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            }
        }

        private void SetPinButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null || _database == null)
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (!IssuePinOverlayStore.TryCaptureManualPinPoint(
                document,
                out double x,
                out double y,
                out double z,
                out string sourceLabel))
            {
                MessageBox.Show(
                    this,
                    "Unable to determine a 3D pin coordinate from the current selection or active view.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                issue.SetPinPosition(x, y, z);
                _database.Update(issue);
                IssuePinOverlayStore.IsEnabled = true;
                ReloadIssues();
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = string.Format(
                        CultureInfo.CurrentCulture,
                        "Pinned {0} from {1} ({2:F2}, {3:F2}, {4:F2}).",
                        issue.DisplayId,
                        sourceLabel ?? "view",
                        x,
                        y,
                        z);
                }
            }
            catch (Exception ex) when (IsViewpointOperationError(ex))
            {
                MessageBox.Show(
                    this,
                    "Failed to save pin coordinates: " + ex.Message,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void TryAutoSetIssuePinFromViewpoint(
            Document document,
            Issue issue,
            Viewpoint viewpoint)
        {
            if (_database == null || document == null || issue == null || issue.HasPinPosition)
            {
                return;
            }

            if (viewpoint == null && document.ActiveView != null && !document.ActiveView.IsDisposed)
            {
                try
                {
                    viewpoint = document.ActiveView.CreateViewpointCopy();
                }
                catch
                {
                    return;
                }
            }

            Units units = !document.IsClear ? document.Units : Units.Meters;
            if (!IssuePinOverlayStore.TryComputeViewpointFocusPoint(
                viewpoint,
                units,
                out double px,
                out double py,
                out double pz))
            {
                return;
            }

            try
            {
                issue.SetPinPosition(px, py, pz);
                _database.Update(issue);
                SyncPushpinOverlayStore(_bindingSource.DataSource as IEnumerable<Issue> ?? _allIssues);
            }
            catch
            {
                // Auto-pin capture must not block saving the viewpoint.
            }
        }

        private void SyncPushpinOverlayStore(IEnumerable<Issue> visibleIssues)
        {
            IssuePinOverlayStore.SetPins(visibleIssues);
            IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));
        }

        public void SelectIssueFromPin(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SelectIssueFromPin(issueId)));
                return;
            }

            int index = FindIssueIndexInBindingSource(issueId);
            if (index < 0 && _allIssues.Any(item => item.Id == issueId))
            {
                ClearFiltersButton_Click(this, EventArgs.Empty);
                index = FindIssueIndexInBindingSource(issueId);
            }

            if (index < 0)
            {
                return;
            }

            _bindingSource.Position = index;
            SyncCardListSelection();

            try
            {
                if (_issuesGrid != null &&
                    _issuesGrid.Visible &&
                    index < _issuesGrid.Rows.Count)
                {
                    _issuesGrid.ClearSelection();
                    _issuesGrid.Rows[index].Selected = true;
                    DataGridViewCell firstVisibleCell = _issuesGrid.Rows[index].Cells
                        .Cast<DataGridViewCell>()
                        .FirstOrDefault(cell => cell.Visible);
                    if (firstVisibleCell != null)
                    {
                        _issuesGrid.CurrentCell = firstVisibleCell;
                    }

                    if (_issuesGrid.IsHandleCreated && !_issuesGrid.Rows[index].Displayed)
                    {
                        _issuesGrid.FirstDisplayedScrollingRowIndex = index;
                    }
                }
            }
            catch
            {
                // Ignore grid scroll/cell focus errors in headless or hidden states.
            }

            ShowSelectedIssue();
        }

        private int FindIssueIndexInBindingSource(Guid issueId)
        {
            if (_bindingSource.DataSource is IList<Issue> currentList)
            {
                for (int i = 0; i < currentList.Count; i++)
                {
                    if (currentList[i].Id == issueId)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static bool IsViewpointOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is BadImageFormatException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is NotSupportedException
                || exception is ExternalException;
        }

        private void ShowViewpointNotSavedWarning(string detail)
        {
            MessageBox.Show(
                this,
                "The issue was saved, but its Navisworks viewpoint could not be created."
                    + Environment.NewLine
                    + detail
                    + Environment.NewLine
                    + "You can link a viewpoint later with Save viewpoint.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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
            return GetActiveDocumentForModel(true);
        }

        private Document GetActiveDocumentForModel(bool showMessages)
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null
                || document.IsClear
                || string.IsNullOrWhiteSpace(document.FileName))
            {
                if (showMessages)
                {
                    MessageBox.Show(
                        this,
                        "Please open and save a Navisworks document before using viewpoints.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                return null;
            }

            if (!string.Equals(
                document.FileName,
                _modelKey,
                StringComparison.OrdinalIgnoreCase))
            {
                if (showMessages)
                {
                    MessageBox.Show(
                        this,
                        "The active Navisworks document does not match the model linked to this issue list.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                return null;
            }

            return document;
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
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        "Please open a Navisworks model before creating an issue.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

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
                    SaveCreatedIssueViewpoint(issue, null);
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
                    TrySyncIssueToClashDetective(dialog.ResultIssue);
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
                "Delete issue \"" + issue.Title + "\"? Its history, attached images "
                    + "and linked saved viewpoint will also be deleted.",
                "Delete issue",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            RunStorageAction(() =>
            {
                var issueRemoved = false;
                try
                {
                    _imageService.DeleteIssue(issue.Id);
                    issueRemoved = true;
                }
                catch (IOException)
                {
                    // The issue row is already gone; only some image files were left behind.
                    issueRemoved = true;
                    throw;
                }
                finally
                {
                    if (issueRemoved)
                    {
                        RemoveIssueViewpoint(issue);
                    }

                    ReloadIssues();
                }
            });
        }

        /// <summary>
        /// Drop the saved viewpoint that belonged to a deleted issue so the model
        /// does not keep orphaned entries in the "BIM Issue Manager" folder.
        /// </summary>
        private void RemoveIssueViewpoint(Issue issue)
        {
            Guid viewpointId;
            if (!Guid.TryParse(issue.ViewpointReference, out viewpointId))
            {
                return;
            }

            var document = GetActiveDocumentForModel(false);
            if (document == null)
            {
                ShowViewpointDeleteWarning(
                    "The model is not the active Navisworks document, so its saved viewpoint was not deleted.");
                return;
            }

            try
            {
                if (!ViewpointLibrary.RemoveIfPresent(document, viewpointId))
                {
                    ShowViewpointDeleteWarning(
                        "Navisworks did not remove the saved viewpoint from the model.");
                }
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                ShowViewpointDeleteWarning(exception.Message);
            }
        }

        private void ShowViewpointDeleteWarning(string detail)
        {
            MessageBox.Show(
                this,
                "The issue was deleted, but its saved viewpoint could not be removed from the model."
                    + Environment.NewLine
                    + detail
                    + Environment.NewLine
                    + "You can delete the viewpoint from the Saved Viewpoints panel in Navisworks.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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
                        using (var options = new ExcelImageExportOptionsForm(
                            imagesByIssueId.Count))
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
                        out skippedCount,
                        issueId => _database != null ? _database.GetComments(issueId) : null);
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

        private void ImportFromViewpointsButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (_database == null || document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    "Please open a Navisworks model before importing saved viewpoints.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (document.SavedViewpoints.RootItem == null
                || document.SavedViewpoints.RootItem.Children.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "No Saved Viewpoints were found in the active Navisworks model.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new BatchViewpointImportForm(document, _database))
            {
                dialog.ShowDialog(this);
                if (dialog.ImportedCount > 0)
                {
                    ReloadIssues();
                }
            }
        }

        private void ImportFromClashButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        "Please open a Navisworks model before importing clashes.",
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    "Please open a Navisworks model before importing clashes.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var tests = ClashIntegrationService.GetClashTests(document);
            if (tests.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "No Clash Detective tests were found in the active Navisworks model.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new BatchClashImportForm(document, _database))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK && dialog.ImportedCount > 0)
                {
                    ReloadIssues();
                    MessageBox.Show(
                        this,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Successfully imported {0} clash issue(s).",
                            dialog.ImportedCount),
                        "BIM Issue Manager",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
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
                            if (row.Comments != null)
                            {
                                foreach (var comment in row.Comments)
                                {
                                    if (comment == null
                                        || string.IsNullOrWhiteSpace(comment.Body))
                                    {
                                        continue;
                                    }

                                    try
                                    {
                                        _database.AddComment(
                                            row.Issue.Id,
                                            comment.Body,
                                            comment.Author,
                                            comment.CreatedAtUtc == default(DateTime)
                                                ? (DateTime?)null
                                                : comment.CreatedAtUtc);
                                    }
                                    catch (Exception exception) when (IsBcfStorageError(exception))
                                    {
                                        AddBcfWarning(
                                            warnings,
                                            row.Title
                                                + ": a comment was skipped. "
                                                + exception.Message);
                                    }
                                }
                            }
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
            if (_database == null)
            {
                return;
            }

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
            catch (Exception exception)
            {
                ShowStorageError(exception);
            }
        }

        private enum DueDateFilterOption
        {
            Overdue,
            DueToday,
            DueThisWeek,
            Upcoming,
            NoDueDate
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
