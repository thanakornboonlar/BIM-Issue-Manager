import type { BimIssueModel, IssueStatus, TeamMemberModel } from "./types";
import { buildBuildingTabUrl, sanitizeReturnPath } from "./portal-routes";

export type IssueParticipantRole = "Assignee" | "Watcher" | "None";

interface IssueLifecyclePermissions {
  issue: Pick<BimIssueModel, "createdBy" | "isPublished"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}

export function canDeleteIssueOnWeb({ issue, isReadOnly, isAdmin, userTokens }: IssueLifecyclePermissions): boolean {
  if (isReadOnly || !issue) return false;
  if (isAdmin) return true;
  const creator = issue.createdBy?.trim().toLowerCase();
  return issue.isPublished === false && Boolean(creator) &&
    userTokens.some((token) => token.trim().toLowerCase() === creator);
}

export function canToggleIssuePublishOnWeb(params: IssueLifecyclePermissions): boolean {
  return canDeleteIssueOnWeb(params);
}

export function buildUserIdentityTokens(params: {
  displayName?: string | null;
  email?: string | null;
  teamMembers?: TeamMemberModel[];
}): string[] {
  const raw: string[] = [];
  if (params.displayName) raw.push(params.displayName);
  if (params.email) {
    raw.push(params.email);
    const local = params.email.split("@")[0];
    if (local) raw.push(local);
  }

  const lowerSet = new Set(
    raw.map((s) => s.trim().toLowerCase()).filter(Boolean)
  );

  for (const tm of params.teamMembers ?? []) {
    const nameMatch = tm.displayName && lowerSet.has(tm.displayName.trim().toLowerCase());
    if (nameMatch) {
      if (tm.displayName) raw.push(tm.displayName);
      if (tm.disciplineCode) raw.push(tm.disciplineCode);
      if (tm.role) raw.push(tm.role);
    }
  }

  return Array.from(
    new Set(raw.map((s) => s.trim()).filter(Boolean))
  );
}

export function resolveIssueParticipantRole(
  issue: Pick<BimIssueModel, "assignee" | "watchers">,
  userTokens: string[]
): IssueParticipantRole {
  if (!userTokens || userTokens.length === 0) return "None";

  const normTokens = userTokens.map((t) => t.trim().toLowerCase()).filter(Boolean);
  const assignee = (issue.assignee || "").trim().toLowerCase();

  if (assignee) {
    for (const tok of normTokens) {
      if (
        assignee === tok ||
        assignee.includes(tok) ||
        (tok.length >= 3 && tok.includes(assignee))
      ) {
        return "Assignee";
      }
    }
  }

  for (const w of issue.watchers ?? []) {
    const wn = w.trim().toLowerCase();
    if (!wn) continue;
    const stripped = wn.replace(/^\[|\]$/g, "");
    for (const tok of normTokens) {
      if (
        wn === tok ||
        stripped === tok ||
        wn === `[${tok}]` ||
        wn.includes(tok)
      ) {
        return "Watcher";
      }
    }
  }

  return "None";
}

export function canChangeIssueStatusOnWeb(params: {
  issue: Pick<BimIssueModel, "assignee" | "watchers"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}): boolean {
  if (params.isReadOnly || !params.issue) return false;
  if (params.isAdmin) return true;
  return resolveIssueParticipantRole(params.issue, params.userTokens) === "Assignee";
}

export function canAttachOrReplyOnWeb(params: {
  issue: Pick<BimIssueModel, "assignee" | "watchers"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}): boolean {
  if (params.isReadOnly || !params.issue) return false;
  if (params.isAdmin) return true;
  const role = resolveIssueParticipantRole(params.issue, params.userTokens);
  return role === "Assignee" || role === "Watcher";
}

/**
 * Reassigning an issue / editing its watcher list.
 *
 * Only project admins and the issue's current **Assignee** may change
 * participants — Watchers can comment and attach photos, but they must never be
 * able to hand the issue to somebody else (or add themselves as participant).
 * Read-only viewers (share links, suspended accounts) are always blocked.
 */
export function canEditIssueParticipantsOnWeb(params: {
  issue: Pick<BimIssueModel, "assignee" | "watchers"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}): boolean {
  if (params.isReadOnly || !params.issue) return false;
  if (params.isAdmin) return true;
  return resolveIssueParticipantRole(params.issue, params.userTokens) === "Assignee";
}

/**
 * Editing full issue metadata (Title, Description, Priority, Dates, Level, Location, Type/Subtype,
 * Root Cause, Custom Fields) on the Web Portal. Mirrors `cloud-sync-rbac.ts` `METADATA_FIELDS`
 * (`TeamAdmin` or the issue's current `Assignee` only; Watchers and Read-Only viewers are excluded).
 */
export function canEditIssueDetailsOnWeb(params: {
  issue: Pick<BimIssueModel, "assignee" | "watchers"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}): boolean {
  return canEditIssueParticipantsOnWeb(params);
}

/**
 * Canonical watcher list: trims every entry, drops blanks, and de-duplicates
 * case-insensitively while preserving the first-seen casing and order, so
 * `[" Somchai ", "somchai", "", "Karn"]` becomes `["Somchai", "Karn"]`.
 *
 * Keeping this pure and shared means the Web Portal, the timeline diff and the
 * `.bimsync` round-trip all agree on what "the same watcher" means.
 */
