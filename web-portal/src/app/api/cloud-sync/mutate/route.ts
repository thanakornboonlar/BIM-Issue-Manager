import { NextRequest, NextResponse } from "next/server";
import {
  MAX_DIRECT_MUTATIONS_PER_BATCH,
  type CloudDirectMutateRequest,
} from "@/lib/cloud-direct-mutate";
import {
  commitDirectBuildingIssueSnapshotMutation,
  DIRECT_MEDIA_PACKAGE_ID,
} from "@/lib/cloud-direct-store";
import { isIssueWorkspaceId } from "@/lib/cloud-issues-store";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import {
  buildContentAddressedMediaR2Key,
  isR2Configured,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";
import { authenticateWebRequest, extractBearerToken } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

const MAX_MUTATE_BODY_BYTES = 16 * 1024 * 1024;

export async function POST(req: NextRequest) {
  const fail = (error: string, status: number, extra?: { violatedIssueIds?: string[] }) =>
    NextResponse.json({ ok: false, error, ...(extra ?? {}) }, { status });

  try {
    const rawBody = await req.text();
    if (Buffer.byteLength(rawBody, "utf8") > MAX_MUTATE_BODY_BYTES) {
      return fail("Cloud-Direct mutation payload exceeds 16 MB limit.", 413);
    }

    const body = JSON.parse(rawBody) as CloudDirectMutateRequest;
    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    if (!isIssueWorkspaceId(projectId) || !isIssueWorkspaceId(buildingId)) {
      return fail("Valid projectId and buildingId are required.", 400);
    }

    const mutations = Array.isArray(body.mutations) ? body.mutations : [];
    const deleteIssueIds = Array.isArray(body.deleteIssueIds) ? body.deleteIssueIds : [];
    if (mutations.length > MAX_DIRECT_MUTATIONS_PER_BATCH) {
      return fail(`Maximum ${MAX_DIRECT_MUTATIONS_PER_BATCH} mutations allowed per request.`, 400);
    }
    if (mutations.length === 0 && deleteIssueIds.length === 0 && !body.customFields?.length) {
      return fail("No mutations or deletions were supplied.", 400);
    }

    const client = (body.sourceClient || "").toLowerCase();
    const hasDesktopToken = Boolean((req.headers.get("x-bim-desktop-token") || "").trim());
    const isDesktop = hasDesktopToken || client === "navisworks" || client === "revit";
    let isAdmin = false;
    let actor: { displayName?: string | null; email?: string | null };

    if (isDesktop) {
      const authz = await authorizeDesktopCloudSync(req, {
        projectId,
        buildingId,
        minRole: "writer",
        rawPairingToken: extractBearerToken(req),
      });
      if (!authz.ok) return fail(authz.error, authz.status);
      isAdmin = authz.effectiveRole === "SuperAdmin" || authz.effectiveRole === "TeamAdmin";
      actor = { displayName: authz.verifiedActor || authz.user.displayName, email: authz.user.email };
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "writer" });
      if (!auth.ok) return fail(auth.error, auth.status);
      isAdmin = Boolean(auth.user.isSuperAdmin || auth.user.projectRole === "TeamAdmin");
      actor = { displayName: auth.user.displayName, email: auth.user.email };
    }

    // Verify R2 receipts for any newly attached direct media entries before committing.
    const r2Ready = isR2Configured();
    if (r2Ready) {
      for (const patch of mutations) {
        const receipts = patch?.mediaReceipts ?? {};
        const checkMedia = async (
          item: { id: string; contentSha256?: string; r2Key?: string; archivePackageId?: string; archivePath?: string },
          fileName: string
        ) => {
          if (item.archivePackageId !== DIRECT_MEDIA_PACKAGE_ID) return;
          const ext = /\.([a-z0-9]{1,10})$/i.exec(item.archivePath || "")?.[1] ?? "";
          const sha = (item.contentSha256 || "").trim().toLowerCase();
          if (!sha || !ext) {
            throw new Error(`Direct media '${item.id}' is missing contentSha256 or archivePath extension.`);
          }
          const expectedKey = buildContentAddressedMediaR2Key(projectId, sha, ext);
          if (item.r2Key && item.r2Key !== expectedKey) {
            throw new Error(`Direct media '${item.id}' has an invalid r2Key.`);
          }
          const receipt = receipts[item.id] ?? receipts[item.id.toLowerCase()] ?? "";
          if (
            !verifyUploadReceipt(receipt, {
              scope: "issue_media",
              projectId,
              buildingId,
              storageKey: expectedKey,
              fileName,
              packageId: item.id,
            })
          ) {
            throw new Error(`Invalid or expired media upload receipt for '${item.id}'.`);
          }
          const exists = await verifyR2ObjectExists(expectedKey);
          if (!exists.ok) {
            throw new Error(`Uploaded media '${item.id}' was not found in R2 storage.`);
          }
        };

        for (const img of patch.upsertImages ?? []) {
          await checkMedia(img, "");
        }
        for (const att of patch.upsertAttachments ?? []) {
          await checkMedia(att, att.fileName || "");
        }
      }
    }

    const res = await commitDirectBuildingIssueSnapshotMutation({
      scope: { projectId, buildingId },
      request: {
        ...body,
        sourceHostApp:
          body.sourceHostApp ||
          (client === "revit"
            ? "Autodesk Revit"
            : client === "navisworks"
              ? "Autodesk Navisworks"
              : "BIMUnifiedWebPortal"),
      },
      actor,
      isAdmin,
    });

    if (!res.ok) {
      return fail(res.error, res.status, res.violatedIssueIds ? { violatedIssueIds: res.violatedIssueIds } : undefined);
    }

    return NextResponse.json(res);
  } catch (err) {
    return fail(
      err instanceof Error ? err.message : "Failed to apply Cloud-Direct mutations.",
      400
    );
  }
}
