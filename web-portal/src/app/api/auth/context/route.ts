import { NextRequest, NextResponse } from "next/server";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  formatProviderLabel,
  getEffectiveSuperAdminEmails,
  normalizeEmail,
  parseAccountSuspensionMetadata,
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
  const rawMeta = (user.user_metadata ?? {}) as Record<string, unknown>;
  const profileMeta = parseUserProfileMetadata(rawMeta);
  const initialDisplayName =
    profileMeta.displayName || email.split("@")[0] || "BIM User";

  const resolved = await resolveUserMembershipsAndAdmin(supabase, user.id, email, {
    autoBind: true,
    displayName: initialDisplayName,
  });

  if (!resolved.ok) {
    return NextResponse.json({ error: resolved.error }, { status: 502 });
  }

  const { isSuperAdmin, isLockedOwner, allSuperAdminEmails, memberships } = resolved.data;
  const accountSusp = parseAccountSuspensionMetadata(
    user.app_metadata as Record<string, unknown> | undefined
  );

  // Hydrate pre-configured profile (set by Super Admin while member was Invited) if user_metadata doesn't yet have bim_display_name / job_role / company
  let displayName = initialDisplayName;
  let jobRole = profileMeta.jobRole;
  let company = profileMeta.company;
  const hasAppOwnedName = Boolean(
    typeof rawMeta.bim_display_name === "string" && rawMeta.bim_display_name.trim()
  );

  if ((!hasAppOwnedName || !jobRole || !company) && memberships.length > 0) {
    try {
      const projIds = Array.from(
        new Set(memberships.map((m) => String(m.project_id ?? "")).filter(Boolean))
      );
      if (projIds.length > 0) {
        const { data: projRows } = await supabase
          .from("projects")
          .select("team_members_json")
          .in("id", projIds);
        for (const pr of projRows ?? []) {
          let arr: unknown = pr.team_members_json;
          if (typeof arr === "string") {
            try {
              arr = JSON.parse(arr);
            } catch {
              arr = [];
            }
          }
          if (!Array.isArray(arr)) continue;
          const match = arr.find(
            (x) =>
              x &&
              typeof x === "object" &&
              normalizeEmail(String((x as Record<string, unknown>).email ?? "")) === email
          ) as Record<string, unknown> | undefined;
          if (!match) continue;
          const preName = String(match.displayName ?? "").trim();
          const preRole = String(match.role ?? "").trim();
          const preCompany = String(match.department ?? "").trim();
          if (!hasAppOwnedName && preName) displayName = preName;
          if (!jobRole && preRole && preRole !== "BIM Member") jobRole = preRole;
          if (!company && preCompany && preCompany !== "BIM") company = preCompany;
          break;
        }
      }
    } catch {
      // non-fatal pre-configured member profile fallback
    }
  }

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
        jobRole,
        company,
        avatarTone: profileMeta.avatarTone,
        defaultLang: profileMeta.defaultLang,
        notifPrefs: profileMeta.notifPrefs,
        accountSuspended: !isSuperAdmin && accountSusp.accountSuspended,
        suspendedAtUtc: accountSusp.suspendedAtUtc,
        suspendedReason: accountSusp.suspendedReason,
        suspendedBy: accountSusp.suspendedBy,
      },
      isSuperAdmin,
      superAdmins: isSuperAdmin ? allSuperAdminEmails : [],
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
      memberships,
    },
    { headers: NO_STORE_HEADERS }
  );
}
