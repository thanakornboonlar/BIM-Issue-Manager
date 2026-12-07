export type AuthProviderKind = "google" | "azure" | "email" | "demo";
export type ProjectRole = "TeamAdmin" | "Assignee" | "Watcher";
export type EffectiveRole = "SuperAdmin" | ProjectRole | "GuestReadOnly";
export type AvatarToneId = "brand" | "teal" | "emerald" | "slate";
export type MemberSuspendScope = "none" | "project" | "global";
export type MemberPresenceState =
  | "online"
  | "active"
  | "invited"
  | "suspended_project"
  | "suspended_global";

export const ONLINE_PRESENCE_WINDOW_MS = 5 * 60 * 1000;

export const AVATAR_TONE_HEX: Record<AvatarToneId, string> = {
  brand: "#0369A1",
  teal: "#0E7490",
  emerald: "#15803D",
  slate: "#334155",
};

export interface UserNotificationPrefs {
  mentions: boolean;
  assigned: boolean;
  statusChanges: boolean;
}

export const DEFAULT_USER_NOTIF_PREFS: UserNotificationPrefs = {
  mentions: true,
  assigned: true,
  statusChanges: true,
};

export const USER_JOB_ROLE_OPTIONS = [
  "BIM Manager",
  "BIM Coordinator",
  "MEP Engineer",
  "Structural Engineer",
  "Architect",
  "Site Engineer",
  "Project Manager",
  "QA/QC",
] as const;

export interface AuthUserSession {
  id: string;
  email: string;
  displayName: string;
  provider: AuthProviderKind;
  providerLabel: string;
  isSuperAdmin: boolean;
  isLockedOwner?: boolean;
  isDemo?: boolean;
  jobRole?: string;
  company?: string;
  avatarTone?: AvatarToneId;
  defaultLang?: "th" | "en";
  notifPrefs?: UserNotificationPrefs;
  accountSuspended?: boolean;
  suspendedAtUtc?: string | null;
  suspendedReason?: string;
  suspendedBy?: string;
}

export interface ProjectMemberRecord {
  id: string;
  projectId: string;
  email: string;
  displayName: string;
  profileDisplayName?: string;
  directoryRole?: string;
  department?: string;
  disciplineCode?: string;
  company?: string;
  avatarTone?: AvatarToneId;
  defaultLang?: "th" | "en";
  notifPrefs?: UserNotificationPrefs;
  providerHint: string;
  role: ProjectRole;
  status: "Active" | "Invited";
  userId?: string | null;
  isSuspended?: boolean;
  accountSuspended?: boolean;
  suspendScope?: MemberSuspendScope;
  suspendedAtUtc?: string | null;
  suspendedReason?: string;
  suspendedBy?: string;
  lastSeenAtUtc?: string | null;
  lastSeenClient?: string;
}

export interface TeamMemberProfileEntry {
  displayName: string;
  email: string;
  role: string;
  department: string;
  disciplineCode: string;
  isAdmin: boolean;
}

export interface GuestShareLinkRecord {
  id: string;
  projectId: string;
  buildingId?: string | null;
  token: string;
  label: string;
  expiresAtUtc: string;
  isActive: boolean;
}

export interface LocalPreviewPersona {
  id: string;
  displayName: string;
  email: string;
  provider: AuthProviderKind;
  providerLabel: string;
  domainNote: string;
  isSuperAdmin: boolean;
  defaultRoleBadge: string;
}

export const BUILTIN_SUPER_ADMIN_EMAILS = [
  "thanakorn.boonlar@gmail.com",
  "bol1.2@hotmail.com",
  "thanakbo@cn-thai.co.th",
] as const;

export function normalizeEmail(email: string): string {
  return email.trim().toLowerCase();
}

export function isBuiltInSuperAdminEmail(email: string): boolean {
  const clean = normalizeEmail(email);
  return BUILTIN_SUPER_ADMIN_EMAILS.some((e) => e === clean);
}

export function isLockedOwnerSuperAdmin(email: string): boolean {
  return isBuiltInSuperAdminEmail(email);
}

export function formatProviderLabel(providerRaw: string): {
  provider: AuthProviderKind;
  providerLabel: string;
} {
  const clean = (providerRaw || "").trim().toLowerCase();
  if (clean === "azure") {
    return { provider: "azure", providerLabel: "Microsoft / M365" };
  }
  if (clean === "email") {
    return { provider: "email", providerLabel: "Email OTP" };
  }
  if (clean === "demo") {
    return { provider: "demo", providerLabel: "Demo" };
  }
  return { provider: "google", providerLabel: "Google / Gmail" };
}

