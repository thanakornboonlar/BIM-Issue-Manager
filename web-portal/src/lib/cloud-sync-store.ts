import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { createServiceSupabase } from "./supabase";
import { createR2PresignedUrl, isR2Configured } from "./r2-storage";
import { isLocalDevFallbackAllowed } from "./server-auth";
import { saveBuildingIssueSummary } from "./cloud-workspace-store";
import type { BuildingIssueSummary } from "./types";

export class CloudStoreError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.name = "CloudStoreError";
    this.status = status;
  }
}

export interface CloudStoreOptions {
  devDir?: string;
  forceLocal?: boolean;
  supabaseOverride?: ReturnType<typeof createServiceSupabase>;
  allowLocalFallbackOverride?: boolean;
}

function resolveSupabase(options?: CloudStoreOptions) {
  if (options?.forceLocal) return null;
  if (options && "supabaseOverride" in options) {
    return options.supabaseOverride ?? null;
  }
  return createServiceSupabase();
}

function canUseLocalDevStore(options?: CloudStoreOptions): boolean {
  if (options?.forceLocal) return true;
  if (typeof options?.allowLocalFallbackOverride === "boolean") {
    return options.allowLocalFallbackOverride;
  }
  return isLocalDevFallbackAllowed();
}
import {
  buildConnectionCode,
  type CloudSyncActivityLog,
  type CloudSyncClientKind,
  type CloudSyncPackageItem,
  type CloudSyncTokenPublic,
} from "./cloud-sync-shared";

interface StoredTokenRecord extends CloudSyncTokenPublic {
  tokenHash: string;
}

interface LocalCloudSyncState {
  tokens: StoredTokenRecord[];
  packages: CloudSyncPackageItem[];
  logs: CloudSyncActivityLog[];
}

export interface CreatePairingTokenInput {
  projectId: string;
  buildingId: string;
  label?: string;
  createdBy?: string;
  originUrl?: string;
}

export interface PushCloudPackageInput {
  rawToken?: string;
  skipTokenCheck?: boolean;
  projectId: string;
  buildingId: string;
  sourceClient: CloudSyncClientKind;
  sourceHostApp?: string;
  sourceModelName?: string;
  actor?: string;
  issueCount?: number;
  afterCount?: number;
  summary?: string;
  packageId?: string;
  packageBase64?: string;
  storageProvider?: "r2" | "inline";
  storageKey?: string;
  byteSize?: number;
  issueSummary?: BuildingIssueSummary;
  isFullSnapshot?: boolean;
  stagedUpload?: boolean;
}

const MAX_LOCAL_PACKAGES = 80;
const MAX_LOCAL_LOGS = 120;

function resolveDevStoreDir(overrideDir?: string): string {
  if (overrideDir && overrideDir.trim()) return overrideDir.trim();
  if (process.env.CLOUD_SYNC_DEV_DIR && process.env.CLOUD_SYNC_DEV_DIR.trim()) {
    return process.env.CLOUD_SYNC_DEV_DIR.trim();
  }
  return path.join(process.cwd(), ".cloud-sync-dev");
}

function getStateFilePath(devDir: string): string {
  return path.join(devDir, "cloud-sync-state.json");
}

function sha256Hex(raw: string): string {
  return crypto.createHash("sha256").update(raw, "utf8").digest("hex");
}

function readLocalState(devDir: string): LocalCloudSyncState {
  const filePath = getStateFilePath(devDir);
  if (!fs.existsSync(filePath)) {
    return { tokens: [], packages: [], logs: [] };
  }
  try {
    const raw = fs.readFileSync(filePath, "utf8");
    const parsed = JSON.parse(raw) as Partial<LocalCloudSyncState>;
    return {
      tokens: Array.isArray(parsed.tokens) ? parsed.tokens : [],
      packages: Array.isArray(parsed.packages) ? parsed.packages : [],
      logs: Array.isArray(parsed.logs) ? parsed.logs : [],
    };
  } catch {
    return { tokens: [], packages: [], logs: [] };
  }
}

