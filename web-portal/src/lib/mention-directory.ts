import { normalizeEmail, type AuthUserSession, type ProjectMemberRecord } from "./auth-rbac";
import type { TeamMemberModel } from "./types";

/**
 * Directory used by the Web Portal `@Mention` picker.
 *
 * Names MUST follow the profile that was saved in the database
 * (`project_members.display_name` / `auth.users.user_metadata.bim_display_name`), never the stale
 * name that the desktop add-in baked into the `.bimsync` project team snapshot.
 */
export interface MentionDirectory {
  /** Display-ready members (profile name first, snapshot role/discipline as fallback). */
  members: TeamMemberModel[];
  /**
   * Snapshot names that were replaced by a newer saved profile name. Kept so comments written with
   * the previous name still highlight the token instead of showing stale plain text.
   */
  aliasNames: string[];
}

function isSuspendedMember(member: ProjectMemberRecord): boolean {
  if (member.isSuspended || member.accountSuspended) return true;
  return member.suspendScope === "project" || member.suspendScope === "global";
}

/**
 * Merges the saved database profiles (`projectMembers`) with the synced desktop team snapshot
 * (`teamMembers`, sourced from `projects.team_members_json`) keyed by normalized email.
 *
 * Rules:
 * - Saved profile display name wins over the snapshot display name.
 * - A weak profile name that is only the email local part never overrides a richer snapshot name.
 * - Snapshot-only members (invited in the desktop add-in, not yet in `project_members`) are kept.
 * - Suspended members and members of other projects are excluded.
 */
export function buildMentionDirectory(params: {
  projectId?: string | null;
  projectMembers?: readonly ProjectMemberRecord[] | null;
  teamMembers?: readonly TeamMemberModel[] | null;
  currentProfile?: Pick<AuthUserSession, "id" | "email" | "displayName" | "jobRole" | "company"> | null;
  loadedProfiles?: ReadonlyMap<string, string>;
  cloudAuthoritative?: boolean;
}): MentionDirectory {
  const projectId = (params.projectId ?? "").trim();
  const currentProfile = params.currentProfile;
  const currentEmail = normalizeEmail(currentProfile?.email ?? "");
  const profileMembers: ProjectMemberRecord[] = [];
  const seenProfileEmails = new Set<string>();
  const suspendedEmails = new Set<string>();

  for (const pm of params.projectMembers ?? []) {
    if (projectId && pm.projectId !== projectId) continue;
    const email = normalizeEmail(pm.email ?? "");
    if (!email) continue;
    if (isSuspendedMember(pm)) {
      suspendedEmails.add(email);
      continue;
    }
    if (seenProfileEmails.has(email)) continue;
    seenProfileEmails.add(email);
    profileMembers.push(pm);
  }

  const snapshotByEmail = new Map<string, TeamMemberModel>();
  const snapshotWithoutEmail: TeamMemberModel[] = [];
  for (const tm of params.teamMembers ?? []) {
    const email = normalizeEmail(tm.email ?? "");
    const displayName = (tm.displayName ?? "").trim();
    if (!displayName) continue;
    const next: TeamMemberModel = { ...tm, displayName };
    if (!email) {
      snapshotWithoutEmail.push(next);
      continue;
    }
    if (!snapshotByEmail.has(email)) snapshotByEmail.set(email, next);
  }

  const members: TeamMemberModel[] = [];
  const aliasNames: string[] = [];
  const usedEmails = new Set<string>();

  for (const pm of profileMembers) {
    const email = normalizeEmail(pm.email ?? "");
    const snapshot = snapshotByEmail.get(email);
    usedEmails.add(email);

    if (suspendedEmails.has(email)) continue;
    const self = currentProfile && (email === currentEmail || currentProfile.id === pm.userId)
      ? currentProfile
      : null;
    const savedProfileName = self?.displayName.trim() || params.loadedProfiles?.get(pm.id) ||
      pm.profileDisplayName?.trim();
    const memberName = (pm.displayName ?? "").trim();
    const snapshotName = (snapshot?.displayName ?? "").trim();
    const emailLocalPart = email.split("@")[0] ?? "";
    const memberNameIsOnlyLocalPart = memberName.toLowerCase() === emailLocalPart.toLowerCase();
    const displayName = params.cloudAuthoritative ? memberName || email : savedProfileName ||
      (memberNameIsOnlyLocalPart && snapshotName ? snapshotName : memberName || snapshotName);
    if (!displayName) continue;

    const role = params.cloudAuthoritative ? pm.directoryRole?.trim() ?? "" :
      self?.jobRole?.trim() || pm.directoryRole?.trim() || snapshot?.role?.trim() || "";
    const department = params.cloudAuthoritative ? pm.department?.trim() ?? "" :
      self?.company?.trim() || pm.company?.trim() || snapshot?.department?.trim() || "";
    const disciplineCode = (params.cloudAuthoritative ? pm.disciplineCode : snapshot?.disciplineCode)?.trim() ?? "";

    members.push({
      displayName,
      email,
      role,
      department,
      disciplineCode,
      isAdmin: pm.role === "TeamAdmin" || (!params.cloudAuthoritative && Boolean(snapshot?.isAdmin)),
    });

    if (snapshotName && snapshotName.toLowerCase() !== displayName.toLowerCase()) {
      aliasNames.push(snapshotName);
    }
  }

  for (const [email, snapshot] of params.cloudAuthoritative ? [] : snapshotByEmail) {
    if (usedEmails.has(email) || suspendedEmails.has(email)) continue;
    const profileName = email === currentEmail ? currentProfile?.displayName.trim() : undefined;
    if (profileName && profileName !== snapshot.displayName) aliasNames.push(snapshot.displayName);
    members.push(profileName ? {
      ...snapshot,
      displayName: profileName,
      role: currentProfile?.jobRole?.trim() || snapshot.role,
      department: currentProfile?.company?.trim() || snapshot.department,
    } : snapshot);
  }

  for (const snapshot of params.cloudAuthoritative ? [] : snapshotWithoutEmail) {
    const duplicate = members.some(
      (m) => m.displayName.trim().toLowerCase() === snapshot.displayName.trim().toLowerCase()
    );
    if (!duplicate) members.push(snapshot);
  }

  members.sort((a, b) =>
    a.displayName.localeCompare(b.displayName, undefined, { sensitivity: "base" })
  );

  return { members, aliasNames: Array.from(new Set(aliasNames)) };
}
