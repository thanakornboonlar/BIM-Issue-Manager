using System;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    internal enum ClashSyncDirection
    {
        PushToClashDetective = 0,
        PullFromClashDetective = 1
    }

    /// <summary>
    /// Represents a clash-linked issue compared against its source clash result in Navisworks Clash Detective.
    /// </summary>
    internal sealed class ClashSyncRow
    {
        public ClashSyncRow(
            Issue issue,
            IClashResult clashItem,
            ClashResultStatus? clashStatus,
            string clashAssignee,
            bool isStatusMatch,
            bool isAssigneeMatch,
            bool isSelected)
        {
            Issue = issue ?? throw new ArgumentNullException(nameof(issue));
            ClashItem = clashItem;
            ClashStatus = clashStatus;
            ClashAssignee = clashAssignee ?? string.Empty;
            IsStatusMatch = isStatusMatch;
            IsAssigneeMatch = isAssigneeMatch;
            IsSelected = isSelected;
        }

        public bool IsSelected { get; set; }
        public Issue Issue { get; }
        public IClashResult ClashItem { get; }

        public string IssueDisplayId
        {
            get { return Issue.DisplayId; }
        }

        public string Title
        {
            get { return Issue.Title; }
        }

        public IssueStatus IssueStatus
        {
            get { return Issue.Status; }
        }

        public string IssueStatusDisplay
        {
            get { return Domain.IssueStatusDisplay.GetDisplayName(Issue.Status); }
        }

        public ClashResultStatus? ClashStatus { get; set; }

        public string ClashStatusDisplay
        {
            get { return ClashStatus.HasValue ? ClashStatus.Value.ToString() : "Not found"; }
        }

        public string IssueAssignee
        {
            get { return Issue.Assignee ?? string.Empty; }
        }

        public string ClashAssignee { get; set; }

        public bool IsClashFound
        {
            get { return ClashItem != null; }
        }

        public bool IsStatusMatch { get; set; }
        public bool IsAssigneeMatch { get; set; }

        public bool IsInSync
        {
            get { return IsClashFound && IsStatusMatch && IsAssigneeMatch; }
        }

        public string SyncStateDisplay
        {
            get
            {
                if (!IsClashFound)
                {
                    return "Clash Not Found";
                }

                return IsInSync ? "In Sync" : "Out of Sync";
            }
        }
    }
}
