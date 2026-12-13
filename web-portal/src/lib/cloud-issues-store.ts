import type { SupabaseClient } from "@supabase/supabase-js";
import { createHash } from "node:crypto";
import { mergeSourceHistory } from "./issue-snapshot-merge";
import JSZip from "jszip";
import { computeBuildingIssueSummary, mapWithConcurrency } from "./building-issue-cache";
import { isMissingIssueSnapshotSchema, syncRelationalIssueProjection } from "./cloud-issues-relational";
import { extractSingleMediaFromBimsync, isIssueMediaArchivePath, parseBimsyncArchive } from "./bimsync-parser";
import { collectCanonicalDisplayIds, mergeProjectedIssues } from "./issue-snapshot-merge";
import { canViewIssueOnWeb } from "./issue-permissions";
import {
  buildContentAddressedMediaR2Key, buildIssueMediaR2Key, createR2PresignedUrl, isR2Configured, isValidBimsyncR2Key,
  isValidIssueMediaR2Key, ISSUE_MEDIA_TOKEN_TTL_SECONDS, putR2ObjectBytes,
  signIssueMediaToken, type IssueMediaTokenScope,
  verifyR2ObjectExists,
} from "./r2-storage";
import { createServiceSupabase } from "./supabase";
import type { BimIssueModel, BuildingIssueSnapshotPayload, BuildingIssueSummary, IssueMediaReference, SyncImportSummary, TeamMemberModel } from "./types";

type BuildingScope = { projectId: string; buildingId: string };
export type SnapshotPackageRow = { package_id: string; projection_cursor: number; created_at_utc: string; storage_provider?: string; storage_key?: string | null };
export type SnapshotRow = {
  project_id: string;
  building_id: string;
  revision: number;
  package_cursor: number;
  watermark_package_id: string;
  watermark_created_utc: string | null;
  issues_json: BimIssueModel[];
  tombstones_json: string[];
  team_members_json: TeamMemberModel[];
  last_sync_json: SyncImportSummary | null;
  issue_summary_json: BuildingIssueSummary & { compactedThroughCursor?: number };
  updated_at_utc: string;
};

const PACKAGE_BATCH = 12;
const SNAPSHOTS = "cloud_building_issue_snapshots";
const PACKAGES = "cloud_sync_packages";
export const DIRECT_MEDIA_PACKAGE_ID = "direct";

export function isIssueWorkspaceId(id: string): boolean {
  return /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(id);
}

export { isMissingIssueSnapshotSchema } from "./cloud-issues-relational";

export async function syncCommittedProjection(svc: SupabaseClient, scope: BuildingScope, snapshot: SnapshotRow, signal: AbortSignal) {
  try {
    await syncRelationalIssueProjection(svc, scope, snapshot.issues_json, snapshot.tombstones_json,
      AbortSignal.any([signal, AbortSignal.timeout(3000)]), snapshot.revision);
  } catch {
    // The authoritative snapshot already committed. The next commit can catch up the projection.
    console.warn("Cloud issue relational projection deferred.");
  }
}

async function readPackageBytes(svc: SupabaseClient, scope: BuildingScope, pkg: SnapshotPackageRow, signal: AbortSignal): Promise<Uint8Array> {
  if (pkg.storage_provider === "r2") {
    const key = pkg.storage_key || "";
    if (!isValidBimsyncR2Key(key, scope.projectId, scope.buildingId)) throw new Error("Invalid package storage key.");
    const url = createR2PresignedUrl({ method: "GET", key });
    if (!url) throw new Error("R2 is not configured.");
    const response = await fetch(url, { cache: "no-store", signal });
    if (!response.ok) throw new Error(`Could not download Cloud Sync package (HTTP ${response.status}).`);
    return new Uint8Array(await response.arrayBuffer());
  }
  const { data, error } = await svc.from(PACKAGES).select("package_base64")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
    .eq("package_id", pkg.package_id).abortSignal(signal).maybeSingle();
  if (error || !data?.package_base64) throw new Error("Could not load inline Cloud Sync package.");
  return Buffer.from(data.package_base64, "base64");
}

