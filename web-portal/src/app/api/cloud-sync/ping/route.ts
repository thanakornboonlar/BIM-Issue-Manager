import { NextRequest, NextResponse } from "next/server";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import { CloudStoreError } from "@/lib/cloud-sync-store";
import { readClientHandshake } from "@/lib/cloud-client-handshake";

export const dynamic = "force-dynamic";

function extractBearerToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function GET(req: NextRequest) {
  try {
    const rawToken = extractBearerToken(req);
    const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim() || undefined;
    const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim() || undefined;

    const authz = await authorizeDesktopCloudSync(req, {
      projectId,
      buildingId,
      minRole: "member",
      rawPairingToken: rawToken,
    });
    if (!authz.ok) {
      return NextResponse.json(
        { ok: false, error: authz.error },
        { status: authz.status }
      );
    }

    return NextResponse.json({
      ok: true,
      ...readClientHandshake(req.headers),
      mode: authz.mode,
      authKind: authz.authKind,
      projectId: authz.projectId,
      buildingId: authz.buildingId,
      projectCode: authz.projectCode,
      projectName: authz.projectName,
      buildingCode: authz.buildingCode,
      buildingName: authz.buildingName,
      coordinateMode: authz.coordinateMode,
      label: authz.label,
      effectiveRole: authz.effectiveRole,
      canWrite: authz.canWrite,
      verifiedUser: authz.user.email,
      supportsCloudDirect: true,
      serverTimeUtc: new Date().toISOString(),
    });
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json(
        { ok: false, error: err.message },
        { status: err.status }
      );
    }
    return NextResponse.json(
      {
        ok: false,
        error: err instanceof Error ? err.message : "Failed to verify Cloud Sync target.",
      },
      { status: 500 }
    );
  }
}
