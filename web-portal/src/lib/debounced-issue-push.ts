import type { BimIssueModel } from "./types";

export interface PendingBuildingPushBatch<TProject, TBuilding> {
  project: TProject;
  building: TBuilding;
  changedIssueIds: string[];
  summary: string;
  editCount: number;
}

export interface DebouncedPushCoalescerOptions<TProject, TBuilding> {
  delayMs?: number;
  onFlush: (batch: PendingBuildingPushBatch<TProject, TBuilding>) => void | Promise<void>;
  scheduleTimer?: (fn: () => void, ms: number) => unknown;
  cancelTimer?: (handle: unknown) => void;
}

export function buildCoalescedPushSummary(
  summaries: string[],
  changedIssueCount: number,
  actorFallback?: string,
): string {
  if (summaries.length === 1) return summaries[0];
  if (summaries.length > 1) {
    return `${summaries[summaries.length - 1]} (+${summaries.length - 1} rapid edit(s), ${changedIssueCount} issue(s))`;
  }
  return `Web Portal update (${changedIssueCount} issue(s))${actorFallback ? ` by ${actorFallback}` : ""}`;
}

export function createDebouncedPushCoalescer<TProject, TBuilding>(
  options: DebouncedPushCoalescerOptions<TProject, TBuilding>,
) {
  type Edit = { project: TProject; building: TBuilding; changedIssueId: string; summary: string };
  type Pending = {
    project: TProject;
    building: TBuilding;
    issueIds: Set<string>;
    summaries: string[];
    timer: unknown;
  };
  const pending = new Map<string, Pending>();
  const delayMs = options.delayMs ?? 700;
  const scheduleTimer = options.scheduleTimer ?? ((fn, ms) => setTimeout(fn, ms));
  const cancelTimer = options.cancelTimer ?? ((handle) => clearTimeout(handle as ReturnType<typeof setTimeout>));

  function takePending(buildingId: string): PendingBuildingPushBatch<TProject, TBuilding> | null {
    const batch = pending.get(buildingId);
    if (!batch) return null;
    pending.delete(buildingId);
    cancelTimer(batch.timer);
    return {
      project: batch.project,
      building: batch.building,
      changedIssueIds: [...batch.issueIds],
      summary: buildCoalescedPushSummary(batch.summaries, batch.issueIds.size),
      editCount: batch.summaries.length,
    };
  }

  function flush(buildingId: string): void {
    const batch = takePending(buildingId);
    if (batch) void options.onFlush(batch);
  }

  return {
    enqueue(buildingId: string, item: Edit): void {
      const previous = pending.get(buildingId);
      const batch: Pending = {
        project: item.project,
        building: item.building,
        issueIds: previous?.issueIds ?? new Set(),
        summaries: previous?.summaries ?? [],
        timer: null,
      };
      if (previous) cancelTimer(previous.timer);
      batch.issueIds.add(item.changedIssueId);
      batch.summaries.push(item.summary);
      pending.set(buildingId, batch);
      batch.timer = scheduleTimer(() => {
        if (pending.get(buildingId) === batch) flush(buildingId);
      }, delayMs);
    },
    takePending,
    flush,
    flushAll(): void {
      for (const buildingId of [...pending.keys()]) flush(buildingId);
    },
    hasPending(buildingId?: string): boolean {
      return buildingId === undefined ? pending.size > 0 : pending.has(buildingId);
    },
    dispose(): void {
      for (const buildingId of [...pending.keys()]) takePending(buildingId);
    },
  };
}

export interface PendingIssueEdit {
  issue: BimIssueModel;
  previous?: BimIssueModel;
  accepted?: boolean;
  acceptedBaseRevision?: number;
  acceptedPackageId?: string;
}

export function markPendingEditAccepted(
  mutation: PendingIssueEdit,
  pendingMap: Map<string, PendingIssueEdit> | undefined,
  options?: {
    baseRevision?: number;
    packageId?: string;
    canonicalDisplayIds?: Record<string, string>;
  },
): void {
  mutation.accepted = true;
  mutation.acceptedBaseRevision = options?.baseRevision;
  mutation.acceptedPackageId = options?.packageId;

  const canonicalId = options?.canonicalDisplayIds?.[mutation.issue.id.toLowerCase()]?.trim();
  if (canonicalId && mutation.issue.displayId !== canonicalId) {
    mutation.issue = { ...mutation.issue, displayId: canonicalId };
  }

  const newer = pendingMap?.get(mutation.issue.id);
  if (newer && newer !== mutation) {
    newer.previous = mutation.issue;
    if (canonicalId && newer.issue.displayId !== canonicalId) {
      newer.issue = { ...newer.issue, displayId: canonicalId };
    }
  }
}

