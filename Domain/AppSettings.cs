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

    public sealed class AppSettings
    {
        public const string DefaultClashSideAColorHex = "#EB3838";
        public const string DefaultClashSideBColorHex = "#29B857";
        public const ClashIsolateMode DefaultIsolateMode = ClashIsolateMode.HideOthers;
        public const int DefaultClashDimTransparencyPercent = 85;
        public const int MinClashDimTransparencyPercent = 50;
        public const int MaxClashDimTransparencyPercent = 95;
        public const bool DefaultPushpinsEnabled = true;

        private string _clashSideAColorHex = DefaultClashSideAColorHex;
        private string _clashSideBColorHex = DefaultClashSideBColorHex;
        private int _clashDimTransparencyPercent = DefaultClashDimTransparencyPercent;
        private double? _defaultPushpinDistanceMeters;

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
        public List<OneDriveSyncBinding> OneDriveSyncBindings { get; set; } = new List<OneDriveSyncBinding>();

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
                OneDriveSyncBindings = (OneDriveSyncBindings ?? new List<OneDriveSyncBinding>())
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

        public void ResetDisplayDefaults()
        {
            ClashSideAColorHex = DefaultClashSideAColorHex;
            ClashSideBColorHex = DefaultClashSideBColorHex;
            DefaultClashIsolateMode = DefaultIsolateMode;
            ClashDimTransparencyPercent = DefaultClashDimTransparencyPercent;
            DefaultShowPushpins = DefaultPushpinsEnabled;
            DefaultPushpinDistanceMeters = null;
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
