using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Settings;

namespace BIMIssueManager.AddIn.Presentation.Localization
{
    internal static class Loc
    {
        private static bool _initialized;
        private static AppSettings _current = new AppSettings();
        private static readonly object SettingsGate = new object();
        private static readonly ConditionalWeakTable<AppSettings, AppSettings> SettingsBaselines =
            new ConditionalWeakTable<AppSettings, AppSettings>();

        public static event EventHandler LanguageChanged;

        public static AppLanguage CurrentLanguage
        {
            get
            {
                lock (SettingsGate)
                {
                    EnsureInitialized();
                    return _current.Language;
                }
            }
        }

        public static DateCalendarMode CurrentDateCalendarMode
        {
            get
            {
                lock (SettingsGate)
                {
                    EnsureInitialized();
                    return _current.DateCalendarMode;
                }
            }
        }

        public static bool IsThai => CurrentLanguage == AppLanguage.Thai;

        public static string ShortLanguageCode => IsThai ? "TH" : "EN";

        public static string ResolveActorName()
        {
            lock (SettingsGate)
            {
                EnsureInitialized();
                return _current.ResolveActorName();
            }
        }

        public static AppSettings GetCurrentSettings()
        {
            lock (SettingsGate)
            {
                EnsureInitialized();
                var snapshot = _current.Clone();
                SettingsBaselines.Add(snapshot, _current);
                return snapshot;
            }
        }

        public static void EnsureInitialized() => EnsureInitialized(null);

        internal static void EnsureInitialized(AppSettings initialSettings)
        {
            lock (SettingsGate)
            {
                if (_initialized)
                    return;
                _current = initialSettings?.Clone() ?? AppSettingsService.Load();
                _initialized = true;
            }
        }

        public static void ReloadFromDisk()
        {
            bool changed;
            lock (SettingsGate)
            {
                var loaded = AppSettingsService.Load();
                changed = loaded.Language != _current.Language || loaded.DateCalendarMode != _current.DateCalendarMode;
                _current = loaded;
                _initialized = true;
            }
            if (changed)
            {
                RaiseLanguageChanged();
            }
        }

        public static void ApplySettings(AppSettings settings, bool persist = true, bool throwOnSaveFailure = false)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            bool changed;
            lock (SettingsGate)
            {
                EnsureInitialized();
                changed = settings.Language != _current.Language || settings.DateCalendarMode != _current.DateCalendarMode;
                var next = settings.Clone();
                if (persist)
                {
                    if (!SettingsBaselines.TryGetValue(settings, out var baseline))
                        baseline = _current;
                    try { AppSettingsService.Save(next, baseline); }
                    catch (System.IO.IOException) when (!throwOnSaveFailure) { }
                    catch (System.Xml.XmlException) when (!throwOnSaveFailure) { }
                    catch (UnauthorizedAccessException) when (!throwOnSaveFailure) { }
                }
                _current = next;
            }

            if (changed)
            {
                RaiseLanguageChanged();
            }
        }

        public static void SetLanguage(AppLanguage language, bool persist = true)
        {
            var next = GetCurrentSettings();
            next.Language = language;
            ApplySettings(next, persist);
        }

        public static void ToggleLanguage(bool persist = true)
        {
            SetLanguage(IsThai ? AppLanguage.English : AppLanguage.Thai, persist);
        }

        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            EnsureInitialized();
            IReadOnlyDictionary<string, string> active = IsThai ? StringsTh.All : StringsEn.All;
            if (active.TryGetValue(key, out string value) && value != null)
            {
                return value;
            }

            if (StringsEn.All.TryGetValue(key, out string fallback) && fallback != null)
            {
                return fallback;
            }