function mediaScope(scope: BuildingScope, issueId: string, media: IssueMediaReference & { id: string; fileName?: string }, kind: IssueMediaTokenScope["kind"]): IssueMediaTokenScope | null {
  if (!media.archivePackageId || !media.archivePath || !isIssueMediaArchivePath(media.archivePath, kind)) return null;
  return { ...scope, issueId, mediaId: media.id, pkgId: media.archivePackageId, path: media.archivePath, kind,
    ...(media.fileName ? { fileName: media.fileName } : {}),
    ...(media.contentSha256 ? { sha256: media.contentSha256 } : {}) };
}

function contentAddressedKey(ref: IssueMediaTokenScope, hash = ref.sha256): string | undefined {
  if (!hash || !/^[a-f0-9]{64}$/.test(hash)) return undefined;
  return buildContentAddressedMediaR2Key(ref.projectId, hash, /\.([a-z0-9]{1,10})$/i.exec(ref.path)?.[1] ?? "bin");
}

export function decorateIssueMedia(issues: BimIssueModel[], scope: BuildingScope, expires: number): BimIssueModel[] {
  const decorate = <T extends IssueMediaReference & { id: string; fileName?: string }>(issueId: string, item: T, kind: IssueMediaTokenScope["kind"]): T => {
    const ref = mediaScope(scope, issueId, item, kind);
    if (!ref) return item;
    const r2Key = contentAddressedKey(ref) ?? buildIssueMediaR2Key(ref);
    const sig = signIssueMediaToken(ref, expires);
    if (!sig) throw new Error("Issue media signing secret is not configured.");
    const params = new URLSearchParams({ ...ref, exp: String(expires), sig });
    return { ...item, r2Key, mediaUrl: `/api/issues/media?${params}` };
  };
  return issues.map((issue) => ({
    ...issue,
    images: issue.images.map((item) => decorate(issue.id, item, "image")),
    attachments: issue.attachments?.map((item) => decorate(issue.id, item, "attachment")),
  }));
}

function toPayload(
  snapshot: SnapshotRow,
  scope: BuildingScope,
  mediaValidUntil?: number,
  publishedOnly = false,
  excludeClosed = false
): BuildingIssueSnapshotPayload {
  const expires = Math.min(Math.floor(Date.now() / 1000) + ISSUE_MEDIA_TOKEN_TTL_SECONDS, mediaValidUntil ?? Infinity);
  const issues =
    publishedOnly || excludeClosed
      ? snapshot.issues_json.filter(
          (issue) =>
            (!publishedOnly || issue.isPublished !== false) &&
            (!excludeClosed || issue.status !== "Closed")
        )
      : snapshot.issues_json;
  const lastSync = publishedOnly && snapshot.last_sync_json
    ? { ...snapshot.last_sync_json, deletedSourceTombstones: undefined }
    : snapshot.last_sync_json;
  return {
    ...scope, revision: snapshot.revision, watermarkPackageId: snapshot.watermark_package_id,
    watermarkCreatedAtUtc: snapshot.watermark_created_utc,
    issues: decorateIssueMedia(issues, scope, expires),
    ...(!publishedOnly ? { deletedIssueIds: snapshot.tombstones_json } : {}),
    teamMembers: snapshot.team_members_json, lastSync,
    issueSummary:
      publishedOnly || excludeClosed
        ? computeBuildingIssueSummary(issues, snapshot.issue_summary_json)
        : snapshot.issue_summary_json,
    serverTimeUtc: new Date().toISOString(),
    mediaExpiresAtUtc: new Date(expires * 1000).toISOString(),
  };
}

export type IssueSnapshotResult =
  | { fallbackToLegacyPull: true }
  | { notFound: true }
  | { unchanged: true; revision: number; serverTimeUtc: string }
  | BuildingIssueSnapshotPayload;

