import { NextRequest, NextResponse } from "next/server";
import { pushCloudSyncPackage } from "@/lib/cloud-sync-store";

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

    const res = await pushCloudSyncPackage({
      rawToken,
      projectId: body.projectId || "",
      buildingId: body.buildingId || "",
      sourceClient: "navisworks",
      sourceHostApp: body.sourceHostApp || "Autodesk Navisworks",
      sourceModelName: body.sourceModelName || "",
      actor: body.actor || "BIM Coordinator",
      issueCount: body.issueCount,
      afterCount: body.afterCount,
      summary: body.summary,
      packageId: body.packageId,
      packageBase64: body.packageBase64 || "",
      storageProvider: body.storageProvider,
      storageKey: body.storageKey,
      byteSize: body.byteSize,
    });

    if (!res.ok) {
      return NextResponse.json({ error: res.error }, { status: res.status });
    }
    return NextResponse.json(res);
  } catch (err) {
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to accept Cloud Sync package." },
      { status: 400 }
    );
  }
}
