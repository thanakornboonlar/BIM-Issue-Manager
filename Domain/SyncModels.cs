using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public enum SyncExportScope
    {
        IncrementalDelta = 0,
        FilteredSubset = 1,
        AllPublished = 2
    }

    public enum SyncItemActionKind
    {
        NewIssue = 0,
        FastForwardUpdate = 1,
        Conflict = 2,
        DeletedTombstone = 3,
        Unchanged = 4
    }

    public enum SyncResolutionDecision
    {
        ApplyIncoming = 0,
        KeepLocal = 1,
        MergeCommentsOnly = 2,
        Skip = 3,
        DeleteLocal = 4
    }

    public enum CoordinateSystemMode
    {
        Shared = 0,
        ProjectInternal = 1
    }

    public enum ChannelAutoSyncStatus
    {
        Disabled = 0,
        Synced = 1,
        Syncing = 2,
        Conflict = 3,
        Offline = 4,
        Error = 5
    }

    public sealed class OneDriveSyncChannelMetadata
    {
        public Guid ChannelId { get; set; }
        public string ProjectName { get; set; } = string.Empty;
        public CoordinateSystemMode CoordinateMode { get; set; } = CoordinateSystemMode.Shared;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string CreatedBy { get; set; } = string.Empty;
    }

    public sealed class OneDriveSyncBinding
    {
        public string DatabaseId { get; set; } = string.Empty;
        public string ModelKeyHash { get; set; } = string.Empty;
        public Guid ChannelId { get; set; }
        public string FolderPath { get; set; } = string.Empty;
        public bool AutoSyncEnabled { get; set; } = true;
        public CoordinateSystemMode CoordinateMode { get; set; } = CoordinateSystemMode.Shared;
        public DateTime? LastPushWatermarkUtc { get; set; }

        public bool IsConfigured => ChannelId != Guid.Empty && !string.IsNullOrWhiteSpace(FolderPath);

        public OneDriveSyncBinding Clone()
        {
            return new OneDriveSyncBinding
            {
                DatabaseId = DatabaseId ?? string.Empty,
                ModelKeyHash = ModelKeyHash ?? string.Empty,
                ChannelId = ChannelId,
                FolderPath = FolderPath ?? string.Empty,
                AutoSyncEnabled = AutoSyncEnabled,
                CoordinateMode = CoordinateMode,
                LastPushWatermarkUtc = LastPushWatermarkUtc
            };
        }
    }

    public sealed class CloudSyncBinding
    {
        public string DatabaseId { get; set; } = string.Empty;
        public string ModelKeyHash { get; set; } = string.Empty;
        public string ApiBaseUrl { get; set; } = string.Empty;
        public string ProjectId { get; set; } = string.Empty;
        public string BuildingId { get; set; } = string.Empty;
        public string ProjectCode { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public string BuildingCode { get; set; } = string.Empty;
        public string BuildingName { get; set; } = string.Empty;
        public string CoordinateMode { get; set; } = string.Empty;
        public string EffectiveRole { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public bool AutoSyncEnabled { get; set; } = true;
        public DateTime? LastPushWatermarkUtc { get; set; }
        public DateTime? LastPullWatermarkUtc { get; set; }

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(ApiBaseUrl)
            && !string.IsNullOrWhiteSpace(ProjectId)
            && !string.IsNullOrWhiteSpace(BuildingId);

        public bool UsesPairingToken => !string.IsNullOrWhiteSpace(Token);

        public bool IsReadOnlyPullOnly =>
            string.Equals((EffectiveRole ?? string.Empty).Trim(), "Watcher", StringComparison.OrdinalIgnoreCase);

        public string ShortTargetTag
        {
            get
            {
                var pCode = (ProjectCode ?? string.Empty).Trim();
                var bCode = (BuildingCode ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(pCode) && !string.IsNullOrEmpty(bCode))
                {
                    return pCode + "/" + bCode;
                }
                if (!string.IsNullOrWhiteSpace(Label))
                {
                    return Label.Trim();
                }
                if (!string.IsNullOrEmpty(bCode))
                {
                    return bCode;
                }
                return (BuildingId ?? string.Empty).Trim();
            }
        }

        public string DisplayTargetLabel
        {
            get
            {
                var pCode = (ProjectCode ?? string.Empty).Trim();
                var pName = (ProjectName ?? string.Empty).Trim();
                var bCode = (BuildingCode ?? string.Empty).Trim();
                var bName = (BuildingName ?? string.Empty).Trim();
                var projPart = !string.IsNullOrEmpty(pCode) && !string.IsNullOrEmpty(pName)
                    ? pCode + " · " + pName
                    : (!string.IsNullOrEmpty(pCode) ? pCode : pName);
                var bldPart = !string.IsNullOrEmpty(bCode) && !string.IsNullOrEmpty(bName)
                    ? bCode + " · " + bName
                    : (!string.IsNullOrEmpty(bCode) ? bCode : bName);
                if (!string.IsNullOrEmpty(projPart) && !string.IsNullOrEmpty(bldPart))
                {
                    return projPart + " / " + bldPart;
                }
                if (!string.IsNullOrWhiteSpace(Label))
                {
                    return Label.Trim();
                }
                return ((ProjectId ?? string.Empty).Trim() + " / " + (BuildingId ?? string.Empty).Trim()).Trim(' ', '/');
            }
        }

        public CloudSyncBinding Clone()
        {
            return new CloudSyncBinding
            {
                DatabaseId = DatabaseId ?? string.Empty,
                ModelKeyHash = ModelKeyHash ?? string.Empty,
                ApiBaseUrl = NormalizeApiBaseUrl(ApiBaseUrl),
                ProjectId = ProjectId ?? string.Empty,
                BuildingId = BuildingId ?? string.Empty,
                ProjectCode = ProjectCode ?? string.Empty,
                ProjectName = ProjectName ?? string.Empty,
                BuildingCode = BuildingCode ?? string.Empty,
                BuildingName = BuildingName ?? string.Empty,
                CoordinateMode = CoordinateMode ?? string.Empty,
                EffectiveRole = EffectiveRole ?? string.Empty,
                Token = Token ?? string.Empty,
                Label = Label ?? string.Empty,
                AutoSyncEnabled = AutoSyncEnabled,
                LastPushWatermarkUtc = LastPushWatermarkUtc,
                LastPullWatermarkUtc = LastPullWatermarkUtc
            };
        }

        public string BuildConnectionCode()
        {
            var baseUrl = NormalizeApiBaseUrl(ApiBaseUrl);
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrWhiteSpace(ProjectId)
                || string.IsNullOrWhiteSpace(BuildingId) || string.IsNullOrWhiteSpace(Token))
            {
                return string.Empty;
            }

            return "bimcloud://v1?url=" + Uri.EscapeDataString(baseUrl)
                + "&project=" + Uri.EscapeDataString(ProjectId.Trim())
                + "&building=" + Uri.EscapeDataString(BuildingId.Trim())
                + "&token=" + Uri.EscapeDataString(Token.Trim());
        }

        public static string NormalizeApiBaseUrl(string rawUrl)
        {
            var trimmed = (rawUrl ?? string.Empty).Trim().TrimEnd('/');
            if (trimmed.EndsWith("/api/cloud-sync", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - "/api/cloud-sync".Length).TrimEnd('/');
            }

            return trimmed;
        }

        public static bool TryParseConnectionCode(
            string rawCode,
            out string apiBaseUrl,
            out string projectId,
            out string buildingId,
            out string token)
        {
            apiBaseUrl = string.Empty;
            projectId = string.Empty;
            buildingId = string.Empty;
            token = string.Empty;

            var clean = (rawCode ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }

            string query;
            if (clean.StartsWith("bimcloud://", StringComparison.OrdinalIgnoreCase))
            {
                var qIdx = clean.IndexOf('?');
                if (qIdx < 0)
                {
                    return false;
                }

                query = clean.Substring(qIdx + 1);
            }
            else
            {
                var qIdx = clean.IndexOf('?');
                query = qIdx >= 0 ? clean.Substring(qIdx + 1) : clean;
            }

            foreach (var part in query.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(part.Substring(0, eq).Replace("+", " ")).Trim().ToLowerInvariant();
                var val = Uri.UnescapeDataString(part.Substring(eq + 1).Replace("+", " ")).Trim();
                switch (key)
                {
                    case "url":
                    case "endpoint":
                        apiBaseUrl = NormalizeApiBaseUrl(val);
                        break;
                    case "project":
                    case "projectid":
                        projectId = val;
                        break;
                    case "building":
                    case "buildingid":
                        buildingId = val;
                        break;
                    case "token":
                        token = val;
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(apiBaseUrl)
                || (!apiBaseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    && !apiBaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(projectId)
                && !string.IsNullOrWhiteSpace(buildingId)
                && !string.IsNullOrWhiteSpace(token);
        }
    }

    public sealed class PendingCloudMutation
    {
        public long Seq { get; set; }
        public Guid MutationId { get; set; } = Guid.NewGuid();
        public string ProjectId { get; set; } = string.Empty;
        public string BuildingId { get; set; } = string.Empty;
        public Guid IssueId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string State { get; set; } = "Pending";
        public string InFlightBatchId { get; set; } = string.Empty;
        public long MutationVersion { get; set; } = 1;
        public List<string> ChangedFields { get; set; } = new List<string>();
        public string PayloadJson { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int AttemptCount { get; set; }
        public string LastError { get; set; } = string.Empty;
    }

    public sealed class QuarantinedCloudMutation
    {
        public long Id { get; set; }
        public Guid MutationId { get; set; }
        public string ProjectId { get; set; } = string.Empty;
        public string BuildingId { get; set; } = string.Empty;
        public Guid IssueId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public List<string> ChangedFields { get; set; } = new List<string>();
        public string PayloadJson { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime QuarantinedAtUtc { get; set; } = DateTime.UtcNow;
        public string Reason { get; set; } = string.Empty;
        public string Scope { get; set; } = "IssueRbac";
    }

    public sealed class PendingMediaDownload
    {
        public long Id { get; set; }
        public string ProjectId { get; set; } = string.Empty;
        public string BuildingId { get; set; } = string.Empty;
        public Guid IssueId { get; set; }
        public Guid MediaId { get; set; }
        public string Kind { get; set; } = "image";
        public string MediaUrl { get; set; } = string.Empty;
        public string ImageRole { get; set; } = string.Empty;
        public int DisplayOrder { get; set; }
        public string FileName { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int AttemptCount { get; set; }
        public string LastError { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class ChannelSyncSnapshot
    {
        public ChannelAutoSyncStatus Status { get; set; }
        public DateTime? LastSyncedAtUtc { get; set; }
        public string SummaryText { get; set; } = string.Empty;
        public string LastError { get; set; } = string.Empty;
        public int PendingOutboxCount { get; set; }
        public long LastSnapshotRevision { get; set; }
        public IList<string> PendingConflictFiles { get; set; } = new List<string>();
        public IList<CloudSyncQuarantineEntry> QuarantinedPackages { get; set; } = new List<CloudSyncQuarantineEntry>();
        public int QuarantinedPackageCount => QuarantinedPackages.Count;
    }

    public sealed class CloudSyncQuarantineEntry
    {
        public string PackageId { get; set; }
        public DateTime? CreatedAtUtc { get; set; }
        public int FailureCount { get; set; }
        public DateTime FirstFailedAtUtc { get; set; }
        public DateTime LastFailedAtUtc { get; set; }
        public string LastError { get; set; }
        public bool IsQuarantined { get; set; }
        public DateTime? QuarantinedAtUtc { get; set; }
    }

    internal sealed class ChannelSyncRunResult
    {
        public IList<CloudSyncQuarantineEntry> QuarantinedPackages { get; set; } = new List<CloudSyncQuarantineEntry>();
        public int QuarantinedPackageCount => QuarantinedPackages.Count;
        public int PackagesApplied { get; set; }
        public int AddedCount { get; set; }
        public int UpdatedCount { get; set; }
        public int DeletedCount { get; set; }
        public int CommentsAppended { get; set; }
        public int ImagesAdded { get; set; }
        public int AttachmentsAdded { get; set; }
        public int ConflictsDeferred { get; set; }
        public bool PushedDelta { get; set; }
        public IList<string> PendingConflictFiles { get; } = new List<string>();
        public IList<string> ActorHighlights { get; } = new List<string>();
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public sealed class SyncHistoryEntry
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Direction { get; set; } = "Export";
        public string PartnerOrFile { get; set; } = string.Empty;
        public string PackageId { get; set; } = string.Empty;
        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
        public string ItemSummary { get; set; } = string.Empty;
        public DateTime? WatermarkUtc { get; set; }
    }

    public sealed class DeletedIssueTombstone
    {
        public string OriginDatabase { get; set; }
        public string OriginModel { get; set; }
        public Guid IssueId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string DisplayId { get; set; } = string.Empty;
        public string DeletedBy { get; set; } = string.Empty;
        public IssueSourceType? SourceType { get; set; }
        public string SourceReference { get; set; }
        public DateTime DeletedAtUtc { get; set; } = DateTime.UtcNow;

        internal static IssueSourceType? ParseSourceType(string value) =>
            Enum.TryParse<IssueSourceType>(value, true, out var type) && Enum.IsDefined(typeof(IssueSourceType), type)
                ? type
                : (IssueSourceType?)null;
    }

    internal sealed class SyncImageEntry
    {
        public Guid Id { get; set; }
        public string ArchivePath { get; set; } = string.Empty;
        public int? DisplayOrder { get; set; }
        public string ImageRole { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    internal sealed class SyncAttachmentEntry
    {
        public Guid Id { get; set; }
        public string OriginalFileName { get; set; } = string.Empty;
        public string ArchivePath { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    internal sealed class SyncIssueRecord
    {
        public Issue Issue { get; set; }
        internal bool HasWatchers { get; set; } = true;
        internal bool HasCustomFieldValues { get; set; } = true;
        internal bool HasViewpoint { get; set; } = true;
        internal bool HasRawPin { get; set; } = true;
        internal bool HasCanonicalPin { get; set; } = true;
        internal bool HasCamera { get; set; } = true;
        internal bool HasElementRefs { get; set; } = true;
        // Presence flags (R1): a field omitted from an incoming package (e.g. Web Portal
        // deltas) keeps the local value; an explicitly emitted empty element still clears it.
        // Desktop packages always emit every element, so all default to true.
        internal bool HasDueDate { get; set; } = true;
        internal bool HasIsPublished { get; set; } = true;
        internal bool HasStartDate { get; set; } = true;
        internal bool HasLevel { get; set; } = true;
        internal bool HasLocation { get; set; } = true;
        internal bool HasRootCause { get; set; } = true;
        internal bool HasIssueType { get; set; } = true;
        internal bool HasIssueSubtype { get; set; } = true;
        internal bool HasClosedMetadata { get; set; } = true;
        public IList<IssueComment> Comments { get; set; } = new List<IssueComment>();
        public IList<SyncImageEntry> Images { get; set; } = new List<SyncImageEntry>();
        public IList<SyncAttachmentEntry> Attachments { get; set; } = new List<SyncAttachmentEntry>();
        public ISet<Guid> DeletedImageIds { get; } = new HashSet<Guid>();
        public ISet<Guid> DeletedAttachmentIds { get; } = new HashSet<Guid>();
        public IList<IssueHistoryEntry> History { get; set; } = new List<IssueHistoryEntry>();
    }

    internal sealed class SyncPackageManifest
    {
        public string DatabaseId { get; set; }
        public string ModelId { get; set; }
        public Guid PackageId { get; set; } = Guid.NewGuid();
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string CreatedBy { get; set; } = BIMIssueManager.AddIn.Presentation.Localization.Loc.ResolveActorName();
        public string SourceModelName { get; set; } = string.Empty;
        public string SourceModelPath { get; set; } = string.Empty;
        public string ModelKeyHash { get; set; } = string.Empty;
        public Guid? ChannelId { get; set; }
        public CoordinateSystemMode CoordinateMode { get; set; } = CoordinateSystemMode.Shared;
        public string SourceHostApp { get; set; } = "Navisworks";
        public DateTime? SinceUtc { get; set; }
        public IList<CustomFieldDefinition> CustomFields { get; set; } = new List<CustomFieldDefinition>();
        public IList<SyncIssueRecord> Issues { get; set; } = new List<SyncIssueRecord>();
        public IList<DeletedIssueTombstone> Tombstones { get; set; } = new List<DeletedIssueTombstone>();
        public IDictionary<Guid, DateTime> HiddenIssues { get; } = new Dictionary<Guid, DateTime>();
    }

    internal sealed class SyncFieldDiff
    {
        public string FieldLabel { get; }
        public string LocalValue { get; }
        public string IncomingValue { get; }
        public bool IsDifferent => !string.Equals(LocalValue ?? string.Empty, IncomingValue ?? string.Empty, StringComparison.Ordinal);

        public SyncFieldDiff(string fieldLabel, string localValue, string incomingValue)
        {
            FieldLabel = fieldLabel;
            LocalValue = localValue ?? string.Empty;
            IncomingValue = incomingValue ?? string.Empty;
        }
    }

    internal sealed class SyncAnalysisItem
    {
        public SyncItemActionKind Kind { get; set; }
        public SyncResolutionDecision Decision { get; set; }
        public bool Included { get; set; }
        public SyncIssueRecord IncomingRecord { get; set; }
        public Issue LocalIssue { get; set; }
        public DeletedIssueTombstone Tombstone { get; set; }
        public string PlannedAssignedDisplayId { get; set; } = string.Empty;
        public int NewCommentsCount { get; set; }
        public int NewImagesCount { get; set; }
        public int NewAttachmentsCount { get; set; }
        public IList<SyncFieldDiff> FieldDiffs { get; set; } = new List<SyncFieldDiff>();

        public Guid IssueId => IncomingRecord?.Issue?.Id ?? Tombstone?.IssueId ?? LocalIssue?.Id ?? Guid.Empty;
        public string Title => IncomingRecord?.Issue?.Title ?? Tombstone?.Title ?? LocalIssue?.Title ?? string.Empty;
        public string RemoteDisplayId => IncomingRecord?.Issue?.DisplayId ?? Tombstone?.DisplayId ?? string.Empty;
    }

    internal sealed class SyncPackageAnalysis
    {
        internal string ScratchReceipt { get; set; }
        internal bool CompletedSelection { get; set; }
        internal bool HasPendingWrites { get; set; }
        internal IDictionary<string,string> FileDigests { get; } = new Dictionary<string,string>(StringComparer.Ordinal);
        internal bool CrossModelApproved { get; set; }
        internal bool IsSameChannelPeer { get; set; }
        /// <summary>True when the package was analyzed as a same-building Cloud Sync peer (R11).</summary>
        internal bool IsCloudChannelPeer { get; set; }
        internal string ContentDigest { get; set; }
        public string PackageFilePath { get; set; } = string.Empty;
        public string ExtractedDirectory { get; set; } = string.Empty;
        public SyncPackageManifest Manifest { get; set; }
        public bool IsExactModelHashMatch { get; set; }
        public bool IsFileNameMatch { get; set; }
        public string NextSequentialDisplayId { get; set; } = "ISSUE-001";
        public IList<SyncAnalysisItem> Items { get; set; } = new List<SyncAnalysisItem>();
    }

    internal sealed class SyncMergeResult
    {
        public int LocalResolutions { get; set; }
        public int AddedCount { get; set; }
        public int UpdatedCount { get; set; }
        public int DeletedCount { get; set; }
        public int CommentsAppended { get; set; }
        public int ImagesAdded { get; set; }
        public int AttachmentsAdded { get; set; }
        public IList<string> ActorHighlights { get; } = new List<string>();
    }

    public sealed class CloudSyncRecoveryResetResult
    {
        public bool CloudSyncStateReset { get; set; }
        public bool BindingOriginCleared { get; set; }
        public int PendingMutationsCleared { get; set; }
        public int QuarantinedMutationsCleared { get; set; }
        public int PendingMediaDownloadsCleared { get; set; }
        public bool HasAnyReset =>
            CloudSyncStateReset
            || PendingMutationsCleared > 0
            || QuarantinedMutationsCleared > 0
            || PendingMediaDownloadsCleared > 0;
    }
}