export function parseSuperAdminEmails(raw?: string): string[] {
  if (!raw) return [];
  const seen = new Set<string>();
  const out: string[] = [];
  for (const part of raw.split(/[,;\n\r]+/)) {
    const clean = normalizeEmail(part);
    if (!clean || !clean.includes("@") || seen.has(clean)) continue;
    seen.add(clean);
    out.push(clean);
  }
  return out;
}

export function getEffectiveSuperAdminEmails(_envRaw?: string, _dbEmails?: string[]): string[] {
  return [...BUILTIN_SUPER_ADMIN_EMAILS];
}

export function inferEmailProviderHint(
  email: string
): "Google" | "Microsoft" | "Corporate (Google / M365)" {
  const lower = normalizeEmail(email);
  if (lower.endsWith("@gmail.com") || lower.endsWith("@googlemail.com")) {
    return "Google";
  }
  if (
    lower.endsWith("@outlook.com") ||
    lower.endsWith("@hotmail.com") ||
    lower.endsWith("@live.com") ||
    lower.endsWith("@msn.com")
  ) {
    return "Microsoft";
  }
  return "Corporate (Google / M365)";
}

export function getInitials(nameOrEmail: string): string {
  const clean = nameOrEmail.trim();
  if (!clean) return "U";
  const words = clean.split(/[\s.@_-]+/).filter(Boolean);
  if (words.length >= 2) {
    return (words[0][0] + words[1][0]).toUpperCase();
  }
  return clean.slice(0, 2).toUpperCase();
}

export interface ParsedUserProfileMetadata {
  displayName?: string;
  jobRole?: string;
  company?: string;
  avatarTone: AvatarToneId;
  defaultLang: "th" | "en";
  notifPrefs: UserNotificationPrefs;
}

const VALID_AVATAR_TONES = new Set<string>(["brand", "teal", "emerald", "slate"]);

function clampString(val: unknown, maxLen: number): string {
  if (typeof val !== "string") return "";
  return val.trim().slice(0, maxLen);
}

function parseNotifPrefs(raw: unknown): UserNotificationPrefs {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) {
    return { ...DEFAULT_USER_NOTIF_PREFS };
  }
  const obj = raw as Record<string, unknown>;
  return {
    mentions: typeof obj.mentions === "boolean" ? obj.mentions : true,
    assigned: typeof obj.assigned === "boolean" ? obj.assigned : true,
    statusChanges: typeof obj.statusChanges === "boolean" ? obj.statusChanges : true,
  };
}

export function parseUserProfileMetadata(
  raw?: Record<string, unknown> | null
): ParsedUserProfileMetadata {
  const meta = raw && typeof raw === "object" && !Array.isArray(raw) ? raw : {};
  const rawName = clampString(
    meta.bim_display_name ?? meta.full_name ?? meta.name ?? meta.displayName,
    80
  );
  const jobRole = clampString(meta.job_role ?? meta.jobRole, 80);
  const company = clampString(meta.company, 120);
  const rawTone = clampString(meta.avatar_tone ?? meta.avatarTone, 20).toLowerCase();
  const avatarTone: AvatarToneId = VALID_AVATAR_TONES.has(rawTone)
    ? (rawTone as AvatarToneId)
    : "brand";
  const rawLang = clampString(meta.default_lang ?? meta.defaultLang, 8).toLowerCase();
  const defaultLang: "th" | "en" = rawLang === "en" ? "en" : "th";
  const notifPrefs = parseNotifPrefs(meta.notif_prefs ?? meta.notifPrefs);

  return {
    displayName: rawName || undefined,
    jobRole: jobRole || undefined,
    company: company || undefined,
    avatarTone,
    defaultLang,
    notifPrefs,
  };
}

export interface SanitizedProfilePatchPayload {
  displayName: string;
  jobRole: string;
  company: string;
  avatarTone: AvatarToneId;
  defaultLang: "th" | "en";
  notifPrefs: UserNotificationPrefs;
}

