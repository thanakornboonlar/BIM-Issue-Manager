import { NextRequest, NextResponse } from "next/server";
import {
  deactivateCloudBuildingModel,
  listCloudBuildingModels,
  upsertCloudBuildingModel,
} from "@/lib/cloud-models-store";
import {
  buildModelR2Key,
  createR2PresignedUrl,
  isR2Configured,
} from "@/lib/r2-storage";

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
  const result = await listCloudBuildingModels(projectId, buildingId);
  return NextResponse.json({
    ok: true,
    r2Configured: isR2Configured(),
    ...result,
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
      fileHash?: string;
      sizeBytes?: number;
      versionTag?: string;
      uploadedBy?: string;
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
      return NextResponse.json({
        ok: true,
        r2Configured: true,
        storageKey,
        uploadUrl,
        expiresInSeconds,
      });
    }

    if (!body.storageKey?.trim()) {
      return NextResponse.json(
        { ok: false, error: "storageKey is required when committing cloud model." },
        { status: 400 }
      );
    }

    const saved = await upsertCloudBuildingModel({
      id: body.id,
      projectId,
      buildingId,
      fileName,
      discipline: body.discipline,
      sourceKind: body.sourceKind,
      storageKey: body.storageKey,
      fileHash: body.fileHash,
      sizeBytes: body.sizeBytes,
      versionTag: body.versionTag,
      uploadedBy: body.uploadedBy,
    });

    if (!saved.ok) {
      return NextResponse.json({ ok: false, error: saved.error }, { status: 400 });
    }

    return NextResponse.json(saved);
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to process cloud model." },
      { status: 400 }
    );
  }
}

export async function DELETE(req: NextRequest) {
  const id = (req.nextUrl.searchParams.get("id") || "").trim();
  if (!id) {
    return NextResponse.json({ ok: false, error: "Missing model id." }, { status: 400 });
  }
  const res = await deactivateCloudBuildingModel(id);
  return NextResponse.json(res, { status: res.ok ? 200 : 404 });
}
