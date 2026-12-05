import { NextRequest, NextResponse } from "next/server";
import { isIssueWorkspaceId } from "@/lib/cloud-issues-store";
import { compactBuildingSyncPackages } from "@/lib/cloud-sync-compaction";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";
export const maxDuration = 60;

export async function POST(req: NextRequest) {
  const fail = (error: string, status: number) => NextResponse.json({ ok: false, error }, { status });
  const body = await req.json().catch(() => null);
  if (!body || typeof body.projectId !== "string" || typeof body.buildingId !== "string") {
    return fail("Valid projectId and buildingId are required.", 400);
  }
  const projectId = body.projectId.trim();
  const buildingId = body.buildingId.trim();
  const { dryRun, retentionDays, minKeepPackages } = body;
  const validPositive = (value: unknown) => value === undefined || (typeof value === "number" && Number.isSafeInteger(value) && value > 0);
  if (!isIssueWorkspaceId(projectId) || !isIssueWorkspaceId(buildingId) ||
      (dryRun !== undefined && typeof dryRun !== "boolean") || !validPositive(retentionDays) || !validPositive(minKeepPackages)) {
    return fail("Invalid project, building, or compaction settings.", 400);
  }
  const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
  if (!auth.ok) return fail(auth.error, auth.status);
  const svc = createServiceSupabase();
  if (!svc) return fail("Cloud Sync compaction is unavailable.", 503);
  try {
    const result = await compactBuildingSyncPackages(svc, { projectId, buildingId }, { dryRun, retentionDays, minKeepPackages });
    return NextResponse.json({ ok: true, ...result });
  } catch {
    return fail("Unable to compact Cloud Sync packages. Please retry.", 503);
  }
}
