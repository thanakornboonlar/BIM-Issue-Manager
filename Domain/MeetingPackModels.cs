using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using BIMIssueManager.AddIn.Infrastructure.Excel;

namespace BIMIssueManager.AddIn.Domain
{
    public enum MeetingPackIssueScope
    {
        AllPublished = 0,
        ActiveOnly = 1,
        UpdatedLast7Days = 2,
        CurrentGridFilter = 3
    }

    public sealed class MeetingPackSnapshot
    {
        public string MeetingNumber { get; set; } = string.Empty;
        public string MeetingDate { get; set; } = string.Empty;
        public int TotalIssues { get; set; }
        public int ClosedIssues { get; set; }
        public int UnclosedIssues { get; set; }
        public int OverdueIssues { get; set; }
        public int TotalClashes { get; set; }
        public int RemainingClashes { get; set; }
        public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;

        public MeetingPackSnapshot Clone()
        {
            return new MeetingPackSnapshot
            {
                MeetingNumber = MeetingNumber ?? string.Empty,
                MeetingDate = MeetingDate ?? string.Empty,
                TotalIssues = TotalIssues,
                ClosedIssues = ClosedIssues,
                UnclosedIssues = UnclosedIssues,
                OverdueIssues = OverdueIssues,
                TotalClashes = TotalClashes,
                RemainingClashes = RemainingClashes,
                CapturedAtUtc = CapturedAtUtc
            };
        }
    }

    internal sealed class MeetingPackDelta
    {
        public bool HasBaseline { get; set; }
        public string BaselineLabel { get; set; } = string.Empty;
        public int ClosedDelta { get; set; }
        public int UnclosedDelta { get; set; }
        public int OverdueDelta { get; set; }
        public int RemainingClashDelta { get; set; }
    }

    internal sealed class MeetingPackRolloverState
    {
        public string MeetingNumber { get; set; } = string.Empty;
        public string ReviewCycle { get; set; } = string.Empty;
        public string MeetingDate { get; set; } = string.Empty;
        public string MeetingTimeRange { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public string NextMeetingDate { get; set; } = string.Empty;
        public string NextMeetingTime { get; set; } = string.Empty;
        public string NextMeetingLocation { get; set; } = string.Empty;
        public string NextMeetingTopic { get; set; } = string.Empty;
        public MeetingPackSnapshot PreviousMeetingSnapshot { get; set; }
    }

    public sealed class MeetingAgendaItem
    {
        public int Order { get; set; }
        public string Topic { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public string Presenter { get; set; } = string.Empty;
        public int DurationMinutes { get; set; } = 10;
        public string LiveStatsKind { get; set; } = string.Empty;
    }

    public sealed class MeetingAttendee
    {
        public int Order { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Status { get; set; } = "เข้าร่วม";
    }

    public sealed class MeetingBuildingSource
    {
        public bool Included { get; set; } = true;
        public string BuildingCode { get; set; } = string.Empty;
        public string ModelFilePath { get; set; } = string.Empty;
        public string DatabasePath { get; set; } = string.Empty;
        public string ClashXmlPath { get; set; } = string.Empty;
        public bool IsActiveDocument { get; set; }
    }

