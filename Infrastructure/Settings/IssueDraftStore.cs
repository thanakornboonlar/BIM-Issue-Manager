using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Settings
{
    internal sealed class IssueEditorDraft
    {
        public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
        public bool IsNewIssue { get; set; }
        public Guid? IssueId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string IssueType { get; set; } = string.Empty;
        public string IssueSubtype { get; set; } = string.Empty;
        public IssueStatus Status { get; set; } = IssueStatus.Open;
        public IssuePriority Priority { get; set; } = IssuePriority.Normal;
        public string Assignee { get; set; } = string.Empty;
        public string RootCause { get; set; } = string.Empty;
        public DateTime? StartDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string Level { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public string WatchersText { get; set; } = string.Empty;
        public bool SaveAsDraft { get; set; }
        public Dictionary<Guid, string> CustomFieldValues { get; set; } = new Dictionary<Guid, string>();

        public bool HasMeaningfulContent()
        {
            if (!string.IsNullOrWhiteSpace(Title)
                || !string.IsNullOrWhiteSpace(Description)
                || !string.IsNullOrWhiteSpace(IssueType)
                || !string.IsNullOrWhiteSpace(IssueSubtype)
                || !string.IsNullOrWhiteSpace(Assignee)
                || !string.IsNullOrWhiteSpace(RootCause)
                || !string.IsNullOrWhiteSpace(Level)
                || !string.IsNullOrWhiteSpace(Location)
                || !string.IsNullOrWhiteSpace(WatchersText)
                || StartDate.HasValue
                || DueDate.HasValue
                || SaveAsDraft)
            {
                return true;
            }

            if (CustomFieldValues != null)
            {
                foreach (var pair in CustomFieldValues)
                {
                    if (!string.IsNullOrWhiteSpace(pair.Value))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Stores and recovers unsaved IssueEditorForm form drafts locally per model/issue
    /// so accidental crashes or Navisworks freezes do not discard typed issue details.
    /// </summary>
    internal static class IssueDraftStore
    {
        private static readonly TimeSpan MaxDraftAge = TimeSpan.FromDays(14);
        internal static string CustomDraftRootDirectory { get; set; }

        internal static string GetDraftRootDirectory()
        {
            if (!string.IsNullOrWhiteSpace(CustomDraftRootDirectory))
            {
                return CustomDraftRootDirectory;
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var baseDir = string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(Path.GetTempPath(), "BIMIssueManager")
                : Path.Combine(localAppData, "BIMIssueManager");
            return Path.Combine(baseDir, "Drafts");
        }

        internal static string GetDraftFilePath(string modelKey, Guid? issueId)
        {
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                return null;
            }

            var modelHash = IssueDatabase.GetModelKeyHash(modelKey);
            var fileName = issueId.HasValue && issueId.Value != Guid.Empty
                ? "draft_" + issueId.Value.ToString("N") + ".xml"
                : "draft_new.xml";
            return Path.Combine(GetDraftRootDirectory(), modelHash, fileName);
        }

        internal static void Save(string modelKey, Guid? issueId, IssueEditorDraft draft)
        {
            if (draft == null)
            {
                return;
            }

            var path = GetDraftFilePath(modelKey, issueId);
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string tempPath = null;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var savedUtc = draft.SavedAtUtc.Kind == DateTimeKind.Utc
                    ? draft.SavedAtUtc
                    : DateTime.SpecifyKind(draft.SavedAtUtc, DateTimeKind.Utc);

                var writerSettings = new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = true
                };

                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = XmlWriter.Create(stream, writerSettings))
                {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("IssueEditorDraft");
                    writer.WriteAttributeString("SavedAtUtc", savedUtc.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("IsNewIssue", draft.IsNewIssue ? "true" : "false");
                    writer.WriteAttributeString(
                        "IssueId",
                        draft.IssueId.HasValue && draft.IssueId.Value != Guid.Empty
                            ? draft.IssueId.Value.ToString("D")
                            : string.Empty);

                    writer.WriteElementString("Title", draft.Title ?? string.Empty);
                    writer.WriteElementString("Description", draft.Description ?? string.Empty);
                    writer.WriteElementString("IssueType", draft.IssueType ?? string.Empty);
                    writer.WriteElementString("IssueSubtype", draft.IssueSubtype ?? string.Empty);
                    writer.WriteElementString("Status", draft.Status.ToString());
                    writer.WriteElementString("Priority", draft.Priority.ToString());
                    writer.WriteElementString("Assignee", draft.Assignee ?? string.Empty);
                    writer.WriteElementString("RootCause", draft.RootCause ?? string.Empty);
                    writer.WriteElementString(
                        "StartDate",
                        draft.StartDate.HasValue
                            ? draft.StartDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                            : string.Empty);
                    writer.WriteElementString(
                        "DueDate",
                        draft.DueDate.HasValue
                            ? draft.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                            : string.Empty);
                    writer.WriteElementString("Level", draft.Level ?? string.Empty);
                    writer.WriteElementString("Location", draft.Location ?? string.Empty);
                    writer.WriteElementString("WatchersText", draft.WatchersText ?? string.Empty);
                    writer.WriteElementString("SaveAsDraft", draft.SaveAsDraft ? "true" : "false");

                    writer.WriteStartElement("CustomFields");
                    if (draft.CustomFieldValues != null)
                    {
                        foreach (var pair in draft.CustomFieldValues)
                        {
                            if (pair.Key == Guid.Empty)
                            {
                                continue;
                            }

                            writer.WriteStartElement("Field");
                            writer.WriteAttributeString("Id", pair.Key.ToString("D"));
                            writer.WriteString(pair.Value ?? string.Empty);
                            writer.WriteEndElement();
                        }
                    }
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }

                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                // Draft recovery is best-effort and must never interrupt editing.
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(tempPath) && File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }
            }
        }

        internal static IssueEditorDraft TryLoad(string modelKey, Guid? issueId)
        {
            var path = GetDraftFilePath(modelKey, issueId);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                var doc = new XmlDocument { XmlResolver = null };
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                }))
                {
                    doc.Load(reader);
                }

                var root = doc.DocumentElement;
                if (root == null || !string.Equals(root.Name, "IssueEditorDraft", StringComparison.Ordinal))
                {
                    return null;
                }

                var savedAtUtc = DateTime.UtcNow;
                var savedAttr = root.GetAttribute("SavedAtUtc");
                if (DateTime.TryParse(savedAttr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedSaved))
                {
                    savedAtUtc = parsedSaved.Kind == DateTimeKind.Utc ? parsedSaved : parsedSaved.ToUniversalTime();
                    if (DateTime.UtcNow - savedAtUtc > MaxDraftAge)
                    {
                        Delete(modelKey, issueId);
                        return null;
                    }
                }

                var draft = new IssueEditorDraft
                {
                    SavedAtUtc = savedAtUtc,
                    IsNewIssue = bool.TryParse(root.GetAttribute("IsNewIssue"), out var isNew) && isNew,
                    IssueId = Guid.TryParse(root.GetAttribute("IssueId"), out var parsedId) && parsedId != Guid.Empty
                        ? parsedId
                        : (Guid?)null,
                    Title = root["Title"]?.InnerText ?? string.Empty,
                    Description = root["Description"]?.InnerText ?? string.Empty,
                    IssueType = root["IssueType"]?.InnerText ?? string.Empty,
                    IssueSubtype = root["IssueSubtype"]?.InnerText ?? string.Empty,
                    Assignee = root["Assignee"]?.InnerText ?? string.Empty,
                    RootCause = root["RootCause"]?.InnerText ?? string.Empty,
                    Level = root["Level"]?.InnerText ?? string.Empty,
                    Location = root["Location"]?.InnerText ?? string.Empty,
                    WatchersText = root["WatchersText"]?.InnerText ?? string.Empty,
                    SaveAsDraft = bool.TryParse(root["SaveAsDraft"]?.InnerText, out var saveDraft) && saveDraft
                };

                if (Enum.TryParse<IssueStatus>(root["Status"]?.InnerText, true, out var parsedStatus)
                    && Enum.IsDefined(typeof(IssueStatus), parsedStatus))
                {
                    draft.Status = parsedStatus;
                }

                if (Enum.TryParse<IssuePriority>(root["Priority"]?.InnerText, true, out var parsedPriority)
                    && Enum.IsDefined(typeof(IssuePriority), parsedPriority))
                {
                    draft.Priority = parsedPriority;
                }

                if (DateTime.TryParseExact(
                        root["StartDate"]?.InnerText?.Trim(),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var startDate))
                {
                    draft.StartDate = startDate.Date;
                }

                if (DateTime.TryParseExact(
                        root["DueDate"]?.InnerText?.Trim(),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var dueDate))
                {
                    draft.DueDate = dueDate.Date;
                }

                var customEl = root["CustomFields"];
                if (customEl != null)
                {
                    foreach (XmlNode child in customEl.ChildNodes)
                    {
                        if (child is XmlElement fieldEl
                            && string.Equals(fieldEl.Name, "Field", StringComparison.Ordinal)
                            && Guid.TryParse(fieldEl.GetAttribute("Id"), out var fieldId)
                            && fieldId != Guid.Empty)
                        {
                            draft.CustomFieldValues[fieldId] = fieldEl.InnerText ?? string.Empty;
                        }
                    }
                }

                return draft.HasMeaningfulContent() ? draft : null;
            }
            catch
            {
                return null;
            }
        }

        internal static void Delete(string modelKey, Guid? issueId)
        {
            var path = GetDraftFilePath(modelKey, issueId);
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
