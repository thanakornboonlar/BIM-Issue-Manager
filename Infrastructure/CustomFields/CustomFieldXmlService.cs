using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.CustomFields
{
    internal static class CustomFieldXmlService
    {
        public static void ExportToFile(
            IEnumerable<CustomFieldDefinition> definitions,
            string filePath)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Export file path is required.", nameof(filePath));
            }

            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var settings = new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = true
                };
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = XmlWriter.Create(stream, settings))
                {
                    writer.WriteStartDocument();
                    writer.WriteStartElement("CustomFieldDefinitions");
                    foreach (var def in definitions.Where(d => d != null && !string.IsNullOrWhiteSpace(d.Name)))
                    {
                        writer.WriteStartElement("Field");
                        writer.WriteAttributeString("Id", def.Id.ToString("D"));
                        writer.WriteElementString("Name", def.Name.Trim());
                        writer.WriteElementString("FieldType", def.FieldType.ToString());
                        writer.WriteElementString("OptionsText", def.OptionsText);
                        writer.WriteElementString("IsRequired", def.IsRequired ? "true" : "false");
                        writer.WriteElementString("IsActive", def.IsActive ? "true" : "false");
                        writer.WriteEndElement();
                    }

                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }

                if (File.Exists(filePath))
                {
                    File.Replace(tempPath, filePath, null);
                }
                else
                {
                    File.Move(tempPath, filePath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }

        public static IList<CustomFieldDefinition> ImportFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Import file path is required.", nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("The custom fields file was not found.", filePath);
            }

            var doc = new XmlDocument { XmlResolver = null };
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            }))
            {
                doc.Load(reader);
            }

            var root = doc.DocumentElement;
            if (root == null || !string.Equals(root.LocalName, "CustomFieldDefinitions", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Invalid custom fields XML root element.");
            }

            var list = new List<CustomFieldDefinition>();
            int order = 0;
            foreach (XmlNode node in root.ChildNodes)
            {
                var el = node as XmlElement;
                if (el == null || !string.Equals(el.LocalName, "Field", StringComparison.Ordinal))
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

                CustomFieldType fieldType = CustomFieldType.Text;
                Enum.TryParse(el["FieldType"]?.InnerText?.Trim(), true, out fieldType);

                bool isRequired = false;
                bool.TryParse(el["IsRequired"]?.InnerText?.Trim(), out isRequired);

                bool isActive = true;
                var activeText = el["IsActive"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(activeText) && bool.TryParse(activeText, out bool parsedActive))
                {
                    isActive = parsedActive;
                }

                list.Add(new CustomFieldDefinition
                {
                    Id = id,
                    Name = name,
                    FieldType = fieldType,
                    Options = CustomFieldDefinition.ParseOptionsText(el["OptionsText"]?.InnerText).ToList(),
                    DisplayOrder = order++,
                    IsRequired = isRequired,
                    IsActive = isActive,
                    CreatedAtUtc = DateTime.UtcNow
                });
            }

            return list;
        }
    }
}
