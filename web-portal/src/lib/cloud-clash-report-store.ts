import fs from "node:fs";
import path from "node:path";
import {
  canUseLocalDevStore,
  normalizeSetupState,
  readLocalWorkspaceState,
  resolveSupabase,
  resolveWorkspaceStatePath,
  writeLocalWorkspaceStateAtomic,
  type CloudWorkspaceStoreOptions,
} from "./cloud-workspace-store";
import { createR2PresignedUrl, isR2Configured } from "./r2-storage";
import type { BuildingSetupState, CloudClashReportMeta } from "./types";

const DEFAULT_SETUP_STATE: BuildingSetupState = {
  coordinateMode: "Shared",
  floorSourceMode: "auto_ifc",
  step1Confirmed: true,
  bimsyncSkipped: false,
  launched: true,
};

function resolveLocalDevRoot(devDir?: string): string {
  return path.dirname(resolveWorkspaceStatePath(devDir));
}

export function resolveLocalClashReportPath(storageKey: string, devDir?: string): string {
  const clean = (storageKey || "").replace(/\\/g, "/").replace(/^\/+/, "");
  if (!clean.startsWith("clash-reports/") || clean.includes("..")) {
    throw new Error("Invalid local clash report storageKey.");
  }
  const root = path.resolve(resolveLocalDevRoot(devDir));
  const resolved = path.resolve(root, clean);
  if (!resolved.startsWith(root + path.sep)) {
    throw new Error("Clash report path escapes local dev storage directory.");
  }
  return resolved;
}

export function writeLocalDevClashReportBytes(
  storageKey: string,
  bytes: Uint8Array,
  devDir?: string
): void {
  const target = resolveLocalClashReportPath(storageKey, devDir);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  const tmp = `${target}.tmp-${process.pid}-${Date.now()}`;
  fs.writeFileSync(tmp, bytes);
  fs.renameSync(tmp, target);
}

export function readLocalDevClashReportBytes(
  storageKey: string,
  devDir?: string
): Uint8Array | null {
  try {
    const target = resolveLocalClashReportPath(storageKey, devDir);
    if (!fs.existsSync(target)) return null;
    return fs.readFileSync(target);
  } catch {
    return null;
  }
}

export function deleteLocalDevClashReportBytes(storageKey: string, devDir?: string): void {
  try {
    const target = resolveLocalClashReportPath(storageKey, devDir);
    if (fs.existsSync(target)) fs.unlinkSync(target);
  } catch {
    // ignore cleanup error
  }
}

function buildDownloadUrl(
  projectId: string,
  buildingId: string,
  report: CloudClashReportMeta | undefined,
  options?: CloudWorkspaceStoreOptions
): string | undefined {
  if (!report?.storageKey) return undefined;
  if (!options?.forceLocal && isR2Configured()) {
    return (
      createR2PresignedUrl({
        method: "GET",
        key: report.storageKey,
        expiresInSeconds: 1800,
      }) ?? undefined
    );
  }
  return `/api/cloud-clash-reports?projectId=${encodeURIComponent(projectId)}&buildingId=${encodeURIComponent(buildingId)}&download=1`;
}

export async function getCloudClashReport(
  projectId: string,
  buildingId: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  report: CloudClashReportMeta | null;
  downloadUrl?: string;
}> {
  const pId = (projectId || "").trim();
  const bId = (buildingId || "").trim();
  if (!pId || !bId) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId and buildingId are required.", report: null };
  }

  const svc = resolveSupabase(options);
  if (svc) {
    const { data, error } = await svc
      .from("buildings")
      .select("setup_state_json")
      .eq("id", bId)
      .eq("project_id", pId)
      .single();
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: error.code === "PGRST116" ? 404 : 502,
        error: `Failed to read clash report metadata: ${error.message}`,
        report: null,
      };
    }
    const setup = normalizeSetupState(data?.setup_state_json);
    const report = setup.clashReport ?? null;
    const downloadUrl = report ? buildDownloadUrl(pId, bId, report, options) : undefined;
    return { ok: true, mode: "supabase", report, ...(downloadUrl ? { downloadUrl } : {}) };
  }

  if (!canUseLocalDevStore(options)) {
    return { ok: false, mode: "supabase", status: 503, error: "Supabase cloud database is not configured.", report: null };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  const project = state.projects.find((p) => p.id === pId);
  const building = project?.buildings.find((b) => b.id === bId);
  if (!building) {
    return { ok: false, mode: "local_dev", status: 404, error: "Building not found.", report: null };
  }
  const report = building.setupState?.clashReport ?? null;
  const downloadUrl = report ? buildDownloadUrl(pId, bId, report, options) : undefined;
  return { ok: true, mode: "local_dev", report, ...(downloadUrl ? { downloadUrl } : {}) };
}

