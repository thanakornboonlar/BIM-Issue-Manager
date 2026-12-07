import {
  createCipheriv,
  createDecipheriv,
  createHash,
  randomBytes,
  randomUUID,
} from "node:crypto";
import {
  formatProviderLabel,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseAccountSuspensionMetadata,
  type AuthProviderKind,
  type ProjectRole,
} from "./auth-rbac";
import type { NextRequest } from "next/server";
import {
  hasRequiredProjectRole,
  isLocalDevFallbackAllowed,
  resolveUserMembershipsAndAdmin,
  type MinimumProjectRole,
} from "./server-auth";
import { createServiceSupabase } from "./supabase";

export class DesktopAuthError extends Error {
  status: number;
  constructor(message: string, status = 500) {
    super(message);
    this.status = status;
  }
}

export interface DesktopProjectRoleSummary {
  projectId: string;
  role: ProjectRole;
  /** R7: project-level `project_members.is_suspended` (Local Dev rows may carry it inline). */
  isSuspended?: boolean;
}

export interface DesktopAuthUserProfile {
  id: string;
  email: string;
  displayName: string;
  provider: AuthProviderKind;
  providerLabel: string;
  isSuperAdmin: boolean;
  isLockedOwner: boolean;
  projectRoles: DesktopProjectRoleSummary[];
  /**
   * R7: projects where this member is suspended (`project_members.is_suspended`). Suspended
   * memberships are excluded from `projectRoles`; this list lets Cloud Sync answer an explicit 403.
   */
  suspendedProjectIds?: string[];
}

export interface DesktopSessionPreview {
  userCode: string;
  hostApp: string;
  machineName: string;
  windowsUser: string;
  status: "pending" | "approved" | "consumed" | "denied" | "expired";
  expiresAtUtc: string;
}

export type DesktopPollResult =
  | { status: "pending"; expiresAtUtc: string }
  | { status: "denied" }
  | { status: "expired" }
  | { status: "consumed" }
  | {
      status: "approved";
      desktopToken: string;
      expiresAtUtc: string;
      user: DesktopAuthUserProfile;
    };

export interface VerifiedDesktopTokenResult {
  tokenId: string;
  expiresAtUtc: string;
  user: DesktopAuthUserProfile;
}

interface LocalDesktopSessionRow {
  id: string;
  device_code_hash: string;
  user_code: string;
  host_app: string;
  machine_name: string;
  windows_user: string;
  status: "pending" | "approved" | "consumed" | "denied" | "expired";
  user_id?: string | null;
  email?: string | null;
  display_name?: string | null;
  provider?: string | null;
  is_super_admin: boolean;
  is_locked_owner: boolean;
  encrypted_handoff_token?: string | null;
  token_expires_at_utc?: string | null;
  created_at_utc: string;
  expires_at_utc: string;
  approved_at_utc?: string | null;
  consumed_at_utc?: string | null;
}

interface LocalDesktopTokenRow {
  id: string;
  user_id: string;
  email: string;
  display_name: string;
  provider: string;
  host_app: string;
  machine_name: string;
  windows_user: string;
  token_hash: string;
  token_prefix: string;
  is_revoked: boolean;
  created_at_utc: string;
  last_used_at_utc?: string | null;
  expires_at_utc: string;
  is_super_admin?: boolean;
  is_locked_owner?: boolean;
  project_roles?: DesktopProjectRoleSummary[];
}

const g = globalThis as unknown as {
  __bimDesktopAuthMem?: {
    sessions: LocalDesktopSessionRow[];
    tokens: LocalDesktopTokenRow[];
  };
};

function getMemStore() {
  if (!g.__bimDesktopAuthMem) {
    g.__bimDesktopAuthMem = {
      sessions: [],
      tokens: [],
    };
  }
  return g.__bimDesktopAuthMem;
}

const CODE_ALPHABET = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
const SESSION_TTL_MS = 10 * 60 * 1000;
const DESKTOP_TOKEN_TTL_MS = 90 * 24 * 60 * 60 * 1000;

function sha256Hex(raw: string): string {
  return createHash("sha256").update(raw, "utf8").digest("hex");
}

function getHandoffKey(): Buffer {
  const secret =
    process.env.SUPABASE_SERVICE_ROLE_KEY || "bim-local-dev-desktop-handoff";
  return createHash("sha256").update(`desktop-handoff:${secret}`, "utf8").digest();
}

function encryptHandoffToken(plainToken: string): string {
  const iv = randomBytes(12);
  const cipher = createCipheriv("aes-256-gcm", getHandoffKey(), iv);
  const encrypted = Buffer.concat([
    cipher.update(plainToken, "utf8"),
    cipher.final(),
  ]);
  const tag = cipher.getAuthTag();
  return `${iv.toString("base64")}.${tag.toString("base64")}.${encrypted.toString("base64")}`;
}

