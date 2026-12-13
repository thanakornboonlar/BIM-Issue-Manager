import { NextRequest, NextResponse } from "next/server";
import { computeBuildingIssueSummary } from "@/lib/building-issue-cache";
import { getBuildingIssueSnapshot, isIssueWorkspaceId } from "@/lib/cloud-issues-store";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import { buildUserIdentityTokens, canViewIssueOnWeb } from "@/lib/issue-permissions";
import { authenticateWebRequest, extractBearerToken } from "@/lib/server-auth";

export const dynamic = "force-dynamic";
const headers = { "Cache-Control": "private, no-store" };

export async function GET(req: NextRequest) {
  const params = req.nextUrl.searchParams;
  const projectId = (params.get("projectId") || "").trim();
  const buildingId = (params.get("buildingId") || "").trim();
  const since = params.get("sinceRevision");
  const sinceRevision = since === null ? undefined : Number(since);
  const client = (params.get("client") || "web").trim().toLowerCase();

  const fail = (error: string, status: number) =>
    NextResponse.json({ ok: false, error }, { status, headers });

  if (
    !projectId ||
    !buildingId ||
    !isIssueWorkspaceId(projectId) ||
    !isIssueWorkspaceId(buildingId) ||
    (since !== null && (!/^\d+$/.test(since) || !Number.isSafeInteger(sinceRevision)))
  ) {
    return fail("Valid projectId, buildingId and optional sinceRevision are required.", 400);
  }

  try {
    const hasDesktopToken = Boolean((req.headers.get("x-bim-desktop-token") || "").trim());
    const isDesktop = hasDesktopToken || client === "navisworks" || client === "revit";
    let isAdminViewer = false;
    let viewerTokens: string[] = [];

    if (isDesktop) {
      const authz = await authorizeDesktopCloudSync(req, {
        projectId,
        buildingId,
        minRole: "member",
        rawPairingToken: extractBearerToken(req),
      });
      if (!authz.ok) return fail(authz.error, authz.status);
      isAdminViewer = authz.effectiveRole === "SuperAdmin" || authz.effectiveRole === "TeamAdmin";
      if (!isAdminViewer) {
        viewerTokens = buildUserIdentityTokens({
          displayName: authz.user.displayName,
          email: authz.user.email,
        });
      }
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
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
      { sinceRevision, excludeClosed: !isDesktop && !isAdminViewer }
    );
    if ("notFound" in snapshot) return fail("Building not found.", 404);
    if ("fallbackToLegacyPull" in snapshot) {
      return fail("Cloud-Direct snapshot schema is not available on this server.", 503);
    }
    if ("unchanged" in snapshot) {
      return NextResponse.json({ ok: true, ...snapshot }, { headers });
    }

    if (!isAdminViewer) {
      const visibleIssues = snapshot.issues.filter((issue) =>
        canViewIssueOnWeb({
          issue,
          isAdmin: false,
          userTokens: viewerTokens,
          allowClosedForNonAdmin: isDesktop,
        })
      );
      if (visibleIssues.length !== snapshot.issues.length) {
        snapshot.issues = visibleIssues;
        snapshot.issueSummary = computeBuildingIssueSummary(visibleIssues, snapshot.issueSummary);
      }
    }

    return NextResponse.json(
      {
        ok: true,
        ...snapshot,
        customFields: snapshot.lastSync?.customFields ?? [],
      },
      { headers }
    );
  } catch (err) {
    return fail(
      err instanceof Error ? err.message : "Unable to load building issue snapshot.",
      503
    );
  }
}