export async function getBuildingIssueSnapshot(
  scope: BuildingScope,
  options: { sinceRevision?: number; forceRebuild?: boolean; signal?: AbortSignal; client?: SupabaseClient; omitMediaUrls?: boolean; mediaValidUntil?: number;
    publishedOnly?: boolean; excludeClosed?: boolean; warmPackageId?: string; onWarmArchive?: (zip: JSZip, issues: BimIssueModel[]) => void } = {},
): Promise<IssueSnapshotResult> {
  const svc = options.client ?? createServiceSupabase();
  if (!svc || !isIssueWorkspaceId(scope.projectId) || !isIssueWorkspaceId(scope.buildingId)) return { fallbackToLegacyPull: true };
  const signal = options.signal ?? AbortSignal.timeout(55000);
  let conflicts = 0;

  // Commit in bounded batches so a timed-out request can resume from the last committed row.
  while (true) {
    signal.throwIfAborted();
    const { data: header, error: headerError } = await svc.from(SNAPSHOTS).select("revision,package_cursor,issue_summary_json")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).abortSignal(signal).maybeSingle();
    if (isMissingIssueSnapshotSchema(headerError)) return { fallbackToLegacyPull: true };
    if (headerError) throw new Error("Could not load the issue snapshot revision.");
    // Retained archives cannot reconstruct a compacted snapshot. Its committed checkpoint is
    // the baseline even on a forced refresh, while newer packages still replay through CAS.
    const rebuild = Boolean(options.forceRebuild && !header?.issue_summary_json?.compactedThroughCursor);

    const { data: queue, error: queueError } = await svc.from(PACKAGES)
      .select("package_id,projection_cursor,created_at_utc,storage_provider,storage_key")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
      .gt("projection_cursor", rebuild ? 0 : header?.package_cursor ?? 0)
      .order("projection_cursor", { ascending: true }).limit(PACKAGE_BATCH).abortSignal(signal);
    if (isMissingIssueSnapshotSchema(queueError)) return { fallbackToLegacyPull: true };
    if (queueError) throw new Error("Could not list pending Cloud Sync packages.");
    if (header && !options.forceRebuild && !queue.length && header.revision === options.sinceRevision) {
      return { unchanged: true, revision: header.revision, serverTimeUtc: new Date().toISOString() };
    }

    const { data: row, error: readError } = await svc.from(SNAPSHOTS).select("*")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).abortSignal(signal).maybeSingle();
    if (readError) throw new Error("Could not read the building issue snapshot.");
    const current = row as SnapshotRow | null;
    if (current?.revision !== header?.revision) continue;
    if (current && !rebuild && !queue.length) {
      return options.omitMediaUrls ? { unchanged: true, revision: current.revision, serverTimeUtc: new Date().toISOString() } :
        toPayload(current, scope, options.mediaValidUntil, options.publishedOnly, options.excludeClosed);
    }
    if (!current) {
      const { data: building, error } = await svc.from("buildings").select("id")
        .eq("project_id", scope.projectId).eq("id", scope.buildingId).abortSignal(signal).maybeSingle();
      if (error) throw new Error("Could not verify the building.");
      if (!building) return { notFound: true };
    }

    let issues = rebuild ? [] : current?.issues_json ?? [];
    const tombstones = new Set(rebuild ? [] : current?.tombstones_json ?? []);
    let teamMembers = rebuild ? [] : current?.team_members_json ?? [];
    let lastSync = rebuild ? null : current?.last_sync_json ?? null;
    let cursor = rebuild ? 0 : current?.package_cursor ?? 0;
    let packageId = rebuild ? "" : current?.watermark_package_id ?? "";
    let watermarkTime = rebuild ? null : current?.watermark_created_utc ?? null;
    let packages = queue as SnapshotPackageRow[];
    let teamDirectoryChanged = false;
    while (packages.length) {
      const parsed = await mapWithConcurrency(packages, 4, async (pkg) => {
        const bytes = await readPackageBytes(svc, scope, pkg, signal);
        signal.throwIfAborted();
        if (options.onWarmArchive && options.warmPackageId === pkg.package_id) {
          const zip = await JSZip.loadAsync(bytes);
          const result = await parseBimsyncArchive(zip, [], [], false, pkg.package_id);
          options.onWarmArchive(zip, result.issues);
          return result;
        }
        return parseBimsyncArchive(bytes, [], [], false, pkg.package_id);
      });
      signal.throwIfAborted();
      for (const [index, pkg] of packages.entries()) {
        const result = parsed[index];
        lastSync = mergeSourceHistory(lastSync, issues, result);
        for (const id of result.deletedIssueIds) tombstones.add(id.toLowerCase());
        // R3: the server receive time bounds client clocks; R2 keeps display ids canonical.
        issues = mergeProjectedIssues(issues, result.issues, Array.from(tombstones), { serverReceivedAtUtc: pkg.created_at_utc });
        if (result.teamMembers.length) {
          teamMembers = result.teamMembers;
          teamDirectoryChanged = true;
        }

        cursor = pkg.projection_cursor;
        packageId = pkg.package_id;
        watermarkTime = pkg.created_at_utc;
      }
      if (!rebuild || packages.length < PACKAGE_BATCH) break;
      // A forced rebuild keeps the previous snapshot readable until the entire replay is ready.
      const next = await svc.from(PACKAGES).select("package_id,projection_cursor,created_at_utc,storage_provider,storage_key")
        .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).gt("projection_cursor", cursor)
        .order("projection_cursor", { ascending: true }).limit(PACKAGE_BATCH).abortSignal(signal);
      if (next.error) throw new Error("Could not continue rebuilding the issue snapshot.");
      packages = next.data;
    }

    // R7: project_members is the team-directory source of truth; suspended members never project.
    if (teamDirectoryChanged) {
      teamMembers = excludeSuspendedTeamMembers(teamMembers, await listSuspendedProjectMembers(svc, scope.projectId, signal));
    }

    const snapshot: SnapshotRow = {
      project_id: scope.projectId, building_id: scope.buildingId,
      revision: (current?.revision ?? 0) + 1, package_cursor: cursor,
      watermark_package_id: packageId, watermark_created_utc: watermarkTime,
      issues_json: issues, tombstones_json: Array.from(tombstones), team_members_json: teamMembers,
      last_sync_json: lastSync, updated_at_utc: new Date().toISOString(),
      issue_summary_json: { ...computeBuildingIssueSummary(issues, {
        lastPackageId: packageId, lastSyncUtc: watermarkTime ?? undefined,
        sourceHostApp: lastSync?.sourceHostApp, sourceModelName: lastSync?.sourceModelName,
      }), compactedThroughCursor: current?.issue_summary_json.compactedThroughCursor },
    };
    const commit = await svc.rpc("fn_commit_building_issue_snapshot", {
      expected_revision: current?.revision ?? 0, payload: snapshot,
    }).abortSignal(signal);
    if (isMissingIssueSnapshotSchema(commit.error)) return { fallbackToLegacyPull: true };
    if (commit.error) throw new Error("Could not commit the building issue snapshot.");
    if (!commit.data) {
      if (++conflicts >= 5) throw new Error("Issue snapshot is busy. Retry the request.");
      continue;
    }
    await syncCommittedProjection(svc, scope, snapshot, signal);
    if (rebuild || queue.length < PACKAGE_BATCH) {
      return options.omitMediaUrls ? { unchanged: true, revision: snapshot.revision, serverTimeUtc: new Date().toISOString() } :
        toPayload(snapshot, scope, options.mediaValidUntil, options.publishedOnly, options.excludeClosed);
    }
  }
}

