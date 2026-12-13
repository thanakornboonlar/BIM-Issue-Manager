import type { BimIssueModel, IssueStatus, TeamMemberModel } from "./types";
import { buildBuildingTabUrl, sanitizeReturnPath } from "./portal-routes";

export type IssueParticipantRole = "Assignee" | "Watcher" | "None";

interface IssueLifecyclePermissions {
  issue: Pick<BimIssueModel, "createdBy" | "isPublished"> | null | undefined;
  isReadOnly: boolean;
  isAdmin: boolean;
  userTokens: string[];
}

function extractParticipantKeys(rawSegment: string): string[] {
  const seg = rawSegment.trim().toLowerCase().replace(/\s+/g, " ");
  if (!seg) return [];
  const keys = new Set<string>([seg]);

  const angleMatch = /^([^<]*?)\s*<([^>]+)>$/.exec(seg);
  if (angleMatch) {
    const base = angleMatch[1].trim();
    const inner = angleMatch[2].trim();
    if (base) keys.add(base);
    if (inner) {
      keys.add(inner);
      const atIdx = inner.indexOf("@");
      if (atIdx >= 2) keys.add(inner.slice(0, atIdx));
    }
  }

  const withoutParens = seg.replace(/\s*\([^)]*\)\s*/g, " ").trim().replace(/\s+/g, " ");
  if (withoutParens) keys.add(withoutParens);

  const parenEmailMatch = /\(([^()]*@[^()]*)\)/.exec(seg);
  if (parenEmailMatch) {
    const emailInside = parenEmailMatch[1].trim();
    if (emailInside) {
      keys.add(emailInside);
      const atIdx = emailInside.indexOf("@");
      if (atIdx >= 2) keys.add(emailInside.slice(0, atIdx));
    }
  }

  if (!seg.includes(" ") && seg.includes("@")) {
    const atIdx = seg.indexOf("@");
    if (atIdx >= 2) keys.add(seg.slice(0, atIdx));
  }

  return Array.from(keys);
}

function splitParticipantSegments(raw: string | null | undefined): string[] {
  return (raw || "")
    .split(/[,;\r\n]+/)
    .map((s) => s.trim())
    .filter(Boolean);
}

function partitionIdentityTokens(userTokens: string[]): {
  personalSet: Set<string>;
  groupInners: Set<string>;
} {
  const personalSet = new Set<string>();
  const groupInners = new Set<string>();
  for (const rawTok of userTokens ?? []) {
    const tok = rawTok.trim().toLowerCase().replace(/\s+/g, " ");
    if (!tok) continue;
    if (tok.startsWith("[") && tok.endsWith("]") && tok.length > 2) {
      const inner = tok.slice(1, -1).trim();
      if (inner) groupInners.add(inner);
    } else {
      personalSet.add(tok);
    }
  }
  return { personalSet, groupInners };
}

export function canDeleteIssueOnWeb({ issue, isReadOnly, isAdmin, userTokens }: IssueLifecyclePermissions): boolean {
  if (isReadOnly || !issue) return false;
  if (isAdmin) return true;
  if (issue.isPublished !== false || !issue.createdBy?.trim()) return false;
  const { personalSet } = partitionIdentityTokens(userTokens);
  return extractParticipantKeys(issue.createdBy).some((k) => personalSet.has(k));
}

export function canToggleIssuePublishOnWeb(params: IssueLifecyclePermissions): boolean {
  return canDeleteIssueOnWeb(params);
}

export function canViewIssueOnWeb({
  issue,
  isAdmin,
  userTokens,
  allowClosedForNonAdmin = false,
}: {
  issue: (Pick<BimIssueModel, "isPublished" | "createdBy"> & Partial<Pick<BimIssueModel, "status">>) | null | undefined;
  isAdmin: boolean;
  userTokens: string[];
  allowClosedForNonAdmin?: boolean;
}): boolean {
  if (!issue) return false;
  if (issue.status === "Closed" && !isAdmin && !allowClosedForNonAdmin) return false;
  if (issue.isPublished !== false) return true;
  if (isAdmin) return true;
  if (!issue.createdBy?.trim()) return false;
  const { personalSet } = partitionIdentityTokens(userTokens);
  return extractParticipantKeys(issue.createdBy).some((k) => personalSet.has(k));
}

