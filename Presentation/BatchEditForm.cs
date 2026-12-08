using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class BatchEditForm : Form
    {
        private readonly IList<Issue> _selectedIssues;
        private readonly IList<string> _knownTeamMembers;
        private readonly Func<Issue, bool> _canChangeStatusPredicate;
        private readonly Func<Issue, bool> _canEditMetadataPredicate;
        private readonly Func<Issue, bool, bool> _canChangeVisibilityPredicate;
        private readonly string _teamSyncFolder;

        private readonly CheckBox _enableStatusCheck;
        private readonly ComboBox _statusCombo;
        private readonly CheckBox _enablePriorityCheck;
        private readonly ComboBox _priorityCombo;
        private readonly CheckBox _enableAssigneeCheck;
        private readonly ComboBox _assigneeCombo;
        private readonly CheckBox _enableDueDateCheck;
        private readonly DateTimePicker _dueDatePicker;
        private readonly CheckBox _clearDueDateCheck;
        private readonly CheckBox _enableVisibilityCheck;
        private readonly ComboBox _visibilityCombo;
        private readonly CheckBox _enableAddWatcherCheck;
        private readonly TextBox _addWatchersTextBox;
        private readonly Button _pickWatchersButton;
        private readonly TextBox _auditPreviewBox;
        private readonly Font _auditFont = new Font("Consolas", 9F);
        private readonly Button _applyButton;
        private readonly Button _cancelButton;
        private ContextMenuStrip _watchersPickerMenu;

        public IList<Issue> UpdatedIssues { get; private set; }

        public BatchEditForm(
            IList<Issue> selectedIssues,
            IEnumerable<string> knownTeamMembers = null,
            Func<Issue, bool> canChangeStatusPredicate = null,
            string teamSyncFolder = null,
            Func<Issue, bool> canEditMetadataPredicate = null,
            Func<Issue, bool, bool> canChangeVisibilityPredicate = null)
        {
            if (selectedIssues == null || selectedIssues.Count == 0)
            {
                throw new ArgumentException("At least one issue must be selected.", nameof(selectedIssues));
            }

            _selectedIssues = selectedIssues.ToList();
            _canChangeStatusPredicate = canChangeStatusPredicate;
            _canEditMetadataPredicate = canEditMetadataPredicate;
            _canChangeVisibilityPredicate = canChangeVisibilityPredicate;
            _teamSyncFolder = teamSyncFolder;
            var dirNames = (TeamDirectoryService.Load(_teamSyncFolder).Members ?? new List<TeamMemberEntry>())
                .Select(m => m?.DisplayName);
            _knownTeamMembers = Issue.NormalizeWatchers(
                    (knownTeamMembers ?? Array.Empty<string>()).Concat(dirNames))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Text = Loc.Format("Batch.DialogTitle", _selectedIssues.Count);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(640, 620);
            ClientSize = new Size(700, 660);
            Icon = UiTheme.GetAppIcon();

            _enableStatusCheck = CreateFieldToggle("Batch.ApplyStatus");
            _statusCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssueStatus)),
                FormattingEnabled = true,
                Enabled = false,
                Dock = DockStyle.Fill
            };
            _statusCombo.Format += (s, e) =>
            {
                if (e.ListItem is IssueStatus st)
                {
                    e.Value = IssueStatusDisplay.GetDisplayName(st);
                }
            };

            _enablePriorityCheck = CreateFieldToggle("Batch.ApplyPriority");
            _priorityCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssuePriority)),
                FormattingEnabled = true,
                Enabled = false,
                Dock = DockStyle.Fill
            };
            _priorityCombo.Format += (s, e) =>
            {
                if (e.ListItem is IssuePriority pr)
                {
                    e.Value = Loc.Priority(pr);
                }
            };

            _enableAssigneeCheck = CreateFieldToggle("Batch.ApplyAssignee");
            _assigneeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Enabled = false,
                Dock = DockStyle.Fill
            };
            _assigneeCombo.Items.Add(string.Empty);
            foreach (var member in _knownTeamMembers)
            {
                _assigneeCombo.Items.Add(member);
            }

            _enableDueDateCheck = CreateFieldToggle("Batch.ApplyDueDate");
            _dueDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                Value = DateTime.Today.AddDays(7),
                Enabled = false,
                Width = 140
            };
            _clearDueDateCheck = new CheckBox
            {
                Text = Loc.Get("Batch.ClearDueDate"),
                AutoSize = true,
                Enabled = false,
                UseMnemonic = false,
                Margin = new Padding(10, 4, 0, 0)
            };

            _enableVisibilityCheck = CreateFieldToggle("Batch.ApplyVisibility");
            _visibilityCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Enabled = false,
                Dock = DockStyle.Fill
            };
            _visibilityCombo.Items.Add(Loc.Get("Batch.Published"));
            _visibilityCombo.Items.Add(Loc.Get("Batch.Draft"));
            _visibilityCombo.SelectedIndex = 0;

            _enableAddWatcherCheck = CreateFieldToggle("Batch.AddWatcher");
            _addWatchersTextBox = new TextBox
            {
                Enabled = false,
                Dock = DockStyle.Fill
            };
            _pickWatchersButton = TeamDirectoryPickerHelper.CreatePickButton("Batch.PickWatchers");
            _pickWatchersButton.Enabled = false;

            _auditPreviewBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                ForeColor = Color.FromArgb(0xE2, 0xE8, 0xF0),
                BorderStyle = BorderStyle.FixedSingle,
                Font = _auditFont
            };

            _applyButton = new Button
            {
                Text = Loc.Format("Batch.ApplyButton", _selectedIssues.Count),
                AutoSize = true,
                Height = 32
            };
            _applyButton.Click += ApplyButton_Click;

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                Height = 32
            };

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_applyButton);
            UiTheme.StyleActionButton(_cancelButton);
            UiTheme.StyleInput(_statusCombo);
            UiTheme.StyleInput(_priorityCombo);
            UiTheme.StyleInput(_assigneeCombo);
            UiTheme.StyleInput(_visibilityCombo);
            UiTheme.StyleInput(_addWatchersTextBox);

            WireToggleEvents();
            if (_canChangeStatusPredicate != null && !_selectedIssues.Any(_canChangeStatusPredicate))
            {
                _enableStatusCheck.Checked = false;
                _enableStatusCheck.Enabled = false;
                _enableStatusCheck.Text += " 🔒";
            }

            if (_canEditMetadataPredicate != null && !_selectedIssues.Any(_canEditMetadataPredicate))
            {
                foreach (var metaCheck in new[] { _enablePriorityCheck, _enableAssigneeCheck, _enableDueDateCheck, _enableAddWatcherCheck })
                {
                    metaCheck.Checked = false;
                    metaCheck.Enabled = false;
                    metaCheck.Text += " 🔒";
                }
            }

            if (_canChangeVisibilityPredicate != null
                && !_selectedIssues.Any(i => _canChangeVisibilityPredicate(i, true) || _canChangeVisibilityPredicate(i, false)))
            {
                _enableVisibilityCheck.Checked = false;
                _enableVisibilityCheck.Enabled = false;
                _enableVisibilityCheck.Text += " 🔒";
            }
            BuildLayout();
            AcceptButton = _applyButton;
            CancelButton = _cancelButton;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _statusCombo.SelectedItem = IssueStatus.InProgress;
            _priorityCombo.SelectedItem = IssuePriority.High;
            UpdateAuditPreview();
        }

        private static CheckBox CreateFieldToggle(string localizationKey)
        {
            return new CheckBox
            {
                Text = Loc.Get(localizationKey),
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false,
                Margin = new Padding(0, 4, 8, 4)
            };
        }

        private void WireToggleEvents()
        {
            _enableStatusCheck.CheckedChanged += (s, e) =>
            {
                _statusCombo.Enabled = _enableStatusCheck.Checked;
                UpdateAuditPreview();
            };
            _enablePriorityCheck.CheckedChanged += (s, e) =>
            {
                _priorityCombo.Enabled = _enablePriorityCheck.Checked;
                UpdateAuditPreview();
            };
            _enableAssigneeCheck.CheckedChanged += (s, e) =>
            {
                _assigneeCombo.Enabled = _enableAssigneeCheck.Checked;
                UpdateAuditPreview();
            };
            _enableDueDateCheck.CheckedChanged += (s, e) =>
            {
                _clearDueDateCheck.Enabled = _enableDueDateCheck.Checked;
                _dueDatePicker.Enabled = _enableDueDateCheck.Checked && !_clearDueDateCheck.Checked;
                UpdateAuditPreview();
            };
            _clearDueDateCheck.CheckedChanged += (s, e) =>
            {
                _dueDatePicker.Enabled = _enableDueDateCheck.Checked && !_clearDueDateCheck.Checked;
                UpdateAuditPreview();
            };
            _enableVisibilityCheck.CheckedChanged += (s, e) =>
            {
                _visibilityCombo.Enabled = _enableVisibilityCheck.Checked;
                UpdateAuditPreview();
            };
            _enableAddWatcherCheck.CheckedChanged += (s, e) =>
            {
                _addWatchersTextBox.Enabled = _enableAddWatcherCheck.Checked;
                _pickWatchersButton.Enabled = _enableAddWatcherCheck.Checked;
                UpdateAuditPreview();
            };

            _pickWatchersButton.Click += (s, e) =>
            {
                TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                    ref _watchersPickerMenu,
                    _pickWatchersButton,
                    () => _addWatchersTextBox.Text,
                    updated => _addWatchersTextBox.Text = updated,
                    _knownTeamMembers,
                    _teamSyncFolder);
            };

            _statusCombo.SelectedIndexChanged += (s, e) => UpdateAuditPreview();
            _priorityCombo.SelectedIndexChanged += (s, e) => UpdateAuditPreview();
            _assigneeCombo.TextChanged += (s, e) => UpdateAuditPreview();
            _dueDatePicker.ValueChanged += (s, e) => UpdateAuditPreview();
            _visibilityCombo.SelectedIndexChanged += (s, e) => UpdateAuditPreview();
            _addWatchersTextBox.TextChanged += (s, e) => UpdateAuditPreview();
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
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 12),
                Height = 62
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Batch.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Batch.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(14)
            };
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Section 1: Target chips
            var targetCard = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 10)
            };
            var targetCaption = UiTheme.CreateFieldCaption(Loc.Format("Batch.TargetIssues", _selectedIssues.Count));
            targetCaption.Height = 24;
            targetCaption.Dock = DockStyle.Top;
            var chipsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(640, 80),
                AutoScroll = true,
                WrapContents = true,
                Padding = new Padding(0, 4, 0, 0)
            };
            foreach (var issue in _selectedIssues)
            {
                var chip = new Label
                {
                    AutoSize = true,
                    BackColor = UiTheme.BrandSoft,
                    ForeColor = UiTheme.BrandDark,
                    Font = UiTheme.SmallBoldFont,
                    Padding = new Padding(6, 2, 6, 2),
                    Margin = new Padding(0, 2, 6, 2),
                    Text = string.IsNullOrWhiteSpace(issue.DisplayId) ? issue.Title : issue.DisplayId,
                    UseMnemonic = false
                };
                chipsFlow.Controls.Add(chip);
            }
            targetCard.Controls.Add(chipsFlow);
            targetCard.Controls.Add(targetCaption);
            body.Controls.Add(targetCard, 0, 0);

            // Section 2: Editable fields grid
            var fieldsCard = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(12),
                Margin = new Padding(0, 0, 0, 10)
            };
            var fieldsCaption = UiTheme.CreateFieldCaption(Loc.Get("Batch.FieldsSection"));
            fieldsCaption.Height = 24;
            fieldsCaption.Dock = DockStyle.Top;

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 6,
                Padding = new Padding(0, 4, 0, 0)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 215F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var dueRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0)
            };
            dueRow.Controls.Add(_dueDatePicker);
            dueRow.Controls.Add(_clearDueDateCheck);

            var watchersRow = TeamDirectoryPickerHelper.WrapInputWithPickButton(
                _addWatchersTextBox,
                _pickWatchersButton,
                UiTheme.Surface);

            AddFieldRow(grid, 0, _enableStatusCheck, _statusCombo);
            AddFieldRow(grid, 1, _enablePriorityCheck, _priorityCombo);
            AddFieldRow(grid, 2, _enableAssigneeCheck, _assigneeCombo);
            AddFieldRow(grid, 3, _enableDueDateCheck, dueRow);
            AddFieldRow(grid, 4, _enableVisibilityCheck, _visibilityCombo);
            AddFieldRow(grid, 5, _enableAddWatcherCheck, watchersRow);

            fieldsCard.Controls.Add(grid);
            fieldsCard.Controls.Add(fieldsCaption);
            body.Controls.Add(fieldsCard, 0, 1);

            // Section 3: Audit Preview
            var auditPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0)
            };
            auditPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            auditPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            var auditCaption = UiTheme.CreateFieldCaption(Loc.Get("Batch.AuditSection"));
            auditCaption.Height = 24;
            auditPanel.Controls.Add(auditCaption, 0, 0);
            auditPanel.Controls.Add(_auditPreviewBox, 0, 1);
            body.Controls.Add(auditPanel, 0, 2);

            root.Controls.Add(body, 0, 1);

            // Footer
            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 52
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };
            var footerRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            footerRight.Controls.Add(_applyButton);
            footerRight.Controls.Add(_cancelButton);
            footer.Controls.Add(footerRight);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private static void AddFieldRow(TableLayoutPanel grid, int rowIndex, Control toggle, Control editor)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            toggle.Anchor = AnchorStyles.Left;
            editor.Margin = new Padding(0, 3, 0, 3);
            grid.Controls.Add(toggle, 0, rowIndex);
            grid.Controls.Add(editor, 1, rowIndex);
        }

        private bool AnyFieldChecked()
        {
            return _enableStatusCheck.Checked
                || _enablePriorityCheck.Checked
                || _enableAssigneeCheck.Checked
                || _enableDueDateCheck.Checked
                || _enableVisibilityCheck.Checked
                || _enableAddWatcherCheck.Checked;
        }

        private IList<Issue> BuildUpdatedIssues(DateTime utcNow)
        {
            var nextStatus = _statusCombo.SelectedItem is IssueStatus st ? st : IssueStatus.Open;
            var nextPriority = _priorityCombo.SelectedItem is IssuePriority pr ? pr : IssuePriority.Normal;
            var nextAssignee = (_assigneeCombo.Text ?? string.Empty).Trim();
            DateTime? nextDueDate = _clearDueDateCheck.Checked ? (DateTime?)null : _dueDatePicker.Value.Date;
            var nextPublished = _visibilityCombo.SelectedIndex == 0;
            IList<TeamMemberEntry> teamMembers = null;
            try
            {
                teamMembers = TeamDirectoryService.Load(_teamSyncFolder)?.Members;
            }
            catch
            {
            }
            var addedWatchers = WatcherDisciplineResolver.ParseAndCanonicalizeWatchers(
                _addWatchersTextBox.Text,
                teamMembers);

            var actor = Loc.ResolveActorName();
            var results = new List<Issue>(_selectedIssues.Count);
            foreach (var orig in _selectedIssues)
            {
                var canEditMeta = _canEditMetadataPredicate == null || _canEditMetadataPredicate(orig);
                var watchers = new List<string>(orig.Watchers ?? Array.Empty<string>());
                if (canEditMeta && _enableAddWatcherCheck.Checked && addedWatchers.Count > 0)
                {
                    foreach (var watcher in addedWatchers)
                    {
                        if (!watchers.Contains(watcher, StringComparer.OrdinalIgnoreCase))
                        {
                            watchers.Add(watcher);
                        }
                    }
                }

                var canChangeStatus = _canChangeStatusPredicate == null || _canChangeStatusPredicate(orig);
                var status = _enableStatusCheck.Checked && canChangeStatus ? nextStatus : orig.Status;
                var priority = canEditMeta && _enablePriorityCheck.Checked ? nextPriority : orig.Priority;
                var assignee = canEditMeta && _enableAssigneeCheck.Checked ? nextAssignee : orig.Assignee;
                var dueDate = canEditMeta && _enableDueDateCheck.Checked ? nextDueDate : orig.DueDate;
                var canChangeVis = _canChangeVisibilityPredicate == null || _canChangeVisibilityPredicate(orig, nextPublished);
                var published = _enableVisibilityCheck.Checked && canChangeVis ? nextPublished : orig.IsPublished;
                if (status == orig.Status && priority == orig.Priority &&
                    string.Equals(assignee, orig.Assignee, StringComparison.Ordinal) && dueDate == orig.DueDate &&
                    published == orig.IsPublished && watchers.SequenceEqual(orig.Watchers, StringComparer.OrdinalIgnoreCase))
                    continue;
                var closedBy = status == IssueStatus.Closed
                    ? (!string.IsNullOrWhiteSpace(orig.ClosedBy) ? orig.ClosedBy : actor)
                    : string.Empty;
                DateTime? closedAtUtc = status == IssueStatus.Closed
                    ? (orig.ClosedAtUtc ?? utcNow)
                    : (DateTime?)null;
                results.Add(new Issue(
                    orig.Id,
                    orig.Title,
                    orig.Description,
                    status,
                    priority,
                    assignee,
                    orig.CreatedAtUtc,
                    utcNow,
                    orig.SourceType,
                    orig.SourceReference,
                    orig.ViewpointReference,
                    dueDate,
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
                    published,
                    watchers,
                    orig.CustomFieldValues,
                    orig.CoordinateMode,
                    orig.PinMetersX,
                    orig.PinMetersY,
                    orig.PinMetersZ,
                    orig.CameraPose,
                    orig.ElementRefs,
                    orig.CreatedBy,
                    actor,
                    closedBy,
                    closedAtUtc));
            }

            return results;
        }

        private void UpdateAuditPreview()
        {
            if (_auditPreviewBox == null)
            {
                return;
            }

            if (!AnyFieldChecked())
            {
                _auditPreviewBox.Text = "-- " + Loc.Get("Batch.NoFieldsChecked") + " --";
                return;
            }

            var preview = BuildUpdatedIssues(DateTime.UtcNow);
            var sb = new StringBuilder();
            sb.AppendLine("BEGIN TRANSACTION; -- Updating " + preview.Count + " issue(s)");
            foreach (var after in preview)
            {
                var before = _selectedIssues.First(issue => issue.Id == after.Id);
                var idLabel = string.IsNullOrWhiteSpace(before.DisplayId) ? before.Id.ToString("D") : before.DisplayId;

                if (before.Status != after.Status)
                {
                    sb.AppendLine($"  {idLabel} · Status: {before.Status} -> {after.Status}");
                }
                if (before.Priority != after.Priority)
                {
                    sb.AppendLine($"  {idLabel} · Priority: {before.Priority} -> {after.Priority}");
                }
                if (!string.Equals(before.Assignee ?? string.Empty, after.Assignee ?? string.Empty, StringComparison.Ordinal))
                {
                    sb.AppendLine($"  {idLabel} · Assignee: '{before.Assignee}' -> '{after.Assignee}'");
                }
                if (before.DueDate != after.DueDate)
                {
                    sb.AppendLine($"  {idLabel} · DueDate: {before.DueDate?.ToString("yyyy-MM-dd") ?? "(none)"} -> {after.DueDate?.ToString("yyyy-MM-dd") ?? "(none)"}");
                }
                if (before.IsPublished != after.IsPublished)
                {
                    sb.AppendLine($"  {idLabel} · Visibility: {(before.IsPublished ? "Published" : "Draft")} -> {(after.IsPublished ? "Published" : "Draft")}");
                }
                if (!before.Watchers.SequenceEqual(after.Watchers, StringComparer.OrdinalIgnoreCase))
                {
                    sb.AppendLine($"  {idLabel} · Watchers: {before.WatchersDisplay} -> {after.WatchersDisplay}");
                }
            }

            sb.Append("COMMIT;");
            _auditPreviewBox.Text = sb.ToString();
        }

        private void ApplyButton_Click(object sender, EventArgs e)
        {
            if (!AnyFieldChecked())
            {
                MessageBox.Show(
                    this,
                    Loc.Get("Batch.NoFieldsChecked"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            UpdatedIssues = BuildUpdatedIssues(DateTime.UtcNow);
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _watchersPickerMenu?.Dispose();
                _watchersPickerMenu = null;
                _auditFont.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
