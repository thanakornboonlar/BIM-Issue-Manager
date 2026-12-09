import fs from "node:fs";
import { parseModelOriginOffset } from "./coord-3d";
import type { OriginOffset } from "./types";
import path from "node:path";
import { createServiceSupabase } from "./supabase";
import { createR2PresignedUrl, isR2Configured } from "./r2-storage";
import { isLocalDevFallbackAllowed } from "./server-auth";
import { formatModelDisciplines, parseModelDisciplines } from "./model-manager-utils";

export interface CloudBuildingModelRecord {
  id: string;
  projectId: string;
  buildingId: string;
  fileName: string;
  discipline: string;
  sourceKind: "ifc" | "bimfrag";
  storageKey: string;
  fileHash: string;
  sizeBytes: number;
  versionTag: string;
  uploadedBy: string;
  updatedAtUtc: string;
  isActive: boolean;
  downloadUrl?: string;
  originOffset?: OriginOffset;
}

export interface CloudModelsStoreOptions {
  devDir?: string;
  forceLocal?: boolean;
  supabaseOverride?: ReturnType<typeof createServiceSupabase>;
  allowLocalFallbackOverride?: boolean;
}

interface LocalCloudModelsState {
  models: CloudBuildingModelRecord[];
}

function resolveSupabase(options?: CloudModelsStoreOptions) {
  if (options?.forceLocal) return null;
  if (options && "supabaseOverride" in options) {
    return options.supabaseOverride ?? null;
  }
  return createServiceSupabase();
}

function canUseLocalDevStore(options?: CloudModelsStoreOptions): boolean {
  if (options?.forceLocal) return true;
  if (typeof options?.allowLocalFallbackOverride === "boolean") {
    return options.allowLocalFallbackOverride;
  }
  return isLocalDevFallbackAllowed();
}

function resolveModelsStatePath(overrideDir?: string): string {
  const dir =
    overrideDir?.trim() ||
    process.env.CLOUD_SYNC_DEV_DIR?.trim() ||
    path.join(process.cwd(), ".cloud-sync-dev");
  return path.join(dir, "cloud-models-state.json");
}

function readLocalModelsState(overrideDir?: string): LocalCloudModelsState {
  const filePath = resolveModelsStatePath(overrideDir);
  if (!fs.existsSync(filePath)) return { models: [] };
  try {
    const parsed = JSON.parse(fs.readFileSync(filePath, "utf8")) as Partial<LocalCloudModelsState>;
    return { models: Array.isArray(parsed.models) ? parsed.models : [] };
  } catch {
    return { models: [] };
  }
}

function writeLocalModelsStateAtomic(state: LocalCloudModelsState, overrideDir?: string): void {
  const filePath = resolveModelsStatePath(overrideDir);
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const tmpPath = `${filePath}.tmp-${process.pid}-${Date.now()}`;
  fs.writeFileSync(tmpPath, JSON.stringify(state, null, 2), "utf8");
  fs.renameSync(tmpPath, filePath);
}

function attachPresignedDownload(m: CloudBuildingModelRecord): CloudBuildingModelRecord {
  if (!m.storageKey || !isR2Configured()) return m;
  const downloadUrl = createR2PresignedUrl({
    method: "GET",
    key: m.storageKey,
    expiresInSeconds: 1800,
  });
  return downloadUrl ? { ...m, downloadUrl } : m;
}

export function isMissingModelOriginOffset(error: { code?: string; message?: string } | null): boolean {
  return Boolean(error?.message?.includes("origin_offset_json") &&
    (error.code === "42703" || error.code === "PGRST204" || /column|schema cache/i.test(error.message)));
}