/**
 * R7: drops team-directory rows for members suspended in Supabase `project_members` (the team
 * directory source of truth) so a stale `.bimsync` directory cannot re-surface them as assignable.
 */
export function excludeSuspendedTeamMembers<T extends { displayName?: string; email?: string }>(
  members: T[],
  suspended: { email?: string | null; display_name?: string | null }[]
): T[] {
  if (!suspended.length) return members;
  const emails = new Set(suspended.map((s) => String(s.email ?? "").trim().toLowerCase()).filter(Boolean));
  const names = new Set(suspended.map((s) => String(s.display_name ?? "").trim().toLowerCase()).filter(Boolean));
  return members.filter((m) => {
    const email = String(m.email ?? "").trim().toLowerCase();
    if (email) return !emails.has(email);
    return !names.has(String(m.displayName ?? "").trim().toLowerCase());
  });
}

export async function listSuspendedProjectMembers(svc: SupabaseClient, projectId: string, signal: AbortSignal):
  Promise<{ email?: string | null; display_name?: string | null }[]> {
  try {
    const { data, error } = await svc.from("project_members").select("email,display_name")
      .eq("project_id", projectId).eq("is_suspended", true).abortSignal(signal);
    return error || !Array.isArray(data) ? [] : data;
  } catch {
    return []; // Older schemas without is_suspended / display_name keep the bundled directory.
  }
}

