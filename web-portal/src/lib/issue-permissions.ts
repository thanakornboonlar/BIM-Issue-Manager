import type { BimIssueModel, IssueStatus, TeamMemberModel } from "./types";

export type IssueParticipantRole = "Assignee" | "Watcher" | "None";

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
