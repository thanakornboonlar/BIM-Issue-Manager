using System;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunBoundaryTests()
        {
            RunPure("Nested fault injection restores the enclosing hooks after an exception", () =>
            {
                Action<string> outer = point => { };
                var originalMedia = MediaJournal.TestCheckpoint;
                var originalStorage = StorageRecovery.TestCheckpoint;
                using (new Checkpoints(outer, outer))
                {
                    Throws<IOException>(() =>
                    {
                        using var inner = new Checkpoints(point => { throw new IOException(point); });
                        MediaJournal.TestCheckpoint("inner");
                    });
                    Equal(outer, MediaJournal.TestCheckpoint);
                    Equal(outer, StorageRecovery.TestCheckpoint);
                }
                Equal(originalMedia, MediaJournal.TestCheckpoint);
                Equal(originalStorage, StorageRecovery.TestCheckpoint);
            });
            RunFiles("Nested writes retain the local operation lock until the outer scope exits", scope =>
            {
                var location = new DatabaseLocationInfo { DatabasePath = Path.Combine(scope.Root, "nested", "issues.db"),
                    RequestedMode = DatabaseStorageMode.LocalAppData, EffectiveMode = DatabaseStorageMode.LocalAppData };
                using var first = new IssueDatabase(scope.ModelKey, DatabaseStorageMode.LocalAppData, null, location);
                using var second = new IssueDatabase(scope.ModelKey, DatabaseStorageMode.LocalAppData, null, location);
                using (first.BeginWrite())
                {
                    using (first.BeginWrite()) first.Add(new Issue("Nested"));
                    Throws<IOException>(() => second.Add(new Issue("Blocked")));
                }
                second.Add(new Issue("After release"));
                Equal(2, first.GetAll().Count);
            });
            RunFiles("Replaying an accepted tombstone after a v18 restore deletes exactly once", scope =>
            {
                var db = scope.Database;
                var issue = new Issue("Before deletion");
                db.Add(issue);
                var backup = Path.Combine(scope.Root, "before.bimbackup");
                scope.Backups.CreateBackup(backup);
                db.DeleteIssue(issue.Id);
                var package = Path.Combine(scope.Root, "delete.bimsync");
                var service = Sync(db);
                service.ExportPackage(package, SyncExportScope.AllPublished, null, null, false, false, true, "test", scope.ModelKey);
                scope.Backups.RestoreBackup(backup);
                Equal(issue.Id, db.GetAll().Single().Id);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    var preview = service.AnalyzePackage(package, scope.ModelKey, "test");
                    try
                    {
                        Equal(1 - attempt, preview.Items.Count);
                        foreach (var item in preview.Items)
                        {
                            item.Included = true;
                            item.Decision = SyncResolutionDecision.DeleteLocal;
                        }
                        Equal(1 - attempt, service.ApplyMerge(preview).DeletedCount);
                    }
                    finally { IssueSyncService.CleanupAnalysis(preview); }
                    Equal(issue.Id, db.GetDeletedIssueTombstones().Single().IssueId);
                    Equal(0, db.GetAll().Count);
                }
            });
            RunFiles("BCF preview detects changed markup under a registered topic GUID", scope =>
            {
                var topic = Guid.NewGuid();
                string PreviewDigest(string title)
                {
                    var path = Path.Combine(scope.Root, title + ".bcfzip");
                    using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                    {
                        AddText(archive, "bcf.version", "<Version VersionId='2.1'/>");
                        AddText(archive, topic + "/markup.bcf", "<Markup><Topic Guid='" + topic + "'><Title>" + title + "</Title></Topic></Markup>");
                    }
                    return new BcfService().ReadImportPreview(path, Array.Empty<Issue>()).Single().ContentDigest;
                }
                scope.Database.VerifyBcfTopic(topic, PreviewDigest("Original"), true);
                var changed = PreviewDigest("Revision");
                Throws<InvalidDataException>(() => scope.Database.VerifyBcfTopic(topic, changed, false));
            });
            foreach (var operation in new[] { "clone", "rebind" })
                RunProcess("Restart and retry " + operation + " after attachments publish", scope =>
                {
                    SeedLive(scope);
                    var target = Path.Combine(scope.Root, "renamed.nwf");
                    var destination = DatabaseStorageResolver.TryResolveSiblingPath(target);
                    var original = scope.Database.Owner.DatabaseId;
                    Crash(scope, operation + ".copy.files");
                    True(!File.Exists(destination), "incomplete transfer hidden");
                    using var source = scope.OpenDatabase();
                    if (operation == "clone") source.CloneForModel(destination, target);
                    else source.RebindForModel(destination, target);
                    using var published = new IssueDatabase(target, DatabaseStorageMode.SharedSiblingFolder);
                    Equal(operation == "rebind", original == published.Owner.DatabaseId);
                    Equal("Live issue", published.GetAll().Single().Title);
                    Equal("live bytes", File.ReadAllText(Path.Combine(published.ImageStorageDirectory, "live.txt")));
                    Equal(1L, Scalar(destination, "SELECT COUNT(*) FROM IdentityHistory"));
                    Equal(0, Directory.GetDirectories(Path.GetDirectoryName(destination), ".copy-*").Length);
                });
            RunFiles("Reader cannot adopt a v17 database while writer lock is held", scope =>
            {
                var fixture = CreateFixture(scope, 17);
                var path = scope.Database.DatabasePath;
                scope.Database.Dispose();
                File.Copy(fixture, path, true);
                using var writer = SharedWriterLock.Acquire(path);
                Throws<InvalidOperationException>(() => scope.OpenDatabase());
                True(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(fixture)), "reader preserved legacy bytes");
            });
            RunFiles("Reader refuses moving storage, backing up and replaying a media journal", scope =>
            {
                var destination = Path.Combine(scope.Root, "unused", "issues.db");
                using var reader = scope.OpenDatabase();
                var journal = Path.Combine(Path.GetDirectoryName(reader.DatabasePath), ".bim-recovery", "pending.xml");
                WriteFile(journal, "pending evidence");
                Throws<InvalidOperationException>(() => reader.CopyDatabaseTo(destination));
                Throws<InvalidOperationException>(() => new AddIn.Infrastructure.Backup.IssueBackupService(reader, scope.ModelKey)
                    .CreateBackup(Path.Combine(scope.Root, "unused.bimbackup")));
                Throws<InvalidOperationException>(() => MediaJournal.Recover(reader));
                True(!Directory.Exists(Path.GetDirectoryName(destination)), "no transfer started");
                Equal("pending evidence", File.ReadAllText(journal));
            });
            RunFiles("Reopening a raw SQLite copy for the same model rejects the wrong storage", scope =>
            {
                var location = new DatabaseLocationInfo { DatabasePath = Path.Combine(scope.Root, "raw", "issues.db"),
                    RequestedMode = DatabaseStorageMode.LocalAppData, EffectiveMode = DatabaseStorageMode.LocalAppData };
                Directory.CreateDirectory(Path.GetDirectoryName(location.DatabasePath));
                File.Copy(scope.Database.DatabasePath, location.DatabasePath);
                Throws<InvalidDataException>(() => new IssueDatabase(scope.ModelKey, DatabaseStorageMode.LocalAppData, null, location));
                Equal(scope.Database.Owner.StorageHash, Scalar(location.DatabasePath, "SELECT StorageHash FROM DatabaseOwner"));
            });
            RunFiles("Stage three workbook receipt recognizes the original row after upgrade", scope =>
            {
                var book = Path.Combine(scope.Root, "legacy.xlsx");
                var excel = new AddIn.Infrastructure.Excel.IssueExcelService();
                excel.Export(new[] { new Issue("From workbook") }, book);
                var legacy = ImportIdentity.For(ContentIdentity.DigestFile(book), "2");
                var existing = new Issue(legacy, "From workbook", "", IssueStatus.Open, IssuePriority.Normal, "",
                    DateTime.UtcNow, DateTime.UtcNow);
                scope.Database.Add(existing);
                var row = excel.ReadImportPreview(book, scope.Database.GetAll()).Single().Issue;
                Equal(legacy, row.Id);
                Equal(0, scope.Database.AddImportedIssues(new[] { row }, out var skipped));
                Equal(1, skipped);
            });
            RunFiles("Junction alias into source storage cannot publish a destination", scope =>
            {
                var source = Path.GetDirectoryName(scope.Database.DatabasePath);
                var info = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /J alias " + Path.GetFileName(source))
                    { WorkingDirectory = scope.Root, UseShellExecute = false, CreateNoWindow = true };
                using var create = System.Diagnostics.Process.Start(info);
                if (!create.WaitForExit(5000)) { StopWorker(create); throw new TimeoutException("Creating test junction"); }
                Equal(0, create.ExitCode);
                var alias = Path.Combine(scope.Root, "alias");
                try
                {
                    var target = Path.Combine(alias, "nested", "issues.db");
                    Throws<IOException>(() => scope.Database.CopyDatabaseTo(target));
                    True(!File.Exists(target), "no publication through alias");
                }
                finally { Directory.Delete(alias, false); }
            });
            for (int version = 1; version < IssueDatabase.CurrentSchemaVersion; version++)
            {
                int start = version;
                RunSqlite("Rollback restores exact database when stamping v" + (start + 1) + " fails", scope =>
                {
                    var fixture = CreateFixture(scope, start);
                    Execute(fixture, "CREATE TRIGGER RejectStamp BEFORE UPDATE OF Version ON SchemaInfo WHEN NEW.Version=" +
                        (start + 1) + " BEGIN SELECT RAISE(ABORT,'injected version fence'); END;");
                    var original = File.ReadAllBytes(fixture);
                    using (var connection = Open(fixture))
                        Throws<SQLiteException>(() => IssueDatabaseMigrator.Migrate(connection, scope.Database.Owner),
                            error => error.Message.Contains("injected version fence"));
                    Equal((long)start, Scalar(fixture, "SELECT Version FROM SchemaInfo"));
                    True(original.SequenceEqual(File.ReadAllBytes(fixture)), "DDL, data and version restored");
                });
            }
            RunSqlite("Package and BCF digests have independent namespaces and immutable receipts", scope =>
            {
                var db = scope.Database;
                var id = Guid.NewGuid();
                True(!db.VerifySyncPackage(id, "one", false), "preview does not register");
                db.VerifyBcfTopic(id, "two", false);
                Equal(0L, Scalar(db.DatabasePath, "SELECT COUNT(*) FROM BcfTopics"));
                True(db.VerifySyncPackage(id, "one", true), "registered");
                db.VerifyBcfTopic(id, "two", true);
                using var reader = scope.OpenDatabase();
                foreach (var register in new[] { false, true })
                {
                    Throws<InvalidDataException>(() => db.VerifySyncPackage(id, "different", register));
                    Throws<InvalidDataException>(() => db.VerifyBcfTopic(id, "different", register));
                }
                True(reader.VerifySyncPackage(id, "one", false), "reader sees committed receipt");
                reader.VerifyBcfTopic(id, "two", false);
                Throws<InvalidOperationException>(() => reader.VerifySyncPackage(id, "one", true));
                Throws<InvalidOperationException>(() => reader.VerifyBcfTopic(id, "two", true));
            });
            RunFiles("Colliding comment and attachment preserve original payload", scope =>
            {
                var db = scope.Database;
                var issue = new Issue("Owner");
                db.Add(issue);
                var id = Guid.NewGuid();
                var now = DateTime.UtcNow;
                True(db.ImportCommentFromSync(new IssueComment(id, issue.Id, "A", "Original", now)), "new comment");
                Throws<InvalidDataException>(() => db.ImportCommentFromSync(new IssueComment(id, issue.Id, "A", "Changed", now)));
                Equal("Original", db.GetComments(issue.Id).Single().Body);
                var service = new IssueAttachmentService(db);
                var source = Path.Combine(scope.Root, "test.txt");
                File.WriteAllText(source, "original");
                var file = service.AddAttachment(issue.Id, source, id);
                File.WriteAllText(source, "modified");
                Throws<InvalidDataException>(() => service.AddAttachment(issue.Id, source, id));
                Equal("original", File.ReadAllText(service.GetAttachmentPath(file)));
            });
        }
    }
}
