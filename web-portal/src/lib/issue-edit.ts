import { normalizeWatcherList } from "./issue-permissions";
import type {
  BimIssueModel,
  IssuePriority,
  IssueStatus,
  IssueTimelineEntry,
} from "./types";

export interface IssueEditDraft {
  title: string;
  description: string;
  issueType: string;
  issueSubtype: string;
  status: IssueStatus;
  priority: IssuePriority;
  assignee: string;
  watchers: string[];
  rootCause: string;
  startDate: string;
  dueDate: string;
  level: string;
  location: string;
  isPublished: boolean;
  customFieldValues: Record<string, string>;
}

function normText(value: unknown): string {
  return String(value ?? "").trim();
}

function normDateOnly(value: unknown): string {
  const s = normText(value);
  return /^\d{4}-\d{2}-\d{2}/.test(s) ? s.slice(0, 10) : s;
}

function normalizeCustomFieldsRecord(raw: Record<string, string> | undefined | null): Record<string, string> {
  const out: Record<string, string> = {};
  if (!raw) return out;
  for (const [k, v] of Object.entries(raw)) {
    const cleanKey = k.trim().toLowerCase();
    const cleanVal = String(v ?? "").trim();
    if (cleanKey && cleanVal) {
      out[cleanKey] = cleanVal;
    }
  }
  return out;
}

function customFieldsChanged(
  existing: Record<string, string> | undefined,
  draftValues: Record<string, string>,
): boolean {
  const mergedDraft = mergeCustomFieldValues(existing, draftValues);
  const a = normalizeCustomFieldsRecord(existing);
  const b = normalizeCustomFieldsRecord(mergedDraft);
  const keys = new Set([...Object.keys(a), ...Object.keys(b)]);
  for (const key of keys) {
    if ((a[key] ?? "") !== (b[key] ?? "")) return true;
  }
  return false;
}

function mergeCustomFieldValues(
  existing: Record<string, string> | undefined,
  draftValues: Record<string, string>,
): Record<string, string> {
  const merged = normalizeCustomFieldsRecord(existing);
  for (const [rawKey, rawVal] of Object.entries(draftValues ?? {})) {
    const key = rawKey.trim().toLowerCase();
    if (!key) continue;
    const val = String(rawVal ?? "").trim();
    if (val) {
      merged[key] = val;
    } else {
      delete merged[key];
    }
  }
  return merged;
}

export function createIssueEditDraft(issue: BimIssueModel): IssueEditDraft {
  return {
    title: issue.title ?? "",
    description: issue.description ?? "",
    issueType: issue.issueType ?? "",
    issueSubtype: issue.issueSubtype ?? "",
    status: issue.status,
    priority: issue.priority,
    assignee: issue.assignee ?? "",
    watchers: normalizeWatcherList(issue.watchers),
    rootCause: issue.rootCause ?? "",
    startDate: normDateOnly(issue.startDate),
    dueDate: normDateOnly(issue.dueDate),
    level: issue.level ?? "",
    location: issue.location ?? "",
    isPublished: issue.isPublished !== false,
    customFieldValues: normalizeCustomFieldsRecord(issue.customFieldValues),
  };
}

export function getChangedIssueEditFields(
  existing: BimIssueModel,
  draft: IssueEditDraft,
  options?: { allowPublishToggle?: boolean },
): string[] {
  const changed: string[] = [];
  if (normText(existing.title) !== normText(draft.title)) changed.push("Title");
  if (normText(existing.description) !== normText(draft.description)) changed.push("Description");
  if (normText(existing.issueType) !== normText(draft.issueType)) changed.push("Type");
  if (normText(existing.issueSubtype) !== normText(draft.issueSubtype)) changed.push("Subtype");
  if (existing.status !== draft.status) changed.push("Status");
  if (existing.priority !== draft.priority) changed.push("Priority");
  if (normText(existing.assignee) !== normText(draft.assignee)) changed.push("Assignee");

  const prevWatchers = normalizeWatcherList(existing.watchers);
  const nextWatchers = normalizeWatcherList(draft.watchers);
  if (
    prevWatchers.length !== nextWatchers.length ||
    prevWatchers.some((w, i) => w !== nextWatchers[i])
  ) {
    changed.push("Watchers");
  }

  if (normText(existing.rootCause) !== normText(draft.rootCause)) changed.push("Root Cause");
  if (normDateOnly(existing.startDate) !== normDateOnly(draft.startDate)) changed.push("Start Date");
  if (normDateOnly(existing.dueDate) !== normDateOnly(draft.dueDate)) changed.push("Due Date");
  if (normText(existing.level) !== normText(draft.level)) changed.push("Level");
  if (normText(existing.location) !== normText(draft.location)) changed.push("Location");

  if (options?.allowPublishToggle === true) {
    const prevPub = existing.isPublished !== false;
    if (prevPub !== draft.isPublished) changed.push("Visibility");
  }

  if (customFieldsChanged(existing.customFieldValues, draft.customFieldValues)) {
    changed.push("Custom Fields");
  }

  return changed;
}

