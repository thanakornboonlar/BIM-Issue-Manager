using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Domain
{
    internal sealed class WeeklyKpiBucket
    {
        public WeeklyKpiBucket(string weekLabel, DateTime weekStartUtc, int openedCount, int closedCount, int netBacklog)
        {
            WeekLabel = weekLabel ?? string.Empty;
            WeekStartUtc = weekStartUtc;
            OpenedCount = openedCount;
            ClosedCount = closedCount;
            NetBacklog = netBacklog;
        }

        public string WeekLabel { get; }
        public DateTime WeekStartUtc { get; }
        public int OpenedCount { get; }
        public int ClosedCount { get; }
        public int NetBacklog { get; }
    }

    internal sealed class DisciplineKpiRow
    {
        public DisciplineKpiRow(
            string disciplineCode,
            string displayName,
            int closedInPeriod,
            double averageTurnaroundDays,
            int overdueActiveCount,
            int activeCount)
        {
            DisciplineCode = disciplineCode ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            ClosedInPeriod = closedInPeriod;
            AverageTurnaroundDays = averageTurnaroundDays;
            OverdueActiveCount = overdueActiveCount;
            ActiveCount = activeCount;
        }

        public string DisciplineCode { get; }
        public string DisplayName { get; }
        public int ClosedInPeriod { get; }
        public double AverageTurnaroundDays { get; }
        public int OverdueActiveCount { get; }
        public int ActiveCount { get; }
    }

    internal sealed class IssueKpiReport
    {
        public IssueKpiReport(
            int weeks,
            int openedInPeriod,
            int closedInPeriod,
            int closureRatePercent,
            double averageTurnaroundDays,
            int overdueActiveCount,
            IList<WeeklyKpiBucket> weeklyBuckets,
            IList<DisciplineKpiRow> disciplineRows,
            IList<string> availableDisciplines)
        {
            Weeks = weeks;
            OpenedInPeriod = openedInPeriod;
            ClosedInPeriod = closedInPeriod;
            ClosureRatePercent = closureRatePercent;
            AverageTurnaroundDays = averageTurnaroundDays;
            OverdueActiveCount = overdueActiveCount;
            WeeklyBuckets = weeklyBuckets ?? Array.Empty<WeeklyKpiBucket>();
            DisciplineRows = disciplineRows ?? Array.Empty<DisciplineKpiRow>();
            AvailableDisciplines = availableDisciplines ?? Array.Empty<string>();
        }

        public int Weeks { get; }
        public int OpenedInPeriod { get; }
        public int ClosedInPeriod { get; }
        public int ClosureRatePercent { get; }
        public double AverageTurnaroundDays { get; }
        public int OverdueActiveCount { get; }
        public IList<WeeklyKpiBucket> WeeklyBuckets { get; }
        public IList<DisciplineKpiRow> DisciplineRows { get; }
        public IList<string> AvailableDisciplines { get; }
    }

    internal static class IssueKpiAnalytics
    {
        public static IssueKpiReport Compute(
            IEnumerable<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            int weeks = 8,
            string disciplineFilter = null,
            DateTime? referenceUtc = null)
        {
            var clampedWeeks = Math.Max(1, Math.Min(26, weeks));
            var nowUtc = referenceUtc.HasValue
                ? (referenceUtc.Value.Kind == DateTimeKind.Utc ? referenceUtc.Value : referenceUtc.Value.ToUniversalTime())
                : DateTime.UtcNow;
            var members = teamMembers ?? Array.Empty<TeamMemberEntry>();

            var allIssues = (issues ?? Enumerable.Empty<Issue>())
                .Where(i => i != null && i.IsPublished)
                .ToList();

            var availableDisciplines = allIssues
                .Select(i => ResolveDisciplineCode(i, members))
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var filterCode = string.IsNullOrWhiteSpace(disciplineFilter) ? null : disciplineFilter.Trim();
            var scoped = filterCode == null
                ? allIssues
                : allIssues.Where(i => string.Equals(ResolveDisciplineCode(i, members), filterCode, StringComparison.OrdinalIgnoreCase)).ToList();

            var currentWeekStartUtc = GetWeekStartMondayUtc(nowUtc);
            var earliestWeekStartUtc = currentWeekStartUtc.AddDays(-7 * (clampedWeeks - 1));
            var todayLocal = nowUtc.ToLocalTime().Date;

            var openedBeforePeriod = scoped.Count(i => EnsureUtc(i.CreatedAtUtc) < earliestWeekStartUtc);
            var closedBeforePeriod = scoped.Count(i =>
            {
                var closedAt = ResolveClosedUtc(i);
                return closedAt.HasValue && closedAt.Value < earliestWeekStartUtc;
            });
            var runningBacklog = Math.Max(0, openedBeforePeriod - closedBeforePeriod);

            var buckets = new List<WeeklyKpiBucket>(clampedWeeks);
            var totalOpened = 0;
            var totalClosed = 0;
            var cal = CultureInfo.InvariantCulture.Calendar;

            for (var w = 0; w < clampedWeeks; w++)
            {
                var start = earliestWeekStartUtc.AddDays(w * 7);
                var end = start.AddDays(7);
                var opened = scoped.Count(i =>
                {
                    var created = EnsureUtc(i.CreatedAtUtc);
                    return created >= start && created < end;
                });
                var closed = scoped.Count(i =>
                {
                    var closedAt = ResolveClosedUtc(i);
                    return closedAt.HasValue && closedAt.Value >= start && closedAt.Value < end;
                });

                runningBacklog = Math.Max(0, runningBacklog + opened - closed);
                totalOpened += opened;
                totalClosed += closed;

                var isoWeek = cal.GetWeekOfYear(start, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
                var label = "W" + isoWeek.ToString("00", CultureInfo.InvariantCulture);
                buckets.Add(new WeeklyKpiBucket(label, start, opened, closed, runningBacklog));
            }

            var closedSamples = scoped
                .Select(i => new { Issue = i, Closed = ResolveClosedUtc(i) })
                .Where(x => x.Closed.HasValue && x.Closed.Value >= earliestWeekStartUtc)
                .Select(x => Math.Max(0.0, (x.Closed.Value - EnsureUtc(x.Issue.CreatedAtUtc)).TotalDays))
                .ToList();
            if (closedSamples.Count == 0)
            {
                closedSamples = scoped
                    .Where(i => i.Status == IssueStatus.Closed)
                    .Select(i => Math.Max(0.0, ((ResolveClosedUtc(i) ?? EnsureUtc(i.UpdatedAtUtc)) - EnsureUtc(i.CreatedAtUtc)).TotalDays))
                    .ToList();
            }

            var avgDays = closedSamples.Count > 0 ? Math.Round(closedSamples.Average(), 1) : 0.0;
            var overdueActive = scoped.Count(i => i.Status != IssueStatus.Closed && i.DueDate.HasValue && i.DueDate.Value.Date < todayLocal);
            var closureRate = totalOpened > 0
                ? (int)Math.Round(Math.Min(999.0, (totalClosed * 100.0) / totalOpened))
                : (totalClosed > 0 ? 100 : 0);

            var disciplineRows = scoped
                .GroupBy(i => ResolveDisciplineCode(i, members), StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var list = g.ToList();
                    var closedInWin = list.Count(i =>
                    {
                        var closedAt = ResolveClosedUtc(i);
                        return closedAt.HasValue && closedAt.Value >= earliestWeekStartUtc;
                    });
                    var turnaroundSamples = list
                        .Where(i => i.Status == IssueStatus.Closed)
                        .Select(i => Math.Max(0.0, ((ResolveClosedUtc(i) ?? EnsureUtc(i.UpdatedAtUtc)) - EnsureUtc(i.CreatedAtUtc)).TotalDays))
                        .ToList();
                    var dAvg = turnaroundSamples.Count > 0 ? Math.Round(turnaroundSamples.Average(), 1) : 0.0;
                    var dOverdue = list.Count(i => i.Status != IssueStatus.Closed && i.DueDate.HasValue && i.DueDate.Value.Date < todayLocal);
                    var dActive = list.Count(i => i.Status != IssueStatus.Closed);
                    return new DisciplineKpiRow(
                        g.Key,
                        FormatDisciplineDisplayName(g.Key),
                        closedInWin,
                        dAvg,
                        dOverdue,
                        dActive);
                })
                .OrderByDescending(r => r.OverdueActiveCount)
                .ThenByDescending(r => r.ActiveCount)
                .ThenByDescending(r => r.ClosedInPeriod)
                .ThenBy(r => r.DisciplineCode, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new IssueKpiReport(
                clampedWeeks,
                totalOpened,
                totalClosed,
                closureRate,
                avgDays,
                overdueActive,
                buckets,
                disciplineRows,
                availableDisciplines);
        }

        internal static string ResolveDisciplineCode(Issue issue, IList<TeamMemberEntry> members)
        {
            if (issue != null && !string.IsNullOrWhiteSpace(issue.Assignee))
            {
                var member = TeamDirectoryService.FindMemberByToken(members, issue.Assignee);
                if (member != null && !string.IsNullOrWhiteSpace(member.DisciplineCode))
                {
                    return member.DisciplineCode.Trim().ToUpperInvariant();
                }

                var inferredFromRole = MeetingStandardDirectory.InferDisciplineCode(issue.Assignee, issue.Assignee);
                if (!string.IsNullOrWhiteSpace(inferredFromRole) && inferredFromRole != "GEN")
                {
                    return inferredFromRole;
                }
            }

            if (issue != null && !string.IsNullOrWhiteSpace(issue.IssueType))
            {
                var inferred = MeetingStandardDirectory.InferDisciplineCode(issue.IssueType, issue.IssueType);
                if (!string.IsNullOrWhiteSpace(inferred) && inferred != "GEN")
                {
                    return inferred;
                }
            }

            return "GEN";
        }

        private static string FormatDisciplineDisplayName(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "GEN", StringComparison.OrdinalIgnoreCase))
            {
                return Loc.Text("General / Unassigned", "ทั่วไป / ยังไม่ระบุฝ่าย");
            }

            return code.Trim().ToUpperInvariant();
        }

        private static DateTime GetWeekStartMondayUtc(DateTime utc)
        {
            var date = EnsureUtc(utc).Date;
            var diff = ((int)date.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
            return DateTime.SpecifyKind(date.AddDays(-diff), DateTimeKind.Utc);
        }

        private static DateTime EnsureUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        }

        private static DateTime? ResolveClosedUtc(Issue issue)
        {
            if (issue == null || issue.Status != IssueStatus.Closed)
            {
                return null;
            }

            var raw = issue.ClosedAtUtc ?? issue.UpdatedAtUtc;
            return EnsureUtc(raw);
        }
    }
}
