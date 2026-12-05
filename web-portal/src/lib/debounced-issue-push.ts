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

export function mergeQueuedIssueMetadata(issue: BimIssueModel, queued: BimIssueModel): BimIssueModel {
  const timelineIds = new Set(issue.timeline.map((entry) => entry.id));
  const missing = queued.timeline.filter((entry) => !timelineIds.has(entry.id));
  if (!missing.length && issue.status === queued.status && issue.assignee === queued.assignee &&
      issue.watchers.length === queued.watchers.length && issue.watchers.every((watcher, index) => watcher === queued.watchers[index])) {
    return issue;
  }
  return {
    ...issue,
    status: queued.status,
    assignee: queued.assignee,
    watchers: queued.watchers,
    timeline: [...issue.timeline, ...missing].sort((a, b) => b.occurredAtUtc.localeCompare(a.occurredAtUtc)),
  };
}
