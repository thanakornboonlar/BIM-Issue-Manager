import type { LocalDbKeyValueAdapter } from "./local-db";
import { stripInlineMediaDataUrls } from "./issue-snapshot-merge";
import type {
  BimIssueModel,
  BuildingIssueSummary,
  BuildingWorkspace,
  SyncImportSummary,
  TeamMemberModel,
} from "./types";

export const BUILDING_ISSUES_DB_NAME = "bim-building-issues-cache";
export const BUILDING_ISSUES_DB_VERSION = 2;
export const BUILDING_ISSUES_STORE = "buildings";
export const BUILDING_CACHE_SCHEMA_VERSION = 2;

export interface CachedBuildingIssuesRecord {
  schemaVersion: typeof BUILDING_CACHE_SCHEMA_VERSION;
  projectId: string;
  buildingId: string;
  savedAtUtc: string;
  lastPullUtc: string;
  seenPackageIds: string[];
  legacyTombstoneIds?: string[];
  revision?: number;
  watermarkPackageId?: string;
  mediaExpiresAtUtc?: string;
  issues: BimIssueModel[];
  lastSync: SyncImportSummary | null;
  teamMembers?: TeamMemberModel[];
  issueSummary: BuildingIssueSummary;
}

/**
 * Computes compact project/building card issue statistics from loaded issues.
 */
export function computeBuildingIssueSummary(
  issues: BimIssueModel[],
  meta?: {
    lastPackageId?: string;
    lastSyncUtc?: string;
    sourceModelName?: string;
    sourceHostApp?: string;
  }
): BuildingIssueSummary {
  const totalIssues = issues.length;
  let closedIssues = 0;
  for (const iss of issues) {
    if (iss.status === "Closed") closedIssues++;
  }
  const openIssues = totalIssues - closedIssues;
  return {
    totalIssues,
    openIssues,
    closedIssues,
    ...(meta?.lastPackageId ? { lastPackageId: meta.lastPackageId } : {}),
    ...(meta?.lastSyncUtc ? { lastSyncUtc: meta.lastSyncUtc } : {}),
    ...(meta?.sourceModelName ? { sourceModelName: meta.sourceModelName } : {}),
    ...(meta?.sourceHostApp ? { sourceHostApp: meta.sourceHostApp } : {}),
  };
}

/**
 * Resolves exact or fallback issue counts for Hub / Building Selector cards
 * without forcing full `.bimsync` archive download when server summary exists.
 */
export function resolveBuildingIssueCounts(building: BuildingWorkspace): {
  totalIssues: number;
  openIssues: number;
  closedIssues: number;
  hasLoadedIssues: boolean;
  isExactSummary: boolean;
} {
  if (building.issues.length > 0) {
    let closedIssues = 0;
    for (const iss of building.issues) {
      if (iss.status === "Closed") closedIssues++;
    }
    const totalIssues = building.issues.length;
    return {
      totalIssues,
      openIssues: totalIssues - closedIssues,
      closedIssues,
      hasLoadedIssues: true,
      isExactSummary: true,
    };
  }

  const sum = building.issueSummary;
  if (
    sum &&
    Number.isFinite(sum.totalIssues) &&
    sum.totalIssues >= 0 &&
    Number.isFinite(sum.openIssues) &&
    Number.isFinite(sum.closedIssues)
  ) {
    return {
      totalIssues: sum.totalIssues,
      openIssues: sum.openIssues,
      closedIssues: sum.closedIssues,
      hasLoadedIssues: false,
      isExactSummary: true,
    };
  }

  const fallbackTotal = Number(building.latestCloudPackageIssueCount ?? 0);
  if (Number.isFinite(fallbackTotal) && fallbackTotal > 0) {
    return {
      totalIssues: fallbackTotal,
      openIssues: fallbackTotal,
      closedIssues: 0,
      hasLoadedIssues: false,
      isExactSummary: false,
    };
  }

  return {
    totalIssues: 0,
    openIssues: 0,
    closedIssues: 0,
    hasLoadedIssues: false,
    isExactSummary: true,
  };
}

/**
 * Checks whether a building's persisted `issueSummary` matches the latest cloud package.
 */
