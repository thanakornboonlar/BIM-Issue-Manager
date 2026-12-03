import { NextRequest, NextResponse } from "next/server";
import {
  DesktopAuthError,
  revokeDesktopToken,
} from "@/lib/desktop-auth-store";
import { extractBearerToken } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  try {
    const token = extractBearerToken(req);
    if (!token) {
      return NextResponse.json({ ok: true, revoked: false });
    }
    const revoked = await revokeDesktopToken(token);
    return NextResponse.json({ ok: true, revoked });
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to sign out desktop token." },
      { status: 500 }
    );
  }
}
