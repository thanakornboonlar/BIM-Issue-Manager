using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class IssueTemplate
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string TitlePrefix { get; set; } = string.Empty;
        public string DefaultDescription { get; set; } = string.Empty;
        public string IssueType { get; set; } = string.Empty;
        public string IssueSubtype { get; set; } = string.Empty;
        public IssueStatus DefaultStatus { get; set; } = IssueStatus.Open;
        public IssuePriority DefaultPriority { get; set; } = IssuePriority.Normal;
        public string DefaultAssignee { get; set; } = string.Empty;
        public IList<string> DefaultWatchers { get; set; } = new List<string>();
        public string DefaultRootCause { get; set; } = string.Empty;
        public int? DefaultDueDaysOffset { get; set; }
        public bool DefaultIsPublished { get; set; } = true;

        public IssueTemplate Clone()
        {
            return new IssueTemplate
            {
                Id = Id == Guid.Empty ? Guid.NewGuid() : Id,
                Name = Name ?? string.Empty,
                TitlePrefix = TitlePrefix ?? string.Empty,
                DefaultDescription = DefaultDescription ?? string.Empty,
                IssueType = IssueType ?? string.Empty,
                IssueSubtype = IssueSubtype ?? string.Empty,
                DefaultStatus = DefaultStatus,
                DefaultPriority = DefaultPriority,
                DefaultAssignee = DefaultAssignee ?? string.Empty,
                DefaultWatchers = new List<string>(
                    Issue.NormalizeWatchers(DefaultWatchers)),
                DefaultRootCause = DefaultRootCause ?? string.Empty,
                DefaultDueDaysOffset = DefaultDueDaysOffset.HasValue && DefaultDueDaysOffset.Value >= 0
                    ? DefaultDueDaysOffset
                    : null,
                DefaultIsPublished = DefaultIsPublished
            };
        }

        public string WatchersDisplay
        {
            get
            {
                var normalized = Issue.NormalizeWatchers(DefaultWatchers);
                return normalized.Count == 0
                    ? string.Empty
                    : string.Join("; ", normalized);
            }
        }
    }
}
