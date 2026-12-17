import type { LocalDbKeyValueAdapter } from "./local-db";
import type { BimIssueModel } from "./types";

export const WEB_PENDING_OUTBOX_DB_NAME = "bim-web-pending-outbox";
export const WEB_PENDING_OUTBOX_DB_VERSION = 1;
export const WEB_PENDING_OUTBOX_STORE = "pending_edits";
export const WEB_PENDING_OUTBOX_SCHEMA_VERSION = 1;

export interface WebPendingOutboxEntry {
  schemaVersion: number;
  userId: string;
  projectId: string;
  buildingId: string;
  issueId: string;
  issue: BimIssueModel;
  summary: string;
  queuedAtUtc: string;
  updatedAtUtc: string;
  attempts: number;
  lastError?: string;
}

export interface WebPendingOutboxBuildingBucket {
  schemaVersion: number;
  userId: string;
  projectId: string;
  buildingId: string;
  savedAtUtc: string;
  entries: Record<string, WebPendingOutboxEntry>;
}

function normalizeScope(value: string): string {
  return (value || "").trim().toLowerCase();
}

function getBucketKey(userId: string, buildingId: string): string {
  return `outbox:${normalizeScope(userId)}:${buildingId.trim()}`;
}

function getUserIndexKey(userId: string): string {
  return `outbox-index:${normalizeScope(userId)}`;
}

