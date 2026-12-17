import { randomUUID } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import {
  inferEmailProviderHint,
  normalizeEmail,
  parseAccountSuspensionMetadata,
  parsePresenceMetadata,
  parseUserProfileMetadata,
  type ParsedAccountSuspensionMetadata,
  type ParsedPresenceMetadata,
  type ParsedUserProfileMetadata,
  type ProjectMemberRecord,
  type ProjectRole,
} from "./auth-rbac";
import { parseModelOriginOffset, DEFAULT_ORIGIN_OFFSET } from "./coord-3d";
import { mapWithConcurrency } from "./building-issue-cache";
import { isMissingModelOriginOffset, listCloudBuildingModels } from "./cloud-models-store";
import {
  createR2PresignedUrl,
  deleteR2Objects,
  listIssueMediaR2Keys,
  isR2Configured,
} from "./r2-storage";
import { isLocalDevFallbackAllowed } from "./server-auth";
import { createServiceSupabase } from "./supabase";
import type {
  BuildingIssueSummary,
  BuildingSetupState,
  BuildingWorkspace,
  CloudClashReportMeta,
  FederatedModelEntry,
  FloorModel,
  IfcBoundsMeters,
  IfcGridAxisLine,
  IfcStoreyInfo,
  OriginOffset,
  ProjectWorkspace,
  TeamMemberModel,
} from "./types";

export interface CloudWorkspaceStoreOptions {
  devDir?: string;
  forceLocal?: boolean;
  supabaseOverride?: ReturnType<typeof createServiceSupabase>;
  allowLocalFallbackOverride?: boolean;
}

interface LocalCloudWorkspaceState {
  projects: ProjectWorkspace[];
  projectMembers: ProjectMemberRecord[];
  packageKeys: Array<{ projectId: string; buildingId: string; storageKey: string }>;
}

export function resolveSupabase(options?: CloudWorkspaceStoreOptions) {
  if (options?.forceLocal) return null;
  if (options && "supabaseOverride" in options) {
    return options.supabaseOverride ?? null;
  }
  return createServiceSupabase();
}

export function canUseLocalDevStore(options?: CloudWorkspaceStoreOptions): boolean {
  if (options?.forceLocal) return true;
  if (typeof options?.allowLocalFallbackOverride === "boolean") {
    return options.allowLocalFallbackOverride;
  }
  return isLocalDevFallbackAllowed();
}

export function resolveWorkspaceStatePath(overrideDir?: string): string {
  const dir =
    overrideDir?.trim() ||
    process.env.CLOUD_SYNC_DEV_DIR?.trim() ||
    path.join(process.cwd(), ".cloud-sync-dev");
  return path.join(dir, "cloud-workspace-state.json");
}

export function readLocalWorkspaceState(overrideDir?: string): LocalCloudWorkspaceState {
  const filePath = resolveWorkspaceStatePath(overrideDir);
  if (!fs.existsSync(filePath)) {
    return { projects: [], projectMembers: [], packageKeys: [] };
  }
  try {
    const parsed = JSON.parse(
      fs.readFileSync(filePath, "utf8")
    ) as Partial<LocalCloudWorkspaceState>;
    return {
      projects: Array.isArray(parsed.projects) ? parsed.projects : [],
      projectMembers: Array.isArray(parsed.projectMembers) ? parsed.projectMembers : [],
      packageKeys: Array.isArray(parsed.packageKeys) ? parsed.packageKeys : [],
    };
  } catch {
    return { projects: [], projectMembers: [], packageKeys: [] };
  }
}

export function writeLocalWorkspaceStateAtomic(
  state: LocalCloudWorkspaceState,
  overrideDir?: string
): void {
  const filePath = resolveWorkspaceStatePath(overrideDir);
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const tmpPath = `${filePath}.tmp-${process.pid}-${Date.now()}`;
  fs.writeFileSync(tmpPath, JSON.stringify(state, null, 2), "utf8");
  fs.renameSync(tmpPath, filePath);
}

function parseJsonObject<T>(val: unknown, fallback: T): T {
  if (val && typeof val === "object" && !Array.isArray(val)) {
    return val as T;
  }
  if (typeof val === "string" && val.trim()) {
    try {
      const parsed = JSON.parse(val);
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        return parsed as T;
      }
    } catch {
      return fallback;
    }
  }
  return fallback;
}

function parseJsonArray<T>(val: unknown): T[] {
  if (Array.isArray(val)) return val as T[];
  if (typeof val === "string" && val.trim()) {
    try {
      const parsed = JSON.parse(val);
      if (Array.isArray(parsed)) return parsed as T[];
    } catch {
      return [];
    }
  }
  return [];
}

function normalizeIssueSummary(raw: unknown): BuildingIssueSummary | undefined {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return undefined;
  const s = raw as Record<string, unknown>;
  const totalIssues = Number(s.totalIssues);
  const openIssues = Number(s.openIssues);
  const closedIssues = Number(s.closedIssues);
  if (
    !Number.isFinite(totalIssues) ||
    totalIssues < 0 ||
    !Number.isFinite(openIssues) ||
    openIssues < 0 ||
    !Number.isFinite(closedIssues) ||
    closedIssues < 0
  ) {
    return undefined;
  }
  return {
    totalIssues,
    openIssues,
    closedIssues,
    ...(s.lastPackageId ? { lastPackageId: String(s.lastPackageId) } : {}),
    ...(s.lastSyncUtc ? { lastSyncUtc: String(s.lastSyncUtc) } : {}),
    ...(s.sourceModelName ? { sourceModelName: String(s.sourceModelName) } : {}),
    ...(s.sourceHostApp ? { sourceHostApp: String(s.sourceHostApp) } : {}),
  };
}

export function normalizeClashReportMeta(raw: unknown): CloudClashReportMeta | undefined {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return undefined;
  const r = raw as Record<string, unknown>;
  const id = String(r.id ?? "").trim();
  const fileName = String(r.fileName ?? "").trim();
  const storageKey = String(r.storageKey ?? "").trim();
  if (!id || !fileName || !storageKey) return undefined;
  return {
    id,
    fileName,
    storageKey,
    sizeBytes: Math.max(0, Number(r.sizeBytes ?? 0) || 0),
    mode: r.mode === "test_definitions" ? "test_definitions" : "clash_report",
    batchName: String(r.batchName ?? ""),
    testCount: Math.max(0, Number(r.testCount ?? 0) || 0),
    clashCount: Math.max(0, Number(r.clashCount ?? 0) || 0),
    groupCount: Math.max(0, Number(r.groupCount ?? 0) || 0),
    imageCount: Math.max(0, Number(r.imageCount ?? 0) || 0),
    uploadedAtUtc: String(r.uploadedAtUtc ?? ""),
    uploadedBy: String(r.uploadedBy ?? ""),
  };
}

