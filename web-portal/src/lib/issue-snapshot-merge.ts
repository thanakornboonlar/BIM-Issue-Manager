import type { DeletedSourceTombstone, SyncImportSummary } from "./types";
import type { ParsedBimsyncPackage } from "./bimsync-parser";

export function mergeSourceHistory(previous: SyncImportSummary | null, issues: { id:string; sourceType?:DeletedSourceTombstone["sourceType"]; sourceReference?:string }[], parsed: ParsedBimsyncPackage) {
  const history=new Map(previous?.deletedSourceTombstones?.map(t=>[t.issueId.toLowerCase(),t]));
  const deleted=new Set(parsed.deletedIssueIds.map(id=>id.toLowerCase()));
  const details=new Map(parsed.deletionDetails?.map(t=>[t.issueId.toLowerCase(),t]));
  for (const t of parsed.deletedSourceTombstones ?? []) {
    if (!history.has(t.issueId.toLowerCase())) history.set(t.issueId.toLowerCase(), t);
  }
  for (const issue of issues) {
    const id = issue.id.toLowerCase();
    if (deleted.has(id) && issue.sourceType && issue.sourceReference) {
      history.set(id, { issueId: issue.id, sourceType: issue.sourceType, sourceReference: issue.sourceReference,
        deletedAtUtc: "", ...details.get(id) });
    }
  }
  // A package without team_directory.json (or a stripped non-admin push, R7) keeps the last rules.
  const clashAutoAssignRules = parsed.summary.clashAutoAssignRules ?? previous?.clashAutoAssignRules;
  return { ...parsed.summary, deletedSourceTombstones:Array.from(history.values()),
    ...(clashAutoAssignRules !== undefined ? { clashAutoAssignRules } : {}) };
}
import type { BimIssueModel, IssueMediaReference, IssueTimelineEntry } from "./types";

/**
 * Presence-aware Desktop metadata (R1): when the newer record never received one of these fields
 * (undefined, e.g. an older Web delta), keep the value from the other record instead of dropping it.
 * Both `dueDate` and `issueType` now parse via `optionalRawText`, so absent stays `undefined`
 * while an explicit clear round-trips as `""`.
 */
const CARRIED_DESKTOP_METADATA = [
  "dueDate",
  "startDate",
  "issueType",
  "issueSubtype",
  "closedBy",
  "closedAtUtc",
  "viewpointReference",
  "customFieldValues",
] as const satisfies readonly (keyof BimIssueModel)[];

export function discardFailedIssueEdit<T>(pending: Map<string, T> | undefined, issueId: string, failed: T): boolean {
  if (!pending || pending.get(issueId) !== failed) return false;
  return pending.delete(issueId);
}

export function stripInlineMediaDataUrls(issues: BimIssueModel[]): BimIssueModel[] {
  function strip<T extends IssueMediaReference>({ dataUrl: _dataUrl, ...reference }: T): Omit<T, "dataUrl"> {
    // An archive reference alone cannot render through issueMediaSource.
    return reference.mediaUrl ? reference : { ...reference, dataUrl: _dataUrl };
  }
  return issues.map((issue) => ({
    ...issue,
    images: issue.images.map(strip),
    attachments: issue.attachments?.map(strip),
  }));
}

/** Default tolerance before a client clock is treated as running ahead of the server (R3). */
export const DEFAULT_MAX_FUTURE_SKEW_MS = 60_000;

export interface MergeProjectedIssuesOptions {
  /**
   * Server-assigned receive time of the package being merged (`cloud_sync_packages.created_at_utc`).
   * Client timestamps claiming to be later than this (plus the skew tolerance) are clamped (R3).
   */
  serverReceivedAtUtc?: string;
  maxFutureSkewMs?: number;
}

const DISPLAY_NUMBER_PATTERN = /^(?:ISSUE|ISS)-(\d+)$/i;

/** R2: `ISSUE-032` / `ISS-032` -> 32; anything else (empty, malformed, zero) -> 0. */
export function parseIssueDisplayNumber(displayId?: string | null): number {
  const match = DISPLAY_NUMBER_PATTERN.exec((displayId ?? "").trim());
  if (!match) return 0;
  const value = Number.parseInt(match[1], 10);
  return Number.isSafeInteger(value) && value > 0 ? value : 0;
}

