using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueEditorForm : Form
    {
        private readonly Issue _originalIssue;
        private readonly string _modelKey;
        private readonly bool _isNewIssue;
        private readonly IssueSourceType _sourceType;
        private readonly string _sourceReference;
        private readonly string _viewpointReference;
        private readonly double? _pinX;
        private readonly double? _pinY;
        private readonly double? _pinZ;
        private readonly string _pickedPinElementName;
        private CoordinateSystemMode _coordinateMode = CoordinateSystemMode.Shared;
        private double? _pinMetersX;
        private double? _pinMetersY;
        private double? _pinMetersZ;
        private IssueCameraPose _cameraPose;
        private IReadOnlyList<IssueElementRef> _elementRefs = Array.Empty<IssueElementRef>();
        private readonly IssueTemplate _template;
        private readonly string _teamSyncFolder;
        private readonly IList<string> _knownWatchers;
        private readonly IList<CustomFieldDefinition> _customFields;
        private readonly IssueAttachmentService _attachmentService;
        private readonly TextBox _titleTextBox;
        private readonly CheckBox _saveAsDraftCheckBox;
        private readonly TextBox _descriptionTextBox;
        private readonly ComboBox _typeComboBox;
        private readonly ComboBox _subtypeComboBox;
        private readonly ComboBox _statusComboBox;
        private readonly ComboBox _priorityComboBox;
        private readonly TextBox _assigneeTextBox;
        private readonly Button _pickAssigneeButton;
        private readonly DateTimePicker _startDatePicker;
        private readonly DateTimePicker _dueDatePicker;
        private readonly TextBox _levelTextBox;
        private readonly TextBox _locationTextBox;
        private readonly ComboBox _rootCauseComboBox;
        private readonly TextBox _watchersTextBox;
        private readonly Button _pickWatchersButton;
        private readonly ListBox _imagesListBox;
        private readonly List<CapturedViewEntry> _capturedEntries = new List<CapturedViewEntry>();
        private readonly List<CustomFieldBinding> _customFieldBindings = new List<CustomFieldBinding>();
        private readonly List<string> _pendingAttachmentPaths = new List<string>();
        private readonly List<IssueAttachment> _pendingAttachmentRemovals = new List<IssueAttachment>();
        private readonly List<IssueAttachment> _existingAttachments = new List<IssueAttachment>();
        private TabControl _tabControl;
        private TabPage _generalTab;
        private TabPage _customTab;
        private ListBox _attachmentsListBox;
        private Button _attachFileButton;
        private Button _openAttachmentButton;
        private Button _removeAttachmentButton;
        private IssueStatus _selectedStatus = IssueStatus.Open;
        private IssuePriority _selectedPriority = IssuePriority.Normal;
        private bool _suppressTypeEvents;
        private bool _canChangeStatus = true;
        private bool _canChangeVisibility = true;
        private ContextMenuStrip _assigneePickerMenu;
        private ContextMenuStrip _watchersPickerMenu;
        private Timer _draftAutoSaveTimer;
        private bool _suppressDraftTracking;
        private bool _draftWrittenThisSession;
        private IssueEditorDraft _pendingRecoverableDraft;
        private Panel _draftRecoveryBanner;
        private Label _draftRecoveryLabel;
        private Button _restoreDraftButton;
        private Button _discardDraftButton;

        private Guid? DraftIssueId => _isNewIssue ? (Guid?)null : _originalIssue?.Id;

        internal bool IsDraftBannerVisibleForTest => _draftRecoveryBanner != null && _draftRecoveryBanner.Visible;
        internal TextBox TitleTextBoxForTest => _titleTextBox;
        internal TextBox DescriptionTextBoxForTest => _descriptionTextBox;
        internal ComboBox StatusComboBoxForTest => _statusComboBox;

        internal void FlushDraftSaveForTest()
        {
            SaveCurrentDraftSnapshot();
        }

        internal void TriggerRestoreDraftForTest()
        {
            RestorePendingDraft();
        }

        internal void TriggerDiscardDraftForTest()
        {
            DiscardPendingDraft();
        }

        internal void SetCanChangeStatus(bool canChangeStatus)
        {
            _canChangeStatus = _isNewIssue || canChangeStatus;
            if (_statusComboBox != null)
            {
                _statusComboBox.Enabled = _canChangeStatus;
            }
        }

        internal void SetCanChangeVisibility(bool canChangeVisibility)
        {
            _canChangeVisibility = _isNewIssue || canChangeVisibility;
            if (_saveAsDraftCheckBox != null)
            {
                _saveAsDraftCheckBox.Enabled = _canChangeVisibility;
            }
        }

        public Issue ResultIssue { get; private set; }
        public IReadOnlyList<string> PendingAttachmentPaths => _pendingAttachmentPaths.AsReadOnly();
        public IReadOnlyList<IssueAttachment> PendingAttachmentRemovals => _pendingAttachmentRemovals.AsReadOnly();
        public IList<Bitmap> CapturedSnapshots
        {
            get { return _capturedEntries.ConvertAll(entry => entry.Snapshot).AsReadOnly(); }
        }

        internal Viewpoint CapturedViewpoint
        {
            get
            {
                for (var index = _capturedEntries.Count - 1; index >= 0; index--)
                {
                    if (_capturedEntries[index].Viewpoint != null)
                    {
                        return _capturedEntries[index].Viewpoint;
                    }
                }

                return null;
            }
        }

        internal void SetInitialSpatialMetadata(
            CoordinateSystemMode coordinateMode,
            double? pinMetersX,
            double? pinMetersY,
            double? pinMetersZ,
            IssueCameraPose cameraPose,
            IEnumerable<IssueElementRef> elementRefs)
        {
            _coordinateMode = Enum.IsDefined(typeof(CoordinateSystemMode), coordinateMode)
                ? coordinateMode
                : CoordinateSystemMode.Shared;
            if (pinMetersX.HasValue && pinMetersY.HasValue && pinMetersZ.HasValue)
            {
                _pinMetersX = pinMetersX;
                _pinMetersY = pinMetersY;
                _pinMetersZ = pinMetersZ;
            }

            if (cameraPose != null && cameraPose.IsValid())
            {
                _cameraPose = cameraPose.Clone();
            }

            var normalized = SpatialMetadataSerializer.NormalizeElementRefs(elementRefs);
            if (normalized.Count > 0)
            {
                _elementRefs = normalized;
            }
        }

        public IssueEditorForm(Issue issue = null)
            : this(issue, issue == null, null)
        {
        }

        internal IssueEditorForm(
            Issue issue,
            bool isNewIssue,
            string modelKey,
            IssueTemplate template,
            IEnumerable<string> knownWatchers)
            : this(issue, isNewIssue, modelKey, null, null, null, null, null, null, template, knownWatchers, null, null)
        {
        }

        internal IssueEditorForm(
            Issue issue,
            bool isNewIssue,
            string modelKey,
            IssueTemplate template = null,
            IEnumerable<string> knownWatchers = null,
            IList<CustomFieldDefinition> customFields = null,
            IssueAttachmentService attachmentService = null,
            string teamSyncFolder = null)
            : this(issue, isNewIssue, modelKey, null, null, null, null, null, null, template, knownWatchers, customFields, attachmentService, teamSyncFolder)
        {
        }

        internal IssueEditorForm(
            Issue issue,
            bool isNewIssue,
            string modelKey,
            Bitmap initialSnapshot,
            Viewpoint initialViewpoint,
            double? initialPinX,
            double? initialPinY,
            double? initialPinZ,
            string pickedPinElementName,
            IssueTemplate template,
            IEnumerable<string> knownWatchers)
            : this(issue, isNewIssue, modelKey, initialSnapshot, initialViewpoint, initialPinX, initialPinY, initialPinZ, pickedPinElementName, template, knownWatchers, null, null, null)
        {
        }

        internal IssueEditorForm(
            Issue issue,
            bool isNewIssue,
            string modelKey,
            Bitmap initialSnapshot,
            Viewpoint initialViewpoint,
            double? initialPinX,
            double? initialPinY,
            double? initialPinZ,
            string pickedPinElementName,
            IssueTemplate template = null,
            IEnumerable<string> knownWatchers = null,
            IList<CustomFieldDefinition> customFields = null,
            IssueAttachmentService attachmentService = null,
            string teamSyncFolder = null)
        {
            if (!isNewIssue && issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            _originalIssue = isNewIssue ? null : issue;
            _modelKey = modelKey;
            _isNewIssue = isNewIssue;
            _template = template;
            _teamSyncFolder = teamSyncFolder;
            _knownWatchers = Issue.NormalizeWatchers(knownWatchers)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _customFields = customFields != null
                ? customFields
                    .Where(field => field != null && field.IsActive)
                    .OrderBy(field => field.DisplayOrder)
                    .ThenBy(field => field.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(field => field.Clone())
                    .ToList()
                : new List<CustomFieldDefinition>();
            _attachmentService = attachmentService;
            _sourceType = issue == null
                ? IssueSourceType.Manual
                : issue.SourceType;
            _sourceReference = issue == null
                ? string.Empty
                : issue.SourceReference;
            _viewpointReference = issue == null
                ? string.Empty
                : issue.ViewpointReference;
            _pinX = initialPinX ?? issue?.PinX;
            _pinY = initialPinY ?? issue?.PinY;
            _pinZ = initialPinZ ?? issue?.PinZ;
            _pickedPinElementName = pickedPinElementName;
            _coordinateMode = issue?.CoordinateMode ?? CoordinateSystemMode.Shared;
            _pinMetersX = issue?.PinMetersX;
            _pinMetersY = issue?.PinMetersY;
            _pinMetersZ = issue?.PinMetersZ;
            _cameraPose = issue?.CameraPose?.Clone();
            _elementRefs = SpatialMetadataSerializer.NormalizeElementRefs(issue?.ElementRefs);
            _titleTextBox = new TextBox();
            _saveAsDraftCheckBox = new CheckBox
            {
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                Margin = new Padding(8, 0, 0, 1),
                Text = Loc.Get("Editor.SaveAsDraft"),
                UseMnemonic = false
            };
            _descriptionTextBox = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical
            };
            _typeComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _typeComboBox.Items.Add(string.Empty);
            foreach (var presetType in IssueTypePresets.AllTypes)
            {
                _typeComboBox.Items.Add(Loc.IssueTypeLabel(presetType));
            }
            _subtypeComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _typeComboBox.TextChanged += (sender, args) =>
            {
                if (!_suppressTypeEvents)
                {
                    RefreshSubtypeItems(_typeComboBox.Text, _subtypeComboBox.Text);
                }
            };
            _statusComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssueStatus)),
                FormattingEnabled = true
            };
            _statusComboBox.Format += (sender, args) =>
            {
                if (args.ListItem is IssueStatus status)
                {
                    args.Value = IssueStatusDisplay.GetDisplayName(status);
                }
            };
            _priorityComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssuePriority)),
                FormattingEnabled = true
            };
            _priorityComboBox.Format += (sender, args) =>
            {
                if (args.ListItem is IssuePriority priority)
                {
                    args.Value = Loc.Priority(priority);
                }
            };
            _assigneeTextBox = new TextBox();
            _pickAssigneeButton = new Button
            {
                AutoSize = true,
                Text = Loc.Get("Editor.WatchersPick")
            };
            UiTheme.StyleActionButton(_pickAssigneeButton);
            _pickAssigneeButton.Click += PickAssigneeButton_Click;
            _levelTextBox = new TextBox();
            _locationTextBox = new TextBox();
            _rootCauseComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _rootCauseComboBox.Items.Add(string.Empty);
            foreach (var preset in IssueRootCausePresets.All)
            {
                _rootCauseComboBox.Items.Add(Loc.RootCausePresetLabel(preset));
            }
            _startDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false
            };
            _dueDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false
            };
            _watchersTextBox = new TextBox();
            _pickWatchersButton = new Button
            {
                AutoSize = true,
                Text = Loc.Get("Editor.WatchersPick")
            };
            UiTheme.StyleActionButton(_pickWatchersButton);
            _pickWatchersButton.Click += PickWatchersButton_Click;
            _imagesListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false
            };

            Text = isNewIssue
                ? (_sourceType == IssueSourceType.Clash
                    ? Loc.Text("New Issue from Clash", "สร้างประเด็นจาก Clash")
                    : Loc.Get("Editor.TitleNew"))
                : Loc.Get("Editor.TitleEdit");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(740, 825);
            UiTheme.ApplyForm(this);

            BuildLayout();
            _suppressDraftTracking = true;
            try
            {
                LoadIssue(issue);
                if (initialSnapshot != null || initialViewpoint != null)
                {
                    _capturedEntries.Add(new CapturedViewEntry(initialSnapshot, initialViewpoint));
                    _imagesListBox.Items.Add(
                        Loc.Text("Picked pin view - ", "มุมมองจุดปักหมุด - ")
                            + Loc.FormatLocalDateTime(DateTime.Now));
                }
            }
            finally
            {
                _suppressDraftTracking = false;
            }

            InitializeDraftAutoSaveTracking();
            TryLoadRecoverableDraft();
        }

        private void BuildLayout()
        {
            var saveButton = new Button { Text = Loc.Get("Common.Save") };
            UiTheme.StylePrimaryButton(saveButton);
            saveButton.Click += SaveButton_Click;

            var cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(cancelButton);

            _tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6),
                Font = UiTheme.BodyFont
            };

            _generalTab = new TabPage(Loc.Get("Editor.TabGeneral"))
            {
                BackColor = UiTheme.Canvas,
                UseVisualStyleBackColor = false
            };
            var generalBody = CreateBodyPanel();
            generalBody.Dock = DockStyle.Fill;
            _generalTab.Controls.Add(generalBody);

            _customTab = new TabPage(Loc.Get("Editor.TabCustomFields"))
            {
                BackColor = UiTheme.Canvas,
                UseVisualStyleBackColor = false,
                Padding = new Padding(14, 10, 14, 10)
            };
            _customTab.Controls.Add(CreateCustomAndAttachmentsPanel());

            _tabControl.TabPages.Add(_generalTab);
            _tabControl.TabPages.Add(_customTab);

            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 4
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.Controls.Add(CreateHeaderBar(), 0, 0);
            root.Controls.Add(CreateDraftRecoveryBanner(), 0, 1);
            root.Controls.Add(_tabControl, 0, 2);
            root.Controls.Add(CreateFooterBar(saveButton, cancelButton), 0, 3);

            Controls.Add(root);
            AcceptButton = saveButton;
            CancelButton = cancelButton;
        }

        private Control CreateDraftRecoveryBanner()
        {
            _draftRecoveryBanner = new Panel
            {
                BackColor = UiTheme.WarnSoft,
                Dock = DockStyle.Top,
                Height = 36,
                Margin = new Padding(0),
                Padding = new Padding(14, 4, 14, 4),
                Visible = false
            };
            _draftRecoveryBanner.Paint += (sender, args) =>
            {
                using (var pen = new Pen(System.Drawing.Color.FromArgb(0xF5, 0x9E, 0x0B)))
                {
                    args.Graphics.DrawLine(
                        pen,
                        0,
                        _draftRecoveryBanner.ClientSize.Height - 1,
                        _draftRecoveryBanner.ClientSize.Width,
                        _draftRecoveryBanner.ClientSize.Height - 1);
                }
            };

            var bannerLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.WarnSoft,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _draftRecoveryLabel = new Label
            {
                AutoEllipsis = true,
                BackColor = UiTheme.WarnSoft,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.WarnSoft,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 1, 0, 1),
                WrapContents = false
            };

            _discardDraftButton = new Button
            {
                AutoSize = true,
                Height = 24,
                MinimumSize = new Size(64, 24),
                Margin = new Padding(0, 1, 0, 1),
                Text = Loc.Get("Editor.DiscardDraftButton"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_discardDraftButton);
            _discardDraftButton.Click += (sender, args) => DiscardPendingDraft();

            _restoreDraftButton = new Button
            {
                AutoSize = true,
                Height = 24,
                MinimumSize = new Size(88, 24),
                Margin = new Padding(0, 1, 6, 1),
                Text = Loc.Get("Editor.RestoreDraftButton"),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_restoreDraftButton);
            _restoreDraftButton.Click += (sender, args) => RestorePendingDraft();

            actions.Controls.Add(_discardDraftButton);
            actions.Controls.Add(_restoreDraftButton);

            bannerLayout.Controls.Add(_draftRecoveryLabel, 0, 0);
            bannerLayout.Controls.Add(actions, 1, 0);
            _draftRecoveryBanner.Controls.Add(bannerLayout);
            return _draftRecoveryBanner;
        }

        private Control CreateCustomAndAttachmentsPanel()
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42F));

            // Section 1: Custom Fields
            var cfSection = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, 10)
            };
            cfSection.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            cfSection.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var cfCaption = UiTheme.CreateFieldCaption(Loc.Get("Editor.CustomFieldsSection"));
            cfCaption.Height = 20;
            cfSection.Controls.Add(cfCaption, 0, 0);

            var cfScroll = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                AutoScroll = true,
                Padding = new Padding(12)
            };

            _customFieldBindings.Clear();
            if (_customFields.Count == 0)
            {
                cfScroll.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = UiTheme.Ink3,
                    Font = UiTheme.BodyFont,
                    Text = Loc.Get("Editor.NoCustomFields"),
                    UseMnemonic = false
                });
            }
            else
            {
                var grid = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    ColumnCount = 2,
                    BackColor = UiTheme.Surface,
                    Padding = new Padding(0, 0, 8, 4)
                };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 195F));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

                for (var index = 0; index < _customFields.Count; index++)
                {
                    var field = _customFields[index];
                    grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

                    var label = new Label
                    {
                        Dock = DockStyle.Fill,
                        Font = field.IsRequired ? UiTheme.SmallBoldFont : UiTheme.SmallFont,
                        ForeColor = field.IsRequired ? UiTheme.Ink : UiTheme.Ink2,
                        Text = field.Name + (field.IsRequired ? " *" : string.Empty),
                        TextAlign = ContentAlignment.MiddleLeft,
                        AutoEllipsis = true,
                        UseMnemonic = false,
                        Padding = new Padding(0, 0, 8, 0)
                    };
                    var inputControl = CreateCustomFieldInputControl(field);
                    _customFieldBindings.Add(new CustomFieldBinding(field, inputControl));

                    grid.Controls.Add(label, 0, index);
                    grid.Controls.Add(inputControl, 1, index);
                }

                cfScroll.Controls.Add(grid);
            }

            cfSection.Controls.Add(cfScroll, 0, 1);
            layout.Controls.Add(cfSection, 0, 0);

            // Section 2: Reference Attachments
            var attSection = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3,
                Margin = new Padding(0)
            };
            attSection.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            attSection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            attSection.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var attCaption = UiTheme.CreateFieldCaption(Loc.Get("Editor.AttachmentsSection"));
            attCaption.Height = 20;
            attSection.Controls.Add(attCaption, 0, 0);

            _attachFileButton = new Button
            {
                Text = Loc.Get("Editor.AddAttachment"),
                AutoSize = true,
                Height = 28
            };
            _attachFileButton.Click += AttachFileButton_Click;

            _openAttachmentButton = new Button
            {
                Text = Loc.Get("Attachments.OpenFile"),
                AutoSize = true,
                Height = 28,
                Enabled = false
            };
            _openAttachmentButton.Click += (s, e) => OpenSelectedEditorAttachment();

            _removeAttachmentButton = new Button
            {
                Text = Loc.Get("Attachments.RemoveFile"),
                AutoSize = true,
                Height = 28,
                Enabled = false
            };
            _removeAttachmentButton.Click += RemoveAttachmentButton_Click;

            UiTheme.StyleActionButton(_attachFileButton);
            UiTheme.StyleActionButton(_openAttachmentButton);
            UiTheme.StyleDangerButton(_removeAttachmentButton);

            var attToolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 4, 0, 6)
            };
            attToolbar.Controls.Add(_attachFileButton);
            attToolbar.Controls.Add(_openAttachmentButton);
            attToolbar.Controls.Add(_removeAttachmentButton);
            attSection.Controls.Add(attToolbar, 0, 1);

            _attachmentsListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.BodyFont
            };
            _attachmentsListBox.SelectedIndexChanged += (s, e) => UpdateEditorAttachmentButtons();
            _attachmentsListBox.DoubleClick += (s, e) => OpenSelectedEditorAttachment();
            attSection.Controls.Add(_attachmentsListBox, 0, 2);

            layout.Controls.Add(attSection, 0, 1);
            return layout;
        }

        private Control CreateCustomFieldInputControl(CustomFieldDefinition field)
        {
            switch (field.FieldType)
            {
                case CustomFieldType.Dropdown:
                    var combo = new ComboBox
                    {
                        Dock = DockStyle.Fill,
                        DropDownStyle = ComboBoxStyle.DropDownList,
                        Margin = new Padding(0, 5, 0, 5)
                    };
                    combo.Items.Add(string.Empty);
                    if (field.Options != null)
                    {
                        foreach (var opt in field.Options)
                        {
                            combo.Items.Add(opt);
                        }
                    }
                    combo.SelectedIndex = 0;
                    UiTheme.StyleInput(combo);
                    combo.SelectedIndexChanged += (s, e) => UpdateCustomTabTitle();
                    return combo;

                case CustomFieldType.Date:
                    var picker = new DateTimePicker
                    {
                        Dock = DockStyle.Fill,
                        Format = DateTimePickerFormat.Short,
                        ShowCheckBox = true,
                        Checked = false,
                        Margin = new Padding(0, 6, 0, 6)
                    };
                    picker.ValueChanged += (s, e) => UpdateCustomTabTitle();
                    return picker;

                case CustomFieldType.Checkbox:
                    var check = new CheckBox
                    {
                        Dock = DockStyle.Fill,
                        AutoSize = true,
                        Text = Loc.Text("Yes", "ใช่"),
                        UseMnemonic = false,
                        Margin = new Padding(0, 6, 0, 6)
                    };
                    check.CheckedChanged += (s, e) => UpdateCustomTabTitle();
                    return check;

                case CustomFieldType.Number:
                case CustomFieldType.Text:
                default:
                    var textBox = new TextBox
                    {
                        Dock = DockStyle.Fill,
                        Margin = new Padding(0, 5, 0, 5)
                    };
                    UiTheme.StyleInput(textBox);
                    textBox.TextChanged += (s, e) => UpdateCustomTabTitle();
                    return textBox;
            }
        }

        private Control CreateHeaderBar()
        {
            var header = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 6, 16, 6)
            };
            header.Paint += (sender, args) => UiTheme.DrawBottomBorder(
                args.Graphics,
                header.ClientSize);

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));

            layout.Controls.Add(
                new Label
                {
                    AutoEllipsis = true,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.TitleFont,
                    ForeColor = UiTheme.Ink,
                    Text = _isNewIssue
                        ? (_sourceType == IssueSourceType.Clash
                            ? Loc.Text("New issue from clash", "สร้างประเด็นใหม่จาก Clash")
                            : Loc.Get("Editor.TitleNew"))
                        : Loc.Get("Editor.TitleEdit"),
                    TextAlign = ContentAlignment.MiddleLeft
                },
                0,
                0);

            layout.Controls.Add(
                new Label
                {
                    AutoEllipsis = true,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Ink3,
                    Text = GetHeaderSubtitle(),
                    TextAlign = ContentAlignment.MiddleLeft
                },
                0,
                1);

            header.Controls.Add(layout);
            return header;
        }

        private string GetHeaderSubtitle()
        {
            if (_isNewIssue)
            {
                if (_sourceType != IssueSourceType.Clash
                    && _pinX.HasValue
                    && _pinY.HasValue
                    && _pinZ.HasValue)
                {
                    string elementSuffix = string.IsNullOrWhiteSpace(_pickedPinElementName)
                        ? string.Empty
                        : " · " + _pickedPinElementName;
                    return Loc.TextFormat(
                        "3D Pin: ({0:F2}, {1:F2}, {2:F2}){3}",
                        "ตำแหน่งหมุด 3D: ({0:F2}, {1:F2}, {2:F2}){3}",
                        _pinX.Value,
                        _pinY.Value,
                        _pinZ.Value,
                        elementSuffix);
                }

                return _sourceType == IssueSourceType.Clash
                    ? Loc.Text("Review the details pulled from the clash result, then save.", "ตรวจสอบรายละเอียดที่ดึงมาจากผล Clash แล้วกดบันทึก")
                    : Loc.Text("Describe the issue, then set status and priority.", "ระบุรายละเอียดประเด็น พร้อมกำหนดสถานะและความสำคัญ");
            }

            var displayId = _originalIssue == null
                ? string.Empty
                : _originalIssue.DisplayId;
            var subtitle = Loc.Get("Detail.Source") + ": " + Loc.Source(_sourceType);
            return string.IsNullOrEmpty(displayId)
                ? subtitle
                : displayId + " · " + subtitle;
        }

        private Control CreateBodyPanel()
        {
            var body = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 10, 16, 6),
                RowCount = 9
            };
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            body.Controls.Add(CreateTitleAndDraftBlock(), 0, 0);
            body.Controls.Add(
                CreateFieldBlock(Loc.Get("Editor.FieldDescription"), _descriptionTextBox, new Padding(0, 2, 0, 2)),
                0,
                1);
            body.Controls.Add(
                CreateFieldRow(
                    CreateFieldBlock(Loc.Get("Editor.FieldType"), _typeComboBox, new Padding(0, 2, 8, 2)),
                    CreateFieldBlock(Loc.Get("Editor.FieldSubtype"), _subtypeComboBox, new Padding(8, 2, 0, 2))),
                0,
                2);
            body.Controls.Add(
                CreateFieldRow(
                    CreateFieldBlock(Loc.Get("Editor.FieldStatus"), _statusComboBox, new Padding(0, 2, 8, 2)),
                    CreateFieldBlock(Loc.Get("Editor.FieldPriority"), _priorityComboBox, new Padding(8, 2, 0, 2))),
                0,
                3);
            body.Controls.Add(
                CreateFieldRow(
                    CreateAssigneeBlock(),
                    CreateFieldBlock(Loc.Get("Editor.FieldRootCause"), _rootCauseComboBox, new Padding(8, 2, 0, 2))),
                0,
                4);
            body.Controls.Add(
                CreateFieldRow(
                    CreateFieldBlock(Loc.Get("Editor.FieldStartDate"), _startDatePicker, new Padding(0, 2, 8, 2)),
                    CreateFieldBlock(Loc.Get("Editor.FieldDueDate"), _dueDatePicker, new Padding(8, 2, 0, 2))),
                0,
                5);
            body.Controls.Add(
                CreateFieldRow(
                    CreateFieldBlock(Loc.Get("Editor.FieldLevel"), _levelTextBox, new Padding(0, 2, 8, 2)),
                    CreateFieldBlock(Loc.Get("Editor.FieldLocation"), _locationTextBox, new Padding(8, 2, 0, 2))),
                0,
                6);
            body.Controls.Add(CreateWatchersBlock(), 0, 7);
            body.Controls.Add(CreateViewsBlock(), 0, 8);
            return body;
        }

        private Control CreateTitleAndDraftBlock()
        {
            UiTheme.StyleInput(_titleTextBox);
            _titleTextBox.Dock = DockStyle.Fill;
            _titleTextBox.Margin = new Padding(0, 2, 0, 0);

            var block = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 2),
                RowCount = 2
            };
            block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            block.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            block.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            block.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldTitle")), 0, 0);
            block.Controls.Add(_saveAsDraftCheckBox, 1, 0);
            block.Controls.Add(_titleTextBox, 0, 1);
            block.SetColumnSpan(_titleTextBox, 2);
            return block;
        }

        private Control CreateWatchersBlock()
        {
            UiTheme.StyleInput(_watchersTextBox);
            _watchersTextBox.Dock = DockStyle.Fill;
            _watchersTextBox.Margin = new Padding(0, 2, 6, 0);

            var inputRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            inputRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _pickWatchersButton.Margin = new Padding(0, 1, 0, 0);
            inputRow.Controls.Add(_watchersTextBox, 0, 0);
            inputRow.Controls.Add(_pickWatchersButton, 1, 0);

            var block = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 2),
                RowCount = 2
            };
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            block.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldWatchers")), 0, 0);
            block.Controls.Add(inputRow, 0, 1);
            return block;
        }

        private void RefreshSubtypeItems(string typeInput, string keepSubtypeText)
        {
            var canonicalType = Loc.IssueTypeCanonicalFromInput(typeInput);
            _subtypeComboBox.Items.Clear();
            _subtypeComboBox.Items.Add(string.Empty);
            foreach (var subtype in IssueTypePresets.GetSubtypes(canonicalType))
            {
                _subtypeComboBox.Items.Add(Loc.IssueSubtypeLabel(subtype));
            }

            _subtypeComboBox.Text = keepSubtypeText ?? string.Empty;
        }

        private Control CreateAssigneeBlock()
        {
            UiTheme.StyleInput(_assigneeTextBox);
            _assigneeTextBox.Dock = DockStyle.Fill;
            _assigneeTextBox.Margin = new Padding(0, 2, 6, 0);

            var inputRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            inputRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _pickAssigneeButton.Margin = new Padding(0, 1, 0, 0);
            inputRow.Controls.Add(_assigneeTextBox, 0, 0);
            inputRow.Controls.Add(_pickAssigneeButton, 1, 0);

            var block = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 8, 2),
                RowCount = 2
            };
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            block.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.FieldAssignee")), 0, 0);
            block.Controls.Add(inputRow, 0, 1);
            return block;
        }

        private void PickAssigneeButton_Click(object sender, EventArgs e)
        {
            TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                ref _assigneePickerMenu,
                _pickAssigneeButton,
                _assigneeTextBox.Text,
                _knownWatchers,
                (matched, name) => _assigneeTextBox.Text = name,
                includeClearOption: false,
                syncFolder: _teamSyncFolder);
        }

        private void PickWatchersButton_Click(object sender, EventArgs e)
        {
            TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                ref _watchersPickerMenu,
                _pickWatchersButton,
                () => _watchersTextBox.Text,
                updated => _watchersTextBox.Text = updated,
                _knownWatchers,
                _teamSyncFolder);
        }

        private static Control CreateFieldRow(Control left, Control right)
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.Controls.Add(left, 0, 0);
            row.Controls.Add(right, 1, 0);
            return row;
        }

        private static Control CreateFieldBlock(
            string caption,
            Control control,
            Padding margin)
        {
            UiTheme.StyleInput(control);
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(0, 2, 0, 0);

            var block = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = margin,
                RowCount = 2
            };
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            block.Controls.Add(UiTheme.CreateFieldCaption(caption), 0, 0);
            block.Controls.Add(control, 0, 1);
            return block;
        }

        private Control CreateViewsBlock()
        {
            var block = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 0, 0),
                RowCount = 3
            };
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            block.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Editor.SnapshotsSection")), 0, 0);
            block.Controls.Add(CreateImagesControl(), 0, 1);
            block.Controls.Add(
                UiTheme.CreateHintLabel(
                    Loc.Text(
                        "Captured pictures and the latest viewpoint are saved to this issue when you save.",
                        "ภาพที่จับไว้และมุมมองล่าสุดจะถูกบันทึกกับประเด็นนี้เมื่อกดบันทึก")),
                0,
                2);
            return block;
        }

        private Control CreateImagesControl()
        {
            UiTheme.StyleInput(_imagesListBox);
            _imagesListBox.Dock = DockStyle.Fill;
            _imagesListBox.Margin = new Padding(0, 2, 8, 0);

            var container = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            container.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            container.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            container.Controls.Add(_imagesListBox, 0, 0);

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.TopDown,
                Margin = new Padding(0),
                Padding = new Padding(0),
                WrapContents = false
            };
            var addButton = new Button { Text = Loc.Get("Editor.CaptureSnapshot") };
            UiTheme.StyleActionButton(addButton);
            var removeButton = new Button { Text = Loc.Get("Editor.RemoveSnapshot") };
            UiTheme.StyleDangerButton(removeButton);
            removeButton.Margin = new Padding(0, 4, 0, 0);
            addButton.Click += CaptureViewButton_Click;
            removeButton.Click += RemoveImageButton_Click;
            actions.Controls.Add(addButton);
            actions.Controls.Add(removeButton);
            container.Controls.Add(actions, 1, 0);
            return container;
        }

        private static Control CreateFooterBar(Button saveButton, Button cancelButton)
        {
            var footer = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 8, 16, 8)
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

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.Controls.Add(
                UiTheme.CreateHintLabel(Loc.Text("Title, status and priority are required.", "กรุณาระบุหัวข้อ สถานะ และความสำคัญ")),
                0,
                0);

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0),
                WrapContents = false
            };
            buttons.Anchor = AnchorStyles.Right;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(saveButton);
            layout.Controls.Add(buttons, 1, 0);

            footer.Controls.Add(layout);
            return footer;
        }

        private void CaptureViewButton_Click(object sender, EventArgs e)
        {
            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (document.ActiveView == null)
            {
                MessageBox.Show(
                    this,
                    Loc.Text("Navisworks does not have an active view.", "Navisworks ยังไม่มีมุมมองที่เปิดใช้งานอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Bitmap copiedSnapshot = null;
                Viewpoint capturedViewpoint = null;
                try
                {
                    using (var snapshot = document.ActiveView.GenerateImage(
                        ImageGenerationStyle.ScenePlusOverlay,
                        1280,
                        720,
                        true))
                    {
                        if (snapshot == null)
                        {
                            throw new InvalidOperationException(
                                Loc.Text("Navisworks did not return an image for the current view.", "Navisworks ไม่ได้ส่งคืนรูปภาพของมุมมองปัจจุบัน"));
                        }

                        copiedSnapshot = new Bitmap(snapshot);
                    }

                    capturedViewpoint = document.ActiveView.CreateViewpointCopy();
                    _capturedEntries.Add(new CapturedViewEntry(copiedSnapshot, capturedViewpoint));
                    _imagesListBox.Items.Add(
                        (capturedViewpoint != null
                            ? Loc.Text("Current view + viewpoint - ", "มุมมองปัจจุบัน + Viewpoint - ")
                            : Loc.Text("Current view - ", "มุมมองปัจจุบัน - "))
                            + Loc.FormatLocalDateTime(DateTime.Now));
                }
                catch
                {
                    copiedSnapshot?.Dispose();
                    capturedViewpoint?.Dispose();
                    throw;
                }
            }
            catch (Exception exception) when (IsCaptureOperationError(exception))
            {
                MessageBox.Show(
                    this,
                    Loc.Text("The current view could not be captured.", "ไม่สามารถจับภาพมุมมองปัจจุบันได้")
                        + Environment.NewLine
                        + exception.Message,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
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
                    Loc.Text("Please open and save a Navisworks document before capturing a view.", "กรุณาเปิดและบันทึกไฟล์ Navisworks ก่อนจับภาพมุมมอง"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            if (string.IsNullOrWhiteSpace(_modelKey)
                || !string.Equals(
                    document.FileName,
                    _modelKey,
                    StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    this,
                    Loc.Text("The active Navisworks document does not match the model linked to this issue list.", "เอกสาร Navisworks ที่เปิดอยู่ไม่ตรงกับโมเดลที่เชื่อมกับรายการประเด็นนี้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            return document;
        }

        private static bool IsCaptureOperationError(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is NotSupportedException
                || exception is CanceledOperationException
                || exception is ExternalException
                || exception is OutOfMemoryException;
        }

        private void RemoveImageButton_Click(object sender, EventArgs e)
        {
            var selectedIndex = _imagesListBox.SelectedIndex;
            if (selectedIndex < 0)
            {
                return;
            }

            _imagesListBox.Items.RemoveAt(selectedIndex);
            _capturedEntries[selectedIndex].Dispose();
            _capturedEntries.RemoveAt(selectedIndex);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_draftAutoSaveTimer != null)
                {
                    try
                    {
                        _draftAutoSaveTimer.Stop();
                        _draftAutoSaveTimer.Dispose();
                    }
                    catch
                    {
                    }

                    _draftAutoSaveTimer = null;
                }

                foreach (var entry in _capturedEntries)
                {
                    entry.Dispose();
                }

                _capturedEntries.Clear();
                _assigneePickerMenu?.Dispose();
                _assigneePickerMenu = null;
                _watchersPickerMenu?.Dispose();
                _watchersPickerMenu = null;
            }

            base.Dispose(disposing);
        }

        private sealed class CapturedViewEntry : IDisposable
        {
            public CapturedViewEntry(Bitmap snapshot, Viewpoint viewpoint)
            {
                Snapshot = snapshot;
                Viewpoint = viewpoint;
            }

            public Bitmap Snapshot { get; }
            public Viewpoint Viewpoint { get; }

            public void Dispose()
            {
                Snapshot?.Dispose();
                Viewpoint?.Dispose();
            }
        }

        private void LoadIssue(Issue issue)
        {
            if (issue == null)
            {
                if (_template != null)
                {
                    _titleTextBox.Text = _template.TitlePrefix ?? string.Empty;
                    _descriptionTextBox.Text = _template.DefaultDescription ?? string.Empty;
                    _selectedStatus = _template.DefaultStatus;
                    _selectedPriority = _template.DefaultPriority;
                    _assigneeTextBox.Text = _template.DefaultAssignee ?? string.Empty;
                    _rootCauseComboBox.Text = Loc.RootCausePresetLabel(_template.DefaultRootCause ?? string.Empty);
                    _suppressTypeEvents = true;
                    try
                    {
                        _typeComboBox.Text = Loc.IssueTypeLabel(_template.IssueType ?? string.Empty);
                        RefreshSubtypeItems(
                            _typeComboBox.Text,
                            Loc.IssueSubtypeLabel(_template.IssueSubtype ?? string.Empty));
                    }
                    finally
                    {
                        _suppressTypeEvents = false;
                    }

                    _watchersTextBox.Text = _template.WatchersDisplay;
                    _startDatePicker.Value = DateTime.Today;
                    _startDatePicker.Checked = true;
                    if (_template.DefaultDueDaysOffset.HasValue)
                    {
                        _dueDatePicker.Value = DateTime.Today.AddDays(_template.DefaultDueDaysOffset.Value);
                        _dueDatePicker.Checked = true;
                    }

                    _saveAsDraftCheckBox.Checked = !_template.DefaultIsPublished;
                    return;
                }

                _selectedStatus = IssueStatus.Open;
                _selectedPriority = IssuePriority.Normal;
                _saveAsDraftCheckBox.Checked = false;
                return;
            }

            _titleTextBox.Text = issue.Title;
            _descriptionTextBox.Text = issue.Description;
            _selectedStatus = issue.Status;
            _selectedPriority = issue.Priority;
            _assigneeTextBox.Text = issue.Assignee;
            _levelTextBox.Text = issue.Level;
            _locationTextBox.Text = issue.Location;
            _rootCauseComboBox.Text = Loc.RootCausePresetLabel(issue.RootCause ?? string.Empty);
            _suppressTypeEvents = true;
            try
            {
                _typeComboBox.Text = Loc.IssueTypeLabel(issue.IssueType ?? string.Empty);
                RefreshSubtypeItems(
                    _typeComboBox.Text,
                    Loc.IssueSubtypeLabel(issue.IssueSubtype ?? string.Empty));
            }
            finally
            {
                _suppressTypeEvents = false;
            }

            _watchersTextBox.Text = issue.WatchersDisplay;
            _saveAsDraftCheckBox.Checked = !issue.IsPublished;
            if (issue.StartDate.HasValue)
            {
                _startDatePicker.Value = issue.StartDate.Value;
                _startDatePicker.Checked = true;
            }

            if (issue.DueDate.HasValue)
            {
                _dueDatePicker.Value = issue.DueDate.Value;
                _dueDatePicker.Checked = true;
            }

            LoadCustomFieldValues(issue);
            ReloadEditorAttachments();
        }

        private void LoadCustomFieldValues(Issue issue)
        {
            if (issue == null)
            {
                UpdateCustomTabTitle();
                return;
            }

            foreach (var binding in _customFieldBindings)
            {
                var raw = issue.GetCustomFieldValue(binding.Field.Id);
                ApplyCustomFieldBindingValue(binding, raw);
            }

            UpdateCustomTabTitle();
        }

        private void ReloadEditorAttachments()
        {
            _attachmentsListBox.Items.Clear();
            _existingAttachments.Clear();

            if (!_isNewIssue && _originalIssue != null && _attachmentService != null)
            {
                foreach (var att in _attachmentService.GetAttachments(_originalIssue.Id))
                {
                    if (_pendingAttachmentRemovals.Any(removed => removed.Id == att.Id))
                        continue;
                    _existingAttachments.Add(att);
                    _attachmentsListBox.Items.Add(att.OriginalFileName + " (" + att.FormattedSize + ")");
                }
            }
            foreach (var path in _pendingAttachmentPaths)
            {
                var info = new FileInfo(path);
                var sizeText = info.Exists ? IssueAttachment.FormatSize(info.Length) : string.Empty;
                _attachmentsListBox.Items.Add(info.Name + " (" + sizeText + ")");
            }

            UpdateEditorAttachmentButtons();
            UpdateCustomTabTitle();
        }

        private void UpdateEditorAttachmentButtons()
        {
            var hasSelection = _attachmentsListBox != null && _attachmentsListBox.SelectedIndex >= 0;
            if (_openAttachmentButton != null)
            {
                _openAttachmentButton.Enabled = hasSelection;
            }
            if (_removeAttachmentButton != null)
            {
                _removeAttachmentButton.Enabled = hasSelection;
            }
            if (_attachFileButton != null)
            {
                _attachFileButton.Enabled = _isNewIssue || _attachmentService != null;
            }
        }

        private void UpdateCustomTabTitle()
        {
            if (_customTab == null)
            {
                return;
            }

            var count = 0;
            foreach (var binding in _customFieldBindings)
            {
                if (!string.IsNullOrWhiteSpace(ReadBindingValue(binding)))
                {
                    count++;
                }
            }

            count += _pendingAttachmentPaths.Count + _existingAttachments.Count;
            _customTab.Text = count > 0
                ? Loc.Format("Editor.TabCustomFieldsCount", count)
                : Loc.Get("Editor.TabCustomFields");
        }

        private static string ReadBindingValue(CustomFieldBinding binding)
        {
            switch (binding.Field.FieldType)
            {
                case CustomFieldType.Dropdown:
                    return binding.Control is ComboBox combo && combo.SelectedItem != null
                        ? combo.SelectedItem.ToString().Trim()
                        : string.Empty;

                case CustomFieldType.Date:
                    return binding.Control is DateTimePicker picker && picker.Checked
                        ? picker.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : string.Empty;

                case CustomFieldType.Checkbox:
                    return binding.Control is CheckBox check && check.Checked
                        ? "true"
                        : string.Empty;

                default:
                    return (binding.Control.Text ?? string.Empty).Trim();
            }
        }

        private void AttachFileButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Multiselect = true,
                Title = Loc.Get("Editor.AddAttachment"),
                Filter = "Supported Documents (*.pdf;*.dwg;*.dxf;*.xlsx;*.xls;*.csv;*.docx;*.doc;*.txt;*.png;*.jpg)|*.pdf;*.dwg;*.dxf;*.xlsx;*.xls;*.csv;*.docx;*.doc;*.txt;*.png;*.jpg|All Files (*.*)|*.*"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                AddAttachmentPaths(dialog.FileNames);
            }
        }

        internal void AddAttachmentPaths(IEnumerable<string> paths)
        {
            if (paths == null)
            {
                return;
            }

            var errors = new List<string>();
            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                try
                {
                    if (_isNewIssue || (_originalIssue != null && _attachmentService != null))
                    {
                        IssueAttachmentService.ValidateSourceFile(path);
                        if (!_pendingAttachmentPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                        {
                            _pendingAttachmentPaths.Add(path);
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            ReloadEditorAttachments();
            if (errors.Count > 0)
            {
                MessageBox.Show(
                    this,
                    string.Join(Environment.NewLine, errors),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OpenSelectedEditorAttachment()
        {
            var idx = _attachmentsListBox.SelectedIndex;
            if (idx < 0)
            {
                return;
            }

            try
            {
                if (idx < _existingAttachments.Count)
                {
                    _attachmentService.OpenAttachment(_existingAttachments[idx]);
                }
                else
                {
                    var path = _pendingAttachmentPaths[idx - _existingAttachments.Count];
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RemoveAttachmentButton_Click(object sender, EventArgs e)
        {
            var idx = _attachmentsListBox.SelectedIndex;
            if (idx < 0)
            {
                return;
            }

            if (idx < _existingAttachments.Count)
                _pendingAttachmentRemovals.Add(_existingAttachments[idx]);
            else
                _pendingAttachmentPaths.RemoveAt(idx - _existingAttachments.Count);
            ReloadEditorAttachments();
        }

        private sealed class CustomFieldBinding
        {
            public CustomFieldDefinition Field { get; }
            public Control Control { get; }

            public CustomFieldBinding(CustomFieldDefinition field, Control control)
            {
                Field = field;
                Control = control;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            // ComboBox selections bound through DataSource are reset when the
            // control handle is created, so apply them once the form is loaded.
            _suppressDraftTracking = true;
            try
            {
                _statusComboBox.SelectedItem = _selectedStatus;
                _priorityComboBox.SelectedItem = _selectedPriority;
            }
            finally
            {
                _suppressDraftTracking = false;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_draftAutoSaveTimer != null)
            {
                _draftAutoSaveTimer.Stop();
            }

            if (!e.Cancel)
            {
                if (DialogResult == DialogResult.OK)
                {
                    IssueDraftStore.Delete(_modelKey, DraftIssueId);
                }
                else if (DialogResult == DialogResult.Cancel && _draftWrittenThisSession)
                {
                    // Clean Cancel rollback deletes draft written in this session without wiping an unapplied prior recovery draft.
                    IssueDraftStore.Delete(_modelKey, DraftIssueId);
                }
            }

            base.OnFormClosing(e);
        }

        private void InitializeDraftAutoSaveTracking()
        {
            _draftAutoSaveTimer = new Timer
            {
                Interval = 2000,
                Enabled = false
            };
            _draftAutoSaveTimer.Tick += (sender, args) =>
            {
                _draftAutoSaveTimer.Stop();
                SaveCurrentDraftSnapshot();
            };

            EventHandler scheduleHandler = (sender, args) => ScheduleDraftAutoSave();
            _titleTextBox.TextChanged += scheduleHandler;
            _descriptionTextBox.TextChanged += scheduleHandler;
            _typeComboBox.TextChanged += scheduleHandler;
            _subtypeComboBox.TextChanged += scheduleHandler;
            _statusComboBox.SelectedIndexChanged += scheduleHandler;
            _priorityComboBox.SelectedIndexChanged += scheduleHandler;
            _assigneeTextBox.TextChanged += scheduleHandler;
            _rootCauseComboBox.TextChanged += scheduleHandler;
            _startDatePicker.ValueChanged += scheduleHandler;
            _dueDatePicker.ValueChanged += scheduleHandler;
            _levelTextBox.TextChanged += scheduleHandler;
            _locationTextBox.TextChanged += scheduleHandler;
            _watchersTextBox.TextChanged += scheduleHandler;
            _saveAsDraftCheckBox.CheckedChanged += scheduleHandler;

            foreach (var binding in _customFieldBindings)
            {
                if (binding.Control is ComboBox combo)
                {
                    combo.SelectedIndexChanged += scheduleHandler;
                }
                else if (binding.Control is DateTimePicker picker)
                {
                    picker.ValueChanged += scheduleHandler;
                }
                else if (binding.Control is CheckBox checkBox)
                {
                    checkBox.CheckedChanged += scheduleHandler;
                }
                else if (binding.Control != null)
                {
                    binding.Control.TextChanged += scheduleHandler;
                }
            }
        }

        private void ScheduleDraftAutoSave()
        {
            if (_suppressDraftTracking || IsDisposed || Disposing || string.IsNullOrWhiteSpace(_modelKey))
            {
                return;
            }

            if (!Loc.GetCurrentSettings().AutoSaveEditorDraft)
            {
                return;
            }

            if (_draftAutoSaveTimer != null)
            {
                _draftAutoSaveTimer.Stop();
                _draftAutoSaveTimer.Start();
            }
        }

        private void SaveCurrentDraftSnapshot()
        {
            if (_suppressDraftTracking || IsDisposed || Disposing || string.IsNullOrWhiteSpace(_modelKey))
            {
                return;
            }

            if (!Loc.GetCurrentSettings().AutoSaveEditorDraft)
            {
                return;
            }

            var status = _canChangeStatus && _statusComboBox.SelectedItem is IssueStatus selectedStatus
                ? selectedStatus
                : _selectedStatus;
            var priority = _priorityComboBox.SelectedItem is IssuePriority selectedPriority
                ? selectedPriority
                : _selectedPriority;

            var customFieldValues = new Dictionary<Guid, string>();
            foreach (var binding in _customFieldBindings)
            {
                var val = ReadBindingValue(binding);
                if (!string.IsNullOrWhiteSpace(val))
                {
                    customFieldValues[binding.Field.Id] = val;
                }
            }

            var draft = new IssueEditorDraft
            {
                SavedAtUtc = DateTime.UtcNow,
                IsNewIssue = _isNewIssue,
                IssueId = DraftIssueId,
                Title = _titleTextBox.Text ?? string.Empty,
                Description = _descriptionTextBox.Text ?? string.Empty,
                IssueType = Loc.IssueTypeCanonicalFromInput(_typeComboBox.Text),
                IssueSubtype = Loc.IssueSubtypeCanonicalFromInput(_subtypeComboBox.Text),
                Status = status,
                Priority = priority,
                Assignee = _assigneeTextBox.Text ?? string.Empty,
                RootCause = Loc.RootCauseCanonicalFromInput(_rootCauseComboBox.Text),
                StartDate = _startDatePicker.Checked ? _startDatePicker.Value.Date : (DateTime?)null,
                DueDate = _dueDatePicker.Checked ? _dueDatePicker.Value.Date : (DateTime?)null,
                Level = _levelTextBox.Text ?? string.Empty,
                Location = _locationTextBox.Text ?? string.Empty,
                WatchersText = string.Join("; ", WatcherDisciplineResolver.NormalizeWatchersWithGroups(Issue.ParseWatchersText(_watchersTextBox.Text))),
                SaveAsDraft = _saveAsDraftCheckBox.Checked,
                CustomFieldValues = customFieldValues
            };

            if (!draft.HasMeaningfulContent())
            {
                return;
            }

            IssueDraftStore.Save(_modelKey, DraftIssueId, draft);
            _draftWrittenThisSession = true;
        }

        private void TryLoadRecoverableDraft()
        {
            if (string.IsNullOrWhiteSpace(_modelKey) || !Loc.GetCurrentSettings().AutoSaveEditorDraft)
            {
                return;
            }

            var loaded = IssueDraftStore.TryLoad(_modelKey, DraftIssueId);
            if (loaded == null)
            {
                return;
            }

            _pendingRecoverableDraft = loaded;
            if (_draftRecoveryLabel != null)
            {
                _draftRecoveryLabel.Text = Loc.Format(
                    "Editor.DraftFoundBanner",
                    Loc.FormatLocalDateTime(loaded.SavedAtUtc.ToLocalTime()));
            }

            if (_draftRecoveryBanner != null)
            {
                _draftRecoveryBanner.Visible = true;
            }
        }

        private void RestorePendingDraft()
        {
            var draft = _pendingRecoverableDraft;
            if (draft == null)
            {
                if (_draftRecoveryBanner != null)
                {
                    _draftRecoveryBanner.Visible = false;
                }
                return;
            }

            _suppressDraftTracking = true;
            try
            {
                _titleTextBox.Text = draft.Title ?? string.Empty;
                _descriptionTextBox.Text = draft.Description ?? string.Empty;
                if (_canChangeStatus)
                {
                    _selectedStatus = draft.Status;
                    _statusComboBox.SelectedItem = draft.Status;
                }

                _selectedPriority = draft.Priority;
                _priorityComboBox.SelectedItem = draft.Priority;
                _assigneeTextBox.Text = draft.Assignee ?? string.Empty;
                _levelTextBox.Text = draft.Level ?? string.Empty;
                _locationTextBox.Text = draft.Location ?? string.Empty;
                _rootCauseComboBox.Text = Loc.RootCausePresetLabel(draft.RootCause ?? string.Empty);

                _suppressTypeEvents = true;
                try
                {
                    _typeComboBox.Text = Loc.IssueTypeLabel(draft.IssueType ?? string.Empty);
                    RefreshSubtypeItems(
                        _typeComboBox.Text,
                        Loc.IssueSubtypeLabel(draft.IssueSubtype ?? string.Empty));
                }
                finally
                {
                    _suppressTypeEvents = false;
                }

                _watchersTextBox.Text = draft.WatchersText ?? string.Empty;
                if (_canChangeVisibility)
                {
                    _saveAsDraftCheckBox.Checked = draft.SaveAsDraft;
                }
                if (draft.StartDate.HasValue)
                {
                    _startDatePicker.Value = draft.StartDate.Value;
                    _startDatePicker.Checked = true;
                }
                else
                {
                    _startDatePicker.Checked = false;
                }

                if (draft.DueDate.HasValue)
                {
                    _dueDatePicker.Value = draft.DueDate.Value;
                    _dueDatePicker.Checked = true;
                }
                else
                {
                    _dueDatePicker.Checked = false;
                }

                if (draft.CustomFieldValues != null && _customFieldBindings.Count > 0)
                {
                    foreach (var binding in _customFieldBindings)
                    {
                        draft.CustomFieldValues.TryGetValue(binding.Field.Id, out var raw);
                        ApplyCustomFieldBindingValue(binding, raw);
                    }
                    UpdateCustomTabTitle();
                }

                _pendingRecoverableDraft = null;
                _draftWrittenThisSession = true;
                if (_draftRecoveryBanner != null)
                {
                    _draftRecoveryBanner.Visible = false;
                }
            }
            finally
            {
                _suppressDraftTracking = false;
            }
        }

        private void DiscardPendingDraft()
        {
            _pendingRecoverableDraft = null;
            _draftWrittenThisSession = false;
            if (_draftAutoSaveTimer != null)
            {
                _draftAutoSaveTimer.Stop();
            }

            IssueDraftStore.Delete(_modelKey, DraftIssueId);
            if (_draftRecoveryBanner != null)
            {
                _draftRecoveryBanner.Visible = false;
            }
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
                                raw,
                                "yyyy-MM-dd",
                                CultureInfo.InvariantCulture,
                                DateTimeStyles.None,
                                out var parsed)
                            || DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out parsed))
                        {
                            picker.Value = parsed.Date;
                            picker.Checked = true;
                        }
                        else
                        {
                            picker.Checked = false;
                        }
                    }
                    break;

                case CustomFieldType.Checkbox:
                    if (binding.Control is CheckBox checkBox)
                    {
                        checkBox.Checked = string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
                    }
                    break;

                default:
                    binding.Control.Text = raw ?? string.Empty;
                    break;
            }
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            var title = _titleTextBox.Text;
            var description = _descriptionTextBox.Text;
            var status = _canChangeStatus && _statusComboBox.SelectedItem is IssueStatus
                ? (IssueStatus)_statusComboBox.SelectedItem
                : (_originalIssue != null ? _originalIssue.Status : _selectedStatus);
            var priority = _priorityComboBox.SelectedItem is IssuePriority
                ? (IssuePriority)_priorityComboBox.SelectedItem
                : _selectedPriority;
            var assignee = _assigneeTextBox.Text;
            DateTime? startDate = _startDatePicker.Checked
                ? (DateTime?)_startDatePicker.Value.Date
                : null;
            DateTime? dueDate = _dueDatePicker.Checked
                ? (DateTime?)_dueDatePicker.Value.Date
                : null;
            if (startDate.HasValue && dueDate.HasValue && startDate.Value > dueDate.Value)
            {
                _tabControl.SelectedTab = _generalTab;
                MessageBox.Show(
                    this,
                    Loc.Get("Editor.DateRangeInvalid"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var missingRequired = new List<string>();
            Control firstInvalidControl = null;
            var customFieldValues = new Dictionary<Guid, string>();
            if (_originalIssue != null && _originalIssue.CustomFieldValues != null)
            {
                foreach (var pair in _originalIssue.CustomFieldValues)
                {
                    customFieldValues[pair.Key] = pair.Value;
                }
            }

            foreach (var binding in _customFieldBindings)
            {
                var value = ReadBindingValue(binding);
                if (binding.Field.FieldType == CustomFieldType.Number && !string.IsNullOrEmpty(value))
                {
                    if (!double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)
                        && !double.TryParse(value, NumberStyles.Any, CultureInfo.CurrentCulture, out num))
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

                    value = num.ToString("G", CultureInfo.InvariantCulture);
                }

                if (binding.Field.IsRequired && string.IsNullOrWhiteSpace(value))
                {
                    missingRequired.Add(binding.Field.Name);
                    if (firstInvalidControl == null)
                    {
                        firstInvalidControl = binding.Control;
                    }
                }

                if (string.IsNullOrWhiteSpace(value))
                {
                    customFieldValues.Remove(binding.Field.Id);
                }
                else
                {
                    customFieldValues[binding.Field.Id] = value;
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

            var level = _levelTextBox.Text;
            var location = _locationTextBox.Text;
            var rootCause = Loc.RootCauseCanonicalFromInput(_rootCauseComboBox.Text);
            var issueType = Loc.IssueTypeCanonicalFromInput(_typeComboBox.Text);
            var issueSubtype = Loc.IssueSubtypeCanonicalFromInput(_subtypeComboBox.Text);
            var isPublished = _canChangeVisibility || _originalIssue == null
                ? !_saveAsDraftCheckBox.Checked
                : _originalIssue.IsPublished;
            IList<TeamMemberEntry> teamMembers = null;
            try
            {
                teamMembers = TeamDirectoryService.Load(_teamSyncFolder)?.Members;
            }
            catch
            {
            }
            var watchers = WatcherDisciplineResolver.ParseAndCanonicalizeWatchers(
                _watchersTextBox.Text,
                teamMembers);

            try
            {
                ResultIssue = _isNewIssue
                    ? new Issue(
                        title,
                        description,
                        status,
                        priority,
                        assignee,
                        _sourceType,
                        _sourceReference,
                        _viewpointReference,
                        dueDate,
                        level,
                        location,
                        rootCause,
                        _pinX,
                        _pinY,
                        _pinZ,
                        issueType,
                        issueSubtype,
                        startDate,
                        isPublished,
                        watchers,
                        customFieldValues,
                        _coordinateMode,
                        _pinMetersX,
                        _pinMetersY,
                        _pinMetersZ,
                        _cameraPose,
                        _elementRefs)
                    : new Issue(
                        _originalIssue.Id,
                        title,
                        description,
                        status,
                        priority,
                        assignee,
                        _originalIssue.CreatedAtUtc,
                        DateTime.UtcNow,
                        _sourceType,
                        _sourceReference,
                        _viewpointReference,
                        dueDate,
                        level,
                        location,
                        _originalIssue.IssueNumber,
                        rootCause,
                        _originalIssue.PinX,
                        _originalIssue.PinY,
                        _originalIssue.PinZ,
                        issueType,
                        issueSubtype,
                        startDate,
                        isPublished,
                        watchers,
                        customFieldValues,
                        _coordinateMode,
                        _pinMetersX,
                        _pinMetersY,
                        _pinMetersZ,
                        _cameraPose,
                        _elementRefs);

                _draftAutoSaveTimer?.Stop();
                IssueDraftStore.Delete(_modelKey, DraftIssueId);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (ArgumentException exception)
            {
                _tabControl.SelectedTab = _generalTab;
                MessageBox.Show(
                    this,
                    exception.Message,
                    Loc.Text("Invalid Issue", "ข้อมูลประเด็นไม่ถูกต้อง"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }
}
