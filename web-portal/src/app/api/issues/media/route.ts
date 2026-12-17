import { after, NextRequest, NextResponse } from "next/server";
import { findIssueMediaScope, isIssueWorkspaceId, resolveIssueMediaBytes } from "@/lib/cloud-issues-store";
import { isIssueMediaArchivePath } from "@/lib/bimsync-parser";
import { buildUserIdentityTokens } from "@/lib/issue-permissions";
import { verifyIssueMediaToken, type IssueMediaTokenScope } from "@/lib/r2-storage";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  const params = req.nextUrl.searchParams;
  const projectId = params.get("projectId") || "";
  const buildingId = params.get("buildingId") || "";
  const issueId = params.get("issueId") || "";
  const mediaId = params.get("mediaId") || "";
  const kind = params.get("kind");
  const fail = (error: string, status: number) => NextResponse.json({ error }, { status, headers: { "Cache-Control": "private, no-store" } });
  if (!isIssueWorkspaceId(projectId) || !isIssueWorkspaceId(buildingId) ||
      !issueId || issueId.length > 200 || !mediaId || mediaId.length > 200 ||
      (kind !== "image" && kind !== "attachment")) return fail("Invalid media scope.", 400);
  try {
    let ref: IssueMediaTokenScope | null;
    let signedExpiresAt: number | undefined;
    if (params.has("sig") || params.has("exp")) {
      ref = { projectId, buildingId, issueId, mediaId, kind, pkgId: params.get("pkgId") || "",
        path: params.get("path") || "", fileName: params.get("fileName") || undefined,
        sha256: params.get("sha256") ?? undefined };
      if (!ref.pkgId || ref.pkgId.length > 200 || (ref.fileName?.length ?? 0) > 512 ||
          !isIssueMediaArchivePath(ref.path, kind) ||
          !verifyIssueMediaToken(ref, Number(params.get("exp")), params.get("sig") || "")) return fail("Invalid or expired media link.", 403);
      signedExpiresAt = Number(params.get("exp"));
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
      if (!auth.ok) return fail(auth.error, auth.status);
      const isAdminViewer = Boolean(auth.user.isSuperAdmin || auth.user.projectRole === "TeamAdmin");
      if (isAdminViewer) {
        ref = await findIssueMediaScope({ projectId, buildingId }, issueId, mediaId, kind);
      } else {
        const viewer = {
          isAdmin: false,
          userTokens: buildUserIdentityTokens({
            displayName: auth.user.displayName,
            email: auth.user.email,
          }),
        };
        ref = await findIssueMediaScope({ projectId, buildingId }, issueId, mediaId, kind, viewer);
      }
    }
    const preferBytes =
      params.get("proxy") === "1" ||
      req.headers.get("sec-fetch-mode") === "cors" ||
      req.headers.has("authorization");
    const media = ref
      ? await resolveIssueMediaBytes(ref, preferBytes ? { preferBytes: true } : undefined)
      : null;
    if (!media) return fail("Media not found.", 404);
    const remaining = signedExpiresAt === undefined ? 0 : Math.floor(signedExpiresAt - Date.now() / 1000);
    const cacheControl = remaining > 0 ? `private, max-age=${Math.min(60, remaining)}` : "private, no-store";
    const varyHeader = "Authorization, Sec-Fetch-Mode";
    if ("redirect" in media) {
      if (!preferBytes) {
        return NextResponse.redirect(media.redirect, {
          status: 302,
          headers: { "Cache-Control": cacheControl, Vary: varyHeader },
        });
      }
      const proxied = await fetch(media.redirect, { cache: "no-store", signal: AbortSignal.timeout(10000) }).catch(() => null);
      if (!proxied?.ok) return fail("Unable to load issue media.", 502);
      const contentLength = proxied.headers.get("content-length");
      return new NextResponse(proxied.body ?? new Uint8Array(await proxied.arrayBuffer()), {
        headers: {
          "Content-Type": proxied.headers.get("content-type") || "application/octet-stream",
          ...(contentLength ? { "Content-Length": contentLength } : {}),
          "X-Content-Type-Options": "nosniff",
          "Cache-Control": cacheControl,
          Vary: varyHeader,
        },
      });
    }
    const backfill = media.backfill;
    if (backfill) after(async () => {
      try { await backfill(); } catch { /* Next request can retry the optional cache fill. */ }
    });
    return new NextResponse(new Uint8Array(media.bytes), {
      headers: { ...media.headers, "Cache-Control": cacheControl, Vary: varyHeader },
    });
  } catch {
    return fail("Unable to load issue media.", 502);
  }
}
