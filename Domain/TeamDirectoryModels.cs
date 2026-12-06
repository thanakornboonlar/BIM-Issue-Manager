using System;
using System.Collections.Generic;
using System.Linq;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class RoleDirectoryEntry
    {
        public RoleDirectoryEntry()
        {
        }

        public RoleDirectoryEntry(
            string groupTitle,
            string roleName,
            string departmentName,
            bool? isCore = null,
            string disciplineCode = null)
        {
            GroupTitle = groupTitle ?? string.Empty;
            RoleName = roleName ?? string.Empty;
            DepartmentName = departmentName ?? string.Empty;
            IsCore = isCore ?? GroupTitle.TrimStart().StartsWith("1.", StringComparison.Ordinal);
            DisciplineCode = string.IsNullOrWhiteSpace(disciplineCode)
                ? MeetingStandardDirectory.InferDisciplineCode(RoleName, DepartmentName)
                : disciplineCode.Trim().ToUpperInvariant();
        }

        public string GroupTitle { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public string DisciplineCode { get; set; } = string.Empty;
        public bool IsCore { get; set; } = true;

        public RoleDirectoryEntry Clone()
        {
            return new RoleDirectoryEntry(GroupTitle, RoleName, DepartmentName, IsCore, DisciplineCode);
        }
    }

    public sealed class TeamMemberEntry
    {
        public string Id { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string DisciplineCode { get; set; } = string.Empty;
        public string WindowsUser { get; set; } = string.Empty;
        public string RegisteredVia { get; set; } = "Navisworks";
        public bool IsAdmin { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public TeamMemberEntry Clone()
        {
            return new TeamMemberEntry
            {
                Id = Id ?? string.Empty,
                DisplayName = DisplayName ?? string.Empty,
                Email = Email ?? string.Empty,
                Role = Role ?? string.Empty,
                Department = Department ?? string.Empty,
                DisciplineCode = DisciplineCode ?? string.Empty,
                WindowsUser = WindowsUser ?? string.Empty,
                RegisteredVia = string.IsNullOrWhiteSpace(RegisteredVia) ? "Navisworks" : RegisteredVia,
                IsAdmin = IsAdmin,
                UpdatedAtUtc = UpdatedAtUtc == default ? DateTime.UtcNow : UpdatedAtUtc
            };
        }
    }

    public sealed class ClashAutoAssignRule
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public bool IsActive { get; set; } = true;
        public string Pattern { get; set; } = string.Empty;
        public string Assignee { get; set; } = string.Empty;
        public IssuePriority? DefaultPriority { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public ClashAutoAssignRule Clone()
        {
            return new ClashAutoAssignRule
            {
                Id = string.IsNullOrWhiteSpace(Id) ? Guid.NewGuid().ToString("N") : Id,
                IsActive = IsActive,
                Pattern = Pattern ?? string.Empty,
                Assignee = Assignee ?? string.Empty,
                DefaultPriority = DefaultPriority,
                UpdatedAtUtc = UpdatedAtUtc == default ? DateTime.UtcNow : UpdatedAtUtc
            };
        }
    }

    internal static class ClashAutoAssignMatcher
    {
        public static ClashAutoAssignRule Match(string clashTestName, IEnumerable<ClashAutoAssignRule> rules)
        {
            if (string.IsNullOrWhiteSpace(clashTestName) || rules == null)
            {
                return null;
            }

            foreach (var rule in rules)
            {
                if (rule == null || !rule.IsActive || string.IsNullOrWhiteSpace(rule.Pattern))
                {
                    continue;
                }

                var keywords = rule.Pattern.Split(new[] { '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < keywords.Length; i++)
                {
                    var kw = keywords[i].Trim();
                    if (kw.Length > 0 && clashTestName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return rule;
                    }
                }
            }

            return null;
        }
    }

    public sealed class TeamDirectoryDocument
    {
        public long Revision { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string UpdatedBy { get; set; } = string.Empty;
        public bool HasCustomRolePresets { get; set; }
        internal bool CloudSchemaReady { get; set; }
        public List<TeamMemberEntry> Members { get; set; } = new List<TeamMemberEntry>();
        public List<RoleDirectoryEntry> RolePresets { get; set; } = new List<RoleDirectoryEntry>();
        public List<ClashAutoAssignRule> AutoAssignRules { get; set; } = new List<ClashAutoAssignRule>();

        public TeamDirectoryDocument Clone()
        {
            return new TeamDirectoryDocument
            {
                Revision = Revision,
                UpdatedAtUtc = UpdatedAtUtc,
                UpdatedBy = UpdatedBy ?? string.Empty,
                HasCustomRolePresets = HasCustomRolePresets,
                CloudSchemaReady = CloudSchemaReady,
                Members = (Members ?? new List<TeamMemberEntry>())
                    .Where(m => m != null)
                    .Select(m => m.Clone())
                    .ToList(),
                RolePresets = (RolePresets ?? new List<RoleDirectoryEntry>())
                    .Where(r => r != null)
                    .Select(r => r.Clone())
                    .ToList(),
                AutoAssignRules = (AutoAssignRules ?? new List<ClashAutoAssignRule>())
                    .Where(r => r != null)
                    .Select(r => r.Clone())
                    .ToList()
            };
        }
    }

    internal static partial class MeetingStandardDirectory
    {
        internal const string CoreGroupTitle = "1. ตำแหน่งหลักในการประสานงาน";
        internal const string SpecialistGroupTitle = "2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ";

        internal static readonly RoleDirectoryEntry[] CoreRoles =
        {
            new RoleDirectoryEntry(CoreGroupTitle, "BIM Coordinator", "ทีมบริหารงาน BIM Central", true, "BIM"),
            new RoleDirectoryEntry(CoreGroupTitle, "BIM Manager", "ทีมบริหารงาน BIM Central", true, "BIM"),
            new RoleDirectoryEntry(CoreGroupTitle, "BIM Modeler", "ทีมบริหารงาน BIM Central", true, "BIM"),
            new RoleDirectoryEntry(CoreGroupTitle, "Structural Engineer", "ฝ่ายออกแบบโครงสร้าง (ST)", true, "ST"),
            new RoleDirectoryEntry(CoreGroupTitle, "MEP Coordinator", "ฝ่ายระบบประกอบอาคาร (MEP)", true, "MEP"),
            new RoleDirectoryEntry(CoreGroupTitle, "Mechanical Engineer", "ฝ่ายเครื่องกลและปรับอากาศ (ME)", true, "ME"),
            new RoleDirectoryEntry(CoreGroupTitle, "Electrical Engineer", "ฝ่ายไฟฟ้า (EE)", true, "EE"),
            new RoleDirectoryEntry(CoreGroupTitle, "Plumbing / Sanitary Engineer", "ฝ่ายสุขาภิบาลและประปา (PL)", true, "PL"),
            new RoleDirectoryEntry(CoreGroupTitle, "Fire Protection Engineer", "ฝ่ายระบบป้องกันอัคคีภัย (FP)", true, "FP"),
            new RoleDirectoryEntry(CoreGroupTitle, "Senior Architect", "ฝ่ายสถาปัตยกรรม (AR)", true, "AR"),
            new RoleDirectoryEntry(CoreGroupTitle, "Design Manager / Lead Designer", "ทีมบริหารงานออกแบบ", true, "DM"),
            new RoleDirectoryEntry(CoreGroupTitle, "Project Engineer", "ฝ่ายคุมงานก่อสร้าง (Site Team)", true, "SITE"),
            new RoleDirectoryEntry(CoreGroupTitle, "Construction Manager / Main Contractor Coordinator", "ผู้รับเหมาหลัก / ทีมก่อสร้าง (GC)", true, "GC")
        };

        internal static readonly RoleDirectoryEntry[] SpecialistRoles =
        {
            new RoleDirectoryEntry(SpecialistGroupTitle, "Project Director", "ทีมบริหารโครงการ (PD)", false, "PD"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Project Manager", "ทีมบริหารโครงการ (PM)", false, "PM"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Client / Owner Representative", "เจ้าของโครงการ / ผู้แทนเจ้าของงาน", false, "CLIENT"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Civil / Infrastructure Engineer", "ฝ่ายวิศวกรรมโยธาและสาธารณูปโภค (CV)", false, "CV"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "ELV / ICT Engineer", "ฝ่ายระบบสื่อสารและแรงดันต่ำ (ELV/ICT)", false, "ELV/ICT"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Facade Engineer", "ผู้เชี่ยวชาญงานเปลือกอาคาร (Facade)", false, "FAC"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Vertical Transportation / Lift Engineer", "ผู้เชี่ยวชาญระบบลิฟต์และบันไดเลื่อน", false, "VT"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Interior Designer", "ฝ่ายออกแบบตกแต่งภายใน (ID)", false, "ID"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "Landscape Architect", "ฝ่ายภูมิสถาปัตยกรรม (LA)", false, "LA"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "QS / Cost Control Engineer", "ฝ่ายประมาณราคาและควบคุมต้นทุน (QS)", false, "QS"),
            new RoleDirectoryEntry(SpecialistGroupTitle, "QA/QC Engineer", "ฝ่ายควบคุมและประกันคุณภาพ (QA/QC)", false, "QA/QC")
        };

        private static readonly IReadOnlyDictionary<string, string> RoleAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["BIM Modelor"] = "BIM Modeler"
            };

        internal static List<RoleDirectoryEntry> CreateDefaultRolesDirectory()
        {
            var result = new List<RoleDirectoryEntry>(CoreRoles.Length + SpecialistRoles.Length);
            foreach (var r in CoreRoles)
            {
                result.Add(r.Clone());
            }

            foreach (var r in SpecialistRoles)
            {
                result.Add(r.Clone());
            }

            return result;
        }

        internal static bool TryFindPresetByRole(
            string roleInput,
            IEnumerable<RoleDirectoryEntry> presets,
            out RoleDirectoryEntry matched)
        {
            matched = null;
            if (string.IsNullOrWhiteSpace(roleInput))
            {
                return false;
            }

            var candidate = roleInput.Trim();
            if (RoleAliases.TryGetValue(candidate, out var canonicalAlias))
            {
                candidate = canonicalAlias;
            }

            var source = (presets ?? Enumerable.Empty<RoleDirectoryEntry>()).ToList();
            if (source.Count == 0)
            {
                source = CreateDefaultRolesDirectory();
            }

            matched = source.FirstOrDefault(r =>
                r != null && string.Equals((r.RoleName ?? string.Empty).Trim(), candidate, StringComparison.OrdinalIgnoreCase));
            return matched != null;
        }

        internal static string InferDisciplineCode(string roleName, string departmentName)
        {
            var dept = (departmentName ?? string.Empty).Trim();
            var openIdx = dept.LastIndexOf('(');
            var closeIdx = dept.LastIndexOf(')');
            if (openIdx >= 0 && closeIdx > openIdx + 1)
            {
                var paren = dept.Substring(openIdx + 1, closeIdx - openIdx - 1).Trim();
                if (string.Equals(paren, "Site Team", StringComparison.OrdinalIgnoreCase))
                {
                    return "SITE";
                }

                if (string.Equals(paren, "Facade", StringComparison.OrdinalIgnoreCase))
                {
                    return "FAC";
                }

                if (paren.Length > 0 && paren.Length <= 10)
                {
                    return paren.ToUpperInvariant();
                }
            }

            var role = (roleName ?? string.Empty).Trim();
            if (role.IndexOf("BIM", StringComparison.OrdinalIgnoreCase) >= 0) return "BIM";
            if (role.IndexOf("Design Manager", StringComparison.OrdinalIgnoreCase) >= 0) return "DM";
            if (role.IndexOf("Owner", StringComparison.OrdinalIgnoreCase) >= 0
                || role.IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0) return "CLIENT";
            if (role.IndexOf("Lift", StringComparison.OrdinalIgnoreCase) >= 0
                || role.IndexOf("Vertical Transportation", StringComparison.OrdinalIgnoreCase) >= 0) return "VT";

            return "GEN";
        }
    }
}
