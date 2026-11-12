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
                new[] { new DashboardCountRow("Past due and unresolved", overdueCount) }));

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
            var page = new TabPage(title);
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
            grid.DataSource = rows.ToList();
            page.Controls.Add(grid);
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
}