export function normalizeWatcherList(watchers: string[] | null | undefined): string[] {
  const seen = new Set<string>();
  const normalized: string[] = [];
  for (const raw of watchers ?? []) {
    const name = String(raw ?? "").trim();
    if (!name) continue;
    const key = name.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    normalized.push(name);
  }
  return normalized;
}

export function isIssueOverdue(
  issue: Pick<BimIssueModel, "status" | "dueDate">,
  nowUtcIso?: string
): boolean {
  if (issue.status === "Closed") return false;
  if (!issue.dueDate || !issue.dueDate.trim()) return false;
  const today = (nowUtcIso ?? new Date().toISOString()).slice(0, 10);
  const due = issue.dueDate.trim().slice(0, 10);
  return /^\d{4}-\d{2}-\d{2}$/.test(due) && due < today;
}

export const ALL_ISSUE_STATUSES: IssueStatus[] = [
  "Open",
  "InProgress",
  "Pending",
  "InReview",
  "Closed",
];

export type IssueSortMode = "issueNo" | "updated" | "due" | "priority";

const PRIORITY_WEIGHT: Record<string, number> = {
  Critical: 4,
  High: 3,
  Normal: 2,
  Low: 1,
};

export function sortIssues(issues: BimIssueModel[], mode: IssueSortMode): BimIssueModel[] {
  const list = [...issues];
  if (mode === "issueNo") {
    list.sort((a, b) => {
      const cmp = (a.displayId || "").localeCompare(b.displayId || "", undefined, {
        numeric: true,
        sensitivity: "base",
      });
      if (cmp !== 0) return cmp;
      return (b.updatedAtUtc || "").localeCompare(a.updatedAtUtc || "");
    });
    return list;
  }

  if (mode === "due") {
    list.sort((a, b) => {
      const da = a.dueDate?.trim().slice(0, 10) || "9999-12-31";
      const db = b.dueDate?.trim().slice(0, 10) || "9999-12-31";
      const cmp = da.localeCompare(db);
      if (cmp !== 0) return cmp;
      return (PRIORITY_WEIGHT[b.priority] ?? 0) - (PRIORITY_WEIGHT[a.priority] ?? 0);
    });
    return list;
  }

  if (mode === "priority") {
    list.sort((a, b) => {
      const diff = (PRIORITY_WEIGHT[b.priority] ?? 0) - (PRIORITY_WEIGHT[a.priority] ?? 0);
      if (diff !== 0) return diff;
      return (b.updatedAtUtc || "").localeCompare(a.updatedAtUtc || "");
    });
    return list;
  }

  list.sort((a, b) => (b.updatedAtUtc || "").localeCompare(a.updatedAtUtc || ""));
  return list;
}

export function extractMentionQuery(draft: string): string | null {
  const m = /(?:^|\s)@([^\s@]{0,40})$/.exec(draft || "");
  return m ? m[1] : null;
}

export function detectMentionMatch(text: string, userTokens: string[]): boolean {
  if (!text || !userTokens || userTokens.length === 0) return false;
  const normalize = (value: string) => value.trim().toLowerCase().replace(/\s+/g, " ");
  const tokens = userTokens.map(normalize).filter((token) => token.length >= 2);
  if (!tokens.length) return false;

  // A preceding word character means the @ is part of an email or another token.
  const body = normalize(text);
  const mentions = body.matchAll(/(?:^|[\s(\["'])@(?:\[([^\]]+)\]|(?=[\p{L}\p{N}_]))/gu);
  for (const match of mentions) {
    if (match[1] !== undefined) {
      if (tokens.includes(match[1].trim())) return true;
      continue;
    }
    const start = match.index + match[0].length;
    if (tokens.some((token) => {
      if (!body.startsWith(token, start)) return false;
      const tail = body.slice(start + token.length);
      return !/^(?:[\p{L}\p{M}\p{N}_@-]|\.[\p{L}\p{N}_])/u.test(tail);
    })) return true;
  }
  return false;
}

export function resolveIssueIdFromQuery(
  issues: Array<{ id: string; displayId?: string | null }>,
  queryIssue: string | null | undefined
): string | null {
  const key = (queryIssue || "").trim();
  if (!key) return null;
  const keyLower = key.toLowerCase();

  const byDisplayId = issues.find(
    (iss) => (iss.displayId || "").trim().toLowerCase() === keyLower
  );
  if (byDisplayId) return byDisplayId.id;

  const byId = issues.find((iss) => iss.id.trim().toLowerCase() === keyLower);
  return byId ? byId.id : null;
}

export function buildIssueDeepLinkUrl(
  origin: string,
  pathname: string,
  opts: { projectId?: string; buildingId?: string; issueKey: string; mode?: string | null; token?: string | null }
): string {
  if (opts.projectId?.trim() && opts.buildingId?.trim()) {
    return origin + buildBuildingTabUrl(opts.projectId, opts.buildingId, "3d", {
      issue: opts.issueKey, mode: opts.mode, token: opts.token,
    });
  }
  const params = new URLSearchParams();
  if (opts.projectId?.trim()) params.set("project", opts.projectId.trim());
  if (opts.buildingId?.trim()) params.set("building", opts.buildingId.trim());
  params.set("tab", "view3d");
  if (opts.issueKey.trim()) params.set("issue", opts.issueKey.trim());
  const qs = params.toString();
  return `${origin}${sanitizeReturnPath(pathname)}${qs ? `?${qs}` : ""}`;
}