function decryptHandoffToken(payload: string): string {
  const parts = (payload || "").split(".");
  if (parts.length !== 3) {
    throw new DesktopAuthError("Invalid desktop handoff payload.", 500);
  }
  const iv = Buffer.from(parts[0], "base64");
  const tag = Buffer.from(parts[1], "base64");
  const ciphertext = Buffer.from(parts[2], "base64");
  const decipher = createDecipheriv("aes-256-gcm", getHandoffKey(), iv);
  decipher.setAuthTag(tag);
  return Buffer.concat([decipher.update(ciphertext), decipher.final()]).toString("utf8");
}

function generateUserCode(): string {
  const bytes = randomBytes(4);
  let suffix = "";
  for (let i = 0; i < 4; i++) {
    suffix += CODE_ALPHABET[bytes[i] % CODE_ALPHABET.length];
  }
  return `BIM-${suffix}`;
}

function normalizeUserCode(code: string): string {
  return (code || "").trim().toUpperCase();
}

function normalizeOrigin(origin: string): string {
  const fallback = "http://localhost:3000";
  const raw = (origin || "").trim();
  if (!raw) return fallback;
  return raw.replace(/\/+$/, "");
}

function assertSupabaseOrLocalDev() {
  const supabase = createServiceSupabase();
  if (supabase) return { mode: "supabase" as const, supabase };
  if (isLocalDevFallbackAllowed()) return { mode: "local_dev" as const, supabase: null };
  throw new DesktopAuthError(
    "Supabase service authentication is not configured on this server.",
    503
  );
}

export async function startDesktopAuthSession(input: {
  hostApp?: string;
  machineName?: string;
  windowsUser?: string;
  origin: string;
}): Promise<{
  deviceCode: string;
  userCode: string;
  verificationUrl: string;
  expiresAtUtc: string;
  pollIntervalSeconds: number;
}> {
  const backend = assertSupabaseOrLocalDev();
  const deviceCode = randomBytes(32).toString("hex");
  const deviceCodeHash = sha256Hex(deviceCode);
  const userCode = generateUserCode();
  const now = new Date();
  const expiresAtUtc = new Date(now.getTime() + SESSION_TTL_MS).toISOString();
  const hostApp = (input.hostApp || "Navisworks").trim().slice(0, 64) || "Navisworks";
  const machineName = (input.machineName || "").trim().slice(0, 128);
  const windowsUser = (input.windowsUser || "").trim().slice(0, 128);
  const verificationUrl = `${normalizeOrigin(input.origin)}/auth/desktop?code=${encodeURIComponent(userCode)}`;

  if (backend.mode === "local_dev") {
    const mem = getMemStore();
    mem.sessions.unshift({
      id: randomUUID(),
      device_code_hash: deviceCodeHash,
      user_code: userCode,
      host_app: hostApp,
      machine_name: machineName,
      windows_user: windowsUser,
      status: "pending",
      is_super_admin: false,
      is_locked_owner: false,
      created_at_utc: now.toISOString(),
      expires_at_utc: expiresAtUtc,
    });
    return {
      deviceCode,
      userCode,
      verificationUrl,
      expiresAtUtc,
      pollIntervalSeconds: 2,
    };
  }

  const { error } = await backend.supabase.from("desktop_auth_sessions").insert({
    device_code_hash: deviceCodeHash,
    user_code: userCode,
    host_app: hostApp,
    machine_name: machineName,
    windows_user: windowsUser,
    status: "pending",
    created_at_utc: now.toISOString(),
    expires_at_utc: expiresAtUtc,
  });

  if (error) {
    throw new DesktopAuthError(
      `Failed to start desktop auth session: ${error.message}`,
      502
    );
  }

  return {
    deviceCode,
    userCode,
    verificationUrl,
    expiresAtUtc,
    pollIntervalSeconds: 2,
  };
}

export async function previewDesktopAuthSession(
  rawUserCode: string,
  opts?: { nowMs?: number }
): Promise<DesktopSessionPreview | null> {
  const userCode = normalizeUserCode(rawUserCode);
  if (!userCode) return null;

  const backend = assertSupabaseOrLocalDev();
  const nowMs = typeof opts?.nowMs === "number" ? opts.nowMs : Date.now();

  if (backend.mode === "local_dev") {
    const mem = getMemStore();
    const row = mem.sessions.find((s) => s.user_code === userCode);
    if (!row) return null;
    if (
      (row.status === "pending" || row.status === "approved") &&
      Date.parse(row.expires_at_utc) <= nowMs
    ) {
      if (row.status === "approved" && row.encrypted_handoff_token) {
        try {
          const staleToken = decryptHandoffToken(row.encrypted_handoff_token);
          const staleHash = sha256Hex(staleToken);
          const tokRow = mem.tokens.find((t) => t.token_hash === staleHash);
          if (tokRow) tokRow.is_revoked = true;
        } catch {
          // ignore malformed local handoff payload
        }
        row.encrypted_handoff_token = null;
      }
      row.status = "expired";
    }
    return {
      userCode: row.user_code,
      hostApp: row.host_app,
      machineName: row.machine_name,
      windowsUser: row.windows_user,
      status: row.status,
      expiresAtUtc: row.expires_at_utc,
    };
  }

  const { data, error } = await backend.supabase
    .from("desktop_auth_sessions")
    .select(
      "id, user_code, host_app, machine_name, windows_user, status, expires_at_utc, encrypted_handoff_token"
    )
    .eq("user_code", userCode)
    .order("created_at_utc", { ascending: false })
    .limit(1);

  if (error) {
    throw new DesktopAuthError(
      `Failed to load desktop auth session: ${error.message}`,
      502
    );
  }

  const row = data?.[0];
  if (!row) return null;

  let status = row.status as DesktopSessionPreview["status"];
  if (
    (status === "pending" || status === "approved") &&
    Date.parse(String(row.expires_at_utc)) <= nowMs
  ) {
    const previousStatus = status;
    status = "expired";
    await backend.supabase
      .from("desktop_auth_sessions")
      .update({ status: "expired", encrypted_handoff_token: null })
      .eq("id", row.id)
      .eq("status", previousStatus);
    if (previousStatus === "approved" && row.encrypted_handoff_token) {
      try {
        const staleToken = decryptHandoffToken(String(row.encrypted_handoff_token));
        await backend.supabase
          .from("desktop_user_tokens")
          .update({ is_revoked: true })
          .eq("token_hash", sha256Hex(staleToken));
      } catch {
        // best-effort token revocation
      }
    }
  }

  return {
    userCode: String(row.user_code),
    hostApp: String(row.host_app || "Navisworks"),
    machineName: String(row.machine_name || ""),
    windowsUser: String(row.windows_user || ""),
    status,
    expiresAtUtc: String(row.expires_at_utc),
  };
}

