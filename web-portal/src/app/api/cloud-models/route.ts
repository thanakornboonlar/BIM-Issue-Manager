import { after, NextRequest, NextResponse } from "next/server";
import {
  deactivateCloudBuildingModel,
  deactivateCloudBuildingModelByFileName,
  getCloudBuildingModelById,
  listCloudBuildingModels,
  upsertCloudBuildingModel,
  updateCloudModelOriginOffset,
} from "@/lib/cloud-models-store";
import {
  buildModelR2Key,
  createR2PresignedUrl,
  deleteR2Object,
  isR2Configured,
  isValidModelR2Key,
  signUploadReceipt,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";
import { parseModelOriginOffset } from "@/lib/coord-3d";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  if (!projectId || !buildingId) {
    return NextResponse.json(
      { ok: false, error: "projectId and buildingId are required." },
      { status: 400 }
    );
  }

  const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const result = await listCloudBuildingModels(projectId, buildingId);
  if (!result.ok) {
    return NextResponse.json(
      { ok: false, error: result.error || "Failed to list cloud models." },
      { status: result.status ?? 502 }
    );
  }

  return NextResponse.json({
    ...result,
    r2Configured: isR2Configured(),
  });
}

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      action?: "presign" | "commit";
      id?: string;
      projectId?: string;
      buildingId?: string;
      fileName?: string;
      discipline?: string;
      sourceKind?: "ifc" | "bimfrag";
      storageKey?: string;
      uploadReceipt?: string;
      fileHash?: string;
      sizeBytes?: number;
      versionTag?: string;
      uploadedBy?: string;
      replaceModelId?: string;
      replaceFileName?: string;
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    const fileName = (body.fileName || "").trim();

    if (!projectId || !buildingId || !fileName) {
      return NextResponse.json(
        { ok: false, error: "projectId, buildingId, and fileName are required." },
        { status: 400 }
      );
    }

    const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    if (body.action === "presign") {
      if (!isR2Configured()) {
        return NextResponse.json(
          { ok: false, r2Configured: false, error: "Cloudflare R2 is not configured." },
          { status: 503 }
        );
      }
      const storageKey = buildModelR2Key(projectId, buildingId, fileName);
      const expiresInSeconds = 1800;
      const uploadUrl = createR2PresignedUrl({
        method: "PUT",
        key: storageKey,
        expiresInSeconds,
      });
      if (!uploadUrl) {
        return NextResponse.json(
          { ok: false, error: "Failed to generate R2 presigned upload URL." },
          { status: 500 }
        );
      }

      const uploadReceipt = signUploadReceipt({
        scope: "model",
        projectId,
        buildingId,
        storageKey,
        fileName,
        userId: auth.user.id,
      });

      return NextResponse.json({
        ok: true,
        r2Configured: true,
        storageKey,
        uploadUrl,
        uploadReceipt,
        expiresInSeconds,
      });
    }

    const expectedKey = buildModelR2Key(projectId, buildingId, fileName);
    const providedKey = (body.storageKey || "").trim();
    if (!providedKey || !isValidModelR2Key(providedKey, projectId, buildingId, fileName)) {
      return NextResponse.json(
        { ok: false, error: "storageKey does not match server-issued project/building/model path." },
        { status: 403 }
      );
    }

    if (
      !verifyUploadReceipt(body.uploadReceipt || "", {
        scope: "model",
        projectId,
        buildingId,
        storageKey: expectedKey,
        fileName,
      })
    ) {
      return NextResponse.json(
        { ok: false, error: "Invalid or expired model upload receipt." },
        { status: 403 }
      );
    }

    let verifiedSizeBytes = body.sizeBytes;
    if (isR2Configured()) {
      const objCheck = await verifyR2ObjectExists(expectedKey);
      if (!objCheck.ok) {
        return NextResponse.json(
          { ok: false, error: objCheck.error || "Uploaded model file was not found in Cloudflare R2." },
          { status: 400 }
        );
      }
      if (typeof objCheck.contentLength === "number" && objCheck.contentLength > 0) {
        verifiedSizeBytes = objCheck.contentLength;
      }
    }

    let oldStorageKeyToDelete = "";
    if (body.replaceModelId || body.replaceFileName) {
      const existingList = await listCloudBuildingModels(projectId, buildingId);
      if (existingList.ok) {
        const repId = (body.replaceModelId || "").trim();
        const repFile = (body.replaceFileName || "").trim().toLowerCase();
        const oldTarget = existingList.models.find(
          (m) =>
            (repId && m.id === repId) ||
            (repFile && m.fileName.toLowerCase() === repFile)
        );
        if (oldTarget?.storageKey && oldTarget.storageKey !== expectedKey) {
          oldStorageKeyToDelete = oldTarget.storageKey;
        }
      }
    }

    const saved = await upsertCloudBuildingModel({
      id: body.id,
      projectId,
      buildingId,
      fileName,
      discipline: body.discipline,
      sourceKind: body.sourceKind,
      storageKey: expectedKey,
      fileHash: body.fileHash,
      sizeBytes: verifiedSizeBytes,
      versionTag: body.versionTag,
      uploadedBy: auth.user.displayName || auth.user.email || "Coordinator",
      replaceModelId: body.replaceModelId,
      replaceFileName: body.replaceFileName,
    });

    if (saved.ok && oldStorageKeyToDelete && isR2Configured()) {
      const staleKey = oldStorageKeyToDelete;
      after(async () => {
        try {
          await deleteR2Object(staleKey);
        } catch {
          // Best-effort cleanup of replaced IFC model in R2
        }
      });
    }

    if (!saved.ok) {
      return NextResponse.json(
        { ok: false, error: saved.error },
        { status: saved.status ?? 400 }
      );
    }

    return NextResponse.json(saved);
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to process cloud model." },
      { status: 400 }
    );
  }
}

