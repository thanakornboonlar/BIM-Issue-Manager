export type AuthProviderKind = "google" | "azure" | "email" | "demo";
export type ProjectRole = "TeamAdmin" | "Assignee" | "Watcher";
export type EffectiveRole = "SuperAdmin" | ProjectRole | "GuestReadOnly";

export interface AuthUserSession {
  id: string;
  email: string;
  displayName: string;
  provider: AuthProviderKind;
  providerLabel: string;
  isSuperAdmin: boolean;
  isLockedOwner?: boolean;
  isDemo?: boolean;
}

export interface ProjectMemberRecord {
  id: string;
  projectId: string;
  email: string;
  displayName: string;
  directoryRole?: string;
  providerHint: string;
  role: ProjectRole;
  status: "Active" | "Invited";
  userId?: string | null;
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

export function getEffectiveSuperAdminEmails(envRaw?: string, dbEmails?: string[]): string[] {
  const merged = new Set<string>();
  for (const email of BUILTIN_SUPER_ADMIN_EMAILS) merged.add(normalizeEmail(email));
  for (const email of parseSuperAdminEmails(envRaw)) merged.add(email);
  for (const email of dbEmails ?? []) {
    const clean = normalizeEmail(email);
    if (clean && clean.includes("@")) merged.add(clean);
  }
  return Array.from(merged);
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

export function resolveUserProjectRole(
  user: AuthUserSession | null,
  projectId: string,
  members: ProjectMemberRecord[]
): "SuperAdmin" | ProjectRole | null {
  if (!user) return null;
  if (user.isSuperAdmin) return "SuperAdmin";
  const email = normalizeEmail(user.email);
  const match = members.find(
    (m) =>
      m.projectId === projectId &&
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

export function canRemoveOrDemoteMember(
  members: ProjectMemberRecord[],
  targetMemberId: string,
  nextRole?: ProjectRole
): { allowed: boolean; reason?: string } {
  const target = members.find((m) => m.id === targetMemberId);
  if (!target) return { allowed: false, reason: "Member not found." };
  if (target.role !== "TeamAdmin") return { allowed: true };
  if (nextRole === "TeamAdmin") return { allowed: true };

  const otherAdmins = members.filter(
    (m) => m.projectId === target.projectId && m.role === "TeamAdmin" && m.id !== target.id
  );
  if (otherAdmins.length === 0) {
    return {
      allowed: false,
      reason: "Cannot remove or demote the last TeamAdmin of a project.",
    };
  }
  return { allowed: true };
}

export function canRemoveSuperAdmin(
  superAdminEmails: string[],
  targetEmail: string
): { allowed: boolean; reason?: string } {
  const cleanTarget = normalizeEmail(targetEmail);
  if (isBuiltInSuperAdminEmail(cleanTarget)) {
    return {
      allowed: false,
      reason: "System Owner Super Admin is permanently locked and cannot be removed.",
    };
  }
  const normalizedList = Array.from(new Set(superAdminEmails.map(normalizeEmail).filter(Boolean)));
  if (!normalizedList.includes(cleanTarget)) {
    return { allowed: false, reason: "Super Admin email not found." };
  }
  if (normalizedList.length <= 1) {
    return {
      allowed: false,
      reason: "Cannot remove the last Super Admin.",
    };
  }
  return { allowed: true };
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

  const email = normalizeEmail(user.email);
  const allowedIds = new Set(
    members
      .filter(
        (m) => (m.userId && user.id && m.userId === user.id) || (email && normalizeEmail(m.email) === email)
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
