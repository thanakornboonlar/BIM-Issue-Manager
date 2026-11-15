using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class DashboardForm : Form
    {
        private static readonly Color[] AssigneeColors =
        {
            Color.FromArgb(0x0F, 0x6C, 0xBD),
            Color.FromArgb(0x0E, 0x74, 0x90),
            Color.FromArgb(0xB4, 0x53, 0x09),
            Color.FromArgb(0x15, 0x80, 0x3D),
            Color.FromArgb(0x6D, 0x28, 0xD9),
            Color.FromArgb(0x94, 0xA3, 0xB8)
        };

        private readonly IList<Issue> _issues;

        public DashboardForm(IList<Issue> issues)
        {
            _issues = issues ?? throw new ArgumentNullException(nameof(issues));

            Text = "BIM Issue Manager - Dashboard";
            StartPosition = FormStartPosition.CenterParent;
            Width = 1120;
            Height = 680;
            MinimumSize = new Size(860, 560);
            UiTheme.ApplyForm(this);

            BuildLayout();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 12, 16, 16),
                RowCount = 3
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            root.Controls.Add(CreateHeader(), 0, 0);
            root.Controls.Add(CreateKpiRow(), 0, 1);
            root.Controls.Add(CreateChartsRow(), 0, 2);
            Controls.Add(root);
        }

        private Control CreateHeader()
        {
            var header = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var titles = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            titles.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            titles.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            titles.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                Text = "Dashboard",
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);
            titles.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = "All saved issues · not affected by the list filters",
                TextAlign = ContentAlignment.TopLeft
            }, 0, 1);

            var total = new PillLabel
            {
                Margin = new Padding(0, 14, 2, 0)
            };
            total.SetPill(
                string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} issues",
                    _issues.Count),
                UiTheme.Ink2,
                UiTheme.NeutralSoft);

            header.Controls.Add(titles, 0, 0);
            header.Controls.Add(total, 1, 0);
            return header;
        }

        private Control CreateKpiRow()
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 5,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 0, 12),
                RowCount = 1
            };
            for (var index = 0; index < 5; index++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
            }

            var overdue = _issues.Count(IsOverdue);
            row.Controls.Add(CreateKpiCard(
                "Total issues",
                _issues.Count,
                "all saved issues",
                UiTheme.Ink), 0, 0);
            row.Controls.Add(CreateKpiCard(
                "Open",
                _issues.Count(issue => issue.Status == IssueStatus.Open),
                "waiting to start",
                UiTheme.Info), 1, 0);
            row.Controls.Add(CreateKpiCard(
                "In progress",
                _issues.Count(issue => issue.Status == IssueStatus.InProgress),
                "being worked on",
                UiTheme.Warn), 2, 0);
            row.Controls.Add(CreateKpiCard(
                "Resolved",
                _issues.Count(issue => issue.Status == IssueStatus.Resolved),
                "ready to verify",
                UiTheme.Success), 3, 0);
            row.Controls.Add(CreateKpiCard(
                "Overdue",
                overdue,
                "before today, not closed",
                UiTheme.Danger), 4, 0);
            return row;
        }

        private static Control CreateKpiCard(
            string caption,
            int value,
            string detail,
            Color valueColor)
        {
            var card = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14, 10, 12, 10)
            };
            card.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(UiTheme.CreateFieldCaption(caption), 0, 0);
            layout.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.MetricFont,
                ForeColor = valueColor,
                Text = value.ToString(CultureInfo.CurrentCulture),
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 1);
            layout.Controls.Add(new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = detail,
                TextAlign = ContentAlignment.TopLeft
            }, 0, 2);
            card.Controls.Add(layout);
            return card;
        }

        private Control CreateChartsRow()
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            for (var index = 0; index < 4; index++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            }

            row.Controls.Add(CreateChartCard(
                "By status",
                BuildStatusSlices()), 0, 0);
            row.Controls.Add(CreateChartCard(
                "By priority",
                BuildPrioritySlices()), 1, 0);
            row.Controls.Add(CreateChartCard(
                "By assignee",
                BuildAssigneeSlices()), 2, 0);
            row.Controls.Add(CreateChartCard(
                "By root cause",
                BuildRootCauseSlices()), 3, 0);
            return row;
        }

        private static Control CreateChartCard(
            string title,
            IList<DashboardSlice> slices)
        {
            var card = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(12, 10, 12, 10)
            };
            card.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Text = title,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);
            layout.Controls.Add(new DashboardDonutChart(slices), 0, 1);
            layout.Controls.Add(CreateLegend(slices), 0, 2);
            card.Controls.Add(layout);
            return card;
        }

        private static Control CreateLegend(IList<DashboardSlice> slices)
        {
            var legend = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 8, 0, 0),
                RowCount = Math.Max(1, slices.Count)
            };
            legend.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 14));
            legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            legend.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var index = 0; index < Math.Max(1, slices.Count); index++)
            {
                legend.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            }

            if (slices.Count == 0)
            {
                legend.Controls.Add(new Label
                {
                    AutoSize = true,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Ink3,
                    Text = "No issues to chart"
                }, 1, 0);
                return legend;
            }

            for (var index = 0; index < slices.Count; index++)
            {
                var slice = slices[index];
                var marker = new Panel
                {
                    BackColor = slice.Color,
                    Height = 8,
                    Margin = new Padding(2, 6, 4, 6),
                    Width = 8
                };
                legend.Controls.Add(marker, 0, index);
                legend.Controls.Add(new Label
                {
                    AutoEllipsis = true,
                    AutoSize = false,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Ink2,
                    Text = slice.Label,
                    TextAlign = ContentAlignment.MiddleLeft
                }, 1, index);
                legend.Controls.Add(new Label
                {
                    AutoSize = true,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink,
                    Text = slice.Count.ToString(CultureInfo.CurrentCulture),
                    TextAlign = ContentAlignment.MiddleRight
                }, 2, index);
            }

            return legend;
        }

        private IList<DashboardSlice> BuildStatusSlices()
        {
            return new List<DashboardSlice>
            {
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Open),
                    _issues.Count(issue => issue.Status == IssueStatus.Open),
                    UiTheme.Info),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.InProgress),
                    _issues.Count(issue => issue.Status == IssueStatus.InProgress),
                    UiTheme.Warn),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Resolved),
                    _issues.Count(issue => issue.Status == IssueStatus.Resolved),
                    UiTheme.Success),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Closed),
                    _issues.Count(issue => issue.Status == IssueStatus.Closed),
                    Color.FromArgb(0x94, 0xA3, 0xB8))
            };
        }

        private IList<DashboardSlice> BuildPrioritySlices()
        {
            return new List<DashboardSlice>
            {
                new DashboardSlice(
                    IssuePriority.Critical.ToString(),
                    _issues.Count(issue => issue.Priority == IssuePriority.Critical),
                    UiTheme.Danger),
                new DashboardSlice(
                    IssuePriority.High.ToString(),
                    _issues.Count(issue => issue.Priority == IssuePriority.High),
                    UiTheme.Warn),
                new DashboardSlice(
                    IssuePriority.Normal.ToString(),
                    _issues.Count(issue => issue.Priority == IssuePriority.Normal),
                    Color.FromArgb(0x64, 0x74, 0x8B)),
                new DashboardSlice(
                    IssuePriority.Low.ToString(),
                    _issues.Count(issue => issue.Priority == IssuePriority.Low),
                    Color.FromArgb(0x94, 0xA3, 0xB8))
            };
        }

        private IList<DashboardSlice> BuildAssigneeSlices()
        {
            return BuildGroupedSlices(issue => issue.Assignee, "Unassigned");
        }

        private IList<DashboardSlice> BuildRootCauseSlices()
        {
            return BuildGroupedSlices(issue => issue.RootCause, "Unspecified");
        }

        private IList<DashboardSlice> BuildGroupedSlices(
            Func<Issue, string> keySelector,
            string fallbackLabel)
        {
            var groups = _issues
                .GroupBy(
                    issue =>
                    {
                        var value = keySelector(issue);
                        return string.IsNullOrWhiteSpace(value)
                            ? fallbackLabel
                            : value.Trim();
                    },
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Name = group.Key,
                    Count = group.Count()
                })
                .OrderByDescending(group => group.Count)
                .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var slices = new List<DashboardSlice>();
            for (var index = 0; index < groups.Count && index < 5; index++)
            {
                slices.Add(new DashboardSlice(
                    groups[index].Name,
                    groups[index].Count,
                    AssigneeColors[index % AssigneeColors.Length]));
            }

            if (groups.Count > 5)
            {
                slices.Add(new DashboardSlice(
                    "Other",
                    groups.Skip(5).Sum(group => group.Count),
                    AssigneeColors[AssigneeColors.Length - 1]));
            }

            return slices;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Resolved
                && issue.Status != IssueStatus.Closed;
        }
    }

    internal sealed class DashboardSlice
    {
        public string Label { get; private set; }
        public int Count { get; private set; }
        public Color Color { get; private set; }

        public DashboardSlice(string label, int count, Color color)
        {
            Label = label;
            Count = count;
            Color = color;
        }
    }

    internal sealed class DashboardDonutChart : Control
    {
        private const float RingThickness = 18f;
        private readonly IList<DashboardSlice> _slices;

        public DashboardDonutChart(IEnumerable<DashboardSlice> slices)
        {
            _slices = slices.ToList();
            BackColor = UiTheme.Surface;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
            ResizeRedraw = true;
            MinimumSize = new Size(120, 120);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var total = _slices.Sum(slice => slice.Count);
            var diameter = Math.Min(ClientSize.Width, ClientSize.Height)
                - (int)(RingThickness * 2) - 12;
            if (diameter <= 0)
            {
                return;
            }

            var bounds = new Rectangle(
                (ClientSize.Width - diameter) / 2,
                (ClientSize.Height - diameter) / 2,
                diameter,
                diameter);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using (var track = new Pen(
                Color.FromArgb(0xEE, 0xF1, 0xF5),
                RingThickness))
            {
                e.Graphics.DrawEllipse(track, bounds);
            }

            if (total > 0)
            {
                var startAngle = -90f;
                var positive = _slices.Where(slice => slice.Count > 0).ToList();
                for (var index = 0; index < positive.Count; index++)
                {
                    var slice = positive[index];
                    var sweep = 360f * slice.Count / total;
                    using (var pen = new Pen(slice.Color, RingThickness))
                    {
                        pen.StartCap = LineCap.Flat;
                        pen.EndCap = LineCap.Flat;
                        e.Graphics.DrawArc(
                            pen,
                            bounds,
                            startAngle + 1.5f,
                            Math.Max(1f, sweep - 3f));
                    }

                    startAngle += sweep;
                }
            }

            var centerBounds = new Rectangle(
                bounds.X,
                bounds.Y + (bounds.Height / 2) - 22,
                bounds.Width,
                44);
            TextRenderer.DrawText(
                e.Graphics,
                total.ToString(CultureInfo.CurrentCulture),
                UiTheme.MetricFont,
                centerBounds,
                UiTheme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(
                e.Graphics,
                "issues",
                UiTheme.SmallFont,
                new Rectangle(centerBounds.X, centerBounds.Bottom - 4, centerBounds.Width, 18),
                UiTheme.Ink3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
        }
    }
}
