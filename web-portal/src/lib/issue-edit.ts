import { normalizeWatcherList } from "./issue-permissions";
import type {
  BimCustomFieldDefinition,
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

interface ChangedCustomFieldEntry {
  fieldId: string;
  prev: string;
  next: string;
}

function getChangedCustomFieldEntries(
  baselineValues: Record<string, string> | undefined,
  draftValues: Record<string, string>,
): ChangedCustomFieldEntry[] {
  const mergedDraft = mergeCustomFieldValues(baselineValues, draftValues);
  const a = normalizeCustomFieldsRecord(baselineValues);
  const b = normalizeCustomFieldsRecord(mergedDraft);
  const keys = Array.from(new Set([...Object.keys(a), ...Object.keys(b)])).sort();
  const entries: ChangedCustomFieldEntry[] = [];
  for (const key of keys) {
    const prev = a[key] ?? "";
    const next = b[key] ?? "";
    if (prev !== next) {
      entries.push({ fieldId: key, prev, next });
    }
  }
  return entries;
}

function customFieldsChanged(
  existing: Record<string, string> | undefined,
  draftValues: Record<string, string>,
): boolean {
  return getChangedCustomFieldEntries(existing, draftValues).length > 0;
}

export function customFieldsDiffer(
  aValues: Record<string, string> | undefined,
  bValues: Record<string, string> | undefined,
): boolean {
  const a = normalizeCustomFieldsRecord(aValues);
  const b = normalizeCustomFieldsRecord(bValues);
  const keys = new Set([...Object.keys(a), ...Object.keys(b)]);
  for (const key of keys) {
    if ((a[key] ?? "") !== (b[key] ?? "")) return true;
  }
  return false;
}

export function resolveEffectiveCustomFieldValues(
  baseValues: Record<string, string> | undefined,
  liveValues: Record<string, string> | undefined,
  draftValues: Record<string, string>,
  touchedFieldIds?: Iterable<string>,
): Record<string, string> {
  const merged = normalizeCustomFieldsRecord(liveValues ?? baseValues);
  const changedIds = new Set(
    getChangedCustomFieldEntries(baseValues, draftValues).map((e) => e.fieldId),
  );
  if (touchedFieldIds) {
    for (const rawId of touchedFieldIds) {
      const id = rawId.trim().toLowerCase();
      if (id) changedIds.add(id);
    }
  }
  const draftMap = normalizeCustomFieldsRecord(draftValues);
  for (const id of changedIds) {
    if (draftMap[id]) merged[id] = draftMap[id];
    else delete merged[id];
  }
  return merged;
}

export function getMissingRequiredCustomFields(
  definitions: BimCustomFieldDefinition[] | undefined,
  values: Record<string, string>,
): BimCustomFieldDefinition[] {
  if (!definitions || definitions.length === 0) return [];
  const normalizedValues = normalizeCustomFieldsRecord(values);
  const missing: BimCustomFieldDefinition[] = [];
  for (const cf of definitions) {
    if (!cf.isActive || !cf.isRequired) continue;
    const key = cf.id.trim().toLowerCase();
    if (!key) continue;
    const fType = (cf.fieldType ?? "").trim().toLowerCase();
    const rawVal = normText(normalizedValues[key]);
    if (fType === "checkbox" || fType === "bool" || fType === "boolean") {
      if (rawVal.toLowerCase() !== "true") missing.push(cf);
    } else if (!rawVal) {
      missing.push(cf);
    }
  }
  return missing;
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

export function resolveClosedAuditPatch(
  previous: Pick<BimIssueModel, "status" | "closedBy" | "closedAtUtc">,
  nextStatus: BimIssueModel["status"],
  actor: string,
  nowUtc: string,
): { closedBy?: string; closedAtUtc?: string } {
  if (nextStatus === "Closed") {
    if (previous.status !== "Closed" || !previous.closedBy?.trim() || !previous.closedAtUtc?.trim()) {
      return { closedBy: actor, closedAtUtc: nowUtc };
    }
    return { closedBy: previous.closedBy, closedAtUtc: previous.closedAtUtc };
  }
  if (
    previous.status === "Closed" ||
    Boolean(previous.closedBy?.trim()) ||
    Boolean(previous.closedAtUtc?.trim())
  ) {
    return { closedBy: "", closedAtUtc: "" };
  }
  return {
    ...(previous.closedBy !== undefined ? { closedBy: previous.closedBy } : {}),
    ...(previous.closedAtUtc !== undefined ? { closedAtUtc: previous.closedAtUtc } : {}),
  };
}

export function applyIssueEditDraft(
  existing: BimIssueModel,
  draft: IssueEditDraft,
  options: {
    actor: string;
    nowUtc: string;
    allowPublishToggle: boolean;
    baseIssue?: BimIssueModel;
    customFieldDefinitions?: BimCustomFieldDefinition[];
    touchedCustomFieldIds?: string[];
    newTimelineId?: () => string;
  },
): {
  changedFields: string[];
  updatedIssue: BimIssueModel;
  timelineEntries: IssueTimelineEntry[];
} {
  const baseline = options.baseIssue ?? existing;
  const touchedFields = getChangedIssueEditFields(baseline, draft, {
    allowPublishToggle: options.allowPublishToggle,
  });
  const normalizedTouchedCfIds = Array.from(
    new Set(
      (options.touchedCustomFieldIds ?? [])
        .map((id) => id.trim().toLowerCase())
        .filter(Boolean),
    ),
  );
  if (touchedFields.length === 0 && normalizedTouchedCfIds.length === 0) {
    return { changedFields: [], updatedIssue: existing, timelineEntries: [] };
  }
  if (touchedFields.includes("Title") && !normText(draft.title)) {
    return { changedFields: [], updatedIssue: existing, timelineEntries: [] };
  }

  // Patch ONLY fields the user actually touched relative to `baseline` onto `existing`
  // so concurrent poll updates to untouched fields are preserved.
  const patchedDraft = createIssueEditDraft(existing);
  if (touchedFields.includes("Title")) patchedDraft.title = draft.title;
  if (touchedFields.includes("Description")) patchedDraft.description = draft.description;
  if (touchedFields.includes("Type")) patchedDraft.issueType = draft.issueType;
  if (touchedFields.includes("Subtype")) patchedDraft.issueSubtype = draft.issueSubtype;
  if (touchedFields.includes("Status")) patchedDraft.status = draft.status;
  if (touchedFields.includes("Priority")) patchedDraft.priority = draft.priority;
  if (touchedFields.includes("Assignee")) patchedDraft.assignee = draft.assignee;
  if (touchedFields.includes("Watchers")) patchedDraft.watchers = normalizeWatcherList(draft.watchers);
  if (touchedFields.includes("Root Cause")) patchedDraft.rootCause = draft.rootCause;
  if (touchedFields.includes("Start Date")) patchedDraft.startDate = draft.startDate;
  if (touchedFields.includes("Due Date")) patchedDraft.dueDate = draft.dueDate;
  if (touchedFields.includes("Level")) patchedDraft.level = draft.level;
  if (touchedFields.includes("Location")) patchedDraft.location = draft.location;
  if (touchedFields.includes("Visibility") && options.allowPublishToggle) {
    patchedDraft.isPublished = draft.isPublished;
  }
  if (touchedFields.includes("Custom Fields") || normalizedTouchedCfIds.length > 0) {
    const userCfChanges = getChangedCustomFieldEntries(baseline.customFieldValues, draft.customFieldValues);
    const nextCfMap = { ...patchedDraft.customFieldValues };
    for (const cf of userCfChanges) {
      // Keep explicit "" on cleared keys so mergeCustomFieldValues deletes them from existing.
      nextCfMap[cf.fieldId] = cf.next;
    }
    for (const touchedId of normalizedTouchedCfIds) {
      const val = normText(draft.customFieldValues?.[touchedId]);
      nextCfMap[touchedId] = val;
    }
    patchedDraft.customFieldValues = nextCfMap;
  }

  const nextTitle = normText(patchedDraft.title);
  if (!nextTitle) {
    return { changedFields: [], updatedIssue: existing, timelineEntries: [] };
  }

  const changedFields = getChangedIssueEditFields(existing, patchedDraft, {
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
      newValue: patchedDraft.status,
    });
  }
  if (changedFields.includes("Title")) {
    addUpdate("Title", normText(existing.title), nextTitle);
  }
  if (changedFields.includes("Description")) {
    addUpdate("Description", normText(existing.description), normText(patchedDraft.description));
  }
  if (changedFields.includes("Type")) {
    addUpdate("IssueType", normText(existing.issueType), normText(patchedDraft.issueType));
  }
  if (changedFields.includes("Subtype")) {
    addUpdate("IssueSubtype", normText(existing.issueSubtype), normText(patchedDraft.issueSubtype));
  }
  if (changedFields.includes("Priority")) {
    addUpdate("Priority", existing.priority, patchedDraft.priority);
  }
  if (changedFields.includes("Assignee")) {
    addUpdate("Assignee", normText(existing.assignee) || "Unassigned", normText(patchedDraft.assignee) || "Unassigned");
  }
  if (changedFields.includes("Watchers")) {
    addUpdate(
      "Watchers",
      normalizeWatcherList(existing.watchers).join(", "),
      normalizeWatcherList(patchedDraft.watchers).join(", "),
    );
  }
  if (changedFields.includes("Root Cause")) {
    addUpdate("Root Cause", normText(existing.rootCause), normText(patchedDraft.rootCause));
  }
  if (changedFields.includes("Start Date")) {
    addUpdate("Start Date", normDateOnly(existing.startDate), normDateOnly(patchedDraft.startDate));
  }
  if (changedFields.includes("Due Date")) {
    addUpdate("Due Date", normDateOnly(existing.dueDate), normDateOnly(patchedDraft.dueDate));
  }
  if (changedFields.includes("Level")) {
    addUpdate("Level", normText(existing.level), normText(patchedDraft.level));
  }
  if (changedFields.includes("Location")) {
    addUpdate("Location", normText(existing.location), normText(patchedDraft.location));
  }
  if (changedFields.includes("Visibility")) {
    addUpdate(
      "IsPublished",
      existing.isPublished === false ? "Draft" : "Published",
      patchedDraft.isPublished ? "Published" : "Draft",
    );
  }
  if (changedFields.includes("Custom Fields")) {
    const cfNameById = new Map<string, string>();
    for (const def of options.customFieldDefinitions ?? []) {
      const idKey = def.id?.trim().toLowerCase();
      const name = def.name?.trim();
      if (idKey && name) cfNameById.set(idKey, name);
    }
    for (const cf of getChangedCustomFieldEntries(existing.customFieldValues, patchedDraft.customFieldValues)) {
      const label = cfNameById.has(cf.fieldId)
        ? `CF:${cfNameById.get(cf.fieldId)}`
        : `CF:${cf.fieldId}`;
      addUpdate(label, cf.prev, cf.next);
    }
  }

  // R1 .bimsync presence contract: keep optional fields untouched when not changed;
  // emit trimmed string (including "" when cleared) only if modified.
  const nextIssueType = changedFields.includes("Type")
    ? normText(patchedDraft.issueType)
    : existing.issueType;
  const nextSubtype = changedFields.includes("Subtype")
    ? normText(patchedDraft.issueSubtype)
    : existing.issueSubtype;
  const nextStartDate = changedFields.includes("Start Date")
    ? normDateOnly(patchedDraft.startDate)
    : existing.startDate;
  const nextDueDate = changedFields.includes("Due Date")
    ? normDateOnly(patchedDraft.dueDate)
    : existing.dueDate;
  const nextCustomFields = changedFields.includes("Custom Fields")
    ? mergeCustomFieldValues(existing.customFieldValues, patchedDraft.customFieldValues)
    : existing.customFieldValues;

  const closedPatch = changedFields.includes("Status")
    ? resolveClosedAuditPatch(existing, patchedDraft.status, options.actor, options.nowUtc)
    : {
        ...(existing.closedBy !== undefined ? { closedBy: existing.closedBy } : {}),
        ...(existing.closedAtUtc !== undefined ? { closedAtUtc: existing.closedAtUtc } : {}),
      };
  const nextClosedBy = closedPatch.closedBy;
  const nextClosedAtUtc = closedPatch.closedAtUtc;

  const nextPublished =
    changedFields.includes("Visibility") && options.allowPublishToggle
      ? patchedDraft.isPublished
      : existing.isPublished;

  const updatedIssue: BimIssueModel = {
    ...existing,
    title: nextTitle,
    description: normText(patchedDraft.description),
    ...(nextIssueType !== undefined ? { issueType: nextIssueType } : {}),
    ...(nextSubtype !== undefined ? { issueSubtype: nextSubtype } : {}),
    status: patchedDraft.status,
    priority: patchedDraft.priority,
    assignee: normText(patchedDraft.assignee),
    watchers: normalizeWatcherList(patchedDraft.watchers),
    rootCause: normText(patchedDraft.rootCause),
    ...(nextStartDate !== undefined ? { startDate: nextStartDate } : {}),
    ...(nextDueDate !== undefined ? { dueDate: nextDueDate } : {}),
    level: normText(patchedDraft.level),
    location: normText(patchedDraft.location),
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