export function sanitizeProfilePatchInput(
  body: unknown
): { ok: true; data: SanitizedProfilePatchPayload } | { ok: false; error: string } {
  if (!body || typeof body !== "object" || Array.isArray(body)) {
    return { ok: false, error: "Invalid request payload." };
  }
  const obj = body as Record<string, unknown>;
  const displayName = clampString(obj.displayName ?? obj.full_name, 80);
  if (!displayName || displayName.length < 2) {
    return { ok: false, error: "Display name is required (2-80 characters)." };
  }

  const parsed = parseUserProfileMetadata({
    full_name: displayName,
    job_role: obj.jobRole ?? obj.job_role,
    company: obj.company,
    avatar_tone: obj.avatarTone ?? obj.avatar_tone,
    default_lang: obj.defaultLang ?? obj.default_lang,
    notif_prefs: obj.notifPrefs ?? obj.notif_prefs,
  });

  return {
    ok: true,
    data: {
      displayName,
      jobRole: parsed.jobRole ?? "",
      company: parsed.company ?? "",
      avatarTone: parsed.avatarTone,
      defaultLang: parsed.defaultLang,
      notifPrefs: parsed.notifPrefs,
    },
  };
}

export interface ParsedAccountSuspensionMetadata {
  accountSuspended: boolean;
  suspendedAtUtc: string | null;
  suspendedReason: string;
  suspendedBy: string;
}

export function parseAccountSuspensionMetadata(
  appMeta?: Record<string, unknown> | null
): ParsedAccountSuspensionMetadata {
  const meta =
    appMeta && typeof appMeta === "object" && !Array.isArray(appMeta) ? appMeta : {};
  const accountSuspended = meta.bim_account_suspended === true;
  const rawAt =
    typeof meta.bim_account_suspended_at === "string"
      ? meta.bim_account_suspended_at.trim()
      : "";
  const suspendedAtUtc = rawAt && Number.isFinite(Date.parse(rawAt)) ? rawAt : null;
  const suspendedReason = clampString(meta.bim_account_suspended_reason, 240);
  const suspendedBy = clampString(meta.bim_account_suspended_by, 120);
  return {
    accountSuspended,
    suspendedAtUtc,
    suspendedReason,
    suspendedBy,
  };
}

export interface ParsedPresenceMetadata {
  lastSeenAtUtc: string | null;
  lastSeenClient: string;
}

export function parsePresenceMetadata(
  userMeta?: Record<string, unknown> | null
): ParsedPresenceMetadata {
  const meta =
    userMeta && typeof userMeta === "object" && !Array.isArray(userMeta) ? userMeta : {};
  const rawAt =
    typeof meta.bim_last_seen_utc === "string" ? meta.bim_last_seen_utc.trim() : "";
  const lastSeenAtUtc = rawAt && Number.isFinite(Date.parse(rawAt)) ? rawAt : null;
  const lastSeenClient = clampString(meta.bim_last_seen_client, 48);
  return { lastSeenAtUtc, lastSeenClient };
}

export function resolveMemberPresenceState(
  member: Pick<
    ProjectMemberRecord,
    "status" | "userId" | "isSuspended" | "accountSuspended" | "suspendScope" | "lastSeenAtUtc"
  >,
  nowMs = Date.now()
): MemberPresenceState {
  if (member.suspendScope === "global" || member.accountSuspended) {
    return "suspended_global";
  }
  if (member.suspendScope === "project" || member.isSuspended) {
    return "suspended_project";
  }
  const hasSignedIn = member.status === "Active" || Boolean(member.userId);
  if (!hasSignedIn) {
    return "invited";
  }
  if (member.lastSeenAtUtc) {
    const parsed = Date.parse(member.lastSeenAtUtc);
    if (Number.isFinite(parsed) && nowMs - parsed <= ONLINE_PRESENCE_WINDOW_MS && nowMs - parsed >= -60_000) {
      return "online";
    }
  }
  return "active";
}

