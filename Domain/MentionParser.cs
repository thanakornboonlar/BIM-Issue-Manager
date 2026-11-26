using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.AddIn.Domain
{
    internal static class MentionParser
    {
        private static readonly Regex WordMentionRegex = new Regex(
            @"(?<![\p{L}\p{N}._-])@([\p{L}\p{N}][\p{L}\p{N}._-]{0,48})",
            RegexOptions.Compiled);

        public static IList<string> ExtractMentionTokens(string text, IList<TeamMemberEntry> members = null)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('@') < 0)
            {
                return Array.Empty<string>();
            }

            var tokens = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddToken(string value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    var trimmed = value.Trim();
                    if (seen.Add(trimmed))
                    {
                        tokens.Add(trimmed);
                    }
                }
            }

            // Match multi-word full DisplayNames (e.g., "@Thanakorn Boonlar") when bounded safely after '@'.
            if (members != null)
            {
                foreach (var member in members)
                {
                    var display = (member?.DisplayName ?? string.Empty).Trim();
                    if (display.Length == 0)
                    {
                        continue;
                    }

                    var target = "@" + display;
                    var searchStart = 0;
                    while (searchStart < text.Length)
                    {
                        var idx = text.IndexOf(target, searchStart, StringComparison.OrdinalIgnoreCase);
                        if (idx < 0)
                        {
                            break;
                        }

                        var validBefore = idx == 0 || !IsIdentifierChar(text[idx - 1]);
                        var afterIdx = idx + target.Length;
                        var validAfter = afterIdx >= text.Length || !IsIdentifierChar(text[afterIdx]);
                        if (validBefore && validAfter)
                        {
                            AddToken(display);
                        }

                        searchStart = idx + target.Length;
                    }
                }
            }

            foreach (Match match in WordMentionRegex.Matches(text))
            {
                if (match.Success && match.Groups.Count > 1)
                {
                    AddToken(match.Groups[1].Value);
                }
            }

            return tokens;
        }

        public static bool IsUserMentioned(
            string commentBody,
            IEnumerable<string> userIdentityTokens,
            IList<TeamMemberEntry> members = null)
        {
            if (string.IsNullOrWhiteSpace(commentBody) || commentBody.IndexOf('@') < 0)
            {
                return false;
            }

            var rawTokens = (userIdentityTokens ?? Array.Empty<string>())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (rawTokens.Count == 0)
            {
                return false;
            }

            var mentions = ExtractMentionTokens(commentBody, members);
            if (mentions.Count == 0)
            {
                return false;
            }

            var expandedSelf = new HashSet<string>(rawTokens, StringComparer.OrdinalIgnoreCase);
            if (members != null)
            {
                foreach (var member in members)
                {
                    if (member == null)
                    {
                        continue;
                    }

                    var matchesMember = rawTokens.Any(tok =>
                        string.Equals(tok, (member.DisplayName ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tok, (member.Email ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                        || TeamDirectoryService.MatchesWindowsUser(member.WindowsUser, tok));
                    if (!matchesMember)
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(member.DisplayName))
                    {
                        var full = member.DisplayName.Trim();
                        expandedSelf.Add(full);
                        var firstWord = full.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(firstWord))
                        {
                            expandedSelf.Add(firstWord);
                        }
                    }

                    var shortWin = TeamDirectoryService.GetShortWindowsUser(member.WindowsUser);
                    if (!string.IsNullOrWhiteSpace(shortWin))
                    {
                        expandedSelf.Add(shortWin);
                    }

                    if (!string.IsNullOrWhiteSpace(member.DisciplineCode))
                    {
                        expandedSelf.Add(member.DisciplineCode.Trim());
                    }
                }
            }

            foreach (var tok in rawTokens)
            {
                var firstWord = tok.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(firstWord) && firstWord.Length >= 2)
                {
                    expandedSelf.Add(firstWord);
                }
            }

            for (var i = 0; i < mentions.Count; i++)
            {
                if (expandedSelf.Contains(mentions[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsIdentifierChar(char ch)
        {
            return char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-';
        }
    }
}
