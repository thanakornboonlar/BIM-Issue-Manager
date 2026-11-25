using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.CustomFields;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class CustomFieldsManagerForm : Form
    {
        private sealed class FieldTypeChoice
        {
            public CustomFieldType Value { get; }
            public string Display { get; }

            public FieldTypeChoice(CustomFieldType value, string display)
            {
                Value = value;
                Display = display;
            }

            public override string ToString()
            {
                return Display;
            }
        }

        private readonly IssueDatabase _database;
        private readonly List<CustomFieldDefinition> _workingFields;
        private readonly List<FieldTypeChoice> _typeChoices;

        private readonly ListBox _fieldsListBox;
        private readonly Button _addButton;
        private readonly Button _moveUpButton;
        private readonly Button _moveDownButton;
        private readonly Button _deleteButton;
        private readonly Button _importButton;
        private readonly Button _exportButton;
        private readonly Button _saveButton;
        private readonly Button _cancelButton;

        private readonly Panel _detailCard;
        private readonly Label _emptySelectionLabel;
        private readonly TextBox _nameTextBox;
        private readonly ComboBox _typeComboBox;
        private readonly Panel _optionsPanel;
        private readonly TextBox _optionsTextBox;
        private readonly CheckBox _requiredCheckBox;
        private readonly CheckBox _activeCheckBox;

        private int _selectedIndex = -1;
        private bool _suppressEvents;

        public IList<CustomFieldDefinition> SavedFields { get; private set; }

        public CustomFieldsManagerForm(IssueDatabase database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _workingFields = _database.GetCustomFieldDefinitions(activeOnly: false)
                .OrderBy(field => field.DisplayOrder)
                .ThenBy(field => field.Name, StringComparer.OrdinalIgnoreCase)
                .Select(field => field.Clone())
                .ToList();

            _typeChoices = new List<FieldTypeChoice>
            {
                new FieldTypeChoice(CustomFieldType.Text, Loc.Get("CustomFields.Type.Text")),
                new FieldTypeChoice(CustomFieldType.Dropdown, Loc.Get("CustomFields.Type.Dropdown")),
                new FieldTypeChoice(CustomFieldType.Number, Loc.Get("CustomFields.Type.Number")),
                new FieldTypeChoice(CustomFieldType.Date, Loc.Get("CustomFields.Type.Date")),
                new FieldTypeChoice(CustomFieldType.Checkbox, Loc.Get("CustomFields.Type.Checkbox"))
            };

            Text = Loc.Get("CustomFields.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(760, 520);
            ClientSize = new Size(840, 560);
            Icon = UiTheme.GetAppIcon();

            _fieldsListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 32,
                IntegralHeight = false,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.BodyFont
            };
            _fieldsListBox.DrawItem += FieldsListBox_DrawItem;
            _fieldsListBox.SelectedIndexChanged += FieldsListBox_SelectedIndexChanged;

            _addButton = new Button
            {
                Text = Loc.Get("CustomFields.Add"),
                AutoSize = true,
                Height = 28
            };
            _addButton.Click += AddButton_Click;

            _moveUpButton = new Button
            {
                Text = "▲",
                Width = 32,
                Height = 28
            };
            _moveUpButton.Click += MoveUpButton_Click;

            _moveDownButton = new Button
            {
                Text = "▼",
                Width = 32,
                Height = 28
            };
            _moveDownButton.Click += MoveDownButton_Click;

            _deleteButton = new Button
            {
                Text = Loc.Get("CustomFields.Remove"),
                AutoSize = true,
                Height = 28
            };
            _deleteButton.Click += DeleteButton_Click;

            _importButton = new Button
            {
                Text = Loc.Get("CustomFields.Import"),
                AutoSize = true,
                Height = 30
            };
            _importButton.Click += ImportButton_Click;

            _exportButton = new Button
            {
                Text = Loc.Get("CustomFields.Export"),
                AutoSize = true,
                Height = 30
            };
            _exportButton.Click += ExportButton_Click;

            _saveButton = new Button
            {
                Text = Loc.Get("CustomFields.Save"),
                AutoSize = true,
                Height = 30
            };
            _saveButton.Click += SaveButton_Click;

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                Height = 30
            };

            _nameTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                MaxLength = 120
            };
            _nameTextBox.TextChanged += DetailControlChanged;

            _typeComboBox = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = nameof(FieldTypeChoice.Display),
                ValueMember = nameof(FieldTypeChoice.Value),
                DataSource = _typeChoices
            };
            _typeComboBox.SelectedIndexChanged += TypeComboBox_SelectedIndexChanged;

            _optionsTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true
            };
            _optionsTextBox.TextChanged += DetailControlChanged;

            _optionsPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 8, 0, 8),
                Visible = false
            };

            _requiredCheckBox = new CheckBox
            {
                Text = Loc.Get("CustomFields.IsRequired"),
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 6, 0, 4)
            };
            _requiredCheckBox.CheckedChanged += DetailControlChanged;

            _activeCheckBox = new CheckBox
            {
                Text = Loc.Get("CustomFields.IsActive"),
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 4, 0, 6)
            };
            _activeCheckBox.CheckedChanged += DetailControlChanged;

            _detailCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16)
            };
            _detailCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        Math.Max(0, _detailCard.ClientSize.Width - 1),
                        Math.Max(0, _detailCard.ClientSize.Height - 1));
                }
            };

            _emptySelectionLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiTheme.Ink3,
                Font = UiTheme.BodyFont,
                Text = Loc.Text(
                    "Select a custom field or click '+ Add' to create one.",
                    "เลือกฟิลด์จากรายการทางซ้าย หรือกด '+ เพิ่มฟิลด์' เพื่อสร้างใหม่")
            };

            UiTheme.ApplyForm(this);
            UiTheme.StyleActionButton(_addButton);
            UiTheme.StyleActionButton(_moveUpButton);
            UiTheme.StyleActionButton(_moveDownButton);
            UiTheme.StyleDangerButton(_deleteButton);
            UiTheme.StyleActionButton(_importButton);
            UiTheme.StyleActionButton(_exportButton);
            UiTheme.StylePrimaryButton(_saveButton);
            UiTheme.StyleActionButton(_cancelButton);
            UiTheme.StyleInput(_nameTextBox);
            UiTheme.StyleInput(_typeComboBox);
            UiTheme.StyleInput(_optionsTextBox);

            BuildLayout();
            AcceptButton = _saveButton;
            CancelButton = _cancelButton;

            RefreshList(selectIndex: _workingFields.Count > 0 ? 0 : -1);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Re-apply ComboBox selection after handle creation when bound to DataSource.
            if (_selectedIndex >= 0 && _selectedIndex < _workingFields.Count)
            {
                LoadSelectedFieldToEditor(_workingFields[_selectedIndex]);
            }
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
                Text = Loc.Get("CustomFields.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("CustomFields.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 315F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var leftPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Margin = new Padding(0, 0, 12, 0)
            };
            leftPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var listCaption = UiTheme.CreateFieldCaption(Loc.Get("CustomFields.ListCaption"));
            listCaption.Height = 20;
            listCaption.Margin = new Padding(0, 0, 0, 4);
            leftPanel.Controls.Add(listCaption, 0, 0);

            var leftActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 0, 0, 6)
            };
            leftActions.Controls.Add(_addButton);
            leftActions.Controls.Add(_moveUpButton);
            leftActions.Controls.Add(_moveDownButton);
            leftActions.Controls.Add(_deleteButton);
            leftPanel.Controls.Add(leftActions, 0, 1);
            leftPanel.Controls.Add(_fieldsListBox, 0, 2);

            BuildDetailCard();

            body.Controls.Add(leftPanel, 0, 0);
            body.Controls.Add(_detailCard, 1, 0);
            root.Controls.Add(body, 0, 1);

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

            var footerLeft = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                WrapContents = false
            };
            footerLeft.Controls.Add(_importButton);
            footerLeft.Controls.Add(_exportButton);

            var footerRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            footerRight.Controls.Add(_saveButton);
            footerRight.Controls.Add(_cancelButton);

            footer.Controls.Add(footerRight);
            footer.Controls.Add(footerLeft);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private void BuildDetailCard()
        {
            var editorLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6
            };
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            editorLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var nameBlock = CreateLabeledFieldBlock(Loc.Get("CustomFields.Name"), _nameTextBox);
            editorLayout.Controls.Add(nameBlock, 0, 0);

            var typeBlock = CreateLabeledFieldBlock(Loc.Get("CustomFields.FieldType"), _typeComboBox);
            editorLayout.Controls.Add(typeBlock, 0, 1);

            var optionsLabel = CreateDetailLabel(Loc.Get("CustomFields.Options"));
            optionsLabel.Dock = DockStyle.Top;
            _optionsPanel.Controls.Add(_optionsTextBox);
            _optionsPanel.Controls.Add(optionsLabel);
            editorLayout.Controls.Add(_optionsPanel, 0, 2);

            editorLayout.Controls.Add(_requiredCheckBox, 0, 3);
            editorLayout.Controls.Add(_activeCheckBox, 0, 4);

            var hint = UiTheme.CreateHintLabel(Loc.Text(
                "Tip: Excel columns export/import as 'CF: <Field name>'. Deactivating hides a field without deleting existing issue values.",
                "คำแนะนำ: ใน Excel จะ Export/Import เป็นคอลัมน์ 'CF: <ชื่อฟิลด์>' การปิดใช้งานจะซ่อนฟิลด์โดยไม่ลบค่าเดิมที่บันทึกไว้"));
            hint.AutoSize = true;
            hint.MaximumSize = new Size(460, 0);
            hint.Margin = new Padding(0, 8, 0, 0);
            editorLayout.Controls.Add(hint, 0, 5);

            _detailCard.Controls.Add(editorLayout);
            _detailCard.Controls.Add(_emptySelectionLabel);
            UpdateDetailCardVisibility();
        }

        private static Panel CreateLabeledFieldBlock(string labelText, Control input)
        {
            var container = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                Padding = new Padding(0, 0, 0, 8)
            };
            var label = CreateDetailLabel(labelText);
            label.Dock = DockStyle.Top;
            container.Controls.Add(input);
            container.Controls.Add(label);
            return container;
        }

        private static Label CreateDetailLabel(string text)
        {
            return new Label
            {
                AutoSize = true,
                Height = 20,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Text = text,
                Padding = new Padding(0, 0, 0, 3),
                UseMnemonic = false
            };
        }

        private void RefreshList(int selectIndex)
        {
            _suppressEvents = true;
            try
            {
                _fieldsListBox.BeginUpdate();
                _fieldsListBox.Items.Clear();
                for (var index = 0; index < _workingFields.Count; index++)
                {
                    _workingFields[index].DisplayOrder = index + 1;
                    _fieldsListBox.Items.Add(_workingFields[index]);
                }
                _fieldsListBox.EndUpdate();

                if (_workingFields.Count == 0)
                {
                    _selectedIndex = -1;
                    _fieldsListBox.SelectedIndex = -1;
                }
                else
                {
                    var clamped = Math.Max(0, Math.Min(selectIndex, _workingFields.Count - 1));
                    _selectedIndex = clamped;
                    _fieldsListBox.SelectedIndex = clamped;
                    LoadSelectedFieldToEditor(_workingFields[clamped]);
                }
            }
            finally
            {
                _suppressEvents = false;
            }

            UpdateDetailCardVisibility();
            UpdateActionButtonsState();
        }

        private void FieldsListBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            CommitEditorToCurrentField();
            _selectedIndex = _fieldsListBox.SelectedIndex;

            if (_selectedIndex >= 0 && _selectedIndex < _workingFields.Count)
            {
                LoadSelectedFieldToEditor(_workingFields[_selectedIndex]);
            }

            UpdateDetailCardVisibility();
            UpdateActionButtonsState();
        }

        private void LoadSelectedFieldToEditor(CustomFieldDefinition field)
        {
            _suppressEvents = true;
            try
            {
                _nameTextBox.Text = field.Name ?? string.Empty;

                var typeIndex = _typeChoices.FindIndex(choice => choice.Value == field.FieldType);
                _typeComboBox.SelectedIndex = typeIndex >= 0 ? typeIndex : 0;

                _optionsTextBox.Text = field.OptionsText ?? string.Empty;
                _optionsPanel.Visible = field.FieldType == CustomFieldType.Dropdown;
                _requiredCheckBox.Checked = field.IsRequired;
                _activeCheckBox.Checked = field.IsActive;
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void CommitEditorToCurrentField()
        {
            if (_suppressEvents || _selectedIndex < 0 || _selectedIndex >= _workingFields.Count)
            {
                return;
            }

            var current = _workingFields[_selectedIndex];
            current.Name = (_nameTextBox.Text ?? string.Empty).Trim();
            if (_typeComboBox.SelectedItem is FieldTypeChoice choice)
            {
                current.FieldType = choice.Value;
            }
            current.Options = new List<string>(
                CustomFieldDefinition.ParseOptionsText(_optionsTextBox.Text ?? string.Empty));
            current.IsRequired = _requiredCheckBox.Checked;
            current.IsActive = _activeCheckBox.Checked;

            _fieldsListBox.Invalidate();
        }

        private void DetailControlChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            CommitEditorToCurrentField();
        }

        private void TypeComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            var selectedChoice = _typeComboBox.SelectedItem as FieldTypeChoice;
            _optionsPanel.Visible = selectedChoice != null && selectedChoice.Value == CustomFieldType.Dropdown;
            CommitEditorToCurrentField();
        }

        private void AddButton_Click(object sender, EventArgs e)
        {
            CommitEditorToCurrentField();
            var newField = new CustomFieldDefinition
            {
                Id = Guid.NewGuid(),
                Name = Loc.Text("New Field", "ฟิลด์ใหม่") + " " + (_workingFields.Count + 1),
                FieldType = CustomFieldType.Text,
                DisplayOrder = _workingFields.Count + 1,
                IsActive = true
            };
            _workingFields.Add(newField);
            RefreshList(_workingFields.Count - 1);
            _nameTextBox.Focus();
            _nameTextBox.SelectAll();
        }

        private void MoveUpButton_Click(object sender, EventArgs e)
        {
            if (_selectedIndex <= 0 || _selectedIndex >= _workingFields.Count)
            {
                return;
            }

            CommitEditorToCurrentField();
            var item = _workingFields[_selectedIndex];
            _workingFields.RemoveAt(_selectedIndex);
            var nextIndex = _selectedIndex - 1;
            _workingFields.Insert(nextIndex, item);
            RefreshList(nextIndex);
        }

        private void MoveDownButton_Click(object sender, EventArgs e)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _workingFields.Count - 1)
            {
                return;
            }

            CommitEditorToCurrentField();
            var item = _workingFields[_selectedIndex];
            _workingFields.RemoveAt(_selectedIndex);
            var nextIndex = _selectedIndex + 1;
            _workingFields.Insert(nextIndex, item);
            RefreshList(nextIndex);
        }

        private void DeleteButton_Click(object sender, EventArgs e)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _workingFields.Count)
            {
                return;
            }

            var target = _workingFields[_selectedIndex];
            var confirm = MessageBox.Show(
                this,
                Loc.TextFormat(
                    "Delete custom field '{0}'? Existing values recorded on issues for this field will also be removed when you click Save Fields.",
                    "ลบฟิลด์กำหนดเอง '{0}' หรือไม่? ค่าที่เคยกรอกในประเด็นสำหรับฟิลด์นี้จะถูกลบเมื่อกดบันทึกฟิลด์",
                    target.Name),
                Text,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            _workingFields.RemoveAt(_selectedIndex);
            RefreshList(_selectedIndex < _workingFields.Count ? _selectedIndex : _workingFields.Count - 1);
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            CommitEditorToCurrentField();
            using (var dialog = new OpenFileDialog
            {
                Filter = "XML Files (*.xml)|*.xml|All Files (*.*)|*.*",
                Title = Loc.Get("CustomFields.Import")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var imported = CustomFieldXmlService.ImportFromFile(dialog.FileName);
                    foreach (var field in imported)
                    {
                        var clone = field.Clone();
                        var existing = _workingFields.FirstOrDefault(
                            item => string.Equals(item.Name, clone.Name, StringComparison.OrdinalIgnoreCase));
                        if (existing != null)
                        {
                            existing.FieldType = clone.FieldType;
                            existing.Options = new List<string>(clone.Options);
                            existing.IsRequired = clone.IsRequired;
                            existing.IsActive = clone.IsActive;
                        }
                        else
                        {
                            if (clone.Id == Guid.Empty || _workingFields.Any(item => item.Id == clone.Id))
                            {
                                clone.Id = Guid.NewGuid();
                            }

                            _workingFields.Add(clone);
                        }
                    }

                    RefreshList(_workingFields.Count > 0 ? 0 : -1);
                    MessageBox.Show(
                        this,
                        Loc.Format("CustomFields.ImportedNotice", imported.Count),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            CommitEditorToCurrentField();
            using (var dialog = new SaveFileDialog
            {
                Filter = "XML Files (*.xml)|*.xml|All Files (*.*)|*.*",
                Title = Loc.Get("CustomFields.Export"),
                FileName = "bim-custom-fields.xml"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    CustomFieldXmlService.ExportToFile(_workingFields, dialog.FileName);
                    MessageBox.Show(
                        this,
                        Loc.Get("CustomFields.ExportedNotice"),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            CommitEditorToCurrentField();

            for (var index = 0; index < _workingFields.Count; index++)
            {
                var field = _workingFields[index];
                if (string.IsNullOrWhiteSpace(field.Name))
                {
                    RefreshList(index);
                    _nameTextBox.Focus();
                    MessageBox.Show(
                        this,
                        Loc.Get("CustomFields.NameRequired"),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                field.DisplayOrder = index + 1;
            }

            try
            {
                _database.SaveCustomFieldDefinitions(_workingFields);
                SavedFields = _database.GetCustomFieldDefinitions(activeOnly: false);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UpdateDetailCardVisibility()
        {
            var hasSelection = _selectedIndex >= 0 && _selectedIndex < _workingFields.Count;
            _emptySelectionLabel.Visible = !hasSelection;
            foreach (Control child in _detailCard.Controls)
            {
                if (!ReferenceEquals(child, _emptySelectionLabel))
                {
                    child.Visible = hasSelection;
                }
            }
        }

        private void UpdateActionButtonsState()
        {
            var hasSelection = _selectedIndex >= 0 && _selectedIndex < _workingFields.Count;
            _moveUpButton.Enabled = hasSelection && _selectedIndex > 0;
            _moveDownButton.Enabled = hasSelection && _selectedIndex < _workingFields.Count - 1;
            _deleteButton.Enabled = hasSelection;
            _exportButton.Enabled = _workingFields.Count > 0;
        }

        private void FieldsListBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _fieldsListBox.Items.Count)
            {
                return;
            }

            var field = _fieldsListBox.Items[e.Index] as CustomFieldDefinition;
            if (field == null)
            {
                return;
            }

            var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var bg = selected ? UiTheme.BrandSoft : UiTheme.Surface;
            var fg = field.IsActive
                ? (selected ? UiTheme.BrandDark : UiTheme.Ink)
                : UiTheme.Ink3;

            using (var bgBrush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }

            using (var borderPen = new Pen(UiTheme.Line))
            {
                e.Graphics.DrawLine(borderPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }

            var typeLabel = GetFieldTypeDisplay(field.FieldType);
            var badgeSize = TextRenderer.MeasureText(
                e.Graphics,
                typeLabel,
                UiTheme.MicroBoldFont,
                new Size(160, 20),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            var badgeWidth = Math.Min(132, Math.Max(48, badgeSize.Width + 12));
            var badgeRect = new Rectangle(
                e.Bounds.Right - badgeWidth - 8,
                e.Bounds.Top + (e.Bounds.Height - 18) / 2,
                badgeWidth,
                18);

            UiTheme.DrawPill(
                e.Graphics,
                badgeRect,
                typeLabel,
                selected ? UiTheme.BrandDark : UiTheme.Ink2,
                selected ? UiTheme.Surface : UiTheme.NeutralSoft,
                UiTheme.MicroBoldFont);

            var title = string.Format(
                "{0}. {1}{2}{3}",
                e.Index + 1,
                string.IsNullOrWhiteSpace(field.Name) ? Loc.Text("(Untitled)", "(ไม่มีชื่อ)") : field.Name,
                field.IsRequired ? " *" : string.Empty,
                field.IsActive ? string.Empty : Loc.Text(" (Off)", " (ปิด)"));

            var textRect = new Rectangle(
                e.Bounds.Left + 8,
                e.Bounds.Top + 2,
                Math.Max(20, badgeRect.Left - e.Bounds.Left - 14),
                e.Bounds.Height - 4);
            TextRenderer.DrawText(
                e.Graphics,
                title,
                selected ? UiTheme.EmphasizedFont : UiTheme.BodyFont,
                textRect,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static string GetFieldTypeDisplay(CustomFieldType type)
        {
            return Loc.Get("CustomFields.Type." + type);
        }
    }
}
