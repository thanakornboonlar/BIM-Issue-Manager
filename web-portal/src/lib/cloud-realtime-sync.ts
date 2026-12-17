import type { SupabaseClient } from "@supabase/supabase-js";

type Revision = number | string | null | undefined;
let subscriptionSequence = 0;

function safeRevision(value: Revision): number | null {
  const revision = typeof value === "string" && /^\d+$/.test(value) ? Number(value) : value;
  return typeof revision === "number" && Number.isSafeInteger(revision) && revision > 0 ? revision : null;
}

export function shouldRefreshOnRealtimeSnapshotEvent(params: {
  eventProjectId?: string;
  eventBuildingId?: string;
  eventRevision: Revision;
  activeProjectId: string;
  activeBuildingId: string;
  currentRevision?: Revision;
}): boolean {
  const revision = safeRevision(params.eventRevision);
  return Boolean(params.activeProjectId && params.activeBuildingId && revision !== null &&
    params.eventProjectId === params.activeProjectId && params.eventBuildingId === params.activeBuildingId &&
    revision > (safeRevision(params.currentRevision) ?? 0));
}

export function subscribeBuildingSnapshotRealtime(params: {
  client: SupabaseClient | null;
  projectId: string;
  buildingId: string;
  isGuest?: boolean;
  debounceMs?: number;
  getCurrentRevision: () => Revision;
  onRefresh: (revision: number) => void | Promise<void>;
}): () => void {
  const { client, projectId, buildingId, getCurrentRevision, onRefresh } = params;
  if (!client || params.isGuest || !projectId || !buildingId) return () => {};
  let disposed = false, pending = 0, dispatched = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  const handle = (event: { new?: Record<string, unknown> }) => {
    const row = event.new;
    const raw = row?.revision;
    if (disposed || (typeof raw !== "string" && typeof raw !== "number")) return;
    if (!shouldRefreshOnRealtimeSnapshotEvent({
      eventProjectId: typeof row?.project_id === "string" ? row.project_id : undefined,
      eventBuildingId: typeof row?.building_id === "string" ? row.building_id : undefined,
      eventRevision: raw, activeProjectId: projectId, activeBuildingId: buildingId,
      currentRevision: Math.max(safeRevision(getCurrentRevision()) ?? 0, pending, dispatched),
    })) return;
    pending = safeRevision(raw)!;
    if (timer !== undefined) clearTimeout(timer);
    timer = setTimeout(() => {
      timer = undefined;
      const revision = pending;
      pending = 0;
      if (disposed || revision <= (safeRevision(getCurrentRevision()) ?? 0)) return;
      dispatched = revision;
      void Promise.resolve().then(() => {
        if (!disposed) return onRefresh(revision);
      }).catch(() => { /* The normal polling loop covers failed realtime refreshes. */ });
    }, params.debounceMs ?? 300);
  };
  const filter = { schema: "public", table: "cloud_building_revision_signals", filter: `project_id=eq.${projectId}` };
  const channel = client.channel(`issue-snapshot:${projectId}:${buildingId}:${++subscriptionSequence}`);
  const cleanup = () => {
    disposed = true;
    if (timer !== undefined) clearTimeout(timer);
    void client.removeChannel(channel).catch(() => {});
  };
  try {
    channel.on("postgres_changes", { ...filter, event: "INSERT" }, handle)
      .on("postgres_changes", { ...filter, event: "UPDATE" }, handle).subscribe();
  } catch {
    cleanup();
    return () => {};
  }
  return cleanup;
}
