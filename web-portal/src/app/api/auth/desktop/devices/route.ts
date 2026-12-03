import { NextRequest, NextResponse } from "next/server";
import {
  DesktopAuthError,
  listUserDesktopTokens,
  revokeAllUserDesktopTokens,
  revokeDesktopTokenById,
} from "@/lib/desktop-auth-store";
import { authenticateWebRequest } from "@/lib/server-auth";

export async function GET(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  try {
    const devices = await listUserDesktopTokens(auth.user.id);
    return NextResponse.json({
      ok: true,
      mode: auth.mode,
      devices,
    });
  } catch (err) {
    const status = err instanceof DesktopAuthError ? err.status : 500;
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to load desktop devices." },
      { status }
    );
  }
}

export async function DELETE(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  const url = new URL(req.url);
  const revokeAll = url.searchParams.get("all") === "true";
  const tokenId = (url.searchParams.get("id") || "").trim();

  try {
    if (revokeAll) {
      const revokedCount = await revokeAllUserDesktopTokens(auth.user.id);
      return NextResponse.json({
        ok: true,
        revokedCount,
      });
    }

    if (!tokenId) {
      return NextResponse.json(
        { error: "Missing device token id or all=true parameter." },
        { status: 400 }
      );
    }

    const revoked = await revokeDesktopTokenById(auth.user.id, tokenId);
    if (!revoked) {
      return NextResponse.json(
        { error: "Desktop session not found or not owned by current user." },
        { status: 404 }
      );
    }

    return NextResponse.json({
      ok: true,
      revokedId: tokenId,
    });
  } catch (err) {
    const status = err instanceof DesktopAuthError ? err.status : 500;
    return NextResponse.json(
      { error: err instanceof Error ? err.message : "Failed to revoke desktop device." },
      { status }
    );
  }
}
