using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public enum ReportScope
    {
        Filtered = 0,
        Selected = 1,
        AllPublished = 2
    }

    public enum ReportTemplateStyle
    {
        FullPackage = 0,
        MeetingCards = 1,
        ExecutiveSummary = 2
    }

    public sealed class ReportOptions
    {
        public ReportScope Scope { get; set; } = ReportScope.Filtered;
        public ReportTemplateStyle Template { get; set; } = ReportTemplateStyle.FullPackage;
        public bool Landscape { get; set; }
        public string ProjectName { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;
        public string DocumentCode { get; set; } = string.Empty;
        public string PreparedBy { get; set; } = string.Empty;
        public string LogoPath { get; set; } = string.Empty;
        public bool IncludeImages { get; set; } = true;
        public bool IncludeBeforeAfterImages { get; set; }
        public bool IncludeCustomFields { get; set; } = true;
        public bool IncludeComments { get; set; } = true;
        public bool IncludeAttachments { get; set; } = true;
        public bool IncludeDrafts { get; set; }
    }

    internal sealed class ReportIssueItem
    {
        public Issue Issue { get; }
        public byte[] PrimaryImageBytes { get; }
        public byte[] SecondaryImageBytes { get; }
        public IList<KeyValuePair<string, string>> CustomFieldValues { get; }
        public IssueComment LatestComment { get; }
        public IList<IssueAttachment> Attachments { get; }
        public string AssigneeDisplay { get; }

        public ReportIssueItem(
            Issue issue,
            byte[] primaryImageBytes,
            IList<KeyValuePair<string, string>> customFieldValues,
            IssueComment latestComment,
            IList<IssueAttachment> attachments,
            string assigneeDisplay = null,
            byte[] secondaryImageBytes = null)
        {
            Issue = issue ?? throw new ArgumentNullException(nameof(issue));
            PrimaryImageBytes = primaryImageBytes;
            SecondaryImageBytes = secondaryImageBytes;
            CustomFieldValues = customFieldValues ?? new List<KeyValuePair<string, string>>();
            LatestComment = latestComment;
            Attachments = attachments ?? new List<IssueAttachment>();
            AssigneeDisplay = assigneeDisplay ?? (issue.Assignee ?? string.Empty);
        }
    }

    internal sealed class ReportDataSet
    {
        public IList<ReportIssueItem> Items { get; }
        public int TotalCount => Items.Count;
        public int OpenCount { get; }
        public int InProgressCount { get; }
        public int PendingCount { get; }
        public int InReviewCount { get; }
        public int ResolvedOrClosedCount { get; }
        public int OverdueCount { get; }

        public ReportDataSet(IList<ReportIssueItem> items)
        {
            Items = items ?? new List<ReportIssueItem>();
            var today = DateTime.Today;
            foreach (var item in Items)
            {
                var issue = item.Issue;
                switch (issue.Status)
                {
                    case IssueStatus.Open:
                        OpenCount++;
                        break;
                    case IssueStatus.InProgress:
                        InProgressCount++;
                        break;
                    case IssueStatus.Pending:
                        PendingCount++;
                        break;
                    case IssueStatus.InReview:
                        InReviewCount++;
                        break;
                    case IssueStatus.Closed:
                        ResolvedOrClosedCount++;
                        break;
                }

                if (issue.DueDate.HasValue
                    && issue.DueDate.Value.Date < today
                    && issue.Status != IssueStatus.Closed)
                {
                    OverdueCount++;
                }
            }
        }
    }
}
