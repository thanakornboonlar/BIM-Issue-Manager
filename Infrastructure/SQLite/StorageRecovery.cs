using System;
using System.IO;
using System.Globalization;
using System.Xml.Linq;
using System.Xml;
using System.Linq;
using System.Text;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    // Recovery must precede SQLite initialization: the canonical database can temporarily be absent.
    internal static class StorageRecovery
    {
        internal static Action<string> TestCheckpoint;
        internal static void Prepare(string stage, string database, string session, DatabaseOwner owner)
        {
            Mark(stage, "operation.xml", new XElement("operation",
                new XAttribute("model", owner.ModelPathHash), new XAttribute("db", owner.DatabaseId), new XAttribute("storage", IssueDatabase.GetModelKeyHash(database)), new XAttribute("target", Path.GetFileName(database)), new XAttribute("session", session),
                new XAttribute("utc", DateTime.UtcNow.ToString("O")), new XAttribute("stage", Path.GetFileName(stage))).ToString());
        }

        private static bool OwnsStage(string stage, string database, string name, string modelHash)
        {
            var path = Path.Combine(stage, "operation.xml");
            if (!Exists(path)) return false;
            if (new FileInfo(path).Length > 2048) throw new InvalidDataException("Oversized storage record: " + stage);
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2048 });
            var doc = XElement.Load(reader);
            var target = (string)doc.Attribute("target");
            if ((string)doc.Attribute("model") != modelHash || !Guid.TryParse((string)doc.Attribute("db"), out var dbId))
                throw new InvalidDataException("Recovery belongs to another model or predates database ownership. Preserve " + stage);
            var candidates = Exists(Path.Combine(stage, "swap.intent"))
                ? new[] { database, Path.Combine(stage, "previous-issues.db"), Path.Combine(stage, "issues.db") }
                : new[] { database };
            foreach (var candidate in candidates)
            {
                if (!Exists(candidate)) continue;
                using var c = new System.Data.SQLite.SQLiteConnection(new System.Data.SQLite.SQLiteConnectionStringBuilder
                    { DataSource = candidate, ReadOnly = true, FailIfMissing = true }.ToString());
                c.Open();
                var owner = DatabaseOwner.Read(c);
                if (owner.DatabaseId != dbId || owner.ModelPathHash != modelHash || owner.StorageHash != IssueDatabase.GetModelKeyHash(database))
                    throw new InvalidDataException("Recovery database identity mismatch. Preserve " + stage);
            }
            if ((string)doc.Attribute("storage") != IssueDatabase.GetModelKeyHash(database) || doc.Name != "operation" || (string)doc.Attribute("stage") != name ||
                string.IsNullOrWhiteSpace(target) || Path.GetFileName(target) != target ||
                !Guid.TryParse((string)doc.Attribute("session"), out _) ||
                !DateTime.TryParseExact((string)doc.Attribute("utc"), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc) ||
                utc.Kind != DateTimeKind.Utc) throw new InvalidDataException("Invalid storage record: " + stage);
            return string.Equals(target, Path.GetFileName(database), StringComparison.OrdinalIgnoreCase);
        }

        internal static void Mark(string stage, string name, string value)
        {
            var target = Path.Combine(stage, name);
            using (var f = new FileStream(target + ".new", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }
            File.Move(target + ".new", target);
        }

        internal static void Recover(string database, Action fence, string modelHash)
        {
            var dir = Path.GetDirectoryName(database);
            foreach (var prefix in new[] { ".bimissue-restore-", ".copy-" })
            {
                var dirs = Directory.EnumerateDirectories(dir, prefix + "*").Take(33).ToArray();
                if (dirs.Length > 32) throw new InvalidDataException("Too many pending storage operations.");
                foreach (var stage in dirs)
                {
                    var name = Path.GetFileName(stage);
                    var finished = name.EndsWith(".finished", StringComparison.Ordinal);
                    var original = finished ? name.Substring(0, name.Length - ".finished".Length) : name;
                    if (!Guid.TryParseExact(original.Substring(prefix.Length), "N", out _)) continue;
                    var marker = Path.Combine(stage, "swap.intent");
                    fence();
                    VerifyDirectory(stage);
                    var owns = OwnsStage(stage, database, original, modelHash);
                    if (Exists(Path.Combine(stage, "operation.xml")) && !owns) continue;
                    if (finished)
                    {
                        if (owns) Directory.Delete(stage, true);
                        continue;
                    }
                    if (!Exists(marker))
                    {
                        if (Exists(Path.Combine(stage, "previous-issues.db")))
                            throw new IOException("Previous restore requires inspection: " + stage);
                        if (owns) Finish(stage);
                        continue;
                    }
                    if (!owns) throw new InvalidDataException("Unidentified storage transaction: " + stage);
                    if (new FileInfo(marker).Length > 128) throw new InvalidDataException("Invalid storage intent: " + stage);
                    var intent = File.ReadAllText(marker);
                    if (prefix == ".copy-" && intent == "copy")
                    {
                        var installed = Path.Combine(dir, "attachments");
                        var staged = Path.Combine(stage, "attachments");
                        if (!Exists(database))
                        {
                            if (!Exists(staged) && Exists(installed))
                            {
                                fence();
                                Directory.Move(installed, staged);
                            }
                        }
                        else
                        {
                            if (Exists(Path.Combine(stage, "issues.db")) || !Exists(installed))
                                throw new IOException("Ambiguous copy destination. Inspect " + stage);
                            Backup.IssueBackupService.ValidateAttachmentReferences(database, installed);
                        }
                    }
                    else if (prefix == ".bimissue-restore-" && (intent == "restore" || intent == "restore-with-files"))
                    {
                        var validated = Path.Combine(stage, "validated");
                        if (!Exists(validated))
                            UndoRestore(database, stage, intent == "restore-with-files", fence);
                        else
                        {
                            var validatedMarker = new FileInfo(validated).Length <= 8 ? File.ReadAllText(validated) : string.Empty;
                            if (!validatedMarker.StartsWith("v", StringComparison.Ordinal) ||
                                !int.TryParse(validatedMarker.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var schema) ||
                                schema < 18 || schema > IssueDatabase.CurrentSchemaVersion ||
                                validatedMarker != "v" + schema.ToString(CultureInfo.InvariantCulture) ||
                                !Exists(database) || !Exists(Path.Combine(dir, "attachments")))
                                throw new InvalidDataException("Cannot confirm installed restore. Preserve " + stage);
                            Backup.IssueBackupService.ValidateDatabase(database, schema);
                            Backup.IssueBackupService.ValidateAttachmentReferences(database, Path.Combine(dir, "attachments"));
                        }
                    }
                    else throw new InvalidDataException("Unknown storage intent: " + stage);
                    fence();
                    // Detach recovery evidence atomically before recursive cleanup.
                    Finish(stage);
                }
            }
        }

        internal static void Finish(string stage)
        {
            var done = stage + ".finished";
            Directory.Move(stage, done);
            Directory.Delete(done, true);
        }

        private static bool Exists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static void VerifyDirectory(string root)
        {
            var pending = new System.Collections.Generic.Stack<string>();
            pending.Push(root);
            int count = 0;
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked recovery directory: " + dir);
                foreach (var path in Directory.EnumerateFileSystemEntries(dir))
                {
                    if (++count > 200000) throw new InvalidDataException("Oversized storage recovery tree: " + root);
                    var attrs = File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked recovery file: " + path);
                    if ((attrs & FileAttributes.Directory) != 0) pending.Push(path);
                }
            }
        }

        internal static void UndoRestore(string db, string stage, bool hadFiles, Action fence)
        {
            var old = Path.Combine(stage, "previous-issues.db");
            var oldFiles = Path.Combine(stage, "previous-attachments");
            var files = Path.Combine(Path.GetDirectoryName(db), "attachments");
            var stagedFiles = Path.Combine(stage, "attachments");
            if (Exists(oldFiles) || !hadFiles)
            {
                fence();
                if (Exists(files) && !Exists(stagedFiles)) Directory.Move(files, stagedFiles);
                fence();
                if (Exists(oldFiles)) Directory.Move(oldFiles, files);
            }
            if (Exists(old))
            {
                fence();
                if (Exists(db)) File.Move(db, Path.Combine(stage,"issues.db"));
                fence();
                File.Move(old, db);
            }
            if (!Exists(db) || (hadFiles && !Exists(files)))
                throw new IOException("Previous data unavailable. Preserve recovery files at " + stage);
        }
    }
}
