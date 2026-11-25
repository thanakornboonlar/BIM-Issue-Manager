using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueExcelImportPreviewForm : Form
    {
        private readonly IList<IssueExcelImportRow> _rows;
        private readonly Button _importButton;
        private readonly Label _summaryLabel;

        public IList<Issue> ImportableIssues { get; private set; }

        public IssueExcelImportPreviewForm(IList<IssueExcelImportRow> rows)
        {
            _rows = rows ?? throw new ArgumentNullException(nameof(rows));
            _importButton = new Button
            {
                Text = Loc.Text("Import valid rows", "นำเข้าแถวที่ถูกต้อง"),
                AutoSize = true,
                Enabled = rows.Any(row => row.IsImportable)
            };
            _summaryLabel = new Label
            {
                AutoSize = true,
                Text = BuildSummary(rows),
                TextAlign = ContentAlignment.MiddleLeft
            };

            Text = Loc.Text("Excel Import Preview", "ตัวอย่างก่อนนำเข้า Excel");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1120;
            Height = 600;
            MinimumSize = new Size(840, 440);
            UiTheme.ApplyForm(this);
            BuildLayout();
        }

        private void BuildLayout()
        {
            var grid = CreatePreviewGrid();
            grid.DataSource = _rows.ToList();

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

            _summaryLabel.Dock = DockStyle.Top;
            _summaryLabel.Height = 38;
            _summaryLabel.Padding = new Padding(12, 8, 12, 6);
            _summaryLabel.BackColor = UiTheme.Surface;
            _summaryLabel.ForeColor = UiTheme.Ink2;
            _summaryLabel.Font = UiTheme.SmallBoldFont;

            Controls.Add(grid);
            Controls.Add(bottomPanel);
            Controls.Add(_summaryLabel);
            CancelButton = cancelButton;
        }

        private static DataGridView CreatePreviewGrid()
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
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            UiTheme.StyleDataGridView(grid);
            grid.Columns.Add(CreateColumn(Loc.Text("Row", "แถว"), "RowNumber", 55));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Title"), "Title", 180));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Status"), "Status", 85));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Priority"), "Priority", 80));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Assignee"), "Assignee", 110));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.DueDate"), "DueDate", 95));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Level"), "Level", 95));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Location"), "Location", 110));
            grid.Columns.Add(CreateColumn(Loc.Get("Grid.Source"), "SourceType", 80));
            grid.Columns.Add(CreateColumn(Loc.Text("Result", "ผลลัพธ์"), "Result", 150));
            grid.Columns.Add(CreateColumn(Loc.Text("Details", "รายละเอียด"), "Details", 280));
            return grid;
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

        private static string BuildSummary(IList<IssueExcelImportRow> rows)
        {
            var readyCount = rows.Count(row => row.IsImportable);
            var duplicateCount = rows.Count(row =>
                string.Equals(row.Result, "Duplicate source - skipped", StringComparison.Ordinal)
                || string.Equals(row.Result, "Duplicate - skipped", StringComparison.Ordinal));
            var invalidCount = rows.Count - readyCount - duplicateCount;
            return Loc.TextFormat(
                "Rows: {0}    Ready: {1}    Duplicate sources (will skip): {2}    Invalid: {3}",
                "แถวทั้งหมด: {0}    พร้อมนำเข้า: {1}    รายการซ้ำ (ข้าม): {2}    ข้อมูลไม่สมบูรณ์: {3}",
                rows.Count,
                readyCount,
                duplicateCount,
                invalidCount);
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            ImportableIssues = _rows
                .Where(row => row.IsImportable)
                .Select(row => row.Issue)
                .ToList();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
