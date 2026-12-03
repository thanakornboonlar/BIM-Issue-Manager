import { NextRequest, NextResponse } from "next/server";
import {
  DesktopAuthError,
  startDesktopAuthSession,
} from "@/lib/desktop-auth-store";

export const dynamic = "force-dynamic";

function resolvePublicOrigin(req: NextRequest): string {
  const configured = (process.env.NEXT_PUBLIC_APP_URL || "").trim();
  if (configured) {
    return configured.replace(/\/+$/, "");
  }
  return req.nextUrl.origin.replace(/\/+$/, "");
}

export async function POST(req: NextRequest) {
  try {
    let body: {
      hostApp?: string;
      machineName?: string;
      windowsUser?: string;
    };
    try {
      body = (await req.json()) as {
        hostApp?: string;
        machineName?: string;
        windowsUser?: string;
      };
    } catch {
      body = {};
    }

    const session = await startDesktopAuthSession({
      hostApp: body.hostApp,
      machineName: body.machineName,
      windowsUser: body.windowsUser,
      origin: resolvePublicOrigin(req),
    });

    return NextResponse.json({
      ok: true,
      ...session,
    });
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to start desktop login." },
      { status: 500 }
    );
  }
}
