using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
#if !BIM_REVIT_ADDIN
using Autodesk.Navisworks.Api;
#endif
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Viewpoints
{
    // Only UI-thread callers with the matching active document may reconcile these records.
    internal static class DocumentRecovery
    {
        private static string Folder(IssueDatabase db) => Path.Combine(Path.GetDirectoryName(db.DatabasePath), ".bim-document");
        private static string Record(IssueDatabase db, Guid issue) => Path.Combine(Folder(db), issue.ToString("N") + ".xml");

        internal static void VerifyScope(IssueDatabase db)
        {
            var folder = Folder(db);
            CheckFile(folder);
            if (!Directory.Exists(folder)) return;
            var records = Directory.EnumerateFiles(folder, "*.xml*").Take(513).ToArray();
            if (records.Length > 512) throw new InvalidDataException("Too many viewpoint records.");
            foreach (var record in records)
            {
                CheckFile(record);
                MediaJournal.VerifyTemporaryRecord(record, db, true);
            }
        }

#if !BIM_REVIT_ADDIN
        internal static void CheckActive(Document doc)
        {
            if (doc == null || doc != Application.ActiveDocument)
                throw new InvalidOperationException("The active Navisworks document changed. Reopen the original model.");
        }

        internal static string Key(IssueDatabase db, Document doc)
        {
            CheckActive(doc);
            var key = doc.FileName;
            if (string.IsNullOrWhiteSpace(key)) key = doc.CurrentFileName;
            return ValidateDocumentKey(db, key);
        }
#endif

        internal static string ValidateDocumentKey(IssueDatabase db, string key)
        {
            if (!DatabaseStorageResolver.IsAbsoluteModelPath(key)) throw new InvalidOperationException("Save the model before linking its viewpoint.");
            var hash = IssueDatabase.GetModelKeyHash(key);
            if (hash != db.ModelKeyHash) throw new InvalidOperationException("The open model differs from the issue database.");
            return hash;
        }

        private static void CheckFile(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked document recovery path: " + path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        private static void Write(IssueDatabase db, string path, XElement record, bool replace)
        {
            db.EnsureWritable();
            var temp = path + ".new";
            CheckFile(temp);
            // The writer holds the operation lock. An unpublished update never authorized a document edit.
            if (File.Exists(temp)) MediaJournal.VerifyTemporaryRecord(temp, db, true);
            File.Delete(temp);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                record.Save(stream);
                stream.Flush(true);
            }
            if (replace) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        private static XElement Start(IssueDatabase db, Issue issue, string kind)
        {
            var model = db.ModelKeyHash;
            var folder = Folder(db);
            CheckFile(folder);
            Directory.CreateDirectory(folder);
            var path = Record(db, issue.Id);
            CheckFile(path);
            if (File.Exists(path)) throw new IOException("Pending viewpoint operation. Review recovery at " + path);
            if (Directory.EnumerateFiles(folder, "*.xml").Take(256).Count() >= 256)
                throw new IOException("Too many pending viewpoint operations at " + folder);
            var record = new XElement("viewpoint", new XAttribute("database", db.Owner.DatabaseId), new XAttribute("storage", db.Owner.StorageHash), new XAttribute("kind", kind), new XAttribute("phase", "prepared"),
                new XAttribute("operation", Guid.NewGuid()), new XAttribute("owner", db.RecoverySession),
                new XAttribute("utc", DateTime.UtcNow.ToString("O")), new XAttribute("model", model),
                new XAttribute("issue", issue.Id), new XAttribute("old", Guid.TryParse(issue.ViewpointReference, out var old) ? old : Guid.Empty),
                new XAttribute("new", Guid.Empty));
            Write(db, path, record, false);
            return record;
        }

#if !BIM_REVIT_ADDIN
        internal static SavedViewpoint Save(IssueDatabase db, Document doc, Issue issue, Viewpoint view,
            bool replace, string name)
        {
            using var write = db.BeginWrite();
            Key(db, doc);
            if (File.Exists(Record(db, issue.Id))) Recover(db, doc);
            var current = db.GetAll().Single(i => i.Id == issue.Id);
            if (!replace && Guid.TryParse(current.ViewpointReference, out var linked) &&
                ViewpointLibrary.TryResolveByGuid(doc.SavedViewpoints, linked) is SavedViewpoint existing)
                return existing;
            var record = Start(db, current, "save");
            var token = "BIM recovery " + (string)record.Attribute("operation");
            var old = (Guid)record.Attribute("old");
            db.EnsureWritable();
            SavedViewpoint saved = null;
            Key(db, doc);
            if (replace && db.OwnsViewpoint(issue.Id, old) && !ReferencedByAnother(db, issue.Id, old))
                saved = view == null ? ViewpointLibrary.ReplaceFromCurrentView(doc, old, token)
                    : ViewpointLibrary.ReplaceFromViewpoint(doc, old, view, token);
            if (saved == null)
            {
                db.EnsureWritable();
                Key(db, doc);
                saved = view == null ? ViewpointLibrary.SaveFromCurrentView(doc, token)
                    : ViewpointLibrary.SaveFromViewpoint(doc, view, token);
            }
            if (saved.Guid == Guid.Empty) throw new InvalidOperationException("Pending viewpoint has no GUID.");
            record.SetAttributeValue("new", saved.Guid);
            record.SetAttributeValue("phase", "document");
            var path = Record(db, issue.Id);
            Write(db, path, record, true);
            Key(db, doc);
            db.UpdateViewpointReference(issue.Id, saved.Guid.ToString("D"));
            db.EnsureWritable();
            Key(db, doc);
            if (!ViewpointLibrary.TryRename(doc, saved.Guid, name)) throw new IOException("Viewpoint linked. Name update pending at " + path);
            File.Delete(path);
            return saved;
        }

        private static bool ReferencedByAnother(IssueDatabase db, Guid issue, Guid view) =>
            db.GetAll().Any(i => i.Id != issue && Guid.TryParse(i.ViewpointReference, out var other) && other == view);
#endif

        internal static void PrepareDelete(IssueDatabase db, Issue issue)
        {
            if (Guid.TryParse(issue.ViewpointReference, out var view) && db.OwnsViewpoint(issue.Id, view)) Start(db, issue, "delete");
        }

#if !BIM_REVIT_ADDIN
        internal static string Recover(IssueDatabase db, Document doc, bool afterModelSave = false)
        {
            var folder = Folder(db);
            CheckFile(folder);
            if (!Directory.Exists(folder)) return null;
            var files = Directory.EnumerateFiles(folder, "*.xml").Take(257).ToList();
            var temps = Directory.EnumerateFiles(folder, "*.xml.new").Take(257).ToArray();
            if (files.Count == 0 && temps.Length == 0) return null;
            if (db.IsReadOnly) return "Viewpoint recovery pending at " + folder;
            if (temps.Length > 256) throw new InvalidDataException("Too many temporary viewpoint records at " + folder);
            if (files.Count > 256) throw new InvalidDataException("Too many pending viewpoints at " + folder);
            using var write = db.BeginWrite();
            string model = Key(db, doc);
            foreach (var temp in temps)
            {
                CheckFile(temp);
                var name = Path.GetFileName(temp);
                if (!Guid.TryParseExact(name.Substring(0, name.Length - ".xml.new".Length), "N", out _))
                    throw new InvalidDataException("Unexpected temporary viewpoint record: " + temp);
                MediaJournal.VerifyTemporaryRecord(temp, db, true);
                db.EnsureWritable();
                File.Delete(temp);
            }
            foreach (var path in files)
            {
                db.EnsureWritable();
                Key(db, doc);
                CheckFile(path);
                if (new FileInfo(path).Length > 4096) throw new InvalidDataException("Oversized viewpoint journal: " + path);
                using var input = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096 });
                XElement record;
                try { record = XElement.Load(input); }
                catch (XmlException e) { throw new InvalidDataException("Unreadable viewpoint record: " + path, e); }
                input.Close();
                var kind = (string)record.Attribute("kind");
                if (!db.Owner.MatchesJournalScope(record) || record.Name != "viewpoint" || (kind != "save" && kind != "delete") ||
                    !Guid.TryParse((string)record.Attribute("issue"), out var issue) || path != Record(db, issue) ||
                    !Guid.TryParse((string)record.Attribute("old"), out var old) ||
                    !Guid.TryParse((string)record.Attribute("new"), out var next) ||
                    !Guid.TryParse((string)record.Attribute("operation"), out var op) || op == Guid.Empty ||
                    !Guid.TryParse((string)record.Attribute("owner"), out _) ||
                    !DateTime.TryParseExact((string)record.Attribute("utc"), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _) ||
                    ((string)record.Attribute("phase") != "prepared" && (string)record.Attribute("phase") != "document"))
                    throw new InvalidDataException("Invalid viewpoint journal: " + path);
                if ((string)record.Attribute("model") != model) throw new InvalidDataException("Recovery belongs to another model.");
                var current = db.GetAll().SingleOrDefault(i => i.Id == issue);
                if (kind == "delete")
                {
                    if (current == null && db.OwnsViewpoint(issue, old) && !ReferencedByAnother(db, issue, old))
                    {
                        if (ViewpointLibrary.TryResolveByGuid(doc.SavedViewpoints, old) != null)
                        {
                            if (!ViewpointLibrary.RemoveIfPresent(doc, old)) continue;
                            // The deletion only exists in memory until the model is saved.
                            continue;
                        }
                        if (doc.IsModified && !afterModelSave) continue;
                    }
                }
                else
                {
                    if (current == null) continue;
                    Guid.TryParse(current.ViewpointReference, out var linked);
                    if (linked != old && linked != next) continue;
                    var candidate = next == Guid.Empty ? null : ViewpointLibrary.TryResolveByGuid(doc.SavedViewpoints, next) as SavedViewpoint;
                    if (candidate == null)
                    {
                        var matches = Find(doc.SavedViewpoints.RootItem, "BIM recovery " + op).Take(2).ToArray();
                        if (matches.Length > 1) continue;
                        candidate = matches.SingleOrDefault();
                    }
                    if (candidate == null)
                    {
                        // No document mutation survived. Only discard intent if the previous link is intact.
                        if (linked != old || (old != Guid.Empty && ViewpointLibrary.TryResolveByGuid(doc.SavedViewpoints, old) == null)) continue;
                    }
                    else
                    {
                        if (ReferencedByAnother(db, issue, candidate.Guid)) continue;
                        if (linked != candidate.Guid) db.UpdateViewpointReference(issue, candidate.Guid.ToString("D"));
                        if (!ViewpointLibrary.TryRename(doc, candidate.Guid, ViewpointLibrary.CreateIssueName(current))) continue;
                    }
                }
                db.EnsureWritable();
                File.Delete(path);
            }
            return Directory.EnumerateFiles(folder, "*.xml").Any() ? "Save the model and review pending viewpoint changes at " + folder : null;
        }

        private static IEnumerable<SavedViewpoint> Find(GroupItem parent, string token)
        {
            foreach (SavedItem child in parent.Children)
            {
                if (child is SavedViewpoint viewpoint && viewpoint.DisplayName == token) yield return viewpoint;
                if (child is GroupItem group)
                    foreach (var item in Find(group, token)) yield return item;
            }
        }
#endif

        internal static void RequireTerminal(IssueDatabase db)
        {
            var folder = Folder(db);
            CheckFile(folder);
            if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.xml").Any())
                throw new IOException("Open the original model to reconcile pending viewpoints before moving or restoring storage: " + folder);
        }
    }
}