export async function approveOrDenyDesktopAuthSession(input: {
  userCode: string;
  decision: "approve" | "deny";
  user: {
    id: string;
    email: string;
    displayName: string;
    provider?: AuthProviderKind;
    isSuperAdmin: boolean;
    isLockedOwner: boolean;
  };
}): Promise<{ ok: true; status: "approved" | "denied"; userCode: string }> {
  const userCode = normalizeUserCode(input.userCode);
  if (!userCode) {
    throw new DesktopAuthError("Desktop code is required.", 400);
  }

  const backend = assertSupabaseOrLocalDev();
  const now = new Date();
  const nowIso = now.toISOString();
  const tokenExpiresAtUtc = new Date(now.getTime() + DESKTOP_TOKEN_TTL_MS).toISOString();
  const cleanEmail = normalizeEmail(input.user.email);
  const provider = input.user.provider ?? "email";
  const isLockedOwner = isBuiltInSuperAdminEmail(cleanEmail);
  const isSuperAdmin = isLockedOwner;

  if (backend.mode === "local_dev") {
    const mem = getMemStore();
    const row = mem.sessions.find((s) => s.user_code === userCode);
    if (!row) {
      throw new DesktopAuthError("Desktop sign-in code not found.", 404);
    }
    if (row.status === "pending" && Date.parse(row.expires_at_utc) <= now.getTime()) {
      row.status = "expired";
    }
    if (row.status !== "pending") {
      throw new DesktopAuthError(
        `Desktop sign-in code is already ${row.status}. Please request a new code from Desktop.`,
        409
      );
    }

    if (input.decision === "deny") {
      row.status = "denied";
      row.user_id = input.user.id;
      row.email = cleanEmail;
      return { ok: true, status: "denied", userCode };
    }

    const rawToken = `bim_desk_${randomBytes(24).toString("hex")}`;
    const tokenHash = sha256Hex(rawToken);
    mem.tokens.push({
      id: randomUUID(),
      user_id: input.user.id,
      email: cleanEmail,
      display_name: input.user.displayName,
      provider,
      host_app: row.host_app,
      machine_name: row.machine_name,
      windows_user: row.windows_user,
      token_hash: tokenHash,
      token_prefix: rawToken.slice(0, 14),
      is_revoked: false,
      created_at_utc: nowIso,
      expires_at_utc: tokenExpiresAtUtc,
      is_super_admin: isSuperAdmin,
      is_locked_owner: isLockedOwner,
      project_roles: [],
    });

    row.status = "approved";
    row.approved_at_utc = nowIso;
    row.user_id = input.user.id;
    row.email = cleanEmail;
    row.display_name = input.user.displayName;
    row.provider = provider;
    row.is_super_admin = isSuperAdmin;
    row.is_locked_owner = isLockedOwner;
    row.encrypted_handoff_token = encryptHandoffToken(rawToken);
    row.token_expires_at_utc = tokenExpiresAtUtc;
    return { ok: true, status: "approved", userCode };
  }

  const { data: rows, error: fetchErr } = await backend.supabase
    .from("desktop_auth_sessions")
    .select("id, host_app, machine_name, windows_user, status, expires_at_utc")
    .eq("user_code", userCode)
    .order("created_at_utc", { ascending: false })
    .limit(1);

  if (fetchErr) {
    throw new DesktopAuthError(
      `Failed to verify desktop session: ${fetchErr.message}`,
      502
    );
  }

  const row = rows?.[0];
  if (!row) {
    throw new DesktopAuthError("Desktop sign-in code not found.", 404);
  }

  if (row.status === "pending" && Date.parse(String(row.expires_at_utc)) <= now.getTime()) {
    await backend.supabase
      .from("desktop_auth_sessions")
      .update({ status: "expired" })
      .eq("id", row.id)
      .eq("status", "pending");
    throw new DesktopAuthError(
      "Desktop sign-in code has expired. Please click Sign In again in Desktop.",
      409
    );
  }

  if (row.status !== "pending") {
    throw new DesktopAuthError(
      `Desktop sign-in code is already ${row.status}. Please request a new code from Desktop.`,
      409
    );
  }

  if (input.decision === "deny") {
    const { error: denyErr } = await backend.supabase
      .from("desktop_auth_sessions")
      .update({
        status: "denied",
        user_id: input.user.id,
        email: cleanEmail,
      })
      .eq("id", row.id)
      .eq("status", "pending");

    if (denyErr) {
      throw new DesktopAuthError(
        `Failed to deny desktop sign-in: ${denyErr.message}`,
        502
      );
    }
    return { ok: true, status: "denied", userCode };
  }

  const rawToken = `bim_desk_${randomBytes(24).toString("hex")}`;
  const tokenHash = sha256Hex(rawToken);
  const encryptedHandoff = encryptHandoffToken(rawToken);

  const { error: tokErr } = await backend.supabase
    .from("desktop_user_tokens")
    .insert({
      user_id: input.user.id,
      email: cleanEmail,
      display_name: input.user.displayName,
      provider,
      host_app: String(row.host_app || "Navisworks"),
      machine_name: String(row.machine_name || ""),
      windows_user: String(row.windows_user || ""),
      token_hash: tokenHash,
      token_prefix: rawToken.slice(0, 14),
      is_revoked: false,
      created_at_utc: nowIso,
      expires_at_utc: tokenExpiresAtUtc,
    });

  if (tokErr) {
    throw new DesktopAuthError(
      `Failed to issue desktop session token: ${tokErr.message}`,
      502
    );
  }

  const { data: updatedRows, error: appErr } = await backend.supabase
    .from("desktop_auth_sessions")
    .update({
      status: "approved",
      approved_at_utc: nowIso,
      user_id: input.user.id,
      email: cleanEmail,
      display_name: input.user.displayName,
      provider,
      is_super_admin: isSuperAdmin,
      is_locked_owner: isLockedOwner,
      encrypted_handoff_token: encryptedHandoff,
      token_expires_at_utc: tokenExpiresAtUtc,
    })
    .eq("id", row.id)
    .eq("status", "pending")
    .select("id");

  if (appErr) {
    await backend.supabase
      .from("desktop_user_tokens")
      .update({ is_revoked: true })
      .eq("token_hash", tokenHash);
    throw new DesktopAuthError(
      `Failed to approve desktop session: ${appErr.message}`,
      502
    );
  }

  if (!updatedRows || updatedRows.length === 0) {
    await backend.supabase
      .from("desktop_user_tokens")
      .update({ is_revoked: true })
      .eq("token_hash", tokenHash);
    throw new DesktopAuthError(
      "Desktop sign-in session was already processed.",
      409
    );
  }

  return { ok: true, status: "approved", userCode };
}

