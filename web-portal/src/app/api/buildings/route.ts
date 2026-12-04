import { NextRequest, NextResponse } from "next/server";
import {
  createCloudBuilding,
  deleteCloudBuilding,
  updateCloudBuilding,
  type BuildingMetadataPatch,
} from "@/lib/cloud-workspace-store";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  let body: {
    projectId?: string;
    buildingCode?: string;
    buildingName?: string;
    floorCodes?: string[];
  };
  try {
    body = (await req.json()) as typeof body;
  } catch {
    return NextResponse.json({ ok: false, error: "Invalid JSON payload." }, { status: 400 });
  }

  const projectId = (body.projectId || "").trim();
  if (!projectId) {
    return NextResponse.json({ ok: false, error: "projectId is required." }, { status: 400 });
  }

  const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const res = await createCloudBuilding(
    projectId,
    {
      buildingCode: body.buildingCode ?? "",
      buildingName: body.buildingName ?? "",
      floorCodes: Array.isArray(body.floorCodes) ? body.floorCodes : [],
    },
    auth.user.displayName || auth.user.email || "Coordinator"
  );

  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to create building." },
      { status: res.status ?? 400 }
    );
  }

  return NextResponse.json(res);
}

export async function PATCH(req: NextRequest) {
  let body: BuildingMetadataPatch & {
    projectId?: string;
    buildingId?: string;
  };
  try {
    body = (await req.json()) as typeof body;
  } catch {
    return NextResponse.json({ ok: false, error: "Invalid JSON payload." }, { status: 400 });
  }

  const projectId = (body.projectId || "").trim();
  const buildingId = (body.buildingId || "").trim();
  if (!projectId || !buildingId) {
    return NextResponse.json(
      { ok: false, error: "projectId and buildingId are required." },
      { status: 400 }
    );
  }

  const isSummaryOnlyPatch =
    Boolean(body.issueSummary) &&
    body.buildingCode === undefined &&
    body.buildingName === undefined &&
    body.setupState === undefined &&
    body.originOffset === undefined &&
    body.ifcGridAxes === undefined &&
    body.ifcStoreys === undefined &&
    body.ifcBoundsMeters === undefined &&
    body.ifcMeshCount === undefined &&
    body.ifcUnitLabel === undefined;

  const auth = await authenticateWebRequest(req, {
    projectId,
    minRole: isSummaryOnlyPatch ? "writer" : "admin",
  });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const res = await updateCloudBuilding(
    projectId,
    buildingId,
    {
      buildingCode: body.buildingCode,
      buildingName: body.buildingName,
      setupState: body.setupState,
      issueSummary: body.issueSummary,
      originOffset: body.originOffset,
      ifcGridAxes: body.ifcGridAxes,
      ifcStoreys: body.ifcStoreys,
      ifcBoundsMeters: body.ifcBoundsMeters,
      ifcMeshCount: body.ifcMeshCount,
      ifcUnitLabel: body.ifcUnitLabel,
    },
    auth.user.displayName || auth.user.email || "Coordinator"
  );

  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to update building." },
      { status: res.status ?? 502 }
    );
  }

  return NextResponse.json(res);
}

export async function DELETE(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  if (!projectId || !buildingId) {
    return NextResponse.json(
      { ok: false, error: "projectId and buildingId are required." },
      { status: 400 }
    );
  }

  const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const res = await deleteCloudBuilding(projectId, buildingId);
  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to delete building." },
      { status: res.status ?? 502 }
    );
  }

  return NextResponse.json(res);
}
