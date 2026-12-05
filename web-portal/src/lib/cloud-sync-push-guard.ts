import JSZip from "jszip";
import { parseBimsyncArchive } from "./bimsync-parser";
import { getSnapshotStateForRbac } from "./cloud-issues-store";
import { validateSyncPackageMutationsRbac } from "./cloud-sync-rbac";
import { buildUserIdentityTokens } from "./issue-permissions";
import { createR2PresignedUrl, isR2Configured, putR2ObjectBytes } from "./r2-storage";
import type { BimIssueModel, TeamMemberModel } from "./types";

const TEAM_DIRECTORY_FILE = "team_directory.json";

export interface SyncPushGuardInput {
  projectId: string;
  buildingId: string;
  /** Super Admin or Project TeamAdmin (verified server-side, never taken from the request body). */
  isAdmin: boolean;
  actor: { displayName?: string | null; email?: string | null };
  storageProvider: "r2" | "inline";
  packageBase64?: string;
  storageKey?: string;
  stagedUpload?: boolean;
}

export interface SyncPushGuardDeps {
  loadSnapshot?: (scope: { projectId: string; buildingId: string }) =>
    Promise<{ issues: BimIssueModel[]; teamMembers: TeamMemberModel[] } | null>;
  readR2Bytes?: (key: string) => Promise<Uint8Array | null>;
  writeR2Bytes?: (key: string, bytes: Uint8Array) => Promise<boolean>;
}

export type SyncPushGuardResult =
  | {
      ok: true;
      /** Replacement inline payload when `team_directory.json` was stripped from a non-admin push. */
      packageBase64?: string;
      storageBytes?: Uint8Array;
      byteSize?: number;
      strippedTeamDirectory: boolean;
    }
  | { ok: false; status: number; error: string; violatedIssueIds?: string[] };

async function defaultReadR2Bytes(key: string): Promise<Uint8Array | null> {
  if (!isR2Configured()) return null;
  const url = createR2PresignedUrl({ method: "GET", key });
  if (!url) return null;
  const response = await fetch(url, { cache: "no-store", signal: AbortSignal.timeout(20000) });
  if (!response.ok) return null;
  return new Uint8Array(await response.arrayBuffer());
}

/**
 * R7: validates a pushed `.bimsync` against the committed building snapshot BEFORE it is accepted
 * (`pushCloudSyncPackage`). Admin pushes skip the download entirely. Non-admin pushes are parsed,
 * checked with {@link validateSyncPackageMutationsRbac} (403 on violation), and any bundled
 * `team_directory.json` is removed so neither the snapshot nor Desktop peers merge it.
 */
export async function enforceSyncPushRbac(
  input: SyncPushGuardInput,
  deps: SyncPushGuardDeps = {}
): Promise<SyncPushGuardResult> {
  if (input.isAdmin && !input.stagedUpload) return { ok: true, strippedTeamDirectory: false };

  const scope = { projectId: input.projectId, buildingId: input.buildingId };
  const storageKey = (input.storageKey || "").trim();
  let bytes: Uint8Array | null = null;
  try {
    if (input.storageProvider === "r2") {
      bytes = await (deps.readR2Bytes ?? defaultReadR2Bytes)(storageKey);
    } else if (input.packageBase64) {
      bytes = new Uint8Array(Buffer.from(input.packageBase64, "base64"));
    }
  } catch {
    bytes = null;
  }
  if (!bytes || bytes.byteLength === 0) {
    return {
      ok: false,
      status: input.storageProvider === "r2" ? 503 : 400,
      error: "The Cloud Sync package could not be read to verify your permissions. Please retry the sync.",
    };
  }

  let zip: JSZip;
  let parsed: Awaited<ReturnType<typeof parseBimsyncArchive>>;
  try {
    zip = await JSZip.loadAsync(bytes);
    parsed = await parseBimsyncArchive(zip, [], [], false, undefined, input.stagedUpload);
  } catch (err) {
    return {
      ok: false,
      status: 400,
      error: err instanceof Error ? `Invalid .bimsync package: ${err.message}` : "Invalid .bimsync package.",
    };
  }
  if (input.isAdmin) return { ok: true, strippedTeamDirectory: false, storageBytes: bytes };

  const snapshot = await (deps.loadSnapshot ?? getSnapshotStateForRbac)(scope);
  if (!snapshot) {
    return {
      ok: false,
      status: 503,
      error: "Could not load the building issues to verify your permissions. Please retry the sync.",
    };
  }

  const verdict = validateSyncPackageMutationsRbac({
    parsed,
    existingIssues: snapshot.issues,
    actorTokens: buildUserIdentityTokens({
      displayName: input.actor.displayName,
      email: input.actor.email,
      teamMembers: snapshot.teamMembers,
    }),
    creatorTokens: buildUserIdentityTokens({ displayName: input.actor.displayName, email: input.actor.email }),
    isAdmin: false,
  });
  if (!verdict.ok) {
    return { ok: false, status: verdict.status, error: verdict.error, violatedIssueIds: verdict.violatedIssueIds };
  }

  if (verdict.allowTeamDirectoryMerge || !zip.file(TEAM_DIRECTORY_FILE)) {
    return { ok: true, strippedTeamDirectory: false, ...(input.stagedUpload ? { storageBytes: bytes } : {}) };
  }

  zip.remove(TEAM_DIRECTORY_FILE);
  const sanitized = await zip.generateAsync({ type: "uint8array", compression: "DEFLATE" });
  if (input.stagedUpload) {
    return { ok: true, strippedTeamDirectory: true, storageBytes: sanitized, byteSize: sanitized.byteLength };
  }
  if (input.storageProvider === "r2") {
    const written = await (deps.writeR2Bytes ?? ((key, data) => putR2ObjectBytes(key, data, "application/zip")))(storageKey, sanitized);
    if (!written) {
      return {
        ok: false,
        status: 502,
        error: "Could not finalize the Cloud Sync package in storage. Please retry the sync.",
      };
    }
    return { ok: true, byteSize: sanitized.byteLength, strippedTeamDirectory: true };
  }
  return {
    ok: true,
    packageBase64: Buffer.from(sanitized).toString("base64"),
    byteSize: sanitized.byteLength,
    strippedTeamDirectory: true,
  };
}
