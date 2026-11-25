using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Activity
{
    public sealed class ActivityReadStateStore
    {
        private readonly object _gate = new object();
        private readonly Dictionary<Guid, DateTime> _issueReadUpToUtc = new Dictionary<Guid, DateTime>();
        private readonly HashSet<Guid> _readActivityIds = new HashSet<Guid>();

        public string FilePath { get; }
        public DateTime BaselineUtc { get; private set; }

        public ActivityReadStateStore(string modelKeyHash, string customFilePath = null, DateTime? defaultBaselineUtc = null)
        {
            if (!string.IsNullOrWhiteSpace(customFilePath))
            {
                FilePath = customFilePath;
            }
            else
            {
                var safeHash = SanitizeFileToken(modelKeyHash);
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var rootDir = string.IsNullOrWhiteSpace(localAppData)
                    ? Path.Combine(Path.GetTempPath(), "BIMIssueManager", "activity_state")
                    : Path.Combine(localAppData, "BIMIssueManager", "activity_state");
                FilePath = Path.Combine(rootDir, "activity_seen_" + safeHash + ".xml");
            }

            BaselineUtc = NormalizeUtc(defaultBaselineUtc ?? DateTime.UtcNow.AddDays(-7));
            Load();
        }

        public static bool IsSelfActor(string actor, IEnumerable<string> selfTokens)
        {
            if (string.IsNullOrWhiteSpace(actor) || selfTokens == null)
            {
                return false;
            }

            var trimmedActor = actor.Trim();
            foreach (var token in selfTokens)
            {
                if (!string.IsNullOrWhiteSpace(token)
                    && string.Equals(trimmedActor, token.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsUnread(TeamActivityItem item, IEnumerable<string> selfTokens)
        {
            if (item == null || item.IssueId == Guid.Empty)
            {
                return false;
            }

            if (IsSelfActor(item.Actor, selfTokens))
            {
                return false;
            }

            var occurredUtc = NormalizeUtc(item.OccurredAtUtc);
            lock (_gate)
            {
                if (occurredUtc <= BaselineUtc)
                {
                    return false;
                }

                if (item.ActivityId != Guid.Empty && _readActivityIds.Contains(item.ActivityId))
                {
                    return false;
                }

                if (_issueReadUpToUtc.TryGetValue(item.IssueId, out var seenUtc) && occurredUtc <= seenUtc)
                {
                    return false;
                }

                return true;
            }
        }

        public int CountUnread(IEnumerable<TeamActivityItem> activities, IEnumerable<string> selfTokens)
        {
            if (activities == null)
            {
                return 0;
            }

            var count = 0;
            foreach (var item in activities)
            {
                if (IsUnread(item, selfTokens))
                {
                    count++;
                }
            }

            return count;
        }

        public int CountUnreadIssues(IEnumerable<TeamActivityItem> activities, IEnumerable<string> selfTokens)
        {
            if (activities == null)
            {
                return 0;
            }

            var issueIds = new HashSet<Guid>();
            foreach (var item in activities)
            {
                if (item != null && item.IssueId != Guid.Empty && IsUnread(item, selfTokens))
                {
                    issueIds.Add(item.IssueId);
                }
            }

            return issueIds.Count;
        }

        public IssueUnreadBadgeKind GetIssueBadge(
            Guid issueId,
            IEnumerable<TeamActivityItem> activities,
            IEnumerable<string> selfTokens)
        {
            if (issueId == Guid.Empty || activities == null)
            {
                return IssueUnreadBadgeKind.None;
            }

            var hasCreated = false;
            var hasStatus = false;
            var hasComment = false;
            var hasUpdate = false;

            foreach (var item in activities)
            {
                if (item == null || item.IssueId != issueId || !IsUnread(item, selfTokens))
                {
                    continue;
                }

                switch (item.Kind)
                {
                    case TeamActivityKind.Created:
                        hasCreated = true;
                        break;
                    case TeamActivityKind.StatusChanged:
                        hasStatus = true;
                        break;
                    case TeamActivityKind.CommentAdded:
                        hasComment = true;
                        break;
                    case TeamActivityKind.Updated:
                        hasUpdate = true;
                        break;
                }
            }

            if (hasCreated)
            {
                return IssueUnreadBadgeKind.NewIssue;
            }

            if (hasStatus)
            {
                return IssueUnreadBadgeKind.StatusUpdated;
            }

            if (hasComment)
            {
                return IssueUnreadBadgeKind.CommentAdded;
            }

            return hasUpdate ? IssueUnreadBadgeKind.Updated : IssueUnreadBadgeKind.None;
        }

        public bool MarkIssueRead(Guid issueId, DateTime? upToUtc = null)
        {
            if (issueId == Guid.Empty)
            {
                return false;
            }

            var targetUtc = NormalizeUtc(upToUtc ?? DateTime.UtcNow.AddSeconds(2));
            bool changed;
            lock (_gate)
            {
                if (_issueReadUpToUtc.TryGetValue(issueId, out var existing) && existing >= targetUtc)
                {
                    return false;
                }

                _issueReadUpToUtc[issueId] = targetUtc;
                changed = true;
                SaveLocked();
            }

            return changed;
        }

        public bool MarkActivityRead(TeamActivityItem item)
        {
            if (item == null || item.IssueId == Guid.Empty)
            {
                return false;
            }

            var targetUtc = NormalizeUtc(item.OccurredAtUtc);
            var changed = false;
            lock (_gate)
            {
                if (item.ActivityId != Guid.Empty && _readActivityIds.Add(item.ActivityId))
                {
                    changed = true;
                }

                if (!_issueReadUpToUtc.TryGetValue(item.IssueId, out var existing) || existing < targetUtc)
                {
                    _issueReadUpToUtc[item.IssueId] = targetUtc;
                    changed = true;
                }

                if (changed)
                {
                    if (_readActivityIds.Count > 1500)
                    {
                        _readActivityIds.Clear();
                    }

                    SaveLocked();
                }
            }

            return changed;
        }

        public void MarkAllRead(IEnumerable<TeamActivityItem> activities = null, IEnumerable<Issue> issues = null)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(2);
            lock (_gate)
            {
                if (cutoff > BaselineUtc)
                {
                    BaselineUtc = cutoff;
                }

                if (activities != null)
                {
                    foreach (var item in activities)
                    {
                        if (item == null)
                        {
                            continue;
                        }

                        if (item.ActivityId != Guid.Empty)
                        {
                            _readActivityIds.Add(item.ActivityId);
                        }

                        if (item.IssueId != Guid.Empty)
                        {
                            var occurred = NormalizeUtc(item.OccurredAtUtc);
                            if (occurred > BaselineUtc)
                            {
                                BaselineUtc = occurred;
                            }

                            _issueReadUpToUtc[item.IssueId] = BaselineUtc;
                        }
                    }
                }

                if (issues != null)
                {
                    foreach (var issue in issues)
                    {
                        if (issue == null || issue.Id == Guid.Empty)
                        {
                            continue;
                        }

                        var updated = NormalizeUtc(issue.UpdatedAtUtc);
                        if (updated > BaselineUtc)
                        {
                            BaselineUtc = updated;
                        }

                        _issueReadUpToUtc[issue.Id] = BaselineUtc;
                    }
                }

                SaveLocked();
            }
        }

        private void Load()
        {
            lock (_gate)
            {
                if (!File.Exists(FilePath))
                {
                    SaveLocked();
                    return;
                }

                try
                {
                    var doc = new XmlDocument { XmlResolver = null };
                    using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null
                    }))
                    {
                        doc.Load(reader);
                    }

                    var root = doc.DocumentElement;
                    if (root == null)
                    {
                        return;
                    }

                    var baseAttr = root.GetAttribute("baselineUtc");
                    if (DateTime.TryParse(baseAttr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedBase))
                    {
                        BaselineUtc = NormalizeUtc(parsedBase);
                    }

                    _issueReadUpToUtc.Clear();
                    var issuesNode = root["Issues"];
                    if (issuesNode != null)
                    {
                        foreach (XmlElement el in issuesNode.ChildNodes.OfType<XmlElement>())
                        {
                            if (Guid.TryParse(el.GetAttribute("id"), out var issueId)
                                && DateTime.TryParse(el.GetAttribute("seenUtc"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var seenUtc))
                            {
                                _issueReadUpToUtc[issueId] = NormalizeUtc(seenUtc);
                            }
                        }
                    }

                    _readActivityIds.Clear();
                    var actsNode = root["Activities"];
                    if (actsNode != null)
                    {
                        foreach (XmlElement el in actsNode.ChildNodes.OfType<XmlElement>())
                        {
                            if (Guid.TryParse(el.GetAttribute("id"), out var actId))
                            {
                                _readActivityIds.Add(actId);
                            }
                        }
                    }
                }
                catch
                {
                    // Corrupted local read-state cache should never block issue management.
                }
            }
        }

        private void SaveLocked()
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var doc = new XmlDocument { XmlResolver = null };
                var root = doc.CreateElement("ActivityReadState");
                root.SetAttribute("baselineUtc", BaselineUtc.ToString("O", CultureInfo.InvariantCulture));
                doc.AppendChild(root);

                var issuesEl = doc.CreateElement("Issues");
                foreach (var kv in _issueReadUpToUtc)
                {
                    var el = doc.CreateElement("Issue");
                    el.SetAttribute("id", kv.Key.ToString("D"));
                    el.SetAttribute("seenUtc", kv.Value.ToString("O", CultureInfo.InvariantCulture));
                    issuesEl.AppendChild(el);
                }
                root.AppendChild(issuesEl);

                var actsEl = doc.CreateElement("Activities");
                foreach (var id in _readActivityIds.Take(1000))
                {
                    var el = doc.CreateElement("Activity");
                    el.SetAttribute("id", id.ToString("D"));
                    actsEl.AppendChild(el);
                }
                root.AppendChild(actsEl);

                var tempPath = FilePath + ".tmp";
                using (var writer = new XmlTextWriter(tempPath, Encoding.UTF8))
                {
                    writer.Formatting = Formatting.Indented;
                    doc.Save(writer);
                }

                if (File.Exists(FilePath))
                {
                    File.Replace(tempPath, FilePath, null);
                }
                else
                {
                    File.Move(tempPath, FilePath);
                }
            }
            catch
            {
            }
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc)
            {
                return value;
            }

            if (value.Kind == DateTimeKind.Local)
            {
                return value.ToUniversalTime();
            }

            return DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        private static string SanitizeFileToken(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var clean = new string(raw.Where(char.IsLetterOrDigit).ToArray());
                if (clean.Length >= 8)
                {
                    return clean.Length > 32 ? clean.Substring(0, 32) : clean;
                }
            }

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw ?? string.Empty));
                return BitConverter.ToString(bytes, 0, 8).Replace("-", string.Empty).ToLowerInvariant();
            }
        }
    }
}
