import { NextRequest, NextResponse } from "next/server";
import { pushCloudSyncPackage } from "@/lib/cloud-sync-store";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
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
      skipTokenCheck: true,
      projectId: body.projectId || "",
      buildingId: body.buildingId || "",
      sourceClient: "web",
      sourceHostApp: "BIMUnifiedWebPortal",
      sourceModelName: body.sourceModelName || "",
      actor: body.actor || "Web Modeler",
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
      { error: err instanceof Error ? err.message : "Failed to push Web Portal changes." },
      { status: 400 }
    );
  }
}