export function normalizeSetupState(raw: unknown): BuildingSetupState {
  const obj = parseJsonObject<Partial<BuildingSetupState>>(raw, {});
  const issueSummary = normalizeIssueSummary(obj.issueSummary);
  const clashReport = normalizeClashReportMeta(obj.clashReport);
  return {
    coordinateMode:
      obj.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared",
    floorSourceMode: obj.floorSourceMode === "manual" ? "manual" : "auto_ifc",
    step1Confirmed: Boolean(obj.step1Confirmed),
    bimsyncSkipped: Boolean(obj.bimsyncSkipped),
    launched: Boolean(obj.launched),
    ...(obj.completedAtUtc ? { completedAtUtc: String(obj.completedAtUtc) } : {}),
    ...(issueSummary ? { issueSummary } : {}),
    ...(clashReport ? { clashReport } : {}),
  };
}

function normalizeOriginOffset(raw: unknown): OriginOffset {
  const obj = parseJsonObject<Partial<OriginOffset>>(raw, {});
  return {
    x: Number.isFinite(Number(obj.x)) ? Number(obj.x) : DEFAULT_ORIGIN_OFFSET.x,
    y: Number.isFinite(Number(obj.y)) ? Number(obj.y) : DEFAULT_ORIGIN_OFFSET.y,
    z: Number.isFinite(Number(obj.z)) ? Number(obj.z) : DEFAULT_ORIGIN_OFFSET.z,
    rotDeg: Number.isFinite(Number(obj.rotDeg))
      ? Number(obj.rotDeg)
      : DEFAULT_ORIGIN_OFFSET.rotDeg,
  };
}

function mapCloudModelToFederated(r: Record<string, unknown>, expiresInSeconds = 1800): FederatedModelEntry {
  const id = String(r.id ?? "");
  const storageKey = String(r.storage_key ?? "");
  const fileHash = String(r.file_hash ?? "");
  const downloadUrl =
    storageKey && isR2Configured()
      ? createR2PresignedUrl({
          method: "GET",
          key: storageKey,
          expiresInSeconds,
        }) ?? undefined
      : undefined;

  return {
    id: fileHash ? `mdl-${fileHash.slice(0, 10)}` : id,
    cloudId: id,
    name: String(r.file_name ?? ""),
    discipline: String(r.discipline ?? "FEDERATED"),
    versionTag: String(r.version_tag ?? "V1"),
    fileHash,
    sizeBytes: Number(r.size_bytes ?? 0),
    visible: true,
    elementCount: 0,
    sourceKind: r.source_kind === "bimfrag" ? "bimfrag" : "ifc",
    originOffset: parseModelOriginOffset(r.origin_offset_json),
    ...(downloadUrl ? { downloadUrl } : {}),
  };
}

function mapSupabaseBuildingRow(
  r: Record<string, unknown>,
  modelsByBuildingId: Map<string, FederatedModelEntry[]>,
  latestPkgByBuildingId?: Map<string, { packageId: string; issueCount: number }>
): BuildingWorkspace {
  const id = String(r.id ?? "");
  const rawBounds = parseJsonObject<IfcBoundsMeters | null>(r.ifc_bounds_json, null);
  const hasValidBounds =
    rawBounds != null &&
    Number.isFinite(Number(rawBounds.minX)) &&
    Number.isFinite(Number(rawBounds.maxX));
  const setupState = normalizeSetupState(r.setup_state_json);
  const latestPkg = latestPkgByBuildingId?.get(id);

  return {
    id,
    buildingCode: String(r.building_code ?? "BLD-A"),
    buildingName: String(r.building_name ?? "Main Building"),
    floors: [],
    rooms: [],
    issues: [],
    federatedModels: modelsByBuildingId.get(id) ?? [],
    ifcGridAxes: parseJsonArray<IfcGridAxisLine>(r.ifc_grid_axes_json),
    ifcStoreys: parseJsonArray<IfcStoreyInfo>(r.ifc_storeys_json),
    ...(hasValidBounds ? { ifcBoundsMeters: rawBounds } : {}),
    ifcMeshCount: Number(r.ifc_mesh_count ?? 0),
    ...(r.ifc_unit_label ? { ifcUnitLabel: String(r.ifc_unit_label) } : {}),
    setupState,
    originOffset: normalizeOriginOffset(r.origin_offset_json),
    uploadedPlanUrl: null,
    lastSync: null,
    isImportedCoordinateMode: false,
    issueSummary: setupState.issueSummary ?? null,
    latestCloudPackageId: latestPkg?.packageId ?? null,
    latestCloudPackageIssueCount: latestPkg?.issueCount ?? 0,
  };
}

export async function loadGuestProject(projectId: string, token: string): Promise<ProjectWorkspace | null> {
  if ((projectId && !/^[0-9a-f-]{36}$/i.test(projectId)) || !token || token.length > 256) return null;
  const svc = resolveSupabase();
  if (!svc) return null;

  let shareQuery = svc.from("project_share_links")
    .select("project_id,building_id,floor_id,passcode_hash,expires_at_utc")
    .eq("token", token).eq("is_active", true);
  if (projectId) shareQuery = shareQuery.eq("project_id", projectId);
  const { data: share, error: shareError } = await shareQuery.maybeSingle();
  if (shareError || !share || share.floor_id || share.passcode_hash) return null;
  const scopedProjectId = share.project_id;
  const secondsLeft = share.expires_at_utc
    ? Math.floor((Date.parse(share.expires_at_utc) - Date.now()) / 1000)
    : 1800;
  if (!Number.isFinite(secondsLeft) || secondsLeft < 1) return null;

  let buildings = svc.from("buildings").select(
    "id,building_code,building_name,setup_state_json,origin_offset_json,ifc_grid_axes_json,ifc_storeys_json,ifc_bounds_json,ifc_mesh_count,ifc_unit_label"
  ).eq("project_id", scopedProjectId);
  const fields = "id,building_id,file_name,discipline,source_kind,storage_key,file_hash,size_bytes,version_tag";
  const fetchModels = async () => {
    const query = <Columns extends string>(columns: Columns) => {
      const models = svc.from("cloud_building_models").select(columns)
        .eq("project_id", scopedProjectId).eq("is_active", true);
      return share.building_id ? models.eq("building_id", share.building_id) : models;
    };
    const result = await query(`${fields},origin_offset_json` as const);
    return isMissingModelOriginOffset(result.error) ? await query(fields) : result;
  };
  if (share.building_id) buildings = buildings.eq("id", share.building_id);

  const [project, buildingRows, modelRows] = await Promise.all([
    svc.from("projects").select("id,project_code,project_name,client,status,created_at_utc,updated_at_utc")
      .eq("id", scopedProjectId).maybeSingle(),
    buildings.order("sort_order"),
    fetchModels(),
  ]);
  if (project.error || !project.data || buildingRows.error || modelRows.error) return null;
  const permittedBuildingIds = new Set((buildingRows.data ?? []).map((row) => row.id));
  const byBuilding = new Map<string, FederatedModelEntry[]>();
  for (const row of modelRows.data ?? []) {
    if (!permittedBuildingIds.has(row.building_id)) continue;
    const entries = byBuilding.get(row.building_id) ?? [];
    entries.push(mapCloudModelToFederated(row, Math.min(secondsLeft, 1800)));
    byBuilding.set(row.building_id, entries);
  }
  const p = project.data;
  const status = p.status === "Planning" || p.status === "Completed" || p.status === "Archived" ? p.status : "Active";
  return {
    id: p.id,
    projectCode: p.project_code,
    projectName: p.project_name,
    client: p.client ?? "",
    status,
    buildings: (buildingRows.data ?? []).map((row) => mapSupabaseBuildingRow(row, byBuilding)),
    teamMembers: [],
    createdAtUtc: p.created_at_utc,
    updatedAtUtc: p.updated_at_utc,
  };
}

