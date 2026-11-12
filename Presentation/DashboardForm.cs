using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class DashboardForm : Form
    {
        private readonly IList<Issue> _issues;

        public DashboardForm(IList<Issue> issues)
        {
            _issues = issues ?? throw new ArgumentNullException(nameof(issues));

            Text = "BIM Issue Manager - Dashboard";
            StartPosition = FormStartPosition.CenterParent;
            Width = 720;
            Height = 520;
            MinimumSize = new Size(560, 400);

            BuildLayout();
        }

        private void BuildLayout()
        {
            var overdueCount = _issues.Count(IsOverdue);
            var summary = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 72,
                Padding = new Padding(12),
                WrapContents = false
            };
            summary.Controls.Add(CreateSummaryLabel("Total issues", _issues.Count));
            summary.Controls.Add(CreateSummaryLabel("Overdue", overdueCount));

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(10, 4)
            };
            tabs.TabPages.Add(CreateCountPage(
                "Status",
                Enum.GetValues(typeof(IssueStatus))
                    .Cast<IssueStatus>()
                    .Select(status => new DashboardCountRow(
                        IssueStatusDisplay.GetDisplayName(status),
                        _issues.Count(issue => issue.Status == status)))));
            tabs.TabPages.Add(CreateCountPage(
                "Priority",
                Enum.GetValues(typeof(IssuePriority))
                    .Cast<IssuePriority>()
                    .Select(priority => new DashboardCountRow(
                        priority.ToString(),
                        _issues.Count(issue => issue.Priority == priority)))));
            tabs.TabPages.Add(CreateCountPage(
                "Assignee",
                GetAssigneeCounts()));
            tabs.TabPages.Add(CreateCountPage(
                "Overdue",
                new[]
                {
                    new DashboardCountRow("Overdue", overdueCount),
                    new DashboardCountRow("Not overdue", _issues.Count - overdueCount)
                }));

            Controls.Add(tabs);
            Controls.Add(summary);
        }

        private IEnumerable<DashboardCountRow> GetAssigneeCounts()
        {
            var groups = _issues
                .GroupBy(
                    issue => string.IsNullOrWhiteSpace(issue.Assignee)
                        ? "Unassigned"
                        : issue.Assignee.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => new DashboardCountRow(group.Key, group.Count()))
                .OrderBy(row => row.Category, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return groups;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Resolved
                && issue.Status != IssueStatus.Closed;
        }

        private static Label CreateSummaryLabel(string title, int count)
        {
            return new Label
            {
                AutoSize = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(10),
                Text = string.Format("{0}: {1}", title, count),
                TextAlign = ContentAlignment.MiddleCenter
            };
        }

        private static TabPage CreateCountPage(
            string title,
            IEnumerable<DashboardCountRow> rows)
        {
            var countRows = rows.ToList();
            var page = new TabPage(title);
            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                Size = new Size(640, 380),
                Panel1MinSize = 150,
                Panel2MinSize = 180,
                SplitterDistance = 240
            };
            var pieChart = new DashboardPieChart(countRows);
            splitContainer.Panel1.Controls.Add(pieChart);

            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                Dock = DockStyle.Fill,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "SliceColor",
                HeaderText = string.Empty,
                Width = 32,
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = title,
                DataPropertyName = "Category",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Count",
                DataPropertyName = "Count",
                Width = 100,
                SortMode = DataGridViewColumnSortMode.Automatic
            });
            grid.CellPainting += (sender, args) =>
            {
                if (args.RowIndex < 0
                    || args.ColumnIndex < 0
                    || grid.Columns[args.ColumnIndex].Name != "SliceColor")
                {
                    return;
                }

                args.PaintBackground(args.ClipBounds, true);
                var row = grid.Rows[args.RowIndex].DataBoundItem as DashboardCountRow;
                if (row == null)
                {
                    return;
                }

                var color = pieChart.GetSliceColor(row);
                var markerSize = Math.Min(14, Math.Min(args.CellBounds.Width, args.CellBounds.Height) - 6);
                if (markerSize > 0)
                {
                    var marker = new Rectangle(
                        args.CellBounds.Left + (args.CellBounds.Width - markerSize) / 2,
                        args.CellBounds.Top + (args.CellBounds.Height - markerSize) / 2,
                        markerSize,
                        markerSize);
                    using (var brush = new SolidBrush(color))
                    {
                        args.Graphics.FillEllipse(brush, marker);
                    }
                }

                args.Handled = true;
            };
            grid.DataSource = countRows;
            splitContainer.Panel2.Controls.Add(grid);
            page.Controls.Add(splitContainer);
            return page;
        }
    }

    internal sealed class DashboardCountRow
    {
        public string Category { get; private set; }
        public int Count { get; private set; }

        public DashboardCountRow(string category, int count)
        {
            Category = category;
            Count = count;
        }
    }

    internal sealed class DashboardPieChart : Control
    {
        private static readonly Color[] SliceColors =
        {
            Color.FromArgb(52, 120, 198),
            Color.FromArgb(237, 125, 49),
            Color.FromArgb(112, 173, 71),
            Color.FromArgb(165, 105, 189),
            Color.FromArgb(237, 194, 66),
            Color.FromArgb(76, 174, 178),
            Color.FromArgb(214, 90, 90),
            Color.FromArgb(120, 130, 140)
        };

        private readonly IList<DashboardCountRow> _rows;

        public DashboardPieChart(IEnumerable<DashboardCountRow> rows)
        {
            _rows = rows.ToList();
            BackColor = SystemColors.Window;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        public static Color GetSliceColor(int index)
        {
            return SliceColors[index % SliceColors.Length];
        }

        public Color GetSliceColor(DashboardCountRow row)
        {
            return GetSliceColor(_rows.IndexOf(row));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var total = _rows.Sum(row => row.Count);
            if (total <= 0)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    "No issues to chart",
                    Font,
                    ClientRectangle,
                    SystemColors.GrayText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            var diameter = Math.Min(ClientSize.Width, ClientSize.Height) - 32;
            if (diameter <= 0)
            {
                return;
            }

            var pieBounds = new Rectangle(
                (ClientSize.Width - diameter) / 2,
                (ClientSize.Height - diameter) / 2,
                diameter,
                diameter);
            e.Graphics.SmoothingMode =
                System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var startAngle = -90f;
            var remainingAngle = 360f;
            var positiveRows = _rows.Where(row => row.Count > 0).ToList();
            for (var index = 0; index < positiveRows.Count; index++)
            {
                var row = positiveRows[index];
                var sweepAngle = index == positiveRows.Count - 1
                    ? remainingAngle
                    : 360f * row.Count / total;
                using (var brush = new SolidBrush(GetSliceColor(_rows.IndexOf(row))))
                {
                    e.Graphics.FillPie(brush, pieBounds, startAngle, sweepAngle);
                }

                using (var pen = new Pen(BackColor, 2))
                {
                    e.Graphics.DrawPie(pen, pieBounds, startAngle, sweepAngle);
                }

                startAngle += sweepAngle;
                remainingAngle -= sweepAngle;
            }

            using (var pen = new Pen(SystemColors.Window, 2))
            {
                e.Graphics.DrawEllipse(pen, pieBounds);
            }
        }
    }
}