function mapSupabaseModelRow(r: Record<string, unknown>): CloudBuildingModelRecord {
  return attachPresignedDownload({
    id: String(r.id ?? ""),
    projectId: String(r.project_id ?? ""),
    buildingId: String(r.building_id ?? ""),
    fileName: String(r.file_name ?? ""),
    discipline: String(r.discipline ?? "FEDERATED"),
    sourceKind: (r.source_kind === "bimfrag" ? "bimfrag" : "ifc") as "ifc" | "bimfrag",
    storageKey: String(r.storage_key ?? ""),
    fileHash: String(r.file_hash ?? ""),
    sizeBytes: Number(r.size_bytes ?? 0),
    versionTag: String(r.version_tag ?? ""),
    uploadedBy: String(r.uploaded_by ?? ""),
    updatedAtUtc: String(r.updated_at_utc ?? ""),
    isActive: Boolean(r.is_active),
    originOffset: parseModelOriginOffset(r.origin_offset_json),
  });
}

export async function getCloudBuildingModelById(
  modelId: string,
  options?: CloudModelsStoreOptions
): Promise<{
  ok: boolean;
  status?: number;
  error?: string;
  model: CloudBuildingModelRecord | null;
}> {
  const id = modelId.trim();
  if (!id) return { ok: true, model: null };

  const svc = resolveSupabase(options);
  if (svc) {
    const fields = "id,project_id,building_id,file_name,discipline,source_kind,storage_key,file_hash,size_bytes,version_tag,uploaded_by,updated_at_utc,is_active";
    const query = <Columns extends string>(columns: Columns) => svc.from("cloud_building_models")
      .select(columns).eq("id", id).maybeSingle();
    const result = await query(`${fields},origin_offset_json` as const);
    const { data, error } = isMissingModelOriginOffset(result.error) ? await query(fields) : result;

    if (error) {
      return {
        ok: false,
        status: 502,
        error: `Failed to look up cloud model in Supabase: ${error.message}`,
        model: null,
      };
    }
    return {
      ok: true,
      model: data ? mapSupabaseModelRow(data as Record<string, unknown>) : null,
    };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      status: 503,
      error: "Supabase cloud database is not configured.",
      model: null,
    };
  }

  const local = readLocalModelsState(options?.devDir);
  return { ok: true, model: local.models.find((m) => m.id === id) ?? null };
}

