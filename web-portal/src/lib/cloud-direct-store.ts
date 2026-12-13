import type { SupabaseClient } from "@supabase/supabase-js";
import { randomUUID } from "node:crypto";
import { computeBuildingIssueSummary } from "./building-issue-cache";
import { applyCloudDirectMutations, type CloudDirectMutateRequest } from "./cloud-direct-mutate";
import {
  decorateIssueMedia,
  excludeSuspendedTeamMembers,
  getBuildingIssueSnapshot,
  isIssueWorkspaceId,
  isMissingIssueSnapshotSchema,
  listSuspendedProjectMembers,
  loadSnapshot,
  syncCommittedProjection,
  type SnapshotRow,
} from "./cloud-issues-store";
import { ISSUE_MEDIA_TOKEN_TTL_SECONDS } from "./r2-storage";
import { createServiceSupabase } from "./supabase";
import type { BimIssueModel } from "./types";

export const DIRECT_MEDIA_PACKAGE_ID = "direct";

export type DirectMutationCommitResult =
  | {
      ok: true;
      revision: number;
      serverTimeUtc: string;
      canonicalDisplayIds: Record<string, string>;
      committedIssues: BimIssueModel[];
      deletedIssueIds: string[];
      deduplicated?: boolean;
    }
  | {
      ok: false;
      status: number;
      error: string;
      violatedIssueIds?: string[];
    };

