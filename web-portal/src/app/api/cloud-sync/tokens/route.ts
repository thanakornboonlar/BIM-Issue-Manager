import { NextRequest, NextResponse } from "next/server";
import {
  createPairingToken,
  listPairingTokensAndLogs,
  revokePairingToken,
} from "@/lib/cloud-sync-store";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  if (!projectId || !buildingId) {
    return NextResponse.json({ error: "projectId and buildingId are required." }, { status: 400 });
  }
  const result = await listPairingTokensAndLogs(projectId, buildingId);
  return NextResponse.json(result);
}

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      label?: string;
      createdBy?: string;
      originUrl?: string;
    };
    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    if (!projectId || !buildingId) {
      return NextResponse.json({ error: "projectId and buildingId are required." }, { status: 400 });
    }
    const created = await createPairingToken({
      projectId,
      buildingId,
      label: body.label,
      createdBy: body.createdBy,
      originUrl: body.originUrl || req.nextUrl.origin,
    });
    return NextResponse.json(created, { status: 201 });
  } catch (err) {
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to create pairing token." },
      { status: 400 }
    );
  }
}

export async function DELETE(req: NextRequest) {
  const tokenId = (req.nextUrl.searchParams.get("tokenId") || "").trim();
  if (!tokenId) {
    return NextResponse.json({ error: "tokenId is required." }, { status: 400 });
  }
  const res = await revokePairingToken(tokenId);
  return NextResponse.json(res);
}
