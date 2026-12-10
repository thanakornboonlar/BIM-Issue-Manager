using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    /// <summary>
    /// Modal dialog to create a new BIM Issue directly from Autodesk Revit using the
    /// auto-captured selection Element IDs, 3D pushpin coordinates, and active 3D view snapshot.
    /// </summary>
    internal sealed class RevitNewIssueForm : Form
    {
        private readonly HostNewIssueContext _context;
        private readonly Issue _editingIssue;
        private readonly IssueTemplate _template;
        private readonly bool _canChangeVisibility = true;
        private readonly string _teamSyncFolder;
        private readonly IList<string> _knownAssignees;
        private ToolTip _toolTip;

        private TextBox _titleBox;
        private TextBox _descriptionBox;
        private TextBox _assigneeBox;
        private Button _pickAssigneeButton;
        private ContextMenuStrip _assigneeMenu;
        private TextBox _watchersBox;
        private Button _pickWatchersButton;
        private ContextMenuStrip _watchersMenu;
        private ComboBox _priorityCombo;
        private TextBox _levelBox;
        private TextBox _locationBox;
        private CheckBox _draftCheck;
        private PictureBox _snapshotBox;
        private Image _snapshotPreviewImage;
        private Button _createButton;
        private Button _cancelButton;

        public string IssueTitle { get; private set; } = string.Empty;
        public string IssueDescription { get; private set; } = string.Empty;
        public string Assignee { get; private set; } = string.Empty;
        public IReadOnlyList<string> Watchers { get; private set; } = Array.Empty<string>();
        public IssuePriority Priority { get; private set; } = IssuePriority.Normal;
        public string Level { get; private set; } = string.Empty;
        public string LocationText { get; private set; } = string.Empty;
        public bool CreateAsDraft { get; private set; }

        public RevitNewIssueForm(
            HostNewIssueContext context,
            string teamSyncFolder,
            IList<string> knownAssignees = null,
            IssueTemplate template = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _teamSyncFolder = teamSyncFolder;
            _knownAssignees = knownAssignees ?? Array.Empty<string>();
            _template = template?.Clone();

            Text = Loc.Get("RevitNew.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(740, 520);
            Size = new Size(820, 565);
            UiTheme.ApplyForm(this);

            BuildLayout();
            ApplyTemplateDefaults();
            LoadSnapshotPreview();
        }

        public RevitNewIssueForm(
            Issue existingIssue,
            string teamSyncFolder,
            IList<string> knownAssignees = null,
            bool canChangeVisibility = true)
        {
            _editingIssue = existingIssue ?? throw new ArgumentNullException(nameof(existingIssue));
            _canChangeVisibility = canChangeVisibility;
            _teamSyncFolder = teamSyncFolder;
            _knownAssignees = knownAssignees ?? Array.Empty<string>();

            Text = Loc.Get("Editor.TitleEdit");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(560, 480);
            Size = new Size(640, 540);
            UiTheme.ApplyForm(this);

            BuildLayout();
            PopulateForEdit(existingIssue);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Canvas
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Header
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
            var autoPill = new PillLabel { Margin = new Padding(0, 4, 0, 0) };
            if (_editingIssue != null)
            {
                autoPill.SetPill(
                    _editingIssue.IsPublished ? Loc.Get("Batch.Published") : Loc.Get("Card.DraftBadge"),
                    _editingIssue.IsPublished ? UiTheme.Success : UiTheme.Warn,
                    _editingIssue.IsPublished ? UiTheme.SuccessSoft : UiTheme.WarnSoft);
            }
            else
            {
                autoPill.SetPill(Loc.Get("RevitNew.AutoCaptured"), UiTheme.Info, UiTheme.InfoSoft);
            }
            headerTop.Controls.Add(titleLbl);
            headerTop.Controls.Add(autoPill);

            var contextSummary = BuildContextSummaryText();
            var subLbl = new Label
            {
                Text = contextSummary,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Info,
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(0, 4, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subLbl);
            header.Controls.Add(headerTop);

            // Body
            var isCreateMode = _editingIssue == null;
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = isCreateMode ? 2 : 1,
                RowCount = 1,
                Padding = new Padding(12),
                BackColor = UiTheme.Canvas
            };
            if (isCreateMode)
            {
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            }
            else
            {
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            }
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Left Form Fields Card
            var leftCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = isCreateMode ? new Padding(0, 0, 10, 0) : new Padding(0),
                Padding = new Padding(14)
            };
            var formGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 11,
                BackColor = UiTheme.Surface
            };
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            for (var r = 0; r < 10; r++) formGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            formGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var titleCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.TitleLabel"));
            _titleBox = new TextBox
            {
                Dock = DockStyle.Top,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 2, 0, 8)
            };
            UiTheme.StyleInput(_titleBox);

            formGrid.Controls.Add(titleCaption, 0, 0);
            formGrid.SetColumnSpan(titleCaption, 2);
            formGrid.Controls.Add(_titleBox, 0, 1);
            formGrid.SetColumnSpan(_titleBox, 2);

            // Assignee & Priority row
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.AssigneeLabel")), 0, 2);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.PriorityLabel")), 1, 2);

            var assigneeRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 2, 8, 8)
            };
            assigneeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            assigneeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _assigneeBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont
            };
            UiTheme.StyleInput(_assigneeBox);
            _pickAssigneeButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickAssigneeButton.Margin = new Padding(4, 0, 0, 0);
            _pickAssigneeButton.Click += (s, e) => ShowAssigneePicker();
            assigneeRow.Controls.Add(_assigneeBox, 0, 0);
            assigneeRow.Controls.Add(_pickAssigneeButton, 1, 0);

            _priorityCombo = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FormattingEnabled = true,
                Margin = new Padding(4, 2, 0, 8)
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

            formGrid.Controls.Add(assigneeRow, 0, 3);
            formGrid.Controls.Add(_priorityCombo, 1, 3);

            // Level & Location
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.LevelLabel")), 0, 4);
            formGrid.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("RevitNew.LocationLabel")), 1, 4);

            _levelBox = new TextBox
            {
                Dock = DockStyle.Top,
                Text = _context?.SuggestedLevel ?? string.Empty,
                Margin = new Padding(0, 2, 8, 8)
            };
            UiTheme.StyleInput(_levelBox);

            _locationBox = new TextBox
            {
                Dock = DockStyle.Top,
                Margin = new Padding(4, 2, 0, 8)
            };
            UiTheme.StyleInput(_locationBox);

            formGrid.Controls.Add(_levelBox, 0, 5);
            formGrid.Controls.Add(_locationBox, 1, 5);

            // Watchers row (full width with Hybrid Discipline Pick...)
            var watchersCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.WatchersLabel"));
            formGrid.Controls.Add(watchersCaption, 0, 6);
            formGrid.SetColumnSpan(watchersCaption, 2);

            var watchersRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 2, 0, 8)
            };
            watchersRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            watchersRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _watchersBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont
            };
            UiTheme.StyleInput(_watchersBox);
            _pickWatchersButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickWatchersButton.Margin = new Padding(4, 0, 0, 0);
            _pickWatchersButton.Click += (s, e) => ShowWatchersPicker();
            watchersRow.Controls.Add(_watchersBox, 0, 0);
            watchersRow.Controls.Add(_pickWatchersButton, 1, 0);
            formGrid.Controls.Add(watchersRow, 0, 7);
            formGrid.SetColumnSpan(watchersRow, 2);

            // Draft checkbox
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
                Margin = new Padding(0, 0, 0, 8),
                UseMnemonic = false
            };
            _toolTip = new ToolTip();
            UiTheme.ConfigureRichToolTip(_toolTip);
            _toolTip.SetToolTip(_draftCheck, Loc.Get("Tip.Revit.DraftCheck"));
            formGrid.Controls.Add(_draftCheck, 0, 8);
            formGrid.SetColumnSpan(_draftCheck, 2);

            // Description
            var descCaption = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.DescriptionLabel"));
            formGrid.Controls.Add(descCaption, 0, 9);
            formGrid.SetColumnSpan(descCaption, 2);

            _descriptionBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 2, 0, 0)
            };
            UiTheme.StyleInput(_descriptionBox);
            formGrid.Controls.Add(_descriptionBox, 0, 10);
            formGrid.SetColumnSpan(_descriptionBox, 2);

            leftCard.Controls.Add(formGrid);

            // Right Snapshot Card
            var rightCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(12)
            };
            var snapLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            snapLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            snapLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            snapLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var snapHeader = UiTheme.CreateFieldCaption(Loc.Get("RevitNew.SnapshotHeader"));
            snapHeader.Margin = new Padding(0, 0, 0, 6);

            _snapshotBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = UiTheme.SurfaceAlt,
                BorderStyle = BorderStyle.FixedSingle
            };

            snapLayout.Controls.Add(snapHeader, 0, 0);
            snapLayout.Controls.Add(_snapshotBox, 0, 1);
            if (_context == null || string.IsNullOrWhiteSpace(_context.SnapshotPngPath) || !File.Exists(_context.SnapshotPngPath))
            {
                var emptySnap = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Text = Loc.Get("RevitNew.NoSnapshot"),
                    ForeColor = UiTheme.Ink3,
                    Font = UiTheme.SmallFont,
                    BackColor = UiTheme.SurfaceAlt,
                    Padding = new Padding(12),
                    UseMnemonic = false
                };
                snapLayout.Controls.Remove(_snapshotBox);
                snapLayout.Controls.Add(emptySnap, 0, 1);
            }

            rightCard.Controls.Add(snapLayout);

            body.Controls.Add(leftCard, 0, 0);
            if (isCreateMode)
            {
                body.Controls.Add(rightCard, 1, 0);
            }
            else
            {
                rightCard.Dispose();
            }

            // Footer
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

            _cancelButton = new Button
            {
                Text = Loc.Get("Action.Cancel"),
                AutoSize = true,
                MinimumSize = new Size(82, 30),
                Margin = new Padding(8, 0, 0, 0),
                DialogResult = DialogResult.Cancel,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_cancelButton);

            btnFlow.Controls.Add(_createButton);
            btnFlow.Controls.Add(_cancelButton);

            footerTable.Controls.Add(syncHintLbl, 0, 0);
            footerTable.Controls.Add(btnFlow, 1, 0);
            footer.Controls.Add(footerTable);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(body, 0, 1);
            root.Controls.Add(footer, 0, 2);
            Controls.Add(root);
            AcceptButton = _createButton;
            CancelButton = _cancelButton;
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

            _priorityCombo.SelectedItem = _template.DefaultPriority;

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

        private void PopulateForEdit(Issue existingIssue)
        {
            if (existingIssue == null)
            {
                return;
            }

            _titleBox.Text = existingIssue.Title ?? string.Empty;
            _assigneeBox.Text = existingIssue.Assignee ?? string.Empty;
            _priorityCombo.SelectedItem = existingIssue.Priority;
            _levelBox.Text = existingIssue.Level ?? string.Empty;
            _locationBox.Text = existingIssue.Location ?? string.Empty;
            _watchersBox.Text = existingIssue.WatchersDisplay ?? string.Empty;
            _descriptionBox.Text = existingIssue.Description ?? string.Empty;
            _draftCheck.Checked = !existingIssue.IsPublished;
            _draftCheck.Enabled = _canChangeVisibility;
        }

        private void LoadSnapshotPreview()
        {
            if (_context == null || string.IsNullOrWhiteSpace(_context.SnapshotPngPath) || !File.Exists(_context.SnapshotPngPath))
            {
                return;
            }

            try
            {
                var bytes = File.ReadAllBytes(_context.SnapshotPngPath);
                using (var ms = new MemoryStream(bytes))
                using (var raw = Image.FromStream(ms))
                {
                    _snapshotPreviewImage = new Bitmap(raw);
                    _snapshotBox.Image = _snapshotPreviewImage;
                }
            }
            catch
            {
            }
        }

        private void CreateButton_Click(object sender, EventArgs e)
        {
            var title = (_titleBox.Text ?? string.Empty).Trim();
            if (title.Length == 0)
            {
                MessageBox.Show(this, Loc.Get("RevitNew.TitleRequired"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _titleBox.Focus();
                return;
            }

            IssueTitle = title;
            IssueDescription = (_descriptionBox.Text ?? string.Empty).Trim();
            Assignee = (_assigneeBox.Text ?? string.Empty).Trim();
            Watchers = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                Issue.ParseWatchersText(_watchersBox?.Text));
            Priority = _priorityCombo.SelectedItem is IssuePriority pri ? pri : IssuePriority.Normal;
            Level = (_levelBox.Text ?? string.Empty).Trim();
            LocationText = (_locationBox.Text ?? string.Empty).Trim();
            CreateAsDraft = _draftCheck.Checked;

            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _toolTip?.Dispose(); } catch { }
                _toolTip = null;
                try { _assigneeMenu?.Dispose(); } catch { }
                try { _watchersMenu?.Dispose(); } catch { }
                try { _snapshotPreviewImage?.Dispose(); } catch { }
            }

            base.Dispose(disposing);
        }
    }
}
