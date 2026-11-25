using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Templates
{
    internal static class IssueTemplateService
    {
        internal static string CustomTemplatesFilePath { get; set; }

        internal static string GetTemplatesFilePath()
        {
            if (!string.IsNullOrWhiteSpace(CustomTemplatesFilePath))
            {
                return CustomTemplatesFilePath;
            }

            var localAppData = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(Path.GetTempPath(), "BIMIssueManager", "templates.xml");
            }

            return Path.Combine(localAppData, "BIMIssueManager", "templates.xml");
        }

        internal static IList<IssueTemplate> LoadAll()
        {
            var path = GetTemplatesFilePath();
            if (!File.Exists(path))
            {
                return CreateStarterTemplates();
            }

            try
            {
                var loaded = LoadFromFile(path);
                return loaded.Count > 0 ? loaded : CreateStarterTemplates();
            }
            catch
            {
                return CreateStarterTemplates();
            }
        }

        internal static void SaveAll(IEnumerable<IssueTemplate> templates)
        {
            if (templates == null)
            {
                throw new ArgumentNullException(nameof(templates));
            }

            SaveToFile(templates, GetTemplatesFilePath());
        }

        internal static void ExportToFile(IEnumerable<IssueTemplate> templates, string filePath)
        {
            if (templates == null)
            {
                throw new ArgumentNullException(nameof(templates));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Export file path is required.", nameof(filePath));
            }

            SaveToFile(templates, filePath);
        }

        internal static IList<IssueTemplate> ImportFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Import file path is required.", nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("The template file was not found.", filePath);
            }

            return LoadFromFile(filePath);
        }

        internal static IList<IssueTemplate> CreateStarterTemplates()
        {
            return new List<IssueTemplate>
            {
                new IssueTemplate
                {
                    Id = new Guid("10000000-0000-0000-0000-000000000001"),
                    Name = "MEP Clash Coordination",
                    TitlePrefix = "[MEP-Clash] ",
                    DefaultDescription = "Verify elevation and reroute colliding MEP service per coordination zone.",
                    IssueType = "Clash",
                    IssueSubtype = "Hard Clash",
                    DefaultStatus = IssueStatus.Open,
                    DefaultPriority = IssuePriority.High,
                    DefaultAssignee = string.Empty,
                    DefaultWatchers = new List<string>(),
                    DefaultRootCause = "Design Conflict",
                    DefaultDueDaysOffset = 5,
                    DefaultIsPublished = true
                },
                new IssueTemplate
                {
                    Id = new Guid("10000000-0000-0000-0000-000000000002"),
                    Name = "Design Clarification (Draft)",
                    TitlePrefix = "[RFI] ",
                    DefaultDescription = "Internal coordination draft awaiting discipline lead review before publishing.",
                    IssueType = "Design",
                    IssueSubtype = "Missing Info",
                    DefaultStatus = IssueStatus.Open,
                    DefaultPriority = IssuePriority.Normal,
                    DefaultAssignee = string.Empty,
                    DefaultWatchers = new List<string>(),
                    DefaultRootCause = "Missing Info",
                    DefaultDueDaysOffset = 7,
                    DefaultIsPublished = false
                },
                new IssueTemplate
                {
                    Id = new Guid("10000000-0000-0000-0000-000000000003"),
                    Name = "Safety Clearance Check",
                    TitlePrefix = "[Safety] ",
                    DefaultDescription = "Check maintenance, headroom, and egress clearance against project safety requirements.",
                    IssueType = "Safety",
                    IssueSubtype = "Equipment Clearance",
                    DefaultStatus = IssueStatus.Open,
                    DefaultPriority = IssuePriority.Critical,
                    DefaultAssignee = string.Empty,
                    DefaultWatchers = new List<string>(),
                    DefaultRootCause = "Clearance / Space",
                    DefaultDueDaysOffset = 3,
                    DefaultIsPublished = true
                }
            };
        }

        private static IList<IssueTemplate> LoadFromFile(string path)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            }))
            {
                doc.Load(reader);
            }

            var root = doc.DocumentElement;
            if (root == null || !string.Equals(root.LocalName, "IssueTemplates", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Invalid templates XML root element.");
            }

            IList<TeamMemberEntry> teamMembers = null;
            try
            {
                teamMembers = TeamDirectoryService.Load()?.Members;
            }
            catch
            {
                teamMembers = null;
            }

            var result = new List<IssueTemplate>();
            foreach (XmlNode node in root.ChildNodes)
            {
                var el = node as XmlElement;
                if (el == null || !string.Equals(el.LocalName, "Template", StringComparison.Ordinal))
                {
                    continue;
                }

                string name = el["Name"]?.InnerText?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                Guid id;
                if (!Guid.TryParse(el.GetAttribute("Id"), out id) || id == Guid.Empty)
                {
                    id = Guid.NewGuid();
                }

                IssueStatus status = IssueStatus.Open;
                IssueStatusDisplay.TryParseFlexible(el["DefaultStatus"]?.InnerText, out status);

                IssuePriority priority = IssuePriority.Normal;
                IssueExcelService.TryParsePriorityFlexible(el["DefaultPriority"]?.InnerText, out priority);

                int? dueOffset = null;
                var offsetText = el["DefaultDueDaysOffset"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(offsetText)
                    && int.TryParse(offsetText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedOffset)
                    && parsedOffset >= 0)
                {
                    dueOffset = parsedOffset;
                }

                bool isPublished = true;
                var pubText = el["DefaultIsPublished"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pubText) && bool.TryParse(pubText, out bool parsedPub))
                {
                    isPublished = parsedPub;
                }

                var rawAssignee = el["DefaultAssignee"]?.InnerText?.Trim() ?? string.Empty;
                var canonicalAssignee = teamMembers != null && rawAssignee.Length > 0
                    ? TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, rawAssignee, out _)
                    : rawAssignee;
                var canonicalWatchers = Issue.ParseWatchersText(el["DefaultWatchers"]?.InnerText)
                    .Select(w => teamMembers != null
                        ? TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, w, out _)
                        : w)
                    .Where(w => !string.IsNullOrWhiteSpace(w))
                    .ToList();

                result.Add(new IssueTemplate
                {
                    Id = id,
                    Name = name,
                    TitlePrefix = el["TitlePrefix"]?.InnerText ?? string.Empty,
                    DefaultDescription = el["DefaultDescription"]?.InnerText ?? string.Empty,
                    IssueType = Loc.IssueTypeCanonicalFromInput(el["IssueType"]?.InnerText?.Trim() ?? string.Empty),
                    IssueSubtype = Loc.IssueSubtypeCanonicalFromInput(el["IssueSubtype"]?.InnerText?.Trim() ?? string.Empty),
                    DefaultStatus = status,
                    DefaultPriority = priority,
                    DefaultAssignee = canonicalAssignee,
                    DefaultWatchers = canonicalWatchers,
                    DefaultRootCause = Loc.RootCauseCanonicalFromInput(el["DefaultRootCause"]?.InnerText?.Trim() ?? string.Empty),
                    DefaultDueDaysOffset = dueOffset,
                    DefaultIsPublished = isPublished
                });
            }

            return result;
        }

        private static void SaveToFile(IEnumerable<IssueTemplate> templates, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var normalized = templates
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Name))
                .Select(t => t.Clone())
                .ToList();

            var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var writerSettings = new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = true
                };

                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = XmlWriter.Create(stream, writerSettings))
                {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("IssueTemplates");
                    foreach (var template in normalized)
                    {
                        writer.WriteStartElement("Template");
                        writer.WriteAttributeString("Id", template.Id.ToString("D"));
                        writer.WriteElementString("Name", template.Name.Trim());
                        writer.WriteElementString("TitlePrefix", template.TitlePrefix ?? string.Empty);
                        writer.WriteElementString("DefaultDescription", template.DefaultDescription ?? string.Empty);
                        writer.WriteElementString("IssueType", template.IssueType ?? string.Empty);
                        writer.WriteElementString("IssueSubtype", template.IssueSubtype ?? string.Empty);
                        writer.WriteElementString("DefaultStatus", template.DefaultStatus.ToString());
                        writer.WriteElementString("DefaultPriority", template.DefaultPriority.ToString());
                        writer.WriteElementString("DefaultAssignee", template.DefaultAssignee ?? string.Empty);
                        writer.WriteElementString("DefaultWatchers", template.WatchersDisplay);
                        writer.WriteElementString("DefaultRootCause", template.DefaultRootCause ?? string.Empty);
                        writer.WriteElementString(
                            "DefaultDueDaysOffset",
                            template.DefaultDueDaysOffset.HasValue
                                ? template.DefaultDueDaysOffset.Value.ToString(CultureInfo.InvariantCulture)
                                : string.Empty);
                        writer.WriteElementString(
                            "DefaultIsPublished",
                            template.DefaultIsPublished ? "true" : "false");
                        writer.WriteEndElement();
                    }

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
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