export async function pollDesktopAuthSession(
  rawDeviceCode: string,
  opts?: { nowMs?: number }
): Promise<DesktopPollResult> {
  const cleanCode = (rawDeviceCode || "").trim();
  if (!cleanCode) {
    throw new DesktopAuthError("deviceCode is required.", 400);
  }

  const backend = assertSupabaseOrLocalDev();
  const deviceCodeHash = sha256Hex(cleanCode);
  const nowMs = typeof opts?.nowMs === "number" ? opts.nowMs : Date.now();
  const nowIso = new Date(nowMs).toISOString();

  if (backend.mode === "local_dev") {
    const mem = getMemStore();
    const row = mem.sessions.find((s) => s.device_code_hash === deviceCodeHash);
    if (!row) return { status: "expired" };
    if (
      (row.status === "pending" || row.status === "approved") &&
      Date.parse(row.expires_at_utc) <= nowMs
    ) {
      if (row.status === "approved" && row.encrypted_handoff_token) {
        try {
          const staleToken = decryptHandoffToken(row.encrypted_handoff_token);
          const staleHash = sha256Hex(staleToken);
          const tokRow = mem.tokens.find((t) => t.token_hash === staleHash);
          if (tokRow) tokRow.is_revoked = true;
        } catch {
          // ignore malformed local handoff payload
        }
        row.encrypted_handoff_token = null;
      }
      row.status = "expired";
    }
    if (row.status === "pending") {
      return { status: "pending", expiresAtUtc: row.expires_at_utc };
    }
    if (row.status === "denied") return { status: "denied" };
    if (row.status === "expired") return { status: "expired" };
    if (row.status === "consumed") return { status: "consumed" };

    if (!row.encrypted_handoff_token) return { status: "consumed" };
    const plainToken = decryptHandoffToken(row.encrypted_handoff_token);
    row.status = "consumed";
    row.consumed_at_utc = nowIso;
    row.encrypted_handoff_token = null;

    const cleanEmail = normalizeEmail(row.email || "");
    const providerMeta = formatProviderLabel(row.provider || "email");
    const isLockedOwner = isBuiltInSuperAdminEmail(cleanEmail);
    const isSuperAdmin = isLockedOwner;

    return {
      status: "approved",
      desktopToken: plainToken,
      expiresAtUtc: row.token_expires_at_utc || nowIso,
      user: {
        id: row.user_id || "local-dev-user",
        email: cleanEmail,
        displayName: row.display_name || cleanEmail.split("@")[0] || "BIM User",
        provider: providerMeta.provider,
        providerLabel: providerMeta.providerLabel,
        isSuperAdmin,
        isLockedOwner,
        projectRoles: [],
      },
    };
  }

  const { data: rows, error: fetchErr } = await backend.supabase
    .from("desktop_auth_sessions")
    .select(
      "id, status, expires_at_utc, user_id, email, display_name, provider, is_super_admin, is_locked_owner, encrypted_handoff_token, token_expires_at_utc"
    )
    .eq("device_code_hash", deviceCodeHash)
    .limit(1);

  if (fetchErr) {
    throw new DesktopAuthError(
      `Failed to poll desktop auth session: ${fetchErr.message}`,
      502
    );
  }

  const row = rows?.[0];
  if (!row) return { status: "expired" };

  const currentStatus = String(row.status);
  if (currentStatus === "pending") {
    if (Date.parse(String(row.expires_at_utc)) <= nowMs) {
      await backend.supabase
        .from("desktop_auth_sessions")
        .update({ status: "expired" })
        .eq("id", row.id)
        .eq("status", "pending");
      return { status: "expired" };
    }
    return { status: "pending", expiresAtUtc: String(row.expires_at_utc) };
  }

  if (currentStatus === "denied") return { status: "denied" };
  if (currentStatus === "expired") return { status: "expired" };
  if (currentStatus === "consumed") return { status: "consumed" };
  if (currentStatus !== "approved" || !row.encrypted_handoff_token) {
    return { status: "consumed" };
  }

  if (Date.parse(String(row.expires_at_utc)) <= nowMs) {
    await backend.supabase
      .from("desktop_auth_sessions")
      .update({ status: "expired", encrypted_handoff_token: null })
      .eq("id", row.id)
      .eq("status", "approved");
    try {
      const staleToken = decryptHandoffToken(String(row.encrypted_handoff_token));
      await backend.supabase
        .from("desktop_user_tokens")
        .update({ is_revoked: true })
        .eq("token_hash", sha256Hex(staleToken));
    } catch {
      // best-effort token revocation
    }
    return { status: "expired" };
  }

  // Atomically consume the one-time handoff payload
  const { data: claimedRows, error: claimErr } = await backend.supabase
    .from("desktop_auth_sessions")
    .update({
      status: "consumed",
      consumed_at_utc: nowIso,
      encrypted_handoff_token: null,
    })
    .eq("id", row.id)
    .eq("status", "approved")
    .select("id");

  if (claimErr) {
    throw new DesktopAuthError(
      `Failed to consume desktop handoff token: ${claimErr.message}`,
      502
    );
  }

  if (!claimedRows || claimedRows.length === 0) {
    return { status: "consumed" };
  }

  const plainToken = decryptHandoffToken(String(row.encrypted_handoff_token));
  const cleanEmail = normalizeEmail(String(row.email || ""));
  const userId = String(row.user_id || "");
  const displayName = String(
    row.display_name || cleanEmail.split("@")[0] || "BIM User"
  );
  const providerMeta = formatProviderLabel(String(row.provider || "email"));

  const resolved = await resolveUserMembershipsAndAdmin(
    backend.supabase,
    userId,
    cleanEmail
  );
  if (!resolved.ok) {
    throw new DesktopAuthError(resolved.error, 502);
  }

  if (typeof backend.supabase.auth?.admin?.getUserById === "function") {
    let userLookup: { user?: { app_metadata?: unknown } | null } | null = null;
    let lookupError: { message?: string } | null = null;
    try {
      const res = await backend.supabase.auth.admin.getUserById(userId);
      userLookup = res.data;
      lookupError = res.error;
    } catch (err) {
      throw new DesktopAuthError(
        err instanceof Error ? `Failed to verify desktop account status: ${err.message}` : "Failed to verify desktop account status.",
        503
      );
    }
    if (lookupError || !userLookup?.user) {
      throw new DesktopAuthError(
        lookupError?.message ? `Failed to verify desktop account status: ${lookupError.message}` : "Failed to verify desktop account status.",
        503
      );
    }
    const susp = parseAccountSuspensionMetadata(
      userLookup.user.app_metadata as Record<string, unknown> | undefined
    );
    if (susp.accountSuspended && !resolved.data.isSuperAdmin) {
      try {
        await backend.supabase
          .from("desktop_user_tokens")
          .update({ is_revoked: true })
          .eq("token_hash", sha256Hex(plainToken));
      } catch {
        // best-effort token revocation
      }
      return { status: "denied" };
    }
  }

  return {
    status: "approved",
    desktopToken: plainToken,
    expiresAtUtc: String(row.token_expires_at_utc || nowIso),
    user: {
      id: userId,
      email: cleanEmail,
      displayName,
      provider: providerMeta.provider,
      providerLabel: providerMeta.providerLabel,
      isSuperAdmin: resolved.data.isSuperAdmin,
      isLockedOwner: resolved.data.isLockedOwner,
      projectRoles: resolved.data.memberships
        .filter((m) => !m.is_suspended)
        .map((m) => ({
          projectId: String(m.project_id),
          role: m.role,
        })),
      suspendedProjectIds: resolved.data.memberships
        .filter((m) => m.is_suspended)
        .map((m) => String(m.project_id)),
    },
  };
}

