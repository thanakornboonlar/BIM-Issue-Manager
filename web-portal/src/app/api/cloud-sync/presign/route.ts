import crypto from "node:crypto";
import { NextRequest, NextResponse } from "next/server";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import { CloudStoreError } from "@/lib/cloud-sync-store";
import {
  buildBimsyncR2Key,
  buildBimsyncStagingR2Key,
  createR2PresignedUrl,
  isR2Configured,
  isValidDirectBimsyncUploadKey,
  signUploadReceipt,
} from "@/lib/r2-storage";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

function extractNavisToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      packageId?: string;
      client?: "web" | "navisworks" | "revit";
      staged?: boolean;
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    const isDesktopClient = body.client === "navisworks" || body.client === "revit";

    if (!projectId || !buildingId) {
      return NextResponse.json(
        { ok: false, error: "projectId and buildingId are required." },
        { status: 400 }
      );
    }

    let userId: string | undefined;
    if (isDesktopClient) {
      const rawToken = extractNavisToken(req);
      const authz = await authorizeDesktopCloudSync(req, {
        projectId,
        buildingId,
        minRole: "writer",
        rawPairingToken: rawToken,
      });
      if (!authz.ok) {
        return NextResponse.json(
          { ok: false, error: authz.error },
          { status: authz.status }
        );
      }
      userId = authz.user.id;
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "writer" });
      if (!auth.ok) {
        return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
      }
      userId = auth.user.id;
    }

    const packageId = (
      body.packageId || `pkg-${Date.now()}-${crypto.randomBytes(3).toString("hex")}`
    ).trim();

    if (!isR2Configured()) {
      return NextResponse.json({
        ok: true,
        mode: "inline",
        packageId,
      });
    }

    const staged = body.staged !== false && Boolean(userId);
    const storageKey = staged ? buildBimsyncStagingR2Key(projectId, buildingId, crypto.randomUUID()) :
      buildBimsyncR2Key(projectId, buildingId, packageId);
    if (!staged && !isValidDirectBimsyncUploadKey(storageKey, projectId, buildingId)) {
      return NextResponse.json({ ok: false, error: "This package ID is reserved for committed storage." }, { status: 400 });
    }
    const expiresInSeconds = 900;
    const uploadUrl = createR2PresignedUrl({
      method: "PUT",
      key: storageKey,
      expiresInSeconds,
    });

    if (!uploadUrl) {
      return NextResponse.json({ ok: true, mode: "inline", packageId });
    }

    const uploadReceipt = signUploadReceipt({
      scope: staged ? "bimsync_staging" : "bimsync",
      projectId,
      buildingId,
      storageKey,
      packageId,
      userId,
    });

    return NextResponse.json({
      ok: true,
      mode: "r2",
      packageId,
      storageKey,
      uploadUrl,
      uploadReceipt,
      expiresInSeconds,
    });
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to presign R2 upload." },
      { status: 400 }
    );
  }
}