/**
 * R7: committed issues + team directory used to RBAC-validate an incoming package. Catches the
 * projection up first so a just-pushed reassignment is honoured. `{ issues: [] }` when Supabase /
 * the snapshot schema is unavailable (Local Dev Store); `null` on a transient read failure.
 */
export async function getSnapshotStateForRbac(scope: BuildingScope):
  Promise<{ issues: BimIssueModel[]; teamMembers: TeamMemberModel[] } | null> {
  const svc = createServiceSupabase();
  if (!svc || !isIssueWorkspaceId(scope.projectId) || !isIssueWorkspaceId(scope.buildingId)) return { issues: [], teamMembers: [] };
  try {
    const result = await getBuildingIssueSnapshot(scope, { client: svc, signal: AbortSignal.timeout(8000) });
    if ("issues" in result) return { issues: result.issues, teamMembers: result.teamMembers ?? [] };
    if ("fallbackToLegacyPull" in result || "notFound" in result) return { issues: [], teamMembers: [] };
  } catch {
    // Projection busy or timed out: validate against the last committed snapshot instead.
  }
  try {
    const rbacSignal = AbortSignal.timeout(4000);
    const { data, error } = await svc.from(SNAPSHOTS).select("package_cursor,issues_json,team_members_json")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
      .abortSignal(rbacSignal).maybeSingle();
    if (isMissingIssueSnapshotSchema(error)) return { issues: [], teamMembers: [] };
    if (error) return null;
    const row = data as {
      package_cursor?: number | null;
      issues_json?: BimIssueModel[] | null;
      team_members_json?: TeamMemberModel[] | null;
    } | null;
    const snapshotCursor = typeof row?.package_cursor === "number" ? row.package_cursor : 0;
    const { data: pendingPkgs, error: pendingErr } = await svc.from(PACKAGES)
      .select("projection_cursor")
      .eq("project_id", scope.projectId)
      .eq("building_id", scope.buildingId)
      .gt("projection_cursor", snapshotCursor)
      .limit(1)
      .abortSignal(AbortSignal.timeout(3000));
    if (isMissingIssueSnapshotSchema(pendingErr)) return { issues: [], teamMembers: [] };
    if (pendingErr || (Array.isArray(pendingPkgs) && pendingPkgs.length > 0)) return null;

    const rawMembers = Array.isArray(row?.team_members_json) ? row.team_members_json : [];
    const suspended = await listSuspendedProjectMembers(svc, scope.projectId, AbortSignal.timeout(2000));
    return {
      issues: Array.isArray(row?.issues_json) ? row.issues_json : [],
      teamMembers: excludeSuspendedTeamMembers(rawMembers, suspended),
    };
  } catch {
    return null;
  }
}

export async function projectPackageIntoBuildingSnapshot(scope: BuildingScope, warmPackageId?: string): Promise<(() => Promise<void>) | undefined> {
  let warm: (() => Promise<void>) | undefined;
  try {
    await getBuildingIssueSnapshot(scope, { signal: AbortSignal.timeout(3800), omitMediaUrls: true, warmPackageId,
      onWarmArchive: (zip, issues) => { warm = () => warmArchiveMedia(scope, zip, issues); } });
  } catch (error) {
    // The accepted transport package remains available for read-through catch-up.
    console.warn("Cloud Sync issue projection deferred:", error instanceof Error ? error.message : "Unknown error");
  }
  return warm ?? (warmPackageId ? () => warmPackageMedia(scope, warmPackageId) : undefined);
}

/**
 * R2: canonical `issueId (lowercase) -> displayId` map from the committed building snapshot.
 * `undefined` (field omitted in API responses) when Supabase / the snapshot schema is unavailable,
 * e.g. the Local Dev Store, so older clients and local mode keep their current behaviour.
 */
export async function getCanonicalDisplayIds(scope: BuildingScope): Promise<Record<string, string> | undefined> {
  const svc = createServiceSupabase();
  if (!svc) return undefined;
  try {
    const { data, error } = await svc.from(SNAPSHOTS).select("issues_json")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
      .abortSignal(AbortSignal.timeout(3000)).maybeSingle();
    if (error || !data) return undefined;
    const issues = (data as { issues_json?: BimIssueModel[] | null }).issues_json;
    return Array.isArray(issues) ? collectCanonicalDisplayIds(issues) : undefined;
  } catch {
    return undefined;
  }
}