export async function PATCH(req: NextRequest) {
  const body = await req.json().catch(() => null);
  const projectId = typeof body?.projectId === "string" ? body.projectId.trim() : "";
  const buildingId = typeof body?.buildingId === "string" ? body.buildingId.trim() : "";
  const modelId = typeof body?.modelId === "string" ? body.modelId.trim() : "";
  const offset = body?.originOffset === null ? null : parseModelOriginOffset(body?.originOffset);
  if (!projectId || !buildingId || !modelId || offset === undefined) {
    return NextResponse.json({ ok: false, error: "Invalid model or origin offset." }, { status: 400 });
  }
  const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
  if (!auth.ok) return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });

  const result = await updateCloudModelOriginOffset(projectId, buildingId, modelId, offset);
  return NextResponse.json(result, { status: result.status ?? 200 });
}

export async function DELETE(req: NextRequest) {
  const id = (req.nextUrl.searchParams.get("id") || "").trim();
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  const fileName = (req.nextUrl.searchParams.get("fileName") || "").trim();

  if (!id && !(projectId && buildingId && fileName)) {
    return NextResponse.json(
      { ok: false, error: "Missing model id or (projectId, buildingId, fileName)." },
      { status: 400 }
    );
  }

  if (!id && projectId && buildingId && fileName) {
    const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }
    let storageKeyToDelete = "";
    const existing = await listCloudBuildingModels(projectId, buildingId);
    if (existing.ok) {
      const match = existing.models.find(
        (m) => m.fileName.toLowerCase() === fileName.toLowerCase()
      );
      if (match?.storageKey) storageKeyToDelete = match.storageKey;
    }
    const res = await deactivateCloudBuildingModelByFileName(projectId, buildingId, fileName);
    if (res.ok && storageKeyToDelete && isR2Configured()) {
      await deleteR2Object(storageKeyToDelete);
    }
    return NextResponse.json(res, { status: res.ok ? 200 : (res.status ?? 404) });
  }

  const caller = await authenticateWebRequest(req);
  if (!caller.ok) {
    return NextResponse.json({ ok: false, error: caller.error }, { status: caller.status });
  }

  const lookup = await getCloudBuildingModelById(id);
  if (!lookup.ok) {
    return NextResponse.json(
      { ok: false, error: lookup.error || "Failed to look up cloud model." },
      { status: lookup.status ?? 502 }
    );
  }
  if (!lookup.model) {
    return NextResponse.json({ ok: false, error: "Cloud model not found." }, { status: 404 });
  }

  const auth = await authenticateWebRequest(req, {
    projectId: lookup.model.projectId,
    minRole: "admin",
  });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const res = await deactivateCloudBuildingModel(id);
  if (res.ok && lookup.model.storageKey && isR2Configured()) {
    await deleteR2Object(lookup.model.storageKey);
  }
  return NextResponse.json(res, { status: res.ok ? 200 : (res.status ?? 404) });
}
