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
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Templates;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation.Localization;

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
        private Document _recoveryDocument;
        private Document _watchedActiveDocument;
        private bool _isDocumentSaving;
        private bool _isGuiDestroying;
        private bool _attachQueued;
        private bool _hasExplicitDocumentBinding;
        private string _modelKey;
        private string _modelDisplayName;
        private readonly BindingSource _bindingSource;
        private readonly DataGridView _issuesGrid;
        private readonly IssueCardListBox _issueCardList;
        private ContextMenuStrip _issueContextMenu;
        private ContextMenuStrip _viewpointBadgeContextMenu;
        private Issue _badgeTargetIssue;
        private Issue _pressedViewpointIssue;
        private IssueListLayoutMode _layoutMode = IssueListLayoutMode.Auto;
        private bool _isCompactDetailsLayout;
        private bool _detailsBodyArranged;
        private bool _isApplyingResponsiveLayout;
        private Control _headerStorageBadge;
        private ToolStripStatusLabel _statusSyncLabel;
        private ToolStripStatusLabel _statusCloudConflictLabel;
        private ToolStripStatusLabel _statusStorageLabel;
        private ToolStripStatusLabel _statusNwfLabel;
        private ToolStripStatusLabel _statusNwfPauseLabel;
        private Panel _nwfSaveBannerPanel;
        private Label _nwfBannerLabel;
        private Button _nwfBannerSaveButton;
        private Button _nwfBannerPauseButton;
        private NwfAutoSaveCoordinator _nwfAutoSaveCoordinator;
        private Panel _autoVerifyBannerPanel;
        private Label _autoVerifyBannerLabel;
        private Button _autoVerifyReviewButton;
        private Button _autoVerifyDismissButton;
        private IList<AutoVerifyClashCandidate> _autoVerifyCandidates;
        private bool _autoVerifyDismissed;
        private MeetingPresenterForm _presenterForm;
        private MentionAutocompleteHelper _commentMentionHelper;
        private int _openModalDialogCount;
        private TableLayoutPanel _toolbarBar;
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
        private Control _typeField;
        private Control _startDateField;
        private Control _watchersField;
        private Control _customFieldsField;
        private Control _revitElementsField;
        private Control _descriptionField;
        private Control _commentsField;
        private readonly Button _newButton;
        private readonly Button _newDropdownButton;
        private ContextMenuStrip _newIssueMenu;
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
        private readonly Button _presentButton;
        private readonly ActivityBellButton _activityBellButton;
        private readonly Button _toolsButton;
        private ContextMenuStrip _toolsMenu;
        private readonly Button _viewMenuButton;
        private ContextMenuStrip _viewMenu;
        private readonly Button _resetFiltersButton;
        private Label _clearSearchLabel;
        private readonly Button _issueAttachmentsButton;
        private readonly Button _highlightClashButton;
        private readonly Button _isolateClashButton;
        private readonly Button _setPinButton;
        private readonly Button _setPinDropdownButton;
        private ContextMenuStrip _setPinMenu;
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
        private readonly Button _typeFilter;
        private readonly Button _rootCauseFilter;
        private readonly Button _visibilityFilter;
        private readonly Button _watchersFilter;
        private readonly Button _moreFiltersButton;
        private ContextMenuStrip _moreFiltersMenu;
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
        private readonly Label _typeValue;
        private readonly Label _startDateValue;
        private readonly Label _watchersValue;
        private readonly Label _customFieldsValue;
        private readonly Label _revitElementsValue;
        private readonly PillLabel _draftPill;
        private readonly PillLabel _statusPill;
        private readonly PillLabel _priorityPill;
        private readonly TextBox _descriptionValue;
        private readonly Label _rootCauseValue;
        private Label _commentsCaptionLabel;
        private readonly TextBox _commentsHistoryBox;
        private readonly TextBox _commentInputTextBox;
        private readonly Button _postCommentButton;
        private ContextMenuStrip _quickFieldMenu;
        private Guid? _displayedIssueId;
        private readonly IssueExcelService _excelService;
        private IssueBackupService _backupService;
        private readonly BcfService _bcfService;
        private IssueImageService _imageService;
        private IssueAttachmentService _attachmentService;
        private IssueSyncService _syncService;
        private IList<CustomFieldDefinition> _customFieldDefinitions = new List<CustomFieldDefinition>();
        private IDictionary<Guid, int> _attachmentCounts = new Dictionary<Guid, int>();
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
        private readonly HashSet<string> _selectedTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _selectedRootCauses =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<bool> _selectedVisibility =
            new HashSet<bool>();
        private readonly HashSet<string> _selectedWatchers =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<Guid> _checkedIssueIds =
            new HashSet<Guid>();
        private IList<SavedFilterView> _savedFilterViews = new List<SavedFilterView>();
        private string _activeBuiltInViewKey = "all";
        private Guid? _activeSavedViewId;
        private bool _filterOverdueOnly;
        private bool _suppressSavedViewReset;
        private bool _suppressSelectionUpdates;
        private bool _suppressFilterRefresh;
        private string _lastSavedViewsSignature;
        private TableLayoutPanel _savedViewsBar;
        private Panel _batchActionBar;
        private Label _batchCountBadge;
        private Button _batchEditButton;
        private Button _batchPublishButton;
        private Button _batchReportButton;
        private Button _batchDeleteButton;
        private Button _batchClearButton;
        private bool _hideDraftPushpins;
        private IssueTemplate _pendingNewIssueTemplate;
        private IDictionary<Guid, int> _commentCounts =
            new Dictionary<Guid, int>();
        private IList<string> _availableAssignees = new List<string>();
        private readonly Dictionary<Guid, Image> _issueThumbnails =
            new Dictionary<Guid, Image>();
        private int _hoveredGridViewpointRow = -1;
        private Font _gridViewFont;
        private Font _gridHeaderFont;
        private readonly ToolTip _toolTip = new ToolTip();
        private bool _isDisposing;
        private bool _toolTipDisposed;
        private string _lastToolsButtonTooltip;
        private OneDriveAutoSyncCoordinator _oneDriveSyncCoordinator;
        private string TeamDirectoryScope => TeamDirectoryService.GetDirectoryScope(
            _database == null ? null : Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash),
            _oneDriveSyncCoordinator?.Binding?.FolderPath);

        private CloudSyncCoordinator _cloudSyncCoordinator;
        private readonly HashSet<Guid> _attemptedElementIdBackfillIds = new HashSet<Guid>();
        private readonly object _oneDriveBindingSaveGate = new object();
        private readonly object _cloudBindingSaveGate = new object();
        private string _sortColumnName = "Issue ID";
        private bool _sortDescending = true;
        private bool _isReloadingIssues;
        private IList<TeamActivityItem> _recentActivities = new List<TeamActivityItem>();
        private IDictionary<Guid, IssueLatestActivitySummary> _latestActivityByIssue = new Dictionary<Guid, IssueLatestActivitySummary>();
        private ActivityReadStateStore _activityReadStore;
        private ActivityNotificationPopoverHost _activityPopoverHost;

        public IssueManagerControl()
        {
            Loc.EnsureInitialized();
            ApplyStartupDisplaySettings();
            _excelService = new IssueExcelService();
            _bcfService = new BcfService();
            _bindingSource = new BindingSource();
            _issuesGrid = CreateIssuesGrid();
            _issueCardList = new IssueCardListBox(GetIssueThumbnail, GetIssueCommentCount, IsIssueChecked)
            {
                Dock = DockStyle.Fill,
                Visible = false
            };
            _issueCardList.SetActivityProviders(GetIssueLatestActivity, GetIssueUnreadBadge);
            _nwfAutoSaveCoordinator = new NwfAutoSaveCoordinator(
                () => Loc.GetCurrentSettings(),
                () => GetSafeActiveDocument()?.FileName,
                CanAutoSaveActiveNwfNow,
                TrySaveActiveNwfDocument);
            _nwfAutoSaveCoordinator.StateChanged += OnNwfAutoSaveStateChanged;
            _issueCardList.SetPendingNwfSaveProvider(
                id => _nwfAutoSaveCoordinator != null && _nwfAutoSaveCoordinator.IsIssuePending(id));
            _issueCardList.SetViewpointAvailabilityProvider(IssueViewpointNavigation.CanNavigateToIssueViewpoint);
            _issueCardList.MouseDoubleClick += IssueCardList_DoubleClick;
            _issueCardList.MouseDown += ViewpointBadge_MouseDown;
            _issuesGrid.MouseDown += ViewpointBadge_MouseDown;
            _issueCardList.MouseUp += IssueCardList_MouseUp;
            _issuesGrid.ColumnHeaderMouseClick += IssuesGrid_ColumnHeaderMouseClick;
            _issuesGrid.CellClick += IssuesGrid_CellClick;
            _issuesGrid.MouseDoubleClick += IssuesGrid_MouseDoubleClick;
            _issuesGrid.MouseDown += IssuesGrid_MouseDown;
            _issuesGrid.MouseUp += IssuesGrid_MouseUp;
            _issuesGrid.MouseMove += IssuesGrid_MouseMove;
            _issuesGrid.MouseLeave += IssuesGrid_MouseLeave;
            UpdateSortGlyph();
            ConfigureIssueContextMenu();
            _issuesGrid.CellFormatting += FormatThumbnailCell;
            _issuesGrid.CellFormatting += (sender, args) =>
            {
                if (args.ColumnIndex >= 0 && args.RowIndex >= 0 && args.RowIndex < _issuesGrid.Rows.Count)
                {
                    var colName = _issuesGrid.Columns[args.ColumnIndex].Name;
                    if (colName == "Source" && args.Value is IssueSourceType sourceType)
                    {
                        args.Value = Loc.Source(sourceType);
                        args.FormattingApplied = true;
                    }
                    else if (colName == "Issue ID"
                        && _issuesGrid.Rows[args.RowIndex].DataBoundItem is Issue rowIssue
                        && !rowIssue.IsPublished)
                    {
                        args.Value = (rowIssue.DisplayId ?? string.Empty)
                            + " (" + Loc.Get("Card.DraftBadge") + ")";
                        args.FormattingApplied = true;
                    }
                }
            };
            _issuesGrid.CellPainting += IssuesGrid_CellPainting;
            _issuesGrid.DataBindingComplete += IssuesGrid_DataBindingComplete;
            _issuesGrid.CellBeginEdit += IssuesGrid_CellBeginEdit;
            _issuesGrid.CurrentCellDirtyStateChanged +=
                IssuesGrid_CurrentCellDirtyStateChanged;
            _issuesGrid.CellEndEdit += IssuesGrid_CellEndEdit;

            _newButton = new Button
            {
                Text = Loc.Get("Toolbar.New"),
                AutoSize = true
            };
            _newDropdownButton = new Button
            {
                Text = "▾",
                AutoSize = false,
                Width = 22
            };
            _refreshButton = new Button
            {
                Text = string.Empty,
                AutoSize = false,
                Size = new Size(28, 26),
                MinimumSize = new Size(24, 26),
                MaximumSize = new Size(32, 26)
            };
            _refreshButton.Paint += (sender, args) =>
            {
                args.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var cx = _refreshButton.Width / 2f;
                var cy = _refreshButton.Height / 2f;
                var color = _refreshButton.Enabled ? UiTheme.Ink2 : UiTheme.Ink3;
                using (var pen = new Pen(color, 1.6f))
                {
                    args.Graphics.DrawArc(pen, cx - 5.5f, cy - 5.5f, 11f, 11f, -35f, 290f);
                }
                using (var brush = new SolidBrush(color))
                {
                    args.Graphics.FillPolygon(
                        brush,
                        new[]
                        {
                            new PointF(cx + 6.5f, cy - 1.5f),
                            new PointF(cx + 2.5f, cy - 5.0f),
                            new PointF(cx + 2.5f, cy + 0.2f)
                        });
                }
            };
            _importExcelButton = new Button
            {
                Text = Loc.Get("Menu.Import.Excel"),
                AutoSize = true
            };
            _exportExcelButton = new Button
            {
                Text = Loc.Get("Menu.Export.Excel"),
                AutoSize = true
            };
            _exportExcelTemplateButton = new Button
            {
                Text = Loc.Text("Excel template", "เทมเพลต Excel"),
                AutoSize = true
            };
            _importBcfButton = new Button
            {
                Text = Loc.Get("Menu.Import.Bcf"),
                AutoSize = true
            };
            _exportBcfButton = new Button
            {
                Text = Loc.Get("Menu.Export.Bcf"),
                AutoSize = true
            };
            _importButton = new Button
            {
                Text = Loc.Get("Toolbar.Import"),
                AutoSize = true
            };
            _exportButton = new Button
            {
                Text = Loc.Get("Toolbar.Export"),
                AutoSize = true
            };
            _dashboardButton = new Button
            {
                Text = Loc.Get("Toolbar.Dashboard"),
                AutoSize = true
            };
            _presentButton = new Button
            {
                Text = Loc.Get("Presenter.Button"),
                AutoSize = true
            };
            _activityBellButton = new ActivityBellButton();
            _toolsButton = new Button
            {
                Text = string.Empty,
                AutoSize = false,
                Size = new Size(34, 28),
                MinimumSize = new Size(34, 28),
                MaximumSize = new Size(34, 28),
                AccessibleName = Loc.Get("Tip.ToolbarTools")
            };
            _toolsButton.Paint += ToolsButton_Paint;
            _issueAttachmentsButton = new Button
            {
                Text = Loc.Get("Action.ManageAttachments"),
                AutoSize = true,
                Enabled = false
            };
            _highlightClashButton = new Button
            {
                Text = Loc.Get("Action.HighlightClash"),
                AutoSize = true,
                Enabled = false
            };
            _isolateClashButton = new Button
            {
                Text = Loc.Get("Action.Isolate"),
                AutoSize = true,
                Enabled = false
            };
            _setPinButton = new Button
            {
                Text = Loc.Get("Action.SetPin"),
                AutoSize = true,
                Enabled = false
            };
            _setPinDropdownButton = new Button
            {
                Text = "▾",
                AutoSize = false,
                Width = 22,
                Enabled = false
            };
            _countLabel = new ToolStripStatusLabel(Loc.Format("Status.IssueCountMany", 0));
            _searchTextBox = new TextBox { Width = 170 };
            _gridSizeSelector = CreateViewSizeSelector();
            _rowSizeSelector = CreateViewSizeSelector();
            _statusFilter = CreateFilterButton(Loc.Get("Filter.Status"));
            _priorityFilter = CreateFilterButton(Loc.Get("Filter.Priority"));
            _assigneeFilter = CreateFilterButton(Loc.Get("Filter.Assignee"));
            _dueFilter = CreateFilterButton(Loc.Get("Filter.Due"));
            _sourceFilter = CreateFilterButton(Loc.Get("Filter.Source"));
            _typeFilter = CreateFilterButton(Loc.Get("Filter.Type"));
            _rootCauseFilter = CreateFilterButton(Loc.Get("Filter.RootCause"));
            _visibilityFilter = CreateFilterButton(Loc.Get("Filter.Visibility"));
            _watchersFilter = CreateFilterButton(Loc.Get("Filter.Watchers"));
            _moreFiltersButton = CreateFilterButton(Loc.Get("Filter.More"));
            _viewMenuButton = new Button
            {
                Text = Loc.Get("Filter.View"),
                AutoSize = true
            };
            _resetFiltersButton = new Button
            {
                Text = Loc.Get("Filter.Reset"),
                AutoSize = true
            };

            UiTheme.ConfigureRichToolTip(_toolTip);
            _toolTip.SetToolTip(_refreshButton, Loc.Get("Tip.Refresh"));
            _toolTip.SetToolTip(_resetFiltersButton, Loc.Get("Tip.ResetFilters"));
            _toolTip.SetToolTip(_viewMenuButton, Loc.Get("Tip.ViewMenu"));
            _toolTip.SetToolTip(_moreFiltersButton, Loc.Get("Tip.MoreFilters"));
            _toolTip.SetToolTip(_newButton, Loc.Get("Tip.NewIssue"));
            _toolTip.SetToolTip(_newDropdownButton, Loc.Get("Tip.NewIssue"));
            _toolTip.SetToolTip(_highlightClashButton, Loc.Get("Tip.HighlightClash"));
            _toolTip.SetToolTip(_isolateClashButton, Loc.Get("Tip.IsolateClash"));
            _toolTip.SetToolTip(_setPinButton, Loc.Get("Tip.SetPin"));
            _toolTip.SetToolTip(_setPinDropdownButton, Loc.Get("Tip.SetPin"));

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
            _typeValue = CreateValueLabel();
            _rootCauseValue = CreateValueLabel();
            _startDateValue = CreateValueLabel();
            _watchersValue = CreateValueLabel();
            _customFieldsValue = CreateValueLabel();
            _revitElementsValue = CreateValueLabel();
            _revitElementsValue.Cursor = System.Windows.Forms.Cursors.Hand;
            _revitElementsValue.Click += (sender, args) => CopySelectedIssueRevitElementIds();
            _draftPill = new PillLabel();
            _statusPill = new PillLabel();
            _priorityPill = new PillLabel();
            _toolTip.SetToolTip(_statusPill, Loc.Get("Tip.StatusPill"));
            _toolTip.SetToolTip(_priorityPill, Loc.Get("Tip.PriorityPill"));
            _statusPill.Click += (sender, args) => ShowQuickFieldMenuForPill(_statusPill, true);
            _priorityPill.Click += (sender, args) => ShowQuickFieldMenuForPill(_priorityPill, false);
            _issueAttachmentsButton.Click += IssueAttachmentsButton_Click;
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
            _commentMentionHelper = new MentionAutocompleteHelper(
                _commentInputTextBox,
                () => TeamDirectoryScope);
            _commentInputTextBox.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter && (_commentMentionHelper == null || !_commentMentionHelper.IsPopupOpen))
                {
                    args.SuppressKeyPress = true;
                    PostCommentButton_Click(sender, EventArgs.Empty);
                }
            };
            _postCommentButton = new Button
            {
                Text = Loc.Get("Detail.PostComment"),
                AutoSize = true,
                Enabled = false
            };
            _postCommentButton.Click += PostCommentButton_Click;

            MinimumSize = new System.Drawing.Size(320, 240);
            UiTheme.ApplyControl(this);
            StyleButtons();
            WireButtonEvents();
            ConfigureNewIssueMenu();
            ConfigureToolsMenu();
            ConfigureImportMenu();
            ConfigureExportMenu();
            ConfigureIsolateMenu();
            ConfigureSetPinMenu();
            ConfigureViewMenu();

            BuildLayout();
            DesktopAuthService.Initialize();
            DesktopAuthService.SessionChanged += OnDesktopAuthSessionChanged;
            Loc.LanguageChanged += OnLanguageChanged;
            ApplyLocalization();

            try
            {
                Autodesk.Navisworks.Api.Application.ActiveDocumentChanged += OnActiveDocumentChanged;
                Autodesk.Navisworks.Api.Application.MainDocumentChanged += OnActiveDocumentChanged;
                Autodesk.Navisworks.Api.Application.GuiCreated += OnGuiCreated;
                Autodesk.Navisworks.Api.Application.GuiDestroying += OnGuiDestroying;
                Autodesk.Navisworks.Api.Application.ProgressEnded += OnApplicationProgressEnded;
            }
            catch { }

            HandleCreated += (s, e) =>
            {
                EnsureActiveDocumentSubscriptions();
                if (_database == null && !_hasExplicitDocumentBinding)
                {
                    QueueAttachOrSyncActiveDocument();
                }
            };

            VisibleChanged += (s, e) =>
            {
                EnsureActiveDocumentSubscriptions();
                if (Visible && _database == null && !_hasExplicitDocumentBinding)
                {
                    QueueAttachOrSyncActiveDocument();
                }
            };

            EnsureActiveDocumentSubscriptions();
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

        private bool IsControlDisposingOrDisposed()
        {
            return _isDisposing || Disposing || IsDisposed;
        }

        public void AttachToActiveDocument()
        {
            AttachToActiveDocument(null);
        }

        public void AttachToActiveDocument(Guid? preferredIssueId)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    if (IsHandleCreated)
                    {
                        BeginInvoke(new Action(() => AttachToActiveDocument(preferredIssueId)));
                    }
                }
                catch
                {
                }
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

            if (_database != null && IssueDatabase.GetModelKeyHash(modelKey) == _database.ModelKeyHash)
            {
                _database.RefreshLockStatus();
                UpdateStorageStatusBadge();
                SetDocumentControlsEnabled(true);
                ReloadIssues(preferredIssueId);
                return;
            }

            try
            {
                BIMIssueManagerPlugin.EnsureSqliteReady();
                var prevDb = _database;
                _database = new IssueDatabase(modelKey);
                prevDb?.Dispose();
                _hasExplicitDocumentBinding = false;
                _modelKey = modelKey;
                _modelDisplayName = modelName;
                _imageService = new IssueImageService(_database);
                _attachmentService = new IssueAttachmentService(_database);
                _backupService = new IssueBackupService(_database, modelKey);
                _syncService = new IssueSyncService(_database, _imageService, _attachmentService);

                UpdateModelDisplay(modelName);
                UpdateStorageStatusBadge();
                SetDocumentControlsEnabled(true);
                ReloadIssues(preferredIssueId);
                WatchDocumentSaves(document);
                var pendingViewpoint = DocumentRecovery.Recover(_database, document);
                if (pendingViewpoint == null)
                {
                    var missing = _database.GetAll().Where(i => Guid.TryParse(i.ViewpointReference, out var id) &&
                        ViewpointLibrary.TryResolveByGuid(document.SavedViewpoints, id) == null).Take(5).Select(i => i.DisplayId).ToList();
                    if (missing.Count > 0) pendingViewpoint = "Check missing Saved Viewpoints: " + string.Join(", ", missing);
                }
                TryCacheActiveClashSnapshots(document);
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = pendingViewpoint ?? (_database.IsReadOnly
                        ? Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason)
                        : Loc.Text("Connected", "เชื่อมต่อแล้ว"));
                }

                ConfigureOneDriveAutoSync();
                ConfigureCloudAutoSync();
                _nwfAutoSaveCoordinator?.RefreshDocumentContext(document?.FileName);
                UpdateNwfSaveBannerUi();
                RefreshAutoVerifyBanner(resetDismiss: true);
            }
            catch (Exception ex)
            {
                DetachDocument();
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.TextFormat(
                        "Database error: {0}",
                        "ข้อผิดพลาดฐานข้อมูล: {0}",
                        ex.Message);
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
                if (DatabaseStorageResolver.IsAbsoluteModelPath(document.FileName))
                {
                    return document.FileName;
                }
            }
            catch { }

            try
            {
                if (DatabaseStorageResolver.IsAbsoluteModelPath(document.CurrentFileName))
                {
                    return document.CurrentFileName;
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
                    if (DatabaseStorageResolver.IsAbsoluteModelPath(document.CurrentFileName))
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
            if (!ReferenceEquals(_database, database))
            {
                _database?.Dispose();
            }
            _database = database;
            _hasExplicitDocumentBinding = true;
            _modelKey = modelKey;
            _modelDisplayName = string.IsNullOrWhiteSpace(modelName) ? modelKey : modelName;
            WatchDocumentSaves(GetActiveDocumentForModel(false));
            _imageService = new IssueImageService(database);
            _attachmentService = new IssueAttachmentService(database);
            _backupService = new IssueBackupService(database, modelKey);
            _syncService = new IssueSyncService(database, _imageService, _attachmentService);

            UpdateModelDisplay(_modelDisplayName);
            UpdateStorageStatusBadge();
            SetDocumentControlsEnabled(true);
            ReloadIssues();
            if (_statusInfoLabel != null)
            {
                _statusInfoLabel.Text = _database.IsReadOnly
                    ? Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason)
                    : Loc.Text("Connected", "เชื่อมต่อแล้ว");
            }

            ConfigureOneDriveAutoSync();
            ConfigureCloudAutoSync();
            _nwfAutoSaveCoordinator?.RefreshDocumentContext(GetActiveDocumentForModel(false)?.FileName);
            UpdateNwfSaveBannerUi();
        }

        internal IssueDatabase DatabaseFor(string key) =>
            !string.IsNullOrWhiteSpace(key) && _database?.ModelKeyHash == IssueDatabase.GetModelKeyHash(key) ? _database : null;

        private void WatchDocumentSaves(Document document)
        {
            if (_recoveryDocument == document) return;
            if (_recoveryDocument != null)
            {
                try { _recoveryDocument.FileSaved -= OnRecoveryDocumentSaved; }
                catch { }
            }
            _recoveryDocument = document;
            if (document != null && !IsControlDisposingOrDisposed())
            {
                try { document.FileSaved += OnRecoveryDocumentSaved; }
                catch { }
            }
        }

        private void OnRecoveryDocumentSaved(object sender, EventArgs args)
        {
            _isDocumentSaving = false;
            if (_database == null || IsControlDisposingOrDisposed() || Environment.HasShutdownStarted || _recoveryDocument != Autodesk.Navisworks.Api.Application.ActiveDocument) return;
            try
            {
                var key = ResolveDocumentKey(_recoveryDocument);
                if (string.IsNullOrWhiteSpace(key)) { DetachDocument(); return; }
                if (IssueDatabase.GetModelKeyHash(key) != _database.ModelKeyHash)
                {
                    var source = _database;
                    SetDocumentControlsEnabled(false);
                    try
                    {
                        var settings = Loc.GetCurrentSettings();
                        var target = DatabaseStorageResolver.Resolve(key, settings.StorageMode, settings.SharedStorageRootPath);
                        if (target.IsFallbackToLocal) throw new IOException("Selected storage is unavailable.");
                        if (!File.Exists(target.DatabasePath) && !source.IsReadOnly)
                        {
                            var choice = MessageBox.Show(this,
                                "This document was saved at a new location. Clone its issues for the new model? Choose No to start a fresh database.",
                                "Save As", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                            if (choice == DialogResult.Cancel) { DetachDocument(); return; }
                            if (choice == DialogResult.Yes) source.CloneForModel(target.DatabasePath, key);
                        }
                    }
                    catch
                    {
                        DetachDocument();
                        throw;
                    }
                    AttachToActiveDocument();
                    _nwfAutoSaveCoordinator?.MarkDocumentSavedExternally();
                    return;
                }
                var pending = DocumentRecovery.Recover(_database, _recoveryDocument, true);
                _nwfAutoSaveCoordinator?.MarkDocumentSavedExternally();
                if (_statusInfoLabel != null) _statusInfoLabel.Text = pending ?? Loc.Text("Connected", "เชื่อมต่อแล้ว");
            }
            catch (Exception e) when (IsViewpointOperationError(e))
            {
                if (_statusInfoLabel != null) _statusInfoLabel.Text = e.Message;
            }
        }

        public void DetachDocument()
        {
            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    if (IsHandleCreated)
                    {
                        BeginInvoke(new Action(DetachDocument));
                    }
                }
                catch
                {
                }
                return;
            }

            try
            {
                if (!Environment.HasShutdownStarted && _clashHighlightService.HasActiveOverride)
                {
                    _clashHighlightService.Clear();
                }
            }
            catch
            {
            }
            try { IssuePinOverlayStore.Clear(); } catch { }
            DisposeOneDriveAutoSync();
            DisposeCloudAutoSync();
            _nwfAutoSaveCoordinator?.Reset();
            try { _presenterForm?.Close(); _presenterForm = null; } catch { }
            _autoVerifyCandidates = null;
            _autoVerifyDismissed = false;
            WatchDocumentSaves(null);
            try { _database?.Dispose(); } catch { }
            _database = null;
            _hasExplicitDocumentBinding = false;
            _modelKey = null;
            _modelDisplayName = null;
            _imageService = null;
            _attachmentService = null;
            _backupService = null;
            _syncService = null;

            if (Environment.HasShutdownStarted || IsControlDisposingOrDisposed())
            {
                return;
            }

            UpdateStorageStatusBadge();
            _recentActivities = new List<TeamActivityItem>();
            _latestActivityByIssue = new Dictionary<Guid, IssueLatestActivitySummary>();
            _activityReadStore = null;
            UpdateActivityButtonBadge();
            _customFieldDefinitions = new List<CustomFieldDefinition>();
            _attachmentCounts = new Dictionary<Guid, int>();
            _checkedIssueIds.Clear();
            _savedFilterViews = new List<SavedFilterView>();
            _activeBuiltInViewKey = "all";
            _activeSavedViewId = null;
            _filterOverdueOnly = false;

            UpdateModelDisplay(Loc.Get("Header.NoDocument"));
            _allIssues.Clear();
            _commentCounts = new Dictionary<Guid, int>();
            _issueCardList.DataSource = null;
            _issuesGrid.DataSource = null;
            _bindingSource.DataSource = null;
            _issueCardList.Invalidate();
            _countLabel.Text = Loc.Format("Status.IssueCountMany", 0);
            if (_statusInfoLabel != null)
            {
                _statusInfoLabel.Text = Loc.Text(
                    "Please open a Navisworks document to manage issues.",
                    "กรุณาเปิดไฟล์โมเดล Navisworks เพื่อจัดการประเด็น");
            }
            SetDocumentControlsEnabled(false);
            UpdateAutoVerifyBannerUi();
            RefreshSavedViewsBar();
            UpdateBatchBarState();
            ShowSelectedIssue();
        }

        private void UpdateModelDisplay(string text)
        {
            if (_modelLabel != null)
            {
                _modelLabel.Text = text ?? string.Empty;
            }
        }

        private Document GetSafeActiveDocument()
        {
            if (_isGuiDestroying || Environment.HasShutdownStarted || IsControlDisposingOrDisposed())
            {
                return null;
            }

            try
            {
                return Autodesk.Navisworks.Api.Application.ActiveDocument;
            }
            catch
            {
                return null;
            }
        }

        private void EnsureActiveDocumentSubscriptions()
        {
            var doc = GetSafeActiveDocument();
            if (ReferenceEquals(_watchedActiveDocument, doc))
            {
                return;
            }

            UnwatchActiveDocument();
            if (doc == null || IsControlDisposingOrDisposed() || _isGuiDestroying || Environment.HasShutdownStarted)
            {
                return;
            }

            _watchedActiveDocument = doc;
            try { doc.FileNameChanged += OnWatchedDocumentFileNameChanged; } catch { }
            try { doc.FilesUpdated += OnWatchedDocumentFilesUpdated; } catch { }
            try { doc.FileSaving += OnWatchedDocumentFileSaving; } catch { }
        }

        private void UnwatchActiveDocument()
        {
            var prev = _watchedActiveDocument;
            _watchedActiveDocument = null;
            _isDocumentSaving = false;
            if (prev == null || Environment.HasShutdownStarted)
            {
                return;
            }

            try { prev.FileNameChanged -= OnWatchedDocumentFileNameChanged; } catch { }
            try { prev.FilesUpdated -= OnWatchedDocumentFilesUpdated; } catch { }
            try { prev.FileSaving -= OnWatchedDocumentFileSaving; } catch { }
        }

        private void QueueAttachOrSyncActiveDocument()
        {
            if (IsControlDisposingOrDisposed() || _isGuiDestroying || Environment.HasShutdownStarted || _isDocumentSaving)
            {
                return;
            }

            EnsureActiveDocumentSubscriptions();

            if (IsHandleCreated)
            {
                if (_attachQueued)
                {
                    return;
                }

                _attachQueued = true;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _attachQueued = false;
                        if (!IsControlDisposingOrDisposed()
                            && !_isGuiDestroying
                            && !Environment.HasShutdownStarted
                            && !_isDocumentSaving)
                        {
                            AttachToActiveDocument();
                        }
                    }));
                }
                catch
                {
                    _attachQueued = false;
                }
            }
            else if (!InvokeRequired)
            {
                AttachToActiveDocument();
            }
        }

        private void OnWatchedDocumentFileSaving(object sender, FileSaveEventArgs e)
        {
            _isDocumentSaving = true;
        }

        private void OnWatchedDocumentFileNameChanged(object sender, EventArgs e)
        {
            if (_isDocumentSaving)
            {
                return;
            }

            _hasExplicitDocumentBinding = false;
            QueueAttachOrSyncActiveDocument();
        }

        private void OnWatchedDocumentFilesUpdated(object sender, FileUpdateEventArgs e)
        {
            if (_isDocumentSaving)
            {
                return;
            }

            _hasExplicitDocumentBinding = false;
            QueueAttachOrSyncActiveDocument();
        }

        private void OnGuiCreated(object sender, EventArgs e)
        {
            EnsureActiveDocumentSubscriptions();
            if (!_hasExplicitDocumentBinding)
            {
                QueueAttachOrSyncActiveDocument();
            }
        }

        private void OnGuiDestroying(object sender, EventArgs e)
        {
            _isGuiDestroying = true;
            try { UnwatchActiveDocument(); } catch { }
            try { WatchDocumentSaves(null); } catch { }
        }

        private void OnApplicationProgressEnded(object sender, ProgressEndedEventArgs e)
        {
            if (IsControlDisposingOrDisposed()
                || _isGuiDestroying
                || Environment.HasShutdownStarted
                || _isDocumentSaving
                || _hasExplicitDocumentBinding)
            {
                return;
            }

            EnsureActiveDocumentSubscriptions();
            var doc = GetSafeActiveDocument();
            var liveKey = ResolveDocumentKey(doc);
            if (!string.IsNullOrWhiteSpace(liveKey)
                && (_database == null || IssueDatabase.GetModelKeyHash(liveKey) != _database.ModelKeyHash))
            {
                QueueAttachOrSyncActiveDocument();
            }
        }

        private void OnActiveDocumentChanged(object sender, EventArgs e)
        {
            if (IsControlDisposingOrDisposed() || _isGuiDestroying || Environment.HasShutdownStarted)
            {
                return;
            }

            _hasExplicitDocumentBinding = false;
            EnsureActiveDocumentSubscriptions();
            QueueAttachOrSyncActiveDocument();
        }

        private void SetDocumentControlsEnabled(bool enabled)
        {
            var canWrite = !enabled || IsDatabaseWritableForUser();

            // Core toolbar buttons remain enabled unless database is Read-Only locked.
            if (_newButton != null) _newButton.Enabled = canWrite;
            if (_newDropdownButton != null) _newDropdownButton.Enabled = canWrite;
            if (_importExcelButton != null) _importExcelButton.Enabled = canWrite;
            if (_exportExcelButton != null) _exportExcelButton.Enabled = true;
            if (_exportExcelTemplateButton != null) _exportExcelTemplateButton.Enabled = true;
            if (_importBcfButton != null) _importBcfButton.Enabled = canWrite;
            if (_exportBcfButton != null) _exportBcfButton.Enabled = true;
            if (_importButton != null) _importButton.Enabled = canWrite;
            if (_exportButton != null) _exportButton.Enabled = true;
            if (_dashboardButton != null) _dashboardButton.Enabled = true;
            if (_presentButton != null) _presentButton.Enabled = true;
            if (_activityBellButton != null) _activityBellButton.Enabled = true;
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
            if (_typeFilter != null) _typeFilter.Enabled = enabled;
            if (_rootCauseFilter != null) _rootCauseFilter.Enabled = enabled;
            if (_visibilityFilter != null) _visibilityFilter.Enabled = enabled;
            if (_watchersFilter != null) _watchersFilter.Enabled = enabled;
            if (_moreFiltersButton != null) _moreFiltersButton.Enabled = enabled;
            if (_toolbarMoreButton != null) _toolbarMoreButton.Enabled = true;

            if (!enabled)
            {
                if (_issueAttachmentsButton != null) _issueAttachmentsButton.Enabled = false;
                if (_highlightClashButton != null) _highlightClashButton.Enabled = false;
                if (_isolateClashButton != null) _isolateClashButton.Enabled = false;
                if (_setPinButton != null) _setPinButton.Enabled = false;
                if (_setPinDropdownButton != null) _setPinDropdownButton.Enabled = false;
                if (_detailsMoreButton != null) _detailsMoreButton.Enabled = false;
                if (_commentInputTextBox != null) _commentInputTextBox.Enabled = false;
                if (_postCommentButton != null) _postCommentButton.Enabled = false;
            }
        }

        private void ApplyStartupDisplaySettings()
        {
            AppSettings settings = Loc.GetCurrentSettings();
            IssuePinOverlayStore.IsEnabled = settings.DefaultShowPushpins;
            IssuePinOverlayStore.MaxDistanceMeters = settings.DefaultPushpinDistanceMeters;
            _clashHighlightService.IsolateMode = settings.DefaultClashIsolateMode;
        }

        public void OpenMeetingPackDialog()
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            Document doc = null;
            try
            {
                doc = Autodesk.Navisworks.Api.Application.ActiveDocument;
            }
            catch { }

            if (doc != null && !doc.IsClear)
            {
                TryCacheActiveClashSnapshots(doc);
            }

            var filteredIds = _bindingSource?.List != null
                ? _bindingSource.List.Cast<Issue>().Where(i => i != null).Select(i => i.Id).ToList()
                : null;
            var syncFolderPath = _oneDriveSyncCoordinator?.Binding?.FolderPath;

            using (var dialog = new MeetingPackForm(doc, _database, _modelKey, _modelDisplayName, filteredIds, syncFolderPath))
            {
                dialog.ShowDialog(this);
            }
        }

        private void OpenActionDigestDialog()
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before creating an Action Digest.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนสรุปงานค้าง"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            IList<Issue> issues = null;
            IList<CustomFieldDefinition> customFields = null;
            IDictionary<Guid, string> latestComments = null;
            RunStorageAction(() =>
            {
                issues = _database.GetAll();
                customFields = _database.GetCustomFieldDefinitions(activeOnly: true);
                latestComments = BuildLatestCommentsByIssue(issues);
            });
            if (issues == null)
            {
                return;
            }

            var members = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
            using (var dialog = new ActionDigestForm(
                issues,
                members,
                _modelDisplayName,
                _imageService,
                customFields,
                latestComments))
            {
                dialog.ShowDialog(this);
            }
        }

        private void ExportSplitExcelByTeam()
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before exporting split Excel files.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนส่งออก Excel แยกรายทีม"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            IList<Issue> issues = null;
            IList<CustomFieldDefinition> customFields = null;
            IDictionary<Guid, string> latestComments = null;
            RunStorageAction(() =>
            {
                issues = _database.GetAll();
                customFields = _database.GetCustomFieldDefinitions(activeOnly: true);
                latestComments = BuildLatestCommentsByIssue(issues);
            });
            if (issues == null)
            {
                return;
            }

            var members = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
            ActionDigestForm.ExportSplitExcelInteractive(
                this,
                issues,
                members,
                _modelDisplayName,
                ActionDigestGroupBy.Assignee,
                includeDrafts: false,
                _imageService,
                customFields,
                latestComments);
        }

        private IDictionary<Guid, string> BuildLatestCommentsByIssue(IList<Issue> issues)
        {
            var latestComments = new Dictionary<Guid, string>();
            if (_database == null || issues == null)
            {
                return latestComments;
            }

            foreach (var issue in issues)
            {
                if (issue == null)
                {
                    continue;
                }

                var comments = _database.GetComments(issue.Id);
                var latest = comments?
                    .OrderByDescending(c => c.CreatedAtUtc)
                    .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Body));
                if (latest != null)
                {
                    var authorPrefix = string.IsNullOrWhiteSpace(latest.Author)
                        ? string.Empty
                        : latest.Author.Trim() + ": ";
                    latestComments[issue.Id] = authorPrefix + latest.Body.Trim();
                }
            }

            return latestComments;
        }

        private void TryCacheActiveClashSnapshots(Document document)
        {
            if (_database == null || _database.IsReadOnly || document == null || document.IsClear)
            {
                return;
            }

            try
            {
                var snapshots = ClashIntegrationService.CaptureLiveClashSnapshots(document);
                _database.SaveClashTestSnapshots(snapshots);
            }
            catch { }
        }

        internal IssueDatabase ActiveDatabase => _database;

        public void OpenAboutDialog()
        {
            using (var dialog = new AboutForm(_database))
            {
                dialog.ShowDialog(this);
            }
        }

        public void OpenSettingsDialog()
        {
            OpenSettingsDialog(initialTabIndex: 0);
        }

        public void OpenSettingsDialog(int initialTabIndex)
        {
            AppSettings before = Loc.GetCurrentSettings().Clone();
            _openModalDialogCount++;
            try
            {
                using (var dialog = new SettingsForm(initialTabIndex, TeamDirectoryScope))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK || dialog.ResultSettings == null)
                    {
                        return;
                    }

                    AppSettings after = dialog.ResultSettings;
                    bool pushpinsChanged = !before.HasSamePushpinAppearance(after);
                    if (pushpinsChanged)
                    {
                        IssuePinOverlayStore.IsEnabled = after.DefaultShowPushpins;
                        IssuePinOverlayStore.MaxDistanceMeters = after.DefaultPushpinDistanceMeters;
                        if (IssuePinOverlayStore.IsEnabled)
                        {
                            SyncPushpinOverlayStore(_bindingSource.DataSource as IEnumerable<Issue> ?? _allIssues);
                        }
                        else
                        {
                            IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));
                        }
                    }

                    bool clashChanged = !string.Equals(before.ClashSideAColorHex, after.ClashSideAColorHex, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(before.ClashSideBColorHex, after.ClashSideBColorHex, StringComparison.OrdinalIgnoreCase)
                        || before.DefaultClashIsolateMode != after.DefaultClashIsolateMode
                        || before.ClashDimTransparencyPercent != after.ClashDimTransparencyPercent;
                    if (clashChanged)
                    {
                        if (!_clashHighlightService.IsIsolated)
                        {
                            _clashHighlightService.IsolateMode = after.DefaultClashIsolateMode;
                        }

                        if (_clashHighlightService.HasActiveOverride && _clashHighlightService.ActiveIssueId.HasValue)
                        {
                            var doc = GetActiveDocumentForModel(false);
                            var activeIssue = _allIssues.FirstOrDefault(
                                item => item.Id == _clashHighlightService.ActiveIssueId.Value);
                            if (doc != null && !doc.IsClear && activeIssue != null)
                            {
                                _clashHighlightService.ApplyState(
                                    doc,
                                    activeIssue,
                                    _clashHighlightService.IsHighlighted,
                                    _clashHighlightService.IsIsolated,
                                    _clashHighlightService.IsolateMode,
                                    out _);
                            }
                        }

                        UpdateClashOverrideButtons(_bindingSource.Current as Issue);
                    }

                    RefreshAssigneeFilter();
                    UpdateAllFilterButtonTexts();
                    UpdateBatchBarState();
                    _nwfAutoSaveCoordinator?.RefreshFromSettings();
                    UpdateNwfSaveBannerUi();
                    if (_issuesGrid != null) _issuesGrid.Invalidate();
                    if (_issueCardList != null) _issueCardList.Invalidate();
                    ShowSelectedIssue();
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
            }
        }

        private static bool AreDistancesEqual(double? first, double? second)
        {
            if (!first.HasValue && !second.HasValue)
            {
                return true;
            }

            return first.HasValue && second.HasValue && Math.Abs(first.Value - second.Value) < 1e-6;
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(ApplyLocalization));
                }
                catch
                {
                }

                return;
            }

            ApplyLocalization();
        }

        private void ApplyLocalization()
        {
            if (IsControlDisposingOrDisposed() || _toolTipDisposed)
            {
                return;
            }

            SuspendLayout();
            try
            {
                UpdateStorageStatusBadge();

                if (_languageToggleButton != null)
                {
                    _languageToggleButton.Text = GetLanguageToggleButtonText();
                    _toolTip.SetToolTip(_languageToggleButton, Loc.Get("Header.LangToggleTooltip"));
                }

                UpdateAccountBadge();

                if (_database == null)
                {
                    UpdateModelDisplay(Loc.Get("Header.NoDocument"));
                    if (_statusInfoLabel != null)
                    {
                        _statusInfoLabel.Text = Loc.Text(
                            "Please open a Navisworks document to manage issues.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks เพื่อจัดการประเด็น");
                    }
                }
                else if (_statusInfoLabel != null &&
                         (string.Equals(_statusInfoLabel.Text, "Ready", StringComparison.Ordinal) ||
                          string.Equals(_statusInfoLabel.Text, "พร้อมใช้งาน", StringComparison.Ordinal) ||
                          string.Equals(_statusInfoLabel.Text, "Connected", StringComparison.Ordinal) ||
                          string.Equals(_statusInfoLabel.Text, "เชื่อมต่อแล้ว", StringComparison.Ordinal) ||
                          string.Equals(_statusInfoLabel.Text, "Please open a Navisworks document to manage issues.", StringComparison.Ordinal) ||
                          string.Equals(_statusInfoLabel.Text, "กรุณาเปิดไฟล์โมเดล Navisworks เพื่อจัดการประเด็น", StringComparison.Ordinal)))
                {
                    _statusInfoLabel.Text = string.Equals(_statusInfoLabel.Text, "Connected", StringComparison.Ordinal) ||
                                            string.Equals(_statusInfoLabel.Text, "เชื่อมต่อแล้ว", StringComparison.Ordinal)
                        ? Loc.Text("Connected", "เชื่อมต่อแล้ว")
                        : Loc.Get("Status.Ready");
                }

                UpdateCueBanners();
                ApplyLocalizedButtonTexts();
                UpdateAllFilterButtonTexts();
                ApplyAllButtonToolTips();

                if (_levelCaptionLabel != null) _levelCaptionLabel.Text = Loc.Get("Detail.Level");
                if (_locationCaptionLabel != null) _locationCaptionLabel.Text = Loc.Get("Detail.Location");
                if (_assigneeCaptionLabel != null) _assigneeCaptionLabel.Text = Loc.Get("Detail.Assignee");
                if (_dueDateCaptionLabel != null) _dueDateCaptionLabel.Text = Loc.Get("Detail.DueDate");
                if (_createdCaptionLabel != null) _createdCaptionLabel.Text = Loc.Get("Detail.Created");
                if (_updatedCaptionLabel != null) _updatedCaptionLabel.Text = Loc.Get("Detail.Updated");
                if (_sourceCaptionLabel != null) _sourceCaptionLabel.Text = Loc.Get("Detail.Source");
                if (_rootCauseCaptionLabel != null) _rootCauseCaptionLabel.Text = Loc.Get("Detail.RootCause");
                if (_typeCaptionLabel != null) _typeCaptionLabel.Text = Loc.Get("Detail.Type");
                if (_startDateCaptionLabel != null) _startDateCaptionLabel.Text = Loc.Get("Detail.StartDate");
                if (_watchersCaptionLabel != null) _watchersCaptionLabel.Text = Loc.Get("Detail.Watchers");
                if (_customFieldsCaptionLabel != null) _customFieldsCaptionLabel.Text = Loc.Get("Detail.CustomFields");
                if (_revitElementsCaptionLabel != null) _revitElementsCaptionLabel.Text = Loc.Get("Detail.RevitElements");
                if (_descriptionCaptionLabel != null) _descriptionCaptionLabel.Text = Loc.Get("Detail.Description");

                if (_issuesGrid != null)
                {
                    if (_issuesGrid.IsCurrentCellInEditMode)
                        _issuesGrid.CancelEdit();
                    ApplyIssuesGridLocalization(_issuesGrid);
                    RefreshAssigneeColumnOptions();
                    _issuesGrid.Invalidate();
                }

                UpdateNwfSaveBannerUi();
                UpdateAutoVerifyBannerUi();
                try { _presenterForm?.ApplyLocalization(); } catch { }

                _issueCardList?.Invalidate();

                DisposeIssueContextMenu();
                ConfigureIssueContextMenu();
                DisposeNewIssueMenu();
                ConfigureNewIssueMenu();
                DisposeToolsMenu();
                ConfigureToolsMenu();
                DisposeImportMenu();
                ConfigureImportMenu();
                DisposeExportMenu();
                ConfigureExportMenu();
                DisposeIsolateMenu();
                ConfigureIsolateMenu();
                DisposeSetPinMenu();
                ConfigureSetPinMenu();
                DisposeViewMenu();
                ConfigureViewMenu();

                UpdateIssueCountLabel();
                ShowSelectedIssue();
                UpdateSyncStatusBadge();
                UpdateResponsiveLayout();
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private void ApplyLocalizedButtonTexts()
        {
            _newButton.Text = Loc.Get("Toolbar.New");
            if (_newDropdownButton != null)
            {
                _newDropdownButton.Height = Math.Max(26, _newButton.PreferredSize.Height);
            }
            _exportExcelTemplateButton.Text = Loc.Text("Template", "เทมเพลต");
            _importButton.Text = Loc.Get("Toolbar.Import");
            _exportButton.Text = Loc.Get("Toolbar.Export");
            _dashboardButton.Text = Loc.Get("Toolbar.Dashboard");
            _presentButton.Text = Loc.Get("Presenter.Button");
            UpdateActivityButtonBadge();
            if (_toolsButton != null)
            {
                _toolsButton.Text = string.Empty;
                _toolsButton.AccessibleName = Loc.Text("Tools & Settings", "เครื่องมือและการตั้งค่า");
                UpdateToolsButtonTooltip();
            }
            if (_toolbarMoreButton != null) _toolbarMoreButton.Text = Loc.Get("Filter.More");
            UpdateAttachmentsButtonText(_bindingSource.Current as Issue);
            _viewMenuButton.Text = _isCompactSearchRow ? "⊞ ▾" : Loc.Get("Filter.View");
            _resetFiltersButton.Text = _isCompactSearchRow ? "✕" : Loc.Get("Filter.Reset");
            _postCommentButton.Text = Loc.Get("Detail.PostComment");
            if (_batchEditButton != null) _batchEditButton.Text = Loc.Get("Batch.Edit");
            if (_batchPublishButton != null) _batchPublishButton.Text = Loc.Get("Batch.PublishDrafts");
            if (_batchReportButton != null) _batchReportButton.Text = Loc.Get("Batch.ReportSelected");
            if (_batchDeleteButton != null) _batchDeleteButton.Text = Loc.Get("Batch.DeleteSelected");
            if (_batchClearButton != null) _batchClearButton.Text = Loc.Get("Batch.Clear");
            if (_batchMoreButton != null) _batchMoreButton.Text = Loc.Get("Filter.More");
            RefreshSavedViewsBar();
            UpdateBatchBarState();
            UpdateClashOverrideButtons(_bindingSource.Current as Issue);
            UpdateToolbarOverflowLayout(GetCurrentResponsiveWidth());
            UpdateBatchOverflowLayout(GetCurrentResponsiveWidth());
        }

        private void ApplyAllButtonToolTips()
        {
            if (_toolTipDisposed || IsControlDisposingOrDisposed() || _toolTip == null)
            {
                return;
            }

            void SetTip(Control control, string key)
            {
                if (control != null && !control.IsDisposed)
                {
                    _toolTip.SetToolTip(control, Loc.Get(key));
                }
            }

            RefreshCloudConflictBadge();
            SetTip(_accountButton, "Tip.Auth.HeaderButton");
            SetTip(_languageToggleButton, "Header.LangToggleTooltip");
            SetTip(_newButton, "Tip.NewIssue");
            SetTip(_newDropdownButton, "Tip.NewIssue");
            SetTip(_importButton, "Tip.Import");
            SetTip(_exportButton, "Tip.Export");
            SetTip(_dashboardButton, "Tip.Dashboard");
            SetTip(_presentButton, "Presenter.Tip");
            SetTip(_viewMenuButton, "Tip.ViewMenu");
            SetTip(_refreshButton, "Tip.Refresh");
            SetTip(_toolbarMoreButton, "Tip.ToolbarMore");

            SetTip(_saveViewButton, "Tip.SaveView");
            SetTip(_savedViewsMoreButton, "Tip.SavedViewsMore");

            SetTip(_searchTextBox, "Tip.SearchBox");
            SetTip(_clearSearchLabel, "Tip.Revit.ClearSearch");
            SetTip(_statusFilter, "Tip.FilterStatus");
            SetTip(_priorityFilter, "Tip.FilterPriority");
            SetTip(_assigneeFilter, "Tip.FilterAssignee");
            SetTip(_dueFilter, "Tip.FilterDue");
            SetTip(_sourceFilter, "Tip.FilterSource");
            SetTip(_typeFilter, "Tip.FilterType");
            SetTip(_rootCauseFilter, "Tip.FilterRootCause");
            SetTip(_visibilityFilter, "Tip.FilterVisibility");
            SetTip(_watchersFilter, "Tip.FilterWatchers");
            SetTip(_moreFiltersButton, "Tip.MoreFilters");
            SetTip(_resetFiltersButton, "Tip.ResetFilters");

            SetTip(_statusPill, "Tip.StatusPill");
            SetTip(_priorityPill, "Tip.PriorityPill");
            SetTip(_issueAttachmentsButton, "Tip.Attachments");
            SetTip(_highlightClashButton, "Tip.HighlightClash");
            SetTip(_isolateClashButton, "Tip.IsolateClash");
            SetTip(_setPinButton, "Tip.SetPin");
            SetTip(_setPinDropdownButton, "Tip.SetPin");
            SetTip(_detailsMoreButton, "Tip.DetailsMore");

            SetTip(_postCommentButton, "Tip.PostComment");

            SetTip(_batchEditButton, "Tip.BatchEdit");
            SetTip(_batchPublishButton, "Tip.BatchPublish");
            SetTip(_batchReportButton, "Tip.BatchReport");
            SetTip(_batchDeleteButton, "Tip.BatchDelete");
            SetTip(_batchClearButton, "Tip.BatchClear");
            SetTip(_batchMoreButton, "Tip.BatchMore");
        }

        private void UpdateAllFilterButtonTexts()
        {
            UpdateFilterButtonText(_statusFilter, Loc.Get("Grid.Status"), _selectedStatuses.Count, Enum.GetValues(typeof(IssueStatus)).Length);
            UpdateFilterButtonText(_priorityFilter, Loc.Get("Grid.Priority"), _selectedPriorities.Count, Enum.GetValues(typeof(IssuePriority)).Length);
            UpdateFilterButtonText(_assigneeFilter, Loc.Get("Grid.Assignee"), _selectedAssignees.Count, GetAssigneeFilterOptions().Count);
            UpdateFilterButtonText(_dueFilter, Loc.Text("Due", "กำหนดเสร็จ"), _selectedDueFilters.Count, Enum.GetValues(typeof(DueDateFilterOption)).Length);
            UpdateFilterButtonText(_sourceFilter, Loc.Get("Grid.Source"), _selectedSources.Count, Enum.GetValues(typeof(IssueSourceType)).Length);
            UpdateFilterButtonText(_typeFilter, Loc.Get("Detail.Type"), _selectedTypes.Count, GetTypeFilterOptions().Count);
            UpdateFilterButtonText(_rootCauseFilter, Loc.Get("Detail.RootCause"), _selectedRootCauses.Count, GetRootCauseFilterOptions().Count);
            UpdateFilterButtonText(_visibilityFilter, Loc.Get("Detail.Visibility"), _selectedVisibility.Count, GetVisibilityFilterOptions().Count);
            UpdateFilterButtonText(_watchersFilter, Loc.Get("Detail.Watchers"), _selectedWatchers.Count, GetWatcherFilterOptions().Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
        }

        private void UpdateIssueCountLabel()
        {
            if (_database == null)
            {
                _countLabel.Text = Loc.Format("Status.IssueCountMany", 0);
                return;
            }

            var currentCount = _bindingSource.Count;
            if (currentCount == _allIssues.Count)
            {
                _countLabel.Text = currentCount == 1
                    ? Loc.Get("Status.IssueCountOne")
                    : Loc.Format("Status.IssueCountMany", currentCount);
            }
            else
            {
                _countLabel.Text = Loc.Format("Status.FilteredCount", currentCount, _allIssues.Count);
            }
        }

        private void RefreshAssigneeColumnOptions()
        {
            if (_issuesGrid == null || !_issuesGrid.Columns.Contains("Assignee"))
            {
                return;
            }

            var assigneeOptions = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(string.Empty, Loc.Get("Common.Unassigned"))
            };
            assigneeOptions.AddRange(_availableAssignees.Select(assignee =>
                new KeyValuePair<string, string>(assignee, assignee)));
            ((DataGridViewComboBoxColumn)_issuesGrid.Columns["Assignee"]).DataSource = assigneeOptions;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape && IssuePinOverlayStore.IsPlacingPin)
            {
                IssuePinOverlayStore.CancelPinPlacement(GetActiveDocumentForModel(false));
                NotifyPinPlacementCancelled();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _isDisposing = true;
                try { UnwatchActiveDocument(); } catch { }
                try { WatchDocumentSaves(null); } catch { }
                try { DesktopAuthService.SessionChanged -= OnDesktopAuthSessionChanged; } catch { }
                try { Loc.LanguageChanged -= OnLanguageChanged; } catch { }

                try
                {
                    Autodesk.Navisworks.Api.Application.ActiveDocumentChanged -= OnActiveDocumentChanged;
                    Autodesk.Navisworks.Api.Application.MainDocumentChanged -= OnActiveDocumentChanged;
                    Autodesk.Navisworks.Api.Application.GuiCreated -= OnGuiCreated;
                    Autodesk.Navisworks.Api.Application.GuiDestroying -= OnGuiDestroying;
                    Autodesk.Navisworks.Api.Application.ProgressEnded -= OnApplicationProgressEnded;
                }
                catch { }

                try { DisposeOneDriveAutoSync(); } catch { }
                try { DisposeCloudAutoSync(); } catch { }
                try { _nwfAutoSaveCoordinator?.Dispose(); } catch { }
                _nwfAutoSaveCoordinator = null;
                try { _presenterForm?.Dispose(); } catch { }
                _presenterForm = null;
                try { _commentMentionHelper?.Dispose(); } catch { }
                _commentMentionHelper = null;
                try
                {
                    if (!Environment.HasShutdownStarted && _clashHighlightService.HasActiveOverride)
                    {
                        _clashHighlightService.Clear();
                    }
                }
                catch { }
                try { IssuePinOverlayStore.Clear(); } catch { }
                try { _database?.Dispose(); } catch { }
                _database = null;
                ClearIssueThumbnails();
                DisposeGridViewFonts();
                DisposeNewIssueMenu();
                DisposeIssueContextMenu();
                DisposeQuickFieldMenu();
                DisposeToolsMenu();
                DisposeImportMenu();
                DisposeExportMenu();
                DisposeIsolateMenu();
                DisposeSetPinMenu();
                DisposeViewMenu();
                DisposeToolbarMoreMenu();
                DisposeSavedViewsMoreMenu();
                DisposeMoreFiltersMenu();
                DisposeDetailsMoreMenu();
                DisposeBatchMoreMenu();
                try { _activityPopoverHost?.Dispose(); } catch { }
                _activityPopoverHost = null;

                _toolTipDisposed = true;
                try { _toolTip.Dispose(); } catch { }
            }

            base.Dispose(disposing);
        }

        private void WireButtonEvents()
        {
            _newButton.Click += NewButton_Click;
            _newDropdownButton.Click += NewDropdownButton_Click;
            _setPinDropdownButton.Click += SetPinDropdownButton_Click;
            _refreshButton.Click += (sender, args) =>
            {
                AttachToActiveDocument();
                _attemptedElementIdBackfillIds.Clear();
                ReloadIssues();
                TryBackfillMissingClashElementIdsOnUiThread();
                RefreshAutoVerifyBanner(resetDismiss: true);
                var coordinator = _oneDriveSyncCoordinator;
                if (coordinator != null)
                {
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { coordinator.SyncNow(false); }
                        catch { }
                    });
                }
            };
            _importExcelButton.Click += ImportExcelButton_Click;
            _exportExcelButton.Click += ExportExcelButton_Click;
            _exportExcelTemplateButton.Click += ExportExcelTemplateButton_Click;
            _importBcfButton.Click += ImportBcfButton_Click;
            _exportBcfButton.Click += ExportBcfButton_Click;
            _importButton.Click += ImportButton_Click;
            _exportButton.Click += ExportButton_Click;
            _dashboardButton.Click += DashboardButton_Click;
            _presentButton.Click += PresentButton_Click;
            _activityBellButton.Click += ActivityButton_Click;
            _toolsButton.Click += ToolsButton_Click;
            _viewMenuButton.Click += ViewMenuButton_Click;
            _resetFiltersButton.Click += ClearFiltersButton_Click;
            if (_headerStorageBadge != null)
            {
                _headerStorageBadge.Click += (sender, args) => OpenTeamSyncDialog();
            }
        }

        private void StyleButtons()
        {
            UiTheme.StylePrimaryButton(_newButton);
            _newButton.Margin = Padding.Empty;
            UiTheme.StylePrimaryButton(_newDropdownButton);
            _newDropdownButton.AutoSize = false;
            _newDropdownButton.Size = new Size(22, Math.Max(26, _newButton.PreferredSize.Height));
            _newDropdownButton.Padding = Padding.Empty;
            _newDropdownButton.Margin = new Padding(1, 0, 0, 0);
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
            UiTheme.StyleActionButton(_importExcelButton);
            UiTheme.StyleActionButton(_exportExcelButton);
            UiTheme.StyleActionButton(_exportExcelTemplateButton);
            UiTheme.StyleActionButton(_importBcfButton);
            UiTheme.StyleActionButton(_exportBcfButton);
            UiTheme.StyleActionButton(_importButton);
            UiTheme.StyleActionButton(_exportButton);
            UiTheme.StyleActionButton(_dashboardButton);
            UiTheme.StyleActionButton(_presentButton);
            UiTheme.StyleActionButton(_toolsButton);
            _toolsButton.AutoSize = false;
            _toolsButton.Size = new Size(34, 28);
            _toolsButton.MinimumSize = new Size(34, 28);
            _toolsButton.MaximumSize = new Size(34, 28);
            _toolsButton.Padding = Padding.Empty;
            _toolsButton.Text = string.Empty;
            UpdateToolsButtonVisualState();
            UiTheme.StyleActionButton(_issueAttachmentsButton);
            UiTheme.StyleActionButton(_highlightClashButton);
            UiTheme.StyleActionButton(_isolateClashButton);
            UiTheme.StyleActionButton(_setPinButton);
            _setPinButton.Margin = Padding.Empty;
            UiTheme.StyleActionButton(_setPinDropdownButton);
            _setPinDropdownButton.AutoSize = false;
            _setPinDropdownButton.Size = new Size(22, Math.Max(26, _setPinButton.PreferredSize.Height));
            _setPinDropdownButton.Padding = Padding.Empty;
            _setPinDropdownButton.Margin = new Padding(1, 0, 0, 0);
            UpdateClashOverrideButtons();
            UiTheme.StyleFilterButton(_statusFilter, false);
            UiTheme.StyleFilterButton(_priorityFilter, false);
            UiTheme.StyleFilterButton(_assigneeFilter, false);
            UiTheme.StyleFilterButton(_dueFilter, false);
            UiTheme.StyleFilterButton(_sourceFilter, false);
            UiTheme.StyleFilterButton(_typeFilter, false);
            UiTheme.StyleFilterButton(_rootCauseFilter, false);
            UiTheme.StyleFilterButton(_visibilityFilter, false);
            UiTheme.StyleFilterButton(_watchersFilter, false);
            UiTheme.StyleFilterButton(_moreFiltersButton, false);
            UiTheme.StyleFilterButton(_viewMenuButton, false);
            UiTheme.StyleFilterButton(_resetFiltersButton, false);
            UpdateAllFilterButtonTexts();
            ApplyLocalizedButtonTexts();
        }

        private void ConfigureIssueContextMenu()
        {
            _issueContextMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };
            var editItem = _issueContextMenu.Items.Add(Loc.Get("Action.Edit"), null, EditButton_Click);
            var historyItem = _issueContextMenu.Items.Add(Loc.Get("Action.History"), null, HistoryButton_Click);
            var imagesItem = _issueContextMenu.Items.Add(Loc.Get("Action.ManageImages"), null, IssueImagesButton_Click);
            var presentFromHereItem = _issueContextMenu.Items.Add(Loc.Get("Presenter.MenuFromHere"));
            presentFromHereItem.Click += (sender, args) => OpenPresenterMode((_bindingSource.Current as Issue)?.Id);

            _issueContextMenu.Items.Add(new ToolStripSeparator());
            var saveViewpointItem = _issueContextMenu.Items.Add(Loc.Get("Action.SaveViewpoint"), null, SaveViewpointButton_Click);
            var goToViewpointItem = _issueContextMenu.Items.Add(Loc.Get("Action.GoToViewpoint"), null, GoToViewpointButton_Click);
            goToViewpointItem.ToolTipText = Loc.Get("Tip.GoToViewpoint");
            _issueContextMenu.Items.Add(new ToolStripSeparator());
            var locateInClashItem = _issueContextMenu.Items.Add(Loc.Get("Action.LocateInClash"));
            var relinkItem = _issueContextMenu.Items.Add(Loc.Text("Change linked clash…", "เปลี่ยน Clash ที่ผูก…"));
            relinkItem.Click += (sender, args) => ChangeLinkedClash(_bindingSource.Current as Issue);
            locateInClashItem.Click += (sender, args) => LocateIssueInClashDetective(_bindingSource.Current as Issue);

            _viewpointBadgeContextMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };
            var badgeViewpointItem = _viewpointBadgeContextMenu.Items.Add(Loc.Get("Action.GoToViewpoint"));
            badgeViewpointItem.ToolTipText = Loc.Get("Tip.GoToViewpoint");
            UiTheme.AttachMenuRichToolTips(_issueContextMenu);
            UiTheme.AttachMenuRichToolTips(_viewpointBadgeContextMenu);
            var badgeClashItem = _viewpointBadgeContextMenu.Items.Add(Loc.Get("Action.LocateInClash"));
            badgeViewpointItem.Click += (sender, args) => GoToIssueViewpoint(_badgeTargetIssue);
            badgeClashItem.Click += (sender, args) => LocateIssueInClashDetective(_badgeTargetIssue);

            var setStatusItem = new ToolStripMenuItem(Loc.Text("Set status", "เปลี่ยนสถานะ"));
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

            var setPriorityItem = new ToolStripMenuItem(Loc.Text("Set priority", "เปลี่ยนความสำคัญ"));
            foreach (IssuePriority priority in Enum.GetValues(typeof(IssuePriority)))
            {
                var targetPriority = priority;
                var priorityOption = new ToolStripMenuItem(Loc.Priority(targetPriority))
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
            var publishItem = _issueContextMenu.Items.Add(Loc.Get("Action.Publish"));
            publishItem.Click += (sender, args) => QuickPublishIssue(_bindingSource.Current as Issue);
            _issueContextMenu.Items.Add(setStatusItem);
            _issueContextMenu.Items.Add(setPriorityItem);
            _issueContextMenu.Items.Add(new ToolStripSeparator());
            var deleteItem = _issueContextMenu.Items.Add(Loc.Get("Action.Delete"), null, DeleteButton_Click);
            deleteItem.ForeColor = UiTheme.Danger;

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

                if (TryGetBadgeIssueAtCursor(_issueContextMenu.SourceControl, out var badgeIssue))
                {
                    args.Cancel = true;
                    var screenPoint = System.Windows.Forms.Cursor.Position;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed || _viewpointBadgeContextMenu == null)
                        {
                            return;
                        }

                        _badgeTargetIssue = badgeIssue;
                        badgeViewpointItem.Enabled = IssueViewpointNavigation.CanNavigateToIssueViewpoint(badgeIssue);
                        badgeClashItem.Enabled = ClashHighlightService.CanHighlightIssue(badgeIssue);
                        _viewpointBadgeContextMenu.Show(screenPoint);
                    }));
                    return;
                }

                var canMutate = IsDatabaseWritableForUser();
                var isTeamAdmin = IsCurrentUserTeamAdmin();
                var userTokens = GetCurrentUserIdentityTokens();
                var teamMembers = LoadKnownTeamDirectoryMembersSafe();
                var canChangeStatus = canMutate && RevitCoordinateMath.CanChangeStatusInNavisworks(isTeamAdmin, currentIssue, teamMembers, userTokens);
                var canEditMeta = canMutate && RevitCoordinateMath.CanEditIssueMetadata(isTeamAdmin, currentIssue, teamMembers, userTokens);
                var canPublishDraft = canMutate && !currentIssue.IsPublished && RevitCoordinateMath.CanChangeIssueVisibility(isTeamAdmin, currentIssue, true, userTokens);
                var canDeleteIssue = canMutate && RevitCoordinateMath.CanDeleteIssueInNavisworks(isTeamAdmin, currentIssue, userTokens);
                editItem.Enabled = canEditMeta || canChangeStatus || canPublishDraft;
                historyItem.Enabled = _database != null;
                imagesItem.Enabled = _database != null && _imageService != null;
                presentFromHereItem.Enabled = _database != null && _bindingSource.Count > 0;
                saveViewpointItem.Enabled = canEditMeta;
                deleteItem.Enabled = canDeleteIssue;
                publishItem.Visible = !currentIssue.IsPublished;
                publishItem.Enabled = canPublishDraft;
                goToViewpointItem.Enabled = IssueViewpointNavigation.CanNavigateToIssueViewpoint(currentIssue);
                locateInClashItem.Enabled = ClashHighlightService.CanHighlightIssue(currentIssue);
                relinkItem.Visible = currentIssue.SourceType == IssueSourceType.Clash;
                relinkItem.Enabled = canEditMeta;
                setStatusItem.Enabled = canChangeStatus;
                setPriorityItem.Enabled = canEditMeta;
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
            _issueCardList.ContextMenuStrip = _issueContextMenu;
        }

        private void DisposeIssueContextMenu()
        {
            if (_issueContextMenu != null)
            {
                _issueContextMenu.Dispose();
                _issueContextMenu = null;
            }

            if (_viewpointBadgeContextMenu != null)
            {
                _viewpointBadgeContextMenu.Dispose();
                _viewpointBadgeContextMenu = null;
            }

            _badgeTargetIssue = null;
        }

        private bool TryGetBadgeIssueAtCursor(Control sourceControl, out Issue issue)
        {
            issue = null;
            if (sourceControl == null)
            {
                return false;
            }

            var clientPoint = sourceControl.PointToClient(System.Windows.Forms.Cursor.Position);
            if (sourceControl == _issuesGrid)
            {
                return TryHitGridViewpointButton(clientPoint, out _, out issue);
            }

            if (sourceControl == _issueCardList)
            {
                return _issueCardList.TryHitViewpointButton(clientPoint, out issue);
            }

            return false;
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
                Loc.Text("Filter by status", "กรองตามสถานะ"),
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
                Loc.Get("Grid.Status"),
                _selectedStatuses.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void PriorityFilter_Click(object sender, EventArgs e)
        {
            var options = Enum.GetValues(typeof(IssuePriority))
                .Cast<IssuePriority>()
                .Select(priority => new FilterOption<IssuePriority>(
                    priority,
                    Loc.Priority(priority)))
                .ToList();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by priority", "กรองตามความสำคัญ"),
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
                Loc.Get("Grid.Priority"),
                _selectedPriorities.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void AssigneeFilter_Click(object sender, EventArgs e)
        {
            var options = GetAssigneeFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by assignee", "กรองตามผู้รับผิดชอบ"),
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
                Loc.Get("Grid.Assignee"),
                _selectedAssignees.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void DueFilter_Click(object sender, EventArgs e)
        {
            var options = GetDueDateFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by due date", "กรองตามกำหนดเสร็จ"),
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
                Loc.Text("Due", "กำหนดเสร็จ"),
                _selectedDueFilters.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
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
                Loc.Text("Filter by source", "กรองตามแหล่งที่มา"),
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
                Loc.Get("Grid.Source"),
                _selectedSources.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void TypeFilter_Click(object sender, EventArgs e)
        {
            var options = GetTypeFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by issue type", "กรองตามประเภทประเด็น"),
                options,
                _selectedTypes);
            if (selected == null)
            {
                return;
            }

            _selectedTypes.Clear();
            foreach (var typeValue in selected)
            {
                _selectedTypes.Add(typeValue);
            }

            UpdateFilterButtonText(
                _typeFilter,
                Loc.Get("Detail.Type"),
                _selectedTypes.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void RootCauseFilter_Click(object sender, EventArgs e)
        {
            var options = GetRootCauseFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by root cause", "กรองตามสาเหตุหลัก (Root cause)"),
                options,
                _selectedRootCauses);
            if (selected == null)
            {
                return;
            }

            _selectedRootCauses.Clear();
            foreach (var rootCauseValue in selected)
            {
                _selectedRootCauses.Add(rootCauseValue);
            }

            UpdateFilterButtonText(
                _rootCauseFilter,
                Loc.Get("Detail.RootCause"),
                _selectedRootCauses.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void VisibilityFilter_Click(object sender, EventArgs e)
        {
            var options = GetVisibilityFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by visibility", "กรองตามสถานะการเผยแพร่"),
                options,
                _selectedVisibility);
            if (selected == null)
            {
                return;
            }

            _selectedVisibility.Clear();
            foreach (var vis in selected)
            {
                _selectedVisibility.Add(vis);
            }

            UpdateFilterButtonText(
                _visibilityFilter,
                Loc.Get("Detail.Visibility"),
                _selectedVisibility.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void WatchersFilter_Click(object sender, EventArgs e)
        {
            var options = GetWatcherFilterOptions();
            var selected = ShowMultiSelectDialog(
                this,
                Loc.Text("Filter by watcher", "กรองตามผู้ติดตาม"),
                options,
                _selectedWatchers);
            if (selected == null)
            {
                return;
            }

            _selectedWatchers.Clear();
            foreach (var watcher in selected)
            {
                _selectedWatchers.Add(watcher);
            }

            UpdateFilterButtonText(
                _watchersFilter,
                Loc.Get("Detail.Watchers"),
                _selectedWatchers.Count,
                options.Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
            OnManualFilterChanged();
            ApplyFilters();
        }

        private IList<FilterOption<string>> GetTypeFilterOptions()
        {
            var values = new HashSet<string>(
                IssueTypePresets.AllTypes.Concat(_allIssues
                    .Select(i => i.IssueType ?? string.Empty)
                    .Where(t => !string.IsNullOrWhiteSpace(t))),
                StringComparer.OrdinalIgnoreCase);

            var options = new List<FilterOption<string>>
            {
                new FilterOption<string>(string.Empty, Loc.Get("Common.Unspecified"))
            };
            foreach (var t in values.OrderBy(v => Loc.IssueTypeLabel(v), StringComparer.CurrentCultureIgnoreCase))
            {
                options.Add(new FilterOption<string>(t, Loc.IssueTypeLabel(t)));
            }
            return options;
        }

        private IList<FilterOption<string>> GetRootCauseFilterOptions()
        {
            var values = new HashSet<string>(
                IssueRootCausePresets.All.Concat(_allIssues
                    .Select(i => Loc.RootCauseCanonicalFromInput(i.RootCause))
                    .Where(rc => !string.IsNullOrWhiteSpace(rc))),
                StringComparer.OrdinalIgnoreCase);

            var options = new List<FilterOption<string>>
            {
                new FilterOption<string>(string.Empty, Loc.Get("Common.Unspecified"))
            };
            foreach (var rc in values.OrderBy(v => Loc.RootCausePresetLabel(v), StringComparer.CurrentCultureIgnoreCase))
            {
                options.Add(new FilterOption<string>(rc, Loc.RootCausePresetLabel(rc)));
            }
            return options;
        }

        private static IList<FilterOption<bool>> GetVisibilityFilterOptions()
        {
            return new List<FilterOption<bool>>
            {
                new FilterOption<bool>(true, Loc.Get("Visibility.Published")),
                new FilterOption<bool>(false, Loc.Get("Visibility.Draft"))
            };
        }

        private IList<FilterOption<string>> GetWatcherFilterOptions()
        {
            var dirDoc = TeamDirectoryService.Load(TeamDirectoryScope);
            var members = dirDoc?.Members ?? new List<TeamMemberEntry>();
            WatcherDisciplineResolver.GetDisciplineOptions(dirDoc, out var populatedDisciplines, out _);
            var quickGroups = WatcherDisciplineResolver.GetQuickGroupOptions(members);

            var groupTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var memberNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var opt in populatedDisciplines)
            {
                groupTags.Add(WatcherDisciplineResolver.FormatTag(opt.Code));
            }

            foreach (var qg in quickGroups)
            {
                if (qg.MemberCount > 0)
                {
                    groupTags.Add(WatcherDisciplineResolver.FormatTag(qg.Code));
                }
            }

            foreach (var w in _allIssues.SelectMany(i => i.Watchers ?? Array.Empty<string>()))
            {
                if (string.IsNullOrWhiteSpace(w))
                {
                    continue;
                }

                if (WatcherDisciplineResolver.TryParseGroupToken(w, out var code))
                {
                    groupTags.Add(WatcherDisciplineResolver.FormatTag(code));
                }
                else
                {
                    memberNames.Add(w.Trim());
                }
            }

            foreach (var m in members)
            {
                if (!string.IsNullOrWhiteSpace(m?.DisplayName))
                {
                    memberNames.Add(m.DisplayName.Trim());
                }
            }

            var options = new List<FilterOption<string>>
            {
                new FilterOption<string>(string.Empty, Loc.Get("Common.None"))
            };
            foreach (var tag in groupTags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                options.Add(new FilterOption<string>(tag, tag));
            }

            foreach (var w in memberNames.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
            {
                options.Add(new FilterOption<string>(w, w));
            }
            return options;
        }

        private IReadOnlyList<string> GetKnownTeamMembers()
        {
            var dirNames = TeamDirectoryService.Load(TeamDirectoryScope).Members
                .Select(m => m.DisplayName)
                .Where(n => !string.IsNullOrWhiteSpace(n));
            return Issue.NormalizeWatchers(
                _availableAssignees
                    .Concat(_allIssues.SelectMany(i => i.Watchers ?? Array.Empty<string>()))
                    .Concat(dirNames));
        }

        private void QuickPublishIssue(Issue issue)
        {
            if (issue == null || _database == null || issue.IsPublished || !EnsureDatabaseWritable())
            {
                return;
            }

            if (!CanCurrentUserPublishDraft(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins or the creator of this Draft issue can publish it.",
                        "เฉพาะ Team Admin หรือผู้สร้างฉบับร่าง (Draft) นี้เท่านั้นที่สามารถเผยแพร่ได้"),
                    Loc.Get("Action.Publish"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            RunStorageAction(() =>
            {
                issue.SetPublished(true);
                _database.Update(issue);
                ReloadIssues();
            });
        }

        private static string FormatSourceDisplayName(IssueSourceType sourceType)
        {
            return Loc.Source(sourceType);
        }

        private static IList<FilterOption<DueDateFilterOption>> GetDueDateFilterOptions()
        {
            return new List<FilterOption<DueDateFilterOption>>
            {
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.Overdue,
                    Loc.Text("Overdue (Past due & active)", "เกินกำหนด (ยังไม่ปิดงาน)")),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.DueToday,
                    Loc.Get("Filter.DueToday")),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.DueThisWeek,
                    Loc.Get("Filter.DueNext7Days")),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.Upcoming,
                    Loc.Text("Upcoming (After 7 days)", "กำหนดถัดไป (มากกว่า 7 วัน)")),
                new FilterOption<DueDateFilterOption>(
                    DueDateFilterOption.NoDueDate,
                    Loc.Get("Filter.DueNoDate"))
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
                        Text = Loc.Text("Selecting nothing shows every value.", "หากไม่เลือกเลย จะแสดงทุกรายการ"),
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
                    Text = Loc.Text("Apply", "ตกลง"),
                    DialogResult = DialogResult.OK
                };
                UiTheme.StylePrimaryButton(applyButton);
                applyButton.Margin = new Padding(0, 4, 6, 4);
                var cancelButton = new Button
                {
                    Text = Loc.Get("Common.Cancel"),
                    DialogResult = DialogResult.Cancel
                };
                UiTheme.StyleActionButton(cancelButton);
                cancelButton.Margin = new Padding(0, 4, 0, 4);
                var clearButton = new Button { Text = Loc.Text("Clear", "ล้าง") };
                UiTheme.StyleFilterButton(clearButton, false);
                var selectAllButton = new Button { Text = Loc.Text("Select all", "เลือกทั้งหมด") };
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

                if (checkedList.CheckedItems.Count == checkedList.Items.Count)
                    return Array.Empty<T>();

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
                new FilterOption<string>(string.Empty, Loc.Get("Common.Unassigned"))
            };
            options.AddRange(_availableAssignees.Concat(_selectedAssignees.Where(a => !string.IsNullOrEmpty(a)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(assignee =>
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

            grid.DataError += (sender, args) => args.ThrowException = false;
            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Select",
                HeaderText = string.Empty,
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 34,
                MinimumWidth = 34,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                ToolTipText = Loc.Get("Batch.SelectAllTooltip")
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Issue ID",
                HeaderText = Loc.Get("Grid.IssueId"),
                DataPropertyName = nameof(Issue.DisplayId),
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(new DataGridViewImageColumn
            {
                Name = "Thumbnail",
                HeaderText = Loc.Get("Grid.Image"),
                ValueType = typeof(Image),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 82,
                ToolTipText = ThumbnailToolTip(),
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
                HeaderText = Loc.Get("Grid.Status"),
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
                HeaderText = Loc.Get("Grid.Priority"),
                ValueType = typeof(IssuePriority),
                DataSource = Enum.GetValues(typeof(IssuePriority))
                    .Cast<IssuePriority>()
                    .Select(priority => new KeyValuePair<IssuePriority, string>(
                        priority,
                        Loc.Priority(priority)))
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
                HeaderText = Loc.Get("Grid.Assignee"),
                ValueType = typeof(string),
                DataSource = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>(string.Empty, Loc.Get("Common.Unassigned"))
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
                HeaderText = Loc.Get("Grid.DueDate"),
                ValueType = typeof(DateTime),
                DefaultCellStyle =
                {
                    Format = "d",
                    NullValue = Loc.Get("Common.None")
                },
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
            grid.Columns.Add(CreateColumn("Source", "SourceType", DataGridViewAutoSizeColumnMode.AllCells));
            ApplyIssuesGridLocalization(grid);
            grid.DataSource = null;
            return grid;
        }

        private static string GetColumnDisplayName(string canonicalName)
        {
            switch (canonicalName)
            {
                case "Issue ID":
                    return Loc.Get("Grid.IssueId");
                case "Thumbnail":
                    return Loc.Get("Grid.Image");
                case "Title":
                    return Loc.Get("Grid.Title");
                case "Level":
                    return Loc.Get("Grid.Level");
                case "Location":
                    return Loc.Get("Grid.Location");
                case "Status":
                    return Loc.Get("Grid.Status");
                case "Priority":
                    return Loc.Get("Grid.Priority");
                case "Assignee":
                    return Loc.Get("Grid.Assignee");
                case "Due date":
                    return Loc.Get("Grid.DueDate");
                case "Source":
                    return Loc.Get("Grid.Source");
                case "Updated":
                    return Loc.Get("Menu.View.SortUpdated");
                case "Created":
                    return Loc.Get("Menu.View.SortCreated");
                default:
                    return canonicalName;
            }
        }

        private static void ApplyIssuesGridLocalization(DataGridView grid)
        {
            if (grid == null)
            {
                return;
            }

            foreach (DataGridViewColumn column in grid.Columns)
            {
                column.HeaderText = GetColumnDisplayName(column.Name);
            }

            if (grid.Columns.Contains("Thumbnail"))
            {
                grid.Columns["Thumbnail"].ToolTipText = ThumbnailToolTip();
            }

            if (grid.Columns.Contains("Status"))
            {
                var statusColumn = (DataGridViewComboBoxColumn)grid.Columns["Status"];
                statusColumn.DataSource = Enum.GetValues(typeof(IssueStatus))
                    .Cast<IssueStatus>()
                    .Select(status => new KeyValuePair<IssueStatus, string>(
                        status,
                        IssueStatusDisplay.GetDisplayName(status)))
                    .ToList();
            }

            if (grid.Columns.Contains("Priority"))
            {
                var priorityColumn = (DataGridViewComboBoxColumn)grid.Columns["Priority"];
                priorityColumn.DataSource = Enum.GetValues(typeof(IssuePriority))
                    .Cast<IssuePriority>()
                    .Select(priority => new KeyValuePair<IssuePriority, string>(
                        priority,
                        Loc.Priority(priority)))
                    .ToList();
            }

            if (grid.Columns.Contains("Due date"))
            {
                grid.Columns["Due date"].DefaultCellStyle.NullValue = Loc.Get("Common.None");
            }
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
            if (_issuesGrid.Columns.Contains("Select"))
            {
                _issuesGrid.Columns["Select"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                _issuesGrid.Columns["Select"].Width = 34;
            }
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

        private void IssuesGrid_CellClick(
            object sender,
            DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0
                || e.ColumnIndex < 0
                || _issuesGrid.Columns[e.ColumnIndex].Name != "Select")
            {
                return;
            }

            var issue = _issuesGrid.Rows[e.RowIndex].DataBoundItem as Issue;
            if (issue != null)
            {
                ToggleIssueChecked(issue.Id);
            }
        }

        private void IssuesGrid_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var hit = _issuesGrid.HitTest(e.X, e.Y);
            if (hit.Type != DataGridViewHitTestType.Cell
                || _issuesGrid.Columns[hit.ColumnIndex].Name != "Thumbnail"
                || TryHitGridViewpointButton(e.Location, out _, out _))
            {
                return;
            }

            var issue = _issuesGrid.Rows[hit.RowIndex].DataBoundItem as Issue;
            if (issue != null)
            {
                OpenIssueImages(issue, true);
            }
        }

        private static string ThumbnailToolTip() => Loc.Text(
            "Click ↗ to open the saved view and locate its linked clash. Double-click the image to open snapshots.",
            "คลิก ↗ เพื่อไปยังมุมมองและชี้แถว Clash ที่ผูกไว้ ดับเบิลคลิกภาพเพื่อดูรูปทั้งหมด");

        private void ViewpointBadge_MouseDown(object sender, MouseEventArgs e)
        {
            _pressedViewpointIssue = null;
            if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
            if (sender == _issuesGrid)
                TryHitGridViewpointButton(e.Location, out _, out _pressedViewpointIssue);
            else
                _issueCardList.TryHitViewpointButton(e.Location, out _pressedViewpointIssue);
        }

        private void IssuesGrid_MouseUp(object sender, MouseEventArgs e)
        {
            var pressed = _pressedViewpointIssue;
            _pressedViewpointIssue = null;
            if (e.Button != MouseButtons.Left
                || pressed == null
                || _database == null
                || _issuesGrid.IsCurrentCellInEditMode)
            {
                return;
            }

            if (!TryHitGridViewpointButton(e.Location, out _, out var viewpointIssue) || viewpointIssue != pressed)
            {
                return;
            }

            NavigateFromViewpointBadge(viewpointIssue);
        }

        private void IssuesGrid_MouseMove(object sender, MouseEventArgs e)
        {
            var hit = TryHitGridViewpointButton(e.Location, out var rowIndex, out _);
            var nextHover = hit ? rowIndex : -1;
            if (_hoveredGridViewpointRow != nextHover)
            {
                var prevHover = _hoveredGridViewpointRow;
                _hoveredGridViewpointRow = nextHover;
                InvalidateGridThumbnailCell(prevHover);
                InvalidateGridThumbnailCell(nextHover);
            }

            var targetCursor = hit ? Cursors.Hand : Cursors.Default;
            if (_issuesGrid.Cursor != targetCursor)
            {
                _issuesGrid.Cursor = targetCursor;
            }
        }

        private void IssuesGrid_MouseLeave(object sender, EventArgs e)
        {
            if (_hoveredGridViewpointRow >= 0)
            {
                var prevHover = _hoveredGridViewpointRow;
                _hoveredGridViewpointRow = -1;
                InvalidateGridThumbnailCell(prevHover);
            }

            if (_issuesGrid.Cursor != Cursors.Default)
            {
                _issuesGrid.Cursor = Cursors.Default;
            }
        }

        private void InvalidateGridThumbnailCell(int rowIndex)
        {
            if (rowIndex < 0
                || rowIndex >= _issuesGrid.Rows.Count
                || !_issuesGrid.Columns.Contains("Thumbnail"))
            {
                return;
            }

            _issuesGrid.InvalidateCell(_issuesGrid.Columns["Thumbnail"].Index, rowIndex);
        }

        private bool TryHitGridViewpointButton(Point location, out int rowIndex, out Issue issue)
        {
            rowIndex = -1;
            issue = null;
            var hit = _issuesGrid.HitTest(location.X, location.Y);
            if (hit.Type != DataGridViewHitTestType.Cell
                || hit.RowIndex < 0
                || hit.RowIndex >= _issuesGrid.Rows.Count
                || hit.ColumnIndex < 0
                || _issuesGrid.Columns[hit.ColumnIndex].Name != "Thumbnail")
            {
                return false;
            }

            var candidate = _issuesGrid.Rows[hit.RowIndex].DataBoundItem as Issue;
            if (!IssueViewpointNavigation.CanNavigateToIssueViewpoint(candidate))
            {
                return false;
            }

            var cellBounds = _issuesGrid.GetCellDisplayRectangle(hit.ColumnIndex, hit.RowIndex, false);
            Rectangle badgeRect;
            using (var graphics = _issuesGrid.CreateGraphics())
            {
                badgeRect = GetGridThumbnailViewpointBadgeRect(cellBounds, graphics, candidate, out _);
            }

            if (badgeRect.IsEmpty || !badgeRect.Contains(location))
            {
                return false;
            }

            rowIndex = hit.RowIndex;
            issue = candidate;
            return true;
        }

        private void IssueCardList_DoubleClick(object sender, MouseEventArgs e)
        {
            var clientPoint = e.Location;
            if (e.Button != MouseButtons.Left || !_issueCardList.HasItemAt(clientPoint)
                || _issueCardList.TryHitCheckBox(clientPoint, out _)
                || _issueCardList.TryHitViewpointButton(clientPoint, out _))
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

        private string GetIssuePrimaryImagePath(Guid issueId)
        {
            if (_imageService == null || issueId == Guid.Empty)
            {
                return null;
            }

            try
            {
                var primaryImage = _imageService.GetIssueImages(issueId).FirstOrDefault();
                if (primaryImage == null)
                {
                    return null;
                }

                var imagePath = _imageService.GetImagePath(primaryImage);
                return !string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath) ? imagePath : null;
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                return null;
            }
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
            _hoveredGridViewpointRow = -1;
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
                row.Cells["Assignee"].Value = _availableAssignees.FirstOrDefault(name =>
                    string.Equals(name, issue.Assignee, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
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

        private void IssuesGrid_CellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0)
            {
                return;
            }

            var columnName = _issuesGrid.Columns[e.ColumnIndex].Name;
            if (columnName != "Status"
                && columnName != "Priority"
                && columnName != "Assignee"
                && columnName != "Due date"
                && columnName != "Level"
                && columnName != "Location")
            {
                return;
            }

            if (!IsDatabaseWritableForUser())
            {
                e.Cancel = true;
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = IsCloudPullOnlyViewer()
                        ? Loc.Get("CloudPicker.ViewerBannerTitle")
                        : Loc.Format("Storage.ReadOnlyBlocked", _database?.ReadOnlyReason ?? string.Empty);
                }
                return;
            }

            var issue = _issuesGrid.Rows[e.RowIndex].DataBoundItem as Issue;
            if (columnName == "Status")
            {
                if (!CanCurrentUserChangeIssueStatus(issue))
                {
                    e.Cancel = true;
                    if (_statusInfoLabel != null)
                    {
                        _statusInfoLabel.Text = Loc.Text(
                            "Status locked: only Team Admins, the assigned Assignee, or the Draft creator can change Status.",
                            "ล็อกการเปลี่ยนสถานะ: เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft เท่านั้นที่แก้ได้");
                    }
                }

                return;
            }

            if (!CanCurrentUserEditIssueMetadata(issue))
            {
                e.Cancel = true;
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Text(
                        "Editing locked: only Team Admins, the assigned Assignee, or the Draft creator can edit issue fields.",
                        "ล็อกการแก้ไข: เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft เท่านั้นที่แก้ข้อมูลได้");
                }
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

            void RevertRowCells()
            {
                row.Cells["Status"].Value = issue.Status;
                row.Cells["Priority"].Value = issue.Priority;
                row.Cells["Assignee"].Value = _availableAssignees.FirstOrDefault(name =>
                    string.Equals(name, issue.Assignee, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                row.Cells["Due date"].Value = issue.DueDate.HasValue
                    ? (object)issue.DueDate.Value.Date
                    : null;
                row.Cells["Level"].Value = issue.Level;
                row.Cells["Location"].Value = issue.Location;
            }

            if (!IsDatabaseWritableForUser())
            {
                RevertRowCells();
                return;
            }

            var status = (IssueStatus)statusValue;
            if (issue.Status != status && !CanCurrentUserChangeIssueStatus(issue))
            {
                row.Cells["Status"].Value = issue.Status;
                return;
            }
            var priority = (IssuePriority)priorityValue;
            if (string.Equals(issue.Assignee, assigneeValue, StringComparison.OrdinalIgnoreCase))
                assigneeValue = issue.Assignee;
            var dueDate = dueDateValue is DateTime
                ? (DateTime?)((DateTime)dueDateValue).Date
                : null;
            var metadataChanged = issue.Priority != priority
                || !string.Equals(issue.Assignee, assigneeValue, StringComparison.Ordinal)
                || issue.DueDate != dueDate
                || !string.Equals(issue.Level, levelValue, StringComparison.Ordinal)
                || !string.Equals(issue.Location, locationValue, StringComparison.Ordinal);
            if (metadataChanged && !CanCurrentUserEditIssueMetadata(issue))
            {
                RevertRowCells();
                return;
            }
            if (issue.Status == status && !metadataChanged)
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
                issue.PinZ,
                issue.IssueType,
                issue.IssueSubtype,
                issue.StartDate,
                issue.IsPublished,
                issue.Watchers,
                issue.CustomFieldValues,
                issue.CoordinateMode,
                issue.PinMetersX,
                issue.PinMetersY,
                issue.PinMetersZ,
                issue.CameraPose,
                issue.ElementRefs);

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
            ReloadIssues(null);
        }

        public void ReloadIssues(Guid? preferredIssueId)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ReloadIssues(preferredIssueId)));
                return;
            }

            if (_database == null)
            {
                _suppressSelectionUpdates = true;
                _issueCardList.BeginUpdate();
                try
                {
                    _issuesGrid.DataSource = null;
                    _issueCardList.DataSource = null;
                    _bindingSource.DataSource = null;
                }
                finally
                {
                    _issueCardList.EndUpdate();
                    _suppressSelectionUpdates = false;
                }

                _allIssues = new List<Issue>();
                _commentCounts = new Dictionary<Guid, int>();
                _recentActivities = new List<TeamActivityItem>();
                _latestActivityByIssue = new Dictionary<Guid, IssueLatestActivitySummary>();
                _activityReadStore = null;
                UpdateActivityButtonBadge();
                _customFieldDefinitions = new List<CustomFieldDefinition>();
                _attachmentCounts = new Dictionary<Guid, int>();
                _savedFilterViews = new List<SavedFilterView>();
                _checkedIssueIds.Clear();
                _countLabel.Text = Loc.Format("Status.IssueCountMany", 0);
                _issueCardList.Invalidate();
                RefreshSavedViewsBar();
                UpdateBatchBarState();
                ShowSelectedIssue();
                return;
            }

            var currentIssue = _bindingSource.Current as Issue;
            var selectedIssueId = preferredIssueId ?? (currentIssue != null ? currentIssue.Id : (Guid?)null);

            RunStorageAction(() =>
            {
                _isReloadingIssues = true;
                try
                {
                    var issues = _database.GetAll();
                    _commentCounts = _database.GetCommentCounts();
                    _customFieldDefinitions = _database.GetCustomFieldDefinitions(activeOnly: true);
                    _attachmentCounts = _database.GetAttachmentCounts();
                    _savedFilterViews = _database.GetSavedFilterViews();
                    EnsureActivityReadStore();
                    _recentActivities = _database.GetRecentTeamActivity(300);
                    _latestActivityByIssue = _database.GetLatestActivityByIssue(_recentActivities);
                    var validIds = new HashSet<Guid>(issues.Select(item => item.Id));
                    _checkedIssueIds.RemoveWhere(id => !validIds.Contains(id));
                    _allIssues = issues;
                    LoadIssueThumbnails(_allIssues);
                    RefreshAssigneeFilter();
                    if (preferredIssueId.HasValue
                        && validIds.Contains(preferredIssueId.Value)
                        && !GetFilteredIssues().Any(item => item.Id == preferredIssueId.Value))
                    {
                        ResetFiltersSilently();
                    }

                    ApplyFilters(selectedIssueId);
                    RefreshSavedViewsBar();
                    UpdateActivityButtonBadge();
                    if (_presenterForm != null && !_presenterForm.IsDisposed)
                    {
                        _presenterForm.RefreshCurrentList();
                    }
                }
                finally
                {
                    _isReloadingIssues = false;
                }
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
            var pressed = _pressedViewpointIssue;
            _pressedViewpointIssue = null;
            if (e.Button != MouseButtons.Left || _database == null)
            {
                return;
            }

            if (_issueCardList.TryHitCheckBox(e.Location, out var checkedIssue))
            {
                ToggleIssueChecked(checkedIssue.Id);
                return;
            }

            if (_issueCardList.TryHitViewpointButton(e.Location, out var viewpointIssue))
            {
                if (viewpointIssue == pressed) NavigateFromViewpointBadge(viewpointIssue);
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
            if (issue == null || _database == null || !EnsureDatabaseWritable())
            {
                return;
            }

            if (isStatusPill && !CanCurrentUserChangeIssueStatus(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can change this issue's Status.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่สามารถเปลี่ยนสถานะได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (!isStatusPill && !CanCurrentUserEditIssueMetadata(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can change this issue's Priority.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่สามารถเปลี่ยนความสำคัญได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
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
                    var item = new ToolStripMenuItem(Loc.Priority(targetPriority))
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

            if (newStatus.HasValue && newStatus.Value != issue.Status && !CanCurrentUserChangeIssueStatus(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can change this issue's Status.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่สามารถเปลี่ยนสถานะได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (newPriority.HasValue && newPriority.Value != issue.Priority && !CanCurrentUserEditIssueMetadata(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can change this issue's Priority.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่สามารถเปลี่ยนความสำคัญได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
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
                issue.PinZ,
                issue.IssueType,
                issue.IssueSubtype,
                issue.StartDate,
                issue.IsPublished,
                issue.Watchers,
                issue.CustomFieldValues,
                issue.CoordinateMode,
                issue.PinMetersX,
                issue.PinMetersY,
                issue.PinMetersZ,
                issue.CameraPose,
                issue.ElementRefs);
            SaveIssueGridChanges(updatedIssue);
        }

        private void PostCommentButton_Click(object sender, EventArgs e)
        {
            if (_database == null || !EnsureDatabaseWritable())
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
                    _database.AddComment(issue.Id, body, Loc.ResolveActorName());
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
            var dirNames = TeamDirectoryService.Load(TeamDirectoryScope).Members
                .Select(m => m.DisplayName)
                .Where(n => !string.IsNullOrWhiteSpace(n));
            var assignees = _allIssues
                .Select(issue => issue.Assignee)
                .Concat(dirNames)
                .Where(assignee => !string.IsNullOrWhiteSpace(assignee))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(assignee => assignee, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _availableAssignees = assignees;
            RefreshAssigneeColumnOptions();
            UpdateFilterButtonText(
                _assigneeFilter,
                Loc.Get("Grid.Assignee"),
                _selectedAssignees.Count,
                GetAssigneeFilterOptions().Count);
            UpdateFiltersOverflowLayout(GetCurrentResponsiveWidth());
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
                        Loc.Text(
                            "Please open a Navisworks model before opening Dashboard.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนเปิดแดชบอร์ด"),
                        Loc.Get("Common.AppTitle"),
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

            using (var dashboard = new DashboardForm(issues, _modelDisplayName, TeamDirectoryScope))
            {
                dashboard.ShowDialog(this);
            }
        }

        private void PresentButton_Click(object sender, EventArgs e)
        {
            OpenPresenterMode(null);
        }

        private void OpenPresenterMode(Guid? startIssueId = null)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before starting Presentation Mode.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนเริ่มโหมดนำเสนอประชุม"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            if (_presenterForm != null && !_presenterForm.IsDisposed)
            {
                _presenterForm.RefreshCurrentList(startIssueId, triggerNavigate: startIssueId.HasValue);
                if (!(_presenterForm.Visible))
                {
                    _presenterForm.PositionNearControl(this);
                    _presenterForm.Show(FindForm());
                }
                _presenterForm.BringToFront();
                return;
            }

            _presenterForm = new MeetingPresenterForm(
                getIssues: () => (_bindingSource?.DataSource as IEnumerable<Issue>)?.ToList() ?? SortIssues(GetFilteredIssues()).ToList(),
                navigateAndIsolate: NavigatePresenterToIssue,
                isolateOnlyAction: IsolatePresenterIssue,
                canChangeStatus: issue => issue != null && IsDatabaseWritableForUser() && CanCurrentUserChangeIssueStatus(issue),
                tryUpdateStatus: (issue, status) =>
                {
                    if (issue == null || _database == null || !EnsureDatabaseWritable() || !CanCurrentUserChangeIssueStatus(issue))
                    {
                        return false;
                    }
                    QuickUpdateIssueStatusOrPriority(issue, status, null);
                    return true;
                },
                tryPostComment: (issue, note) =>
                {
                    if (issue == null || _database == null || !EnsureDatabaseWritable() || string.IsNullOrWhiteSpace(note))
                    {
                        return false;
                    }
                    RunStorageAction(() =>
                    {
                        try
                        {
                            _database.AddComment(issue.Id, note.Trim(), Loc.ResolveActorName());
                        }
                        finally
                        {
                            ReloadIssues(issue.Id);
                        }
                    });
                    return true;
                },
                getImageCount: issue => (issue == null || _imageService == null) ? 0 : _imageService.GetIssueImages(issue.Id).Count,
                openImagesOrCompare: OpenPresenterCompareOrImages,
                isReadOnly: () => !IsDatabaseWritableForUser(),
                startIssueId: startIssueId);

            _presenterForm.FormClosed += (s, args) => { _presenterForm = null; };
            _presenterForm.PositionNearControl(this);
            _presenterForm.Show(FindForm());
        }

        private void SelectIssueInList(Guid issueId)
        {
            if (_bindingSource?.DataSource is IList<Issue> list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].Id == issueId)
                    {
                        if (_bindingSource.Position != i)
                        {
                            _bindingSource.Position = i;
                        }
                        SyncCardListSelection();
                        ScrollSelectionIntoView(i);
                        ShowSelectedIssue();
                        break;
                    }
                }
            }
        }

        private void NavigatePresenterToIssue(Issue issue, bool isolate)
        {
            if (issue == null)
            {
                return;
            }

            SelectIssueInList(issue.Id);
            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            var appliedSavedViewpoint = false;
            if (Guid.TryParse(issue.ViewpointReference, out var viewpointId))
            {
                try
                {
                    var savedViewpoint = document.SavedViewpoints.ResolveGuid(viewpointId) as SavedViewpoint;
                    if (savedViewpoint != null && document.ActiveView != null)
                    {
                        if (_clashHighlightService.HasActiveOverride && _clashHighlightService.ActiveIssueId != issue.Id)
                        {
                            _clashHighlightService.Clear(document);
                            UpdateClashOverrideButtons(issue);
                        }

                        document.SavedViewpoints.CurrentSavedViewpoint = savedViewpoint;
                        document.ActiveView.CopyViewpointFrom(savedViewpoint.Viewpoint, ViewChange.JumpCut);
                        appliedSavedViewpoint = true;
                    }
                }
                catch
                {
                }
            }

            if (!appliedSavedViewpoint)
            {
                TryApplyIssueCameraFallback(issue, document);
            }

            if (isolate && ClashHighlightService.CanHighlightIssue(issue))
            {
                try
                {
                    var mode = Loc.GetCurrentSettings().DefaultClashIsolateMode;
                    _clashHighlightService.ApplyState(
                        document,
                        issue,
                        highlight: false,
                        isolate: true,
                        isolateMode: mode,
                        out _);
                    UpdateClashOverrideButtons(issue);
                }
                catch
                {
                }
            }
            else if (!isolate && _clashHighlightService.HasActiveOverride)
            {
                try
                {
                    _clashHighlightService.Clear(document);
                    UpdateClashOverrideButtons(issue);
                }
                catch
                {
                }
            }
        }

        private void IsolatePresenterIssue(Issue issue)
        {
            if (issue == null || !ClashHighlightService.CanHighlightIssue(issue))
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            try
            {
                var mode = Loc.GetCurrentSettings().DefaultClashIsolateMode;
                _clashHighlightService.ApplyState(
                    document,
                    issue,
                    highlight: false,
                    isolate: true,
                    isolateMode: mode,
                    out _);
                UpdateClashOverrideButtons(issue);
            }
            catch
            {
            }
        }

        private void OpenPresenterCompareOrImages(Issue issue)
        {
            if (issue == null || _database == null || _imageService == null)
            {
                return;
            }

            var images = _imageService.GetIssueImages(issue.Id);
            if (images.Count >= 2)
            {
                var canApprove = !_database.IsReadOnly
                    && CanCurrentUserChangeIssueStatus(issue)
                    && issue.Status != IssueStatus.Closed;
                var approveClose = false;
                _openModalDialogCount++;
                try
                {
                    using (var dialog = new BeforeAfterImageCompareForm(issue, images, _imageService, canApprove))
                    {
                        dialog.ShowDialog(this);
                        approveClose = dialog.ApproveAndCloseRequested;
                    }
                }
                finally
                {
                    _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                }

                if (approveClose && canApprove)
                {
                    QuickUpdateIssueStatusOrPriority(issue, IssueStatus.Closed, null);
                }
                return;
            }

            OpenIssueImages(issue, viewOnly: _database.IsReadOnly);
        }

        private void RefreshAutoVerifyBanner(bool resetDismiss)
        {
            if (resetDismiss)
            {
                _autoVerifyDismissed = false;
            }

            var document = GetActiveDocumentForModel(false);
            if (_database == null || document == null || document.IsClear)
            {
                _autoVerifyCandidates = null;
                UpdateAutoVerifyBannerUi();
                return;
            }

            try
            {
                _autoVerifyCandidates = ClashAutoVerifyService.FindResolvedOpenIssues(
                    document,
                    _database,
                    CanCurrentUserChangeIssueStatus,
                    requirePhotoDefaultSelection: true);
            }
            catch
            {
                _autoVerifyCandidates = null;
            }

            UpdateAutoVerifyBannerUi();
        }

        private void OpenAutoVerifyDialog()
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before verifying resolved clashes.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนตรวจสอบ Clash ที่แก้ไขแล้ว"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            var document = GetActiveDocumentForModel(false);
            if (document == null || document.IsClear)
            {
                return;
            }

            var candidates = ClashAutoVerifyService.FindResolvedOpenIssues(
                document,
                _database,
                CanCurrentUserChangeIssueStatus,
                requirePhotoDefaultSelection: true);
            _autoVerifyCandidates = candidates;
            UpdateAutoVerifyBannerUi();

            if (candidates.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Get("AutoVerify.NoCandidates"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            try
            {
                using (var dialog = new AutoVerifyClashForm(_database, _imageService, candidates))
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK && dialog.ClosedCount > 0)
                    {
                        foreach (var closed in dialog.ClosedIssues)
                        {
                            TrySyncIssueToClashDetective(closed);
                        }

                        ReloadIssues();
                        RefreshAutoVerifyBanner(resetDismiss: true);

                        if (_statusInfoLabel != null)
                        {
                            _statusInfoLabel.Text = Loc.Format("AutoVerify.ClosedSummary", dialog.ClosedCount);
                        }

                        var coordinator = _oneDriveSyncCoordinator;
                        if (coordinator != null)
                        {
                            System.Threading.Tasks.Task.Run(() =>
                            {
                                try { coordinator.SyncNow(false); }
                                catch { }
                            });
                        }
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
            }
        }

        private void ActivityButton_Click(object sender, EventArgs e)
        {
            ToggleActivityPopover();
        }

        private void ToggleActivityPopover()
        {
            if (IsControlDisposingOrDisposed() || _activityBellButton == null)
            {
                return;
            }

            if (_activityPopoverHost != null && _activityPopoverHost.ShouldSuppressReopenToggle(_activityBellButton))
            {
                return;
            }

            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before opening Team Activity Center.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนเปิดดูความเคลื่อนไหวของทีม"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            try
            {
                IList<TeamActivityItem> activities = null;
                IList<Issue> allIssues = null;
                RunStorageAction(() =>
                {
                    EnsureActivityReadStore();
                    activities = _database.GetRecentTeamActivity(300);
                    allIssues = _database.GetAll();
                    _recentActivities = activities;
                    _latestActivityByIssue = _database.GetLatestActivityByIssue(activities);
                });

                if (activities == null)
                {
                    return;
                }

                UpdateActivityButtonBadge();
                if (_activityPopoverHost == null)
                {
                    _activityPopoverHost = new ActivityNotificationPopoverHost();
                }

                _activityPopoverHost.Show(
                    _activityBellButton,
                    this,
                    activities,
                    allIssues ?? _allIssues,
                    _activityReadStore,
                    GetCurrentUserIdentityTokens(),
                    onReadStateChanged: () =>
                    {
                        UpdateActivityButtonBadge();
                        _issueCardList?.Invalidate();
                    },
                    onJumpToIssue: issueId =>
                    {
                        UpdateActivityButtonBadge();
                        _issueCardList?.Invalidate();
                        SelectIssueFromPin(issueId);
                        if (_bindingSource.Current is Issue target)
                        {
                            GoToIssueViewpoint(target);
                        }
                    },
                    onOpenCenter: initialIssueId => OpenTeamActivityCenterDialog(initialIssueId),
                    teamSyncFolder: TeamDirectoryScope);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    ex.Message,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OpenTeamActivityCenterDialog(Guid? initialIssueId = null)
        {
            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before opening Team Activity Center.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนเปิดดูความเคลื่อนไหวของทีม"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            try
            {
                IList<TeamActivityItem> activities = null;
                IList<Issue> allIssues = null;
                RunStorageAction(() =>
                {
                    EnsureActivityReadStore();
                    activities = _database.GetRecentTeamActivity(300);
                    allIssues = _database.GetAll();
                    _recentActivities = activities;
                    _latestActivityByIssue = _database.GetLatestActivityByIssue(activities);
                });

                if (activities == null)
                {
                    return;
                }

                Guid? jumpIssueId = null;
                bool readChanged = false;
                using (var form = new TeamActivityForm(
                    activities,
                    allIssues ?? _allIssues,
                    _activityReadStore,
                    GetCurrentUserIdentityTokens(),
                    GetIssueThumbnail,
                    GetIssuePrimaryImagePath,
                    initialIssueId,
                    TeamDirectoryScope))
                {
                    var dialogResult = form.ShowDialog(this);
                    readChanged = form.AnyReadStateChanged;
                    if (dialogResult == DialogResult.OK && form.SelectedJumpIssueId.HasValue)
                    {
                        jumpIssueId = form.SelectedJumpIssueId.Value;
                    }
                }

                if (readChanged)
                {
                    UpdateActivityButtonBadge();
                    _issueCardList?.Invalidate();
                }

                if (jumpIssueId.HasValue)
                {
                    SelectIssueFromPin(jumpIssueId.Value);
                    if (_bindingSource.Current is Issue target)
                    {
                        GoToIssueViewpoint(target);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    ex.Message,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void EnsureActivityReadStore()
        {
            if (_database == null)
            {
                _activityReadStore = null;
                return;
            }

            if (_activityReadStore == null)
            {
                _activityReadStore = new ActivityReadStateStore(_database.ModelKeyHash);
            }
        }

        private IssueLatestActivitySummary GetIssueLatestActivity(Guid issueId)
        {
            if (_latestActivityByIssue != null && _latestActivityByIssue.TryGetValue(issueId, out var summary))
            {
                return summary;
            }

            return null;
        }

        private IssueUnreadBadgeKind GetIssueUnreadBadge(Guid issueId)
        {
            if (_activityReadStore == null || _recentActivities == null)
            {
                return IssueUnreadBadgeKind.None;
            }

            return _activityReadStore.GetIssueBadge(issueId, _recentActivities, GetCurrentUserIdentityTokens());
        }

        private void UpdateActivityButtonBadge()
        {
            if (_activityBellButton == null || IsControlDisposingOrDisposed())
            {
                return;
            }

            var unreadCount = (_database != null && _activityReadStore != null && _recentActivities != null)
                ? _activityReadStore.CountUnreadIssues(_recentActivities, GetCurrentUserIdentityTokens())
                : 0;
            _activityBellButton.SetUnreadCount(unreadCount);

            if (!_toolTipDisposed && _toolTip != null)
            {
                _toolTip.SetToolTip(
                    _activityBellButton,
                    unreadCount > 0
                        ? Loc.Format("Tip.ActivityBellUnread", unreadCount)
                        : Loc.Get("Tip.ToolbarActivity"));
            }
        }

        private void MarkIssueReadFromUserSelection()
        {
            if (_suppressSelectionUpdates || _isReloadingIssues || _activityReadStore == null)
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue != null)
                MarkIssueReadAndRefreshBadge(issue.Id);
        }

        private void MarkIssueReadAndRefreshBadge(Guid issueId)
        {
            if (_activityReadStore?.MarkIssueRead(issueId) == true)
            {
                UpdateActivityButtonBadge();
                _issueCardList?.Invalidate();
            }
        }

        private void ConfigureToolsMenu()
        {
            _toolsMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                Font = UiTheme.BodyFont
            };
            UiTheme.AttachMenuRichToolTips(_toolsMenu);

            var syncClashItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.SyncClash"));
            syncClashItem.ToolTipText = Loc.Get("Tip.Tools.SyncClash");
            syncClashItem.Click += SyncClashButton_Click;

            var verifyClashesItem = _toolsMenu.Items.Add(Loc.Get("AutoVerify.MenuVerify"));
            verifyClashesItem.ToolTipText = Loc.Get("Tip.Tools.VerifyClashes");
            verifyClashesItem.Click += (sender, args) => OpenAutoVerifyDialog();

            var presentModeItem = _toolsMenu.Items.Add(Loc.Get("Presenter.MenuStart"));
            presentModeItem.ToolTipText = Loc.Get("Tip.Tools.PresentationMode");
            presentModeItem.Click += PresentButton_Click;

            var teamSyncItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.TeamSync"));
            teamSyncItem.ToolTipText = Loc.Get("Tip.Tools.TeamSync");
            teamSyncItem.Click += (sender, args) => OpenTeamSyncDialog();

            var teamDirectoryText = (Loc.Get("Menu.Tools.TeamDirectory") ?? string.Empty).Replace("&&", "&").Replace("&", "&&");
            var teamDirectoryItem = _toolsMenu.Items.Add(teamDirectoryText);
            teamDirectoryItem.ToolTipText = Loc.Get("Tip.Tools.TeamDirectory");
            teamDirectoryItem.Click += (sender, args) => OpenTeamDirectoryDialog();

            var materializeText = (Loc.Get("Menu.Tools.MaterializeViewpoints") ?? string.Empty).Replace("&&", "&").Replace("&", "&&");
            var materializeItem = _toolsMenu.Items.Add(materializeText);
            materializeItem.ToolTipText = Loc.Get("Tip.Menu.Tools.MaterializeViewpoints");
            materializeItem.Click += (sender, args) => MaterializeIssueViewpoints();

            _toolsMenu.Items.Add(new ToolStripSeparator());

            var backupItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.Backup"));
            backupItem.ToolTipText = Loc.Get("Tip.Tools.Backup");
            backupItem.Click += BackupButton_Click;

            var restoreItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.Restore"));
            restoreItem.ToolTipText = Loc.Get("Tip.Tools.Restore");
            restoreItem.Click += RestoreButton_Click;

            _toolsMenu.Items.Add(new ToolStripSeparator());

            var templatesItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.Templates"));
            templatesItem.ToolTipText = Loc.Get("Tip.Tools.Templates");
            templatesItem.Click += (sender, args) => OpenTemplateManagerDialog();

            var customFieldsItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.CustomFields"));
            customFieldsItem.ToolTipText = Loc.Get("Tip.Tools.CustomFields");
            customFieldsItem.Click += (sender, args) => OpenCustomFieldsDialog();

            _toolsMenu.Items.Add(new ToolStripSeparator());

            var settingsItem = _toolsMenu.Items.Add(Loc.Get("Menu.Tools.Settings"));
            settingsItem.ToolTipText = Loc.Get("Tip.Tools.Settings");
            settingsItem.Click += (sender, args) => OpenSettingsDialog();

            _toolsMenu.Opened += (sender, args) => UpdateToolsButtonVisualState();
            _toolsMenu.Closed += (sender, args) => UpdateToolsButtonVisualState();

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
            UiTheme.AttachMenuRichToolTips(_importMenu);

            var clashItem = _importMenu.Items.Add(Loc.Get("Menu.Import.ClashBatch"));
            clashItem.ToolTipText = Loc.Get("Tip.Import.ClashBatch");
            clashItem.Click += ImportFromClashButton_Click;

            var viewpointItem = _importMenu.Items.Add(Loc.Get("Menu.Import.ViewpointsBatch"));
            viewpointItem.ToolTipText = Loc.Get("Tip.Import.ViewpointsBatch");
            viewpointItem.Click += ImportFromViewpointsButton_Click;

            _importMenu.Items.Add(new ToolStripSeparator());

            var excelItem = _importMenu.Items.Add(Loc.Get("Menu.Import.Excel"));
            excelItem.ToolTipText = Loc.Get("Tip.Import.Excel");
            excelItem.Click += ImportExcelButton_Click;

            var bcfItem = _importMenu.Items.Add(Loc.Get("Menu.Import.Bcf"));
            bcfItem.ToolTipText = Loc.Get("Tip.Import.Bcf");
            bcfItem.Click += ImportBcfButton_Click;

            _importMenu.Items.Add(new ToolStripSeparator());

            var bimsyncImportItem = _importMenu.Items.Add(Loc.Get("Menu.Import.Bimsync"));
            bimsyncImportItem.ToolTipText = Loc.Get("Tip.Import.Bimsync");
            bimsyncImportItem.Click += (sender, args) => ImportBimsyncPackage();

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
                    Loc.TextFormat("Could not open Import menu: {0}", "ไม่สามารถเปิดเมนูนำเข้าได้: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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
            UiTheme.AttachMenuRichToolTips(_exportMenu);

            var excelItem = _exportMenu.Items.Add(Loc.Get("Menu.Export.Excel"));
            excelItem.ToolTipText = Loc.Get("Tip.Export.Excel");
            excelItem.Click += ExportExcelButton_Click;

            var bcfItem = _exportMenu.Items.Add(Loc.Get("Menu.Export.Bcf"));
            bcfItem.ToolTipText = Loc.Get("Tip.Export.Bcf");
            bcfItem.Click += ExportBcfButton_Click;

            var reportItem = _exportMenu.Items.Add(Loc.Get("Menu.Export.VisualReport"));
            reportItem.ToolTipText = Loc.Get("Tip.Export.VisualReport");
            reportItem.Click += (sender, args) => OpenReportBuilderDialog(ReportScope.Filtered);

            var meetingPackItem = _exportMenu.Items.Add(Loc.Get("Menu.Export.MeetingPack"));
            meetingPackItem.ToolTipText = Loc.Get("Tip.Export.MeetingPack");
            meetingPackItem.Click += (sender, args) => OpenMeetingPackDialog();

            var digestItem = _exportMenu.Items.Add(Loc.Get("Digest.MenuActionDigest"));
            digestItem.ToolTipText = Loc.Get("Tip.Export.ActionDigest");
            digestItem.Click += (sender, args) => OpenActionDigestDialog();

            var splitExcelItem = _exportMenu.Items.Add(Loc.Get("Digest.MenuSplitExcel"));
            splitExcelItem.ToolTipText = Loc.Get("Tip.Export.SplitExcel");
            splitExcelItem.Click += (sender, args) => ExportSplitExcelByTeam();

            var bimsyncExportItem = _exportMenu.Items.Add(Loc.Get("Menu.Export.Bimsync"));
            bimsyncExportItem.ToolTipText = Loc.Get("Tip.Export.Bimsync");
            bimsyncExportItem.Click += (sender, args) => OpenTeamSyncDialog();

            _exportMenu.Items.Add(new ToolStripSeparator());

            var templateItem = _exportMenu.Items.Add(Loc.Text("Download Excel template...", "ดาวน์โหลดเทมเพลต Excel..."));
            templateItem.ToolTipText = Loc.Get("Tip.Export.ExcelTemplate");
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
                    Loc.TextFormat("Could not open Export menu: {0}", "ไม่สามารถเปิดเมนูส่งออกได้: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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

            var layoutMenu = new ToolStripMenuItem(Loc.Get("Menu.View.Layout"));
            var autoLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add(Loc.Get("Menu.View.LayoutAuto"));
            var tableLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add(Loc.Get("Menu.View.LayoutTable"));
            var cardLayout = (ToolStripMenuItem)layoutMenu.DropDownItems.Add(Loc.Get("Menu.View.LayoutCards"));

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

            var sortMenu = new ToolStripMenuItem(Loc.Get("Menu.View.SortBy"));
            var sortFields = new[]
            {
                "Issue ID",
                "Updated",
                "Created",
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
                var item = (ToolStripMenuItem)sortMenu.DropDownItems.Add(GetColumnDisplayName(columnName));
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
                        _sortDescending = string.Equals(columnName, "Issue ID", StringComparison.Ordinal)
                            || string.Equals(columnName, "Updated", StringComparison.Ordinal)
                            || string.Equals(columnName, "Created", StringComparison.Ordinal);
                    }

                    UpdateSortGlyph();
                    ApplyFilters();
                };
                sortFieldItems.Add(item);
            }

            sortMenu.DropDownItems.Add(new ToolStripSeparator());
            var sortAsc = (ToolStripMenuItem)sortMenu.DropDownItems.Add(Loc.Get("Menu.View.SortAscending"));
            var sortDesc = (ToolStripMenuItem)sortMenu.DropDownItems.Add(Loc.Get("Menu.View.SortDescending"));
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

            var gridMenu = new ToolStripMenuItem(Loc.Get("Menu.View.TableHeight"));
            var smallGrid = gridMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeCompact"));
            var mediumGrid = gridMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeNormal"));
            var largeGrid = gridMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeLarge"));

            smallGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 0; };
            mediumGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 1; };
            largeGrid.Click += (s, e) => { _gridSizeSelector.SelectedIndex = 2; };

            var rowMenu = new ToolStripMenuItem(Loc.Get("Menu.View.RowDensity"));
            var compactRow = rowMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeCompact"));
            var normalRow = rowMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeNormal"));
            var relaxedRow = rowMenu.DropDownItems.Add(Loc.Get("Menu.View.SizeRelaxed"));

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

            var resetItem = _viewMenu.Items.Add(Loc.Get("Menu.View.ResetFilters"));
            resetItem.Click += ClearFiltersButton_Click;

            _viewMenu.Items.Add(new ToolStripSeparator());
            var settingsItem = _viewMenu.Items.Add(Loc.Get("Menu.View.Settings"));
            settingsItem.Click += (s, e) => OpenSettingsDialog();

            if (_viewMenuButton != null)
            {
                _viewMenuButton.ContextMenuStrip = _viewMenu;
            }
        }

        private ToolStripMenuItem CreatePushpinsViewMenu()
        {
            var pushpinsMenu = new ToolStripMenuItem(Loc.Get("Menu.View.Pushpins"));
            var showPinsItem = new ToolStripMenuItem(Loc.Get("Menu.View.ShowPushpins"));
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

            var pickPinsItem = new ToolStripMenuItem(Loc.Get("Menu.View.PickPushpins"));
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
                            ? Loc.Text(
                                "3D Pin Picker active — hover or click any pushpin badge in the 3D scene (press Esc to exit).",
                                "โหมดเลือกหมุด 3D เปิดอยู่ — ชี้หรือคลิกป้ายหมุดในหน้าจอ 3D (กด Esc เพื่อออก)")
                            : Loc.Text("Returned to Navisworks Select tool.", "กลับสู่เครื่องมือ Select ของ Navisworks แล้ว");
                    }
                }
            };

            var hideDraftPinsItem = new ToolStripMenuItem(Loc.Get("Menu.View.HideDraftPins"));
            hideDraftPinsItem.Click += (sender, args) =>
            {
                _hideDraftPushpins = !_hideDraftPushpins;
                SyncPushpinOverlayStore(_bindingSource.DataSource as IEnumerable<Issue> ?? _allIssues);
            };

            var distanceOptions = new (string Label, double? DistanceMeters)[]
            {
                (Loc.Get("Menu.View.DistanceAll"), null),
                (Loc.Format("Menu.View.DistanceMeters", 15), 15.0),
                (Loc.Format("Menu.View.DistanceMeters", 30), 30.0),
                (Loc.Format("Menu.View.DistanceMeters", 50), 50.0),
                (Loc.Format("Menu.View.DistanceMeters", 100), 100.0)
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
                hideDraftPinsItem.Checked = _hideDraftPushpins;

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
            pushpinsMenu.DropDownItems.Add(hideDraftPinsItem);
            pushpinsMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (var entry in distanceMenuItems)
            {
                pushpinsMenu.DropDownItems.Add(entry.Item);
            }

            pushpinsMenu.DropDownItems.Add(new ToolStripSeparator());
            var customizePinsItem = new ToolStripMenuItem(
                Loc.Text("Customize 3D Pushpins...", "ปรับแต่งหมุด 3D..."));
            customizePinsItem.Click += (sender, args) => OpenSettingsDialog(initialTabIndex: 2);
            pushpinsMenu.DropDownItems.Add(customizePinsItem);

            return pushpinsMenu;
        }

        private void ConfigureIsolateMenu()
        {
            _isolateMenu = new ContextMenuStrip
            {
                ShowImageMargin = false
            };

            var hideOthersItem = new ToolStripMenuItem(Loc.Get("Menu.Isolate.HideOthers"));
            hideOthersItem.Click += (sender, args) => ToggleIsolateMode(ClashIsolateMode.HideOthers);

            var dimOthersItem = new ToolStripMenuItem(
                Loc.Format("Menu.Isolate.DimOthers", Loc.GetCurrentSettings().ClashDimTransparencyPercent));
            dimOthersItem.Click += (sender, args) => ToggleIsolateMode(ClashIsolateMode.DimOthers);

            var highlightToggleItem = new ToolStripMenuItem(Loc.Get("Menu.Isolate.IncludeHighlight"));
            highlightToggleItem.Click += HighlightClashButton_Click;

            var clearItem = new ToolStripMenuItem(Loc.Get("Menu.Isolate.ResetAppearance"));
            clearItem.Click += (sender, args) =>
            {
                var doc = GetActiveDocumentForModel(false);
                _clashHighlightService.Clear(doc);
                ClashHighlightService.ResetModelOverrides(doc);
                UpdateClashOverrideButtons(_bindingSource.Current as Issue);
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Text(
                        "Reset model appearance overrides.",
                        "คืนค่าการแสดงผลโมเดลเป็นปกติแล้ว");
                }
            };

            _isolateMenu.Opening += (sender, args) =>
            {
                bool active = _clashHighlightService.IsIsolated &&
                              _clashHighlightService.ActiveIssueId == (_bindingSource.Current as Issue)?.Id;
                hideOthersItem.Checked = active && _clashHighlightService.IsolateMode == ClashIsolateMode.HideOthers;
                dimOthersItem.Text = Loc.Format(
                    "Menu.Isolate.DimOthers",
                    Loc.GetCurrentSettings().ClashDimTransparencyPercent);
                dimOthersItem.Checked = active && _clashHighlightService.IsolateMode == ClashIsolateMode.DimOthers;
                highlightToggleItem.Checked = _clashHighlightService.IsHighlighted &&
                                              _clashHighlightService.ActiveIssueId == (_bindingSource.Current as Issue)?.Id;
                var doc = GetActiveDocumentForModel(false);
                clearItem.Enabled = doc != null && !doc.IsClear;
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

        private void ConfigureNewIssueMenu()
        {
            _newIssueMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont,
                ShowImageMargin = false
            };

            var pickPinItem = new ToolStripMenuItem(Loc.Get("Menu.New.PickPin").Replace("&", "&&"));
            pickPinItem.Click += (sender, args) => StartNewIssuePinPlacement();

            var directFormItem = new ToolStripMenuItem(Loc.Get("Menu.New.DirectForm"));
            directFormItem.Click += (sender, args) => OpenNewIssueEditorDirect();

            var fromTemplateMenu = new ToolStripMenuItem(Loc.Get("Menu.New.FromTemplate"));
            var manageTemplatesItem = new ToolStripMenuItem(Loc.Get("Menu.New.ManageTemplates"));
            manageTemplatesItem.Click += (sender, args) => OpenTemplateManagerDialog();

            _newIssueMenu.Opening += (sender, args) =>
            {
                fromTemplateMenu.DropDownItems.Clear();
                var templates = IssueTemplateService.LoadAll();
                foreach (var tpl in templates)
                {
                    var selectedTemplate = tpl.Clone();
                    var tplItem = new ToolStripMenuItem(selectedTemplate.Name);
                    var pickItem = new ToolStripMenuItem(Loc.Get("Menu.New.PickPin").Replace("&", "&&"));
                    pickItem.Click += (s, e) => StartNewIssuePinPlacement(selectedTemplate);
                    var formItem = new ToolStripMenuItem(Loc.Get("Menu.New.DirectForm"));
                    formItem.Click += (s, e) => OpenNewIssueEditorDirect(selectedTemplate);
                    tplItem.DropDownItems.Add(pickItem);
                    tplItem.DropDownItems.Add(formItem);
                    fromTemplateMenu.DropDownItems.Add(tplItem);
                }

                fromTemplateMenu.Enabled = templates.Count > 0;
            };

            _newIssueMenu.Items.Add(pickPinItem);
            _newIssueMenu.Items.Add(directFormItem);
            _newIssueMenu.Items.Add(new ToolStripSeparator());
            _newIssueMenu.Items.Add(fromTemplateMenu);
            _newIssueMenu.Items.Add(manageTemplatesItem);

            if (_newDropdownButton != null)
            {
                _newDropdownButton.ContextMenuStrip = _newIssueMenu;
            }
        }

        private void OpenTemplateManagerDialog()
        {
            using (var dialog = new TemplateManagerForm(GetKnownTeamMembers(), TeamDirectoryScope))
            {
                dialog.ShowDialog(this);
            }
        }

        private void DisposeNewIssueMenu()
        {
            if (_newIssueMenu != null)
            {
                _newIssueMenu.Dispose();
                _newIssueMenu = null;
            }
        }

        private void NewDropdownButton_Click(object sender, EventArgs e)
        {
            if (_newIssueMenu == null || _newIssueMenu.IsDisposed || _newDropdownButton == null)
            {
                return;
            }

            _newIssueMenu.Show(_newButton ?? _newDropdownButton, new Point(0, _newDropdownButton.Height));
        }

        private void ConfigureSetPinMenu()
        {
            _setPinMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont,
                ShowImageMargin = false
            };

            var pickSurfaceItem = new ToolStripMenuItem(Loc.Get("Menu.Pin.PickSurface"));
            pickSurfaceItem.Click += (sender, args) => StartUpdateIssuePinPlacement();

            var autoCenterItem = new ToolStripMenuItem(Loc.Get("Menu.Pin.AutoCenter"));
            autoCenterItem.Click += (sender, args) =>
            {
                var issue = _bindingSource.Current as Issue;
                var document = GetActiveDocumentForModel();
                if (issue != null && document != null)
                {
                    ApplyAutoManualPin(issue, document);
                }
            };

            _setPinMenu.Items.Add(pickSurfaceItem);
            _setPinMenu.Items.Add(autoCenterItem);

            if (_setPinDropdownButton != null)
            {
                _setPinDropdownButton.ContextMenuStrip = _setPinMenu;
            }
        }

        private void DisposeSetPinMenu()
        {
            if (_setPinMenu != null)
            {
                _setPinMenu.Dispose();
                _setPinMenu = null;
            }
        }

        private void SetPinDropdownButton_Click(object sender, EventArgs e)
        {
            if (_setPinMenu == null || _setPinMenu.IsDisposed || _setPinDropdownButton == null)
            {
                return;
            }

            _setPinMenu.Show(_setPinButton ?? _setPinDropdownButton, new Point(0, _setPinDropdownButton.Height));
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
                    Loc.TextFormat("Could not open View menu: {0}", "ไม่สามารถเปิดเมนูมุมมองได้: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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
                    Filter = Loc.Text("BIM Issue Manager backup (*.bimbackup)|*.bimbackup", "ไฟล์สำรอง BIM Issue Manager (*.bimbackup)|*.bimbackup"),
                    OverwritePrompt = true,
                    Title = Loc.Text("Back up BIM Issue Manager data", "สำรองข้อมูล BIM Issue Manager")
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
                    _countLabel.Text = Loc.Text("Creating backup...", "กำลังสำรองข้อมูล...");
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
                        Loc.Text(
                            "The issue database and attached snapshots were backed up successfully.",
                            "สำรองฐานข้อมูลประเด็นและรูปภาพแนบสำเร็จแล้ว"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat("An unexpected error occurred during backup: {0}", "เกิดข้อผิดพลาดระหว่างการสำรองข้อมูล: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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

                _toolsMenu.Show(
                    _toolsButton,
                    new Point(_toolsButton.Width, _toolsButton.Height),
                    ToolStripDropDownDirection.BelowLeft);
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat("Could not open Tools menu: {0}", "ไม่สามารถเปิดเมนูเครื่องมือได้: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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

            var document = GetActiveDocumentForModel(false);
            if (document == null || document.IsClear)
            {
                return;
            }

            string error;
            // Preserve Resolved/Approved clash status in Navisworks during silent edits on non-closed issues.
            if (!ClashIntegrationService.TryPushIssueToClash(
                document,
                issue,
                out error,
                syncStatus: true,
                syncAssignee: true,
                preserveResolvedClashStatus: true))
            {
                MessageBox.Show(this, "Issue saved. Clash update pending: " + error, Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                _nwfAutoSaveCoordinator?.MarkIssuePending(issue.Id);
            }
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
                        Loc.Text(
                            "Please open a Navisworks model before synchronizing clashes.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนซิงค์ข้อมูล Clash"),
                        Loc.Get("Common.AppTitle"),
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
                    Loc.Text(
                        "Please open a Navisworks model before synchronizing clashes.",
                        "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนซิงค์ข้อมูล Clash"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            try
            {
                using (var dialog = new ClashSyncForm(document, _database, CanCurrentUserChangeIssueStatus))
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SyncedCount > 0)
                    {
                        ReloadIssues();
                        _nwfAutoSaveCoordinator?.MarkUnscopedPending();
                        RefreshAutoVerifyBanner(resetDismiss: false);
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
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
                    Filter = Loc.Text("BIM Issue Manager backup (*.bimbackup)|*.bimbackup", "ไฟล์สำรอง BIM Issue Manager (*.bimbackup)|*.bimbackup"),
                    Title = Loc.Text("Restore BIM Issue Manager data", "กู้คืนข้อมูล BIM Issue Manager")
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var database = _database;
                    var backupService = _backupService;
                    if (database == null || backupService == null)
                        return;
                    var databaseId = database.Owner.DatabaseId;
                    var modelKeyHash = database.ModelKeyHash;
                    var settings = Loc.GetCurrentSettings();
                    var hasSyncBinding = settings.FindCloudSyncBinding(databaseId, modelKeyHash) != null ||
                        settings.FindOneDriveBinding(databaseId, modelKeyHash) != null;
                    var confirmation = MessageBox.Show(
                        this,
                        Loc.Text(
                            "Restoring this backup will replace all current issues and attached snapshots for this model. The current data will first be saved to a safety backup in the model data folder. Continue?",
                            "การกู้คืนไฟล์สำรองนี้จะเขียนทับประเด็นและรูปภาพทั้งหมดของโมเดลปัจจุบัน โดยระบบจะสำรองข้อมูลเดิมเก็บไว้ในโฟลเดอร์ข้อมูลโมเดลให้อัตโนมัติ ต้องการดำเนินการต่อหรือไม่?")
                            + (hasSyncBinding ? Environment.NewLine + Environment.NewLine + Loc.Get("Restore.SyncWarning") : string.Empty),
                        Loc.Text("Confirm restore", "ยืนยันการกู้คืนข้อมูล"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);
                    if (confirmation != DialogResult.Yes)
                    {
                        return;
                    }

                    var previousCountText = _countLabel.Text;
                    Exception operationError = null;
                    string safetyBackup = null;
                    BackupSyncResetResult syncReset = null;
                    var autoSyncPaused = false;
                    Enabled = false;
                    UseWaitCursor = true;
                    _countLabel.Text = Loc.Text("Restoring backup...", "กำลังกู้คืนข้อมูล...");
                    try
                    {
                        var source = dialog.FileName;
                        DisposeCloudAutoSync();
                        DisposeOneDriveAutoSync();
                        settings = Loc.GetCurrentSettings();
                        var paused = SyncTransportPolicy.PrepareBackupRestore(settings, databaseId, modelKeyHash, resetWatermarks: false);
                        if (paused.AutoSyncPaused)
                        {
                            Loc.ApplySettings(settings, throwOnSaveFailure: true);
                            autoSyncPaused = true;
                        }

                        safetyBackup = await Task.Run(() => backupService.RestoreBackup(source));
                        settings = Loc.GetCurrentSettings();
                        syncReset = SyncTransportPolicy.PrepareBackupRestore(settings, databaseId, modelKeyHash, resetWatermarks: true);
                        if (syncReset.CloudBindingReset || syncReset.OneDriveBindingReset)
                            Loc.ApplySettings(settings, throwOnSaveFailure: true);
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

                    if (IsControlDisposingOrDisposed() || _database != database)
                        return;

                    if (operationError != null && safetyBackup != null)
                    {
                        ReloadIssues();
                        MessageBox.Show(this, Loc.Get("Restore.SyncSettingsFailed") + Environment.NewLine + operationError.Message
                            + Environment.NewLine + safetyBackup, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    ConfigureOneDriveAutoSync();
                    ConfigureCloudAutoSync();
                    if (operationError != null)
                    {
                        ShowBackupError(operationError, autoSyncPaused ? Loc.Get("Restore.ManualSync") : null);
                        return;
                    }

                    var sqliteSyncReset = backupService.LastRestoreSyncReset;
                    ReloadIssues();
                    MessageBox.Show(
                        this,
                        Loc.Text("The backup was restored successfully.", "กู้คืนข้อมูลจากไฟล์สำรองสำเร็จแล้ว")
                            + Environment.NewLine
                            + Loc.Text("Safety backup: ", "ไฟล์สำรองเพื่อความปลอดภัย: ")
                            + safetyBackup
                            + (syncReset.CloudBindingReset
                                ? Environment.NewLine + Loc.Get("Restore.CloudWatermarksReset")
                                : (sqliteSyncReset != null && sqliteSyncReset.HasAnyReset
                                    ? Environment.NewLine + Loc.Get("Restore.CloudSqliteStateReset")
                                    : string.Empty))
                            + (syncReset.OneDriveBindingReset ? Environment.NewLine + Loc.Get("Restore.OneDriveWatermarkReset") : string.Empty)
                            + (syncReset.CloudBindingReset || syncReset.OneDriveBindingReset
                                ? Environment.NewLine + Loc.Get("Restore.ManualSync") : string.Empty),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat("An unexpected error occurred during restore: {0}", "เกิดข้อผิดพลาดระหว่างการกู้คืนข้อมูล: {0}", exception.Message),
                    Loc.Get("Common.AppTitle"),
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
            if (columnName == "Select")
            {
                ToggleAllFilteredIssuesChecked();
                return;
            }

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
                        issue => Loc.Priority(issue.Priority),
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
                        issue => Loc.Source(issue.SourceType),
                        StringComparer.CurrentCultureIgnoreCase);
                case "Updated":
                    return OrderIssues(issues, issue => issue.UpdatedAtUtc);
                case "Created":
                    return OrderIssues(issues, issue => issue.CreatedAtUtc);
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

        private IEnumerable<Issue> GetFilteredIssues()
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

            if (_selectedTypes.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedTypes.Contains(issue.IssueType ?? string.Empty));
            }

            if (_selectedRootCauses.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedRootCauses.Contains(Loc.RootCauseCanonicalFromInput(issue.RootCause)));
            }

            if (_selectedVisibility.Count > 0)
            {
                filteredIssues = filteredIssues.Where(issue =>
                    _selectedVisibility.Contains(issue.IsPublished));
            }

            if (_selectedWatchers.Count > 0)
            {
                var watcherMembers = TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
                filteredIssues = filteredIssues.Where(issue =>
                    WatcherDisciplineResolver.MatchesWatcherFilterSelection(issue, _selectedWatchers, watcherMembers));
            }

            return filteredIssues;
        }

        private void ResetFiltersSilently()
        {
            _suppressSavedViewReset = true;
            _suppressFilterRefresh = true;
            try
            {
                ClearAllFilterSelectionsOnly();
                _activeBuiltInViewKey = "all";
                _activeSavedViewId = null;
                UpdateAllFilterButtonTexts();
            }
            finally
            {
                _suppressFilterRefresh = false;
                _suppressSavedViewReset = false;
            }
        }

        private void ApplyFilters(Guid? preferredIssueId)
        {
            var results = SortIssues(GetFilteredIssues()).ToList();
            var targetIndex = -1;
            _suppressSelectionUpdates = true;
            _issueCardList.BeginUpdate();
            try
            {
                _bindingSource.DataSource = results;
                if (!ReferenceEquals(_issuesGrid.DataSource, _bindingSource))
                {
                    _issuesGrid.DataSource = _bindingSource;
                }

                if (!ReferenceEquals(_issueCardList.DataSource, _bindingSource))
                {
                    _issueCardList.DataSource = _bindingSource;
                }

                if (preferredIssueId.HasValue)
                {
                    targetIndex = results.FindIndex(item => item.Id == preferredIssueId.Value);
                    if (targetIndex >= 0 && _bindingSource.Position != targetIndex)
                    {
                        _bindingSource.Position = targetIndex;
                    }
                }

                SyncCardListSelection();
                if (targetIndex >= 0)
                {
                    ScrollSelectionIntoView(targetIndex);
                }
            }
            finally
            {
                _issueCardList.EndUpdate();
                _suppressSelectionUpdates = false;
            }

            UpdateIssueCountLabel();
            UpdateBatchBarState();
            SyncPushpinOverlayStore(results);
            ShowSelectedIssue();
        }

        private bool MatchesSearch(Issue issue, string searchText)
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
                || ContainsText(issue.RootCause, searchText)
                || ContainsText(issue.IssueType, searchText)
                || ContainsText(Loc.IssueTypeLabel(issue.IssueType), searchText)
                || ContainsText(issue.IssueSubtype, searchText)
                || ContainsText(Loc.IssueSubtypeLabel(issue.IssueSubtype), searchText)
                || ContainsText(issue.WatchersDisplay, searchText)
                || ContainsText(issue.CreatedBy, searchText)
                || ContainsText(issue.UpdatedBy, searchText)
                || ContainsText(issue.ClosedBy, searchText)
                || MatchesCustomFieldSearch(issue, searchText);
        }

        private bool MatchesCustomFieldSearch(Issue issue, string searchText)
        {
            if (issue == null || _customFieldDefinitions == null || _customFieldDefinitions.Count == 0)
            {
                return false;
            }

            foreach (var field in _customFieldDefinitions)
            {
                var raw = issue.GetCustomFieldValue(field.Id);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var formatted = FormatCustomFieldValueForDisplay(field, raw);
                if (ContainsText(raw, searchText) || ContainsText(formatted, searchText))
                {
                    return true;
                }
            }

            return false;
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
            ApplyBuiltInView("all");
        }

        private void OnManualFilterChanged()
        {
            if (_suppressSavedViewReset)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_activeBuiltInViewKey) || _activeSavedViewId.HasValue || _filterOverdueOnly)
            {
                _activeBuiltInViewKey = string.Empty;
                _activeSavedViewId = null;
                _filterOverdueOnly = false;
                RefreshSavedViewsBar();
            }
        }

        private bool IsIssueChecked(Guid issueId)
        {
            return _checkedIssueIds.Contains(issueId);
        }

        private void ToggleIssueChecked(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                return;
            }

            if (!_checkedIssueIds.Add(issueId))
            {
                _checkedIssueIds.Remove(issueId);
            }

            UpdateBatchBarState();
        }

        private bool AllFilteredIssuesChecked()
        {
            if (_bindingSource == null || _bindingSource.Count == 0)
            {
                return false;
            }

            foreach (var item in _bindingSource.List)
            {
                if (item is Issue issue && !_checkedIssueIds.Contains(issue.Id))
                {
                    return false;
                }
            }

            return true;
        }

        private void ToggleAllFilteredIssuesChecked()
        {
            if (_bindingSource == null || _bindingSource.Count == 0)
            {
                return;
            }

            var filtered = _bindingSource.List.OfType<Issue>().ToList();
            var allChecked = filtered.Count > 0 && filtered.All(item => _checkedIssueIds.Contains(item.Id));
            if (allChecked)
            {
                foreach (var item in filtered)
                {
                    _checkedIssueIds.Remove(item.Id);
                }
            }
            else
            {
                foreach (var item in filtered)
                {
                    _checkedIssueIds.Add(item.Id);
                }
            }

            UpdateBatchBarState();
        }

        private void ClearCheckedIssues()
        {
            if (_checkedIssueIds.Count == 0)
            {
                return;
            }

            _checkedIssueIds.Clear();
            UpdateBatchBarState();
        }

        private void UpdateBatchBarState()
        {
            if (_batchActionBar != null)
            {
                _batchActionBar.Visible = _checkedIssueIds.Count > 0;
            }

            if (_batchCountBadge != null)
            {
                _batchCountBadge.Text = Loc.Format("Batch.SelectedCount", _checkedIssueIds.Count);
            }

            var canWrite = IsDatabaseWritableForUser();
            var checkedIssues = _checkedIssueIds.Count > 0 ? GetCheckedIssues() : new List<Issue>();
            var isTeamAdmin = checkedIssues.Count > 0 && IsCurrentUserTeamAdmin();
            var userTokens = checkedIssues.Count > 0 ? GetCurrentUserIdentityTokens() : Array.Empty<string>();
            var teamMembers = checkedIssues.Count > 0 ? LoadKnownTeamDirectoryMembersSafe() : null;
            if (_batchEditButton != null)
            {
                _batchEditButton.Enabled = canWrite
                    && checkedIssues.Any(issue =>
                        RevitCoordinateMath.CanEditIssueMetadata(isTeamAdmin, issue, teamMembers, userTokens)
                        || RevitCoordinateMath.CanChangeStatusInNavisworks(isTeamAdmin, issue, teamMembers, userTokens)
                        || RevitCoordinateMath.CanChangeIssueVisibility(isTeamAdmin, issue, !issue.IsPublished, userTokens));
            }

            if (_batchDeleteButton != null)
            {
                _batchDeleteButton.Enabled = canWrite
                    && checkedIssues.Any(issue => RevitCoordinateMath.CanDeleteIssueInNavisworks(isTeamAdmin, issue, userTokens));
            }

            if (_batchPublishButton != null)
            {
                var hasPublishableDrafts = checkedIssues.Any(issue =>
                    !issue.IsPublished && RevitCoordinateMath.CanChangeIssueVisibility(isTeamAdmin, issue, true, userTokens));
                _batchPublishButton.Enabled = canWrite && hasPublishableDrafts;
            }

            UpdateBatchOverflowLayout(GetCurrentResponsiveWidth());

            _issuesGrid?.Invalidate();
            _issueCardList?.Invalidate();
        }

        private IList<Issue> GetCheckedIssues()
        {
            if (_checkedIssueIds.Count == 0 || _allIssues == null)
            {
                return new List<Issue>();
            }

            return _allIssues
                .Where(issue => _checkedIssueIds.Contains(issue.Id))
                .ToList();
        }

        private void BatchEditButton_Click(object sender, EventArgs e)
        {
            if (_database == null || !EnsureDatabaseWritable())
            {
                return;
            }

            var targets = GetCheckedIssues();
            if (targets.Count == 0)
            {
                return;
            }

            var isTeamAdmin = IsCurrentUserTeamAdmin();
            var userTokens = GetCurrentUserIdentityTokens();
            var teamMembers = LoadKnownTeamDirectoryMembersSafe();
            using (var dialog = new BatchEditForm(
                targets,
                GetKnownTeamMembers(),
                issue => RevitCoordinateMath.CanChangeStatusInNavisworks(isTeamAdmin, issue, teamMembers, userTokens),
                TeamDirectoryScope,
                issue => RevitCoordinateMath.CanEditIssueMetadata(isTeamAdmin, issue, teamMembers, userTokens),
                (issue, targetPublished) => RevitCoordinateMath.CanChangeIssueVisibility(isTeamAdmin, issue, targetPublished, userTokens)))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.UpdatedIssues == null)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    var count = _database.BatchUpdateIssues(dialog.UpdatedIssues);
                    foreach (var updated in dialog.UpdatedIssues)
                    {
                        TrySyncIssueToClashDetective(updated);
                    }

                    ReloadIssues();
                    if (_statusInfoLabel != null)
                    {
                        _statusInfoLabel.Text = Loc.Format("Batch.UpdatedNotice", count);
                    }
                });
            }
        }

        private void BatchPublishButton_Click(object sender, EventArgs e)
        {
            if (_database == null || !EnsureDatabaseWritable())
            {
                return;
            }

            var drafts = GetCheckedIssues().Where(issue => !issue.IsPublished).ToList();
            if (drafts.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Get("Batch.NoDraftsNotice"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var publishableDrafts = drafts.Where(CanCurrentUserPublishDraft).ToList();
            if (publishableDrafts.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins or the creator of a Draft issue can publish it.",
                        "เฉพาะ Team Admin หรือผู้สร้างฉบับร่าง (Draft) เท่านั้นที่สามารถเผยแพร่ได้"),
                    Loc.Get("Batch.PublishSelected"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var actor = Loc.ResolveActorName();
            var nowUtc = DateTime.UtcNow;
            var publishedIssues = publishableDrafts.Select(orig => new Issue(
                orig.Id,
                orig.Title,
                orig.Description,
                orig.Status,
                orig.Priority,
                orig.Assignee,
                orig.CreatedAtUtc,
                nowUtc,
                orig.SourceType,
                orig.SourceReference,
                orig.ViewpointReference,
                orig.DueDate,
                orig.Level,
                orig.Location,
                orig.IssueNumber,
                orig.RootCause,
                orig.PinX,
                orig.PinY,
                orig.PinZ,
                orig.IssueType,
                orig.IssueSubtype,
                orig.StartDate,
                true,
                orig.Watchers,
                orig.CustomFieldValues,
                orig.CoordinateMode,
                orig.PinMetersX,
                orig.PinMetersY,
                orig.PinMetersZ,
                orig.CameraPose,
                orig.ElementRefs,
                orig.CreatedBy,
                actor,
                orig.ClosedBy,
                orig.ClosedAtUtc)).ToList();

            RunStorageAction(() =>
            {
                var count = _database.BatchUpdateIssues(publishedIssues);
                ReloadIssues();
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Format("Batch.PublishedNotice", count);
                }
            });
        }

        private void BatchDeleteButton_Click(object sender, EventArgs e)
        {
            if (_database == null || _imageService == null || !EnsureDatabaseWritable())
            {
                return;
            }

            var targets = GetCheckedIssues();
            if (targets.Count == 0)
            {
                return;
            }

            var isTeamAdmin = IsCurrentUserTeamAdmin();
            var userTokens = GetCurrentUserIdentityTokens();
            var deletableTargets = targets
                .Where(issue => RevitCoordinateMath.CanDeleteIssueInNavisworks(isTeamAdmin, issue, userTokens))
                .ToList();
            if (deletableTargets.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins can delete published issues. Non-Admins can delete only their own Draft issues.",
                        "เฉพาะ Team Admin เท่านั้นที่ลบ Issue จริงได้ (สมาชิกทั่วไปลบได้เฉพาะ Draft ของตัวเอง)"),
                    Loc.Get("Batch.DeleteSelected"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var skippedCount = targets.Count - deletableTargets.Count;
            var confirmText = skippedCount > 0
                ? Loc.TextFormat(
                    "Delete your {0} own Draft issue(s)? ({1} published or other-user issue(s) are locked to Team Admins and will be skipped.)",
                    "ต้องการลบฉบับร่าง (Draft) ของคุณ {0} รายการหรือไม่? (อีก {1} รายการเป็น Issue จริงหรือของผู้อื่น จึงถูกล็อกเฉพาะ Team Admin และจะถูกข้ามไป)",
                    deletableTargets.Count,
                    skippedCount)
                : Loc.Format("Batch.DeleteConfirm", deletableTargets.Count);

            var confirmation = MessageBox.Show(
                this,
                confirmText,
                Loc.Get("Batch.DeleteSelected"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            RunStorageAction(() =>
            {
                DeleteIssuesWithViewpoints(deletableTargets);
            });
        }


        private void OpenReportBuilderDialog(ReportScope initialScope)
        {
            if (!EnsureDatabaseReady())
            {
                return;
            }

            var filtered = _bindingSource != null
                ? _bindingSource.List.OfType<Issue>().ToList()
                : new List<Issue>();
            var selected = GetCheckedIssues();

            using (var dialog = new ReportBuilderForm(
                _database,
                _imageService,
                _attachmentService,
                _customFieldDefinitions,
                _modelDisplayName ?? _modelKey,
                filtered,
                selected,
                _allIssues,
                initialScope))
            {
                dialog.ShowDialog(this);
            }
        }

        private void OpenTeamSyncDialog()
        {
            if (!EnsureDatabaseReady() || _syncService == null)
            {
                return;
            }

            var filtered = _bindingSource != null
                ? _bindingSource.List.OfType<Issue>().ToList()
                : new List<Issue>();

            using (var dialog = new SyncHubForm(
                _database,
                _syncService,
                _modelKey,
                _modelDisplayName ?? _modelKey,
                filtered,
                _oneDriveSyncCoordinator,
                _cloudSyncCoordinator))
            {
                dialog.ShowDialog(this);
                if (dialog.StorageConfigChanged)
                {
                    ReconnectCurrentDocument();
                }
                else
                {
                    if (dialog.ChannelConfigChanged)
                    {
                        ConfigureOneDriveAutoSync();
                    }

                    if (dialog.CloudConfigChanged)
                    {
                        ConfigureCloudAutoSync();
                    }

                    RefreshCloudConflictBadge();

                    if (dialog.DatabaseModified)
                    {
                        UpdateStorageStatusBadge();
                        SetDocumentControlsEnabled(true);
                        ReloadIssues();
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                        _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                }
            }
        }

        private void OpenTeamDirectoryDialog()
        {
            var syncFolder = TeamDirectoryScope;
            using (var dialog = new TeamDirectoryManagerForm(allowPick: false, initialTabIndex: 0, explicitSyncFolder: syncFolder))
            {
                dialog.ShowDialog(this);
                if (dialog.DirectorySaved)
                {
                    RefreshAssigneeFilter();
                    UpdateAllFilterButtonTexts();
                    UpdateBatchBarState();
                    ShowSelectedIssue();
                }
            }
        }

        private string[] GetCurrentUserIdentityTokens()
        {
            var settings = Loc.GetCurrentSettings();
            var winUser = TeamDirectoryService.GetCurrentWindowsUser();
            var shortWin = TeamDirectoryService.GetShortWindowsUser(winUser);
            var syncFolder = TeamDirectoryScope;
            var dirDoc = TeamDirectoryService.Load(syncFolder);
            var self = TeamDirectoryService.FindSelfMember(dirDoc, winUser);
            DesktopAuthService.TryGetActiveSession(out var cloudSession);
            return new[]
            {
                Loc.ResolveActorName(),
                cloudSession?.DisplayName,
                cloudSession?.Email,
                settings?.UserDisplayName,
                settings?.UserEmail,
                self?.DisplayName,
                self?.Email,
                self?.WindowsUser,
                TeamDirectoryService.GetShortWindowsUser(self?.WindowsUser),
                winUser,
                shortWin,
                Environment.UserName
            }
            .Where(token => !string.IsNullOrWhiteSpace(token))
            .Select(token => token.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        }

        private void OpenDesktopSignInDialog()
        {
            using (var dlg = new DesktopSignInForm("Navisworks"))
            {
                dlg.ShowDialog(FindForm());
                if (dlg.SessionChangedByDialog)
                {
                    UpdateAccountBadge();
                    ShowSelectedIssue();
                }
            }
        }

        private void OnDesktopAuthSessionChanged(object sender, EventArgs e)
        {
            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnDesktopAuthSessionChanged(sender, e))); } catch { }
                return;
            }

            UpdateAccountBadge();
            SetDocumentControlsEnabled(_database != null);
            UpdateBatchBarState();
            ShowSelectedIssue();
        }

        private void UpdateAccountBadge()
        {
            if (_accountButton == null || _accountButton.IsDisposed)
            {
                return;
            }

            if (DesktopAuthService.TryGetActiveSession(out var session))
            {
                var labelSource = !string.IsNullOrWhiteSpace(session.DisplayName)
                    ? session.DisplayName.Trim()
                    : (session.Email ?? string.Empty).Split('@')[0];
                if (labelSource.Length > 18)
                {
                    labelSource = labelSource.Substring(0, 17) + "…";
                }

                if (session.EffectiveIsSuperAdmin)
                {
                    _accountButton.Text = "★ " + labelSource;
                    _accountButton.BackColor = UiTheme.GoldSoft;
                    _accountButton.ForeColor = UiTheme.Gold;
                    _accountButton.FlatAppearance.BorderColor = UiTheme.Gold;
                }
                else
                {
                    _accountButton.Text = "● " + labelSource;
                    _accountButton.BackColor = UiTheme.BrandSoft;
                    _accountButton.ForeColor = UiTheme.BrandDark;
                    _accountButton.FlatAppearance.BorderColor = UiTheme.Brand;
                }
            }
            else
            {
                _accountButton.Text = Loc.Get("Auth.HeaderSignInPill");
                _accountButton.BackColor = UiTheme.Surface;
                _accountButton.ForeColor = UiTheme.BrandDark;
                _accountButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            }
        }

        private bool IsCurrentUserTeamAdmin()
        {
            var syncFolder = TeamDirectoryScope;
            return TeamDirectoryService.IsCurrentUserAdmin(null, syncFolder);
        }

        private bool IsCloudPullOnlyViewer()
        {
            if (_database == null)
            {
                return false;
            }

            var binding = _cloudSyncCoordinator?.Binding
                ?? Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            return SyncTransportPolicy.IsCloudBindingPullOnly(binding);
        }

        private bool IsDatabaseWritableForUser()
        {
            return _database != null && !_database.IsReadOnly && !IsCloudPullOnlyViewer();
        }

        private IList<TeamMemberEntry> LoadKnownTeamDirectoryMembersSafe()
        {
            try
            {
                return TeamDirectoryService.Load(TeamDirectoryScope)?.Members;
            }
            catch
            {
                return null;
            }
        }

        private bool CanCurrentUserChangeIssueStatus(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanChangeStatusInNavisworks(
                IsCurrentUserTeamAdmin(),
                issue,
                LoadKnownTeamDirectoryMembersSafe(),
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserEditIssueMetadata(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanEditIssueMetadata(
                IsCurrentUserTeamAdmin(),
                issue,
                LoadKnownTeamDirectoryMembersSafe(),
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserChangeIssueVisibility(Issue issue, bool targetPublished)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanChangeIssueVisibility(
                IsCurrentUserTeamAdmin(),
                issue,
                targetPublished,
                GetCurrentUserIdentityTokens());
        }

        private bool CanCurrentUserPublishDraft(Issue issue)
        {
            return issue != null && !issue.IsPublished && CanCurrentUserChangeIssueVisibility(issue, true);
        }

        private bool CanCurrentUserDeleteIssue(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return RevitCoordinateMath.CanDeleteIssueInNavisworks(
                IsCurrentUserTeamAdmin(),
                issue,
                GetCurrentUserIdentityTokens());
        }

        private void ConfigureOneDriveAutoSync()
        {
            DisposeOneDriveAutoSync();
            if (_database == null)
            {
                UpdateSyncStatusBadge(null);
                return;
            }

            // R4: never run Cloud + OneDrive auto-sync together (Cloud wins; OneDrive becomes manual).
            ShowSyncTransportNotice(SyncTransportPrompt.EnforceOnStartup(_database));

            var binding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || binding.ChannelId == Guid.Empty || string.IsNullOrWhiteSpace(binding.FolderPath))
            {
                UpdateSyncStatusBadge(null);
                return;
            }

            TryBackfillMissingClashElementIdsOnUiThread();

            var coordinator = new OneDriveAutoSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName ?? _modelKey,
                updated =>
                {
                    lock (_oneDriveBindingSaveGate)
                    {
                        var settings = Loc.GetCurrentSettings();
                        SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                        settings.UpsertOneDriveBinding(updated);
                        Loc.ApplySettings(settings, true);
                    }
                },
                enableBackgroundTimers: true);

            coordinator.StatusChanged += OnOneDriveSyncStatusChanged;
            coordinator.RemoteChangesApplied += OnOneDriveRemoteChangesApplied;
            _oneDriveSyncCoordinator = coordinator;
            UpdateSyncStatusBadge(coordinator.CurrentSnapshot);
        }

        private void DisposeOneDriveAutoSync()
        {
            _attemptedElementIdBackfillIds.Clear();
            var coordinator = _oneDriveSyncCoordinator;
            _oneDriveSyncCoordinator = null;
            if (coordinator != null)
            {
                coordinator.StatusChanged -= OnOneDriveSyncStatusChanged;
                coordinator.RemoteChangesApplied -= OnOneDriveRemoteChangesApplied;
                coordinator.Dispose();
            }

            UpdateSyncStatusBadge(null);
        }

        private void OnOneDriveSyncStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsControlDisposingOrDisposed())
                        {
                            UpdateSyncStatusBadge();
                        }
                    }));
                }
                catch
                {
                }
                return;
            }

            UpdateSyncStatusBadge();
        }

        private void ConfigureCloudAutoSync()
        {
            DisposeCloudAutoSync();
            if (_database == null || _syncService == null)
            {
                return;
            }

            // R4: a dual auto-sync left in settings downgrades OneDrive; restart it in manual mode.
            var transportNotice = SyncTransportPrompt.EnforceOnStartup(_database);
            if (transportNotice != null)
            {
                ShowSyncTransportNotice(transportNotice);
                if (_oneDriveSyncCoordinator != null)
                {
                    ConfigureOneDriveAutoSync();
                }
            }

            var binding = Loc.GetCurrentSettings().FindCloudSyncBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding == null || !binding.IsConfigured)
            {
                return;
            }

            var coordinator = new CloudSyncCoordinator(
                _database,
                _syncService,
                binding,
                _modelKey,
                _modelDisplayName ?? _modelKey,
                updated =>
                {
                    lock (_cloudBindingSaveGate)
                    {
                        var settings = Loc.GetCurrentSettings();
                        SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, updated);
                        settings.UpsertCloudSyncBinding(updated);
                        Loc.ApplySettings(settings, throwOnSaveFailure: true);
                    }
                },
                enableBackgroundTimers: true);

            coordinator.RemoteChangesApplied += OnCloudRemoteChangesApplied;
            coordinator.StatusChanged += OnCloudStatusChanged;
            _cloudSyncCoordinator = coordinator;
            UpdateCloudConflictBadge(coordinator.CurrentSnapshot);
            UpdateSyncStatusBadge();
            SetDocumentControlsEnabled(_database != null);
            ShowSelectedIssue();
        }

        private void DisposeCloudAutoSync()
        {
            var coordinator = _cloudSyncCoordinator;
            _cloudSyncCoordinator = null;
            if (coordinator != null)
            {
                coordinator.RemoteChangesApplied -= OnCloudRemoteChangesApplied;
                coordinator.StatusChanged -= OnCloudStatusChanged;
                coordinator.Dispose();
            }

            UpdateCloudConflictBadge(null);
            UpdateSyncStatusBadge();
            if (!IsControlDisposingOrDisposed() && _database != null)
            {
                SetDocumentControlsEnabled(true);
            }
        }

        /// <summary>R4: non-blocking notice when only one auto-sync transport was kept running.</summary>
        private void ShowSyncTransportNotice(string notice)
        {
            if (!string.IsNullOrWhiteSpace(notice) && _statusInfoLabel != null && !IsControlDisposingOrDisposed())
            {
                _statusInfoLabel.Text = notice;
            }
        }

        private void OnCloudStatusChanged(object sender, ChannelSyncSnapshot snapshot)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (!IsControlDisposingOrDisposed() && ReferenceEquals(sender, _cloudSyncCoordinator))
                {
                    UpdateCloudConflictBadge(snapshot);
                    UpdateSyncStatusBadge();
                    UpdateToolsButtonVisualState();
                    UpdateToolsButtonTooltip();
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        /// <summary>R3: shows the clickable Cloud conflict badge while retained conflict packages exist.</summary>
        private void UpdateCloudConflictBadge(ChannelSyncSnapshot snapshot)
        {
            if (_statusCloudConflictLabel == null || IsControlDisposingOrDisposed())
            {
                return;
            }

            var count = snapshot?.PendingConflictFiles?.Count ?? 0;
            _statusCloudConflictLabel.Visible = count > 0 && _cloudSyncCoordinator != null;
            _statusCloudConflictLabel.Text = count > 0 ? Loc.Format("CloudSync.ConflictBadge", count) : string.Empty;
            _statusCloudConflictLabel.ToolTipText = Loc.Get("Tip.CloudSync.ReviewConflicts");
        }

        private void RefreshCloudConflictBadge()
        {
            var coordinator = _cloudSyncCoordinator;
            UpdateCloudConflictBadge(coordinator == null
                ? null
                : new ChannelSyncSnapshot { PendingConflictFiles = coordinator.PendingConflictPackagePaths.ToList() });
        }

        private void ShowCloudConflictBadgeToolTip()
        {
            var owner = _statusCloudConflictLabel?.Owner;
            if (_toolTipDisposed || _toolTip == null || owner == null || owner.IsDisposed || !_statusCloudConflictLabel.Visible)
            {
                return;
            }

            var bounds = _statusCloudConflictLabel.Bounds;
            // Rich UiTheme tooltip (owner-drawn); placed above the status strip so it stays on screen.
            _toolTip.Show(Loc.Get("Tip.CloudSync.ReviewConflicts"), owner, bounds.Left, bounds.Top - 96, 8000);
        }

        private void HideCloudConflictBadgeToolTip()
        {
            var owner = _statusCloudConflictLabel?.Owner;
            if (!_toolTipDisposed && _toolTip != null && owner != null && !owner.IsDisposed)
            {
                _toolTip.Hide(owner);
            }
        }

        /// <summary>
        /// R3: opens the oldest retained Cloud conflict package in Sync Conflict Preview (Keep Local /
        /// Accept Incoming), then lets the coordinator clean up resolved packages and schedule a push.
        /// </summary>
        private void ResolveNextCloudConflict()
        {
            HideCloudConflictBadgeToolTip();
            var coordinator = _cloudSyncCoordinator;
            if (coordinator == null || _syncService == null || _database == null)
            {
                return;
            }

            var path = coordinator.PendingConflictPackagePaths.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(path))
            {
                coordinator.CompleteConflictResolution(null);
                if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Get("CloudSync.ConflictsNoneLeft");
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = coordinator.AnalyzePendingConflict(path);
                if (!analysis.Items.Any(item => item.Kind == SyncItemActionKind.Conflict))
                {
                    var left = coordinator.CompleteConflictResolution(null);
                    if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Format("CloudSync.ConflictsReviewedNotice", left);
                    return;
                }

                using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                    DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                {
                    if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                        analysis = null;
                        var remaining = coordinator.CompleteConflictResolution(mergeDialog.MergeResult);
                        ReloadIssues();
                        if (_statusInfoLabel != null) _statusInfoLabel.Text = Loc.Format("CloudSync.ConflictsReviewedNotice", remaining);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private void OnCloudRemoteChangesApplied(object sender, ChannelSyncRunResult runResult)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (IsControlDisposingOrDisposed() || _database == null)
                {
                    return;
                }

                ReloadIssues();
                if (_statusInfoLabel != null && runResult != null)
                {
                    var conflictSuffix = runResult.ConflictsDeferred > 0
                        ? " · " + Loc.Format("Channel.StatusConflicts", runResult.ConflictsDeferred)
                        : string.Empty;
                    _statusInfoLabel.Text = Loc.Format(
                        "CloudSync.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix);
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        private void OnOneDriveRemoteChangesApplied(object sender, ChannelSyncRunResult runResult)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            Action applyOnUi = () =>
            {
                if (IsControlDisposingOrDisposed() || _database == null)
                {
                    return;
                }

                ReloadIssues();
                if (_statusInfoLabel != null && runResult != null)
                {
                    var conflictSuffix = runResult.ConflictsDeferred > 0
                        ? " · " + Loc.Format("Channel.StatusConflicts", runResult.PendingConflictFiles.Count)
                        : string.Empty;
                    var highlightSuffix = runResult.ActorHighlights != null && runResult.ActorHighlights.Count > 0
                        ? " · " + string.Join(", ", runResult.ActorHighlights.Take(3))
                        : string.Empty;
                    _statusInfoLabel.Text = Loc.Format(
                        "Channel.SyncedNotice",
                        runResult.AddedCount,
                        runResult.UpdatedCount,
                        runResult.DeletedCount,
                        conflictSuffix) + highlightSuffix;
                }
            };

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    return;
                }

                try { BeginInvoke(applyOnUi); }
                catch { }
                return;
            }

            applyOnUi();
        }

        private void UpdateSyncStatusBadge(ChannelSyncSnapshot snapshot = null)
        {
            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (_statusSyncLabel != null)
            {
                var cloudCoordinator = _cloudSyncCoordinator;
                var cloudSnap = cloudCoordinator?.CurrentSnapshot;
                if (_database != null && cloudCoordinator != null && cloudSnap != null)
                {
                    _statusSyncLabel.Visible = true;
                    switch (cloudSnap.Status)
                    {
                        case ChannelAutoSyncStatus.Syncing:
                            _statusSyncLabel.Text = Loc.Get("Revit.CloudBadgeSyncing");
                            _statusSyncLabel.LinkColor = UiTheme.BrandDark;
                            _statusSyncLabel.ForeColor = UiTheme.BrandDark;
                            break;
                        case ChannelAutoSyncStatus.Conflict:
                            _statusSyncLabel.Text = Loc.Format("Revit.CloudBadgeConflicts", Math.Max(1, cloudSnap.PendingConflictFiles.Count));
                            _statusSyncLabel.LinkColor = UiTheme.Warn;
                            _statusSyncLabel.ForeColor = UiTheme.Warn;
                            break;
                        case ChannelAutoSyncStatus.Error:
                            _statusSyncLabel.Text = Loc.Get("Revit.CloudBadgeError");
                            _statusSyncLabel.LinkColor = UiTheme.Danger;
                            _statusSyncLabel.ForeColor = UiTheme.Danger;
                            break;
                        case ChannelAutoSyncStatus.Offline:
                            _statusSyncLabel.Text = cloudSnap.PendingOutboxCount > 0
                                ? Loc.Format("CloudSync.OfflinePendingSummary", cloudSnap.PendingOutboxCount)
                                : Loc.Get("Revit.CloudBadgeOffline");
                            _statusSyncLabel.LinkColor = cloudSnap.PendingOutboxCount > 0 ? UiTheme.Warn : UiTheme.Ink3;
                            _statusSyncLabel.ForeColor = cloudSnap.PendingOutboxCount > 0 ? UiTheme.Warn : UiTheme.Ink3;
                            break;
                        case ChannelAutoSyncStatus.Disabled:
                            _statusSyncLabel.Text = Loc.Get("CloudSync.StatusBarManual");
                            _statusSyncLabel.LinkColor = UiTheme.Ink3;
                            _statusSyncLabel.ForeColor = UiTheme.Ink3;
                            break;
                        default:
                            var cloudTime = cloudSnap.LastSyncedAtUtc.HasValue
                                ? cloudSnap.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                                : "OK";
                            var revPart = cloudSnap.LastSnapshotRevision > 0
                                ? "rev #" + cloudSnap.LastSnapshotRevision.ToString(CultureInfo.InvariantCulture) + " · "
                                : string.Empty;
                            var targetTag = cloudCoordinator.Binding?.ShortTargetTag;
                            var syncedArg = !string.IsNullOrWhiteSpace(targetTag)
                                ? targetTag + " · " + revPart + cloudTime
                                : revPart + cloudTime;
                            _statusSyncLabel.Text = Loc.Format("Revit.CloudBadgeSynced", syncedArg);
                            _statusSyncLabel.LinkColor = UiTheme.Success;
                            _statusSyncLabel.ForeColor = UiTheme.Success;
                            break;
                    }

                    _statusSyncLabel.ToolTipText = string.Empty;
                }
                else
                {
                    var odSnap = _oneDriveSyncCoordinator != null
                        ? (snapshot ?? _oneDriveSyncCoordinator.CurrentSnapshot)
                        : null;
                    if (_database == null || _oneDriveSyncCoordinator == null || odSnap == null)
                    {
                        _statusSyncLabel.Visible = false;
                        _statusSyncLabel.Text = string.Empty;
                        _statusSyncLabel.ToolTipText = string.Empty;
                    }
                    else
                    {
                        _statusSyncLabel.Visible = true;
                        var timeText = odSnap.LastSyncedAtUtc.HasValue
                            ? odSnap.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                            : string.Empty;

                        switch (odSnap.Status)
                        {
                            case ChannelAutoSyncStatus.Syncing:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusSyncing");
                                _statusSyncLabel.LinkColor = UiTheme.BrandDark;
                                _statusSyncLabel.ForeColor = UiTheme.BrandDark;
                                break;
                            case ChannelAutoSyncStatus.Conflict:
                                _statusSyncLabel.Text = Loc.Format("Channel.StatusConflicts", Math.Max(1, odSnap.PendingConflictFiles.Count));
                                _statusSyncLabel.LinkColor = UiTheme.Warn;
                                _statusSyncLabel.ForeColor = UiTheme.Warn;
                                break;
                            case ChannelAutoSyncStatus.Offline:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusOffline");
                                _statusSyncLabel.LinkColor = UiTheme.Ink3;
                                _statusSyncLabel.ForeColor = UiTheme.Ink3;
                                break;
                            case ChannelAutoSyncStatus.Disabled:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusManual");
                                _statusSyncLabel.LinkColor = UiTheme.Ink3;
                                _statusSyncLabel.ForeColor = UiTheme.Ink3;
                                break;
                            case ChannelAutoSyncStatus.Error:
                                _statusSyncLabel.Text = Loc.Get("Channel.StatusError");
                                _statusSyncLabel.LinkColor = UiTheme.Danger;
                                _statusSyncLabel.ForeColor = UiTheme.Danger;
                                break;
                            default:
                                _statusSyncLabel.Text = Loc.Format("Channel.StatusSynced", timeText).Trim();
                                _statusSyncLabel.LinkColor = UiTheme.Success;
                                _statusSyncLabel.ForeColor = UiTheme.Success;
                                break;
                        }

                        _statusSyncLabel.ToolTipText = string.Empty;
                    }
                }
            }

            UpdateToolsButtonVisualState();
            UpdateToolsButtonTooltip();
        }

        private void ShowSyncStatusBadgeToolTip()
        {
            var owner = _statusSyncLabel?.Owner;
            if (_toolTipDisposed || _toolTip == null || owner == null || owner.IsDisposed || !_statusSyncLabel.Visible)
            {
                return;
            }

            string tip = null;
            if (_cloudSyncCoordinator != null)
            {
                GetSyncIndicatorState(out _, out var statusLine);
                var cloudSnap = _cloudSyncCoordinator.CurrentSnapshot;
                var detail = statusLine;
                if (!string.IsNullOrWhiteSpace(cloudSnap?.LastError) &&
                    (string.IsNullOrWhiteSpace(detail) || !detail.Contains(cloudSnap.LastError)))
                {
                    detail = string.IsNullOrWhiteSpace(detail)
                        ? cloudSnap.LastError
                        : detail + " · " + cloudSnap.LastError;
                }

                tip = Loc.Get("Tip.CloudDirectStatus");
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    tip += Environment.NewLine + "💡 " + detail;
                }
            }
            else if (_oneDriveSyncCoordinator != null)
            {
                var odSnap = _oneDriveSyncCoordinator.CurrentSnapshot;
                var detail = string.IsNullOrWhiteSpace(odSnap?.LastError)
                    ? (_oneDriveSyncCoordinator.Binding?.FolderPath ?? string.Empty)
                    : odSnap.LastError;
                tip = Loc.Get("Tip.OneDriveStatusBadge");
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    tip += Environment.NewLine + "💡 " + detail;
                }
            }

            if (string.IsNullOrWhiteSpace(tip))
            {
                return;
            }

            var bounds = _statusSyncLabel.Bounds;
            _toolTip.Show(tip, owner, Math.Max(4, bounds.Left), bounds.Top - 104, 8000);
        }

        private void HideSyncStatusBadgeToolTip()
        {
            var owner = _statusSyncLabel?.Owner;
            if (!_toolTipDisposed && _toolTip != null && owner != null && !owner.IsDisposed)
            {
                _toolTip.Hide(owner);
            }
        }

        private void ToolsButton_Paint(object sender, PaintEventArgs e)
        {
            if (IsControlDisposingOrDisposed() || _toolsButton == null || _toolsButton.IsDisposed)
            {
                return;
            }

            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var isMenuOpen = _toolsMenu != null && !_toolsMenu.IsDisposed && _toolsMenu.Visible;
            var barColor = isMenuOpen
                ? UiTheme.BrandDark
                : (_toolsButton.Enabled ? UiTheme.Ink : UiTheme.Ink3);

            var cx = _toolsButton.Width / 2f;
            var cy = _toolsButton.Height / 2f;
            using (var pen = new Pen(barColor, 1.7f)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            })
            {
                g.DrawLine(pen, cx - 5.5f, cy - 4.0f, cx + 5.5f, cy - 4.0f);
                g.DrawLine(pen, cx - 5.5f, cy, cx + 5.5f, cy);
                g.DrawLine(pen, cx - 5.5f, cy + 4.0f, cx + 5.5f, cy + 4.0f);
            }

            GetSyncIndicatorState(out var dotColor, out _);
            const float dotSize = 6.0f;
            var dotRect = new RectangleF(_toolsButton.Width - dotSize - 3.0f, 3.0f, dotSize, dotSize);
            var haloRect = RectangleF.Inflate(dotRect, 1.1f, 1.1f);
            var haloColor = isMenuOpen ? UiTheme.BrandSoft : UiTheme.Surface;
            using (var haloBrush = new SolidBrush(haloColor))
            {
                g.FillEllipse(haloBrush, haloRect);
            }

            using (var dotBrush = new SolidBrush(dotColor))
            {
                g.FillEllipse(dotBrush, dotRect);
            }
        }

        private void UpdateToolsButtonVisualState()
        {
            if (IsControlDisposingOrDisposed() || _toolsButton == null || _toolsButton.IsDisposed)
            {
                return;
            }

            var isMenuOpen = _toolsMenu != null && !_toolsMenu.IsDisposed && _toolsMenu.Visible;
            var targetBack = isMenuOpen ? UiTheme.BrandSoft : UiTheme.Surface;
            var targetBorder = isMenuOpen ? UiTheme.Brand : UiTheme.Line;

            if (_toolsButton.BackColor != targetBack)
            {
                _toolsButton.BackColor = targetBack;
            }

            if (_toolsButton.FlatAppearance.BorderColor != targetBorder)
            {
                _toolsButton.FlatAppearance.BorderColor = targetBorder;
            }

            _toolsButton.Invalidate();
        }

        private void UpdateToolsButtonTooltip()
        {
            if (_toolTipDisposed || IsControlDisposingOrDisposed() || _toolsButton == null || _toolsButton.IsDisposed)
            {
                return;
            }

            GetSyncIndicatorState(out _, out var statusLine);
            var baseTip = _cloudSyncCoordinator != null ? Loc.Get("Tip.CloudDirectStatus") : Loc.Get("Tip.ToolbarTools");
            var tip = string.IsNullOrWhiteSpace(statusLine)
                ? baseTip
                : baseTip + Environment.NewLine + "💡 " + statusLine;
            if (!string.Equals(_lastToolsButtonTooltip, tip, StringComparison.Ordinal))
            {
                _lastToolsButtonTooltip = tip;
                _toolTip.SetToolTip(_toolsButton, tip);
            }
        }

        private void GetSyncIndicatorState(out System.Drawing.Color dotColor, out string statusLine)
        {
            var cloudCoordinator = _cloudSyncCoordinator;
            var cloudSnapshot = cloudCoordinator?.CurrentSnapshot;
            if (_database != null && cloudCoordinator != null && cloudSnapshot != null)
            {
                var cloudTime = cloudSnapshot.LastSyncedAtUtc.HasValue
                    ? cloudSnapshot.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                    : string.Empty;
                switch (cloudSnapshot.Status)
                {
                    case ChannelAutoSyncStatus.Syncing:
                        dotColor = UiTheme.Brand;
                        statusLine = Loc.Get("CloudSync.SyncingStatus");
                        return;
                    case ChannelAutoSyncStatus.Conflict:
                        dotColor = UiTheme.Warn;
                        statusLine = Loc.Format("CloudSync.ConflictPendingSummary", Math.Max(1, cloudSnapshot.PendingConflictFiles.Count));
                        return;
                    case ChannelAutoSyncStatus.Error:
                        dotColor = UiTheme.Danger;
                        statusLine = string.IsNullOrWhiteSpace(cloudSnapshot.LastError)
                            ? Loc.Get("Channel.StatusError")
                            : Loc.Get("Channel.StatusError") + ": " + cloudSnapshot.LastError;
                        return;
                    case ChannelAutoSyncStatus.Offline:
                        dotColor = cloudSnapshot.PendingOutboxCount > 0 ? UiTheme.Warn : UiTheme.Ink3;
                        statusLine = cloudSnapshot.PendingOutboxCount > 0
                            ? Loc.Format("CloudSync.OfflinePendingSummary", cloudSnapshot.PendingOutboxCount)
                            : Loc.Get("Channel.StatusOffline");
                        return;
                    case ChannelAutoSyncStatus.Disabled:
                        dotColor = UiTheme.Ink3;
                        statusLine = Loc.Text("Cloud Sync: Manual mode", "สถานะ Cloud Sync: โหมดซิงก์ด้วยตนเอง");
                        return;
                    default:
                        dotColor = System.Drawing.Color.FromArgb(0x16, 0xA3, 0x4A);
                        statusLine = cloudSnapshot.LastSnapshotRevision > 0
                            ? Loc.Format("CloudSync.DirectSyncedSummary", cloudSnapshot.LastSnapshotRevision)
                              + (string.IsNullOrEmpty(cloudTime) ? string.Empty : " · " + cloudTime)
                            : Loc.Format("Channel.StatusSynced", cloudTime).Trim();
                        return;
                }
            }

            var coordinator = _oneDriveSyncCoordinator;
            var snapshot = coordinator?.CurrentSnapshot;
            if (_database != null && coordinator != null && snapshot != null)
            {
                var timeText = snapshot.LastSyncedAtUtc.HasValue
                    ? snapshot.LastSyncedAtUtc.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                    : string.Empty;
                switch (snapshot.Status)
                {
                    case ChannelAutoSyncStatus.Syncing:
                        dotColor = UiTheme.Brand;
                        statusLine = Loc.Get("Channel.StatusSyncing");
                        return;
                    case ChannelAutoSyncStatus.Conflict:
                        dotColor = UiTheme.Warn;
                        statusLine = Loc.Format("Channel.StatusConflicts", Math.Max(1, snapshot.PendingConflictFiles.Count));
                        return;
                    case ChannelAutoSyncStatus.Error:
                        dotColor = UiTheme.Danger;
                        statusLine = string.IsNullOrWhiteSpace(snapshot.LastError)
                            ? Loc.Get("Channel.StatusError")
                            : Loc.Get("Channel.StatusError") + ": " + snapshot.LastError;
                        return;
                    case ChannelAutoSyncStatus.Offline:
                        dotColor = UiTheme.Ink3;
                        statusLine = Loc.Get("Channel.StatusOffline");
                        return;
                    case ChannelAutoSyncStatus.Disabled:
                        dotColor = UiTheme.Ink3;
                        statusLine = Loc.Text("Team Sync: Auto-sync paused", "สถานะ Sync: พักการซิงค์อัตโนมัติ");
                        return;
                    default:
                        dotColor = System.Drawing.Color.FromArgb(0x16, 0xA3, 0x4A);
                        statusLine = Loc.Format("Channel.StatusSynced", timeText).Trim();
                        return;
                }
            }

            if (_database == null)
            {
                dotColor = UiTheme.Ink3;
                statusLine = Loc.Text("Sync: No model open", "สถานะ Sync: ยังไม่ได้เปิดโมเดล");
                return;
            }

            if (_database.IsReadOnly)
            {
                dotColor = UiTheme.Danger;
                statusLine = Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason);
                return;
            }

            if (_database.EffectiveStorageMode != DatabaseStorageMode.LocalAppData)
            {
                dotColor = System.Drawing.Color.FromArgb(0x16, 0xA3, 0x4A);
                statusLine = Loc.Text("Sync: Shared DB active", "สถานะ Sync: เชื่อมต่อ Shared DB แล้ว");
                return;
            }

            dotColor = UiTheme.Ink3;
            statusLine = Loc.Text(
                "Sync: Local SQLite only (use ☰ > Team Sync to connect)",
                "สถานะ Sync: Local เท่านั้น (กด ☰ > ซิงค์ทีม เพื่อเชื่อมต่อ)");
        }

        private void StatusSyncLabel_Click(object sender, EventArgs e)
        {
            HideSyncStatusBadgeToolTip();
            if (_cloudSyncCoordinator != null)
            {
                if (_cloudSyncCoordinator.PendingConflictCount > 0)
                {
                    ResolveNextCloudConflict();
                    return;
                }

                OpenTeamSyncDialog();
                return;
            }

            var coordinator = _oneDriveSyncCoordinator;
            var snapshot = coordinator?.CurrentSnapshot;
            if (coordinator != null && snapshot != null && snapshot.PendingConflictFiles.Count > 0)
            {
                ResolveNextChannelConflict(coordinator, snapshot.PendingConflictFiles[0]);
                return;
            }

            OpenTeamSyncDialog();
        }

        private void ResolveNextChannelConflict(OneDriveAutoSyncCoordinator coordinator, string conflictFilePath)
        {
            if (coordinator == null || string.IsNullOrWhiteSpace(conflictFilePath) || !File.Exists(conflictFilePath) || _syncService == null || _database == null)
            {
                OpenTeamSyncDialog();
                return;
            }

            SyncPackageAnalysis analysis = null;
            try
            {
                analysis = _syncService.AnalyzePackage(
                    conflictFilePath,
                    _modelKey,
                    _modelDisplayName ?? _modelKey,
                    coordinator.Binding.ChannelId,
                    coordinator.Binding.LastPushWatermarkUtc);
                if (analysis.IsSameChannelPeer)
                {
                    analysis.CrossModelApproved = true;
                }

                using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                    DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                {
                    if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                    {
                        if (mergeDialog.MergeResult.LocalResolutions > 0)
                            coordinator.MarkLocalDirtyAndSchedulePush();
                        coordinator.PullPendingNow();
                        if (mergeDialog.MergeResult.LocalResolutions > 0)
                            coordinator.PushPendingNow();
                        ReloadIssues();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private void ReconnectCurrentDocument()
        {
            if (string.IsNullOrWhiteSpace(_modelKey))
            {
                return;
            }

            var key = _modelKey;
            var name = _modelDisplayName;
            DetachDocument();
            try
            {
                BIMIssueManagerPlugin.EnsureSqliteReady();
                var db = new IssueDatabase(key);
                AttachExplicitDocument(db, name, key);
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = db.IsReadOnly
                        ? Loc.Format("Storage.ReadOnlyBanner", db.ReadOnlyReason)
                        : Loc.Get("Storage.ModeApplied");
                }
            }
            catch (Exception ex)
            {
                DetachDocument();
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool EnsureDatabaseWritable()
        {
            if (_database == null)
            {
                return false;
            }

            if (IsCloudPullOnlyViewer())
            {
                MessageBox.Show(
                    this,
                    Loc.Get("CloudPicker.ViewerBannerDesc"),
                    Loc.Get("CloudPicker.ViewerBannerTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return false;
            }

            if (!_database.IsReadOnly)
            {
                return true;
            }

            MessageBox.Show(
                this,
                Loc.Format("Storage.ReadOnlyBlocked", _database.ReadOnlyReason),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        private void UpdateStorageStatusBadge()
        {
            string badgeText;
            System.Drawing.Color foreColor;
            System.Drawing.Color backColor;
            string tipText;

            if (_database == null)
            {
                badgeText = Loc.Get("Storage.BadgeLocal");
                foreColor = UiTheme.Ink3;
                backColor = System.Drawing.Color.Transparent;
                tipText = badgeText;
            }
            else if (_database.IsReadOnly)
            {
                badgeText = string.IsNullOrWhiteSpace(_database.LockOwnerDisplay)
                    ? Loc.Get("Storage.BadgeReadOnly")
                    : Loc.Format("Storage.BadgeReadOnlyOwner", _database.LockOwnerDisplay);
                foreColor = UiTheme.Danger;
                backColor = UiTheme.DangerSoft;
                tipText = Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason)
                    + Environment.NewLine + _database.DatabasePath;
            }
            else if (_database.EffectiveStorageMode != DatabaseStorageMode.LocalAppData)
            {
                badgeText = Loc.Get("Storage.BadgeSharedRw");
                foreColor = UiTheme.BrandDark;
                backColor = UiTheme.BrandSoft;
                tipText = _database.DatabasePath;
                if (_database.IsCloudSyncWarning)
                {
                    tipText += Environment.NewLine + Loc.Format("Storage.CloudWarning", _database.CloudSyncProvider);
                }
            }
            else
            {
                badgeText = Loc.Get("Storage.BadgeLocal");
                foreColor = UiTheme.Ink2;
                backColor = System.Drawing.Color.Transparent;
                tipText = _database.DatabasePath;
            }

            if (IsControlDisposingOrDisposed())
            {
                return;
            }

            if (_headerStorageBadge != null)
            {
                _headerStorageBadge.Text = badgeText;
                _headerStorageBadge.ForeColor = foreColor;
                _headerStorageBadge.BackColor = backColor;
                if (!_toolTipDisposed)
                {
                    _toolTip.SetToolTip(_headerStorageBadge, tipText);
                }
            }

            if (_statusStorageLabel != null)
            {
                _statusStorageLabel.Text = badgeText;
                _statusStorageLabel.ForeColor = foreColor;
                _statusStorageLabel.ToolTipText = tipText;
            }

            UpdateToolsButtonVisualState();
            UpdateToolsButtonTooltip();
        }

        private void ImportBimsyncPackage()
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable() || _syncService == null)
            {
                return;
            }

            using (var openDialog = new OpenFileDialog())
            {
                openDialog.Filter = "BIM Sync Package (*.bimsync)|*.bimsync|All files (*.*)|*.*";
                openDialog.Title = Loc.Get("Sync.ImportButton");
                if (openDialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previewDatabase = _database;
                SyncPackageAnalysis analysis = null;
                try
                {
                    analysis = _syncService.AnalyzePackage(
                        openDialog.FileName,
                        _modelKey,
                        _modelDisplayName ?? _modelKey);

                    if (!analysis.IsExactModelHashMatch)
                    {
                        var confirm = MessageBox.Show(
                            this,
                            Loc.Format(
                                "Merge.ModelMismatchConfirm",
                                analysis.Manifest.SourceModelName,
                                _modelDisplayName ?? _modelKey),
                            Loc.Get("Common.AppTitle"),
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning);

                        if (confirm != DialogResult.Yes)
                        {
                            return;
                        }
                        analysis.CrossModelApproved = true;
                    }

                    using (var mergeForm = new SyncMergePreviewForm(_syncService, analysis, () =>
                        DocumentRecovery.Key(previewDatabase, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                    {
                        if (mergeForm.ShowDialog(this) == DialogResult.OK && mergeForm.MergeResult != null)
                        {
                            if (mergeForm.MergeResult.LocalResolutions > 0)
                                _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                            ReloadIssues();
                            if (_statusInfoLabel != null)
                            {
                                var r = mergeForm.MergeResult;
                                _statusInfoLabel.Text = Loc.Format(
                                    "Merge.CompletedNotice",
                                    r.AddedCount,
                                    r.UpdatedCount,
                                    r.DeletedCount);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        this,
                        ex.Message,
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                    if (analysis != null)
                    {
                        ReloadIssues();
                        var pending = DocumentRecovery.Recover(_database, GetActiveDocumentForModel(false));
                        if (pending != null && _statusInfoLabel != null) _statusInfoLabel.Text = pending;
                    }
                }
            }
        }

        private string BuildSavedViewsSignature()
        {
            var custom = _savedFilterViews == null
                ? string.Empty
                : string.Join(";", _savedFilterViews.Select(v => v.Id + ":" + v.Name + ":" + v.IconTag));
            return (Loc.IsThai ? "1" : "0")
                + "|" + (_database != null ? "1" : "0")
                + "|" + (_activeBuiltInViewKey ?? string.Empty)
                + "|" + (_activeSavedViewId.HasValue ? _activeSavedViewId.Value.ToString("N") : string.Empty)
                + "|" + custom;
        }

        private void RefreshSavedViewsBar()
        {
            if (_savedViewsBar == null)
            {
                return;
            }

            var signature = BuildSavedViewsSignature();
            if (string.Equals(_lastSavedViewsSignature, signature, StringComparison.Ordinal))
            {
                return;
            }

            _lastSavedViewsSignature = signature;
            DisposeSavedViewsMoreMenu();
            _savedViewsBar.SuspendLayout();
            try
            {
                _savedViewItems.Clear();
                _hiddenSavedViewItems.Clear();
                _savedViewsFlow = null;
                _savedViewsMoreButton = null;
                _saveViewButton = null;

                while (_savedViewsBar.Controls.Count > 0)
                {
                    var ctrl = _savedViewsBar.Controls[0];
                    _savedViewsBar.Controls.RemoveAt(0);
                    ctrl.Dispose();
                }

                _savedViewsFlow = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    BackColor = System.Drawing.Color.Transparent,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };

                AddBuiltInViewOverflowItem("all", "◆ " + Loc.Get("Views.AllCompact"));
                AddBuiltInViewOverflowItem("critical", "⚑ " + Loc.Get("Views.CriticalCompact"));
                AddBuiltInViewOverflowItem("overdue", "⏰ " + Loc.Get("Views.OverdueCompact"));
                AddBuiltInViewOverflowItem("drafts", "✎ " + Loc.Get("Views.DraftsCompact"));

                if (_savedFilterViews != null)
                {
                    foreach (var view in _savedFilterViews)
                    {
                        var prefix = string.IsNullOrWhiteSpace(view.IconTag) ? "★" : view.IconTag;
                        var label = prefix + " " + view.Name;
                        var isActive = _activeSavedViewId.HasValue && _activeSavedViewId.Value == view.Id;
                        var pill = CreateCustomSavedViewPill(view, isActive);
                        _savedViewsFlow.Controls.Add(pill);
                        _savedViewItems.Add(new SavedViewOverflowEntry
                        {
                            Control = pill,
                            CustomView = view,
                            DisplayText = label,
                            IsActive = isActive
                        });
                    }
                }

                _savedViewsMoreButton = CreateSavedViewPillButton(Loc.Get("Filter.More"), false);
                _savedViewsMoreButton.Margin = new Padding(0, 1, 0, 1);
                _savedViewsMoreButton.Visible = false;
                _savedViewsMoreButton.Click += SavedViewsMoreButton_Click;
                _toolTip.SetToolTip(_savedViewsMoreButton, Loc.Get("Tip.SavedViewsMore"));
                _savedViewsFlow.Controls.Add(_savedViewsMoreButton);

                _saveViewButton = new Button
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlatStyle = FlatStyle.Flat,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Brand,
                    BackColor = UiTheme.Surface,
                    Cursor = Cursors.Hand,
                    Padding = new Padding(6, 2, 6, 2),
                    Margin = new Padding(4, 1, 0, 1),
                    Anchor = AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom,
                    Text = Loc.Get("Views.SaveCompact"),
                    Enabled = _database != null,
                    UseMnemonic = false
                };
                _saveViewButton.FlatAppearance.BorderColor = UiTheme.Brand;
                _saveViewButton.FlatAppearance.BorderSize = 1;
                _saveViewButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
                _saveViewButton.Click += (s, e) => SaveCurrentFilterView();
                _toolTip.SetToolTip(_saveViewButton, Loc.Get("Tip.SaveView"));

                _savedViewsBar.Controls.Add(_savedViewsFlow, 0, 0);
                _savedViewsBar.Controls.Add(_saveViewButton, 1, 0);
            }
            finally
            {
                _savedViewsBar.ResumeLayout(true);
            }

            UpdateSavedViewsOverflowLayout(GetCurrentResponsiveWidth());
        }

        private void AddBuiltInViewOverflowItem(string viewKey, string label)
        {
            var isActive = string.Equals(_activeBuiltInViewKey, viewKey, StringComparison.Ordinal);
            var btn = CreateBuiltInViewButton(viewKey, label);
            _savedViewsFlow.Controls.Add(btn);
            _savedViewItems.Add(new SavedViewOverflowEntry
            {
                Control = btn,
                BuiltInKey = viewKey,
                DisplayText = label,
                IsActive = isActive
            });
        }

        private Button CreateBuiltInViewButton(string viewKey, string label)
        {
            var isActive = string.Equals(_activeBuiltInViewKey, viewKey, StringComparison.Ordinal);
            var btn = CreateSavedViewPillButton(label, isActive);
            btn.Click += (s, e) => ApplyBuiltInView(viewKey);
            return btn;
        }

        private Control CreateCustomSavedViewPill(SavedFilterView view, bool isActive)
        {
            var container = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0, 1, 3, 1),
                Padding = Padding.Empty,
                BackColor = isActive ? UiTheme.BrandSoft : UiTheme.SurfaceAlt
            };

            var prefix = string.IsNullOrWhiteSpace(view.IconTag) ? "★" : view.IconTag;
            var mainBtn = CreateSavedViewPillButton(prefix + " " + view.Name, isActive);
            mainBtn.Margin = Padding.Empty;
            mainBtn.Click += (s, e) => ApplySavedFilterView(view);

            var delBtn = new Button
            {
                AutoSize = false,
                Width = 18,
                Height = Math.Max(22, mainBtn.PreferredSize.Height),
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                BackColor = isActive ? UiTheme.BrandSoft : UiTheme.SurfaceAlt,
                Cursor = Cursors.Hand,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                Text = "×"
            };
            delBtn.FlatAppearance.BorderColor = isActive ? UiTheme.Brand : UiTheme.LineStrong;
            delBtn.FlatAppearance.BorderSize = 1;
            delBtn.FlatAppearance.MouseOverBackColor = UiTheme.DangerSoft;
            delBtn.Click += (s, e) => DeleteCustomSavedView(view);

            container.Controls.Add(mainBtn);
            container.Controls.Add(delBtn);
            return container;
        }

        private static Button CreateSavedViewPillButton(string text, bool isActive)
        {
            var btn = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Padding = new Padding(5, 2, 5, 2),
                Margin = new Padding(0, 1, 3, 1),
                Text = text,
                UseMnemonic = false
            };
            ApplySavedViewPillStyle(btn, isActive);
            return btn;
        }

        private static void ApplySavedViewPillStyle(Button btn, bool isActive)
        {
            btn.Font = isActive ? UiTheme.SmallBoldFont : UiTheme.SmallFont;
            btn.ForeColor = isActive ? UiTheme.BrandDark : UiTheme.Ink2;
            btn.BackColor = isActive ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;
            btn.FlatAppearance.BorderColor = isActive ? UiTheme.Brand : UiTheme.LineStrong;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
        }

        private void ClearAllFilterSelectionsOnly()
        {
            _searchTextBox.Clear();
            _selectedStatuses.Clear();
            _selectedPriorities.Clear();
            _selectedAssignees.Clear();
            _selectedDueFilters.Clear();
            _selectedSources.Clear();
            _selectedTypes.Clear();
            _selectedRootCauses.Clear();
            _selectedVisibility.Clear();
            _selectedWatchers.Clear();
            _filterOverdueOnly = false;
        }

        private void ApplyBuiltInView(string viewKey)
        {
            _suppressSavedViewReset = true;
            try
            {
                ClearAllFilterSelectionsOnly();
                _activeBuiltInViewKey = viewKey ?? "all";
                _activeSavedViewId = null;

                switch (_activeBuiltInViewKey)
                {
                    case "critical":
                        _selectedStatuses.Add(IssueStatus.Open);
                        _selectedPriorities.Add(IssuePriority.Critical);
                        _selectedVisibility.Add(true);
                        break;

                    case "overdue":
                        _selectedDueFilters.Add(DueDateFilterOption.Overdue);
                        _selectedVisibility.Add(true);
                        break;

                    case "drafts":
                        _selectedVisibility.Add(false);
                        break;
                }

                UpdateAllFilterButtonTexts();
                RefreshSavedViewsBar();
                ApplyFilters();
            }
            finally
            {
                _suppressSavedViewReset = false;
            }
        }

        private void ApplySavedFilterView(SavedFilterView view)
        {
            if (view == null)
            {
                return;
            }

            _suppressSavedViewReset = true;
            try
            {
                ClearAllFilterSelectionsOnly();
                _activeBuiltInViewKey = string.Empty;
                _activeSavedViewId = view.Id;

                _searchTextBox.Text = view.SearchText ?? string.Empty;

                foreach (var val in SavedFilterView.ParseCsv(view.StatusesCsv))
                {
                    if (Enum.TryParse<IssueStatus>(val, true, out var status))
                    {
                        _selectedStatuses.Add(status);
                    }
                }
                foreach (var val in SavedFilterView.ParseCsv(view.PrioritiesCsv))
                {
                    if (Enum.TryParse<IssuePriority>(val, true, out var priority))
                    {
                        _selectedPriorities.Add(priority);
                    }
                }
                foreach (var val in SavedFilterView.ParseCsv(view.AssigneesCsv))
                {
                    _selectedAssignees.Add(val);
                }
                foreach (var val in SavedFilterView.ParseCsv(view.DueFiltersCsv))
                {
                    if (Enum.TryParse<DueDateFilterOption>(val, true, out var dueOpt))
                    {
                        _selectedDueFilters.Add(dueOpt);
                    }
                }
                foreach (var val in SavedFilterView.ParseCsv(view.SourcesCsv))
                {
                    if (Enum.TryParse<IssueSourceType>(val, true, out var source))
                    {
                        _selectedSources.Add(source);
                    }
                }
                foreach (var val in SavedFilterView.ParseCsv(view.TypesCsv))
                {
                    _selectedTypes.Add(val);
                }
                foreach (var val in SavedFilterView.ParseCsv(view.RootCausesCsv))
                {
                    _selectedRootCauses.Add(Loc.RootCauseCanonicalFromInput(val));
                }
                foreach (var val in SavedFilterView.ParseCsv(view.VisibilityCsv))
                {
                    if (bool.TryParse(val, out var vis))
                    {
                        _selectedVisibility.Add(vis);
                    }
                }
                foreach (var val in SavedFilterView.ParseCsv(view.WatchersCsv))
                {
                    _selectedWatchers.Add(val);
                }

                UpdateAllFilterButtonTexts();
                RefreshSavedViewsBar();
                ApplyFilters();
            }
            finally
            {
                _suppressSavedViewReset = false;
            }
        }

        private SavedFilterView CaptureCurrentFilterView()
        {
            return new SavedFilterView
            {
                Id = Guid.NewGuid(),
                SearchText = (_searchTextBox.Text ?? string.Empty).Trim(),
                StatusesCsv = SavedFilterView.JoinCsv(_selectedStatuses.Select(s => s.ToString())),
                PrioritiesCsv = SavedFilterView.JoinCsv(_selectedPriorities.Select(p => p.ToString())),
                AssigneesCsv = SavedFilterView.JoinCsv(_selectedAssignees),
                DueFiltersCsv = SavedFilterView.JoinCsv(_selectedDueFilters.Select(d => d.ToString())),
                SourcesCsv = SavedFilterView.JoinCsv(_selectedSources.Select(s => s.ToString())),
                TypesCsv = SavedFilterView.JoinCsv(_selectedTypes),
                RootCausesCsv = SavedFilterView.JoinCsv(_selectedRootCauses),
                VisibilityCsv = SavedFilterView.JoinCsv(_selectedVisibility.Select(v => v ? "true" : "false")),
                WatchersCsv = SavedFilterView.JoinCsv(_selectedWatchers),
                CreatedAtUtc = DateTime.UtcNow
            };
        }

        private string BuildFilterCriteriaSummary()
        {
            var parts = new List<string>();
            var search = (_searchTextBox.Text ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(search)) parts.Add("Search: \"" + search + "\"");
            if (_selectedStatuses.Count > 0) parts.Add("Status: " + string.Join(", ", _selectedStatuses.Select(IssueStatusDisplay.GetDisplayName)));
            if (_selectedPriorities.Count > 0) parts.Add("Priority: " + string.Join(", ", _selectedPriorities.Select(Loc.Priority)));
            if (_selectedAssignees.Count > 0) parts.Add("Assignee: " + _selectedAssignees.Count + " selected");
            if (_selectedDueFilters.Count > 0) parts.Add("Due: " + string.Join(", ", _selectedDueFilters));
            if (_selectedSources.Count > 0) parts.Add("Source: " + string.Join(", ", _selectedSources));
            if (_selectedTypes.Count > 0) parts.Add("Type: " + _selectedTypes.Count + " selected");
            if (_selectedRootCauses.Count > 0) parts.Add("Root cause: " + _selectedRootCauses.Count + " selected");
            if (_selectedVisibility.Count > 0) parts.Add("Visibility: " + string.Join(", ", _selectedVisibility.Select(v => v ? "Published" : "Draft")));
            if (_selectedWatchers.Count > 0) parts.Add("Watchers: " + _selectedWatchers.Count + " selected");
            return parts.Count > 0 ? string.Join(" · ", parts) : Loc.Get("Views.All");
        }

        private void SaveCurrentFilterView()
        {
            if (_database == null)
            {
                return;
            }

            var captured = CaptureCurrentFilterView();
            using (var dialog = new SaveFilterViewForm(captured, BuildFilterCriteriaSummary()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.ResultView == null)
                {
                    return;
                }

                RunStorageAction(() =>
                {
                    _database.SaveFilterView(dialog.ResultView);
                    _savedFilterViews = _database.GetSavedFilterViews();
                    _activeBuiltInViewKey = string.Empty;
                    _activeSavedViewId = dialog.ResultView.Id;
                    RefreshSavedViewsBar();
                });
            }
        }

        private void DeleteCustomSavedView(SavedFilterView view)
        {
            if (_database == null || view == null)
            {
                return;
            }

            var confirm = MessageBox.Show(
                this,
                Loc.Format("Views.RemoveConfirm", view.Name),
                Loc.Get("Views.DialogTitle"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes)
            {
                return;
            }

            RunStorageAction(() =>
            {
                _database.DeleteSavedFilterView(view.Id);
                _savedFilterViews = _database.GetSavedFilterViews();
                if (_activeSavedViewId.HasValue && _activeSavedViewId.Value == view.Id)
                {
                    ApplyBuiltInView("all");
                }
                else
                {
                    RefreshSavedViewsBar();
                }
            });
        }

        private void ShowSelectedIssue()
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (_clashHighlightService.HasActiveOverride &&
                _clashHighlightService.ActiveIssueId != issue?.Id)
            {
                _clashHighlightService.Clear(GetActiveDocumentForModel(false));
            }

            IssuePinOverlayStore.SelectedIssueId = issue?.Id;
            IssuePinOverlayStore.RequestOverlayRedraw(GetActiveDocumentForModel(false));

            var canWrite = IsDatabaseWritableForUser();
            var canEditSelectedMeta = issue != null && canWrite && CanCurrentUserEditIssueMetadata(issue);
            if (_issueAttachmentsButton != null)
            {
                _issueAttachmentsButton.Enabled = issue != null && _attachmentService != null;
                UpdateAttachmentsButtonText(issue);
            }
            if (_setPinButton != null)
            {
                _setPinButton.Enabled = canEditSelectedMeta;
                _setPinButton.Text = issue != null && issue.HasPinPosition
                    ? Loc.Get("Action.UpdatePin")
                    : Loc.Get("Action.SetPin");
                if (_setPinDropdownButton != null)
                {
                    _setPinDropdownButton.Enabled = canEditSelectedMeta;
                    _setPinDropdownButton.Height = Math.Max(26, _setPinButton.PreferredSize.Height);
                }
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
                _typeValue.Text = string.Empty;
                _startDateValue.Text = string.Empty;
                _watchersValue.Text = string.Empty;
                if (!_toolTipDisposed)
                {
                    _toolTip.SetToolTip(_watchersValue, string.Empty);
                }
                _customFieldsValue.Text = string.Empty;
                _revitElementsValue.Text = string.Empty;
                _revitElementsValue.ForeColor = UiTheme.Ink2;
                if (!_toolTipDisposed)
                {
                    _toolTip.SetToolTip(_revitElementsValue, string.Empty);
                }
                _descriptionValue.Text = string.Empty;
                _draftPill.Visible = false;
                _statusPill.SetPill(string.Empty, UiTheme.Ink2, UiTheme.NeutralSoft);
                _priorityPill.SetPill(string.Empty, UiTheme.Ink2, UiTheme.NeutralSoft);

                _displayedIssueId = null;
                _rootCauseValue.Text = string.Empty;

                _commentsHistoryBox.Text = string.Empty;
                _commentInputTextBox.Text = string.Empty;
                _commentInputTextBox.Enabled = false;
                _postCommentButton.Enabled = false;
                if (_commentsCaptionLabel != null)
                {
                    _commentsCaptionLabel.Text = Loc.Get("Detail.Comments");
                }

                return;
            }

            _titleValue.Text = issue.Title;
            _draftPill.Visible = !issue.IsPublished;
            if (!issue.IsPublished)
            {
                _draftPill.SetPill(
                    Loc.Get("Card.DraftBadge"),
                    UiTheme.Warn,
                    UiTheme.WarnSoft);
            }

            _statusValue.Text = IssueStatusDisplay.GetDisplayName(issue.Status);
            _priorityValue.Text = Loc.Priority(issue.Priority);
            var canChangeStatus = canWrite && CanCurrentUserChangeIssueStatus(issue);
            _statusPill.SetPill(
                _statusValue.Text + (canChangeStatus ? " ▾" : " 🔒"),
                UiTheme.GetStatusForeColor(issue.Status),
                UiTheme.GetStatusBackColor(issue.Status));
            _statusPill.Cursor = canChangeStatus ? System.Windows.Forms.Cursors.Hand : System.Windows.Forms.Cursors.Default;
            if (!_toolTipDisposed)
            {
                _toolTip.SetToolTip(
                    _statusPill,
                    canChangeStatus
                        ? Loc.Get("Tip.StatusPill")
                        : Loc.Text(
                            "Status locked: only Team Admins, the assigned Assignee, or the Draft creator can change Status.",
                            "ล็อกการเปลี่ยนสถานะ: เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft เท่านั้นที่แก้ได้"));
            }
            _priorityPill.SetPill(
                _priorityValue.Text + (canEditSelectedMeta ? " ▾" : " 🔒"),
                UiTheme.GetPriorityForeColor(issue.Priority),
                UiTheme.GetPriorityBackColor(issue.Priority));
            _priorityPill.Cursor = canEditSelectedMeta ? System.Windows.Forms.Cursors.Hand : System.Windows.Forms.Cursors.Default;
            if (!_toolTipDisposed)
            {
                _toolTip.SetToolTip(
                    _priorityPill,
                    canEditSelectedMeta
                        ? Loc.Get("Tip.PriorityPill")
                        : Loc.Text(
                            "Priority locked: only Team Admins, the assigned Assignee, or the Draft creator can change Priority.",
                            "ล็อกความสำคัญ: เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft เท่านั้นที่แก้ได้"));
            }
            _assigneeValue.Text = string.IsNullOrWhiteSpace(issue.Assignee)
                ? Loc.Get("Common.Unassigned")
                : issue.Assignee;
            _levelValue.Text = string.IsNullOrWhiteSpace(issue.Level)
                ? Loc.Get("Common.NotSet")
                : issue.Level;
            _locationValue.Text = string.IsNullOrWhiteSpace(issue.Location)
                ? Loc.Get("Common.NotSet")
                : issue.Location;
            var createdStamp = Loc.FormatLocalDateTime(issue.CreatedAtUtc);
            _createdValue.Text = string.IsNullOrWhiteSpace(issue.CreatedBy)
                ? createdStamp
                : string.Format(CultureInfo.CurrentCulture, "{0} · {1}", createdStamp, issue.CreatedBy);

            if (issue.Status == IssueStatus.Closed)
            {
                if (_updatedCaptionLabel != null)
                {
                    _updatedCaptionLabel.Text = Loc.Get("Detail.Closed");
                }

                var closedStamp = Loc.FormatLocalDateTime(issue.ClosedAtUtc ?? issue.UpdatedAtUtc);
                var closedActor = !string.IsNullOrWhiteSpace(issue.ClosedBy) ? issue.ClosedBy : issue.UpdatedBy;
                _updatedValue.Text = string.IsNullOrWhiteSpace(closedActor)
                    ? closedStamp
                    : string.Format(CultureInfo.CurrentCulture, "{0} · {1}", closedStamp, closedActor);
            }
            else
            {
                if (_updatedCaptionLabel != null)
                {
                    _updatedCaptionLabel.Text = Loc.Get("Detail.Updated");
                }

                var updatedStamp = Loc.FormatLocalDateTime(issue.UpdatedAtUtc);
                _updatedValue.Text = string.IsNullOrWhiteSpace(issue.UpdatedBy)
                    ? updatedStamp
                    : string.Format(CultureInfo.CurrentCulture, "{0} · {1}", updatedStamp, issue.UpdatedBy);
            }
            _dueDateValue.Text = issue.DueDate.HasValue
                ? Loc.FormatShortDate(issue.DueDate.Value)
                : Loc.Get("Common.NotSet");
            _dueDateValue.ForeColor = IsOverdue(issue)
                ? UiTheme.Danger
                : UiTheme.Ink;
            _dueDateValue.Font = IsOverdue(issue)
                ? UiTheme.EmphasizedFont
                : UiTheme.BodyFont;
            _startDateValue.Text = issue.StartDate.HasValue
                ? Loc.FormatShortDate(issue.StartDate.Value)
                : Loc.Get("Common.NotSet");
            var typeLabel = Loc.IssueTypeLabel(issue.IssueType);
            var subtypeLabel = Loc.IssueSubtypeLabel(issue.IssueSubtype);
            if (string.IsNullOrWhiteSpace(typeLabel) && string.IsNullOrWhiteSpace(subtypeLabel))
            {
                _typeValue.Text = Loc.Get("Common.NotSet");
            }
            else if (!string.IsNullOrWhiteSpace(typeLabel) && !string.IsNullOrWhiteSpace(subtypeLabel))
            {
                _typeValue.Text = typeLabel + " / " + subtypeLabel;
            }
            else
            {
                _typeValue.Text = !string.IsNullOrWhiteSpace(typeLabel) ? typeLabel : subtypeLabel;
            }

            _watchersValue.Text = issue.Watchers != null && issue.Watchers.Count > 0
                ? string.Join(", ", issue.Watchers)
                : Loc.Get("Common.None");
            if (!_toolTipDisposed)
            {
                var watcherMembers = issue.Watchers != null && issue.Watchers.Count > 0
                    ? TeamDirectoryService.Load(TeamDirectoryScope)?.Members
                    : null;
                _toolTip.SetToolTip(
                    _watchersValue,
                    WatcherDisciplineResolver.FormatWatchersTooltip(issue.Watchers, watcherMembers));
            }
            _customFieldsValue.Text = BuildCustomFieldsSummary(issue);
            var elementSummary = SpatialMetadataSerializer.FormatElementRefsSummary(issue.ElementRefs);
            var hasElementRefs = !string.IsNullOrWhiteSpace(elementSummary);
            var revitDisplay = hasElementRefs
                ? elementSummary
                : Loc.Get("Detail.RevitElementsNone");
            if (issue.CameraPose != null && issue.CameraPose.IsValid())
            {
                revitDisplay += " · 📷";
            }

            _revitElementsValue.Text = revitDisplay;
            _revitElementsValue.ForeColor = hasElementRefs ? UiTheme.BrandDark : UiTheme.Ink2;
            _toolTip.SetToolTip(
                _revitElementsValue,
                SpatialMetadataSerializer.FormatSpatialTooltip(issue) + Environment.NewLine + Loc.Get("Tip.RevitElements"));
            _sourceValue.Text = issue.SourceType == IssueSourceType.Manual
                ? Loc.Source(IssueSourceType.Manual)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} - {1}",
                    Loc.Source(issue.SourceType),
                    issue.SourceReference);
            _descriptionValue.Text = issue.Description;

            if (_displayedIssueId.HasValue && _displayedIssueId.Value != issue.Id)
            {
                _commentInputTextBox.Clear();
            }

            _displayedIssueId = issue.Id;
            _rootCauseValue.Text = string.IsNullOrWhiteSpace(issue.RootCause)
                ? Loc.Get("Common.NotSet")
                : Loc.RootCausePresetLabel(issue.RootCause);

            _commentInputTextBox.Enabled = IsDatabaseWritableForUser();
            _postCommentButton.Enabled = IsDatabaseWritableForUser();

            IList<IssueComment> comments = new List<IssueComment>();
            if (_database != null)
            {
                RunStorageAction(() => comments = _database.GetComments(issue.Id));
            }

            if (_commentsCaptionLabel != null)
            {
                _commentsCaptionLabel.Text = comments.Count > 0
                    ? Loc.Format("Detail.CommentsCount", comments.Count)
                    : Loc.Get("Detail.Comments");
            }

            _commentsHistoryBox.Text = FormatCommentsThread(comments);
        }

        private void CopySelectedIssueRevitElementIds()
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null || issue.ElementRefs == null || issue.ElementRefs.Count == 0)
            {
                return;
            }

            var copyText = SpatialMetadataSerializer.FormatCopyableElementIds(issue.ElementRefs);
            if (string.IsNullOrWhiteSpace(copyText))
            {
                return;
            }

            try
            {
                Clipboard.SetText(copyText);
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Get("Detail.RevitElementsCopied") + " (" + copyText + ")";
                }
            }
            catch (ExternalException)
            {
                // Ignore transient clipboard lock errors from other desktop utilities.
            }
        }

        private static string FormatCommentsThread(IList<IssueComment> comments)
        {
            if (comments == null || comments.Count == 0)
            {
                return Loc.Get("Detail.NoComments");
            }

            var entries = new List<string>(comments.Count);
            foreach (var comment in comments)
            {
                if (comment == null)
                {
                    continue;
                }

                var author = string.IsNullOrWhiteSpace(comment.Author)
                    ? Loc.Text("Unknown", "ไม่ทราบชื่อ")
                    : comment.Author;
                var timestamp = Loc.FormatLocalDateTime(comment.CreatedAtUtc);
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
            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            if (!CanCurrentUserEditIssueMetadata(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can update viewpoints on this issue.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่บันทึกมุมมองใหม่ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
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
                    Loc.Text(
                        "Navisworks does not have an active view.",
                        "Navisworks ยังไม่มีมุมมองที่เปิดใช้งานอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                var saved = DocumentRecovery.Save(_database, document, issue, null, true, ViewpointLibrary.CreateIssueName(issue));
                TryAutoSetIssuePinFromViewpoint(document, issue, saved.Viewpoint);
                CaptureAndPersistIssueSpatialMetadata(document, issue, saved.Viewpoint, touchUpdatedAt: true);
                _nwfAutoSaveCoordinator?.MarkIssuePending(issue.Id);
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                ReloadIssues();
                ShowViewpointError(exception);
                return;
            }

            ReloadIssues();
            var activeSettings = Loc.GetCurrentSettings();
            if (activeSettings.ShowUnsavedNwfReminder || activeSettings.AutoSaveNwfEnabled)
            {
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Text(
                        "Viewpoint updated. Save .nwf (or wait for auto-save) to keep it in the model.",
                        "อัปเดตมุมมองแล้ว — กรุณากด Save .nwf (หรือรอ Auto-save) เพื่อบันทึกไว้ในโมเดล");
                }
            }
            else
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "The viewpoint is linked to this issue. Save the Navisworks document to keep it available after closing the model.",
                        "เชื่อมมุมมองกับประเด็นนี้แล้ว กรุณาบันทึกไฟล์ Navisworks เพื่อให้มุมมองยังคงอยู่หลังปิดโมเดล"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        /// <summary>
        /// Gives a new issue its own viewpoint in the "BIM Issue Manager" folder.
        /// The issue is already stored, so a failure here only warns the user.
        /// </summary>
        private void SaveCreatedIssueViewpoint(Issue issue, Viewpoint viewpoint)
        {
            SaveIssueViewpointFromEditor(issue, viewpoint, false);
        }

        private void SaveIssueViewpointFromEditor(
            Issue issue,
            Viewpoint viewpoint,
            bool replaceExisting)
        {
            var document = GetActiveDocumentForModel(false);
            if (document == null)
            {
                ShowViewpointNotSavedWarning(
                    Loc.Text(
                        "The active Navisworks document is not available for this model.",
                        "ไม่พบไฟล์ Navisworks ที่เปิดใช้งานสำหรับโมเดลนี้"));
                return;
            }

            try
            {
                var saved = DocumentRecovery.Save(_database, document, issue, viewpoint, replaceExisting, ViewpointLibrary.CreateIssueName(issue));
                TryAutoSetIssuePinFromViewpoint(document, issue, saved.Viewpoint ?? viewpoint);
                CaptureAndPersistIssueSpatialMetadata(document, issue, saved.Viewpoint ?? viewpoint, touchUpdatedAt: true);
                _nwfAutoSaveCoordinator?.MarkIssuePending(issue.Id);
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                ReloadIssues();
                ShowViewpointNotSavedWarning(exception.Message);
            }
        }

        private void OnNwfAutoSaveStateChanged(object sender, EventArgs e)
        {
            if (IsControlDisposingOrDisposed() || Environment.HasShutdownStarted)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    if (IsHandleCreated)
                    {
                        BeginInvoke(new Action(() =>
                        {
                            UpdateNwfSaveBannerUi();
                            _issueCardList?.Invalidate();
                            _issuesGrid?.Invalidate();
                        }));
                    }
                }
                catch
                {
                }

                return;
            }

            UpdateNwfSaveBannerUi();
            _issueCardList?.Invalidate();
            _issuesGrid?.Invalidate();
        }

        private bool CanAutoSaveActiveNwfNow()
        {
            if (_isDisposing
                || IsControlDisposingOrDisposed()
                || _isGuiDestroying
                || Environment.HasShutdownStarted
                || _isDocumentSaving
                || _openModalDialogCount > 0)
            {
                return false;
            }

            try
            {
                if (System.Windows.Forms.Application.OpenForms.OfType<Form>().Any(f => f != null && !f.IsDisposed && f.Visible && f.Modal))
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }

            var doc = GetActiveDocumentForModel(false);
            return doc != null && !doc.IsClear && !string.IsNullOrWhiteSpace(doc.FileName);
        }

        private bool TrySaveActiveNwfDocument()
        {
            var doc = GetActiveDocumentForModel(false);
            if (doc == null || doc.IsClear || string.IsNullOrWhiteSpace(doc.FileName))
            {
                return false;
            }

            if (NwfAutoSaveCoordinator.EvaluateDocumentEligibility(doc.FileName) != NwfDocumentSaveEligibility.EligibleNwf)
            {
                return false;
            }

            _isDocumentSaving = true;
            try
            {
                doc.SaveFile(doc.FileName);
                return true;
            }
            finally
            {
                _isDocumentSaving = false;
            }
        }

        private void SaveActiveNwfWithFeedback()
        {
            if (_nwfAutoSaveCoordinator == null)
            {
                return;
            }

            if (_nwfAutoSaveCoordinator.TrySaveNow(out var error))
            {
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Format(
                        "NwfSave.SavedAt",
                        DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                }

                return;
            }

            if (!string.IsNullOrWhiteSpace(error))
            {
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Format("NwfSave.BannerError", error);
                }

                MessageBox.Show(
                    this,
                    Loc.Format("NwfSave.BannerError", error),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OnStatusNwfLabelClick()
        {
            if (_nwfAutoSaveCoordinator == null
                || _nwfAutoSaveCoordinator.Eligibility != NwfDocumentSaveEligibility.EligibleNwf)
            {
                return;
            }

            SaveActiveNwfWithFeedback();
        }

        private void ToggleNwfAutoSavePause()
        {
            if (_nwfAutoSaveCoordinator == null)
            {
                return;
            }

            if (_nwfAutoSaveCoordinator.IsPaused)
            {
                _nwfAutoSaveCoordinator.ResumeAutoSave();
            }
            else
            {
                _nwfAutoSaveCoordinator.PauseAutoSave();
            }
        }

        private void ChangeLinkedClash(Issue issue)
        {
            var db = _database;
            if (issue?.SourceType != IssueSourceType.Clash || db == null || !EnsureDatabaseWritable()) return;
            if (!CanCurrentUserEditIssueMetadata(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can change the linked clash.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่เปลี่ยน Clash ที่ผูกไว้ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
            var document = GetActiveDocumentForModel();
            if (document == null) return;

            RunStorageAction(() =>
            {
                using var picker = new ClashLinkForm(document, issue);
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                var target = picker.Target;
                if (!ClashIntegrationService.TryParseSourceReference(target, out var testId, out var itemId)) return;

                var deleted = db.FindDeletedSourceTombstone(IssueSourceType.Clash, target);
                if (deleted != null && MessageBox.Show(this, Loc.TextFormat(
                    "Reuse the clash previously linked to deleted issue {0}?",
                    "ใช้ Clash ที่เคยผูกกับประเด็น {0} ซึ่งถูกลบไปแล้วหรือไม่?", deleted.DisplayId),
                    picker.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

                DocumentRecovery.Key(db, document);
                if (_database != db) throw new InvalidOperationException(Loc.Text(
                    "Issue storage changed. Reopen the picker.", "ฐานข้อมูลเปลี่ยนไป กรุณาเลือก Clash อีกครั้ง"));
                var item = ClashIntegrationService.FindClashResultByReference(document, target) as SavedItem;
                var test = ClashIntegrationService.FindContainingTest(item);
                if (test == null || ClashIntegrationService.BuildSourceReference(test, item) != target)
                    throw new InvalidOperationException(Loc.Text(
                        "The selected clash changed or no longer exists. Reopen the picker.",
                        "Clash ที่เลือกเปลี่ยนไปหรือไม่มีอยู่แล้ว กรุณาเลือกอีกครั้ง"));

                db.RelinkClash(issue, testId, itemId, item is Autodesk.Navisworks.Api.Clash.ClashResultGroup, deleted?.IssueId);
                if (item is Autodesk.Navisworks.Api.Clash.IClashResult relinkedClash)
                {
                    var relinkedRefs = NavisworksSpatialExtractor.ExtractFromClashResult(relinkedClash);
                    ClashHighlightService.TryGetClashCenter(relinkedClash, out var cx, out var cy, out var cz);
                    NavisworksSpatialExtractor.TryConvertPointToMeters(document, cx, cy, cz, out var mx, out var my, out var mz);
                    var clashVp = ClashIntegrationService.GetClashViewpoint(document, relinkedClash);
                    var clashPose = NavisworksSpatialExtractor.ExtractCameraPose(
                        document,
                        clashVp,
                        mx,
                        my,
                        mz,
                        relinkedClash.BoundingBox);
                    db.UpdateSpatialMetadata(
                        issue.Id,
                        NavisworksSpatialExtractor.ResolveCoordinateMode(db),
                        mx,
                        my,
                        mz,
                        mx.HasValue,
                        clashPose,
                        clashPose != null,
                        relinkedRefs,
                        true,
                        touchUpdatedAt: true);
                }
                var highlight = _clashHighlightService.ActiveIssueId == issue.Id && _clashHighlightService.IsHighlighted;
                var isolate = _clashHighlightService.ActiveIssueId == issue.Id && _clashHighlightService.IsIsolated;
                var mode = _clashHighlightService.IsolateMode;
                ReloadIssues(issue.Id);
                if ((highlight || isolate) && _bindingSource.Current is Issue updated && updated.Id == issue.Id)
                {
                    if (!_clashHighlightService.ApplyState(document, updated, highlight, isolate, mode, out var error))
                        MessageBox.Show(this, error, picker.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    UpdateClashOverrideButtons(updated);
                }
            });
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
                    failureReason ?? Loc.Text("Unable to highlight clash items.", "ไม่สามารถไฮไลท์ชิ้นงาน Clash ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            UpdateClashOverrideButtons(issue);
            if (_statusInfoLabel != null && string.IsNullOrEmpty(failureReason))
            {
                _statusInfoLabel.Text = _clashHighlightService.HasActiveOverride
                    ? Loc.TextFormat(
                        "Clash {0}: Highlight={1}, Isolate={2}.",
                        "Clash {0}: ไฮไลท์={1}, แยกแสดง={2}",
                        issue.DisplayId,
                        _clashHighlightService.IsHighlighted
                            ? Loc.Text("On", "เปิด")
                            : Loc.Text("Off", "ปิด"),
                        _clashHighlightService.IsIsolated
                            ? (_clashHighlightService.IsolateMode == ClashIsolateMode.HideOthers
                                ? Loc.Text("HideOthers", "ซ่อนอื่น")
                                : Loc.Text("DimOthers", "จางอื่น"))
                            : Loc.Text("Off", "ปิด"))
                    : Loc.Text("Cleared clash highlight & isolate.", "ล้างการไฮไลท์และแยกแสดงผล Clash แล้ว");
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
                    failureReason ?? Loc.Text("Unable to isolate clash items.", "ไม่สามารถแยกแสดงชิ้นงาน Clash ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            UpdateClashOverrideButtons(issue);
            if (_statusInfoLabel != null && string.IsNullOrEmpty(failureReason))
            {
                _statusInfoLabel.Text = _clashHighlightService.HasActiveOverride
                    ? Loc.TextFormat(
                        "Clash {0}: {1}.",
                        "Clash {0}: {1}",
                        issue.DisplayId,
                        nextIsolate
                            ? (mode == ClashIsolateMode.HideOthers
                                ? Loc.Text("Hid other elements", "ซ่อนชิ้นงานอื่นแล้ว")
                                : Loc.TextFormat(
                                    "Dimmed other elements ({0}%)",
                                    "ทำให้ชิ้นงานอื่นจางลง ({0}%)",
                                    Loc.GetCurrentSettings().ClashDimTransparencyPercent))
                            : Loc.Text("Isolate cleared", "ยกเลิกการแยกแสดงผลแล้ว"))
                    : Loc.Text("Cleared clash highlight & isolate.", "ล้างการไฮไลท์และแยกแสดงผล Clash แล้ว");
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
            _highlightClashButton.Text = isHighlighted
                ? Loc.Text("Highlight clash ✓", "ไฮไลท์ Clash ✓")
                : Loc.Get("Action.HighlightClash");
            StyleToggleActionButton(_highlightClashButton, isHighlighted);

            _isolateClashButton.Enabled = canHighlight;
            if (isIsolated)
            {
                _isolateClashButton.Text = _clashHighlightService.IsolateMode == ClashIsolateMode.HideOthers
                    ? Loc.Text("Isolating: Hide ▾", "กำลังแยก: ซ่อน ▾")
                    : Loc.Text("Isolating: Dim ▾", "กำลังแยก: จาง ▾");
            }
            else
            {
                _isolateClashButton.Text = Loc.Get("Action.Isolate");
            }

            StyleToggleActionButton(_isolateClashButton, isIsolated);
            UpdateDetailsActionsOverflowLayout(GetCurrentDetailsWidth());
        }

        private static void StyleToggleActionButton(Button button, bool active)
        {
            if (button == null)
            {
                return;
            }

            UiTheme.StyleActionButton(button);
            button.Margin = new Padding(0, 2, 5, 2);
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
            StartUpdateIssuePinPlacement();
        }

        private void StartUpdateIssuePinPlacement()
        {
            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null || _database == null)
            {
                return;
            }

            if (!CanCurrentUserEditIssueMetadata(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins, the assigned Assignee, or the Draft creator can move this 3D Pin.",
                        "เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่ย้ายหมุด 3D ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (IssuePinOverlayStore.PlacementMode == PinPlacementMode.UpdateIssuePin)
            {
                IssuePinOverlayStore.CancelPinPlacement(document);
                NotifyPinPlacementCancelled();
                return;
            }

            if (IssuePinOverlayStore.BeginPinPlacement(
                document,
                PinPlacementMode.UpdateIssuePin,
                issue.Id))
            {
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.TextFormat(
                        "Pick pin mode: Click new 3D surface position for {0} (Right-click or Esc to cancel).",
                        "โหมดวางหมุด: คลิกตำแหน่งผิว 3D ใหม่สำหรับ {0} (คลิกขวาหรือกด Esc เพื่อยกเลิก)",
                        issue.DisplayId);
                }

                return;
            }

            ApplyAutoManualPin(issue, document);
        }

        private void ApplyAutoManualPin(Issue issue, Document document)
        {
            if (issue == null || document == null || _database == null)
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
                    Loc.Text(
                        "Unable to determine a 3D pin coordinate from the current selection or active view.",
                        "ไม่สามารถระบุพิกัด 3D สำหรับปักหมุดจากวัตถุที่เลือกหรือมุมมองปัจจุบันได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var selectedRefs = NavisworksSpatialExtractor.ExtractFromModelItems(
                document.CurrentSelection?.SelectedItems,
                "Primary",
                16);
            SaveIssuePinCoordinate(issue, x, y, z, sourceLabel, selectedRefs);
        }

        private void SaveIssuePinCoordinate(
            Issue issue,
            double x,
            double y,
            double z,
            string sourceLabel,
            IEnumerable<IssueElementRef> pickedElementRefs = null)
        {
            if (issue == null || _database == null)
            {
                return;
            }

            try
            {
                issue.SetPinPosition(x, y, z);
                var doc = GetActiveDocumentForModel(false);
                if (doc != null)
                {
                    if (NavisworksSpatialExtractor.TryConvertPointToMeters(doc, x, y, z, out var mx, out var my, out var mz))
                    {
                        issue.SetPinMeters(mx, my, mz);
                    }

                    var pose = NavisworksSpatialExtractor.ExtractCameraPose(doc, null, issue.PinMetersX, issue.PinMetersY, issue.PinMetersZ);
                    if (pose != null)
                    {
                        issue.SetCameraPose(pose);
                    }
                }

                issue.SetCoordinateMode(NavisworksSpatialExtractor.ResolveCoordinateMode(_database));
                if (pickedElementRefs != null)
                {
                    var normalizedPicked = SpatialMetadataSerializer.NormalizeElementRefs(pickedElementRefs);
                    if (normalizedPicked.Count > 0)
                    {
                        issue.SetElementRefs(normalizedPicked);
                    }
                }

                issue.TouchUpdatedAt();
                _database.Update(issue);
                _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                IssuePinOverlayStore.IsEnabled = true;
                ReloadIssues(issue.Id);
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.TextFormat(
                        "Pinned {0} from {1} ({2:F2}, {3:F2}, {4:F2}).",
                        "ปักหมุด {0} จาก {1} ({2:F2}, {3:F2}, {4:F2}) แล้ว",
                        issue.DisplayId,
                        string.IsNullOrWhiteSpace(sourceLabel) ? Loc.Text("view", "มุมมอง") : sourceLabel,
                        x,
                        y,
                        z);
                }
            }
            catch (Exception ex) when (IsViewpointOperationError(ex))
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat("Failed to save pin coordinates: {0}", "บันทึกพิกัดหมุดไม่สำเร็จ: {0}", ex.Message),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void TryBackfillMissingClashElementIdsOnUiThread()
        {
            if (_database == null || _database.IsReadOnly)
            {
                return;
            }

            Document document = null;
            try
            {
                document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            }
            catch
            {
                return;
            }

            if (document == null || document.IsClear)
            {
                return;
            }

            try
            {
                var candidates = _database.GetAll()
                    .Where(i => i != null
                        && i.SourceType == IssueSourceType.Clash
                        && !string.IsNullOrWhiteSpace(i.SourceReference)
                        && !_attemptedElementIdBackfillIds.Contains(i.Id)
                        && (i.ElementRefs == null
                            || i.ElementRefs.Count == 0
                            || !i.ElementRefs.Any(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0)))
                    .ToList();

                if (candidates.Count == 0)
                {
                    return;
                }

                var updatedCount = 0;
                foreach (var issue in candidates)
                {
                    _attemptedElementIdBackfillIds.Add(issue.Id);
                    try
                    {
                        var clash = ClashIntegrationService.FindClashResultByReference(document, issue.SourceReference);
                        if (clash == null)
                        {
                            continue;
                        }

                        var extractedRefs = NavisworksSpatialExtractor.ExtractFromClashResult(clash);
                        var hasNumeric = extractedRefs.Any(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0);
                        if (!hasNumeric)
                        {
                            continue;
                        }

                        _database.UpdateSpatialMetadata(
                            issue.Id,
                            issue.CoordinateMode,
                            null,
                            null,
                            null,
                            false,
                            null,
                            false,
                            extractedRefs,
                            true,
                            touchUpdatedAt: true);
                        updatedCount++;
                    }
                    catch
                    {
                    }
                }

                if (updatedCount > 0)
                {
                    var inMemory = _allIssues;
                    if (inMemory != null && inMemory.Count > 0)
                    {
                        var refreshedById = _database.GetAll().ToDictionary(i => i.Id);
                        foreach (var item in inMemory)
                        {
                            if (refreshedById.TryGetValue(item.Id, out var latest))
                            {
                                item.SetElementRefs(latest.ElementRefs);
                            }
                        }
                    }

                    _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                }
            }
            catch
            {
            }
        }

        private void CaptureAndPersistIssueSpatialMetadata(
            Document document,
            Issue issue,
            Viewpoint viewpoint,
            bool touchUpdatedAt)
        {
            if (_database == null || _database.IsReadOnly || document == null || issue == null)
            {
                return;
            }

            try
            {
                double? pinMetersX = issue.PinMetersX;
                double? pinMetersY = issue.PinMetersY;
                double? pinMetersZ = issue.PinMetersZ;
                bool updatePinMeters = false;
                if (issue.HasPinPosition
                    && (!pinMetersX.HasValue || !pinMetersY.HasValue || !pinMetersZ.HasValue)
                    && NavisworksSpatialExtractor.TryConvertPointToMeters(
                        document,
                        issue.PinX,
                        issue.PinY,
                        issue.PinZ,
                        out var mx,
                        out var my,
                        out var mz))
                {
                    pinMetersX = mx;
                    pinMetersY = my;
                    pinMetersZ = mz;
                    updatePinMeters = true;
                    issue.SetPinMeters(mx, my, mz);
                }

                BoundingBox3D preferredBounds = null;
                IReadOnlyList<IssueElementRef> backfilledRefs = null;
                if (issue.SourceType == IssueSourceType.Clash
                    && !string.IsNullOrWhiteSpace(issue.SourceReference))
                {
                    var clash = ClashIntegrationService.FindClashResultByReference(document, issue.SourceReference);
                    if (clash != null)
                    {
                        preferredBounds = ClashHighlightService.GetPreferredBounds(clash);
                        var missingNumericElementIds = issue.ElementRefs == null
                            || issue.ElementRefs.Count == 0
                            || !issue.ElementRefs.Any(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0);
                        if (missingNumericElementIds)
                        {
                            var extractedRefs = NavisworksSpatialExtractor.ExtractFromClashResult(clash);
                            var hasNumeric = extractedRefs.Any(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0);
                            if (extractedRefs.Count > 0 && (hasNumeric || issue.ElementRefs == null || issue.ElementRefs.Count == 0))
                            {
                                backfilledRefs = extractedRefs;
                                issue.SetElementRefs(extractedRefs);
                            }
                        }
                    }
                }

                var coordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);
                issue.SetCoordinateMode(coordMode);

                var cameraPose = NavisworksSpatialExtractor.ExtractCameraPose(
                    document,
                    viewpoint,
                    pinMetersX,
                    pinMetersY,
                    pinMetersZ,
                    preferredBounds);
                if (cameraPose != null)
                {
                    issue.SetCameraPose(cameraPose);
                }

                _database.UpdateSpatialMetadata(
                    issue.Id,
                    coordMode,
                    pinMetersX,
                    pinMetersY,
                    pinMetersZ,
                    updatePinMeters,
                    cameraPose,
                    cameraPose != null,
                    backfilledRefs,
                    backfilledRefs != null && backfilledRefs.Count > 0,
                    touchUpdatedAt);
            }
            catch
            {
                // Spatial metadata capture must not block saving or viewing issues.
            }
        }

        private void TryAutoSetIssuePinFromViewpoint(
            Document document,
            Issue issue,
            Viewpoint viewpoint)
        {
            if (_database == null || document == null || issue == null || issue.HasPinPosition || issue.HasPinMeters)
            {
                return;
            }

            Units units = !document.IsClear ? document.Units : Units.Meters;
            ModelItem hitItem = null;
            if (!IssuePinOverlayStore.TryPickViewportSurfaceItem(
                document,
                out double px,
                out double py,
                out double pz,
                out hitItem,
                out _,
                useCurrentSelection: false))
            {
                if (!IssuePinOverlayStore.TryComputeViewpointFocusPoint(
                    viewpoint,
                    units,
                    out px,
                    out py,
                    out pz))
                {
                    return;
                }
            }

            try
            {
                issue.SetPinPosition(px, py, pz);
                if (NavisworksSpatialExtractor.TryConvertPointToMeters(document, px, py, pz, out var mx, out var my, out var mz))
                {
                    issue.SetPinMeters(mx, my, mz);
                }

                if (hitItem != null && (issue.ElementRefs == null || issue.ElementRefs.Count == 0))
                {
                    var hitRef = NavisworksSpatialExtractor.ExtractFromModelItem(hitItem, "Primary");
                    if (hitRef != null)
                    {
                        issue.SetElementRefs(new[] { hitRef });
                    }
                }

                issue.SetCoordinateMode(NavisworksSpatialExtractor.ResolveCoordinateMode(_database));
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
            IEnumerable<Issue> pins = visibleIssues;
            if (_hideDraftPushpins && pins != null)
            {
                pins = pins.Where(issue => issue != null && issue.IsPublished).ToList();
            }

            var document = GetActiveDocumentForModel(false);
            IssuePinOverlayStore.SetPins(pins, document != null && !document.IsClear ? document.Units : Units.Meters);
            IssuePinOverlayStore.RequestOverlayRedraw(document);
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
                MarkIssueReadAndRefreshBadge(issueId);
                ResetFiltersSilently();
                ApplyFilters(issueId);
                RefreshSavedViewsBar();
                return;
            }

            if (index < 0)
            {
                return;
            }

            MarkIssueReadAndRefreshBadge(issueId);

            if (_bindingSource.Current is Issue current && current.Id == issueId)
            {
                ScrollSelectionIntoView(index);
                return;
            }

            _suppressSelectionUpdates = true;
            try
            {
                _bindingSource.Position = index;
                SyncCardListSelection();
                ScrollSelectionIntoView(index);
            }
            finally
            {
                _suppressSelectionUpdates = false;
            }

            ShowSelectedIssue();
        }

        private void ScrollSelectionIntoView(int index)
        {
            if (index < 0)
            {
                return;
            }

            try
            {
                if (_issuesGrid != null &&
                    _issuesGrid.Visible &&
                    index < _issuesGrid.Rows.Count)
                {
                    if (!_issuesGrid.Rows[index].Selected)
                    {
                        _issuesGrid.ClearSelection();
                        _issuesGrid.Rows[index].Selected = true;
                    }

                    DataGridViewCell firstVisibleCell = _issuesGrid.Rows[index].Cells
                        .Cast<DataGridViewCell>()
                        .FirstOrDefault(cell => cell.Visible);
                    if (firstVisibleCell != null && _issuesGrid.CurrentCell != firstVisibleCell)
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
                Loc.Text(
                    "The issue was saved, but its Navisworks viewpoint could not be created.",
                    "บันทึกประเด็นแล้ว แต่ไม่สามารถสร้างมุมมอง Navisworks ได้")
                    + Environment.NewLine
                    + detail
                    + Environment.NewLine
                    + Loc.Text(
                        "You can link a viewpoint later with Save viewpoint.",
                        "สามารถเชื่อมมุมมองภายหลังได้ด้วยปุ่ม \"บันทึกมุมมอง\""),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void NavigateFromViewpointBadge(Issue issue)
        {
            if (issue == null)
            {
                return;
            }

            var targetIndex = _bindingSource.IndexOf(issue);
            if (targetIndex >= 0 && _bindingSource.Position != targetIndex)
            {
                _bindingSource.Position = targetIndex;
            }

            var document = GetActiveDocumentForModel();
            if (document == null) return;
            string failureReason = null;
            if (issue.SourceType == IssueSourceType.Clash)
            {
                ClashIntegrationService.TryLocateClashInDetective(document, issue, out failureReason);
            }
            // Selecting a Clash Detective row can apply its clash camera. Apply the issue's saved view last.
            if (GetActiveDocumentForModel(false) != document) return;
            GoToIssueViewpoint(issue, document);
            if (!string.IsNullOrWhiteSpace(failureReason))
                MessageBox.Show(this, failureReason, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void GoToViewpointButton_Click(object sender, EventArgs e)
        {
            GoToIssueViewpoint(_bindingSource.Current as Issue);
        }

        private void GoToIssueViewpoint(Issue issue, Document document = null)
        {
            if (issue == null)
            {
                return;
            }

            document = document ?? GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            Guid viewpointId;
            if (!Guid.TryParse(issue.ViewpointReference, out viewpointId))
            {
                // Web Portal / Revit issues carry CameraPose + canonical pins instead (R12).
                if (!TryApplyIssueCameraFallback(issue, document))
                {
                    ShowMissingViewpointMessage();
                }

                return;
            }

            try
            {
                var savedViewpoint =
                    document.SavedViewpoints.ResolveGuid(viewpointId) as SavedViewpoint;
                if (savedViewpoint == null)
                {
                    if (!TryApplyIssueCameraFallback(issue, document))
                    {
                        ShowMissingViewpointMessage();
                    }

                    return;
                }

                if (document.ActiveView == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text("Navisworks does not have an active view.", "ไม่พบมุมมองที่เปิดใช้งานใน Navisworks"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                if (_clashHighlightService.HasActiveOverride
                    && _clashHighlightService.ActiveIssueId != issue.Id)
                {
                    _clashHighlightService.Clear(document);
                    UpdateClashOverrideButtons(issue);
                }

                document.SavedViewpoints.CurrentSavedViewpoint = savedViewpoint;
                document.ActiveView.CopyViewpointFrom(savedViewpoint.Viewpoint, ViewChange.JumpCut);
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

        /// <summary>
        /// R12 fallback for issues without a resolvable Navisworks saved viewpoint: flies the active
        /// view to the issue's CameraPose, or frames its pin, converting canonical meters to the
        /// active document units via <see cref="IssueViewpointNavigation"/>.
        /// </summary>
        private bool TryApplyIssueCameraFallback(Issue issue, Document document)
        {
            if (issue == null || document == null || document.IsClear || document.ActiveView == null)
            {
                return false;
            }

            try
            {
                var metersPerUnit = IssuePinOverlayStore.GetMetersPerUnit(document.Units);
                if (!IssueViewpointNavigation.TryResolveFallbackCamera(issue, metersPerUnit, out var target))
                {
                    return false;
                }

                if (_clashHighlightService.HasActiveOverride
                    && _clashHighlightService.ActiveIssueId != issue.Id)
                {
                    _clashHighlightService.Clear(document);
                    UpdateClashOverrideButtons(issue);
                }

                using (var viewpoint = document.ActiveView.CreateViewpointCopy())
                {
                    viewpoint.Position = new Point3D(target.PosX, target.PosY, target.PosZ);
                    viewpoint.Rotation = new Rotation3D(target.RotX, target.RotY, target.RotZ, target.RotW);
                    viewpoint.Projection = target.IsPerspective
                        ? ViewpointProjection.Perspective
                        : ViewpointProjection.Orthographic;
                    viewpoint.HeightField = target.HeightField;
                    document.ActiveView.CopyViewpointFrom(viewpoint, ViewChange.JumpCut);
                }

                TryApplyFallbackSectionBox(document, target);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Tools ▸ Materialize Viewpoints: turns Web Portal / Revit issues that only carry a CameraPose
        /// or canonical pin into real Navisworks SavedViewpoints (same folder and naming as
        /// "Save Viewpoint"), so they appear in the model tree, BCF and reports and survive in the .nwf.
        /// </summary>
        private void MaterializeIssueViewpoints()
        {
            if (_database == null || !EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            var extension = Path.GetExtension(document.FileName) ?? string.Empty;
            if (!string.Equals(extension, ".nwf", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".nwd", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    this,
                    Loc.Get("Materialize.RequiresNwf"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (document.ActiveView == null)
            {
                MessageBox.Show(
                    this,
                    Loc.Text("Navisworks does not have an active view.", "ไม่พบมุมมองที่เปิดใช้งานใน Navisworks"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            IList<KeyValuePair<Issue, NavisworksCameraTarget>> candidates;
            int unresolved;
            try
            {
                var metersPerUnit = IssuePinOverlayStore.GetMetersPerUnit(document.Units);
                candidates = IssueViewpointNavigation.SelectMaterializeCandidates(_database.GetAll(), metersPerUnit, out unresolved);
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                ShowViewpointError(exception);
                return;
            }

            if (candidates.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Format("Materialize.NoneFound", unresolved),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (MessageBox.Show(
                    this,
                    Loc.Format("Materialize.Confirm", candidates.Count, ViewpointLibrary.FolderName),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                return;
            }

            var created = 0;
            var failed = 0;
            string firstError = null;
            var previousCursor = System.Windows.Forms.Cursor.Current;
            System.Windows.Forms.Cursor.Current = Cursors.WaitCursor;
            try
            {
                foreach (var candidate in candidates)
                {
                    var issue = candidate.Key;
                    var target = candidate.Value;
                    if (_database.IsReadOnly || document.IsClear || document.ActiveView == null)
                    {
                        failed++;
                        continue;
                    }

                    try
                    {
                        using (var viewpoint = document.ActiveView.CreateViewpointCopy())
                        {
                            viewpoint.Position = new Point3D(target.PosX, target.PosY, target.PosZ);
                            viewpoint.Rotation = new Rotation3D(target.RotX, target.RotY, target.RotZ, target.RotW);
                            viewpoint.Projection = target.IsPerspective
                                ? ViewpointProjection.Perspective
                                : ViewpointProjection.Orthographic;
                            viewpoint.HeightField = target.HeightField;
                            // DocumentRecovery journals the write and persists ViewpointReference + UpdatedAtUtc.
                            DocumentRecovery.Save(_database, document, issue, viewpoint, false, ViewpointLibrary.CreateIssueName(issue));
                        }

                        _nwfAutoSaveCoordinator?.MarkIssuePending(issue.Id);
                        created++;
                    }
                    catch (Exception exception) when (IsViewpointOperationError(exception))
                    {
                        failed++;
                        if (firstError == null)
                        {
                            firstError = exception.Message;
                        }
                    }
                }
            }
            finally
            {
                System.Windows.Forms.Cursor.Current = previousCursor;
            }

            ReloadIssues();
            if (created > 0)
            {
                _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                _cloudSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
            }

            var summary = Loc.Format("Materialize.Summary", created, unresolved, failed);
            if (!string.IsNullOrWhiteSpace(firstError))
            {
                summary += Environment.NewLine + Environment.NewLine + firstError;
            }

            MessageBox.Show(
                this,
                summary,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        /// <summary>
        /// Best-effort: restores the CameraPose section box (Web Portal / Revit) on the active view.
        /// Never fails the navigation — an invalid box or a host refusal just leaves clipping as-is.
        /// </summary>
        private static void TryApplyFallbackSectionBox(Document document, NavisworksCameraTarget target)
        {
            var json = IssueViewpointNavigation.BuildSectionBoxClippingJson(target);
            if (json == null || document == null || document.IsClear || document.ActiveView == null)
            {
                return;
            }

            try
            {
                document.ActiveView.TrySetClippingPlanes(json);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine("Section box fallback skipped: " + exception.Message);
            }
        }

        private void LocateIssueInClashDetective(Issue issue)
        {
            if (issue == null)
            {
                return;
            }

            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (!ClashIntegrationService.TryLocateClashInDetective(document, issue, out var failureReason)
                && !string.IsNullOrWhiteSpace(failureReason))
            {
                MessageBox.Show(
                    this,
                    failureReason,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void IssueImagesButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            OpenIssueImages(issue, !IsDatabaseWritableForUser());
        }

        private void IssueAttachmentsButton_Click(object sender, EventArgs e)
        {
            var issue = _bindingSource.Current as Issue;
            if (issue == null || _attachmentService == null)
            {
                return;
            }

            try
            {
                using (var dialog = new IssueAttachmentsForm(issue, _attachmentService,
                    viewOnly: !IsDatabaseWritableForUser() || !CanCurrentUserChangeIssueStatus(issue)))
                {
                    dialog.ShowDialog(this);
                }

                ReloadIssues();
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    this,
                    exception.Message,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OpenCustomFieldsDialog()
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            using (var dialog = new CustomFieldsManagerForm(_database))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    ReloadIssues();
                }
            }
        }

        private void UpdateAttachmentsButtonText(Issue issue)
        {
            if (_issueAttachmentsButton == null)
            {
                return;
            }

            if (issue == null || _attachmentCounts == null || !_attachmentCounts.TryGetValue(issue.Id, out var count) || count <= 0)
            {
                _issueAttachmentsButton.Text = Loc.Get("Action.ManageAttachments");
            }
            else
            {
                _issueAttachmentsButton.Text = Loc.Format("Action.ManageAttachmentsCount", count);
            }

            UpdateDetailsActionsOverflowLayout(GetCurrentDetailsWidth());
        }

        private string BuildCustomFieldsSummary(Issue issue)
        {
            if (issue == null || _customFieldDefinitions == null || _customFieldDefinitions.Count == 0)
            {
                return Loc.Get("Common.None");
            }

            var parts = new List<string>();
            foreach (var field in _customFieldDefinitions)
            {
                var raw = issue.GetCustomFieldValue(field.Id);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var formatted = FormatCustomFieldValueForDisplay(field, raw);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    parts.Add(field.Name + ": " + formatted);
                }
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : Loc.Get("Common.None");
        }

        private static string FormatCustomFieldValueForDisplay(CustomFieldDefinition field, string raw)
        {
            if (field == null || string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            switch (field.FieldType)
            {
                case CustomFieldType.Checkbox:
                    return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase)
                        ? Loc.Text("Yes", "ใช่")
                        : Loc.Text("No", "ไม่ใช่");

                case CustomFieldType.Date:
                    if (DateTime.TryParseExact(
                            raw,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var date)
                        || DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
                    {
                        return Loc.FormatShortDate(date);
                    }

                    return raw;

                default:
                    return raw;
            }
        }

        private void OpenIssueImages(Issue issue, bool viewOnly)
        {
            try
            {
                var canSwitchToManage = IsDatabaseWritableForUser();
                var canApproveAndClose = canSwitchToManage && CanCurrentUserChangeIssueStatus(issue) && issue.Status != IssueStatus.Closed;
                var shouldReload = !viewOnly;
                var approveClose = false;
                using (var dialog = new IssueImagesForm(
                    issue,
                    _modelKey,
                    _imageService,
                    viewOnly,
                    canSwitchToManage,
                    canApproveAndClose))
                {
                    dialog.ShowDialog(this);
                    shouldReload = shouldReload || dialog.EnteredManageMode || dialog.ImagesModified;
                    approveClose = dialog.ApproveAndCloseRequested;
                }

                if (approveClose && canApproveAndClose)
                {
                    QuickUpdateIssueStatusOrPriority(issue, IssueStatus.Closed, null);
                    return;
                }

                if (shouldReload)
                {
                    ReloadIssues();
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                MessageBox.Show(
                    this,
                    Loc.Text("The issue images could not be opened.", "ไม่สามารถเปิดรูปภาพของประเด็นได้") + Environment.NewLine + exception.Message,
                    Loc.Get("Common.AppTitle"),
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
                        Loc.Text(
                            "Please open and save a Navisworks document before using viewpoints.",
                            "กรุณาเปิดและบันทึกไฟล์ Navisworks ก่อนใช้งานมุมมอง"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                return null;
            }

            if (_database == null || IssueDatabase.GetModelKeyHash(document.FileName) != _database.ModelKeyHash)
            {
                if (showMessages)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "The active Navisworks document does not match the model linked to this issue list.",
                            "ไฟล์ Navisworks ที่เปิดอยู่ไม่ตรงกับโมเดลที่เชื่อมโยงกับรายการประเด็นนี้"),
                        Loc.Get("Common.AppTitle"),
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
                Loc.Text("The Navisworks viewpoint operation failed.", "การจัดการมุมมอง Navisworks ล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void ShowMissingViewpointMessage()
        {
            MessageBox.Show(
                this,
                Loc.Text(
                    "The saved viewpoint is not available in the active Navisworks document. Save a new viewpoint for this issue.",
                    "ไม่พบมุมมองที่บันทึกไว้ในไฟล์ Navisworks ปัจจุบัน กรุณาบันทึกมุมมองใหม่สำหรับประเด็นนี้"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void NewButton_Click(object sender, EventArgs e)
        {
            StartNewIssuePinPlacement();
        }

        private void StartNewIssuePinPlacement(IssueTemplate template = null)
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            var document = GetActiveDocumentForModel(true);
            if (document == null)
            {
                return;
            }

            if (IssuePinOverlayStore.PlacementMode == PinPlacementMode.NewIssue)
            {
                _pendingNewIssueTemplate = null;
                IssuePinOverlayStore.CancelPinPlacement(document);
                NotifyPinPlacementCancelled();
                return;
            }

            _pendingNewIssueTemplate = template?.Clone();
            if (IssuePinOverlayStore.BeginPinPlacement(document, PinPlacementMode.NewIssue))
            {
                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Text = Loc.Text(
                        "Pick pin mode: Click on a 3D model surface to place the pin for a new issue (Right-click or Esc to cancel).",
                        "โหมดวางหมุด: คลิกบนผิวชิ้นงาน 3D เพื่อวางหมุดสร้างประเด็นใหม่ (คลิกขวาหรือกด Esc เพื่อยกเลิก)");
                }

                return;
            }

            var fallbackTemplate = _pendingNewIssueTemplate;
            _pendingNewIssueTemplate = null;
            OpenNewIssueEditorDirect(fallbackTemplate);
        }

        private void OpenNewIssueEditorDirect(IssueTemplate template = null)
        {
            if (!EnsureDatabaseReady())
            {
                return;
            }

            _pendingNewIssueTemplate = null;
            var doc = GetActiveDocumentForModel(false);
            var coordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);
            IReadOnlyList<IssueElementRef> selectedRefs = Array.Empty<IssueElementRef>();
            IssueCameraPose directCamera = null;
            double? initPinX = null;
            double? initPinY = null;
            double? initPinZ = null;
            double? pinMetersX = null;
            double? pinMetersY = null;
            double? pinMetersZ = null;
            string pickedElementLabel = null;
            if (doc != null)
            {
                selectedRefs = NavisworksSpatialExtractor.ExtractFromModelItems(doc.CurrentSelection?.SelectedItems, "Primary", 16);
                if (IssuePinOverlayStore.TryPickViewportSurfaceItem(
                    doc,
                    out double autoX,
                    out double autoY,
                    out double autoZ,
                    out ModelItem autoHitItem,
                    out string autoSourceLabel))
                {
                    initPinX = autoX;
                    initPinY = autoY;
                    initPinZ = autoZ;
                    NavisworksSpatialExtractor.TryConvertPointToMeters(
                        doc,
                        autoX,
                        autoY,
                        autoZ,
                        out pinMetersX,
                        out pinMetersY,
                        out pinMetersZ);
                    if (selectedRefs.Count == 0 && autoHitItem != null)
                    {
                        var autoRef = NavisworksSpatialExtractor.ExtractFromModelItem(autoHitItem, "Primary");
                        if (autoRef != null)
                        {
                            selectedRefs = new[] { autoRef };
                        }
                    }

                    pickedElementLabel = !string.IsNullOrWhiteSpace(autoHitItem?.DisplayName)
                        ? autoHitItem.DisplayName.Trim()
                        : autoSourceLabel;
                }

                directCamera = NavisworksSpatialExtractor.ExtractCameraPose(doc, null, pinMetersX, pinMetersY, pinMetersZ);
            }

            _openModalDialogCount++;
            try
            {
                using (var dialog = new IssueEditorForm(
                    null,
                    true,
                    _modelKey,
                    null,
                    null,
                    initPinX,
                    initPinY,
                    initPinZ,
                    pickedElementLabel,
                    template,
                    GetKnownTeamMembers(),
                    _customFieldDefinitions,
                    _attachmentService,
                    TeamDirectoryScope))
                {
                    dialog.SetInitialSpatialMetadata(coordMode, pinMetersX, pinMetersY, pinMetersZ, directCamera, selectedRefs);
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    SaveNewIssueFromEditor(dialog);
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
            }
        }

        private bool EnsureDatabaseReady()
        {
            if (_database != null)
            {
                return true;
            }

            AttachToActiveDocument();
            if (_database != null)
            {
                return true;
            }

            MessageBox.Show(
                this,
                Loc.Text(
                    "Please open a Navisworks model before creating an issue.",
                    "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนสร้างประเด็น"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return false;
        }

        private void SaveNewIssueFromEditor(IssueEditorForm dialog)
        {
            RunStorageAction(() =>
            {
                var issue = dialog.ResultIssue;
                _database.Add(issue);
                AttachEditorImages(issue.Id, dialog.CapturedSnapshots);
                AttachEditorFiles(issue.Id, dialog.PendingAttachmentPaths);
                SaveCreatedIssueViewpoint(issue, dialog.CapturedViewpoint);
                ReloadIssues(issue.Id);
            });
        }

        private void AttachEditorFiles(Guid issueId, IReadOnlyList<string> filePaths)
        {
            if (_attachmentService == null || filePaths == null || filePaths.Count == 0)
            {
                return;
            }

            var errors = new List<string>();
            foreach (var path in filePaths)
            {
                try
                {
                    _attachmentService.AddAttachment(issueId, path);
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            if (errors.Count > 0)
            {
                MessageBox.Show(
                    this,
                    string.Join(Environment.NewLine, errors),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        internal void CompletePinPlacement(PinPlacementResult result)
        {
            if (result == null || IsDisposed || Disposing)
            {
                return;
            }

            if (result.Mode == PinPlacementMode.UpdateIssuePin)
            {
                Issue targetIssue = null;
                if (result.TargetIssueId.HasValue)
                {
                    targetIssue = _allIssues.FirstOrDefault(item => item.Id == result.TargetIssueId.Value);
                }

                if (targetIssue == null)
                {
                    targetIssue = _bindingSource.Current as Issue;
                }

                if (targetIssue != null)
                {
                    SaveIssuePinCoordinate(
                        targetIssue,
                        result.X,
                        result.Y,
                        result.Z,
                        result.ElementName,
                        result.ElementRefs);
                }

                return;
            }

            if (result.Mode == PinPlacementMode.NewIssue)
            {
                if (!EnsureDatabaseReady())
                {
                    return;
                }

                Bitmap initialSnapshot = null;
                Viewpoint initialViewpoint = null;
                var document = GetActiveDocumentForModel(false);
                if (document?.ActiveView != null && !document.ActiveView.IsDisposed)
                {
                    try
                    {
                        using (var captured = document.ActiveView.GenerateImage(
                            ImageGenerationStyle.ScenePlusOverlay,
                            1280,
                            720,
                            true))
                        {
                            if (captured != null)
                            {
                                initialSnapshot = new Bitmap(captured);
                            }
                        }
                    }
                    catch
                    {
                        // Snapshot capture is optional; continue opening editor.
                    }

                    try
                    {
                        initialViewpoint = document.ActiveView.CreateViewpointCopy();
                    }
                    catch
                    {
                        initialViewpoint = null;
                    }
                }

                double? pinMetersX = null;
                double? pinMetersY = null;
                double? pinMetersZ = null;
                NavisworksSpatialExtractor.TryConvertPointToMeters(
                    document,
                    result.X,
                    result.Y,
                    result.Z,
                    out pinMetersX,
                    out pinMetersY,
                    out pinMetersZ);
                var pinCameraPose = NavisworksSpatialExtractor.ExtractCameraPose(
                    document,
                    initialViewpoint,
                    pinMetersX,
                    pinMetersY,
                    pinMetersZ);
                var pinCoordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);

                var template = _pendingNewIssueTemplate;
                _pendingNewIssueTemplate = null;
                _openModalDialogCount++;
                try
                {
                    using (var dialog = new IssueEditorForm(
                        null,
                        true,
                        _modelKey,
                        initialSnapshot,
                        initialViewpoint,
                        result.X,
                        result.Y,
                        result.Z,
                        result.ElementName,
                        template,
                        GetKnownTeamMembers(),
                        _customFieldDefinitions,
                        _attachmentService,
                        TeamDirectoryScope))
                    {
                        dialog.SetInitialSpatialMetadata(
                            pinCoordMode,
                            pinMetersX,
                            pinMetersY,
                            pinMetersZ,
                            pinCameraPose,
                            result.ElementRefs);
                        if (dialog.ShowDialog(this) != DialogResult.OK)
                        {
                            return;
                        }

                        SaveNewIssueFromEditor(dialog);
                    }
                }
                finally
                {
                    _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                }
            }
        }

        internal void NotifyPinPlacementCancelled()
        {
            _pendingNewIssueTemplate = null;
            if (_statusInfoLabel != null && !IsDisposed && !Disposing)
            {
                _statusInfoLabel.Text = Loc.Text(
                    "Pin placement cancelled.",
                    "ยกเลิกการวางหมุด 3D แล้ว");
            }
        }

        internal void NotifyPinPlacementMissed()
        {
            if (_statusInfoLabel != null && !IsDisposed && !Disposing)
            {
                _statusInfoLabel.Text = Loc.Text(
                    "Click directly on a 3D model element surface (Right-click or Esc to cancel).",
                    "กรุณาคลิกลงบนผิวชิ้นงาน 3D โดยตรง (คลิกขวาหรือกด Esc เพื่อยกเลิก)");
            }
        }

        private void EditButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            if (!CanCurrentUserEditIssueMetadata(issue)
                && !CanCurrentUserChangeIssueStatus(issue)
                && !CanCurrentUserPublishDraft(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Editing locked: only Team Admins, the assigned Assignee, or the Draft creator can edit this issue.",
                        "ล็อกการแก้ไข: เฉพาะ Team Admin, ผู้รับผิดชอบ (Assignee) หรือผู้สร้าง Draft นี้เท่านั้นที่แก้ไขประเด็นนี้ได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            try
            {
                using (var dialog = new IssueEditorForm(
                    issue,
                    false,
                    _modelKey,
                    null,
                    GetKnownTeamMembers(),
                    _customFieldDefinitions,
                    _attachmentService,
                    TeamDirectoryScope))
                {
                    dialog.SetCanChangeStatus(CanCurrentUserChangeIssueStatus(issue));
                    dialog.SetCanChangeVisibility(CanCurrentUserChangeIssueVisibility(issue, !issue.IsPublished));
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var titleChanged = !string.Equals(
                        issue.Title,
                        dialog.ResultIssue.Title,
                        StringComparison.Ordinal);

                    RunStorageAction(() =>
                    {
                        _database.Update(dialog.ResultIssue);
                        AttachEditorFiles(dialog.ResultIssue.Id, dialog.PendingAttachmentPaths);
                        foreach (var attachment in dialog.PendingAttachmentRemovals)
                            _attachmentService.RemoveAttachment(dialog.ResultIssue.Id, attachment);
                        TrySyncIssueToClashDetective(dialog.ResultIssue);
                        AttachEditorImages(
                            dialog.ResultIssue.Id,
                            dialog.CapturedSnapshots);
                        var renamedViewpoint = false;
                        if (dialog.CapturedViewpoint != null)
                        {
                            SaveIssueViewpointFromEditor(
                                dialog.ResultIssue,
                                dialog.CapturedViewpoint,
                                true);
                        }
                        else if (titleChanged)
                        {
                            renamedViewpoint = RenameIssueViewpoint(dialog.ResultIssue);
                            if (renamedViewpoint)
                            {
                                _nwfAutoSaveCoordinator?.MarkIssuePending(dialog.ResultIssue.Id);
                            }
                        }

                        ReloadIssues();
                        if (renamedViewpoint && _statusInfoLabel != null)
                        {
                            _statusInfoLabel.Text = Loc.TextFormat(
                                "Renamed saved viewpoint for {0}. Save the Navisworks document to keep this change.",
                                "เปลี่ยนชื่อมุมมองของ {0} แล้ว กรุณาบันทึกไฟล์ Navisworks เพื่อเก็บการเปลี่ยนแปลงนี้",
                                dialog.ResultIssue.DisplayId);
                        }
                    });
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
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
                        Loc.Text("Captured view ", "มุมมองที่จับภาพ ") + (index + 1) + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "The issue was saved, but some captured views could not be attached:",
                        "บันทึกประเด็นแล้ว แต่ไม่สามารถแนบบางมุมมองที่จับภาพไว้ได้:")
                        + Environment.NewLine
                        + string.Join(Environment.NewLine, failures),
                    Loc.Text("Image attachment warning", "คำเตือนการแนบรูปภาพ"),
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
            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var issue = _bindingSource.Current as Issue;
            if (issue == null)
            {
                return;
            }

            if (!CanCurrentUserDeleteIssue(issue))
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Only Team Admins can delete published issues. Non-Admins can delete only their own Draft issues.",
                        "เฉพาะ Team Admin เท่านั้นที่ลบ Issue จริงได้ (สมาชิกทั่วไปลบได้เฉพาะ Draft ของตัวเอง)"),
                    Loc.Text("Delete issue", "ลบประเด็น"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var confirmation = MessageBox.Show(
                this,
                Loc.TextFormat(
                    "Delete issue \"{0}\"? Its history, attached images and linked saved viewpoint will also be deleted.",
                    "ต้องการลบประเด็น \"{0}\" หรือไม่? ประวัติ รูปภาพแนบ และมุมมองที่เชื่อมไว้จะถูกลบด้วย",
                    issue.Title),
                Loc.Text("Delete issue", "ลบประเด็น"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            RunStorageAction(() =>
            {
                DeleteIssuesWithViewpoints(new[] { issue });
            });
        }


        /// <summary>
        /// Drop the saved viewpoint that belonged to a deleted issue so the model
        /// does not keep orphaned entries in the "BIM Issue Manager" folder.
        /// </summary>
        private bool RenameIssueViewpoint(Issue issue)
        {
            Guid viewpointId;
            if (issue == null || !Guid.TryParse(issue.ViewpointReference, out viewpointId))
            {
                return false;
            }

            var document = GetActiveDocumentForModel(false);
            if (document == null)
            {
                ShowViewpointRenameWarning(
                    Loc.Text(
                        "The model is not the active Navisworks document, so its saved viewpoint was not renamed.",
                        "โมเดลนี้ไม่ใช่ไฟล์ที่เปิดใช้งานอยู่ จึงไม่ได้เปลี่ยนชื่อมุมมองที่บันทึกไว้"));
                return false;
            }

            try
            {
                DocumentRecovery.Key(_database, document);
                if (!_database.OwnsViewpoint(issue.Id, viewpointId)) return false;
                if (!ViewpointLibrary.TryRename(document, issue))
                {
                    ShowViewpointRenameWarning(
                        Loc.Text(
                            "The linked saved viewpoint could not be found in this Navisworks document.",
                            "ไม่พบมุมมองที่เชื่อมไว้ในไฟล์ Navisworks นี้"));
                    return false;
                }

                return true;
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                ShowViewpointRenameWarning(exception.Message);
                return false;
            }
        }

        private void ShowViewpointRenameWarning(string detail)
        {
            MessageBox.Show(
                this,
                Loc.Text(
                    "The issue title was updated, but its saved viewpoint in Navisworks could not be renamed.",
                    "อัปเดตหัวข้อประเด็นแล้ว แต่ไม่สามารถเปลี่ยนชื่อมุมมองใน Navisworks ได้")
                    + Environment.NewLine
                    + detail,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void DeleteIssuesWithViewpoints(IEnumerable<Issue> issues)
        {
            using var write = _database.BeginWrite();
            var targets = issues.ToList();
            var doc = GetActiveDocumentForModel(false);
            try
            {
                _imageService.DeleteIssues(targets.Select(i => i.Id));
                foreach (var issue in targets) _checkedIssueIds.Remove(issue.Id);
            }
            finally
            {
                try
                {
                    var pending = DocumentRecovery.Recover(_database, doc);
                    if (pending != null && _statusInfoLabel != null) _statusInfoLabel.Text = pending;
                    if (targets.Any(t => !string.IsNullOrWhiteSpace(t.ViewpointReference)))
                    {
                        _nwfAutoSaveCoordinator?.MarkUnscopedPending();
                    }
                }
                finally { ReloadIssues(); }
            }
        }

        private void ShowViewpointDeleteWarning(string detail)
        {
            MessageBox.Show(
                this,
                Loc.Text(
                    "The issue was deleted, but its saved viewpoint could not be removed from the model.",
                    "ลบประเด็นแล้ว แต่ไม่สามารถลบมุมมองที่บันทึกไว้ออกจากโมเดลได้")
                    + Environment.NewLine
                    + detail
                    + Environment.NewLine
                    + Loc.Text(
                        "You can delete the viewpoint from the Saved Viewpoints panel in Navisworks.",
                        "คุณสามารถลบมุมมองได้จากแผง Saved Viewpoints ใน Navisworks"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private void ExportExcelButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseReady())
            {
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xlsx",
                FileName = "BIM-Issues-" + DateTime.Now.ToString(
                    "yyyyMMdd-HHmm",
                    CultureInfo.InvariantCulture) + ".xlsx",
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                OverwritePrompt = true,
                Title = Loc.Text("Export filtered issues", "ส่งออกประเด็นตามตัวกรอง")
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
                    var latestCommentsByIssueId = new Dictionary<Guid, string>();
                    var missingImageCount = 0;
                    foreach (var issue in issues)
                    {
                        var comments = _database.GetComments(issue.Id);
                        var latestComment = comments == null
                            ? null
                            : comments.OrderByDescending(c => c.CreatedAtUtc).FirstOrDefault();
                        if (latestComment != null && !string.IsNullOrWhiteSpace(latestComment.Body))
                        {
                            var authorPrefix = string.IsNullOrWhiteSpace(latestComment.Author)
                                ? string.Empty
                                : latestComment.Author.Trim() + ": ";
                            latestCommentsByIssueId[issue.Id] = authorPrefix + latestComment.Body.Trim();
                        }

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
                            missingImageCount++;
                            continue;
                        }

                        imagesByIssueId[issue.Id] = File.ReadAllBytes(imagePath);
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
                        imageMode,
                        _customFieldDefinitions,
                        _database.Owner.ModelId,
                        _database.Owner.DatabaseId,
                        latestCommentsByIssueId);
                    var message = missingImageCount > 0
                        ? Loc.TextFormat(
                            "Exported {0} filtered issue(s). Skipped {1} missing image file(s).",
                            "ส่งออกประเด็นตามตัวกรองแล้ว {0} รายการ (ข้ามรูปภาพที่ไม่พบไฟล์ {1} รายการ)",
                            _bindingSource.Count,
                            missingImageCount)
                        : Loc.TextFormat(
                            "Exported {0} filtered issue(s).",
                            "ส่งออกประเด็นตามตัวกรองแล้ว {0} รายการ",
                            _bindingSource.Count);
                    MessageBox.Show(
                        this,
                        message,
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        missingImageCount > 0
                            ? MessageBoxIcon.Warning
                            : MessageBoxIcon.Information);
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
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                Multiselect = false,
                Title = Loc.Text("Import issues from Excel", "นำเข้าประเด็นจาก Excel")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previewDatabase = _database;
                IList<IssueExcelImportRow> previewRows = null;
                try
                {
                    previewRows = _excelService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll(),
                        _customFieldDefinitions,
                        _database.GetDeletedIssueTombstones().Select(t => t.IssueId), _database.Owner.ModelId, _database.Owner.DatabaseId);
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
                        DocumentRecovery.Key(previewDatabase, Autodesk.Navisworks.Api.Application.ActiveDocument);
                        importedCount = previewDatabase.AddImportedIssues(
                            preview.ImportableIssues,
                            out skippedDuplicates);
                    });

                    if (importedCount < 0)
                    {
                        return;
                    }

                    ReloadIssues();
                    if (importedCount > 0)
                    {
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Imported {0} issue(s). Skipped {1} duplicate source row(s).",
                            "นำเข้าประเด็นแล้ว {0} รายการ (ข้ามรายการซ้ำ {1} รายการ)",
                            importedCount,
                            skippedDuplicates),
                        Loc.Get("Common.AppTitle"),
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
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                OverwritePrompt = true,
                Title = Loc.Text("Save Excel import template", "บันทึกไฟล์เทมเพลตนำเข้า Excel")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    _excelService.ExportTemplate(dialog.FileName, _customFieldDefinitions);
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "The standard Excel import template was saved.",
                            "บันทึกเทมเพลตมาตรฐานสำหรับนำเข้า Excel สำเร็จแล้ว"),
                        Loc.Get("Common.AppTitle"),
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
                Filter = Loc.Text("BCF 2.1 file (*.bcf)|*.bcf", "ไฟล์ BCF 2.1 (*.bcf)|*.bcf"),
                OverwritePrompt = true,
                Title = Loc.Text("Export filtered issues to BCF 2.1", "ส่งออกประเด็นตามตัวกรองเป็น BCF 2.1")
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
                        Loc.TextFormat(
                            "Exported {0} filtered topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} unavailable attachment(s).",
                            "ส่งออก {0} หัวข้อ, {1} มุมมอง และ {2} รูปภาพ (ข้ามไฟล์แนบที่ไม่พร้อมใช้งาน {3} รายการ)",
                            topicCount,
                            viewpointCount,
                            snapshotCount,
                            skippedCount),
                        Loc.Get("Common.AppTitle"),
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
                    Loc.Text(
                        "Please open a Navisworks model before importing saved viewpoints.",
                        "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Saved Viewpoints"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (!EnsureDatabaseWritable())
            {
                return;
            }

            if (document.SavedViewpoints.RootItem == null
                || document.SavedViewpoints.RootItem.Children.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "No Saved Viewpoints were found in the active Navisworks model.",
                        "ไม่พบ Saved Viewpoints ในไฟล์โมเดล Navisworks ที่เปิดอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            _nwfAutoSaveCoordinator?.BeginBatch();
            try
            {
                using (var dialog = new BatchViewpointImportForm(document, _database, TeamDirectoryScope))
                {
                    dialog.ShowDialog(this);
                    if (dialog.ModifiedViewpointIssueIds.Count > 0)
                    {
                        _nwfAutoSaveCoordinator?.MarkIssuesPending(dialog.ModifiedViewpointIssueIds);
                    }

                    if (dialog.ImportedCount > 0)
                    {
                        ReloadIssues();
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                _nwfAutoSaveCoordinator?.EndBatch();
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
                        Loc.Text(
                            "Please open a Navisworks model before importing clashes.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Clash"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Please open a Navisworks model before importing clashes.",
                        "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Clash"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var tests = ClashIntegrationService.GetClashTests(document);
            if (tests.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "No Clash Detective tests were found in the active Navisworks model.",
                        "ไม่พบ Clash Detective test ในไฟล์โมเดล Navisworks ที่เปิดอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            _nwfAutoSaveCoordinator?.BeginBatch();
            try
            {
                using (var dialog = new BatchClashImportForm(document, _database, TeamDirectoryScope))
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK && dialog.ImportedCount > 0)
                    {
                        if (dialog.ModifiedViewpointIssueIds.Count > 0)
                        {
                            _nwfAutoSaveCoordinator?.MarkIssuesPending(dialog.ModifiedViewpointIssueIds);
                        }

                        ReloadIssues();
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                        MessageBox.Show(
                            this,
                            Loc.TextFormat(
                                "Successfully imported {0} clash issue(s).",
                                "นำเข้าประเด็น Clash สำเร็จ {0} รายการ",
                                dialog.ImportedCount),
                            Loc.Get("Common.AppTitle"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                _nwfAutoSaveCoordinator?.EndBatch();
            }
        }

        private void ImportBcfButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = Loc.Text("BCF 2.1 file (*.bcf;*.bcfzip)|*.bcf;*.bcfzip", "ไฟล์ BCF 2.1 (*.bcf;*.bcfzip)|*.bcf;*.bcfzip"),
                Multiselect = false,
                Title = Loc.Text("Import issues from BCF 2.1", "นำเข้าประเด็นจาก BCF 2.1")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previewDatabase = _database;
                IList<BcfImportRow> previewRows;
                try
                {
                    previewRows = _bcfService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll().Where(i => i.SourceType != IssueSourceType.Bcf ||
                            i.Id != ImportIdentity.For("BCF topic", i.SourceReference) ||
                            _database.HistoryExists(i.Id, ImportIdentity.For("BCF completed", i.Id.ToString("D")))));
                    foreach (var row in previewRows.Where(r => r.ContentDigest != null))
                        _database.VerifyBcfTopic(Guid.Parse(row.TopicGuid), row.ContentDigest, false);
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
                    var importCoordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);
                    _nwfAutoSaveCoordinator?.BeginBatch();
                    try
                    {
                        foreach (var row in preview.ImportableTopics)
                        {
                            using var operation = _database.BeginWrite();
                            var complete = true;
                            Issue existing;
                            try
                            {
                                if (!ReferenceEquals(previewDatabase, _database)) throw new InvalidOperationException("Document changed during BCF import.");
                                DocumentRecovery.Key(previewDatabase, document);
                                existing = _database.GetAll().FirstOrDefault(i => i.Id == row.Issue.Id);
                                if (existing != null && (existing.SourceType != IssueSourceType.Bcf || existing.SourceReference != row.Issue.SourceReference))
                                    throw new InvalidDataException("BCF topic conflicts with another issue.");
                                _database.VerifyBcfTopic(Guid.Parse(row.TopicGuid), row.ContentDigest, true);
                                if (existing == null)
                                {
                                    row.Issue.SetCoordinateMode(importCoordMode);
                                }
                                if (existing == null && (_database.GetDeletedIssueTombstones().Any(t => t.IssueId == row.Issue.Id) ||
                                    !_database.AddFromSource(row.Issue)))
                                {
                                    skippedCount++;
                                    continue;
                                }

                                if (existing == null) importedCount++;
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
                                            _database.ImportCommentFromSync(comment);
                                        }
                                        catch (Exception exception) when (IsBcfStorageError(exception))
                                        {
                                            complete = false;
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

                            if (row.Camera != null && string.IsNullOrWhiteSpace(existing?.ViewpointReference))
                            {
                                try
                                {
                                    SaveImportedBcfViewpoint(document, row);
                                    viewpointCount++;
                                }
                                catch (Exception exception) when (IsBcfOperationError(exception))
                                {
                                    complete = false;
                                    AddBcfWarning(
                                        warnings,
                                        row.Title + ": viewpoint was skipped. " + exception.Message);
                                }
                            }

                            for (int n = 0; n < row.Snapshots.Count; n++)
                            {
                                var snapshot = row.Snapshots[n];
                                var imageId = ImportIdentity.For(row.Issue.Id.ToString("D"), "snapshot " + n.ToString(CultureInfo.InvariantCulture));
                                try
                                {
                                    var saved = _database.GetIssueImages(row.Issue.Id).FirstOrDefault(i => i.Id == imageId);

                                    using (var stream = new MemoryStream(snapshot, false))
                                    using (var image = Image.FromStream(stream))
                                    using (var bitmap = new Bitmap(image))
                                    {
                                        _imageService.AddSnapshot(row.Issue.Id, bitmap, imageId);
                                    }

                                    if (saved == null) snapshotCount++;
                                }
                                catch (Exception exception) when (IsImageOperationError(exception))
                                {
                                    complete = false;
                                    AddBcfWarning(
                                        warnings,
                                        row.Title + ": snapshot was skipped. " + exception.Message);
                                }
                            }

                            if (complete)
                            {
                                try { _database.CompleteBcfImport(row.Issue.Id); }
                                catch (Exception exception) when (IsBcfStorageError(exception))
                                {
                                    AddBcfWarning(warnings, row.Title + ": topic data saved. Completion receipt pending. " + exception.Message);
                                }
                            }
                            if (!string.IsNullOrWhiteSpace(row.Details))
                            {
                                AddBcfWarning(warnings, row.Title + ": " + row.Details);
                            }
                        }
                    }
                    catch (Exception exception) when (IsBcfOperationError(exception))
                    {
                        AddBcfWarning(warnings, "BCF import stopped. Previously committed topics remain available. " + exception.Message);
                    }
                    finally
                    {
                        _nwfAutoSaveCoordinator?.EndBatch();
                    }

                    ReloadIssues();
                    if (importedCount > 0 || viewpointCount > 0 || snapshotCount > 0)
                    {
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                    var message = Loc.TextFormat(
                        "Imported {0} topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} duplicate or invalid topic(s).",
                        "นำเข้า {0} หัวข้อ, {1} มุมมอง และ {2} รูปภาพ (ข้ามรายการซ้ำหรือไม่สมบูรณ์ {3} รายการ)",
                        importedCount,
                        viewpointCount,
                        snapshotCount,
                        skippedCount);
                    if (viewpointCount > 0)
                    {
                        message += Environment.NewLine
                            + Loc.Text(
                                "Save the Navisworks document to keep the imported viewpoints.",
                                "กรุณาบันทึกไฟล์ Navisworks เพื่อให้มุมมองที่นำเข้ายังคงอยู่");
                    }

                    if (warnings.Count > 0)
                    {
                        message += Environment.NewLine
                            + Environment.NewLine
                            + Loc.Text("Some items need attention:", "รายการที่ควรตรวจสอบ:")
                            + Environment.NewLine
                            + string.Join(Environment.NewLine, warnings);
                    }

                    MessageBox.Show(
                        this,
                        message,
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        warnings.Count == 0
                            ? MessageBoxIcon.Information
                            : MessageBoxIcon.Warning);
                }
            }
        }

        private void SaveImportedBcfViewpoint(Document document, BcfImportRow row)
        {
            using var viewpoint = BcfService.CreateNavisworksViewpoint(document, row.Camera);
            DocumentRecovery.Save(_database, document, row.Issue, viewpoint, false, "BIM Issue Manager - BCF - " + row.Title);
            _nwfAutoSaveCoordinator?.MarkIssuePending(row.Issue.Id);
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
                Loc.Text("The BCF operation failed.", "การจัดการไฟล์ BCF ล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void ShowExcelError(Exception exception)
        {
            MessageBox.Show(
                this,
                Loc.Text("The Excel operation failed.", "การจัดการไฟล์ Excel ล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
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

        private void ShowBackupError(Exception exception, string details = null)
        {
            MessageBox.Show(
                this,
                Loc.Text("The backup operation failed.", "การสำรอง/กู้คืนข้อมูลล้มเหลว") + Environment.NewLine + exception.Message
                    + (details == null ? string.Empty : Environment.NewLine + details),
                Loc.Get("Common.AppTitle"),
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
                Loc.Text("The issue database operation failed.", "การทำงานกับฐานข้อมูลประเด็นล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
