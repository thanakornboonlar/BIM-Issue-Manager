using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Templates;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class TemplateManagerForm : Form
    {
        private readonly List<IssueTemplate> _templates;
        private readonly IList<string> _knownTeamMembers;
        private int _selectedIndex = -1;
        private bool _suppressUiEvents;

        private ListBox _templateListBox;
        private TextBox _nameTextBox;
        private TextBox _prefixTextBox;
        private ComboBox _typeComboBox;
        private ComboBox _subtypeComboBox;
        private ComboBox _statusComboBox;
        private ComboBox _priorityComboBox;
        private TextBox _assigneeTextBox;
        private Button _pickAssigneeButton;
        private TextBox _watchersTextBox;
        private Button _pickWatchersButton;
        private ComboBox _rootCauseComboBox;
        private CheckBox _hasDueOffsetCheckBox;
        private NumericUpDown _dueOffsetNumeric;
        private CheckBox _saveAsDraftCheckBox;
        private TextBox _descriptionTextBox;
        private ContextMenuStrip _assigneePickerMenu;
        private ContextMenuStrip _watchersPickerMenu;
        private readonly string _teamSyncFolder;

        public TemplateManagerForm(IEnumerable<string> knownTeamMembers = null, string teamSyncFolder = null)
        {
            _teamSyncFolder = teamSyncFolder;
            _templates = IssueTemplateService.LoadAll()
                .Select(t => t.Clone())
                .ToList();
            _knownTeamMembers = Issue.NormalizeWatchers(knownTeamMembers)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Text = Loc.Get("Templates.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(820, 584);
            UiTheme.ApplyForm(this);

            BuildLayout();

            if (_templates.Count > 0)
            {
                _templateListBox.SelectedIndex = 0;
            }
            else
            {
                UpdateEditorEnabledState();
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_selectedIndex >= 0 && _selectedIndex < _templates.Count)
            {
                var t = _templates[_selectedIndex];
                _suppressUiEvents = true;
                try
                {
                    _statusComboBox.SelectedItem = t.DefaultStatus;
                    _priorityComboBox.SelectedItem = t.DefaultPriority;
                }
                finally
                {
                    _suppressUiEvents = false;
                }
            }
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

            root.Controls.Add(CreateHeaderBar(), 0, 0);
            root.Controls.Add(CreateMainBody(), 0, 1);
            root.Controls.Add(CreateFooterBar(), 0, 2);
            Controls.Add(root);
        }

        private Control CreateHeaderBar()
        {
            var header = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 6, 16, 6)
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));

            layout.Controls.Add(new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Templates.Heading"),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, 0);
            layout.Controls.Add(new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get("Templates.Subheading"),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, 1);
            header.Controls.Add(layout);
            return header;
        }

        private Control CreateMainBody()
        {
            var body = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 10, 14, 8),
                RowCount = 1
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 248));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Left list card
            var leftCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(10)
            };
            var leftLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

            leftLayout.Controls.Add(UiTheme.CreateFieldCaption(Loc.Get("Templates.ListCaption")), 0, 0);

            _templateListBox = new ListBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                IntegralHeight = false,
                Margin = new Padding(0, 4, 0, 6)
            };
            _templateListBox.SelectedIndexChanged += TemplateListBox_SelectedIndexChanged;
            leftLayout.Controls.Add(_templateListBox, 0, 1);

            var listActions = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            var newBtn = new Button { Text = Loc.Get("Templates.New"), AutoSize = true, Margin = new Padding(0, 2, 4, 0) };
            var dupBtn = new Button { Text = Loc.Get("Templates.Duplicate"), AutoSize = true, Margin = new Padding(0, 2, 4, 0) };
            var delBtn = new Button { Text = Loc.Get("Templates.Delete"), AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            UiTheme.StyleActionButton(newBtn);
            UiTheme.StyleActionButton(dupBtn);
            UiTheme.StyleDangerButton(delBtn);
            newBtn.Click += NewTemplate_Click;
            dupBtn.Click += DuplicateTemplate_Click;
            delBtn.Click += DeleteTemplate_Click;
            listActions.Controls.Add(newBtn);
            listActions.Controls.Add(dupBtn);
            listActions.Controls.Add(delBtn);
            leftLayout.Controls.Add(listActions, 0, 2);

            leftCard.Controls.Add(leftLayout);

            // Right details card
            var rightCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12)
            };
            var form = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 7
            };
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _nameTextBox = new TextBox();
            _prefixTextBox = new TextBox();
            _typeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            _subtypeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            _statusComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssueStatus)),
                FormattingEnabled = true
            };
            _statusComboBox.Format += (s, e) =>
            {
                if (e.ListItem is IssueStatus st) e.Value = IssueStatusDisplay.GetDisplayName(st);
            };
            _priorityComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = Enum.GetValues(typeof(IssuePriority)),
                FormattingEnabled = true
            };
            _priorityComboBox.Format += (s, e) =>
            {
                if (e.ListItem is IssuePriority pr) e.Value = Loc.Priority(pr);
            };
            _assigneeTextBox = new TextBox();
            _pickAssigneeButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickAssigneeButton.Click += (s, e) =>
            {
                TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                    ref _assigneePickerMenu,
                    _pickAssigneeButton,
                    _assigneeTextBox.Text,
                    _knownTeamMembers,
                    (matched, name) => _assigneeTextBox.Text = name,
                    includeClearOption: true,
                    clearLabel: Loc.Get("Common.Unassigned"),
                    syncFolder: _teamSyncFolder);
            };

            _watchersTextBox = new TextBox();
            _pickWatchersButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickWatchersButton.Click += (s, e) =>
            {
                TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                    ref _watchersPickerMenu,
                    _pickWatchersButton,
                    () => _watchersTextBox.Text,
                    updated => _watchersTextBox.Text = updated,
                    _knownTeamMembers,
                    _teamSyncFolder);
            };

            UiTheme.StyleInput(_assigneeTextBox);
            UiTheme.StyleInput(_watchersTextBox);
            var assigneeInputRow = TeamDirectoryPickerHelper.WrapInputWithPickButton(
                _assigneeTextBox,
                _pickAssigneeButton,
                UiTheme.Surface);
            var watchersInputRow = TeamDirectoryPickerHelper.WrapInputWithPickButton(
                _watchersTextBox,
                _pickWatchersButton,
                UiTheme.Surface);
            _rootCauseComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            _rootCauseComboBox.Items.Add(string.Empty);
            foreach (var rc in IssueRootCausePresets.All)
            {
                _rootCauseComboBox.Items.Add(Loc.RootCausePresetLabel(rc));
            }

            _typeComboBox.Items.Add(string.Empty);
            foreach (var t in IssueTypePresets.AllTypes)
            {
                _typeComboBox.Items.Add(Loc.IssueTypeLabel(t));
            }
            _typeComboBox.TextChanged += (s, e) =>
            {
                if (!_suppressUiEvents)
                {
                    RefreshSubtypeCombo(_typeComboBox.Text, _subtypeComboBox.Text);
                }
            };

            _hasDueOffsetCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = true,
                Margin = new Padding(0, 4, 6, 0)
            };
            _dueOffsetNumeric = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 365,
                Value = 7,
                Width = 74
            };
            _hasDueOffsetCheckBox.CheckedChanged += (s, e) =>
            {
                _dueOffsetNumeric.Enabled = _hasDueOffsetCheckBox.Checked;
            };
            var offsetPanel = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            offsetPanel.Controls.Add(_hasDueOffsetCheckBox);
            offsetPanel.Controls.Add(_dueOffsetNumeric);

            _saveAsDraftCheckBox = new CheckBox
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Warn,
                Text = Loc.Get("Templates.SaveAsDraft"),
                UseMnemonic = false
            };
            _descriptionTextBox = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical
            };

            form.Controls.Add(WrapField(Loc.Get("Templates.Name"), _nameTextBox, false), 0, 0);
            form.Controls.Add(WrapField(Loc.Get("Templates.TitlePrefix"), _prefixTextBox, true), 1, 0);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldType"), _typeComboBox, false), 0, 1);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldSubtype"), _subtypeComboBox, true), 1, 1);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldStatus"), _statusComboBox, false), 0, 2);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldPriority"), _priorityComboBox, true), 1, 2);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldAssignee"), assigneeInputRow, false), 0, 3);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldWatchers"), watchersInputRow, true), 1, 3);
            form.Controls.Add(WrapField(Loc.Get("Editor.FieldRootCause"), _rootCauseComboBox, false), 0, 4);
            form.Controls.Add(WrapField(Loc.Get("Templates.DueDaysOffset"), offsetPanel, true), 1, 4);
            form.Controls.Add(_saveAsDraftCheckBox, 0, 5);
            form.SetColumnSpan(_saveAsDraftCheckBox, 2);

            var descField = WrapField(Loc.Get("Templates.DefaultDescription"), _descriptionTextBox, false);
            descField.Margin = new Padding(0, 4, 0, 0);
            form.Controls.Add(descField, 0, 6);
            form.SetColumnSpan(descField, 2);

            rightCard.Controls.Add(form);

            body.Controls.Add(leftCard, 0, 0);
            body.Controls.Add(rightCard, 1, 0);

            RefreshTemplateListBox();
            return body;
        }

        private static Control WrapField(string caption, Control input, bool isRight)
        {
            if (!(input is FlowLayoutPanel) && !(input is TableLayoutPanel))
            {
                UiTheme.StyleInput(input);
            }

            if (!(input is FlowLayoutPanel))
            {
                input.Dock = DockStyle.Fill;
            }

            var panel = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(isRight ? 8 : 0, 2, isRight ? 0 : 8, 2),
                RowCount = 2
            };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var label = UiTheme.CreateFieldCaption(caption);
            label.Dock = DockStyle.Fill;
            panel.Controls.Add(label, 0, 0);
            panel.Controls.Add(input, 0, 1);
            return panel;
        }

        private Control CreateFooterBar()
        {
            var footer = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 8, 14, 8)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };

            var leftFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            var importBtn = new Button { Text = Loc.Get("Templates.Import"), AutoSize = true, Margin = new Padding(0, 1, 6, 1) };
            var exportBtn = new Button { Text = Loc.Get("Templates.Export"), AutoSize = true, Margin = new Padding(0, 1, 0, 1) };
            UiTheme.StyleActionButton(importBtn);
            UiTheme.StyleActionButton(exportBtn);
            importBtn.Click += ImportTemplates_Click;
            exportBtn.Click += ExportTemplates_Click;
            leftFlow.Controls.Add(importBtn);
            leftFlow.Controls.Add(exportBtn);

            var rightFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            var saveBtn = new Button { Text = Loc.Get("Templates.Save"), AutoSize = true, Margin = new Padding(6, 1, 0, 1) };
            var closeBtn = new Button { Text = Loc.Get("Common.Close"), AutoSize = true, DialogResult = DialogResult.Cancel, Margin = new Padding(0, 1, 0, 1) };
            UiTheme.StylePrimaryButton(saveBtn);
            UiTheme.StyleActionButton(closeBtn);
            saveBtn.Click += SaveTemplates_Click;
            rightFlow.Controls.Add(saveBtn);
            rightFlow.Controls.Add(closeBtn);

            footer.Controls.Add(leftFlow);
            footer.Controls.Add(rightFlow);
            AcceptButton = saveBtn;
            CancelButton = closeBtn;
            return footer;
        }

        private void RefreshTemplateListBox()
        {
            _suppressUiEvents = true;
            try
            {
                _templateListBox.Items.Clear();
                foreach (var t in _templates)
                {
                    _templateListBox.Items.Add(string.IsNullOrWhiteSpace(t.Name) ? "(Untitled)" : t.Name);
                }

                if (_selectedIndex >= 0 && _selectedIndex < _templateListBox.Items.Count)
                {
                    _templateListBox.SelectedIndex = _selectedIndex;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void TemplateListBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressUiEvents)
            {
                return;
            }

            CommitCurrentEditorToSelectedTemplate();
            _selectedIndex = _templateListBox.SelectedIndex;
            LoadSelectedTemplateToEditor();
        }

        private void LoadSelectedTemplateToEditor()
        {
            UpdateEditorEnabledState();
            if (_selectedIndex < 0 || _selectedIndex >= _templates.Count)
            {
                return;
            }

            var t = _templates[_selectedIndex];
            _suppressUiEvents = true;
            try
            {
                _nameTextBox.Text = t.Name ?? string.Empty;
                _prefixTextBox.Text = t.TitlePrefix ?? string.Empty;
                _typeComboBox.Text = Loc.IssueTypeLabel(t.IssueType);
                RefreshSubtypeCombo(_typeComboBox.Text, Loc.IssueSubtypeLabel(t.IssueSubtype));
                _statusComboBox.SelectedItem = t.DefaultStatus;
                _priorityComboBox.SelectedItem = t.DefaultPriority;
                _assigneeTextBox.Text = t.DefaultAssignee ?? string.Empty;
                _watchersTextBox.Text = t.WatchersDisplay;
                _rootCauseComboBox.Text = Loc.RootCausePresetLabel(t.DefaultRootCause);
                _hasDueOffsetCheckBox.Checked = t.DefaultDueDaysOffset.HasValue;
                _dueOffsetNumeric.Enabled = t.DefaultDueDaysOffset.HasValue;
                _dueOffsetNumeric.Value = t.DefaultDueDaysOffset.HasValue
                    ? Math.Max(0, Math.Min(365, t.DefaultDueDaysOffset.Value))
                    : 7;
                _saveAsDraftCheckBox.Checked = !t.DefaultIsPublished;
                _descriptionTextBox.Text = t.DefaultDescription ?? string.Empty;
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void RefreshSubtypeCombo(string typeInput, string keepSubtypeText)
        {
            var canonicalType = Loc.IssueTypeCanonicalFromInput(typeInput);
            _subtypeComboBox.Items.Clear();
            _subtypeComboBox.Items.Add(string.Empty);
            foreach (var sub in IssueTypePresets.GetSubtypes(canonicalType))
            {
                _subtypeComboBox.Items.Add(Loc.IssueSubtypeLabel(sub));
            }
            _subtypeComboBox.Text = keepSubtypeText ?? string.Empty;
        }

        private bool CommitCurrentEditorToSelectedTemplate()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _templates.Count)
            {
                return true;
            }

            var t = _templates[_selectedIndex];
            t.Name = (_nameTextBox.Text ?? string.Empty).Trim();
            t.TitlePrefix = _prefixTextBox.Text ?? string.Empty;
            t.IssueType = Loc.IssueTypeCanonicalFromInput(_typeComboBox.Text);
            t.IssueSubtype = Loc.IssueSubtypeCanonicalFromInput(_subtypeComboBox.Text);
            t.DefaultStatus = _statusComboBox.SelectedItem is IssueStatus st ? st : IssueStatus.Open;
            t.DefaultPriority = _priorityComboBox.SelectedItem is IssuePriority pr ? pr : IssuePriority.Normal;
            t.DefaultAssignee = (_assigneeTextBox.Text ?? string.Empty).Trim();
            IList<TeamMemberEntry> templateMembers = null;
            try
            {
                templateMembers = TeamDirectoryService.Load(_teamSyncFolder)?.Members;
            }
            catch
            {
            }
            t.DefaultWatchers = WatcherDisciplineResolver.ParseAndCanonicalizeWatchers(
                _watchersTextBox.Text,
                templateMembers).ToList();
            t.DefaultRootCause = Loc.RootCauseCanonicalFromInput(_rootCauseComboBox.Text);
            t.DefaultDueDaysOffset = _hasDueOffsetCheckBox.Checked ? (int?)_dueOffsetNumeric.Value : null;
            t.DefaultIsPublished = !_saveAsDraftCheckBox.Checked;
            t.DefaultDescription = _descriptionTextBox.Text ?? string.Empty;

            if (_selectedIndex < _templateListBox.Items.Count)
            {
                _suppressUiEvents = true;
                try
                {
                    _templateListBox.Items[_selectedIndex] =
                        string.IsNullOrWhiteSpace(t.Name) ? "(Untitled)" : t.Name;
                }
                finally
                {
                    _suppressUiEvents = false;
                }
            }

            return true;
        }

        private void UpdateEditorEnabledState()
        {
            bool enabled = _selectedIndex >= 0 && _selectedIndex < _templates.Count;
            foreach (Control c in new Control[]
            {
                _nameTextBox, _prefixTextBox, _typeComboBox, _subtypeComboBox,
                _statusComboBox, _priorityComboBox, _assigneeTextBox, _pickAssigneeButton,
                _watchersTextBox, _pickWatchersButton, _rootCauseComboBox,
                _hasDueOffsetCheckBox, _dueOffsetNumeric, _saveAsDraftCheckBox, _descriptionTextBox
            })
            {
                if (c != null) c.Enabled = enabled;
            }
            if (enabled)
            {
                _dueOffsetNumeric.Enabled = _hasDueOffsetCheckBox.Checked;
            }
        }

        private void NewTemplate_Click(object sender, EventArgs e)
        {
            CommitCurrentEditorToSelectedTemplate();
            var item = new IssueTemplate
            {
                Id = Guid.NewGuid(),
                Name = Loc.Text("New Issue Template", "Template ใหม่"),
                IssueType = "Coordination",
                IssueSubtype = "Cross-Discipline",
                DefaultStatus = IssueStatus.Open,
                DefaultPriority = IssuePriority.Normal,
                DefaultDueDaysOffset = 7,
                DefaultIsPublished = true
            };
            _templates.Add(item);
            _selectedIndex = _templates.Count - 1;
            RefreshTemplateListBox();
            LoadSelectedTemplateToEditor();
        }

        private void DuplicateTemplate_Click(object sender, EventArgs e)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _templates.Count)
            {
                return;
            }

            CommitCurrentEditorToSelectedTemplate();
            var copy = _templates[_selectedIndex].Clone();
            copy.Id = Guid.NewGuid();
            copy.Name = copy.Name + " (Copy)";
            _templates.Add(copy);
            _selectedIndex = _templates.Count - 1;
            RefreshTemplateListBox();
            LoadSelectedTemplateToEditor();
        }

        private void DeleteTemplate_Click(object sender, EventArgs e)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _templates.Count)
            {
                return;
            }

            _templates.RemoveAt(_selectedIndex);
            _selectedIndex = Math.Min(_selectedIndex, _templates.Count - 1);
            RefreshTemplateListBox();
            LoadSelectedTemplateToEditor();
        }

        private void SaveTemplates_Click(object sender, EventArgs e)
        {
            CommitCurrentEditorToSelectedTemplate();
            for (int i = 0; i < _templates.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(_templates[i].Name))
                {
                    _templateListBox.SelectedIndex = i;
                    MessageBox.Show(
                        this,
                        Loc.Get("Templates.NameRequired"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
            }

            IssueTemplateService.SaveAll(_templates);
            DialogResult = DialogResult.OK;
            Close();
        }

        private void ImportTemplates_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "Issue Templates XML (*.xml)|*.xml",
                CheckFileExists = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    CommitCurrentEditorToSelectedTemplate();
                    var imported = IssueTemplateService.ImportFromFile(dialog.FileName);
                    foreach (var item in imported)
                    {
                        int existing = _templates.FindIndex(t => t.Id == item.Id);
                        if (existing >= 0)
                        {
                            _templates[existing] = item;
                        }
                        else
                        {
                            _templates.Add(item);
                        }
                    }

                    if (_templates.Count > 0 && _selectedIndex < 0)
                    {
                        _selectedIndex = 0;
                    }
                    if (imported.Count == 0)
                    {
                        MessageBox.Show(
                            this,
                            Loc.Text("No valid templates were found in the selected XML file.", "ไม่พบแม่แบบที่ถูกต้องในไฟล์ XML ที่เลือก"),
                            Loc.Get("Common.AppTitle"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    RefreshTemplateListBox();
                    LoadSelectedTemplateToEditor();
                    MessageBox.Show(
                        this,
                        Loc.Format("Templates.ImportedNotice", imported.Count),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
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
            }
        }

        private void ExportTemplates_Click(object sender, EventArgs e)
        {
            CommitCurrentEditorToSelectedTemplate();
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xml",
                FileName = "BIMIssueManager-Templates.xml",
                Filter = "Issue Templates XML (*.xml)|*.xml"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    IssueTemplateService.ExportToFile(_templates, dialog.FileName);
                    MessageBox.Show(
                        this,
                        Loc.Get("Templates.ExportedNotice"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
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
            }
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