export async function findIssueMediaScope(
  scope: BuildingScope,
  issueId: string,
  mediaId: string,
  kind: IssueMediaTokenScope["kind"],
  viewer?: { isAdmin: boolean; userTokens: string[] }
): Promise<IssueMediaTokenScope | null> {
  const svc = createServiceSupabase();
  if (!svc) return null;
  const { data } = await svc.from(SNAPSHOTS).select("issues_json")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).maybeSingle();
  const issue = (data?.issues_json as BimIssueModel[] | undefined)?.find((item) => item.id === issueId);
  if (viewer && issue && !canViewIssueOnWeb({ issue, isAdmin: viewer.isAdmin, userTokens: viewer.userTokens })) {
    return null;
  }
  const media = (kind === "image" ? issue?.images : issue?.attachments)?.find((item) => item.id === mediaId);
  return media ? mediaScope(scope, issueId, media, kind) : null;
}

function imageContentType(path: string): string | null {
  if (/\.png$/i.test(path)) return "image/png";
  if (/\.jpe?g$/i.test(path)) return "image/jpeg";
  if (/\.webp$/i.test(path)) return "image/webp";
  return null;
}

function contentTypeForMedia(ref: IssueMediaTokenScope): string | null {
  return ref.kind === "attachment" ? "application/octet-stream" : imageContentType(ref.path);
}

export async function warmPackageMedia(scope: BuildingScope, packageId: string): Promise<void> {
  if (!isR2Configured()) return;
  const svc = createServiceSupabase();
  if (!svc) return;
  const signal = AbortSignal.timeout(15000);
  const { data: pkg, error } = await svc.from(PACKAGES).select("package_id,storage_provider,storage_key")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
    .eq("package_id", packageId).abortSignal(signal).maybeSingle();
  if (error || !pkg) return;
  const archive = await JSZip.loadAsync(await readPackageBytes(svc, scope, pkg as SnapshotPackageRow, signal));
  const parsed = await parseBimsyncArchive(archive, [], [], false, packageId);
  await warmArchiveMedia(scope, archive, parsed.issues);
}

type MediaHash = { ref: IssueMediaTokenScope; sha256: string };

function collectMediaRefs(scope: BuildingScope, issues: BimIssueModel[], pkgId?: string): IssueMediaTokenScope[] {
  const refs: IssueMediaTokenScope[] = [];
  for (const issue of issues) {
    const add = (media: (IssueMediaReference & { id: string; fileName?: string })[], kind: IssueMediaTokenScope["kind"]) => {
      for (const entry of media) {
        if (pkgId && entry.archivePackageId !== pkgId) continue;
        const ref = mediaScope(scope, issue.id, entry, kind);
        if (ref) refs.push(ref);
        else if (pkgId) throw new Error("A media archive reference is invalid.");
      }
    };
    add(issue.images, "image");
    add(issue.attachments ?? [], "attachment");
  }
  return refs;
}

async function uploadAddressedMedia(ref: IssueMediaTokenScope, bytes: Uint8Array): Promise<MediaHash | null> {
  const type = imageContentType(ref.path) ?? contentTypeForMedia(ref);
  if (!type || bytes.length === 0) return null;
  const sha256 = createHash("sha256").update(bytes).digest("hex");
  if (ref.sha256 && ref.sha256 !== sha256) return null;
  const key = contentAddressedKey(ref, sha256)!;
  const exists = await verifyR2ObjectExists(key);
  return (exists.ok || await putR2ObjectBytes(key, bytes, type)) ? { ref, sha256 } : null;
}

function applyMediaHashes(issues: BimIssueModel[], hashes: MediaHash[]): BimIssueModel[] {
  const identity = (kind: IssueMediaTokenScope["kind"], issue: string, id: string, pkg?: string, path?: string) =>
    JSON.stringify([kind, issue, id, pkg, path]);
  const byIdentity = new Map(hashes.map(({ ref, sha256 }) => [identity(ref.kind, ref.issueId, ref.mediaId, ref.pkgId, ref.path), sha256]));
  return issues.map((issue) => {
    const update = <T extends IssueMediaReference & { id: string }>(items: T[], kind: IssueMediaTokenScope["kind"]) =>
      items.map((item) => {
        const contentSha256 = byIdentity.get(identity(kind, issue.id, item.id, item.archivePackageId, item.archivePath));
        return contentSha256 ? { ...item, contentSha256 } : item;
      });
    return { ...issue, images: update(issue.images, "image"), attachments: issue.attachments && update(issue.attachments, "attachment") };
  });
}