export function formatLastSeenRelative(
  lastSeenAtUtc: string | null | undefined,
  lang: "th" | "en",
  nowMs = Date.now()
): string {
  const isTH = lang === "th";
  if (!lastSeenAtUtc) {
    return isTH ? "ยังไม่เคยบันทึกเวลาใช้งาน" : "No activity recorded yet";
  }
  const ts = Date.parse(lastSeenAtUtc);
  if (!Number.isFinite(ts)) {
    return isTH ? "ยังไม่เคยบันทึกเวลาใช้งาน" : "No activity recorded yet";
  }
  const diffMs = Math.max(0, nowMs - ts);
  if (diffMs <= ONLINE_PRESENCE_WINDOW_MS) {
    return isTH ? "กำลังใช้งานอยู่ตอนนี้" : "Active now";
  }
  const mins = Math.floor(diffMs / 60_000);
  if (mins < 60) {
    return isTH ? `ใช้งานล่าสุด ${mins} นาทีที่แล้ว` : `Last seen ${mins}m ago`;
  }
  const hrs = Math.floor(mins / 60);
  if (hrs < 24) {
    return isTH ? `ใช้งานล่าสุด ${hrs} ชม. ที่แล้ว` : `Last seen ${hrs}h ago`;
  }
  const days = Math.floor(hrs / 24);
  if (days < 30) {
    return isTH ? `ใช้งานล่าสุด ${days} วันที่แล้ว` : `Last seen ${days}d ago`;
  }
  return new Date(ts).toISOString().slice(0, 10);
}

export function resolveUserProjectRole(
  user: AuthUserSession | null,
  projectId: string,
  members: ProjectMemberRecord[]
): "SuperAdmin" | ProjectRole | null {
  if (!user) return null;
  if (user.isSuperAdmin) return "SuperAdmin";
  if (user.accountSuspended) return null;
  const email = normalizeEmail(user.email);
  const match = members.find(
    (m) =>
      m.projectId === projectId &&
      !m.isSuspended &&
      m.suspendScope !== "project" &&
      m.suspendScope !== "global" &&
      !m.accountSuspended &&
      ((m.userId && user.id && m.userId === user.id) || (email && normalizeEmail(m.email) === email))
  );
  return match ? match.role : null;
}

/**
 * Option A: Only Global Super Admins may create new Projects.
 */
export function canCreateProject(user: AuthUserSession | null): boolean {
  return Boolean(user?.isSuperAdmin);
}

/**
 * Option A: Only Global Super Admins may delete existing Projects.
 */
export function canDeleteProject(user: AuthUserSession | null): boolean {
  return Boolean(user?.isSuperAdmin);
}

export function canManageProjectMembers(
  user: AuthUserSession | null,
  projectId: string,
  members: ProjectMemberRecord[]
): boolean {
  const role = resolveUserProjectRole(user, projectId, members);
  return role === "SuperAdmin" || role === "TeamAdmin";
}

export function canManageBuildingsOrModels(
  user: AuthUserSession | null,
  projectId: string,
  members: ProjectMemberRecord[]
): boolean {
  const role = resolveUserProjectRole(user, projectId, members);
  return role === "SuperAdmin" || role === "TeamAdmin";
}

export function canEditProjectContent(
  user: AuthUserSession | null,
  projectId: string,
  members: ProjectMemberRecord[]
): boolean {
  const role = resolveUserProjectRole(user, projectId, members);
  return role === "SuperAdmin" || role === "TeamAdmin" || role === "Assignee";
}

export function isSuperAdminEmail(
  email: string,
  extraSuperAdminEmails?: readonly string[]
): boolean {
  const clean = normalizeEmail(email);
  if (!clean) return false;
  if (isBuiltInSuperAdminEmail(clean)) return true;
  return (extraSuperAdminEmails ?? []).some((em) => normalizeEmail(em) === clean);
}

export function canModifyTargetMember(
  actor: Pick<AuthUserSession, "id" | "email" | "isSuperAdmin"> | null | undefined,
  projectId: string,
  members: ProjectMemberRecord[],
  targetEmail: string,
  extraSuperAdminEmails?: readonly string[]
): { allowed: boolean; isTargetSuperAdmin: boolean; reason?: string } {
  const isTargetSuperAdmin = isSuperAdminEmail(targetEmail, extraSuperAdminEmails);
  if (!actor) {
    return { allowed: false, isTargetSuperAdmin, reason: "Authentication required." };
  }
  if (!canManageProjectMembers(actor as AuthUserSession, projectId, members)) {
    return {
      allowed: false,
      isTargetSuperAdmin,
      reason: "TeamAdmin or SuperAdmin role is required.",
    };
  }
  if (!actor.isSuperAdmin && isTargetSuperAdmin) {
    return {
      allowed: false,
      isTargetSuperAdmin: true,
      reason: "TeamAdmin cannot modify role, remove, or edit the profile of a Super Admin.",
    };
  }
  return { allowed: true, isTargetSuperAdmin };
}