export function applyIssueEditDraft(
  existing: BimIssueModel,
  draft: IssueEditDraft,
  options: {
    actor: string;
    nowUtc: string;
    allowPublishToggle: boolean;
    newTimelineId?: () => string;
  },
): {
  changedFields: string[];
  updatedIssue: BimIssueModel;
  timelineEntries: IssueTimelineEntry[];
} {
  const nextTitle = normText(draft.title);
  if (!nextTitle) {
    return { changedFields: [], updatedIssue: existing, timelineEntries: [] };
  }

  const changedFields = getChangedIssueEditFields(existing, draft, {
    allowPublishToggle: options.allowPublishToggle,
  });
  if (changedFields.length === 0) {
    return { changedFields: [], updatedIssue: existing, timelineEntries: [] };
  }

  const nextId =
    options.newTimelineId ??
    (() =>
      typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
        ? crypto.randomUUID()
        : `tl-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`);

  const timelineEntries: IssueTimelineEntry[] = [];
  const addUpdate = (fieldName: string, previousValue: string, newValue: string) => {
    timelineEntries.push({
      id: nextId(),
      kind: "Updated",
      category: "UPDATE",
      actor: options.actor,
      occurredAtUtc: options.nowUtc,
      fieldName,
      previousValue: previousValue || "—",
      newValue: newValue || "—",
    });
  };

  if (changedFields.includes("Status")) {
    timelineEntries.push({
      id: nextId(),
      kind: "StatusChanged",
      category: "STATUS",
      actor: options.actor,
      occurredAtUtc: options.nowUtc,
      previousValue: existing.status,
      newValue: draft.status,
    });
  }
  if (changedFields.includes("Title")) {
    addUpdate("Title", normText(existing.title), nextTitle);
  }
  if (changedFields.includes("Description")) {
    addUpdate("Description", normText(existing.description), normText(draft.description));
  }
  if (changedFields.includes("Type")) {
    addUpdate("Type", normText(existing.issueType), normText(draft.issueType));
  }
  if (changedFields.includes("Subtype")) {
    addUpdate("Subtype", normText(existing.issueSubtype), normText(draft.issueSubtype));
  }
  if (changedFields.includes("Priority")) {
    addUpdate("Priority", existing.priority, draft.priority);
  }
  if (changedFields.includes("Assignee")) {
    addUpdate("Assignee", normText(existing.assignee) || "Unassigned", normText(draft.assignee) || "Unassigned");
  }
  if (changedFields.includes("Watchers")) {
    addUpdate(
      "Watchers",
      normalizeWatcherList(existing.watchers).join(", "),
      normalizeWatcherList(draft.watchers).join(", "),
    );
  }
  if (changedFields.includes("Root Cause")) {
    addUpdate("Root Cause", normText(existing.rootCause), normText(draft.rootCause));
  }
  if (changedFields.includes("Start Date")) {
    addUpdate("Start Date", normDateOnly(existing.startDate), normDateOnly(draft.startDate));
  }
  if (changedFields.includes("Due Date")) {
    addUpdate("Due Date", normDateOnly(existing.dueDate), normDateOnly(draft.dueDate));
  }
  if (changedFields.includes("Level")) {
    addUpdate("Level", normText(existing.level), normText(draft.level));
  }
  if (changedFields.includes("Location")) {
    addUpdate("Location", normText(existing.location), normText(draft.location));
  }
  if (changedFields.includes("Visibility")) {
    addUpdate(
      "Visibility",
      existing.isPublished === false ? "Draft" : "Published",
      draft.isPublished ? "Published" : "Draft",
    );
  }
  if (changedFields.includes("Custom Fields")) {
    addUpdate("Custom Fields", "Updated", "Modified");
  }

  // R1 .bimsync presence contract: keep optional fields untouched when not changed;
  // emit trimmed string (including "" when cleared) only if modified.
  const nextSubtype = changedFields.includes("Subtype")
    ? normText(draft.issueSubtype)
    : existing.issueSubtype;
  const nextStartDate = changedFields.includes("Start Date")
    ? normDateOnly(draft.startDate)
    : existing.startDate;
  const nextDueDate = changedFields.includes("Due Date")
    ? normDateOnly(draft.dueDate)
    : existing.dueDate;
  const nextCustomFields = changedFields.includes("Custom Fields")
    ? mergeCustomFieldValues(existing.customFieldValues, draft.customFieldValues)
    : existing.customFieldValues;

  let nextClosedBy = existing.closedBy;
  let nextClosedAtUtc = existing.closedAtUtc;
  if (changedFields.includes("Status")) {
    if (draft.status === "Closed") {
      nextClosedBy = options.actor;
      nextClosedAtUtc = options.nowUtc;
    } else if (existing.status === "Closed") {
      if (existing.closedBy !== undefined) nextClosedBy = "";
      if (existing.closedAtUtc !== undefined) nextClosedAtUtc = "";
    }
  }

  const nextPublished = options.allowPublishToggle
    ? draft.isPublished
    : existing.isPublished;

  const updatedIssue: BimIssueModel = {
    ...existing,
    title: nextTitle,
    description: normText(draft.description),
    issueType: normText(draft.issueType),
    ...(nextSubtype !== undefined ? { issueSubtype: nextSubtype } : {}),
    status: draft.status,
    priority: draft.priority,
    assignee: normText(draft.assignee),
    watchers: normalizeWatcherList(draft.watchers),
    rootCause: normText(draft.rootCause),
    ...(nextStartDate !== undefined ? { startDate: nextStartDate } : {}),
    ...(nextDueDate !== undefined ? { dueDate: nextDueDate } : {}),
    level: normText(draft.level),
    location: normText(draft.location),
    ...(nextPublished !== undefined ? { isPublished: nextPublished } : {}),
    ...(nextCustomFields !== undefined ? { customFieldValues: nextCustomFields } : {}),
    ...(nextClosedBy !== undefined ? { closedBy: nextClosedBy } : {}),
    ...(nextClosedAtUtc !== undefined ? { closedAtUtc: nextClosedAtUtc } : {}),
    updatedAtUtc: options.nowUtc,
    updatedBy: options.actor,
    timeline: [...timelineEntries, ...(existing.timeline ?? [])],
  };

  return { changedFields, updatedIssue, timelineEntries };
}
