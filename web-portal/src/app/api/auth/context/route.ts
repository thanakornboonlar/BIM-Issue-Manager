import { NextRequest, NextResponse } from "next/server";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  formatProviderLabel,
  getEffectiveSuperAdminEmails,
  normalizeEmail,
  parseUserProfileMetadata,
} from "@/lib/auth-rbac";
import { resolveUserMembershipsAndAdmin } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";

const NO_STORE_HEADERS = { "Cache-Control": "no-store, max-age=0" };

export async function GET(req: NextRequest) {
  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json({
      configured: false,
      isSuperAdmin: false,
      memberships: [],
      superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS),
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
    });
  }

  const authHeader = req.headers.get("authorization") ?? "";
  const token = authHeader.startsWith("Bearer ") ? authHeader.slice(7).trim() : "";
  if (!token) {
    return NextResponse.json({ error: "Missing bearer token" }, { status: 401 });
  }

  const { data: userData, error: userErr } = await supabase.auth.getUser(token);
  if (userErr || !userData.user) {
    return NextResponse.json(
      { error: userErr?.message ?? "Invalid session" },
      { status: 401, headers: NO_STORE_HEADERS }
    );
  }

  // Read authoritative auth.users row via admin API so recent profile updates are never masked by JWT claims.
  let user = userData.user;
  try {
    const { data: freshData } = await supabase.auth.admin.getUserById(userData.user.id);
    if (freshData?.user) {
      user = freshData.user;
    }
  } catch {
    // fallback to getUser(token) result
  }
  const email = normalizeEmail(user.email ?? "");
  const providerMeta = formatProviderLabel(String(user.app_metadata?.provider ?? "email"));
  const profileMeta = parseUserProfileMetadata(
    user.user_metadata as Record<string, unknown> | undefined
  );
  const displayName =
    profileMeta.displayName || email.split("@")[0] || "BIM User";

  const resolved = await resolveUserMembershipsAndAdmin(supabase, user.id, email, {
    autoBind: true,
    displayName,
  });

  if (!resolved.ok) {
    return NextResponse.json({ error: resolved.error }, { status: 502 });
  }

  const { isSuperAdmin, isLockedOwner, allSuperAdminEmails, memberships } = resolved.data;

  return NextResponse.json(
    {
      configured: true,
      user: {
        id: user.id,
        email,
        displayName,
        provider: providerMeta.provider,
        providerLabel: providerMeta.providerLabel,
        isSuperAdmin,
        isLockedOwner,
        jobRole: profileMeta.jobRole,
        company: profileMeta.company,
        avatarTone: profileMeta.avatarTone,
        defaultLang: profileMeta.defaultLang,
        notifPrefs: profileMeta.notifPrefs,
      },
      isSuperAdmin,
      superAdmins: isSuperAdmin ? allSuperAdminEmails : [],
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
      memberships,
    },
    { headers: NO_STORE_HEADERS }
  );
}