export async function verifyDesktopToken(
  rawToken: string
): Promise<VerifiedDesktopTokenResult | null> {
  const token = (rawToken || "").trim();
  if (!token || !token.startsWith("bim_desk_")) return null;

  const backend = assertSupabaseOrLocalDev();
  const tokenHash = sha256Hex(token);
  const nowIso = new Date().toISOString();
  const nowMs = Date.now();

  if (backend.mode === "local_dev") {
    const row = getMemStore().tokens.find((t) => t.token_hash === tokenHash);
    if (!row || row.is_revoked) return null;
    if (Date.parse(row.expires_at_utc) <= nowMs) return null;
    row.last_used_at_utc = nowIso;
    const providerMeta = formatProviderLabel(row.provider || "email");
    const cleanEmail = normalizeEmail(row.email);
    const isLockedOwner = isBuiltInSuperAdminEmail(cleanEmail);
    const isSuperAdmin = isLockedOwner;
    return {
      tokenId: row.id,
      expiresAtUtc: row.expires_at_utc,
      user: {
        id: row.user_id,
        email: cleanEmail,
        displayName: row.display_name || cleanEmail.split("@")[0] || "BIM User",
        provider: providerMeta.provider,
        providerLabel: providerMeta.providerLabel,
        isSuperAdmin,
        isLockedOwner,
        projectRoles: (row.project_roles ?? []).filter((r) => !r.isSuspended),
        suspendedProjectIds: (row.project_roles ?? [])
          .filter((r) => r.isSuspended)
          .map((r) => r.projectId),
      },
    };
  }

  const { data: rows, error } = await backend.supabase
    .from("desktop_user_tokens")
    .select(
      "id, user_id, email, display_name, provider, host_app, is_revoked, expires_at_utc"
    )
    .eq("token_hash", tokenHash)
    .limit(1);

  if (error) {
    throw new DesktopAuthError(
      `Failed to verify desktop token: ${error.message}`,
      502
    );
  }

  const row = rows?.[0];
  if (!row || row.is_revoked) return null;
  if (Date.parse(String(row.expires_at_utc)) <= nowMs) return null;

  await backend.supabase
    .from("desktop_user_tokens")
    .update({ last_used_at_utc: nowIso })
    .eq("id", row.id);

  const userId = String(row.user_id);
  const cleanEmail = normalizeEmail(String(row.email || ""));
  const displayName = String(
    row.display_name || cleanEmail.split("@")[0] || "BIM User"
  );
  const providerMeta = formatProviderLabel(String(row.provider || "email"));

  const resolved = await resolveUserMembershipsAndAdmin(
    backend.supabase,
    userId,
    cleanEmail
  );
  if (!resolved.ok) {
    throw new DesktopAuthError(resolved.error, 502);
  }

  // Block globally suspended accounts on Desktop Sync (fail-closed if lookup fails) & update last_seen presence best-effort
  const clientLabel = String(row.host_app || "Desktop").trim() || "Desktop";
  if (typeof backend.supabase.auth?.admin?.getUserById === "function") {
    let userLookup: { user?: { app_metadata?: unknown; user_metadata?: unknown } | null } | null = null;
    let lookupError: { message?: string } | null = null;
    try {
      const lookupRes = await backend.supabase.auth.admin.getUserById(userId);
      userLookup = lookupRes.data;
      lookupError = lookupRes.error;
    } catch (err) {
      throw new DesktopAuthError(
        err instanceof Error ? `Failed to verify desktop account status: ${err.message}` : "Failed to verify desktop account status.",
        503
      );
    }

    if (lookupError || !userLookup?.user) {
      throw new DesktopAuthError(
        lookupError?.message ? `Failed to verify desktop account status: ${lookupError.message}` : "Failed to verify desktop account status.",
        503
      );
    }

    const susp = parseAccountSuspensionMetadata(
      userLookup.user.app_metadata as Record<string, unknown> | undefined
    );
    if (susp.accountSuspended && !resolved.data.isSuperAdmin) {
      return null;
    }

    try {
      const curMeta =
        userLookup.user.user_metadata &&
        typeof userLookup.user.user_metadata === "object" &&
        !Array.isArray(userLookup.user.user_metadata)
          ? (userLookup.user.user_metadata as Record<string, unknown>)
          : {};
      const prevSeenMs =
        typeof curMeta.bim_last_seen_utc === "string"
          ? Date.parse(curMeta.bim_last_seen_utc)
          : 0;
      if (!prevSeenMs || nowMs - prevSeenMs >= 45_000) {
        await backend.supabase.auth.admin.updateUserById(userId, {
          user_metadata: {
            ...curMeta,
            bim_last_seen_utc: nowIso,
            bim_last_seen_client: clientLabel,
          },
        });
      }
    } catch {
      // non-fatal desktop presence update
    }
  }

  try {
    await backend.supabase
      .from("project_members")
      .update({ last_seen_at_utc: nowIso, last_seen_client: clientLabel })
      .eq("user_id", userId);
  } catch {
    // ignore if migration 010 columns are not applied yet
  }

  return {
    tokenId: String(row.id),
    expiresAtUtc: String(row.expires_at_utc),
    user: {
      id: userId,
      email: cleanEmail,
      displayName,
      provider: providerMeta.provider,
      providerLabel: providerMeta.providerLabel,
      isSuperAdmin: resolved.data.isSuperAdmin,
      isLockedOwner: resolved.data.isLockedOwner,
      projectRoles: resolved.data.memberships
        .filter((m) => !m.is_suspended)
        .map((m) => ({
          projectId: String(m.project_id),
          role: m.role,
        })),
      suspendedProjectIds: resolved.data.memberships
        .filter((m) => m.is_suspended)
        .map((m) => String(m.project_id)),
    },
  };
}

