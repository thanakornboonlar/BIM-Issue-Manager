using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Excel;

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
                Text = "Import valid rows",
                AutoSize = true,
                Enabled = rows.Any(row => row.IsImportable)
            };
            _summaryLabel = new Label
            {
                AutoSize = true,
                Text = BuildSummary(rows),
                TextAlign = ContentAlignment.MiddleLeft
            };

            Text = "Excel Import Preview";
            StartPosition = FormStartPosition.CenterParent;
            Width = 1080;
            Height = 580;
            MinimumSize = new Size(800, 420);
            BuildLayout();
        }

        private void BuildLayout()
        {
            var grid = CreatePreviewGrid();
            grid.DataSource = _rows.ToList();

            var bottomPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(6),
                WrapContents = false
            };
            var cancelButton = new Button
            {
                Text = "Cancel",
                AutoSize = true,
                DialogResult = DialogResult.Cancel
            };
            _importButton.Click += ImportButton_Click;
            bottomPanel.Controls.Add(cancelButton);
            bottomPanel.Controls.Add(_importButton);

            _summaryLabel.Dock = DockStyle.Top;
            _summaryLabel.Height = 36;
            _summaryLabel.Padding = new Padding(8, 0, 0, 0);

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
            grid.Columns.Add(CreateColumn("Row", "RowNumber", 55));
            grid.Columns.Add(CreateColumn("Title", "Title", 180));
            grid.Columns.Add(CreateColumn("Status", "Status", 85));
            grid.Columns.Add(CreateColumn("Priority", "Priority", 80));
            grid.Columns.Add(CreateColumn("Assignee", "Assignee", 110));
            grid.Columns.Add(CreateColumn("Due date", "DueDate", 95));
            grid.Columns.Add(CreateColumn("Level", "Level", 95));
            grid.Columns.Add(CreateColumn("Location", "Location", 110));
            grid.Columns.Add(CreateColumn("Source", "SourceType", 80));
            grid.Columns.Add(CreateColumn("Result", "Result", 150));
            grid.Columns.Add(CreateColumn("Details", "Details", 280));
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
                string.Equals(
                    row.Result,
                    "Duplicate source - skipped",
                    StringComparison.Ordinal));
            var invalidCount = rows.Count - readyCount - duplicateCount;
            return string.Format(
                "Rows: {0}    Ready: {1}    Duplicate sources (will skip): {2}    Invalid: {3}",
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