/** R2: canonical Desktop-compatible display id (`Issue.FormatDisplayId`): `ISSUE-` + 3-digit minimum. */
export function formatCanonicalDisplayId(issueNumber: number): string {
  return "ISSUE-" + String(Math.max(0, Math.trunc(issueNumber))).padStart(3, "0");
}

/**
 * R3 clock-skew guard: a client timestamp is trusted unless it claims to be later than the
 * server receive time by more than `maxFutureSkewMs`, in which case the server time wins.
 * Invalid client values fall back to the server time (or 0 when neither parses).
 */
export function resolveEffectiveTimestampMs(
  clientIso?: string | null,
  serverIso?: string | null,
  maxFutureSkewMs: number = DEFAULT_MAX_FUTURE_SKEW_MS,
): number {
  const serverMs = serverIso ? Date.parse(serverIso) : Number.NaN;
  const clientMs = clientIso ? Date.parse(clientIso) : Number.NaN;
  if (Number.isNaN(clientMs)) return Number.isNaN(serverMs) ? 0 : serverMs;
  if (!Number.isNaN(serverMs) && clientMs > serverMs + maxFutureSkewMs) return serverMs;
  return clientMs;
}

/** R3: issue fields merged independently, keyed by their normalized history field name. */
const FIELD_MERGE_KEYS = {
  title: "title",
  description: "description",
  status: "status",
  priority: "priority",
  assignee: "assignee",
  watchers: "watchers",
  duedate: "dueDate",
  startdate: "startDate",
  level: "level",
  location: "location",
  rootcause: "rootCause",
  issuetype: "issueType",
  issuesubtype: "issueSubtype",
  ispublished: "isPublished",
} as const satisfies Record<string, keyof BimIssueModel>;
type MergeField = keyof typeof FIELD_MERGE_KEYS;

/** Maps a timeline entry to the tracked field it edits (Web `StatusChanged`, Desktop/Web `fieldName`). */
function timelineMergeField(entry: IssueTimelineEntry): MergeField | null {
  if (entry.kind === "StatusChanged") return "status";
  const normalized = (entry.fieldName ?? "").trim().toLowerCase().replace(/[\s_-]+/g, "");
  return Object.prototype.hasOwnProperty.call(FIELD_MERGE_KEYS, normalized) ? (normalized as MergeField) : null;
}

function normTimelineId(id: string | undefined): string {
  return (id ?? "").trim().toLowerCase();
}

function latestFieldEdits(entries: IssueTimelineEntry[], excludeIds: Set<string>, clamp: (iso?: string) => number) {
  const latest = new Map<MergeField, number>();
  for (const entry of entries) {
    const tid = normTimelineId(entry.id);
    if (!tid || excludeIds.has(tid)) continue;
    const field = timelineMergeField(entry);
    if (!field) continue;
    const at = clamp(entry.occurredAtUtc);
    if (!latest.has(field) || at > latest.get(field)!) latest.set(field, at);
  }
  return latest;
}

function earliestValidIso(...values: (string | undefined)[]): string | undefined {
  let best: string | undefined;
  let bestMs = Number.POSITIVE_INFINITY;
  for (const value of values) {
    const ms = value ? Date.parse(value) : Number.NaN;
    if (!Number.isNaN(ms) && ms < bestMs) {
      best = value;
      bestMs = ms;
    }
  }
  return best ?? values.find((value) => value);
}

function isIssueNumberEntry(entry: IssueTimelineEntry): boolean {
  return (entry.fieldName ?? "").trim().toLowerCase() === "issuenumber";
}

/** Mirrors Desktop `IssueSyncService.HasRenumberedIssue`: the record carries an explicit renumber to its own id. */
function hasRenumberedDisplayId(issue: BimIssueModel): boolean {
  return parseIssueDisplayNumber(issue.displayId) > 0 &&
    issue.timeline.some((entry) => isIssueNumberEntry(entry) && (entry.newValue ?? "").trim() === issue.displayId.trim());
}

