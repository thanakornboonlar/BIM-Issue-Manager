using System;

namespace BIMIssueManager.AddIn.Domain
{
    public enum TeamActivityKind
    {
        Created = 0,
        StatusChanged = 1,
        CommentAdded = 2,
        Updated = 3
    }

    public enum IssueUnreadBadgeKind
    {
        None = 0,
        NewIssue = 1,
        StatusUpdated = 2,
        CommentAdded = 3
    }

    public sealed class TeamActivityItem
    {
        public Guid ActivityId { get; set; }
        public Guid IssueId { get; set; }
        public long IssueNumber { get; set; }
        public string IssueDisplayId { get; set; } = string.Empty;
        public string IssueTitle { get; set; } = string.Empty;
        public IssueStatus CurrentStatus { get; set; }
        public IssuePriority CurrentPriority { get; set; }
        public TeamActivityKind Kind { get; set; }
        public string Actor { get; set; } = string.Empty;
        public DateTime OccurredAtUtc { get; set; }
        public string PreviousStatus { get; set; } = string.Empty;
        public string NewStatus { get; set; } = string.Empty;
        public string CommentBody { get; set; } = string.Empty;
        public string ChangedFieldsSummary { get; set; } = string.Empty;
    }

    public sealed class IssueLatestActivitySummary
    {
        public Guid IssueId { get; set; }
        public TeamActivityKind Kind { get; set; }
        public string Actor { get; set; } = string.Empty;
        public DateTime OccurredAtUtc { get; set; }
        public string PreviousStatus { get; set; } = string.Empty;
        public string NewStatus { get; set; } = string.Empty;
        public string CommentBody { get; set; } = string.Empty;
    }
}
