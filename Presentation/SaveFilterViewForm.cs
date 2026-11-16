using System;
using System.Drawing;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SaveFilterViewForm : Form
    {
        private readonly SavedFilterView _workingView;
        private readonly TextBox _nameTextBox;
        private readonly ComboBox _iconComboBox;
        private readonly Button _saveButton;
        private readonly Button _cancelButton;

        public SavedFilterView ResultView { get; private set; }

        public SaveFilterViewForm(SavedFilterView workingView, string criteriaSummary)
        {
            _workingView = (workingView ?? throw new ArgumentNullException(nameof(workingView))).Clone();

            Text = Loc.Get("Views.DialogTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 320);
            Icon = UiTheme.GetAppIcon();

            _nameTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                MaxLength = 80,
                Text = _workingView.Name ?? string.Empty
            };

            _iconComboBox = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _iconComboBox.Items.AddRange(new object[]
            {
                "★",
                "⚑",
                "◆",
                "●",
                "✎",
                "⏰",
                "⚡",
                "✓"
            });
            _iconComboBox.SelectedIndex = 0;

            _saveButton = new Button
            {
                Text = Loc.Get("Common.Save"),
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

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_saveButton);
            UiTheme.StyleActionButton(_cancelButton);
            UiTheme.StyleInput(_nameTextBox);
            UiTheme.StyleInput(_iconComboBox);

            BuildLayout(criteriaSummary);
            AcceptButton = _saveButton;
            CancelButton = _cancelButton;
        }

        private void BuildLayout(string criteriaSummary)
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
                Padding = new Padding(16, 10, 16, 10),
                Height = 58
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Views.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Views.Subheading"),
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
                RowCount = 6,
                Padding = new Padding(16, 12, 16, 12)
            };
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var nameCap = UiTheme.CreateFieldCaption(Loc.Get("Views.NamePrompt"));
            nameCap.Height = 18;
            body.Controls.Add(nameCap, 0, 0);
            body.Controls.Add(_nameTextBox, 0, 1);

            var iconCap = UiTheme.CreateFieldCaption(Loc.Get("Views.IconLabel"));
            iconCap.Height = 18;
            body.Controls.Add(iconCap, 0, 2);
            body.Controls.Add(_iconComboBox, 0, 3);

            var criteriaCap = UiTheme.CreateFieldCaption(Loc.Get("Views.CriteriaPreview"));
            criteriaCap.Height = 18;
            body.Controls.Add(criteriaCap, 0, 4);

            var summaryBox = new Label
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 6, 8, 6),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = string.IsNullOrWhiteSpace(criteriaSummary) ? "-" : criteriaSummary,
                UseMnemonic = false
            };
            body.Controls.Add(summaryBox, 0, 5);
            root.Controls.Add(body, 0, 1);

            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 50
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
            footerRight.Controls.Add(_saveButton);
            footerRight.Controls.Add(_cancelButton);
            footer.Controls.Add(footerRight);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            var name = (_nameTextBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(
                    this,
                    Loc.Get("Views.NameRequired"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                _nameTextBox.Focus();
                return;
            }

            _workingView.Name = name;
            _workingView.IconTag = _iconComboBox.SelectedItem != null
                ? _iconComboBox.SelectedItem.ToString()
                : "★";
            ResultView = _workingView;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
