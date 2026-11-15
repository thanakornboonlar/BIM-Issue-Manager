using System;
using System.Globalization;

namespace BIMIssueManager.AddIn.Domain
{
    public enum IssueStatus
    {
        Open,
        InProgress,
        Resolved,
        Closed
    }

    internal static class IssueStatusDisplay
    {
        internal static string GetDisplayName(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open: return "Open";
                case IssueStatus.InProgress: return "In Progress";
                case IssueStatus.Resolved: return "Resolved";
                case IssueStatus.Closed: return "Closed";
                default: throw new ArgumentOutOfRangeException(nameof(status));
            }
        }
    }

    public enum IssuePriority
    {
        Low,
        Normal,
        High,
        Critical
    }

    public enum IssueSourceType
    {
        Manual,
        Clash,
        Bcf,
        Viewpoint
    }

    public sealed class Issue
    {
        public Guid Id { get; }
        public long IssueNumber { get; private set; }
        public string DisplayId
        {
            get
            {
                return IssueNumber <= 0
                    ? string.Empty
                    : "ISSUE-" + IssueNumber.ToString("D3", CultureInfo.InvariantCulture);
            }
        }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public IssueStatus Status { get; private set; }
        public IssuePriority Priority { get; private set; }
        public string Assignee { get; private set; }
        public DateTime? DueDate { get; private set; }
        public string Level { get; private set; }
        public string Location { get; private set; }
        public DateTime CreatedAtUtc { get; }
        public DateTime UpdatedAtUtc { get; private set; }
        public IssueSourceType SourceType { get; private set; }
        public string SourceReference { get; private set; }
        public string ViewpointReference { get; private set; }

        public Issue(
            string title,
            string description = null,
            IssueStatus status = IssueStatus.Open,
            IssuePriority priority = IssuePriority.Normal,
            string assignee = null,
            IssueSourceType sourceType = IssueSourceType.Manual,
            string sourceReference = null,
            string viewpointReference = null,
            DateTime? dueDate = null,
            string level = null,
            string location = null)
        {
            Id = Guid.NewGuid();
            CreatedAtUtc = DateTime.UtcNow;
            UpdatedAtUtc = CreatedAtUtc;
            SetValues(title, description, status, priority, assignee);
            SetSource(sourceType, sourceReference);
            SetViewpointReference(viewpointReference);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level, location);
        }

        internal Issue(
            Guid id,
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee,
            DateTime createdAtUtc,
            DateTime updatedAtUtc,
            IssueSourceType sourceType = IssueSourceType.Manual,
            string sourceReference = null,
            string viewpointReference = null,
            DateTime? dueDate = null,
            string level = null,
            string location = null,
            long issueNumber = 0)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(id));
            }

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Creation time must be UTC.", nameof(createdAtUtc));
            }

            if (updatedAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Update time must be UTC.", nameof(updatedAtUtc));
            }

            Id = id;
            SetIssueNumber(issueNumber);
            CreatedAtUtc = createdAtUtc;
            UpdatedAtUtc = updatedAtUtc;
            SetValues(title, description, status, priority, assignee);
            SetSource(sourceType, sourceReference);
            SetViewpointReference(viewpointReference);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level, location);
        }

        internal void AssignIssueNumber(long issueNumber)
        {
            if (issueNumber <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(issueNumber));
            }

            if (IssueNumber != 0 && IssueNumber != issueNumber)
            {
                throw new InvalidOperationException(
                    "The issue already has a different issue number.");
            }

            IssueNumber = issueNumber;
        }

        private void SetIssueNumber(long issueNumber)
        {
            if (issueNumber < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(issueNumber));
            }

            IssueNumber = issueNumber;
        }

        public void Update(
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee,
            DateTime? dueDate = null,
            string level = null,
            string location = null)
        {
            SetValues(title, description, status, priority, assignee);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level ?? Level, location ?? Location);
            UpdatedAtUtc = DateTime.UtcNow;
        }

        private static DateTime? NormalizeDueDate(DateTime? dueDate)
        {
            return dueDate.HasValue
                ? (DateTime?)dueDate.Value.Date
                : null;
        }

        private void SetValues(
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException("Title is required.", nameof(title));
            }

            if (!Enum.IsDefined(typeof(IssueStatus), status))
            {
                throw new ArgumentOutOfRangeException(nameof(status));
            }

            if (!Enum.IsDefined(typeof(IssuePriority), priority))
            {
                throw new ArgumentOutOfRangeException(nameof(priority));
            }

            Title = title.Trim();
            Description = description ?? string.Empty;
            Status = status;
            Priority = priority;
            Assignee = string.IsNullOrWhiteSpace(assignee)
                ? string.Empty
                : assignee.Trim();
        }

        private void SetSource(
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (!Enum.IsDefined(typeof(IssueSourceType), sourceType))
            {
                throw new ArgumentOutOfRangeException(nameof(sourceType));
            }

            var normalizedReference = string.IsNullOrWhiteSpace(sourceReference)
                ? string.Empty
                : sourceReference.Trim();

            if (sourceType != IssueSourceType.Manual
                && normalizedReference.Length == 0)
            {
                throw new ArgumentException(
                    "A source reference is required for imported issues.",
                    nameof(sourceReference));
            }

            SourceType = sourceType;
            SourceReference = normalizedReference;
        }

        private void SetViewpointReference(string viewpointReference)
        {
            ViewpointReference = string.IsNullOrWhiteSpace(viewpointReference)
                ? string.Empty
                : viewpointReference.Trim();
        }

        private void SetLocationAndLevel(string level, string location)
        {
            Level = string.IsNullOrWhiteSpace(level)
                ? string.Empty
                : level.Trim();
            Location = string.IsNullOrWhiteSpace(location)
                ? string.Empty
                : location.Trim();
        }
    }
}