export async function revokeDesktopToken(rawToken: string): Promise<boolean> {
  const token = (rawToken || "").trim();
  if (!token || !token.startsWith("bim_desk_")) return false;

  const backend = assertSupabaseOrLocalDev();
  const tokenHash = sha256Hex(token);

  if (backend.mode === "local_dev") {
    const row = getMemStore().tokens.find((t) => t.token_hash === tokenHash);
    if (!row) return false;
    row.is_revoked = true;
    return true;
  }

  const { data, error } = await backend.supabase
    .from("desktop_user_tokens")
    .update({ is_revoked: true })
    .eq("token_hash", tokenHash)
    .select("id");

  if (error) {
    throw new DesktopAuthError(
      `Failed to revoke desktop token: ${error.message}`,
      502
    );
  }

  return Boolean(data && data.length > 0);
}

/** R7: true when the Desktop user's membership in `projectId` is suspended at project level. */
export function isDesktopProjectSuspended(
  user: Pick<DesktopAuthUserProfile, "projectRoles" | "suspendedProjectIds">,
  projectId: string
): boolean {
  const id = (projectId || "").trim();
  if (!id) return false;
  return (
    (user.suspendedProjectIds ?? []).includes(id) ||
    user.projectRoles.some((r) => r.projectId === id && Boolean(r.isSuspended))
  );
}

