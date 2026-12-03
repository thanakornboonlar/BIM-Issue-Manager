import crypto from "node:crypto";
import { NextRequest, NextResponse } from "next/server";
import { verifyPairingToken } from "@/lib/cloud-sync-store";
import {
  buildBimsyncR2Key,
  createR2PresignedUrl,
  isR2Configured,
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
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      packageId?: string;
      client?: "web" | "navisworks";
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    const client = body.client === "navisworks" ? "navisworks" : "web";

    if (!projectId || !buildingId) {
      return NextResponse.json(
        { ok: false, error: "projectId and buildingId are required." },
        { status: 400 }
      );
    }

    if (client === "navisworks") {
      const rawToken = extractBearerToken(req);
      const verified = await verifyPairingToken(rawToken, projectId, buildingId);
      if (!verified) {
        return NextResponse.json(
          { ok: false, error: "Invalid or revoked Cloud Sync token." },
          { status: 401 }
        );
      }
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

    const storageKey = buildBimsyncR2Key(projectId, buildingId, packageId);
    const expiresInSeconds = 900;
    const uploadUrl = createR2PresignedUrl({
      method: "PUT",
      key: storageKey,
      expiresInSeconds,
    });

    if (!uploadUrl) {
      return NextResponse.json({ ok: true, mode: "inline", packageId });
    }

    return NextResponse.json({
      ok: true,
      mode: "r2",
      packageId,
      storageKey,
      uploadUrl,
      expiresInSeconds,
    });
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to presign R2 upload." },
      { status: 400 }
    );
  }
}
