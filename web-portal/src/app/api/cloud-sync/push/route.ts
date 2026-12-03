import { NextRequest, NextResponse } from "next/server";
import {
  CloudStoreError,
  pushCloudSyncPackage,
  verifyPairingToken,
} from "@/lib/cloud-sync-store";
import { verifyDesktopToken } from "@/lib/desktop-auth-store";
import {
  isR2Configured,
  isValidBimsyncR2Key,
  verifyR2ObjectExists,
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

    const verifiedToken = await verifyPairingToken(rawToken, projectId, buildingId);
    if (!verifiedToken) {
      return NextResponse.json({ error: "Invalid or revoked Cloud Sync token." }, { status: 401 });
    }

    const storageProvider = body.storageProvider === "r2" ? "r2" : "inline";
    const cleanKey = (body.storageKey || "").trim();
    let verifiedByteSize = body.byteSize;

    if (storageProvider === "r2") {
      if (!isValidBimsyncR2Key(cleanKey, projectId, buildingId)) {
        return NextResponse.json(
          { error: "Invalid R2 storageKey for this project/building." },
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
        if (typeof objCheck.contentLength === "number" && objCheck.contentLength > 0) {
          verifiedByteSize = objCheck.contentLength;
        }
      }
    }

    let verifiedActor: string | undefined;
    const desktopHeader = (req.headers.get("x-bim-desktop-token") || "").trim();
    if (desktopHeader) {
      try {
        const verifiedDesktop = await verifyDesktopToken(desktopHeader);
        if (verifiedDesktop) {
          verifiedActor =
            verifiedDesktop.user.displayName || verifiedDesktop.user.email || undefined;
        }
      } catch {
        // Fallback to pairing token / body actor if desktop identity verify transiently unavailable
      }
    }

    const res = await pushCloudSyncPackage({
      skipTokenCheck: true,
      projectId,
      buildingId,
      sourceClient: "navisworks",
      sourceHostApp: body.sourceHostApp || "Autodesk Navisworks",
      sourceModelName: body.sourceModelName || "",
      actor: verifiedActor || body.actor || verifiedToken.token.label || "BIM Coordinator",
      issueCount: body.issueCount,
      afterCount: body.afterCount,
      summary: body.summary,
      packageId: body.packageId,
      packageBase64: body.packageBase64 || "",
      storageProvider,
      storageKey: cleanKey,
      byteSize: verifiedByteSize,
    });

    if (!res.ok) {
      return NextResponse.json({ error: res.error }, { status: res.status });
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
