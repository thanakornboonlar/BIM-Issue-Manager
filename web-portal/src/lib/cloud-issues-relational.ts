import type { SupabaseClient } from "@supabase/supabase-js";
import type { BimIssueModel, IssueAttachmentEntry, IssueImageEntry, IssueStatus, IssueTimelineEntry } from "./types";

type Scope = { projectId: string; buildingId: string };
type ScopedRow = { project_id: string; building_id: string; issue_id: string };
type IssueRow = ScopedRow & {
  display_id: string;
  status: IssueStatus;
  updated_at_utc: string | null;
  payload_json: Omit<BimIssueModel, "timeline" | "images" | "attachments"> & { attachments?: [] };
};
type TimelineRow = ScopedRow & { position: number; entry_id: string; payload_json: IssueTimelineEntry };
type MediaRow = ScopedRow & { position: number; media_id: string } & (
  { kind: "image"; payload_json: IssueImageEntry } | { kind: "attachment"; payload_json: IssueAttachmentEntry }
);

export function isMissingIssueSnapshotSchema(error: { code?: string } | null): boolean {
  return ["42P01", "42703", "42883", "PGRST202", "PGRST205"].includes(error?.code ?? "");
}

export function projectIssuesToRelationalRows(scope: Scope, issues: BimIssueModel[]) {
  const issueRows: IssueRow[] = [];
  const timelineRows: TimelineRow[] = [];
  const mediaRows: MediaRow[] = [];
  for (const issue of issues) {
    const { timeline, images, attachments, ...payload } = issue;
    const identity: ScopedRow = { project_id: scope.projectId, building_id: scope.buildingId, issue_id: issue.id };
    issueRows.push({
      ...identity, display_id: issue.displayId, status: issue.status,
      updated_at_utc: Number.isFinite(Date.parse(issue.updatedAtUtc)) ? new Date(issue.updatedAtUtc).toISOString() : null,
      payload_json: attachments === undefined ? payload : { ...payload, attachments: [] },
    });
    timeline.forEach((entry, position) => timelineRows.push({ ...identity, position, entry_id: entry.id, payload_json: entry }));
    images.forEach((entry, position) => mediaRows.push({ ...identity, position, kind: "image", media_id: entry.id, payload_json: entry }));
    attachments?.forEach((entry, position) => mediaRows.push({ ...identity, position, kind: "attachment", media_id: entry.id, payload_json: entry }));
  }
  return { issueRows, timelineRows, mediaRows };
}

export function assembleIssuesFromRelationalRows(issueRows: IssueRow[], timelineRows: TimelineRow[], mediaRows: MediaRow[]): BimIssueModel[] {
  const identity = (row: ScopedRow) => JSON.stringify([row.project_id, row.building_id, row.issue_id]);
  const group = <T extends ScopedRow & { position: number }>(rows: T[]) => {
    const grouped = new Map<string, T[]>();
    for (const row of rows) {
      const key = identity(row);
      if (!grouped.has(key)) grouped.set(key, []);
      grouped.get(key)!.push(row);
    }
    for (const rows of grouped.values()) rows.sort((a, b) => a.position - b.position);
    return grouped;
  };
  const timeline = group(timelineRows);
  const media = group(mediaRows);
  return issueRows.map((row) => {
    const key = identity(row);
    const entries = media.get(key) ?? [];
    const attachments = entries.flatMap((entry) => entry.kind === "attachment" ? [entry.payload_json] : []);
    return {
      ...row.payload_json,
      timeline: (timeline.get(key) ?? []).map((entry) => entry.payload_json),
      images: entries.flatMap((entry) => entry.kind === "image" ? [entry.payload_json] : []),
      ...(attachments.length || row.payload_json.attachments !== undefined ? { attachments } : {}),
    };
  });
}

export async function syncRelationalIssueProjection(
  svc: SupabaseClient, scope: Scope, issues: BimIssueModel[], tombstones: Iterable<string>, signal: AbortSignal, revision: number,
): Promise<boolean> {
  const deleted = new Set(Array.from(tombstones, (id) => id.toLowerCase()));
  const rows = projectIssuesToRelationalRows(scope, issues.filter((issue) => !deleted.has(issue.id.toLowerCase())));
  const { data, error } = await svc.rpc("fn_sync_relational_cloud_issues", {
    p_project_id: scope.projectId, p_building_id: scope.buildingId, p_revision: revision,
    p_issues: rows.issueRows, p_timeline: rows.timelineRows, p_media: rows.mediaRows, p_tombstones: [...deleted],
  }).abortSignal(signal);
  if (isMissingIssueSnapshotSchema(error)) return false;
  if (error) throw new Error("Could not update the relational issue projection.");
  return data === true;
}

/** Opt-in read for callers that already have the authoritative snapshot revision. */
export async function queryRelationalBuildingIssues(
  svc: SupabaseClient, scope: Scope, snapshot: { revision: number; issues: BimIssueModel[] },
  options: { status?: IssueStatus; offset?: number; limit?: number; signal?: AbortSignal } = {},
) {
  const offset = Math.max(0, Math.trunc(options.offset ?? 0));
  const limit = Math.min(100, Math.max(1, Math.trunc(options.limit ?? 50)));
  const updated = (issue: BimIssueModel) => {
    const timestamp = Date.parse(issue.updatedAtUtc);
    return Number.isFinite(timestamp) ? timestamp : -Infinity;
  };
  const filtered = snapshot.issues.filter((issue) => !options.status || issue.status === options.status)
    .sort((a, b) => updated(b) - updated(a) ||
      (a.id < b.id ? -1 : a.id === b.id ? 0 : 1));
  const fallback = { issues: filtered.slice(offset, offset + limit), total: filtered.length, source: "snapshot" as const };
  if (!filtered.length) return fallback;
  let query = svc.from("cloud_issues").select("*,cloud_issue_timeline(*),cloud_issue_media(*)", { count: "exact" })
    .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).eq("snapshot_revision", snapshot.revision);
  if (options.status) query = query.eq("status", options.status);
  const { data, count, error } = await query.order("updated_at_utc", { ascending: false, nullsFirst: false })
    .order("issue_id").range(offset, offset + limit - 1).abortSignal(options.signal ?? AbortSignal.timeout(3000));
  if (isMissingIssueSnapshotSchema(error)) return fallback;
  if (error) throw new Error("Could not read the relational issue projection.");
  if (count !== filtered.length || !data?.length) return fallback;
  const issues = assembleIssuesFromRelationalRows(data, data.flatMap((issue) => issue.cloud_issue_timeline),
    data.flatMap((issue) => issue.cloud_issue_media));
  const expected = new Map(fallback.issues.map((issue) => [issue.id, issue]));
  return issues.length === expected.size && issues.every((issue) => {
    const original = expected.get(issue.id);
    return original && issue.timeline.length === original.timeline.length && issue.images.length === original.images.length &&
      (issue.attachments?.length ?? 0) === (original.attachments?.length ?? 0);
  }) ? { issues, total: count, source: "relational" as const } : fallback;
}