export function buildUserIdentityTokens(params: {
  displayName?: string | null;
  email?: string | null;
  teamMembers?: TeamMemberModel[];
}): string[] {
  const raw: string[] = [];
  const actorName = (params.displayName ?? "").trim();
  const actorEmail = (params.email ?? "").trim();
  const actorEmailLower = actorEmail.toLowerCase();
  const actorNameLower = actorName.toLowerCase();

  if (actorName) raw.push(actorName);
  if (actorEmail) {
    raw.push(actorEmail);
    const local = actorEmail.split("@")[0]?.trim() ?? "";
    if (local.length >= 2) raw.push(local);
  }

  const allTeam = params.teamMembers ?? [];
  for (const tm of allTeam) {
    const tmEmail = (tm.email ?? "").trim().toLowerCase();
    const tmName = (tm.displayName ?? "").trim();
    const tmNameLower = tmName.toLowerCase();
    let matched = false;

    if (actorEmailLower) {
      if (tmEmail) {
        matched = tmEmail === actorEmailLower;
      } else if (tmNameLower && tmNameLower === actorNameLower) {
        const claimedByOtherEmail = allTeam.some((other) => {
          const otherEmail = (other.email ?? "").trim().toLowerCase();
          return (
            Boolean(otherEmail) &&
            otherEmail !== actorEmailLower &&
            (other.displayName ?? "").trim().toLowerCase() === tmNameLower
          );
        });
        matched = !claimedByOtherEmail;
      }
    } else if (actorNameLower && tmNameLower) {
      matched = tmNameLower === actorNameLower;
    }

    if (matched) {
      if (tmName) raw.push(tmName);
      const disc = (tm.disciplineCode ?? "").trim();
      // Bracket discipline tokens so short codes like "AR"/"ST" only match Watcher tags and never match Assignee names.
      if (disc) raw.push(`[${disc}]`);
    }
  }

  return Array.from(
    new Set(raw.map((s) => s.trim()).filter(Boolean))
  );
}

export function resolveVerifiedActorDisplayName(
  actor: { displayName?: string | null; email?: string | null },
  teamMembers: TeamMemberModel[]
): string | undefined {
  const actorEmail = (actor.email ?? "").trim().toLowerCase();
  const rawName = (actor.displayName ?? "").trim();
  if (!actorEmail) return rawName || undefined;

  const collidesWithOtherMember = (candidate: string): boolean => {
    const clean = candidate.trim().toLowerCase();
    if (!clean) return false;
    return teamMembers.some((tm) => {
      const tmEmail = (tm.email ?? "").trim().toLowerCase();
      if (!tmEmail || tmEmail === actorEmail) return false;
      const tmName = (tm.displayName ?? "").trim().toLowerCase();
      const tmLocal = tmEmail.split("@")[0]?.trim() ?? "";
      return clean === tmName || clean === tmEmail || (tmLocal.length >= 2 && clean === tmLocal);
    });
  };

  if (rawName && !collidesWithOtherMember(rawName)) {
    return rawName;
  }
  const ownEntry = teamMembers.find((tm) => (tm.email ?? "").trim().toLowerCase() === actorEmail);
  const ownName = (ownEntry?.displayName ?? "").trim();
  if (ownName && !collidesWithOtherMember(ownName)) {
    return ownName;
  }
  return undefined;
}

export function resolveIssueParticipantRole(
  issue: Pick<BimIssueModel, "assignee" | "watchers">,
  userTokens: string[]
): IssueParticipantRole {
  if (!userTokens || userTokens.length === 0) return "None";

  const { personalSet, groupInners } = partitionIdentityTokens(userTokens);

  for (const segment of splitParticipantSegments(issue.assignee)) {
    if (extractParticipantKeys(segment).some((k) => personalSet.has(k))) {
      return "Assignee";
    }
  }

  for (const watcherEntry of issue.watchers ?? []) {
    for (const segment of splitParticipantSegments(watcherEntry)) {
      const segLower = segment.toLowerCase().replace(/\s+/g, " ");
      if (segLower.startsWith("[") && segLower.endsWith("]") && segLower.length > 2) {
        const tag = segLower.slice(1, -1).trim();
        if (groupInners.has(tag) || personalSet.has(tag)) {
          return "Watcher";
        }
        continue;
      }
      if (
        groupInners.has(segLower) ||
        extractParticipantKeys(segment).some((k) => personalSet.has(k))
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
  const normalizedAll = userTokens.map(normalize).filter((token) => token.length >= 2);
  if (!normalizedAll.length) return false;
  const personalTokens = normalizedAll.filter((token) => !(token.startsWith("[") && token.endsWith("]")));
  const bracketInnerTokens = normalizedAll
    .map((token) => (token.startsWith("[") && token.endsWith("]") ? token.slice(1, -1).trim() : token))
    .filter((token) => token.length >= 2);

  // A preceding word character means the @ is part of an email or another token.
  const body = normalize(text);
  const mentions = body.matchAll(/(?:^|[\s(\["'])@(?:\[([^\]]+)\]|(?=[\p{L}\p{N}_]))/gu);
  for (const match of mentions) {
    if (match[1] !== undefined) {
      if (bracketInnerTokens.includes(match[1].trim())) return true;
      continue;
    }
    const start = match.index + match[0].length;
    if (personalTokens.some((token) => {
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