export async function saveCloudClashReport(
  projectId: string,
  buildingId: string,
  meta: CloudClashReportMeta,
  actor: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  report?: CloudClashReportMeta;
  downloadUrl?: string;
  previousStorageKey?: string;
}> {
  const pId = (projectId || "").trim();
  const bId = (buildingId || "").trim();
  if (!pId || !bId) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId and buildingId are required." };
  }

  const nowUtc = new Date().toISOString();
  const svc = resolveSupabase(options);
  if (svc) {
    const curRes = await svc
      .from("buildings")
      .select("setup_state_json")
      .eq("id", bId)
      .eq("project_id", pId)
      .single();
    if (curRes.error) {
      return {
        ok: false,
        mode: "supabase",
        status: curRes.error.code === "PGRST116" ? 404 : 502,
        error: `Failed to locate building for clash report: ${curRes.error.message}`,
      };
    }

    const baseSetup = curRes.data?.setup_state_json
      ? normalizeSetupState(curRes.data.setup_state_json)
      : { ...DEFAULT_SETUP_STATE };
    const previousStorageKey = baseSetup.clashReport?.storageKey;
    const nextSetup: BuildingSetupState = {
      ...baseSetup,
      clashReport: meta,
    };

    const upd = await svc
      .from("buildings")
      .update({
        setup_state_json: nextSetup,
        updated_at_utc: nowUtc,
        updated_by: actor || meta.uploadedBy || "Coordinator",
      })
      .eq("id", bId)
      .eq("project_id", pId);
    if (upd.error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to save clash report metadata: ${upd.error.message}`,
      };
    }

    const downloadUrl = buildDownloadUrl(pId, bId, meta, options);
    return {
      ok: true,
      mode: "supabase",
      report: meta,
      ...(downloadUrl ? { downloadUrl } : {}),
      ...(previousStorageKey && previousStorageKey !== meta.storageKey ? { previousStorageKey } : {}),
    };
  }

  if (!canUseLocalDevStore(options)) {
    return { ok: false, mode: "supabase", status: 503, error: "Supabase cloud database is not configured." };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let previousStorageKey: string | undefined;
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== pId) return p;
    return {
      ...p,
      updatedAtUtc: nowUtc,
      buildings: p.buildings.map((b) => {
        if (b.id !== bId) return b;
        found = true;
        const baseSetup = b.setupState ?? { ...DEFAULT_SETUP_STATE };
        previousStorageKey = baseSetup.clashReport?.storageKey;
        return {
          ...b,
          setupState: {
            ...baseSetup,
            clashReport: meta,
          },
        };
      }),
    };
  });
  if (!found) {
    return { ok: false, mode: "local_dev", status: 404, error: "Building not found." };
  }
  writeLocalWorkspaceStateAtomic(state, options?.devDir);
  const downloadUrl = buildDownloadUrl(pId, bId, meta, options);
  return {
    ok: true,
    mode: "local_dev",
    report: meta,
    ...(downloadUrl ? { downloadUrl } : {}),
    ...(previousStorageKey && previousStorageKey !== meta.storageKey ? { previousStorageKey } : {}),
  };
}

export async function deleteCloudClashReport(
  projectId: string,
  buildingId: string,
  actor: string,
  options?: CloudWorkspaceStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  deletedStorageKey?: string;
}> {
  const pId = (projectId || "").trim();
  const bId = (buildingId || "").trim();
  if (!pId || !bId) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId and buildingId are required." };
  }

  const nowUtc = new Date().toISOString();
  const svc = resolveSupabase(options);
  if (svc) {
    const curRes = await svc
      .from("buildings")
      .select("setup_state_json")
      .eq("id", bId)
      .eq("project_id", pId)
      .single();
    if (curRes.error) {
      return {
        ok: false,
        mode: "supabase",
        status: curRes.error.code === "PGRST116" ? 404 : 502,
        error: `Failed to locate building: ${curRes.error.message}`,
      };
    }
    const baseSetup = curRes.data?.setup_state_json
      ? normalizeSetupState(curRes.data.setup_state_json)
      : { ...DEFAULT_SETUP_STATE };
    const deletedStorageKey = baseSetup.clashReport?.storageKey;
    const nextSetup: BuildingSetupState = { ...baseSetup };
    delete nextSetup.clashReport;

    const upd = await svc
      .from("buildings")
      .update({
        setup_state_json: nextSetup,
        updated_at_utc: nowUtc,
        updated_by: actor || "Admin",
      })
      .eq("id", bId)
      .eq("project_id", pId);
    if (upd.error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to clear clash report metadata: ${upd.error.message}`,
      };
    }
    return { ok: true, mode: "supabase", ...(deletedStorageKey ? { deletedStorageKey } : {}) };
  }

  if (!canUseLocalDevStore(options)) {
    return { ok: false, mode: "supabase", status: 503, error: "Supabase cloud database is not configured." };
  }

  const state = readLocalWorkspaceState(options?.devDir);
  let deletedStorageKey: string | undefined;
  let found = false;
  state.projects = state.projects.map((p) => {
    if (p.id !== pId) return p;
    return {
      ...p,
      updatedAtUtc: nowUtc,
      buildings: p.buildings.map((b) => {
        if (b.id !== bId) return b;
        found = true;
        const baseSetup = b.setupState ?? { ...DEFAULT_SETUP_STATE };
        deletedStorageKey = baseSetup.clashReport?.storageKey;
        const nextSetup: BuildingSetupState = { ...baseSetup };
        delete nextSetup.clashReport;
        return { ...b, setupState: nextSetup };
      }),
    };
  });
  if (!found) {
    return { ok: false, mode: "local_dev", status: 404, error: "Building not found." };
  }
  writeLocalWorkspaceStateAtomic(state, options?.devDir);
  return { ok: true, mode: "local_dev", ...(deletedStorageKey ? { deletedStorageKey } : {}) };
}
