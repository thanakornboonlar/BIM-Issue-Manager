using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BIMIssueManager.AddIn.Domain
{
    public enum AppLanguage
    {
        English = 0,
        Thai = 1
    }

    public enum DateCalendarMode
    {
        GregorianCE = 0,
        ThaiSystemBE = 1
    }

    public enum ClashIsolateMode
    {
        HideOthers = 0,
        DimOthers = 1
    }

    public enum DatabaseStorageMode
    {
        LocalAppData = 0,
        SharedSiblingFolder = 1,
        CustomSharedFolder = 2
    }

    public enum PushpinShapeStyle
    {
        Lollipop = 0,
        Teardrop = 1,
        Hexagon = 2,
        Pill = 3
    }

    public enum PushpinSizePreset
    {
        Small = 0,
        Medium = 1,
        Large = 2
    }

    public enum PushpinLabelFormat
    {
        ShortNumber = 0,
        PrefixCode = 1,
        None = 2
    }

    public enum NwfAutoSaveMode
    {
        Debounce15Seconds = 0,
        Debounce30Seconds = 1,
        Debounce60Seconds = 2,
        BatchOnly = 3
    }

    public sealed class AppSettings
    {
        public const bool DefaultShowUnsavedNwfReminder = true;
        public const bool DefaultAutoSaveNwfEnabled = false;
        public const NwfAutoSaveMode DefaultAutoSaveNwfMode = NwfAutoSaveMode.Debounce30Seconds;
        public const bool DefaultAutoSaveEditorDraft = true;
        public const bool DefaultShowLegacyOneDriveSync = false;
        public const string DefaultClashSideAColorHex = "#EB3838";
        public const string DefaultClashSideBColorHex = "#29B857";
        public const ClashIsolateMode DefaultIsolateMode = ClashIsolateMode.HideOthers;
        public const int DefaultClashDimTransparencyPercent = 85;
        public const int MinClashDimTransparencyPercent = 50;
        public const int MaxClashDimTransparencyPercent = 95;
        public const bool DefaultPushpinsEnabled = true;

        public const PushpinShapeStyle DefaultPinShapeStyle = PushpinShapeStyle.Lollipop;
        public const PushpinSizePreset DefaultPinSizePreset = PushpinSizePreset.Small;
        public const PushpinLabelFormat DefaultPinLabelFormat = PushpinLabelFormat.ShortNumber;
        public const bool DefaultPinShowCrosshairReticle = true;
        public const bool DefaultPinBillboardFaceCamera = true;
        public const string DefaultPinStatusOpenHex = "#DC2626";
        public const string DefaultPinStatusInProgressHex = "#EA580C";
        public const string DefaultPinStatusInReviewHex = "#CA8A04";
        public const string DefaultPinStatusPendingHex = "#16A34A";
        public const string DefaultPinStatusClosedHex = "#64748B";

        private string _clashSideAColorHex = DefaultClashSideAColorHex;
        private string _clashSideBColorHex = DefaultClashSideBColorHex;
        private int _clashDimTransparencyPercent = DefaultClashDimTransparencyPercent;
        private double? _defaultPushpinDistanceMeters;
        private string _pinStatusOpenColorHex = DefaultPinStatusOpenHex;
        private string _pinStatusInProgressColorHex = DefaultPinStatusInProgressHex;
        private string _pinStatusInReviewColorHex = DefaultPinStatusInReviewHex;
        private string _pinStatusPendingColorHex = DefaultPinStatusPendingHex;
        private string _pinStatusClosedColorHex = DefaultPinStatusClosedHex;

        public AppLanguage Language { get; set; } = AppLanguage.English;

        public DateCalendarMode DateCalendarMode { get; set; } = DateCalendarMode.GregorianCE;

        public string ClashSideAColorHex
        {
            get => _clashSideAColorHex;
            set => _clashSideAColorHex = NormalizeHexColor(value, DefaultClashSideAColorHex);
        }

        public string ClashSideBColorHex
        {
            get => _clashSideBColorHex;
            set => _clashSideBColorHex = NormalizeHexColor(value, DefaultClashSideBColorHex);
        }

        public ClashIsolateMode DefaultClashIsolateMode { get; set; } = DefaultIsolateMode;

        public int ClashDimTransparencyPercent
        {
            get => _clashDimTransparencyPercent;
            set => _clashDimTransparencyPercent = ClampDimTransparencyPercent(value);
        }

        public bool DefaultShowPushpins { get; set; } = DefaultPushpinsEnabled;

        public double? DefaultPushpinDistanceMeters
        {
            get => _defaultPushpinDistanceMeters;
            set => _defaultPushpinDistanceMeters = NormalizePushpinDistanceMeters(value);
        }

        public PushpinShapeStyle PinShapeStyle { get; set; } = DefaultPinShapeStyle;

        public PushpinSizePreset PinSizePreset { get; set; } = DefaultPinSizePreset;

        public PushpinLabelFormat PinLabelFormat { get; set; } = DefaultPinLabelFormat;

        public bool PinShowCrosshairReticle { get; set; } = DefaultPinShowCrosshairReticle;

        public bool PinBillboardFaceCamera { get; set; } = DefaultPinBillboardFaceCamera;

        public bool ShowUnsavedNwfReminder { get; set; } = DefaultShowUnsavedNwfReminder;

        public bool AutoSaveNwfEnabled { get; set; } = DefaultAutoSaveNwfEnabled;

        public NwfAutoSaveMode AutoSaveNwfMode { get; set; } = DefaultAutoSaveNwfMode;

        public bool AutoSaveEditorDraft { get; set; } = DefaultAutoSaveEditorDraft;
        public bool ShowLegacyOneDriveSync { get; set; } = DefaultShowLegacyOneDriveSync;

        public int GetAutoSaveNwfDelaySeconds()
        {
            switch (AutoSaveNwfMode)
            {
                case NwfAutoSaveMode.Debounce15Seconds:
                    return 15;
                case NwfAutoSaveMode.Debounce60Seconds:
                    return 60;
                case NwfAutoSaveMode.BatchOnly:
                    return 0;
                case NwfAutoSaveMode.Debounce30Seconds:
                default:
                    return 30;
            }
        }

        public string PinStatusOpenColorHex
        {
            get => _pinStatusOpenColorHex;
            set => _pinStatusOpenColorHex = NormalizeHexColor(value, DefaultPinStatusOpenHex);
        }

        public string PinStatusInProgressColorHex
        {
            get => _pinStatusInProgressColorHex;
            set => _pinStatusInProgressColorHex = NormalizeHexColor(value, DefaultPinStatusInProgressHex);
        }

        public string PinStatusInReviewColorHex
        {
            get => _pinStatusInReviewColorHex;
            set => _pinStatusInReviewColorHex = NormalizeHexColor(value, DefaultPinStatusInReviewHex);
        }

        public string PinStatusPendingColorHex
        {
            get => _pinStatusPendingColorHex;
            set => _pinStatusPendingColorHex = NormalizeHexColor(value, DefaultPinStatusPendingHex);
        }

        public string PinStatusClosedColorHex
        {
            get => _pinStatusClosedColorHex;
            set => _pinStatusClosedColorHex = NormalizeHexColor(value, DefaultPinStatusClosedHex);
        }

        public string ReportProjectName { get; set; } = string.Empty;
        public string ReportDocumentCode { get; set; } = string.Empty;
        public string ReportPreparedBy { get; set; } = string.Empty;
        public string ReportLogoPath { get; set; } = string.Empty;
        public string UserDisplayName { get; set; } = string.Empty;
        public string UserEmail { get; set; } = string.Empty;
        public string UserRole { get; set; } = string.Empty;
        public string UserDepartment { get; set; } = string.Empty;
        public string UserDisciplineCode { get; set; } = string.Empty;
        public DatabaseStorageMode StorageMode { get; set; } = DatabaseStorageMode.LocalAppData;
        public string SharedStorageRootPath { get; set; } = string.Empty;
        public string CloudPortalUrl { get; set; } = string.Empty;
        public List<OneDriveSyncBinding> OneDriveSyncBindings { get; set; } = new List<OneDriveSyncBinding>();
        public List<CloudSyncBinding> CloudSyncBindings { get; set; } = new List<CloudSyncBinding>();

        public OneDriveSyncBinding FindOneDriveBinding(Guid databaseId, string modelKeyHash)
        {
            if (OneDriveSyncBindings == null || OneDriveSyncBindings.Count == 0)
            {
                return null;
            }

            var dbIdStr = databaseId == Guid.Empty ? string.Empty : databaseId.ToString("D");
            if (!string.IsNullOrEmpty(dbIdStr))
            {
                var exactDb = OneDriveSyncBindings.FirstOrDefault(b =>
                    b != null && string.Equals(b.DatabaseId, dbIdStr, StringComparison.OrdinalIgnoreCase));
                if (exactDb != null)
                {
                    return exactDb;
                }
            }

            if (!string.IsNullOrWhiteSpace(modelKeyHash))
            {
                return OneDriveSyncBindings.FirstOrDefault(b =>
                    b != null && string.Equals(b.ModelKeyHash, modelKeyHash, StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }

        public void UpsertOneDriveBinding(OneDriveSyncBinding binding)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            if (OneDriveSyncBindings == null)
            {
                OneDriveSyncBindings = new List<OneDriveSyncBinding>();
            }

            OneDriveSyncBindings.RemoveAll(b =>
                b == null
                || (!string.IsNullOrWhiteSpace(binding.DatabaseId) && string.Equals(b.DatabaseId, binding.DatabaseId, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(binding.ModelKeyHash) && string.Equals(b.ModelKeyHash, binding.ModelKeyHash, StringComparison.OrdinalIgnoreCase)));
            OneDriveSyncBindings.Add(binding.Clone());
        }

        public bool RemoveOneDriveBinding(Guid databaseId, string modelKeyHash)
        {
            if (OneDriveSyncBindings == null || OneDriveSyncBindings.Count == 0)
            {
                return false;
            }

            var dbIdStr = databaseId == Guid.Empty ? string.Empty : databaseId.ToString("D");
            var removed = OneDriveSyncBindings.RemoveAll(b =>
                b == null
                || (!string.IsNullOrEmpty(dbIdStr) && string.Equals(b.DatabaseId, dbIdStr, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(modelKeyHash) && string.Equals(b.ModelKeyHash, modelKeyHash, StringComparison.OrdinalIgnoreCase)));
            return removed > 0;
        }

        public CloudSyncBinding FindCloudSyncBinding(Guid databaseId, string modelKeyHash)
        {
            if (CloudSyncBindings == null || CloudSyncBindings.Count == 0)
            {
                return null;
            }

            var dbIdStr = databaseId == Guid.Empty ? string.Empty : databaseId.ToString("D");
            if (!string.IsNullOrEmpty(dbIdStr))
            {
                var exactDb = CloudSyncBindings.FirstOrDefault(b =>
                    b != null && string.Equals(b.DatabaseId, dbIdStr, StringComparison.OrdinalIgnoreCase));
                if (exactDb != null)
                {
                    return exactDb;
                }
            }

            if (!string.IsNullOrWhiteSpace(modelKeyHash))
            {
                return CloudSyncBindings.FirstOrDefault(b =>
                    b != null && string.Equals(b.ModelKeyHash, modelKeyHash, StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }

        public void UpsertCloudSyncBinding(CloudSyncBinding binding)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            if (CloudSyncBindings == null)
            {
                CloudSyncBindings = new List<CloudSyncBinding>();
            }

            CloudSyncBindings.RemoveAll(b =>
                b == null
                || (!string.IsNullOrWhiteSpace(binding.DatabaseId) && string.Equals(b.DatabaseId, binding.DatabaseId, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(binding.ModelKeyHash) && string.Equals(b.ModelKeyHash, binding.ModelKeyHash, StringComparison.OrdinalIgnoreCase)));
            CloudSyncBindings.Add(binding.Clone());
        }

        public bool RemoveCloudSyncBinding(Guid databaseId, string modelKeyHash)
        {
            if (CloudSyncBindings == null || CloudSyncBindings.Count == 0)
            {
                return false;
            }

            var dbIdStr = databaseId == Guid.Empty ? string.Empty : databaseId.ToString("D");
            var removed = CloudSyncBindings.RemoveAll(b =>
                b == null
                || (!string.IsNullOrEmpty(dbIdStr) && string.Equals(b.DatabaseId, dbIdStr, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(modelKeyHash) && string.Equals(b.ModelKeyHash, modelKeyHash, StringComparison.OrdinalIgnoreCase)));
            return removed > 0;
        }

        public AppSettings Clone()
        {
            return new AppSettings
            {
                Language = Language,
                DateCalendarMode = DateCalendarMode,
                ClashSideAColorHex = ClashSideAColorHex,
                ClashSideBColorHex = ClashSideBColorHex,
                DefaultClashIsolateMode = DefaultClashIsolateMode,
                ClashDimTransparencyPercent = ClashDimTransparencyPercent,
                DefaultShowPushpins = DefaultShowPushpins,
                DefaultPushpinDistanceMeters = DefaultPushpinDistanceMeters,
                PinShapeStyle = PinShapeStyle,
                PinSizePreset = PinSizePreset,
                PinLabelFormat = PinLabelFormat,
                PinShowCrosshairReticle = PinShowCrosshairReticle,
                PinBillboardFaceCamera = PinBillboardFaceCamera,
                ShowUnsavedNwfReminder = ShowUnsavedNwfReminder,
                AutoSaveNwfEnabled = AutoSaveNwfEnabled,
                AutoSaveNwfMode = AutoSaveNwfMode,
                AutoSaveEditorDraft = AutoSaveEditorDraft,
                ShowLegacyOneDriveSync = ShowLegacyOneDriveSync,
                PinStatusOpenColorHex = PinStatusOpenColorHex,
                PinStatusInProgressColorHex = PinStatusInProgressColorHex,
                PinStatusInReviewColorHex = PinStatusInReviewColorHex,
                PinStatusPendingColorHex = PinStatusPendingColorHex,
                PinStatusClosedColorHex = PinStatusClosedColorHex,
                ReportProjectName = ReportProjectName ?? string.Empty,
                ReportDocumentCode = ReportDocumentCode ?? string.Empty,
                ReportPreparedBy = ReportPreparedBy ?? string.Empty,
                ReportLogoPath = ReportLogoPath ?? string.Empty,
                UserDisplayName = UserDisplayName ?? string.Empty,
                UserEmail = UserEmail ?? string.Empty,
                UserRole = UserRole ?? string.Empty,
                UserDepartment = UserDepartment ?? string.Empty,
                UserDisciplineCode = UserDisciplineCode ?? string.Empty,
                StorageMode = StorageMode,
                SharedStorageRootPath = SharedStorageRootPath ?? string.Empty,
                CloudPortalUrl = CloudPortalUrl ?? string.Empty,
                OneDriveSyncBindings = (OneDriveSyncBindings ?? new List<OneDriveSyncBinding>())
                    .Where(b => b != null)
                    .Select(b => b.Clone())
                    .ToList(),
                CloudSyncBindings = (CloudSyncBindings ?? new List<CloudSyncBinding>())
                    .Where(b => b != null)
                    .Select(b => b.Clone())
                    .ToList()
            };
        }

        public string ResolveActorName()
        {
            if (!string.IsNullOrWhiteSpace(UserDisplayName))
            {
                return UserDisplayName.Trim();
            }

            var sysUser = Environment.UserName;
            return string.IsNullOrWhiteSpace(sysUser) ? "User" : sysUser.Trim();
        }

        public void ResetClashDefaults()
        {
            ClashSideAColorHex = DefaultClashSideAColorHex;
            ClashSideBColorHex = DefaultClashSideBColorHex;
            DefaultClashIsolateMode = DefaultIsolateMode;
            ClashDimTransparencyPercent = DefaultClashDimTransparencyPercent;
        }

        public void ResetPushpinDefaults()
        {
            DefaultShowPushpins = DefaultPushpinsEnabled;
            DefaultPushpinDistanceMeters = null;
            PinShapeStyle = DefaultPinShapeStyle;
            PinSizePreset = DefaultPinSizePreset;
            PinLabelFormat = DefaultPinLabelFormat;
            PinShowCrosshairReticle = DefaultPinShowCrosshairReticle;
            PinBillboardFaceCamera = DefaultPinBillboardFaceCamera;
            PinStatusOpenColorHex = DefaultPinStatusOpenHex;
            PinStatusInProgressColorHex = DefaultPinStatusInProgressHex;
            PinStatusInReviewColorHex = DefaultPinStatusInReviewHex;
            PinStatusPendingColorHex = DefaultPinStatusPendingHex;
            PinStatusClosedColorHex = DefaultPinStatusClosedHex;
        }

        public void ResetDisplayDefaults()
        {
            ResetClashDefaults();
            ResetPushpinDefaults();
        }

        public double GetPinScaleMultiplier()
        {
            switch (PinSizePreset)
            {
                case PushpinSizePreset.Medium:
                    return 1.22;
                case PushpinSizePreset.Large:
                    return 1.44;
                default:
                    return 1.00;
            }
        }

        public string GetPinStatusColorHex(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return PinStatusOpenColorHex;
                case IssueStatus.InProgress:
                    return PinStatusInProgressColorHex;
                case IssueStatus.InReview:
                    return PinStatusInReviewColorHex;
                case IssueStatus.Pending:
                    return PinStatusPendingColorHex;
                default:
                    return PinStatusClosedColorHex;
            }
        }

        public void GetPinStatusRgbBytes(IssueStatus status, out byte r, out byte g, out byte b)
        {
            string hex = GetPinStatusColorHex(status);
            if (!TryParseHexColorBytes(hex, out r, out g, out b))
            {
                r = 100;
                g = 116;
                b = 139;
            }
        }

        public string FormatPinBadgeLabel(long issueNumber)
        {
            return FormatPinBadgeLabel(issueNumber, PinLabelFormat);
        }

        public static string FormatPinBadgeLabel(long issueNumber, PushpinLabelFormat format)
        {
            if (format == PushpinLabelFormat.None)
            {
                return string.Empty;
            }

            long safeNum = Math.Max(0L, issueNumber);
            if (format == PushpinLabelFormat.PrefixCode)
            {
                return safeNum < 100L
                    ? string.Format(CultureInfo.InvariantCulture, "IS-{0:00}", safeNum)
                    : string.Format(CultureInfo.InvariantCulture, "IS-{0}", safeNum);
            }

            string digits = safeNum.ToString(CultureInfo.InvariantCulture);
            return digits.Length <= 2 ? ("#" + digits) : digits;
        }

        public static long ParseIssueNumberFromDisplayId(string displayId)
        {
            if (string.IsNullOrWhiteSpace(displayId))
            {
                return 0L;
            }

            int end = displayId.Length - 1;
            while (end >= 0 && !char.IsDigit(displayId[end]))
            {
                end--;
            }

            if (end < 0)
            {
                return 0L;
            }

            int start = end;
            while (start > 0 && char.IsDigit(displayId[start - 1]))
            {
                start--;
            }

            string numSlice = displayId.Substring(start, (end - start) + 1);
            return long.TryParse(numSlice, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed)
                ? parsed
                : 0L;
        }

        public bool HasSamePushpinAppearance(AppSettings other)
        {
            if (other == null)
            {
                return false;
            }

            bool sameDist = (!DefaultPushpinDistanceMeters.HasValue && !other.DefaultPushpinDistanceMeters.HasValue)
                || (DefaultPushpinDistanceMeters.HasValue
                    && other.DefaultPushpinDistanceMeters.HasValue
                    && Math.Abs(DefaultPushpinDistanceMeters.Value - other.DefaultPushpinDistanceMeters.Value) < 1e-6);

            return DefaultShowPushpins == other.DefaultShowPushpins
                && sameDist
                && PinShapeStyle == other.PinShapeStyle
                && PinSizePreset == other.PinSizePreset
                && PinLabelFormat == other.PinLabelFormat
                && PinShowCrosshairReticle == other.PinShowCrosshairReticle
                && PinBillboardFaceCamera == other.PinBillboardFaceCamera
                && string.Equals(PinStatusOpenColorHex, other.PinStatusOpenColorHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(PinStatusInProgressColorHex, other.PinStatusInProgressColorHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(PinStatusInReviewColorHex, other.PinStatusInReviewColorHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(PinStatusPendingColorHex, other.PinStatusPendingColorHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(PinStatusClosedColorHex, other.PinStatusClosedColorHex, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeHexColor(string value, string fallback)
        {
            return TryParseHexColorBytes(value, out byte r, out byte g, out byte b)
                ? FormatHexColor(r, g, b)
                : fallback;
        }

        public static string FormatHexColor(byte r, byte g, byte b)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
        }

        public static bool TryParseHexColorBytes(
            string value,
            out byte r,
            out byte g,
            out byte b)
        {
            r = 0;
            g = 0;
            b = 0;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(1);
            }

            if (trimmed.Length != 6)
            {
                return false;
            }

            return byte.TryParse(trimmed.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                && byte.TryParse(trimmed.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                && byte.TryParse(trimmed.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
        }

        public static int ClampDimTransparencyPercent(int value)
        {
            if (value < MinClashDimTransparencyPercent)
            {
                return MinClashDimTransparencyPercent;
            }

            if (value > MaxClashDimTransparencyPercent)
            {
                return MaxClashDimTransparencyPercent;
            }

            return value;
        }

        public static double? NormalizePushpinDistanceMeters(double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value) || value.Value <= 0)
            {
                return null;
            }

            return value.Value;
        }
    }
}
