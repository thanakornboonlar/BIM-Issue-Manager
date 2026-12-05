import type { SupabaseClient } from "@supabase/supabase-js";
import { preparePackageCompaction, type SnapshotPackageRow } from "./cloud-issues-store";
import { deleteR2Objects, isR2Configured, isValidBimsyncR2Key } from "./r2-storage";

export interface CompactionPolicy {
  retentionDays?: number;
  minKeepPackages?: number;
  now?: Date;
}

type Scope = { projectId: string; buildingId: string };
type CompactionCandidate = SnapshotPackageRow & { storage_key: string };

export function planBuildingPackageCompaction(packages: SnapshotPackageRow[], snapshotCursor: number, policy: CompactionPolicy = {}): CompactionCandidate[] {
  const retentionDays = policy.retentionDays ?? 30;
  const minKeepPackages = policy.minKeepPackages ?? 5;
  if (!Number.isSafeInteger(retentionDays) || retentionDays < 1 || !Number.isSafeInteger(minKeepPackages) || minKeepPackages < 1) {
    throw new Error("Retention days and minimum kept packages must be positive integers.");
  }
  const cutoff = (policy.now ?? new Date()).getTime() - retentionDays * 86400000;
  const newestFirst = [...packages].sort((a, b) =>
    Date.parse(b.created_at_utc) - Date.parse(a.created_at_utc) || b.projection_cursor - a.projection_cursor);
  return newestFirst.slice(minKeepPackages).reverse().filter((pkg): pkg is CompactionCandidate =>
    Number.isSafeInteger(pkg.projection_cursor) && pkg.projection_cursor > 0 && pkg.projection_cursor <= snapshotCursor &&
    Date.parse(pkg.created_at_utc) < cutoff && pkg.storage_provider === "r2" && Boolean(pkg.storage_key));
}

interface CompactionWork {
  load(): Promise<{ snapshotCursor: number; packages: SnapshotPackageRow[] }>;
  prepare(pkg: CompactionCandidate): Promise<boolean>;
  deleteObjects(keys: string[]): Promise<{ deletedCount: number; failedKeys: string[] }>;
  removeRow(pkg: CompactionCandidate): Promise<void>;
  storageReady(): boolean;
}

function compactionWork(svc: SupabaseClient, scope: Scope): CompactionWork {
  return {
    async load() {
      const { data: snapshot, error } = await svc.from("cloud_building_issue_snapshots").select("package_cursor")
        .eq("project_id", scope.projectId).eq("building_id", scope.buildingId).maybeSingle();
      if (error) throw new Error("Could not load the compaction snapshot cursor.");
      if (!snapshot?.package_cursor) return { snapshotCursor: 0, packages: [] };
      const packages: SnapshotPackageRow[] = [];
      const pageSize = 250;
      for (let offset = 0; ; offset += pageSize) {
        const { data, error: packagesError } = await svc.from("cloud_sync_packages")
          .select("package_id,projection_cursor,created_at_utc,storage_provider,storage_key")
          .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
          .order("created_at_utc", { ascending: false }).order("projection_cursor", { ascending: false })
          .range(offset, offset + pageSize - 1);
        if (packagesError) throw new Error("Could not list archives for compaction.");
        packages.push(...data);
        if (data.length < pageSize) break;
      }
      return { snapshotCursor: snapshot.package_cursor, packages };
    },
    prepare: (pkg) => preparePackageCompaction(svc, scope, pkg),
    deleteObjects: deleteR2Objects,
    async removeRow(pkg) {
      const { error } = await svc.from("cloud_sync_packages").delete()
        .eq("project_id", scope.projectId).eq("building_id", scope.buildingId)
        .eq("package_id", pkg.package_id).eq("projection_cursor", pkg.projection_cursor)
        .eq("storage_provider", "r2").eq("storage_key", pkg.storage_key);
      if (error) throw new Error("R2 deletion succeeded but its package row could not be removed. Retry to reconcile it.");
    },
    storageReady: isR2Configured,
  };
}

export async function compactBuildingSyncPackages(
  svc: SupabaseClient, scope: Scope, options: CompactionPolicy & { dryRun?: boolean } = {},
  work: CompactionWork = compactionWork(svc, scope),
) {
  const { snapshotCursor, packages } = await work.load();
  const candidates = planBuildingPackageCompaction(packages, snapshotCursor, options);
  const result = {
    dryRun: options.dryRun !== false, snapshotCursor,
    candidates: candidates.map((pkg) => pkg.package_id),
    deleted: [] as string[],
    skipped: [] as { packageId: string; reason: string }[],
  };
  if (result.dryRun) return result;
  for (const pkg of candidates) {
    try {
      if (!work.storageReady() || !isValidBimsyncR2Key(pkg.storage_key, scope.projectId, scope.buildingId) ||
          !await work.prepare(pkg)) {
        result.skipped.push({ packageId: pkg.package_id, reason: "Media or archive safety check failed." });
        continue;
      }
      const removal = await work.deleteObjects([pkg.storage_key]);
      if (removal.deletedCount !== 1 || removal.failedKeys.length) {
        result.skipped.push({ packageId: pkg.package_id, reason: "R2 archive could not be deleted." });
        continue;
      }
      await work.removeRow(pkg);
      result.deleted.push(pkg.package_id);
    } catch (error) {
      result.skipped.push({ packageId: pkg.package_id, reason: error instanceof Error ? error.message : "Compaction failed." });
    }
  }
  return result;
}
