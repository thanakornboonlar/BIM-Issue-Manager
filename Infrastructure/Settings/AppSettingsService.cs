using System;
using System.IO;
using System.Text;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Settings
{
    internal static class AppSettingsService
    {
        internal static string CustomSettingsFilePath { get; set; }

        internal static string GetSettingsFilePath()
        {
            if (!string.IsNullOrWhiteSpace(CustomSettingsFilePath))
            {
                return CustomSettingsFilePath;
            }

            var localAppData = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(Path.GetTempPath(), "BIMIssueManager", "settings.xml");
            }

            return Path.Combine(localAppData, "BIMIssueManager", "settings.xml");
        }

        internal static AppSettings Load()
        {
            var settings = new AppSettings();
            try
            {
                var path = GetSettingsFilePath();
                if (!File.Exists(path))
                {
                    return settings;
                }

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
                if (root == null)
                {
                    return settings;
                }

                var langText = root["Language"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(langText)
                    && Enum.TryParse(langText, true, out AppLanguage parsedLang))
                {
                    settings.Language = parsedLang;
                }

                var calText = root["DateCalendarMode"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(calText)
                    && Enum.TryParse(calText, true, out DateCalendarMode parsedCal))
                {
                    settings.DateCalendarMode = parsedCal;
                }
            }
            catch
            {
                // Fall back to safe defaults if settings file is unreadable or corrupt.
            }

            return settings;
        }

        internal static void Save(AppSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            var path = GetSettingsFilePath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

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
                    writer.WriteStartElement("Settings");
                    writer.WriteElementString("Language", settings.Language.ToString());
                    writer.WriteElementString("DateCalendarMode", settings.DateCalendarMode.ToString());
                    writer.WriteEndElement();
                    writer.WriteEndDocument();
                }

                File.Copy(tempPath, path, true);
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
