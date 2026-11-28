using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Domain
{
    internal enum ActionDigestGroupBy
    {
        Assignee = 0,
        Discipline = 1
    }

    internal sealed class ActionDigestOptions
    {
        public ActionDigestGroupBy GroupBy { get; set; } = ActionDigestGroupBy.Assignee;
        public bool IncludeOverdue { get; set; } = true;
        public bool IncludeDueSoon { get; set; } = true;
        public bool IncludeInReview { get; set; } = true;
        public bool IncludeOpen { get; set; } = false;
        public bool IncludeDrafts { get; set; } = false;
        public int DueSoonDays { get; set; } = 3;
        public string ModelName { get; set; } = string.Empty;
    }

    internal static class ActionDigestBuilder
    {
        public static string BuildText(
            IEnumerable<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            ActionDigestOptions options,
            DateTime? referenceLocalDate = null)
        {
            var opts = options ?? new ActionDigestOptions();
            var members = teamMembers ?? Array.Empty<TeamMemberEntry>();
            var today = (referenceLocalDate ?? DateTime.Now).Date;
            var dueSoonCutoff = today.AddDays(Math.Max(0, opts.DueSoonDays));

            var scoped = (issues ?? Enumerable.Empty<Issue>())
                .Where(i => i != null && i.Status != IssueStatus.Closed && (opts.IncludeDrafts || i.IsPublished))
                .Select(i => new
                {
                    Issue = i,
                    IsOverdue = i.DueDate.HasValue && i.DueDate.Value.Date < today,
                    IsDueSoon = i.DueDate.HasValue && i.DueDate.Value.Date >= today && i.DueDate.Value.Date <= dueSoonCutoff,
                    IsInReview = i.Status == IssueStatus.InReview
                })
                .Where(x =>
                    (opts.IncludeOverdue && x.IsOverdue)
                    || (opts.IncludeDueSoon && x.IsDueSoon)
                    || (opts.IncludeInReview && x.IsInReview)
                    || opts.IncludeOpen)
                .OrderByDescending(x => x.IsOverdue)
                .ThenBy(x => x.Issue.DueDate ?? DateTime.MaxValue)
                .ThenBy(x => x.Issue.IssueNumber > 0 ? x.Issue.IssueNumber : long.MaxValue)
                .ToList();

            var modelHeader = string.IsNullOrWhiteSpace(opts.ModelName)
                ? "BIM Issue Manager"
                : opts.ModelName.Trim();

            var sb = new StringBuilder();
            sb.Append("📌 ")
              .AppendLine(Loc.TextFormat(
                  "{0} — Action Digest ({1})",
                  "{0} — สรุปงานค้างประจำรอบ ({1})",
                  modelHeader,
                  Loc.FormatShortDate(today)));
            sb.AppendLine("----------------------------------------");

            if (scoped.Count == 0)
            {
                sb.AppendLine(Loc.Get("Digest.Empty"));
                return sb.ToString();
            }

            var grouped = scoped.GroupBy(x => ResolveGroupLabel(x.Issue, members, opts.GroupBy), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count(item => item.IsOverdue))
                .ThenByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var grp in grouped)
            {
                sb.Append("• ").Append(grp.Key).Append(" (").Append(grp.Count()).AppendLine(")");
                foreach (var item in grp)
                {
                    var issue = item.Issue;
                    var tag = item.IsOverdue
                        ? Loc.Text("[OVERDUE]", "[เลยกำหนด]")
                        : (item.IsDueSoon
                            ? Loc.Text("[DUE SOON]", "[ใกล้กำหนด]")
                            : (item.IsInReview
                                ? Loc.Text("[IN REVIEW]", "[รอตรวจ]")
                                : "[" + IssueStatusDisplay.GetDisplayName(issue.Status) + "]"));
                    var duePart = issue.DueDate.HasValue
                        ? " · Due " + Loc.FormatShortDate(issue.DueDate.Value)
                        : string.Empty;
                    var locPart = !string.IsNullOrWhiteSpace(issue.Location)
                        ? " (" + issue.Location + ")"
                        : (!string.IsNullOrWhiteSpace(issue.Level) ? " (" + issue.Level + ")" : string.Empty);

                    sb.Append("   - ")
                      .Append(issue.DisplayId)
                      .Append(' ')
                      .Append(tag)
                      .Append(' ')
                      .Append(issue.Title)
                      .Append(locPart)
                      .Append(duePart)
                      .AppendLine();
                }

                sb.AppendLine();
            }

            return sb.ToString().TrimEnd();
        }

        public static IList<KeyValuePair<string, IList<Issue>>> GroupIssuesForSplitExcel(
            IEnumerable<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            ActionDigestGroupBy groupBy,
            bool includeDrafts = false)
        {
            var members = teamMembers ?? Array.Empty<TeamMemberEntry>();
            return (issues ?? Enumerable.Empty<Issue>())
                .Where(i => i != null && i.Status != IssueStatus.Closed && (includeDrafts || i.IsPublished))
                .GroupBy(i => ResolveGroupKeyForFile(i, members, groupBy), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new KeyValuePair<string, IList<Issue>>(
                    g.Key,
                    g.OrderBy(i => i.IssueNumber > 0 ? i.IssueNumber : long.MaxValue)
                     .ThenBy(i => i.CreatedAtUtc)
                     .ToList()))
                .ToList();
        }

        public static string SanitizeFileNamePart(string raw)
        {
            var text = string.IsNullOrWhiteSpace(raw) ? "Team" : raw.Trim();
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                text = text.Replace(c, '_');
            }

            text = text.Replace(' ', '_');
            while (text.Contains("__"))
            {
                text = text.Replace("__", "_");
            }

            return text.Trim('_');
        }

        public static string BuildMeetingPackDigest(
            string projectName,
            string meetingNumber,
            string meetingDate,
            string nextMeetingDate,
            string nextMeetingTime,
            IEnumerable<string> buildingCodes,
            IEnumerable<Issue> scopedIssues,
            IList<TeamMemberEntry> teamMembers,
            int remainingClashes,
            int closedCount,
            int unclosedCount,
            int overdueCount,
            bool hasDelta = false,
            string baselineLabel = null,
            int closedDelta = 0,
            int overdueDelta = 0,
            int clashDelta = 0,
            DateTime? referenceLocalDate = null)
        {
            var proj = string.IsNullOrWhiteSpace(projectName) ? "BIM Project" : projectName.Trim();
            var mtg = string.IsNullOrWhiteSpace(meetingNumber) ? "BIM Meeting" : meetingNumber.Trim();
            var dt = string.IsNullOrWhiteSpace(meetingDate)
                ? Loc.FormatShortDate((referenceLocalDate ?? DateTime.Now).Date)
                : meetingDate.Trim();
            var bldgText = buildingCodes != null
                ? string.Join(", ", buildingCodes.Where(c => !string.IsNullOrWhiteSpace(c)))
                : string.Empty;

            var sb = new StringBuilder();
            sb.Append("📌 ").AppendLine($"[BIM Meeting Pack] {mtg} ({dt}) — {proj}");
            if (!string.IsNullOrWhiteSpace(bldgText))
            {
                sb.AppendLine(Loc.TextFormat("Buildings: {0}", "อาคาร: {0}", bldgText));
            }

            sb.AppendLine(Loc.TextFormat(
                "• Issues: {0} unclosed ({1} overdue) · {2} closed | Active Clashes: {3:N0}",
                "• สรุปประเด็น: ค้าง {0} รายการ (เลยกำหนด {1}) · ปิดแล้ว {2} | Clash คงค้าง: {3:N0} จุด",
                unclosedCount,
                overdueCount,
                closedCount,
                remainingClashes));

            if (hasDelta)
            {
                var cStr = closedDelta > 0 ? "+" + closedDelta.ToString() : closedDelta.ToString();
                var oStr = overdueDelta > 0 ? "+" + overdueDelta.ToString() : overdueDelta.ToString();
                var kStr = clashDelta > 0 ? "+" + clashDelta.ToString() : clashDelta.ToString();
                sb.AppendLine(Loc.TextFormat(
                    "• Delta vs {0}: Closed {1} | Overdue {2} | Clashes {3}",
                    "• เทียบรอบก่อน ({0}): ปิดเพิ่ม {1} | เลยกำหนด {2} | Clash {3}",
                    string.IsNullOrWhiteSpace(baselineLabel) ? Loc.Text("Previous", "ครั้งก่อน") : baselineLabel,
                    cStr,
                    oStr,
                    kStr));
            }

            sb.AppendLine();
            sb.AppendLine(BuildText(
                scopedIssues,
                teamMembers,
                new ActionDigestOptions
                {
                    GroupBy = ActionDigestGroupBy.Discipline,
                    IncludeOverdue = true,
                    IncludeDueSoon = true,
                    IncludeInReview = true,
                    IncludeOpen = false,
                    IncludeDrafts = true,
                    ModelName = proj
                },
                referenceLocalDate));

            if (!string.IsNullOrWhiteSpace(nextMeetingDate))
            {
                sb.AppendLine();
                sb.AppendLine(Loc.TextFormat(
                    "Next Meeting: {0} {1}",
                    "นัดประชุมครั้งถัดไป: {0} {1}",
                    nextMeetingDate.Trim(),
                    (nextMeetingTime ?? string.Empty).Trim()).TrimEnd());
            }

            return sb.ToString().TrimEnd();
        }

        private static string ResolveGroupLabel(Issue issue, IList<TeamMemberEntry> members, ActionDigestGroupBy groupBy)
        {
            if (groupBy == ActionDigestGroupBy.Discipline)
            {
                return IssueKpiAnalytics.ResolveDisciplineCode(issue, members);
            }

            if (string.IsNullOrWhiteSpace(issue.Assignee))
            {
                return Loc.Get("Common.Unassigned");
            }

            var member = TeamDirectoryService.FindMemberByToken(members, issue.Assignee);
            if (member != null)
            {
                return TeamDirectoryService.FormatMemberCompactBadge(member, issue.Assignee);
            }

            return issue.Assignee.Trim();
        }

        private static string ResolveGroupKeyForFile(Issue issue, IList<TeamMemberEntry> members, ActionDigestGroupBy groupBy)
        {
            if (groupBy == ActionDigestGroupBy.Discipline)
            {
                return IssueKpiAnalytics.ResolveDisciplineCode(issue, members);
            }

            if (string.IsNullOrWhiteSpace(issue.Assignee))
            {
                return "Unassigned";
            }

            var canonical = TeamDirectoryService.ResolveCanonicalMemberName(members, issue.Assignee, out _);
            return string.IsNullOrWhiteSpace(canonical) ? "Unassigned" : canonical;
        }
    }
}