export function isBuildingSummaryFresh(building: BuildingWorkspace): boolean {
  if (!building.latestCloudPackageId) return true;
  return Boolean(
    building.issueSummary &&
      building.issueSummary.lastPackageId === building.latestCloudPackageId
  );
}

/**
 * Runs async workers over `items` with a bounded concurrency pool while preserving input order.
 */
export async function mapWithConcurrency<T, R>(
  items: T[],
  concurrency: number,
  worker: (item: T, index: number) => Promise<R>
): Promise<R[]> {
  if (items.length === 0) return [];
  const limit = Math.max(1, Math.min(Math.floor(concurrency) || 1, items.length));
  const results = new Array<R>(items.length);
  let cursor = 0;

  const runWorker = async () => {
    while (true) {
      const idx = cursor++;
      if (idx >= items.length) break;
      results[idx] = await worker(items[idx], idx);
    }
  };

  await Promise.all(Array.from({ length: limit }, () => runWorker()));
  return results;
}

function openBuildingIssuesDb(): Promise<IDBDatabase | null> {
  if (typeof indexedDB === "undefined") return Promise.resolve(null);
  return new Promise((resolve) => {
    try {
      const req = indexedDB.open(BUILDING_ISSUES_DB_NAME, BUILDING_ISSUES_DB_VERSION);
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains(BUILDING_ISSUES_STORE)) {
          db.createObjectStore(BUILDING_ISSUES_STORE);
        } else {
          req.transaction?.objectStore(BUILDING_ISSUES_STORE).clear();
        }
      };
      req.onsuccess = () => {
        req.result.onversionchange = () => req.result.close();
        resolve(req.result);
      };
      req.onblocked = () => resolve(null);
      req.onerror = () => resolve(null);
    } catch {
      resolve(null);
    }
  });
}

