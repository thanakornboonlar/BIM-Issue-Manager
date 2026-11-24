using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerCreateIssueFromClash",
        "BIMI",
        DisplayName = "Create BIM Issue"
    )]
    public sealed class BIMIssueManagerClashActionPlugin : ClashResultActionPlugin
    {
        public override bool CanExecute(SavedItem item)
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            var clashItem = item as IClashResult;

            return clashItem != null
                && item != null
                && item.Guid != Guid.Empty
                && document != null
                && !string.IsNullOrWhiteSpace(document.FileName)
                && ClashIntegrationService.FindContainingTest(item) != null;
        }

        public override void BeginExecute()
        {
        }

        public override bool ExecuteAction(SavedItem item)
        {
            var clashItem = item as IClashResult;
            if (clashItem == null || item == null)
            {
                throw new ArgumentException(
                    "A clash result or clash group must be selected.",
                    nameof(item));
            }

            Loc.EnsureInitialized();
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || string.IsNullOrWhiteSpace(document.FileName))
            {
                MessageBox.Show(
                    Loc.Text(
                        "Save the Navisworks document before creating an issue from a clash.",
                        "กรุณาบันทึกเอกสาร Navisworks ก่อนสร้างปัญหาจากการชน (Clash)"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return false;
            }

            var test = ClashIntegrationService.FindContainingTest(item);
            if (test == null)
            {
                MessageBox.Show(
                    Loc.Text(
                        "The source clash test could not be identified.",
                        "ไม่สามารถระบุ Clash Test ต้นทางได้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            if (test.Guid == Guid.Empty || item.Guid == Guid.Empty)
            {
                MessageBox.Show(
                    Loc.Text(
                        "Navisworks did not provide a stable identifier for this clash result.",
                        "Navisworks ไม่มีตัวระบุถาวร (Identifier) สำหรับผล Clash นี้"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            var sourceReference = ClashIntegrationService.BuildSourceReference(test, item);
            var legacyReference = ClashIntegrationService.BuildLegacyClashReference(test, item);
            var createdIssueId = Guid.Empty;

            try
            {
                var paneDatabase = BIMIssueManagerDockPanePlugin.DatabaseFor(document.FileName);
                using var ownedDatabase = paneDatabase == null ? BIMIssueManagerPlugin.CreateIssueDatabase(document.FileName) : null;
                var database = paneDatabase ?? ownedDatabase;
                database.EnsureWritable();
                var pending = database.GetAll().FirstOrDefault(i => i.SourceType == IssueSourceType.Clash &&
                    (i.SourceReference == sourceReference || (item is ClashResultGroup && i.SourceReference == legacyReference)));
                if (pending != null && !ClashImportRecovery.IsPending(database, pending))
                {
                    ShowDuplicateMessage();
                    return false;
                }

                var deletedTombstone = pending == null
                    ? database.FindDeletedSourceTombstone(IssueSourceType.Clash, sourceReference)
                    : null;
                if (deletedTombstone != null && !ConfirmRecreateDeletedClashIssue(deletedTombstone))
                {
                    return false;
                }

                var group = item as ClashResultGroup;
                var isGroup = group != null;
                var childCount = isGroup ? ClashIntegrationService.CountGroupClashes(group) : 0;

                var title = string.IsNullOrWhiteSpace(item.DisplayName)
                    ? (isGroup
                        ? Loc.Text("Clash group", "กลุ่ม Clash")
                        : Loc.Text("Clash issue", "ปัญหา Clash"))
                    : item.DisplayName;

                var level = string.Empty;
                var location = string.Empty;
                var propertyReadErrors = new List<string>();
                ClashIntegrationService.GetClashGridData(
                    document,
                    clashItem,
                    out level,
                    out location,
                    propertyReadErrors);
                ShowClashPropertyWarnings(level, location, propertyReadErrors);

                var assignee = clashItem.AssignedTo != null
                    && clashItem.AssignedTo.Assigned
                    && !string.IsNullOrWhiteSpace(clashItem.AssignedTo.DisplayName)
                    ? clashItem.AssignedTo.DisplayName.Trim()
                    : null;

                ClashHighlightService.TryGetClashCenter(
                    clashItem,
                    out double? pinX,
                    out double? pinY,
                    out double? pinZ);
                NavisworksSpatialExtractor.TryConvertPointToMeters(
                    document,
                    pinX,
                    pinY,
                    pinZ,
                    out double? pinMetersX,
                    out double? pinMetersY,
                    out double? pinMetersZ);
                var clashCoordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(database);
                var clashViewpoint = ClashIntegrationService.GetClashViewpoint(document, clashItem);
                var clashCamera = NavisworksSpatialExtractor.ExtractCameraPose(
                    document,
                    clashViewpoint,
                    pinMetersX,
                    pinMetersY,
                    pinMetersZ,
                    ClashHighlightService.GetPreferredBounds(clashItem));
                var clashElementRefs = NavisworksSpatialExtractor.ExtractFromClashResult(clashItem);

                ClashIntegrationService.ResolveIssueTypeAndSubtype(
                    test,
                    out string clashIssueType,
                    out string clashIssueSubtype);

                var draft = new Issue(
                    title,
                    ClashIntegrationService.BuildClashDescription(test, clashItem, isGroup, childCount),
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    assignee: assignee,
                    sourceType: IssueSourceType.Clash,
                    sourceReference: sourceReference,
                    level: level,
                    location: location,
                    pinX: pinX,
                    pinY: pinY,
                    pinZ: pinZ,
                    issueType: clashIssueType,
                    issueSubtype: clashIssueSubtype,
                    coordinateMode: clashCoordMode,
                    pinMetersX: pinMetersX,
                    pinMetersY: pinMetersY,
                    pinMetersZ: pinMetersZ,
                    cameraPose: clashCamera,
                    elementRefs: clashElementRefs);

                var existingIssues = database.GetAll();
                var dirMemberNames = (TeamDirectoryService.Load().Members ?? new List<TeamMemberEntry>())
                    .Select(m => m?.DisplayName)
                    .Where(n => !string.IsNullOrWhiteSpace(n));
                var knownMembers = Issue.NormalizeWatchers(
                    existingIssues.Select(i => i.Assignee)
                        .Concat(existingIssues.SelectMany(i => i.Watchers ?? Array.Empty<string>()))
                        .Concat(dirMemberNames));
                var activeCustomFields = database.GetCustomFieldDefinitions(activeOnly: true);
                var attachmentService = new IssueAttachmentService(database);

                using (var dialog = new IssueEditorForm(
                    pending ?? draft,
                    true,
                    document.FileName,
                    template: null,
                    knownWatchers: knownMembers,
                    customFields: activeCustomFields,
                    attachmentService: attachmentService))
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return false;
                    }

                    Infrastructure.Viewpoints.DocumentRecovery.Key(database, document);
                    Bitmap snapshot;
                    try
                    {
                        snapshot = ClashIntegrationService.CaptureClashSnapshot(document, clashItem);
                    }
                    catch (Exception exception) when (ClashIntegrationService.IsImageOperationError(exception))
                    {
                        ShowSnapshotError(exception);
                        return false;
                    }

                    using (snapshot)
                    {
                        using var operation = database.BeginWrite();
                        Infrastructure.Viewpoints.DocumentRecovery.Key(database, document);
                        var issue = pending ?? dialog.ResultIssue;
                        if (pending == null && !database.AddFromSource(
                            issue,
                            ClashImportRecovery.Intent(clashItem, true, dialog.CapturedSnapshots.Count),
                            deletedTombstone != null))
                        {
                            ShowDuplicateMessage();
                            return false;
                        }

                        createdIssueId = issue.Id;

                        var imageService = new IssueImageService(database);
                        var imageFailures = new List<string>();
                        for (var index = 0; index < dialog.CapturedSnapshots.Count; index++)
                        {
                            try
                            {
                                imageService.AddSnapshot(
                                    issue.Id,
                                    dialog.CapturedSnapshots[index], ClashImportRecovery.Snapshot(issue.Id, index));
                            }
                            catch (Exception exception) when (ClashIntegrationService.IsImageOperationError(exception))
                            {
                                imageFailures.Add(
                                    Loc.Text("Captured view ", "มุมมองที่จับภาพ ")
                                        + (index + 1)
                                        + ": "
                                        + exception.Message);
                            }
                        }

                        if (imageFailures.Count > 0)
                        {
                            ShowSelectedImageSaveError(imageFailures);
                        }

                        if (dialog.PendingAttachmentPaths != null && dialog.PendingAttachmentPaths.Count > 0)
                        {
                            var attachmentErrors = new List<string>();
                            foreach (var attachPath in dialog.PendingAttachmentPaths)
                            {
                                try
                                {
                                    attachmentService.AddAttachment(issue.Id, attachPath);
                                }
                                catch (Exception ex) when (ClashIntegrationService.IsImageOperationError(ex)
                                    || ex is InvalidDataException)
                                {
                                    attachmentErrors.Add(Path.GetFileName(attachPath) + ": " + ex.Message);
                                }
                            }

                            if (attachmentErrors.Count > 0)
                            {
                                MessageBox.Show(
                                    string.Join(Environment.NewLine, attachmentErrors),
                                    Loc.Get("Common.AppTitle"),
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                            }
                        }

                        var remaining = ClashImportRecovery.Resume(database, document, clashItem, issue, dialog.CapturedViewpoint, snapshot);
                        if (remaining.Count > 0)
                            MessageBox.Show("Issue saved. Pending steps:" + Environment.NewLine + string.Join(Environment.NewLine, remaining),
                                Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            catch (DbException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (BadImageFormatException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (FileLoadException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidDataException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (IOException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidOperationException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (Exception exception)
            {
                ShowUnexpectedError(exception);
                return false;
            }

            BIMIssueManagerPlugin.OpenIssueManager(toggleIfVisible: false, selectIssueId: createdIssueId);
            BIMIssueManagerDockPanePlugin.SelectIssueFromPin(createdIssueId);
            return true;
        }

        public override void EndExecute()
        {
        }

        public override bool SupportsMultipleItems()
        {
            return false;
        }

        private static void ShowClashPropertyWarnings(
            string level,
            string location,
            IList<string> propertyReadErrors)
        {
            var missingProperties = new List<string>();
            if (string.IsNullOrWhiteSpace(level))
            {
                missingProperties.Add(Loc.Text("Level", "ชั้น (Level)"));
            }

            if (string.IsNullOrWhiteSpace(location))
            {
                missingProperties.Add(Loc.Text("Grid Intersection", "จุดตัดกริด (Grid Intersection)"));
            }

            if (missingProperties.Count == 0)
            {
                return;
            }

            var joinedProperties = string.Join(Loc.Text(" and ", " และ "), missingProperties);
            var message = Loc.TextFormat(
                "Navisworks could not determine {0} for this clash. You can enter these values in the issue form.",
                "Navisworks ไม่สามารถอ่านค่า {0} สำหรับ Clash นี้ได้ คุณสามารถกรอกค่าเหล่านี้ในฟอร์มปัญหาได้ภายหลัง",
                joinedProperties);
            if (propertyReadErrors.Count > 0)
            {
                message += Environment.NewLine
                    + string.Join(
                        Environment.NewLine,
                        propertyReadErrors.Distinct(StringComparer.Ordinal).Take(3));
            }

            MessageBox.Show(
                message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static bool ConfirmRecreateDeletedClashIssue(Domain.DeletedIssueTombstone tombstone)
        {
            var previousLabel = string.IsNullOrWhiteSpace(tombstone.DisplayId)
                ? tombstone.Title
                : string.IsNullOrWhiteSpace(tombstone.Title)
                    ? tombstone.DisplayId
                    : tombstone.DisplayId + ": " + tombstone.Title;
            var message = string.IsNullOrWhiteSpace(previousLabel)
                ? Loc.Text(
                    "An issue from this clash was previously deleted. Do you want to create a new issue?",
                    "ประเด็นจาก Clash นี้เคยถูกลบไปแล้ว ต้องการสร้างเป็นประเด็นใหม่หรือไม่?")
                : Loc.TextFormat(
                    "An issue from this clash was previously deleted ({0}).{1}Do you want to create a new issue?",
                    "ประเด็นจาก Clash นี้เคยถูกลบไปแล้ว ({0}){1}ต้องการสร้างเป็นประเด็นใหม่หรือไม่?",
                    previousLabel,
                    Environment.NewLine);
            return MessageBox.Show(
                message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private static void ShowDuplicateMessage()
        {
            MessageBox.Show(
                Loc.Text(
                    "This clash result has already been added as an issue.",
                    "ผล Clash นี้ถูกเพิ่มเป็นปัญหาไว้แล้ว"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static void ShowSnapshotError(Exception exception)
        {
            MessageBox.Show(
                Loc.Text(
                    "The clash snapshot could not be captured. The issue was not created.",
                    "ไม่สามารถจับภาพ Clash ได้ จึงไม่ได้สร้างปัญหา")
                    + Environment.NewLine
                    + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static void ShowSnapshotSaveError(Exception exception)
        {
            MessageBox.Show(
                Loc.Text(
                    "The issue was created, but its clash snapshot could not be attached.",
                    "สร้างปัญหาแล้ว แต่ไม่สามารถแนบภาพ Clash ได้")
                    + Environment.NewLine
                    + exception.Message
                    + Environment.NewLine
                    + Loc.Text(
                        "You can try capturing the image from Manage images in BIM Issue Manager.",
                        "คุณสามารถลองจับภาพใหม่จากเมนูจัดการรูปภาพใน BIM Issue Manager"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static void ShowSelectedImageSaveError(IList<string> failures)
        {
            MessageBox.Show(
                Loc.Text(
                    "The clash issue was created, but some captured views could not be attached:",
                    "สร้างปัญหา Clash แล้ว แต่ไม่สามารถแนบบางมุมมองที่จับภาพไว้ได้:")
                    + Environment.NewLine
                    + string.Join(Environment.NewLine, failures),
                Loc.Text("Image attachment warning", "คำเตือนการแนบรูปภาพ"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static void ShowDatabaseError(Exception exception)
        {
            MessageBox.Show(
                Loc.Text(
                    "The clash issue could not be saved to the issue database.",
                    "ไม่สามารถบันทึกปัญหา Clash ลงในฐานข้อมูลปัญหาได้")
                    + Environment.NewLine
                    + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static void ShowUnexpectedError(Exception exception)
        {
            MessageBox.Show(
                Loc.Text(
                    "An unexpected error occurred while creating an issue from the clash:",
                    "เกิดข้อผิดพลาดที่ไม่คาดคิดขณะสร้างปัญหาจาก Clash:")
                    + Environment.NewLine
                    + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
