using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
            for (var attempt = 0; ; attempt++)
            {
                try { return ReadSettings(GetSettingsFilePath()); }
                catch (Exception ex) when ((ex is IOException || ex is XmlException) && attempt < 2)
                {
                    Thread.Sleep(30 * (attempt + 1));
                }
                catch (Exception ex) when (ex is IOException || ex is XmlException || ex is UnauthorizedAccessException)
                {
                    return new AppSettings();
                }
            }
        }

        private static AppSettings ReadSettings(string path)
        {
            var settings = new AppSettings();
            {
                var doc = new XmlDocument { XmlResolver = null };
                try
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null
                    }))
                    {
                        doc.Load(reader);
                    }
                }
                catch (FileNotFoundException) { return settings; }
                catch (DirectoryNotFoundException) { return settings; }

                var root = doc.DocumentElement;
                if (root == null || root.Name != "Settings")
                    throw new XmlException("Invalid BIM Issue Manager settings document.");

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

                var showUnsavedNwfText = root["ShowUnsavedNwfReminder"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(showUnsavedNwfText)
                    && bool.TryParse(showUnsavedNwfText, out bool parsedShowUnsavedNwf))
                {
                    settings.ShowUnsavedNwfReminder = parsedShowUnsavedNwf;
                }

                var autoSaveNwfEnabledText = root["AutoSaveNwfEnabled"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(autoSaveNwfEnabledText)
                    && bool.TryParse(autoSaveNwfEnabledText, out bool parsedAutoSaveNwf))
                {
                    settings.AutoSaveNwfEnabled = parsedAutoSaveNwf;
                }

                var autoSaveNwfModeText = root["AutoSaveNwfMode"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(autoSaveNwfModeText)
                    && Enum.TryParse(autoSaveNwfModeText, true, out NwfAutoSaveMode parsedNwfMode)
                    && Enum.IsDefined(typeof(NwfAutoSaveMode), parsedNwfMode))
                {
                    settings.AutoSaveNwfMode = parsedNwfMode;
                }

                var autoSaveDraftText = root["AutoSaveEditorDraft"]?.InnerText?.Trim();
                if (!string.IsNullOrWhiteSpace(autoSaveDraftText)
                    && bool.TryParse(autoSaveDraftText, out bool parsedAutoSaveDraft))
                {
                    settings.AutoSaveEditorDraft = parsedAutoSaveDraft;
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
                    foreach (var bEl in bindingsEl.ChildNodes.OfType<XmlElement>())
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
            return settings;
        }

        internal static void Save(AppSettings settings, AppSettings baseline = null)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            var path = GetSettingsFilePath();
            var key = ContentIdentity.Id("settings-file", Path.GetFullPath(path).ToUpperInvariant());
            using (var mutex = new Mutex(false, "Local\\BIMIssueManager.Settings." + key.ToString("N")))
            {
                try
                {
                    if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                        throw new IOException("Timed out waiting for the settings writer.");
                }
                catch (AbandonedMutexException) { }

                try
                {
                    var latest = ReadSettings(path);
                    MergeBindings(latest, settings, baseline);
                    WriteSettings(path, settings, latest);
                    settings.OneDriveSyncBindings = latest.OneDriveSyncBindings;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static void MergeBindings(AppSettings latest, AppSettings proposed, AppSettings baseline)
        {
            var oldBindings = baseline?.OneDriveSyncBindings ?? new System.Collections.Generic.List<OneDriveSyncBinding>();
            var newBindings = proposed.OneDriveSyncBindings ?? new System.Collections.Generic.List<OneDriveSyncBinding>();
            foreach (var old in oldBindings.Where(b => b != null))
            {
                if (!newBindings.Any(b => SameModel(b, old)))
                    latest.OneDriveSyncBindings.RemoveAll(b => SameModel(b, old) && b.ChannelId == old.ChannelId);
            }

            foreach (var incoming in newBindings.Where(b => b != null))
            {
                var old = oldBindings.FirstOrDefault(b => SameModel(b, incoming));
                var disk = latest.OneDriveSyncBindings.FirstOrDefault(b => SameModel(b, incoming));
                if (old == null || old.ChannelId != incoming.ChannelId ||
                    !string.Equals(old.FolderPath, incoming.FolderPath, StringComparison.OrdinalIgnoreCase))
                {
                    latest.UpsertOneDriveBinding(incoming);
                    continue;
                }

                if (disk == null || disk.ChannelId != old.ChannelId ||
                    !string.Equals(disk.FolderPath, old.FolderPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (old.AutoSyncEnabled != incoming.AutoSyncEnabled)
                    disk.AutoSyncEnabled = incoming.AutoSyncEnabled;
                if (old.CoordinateMode != incoming.CoordinateMode)
                    disk.CoordinateMode = incoming.CoordinateMode;
                if (old.LastPushWatermarkUtc != incoming.LastPushWatermarkUtc &&
                    (!incoming.LastPushWatermarkUtc.HasValue || !disk.LastPushWatermarkUtc.HasValue ||
                        incoming.LastPushWatermarkUtc.Value > disk.LastPushWatermarkUtc.Value))
                    disk.LastPushWatermarkUtc = incoming.LastPushWatermarkUtc;
                if (old.DatabaseId != incoming.DatabaseId || old.ModelKeyHash != incoming.ModelKeyHash)
                {
                    disk.DatabaseId = incoming.DatabaseId;
                    disk.ModelKeyHash = incoming.ModelKeyHash;
                }
            }
        }

        private static bool SameModel(OneDriveSyncBinding left, OneDriveSyncBinding right) => left != null &&
            ((!string.IsNullOrWhiteSpace(right.DatabaseId) && string.Equals(left.DatabaseId, right.DatabaseId, StringComparison.OrdinalIgnoreCase)) ||
             (!string.IsNullOrWhiteSpace(right.ModelKeyHash) && string.Equals(left.ModelKeyHash, right.ModelKeyHash, StringComparison.OrdinalIgnoreCase)));

        private static void WriteSettings(string path, AppSettings settings, AppSettings latest)
        {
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
                    writer.WriteElementString("ShowUnsavedNwfReminder", settings.ShowUnsavedNwfReminder ? "true" : "false");
                    writer.WriteElementString("AutoSaveNwfEnabled", settings.AutoSaveNwfEnabled ? "true" : "false");
                    writer.WriteElementString("AutoSaveNwfMode", settings.AutoSaveNwfMode.ToString());
                    writer.WriteElementString("AutoSaveEditorDraft", settings.AutoSaveEditorDraft ? "true" : "false");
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
                    if (latest.OneDriveSyncBindings != null)
                    {
                        foreach (var binding in latest.OneDriveSyncBindings)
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

                if (File.Exists(path))
                    File.Replace(tempPath, path, null);
                else
                    File.Move(tempPath, path);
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
