import { NextRequest, NextResponse } from "next/server";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

const ALLOWED_BUCKETS = new Set(["bim-models", "floor-plans", "issue-media"]);

export async function POST(request: NextRequest) {
  try {
    const body = (await request.json()) as {
      projectId?: string;
      bucket?: string;
      objectPath?: string;
      contentType?: string;
    };

    const projectId = (body.projectId || "").trim() || undefined;
    const auth = await authenticateWebRequest(request, {
      projectId,
      minRole: "writer",
    });
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    const bucket = ALLOWED_BUCKETS.has(body.bucket ?? "") ? body.bucket! : "bim-models";
    const cleanPath = String(body.objectPath ?? "")
      .replace(/\.\./g, "")
      .replace(/^\/+/, "")
      .trim();

    if (!cleanPath) {
      return NextResponse.json({ ok: false, error: "Missing objectPath" }, { status: 400 });
    }

    const supa = createServiceSupabase();
    if (!supa) {
      return NextResponse.json({
        ok: true,
        mode: "local-preview",
        bucket,
        objectPath: cleanPath,
        signedUrl: null,
        message: "Supabase credentials not configured — browser IndexedDB cache active.",
      });
    }

    const { data, error } = await supa.storage.from(bucket).createSignedUploadUrl(cleanPath);
    if (error || !data) {
      return NextResponse.json(
        { ok: false, error: error?.message ?? "Failed to create signed upload URL" },
        { status: 500 }
      );
    }

    return NextResponse.json({
      ok: true,
      mode: "supabase-live",
      bucket,
      objectPath: cleanPath,
      signedUrl: data.signedUrl,
      token: data.token,
    });
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Invalid request" },
      { status: 400 }
    );
  }
}