export function canRemoveOrDemoteMember(
  members: ProjectMemberRecord[],
  targetMemberId: string,
  nextRole?: ProjectRole,
  actor?: Pick<AuthUserSession, "id" | "email" | "isSuperAdmin"> | null,
  extraSuperAdminEmails?: readonly string[]
): { allowed: boolean; reason?: string } {
  const target = members.find((m) => m.id === targetMemberId);
  if (!target) return { allowed: false, reason: "Member not found." };

  if (actor && !actor.isSuperAdmin && isSuperAdminEmail(target.email, extraSuperAdminEmails)) {
    return {
      allowed: false,
      reason: "TeamAdmin cannot change role or remove a Super Admin.",
    };
  }

  if (target.role !== "TeamAdmin") return { allowed: true };
  if (nextRole === "TeamAdmin") return { allowed: true };

  const otherAdmins = members.filter(
    (m) =>
      m.projectId === target.projectId &&
      m.role === "TeamAdmin" &&
      !m.isSuspended &&
      m.suspendScope !== "project" &&
      m.suspendScope !== "global" &&
      m.id !== target.id
  );
  if (otherAdmins.length === 0) {
    return {
      allowed: false,
      reason: "Cannot remove or demote the last TeamAdmin of a project.",
    };
  }
  return { allowed: true };
}

export function canChangeMemberSuspension(
  actor: Pick<AuthUserSession, "id" | "email" | "isSuperAdmin"> | null | undefined,
  projectId: string,
  members: ProjectMemberRecord[],
  targetEmail: string,
  targetCurrentScope: MemberSuspendScope,
  requestedScope: MemberSuspendScope,
  extraSuperAdminEmails?: readonly string[]
): { allowed: boolean; reason?: string } {
  const base = canModifyTargetMember(
    actor,
    projectId,
    members,
    targetEmail,
    extraSuperAdminEmails
  );
  if (!base.allowed) {
    return { allowed: false, reason: base.reason };
  }
  if (!actor) {
    return { allowed: false, reason: "Authentication required." };
  }
  if (requestedScope === "global" && !actor.isSuperAdmin) {
    return {
      allowed: false,
      reason: "Only Super Admin can suspend an entire account globally.",
    };
  }
  if (targetCurrentScope === "global" && requestedScope !== "global" && !actor.isSuperAdmin) {
    return {
      allowed: false,
      reason: "Only Super Admin can reactivate a globally suspended account.",
    };
  }

  // Prevent locking out the last active TeamAdmin of the project
  if (requestedScope !== "none") {
    const cleanTarget = normalizeEmail(targetEmail);
    const targetRow = members.find(
      (m) => m.projectId === projectId && normalizeEmail(m.email) === cleanTarget
    );
    if (targetRow && targetRow.role === "TeamAdmin" && !targetRow.isSuspended) {
      const otherActiveAdmins = members.filter(
        (m) =>
          m.projectId === projectId &&
          m.role === "TeamAdmin" &&
          !m.isSuspended &&
          m.suspendScope !== "project" &&
          m.suspendScope !== "global" &&
          m.id !== targetRow.id
      );
      if (otherActiveAdmins.length === 0) {
        return {
          allowed: false,
          reason: "Cannot suspend the last active TeamAdmin of a project.",
        };
      }
    }
  }

  return { allowed: true };
}

export function canRemoveSuperAdmin(
  _superAdminEmails: string[],
  _targetEmail: string
): { allowed: boolean; reason?: string } {
  return {
    allowed: false,
    reason: "System Owner Super Admin is permanently locked and cannot be removed.",
  };
}

export function canEditOtherMemberProfile(
  user: Pick<AuthUserSession, "id" | "email" | "isSuperAdmin"> | null | undefined,
  opts?: {
    projectId: string;
    members: ProjectMemberRecord[];
    targetEmail: string;
    superAdminEmails?: readonly string[];
  }
): boolean {
  if (!opts) return Boolean(user?.isSuperAdmin);
  return canModifyTargetMember(
    user,
    opts.projectId,
    opts.members,
    opts.targetEmail,
    opts.superAdminEmails
  ).allowed;
}

