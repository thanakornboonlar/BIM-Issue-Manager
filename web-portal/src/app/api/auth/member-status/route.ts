import { NextRequest, NextResponse } from "next/server";
import {
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseAccountSuspensionMetadata,
  type MemberSuspendScope,
} from "@/lib/auth-rbac";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";

export const dynamic = "force-dynamic";

const NO_STORE_HEADERS = { "Cache-Control": "no-store, max-age=0" };

async function resolveTargetUserId(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  email: string,
  hintedUserId?: string | null
): Promise<string | null> {
  const cleanUid = (hintedUserId ?? "").trim();
  if (cleanUid) {
    try {
      const { data } = await supabase.auth.admin.getUserById(cleanUid);
      if (data?.user && normalizeEmail(data.user.email ?? "") === email) {
        return data.user.id;
      }
    } catch {
      // fall through
    }
  }
  try {
    const { data: rows } = await supabase
      .from("project_members")
      .select("user_id")
      .ilike("email", email)
      .not("user_id", "is", null)
      .limit(1);
    const uid = rows?.[0]?.user_id ? String(rows[0].user_id).trim() : "";
    if (uid) return uid;
  } catch {
    // ignore
  }
  return null;
}

async function isTargetSuperAdminInDb(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  email: string,
  targetUserId?: string | null
): Promise<boolean> {
  if (isBuiltInSuperAdminEmail(email)) return true;
  try {
    const { data: byEmail } = await supabase
      .from("app_admins")
      .select("id")
      .ilike("email", email)
      .limit(1);
    if ((byEmail ?? []).length > 0) return true;
  } catch {
    // ignore
  }
  if (targetUserId) {
    try {
      const { data: byUid } = await supabase
        .from("app_admins")
        .select("id")
        .eq("user_id", targetUserId)
        .limit(1);
      if ((byUid ?? []).length > 0) return true;
    } catch {
      // ignore
    }
  }
  return false;
}