function writeLocalStateAtomic(devDir: string, state: LocalCloudSyncState): void {
  fs.mkdirSync(devDir, { recursive: true });
  const filePath = getStateFilePath(devDir);
  const tmpPath = `${filePath}.tmp-${process.pid}-${Date.now()}`;
  fs.writeFileSync(tmpPath, JSON.stringify(state, null, 2), "utf8");
  fs.renameSync(tmpPath, filePath);
}

function toPublicToken(t: StoredTokenRecord): CloudSyncTokenPublic {
  return {
    id: t.id,
    projectId: t.projectId,
    buildingId: t.buildingId,
    label: t.label,
    tokenPrefix: t.tokenPrefix,
    createdBy: t.createdBy,
    createdAtUtc: t.createdAtUtc,
    lastUsedAtUtc: t.lastUsedAtUtc,
    isActive: t.isActive,
  };
}

export async function createPairingToken(
  input: CreatePairingTokenInput,
  options?: CloudStoreOptions
): Promise<{
  mode: "supabase" | "local_dev";
  token: CloudSyncTokenPublic;
  rawToken: string;
  connectionCode: string;
}> {
  const projectId = input.projectId.trim();
  const buildingId = input.buildingId.trim();
  const label = (input.label || "Navisworks Coordinator").trim();
  const createdBy = (input.createdBy || "Coordinator").trim();
  const nowUtc = new Date().toISOString();
  const id = `tok-${Date.now()}-${crypto.randomBytes(3).toString("hex")}`;
  const rawToken = `bimsync_live_${crypto.randomBytes(16).toString("hex")}`;
  const tokenHash = sha256Hex(rawToken);
  const tokenPrefix = `${rawToken.slice(0, 17)}...`;
  const apiBaseUrl = (input.originUrl || "http://localhost:3000").trim();
  const connectionCode = buildConnectionCode({
    apiBaseUrl,
    projectId,
    buildingId,
    token: rawToken,
  });

  const svc = resolveSupabase(options);
  if (svc) {
    const { error } = await svc.from("cloud_sync_tokens").insert({
      id,
      project_id: projectId,
      building_id: buildingId,
      label,
      token_hash: tokenHash,
      token_prefix: tokenPrefix,
      created_by: createdBy,
      created_at_utc: nowUtc,
      last_used_at_utc: null,
      is_active: true,
    });
    if (error) {
      throw new CloudStoreError(502, `Failed to persist pairing token in Supabase: ${error.message}`);
    }
    return {
      mode: "supabase",
      token: {
        id,
        projectId,
        buildingId,
        label,
        tokenPrefix,
        createdBy,
        createdAtUtc: nowUtc,
        lastUsedAtUtc: null,
        isActive: true,
      },
      rawToken,
      connectionCode,
    };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  const record: StoredTokenRecord = {
    id,
    projectId,
    buildingId,
    label,
    tokenPrefix,
    tokenHash,
    createdBy,
    createdAtUtc: nowUtc,
    lastUsedAtUtc: null,
    isActive: true,
  };
  state.tokens.unshift(record);
  writeLocalStateAtomic(devDir, state);
  return {
    mode: "local_dev",
    token: toPublicToken(record),
    rawToken,
    connectionCode,
  };
}

export async function getPairingTokenById(
  tokenId: string,
  options?: CloudStoreOptions
): Promise<CloudSyncTokenPublic | null> {
  const id = tokenId.trim();
  if (!id) return null;

  const svc = resolveSupabase(options);
  if (svc) {
    const { data, error } = await svc
      .from("cloud_sync_tokens")
      .select("id,project_id,building_id,label,token_prefix,created_by,created_at_utc,last_used_at_utc,is_active")
      .eq("id", id)
      .maybeSingle();
    if (error) {
      throw new CloudStoreError(502, `Failed to look up pairing token: ${error.message}`);
    }
    if (!data) return null;
    return {
      id: data.id,
      projectId: data.project_id,
      buildingId: data.building_id,
      label: data.label,
      tokenPrefix: data.token_prefix,
      createdBy: data.created_by,
      createdAtUtc: data.created_at_utc,
      lastUsedAtUtc: data.last_used_at_utc,
      isActive: data.is_active,
    };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  const found = state.tokens.find((t) => t.id === id);
  return found ? toPublicToken(found) : null;
}

export async function listPairingTokensAndLogs(
  projectId: string,
  buildingId: string,
  options?: CloudStoreOptions
): Promise<{
  mode: "supabase" | "local_dev";
  tokens: CloudSyncTokenPublic[];
  logs: CloudSyncActivityLog[];
}> {
  const pId = projectId.trim();
  const bId = buildingId.trim();
  const svc = resolveSupabase(options);
  if (svc) {
    const [tokRes, logRes] = await Promise.all([
      svc
        .from("cloud_sync_tokens")
        .select("id,project_id,building_id,label,token_prefix,created_by,created_at_utc,last_used_at_utc,is_active")
        .eq("project_id", pId)
        .eq("building_id", bId)
        .order("created_at_utc", { ascending: false }),
      svc
        .from("cloud_sync_logs")
        .select("id,project_id,building_id,direction,actor,source_host_app,issue_count,summary,occurred_at_utc")
        .eq("project_id", pId)
        .eq("building_id", bId)
        .order("occurred_at_utc", { ascending: false })
        .limit(25),
    ]);
    if (tokRes.error || logRes.error) {
      throw new CloudStoreError(
        502,
        `Failed to query Supabase Cloud Sync tokens/logs: ${(tokRes.error || logRes.error)?.message}`
      );
    }
    return {
      mode: "supabase",
      tokens: (tokRes.data ?? []).map((r) => ({
        id: r.id,
        projectId: r.project_id,
        buildingId: r.building_id,
        label: r.label,
        tokenPrefix: r.token_prefix,
        createdBy: r.created_by,
        createdAtUtc: r.created_at_utc,
        lastUsedAtUtc: r.last_used_at_utc,
        isActive: r.is_active,
      })),
      logs: (logRes.data ?? []).map((r) => ({
        id: r.id,
        projectId: r.project_id,
        buildingId: r.building_id,
        direction: r.direction as "navis_to_web" | "web_to_navis",
        actor: r.actor,
        sourceHostApp: r.source_host_app,
        issueCount: r.issue_count,
        summary: r.summary,
        occurredAtUtc: r.occurred_at_utc,
      })),
    };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  return {
    mode: "local_dev",
    tokens: state.tokens
      .filter((t) => t.projectId === pId && t.buildingId === bId)
      .map(toPublicToken),
    logs: state.logs
      .filter((l) => l.projectId === pId && l.buildingId === bId)
      .slice(0, 25),
  };
}

export async function revokePairingToken(
  tokenId: string,
  options?: CloudStoreOptions
): Promise<{ ok: boolean; mode: "supabase" | "local_dev" }> {
  const id = tokenId.trim();
  const svc = resolveSupabase(options);
  if (svc) {
    const { error } = await svc.from("cloud_sync_tokens").update({ is_active: false }).eq("id", id);
    if (error) {
      throw new CloudStoreError(502, `Failed to revoke pairing token in Supabase: ${error.message}`);
    }
    return { ok: true, mode: "supabase" };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  let found = false;
  state.tokens = state.tokens.map((t) => {
    if (t.id !== id) return t;
    found = true;
    return { ...t, isActive: false };
  });
  if (found) writeLocalStateAtomic(devDir, state);
  return { ok: found, mode: "local_dev" };
}

export async function verifyPairingToken(
  rawToken: string,
  expectedProjectId?: string,
  expectedBuildingId?: string,
  options?: CloudStoreOptions
): Promise<{
  mode: "supabase" | "local_dev";
  token: CloudSyncTokenPublic;
} | null> {
  const clean = (rawToken || "").trim();
  if (!clean) return null;
  const hash = sha256Hex(clean);
  const nowUtc = new Date().toISOString();

  const svc = resolveSupabase(options);
  if (svc) {
    const { data, error } = await svc
      .from("cloud_sync_tokens")
      .select("id,project_id,building_id,label,token_prefix,created_by,created_at_utc,last_used_at_utc,is_active")
      .eq("token_hash", hash)
      .eq("is_active", true)
      .maybeSingle();

    if (error) {
      throw new CloudStoreError(502, `Failed to verify pairing token in Supabase: ${error.message}`);
    }
    if (!data) {
      return null;
    }
    if (expectedProjectId && data.project_id !== expectedProjectId) return null;
    if (expectedBuildingId && data.building_id !== expectedBuildingId) return null;
    await svc.from("cloud_sync_tokens").update({ last_used_at_utc: nowUtc }).eq("id", data.id);
    return {
      mode: "supabase",
      token: {
        id: data.id,
        projectId: data.project_id,
        buildingId: data.building_id,
        label: data.label,
        tokenPrefix: data.token_prefix,
        createdBy: data.created_by,
        createdAtUtc: data.created_at_utc,
        lastUsedAtUtc: nowUtc,
        isActive: data.is_active,
      },
    };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  const match = state.tokens.find((t) => t.tokenHash === hash && t.isActive);
  if (!match) return null;
  if (expectedProjectId && match.projectId !== expectedProjectId) return null;
  if (expectedBuildingId && match.buildingId !== expectedBuildingId) return null;

  match.lastUsedAtUtc = nowUtc;
  writeLocalStateAtomic(devDir, state);
  return {
    mode: "local_dev",
    token: toPublicToken(match),
  };
}

export async function pushCloudSyncPackage(
  input: PushCloudPackageInput,
  options?: CloudStoreOptions
): Promise<
  | { ok: true; mode: "supabase" | "local_dev"; packageId: string; createdAtUtc: string; storageProvider: "r2" | "inline"; reusedExisting?: true }
  | { ok: false; error: string; status: number }
> {
  const projectId = input.projectId.trim();
  const buildingId = input.buildingId.trim();
  const cleanStorageKey = (input.storageKey || "").trim();
  const cleanBase64 = (input.packageBase64 || "").trim();
  const storageProvider: "r2" | "inline" =
    input.storageProvider === "r2" && cleanStorageKey ? "r2" : "inline";

  if (!projectId || !buildingId || (storageProvider === "inline" && !cleanBase64)) {
    return {
      ok: false,
      error: "projectId, buildingId, and either storageKey (r2) or packageBase64 are required.",
      status: 400,
    };
  }

  if (!input.skipTokenCheck) {
    const auth = await verifyPairingToken(input.rawToken || "", projectId, buildingId, options);
    if (!auth) {
      return { ok: false, error: "Invalid or revoked Cloud Sync token.", status: 401 };
    }
  }

  const nowUtc = new Date().toISOString();
  const packageId = (input.packageId || `pkg-${Date.now()}-${crypto.randomBytes(3).toString("hex")}`).trim();
  const direction = input.sourceClient === "web" ? "web_to_navis" : "navis_to_web";
  const logId = `log-${Date.now()}-${crypto.randomBytes(3).toString("hex")}`;
  const actor = (input.actor || (input.sourceClient === "web" ? "Web Modeler" : "BIM Coordinator")).trim();
  const sourceHostApp = (input.sourceHostApp || input.sourceClient).trim();
  const sourceModelName = (input.sourceModelName || "").trim();
  const issueCount = Number(input.issueCount ?? 0) || 0;
  const afterCount = Number(input.afterCount ?? 0) || 0;
  const byteSize =
    Number(input.byteSize ?? 0) ||
    (cleanBase64 ? Math.floor((cleanBase64.length * 3) / 4) : 0);
  const summary = (input.summary || `${issueCount} issue(s) synced via ${sourceHostApp}`).trim();

  const svc = resolveSupabase(options);
  if (svc) {
    const packageRow = {
      package_id: packageId,
      project_id: projectId,
      building_id: buildingId,
      source_client: input.sourceClient,
      source_host_app: sourceHostApp,
      source_model_name: sourceModelName,
      actor,
      issue_count: issueCount,
      after_count: afterCount,
      summary,
      package_base64: storageProvider === "r2" ? "" : cleanBase64,
      storage_provider: storageProvider,
      storage_key: storageProvider === "r2" ? cleanStorageKey : null,
      byte_size: byteSize,
      created_at_utc: nowUtc,
    };
    const savePackage = (row: typeof packageRow & { is_full_snapshot?: boolean }) => input.stagedUpload
      ? svc.from("cloud_sync_packages").insert(row)
      : svc.from("cloud_sync_packages").upsert(row);
    let pkgRes = await savePackage({
      ...packageRow,
      ...(typeof input.isFullSnapshot === "boolean" ? { is_full_snapshot: input.isFullSnapshot } : {}),
    });
    if (pkgRes.error && typeof input.isFullSnapshot === "boolean" && /is_full_snapshot/i.test(pkgRes.error.message)) {
      pkgRes = await savePackage(packageRow);
    }
    if (
      pkgRes.error &&
      storageProvider === "inline" &&
      cleanBase64 &&
      /column|schema cache/i.test(pkgRes.error.message || "")
    ) {
      // Narrow backward-compat fallback only when DB hasn't run migration 005 yet
      pkgRes = await svc.from("cloud_sync_packages").upsert({
        package_id: packageId,
        project_id: projectId,
        building_id: buildingId,
        source_client: input.sourceClient,
        source_host_app: sourceHostApp,
        source_model_name: sourceModelName,
        actor,
        issue_count: issueCount,
        after_count: afterCount,
        summary,
        package_base64: cleanBase64,
        created_at_utc: nowUtc,
      });
    }
    if (pkgRes.error) {
      if (input.stagedUpload && pkgRes.error.code === "23505") {
        const { data, error } = await svc.from("cloud_sync_packages").select("created_at_utc,storage_provider")
          .eq("package_id", packageId).eq("project_id", projectId).eq("building_id", buildingId).maybeSingle();
        if (error) return { ok: false, status: 502, error: "Could not check the existing Cloud Sync package." };
        if (!data) return { ok: false, status: 409, error: "Cloud Sync package ID is already in use." };
        return { ok: true, mode: "supabase", packageId, createdAtUtc: data.created_at_utc,
          storageProvider: data.storage_provider === "r2" ? "r2" : "inline", reusedExisting: true };
      }
      return {
        ok: false,
        status: 502,
        error: `Failed to save Cloud Sync package in Supabase: ${pkgRes.error.message}`,
      };
    }

    const logRes = await svc.from("cloud_sync_logs").insert({
      id: logId,
      project_id: projectId,
      building_id: buildingId,
      direction,
      actor,
      source_host_app: sourceHostApp,
      issue_count: issueCount,
      summary,
      occurred_at_utc: nowUtc,
    });
    if (logRes.error) {
      return {
        ok: false,
        status: 502,
        error: `Package saved, but failed to append Cloud Sync log in Supabase: ${logRes.error.message}`,
      };
    }
    if (input.issueSummary) {
      await saveBuildingIssueSummary(
        projectId,
        buildingId,
        {
          ...input.issueSummary,
          lastPackageId: packageId,
          lastSyncUtc: nowUtc,
          ...(sourceModelName ? { sourceModelName } : {}),
          ...(sourceHostApp ? { sourceHostApp } : {}),
        },
        options
      );
    }
    return { ok: true, mode: "supabase", packageId, createdAtUtc: nowUtc, storageProvider };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      status: 503,
      error: "Supabase cloud database is not configured (local_dev fallback disabled).",
    };
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  const pkgItem: CloudSyncPackageItem = {
    packageId,
    projectId,
    buildingId,
    sourceClient: input.sourceClient,
    sourceHostApp,
    sourceModelName,
    actor,
    issueCount,
    afterCount,
    summary,
    packageBase64: storageProvider === "r2" ? "" : cleanBase64,
    storageProvider,
    ...(storageProvider === "r2" ? { storageKey: cleanStorageKey } : {}),
    byteSize,
    createdAtUtc: nowUtc,
  };
  const existingIdx = state.packages.findIndex((p) => p.packageId === packageId);
  if (existingIdx >= 0) {
    if (input.stagedUpload) {
      const existing = state.packages[existingIdx];
      if (existing.projectId !== projectId || existing.buildingId !== buildingId) {
        return { ok: false, status: 409, error: "Cloud Sync package ID is already in use." };
      }
      return { ok: true, mode: "local_dev", packageId, createdAtUtc: existing.createdAtUtc,
        storageProvider: existing.storageProvider ?? "inline", reusedExisting: true };
    }
    state.packages[existingIdx] = pkgItem;
  } else {
    state.packages.push(pkgItem);
  }
  if (state.packages.length > MAX_LOCAL_PACKAGES) {
    state.packages = state.packages.slice(state.packages.length - MAX_LOCAL_PACKAGES);
  }

  state.logs.unshift({
    id: logId,
    projectId,
    buildingId,
    direction,
    actor,
    sourceHostApp,
    issueCount,
    summary,
    occurredAtUtc: nowUtc,
  });
  if (state.logs.length > MAX_LOCAL_LOGS) {
    state.logs = state.logs.slice(0, MAX_LOCAL_LOGS);
  }

  writeLocalStateAtomic(devDir, state);
  if (input.issueSummary) {
    await saveBuildingIssueSummary(
      projectId,
      buildingId,
      {
        ...input.issueSummary,
        lastPackageId: packageId,
        lastSyncUtc: nowUtc,
        ...(sourceModelName ? { sourceModelName } : {}),
        ...(sourceHostApp ? { sourceHostApp } : {}),
      },
      options
    );
  }
  return { ok: true, mode: "local_dev", packageId, createdAtUtc: nowUtc, storageProvider };
}

export async function pullCloudSyncPackages(
  params: {
    projectId: string;
    buildingId: string;
    sinceUtc?: string;
    excludeClient?: CloudSyncClientKind;
  },
  options?: CloudStoreOptions
): Promise<{
  mode: "supabase" | "local_dev";
  serverTimeUtc: string;
  packages: CloudSyncPackageItem[];
  logs: CloudSyncActivityLog[];
}> {
  const projectId = params.projectId.trim();
  const buildingId = params.buildingId.trim();
  const sinceMs = params.sinceUtc ? Date.parse(params.sinceUtc) : Number.NaN;
  const serverTimeUtc = new Date().toISOString();

  const svc = resolveSupabase(options);
  if (svc) {
    const buildPkgQuery = (withStorageCols: boolean) => {
      const cols = withStorageCols
        ? "package_id,project_id,building_id,source_client,source_host_app,source_model_name,actor,issue_count,after_count,summary,storage_provider,storage_key,byte_size,created_at_utc"
        : "package_id,project_id,building_id,source_client,source_host_app,source_model_name,actor,issue_count,after_count,summary,package_base64,created_at_utc";
      let q = svc
        .from("cloud_sync_packages")
        .select(cols)
        .eq("project_id", projectId)
        .eq("building_id", buildingId)
        .order("created_at_utc", { ascending: true });
      if (params.sinceUtc && Number.isFinite(sinceMs)) {
        q = q.gt("created_at_utc", params.sinceUtc);
      }
      if (params.excludeClient) {
        q = q.neq("source_client", params.excludeClient);
      }
      return q;
    };

    const [pkgResInitial, logRes] = await Promise.all([
      buildPkgQuery(true),
      svc
        .from("cloud_sync_logs")
        .select("id,project_id,building_id,direction,actor,source_host_app,issue_count,summary,occurred_at_utc")
        .eq("project_id", projectId)
        .eq("building_id", buildingId)
        .order("occurred_at_utc", { ascending: false })
        .limit(20),
    ]);
    const legacyStorageSchema = Boolean(pkgResInitial.error && /column|schema cache/i.test(pkgResInitial.error.message || ""));
    const pkgRes = legacyStorageSchema ? await buildPkgQuery(false) : pkgResInitial;

    if (pkgRes.error || logRes.error) {
      throw new CloudStoreError(
        502,
        `Failed to query Supabase Cloud Sync packages: ${(pkgRes.error || logRes.error)?.message}`
      );
    }

    const r2Ready = isR2Configured();
    type RawPkgRow = {
      package_id: string;
      project_id: string;
      building_id: string;
      source_client: string;
      source_host_app: string;
      source_model_name: string;
      actor: string;
      issue_count: number;
      after_count: number;
      summary: string;
      package_base64?: string;
      storage_provider?: string;
      storage_key?: string | null;
      byte_size?: number | null;
      created_at_utc: string;
    };
    const rows = (pkgRes.data ?? []) as unknown as RawPkgRow[];
    const inlineBodies = new Map<string, string>();
    if (!legacyStorageSchema) {
      const inlineIds = rows.filter((row) => row.storage_provider !== "r2" || !row.storage_key).map((row) => row.package_id);
      for (let i = 0; i < inlineIds.length; i += 50) {
        const { data, error } = await svc.from("cloud_sync_packages").select("package_id,package_base64")
          .eq("project_id", projectId).eq("building_id", buildingId).in("package_id", inlineIds.slice(i, i + 50));
        if (error) throw new CloudStoreError(502, "Failed to load inline Cloud Sync package payloads.");
        for (const item of data) inlineBodies.set(item.package_id, item.package_base64);
      }
    }
    return {
      mode: "supabase",
      serverTimeUtc,
      packages: rows.map((r) => {
        const sp = r.storage_provider === "r2" && r.storage_key ? "r2" : "inline";
        const dlUrl =
          sp === "r2" && r.storage_key && r2Ready
            ? createR2PresignedUrl({
                method: "GET",
                key: r.storage_key,
                expiresInSeconds: 900,
              }) ?? undefined
            : undefined;
        return {
          packageId: r.package_id,
          projectId: r.project_id,
          buildingId: r.building_id,
          sourceClient: r.source_client as CloudSyncClientKind,
          sourceHostApp: r.source_host_app,
          sourceModelName: r.source_model_name,
          actor: r.actor,
          issueCount: r.issue_count,
          afterCount: r.after_count,
          summary: r.summary,
          packageBase64: r.package_base64 || inlineBodies.get(r.package_id) || "",
          storageProvider: sp,
          ...(r.storage_key ? { storageKey: r.storage_key } : {}),
          ...(typeof r.byte_size === "number" ? { byteSize: r.byte_size } : {}),
          ...(dlUrl ? { downloadUrl: dlUrl } : {}),
          createdAtUtc: r.created_at_utc,
        };
      }),
      logs: (logRes.data ?? []).map((r) => ({
        id: r.id,
        projectId: r.project_id,
        buildingId: r.building_id,
        direction: r.direction as "navis_to_web" | "web_to_navis",
        actor: r.actor,
        sourceHostApp: r.source_host_app,
        issueCount: r.issue_count,
        summary: r.summary,
        occurredAtUtc: r.occurred_at_utc,
      })),
    };
  }

  if (!canUseLocalDevStore(options)) {
    throw new CloudStoreError(503, "Supabase cloud database is not configured.");
  }

  const devDir = resolveDevStoreDir(options?.devDir);
  const state = readLocalState(devDir);
  const r2Ready = isR2Configured();
  const packages = state.packages
    .filter((p) => {
      if (p.projectId !== projectId || p.buildingId !== buildingId) return false;
      if (params.excludeClient && p.sourceClient === params.excludeClient) return false;
      if (Number.isFinite(sinceMs)) {
        const pkgMs = Date.parse(p.createdAtUtc);
        if (!Number.isFinite(pkgMs) || pkgMs <= sinceMs) return false;
      }
      return true;
    })
    .sort((a, b) => Date.parse(a.createdAtUtc) - Date.parse(b.createdAtUtc))
    .map((p) => {
      if (p.storageProvider === "r2" && p.storageKey && r2Ready) {
        const dlUrl = createR2PresignedUrl({
          method: "GET",
          key: p.storageKey,
          expiresInSeconds: 900,
        });
        return dlUrl ? { ...p, downloadUrl: dlUrl } : p;
      }
      return p;
    });

  const logs = state.logs
    .filter((l) => l.projectId === projectId && l.buildingId === buildingId)
    .slice(0, 20);

  return {
    mode: "local_dev",
    serverTimeUtc,
    packages,
    logs,
  };
}
