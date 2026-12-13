import { NextRequest, NextResponse } from "next/server";
import { computeBuildingIssueSummary } from "@/lib/building-issue-cache";
import { getBuildingIssueSnapshot, isIssueWorkspaceId } from "@/lib/cloud-issues-store";
import { buildUserIdentityTokens, canViewIssueOnWeb } from "@/lib/issue-permissions";
import { authenticateWebRequest, extractBearerToken } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";
const headers = { "Cache-Control": "private, no-store" };

export async function GET(req: NextRequest) {
  const params = req.nextUrl.searchParams;
  const projectId = (params.get("projectId") || "").trim();
  const buildingId = (params.get("buildingId") || "").trim();
  const rebuild = params.get("forceRebuild") === "1";
  const since = params.get("sinceRevision");
  const sinceRevision = since === null ? undefined : Number(since);
  const fail = (error: string, status: number) => NextResponse.json({ ok: false, error }, { status, headers });
  if (!projectId || !buildingId || (since !== null && (!/^\d+$/.test(since) || !Number.isSafeInteger(sinceRevision)))) {
    return fail("Valid projectId, buildingId and optional sinceRevision are required.", 400);
  }
  try {
    const guestToken = (params.get("token") || "").trim();
    const isGuest = Boolean(guestToken && !extractBearerToken(req) && !rebuild);
    let mediaValidUntil: number | undefined;
    let isAdminViewer = false;
    let viewerTokens: string[] = [];
    if (isGuest) {
      if (!isIssueWorkspaceId(projectId) || !isIssueWorkspaceId(buildingId) || guestToken.length > 256) return fail("Invalid share link.", 403);
      const svc = createServiceSupabase();
      if (!svc) return fail("Guest sharing is unavailable.", 503);
      const { data, error } = await svc.from("project_share_links")
        .select("building_id,expires_at_utc,floor_id,passcode_hash").eq("project_id", projectId)
        .eq("token", guestToken).eq("is_active", true).maybeSingle();
      if (error || !data || (data.building_id && data.building_id !== buildingId) || data.floor_id || data.passcode_hash ||
          (data.expires_at_utc && Date.parse(data.expires_at_utc) <= Date.now())) return fail("Invalid share link.", 403);
      mediaValidUntil = data.expires_at_utc ? Math.floor(Date.parse(data.expires_at_utc) / 1000) : undefined;
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: rebuild ? "admin" : "member" });
      if (!auth.ok) return fail(auth.error, auth.status);
      isAdminViewer = Boolean(auth.user.isSuperAdmin || auth.user.projectRole === "TeamAdmin");
      if (!isAdminViewer) {
        viewerTokens = buildUserIdentityTokens({
          displayName: auth.user.displayName,
          email: auth.user.email,
        });
      }
    }
    const snapshot = await getBuildingIssueSnapshot(
      { projectId, buildingId },
      { sinceRevision, forceRebuild: rebuild, mediaValidUntil, publishedOnly: isGuest, excludeClosed: isGuest || !isAdminViewer }
    );
    if ("notFound" in snapshot) return fail("Building not found.", 404);
    if (isGuest && "fallbackToLegacyPull" in snapshot) return fail("Guest issue sharing requires the issue snapshot schema.", 503);
    if (isGuest && "teamMembers" in snapshot) snapshot.teamMembers = [];
    if ((isGuest || !isAdminViewer) && "issues" in snapshot) {
      const visibleIssues = snapshot.issues.filter((issue) =>
        canViewIssueOnWeb({
          issue,
          isAdmin: false,
          userTokens: isGuest ? [] : viewerTokens,
        })
      );
      if (visibleIssues.length !== snapshot.issues.length) {
        snapshot.issues = visibleIssues;
        snapshot.issueSummary = computeBuildingIssueSummary(visibleIssues, snapshot.issueSummary);
      }
    }
    return NextResponse.json({ ok: true, ...snapshot }, { headers });
  } catch (error) {
    console.warn("Issue snapshot request failed:", error);
    return fail("Unable to synchronize building issues. Please retry.", 503);
  }
}