export async function listCloudWorkspace(
  params: {
    userId: string;
    email: string;
    isSuperAdmin: boolean;
    includeMemberProfiles?: boolean;
    projectId?: string;
  },
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  projects: ProjectWorkspace[];
  projectMembers: ProjectMemberRecord[];
}> {
  const cleanUserId = (params.userId || "").trim();
  const cleanEmail = normalizeEmail(params.email || "");
  const svc = resolveSupabase(options);

  if (svc) {
    let allowedProjectIds: string[] | null = null;

    if (!params.isSuperAdmin) {
      const matchedIds = new Set<string>();
      if (cleanUserId) {
        let byUid = await svc
          .from("project_members")
          .select("project_id, is_suspended")
          .eq("user_id", cleanUserId);
        if (byUid.error && /is_suspended|42703|does not exist/i.test(byUid.error.message || "")) {
          const legacyUid = await svc
            .from("project_members")
            .select("project_id")
            .eq("user_id", cleanUserId);
          byUid = legacyUid as typeof byUid;
        }
        if (byUid.error) {
          return {
            ok: false,
            mode: "supabase",
            status: 502,
            error: `Failed to read memberships: ${byUid.error.message}`,
            projects: [],
            projectMembers: [],
          };
        }
        for (const r of (byUid.data ?? []) as Array<{ project_id?: string; is_suspended?: boolean | null }>) {
          if (r.project_id && !r.is_suspended) matchedIds.add(String(r.project_id));
        }
      }
      if (cleanEmail) {
        let byEmail = await svc
          .from("project_members")
          .select("project_id, is_suspended")
          .ilike("email", cleanEmail);
        if (byEmail.error && /is_suspended|42703|does not exist/i.test(byEmail.error.message || "")) {
          const legacyEm = await svc
            .from("project_members")
            .select("project_id")
            .ilike("email", cleanEmail);
          byEmail = legacyEm as typeof byEmail;
        }
        if (byEmail.error) {
          return {
            ok: false,
            mode: "supabase",
            status: 502,
            error: `Failed to read memberships by email: ${byEmail.error.message}`,
            projects: [],
            projectMembers: [],
          };
        }
        for (const r of (byEmail.data ?? []) as Array<{ project_id?: string; is_suspended?: boolean | null }>) {
          if (r.project_id && !r.is_suspended) matchedIds.add(String(r.project_id));
        }
      }

      allowedProjectIds = Array.from(matchedIds);
      if (allowedProjectIds.length === 0) {
        return { ok: true, mode: "supabase", projects: [], projectMembers: [] };
      }
    }

    let projQuery = svc
      .from("projects")
      .select(
        "id,project_code,project_name,client,status,team_members_json,created_at_utc,updated_at_utc"
      )
      .order("created_at_utc", { ascending: false });

    if (allowedProjectIds) {
      projQuery = projQuery.in("id", allowedProjectIds);
    }
    if (params.projectId) {
      projQuery = projQuery.eq("id", params.projectId);
    }

    const { data: projRows, error: projErr } = await projQuery;
    if (projErr) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to list projects: ${projErr.message}`,
        projects: [],
        projectMembers: [],
      };
    }

    const projectIds = (projRows ?? []).map((p) => String(p.id));
    if (projectIds.length === 0) {
      return { ok: true, mode: "supabase", projects: [], projectMembers: [] };
    }

    const fetchMembersForProjects = async () => {
      const fields = "id,project_id,user_id,email,role,created_at_utc,is_suspended,suspended_at_utc,suspended_reason,suspended_by,last_seen_at_utc,last_seen_client";
      const legacyFields = "id,project_id,user_id,email,role,created_at_utc";
      const selectMembers = <Columns extends string>(columns: Columns) => svc.from("project_members").select(columns)
        .in("project_id", projectIds)
        .order("created_at_utc", { ascending: true });
      const directory = await selectMembers(`${fields},display_name,directory_role,department,discipline_code` as const);
      if (!directory.error || !["42703", "PGRST204"].includes(directory.error.code) &&
        !/directory_role|department|discipline_code|display_name|is_suspended|last_seen|does not exist/i.test(directory.error.message || "")) return directory;
      const result = await selectMembers(`${fields},display_name` as const);
      if (result.error && /display_name/i.test(result.error.message || "")) {
        const withoutName = await selectMembers(fields);
        if (!withoutName.error) return withoutName;
        if (/is_suspended|last_seen|42703|does not exist/i.test(withoutName.error.message || "")) {
          return selectMembers(legacyFields);
        }
        return withoutName;
      }
      if (result.error && /is_suspended|last_seen|42703|does not exist/i.test(result.error.message || "")) {
        return selectMembers(legacyFields);
      }
      return result;
    };

    const fetchLatestPackagesForProjects = async () => {
      try {
        return await svc
          .from("cloud_sync_packages")
          .select("building_id,package_id,issue_count,created_at_utc")
          .in("project_id", projectIds)
          .order("created_at_utc", { ascending: false })
          .limit(Math.min(1000, Math.max(200, projectIds.length * 50)));
      } catch {
        return { data: null, error: { message: "unavailable" } };
      }
    };

    const [bldRes, memRes, mdlRes, pkgSummaryRes] = await Promise.all([
      svc
        .from("buildings")
        .select(
          "id,project_id,building_code,building_name,sort_order,setup_state_json,origin_offset_json,ifc_grid_axes_json,ifc_storeys_json,ifc_bounds_json,ifc_mesh_count,ifc_unit_label,updated_at_utc"
        )
        .in("project_id", projectIds)
        .order("sort_order", { ascending: true })
        .order("updated_at_utc", { ascending: true }),
      fetchMembersForProjects(),
      (async () => {
        const fields = "id,project_id,building_id,file_name,discipline,source_kind,storage_key,file_hash,size_bytes,version_tag,updated_at_utc,is_active";
        const query = <Columns extends string>(columns: Columns) => svc.from("cloud_building_models")
          .select(columns).in("project_id", projectIds).eq("is_active", true)
          .order("updated_at_utc", { ascending: false });
        const result = await query(`${fields},origin_offset_json` as const);
        return isMissingModelOriginOffset(result.error) ? await query(fields) : result;
      })(),
      fetchLatestPackagesForProjects(),
    ]);

    if (bldRes.error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to list buildings: ${bldRes.error.message}`,
        projects: [],
        projectMembers: [],
      };
    }

    const latestPkgByBld = new Map<string, { packageId: string; issueCount: number }>();
    if (!pkgSummaryRes.error && Array.isArray(pkgSummaryRes.data)) {
      for (const pr of pkgSummaryRes.data as Array<Record<string, unknown>>) {
        const bId = String(pr.building_id ?? "").trim();
        const pkgId = String(pr.package_id ?? "").trim();
        if (!bId || !pkgId || latestPkgByBld.has(bId)) continue;
        latestPkgByBld.set(bId, {
          packageId: pkgId,
          issueCount: Number(pr.issue_count ?? 0) || 0,
        });
      }
    }

    const modelsByBld = new Map<string, FederatedModelEntry[]>();
    if (!mdlRes.error) {
      for (const mr of mdlRes.data ?? []) {
        const bId = String(mr.building_id ?? "");
        if (!bId) continue;
        const list = modelsByBld.get(bId) ?? [];
        list.push(mapCloudModelToFederated(mr as Record<string, unknown>));
        modelsByBld.set(bId, list);
      }
    }

    const buildingsByProj = new Map<string, BuildingWorkspace[]>();
    for (const br of bldRes.data ?? []) {
      const pId = String(br.project_id ?? "");
      if (!pId) continue;
      const list = buildingsByProj.get(pId) ?? [];
      list.push(mapSupabaseBuildingRow(br as Record<string, unknown>, modelsByBld, latestPkgByBld));
      buildingsByProj.set(pId, list);
    }

    const projects: ProjectWorkspace[] = (projRows ?? []).map((pr) => {
      const id = String(pr.id);
      const rawStatus = String(pr.status ?? "Active");
      const status: ProjectWorkspace["status"] =
        rawStatus === "Planning" ||
        rawStatus === "Completed" ||
        rawStatus === "Archived"
          ? rawStatus
          : "Active";

      return {
        id,
        projectCode: String(pr.project_code ?? ""),
        projectName: String(pr.project_name ?? ""),
        client: String(pr.client ?? ""),
        status,
        buildings: buildingsByProj.get(id) ?? [],
        teamMembers: parseJsonArray<TeamMemberModel>(pr.team_members_json),
        createdAtUtc: String(pr.created_at_utc ?? new Date().toISOString()),
        updatedAtUtc: String(pr.updated_at_utc ?? new Date().toISOString()),
      };
    });

    const teamMembersByProjEmail = new Map<string, TeamMemberModel>();
    for (const pr of projects) {
      for (const tm of pr.teamMembers ?? []) {
        const tmEmail = normalizeEmail(tm.email ?? "");
        if (tmEmail) {
          teamMembersByProjEmail.set(`${pr.id}:${tmEmail}`, tm);
        }
      }
    }

    const authMetaByUserId = new Map<string, ParsedUserProfileMetadata>();
    const savedNameByUserId = new Map<string, string>();
    const authSuspByUserId = new Map<string, ParsedAccountSuspensionMetadata>();
    const authPresenceByUserId = new Map<string, ParsedPresenceMetadata>();
    if (params.includeMemberProfiles === true && typeof svc.auth?.admin?.getUserById === "function") {
      const uniqueUids = Array.from(
        new Set(
          (memRes.data ?? [])
            .map((mr) => (mr.user_id ? String(mr.user_id).trim() : ""))
            .filter(Boolean)
        )
      );
      await mapWithConcurrency(uniqueUids, 8, async (uid) => {
        try {
          const { data } = await svc.auth.admin.getUserById(uid);
          if (data?.user?.user_metadata) {
            const um = data.user.user_metadata as Record<string, unknown>;
            authMetaByUserId.set(uid, parseUserProfileMetadata(um));
            if (typeof um.bim_display_name === "string" && um.bim_display_name.trim()) {
              savedNameByUserId.set(uid, um.bim_display_name.trim().slice(0, 80));
            }
            authPresenceByUserId.set(uid, parsePresenceMetadata(um));
          }
          if (data?.user?.app_metadata) {
            authSuspByUserId.set(
              uid,
              parseAccountSuspensionMetadata(data.user.app_metadata as Record<string, unknown>)
            );
          }
        } catch {
          // ignore individual user lookup failures
        }
      });
    }

    const projectMembers: ProjectMemberRecord[] = ((memRes.data ?? []) as Array<Record<string, unknown>>).map((mr) => {
      const pid = String(mr.project_id);
      const email = normalizeEmail(String(mr.email ?? ""));
      const uid = mr.user_id ? String(mr.user_id).trim() : "";
      const rawRole = String(mr.role ?? "Assignee");
      const role: ProjectRole =
        rawRole === "TeamAdmin" || rawRole === "Watcher" ? rawRole : "Assignee";
      const authMeta = uid ? authMetaByUserId.get(uid) : undefined;
      const authSusp = uid ? authSuspByUserId.get(uid) : undefined;
      const authPres = uid ? authPresenceByUserId.get(uid) : undefined;
      const teamEntry = teamMembersByProjEmail.get(`${pid}:${email}`);
      const teamRole =
        teamEntry?.role && teamEntry.role !== "BIM Member" ? teamEntry.role : undefined;

      const projectSusp = Boolean(mr.is_suspended);
      const accountSusp = Boolean(authSusp?.accountSuspended);
      const suspendScope = accountSusp ? "global" : projectSusp ? "project" : "none";

      const dbSeen = typeof mr.last_seen_at_utc === "string" ? mr.last_seen_at_utc : null;
      const metaSeen = authPres?.lastSeenAtUtc ?? null;
      let lastSeenAtUtc: string | null = dbSeen;
      let lastSeenClient = typeof mr.last_seen_client === "string" ? mr.last_seen_client : "";
      if (metaSeen && (!dbSeen || Date.parse(metaSeen) >= Date.parse(dbSeen))) {
        lastSeenAtUtc = metaSeen;
        if (authPres?.lastSeenClient) lastSeenClient = authPres.lastSeenClient;
      } else if (!lastSeenClient && authPres?.lastSeenClient) {
        lastSeenClient = authPres.lastSeenClient;
      }

      const dbProfileName = typeof mr.display_name === "string" ? mr.display_name.trim() : "";
      const profileDisplayName = savedNameByUserId.get(uid) || dbProfileName || authMeta?.displayName;

      return {
        id: String(mr.id),
        projectId: pid,
        email,
        displayName:
          profileDisplayName ||
          email,
        profileDisplayName,
        directoryRole: typeof mr.directory_role === "string" ? mr.directory_role : authMeta?.jobRole || teamRole,
        department: typeof mr.department === "string" ? mr.department : undefined,
        disciplineCode: typeof mr.discipline_code === "string" ? mr.discipline_code : undefined,
        company: authMeta?.company || (teamEntry?.department || undefined),
        avatarTone: authMeta?.avatarTone,
        defaultLang: authMeta?.defaultLang,
        notifPrefs: authMeta?.notifPrefs,
        providerHint: inferEmailProviderHint(email),
        role,
        status: uid ? "Active" : "Invited",
        userId: uid || null,
        isSuspended: projectSusp,
        accountSuspended: accountSusp,
        suspendScope,
        suspendedAtUtc: accountSusp
          ? authSusp?.suspendedAtUtc ?? null
          : typeof mr.suspended_at_utc === "string"
            ? mr.suspended_at_utc
            : null,
        suspendedReason: accountSusp
          ? authSusp?.suspendedReason ?? ""
          : typeof mr.suspended_reason === "string"
            ? mr.suspended_reason
            : "",
        suspendedBy: accountSusp
          ? authSusp?.suspendedBy ?? ""
          : typeof mr.suspended_by === "string"
            ? mr.suspended_by
            : "",
        lastSeenAtUtc,
        lastSeenClient,
      };
    });

    return { ok: true, mode: "supabase", projects, projectMembers };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
      projects: [],
      projectMembers: [],
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let visibleProjects = state.projects;
  if (!params.isSuperAdmin) {
    const allowedIds = new Set(
      state.projectMembers
        .filter(
          (m) =>
            (cleanUserId && m.userId === cleanUserId) ||
            (cleanEmail && normalizeEmail(m.email) === cleanEmail)
        )
        .map((m) => m.projectId)
    );
    visibleProjects = state.projects.filter((p) => allowedIds.has(p.id));
  }
  if (params.projectId) {
    visibleProjects = visibleProjects.filter((p) => p.id === params.projectId);
  }

  // Hydrate any local cloud models stored in local_dev cloud-models-state.json
  const hydratedProjects: ProjectWorkspace[] = await Promise.all(
    visibleProjects.map(async (p) => {
      const buildings = await Promise.all(
        p.buildings.map(async (b) => {
          const mRes = await listCloudBuildingModels(p.id, b.id, options);
          if (!mRes.ok || mRes.models.length === 0) return b;
          const fed: FederatedModelEntry[] = mRes.models.map((m) => ({
            id: m.fileHash ? `mdl-${m.fileHash.slice(0, 10)}` : m.id,
            cloudId: m.id,
            name: m.fileName,
            discipline: m.discipline,
            versionTag: m.versionTag || "V1",
            fileHash: m.fileHash,
            sizeBytes: m.sizeBytes,
            visible: true,
            elementCount: 0,
            sourceKind: m.sourceKind,
            originOffset: m.originOffset,
            ...(m.downloadUrl ? { downloadUrl: m.downloadUrl } : {}),
          }));
          return { ...b, federatedModels: fed };
        })
      );
      return { ...p, buildings };
    })
  );

  const visibleIds = new Set(hydratedProjects.map((p) => p.id));
  return {
    ok: true,
    mode: "local_dev",
    projects: hydratedProjects,
    projectMembers: state.projectMembers.filter((m) => visibleIds.has(m.projectId)),
  };
}

