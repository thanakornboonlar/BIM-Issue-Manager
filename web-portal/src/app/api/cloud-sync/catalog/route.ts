import { NextRequest, NextResponse } from "next/server";
import { buildDesktopCloudCatalog } from "@/lib/cloud-sync-desktop-auth";
import { DesktopAuthError, verifyDesktopToken } from "@/lib/desktop-auth-store";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  const desktopToken = (req.headers.get("x-bim-desktop-token") || "").trim();
  if (!desktopToken) {
    return NextResponse.json(
      {
        ok: false,
        error:
          "Desktop sign-in is required to load accessible Cloud Sync projects.",
      },
      { status: 401 }
    );
  }

  let verified;
  try {
    verified = await verifyDesktopToken(desktopToken);
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json(
        { ok: false, error: err.message },
        { status: err.status }
      );
    }
    return NextResponse.json(
      {
        ok: false,
        error:
          err instanceof Error
            ? err.message
            : "Failed to verify Desktop sign-in session.",
      },
      { status: 502 }
    );
  }

  if (!verified) {
    return NextResponse.json(
      {
        ok: false,
        error:
          "Invalid, expired, or revoked Desktop sign-in session. Please sign in again.",
      },
      { status: 401 }
    );
  }

  const catalog = await buildDesktopCloudCatalog(verified.user);
  if (!catalog.ok) {
    return NextResponse.json(
      {
        ok: false,
        error: catalog.error || "Failed to load Cloud Sync catalog.",
      },
      { status: catalog.status ?? 502 }
    );
  }

  return NextResponse.json({
    ok: true,
    mode: catalog.mode,
    user: {
      id: verified.user.id,
      email: verified.user.email,
      displayName: verified.user.displayName,
      isSuperAdmin: verified.user.isSuperAdmin,
    },
    projects: catalog.projects,
    serverTimeUtc: new Date().toISOString(),
  });
}
