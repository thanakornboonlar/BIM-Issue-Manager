import { after, NextRequest, NextResponse } from "next/server";
import { MAX_BIMSYNC_ARCHIVE_BYTES } from "@/lib/bimsync-parser";
import { CloudStoreError, pushCloudSyncPackage } from "@/lib/cloud-sync-store";
import { getCanonicalDisplayIds, projectPackageIntoBuildingSnapshot } from "@/lib/cloud-issues-store";
import type { BuildingIssueSummary } from "@/lib/types";
import {
  isR2Configured,
  isValidDirectBimsyncUploadKey,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";
import { authenticateWebRequest } from "@/lib/server-auth";
import { enforceSyncPushRbac } from "@/lib/cloud-sync-push-guard";
import { discardRejectedStagedUpload, promoteStagedBimsyncUpload, verifyStagedBimsyncUpload } from "@/lib/cloud-sync-staging";
import { deleteR2Object, isValidBimsyncStagingR2Key } from "@/lib/r2-storage";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      sourceModelName?: string;
      actor?: string;
      issueCount?: number;
      afterCount?: number;
      mediaImageCount?: number;
      summary?: string;
      packageId?: string;
      packageBase64?: string;
      storageProvider?: "r2" | "inline";
      storageKey?: string;
      uploadReceipt?: string;
      byteSize?: number;
      issueSummary?: BuildingIssueSummary;
      isDelta?: boolean;
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    if (!projectId || !buildingId) {
      return NextResponse.json(
        { ok: false, error: "projectId and buildingId are required." },
        { status: 400 }
      );
    }

    const auth = await authenticateWebRequest(req, { projectId, minRole: "writer" });
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    const storageProvider = body.storageProvider === "r2" ? "r2" : "inline";
    const cleanKey = (body.storageKey || "").trim();
    const upload = { projectId, buildingId, storageKey: cleanKey, packageId: body.packageId, userId: auth.user.id };
    const stagedUpload = storageProvider === "r2" && isValidBimsyncStagingR2Key(cleanKey, projectId, buildingId);
    let verifiedByteSize = body.byteSize;

    if (storageProvider === "inline" && body.packageBase64) {
      const estimatedBytes = Math.floor((body.packageBase64.length * 3) / 4);
      if (estimatedBytes > MAX_BIMSYNC_ARCHIVE_BYTES) {
        return NextResponse.json(
          { ok: false, error: "Cloud Sync package exceeds the 64 MB maximum archive size." },
          { status: 413 }
        );
      }
    }

    if (storageProvider === "r2") {
      if (!stagedUpload && !isValidDirectBimsyncUploadKey(cleanKey, projectId, buildingId)) {
        return NextResponse.json(
          { ok: false, error: "Invalid R2 storageKey for this project/building." },
          { status: 403 }
        );
      }
      if (
        stagedUpload ? !verifyStagedBimsyncUpload(body.uploadReceipt || "", upload) : !verifyUploadReceipt(body.uploadReceipt || "", {
          scope: "bimsync",
          projectId,
          buildingId,
          storageKey: cleanKey,
          packageId: body.packageId,
        })
      ) {
        return NextResponse.json(
          { ok: false, error: "Invalid or expired R2 upload receipt." },
          { status: 403 }
        );
      }
      if (isR2Configured()) {
        const objCheck = await verifyR2ObjectExists(cleanKey);
        if (!objCheck.ok) {
          return NextResponse.json(
            { ok: false, error: objCheck.error || "Uploaded .bimsync object not found in R2." },
            { status: 400 }
          );
        }
        if (typeof objCheck.contentLength === "number" && objCheck.contentLength > MAX_BIMSYNC_ARCHIVE_BYTES) {
          await discardRejectedStagedUpload(upload);
          return NextResponse.json(
            { ok: false, error: "Cloud Sync package exceeds the 64 MB maximum archive size." },
            { status: 413 }
          );
        }
        if (typeof objCheck.contentLength === "number" && objCheck.contentLength > 0) {
          verifiedByteSize = objCheck.contentLength;
        }
      }
    }

    // R7: per-issue RBAC & archive promotion for every R2 package before acceptance.
    const guard = await enforceSyncPushRbac({
      projectId,
      buildingId,
      isAdmin: auth.user.isSuperAdmin || auth.user.projectRole === "TeamAdmin",
      actor: { displayName: auth.user.displayName, email: auth.user.email },
      storageProvider,
      packageBase64: body.packageBase64,
      storageKey: cleanKey,
      stagedUpload: storageProvider === "r2",
    });
    if (!guard.ok) {
      if (storageProvider === "r2" && (guard.status === 400 || guard.status === 403 || guard.status === 413)) {
        await discardRejectedStagedUpload(upload);
      }
      return NextResponse.json(
        { ok: false, error: guard.error, violatedIssueIds: guard.violatedIssueIds },
        { status: guard.status }
      );
    }
    if (typeof guard.byteSize === "number") verifiedByteSize = guard.byteSize;
    const isR2Push = storageProvider === "r2";
    const archiveKey = isR2Push && guard.storageBytes ? await promoteStagedBimsyncUpload(upload, guard.storageBytes) : cleanKey;
    if (isR2Push && (!guard.storageBytes || !archiveKey)) {
      return NextResponse.json({ error: "Could not promote the validated R2 package. Please retry." }, { status: 502 });
    }

    const res = await pushCloudSyncPackage({
      skipTokenCheck: true,
      projectId,
      buildingId,
      sourceClient: "web",
      sourceHostApp: "BIMUnifiedWebPortal",
      sourceModelName: body.sourceModelName || "",
      actor: auth.user.displayName || auth.user.email || "Web Modeler",
      issueCount: body.issueCount,
      afterCount: body.afterCount,
      summary: body.summary,
      packageId: body.packageId,
      packageBase64: guard.packageBase64 ?? body.packageBase64 ?? "",
      storageProvider,
      storageKey: archiveKey ?? cleanKey,
      stagedUpload: isR2Push || stagedUpload,
      byteSize: verifiedByteSize,
      issueSummary: body.issueSummary,
      isFullSnapshot: typeof body.isDelta === "boolean" ? !body.isDelta : undefined,
    });

    if (!res.ok) {
      if (isR2Push && archiveKey && [400, 403, 409, 413].includes(res.status)) {
        await Promise.all([discardRejectedStagedUpload(upload), deleteR2Object(archiveKey)]);
      }
      return NextResponse.json({ error: res.error }, { status: res.status });
    }
    if (isR2Push && archiveKey) {
      await discardRejectedStagedUpload(upload);
      if (res.reusedExisting) await deleteR2Object(archiveKey);
    }
    if (res.mode === "supabase") {
      const warmMedia = await projectPackageIntoBuildingSnapshot({ projectId, buildingId }, res.packageId);
      if (warmMedia) after(async () => {
        try {
          await warmMedia();
        } catch { /* Media is loaded on demand. */ }
      });
      // R2: optional canonical display ids so the Web can reconcile optimistic numbers.
      const canonicalDisplayIds = await getCanonicalDisplayIds({ projectId, buildingId });
      if (canonicalDisplayIds) return NextResponse.json({ ...res, canonicalDisplayIds });
    }
    return NextResponse.json(res);
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to push Web Portal changes." },
      { status: 400 }
    );
  }
}
