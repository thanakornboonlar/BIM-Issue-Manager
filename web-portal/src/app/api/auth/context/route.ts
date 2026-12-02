import { NextRequest, NextResponse } from "next/server";
import { getEffectiveSuperAdminEmails, normalizeEmail } from "@/lib/auth-rbac";
import { createServiceSupabase } from "@/lib/supabase";

export async function GET(req: NextRequest) {
  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json({
      configured: false,
      isSuperAdmin: false,
      memberships: [],
      superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS),
    });
  }

  const authHeader = req.headers.get("authorization") ?? "";
  const token = authHeader.startsWith("Bearer ") ? authHeader.slice(7).trim() : "";
  if (!token) {
    return NextResponse.json({ error: "Missing bearer token" }, { status: 401 });
  }

  const { data: userData, error: userErr } = await supabase.auth.getUser(token);
  if (userErr || !userData.user) {
    return NextResponse.json({ error: userErr?.message ?? "Invalid session" }, { status: 401 });
  }

  const user = userData.user;
  const email = normalizeEmail(user.email ?? "");

  // Check app_admins table, SUPER_ADMIN_EMAILS env, and built-in owner accounts
  const { data: adminRows } = await supabase
    .from("app_admins")
    .select("id, email, user_id, display_name");

  const dbAdminEmails = (adminRows ?? []).map((r) => normalizeEmail(String(r.email ?? ""))).filter(Boolean);
  const allSuperAdminEmails = getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS, dbAdminEmails);
  const isSuperAdmin =
    Boolean(email && allSuperAdminEmails.includes(email)) ||
    Boolean((adminRows ?? []).some((r) => r.user_id && r.user_id === user.id));

  const providerRaw = String(user.app_metadata?.provider ?? "google");
  const provider = providerRaw === "azure" ? "azure" : "google";
  const displayName =
    String(user.user_metadata?.full_name || user.user_metadata?.name || email.split("@")[0] || "BIM User");

  // Auto-bind pre-invited / built-in Super Admin rows so Supabase RLS passes seamlessly
  if (email) {
    if (isSuperAdmin) {
      await supabase
        .from("app_admins")
        .upsert(
          { email, user_id: user.id, display_name: displayName },
          { onConflict: "email" }
        );
    } else {
      await supabase
        .from("app_admins")
        .update({ user_id: user.id })
        .ilike("email", email)
        .is("user_id", null);
    }

    await supabase
      .from("project_members")
      .update({ user_id: user.id })
      .ilike("email", email)
      .is("user_id", null);
  }

  // Load memberships for this user (or all project members if Super Admin)
  const membersQuery = supabase
    .from("project_members")
    .select("id, project_id, email, role, user_id, created_at_utc");

  const { data: memberRows } = isSuperAdmin
    ? await membersQuery
    : await membersQuery.or(`user_id.eq.${user.id},email.ilike.${email}`);

  return NextResponse.json({
    configured: true,
    user: {
      id: user.id,
      email,
      displayName,
      provider,
      providerLabel: provider === "azure" ? "Microsoft / M365" : "Google / Gmail",
      isSuperAdmin,
    },
    isSuperAdmin,
    superAdmins: isSuperAdmin ? allSuperAdminEmails : [],
    memberships: memberRows ?? [],
  });
}