function sortTimelineDescending(entries: IssueTimelineEntry[]): IssueTimelineEntry[] {
  return entries.sort((a, b) => {
    const am = Date.parse(a.occurredAtUtc);
    const bm = Date.parse(b.occurredAtUtc);
    if (!Number.isNaN(am) && !Number.isNaN(bm) && am !== bm) return bm - am;
    return b.occurredAtUtc.localeCompare(a.occurredAtUtc);
  });
}

/**
 * Replays incoming package issues onto the projected building snapshot.
 *
 * R2: display ids are canonical per building — no two surviving issues share one. A new issue
 * whose number is taken (or invalid) gets `max + 1` plus an `IssueNumber` timeline entry, which
 * Desktop applies through `HasRenumberedIssue`. Existing issues keep their number unless the
 * incoming record carries an explicit `IssueNumber` renumber to a free number.
 *
 * R3: tracked fields merge independently from the timeline entries each side has that the other
 * does not; client clocks are clamped to the package's server receive time.
 */
export function mergeProjectedIssues(
  existing: BimIssueModel[],
  incoming: BimIssueModel[],
  tombstones: string[],
  options?: MergeProjectedIssuesOptions,
): BimIssueModel[] {
  const serverIso = options?.serverReceivedAtUtc;
  const skewMs = options?.maxFutureSkewMs ?? DEFAULT_MAX_FUTURE_SKEW_MS;
  const clamp = (iso?: string) => resolveEffectiveTimestampMs(iso, serverIso, skewMs);
  const removed = new Set(tombstones.map((id) => id.toLowerCase()));
  const byId = new Map(existing.map((issue) => [issue.id.toLowerCase(), issue]));
  for (const id of removed) byId.delete(id);

  // R2: canonical number registry built from the surviving snapshot.
  const usedNumbers = new Map<number, string>();
  const needsNumber = new Set<string>();
  let maxNumber = 0;
  for (const [id, issue] of byId) {
    const n = parseIssueDisplayNumber(issue.displayId);
    maxNumber = Math.max(maxNumber, n);
    if (n > 0 && !usedNumbers.has(n)) usedNumbers.set(n, id);
    else needsNumber.add(id);
  }
  const renumberEntry = (issue: BimIssueModel, canonical: number, fromDisplayId: string): IssueTimelineEntry => ({
    id: `renum-${issue.id}-${canonical}`,
    kind: "Updated",
    category: "UPDATE",
    actor: "Cloud Sync",
    occurredAtUtc: serverIso || issue.updatedAtUtc,
    fieldName: "IssueNumber",
    previousValue: fromDisplayId || "",
    newValue: formatCanonicalDisplayId(canonical),
  });
  const allocate = (issue: BimIssueModel, id: string): BimIssueModel => {
    const canonical = ++maxNumber;
    usedNumbers.set(canonical, id);
    const entry = renumberEntry(issue, canonical, issue.displayId);
    return {
      ...issue,
      displayId: formatCanonicalDisplayId(canonical),
      timeline: sortTimelineDescending([entry, ...issue.timeline.filter((item) => item.id !== entry.id)]),
    };
  };

  for (const next of incoming) {
    const id = next.id.toLowerCase();
    if (removed.has(id)) continue;
    const previous = byId.get(id);
    const nextUpdatedMs = clamp(next.updatedAtUtc);
    const previousUpdatedMs = previous ? clamp(previous.updatedAtUtc) : Number.NEGATIVE_INFINITY;
    const takeNext = !previous || nextUpdatedMs >= previousUpdatedMs;
    const winner = takeNext ? next : previous!;
    const other = takeNext ? previous : next;
    const deletedImages = new Set([...(previous?.deletedImageIds ?? []), ...(next.deletedImageIds ?? [])].map((value) => value.toLowerCase()));
    const deletedAttachments = new Set([...(previous?.deletedAttachmentIds ?? []), ...(next.deletedAttachmentIds ?? [])].map((value) => value.toLowerCase()));
    function mergeMedia<T extends IssueMediaReference & { id: string }>(primary: T[], secondary: T[], deleted: Set<string>) {
      const entries = new Map(secondary.map((item) => [item.id.toLowerCase(), item]));
      for (const item of primary) {
        const key = item.id.toLowerCase();
        const prior = entries.get(key);
        entries.set(key, {
          ...prior,
          ...item,
          ...(!item.archivePackageId && prior?.archivePackageId ? {
            archivePackageId: prior.archivePackageId,
            archivePath: prior.archivePath,
            r2Key: prior.r2Key,
            mediaUrl: prior.mediaUrl,
          } : {}),
        });
      }
      return Array.from(entries.values()).filter((item) => !deleted.has(item.id.toLowerCase()));
    }
    const timeline = new Map<string, IssueTimelineEntry>();
    for (const entry of other?.timeline ?? []) {
      const tid = normTimelineId(entry.id);
      if (tid) timeline.set(tid, entry);
    }
    for (const entry of winner.timeline) {
      const tid = normTimelineId(entry.id);
      if (tid) timeline.set(tid, entry);
    }
    // Committed previous timeline entries remain immutable if an incoming package reuses an ID.
    for (const entry of previous?.timeline ?? []) {
      const tid = normTimelineId(entry.id);
      if (tid) timeline.set(tid, entry);
    }

    // R3: field-level merge driven by the timeline entries unique to each side.
    const fieldValues: Partial<BimIssueModel> = {};
    if (previous) {
      const previousIds = new Set(previous.timeline.map((entry) => normTimelineId(entry.id)).filter(Boolean));
      const nextIds = new Set(next.timeline.map((entry) => normTimelineId(entry.id)).filter(Boolean));
      const previousOnly = latestFieldEdits(previous.timeline, nextIds, clamp);
      const nextOnly = latestFieldEdits(next.timeline, previousIds, clamp);
      for (const field of Object.keys(FIELD_MERGE_KEYS) as MergeField[]) {
        const key = FIELD_MERGE_KEYS[field];
        const previousAt = key === "isPublished" && previous.isPublished === undefined ? undefined : previousOnly.get(field);
        const nextAt = key === "isPublished" && next.isPublished === undefined ? undefined : nextOnly.get(field);
        let source: BimIssueModel;
        if (nextAt !== undefined && previousAt === undefined) source = next;
        else if (previousAt !== undefined && nextAt === undefined) source = previous;
        else if (previousAt !== undefined && nextAt !== undefined) source = nextAt > previousAt ? next : previousAt > nextAt ? previous : winner;
        else source = winner;
        // Copy only values the chosen side really carries; an absent key stays absent (R1 presence).
        if (Object.prototype.hasOwnProperty.call(source, key)) Object.assign(fieldValues, { [key]: source[key] });
        else if (Object.prototype.hasOwnProperty.call(winner, key)) Object.assign(fieldValues, { [key]: undefined });
        if (field === "status") {
          if (source.status === "Closed") {
            if (source.closedBy?.trim()) fieldValues.closedBy = source.closedBy;
            if (source.closedAtUtc?.trim()) fieldValues.closedAtUtc = source.closedAtUtc;
          } else if (
            source.closedBy === "" ||
            source.closedAtUtc === "" ||
            other?.status === "Closed" ||
            previous.status === "Closed"
          ) {
            const hasClosedBy =
              Object.prototype.hasOwnProperty.call(source, "closedBy") ||
              Object.prototype.hasOwnProperty.call(winner, "closedBy") ||
              Boolean(other && Object.prototype.hasOwnProperty.call(other, "closedBy"));
            const hasClosedAt =
              Object.prototype.hasOwnProperty.call(source, "closedAtUtc") ||
              Object.prototype.hasOwnProperty.call(winner, "closedAtUtc") ||
              Boolean(other && Object.prototype.hasOwnProperty.call(other, "closedAtUtc"));
            if (hasClosedBy) fieldValues.closedBy = "";
            if (hasClosedAt) fieldValues.closedAtUtc = "";
          }
        }
      }
    }
    const carried: Partial<BimIssueModel> = {};
    for (const key of CARRIED_DESKTOP_METADATA) {
      const merged = key in fieldValues ? fieldValues[key] : winner[key];
      const fallback = [other?.[key], previous?.[key], next[key]].find((value) => value !== undefined);
      if (merged === undefined && fallback !== undefined) {
        Object.assign(carried, { [key]: fallback });
      }
    }
    // CreatedAtUtc never moves forward: keep the earliest valid value.
    const createdAtUtc = earliestValidIso(previous?.createdAtUtc, next.createdAtUtc);
    // UpdatedAtUtc / UpdatedBy follow the latest clamped edit; a clamped claim stores the server time.
    const nextWasClamped = Boolean(serverIso) && !Number.isNaN(Date.parse(next.updatedAtUtc)) &&
      nextUpdatedMs < Date.parse(next.updatedAtUtc);
    const latestIsNext = !previous || nextUpdatedMs > previousUpdatedMs || (nextUpdatedMs === previousUpdatedMs && takeNext);
    const updatedAtUtc = latestIsNext ? (nextWasClamped ? serverIso! : next.updatedAtUtc) : previous!.updatedAtUtc;
    const updatedBy = latestIsNext ? next.updatedBy : previous!.updatedBy;

    let merged: BimIssueModel = {
      ...winner,
      ...fieldValues,
      ...carried,
      isPublished: fieldValues.isPublished ?? winner.isPublished ?? other?.isPublished ?? true,
      createdBy: previous?.createdBy || winner.createdBy,
      ...(createdAtUtc ? { createdAtUtc } : {}),
      updatedAtUtc,
      updatedBy,
      images: mergeMedia(winner.images, other?.images ?? [], deletedImages)
        .sort((a, b) => a.displayOrder - b.displayOrder),
      attachments: mergeMedia(winner.attachments ?? [], other?.attachments ?? [], deletedAttachments),
      deletedImageIds: Array.from(deletedImages),
      deletedAttachmentIds: Array.from(deletedAttachments),
      timeline: sortTimelineDescending(Array.from(timeline.values())),
    };

    // R2: canonical display id.
    const nextNumber = parseIssueDisplayNumber(next.displayId);
    if (previous) {
      const owner = usedNumbers.get(nextNumber);
      if (hasRenumberedDisplayId(next) && (owner === undefined || owner === id)) {
        const previousNumber = parseIssueDisplayNumber(previous.displayId);
        if (usedNumbers.get(previousNumber) === id) usedNumbers.delete(previousNumber);
        usedNumbers.set(nextNumber, id);
        maxNumber = Math.max(maxNumber, nextNumber);
        needsNumber.delete(id);
        merged = { ...merged, displayId: formatCanonicalDisplayId(nextNumber) };
      } else {
        merged = { ...merged, displayId: previous.displayId };
      }
    } else if (nextNumber > 0 && !usedNumbers.has(nextNumber)) {
      usedNumbers.set(nextNumber, id);
      maxNumber = Math.max(maxNumber, nextNumber);
    } else {
      merged = allocate(merged, id);
    }
    byId.set(id, merged);
  }

  // R2: legacy snapshots may already hold duplicate or missing numbers; repair them deterministically.
  for (const id of needsNumber) {
    const issue = byId.get(id);
    if (issue) byId.set(id, allocate(issue, id));
  }
  return Array.from(byId.values());
}

/** R2: map of lowercase issue id -> canonical display id for clients reconciling optimistic numbers. */
export function collectCanonicalDisplayIds(issues: Pick<BimIssueModel, "id" | "displayId">[]): Record<string, string> {
  const result: Record<string, string> = {};
  for (const issue of issues) {
    if (issue.id && issue.displayId) result[issue.id.toLowerCase()] = issue.displayId;
  }
  return result;
}

/**
 * R2: applies server canonical display ids to locally held issues (e.g. an optimistic Web number).
 * Returns the original array when nothing changes so React state stays referentially stable.
 */
export function applyCanonicalDisplayIds<T extends Pick<BimIssueModel, "id" | "displayId">>(
  issues: T[],
  canonicalDisplayIds?: Record<string, string> | null,
): T[] {
  if (!canonicalDisplayIds) return issues;
  let changed = false;
  const next = issues.map((issue) => {
    const canonical = canonicalDisplayIds[issue.id.toLowerCase()] ?? canonicalDisplayIds[issue.id];
    if (!canonical || canonical === issue.displayId || parseIssueDisplayNumber(canonical) <= 0) return issue;
    changed = true;
    return { ...issue, displayId: canonical };
  });
  return changed ? next : issues;
}