export async function listCloudBuildingModels(
  projectId: string,
  buildingId: string,
  options?: CloudModelsStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  models: CloudBuildingModelRecord[];
}> {
  const pId = projectId.trim();
  const bId = buildingId.trim();
  if (!pId || !bId) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId and buildingId required.", models: [] };
  }

  const svc = resolveSupabase(options);
  if (svc) {
    const fields = "id,project_id,building_id,file_name,discipline,source_kind,storage_key,file_hash,size_bytes,version_tag,uploaded_by,updated_at_utc,is_active";
    const query = <Columns extends string>(columns: Columns) => svc.from("cloud_building_models")
      .select(columns).eq("project_id", pId).eq("building_id", bId).eq("is_active", true)
      .order("updated_at_utc", { ascending: false });
    const result = await query(`${fields},origin_offset_json` as const);
    const { data, error } = isMissingModelOriginOffset(result.error) ? await query(fields) : result;

    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to query cloud_building_models in Supabase: ${error.message}`,
        models: [],
      };
    }

    const models = (data ?? []).map((r) => mapSupabaseModelRow(r as Record<string, unknown>));
    return { ok: true, mode: "supabase", models };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured (local_dev fallback disabled).",
      models: [],
    };
  }

  const local = readLocalModelsState(options?.devDir);
  const models = local.models
    .filter((m) => m.isActive && m.projectId === pId && m.buildingId === bId)
    .sort((a, b) => Date.parse(b.updatedAtUtc) - Date.parse(a.updatedAtUtc))
    .map(attachPresignedDownload);

  return { ok: true, mode: "local_dev", models };
}

export async function upsertCloudBuildingModel(
  input: {
    id?: string;
    projectId: string;
    buildingId: string;
    fileName: string;
    discipline?: string;
    sourceKind?: "ifc" | "bimfrag";
    storageKey: string;
    fileHash?: string;
    sizeBytes?: number;
    versionTag?: string;
    uploadedBy?: string;
    replaceModelId?: string;
    replaceFileName?: string;
  },
  options?: CloudModelsStoreOptions
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  model?: CloudBuildingModelRecord;
  error?: string;
}> {
  const projectId = input.projectId.trim();
  const buildingId = input.buildingId.trim();
  const fileName = input.fileName.trim();
  const storageKey = input.storageKey.trim();
  if (!projectId || !buildingId || !fileName || !storageKey) {
    return { ok: false, mode: "local_dev", status: 400, error: "Missing required cloud model fields." };
  }

  const nowUtc = new Date().toISOString();
  const id = (
    input.id ||
    `cmod-${projectId}-${buildingId}-${fileName.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`
  ).slice(0, 120);
  const record: CloudBuildingModelRecord = attachPresignedDownload({
    id,
    projectId,
    buildingId,
    fileName,
    discipline: formatModelDisciplines(parseModelDisciplines(input.discipline)),
    sourceKind: input.sourceKind === "bimfrag" ? "bimfrag" : "ifc",
    storageKey,
    fileHash: (input.fileHash || "").trim(),
    sizeBytes: Number(input.sizeBytes ?? 0) || 0,
    versionTag: (input.versionTag || nowUtc.slice(0, 10)).trim(),
    uploadedBy: (input.uploadedBy || "Coordinator").trim(),
    updatedAtUtc: nowUtc,
    isActive: true,
  });

  const svc = resolveSupabase(options);
  if (svc) {
    const { error } = await svc.from("cloud_building_models").upsert(
      {
        id: record.id,
        project_id: record.projectId,
        building_id: record.buildingId,
        file_name: record.fileName,
        discipline: record.discipline,
        source_kind: record.sourceKind,
        storage_key: record.storageKey,
        file_hash: record.fileHash,
        size_bytes: record.sizeBytes,
        version_tag: record.versionTag,
        uploaded_by: record.uploadedBy,
        updated_at_utc: record.updatedAtUtc,
        is_active: true,
      },
      { onConflict: "project_id,building_id,file_name" }
    );
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to save cloud model metadata in Supabase: ${error.message}`,
      };
    }

    const repId = (input.replaceModelId || "").trim();
    const repFile = (input.replaceFileName || "").trim();
    if (repId && repId !== record.id) {
      await svc
        .from("cloud_building_models")
        .update({ is_active: false, updated_at_utc: nowUtc })
        .eq("project_id", projectId)
        .eq("building_id", buildingId)
        .eq("id", repId)
        .neq("id", record.id);
    }
    if (repFile && repFile.toLowerCase() !== fileName.toLowerCase()) {
      await svc
        .from("cloud_building_models")
        .update({ is_active: false, updated_at_utc: nowUtc })
        .eq("project_id", projectId)
        .eq("building_id", buildingId)
        .ilike("file_name", repFile)
        .neq("id", record.id);
    }

    return { ok: true, mode: "supabase", model: record };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured (local_dev fallback disabled).",
    };
  }

  const state = readLocalModelsState(options?.devDir);
  const idx = state.models.findIndex(
    (m) =>
      m.projectId === record.projectId &&
      m.buildingId === record.buildingId &&
      m.fileName.toLowerCase() === record.fileName.toLowerCase()
  );
  let activeRecord = record;
  if (idx >= 0) {
    activeRecord = { ...record, id: state.models[idx].id, originOffset: state.models[idx].originOffset };
    state.models[idx] = activeRecord;
  } else {
    state.models.push(record);
  }

  const repId = (input.replaceModelId || "").trim();
  const repFile = (input.replaceFileName || "").trim().toLowerCase();
  if (repId || repFile) {
    state.models = state.models.map((m) => {
      if (m.projectId !== projectId || m.buildingId !== buildingId) return m;
      if (m.id === activeRecord.id || m.fileName.toLowerCase() === fileName.toLowerCase()) {
        return m;
      }
      if ((repId && m.id === repId) || (repFile && m.fileName.toLowerCase() === repFile)) {
        return { ...m, isActive: false, updatedAtUtc: nowUtc };
      }
      return m;
    });
  }

  writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: true, mode: "local_dev", model: activeRecord };
}

