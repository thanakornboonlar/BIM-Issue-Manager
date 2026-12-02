import type { GuestShareLinkRecord, ProjectMemberRecord } from "./auth-rbac";
import type { ProjectWorkspace } from "./types";

export const LOCAL_DB_NAME = "bim-unified-local-db";
export const LOCAL_DB_VERSION = 1;
export const WORKSPACE_STORE = "workspace";
export const PRIMARY_RECORD_KEY = "primary";
export const SNAPSHOT_SCHEMA_VERSION = 1;

export interface LocalWorkspaceNavState {
  activeProjectId: string;
  activeBuildingId: string;
  floorId: string;
  selectedRoomId: string;
  selectedIssueId: string;
  viewLevel: "hub" | "buildings" | "workspace";
  wsTab: "plan2d" | "view3d" | "schedule" | "report" | "sync";
  lang: "th" | "en";
}

export interface LocalWorkspaceSnapshot {
  schemaVersion: number;
  savedAtUtc: string;
  projects: ProjectWorkspace[];
  projectMembers: ProjectMemberRecord[];
  shareLinks: GuestShareLinkRecord[];
  superAdminEmails: string[];
  nav: LocalWorkspaceNavState;
}

export interface LocalDbStats {
  hasSnapshot: boolean;
  savedAtUtc: string | null;
  projectCount: number;
  buildingCount: number;
  roomCount: number;
  issueCount: number;
  approxBytes: number;
}

export interface LocalDbKeyValueAdapter {
  get: (key: string) => Promise<unknown>;
  set: (key: string, value: unknown) => Promise<void>;
  delete: (key: string) => Promise<void>;
}

const VALID_VIEW_LEVELS = new Set(["hub", "buildings", "workspace"]);
const VALID_WS_TABS = new Set(["plan2d", "view3d", "schedule", "report", "sync"]);

export function buildWorkspaceSnapshot(
  input: Omit<LocalWorkspaceSnapshot, "schemaVersion" | "savedAtUtc"> & { savedAtUtc?: string }
): LocalWorkspaceSnapshot {
  return {
    schemaVersion: SNAPSHOT_SCHEMA_VERSION,
    savedAtUtc: input.savedAtUtc ?? new Date().toISOString(),
    projects: input.projects,
    projectMembers: input.projectMembers,
    shareLinks: input.shareLinks,
    superAdminEmails: input.superAdminEmails,
    nav: input.nav,
  };
}

export function validateWorkspaceSnapshot(raw: unknown): LocalWorkspaceSnapshot | null {
  if (!raw || typeof raw !== "object") return null;
  const obj = raw as Record<string, unknown>;
  if (obj.schemaVersion !== SNAPSHOT_SCHEMA_VERSION) return null;
  if (!Array.isArray(obj.projects) || obj.projects.length === 0) return null;
  if (typeof obj.savedAtUtc !== "string" || !obj.savedAtUtc.trim()) return null;

  const projects = obj.projects.filter(
    (p): p is ProjectWorkspace =>
      Boolean(p && typeof p === "object" && typeof (p as ProjectWorkspace).id === "string" && Array.isArray((p as ProjectWorkspace).buildings))
  );
  if (projects.length === 0) return null;

  const firstProj = projects[0];
  const firstBld = firstProj.buildings[0];
  const rawNav = (obj.nav && typeof obj.nav === "object" ? obj.nav : {}) as Record<string, unknown>;

  const nav: LocalWorkspaceNavState = {
    activeProjectId: typeof rawNav.activeProjectId === "string" ? rawNav.activeProjectId : firstProj.id,
    activeBuildingId:
      typeof rawNav.activeBuildingId === "string" ? rawNav.activeBuildingId : firstBld?.id ?? "",
    floorId:
      typeof rawNav.floorId === "string" ? rawNav.floorId : firstBld?.floors?.[0]?.id ?? "__all__",
    selectedRoomId:
      typeof rawNav.selectedRoomId === "string" ? rawNav.selectedRoomId : firstBld?.rooms?.[0]?.id ?? "",
    selectedIssueId:
      typeof rawNav.selectedIssueId === "string" ? rawNav.selectedIssueId : firstBld?.issues?.[0]?.id ?? "",
    viewLevel: VALID_VIEW_LEVELS.has(String(rawNav.viewLevel))
      ? (rawNav.viewLevel as LocalWorkspaceNavState["viewLevel"])
      : "hub",
    wsTab: VALID_WS_TABS.has(String(rawNav.wsTab))
      ? (rawNav.wsTab as LocalWorkspaceNavState["wsTab"])
      : "plan2d",
    lang: rawNav.lang === "en" ? "en" : "th",
  };

  return {
    schemaVersion: SNAPSHOT_SCHEMA_VERSION,
    savedAtUtc: obj.savedAtUtc,
    projects,
    projectMembers: Array.isArray(obj.projectMembers)
      ? (obj.projectMembers as ProjectMemberRecord[])
      : [],
    shareLinks: Array.isArray(obj.shareLinks)
      ? (obj.shareLinks as GuestShareLinkRecord[])
      : [],
    superAdminEmails: Array.isArray(obj.superAdminEmails)
      ? obj.superAdminEmails.map((x) => String(x)).filter(Boolean)
      : [],
    nav,
  };
}

