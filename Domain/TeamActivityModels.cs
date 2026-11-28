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
        CommentAdded = 3,
        Updated = 4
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
        public string FieldChangePreviousValue { get; set; } = string.Empty;
        public string FieldChangeNewValue { get; set; } = string.Empty;

        public bool IsInternalImportStep()
        {
            if (Kind != TeamActivityKind.Updated)
            {
                return false;
            }

            var tokens = SplitChangedFieldTokens(ChangedFieldsSummary);
            if (tokens.Length == 0)
            {
                return true;
            }

            for (var i = 0; i < tokens.Length; i++)
            {
                if (!string.Equals(tokens[i], "Clash import", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(tokens[i], "IssueId", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        public bool IsCreationSetupNoise(TeamActivityItem createdEvent)
        {
            if (Kind != TeamActivityKind.Updated)
            {
                return false;
            }

            if (IsInternalImportStep())
            {
                return true;
            }

            var tokens = SplitChangedFieldTokens(ChangedFieldsSummary);
            if (tokens.Length == 0)
            {
                return true;
            }

            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (!string.Equals(token, "Clash import", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(token, "Images", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(token, "ViewpointReference", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(token, "Viewpoint", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(token, "IssueId", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (createdEvent == null)
            {
                return false;
            }

            var sameActor = string.IsNullOrWhiteSpace(createdEvent.Actor)
                || string.IsNullOrWhiteSpace(Actor)
                || string.Equals(createdEvent.Actor.Trim(), Actor.Trim(), StringComparison.OrdinalIgnoreCase);
            return sameActor && Math.Abs((OccurredAtUtc - createdEvent.OccurredAtUtc).TotalMinutes) <= 2.0;
        }

        public bool HasChangedFieldToken(string fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
            {
                return false;
            }

            var tokens = SplitChangedFieldTokens(ChangedFieldsSummary);
            for (var i = 0; i < tokens.Length; i++)
            {
                if (string.Equals(tokens[i], fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string[] SplitChangedFieldTokens(string summary)
        {
            if (string.IsNullOrWhiteSpace(summary))
            {
                return Array.Empty<string>();
            }

            var parts = summary.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                parts[i] = parts[i].Trim();
            }

            return parts;
        }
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
