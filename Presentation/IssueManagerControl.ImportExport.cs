using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Infrastructure.Templates;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private void ExportExcelButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseReady())
            {
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xlsx",
                FileName = "BIM-Issues-" + DateTime.Now.ToString(
                    "yyyyMMdd-HHmm",
                    CultureInfo.InvariantCulture) + ".xlsx",
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                OverwritePrompt = true,
                Title = Loc.Text("Export filtered issues", "ส่งออกประเด็นตามตัวกรอง")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var issues = _bindingSource.List.Cast<Issue>().ToList();
                    var imagesByIssueId = new Dictionary<Guid, byte[]>();
                    var latestCommentsByIssueId = new Dictionary<Guid, string>();
                    var missingImageCount = 0;
                    foreach (var issue in issues)
                    {
                        var comments = _database.GetComments(issue.Id);
                        var latestComment = comments == null
                            ? null
                            : comments.OrderByDescending(c => c.CreatedAtUtc).FirstOrDefault();
                        if (latestComment != null && !string.IsNullOrWhiteSpace(latestComment.Body))
                        {
                            var authorPrefix = string.IsNullOrWhiteSpace(latestComment.Author)
                                ? string.Empty
                                : latestComment.Author.Trim() + ": ";
                            latestCommentsByIssueId[issue.Id] = authorPrefix + latestComment.Body.Trim();
                        }

                        var primaryImage = _imageService
                            .GetIssueImages(issue.Id)
                            .FirstOrDefault();
                        if (primaryImage == null)
                        {
                            continue;
                        }

                        var imagePath = _imageService.GetImagePath(primaryImage);
                        if (!File.Exists(imagePath))
                        {
                            missingImageCount++;
                            continue;
                        }

                        imagesByIssueId[issue.Id] = File.ReadAllBytes(imagePath);
                    }

                    var imageMode = ExcelImageExportMode.FloatingInCell;
                    if (imagesByIssueId.Count > 0)
                    {
                        using (var options = new ExcelImageExportOptionsForm(
                            imagesByIssueId.Count))
                        {
                            if (options.ShowDialog(this) != DialogResult.OK)
                            {
                                return;
                            }

                            imageMode = options.ImageMode;
                        }
                    }

                    _excelService.Export(
                        issues,
                        imagesByIssueId,
                        dialog.FileName,
                        imageMode,
                        _customFieldDefinitions,
                        _database.Owner.ModelId,
                        _database.Owner.DatabaseId,
                        latestCommentsByIssueId);
                    var message = missingImageCount > 0
                        ? Loc.TextFormat(
                            "Exported {0} filtered issue(s). Skipped {1} missing image file(s).",
                            "ส่งออกประเด็นตามตัวกรองแล้ว {0} รายการ (ข้ามรูปภาพที่ไม่พบไฟล์ {1} รายการ)",
                            _bindingSource.Count,
                            missingImageCount)
                        : Loc.TextFormat(
                            "Exported {0} filtered issue(s).",
                            "ส่งออกประเด็นตามตัวกรองแล้ว {0} รายการ",
                            _bindingSource.Count);
                    MessageBox.Show(
                        this,
                        message,
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        missingImageCount > 0
                            ? MessageBoxIcon.Warning
                            : MessageBoxIcon.Information);
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (DbException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }
            }
        }

        private void ImportExcelButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                Multiselect = false,
                Title = Loc.Text("Import issues from Excel", "นำเข้าประเด็นจาก Excel")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previewDatabase = _database;
                IList<IssueExcelImportRow> previewRows = null;
                try
                {
                    previewRows = _excelService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll(),
                        _customFieldDefinitions,
                        _database.GetDeletedIssueTombstones().Select(t => t.IssueId), _database.Owner.ModelId, _database.Owner.DatabaseId);
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidDataException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (DbException exception)
                {
                    ShowStorageError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }

                if (previewRows == null)
                {
                    return;
                }

                using (var preview = new IssueExcelImportPreviewForm(previewRows))
                {
                    if (preview.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var skippedDuplicates = 0;
                    var importedCount = -1;
                    RunStorageAction(() =>
                    {
                        DocumentRecovery.Key(previewDatabase, Autodesk.Navisworks.Api.Application.ActiveDocument);
                        importedCount = previewDatabase.AddImportedIssues(
                            preview.ImportableIssues,
                            out skippedDuplicates);
                    });

                    if (importedCount < 0)
                    {
                        return;
                    }

                    ReloadIssues();
                    if (importedCount > 0)
                    {
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Imported {0} issue(s). Skipped {1} duplicate source row(s).",
                            "นำเข้าประเด็นแล้ว {0} รายการ (ข้ามรายการซ้ำ {1} รายการ)",
                            importedCount,
                            skippedDuplicates),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
        }

        private void ExportExcelTemplateButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "xlsx",
                FileName = "BIM-Issue-Template.xlsx",
                Filter = Loc.Text("Excel Workbook (*.xlsx)|*.xlsx", "ไฟล์ Excel (*.xlsx)|*.xlsx"),
                OverwritePrompt = true,
                Title = Loc.Text("Save Excel import template", "บันทึกไฟล์เทมเพลตนำเข้า Excel")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    _excelService.ExportTemplate(dialog.FileName, _customFieldDefinitions);
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "The standard Excel import template was saved.",
                            "บันทึกเทมเพลตมาตรฐานสำหรับนำเข้า Excel สำเร็จแล้ว"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (ArgumentException exception)
                {
                    ShowExcelError(exception);
                }
                catch (IOException exception)
                {
                    ShowExcelError(exception);
                }
                catch (UnauthorizedAccessException exception)
                {
                    ShowExcelError(exception);
                }
                catch (InvalidOperationException exception)
                {
                    ShowExcelError(exception);
                }
            }
        }

        private void ExportBcfButton_Click(object sender, EventArgs e)
        {
            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = "bcf",
                FileName = "BIM-Issues-" + DateTime.Now.ToString(
                    "yyyyMMdd-HHmm",
                    CultureInfo.InvariantCulture) + ".bcf",
                Filter = Loc.Text("BCF 2.1 file (*.bcf)|*.bcf", "ไฟล์ BCF 2.1 (*.bcf)|*.bcf"),
                OverwritePrompt = true,
                Title = Loc.Text("Export filtered issues to BCF 2.1", "ส่งออกประเด็นตามตัวกรองเป็น BCF 2.1")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    int topicCount;
                    int viewpointCount;
                    int snapshotCount;
                    int skippedCount;
                    _bcfService.Export(
                        _bindingSource.List.Cast<Issue>().ToList(),
                        dialog.FileName,
                        document,
                        _imageService,
                        out topicCount,
                        out viewpointCount,
                        out snapshotCount,
                        out skippedCount,
                        issueId => _database != null ? _database.GetComments(issueId) : null);
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Exported {0} filtered topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} unavailable attachment(s).",
                            "ส่งออก {0} หัวข้อ, {1} มุมมอง และ {2} รูปภาพ (ข้ามไฟล์แนบที่ไม่พร้อมใช้งาน {3} รายการ)",
                            topicCount,
                            viewpointCount,
                            snapshotCount,
                            skippedCount),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        skippedCount == 0
                            ? MessageBoxIcon.Information
                            : MessageBoxIcon.Warning);
                }
                catch (Exception exception) when (IsBcfOperationError(exception))
                {
                    ShowBcfError(exception);
                }
            }
        }

        private void ImportFromViewpointsButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (_database == null || document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Please open a Navisworks model before importing saved viewpoints.",
                        "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Saved Viewpoints"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (!EnsureDatabaseWritable())
            {
                return;
            }

            if (document.SavedViewpoints.RootItem == null
                || document.SavedViewpoints.RootItem.Children.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "No Saved Viewpoints were found in the active Navisworks model.",
                        "ไม่พบ Saved Viewpoints ในไฟล์โมเดล Navisworks ที่เปิดอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            _nwfAutoSaveCoordinator?.BeginBatch();
            try
            {
                using (var dialog = new BatchViewpointImportForm(document, _database, TeamDirectoryScope))
                {
                    dialog.ShowDialog(this);
                    if (dialog.ModifiedViewpointIssueIds.Count > 0)
                    {
                        _nwfAutoSaveCoordinator?.MarkIssuesPending(dialog.ModifiedViewpointIssueIds);
                    }

                    if (dialog.ImportedCount > 0)
                    {
                        ReloadIssues();
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                _nwfAutoSaveCoordinator?.EndBatch();
            }
        }

        private void ImportFromClashButton_Click(object sender, EventArgs e)
        {
            if (_database == null)
            {
                AttachToActiveDocument();
                if (_database == null)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "Please open a Navisworks model before importing clashes.",
                            "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Clash"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
            }

            if (!EnsureDatabaseWritable())
            {
                return;
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || document.IsClear)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "Please open a Navisworks model before importing clashes.",
                        "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนนำเข้า Clash"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var tests = ClashIntegrationService.GetClashTests(document);
            if (tests.Count == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text(
                        "No Clash Detective tests were found in the active Navisworks model.",
                        "ไม่พบ Clash Detective test ในไฟล์โมเดล Navisworks ที่เปิดอยู่"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _openModalDialogCount++;
            _nwfAutoSaveCoordinator?.BeginBatch();
            try
            {
                using (var dialog = new BatchClashImportForm(document, _database, TeamDirectoryScope))
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK && dialog.ImportedCount > 0)
                    {
                        if (dialog.ModifiedViewpointIssueIds.Count > 0)
                        {
                            _nwfAutoSaveCoordinator?.MarkIssuesPending(dialog.ModifiedViewpointIssueIds);
                        }

                        ReloadIssues();
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                        MessageBox.Show(
                            this,
                            Loc.TextFormat(
                                "Successfully imported {0} clash issue(s).",
                                "นำเข้าประเด็น Clash สำเร็จ {0} รายการ",
                                dialog.ImportedCount),
                            Loc.Get("Common.AppTitle"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                }
            }
            finally
            {
                _openModalDialogCount = Math.Max(0, _openModalDialogCount - 1);
                _nwfAutoSaveCoordinator?.EndBatch();
            }
        }

        private void ImportBcfButton_Click(object sender, EventArgs e)
        {
            if (!EnsureDatabaseReady() || !EnsureDatabaseWritable())
            {
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = Loc.Text("BCF 2.1 file (*.bcf;*.bcfzip)|*.bcf;*.bcfzip", "ไฟล์ BCF 2.1 (*.bcf;*.bcfzip)|*.bcf;*.bcfzip"),
                Multiselect = false,
                Title = Loc.Text("Import issues from BCF 2.1", "นำเข้าประเด็นจาก BCF 2.1")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var previewDatabase = _database;
                IList<BcfImportRow> previewRows;
                try
                {
                    previewRows = _bcfService.ReadImportPreview(
                        dialog.FileName,
                        _database.GetAll().Where(i => i.SourceType != IssueSourceType.Bcf ||
                            i.Id != ImportIdentity.For("BCF topic", i.SourceReference) ||
                            _database.HistoryExists(i.Id, ImportIdentity.For("BCF completed", i.Id.ToString("D")))));
                    foreach (var row in previewRows.Where(r => r.ContentDigest != null))
                        _database.VerifyBcfTopic(Guid.Parse(row.TopicGuid), row.ContentDigest, false);
                }
                catch (Exception exception) when (IsBcfOperationError(exception))
                {
                    ShowBcfError(exception);
                    return;
                }

                using (var preview = new BcfImportPreviewForm(previewRows))
                {
                    if (preview.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var document = GetActiveDocumentForModel();
                    if (document == null)
                    {
                        return;
                    }

                    var importedCount = 0;
                    var skippedCount = previewRows.Count(row => !row.IsImportable);
                    var viewpointCount = 0;
                    var snapshotCount = 0;
                    var warnings = new List<string>();
                    var importCoordMode = NavisworksSpatialExtractor.ResolveCoordinateMode(_database);
                    _nwfAutoSaveCoordinator?.BeginBatch();
                    try
                    {
                        foreach (var row in preview.ImportableTopics)
                        {
                            using var operation = _database.BeginWrite();
                            var complete = true;
                            Issue existing;
                            try
                            {
                                if (!ReferenceEquals(previewDatabase, _database)) throw new InvalidOperationException("Document changed during BCF import.");
                                DocumentRecovery.Key(previewDatabase, document);
                                existing = _database.GetAll().FirstOrDefault(i => i.Id == row.Issue.Id);
                                if (existing != null && (existing.SourceType != IssueSourceType.Bcf || existing.SourceReference != row.Issue.SourceReference))
                                    throw new InvalidDataException("BCF topic conflicts with another issue.");
                                _database.VerifyBcfTopic(Guid.Parse(row.TopicGuid), row.ContentDigest, true);
                                if (existing == null)
                                {
                                    row.Issue.SetCoordinateMode(importCoordMode);
                                }
                                if (existing == null && (_database.GetDeletedIssueTombstones().Any(t => t.IssueId == row.Issue.Id) ||
                                    !_database.AddFromSource(row.Issue)))
                                {
                                    skippedCount++;
                                    continue;
                                }

                                if (existing == null) importedCount++;
                                if (row.Comments != null)
                                {
                                    foreach (var comment in row.Comments)
                                    {
                                        if (comment == null
                                            || string.IsNullOrWhiteSpace(comment.Body))
                                        {
                                            continue;
                                        }

                                        try
                                        {
                                            _database.ImportCommentFromSync(comment);
                                        }
                                        catch (Exception exception) when (IsBcfStorageError(exception))
                                        {
                                            complete = false;
                                            AddBcfWarning(
                                                warnings,
                                                row.Title
                                                    + ": a comment was skipped. "
                                                    + exception.Message);
                                        }
                                    }
                                }
                            }
                            catch (Exception exception) when (IsBcfStorageError(exception))
                            {
                                skippedCount++;
                                AddBcfWarning(
                                    warnings,
                                    row.Title + ": issue could not be saved. " + exception.Message);
                                continue;
                            }

                            if (row.Camera != null && string.IsNullOrWhiteSpace(existing?.ViewpointReference))
                            {
                                try
                                {
                                    SaveImportedBcfViewpoint(document, row);
                                    viewpointCount++;
                                }
                                catch (Exception exception) when (IsBcfOperationError(exception))
                                {
                                    complete = false;
                                    AddBcfWarning(
                                        warnings,
                                        row.Title + ": viewpoint was skipped. " + exception.Message);
                                }
                            }

                            for (int n = 0; n < row.Snapshots.Count; n++)
                            {
                                var snapshot = row.Snapshots[n];
                                var imageId = ImportIdentity.For(row.Issue.Id.ToString("D"), "snapshot " + n.ToString(CultureInfo.InvariantCulture));
                                try
                                {
                                    var saved = _database.GetIssueImages(row.Issue.Id).FirstOrDefault(i => i.Id == imageId);

                                    using (var stream = new MemoryStream(snapshot, false))
                                    using (var image = Image.FromStream(stream))
                                    using (var bitmap = new Bitmap(image))
                                    {
                                        _imageService.AddSnapshot(row.Issue.Id, bitmap, imageId);
                                    }

                                    if (saved == null) snapshotCount++;
                                }
                                catch (Exception exception) when (IsImageOperationError(exception))
                                {
                                    complete = false;
                                    AddBcfWarning(
                                        warnings,
                                        row.Title + ": snapshot was skipped. " + exception.Message);
                                }
                            }

                            if (complete)
                            {
                                try { _database.CompleteBcfImport(row.Issue.Id); }
                                catch (Exception exception) when (IsBcfStorageError(exception))
                                {
                                    AddBcfWarning(warnings, row.Title + ": topic data saved. Completion receipt pending. " + exception.Message);
                                }
                            }
                            if (!string.IsNullOrWhiteSpace(row.Details))
                            {
                                AddBcfWarning(warnings, row.Title + ": " + row.Details);
                            }
                        }
                    }
                    catch (Exception exception) when (IsBcfOperationError(exception))
                    {
                        AddBcfWarning(warnings, "BCF import stopped. Previously committed topics remain available. " + exception.Message);
                    }
                    finally
                    {
                        _nwfAutoSaveCoordinator?.EndBatch();
                    }

                    ReloadIssues();
                    if (importedCount > 0 || viewpointCount > 0 || snapshotCount > 0)
                    {
                        _oneDriveSyncCoordinator?.MarkLocalDirtyAndSchedulePush();
                    }
                    var message = Loc.TextFormat(
                        "Imported {0} topic(s), {1} viewpoint(s), and {2} snapshot(s). Skipped {3} duplicate or invalid topic(s).",
                        "นำเข้า {0} หัวข้อ, {1} มุมมอง และ {2} รูปภาพ (ข้ามรายการซ้ำหรือไม่สมบูรณ์ {3} รายการ)",
                        importedCount,
                        viewpointCount,
                        snapshotCount,
                        skippedCount);
                    if (viewpointCount > 0)
                    {
                        message += Environment.NewLine
                            + Loc.Text(
                                "Save the Navisworks document to keep the imported viewpoints.",
                                "กรุณาบันทึกไฟล์ Navisworks เพื่อให้มุมมองที่นำเข้ายังคงอยู่");
                    }

                    if (warnings.Count > 0)
                    {
                        message += Environment.NewLine
                            + Environment.NewLine
                            + Loc.Text("Some items need attention:", "รายการที่ควรตรวจสอบ:")
                            + Environment.NewLine
                            + string.Join(Environment.NewLine, warnings);
                    }

                    MessageBox.Show(
                        this,
                        message,
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        warnings.Count == 0
                            ? MessageBoxIcon.Information
                            : MessageBoxIcon.Warning);
                }
            }
        }

        private void SaveImportedBcfViewpoint(Document document, BcfImportRow row)
        {
            using var viewpoint = BcfService.CreateNavisworksViewpoint(document, row.Camera);
            DocumentRecovery.Save(_database, document, row.Issue, viewpoint, false, "BIM Issue Manager - BCF - " + row.Title);
            _nwfAutoSaveCoordinator?.MarkIssuePending(row.Issue.Id);
        }

        private static void AddBcfWarning(IList<string> warnings, string warning)
        {
            if (warnings.Count < 20)
            {
                warnings.Add(warning);
            }
        }

        private static bool IsBcfStorageError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is BadImageFormatException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException;
        }

        private static bool IsBcfOperationError(Exception exception)
        {
            return IsBcfStorageError(exception)
                || exception is ExternalException
                || exception is OutOfMemoryException
                || exception is NotSupportedException;
        }

        private void ShowBcfError(Exception exception)
        {
            MessageBox.Show(
                this,
                Loc.Text("The BCF operation failed.", "การจัดการไฟล์ BCF ล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void ShowExcelError(Exception exception)
        {
            MessageBox.Show(
                this,
                Loc.Text("The Excel operation failed.", "การจัดการไฟล์ Excel ล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

    }
}