export async function createCloudProject(
  input: {
    projectCode: string;
    projectName: string;
    client?: string;
    status?: ProjectWorkspace["status"];
    creatorUserId: string;
    creatorEmail: string;
    creatorDisplayName: string;
    creatorRole?: string;
    creatorCompany?: string;
  },
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  project?: ProjectWorkspace;
  creatorMember?: ProjectMemberRecord;
}> {
  const projectCode = (input.projectCode || "").trim().slice(0, 64);
  const projectName = (input.projectName || "").trim().slice(0, 160);
  if (!projectCode || !projectName) {
    return {
      ok: false,
      mode: "local_dev",
      status: 400,
      error: "projectCode and projectName are required.",
    };
  }

  const client = (input.client || "").trim().slice(0, 160);
  const status: ProjectWorkspace["status"] =
    input.status === "Planning" ||
    input.status === "Completed" ||
    input.status === "Archived"
      ? input.status
      : "Active";

  const projId = randomUUID();
  const bldId = randomUUID();
  const memberId = randomUUID();
  const nowUtc = new Date().toISOString();
  const cleanEmail = normalizeEmail(input.creatorEmail || "");
  const actorName = (input.creatorDisplayName || cleanEmail || "Super Admin").trim();

  const teamMembers: TeamMemberModel[] = cleanEmail
    ? [
        {
          displayName: actorName,
          email: cleanEmail,
          role: input.creatorRole?.trim() || "BIM Coordinator",
          department: input.creatorCompany?.trim() || "BIM",
          disciplineCode: "BIM",
          isAdmin: true,
        },
      ]
    : [];

  const initialSetupState: BuildingSetupState = {
    coordinateMode: "Shared",
    floorSourceMode: "auto_ifc",
    step1Confirmed: false,
    bimsyncSkipped: false,
    launched: false,
  };

  const initialBuilding: BuildingWorkspace = {
    id: bldId,
    buildingCode: "BLD-A",
    buildingName: `${projectName} — Main`,
    floors: [],
    rooms: [],
    issues: [],
    federatedModels: [],
    originOffset: DEFAULT_ORIGIN_OFFSET,
    uploadedPlanUrl: null,
    lastSync: null,
    isImportedCoordinateMode: false,
    setupState: initialSetupState,
  };

  const project: ProjectWorkspace = {
    id: projId,
    projectCode,
    projectName,
    client,
    status,
    buildings: [initialBuilding],
    teamMembers,
    createdAtUtc: nowUtc,
    updatedAtUtc: nowUtc,
  };

  const creatorMember: ProjectMemberRecord | undefined = cleanEmail
    ? {
        id: memberId,
        projectId: projId,
        email: cleanEmail,
        displayName: actorName,
        directoryRole: "Super Admin Creator",
        providerHint: inferEmailProviderHint(cleanEmail),
        role: "TeamAdmin",
        status: "Active",
        userId: input.creatorUserId || null,
      }
    : undefined;

  const svc = resolveSupabase(options);
  if (svc) {
    const { error: pErr } = await svc.from("projects").insert({
      id: projId,
      project_code: projectCode,
      project_name: projectName,
      client,
      status,
      team_members_json: teamMembers,
      created_at_utc: nowUtc,
      updated_at_utc: nowUtc,
      updated_by: actorName,
    });
    if (pErr) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to create project in Supabase: ${pErr.message}`,
      };
    }

    const { error: bErr } = await svc.from("buildings").insert({
      id: bldId,
      project_id: projId,
      building_code: initialBuilding.buildingCode,
      building_name: initialBuilding.buildingName,
      sort_order: 1,
      setup_state_json: initialSetupState,
      origin_offset_json: DEFAULT_ORIGIN_OFFSET,
      updated_at_utc: nowUtc,
      updated_by: actorName,
    });
    if (bErr) {
      await svc.from("projects").delete().eq("id", projId);
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to create initial building in Supabase: ${bErr.message}`,
      };
    }

    if (creatorMember) {
      const { error: mErr } = await svc.from("project_members").insert({
        id: memberId,
        project_id: projId,
        user_id: input.creatorUserId || null,
        email: cleanEmail,
        role: "TeamAdmin",
      });
      if (mErr) {
        await svc.from("projects").delete().eq("id", projId);
        return {
          ok: false,
          mode: "supabase",
          status: 502,
          error: `Failed to attach project creator membership: ${mErr.message}`,
        };
      }
    }

    return { ok: true, mode: "supabase", project, creatorMember };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  state.projects.unshift(project);
  if (creatorMember) state.projectMembers.push(creatorMember);
  writeLocalWorkspaceStateAtomic(state, options?.devDir);
  return { ok: true, mode: "local_dev", project, creatorMember };
}

