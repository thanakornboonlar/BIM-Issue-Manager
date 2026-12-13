import { DEFAULT_USER_NOTIF_PREFS, type UserNotificationPrefs } from "./auth-rbac";
import { detectMentionMatch, resolveIssueParticipantRole } from "./issue-permissions";
import type { BimIssueModel, IssueStatus, IssueTimelineEntry, ProjectWorkspace } from "./types";

export type TeamNotificationCategory = "MENTION" | "COMMENT" | "STATUS" | "ASSIGNED" | "MEDIA" | "CREATED" | "UPDATE";

export interface TeamNotificationItem {
  id: string;
  projectId: string;
  buildingId: string;
  buildingLabel?: string;
  issueId: string;
  displayId: string;
  title: string;
  category: TeamNotificationCategory;
  summaryEn: string;
  summaryTh: string;
  actor: string;
  occurredAtUtc: string;
  isMention: boolean;
  isAssignedToMe: boolean;
  isSelfActor: boolean;
  unread: boolean;
}

export interface TeamNotificationReadState {
  readIds: string[];
  markAllReadBeforeUtc?: string | null;
}

interface BuildTeamNotificationsParams {
  projects: ProjectWorkspace[];
  activeProjectId?: string | null;
  activeBuildingId?: string | null;
  userIdentityTokens: string[];
  actorIdentityTokens?: string[];
  notifPrefs?: UserNotificationPrefs;
  readState: TeamNotificationReadState;
  isProjectAdmin?: boolean;
  includeSelf?: boolean;
  maxItems?: number;
}

const READ_IDS_LIMIT = 300;

function normalizeIdentity(value: string): string {
  return value.trim().replace(/\s+/g, " ").toLowerCase();
}

export function isSelfActor(actor: string, userIdentityTokens: string[]): boolean {
  const identity = normalizeIdentity(actor);
  if (!identity) return false;

  // Desktop can wrap names, qualify Windows user names, or append an email in angle brackets.
  const parts = identity.split(/[<>()[\]{},;|\\]+/).map((part) => part.trim());
  return userIdentityTokens.some((token) => {
    const normalized = normalizeIdentity(token);
    return normalized === identity || (normalized.length >= 3 && parts.includes(normalized));
  });
}

function fallbackTimelineEntry(issue: BimIssueModel): IssueTimelineEntry {
  const updatedBy = issue.updatedBy?.trim();
  // Older issues only carry an update timestamp. A distinct updater is evidence of an edit.
  const created = Boolean(issue.createdBy?.trim()) && (!updatedBy || isSelfActor(updatedBy, [issue.createdBy]));
  return {
    id: "",
    kind: created ? "Created" : "Updated",
    category: created ? "CREATED" : "UPDATE",
    actor: updatedBy || issue.createdBy || "",
    occurredAtUtc: issue.updatedAtUtc,
  };
}

const STATUS_TH: Record<IssueStatus, string> = {
  Open: "เปิด",
  InProgress: "กำลังดำเนินการ",
  Pending: "รอดำเนินการ",
  InReview: "อยู่ระหว่างตรวจสอบ",
  Closed: "ปิด",
};

function summarize(entry: IssueTimelineEntry, category: TeamNotificationCategory): [string, string] {
  switch (category) {
    case "MENTION":
    case "COMMENT": {
      const body = entry.commentBody?.trim().replace(/\s+/g, " ") || "";
      const excerpt = body.length > 160 ? `${body.slice(0, 159).trimEnd()}…` : body;
      if (category === "MENTION") return [`@Mention: ${excerpt}`, `กล่าวถึงคุณ: ${excerpt}`];
      return excerpt ? [excerpt, excerpt] : ["Added a comment", "เพิ่มความคิดเห็น"];
    }
    case "STATUS": {
      const values = [entry.previousValue?.trim() ?? "", entry.newValue?.trim() ?? ""].filter(Boolean);
      const transitionEn = values.join(" → ");
      const transitionTh = values.map((value) => Object.hasOwn(STATUS_TH, value) ? STATUS_TH[value as IssueStatus] : value).join(" → ");
      return transitionEn ? [transitionEn, transitionTh] : ["Changed the status", "เปลี่ยนสถานะ"];
    }
    case "ASSIGNED": return ["Assigned to you", "มอบหมายให้คุณ"];
    case "MEDIA": {
      if ((!entry.newValue && entry.fieldName === "Attachments" && entry.previousValue) || /^removed$/i.test(entry.newValue?.trim() ?? "")) {
        return ["Removed media", "นำรูปภาพหรือไฟล์แนบออก"];
      }
      if (entry.previousValue) return ["Updated media", "อัปเดตรูปภาพหรือไฟล์แนบ"];
      return ["Added a photo or attachment", "เพิ่มรูปภาพหรือไฟล์แนบ"];
    }
    case "CREATED": return ["Created the issue", "สร้างประเด็น"];
    case "UPDATE": return ["Updated the issue", "อัปเดตประเด็น"];
  }
}

