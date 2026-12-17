using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    /// <summary>
    /// Modal dialog to create or edit a BIM Issue directly from Autodesk Revit with full
    /// Navisworks metadata parity (Status, Type/Subtype, Root Cause, Start/Due dates, Custom Fields,
    /// Multi-photo + Markup canvas, Reference Attachments, and Draft Auto-Save Recovery).
    /// </summary>
    internal sealed class RevitNewIssueForm : Form
    {
        private sealed class StagedSnapshotItem
        {
            public StagedSnapshotItem(string displayName, Bitmap image)
            {
                DisplayName = displayName ?? string.Empty;
                Image = image;
            }

            public string DisplayName { get; }
            public Bitmap Image { get; set; }

            public override string ToString() => DisplayName;
        }

        private sealed class CustomFieldBinding
        {
            public CustomFieldDefinition Field { get; set; }
            public Control Control { get; set; }
        }

        private readonly HostNewIssueContext _context;
        private readonly Issue _editingIssue;
        private readonly IssueTemplate _template;
        private readonly bool _canChangeVisibility = true;
        private readonly bool _canChangeStatus = true;
        private readonly string _teamSyncFolder;
        private readonly string _modelKey;
        private readonly IList<string> _knownAssignees;
        private readonly IList<CustomFieldDefinition> _customFields;
        private readonly IssueAttachmentService _attachmentService;

        private readonly List<StagedSnapshotItem> _stagedSnapshots = new List<StagedSnapshotItem>();
        private readonly List<CustomFieldBinding> _customFieldBindings = new List<CustomFieldBinding>();
        private readonly List<IssueAttachment> _existingAttachments = new List<IssueAttachment>();
        private readonly List<string> _pendingAttachmentPaths = new List<string>();
        private readonly List<IssueAttachment> _pendingAttachmentRemovals = new List<IssueAttachment>();

        private ToolTip _toolTip;
        private PillLabel _headerStatusPill;
        private Panel _draftRecoveryBanner;
        private Label _draftRecoveryLabel;
        private Button _restoreDraftButton;
        private Button _discardDraftButton;

        private TabControl _tabControl;
        private TabPage _generalTab;
        private TabPage _customTab;

        private TextBox _titleBox;
        private ComboBox _statusCombo;
        private ComboBox _priorityCombo;
        private ComboBox _typeCombo;
        private ComboBox _subtypeCombo;
        private TextBox _assigneeBox;
        private Button _pickAssigneeButton;
        private ContextMenuStrip _assigneeMenu;
        private ComboBox _rootCauseCombo;
        private DateTimePicker _startDatePicker;
        private DateTimePicker _dueDatePicker;
        private TextBox _levelBox;
        private TextBox _locationBox;
        private TextBox _watchersBox;
        private Button _pickWatchersButton;
        private ContextMenuStrip _watchersMenu;
        private CheckBox _draftCheck;
        private TextBox _descriptionBox;

        private PictureBox _snapshotBox;
        private Label _emptySnapLabel;
        private ListBox _snapshotStripList;
        private Button _addPhotoButton;
        private Button _markupButton;
        private Button _removePhotoButton;

        private ListBox _attachmentsListBox;
        private Button _addAttachButton;
        private Button _openAttachButton;
        private Button _removeAttachButton;

        private Button _createButton;
        private Button _cancelButton;

        private bool _suppressTypeEvents;
        private bool _suppressDraftTracking;
        private bool _draftWrittenThisSession;
        private Timer _draftAutoSaveTimer;
        private IssueEditorDraft _pendingRecoverableDraft;

        public string IssueTitle { get; private set; } = string.Empty;
        public string IssueDescription { get; private set; } = string.Empty;
        public IssueStatus Status { get; private set; } = IssueStatus.Open;
        public IssuePriority Priority { get; private set; } = IssuePriority.Normal;
        public string IssueType { get; private set; } = string.Empty;
        public string IssueSubtype { get; private set; } = string.Empty;
        public string Assignee { get; private set; } = string.Empty;
        public string RootCause { get; private set; } = string.Empty;
        public DateTime? StartDate { get; private set; }
        public DateTime? DueDate { get; private set; }
        public IReadOnlyList<string> Watchers { get; private set; } = Array.Empty<string>();
        public string Level { get; private set; } = string.Empty;
        public string LocationText { get; private set; } = string.Empty;
        public bool CreateAsDraft { get; private set; }
        public IReadOnlyDictionary<Guid, string> CustomFieldValues { get; private set; } = new Dictionary<Guid, string>();
        public IReadOnlyList<Bitmap> StagedSnapshots => _stagedSnapshots.ConvertAll(s => s.Image).AsReadOnly();
        public IReadOnlyList<string> PendingAttachmentPaths => _pendingAttachmentPaths.AsReadOnly();
        public IReadOnlyList<IssueAttachment> PendingAttachmentRemovals => _pendingAttachmentRemovals.AsReadOnly();

        private Guid? DraftIssueId => _editingIssue?.Id;

        public RevitNewIssueForm(
            HostNewIssueContext context,
            string teamSyncFolder,
            IList<string> knownAssignees = null,
            IssueTemplate template = null,
            string modelKey = null,
            IList<CustomFieldDefinition> customFields = null,
            IssueAttachmentService attachmentService = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _teamSyncFolder = teamSyncFolder;
            _knownAssignees = knownAssignees ?? Array.Empty<string>();
            _template = template?.Clone();
            _modelKey = modelKey ?? string.Empty;
            _customFields = (customFields ?? Array.Empty<CustomFieldDefinition>())
                .Where(f => f != null && f.IsActive)
                .OrderBy(f => f.DisplayOrder)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _attachmentService = attachmentService;

            Text = Loc.Get("RevitNew.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(820, 560);
            Size = new Size(920, 640);
            UiTheme.ApplyForm(this);

            BuildLayout();
            ApplyTemplateDefaults();
            LoadSnapshotPreview();
            ReloadAttachmentsList();
            UpdateHeaderStatusPill();
            InitializeDraftRecovery();
        }

        public RevitNewIssueForm(
            Issue existingIssue,
            string teamSyncFolder,
            IList<string> knownAssignees = null,
            bool canChangeVisibility = true,
            bool canChangeStatus = true,
            string modelKey = null,
            IList<CustomFieldDefinition> customFields = null,
            IssueAttachmentService attachmentService = null)
        {
            _editingIssue = existingIssue ?? throw new ArgumentNullException(nameof(existingIssue));
            _canChangeVisibility = canChangeVisibility;
            _canChangeStatus = canChangeStatus;
            _teamSyncFolder = teamSyncFolder;
            _knownAssignees = knownAssignees ?? Array.Empty<string>();
            _modelKey = modelKey ?? string.Empty;
            _customFields = (customFields ?? Array.Empty<CustomFieldDefinition>())
                .Where(f => f != null && f.IsActive)
                .OrderBy(f => f.DisplayOrder)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _attachmentService = attachmentService;

            Text = Loc.Get("Editor.TitleEdit");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(760, 540);
            Size = new Size(860, 610);
            UiTheme.ApplyForm(this);

            BuildLayout();
            PopulateForEdit(existingIssue);
            ReloadAttachmentsList();
            UpdateHeaderStatusPill();
            InitializeDraftRecovery();
        }

        private void BuildLayout()
        {
            _toolTip = new ToolTip();
            UiTheme.ConfigureRichToolTip(_toolTip);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Canvas
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Header
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Draft recovery banner
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // Body
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Footer

            // 1. Header
            var header = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 10, 16, 10)
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var headerTop = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                BackColor = UiTheme.Surface,
                WrapContents = false,
                Margin = new Padding(0)
            };
            var titleLbl = new Label
            {
                Text = _editingIssue != null
                    ? (string.IsNullOrWhiteSpace(_editingIssue.DisplayId) ? Loc.Get("Editor.TitleEdit") : $"{_editingIssue.DisplayId} — {Loc.Get("Editor.TitleEdit")}")
                    : Loc.Get("RevitNew.WindowTitle"),
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 10, 0),
                UseMnemonic = false
            };
            var autoPill = new PillLabel { Margin = new Padding(0, 4, 6, 0) };
            if (_editingIssue != null)
            {
                autoPill.SetPill(Loc.Get("Editor.TitleEdit"), UiTheme.BrandDark, UiTheme.BrandSoft);
            }
            else
            {
                autoPill.SetPill(Loc.Get("RevitNew.AutoCaptured"), UiTheme.Info, UiTheme.InfoSoft);
            }

            _headerStatusPill = new PillLabel { Margin = new Padding(0, 4, 0, 0) };

            headerTop.Controls.Add(titleLbl);
            headerTop.Controls.Add(autoPill);
            headerTop.Controls.Add(_headerStatusPill);

            var subLbl = new Label
            {
                Text = BuildContextSummaryText(),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Info,
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(0, 4, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subLbl);
            header.Controls.Add(headerTop);

            // 2. Draft Auto-Save Recovery Banner (hidden until draft detected)
            _draftRecoveryBanner = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = UiTheme.WarnSoft,
                Padding = new Padding(16, 4, 16, 4),
                Visible = false
            };
            _draftRecoveryBanner.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _draftRecoveryBanner.ClientSize);

            var draftBannerLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = UiTheme.WarnSoft
            };
            draftBannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            draftBannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            draftBannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _draftRecoveryLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            _restoreDraftButton = new Button
            {
                Text = Loc.Get("Editor.RestoreDraftButton"),
                Margin = new Padding(6, 0, 4, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_restoreDraftButton);
            _restoreDraftButton.Height = 26;
            _restoreDraftButton.Click += (s, e) => RestorePendingDraft();

            _discardDraftButton = new Button
            {
                Text = Loc.Get("Editor.DiscardDraftButton"),
                Margin = new Padding(0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_discardDraftButton);
            _discardDraftButton.Height = 26;
            _discardDraftButton.Click += (s, e) => DiscardPendingDraft();

            draftBannerLayout.Controls.Add(_draftRecoveryLabel, 0, 0);
            draftBannerLayout.Controls.Add(_restoreDraftButton, 1, 0);
            draftBannerLayout.Controls.Add(_discardDraftButton, 2, 0);
            _draftRecoveryBanner.Controls.Add(draftBannerLayout);

            // 3. Body Split (Left Tabbed Card + Right Stacked Snapshot/Attachments Cards)
            var isCreateMode = _editingIssue == null;
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(12),
                BackColor = UiTheme.Canvas
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, isCreateMode ? 58f : 65f));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, isCreateMode ? 42f : 35f));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Left Card with 2 Tabs (General | Custom Fields)
            var leftCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(8)
            };

            _tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont
            };
            _generalTab = new TabPage(Loc.Get("Editor.TabGeneral"))
            {
                BackColor = UiTheme.Surface,
                Padding = new Padding(8),
                AutoScroll = true
            };
            _customTab = new TabPage(FormatCustomTabTitle())
            {
                BackColor = UiTheme.Surface,
                Padding = new Padding(10),
                AutoScroll = true
            };

            BuildGeneralTab(_generalTab);
            BuildCustomFieldsTab(_customTab);
            _tabControl.TabPages.Add(_generalTab);
            _tabControl.TabPages.Add(_customTab);
            leftCard.Controls.Add(_tabControl);

            // Right Column (Option A Stacked Cards)
            var rightTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = isCreateMode ? 2 : 1,
                BackColor = UiTheme.Canvas,
                Margin = new Padding(0)
            };
            rightTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            if (isCreateMode)
            {
                rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 64f));
                rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 36f));
                rightTable.Controls.Add(BuildSnapshotCard(), 0, 0);
                rightTable.Controls.Add(BuildAttachmentsCard(isBottomStacked: true), 0, 1);
            }
            else
            {
                rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                rightTable.Controls.Add(BuildAttachmentsCard(isBottomStacked: false), 0, 0);
            }

            body.Controls.Add(leftCard, 0, 0);
            body.Controls.Add(rightTable, 1, 0);

            // 4. Footer
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            var footerTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface
            };
            footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var syncHintLbl = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = Loc.Get("RevitNew.SyncHint"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            var btnFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                WrapContents = false
            };

            _createButton = new Button
            {
                Text = _editingIssue != null ? Loc.Get("Common.Save") : ("✓ " + Loc.Get("RevitNew.CreateButton")),
                AutoSize = true,
                MinimumSize = new Size(115, 30),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_createButton);
            _createButton.Click += CreateButton_Click;
            _toolTip.SetToolTip(_createButton, Loc.Get("Tip.RevitNew.Create"));

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                AutoSize = true,
                MinimumSize = new Size(82, 30),
                Margin = new Padding(8, 0, 0, 0),
                DialogResult = DialogResult.Cancel,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_cancelButton);
            _toolTip.SetToolTip(_cancelButton, Loc.Get("Tip.RevitNew.Cancel"));
            UiTheme.AlignButtonRow(_cancelButton, _createButton);

            btnFlow.Controls.Add(_createButton);
            btnFlow.Controls.Add(_cancelButton);

            footerTable.Controls.Add(syncHintLbl, 0, 0);
            footerTable.Controls.Add(btnFlow, 1, 0);
            footer.Controls.Add(footerTable);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(_draftRecoveryBanner, 0, 1);
            root.Controls.Add(body, 0, 2);
            root.Controls.Add(footer, 0, 3);
            Controls.Add(root);
            AcceptButton = _createButton;
            CancelButton = _cancelButton;
        }

        private void BuildGeneralTab(TabPage tab)
        {
            var formGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 17,
                BackColor = UiTheme.Surface
            };
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            for (var r = 0; r < 16; r++) formGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            formGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Row 0-1: Title *
            var titleCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.TitleLabel"));
            _titleBox = new TextBox
            {
                Dock = DockStyle.Top,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 2, 0, 6)
            };
            UiTheme.StyleInput(_titleBox);
            _titleBox.TextChanged += OnDraftInputChanged;
            formGrid.Controls.Add(titleCaption, 0, 0);
            formGrid.SetColumnSpan(titleCaption, 2);
            formGrid.Controls.Add(_titleBox, 0, 1);
            formGrid.SetColumnSpan(_titleBox, 2);

            // Row 2-3: Status & Priority
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldStatus")), 0, 2);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.PriorityLabel")), 1, 2);

            _statusCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FormattingEnabled = true,
                Margin = new Padding(0, 2, 8, 6),
                Enabled = _editingIssue == null || _canChangeStatus
            };
            UiTheme.StyleInput(_statusCombo);
            _statusCombo.Format += (s, e) =>
            {
                if (e.ListItem is IssueStatus st)
                {
                    e.Value = Loc.Status(st);
                }
            };
            foreach (IssueStatus st in Enum.GetValues(typeof(IssueStatus)))
            {
                _statusCombo.Items.Add(st);
            }
            _statusCombo.SelectedItem = IssueStatus.Open;
            _statusCombo.SelectedIndexChanged += (s, e) =>
            {
                UpdateHeaderStatusPill();
                ScheduleDraftAutoSave();
            };

            _priorityCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FormattingEnabled = true,
                Margin = new Padding(4, 2, 0, 6)
            };
            UiTheme.StyleInput(_priorityCombo);
            _priorityCombo.Format += (s, e) =>
            {
                if (e.ListItem is IssuePriority p)
                {
                    e.Value = Loc.Priority(p);
                }
            };
            foreach (IssuePriority p in Enum.GetValues(typeof(IssuePriority)))
            {
                _priorityCombo.Items.Add(p);
            }
            _priorityCombo.SelectedItem = IssuePriority.Normal;
            _priorityCombo.SelectedIndexChanged += OnDraftInputChanged;

            formGrid.Controls.Add(_statusCombo, 0, 3);
            formGrid.Controls.Add(_priorityCombo, 1, 3);

            // Row 4-5: Type & Subtype
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldType")), 0, 4);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldSubtype")), 1, 4);

            _typeCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDown,
                Margin = new Padding(0, 2, 8, 6)
            };
            UiTheme.StyleInput(_typeCombo);
            _typeCombo.Items.Add(string.Empty);
            foreach (var preset in IssueTypePresets.AllTypes)
            {
                _typeCombo.Items.Add(preset);
            }
            _typeCombo.SelectedIndexChanged += (s, e) =>
            {
                if (!_suppressTypeEvents)
                {
                    RefreshSubtypeOptions(_typeCombo.Text, preserveExisting: false);
                    ScheduleDraftAutoSave();
                }
            };
            _typeCombo.TextChanged += (s, e) =>
            {
                if (!_suppressTypeEvents)
                {
                    RefreshSubtypeOptions(_typeCombo.Text, preserveExisting: true);
                    ScheduleDraftAutoSave();
                }
            };

            _subtypeCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDown,
                Margin = new Padding(4, 2, 0, 6)
            };
            UiTheme.StyleInput(_subtypeCombo);
            _subtypeCombo.Items.Add(string.Empty);
            _subtypeCombo.TextChanged += OnDraftInputChanged;

            formGrid.Controls.Add(_typeCombo, 0, 5);
            formGrid.Controls.Add(_subtypeCombo, 1, 5);

            // Row 6-7: Assignee & Root Cause
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.AssigneeLabel")), 0, 6);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldRootCause")), 1, 6);

            var assigneeRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 2, 8, 6)
            };
            assigneeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            assigneeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _assigneeBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont
            };
            UiTheme.StyleInput(_assigneeBox);
            _assigneeBox.TextChanged += OnDraftInputChanged;
            _pickAssigneeButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickAssigneeButton.Margin = new Padding(4, 0, 0, 0);
            _pickAssigneeButton.Click += (s, e) => ShowAssigneePicker();
            _toolTip.SetToolTip(_pickAssigneeButton, Loc.Get("Tip.RevitNew.PickAssignee"));
            assigneeRow.Controls.Add(_assigneeBox, 0, 0);
            assigneeRow.Controls.Add(_pickAssigneeButton, 1, 0);

            _rootCauseCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDown,
                Margin = new Padding(4, 2, 0, 6)
            };
            UiTheme.StyleInput(_rootCauseCombo);
            _rootCauseCombo.Items.Add(string.Empty);
            foreach (var rc in IssueRootCausePresets.All)
            {
                _rootCauseCombo.Items.Add(rc);
            }
            _rootCauseCombo.TextChanged += OnDraftInputChanged;

            formGrid.Controls.Add(assigneeRow, 0, 7);
            formGrid.Controls.Add(_rootCauseCombo, 1, 7);

            // Row 8-9: Start Date & Due Date
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldStartDate")), 0, 8);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldDueDate")), 1, 8);

            _startDatePicker = new DateTimePicker
            {
                Dock = DockStyle.Top,
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false,
                Margin = new Padding(0, 2, 8, 6)
            };
            _startDatePicker.ValueChanged += OnDraftInputChanged;

            _dueDatePicker = new DateTimePicker
            {
                Dock = DockStyle.Top,
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false,
                Margin = new Padding(4, 2, 0, 6)
            };
            _dueDatePicker.ValueChanged += OnDraftInputChanged;

            formGrid.Controls.Add(_startDatePicker, 0, 9);
            formGrid.Controls.Add(_dueDatePicker, 1, 9);

            // Row 10-11: Level & Location
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.LevelLabel")), 0, 10);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.LocationLabel")), 1, 10);

            _levelBox = new TextBox
            {
                Dock = DockStyle.Top,
                Text = _context?.SuggestedLevel ?? string.Empty,
                Margin = new Padding(0, 2, 8, 6)
            };
            UiTheme.StyleInput(_levelBox);
            _levelBox.TextChanged += OnDraftInputChanged;

            _locationBox = new TextBox
            {
                Dock = DockStyle.Top,
                Margin = new Padding(4, 2, 0, 6)
            };
            UiTheme.StyleInput(_locationBox);
            _locationBox.TextChanged += OnDraftInputChanged;

            formGrid.Controls.Add(_levelBox, 0, 11);
            formGrid.Controls.Add(_locationBox, 1, 11);

            // Row 12-13: Watchers (full width with Pick...)
            var watchersCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.WatchersLabel"));
            formGrid.Controls.Add(watchersCaption, 0, 12);
            formGrid.SetColumnSpan(watchersCaption, 2);

            var watchersRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 2, 0, 6)
            };
            watchersRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            watchersRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _watchersBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont
            };
            UiTheme.StyleInput(_watchersBox);
            _watchersBox.TextChanged += OnDraftInputChanged;
            _pickWatchersButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickWatchersButton.Margin = new Padding(4, 0, 0, 0);
            _pickWatchersButton.Click += (s, e) => ShowWatchersPicker();
            _toolTip.SetToolTip(_pickWatchersButton, Loc.Get("Tip.RevitNew.PickWatchers"));
            watchersRow.Controls.Add(_watchersBox, 0, 0);
            watchersRow.Controls.Add(_pickWatchersButton, 1, 0);
            formGrid.Controls.Add(watchersRow, 0, 13);
            formGrid.SetColumnSpan(watchersRow, 2);

            // Row 14: Draft Checkbox
            var isTeamAdmin = false;
            try { isTeamAdmin = TeamDirectoryService.IsCurrentUserAdmin(null, _teamSyncFolder); } catch { }
            _draftCheck = new CheckBox
            {
                Text = Loc.Get("RevitNew.DraftCheck"),
                Checked = _editingIssue != null ? !_editingIssue.IsPublished : !isTeamAdmin,
                Enabled = _editingIssue == null || _canChangeVisibility,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 6),
                UseMnemonic = false
            };
            _draftCheck.CheckedChanged += OnDraftInputChanged;
            _toolTip.SetToolTip(_draftCheck, Loc.Get("Tip.Revit.DraftCheck"));
            formGrid.Controls.Add(_draftCheck, 0, 14);
            formGrid.SetColumnSpan(_draftCheck, 2);

            // Row 15-16: Description
            var descCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.DescriptionLabel"));
            formGrid.Controls.Add(descCaption, 0, 15);
            formGrid.SetColumnSpan(descCaption, 2);

            _descriptionBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                MinimumSize = new Size(0, 62),
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 2, 0, 0)
            };
            UiTheme.StyleInput(_descriptionBox);
            _descriptionBox.TextChanged += OnDraftInputChanged;
            formGrid.Controls.Add(_descriptionBox, 0, 16);
            formGrid.SetColumnSpan(_descriptionBox, 2);

            tab.Controls.Add(formGrid);
        }

        private void BuildCustomFieldsTab(TabPage tab)
        {
            _customFieldBindings.Clear();
            if (_customFields.Count == 0)
            {
                var emptyLabel = new Label
                {
                    Dock = DockStyle.Fill,
                    Text = Loc.Get("Editor.NoCustomFields"),
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Ink3,
                    TextAlign = ContentAlignment.MiddleCenter,
                    UseMnemonic = false
                };
                tab.Controls.Add(emptyLabel);
                return;
            }

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 1,
                BackColor = UiTheme.Surface,
                Padding = new Padding(2)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            var rowIndex = 0;
            foreach (var field in _customFields)
            {
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var caption = UiTheme.CreateFieldCaption(field.Name + (field.IsRequired ? " *" : string.Empty));
                caption.Margin = new Padding(0, rowIndex == 0 ? 0 : 6, 0, 2);
                table.Controls.Add(caption, 0, rowIndex++);

                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Control editorControl;
                switch (field.FieldType)
                {
                    case CustomFieldType.Dropdown:
                        var combo = new ComboBox
                        {
                            Dock = DockStyle.Top,
                            DropDownStyle = ComboBoxStyle.DropDown,
                            Margin = new Padding(0, 0, 0, 4)
                        };
                        UiTheme.StyleInput(combo);
                        combo.Items.Add(string.Empty);
                        foreach (var opt in CustomFieldDefinition.NormalizeOptions(field.Options))
                        {
                            combo.Items.Add(opt);
                        }
                        combo.TextChanged += OnDraftInputChanged;
                        editorControl = combo;
                        break;

                    case CustomFieldType.Date:
                        var picker = new DateTimePicker
                        {
                            Dock = DockStyle.Top,
                            Format = DateTimePickerFormat.Short,
                            ShowCheckBox = true,
                            Checked = false,
                            Margin = new Padding(0, 0, 0, 4)
                        };
                        picker.ValueChanged += OnDraftInputChanged;
                        editorControl = picker;
                        break;

                    case CustomFieldType.Checkbox:
                        var chk = new CheckBox
                        {
                            Dock = DockStyle.Top,
                            Text = field.Name,
                            Font = UiTheme.BodyFont,
                            ForeColor = UiTheme.Ink,
                            AutoSize = true,
                            Margin = new Padding(0, 2, 0, 6),
                            UseMnemonic = false
                        };
                        chk.CheckedChanged += OnDraftInputChanged;
                        editorControl = chk;
                        break;

                    default:
                        var txt = new TextBox
                        {
                            Dock = DockStyle.Top,
                            Margin = new Padding(0, 0, 0, 4)
                        };
                        UiTheme.StyleInput(txt);
                        txt.TextChanged += OnDraftInputChanged;
                        editorControl = txt;
                        break;
                }

                table.Controls.Add(editorControl, 0, rowIndex++);
                _customFieldBindings.Add(new CustomFieldBinding { Field = field, Control = editorControl });
            }

            tab.Controls.Add(table);
        }

        private DashboardCardPanel BuildSnapshotCard()
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(10)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Surface
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Caption
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Toolbar
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // PictureBox
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Thumb ListBox

            var snapHeader = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.SnapshotHeader"));
            snapHeader.Margin = new Padding(0, 0, 0, 4);

            var toolsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 6)
            };

            _addPhotoButton = new Button { Text = Loc.Get("RevitNew.AddPhotoButton"), UseMnemonic = false };
            UiTheme.StyleActionButton(_addPhotoButton);
            _addPhotoButton.Height = 26;
            _addPhotoButton.Click += (s, e) => AddPhotoFromDisk();
            _toolTip.SetToolTip(_addPhotoButton, Loc.Get("Tip.RevitNew.AddPhoto"));

            _markupButton = new Button { Text = Loc.Get("RevitNew.MarkupButton"), UseMnemonic = false, Enabled = false };
            UiTheme.StyleActionButton(_markupButton);
            _markupButton.Height = 26;
            _markupButton.Click += (s, e) => MarkupSelectedSnapshot();
            _toolTip.SetToolTip(_markupButton, Loc.Get("Tip.RevitNew.Markup"));

            _removePhotoButton = new Button { Text = Loc.Get("Editor.RemoveSnapshot"), UseMnemonic = false, Enabled = false };
            UiTheme.StyleDangerButton(_removePhotoButton);
            _removePhotoButton.Height = 26;
            _removePhotoButton.Click += (s, e) => RemoveSelectedSnapshot();
            _toolTip.SetToolTip(_removePhotoButton, Loc.Get("Tip.RevitNew.RemovePhoto"));

            toolsFlow.Controls.Add(_addPhotoButton);
            toolsFlow.Controls.Add(_markupButton);
            toolsFlow.Controls.Add(_removePhotoButton);

            var previewHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.SurfaceAlt,
                Margin = new Padding(0, 0, 0, 6)
            };
            _snapshotBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            _emptySnapLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Text = Loc.Get("RevitNew.NoSnapshot"),
                ForeColor = UiTheme.Ink3,
                Font = UiTheme.SmallFont,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(12),
                UseMnemonic = false
            };
            previewHost.Controls.Add(_snapshotBox);
            previewHost.Controls.Add(_emptySnapLabel);

            _snapshotStripList = new ListBox
            {
                Dock = DockStyle.Top,
                Height = 52,
                IntegralHeight = false
            };
            UiTheme.StyleInput(_snapshotStripList);
            _snapshotStripList.SelectedIndexChanged += (s, e) => UpdateSelectedSnapshotPreview();

            layout.Controls.Add(snapHeader, 0, 0);
            layout.Controls.Add(toolsFlow, 0, 1);
            layout.Controls.Add(previewHost, 0, 2);
            layout.Controls.Add(_snapshotStripList, 0, 3);
            card.Controls.Add(layout);
            return card;
        }

        private DashboardCardPanel BuildAttachmentsCard(bool isBottomStacked)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(10)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Surface
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Caption
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // ListBox
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Buttons

            var caption = UiTheme.CreateFieldCaption(Loc.Get("Editor.AttachmentsSection"));
            caption.Margin = new Padding(0, 0, 0, 4);

            _attachmentsListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                Margin = new Padding(0, 0, 0, 6)
            };
            UiTheme.StyleInput(_attachmentsListBox);
            _attachmentsListBox.SelectedIndexChanged += (s, e) => UpdateAttachmentButtonsState();
            _attachmentsListBox.DoubleClick += (s, e) => OpenSelectedAttachment();

            var btnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };

            _addAttachButton = new Button { Text = Loc.Get("Editor.AddAttachment"), UseMnemonic = false };
            UiTheme.StyleActionButton(_addAttachButton);
            _addAttachButton.Height = 26;
            _addAttachButton.Click += (s, e) => AddAttachmentFromDisk();
            _toolTip.SetToolTip(_addAttachButton, Loc.Get("Tip.RevitNew.AddAttachment"));

            _openAttachButton = new Button { Text = Loc.Get("RevitNew.OpenAttachButton"), UseMnemonic = false, Enabled = false };
            UiTheme.StyleActionButton(_openAttachButton);
            _openAttachButton.Height = 26;
            _openAttachButton.Click += (s, e) => OpenSelectedAttachment();
            _toolTip.SetToolTip(_openAttachButton, Loc.Get("Tip.RevitNew.OpenAttachment"));

            _removeAttachButton = new Button { Text = Loc.Get("Editor.RemoveSnapshot"), UseMnemonic = false, Enabled = false };
            UiTheme.StyleDangerButton(_removeAttachButton);
            _removeAttachButton.Height = 26;
            _removeAttachButton.Click += (s, e) => RemoveSelectedAttachment();
            _toolTip.SetToolTip(_removeAttachButton, Loc.Get("Tip.RevitNew.RemoveAttachment"));

            btnFlow.Controls.Add(_addAttachButton);
            btnFlow.Controls.Add(_openAttachButton);
            btnFlow.Controls.Add(_removeAttachButton);

            layout.Controls.Add(caption, 0, 0);
            layout.Controls.Add(_attachmentsListBox, 0, 1);
            layout.Controls.Add(btnFlow, 0, 2);
            card.Controls.Add(layout);
            return card;
        }

        private string FormatCustomTabTitle()
        {
            if (_customFields.Count > 0)
            {
                return Loc.Format("RevitNew.TabCustomFieldsCount", _customFields.Count);
            }

            return Loc.Get("RevitNew.TabCustomFieldsOnly");
        }

        private string BuildContextSummaryText()
        {
            if (_editingIssue != null)
            {
                var editParts = new List<string>();
                if (_editingIssue.ElementRefs != null && _editingIssue.ElementRefs.Count > 0)
                {
                    editParts.Add("Elements: " + SpatialMetadataSerializer.FormatCopyableElementIds(_editingIssue.ElementRefs));
                }

                if (_editingIssue.PinMetersX.HasValue && _editingIssue.PinMetersY.HasValue && _editingIssue.PinMetersZ.HasValue)
                {
                    editParts.Add($"3D Pin ({_editingIssue.CoordinateMode}): ({_editingIssue.PinMetersX.Value:0.00}, {_editingIssue.PinMetersY.Value:0.00}, {_editingIssue.PinMetersZ.Value:0.00} m)");
                }

                return editParts.Count > 0 ? string.Join("  ·  ", editParts) : Loc.Get("Revit.SyncNowButton");
            }

            if (_context == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (_context.CaptureModeUsed == HostNewIssueCaptureMode.PickPin)
            {
                parts.Add(Loc.Get("RevitNew.PickedPinNote"));
            }
            else if (_context.CaptureModeUsed == HostNewIssueCaptureMode.DirectForm)
            {
                parts.Add(Loc.Get("RevitNew.DirectFormNote"));
            }

            if (_context.ElementRefs != null && _context.ElementRefs.Count > 0)
            {
                parts.Add("Elements: " + SpatialMetadataSerializer.FormatCopyableElementIds(_context.ElementRefs.ToList()));
            }
            else if (_context.CaptureModeUsed == HostNewIssueCaptureMode.FromSelection)
            {
                parts.Add(Loc.Get("RevitNew.NoSelectionNote"));
            }

            if (_context.PinMetersX.HasValue && _context.PinMetersY.HasValue && _context.PinMetersZ.HasValue)
            {
                parts.Add($"3D Pin ({_context.CoordinateMode}): ({_context.PinMetersX.Value:0.00}, {_context.PinMetersY.Value:0.00}, {_context.PinMetersZ.Value:0.00} m)");
            }

            if (_template != null && !string.IsNullOrWhiteSpace(_template.Name))
            {
                parts.Add($"Template: {_template.Name}");
            }

            return string.Join("  ·  ", parts);
        }

        private void RefreshSubtypeOptions(string issueType, bool preserveExisting)
        {
            if (_subtypeCombo == null)
            {
                return;
            }

            var previousText = _subtypeCombo.Text ?? string.Empty;
            _subtypeCombo.BeginUpdate();
            try
            {
                _subtypeCombo.Items.Clear();
                _subtypeCombo.Items.Add(string.Empty);
                foreach (var sub in IssueTypePresets.GetSubtypes(issueType))
                {
                    _subtypeCombo.Items.Add(sub);
                }

                if (preserveExisting && !string.IsNullOrWhiteSpace(previousText))
                {
                    _subtypeCombo.Text = previousText;
                }
                else
                {
                    _subtypeCombo.SelectedIndex = 0;
                    _subtypeCombo.Text = string.Empty;
                }
            }
            finally
            {
                _subtypeCombo.EndUpdate();
            }
        }

        private void UpdateHeaderStatusPill()
        {
            if (_headerStatusPill == null || _statusCombo == null)
            {
                return;
            }

            var status = _statusCombo.SelectedItem is IssueStatus st ? st : IssueStatus.Open;
            _headerStatusPill.SetPill(
                Loc.Status(status),
                UiTheme.GetStatusForeColor(status),
                UiTheme.GetStatusBackColor(status));
        }

        private void ShowAssigneePicker()
        {
            TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                ref _assigneeMenu,
                _pickAssigneeButton,
                _assigneeBox.Text,
                _knownAssignees,
                (matched, name) => _assigneeBox.Text = name,
                includeClearOption: true,
                syncFolder: _teamSyncFolder);
        }

        private void ShowWatchersPicker()
        {
            TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                ref _watchersMenu,
                _pickWatchersButton,
                () => _watchersBox.Text,
                updated => _watchersBox.Text = updated,
                _knownAssignees,
                _teamSyncFolder);
        }

        private void ApplyTemplateDefaults()
        {
            if (_template == null || _editingIssue != null)
            {
                return;
            }

            _suppressDraftTracking = true;
            try
            {
                if (!string.IsNullOrWhiteSpace(_template.TitlePrefix))
                {
                    _titleBox.Text = _template.TitlePrefix;
                    _titleBox.SelectionStart = _titleBox.Text.Length;
                    _titleBox.SelectionLength = 0;
                }

                if (!string.IsNullOrWhiteSpace(_template.DefaultDescription))
                {
                    _descriptionBox.Text = _template.DefaultDescription;
                }

                _statusCombo.SelectedItem = _template.DefaultStatus;
                _priorityCombo.SelectedItem = _template.DefaultPriority;

                _suppressTypeEvents = true;
                try
                {
                    if (!string.IsNullOrWhiteSpace(_template.IssueType))
                    {
                        _typeCombo.Text = _template.IssueType;
                    }
                    RefreshSubtypeOptions(_typeCombo.Text, preserveExisting: false);
                    if (!string.IsNullOrWhiteSpace(_template.IssueSubtype))
                    {
                        _subtypeCombo.Text = _template.IssueSubtype;
                    }
                }
                finally
                {
                    _suppressTypeEvents = false;
                }

                if (!string.IsNullOrWhiteSpace(_template.DefaultRootCause))
                {
                    _rootCauseCombo.Text = _template.DefaultRootCause;
                }

                if (_template.DefaultDueDaysOffset.HasValue && _template.DefaultDueDaysOffset.Value >= 0)
                {
                    _dueDatePicker.Checked = true;
                    _dueDatePicker.Value = DateTime.Today.AddDays(_template.DefaultDueDaysOffset.Value);
                }

                if (!string.IsNullOrWhiteSpace(_template.DefaultAssignee))
                {
                    _assigneeBox.Text = _template.DefaultAssignee;
                }

                if (!string.IsNullOrWhiteSpace(_template.WatchersDisplay))
                {
                    _watchersBox.Text = _template.WatchersDisplay;
                }

                _draftCheck.Checked = !_template.DefaultIsPublished;
            }
            finally
            {
                _suppressDraftTracking = false;
            }
        }

        private void PopulateForEdit(Issue existingIssue)
        {
            if (existingIssue == null)
            {
                return;
            }

            _suppressDraftTracking = true;
            try
            {
                _titleBox.Text = existingIssue.Title ?? string.Empty;
                _statusCombo.SelectedItem = existingIssue.Status;
                _statusCombo.Enabled = _canChangeStatus;
                _priorityCombo.SelectedItem = existingIssue.Priority;

                _suppressTypeEvents = true;
                try
                {
                    _typeCombo.Text = existingIssue.IssueType ?? string.Empty;
                    RefreshSubtypeOptions(_typeCombo.Text, preserveExisting: false);
                    _subtypeCombo.Text = existingIssue.IssueSubtype ?? string.Empty;
                }
                finally
                {
                    _suppressTypeEvents = false;
                }

                _assigneeBox.Text = existingIssue.Assignee ?? string.Empty;
                _rootCauseCombo.Text = existingIssue.RootCause ?? string.Empty;

                if (existingIssue.StartDate.HasValue)
                {
                    _startDatePicker.Checked = true;
                    _startDatePicker.Value = existingIssue.StartDate.Value;
                }
                else
                {
                    _startDatePicker.Checked = false;
                }

                if (existingIssue.DueDate.HasValue)
                {
                    _dueDatePicker.Checked = true;
                    _dueDatePicker.Value = existingIssue.DueDate.Value;
                }
                else
                {
                    _dueDatePicker.Checked = false;
                }

                _levelBox.Text = existingIssue.Level ?? string.Empty;
                _locationBox.Text = existingIssue.Location ?? string.Empty;
                _watchersBox.Text = existingIssue.WatchersDisplay ?? string.Empty;
                _descriptionBox.Text = existingIssue.Description ?? string.Empty;
                _draftCheck.Checked = !existingIssue.IsPublished;
                _draftCheck.Enabled = _canChangeVisibility;

                foreach (var binding in _customFieldBindings)
                {
                    var raw = existingIssue.GetCustomFieldValue(binding.Field.Id);
                    ApplyCustomFieldBindingValue(binding, raw);
                }
            }
            finally
            {
                _suppressDraftTracking = false;
            }
        }

        private void LoadSnapshotPreview()
        {
            if (_context == null || string.IsNullOrWhiteSpace(_context.SnapshotPngPath) || !File.Exists(_context.SnapshotPngPath))
            {
                RefreshSnapshotStrip();
                return;
            }

            try
            {
                var bytes = File.ReadAllBytes(_context.SnapshotPngPath);
                using (var ms = new MemoryStream(bytes))
                using (var raw = Image.FromStream(ms))
                {
                    _stagedSnapshots.Add(new StagedSnapshotItem("1. Auto 3D Snapshot", new Bitmap(raw)));
                }
            }
            catch
            {
            }

            RefreshSnapshotStrip();
            if (_snapshotStripList != null && _stagedSnapshots.Count > 0)
            {
                _snapshotStripList.SelectedIndex = 0;
            }
        }

        private void RefreshSnapshotStrip()
        {
            if (_snapshotStripList == null)
            {
                return;
            }

            var prevIndex = _snapshotStripList.SelectedIndex;
            _snapshotStripList.BeginUpdate();
            try
            {
                _snapshotStripList.Items.Clear();
                foreach (var item in _stagedSnapshots)
                {
                    _snapshotStripList.Items.Add(item);
                }

                if (_stagedSnapshots.Count > 0)
                {
                    var clamped = Math.Max(0, Math.Min(_stagedSnapshots.Count - 1, prevIndex < 0 ? 0 : prevIndex));
                    _snapshotStripList.SelectedIndex = clamped;
                }
            }
            finally
            {
                _snapshotStripList.EndUpdate();
            }

            UpdateSelectedSnapshotPreview();
        }

        private void UpdateSelectedSnapshotPreview()
        {
            if (_snapshotBox == null || _emptySnapLabel == null || _snapshotStripList == null)
            {
                return;
            }

            var idx = _snapshotStripList.SelectedIndex;
            var hasItem = idx >= 0 && idx < _stagedSnapshots.Count && _stagedSnapshots[idx].Image != null;
            _snapshotBox.Image = hasItem ? _stagedSnapshots[idx].Image : null;
            _snapshotBox.Visible = hasItem;
            _emptySnapLabel.Visible = !hasItem;
            if (_markupButton != null) _markupButton.Enabled = hasItem;
            if (_removePhotoButton != null) _removePhotoButton.Enabled = hasItem;
        }

        private void AddPhotoFromDisk()
        {
            using (var ofd = new OpenFileDialog
            {
                Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
                Title = Loc.Get("RevitNew.AddPhotoButton")
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var bytes = File.ReadAllBytes(ofd.FileName);
                    using (var ms = new MemoryStream(bytes))
                    using (var raw = Image.FromStream(ms))
                    {
                        var label = $"{_stagedSnapshots.Count + 1}. {Path.GetFileName(ofd.FileName)}";
                        _stagedSnapshots.Add(new StagedSnapshotItem(label, new Bitmap(raw)));
                    }

                    RefreshSnapshotStrip();
                    _snapshotStripList.SelectedIndex = _stagedSnapshots.Count - 1;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void MarkupSelectedSnapshot()
        {
            if (_snapshotStripList == null)
            {
                return;
            }

            var idx = _snapshotStripList.SelectedIndex;
            if (idx < 0 || idx >= _stagedSnapshots.Count || _stagedSnapshots[idx].Image == null)
            {
                return;
            }

            using (var drawDlg = new IssueImageDrawingForm(_stagedSnapshots[idx].Image, isEditing: true))
            {
                if (drawDlg.ShowDialog(this) == DialogResult.OK && drawDlg.ResultImage != null)
                {
                    var oldBmp = _stagedSnapshots[idx].Image;
                    _stagedSnapshots[idx].Image = new Bitmap(drawDlg.ResultImage);
                    UpdateSelectedSnapshotPreview();
                    try { oldBmp?.Dispose(); } catch { }
                }
            }
        }

        private void RemoveSelectedSnapshot()
        {
            if (_snapshotStripList == null)
            {
                return;
            }

            var idx = _snapshotStripList.SelectedIndex;
            if (idx < 0 || idx >= _stagedSnapshots.Count)
            {
                return;
            }

            var item = _stagedSnapshots[idx];
            _stagedSnapshots.RemoveAt(idx);
            _snapshotBox.Image = null;
            try { item.Image?.Dispose(); } catch { }
            RefreshSnapshotStrip();
        }

        private void ReloadAttachmentsList()
        {
            if (_attachmentsListBox == null)
            {
                return;
            }

            _attachmentsListBox.BeginUpdate();
            try
            {
                _attachmentsListBox.Items.Clear();
                _existingAttachments.Clear();

                if (_editingIssue != null && _attachmentService != null)
                {
                    foreach (var att in _attachmentService.GetAttachments(_editingIssue.Id))
                    {
                        if (_pendingAttachmentRemovals.Any(r => r.Id == att.Id))
                        {
                            continue;
                        }

                        _existingAttachments.Add(att);
                        _attachmentsListBox.Items.Add(att.OriginalFileName + " (" + att.FormattedSize + ")");
                    }
                }

                foreach (var path in _pendingAttachmentPaths)
                {
                    var info = new FileInfo(path);
                    var sizeText = info.Exists ? IssueAttachment.FormatSize(info.Length) : string.Empty;
                    _attachmentsListBox.Items.Add("+ " + Path.GetFileName(path) + (string.IsNullOrEmpty(sizeText) ? string.Empty : " (" + sizeText + ")"));
                }
            }
            finally
            {
                _attachmentsListBox.EndUpdate();
            }

            UpdateAttachmentButtonsState();
        }

        private void UpdateAttachmentButtonsState()
        {
            if (_attachmentsListBox == null)
            {
                return;
            }

            var hasSelection = _attachmentsListBox.SelectedIndex >= 0
                && _attachmentsListBox.SelectedIndex < _existingAttachments.Count + _pendingAttachmentPaths.Count;
            if (_openAttachButton != null) _openAttachButton.Enabled = hasSelection;
            if (_removeAttachButton != null) _removeAttachButton.Enabled = hasSelection;
        }

        private void AddAttachmentFromDisk()
        {
            using (var ofd = new OpenFileDialog
            {
                Filter = "All Supported Files|*.*",
                Title = Loc.Get("Editor.AddAttachment")
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    IssueAttachmentService.ValidateSourceFile(ofd.FileName);
                    if (!_pendingAttachmentPaths.Any(p => string.Equals(p, ofd.FileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        _pendingAttachmentPaths.Add(ofd.FileName);
                    }

                    ReloadAttachmentsList();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OpenSelectedAttachment()
        {
            if (_attachmentsListBox == null)
            {
                return;
            }

            var idx = _attachmentsListBox.SelectedIndex;
            if (idx < 0)
            {
                return;
            }

            try
            {
                if (idx < _existingAttachments.Count)
                {
                    _attachmentService?.OpenAttachment(_existingAttachments[idx]);
                }
                else
                {
                    var pendingIdx = idx - _existingAttachments.Count;
                    if (pendingIdx >= 0 && pendingIdx < _pendingAttachmentPaths.Count)
                    {
                        var path = _pendingAttachmentPaths[pendingIdx];
                        if (File.Exists(path))
                        {
                            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RemoveSelectedAttachment()
        {
            if (_attachmentsListBox == null)
            {
                return;
            }

            var idx = _attachmentsListBox.SelectedIndex;
            if (idx < 0)
            {
                return;
            }

            if (idx < _existingAttachments.Count)
            {
                _pendingAttachmentRemovals.Add(_existingAttachments[idx]);
            }
            else
            {
                var pendingIdx = idx - _existingAttachments.Count;
                if (pendingIdx >= 0 && pendingIdx < _pendingAttachmentPaths.Count)
                {
                    _pendingAttachmentPaths.RemoveAt(pendingIdx);
                }
            }

            ReloadAttachmentsList();
        }

        // Draft Auto-Save & Recovery
        private void InitializeDraftRecovery()
        {
            if (string.IsNullOrWhiteSpace(_modelKey))
            {
                return;
            }

            var settings = Loc.GetCurrentSettings();
            if (!settings.AutoSaveEditorDraft)
            {
                return;
            }

            _draftAutoSaveTimer = new Timer { Interval = 3000 };
            _draftAutoSaveTimer.Tick += (s, e) =>
            {
                _draftAutoSaveTimer.Stop();
                SaveCurrentDraftSnapshot();
            };

            var loaded = IssueDraftStore.TryLoad(_modelKey, DraftIssueId);
            if (loaded != null && loaded.HasMeaningfulContent())
            {
                _pendingRecoverableDraft = loaded;
                _draftRecoveryLabel.Text = Loc.Format(
                    "Editor.DraftFoundBanner",
                    Loc.FormatLocalDateTime(loaded.SavedAtUtc.ToLocalTime()));
                _draftRecoveryBanner.Visible = true;
            }
        }

        private void OnDraftInputChanged(object sender, EventArgs e)
        {
            ScheduleDraftAutoSave();
        }

        private void ScheduleDraftAutoSave()
        {
            if (_suppressDraftTracking || _draftAutoSaveTimer == null || IsDisposed || Disposing)
            {
                return;
            }

            _draftAutoSaveTimer.Stop();
            _draftAutoSaveTimer.Start();
        }

        private void SaveCurrentDraftSnapshot()
        {
            if (_suppressDraftTracking || string.IsNullOrWhiteSpace(_modelKey))
            {
                return;
            }

            if (!Loc.GetCurrentSettings().AutoSaveEditorDraft)
            {
                return;
            }

            var customMap = new Dictionary<Guid, string>();
            foreach (var binding in _customFieldBindings)
            {
                var val = ReadCustomFieldBindingValue(binding);
                if (!string.IsNullOrWhiteSpace(val))
                {
                    customMap[binding.Field.Id] = val;
                }
            }

            var draft = new IssueEditorDraft
            {
                SavedAtUtc = DateTime.UtcNow,
                IsNewIssue = _editingIssue == null,
                IssueId = DraftIssueId,
                Title = _titleBox.Text ?? string.Empty,
                Description = _descriptionBox.Text ?? string.Empty,
                IssueType = _typeCombo.Text ?? string.Empty,
                IssueSubtype = _subtypeCombo.Text ?? string.Empty,
                Status = _statusCombo.SelectedItem is IssueStatus st ? st : IssueStatus.Open,
                Priority = _priorityCombo.SelectedItem is IssuePriority pri ? pri : IssuePriority.Normal,
                Assignee = _assigneeBox.Text ?? string.Empty,
                RootCause = _rootCauseCombo.Text ?? string.Empty,
                StartDate = _startDatePicker.Checked ? _startDatePicker.Value.Date : (DateTime?)null,
                DueDate = _dueDatePicker.Checked ? _dueDatePicker.Value.Date : (DateTime?)null,
                Level = _levelBox.Text ?? string.Empty,
                Location = _locationBox.Text ?? string.Empty,
                WatchersText = _watchersBox.Text ?? string.Empty,
                SaveAsDraft = _draftCheck.Checked,
                CustomFieldValues = customMap
            };

            if (draft.HasMeaningfulContent())
            {
                IssueDraftStore.Save(_modelKey, DraftIssueId, draft);
                _draftWrittenThisSession = true;
            }
        }

        private void RestorePendingDraft()
        {
            var draft = _pendingRecoverableDraft;
            if (draft == null)
            {
                _draftRecoveryBanner.Visible = false;
                return;
            }

            _suppressDraftTracking = true;
            try
            {
                _titleBox.Text = draft.Title ?? string.Empty;
                _descriptionBox.Text = draft.Description ?? string.Empty;
                if (_statusCombo.Enabled) _statusCombo.SelectedItem = draft.Status;
                _priorityCombo.SelectedItem = draft.Priority;

                _suppressTypeEvents = true;
                try
                {
                    _typeCombo.Text = draft.IssueType ?? string.Empty;
                    RefreshSubtypeOptions(_typeCombo.Text, preserveExisting: false);
                    _subtypeCombo.Text = draft.IssueSubtype ?? string.Empty;
                }
                finally
                {
                    _suppressTypeEvents = false;
                }

                _assigneeBox.Text = draft.Assignee ?? string.Empty;
                _rootCauseCombo.Text = draft.RootCause ?? string.Empty;
                _startDatePicker.Checked = draft.StartDate.HasValue;
                if (draft.StartDate.HasValue) _startDatePicker.Value = draft.StartDate.Value;
                _dueDatePicker.Checked = draft.DueDate.HasValue;
                if (draft.DueDate.HasValue) _dueDatePicker.Value = draft.DueDate.Value;
                _levelBox.Text = draft.Level ?? string.Empty;
                _locationBox.Text = draft.Location ?? string.Empty;
                _watchersBox.Text = draft.WatchersText ?? string.Empty;
                if (_draftCheck.Enabled) _draftCheck.Checked = draft.SaveAsDraft;

                if (draft.CustomFieldValues != null)
                {
                    foreach (var binding in _customFieldBindings)
                    {
                        draft.CustomFieldValues.TryGetValue(binding.Field.Id, out var raw);
                        ApplyCustomFieldBindingValue(binding, raw);
                    }
                }

                UpdateHeaderStatusPill();
            }
            finally
            {
                _suppressDraftTracking = false;
                _pendingRecoverableDraft = null;
                _draftRecoveryBanner.Visible = false;
            }
        }

        private void DiscardPendingDraft()
        {
            _pendingRecoverableDraft = null;
            IssueDraftStore.Delete(_modelKey, DraftIssueId);
            _draftRecoveryBanner.Visible = false;
        }

        private static void ApplyCustomFieldBindingValue(CustomFieldBinding binding, string raw)
        {
            switch (binding.Field.FieldType)
            {
                case CustomFieldType.Dropdown:
                    if (binding.Control is ComboBox combo)
                    {
                        if (!string.IsNullOrEmpty(raw) && !combo.Items.Contains(raw))
                        {
                            combo.Items.Add(raw);
                        }
                        combo.SelectedItem = string.IsNullOrEmpty(raw) ? string.Empty : raw;
                    }
                    break;

                case CustomFieldType.Date:
                    if (binding.Control is DateTimePicker picker)
                    {
                        if (DateTime.TryParseExact(
                            raw ?? string.Empty,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var parsedDate))
                        {
                            picker.Checked = true;
                            picker.Value = parsedDate;
                        }
                        else
                        {
                            picker.Checked = false;
                        }
                    }
                    break;

                case CustomFieldType.Checkbox:
                    if (binding.Control is CheckBox chk)
                    {
                        chk.Checked = string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase);
                    }
                    break;

                default:
                    if (binding.Control is TextBox txt)
                    {
                        txt.Text = raw ?? string.Empty;
                    }
                    break;
            }
        }

        private static string ReadCustomFieldBindingValue(CustomFieldBinding binding)
        {
            switch (binding.Field.FieldType)
            {
                case CustomFieldType.Dropdown:
                    return ((binding.Control as ComboBox)?.Text ?? string.Empty).Trim();

                case CustomFieldType.Date:
                    var picker = binding.Control as DateTimePicker;
                    return picker != null && picker.Checked
                        ? picker.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : string.Empty;

                case CustomFieldType.Checkbox:
                    var chk = binding.Control as CheckBox;
                    return chk != null && chk.Checked ? "true" : "false";

                default:
                    return ((binding.Control as TextBox)?.Text ?? string.Empty).Trim();
            }
        }

        private void CreateButton_Click(object sender, EventArgs e)
        {
            var title = (_titleBox.Text ?? string.Empty).Trim();
            if (title.Length == 0)
            {
                _tabControl.SelectedTab = _generalTab;
                MessageBox.Show(this, Loc.Get("RevitNew.TitleRequired"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _titleBox.Focus();
                return;
            }

            var start = _startDatePicker.Checked ? _startDatePicker.Value.Date : (DateTime?)null;
            var due = _dueDatePicker.Checked ? _dueDatePicker.Value.Date : (DateTime?)null;
            if (start.HasValue && due.HasValue && start.Value > due.Value)
            {
                _tabControl.SelectedTab = _generalTab;
                MessageBox.Show(this, Loc.Get("Editor.DateRangeInvalid"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _startDatePicker.Focus();
                return;
            }

            var customValues = new Dictionary<Guid, string>();
            if (_editingIssue?.CustomFieldValues != null)
            {
                foreach (var pair in _editingIssue.CustomFieldValues)
                {
                    customValues[pair.Key] = pair.Value;
                }
            }

            var missingRequired = new List<string>();
            Control firstInvalidControl = null;
            foreach (var binding in _customFieldBindings)
            {
                var val = ReadCustomFieldBindingValue(binding);
                if (binding.Field.FieldType == CustomFieldType.Number && !string.IsNullOrEmpty(val))
                {
                    if (!double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)
                        && !double.TryParse(val, NumberStyles.Any, CultureInfo.CurrentCulture, out num))
                    {
                        _tabControl.SelectedTab = _customTab;
                        binding.Control.Focus();
                        MessageBox.Show(
                            this,
                            Loc.TextFormat(
                                "Custom field '{0}' must be a valid number.",
                                "ฟิลด์ '{0}' ต้องเป็นตัวเลขที่ถูกต้อง",
                                binding.Field.Name),
                            Loc.Get("Common.AppTitle"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    val = num.ToString("G", CultureInfo.InvariantCulture);
                }

                if (binding.Field.IsRequired && string.IsNullOrWhiteSpace(val))
                {
                    missingRequired.Add(binding.Field.Name);
                    if (firstInvalidControl == null)
                    {
                        firstInvalidControl = binding.Control;
                    }
                }

                if (string.IsNullOrWhiteSpace(val))
                {
                    customValues.Remove(binding.Field.Id);
                }
                else
                {
                    customValues[binding.Field.Id] = val;
                }
            }

            if (missingRequired.Count > 0)
            {
                _tabControl.SelectedTab = _customTab;
                firstInvalidControl?.Focus();
                MessageBox.Show(
                    this,
                    Loc.Format("Editor.RequiredMissing", string.Join(", ", missingRequired)),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            IssueTitle = title;
            IssueDescription = (_descriptionBox.Text ?? string.Empty).Trim();
            Status = _statusCombo.SelectedItem is IssueStatus st ? st : IssueStatus.Open;
            Priority = _priorityCombo.SelectedItem is IssuePriority pri ? pri : IssuePriority.Normal;
            IssueType = (_typeCombo.Text ?? string.Empty).Trim();
            IssueSubtype = (_subtypeCombo.Text ?? string.Empty).Trim();
            Assignee = (_assigneeBox.Text ?? string.Empty).Trim();
            RootCause = (_rootCauseCombo.Text ?? string.Empty).Trim();
            StartDate = start;
            DueDate = due;
            Watchers = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                Issue.ParseWatchersText(_watchersBox?.Text));
            Level = (_levelBox.Text ?? string.Empty).Trim();
            LocationText = (_locationBox.Text ?? string.Empty).Trim();
            CreateAsDraft = _draftCheck.Checked;
            CustomFieldValues = customValues;

            _draftAutoSaveTimer?.Stop();
            IssueDraftStore.Delete(_modelKey, DraftIssueId);
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!e.Cancel)
            {
                _draftAutoSaveTimer?.Stop();
                if (DialogResult != DialogResult.OK && _draftWrittenThisSession)
                {
                    IssueDraftStore.Delete(_modelKey, DraftIssueId);
                }
            }

            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _draftAutoSaveTimer?.Stop(); } catch { }
                try { _draftAutoSaveTimer?.Dispose(); } catch { }
                _draftAutoSaveTimer = null;

                _snapshotBox?.SetImageSafelyNull();
                foreach (var snap in _stagedSnapshots)
                {
                    try { snap.Image?.Dispose(); } catch { }
                }
                _stagedSnapshots.Clear();

                try { _toolTip?.Dispose(); } catch { }
                _toolTip = null;
                try { _assigneeMenu?.Dispose(); } catch { }
                try { _watchersMenu?.Dispose(); } catch { }
            }

            base.Dispose(disposing);
        }
    }

    internal static class PictureBoxExtensions
    {
        public static void SetImageSafelyNull(this PictureBox box)
        {
            if (box != null && !box.IsDisposed)
            {
                box.Image = null;
            }
        }
    }
}