export async function loadSnapshot(svc: SupabaseClient, scope: BuildingScope, signal: AbortSignal): Promise<SnapshotRow | null> {
  const { data, error } = await svc.from(SNAPSHOTS).select("*")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).abortSignal(signal).maybeSingle();
  if (error) throw new Error("Could not read the building issue snapshot.");
  return data as SnapshotRow | null;
}

async function commitSnapshotMedia(svc: SupabaseClient, current: SnapshotRow, hashes: MediaHash[], signal: AbortSignal, through?: number): Promise<boolean> {
  const snapshot: SnapshotRow = {
    ...current, revision: current.revision + 1, updated_at_utc: new Date().toISOString(),
    issues_json: applyMediaHashes(current.issues_json, hashes),
    issue_summary_json: through === undefined ? current.issue_summary_json : {
      ...current.issue_summary_json, compactedThroughCursor: Math.max(through, current.issue_summary_json.compactedThroughCursor ?? 0),
    },
  };
  const { data, error } = await svc.rpc("fn_commit_building_issue_snapshot", {
    expected_revision: current.revision, payload: snapshot,
  }).abortSignal(signal);
  if (error) throw new Error("Could not persist content-addressed media in the issue snapshot.");
  if (data) await syncCommittedProjection(svc, { projectId: current.project_id, buildingId: current.building_id }, snapshot, signal);
  return Boolean(data);
}

async function persistMediaHashes(scope: BuildingScope, hashes: MediaHash[]): Promise<boolean> {
  if (!hashes.length) return false;
  const svc = createServiceSupabase();
  if (!svc) return false;
  const signal = AbortSignal.timeout(10000);
  for (let attempt = 0; attempt < 4; attempt++) {
    const current = await loadSnapshot(svc, scope, signal);
    if (!current) return false;
    if (await commitSnapshotMedia(svc, current, hashes, signal)) return true;
  }
  return false;
}

async function warmArchiveMedia(scope: BuildingScope, archive: JSZip, issues: BimIssueModel[]): Promise<void> {
  if (!isR2Configured()) return;
  const hashes = await mapWithConcurrency(collectMediaRefs(scope, issues), 4, async (ref) => {
    try {
      const bytes = await extractSingleMediaFromBimsync(archive, ref.path);
      return bytes ? await uploadAddressedMedia(ref, bytes) : null;
    } catch { return null; }
  });
  await persistMediaHashes(scope, hashes.filter((hash): hash is MediaHash => Boolean(hash)));
}

export async function preparePackageCompaction(svc: SupabaseClient, scope: BuildingScope, pkg: SnapshotPackageRow): Promise<boolean> {
  if (!isR2Configured()) return false;
  const signal = AbortSignal.timeout(30000);
  let archive: Promise<JSZip> | undefined;
  for (let attempt = 0; attempt < 4; attempt++) {
    const snapshot = await loadSnapshot(svc, scope, signal);
    if (!snapshot || pkg.projection_cursor > snapshot.package_cursor) return false;
    const hashes = await mapWithConcurrency(collectMediaRefs(scope, snapshot.issues_json, pkg.package_id), 4, async (ref) => {
      const key = contentAddressedKey(ref);
      if (key && (await verifyR2ObjectExists(key)).ok) return { ref, sha256: ref.sha256! };
      archive ??= readPackageBytes(svc, scope, pkg, signal).then((bytes) => JSZip.loadAsync(bytes));
      const bytes = await extractSingleMediaFromBimsync(await archive, ref.path);
      return bytes ? uploadAddressedMedia(ref, bytes) : null;
    });
    if (hashes.some((hash) => hash === null)) return false;
    // Publish the safe checkpoint before deleting the ZIP so legacy URLs can resolve through it.
    if (await commitSnapshotMedia(svc, snapshot, hashes as MediaHash[], signal, pkg.projection_cursor)) return true;
  }
  return false;
}