export function upsertTeamMemberProfile(
  list: readonly TeamMemberProfileEntry[],
  patch: {
    email: string;
    displayName: string;
    jobRole?: string;
    company?: string;
    isAdmin?: boolean;
  }
): TeamMemberProfileEntry[] {
  const cleanEmail = normalizeEmail(patch.email);
  const cleanName = patch.displayName.trim();
  const cleanRole = (patch.jobRole ?? "").trim();
  const cleanCompany = (patch.company ?? "").trim();
  if (!cleanEmail || !cleanName) return [...list];

  let found = false;
  const updated = list.map((item) => {
    if (normalizeEmail(item.email) !== cleanEmail) return item;
    found = true;
    return {
      ...item,
      email: cleanEmail,
      displayName: cleanName,
      role: cleanRole || item.role || "BIM Member",
      department: cleanCompany || item.department || "",
      ...(typeof patch.isAdmin === "boolean" ? { isAdmin: patch.isAdmin } : {}),
    };
  });

  if (!found) {
    updated.push({
      displayName: cleanName,
      email: cleanEmail,
      role: cleanRole || "BIM Member",
      department: cleanCompany,
      disciplineCode: "BIM",
      isAdmin: Boolean(patch.isAdmin),
    });
  }

  return updated;
}

/**
 * Normalizes the `team_members_json` payload (project snapshot or `.bimsync` team directory) into
 * the canonical `TeamMemberProfileEntry` list used when profiles are saved back into the project.
 */
export function parseTeamMemberJsonList(raw: unknown): TeamMemberProfileEntry[] {
  let arr: unknown = raw;
  if (typeof raw === "string") {
    try {
      arr = JSON.parse(raw);
    } catch {
      return [];
    }
  }
  if (!Array.isArray(arr)) return [];
  return arr
    .filter((x): x is Record<string, unknown> => Boolean(x) && typeof x === "object")
    .map((x) => ({
      displayName: String(x.displayName ?? "").trim(),
      email: normalizeEmail(String(x.email ?? "")),
      role: String(x.role ?? "BIM Member").trim(),
      department: String(x.department ?? "").trim(),
      disciplineCode: String(x.disciplineCode ?? "BIM").trim(),
      isAdmin: Boolean(x.isAdmin),
    }));
}

export function filterAccessibleProjects<T extends { id: string }>(
  projects: T[],
  user: AuthUserSession | null,
  members: ProjectMemberRecord[],
  isGuestReadOnly: boolean
): T[] {
  if (isGuestReadOnly) return projects;
  if (!user) return [];
  if (user.isSuperAdmin) return projects;
  if (user.accountSuspended) return [];

  const email = normalizeEmail(user.email);
  const allowedIds = new Set(
    members
      .filter(
        (m) =>
          !m.isSuspended &&
          m.suspendScope !== "project" &&
          m.suspendScope !== "global" &&
          !m.accountSuspended &&
          ((m.userId && user.id && m.userId === user.id) || (email && normalizeEmail(m.email) === email))
      )
      .map((m) => m.projectId)
  );
  return projects.filter((p) => allowedIds.has(p.id));
}

