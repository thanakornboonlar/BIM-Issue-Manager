import type { NextRequest } from "next/server";
import {
  getEffectiveSuperAdminEmails,
  normalizeEmail,
  type ProjectRole,
} from "./auth-rbac";
import { createServiceSupabase, isSupabaseConfigured } from "./supabase";

export type MinimumProjectRole = "member" | "writer" | "admin";

export interface AuthenticatedWebUser {
  id: string;
  email: string;
  displayName: string;
  isSuperAdmin: boolean;
  projectRole: ProjectRole | null;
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
  return role === "TeamAdmin" || role === "Assignee" || role === "Watcher";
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
        isSuperAdmin: true,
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

  const { data: adminRows, error: adminErr } = await supabase
    .from("app_admins")
    .select("email, user_id");
  if (adminErr) {
    return {
      ok: false,
      status: 502,
      error: `Failed to verify admin directory: ${adminErr.message}`,
    };
  }

  const dbAdminEmails = (adminRows ?? [])
    .map((r) => normalizeEmail(String(r.email ?? "")))
    .filter(Boolean);
  const allSuperAdmins = getEffectiveSuperAdminEmails(
    process.env.SUPER_ADMIN_EMAILS,
    dbAdminEmails
  );
  const isSuperAdmin =
    Boolean(email && allSuperAdmins.includes(email)) ||
    Boolean((adminRows ?? []).some((r) => r.user_id && r.user_id === user.id));

  let projectRole: ProjectRole | null = null;
  const cleanProjectId = (opts?.projectId || "").trim();

  if (cleanProjectId && !isSuperAdmin) {
    const memberFilter = email
      ? `user_id.eq.${user.id},email.ilike.${email}`
      : `user_id.eq.${user.id}`;
    const { data: memberRows, error: memberErr } = await supabase
      .from("project_members")
      .select("project_id, role")
      .or(memberFilter);

    if (memberErr) {
      return {
        ok: false,
        status: 502,
        error: `Failed to verify project membership: ${memberErr.message}`,
      };
    }

    const match = (memberRows ?? []).find(
      (r) => String(r.project_id) === cleanProjectId
    );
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
      isSuperAdmin,
      projectRole: isSuperAdmin ? "TeamAdmin" : projectRole,
    },
  };
}
