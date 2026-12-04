import { NextRequest, NextResponse } from "next/server";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";

const NO_STORE_HEADERS = { "Cache-Control": "no-store, max-age=0" };
const HEARTBEAT_MIN_INTERVAL_MS = 50_000;

export async function POST(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json(
      { error: auth.error },
      { status: auth.status, headers: NO_STORE_HEADERS }
    );
  }

  let clientLabel = "Web";
  try {
    const body = (await req.json().catch(() => ({}))) as { client?: unknown };
    if (typeof body?.client === "string" && body.client.trim()) {
      clientLabel = body.client.trim().slice(0, 48);
    }
  } catch {
    // ignore optional JSON body
  }

  const nowMs = Date.now();
  const nowIso = new Date(nowMs).toISOString();

  if (auth.mode === "local_dev") {
    return NextResponse.json(
      { ok: true, mode: "local_dev", lastSeenAtUtc: nowIso, lastSeenClient: clientLabel },
      { headers: NO_STORE_HEADERS }
    );
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json(
      { error: "Supabase service client unavailable." },
      { status: 503, headers: NO_STORE_HEADERS }
    );
  }

  try {
    const { data: existing } = await supabase.auth.admin.getUserById(auth.user.id);
    const meta =
      existing?.user?.user_metadata &&
      typeof existing.user.user_metadata === "object" &&
      !Array.isArray(existing.user.user_metadata)
        ? existing.user.user_metadata
        : {};
    const prevIso = typeof meta.bim_last_seen_utc === "string" ? meta.bim_last_seen_utc : "";
    const prevClient =
      typeof meta.bim_last_seen_client === "string" ? meta.bim_last_seen_client : "";
    const prevMs = prevIso ? Date.parse(prevIso) : 0;

    if (
      prevMs > 0 &&
      nowMs - prevMs < HEARTBEAT_MIN_INTERVAL_MS &&
      prevClient === clientLabel
    ) {
      return NextResponse.json(
        {
          ok: true,
          mode: "supabase",
          throttled: true,
          lastSeenAtUtc: prevIso,
          lastSeenClient: prevClient,
        },
        { headers: NO_STORE_HEADERS }
      );
    }

    await supabase.auth.admin.updateUserById(auth.user.id, {
      user_metadata: {
        ...meta,
        bim_last_seen_utc: nowIso,
        bim_last_seen_client: clientLabel,
      },
    });
  } catch {
    // non-fatal user_metadata presence update
  }

  try {
    await supabase
      .from("project_members")
      .update({ last_seen_at_utc: nowIso, last_seen_client: clientLabel })
      .eq("user_id", auth.user.id);
  } catch {
    // ignore if migration 010 columns are not applied yet
  }

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      lastSeenAtUtc: nowIso,
      lastSeenClient: clientLabel,
    },
    { headers: NO_STORE_HEADERS }
  );
}
