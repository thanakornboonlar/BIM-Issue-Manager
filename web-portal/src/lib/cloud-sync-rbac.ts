import {
  canDeleteIssueOnWeb,
  canToggleIssuePublishOnWeb,
  normalizeWatcherList,
  resolveIssueParticipantRole,
  type IssueParticipantRole,
} from "./issue-permissions";
import type { BimIssueModel, IssueTimelineEntry } from "./types";

/**
 * R7: server-side RBAC for `.bimsync` package mutations (Web `web-push` and Desktop `push`).
 *
 * Endpoint auth only proves the caller may push *something* (writer role). This validator checks
 * *what* the package changes against the committed building snapshot, mirroring the per-issue
 * participant rules already enforced by the Web UI (`issue-permissions.ts`) and Desktop
 * (`CanChangeStatusInNavisworks` / `CanDeleteIssueInNavisworks`):
 *
 * - Project Admin / Super Admin: full rights, including the bundled `team_directory.json`.
 * - Everyone else: `allowTeamDirectoryMerge = false` (Supabase `project_members` is the team
 *   directory source of truth); new issues are allowed; deleting an existing issue is rejected
 *   (except an unpublished draft the actor created, matching Desktop).
 * - Existing issues are evaluated ONLY when the incoming copy actually differs from the snapshot,
 *   so full-snapshot pushes that carry other people's unchanged issues are never rejected.
 * - Issue Assignee: status, assignee, watchers, metadata, comments and media.
 * - Issue Watcher: append comments, add/delete images and attachments, change image roles/captions.
 * - None: no changes to someone else's existing issue.
 *
 * Pure (no I/O) so it is shared by both routes and covered by `tests/core-logic.test.mjs`.
 */

export interface SyncPackageMutationsInput {
  parsed: {
    issues: BimIssueModel[];
    deletedIssueIds?: string[];
    teamMembers?: unknown[];
  };
  /** Issues of the committed building snapshot (`[]` when unavailable, e.g. Local Dev Store). */
  existingIssues: BimIssueModel[];
  /** Identity tokens of the verified actor (`buildUserIdentityTokens`). */
  actorTokens: string[];
  creatorTokens?: string[];
  /** Super Admin or Project TeamAdmin of the target project. */
  isAdmin: boolean;
}

export interface SyncPackageRbacViolation {
  issueId: string;
  displayId: string;
  role: IssueParticipantRole;
  reason: "delete" | "visibility" | "status" | "participants" | "metadata" | "timeline" | "media" | "not-participant";
  fields: string[];
}

export type SyncPackageRbacResult =
  | { ok: true; allowTeamDirectoryMerge: boolean }
  | {
      ok: false;
      status: 403;
      error: string;
      violatedIssueIds: string[];
      violations: SyncPackageRbacViolation[];
    };

/** Fields only the issue Assignee (or an admin) may change. */
const METADATA_FIELDS: readonly (keyof BimIssueModel)[] = [
  "title", "description", "priority", "discipline", "dueDate", "startDate", "level", "location",
  "rootCause", "issueType", "issueSubtype", "coordinateMode", "pinMetersX",
  "pinMetersY", "pinMetersZ", "pin2dXPct", "pin2dYPct", "floorId", "roomId", "elementRefs",
  "cameraPose", "customFieldValues", "viewpointReference", "sourceType", "sourceReference",
  "clashTestName", "closedBy", "closedAtUtc",
];

const DATE_ONLY_FIELDS = new Set<string>(["dueDate", "startDate"]);
const TIMESTAMP_FIELDS = new Set<string>(["closedAtUtc"]);
/** Pins / camera values may be re-derived by another host (m ↔ mm); 0.1 mm is not a user edit. */
const NUMBER_TOLERANCE = 1e-4;

function normText(value: unknown): string {
  return String(value ?? "").trim();
}

function sameDateOnly(a: unknown, b: unknown): boolean {
  const da = normText(a).slice(0, 10);
  const db = normText(b).slice(0, 10);
  return da === db;
}

