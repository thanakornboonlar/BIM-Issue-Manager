import { NextRequest, NextResponse } from "next/server";
import { verifyPairingToken } from "@/lib/cloud-sync-store";

export const dynamic = "force-dynamic";

function extractBearerToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function GET(req: NextRequest) {
  const rawToken = extractBearerToken(req);
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim() || undefined;
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim() || undefined;

  const verified = await verifyPairingToken(rawToken, projectId, buildingId);
  if (!verified) {
    return NextResponse.json(
      { ok: false, error: "Invalid or revoked pairing token." },
      { status: 401 }
    );
  }

  return NextResponse.json({
    ok: true,
    mode: verified.mode,
    projectId: verified.token.projectId,
    buildingId: verified.token.buildingId,
    label: verified.token.label,
    serverTimeUtc: new Date().toISOString(),
  });
}
