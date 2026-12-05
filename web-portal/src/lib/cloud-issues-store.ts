import type { SupabaseClient } from "@supabase/supabase-js";
import { mergeSourceHistory } from "./issue-snapshot-merge";
import JSZip from "jszip";
import { computeBuildingIssueSummary, mapWithConcurrency } from "./building-issue-cache";
import { extractSingleMediaFromBimsync, isIssueMediaArchivePath, parseBimsyncArchive } from "./bimsync-parser";
import { collectCanonicalDisplayIds, mergeProjectedIssues } from "./issue-snapshot-merge";
import {
  buildIssueMediaR2Key, createR2PresignedUrl, isR2Configured, isValidBimsyncR2Key,
  isValidIssueMediaR2Key, ISSUE_MEDIA_TOKEN_TTL_SECONDS, putR2ObjectBytes,
  signIssueMediaToken, type IssueMediaTokenScope,
} from "./r2-storage";
import { createServiceSupabase } from "./supabase";
import type { BimIssueModel, BuildingIssueSnapshotPayload, BuildingIssueSummary, IssueMediaReference, SyncImportSummary, TeamMemberModel } from "./types";

type BuildingScope = { projectId: string; buildingId: string };
type PackageRow = { package_id: string; projection_cursor: number; created_at_utc: string; storage_provider?: string; storage_key?: string | null };
type SnapshotRow = {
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
  issue_summary_json: BuildingIssueSummary;
  updated_at_utc: string;
};

const PACKAGE_BATCH = 12;
const SNAPSHOTS = "cloud_building_issue_snapshots";
const PACKAGES = "cloud_sync_packages";

export function isIssueWorkspaceId(id: string): boolean {
  return /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(id);
}

export function isMissingIssueSnapshotSchema(error: { code?: string } | null): boolean {
  return error?.code === "42P01" || error?.code === "PGRST205" || error?.code === "42703" || error?.code === "PGRST202";
}

async function readPackageBytes(svc: SupabaseClient, scope: BuildingScope, pkg: PackageRow, signal: AbortSignal): Promise<Uint8Array> {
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
    ...(media.fileName ? { fileName: media.fileName } : {}) };
}

