using System;
using System.Globalization;
using Autodesk.Navisworks.Api.Clash;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    /// <summary>
    /// Represents a clash result or clash result group ready to be converted into an issue.
    /// </summary>
    internal sealed class ClashImportCandidate
    {
        public ClashImportCandidate(
            Guid testGuid,
            string testName,
            Guid itemGuid,
            bool isGroup,
            int childCount,
            string title,
            string description,
            ClashResultStatus clashStatus,
            string clashAssignee,
            double distance,
            string level,
            string location,
            string sourceReference,
            bool isAlreadyImported,
            IClashResult clashItem,
            string issueType = "Clash",
            string issueSubtype = "")
        {
            TestGuid = testGuid;
            TestName = testName ?? string.Empty;
            ItemGuid = itemGuid;
            IsGroup = isGroup;
            ChildCount = childCount;
            Title = title ?? string.Empty;
            Description = description ?? string.Empty;
            ClashStatus = clashStatus;
            ClashAssignee = clashAssignee ?? string.Empty;
            Distance = distance;
            Level = level ?? string.Empty;
            Location = location ?? string.Empty;
            SourceReference = sourceReference ?? string.Empty;
            IsAlreadyImported = isAlreadyImported;
            ClashItem = clashItem ?? throw new ArgumentNullException(nameof(clashItem));
            IssueType = string.IsNullOrWhiteSpace(issueType) ? "Clash" : issueType.Trim();
            IssueSubtype = issueSubtype ?? string.Empty;
        }

        public bool IsSelected { get; set; }
        public Guid TestGuid { get; }
        public string TestName { get; }
        public Guid ItemGuid { get; }
        public bool IsGroup { get; }
        public int ChildCount { get; }
        public string IssueType { get; }
        public string IssueSubtype { get; }

        public string TypeDisplay
        {
            get
            {
                return IsGroup
                    ? string.Format(CultureInfo.InvariantCulture, "Group ({0})", ChildCount)
                    : "Clash";
            }
        }

        public string Title { get; set; }
        public string Description { get; }
        public ClashResultStatus ClashStatus { get; }

        public string ClashStatusDisplay
        {
            get { return ClashStatus.ToString(); }
        }

        public string ClashAssignee { get; }
        public double Distance { get; }

        public string DistanceDisplay
        {
            get { return Distance.ToString("F3", CultureInfo.InvariantCulture); }
        }

        public string Level { get; set; }
        public string Location { get; set; }
        public string SourceReference { get; }
        public bool IsAlreadyImported { get; set; }

        public string StateDisplay
        {
            get { return IsAlreadyImported ? "Already Imported" : "Ready"; }
        }

        public IClashResult ClashItem { get; }
    }
}
