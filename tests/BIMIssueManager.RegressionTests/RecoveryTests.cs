using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static int MediaCrashWorker(string root, string point)
        {
            using var db = new IssueDatabase(Path.Combine(root, "test-model.nwf"), DatabaseStorageMode.SharedSiblingFolder);
            var service = new IssueImageService(db);
            var issue = db.GetAll().FirstOrDefault();
            using var bitmap = new Bitmap(2, 2);
            bitmap.SetPixel(0, 0, Color.Red);
            Action<string> crash = reached =>
            {
                if (reached == point || point == "attachment." + reached || point == "sync." + reached || point == "batch." + reached || point == "clone." + reached || point == "rebind." + reached || point == "replace." + reached)
                {
                    if (point == "restore.validated")
                    {
                        var parent = Path.GetDirectoryName(db.DatabasePath);
                        var stage = Directory.GetDirectories(parent, ".bimissue-restore-*").Single();
                        Equal("v" + IssueDatabase.CurrentSchemaVersion, File.ReadAllText(Path.Combine(stage, "validated")));
                    }
                    File.WriteAllText(Path.Combine(root, "reached"), point);
                    Process.GetCurrentProcess().Kill();
                }
            };
            using var hooks = new Checkpoints(crash, crash);
            if (point.StartsWith("restore.")) new IssueBackupService(db, Path.Combine(root, "test-model.nwf")).RestoreBackup(Path.Combine(root, "source.bimbackup"));
            else if (point == "clone.copy.files" || point == "rebind.copy.files")
            {
                var target = Path.Combine(root, "renamed.nwf");
                var destination = DatabaseStorageResolver.TryResolveSiblingPath(target);
                if (point == "clone.copy.files") db.CloneForModel(destination, target);
                else db.RebindForModel(destination, target);
            }
            else if (point == "copy.files") db.CopyDatabaseTo(Path.Combine(root, "destination", "issues.db"));
            else if (point.StartsWith("attachment.")) new IssueAttachmentService(db).AddAttachment(issue.Id, Path.Combine(root, "source.txt"));
            else if (point.StartsWith("sync.")) ImportSync(root, db);
            else if (point.StartsWith("batch.")) service.DeleteIssues(db.GetAll().Select(i => i.Id));
            else if (point.StartsWith("add.")) service.AddSnapshot(issue.Id, bitmap);
            else if (point.StartsWith("replace.")) service.ReplaceImage(issue.Id, db.GetIssueImages(issue.Id).Single(), bitmap);
            else service.DeleteIssue(issue.Id);
            return 3;
        }

        private static void Crash(Scope scope, string point)
        {
            scope.Database.Dispose();
            using var child = StartWorker(scope, "--media-crash", point);
            if (!child.WaitForExit(20000))
            {
                StopWorker(child);
                throw new TimeoutException("Worker missed " + point + ", PID " + child.Id);
            }
            True(File.Exists(Path.Combine(scope.Root, "reached")), "Worker exited " + child.ExitCode + " before " + point);
            Equal(point, File.ReadAllText(Path.Combine(scope.Root, "reached")));
        }

        private static IssueSyncService Sync(IssueDatabase db) =>
            new IssueSyncService(db, new IssueImageService(db), new IssueAttachmentService(db));

        private static void ImportSync(string root, IssueDatabase db)
        {
            var service = Sync(db);
            var analysis = service.AnalyzePackage(Path.Combine(root, "transfer.bimsync"), Path.Combine(root, "test-model.nwf"), "test-model");
            try { service.ApplyMerge(analysis); }
            finally { IssueSyncService.CleanupAnalysis(analysis); }
        }

        private static void RunRecoveryTests()
        {
            foreach (var point in new[] { "add.staged", "add.published", "add.committed",
                "replace.add.staged", "replace.remove.published", "replace.add.committed", "remove.published", "remove.committed" })
                RunProcess("Crash recovery at " + point, scope =>
                {
                    SeedLive(scope);
                    var issue = scope.Database.GetAll().Single();
                    if (!point.StartsWith("add."))
                    {
                        using var bitmap = new Bitmap(2,2);
                        bitmap.SetPixel(0,0,Color.Blue);
                        new IssueImageService(scope.Database).AddSnapshot(issue.Id, bitmap);
                    }
                    scope.Database.Dispose();
                    Crash(scope, point);
                    for (int n = 0; n < 2; n++)
                    {
                        using var reopened = scope.OpenDatabase();
                        var images = reopened.GetIssueImages(issue.Id);
                        bool shouldExist = point.StartsWith("add.") ? point.EndsWith("committed") : point != "remove.committed";
                        Equal(shouldExist ? 1 : 0, images.Count);
                        Equal(point == "remove.committed" ? 0 : 1, reopened.GetAll().Count);
                        if (shouldExist)
                        {
                            using var restored = new Bitmap(new IssueImageService(reopened).GetImagePath(images.Single()));
                            Equal(point == "add.committed" || point == "replace.add.committed" ? Color.Red.ToArgb() : Color.Blue.ToArgb(),
                                restored.GetPixel(0,0).ToArgb());
                        }
                        Equal(0, Directory.GetFiles(Path.Combine(Path.GetDirectoryName(reopened.DatabasePath), ".bim-recovery")).Length);
                    }
                });
            foreach (var point in new[] { "restore.intent", "restore.old", "restore.old-files", "restore.new", "restore.files", "restore.validated" })
                RunProcess("Interrupted restore at " + point, scope =>
                {
                    SeedLive(scope);
                    scope.Backups.CreateBackup(Path.Combine(scope.Root, "source.bimbackup"));
                    scope.Database.Add(new Issue("Added later"));
                    File.WriteAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt"), "later bytes");
                    Crash(scope, point);
                    for (int n = 0; n < 2; n++)
                    {
                        using var reopened = scope.OpenDatabase();
                        Equal(point == "restore.validated" ? 1 : 2, reopened.GetAll().Count);
                        Equal(point == "restore.validated" ? "live bytes" : "later bytes",
                            File.ReadAllText(Path.Combine(reopened.ImageStorageDirectory, "live.txt")));
                        var dir = Path.GetDirectoryName(reopened.DatabasePath);
                        Equal(0, Directory.GetDirectories(dir, ".bimissue-restore-*").Length);
                        Equal(1, Directory.GetFiles(dir, "pre-restore-*.bimbackup").Length);
                    }
                });
            RunProcess("Interrupted copy publishes only complete destination on retry", scope =>
            {
                SeedLive(scope);
                var destination = Path.Combine(scope.Root, "destination", "issues.db");
                Crash(scope, "copy.files");
                True(!File.Exists(destination), "No partial database");
                using var reopened = scope.OpenDatabase();
                reopened.CopyDatabaseTo(destination);
                Equal("Live issue", Scalar(destination, "SELECT Title FROM Issues"));
                Equal("live bytes", File.ReadAllText(Path.Combine(Path.GetDirectoryName(destination), "attachments", "live.txt")));
                Equal(0, Directory.GetDirectories(Path.GetDirectoryName(destination), ".copy-*").Length);
            });
            foreach (var point in new[] { "add.staged", "add.published", "add.committed" })
                RunProcess("Attachment crash at " + point, scope =>
                {
                    SeedLive(scope);
                    File.WriteAllText(Path.Combine(scope.Root, "source.txt"), "contents");
                    var id = scope.Database.GetAll().Single().Id;
                    Crash(scope, "attachment." + point);
                    using var reopened = scope.OpenDatabase();
                    var attachments = new IssueAttachmentService(reopened);
                    var rows = attachments.GetAttachments(id);
                    Equal(point == "add.committed" ? 1 : 0, rows.Count);
                    if (rows.Any()) Equal("contents", File.ReadAllText(attachments.GetAttachmentPath(rows.Single())));
                    Equal(rows.Count, Directory.GetFiles(Path.Combine(reopened.ImageStorageDirectory, "files"), "*", SearchOption.AllDirectories).Length);
                    Equal(0, Directory.GetFiles(Path.Combine(Path.GetDirectoryName(reopened.DatabasePath), ".bim-recovery")).Length);
                });
            foreach (var point in new[] { "remove.published", "remove.committed" })
                RunProcess("Batch delete recovery at " + point, scope =>
                {
                    var service = new IssueImageService(scope.Database);
                    using var bitmap = new Bitmap(2, 2);
                    foreach (var title in new[] { "first", "second" })
                    {
                        var item = new Issue(title);
                        scope.Database.Add(item);
                        scope.Database.AddComment(item.Id, "text");
                        service.AddSnapshot(item.Id, bitmap);
                    }
                    Crash(scope, "batch." + point);
                    using var reopened = scope.OpenDatabase();
                    var expected = point == "remove.committed" ? 0 : 2;
                    Equal(expected, reopened.GetAll().Count);
                    Equal((long)expected, Scalar(reopened.DatabasePath, "SELECT COUNT(*) FROM IssueComments"));
                    Equal(2 - expected, reopened.GetDeletedIssueTombstones().Count);
                    Equal(expected, Directory.GetFiles(reopened.ImageStorageDirectory, "*.png", SearchOption.AllDirectories).Length);
                });
            RunProcess("Killed sync media import resumes without duplicate history or rows", scope =>
            {
                var db = scope.Database;
                var empty = Path.Combine(scope.Root, "before-sync.bimbackup");
                scope.Backups.CreateBackup(empty);
                var source = new Issue("Sync topic");
                db.Add(source);
                db.AddComment(source.Id, "sync text");
                using var bitmap = new Bitmap(2, 2);
                new IssueImageService(db).AddSnapshot(source.Id, bitmap);
                var attachment = Path.Combine(scope.Root, "payload.txt");
                File.WriteAllText(attachment, "sync bytes");
                new IssueAttachmentService(db).AddAttachment(source.Id, attachment);
                Sync(db).ExportPackage(Path.Combine(scope.Root, "transfer.bimsync"), SyncExportScope.AllPublished,
                    null, null, true, true, false, "test-model", scope.ModelKey);
                scope.Backups.RestoreBackup(empty);
                Crash(scope, "sync.add.published");
                using var reopened = scope.OpenDatabase();
                ImportSync(scope.Root, reopened);
                var history = reopened.GetHistory(source.Id).Count;
                ImportSync(scope.Root, reopened);
                Equal(history, reopened.GetHistory(source.Id).Count);
                Equal(1, reopened.GetAll().Count);
                Equal(1, reopened.GetComments(source.Id).Count);
                Equal(1, reopened.GetIssueImages(source.Id).Count);
                var file = reopened.GetIssueAttachments(source.Id).Single();
                Equal("sync bytes", File.ReadAllText(new IssueAttachmentService(reopened).GetAttachmentPath(file)));
            });
            RunFiles("Excel workbook retry keeps one row", scope =>
            {
                var excel = new IssueExcelService();
                var book = Path.Combine(scope.Root, "issues.xlsx");
                excel.Export(new[] { new Issue("Imported row") }, book);
                for (int n = 0; n < 2; n++)
                {
                    var rows = excel.ReadImportPreview(book, scope.Database.GetAll());
                    scope.Database.AddImportedIssues(rows.Where(r => r.IsImportable).Select(r => r.Issue), out _);
                }
                Equal(1, scope.Database.GetAll().Count);
            });
            RunFiles("BCF topic and clash source keep stable identity on retry", scope =>
            {
                var path = Path.Combine(scope.Root, "topic.bcfzip");
                var topic = Guid.NewGuid();
                using (var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
                {
                    AddText(archive, "bcf.version", "<Version VersionId='2.1'/>");
                    AddText(archive, topic + "/markup.bcf", "<Markup><Topic Guid='" + topic + "'><Title>Imported</Title></Topic><Comment><Comment>Text</Comment></Comment></Markup>");
                }
                for (int n = 0; n < 2; n++)
                {
                    var row = new BcfService().ReadImportPreview(path, Array.Empty<Issue>()).Single();
                    Equal(n == 0, scope.Database.AddFromSource(row.Issue));
                    foreach (var c in row.Comments) Equal(n == 0, scope.Database.ImportCommentFromSync(c));
                    scope.Database.CompleteBcfImport(row.Issue.Id);
                    Equal(n == 0, scope.Database.AddFromSource(new Issue("Clash", sourceType: IssueSourceType.Clash, sourceReference: "fixture")));
                }
                Equal(2, scope.Database.GetAll().Count);
            });
            RunFiles("Lost ownership prevents publication and permits a new writer to recover", scope =>
            {
                SeedLive(scope);
                var id = scope.Database.GetAll().Single().Id;
                using var bitmap = new Bitmap(2, 2);
                using (new Checkpoints(point => { if (point == "add.staged") scope.Database.ReleaseWriteLock(); }))
                    Throws<InvalidOperationException>(() => new IssueImageService(scope.Database).AddSnapshot(id, bitmap));
                using var next = scope.OpenDatabase();
                Equal(0, next.GetIssueImages(id).Count);
                Equal(0, Directory.GetFiles(next.ImageStorageDirectory, "*.png", SearchOption.AllDirectories).Length);
            });
            foreach (var invalid in new[] { "oversized", "unknown", "traversal" })
                RunFiles("Recovery rejects " + invalid, scope =>
                {
                    var root = Path.Combine(Path.GetDirectoryName(scope.Database.DatabasePath), ".bim-recovery");
                    Directory.CreateDirectory(root);
                    var id = Guid.NewGuid();
                    var file = Path.Combine(root, id.ToString("N") + ".xml");
                    var doc = MediaRecord(scope.Database.Owner, id, invalid == "unknown" ? "other" : "add",
                        invalid == "traversal" ? "../outside" : IssueDatabase.GetRelativeImagePath(id, id));
                    File.WriteAllText(file, invalid == "oversized" ? new string('x', 1024*1024+1) : doc.ToString());
                    Throws<InvalidDataException>(() => scope.Database.Add(new Issue("rejected")));
                    True(File.Exists(file), "Evidence retained");
                });
            foreach (var boundary in new[] { "add.prepared", "add.staged", "add.published", "add.committed" })
                RunFiles("Storage I/O failure at " + boundary, scope =>
                {
                    SeedLive(scope);
                    var owner = scope.Database.GetAll().Single().Id;
                    var source = Path.Combine(scope.Root, "sample.txt");
                    File.WriteAllText(source, "test bytes");
                    var service = new IssueAttachmentService(scope.Database);
                    var id = Guid.NewGuid();
                    using (new Checkpoints(point => { if (point == boundary) throw new IOException("Injected I/O failure"); }))
                        Throws<IOException>(() => service.AddAttachment(owner, source, id));
                    Equal(boundary == "add.committed" ? 1 : 0, service.GetAttachments(owner).Count);
                    var saved = service.AddAttachment(owner, source, id);
                    Equal(id, service.AddAttachment(owner, source, id).Id);
                    Equal(1, service.GetAttachments(owner).Count);
                    Equal("test bytes", File.ReadAllText(service.GetAttachmentPath(saved)));
                });
            RunFiles("Committed attachment survives failed journal cleanup and restore", scope =>
            {
                SeedLive(scope);
                var db = scope.Database;
                var issue = db.GetAll().Single();
                var backup = Path.Combine(scope.Root, "original.bimbackup");
                scope.Backups.CreateBackup(backup);
                var source = Path.Combine(scope.Root, "source.txt");
                File.WriteAllText(source, "keep");
                var journal = Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-recovery");
                FileStream hold = null;
                var hooks = new Checkpoints(point =>
                {
                    if (point == "add.committed")
                        hold = File.Open(Directory.GetFiles(journal, "*.xml").Single(), FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                try
                {
                    Throws<IOException>(() => new IssueAttachmentService(db).AddAttachment(issue.Id, source));
                    Equal(1, db.GetIssueAttachments(issue.Id).Count);
                    Throws<IOException>(() => scope.Backups.RestoreBackup(backup));
                    Equal(0, Directory.GetFiles(Path.GetDirectoryName(db.DatabasePath), "pre-restore-*").Length);
                }
                finally { hooks.Dispose(); hold?.Dispose(); }
                var safety = scope.Backups.RestoreBackup(backup);
                Equal(0, Directory.GetFiles(journal).Length);
                Equal(0, db.GetIssueAttachments(issue.Id).Count);
                scope.Backups.RestoreBackup(safety);
                var service = new IssueAttachmentService(db);
                Equal("keep", File.ReadAllText(service.GetAttachmentPath(service.GetAttachments(issue.Id).Single())));
            });
            RunFiles("Failed SQLite delete restores both staged attachment and image", scope =>
            {
                var issue = new Issue("Protected");
                var db = scope.Database;
                db.Add(issue);
                using var bitmap = new Bitmap(2, 2);
                bitmap.SetPixel(0, 0, Color.Blue);
                var images = new IssueImageService(db);
                var image = images.AddSnapshot(issue.Id, bitmap);
                var source = Path.Combine(scope.Root, "source.txt");
                File.WriteAllText(source, "original bytes");
                var attachments = new IssueAttachmentService(db);
                var attachment = attachments.AddAttachment(issue.Id, source);
                Execute(db.DatabasePath, "CREATE TRIGGER stop_delete BEFORE DELETE ON Issues BEGIN SELECT RAISE(ABORT, 'injected'); END;");
                Throws<System.Data.SQLite.SQLiteException>(() => images.DeleteIssue(issue.Id));
                Equal(1, db.GetAll().Count);
                Equal(0, db.GetDeletedIssueTombstones().Count);
                Equal("original bytes", File.ReadAllText(attachments.GetAttachmentPath(attachment)));
                using var before = new Bitmap(images.GetImagePath(image));
                Equal(Color.Blue.ToArgb(), before.GetPixel(0,0).ToArgb());
                Equal(0, Directory.GetFiles(Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-recovery")).Length);
            });
            RunFiles("Clash import receipt survives retry and preserves subsequent user edits", scope =>
            {
                var issue = new Issue("Clash", sourceType: IssueSourceType.Clash, sourceReference: "test-guid");
                var db = scope.Database;
                True(db.AddFromSource(issue, new[] { new IssueHistoryChange("Clash import", "", "Pending push") }), "created");
                True(db.GetPendingClashImports().Contains(issue.Id), "pending recorded");
                db.AddComment(issue.Id, "user note");
                True(!db.AddFromSource(new Issue("retry", sourceType: IssueSourceType.Clash, sourceReference: "test-guid")), "duplicate skipped");
                var receipt = ImportIdentity.For("clash completed", issue.Id.ToString("D"));
                for (int n = 0; n < 2; n++) db.RecordImportStep(issue.Id, "Clash import", "Completed", receipt);
                Equal(0, db.GetPendingClashImports().Count);
                Equal(1, db.GetHistory(issue.Id).Count(h => h.Id == receipt));
                Equal(1, db.GetComments(issue.Id).Count);
            });
            RunFiles("Pending document prevents storage replacement", scope =>
            {
                SeedLive(scope);
                var db = scope.Database;
                var backup = Path.Combine(scope.Root, "source.bimbackup");
                scope.Backups.CreateBackup(backup);
                var folder = Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-document");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".xml"),
                    new XElement("viewpoint", new XAttribute("database", db.Owner.DatabaseId),
                        new XAttribute("model", db.ModelKeyHash), new XAttribute("storage", db.Owner.StorageHash)).ToString());
                Throws<IOException>(() => scope.Backups.RestoreBackup(backup));
                Throws<IOException>(() => db.CopyDatabaseTo(Path.Combine(scope.Root, "target", "issues.db")));
                Equal("Live issue", db.GetAll().Single().Title);
            });
            RunFiles("Malformed recovery blocks a writer and preserves evidence", scope =>
            {
                var root = Path.Combine(Path.GetDirectoryName(scope.Database.DatabasePath), ".bim-recovery");
                Directory.CreateDirectory(root);
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".xml");
                File.WriteAllText(path, "<unknown/>");
                using var reader = scope.OpenDatabase();
                True(reader.IsReadOnly, "reader");
                Throws<InvalidDataException>(() => scope.Database.Add(new Issue("denied","",IssueStatus.Open,IssuePriority.Normal)));
                Equal("<unknown/>",File.ReadAllText(path));
            });
        }
    }
}