function decorateIssueMedia(issues: BimIssueModel[], scope: BuildingScope, expires: number): BimIssueModel[] {
  const decorate = <T extends IssueMediaReference & { id: string; fileName?: string }>(issueId: string, item: T, kind: IssueMediaTokenScope["kind"]): T => {
    const ref = mediaScope(scope, issueId, item, kind);
    if (!ref) return item;
    const r2Key = buildIssueMediaR2Key(ref);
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

function toPayload(snapshot: SnapshotRow, scope: BuildingScope, mediaValidUntil?: number, publishedOnly = false): BuildingIssueSnapshotPayload {
  const expires = Math.min(Math.floor(Date.now() / 1000) + ISSUE_MEDIA_TOKEN_TTL_SECONDS, mediaValidUntil ?? Infinity);
  const issues = publishedOnly ? snapshot.issues_json.filter((issue) => issue.isPublished !== false) : snapshot.issues_json;
  const lastSync = publishedOnly && snapshot.last_sync_json
    ? { ...snapshot.last_sync_json, deletedSourceTombstones: undefined }
    : snapshot.last_sync_json;
  return {
    ...scope, revision: snapshot.revision, watermarkPackageId: snapshot.watermark_package_id,
    watermarkCreatedAtUtc: snapshot.watermark_created_utc,
    issues: decorateIssueMedia(issues, scope, expires),
    ...(!publishedOnly ? { deletedIssueIds: snapshot.tombstones_json } : {}),
    teamMembers: snapshot.team_members_json, lastSync,
    issueSummary: publishedOnly ? computeBuildingIssueSummary(issues, snapshot.issue_summary_json) : snapshot.issue_summary_json,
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
    publishedOnly?: boolean; warmPackageId?: string; onWarmArchive?: (zip: JSZip, issues: BimIssueModel[]) => void } = {},
): Promise<IssueSnapshotResult> {
  const svc = options.client ?? createServiceSupabase();
  if (!svc || !isIssueWorkspaceId(scope.projectId) || !isIssueWorkspaceId(scope.buildingId)) return { fallbackToLegacyPull: true };
  const signal = options.signal ?? AbortSignal.timeout(55000);
  const rebuild = Boolean(options.forceRebuild);
  let conflicts = 0;

  // Commit in bounded batches so a timed-out request can resume from the last committed row.
  while (true) {
    signal.throwIfAborted();
    const { data: header, error: headerError } = await svc.from(SNAPSHOTS).select("revision,package_cursor")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).abortSignal(signal).maybeSingle();
    if (isMissingIssueSnapshotSchema(headerError)) return { fallbackToLegacyPull: true };
    if (headerError) throw new Error("Could not load the issue snapshot revision.");

    const { data: queue, error: queueError } = await svc.from(PACKAGES)
      .select("package_id,projection_cursor,created_at_utc,storage_provider,storage_key")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
      .gt("projection_cursor", rebuild ? 0 : header?.package_cursor ?? 0)
      .order("projection_cursor", { ascending: true }).limit(PACKAGE_BATCH).abortSignal(signal);
    if (isMissingIssueSnapshotSchema(queueError)) return { fallbackToLegacyPull: true };
    if (queueError) throw new Error("Could not list pending Cloud Sync packages.");
    if (header && !rebuild && !queue.length && header.revision === options.sinceRevision) {
      return { unchanged: true, revision: header.revision, serverTimeUtc: new Date().toISOString() };
    }

    const { data: row, error: readError } = await svc.from(SNAPSHOTS).select("*")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).abortSignal(signal).maybeSingle();
    if (readError) throw new Error("Could not read the building issue snapshot.");
    const current = row as SnapshotRow | null;
    if (current?.revision !== header?.revision) continue;
    if (current && !rebuild && !queue.length) {
      return options.omitMediaUrls ? { unchanged: true, revision: current.revision, serverTimeUtc: new Date().toISOString() } :
        toPayload(current, scope, options.mediaValidUntil, options.publishedOnly);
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
    let packages = queue as PackageRow[];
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
      issue_summary_json: computeBuildingIssueSummary(issues, {
        lastPackageId: packageId, lastSyncUtc: watermarkTime ?? undefined,
        sourceHostApp: lastSync?.sourceHostApp, sourceModelName: lastSync?.sourceModelName,
      }),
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
    if (rebuild || queue.length < PACKAGE_BATCH) {
      return options.omitMediaUrls ? { unchanged: true, revision: snapshot.revision, serverTimeUtc: new Date().toISOString() } :
        toPayload(snapshot, scope, options.mediaValidUntil, options.publishedOnly);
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

async function listSuspendedProjectMembers(svc: SupabaseClient, projectId: string, signal: AbortSignal):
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
    const { data, error } = await svc.from(SNAPSHOTS).select("issues_json,team_members_json")
      .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
      .abortSignal(AbortSignal.timeout(4000)).maybeSingle();
    if (isMissingIssueSnapshotSchema(error)) return { issues: [], teamMembers: [] };
    if (error) return null;
    const row = data as { issues_json?: BimIssueModel[] | null; team_members_json?: TeamMemberModel[] | null } | null;
    return { issues: Array.isArray(row?.issues_json) ? row.issues_json : [], teamMembers: Array.isArray(row?.team_members_json) ? row.team_members_json : [] };
  } catch {
    return null;
  }
}

export async function projectPackageIntoBuildingSnapshot(scope: BuildingScope, warmPackageId?: string): Promise<(() => Promise<void>) | undefined> {
  let warm: (() => Promise<void>) | undefined;
  try {
    await getBuildingIssueSnapshot(scope, { signal: AbortSignal.timeout(3800), omitMediaUrls: true, warmPackageId,
      onWarmArchive: (zip, issues) => { warm = () => warmWebArchiveImages(scope, zip, issues); } });
  } catch (error) {
    // The accepted transport package remains available for read-through catch-up.
    console.warn("Cloud Sync issue projection deferred:", error instanceof Error ? error.message : "Unknown error");
  }
  return warm ?? (warmPackageId ? () => warmWebPackageImages(scope, warmPackageId) : undefined);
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

export async function findIssueMediaScope(scope: BuildingScope, issueId: string, mediaId: string, kind: IssueMediaTokenScope["kind"]): Promise<IssueMediaTokenScope | null> {
  const svc = createServiceSupabase();
  if (!svc) return null;
  const { data } = await svc.from(SNAPSHOTS).select("issues_json")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).maybeSingle();
  const issue = (data?.issues_json as BimIssueModel[] | undefined)?.find((item) => item.id === issueId);
  const media = (kind === "image" ? issue?.images : issue?.attachments)?.find((item) => item.id === mediaId);
  return media ? mediaScope(scope, issueId, media, kind) : null;
}

function contentTypeForMedia(ref: IssueMediaTokenScope): string | null {
  if (ref.kind === "attachment") return "application/octet-stream";
  if (/\.png$/i.test(ref.path)) return "image/png";
  if (/\.jpe?g$/i.test(ref.path)) return "image/jpeg";
  if (/\.webp$/i.test(ref.path)) return "image/webp";
  return null;
}

export async function warmWebPackageImages(scope: BuildingScope, packageId: string): Promise<void> {
  if (!isR2Configured()) return;
  const svc = createServiceSupabase();
  if (!svc) return;
  const signal = AbortSignal.timeout(15000);
  const { data: pkg, error } = await svc.from(PACKAGES).select("package_id,storage_provider,storage_key")
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
    .eq("package_id", packageId).abortSignal(signal).maybeSingle();
  if (error || !pkg) return;
  const archive = await JSZip.loadAsync(await readPackageBytes(svc, scope, pkg as PackageRow, signal));
  const parsed = await parseBimsyncArchive(archive, [], [], false, packageId);
  await warmWebArchiveImages(scope, archive, parsed.issues);
}

async function warmWebArchiveImages(scope: BuildingScope, archive: JSZip, issues: BimIssueModel[]): Promise<void> {
  if (!isR2Configured()) return;
  const refs = issues.flatMap((issue) => issue.images.map((image) => mediaScope(scope, issue.id, image, "image")));
  await mapWithConcurrency(refs, 4, async (ref) => {
    if (!ref) return;
    const type = contentTypeForMedia(ref);
    const key = buildIssueMediaR2Key(ref);
    if (!type || !isValidIssueMediaR2Key(key, ref.projectId, ref.buildingId)) return;
    const bytes = await extractSingleMediaFromBimsync(archive, ref.path);
    if (bytes) await putR2ObjectBytes(key, bytes, type);
  });
}

export async function resolveIssueMediaBytes(ref: IssueMediaTokenScope): Promise<
  | { redirect: string }
  | { bytes: Uint8Array; headers: Record<string, string>; backfill?: () => Promise<boolean> }
  | null
> {
  if (!isIssueMediaArchivePath(ref.path, ref.kind)) return null;
  const type = contentTypeForMedia(ref);
  if (!type) return null;
  const fileName = (ref.fileName || "attachment").replace(/[\x00-\x1f\x7f/\\]/g, "_");
  const disposition = ref.kind === "attachment" ? `attachment; filename*=UTF-8''${encodeURIComponent(fileName).replace(/'/g, "%27")}` : undefined;
  const key = buildIssueMediaR2Key(ref);
  const cacheReady = isR2Configured() && isValidIssueMediaR2Key(key, ref.projectId, ref.buildingId);
  if (cacheReady) {
    const head = createR2PresignedUrl({ method: "HEAD", key, expiresInSeconds: 120 });
    const redirect = createR2PresignedUrl({ method: "GET", key, expiresInSeconds: 120 });
    if (head && redirect) {
      const cached = await fetch(head, { method: "HEAD", cache: "no-store", signal: AbortSignal.timeout(3500) }).catch(() => null);
      if (cached?.ok) return { redirect };
    }
  }
  const svc = createServiceSupabase();
  if (!svc) return null;
  const signal = AbortSignal.timeout(20000);
  const { data: pkg, error } = await svc.from(PACKAGES).select("package_id,storage_provider,storage_key")
    .eq("project_id", ref.projectId).eq("building_id", ref.buildingId)
    .eq("package_id", ref.pkgId).abortSignal(signal).maybeSingle();
  if (error) throw new Error("Could not locate the Cloud Sync package.");
  if (!pkg) return null;
  const archive = await readPackageBytes(svc, ref, pkg as PackageRow, signal);
  const bytes = await extractSingleMediaFromBimsync(archive, ref.path);
  return bytes ? {
    bytes,
    headers: { "Content-Type": type, "X-Content-Type-Options": "nosniff",
      ...(disposition ? { "Content-Disposition": disposition } : {}) },
    ...(cacheReady ? { backfill: () => putR2ObjectBytes(key, bytes, type, disposition) } : {}),
  } : null;
}