    public sealed class MeetingPackProfile
    {
        public string ProjectName { get; set; } = string.Empty;
        public string MeetingNumber { get; set; } = "BIM Meeting #01";
        public string MeetingTopic { get; set; } = "การประสานงานและตรวจแบบ BIM (Clash Detection)";
        public string ReviewCycle { get; set; } = "Cycle 1 Clash Review";
        public string MeetingDate { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string MeetingTimeRange { get; set; } = "14:00 - 15:00 น.";
        public string StartTime { get; set; } = "14:00:00";
        public string Location { get; set; } = string.Empty;

        public string NextMeetingDate { get; set; } = DateTime.Today.AddDays(7).ToString("yyyy-MM-dd");
        public string NextMeetingTime { get; set; } = "14:00 - 15:00 น.";
        public string NextMeetingLocation { get; set; } = string.Empty;
        public string NextMeetingTopic { get; set; } = "ติดตามผล Issue และส่งตรวจ Clash Detection รอบถัดไป";

        public string RecorderName { get; set; } = Environment.UserName;
        public string RecorderRole { get; set; } = "BIM Coordinator";

        public string PurposeText { get; set; } =
            "1. รายงานผลการตรวจสอบการชนกันของแบบ (Clash Detection Report)\r\n"
            + "2. พิจารณาข้อขัดแย้งหลักระหว่างงานโครงสร้าง (ST), งานระบบประกอบอาคาร (MEP) และงานสถาปัตยกรรม (AR)\r\n"
            + "3. กำหนดแนวทางแก้ไข ผู้รับผิดชอบ (Action Party) และวันกำหนดส่งมอบแบบแก้ไข (Due Date)";

        public string ExecutiveOverview { get; set; } = string.Empty;
        public bool InjectLiveStatsIntoAgenda { get; set; } = true;
        public ExcelImageExportMode ImageExportMode { get; set; } = ExcelImageExportMode.PlaceInCell;
        public bool IncludeDrafts { get; set; }

        public MeetingPackIssueScope IssueScope { get; set; } = MeetingPackIssueScope.AllPublished;
        public bool IncludePriorityAndWatchers { get; set; } = true;
        public bool IncludeBeforeAfterPhotos { get; set; } = true;

        public bool IncludeSheetAgenda { get; set; } = true;
        public bool IncludeSheetMinutes { get; set; } = true;
        public bool IncludeSheetIssueLog { get; set; } = true;
        public bool IncludeSheetClashDetection { get; set; } = true;
        public bool IncludeSheetRolesDirectory { get; set; } = true;
        public bool IncludeSheetWeeklyKpi { get; set; } = true;

        public bool EnableAutoFilter { get; set; } = true;
        public bool EnablePrintReadySetup { get; set; } = true;
        public bool EmbedWeeklyKpiChart { get; set; } = true;
        public bool IncludeWowDelta { get; set; } = true;

        public bool CopyActionDigestAfterExport { get; set; } = true;
        public bool ExportSplitByTeam { get; set; }
        public MeetingPackSnapshot PreviousMeetingSnapshot { get; set; }

        public List<MeetingBuildingSource> Buildings { get; set; } = new List<MeetingBuildingSource>();
        public List<MeetingAgendaItem> AgendaItems { get; set; } = new List<MeetingAgendaItem>();
        public List<MeetingAttendee> Attendees { get; set; } = new List<MeetingAttendee>();
        public bool HasCustomRolesDirectory { get; set; }
        public List<RoleDirectoryEntry> RolesDirectory { get; set; } = new List<RoleDirectoryEntry>();

        internal int GetSelectedSheetCount()
        {
            int count = 0;
            if (IncludeSheetAgenda) count++;
            if (IncludeSheetMinutes) count++;
            if (IncludeSheetIssueLog) count++;
            if (IncludeSheetClashDetection) count++;
            if (IncludeSheetRolesDirectory) count++;
            if (IncludeSheetWeeklyKpi) count++;
            return count;
        }

        internal bool HasAnySheetSelected() => GetSelectedSheetCount() > 0;
    }

    internal static class MeetingPackRolloverHelper
    {
        private static readonly Regex TrailingNumberRegex = new Regex(
            @"^(.*?)(\d+)(\s*)$",
            RegexOptions.Compiled);

        private static readonly Regex CycleNumberRegex = new Regex(
            @"(\d+)",
            RegexOptions.Compiled);

        internal static MeetingPackRolloverState CaptureUndoState(MeetingPackProfile profile)
        {
            if (profile == null)
            {
                return null;
            }

            return new MeetingPackRolloverState
            {
                MeetingNumber = profile.MeetingNumber ?? string.Empty,
                ReviewCycle = profile.ReviewCycle ?? string.Empty,
                MeetingDate = profile.MeetingDate ?? string.Empty,
                MeetingTimeRange = profile.MeetingTimeRange ?? string.Empty,
                Location = profile.Location ?? string.Empty,
                NextMeetingDate = profile.NextMeetingDate ?? string.Empty,
                NextMeetingTime = profile.NextMeetingTime ?? string.Empty,
                NextMeetingLocation = profile.NextMeetingLocation ?? string.Empty,
                NextMeetingTopic = profile.NextMeetingTopic ?? string.Empty,
                PreviousMeetingSnapshot = profile.PreviousMeetingSnapshot?.Clone()
            };
        }

