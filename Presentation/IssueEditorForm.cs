using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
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
        private readonly IssueTemplate _template;
        private readonly IList<string> _knownWatchers;
        private readonly TextBox _titleTextBox;
        private readonly CheckBox _saveAsDraftCheckBox;
        private readonly TextBox _descriptionTextBox;
        private readonly ComboBox _typeComboBox;
        private readonly ComboBox _subtypeComboBox;
        private readonly ComboBox _statusComboBox;
        private readonly ComboBox _priorityComboBox;
        private readonly TextBox _assigneeTextBox;
        private readonly DateTimePicker _startDatePicker;
        private readonly DateTimePicker _dueDatePicker;
        private readonly TextBox _levelTextBox;
        private readonly TextBox _locationTextBox;
        private readonly ComboBox _rootCauseComboBox;
        private readonly TextBox _watchersTextBox;
        private readonly Button _pickWatchersButton;
        private readonly ListBox _imagesListBox;
        private readonly List<CapturedViewEntry> _capturedEntries = new List<CapturedViewEntry>();
        private IssueStatus _selectedStatus = IssueStatus.Open;
        private IssuePriority _selectedPriority = IssuePriority.Normal;
        private bool _suppressTypeEvents;

        public Issue ResultIssue { get; private set; }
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

        public IssueEditorForm(Issue issue = null)
            : this(issue, issue == null, null)
        {
        }

        internal IssueEditorForm(
            Issue issue,
            bool isNewIssue,
            string modelKey,
            IssueTemplate template = null,
            IEnumerable<string> knownWatchers = null)
            : this(issue, isNewIssue, modelKey, null, null, null, null, null, null, template, knownWatchers)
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
            IEnumerable<string> knownWatchers = null)
        {
            if (!isNewIssue && issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            _originalIssue = isNewIssue ? null : issue;
            _modelKey = modelKey;
            _isNewIssue = isNewIssue;
            _template = template;
            _knownWatchers = Issue.NormalizeWatchers(knownWatchers)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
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
            _titleTextBox = new TextBox();
            _saveAsDraftCheckBox = new CheckBox
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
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
            ClientSize = new Size(720, 790);
            UiTheme.ApplyForm(this);

            BuildLayout();
            LoadIssue(issue);
            if (initialSnapshot != null || initialViewpoint != null)
            {
                _capturedEntries.Add(new CapturedViewEntry(initialSnapshot, initialViewpoint));
                _imagesListBox.Items.Add(
                    Loc.Text("Picked pin view - ", "มุมมองจุดปักหมุด - ")
                        + Loc.FormatLocalDateTime(DateTime.Now));
            }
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

            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.Controls.Add(CreateHeaderBar(), 0, 0);
            root.Controls.Add(CreateBodyPanel(), 0, 1);
            root.Controls.Add(CreateFooterBar(saveButton, cancelButton), 0, 2);

            Controls.Add(root);
            AcceptButton = saveButton;
            CancelButton = cancelButton;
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
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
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
                    CreateFieldBlock(Loc.Get("Editor.FieldAssignee"), _assigneeTextBox, new Padding(0, 2, 8, 2)),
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
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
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

        private void PickWatchersButton_Click(object sender, EventArgs e)
        {
            var currentWatchers = new HashSet<string>(
                Issue.ParseWatchersText(_watchersTextBox.Text),
                StringComparer.OrdinalIgnoreCase);
            var candidates = Issue.NormalizeWatchers(_knownWatchers.Concat(currentWatchers))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var menu = new ContextMenuStrip { Font = UiTheme.BodyFont, ShowImageMargin = true };
            if (candidates.Count == 0)
            {
                var emptyItem = new ToolStripMenuItem(Loc.Text("No team names found yet — type names above.", "ยังไม่มีรายชื่อในโปรเจกต์ — พิมพ์ชื่อในช่องด้านซ้ายได้โดยตรง"))
                {
                    Enabled = false
                };
                menu.Items.Add(emptyItem);
            }
            else
            {
                foreach (var candidate in candidates)
                {
                    var name = candidate;
                    var item = new ToolStripMenuItem(name)
                    {
                        Checked = currentWatchers.Contains(name),
                        CheckOnClick = true
                    };
                    item.CheckedChanged += (s, args) =>
                    {
                        var updated = new HashSet<string>(
                            Issue.ParseWatchersText(_watchersTextBox.Text),
                            StringComparer.OrdinalIgnoreCase);
                        if (item.Checked)
                        {
                            updated.Add(name);
                        }
                        else
                        {
                            updated.Remove(name);
                        }

                        var ordered = Issue.NormalizeWatchers(
                            Issue.ParseWatchersText(_watchersTextBox.Text)
                                .Where(updated.Contains)
                                .Concat(updated));
                        _watchersTextBox.Text = string.Join("; ", ordered);
                    };
                    menu.Items.Add(item);
                }
            }

            menu.Closed += (s, args) => menu.Dispose();
            menu.Show(_pickWatchersButton, new Point(0, _pickWatchersButton.Height));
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
                foreach (var entry in _capturedEntries)
                {
                    entry.Dispose();
                }

                _capturedEntries.Clear();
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
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            // ComboBox selections bound through DataSource are reset when the
            // control handle is created, so apply them once the form is loaded.
            _statusComboBox.SelectedItem = _selectedStatus;
            _priorityComboBox.SelectedItem = _selectedPriority;
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            var title = _titleTextBox.Text;
            var description = _descriptionTextBox.Text;
            var status = _statusComboBox.SelectedItem is IssueStatus
                ? (IssueStatus)_statusComboBox.SelectedItem
                : _selectedStatus;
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
                MessageBox.Show(
                    this,
                    Loc.Get("Editor.DateRangeInvalid"),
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
            var isPublished = !_saveAsDraftCheckBox.Checked;
            var watchers = Issue.ParseWatchersText(_watchersTextBox.Text);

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
                        watchers)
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
                        watchers);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (ArgumentException exception)
            {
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