            return key;
        }

        public static string Format(string key, params object[] args)
        {
            string pattern = Get(key);
            if (args == null || args.Length == 0)
            {
                return pattern;
            }

            return string.Format(CultureInfo.CurrentCulture, pattern, args);
        }

        public static string Text(string english, string thai)
        {
            return IsThai ? (thai ?? english ?? string.Empty) : (english ?? string.Empty);
        }

        public static string TextFormat(string english, string thai, params object[] args)
        {
            string pattern = Text(english, thai);
            if (args == null || args.Length == 0)
            {
                return pattern;
            }

            return string.Format(CultureInfo.CurrentCulture, pattern, args);
        }

        public static string Status(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return Get("Enum.Status.Open");
                case IssueStatus.InProgress:
                    return Get("Enum.Status.InProgress");
                case IssueStatus.Pending:
                    return Get("Enum.Status.Pending");
                case IssueStatus.InReview:
                    return Get("Enum.Status.InReview");
                case IssueStatus.Closed:
                    return Get("Enum.Status.Closed");
                default:
                    return status.ToString();
            }
        }

        public static string Priority(IssuePriority priority)
        {
            switch (priority)
            {
                case IssuePriority.Low:
                    return Get("Enum.Priority.Low");
                case IssuePriority.Normal:
                    return Get("Enum.Priority.Normal");
                case IssuePriority.High:
                    return Get("Enum.Priority.High");
                case IssuePriority.Critical:
                    return Get("Enum.Priority.Critical");
                default:
                    return priority.ToString();
            }
        }

        public static string Source(IssueSourceType sourceType)
        {
            switch (sourceType)
            {
                case IssueSourceType.Manual:
                    return Get("Enum.Source.Manual");
                case IssueSourceType.Clash:
                    return Get("Enum.Source.Clash");
                case IssueSourceType.Bcf:
                    return Get("Enum.Source.Bcf");
                case IssueSourceType.Viewpoint:
                    return Get("Enum.Source.Viewpoint");
                default:
                    return sourceType.ToString();
            }
        }

        public static string RootCausePresetLabel(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmed = value.Trim();
            if (!IsThai)
            {
                return trimmed;
            }

            if (string.Equals(trimmed, "Design Conflict", StringComparison.OrdinalIgnoreCase))
            {
                return Get("RootCause.DesignConflict");
            }

            if (string.Equals(trimmed, "Clearance / Space", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Clearance / Access", StringComparison.OrdinalIgnoreCase))
            {
                return Get("RootCause.ClearanceSpace");
            }

            if (string.Equals(trimmed, "Modeling Oversight", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Modeling Error", StringComparison.OrdinalIgnoreCase))
            {
                return Get("RootCause.ModelingOversight");
            }

            if (string.Equals(trimmed, "Constructability", StringComparison.OrdinalIgnoreCase))
            {
                return Get("RootCause.Constructability");
            }

            if (string.Equals(trimmed, "Missing Info", StringComparison.OrdinalIgnoreCase))
            {
                return Get("RootCause.MissingInfo");
            }

            if (string.Equals(trimmed, "Code Compliance", StringComparison.OrdinalIgnoreCase))
            {
                return "ข้อกำหนด / มาตรฐานกฎหมาย";
            }

            if (string.Equals(trimmed, "Unspecified", StringComparison.OrdinalIgnoreCase))
            {
                return Get("Common.Unspecified");
            }

            return trimmed;
        }

        public static string RootCauseCanonicalFromInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            string trimmed = input.Trim();
            var pairs = new (string Canonical, string Key)[]
            {
                ("Design Conflict", "RootCause.DesignConflict"),
                ("Clearance / Space", "RootCause.ClearanceSpace"),
                ("Modeling Oversight", "RootCause.ModelingOversight"),
                ("Constructability", "RootCause.Constructability"),
                ("Missing Info", "RootCause.MissingInfo")
            };

            foreach (var pair in pairs)
            {
                if (string.Equals(trimmed, pair.Canonical, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, StringsEn.All[pair.Key], StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, StringsTh.All[pair.Key], StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Canonical;
                }
            }

            return trimmed;
        }

        private static readonly (string Canonical, string Key)[] IssueTypePairs =
        {
            ("Coordination", "Type.Coordination"),
            ("Clash", "Type.Clash"),
            ("Design", "Type.Design"),
            ("Quality", "Type.Quality"),
            ("Safety", "Type.Safety")
        };

        private static readonly (string Canonical, string Key)[] IssueSubtypePairs =
        {
            ("Cross-Discipline", "Subtype.CrossDiscipline"),
            ("Routing", "Subtype.Routing"),
            ("Access & Maintenance", "Subtype.AccessMaintenance"),
            ("Hard Clash", "Subtype.HardClash"),
            ("Clearance", "Subtype.Clearance"),
            ("Duplicate", "Subtype.Duplicate"),
            ("Architectural", "Subtype.Architectural"),
            ("Structural", "Subtype.Structural"),
            ("MEP", "Subtype.MEP"),
            ("Missing Info", "Subtype.MissingInfo"),
            ("Modeling Standard", "Subtype.ModelingStandard"),
            ("Naming / Metadata", "Subtype.NamingMetadata"),
            ("Geometry", "Subtype.Geometry"),
            ("Egress / Fire", "Subtype.EgressFire"),
            ("Guardrail / Fall", "Subtype.GuardrailFall"),
            ("Equipment Clearance", "Subtype.EquipmentClearance")
        };

        public static string IssueTypeLabel(string value)
        {
            return ResolvePresetLabel(value, IssueTypePairs);
        }

        public static string IssueTypeCanonicalFromInput(string input)
        {
            return ResolveCanonicalFromInput(input, IssueTypePairs);
        }

        public static string IssueSubtypeLabel(string value)
        {
            return ResolvePresetLabel(value, IssueSubtypePairs);
        }

        public static string IssueSubtypeCanonicalFromInput(string input)
        {
            return ResolveCanonicalFromInput(input, IssueSubtypePairs);
        }

        private static string ResolvePresetLabel(
            string value,
            (string Canonical, string Key)[] pairs)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmed = value.Trim();
            foreach (var pair in pairs)
            {
                if (string.Equals(trimmed, pair.Canonical, StringComparison.OrdinalIgnoreCase))
                {
                    return Get(pair.Key);
                }
            }

            return trimmed;
        }

        private static string ResolveCanonicalFromInput(
            string input,
            (string Canonical, string Key)[] pairs)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            string trimmed = input.Trim();
            foreach (var pair in pairs)
            {
                if (string.Equals(trimmed, pair.Canonical, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, StringsEn.All[pair.Key], StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, StringsTh.All[pair.Key], StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Canonical;
                }
            }

            return trimmed;
        }

        public static string HistoryAction(string action)
        {
            if (string.IsNullOrWhiteSpace(action) || !IsThai)
            {
                return action ?? string.Empty;
            }

            switch (action.Trim())
            {
                case "Created":
                    return "สร้างประเด็น";
                case "Updated":
                    return "แก้ไขข้อมูล";
                case "Status Changed":
                    return "เปลี่ยนสถานะ";
                case "Restored":
                    return "กู้คืนข้อมูล";
                default:
                    return action;
            }
        }

        public static string HistoryField(string fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName) || !IsThai)
            {
                return fieldName ?? string.Empty;
            }

            switch (fieldName.Trim())
            {
                case "Title":
                    return "หัวข้อ";
                case "Description":
                    return "รายละเอียด";
                case "Status":
                    return "สถานะ";
                case "Priority":
                    return "ความสำคัญ";
                case "Assignee":
                    return "ผู้รับผิดชอบ";
                case "DueDate":
                case "Due date":
                    return "กำหนดเสร็จ";
                case "Level":
                    return "ชั้น (Level)";
                case "Location":
                    return "ตำแหน่ง";
                case "RootCause":
                case "Root cause":
                    return "สาเหตุหลัก";
                case "ViewpointReference":
                case "Viewpoint":
                    return "มุมมอง (Viewpoint)";
                case "PinPosition":
                case "Pin":
                    return "หมุด 3D";
                case "IssueType":
                    return "ประเภทประเด็น";
                case "IssueSubtype":
                    return "ประเภทย่อย";
                case "StartDate":
                    return "วันเริ่มต้น";
                case "IsPublished":
                    return "สถานะเผยแพร่";
                case "Watchers":
                    return "ผู้ติดตาม";
                case "Attachments":
                    return "ไฟล์แนบ";
                default:
                    if (fieldName.Trim().StartsWith("CF:", StringComparison.OrdinalIgnoreCase))
                    {
                        return "ฟิลด์: " + fieldName.Trim().Substring(3).Trim();
                    }

                    return fieldName;
            }
        }

        public static string FormatShortDate(DateTime date)
        {
            EnsureInitialized();
            if (!IsThai && _current.DateCalendarMode == DateCalendarMode.GregorianCE)
            {
                return date.ToString("d", CultureInfo.CurrentCulture);
            }

            int year = _current.DateCalendarMode == DateCalendarMode.ThaiSystemBE
                ? date.Year + 543
                : date.Year;
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:D2}/{1:D2}/{2:D4}",
                date.Day,
                date.Month,
                year);
        }

        public static string FormatLocalDateTime(DateTime utcOrLocal)
        {
            DateTime local = utcOrLocal.Kind == DateTimeKind.Utc
                ? utcOrLocal.ToLocalTime()
                : utcOrLocal;
            EnsureInitialized();
            if (!IsThai && _current.DateCalendarMode == DateCalendarMode.GregorianCE)
            {
                return local.ToString("g", CultureInfo.CurrentCulture);
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1:D2}:{2:D2}",
                FormatShortDate(local),
                local.Hour,
                local.Minute);
        }

        public static string FormatRelativeTime(DateTime utcOrLocal)
        {
            var utc = utcOrLocal.Kind == DateTimeKind.Utc
                ? utcOrLocal
                : (utcOrLocal.Kind == DateTimeKind.Local ? utcOrLocal.ToUniversalTime() : DateTime.SpecifyKind(utcOrLocal, DateTimeKind.Utc));
            var diff = DateTime.UtcNow - utc;
            if (diff.TotalSeconds < 60)
            {
                return Get("Time.JustNow");
            }

            if (diff.TotalMinutes < 60)
            {
                return Format("Time.MinutesAgo", Math.Max(1, (int)Math.Floor(diff.TotalMinutes)));
            }

            if (diff.TotalHours < 24)
            {
                return Format("Time.HoursAgo", Math.Max(1, (int)Math.Floor(diff.TotalHours)));
            }

            if (diff.TotalDays < 14)
            {
                return Format("Time.DaysAgo", Math.Max(1, (int)Math.Floor(diff.TotalDays)));
            }

            return FormatShortDate(utc.ToLocalTime());
        }

        private static void RaiseLanguageChanged()
        {
            try
            {
                LanguageChanged?.Invoke(null, EventArgs.Empty);
            }
            catch
            {
            }
        }
    }
}