function sameTimestamp(a: unknown, b: unknown): boolean {
  const sa = normText(a);
  const sb = normText(b);
  if (sa === sb) return true;
  const ta = Date.parse(sa);
  const tb = Date.parse(sb);
  return Number.isFinite(ta) && Number.isFinite(tb) && ta === tb;
}

function isEmptyValue(value: unknown): boolean {
  if (value === null || value === undefined) return true;
  if (typeof value === "string") return value.trim() === "";
  if (Array.isArray(value)) return value.length === 0;
  if (typeof value === "object") return Object.keys(value as object).length === 0;
  return false;
}

/**
 * Structural equality where an `undefined` incoming value means "not carried" (R1 presence) and is
 * therefore unchanged; strings are trimmed and numbers compared with a small tolerance.
 */
function sameValue(existing: unknown, incoming: unknown): boolean {
  if (incoming === undefined) return true;
  const emptyExisting = isEmptyValue(existing);
  const emptyIncoming = isEmptyValue(incoming);
  if (emptyExisting || emptyIncoming) return emptyExisting && emptyIncoming;
  if (typeof incoming === "number" || typeof existing === "number") {
    const na = Number(existing);
    const nb = Number(incoming);
    if (!Number.isFinite(na) || !Number.isFinite(nb)) return Object.is(na, nb);
    return Math.abs(na - nb) <= NUMBER_TOLERANCE;
  }
  if (typeof incoming === "boolean" || typeof existing === "boolean") {
    return Boolean(existing) === Boolean(incoming);
  }
  if (Array.isArray(incoming)) {
    const a = Array.isArray(existing) ? existing : [];
    return a.length === incoming.length && incoming.every((value, i) => sameValue(a[i], value));
  }
  if (typeof incoming === "object") {
    const a = (existing && typeof existing === "object" ? existing : {}) as Record<string, unknown>;
    const b = incoming as Record<string, unknown>;
    const keys = new Set([...Object.keys(a), ...Object.keys(b)]);
    for (const key of keys) {
      if (!(key in b)) continue;
      if (!sameValue(a[key], b[key])) return false;
    }
    return true;
  }
  return normText(existing) === normText(incoming);
}

function sameField(field: string, existing: unknown, incoming: unknown): boolean {
  if (incoming === undefined) return true;
  if (DATE_ONLY_FIELDS.has(field)) return sameDateOnly(existing, incoming);
  if (TIMESTAMP_FIELDS.has(field)) return sameTimestamp(existing, incoming);
  return sameValue(existing, incoming);
}

function sameAssignee(a: unknown, b: unknown): boolean {
  return normText(a).toLowerCase() === normText(b).toLowerCase();
}

function sameWatchers(a: string[] | undefined, b: string[] | undefined): boolean {
  if (b === undefined) return true;
  const left = normalizeWatcherList(a).map((w) => w.toLowerCase()).sort();
  const right = normalizeWatcherList(b).map((w) => w.toLowerCase()).sort();
  return left.length === right.length && left.every((w, i) => w === right[i]);
}

function lowerId(id: unknown): string {
  return normText(id).toLowerCase();
}

/** Comments and media notes are participant actions; status / field updates are not. */
function isWatcherTimelineEntry(entry: IssueTimelineEntry): boolean {
  return entry.kind === "CommentAdded" || entry.category === "COMMENT" || entry.category === "MEDIA";
}

function isVisibilityEntry(entry: IssueTimelineEntry): boolean {
  return normText(entry.fieldName).toLowerCase() === "ispublished";
}

interface IssueDelta {
  status: boolean;
  visibility: boolean;
  participants: string[];
  metadata: string[];
  timelineAppended: IssueTimelineEntry[];
  /** New image / attachment ids, or deletion of known media (merged by union, so always effective). */
  mediaAdded: boolean;
  /** Image role / caption edits on media the snapshot already has. */
  mediaEdited: boolean;
}