export async function resolveIssueMediaBytes(
  ref: IssueMediaTokenScope,
  options?: { preferBytes?: boolean }
): Promise<
  | { redirect: string }
  | { bytes: Uint8Array; headers: Record<string, string>; backfill?: () => Promise<boolean> }
  | null
> {
  if (!isIssueMediaArchivePath(ref.path, ref.kind)) return null;
  const type = contentTypeForMedia(ref);
  if (!type) return null;
  const preferBytes = Boolean(options?.preferBytes);
  const fileName = (ref.fileName || "attachment").replace(/[\x00-\x1f\x7f/\\]/g, "_");
  const disposition = ref.kind === "attachment" ? `attachment; filename*=UTF-8''${encodeURIComponent(fileName).replace(/'/g, "%27")}` : undefined;
  const headers = { "Content-Type": type, "X-Content-Type-Options": "nosniff",
    ...(disposition ? { "Content-Disposition": disposition } : {}) };
  const addressed = async (scope: IssueMediaTokenScope) => {
    const key = contentAddressedKey(scope);
    if (!key || !isR2Configured()) return null;
    const url = createR2PresignedUrl({ method: "GET", key, expiresInSeconds: 120 });
    if (!url) return null;
    if (scope.kind === "image" && !preferBytes) return (await verifyR2ObjectExists(key)).ok ? { redirect: url } : null;
    // Identical attachments can have different names, and fetch()/CORS callers need same-origin bytes instead of cross-origin R2 redirects.
    try {
      const response = await fetch(url, { cache: "no-store", signal: AbortSignal.timeout(10000) });
      return response.ok ? { bytes: new Uint8Array(await response.arrayBuffer()), headers } : null;
    } catch { return null; }
  };
  const primary = await addressed(ref);
  if (primary) return primary;
  const key = buildIssueMediaR2Key(ref);
  const cacheReady = isR2Configured() && isValidIssueMediaR2Key(key, ref.projectId, ref.buildingId);
  if (cacheReady) {
    const head = createR2PresignedUrl({ method: "HEAD", key, expiresInSeconds: 120 });
    const redirect = createR2PresignedUrl({ method: "GET", key, expiresInSeconds: 120 });
    if (preferBytes && redirect) {
      const cached = await fetch(redirect, { cache: "no-store", signal: AbortSignal.timeout(10000) }).catch(() => null);
      if (cached?.ok) return { bytes: new Uint8Array(await cached.arrayBuffer()), headers };
    } else if (head && redirect) {
      const cached = await fetch(head, { method: "HEAD", cache: "no-store", signal: AbortSignal.timeout(3500) }).catch(() => null);
      if (cached?.ok) return { redirect };
    }
  }
  if (cacheReady && !ref.sha256) {
    const current = await findIssueMediaScope(ref, ref.issueId, ref.mediaId, ref.kind).catch(() => null);
    if (current?.sha256 && current.pkgId === ref.pkgId && current.path === ref.path) {
      const migrated = await addressed({ ...ref, sha256: current.sha256 });
      if (migrated) return migrated;
    }
  }
  if (ref.pkgId === DIRECT_MEDIA_PACKAGE_ID) {
    return null;
  }
  const svc = createServiceSupabase();
  if (!svc) return null;
  const signal = AbortSignal.timeout(20000);
  const { data: pkg, error } = await svc.from(PACKAGES).select("package_id,storage_provider,storage_key")
    .eq("project_id", ref.projectId).eq("building_id", ref.buildingId)
    .eq("package_id", ref.pkgId).abortSignal(signal).maybeSingle();
  if (error) throw new Error("Could not locate the Cloud Sync package.");
  if (!pkg) return null;
  const archive = await readPackageBytes(svc, ref, pkg as SnapshotPackageRow, signal);
  const bytes = await extractSingleMediaFromBimsync(archive, ref.path);
  return bytes ? {
    bytes,
    headers,
    ...(cacheReady ? { backfill: async () => {
      const hash = await uploadAddressedMedia(ref, bytes);
      return hash ? persistMediaHashes(ref, [hash]) : false;
    } } : {}),
  } : null;
}
