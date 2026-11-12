using System;
using System.Drawing;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueEditorForm : Form
    {
        private readonly Issue _originalIssue;
        private readonly bool _isNewIssue;
        private readonly IssueSourceType _sourceType;
        private readonly string _sourceReference;
        private readonly string _viewpointReference;
        private readonly TextBox _titleTextBox;
        private readonly TextBox _descriptionTextBox;
        private readonly ComboBox _statusComboBox;
        private readonly ComboBox _priorityComboBox;
        private readonly TextBox _assigneeTextBox;
        private readonly DateTimePicker _dueDatePicker;
        private readonly TextBox _levelTextBox;
        private readonly TextBox _locationTextBox;

        public Issue ResultIssue { get; private set; }

        public IssueEditorForm(Issue issue = null)
            : this(issue, issue == null)
        {
        }

        internal IssueEditorForm(Issue issue, bool isNewIssue)
        {
            if (!isNewIssue && issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            _originalIssue = isNewIssue ? null : issue;
            _isNewIssue = isNewIssue;
            _sourceType = issue == null
                ? IssueSourceType.Manual
                : issue.SourceType;
            _sourceReference = issue == null
                ? string.Empty
                : issue.SourceReference;
            _viewpointReference = issue == null
                ? string.Empty
                : issue.ViewpointReference;
            _titleTextBox = new TextBox();
            _descriptionTextBox = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical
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
                DataSource = Enum.GetValues(typeof(IssuePriority))
            };
            _assigneeTextBox = new TextBox();
            _levelTextBox = new TextBox();
            _locationTextBox = new TextBox();
            _dueDatePicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false
            };

            Text = isNewIssue
                ? (_sourceType == IssueSourceType.Clash
                    ? "New Issue from Clash"
                    : "New Issue")
                : "Edit Issue";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 500);

            BuildLayout();
            LoadIssue(issue);
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 9,
                Padding = new Padding(12)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            AddField(layout, "Title", _titleTextBox, 0);
            AddField(layout, "Description", _descriptionTextBox, 1);
            AddField(layout, "Status", _statusComboBox, 2);
            AddField(layout, "Priority", _priorityComboBox, 3);
            AddField(layout, "Assignee", _assigneeTextBox, 4);
            AddField(layout, "Due date", _dueDatePicker, 5);
            AddField(layout, "Level", _levelTextBox, 6);
            AddField(layout, "Location", _locationTextBox, 7);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft
            };
            var saveButton = new Button
            {
                Text = "Save",
                AutoSize = true
            };
            var cancelButton = new Button
            {
                Text = "Cancel",
                AutoSize = true,
                DialogResult = DialogResult.Cancel
            };
            saveButton.Click += SaveButton_Click;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(saveButton);
            layout.Controls.Add(buttons, 1, 8);

            Controls.Add(layout);
            AcceptButton = saveButton;
            CancelButton = cancelButton;
        }

        private static void AddField(
            TableLayoutPanel layout,
            string labelText,
            Control control,
            int row)
        {
            var label = new Label
            {
                Text = labelText,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            control.Dock = DockStyle.Fill;
            layout.Controls.Add(label, 0, row);
            layout.Controls.Add(control, 1, row);
        }

        private void LoadIssue(Issue issue)
        {
            if (issue == null)
            {
                _statusComboBox.SelectedItem = IssueStatus.Open;
                _priorityComboBox.SelectedItem = IssuePriority.Normal;
                return;
            }

            _titleTextBox.Text = issue.Title;
            _descriptionTextBox.Text = issue.Description;
            _statusComboBox.SelectedItem = issue.Status;
            _priorityComboBox.SelectedItem = issue.Priority;
            _assigneeTextBox.Text = issue.Assignee;
            _levelTextBox.Text = issue.Level;
            _locationTextBox.Text = issue.Location;
            if (issue.DueDate.HasValue)
            {
                _dueDatePicker.Value = issue.DueDate.Value;
                _dueDatePicker.Checked = true;
            }
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            var title = _titleTextBox.Text;
            var description = _descriptionTextBox.Text;
            var status = (IssueStatus)_statusComboBox.SelectedItem;
            var priority = (IssuePriority)_priorityComboBox.SelectedItem;
            var assignee = _assigneeTextBox.Text;
            DateTime? dueDate = _dueDatePicker.Checked
                ? (DateTime?)_dueDatePicker.Value.Date
                : null;
            var level = _levelTextBox.Text;
            var location = _locationTextBox.Text;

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
                        location)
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
                        _originalIssue.IssueNumber);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (ArgumentException exception)
            {
                MessageBox.Show(
                    this,
                    exception.Message,
                    "Invalid Issue",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }
}
