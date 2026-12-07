import { NextRequest, NextResponse } from "next/server";
import {
  DEFAULT_USER_NOTIF_PREFS,
  parseTeamMemberJsonList,
  parseUserProfileMetadata,
  sanitizeProfilePatchInput,
  upsertTeamMemberProfile,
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

  const profileEmailLower = (auth.user.email ?? "").trim().toLowerCase();
  const desiredLower = profile.displayName.trim().toLowerCase();
  try {
    const callerProjectIds = new Set<string>();
    const { data: callerById } = await supabase
      .from("project_members")
      .select("project_id")
      .eq("user_id", auth.user.id);
    for (const row of callerById ?? []) {
      const pid = String((row as { project_id?: unknown }).project_id ?? "").trim();
      if (pid) callerProjectIds.add(pid);
    }
    if (profileEmailLower) {
      const { data: callerByEmail } = await supabase
        .from("project_members")
        .select("project_id")
        .ilike("email", profileEmailLower);
      for (const row of callerByEmail ?? []) {
        const pid = String((row as { project_id?: unknown }).project_id ?? "").trim();
        if (pid) callerProjectIds.add(pid);
      }
    }

    if (callerProjectIds.size > 0) {
      const pidList = Array.from(callerProjectIds);
      const { data: peerRows } = await supabase
        .from("project_members")
        .select("user_id, email, display_name")
        .in("project_id", pidList);

      for (const peer of (peerRows ?? []) as Array<Record<string, unknown>>) {
        const peerId = String(peer.user_id ?? "").trim();
        const peerEmail = String(peer.email ?? "").trim().toLowerCase();
        if (
          (peerId && peerId === auth.user.id) ||
          (peerEmail && profileEmailLower && peerEmail === profileEmailLower)
        ) {
          continue;
        }
        const peerName = String(peer.display_name ?? "").trim().toLowerCase();
        const peerLocal = peerEmail.split("@")[0]?.trim() ?? "";
        if (
          (peerName && peerName === desiredLower) ||
          (peerEmail && peerEmail === desiredLower) ||
          (peerLocal.length >= 2 && peerLocal === desiredLower)
        ) {
          return NextResponse.json(
            { error: "Display name conflicts with another member in your project." },
            { status: 409, headers: NO_STORE_HEADERS }
          );
        }
      }

      const { data: projRows } = await supabase
        .from("projects")
        .select("team_members_json")
        .in("id", pidList);
      for (const proj of (projRows ?? []) as Array<{ team_members_json?: unknown }>) {
        for (const tm of parseTeamMemberJsonList(proj.team_members_json)) {
          const tmEmail = (tm.email ?? "").trim().toLowerCase();
          if (tmEmail && profileEmailLower && tmEmail === profileEmailLower) continue;
          const tmName = (tm.displayName ?? "").trim().toLowerCase();
          const tmLocal = tmEmail.split("@")[0]?.trim() ?? "";
          if (
            (tmName && tmName === desiredLower) ||
            (tmEmail && tmEmail === desiredLower) ||
            (tmLocal.length >= 2 && tmLocal === desiredLower)
          ) {
            return NextResponse.json(
              { error: "Display name conflicts with another member in your project." },
              { status: 409, headers: NO_STORE_HEADERS }
            );
          }
        }
      }
    }
  } catch {
    // non-fatal lookup fallback; write still proceeds if schema column is absent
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
        .ilike("email", auth.user.email);
    }
    await supabase
      .from("app_admins")
      .update({ display_name: profile.displayName })
      .eq("user_id", auth.user.id);
  } catch {
    // non-fatal metadata sync
  }

  // Best-effort sync of the saved profile name into projects.team_members_json so the @Mention
  // picker and assignee pickers follow the profile stored in the database instead of the stale name
  // baked into the desktop `.bimsync` team snapshot.
  const profileEmail = (auth.user.email ?? "").trim();
  if (profileEmail && profile.displayName) {
    try {
      const projectIds = new Set<string>();
      const collect = (rows: unknown) => {
        for (const row of (rows ?? []) as Array<Record<string, unknown>>) {
          const pid = String(row.project_id ?? "").trim();
          if (pid) projectIds.add(pid);
        }
      };

      const { data: byUser } = await supabase
        .from("project_members")
        .select("project_id")
        .eq("user_id", auth.user.id);
      collect(byUser);

      const { data: byEmail } = await supabase
        .from("project_members")
        .select("project_id")
        .ilike("email", profileEmail);
      collect(byEmail);

      const targetProjectIds = Array.from(projectIds);
      if (targetProjectIds.length > 0) {
        const { data: projRows } = await supabase
          .from("projects")
          .select("id, team_members_json")
          .in("id", targetProjectIds);

        for (const pr of (projRows ?? []) as Array<Record<string, unknown>>) {
          const pid = String(pr.id ?? "").trim();
          if (!pid) continue;
          const current = parseTeamMemberJsonList(pr.team_members_json);
          const next = upsertTeamMemberProfile(current, {
            email: profileEmail,
            displayName: profile.displayName,
            jobRole: profile.jobRole,
            company: profile.company,
          });
          await supabase.from("projects").update({ team_members_json: next }).eq("id", pid);
        }
      }
    } catch {
      // non-fatal project team snapshot sync
    }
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
