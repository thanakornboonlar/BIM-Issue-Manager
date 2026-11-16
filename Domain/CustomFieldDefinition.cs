using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMIssueManager.AddIn.Domain
{
    public enum CustomFieldType
    {
        Text = 0,
        Dropdown = 1,
        Number = 2,
        Date = 3,
        Checkbox = 4
    }

    public sealed class CustomFieldDefinition
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public CustomFieldType FieldType { get; set; } = CustomFieldType.Text;
        public IList<string> Options { get; set; } = new List<string>();
        public int DisplayOrder { get; set; }
        public bool IsRequired { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public string OptionsText
        {
            get
            {
                var normalized = NormalizeOptions(Options);
                return normalized.Count == 0
                    ? string.Empty
                    : string.Join(Environment.NewLine, normalized);
            }
        }

        public CustomFieldDefinition Clone()
        {
            return new CustomFieldDefinition
            {
                Id = Id == Guid.Empty ? Guid.NewGuid() : Id,
                Name = Name ?? string.Empty,
                FieldType = FieldType,
                Options = NormalizeOptions(Options).ToList(),
                DisplayOrder = DisplayOrder,
                IsRequired = IsRequired,
                IsActive = IsActive,
                CreatedAtUtc = CreatedAtUtc
            };
        }

        public static IReadOnlyList<string> ParseOptionsText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            return NormalizeOptions(
                text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static IReadOnlyList<string> NormalizeOptions(IEnumerable<string> options)
        {
            if (options == null)
            {
                return Array.Empty<string>();
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var raw in options)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (seen.Add(trimmed))
                {
                    list.Add(trimmed);
                }
            }

            return list.AsReadOnly();
        }
    }
}
