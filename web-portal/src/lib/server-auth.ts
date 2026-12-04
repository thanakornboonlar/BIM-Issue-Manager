import type { SupabaseClient } from "@supabase/supabase-js";
import type { NextRequest } from "next/server";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  formatProviderLabel,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseAccountSuspensionMetadata,
  type AuthProviderKind,
  type ProjectRole,
} from "./auth-rbac";
import { createServiceSupabase, isSupabaseConfigured } from "./supabase";

export type MinimumProjectRole = "member" | "writer" | "admin";

export interface AuthenticatedWebUser {
  id: string;
  email: string;
  displayName: string;
  provider?: AuthProviderKind;
  providerLabel?: string;
  isSuperAdmin: boolean;
  isLockedOwner: boolean;
  projectRole: ProjectRole | null;
  accountSuspended?: boolean;
  suspendedReason?: string;
  suspendedAtUtc?: string | null;
}

export interface UserMembershipRow {
  id: string;
  project_id: string;
  email: string;
  role: ProjectRole;
  user_id?: string | null;
  created_at_utc?: string;
  is_suspended?: boolean | null;
  suspended_at_utc?: string | null;
  suspended_reason?: string | null;
  suspended_by?: string | null;
  last_seen_at_utc?: string | null;
  last_seen_client?: string | null;
}

export interface ResolvedUserAuthDirectory {
  isSuperAdmin: boolean;
  isLockedOwner: boolean;
  allSuperAdminEmails: string[];
  memberships: UserMembershipRow[];
}

export type ServerAuthResult =
  | {
      ok: true;
      mode: "supabase" | "local_dev";
      user: AuthenticatedWebUser;
    }
  | {
      ok: false;
      status: number;
      error: string;
    };

export function isProductionRuntime(env: NodeJS.ProcessEnv = process.env): boolean {
  return env.NODE_ENV === "production" || env.VERCEL === "1" || env.CF_PAGES === "1";
}

export function isLocalDevFallbackAllowed(
  env: NodeJS.ProcessEnv = process.env,
  supabaseReadyOverride?: boolean
): boolean {
  if (env.ALLOW_LOCAL_DEV_FALLBACK === "true") return true;
  if (isProductionRuntime(env)) return false;
  const supaReady =
    typeof supabaseReadyOverride === "boolean"
      ? supabaseReadyOverride
      : isSupabaseConfigured() &&
        Boolean(
          env.SUPABASE_SERVICE_ROLE_KEY &&
            !env.SUPABASE_SERVICE_ROLE_KEY.includes("YOUR_SUPABASE")
        );
  return !supaReady;
}

export function hasRequiredProjectRole(
  role: ProjectRole | null,
  isSuperAdmin: boolean,
  minRole: MinimumProjectRole
): boolean {
  if (isSuperAdmin) return true;
  if (!role) return false;
  if (minRole === "admin") return role === "TeamAdmin";
  if (minRole === "writer") return role === "TeamAdmin" || role === "Assignee";
  return role === "TeamAdmin" || role === "Assignee" || role === "Watcher";
}

export interface SuperAdminRowLike {
  id?: string;
  email?: string | null;
  user_id?: string | null;
  is_locked_owner?: boolean | null;
}

export function matchesSuperAdminRow<T extends SuperAdminRowLike>(
  adminRows: T[],
  userId: string,
  email: string
): { matchedRow: T | null; isSuperAdmin: boolean; isLockedOwner: boolean } {
  const cleanEmail = normalizeEmail(email || "");
  const cleanUserId = (userId || "").trim();
  if (!cleanEmail || !cleanUserId || !isBuiltInSuperAdminEmail(cleanEmail)) {
    return { matchedRow: null, isSuperAdmin: false, isLockedOwner: false };
  }

  const matchedRow =
    adminRows.find((r) => {
      const rowEmail = normalizeEmail(String(r.email ?? ""));
      if (rowEmail !== cleanEmail || !isBuiltInSuperAdminEmail(rowEmail)) {
        return false;
      }
      if (r.is_locked_owner === false) {
        return false;
      }
      const rowUid = r.user_id ? String(r.user_id).trim() : "";
      if (rowUid && rowUid !== cleanUserId) {
        return false;
      }
      return true;
    }) ?? null;

  return {
    matchedRow,
    isSuperAdmin: Boolean(matchedRow),
    isLockedOwner: Boolean(matchedRow),
  };
}

