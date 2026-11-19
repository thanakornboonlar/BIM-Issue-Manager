using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMIssueManager.AddIn.Domain
{
    /// <summary>
    /// Represents a reusable saved filter preset stored in SQLite (Schema v15).
    /// </summary>
    public sealed class SavedFilterView
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string IconTag { get; set; } = "📌";
        public string SearchText { get; set; } = string.Empty;
        public string StatusesCsv { get; set; } = string.Empty;
        public string PrioritiesCsv { get; set; } = string.Empty;
        public string AssigneesCsv { get; set; } = string.Empty;
        public string DueFiltersCsv { get; set; } = string.Empty;
        public string SourcesCsv { get; set; } = string.Empty;
        public string TypesCsv { get; set; } = string.Empty;
        public string RootCausesCsv { get; set; } = string.Empty;
        public string VisibilityCsv { get; set; } = string.Empty;
        public string WatchersCsv { get; set; } = string.Empty;
        public int DisplayOrder { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public SavedFilterView Clone()
        {
            return new SavedFilterView
            {
                Id = Id,
                Name = Name ?? string.Empty,
                IconTag = IconTag ?? string.Empty,
                SearchText = SearchText ?? string.Empty,
                StatusesCsv = StatusesCsv ?? string.Empty,
                PrioritiesCsv = PrioritiesCsv ?? string.Empty,
                AssigneesCsv = AssigneesCsv ?? string.Empty,
                DueFiltersCsv = DueFiltersCsv ?? string.Empty,
                SourcesCsv = SourcesCsv ?? string.Empty,
                TypesCsv = TypesCsv ?? string.Empty,
                RootCausesCsv = RootCausesCsv ?? string.Empty,
                VisibilityCsv = VisibilityCsv ?? string.Empty,
                WatchersCsv = WatchersCsv ?? string.Empty,
                DisplayOrder = DisplayOrder,
                CreatedAtUtc = CreatedAtUtc
            };
        }

        private const string EmptyItemSentinel = "__EMPTY__";

        public static string JoinCsv(IEnumerable<string> values)
        {
            if (values == null)
            {
                return string.Empty;
            }

            var items = values
                .Select(v => string.IsNullOrEmpty(v) ? EmptyItemSentinel : v)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return items.Count == 0 ? string.Empty : string.Join("|", items);
        }

        public static IList<string> ParseCsv(string csv)
        {
            if (string.IsNullOrEmpty(csv))
            {
                return new List<string>();
            }

            return csv.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => string.Equals(v, EmptyItemSentinel, StringComparison.Ordinal) ? string.Empty : v)
                .ToList();
        }
    }
}
