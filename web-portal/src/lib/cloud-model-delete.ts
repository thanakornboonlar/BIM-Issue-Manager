import type {
  BuildingWorkspace,
  FederatedModelEntry,
} from "./types";

export interface CloudModelDeleteOutcome {
  modelId: string;
  fileName: string;
  ok: boolean;
  status?: number;
  alreadyMissing?: boolean;
  error?: string;
}

export interface CloudModelBatchDeleteResult {
  allSucceeded: boolean;
  deletedIds: Set<string>;
  failed: CloudModelDeleteOutcome[];
  outcomes: CloudModelDeleteOutcome[];
}

export type BuildingIfcMetadataSnapshot = Pick<
  BuildingWorkspace,
  | "federatedModels"
  | "ifcGridAxes"
  | "ifcStoreys"
  | "ifcBoundsMeters"
  | "ifcMeshCount"
  | "ifcUnitLabel"
>;

export type CloudDeleteFetcher = (
  url: string,
  init?: RequestInit,
) => Promise<{
  ok: boolean;
  status: number;
  json: () => Promise<unknown>;
}>;

export interface DeleteCloudModelDeps {
  projectId: string;
  buildingId: string;
  authHeaders?: Record<string, string>;
  fetcher: CloudDeleteFetcher;
}

function parseDeleteError(body: unknown, fallback: string): string {
  if (body && typeof body === "object" && "error" in body) {
    const raw = (body as { error?: unknown }).error;
    if (typeof raw === "string" && raw.trim()) return raw.trim();
  }
  return fallback;
}

/**
 * Deletes a single FederatedModelEntry from `/api/cloud-models` and checks HTTP/JSON status.
 * Treats HTTP 404 as idempotently deleted so stale UI entries can still be cleaned up.
 */
export async function deleteCloudModelEntry(
  entry: Pick<FederatedModelEntry, "id" | "cloudId" | "name" | "r2Key">,
  deps: DeleteCloudModelDeps,
): Promise<CloudModelDeleteOutcome> {
  if (!entry.cloudId && !entry.r2Key) {
    return {
      modelId: entry.id,
      fileName: entry.name,
      ok: true,
    };
  }

  const params = entry.cloudId
    ? new URLSearchParams({ id: entry.cloudId })
    : new URLSearchParams({
        projectId: deps.projectId,
        buildingId: deps.buildingId,
        fileName: entry.name,
      });

  try {
    const res = await deps.fetcher(`/api/cloud-models?${params.toString()}`, {
      method: "DELETE",
      headers: deps.authHeaders,
    });

    if (res.status === 404) {
      return {
        modelId: entry.id,
        fileName: entry.name,
        ok: true,
        status: 404,
        alreadyMissing: true,
      };
    }

    const body = await res.json().catch(() => null);
    if (!res.ok) {
      return {
        modelId: entry.id,
        fileName: entry.name,
        ok: false,
        status: res.status,
        error: parseDeleteError(body, `HTTP ${res.status}`),
      };
    }

    if (
      body &&
      typeof body === "object" &&
      "ok" in body &&
      (body as { ok?: unknown }).ok === false
    ) {
      return {
        modelId: entry.id,
        fileName: entry.name,
        ok: false,
        status: res.status,
        error: parseDeleteError(body, "Cloud model delete rejected."),
      };
    }

    return {
      modelId: entry.id,
      fileName: entry.name,
      ok: true,
      status: res.status,
    };
  } catch (err) {
    return {
      modelId: entry.id,
      fileName: entry.name,
      ok: false,
      error: err instanceof Error && err.message ? err.message : "Network error",
    };
  }
}

/**
 * Deletes a batch of federated models from Cloud Storage and reports per-model outcomes.
 */
export async function deleteCloudModelBatch(
  models: readonly Pick<FederatedModelEntry, "id" | "cloudId" | "name" | "r2Key">[],
  deps: DeleteCloudModelDeps,
): Promise<CloudModelBatchDeleteResult> {
  const outcomes = await Promise.all(
    models.map((entry) => deleteCloudModelEntry(entry, deps)),
  );
  const deletedIds = new Set<string>();
  const failed: CloudModelDeleteOutcome[] = [];
  for (const outcome of outcomes) {
    if (outcome.ok) {
      deletedIds.add(outcome.modelId);
    } else {
      failed.push(outcome);
    }
  }
  return {
    allSucceeded: failed.length === 0,
    deletedIds,
    failed,
    outcomes,
  };
}

/**
 * Applies a batch Cloud model deletion outcome onto a building snapshot without
 * dropping failed models or wiping IFC grid/storey metadata on partial failure.
 */
export function applyBatchModelRemovalResult<T extends BuildingIfcMetadataSnapshot>(
  current: T,
  batchResult: CloudModelBatchDeleteResult,
): T {
  const remainingModels = current.federatedModels.filter(
    (m) => !batchResult.deletedIds.has(m.id),
  );
  const clearIfcMeta = batchResult.allSucceeded && remainingModels.length === 0;
  if (!clearIfcMeta) {
    return {
      ...current,
      federatedModels: remainingModels,
    };
  }
  return {
    ...current,
    federatedModels: remainingModels,
    ifcGridAxes: [],
    ifcStoreys: [],
    ifcBoundsMeters: undefined,
    ifcMeshCount: 0,
    ifcUnitLabel: undefined,
  };
}
