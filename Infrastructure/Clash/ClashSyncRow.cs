using System;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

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
            get
            {
                return ClashStatus.HasValue
                    ? ClashStatus.Value.ToString()
                    : Loc.Text("Not found", "ไม่พบ");
            }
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

        public bool IsClashResolvedReadyToPull
        {
            get
            {
                return IsClashFound
                    && !IsStatusMatch
                    && ClashStatus == ClashResultStatus.Resolved
                    && Issue.Status != IssueStatus.Resolved
                    && Issue.Status != IssueStatus.Closed;
            }
        }

        public bool IsClashReopened
        {
            get
            {
                return IsClashFound
                    && !IsStatusMatch
                    && (Issue.Status == IssueStatus.Resolved || Issue.Status == IssueStatus.Closed)
                    && (ClashStatus == ClashResultStatus.New || ClashStatus == ClashResultStatus.Active);
            }
        }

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
                    return Loc.Text("Clash Not Found", "ไม่พบ Clash ต้นทาง");
                }

                if (IsInSync)
                {
                    return Loc.Text("In Sync", "ตรงกันแล้ว");
                }

                if (IsClashResolvedReadyToPull)
                {
                    return Loc.Text("Clash Resolved (Ready to Pull)", "Clash แก้ไขแล้ว (พร้อมดึง)");
                }

                if (IsClashReopened)
                {
                    return Loc.Text("Clash Still Active (Re-opened)", "Clash ยังชนอยู่ (Re-opened)");
                }

                if (!IsStatusMatch && !IsAssigneeMatch)
                {
                    return Loc.Text("Status & Assignee Differ", "สถานะและผู้รับผิดชอบต่างกัน");
                }

                if (!IsStatusMatch)
                {
                    return Loc.Text("Status Differs", "สถานะต่างกัน");
                }

                return Loc.Text("Assignee Differs", "ผู้รับผิดชอบต่างกัน");
            }
        }
    }
}
