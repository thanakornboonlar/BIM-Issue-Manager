import { NextRequest, NextResponse } from "next/server";
import {
  DEFAULT_USER_NOTIF_PREFS,
  parseUserProfileMetadata,
  sanitizeProfilePatchInput,
} from "@/lib/auth-rbac";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";

const NO_STORE_HEADERS = { "Cache-Control": "no-store, max-age=0" };

export async function GET(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  if (auth.mode === "local_dev") {
    return NextResponse.json(
      {
        ok: true,
        mode: "local_dev",
        profile: {
          displayName: auth.user.displayName,
          jobRole: "",
          company: "",
          avatarTone: "brand",
          defaultLang: "th",
          notifPrefs: { ...DEFAULT_USER_NOTIF_PREFS },
        },
      },
      { headers: NO_STORE_HEADERS }
    );
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json(
      { error: "Supabase service client unavailable." },
      { status: 503 }
    );
  }

  const { data: userData, error } = await supabase.auth.admin.getUserById(auth.user.id);
  if (error || !userData.user) {
    return NextResponse.json(
      { error: error?.message ?? "Failed to read user profile." },
      { status: 502 }
    );
  }

  const parsed = parseUserProfileMetadata(
    userData.user.user_metadata as Record<string, unknown> | undefined
  );

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      profile: {
        displayName: parsed.displayName ?? auth.user.displayName,
        jobRole: parsed.jobRole ?? "",
        company: parsed.company ?? "",
        avatarTone: parsed.avatarTone,
        defaultLang: parsed.defaultLang,
        notifPrefs: parsed.notifPrefs,
      },
    },
    { headers: NO_STORE_HEADERS }
  );
}

export async function PATCH(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }

  let body: unknown;
  try {
    body = await req.json();
  } catch {
    return NextResponse.json({ error: "Invalid JSON body." }, { status: 400 });
  }

  const sanitized = sanitizeProfilePatchInput(body);
  if (!sanitized.ok) {
    return NextResponse.json({ error: sanitized.error }, { status: 400 });
  }

  const profile = sanitized.data;

  if (auth.mode === "local_dev") {
    return NextResponse.json({
      ok: true,
      mode: "local_dev",
      profile,
    });
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json(
      { error: "Supabase service client unavailable." },
      { status: 503 }
    );
  }

  const { data: existingData, error: fetchErr } = await supabase.auth.admin.getUserById(
    auth.user.id
  );
  if (fetchErr || !existingData.user) {
    return NextResponse.json(
      { error: fetchErr?.message ?? "Failed to load user record." },
      { status: 502 }
    );
  }

  const existingMeta =
    existingData.user.user_metadata &&
    typeof existingData.user.user_metadata === "object" &&
    !Array.isArray(existingData.user.user_metadata)
      ? existingData.user.user_metadata
      : {};

  // Strictly update ONLY allowlisted non-privilege profile fields; never touch email or app_metadata.
  // Keep bim_display_name alongside full_name so subsequent OAuth logins do not overwrite custom Display Name.
  const nextMeta = {
    ...existingMeta,
    bim_display_name: profile.displayName,
    full_name: profile.displayName,
    job_role: profile.jobRole,
    company: profile.company,
    avatar_tone: profile.avatarTone,
    default_lang: profile.defaultLang,
    notif_prefs: profile.notifPrefs,
  };

  const { error: updateErr } = await supabase.auth.admin.updateUserById(auth.user.id, {
    user_metadata: nextMeta,
  });

  if (updateErr) {
    return NextResponse.json(
      { error: `Failed to save profile: ${updateErr.message}` },
      { status: 502, headers: NO_STORE_HEADERS }
    );
  }

  // Best-effort sync of display_name across project_members & app_admins so team lists reflect the updated name.
  try {
    await supabase
      .from("project_members")
      .update({ display_name: profile.displayName })
      .eq("user_id", auth.user.id);
    if (auth.user.email) {
      await supabase
        .from("project_members")
        .update({ display_name: profile.displayName })
        .eq("email", auth.user.email);
    }
    await supabase
      .from("app_admins")
      .update({ display_name: profile.displayName })
      .eq("user_id", auth.user.id);
  } catch {
    // non-fatal metadata sync
  }

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      profile,
    },
    { headers: NO_STORE_HEADERS }
  );
}
