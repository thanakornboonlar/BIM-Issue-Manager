using System;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private const string IssueId = "11111111-1111-1111-1111-111111111111";
        private const string ImageId = "22222222-2222-2222-2222-222222222222";
        private const string Stamp = "2026-01-02T03:04:05.0000000Z";
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--lock-worker") return LockWorker(args[1], args[2]);
            if (args.Length == 3 && args[0] == "--media-crash") return MediaCrashWorker(args[1], args[2]);
            RunIdentityTests();
            RunRecoveryTests();
            RunSharedStorageTests();
            Run("Fresh database initializes at v18", scope =>
                Equal(18L, Scalar(scope.Database.DatabasePath, "SELECT Version FROM SchemaInfo")));
            for (var version = 1; version <= 18; version++)
            {
                var captured = version;
                Run("Initialization upgrades v" + captured, scope => TestInitialization(scope, captured));
            }
            foreach (var version in new[] { 8, 10, 16, 17 })
            {
                var captured = version;
                Run("Restore v" + captured + " preserves data and supports current writes",
                    scope => TestRestore(scope, captured));
            }
            foreach (var version in new[] { 8, 16 })
            {
                var captured = version;
                Run("Failed migration v" + captured + " rolls back every step",
                    scope => TestMigrationRollback(scope, captured));
                Run("Failed restore migration v" + captured + " preserves live files",
                    scope => TestRejectedRestore(scope, captured,
                        "CREATE TABLE Issues_v17 (Sentinel TEXT);", captured));
            }
            Run("Reject manifest/schema mismatch", scope => TestRejectedRestore(scope, 16, "", 17));
            Run("Reject future schema", scope => TestRejectedRestore(scope, 17,
                "UPDATE SchemaInfo SET Version=19;", 19));
            Run("Reject v17 missing snapshots", scope => TestRejectedRestore(scope, 17,
                "DROP TABLE ClashTestSnapshots;", 17));
            Run("Reject v17 missing comments", scope => TestRejectedRestore(scope, 17,
                "DROP TABLE IssueComments;", 17));
            Run("Reject backup missing image", scope => TestRejectedRestore(scope, 17, "", 17, true));
            Run("Post-swap schema failure restores database and attachments",
                scope => TestReplacementRollback(scope, 16, false));
            Run("Post-swap attachment failure restores database and attachments",
                scope => TestReplacementRollback(scope, 17, true));
            Run("Issue/clash mapping and protected status matrix", scope => TestStatusMapping());
            Run("Legacy status text mapping", scope =>
            {
                foreach (var text in new[] { "Resolved", "Approved", "Closed", " resolved " })
                {
                    True(IssueStatusDisplay.TryParseFlexible(text, out var status), text);
                    Equal(IssueStatus.Closed, status);
                }
            });
            Console.WriteLine("RESULT: " + _passed + " passed, " + _failed + " failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestInitialization(Scope scope, int version)
        {
            var fixture = CreateFixture(scope, version);
            File.Copy(fixture, scope.Database.DatabasePath, true);
            scope.Database.Dispose();
            using var reopened = scope.OpenDatabase();
            AssertCurrent(reopened.DatabasePath);
            if (version >= 8)
            {
                Equal(IssueStatus.Closed, reopened.GetAll().Single().Status);
                Equal("Historical issue", reopened.GetAll().Single().Title);
            }
            // Current-schema initialization is idempotent.
            var before = File.ReadAllBytes(reopened.DatabasePath);
            reopened.Dispose();
            using var again = scope.OpenDatabase();
            True(before.SequenceEqual(File.ReadAllBytes(reopened.DatabasePath)), "Idempotent initialization");
        }

        private static void TestRestore(Scope scope, int version)
        {
            SeedLive(scope);
            var fixture = CreateFixture(scope, version);
            var backup = CreateArchive(scope, fixture, version);
            var archiveBefore = File.ReadAllBytes(backup);
            var safety = scope.Backups.RestoreBackup(backup);
            True(File.Exists(safety), "Pre-restore backup exists");
            True(archiveBefore.SequenceEqual(File.ReadAllBytes(backup)), "Source archive unchanged");
            AssertCurrent(scope.Database.DatabasePath);
            var issue = scope.Database.GetAll().Single();
            Equal(Guid.Parse(IssueId), issue.Id);
            Equal("Historical issue", issue.Title);
            Equal(IssueStatus.Closed, issue.Status);
            Equal(1L, issue.IssueNumber);
            Equal("L02", issue.Level);
            Equal("Grid A", issue.Location);
            Equal(1, scope.Database.GetHistory(issue.Id).Count);
            Equal(1, scope.Database.GetIssueImages(issue.Id).Count);
            Equal("fixture image", File.ReadAllText(Path.Combine(
                scope.Database.ImageStorageDirectory, ImageRelativePath())));
            True(!File.Exists(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")),
                "Old attachment tree replaced");
            if (version >= 16)
            {
                Equal("historic comment", scope.Database.GetComments(issue.Id).Single().Body);
                Equal(1L, Scalar(scope.Database.DatabasePath, "SELECT COUNT(*) FROM IssueWatchers"));
                Equal("custom value", Scalar(scope.Database.DatabasePath,
                    "SELECT ValueText FROM IssueCustomFieldValues"));
                Equal(1, scope.Database.GetSavedFilterViews().Count);
                Equal(1, scope.Database.GetSyncHistoryLog().Count);
                Equal(1, scope.Database.GetDeletedIssueTombstones().Count);
                Equal("file bytes", File.ReadAllText(Path.Combine(
                    scope.Database.ImageStorageDirectory, AttachmentRelativePath())));
            }
            Equal(version == 17 ? 1L : 0L, Scalar(scope.Database.DatabasePath,
                "SELECT COUNT(*) FROM ClashTestSnapshots"));
            // Exercise the existing IssueDatabase instance without reopening the form/add-in.
            scope.Database.Add(new Issue("Pending after restore", "", IssueStatus.Pending, IssuePriority.Normal));
            scope.Database.Add(new Issue("Review after restore", "", IssueStatus.InReview, IssuePriority.Normal));
            Equal(3, scope.Database.GetAll().Count);
            Equal(4L, scope.Database.PeekNextIssueNumber());
            Throws<SQLiteException>(() => Execute(scope.Database.DatabasePath,
                "UPDATE Issues SET Status='Resolved';"));
            Throws<SQLiteException>(() => Execute(scope.Database.DatabasePath,
                "UPDATE Issues SET IssueNumber=1;"));
            var roundtrip = Path.Combine(scope.Root, "roundtrip.bimbackup");
            scope.Backups.CreateBackup(roundtrip);
            scope.Backups.RestoreBackup(roundtrip);
            Equal(3, scope.Database.GetAll().Count);
            scope.Backups.RestoreBackup(safety);
            Equal("Live issue", scope.Database.GetAll().Single().Title);
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
        }

        private static void TestMigrationRollback(Scope scope, int version)
        {
            var fixture = CreateFixture(scope, version);
            Execute(fixture, "CREATE TABLE Issues_v17 (Sentinel TEXT);");
            var before = File.ReadAllBytes(fixture);
            using (var connection = Open(fixture))
                Throws<SQLiteException>(() => IssueDatabaseMigrator.Migrate(connection));
            True(before.SequenceEqual(File.ReadAllBytes(fixture)), "Schema and rows rolled back byte-for-byte");
            Equal((long)version, Scalar(fixture, "SELECT Version FROM SchemaInfo"));
            Equal("Resolved", Scalar(fixture, "SELECT Status FROM Issues"));
        }

        private static void TestRejectedRestore(
            Scope scope, int version, string damageSql, int manifestVersion, bool omitImage = false)
        {
            SeedLive(scope);
            var fixture = CreateFixture(scope, version);
            if (damageSql.Length > 0) Execute(fixture, damageSql);
            var backup = CreateArchive(scope, fixture, manifestVersion, omitImage);
            var before = File.ReadAllBytes(scope.Database.DatabasePath);
            var archiveBefore = File.ReadAllBytes(backup);
            Throws<Exception>(() => scope.Backups.RestoreBackup(backup),
                error => error is SQLiteException || error is InvalidDataException);
            True(before.SequenceEqual(File.ReadAllBytes(scope.Database.DatabasePath)), "Live database unchanged");
            True(archiveBefore.SequenceEqual(File.ReadAllBytes(backup)), "Failed archive unchanged");
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
            Equal("Live issue", scope.Database.GetAll().Single().Title);
            Equal(0, Directory.GetDirectories(Path.GetDirectoryName(scope.Database.DatabasePath),
                ".bimissue-restore-*").Length);
        }

        private static void TestReplacementRollback(Scope scope, int version, bool omitImage)
        {
            SeedLive(scope);
            var before = File.ReadAllBytes(scope.Database.DatabasePath);
            var directory = Path.Combine(scope.Root, "replacement");
            Directory.CreateDirectory(directory);
            var staged = Path.Combine(directory, "issues.db");
            File.Copy(CreateFixture(scope, version), staged);
            if (omitImage)
                using (var c = Open(staged)) IssueDatabaseMigrator.Migrate(c, scope.Database.Owner);
            var attachments = Path.Combine(directory, "attachments");
            Directory.CreateDirectory(attachments);
            if (!omitImage) WriteFile(Path.Combine(attachments, ImageRelativePath()), "fixture image");
            // Fault injection at the swap boundary: invalid installed schema or missing attachment.
            // Invoke the actual replacement implementation without adding production test hooks.
            var method = typeof(IssueBackupService).GetMethod(
                "ReplaceCurrentData", BindingFlags.Instance | BindingFlags.NonPublic);
            Throws<TargetInvocationException>(() => method.Invoke(scope.Backups,
                new object[] { staged, attachments, directory }),
                error => error.InnerException is InvalidDataException);
            True(before.SequenceEqual(File.ReadAllBytes(scope.Database.DatabasePath)), "Previous database restored");
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
            Equal("Live issue", scope.Database.GetAll().Single().Title);
        }

        private static void TestStatusMapping()
        {
            var issueStatuses = new[] { IssueStatus.Open, IssueStatus.InProgress,
                IssueStatus.Pending, IssueStatus.InReview, IssueStatus.Closed };
            var clashStatuses = new[] { ClashResultStatus.New, ClashResultStatus.Active,
                ClashResultStatus.Reviewed, ClashResultStatus.Resolved, ClashResultStatus.Approved };
            var pushTargets = new[] { ClashResultStatus.Active, ClashResultStatus.Reviewed,
                ClashResultStatus.Reviewed, ClashResultStatus.Reviewed, ClashResultStatus.Approved };
            // Rows follow issueStatuses, columns follow clashStatuses.
            var equivalent = new[] { "11000", "00100", "00100", "00100", "00011" };
            var protectedPush = new[] { "00100", "11000", "11000", "11000", "11100" };
            for (var i = 0; i < issueStatuses.Length; i++)
            {
                Equal(pushTargets[i], ClashIntegrationService.MapIssueStatusToClashStatus(issueStatuses[i]));
                for (var c = 0; c < clashStatuses.Length; c++)
                {
                    Equal(equivalent[i][c] == '1',
                        ClashIntegrationService.AreStatusesEquivalent(issueStatuses[i], clashStatuses[c]));
                    Equal(protectedPush[i][c] == '1',
                        ClashIntegrationService.ShouldPushIssueStatus(issueStatuses[i], clashStatuses[c], true));
                    Equal(equivalent[i][c] == '0',
                        ClashIntegrationService.ShouldPushIssueStatus(issueStatuses[i], clashStatuses[c], false));
                    var pulled = c < 2 ? IssueStatus.Open : c > 2 ? IssueStatus.Closed
                        : (i >= 1 && i <= 3 ? issueStatuses[i] : IssueStatus.InProgress);
                    Equal(pulled, ClashIntegrationService.MapClashStatusToIssueStatus(clashStatuses[c], issueStatuses[i]));
                }
            }
        }

        private static string CreateFixture(Scope scope, int version)
        {
            var path = Path.Combine(scope.Root, Guid.NewGuid().ToString("N") + ".db");
            var scripts = Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures"), "*.sql")
                .OrderBy(file => file, StringComparer.Ordinal).ToArray();
            Equal(18, scripts.Length);
            for (var schema = 1; schema <= version; schema++)
            {
                Execute(path, File.ReadAllText(scripts[schema - 1]));
                if (schema == 8)
                {
                    Execute(path, "INSERT INTO Issues (Id,Title,Description,Status,Priority,Assignee,CreatedAtUtc,"
                        + "UpdatedAtUtc,SourceType,SourceReference,ViewpointReference,DueDate,Level,Location) VALUES ('"
                        + IssueId + "','Historical issue','description','Resolved','High','Alice','" + Stamp
                        + "','" + Stamp + "','Clash','test:result','viewpoint','2026-02-01','L02','Grid A');"
                        + "INSERT INTO IssueImages VALUES ('" + ImageId + "','" + IssueId + "','"
                        + ImageRelativePath() + "','" + Stamp + "');"
                        + "INSERT INTO IssueHistory VALUES ('" + ImageId + "','" + IssueId + "','Created','Alice','"
                        + Stamp + "');"
                        + "INSERT INTO IssueHistoryChanges VALUES ('" + ImageId + "','Title',NULL,'Historical issue');");
                }
            }
            if (version >= 16)
            {
                Execute(path, "UPDATE Issues SET RootCause='Design Conflict',PinX=1.5,PinY=2.5,PinZ=3.5,"
                    + "IssueType='Clash',IssueSubtype='Hard Clash',StartDate='2026-01-01',IsPublished=0;"
                    + "INSERT INTO IssueComments VALUES ('" + ImageId + "','" + IssueId + "','Alice','historic comment','" + Stamp + "');"
                    + "INSERT INTO IssueWatchers VALUES ('" + IssueId + "','Bob');"
                    + "INSERT INTO CustomFieldDefinitions (Id,Name,FieldType,CreatedAtUtc) VALUES ('" + ImageId + "','Discipline','Text','" + Stamp + "');"
                    + "INSERT INTO IssueCustomFieldValues VALUES ('" + IssueId + "','" + ImageId + "','custom value');"
                    + "INSERT INTO IssueAttachments VALUES ('" + ImageId + "','" + IssueId + "','note.txt','"
                    + AttachmentRelativePath() + "',10,'" + Stamp + "');"
                    + "INSERT INTO SavedFilterViews (Id,Name,CreatedAtUtc) VALUES ('" + ImageId + "','My filter','" + Stamp + "');"
                    + "INSERT INTO SyncHistoryLog (Id,Direction,OccurredAtUtc) VALUES ('" + ImageId + "','Export','" + Stamp + "');"
                    + "INSERT INTO DeletedIssueTombstones (IssueId,DeletedAtUtc) VALUES ('" + ImageId + "','" + Stamp + "');");
            }
            if (version == 18)
            {
                using var connection = Open(path);
                using var transaction = connection.BeginTransaction();
                scope.Database.Owner.Write(connection, transaction);
                transaction.Commit();
            }
            if (version >= 17)
                Execute(path, "INSERT INTO ClashTestSnapshots (TestOrder,TestGuid,TestName,CapturedAtUtc)"
                    + " VALUES (0,'" + ImageId + "','Historical test','" + Stamp + "');");
            Equal((long)version, Scalar(path, "SELECT Version FROM SchemaInfo"));
            return path;
        }

        private static string CreateArchive(Scope scope, string database, int version, bool omitImage = false)
        {
            var path = Path.Combine(scope.Root, Guid.NewGuid().ToString("N") + ".bimbackup");
            var attachments = Convert.ToInt64(Scalar(database,
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='IssueAttachments'")) > 0
                && Convert.ToInt64(Scalar(database, "SELECT COUNT(*) FROM IssueAttachments")) > 0;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                var manifest = new XDocument(new XElement("BimIssueManagerBackup",
                    new XAttribute("FormatVersion", 1),
                    new XElement("DatabaseSchemaVersion", version),
                    new XElement("ModelKeyHash", IssueDatabase.GetModelKeyHash(scope.ModelKey)),
                    new XElement("AttachmentCount", (omitImage ? 0 : 1) + (attachments ? 1 : 0))));
                using (var stream = zip.CreateEntry("manifest.xml").Open()) manifest.Save(stream);
                zip.CreateEntryFromFile(database, "issues.db");
                if (!omitImage) AddText(zip, "attachments/" + ImageRelativePath(), "fixture image");
                if (attachments) AddText(zip, "attachments/" + AttachmentRelativePath(), "file bytes");
            }
            return path;
        }

        private static void AssertCurrent(string path)
        {
            Equal(18, IssueDatabase.CurrentSchemaVersion);
            Equal(18L, Scalar(path, "SELECT Version FROM SchemaInfo"));
            Equal("ok", Scalar(path, "PRAGMA integrity_check;"));
            Equal(1L, Scalar(path, "SELECT COUNT(*) FROM sqlite_master WHERE name='ClashTestSnapshots'"));
        }

        private static string ImageRelativePath() => "images/" + IssueId + "/" + ImageId + ".png";
        private static string AttachmentRelativePath() => "files/" + IssueId + "/" + ImageId + ".txt";
        private static void SeedLive(Scope scope)
        {
            scope.Database.Add(new Issue("Live issue", "", IssueStatus.Open, IssuePriority.Normal));
            WriteFile(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt"), "live bytes");
        }
        private static void AddText(ZipArchive archive, string path, string text)
        {
            using (var writer = new StreamWriter(archive.CreateEntry(path).Open())) writer.Write(text);
        }
        private static void WriteFile(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }
        private static SQLiteConnection Open(string path)
        {
            var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder
                { DataSource = path, Version = 3, Pooling = false }.ToString());
            connection.Open();
            return connection;
        }
        private static void Execute(string path, string sql)
        {
            using (var connection = Open(path))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }
        private static object Scalar(string path, string sql)
        {
            using (var connection = Open(path))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sql;
                return command.ExecuteScalar();
            }
        }
        private static void True(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        private static void Equal(object expected, object actual)
        {
            if (!Equals(expected, actual))
                throw new Exception("Expected " + expected + ", got " + actual);
        }
        private static void Throws<T>(Action action, Func<T, bool> predicate = null) where T : Exception
        {
            try { action(); }
            catch (T error)
            {
                if (predicate == null || predicate(error)) return;
                throw;
            }
            throw new Exception("Expected " + typeof(T).Name);
        }
        private static void Run(string name, Action<Scope> test)
        {
            try
            {
                var run = System.Threading.Tasks.Task.Run(() => { using (var scope = new Scope()) test(scope); });
                if (!((IAsyncResult)run).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(75)))
                {
                    Console.Error.WriteLine("TIMEOUT " + name);
                    Environment.Exit(2);
                }
                run.GetAwaiter().GetResult();
                _passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception error)
            {
                _failed++;
                Console.WriteLine("FAIL " + name + ": " + error);
            }
        }

        private sealed class Scope : IDisposable
        {
            internal string Root { get; } = Path.Combine(Path.GetTempPath(),
                "BIMR-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            internal string ModelKey => Path.Combine(Root, "test-model.nwf");
            internal IssueDatabase Database { get; }
            internal IssueBackupService Backups { get; }
            internal Scope()
            {
                Directory.CreateDirectory(Root);
                Database = OpenDatabase();
                True(Database.DatabasePath.StartsWith(Root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase), "Database must stay in test directory");
                Backups = new IssueBackupService(Database, ModelKey);
            }
            internal IssueDatabase OpenDatabase() =>
                new IssueDatabase(ModelKey, DatabaseStorageMode.SharedSiblingFolder, null, false);
            public void Dispose()
            {
                Database.Dispose();
                SQLiteConnection.ClearAllPools();
                // Root is created here with a unique prefix, never supplied by the user.
                var fullRoot = Path.GetFullPath(Root);
                var tempPrefix = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar + "BIMR-";
                if (!fullRoot.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Refusing cleanup outside the test root.");
                Directory.Delete(fullRoot, true);
            }
        }
    }
}
