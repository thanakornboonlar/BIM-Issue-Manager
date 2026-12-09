import { NextRequest, NextResponse } from "next/server";
import { authenticateDesktopSyncRequest } from "@/lib/desktop-auth-store";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";
import {
  loadCloudTeamDirectory,
  loadKnownDepartmentsForUser,
  parseCloudDirectoryPatch,
  updateCloudTeamDirectory,
} from "@/lib/cloud-team-directory";

export const dynamic = "force-dynamic";
const fail = (error: string, status: number) => NextResponse.json({ ok: false, error }, { status });

async function handle(req: NextRequest, write: boolean) {
  const input = write ? await req.json().catch(() => null) : null;
  const rawId = write ? input?.projectId : req.nextUrl.searchParams.get("projectId");
  const projectId = typeof rawId === "string" ? rawId.trim().toLowerCase() : "";
  if (!/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(projectId)) return fail("Valid projectId is required.", 400);
  const options = { projectId, minRole: write ? "admin" as const : "member" as const };
  const desktop = req.headers.has("x-bim-desktop-token");
  try {
    const auth = desktop ? await authenticateDesktopSyncRequest(req, options) : await authenticateWebRequest(req, options);
    if (!auth.ok) return fail(auth.error, auth.status);
    const canEdit = auth.user.isSuperAdmin || ("projectRoles" in auth.user
      ? auth.user.projectRoles.some((item) => item.projectId === projectId && item.role === "TeamAdmin")
      : auth.user.projectRole === "TeamAdmin");
    const svc = createServiceSupabase();
    if (!svc) return fail("Cloud team directory is unavailable.", 503);
    if (write) {
      const patch = parseCloudDirectoryPatch(input);
      if (!patch) return fail("Invalid team directory data.", 400);
      const result = await updateCloudTeamDirectory(svc, projectId, patch);
      if (result === "migration_required") return fail("Deploy migration 015 to enable team directory editing.", 409);
      if (result === "missing") return fail("Project not found.", 404);
    }
    const directory = await loadCloudTeamDirectory(svc, projectId, canEdit);
    if (!directory) return fail("Project not found.", 404);
    if (!desktop && directory.schemaReady && "email" in auth.user && auth.user.email) {
      const knownDepartments = await loadKnownDepartmentsForUser(svc, auth.user.email, Boolean(auth.user.isSuperAdmin));
      if (knownDepartments.length > 0) {
        directory.knownDepartments = knownDepartments;
      }
    }
    return NextResponse.json({ ok: true, ...directory }, { headers: { "Cache-Control": "private, no-store" } });
  } catch {
    return fail("Could not access the cloud team directory.", 503);
  }
}

export const GET = (req: NextRequest) => handle(req, false);
export const PUT = (req: NextRequest) => handle(req, true);