        internal static void RestoreUndoState(MeetingPackProfile profile, MeetingPackRolloverState state)
        {
            if (profile == null || state == null)
            {
                return;
            }

            profile.MeetingNumber = state.MeetingNumber ?? string.Empty;
            profile.ReviewCycle = state.ReviewCycle ?? string.Empty;
            profile.MeetingDate = state.MeetingDate ?? string.Empty;
            profile.MeetingTimeRange = state.MeetingTimeRange ?? string.Empty;
            profile.Location = state.Location ?? string.Empty;
            profile.NextMeetingDate = state.NextMeetingDate ?? string.Empty;
            profile.NextMeetingTime = state.NextMeetingTime ?? string.Empty;
            profile.NextMeetingLocation = state.NextMeetingLocation ?? string.Empty;
            profile.NextMeetingTopic = state.NextMeetingTopic ?? string.Empty;
            profile.PreviousMeetingSnapshot = state.PreviousMeetingSnapshot?.Clone();
        }

        internal static void AdvanceToNextMeeting(
            MeetingPackProfile profile,
            int totalIssues,
            int closedIssues,
            int unclosedIssues,
            int overdueIssues,
            int totalClashes,
            int remainingClashes)
        {
            if (profile == null)
            {
                return;
            }

            profile.PreviousMeetingSnapshot = new MeetingPackSnapshot
            {
                MeetingNumber = (profile.MeetingNumber ?? string.Empty).Trim(),
                MeetingDate = (profile.MeetingDate ?? string.Empty).Trim(),
                TotalIssues = totalIssues,
                ClosedIssues = closedIssues,
                UnclosedIssues = unclosedIssues,
                OverdueIssues = overdueIssues,
                TotalClashes = totalClashes,
                RemainingClashes = remainingClashes,
                CapturedAtUtc = DateTime.UtcNow
            };

            profile.MeetingNumber = IncrementTrailingNumber(profile.MeetingNumber, " #02");
            profile.ReviewCycle = IncrementFirstNumber(profile.ReviewCycle);

            if (!string.IsNullOrWhiteSpace(profile.NextMeetingDate))
            {
                profile.MeetingDate = profile.NextMeetingDate.Trim();
            }

            if (!string.IsNullOrWhiteSpace(profile.NextMeetingTime))
            {
                profile.MeetingTimeRange = profile.NextMeetingTime.Trim();
            }

            if (!string.IsNullOrWhiteSpace(profile.NextMeetingLocation))
            {
                profile.Location = profile.NextMeetingLocation.Trim();
            }

            DateTime currentDate;
            if (!DateTime.TryParseExact(
                    (profile.MeetingDate ?? string.Empty).Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out currentDate)
                && !DateTime.TryParse((profile.MeetingDate ?? string.Empty).Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out currentDate))
            {
                currentDate = DateTime.Today;
            }

            profile.NextMeetingDate = currentDate.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        internal static string IncrementTrailingNumber(string text, string fallbackSuffix = " #02")
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "BIM Meeting #02";
            }

            var trimmed = text.Trim();
            var match = TrailingNumberRegex.Match(trimmed);
            if (!match.Success)
            {
                return trimmed + fallbackSuffix;
            }

            var digits = match.Groups[2].Value;
            long val;
            if (!long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return trimmed + fallbackSuffix;
            }

            var nextDigits = (val + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
            return match.Groups[1].Value + nextDigits;
        }

        private static string IncrementFirstNumber(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return text ?? string.Empty;
            }

            var match = CycleNumberRegex.Match(text);
            if (!match.Success)
            {
                return text;
            }

            long val;
            if (!long.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return text;
            }

            var replacement = (val + 1).ToString(CultureInfo.InvariantCulture).PadLeft(match.Value.Length, '0');
            return text.Substring(0, match.Index) + replacement + text.Substring(match.Index + match.Length);
        }
    }

