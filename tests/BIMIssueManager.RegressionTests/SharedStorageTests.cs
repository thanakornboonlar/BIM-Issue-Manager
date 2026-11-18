using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using System.Drawing;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunSharedStorageTests()
        {
            RunFiles("Reader cannot write, force takeover, restore, or release owner lock", scope =>
            {
                using var other = scope.OpenDatabase();
                True(other.IsReadOnly && !other.TryAcquireWriteLock(true), "Contender is read-only");
                Throws<InvalidOperationException>(() => other.Add(new Issue("Denied", "", IssueStatus.Open, IssuePriority.Normal)));
                Throws<InvalidOperationException>(() => new AddIn.Infrastructure.Backup.IssueBackupService(other, scope.ModelKey).RestoreBackup("invalid"));
                other.ReleaseWriteLock();
                True(scope.Database.TryAcquireWriteLock(), "Writer retained ownership");
                scope.Database.Dispose();
                True(other.TryAcquireWriteLock(), "Reader promoted after release");
                other.Dispose();
                using var next = scope.OpenDatabase();
                True(next.HoldsWriteLock, "Short-lived session released handle");
            });
            RunProcess("Cross-process acquire race and recovery after process termination", Race);
            RunProcess("Idle heartbeat advances without database traffic", scope =>
            {
                var path = DatabaseStorageResolver.GetLockFilePath(scope.Database.DatabasePath);
                var initial = File.GetLastWriteTimeUtc(path);
                True(SpinWait.SpinUntil(() => File.GetLastWriteTimeUtc(path) > initial, 40000), "Idle heartbeat timed out");
            });
            RunFiles("Missing database demotes writer before next mutation", scope =>
            {
                SeedLive(scope);
                var path = scope.Database.DatabasePath;
                File.Move(path, path + ".offline");
                Throws<InvalidOperationException>(() => scope.Database.Add(new Issue("Denied", "", IssueStatus.Open, IssuePriority.Normal)));
                True(scope.Database.IsReadOnly && !File.Exists(path), "Missing database not recreated");
                File.Move(path + ".offline", path);
                Equal("Live issue", scope.Database.GetAll().Single().Title);
            });
            RunFiles("Malformed, future, active local and inaccessible lock fail closed", scope =>
            {
                var path = DatabaseStorageResolver.GetLockFilePath(scope.Database.DatabasePath);
                string record;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream)) record = reader.ReadToEnd();
                scope.Database.Dispose();
                foreach (var damaged in new[] { "broken", record.Replace(record.Split('\n').Last(), "HeartbeatUtc=" + DateTime.UtcNow.AddHours(2).ToString("O")),
                    string.Join("\n", record.Split('\n').Select(x => x.StartsWith("HeartbeatUtc=") || x.StartsWith("AcquiredAtUtc=")
                        ? x.Substring(0,x.IndexOf('=')+1) + Stamp : x)) })
                {
                    File.WriteAllText(path, damaged);
                    using var db = scope.OpenDatabase();
                    True(db.IsReadOnly && !db.TryAcquireWriteLock(true), "Rejected uncertain owner");
                }
                using var denied = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                using var blocked = scope.OpenDatabase();
                True(blocked.IsReadOnly, "Inaccessible lock");
            });
            RunFiles("Detected cloud replica is read-only", scope =>
            {
                var key = Path.Combine(scope.Root, "OneDrive", "model.nwf");
                Directory.CreateDirectory(Path.GetDirectoryName(key));
                var destination = DatabaseStorageResolver.TryResolveSiblingPath(key);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                var fixture = new DatabaseLocationInfo { DatabasePath = destination, RequestedMode = DatabaseStorageMode.LocalAppData,
                    EffectiveMode = DatabaseStorageMode.LocalAppData };
                using (var seed = new IssueDatabase(key, DatabaseStorageMode.LocalAppData, null, fixture)) seed.Add(new Issue("Cloud replica"));
                using var db = new IssueDatabase(key, DatabaseStorageMode.SharedSiblingFolder);
                True(db.IsReadOnly && !db.TryAcquireWriteLock(true), "Replicas cannot coordinate ownership");
            });
            RunFiles("Invalid shared selection cannot silently use local storage", scope =>
                Throws<IOException>(() => new IssueDatabase(scope.ModelKey, DatabaseStorageMode.CustomSharedFolder, "relative")));
            RunFiles("Isolated LocalAppData mode writes without shared lock", scope =>
            {
                var local = new DatabaseLocationInfo { DatabasePath = Path.Combine(scope.Root, "local", "issues.db"),
                    RequestedMode = DatabaseStorageMode.LocalAppData, EffectiveMode = DatabaseStorageMode.LocalAppData };
                using var db = new IssueDatabase(scope.ModelKey, DatabaseStorageMode.LocalAppData, null, local);
                db.Add(new Issue("Local", "", IssueStatus.Open, IssuePriority.Normal));
                Equal("Local", db.GetAll().Single().Title);
                True(!File.Exists(DatabaseStorageResolver.GetLockFilePath(db.DatabasePath)), "No local lock file");
            });
            RunFiles("Aborted database registration cleans published media", scope =>
            {
                var missing = Guid.NewGuid();
                var service = new IssueAttachmentService(scope.Database);
                var source = Path.Combine(scope.Root, "missing-owner.txt");
                File.WriteAllText(source, "data");
                Throws<InvalidOperationException>(() => service.AddAttachment(missing, source));
                using var image = new Bitmap(2, 2);
                Throws<InvalidOperationException>(() => new IssueImageService(scope.Database).AddSnapshot(missing, image));
                Equal(0, Directory.GetFiles(scope.Database.ImageStorageDirectory, "*", SearchOption.AllDirectories).Length);
            });
            RunFiles("Reopen reconciles interrupted file operations against committed rows", scope =>
            {
                SeedLive(scope);
                var issue = scope.Database.GetAll().Single();
                var media = new IssueAttachmentService(scope.Database);
                var source = Path.Combine(scope.Root, "recover.txt");
                File.WriteAllText(source, "recover");
                var original = media.GetAttachmentPath(media.AddAttachment(issue.Id, source));
                scope.Database.Dispose();
                var dir = Path.GetDirectoryName(original);
                File.Move(original, Path.Combine(dir, ".bim-media-" + Path.GetFileName(original) + ".bimremoved"));
                var abandoned = Guid.NewGuid().ToString("D") + ".txt";
                File.WriteAllText(Path.Combine(dir, abandoned), "unregistered");
                File.WriteAllText(Path.Combine(dir, ".bim-media-" + abandoned + ".bimadding"), "");
                using var db = scope.OpenDatabase();
                Equal("recover", File.ReadAllText(original));
                Equal(1, Directory.GetFiles(dir).Length);
            });
            RunFiles("Locked image and attachment preserve both rows and bytes", scope =>
            {
                SeedLive(scope);
                var id = scope.Database.GetAll().Single().Id;
                var media = new IssueAttachmentService(scope.Database);
                var source = Path.Combine(scope.Root, "note.txt");
                File.WriteAllText(source, "original");
                var attachment = media.AddAttachment(id, source);
                using (File.OpenRead(media.GetAttachmentPath(attachment)))
                    Throws<IOException>(() => media.RemoveAttachment(id, attachment));
                Equal(1, media.GetAttachments(id).Count);
                Equal("original", File.ReadAllText(media.GetAttachmentPath(attachment)));
                var images = new IssueImageService(scope.Database);
                using var bitmap = new Bitmap(2, 2);
                var image = images.AddSnapshot(id, bitmap);
                using (File.OpenRead(images.GetImagePath(image)))
                    Throws<IOException>(() => images.DeleteIssue(id));
                Equal(1, images.GetIssueImages(id).Count);
                Equal(1, scope.Database.GetAll().Count);
                images.DeleteIssue(id);
                True(!File.Exists(images.GetImagePath(image)) && !File.Exists(media.GetAttachmentPath(attachment)), "Media removed");
            });
        }

        private static int LockWorker(string root, string worker)
        {
            if (!SpinWait.SpinUntil(() => File.Exists(Path.Combine(root,"go")), 15000)) return 2;
            using var db = new IssueDatabase(Path.Combine(root, "test-model.nwf"), DatabaseStorageMode.SharedSiblingFolder);
            var result = Path.Combine(root, worker);
            File.WriteAllText(result + ".tmp", db.HoldsWriteLock ? "writer" : "reader");
            File.Move(result + ".tmp", result);
            if (db.HoldsWriteLock && !SpinWait.SpinUntil(() => File.Exists(Path.Combine(root, "release")), 30000))
                return 3;
            return 0;
        }

        private static void Race(Scope scope)
        {
            scope.Database.Dispose();
            var children = new System.Collections.Generic.List<Process>();
            try
            {
                for (int i = 0; i < 4; i++)
                    children.Add(StartWorker(scope, "--lock-worker", "worker" + i));
                File.WriteAllText(Path.Combine(scope.Root, "go"), "");
                True(SpinWait.SpinUntil(() => Enumerable.Range(0, 4).All(i => File.Exists(Path.Combine(scope.Root, "worker" + i))), 15000), "Worker timeout");
                var winners = Enumerable.Range(0, 4).Where(i => File.ReadAllText(Path.Combine(scope.Root, "worker"+i)) == "writer").ToArray();
                Equal(1, winners.Length);
                var owner = children[winners.Single()];
                StopWorker(owner);
                using var replacement = scope.OpenDatabase();
                True(replacement.HoldsWriteLock, "Recovered dead worker's lock");
            }
            finally
            {
                File.WriteAllText(Path.Combine(scope.Root, "release"), "");
                foreach (var process in children)
                {
                    StopWorker(process);
                    process.Dispose();
                }
            }
        }
    }
}
