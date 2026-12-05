import { NextRequest, NextResponse } from "next/server";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import {
  CloudStoreError,
  pullCloudSyncPackages,
} from "@/lib/cloud-sync-store";
import { authenticateWebRequest } from "@/lib/server-auth";
import { getCanonicalDisplayIds } from "@/lib/cloud-issues-store";

export const dynamic = "force-dynamic";

function extractNavisToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return (req.headers.get("x-bimsync-token") || "").trim();
}

export async function GET(req: NextRequest) {
  try {
    const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
    const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
    const sinceUtc = (req.nextUrl.searchParams.get("since") || "").trim() || undefined;
    const client = (req.nextUrl.searchParams.get("client") || "web").trim().toLowerCase();
    const includeSelfParam = (req.nextUrl.searchParams.get("includeSelf") || "").trim().toLowerCase();
    const includeSelf = includeSelfParam === "1" || includeSelfParam === "true";

    const isDesktopClient = client === "navisworks" || client === "revit";

    if (!projectId || !buildingId) {
      return NextResponse.json({ error: "projectId and buildingId are required." }, { status: 400 });
    }

    if (isDesktopClient) {
      const rawToken = extractNavisToken(req);
      const authz = await authorizeDesktopCloudSync(req, {
        projectId,
        buildingId,
        minRole: "member",
        rawPairingToken: rawToken,
      });
      if (!authz.ok) {
        return NextResponse.json({ error: authz.error }, { status: authz.status });
      }
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
      if (!auth.ok) {
        return NextResponse.json({ error: auth.error }, { status: auth.status });
      }
    }

    const excludeClient = includeSelf
      ? undefined
      : isDesktopClient
        ? (client as "navisworks" | "revit")
        : "web";
    const result = await pullCloudSyncPackages({
      projectId,
      buildingId,
      sinceUtc,
      excludeClient,
    });

    // R2: attach canonical display ids only when new packages arrive (keeps idle polls light).
    if (result.mode === "supabase" && result.packages.length > 0) {
      const canonicalDisplayIds = await getCanonicalDisplayIds({ projectId, buildingId });
      if (canonicalDisplayIds) return NextResponse.json({ ...result, canonicalDisplayIds });
    }
    return NextResponse.json(result);
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to pull Cloud Sync packages." },
      { status: 500 }
    );
  }
}