export function buildTeamNotifications({
  projects,
  activeProjectId,
  activeBuildingId,
  userIdentityTokens,
  actorIdentityTokens = userIdentityTokens,
  notifPrefs = DEFAULT_USER_NOTIF_PREFS,
  readState,
  isProjectAdmin = false,
  includeSelf = false,
  maxItems = 50,
}: BuildTeamNotificationsParams): TeamNotificationItem[] {
  const byId = new Map<string, { item: TeamNotificationItem; time: number }>();
  const readIds = new Set(readState.readIds);
  const cutoff = Date.parse(readState.markAllReadBeforeUtc ?? "");

  for (const project of projects) {
    if (activeProjectId && project.id !== activeProjectId) continue;
    for (const building of project.buildings) {
      const buildingLabel = [building.buildingCode, building.buildingName].filter(Boolean).join(" · ");
      for (const issue of building.issues) {
        if (issue.isPublished === false) continue;
        if (issue.status === "Closed" && !isProjectAdmin) continue;
        const role = resolveIssueParticipantRole(issue, userIdentityTokens);
        const timeline = issue.timeline?.length ? issue.timeline : [fallbackTimelineEntry(issue)];
        for (const entry of timeline) {
          const self = isSelfActor(entry.actor, actorIdentityTokens);
          if (self && !includeSelf) continue;
          const isMention = entry.category === "COMMENT" && Boolean(
            entry.commentBody && detectMentionMatch(entry.commentBody, userIdentityTokens)
          );
          const isAssignedToMe = role === "Assignee" && (
            entry.category === "CREATED" || entry.fieldName?.trim().toLowerCase() === "assignee" ||
            Boolean(entry.newValue && isSelfActor(entry.newValue, userIdentityTokens))
          );
          // Mentions can reach anyone with access to the loaded issue. Other team activity
          // is for its assignee, watchers, and project admins. The toggle also surfaces one's own actions.
          if (!isMention && !self && role === "None" && !isProjectAdmin) continue;
          const category = isMention ? "MENTION" : isAssignedToMe ? "ASSIGNED" : entry.category;
          if ((category === "MENTION" && !notifPrefs.mentions) ||
              (category === "ASSIGNED" && !notifPrefs.assigned) ||
              (category === "STATUS" && !notifPrefs.statusChanges)) continue;

          const id = `${project.id}:${building.id}:${issue.id}:${entry.id?.trim() || `${entry.occurredAtUtc}:${entry.kind}`}`;
          const occurredAt = Date.parse(entry.occurredAtUtc);
          const time = Number.isFinite(occurredAt) ? occurredAt : Number.NEGATIVE_INFINITY;
          const existing = byId.get(id);
          if (existing && existing.time >= time) continue;

          const [summaryEn, summaryTh] = summarize(entry, category);
          byId.set(id, { time, item: {
            id,
            projectId: project.id,
            buildingId: building.id,
            buildingLabel: buildingLabel || undefined,
            issueId: issue.id,
            displayId: issue.displayId || issue.id.slice(0, 8),
            title: issue.title,
            category,
            summaryEn,
            summaryTh,
            actor: entry.actor,
            occurredAtUtc: entry.occurredAtUtc,
            isMention,
            isAssignedToMe,
            isSelfActor: self,
            unread: !self && !readIds.has(id) && !(occurredAt <= cutoff),
          } });
        }
      }
    }
  }

  return Array.from(byId.values())
    .sort((a, b) => b.time - a.time ||
      Number(b.item.buildingId === activeBuildingId) - Number(a.item.buildingId === activeBuildingId) ||
      a.item.id.localeCompare(b.item.id))
    .slice(0, Math.max(0, maxItems))
    .map(({ item }) => item);
}

export function loadNotificationReadState(userKey: string): TeamNotificationReadState {
  try {
    if (typeof window !== "undefined") {
      const stored = window.localStorage.getItem(`bim_notif_read_v1:${userKey}`);
      const state = stored ? JSON.parse(stored) : null;
      if (state && Array.isArray(state.readIds)) {
        const cutoff = state.markAllReadBeforeUtc;
        return {
          readIds: state.readIds.filter((id: unknown) => typeof id === "string" && id.length > 0).slice(-READ_IDS_LIMIT),
          markAllReadBeforeUtc: typeof cutoff === "string" && Number.isFinite(Date.parse(cutoff)) ? cutoff : null,
        };
      }
    }
  } catch {
    // Storage can be disabled, or an older saved value can be malformed.
  }
  return { readIds: [] };
}

export function saveNotificationReadState(userKey: string, state: TeamNotificationReadState): void {
  try {
    if (typeof window !== "undefined") {
      window.localStorage.setItem(`bim_notif_read_v1:${userKey}`, JSON.stringify({
        ...state,
        readIds: state.readIds.slice(-READ_IDS_LIMIT),
      }));
    }
  } catch {
    // The feed can still use the current in-memory read state.
  }
}