export const DEFAULT_LOCAL_PREVIEW_PERSONAS: LocalPreviewPersona[] = [
  {
    id: "preview-google-super",
    displayName: "Thanakorn Boonlar",
    email: "thanakorn.boonlar@gmail.com",
    provider: "google",
    providerLabel: "Google",
    domainNote: "Personal Gmail · Built-in Super Admin (Option A)",
    isSuperAdmin: true,
    defaultRoleBadge: "Super Admin",
  },
  {
    id: "preview-google-cnthai-super",
    displayName: "Thanakorn Boonlar (CN-Thai)",
    email: "thanakbo@cn-thai.co.th",
    provider: "google",
    providerLabel: "Google Workspace",
    domainNote: "CN-Thai Corporate · Built-in Super Admin (Option A)",
    isSuperAdmin: true,
    defaultRoleBadge: "Super Admin",
  },
  {
    id: "preview-google-workspace",
    displayName: "Nattapong Arch",
    email: "nattapong@arch-studio.co.th",
    provider: "google",
    providerLabel: "Google Workspace",
    domainNote: "Corporate Google Workspace · Assignee",
    isSuperAdmin: false,
    defaultRoleBadge: "Assignee",
  },
  {
    id: "preview-ms-hotmail-super",
    displayName: "Thanakorn Boonlar (Hotmail)",
    email: "bol1.2@hotmail.com",
    provider: "azure",
    providerLabel: "Microsoft",
    domainNote: "Personal Hotmail/Outlook · Built-in Super Admin (Option A)",
    isSuperAdmin: true,
    defaultRoleBadge: "Super Admin",
  },
  {
    id: "preview-ms-cnthai-super",
    displayName: "Thanakorn Boonlar (CN-Thai M365)",
    email: "thanakbo@cn-thai.co.th",
    provider: "azure",
    providerLabel: "Microsoft 365",
    domainNote: "CN-Thai Corporate M365 · Built-in Super Admin (Option A)",
    isSuperAdmin: true,
    defaultRoleBadge: "Super Admin",
  },
  {
    id: "preview-ms-admin",
    displayName: "Kanya PM",
    email: "kanya.pm@outlook.com",
    provider: "azure",
    providerLabel: "Microsoft",
    domainNote: "Personal Outlook · Project TeamAdmin",
    isSuperAdmin: false,
    defaultRoleBadge: "TeamAdmin",
  },
  {
    id: "preview-ms-corp",
    displayName: "Wichai MEP",
    email: "wichai.mep@bangkok-eng.co.th",
    provider: "azure",
    providerLabel: "Microsoft 365",
    domainNote: "Corporate Microsoft 365 / Entra ID · Assignee",
    isSuperAdmin: false,
    defaultRoleBadge: "Assignee",
  },
  {
    id: "preview-ms-watcher",
    displayName: "Suda QA",
    email: "suda.qa@owner-group.co.th",
    provider: "azure",
    providerLabel: "Microsoft 365",
    domainNote: "Corporate Microsoft 365 · Read-Only Watcher",
    isSuperAdmin: false,
    defaultRoleBadge: "Watcher",
  },
  {
    id: "preview-uninvited",
    displayName: "External New User",
    email: "external.new@client-corp.com",
    provider: "azure",
    providerLabel: "Microsoft 365",
    domainNote: "Uninvited Email · Demonstrates Access Guard",
    isSuperAdmin: false,
    defaultRoleBadge: "Not Invited",
  },
];

export function createInitialProjectMembers(defaultProjectId: string): ProjectMemberRecord[] {
  return [
    {
      id: "pm-1",
      projectId: defaultProjectId,
      email: "thanakorn.boonlar@gmail.com",
      displayName: "Thanakorn Boonlar",
      directoryRole: "BIM Coordinator (Super Admin)",
      providerHint: "Google",
      role: "TeamAdmin",
      status: "Active",
      userId: "preview-google-super",
    },
    {
      id: "pm-1b",
      projectId: defaultProjectId,
      email: "bol1.2@hotmail.com",
      displayName: "Thanakorn Boonlar (Hotmail)",
      directoryRole: "BIM Coordinator (Super Admin)",
      providerHint: "Microsoft",
      role: "TeamAdmin",
      status: "Active",
      userId: "preview-ms-hotmail-super",
    },
    {
      id: "pm-1c",
      projectId: defaultProjectId,
      email: "thanakbo@cn-thai.co.th",
      displayName: "Thanakorn Boonlar (CN-Thai)",
      directoryRole: "BIM Coordinator (Super Admin)",
      providerHint: "Corporate (Google / M365)",
      role: "TeamAdmin",
      status: "Active",
      userId: "preview-ms-cnthai-super",
    },
    {
      id: "pm-2",
      projectId: defaultProjectId,
      email: "kanya.pm@outlook.com",
      displayName: "Kanya PM",
      directoryRole: "Project Manager",
      providerHint: "Microsoft",
      role: "TeamAdmin",
      status: "Active",
      userId: "preview-ms-admin",
    },
    {
      id: "pm-3",
      projectId: defaultProjectId,
      email: "nattapong@arch-studio.co.th",
      displayName: "Nattapong Arch",
      directoryRole: "AR Lead",
      providerHint: "Corporate (Google / M365)",
      role: "Assignee",
      status: "Active",
      userId: "preview-google-workspace",
    },
    {
      id: "pm-4",
      projectId: defaultProjectId,
      email: "wichai.mep@bangkok-eng.co.th",
      displayName: "Wichai MEP",
      directoryRole: "MEP Lead",
      providerHint: "Corporate (Google / M365)",
      role: "Assignee",
      status: "Active",
      userId: "preview-ms-corp",
    },
    {
      id: "pm-5",
      projectId: defaultProjectId,
      email: "suda.qa@owner-group.co.th",
      displayName: "Suda QA",
      directoryRole: "Owner QC",
      providerHint: "Corporate (Google / M365)",
      role: "Watcher",
      status: "Active",
      userId: "preview-ms-watcher",
    },
  ];
}
