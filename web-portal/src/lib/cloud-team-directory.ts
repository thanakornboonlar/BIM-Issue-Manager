import type { SupabaseClient } from "@supabase/supabase-js";
import { isBuiltInSuperAdminEmail, normalizeEmail } from "./auth-rbac";
import { normalizeClashAutoAssignRules } from "./clash-dedup";
import type { ClashAutoAssignRuleModel } from "./types";

export interface CloudRolePreset {
  group: string; role: string; department: string; code: string; isCore: boolean;
}

export interface CloudDirectoryMember {
  id: string; email: string; displayName: string; role: string; directoryRole: string;
  department: string; disciplineCode: string; isAdmin: boolean; updatedAtUtc: string;
}

export interface CloudTeamDirectory {
  members: CloudDirectoryMember[];
  rolePresets: CloudRolePreset[];
  autoAssignRules: ClashAutoAssignRuleModel[];
  hasCustomRolePresets: boolean;
  schemaReady: boolean;
  canEdit: boolean;
  knownDepartments?: string[];
}

type MemberPatch = Pick<CloudDirectoryMember, "email"> & Partial<Pick<CloudDirectoryMember, "displayName" | "directoryRole" | "department" | "disciplineCode">>;
type DirectoryPatch = { members: MemberPatch[]; rolePresets?: CloudRolePreset[]; autoAssignRules?: ClashAutoAssignRuleModel[] };

export function isMissingTeamDirectorySchema(error: { code?: string; message?: string } | null | undefined): boolean {
  return Boolean(error && (["42703", "42883", "PGRST202", "PGRST204"].includes(error.code ?? "") ||
    /column .* does not exist|could not find .* in the schema cache/i.test(error.message ?? "")));
}

function rolePresets(value: unknown): CloudRolePreset[] {
  if (!Array.isArray(value)) return [];
  return value.slice(0, 500).flatMap((entry) => {
    if (!entry || typeof entry !== "object" || typeof entry.role !== "string" || !entry.role.trim()) return [];
    const text = (field: unknown) => typeof field === "string" ? field.trim().slice(0, 180) : "";
    return [{ group: text(entry.group), role: text(entry.role), department: text(entry.department),
      code: text(entry.code).toUpperCase(), isCore: entry.isCore === true }];
  });
}

export function parseCloudDirectoryPatch(input: Record<string, unknown>): DirectoryPatch | null {
  if (input.members !== undefined && (!Array.isArray(input.members) || input.members.length > 3000)) return null;
  if (input.rolePresets !== undefined && (!Array.isArray(input.rolePresets) || input.rolePresets.length > 500)) return null;
  if (input.autoAssignRules !== undefined && (!Array.isArray(input.autoAssignRules) || input.autoAssignRules.length > 500)) return null;
  const members = new Map<string, MemberPatch>();
  for (const row of (input.members as Record<string, unknown>[] | undefined) ?? []) {
    if (!row || typeof row.email !== "string") return null;
    const email = normalizeEmail(row.email);
    if (!email || email.length > 254 || !email.includes("@")) return null;
    const metadata = { displayName: row.displayName, directoryRole: row.directoryRole,
      department: row.department, disciplineCode: row.disciplineCode };
    const patch: MemberPatch = { email };
    for (const [key, value] of Object.entries(metadata) as [keyof typeof metadata, unknown][]) {
      if (value === undefined) continue;
      if (typeof value !== "string" || value.length > (key === "disciplineCode" ? 32 : 180)) return null;
      patch[key] = key === "disciplineCode" ? value.trim().toUpperCase() : value.trim();
    }
    members.set(email, patch);
  }
  const presets = input.rolePresets === undefined ? undefined : rolePresets(input.rolePresets);
  const rules = input.autoAssignRules === undefined ? undefined : normalizeClashAutoAssignRules(input.autoAssignRules);
  if (presets && presets.length !== (input.rolePresets as unknown[]).length) return null;
  if (rules && rules.length !== (input.autoAssignRules as unknown[]).length) return null;
  return { members: [...members.values()], rolePresets: presets, autoAssignRules: rules };
}