export async function updateCloudProject(
  projectId: string,
  patch: {
    projectCode?: string;
    projectName?: string;
    client?: string;
    status?: ProjectWorkspace["status"];
    teamMembers?: TeamMemberModel[];
  },
  actor: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
}> {
  const id = (projectId || "").trim();
  if (!id) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId is required." };
  }
  const nowUtc = new Date().toISOString();

  const svc = resolveSupabase(options);
  if (svc) {
    const dbPatch: Record<string, unknown> = {
      updated_at_utc: nowUtc,
      updated_by: actor || "Coordinator",
    };
    if (typeof patch.projectCode === "string" && patch.projectCode.trim()) {
      dbPatch.project_code = patch.projectCode.trim().slice(0, 64);
    }
    if (typeof patch.projectName === "string" && patch.projectName.trim()) {
      dbPatch.project_name = patch.projectName.trim().slice(0, 160);
    }
    if (typeof patch.client === "string") {
      dbPatch.client = patch.client.trim().slice(0, 160);
    }
    if (patch.status) {
      dbPatch.status = patch.status;
    }
    if (Array.isArray(patch.teamMembers)) {
      dbPatch.team_members_json = patch.teamMembers;
    }

    const { error } = await svc.from("projects").update(dbPatch).eq("id", id);
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to update project in Supabase: ${error.message}`,
      };
    }
    return { ok: true, mode: "supabase" };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== id) return p;
    found = true;
    return {
      ...p,
      ...(typeof patch.projectCode === "string" && patch.projectCode.trim()
        ? { projectCode: patch.projectCode.trim() }
        : {}),
      ...(typeof patch.projectName === "string" && patch.projectName.trim()
        ? { projectName: patch.projectName.trim() }
        : {}),
      ...(typeof patch.client === "string" ? { client: patch.client.trim() } : {}),
      ...(patch.status ? { status: patch.status } : {}),
      ...(Array.isArray(patch.teamMembers) ? { teamMembers: patch.teamMembers } : {}),
      updatedAtUtc: nowUtc,
    };
  });
  if (found) writeLocalWorkspaceStateAtomic(state, options?.devDir);
  return { ok: found, mode: "local_dev", status: found ? 200 : 404 };
}

export async function deleteCloudProject(
  projectId: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  deletedR2Count?: number;
}> {
  const id = (projectId || "").trim();
  if (!id) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId is required." };
  }

  const svc = resolveSupabase(options);
  if (svc) {
    const [mdlKeysRes, pkgKeysRes, bldSetupRes] = await Promise.all([
      svc.from("cloud_building_models").select("storage_key").eq("project_id", id),
      svc.from("cloud_sync_packages").select("storage_key").eq("project_id", id),
      svc.from("buildings").select("setup_state_json").eq("project_id", id),
    ]);

    const r2Keys: string[] = [];
    for (const r of mdlKeysRes.data ?? []) {
      if (r.storage_key) r2Keys.push(String(r.storage_key));
    }
    for (const r of pkgKeysRes.data ?? []) {
      if (r.storage_key) r2Keys.push(String(r.storage_key));
    }
    for (const r of (bldSetupRes.data ?? []) as Array<{ setup_state_json?: { clashReport?: { storageKey?: string } } }>) {
      const clashKey = r?.setup_state_json?.clashReport?.storageKey;
      if (typeof clashKey === "string" && clashKey.trim()) r2Keys.push(clashKey.trim());
    }

    // Delete parent project first so a failed delete never leaves a live project with wiped child records.
    const { error: delErr } = await svc.from("projects").delete().eq("id", id);
    if (delErr) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to delete project in Supabase: ${delErr.message}`,
      };
    }

    await Promise.all([
      svc.from("cloud_building_models").delete().eq("project_id", id),
      svc.from("cloud_sync_packages").delete().eq("project_id", id),
      svc.from("cloud_sync_tokens").delete().eq("project_id", id),
      svc.from("cloud_sync_logs").delete().eq("project_id", id),
    ]);

    let deletedR2Count = 0;
    try {
      r2Keys.push(...await listIssueMediaR2Keys(id));
    } catch (error) {
      console.warn("Could not list deleted project's issue media:", error);
    }
    if (r2Keys.length > 0 && isR2Configured()) {
      const r2Res = await deleteR2Objects(r2Keys);
      deletedR2Count = r2Res.deletedCount;
    }
    return { ok: true, mode: "supabase", deletedR2Count };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  const target = state.projects.find((p) => p.id === id);
  if (!target) {
    return { ok: false, mode: "local_dev", status: 404, error: "Project not found." };
  }

  const r2Keys = state.packageKeys
    .filter((k) => k.projectId === id && k.storageKey)
    .map((k) => k.storageKey);
  state.projects = state.projects.filter((p) => p.id !== id);
  state.projectMembers = state.projectMembers.filter((m) => m.projectId !== id);
  state.packageKeys = state.packageKeys.filter((k) => k.projectId !== id);
  writeLocalWorkspaceStateAtomic(state, options?.devDir);

  let deletedR2Count = 0;
  if (r2Keys.length > 0 && isR2Configured()) {
    const r2Res = await deleteR2Objects(r2Keys);
    deletedR2Count = r2Res.deletedCount;
  }

  return { ok: true, mode: "local_dev", deletedR2Count };
}

