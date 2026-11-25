using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Bcf
{
    internal sealed class BcfService
    {
        private const long MaximumArchiveBytes = 512L * 1024 * 1024;
        private const long MaximumEntryBytes = 20L * 1024 * 1024;
        private const long MaximumXmlBytes = 4L * 1024 * 1024;
        private const int MaximumArchiveEntries = 10000;

        private static readonly CultureInfo InvariantCulture =
            CultureInfo.InvariantCulture;

        internal IList<BcfImportRow> ReadImportPreview(
            string filePath,
            IEnumerable<Issue> existingIssues)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("BCF import file path is required.", nameof(filePath));
            }

            if (existingIssues == null)
            {
                throw new ArgumentNullException(nameof(existingIssues));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("The BCF import file was not found.", filePath);
            }

            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length > MaximumArchiveBytes)
            {
                throw new InvalidDataException("The BCF file exceeds the 512 MB size limit.");
            }

            var knownSources = new HashSet<string>(
                existingIssues
                    .Where(issue => issue.SourceType == IssueSourceType.Bcf
                        && !string.IsNullOrWhiteSpace(issue.SourceReference))
                    .Select(issue => GetTopicKey(issue.SourceReference)),
                StringComparer.OrdinalIgnoreCase);
            var rows = new List<BcfImportRow>();

            try
            {
                using (var file = File.OpenRead(filePath))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Read, false))
                {
                    if (archive.Entries.Count > MaximumArchiveEntries)
                    {
                        throw new InvalidDataException(
                            "The BCF archive contains too many entries.");
                    }

                    ValidateArchiveEntries(archive);
                    ValidateVersion(archive);
                    var totalLength = archive.Entries.Sum(entry => entry.Length);
                    if (totalLength > MaximumArchiveBytes)
                    {
                        throw new InvalidDataException(
                            "The uncompressed BCF archive exceeds the 512 MB size limit.");
                    }

                    var topicEntries = archive.Entries
                        .Where(entry => !entry.FullName.EndsWith("/", StringComparison.Ordinal)
                            && entry.FullName.EndsWith(
                                "/markup.bcf",
                                StringComparison.OrdinalIgnoreCase))
                        .OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (topicEntries.Count == 0)
                    {
                        throw new InvalidDataException(
                            "The BCF 2.1 archive does not contain any topic markup files.");
                    }

                    var filesByFolder = archive.Entries.Where(e => !e.FullName.EndsWith("/", StringComparison.Ordinal))
                        .ToLookup(e => Path.GetDirectoryName(e.FullName), StringComparer.OrdinalIgnoreCase);
                    var topicIds = new HashSet<Guid>();
                    Guid? duplicate = null;
                    var rowNumber = 0;
                    foreach (var topicEntry in topicEntries)
                    {
                        rowNumber++;
                        try
                        {
                            var markup = ReadXmlEntry(topicEntry);
                            var topic = Child(markup.Root, "Topic");
                            if (Guid.TryParse((string)topic?.Attribute("Guid"), out var id) && !topicIds.Add(id)) duplicate = id;
                            var row = ReadTopicPreview(archive, topicEntry, markup, rowNumber, knownSources);
                            var fields = new List<string>();
                            foreach (var entry in filesByFolder[Path.GetDirectoryName(topicEntry.FullName)].OrderBy(e => e.FullName, StringComparer.Ordinal))
                            {
                                fields.Add(Path.GetFileName(entry.FullName));
                                using var stream = entry.Open();
                                fields.Add(ContentIdentity.Digest(stream));
                            }
                            row.ContentDigest = Convert.ToBase64String(ContentIdentity.HashFields("bcf-topic-files", fields));
                            rows.Add(row);
                        }
                        catch (Exception exception) when (IsTopicDataError(exception))
                        {
                            rows.Add(new BcfImportRow(
                                rowNumber,
                                topicEntry.FullName,
                                string.Empty,
                                string.Empty,
                                string.Empty,
                                string.Empty,
                                "Invalid - skipped",
                                exception.Message,
                                null,
                                null,
                                new List<byte[]>(),
                                false));
                        }
                    }
                    if (duplicate.HasValue) throw new InvalidDataException("Duplicate BCF topic GUID in archive: " + duplicate);
                }
            }
            catch (XmlException exception)
            {
                throw new InvalidDataException(
                    "The BCF archive contains invalid XML.",
                    exception);
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (IOException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (InvalidOperationException exception)
            {
                throw new InvalidDataException(
                    "The BCF archive could not be read.",
                    exception);
            }

            return rows;
        }

        internal void Export(
            IEnumerable<Issue> issues,
            string filePath,
            Document document,
            IssueImageService imageService,
            out int exportedTopicCount,
            out int exportedViewpointCount,
            out int exportedSnapshotCount,
            out int skippedAttachmentCount)
        {
            Export(
                issues,
                filePath,
                document,
                imageService,
                out exportedTopicCount,
                out exportedViewpointCount,
                out exportedSnapshotCount,
                out skippedAttachmentCount,
                null);
        }

        internal void Export(
            IEnumerable<Issue> issues,
            string filePath,
            Document document,
            IssueImageService imageService,
            out int exportedTopicCount,
            out int exportedViewpointCount,
            out int exportedSnapshotCount,
            out int skippedAttachmentCount,
            Func<Guid, IList<IssueComment>> commentProvider)
        {
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("BCF export file path is required.", nameof(filePath));
            }

            if (imageService == null)
            {
                throw new ArgumentNullException(nameof(imageService));
            }

            var issueList = issues.ToList();
            exportedTopicCount = issueList.Count;
            exportedViewpointCount = 0;
            exportedSnapshotCount = 0;
            skippedAttachmentCount = 0;

            var fullPath = Path.GetFullPath(filePath);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("BCF export file path is invalid.", nameof(filePath));
            }

            Directory.CreateDirectory(directory);
            var temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false))
                {
                    WriteXmlEntry(archive, "bcf.version", writer =>
                    {
                        writer.WriteStartElement("Version");
                        writer.WriteAttributeString("VersionId", "2.1");
                        writer.WriteElementString("DetailedVersion", "2.1");
                        writer.WriteEndElement();
                    });

                    foreach (var issue in issueList)
                    {
                        var comments = commentProvider == null
                            ? null
                            : commentProvider(issue.Id);
                        WriteIssue(
                            archive,
                            issue,
                            document,
                            imageService,
                            comments,
                            ref exportedViewpointCount,
                            ref exportedSnapshotCount,
                            ref skippedAttachmentCount);
                    }
                }

                if (File.Exists(fullPath))
                {
                    File.Replace(temporaryPath, fullPath, null);
                }
                else
                {
                    File.Move(temporaryPath, fullPath);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        private static BcfImportRow ReadTopicPreview(
            ZipArchive archive,
            ZipArchiveEntry markupEntry,
            XDocument markup,
            int rowNumber,
            ISet<string> knownSources)
        {
            var topic = Child(markup.Root, "Topic");
            if (topic == null)
            {
                throw new InvalidDataException("Topic element is missing.");
            }

            Guid topicId;
            var topicGuid = (string)topic.Attribute("Guid");
            if (!Guid.TryParse(topicGuid, out topicId) || topicId == Guid.Empty)
            {
                throw new InvalidDataException("Topic GUID is missing or invalid.");
            }

            topicGuid = topicId.ToString("D");
            var sourceKey = GetTopicKey(topicGuid);
            var title = ChildValue(topic, "Title");
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new InvalidDataException("Topic title is required.");
            }

            var warningDetails = new List<string>();
            var teamMembers = LoadTeamMembersSafe();
            var statusValue = (string)topic.Attribute("TopicStatus");
            var status = ParseStatus(statusValue, warningDetails);
            var priorityValue = ChildValue(topic, "Priority");
            var priority = ParsePriority(priorityValue, warningDetails);
            var rawAssignee = ChildValue(topic, "AssignedTo");
            var assignee = teamMembers != null && !string.IsNullOrWhiteSpace(rawAssignee)
                ? TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, rawAssignee, out _)
                : rawAssignee;
            var description = ChildValue(topic, "Description");
            var rootCause = Loc.RootCauseCanonicalFromInput(ReadPrefixedLabel(topic, "RootCause:"));
            var rawTopicType = ((string)topic.Attribute("TopicType") ?? string.Empty).Trim();
            var issueType = string.Equals(rawTopicType, "Issue", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : Loc.IssueTypeCanonicalFromInput(rawTopicType);
            var issueSubtype = Loc.IssueSubtypeCanonicalFromInput(ReadPrefixedLabel(topic, "Subtype:"));
            DateTime? startDate = null;
            var startDateText = ReadPrefixedLabel(topic, "StartDate:");
            if (DateTime.TryParseExact(
                startDateText,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime parsedStart))
            {
                startDate = parsedStart.Date;
            }

            var visibilityText = ReadPrefixedLabel(topic, "Visibility:");
            var isPublished = !string.Equals(visibilityText, "Draft", StringComparison.OrdinalIgnoreCase);
            var watchers = Issue.ParseWatchersText(ReadPrefixedLabel(topic, "Watchers:"))
                .Select(w => teamMembers != null
                    ? TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, w, out _)
                    : w)
                .Where(w => !string.IsNullOrWhiteSpace(w))
                .ToList();
            var level = ReadPrefixedLabel(topic, "Level:");
            var location = ReadPrefixedLabel(topic, "Location:");

            DateTime? dueDate = null;
            var dueDateText = ChildValue(topic, "DueDate");
            if (!string.IsNullOrWhiteSpace(dueDateText))
            {
                if (DateTime.TryParseExact(
                        dueDateText,
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var parsedDueExact))
                {
                    dueDate = parsedDueExact.Date;
                }
                else if (DateTime.TryParse(
                        dueDateText,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                        out var parsedDueIso))
                {
                    dueDate = parsedDueIso.ToLocalTime().Date;
                }
            }

            var creationAuthor = ChildValue(topic, "CreationAuthor");
            var modifiedAuthor = ChildValue(topic, "ModifiedAuthor");
            var actorFallback = Presentation.Localization.Loc.ResolveActorName();
            var createdBy = !string.IsNullOrWhiteSpace(creationAuthor) ? creationAuthor : actorFallback;
            var updatedBy = !string.IsNullOrWhiteSpace(modifiedAuthor) ? modifiedAuthor : createdBy;
            var closedBy = IssueStatusDisplay.IsClosed(status) ? updatedBy : string.Empty;

            var now = DateTime.UtcNow;
            DateTime? closedAtUtc = IssueStatusDisplay.IsClosed(status) ? now : (DateTime?)null;
            var issue = new Issue(
                ImportIdentity.For("BCF topic", topicGuid),
                title,
                description,
                status,
                priority,
                assignee,
                now, now,
                IssueSourceType.Bcf,
                topicGuid,
                null,
                dueDate,
                level,
                location,
                0,
                rootCause,
                null,
                null,
                null,
                issueType,
                issueSubtype,
                startDate,
                isPublished,
                watchers,
                createdBy: createdBy,
                updatedBy: updatedBy,
                closedBy: closedBy,
                closedAtUtc: closedAtUtc);
            var comments = ReadTopicComments(markup.Root, issue.Id);

            var camera = default(BcfCamera);
            var selectedElements = new List<IssueElementRef>();
            var snapshots = new List<byte[]>();
            var viewpoints = markup.Root
                .Elements()
                .Where(element => string.Equals(
                    element.Name.LocalName,
                    "Viewpoints",
                    StringComparison.Ordinal))
                .ToList();
            foreach (var viewpoint in viewpoints)
            {
                var viewpointFile = ChildValue(viewpoint, "Viewpoint");
                if (!string.IsNullOrWhiteSpace(viewpointFile))
                {
                    var viewpointEntry = FindTopicResource(
                        archive,
                        markupEntry,
                        viewpointFile);
                    if (viewpointEntry == null)
                    {
                        warningDetails.Add("A referenced viewpoint file is missing.");
                    }
                    else
                    {
                        try
                        {
                            var parsedCamera = ReadCamera(viewpointEntry, warningDetails, out var viewpointSelection);
                            if (viewpointSelection != null && viewpointSelection.Count > 0 && selectedElements.Count == 0)
                            {
                                selectedElements.AddRange(viewpointSelection);
                            }

                            if (camera == null)
                            {
                                camera = parsedCamera;
                            }
                            else
                            {
                                warningDetails.Add(
                                    "Only the first BCF camera can be linked to one issue.");
                            }
                        }
                        catch (Exception exception) when (IsTopicDataError(exception))
                        {
                            warningDetails.Add(
                                "A BCF camera was skipped: " + exception.Message);
                        }
                    }
                }

                var snapshotFile = ChildValue(viewpoint, "Snapshot");
                if (!string.IsNullOrWhiteSpace(snapshotFile))
                {
                    var snapshotEntry = FindTopicResource(
                        archive,
                        markupEntry,
                        snapshotFile);
                    if (snapshotEntry == null)
                    {
                        warningDetails.Add("A referenced snapshot file is missing.");
                    }
                    else
                    {
                        try
                        {
                            snapshots.Add(ReadSnapshot(snapshotEntry));
                        }
                        catch (Exception exception) when (IsTopicDataError(exception))
                        {
                            warningDetails.Add(
                                "A BCF snapshot was skipped: " + exception.Message);
                        }
                    }
                }
            }

            if (knownSources.Contains(sourceKey))
            {
                return new BcfImportRow(
                    rowNumber,
                    topicGuid,
                    title,
                    IssueStatusDisplay.GetDisplayName(status),
                    Loc.Priority(priority),
                    assignee,
                    "Duplicate - skipped",
                    "This BCF topic GUID is already present in the issue database.",
                    null,
                    null,
                    new List<byte[]>(),
                    false);
            }

            knownSources.Add(sourceKey);
            if (selectedElements.Count > 0)
            {
                issue.SetElementRefs(selectedElements);
            }
            if (camera != null)
            {
                issue.SetCameraPose(NavisworksSpatialExtractor.BuildCameraPoseFromBcf(
                    camera.PositionX,
                    camera.PositionY,
                    camera.PositionZ,
                    camera.DirectionX,
                    camera.DirectionY,
                    camera.DirectionZ,
                    camera.UpX,
                    camera.UpY,
                    camera.UpZ,
                    camera.IsPerspective,
                    camera.FieldOfViewDegrees,
                    camera.ViewToWorldScale));
            }

            return new BcfImportRow(
                rowNumber,
                topicGuid,
                title,
                IssueStatusDisplay.GetDisplayName(status),
                Loc.Priority(priority),
                assignee,
                "Ready",
                string.Join(Environment.NewLine, warningDetails),
                issue,
                camera,
                snapshots,
                true,
                comments);
        }

        private static void WriteIssue(
            ZipArchive archive,
            Issue issue,
            Document document,
            IssueImageService imageService,
            IList<IssueComment> comments,
            ref int exportedViewpointCount,
            ref int exportedSnapshotCount,
            ref int skippedAttachmentCount)
        {
            var topicId = GetExportTopicId(issue);
            var folder = topicId.ToString("D");
            var savedViewpoint = ResolveViewpoint(document, issue.ViewpointReference);
            BcfCamera camera = null;
            if (savedViewpoint != null)
            {
                try
                {
                    camera = CreateCamera(savedViewpoint.Viewpoint, document.Units);
                }
                catch (Exception exception) when (IsTopicDataError(exception))
                {
                    skippedAttachmentCount++;
                }
            }
            else if (issue.CameraPose != null && issue.CameraPose.IsValid())
            {
                var pose = issue.CameraPose;
                camera = new BcfCamera(
                    pose.PosX,
                    pose.PosY,
                    pose.PosZ,
                    pose.DirX,
                    pose.DirY,
                    pose.DirZ,
                    pose.UpX,
                    pose.UpY,
                    pose.UpZ,
                    pose.IsPerspective,
                    pose.FieldOfViewDegrees,
                    pose.ViewToWorldScale);
            }
            else if (!string.IsNullOrWhiteSpace(issue.ViewpointReference))
            {
                skippedAttachmentCount++;
            }

            var images = imageService.GetIssueImages(issue.Id);
            var existingImages = new List<Tuple<IssueImage, string>>();
            foreach (var image in images)
            {
                var imagePath = imageService.GetImagePath(image);
                if (!File.Exists(imagePath))
                {
                    skippedAttachmentCount++;
                    continue;
                }

                existingImages.Add(Tuple.Create(image, imagePath));
            }

            var viewpointRecords = new List<Tuple<Guid, string, string, string>>();
            if (existingImages.Count > 0)
            {
                foreach (var image in existingImages)
                {
                    var viewpointId = Guid.NewGuid();
                    var viewpointName = "Viewpoint_" + viewpointId.ToString("D") + ".bcfv";
                    var snapshotName = "Snapshot_" + viewpointId.ToString("D") + ".png";
                    viewpointRecords.Add(Tuple.Create(
                        viewpointId,
                        camera == null ? string.Empty : viewpointName,
                        snapshotName,
                        image.Item2));
                }
            }
            else if (camera != null)
            {
                var viewpointId = Guid.NewGuid();
                viewpointRecords.Add(Tuple.Create(
                    viewpointId,
                    "Viewpoint_" + viewpointId.ToString("D") + ".bcfv",
                    string.Empty,
                    string.Empty));
            }

            WriteXmlEntry(archive, folder + "/markup.bcf", writer =>
                WriteMarkup(writer, issue, topicId, comments, viewpointRecords));

            foreach (var record in viewpointRecords)
            {
                if (camera != null)
                {
                    WriteXmlEntry(
                        archive,
                        folder + "/" + record.Item2,
                        writer => WriteCamera(writer, camera, record.Item1, issue.ElementRefs));
                    exportedViewpointCount++;
                }

                if (!string.IsNullOrWhiteSpace(record.Item3))
                {
                    using (var source = File.OpenRead(record.Item4))
                    using (var destination = archive.CreateEntry(
                        folder + "/" + record.Item3,
                        CompressionLevel.Optimal).Open())
                    {
                        source.CopyTo(destination);
                    }

                    exportedSnapshotCount++;
                }
            }
        }

        private static void WriteMarkup(
            XmlWriter writer,
            Issue issue,
            Guid topicId,
            IList<IssueComment> comments,
            IList<Tuple<Guid, string, string, string>> viewpoints)
        {
            writer.WriteStartElement("Markup");
            writer.WriteStartElement("Topic");
            writer.WriteAttributeString("Guid", topicId.ToString("D"));
            writer.WriteAttributeString(
                "TopicType",
                string.IsNullOrWhiteSpace(issue.IssueType) ? "Issue" : issue.IssueType);
            writer.WriteAttributeString("TopicStatus", GetBcfStatus(issue.Status));
            writer.WriteElementString("Title", issue.Title);
            writer.WriteElementString("Priority", issue.Priority.ToString());
            var creationAuthor = !string.IsNullOrWhiteSpace(issue.CreatedBy)
                ? issue.CreatedBy
                : Presentation.Localization.Loc.ResolveActorName();
            var modifiedAuthor = !string.IsNullOrWhiteSpace(issue.UpdatedBy)
                ? issue.UpdatedBy
                : creationAuthor;
            writer.WriteElementString(
                "CreationDate",
                XmlConvert.ToString(issue.CreatedAtUtc, XmlDateTimeSerializationMode.Utc));
            writer.WriteElementString("CreationAuthor", creationAuthor);
            writer.WriteElementString(
                "ModifiedDate",
                XmlConvert.ToString(issue.UpdatedAtUtc, XmlDateTimeSerializationMode.Utc));
            writer.WriteElementString("ModifiedAuthor", modifiedAuthor);
            if (issue.DueDate.HasValue)
            {
                writer.WriteElementString(
                    "DueDate",
                    XmlConvert.ToString(
                        DateTime.SpecifyKind(issue.DueDate.Value.Date, DateTimeKind.Utc),
                        XmlDateTimeSerializationMode.Utc));
            }
            if (!string.IsNullOrWhiteSpace(issue.Assignee))
            {
                writer.WriteElementString("AssignedTo", issue.Assignee);
            }

            if (!string.IsNullOrWhiteSpace(issue.Description))
            {
                writer.WriteElementString("Description", issue.Description);
            }

            if (!string.IsNullOrWhiteSpace(issue.Level))
            {
                writer.WriteElementString("Labels", "Level: " + issue.Level);
            }

            if (!string.IsNullOrWhiteSpace(issue.Location))
            {
                writer.WriteElementString("Labels", "Location: " + issue.Location);
            }

            if (issue.SourceType != IssueSourceType.Manual
                && !string.IsNullOrWhiteSpace(issue.SourceReference))
            {
                writer.WriteElementString(
                    "Labels",
                    issue.SourceType + ": " + issue.SourceReference);
            }

            if (!string.IsNullOrWhiteSpace(issue.RootCause))
            {
                writer.WriteElementString(
                    "Labels",
                    "RootCause: " + issue.RootCause);
            }

            if (!string.IsNullOrWhiteSpace(issue.IssueSubtype))
            {
                writer.WriteElementString(
                    "Labels",
                    "Subtype: " + issue.IssueSubtype);
            }

            if (issue.StartDate.HasValue)
            {
                writer.WriteElementString(
                    "Labels",
                    "StartDate: " + issue.StartDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }

            if (!issue.IsPublished)
            {
                writer.WriteElementString("Labels", "Visibility: Draft");
            }

            if (issue.Watchers != null && issue.Watchers.Count > 0)
            {
                writer.WriteElementString(
                    "Labels",
                    "Watchers: " + issue.WatchersDisplay);
            }

            writer.WriteEndElement();
            if (comments != null)
            {
                foreach (var comment in comments)
                {
                    if (comment == null || string.IsNullOrWhiteSpace(comment.Body))
                    {
                        continue;
                    }

                    writer.WriteStartElement("Comment");
                    writer.WriteAttributeString("Guid", comment.Id.ToString("D"));
                    writer.WriteElementString(
                        "Date",
                        XmlConvert.ToString(comment.CreatedAtUtc, XmlDateTimeSerializationMode.Utc));
                    writer.WriteElementString("Author", comment.Author);
                    writer.WriteElementString("Comment", comment.Body);
                    writer.WriteEndElement();
                }
            }

            foreach (var viewpoint in viewpoints)
            {
                writer.WriteStartElement("Viewpoints");
                writer.WriteAttributeString("Guid", viewpoint.Item1.ToString("D"));
                if (!string.IsNullOrWhiteSpace(viewpoint.Item2))
                {
                    writer.WriteElementString("Viewpoint", viewpoint.Item2);
                }

                if (!string.IsNullOrWhiteSpace(viewpoint.Item3))
                {
                    writer.WriteElementString("Snapshot", viewpoint.Item3);
                }

                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteCamera(
            XmlWriter writer,
            BcfCamera camera,
            Guid viewpointId,
            IReadOnlyList<IssueElementRef> elementRefs = null)
        {
            writer.WriteStartElement("VisualizationInfo");
            writer.WriteAttributeString("Guid", viewpointId.ToString("D"));
            writer.WriteStartElement("Components");
            var selectionItems = elementRefs == null
                ? new List<IssueElementRef>()
                : elementRefs.Where(r => r != null && r.HasIdentity).ToList();
            if (selectionItems.Count > 0)
            {
                writer.WriteStartElement("Selection");
                foreach (var elem in selectionItems)
                {
                    var authoringId = !string.IsNullOrWhiteSpace(elem.RevitUniqueId)
                        ? elem.RevitUniqueId.Trim()
                        : elem.RevitElementId.Value.ToString(InvariantCulture);
                    writer.WriteStartElement("Component");
                    writer.WriteAttributeString("OriginatingSystem", "Autodesk Revit");
                    writer.WriteAttributeString("AuthoringToolId", authoringId);
                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
            }

            writer.WriteStartElement("Visibility");
            writer.WriteAttributeString("DefaultVisibility", "true");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteStartElement(
                camera.IsPerspective ? "PerspectiveCamera" : "OrthogonalCamera");
            WritePoint(writer, "CameraViewPoint", camera.PositionX, camera.PositionY, camera.PositionZ);
            WritePoint(
                writer,
                "CameraDirection",
                camera.DirectionX,
                camera.DirectionY,
                camera.DirectionZ);
            WritePoint(writer, "CameraUpVector", camera.UpX, camera.UpY, camera.UpZ);
            if (camera.IsPerspective)
            {
                WriteNumberElement(
                    writer,
                    "FieldOfView",
                    Math.Max(45.0, Math.Min(60.0, camera.FieldOfViewDegrees)));
            }
            else
            {
                WriteNumberElement(
                    writer,
                    "ViewToWorldScale",
                    camera.ViewToWorldScale);
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static BcfCamera ReadCamera(
            ZipArchiveEntry entry,
            IList<string> warnings,
            out IList<IssueElementRef> selectedElements)
        {
            selectedElements = new List<IssueElementRef>();
            var document = ReadXmlEntry(entry);
            var root = document.Root;
            if (root == null
                || !string.Equals(
                    root.Name.LocalName,
                    "VisualizationInfo",
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "The viewpoint XML does not contain VisualizationInfo.");
            }

            var components = Child(root, "Components");
            var selection = Child(components, "Selection");
            if (selection != null)
            {
                foreach (var comp in selection.Elements().Where(e =>
                    string.Equals(e.Name.LocalName, "Component", StringComparison.Ordinal)))
                {
                    var authoringId = ((string)comp.Attribute("AuthoringToolId") ?? string.Empty).Trim();
                    var ifcGuid = ((string)comp.Attribute("IfcGuid") ?? string.Empty).Trim();
                    var token = authoringId.Length > 0 ? authoringId : ifcGuid;
                    if (token.Length == 0)
                    {
                        continue;
                    }

                    if (long.TryParse(token, NumberStyles.Integer, InvariantCulture, out var numericId)
                        && numericId > 0)
                    {
                        selectedElements.Add(new IssueElementRef
                        {
                            Role = "Primary",
                            RevitElementId = numericId
                        });
                    }
                    else
                    {
                        selectedElements.Add(new IssueElementRef
                        {
                            Role = "Primary",
                            RevitUniqueId = token
                        });
                    }
                }
            }

            var visibility = Child(components, "Visibility");
            var defaultVisibility = visibility == null
                ? null
                : (string)visibility.Attribute("DefaultVisibility");
            if (Child(visibility, "Exceptions") != null
                || string.Equals(
                    defaultVisibility,
                    "false",
                    StringComparison.OrdinalIgnoreCase)
                || Child(components, "Coloring") != null)
            {
                warnings.Add(
                    "BCF visibility overrides or coloring were not imported; only camera and selection were applied.");
            }

            if (Child(root, "ClippingPlanes") != null
                || Child(root, "Lines") != null
                || root.Elements().Any(element => string.Equals(
                    element.Name.LocalName,
                    "Bitmap",
                    StringComparison.Ordinal)))
            {
                warnings.Add(
                    "BCF clipping planes, markup, or bitmap annotations were not imported.");
            }

            var perspective = Child(root, "PerspectiveCamera");
            var orthogonal = Child(root, "OrthogonalCamera");
            if (perspective == null && orthogonal == null)
            {
                throw new InvalidDataException(
                    "The viewpoint does not contain a supported camera.");
            }

            var cameraNode = perspective ?? orthogonal;
            var position = ReadVector(Child(cameraNode, "CameraViewPoint"));
            var direction = ReadVector(Child(cameraNode, "CameraDirection"));
            var up = ReadVector(Child(cameraNode, "CameraUpVector"));
            ValidateCameraVectors(direction, up);

            var isPerspective = perspective != null;
            var fieldOfView = isPerspective
                ? ReadFiniteNumber(cameraNode, "FieldOfView")
                : 45.0;
            var viewToWorldScale = isPerspective
                ? 1.0
                : ReadFiniteNumber(cameraNode, "ViewToWorldScale");
            if (isPerspective && (fieldOfView < 0 || fieldOfView > 180))
            {
                throw new InvalidDataException("The camera field of view is invalid.");
            }

            if (!isPerspective && viewToWorldScale <= 0)
            {
                throw new InvalidDataException("The orthogonal camera scale must be positive.");
            }

            return new BcfCamera(
                position.Item1,
                position.Item2,
                position.Item3,
                direction.Item1,
                direction.Item2,
                direction.Item3,
                up.Item1,
                up.Item2,
                up.Item3,
                isPerspective,
                fieldOfView,
                viewToWorldScale);
        }

        private static BcfCamera CreateCamera(Viewpoint viewpoint, Units units)
        {
            var position = viewpoint.Position;
            var rotation = viewpoint.Rotation;
            var direction = Rotate(rotation, 0, 0, -1);
            var up = Rotate(rotation, 0, 1, 0);
            var scale = GetMetersPerUnit(units);
            var perspective = viewpoint.Projection == ViewpointProjection.Perspective;
            var fieldOfView = perspective
                ? viewpoint.HeightField * 180.0 / Math.PI
                : 45.0;
            var viewToWorldScale = perspective
                ? 1.0
                : viewpoint.HeightField * scale;

            return new BcfCamera(
                position.X * scale,
                position.Y * scale,
                position.Z * scale,
                direction.Item1,
                direction.Item2,
                direction.Item3,
                up.Item1,
                up.Item2,
                up.Item3,
                perspective,
                fieldOfView,
                viewToWorldScale);
        }

        internal static Viewpoint CreateNavisworksViewpoint(
            Document document,
            BcfCamera camera)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (camera == null)
            {
                throw new ArgumentNullException(nameof(camera));
            }

            if (document.ActiveView == null)
            {
                throw new InvalidOperationException(
                    "Navisworks does not have an active view for BCF viewpoint import.");
            }

            var direction = Normalize(
                camera.DirectionX,
                camera.DirectionY,
                camera.DirectionZ);
            var up = Normalize(camera.UpX, camera.UpY, camera.UpZ);
            var right = Normalize(
                direction.Item2 * up.Item3 - direction.Item3 * up.Item2,
                direction.Item3 * up.Item1 - direction.Item1 * up.Item3,
                direction.Item1 * up.Item2 - direction.Item2 * up.Item1);
            up = Normalize(
                right.Item2 * direction.Item3 - right.Item3 * direction.Item2,
                right.Item3 * direction.Item1 - right.Item1 * direction.Item3,
                right.Item1 * direction.Item2 - right.Item2 * direction.Item1);

            var rotation = CreateRotation(
                right,
                up,
                Tuple.Create(
                    -direction.Item1,
                    -direction.Item2,
                    -direction.Item3));
            var viewpoint = document.ActiveView.CreateViewpointCopy();
            var scale = 1.0 / GetMetersPerUnit(document.Units);
            viewpoint.Position = new Point3D(
                camera.PositionX * scale,
                camera.PositionY * scale,
                camera.PositionZ * scale);
            viewpoint.Rotation = rotation;
            viewpoint.Projection = camera.IsPerspective
                ? ViewpointProjection.Perspective
                : ViewpointProjection.Orthographic;
            viewpoint.HeightField = camera.IsPerspective
                ? Math.Max(45.0, Math.Min(60.0, camera.FieldOfViewDegrees))
                    * Math.PI / 180.0
                : camera.ViewToWorldScale * scale;
            viewpoint.AspectRatio = 16.0 / 9.0;
            return viewpoint;
        }

        private static void WritePoint(
            XmlWriter writer,
            string name,
            double x,
            double y,
            double z)
        {
            writer.WriteStartElement(name);
            WriteNumberElement(writer, "X", x);
            WriteNumberElement(writer, "Y", y);
            WriteNumberElement(writer, "Z", z);
            writer.WriteEndElement();
        }

        private static void WriteNumberElement(
            XmlWriter writer,
            string name,
            double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new InvalidDataException(
                    "The viewpoint contains a non-finite camera value.");
            }

            writer.WriteElementString(
                name,
                XmlConvert.ToString(value));
        }

        private static Tuple<double, double, double> ReadVector(XElement element)
        {
            if (element == null)
            {
                throw new InvalidDataException("A camera vector is missing.");
            }

            return Tuple.Create(
                ReadFiniteNumber(element, "X"),
                ReadFiniteNumber(element, "Y"),
                ReadFiniteNumber(element, "Z"));
        }

        private static double ReadFiniteNumber(XElement parent, string name)
        {
            var value = ChildValue(parent, name);
            double result;
            if (!double.TryParse(
                value,
                NumberStyles.Float,
                InvariantCulture,
                out result)
                || double.IsNaN(result)
                || double.IsInfinity(result))
            {
                throw new InvalidDataException(
                    "Camera value '" + name + "' is missing or invalid.");
            }

            return result;
        }

        private static void ValidateCameraVectors(
            Tuple<double, double, double> direction,
            Tuple<double, double, double> up)
        {
            var directionLength = Length(direction);
            var upLength = Length(up);
            if (directionLength < 1e-12 || upLength < 1e-12)
            {
                throw new InvalidDataException(
                    "Camera direction and up vectors must be non-zero.");
            }

            var cross = Tuple.Create(
                direction.Item2 * up.Item3 - direction.Item3 * up.Item2,
                direction.Item3 * up.Item1 - direction.Item1 * up.Item3,
                direction.Item1 * up.Item2 - direction.Item2 * up.Item1);
            if (Length(cross) < 1e-10 * directionLength * upLength)
            {
                throw new InvalidDataException(
                    "Camera direction and up vectors cannot be parallel.");
            }
        }

        private static double Length(Tuple<double, double, double> vector)
        {
            return Math.Sqrt(
                vector.Item1 * vector.Item1
                + vector.Item2 * vector.Item2
                + vector.Item3 * vector.Item3);
        }

        private static Tuple<double, double, double> Normalize(
            double x,
            double y,
            double z)
        {
            var length = Math.Sqrt(x * x + y * y + z * z);
            if (length < 1e-12 || double.IsNaN(length) || double.IsInfinity(length))
            {
                throw new InvalidDataException("The BCF camera orientation is invalid.");
            }

            return Tuple.Create(x / length, y / length, z / length);
        }

        private static Rotation3D CreateRotation(
            Tuple<double, double, double> xAxis,
            Tuple<double, double, double> yAxis,
            Tuple<double, double, double> zAxis)
        {
            var m00 = xAxis.Item1;
            var m01 = yAxis.Item1;
            var m02 = zAxis.Item1;
            var m10 = xAxis.Item2;
            var m11 = yAxis.Item2;
            var m12 = zAxis.Item2;
            var m20 = xAxis.Item3;
            var m21 = yAxis.Item3;
            var m22 = zAxis.Item3;
            double x;
            double y;
            double z;
            double w;
            var trace = m00 + m11 + m22;
            if (trace > 0)
            {
                var s = Math.Sqrt(trace + 1.0) * 2.0;
                w = 0.25 * s;
                x = (m21 - m12) / s;
                y = (m02 - m20) / s;
                z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                var s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                w = (m21 - m12) / s;
                x = 0.25 * s;
                y = (m01 + m10) / s;
                z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                var s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                w = (m02 - m20) / s;
                x = (m01 + m10) / s;
                y = 0.25 * s;
                z = (m12 + m21) / s;
            }
            else
            {
                var s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                w = (m10 - m01) / s;
                x = (m02 + m20) / s;
                y = (m12 + m21) / s;
                z = 0.25 * s;
            }

            var length = Math.Sqrt(x * x + y * y + z * z + w * w);
            return new Rotation3D(x / length, y / length, z / length, w / length);
        }

        private static Tuple<double, double, double> Rotate(
            Rotation3D rotation,
            double x,
            double y,
            double z)
        {
            var qx = rotation.A;
            var qy = rotation.B;
            var qz = rotation.C;
            var qw = rotation.D;
            var tx = 2.0 * (qy * z - qz * y);
            var ty = 2.0 * (qz * x - qx * z);
            var tz = 2.0 * (qx * y - qy * x);
            return Tuple.Create(
                x + qw * tx + qy * tz - qz * ty,
                y + qw * ty + qz * tx - qx * tz,
                z + qw * tz + qx * ty - qy * tx);
        }

        private static double GetMetersPerUnit(Units units)
        {
            switch (units)
            {
                case Units.Meters: return 1.0;
                case Units.Centimeters: return 0.01;
                case Units.Millimeters: return 0.001;
                case Units.Feet: return 0.3048;
                case Units.Inches: return 0.0254;
                case Units.Yards: return 0.9144;
                case Units.Kilometers: return 1000.0;
                case Units.Miles: return 1609.344;
                case Units.Micrometers: return 0.000001;
                case Units.Mils: return 0.0000254;
                case Units.Microinches: return 0.0000000254;
                default:
                    throw new InvalidDataException(
                        "The Navisworks model uses an unsupported measurement unit.");
            }
        }

        private static SavedViewpoint ResolveViewpoint(Document document, string reference)
        {
            if (document == null || string.IsNullOrWhiteSpace(reference))
            {
                return null;
            }

            Guid viewpointId;
            if (!Guid.TryParse(reference, out viewpointId))
            {
                return null;
            }

            return document.SavedViewpoints.ResolveGuid(viewpointId) as SavedViewpoint;
        }

        private static Guid GetExportTopicId(Issue issue)
        {
            Guid topicId;
            return issue.SourceType == IssueSourceType.Bcf
                && Guid.TryParse(issue.SourceReference, out topicId)
                    ? topicId
                    : issue.Id;
        }

        private static string GetBcfStatus(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.InProgress: return "In Progress";
                case IssueStatus.Pending: return "Pending";
                case IssueStatus.InReview: return "In Review";
                case IssueStatus.Closed: return "Closed";
                default: return "Open";
            }
        }

        private static IssueStatus ParseStatus(
            string value,
            IList<string> warnings)
        {
            IssueStatus parsed;
            if (IssueStatusDisplay.TryParseFlexible(value, out parsed))
            {
                return parsed;
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                warnings.Add("Unknown BCF status was imported as Open.");
            }

            return IssueStatus.Open;
        }

        private static IssuePriority ParsePriority(
            string value,
            IList<string> warnings)
        {
            if (string.Equals(value, "Critical", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase))
            {
                return IssuePriority.Critical;
            }

            if (string.Equals(value, "High", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "2", StringComparison.OrdinalIgnoreCase))
            {
                return IssuePriority.High;
            }

            if (string.Equals(value, "Low", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "4", StringComparison.OrdinalIgnoreCase))
            {
                return IssuePriority.Low;
            }

            if (!string.IsNullOrWhiteSpace(value)
                && !string.Equals(value, "Normal", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value, "3", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add("Unknown BCF priority was imported as Normal.");
            }

            return IssuePriority.Normal;
        }

        private static void ValidateVersion(ZipArchive archive)
        {
            var versionEntry = archive.GetEntry("bcf.version");
            if (versionEntry == null)
            {
                throw new InvalidDataException(
                    "The BCF archive is missing the bcf.version file.");
            }

            var version = ReadXmlEntry(versionEntry);
            var versionId = version.Root == null
                ? null
                : (string)version.Root.Attribute("VersionId");
            if (!string.Equals(versionId, "2.1", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Only BCF version 2.1 is supported.");
            }
        }

        private static void ValidateArchiveEntries(ZipArchive archive)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName;
                if (string.IsNullOrWhiteSpace(name)
                    || name.StartsWith("/", StringComparison.Ordinal)
                    || name.Contains("\\")
                    || name.Split('/').Any(segment => segment == ".."))
                {
                    throw new InvalidDataException(
                        "The BCF archive contains an unsafe entry path.");
                }

                if (!names.Add(name))
                {
                    throw new InvalidDataException(
                        "The BCF archive contains duplicate entry names.");
                }

                if (entry.Length > MaximumEntryBytes)
                {
                    throw new InvalidDataException(
                        "The BCF archive contains an entry larger than 20 MB.");
                }
            }
        }

        private static XDocument ReadXmlEntry(ZipArchiveEntry entry)
        {
            if (entry.Length > MaximumXmlBytes)
            {
                throw new InvalidDataException(
                    "A BCF XML entry exceeds the 4 MB size limit.");
            }

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumXmlBytes,
                IgnoreComments = true
            };
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, settings))
            {
                return XDocument.Load(reader);
            }
        }

        private static byte[] ReadSnapshot(ZipArchiveEntry entry)
        {
            if (entry.Length > MaximumEntryBytes)
            {
                throw new InvalidDataException(
                    "A BCF snapshot exceeds the 20 MB size limit.");
            }

            using (var source = entry.Open())
            using (var destination = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (destination.Length + read > MaximumEntryBytes)
                    {
                        throw new InvalidDataException(
                            "A BCF snapshot expands beyond the 20 MB size limit.");
                    }

                    destination.Write(buffer, 0, read);
                }

                var bytes = destination.ToArray();
                if (bytes.Length < 24
                    || bytes[0] != 137
                    || bytes[1] != 80
                    || bytes[2] != 78
                    || bytes[3] != 71
                    || bytes[12] != 73
                    || bytes[13] != 72
                    || bytes[14] != 68
                    || bytes[15] != 82)
                {
                    throw new InvalidDataException(
                        "A BCF snapshot is not a PNG image.");
                }

                var width = ReadPngDimension(bytes, 16);
                var height = ReadPngDimension(bytes, 20);
                if (width <= 0
                    || height <= 0
                    || width > 16384
                    || height > 16384
                    || (long)width * height > 40000000)
                {
                    throw new InvalidDataException(
                        "A BCF snapshot has unsupported image dimensions.");
                }

                return bytes;
            }
        }

        private static int ReadPngDimension(byte[] bytes, int offset)
        {
            return (bytes[offset] << 24)
                | (bytes[offset + 1] << 16)
                | (bytes[offset + 2] << 8)
                | bytes[offset + 3];
        }

        private static ZipArchiveEntry FindTopicResource(
            ZipArchive archive,
            ZipArchiveEntry markupEntry,
            string resourceName)
        {
            if (string.IsNullOrWhiteSpace(resourceName)
                || resourceName.Contains("/")
                || resourceName.Contains("\\")
                || resourceName == "."
                || resourceName == "..")
            {
                throw new InvalidDataException(
                    "A BCF topic contains an invalid resource file name.");
            }

            return archive.GetEntry(GetTopicFolder(markupEntry.FullName) + "/" + resourceName);
        }

        private static string GetTopicFolder(string markupPath)
        {
            var separator = markupPath.IndexOf('/');
            if (separator <= 0
                || !string.Equals(
                    markupPath.Substring(separator + 1),
                    "markup.bcf",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "A BCF topic markup file must be inside a GUID folder.");
            }

            var folder = markupPath.Substring(0, separator);
            Guid topicFolderId;
            if (!Guid.TryParse(folder, out topicFolderId) || topicFolderId == Guid.Empty)
            {
                throw new InvalidDataException(
                    "A BCF topic markup file must be inside a GUID folder.");
            }

            return folder;
        }

        private static XElement Child(XElement element, string localName)
        {
            return element == null
                ? null
                : element.Elements().FirstOrDefault(child =>
                    string.Equals(child.Name.LocalName, localName, StringComparison.Ordinal));
        }

        private static string ChildValue(XElement element, string localName)
        {
            var child = Child(element, localName);
            return child == null ? string.Empty : child.Value.Trim();
        }

        private static string ReadPrefixedLabel(XElement topic, string prefix)
        {
            if (topic == null || string.IsNullOrEmpty(prefix))
            {
                return string.Empty;
            }

            foreach (var label in topic.Elements().Where(e =>
                string.Equals(e.Name.LocalName, "Labels", StringComparison.Ordinal)))
            {
                var text = label.Value == null ? string.Empty : label.Value.Trim();
                if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return text.Substring(prefix.Length).Trim();
                }
            }

            return string.Empty;
        }

        private static IList<IssueComment> ReadTopicComments(XElement markupRoot, Guid issueId)
        {
            var result = new List<IssueComment>();
            if (markupRoot == null || issueId == Guid.Empty)
            {
                return result;
            }

            foreach (var element in markupRoot.Elements().Where(e =>
                string.Equals(e.Name.LocalName, "Comment", StringComparison.Ordinal)))
            {
                var body = ChildValue(element, "Comment");
                if (string.IsNullOrWhiteSpace(body))
                {
                    continue;
                }

                var author = ChildValue(element, "Author");
                var dateText = ChildValue(element, "Date");
                DateTime parsedDate;
                var createdAtUtc = !string.IsNullOrWhiteSpace(dateText)
                    && DateTime.TryParse(
                        dateText,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                        out parsedDate)
                    ? DateTime.SpecifyKind(parsedDate, DateTimeKind.Utc)
                    : DateTime.UtcNow;

                Guid? legacy = null;
                Guid commentId;
                var declared = (string)element.Attribute("Guid");
                if (string.IsNullOrEmpty(declared))
                {
                    var ordinal = result.Count.ToString(InvariantCulture);
                    legacy = ImportIdentity.For(issueId.ToString("D"), "comment " + ordinal + body);
                    commentId = ContentIdentity.Id("bcf-comment", issueId.ToString("D"), ordinal, author ?? "", body);
                }
                else if (!Guid.TryParse(declared, out commentId) || commentId == Guid.Empty)
                    throw new InvalidDataException("Invalid BCF comment GUID.");
                if (result.Any(c => c.Id == commentId)) throw new InvalidDataException("Duplicate BCF comment GUID.");
                result.Add(new IssueComment(commentId, issueId, string.IsNullOrWhiteSpace(author) ? "BCF" : author, body, createdAtUtc, legacy));
            }

            return result;
        }

        private static IList<TeamMemberEntry> LoadTeamMembersSafe()
        {
            try
            {
                return TeamDirectoryService.Load()?.Members;
            }
            catch
            {
                return null;
            }
        }

        private static string GetTopicKey(string reference)
        {
            Guid topicId;
            return Guid.TryParse(reference, out topicId)
                ? topicId.ToString("D")
                : (reference ?? string.Empty).Trim();
        }

        private static bool IsTopicDataError(Exception exception)
        {
            return exception is XmlException
                || exception is InvalidDataException
                || exception is IOException
                || exception is ArgumentException
                || exception is InvalidOperationException
                || exception is UnauthorizedAccessException
                || exception is NotSupportedException
                || exception is OverflowException;
        }

        private static void WriteXmlEntry(
            ZipArchive archive,
            string name,
            Action<XmlWriter> write)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            var settings = new XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(false),
                Indent = true,
                CloseOutput = false
            };
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, settings))
            {
                write(writer);
            }
        }
    }
}
