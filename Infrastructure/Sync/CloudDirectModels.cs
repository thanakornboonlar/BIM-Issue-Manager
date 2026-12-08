using System.Collections.Generic;
using System.Net;
using System.Runtime.Serialization;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    [DataContract]
    internal sealed class CloudDirectMediaRefDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "imageRole", EmitDefaultValue = false)]
        public string ImageRole { get; set; } = string.Empty;

        [DataMember(Name = "displayOrder")]
        public int DisplayOrder { get; set; }

        [DataMember(Name = "createdAtUtc", EmitDefaultValue = false)]
        public string CreatedAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "caption", EmitDefaultValue = false)]
        public string Caption { get; set; }

        [DataMember(Name = "contentSha256", EmitDefaultValue = false)]
        public string ContentSha256 { get; set; }

        [DataMember(Name = "r2Key", EmitDefaultValue = false)]
        public string R2Key { get; set; }

        [DataMember(Name = "archivePackageId", EmitDefaultValue = false)]
        public string ArchivePackageId { get; set; }

        [DataMember(Name = "archivePath", EmitDefaultValue = false)]
        public string ArchivePath { get; set; }

        [DataMember(Name = "mediaUrl", EmitDefaultValue = false)]
        public string MediaUrl { get; set; }

        [DataMember(Name = "fileName", EmitDefaultValue = false)]
        public string FileName { get; set; }

        [DataMember(Name = "fileSizeBytes", EmitDefaultValue = false)]
        public long FileSizeBytes { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectTimelineEntryDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "kind")]
        public string Kind { get; set; } = "Updated";

        [DataMember(Name = "category")]
        public string Category { get; set; } = "UPDATE";

        [DataMember(Name = "actor")]
        public string Actor { get; set; } = string.Empty;

        [DataMember(Name = "occurredAtUtc")]
        public string OccurredAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "previousValue", EmitDefaultValue = false)]
        public string PreviousValue { get; set; }

        [DataMember(Name = "newValue", EmitDefaultValue = false)]
        public string NewValue { get; set; }

        [DataMember(Name = "commentBody", EmitDefaultValue = false)]
        public string CommentBody { get; set; }

        [DataMember(Name = "fieldName", EmitDefaultValue = false)]
        public string FieldName { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectElementRefDto
    {
        [DataMember(Name = "idKind", EmitDefaultValue = false)]
        public string IdKind { get; set; }

        [DataMember(Name = "ifcGlobalId", EmitDefaultValue = false)]
        public string IfcGlobalId { get; set; }

        [DataMember(Name = "role")]
        public string Role { get; set; } = string.Empty;

        [DataMember(Name = "model")]
        public string Model { get; set; } = string.Empty;

        [DataMember(Name = "elementId")]
        public long ElementId { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectSectionBoxDto
    {
        [DataMember(Name = "minX")]
        public double MinX { get; set; }

        [DataMember(Name = "minY")]
        public double MinY { get; set; }

        [DataMember(Name = "minZ")]
        public double MinZ { get; set; }

        [DataMember(Name = "maxX")]
        public double MaxX { get; set; }

        [DataMember(Name = "maxY")]
        public double MaxY { get; set; }

        [DataMember(Name = "maxZ")]
        public double MaxZ { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectCameraPoseDto
    {
        [DataMember(Name = "isPerspective")]
        public bool IsPerspective { get; set; }

        [DataMember(Name = "fov")]
        public double Fov { get; set; }

        [DataMember(Name = "posX")]
        public double PosX { get; set; }

        [DataMember(Name = "posY")]
        public double PosY { get; set; }

        [DataMember(Name = "posZ")]
        public double PosZ { get; set; }

        [DataMember(Name = "dirX")]
        public double DirX { get; set; }

        [DataMember(Name = "dirY")]
        public double DirY { get; set; }

        [DataMember(Name = "dirZ")]
        public double DirZ { get; set; }

        [DataMember(Name = "upX")]
        public double UpX { get; set; }

        [DataMember(Name = "upY")]
        public double UpY { get; set; }

        [DataMember(Name = "upZ")]
        public double UpZ { get; set; }

        [DataMember(Name = "sectionBox", EmitDefaultValue = false)]
        public CloudDirectSectionBoxDto SectionBox { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectIssueDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "displayId", EmitDefaultValue = false)]
        public string DisplayId { get; set; }

        [DataMember(Name = "title", EmitDefaultValue = false)]
        public string Title { get; set; }

        [DataMember(Name = "description", EmitDefaultValue = false)]
        public string Description { get; set; }

        [DataMember(Name = "status", EmitDefaultValue = false)]
        public string Status { get; set; }

        [DataMember(Name = "priority", EmitDefaultValue = false)]
        public string Priority { get; set; }

        [DataMember(Name = "assignee", EmitDefaultValue = false)]
        public string Assignee { get; set; }

        [DataMember(Name = "watchers", EmitDefaultValue = false)]
        public List<string> Watchers { get; set; }

        [DataMember(Name = "dueDate", EmitDefaultValue = false)]
        public string DueDate { get; set; }

        [DataMember(Name = "startDate", EmitDefaultValue = false)]
        public string StartDate { get; set; }

        [DataMember(Name = "level", EmitDefaultValue = false)]
        public string Level { get; set; }

        [DataMember(Name = "location", EmitDefaultValue = false)]
        public string Location { get; set; }

        [DataMember(Name = "rootCause", EmitDefaultValue = false)]
        public string RootCause { get; set; }

        [DataMember(Name = "issueType", EmitDefaultValue = false)]
        public string IssueType { get; set; }

        [DataMember(Name = "issueSubtype", EmitDefaultValue = false)]
        public string IssueSubtype { get; set; }

        [DataMember(Name = "isPublished", EmitDefaultValue = false)]
        public bool? IsPublished { get; set; }

        [DataMember(Name = "coordinateMode", EmitDefaultValue = false)]
        public string CoordinateMode { get; set; }

        [DataMember(Name = "pinMetersX", EmitDefaultValue = false)]
        public double? PinMetersX { get; set; }

        [DataMember(Name = "pinMetersY", EmitDefaultValue = false)]
        public double? PinMetersY { get; set; }

        [DataMember(Name = "pinMetersZ", EmitDefaultValue = false)]
        public double? PinMetersZ { get; set; }

        [DataMember(Name = "elementRefs", EmitDefaultValue = false)]
        public List<CloudDirectElementRefDto> ElementRefs { get; set; }

        [DataMember(Name = "cameraPose", EmitDefaultValue = false)]
        public CloudDirectCameraPoseDto CameraPose { get; set; }

        [DataMember(Name = "images", EmitDefaultValue = false)]
        public List<CloudDirectMediaRefDto> Images { get; set; }

        [DataMember(Name = "attachments", EmitDefaultValue = false)]
        public List<CloudDirectMediaRefDto> Attachments { get; set; }

        [DataMember(Name = "deletedImageIds", EmitDefaultValue = false)]
        public List<string> DeletedImageIds { get; set; }

        [DataMember(Name = "deletedAttachmentIds", EmitDefaultValue = false)]
        public List<string> DeletedAttachmentIds { get; set; }

        [DataMember(Name = "timeline", EmitDefaultValue = false)]
        public List<CloudDirectTimelineEntryDto> Timeline { get; set; }

        [DataMember(Name = "sourceType", EmitDefaultValue = false)]
        public string SourceType { get; set; }

        [DataMember(Name = "sourceReference", EmitDefaultValue = false)]
        public string SourceReference { get; set; }

        [DataMember(Name = "clashTestName", EmitDefaultValue = false)]
        public string ClashTestName { get; set; }

        [DataMember(Name = "viewpointReference", EmitDefaultValue = false)]
        public string ViewpointReference { get; set; }

        [DataMember(Name = "customFieldValues", EmitDefaultValue = false)]
        public Dictionary<string, string> CustomFieldValues { get; set; }

        [DataMember(Name = "createdBy", EmitDefaultValue = false)]
        public string CreatedBy { get; set; }

        [DataMember(Name = "updatedBy", EmitDefaultValue = false)]
        public string UpdatedBy { get; set; }

        [DataMember(Name = "createdAtUtc", EmitDefaultValue = false)]
        public string CreatedAtUtc { get; set; }

        [DataMember(Name = "updatedAtUtc", EmitDefaultValue = false)]
        public string UpdatedAtUtc { get; set; }

        [DataMember(Name = "closedBy", EmitDefaultValue = false)]
        public string ClosedBy { get; set; }

        [DataMember(Name = "closedAtUtc", EmitDefaultValue = false)]
        public string ClosedAtUtc { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectCustomFieldDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "name")]
        public string Name { get; set; } = string.Empty;

        [DataMember(Name = "fieldType")]
        public string FieldType { get; set; } = "Text";

        [DataMember(Name = "displayOrder")]
        public int DisplayOrder { get; set; }

        [DataMember(Name = "isRequired")]
        public bool IsRequired { get; set; }

        [DataMember(Name = "isActive")]
        public bool IsActive { get; set; }

        [DataMember(Name = "optionsText")]
        public string OptionsText { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudDirectSnapshotResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "unchanged")]
        public bool Unchanged { get; set; }

        [DataMember(Name = "revision")]
        public long Revision { get; set; }

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "issues")]
        public List<CloudDirectIssueDto> Issues { get; set; }

        [DataMember(Name = "deletedIssueIds")]
        public List<string> DeletedIssueIds { get; set; }

        [DataMember(Name = "customFields")]
        public List<CloudDirectCustomFieldDto> CustomFields { get; set; }

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudDirectMediaPresignFileDto
    {
        [DataMember(Name = "mediaId")]
        public string MediaId { get; set; } = string.Empty;

        [DataMember(Name = "issueId")]
        public string IssueId { get; set; } = string.Empty;

        [DataMember(Name = "kind")]
        public string Kind { get; set; } = "image";

        [DataMember(Name = "sha256")]
        public string Sha256 { get; set; } = string.Empty;

        [DataMember(Name = "ext")]
        public string Ext { get; set; } = "png";

        [DataMember(Name = "fileName", EmitDefaultValue = false)]
        public string FileName { get; set; }

        [DataMember(Name = "byteSize")]
        public long ByteSize { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectMediaPresignRequestDto
    {
        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "client")]
        public string Client { get; set; } = "navisworks";

        [DataMember(Name = "files")]
        public List<CloudDirectMediaPresignFileDto> Files { get; set; } = new List<CloudDirectMediaPresignFileDto>();
    }

    [DataContract]
    internal sealed class CloudDirectMediaPresignItemDto
    {
        [DataMember(Name = "mediaId")]
        public string MediaId { get; set; } = string.Empty;

        [DataMember(Name = "alreadyExists")]
        public bool AlreadyExists { get; set; }

        [DataMember(Name = "uploadUrl")]
        public string UploadUrl { get; set; } = string.Empty;

        [DataMember(Name = "r2Key")]
        public string R2Key { get; set; } = string.Empty;

        [DataMember(Name = "archivePackageId")]
        public string ArchivePackageId { get; set; } = string.Empty;

        [DataMember(Name = "archivePath")]
        public string ArchivePath { get; set; } = string.Empty;

        [DataMember(Name = "uploadReceipt")]
        public string UploadReceipt { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudDirectMediaPresignResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "items")]
        public List<CloudDirectMediaPresignItemDto> Items { get; set; }

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudDirectIssuePatchDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "patch";

        [DataMember(Name = "changedFields", EmitDefaultValue = false)]
        public List<string> ChangedFields { get; set; }

        [DataMember(Name = "issue")]
        public CloudDirectIssueDto Issue { get; set; }

        [DataMember(Name = "newTimeline", EmitDefaultValue = false)]
        public List<CloudDirectTimelineEntryDto> NewTimeline { get; set; }

        [DataMember(Name = "upsertImages", EmitDefaultValue = false)]
        public List<CloudDirectMediaRefDto> UpsertImages { get; set; }

        [DataMember(Name = "deletedImageIds", EmitDefaultValue = false)]
        public List<string> DeletedImageIds { get; set; }

        [DataMember(Name = "upsertAttachments", EmitDefaultValue = false)]
        public List<CloudDirectMediaRefDto> UpsertAttachments { get; set; }

        [DataMember(Name = "deletedAttachmentIds", EmitDefaultValue = false)]
        public List<string> DeletedAttachmentIds { get; set; }

        [DataMember(Name = "mediaReceipts", EmitDefaultValue = false)]
        public Dictionary<string, string> MediaReceipts { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectDeletionDetailDto
    {
        [DataMember(Name = "issueId")]
        public string IssueId { get; set; } = string.Empty;

        [DataMember(Name = "deletedAtUtc")]
        public string DeletedAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "deletedBy", EmitDefaultValue = false)]
        public string DeletedBy { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectMutateRequestDto
    {
        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "batchId", EmitDefaultValue = false)]
        public string BatchId { get; set; }

        [DataMember(Name = "sourceClient")]
        public string SourceClient { get; set; } = "navisworks";

        [DataMember(Name = "sourceHostApp")]
        public string SourceHostApp { get; set; } = "Autodesk Navisworks";

        [DataMember(Name = "sourceModelName", EmitDefaultValue = false)]
        public string SourceModelName { get; set; }

        [DataMember(Name = "mutations", EmitDefaultValue = false)]
        public List<CloudDirectIssuePatchDto> Mutations { get; set; }

        [DataMember(Name = "deleteIssueIds", EmitDefaultValue = false)]
        public List<string> DeleteIssueIds { get; set; }

        [DataMember(Name = "deletionDetails", EmitDefaultValue = false)]
        public List<CloudDirectDeletionDetailDto> DeletionDetails { get; set; }

        [DataMember(Name = "customFields", EmitDefaultValue = false)]
        public List<CloudDirectCustomFieldDto> CustomFields { get; set; }
    }

    [DataContract]
    internal sealed class CloudDirectMutateResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "revision")]
        public long Revision { get; set; }

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "canonicalDisplayIds", EmitDefaultValue = false)]
        public Dictionary<string, string> CanonicalDisplayIds { get; set; }

        [DataMember(Name = "committedIssues", EmitDefaultValue = false)]
        public List<CloudDirectIssueDto> CommittedIssues { get; set; }

        [DataMember(Name = "deletedIssueIds", EmitDefaultValue = false)]
        public List<string> DeletedIssueIds { get; set; }

        [DataMember(Name = "violatedIssueIds", EmitDefaultValue = false)]
        public List<string> ViolatedIssueIds { get; set; }

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;

        [IgnoreDataMember]
        public HttpStatusCode StatusCode { get; set; }
    }
}