export async function createCloudBuilding(
  projectId: string,
  input: {
    buildingCode: string;
    buildingName: string;
    floorCodes?: string[];
  },
  actor: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  building?: BuildingWorkspace;
}> {
  const pId = (projectId || "").trim();
  const buildingCode = (input.buildingCode || "").trim().slice(0, 64);
  const buildingName = (input.buildingName || "").trim().slice(0, 160);
  if (!pId || !buildingCode || !buildingName) {
    return {
      ok: false,
      mode: "local_dev",
      status: 400,
      error: "projectId, buildingCode, and buildingName are required.",
    };
  }

  const bldId = randomUUID();
  const nowUtc = new Date().toISOString();
  const setupState: BuildingSetupState = {
    coordinateMode: "Shared",
    floorSourceMode: "auto_ifc",
    step1Confirmed: false,
    bimsyncSkipped: false,
    launched: false,
  };

  const floors: FloorModel[] = (input.floorCodes ?? [])
    .map((fc) => fc.trim())
    .filter(Boolean)
    .map((fc, idx) => ({
      id: `fl-${bldId}-${idx + 1}`,
      buildingId: bldId,
      floorCode: fc,
      floorName: fc,
      viewerTrack: "ifc_frag",
      modelAssetName: "",
      revision: 1,
    }));

  const building: BuildingWorkspace = {
    id: bldId,
    buildingCode,
    buildingName,
    floors,
    rooms: [],
    issues: [],
    federatedModels: [],
    originOffset: DEFAULT_ORIGIN_OFFSET,
    uploadedPlanUrl: null,
    lastSync: null,
    isImportedCoordinateMode: false,
    setupState,
  };

  const svc = resolveSupabase(options);
  if (svc) {
    const { data: existingBlds } = await svc
      .from("buildings")
      .select("id")
      .eq("project_id", pId);
    const nextSort = (existingBlds?.length ?? 0) + 1;

    const { error } = await svc.from("buildings").insert({
      id: bldId,
      project_id: pId,
      building_code: buildingCode,
      building_name: buildingName,
      sort_order: nextSort,
      setup_state_json: setupState,
      origin_offset_json: DEFAULT_ORIGIN_OFFSET,
      updated_at_utc: nowUtc,
      updated_by: actor || "Coordinator",
    });
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to create building in Supabase: ${error.message}`,
      };
    }
    return { ok: true, mode: "supabase", building };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== pId) return p;
    found = true;
    return { ...p, updatedAtUtc: nowUtc, buildings: [...p.buildings, building] };
  });
  if (!found) {
    return { ok: false, mode: "local_dev", status: 404, error: "Project not found." };
  }
  writeLocalWorkspaceStateAtomic(state, options?.devDir);
  return { ok: true, mode: "local_dev", building };
}

export interface BuildingMetadataPatch {
  buildingCode?: string;
  buildingName?: string;
  setupState?: BuildingSetupState;
  issueSummary?: BuildingIssueSummary;
  originOffset?: OriginOffset;
  ifcGridAxes?: IfcGridAxisLine[];
  ifcStoreys?: IfcStoreyInfo[];
  ifcBoundsMeters?: IfcBoundsMeters | null;
  ifcMeshCount?: number;
  ifcUnitLabel?: string;
}

export async function updateCloudBuilding(
  projectId: string,
  buildingId: string,
  patch: BuildingMetadataPatch,
  actor: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
}> {
  const pId = (projectId || "").trim();
  const bId = (buildingId || "").trim();
  if (!pId || !bId) {
    return {
      ok: false,
      mode: "local_dev",
      status: 400,
      error: "projectId and buildingId are required.",
    };
  }

  const nowUtc = new Date().toISOString();
  const svc = resolveSupabase(options);
  if (svc) {
    const dbPatch: Record<string, unknown> = {
      updated_at_utc: nowUtc,
      updated_by: actor || "Coordinator",
    };
    if (typeof patch.buildingCode === "string" && patch.buildingCode.trim()) {
      dbPatch.building_code = patch.buildingCode.trim().slice(0, 64);
    }
    if (typeof patch.buildingName === "string" && patch.buildingName.trim()) {
      dbPatch.building_name = patch.buildingName.trim().slice(0, 160);
    }
    // shortcut: JS read-modify-write on setup_state_json, upgrade to SQL jsonb || RPC if concurrent building setup edits grow
    if (patch.setupState || patch.issueSummary) {
      let existingSetup: BuildingSetupState | undefined;
      try {
        const curRes = await svc
          .from("buildings")
          .select("setup_state_json")
          .eq("id", bId)
          .eq("project_id", pId)
          .single();
        if (!curRes.error && curRes.data?.setup_state_json) {
          existingSetup = normalizeSetupState(curRes.data.setup_state_json);
        }
      } catch {
        // ignore read error and merge from defaults
      }
      const baseSetup: BuildingSetupState = patch.setupState
        ? {
            ...patch.setupState,
            ...(!patch.setupState.issueSummary && existingSetup?.issueSummary
              ? { issueSummary: existingSetup.issueSummary }
              : {}),
          }
        : existingSetup ?? {
            coordinateMode: "Shared",
            floorSourceMode: "auto_ifc",
            step1Confirmed: true,
            bimsyncSkipped: false,
            launched: true,
          };
      const mergedSummary = normalizeIssueSummary(patch.issueSummary) ?? baseSetup.issueSummary;
      const mergedClashReport = normalizeClashReportMeta(baseSetup.clashReport) ?? existingSetup?.clashReport;
      dbPatch.setup_state_json = {
        ...baseSetup,
        ...(mergedSummary ? { issueSummary: mergedSummary } : {}),
        ...(mergedClashReport ? { clashReport: mergedClashReport } : {}),
      };
    }
    if (patch.originOffset) dbPatch.origin_offset_json = patch.originOffset;
    if (Array.isArray(patch.ifcGridAxes)) dbPatch.ifc_grid_axes_json = patch.ifcGridAxes;
    if (Array.isArray(patch.ifcStoreys)) dbPatch.ifc_storeys_json = patch.ifcStoreys;
    if ("ifcBoundsMeters" in patch) dbPatch.ifc_bounds_json = patch.ifcBoundsMeters ?? null;
    if (typeof patch.ifcMeshCount === "number") dbPatch.ifc_mesh_count = patch.ifcMeshCount;
    if (typeof patch.ifcUnitLabel === "string") dbPatch.ifc_unit_label = patch.ifcUnitLabel;

    const { error } = await svc
      .from("buildings")
      .update(dbPatch)
      .eq("id", bId)
      .eq("project_id", pId);
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to update building in Supabase: ${error.message}`,
      };
    }
    return { ok: true, mode: "supabase" };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== pId) return p;
    return {
      ...p,
      updatedAtUtc: nowUtc,
      buildings: p.buildings.map((b) => {
        if (b.id !== bId) return b;
        found = true;
        const normalizedSummary = normalizeIssueSummary(patch.issueSummary);
        const nextSetupState: BuildingSetupState | undefined =
          patch.setupState || normalizedSummary
            ? {
                ...(patch.setupState ??
                  b.setupState ?? {
                    coordinateMode: "Shared",
                    floorSourceMode: "auto_ifc",
                    step1Confirmed: true,
                    bimsyncSkipped: false,
                    launched: true,
                  }),
                ...(normalizedSummary
                  ? { issueSummary: normalizedSummary }
                  : patch.setupState?.issueSummary ?? b.setupState?.issueSummary
                    ? {
                        issueSummary:
                          patch.setupState?.issueSummary ?? b.setupState?.issueSummary,
                      }
                    : {}),
                ...((patch.setupState?.clashReport ?? b.setupState?.clashReport)
                  ? { clashReport: patch.setupState?.clashReport ?? b.setupState?.clashReport }
                  : {}),
              }
            : undefined;
        return {
          ...b,
          ...(typeof patch.buildingCode === "string" && patch.buildingCode.trim()
            ? { buildingCode: patch.buildingCode.trim() }
            : {}),
          ...(typeof patch.buildingName === "string" && patch.buildingName.trim()
            ? { buildingName: patch.buildingName.trim() }
            : {}),
          ...(nextSetupState ? { setupState: nextSetupState } : {}),
          ...(normalizedSummary ? { issueSummary: normalizedSummary } : {}),
          ...(patch.originOffset ? { originOffset: patch.originOffset } : {}),
          ...(Array.isArray(patch.ifcGridAxes) ? { ifcGridAxes: patch.ifcGridAxes } : {}),
          ...(Array.isArray(patch.ifcStoreys) ? { ifcStoreys: patch.ifcStoreys } : {}),
          ...("ifcBoundsMeters" in patch
            ? { ifcBoundsMeters: patch.ifcBoundsMeters ?? undefined }
            : {}),
          ...(typeof patch.ifcMeshCount === "number"
            ? { ifcMeshCount: patch.ifcMeshCount }
            : {}),
          ...(typeof patch.ifcUnitLabel === "string"
            ? { ifcUnitLabel: patch.ifcUnitLabel }
            : {}),
        };
      }),
    };
  });
  if (found) writeLocalWorkspaceStateAtomic(state, options?.devDir);
  return { ok: found, mode: "local_dev", status: found ? 200 : 404 };
}