export async function commitDirectBuildingIssueSnapshotMutation(params: {
  scope: { projectId: string; buildingId: string };
  request: CloudDirectMutateRequest;
  actor: { displayName?: string | null; email?: string | null };
  isAdmin: boolean;
  client?: SupabaseClient;
  signal?: AbortSignal;
}): Promise<DirectMutationCommitResult> {
  const { scope } = params;
  const svc = params.client ?? createServiceSupabase();
  if (!svc || !isIssueWorkspaceId(scope.projectId) || !isIssueWorkspaceId(scope.buildingId)) {
    return {
      ok: false,
      status: 503,
      error: "Supabase cloud snapshot database is required for Cloud-Direct mutations.",
    };
  }

  const signal = params.signal ?? AbortSignal.timeout(20000);
  const explicitBatchId = (params.request.batchId || "").trim();
  const batchId = explicitBatchId || randomUUID();

  // Catch up any queued legacy/.bimsync packages before mutating so package_cursor stays monotonic.
  try {
    const catchup = await getBuildingIssueSnapshot(scope, {
      client: svc,
      omitMediaUrls: true,
      signal: AbortSignal.any([signal, AbortSignal.timeout(8000)]),
    });
    if ("notFound" in catchup) {
      return { ok: false, status: 404, error: "Building not found." };
    }
    if ("fallbackToLegacyPull" in catchup) {
      return {
        ok: false,
        status: 503,
        error: "Cloud issue snapshot schema is not available on this server.",
      };
    }
  } catch (err) {
    return {
      ok: false,
      status: 503,
      error: err instanceof Error ? err.message : "Could not load building issue snapshot.",
    };
  }

  for (let attempt = 0; attempt < 5; attempt++) {
    signal.throwIfAborted();
    let current: SnapshotRow | null;
    try {
      current = await loadSnapshot(svc, scope, signal);
    } catch (err) {
      return {
        ok: false,
        status: 503,
        error: err instanceof Error ? err.message : "Could not read building issue snapshot.",
      };
    }

    if (!current) {
      const { data: building, error: bErr } = await svc.from("buildings").select("id")
        .eq("project_id", scope.projectId).eq("id", scope.buildingId).abortSignal(signal).maybeSingle();
      if (bErr) {
        return { ok: false, status: 503, error: "Could not verify building workspace." };
      }
      if (!building) {
        return { ok: false, status: 404, error: "Building not found." };
      }
    }

    if (
      explicitBatchId &&
      current &&
      (current.watermark_package_id === `direct:${explicitBatchId}` ||
        current.last_sync_json?.recentDirectBatchIds?.includes(explicitBatchId))
    ) {
      const canonicalDisplayIds: Record<string, string> = {};
      for (const issue of current.issues_json ?? []) {
        if (issue?.id && issue?.displayId) {
          canonicalDisplayIds[issue.id.toLowerCase()] = issue.displayId;
        }
      }
      return {
        ok: true,
        revision: current.revision,
        serverTimeUtc: current.watermark_created_utc ?? new Date().toISOString(),
        canonicalDisplayIds,
        committedIssues: [],
        deletedIssueIds: [],
        deduplicated: true,
      };
    }

    const suspended = await listSuspendedProjectMembers(svc, scope.projectId, signal);
    const teamMembers = excludeSuspendedTeamMembers(current?.team_members_json ?? [], suspended);
    const nowIso = new Date().toISOString();

    const applied = applyCloudDirectMutations({
      existingIssues: current?.issues_json ?? [],
      existingTombstones: current?.tombstones_json ?? [],
      teamMembers,
      lastSync: current?.last_sync_json ?? null,
      request: params.request,
      actor: params.actor,
      isAdmin: params.isAdmin,
      serverTimeUtc: nowIso,
    });
    if (!applied.ok) {
      return applied;
    }

    const watermarkPackageId = `direct:${batchId}`;
    const existingCursor = current?.package_cursor ?? 0;
    const compactedThroughCursor = Math.max(
      current?.issue_summary_json?.compactedThroughCursor ?? 0,
      existingCursor,
      1
    );

    const prevBatchIds = Array.isArray(current?.last_sync_json?.recentDirectBatchIds)
      ? current.last_sync_json.recentDirectBatchIds
      : [];
    const recentDirectBatchIds = [
      ...prevBatchIds.filter((id) => Boolean(id) && id !== batchId),
      batchId,
    ].slice(-32);

    const snapshot: SnapshotRow = {
      project_id: scope.projectId,
      building_id: scope.buildingId,
      revision: (current?.revision ?? 0) + 1,
      package_cursor: existingCursor,
      watermark_package_id: watermarkPackageId,
      watermark_created_utc: nowIso,
      issues_json: applied.issues,
      tombstones_json: applied.tombstones,
      team_members_json: teamMembers,
      last_sync_json: applied.lastSync
        ? { ...applied.lastSync, recentDirectBatchIds }
        : null,
      updated_at_utc: nowIso,
      issue_summary_json: {
        ...computeBuildingIssueSummary(applied.issues, {
          lastPackageId: watermarkPackageId,
          lastSyncUtc: nowIso,
          sourceHostApp: params.request.sourceHostApp || current?.last_sync_json?.sourceHostApp,
          sourceModelName: params.request.sourceModelName || current?.last_sync_json?.sourceModelName,
        }),
        compactedThroughCursor,
      },
    };

    const commit = await svc.rpc("fn_commit_building_issue_snapshot", {
      expected_revision: current?.revision ?? 0,
      payload: snapshot,
    }).abortSignal(signal);

    if (isMissingIssueSnapshotSchema(commit.error)) {
      return {
        ok: false,
        status: 503,
        error: "Cloud issue snapshot schema is not available on this server.",
      };
    }
    if (commit.error) {
      return {
        ok: false,
        status: 503,
        error: "Could not commit building issue mutation.",
      };
    }
    if (!commit.data) {
      continue; // CAS conflict — retry against newest revision.
    }

    await syncCommittedProjection(svc, scope, snapshot, signal);

    const committedIdSet = new Set(applied.committedIssueIds.map((id) => id.toLowerCase()));
    const committedSubset = snapshot.issues_json.filter((issue) =>
      committedIdSet.has(issue.id.toLowerCase())
    );
    const expires = Math.floor(Date.now() / 1000) + ISSUE_MEDIA_TOKEN_TTL_SECONDS;

    return {
      ok: true,
      revision: snapshot.revision,
      serverTimeUtc: nowIso,
      canonicalDisplayIds: applied.canonicalDisplayIds,
      committedIssues: decorateIssueMedia(committedSubset, scope, expires),
      deletedIssueIds: applied.deletedIssueIds,
    };
  }

  return {
    ok: false,
    status: 409,
    error: "Issue snapshot is busy due to concurrent edits. Please retry.",
  };
}
