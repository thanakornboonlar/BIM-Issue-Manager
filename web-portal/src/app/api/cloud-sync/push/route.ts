import { after, NextRequest, NextResponse } from "next/server";
import { MAX_BIMSYNC_ARCHIVE_BYTES } from "@/lib/bimsync-parser";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import { getCanonicalDisplayIds, projectPackageIntoBuildingSnapshot } from "@/lib/cloud-issues-store";
import { enforceSyncPushRbac } from "@/lib/cloud-sync-push-guard";
import { discardRejectedStagedUpload, promoteStagedBimsyncUpload, verifyStagedBimsyncUpload } from "@/lib/cloud-sync-staging";
import {
  CloudStoreError,
  pushCloudSyncPackage,
} from "@/lib/cloud-sync-store";
import {
  isR2Configured,
  isValidDirectBimsyncUploadKey,
  isValidBimsyncStagingR2Key,
  deleteR2Object,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";

export const dynamic = "force-dynamic";

function extractBearerToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function POST(req: NextRequest) {
  try {
    const rawToken = extractBearerToken(req);
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      sourceClient?: "navisworks" | "revit";
      sourceHostApp?: string;
      sourceModelName?: string;
      actor?: string;
      issueCount?: number;
      afterCount?: number;
      summary?: string;
      packageId?: string;
      packageBase64?: string;
      storageProvider?: "r2" | "inline";
      storageKey?: string;
      uploadReceipt?: string;
      byteSize?: number;
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    if (!projectId || !buildingId) {
      return NextResponse.json(
        { error: "projectId and buildingId are required." },
        { status: 400 }
      );
    }

    const authz = await authorizeDesktopCloudSync(req, {
      projectId,
      buildingId,
      minRole: "writer",
      rawPairingToken: rawToken,
    });
    if (!authz.ok) {
      return NextResponse.json({ error: authz.error }, { status: authz.status });
    }

    const storageProvider = body.storageProvider === "r2" ? "r2" : "inline";
    const cleanKey = (body.storageKey || "").trim();
    const upload = { projectId, buildingId, storageKey: cleanKey, packageId: body.packageId, userId: authz.user.id };
    const stagedUpload = storageProvider === "r2" && isValidBimsyncStagingR2Key(cleanKey, projectId, buildingId);
    let verifiedByteSize = body.byteSize;

    if (storageProvider === "inline" && body.packageBase64) {
      const estimatedBytes = Math.floor((body.packageBase64.length * 3) / 4);
      if (estimatedBytes > MAX_BIMSYNC_ARCHIVE_BYTES) {
        return NextResponse.json(
          { error: "Cloud Sync package exceeds the 64 MB maximum archive size." },
          { status: 413 }
        );
      }
    }

    if (storageProvider === "r2") {
      if (!stagedUpload && !isValidDirectBimsyncUploadKey(cleanKey, projectId, buildingId)) {
        return NextResponse.json(
          { error: "Invalid R2 storageKey for this project/building." },
          { status: 403 }
        );
      }
      if (
        stagedUpload
          ? !verifyStagedBimsyncUpload(body.uploadReceipt || "", upload)
          : !verifyUploadReceipt(body.uploadReceipt || "", {
              scope: "bimsync",
              projectId,
              buildingId,
              storageKey: cleanKey,
              packageId: body.packageId,
            })
      ) {
        return NextResponse.json(
          { error: "Invalid or expired R2 upload receipt." },
          { status: 403 }
        );
      }
      if (isR2Configured()) {
        const objCheck = await verifyR2ObjectExists(cleanKey);
        if (!objCheck.ok) {
          return NextResponse.json(
            { error: objCheck.error || "Uploaded .bimsync object not found in R2." },
            { status: 400 }
          );
        }
        if (typeof objCheck.contentLength === "number" && objCheck.contentLength > MAX_BIMSYNC_ARCHIVE_BYTES) {
          await discardRejectedStagedUpload(upload);
          return NextResponse.json(
            { error: "Cloud Sync package exceeds the 64 MB maximum archive size." },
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
      isAdmin: authz.effectiveRole === "SuperAdmin" || authz.effectiveRole === "TeamAdmin",
      actor: { displayName: authz.user.displayName, email: authz.user.email },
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
        { error: guard.error, violatedIssueIds: guard.violatedIssueIds },
        { status: guard.status }
      );
    }
    if (typeof guard.byteSize === "number") verifiedByteSize = guard.byteSize;
    const isR2Push = storageProvider === "r2";
    const archiveKey = isR2Push && guard.storageBytes ? await promoteStagedBimsyncUpload(upload, guard.storageBytes) : cleanKey;
    if (isR2Push && (!guard.storageBytes || !archiveKey)) {
      return NextResponse.json({ error: "Could not promote the validated R2 package. Please retry." }, { status: 502 });
    }

    const sourceClient: "navisworks" | "revit" =
      body.sourceClient === "revit" ||
      (body.sourceClient !== "navisworks" && /revit/i.test(body.sourceHostApp || ""))
        ? "revit"
        : "navisworks";

    const res = await pushCloudSyncPackage({
      skipTokenCheck: true,
      projectId,
      buildingId,
      sourceClient,
      sourceHostApp:
        body.sourceHostApp ||
        (sourceClient === "revit" ? "Autodesk Revit" : "Autodesk Navisworks"),
      sourceModelName: body.sourceModelName || "",
      actor: authz.verifiedActor,
      issueCount: body.issueCount,
      afterCount: body.afterCount,
      summary: body.summary,
      packageId: body.packageId,
      packageBase64: guard.packageBase64 ?? body.packageBase64 ?? "",
      storageProvider,
      storageKey: archiveKey ?? cleanKey,
      stagedUpload: isR2Push || stagedUpload,
      byteSize: verifiedByteSize,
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
      if (warmMedia) after(async () => { try { await warmMedia(); } catch { /* Media is loaded on demand. */ } });
      // R2: optional canonical display ids so Desktop can adopt server renumbers without a re-push.
      const canonicalDisplayIds = await getCanonicalDisplayIds({ projectId, buildingId });
      return NextResponse.json(canonicalDisplayIds ? { ...res, canonicalDisplayIds } : res);
    }
    return NextResponse.json(res);
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to accept Cloud Sync package." },
      { status: 400 }
    );
  }
}
