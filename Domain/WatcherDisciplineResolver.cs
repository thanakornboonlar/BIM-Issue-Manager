using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Domain
{
    internal sealed class DisciplineWatcherOption
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public IList<TeamMemberEntry> Members { get; set; } = new List<TeamMemberEntry>();
        public int MemberCount => Members?.Count ?? 0;
        public bool IsSuperGroup { get; set; }
    }

    internal static class WatcherDisciplineResolver
    {
        public const string AllMepGroupCode = "ALL-MEP";
        public const string AdminsGroupCode = "ADMINS";

        internal static readonly HashSet<string> AllMepDisciplineCodes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "MEP", "ME", "EE", "PL", "FP", "ELV/ICT"
            };

        public static bool TryParseGroupToken(string watcherToken, out string groupCode)
        {
            groupCode = string.Empty;
            if (string.IsNullOrWhiteSpace(watcherToken))
            {
                return false;
            }

            var trimmed = watcherToken.Trim();
            string inner = null;
            if (trimmed.StartsWith("[", StringComparison.Ordinal)
                && trimmed.EndsWith("]", StringComparison.Ordinal)
                && trimmed.Length >= 3)
            {
                inner = trimmed.Substring(1, trimmed.Length - 2).Trim();
            }
            else if (trimmed.StartsWith("@", StringComparison.Ordinal) && trimmed.Length >= 2)
            {
                inner = trimmed.Substring(1).Trim();
                // Email local-part / domain safeguard: reject dots or extra '@'
                if (inner.IndexOf('.') >= 0 || inner.IndexOf('@') >= 0)
                {
                    return false;
                }
            }

            if (string.IsNullOrEmpty(inner) || inner.Length > 20)
            {
                return false;
            }

            for (var i = 0; i < inner.Length; i++)
            {
                var ch = inner[i];
                var valid = char.IsLetterOrDigit(ch) || ch == '/' || ch == '-' || ch == '_';
                if (!valid)
                {
                    return false;
                }
            }

            groupCode = inner.ToUpperInvariant();
            return true;
        }

        public static string FormatTag(string groupCode)
        {
            if (string.IsNullOrWhiteSpace(groupCode))
            {
                return string.Empty;
            }

            return "[" + groupCode.Trim().ToUpperInvariant() + "]";
        }

        public static string NormalizeWatcherToken(string rawToken)
        {
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                return string.Empty;
            }

            if (TryParseGroupToken(rawToken, out var code))
            {
                return FormatTag(code);
            }

            return rawToken.Trim();
        }

        public static IReadOnlyList<string> NormalizeWatchersWithGroups(IEnumerable<string> watchers)
        {
            if (watchers == null)
            {
                return Array.Empty<string>();
            }

            var normalized = watchers
                .Select(NormalizeWatcherToken)
                .Where(t => !string.IsNullOrWhiteSpace(t));
            return Issue.NormalizeWatchers(normalized);
        }

        public static IReadOnlyList<string> CanonicalizeWatchers(
            IEnumerable<string> rawWatchers,
            IList<TeamMemberEntry> teamMembers = null)
        {
            if (rawWatchers == null)
            {
                return Array.Empty<string>();
            }

            var canonical = new List<string>();
            foreach (var raw in rawWatchers)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                if (TryParseGroupToken(raw, out var code))
                {
                    canonical.Add(FormatTag(code));
                }
                else if (teamMembers != null && teamMembers.Count > 0)
                {
                    var resolved = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, raw, out _);
                    if (!string.IsNullOrWhiteSpace(resolved))
                    {
                        canonical.Add(resolved);
                    }
                }
                else
                {
                    canonical.Add(raw.Trim());
                }
            }

            return Issue.NormalizeWatchers(canonical);
        }

        public static IReadOnlyList<string> ParseAndCanonicalizeWatchers(
            string rawWatchersText,
            IList<TeamMemberEntry> teamMembers = null)
        {
            return CanonicalizeWatchers(Issue.ParseWatchersText(rawWatchersText), teamMembers);
        }

        public static string ResolveMemberDisciplineCode(TeamMemberEntry member)
        {
            if (member == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(member.DisciplineCode))
            {
                return member.DisciplineCode.Trim().ToUpperInvariant();
            }

            var inferred = MeetingStandardDirectory.InferDisciplineCode(member.Role, member.Department);
            return string.IsNullOrWhiteSpace(inferred) ? string.Empty : inferred.Trim().ToUpperInvariant();
        }

        public static IList<TeamMemberEntry> ResolveMembersForGroup(string groupCode, IList<TeamMemberEntry> members)
        {
            if (string.IsNullOrWhiteSpace(groupCode) || members == null || members.Count == 0)
            {
                return Array.Empty<TeamMemberEntry>();
            }

            var cleanCode = groupCode.Trim().ToUpperInvariant();
            IEnumerable<TeamMemberEntry> matched;

            if (string.Equals(cleanCode, AdminsGroupCode, StringComparison.OrdinalIgnoreCase))
            {
                matched = members.Where(m => m != null && m.IsAdmin && !string.IsNullOrWhiteSpace(m.DisplayName));
            }
            else if (string.Equals(cleanCode, AllMepGroupCode, StringComparison.OrdinalIgnoreCase))
            {
                matched = members.Where(m =>
                    m != null
                    && !string.IsNullOrWhiteSpace(m.DisplayName)
                    && AllMepDisciplineCodes.Contains(ResolveMemberDisciplineCode(m)));
            }
            else
            {
                matched = members.Where(m =>
                    m != null
                    && !string.IsNullOrWhiteSpace(m.DisplayName)
                    && string.Equals(ResolveMemberDisciplineCode(m), cleanCode, StringComparison.OrdinalIgnoreCase));
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<TeamMemberEntry>();
            foreach (var member in matched.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                var name = member.DisplayName.Trim();
                if (seen.Add(name))
                {
                    result.Add(member);
                }
            }

            return result;
        }

        public static void GetDisciplineOptions(
            TeamDirectoryDocument doc,
            out IList<DisciplineWatcherOption> populated,
            out IList<DisciplineWatcherOption> empty)
        {
            var members = doc?.Members ?? new List<TeamMemberEntry>();
            var presets = (doc?.RolePresets != null && doc.RolePresets.Count > 0)
                ? doc.RolePresets
                : MeetingStandardDirectory.CreateDefaultRolesDirectory();

            var titlesByCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var preset in presets)
            {
                if (preset == null)
                {
                    continue;
                }

                var code = !string.IsNullOrWhiteSpace(preset.DisciplineCode)
                    ? preset.DisciplineCode.Trim().ToUpperInvariant()
                    : MeetingStandardDirectory.InferDisciplineCode(preset.RoleName, preset.DepartmentName);
                if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "GEN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!titlesByCode.ContainsKey(code))
                {
                    var title = CleanDepartmentTitle(preset.DepartmentName, code);
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        title = preset.RoleName?.Trim() ?? code;
                    }

                    titlesByCode[code] = title;
                }
            }

            foreach (var member in members)
            {
                var code = ResolveMemberDisciplineCode(member);
                if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "GEN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!titlesByCode.ContainsKey(code))
                {
                    var title = CleanDepartmentTitle(member.Department, code);
                    titlesByCode[code] = string.IsNullOrWhiteSpace(title)
                        ? (!string.IsNullOrWhiteSpace(member.Role) ? member.Role.Trim() : code)
                        : title;
                }
            }

            var popList = new List<DisciplineWatcherOption>();
            var emptyList = new List<DisciplineWatcherOption>();
            foreach (var pair in titlesByCode)
            {
                var matchedMembers = ResolveMembersForGroup(pair.Key, members);
                var option = new DisciplineWatcherOption
                {
                    Code = pair.Key,
                    Title = pair.Value,
                    Members = matchedMembers,
                    IsSuperGroup = false
                };
                if (option.MemberCount > 0)
                {
                    popList.Add(option);
                }
                else
                {
                    emptyList.Add(option);
                }
            }

            populated = popList
                .OrderByDescending(o => o.MemberCount)
                .ThenBy(o => o.Code, StringComparer.OrdinalIgnoreCase)
                .ToList();
            empty = emptyList
                .OrderBy(o => o.Code, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static IList<DisciplineWatcherOption> GetQuickGroupOptions(IList<TeamMemberEntry> members)
        {
            return new List<DisciplineWatcherOption>
            {
                new DisciplineWatcherOption
                {
                    Code = AllMepGroupCode,
                    Title = Loc.Get("WatcherPicker.AllMepLabel"),
                    Members = ResolveMembersForGroup(AllMepGroupCode, members),
                    IsSuperGroup = true
                },
                new DisciplineWatcherOption
                {
                    Code = AdminsGroupCode,
                    Title = Loc.Get("WatcherPicker.AdminsLabel"),
                    Members = ResolveMembersForGroup(AdminsGroupCode, members),
                    IsSuperGroup = true
                }
            };
        }

        public static IReadOnlyList<string> ExpandGroupTokensToMembers(
            IEnumerable<string> currentWatchers,
            string targetGroupCode,
            IList<TeamMemberEntry> members)
        {
            var currentList = NormalizeWatchersWithGroups(currentWatchers).ToList();
            var expandAll = string.IsNullOrWhiteSpace(targetGroupCode);
            var cleanTarget = expandAll ? null : targetGroupCode.Trim().ToUpperInvariant();

            var result = new List<string>();
            var replacedTarget = false;

            foreach (var token in currentList)
            {
                if (TryParseGroupToken(token, out var tokenCode))
                {
                    var shouldExpand = expandAll || string.Equals(tokenCode, cleanTarget, StringComparison.OrdinalIgnoreCase);
                    if (shouldExpand)
                    {
                        var resolved = ResolveMembersForGroup(tokenCode, members);
                        if (resolved.Count > 0)
                        {
                            foreach (var m in resolved)
                            {
                                result.Add(m.DisplayName.Trim());
                            }

                            replacedTarget = true;
                            continue;
                        }

                        // Preserve 0-member discipline tags cleanly rather than deleting them silently.
                        result.Add(token);
                        if (!expandAll)
                        {
                            replacedTarget = true;
                        }
                        continue;
                    }
                }

                result.Add(token);
            }

            if (!expandAll && !replacedTarget)
            {
                var resolved = ResolveMembersForGroup(cleanTarget, members);
                foreach (var m in resolved)
                {
                    result.Add(m.DisplayName.Trim());
                }
            }

            return NormalizeWatchersWithGroups(result);
        }

        public static bool MatchesWatcherToken(
            string watcherToken,
            IList<string> userIdentityTokens,
            IList<TeamMemberEntry> members,
            bool isUserAdmin = false)
        {
            if (string.IsNullOrWhiteSpace(watcherToken) || userIdentityTokens == null || userIdentityTokens.Count == 0)
            {
                return false;
            }

            if (RevitCoordinateMath.MatchesAnyToken(watcherToken, userIdentityTokens))
            {
                return true;
            }

            if (!TryParseGroupToken(watcherToken, out var groupCode))
            {
                return false;
            }

            var selfMembers = FindMatchingSelfMembers(members, userIdentityTokens);
            if (string.Equals(groupCode, AdminsGroupCode, StringComparison.OrdinalIgnoreCase))
            {
                return isUserAdmin || selfMembers.Any(m => m.IsAdmin);
            }

            if (selfMembers.Count == 0)
            {
                return false;
            }

            if (string.Equals(groupCode, AllMepGroupCode, StringComparison.OrdinalIgnoreCase))
            {
                return selfMembers.Any(m => AllMepDisciplineCodes.Contains(ResolveMemberDisciplineCode(m)));
            }

            return selfMembers.Any(m =>
                string.Equals(ResolveMemberDisciplineCode(m), groupCode, StringComparison.OrdinalIgnoreCase));
        }

        public static bool MatchesWatcherFilterSelection(
            Issue issue,
            ISet<string> selectedWatcherFilters,
            IList<TeamMemberEntry> members)
        {
            if (selectedWatcherFilters == null || selectedWatcherFilters.Count == 0)
            {
                return true;
            }

            var issueWatchers = issue?.Watchers;
            if (issueWatchers == null || issueWatchers.Count == 0)
            {
                return selectedWatcherFilters.Contains(string.Empty);
            }

            foreach (var rawFilter in selectedWatcherFilters)
            {
                if (string.IsNullOrEmpty(rawFilter))
                {
                    continue;
                }

                if (TryParseGroupToken(rawFilter, out var filterCode))
                {
                    // 1. Direct tag match or ALL-MEP supergroup match
                    foreach (var w in issueWatchers)
                    {
                        if (TryParseGroupToken(w, out var watcherCode))
                        {
                            if (string.Equals(watcherCode, filterCode, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }

                            if (string.Equals(watcherCode, AllMepGroupCode, StringComparison.OrdinalIgnoreCase)
                                && AllMepDisciplineCodes.Contains(filterCode))
                            {
                                return true;
                            }

                            if (string.Equals(filterCode, AllMepGroupCode, StringComparison.OrdinalIgnoreCase)
                                && AllMepDisciplineCodes.Contains(watcherCode))
                            {
                                return true;
                            }
                        }
                    }

                    // 2. Any member currently in filterCode is explicitly listed as a watcher
                    var groupMembers = ResolveMembersForGroup(filterCode, members);
                    if (groupMembers.Count > 0)
                    {
                        var groupMemberTokens = new List<string>();
                        foreach (var gm in groupMembers)
                        {
                            if (!string.IsNullOrWhiteSpace(gm.DisplayName)) groupMemberTokens.Add(gm.DisplayName);
                            if (!string.IsNullOrWhiteSpace(gm.Email)) groupMemberTokens.Add(gm.Email);
                        }

                        foreach (var w in issueWatchers)
                        {
                            if (!TryParseGroupToken(w, out _)
                                && RevitCoordinateMath.MatchesAnyToken(w, groupMemberTokens))
                            {
                                return true;
                            }
                        }
                    }
                }
                else
                {
                    foreach (var w in issueWatchers)
                    {
                        if (string.Equals((w ?? string.Empty).Trim(), rawFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }

                        if (MatchesWatcherToken(w, new[] { rawFilter }, members, isUserAdmin: false))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        public static string FormatWatchersTooltip(IEnumerable<string> watchers, IList<TeamMemberEntry> members)
        {
            if (watchers == null)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in watchers)
            {
                if (!TryParseGroupToken(raw, out var code) || !seenCodes.Add(code))
                {
                    continue;
                }

                var tag = FormatTag(code);
                var resolved = ResolveMembersForGroup(code, members);
                if (resolved.Count > 0)
                {
                    var names = string.Join(", ", resolved.Select(m => m.DisplayName.Trim()));
                    lines.Add($"{tag} ({resolved.Count}): {names}");
                }
                else
                {
                    lines.Add($"{tag} (0 — {Loc.Get("WatcherPicker.WaitingForMembers")})");
                }
            }

            return lines.Count == 0 ? string.Empty : string.Join(Environment.NewLine, lines);
        }

        private static IList<TeamMemberEntry> FindMatchingSelfMembers(
            IList<TeamMemberEntry> members,
            IList<string> userIdentityTokens)
        {
            var matched = new List<TeamMemberEntry>();
            if (members == null || members.Count == 0 || userIdentityTokens == null || userIdentityTokens.Count == 0)
            {
                return matched;
            }

            foreach (var member in members)
            {
                if (member == null)
                {
                    continue;
                }

                var isSelf = false;
                for (var i = 0; i < userIdentityTokens.Count; i++)
                {
                    var tok = (userIdentityTokens[i] ?? string.Empty).Trim();
                    if (tok.Length == 0)
                    {
                        continue;
                    }

                    if ((!string.IsNullOrWhiteSpace(member.DisplayName)
                            && string.Equals(member.DisplayName.Trim(), tok, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(member.Email)
                            && RevitCoordinateMath.IsAssigneeMatchForUser(member.Email, null, tok))
                        || (!string.IsNullOrWhiteSpace(member.WindowsUser)
                            && TeamDirectoryService.MatchesWindowsUser(member.WindowsUser, tok)))
                    {
                        isSelf = true;
                        break;
                    }
                }

                if (isSelf)
                {
                    matched.Add(member);
                }
            }

            return matched;
        }

        private static string CleanDepartmentTitle(string departmentName, string code)
        {
            var raw = (departmentName ?? string.Empty).Trim();
            if (raw.Length == 0)
            {
                return string.Empty;
            }

            var suffix = " (" + code + ")";
            if (raw.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(0, raw.Length - suffix.Length).Trim();
            }

            return raw;
        }
    }
}
