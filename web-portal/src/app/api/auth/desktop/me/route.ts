import { NextRequest, NextResponse } from "next/server";
import {
  DesktopAuthError,
  verifyDesktopToken,
} from "@/lib/desktop-auth-store";
import { extractBearerToken } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  try {
    const token = extractBearerToken(req);
    if (!token) {
      return NextResponse.json({ ok: false, error: "Missing desktop token." }, { status: 401 });
    }

    const verified = await verifyDesktopToken(token);
    if (!verified) {
      return NextResponse.json(
        { ok: false, error: "Desktop session is invalid, expired, or revoked." },
        { status: 401 }
      );
    }

    return NextResponse.json({
      ok: true,
      user: verified.user,
      expiresAtUtc: verified.expiresAtUtc,
    });
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to load desktop profile." },
      { status: 500 }
    );
  }
}
