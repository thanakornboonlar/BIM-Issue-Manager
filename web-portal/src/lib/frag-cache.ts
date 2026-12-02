import type { IfcElementIndexEntry } from "./types";

const DB_NAME = "bim-frag-cache";
const STORE_NAME = "models";
const DB_VERSION = 1;

export interface CachedFragEntry {
  fileHash: string;
  modelKey: string;
  name: string;
  discipline: string;
  versionTag: string;
  sizeBytes: number;
  sourceKind: "ifc" | "bimfrag";
  ifcBytes?: ArrayBuffer;
  elementIndex: IfcElementIndexEntry[];
  cachedAtUtc: string;
}

function openCacheDb(): Promise<IDBDatabase | null> {
  if (typeof indexedDB === "undefined") return Promise.resolve(null);
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB_NAME, DB_VERSION);
    req.onupgradeneeded = () => {
      const db = req.result;
      if (!db.objectStoreNames.contains(STORE_NAME)) {
        const store = db.createObjectStore(STORE_NAME, { keyPath: "fileHash" });
        store.createIndex("byModelKey", "modelKey", { unique: false });
      }
    };
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

export async function getCachedFrag(fileHash: string): Promise<CachedFragEntry | null> {
  const db = await openCacheDb();
  if (!db) return null;
  return new Promise((resolve) => {
    const tx = db.transaction(STORE_NAME, "readonly");
    const req = tx.objectStore(STORE_NAME).get(fileHash);
    req.onsuccess = () => resolve((req.result as CachedFragEntry | undefined) ?? null);
    req.onerror = () => resolve(null);
  });
}

export async function putCachedFrag(entry: CachedFragEntry): Promise<void> {
  const db = await openCacheDb();
  if (!db) return;
  await new Promise<void>((resolve) => {
    const tx = db.transaction(STORE_NAME, "readwrite");
    tx.objectStore(STORE_NAME).put(entry);
    tx.oncomplete = () => resolve();
    tx.onerror = () => resolve();
  });
}

export async function clearOldFragVersions(modelKey: string, activeHash: string): Promise<number> {
  const db = await openCacheDb();
  if (!db) return 0;
  return new Promise((resolve) => {
    const tx = db.transaction(STORE_NAME, "readwrite");
    const store = tx.objectStore(STORE_NAME);
    const idx = store.index("byModelKey");
    let removed = 0;
    const req = idx.openCursor(IDBKeyRange.only(modelKey));
    req.onsuccess = () => {
      const cursor = req.result;
      if (!cursor) return;
      const val = cursor.value as CachedFragEntry;
      if (val.fileHash !== activeHash) {
        cursor.delete();
        removed++;
      }
      cursor.continue();
    };
    tx.oncomplete = () => resolve(removed);
    tx.onerror = () => resolve(removed);
  });
}

export async function listCachedFrags(): Promise<
  Array<{ fileHash: string; modelKey: string; name: string; sizeBytes: number; cachedAtUtc: string }>
> {
  const db = await openCacheDb();
  if (!db) return [];
  return new Promise((resolve) => {
    try {
      const tx = db.transaction(STORE_NAME, "readonly");
      const req = tx.objectStore(STORE_NAME).getAll();
      req.onsuccess = () => {
        const rows = Array.isArray(req.result) ? (req.result as CachedFragEntry[]) : [];
        resolve(
          rows.map((r) => ({
            fileHash: r.fileHash,
            modelKey: r.modelKey,
            name: r.name,
            sizeBytes: r.sizeBytes,
            cachedAtUtc: r.cachedAtUtc,
          }))
        );
      };
      req.onerror = () => resolve([]);
    } catch {
      resolve([]);
    }
  });
}

export async function clearAllCachedFrags(): Promise<void> {
  const db = await openCacheDb();
  if (!db) return;
  await new Promise<void>((resolve) => {
    try {
      const tx = db.transaction(STORE_NAME, "readwrite");
      tx.objectStore(STORE_NAME).clear();
      tx.oncomplete = () => resolve();
      tx.onerror = () => resolve();
    } catch {
      resolve();
    }
  });
}

export async function computeSha256Hex(buffer: ArrayBuffer): Promise<string> {
  if (typeof crypto !== "undefined" && crypto.subtle) {
    const digest = await crypto.subtle.digest("SHA-256", buffer);
    return Array.from(new Uint8Array(digest))
      .map((b) => b.toString(16).padStart(2, "0"))
      .join("");
  }
  return `len-${buffer.byteLength}`;
}
