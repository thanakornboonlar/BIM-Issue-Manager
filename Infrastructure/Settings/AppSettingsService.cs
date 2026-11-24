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

                var pinShapeText = root["PinShapeStyle"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinShapeText)
                    && Enum.TryParse(pinShapeText, true, out PushpinShapeStyle parsedShape))
                {
                    settings.PinShapeStyle = parsedShape;
                }

                var pinSizeText = root["PinSizePreset"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinSizeText)
                    && Enum.TryParse(pinSizeText, true, out PushpinSizePreset parsedSize))
                {
                    settings.PinSizePreset = parsedSize;
                }

                var pinLabelText = root["PinLabelFormat"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinLabelText)
                    && Enum.TryParse(pinLabelText, true, out PushpinLabelFormat parsedLabel))
                {
                    settings.PinLabelFormat = parsedLabel;
                }

                var pinReticleText = root["PinShowCrosshairReticle"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinReticleText)
                    && bool.TryParse(pinReticleText, out bool parsedReticle))
                {
                    settings.PinShowCrosshairReticle = parsedReticle;
                }

                var pinBillboardText = root["PinBillboardFaceCamera"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinBillboardText)
                    && bool.TryParse(pinBillboardText, out bool parsedBillboard))
                {
                    settings.PinBillboardFaceCamera = parsedBillboard;
                }

                var pinOpenHex = root["PinStatusOpenColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinOpenHex))
                {
                    settings.PinStatusOpenColorHex = pinOpenHex;
                }

                var pinInProgHex = root["PinStatusInProgressColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinInProgHex))
                {
                    settings.PinStatusInProgressColorHex = pinInProgHex;
                }

                var pinInReviewHex = root["PinStatusInReviewColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinInReviewHex))
                {
                    settings.PinStatusInReviewColorHex = pinInReviewHex;
                }

                var pinPendingHex = root["PinStatusPendingColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinPendingHex))
                {
                    settings.PinStatusPendingColorHex = pinPendingHex;
                }

                var pinClosedHex = root["PinStatusClosedColorHex"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(pinClosedHex))
                {
                    settings.PinStatusClosedColorHex = pinClosedHex;
                }

                settings.ReportProjectName = root["ReportProjectName"]?.InnerText ?? string.Empty;
                settings.ReportDocumentCode = root["ReportDocumentCode"]?.InnerText ?? string.Empty;
                settings.ReportPreparedBy = root["ReportPreparedBy"]?.InnerText ?? string.Empty;
                settings.ReportLogoPath = root["ReportLogoPath"]?.InnerText ?? string.Empty;
                settings.UserDisplayName = root["UserDisplayName"]?.InnerText?.Trim() ?? string.Empty;
                settings.UserEmail = root["UserEmail"]?.InnerText?.Trim() ?? string.Empty;
                settings.UserRole = root["UserRole"]?.InnerText?.Trim() ?? string.Empty;
                settings.UserDepartment = root["UserDepartment"]?.InnerText?.Trim() ?? string.Empty;
                settings.UserDisciplineCode = root["UserDisciplineCode"]?.InnerText?.Trim() ?? string.Empty;

                var storageModeText = root["StorageMode"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(storageModeText)
                    && Enum.TryParse(storageModeText, true, out DatabaseStorageMode parsedStorageMode))
                {
                    settings.StorageMode = parsedStorageMode;
                }

                settings.SharedStorageRootPath = root["SharedStorageRootPath"]?.InnerText ?? string.Empty;

                var bindingsEl = root["OneDriveSyncBindings"];
                if (bindingsEl != null)
                {
                    foreach (XmlElement bEl in bindingsEl.ChildNodes)
                    {
                        if (!string.Equals(bEl.Name, "Binding", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var channelIdText = bEl.GetAttribute("ChannelId");
                        if (!Guid.TryParse(channelIdText, out var channelId) || channelId == Guid.Empty)
                        {
                            continue;
                        }

                        var folderPath = bEl.GetAttribute("FolderPath") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(folderPath))
                        {
                            continue;
                        }

                        var autoSync = !bool.TryParse(bEl.GetAttribute("AutoSyncEnabled"), out var parsedAuto) || parsedAuto;
                        if (!Enum.TryParse<CoordinateSystemMode>(bEl.GetAttribute("CoordinateMode"), true, out var parsedCoord))
                        {
                            parsedCoord = CoordinateSystemMode.Shared;
                        }

                        DateTime? lastPushUtc = null;
                        var wmText = bEl.GetAttribute("LastPushWatermarkUtc");
                        if (!string.IsNullOrWhiteSpace(wmText)
                            && DateTime.TryParse(wmText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedWm))
                        {
                            lastPushUtc = parsedWm.Kind == DateTimeKind.Utc ? parsedWm : parsedWm.ToUniversalTime();
                        }

                        settings.OneDriveSyncBindings.Add(new OneDriveSyncBinding
                        {
                            DatabaseId = bEl.GetAttribute("DatabaseId") ?? string.Empty,
                            ModelKeyHash = bEl.GetAttribute("ModelKeyHash") ?? string.Empty,
                            ChannelId = channelId,
                            FolderPath = folderPath,
                            AutoSyncEnabled = autoSync,
                            CoordinateMode = parsedCoord,
                            LastPushWatermarkUtc = lastPushUtc
                        });
                    }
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
                    writer.WriteElementString("PinShapeStyle", settings.PinShapeStyle.ToString());
                    writer.WriteElementString("PinSizePreset", settings.PinSizePreset.ToString());
                    writer.WriteElementString("PinLabelFormat", settings.PinLabelFormat.ToString());
                    writer.WriteElementString("PinShowCrosshairReticle", settings.PinShowCrosshairReticle ? "true" : "false");
                    writer.WriteElementString("PinBillboardFaceCamera", settings.PinBillboardFaceCamera ? "true" : "false");
                    writer.WriteElementString("PinStatusOpenColorHex", settings.PinStatusOpenColorHex);
                    writer.WriteElementString("PinStatusInProgressColorHex", settings.PinStatusInProgressColorHex);
                    writer.WriteElementString("PinStatusInReviewColorHex", settings.PinStatusInReviewColorHex);
                    writer.WriteElementString("PinStatusPendingColorHex", settings.PinStatusPendingColorHex);
                    writer.WriteElementString("PinStatusClosedColorHex", settings.PinStatusClosedColorHex);
                    writer.WriteElementString("ReportProjectName", settings.ReportProjectName ?? string.Empty);
                    writer.WriteElementString("ReportDocumentCode", settings.ReportDocumentCode ?? string.Empty);
                    writer.WriteElementString("ReportPreparedBy", settings.ReportPreparedBy ?? string.Empty);
                    writer.WriteElementString("ReportLogoPath", settings.ReportLogoPath ?? string.Empty);
                    writer.WriteElementString("UserDisplayName", settings.UserDisplayName ?? string.Empty);
                    writer.WriteElementString("UserEmail", settings.UserEmail ?? string.Empty);
                    writer.WriteElementString("UserRole", settings.UserRole ?? string.Empty);
                    writer.WriteElementString("UserDepartment", settings.UserDepartment ?? string.Empty);
                    writer.WriteElementString("UserDisciplineCode", settings.UserDisciplineCode ?? string.Empty);
                    writer.WriteElementString("StorageMode", settings.StorageMode.ToString());
                    writer.WriteElementString("SharedStorageRootPath", settings.SharedStorageRootPath ?? string.Empty);
                    writer.WriteStartElement("OneDriveSyncBindings");
                    if (settings.OneDriveSyncBindings != null)
                    {
                        foreach (var binding in settings.OneDriveSyncBindings)
                        {
                            if (binding == null || binding.ChannelId == Guid.Empty || string.IsNullOrWhiteSpace(binding.FolderPath))
                            {
                                continue;
                            }

                            writer.WriteStartElement("Binding");
                            writer.WriteAttributeString("DatabaseId", binding.DatabaseId ?? string.Empty);
                            writer.WriteAttributeString("ModelKeyHash", binding.ModelKeyHash ?? string.Empty);
                            writer.WriteAttributeString("ChannelId", binding.ChannelId.ToString("D"));
                            writer.WriteAttributeString("FolderPath", binding.FolderPath);
                            writer.WriteAttributeString("AutoSyncEnabled", binding.AutoSyncEnabled ? "true" : "false");
                            writer.WriteAttributeString("CoordinateMode", binding.CoordinateMode.ToString());
                            writer.WriteAttributeString(
                                "LastPushWatermarkUtc",
                                binding.LastPushWatermarkUtc.HasValue
                                    ? binding.LastPushWatermarkUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
                                    : string.Empty);
                            writer.WriteEndElement();
                        }
                    }
                    writer.WriteEndElement();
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