function isSameTimelinePayload(prior: IssueTimelineEntry, next: IssueTimelineEntry): boolean {
  return (
    normText(prior.kind) === normText(next.kind) &&
    normText(prior.fieldName).toLowerCase() === normText(next.fieldName).toLowerCase() &&
    normText(prior.previousValue) === normText(next.previousValue) &&
    normText(prior.newValue) === normText(next.newValue) &&
    normText(prior.commentBody) === normText(next.commentBody)
  );
}

function diffIssue(existing: BimIssueModel, incoming: BimIssueModel): IssueDelta {
  const participants: string[] = [];
  if (incoming.assignee !== undefined && !sameAssignee(existing.assignee, incoming.assignee)) participants.push("assignee");
  if (!sameWatchers(existing.watchers, incoming.watchers)) participants.push("watchers");

  const metadata: string[] = [];
  for (const field of METADATA_FIELDS) {
    if (!sameField(field, existing[field], incoming[field])) metadata.push(field);
  }

  const knownTimeline = new Map((existing.timeline ?? []).map((t) => [lowerId(t.id), t]));
  const timelineAppended = (incoming.timeline ?? []).filter((t) => {
    const prior = knownTimeline.get(lowerId(t.id));
    return !prior || !isSameTimelinePayload(prior, t);
  });

  let mediaAdded = false;
  let mediaEdited = false;
  const existingImages = new Map((existing.images ?? []).map((img) => [lowerId(img.id), img]));
  for (const img of incoming.images ?? []) {
    const prior = existingImages.get(lowerId(img.id));
    if (!prior) mediaAdded = true;
    else if (!sameValue(prior.imageRole, img.imageRole) || !sameValue(prior.caption ?? "", img.caption ?? "")) mediaEdited = true;
  }
  const existingAttachments = new Set((existing.attachments ?? []).map((a) => lowerId(a.id)));
  if ((incoming.attachments ?? []).some((a) => !existingAttachments.has(lowerId(a.id)))) mediaAdded = true;
  const knownMedia = new Set([...existingImages.keys(), ...existingAttachments]);
  if ([...(incoming.deletedImageIds ?? []), ...(incoming.deletedAttachmentIds ?? [])].some((id) => knownMedia.has(lowerId(id)))) {
    mediaAdded = true;
  }

  return {
    status: incoming.status !== undefined && normText(existing.status) !== normText(incoming.status),
    visibility: incoming.isPublished !== undefined && (existing.isPublished ?? true) !== incoming.isPublished,
    participants,
    metadata,
    timelineAppended,
    mediaAdded,
    mediaEdited,
  };
}

function hasChanges(delta: IssueDelta): boolean {
  return delta.status || delta.visibility || delta.participants.length > 0 || delta.metadata.length > 0
    || delta.timelineAppended.length > 0 || delta.mediaAdded || delta.mediaEdited;
}

/**
 * A strictly older copy that appends no history and no media cannot win any field in the snapshot
 * merge (`mergeProjectedIssues`: the newer `updatedAtUtc` wins fields without newer history), so it
 * is a stale full-snapshot carry-over (e.g. a Desktop first push), not a mutation. Equal timestamps
 * are NOT stale because the merge may let the incoming copy win the tie.
 */
function isStaleCarryOver(existing: BimIssueModel, incoming: BimIssueModel, delta: IssueDelta): boolean {
  if (delta.timelineAppended.length > 0 || delta.mediaAdded) return false;
  const incomingMs = Date.parse(normText(incoming.updatedAtUtc));
  const existingMs = Date.parse(normText(existing.updatedAtUtc));
  return Number.isFinite(incomingMs) && Number.isFinite(existingMs) && incomingMs < existingMs;
}

