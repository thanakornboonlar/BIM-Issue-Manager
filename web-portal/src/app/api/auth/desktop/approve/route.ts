import { NextRequest, NextResponse } from "next/server";
import {
  approveOrDenyDesktopAuthSession,
  DesktopAuthError,
  previewDesktopAuthSession,
} from "@/lib/desktop-auth-store";
import { authenticateWebRequest } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

export async function GET(req: NextRequest) {
  try {
    const auth = await authenticateWebRequest(req);
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    const code = (req.nextUrl.searchParams.get("code") || "").trim();
    if (!code) {
      return NextResponse.json({ ok: false, error: "Desktop code is required." }, { status: 400 });
    }

    const session = await previewDesktopAuthSession(code);
    if (!session) {
      return NextResponse.json({ ok: false, error: "Desktop sign-in code not found." }, { status: 404 });
    }

    return NextResponse.json({
      ok: true,
      session,
      user: {
        id: auth.user.id,
        email: auth.user.email,
        displayName: auth.user.displayName,
        provider: auth.user.provider ?? "email",
        providerLabel: auth.user.providerLabel ?? "Email OTP",
        isSuperAdmin: auth.user.isSuperAdmin,
        isLockedOwner: auth.user.isLockedOwner,
      },
    });
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to preview desktop session." },
      { status: 500 }
    );
  }
}

export async function POST(req: NextRequest) {
  try {
    const auth = await authenticateWebRequest(req);
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    const body = (await req.json()) as {
      code?: string;
      decision?: "approve" | "deny";
    };

    const decision = body.decision === "deny" ? "deny" : "approve";
    const result = await approveOrDenyDesktopAuthSession({
      userCode: body.code || "",
      decision,
      user: {
        id: auth.user.id,
        email: auth.user.email,
        displayName: auth.user.displayName,
        provider: auth.user.provider,
        isSuperAdmin: auth.user.isSuperAdmin,
        isLockedOwner: auth.user.isLockedOwner,
      },
    });

    return NextResponse.json(result);
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return NextResponse.json({ ok: false, error: err.message }, { status: err.status });
    }
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to process desktop approval." },
      { status: 500 }
    );
  }
}
