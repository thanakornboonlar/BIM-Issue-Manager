using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal sealed class CloudDirectSyncEngine
    {
        internal const int MaxIssuesPerDirectBatch = 200;
        internal const int MaxDirectMutatePayloadBytes = 8 * 1024 * 1024;
        private const int MaxOutboxBatchIterations = 200;

        private readonly IssueDatabase _database;
        private readonly IssueImageService _imageService;
        private readonly IssueAttachmentService _attachmentService;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly string _clientKind;
        private readonly string _sourceHostApp;
        private readonly CoordinateSystemMode _coordinateMode;

        public CloudDirectSyncEngine(
            IssueDatabase database,
            IssueImageService imageService,
            IssueAttachmentService attachmentService,
            string modelKey,
            string modelDisplayName,
            string clientKind,
            string sourceHostApp,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
            _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _clientKind = string.IsNullOrWhiteSpace(clientKind) ? CloudSyncClient.DefaultClientKind : clientKind.Trim();
            _sourceHostApp = string.IsNullOrWhiteSpace(sourceHostApp) ? CloudSyncClient.DefaultHostAppName : sourceHostApp.Trim();
            _coordinateMode = coordinateMode;
        }

        internal static List<string> MapHistoryFieldsToCloudFields(IEnumerable<string> historyFieldNames)
        {
            var result = new List<string>();
            if (historyFieldNames == null) return result;

            void AddField(string name)
            {
                if (!result.Contains(name, StringComparer.Ordinal))
                {
                    result.Add(name);
                }
            }

            foreach (var raw in historyFieldNames)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var key = raw.Trim();
                if (key.StartsWith("CF:", StringComparison.OrdinalIgnoreCase))
                {
                    AddField("customFieldValues");
                    continue;
                }

                switch (key.ToLowerInvariant())
                {
                    case "title": AddField("title"); break;
                    case "description": AddField("description"); break;
                    case "status": AddField("status"); AddField("closedBy"); AddField("closedAtUtc"); break;
                    case "priority": AddField("priority"); break;
                    case "assignee": AddField("assignee"); break;
                    case "watchers": AddField("watchers"); break;
                    case "duedate": AddField("dueDate"); break;
                    case "startdate": AddField("startDate"); break;
                    case "level": AddField("level"); break;
                    case "location": AddField("location"); break;
                    case "rootcause": AddField("rootCause"); break;
                    case "issuetype": AddField("issueType"); break;
                    case "issuesubtype": AddField("issueSubtype"); break;
                    case "ispublished": AddField("isPublished"); break;
                    case "sourcetype": AddField("sourceType"); break;
                    case "sourcereference": AddField("sourceReference"); break;
                    case "viewpointreference": AddField("viewpointReference"); break;
                    case "coordinatemode": AddField("coordinateMode"); break;
                    case "pinmeters":
                        AddField("pinMetersX");
                        AddField("pinMetersY");
                        AddField("pinMetersZ");
                        break;
                    case "camerapose": AddField("cameraPose"); break;
                    case "elementrefs": AddField("elementRefs"); break;
                    case "closedby": AddField("closedBy"); break;
                    case "closedatutc": AddField("closedAtUtc"); break;
                }
            }

            return result;
        }

        internal CloudDirectMutateRequestDto BuildMutateRequestFromOutbox(
            CloudSyncBinding binding,
            IList<PendingCloudMutation> rows,
            Func<CloudDirectMediaPresignRequestDto, CloudDirectMediaPresignResponseDto> presignMediaFn,
            Action<string, byte[], string> uploadMediaBytesFn,
            out List<long> includedSeqs,
            string batchId = null)
        {
            includedSeqs = new List<long>();
            if (binding == null || rows == null || rows.Count == 0)
            {
                return null;
            }

            // N01: Only SuperAdmin / TeamAdmin may publish building CustomFields; non-admins must send null so server preserves existing fields.
            var isAdminRole = string.Equals(binding.EffectiveRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(binding.EffectiveRole, "TeamAdmin", StringComparison.OrdinalIgnoreCase);
            var customFieldsList = isAdminRole
                ? BuildCustomFieldDtos(_database.GetCustomFieldDefinitions(activeOnly: false))
                : null;
            if (customFieldsList != null && customFieldsList.Count == 0)
            {
                customFieldsList = null;
            }

            var request = new CloudDirectMutateRequestDto
            {
                ProjectId = binding.ProjectId ?? string.Empty,
                BuildingId = binding.BuildingId ?? string.Empty,
                BatchId = !string.IsNullOrWhiteSpace(batchId) ? batchId : Guid.NewGuid().ToString("D"),
                SourceClient = _clientKind,
                SourceHostApp = _sourceHostApp,
                SourceModelName = Path.GetFileName(!string.IsNullOrWhiteSpace(_modelDisplayName) ? _modelDisplayName : _modelKey),
                Mutations = new List<CloudDirectIssuePatchDto>(),
                DeleteIssueIds = new List<string>(),
                DeletionDetails = new List<CloudDirectDeletionDetailDto>(),
                CustomFields = customFieldsList
            };

            var issuesById = _database.GetAll().ToDictionary(i => i.Id);
            var tombstonesById = _database.GetDeletedIssueTombstones()
                .GroupBy(t => t.IssueId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.DeletedAtUtc).First());

            var grouped = rows.GroupBy(r => r.IssueId).ToList();
            var mediaToPresign = new List<CloudDirectMediaPresignFileDto>();
            var pendingImageFiles = new Dictionary<string, (Guid IssueId, IssueImage Image, string DiskPath, string ContentType)>(StringComparer.OrdinalIgnoreCase);
            var pendingAttachmentFiles = new Dictionary<string, (Guid IssueId, IssueAttachment Attachment, string DiskPath)>(StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var issueId = group.Key;
                var list = group.OrderBy(r => r.Seq).ToList();

                if (list.Any(r => string.Equals(r.Kind, "Delete", StringComparison.OrdinalIgnoreCase)))
                {
                    var key = issueId.ToString("D");
                    request.DeleteIssueIds.Add(key);
                    if (tombstonesById.TryGetValue(issueId, out var tomb))
                    {
                        request.DeletionDetails.Add(new CloudDirectDeletionDetailDto
                        {
                            IssueId = key,
                            DeletedAtUtc = tomb.DeletedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                            DeletedBy = tomb.DeletedBy
                        });
                    }
                    includedSeqs.AddRange(list.Select(r => r.Seq));
                    continue;
                }

                if (!issuesById.TryGetValue(issueId, out var issue))
                {
                    // Issue no longer exists locally without a Delete row; drop stale outbox rows cleanly.
                    includedSeqs.AddRange(list.Select(r => r.Seq));
                    continue;
                }

                var hasUpsert = list.Any(r => string.Equals(r.Kind, "Upsert", StringComparison.OrdinalIgnoreCase));
                var mediaRows = list.Where(r => string.Equals(r.Kind, "Media", StringComparison.OrdinalIgnoreCase)).ToList();
                var hasMediaChange = hasUpsert || mediaRows.Count > 0;

                if (hasMediaChange)
                {
                    // N06: On targeted Media patches, presign ONLY the added/modified media IDs when all payloads are explicit GUIDs.
                    var includeAllMedia = hasUpsert;
                    var targetMediaIds = new HashSet<Guid>();
                    if (!includeAllMedia)
                    {
                        foreach (var mr in mediaRows)
                        {
                            if (Guid.TryParse(mr.PayloadJson, out var mid) && mid != Guid.Empty)
                            {
                                targetMediaIds.Add(mid);
                            }
                            else
                            {
                                includeAllMedia = true;
                                break;
                            }
                        }
                    }

                    foreach (var img in _database.GetIssueImages(issueId))
                    {
                        if (!includeAllMedia && !targetMediaIds.Contains(img.Id)) continue;
                        var diskPath = _imageService.GetImagePath(img);
                        if (!File.Exists(diskPath)) continue;
                        var fileInfo = new FileInfo(diskPath);
                        if (fileInfo.Length <= 0) continue;
                        // R09: Stream SHA-256 directly from disk instead of loading every media file into RAM upfront.
                        var sha256 = ComputeFileSha256Hex(diskPath);
                        var (imgExt, imgContentType) = ResolveImageExtAndContentType(diskPath);
                        var idKey = img.Id.ToString("D");
                        pendingImageFiles[idKey] = (issueId, img, diskPath, imgContentType);
                        mediaToPresign.Add(new CloudDirectMediaPresignFileDto
                        {
                            MediaId = idKey,
                            IssueId = issueId.ToString("D"),
                            Kind = "image",
                            Sha256 = sha256,
                            Ext = imgExt,
                            ByteSize = fileInfo.Length
                        });
                    }

                    foreach (var att in _database.GetIssueAttachments(issueId))
                    {
                        if (!includeAllMedia && !targetMediaIds.Contains(att.Id)) continue;
                        var diskPath = _attachmentService.GetAttachmentPath(att);
                        if (!File.Exists(diskPath)) continue;
                        var fileInfo = new FileInfo(diskPath);
                        var sha256 = ComputeFileSha256Hex(diskPath);
                        var ext = (Path.GetExtension(att.OriginalFileName) ?? string.Empty).TrimStart('.').ToLowerInvariant();
                        if (string.IsNullOrEmpty(ext)) ext = "bin";
                        var idKey = att.Id.ToString("D");
                        pendingAttachmentFiles[idKey] = (issueId, att, diskPath);
                        mediaToPresign.Add(new CloudDirectMediaPresignFileDto
                        {
                            MediaId = idKey,
                            IssueId = issueId.ToString("D"),
                            Kind = "attachment",
                            Sha256 = sha256,
                            Ext = ext,
                            FileName = att.OriginalFileName,
                            ByteSize = fileInfo.Length
                        });
                    }
                }
            }

            // Presign and upload new binary media files (deduplicated by SHA-256 on server & R2). Fail closed on presign failure (N06).
            var presignedByMediaId = new Dictionary<string, (CloudDirectMediaPresignItemDto Item, string Sha256)>(StringComparer.OrdinalIgnoreCase);
            var shaByMediaId = mediaToPresign.ToDictionary(f => f.MediaId, f => f.Sha256, StringComparer.OrdinalIgnoreCase);
            if (mediaToPresign.Count > 0 && presignMediaFn != null)
            {
                for (var offset = 0; offset < mediaToPresign.Count; offset += 50)
                {
                    var batch = mediaToPresign.Skip(offset).Take(50).ToList();
                    var presignResp = presignMediaFn(new CloudDirectMediaPresignRequestDto
                    {
                        ProjectId = binding.ProjectId ?? string.Empty,
                        BuildingId = binding.BuildingId ?? string.Empty,
                        Client = _clientKind,
                        Files = batch
                    });
                    if (presignResp == null || !presignResp.Ok || presignResp.Items == null)
                    {
                        throw new InvalidOperationException(
                            "Cloud media presign failed: " + (!string.IsNullOrWhiteSpace(presignResp?.Error) ? presignResp.Error : "Incomplete presign response."));
                    }

                    foreach (var item in presignResp.Items)
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.MediaId)) continue;
                        var sha = shaByMediaId.TryGetValue(item.MediaId, out var s) ? s : string.Empty;
                        presignedByMediaId[item.MediaId] = (item, sha);
                        if (!item.AlreadyExists && !string.IsNullOrWhiteSpace(item.UploadUrl) && uploadMediaBytesFn != null)
                        {
                            // R09: Read only one file at a time only when upload is actually required.
                            if (pendingImageFiles.TryGetValue(item.MediaId, out var imgInfo))
                            {
                                uploadMediaBytesFn(item.UploadUrl, File.ReadAllBytes(imgInfo.DiskPath), imgInfo.ContentType);
                            }
                            else if (pendingAttachmentFiles.TryGetValue(item.MediaId, out var attInfo))
                            {
                                uploadMediaBytesFn(item.UploadUrl, File.ReadAllBytes(attInfo.DiskPath), "application/octet-stream");
                            }
                        }
                    }
                }

                foreach (var reqFile in mediaToPresign)
                {
                    if (!presignedByMediaId.ContainsKey(reqFile.MediaId))
                    {
                        throw new InvalidOperationException("Cloud media presign omitted receipt for media '" + reqFile.MediaId + "'.");
                    }
                }
            }

            foreach (var group in grouped)
            {
                var issueId = group.Key;
                var list = group.OrderBy(r => r.Seq).ToList();
                if (list.Any(r => string.Equals(r.Kind, "Delete", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!issuesById.TryGetValue(issueId, out var issue))
                {
                    continue;
                }

                var hasUpsert = list.Any(r => string.Equals(r.Kind, "Upsert", StringComparison.OrdinalIgnoreCase));
                var hasMediaChange = hasUpsert || list.Any(r => string.Equals(r.Kind, "Media", StringComparison.OrdinalIgnoreCase));

                var rawHistoryFields = list
                    .Where(r => string.Equals(r.Kind, "Patch", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(r => r.ChangedFields ?? Enumerable.Empty<string>())
                    .ToList();
                var changedCloudFields = hasUpsert ? null : MapHistoryFieldsToCloudFields(rawHistoryFields);

                var timeline = new List<CloudDirectTimelineEntryDto>();
                var commentIds = new HashSet<Guid>();
                foreach (var r in list.Where(x => string.Equals(x.Kind, "Comment", StringComparison.OrdinalIgnoreCase)))
                {
                    if (Guid.TryParse(r.PayloadJson, out var cid)) commentIds.Add(cid);
                }

                if (hasUpsert || commentIds.Count > 0)
                {
                    foreach (var c in _database.GetComments(issueId))
                    {
                        if (!hasUpsert && !commentIds.Contains(c.Id)) continue;
                        timeline.Add(new CloudDirectTimelineEntryDto
                        {
                            Id = "c-" + c.Id.ToString("D"),
                            Kind = "CommentAdded",
                            Category = "COMMENT",
                            Actor = c.Author ?? string.Empty,
                            OccurredAtUtc = c.CreatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                            CommentBody = c.Body ?? string.Empty
                        });
                    }
                }

                foreach (var h in _database.GetHistory(issueId))
                {
                    if (!hasUpsert && h.Action != IssueHistoryAction.Updated && h.Action != IssueHistoryAction.ViewpointSaved) continue;
                    if (!hasUpsert && !rawHistoryFields.Any(rf => h.Changes.Any(c => string.Equals(c.FieldName, rf, StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    var firstChange = h.Changes.FirstOrDefault();
                    if (firstChange != null && string.Equals(firstChange.FieldName, "Comment", StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // Represented by CommentAdded above.
                    }

                    timeline.Add(new CloudDirectTimelineEntryDto
                    {
                        Id = "h-" + h.Id.ToString("D"),
                        Kind = h.Action == IssueHistoryAction.Created
                            ? "Created"
                            : (string.Equals(firstChange?.FieldName, "Status", StringComparison.OrdinalIgnoreCase) ? "StatusChanged" : "Updated"),
                        Category = h.Action == IssueHistoryAction.Created
                            ? "CREATED"
                            : (string.Equals(firstChange?.FieldName, "Status", StringComparison.OrdinalIgnoreCase) ? "STATUS" : "UPDATE"),
                        Actor = h.Actor ?? string.Empty,
                        OccurredAtUtc = h.OccurredAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                        FieldName = firstChange?.FieldName,
                        PreviousValue = firstChange?.PreviousValue,
                        NewValue = firstChange?.NewValue
                    });
                }

                var upsertImages = new List<CloudDirectMediaRefDto>();
                var upsertAttachments = new List<CloudDirectMediaRefDto>();
                var receipts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (hasMediaChange)
                {
                    foreach (var img in _database.GetIssueImages(issueId))
                    {
                        var mediaId = img.Id.ToString("D");
                        if (!presignedByMediaId.TryGetValue(mediaId, out var presigned)) continue;
                        upsertImages.Add(new CloudDirectMediaRefDto
                        {
                            Id = mediaId,
                            ImageRole = IssueImageRoleHelper.ToStorageString(img.ImageRole),
                            DisplayOrder = img.DisplayOrder,
                            CreatedAtUtc = img.CreatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                            ContentSha256 = presigned.Sha256,
                            R2Key = presigned.Item.R2Key,
                            ArchivePackageId = presigned.Item.ArchivePackageId,
                            ArchivePath = presigned.Item.ArchivePath
                        });
                        if (!string.IsNullOrWhiteSpace(presigned.Item.UploadReceipt))
                        {
                            receipts[mediaId] = presigned.Item.UploadReceipt;
                        }
                    }

                    foreach (var att in _database.GetIssueAttachments(issueId))
                    {
                        var mediaId = att.Id.ToString("D");
                        if (!presignedByMediaId.TryGetValue(mediaId, out var presigned)) continue;
                        upsertAttachments.Add(new CloudDirectMediaRefDto
                        {
                            Id = mediaId,
                            FileName = att.OriginalFileName,
                            FileSizeBytes = att.FileSizeBytes,
                            CreatedAtUtc = att.CreatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                            ContentSha256 = presigned.Sha256,
                            R2Key = presigned.Item.R2Key,
                            ArchivePackageId = presigned.Item.ArchivePackageId,
                            ArchivePath = presigned.Item.ArchivePath
                        });
                        if (!string.IsNullOrWhiteSpace(presigned.Item.UploadReceipt))
                        {
                            receipts[mediaId] = presigned.Item.UploadReceipt;
                        }
                    }
                }

                var deletedImageIds = new List<string>();
                var deletedAttachmentIds = new List<string>();
                foreach (var r in list.Where(x => string.Equals(x.Kind, "MediaDelete", StringComparison.OrdinalIgnoreCase)))
                {
                    var p = r.PayloadJson ?? string.Empty;
                    if (p.StartsWith("image:", StringComparison.OrdinalIgnoreCase))
                    {
                        var id = p.Substring(6).Trim();
                        if (!string.IsNullOrEmpty(id)) deletedImageIds.Add(id);
                    }
                    else if (p.StartsWith("attachment:", StringComparison.OrdinalIgnoreCase))
                    {
                        var id = p.Substring(11).Trim();
                        if (!string.IsNullOrEmpty(id)) deletedAttachmentIds.Add(id);
                    }
                }

                request.Mutations.Add(new CloudDirectIssuePatchDto
                {
                    Id = issue.Id.ToString("D"),
                    Mode = hasUpsert ? "upsert" : "patch",
                    ChangedFields = hasUpsert ? null : changedCloudFields,
                    Issue = ToIssueDto(issue),
                    NewTimeline = timeline.Count > 0 ? timeline : null,
                    UpsertImages = upsertImages.Count > 0 ? upsertImages : null,
                    DeletedImageIds = deletedImageIds.Count > 0 ? deletedImageIds : null,
                    UpsertAttachments = upsertAttachments.Count > 0 ? upsertAttachments : null,
                    DeletedAttachmentIds = deletedAttachmentIds.Count > 0 ? deletedAttachmentIds : null,
                    MediaReceipts = receipts.Count > 0 ? receipts : null
                });

                includedSeqs.AddRange(list.Select(r => r.Seq));
            }

            if (request.Mutations.Count == 0 && request.DeleteIssueIds.Count == 0)
            {
                return null;
            }

            return request;
        }

        internal bool FlushOutbox(
            CloudSyncBinding binding,
            Func<CloudDirectMediaPresignRequestDto, CloudDirectMediaPresignResponseDto> presignMediaFn,
            Action<string, byte[], string> uploadMediaBytesFn,
            Func<CloudDirectMutateRequestDto, CloudDirectMutateResponseDto> mutateFn,
            ChannelSyncRunResult runResult,
            out bool shouldForceSnapshotRefresh)
        {
            return FlushOutbox(
                binding,
                presignMediaFn,
                uploadMediaBytesFn,
                mutateFn,
                runResult,
                out shouldForceSnapshotRefresh,
                MaxIssuesPerDirectBatch,
                MaxDirectMutatePayloadBytes);
        }

        internal bool FlushOutbox(
            CloudSyncBinding binding,
            Func<CloudDirectMediaPresignRequestDto, CloudDirectMediaPresignResponseDto> presignMediaFn,
            Action<string, byte[], string> uploadMediaBytesFn,
            Func<CloudDirectMutateRequestDto, CloudDirectMutateResponseDto> mutateFn,
            ChannelSyncRunResult runResult,
            out bool shouldForceSnapshotRefresh,
            int maxIssuesPerBatch,
            int maxPayloadBytes)
        {
            shouldForceSnapshotRefresh = false;
            var anyPushed = false;
            var effectiveIssueCap = maxIssuesPerBatch > 0 ? maxIssuesPerBatch : MaxIssuesPerDirectBatch;
            var effectiveByteCap = maxPayloadBytes > 0 ? maxPayloadBytes : MaxDirectMutatePayloadBytes;

            for (var iteration = 0; iteration < MaxOutboxBatchIterations; iteration++)
            {
                var batchId = Guid.NewGuid().ToString("D");
                var rows = _database.ClaimPendingCloudMutations(binding.ProjectId, binding.BuildingId, batchId, effectiveIssueCap);
                if (rows.Count == 0) break;

                try
                {
                    var req = BuildMutateRequestFromOutbox(binding, rows, presignMediaFn, uploadMediaBytesFn, out _, batchId);
                    if (req == null)
                    {
                        _database.CompleteInFlightCloudMutations(batchId, rows);
                        continue;
                    }

                    var subBatches = SplitMutateRequestByBytes(req, rows, effectiveByteCap);
                    foreach (var (subReq, subRows) in subBatches)
                    {
                        var resp = mutateFn(subReq);
                        if (resp == null)
                        {
                            _database.ReleaseInFlightCloudMutations(batchId, "No response from Cloud Direct mutate endpoint.", incrementAttempts: true);
                            throw new InvalidOperationException("No response from Cloud Direct mutate endpoint.");
                        }

                        if (resp.Ok)
                        {
                            _database.CompleteInFlightCloudMutations(batchId, subRows);
                            anyPushed = true;
                            runResult.PushedDelta = true;
                            if (resp.CanonicalDisplayIds != null && resp.CanonicalDisplayIds.Count > 0)
                            {
                                var renum = CloudSyncCoordinator.BuildCanonicalIssueNumberRequests(_database.GetAll(), resp.CanonicalDisplayIds);
                                if (renum.Count > 0)
                                {
                                    using (_database.SuppressLocalMutationNotifications())
                                    {
                                        _database.ApplyIssueNumbersFromSync(renum);
                                        runResult.UpdatedCount += renum.Count;
                                    }
                                }
                            }
                            if (resp.Revision > 0)
                            {
                                // R03: Track LastPushedRevision only; LastRevision advances strictly after Pull applies cleanly.
                                _database.SetCloudLastPushedRevision(binding.ProjectId, binding.BuildingId, resp.Revision, DateTime.UtcNow);
                            }
                            continue;
                        }

                        if ((int)resp.StatusCode == 403)
                        {
                            var violated = (resp.ViolatedIssueIds ?? new List<string>())
                                .Select(id => Guid.TryParse(id, out var g) ? g : Guid.Empty)
                                .Where(g => g != Guid.Empty)
                                .Distinct()
                                .ToList();

                            // R05: Preserve rejected mutations in QuarantinedCloudMutations instead of wiping offline work.
                            if (violated.Count > 0)
                            {
                                _database.QuarantineInFlightCloudMutations(batchId, violated, resp.Error, "IssueRbac");
                                _database.ReleaseInFlightCloudMutations(batchId, resp.Error, incrementAttempts: false);
                                shouldForceSnapshotRefresh = true;
                            }
                            else
                            {
                                _database.QuarantineInFlightCloudMutations(batchId, null, resp.Error, "RoleOrProject");
                                shouldForceSnapshotRefresh = false;
                            }

                            runResult.ErrorMessage = resp.Error;
                            return anyPushed;
                        }

                        _database.ReleaseInFlightCloudMutations(batchId, resp.Error, incrementAttempts: true);
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(resp.Error) ? "Cloud Direct mutation failed." : resp.Error);
                    }
                }
                catch (InvalidOperationException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _database.ReleaseInFlightCloudMutations(batchId, ex.Message, incrementAttempts: true);
                    throw;
                }
            }

            return anyPushed;
        }

        private static List<(CloudDirectMutateRequestDto Request, IList<PendingCloudMutation> Rows)> SplitMutateRequestByBytes(
            CloudDirectMutateRequestDto fullReq,
            IList<PendingCloudMutation> allRows,
            int maxPayloadBytes)
        {
            var totalItems = (fullReq.Mutations?.Count ?? 0) + (fullReq.DeleteIssueIds?.Count ?? 0);
            if (maxPayloadBytes <= 0 || totalItems <= 1)
            {
                return new List<(CloudDirectMutateRequestDto, IList<PendingCloudMutation>)> { (fullReq, allRows) };
            }

            if (Encoding.UTF8.GetByteCount(CloudSyncClient.Serialize(fullReq)) <= maxPayloadBytes)
            {
                return new List<(CloudDirectMutateRequestDto, IList<PendingCloudMutation>)> { (fullReq, allRows) };
            }

            var deletionDetailsById = (fullReq.DeletionDetails ?? new List<CloudDirectDeletionDetailDto>())
                .Where(d => d != null && !string.IsNullOrWhiteSpace(d.IssueId))
                .GroupBy(d => d.IssueId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var items = new List<(bool IsDelete, Guid IssueId, CloudDirectIssuePatchDto Mut, string DelId, CloudDirectDeletionDetailDto DelDetail)>();
            foreach (var delId in fullReq.DeleteIssueIds ?? Enumerable.Empty<string>())
            {
                if (!Guid.TryParse(delId, out var gid)) continue;
                deletionDetailsById.TryGetValue(delId, out var detail);
                items.Add((true, gid, null, delId, detail));
            }
            foreach (var mut in fullReq.Mutations ?? Enumerable.Empty<CloudDirectIssuePatchDto>())
            {
                if (mut == null || !Guid.TryParse(mut.Id, out var gid)) continue;
                items.Add((false, gid, mut, null, null));
            }

            if (items.Count <= 1)
            {
                return new List<(CloudDirectMutateRequestDto, IList<PendingCloudMutation>)> { (fullReq, allRows) };
            }

            CloudDirectMutateRequestDto NewSubRequest(int partIdx, bool includeCustomFields) => new CloudDirectMutateRequestDto
            {
                ProjectId = fullReq.ProjectId,
                BuildingId = fullReq.BuildingId,
                BatchId = fullReq.BatchId + "-p" + partIdx,
                SourceClient = fullReq.SourceClient,
                SourceHostApp = fullReq.SourceHostApp,
                SourceModelName = fullReq.SourceModelName,
                Mutations = new List<CloudDirectIssuePatchDto>(),
                DeleteIssueIds = new List<string>(),
                DeletionDetails = new List<CloudDirectDeletionDetailDto>(),
                CustomFields = includeCustomFields ? fullReq.CustomFields : null
            };

            var chunks = new List<(CloudDirectMutateRequestDto Request, IList<PendingCloudMutation> Rows)>();
            var partIndex = 0;
            var curReq = NewSubRequest(partIndex, includeCustomFields: true);
            var curIds = new HashSet<Guid>();

            void CommitCurrent()
            {
                var matchedRows = allRows.Where(r => curIds.Contains(r.IssueId)).ToList();
                chunks.Add((curReq, matchedRows));
            }

            foreach (var entry in items)
            {
                if (entry.IsDelete)
                {
                    curReq.DeleteIssueIds.Add(entry.DelId);
                    if (entry.DelDetail != null) curReq.DeletionDetails.Add(entry.DelDetail);
                }
                else
                {
                    curReq.Mutations.Add(entry.Mut);
                }

                var currentCount = curReq.Mutations.Count + curReq.DeleteIssueIds.Count;
                if (currentCount > 1 && Encoding.UTF8.GetByteCount(CloudSyncClient.Serialize(curReq)) > maxPayloadBytes)
                {
                    if (entry.IsDelete)
                    {
                        curReq.DeleteIssueIds.RemoveAt(curReq.DeleteIssueIds.Count - 1);
                        if (entry.DelDetail != null && curReq.DeletionDetails.Count > 0)
                        {
                            curReq.DeletionDetails.RemoveAt(curReq.DeletionDetails.Count - 1);
                        }
                    }
                    else
                    {
                        curReq.Mutations.RemoveAt(curReq.Mutations.Count - 1);
                    }

                    CommitCurrent();
                    partIndex++;
                    curReq = NewSubRequest(partIndex, includeCustomFields: false);
                    curIds = new HashSet<Guid>();

                    if (entry.IsDelete)
                    {
                        curReq.DeleteIssueIds.Add(entry.DelId);
                        if (entry.DelDetail != null) curReq.DeletionDetails.Add(entry.DelDetail);
                    }
                    else
                    {
                        curReq.Mutations.Add(entry.Mut);
                    }
                }

                curIds.Add(entry.IssueId);
            }

            if (curReq.Mutations.Count + curReq.DeleteIssueIds.Count > 0)
            {
                CommitCurrent();
            }

            return chunks;
        }

        internal void ApplySnapshotToDatabase(
            CloudSyncBinding binding,
            CloudDirectSnapshotResponseDto snapshot,
            Func<string, byte[]> downloadMediaFn,
            bool isPullOnly,
            long previousRevision,
            ChannelSyncRunResult runResult,
            bool enqueueLocalOnlyOnInitialSync = true)
        {
            if (snapshot == null || snapshot.Unchanged) return;

            var pendingIssueIds = new HashSet<Guid>(_database.GetPendingCloudMutations(binding.ProjectId, binding.BuildingId).Select(m => m.IssueId));
            var existingLocalIds = new HashSet<Guid>(_database.GetAll().Select(i => i.Id));
            var enqueuedUpserts = new List<Guid>();
            var remoteIssueIds = new HashSet<Guid>();
            var deletedSet = new HashSet<Guid>();
            foreach (var rawDel in snapshot.DeletedIssueIds ?? Enumerable.Empty<string>())
            {
                if (Guid.TryParse(rawDel, out var delId) && delId != Guid.Empty) deletedSet.Add(delId);
            }

            // N02 & N04 & R06: Perform all network media downloads BEFORE entering SuppressLocalMutationNotifications().
            // Also hydrate missing media for pending local issues that already exist locally (N04) and record failures (R06).
            var downloadedImages = new Dictionary<Guid, byte[]>();
            var downloadedAttachments = new Dictionary<Guid, byte[]>();
            var failedMediaDownloads = new List<PendingMediaDownload>();
            if (downloadMediaFn != null)
            {
                foreach (var dto in snapshot.Issues ?? Enumerable.Empty<CloudDirectIssueDto>())
                {
                    if (dto == null || !Guid.TryParse(dto.Id, out var issueId) || issueId == Guid.Empty) continue;
                    if (deletedSet.Contains(issueId)) continue;
                    if (pendingIssueIds.Contains(issueId) && !existingLocalIds.Contains(issueId)) continue;

                    var preDelImgs = new HashSet<Guid>();
                    foreach (var s in dto.DeletedImageIds ?? Enumerable.Empty<string>())
                    {
                        if (Guid.TryParse(s, out var g)) preDelImgs.Add(g);
                    }
                    var localImages = _database.GetIssueImages(issueId).ToDictionary(i => i.Id);
                    foreach (var imgDto in dto.Images ?? Enumerable.Empty<CloudDirectMediaRefDto>())
                    {
                        if (imgDto == null || !Guid.TryParse(imgDto.Id, out var imgId) || imgId == Guid.Empty) continue;
                        if (preDelImgs.Contains(imgId) || string.IsNullOrWhiteSpace(imgDto.MediaUrl)) continue;
                        if (!localImages.TryGetValue(imgId, out var existingImg) || !File.Exists(_imageService.GetImagePath(existingImg)))
                        {
                            try
                            {
                                var bytes = downloadMediaFn(imgDto.MediaUrl);
                                if (bytes != null && bytes.Length > 0)
                                {
                                    downloadedImages[imgId] = bytes;
                                }
                                else
                                {
                                    failedMediaDownloads.Add(new PendingMediaDownload
                                    {
                                        ProjectId = binding.ProjectId ?? string.Empty,
                                        BuildingId = binding.BuildingId ?? string.Empty,
                                        IssueId = issueId,
                                        MediaId = imgId,
                                        Kind = "image",
                                        MediaUrl = imgDto.MediaUrl ?? string.Empty,
                                        ImageRole = imgDto.ImageRole ?? string.Empty,
                                        DisplayOrder = imgDto.DisplayOrder,
                                        CreatedAtUtc = TryParseUtc(imgDto.CreatedAtUtc) ?? DateTime.UtcNow,
                                        LastError = "Empty or unauthorized media response."
                                    });
                                }
                            }
                            catch (Exception ex)
                            {
                                failedMediaDownloads.Add(new PendingMediaDownload
                                {
                                    ProjectId = binding.ProjectId ?? string.Empty,
                                    BuildingId = binding.BuildingId ?? string.Empty,
                                    IssueId = issueId,
                                    MediaId = imgId,
                                    Kind = "image",
                                    MediaUrl = imgDto.MediaUrl ?? string.Empty,
                                    ImageRole = imgDto.ImageRole ?? string.Empty,
                                    DisplayOrder = imgDto.DisplayOrder,
                                    CreatedAtUtc = TryParseUtc(imgDto.CreatedAtUtc) ?? DateTime.UtcNow,
                                    LastError = ex.Message
                                });
                            }
                        }
                    }

                    var preDelAtts = new HashSet<Guid>();
                    foreach (var s in dto.DeletedAttachmentIds ?? Enumerable.Empty<string>())
                    {
                        if (Guid.TryParse(s, out var g)) preDelAtts.Add(g);
                    }
                    var localAttachments = _database.GetIssueAttachments(issueId).ToDictionary(a => a.Id);
                    foreach (var attDto in dto.Attachments ?? Enumerable.Empty<CloudDirectMediaRefDto>())
                    {
                        if (attDto == null || !Guid.TryParse(attDto.Id, out var attId) || attId == Guid.Empty) continue;
                        if (preDelAtts.Contains(attId) || string.IsNullOrWhiteSpace(attDto.MediaUrl)) continue;
                        if (!localAttachments.TryGetValue(attId, out var existingAtt) || !File.Exists(_attachmentService.GetAttachmentPath(existingAtt)))
                        {
                            try
                            {
                                var bytes = downloadMediaFn(attDto.MediaUrl);
                                if (bytes != null && bytes.Length > 0)
                                {
                                    downloadedAttachments[attId] = bytes;
                                }
                                else
                                {
                                    failedMediaDownloads.Add(new PendingMediaDownload
                                    {
                                        ProjectId = binding.ProjectId ?? string.Empty,
                                        BuildingId = binding.BuildingId ?? string.Empty,
                                        IssueId = issueId,
                                        MediaId = attId,
                                        Kind = "attachment",
                                        MediaUrl = attDto.MediaUrl ?? string.Empty,
                                        FileName = attDto.FileName ?? string.Empty,
                                        CreatedAtUtc = TryParseUtc(attDto.CreatedAtUtc) ?? DateTime.UtcNow,
                                        LastError = "Empty or unauthorized attachment response."
                                    });
                                }
                            }
                            catch (Exception ex)
                            {
                                failedMediaDownloads.Add(new PendingMediaDownload
                                {
                                    ProjectId = binding.ProjectId ?? string.Empty,
                                    BuildingId = binding.BuildingId ?? string.Empty,
                                    IssueId = issueId,
                                    MediaId = attId,
                                    Kind = "attachment",
                                    MediaUrl = attDto.MediaUrl ?? string.Empty,
                                    FileName = attDto.FileName ?? string.Empty,
                                    CreatedAtUtc = TryParseUtc(attDto.CreatedAtUtc) ?? DateTime.UtcNow,
                                    LastError = ex.Message
                                });
                            }
                        }
                    }
                }
            }

            using (_database.BeginWrite())
            using (_database.SuppressLocalMutationNotifications())
            {
                // Re-read pending outbox IDs inside the write lock so UI edits saved during media download are never overwritten.
                pendingIssueIds = new HashSet<Guid>(_database.GetPendingCloudMutations(binding.ProjectId, binding.BuildingId).Select(m => m.IssueId));

                // 1. Custom field definitions
                if (snapshot.CustomFields != null && snapshot.CustomFields.Count > 0)
                {
                    SyncCustomFieldsFromSnapshot(snapshot.CustomFields);
                }

                var localById = _database.GetAll().ToDictionary(i => i.Id);

                // 2. Apply remote deletes / tombstones
                foreach (var delId in deletedSet)
                {
                    _database.DeletePendingCloudMutationsForIssue(delId, binding.ProjectId, binding.BuildingId);
                    _database.RemovePendingMediaDownloadsForIssue(binding.ProjectId, binding.BuildingId, delId);
                    pendingIssueIds.Remove(delId);
                    if (localById.TryGetValue(delId, out var victim))
                    {
                        var tomb = new DeletedIssueTombstone
                        {
                            IssueId = victim.Id,
                            Title = victim.Title,
                            DisplayId = victim.DisplayId,
                            DeletedBy = "Cloud Sync",
                            DeletedAtUtc = DateTime.UtcNow,
                            SourceType = victim.SourceType,
                            SourceReference = victim.SourceReference
                        };
                        _imageService.ApplySyncTombstone(tomb, victim);
                        localById.Remove(delId);
                        runResult.DeletedCount++;
                    }
                }

                // 3. Upsert & hydrate every remote issue (protecting metadata of pending local issues while absorbing comments/media)
                var canonicalRequests = new Dictionary<Guid, long>();
                foreach (var dto in snapshot.Issues ?? Enumerable.Empty<CloudDirectIssueDto>())
                {
                    if (dto == null || !Guid.TryParse(dto.Id, out var issueId) || issueId == Guid.Empty) continue;
                    if (deletedSet.Contains(issueId)) continue;
                    remoteIssueIds.Add(issueId);

                    var hasPendingLocal = pendingIssueIds.Contains(issueId);
                    localById.TryGetValue(issueId, out var local);
                    if (hasPendingLocal && local == null)
                    {
                        continue;
                    }

                    var mapped = FromIssueDto(dto, local, _coordinateMode);
                    if (!hasPendingLocal)
                    {
                        if (local == null)
                        {
                            var number = CloudSyncCoordinator.ParseCanonicalIssueNumber(dto.DisplayId);
                            var receipt = ContentIdentity.Id("cloud-direct-add", issueId.ToString("D"));
                            _database.AddFromSync(
                                mapped,
                                dto.DisplayId,
                                receipt,
                                preferredIssueNumber: number > 0 ? (long?)number : null,
                                actorOverride: mapped.CreatedBy,
                                allowDeletedSourceReuse: true,
                                allowDeletedIssueReuse: true);
                            runResult.AddedCount++;
                        }
                        else
                        {
                            if (HasIssueMetadataChanged(local, mapped))
                            {
                                _database.UpdateIssueFromCloudSnapshot(mapped);
                                runResult.UpdatedCount++;
                            }

                            var remoteNum = CloudSyncCoordinator.ParseCanonicalIssueNumber(dto.DisplayId);
                            if (remoteNum > 0 && local.IssueNumber != remoteNum)
                            {
                                canonicalRequests[issueId] = remoteNum;
                            }
                        }
                    }

                    var mediaActivityTime = hasPendingLocal && local != null ? local.UpdatedAtUtc : mapped.UpdatedAtUtc;

                    // 3a. Hydrate comments from timeline (N04: runs even when issue has local pending field edits)
                    foreach (var tl in dto.Timeline ?? Enumerable.Empty<CloudDirectTimelineEntryDto>())
                    {
                        if (tl == null || !string.Equals(tl.Kind, "CommentAdded", StringComparison.OrdinalIgnoreCase)) continue;
                        var commentId = ResolveTimelineCommentGuid(tl.Id, issueId);
                        var commentTime = TryParseUtc(tl.OccurredAtUtc) ?? mediaActivityTime;
                        var comment = new IssueComment(
                            commentId,
                            issueId,
                            string.IsNullOrWhiteSpace(tl.Actor) ? "BIM User" : tl.Actor.Trim(),
                            tl.CommentBody ?? string.Empty,
                            commentTime);
                        try
                        {
                            if (_database.ImportCommentFromSync(comment))
                            {
                                runResult.CommentsAppended++;
                            }
                        }
                        catch (InvalidDataException)
                        {
                            // Deterministic fallback if same comment already imported under legacy ID
                        }
                    }

                    // 3b. Hydrate media deletions
                    var delImgs = new HashSet<Guid>();
                    foreach (var s in dto.DeletedImageIds ?? Enumerable.Empty<string>())
                    {
                        if (Guid.TryParse(s, out var g))
                        {
                            delImgs.Add(g);
                            _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, g, "image");
                        }
                    }
                    var delAtts = new HashSet<Guid>();
                    foreach (var s in dto.DeletedAttachmentIds ?? Enumerable.Empty<string>())
                    {
                        if (Guid.TryParse(s, out var g))
                        {
                            delAtts.Add(g);
                            _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, g, "attachment");
                        }
                    }
                    if (delImgs.Count > 0 || delAtts.Count > 0)
                    {
                        _database.ApplyMediaDeletionsFromSync(issueId, delImgs, delAtts, "Cloud Sync", mediaActivityTime);
                    }

                    // 3c. Hydrate images
                    var localImages = _database.GetIssueImages(issueId).ToDictionary(i => i.Id);
                    var rolesToApply = new Dictionary<Guid, string>();
                    var ordersToApply = new Dictionary<Guid, int>();
                    foreach (var imgDto in dto.Images ?? Enumerable.Empty<CloudDirectMediaRefDto>())
                    {
                        if (imgDto == null || !Guid.TryParse(imgDto.Id, out var imgId) || imgId == Guid.Empty) continue;
                        if (delImgs.Contains(imgId)) continue;

                        if (!localImages.TryGetValue(imgId, out var existingImg) || !File.Exists(_imageService.GetImagePath(existingImg)))
                        {
                            if (downloadedImages.TryGetValue(imgId, out var bytes) && bytes != null && bytes.Length > 0)
                            {
                                var imgTime = TryParseUtc(imgDto.CreatedAtUtc) ?? mediaActivityTime;
                                if (_imageService.ImportRemoteImageBytes(issueId, imgId, bytes, imgTime, imgDto.DisplayOrder, imgDto.ImageRole))
                                {
                                    runResult.ImagesAdded++;
                                    _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, imgId, "image");
                                }
                            }
                        }
                        else
                        {
                            _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, imgId, "image");
                        }

                        var normalizedRole = IssueImageRoleHelper.NormalizeStorageString(imgDto.ImageRole);
                        if (!string.IsNullOrEmpty(normalizedRole) && (existingImg == null || IssueImageRoleHelper.ToStorageString(existingImg.ImageRole) != normalizedRole))
                        {
                            rolesToApply[imgId] = normalizedRole;
                        }
                        if (existingImg == null || existingImg.DisplayOrder != imgDto.DisplayOrder)
                        {
                            ordersToApply[imgId] = imgDto.DisplayOrder;
                        }
                    }

                    if (ordersToApply.Count > 0)
                    {
                        _database.ApplyImageOrderFromSync(issueId, ordersToApply, mediaActivityTime);
                    }
                    if (rolesToApply.Count > 0)
                    {
                        _database.ApplyImageRolesFromSync(issueId, rolesToApply, mediaActivityTime);
                    }

                    // 3d. Hydrate attachments
                    var localAttachments = _database.GetIssueAttachments(issueId).ToDictionary(a => a.Id);
                    foreach (var attDto in dto.Attachments ?? Enumerable.Empty<CloudDirectMediaRefDto>())
                    {
                        if (attDto == null || !Guid.TryParse(attDto.Id, out var attId) || attId == Guid.Empty) continue;
                        if (delAtts.Contains(attId)) continue;

                        if (!localAttachments.TryGetValue(attId, out var existingAtt) || !File.Exists(_attachmentService.GetAttachmentPath(existingAtt)))
                        {
                            if (downloadedAttachments.TryGetValue(attId, out var bytes) && bytes != null && bytes.Length > 0)
                            {
                                var fileName = string.IsNullOrWhiteSpace(attDto.FileName) ? "attachment.bin" : Path.GetFileName(attDto.FileName);
                                var ext = Path.GetExtension(fileName);
                                var relPath = IssueDatabase.GetRelativeAttachmentPath(issueId, attId, ext);
                                var attTime = TryParseUtc(attDto.CreatedAtUtc) ?? mediaActivityTime;
                                var att = new IssueAttachment(attId, issueId, fileName, relPath, bytes.LongLength, attTime);
                                if (_attachmentService.ImportRemoteAttachmentBytes(att, bytes))
                                {
                                    runResult.AttachmentsAdded++;
                                    _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, attId, "attachment");
                                }
                            }
                        }
                        else
                        {
                            _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, issueId, attId, "attachment");
                        }
                    }
                }

                foreach (var failed in failedMediaDownloads)
                {
                    if (!deletedSet.Contains(failed.IssueId))
                    {
                        _database.UpsertPendingMediaDownload(failed);
                    }
                }

                if (canonicalRequests.Count > 0)
                {
                    _database.ApplyIssueNumbersFromSync(canonicalRequests);
                }

                // 4. First Cloud-Direct sync (initial upgrade / bind): mark surviving local-only issues ONLY when allowed (never on cross-building switch)
                if (previousRevision == 0 && enqueueLocalOnlyOnInitialSync && !isPullOnly && !_database.IsReadOnly)
                {
                    foreach (var local in _database.GetAll())
                    {
                        if (!remoteIssueIds.Contains(local.Id) && !deletedSet.Contains(local.Id) && !pendingIssueIds.Contains(local.Id))
                        {
                            enqueuedUpserts.Add(local.Id);
                        }
                    }
                }

                _database.SetCloudSyncState(binding.ProjectId, binding.BuildingId, snapshot.Revision, DateTime.UtcNow);
            }

            // Enqueue outside suppression scope so LocalOutbox writes proceed normally.
            foreach (var id in enqueuedUpserts)
            {
                _database.EnqueueCloudUpsert(id, binding.ProjectId, binding.BuildingId);
            }
        }

        internal int RetryPendingMediaDownloads(
            CloudSyncBinding binding,
            Func<string, byte[]> downloadMediaFn,
            ChannelSyncRunResult runResult,
            out bool needsUrlRefresh)
        {
            needsUrlRefresh = false;
            if (binding == null || _database.IsReadOnly) return 0;

            var pending = _database.GetPendingMediaDownloads(binding.ProjectId, binding.BuildingId);
            if (pending.Count == 0) return 0;

            var existingIssues = _database.GetAll().ToDictionary(i => i.Id);
            var hydrated = 0;

            foreach (var item in pending)
            {
                if (!existingIssues.TryGetValue(item.IssueId, out var issue))
                {
                    _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, item.IssueId, item.MediaId, item.Kind);
                    continue;
                }

                if (string.Equals(item.Kind, "attachment", StringComparison.OrdinalIgnoreCase))
                {
                    var localAtts = _database.GetIssueAttachments(item.IssueId).ToDictionary(a => a.Id);
                    if (localAtts.TryGetValue(item.MediaId, out var existingAtt) && File.Exists(_attachmentService.GetAttachmentPath(existingAtt)))
                    {
                        _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, item.IssueId, item.MediaId, "attachment");
                        continue;
                    }
                }
                else
                {
                    var localImgs = _database.GetIssueImages(item.IssueId).ToDictionary(i => i.Id);
                    if (localImgs.TryGetValue(item.MediaId, out var existingImg) && File.Exists(_imageService.GetImagePath(existingImg)))
                    {
                        _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, item.IssueId, item.MediaId, "image");
                        continue;
                    }
                }

                if (downloadMediaFn == null || string.IsNullOrWhiteSpace(item.MediaUrl))
                {
                    needsUrlRefresh = true;
                    continue;
                }

                byte[] bytes = null;
                string downloadError = null;
                try
                {
                    bytes = downloadMediaFn(item.MediaUrl);
                }
                catch (Exception ex)
                {
                    downloadError = ex.Message;
                }

                if (bytes == null || bytes.Length == 0)
                {
                    item.LastError = string.IsNullOrWhiteSpace(downloadError) ? "Empty or expired media URL." : downloadError;
                    _database.UpsertPendingMediaDownload(item);
                    needsUrlRefresh = true;
                    continue;
                }

                using (_database.SuppressLocalMutationNotifications())
                {
                    if (string.Equals(item.Kind, "attachment", StringComparison.OrdinalIgnoreCase))
                    {
                        var fileName = string.IsNullOrWhiteSpace(item.FileName) ? "attachment.bin" : Path.GetFileName(item.FileName);
                        var ext = Path.GetExtension(fileName);
                        var relPath = IssueDatabase.GetRelativeAttachmentPath(item.IssueId, item.MediaId, ext);
                        var attTime = item.CreatedAtUtc == default ? issue.UpdatedAtUtc : item.CreatedAtUtc;
                        var att = new IssueAttachment(item.MediaId, item.IssueId, fileName, relPath, bytes.LongLength, attTime);
                        if (_attachmentService.ImportRemoteAttachmentBytes(att, bytes))
                        {
                            if (runResult != null) runResult.AttachmentsAdded++;
                            hydrated++;
                        }
                    }
                    else
                    {
                        var imgTime = item.CreatedAtUtc == default ? issue.UpdatedAtUtc : item.CreatedAtUtc;
                        if (_imageService.ImportRemoteImageBytes(item.IssueId, item.MediaId, bytes, imgTime, item.DisplayOrder, item.ImageRole))
                        {
                            if (runResult != null) runResult.ImagesAdded++;
                            hydrated++;
                        }
                    }

                    _database.RemovePendingMediaDownload(binding.ProjectId, binding.BuildingId, item.IssueId, item.MediaId, item.Kind);
                }
            }

            return hydrated;
        }

        private void SyncCustomFieldsFromSnapshot(IEnumerable<CloudDirectCustomFieldDto> remoteFields)
        {
            var localFields = _database.GetCustomFieldDefinitions(activeOnly: false).ToList();
            var byId = localFields.ToDictionary(f => f.Id);
            var changed = false;

            foreach (var rf in remoteFields)
            {
                if (rf == null || !Guid.TryParse(rf.Id, out var fid) || fid == Guid.Empty) continue;
                if (string.IsNullOrWhiteSpace(rf.Name)) continue;

                var fieldType = Enum.TryParse<CustomFieldType>(rf.FieldType, true, out var parsedType) && Enum.IsDefined(typeof(CustomFieldType), parsedType)
                    ? parsedType
                    : CustomFieldType.Text;

                if (byId.TryGetValue(fid, out var existing))
                {
                    if (!string.Equals(existing.Name, rf.Name.Trim(), StringComparison.Ordinal)
                        || existing.FieldType != fieldType
                        || existing.DisplayOrder != rf.DisplayOrder
                        || existing.IsRequired != rf.IsRequired
                        || existing.IsActive != rf.IsActive
                        || !string.Equals(existing.OptionsText ?? string.Empty, rf.OptionsText ?? string.Empty, StringComparison.Ordinal))
                    {
                        existing.Name = rf.Name.Trim();
                        existing.FieldType = fieldType;
                        existing.DisplayOrder = rf.DisplayOrder;
                        existing.IsRequired = rf.IsRequired;
                        existing.IsActive = rf.IsActive;
                        existing.Options = CustomFieldDefinition.ParseOptionsText(rf.OptionsText).ToList();
                        changed = true;
                    }
                }
                else if (!localFields.Any(lf => string.Equals(lf.Name, rf.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    localFields.Add(new CustomFieldDefinition
                    {
                        Id = fid,
                        Name = rf.Name.Trim(),
                        FieldType = fieldType,
                        DisplayOrder = rf.DisplayOrder > 0 ? rf.DisplayOrder : localFields.Count + 1,
                        IsRequired = rf.IsRequired,
                        IsActive = rf.IsActive,
                        Options = CustomFieldDefinition.ParseOptionsText(rf.OptionsText).ToList(),
                        CreatedAtUtc = DateTime.UtcNow
                    });
                    changed = true;
                }
            }

            if (changed)
            {
                _database.SaveCustomFieldDefinitions(localFields);
            }
        }

        private static List<CloudDirectCustomFieldDto> BuildCustomFieldDtos(IEnumerable<CustomFieldDefinition> defs)
        {
            var list = new List<CloudDirectCustomFieldDto>();
            foreach (var def in defs ?? Enumerable.Empty<CustomFieldDefinition>())
            {
                if (def == null) continue;
                list.Add(new CloudDirectCustomFieldDto
                {
                    Id = def.Id.ToString("D"),
                    Name = def.Name ?? string.Empty,
                    FieldType = def.FieldType.ToString(),
                    DisplayOrder = def.DisplayOrder,
                    IsRequired = def.IsRequired,
                    IsActive = def.IsActive,
                    OptionsText = def.OptionsText ?? string.Empty
                });
            }
            return list;
        }

        internal static CloudDirectIssueDto ToIssueDto(Issue issue)
        {
            Dictionary<string, string> cfDict = null;
            if (issue.CustomFieldValues != null && issue.CustomFieldValues.Count > 0)
            {
                cfDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in issue.CustomFieldValues)
                {
                    cfDict[pair.Key.ToString("D")] = pair.Value ?? string.Empty;
                }
            }

            List<CloudDirectElementRefDto> elemDtos = null;
            if (issue.ElementRefs != null && issue.ElementRefs.Count > 0)
            {
                elemDtos = issue.ElementRefs.Select(e => new CloudDirectElementRefDto
                {
                    IdKind = e.IsIfcExpress ? "ifcExpress" : "revit",
                    IfcGlobalId = string.IsNullOrWhiteSpace(e.IfcGlobalId) ? null : e.IfcGlobalId,
                    Role = e.Role ?? "Primary",
                    Model = e.SourceModelFile ?? string.Empty,
                    ElementId = e.ElementId ?? 0L
                }).ToList();
            }

            CloudDirectCameraPoseDto camDto = null;
            if (issue.CameraPose != null && issue.CameraPose.IsValid())
            {
                camDto = new CloudDirectCameraPoseDto
                {
                    IsPerspective = issue.CameraPose.IsPerspective,
                    Fov = issue.CameraPose.FieldOfViewDegrees,
                    PosX = issue.CameraPose.PosX,
                    PosY = issue.CameraPose.PosY,
                    PosZ = issue.CameraPose.PosZ,
                    DirX = issue.CameraPose.DirX,
                    DirY = issue.CameraPose.DirY,
                    DirZ = issue.CameraPose.DirZ,
                    UpX = issue.CameraPose.UpX,
                    UpY = issue.CameraPose.UpY,
                    UpZ = issue.CameraPose.UpZ,
                    SectionBox = issue.CameraPose.HasSectionBox ? new CloudDirectSectionBoxDto
                    {
                        MinX = issue.CameraPose.SectionBoxMinX ?? 0,
                        MinY = issue.CameraPose.SectionBoxMinY ?? 0,
                        MinZ = issue.CameraPose.SectionBoxMinZ ?? 0,
                        MaxX = issue.CameraPose.SectionBoxMaxX ?? 0,
                        MaxY = issue.CameraPose.SectionBoxMaxY ?? 0,
                        MaxZ = issue.CameraPose.SectionBoxMaxZ ?? 0
                    } : null
                };
            }

            return new CloudDirectIssueDto
            {
                Id = issue.Id.ToString("D"),
                DisplayId = issue.DisplayId ?? string.Empty,
                Title = issue.Title ?? string.Empty,
                Description = issue.Description ?? string.Empty,
                Status = issue.Status.ToString(),
                Priority = issue.Priority.ToString(),
                Assignee = issue.Assignee ?? string.Empty,
                Watchers = issue.Watchers != null ? issue.Watchers.ToList() : new List<string>(),
                DueDate = issue.DueDate.HasValue ? issue.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty,
                StartDate = issue.StartDate.HasValue ? issue.StartDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty,
                Level = issue.Level ?? string.Empty,
                Location = issue.Location ?? string.Empty,
                RootCause = issue.RootCause ?? string.Empty,
                IssueType = issue.IssueType ?? string.Empty,
                IssueSubtype = issue.IssueSubtype ?? string.Empty,
                IsPublished = issue.IsPublished,
                CoordinateMode = issue.CoordinateMode.ToString(),
                PinMetersX = issue.PinMetersX,
                PinMetersY = issue.PinMetersY,
                PinMetersZ = issue.PinMetersZ,
                ElementRefs = elemDtos,
                CameraPose = camDto,
                SourceType = issue.SourceType.ToString(),
                SourceReference = issue.SourceReference ?? string.Empty,
                ViewpointReference = issue.ViewpointReference ?? string.Empty,
                CustomFieldValues = cfDict,
                CreatedBy = issue.CreatedBy ?? string.Empty,
                UpdatedBy = issue.UpdatedBy ?? string.Empty,
                CreatedAtUtc = issue.CreatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                UpdatedAtUtc = issue.UpdatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                ClosedBy = issue.ClosedBy ?? string.Empty,
                ClosedAtUtc = issue.ClosedAtUtc.HasValue ? issue.ClosedAtUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : string.Empty
            };
        }

        internal static Issue FromIssueDto(CloudDirectIssueDto dto, Issue local, CoordinateSystemMode defaultCoordMode)
        {
            var id = Guid.Parse(dto.Id);
            var status = IssueStatusDisplay.TryParseFlexible(dto.Status, out var parsedStatus) ? parsedStatus : (local?.Status ?? IssueStatus.Open);
            var priority = Enum.TryParse<IssuePriority>(dto.Priority, true, out var parsedPri) && Enum.IsDefined(typeof(IssuePriority), parsedPri)
                ? parsedPri
                : (local?.Priority ?? IssuePriority.Normal);
            var coordMode = Enum.TryParse<CoordinateSystemMode>(dto.CoordinateMode, true, out var parsedMode) && Enum.IsDefined(typeof(CoordinateSystemMode), parsedMode)
                ? parsedMode
                : (local?.CoordinateMode ?? defaultCoordMode);
            var sourceType = Enum.TryParse<IssueSourceType>(dto.SourceType, true, out var parsedSrc) && Enum.IsDefined(typeof(IssueSourceType), parsedSrc)
                ? parsedSrc
                : (local?.SourceType ?? IssueSourceType.Manual);

            DateTime? dueDate = dto.DueDate == null
                ? local?.DueDate
                : (string.IsNullOrWhiteSpace(dto.DueDate) ? (DateTime?)null : TryParseDateOnly(dto.DueDate));
            DateTime? startDate = dto.StartDate == null
                ? local?.StartDate
                : (string.IsNullOrWhiteSpace(dto.StartDate) ? (DateTime?)null : TryParseDateOnly(dto.StartDate));

            var createdAt = TryParseUtc(dto.CreatedAtUtc) ?? local?.CreatedAtUtc ?? DateTime.UtcNow;
            var updatedAt = TryParseUtc(dto.UpdatedAtUtc) ?? local?.UpdatedAtUtc ?? createdAt;
            var closedAt = dto.ClosedAtUtc == null
                ? local?.ClosedAtUtc
                : (string.IsNullOrWhiteSpace(dto.ClosedAtUtc) ? (DateTime?)null : TryParseUtc(dto.ClosedAtUtc));

            var cfMap = new Dictionary<Guid, string>();
            if (dto.CustomFieldValues != null)
            {
                foreach (var kv in dto.CustomFieldValues)
                {
                    if (Guid.TryParse(kv.Key, out var fid) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        cfMap[fid] = kv.Value;
                    }
                }
            }
            else if (local?.CustomFieldValues != null)
            {
                foreach (var kv in local.CustomFieldValues)
                {
                    cfMap[kv.Key] = kv.Value;
                }
            }

            IReadOnlyList<IssueElementRef> elemRefs = local?.ElementRefs;
            if (dto.ElementRefs != null)
            {
                var mappedRefs = new List<IssueElementRef>();
                foreach (var e in dto.ElementRefs)
                {
                    if (e == null) continue;
                    var isIfc = string.Equals(e.IdKind, "ifcExpress", StringComparison.OrdinalIgnoreCase);
                    var matchingLocal = local?.ElementRefs?.FirstOrDefault(le =>
                        le != null && le.IsIfcExpress == isIfc && le.ElementId == e.ElementId &&
                        string.Equals(le.SourceModelFile ?? string.Empty, e.Model ?? string.Empty, StringComparison.OrdinalIgnoreCase));
                    mappedRefs.Add(new IssueElementRef
                    {
                        Role = string.IsNullOrWhiteSpace(e.Role) ? "Primary" : e.Role,
                        SourceModelFile = e.Model ?? string.Empty,
                        IdKind = isIfc ? "ifcExpress" : "revit",
                        IfcGlobalId = e.IfcGlobalId ?? string.Empty,
                        IfcExpressId = isIfc && e.ElementId > 0 ? (long?)e.ElementId : null,
                        RevitElementId = !isIfc && e.ElementId > 0 ? (long?)e.ElementId : null,
                        RevitUniqueId = matchingLocal?.RevitUniqueId ?? string.Empty,
                        CategoryName = matchingLocal?.CategoryName ?? string.Empty,
                        ElementName = matchingLocal?.ElementName ?? string.Empty
                    });
                }
                elemRefs = mappedRefs;
            }

            IssueCameraPose cameraPose = local?.CameraPose;
            if (dto.CameraPose != null)
            {
                cameraPose = new IssueCameraPose
                {
                    IsPerspective = dto.CameraPose.IsPerspective,
                    FieldOfViewDegrees = dto.CameraPose.Fov > 0 ? dto.CameraPose.Fov : 45.0,
                    PosX = dto.CameraPose.PosX,
                    PosY = dto.CameraPose.PosY,
                    PosZ = dto.CameraPose.PosZ,
                    DirX = dto.CameraPose.DirX,
                    DirY = dto.CameraPose.DirY,
                    DirZ = dto.CameraPose.DirZ,
                    UpX = dto.CameraPose.UpX,
                    UpY = dto.CameraPose.UpY,
                    UpZ = dto.CameraPose.UpZ,
                    SectionBoxMinX = dto.CameraPose.SectionBox?.MinX,
                    SectionBoxMinY = dto.CameraPose.SectionBox?.MinY,
                    SectionBoxMinZ = dto.CameraPose.SectionBox?.MinZ,
                    SectionBoxMaxX = dto.CameraPose.SectionBox?.MaxX,
                    SectionBoxMaxY = dto.CameraPose.SectionBox?.MaxY,
                    SectionBoxMaxZ = dto.CameraPose.SectionBox?.MaxZ
                };
            }

            // Preserve local Navisworks .nwf ViewpointReference when server does not carry one.
            var viewpointRef = !string.IsNullOrWhiteSpace(dto.ViewpointReference)
                ? dto.ViewpointReference.Trim()
                : (!string.IsNullOrWhiteSpace(local?.ViewpointReference) ? local.ViewpointReference : string.Empty);

            // IssueDatabase.InsertIssueCore requires IssueNumber == 0 on brand-new AddFromSync inserts;
            // preferredIssueNumber passed to AddFromSync assigns the canonical number afterward.
            var num = local != null ? local.IssueNumber : 0L;

            var pinMetersX = dto.PinMetersX ?? local?.PinMetersX;
            var pinMetersY = dto.PinMetersY ?? local?.PinMetersY;
            var pinMetersZ = dto.PinMetersZ ?? local?.PinMetersZ;

            return new Issue(
                id,
                string.IsNullOrWhiteSpace(dto.Title) ? (local?.Title ?? "Untitled Issue") : dto.Title,
                dto.Description ?? local?.Description ?? string.Empty,
                status,
                priority,
                dto.Assignee ?? local?.Assignee ?? string.Empty,
                createdAt,
                updatedAt,
                sourceType,
                dto.SourceReference ?? local?.SourceReference,
                viewpointRef,
                dueDate,
                dto.Level ?? local?.Level ?? string.Empty,
                dto.Location ?? local?.Location ?? string.Empty,
                num,
                dto.RootCause ?? local?.RootCause ?? string.Empty,
                local?.PinX,
                local?.PinY,
                local?.PinZ,
                dto.IssueType ?? local?.IssueType ?? string.Empty,
                dto.IssueSubtype ?? local?.IssueSubtype ?? string.Empty,
                startDate,
                dto.IsPublished ?? local?.IsPublished ?? true,
                dto.Watchers ?? (local?.Watchers != null ? local.Watchers.ToList() : null),
                cfMap,
                coordMode,
                pinMetersX,
                pinMetersY,
                pinMetersZ,
                cameraPose,
                elemRefs,
                dto.CreatedBy ?? local?.CreatedBy ?? string.Empty,
                dto.UpdatedBy ?? local?.UpdatedBy ?? string.Empty,
                dto.ClosedBy ?? local?.ClosedBy ?? string.Empty,
                closedAt);
        }

        private static bool HasIssueMetadataChanged(Issue a, Issue b)
        {
            if (a == null || b == null) return true;
            return !string.Equals(a.Title, b.Title, StringComparison.Ordinal)
                || !string.Equals(a.Description, b.Description, StringComparison.Ordinal)
                || a.Status != b.Status
                || a.Priority != b.Priority
                || !string.Equals(a.Assignee, b.Assignee, StringComparison.Ordinal)
                || a.DueDate != b.DueDate
                || a.StartDate != b.StartDate
                || !string.Equals(a.Level, b.Level, StringComparison.Ordinal)
                || !string.Equals(a.Location, b.Location, StringComparison.Ordinal)
                || !string.Equals(a.RootCause, b.RootCause, StringComparison.Ordinal)
                || !string.Equals(a.IssueType, b.IssueType, StringComparison.Ordinal)
                || !string.Equals(a.IssueSubtype, b.IssueSubtype, StringComparison.Ordinal)
                || a.IsPublished != b.IsPublished
                || !string.Equals(a.ViewpointReference, b.ViewpointReference, StringComparison.Ordinal)
                || !string.Equals(a.WatchersDisplay, b.WatchersDisplay, StringComparison.Ordinal)
                || a.CoordinateMode != b.CoordinateMode
                || a.PinMetersX != b.PinMetersX
                || a.PinMetersY != b.PinMetersY
                || a.PinMetersZ != b.PinMetersZ
                || !SpatialMetadataSerializer.CameraEquals(a.CameraPose, b.CameraPose)
                || !SpatialMetadataSerializer.ElementRefsEqual(a.ElementRefs, b.ElementRefs)
                || !string.Equals(a.ClosedBy, b.ClosedBy, StringComparison.Ordinal)
                || a.ClosedAtUtc != b.ClosedAtUtc
                || a.UpdatedAtUtc != b.UpdatedAtUtc
                || !CustomFieldsEqual(a.CustomFieldValues, b.CustomFieldValues);
        }

        private static bool CustomFieldsEqual(IReadOnlyDictionary<Guid, string> left, IReadOnlyDictionary<Guid, string> right)
        {
            var lCount = left?.Count ?? 0;
            var rCount = right?.Count ?? 0;
            if (lCount != rCount) return false;
            if (lCount == 0) return true;
            foreach (var kv in left)
            {
                if (!right.TryGetValue(kv.Key, out var rVal) || !string.Equals(kv.Value ?? string.Empty, rVal ?? string.Empty, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private static Guid ResolveTimelineCommentGuid(string timelineId, Guid issueId)
        {
            var raw = (timelineId ?? string.Empty).Trim();
            if (raw.StartsWith("c-", StringComparison.OrdinalIgnoreCase)) raw = raw.Substring(2);
            if (Guid.TryParse(raw, out var parsed) && parsed != Guid.Empty) return parsed;
            return ContentIdentity.Id("cloud-comment", issueId.ToString("D"), timelineId ?? string.Empty);
        }

        private static DateTime? TryParseDateOnly(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var clean = text.Trim();
            if (clean.Length >= 10) clean = clean.Substring(0, 10);
            return DateTime.TryParseExact(clean, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt.Date
                : (DateTime?)null;
        }

        private static DateTime? TryParseUtc(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                return dto.UtcDateTime;
            }
            return null;
        }

        private static string ComputeFileSha256Hex(string diskPath)
        {
            using var stream = File.OpenRead(diskPath);
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static (string Ext, string ContentType) ResolveImageExtAndContentType(string diskPath)
        {
            var ext = (Path.GetExtension(diskPath) ?? string.Empty).TrimStart('.').ToLowerInvariant();
            switch (ext)
            {
                case "jpg":
                case "jpeg":
                    return ("jpg", "image/jpeg");
                case "webp":
                    return ("webp", "image/webp");
                default:
                    return ("png", "image/png");
            }
        }
    }
}
