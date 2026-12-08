using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal enum ChannelPackageApplyStatus
    {
        SkippedOwnPackage = 0,
        AlreadyApplied = 1,
        Applied = 2,
        ConflictDeferred = 3,
        WrongChannel = 4
    }

    internal sealed class ChannelPackageApplyResult
    {
        public ChannelPackageApplyStatus Status { get; set; }
        public SyncMergeResult MergeResult { get; set; }
        public int ConflictCount { get; set; }
        public Guid PackageId { get; set; }
    }

    internal sealed class IssueSyncService
    {
        internal IssueDatabase Database => _database;
        internal IssueImageService ImageService => _imageService;
        internal IssueAttachmentService AttachmentService => _attachmentService;
        private const string PendingFile = ".pending-sync";
        private const string ManifestFileName = "sync-manifest.xml";
        private const int MaxEntries = 25000;
        private const long MaxEntryBytes = 512L * 1024 * 1024;
        internal const long MaxTotalArchiveBytes = 1024L * 1024 * 1024;

        private readonly IssueDatabase _database;
        private readonly IssueImageService _imageService;
        private readonly IssueAttachmentService _attachmentService;

        public IssueSyncService(
            IssueDatabase database,
            IssueImageService imageService,
            IssueAttachmentService attachmentService)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
            _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));
        }

        public SyncPackageManifest BuildExportManifest(
            SyncExportScope scope,
            IList<Issue> filteredIssues,
            DateTime? sinceUtc,
            bool includeImages,
            bool includeAttachments,
            bool includeTombstones,
            string modelDisplayName,
            string modelKey,
            Guid? channelId = null,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared,
            bool isCloudChannel = false)
        {
            if (IssueDatabase.GetModelKeyHash(modelKey) != _database.ModelKeyHash)
                throw new InvalidDataException("Wrong model for sync export.");
            var allLocal = _database.GetAll();
            IEnumerable<Issue> selected;

            switch (scope)
            {
                case SyncExportScope.FilteredSubset:
                    var ids = new HashSet<Guid>((filteredIssues ?? new List<Issue>()).Where(i => i != null).Select(i => i.Id));
                    selected = allLocal.Where(i => ids.Contains(i.Id) && i.IsPublished);
                    break;

                case SyncExportScope.AllPublished:
                    selected = allLocal.Where(i => i.IsPublished);
                    break;

                case SyncExportScope.IncrementalDelta:
                default:
                    selected = sinceUtc.HasValue
                        ? allLocal.Where(i => i.IsPublished && i.UpdatedAtUtc > sinceUtc.Value)
                        : allLocal.Where(i => i.IsPublished);
                    break;
            }

            var manifest = new SyncPackageManifest
            {
                PackageId = Guid.NewGuid(),
                DatabaseId = _database.Owner.DatabaseId.ToString("D"),
                ModelId = _database.Owner.ModelId.ToString("D"),
                CreatedAtUtc = DateTime.UtcNow,
                CreatedBy = Loc.ResolveActorName(),
                SourceModelName = Path.GetFileName(modelDisplayName ?? modelKey ?? string.Empty),
                SourceModelPath = Path.GetFileName(modelKey) ?? string.Empty,
                ModelKeyHash = string.IsNullOrWhiteSpace(modelKey) ? string.Empty : IssueDatabase.GetModelKeyHash(modelKey),
                ChannelId = channelId.HasValue && channelId.Value != Guid.Empty ? channelId : null,
                CoordinateMode = coordinateMode,
                SourceHostApp = "Navisworks",
                SinceUtc = scope == SyncExportScope.IncrementalDelta ? sinceUtc : null,
                CustomFields = _database.GetCustomFieldDefinitions(activeOnly: false)
            };

            // Cloud peers retain a withdrawn issue as a draft without sending local-only drafts.
            // OneDrive peers continue to use their existing hidden-issue protocol.
            if (isCloudChannel && scope != SyncExportScope.FilteredSubset)
            {
                var withdrawn = FindLocallyHiddenIssues(allLocal, manifest.SinceUtc);
                selected = selected.Concat(allLocal.Where(issue => withdrawn.ContainsKey(issue.Id)));
            }
            else if (manifest.ChannelId.HasValue && scope != SyncExportScope.FilteredSubset)
            {
                foreach (var pair in FindLocallyHiddenIssues(allLocal, manifest.SinceUtc))
                    manifest.HiddenIssues.Add(pair.Key, pair.Value);
                if (scope == SyncExportScope.AllPublished)
                {
                    var publishedIds = new HashSet<Guid>(allLocal.Where(i => i.IsPublished).Select(i => i.Id));
                    foreach (var pair in _database.GetSyncedHiddenIssues(manifest.ChannelId.Value))
                    {
                        if (!publishedIds.Contains(pair.Key) && !manifest.HiddenIssues.ContainsKey(pair.Key))
                            manifest.HiddenIssues.Add(pair.Key, pair.Value);
                    }
                }
            }

            foreach (var issue in selected)
            {
                var rec = new SyncIssueRecord
                {
                    Issue = issue,
                    Comments = _database.GetComments(issue.Id),
                    History = _database.GetHistory(issue.Id)
                };

                if (includeImages)
                {
                    rec.DeletedImageIds.UnionWith(GetRetiredMediaIds(rec.History, images: true));
                    foreach (var img in _database.GetIssueImages(issue.Id))
                    {
                        var diskPath = _imageService.GetImagePath(img);
                        if (!File.Exists(diskPath)) throw new IOException("Required managed file missing: " + diskPath);
                        rec.Images.Add(new SyncImageEntry
                        {
                            Id = img.Id,
                            ArchivePath = "images/" + issue.Id.ToString("D") + "/" + img.Id.ToString("D") + ".png",
                            CreatedAtUtc = img.CreatedAtUtc,
                            DisplayOrder = img.DisplayOrder,
                            ImageRole = IssueImageRoleHelper.ToStorageString(img.ImageRole)
                        });
                    }
                    rec.DeletedImageIds.ExceptWith(rec.Images.Select(image => image.Id));
                }

                if (includeAttachments)
                {
                    rec.DeletedAttachmentIds.UnionWith(GetRetiredMediaIds(rec.History, images: false));
                    foreach (var att in _database.GetIssueAttachments(issue.Id))
                    {
                        var diskPath = _attachmentService.GetAttachmentPath(att);
                        if (!File.Exists(diskPath)) throw new IOException("Required managed file missing: " + diskPath);
                        var ext = (Path.GetExtension(att.OriginalFileName) ?? string.Empty).ToLowerInvariant();
                        rec.Attachments.Add(new SyncAttachmentEntry
                        {
                            Id = att.Id,
                            OriginalFileName = att.OriginalFileName,
                            ArchivePath = "files/" + issue.Id.ToString("D") + "/" + att.Id.ToString("D") + ext,
                            FileSizeBytes = att.FileSizeBytes,
                            CreatedAtUtc = att.CreatedAtUtc
                        });
                    }
                    rec.DeletedAttachmentIds.ExceptWith(rec.Attachments.Select(attachment => attachment.Id));
                }

                manifest.Issues.Add(rec);
            }

            if (includeTombstones)
            {
                manifest.Tombstones = _database.GetDeletedIssueTombstones(manifest.SinceUtc).Where(t => t.OriginDatabase == manifest.DatabaseId && t.OriginModel == manifest.ModelId).ToList();
            }

            return manifest;
        }

        internal IDictionary<Guid, DateTime> FindLocallyHiddenIssues(IEnumerable<Issue> issues, DateTime? sinceUtc)
        {
            var result = new Dictionary<Guid, DateTime>();
            foreach (var issue in issues.Where(i => !i.IsPublished && (!sinceUtc.HasValue || i.UpdatedAtUtc > sinceUtc.Value)))
            {
                var transition = _database.GetHistory(issue.Id).FirstOrDefault(h => h.Changes.Any(c =>
                    c.FieldName == "IsPublished" && c.PreviousValue == "Published" && c.NewValue == "Draft"));
                if (transition != null && (!sinceUtc.HasValue || transition.OccurredAtUtc > sinceUtc.Value))
                    result.Add(issue.Id, transition.OccurredAtUtc);
            }
            return result;
        }

        public SyncPackageManifest ExportPackage(
            string outputFilePath,
            SyncExportScope scope,
            IList<Issue> filteredIssues,
            DateTime? sinceUtc,
            bool includeImages,
            bool includeAttachments,
            bool includeTombstones,
            string modelDisplayName,
            string modelKey,
            Guid? channelId = null,
            CoordinateSystemMode coordinateMode = CoordinateSystemMode.Shared,
            bool isCloudChannel = false)
        {
            if (string.IsNullOrWhiteSpace(outputFilePath))
            {
                throw new ArgumentException("Output file path is required.", nameof(outputFilePath));
            }

            using var suppressMutations = _database.SuppressLocalMutationNotifications();
            using var operation = _database.BeginWrite();
            var manifest = BuildExportManifest(
                scope,
                filteredIssues,
                sinceUtc,
                includeImages,
                includeAttachments,
                includeTombstones,
                modelDisplayName,
                modelKey,
                channelId,
                coordinateMode,
                isCloudChannel);

            var stagingDir = Path.Combine(
                Path.GetTempPath(),
                "BIMIssueManagerSync_Exp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);

            try
            {
                WriteManifestXml(manifest, Path.Combine(stagingDir, ManifestFileName));

                if (!isCloudChannel)
                {
                    var teamFolder = ResolveTeamDirectoryFolder(outputFilePath, channelId);
                    var localTeamDir = TeamDirectoryService.GetLocalCachePath(teamFolder);
                    if (!string.IsNullOrWhiteSpace(localTeamDir) && File.Exists(localTeamDir))
                        File.Copy(localTeamDir, Path.Combine(stagingDir, TeamDirectoryService.DirectoryFileName), true);
                }

                foreach (var rec in manifest.Issues)
                {
                    foreach (var imgEntry in rec.Images)
                    {
                        var src = Path.Combine(
                            _database.ImageStorageDirectory,
                            IssueDatabase.GetRelativeImagePath(rec.Issue.Id, imgEntry.Id)
                                .Replace('/', Path.DirectorySeparatorChar));
                        var dst = Path.Combine(stagingDir, imgEntry.ArchivePath.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(src, dst, true);
                    }

                    foreach (var attEntry in rec.Attachments)
                    {
                        var src = Path.Combine(
                            _database.ImageStorageDirectory,
                            IssueDatabase.GetRelativeAttachmentPath(
                                rec.Issue.Id,
                                attEntry.Id,
                                Path.GetExtension(attEntry.OriginalFileName))
                                .Replace('/', Path.DirectorySeparatorChar));
                        var dst = Path.Combine(stagingDir, attEntry.ArchivePath.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(src, dst, true);
                    }
                }

                var outDir = Path.GetDirectoryName(outputFilePath);
                if (!string.IsNullOrWhiteSpace(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                var tempZip = outputFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    ZipFile.CreateFromDirectory(stagingDir, tempZip, CompressionLevel.Optimal, false);
                    _database.EnsureWritable();
                    if (File.Exists(outputFilePath)) File.Replace(tempZip, outputFilePath, null);
                    else File.Move(tempZip, outputFilePath);
                }
                finally
                {
                    if (File.Exists(tempZip))
                    {
                        File.Delete(tempZip);
                    }
                }

                _database.RecordSyncLogEntry(new SyncHistoryEntry
                {
                    Direction = "Export",
                    PartnerOrFile = Path.GetFileName(outputFilePath),
                    PackageId = manifest.PackageId.ToString("D"),
                    OccurredAtUtc = DateTime.UtcNow,
                    WatermarkUtc = manifest.CreatedAtUtc,
                    ItemSummary = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} issue(s) · {1} deleted",
                        manifest.Issues.Count,
                        manifest.Tombstones.Count)
                });

                return manifest;
            }
            finally
            {
                TryDeleteDirectory(stagingDir);
            }
        }

        public SyncPackageAnalysis AnalyzePackage(
            string packageFilePath,
            string currentModelKey,
            string currentModelDisplayName,
            Guid? expectedChannelId = null,
            DateTime? lastChannelSyncUtc = null,
            bool isCloudChannel = false)
        {
            if (string.IsNullOrWhiteSpace(packageFilePath) || !File.Exists(packageFilePath))
            {
                throw new FileNotFoundException("The .bimsync package was not found.", packageFilePath);
            }

            var extractDir = Path.Combine(
                Path.GetTempPath(),
                "BIMIssueManagerSync_Imp_" + _database.Owner.DatabaseId.ToString("N") + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(extractDir);

            try
            {
                using var packageLock = File.OpenRead(packageFilePath);
                using var sha = System.Security.Cryptography.SHA256.Create();
                var digest = Convert.ToBase64String(sha.ComputeHash(packageLock));
                ExtractArchiveSafely(packageFilePath, extractDir);
                var manifestPath = Path.Combine(extractDir, ManifestFileName);
                if (!File.Exists(manifestPath))
                {
                    throw new InvalidDataException("The .bimsync package is missing sync-manifest.xml.");
                }

                var manifest = ReadManifestXml(manifestPath);
                _database.VerifySyncPackage(manifest.PackageId, digest, false);
                var currentHash = string.IsNullOrWhiteSpace(currentModelKey)
                    ? string.Empty
                    : IssueDatabase.GetModelKeyHash(currentModelKey);
                if (currentHash != _database.ModelKeyHash) throw new InvalidDataException("Wrong model for sync preview.");
                var exactHashMatch = manifest.DatabaseId == _database.Owner.DatabaseId.ToString("D") && manifest.ModelId == _database.Owner.ModelId.ToString("D") && currentHash == _database.ModelKeyHash
                    && string.Equals(manifest.ModelKeyHash, currentHash, StringComparison.OrdinalIgnoreCase);
                // isCloudChannel is set only by CloudSyncCoordinator for packages pulled from the
                // server-scoped feed of the bound building (R11). Manual Sync Hub imports never
                // set it, so the cross-model guards below still apply to them unchanged.
                var sameChannelPeer = isCloudChannel
                    ? CloudChannelIdentity.IsSameCloudChannel(manifest.ChannelId, expectedChannelId)
                    : expectedChannelId.HasValue
                        && expectedChannelId.Value != Guid.Empty
                        && manifest.ChannelId.HasValue
                        && manifest.ChannelId.Value == expectedChannelId.Value;

                var currentFileName = Path.GetFileName(currentModelKey ?? string.Empty);
                var sourceFileName = Path.GetFileName(manifest.SourceModelPath ?? string.Empty);
                var fileNameMatch = (!string.IsNullOrEmpty(currentFileName)
                        && string.Equals(currentFileName, sourceFileName, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(currentModelDisplayName)
                        && string.Equals(currentModelDisplayName, manifest.SourceModelName, StringComparison.OrdinalIgnoreCase));

                var nextIssueNum = _database.PeekNextIssueNumber();
                var localIssues = _database.GetAll().ToDictionary(i => i.Id);
                var localDeletedIds = new HashSet<Guid>(_database.GetDeletedIssueTombstones().Select(t => t.IssueId));
                var localUsedNumbers = new HashSet<long>(localIssues.Values.Select(i => i.IssueNumber).Where(n => n > 0));
                var hiddenIssues = sameChannelPeer && !isCloudChannel
                    ? _database.GetSyncedHiddenIssues(expectedChannelId.Value)
                    : new Dictionary<Guid, DateTime>();
                var localCustomFieldsById = _database.GetCustomFieldDefinitions(false).ToDictionary(f => f.Id);

                var remoteCfNames = manifest.CustomFields.ToDictionary(f => f.Id, f => f.Name);
                var analysis = new SyncPackageAnalysis
                {
                    PackageFilePath = packageFilePath,
                    ContentDigest = digest,
                    ExtractedDirectory = extractDir,
                    Manifest = manifest,
                    IsExactModelHashMatch = exactHashMatch,
                    IsFileNameMatch = fileNameMatch,
                    IsSameChannelPeer = sameChannelPeer,
                    IsCloudChannelPeer = sameChannelPeer && isCloudChannel,
                    NextSequentialDisplayId = Issue.FormatDisplayId(nextIssueNum)
                };

                var seenIds = new HashSet<Guid>();
                var commentIds = new HashSet<Guid>();
                var imageIds = new HashSet<Guid>();
                var attachmentIds = new HashSet<Guid>();
                foreach (var rec in manifest.Issues)
                {
                    if (rec?.Issue == null || !seenIds.Add(rec.Issue.Id))
                        throw new InvalidDataException("Missing or duplicate sync issue identity.");

                    if (rec.Comments.Any(c => !commentIds.Add(c.Id)) || rec.Images.Any(i => !imageIds.Add(i.Id)) ||
                        rec.Attachments.Any(a => !attachmentIds.Add(a.Id)))
                        throw new InvalidDataException("Duplicate sync comment or media identity.");
                    foreach (var path in rec.Images.Select(i => i.ArchivePath).Concat(rec.Attachments.Select(a => a.ArchivePath)))
                    {
                        var extracted = SafeResolveExtractedPath(extractDir, path);
                        if (extracted == null || !File.Exists(extracted)) throw new InvalidDataException("Invalid or missing sync media.");
                        analysis.FileDigests.Add(path, ContentIdentity.DigestFile(extracted));
                    }
                    VerifyRecordMedia(extractDir, rec);
                    if (_database.HistoryExists(rec.Issue.Id, LocalResolutionReceipt(manifest.PackageId, rec.Issue.Id)))
                        continue;
                    if (hiddenIssues.TryGetValue(rec.Issue.Id, out var hiddenUtc) && hiddenUtc >= rec.Issue.UpdatedAtUtc)
                        continue;
                    if (!localIssues.TryGetValue(rec.Issue.Id, out var local))
                    {
                        if (localDeletedIds.Contains(rec.Issue.Id))
                        {
                            // This issue GUID was already deleted locally (tombstoned). Skip it
                            // so older un-archived .bimsync packages neither resurrect it nor fail
                            // auto-sync with "Issue was deleted. Reopen sync preview.".
                            analysis.Items.Add(new SyncAnalysisItem
                            {
                                Kind = SyncItemActionKind.Unchanged,
                                Decision = SyncResolutionDecision.Skip,
                                Included = false,
                                IncomingRecord = rec,
                                PlannedAssignedDisplayId = rec.Issue.DisplayId
                            });
                            continue;
                        }

                        long assignedNumber;
                        if (sameChannelPeer && rec.Issue.IssueNumber > 0 && localUsedNumbers.Add(rec.Issue.IssueNumber))
                        {
                            assignedNumber = rec.Issue.IssueNumber;
                        }
                        else
                        {
                            while (localUsedNumbers.Contains(nextIssueNum))
                            {
                                nextIssueNum++;
                            }
                            assignedNumber = nextIssueNum++;
                            localUsedNumbers.Add(assignedNumber);
                        }

                        var assignedId = Issue.FormatDisplayId(assignedNumber);
                        analysis.Items.Add(new SyncAnalysisItem
                        {
                            Kind = SyncItemActionKind.NewIssue,
                            Decision = SyncResolutionDecision.ApplyIncoming,
                            Included = true,
                            IncomingRecord = rec,
                            PlannedAssignedDisplayId = assignedId,
                            NewCommentsCount = rec.Comments.Count,
                            NewImagesCount = rec.Images.Count,
                            NewAttachmentsCount = rec.Attachments.Count
                        });
                        continue;
                    }

                    var localComments = _database.GetComments(local.Id).ToDictionary(c => c.Id);
                    if (rec.Comments.Any(c => localComments.TryGetValue(c.Id, out var prior) && (c.Author != prior.Author || c.Body != prior.Body)))
                        throw new InvalidDataException("Sync comment identity conflict for " + local.Id);
                    var localCommentIds = new HashSet<Guid>(localComments.Keys);
                    var localImages = _database.GetIssueImages(local.Id).ToDictionary(img => img.Id);
                    var localAttIds = new HashSet<Guid>(_database.GetIssueAttachments(local.Id).Select(a => a.Id));
                    var localHistory = _database.GetHistory(local.Id);
                    var retiredImages = GetRetiredMediaIds(localHistory, images: true);
                    var retiredAttachments = GetRetiredMediaIds(localHistory, images: false);

                    var newComments = rec.Comments.Count(c => !localCommentIds.Contains(c.Id));
                    var newImgs = rec.Images.Count(img => !localImages.ContainsKey(img.Id) && !retiredImages.Contains(img.Id));
                    var newAtts = rec.Attachments.Count(a => !localAttIds.Contains(a.Id) && !retiredAttachments.Contains(a.Id));
                    var hasMediaEdits = rec.DeletedImageIds.Any(id => !retiredImages.Contains(id) || localImages.ContainsKey(id)) ||
                        rec.DeletedAttachmentIds.Any(id => !retiredAttachments.Contains(id) || localAttIds.Contains(id)) ||
                        (rec.Issue.UpdatedAtUtc >= local.UpdatedAtUtc && rec.Images.Any(img =>
                            localImages.TryGetValue(img.Id, out var existing) &&
                            ((img.DisplayOrder.HasValue && existing.DisplayOrder != img.DisplayOrder.Value) ||
                             (img.ImageRole != null && !string.Equals(
                                 IssueImageRoleHelper.ToStorageString(existing.ImageRole),
                                 IssueImageRoleHelper.NormalizeStorageString(img.ImageRole),
                                 StringComparison.Ordinal)))));
                    var diffs = BuildFieldDiffs(local, rec, localCustomFieldsById, remoteCfNames);
                    if (sameChannelPeer && HasRenumberedIssue(rec) && local.IssueNumber != rec.Issue.IssueNumber &&
                        rec.Issue.UpdatedAtUtc >= local.UpdatedAtUtc)
                        diffs.Add(new SyncFieldDiff("Issue number", local.DisplayId, rec.Issue.DisplayId));
                    var hasMetadataDiff = diffs.Any(d => d.IsDifferent);

                    if (!hasMetadataDiff && !hasMediaEdits && newComments == 0 && newImgs == 0 && newAtts == 0)
                    {
                        analysis.Items.Add(new SyncAnalysisItem
                        {
                            Kind = SyncItemActionKind.Unchanged,
                            Decision = SyncResolutionDecision.Skip,
                            Included = false,
                            IncomingRecord = rec,
                            LocalIssue = local,
                            PlannedAssignedDisplayId = local.DisplayId
                        });
                        continue;
                    }

                    if (!hasMetadataDiff)
                    {
                        analysis.Items.Add(new SyncAnalysisItem
                        {
                            Kind = SyncItemActionKind.FastForwardUpdate,
                            Decision = SyncResolutionDecision.MergeCommentsOnly,
                            Included = true,
                            IncomingRecord = rec,
                            LocalIssue = local,
                            PlannedAssignedDisplayId = local.DisplayId,
                            NewCommentsCount = newComments,
                            NewImagesCount = newImgs,
                            NewAttachmentsCount = newAtts,
                            FieldDiffs = diffs
                        });
                        continue;
                    }

                    var localUntouchedSinceSenderBase = manifest.SinceUtc.HasValue
                        ? local.UpdatedAtUtc <= manifest.SinceUtc.Value
                        : (!lastChannelSyncUtc.HasValue || local.UpdatedAtUtc <= lastChannelSyncUtc.Value);
                    if (sameChannelPeer && rec.Issue.UpdatedAtUtc > local.UpdatedAtUtc &&
                        (localUntouchedSinceSenderBase || ResolutionReviewedLocalVersion(rec, local)))
                    {
                        analysis.Items.Add(new SyncAnalysisItem
                        {
                            Kind = SyncItemActionKind.FastForwardUpdate,
                            Decision = SyncResolutionDecision.ApplyIncoming,
                            Included = true,
                            IncomingRecord = rec,
                            LocalIssue = local,
                            PlannedAssignedDisplayId = local.DisplayId,
                            NewCommentsCount = newComments,
                            NewImagesCount = newImgs,
                            NewAttachmentsCount = newAtts,
                            FieldDiffs = diffs
                        });
                        continue;
                    }

                    analysis.Items.Add(new SyncAnalysisItem
                    {
                        Kind = SyncItemActionKind.Conflict,
                        Decision = SyncResolutionDecision.KeepLocal,
                        Included = false,
                        IncomingRecord = rec,
                        LocalIssue = local,
                        PlannedAssignedDisplayId = local.DisplayId,
                        NewCommentsCount = newComments,
                        NewImagesCount = newImgs,
                        NewAttachmentsCount = newAtts,
                        FieldDiffs = diffs
                    });
                }

                if (manifest.Tombstones != null)
                {
                    foreach (var tomb in manifest.Tombstones)
                    {
                        if (tomb == null || tomb.IssueId == Guid.Empty || !seenIds.Add(tomb.IssueId))
                        {
                            throw new InvalidDataException("Conflicting tombstone identity.");
                        }

                        if (localDeletedIds.Contains(tomb.IssueId) ||
                            _database.HistoryExists(tomb.IssueId, LocalResolutionReceipt(manifest.PackageId, tomb.IssueId)))
                            continue;
                        if (localIssues.TryGetValue(tomb.IssueId, out var localVictim) || sameChannelPeer || exactHashMatch)
                        {
                            // The Cloud projection treats an accepted building tombstone as final.
                            // Other import paths retain their existing timestamp protection.
                            var safePeerDelete = analysis.IsCloudChannelPeer || ((sameChannelPeer || exactHashMatch) &&
                                (localVictim == null || localVictim.UpdatedAtUtc <= tomb.DeletedAtUtc));
                            analysis.Items.Add(new SyncAnalysisItem
                            {
                                Kind = SyncItemActionKind.DeletedTombstone,
                                Decision = safePeerDelete ? SyncResolutionDecision.DeleteLocal : SyncResolutionDecision.Skip,
                                Included = safePeerDelete,
                                LocalIssue = localVictim,
                                Tombstone = tomb,
                                PlannedAssignedDisplayId = localVictim?.DisplayId ?? tomb.DisplayId
                            });
                        }
                    }
                }

                return analysis;
            }
            catch
            {
                TryDeleteDirectory(extractDir);
                throw;
            }
        }

        public ChannelPackageApplyResult TryAutoApplyChannelPackage(
            string packageFilePath,
            string currentModelKey,
            string currentModelDisplayName,
            Guid expectedChannelId,
            DateTime? lastChannelSyncUtc)
        {
            var analysis = AnalyzePackage(
                packageFilePath,
                currentModelKey,
                currentModelDisplayName,
                expectedChannelId,
                lastChannelSyncUtc);
            try
            {
                var result = new ChannelPackageApplyResult
                {
                    PackageId = analysis.Manifest.PackageId
                };

                if (!analysis.IsSameChannelPeer)
                {
                    result.Status = ChannelPackageApplyStatus.WrongChannel;
                    return result;
                }

                if (string.Equals(analysis.Manifest.DatabaseId, _database.Owner.DatabaseId.ToString("D"), StringComparison.OrdinalIgnoreCase))
                {
                    result.Status = ChannelPackageApplyStatus.SkippedOwnPackage;
                    return result;
                }

                var conflictCount = analysis.Items.Count(item =>
                    item.Kind == SyncItemActionKind.Conflict
                    || (item.Kind == SyncItemActionKind.DeletedTombstone && !item.Included));
                var actionableCount = analysis.Items.Count(item =>
                    item.Included && item.Decision != SyncResolutionDecision.Skip);

                if (_database.TryGetSyncPackageDigest(analysis.Manifest.PackageId, out var existingDigest)
                    && string.Equals(existingDigest, analysis.ContentDigest, StringComparison.Ordinal)
                    && (_database.HasCompletedSyncImport(analysis.Manifest.PackageId)
                        || (actionableCount == 0 && conflictCount == 0)))
                {
                    result.Status = ChannelPackageApplyStatus.AlreadyApplied;
                    return result;
                }

                if (conflictCount > 0)
                {
                    if (actionableCount > 0)
                    {
                        result.MergeResult = ApplyMerge(analysis, isPartialAutoApply: true);
                    }

                    result.Status = ChannelPackageApplyStatus.ConflictDeferred;
                    result.ConflictCount = conflictCount;
                    return result;
                }

                result.MergeResult = ApplyMerge(analysis);
                result.Status = ChannelPackageApplyStatus.Applied;
                return result;
            }
            finally
            {
                CleanupAnalysis(analysis);
            }
        }

        public SyncMergeResult ApplyMerge(SyncPackageAnalysis analysis) => ApplyMerge(analysis, false);

        private static Guid LocalResolutionReceipt(Guid packageId, Guid issueId) =>
            ContentIdentity.Id("sync-keep-local", packageId.ToString("D"), issueId.ToString("D"));

        internal SyncMergeResult ApplyMerge(SyncPackageAnalysis analysis, bool isPartialAutoApply)
        {
            using var suppressMutations = _database.SuppressLocalMutationNotifications();
            using var operation = _database.BeginWrite();
            if (analysis == null)
            {
                throw new ArgumentNullException(nameof(analysis));
            }

            var result = new SyncMergeResult();
            try { return ApplySelection(analysis, result, isPartialAutoApply); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Data.Common.DbException || e is InvalidOperationException || (analysis.HasPendingWrites && e is InvalidDataException))
            {
                throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                    "Sync stopped. Confirmed this attempt: {0} created, {1} updated, {2} deleted, {3} comments, {4} images, {5} attachments. Reopen the preview to reconcile the interrupted step. {6}",
                    result.AddedCount, result.UpdatedCount, result.DeletedCount, result.CommentsAppended,
                    result.ImagesAdded, result.AttachmentsAdded, e.Message), e);
            }
        }

        private SyncMergeResult ApplySelection(SyncPackageAnalysis analysis, SyncMergeResult result, bool isPartialAutoApply = false)
        {
            if (analysis.Manifest == null || analysis.Manifest.PackageId == Guid.Empty)
                throw new InvalidDataException("Missing package identity.");
            bool foreign = !analysis.IsSameChannelPeer && (
                analysis.Manifest.DatabaseId != _database.Owner.DatabaseId.ToString("D") ||
                analysis.Manifest.ModelId != _database.Owner.ModelId.ToString("D") ||
                analysis.Manifest.ModelKeyHash != _database.ModelKeyHash);
            if (foreign && !analysis.CrossModelApproved) throw new InvalidDataException("Cross-model import requires confirmation.");
            var retry = _database.VerifySyncPackage(analysis.Manifest.PackageId, analysis.ContentDigest, false);
            var selected = analysis.Items.Where(x => x.Included && x.Decision != SyncResolutionDecision.Skip).ToList();
            if (foreign && selected.Any(i => i.Kind != SyncItemActionKind.NewIssue && (i.Tombstone != null || !retry ||
                !_database.HistoryExists(i.IssueId, ImportIdentity.For(analysis.Manifest.PackageId.ToString("D"), i.IssueId.ToString("D"))))))
                throw new InvalidDataException("Cross-model merge can import new issues only. Exclude colliding issues and tombstones.");
            if (selected.Count == 0)
            {
                _database.VerifySyncPackage(analysis.Manifest.PackageId, analysis.ContentDigest, true);
                ApplyHiddenIssues(analysis, result);
                TryMergeBundledTeamDirectory(analysis);
                return result;
            }
            var package = analysis.Manifest.PackageId.ToString("D");
            var selectionId = ImportIdentity.For(package, string.Join("|", selected.Select(x =>
                x.IssueId.ToString("D") + ":" + x.Decision).OrderBy(x => x, StringComparer.Ordinal)));
            analysis.ScratchReceipt = _database.Owner.DatabaseId + "/" + selectionId + "/" + analysis.ContentDigest;
            if (_database.HasSyncReceipt(selectionId))
            {
                analysis.HasPendingWrites = false;
                analysis.CompletedSelection = true;
                return result;
            }
            var current = _database.GetAll().ToDictionary(i => i.Id);
            var deleted = new HashSet<Guid>(_database.GetDeletedIssueTombstones().Select(t => t.IssueId));
            foreach (var item in selected)
            {
                if (_database.HistoryExists(item.IssueId, ImportIdentity.For(package, item.IssueId.ToString("D")))) continue;
                if (!current.TryGetValue(item.IssueId, out var row))
                {
                    if (item.Tombstone != null && deleted.Contains(item.IssueId)) continue;
                    if (deleted.Contains(item.IssueId) || item.LocalIssue != null)
                        throw new InvalidDataException("Issue was deleted. Reopen sync preview.");
                }
                else if (item.LocalIssue == null || row.UpdatedAtUtc != item.LocalIssue.UpdatedAtUtc)
                    throw new InvalidDataException("Issue changed. Reopen sync preview.");
            }
            foreach (var item in selected.Where(x => x.IncomingRecord != null))
            {
                var rec = item.IncomingRecord;
                VerifyRecordMedia(analysis.ExtractedDirectory, rec);
                foreach (var path in rec.Images.Select(x => x.ArchivePath).Concat(rec.Attachments.Select(x => x.ArchivePath)))
                    if (!analysis.FileDigests.TryGetValue(path, out var digest) ||
                        ContentIdentity.DigestFile(SafeResolveExtractedPath(analysis.ExtractedDirectory, path)) != digest)
                        throw new InvalidDataException("Extracted sync content changed for " + rec.Issue.Id);
                foreach (var att in rec.Attachments)
                    if (Path.GetFileName(att.OriginalFileName) != att.OriginalFileName ||
                        att.FileSizeBytes < 0 || att.FileSizeBytes > IssueAttachmentService.MaxAttachmentSizeBytes ||
                        !IssueAttachmentService.IsExtensionAllowed(att.OriginalFileName) ||
                        new FileInfo(SafeResolveExtractedPath(analysis.ExtractedDirectory, att.ArchivePath)).Length != att.FileSizeBytes)
                        throw new InvalidDataException("Invalid sync attachment for " + rec.Issue.Id);
            }
            _database.VerifySyncPackage(analysis.Manifest.PackageId, analysis.ContentDigest, true);
            ApplyHiddenIssues(analysis, result);
            File.WriteAllText(Path.Combine(analysis.ExtractedDirectory, PendingFile), analysis.ScratchReceipt);
            analysis.HasPendingWrites = true;
            var cfIdMap = SyncCustomFieldDefinitions(analysis.Manifest.CustomFields);

            // Process tombstoned deletes BEFORE inserting recreated issues so that deleting
            // and recreating an issue from the same Clash/Viewpoint in one sync package does
            // not collide with UX_Issues_Source or UX_Issues_ViewpointReference.
            foreach (var item in selected)
            {
                if (item.Kind == SyncItemActionKind.DeletedTombstone
                    && item.Decision == SyncResolutionDecision.DeleteLocal)
                {
                    _imageService.ApplySyncTombstone(item.Tombstone, item.LocalIssue);
                    if (item.LocalIssue != null)
                        result.DeletedCount++;
                }
            }

            foreach (var item in analysis.Items)
            {
                if (!item.Included || item.Decision == SyncResolutionDecision.Skip)
                {
                    continue;
                }

                if (item.Decision == SyncResolutionDecision.KeepLocal && item.LocalIssue != null)
                {
                    var localReceipt = LocalResolutionReceipt(analysis.Manifest.PackageId, item.IssueId);
                    if (!_database.HistoryExists(item.IssueId, localReceipt))
                    {
                        _database.RecordLocalSyncResolution(item.IssueId, localReceipt, analysis.Manifest.DatabaseId,
                            item.IncomingRecord?.Issue.UpdatedAtUtc ?? item.Tombstone.DeletedAtUtc);
                        result.LocalResolutions++;
                    }
                    continue;
                }

                if (item.Kind == SyncItemActionKind.DeletedTombstone)
                {
                    continue;
                }

                if (item.IncomingRecord == null)
                {
                    continue;
                }

                var rec = item.IncomingRecord;
                var receipt = ImportIdentity.For(package, rec.Issue.Id.ToString("D"));
                if (_database.HistoryExists(rec.Issue.Id, receipt))
                {
                    AppendMediaAndComments(rec, analysis.ExtractedDirectory, result, applyMediaChanges: true,
                        applyImageOrder: item.LocalIssue == null || rec.Issue.UpdatedAtUtc >= item.LocalIssue.UpdatedAtUtc);
                    continue;
                }
                var remappedCfValues = RemapCustomFieldValues(rec.Issue.CustomFieldValues, cfIdMap);

                if (item.Kind == SyncItemActionKind.NewIssue)
                {
                    var remoteCreatedBy = !string.IsNullOrWhiteSpace(rec.Issue.CreatedBy)
                        ? rec.Issue.CreatedBy
                        : analysis.Manifest.CreatedBy;
                    var remoteUpdatedBy = !string.IsNullOrWhiteSpace(rec.Issue.UpdatedBy)
                        ? rec.Issue.UpdatedBy
                        : remoteCreatedBy;
                    var remoteClosedBy = rec.Issue.Status == IssueStatus.Closed
                        ? (!string.IsNullOrWhiteSpace(rec.Issue.ClosedBy) ? rec.Issue.ClosedBy : remoteUpdatedBy)
                        : string.Empty;
                    DateTime? remoteClosedAtUtc = rec.Issue.Status == IssueStatus.Closed
                        ? (rec.Issue.ClosedAtUtc ?? rec.Issue.UpdatedAtUtc)
                        : (DateTime?)null;

                    var newIssue = new Issue(
                        rec.Issue.Id,
                        rec.Issue.Title,
                        rec.Issue.Description,
                        rec.Issue.Status,
                        rec.Issue.Priority,
                        rec.Issue.Assignee,
                        rec.Issue.CreatedAtUtc,
                        rec.Issue.UpdatedAtUtc,
                        foreign ? IssueSourceType.Manual : rec.Issue.SourceType,
                        foreign ? null : rec.Issue.SourceReference,
                        foreign ? null : rec.Issue.ViewpointReference,
                        rec.Issue.DueDate,
                        rec.Issue.Level,
                        rec.Issue.Location,
                        0, // Auto-assign next sequential IssueNumber on target database
                        rec.Issue.RootCause,
                        rec.Issue.PinX,
                        rec.Issue.PinY,
                        rec.Issue.PinZ,
                        rec.Issue.IssueType,
                        rec.Issue.IssueSubtype,
                        rec.Issue.StartDate,
                        rec.Issue.IsPublished,
                        rec.Issue.Watchers,
                        remappedCfValues,
                        rec.Issue.CoordinateMode,
                        rec.Issue.PinMetersX,
                        rec.Issue.PinMetersY,
                        rec.Issue.PinMetersZ,
                        rec.Issue.CameraPose,
                        rec.Issue.ElementRefs,
                        remoteCreatedBy,
                        remoteUpdatedBy,
                        remoteClosedBy,
                        remoteClosedAtUtc);

                    var preferredIssueNumber = analysis.IsSameChannelPeer && rec.Issue.IssueNumber > 0
                        ? rec.Issue.IssueNumber
                        : (long?)null;
                    _database.AddFromSync(
                        newIssue,
                        item.RemoteDisplayId,
                        receipt,
                        preferredIssueNumber,
                        remoteCreatedBy,
                        allowDeletedSourceReuse: !foreign);
                    result.AddedCount++;
                    var assignedId = !string.IsNullOrWhiteSpace(item.PlannedAssignedDisplayId)
                        ? item.PlannedAssignedDisplayId
                        : (!string.IsNullOrWhiteSpace(item.RemoteDisplayId) ? item.RemoteDisplayId : newIssue.DisplayId);
                    AddActorHighlight(result, FormatCreatedHighlight(remoteCreatedBy, assignedId));
                    AppendMediaAndComments(rec, analysis.ExtractedDirectory, result, assignedId, true, true);
                }
                else if (item.LocalIssue != null)
                {
                    if (item.Decision == SyncResolutionDecision.ApplyIncoming)
                    {
                        var local = item.LocalIssue;
                        var updatedAtUtc = analysis.IsSameChannelPeer && item.Kind == SyncItemActionKind.FastForwardUpdate
                            ? (rec.Issue.UpdatedAtUtc > local.UpdatedAtUtc ? rec.Issue.UpdatedAtUtc : local.UpdatedAtUtc)
                            : DateTime.UtcNow;

                        var mergedCoordMode = (rec.HasCanonicalPin || rec.HasCamera)
                            ? rec.Issue.CoordinateMode
                            : local.CoordinateMode;

                        var mergedCreatedBy = !string.IsNullOrWhiteSpace(local.CreatedBy)
                            ? local.CreatedBy
                            : (!string.IsNullOrWhiteSpace(rec.Issue.CreatedBy) ? rec.Issue.CreatedBy : analysis.Manifest.CreatedBy);
                        var mergedUpdatedBy = !string.IsNullOrWhiteSpace(rec.Issue.UpdatedBy)
                            ? rec.Issue.UpdatedBy
                            : (!string.IsNullOrWhiteSpace(analysis.Manifest.CreatedBy) ? analysis.Manifest.CreatedBy : local.UpdatedBy);
                        var incomingClosedBy = rec.HasClosedMetadata ? rec.Issue.ClosedBy : null;
                        var incomingClosedAtUtc = rec.HasClosedMetadata ? rec.Issue.ClosedAtUtc : null;
                        var mergedClosedBy = rec.Issue.Status == IssueStatus.Closed
                            ? (!string.IsNullOrWhiteSpace(incomingClosedBy)
                                ? incomingClosedBy
                                : (local.Status == IssueStatus.Closed && !string.IsNullOrWhiteSpace(local.ClosedBy)
                                    ? local.ClosedBy
                                    : mergedUpdatedBy))
                            : string.Empty;
                        DateTime? mergedClosedAtUtc = rec.Issue.Status == IssueStatus.Closed
                            ? (incomingClosedAtUtc ?? (local.Status == IssueStatus.Closed ? local.ClosedAtUtc : null) ?? updatedAtUtc)
                            : (DateTime?)null;

                        var updated = new Issue(
                            local.Id,
                            rec.Issue.Title,
                            rec.Issue.Description,
                            rec.Issue.Status,
                            rec.Issue.Priority,
                            rec.Issue.Assignee,
                            local.CreatedAtUtc,
                            updatedAtUtc,
                            local.SourceType,
                            !string.IsNullOrWhiteSpace(rec.Issue.SourceReference) ? rec.Issue.SourceReference : local.SourceReference,
                            rec.HasViewpoint ? rec.Issue.ViewpointReference : local.ViewpointReference,
                            rec.HasDueDate ? rec.Issue.DueDate : local.DueDate,
                            rec.HasLevel ? rec.Issue.Level : local.Level,
                            rec.HasLocation ? rec.Issue.Location : local.Location,
                            local.IssueNumber,
                            rec.HasRootCause ? rec.Issue.RootCause : local.RootCause,
                            rec.HasRawPin ? rec.Issue.PinX : local.PinX,
                            rec.HasRawPin ? rec.Issue.PinY : local.PinY,
                            rec.HasRawPin ? rec.Issue.PinZ : local.PinZ,
                            rec.HasIssueType ? rec.Issue.IssueType : local.IssueType,
                            rec.HasIssueSubtype ? rec.Issue.IssueSubtype : local.IssueSubtype,
                            rec.HasStartDate ? rec.Issue.StartDate : local.StartDate,
                            rec.HasIsPublished ? rec.Issue.IsPublished : local.IsPublished,
                            rec.HasWatchers ? rec.Issue.Watchers : local.Watchers,
                            rec.HasCustomFieldValues ? remappedCfValues : local.CustomFieldValues.ToDictionary(kv => kv.Key, kv => kv.Value),
                            mergedCoordMode,
                            rec.HasCanonicalPin ? rec.Issue.PinMetersX : local.PinMetersX,
                            rec.HasCanonicalPin ? rec.Issue.PinMetersY : local.PinMetersY,
                            rec.HasCanonicalPin ? rec.Issue.PinMetersZ : local.PinMetersZ,
                            rec.HasCamera ? rec.Issue.CameraPose : local.CameraPose,
                            rec.HasElementRefs ? rec.Issue.ElementRefs : local.ElementRefs,
                            mergedCreatedBy,
                            mergedUpdatedBy,
                            mergedClosedBy,
                            mergedClosedAtUtc);
                        _database.Update(updated, receipt, mergedUpdatedBy);
                        result.UpdatedCount++;
                        if (local.Status != updated.Status)
                        {
                            AddActorHighlight(
                                result,
                                FormatStatusHighlight(mergedUpdatedBy, local.DisplayId, updated.Status));
                        }
                    }

                    var applyMedia = item.Decision == SyncResolutionDecision.ApplyIncoming || item.Kind == SyncItemActionKind.FastForwardUpdate;
                    AppendMediaAndComments(rec, analysis.ExtractedDirectory, result, item.LocalIssue.DisplayId, applyMedia,
                        applyMedia && (item.Decision == SyncResolutionDecision.ApplyIncoming || rec.Issue.UpdatedAtUtc >= item.LocalIssue.UpdatedAtUtc));
                }
            }

            if (analysis.IsSameChannelPeer)
            {
                var numbers = selected.Where(item => item.LocalIssue != null && item.IncomingRecord != null &&
                        item.Decision == SyncResolutionDecision.ApplyIncoming && HasRenumberedIssue(item.IncomingRecord))
                    .ToDictionary(item => item.IssueId, item => item.IncomingRecord.Issue.IssueNumber);
                if (numbers.Count > 0)
                    _database.ApplyIssueNumbersFromSync(numbers);
            }

            _database.RecordSyncLogEntry(new SyncHistoryEntry
            {
                Id = selectionId,
                Direction = "Import",
                PartnerOrFile = string.IsNullOrWhiteSpace(analysis.Manifest.CreatedBy)
                    ? Path.GetFileName(analysis.PackageFilePath)
                    : analysis.Manifest.CreatedBy + " · " + Path.GetFileName(analysis.PackageFilePath),
                PackageId = isPartialAutoApply || analysis.Items.Any(item =>
                    (item.Kind == SyncItemActionKind.Conflict || item.Kind == SyncItemActionKind.DeletedTombstone) &&
                    (!item.Included || item.Decision == SyncResolutionDecision.Skip))
                    ? analysis.Manifest.PackageId.ToString("D") + ":partial"
                    : analysis.Manifest.PackageId.ToString("D"),
                OccurredAtUtc = DateTime.UtcNow,
                WatermarkUtc = analysis.Manifest.CreatedAtUtc,
                ItemSummary = string.Format(
                    CultureInfo.InvariantCulture,
                    "+{0} new · {1} merged · {2} deleted",
                    result.AddedCount,
                    result.UpdatedCount,
                    result.DeletedCount)
            });

            TryMergeBundledTeamDirectory(analysis);

            analysis.HasPendingWrites = false;
            analysis.CompletedSelection = true;
            return result;
        }

        private string ResolveTeamDirectoryFolder(string packagePath, Guid? channelId)
        {
            var binding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
            if (binding != null && (!channelId.HasValue || channelId == binding.ChannelId))
                return binding.FolderPath;
            if (!channelId.HasValue || string.IsNullOrWhiteSpace(packagePath))
                return null;

            var packageDirectory = Path.GetDirectoryName(Path.GetFullPath(packagePath));
            var name = Path.GetFileName(packageDirectory);
            return string.Equals(name, OneDriveSyncChannelStore.PackagesDirectoryName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, OneDriveSyncChannelStore.SnapshotsDirectoryName, StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(packageDirectory) : null;
        }

        private void ApplyHiddenIssues(SyncPackageAnalysis analysis, SyncMergeResult result)
        {
            if (!analysis.IsSameChannelPeer || analysis.IsCloudChannelPeer || !analysis.Manifest.ChannelId.HasValue)
                return;
            foreach (var pair in analysis.Manifest.HiddenIssues)
            {
                if (_database.HideIssueFromSync(analysis.Manifest.ChannelId.Value, pair.Key, pair.Value))
                    result.UpdatedCount++;
            }
        }

        private void TryMergeBundledTeamDirectory(SyncPackageAnalysis analysis)
        {
            if (analysis == null || analysis.IsCloudChannelPeer || string.IsNullOrWhiteSpace(analysis.ExtractedDirectory))
            {
                return;
            }

            var bundledTeamDir = Path.Combine(analysis.ExtractedDirectory, TeamDirectoryService.DirectoryFileName);
            if (File.Exists(bundledTeamDir))
            {
                try
                {
                    var binding = Loc.GetCurrentSettings().FindOneDriveBinding(_database.Owner.DatabaseId, _database.ModelKeyHash);
                    if (binding != null && !analysis.IsExactModelHashMatch && analysis.Manifest.ChannelId != binding.ChannelId)
                        return;
                    TeamDirectoryService.TryMergeFromFile(bundledTeamDir, persistLocal: true,
                        explicitSyncFolder: ResolveTeamDirectoryFolder(analysis.PackageFilePath, analysis.Manifest.ChannelId));
                }
                catch
                {
                }
            }
        }

        public static void CleanupAnalysis(SyncPackageAnalysis analysis)
        {
            if (analysis == null || analysis.HasPendingWrites || string.IsNullOrWhiteSpace(analysis.ExtractedDirectory)) return;
            TryDeleteDirectory(analysis.ExtractedDirectory);
            if (!analysis.CompletedSelection || analysis.ScratchReceipt == null) return;
            var database = Guid.Parse(analysis.ScratchReceipt.Split('/')[0]);
            var prefix = "BIMIssueManagerSync_Imp_" + database.ToString("N") + "_";
            foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), prefix + "*"))
            {
                var suffix = Path.GetFileName(dir).Substring(prefix.Length);
                if (!Guid.TryParseExact(suffix, "N", out _)) continue;
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                    var marker = new FileInfo(Path.Combine(dir, PendingFile));
                    if (marker.Exists && (marker.Attributes & FileAttributes.ReparsePoint) == 0 && marker.Length < 256 &&
                        File.ReadAllText(marker.FullName) == analysis.ScratchReceipt) TryDeleteDirectory(dir);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private void AppendMediaAndComments(
            SyncIssueRecord rec,
            string extractedDirectory,
            SyncMergeResult result,
            string displayId = null,
            bool applyMediaChanges = false,
            bool applyImageOrder = false)
        {
            var localHistory = _database.GetHistory(rec.Issue.Id);
            var retiredImages = GetRetiredMediaIds(localHistory, images: true);
            var retiredAttachments = GetRetiredMediaIds(localHistory, images: false);
            if (applyMediaChanges && (rec.DeletedImageIds.Count > 0 || rec.DeletedAttachmentIds.Count > 0))
            {
                var files = _database.GetIssueImages(rec.Issue.Id).Where(i => rec.DeletedImageIds.Contains(i.Id)).Select(_imageService.GetImagePath)
                    .Concat(_database.GetIssueAttachments(rec.Issue.Id).Where(a => rec.DeletedAttachmentIds.Contains(a.Id)).Select(_attachmentService.GetAttachmentPath));
                MediaJournal.Remove(_database, files.ToArray(), () => _database.ApplyMediaDeletionsFromSync(rec.Issue.Id,
                    rec.DeletedImageIds, rec.DeletedAttachmentIds, rec.Issue.UpdatedBy, rec.Issue.UpdatedAtUtc));
                retiredImages.UnionWith(rec.DeletedImageIds);
                retiredAttachments.UnionWith(rec.DeletedAttachmentIds);
            }

            if (applyMediaChanges && rec.History != null && rec.History.Count > 0)
            {
                _database.ImportHistoryFromSync(rec.Issue.Id, rec.History);
            }

            string latestCommentAuthor = null;
            foreach (var cmt in rec.Comments)
            {
                if (_database.ImportCommentFromSync(cmt))
                {
                    result.CommentsAppended++;
                    if (!string.IsNullOrWhiteSpace(cmt.Author))
                    {
                        latestCommentAuthor = cmt.Author;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(latestCommentAuthor))
            {
                var targetDisplayId = !string.IsNullOrWhiteSpace(displayId) ? displayId : rec.Issue?.DisplayId;
                AddActorHighlight(result, FormatCommentHighlight(latestCommentAuthor, targetDisplayId));
            }

            foreach (var imgEntry in rec.Images.Where(img => !retiredImages.Contains(img.Id)))
            {
                var src = SafeResolveExtractedPath(extractedDirectory, imgEntry.ArchivePath);
                if (string.IsNullOrEmpty(src) || !File.Exists(src))
                    throw new IOException("Required sync media disappeared during import.");

                var dst = Path.Combine(
                    _database.ImageStorageDirectory,
                    IssueDatabase.GetRelativeImagePath(rec.Issue.Id, imgEntry.Id)
                        .Replace('/', Path.DirectorySeparatorChar));
                if (ImportFile(src, dst, () => _database.ImportImageFromSync(rec.Issue.Id, imgEntry.Id, imgEntry.CreatedAtUtc,
                        applyImageOrder ? imgEntry.DisplayOrder : null, imgEntry.ImageRole),
                    () => _database.GetIssueImages(rec.Issue.Id).Any(image => image.Id == imgEntry.Id)))
                {
                    result.ImagesAdded++;
                }
            }

            foreach (var attEntry in rec.Attachments.Where(att => !retiredAttachments.Contains(att.Id)))
            {
                if (!IssueAttachmentService.IsExtensionAllowed(attEntry.OriginalFileName))
                {
                    continue;
                }

                var src = SafeResolveExtractedPath(extractedDirectory, attEntry.ArchivePath);
                if (string.IsNullOrEmpty(src) || !File.Exists(src))
                    throw new IOException("Required sync media disappeared during import.");

                var relPath = IssueDatabase.GetRelativeAttachmentPath(
                    rec.Issue.Id,
                    attEntry.Id,
                    Path.GetExtension(attEntry.OriginalFileName));
                var dst = Path.Combine(
                    _database.ImageStorageDirectory,
                    relPath.Replace('/', Path.DirectorySeparatorChar));

                var attObj = new IssueAttachment(
                    attEntry.Id,
                    rec.Issue.Id,
                    attEntry.OriginalFileName,
                    relPath,
                    attEntry.FileSizeBytes,
                    attEntry.CreatedAtUtc);
                if (ImportFile(src, dst, () => _database.ImportAttachmentFromSync(attObj),
                    () => _database.GetIssueAttachments(rec.Issue.Id).Any(a => a.Id == attObj.Id && a.RelativePath == relPath)))
                {
                    result.AttachmentsAdded++;
                }
            }

            if (applyImageOrder)
            {
                var order = rec.Images.Where(img => img.DisplayOrder.HasValue && !retiredImages.Contains(img.Id))
                    .ToDictionary(img => img.Id, img => img.DisplayOrder.Value);
                if (order.Count > 0)
                    _database.ApplyImageOrderFromSync(rec.Issue.Id, order, rec.Issue.UpdatedAtUtc);

                var roles = rec.Images.Where(img => img.ImageRole != null && !retiredImages.Contains(img.Id))
                    .ToDictionary(img => img.Id, img => img.ImageRole);
                if (roles.Count > 0)
                    _database.ApplyImageRolesFromSync(rec.Issue.Id, roles, rec.Issue.UpdatedAtUtc);
            }
        }

        private static HashSet<Guid> GetRetiredMediaIds(IEnumerable<IssueHistoryEntry> history, bool images)
        {
            var ids = new HashSet<Guid>();
            foreach (var change in history.SelectMany(entry => entry.Changes))
            {
                var removed = images
                    ? change.FieldName == "ImageEdited" || (change.FieldName == "Images" && string.IsNullOrEmpty(change.NewValue))
                    : change.FieldName == "AttachmentRemovedId" && string.IsNullOrEmpty(change.NewValue);
                if (removed && Guid.TryParse(change.PreviousValue, out var id) && id != Guid.Empty)
                    ids.Add(id);
            }
            return ids;
        }

        private static bool HasRenumberedIssue(SyncIssueRecord record) => record.Issue.IssueNumber > 0 &&
            record.History.Any(entry => entry.Changes.Any(change => change.FieldName == "IssueNumber" &&
                change.NewValue == record.Issue.DisplayId));

        private bool ResolutionReviewedLocalVersion(SyncIssueRecord record, Issue local)
        {
            var owner = _database.Owner.DatabaseId.ToString("D");
            var stamp = local.UpdatedAtUtc.ToString("o", CultureInfo.InvariantCulture);
            return record.History.Any(entry => entry.OccurredAtUtc == record.Issue.UpdatedAtUtc && entry.Changes.Any(change =>
                change.FieldName == "SyncConflictResolution" && change.PreviousValue == owner && change.NewValue == stamp));
        }

        private void VerifyRecordMedia(string directory, SyncIssueRecord record)
        {
            var issue = record.Issue.Id;
            foreach (var image in record.Images)
                VerifyExistingMedia(directory, issue, image.Id, image.ArchivePath, IssueDatabase.GetRelativeImagePath(issue, image.Id), true);
            foreach (var attachment in record.Attachments)
                VerifyExistingMedia(directory, issue, attachment.Id, attachment.ArchivePath,
                    IssueDatabase.GetRelativeAttachmentPath(issue, attachment.Id, Path.GetExtension(attachment.OriginalFileName)), false);
        }

        private void VerifyExistingMedia(string extracted, Guid issue, Guid id, string archive, string relative, bool image)
        {
            var sourcePath = SafeResolveExtractedPath(extracted, archive);
            if (!IsAllowedSyncMediaArchivePath(issue, id, archive, relative, image) || string.IsNullOrEmpty(sourcePath))
                throw new InvalidDataException("Invalid sync media path or ID.");
            var target = Path.Combine(_database.ImageStorageDirectory, relative);
            if (_database.HasMediaReference(image, issue, id, relative) &&
                ContentIdentity.DigestFile(target) != ContentIdentity.DigestFile(sourcePath))
                throw new InvalidDataException("Sync media content conflict for " + id);
        }

        internal static bool IsAllowedSyncMediaArchivePath(
            Guid issue,
            Guid id,
            string archive,
            string canonicalRelative,
            bool isImage)
        {
            if (issue == Guid.Empty || id == Guid.Empty || string.IsNullOrWhiteSpace(archive))
            {
                return false;
            }

            if (string.Equals(canonicalRelative, archive, StringComparison.Ordinal))
            {
                return true;
            }

            var normalized = archive.Replace('\\', '/');
            var issueText = issue.ToString("D");
            var idText = id.ToString("D");

            if (isImage)
            {
                var legacyPrefix = "media/" + issueText + "/" + idText;
                return string.Equals(normalized, legacyPrefix + ".png", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, legacyPrefix + ".jpg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, legacyPrefix + ".jpeg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, legacyPrefix + ".webp", StringComparison.OrdinalIgnoreCase);
            }

            var legacyAttPrefix = "attachments/" + issueText + "/" + idText + "_";
            if (!normalized.StartsWith(legacyAttPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var leaf = normalized.Substring(legacyAttPrefix.Length);
            return leaf.Length > 0
                && leaf.IndexOf('/') < 0
                && leaf.IndexOf('\\') < 0
                && !string.Equals(leaf, ".", StringComparison.Ordinal)
                && !string.Equals(leaf, "..", StringComparison.Ordinal);
        }

        private bool ImportFile(string source, string destination, Func<bool> register, Func<bool> referenced)
        {
            if (File.Exists(destination))
            {
                if (referenced())
                {
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    using var incoming = File.OpenRead(source);
                    using var local = File.OpenRead(destination);
                    if (incoming.Length != local.Length || !sha.ComputeHash(incoming).SequenceEqual(sha.ComputeHash(local)))
                        throw new InvalidDataException("Media identity conflict: " + Path.GetFileName(destination));
                    return false;
                }
                throw new InvalidDataException("Unregistered file occupies sync destination: " + destination);
            }
            return MediaJournal.Add(_database, destination, stage => File.Copy(source, stage), () =>
            {
                var inserted = register();
                if (!inserted && !referenced()) throw new InvalidDataException("Conflicting media identity in sync package.");
                return inserted;
            });
        }

        private IDictionary<Guid, Guid> SyncCustomFieldDefinitions(IList<CustomFieldDefinition> incomingFields)
        {
            var map = new Dictionary<Guid, Guid>();
            if (incomingFields == null || incomingFields.Count == 0)
            {
                return map;
            }

            var localFields = _database.GetCustomFieldDefinitions(activeOnly: false).ToList();
            var added = false;

            foreach (var inc in incomingFields)
            {
                if (inc == null || string.IsNullOrWhiteSpace(inc.Name))
                {
                    continue;
                }

                var byId = localFields.FirstOrDefault(f => f.Id == inc.Id);
                if (byId != null)
                {
                    if (byId.FieldType != inc.FieldType)
                        throw new InvalidDataException("Sync custom field identity conflict for " + inc.Id);
                    if (!string.Equals(byId.Name, inc.Name, StringComparison.Ordinal) &&
                        !localFields.Any(f => f.Id != inc.Id && string.Equals(f.Name, inc.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        byId.Name = inc.Name;
                        added = true;
                    }
                    map[inc.Id] = byId.Id;
                    continue;
                }

                var byName = localFields.FirstOrDefault(
                    f => string.Equals(f.Name, inc.Name, StringComparison.OrdinalIgnoreCase));
                if (byName != null)
                {
                    if (byName.FieldType != inc.FieldType) throw new InvalidDataException("Conflicting custom field type for " + inc.Name);
                    map[inc.Id] = byName.Id;
                    continue;
                }

                var clone = inc.Clone();
                clone.DisplayOrder = localFields.Count + 1;
                localFields.Add(clone);
                map[inc.Id] = clone.Id;
                added = true;
            }

            if (added)
            {
                _database.SaveCustomFieldDefinitions(localFields);
            }

            return map;
        }

        private static IDictionary<Guid, string> RemapCustomFieldValues(
            IReadOnlyDictionary<Guid, string> rawValues,
            IDictionary<Guid, Guid> fieldIdMap)
        {
            var result = new Dictionary<Guid, string>();
            if (rawValues == null)
            {
                return result;
            }

            foreach (var kv in rawValues)
            {
                var targetId = fieldIdMap != null && fieldIdMap.TryGetValue(kv.Key, out var mapped)
                    ? mapped
                    : kv.Key;
                result[targetId] = kv.Value;
            }

            return result;
        }

        private static IList<SyncFieldDiff> BuildFieldDiffs(
            Issue local,
            SyncIssueRecord record,
            IDictionary<Guid, CustomFieldDefinition> localCfs,
            IDictionary<Guid, string> remoteCfNames)
        {
            var incoming = record.Issue;
            var diffs = new List<SyncFieldDiff>
            {
                new SyncFieldDiff(Loc.Get("Grid.Title"), local.Title, incoming.Title),
                new SyncFieldDiff(Loc.Get("Grid.Status"), IssueStatusDisplay.GetDisplayName(local.Status), IssueStatusDisplay.GetDisplayName(incoming.Status)),
                new SyncFieldDiff(Loc.Get("Grid.Priority"), Loc.Priority(local.Priority), Loc.Priority(incoming.Priority)),
                new SyncFieldDiff(Loc.Get("Grid.Assignee"), local.Assignee, incoming.Assignee),
                new SyncFieldDiff(Loc.Get("Grid.DueDate"), local.DueDate?.ToString("yyyy-MM-dd") ?? string.Empty, (record.HasDueDate ? incoming.DueDate : local.DueDate)?.ToString("yyyy-MM-dd") ?? string.Empty),
                new SyncFieldDiff(Loc.Get("Detail.StartDate"), local.StartDate?.ToString("yyyy-MM-dd") ?? string.Empty, (record.HasStartDate ? incoming.StartDate : local.StartDate)?.ToString("yyyy-MM-dd") ?? string.Empty),
                new SyncFieldDiff(Loc.Get("Detail.Level"), local.Level, record.HasLevel ? incoming.Level : local.Level),
                new SyncFieldDiff(Loc.Get("Detail.Location"), local.Location, record.HasLocation ? incoming.Location : local.Location),
                new SyncFieldDiff(Loc.Get("Detail.RootCause"), local.RootCause, record.HasRootCause ? incoming.RootCause : local.RootCause),
                new SyncFieldDiff(Loc.Get("Detail.Type"), local.IssueType, record.HasIssueType ? incoming.IssueType : local.IssueType),
                new SyncFieldDiff("Subtype", local.IssueSubtype, record.HasIssueSubtype ? incoming.IssueSubtype : local.IssueSubtype),
                new SyncFieldDiff("Source", local.SourceType + "/" + local.SourceReference, incoming.SourceType + "/" + incoming.SourceReference),
                new SyncFieldDiff("Viewpoint", local.ViewpointReference, record.HasViewpoint ? incoming.ViewpointReference : local.ViewpointReference),
                new SyncFieldDiff(Loc.Get("Detail.Watchers"), local.WatchersDisplay, record.HasWatchers ? incoming.WatchersDisplay : local.WatchersDisplay),
                new SyncFieldDiff(Loc.Get("Detail.Visibility"), local.IsPublished ? "Published" : "Draft", (record.HasIsPublished ? incoming.IsPublished : local.IsPublished) ? "Published" : "Draft"),
                new SyncFieldDiff(Loc.Get("Detail.Description"), local.Description, incoming.Description)
            };

            if (record.HasCamera && !SpatialMetadataSerializer.CameraEquals(local.CameraPose, incoming.CameraPose))
            {
                diffs.Add(new SyncFieldDiff("3D Camera", local.CameraPose != null ? "Set" : string.Empty, incoming.CameraPose != null ? "Updated" : string.Empty));
            }

            if (record.HasElementRefs && !SpatialMetadataSerializer.ElementRefsEqual(local.ElementRefs, incoming.ElementRefs))
            {
                diffs.Add(new SyncFieldDiff(
                    "Revit Elements",
                    SpatialMetadataSerializer.FormatElementRefsSummary(local.ElementRefs),
                    SpatialMetadataSerializer.FormatElementRefsSummary(incoming.ElementRefs)));
            }

            if (record.HasCanonicalPin && (local.PinMetersX != incoming.PinMetersX || local.PinMetersY != incoming.PinMetersY ||
                local.PinMetersZ != incoming.PinMetersZ || local.CoordinateMode != incoming.CoordinateMode))
            {
                diffs.Add(new SyncFieldDiff(
                    "Pin (m)",
                    local.HasPinMeters
                        ? FormattableString.Invariant($"{local.PinMetersX:R}, {local.PinMetersY:R}, {local.PinMetersZ:R} ({local.CoordinateMode})")
                        : local.CoordinateMode.ToString(),
                    incoming.HasPinMeters
                        ? FormattableString.Invariant($"{incoming.PinMetersX:R}, {incoming.PinMetersY:R}, {incoming.PinMetersZ:R} ({incoming.CoordinateMode})")
                        : incoming.CoordinateMode.ToString()));
            }

            if (record.HasRawPin && (local.PinX != incoming.PinX || local.PinY != incoming.PinY || local.PinZ != incoming.PinZ))
                diffs.Add(new SyncFieldDiff("Model pin", FormattableString.Invariant($"{local.PinX:R}, {local.PinY:R}, {local.PinZ:R}"),
                    FormattableString.Invariant($"{incoming.PinX:R}, {incoming.PinY:R}, {incoming.PinZ:R}")));

            foreach (var id in record.HasCustomFieldValues
                ? local.CustomFieldValues.Keys.Union(incoming.CustomFieldValues.Keys)
                : Enumerable.Empty<Guid>())
            {
                var localVal = local.GetCustomFieldValue(id);
                var incomingVal = incoming.GetCustomFieldValue(id);
                var label = localCfs.TryGetValue(id, out var cfDef)
                    ? cfDef.Name
                    : (remoteCfNames.TryGetValue(id, out var rName) ? rName : id.ToString("D"));
                if (!string.Equals(localVal ?? string.Empty, incomingVal ?? string.Empty, StringComparison.Ordinal))
                {
                    diffs.Add(new SyncFieldDiff("CF: " + label, localVal, incomingVal));
                }
            }

            return diffs;
        }

        internal static void ExtractArchiveSafely(string zipPath, string destinationDir)
        {
            ExtractArchiveSafely(zipPath, destinationDir, MaxEntryBytes, MaxTotalArchiveBytes);
        }

        internal static void ExtractArchiveSafely(string zipPath, string destinationDir, long maxEntryBytes, long maxTotalBytes)
        {
            if (maxEntryBytes <= 0 || maxTotalBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxTotalBytes));
            }

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > MaxEntries)
                {
                    throw new InvalidDataException("The .bimsync package exceeds the maximum entry limit.");
                }

                long total = 0;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var buffer = new byte[81920];
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    if (entry.Length > maxEntryBytes || entry.Length > maxTotalBytes - total)
                    {
                        throw new InvalidDataException("An entry in the .bimsync package exceeds the allowed file size limit.");
                    }

                    var targetPath = SafeResolveExtractedPath(destinationDir, entry.FullName);
                    if (targetPath == null || entry.FullName.Equals(PendingFile, StringComparison.OrdinalIgnoreCase) || !seen.Add(targetPath))
                    {
                        throw new InvalidDataException("Unsafe archive path detected in .bimsync package.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
                    var deletePartial = false;
                    try
                    {
                        using (var source = entry.Open())
                        using (var destination = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            long entryWritten = 0;
                            int read;
                            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                entryWritten += read;
                                total += read;
                                if (entryWritten > maxEntryBytes || total > maxTotalBytes)
                                {
                                    deletePartial = true;
                                    throw new InvalidDataException("An entry in the .bimsync package exceeds the allowed file size limit.");
                                }

                                destination.Write(buffer, 0, read);
                            }
                        }
                    }
                    catch
                    {
                        deletePartial = true;
                        throw;
                    }
                    finally
                    {
                        if (deletePartial && File.Exists(targetPath))
                        {
                            try { File.Delete(targetPath); } catch { }
                        }
                    }
                }
            }
        }

        private static string SafeResolveExtractedPath(string baseDir, string archiveRelativePath)
        {
            if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(archiveRelativePath))
            {
                return null;
            }

            if (Path.IsPathRooted(archiveRelativePath) || archiveRelativePath.Replace('\\', '/').Split('/').Any(p =>
                string.IsNullOrWhiteSpace(p) || p.EndsWith(".") || p.EndsWith(" ") || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                return null;
            var fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(baseDir, archiveRelativePath.Replace('/', Path.DirectorySeparatorChar)));
            return candidate.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase) ? candidate : null;
        }

        internal static string CleanXml(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder cleaned = null;
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                bool valid;
                if (char.IsHighSurrogate(ch))
                {
                    if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        if (cleaned != null)
                        {
                            cleaned.Append(ch);
                            cleaned.Append(value[i + 1]);
                        }
                        i++;
                        continue;
                    }
                    valid = false;
                }
                else if (char.IsLowSurrogate(ch))
                {
                    valid = false;
                }
                else
                {
                    valid = XmlConvert.IsXmlChar(ch);
                }

                if (!valid)
                {
                    if (cleaned == null)
                    {
                        cleaned = new StringBuilder(value.Length);
                        cleaned.Append(value, 0, i);
                    }
                }
                else if (cleaned != null)
                {
                    cleaned.Append(ch);
                }
            }

            return cleaned == null ? value : cleaned.ToString();
        }

        private static void WriteManifestXml(SyncPackageManifest manifest, string filePath)
        {
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };
            using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = XmlWriter.Create(stream, settings))
            {
                w.WriteStartDocument();
                w.WriteStartElement("BimSyncPackage");
                w.WriteAttributeString("version", "2.0");
                w.WriteElementString("TargetScope", "SameModelAndDatabase");
                w.WriteElementString("DatabaseId", manifest.DatabaseId);
                w.WriteElementString("ModelId", manifest.ModelId);
                w.WriteElementString("PackageId", manifest.PackageId.ToString("D"));
                w.WriteElementString("CreatedAtUtc", manifest.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                w.WriteElementString("CreatedBy", CleanXml(manifest.CreatedBy));
                w.WriteElementString("SourceModelName", CleanXml(manifest.SourceModelName));
                w.WriteElementString("SourceModelPath", CleanXml(manifest.SourceModelPath));
                w.WriteElementString("ModelKeyHash", manifest.ModelKeyHash ?? string.Empty);
                if (manifest.ChannelId.HasValue && manifest.ChannelId.Value != Guid.Empty)
                {
                    w.WriteElementString("ChannelId", manifest.ChannelId.Value.ToString("D"));
                    w.WriteElementString("CoordinateMode", manifest.CoordinateMode.ToString());
                    w.WriteElementString("SourceHostApp", CleanXml(manifest.SourceHostApp ?? "Navisworks"));
                }
                w.WriteElementString("SinceUtc", manifest.SinceUtc.HasValue ? manifest.SinceUtc.Value.ToString("o", CultureInfo.InvariantCulture) : string.Empty);

                w.WriteStartElement("CustomFields");
                foreach (var cf in manifest.CustomFields)
                {
                    w.WriteStartElement("Field");
                    w.WriteAttributeString("id", cf.Id.ToString("D"));
                    w.WriteAttributeString("type", cf.FieldType.ToString());
                    w.WriteAttributeString("order", cf.DisplayOrder.ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("required", cf.IsRequired ? "true" : "false");
                    w.WriteAttributeString("active", cf.IsActive ? "true" : "false");
                    w.WriteElementString("Name", CleanXml(cf.Name));
                    w.WriteElementString("OptionsText", CleanXml(cf.OptionsText));
                    w.WriteEndElement();
                }
                w.WriteEndElement();

                w.WriteStartElement("Issues");
                foreach (var rec in manifest.Issues)
                {
                    var iss = rec.Issue;
                    w.WriteStartElement("Issue");
                    w.WriteAttributeString("id", iss.Id.ToString("D"));
                    w.WriteAttributeString("displayId", CleanXml(iss.DisplayId));
                    if (!iss.HasPinMeters) w.WriteAttributeString("clearCanonicalPin", "true");
                    if (iss.CameraPose == null) w.WriteAttributeString("clearCamera", "true");
                    if (iss.ElementRefs.Count == 0) w.WriteAttributeString("clearElementRefs", "true");
                    w.WriteElementString("Title", CleanXml(iss.Title));
                    w.WriteElementString("Description", CleanXml(iss.Description));
                    w.WriteElementString("Status", iss.Status.ToString());
                    w.WriteElementString("Priority", iss.Priority.ToString());
                    w.WriteElementString("Assignee", CleanXml(iss.Assignee));
                    w.WriteElementString("CreatedAtUtc", iss.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                    w.WriteElementString("UpdatedAtUtc", iss.UpdatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                    w.WriteElementString("CreatedBy", CleanXml(iss.CreatedBy));
                    w.WriteElementString("UpdatedBy", CleanXml(iss.UpdatedBy));
                    w.WriteElementString("ClosedBy", CleanXml(iss.ClosedBy));
                    w.WriteElementString(
                        "ClosedAtUtc",
                        iss.ClosedAtUtc.HasValue
                            ? iss.ClosedAtUtc.Value.ToString("o", CultureInfo.InvariantCulture)
                            : string.Empty);
                    w.WriteElementString("SourceType", iss.SourceType.ToString());
                    w.WriteElementString("SourceReference", CleanXml(iss.SourceReference));
                    w.WriteElementString("ViewpointReference", CleanXml(iss.ViewpointReference));
                    w.WriteElementString("DueDate", iss.DueDate.HasValue ? iss.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
                    w.WriteElementString("StartDate", iss.StartDate.HasValue ? iss.StartDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
                    w.WriteElementString("Level", CleanXml(iss.Level));
                    w.WriteElementString("Location", CleanXml(iss.Location));
                    w.WriteElementString("RootCause", CleanXml(iss.RootCause));
                    w.WriteElementString("IssueType", CleanXml(iss.IssueType));
                    w.WriteElementString("IssueSubtype", CleanXml(iss.IssueSubtype));
                    w.WriteElementString("IsPublished", iss.IsPublished ? "true" : "false");
                    w.WriteElementString("PinX", iss.PinX.HasValue ? iss.PinX.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty);
                    w.WriteElementString("PinY", iss.PinY.HasValue ? iss.PinY.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty);
                    w.WriteElementString("PinZ", iss.PinZ.HasValue ? iss.PinZ.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty);
                    w.WriteElementString("CoordinateMode", iss.CoordinateMode.ToString());
                    if (iss.HasPinMeters)
                    {
                        w.WriteElementString("PinUnit", "Meters");
                        w.WriteElementString("PinMetersX", iss.PinMetersX.Value.ToString("R", CultureInfo.InvariantCulture));
                        w.WriteElementString("PinMetersY", iss.PinMetersY.Value.ToString("R", CultureInfo.InvariantCulture));
                        w.WriteElementString("PinMetersZ", iss.PinMetersZ.Value.ToString("R", CultureInfo.InvariantCulture));
                    }

                    if (iss.CameraPose != null && iss.CameraPose.IsValid())
                    {
                        WriteCameraXml(w, iss.CameraPose);
                    }

                    if (iss.ElementRefs != null && iss.ElementRefs.Count > 0)
                    {
                        w.WriteStartElement("ElementRefs");
                        foreach (var r in iss.ElementRefs)
                        {
                            if (r == null || !r.HasIdentity)
                            {
                                continue;
                            }

                            w.WriteStartElement("Ref");
                            w.WriteAttributeString("role", CleanXml(string.IsNullOrWhiteSpace(r.Role) ? "Primary" : r.Role));
                            if (!string.IsNullOrWhiteSpace(r.SourceModelFile))
                            {
                                w.WriteAttributeString("model", CleanXml(r.SourceModelFile));
                            }
                            if (!string.IsNullOrWhiteSpace(r.RevitUniqueId))
                            {
                                w.WriteAttributeString("uniqueId", CleanXml(r.RevitUniqueId));
                            }
                            w.WriteAttributeString("idKind", r.IsIfcExpress ? "ifcExpress" : "revit");
                            if (!string.IsNullOrWhiteSpace(r.IfcGlobalId))
                            {
                                w.WriteAttributeString("ifcGlobalId", CleanXml(r.IfcGlobalId));
                            }
                            if (r.ElementId.GetValueOrDefault() > 0)
                            {
                                w.WriteAttributeString("elementId", r.ElementId.Value.ToString(CultureInfo.InvariantCulture));
                            }
                            if (!string.IsNullOrWhiteSpace(r.CategoryName))
                            {
                                w.WriteAttributeString("category", CleanXml(r.CategoryName));
                            }
                            if (!string.IsNullOrWhiteSpace(r.ElementName))
                            {
                                w.WriteAttributeString("name", CleanXml(r.ElementName));
                            }
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }

                    w.WriteStartElement("Watchers");
                    foreach (var watcher in iss.Watchers)
                    {
                        w.WriteElementString("Watcher", CleanXml(watcher));
                    }
                    w.WriteEndElement();

                    w.WriteStartElement("CustomFieldValues");
                    foreach (var kv in iss.CustomFieldValues)
                    {
                        w.WriteStartElement("Value");
                        w.WriteAttributeString("fieldId", kv.Key.ToString("D"));
                        w.WriteString(CleanXml(kv.Value));
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();

                    w.WriteStartElement("Comments");
                    foreach (var c in rec.Comments)
                    {
                        w.WriteStartElement("Comment");
                        w.WriteAttributeString("id", c.Id.ToString("D"));
                        w.WriteAttributeString("author", CleanXml(c.Author));
                        w.WriteAttributeString("createdAtUtc", c.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                        w.WriteString(CleanXml(c.Body));
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();

                    w.WriteStartElement("Images");
                    foreach (var img in rec.Images)
                    {
                        w.WriteStartElement("Image");
                        w.WriteAttributeString("id", img.Id.ToString("D"));
                        w.WriteAttributeString("path", img.ArchivePath);
                        w.WriteAttributeString("createdAtUtc", img.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                        if (img.DisplayOrder.HasValue)
                            w.WriteAttributeString("order", img.DisplayOrder.Value.ToString(CultureInfo.InvariantCulture));
                        if (img.ImageRole != null)
                            w.WriteAttributeString("role", img.ImageRole);
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();

                    w.WriteStartElement("Attachments");
                    foreach (var att in rec.Attachments)
                    {
                        w.WriteStartElement("Attachment");
                        w.WriteAttributeString("id", att.Id.ToString("D"));
                        w.WriteAttributeString("name", CleanXml(att.OriginalFileName));
                        w.WriteAttributeString("path", att.ArchivePath);
                        w.WriteAttributeString("size", att.FileSizeBytes.ToString(CultureInfo.InvariantCulture));
                        w.WriteAttributeString("createdAtUtc", att.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();

                    WriteMediaDeletions(w, "DeletedImages", rec.DeletedImageIds);
                    WriteMediaDeletions(w, "DeletedAttachments", rec.DeletedAttachmentIds);

                    if (rec.History != null && rec.History.Count > 0)
                    {
                        w.WriteStartElement("History");
                        foreach (var h in rec.History)
                        {
                            if (h == null)
                            {
                                continue;
                            }

                            w.WriteStartElement("Entry");
                            w.WriteAttributeString("id", h.Id.ToString("D"));
                            w.WriteAttributeString("action", h.Action.ToString());
                            w.WriteAttributeString("actor", CleanXml(h.Actor));
                            w.WriteAttributeString("occurredAtUtc", h.OccurredAtUtc.ToString("o", CultureInfo.InvariantCulture));
                            if (h.Changes != null)
                            {
                                foreach (var ch in h.Changes)
                                {
                                    if (ch == null)
                                    {
                                        continue;
                                    }

                                    w.WriteStartElement("Change");
                                    w.WriteAttributeString("field", CleanXml(ch.FieldName));
                                    if (ch.PreviousValue != null)
                                    {
                                        w.WriteAttributeString("old", CleanXml(ch.PreviousValue));
                                    }
                                    if (ch.NewValue != null)
                                    {
                                        w.WriteAttributeString("new", CleanXml(ch.NewValue));
                                    }
                                    w.WriteEndElement();
                                }
                            }
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }
                w.WriteEndElement();

                w.WriteStartElement("Tombstones");
                foreach (var t in manifest.Tombstones)
                {
                    w.WriteStartElement("DeletedIssue");
                    w.WriteAttributeString("id", t.IssueId.ToString("D"));
                    w.WriteAttributeString("originDatabase", t.OriginDatabase);
                    w.WriteAttributeString("originModel", t.OriginModel);
                    w.WriteAttributeString("displayId", CleanXml(t.DisplayId));
                    w.WriteAttributeString("deletedBy", CleanXml(t.DeletedBy));
                    w.WriteAttributeString("deletedAtUtc", t.DeletedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                    if (t.SourceType.HasValue && !string.IsNullOrWhiteSpace(t.SourceReference))
                    {
                        w.WriteAttributeString("sourceType", t.SourceType.Value.ToString());
                        w.WriteAttributeString("sourceReference", CleanXml(t.SourceReference));
                    }
                    w.WriteString(CleanXml(t.Title));
                    w.WriteEndElement();
                }
                w.WriteEndElement();

                if (manifest.HiddenIssues.Count > 0)
                {
                    w.WriteStartElement("HiddenIssues");
                    foreach (var pair in manifest.HiddenIssues.OrderBy(pair => pair.Key))
                    {
                        w.WriteStartElement("Issue");
                        w.WriteAttributeString("id", pair.Key.ToString("D"));
                        w.WriteAttributeString("atUtc", pair.Value.ToString("o", CultureInfo.InvariantCulture));
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }

                w.WriteEndElement();
                w.WriteEndDocument();
            }
        }

        private static Guid RequiredId(XmlElement element, string attribute)
        {
            if (!Guid.TryParse(element.GetAttribute(attribute), out var id) || id == Guid.Empty)
                throw new InvalidDataException("Missing or invalid identity in " + element.Name);
            return id;
        }

        private static SyncPackageManifest ReadManifestXml(string filePath)
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ReadManifestXml(stream);
        }

        internal bool CanArchiveChannelPackage(string filePath, Guid channelId)
        {
            using var zip = ZipFile.OpenRead(filePath);
            var entry = zip.GetEntry(ManifestFileName);
            if (entry == null)
                return false;
            using var manifestStream = entry.Open();
            var manifest = ReadManifestXml(manifestStream);
            // This database's baseline can re-emit its own tombstones. Peer tombstones
            // stay in their original packages so both existing and older clients can pull them.
            return manifest.ChannelId == channelId && (manifest.Tombstones.Count == 0 ||
                manifest.DatabaseId == _database.Owner.DatabaseId.ToString("D"));
        }

        private static SyncPackageManifest ReadManifestXml(Stream stream)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            }))
            {
                doc.Load(reader);
            }

            var root = doc.DocumentElement ?? throw new InvalidDataException("Invalid sync-manifest.xml.");
            var version = root.GetAttribute("version");
            if (root.Name != "BimSyncPackage" || (version != "1.0" && version != "2.0"))
                throw new InvalidDataException("Unsupported sync package format.");
            if (version == "2.0" && (root["TargetScope"]?.InnerText != "SameModelAndDatabase" ||
                !Guid.TryParseExact(root["ModelId"]?.InnerText, "D", out var model) || model == Guid.Empty ||
                !Guid.TryParseExact(root["DatabaseId"]?.InnerText, "D", out var db) || db == Guid.Empty))
                throw new InvalidDataException("Invalid sync ownership metadata.");
            var manifest = new SyncPackageManifest
            {
                DatabaseId = version == "2.0" ? root["DatabaseId"]?.InnerText : null,
                ModelId = version == "2.0" ? root["ModelId"]?.InnerText : null,
                PackageId = Guid.TryParse(root["PackageId"]?.InnerText, out var pid) && pid != Guid.Empty ? pid : throw new InvalidDataException("Missing or invalid sync package ID."),
                CreatedAtUtc = ParseUtcOrNow(root["CreatedAtUtc"]?.InnerText),
                CreatedBy = root["CreatedBy"]?.InnerText ?? string.Empty,
                SourceModelName = root["SourceModelName"]?.InnerText ?? string.Empty,
                SourceModelPath = root["SourceModelPath"]?.InnerText ?? string.Empty,
                ModelKeyHash = root["ModelKeyHash"]?.InnerText ?? string.Empty,
                ChannelId = Guid.TryParse(root["ChannelId"]?.InnerText, out var chId) && chId != Guid.Empty ? chId : (Guid?)null,
                CoordinateMode = Enum.TryParse<CoordinateSystemMode>(root["CoordinateMode"]?.InnerText, true, out var parsedCoordMode) ? parsedCoordMode : CoordinateSystemMode.Shared,
                SourceHostApp = root["SourceHostApp"]?.InnerText ?? string.Empty,
                SinceUtc = string.IsNullOrWhiteSpace(root["SinceUtc"]?.InnerText) ? (DateTime?)null : ParseUtcOrNow(root["SinceUtc"]?.InnerText)
            };

            var cfNode = root["CustomFields"];
            if (cfNode != null)
            {
                foreach (XmlElement el in cfNode.ChildNodes.OfType<XmlElement>())
                {
                    var fid = RequiredId(el, "id");
                    Enum.TryParse<CustomFieldType>(el.GetAttribute("type"), true, out var ft);
                    int.TryParse(el.GetAttribute("order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ord);
                    bool.TryParse(el.GetAttribute("required"), out var req);
                    var act = !bool.TryParse(el.GetAttribute("active"), out var parsedAct) || parsedAct;

                    manifest.CustomFields.Add(new CustomFieldDefinition
                    {
                        Id = fid,
                        Name = el["Name"]?.InnerText ?? string.Empty,
                        FieldType = ft,
                        Options = CustomFieldDefinition.ParseOptionsText(el["OptionsText"]?.InnerText ?? string.Empty).ToList(),
                        DisplayOrder = ord,
                        IsRequired = req,
                        IsActive = act
                    });
                }
            }

            var issuesNode = root["Issues"];
            if (issuesNode != null)
            {
                foreach (XmlElement el in issuesNode.ChildNodes.OfType<XmlElement>())
                {
                    var id = RequiredId(el, "id");
                    var remoteDisp = el.GetAttribute("displayId");
                    long remoteNum = 0;
                    if (!string.IsNullOrWhiteSpace(remoteDisp) && remoteDisp.StartsWith("ISSUE-", StringComparison.OrdinalIgnoreCase))
                    {
                        long.TryParse(remoteDisp.Substring(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out remoteNum);
                    }

                    IssueStatus st;
                    IssueStatusDisplay.TryParseFlexible(el["Status"]?.InnerText, out st);
                    Enum.TryParse<IssuePriority>(el["Priority"]?.InnerText, true, out var pr);
                    Enum.TryParse<IssueSourceType>(el["SourceType"]?.InnerText, true, out var srcType);
                    DateTime? dueDate = DateTime.TryParseExact(el["DueDate"]?.InnerText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dDue) ? dDue : (DateTime?)null;
                    DateTime? startDate = DateTime.TryParseExact(el["StartDate"]?.InnerText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dStart) ? dStart : (DateTime?)null;
                    var hasIsPublished = bool.TryParse(el["IsPublished"]?.InnerText, out var parsedPub);
                    var isPub = !hasIsPublished || parsedPub;
                    double? pinX = TryParseFiniteDouble(el["PinX"]?.InnerText);
                    double? pinY = TryParseFiniteDouble(el["PinY"]?.InnerText);
                    double? pinZ = TryParseFiniteDouble(el["PinZ"]?.InnerText);
                    var coordMode = CoordinateSystemMode.Shared;
                    if (Enum.TryParse<CoordinateSystemMode>(el["CoordinateMode"]?.InnerText, true, out var parsedIssCoord)
                        && Enum.IsDefined(typeof(CoordinateSystemMode), parsedIssCoord))
                    {
                        coordMode = parsedIssCoord;
                    }
                    double? pinMetersX = TryParseFiniteDouble(el["PinMetersX"]?.InnerText);
                    double? pinMetersY = TryParseFiniteDouble(el["PinMetersY"]?.InnerText);
                    double? pinMetersZ = TryParseFiniteDouble(el["PinMetersZ"]?.InnerText);
                    var cameraPose = ReadCameraXml(el["Camera"]);
                    var elementRefs = ReadElementRefsXml(el["ElementRefs"]);

                    var watchers = new List<string>();
                    if (el["Watchers"] != null)
                    {
                        foreach (XmlElement wEl in el["Watchers"].ChildNodes.OfType<XmlElement>())
                        {
                            if (!string.IsNullOrWhiteSpace(wEl.InnerText)) watchers.Add(wEl.InnerText);
                        }
                    }

                    var cfVals = new Dictionary<Guid, string>();
                    if (el["CustomFieldValues"] != null)
                    {
                        foreach (XmlElement vEl in el["CustomFieldValues"].ChildNodes.OfType<XmlElement>())
                        {
                            cfVals.Add(RequiredId(vEl, "fieldId"), vEl.InnerText ?? string.Empty);
                        }
                    }

                    var remoteCreatedBy = el["CreatedBy"]?.InnerText?.Trim();
                    if (string.IsNullOrWhiteSpace(remoteCreatedBy))
                    {
                        remoteCreatedBy = manifest.CreatedBy ?? string.Empty;
                    }

                    var remoteUpdatedBy = el["UpdatedBy"]?.InnerText?.Trim();
                    if (string.IsNullOrWhiteSpace(remoteUpdatedBy))
                    {
                        remoteUpdatedBy = !string.IsNullOrWhiteSpace(manifest.CreatedBy)
                            ? manifest.CreatedBy
                            : remoteCreatedBy;
                    }

                    var remoteClosedBy = el["ClosedBy"]?.InnerText?.Trim() ?? string.Empty;
                    DateTime? remoteClosedAtUtc = null;
                    var closedAtText = el["ClosedAtUtc"]?.InnerText;
                    if (!string.IsNullOrWhiteSpace(closedAtText))
                    {
                        remoteClosedAtUtc = ParseUtcOrNow(closedAtText);
                    }

                    var issue = new Issue(
                        id,
                        el["Title"]?.InnerText ?? string.Empty,
                        el["Description"]?.InnerText ?? string.Empty,
                        st,
                        pr,
                        el["Assignee"]?.InnerText ?? string.Empty,
                        ParseUtcOrNow(el["CreatedAtUtc"]?.InnerText),
                        ParseUtcOrNow(el["UpdatedAtUtc"]?.InnerText),
                        srcType,
                        el["SourceReference"]?.InnerText ?? string.Empty,
                        el["ViewpointReference"]?.InnerText ?? string.Empty,
                        dueDate,
                        el["Level"]?.InnerText ?? string.Empty,
                        el["Location"]?.InnerText ?? string.Empty,
                        remoteNum,
                        el["RootCause"]?.InnerText ?? string.Empty,
                        pinX,
                        pinY,
                        pinZ,
                        el["IssueType"]?.InnerText ?? string.Empty,
                        el["IssueSubtype"]?.InnerText ?? string.Empty,
                        startDate,
                        isPub,
                        watchers,
                        cfVals,
                        coordMode,
                        pinMetersX,
                        pinMetersY,
                        pinMetersZ,
                        cameraPose,
                        elementRefs,
                        remoteCreatedBy,
                        remoteUpdatedBy,
                        remoteClosedBy,
                        remoteClosedAtUtc);

                    var rec = new SyncIssueRecord
                    {
                        Issue = issue,
                        HasViewpoint = el["ViewpointReference"] != null,
                        HasWatchers = el["Watchers"] != null,
                        HasCustomFieldValues = el["CustomFieldValues"] != null,
                        HasDueDate = el["DueDate"] != null,
                        HasIsPublished = hasIsPublished,
                        HasStartDate = el["StartDate"] != null,
                        HasLevel = el["Level"] != null,
                        HasLocation = el["Location"] != null,
                        HasRootCause = el["RootCause"] != null,
                        HasIssueType = el["IssueType"] != null,
                        HasIssueSubtype = el["IssueSubtype"] != null,
                        HasClosedMetadata = el["ClosedBy"] != null || el["ClosedAtUtc"] != null,
                        HasRawPin = el["PinX"] != null && el["PinY"] != null && el["PinZ"] != null,
                        HasCanonicalPin = el.GetAttribute("clearCanonicalPin") == "true" || issue.HasPinMeters,
                        HasCamera = el.GetAttribute("clearCamera") == "true" || cameraPose != null,
                        HasElementRefs = el.GetAttribute("clearElementRefs") == "true" || el["ElementRefs"] != null
                    };
                    if (el["History"] != null)
                    {
                        foreach (XmlElement hEl in el["History"].ChildNodes.OfType<XmlElement>())
                        {
                            var hid = RequiredId(hEl, "id");
                            if (!Enum.TryParse<IssueHistoryAction>(hEl.GetAttribute("action"), true, out var hAction)
                                || !Enum.IsDefined(typeof(IssueHistoryAction), hAction))
                            {
                                continue;
                            }

                            var hActor = hEl.GetAttribute("actor");
                            if (string.IsNullOrWhiteSpace(hActor))
                            {
                                hActor = remoteCreatedBy;
                            }

                            if (string.IsNullOrWhiteSpace(hActor))
                            {
                                hActor = "User";
                            }

                            var entry = new IssueHistoryEntry(
                                hid,
                                id,
                                hAction,
                                hActor.Trim(),
                                ParseUtcOrNow(hEl.GetAttribute("occurredAtUtc")));
                            foreach (XmlElement chEl in hEl.ChildNodes.OfType<XmlElement>())
                            {
                                var field = chEl.GetAttribute("field");
                                if (string.IsNullOrWhiteSpace(field))
                                {
                                    continue;
                                }

                                entry.AddChange(new IssueHistoryChange(
                                    field,
                                    chEl.HasAttribute("old") ? chEl.GetAttribute("old") : null,
                                    chEl.HasAttribute("new") ? chEl.GetAttribute("new") : null));
                            }

                            rec.History.Add(entry);
                        }
                    }

                    if (el["Comments"] != null)
                    {
                        foreach (XmlElement cEl in el["Comments"].ChildNodes.OfType<XmlElement>())
                        {
                            var cid = RequiredId(cEl, "id");
                            if (string.IsNullOrWhiteSpace(cEl.InnerText)) continue;
                            rec.Comments.Add(new IssueComment(
                                cid,
                                id,
                                cEl.GetAttribute("author"),
                                cEl.InnerText,
                                ParseUtcOrNow(cEl.GetAttribute("createdAtUtc"))));
                        }
                    }

                    if (el["Images"] != null)
                    {
                        foreach (XmlElement iEl in el["Images"].ChildNodes.OfType<XmlElement>())
                        {
                            var imgId = RequiredId(iEl, "id");
                            var hasOrder = int.TryParse(iEl.GetAttribute("order"), NumberStyles.None, CultureInfo.InvariantCulture, out var order);
                            rec.Images.Add(new SyncImageEntry
                            {
                                Id = imgId,
                                ArchivePath = iEl.GetAttribute("path"),
                                CreatedAtUtc = ParseUtcOrNow(iEl.GetAttribute("createdAtUtc")),
                                DisplayOrder = hasOrder ? (int?)order : null,
                                ImageRole = iEl.HasAttribute("role")
                                    ? IssueImageRoleHelper.NormalizeStorageString(iEl.GetAttribute("role"))
                                    : null
                            });
                        }
                    }

                    if (el["Attachments"] != null)
                    {
                        foreach (XmlElement aEl in el["Attachments"].ChildNodes.OfType<XmlElement>())
                        {
                            var attId = RequiredId(aEl, "id");
                            long.TryParse(aEl.GetAttribute("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sz);
                            rec.Attachments.Add(new SyncAttachmentEntry
                            {
                                Id = attId,
                                OriginalFileName = aEl.GetAttribute("name"),
                                ArchivePath = aEl.GetAttribute("path"),
                                FileSizeBytes = sz,
                                CreatedAtUtc = ParseUtcOrNow(aEl.GetAttribute("createdAtUtc"))
                            });
                        }
                    }

                    ReadMediaDeletions(el["DeletedImages"], rec.DeletedImageIds, rec.Images.Select(img => img.Id));
                    ReadMediaDeletions(el["DeletedAttachments"], rec.DeletedAttachmentIds, rec.Attachments.Select(att => att.Id));
                    manifest.Issues.Add(rec);
                }
            }

            var tombNode = root["Tombstones"];
            if (tombNode != null)
            {
                foreach (XmlElement el in tombNode.ChildNodes.OfType<XmlElement>())
                {
                    var tid = RequiredId(el, "id");
                    if (version == "2.0" && (el.GetAttribute("originDatabase") != manifest.DatabaseId || el.GetAttribute("originModel") != manifest.ModelId))
                        throw new InvalidDataException("Tombstone belongs to another origin.");
                    manifest.Tombstones.Add(new DeletedIssueTombstone
                    {
                        IssueId = tid,
                        DisplayId = el.GetAttribute("displayId"),
                        DeletedBy = el.GetAttribute("deletedBy"),
                        SourceType = DeletedIssueTombstone.ParseSourceType(el.GetAttribute("sourceType")),
                        SourceReference = el.GetAttribute("sourceReference"),
                        OriginDatabase = manifest.DatabaseId,
                        OriginModel = manifest.ModelId,
                        DeletedAtUtc = ParseUtcOrNow(el.GetAttribute("deletedAtUtc")),
                        Title = el.InnerText ?? string.Empty
                    });
                }
            }

            var hidden = root["HiddenIssues"];
            if (hidden != null)
            {
                foreach (var entry in hidden.ChildNodes.OfType<XmlElement>())
                {
                    var id = RequiredId(entry, "id");
                    if (!DateTime.TryParseExact(entry.GetAttribute("atUtc"), "o", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var stamp) || stamp.Kind != DateTimeKind.Utc ||
                        manifest.HiddenIssues.ContainsKey(id))
                        throw new InvalidDataException("Invalid hidden sync issue.");
                    manifest.HiddenIssues.Add(id, stamp);
                }
            }

            return manifest;
        }

        private static void WriteMediaDeletions(XmlWriter writer, string name, ISet<Guid> ids)
        {
            if (ids.Count == 0)
                return;
            writer.WriteStartElement(name);
            foreach (var id in ids.OrderBy(id => id))
            {
                writer.WriteStartElement("Media");
                writer.WriteAttributeString("id", id.ToString("D"));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static void ReadMediaDeletions(XmlElement element, ISet<Guid> ids, IEnumerable<Guid> live)
        {
            if (element == null)
                return;
            var liveIds = new HashSet<Guid>(live);
            foreach (var item in element.ChildNodes.OfType<XmlElement>())
            {
                var id = RequiredId(item, "id");
                if (liveIds.Contains(id) || !ids.Add(id))
                    throw new InvalidDataException("Conflicting deleted sync media identity.");
            }
        }

        private static void WriteCameraXml(XmlWriter w, IssueCameraPose cam)
        {
            w.WriteStartElement("Camera");
            w.WriteAttributeString("isPerspective", cam.IsPerspective ? "true" : "false");
            w.WriteAttributeString("fov", cam.FieldOfViewDegrees.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("viewToWorldScale", cam.ViewToWorldScale.ToString("R", CultureInfo.InvariantCulture));

            WriteVectorAttrs(w, "Position", cam.PosX, cam.PosY, cam.PosZ);
            WriteVectorAttrs(w, "Direction", cam.DirX, cam.DirY, cam.DirZ);
            WriteVectorAttrs(w, "Up", cam.UpX, cam.UpY, cam.UpZ);

            if (cam.HasSectionBox)
            {
                var c = cam.Clone();
                w.WriteStartElement("SectionBox");
                w.WriteAttributeString("minX", c.SectionBoxMinX.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteAttributeString("minY", c.SectionBoxMinY.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteAttributeString("minZ", c.SectionBoxMinZ.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteAttributeString("maxX", c.SectionBoxMaxX.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteAttributeString("maxY", c.SectionBoxMaxY.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteAttributeString("maxZ", c.SectionBoxMaxZ.Value.ToString("R", CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        private static void WriteVectorAttrs(XmlWriter w, string elementName, double x, double y, double z)
        {
            w.WriteStartElement(elementName);
            w.WriteAttributeString("x", x.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("y", y.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("z", z.ToString("R", CultureInfo.InvariantCulture));
            w.WriteEndElement();
        }

        private static IssueCameraPose ReadCameraXml(XmlElement camEl)
        {
            if (camEl == null)
            {
                return null;
            }

            if (!TryReadVectorAttrs(camEl["Position"], out var px, out var py, out var pz)
                || !TryReadVectorAttrs(camEl["Direction"], out var dx, out var dy, out var dz)
                || !TryReadVectorAttrs(camEl["Up"], out var ux, out var uy, out var uz))
            {
                return null;
            }

            var isPersp = !bool.TryParse(camEl.GetAttribute("isPerspective"), out var parsedPersp) || parsedPersp;
            var fov = TryParseFiniteDouble(camEl.GetAttribute("fov")) ?? 45.0;
            var scale = TryParseFiniteDouble(camEl.GetAttribute("viewToWorldScale")) ?? 1.0;

            var pose = new IssueCameraPose
            {
                IsPerspective = isPersp,
                PosX = px,
                PosY = py,
                PosZ = pz,
                DirX = dx,
                DirY = dy,
                DirZ = dz,
                UpX = ux,
                UpY = uy,
                UpZ = uz,
                FieldOfViewDegrees = fov,
                ViewToWorldScale = scale
            };

            var sbEl = camEl["SectionBox"];
            if (sbEl != null)
            {
                var minX = TryParseFiniteDouble(sbEl.GetAttribute("minX"));
                var minY = TryParseFiniteDouble(sbEl.GetAttribute("minY"));
                var minZ = TryParseFiniteDouble(sbEl.GetAttribute("minZ"));
                var maxX = TryParseFiniteDouble(sbEl.GetAttribute("maxX"));
                var maxY = TryParseFiniteDouble(sbEl.GetAttribute("maxY"));
                var maxZ = TryParseFiniteDouble(sbEl.GetAttribute("maxZ"));
                if (minX.HasValue && minY.HasValue && minZ.HasValue && maxX.HasValue && maxY.HasValue && maxZ.HasValue)
                {
                    pose.SectionBoxMinX = minX.Value;
                    pose.SectionBoxMinY = minY.Value;
                    pose.SectionBoxMinZ = minZ.Value;
                    pose.SectionBoxMaxX = maxX.Value;
                    pose.SectionBoxMaxY = maxY.Value;
                    pose.SectionBoxMaxZ = maxZ.Value;
                }
            }

            return pose.IsValid() ? pose.Clone() : null;
        }

        private static IReadOnlyList<IssueElementRef> ReadElementRefsXml(XmlElement refsEl)
        {
            if (refsEl == null)
            {
                return Array.Empty<IssueElementRef>();
            }

            var list = new List<IssueElementRef>();
            foreach (XmlElement rEl in refsEl.ChildNodes.OfType<XmlElement>())
            {
                if (!string.Equals(rEl.Name, "Ref", StringComparison.Ordinal))
                {
                    continue;
                }

                long? elementId = long.TryParse(rEl.GetAttribute("elementId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var eid) && eid > 0
                    ? eid
                    : (long?)null;

                var idKind = rEl.GetAttribute("idKind");
                var isIfc = string.Equals(idKind, "ifcExpress", StringComparison.OrdinalIgnoreCase);
                list.Add(new IssueElementRef
                {
                    Role = rEl.GetAttribute("role"),
                    IdKind = idKind,
                    IfcGlobalId = rEl.GetAttribute("ifcGlobalId"),
                    IfcExpressId = isIfc ? elementId : null,
                    SourceModelFile = rEl.GetAttribute("model"),
                    RevitUniqueId = rEl.GetAttribute("uniqueId"),
                    RevitElementId = isIfc ? null : elementId,
                    CategoryName = rEl.GetAttribute("category"),
                    ElementName = rEl.GetAttribute("name")
                });
            }

            return SpatialMetadataSerializer.NormalizeElementRefs(list);
        }

        private static bool TryReadVectorAttrs(XmlElement el, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (el == null)
            {
                return false;
            }

            var vx = TryParseFiniteDouble(el.GetAttribute("x"));
            var vy = TryParseFiniteDouble(el.GetAttribute("y"));
            var vz = TryParseFiniteDouble(el.GetAttribute("z"));
            if (!vx.HasValue || !vy.HasValue || !vz.HasValue)
            {
                return false;
            }

            x = vx.Value;
            y = vy.Value;
            z = vz.Value;
            return true;
        }

        private static double? TryParseFiniteDouble(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                && IssueCameraPose.IsFinite(parsed)
                ? parsed
                : (double?)null;
        }

        private static DateTime ParseUtcOrNow(string text)
        {
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                && dt.Kind == DateTimeKind.Utc)
            {
                return dt;
            }

            return DateTime.UtcNow;
        }

        private static bool ValidScratchName(string suffix, bool import)
        {
            var tokens = suffix.Split('_');
            return tokens.Length == (import ? 2 : 1) && tokens.All(t => Guid.TryParseExact(t, "N", out _));
        }

        private static void AddActorHighlight(SyncMergeResult result, string text)
        {
            if (result == null || string.IsNullOrWhiteSpace(text) || result.ActorHighlights.Count >= 4)
            {
                return;
            }

            if (!result.ActorHighlights.Contains(text))
            {
                result.ActorHighlights.Add(text);
            }
        }

        private static string FormatCreatedHighlight(string actor, string displayId)
        {
            var who = string.IsNullOrWhiteSpace(actor) ? "Teammate" : actor.Trim();
            var id = string.IsNullOrWhiteSpace(displayId) ? "Issue" : displayId.Trim();
            return Loc.TextFormat("{0} created {1}", "{0} สร้าง {1}", who, id);
        }

        private static string FormatStatusHighlight(string actor, string displayId, IssueStatus nextStatus)
        {
            var who = string.IsNullOrWhiteSpace(actor) ? "Teammate" : actor.Trim();
            var id = string.IsNullOrWhiteSpace(displayId) ? "Issue" : displayId.Trim();
            return Loc.TextFormat(
                "{0} set {1} → {2}",
                "{0} เปลี่ยน {1} → {2}",
                who,
                id,
                IssueStatusDisplay.GetDisplayName(nextStatus));
        }

        private static string FormatCommentHighlight(string actor, string displayId)
        {
            var who = string.IsNullOrWhiteSpace(actor) ? "Teammate" : actor.Trim();
            var id = string.IsNullOrWhiteSpace(displayId) ? "Issue" : displayId.Trim();
            return Loc.TextFormat("{0} commented on {1}", "{0} คอมเมนต์ {1}", who, id);
        }

        private static void TryDeleteDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            var full = Path.GetFullPath(path);
            var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            var name = Path.GetFileName(full);
            const string export = "BIMIssueManagerSync_Exp_";
            const string import = "BIMIssueManagerSync_Imp_";
            var prefix = name.StartsWith(export, StringComparison.Ordinal) ? export : import;
            if (!string.Equals(Path.GetDirectoryName(full), temp, StringComparison.OrdinalIgnoreCase) ||
                !name.StartsWith(prefix, StringComparison.Ordinal) ||
                !ValidScratchName(name.Substring(prefix.Length), prefix == import) ||
                (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Invalid sync scratch directory.");
            try { Directory.Delete(full, true); }
            catch (IOException) { /* An open preview can retain its disposable scratch files. */ }
            catch (UnauthorizedAccessException) { /* Leave scratch in place for the current user. */ }
        }
    }
}
