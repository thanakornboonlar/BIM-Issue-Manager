using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace BIMIssueManager.AddIn.Domain
{
    public enum IssueStatus
    {
        Open,
        InProgress,
        Pending,
        InReview,
        Closed
    }

    internal static class IssueStatusDisplay
    {
        internal static bool IsClosed(IssueStatus status)
        {
            return status == IssueStatus.Closed;
        }

        internal static bool TryParseFlexible(string value, out IssueStatus status)
        {
            status = IssueStatus.Open;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value.Trim();
            if (string.Equals(trimmed, "Open", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Active", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "New", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "เปิด", StringComparison.Ordinal))
            {
                status = IssueStatus.Open;
                return true;
            }

            if (string.Equals(trimmed, "InProgress", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "In Progress", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "กำลังดำเนินการ", StringComparison.Ordinal))
            {
                status = IssueStatus.InProgress;
                return true;
            }

            if (string.Equals(trimmed, "Pending", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "รอดำเนินการ", StringComparison.Ordinal))
            {
                status = IssueStatus.Pending;
                return true;
            }

            if (string.Equals(trimmed, "InReview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "In Review", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Pending Review", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "รอตรวจสอบ", StringComparison.Ordinal))
            {
                status = IssueStatus.InReview;
                return true;
            }

            if (string.Equals(trimmed, "Closed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Approved", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Resolved", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "ปิดแล้ว", StringComparison.Ordinal))
            {
                status = IssueStatus.Closed;
                return true;
            }

            return false;
        }

        internal static string GetCanonicalName(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return "Open";
                case IssueStatus.InProgress:
                    return "In Progress";
                case IssueStatus.Pending:
                    return "Pending";
                case IssueStatus.InReview:
                    return "In Review";
                case IssueStatus.Closed:
                    return "Closed";
                default:
                    throw new ArgumentOutOfRangeException(nameof(status));
            }
        }

        internal static string GetDisplayName(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                case IssueStatus.InProgress:
                case IssueStatus.Pending:
                case IssueStatus.InReview:
                case IssueStatus.Closed:
                    return BIMIssueManager.AddIn.Presentation.Localization.Loc.Status(status);
                default:
                    throw new ArgumentOutOfRangeException(nameof(status));
            }
        }
    }

    public enum IssuePriority
    {
        Low,
        Normal,
        High,
        Critical
    }

    public static class IssuePriorityDisplay
    {
        public static bool TryParseFlexible(string value, out IssuePriority priority)
        {
            priority = IssuePriority.Normal;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value.Trim();
            if (Enum.TryParse(trimmed, true, out priority) && Enum.IsDefined(typeof(IssuePriority), priority))
            {
                return true;
            }

            if (string.Equals(trimmed, "ต่ำ", StringComparison.Ordinal))
            {
                priority = IssuePriority.Low;
                return true;
            }

            if (string.Equals(trimmed, "ปกติ", StringComparison.Ordinal))
            {
                priority = IssuePriority.Normal;
                return true;
            }

            if (string.Equals(trimmed, "สูง", StringComparison.Ordinal))
            {
                priority = IssuePriority.High;
                return true;
            }

            if (string.Equals(trimmed, "วิกฤต", StringComparison.Ordinal))
            {
                priority = IssuePriority.Critical;
                return true;
            }

            return false;
        }
    }

    public enum IssueSourceType
    {
        Manual,
        Clash,
        Bcf,
        Viewpoint
    }

    public static class IssueRootCausePresets
    {
        public static readonly string[] All =
        {
            "Design Conflict",
            "Clearance / Space",
            "Modeling Oversight",
            "Constructability",
            "Missing Info"
        };
    }

    public static class IssueTypePresets
    {
        public static readonly string[] AllTypes =
        {
            "Coordination",
            "Clash",
            "Design",
            "Quality",
            "Safety"
        };

        private static readonly IReadOnlyDictionary<string, string[]> SubtypesByType =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Coordination"] = new[] { "Cross-Discipline", "Routing", "Access & Maintenance" },
                ["Clash"] = new[] { "Hard Clash", "Clearance", "Duplicate" },
                ["Design"] = new[] { "Architectural", "Structural", "MEP", "Missing Info" },
                ["Quality"] = new[] { "Modeling Standard", "Naming / Metadata", "Geometry" },
                ["Safety"] = new[] { "Egress / Fire", "Guardrail / Fall", "Equipment Clearance" }
            };

        public static IReadOnlyList<string> GetSubtypes(string issueType)
        {
            if (string.IsNullOrWhiteSpace(issueType))
            {
                return Array.Empty<string>();
            }

            string[] subtypes;
            return SubtypesByType.TryGetValue(issueType.Trim(), out subtypes)
                ? subtypes
                : Array.Empty<string>();
        }
    }

    public sealed class Issue
    {
        public Guid Id { get; }
        public long IssueNumber { get; private set; }

        public static string FormatDisplayId(long issueNumber)
        {
            return issueNumber <= 0
                ? string.Empty
                : "ISSUE-" + issueNumber.ToString("D3", CultureInfo.InvariantCulture);
        }

        public string DisplayId
        {
            get { return FormatDisplayId(IssueNumber); }
        }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public IssueStatus Status { get; private set; }
        public IssuePriority Priority { get; private set; }
        public string Assignee { get; private set; }
        public DateTime? StartDate { get; private set; }
        public DateTime? DueDate { get; private set; }
        public string Level { get; private set; }
        public string Location { get; private set; }
        public DateTime CreatedAtUtc { get; }
        public DateTime UpdatedAtUtc { get; private set; }
        public IssueSourceType SourceType { get; private set; }
        public string SourceReference { get; private set; }
        public string ViewpointReference { get; private set; }
        public string RootCause { get; private set; }
        public string IssueType { get; private set; }
        public string IssueSubtype { get; private set; }
        public bool IsPublished { get; private set; }
        public IReadOnlyList<string> Watchers { get; private set; }
        public string WatchersDisplay
        {
            get
            {
                return Watchers == null || Watchers.Count == 0
                    ? string.Empty
                    : string.Join("; ", Watchers);
            }
        }
        public IReadOnlyDictionary<Guid, string> CustomFieldValues { get; private set; }
        public double? PinX { get; private set; }
        public double? PinY { get; private set; }
        public double? PinZ { get; private set; }
        public bool HasPinPosition => PinX.HasValue && PinY.HasValue && PinZ.HasValue;
        public CoordinateSystemMode CoordinateMode { get; private set; } = CoordinateSystemMode.Shared;
        public double? PinMetersX { get; private set; }
        public double? PinMetersY { get; private set; }
        public double? PinMetersZ { get; private set; }
        public bool HasPinMeters => PinMetersX.HasValue && PinMetersY.HasValue && PinMetersZ.HasValue;
        public IssueCameraPose CameraPose { get; private set; }
        public IReadOnlyList<IssueElementRef> ElementRefs { get; private set; } = Array.Empty<IssueElementRef>();
        public string CreatedBy { get; private set; } = string.Empty;
        public string UpdatedBy { get; private set; } = string.Empty;
        public string ClosedBy { get; private set; } = string.Empty;
        public DateTime? ClosedAtUtc { get; private set; }

        public Issue(
            string title,
            string description = null,
            IssueStatus status = IssueStatus.Open,
            IssuePriority priority = IssuePriority.Normal,
            string assignee = null,
            IssueSourceType sourceType = IssueSourceType.Manual,
            string sourceReference = null,
            string viewpointReference = null,
            DateTime? dueDate = null,
            string level = null,
            string location = null,
            string rootCause = null,
            double? pinX = null,
            double? pinY = null,
            double? pinZ = null,
            string issueType = null,
            string issueSubtype = null,
            DateTime? startDate = null,
            bool isPublished = true,
            IEnumerable<string> watchers = null,
            IEnumerable<KeyValuePair<Guid, string>> customFieldValues = null,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared,
            double? pinMetersX = null,
            double? pinMetersY = null,
            double? pinMetersZ = null,
            IssueCameraPose cameraPose = null,
            IEnumerable<IssueElementRef> elementRefs = null,
            string createdBy = null,
            string updatedBy = null,
            string closedBy = null,
            DateTime? closedAtUtc = null)
        {
            Id = Guid.NewGuid();
            CreatedAtUtc = DateTime.UtcNow;
            UpdatedAtUtc = CreatedAtUtc;
            SetValues(title, description, status, priority, assignee);
            SetSource(sourceType, sourceReference);
            SetViewpointReference(viewpointReference);
            StartDate = NormalizeDueDate(startDate);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level, location);
            SetRootCause(rootCause);
            SetTypeAndSubtype(issueType, issueSubtype);
            IsPublished = isPublished;
            SetWatchers(watchers);
            SetCustomFieldValues(customFieldValues);
            SetPinPosition(pinX, pinY, pinZ);
            SetCoordinateMode(coordinateMode);
            SetPinMeters(pinMetersX, pinMetersY, pinMetersZ);
            SetCameraPose(cameraPose);
            SetElementRefs(elementRefs);
            SetActorMetadata(createdBy, updatedBy, closedBy, closedAtUtc);
        }

        internal Issue(
            Guid id,
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee,
            DateTime createdAtUtc,
            DateTime updatedAtUtc,
            IssueSourceType sourceType = IssueSourceType.Manual,
            string sourceReference = null,
            string viewpointReference = null,
            DateTime? dueDate = null,
            string level = null,
            string location = null,
            long issueNumber = 0,
            string rootCause = null,
            double? pinX = null,
            double? pinY = null,
            double? pinZ = null,
            string issueType = null,
            string issueSubtype = null,
            DateTime? startDate = null,
            bool isPublished = true,
            IEnumerable<string> watchers = null,
            IEnumerable<KeyValuePair<Guid, string>> customFieldValues = null,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared,
            double? pinMetersX = null,
            double? pinMetersY = null,
            double? pinMetersZ = null,
            IssueCameraPose cameraPose = null,
            IEnumerable<IssueElementRef> elementRefs = null,
            string createdBy = null,
            string updatedBy = null,
            string closedBy = null,
            DateTime? closedAtUtc = null)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(id));
            }

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Creation time must be UTC.", nameof(createdAtUtc));
            }

            if (updatedAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Update time must be UTC.", nameof(updatedAtUtc));
            }

            Id = id;
            SetIssueNumber(issueNumber);
            CreatedAtUtc = createdAtUtc;
            UpdatedAtUtc = updatedAtUtc;
            SetValues(title, description, status, priority, assignee);
            SetSource(sourceType, sourceReference);
            SetViewpointReference(viewpointReference);
            StartDate = NormalizeDueDate(startDate);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level, location);
            SetRootCause(rootCause);
            SetTypeAndSubtype(issueType, issueSubtype);
            IsPublished = isPublished;
            SetWatchers(watchers);
            SetCustomFieldValues(customFieldValues);
            SetPinPosition(pinX, pinY, pinZ);
            SetCoordinateMode(coordinateMode);
            SetPinMeters(pinMetersX, pinMetersY, pinMetersZ);
            SetCameraPose(cameraPose);
            SetElementRefs(elementRefs);
            SetActorMetadata(createdBy, updatedBy, closedBy, closedAtUtc);
        }

        internal void AssignIssueNumber(long issueNumber)
        {
            if (issueNumber <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(issueNumber));
            }

            if (IssueNumber != 0 && IssueNumber != issueNumber)
            {
                throw new InvalidOperationException(
                    "The issue already has a different issue number.");
            }

            IssueNumber = issueNumber;
        }

        private void SetIssueNumber(long issueNumber)
        {
            if (issueNumber < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(issueNumber));
            }

            IssueNumber = issueNumber;
        }

        public void Update(
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee,
            DateTime? dueDate = null,
            string level = null,
            string location = null,
            string rootCause = null)
        {
            var wasClosed = Status == IssueStatus.Closed;
            SetValues(title, description, status, priority, assignee);
            DueDate = NormalizeDueDate(dueDate);
            SetLocationAndLevel(level ?? Level, location ?? Location);
            SetRootCause(rootCause ?? RootCause);
            UpdatedAtUtc = DateTime.UtcNow;
            if (Status != IssueStatus.Closed)
            {
                ClosedBy = string.Empty;
                ClosedAtUtc = null;
            }
            else if (!wasClosed && !ClosedAtUtc.HasValue)
            {
                ClosedAtUtc = UpdatedAtUtc;
            }
        }

        public void SetActorMetadata(
            string createdBy,
            string updatedBy,
            string closedBy,
            DateTime? closedAtUtc)
        {
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? string.Empty : createdBy.Trim();
            UpdatedBy = string.IsNullOrWhiteSpace(updatedBy) ? CreatedBy : updatedBy.Trim();
            if (Status == IssueStatus.Closed)
            {
                ClosedBy = string.IsNullOrWhiteSpace(closedBy) ? string.Empty : closedBy.Trim();
                ClosedAtUtc = closedAtUtc.HasValue
                    ? (closedAtUtc.Value.Kind == DateTimeKind.Utc
                        ? closedAtUtc.Value
                        : closedAtUtc.Value.ToUniversalTime())
                    : (DateTime?)null;
            }
            else
            {
                ClosedBy = string.Empty;
                ClosedAtUtc = null;
            }
        }

        internal void StampActorsForCreate(string actor)
        {
            var resolved = string.IsNullOrWhiteSpace(actor) ? "User" : actor.Trim();
            if (string.IsNullOrWhiteSpace(CreatedBy))
            {
                CreatedBy = resolved;
            }

            if (string.IsNullOrWhiteSpace(UpdatedBy))
            {
                UpdatedBy = CreatedBy;
            }

            if (Status == IssueStatus.Closed)
            {
                if (string.IsNullOrWhiteSpace(ClosedBy))
                {
                    ClosedBy = UpdatedBy;
                }

                if (!ClosedAtUtc.HasValue)
                {
                    ClosedAtUtc = UpdatedAtUtc;
                }
            }
            else
            {
                ClosedBy = string.Empty;
                ClosedAtUtc = null;
            }
        }

        internal void StampActorsForUpdate(Issue previousIssue, string actor)
        {
            var resolved = string.IsNullOrWhiteSpace(actor) ? "User" : actor.Trim();
            if (string.IsNullOrWhiteSpace(CreatedBy))
            {
                CreatedBy = previousIssue != null && !string.IsNullOrWhiteSpace(previousIssue.CreatedBy)
                    ? previousIssue.CreatedBy
                    : string.Empty;
            }

            UpdatedBy = resolved;
            if (Status != IssueStatus.Closed)
            {
                ClosedBy = string.Empty;
                ClosedAtUtc = null;
            }
            else if (previousIssue == null || previousIssue.Status != IssueStatus.Closed)
            {
                ClosedBy = string.IsNullOrWhiteSpace(ClosedBy) ? resolved : ClosedBy.Trim();
                ClosedAtUtc = ClosedAtUtc ?? UpdatedAtUtc;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(ClosedBy))
                {
                    ClosedBy = !string.IsNullOrWhiteSpace(previousIssue.ClosedBy)
                        ? previousIssue.ClosedBy
                        : resolved;
                }

                ClosedAtUtc = ClosedAtUtc ?? previousIssue.ClosedAtUtc ?? UpdatedAtUtc;
            }
        }

        public void SetTypeAndSubtype(string issueType, string issueSubtype)
        {
            IssueType = string.IsNullOrWhiteSpace(issueType)
                ? string.Empty
                : issueType.Trim();
            IssueSubtype = string.IsNullOrWhiteSpace(issueSubtype)
                ? string.Empty
                : issueSubtype.Trim();
        }

        public void SetStartDate(DateTime? startDate)
        {
            StartDate = NormalizeDueDate(startDate);
        }

        public void SetPublished(bool isPublished)
        {
            IsPublished = isPublished;
            UpdatedAtUtc = DateTime.UtcNow;
        }

        public void SetWatchers(IEnumerable<string> watchers)
        {
            Watchers = NormalizeWatchers(watchers);
        }

        public void SetCustomFieldValues(IEnumerable<KeyValuePair<Guid, string>> values)
        {
            var dict = new Dictionary<Guid, string>();
            if (values != null)
            {
                foreach (var pair in values)
                {
                    if (pair.Key == Guid.Empty || string.IsNullOrWhiteSpace(pair.Value))
                    {
                        continue;
                    }

                    dict[pair.Key] = pair.Value.Trim();
                }
            }

            CustomFieldValues = new ReadOnlyDictionary<Guid, string>(dict);
        }

        public string GetCustomFieldValue(Guid fieldId)
        {
            if (fieldId == Guid.Empty || CustomFieldValues == null)
            {
                return string.Empty;
            }

            string value;
            return CustomFieldValues.TryGetValue(fieldId, out value)
                ? value
                : string.Empty;
        }

        public static IReadOnlyList<string> ParseWatchersText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            return NormalizeWatchers(text.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static IReadOnlyList<string> NormalizeWatchers(IEnumerable<string> watchers)
        {
            if (watchers == null)
            {
                return Array.Empty<string>();
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var raw in watchers)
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

        public void SetRootCause(string rootCause)
        {
            RootCause = string.IsNullOrWhiteSpace(rootCause)
                ? string.Empty
                : rootCause.Trim();
        }

        public void SetPinPosition(double? pinX, double? pinY, double? pinZ)
        {
            if (pinX.HasValue && pinY.HasValue && pinZ.HasValue
                && !double.IsNaN(pinX.Value) && !double.IsInfinity(pinX.Value)
                && !double.IsNaN(pinY.Value) && !double.IsInfinity(pinY.Value)
                && !double.IsNaN(pinZ.Value) && !double.IsInfinity(pinZ.Value))
            {
                PinX = pinX;
                PinY = pinY;
                PinZ = pinZ;
                return;
            }

            PinX = null;
            PinY = null;
            PinZ = null;
        }

        public void SetCoordinateMode(CoordinateSystemMode mode)
        {
            CoordinateMode = Enum.IsDefined(typeof(CoordinateSystemMode), mode)
                ? mode
                : CoordinateSystemMode.Shared;
        }

        public void SetPinMeters(double? pinMetersX, double? pinMetersY, double? pinMetersZ)
        {
            if (pinMetersX.HasValue && pinMetersY.HasValue && pinMetersZ.HasValue
                && IssueCameraPose.IsFinite(pinMetersX.Value)
                && IssueCameraPose.IsFinite(pinMetersY.Value)
                && IssueCameraPose.IsFinite(pinMetersZ.Value))
            {
                PinMetersX = pinMetersX;
                PinMetersY = pinMetersY;
                PinMetersZ = pinMetersZ;
                return;
            }

            PinMetersX = null;
            PinMetersY = null;
            PinMetersZ = null;
        }

        public void SetCameraPose(IssueCameraPose cameraPose)
        {
            CameraPose = cameraPose != null && cameraPose.IsValid()
                ? cameraPose.Clone()
                : null;
        }

        public void SetElementRefs(IEnumerable<IssueElementRef> elementRefs)
        {
            ElementRefs = SpatialMetadataSerializer.NormalizeElementRefs(elementRefs);
        }

        public void TouchUpdatedAt(DateTime? utcNow = null)
        {
            var next = (utcNow ?? DateTime.UtcNow).ToUniversalTime();
            UpdatedAtUtc = next > UpdatedAtUtc ? next : UpdatedAtUtc.AddMilliseconds(1);
        }

        public void CopySpatialMetadataFrom(Issue source)
        {
            if (source == null)
            {
                return;
            }

            SetCoordinateMode(source.CoordinateMode);
            SetPinMeters(source.PinMetersX, source.PinMetersY, source.PinMetersZ);
            SetCameraPose(source.CameraPose);
            SetElementRefs(source.ElementRefs);
        }

        private static DateTime? NormalizeDueDate(DateTime? dueDate)
        {
            return dueDate.HasValue
                ? (DateTime?)dueDate.Value.Date
                : null;
        }

        private void SetValues(
            string title,
            string description,
            IssueStatus status,
            IssuePriority priority,
            string assignee)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException("Title is required.", nameof(title));
            }

            if (!Enum.IsDefined(typeof(IssueStatus), status))
            {
                throw new ArgumentOutOfRangeException(nameof(status));
            }

            if (!Enum.IsDefined(typeof(IssuePriority), priority))
            {
                throw new ArgumentOutOfRangeException(nameof(priority));
            }

            Title = title.Trim();
            Description = description ?? string.Empty;
            Status = status;
            Priority = priority;
            Assignee = string.IsNullOrWhiteSpace(assignee)
                ? string.Empty
                : assignee.Trim();
        }

        private void SetSource(
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (!Enum.IsDefined(typeof(IssueSourceType), sourceType))
            {
                throw new ArgumentOutOfRangeException(nameof(sourceType));
            }

            var normalizedReference = SourceIdentity.Normalize(sourceType, sourceReference);

            if (sourceType != IssueSourceType.Manual
                && normalizedReference.Length == 0)
            {
                throw new ArgumentException(
                    "A source reference is required for imported issues.",
                    nameof(sourceReference));
            }

            SourceType = sourceType;
            SourceReference = normalizedReference;
        }

        private void SetViewpointReference(string viewpointReference)
        {
            ViewpointReference = string.IsNullOrWhiteSpace(viewpointReference)
                ? string.Empty
                : viewpointReference.Trim();
        }

        private void SetLocationAndLevel(string level, string location)
        {
            Level = string.IsNullOrWhiteSpace(level)
                ? string.Empty
                : level.Trim();
            Location = string.IsNullOrWhiteSpace(location)
                ? string.Empty
                : location.Trim();
        }
    }
}
