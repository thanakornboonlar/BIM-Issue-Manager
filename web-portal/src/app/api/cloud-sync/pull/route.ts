import { NextRequest, NextResponse } from "next/server";
import { pullCloudSyncPackages, verifyPairingToken } from "@/lib/cloud-sync-store";

export const dynamic = "force-dynamic";

function extractBearerToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function GET(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  const sinceUtc = (req.nextUrl.searchParams.get("since") || "").trim() || undefined;
  const client = (req.nextUrl.searchParams.get("client") || "web").trim().toLowerCase();

  if (!projectId || !buildingId) {
    return NextResponse.json({ error: "projectId and buildingId are required." }, { status: 400 });
  }

  if (client === "navisworks") {
    const rawToken = extractBearerToken(req);
    const verified = await verifyPairingToken(rawToken, projectId, buildingId);
    if (!verified) {
      return NextResponse.json({ error: "Invalid or revoked pairing token." }, { status: 401 });
    }
  }

  const excludeClient = client === "navisworks" ? "navisworks" : "web";
  const result = await pullCloudSyncPackages({
    projectId,
    buildingId,
    sinceUtc,
    excludeClient,
  });

  return NextResponse.json(result);
}