export function computeSnapshotStats(snapshot: LocalWorkspaceSnapshot | null): LocalDbStats {
  if (!snapshot) {
    return {
      hasSnapshot: false,
      savedAtUtc: null,
      projectCount: 0,
      buildingCount: 0,
      roomCount: 0,
      issueCount: 0,
      approxBytes: 0,
    };
  }

  let buildingCount = 0;
  let roomCount = 0;
  let issueCount = 0;
  for (const p of snapshot.projects) {
    const blds = Array.isArray(p.buildings) ? p.buildings : [];
    buildingCount += blds.length;
    for (const b of blds) {
      roomCount += Array.isArray(b.rooms) ? b.rooms.length : 0;
      issueCount += Array.isArray(b.issues) ? b.issues.length : 0;
    }
  }

  let approxBytes = 0;
  try {
    approxBytes = new TextEncoder().encode(JSON.stringify(snapshot)).length;
  } catch {
    approxBytes = 0;
  }

  return {
    hasSnapshot: true,
    savedAtUtc: snapshot.savedAtUtc,
    projectCount: snapshot.projects.length,
    buildingCount,
    roomCount,
    issueCount,
    approxBytes,
  };
}

export function createMemoryKvAdapter(): LocalDbKeyValueAdapter {
  const store = new Map<string, unknown>();
  return {
    get: async (key: string) => {
      if (!store.has(key)) return null;
      return JSON.parse(JSON.stringify(store.get(key)));
    },
    set: async (key: string, value: unknown) => {
      store.set(key, JSON.parse(JSON.stringify(value)));
    },
    delete: async (key: string) => {
      store.delete(key);
    },
  };
}

export function openLocalDb(): Promise<IDBDatabase | null> {
  if (typeof indexedDB === "undefined") return Promise.resolve(null);
  return new Promise((resolve) => {
    try {
      const req = indexedDB.open(LOCAL_DB_NAME, LOCAL_DB_VERSION);
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains(WORKSPACE_STORE)) {
          db.createObjectStore(WORKSPACE_STORE);
        }
      };
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => resolve(null);
    } catch {
      resolve(null);
    }
  });
}

export function createIndexedDbAdapter(): LocalDbKeyValueAdapter {
  return {
    get: async (key: string) => {
      const db = await openLocalDb();
      if (!db) return null;
      return new Promise((resolve) => {
        try {
          const tx = db.transaction(WORKSPACE_STORE, "readonly");
          const req = tx.objectStore(WORKSPACE_STORE).get(key);
          req.onsuccess = () => resolve(req.result ?? null);
          req.onerror = () => resolve(null);
        } catch {
          resolve(null);
        }
      });
    },
    set: async (key: string, value: unknown) => {
      const db = await openLocalDb();
      if (!db) return;
      await new Promise<void>((resolve, reject) => {
        try {
          const tx = db.transaction(WORKSPACE_STORE, "readwrite");
          tx.objectStore(WORKSPACE_STORE).put(value, key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error ?? new Error("IndexedDB write error"));
        } catch (err) {
          reject(err);
        }
      });
    },
    delete: async (key: string) => {
      const db = await openLocalDb();
      if (!db) return;
      await new Promise<void>((resolve) => {
        try {
          const tx = db.transaction(WORKSPACE_STORE, "readwrite");
          tx.objectStore(WORKSPACE_STORE).delete(key);
          tx.oncomplete = () => resolve();
          tx.onerror = () => resolve();
        } catch {
          resolve();
        }
      });
    },
  };
}

const defaultAdapter = createIndexedDbAdapter();

export async function loadWorkspaceSnapshot(
  adapter: LocalDbKeyValueAdapter = defaultAdapter
): Promise<LocalWorkspaceSnapshot | null> {
  try {
    const raw = await adapter.get(PRIMARY_RECORD_KEY);
    return validateWorkspaceSnapshot(raw);
  } catch {
    return null;
  }
}

export async function saveWorkspaceSnapshot(
  snapshot: LocalWorkspaceSnapshot,
  adapter: LocalDbKeyValueAdapter = defaultAdapter
): Promise<boolean> {
  const valid = validateWorkspaceSnapshot(snapshot);
  if (!valid) return false;
  try {
    await adapter.set(PRIMARY_RECORD_KEY, valid);
    return true;
  } catch {
    return false;
  }
}

export async function clearWorkspaceSnapshot(
  adapter: LocalDbKeyValueAdapter = defaultAdapter
): Promise<void> {
  try {
    await adapter.delete(PRIMARY_RECORD_KEY);
  } catch {
    // safe no-op
  }
}