export type DesktopSyncAuthResult =
  | { ok: true; user: DesktopAuthUserProfile; verifiedActor: string }
  | { ok: false; status: number; error: string };

export async function authenticateDesktopSyncRequest(
  req: Pick<NextRequest, "headers">,
  opts: {
    projectId: string;
    minRole: MinimumProjectRole;
    desktopTokenOverride?: string;
    verifyDesktopTokenFn?: (token: string) => Promise<VerifiedDesktopTokenResult | null>;
  }
): Promise<DesktopSyncAuthResult> {
  const desktopToken = (
    typeof opts.desktopTokenOverride === "string"
      ? opts.desktopTokenOverride
      : req.headers.get("x-bim-desktop-token") || ""
  ).trim();

  if (!desktopToken) {
    return {
      ok: false,
      status: 401,
      error:
        "Desktop sign-in is required for Cloud Sync. Please sign in to your BIM account in Navisworks / Revit.",
    };
  }

  let verified: VerifiedDesktopTokenResult | null;
  try {
    const verifyFn = opts.verifyDesktopTokenFn ?? verifyDesktopToken;
    verified = await verifyFn(desktopToken);
  } catch (err) {
    if (err instanceof DesktopAuthError) {
      return { ok: false, status: err.status, error: err.message };
    }
    return {
      ok: false,
      status: 502,
      error:
        err instanceof Error
          ? err.message
          : "Failed to verify Desktop sign-in session.",
    };
  }

  if (!verified) {
    return {
      ok: false,
      status: 401,
      error:
        "Invalid, expired, or revoked Desktop sign-in session. Please sign in again.",
    };
  }

  const cleanProjectId = (opts.projectId || "").trim();
  if (
    cleanProjectId &&
    !verified.user.isSuperAdmin &&
    isDesktopProjectSuspended(verified.user, cleanProjectId)
  ) {
    // R7: explicit, consistent 403 for project-level suspension on every Desktop sync endpoint
    // (ping / pull / push / presign) instead of the generic "no access" fallback.
    return {
      ok: false,
      status: 403,
      error:
        "Your access to this project has been suspended by a Project Admin. Cloud Sync is blocked until your membership is restored.",
    };
  }
  const projectRole =
    verified.user.projectRoles.find(
      (r) => r.projectId === cleanProjectId && !r.isSuspended
    )?.role ?? null;

  if (
    !hasRequiredProjectRole(
      projectRole,
      verified.user.isSuperAdmin,
      opts.minRole
    )
  ) {
    return {
      ok: false,
      status: 403,
      error:
        opts.minRole === "admin"
          ? "TeamAdmin or SuperAdmin role is required for this Cloud Sync operation."
          : opts.minRole === "writer"
            ? "Assignee, TeamAdmin, or SuperAdmin permission is required to push Cloud Sync updates."
            : "You do not have access permissions for this project.",
    };
  }

  return {
    ok: true,
    user: verified.user,
    verifiedActor: verified.user.displayName || verified.user.email,
  };
}

