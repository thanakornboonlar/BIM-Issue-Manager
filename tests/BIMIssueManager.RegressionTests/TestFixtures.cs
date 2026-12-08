using System;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static string CreateFixture(Scope scope, int version)
        {
            var path = Path.Combine(scope.Root, Guid.NewGuid().ToString("N") + ".db");
            var scripts = Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures"), "*.sql")
                .OrderBy(file => file, StringComparer.Ordinal).ToArray();
            Equal(22, scripts.Length);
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
            if (version >= 18)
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
            Equal(22, IssueDatabase.CurrentSchemaVersion);
            Equal(22L, Scalar(path, "SELECT Version FROM SchemaInfo"));
            Equal("ok", Scalar(path, "PRAGMA integrity_check;"));
            Equal(1L, Scalar(path, "SELECT COUNT(*) FROM sqlite_master WHERE name='ClashTestSnapshots'"));
            var columns = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var connection = Open(path))
            {
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA table_info(Issues);";
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            columns.Add(reader.GetString(1));
                        }
                    }
                }
                foreach (var col in new[] { "CoordinateMode", "PinMetersX", "PinMetersY", "PinMetersZ", "CameraJson", "ElementRefsJson", "CreatedBy", "UpdatedBy", "ClosedBy", "ClosedAtUtc" })
                {
                    True(columns.Contains(col), "Missing v20 column: " + col);
                }

                var imageColumns = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA table_info(IssueImages);";
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            imageColumns.Add(reader.GetString(1));
                        }
                    }
                }
                True(imageColumns.Contains("ImageRole"), "Missing v21 IssueImages.ImageRole column");
            }
        }

        private static string ImageRelativePath() => "images/" + IssueId + "/" + ImageId + ".png";
        private static string AttachmentRelativePath() => "files/" + IssueId + "/" + ImageId + ".txt";
        private static XElement MediaRecord(DatabaseOwner owner, Guid operation, string kind, string relativePath) =>
            new XElement("media", new XAttribute("database", owner.DatabaseId), new XAttribute("storage", owner.StorageHash),
                new XAttribute("id", operation), new XAttribute("kind", kind), new XAttribute("owner", Guid.NewGuid()),
                new XAttribute("utc", DateTime.UtcNow.ToString("O")), new XAttribute("phase", "prepared"),
                new XElement("path", relativePath));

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
                var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
                if (!string.Equals(Path.GetDirectoryName(fullRoot), temp, StringComparison.OrdinalIgnoreCase)
                    || !Path.GetFileName(fullRoot).StartsWith("BIMR-", StringComparison.Ordinal)
                    || (File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Refusing cleanup outside the test root.");
                Directory.Delete(fullRoot, true);
            }
        }
    }
}
