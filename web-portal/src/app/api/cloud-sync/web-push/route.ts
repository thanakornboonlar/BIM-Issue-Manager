import { after, NextRequest, NextResponse } from "next/server";
import { CloudStoreError, pushCloudSyncPackage } from "@/lib/cloud-sync-store";
import { getCanonicalDisplayIds, projectPackageIntoBuildingSnapshot } from "@/lib/cloud-issues-store";
import type { BuildingIssueSummary } from "@/lib/types";
import {
  isR2Configured,
  isValidBimsyncR2Key,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";
import { authenticateWebRequest } from "@/lib/server-auth";
import { enforceSyncPushRbac } from "@/lib/cloud-sync-push-guard";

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
    let verifiedByteSize = body.byteSize;

    if (storageProvider === "r2") {
      if (!isValidBimsyncR2Key(cleanKey, projectId, buildingId)) {
        return NextResponse.json(
          { ok: false, error: "Invalid R2 storageKey for this project/building." },
          { status: 403 }
        );
      }
      if (
        !verifyUploadReceipt(body.uploadReceipt || "", {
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
        if (typeof objCheck.contentLength === "number" && objCheck.contentLength > 0) {
          verifiedByteSize = objCheck.contentLength;
        }
      }
    }

    // R7: per-issue RBAC on the package content before it is accepted.
    const guard = await enforceSyncPushRbac({
      projectId,
      buildingId,
      isAdmin: auth.user.isSuperAdmin || auth.user.projectRole === "TeamAdmin",
      actor: { displayName: auth.user.displayName, email: auth.user.email },
      storageProvider,
      packageBase64: body.packageBase64,
      storageKey: cleanKey,
    });
    if (!guard.ok) {
      return NextResponse.json(
        { ok: false, error: guard.error, violatedIssueIds: guard.violatedIssueIds },
        { status: guard.status }
      );
    }
    if (typeof guard.byteSize === "number") verifiedByteSize = guard.byteSize;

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
      storageKey: cleanKey,
      byteSize: verifiedByteSize,
      issueSummary: body.issueSummary,
      isFullSnapshot: typeof body.isDelta === "boolean" ? !body.isDelta : undefined,
    });

    if (!res.ok) {
      return NextResponse.json({ error: res.error }, { status: res.status });
    }
    if (res.mode === "supabase") {
      const warmImages = await projectPackageIntoBuildingSnapshot(
        { projectId, buildingId },
        ((body.isDelta && (body.afterCount ?? 0) > 0) || (body.mediaImageCount ?? 0) > 0) ? res.packageId : undefined,
      );
      if (warmImages) after(async () => {
        try {
          await warmImages();
        } catch { /* The media endpoint can cache these images when they are first read. */ }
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