export async function PATCH(req: NextRequest) {
  let body: Record<string, unknown>;
  try {
    const parsed = await req.json();
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return NextResponse.json(
        { error: "Invalid JSON body." },
        { status: 400, headers: NO_STORE_HEADERS }
      );
    }
    body = parsed as Record<string, unknown>;
  } catch {
    return NextResponse.json(
      { error: "Invalid JSON body." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  const projectId = typeof body.projectId === "string" ? body.projectId.trim() : "";
  const email = normalizeEmail(String(body.email ?? ""));
  const hintedUserId = typeof body.userId === "string" ? body.userId.trim() || null : null;
  const action = body.action === "reactivate" ? "reactivate" : body.action === "suspend" ? "suspend" : null;
  const scope: "project" | "global" | null =
    body.scope === "global" ? "global" : body.scope === "project" ? "project" : null;
  const reason = typeof body.reason === "string" ? body.reason.trim().slice(0, 240) : "";

  const auth = await authenticateWebRequest(
    req,
    projectId ? { projectId, minRole: "admin" } : undefined
  );
  if (!auth.ok) {
    return NextResponse.json(
      { error: auth.error },
      { status: auth.status, headers: NO_STORE_HEADERS }
    );
  }

  const isActorSuperAdmin = Boolean(auth.user.isSuperAdmin);
  if (!isActorSuperAdmin && (!projectId || auth.user.projectRole !== "TeamAdmin")) {
    return NextResponse.json(
      { error: "TeamAdmin or SuperAdmin role is required to change member access." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }

  if (!email || !email.includes("@")) {
    return NextResponse.json(
      { error: "Valid target member email is required." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  if (!action || !scope) {
    return NextResponse.json(
      { error: "Valid action (suspend|reactivate) and scope (project|global) are required." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  if (scope === "global" && !isActorSuperAdmin) {
    return NextResponse.json(
      { error: "Only Super Admin can suspend or reactivate an entire account globally." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }

  const nowIso = new Date().toISOString();
  const nextScope: MemberSuspendScope = action === "reactivate" ? "none" : scope;

  if (auth.mode === "local_dev") {
    if (!isActorSuperAdmin && isBuiltInSuperAdminEmail(email)) {
      return NextResponse.json(
        { error: "TeamAdmin cannot suspend or alter a Super Admin account." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
    return NextResponse.json(
      {
        ok: true,
        mode: "local_dev",
        email,
        projectId,
        suspendScope: nextScope,
        suspendedAtUtc: action === "suspend" ? nowIso : null,
        suspendedReason: action === "suspend" ? reason : "",
        suspendedBy: action === "suspend" ? auth.user.email : "",
      },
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

  const targetUserId = await resolveTargetUserId(supabase, email, hintedUserId);
  const targetIsSuper = await isTargetSuperAdminInDb(supabase, email, targetUserId);
  if (targetIsSuper && action === "suspend") {
    return NextResponse.json(
      { error: "Super Admin accounts cannot be suspended." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }
  if (!isActorSuperAdmin && targetIsSuper) {
    return NextResponse.json(
      { error: "TeamAdmin cannot modify or suspend a Super Admin account." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }

  // Check if target is globally suspended in Supabase Auth
  let targetUserRecord: {
    id: string;
    app_metadata?: Record<string, unknown>;
  } | null = null;
  if (targetUserId) {
    const { data: uData } = await supabase.auth.admin.getUserById(targetUserId);
    if (uData?.user) {
      targetUserRecord = uData.user as { id: string; app_metadata?: Record<string, unknown> };
    }
  }

  if (targetUserRecord) {
    const existingAccountSusp = parseAccountSuspensionMetadata(targetUserRecord.app_metadata);
    if (!isActorSuperAdmin && existingAccountSusp.accountSuspended) {
      return NextResponse.json(
        { error: "Only Super Admin can reactivate or alter a globally suspended account." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
  }

  if (scope === "project" || !isActorSuperAdmin) {
    if (!projectId) {
      return NextResponse.json(
        { error: "projectId is required for project-level suspension." },
        { status: 400, headers: NO_STORE_HEADERS }
      );
    }

    const { data: projMembers, error: memReadErr } = await supabase
      .from("project_members")
      .select("id, email, role, is_suspended")
      .eq("project_id", projectId);

    if (memReadErr) {
      if (/is_suspended|42703|does not exist/i.test(memReadErr.message || "")) {
        return NextResponse.json(
          {
            error:
              "Database migration 010_member_presence_and_suspend.sql must be applied before using member suspension.",
          },
          { status: 503, headers: NO_STORE_HEADERS }
        );
      }
      return NextResponse.json(
        { error: `Failed to verify project membership: ${memReadErr.message}` },
        { status: 502, headers: NO_STORE_HEADERS }
      );
    }

    const rows = (projMembers ?? []) as Array<{
      id: string;
      email: string;
      role: string;
      is_suspended?: boolean | null;
    }>;
    const targetRow = rows.find((r) => normalizeEmail(r.email) === email);
    if (!targetRow) {
      return NextResponse.json(
        { error: "Target email is not a member of this project." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }

    if (action === "suspend" && targetRow.role === "TeamAdmin" && !targetRow.is_suspended) {
      const remainingAdmins = rows.filter(
        (r) => r.id !== targetRow.id && r.role === "TeamAdmin" && !r.is_suspended
      );
      if (remainingAdmins.length === 0) {
        return NextResponse.json(
          { error: "Cannot suspend the last active TeamAdmin of a project." },
          { status: 400, headers: NO_STORE_HEADERS }
        );
      }
    }

    const { error: updErr } = await supabase
      .from("project_members")
      .update({
        is_suspended: action === "suspend",
        suspended_at_utc: action === "suspend" ? nowIso : null,
        suspended_reason: action === "suspend" ? reason : "",
        suspended_by: action === "suspend" ? auth.user.email : "",
      })
      .eq("id", targetRow.id);

    if (updErr) {
      return NextResponse.json(
        { error: `Failed to update member status: ${updErr.message}` },
        { status: 502, headers: NO_STORE_HEADERS }
      );
    }

    return NextResponse.json(
      {
        ok: true,
        mode: "supabase",
        email,
        projectId,
        suspendScope: nextScope,
        suspendedAtUtc: action === "suspend" ? nowIso : null,
        suspendedReason: action === "suspend" ? reason : "",
        suspendedBy: action === "suspend" ? auth.user.email : "",
      },
      { headers: NO_STORE_HEADERS }
    );
  }

  // Global account suspension or reactivation (Super Admin only)
  if (targetUserRecord) {
    const curAppMeta =
      targetUserRecord.app_metadata &&
      typeof targetUserRecord.app_metadata === "object" &&
      !Array.isArray(targetUserRecord.app_metadata)
        ? targetUserRecord.app_metadata
        : {};

    const nextAppMeta = {
      ...curAppMeta,
      bim_account_suspended: action === "suspend",
      bim_account_suspended_at: action === "suspend" ? nowIso : null,
      bim_account_suspended_reason: action === "suspend" ? reason : "",
      bim_account_suspended_by: action === "suspend" ? auth.user.email : "",
    };

    const { error: authUpdErr } = await supabase.auth.admin.updateUserById(
      targetUserRecord.id,
      { app_metadata: nextAppMeta }
    );
    if (authUpdErr) {
      return NextResponse.json(
        { error: `Failed to update global account status: ${authUpdErr.message}` },
        { status: 502, headers: NO_STORE_HEADERS }
      );
    }

    if (action === "suspend") {
      try {
        await supabase
          .from("desktop_user_tokens")
          .update({ is_revoked: true })
          .eq("user_id", targetUserRecord.id);
      } catch {
        // non-fatal
      }
      try {
        await supabase
          .from("desktop_user_tokens")
          .update({ is_revoked: true })
          .ilike("email", email);
      } catch {
        // non-fatal
      }
    }

    if (action === "reactivate") {
      try {
        await supabase
          .from("project_members")
          .update({
            is_suspended: false,
            suspended_at_utc: null,
            suspended_reason: "",
            suspended_by: "",
          })
          .ilike("email", email);
      } catch {
        // non-fatal
      }
    }
  } else {
    // Invited user without an Auth account yet: toggle project_members across all projects for this email
    try {
      await supabase
        .from("project_members")
        .update({
          is_suspended: action === "suspend",
          suspended_at_utc: action === "suspend" ? nowIso : null,
          suspended_reason: action === "suspend" ? reason : "",
          suspended_by: action === "suspend" ? auth.user.email : "",
        })
        .ilike("email", email);
    } catch {
      // ignore if migration 010 columns missing
    }
  }

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      email,
      projectId,
      suspendScope: nextScope,
      suspendedAtUtc: action === "suspend" ? nowIso : null,
      suspendedReason: action === "suspend" ? reason : "",
      suspendedBy: action === "suspend" ? auth.user.email : "",
    },
    { headers: NO_STORE_HEADERS }
  );
}
