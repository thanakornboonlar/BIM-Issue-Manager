import { NextRequest, NextResponse } from "next/server";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  canRemoveSuperAdmin,
  getEffectiveSuperAdminEmails,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
} from "@/lib/auth-rbac";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";

export async function POST(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }
  if (!auth.user.isSuperAdmin) {
    return NextResponse.json(
      { error: "Only Global Super Admins can appoint Super Admins." },
      { status: 403 }
    );
  }

  let body: { email?: string; displayName?: string };
  try {
    body = (await req.json()) as { email?: string; displayName?: string };
  } catch {
    return NextResponse.json({ error: "Invalid JSON body." }, { status: 400 });
  }

  const cleanEmail = normalizeEmail(body.email || "");
  if (!cleanEmail || !cleanEmail.includes("@")) {
    return NextResponse.json({ error: "Please enter a valid email address." }, { status: 400 });
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json({
      ok: true,
      mode: "local_dev",
      superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS, [cleanEmail]),
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
    });
  }

  const displayName =
    (body.displayName || "").trim() || cleanEmail.split("@")[0] || "BIM Admin";
  const isLocked = isBuiltInSuperAdminEmail(cleanEmail);

  const { error: upsertErr } = await supabase.from("app_admins").upsert(
    {
      email: cleanEmail,
      display_name: displayName,
      notes: isLocked ? "Locked System Owner Super Admin" : `Added by ${auth.user.email}`,
    },
    { onConflict: "email" }
  );

  if (upsertErr) {
    return NextResponse.json({ error: upsertErr.message }, { status: 502 });
  }

  const { data: rows, error: listErr } = await supabase.from("app_admins").select("email");
  if (listErr) {
    return NextResponse.json({ error: listErr.message }, { status: 502 });
  }

  const dbEmails = (rows ?? []).map((r) => normalizeEmail(String(r.email ?? ""))).filter(Boolean);
  return NextResponse.json({
    ok: true,
    mode: "supabase",
    superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS, dbEmails),
    lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
  });
}

export async function DELETE(req: NextRequest) {
  const auth = await authenticateWebRequest(req);
  if (!auth.ok) {
    return NextResponse.json({ error: auth.error }, { status: auth.status });
  }
  if (!auth.user.isSuperAdmin) {
    return NextResponse.json(
      { error: "Only Global Super Admins can remove Super Admins." },
      { status: 403 }
    );
  }

  let body: { email?: string };
  try {
    body = (await req.json()) as { email?: string };
  } catch {
    body = {};
  }

  const cleanEmail = normalizeEmail(body.email || req.nextUrl.searchParams.get("email") || "");
  if (!cleanEmail || !cleanEmail.includes("@")) {
    return NextResponse.json({ error: "Target email is required." }, { status: 400 });
  }

  if (isBuiltInSuperAdminEmail(cleanEmail)) {
    return NextResponse.json(
      { error: "System Owner Super Admin is permanently locked and cannot be removed." },
      { status: 403 }
    );
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json({
      ok: true,
      mode: "local_dev",
      superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS),
      lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
    });
  }

  const { data: beforeRows, error: beforeErr } = await supabase.from("app_admins").select("email");
  if (beforeErr) {
    return NextResponse.json({ error: beforeErr.message }, { status: 502 });
  }

  const currentList = getEffectiveSuperAdminEmails(
    process.env.SUPER_ADMIN_EMAILS,
    (beforeRows ?? []).map((r) => normalizeEmail(String(r.email ?? ""))).filter(Boolean)
  );
  const guard = canRemoveSuperAdmin(currentList, cleanEmail);
  if (!guard.allowed) {
    return NextResponse.json({ error: guard.reason || "Action blocked." }, { status: 403 });
  }

  const { error: delErr } = await supabase.from("app_admins").delete().ilike("email", cleanEmail);
  if (delErr) {
    return NextResponse.json({ error: delErr.message }, { status: 403 });
  }

  const { data: afterRows, error: afterErr } = await supabase.from("app_admins").select("email");
  if (afterErr) {
    return NextResponse.json({ error: afterErr.message }, { status: 502 });
  }

  const dbEmails = (afterRows ?? []).map((r) => normalizeEmail(String(r.email ?? ""))).filter(Boolean);
  return NextResponse.json({
    ok: true,
    mode: "supabase",
    superAdmins: getEffectiveSuperAdminEmails(process.env.SUPER_ADMIN_EMAILS, dbEmails),
    lockedOwnerEmails: [...BUILTIN_SUPER_ADMIN_EMAILS],
  });
}