export interface DesktopDeviceSummary {
  id: string;
  hostApp: string;
  machineName: string;
  windowsUser: string;
  tokenPrefix: string;
  isRevoked: boolean;
  isExpired: boolean;
  createdAtUtc: string;
  lastUsedAtUtc: string | null;
  expiresAtUtc: string;
}

function mapDesktopDeviceSummaryRow(row: {
  id: string;
  host_app?: string | null;
  machine_name?: string | null;
  windows_user?: string | null;
  token_prefix?: string | null;
  is_revoked?: boolean | null;
  created_at_utc?: string | null;
  last_used_at_utc?: string | null;
  expires_at_utc?: string | null;
}): DesktopDeviceSummary {
  const expiresAtUtc = String(row.expires_at_utc || "");
  const expiresMs = Date.parse(expiresAtUtc);
  const isExpired = !Number.isFinite(expiresMs) || expiresMs <= Date.now();
  return {
    id: String(row.id),
    hostApp: String(row.host_app || "Navisworks"),
    machineName: String(row.machine_name || ""),
    windowsUser: String(row.windows_user || ""),
    tokenPrefix: String(row.token_prefix || ""),
    isRevoked: Boolean(row.is_revoked),
    isExpired,
    createdAtUtc: String(row.created_at_utc || ""),
    lastUsedAtUtc: row.last_used_at_utc ? String(row.last_used_at_utc) : null,
    expiresAtUtc,
  };
}

export async function listUserDesktopTokens(
  userId: string
): Promise<DesktopDeviceSummary[]> {
  const cleanUserId = (userId || "").trim();
  if (!cleanUserId) return [];

  const backend = assertSupabaseOrLocalDev();

  if (backend.mode === "local_dev") {
    return getMemStore()
      .tokens.filter((t) => t.user_id === cleanUserId)
      .slice()
      .sort((a, b) => {
        const ta = a.last_used_at_utc || a.created_at_utc || "";
        const tb = b.last_used_at_utc || b.created_at_utc || "";
        return tb.localeCompare(ta);
      })
      .slice(0, 50)
      .map(mapDesktopDeviceSummaryRow);
  }

  const { data, error } = await backend.supabase
    .from("desktop_user_tokens")
    .select(
      "id, host_app, machine_name, windows_user, token_prefix, is_revoked, created_at_utc, last_used_at_utc, expires_at_utc"
    )
    .eq("user_id", cleanUserId)
    .order("created_at_utc", { ascending: false })
    .limit(50);

  if (error) {
    throw new DesktopAuthError(
      `Failed to list user desktop tokens: ${error.message}`,
      502
    );
  }

  return (data ?? []).map(mapDesktopDeviceSummaryRow);
}

export async function revokeDesktopTokenById(
  userId: string,
  tokenId: string
): Promise<boolean> {
  const cleanUserId = (userId || "").trim();
  const cleanTokenId = (tokenId || "").trim();
  if (!cleanUserId || !cleanTokenId) return false;

  const backend = assertSupabaseOrLocalDev();

  if (backend.mode === "local_dev") {
    const row = getMemStore().tokens.find(
      (t) => t.id === cleanTokenId && t.user_id === cleanUserId
    );
    if (!row) return false;
    row.is_revoked = true;
    return true;
  }

  const { data, error } = await backend.supabase
    .from("desktop_user_tokens")
    .update({ is_revoked: true })
    .eq("id", cleanTokenId)
    .eq("user_id", cleanUserId)
    .select("id");

  if (error) {
    throw new DesktopAuthError(
      `Failed to revoke desktop token: ${error.message}`,
      502
    );
  }

  return Boolean(data && data.length > 0);
}

export async function revokeAllUserDesktopTokens(
  userId: string
): Promise<number> {
  const cleanUserId = (userId || "").trim();
  if (!cleanUserId) return 0;

  const backend = assertSupabaseOrLocalDev();

  if (backend.mode === "local_dev") {
    let count = 0;
    for (const row of getMemStore().tokens) {
      if (row.user_id === cleanUserId && !row.is_revoked) {
        row.is_revoked = true;
        count++;
      }
    }
    return count;
  }

  const { data, error } = await backend.supabase
    .from("desktop_user_tokens")
    .update({ is_revoked: true })
    .eq("user_id", cleanUserId)
    .eq("is_revoked", false)
    .select("id");

  if (error) {
    throw new DesktopAuthError(
      `Failed to revoke all desktop tokens: ${error.message}`,
      502
    );
  }

  return (data ?? []).length;
}