export async function saveBuildingIssueSummary(
  projectId: string,
  buildingId: string,
  issueSummary: BuildingIssueSummary,
  options?: CloudWorkspaceStoreOptions
): Promise<void> {
  try {
    await updateCloudBuilding(projectId, buildingId, { issueSummary }, "SystemSync", options);
  } catch {
    // non-fatal summary persistence failure
  }
}

export async function deleteCloudBuilding(
  projectId: string,
  buildingId: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  deletedR2Count?: number;
}> {
  const pId = (projectId || "").trim();
  const bId = (buildingId || "").trim();
  if (!pId || !bId) {
    return {
      ok: false,
      mode: "local_dev",
      status: 400,
      error: "projectId and buildingId are required.",
    };
  }

  const svc = resolveSupabase(options);
  if (svc) {
    const [mdlKeysRes, pkgKeysRes, bldSetupRes] = await Promise.all([
      svc
        .from("cloud_building_models")
        .select("storage_key")
        .eq("project_id", pId)
        .eq("building_id", bId),
      svc
        .from("cloud_sync_packages")
        .select("storage_key")
        .eq("project_id", pId)
        .eq("building_id", bId),
      svc
        .from("buildings")
        .select("setup_state_json")
        .eq("id", bId)
        .eq("project_id", pId)
        .single(),
    ]);

    const r2Keys: string[] = [];
    for (const r of mdlKeysRes.data ?? []) {
      if (r.storage_key) r2Keys.push(String(r.storage_key));
    }
    for (const r of pkgKeysRes.data ?? []) {
      if (r.storage_key) r2Keys.push(String(r.storage_key));
    }
    const buildingClashKey = normalizeSetupState(bldSetupRes.data?.setup_state_json).clashReport?.storageKey;
    if (buildingClashKey) r2Keys.push(buildingClashKey);

    await Promise.all([
      svc
        .from("cloud_building_models")
        .delete()
        .eq("project_id", pId)
        .eq("building_id", bId),
      svc
        .from("cloud_sync_packages")
        .delete()
        .eq("project_id", pId)
        .eq("building_id", bId),
      svc
        .from("cloud_sync_tokens")
        .delete()
        .eq("project_id", pId)
        .eq("building_id", bId),
      svc
        .from("cloud_sync_logs")
        .delete()
        .eq("project_id", pId)
        .eq("building_id", bId),
    ]);

    const { error } = await svc
      .from("buildings")
      .delete()
      .eq("id", bId)
      .eq("project_id", pId);
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to delete building in Supabase: ${error.message}`,
      };
    }

    let deletedR2Count = 0;
    try {
      r2Keys.push(...await listIssueMediaR2Keys(pId, bId));
    } catch (error) {
      console.warn("Could not list deleted building's issue media:", error);
    }
    if (r2Keys.length > 0 && isR2Configured()) {
      const r2Res = await deleteR2Objects(r2Keys);
      deletedR2Count = r2Res.deletedCount;
    }
    return { ok: true, mode: "supabase", deletedR2Count };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== pId) return p;
    const before = p.buildings.length;
    const nextBlds = p.buildings.filter((b) => b.id !== bId);
    if (nextBlds.length !== before) found = true;
    return { ...p, updatedAtUtc: new Date().toISOString(), buildings: nextBlds };
  });
  if (!found) {
    return { ok: false, mode: "local_dev", status: 404, error: "Building not found." };
  }

  const r2Keys = state.packageKeys
    .filter((k) => k.projectId === pId && k.buildingId === bId && k.storageKey)
    .map((k) => k.storageKey);
  state.packageKeys = state.packageKeys.filter(
    (k) => !(k.projectId === pId && k.buildingId === bId)
  );
  writeLocalWorkspaceStateAtomic(state, options?.devDir);

  let deletedR2Count = 0;
  if (r2Keys.length > 0 && isR2Configured()) {
    const r2Res = await deleteR2Objects(r2Keys);
    deletedR2Count = r2Res.deletedCount;
  }
  return { ok: true, mode: "local_dev", deletedR2Count };
}
