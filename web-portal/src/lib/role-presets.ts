import type { CloudDirectoryMember, CloudRolePreset } from "./cloud-team-directory";

export const CORE_ROLE_GROUP_TITLE = "1. ตำแหน่งหลักในการประสานงาน";
export const SPECIALIST_ROLE_GROUP_TITLE = "2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ";

/**
 * Standard BIM coordination role presets synchronized with Desktop
 * `MeetingStandardDirectory.CoreRoles` and `SpecialistRoles` (with `SN` for Sanitary).
 */
export const STANDARD_ROLE_PRESETS: readonly CloudRolePreset[] = [
  { group: CORE_ROLE_GROUP_TITLE, role: "BIM Coordinator", department: "ทีมบริหารงาน BIM Central", code: "BIM", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "BIM Manager", department: "ทีมบริหารงาน BIM Central", code: "BIM", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "BIM Modeler", department: "ทีมบริหารงาน BIM Central", code: "BIM", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Structural Engineer", department: "ฝ่ายออกแบบโครงสร้าง (ST)", code: "ST", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "MEP Coordinator", department: "ฝ่ายระบบประกอบอาคาร (MEP)", code: "MEP", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Mechanical Engineer", department: "ฝ่ายเครื่องกลและปรับอากาศ (ME)", code: "ME", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Electrical Engineer", department: "ฝ่ายไฟฟ้า (EE)", code: "EE", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Plumbing / Sanitary Engineer", department: "ฝ่ายสุขาภิบาลและประปา (SN)", code: "SN", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Fire Protection Engineer", department: "ฝ่ายระบบป้องกันอัคคีภัย (FP)", code: "FP", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Senior Architect", department: "ฝ่ายสถาปัตยกรรม (AR)", code: "AR", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Design Manager / Lead Designer", department: "ทีมบริหารงานออกแบบ", code: "DM", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Project Engineer", department: "ฝ่ายคุมงานก่อสร้าง (Site Team)", code: "SITE", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Site Engineer", department: "ฝ่ายคุมงานก่อสร้าง (Site Team)", code: "SITE", isCore: true },
  { group: CORE_ROLE_GROUP_TITLE, role: "Construction Manager / Main Contractor Coordinator", department: "ผู้รับเหมาหลัก / ทีมก่อสร้าง (GC)", code: "GC", isCore: true },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Project Director", department: "ทีมบริหารโครงการ (PD)", code: "PD", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Project Manager", department: "ทีมบริหารโครงการ (PM)", code: "PM", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Client / Owner Representative", department: "เจ้าของโครงการ / ผู้แทนเจ้าของงาน", code: "CLIENT", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Civil / Infrastructure Engineer", department: "ฝ่ายวิศวกรรมโยธาและสาธารณูปโภค (CV)", code: "CV", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "ELV / ICT Engineer", department: "ฝ่ายระบบสื่อสารและแรงดันต่ำ (ELV/ICT)", code: "ELV/ICT", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Facade Engineer", department: "ผู้เชี่ยวชาญงานเปลือกอาคาร (Facade)", code: "FAC", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Vertical Transportation / Lift Engineer", department: "ผู้เชี่ยวชาญระบบลิฟต์และบันไดเลื่อน", code: "VT", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Interior Designer", department: "ฝ่ายออกแบบตกแต่งภายใน (ID)", code: "ID", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "Landscape Architect", department: "ฝ่ายภูมิสถาปัตยกรรม (LA)", code: "LA", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "QS / Cost Control Engineer", department: "ฝ่ายประมาณราคาและควบคุมต้นทุน (QS)", code: "QS", isCore: false },
  { group: SPECIALIST_ROLE_GROUP_TITLE, role: "QA/QC Engineer", department: "ฝ่ายควบคุมและประกันคุณภาพ (QA/QC)", code: "QA/QC", isCore: false },
];

export const STANDARD_DISCIPLINE_CODE_OPTIONS: readonly string[] = [
  "BIM", "ST", "MEP", "ME", "EE", "SN", "FP", "HVAC", "AR",
  "SITE", "DM", "GC", "PD", "PM", "CLIENT", "CV", "ELV/ICT",
  "FAC", "VT", "ID", "LA", "QS", "QA/QC", "PROC",
];

const ROLE_ALIASES: Readonly<Record<string, string>> = {
  "bim modelor": "BIM Modeler",
  "architect": "Senior Architect",
  "qa/qc": "QA/QC Engineer",
};

export function mergeRolePresets(projectPresets?: readonly CloudRolePreset[]): CloudRolePreset[] {
  const stdByKey = new Map<string, CloudRolePreset>();
  for (const preset of STANDARD_ROLE_PRESETS) {
    stdByKey.set(preset.role.trim().toLowerCase(), preset);
  }

  const seen = new Set<string>();
  const customFirst: CloudRolePreset[] = [];
  const overriddenStd = new Map<string, CloudRolePreset>();

  for (const entry of projectPresets ?? []) {
    const role = (entry?.role ?? "").trim();
    if (!role) continue;
    const key = role.toLowerCase();
    const cleaned: CloudRolePreset = {
      group: (entry.group ?? "").trim() || SPECIALIST_ROLE_GROUP_TITLE,
      role,
      department: (entry.department ?? "").trim(),
      code: (entry.code ?? "").trim().toUpperCase(),
      isCore: Boolean(entry.isCore),
    };
    if (stdByKey.has(key)) {
      if (!overriddenStd.has(key)) {
        const base = stdByKey.get(key)!;
        overriddenStd.set(key, {
          group: cleaned.group || base.group,
          role: base.role,
          department: cleaned.department || base.department,
          code: cleaned.code || base.code,
          isCore: base.isCore,
        });
      }
    } else if (!seen.has(key)) {
      seen.add(key);
      customFirst.push(cleaned);
    }
  }

  const standardOrdered: CloudRolePreset[] = STANDARD_ROLE_PRESETS.map((std) => {
    const key = std.role.trim().toLowerCase();
    return overriddenStd.get(key) ?? std;
  });

  return [...customFirst, ...standardOrdered];
}

export function findRolePreset(
  roleName: string,
  presets: readonly CloudRolePreset[] = STANDARD_ROLE_PRESETS
): CloudRolePreset | null {
  const clean = (roleName || "").trim();
  if (!clean) return null;
  const lower = clean.toLowerCase();
  const canonical = ROLE_ALIASES[lower]?.toLowerCase() ?? lower;
  for (const preset of presets) {
    if ((preset.role || "").trim().toLowerCase() === canonical) {
      return preset;
    }
  }
  return null;
}

export function inferDisciplineCodeFromRole(roleName: string, departmentName: string): string {
  const dept = (departmentName || "").trim();
  const openIdx = dept.lastIndexOf("(");
  const closeIdx = dept.lastIndexOf(")");
  if (openIdx >= 0 && closeIdx > openIdx + 1) {
    const paren = dept.slice(openIdx + 1, closeIdx).trim();
    if (/^site team$/i.test(paren)) return "SITE";
    if (/^facade$/i.test(paren)) return "FAC";
    if (/^pl$/i.test(paren)) return "SN";
    if (paren.length > 0 && paren.length <= 12) {
      return paren.toUpperCase();
    }
  }

  const combined = `${roleName || ""} ${dept}`.toLowerCase();
  if (!combined.trim()) return "";
  if (combined.includes("bim")) return "BIM";
  if (combined.includes("design manager")) return "DM";
  if (combined.includes("owner") || combined.includes("client")) return "CLIENT";
  if (combined.includes("lift") || combined.includes("vertical transportation")) return "VT";
  if (combined.includes("mechanical") || combined.includes("hvac") || combined.includes("เครื่องกล")) return "ME";
  if (combined.includes("electrical") || combined.includes("ไฟฟ้า")) return "EE";
  if (combined.includes("sanitary") || combined.includes("plumbing") || combined.includes("สุขาภิบาล")) return "SN";
  if (combined.includes("fire") || combined.includes("อัคคีภัย")) return "FP";
  if (combined.includes("structural") || combined.includes("โครงสร้าง")) return "ST";
  if (combined.includes("architect") || combined.includes("สถาปัตย")) return "AR";
  if (combined.includes("site")) return "SITE";
  if (combined.includes("process") || combined.includes("กระบวนการ")) return "PROC";
  return "";
}

function appendUniqueStrings(target: string[], seen: Set<string>, items?: Iterable<string | null | undefined>) {
  if (!items) return;
  for (const raw of items) {
    const clean = (raw ?? "").trim();
    if (!clean) continue;
    const key = clean.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    target.push(clean);
  }
}

export function collectRoleOptions(
  dbMembers?: readonly Pick<CloudDirectoryMember, "directoryRole">[],
  projectPresets?: readonly CloudRolePreset[]
): string[] {
  const out: string[] = [];
  const seen = new Set<string>();
  appendUniqueStrings(out, seen, (projectPresets ?? []).map((p) => p.role));
  appendUniqueStrings(out, seen, (dbMembers ?? []).map((m) => m.directoryRole));
  appendUniqueStrings(out, seen, STANDARD_ROLE_PRESETS.map((p) => p.role));
  return out;
}

export function collectDepartmentOptions(
  dbMembers?: readonly Pick<CloudDirectoryMember, "department">[],
  projectPresets?: readonly CloudRolePreset[],
  extraDbDepartments?: readonly string[]
): string[] {
  const out: string[] = [];
  const seen = new Set<string>();
  // 1. Project DB members & project presets first
  appendUniqueStrings(out, seen, (dbMembers ?? []).map((m) => m.department));
  appendUniqueStrings(out, seen, (projectPresets ?? []).map((p) => p.department));
  // 2. Cross-project departments accessible to this user
  appendUniqueStrings(out, seen, extraDbDepartments);
  // 3. Standard BIM departments fallback
  appendUniqueStrings(out, seen, STANDARD_ROLE_PRESETS.map((p) => p.department));
  return out;
}

export function collectDisciplineCodeOptions(
  dbMembers?: readonly Pick<CloudDirectoryMember, "disciplineCode">[],
  projectPresets?: readonly CloudRolePreset[]
): string[] {
  const out: string[] = [];
  const seen = new Set<string>();
  appendUniqueStrings(out, seen, (dbMembers ?? []).map((m) => (m.disciplineCode || "").toUpperCase()));
  appendUniqueStrings(out, seen, (projectPresets ?? []).map((p) => (p.code || "").toUpperCase()));
  appendUniqueStrings(out, seen, STANDARD_DISCIPLINE_CODE_OPTIONS);
  return out;
}

export function inferCodeForDepartment(
  department: string,
  dbMembers?: readonly Pick<CloudDirectoryMember, "department" | "disciplineCode">[],
  presets?: readonly CloudRolePreset[]
): string {
  const cleanDept = (department || "").trim().toLowerCase();
  if (!cleanDept) return "";
  for (const m of dbMembers ?? []) {
    if ((m.department || "").trim().toLowerCase() === cleanDept && (m.disciplineCode || "").trim()) {
      return m.disciplineCode.trim().toUpperCase();
    }
  }
  for (const p of presets ?? STANDARD_ROLE_PRESETS) {
    if ((p.department || "").trim().toLowerCase() === cleanDept && (p.code || "").trim()) {
      return p.code.trim().toUpperCase();
    }
  }
  return inferDisciplineCodeFromRole("", department);
}

export function appendCustomRolePreset(
  existing: readonly CloudRolePreset[] | undefined,
  entry: { role: string; department?: string; code?: string }
): CloudRolePreset[] {
  const role = (entry.role || "").trim().slice(0, 180);
  if (!role) return [...(existing ?? [])];
  const department = (entry.department || "").trim().slice(0, 180);
  const code = (entry.code || inferDisciplineCodeFromRole(role, department)).trim().toUpperCase().slice(0, 32);
  const nextPreset: CloudRolePreset = {
    group: SPECIALIST_ROLE_GROUP_TITLE,
    role,
    department,
    code,
    isCore: false,
  };
  const out: CloudRolePreset[] = [];
  let replaced = false;
  const key = role.toLowerCase();
  for (const item of existing ?? []) {
    if ((item.role || "").trim().toLowerCase() === key) {
      if (!replaced) {
        out.push({
          ...item,
          department: department || item.department,
          code: code || item.code,
        });
        replaced = true;
      }
    } else {
      out.push(item);
    }
  }
  if (!replaced) {
    out.unshift(nextPreset);
  }
  return out;
}