export async function loadCloudTeamDirectory(svc: SupabaseClient, projectId: string, canEdit: boolean): Promise<CloudTeamDirectory | null> {
  const project = (fields: string) => svc.from("projects").select(fields).eq("id", projectId).maybeSingle();
  const members = async (fields: string) => {
    const pageSize = 500;
    const data: Record<string, unknown>[] = [];
    for (let start = 0; ; start += pageSize) {
      const page = await svc.from("project_members").select(fields).eq("project_id", projectId)
        .eq("is_suspended", false).order("id").range(start, start + pageSize - 1);
      if (page.error) return { data: [], error: page.error };
      const rows = (page.data ?? []) as unknown as Record<string, unknown>[];
      data.push(...rows);
      if (rows.length < pageSize) return { data, error: null };
    }
  };
  let [projectResult, memberResult, admins] = await Promise.all([
    project("id,role_presets_json,clash_auto_assign_rules_json"),
    members("id,email,role,display_name,created_at_utc,directory_role,department,discipline_code"),
    svc.from("app_admins").select("email"),
  ]);
  const schemaReady = !isMissingTeamDirectorySchema(projectResult.error) && !isMissingTeamDirectorySchema(memberResult.error);
  if (!schemaReady) [projectResult, memberResult] = await Promise.all([
    project("id"), members("id,email,role,display_name,created_at_utc"),
  ]);
  if (projectResult.error || memberResult.error || admins.error) throw new Error("Could not load the project team directory.");
  if (!projectResult.data) return null;
  const projectRow = projectResult.data as unknown as Record<string, unknown>;
  const superAdmins = new Set((admins.data ?? []).map((admin) => normalizeEmail(admin.email)));
  const seen = new Set<string>();
  const roster = memberResult.data.flatMap((row) => {
    const email = normalizeEmail(String(row.email ?? ""));
    if (!email || seen.has(email)) return [];
    seen.add(email);
    const role = String(row.role ?? "");
    return [{ id: String(row.id), email, displayName: String(row.display_name ?? "").trim() || email,
      role, directoryRole: String(row.directory_role ?? ""), department: String(row.department ?? ""),
      disciplineCode: String(row.discipline_code ?? ""), updatedAtUtc: String(row.created_at_utc ?? ""),
      isAdmin: role === "TeamAdmin" || superAdmins.has(email) || isBuiltInSuperAdminEmail(email) }];
  });
  roster.sort((a, b) => a.displayName.localeCompare(b.displayName) || a.email.localeCompare(b.email));
  const presets = rolePresets(projectRow.role_presets_json);
  return { members: roster, rolePresets: presets, hasCustomRolePresets: presets.length > 0,
    autoAssignRules: normalizeClashAutoAssignRules(projectRow.clash_auto_assign_rules_json), schemaReady, canEdit: schemaReady && canEdit };
}

export async function loadKnownDepartmentsForUser(
  svc: SupabaseClient,
  email: string,
  isSuperAdmin: boolean
): Promise<string[]> {
  try {
    let rawRows: Array<Record<string, unknown>> = [];
    if (isSuperAdmin) {
      const res = await svc
        .from("project_members")
        .select("department")
        .neq("department", "")
        .limit(500);
      if (res.error || !Array.isArray(res.data)) return [];
      rawRows = res.data as unknown as Array<Record<string, unknown>>;
    } else {
      const cleanEmail = normalizeEmail(email);
      if (!cleanEmail) return [];
      const membershipsRes = await svc
        .from("project_members")
        .select("project_id")
        .ilike("email", cleanEmail)
        .eq("is_suspended", false)
        .limit(200);
      if (membershipsRes.error || !Array.isArray(membershipsRes.data)) return [];
      const projectIds = Array.from(
        new Set(
          membershipsRes.data
            .map((r) => String((r as Record<string, unknown>).project_id ?? "").trim())
            .filter(Boolean)
        )
      );
      if (projectIds.length === 0) return [];
      const res = await svc
        .from("project_members")
        .select("department")
        .in("project_id", projectIds)
        .neq("department", "")
        .limit(500);
      if (res.error || !Array.isArray(res.data)) return [];
      rawRows = res.data as unknown as Array<Record<string, unknown>>;
    }

    const out: string[] = [];
    const seen = new Set<string>();
    for (const row of rawRows) {
      const dept = String(row.department ?? "").trim();
      if (!dept) continue;
      const key = dept.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      out.push(dept);
    }
    return out.sort((a, b) => a.localeCompare(b));
  } catch {
    return [];
  }
}

export async function updateCloudTeamDirectory(svc: SupabaseClient, projectId: string, patch: DirectoryPatch): Promise<"saved" | "missing" | "migration_required"> {
  const { data, error } = await svc.rpc("fn_update_cloud_team_directory", {
    p_project_id: projectId, p_members: patch.members, p_presets: patch.rolePresets ?? null, p_rules: patch.autoAssignRules ?? null,
  });
  if (isMissingTeamDirectorySchema(error)) return "migration_required";
  if (error) throw new Error("Could not update the project team directory.");
  return data === true ? "saved" : "missing";
}