    internal static partial class MeetingStandardDirectory
    {
        internal static List<MeetingAgendaItem> CreateDefaultAgendaItems()
        {
            return new List<MeetingAgendaItem>
            {
                new MeetingAgendaItem
                {
                    Order = 1,
                    Topic = "เปิดประชุม / เช็กชื่อ / รับรองรายงานครั้งก่อน",
                    Details = "เปิดประชุม เช็กชื่อผู้เข้าร่วม และรับรองรายงานการประชุมครั้งก่อน",
                    Presenter = "Project Manager",
                    DurationMinutes = 5
                },
                new MeetingAgendaItem
                {
                    Order = 2,
                    Topic = "ทบทวนมติและ Action Items ครั้งก่อน",
                    Details = "ติดตามความคืบหน้าของมติที่ประชุมและ Action Items จากครั้งก่อน โดยผู้รับผิดชอบแต่ละรายการ",
                    Presenter = "BIM Manager",
                    DurationMinutes = 10
                },
                new MeetingAgendaItem
                {
                    Order = 3,
                    Topic = "สรุปสถานะ Clash Detection",
                    Details = "(อัปเดตตัวเลขอัตโนมัติจากข้อมูล Clash ทุกอาคาร)",
                    Presenter = "BIM Coordinator",
                    DurationMinutes = 10,
                    LiveStatsKind = "Clash"
                },
                new MeetingAgendaItem
                {
                    Order = 4,
                    Topic = "สรุปสถานะ Issue Log",
                    Details = "(อัปเดตตัวเลขอัตโนมัติจากข้อมูล Issue 5 สถานะ)",
                    Presenter = "BIM Coordinator",
                    DurationMinutes = 10,
                    LiveStatsKind = "Issue"
                },
                new MeetingAgendaItem
                {
                    Order = 5,
                    Topic = "Issue ค้าง / เกินกำหนด / ยังไม่มีผู้รับผิดชอบ",
                    Details = "(อัปเดตตัวเลขอัตโนมัติและรายการค้างด้านล่าง)",
                    Presenter = "BIM Manager / ผู้รับผิดชอบแต่ละ Issue",
                    DurationMinutes = 15,
                    LiveStatsKind = "Action"
                },
                new MeetingAgendaItem
                {
                    Order = 6,
                    Topic = "แผนส่งตรวจ Clash Detection รอบถัดไป",
                    Details = "กำหนดแนวทางแก้ไข ผู้รับผิดชอบ และวันส่งแบบแก้ไข เพื่อรวมโมเดลและส่งตรวจก่อนอนุมัติ Shop Drawing",
                    Presenter = "BIM Coordinator",
                    DurationMinutes = 8
                },
                new MeetingAgendaItem
                {
                    Order = 7,
                    Topic = "เรื่องอื่นๆ / สรุปมติและนัดประชุมครั้งถัดไป",
                    Details = "สรุปมติที่ประชุม Action Items และกำหนดการประชุมครั้งถัดไป",
                    Presenter = "Project Manager",
                    DurationMinutes = 2
                }
            };
        }

        internal static string ResolveLiveStatsKind(MeetingAgendaItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(item.LiveStatsKind))
            {
                return item.LiveStatsKind.Trim();
            }

            var topic = (item.Topic ?? string.Empty).Trim();
            if (topic.IndexOf("สรุปสถานะ Clash", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Clash";
            }

            if (topic.IndexOf("สรุปสถานะ Issue Log", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Issue";
            }

            if (topic.IndexOf("เกินกำหนด", StringComparison.OrdinalIgnoreCase) >= 0
                || topic.IndexOf("Issue ค้าง", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Action";
            }

            return string.Empty;
        }

        internal static IList<RoleDirectoryEntry> ResolveEffectiveRoles(MeetingPackProfile profile)
        {
            if (profile != null && profile.HasCustomRolesDirectory)
            {
                return profile.RolesDirectory ?? new List<RoleDirectoryEntry>();
            }

            return CreateDefaultRolesDirectory();
        }
    }
}