export async function resolveUserMembershipsAndAdmin(
  supabase: SupabaseClient,
  userId: string,
  email: string,
  options?: { autoBind?: boolean; displayName?: string }
): Promise<{ ok: true; data: ResolvedUserAuthDirectory } | { ok: false; error: string }> {
  const cleanEmail = normalizeEmail(email || "");
  const { data: adminRows, error: adminErr } = await supabase
    .from("app_admins")
    .select("id, email, user_id, display_name, is_locked_owner");

  if (adminErr) {
    return {
      ok: false,
      error: `Failed to verify admin directory: ${adminErr.message}`,
    };
  }

  const allSuperAdminEmails = [...BUILTIN_SUPER_ADMIN_EMAILS];
  const { matchedRow, isSuperAdmin, isLockedOwner } = matchesSuperAdminRow(
    (adminRows ?? []) as Array<{
      id?: string;
      email?: string | null;
      user_id?: string | null;
      display_name?: string | null;
      is_locked_owner?: boolean | null;
    }>,
    userId,
    cleanEmail
  );

  if (options?.autoBind && cleanEmail && userId) {
    if (matchedRow && !matchedRow.user_id) {
      if (matchedRow.id) {
        await supabase
          .from("app_admins")
          .update({ user_id: userId })
          .eq("id", matchedRow.id)
          .is("user_id", null);
      } else {
        await supabase
          .from("app_admins")
          .update({ user_id: userId })
          .ilike("email", cleanEmail)
          .is("user_id", null);
      }
    }

    await supabase
      .from("project_members")
      .update({ user_id: userId })
      .ilike("email", cleanEmail)
      .is("user_id", null);
  }

  const memberFilter = cleanEmail
    ? `user_id.eq.${userId},email.ilike.${cleanEmail}`
    : `user_id.eq.${userId}`;
  const runMembersQuery = (cols: string) => {
    const q = supabase.from("project_members").select(cols);
    return isSuperAdmin ? q : q.or(memberFilter);
  };

  let { data: memberRows, error: memberErr } = await runMembersQuery(
    "id, project_id, email, role, user_id, created_at_utc, is_suspended, suspended_at_utc, suspended_reason, suspended_by, last_seen_at_utc, last_seen_client"
  );

  if (memberErr && /is_suspended|last_seen|42703|does not exist/i.test(memberErr.message || "")) {
    const legacy = await runMembersQuery(
      "id, project_id, email, role, user_id, created_at_utc"
    );
    memberRows = legacy.data as typeof memberRows;
    memberErr = legacy.error;
  }

  if (memberErr) {
    return {
      ok: false,
      error: `Failed to verify project membership: ${memberErr.message}`,
    };
  }

  return {
    ok: true,
    data: {
      isSuperAdmin,
      isLockedOwner,
      allSuperAdminEmails,
      memberships: (memberRows ?? []) as unknown as UserMembershipRow[],
    },
  };
}

export function extractBearerToken(req: NextRequest): string {
  const auth = req.headers.get("authorization") || "";
  if (auth.toLowerCase().startsWith("bearer ")) {
    return auth.slice(7).trim();
  }
  return "";
}

export async function authenticateWebRequest(
  req: NextRequest,
  opts?: {
    projectId?: string;
    minRole?: MinimumProjectRole;
  }
): Promise<ServerAuthResult> {
  const supabase = createServiceSupabase();
  if (!supabase) {
    if (!isLocalDevFallbackAllowed()) {
      return {
        ok: false,
        status: 503,
        error: "Supabase authentication is not configured on this server.",
      };
    }
    return {
      ok: true,
      mode: "local_dev",
      user: {
        id: "local-dev-user",
        email: "local-dev@bim.local",
        displayName: "Local Dev Coordinator",
        provider: "email",
        providerLabel: "Local Dev",
        isSuperAdmin: true,
        isLockedOwner: false,
        projectRole: "TeamAdmin",
      },
    };
  }

  const token = extractBearerToken(req);
  if (!token) {
    return {
      ok: false,
      status: 401,
      error: "Authentication required (missing bearer token).",
    };
  }

  const { data: userData, error: userErr } = await supabase.auth.getUser(token);
  if (userErr || !userData.user) {
    return {
      ok: false,
      status: 401,
      error: userErr?.message ?? "Invalid or expired session token.",
    };
  }

  const user = userData.user;
  const email = normalizeEmail(user.email ?? "");
  const displayName = String(
    user.user_metadata?.bim_display_name ||
      user.user_metadata?.full_name ||
      user.user_metadata?.name ||
      email.split("@")[0] ||
      "BIM User"
  ).trim();
  const providerMeta = formatProviderLabel(String(user.app_metadata?.provider ?? "email"));

  const resolved = await resolveUserMembershipsAndAdmin(supabase, user.id, email);
  if (!resolved.ok) {
    return {
      ok: false,
      status: 502,
      error: resolved.error,
    };
  }

  const { isSuperAdmin, isLockedOwner, memberships } = resolved.data;
  const accountSusp = parseAccountSuspensionMetadata(
    user.app_metadata as Record<string, unknown> | undefined
  );

  if (accountSusp.accountSuspended && !isSuperAdmin) {
    return {
      ok: false,
      status: 403,
      error: accountSusp.suspendedReason
        ? `Your account has been suspended (${accountSusp.suspendedReason}).`
        : "Your account has been temporarily suspended by a Super Admin.",
    };
  }

  let projectRole: ProjectRole | null = null;
  const cleanProjectId = (opts?.projectId || "").trim();

  if (cleanProjectId && !isSuperAdmin) {
    const match = memberships.find((r) => String(r.project_id) === cleanProjectId);
    if (match?.is_suspended) {
      return {
        ok: false,
        status: 403,
        error: match.suspended_reason
          ? `Your access to this project has been suspended (${match.suspended_reason}).`
          : "Your access to this project has been temporarily suspended.",
      };
    }
    projectRole = (match?.role as ProjectRole | undefined) ?? null;

    if (!hasRequiredProjectRole(projectRole, false, opts?.minRole ?? "member")) {
      return {
        ok: false,
        status: 403,
        error:
          opts?.minRole === "admin"
            ? "TeamAdmin or SuperAdmin role is required for this operation."
            : "You do not have access permissions for this project.",
      };
    }
  }

  return {
    ok: true,
    mode: "supabase",
    user: {
      id: user.id,
      email,
      displayName,
      provider: providerMeta.provider,
      providerLabel: providerMeta.providerLabel,
      isSuperAdmin,
      isLockedOwner,
      projectRole: isSuperAdmin ? "TeamAdmin" : projectRole,
      accountSuspended: accountSusp.accountSuspended,
      suspendedReason: accountSusp.suspendedReason,
      suspendedAtUtc: accountSusp.suspendedAtUtc,
    },
  };
}
