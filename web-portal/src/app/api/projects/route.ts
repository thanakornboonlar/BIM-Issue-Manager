import { NextRequest, NextResponse } from "next/server";
import {
  createCloudProject,
  deleteCloudProject,
  listCloudWorkspace,
  updateCloudProject,
} from "@/lib/cloud-workspace-store";
import { authenticateWebRequest } from "@/lib/server-auth";
import type { ProjectWorkspace, TeamMemberModel } from "@/lib/types";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const includeMemberProfiles = req.nextUrl.searchParams.get("includeProfiles") === "1";
  const projectId = includeMemberProfiles
    ? req.nextUrl.searchParams.get("projectId")?.trim()
    : undefined;

  const result = await listCloudWorkspace({
    userId: auth.user.id,
    email: auth.user.email,
    isSuperAdmin: auth.user.isSuperAdmin,
    includeMemberProfiles,
    projectId,
  });

  if (!result.ok) {
    return NextResponse.json(
      { ok: false, error: result.error || "Failed to load cloud projects." },
      { status: result.status ?? 502 }
    );
  }

  return NextResponse.json(result);
}

export async function POST(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }
  if (!auth.user.isSuperAdmin) {
    return NextResponse.json(
      { ok: false, error: "Only Global Super Admins may create projects." },
      { status: 403 }
    );
  }

  let body: {
    projectCode?: string;
    projectName?: string;
    client?: string;
    status?: ProjectWorkspace["status"];
  };
  try {
    body = (await req.json()) as typeof body;
  } catch {
    return NextResponse.json({ ok: false, error: "Invalid JSON payload." }, { status: 400 });
  }

  const res = await createCloudProject({
    projectCode: body.projectCode ?? "",
    projectName: body.projectName ?? "",
    client: body.client,
    status: body.status,
    creatorUserId: auth.user.id,
    creatorEmail: auth.user.email,
    creatorDisplayName: auth.user.displayName,
  });

  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to create project." },
      { status: res.status ?? 400 }
    );
  }

  return NextResponse.json(res);
}

export async function PATCH(req: NextRequest) {
  let body: {
    projectId?: string;
    projectCode?: string;
    projectName?: string;
    client?: string;
    status?: ProjectWorkspace["status"];
    teamMembers?: TeamMemberModel[];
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

  const res = await updateCloudProject(
    projectId,
    {
      projectCode: body.projectCode,
      projectName: body.projectName,
      client: body.client,
      status: body.status,
      teamMembers: body.teamMembers,
    },
    auth.user.displayName || auth.user.email || "Coordinator"
  );

  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to update project." },
      { status: res.status ?? 502 }
    );
  }

  return NextResponse.json(res);
}

export async function DELETE(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }
  if (!auth.user.isSuperAdmin) {
    return NextResponse.json(
      { ok: false, error: "Only Global Super Admins may delete projects." },
      { status: 403 }
    );
  }

  const projectId = (req.nextUrl.searchParams.get("id") || "").trim();
  if (!projectId) {
    return NextResponse.json({ ok: false, error: "id is required." }, { status: 400 });
  }

  const res = await deleteCloudProject(projectId);
  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to delete project." },
      { status: res.status ?? 502 }
    );
  }

  return NextResponse.json(res);
}