function createBuildingIssuesIndexedDbAdapter(): LocalDbKeyValueAdapter {
  return {
    get: async (key: string) => {
      const db = await openBuildingIssuesDb();
      if (!db) return null;
      return new Promise((resolve) => {
        try {
          const tx = db.transaction(BUILDING_ISSUES_STORE, "readonly");
          const req = tx.objectStore(BUILDING_ISSUES_STORE).get(key);
          req.onsuccess = () => resolve(req.result ?? null);
          req.onerror = () => resolve(null);
        } catch {
          resolve(null);
        }
      });
    },
    set: async (key: string, value: unknown) => {
      const db = await openBuildingIssuesDb();
      if (!db) return;
      await new Promise<void>((resolve, reject) => {
        try {
          const tx = db.transaction(BUILDING_ISSUES_STORE, "readwrite");
          tx.objectStore(BUILDING_ISSUES_STORE).put(value, key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error ?? new Error("IndexedDB write error"));
        } catch (err) {
          reject(err);
        }
      });
    },
    delete: async (key: string) => {
      const db = await openBuildingIssuesDb();
      if (!db) return;
      await new Promise<void>((resolve) => {
        try {
          const tx = db.transaction(BUILDING_ISSUES_STORE, "readwrite");
          tx.objectStore(BUILDING_ISSUES_STORE).delete(key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => resolve();
        } catch {
          resolve();
        }
      });
    },
  };
}

const defaultBuildingCacheAdapter = createBuildingIssuesIndexedDbAdapter();

function validateCachedRecord(raw: unknown): CachedBuildingIssuesRecord | null {
  if (!raw || typeof raw !== "object") return null;
  const obj = raw as Record<string, unknown>;
  if (obj.schemaVersion !== BUILDING_CACHE_SCHEMA_VERSION) return null;
  if (typeof obj.buildingId !== "string" || !obj.buildingId.trim()) return null;
  if (typeof obj.projectId !== "string" || !obj.projectId.trim()) return null;
  if (!Array.isArray(obj.issues)) return null;
  const rawSummary = obj.issueSummary as Partial<BuildingIssueSummary> | undefined;
  const summary: BuildingIssueSummary =
    rawSummary &&
    typeof rawSummary === "object" &&
    Number.isFinite(Number(rawSummary.totalIssues))
      ? {
          totalIssues: Number(rawSummary.totalIssues),
          openIssues: Number(rawSummary.openIssues ?? 0),
          closedIssues: Number(rawSummary.closedIssues ?? 0),
          ...(rawSummary.lastPackageId ? { lastPackageId: String(rawSummary.lastPackageId) } : {}),
          ...(rawSummary.lastSyncUtc ? { lastSyncUtc: String(rawSummary.lastSyncUtc) } : {}),
          ...(rawSummary.sourceModelName ? { sourceModelName: String(rawSummary.sourceModelName) } : {}),
          ...(rawSummary.sourceHostApp ? { sourceHostApp: String(rawSummary.sourceHostApp) } : {}),
        }
      : computeBuildingIssueSummary(obj.issues as BimIssueModel[]);

  return {
    schemaVersion: BUILDING_CACHE_SCHEMA_VERSION,
    projectId: obj.projectId,
    buildingId: obj.buildingId,
    savedAtUtc: typeof obj.savedAtUtc === "string" ? obj.savedAtUtc : new Date().toISOString(),
    lastPullUtc: typeof obj.lastPullUtc === "string" ? obj.lastPullUtc : "",
    seenPackageIds: Array.isArray(obj.seenPackageIds)
      ? obj.seenPackageIds.map((x) => String(x)).filter(Boolean)
      : [],
    issues: obj.issues as BimIssueModel[],
    ...(Array.isArray(obj.legacyTombstoneIds) ? { legacyTombstoneIds: obj.legacyTombstoneIds.map(String) } : {}),
    ...(typeof obj.revision === "number" && Number.isSafeInteger(obj.revision) ? { revision: obj.revision } : {}),
    ...(typeof obj.watermarkPackageId === "string" ? { watermarkPackageId: obj.watermarkPackageId } : {}),
    ...(typeof obj.mediaExpiresAtUtc === "string" ? { mediaExpiresAtUtc: obj.mediaExpiresAtUtc } : {}),
    lastSync: (obj.lastSync as SyncImportSummary | null) ?? null,
    ...(Array.isArray(obj.teamMembers) ? { teamMembers: obj.teamMembers as TeamMemberModel[] } : {}),
    issueSummary: summary,
  };
}

export async function loadCachedBuildingIssues(
  buildingId: string,
  adapter: LocalDbKeyValueAdapter = defaultBuildingCacheAdapter
): Promise<CachedBuildingIssuesRecord | null> {
  const cleanId = (buildingId || "").trim();
  if (!cleanId) return null;
  try {
    const raw = await adapter.get(cleanId);
    return validateCachedRecord(raw);
  } catch {
    return null;
  }
}

export async function saveCachedBuildingIssues(
  record: CachedBuildingIssuesRecord,
  adapter: LocalDbKeyValueAdapter = defaultBuildingCacheAdapter
): Promise<boolean> {
  const valid = validateCachedRecord(record);
  if (!valid) return false;
  try {
    await adapter.set(valid.buildingId, { ...valid, issues: stripInlineMediaDataUrls(valid.issues) });
    return true;
  } catch {
    return false;
  }
}

export async function loadAllCachedBuildingRecords(
  buildingIds: string[],
  adapter: LocalDbKeyValueAdapter = defaultBuildingCacheAdapter
): Promise<Map<string, CachedBuildingIssuesRecord>> {
  const cleanIds = Array.from(new Set(buildingIds.map((id) => id.trim()).filter(Boolean)));
  const out = new Map<string, CachedBuildingIssuesRecord>();
  if (cleanIds.length === 0) return out;
  const rows = await mapWithConcurrency(cleanIds, 6, async (id) => ({
    id,
    rec: await loadCachedBuildingIssues(id, adapter),
  }));
  for (const row of rows) {
    if (row.rec) out.set(row.id, row.rec);
  }
  return out;
}

export async function clearAllCachedBuildingIssues(): Promise<void> {
  const db = await openBuildingIssuesDb();
  if (!db) return;
  await new Promise<void>((resolve) => {
    try {
      const tx = db.transaction(BUILDING_ISSUES_STORE, "readwrite");
      tx.objectStore(BUILDING_ISSUES_STORE).clear();
      tx.oncomplete = () => resolve();
      tx.onerror = () => resolve();
    } catch {
      resolve();
    }
  });
}