export async function updateCloudModelOriginOffset(
  projectId: string, buildingId: string, modelId: string, originOffset: OriginOffset | null,
  options?: CloudModelsStoreOptions,
): Promise<{ ok: boolean; status?: number; error?: string }> {
  const updatedAtUtc = new Date().toISOString();
  const svc = resolveSupabase(options);
  if (svc) {
    const { data, error } = await svc.from("cloud_building_models")
      .update({ origin_offset_json: originOffset, updated_at_utc: updatedAtUtc })
      .eq("id", modelId).eq("project_id", projectId).eq("building_id", buildingId).eq("is_active", true)
      .select("id").maybeSingle();
    if (isMissingModelOriginOffset(error)) {
      return { ok: false, status: 409, error: "Model origin offsets require Supabase migration 013." };
    }
    if (error) return { ok: false, status: 502, error: "Could not save model origin offset." };
    return data ? { ok: true } : { ok: false, status: 404, error: "Cloud model not found." };
  }
  if (!canUseLocalDevStore(options)) {
    return { ok: false, status: 503, error: "Cloud database is not configured." };
  }
  const state = readLocalModelsState(options?.devDir);
  const model = state.models.find(row =>
    row.id === modelId && row.projectId === projectId && row.buildingId === buildingId && row.isActive);
  if (!model) return { ok: false, status: 404, error: "Cloud model not found." };
  model.originOffset = originOffset ?? undefined;
  model.updatedAtUtc = updatedAtUtc;
  writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: true };
}

export async function deactivateCloudBuildingModel(
  modelId: string,
  options?: CloudModelsStoreOptions
): Promise<{ ok: boolean; mode: "supabase" | "local_dev"; status?: number; error?: string }> {
  const id = modelId.trim();
  if (!id) return { ok: false, mode: "local_dev", status: 400, error: "Missing model id." };

  const svc = resolveSupabase(options);
  if (svc) {
    const { error } = await svc
      .from("cloud_building_models")
      .update({ is_active: false, updated_at_utc: new Date().toISOString() })
      .eq("id", id);
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to deactivate cloud model in Supabase: ${error.message}`,
      };
    }
    return { ok: true, mode: "supabase" };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured (local_dev fallback disabled).",
    };
  }

  const state = readLocalModelsState(options?.devDir);
  let changed = false;
  state.models = state.models.map((m) => {
    if (m.id !== id) return m;
    changed = true;
    return { ...m, isActive: false };
  });
  writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: changed, mode: "local_dev", status: changed ? 200 : 404 };
}

export async function deactivateCloudBuildingModelByFileName(
  projectId: string,
  buildingId: string,
  fileName: string,
  options?: CloudModelsStoreOptions
): Promise<{ ok: boolean; mode: "supabase" | "local_dev"; status?: number; error?: string }> {
  const pId = projectId.trim();
  const bId = buildingId.trim();
  const cleanFile = fileName.trim();
  if (!pId || !bId || !cleanFile) {
    return { ok: false, mode: "local_dev", status: 400, error: "projectId, buildingId, and fileName are required." };
  }

  const svc = resolveSupabase(options);
  if (svc) {
    const { error } = await svc
      .from("cloud_building_models")
      .update({ is_active: false, updated_at_utc: new Date().toISOString() })
      .eq("project_id", pId)
      .eq("building_id", bId)
      .ilike("file_name", cleanFile);
    if (error) {
      return {
        ok: false,
        mode: "supabase",
        status: 502,
        error: `Failed to deactivate cloud model in Supabase: ${error.message}`,
      };
    }
    return { ok: true, mode: "supabase" };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      mode: "supabase",
      status: 503,
      error: "Supabase cloud database is not configured (local_dev fallback disabled).",
    };
  }

  const state = readLocalModelsState(options?.devDir);
  let changed = false;
  state.models = state.models.map((m) => {
    if (m.projectId !== pId || m.buildingId !== bId) return m;
    if (m.fileName.toLowerCase() !== cleanFile.toLowerCase()) return m;
    changed = true;
    return { ...m, isActive: false };
  });
  if (changed) writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: changed, mode: "local_dev", status: changed ? 200 : 404 };
}
