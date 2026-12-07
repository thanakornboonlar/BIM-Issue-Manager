import { randomUUID } from "node:crypto";
import { buildBimsyncR2Key, deleteR2Object, isValidBimsyncStagingR2Key, isValidDirectBimsyncUploadKey, putR2ObjectBytes, verifyUploadReceipt } from "./r2-storage";

type UploadScope = { projectId: string; buildingId: string; packageId?: string; userId?: string; storageKey: string };

export function verifyStagedBimsyncUpload(receipt: string, scope: UploadScope): boolean {
  return Boolean(scope.userId && scope.packageId) &&
    isValidBimsyncStagingR2Key(scope.storageKey, scope.projectId, scope.buildingId) &&
    verifyUploadReceipt(receipt, { ...scope, scope: "bimsync_staging" });
}

export async function promoteStagedBimsyncUpload(scope: UploadScope, bytes: Uint8Array): Promise<string | null> {
  const key = buildBimsyncR2Key(scope.projectId, scope.buildingId, "archive-" + randomUUID());
  // Promote the exact bytes that passed RBAC and validation, independent of any later staging PUT.
  return await putR2ObjectBytes(key, bytes, "application/octet-stream") ? key : null;
}

export async function discardRejectedStagedUpload(scope: Pick<UploadScope, "projectId" | "buildingId" | "storageKey">): Promise<void> {
  if (
    isValidBimsyncStagingR2Key(scope.storageKey, scope.projectId, scope.buildingId) ||
    isValidDirectBimsyncUploadKey(scope.storageKey, scope.projectId, scope.buildingId)
  ) {
    await deleteR2Object(scope.storageKey);
  }
}
