import { NextRequest, NextResponse } from "next/server";
import {
  CloudStoreError,
  createPairingToken,
  getPairingTokenById,
  listPairingTokensAndLogs,
  revokePairingToken,
} from "@/lib/cloud-sync-store";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  try {
    const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
    const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
    if (!projectId || !buildingId) {
      return NextResponse.json({ error: "projectId and buildingId are required." }, { status: 400 });
    }

    const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
    if (!auth.ok) {
      return NextResponse.json({ error: auth.error }, { status: auth.status });
    }

    const result = await listPairingTokensAndLogs(projectId, buildingId);
    return NextResponse.json(result);
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to load Cloud Sync tokens." },
      { status: 500 }
    );
  }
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

    const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
    if (!auth.ok) {
      return NextResponse.json({ error: auth.error }, { status: auth.status });
    }

    const created = await createPairingToken({
      projectId,
      buildingId,
      label: body.label,
      createdBy: auth.user.displayName || auth.user.email || "Coordinator",
      originUrl: body.originUrl || req.nextUrl.origin,
    });
    return NextResponse.json(created, { status: 201 });
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to create pairing token." },
      { status: 400 }
    );
  }
}

export async function DELETE(req: NextRequest) {
  try {
    const tokenId = (req.nextUrl.searchParams.get("tokenId") || "").trim();
    if (!tokenId) {
      return NextResponse.json({ error: "tokenId is required." }, { status: 400 });
    }

    // Look up owning project before checking admin permission (first authenticate baseline user)
    const caller = await authenticateWebRequest(req);
    if (!caller.ok) {
      return NextResponse.json({ error: caller.error }, { status: caller.status });
    }

    const existing = await getPairingTokenById(tokenId);
    if (!existing) {
      return NextResponse.json({ error: "Pairing token not found." }, { status: 404 });
    }

    const auth = await authenticateWebRequest(req, {
      projectId: existing.projectId,
      minRole: "admin",
    });
    if (!auth.ok) {
      return NextResponse.json({ error: auth.error }, { status: auth.status });
    }

    const res = await revokePairingToken(tokenId);
    return NextResponse.json(res);
  } catch (err) {
    if (err instanceof CloudStoreError) {
      return NextResponse.json({ error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to revoke pairing token." },
      { status: 400 }
    );
  }
}
