import fs from "node:fs";
import path from "node:path";
import { createServiceSupabase } from "./supabase";
import { createR2PresignedUrl, isR2Configured } from "./r2-storage";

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
}

interface LocalCloudModelsState {
  models: CloudBuildingModelRecord[];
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

export async function listCloudBuildingModels(
  projectId: string,
  buildingId: string,
  options?: { devDir?: string; forceLocal?: boolean }
): Promise<{
  mode: "supabase" | "local_dev";
  models: CloudBuildingModelRecord[];
}> {
  const pId = projectId.trim();
  const bId = buildingId.trim();
  if (!pId || !bId) return { mode: "local_dev", models: [] };

  const svc = options?.forceLocal ? null : createServiceSupabase();
  if (svc) {
    const { data, error } = await svc
      .from("cloud_building_models")
      .select(
        "id,project_id,building_id,file_name,discipline,source_kind,storage_key,file_hash,size_bytes,version_tag,uploaded_by,updated_at_utc,is_active"
      )
      .eq("project_id", pId)
      .eq("building_id", bId)
      .eq("is_active", true)
      .order("updated_at_utc", { ascending: false });

    if (!error) {
      const models = (data ?? []).map((r) =>
        attachPresignedDownload({
          id: r.id,
          projectId: r.project_id,
          buildingId: r.building_id,
          fileName: r.file_name,
          discipline: r.discipline,
          sourceKind: (r.source_kind === "bimfrag" ? "bimfrag" : "ifc") as "ifc" | "bimfrag",
          storageKey: r.storage_key,
          fileHash: r.file_hash,
          sizeBytes: Number(r.size_bytes ?? 0),
          versionTag: r.version_tag,
          uploadedBy: r.uploaded_by,
          updatedAtUtc: r.updated_at_utc,
          isActive: Boolean(r.is_active),
        })
      );
      return { mode: "supabase", models };
    }
  }

  const local = readLocalModelsState(options?.devDir);
  const models = local.models
    .filter((m) => m.isActive && m.projectId === pId && m.buildingId === bId)
    .sort((a, b) => Date.parse(b.updatedAtUtc) - Date.parse(a.updatedAtUtc))
    .map(attachPresignedDownload);

  return { mode: "local_dev", models };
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
  },
  options?: { devDir?: string; forceLocal?: boolean }
): Promise<{
  ok: boolean;
  mode: "supabase" | "local_dev";
  model?: CloudBuildingModelRecord;
  error?: string;
}> {
  const projectId = input.projectId.trim();
  const buildingId = input.buildingId.trim();
  const fileName = input.fileName.trim();
  const storageKey = input.storageKey.trim();
  if (!projectId || !buildingId || !fileName || !storageKey) {
    return { ok: false, mode: "local_dev", error: "Missing required cloud model fields." };
  }

  const nowUtc = new Date().toISOString();
  const id = (input.id || `cmod-${projectId}-${buildingId}-${fileName.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`).slice(0, 120);
  const record: CloudBuildingModelRecord = attachPresignedDownload({
    id,
    projectId,
    buildingId,
    fileName,
    discipline: (input.discipline || "FEDERATED").trim(),
    sourceKind: input.sourceKind === "bimfrag" ? "bimfrag" : "ifc",
    storageKey,
    fileHash: (input.fileHash || "").trim(),
    sizeBytes: Number(input.sizeBytes ?? 0) || 0,
    versionTag: (input.versionTag || nowUtc.slice(0, 10)).trim(),
    uploadedBy: (input.uploadedBy || "Coordinator").trim(),
    updatedAtUtc: nowUtc,
    isActive: true,
  });

  const svc = options?.forceLocal ? null : createServiceSupabase();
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
    if (!error) {
      return { ok: true, mode: "supabase", model: record };
    }
  }

  const state = readLocalModelsState(options?.devDir);
  const idx = state.models.findIndex(
    (m) =>
      m.projectId === record.projectId &&
      m.buildingId === record.buildingId &&
      m.fileName.toLowerCase() === record.fileName.toLowerCase()
  );
  if (idx >= 0) {
    state.models[idx] = { ...record, id: state.models[idx].id };
  } else {
    state.models.push(record);
  }
  writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: true, mode: "local_dev", model: record };
}

export async function deactivateCloudBuildingModel(
  modelId: string,
  options?: { devDir?: string; forceLocal?: boolean }
): Promise<{ ok: boolean; mode: "supabase" | "local_dev" }> {
  const id = modelId.trim();
  if (!id) return { ok: false, mode: "local_dev" };

  const svc = options?.forceLocal ? null : createServiceSupabase();
  if (svc) {
    const { error } = await svc
      .from("cloud_building_models")
      .update({ is_active: false, updated_at_utc: new Date().toISOString() })
      .eq("id", id);
    if (!error) return { ok: true, mode: "supabase" };
  }

  const state = readLocalModelsState(options?.devDir);
  let changed = false;
  state.models = state.models.map((m) => {
    if (m.id !== id) return m;
    changed = true;
    return { ...m, isActive: false };
  });
  if (changed) writeLocalModelsStateAtomic(state, options?.devDir);
  return { ok: changed, mode: "local_dev" };
}
