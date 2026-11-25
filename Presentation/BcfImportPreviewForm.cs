using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class BcfImportPreviewForm : Form
    {
        private readonly IList<BcfImportRow> _rows;
        private readonly Button _importButton;

        public IList<BcfImportRow> ImportableTopics { get; private set; }

        public BcfImportPreviewForm(IList<BcfImportRow> rows)
        {
            _rows = rows ?? throw new ArgumentNullException(nameof(rows));
            _importButton = new Button
            {
                Text = Loc.Text("Import valid topics", "นำเข้าหัวข้อที่ถูกต้อง"),
                AutoSize = true,
                Enabled = rows.Any(row => row.IsImportable)
            };

            Text = Loc.Text("BCF 2.1 Import Preview", "ตัวอย่างก่อนนำเข้า BCF 2.1");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1140;
            Height = 600;
            MinimumSize = new Size(860, 440);
            UiTheme.ApplyForm(this);
            BuildLayout();
        }

        private void BuildLayout()
        {
            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                Dock = DockStyle.Fill,
                MultiSelect = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                DataSource = _rows.ToList()
            };
            UiTheme.StyleDataGridView(grid);
            grid.Columns.Add(CreateColumn(Loc.Text("Topic", "หัวข้อ"), "RowNumber", 55));
            grid.Columns.Add(CreateColumn("BCF GUID", "TopicGuid", 220));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Title"), "Title", 190));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Status"), "Status", 88));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Priority"), "Priority", 80));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Assignee"), "Assignee", 115));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.DueDate"), "DueDate", 90));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Level"), "Level", 85));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Location"), "Location", 100));
            grid.Columns.Add(CreateColumn(Loc.Text("Elements", "ชิ้นงาน"), "ElementCount", 70));
            grid.Columns.Add(CreateColumn(Loc.Text("Result", "ผลลัพธ์"), "Result", 130));
            grid.Columns.Add(CreateColumn(Loc.Text("Details", "รายละเอียด"), "Details", 240));

            var summary = new Label
            {
                Dock = DockStyle.Top,
                Height = 38,
                Padding = new Padding(12, 8, 12, 6),
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink2,
                Font = UiTheme.SmallBoldFont,
                Text = BuildSummary(_rows),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var bottomPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(12, 10, 12, 10),
                BackColor = UiTheme.Surface,
                WrapContents = false
            };
            var cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Margin = new Padding(8, 0, 0, 0)
            };
            UiTheme.StyleActionButton(cancelButton);
            UiTheme.StylePrimaryButton(_importButton);
            _importButton.Click += ImportButton_Click;
            bottomPanel.Controls.Add(cancelButton);
            bottomPanel.Controls.Add(_importButton);

            Controls.Add(grid);
            Controls.Add(bottomPanel);
            Controls.Add(summary);
            CancelButton = cancelButton;
        }

        private static DataGridViewTextBoxColumn CreateColumn(
            string header,
            string property,
            int width)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                DataPropertyName = property,
                Width = width,
                SortMode = DataGridViewColumnSortMode.Automatic
            };
        }

        private static string BuildSummary(IList<BcfImportRow> rows)
        {
            var readyCount = rows.Count(row => row.IsImportable);
            var duplicateCount = rows.Count(row => string.Equals(
                row.Result,
                "Duplicate - skipped",
                StringComparison.Ordinal));
            var invalidCount = rows.Count(row => string.Equals(
                row.Result,
                "Invalid - skipped",
                StringComparison.Ordinal));
            return Loc.TextFormat(
                "Topics: {0}    Ready: {1}    Duplicate (will skip): {2}    Invalid (will skip): {3}",
                "หัวข้อทั้งหมด: {0}    พร้อมนำเข้า: {1}    รายการซ้ำ (ข้าม): {2}    ข้อมูลไม่สมบูรณ์ (ข้าม): {3}",
                rows.Count,
                readyCount,
                duplicateCount,
                invalidCount);
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            ImportableTopics = _rows
                .Where(row => row.IsImportable)
                .ToList();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
