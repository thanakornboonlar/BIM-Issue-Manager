using System;
using System.Collections.Generic;
using BIMIssueManager.AddIn.Infrastructure.Excel;

namespace BIMIssueManager.AddIn.Domain
{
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

        public List<MeetingBuildingSource> Buildings { get; set; } = new List<MeetingBuildingSource>();
        public List<MeetingAgendaItem> AgendaItems { get; set; } = new List<MeetingAgendaItem>();
        public List<MeetingAttendee> Attendees { get; set; } = new List<MeetingAttendee>();
        public bool HasCustomRolesDirectory { get; set; }
        public List<RoleDirectoryEntry> RolesDirectory { get; set; } = new List<RoleDirectoryEntry>();
    }

    public sealed class RoleDirectoryEntry
    {
        public RoleDirectoryEntry()
        {
        }

        public RoleDirectoryEntry(string groupTitle, string roleName, string departmentName, bool? isCore = null)
        {
            GroupTitle = groupTitle ?? string.Empty;
            RoleName = roleName ?? string.Empty;
            DepartmentName = departmentName ?? string.Empty;
            IsCore = isCore ?? GroupTitle.TrimStart().StartsWith("1.", StringComparison.Ordinal);
        }

        public string GroupTitle { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public bool IsCore { get; set; } = true;

        public RoleDirectoryEntry Clone()
        {
            return new RoleDirectoryEntry(GroupTitle, RoleName, DepartmentName, IsCore);
        }
    }

    internal static class MeetingStandardDirectory
    {
        internal static readonly RoleDirectoryEntry[] CoreRoles =
        {
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "BIM Coordinator", "ทีมบริหารงาน BIM Central"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "BIM Manager", "ทีมบริหารงาน BIM Central"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Structural Engineer", "ฝ่ายออกแบบโครงสร้าง (ST)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "MEP Coordinator", "ฝ่ายระบบประกอบอาคาร (MEP)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Mechanical Engineer", "ฝ่ายเครื่องกลและปรับอากาศ (ME)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Electrical Engineer", "ฝ่ายไฟฟ้า (EE)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Plumbing / Sanitary Engineer", "ฝ่ายสุขาภิบาลและประปา (PL)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Fire Protection Engineer", "ฝ่ายระบบป้องกันอัคคีภัย (FP)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Senior Architect", "ฝ่ายสถาปัตยกรรม (AR)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Design Manager / Lead Designer", "ทีมบริหารงานออกแบบ"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Project Engineer", "ฝ่ายคุมงานก่อสร้าง (Site Team)"),
            new RoleDirectoryEntry("1. ตำแหน่งหลักในการประสานงาน", "Construction Manager / Main Contractor Coordinator", "ผู้รับเหมาหลัก / ทีมก่อสร้าง (GC)")
        };

        internal static readonly RoleDirectoryEntry[] SpecialistRoles =
        {
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Project Director", "ทีมบริหารโครงการ (PD)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Project Manager", "ทีมบริหารโครงการ (PM)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Client / Owner Representative", "เจ้าของโครงการ / ผู้แทนเจ้าของงาน"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Civil / Infrastructure Engineer", "ฝ่ายวิศวกรรมโยธาและสาธารณูปโภค (CV)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "ELV / ICT Engineer", "ฝ่ายระบบสื่อสารและแรงดันต่ำ (ELV/ICT)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Facade Engineer", "ผู้เชี่ยวชาญงานเปลือกอาคาร (Facade)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Vertical Transportation / Lift Engineer", "ผู้เชี่ยวชาญระบบลิฟต์และบันไดเลื่อน"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Interior Designer", "ฝ่ายออกแบบตกแต่งภายใน (ID)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "Landscape Architect", "ฝ่ายภูมิสถาปัตยกรรม (LA)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "QS / Cost Control Engineer", "ฝ่ายประมาณราคาและควบคุมต้นทุน (QS)"),
            new RoleDirectoryEntry("2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", "QA/QC Engineer", "ฝ่ายควบคุมและประกันคุณภาพ (QA/QC)")
        };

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

        internal static List<RoleDirectoryEntry> CreateDefaultRolesDirectory()
        {
            var result = new List<RoleDirectoryEntry>(CoreRoles.Length + SpecialistRoles.Length);
            foreach (var r in CoreRoles)
            {
                result.Add(new RoleDirectoryEntry(r.GroupTitle, r.RoleName, r.DepartmentName, true));
            }
            foreach (var r in SpecialistRoles)
            {
                result.Add(new RoleDirectoryEntry(r.GroupTitle, r.RoleName, r.DepartmentName, false));
            }
            return result;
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
