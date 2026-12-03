import type { SupabaseClient } from "@supabase/supabase-js";
import type { NextRequest } from "next/server";
import {
  formatProviderLabel,
  getEffectiveSuperAdminEmails,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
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
}

export interface UserMembershipRow {
  id: string;
  project_id: string;
  email: string;
  role: ProjectRole;
  user_id?: string | null;
  created_at_utc?: string;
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

export async function resolveUserMembershipsAndAdmin(
  supabase: SupabaseClient,
  userId: string,
  email: string,
  options?: { autoBind?: boolean; displayName?: string }
): Promise<{ ok: true; data: ResolvedUserAuthDirectory } | { ok: false; error: string }> {
  const cleanEmail = normalizeEmail(email || "");
  const { data: adminRows, error: adminErr } = await supabase
    .from("app_admins")
    .select("id, email, user_id, display_name");

  if (adminErr) {
    return {
      ok: false,
      error: `Failed to verify admin directory: ${adminErr.message}`,
    };
  }

  const dbAdminEmails = (adminRows ?? [])
    .map((r) => normalizeEmail(String(r.email ?? "")))
    .filter(Boolean);
  const allSuperAdminEmails = getEffectiveSuperAdminEmails(
    process.env.SUPER_ADMIN_EMAILS,
    dbAdminEmails
  );
  const isLockedOwner = Boolean(cleanEmail && isBuiltInSuperAdminEmail(cleanEmail));
  const isSuperAdmin =
    isLockedOwner ||
    Boolean(cleanEmail && allSuperAdminEmails.includes(cleanEmail)) ||
    Boolean((adminRows ?? []).some((r) => r.user_id && r.user_id === userId));

  if (options?.autoBind && cleanEmail && userId) {
    if (isSuperAdmin) {
      await supabase.from("app_admins").upsert(
        {
          email: cleanEmail,
          user_id: userId,
          display_name: options.displayName || cleanEmail.split("@")[0] || "BIM Admin",
        },
        { onConflict: "email" }
      );
    } else {
      await supabase
        .from("app_admins")
        .update({ user_id: userId })
        .ilike("email", cleanEmail)
        .is("user_id", null);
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
  const membersQuery = supabase
    .from("project_members")
    .select("id, project_id, email, role, user_id, created_at_utc");

  const { data: memberRows, error: memberErr } = isSuperAdmin
    ? await membersQuery
    : await membersQuery.or(memberFilter);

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
      memberships: (memberRows ?? []) as UserMembershipRow[],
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

  let projectRole: ProjectRole | null = null;
  const cleanProjectId = (opts?.projectId || "").trim();

  if (cleanProjectId && !isSuperAdmin) {
    const match = memberships.find((r) => String(r.project_id) === cleanProjectId);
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
    },
  };
}
