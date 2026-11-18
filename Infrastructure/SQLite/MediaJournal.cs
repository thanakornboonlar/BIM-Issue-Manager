using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    // SQLite rows (or the exact ImageEdited history ID) decide the outcome after a crash.
    internal sealed class MediaJournal
    {
        internal static Action<string> TestCheckpoint;
        private readonly IssueDatabase db;
        private readonly Guid id;
        private readonly string kind;
        private readonly string[] paths;
        private readonly string owner;
        private readonly DateTime created;
        private readonly string root;
        private string Manifest => Path.Combine(root, id.ToString("N") + ".xml");
        private string Stage(int i) => Path.Combine(root, id.ToString("N") + "-" + i + ".stage");
        private string Previous(int i) => Stage(i) + ".old";
        private string Target(int i) => Path.Combine(db.ImageStorageDirectory, paths[i].Replace('/', Path.DirectorySeparatorChar));

        private MediaJournal(IssueDatabase db, Guid id, string kind, string[] paths, string owner, DateTime created)
        {
            this.db = db;
            this.id = id;
            this.kind = kind;
            this.paths = paths;
            this.owner = owner;
            this.created = created;
            root = Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-recovery");
            if ((kind != "add" && kind != "replace" && kind != "remove") || paths.Length == 0 ||
                paths.Length > 4096 || (kind != "remove" && paths.Length != 1) ||
                paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
                throw new InvalidDataException("Invalid media recovery operation.");
            foreach (var path in paths)
            {
                var p = path.Split('/');
                if (p.Length != 3 || (p[0] != "images" && p[0] != "files") ||
                    (!Guid.TryParseExact(p[1], "D", out var issueId) || p[1] != issueId.ToString("D")) || p[2].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(p[2]), "D", out var mediaId) ||
                     p[2] != mediaId.ToString("D") + Path.GetExtension(p[2]).ToLowerInvariant()) ||
                    (p[0] == "images" && !p[2].EndsWith(".png", StringComparison.Ordinal)) ||
                    (kind == "replace" && p[0] != "images") || p[2].EndsWith(".") || p[2].EndsWith(" "))
                    throw new InvalidDataException("Invalid managed path in recovery journal.");
                CheckLinks(Path.Combine(db.ImageStorageDirectory, path.Replace('/', Path.DirectorySeparatorChar)), Path.GetDirectoryName(db.DatabasePath));
            }
            CheckLinks(root, Path.GetDirectoryName(db.DatabasePath));
        }

        private static void CheckLinks(string path, string stop)
        {
            while (!string.Equals(path, stop, StringComparison.OrdinalIgnoreCase))
            {
                if (Present(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked recovery path is unsafe: " + path);
                path = Path.GetDirectoryName(path);
                if (path == null) throw new InvalidDataException("Recovery path outside storage.");
            }
        }

        private static bool Present(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static MediaJournal Start(IssueDatabase db, string kind, IEnumerable<string> targets, Guid? operationId = null)
        {
            var prefix = Path.GetFullPath(db.ImageStorageDirectory) + Path.DirectorySeparatorChar;
            var relative = targets.Select(Path.GetFullPath).Select(p =>
            {
                if (!p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid media destination.");
                return p.Substring(prefix.Length).Replace('\\','/');
            }).ToArray();
            var journal = new MediaJournal(db, operationId ?? Guid.NewGuid(), kind, relative, db.RecoverySession, DateTime.UtcNow);
            db.EnsureWritable();
            Directory.CreateDirectory(journal.root);
            journal.Save("prepared");
            return journal;
        }

        private void Save(string phase)
        {
            db.EnsureWritable();
            var doc = new XElement("media", new XAttribute("database", db.Owner.DatabaseId), new XAttribute("storage", db.Owner.StorageHash), new XAttribute("id", id), new XAttribute("kind", kind),
                new XAttribute("owner", owner), new XAttribute("utc", created.ToString("O")), new XAttribute("phase", phase),
                paths.Select(p => new XElement("path", p)));
            if (System.Text.Encoding.UTF8.GetByteCount(doc.ToString()) > 1024*1024 - 128)
                throw new InvalidDataException("Media operation exceeds the recovery journal size limit.");
            var temp = Manifest + ".new";
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { doc.Save(file); file.Flush(true); }
            if (phase == "prepared") File.Move(temp, Manifest);
            else File.Replace(temp, Manifest, null);
        }

        private void Check(string point)
        {
            TestCheckpoint?.Invoke(kind + "." + point);
            db.EnsureWritable();
        }

        internal static T Add<T>(IssueDatabase db, string target, Action<string> write, Func<T> register)
        {
            if (Present(target)) throw new IOException("Media file already exists: " + target);
            var j = Start(db, "add", new[] { target });
            bool committed = false;
            try
            {
                j.Check("prepared");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                write(j.Stage(0));
                Flush(j.Stage(0));
                j.Check("staged");
                File.Move(j.Stage(0), target);
                j.Save("published");
                j.Check("published");
                var value = register();
                committed = true;
                j.Check("committed");
                return value;
            }
            finally { j.Finish(committed); }
        }

        internal static void Replace(IssueDatabase db, string target, Action<string> write, Action<Guid> register, Guid? operationId = null)
        {
            if (!Present(target)) throw new FileNotFoundException("Original image is missing.", target);
            var j = Start(db, "replace", new[] { target }, operationId);
            bool committed = false;
            try
            {
                write(j.Stage(0));
                Flush(j.Stage(0));
                j.Check("staged");
                File.Replace(j.Stage(0), target, j.Previous(0));
                j.Save("published");
                j.Check("published");
                register(j.id);
                committed = true;
                j.Check("committed");
            }
            finally { j.Finish(committed); }
        }

        private static void Flush(string path)
        {
            using (var file = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.Read)) file.Flush(true);
        }

        internal static void Remove(IssueDatabase db, IEnumerable<string> targets, Action remove)
        {
            var list = targets.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (list.Length == 0) { remove(); return; }
            var j = Start(db, "remove", list);
            bool committed = false;
            try
            {
                for (int i = 0; i < list.Length; i++)
                {
                    j.Check("staging");
                    if (Present(list[i])) File.Move(list[i], j.Previous(i));
                }
                j.Save("published");
                j.Check("published");
                remove();
                committed = true;
                j.Check("committed");
            }
            finally { j.Finish(committed); }
        }

        private void Finish(bool committed)
        {
            try { Resolve(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                e is InvalidOperationException || e is System.Data.Common.DbException)
            {
                string outcome = committed ? "SQLite commit confirmed." : "SQLite outcome needs verification.";
                string message = outcome + " Pending " + kind + " recovery at " + Manifest + ". " + e.Message;
                if (db.IsReadOnly) throw new InvalidOperationException(message, e);
                throw new IOException(message, e);
            }
        }

        private void Resolve()
        {
            for (int i = 0; i < paths.Length; i++)
            {
                db.EnsureWritable();
                string target = Target(i), old = Previous(i), staged = Stage(i);
                CheckLinks(old, root);
                CheckLinks(staged, root);
                var parts = paths[i].Split('/');
                Guid issue = Guid.Parse(parts[1]);
                Guid media = Guid.Parse(Path.GetFileNameWithoutExtension(parts[2]));
                bool exists = db.HasMediaReference(parts[0] == "images", issue, media, paths[i]);
                if (kind == "replace" && Present(old) && !db.HistoryExists(issue, id))
                {
                    if (Present(target)) File.Replace(old, target, null);
                    else File.Move(old, target);
                }
                if (kind == "remove" && exists && Present(old)) File.Move(old, target);
                if (kind == "add" && !exists && !Present(staged) && Present(target)) File.Delete(target);
                if (kind == "add" && exists && !Present(target) && Present(staged)) File.Move(staged, target);
                if (kind == "remove" && !exists && Present(target))
                    throw new IOException("Unexpected file at deleted media path. Preserve " + Manifest);
                if (exists && !Present(target))
                    throw new IOException("Recovery required: referenced file unavailable. Journal: " + Manifest);
                File.Delete(staged);
                File.Delete(old);
            }
            db.EnsureWritable();
            File.Delete(Manifest + ".new");
            File.Delete(Manifest);
        }

        internal static void VerifyTemporaryRecord(string path, IssueDatabase db, bool document = false)
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 });
            try
            {
                var record = XElement.Load(reader);
                if ((string)record.Attribute("database") != db.Owner.DatabaseId.ToString("D") ||
                    (string)record.Attribute("storage") != db.Owner.StorageHash ||
                    (document && (string)record.Attribute("model") != db.ModelKeyHash))
                    throw new InvalidDataException("Recovery belongs to another model or database. Preserve " + path);
            }
            catch (XmlException e) { throw new InvalidDataException("Incomplete recovery record. Preserve " + path, e); }
        }

        internal static void Recover(IssueDatabase db)
        {
            db.EnsureWritable();
            var root = Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-recovery");
            if (!Present(root)) return;
            CheckLinks(root, Path.GetDirectoryName(db.DatabasePath));
            var manifests = Directory.EnumerateFiles(root, "*.xml").Take(257).ToArray();
            if (manifests.Length > 256) throw new InvalidDataException("Too many recovery journals.");
            if (manifests.Length > 0) db.VerifyRecoverySchema();
            var operations = new List<MediaJournal>();
            foreach (var path in manifests)
            {
                CheckLinks(path, root);
                if (new FileInfo(path).Length > 1024*1024) throw new InvalidDataException("Oversized recovery journal: " + path);
                using var input = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null, MaxCharactersInDocument = 1024*1024 });
                XElement xml;
                try { xml = XElement.Load(input); }
                catch (XmlException e) { throw new InvalidDataException("Unreadable recovery journal: " + path, e); }
                if (xml.Elements().Any(e => e.Name != "path" || e.HasElements || e.HasAttributes))
                    throw new InvalidDataException("Unexpected recovery journal contents: " + path);
                string phase = (string)xml.Attribute("phase");
                if ((string)xml.Attribute("database") != db.Owner.DatabaseId.ToString("D") || (string)xml.Attribute("storage") != db.Owner.StorageHash)
                    throw new InvalidDataException("Recovery belongs to another database or storage. Preserve " + path);
                if (xml.Name != "media" || (phase != "prepared" && phase != "published") ||
                    !Guid.TryParse((string)xml.Attribute("id"), out var id) || Path.GetFileNameWithoutExtension(path) != id.ToString("N") ||
                    !Guid.TryParse((string)xml.Attribute("owner"), out _) ||
                    !DateTime.TryParseExact((string)xml.Attribute("utc"), "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var utc) || utc.Kind != DateTimeKind.Utc)
                    throw new InvalidDataException("Invalid recovery journal: " + path);
                operations.Add(new MediaJournal(db, id, (string)xml.Attribute("kind"), xml.Elements("path").Select(x => x.Value).ToArray(),
                    (string)xml.Attribute("owner"), utc));
            }
            foreach (var operation in operations) operation.Resolve();
            var temps = Directory.EnumerateFiles(root, "*.xml.new").Take(257).ToArray();
            if (temps.Length > 256) throw new InvalidDataException("Too many temporary recovery journals.");
            foreach (var temp in temps)
            {
                CheckLinks(temp, root);
                var name = Path.GetFileName(temp);
                if (!Guid.TryParseExact(name.Substring(0, name.Length - ".xml.new".Length), "N", out var unused))
                    throw new InvalidDataException("Invalid temporary recovery journal: " + temp);
                if (Directory.EnumerateFiles(root, unused.ToString("N") + "-*.stage*").Any())
                    throw new InvalidDataException("Media staging without a published intent: " + temp);
                VerifyTemporaryRecord(temp, db);
                db.EnsureWritable();
                File.Delete(temp);
            }
        }
    }
}