export function validateSyncPackageMutationsRbac(input: SyncPackageMutationsInput): SyncPackageRbacResult {
  if (input.isAdmin) return { ok: true, allowTeamDirectoryMerge: true };

  const actorTokens = (input.actorTokens ?? []).map(normText).filter(Boolean);
  const creatorTokens = input.creatorTokens ?? actorTokens;
  const existingById = new Map<string, BimIssueModel>();
  for (const issue of input.existingIssues ?? []) {
    if (issue?.id) existingById.set(lowerId(issue.id), issue);
  }

  const violations: SyncPackageRbacViolation[] = [];

  // Deleting an existing issue is an admin action. Old tombstones re-sent by Desktop full pushes
  // for ids no longer in the snapshot are no-ops and must not block the push.
  for (const rawId of new Set((input.parsed.deletedIssueIds ?? []).map(lowerId))) {
    const existing = existingById.get(rawId);
    if (!existing) continue;
    if (canDeleteIssueOnWeb({ issue: existing, isReadOnly: false, isAdmin: false, userTokens: creatorTokens })) continue;
    violations.push({
      issueId: existing.id,
      displayId: existing.displayId || existing.id,
      role: resolveIssueParticipantRole(existing, actorTokens),
      reason: "delete",
      fields: ["deleted"],
    });
  }

  for (const incoming of input.parsed.issues ?? []) {
    const existing = existingById.get(lowerId(incoming?.id));
    if (!existing) continue; // New issues are allowed for every writer.
    const delta = diffIssue(existing, incoming);
    if (!hasChanges(delta)) continue; // Unchanged copy in a full snapshot.
    if (isStaleCarryOver(existing, incoming, delta)) continue; // Older copy: the merge keeps the snapshot values.

    // The role comes from the committed issue, so nobody can grant themselves access in the same push.
    const role = resolveIssueParticipantRole(existing, actorTokens);
    const base = { issueId: existing.id, displayId: existing.displayId || existing.id, role };
    if (delta.visibility || delta.timelineAppended.some(isVisibilityEntry)) {
      const canToggle = canToggleIssuePublishOnWeb({
        issue: existing, isReadOnly: false, isAdmin: false, userTokens: creatorTokens,
      });
      if (!canToggle || !delta.visibility) {
        violations.push({ ...base, reason: "visibility", fields: ["isPublished"] });
        continue;
      }
      delta.timelineAppended = delta.timelineAppended.filter((entry) => !isVisibilityEntry(entry));
      delta.visibility = false;
      if (!hasChanges(delta)) continue;
    }
    if (role === "Assignee") continue;
    if (role === "None") {
      violations.push({
        ...base,
        reason: "not-participant",
        fields: [
          ...(delta.status ? ["status"] : []), ...delta.participants, ...delta.metadata,
          ...(delta.timelineAppended.length ? ["timeline"] : []), ...(delta.mediaAdded || delta.mediaEdited ? ["media"] : []),
        ],
      });
      continue;
    }

    // Watcher: comments + media only.
    if (delta.status) violations.push({ ...base, reason: "status", fields: ["status"] });
    else if (delta.participants.length) violations.push({ ...base, reason: "participants", fields: delta.participants });
    else if (delta.metadata.length) violations.push({ ...base, reason: "metadata", fields: delta.metadata });
    else if (delta.timelineAppended.some((t) => !isWatcherTimelineEntry(t))) {
      violations.push({ ...base, reason: "timeline", fields: ["timeline"] });
    }
  }

  if (violations.length === 0) return { ok: true, allowTeamDirectoryMerge: false };

  const violatedIssueIds = Array.from(new Set(violations.map((v) => v.issueId)));
  const labels = Array.from(new Set(violations.map((v) => v.displayId))).slice(0, 5).join(", ");
  const more = violatedIssueIds.length > 5 ? ` (+${violatedIssueIds.length - 5} more)` : "";
  const deleting = violations.some((v) => v.reason === "delete");
  return {
    ok: false,
    status: 403,
    error:
      `Cloud Sync rejected this package: you do not have permission to ${deleting ? "delete or change" : "change"} ` +
      `${labels}${more}. Only a Project Admin or the issue Assignee may change status, assignee, watchers or issue ` +
      `details; Watchers may only add comments and media.`,
    violatedIssueIds,
    violations,
  };
}
