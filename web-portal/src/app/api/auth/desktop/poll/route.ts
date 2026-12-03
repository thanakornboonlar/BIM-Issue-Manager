import { NextRequest, NextResponse } from "next/server";
import {
  DesktopAuthError,
  pollDesktopAuthSession,
} from "@/lib/desktop-auth-store";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as { deviceCode?: string };
    const result = await pollDesktopAuthSession(body.deviceCode || "");
    return NextResponse.json({ ok: true, ...result });
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to poll desktop session." },
      { status: 500 }
    );
  }
}
