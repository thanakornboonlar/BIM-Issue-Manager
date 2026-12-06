import type { IssuePriority, IssueStatus } from "./types";

export interface IssueStatusThemeEntry {
  dotClass: string;
  badgeClass: string;
  pillActiveClass: string;
  actionActiveClass: string;
  actionHoverClass: string;
}

export const ISSUE_STATUS_THEME: Record<IssueStatus, IssueStatusThemeEntry> = {
  Open: {
    dotClass: "bg-bim-info",
    badgeClass: "bg-bim-infoSoft text-bim-info",
    pillActiveClass: "border-bim-info bg-bim-infoSoft text-bim-info",
    actionActiveClass: "border-bim-info bg-bim-info text-white",
    actionHoverClass: "hover:border-bim-info hover:bg-bim-infoSoft hover:text-bim-info",
  },
  InProgress: {
    dotClass: "bg-bim-warn",
    badgeClass: "bg-bim-warnSoft text-bim-warn",
    pillActiveClass: "border-bim-warn bg-bim-warnSoft text-bim-warn",
    actionActiveClass: "border-bim-warn bg-bim-warn text-white",
    actionHoverClass: "hover:border-bim-warn hover:bg-bim-warnSoft hover:text-bim-warn",
  },
  Pending: {
    dotClass: "bg-bim-success",
    badgeClass: "bg-bim-successSoft text-bim-success",
    pillActiveClass: "border-bim-success bg-bim-successSoft text-bim-success",
    actionActiveClass: "border-bim-success bg-bim-success text-white",
    actionHoverClass: "hover:border-bim-success hover:bg-bim-successSoft hover:text-bim-success",
  },
  InReview: {
    dotClass: "bg-bim-gold",
    badgeClass: "bg-bim-goldSoft text-bim-gold",
    pillActiveClass: "border-bim-gold bg-bim-goldSoft text-bim-gold",
    actionActiveClass: "border-bim-gold bg-bim-gold text-white",
    actionHoverClass: "hover:border-bim-gold hover:bg-bim-goldSoft hover:text-bim-gold",
  },
  Closed: {
    dotClass: "bg-slate-600",
    badgeClass: "bg-bim-surfaceAlt text-slate-600",
    pillActiveClass: "border-slate-600 bg-bim-surfaceAlt text-slate-600",
    actionActiveClass: "border-slate-600 bg-slate-600 text-white",
    actionHoverClass: "hover:border-slate-600 hover:bg-bim-surfaceAlt hover:text-slate-600",
  },
};

export interface IssuePriorityThemeEntry {
  dotClass: string;
  badgeClass: string;
}

export const ISSUE_PRIORITY_THEME: Record<IssuePriority, IssuePriorityThemeEntry> = {
  Critical: { dotClass: "bg-bim-danger", badgeClass: "bg-bim-dangerSoft text-bim-danger font-bold" },
  High: { dotClass: "bg-bim-warn", badgeClass: "bg-bim-warnSoft text-bim-warn font-bold" },
  Normal: { dotClass: "bg-bim-ink3", badgeClass: "bg-bim-neutralSoft text-bim-ink2 font-semibold" },
  Low: { dotClass: "bg-slate-400", badgeClass: "bg-bim-neutralSoft text-bim-ink3 font-semibold" },
};

export function getPriorityTheme(priority: string | null | undefined): IssuePriorityThemeEntry {
  if (priority && priority in ISSUE_PRIORITY_THEME) {
    return ISSUE_PRIORITY_THEME[priority as IssuePriority];
  }
  return ISSUE_PRIORITY_THEME.Normal;
}

const LEGACY_STATUS_BADGE_MAP: Record<string, string> = {
  "In Review": ISSUE_STATUS_THEME.InReview.badgeClass,
  Cleared: ISSUE_STATUS_THEME.Closed.badgeClass,
  Hold: "bg-bim-dangerSoft text-bim-danger",
};

export function getStatusBadgeClass(status: string): string {
  if (status in ISSUE_STATUS_THEME) {
    return ISSUE_STATUS_THEME[status as IssueStatus].badgeClass;
  }
  return LEGACY_STATUS_BADGE_MAP[status] ?? "bg-bim-neutralSoft text-bim-ink2";
}

export function getStatusDotClass(status: string): string | null {
  if (status in ISSUE_STATUS_THEME) {
    return ISSUE_STATUS_THEME[status as IssueStatus].dotClass;
  }
  if (status === "In Review") return ISSUE_STATUS_THEME.InReview.dotClass;
  if (status === "Hold") return "bg-bim-danger";
  return null;
}