export function shouldEvictAcceptedPendingEdit(
  edit: PendingIssueEdit,
  context: {
    deletedIds: ReadonlySet<string>;
    projected?: BimIssueModel;
    snapshotRevision?: number;
    watermarkPackageId?: string | null;
  },
): boolean {
  if (context.deletedIds.has(edit.issue.id.toLowerCase())) return true;
  if (!edit.accepted || !context.projected) return false;

  if (
    edit.acceptedPackageId &&
    context.watermarkPackageId &&
    edit.acceptedPackageId === context.watermarkPackageId
  ) {
    return true;
  }

  if (!edit.previous && (edit.issue.timeline ?? []).length === 0) {
    return true;
  }

  const prevIds = new Set(
    (edit.previous?.timeline ?? []).map((entry) => (entry.id ?? "").trim().toLowerCase()).filter(Boolean),
  );
  const addedIds = (edit.issue.timeline ?? [])
    .map((entry) => (entry.id ?? "").trim().toLowerCase())
    .filter((id) => Boolean(id) && !prevIds.has(id));

  if (addedIds.length > 0) {
    const projectedTimelineIds = new Set(
      (context.projected.timeline ?? []).map((entry) => (entry.id ?? "").trim().toLowerCase()).filter(Boolean),
    );
    if (addedIds.every((id) => projectedTimelineIds.has(id))) {
      return true;
    }
  } else if (
    typeof edit.acceptedBaseRevision === "number" &&
    typeof context.snapshotRevision === "number" &&
    context.snapshotRevision > edit.acceptedBaseRevision
  ) {
    return true;
  }

  return Date.parse(context.projected.updatedAtUtc) >= Date.parse(edit.issue.updatedAtUtc);
}

// Keep unsent and in-flight edits visible even if another client has a newer timestamp.
export function overlayPendingIssueEdits(
  issues: BimIssueModel[],
  pending: ReadonlyMap<string, PendingIssueEdit>,
  deletedIssueIds: ReadonlySet<string>,
): BimIssueModel[] {
  const rows = new Map(issues.map((issue) => [issue.id, issue]));
  for (const [id, edit] of pending) {
    if (deletedIssueIds.has(id.toLowerCase())) {
      rows.delete(id);
    } else if (rows.has(id) || !edit.previous) {
      rows.set(id, edit.issue);
    }
  }
  return [...rows.values()];
}

const QUEUED_METADATA_KEYS = [
  "title",
  "description",
  "status",
  "priority",
  "discipline",
  "assignee",
  "watchers",
  "dueDate",
  "startDate",
  "level",
  "location",
  "rootCause",
  "issueType",
  "issueSubtype",
  "isPublished",
  "closedBy",
  "closedAtUtc",
  "customFieldValues",
] as const satisfies readonly (keyof BimIssueModel)[];

function sameQueuedMetadataValue(a: unknown, b: unknown): boolean {
  if (Object.is(a, b)) return true;
  if (Array.isArray(a) && Array.isArray(b)) {
    return a.length === b.length && a.every((v, i) => v === b[i]);
  }
  if (a && b && typeof a === "object" && typeof b === "object" && !Array.isArray(a) && !Array.isArray(b)) {
    const recA = a as Record<string, unknown>;
    const recB = b as Record<string, unknown>;
    const keysA = Object.keys(recA);
    const keysB = Object.keys(recB);
    return keysA.length === keysB.length && keysA.every((k) => Object.prototype.hasOwnProperty.call(recB, k) && recA[k] === recB[k]);
  }
  return false;
}

export function mergeQueuedIssueMetadata(issue: BimIssueModel, queued: BimIssueModel): BimIssueModel {
  const timelineIds = new Set(
    (issue.timeline ?? []).map((entry) => (entry.id ?? "").trim().toLowerCase()).filter(Boolean),
  );
  const missing = (queued.timeline ?? []).filter((entry) => {
    const norm = (entry.id ?? "").trim().toLowerCase();
    return norm ? !timelineIds.has(norm) : !issue.timeline.some((existing) => existing.id === entry.id);
  });

  let metadataDiffers = false;
  for (const key of QUEUED_METADATA_KEYS) {
    if (!Object.prototype.hasOwnProperty.call(queued, key)) continue;
    if (!Object.prototype.hasOwnProperty.call(issue, key) || !sameQueuedMetadataValue(issue[key], queued[key])) {
      metadataDiffers = true;
      break;
    }
  }

  if (!missing.length && !metadataDiffers) {
    return issue;
  }

  const patch: Partial<BimIssueModel> = {};
  for (const key of QUEUED_METADATA_KEYS) {
    if (Object.prototype.hasOwnProperty.call(queued, key)) {
      Object.assign(patch, { [key]: queued[key] });
    }
  }
  if (queued.updatedAtUtc && (!issue.updatedAtUtc || Date.parse(queued.updatedAtUtc) > Date.parse(issue.updatedAtUtc))) {
    patch.updatedAtUtc = queued.updatedAtUtc;
    if (Object.prototype.hasOwnProperty.call(queued, "updatedBy")) {
      patch.updatedBy = queued.updatedBy;
    }
  }

  return {
    ...issue,
    ...patch,
    timeline: [...issue.timeline, ...missing].sort((a, b) => b.occurredAtUtc.localeCompare(a.occurredAtUtc)),
  };
}
