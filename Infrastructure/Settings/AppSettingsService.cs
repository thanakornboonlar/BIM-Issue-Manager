using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Settings
{
    internal static class AppSettingsService
    {
        private const string DpapiTokenPrefix = "dpapi:";
        private static readonly byte[] CloudTokenDpapiEntropy = Encoding.UTF8.GetBytes("BIMIssueManager.CloudSyncBindingToken.v1");

        internal static string CustomSettingsFilePath { get; set; }

        internal static string ProtectCloudToken(string rawToken)
        {
            var clean = (rawToken ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return string.Empty;
            }

            if (clean.StartsWith(DpapiTokenPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var unwrapped = UnprotectCloudToken(clean);
                if (string.IsNullOrEmpty(unwrapped))
                {
                    return string.Empty;
                }
                clean = unwrapped;
            }

            var plainBytes = Encoding.UTF8.GetBytes(clean);
            var cipherBytes = ProtectedData.Protect(plainBytes, CloudTokenDpapiEntropy, DataProtectionScope.CurrentUser);
            return DpapiTokenPrefix + Convert.ToBase64String(cipherBytes);
        }

        internal static string UnprotectCloudToken(string storedToken)
        {
            var clean = (storedToken ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return string.Empty;
            }

            if (!clean.StartsWith(DpapiTokenPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return clean;
            }

            try
            {
                var base64 = clean.Substring(DpapiTokenPrefix.Length);
                var cipherBytes = Convert.FromBase64String(base64);
                var plainBytes = ProtectedData.Unprotect(cipherBytes, CloudTokenDpapiEntropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes).Trim();
            }
            catch
            {
                return string.Empty;
            }
        }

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

                if (bool.TryParse(root["ShowLegacyOneDriveSync"]?.InnerText, out var showLegacyOneDriveSync))
                    settings.ShowLegacyOneDriveSync = showLegacyOneDriveSync;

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
                settings.CloudPortalUrl = root["CloudPortalUrl"]?.InnerText?.Trim() ?? string.Empty;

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

                var cloudBindingsEl = root["CloudSyncBindings"];
                if (cloudBindingsEl != null)
                {
                    foreach (var cEl in cloudBindingsEl.ChildNodes.OfType<XmlElement>())
                    {
                        if (!string.Equals(cEl.Name, "CloudBinding", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var apiBaseUrl = CloudSyncBinding.NormalizeApiBaseUrl(cEl.GetAttribute("ApiBaseUrl"));
                        var projectId = (cEl.GetAttribute("ProjectId") ?? string.Empty).Trim();
                        var buildingId = (cEl.GetAttribute("BuildingId") ?? string.Empty).Trim();
                        var token = UnprotectCloudToken(cEl.GetAttribute("Token"));
                        if (string.IsNullOrWhiteSpace(apiBaseUrl)
                            || string.IsNullOrWhiteSpace(projectId)
                            || string.IsNullOrWhiteSpace(buildingId))
                        {
                            continue;
                        }

                        var autoSync = !bool.TryParse(cEl.GetAttribute("AutoSyncEnabled"), out var parsedAuto) || parsedAuto;

                        DateTime? lastPushUtc = null;
                        var wmPush = cEl.GetAttribute("LastPushWatermarkUtc");
                        if (!string.IsNullOrWhiteSpace(wmPush)
                            && DateTime.TryParse(wmPush, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedPush))
                        {
                            lastPushUtc = parsedPush.Kind == DateTimeKind.Utc ? parsedPush : parsedPush.ToUniversalTime();
                        }

                        DateTime? lastPullUtc = null;
                        var wmPull = cEl.GetAttribute("LastPullWatermarkUtc");
                        if (!string.IsNullOrWhiteSpace(wmPull)
                            && DateTime.TryParse(wmPull, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedPull))
                        {
                            lastPullUtc = parsedPull.Kind == DateTimeKind.Utc ? parsedPull : parsedPull.ToUniversalTime();
                        }

                        settings.CloudSyncBindings.Add(new CloudSyncBinding
                        {
                            DatabaseId = cEl.GetAttribute("DatabaseId") ?? string.Empty,
                            ModelKeyHash = cEl.GetAttribute("ModelKeyHash") ?? string.Empty,
                            ApiBaseUrl = apiBaseUrl,
                            ProjectId = projectId,
                            BuildingId = buildingId,
                            ProjectCode = cEl.GetAttribute("ProjectCode") ?? string.Empty,
                            ProjectName = cEl.GetAttribute("ProjectName") ?? string.Empty,
                            BuildingCode = cEl.GetAttribute("BuildingCode") ?? string.Empty,
                            BuildingName = cEl.GetAttribute("BuildingName") ?? string.Empty,
                            CoordinateMode = cEl.GetAttribute("CoordinateMode") ?? string.Empty,
                            EffectiveRole = cEl.GetAttribute("EffectiveRole") ?? string.Empty,
                            Token = token,
                            Label = cEl.GetAttribute("Label") ?? string.Empty,
                            AutoSyncEnabled = autoSync,
                            LastPushWatermarkUtc = lastPushUtc,
                            LastPullWatermarkUtc = lastPullUtc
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
                    MergeScalarSettings(latest, settings, baseline);
                    MergeBindings(latest, settings, baseline);
                    MergeCloudBindings(latest, settings, baseline);
                    WriteSettings(path, latest, latest);
                    settings.OneDriveSyncBindings = latest.OneDriveSyncBindings;
                    settings.CloudSyncBindings = latest.CloudSyncBindings;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static void MergeScalarSettings(AppSettings latest, AppSettings proposed, AppSettings baseline)
        {
            foreach (var prop in typeof(AppSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0) continue;
                if (prop.Name == nameof(AppSettings.OneDriveSyncBindings) || prop.Name == nameof(AppSettings.CloudSyncBindings)) continue;
                var nextVal = prop.GetValue(proposed);
                if (baseline == null || !Equals(nextVal, prop.GetValue(baseline)))
                {
                    prop.SetValue(latest, nextVal);
                }
                else
                {
                    prop.SetValue(proposed, prop.GetValue(latest));
                }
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
                    (disk.LastPushWatermarkUtc == old.LastPushWatermarkUtc ||
                     !incoming.LastPushWatermarkUtc.HasValue ||
                     !disk.LastPushWatermarkUtc.HasValue ||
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

        private static void MergeCloudBindings(AppSettings latest, AppSettings proposed, AppSettings baseline)
        {
            var oldBindings = baseline?.CloudSyncBindings ?? new System.Collections.Generic.List<CloudSyncBinding>();
            var newBindings = proposed.CloudSyncBindings ?? new System.Collections.Generic.List<CloudSyncBinding>();
            foreach (var old in oldBindings.Where(b => b != null))
            {
                if (!newBindings.Any(b => SameCloudModel(b, old)))
                {
                    latest.CloudSyncBindings.RemoveAll(b =>
                        SameCloudModel(b, old)
                        && string.Equals(b.ProjectId, old.ProjectId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(b.BuildingId, old.BuildingId, StringComparison.OrdinalIgnoreCase));
                }
            }

            foreach (var incoming in newBindings.Where(b => b != null))
            {
                var old = oldBindings.FirstOrDefault(b => SameCloudModel(b, incoming));
                var disk = latest.CloudSyncBindings.FirstOrDefault(b => SameCloudModel(b, incoming));
                if (old == null
                    || !string.Equals(old.ApiBaseUrl ?? string.Empty, incoming.ApiBaseUrl ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(old.ProjectId ?? string.Empty, incoming.ProjectId ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(old.BuildingId ?? string.Empty, incoming.BuildingId ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(old.Token ?? string.Empty, incoming.Token ?? string.Empty, StringComparison.Ordinal))
                {
                    latest.UpsertCloudSyncBinding(incoming);
                    continue;
                }

                if (disk == null
                    || !string.Equals(disk.ApiBaseUrl ?? string.Empty, old.ApiBaseUrl ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(disk.ProjectId ?? string.Empty, old.ProjectId ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(disk.BuildingId ?? string.Empty, old.BuildingId ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(disk.Token ?? string.Empty, old.Token ?? string.Empty, StringComparison.Ordinal))
                {
                    continue;
                }

                if (old.AutoSyncEnabled != incoming.AutoSyncEnabled)
                    disk.AutoSyncEnabled = incoming.AutoSyncEnabled;
                if (!string.Equals(old.Label ?? string.Empty, incoming.Label ?? string.Empty, StringComparison.Ordinal))
                    disk.Label = incoming.Label ?? string.Empty;
                if (!string.Equals(old.ProjectCode ?? string.Empty, incoming.ProjectCode ?? string.Empty, StringComparison.Ordinal))
                    disk.ProjectCode = incoming.ProjectCode ?? string.Empty;
                if (!string.Equals(old.ProjectName ?? string.Empty, incoming.ProjectName ?? string.Empty, StringComparison.Ordinal))
                    disk.ProjectName = incoming.ProjectName ?? string.Empty;
                if (!string.Equals(old.BuildingCode ?? string.Empty, incoming.BuildingCode ?? string.Empty, StringComparison.Ordinal))
                    disk.BuildingCode = incoming.BuildingCode ?? string.Empty;
                if (!string.Equals(old.BuildingName ?? string.Empty, incoming.BuildingName ?? string.Empty, StringComparison.Ordinal))
                    disk.BuildingName = incoming.BuildingName ?? string.Empty;
                if (!string.Equals(old.CoordinateMode ?? string.Empty, incoming.CoordinateMode ?? string.Empty, StringComparison.Ordinal))
                    disk.CoordinateMode = incoming.CoordinateMode ?? string.Empty;
                if (!string.Equals(old.EffectiveRole ?? string.Empty, incoming.EffectiveRole ?? string.Empty, StringComparison.Ordinal))
                    disk.EffectiveRole = incoming.EffectiveRole ?? string.Empty;
                if (old.LastPushWatermarkUtc != incoming.LastPushWatermarkUtc &&
                    (disk.LastPushWatermarkUtc == old.LastPushWatermarkUtc ||
                     !incoming.LastPushWatermarkUtc.HasValue ||
                     !disk.LastPushWatermarkUtc.HasValue ||
                     incoming.LastPushWatermarkUtc.Value > disk.LastPushWatermarkUtc.Value))
                    disk.LastPushWatermarkUtc = incoming.LastPushWatermarkUtc;
                if (old.LastPullWatermarkUtc != incoming.LastPullWatermarkUtc &&
                    (disk.LastPullWatermarkUtc == old.LastPullWatermarkUtc ||
                     !incoming.LastPullWatermarkUtc.HasValue ||
                     !disk.LastPullWatermarkUtc.HasValue ||
                     incoming.LastPullWatermarkUtc.Value > disk.LastPullWatermarkUtc.Value))
                    disk.LastPullWatermarkUtc = incoming.LastPullWatermarkUtc;
                if (old.DatabaseId != incoming.DatabaseId || old.ModelKeyHash != incoming.ModelKeyHash)
                {
                    disk.DatabaseId = incoming.DatabaseId;
                    disk.ModelKeyHash = incoming.ModelKeyHash;
                }
            }
        }

        private static bool SameCloudModel(CloudSyncBinding left, CloudSyncBinding right) => left != null &&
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
                    writer.WriteElementString("ShowLegacyOneDriveSync", settings.ShowLegacyOneDriveSync ? "true" : "false");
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
                    writer.WriteElementString("CloudPortalUrl", settings.CloudPortalUrl ?? string.Empty);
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
                    writer.WriteStartElement("CloudSyncBindings");
                    if (latest.CloudSyncBindings != null)
                    {
                        foreach (var cBinding in latest.CloudSyncBindings)
                        {
                            if (cBinding == null || !cBinding.IsConfigured)
                            {
                                continue;
                            }

                            writer.WriteStartElement("CloudBinding");
                            writer.WriteAttributeString("DatabaseId", cBinding.DatabaseId ?? string.Empty);
                            writer.WriteAttributeString("ModelKeyHash", cBinding.ModelKeyHash ?? string.Empty);
                            writer.WriteAttributeString("ApiBaseUrl", CloudSyncBinding.NormalizeApiBaseUrl(cBinding.ApiBaseUrl));
                            writer.WriteAttributeString("ProjectId", cBinding.ProjectId);
                            writer.WriteAttributeString("BuildingId", cBinding.BuildingId);
                            writer.WriteAttributeString("ProjectCode", cBinding.ProjectCode ?? string.Empty);
                            writer.WriteAttributeString("ProjectName", cBinding.ProjectName ?? string.Empty);
                            writer.WriteAttributeString("BuildingCode", cBinding.BuildingCode ?? string.Empty);
                            writer.WriteAttributeString("BuildingName", cBinding.BuildingName ?? string.Empty);
                            writer.WriteAttributeString("CoordinateMode", cBinding.CoordinateMode ?? string.Empty);
                            writer.WriteAttributeString("EffectiveRole", cBinding.EffectiveRole ?? string.Empty);
                            writer.WriteAttributeString("Token", ProtectCloudToken(cBinding.Token));
                            writer.WriteAttributeString("Label", cBinding.Label ?? string.Empty);
                            writer.WriteAttributeString("AutoSyncEnabled", cBinding.AutoSyncEnabled ? "true" : "false");
                            writer.WriteAttributeString(
                                "LastPushWatermarkUtc",
                                cBinding.LastPushWatermarkUtc.HasValue
                                    ? cBinding.LastPushWatermarkUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
                                    : string.Empty);
                            writer.WriteAttributeString(
                                "LastPullWatermarkUtc",
                                cBinding.LastPullWatermarkUtc.HasValue
                                    ? cBinding.LastPullWatermarkUtc.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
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
