using System;
using System.Globalization;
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

                var sideAText = root["ClashSideAColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(sideAText))
                {
                    settings.ClashSideAColorHex = sideAText;
                }

                var sideBText = root["ClashSideBColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(sideBText))
                {
                    settings.ClashSideBColorHex = sideBText;
                }

                var isolateText = root["DefaultClashIsolateMode"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(isolateText)
                    && Enum.TryParse(isolateText, true, out ClashIsolateMode parsedIsolate))
                {
                    settings.DefaultClashIsolateMode = parsedIsolate;
                }

                var dimText = root["ClashDimTransparencyPercent"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(dimText)
                    && int.TryParse(dimText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDim))
                {
                    settings.ClashDimTransparencyPercent = parsedDim;
                }

                var showPinsText = root["DefaultShowPushpins"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(showPinsText)
                    && bool.TryParse(showPinsText, out bool parsedShowPins))
                {
                    settings.DefaultShowPushpins = parsedShowPins;
                }

                var pinDistText = root["DefaultPushpinDistanceMeters"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinDistText)
                    && double.TryParse(pinDistText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedDist))
                {
                    settings.DefaultPushpinDistanceMeters = parsedDist;
                }

                settings.ReportProjectName = root["ReportProjectName"]?.InnerText ?? string.Empty;
                settings.ReportDocumentCode = root["ReportDocumentCode"]?.InnerText ?? string.Empty;
                settings.ReportPreparedBy = root["ReportPreparedBy"]?.InnerText ?? string.Empty;
                settings.ReportLogoPath = root["ReportLogoPath"]?.InnerText ?? string.Empty;

                var storageModeText = root["StorageMode"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(storageModeText)
                    && Enum.TryParse(storageModeText, true, out DatabaseStorageMode parsedStorageMode))
                {
                    settings.StorageMode = parsedStorageMode;
                }

                settings.SharedStorageRootPath = root["SharedStorageRootPath"]?.InnerText ?? string.Empty;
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
                    writer.WriteElementString("ClashSideAColorHex", settings.ClashSideAColorHex);
                    writer.WriteElementString("ClashSideBColorHex", settings.ClashSideBColorHex);
                    writer.WriteElementString("DefaultClashIsolateMode", settings.DefaultClashIsolateMode.ToString());
                    writer.WriteElementString(
                        "ClashDimTransparencyPercent",
                        settings.ClashDimTransparencyPercent.ToString(CultureInfo.InvariantCulture));
                    writer.WriteElementString(
                        "DefaultShowPushpins",
                        settings.DefaultShowPushpins ? "true" : "false");
                    writer.WriteElementString(
                        "DefaultPushpinDistanceMeters",
                        settings.DefaultPushpinDistanceMeters.HasValue
                            ? settings.DefaultPushpinDistanceMeters.Value.ToString("G", CultureInfo.InvariantCulture)
                            : string.Empty);
                    writer.WriteElementString("ReportProjectName", settings.ReportProjectName ?? string.Empty);
                    writer.WriteElementString("ReportDocumentCode", settings.ReportDocumentCode ?? string.Empty);
                    writer.WriteElementString("ReportPreparedBy", settings.ReportPreparedBy ?? string.Empty);
                    writer.WriteElementString("ReportLogoPath", settings.ReportLogoPath ?? string.Empty);
                    writer.WriteElementString("StorageMode", settings.StorageMode.ToString());
                    writer.WriteElementString("SharedStorageRootPath", settings.SharedStorageRootPath ?? string.Empty);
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