function openPendingOutboxDb(): Promise<IDBDatabase | null> {
  if (typeof indexedDB === "undefined") return Promise.resolve(null);
  return new Promise((resolve) => {
    try {
      const req = indexedDB.open(
        WEB_PENDING_OUTBOX_DB_NAME,
        WEB_PENDING_OUTBOX_DB_VERSION,
      );
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains(WEB_PENDING_OUTBOX_STORE)) {
          db.createObjectStore(WEB_PENDING_OUTBOX_STORE);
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

function createPendingOutboxIndexedDbAdapter(): LocalDbKeyValueAdapter {
  return {
    get: async (key: string) => {
      const db = await openPendingOutboxDb();
      if (!db) return null;
      return new Promise((resolve) => {
        try {
          const tx = db.transaction(WEB_PENDING_OUTBOX_STORE, "readonly");
          const req = tx.objectStore(WEB_PENDING_OUTBOX_STORE).get(key);
          req.onsuccess = () => resolve(req.result ?? null);
          req.onerror = () => resolve(null);
        } catch {
          resolve(null);
        }
      });
    },
    set: async (key: string, value: unknown) => {
      const db = await openPendingOutboxDb();
      if (!db) return;
      await new Promise<void>((resolve, reject) => {
        try {
          const tx = db.transaction(WEB_PENDING_OUTBOX_STORE, "readwrite");
          tx.objectStore(WEB_PENDING_OUTBOX_STORE).put(value, key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error ?? new Error("IndexedDB write error"));
        } catch (err) {
          reject(err);
        }
      });
    },
    delete: async (key: string) => {
      const db = await openPendingOutboxDb();
      if (!db) return;
      await new Promise<void>((resolve) => {
        try {
          const tx = db.transaction(WEB_PENDING_OUTBOX_STORE, "readwrite");
          tx.objectStore(WEB_PENDING_OUTBOX_STORE).delete(key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => resolve();
        } catch {
          resolve();
        }
      });
    },
  };
}

const defaultOutboxAdapter = createPendingOutboxIndexedDbAdapter();

const writeQueues = new WeakMap<LocalDbKeyValueAdapter, Map<string, Promise<unknown>>>();

function enqueueAdapterWrite<T>(
  adapter: LocalDbKeyValueAdapter,
  queueKey: string,
  task: () => Promise<T>,
): Promise<T> {
  let map = writeQueues.get(adapter);
  if (!map) {
    map = new Map<string, Promise<unknown>>();
    writeQueues.set(adapter, map);
  }
  const previous = map.get(queueKey) ?? Promise.resolve();
  const next = previous.then(task, task);
  const cleanup = next.then(
    () => undefined,
    () => undefined,
  );
  map.set(queueKey, cleanup);
  void cleanup.then(() => {
    if (map?.get(queueKey) === cleanup) {
      map.delete(queueKey);
    }
  });
  return next;
}

function validateOutboxEntry(raw: unknown): WebPendingOutboxEntry | null {
  if (!raw || typeof raw !== "object") return null;
  const obj = raw as Record<string, unknown>;
  if (obj.schemaVersion !== WEB_PENDING_OUTBOX_SCHEMA_VERSION) return null;
  if (typeof obj.userId !== "string" || !obj.userId.trim()) return null;
  if (typeof obj.projectId !== "string" || !obj.projectId.trim()) return null;
  if (typeof obj.buildingId !== "string" || !obj.buildingId.trim()) return null;
  if (typeof obj.issueId !== "string" || !obj.issueId.trim()) return null;
  if (!obj.issue || typeof obj.issue !== "object") return null;
  const issue = obj.issue as BimIssueModel;
  if (typeof issue.id !== "string" || issue.id !== obj.issueId) return null;

  const now = new Date().toISOString();
  return {
    schemaVersion: WEB_PENDING_OUTBOX_SCHEMA_VERSION,
    userId: normalizeScope(obj.userId),
    projectId: obj.projectId.trim(),
    buildingId: obj.buildingId.trim(),
    issueId: obj.issueId.trim(),
    issue,
    summary: typeof obj.summary === "string" && obj.summary.trim() ? obj.summary : "Web Portal edit",
    queuedAtUtc: typeof obj.queuedAtUtc === "string" && obj.queuedAtUtc.trim() ? obj.queuedAtUtc : now,
    updatedAtUtc:
      typeof obj.updatedAtUtc === "string" && obj.updatedAtUtc.trim()
        ? obj.updatedAtUtc
        : issue.updatedAtUtc || now,
    attempts: typeof obj.attempts === "number" && Number.isFinite(obj.attempts) && obj.attempts >= 0
      ? Math.trunc(obj.attempts)
      : 0,
    ...(typeof obj.lastError === "string" && obj.lastError.trim() ? { lastError: obj.lastError.trim() } : {}),
  };
}

function validateBucket(
  raw: unknown,
  expectedUserId: string,
  expectedBuildingId: string,
): WebPendingOutboxBuildingBucket | null {
  if (!raw || typeof raw !== "object") return null;
  const obj = raw as Record<string, unknown>;
  if (obj.schemaVersion !== WEB_PENDING_OUTBOX_SCHEMA_VERSION) return null;
  if (typeof obj.userId !== "string" || normalizeScope(obj.userId) !== normalizeScope(expectedUserId)) {
    return null;
  }
  if (typeof obj.buildingId !== "string" || obj.buildingId.trim() !== expectedBuildingId.trim()) {
    return null;
  }
  if (typeof obj.projectId !== "string" || !obj.projectId.trim()) return null;
  if (!obj.entries || typeof obj.entries !== "object" || Array.isArray(obj.entries)) return null;

  const cleanEntries: Record<string, WebPendingOutboxEntry> = {};
  for (const [id, entryRaw] of Object.entries(obj.entries as Record<string, unknown>)) {
    const valid = validateOutboxEntry(entryRaw);
    if (
      valid &&
      valid.userId === normalizeScope(expectedUserId) &&
      valid.buildingId === expectedBuildingId.trim()
    ) {
      cleanEntries[id] = valid;
    }
  }

  return {
    schemaVersion: WEB_PENDING_OUTBOX_SCHEMA_VERSION,
    userId: normalizeScope(expectedUserId),
    projectId: obj.projectId.trim(),
    buildingId: expectedBuildingId.trim(),
    savedAtUtc: typeof obj.savedAtUtc === "string" ? obj.savedAtUtc : new Date().toISOString(),
    entries: cleanEntries,
  };
}

async function readUserBuildingIndex(
  userId: string,
  adapter: LocalDbKeyValueAdapter,
): Promise<string[]> {
  try {
    const raw = await adapter.get(getUserIndexKey(userId));
    if (!Array.isArray(raw)) return [];
    return Array.from(new Set(raw.map((x) => String(x).trim()).filter(Boolean)));
  } catch {
    return [];
  }
}

async function updateUserBuildingIndex(
  userId: string,
  buildingId: string,
  present: boolean,
  adapter: LocalDbKeyValueAdapter,
): Promise<void> {
  const indexKey = getUserIndexKey(userId);
  await enqueueAdapterWrite(adapter, indexKey, async () => {
    try {
      const current = await readUserBuildingIndex(userId, adapter);
      const next = present
        ? Array.from(new Set([...current, buildingId.trim()]))
        : current.filter((id) => id !== buildingId.trim());
      if (next.length === 0) {
        await adapter.delete(indexKey);
      } else {
        await adapter.set(indexKey, next);
      }
    } catch {
      // safe no-op if IndexedDB is unavailable/quota-exceeded
    }
  });
}

/**
 * Classifies whether a push HTTP status / network failure is transient (keep in outbox for retry)
 * vs. permanent RBAC/validation rejection (evict & rollback optimistic UI).
 */
export function isTransientPushError(
  status?: number | null,
  isNetworkError?: boolean,
): boolean {
  if (isNetworkError) return true;
  if (status === undefined || status === null || status === 0) return true;
  if (status === 401 || status === 408 || status === 429) return true;
  if (status >= 500) return true;
  return false;
}

/**
 * Reconciles durable outbox entries against the latest server snapshot so committed
 * edits and server-deleted issues are pruned while unsent edits survive reload.
 */
export function filterRecoverableOutboxEntries(
  entries: readonly WebPendingOutboxEntry[],
  context: {
    serverIssues: readonly BimIssueModel[];
    deletedIssueIds: ReadonlySet<string>;
  },
): {
  toReplay: WebPendingOutboxEntry[];
  staleIds: string[];
} {
  const byId = new Map(context.serverIssues.map((iss) => [iss.id, iss]));
  const toReplay: WebPendingOutboxEntry[] = [];
  const staleIds: string[] = [];

  for (const entry of entries) {
    if (context.deletedIssueIds.has(entry.issueId.toLowerCase())) {
      staleIds.push(entry.issueId);
      continue;
    }

    const serverIssue = byId.get(entry.issueId);
    if (serverIssue) {
      const serverTs = Date.parse(serverIssue.updatedAtUtc || "");
      const localTs = Date.parse(entry.issue.updatedAtUtc || entry.updatedAtUtc || "");
      const serverTimelineIds = new Set(
        (serverIssue.timeline ?? [])
          .map((t) => (t.id ?? "").trim().toLowerCase())
          .filter(Boolean),
      );
      const localTimelinePresent = (entry.issue.timeline ?? []).every((t) => {
        const id = (t.id ?? "").trim().toLowerCase();
        return !id || serverTimelineIds.has(id);
      });

      if (
        Number.isFinite(serverTs) &&
        Number.isFinite(localTs) &&
        serverTs >= localTs &&
        localTimelinePresent
      ) {
        staleIds.push(entry.issueId);
        continue;
      }
    }

    toReplay.push(entry);
  }

  return { toReplay, staleIds };
}

export async function savePendingOutboxEdit(
  entry: WebPendingOutboxEntry,
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<boolean> {
  const valid = validateOutboxEntry(entry);
  if (!valid) return false;
  const bucketKey = getBucketKey(valid.userId, valid.buildingId);
  return enqueueAdapterWrite(adapter, bucketKey, async () => {
    try {
      const existingRaw = await adapter.get(bucketKey);
      const existing = validateBucket(existingRaw, valid.userId, valid.buildingId);
      const prevEntry = existing?.entries[valid.issueId];
      const mergedEntry: WebPendingOutboxEntry = {
        ...valid,
        queuedAtUtc: prevEntry?.queuedAtUtc || valid.queuedAtUtc,
        attempts: prevEntry?.attempts ?? valid.attempts,
      };
      const nextBucket: WebPendingOutboxBuildingBucket = {
        schemaVersion: WEB_PENDING_OUTBOX_SCHEMA_VERSION,
        userId: valid.userId,
        projectId: valid.projectId,
        buildingId: valid.buildingId,
        savedAtUtc: new Date().toISOString(),
        entries: {
          ...(existing?.entries ?? {}),
          [valid.issueId]: mergedEntry,
        },
      };
      await adapter.set(bucketKey, nextBucket);
      await updateUserBuildingIndex(valid.userId, valid.buildingId, true, adapter);
      return true;
    } catch {
      return false;
    }
  });
}

export async function removePendingOutboxEdits(
  userId: string,
  buildingId: string,
  issueIds: readonly string[],
  options?: { expectedUpdatedAtUtcByIssueId?: Record<string, string> },
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<void> {
  const cleanUser = normalizeScope(userId);
  const cleanBuilding = (buildingId || "").trim();
  const cleanIds = Array.from(new Set(issueIds.map((id) => id.trim()).filter(Boolean)));
  if (!cleanUser || !cleanBuilding || cleanIds.length === 0) return;

  const bucketKey = getBucketKey(cleanUser, cleanBuilding);
  await enqueueAdapterWrite(adapter, bucketKey, async () => {
    try {
      const existingRaw = await adapter.get(bucketKey);
      const existing = validateBucket(existingRaw, cleanUser, cleanBuilding);
      if (!existing) return;

      const nextEntries = { ...existing.entries };
      let changed = false;
      for (const issueId of cleanIds) {
        const stored = nextEntries[issueId];
        if (!stored) continue;
        const expectedTs = options?.expectedUpdatedAtUtcByIssueId?.[issueId];
        if (expectedTs && stored.updatedAtUtc !== expectedTs) {
          // A newer edit for the same issue was queued while an earlier push ran; keep it.
          continue;
        }
        delete nextEntries[issueId];
        changed = true;
      }

      if (!changed) return;
      if (Object.keys(nextEntries).length === 0) {
        await adapter.delete(bucketKey);
        await updateUserBuildingIndex(cleanUser, cleanBuilding, false, adapter);
      } else {
        await adapter.set(bucketKey, {
          ...existing,
          savedAtUtc: new Date().toISOString(),
          entries: nextEntries,
        });
      }
    } catch {
      // safe no-op
    }
  });
}

export async function markPendingOutboxError(
  userId: string,
  buildingId: string,
  issueIds: readonly string[],
  errorMessage: string,
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<void> {
  const cleanUser = normalizeScope(userId);
  const cleanBuilding = (buildingId || "").trim();
  const cleanIds = Array.from(new Set(issueIds.map((id) => id.trim()).filter(Boolean)));
  if (!cleanUser || !cleanBuilding || cleanIds.length === 0) return;

  const bucketKey = getBucketKey(cleanUser, cleanBuilding);
  await enqueueAdapterWrite(adapter, bucketKey, async () => {
    try {
      const existingRaw = await adapter.get(bucketKey);
      const existing = validateBucket(existingRaw, cleanUser, cleanBuilding);
      if (!existing) return;

      const nextEntries = { ...existing.entries };
      let changed = false;
      for (const issueId of cleanIds) {
        const stored = nextEntries[issueId];
        if (!stored) continue;
        nextEntries[issueId] = {
          ...stored,
          attempts: stored.attempts + 1,
          ...(errorMessage.trim() ? { lastError: errorMessage.trim() } : {}),
        };
        changed = true;
      }
      if (!changed) return;
      await adapter.set(bucketKey, {
        ...existing,
        savedAtUtc: new Date().toISOString(),
        entries: nextEntries,
      });
    } catch {
      // safe no-op
    }
  });
}

export async function loadPendingOutboxForBuilding(
  userId: string,
  buildingId: string,
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<WebPendingOutboxEntry[]> {
  const cleanUser = normalizeScope(userId);
  const cleanBuilding = (buildingId || "").trim();
  if (!cleanUser || !cleanBuilding) return [];
  try {
    const raw = await adapter.get(getBucketKey(cleanUser, cleanBuilding));
    const bucket = validateBucket(raw, cleanUser, cleanBuilding);
    return bucket ? Object.values(bucket.entries) : [];
  } catch {
    return [];
  }
}

export async function loadAllPendingOutboxForUser(
  userId: string,
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<WebPendingOutboxEntry[]> {
  const cleanUser = normalizeScope(userId);
  if (!cleanUser) return [];
  const buildingIds = await readUserBuildingIndex(cleanUser, adapter);
  if (buildingIds.length === 0) return [];
  const perBuilding = await Promise.all(
    buildingIds.map((bId) => loadPendingOutboxForBuilding(cleanUser, bId, adapter)),
  );
  return perBuilding.flat();
}

export async function clearPendingOutboxForBuilding(
  userId: string,
  buildingId: string,
  adapter: LocalDbKeyValueAdapter = defaultOutboxAdapter,
): Promise<void> {
  const cleanUser = normalizeScope(userId);
  const cleanBuilding = (buildingId || "").trim();
  if (!cleanUser || !cleanBuilding) return;
  const bucketKey = getBucketKey(cleanUser, cleanBuilding);
  await enqueueAdapterWrite(adapter, bucketKey, async () => {
    try {
      await adapter.delete(bucketKey);
      await updateUserBuildingIndex(cleanUser, cleanBuilding, false, adapter);
    } catch {
      // safe no-op
    }
  });
}

export async function clearAllPendingOutbox(): Promise<void> {
  const db = await openPendingOutboxDb();
  if (!db) return;
  await new Promise<void>((resolve) => {
    try {
      const tx = db.transaction(WEB_PENDING_OUTBOX_STORE, "readwrite");
      tx.objectStore(WEB_PENDING_OUTBOX_STORE).clear();
      tx.oncomplete = () => resolve();
      tx.onerror = () => resolve();
    } catch {
      resolve();
    }
  });
}
