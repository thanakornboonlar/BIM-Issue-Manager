using System;
using System.IO;

namespace BIMIssueManager.AddIn.Domain
{
    internal static class SourceIdentity
    {
        internal static string Clash(Guid test, Guid item, bool group)
        {
            if (test == Guid.Empty || item == Guid.Empty) throw new InvalidDataException("Missing clash test or item GUID.");
            return (group ? "ClashGroup/" : "Clash/") + test.ToString("D") + "/" + item.ToString("D");
        }

        internal static string Normalize(IssueSourceType type, string reference)
        {
            var value = (reference ?? "").Trim();
            if (value.IndexOf('\0') >= 0) throw new InvalidDataException("Invalid source identity.");
            if (type == IssueSourceType.Bcf && Guid.TryParse(value, out var topic))
                return topic.ToString("D");
            var parts = value.Split('/');
            if (type == IssueSourceType.Viewpoint && parts.Length == 2 &&
                parts[0].Equals("Viewpoint", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(parts[1], out var view))
                return "Viewpoint/" + view.ToString("D");
            if (type == IssueSourceType.Clash && parts.Length == 3 && Guid.TryParse(parts[1], out var test) &&
                Guid.TryParse(parts[2], out var item))
            {
                if (parts[0].Equals("Clash", StringComparison.OrdinalIgnoreCase)) return Clash(test, item, false);
                if (parts[0].Equals("ClashGroup", StringComparison.OrdinalIgnoreCase)) return Clash(test, item, true);
            }
            return value;
        }
    }
}
