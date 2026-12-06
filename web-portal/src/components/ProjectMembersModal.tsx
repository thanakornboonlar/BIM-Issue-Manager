"use client";

import { buildBuildingTabUrl, buildProjectUrl } from "@/lib/portal-routes";

import React, { useEffect, useId, useMemo, useState } from "react";
import type { CloudTeamDirectory } from "@/lib/cloud-team-directory";
import {
  Ban,
  Check,
  CheckCircle2,
  Copy,
  FolderX,
  Info,
  Link2,
  Loader2,
  Lock,
  Pencil,
  Plus,
  Save,
  Shield,
  ShieldOff,
  Users,
  X,
} from "lucide-react";
import {
  AVATAR_TONE_HEX,
  BUILTIN_SUPER_ADMIN_EMAILS,
  canChangeMemberSuspension,
  canManageProjectMembers,
  canModifyTargetMember,
  canRemoveOrDemoteMember,
  DEFAULT_USER_NOTIF_PREFS,
  formatLastSeenRelative,
  getInitials,
  inferEmailProviderHint,
  normalizeEmail,
  resolveMemberPresenceState,
  USER_JOB_ROLE_OPTIONS,
  type AuthUserSession,
  type AvatarToneId,
  type GuestShareLinkRecord,
  type MemberSuspendScope,
  type ProjectMemberRecord,
  type ProjectRole,
  type UserNotificationPrefs,
} from "@/lib/auth-rbac";
import type { ProjectWorkspace } from "@/lib/types";
import { RichTooltip } from "./ui/RichTooltip";

export interface MemberProfileUpdateInput {
  projectId: string;
  email: string;
  userId?: string | null;
  displayName: string;
  jobRole: string;
  company: string;
  avatarTone: AvatarToneId;
  defaultLang: "th" | "en";
  notifPrefs: UserNotificationPrefs;
}

export interface MemberProfileUpdateResult {
  ok: boolean;
  error?: string;
  status?: "Active" | "Invited";
  profile?: {
    displayName: string;
    jobRole: string;
    company: string;
    avatarTone: AvatarToneId;
    defaultLang: "th" | "en";
    notifPrefs: UserNotificationPrefs;
  };
}

export interface MemberSuspensionChangeInput {
  projectId: string;
  email: string;
  userId?: string | null;
  action: "suspend" | "reactivate";
  scope: "project" | "global";
  reason?: string;
}

export interface MemberSuspensionChangeResult {
  ok: boolean;
  error?: string;
  suspendScope?: MemberSuspendScope;
  suspendedAtUtc?: string | null;
  suspendedReason?: string;
  suspendedBy?: string;
}

interface ProjectMembersModalProps {
  lang: "th" | "en";
  isOpen: boolean;
  onClose: () => void;
  currentUser: AuthUserSession;
  authAccessToken?: string | null;
  supabaseReady?: boolean;
  project: ProjectWorkspace;
  members: ProjectMemberRecord[];
  superAdminEmails: string[];
  shareLinks: GuestShareLinkRecord[];
  cloudDirectory?: CloudTeamDirectory;
  onUpdateDirectoryMember?: (projectId: string, member: {
    email: string; directoryRole: string; department: string; disciplineCode: string;
  }) => Promise<boolean>;
  onInviteMember: (input: {
    projectId: string;
    email: string;
    displayName: string;
    directoryRole: string;
    role: ProjectRole;
  }) => Promise<string | null> | string | null;
  onChangeMemberRole: (memberId: string, nextRole: ProjectRole) => Promise<string | null> | string | null;
  onRemoveMember: (memberId: string) => Promise<string | null> | string | null;
  onUpdateMemberProfile?: (
    input: MemberProfileUpdateInput
  ) => Promise<MemberProfileUpdateResult>;
  onChangeMemberSuspension?: (
    input: MemberSuspensionChangeInput
  ) => Promise<MemberSuspensionChangeResult>;
  onAddSuperAdmin?: (email: string) => Promise<string | null> | string | null;
  onRemoveSuperAdmin?: (email: string) => Promise<string | null> | string | null;
  onCreateShareLink: (projectId: string, label: string) => void;
  onRevokeShareLink: (linkId: string) => void;
}

const AVATAR_TONES: Array<{ id: AvatarToneId; labelTh: string; labelEn: string }> = [
  { id: "brand", labelTh: "น้ำเงินหลัก", labelEn: "Engineering Blue" },
  { id: "teal", labelTh: "ฟ้าอมเขียว", labelEn: "Teal" },
  { id: "emerald", labelTh: "เขียว", labelEn: "Emerald" },
  { id: "slate", labelTh: "เทาเข้ม", labelEn: "Slate" },
];

export function ProjectMembersModal({
  lang,
  isOpen,
  onClose,
  currentUser,
  authAccessToken,
  supabaseReady = false,
  project,
  members,
  superAdminEmails,
  shareLinks,
  cloudDirectory,
  onUpdateDirectoryMember,
  onInviteMember,
  onChangeMemberRole,
  onRemoveMember,
  onUpdateMemberProfile,
  onChangeMemberSuspension,
  onCreateShareLink,
  onRevokeShareLink,
}: ProjectMembersModalProps) {
  const isTH = lang === "th";
  const canManageTeam = canManageProjectMembers(currentUser, project.id, members);
  const canEditProfiles = canManageTeam;
  const [activeTab, setActiveTab] = useState<"members" | "links" | "superadmins">("members");
  const [statusFilter, setStatusFilter] = useState<
    "all" | "online" | "active" | "invited" | "susp-project" | "susp-global"
  >("all");
  const [inviteEmail, setInviteEmail] = useState("");
  const [inviteRole, setInviteRole] = useState<ProjectRole>("Assignee");
  const [inviteDirRole, setInviteDirRole] = useState("Auto match by email");
  const [newShareLabel, setNewShareLabel] = useState("");
  const [copiedTokenId, setCopiedTokenId] = useState<string | null>(null);
  const [feedbackMsg, setFeedbackMsg] = useState<{ kind: "err" | "ok"; text: string } | null>(null);

  // Hybrid Suspend Confirmation Modal state
  const [pendingSuspendMember, setPendingSuspendMember] = useState<ProjectMemberRecord | null>(null);
  const [suspendScopeChoice, setSuspendScopeChoice] = useState<"project" | "global">("project");
  const [suspendReasonInput, setSuspendReasonInput] = useState("");
  const [savingSuspension, setSavingSuspension] = useState(false);

  // Slide-over Member Profile Drawer state (Super Admin only)
  const [editingMember, setEditingMember] = useState<ProjectMemberRecord | null>(null);
  const [editStatus, setEditStatus] = useState<"Active" | "Invited">("Invited");
  const [editUserId, setEditUserId] = useState<string | null>(null);
  const [editDisplayName, setEditDisplayName] = useState("");
  const [editJobRole, setEditJobRole] = useState("");
  const [editCompany, setEditCompany] = useState("");
  const [editAvatarTone, setEditAvatarTone] = useState<AvatarToneId>("brand");
  const [editDefaultLang, setEditDefaultLang] = useState<"th" | "en">("th");
  const [editNotifPrefs, setEditNotifPrefs] = useState<UserNotificationPrefs>({
    ...DEFAULT_USER_NOTIF_PREFS,
  });
  const [loadingMemberProfile, setLoadingMemberProfile] = useState(false);
  const [savingMemberProfile, setSavingMemberProfile] = useState(false);
  const [drawerError, setDrawerError] = useState("");
  const [directoryDraft, setDirectoryDraft] = useState<{
    email: string; displayName: string; directoryRole: string; department: string; disciplineCode: string;
  } | null>(null);
  const [savingDirectory, setSavingDirectory] = useState(false);
  const [directoryError, setDirectoryError] = useState(false);
  const roleListId = useId();
  const directoryHeadingId = useId();
  const directoryByEmail = useMemo(() => new Map(cloudDirectory?.members.map(
    (member) => [member.email, member]
  )), [cloudDirectory]);

  const projectMembers = useMemo(
    () => members.filter((m) => m.projectId === project.id).map((member) => {
      const cloud = directoryByEmail.get(normalizeEmail(member.email));
      return cloud ? { ...member, displayName: cloud.displayName, directoryRole: cloud.directoryRole,
        department: cloud.department, disciplineCode: cloud.disciplineCode } : member;
    }),
    [members, project.id, directoryByEmail]
  );

  const projectLinks = useMemo(
    () => shareLinks.filter((s) => s.projectId === project.id),
    [shareLinks, project.id]
  );

  useEffect(() => {
    if (!isOpen) {
      setDirectoryDraft(null);
      setDirectoryError(false);
      setEditingMember(null);
      setPendingSuspendMember(null);
      setDrawerError("");
      setFeedbackMsg(null);
      setStatusFilter("all");
    }
  }, [isOpen]);

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") {
        if (pendingSuspendMember && !savingSuspension) {
          ev.stopPropagation();
          setPendingSuspendMember(null);
        } else if (editingMember) {
          ev.stopPropagation();
          setEditingMember(null);
          setDrawerError("");
        } else {
          onClose();
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [isOpen, editingMember, pendingSuspendMember, savingSuspension, onClose]);

  if (!isOpen) return null;

  const openMemberProfileDrawer = async (member: ProjectMemberRecord) => {
    const access = canModifyTargetMember(
      currentUser,
      project.id,
      members,
      member.email,
      superAdminEmails
    );
    if (!access.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขโปรไฟล์ของ Super Admin ได้"
          : access.reason ?? "Action blocked.",
      });
      return;
    }
    setEditingMember(member);
    setEditStatus(member.status);
    setEditUserId(member.userId ?? null);
    setEditDisplayName(member.displayName || member.email.split("@")[0] || "");
    setEditJobRole(member.directoryRole && member.directoryRole !== "BIM Member" ? member.directoryRole : "");
    setEditCompany(member.company || "");
    setEditAvatarTone(member.avatarTone || "brand");
    setEditDefaultLang(member.defaultLang || "th");
    setEditNotifPrefs(
      member.notifPrefs ? { ...member.notifPrefs } : { ...DEFAULT_USER_NOTIF_PREFS }
    );
    setDrawerError("");

    if (!supabaseReady || !authAccessToken) return;

    setLoadingMemberProfile(true);
    try {
      const params = new URLSearchParams({
        projectId: project.id,
        email: member.email,
      });
      if (member.userId) params.set("userId", member.userId);
      const res = await fetch(`/api/auth/member-profile?${params.toString()}`, {
        cache: "no-store",
        headers: { Authorization: `Bearer ${authAccessToken}` },
      });
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        status?: "Active" | "Invited";
        targetUserId?: string | null;
        error?: string;
        profile?: {
          displayName?: string;
          jobRole?: string;
          company?: string;
          avatarTone?: AvatarToneId;
          defaultLang?: "th" | "en";
          notifPrefs?: UserNotificationPrefs;
        };
      };
      if (!res.ok || !data.ok) {
        throw new Error(
          data.error ||
            (isTH ? "ไม่สามารถโหลดข้อมูลโปรไฟล์สมาชิกได้" : "Failed to load member profile.")
        );
      }
      if (data.status) setEditStatus(data.status);
      if (data.targetUserId !== undefined) setEditUserId(data.targetUserId);
      if (data.profile) {
        if (data.profile.displayName) setEditDisplayName(data.profile.displayName);
        setEditJobRole(data.profile.jobRole ?? "");
        setEditCompany(data.profile.company ?? "");
        if (data.profile.avatarTone) setEditAvatarTone(data.profile.avatarTone);
        if (data.profile.defaultLang) setEditDefaultLang(data.profile.defaultLang);
        if (data.profile.notifPrefs) setEditNotifPrefs({ ...data.profile.notifPrefs });
      }
    } catch (err) {
      setDrawerError(
        err instanceof Error
          ? err.message
          : isTH
            ? "ไม่สามารถดึงข้อมูลล่าสุดจาก Cloud ได้"
            : "Could not load latest cloud profile."
      );
    } finally {
      setLoadingMemberProfile(false);
    }
  };

  const handleSaveMemberProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingMember) return;
    const access = canModifyTargetMember(
      currentUser,
      project.id,
      members,
      editingMember.email,
      superAdminEmails
    );
    if (!access.allowed) {
      setDrawerError(
        isTH
          ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขโปรไฟล์ของ Super Admin ได้"
          : access.reason ?? "Action blocked."
      );
      return;
    }
    const cleanName = editDisplayName.trim();
    if (!cleanName) {
      setDrawerError(
        isTH ? "กรุณากรอกชื่อแสดงผล (Display Name)" : "Display name is required."
      );
      return;
    }

    setSavingMemberProfile(true);
    setDrawerError("");
    try {
      const input: MemberProfileUpdateInput = {
        projectId: project.id,
        email: editingMember.email,
        userId: editUserId ?? editingMember.userId ?? null,
        displayName: cleanName.slice(0, 80),
        jobRole: editJobRole.trim().slice(0, 80),
        company: editCompany.trim().slice(0, 120),
        avatarTone: editAvatarTone,
        defaultLang: editDefaultLang,
        notifPrefs: { ...editNotifPrefs },
      };

      const result = onUpdateMemberProfile
        ? await onUpdateMemberProfile(input)
        : { ok: false, error: "Profile update handler is not configured." };

      if (!result.ok) {
        setDrawerError(
          result.error ||
            (isTH ? "บันทึกโปรไฟล์สมาชิกไม่สำเร็จ" : "Failed to update member profile.")
        );
        return;
      }

      const savedName = result.profile?.displayName || input.displayName;
      setFeedbackMsg({
        kind: "ok",
        text: isTH
          ? `บันทึกโปรไฟล์ของ "${savedName}" (${editingMember.email}) เรียบร้อยแล้ว`
          : `Saved profile for "${savedName}" (${editingMember.email}).`,
      });
      setEditingMember(null);
    } catch (err) {
      setDrawerError(
        err instanceof Error
          ? err.message
          : isTH
            ? "เกิดข้อผิดพลาดระหว่างบันทึกโปรไฟล์สมาชิก"
            : "Unexpected error updating member profile."
      );
    } finally {
      setSavingMemberProfile(false);
    }
  };

  const handleInviteSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setFeedbackMsg(null);
    const clean = normalizeEmail(inviteEmail);
    if (!clean || !clean.includes("@")) {
      setFeedbackMsg({
        kind: "err",
        text: isTH ? "กรุณากรอกอีเมลให้ถูกต้อง" : "Please enter a valid email address.",
      });
      return;
    }
    if (projectMembers.some((m) => normalizeEmail(m.email) === clean)) {
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? "อีเมลนี้อยู่ในสมาชิกของโปรเจกต์แล้ว"
          : "This email is already a member of this project.",
      });
      return;
    }
    const displayName = clean
      .split("@")[0]
      .replace(/[._-]+/g, " ")
      .replace(/\b\w/g, (c) => c.toUpperCase());

    const err = await onInviteMember({
      projectId: project.id,
      email: clean,
      displayName,
      directoryRole: inviteDirRole,
      role: inviteRole,
    });
    if (err) {
      setFeedbackMsg({ kind: "err", text: err });
      return;
    }
    setInviteEmail("");
    setFeedbackMsg({
      kind: "ok",
      text: isTH ? `เชิญ ${clean} เข้าร่วมโปรเจกต์แล้ว` : `Invited ${clean} to project.`,
    });
  };

  const handleRoleUpdate = async (memberId: string, nextRole: ProjectRole) => {
    setFeedbackMsg(null);
    const guard = canRemoveOrDemoteMember(
      members,
      memberId,
      nextRole,
      currentUser,
      superAdminEmails
    );
    if (!guard.allowed) {
      const isSuperProtect = guard.reason?.includes("Super Admin");
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? isSuperProtect
            ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขบทบาทของ Super Admin ได้"
            : "ไม่สามารถลดสิทธิ์ TeamAdmin คนสุดท้ายของโปรเจกต์ได้"
          : guard.reason ?? "Action blocked.",
      });
      return;
    }
    const err = await onChangeMemberRole(memberId, nextRole);
    if (err) {
      setFeedbackMsg({ kind: "err", text: err });
    } else {
      setFeedbackMsg({
        kind: "ok",
        text: isTH ? "อัปเดตบทบาทสมาชิกแล้ว" : "Member role updated.",
      });
    }
  };

  const handleDeleteMember = async (memberId: string) => {
    setFeedbackMsg(null);
    const guard = canRemoveOrDemoteMember(
      members,
      memberId,
      undefined,
      currentUser,
      superAdminEmails
    );
    if (!guard.allowed) {
      const isSuperProtect = guard.reason?.includes("Super Admin");
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? isSuperProtect
            ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถลบ Super Admin ออกจากโปรเจกต์ได้"
            : "ไม่สามารถลบ TeamAdmin คนสุดท้ายของโปรเจกต์ได้"
          : guard.reason ?? "Action blocked.",
      });
      return;
    }
    const err = await onRemoveMember(memberId);
    if (err) {
      setFeedbackMsg({ kind: "err", text: err });
    }
  };

  const openSuspendDialog = (member: ProjectMemberRecord) => {
    const check = canChangeMemberSuspension(
      currentUser,
      project.id,
      members,
      member.email,
      member.suspendScope ?? "none",
      "project",
      superAdminEmails
    );
    if (!check.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? check.reason?.includes("last active TeamAdmin")
            ? "ไม่สามารถระงับสิทธิ์ TeamAdmin คนสุดท้ายที่ใช้งานอยู่ได้"
            : "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถระงับสิทธิ์บัญชี Super Admin ได้"
          : check.reason ?? "Action blocked.",
      });
      return;
    }
    setPendingSuspendMember(member);
    setSuspendScopeChoice("project");
    setSuspendReasonInput("");
  };

  const handleConfirmSuspend = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!pendingSuspendMember || !onChangeMemberSuspension) return;
    const scope = currentUser.isSuperAdmin ? suspendScopeChoice : "project";
    const check = canChangeMemberSuspension(
      currentUser,
      project.id,
      members,
      pendingSuspendMember.email,
      pendingSuspendMember.suspendScope ?? "none",
      scope,
      superAdminEmails
    );
    if (!check.allowed) {
      setFeedbackMsg({ kind: "err", text: check.reason ?? "Action blocked." });
      setPendingSuspendMember(null);
      return;
    }

    setSavingSuspension(true);
    setFeedbackMsg(null);
    try {
      const res = await onChangeMemberSuspension({
        projectId: project.id,
        email: pendingSuspendMember.email,
        userId: pendingSuspendMember.userId ?? null,
        action: "suspend",
        scope,
        reason: suspendReasonInput.trim(),
      });
      if (!res.ok) {
        setFeedbackMsg({
          kind: "err",
          text: res.error || (isTH ? "ระงับสิทธิ์ไม่สำเร็จ" : "Failed to suspend member."),
        });
        return;
      }
      setFeedbackMsg({
        kind: "ok",
        text: isTH
          ? scope === "global"
            ? `ระงับทั้งบัญชีของ "${pendingSuspendMember.displayName}" ทุกโปรเจกต์ + Desktop Sync เรียบร้อยแล้ว`
            : `ระงับสิทธิ์เฉพาะโปรเจกต์นี้ของ "${pendingSuspendMember.displayName}" เรียบร้อยแล้ว`
          : `Suspended "${pendingSuspendMember.displayName}" (${scope}).`,
      });
      setPendingSuspendMember(null);
    } finally {
      setSavingSuspension(false);
    }
  };

  const handleReactivateMember = async (member: ProjectMemberRecord) => {
    if (!onChangeMemberSuspension) return;
    const currentScope: MemberSuspendScope =
      member.suspendScope ??
      (member.accountSuspended ? "global" : member.isSuspended ? "project" : "none");
    const check = canChangeMemberSuspension(
      currentUser,
      project.id,
      members,
      member.email,
      currentScope,
      "none",
      superAdminEmails
    );
    if (!check.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? "บัญชีนี้ถูกระงับระดับ Global โดย Super Admin — ต้องให้ Super Admin เป็นผู้ปลดล็อก"
          : check.reason ?? "Action blocked.",
      });
      return;
    }

    setSavingSuspension(true);
    setFeedbackMsg(null);
    try {
      const res = await onChangeMemberSuspension({
        projectId: project.id,
        email: member.email,
        userId: member.userId ?? null,
        action: "reactivate",
        scope: currentScope === "global" ? "global" : "project",
      });
      if (!res.ok) {
        setFeedbackMsg({
          kind: "err",
          text: res.error || (isTH ? "เปิดใช้งานสมาชิกไม่สำเร็จ" : "Failed to reactivate member."),
        });
        return;
      }
      setFeedbackMsg({
        kind: "ok",
        text: isTH
          ? `เปิดใช้งานสิทธิ์ของ "${member.displayName}" เรียบร้อยแล้ว`
          : `Reactivated "${member.displayName}".`,
      });
    } finally {
      setSavingSuspension(false);
    }
  };

  const handleCopyShareUrl = (link: GuestShareLinkRecord) => {
    if (typeof window === "undefined") return;
    const options = { mode: "view", token: link.token };
    const path = link.buildingId
      ? buildBuildingTabUrl(link.projectId, link.buildingId, "3d", options)
      : buildProjectUrl(link.projectId, options);
    void navigator.clipboard?.writeText(window.location.origin + path);
    setCopiedTokenId(link.id);
    setTimeout(() => setCopiedTokenId(null), 1800);
  };

  const isDrawerInvited = editStatus === "Invited";
  const drawerAvatarColor = AVATAR_TONE_HEX[editAvatarTone] ?? AVATAR_TONE_HEX.brand;
  const hasCustomJobRole =
    Boolean(editJobRole.trim()) &&
    !(USER_JOB_ROLE_OPTIONS as readonly string[]).includes(editJobRole.trim());

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-bim-ink/40 p-4 backdrop-blur-[1px]"
      onClick={onClose}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-label={isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Members & Access Control"}
        className="relative flex max-h-[90vh] w-full max-w-6xl flex-col overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-xl"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <Users className="h-4 w-4 text-bim-brand" strokeWidth={2} />
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Members & Access Control"}
              </h2>
              <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                {project.projectCode} · {project.projectName}
              </span>
              {currentUser.isSuperAdmin && (
                <span className="inline-flex items-center gap-1 rounded-full border border-bim-gold/30 bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                  <Shield className="h-3 w-3" strokeWidth={2} />
                  <span>Super Admin</span>
                </span>
              )}
            </div>
            <div className="mt-0.5 text-[11px] text-bim-ink2">
              {isTH
                ? "เชิญด้วย Gmail, Google Workspace, Outlook หรือเมลบริษัท Microsoft 365 ได้ทันที"
                : "Invite team members with Gmail, Google Workspace, Outlook, or Microsoft 365 corporate emails."}
            </div>
          </div>

          <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
            description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button aria-label={isTH ? "ปิด" : "Close"}
              type="button"
              onClick={onClose}
              className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              <X className="h-3.5 w-3.5" strokeWidth={2.1} />
              <span>{isTH ? "ปิด" : "Close"}</span>
            </button>
          </RichTooltip>
        </div>

        {/* Modal Tabs */}
        <div className="flex flex-wrap items-center gap-1 border-b border-bim-line bg-bim-surface px-4 py-2">
          <RichTooltip layout="contents" title={isTH ? "สมาชิกโครงการ" : "Project members"}
            description={isTH ? "เปิดรายชื่อสมาชิกโครงการ" : "Open the list of project members."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => {
                setActiveTab("members");
                setFeedbackMsg(null);
              }}
              className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-3 text-xs font-semibold transition-colors ${
                activeTab === "members"
                  ? "bg-bim-brand text-white"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              <Users className="h-3.5 w-3.5" strokeWidth={2} />
              <span>
                {isTH
                  ? `สมาชิกโปรเจกต์ (${projectMembers.length})`
                  : `Project Members (${projectMembers.length})`}
              </span>
            </button>
          </RichTooltip>
          <RichTooltip layout="contents" title={isTH ? "ลิงก์แชร์" : "Share links"}
            description={isTH ? "เปิดรายการลิงก์แชร์ของโครงการ" : "Open the project’s share links."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => {
                setActiveTab("links");
                setFeedbackMsg(null);
              }}
              className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-3 text-xs font-semibold transition-colors ${
                activeTab === "links"
                  ? "bg-bim-brand text-white"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              <Link2 className="h-3.5 w-3.5" strokeWidth={2} />
              <span>
                {isTH
                  ? `ลิงก์แขก Read-Only (${projectLinks.length})`
                  : `Guest Share Links (${projectLinks.length})`}
              </span>
            </button>
          </RichTooltip>
          {currentUser.isSuperAdmin && (
            <RichTooltip layout="contents" title={isTH ? "ผู้ดูแลระบบ" : "Super admins"}
              description={isTH ? "ดูรายชื่อผู้ดูแลระดับระบบ" : "View the global administrator list."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => {
                  setActiveTab("superadmins");
                  setFeedbackMsg(null);
                }}
                className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-3 text-xs font-semibold transition-colors ${
                  activeTab === "superadmins"
                    ? "bg-bim-brand text-white"
                    : "text-bim-ink2 hover:bg-bim-surfaceAlt"
                }`}
              >
                <Shield className="h-3.5 w-3.5" strokeWidth={2} />
                <span>
                  {isTH
                    ? `Super Admin ระบบ (${superAdminEmails.length})`
                    : `Global Super Admins (${superAdminEmails.length})`}
                </span>
              </button>
            </RichTooltip>
          )}
        </div>

        {/* Feedback Banner */}
        {feedbackMsg && (
          <div
            role="status"
            aria-live="polite"
            className={`mx-4 mt-3 flex items-center justify-between rounded-md border px-3 py-2 text-xs font-semibold ${
              feedbackMsg.kind === "err"
                ? "border-bim-danger/30 bg-bim-dangerSoft text-bim-danger"
                : "border-bim-success/30 bg-bim-successSoft text-bim-success"
            }`}
          >
            <span>{feedbackMsg.text}</span>
            <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
              description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setFeedbackMsg(null)}
                aria-label={isTH ? "ซ่อนการแจ้งเตือน" : "Dismiss message"}
                className="cursor-pointer rounded p-0.5 hover:bg-black/5"
              >
                <X className="h-3.5 w-3.5" strokeWidth={2} />
              </button>
            </RichTooltip>
          </div>
        )}

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-4">
          {activeTab === "members" && (
            <div className="space-y-4">
              <form
                onSubmit={(e) => void handleInviteSubmit(e)}
                className="flex flex-wrap items-end gap-2.5 rounded-lg border border-bim-line bg-bim-surfaceAlt p-3"
              >
                <div className="min-w-[220px] flex-1">
                  <label className="mb-1 block text-[10px] font-bold uppercase text-bim-ink2">
                    {isTH
                      ? "อีเมลทีมงาน (GMAIL / OUTLOOK / เมลบริษัท)"
                      : "TEAM EMAIL (GMAIL / OUTLOOK / CORPORATE)"}
                  </label>
                  <input
                    type="email"
                    value={inviteEmail}
                    onChange={(e) => setInviteEmail(e.target.value)}
                    placeholder="engineer@company.co.th"
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                  />
                </div>
                <div className="w-40">
                  <label className="mb-1 block text-[10px] font-bold uppercase text-bim-ink2">
                    {isTH ? "บทบาท (ROLE)" : "ROLE"}
                  </label>
                  <select
                    value={inviteRole}
                    onChange={(e) => setInviteRole(e.target.value as ProjectRole)}
                    className="h-8 w-full cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink"
                  >
                    <option value="Assignee">Assignee</option>
                    <option value="TeamAdmin">TeamAdmin</option>
                    <option value="Watcher">Watcher</option>
                  </select>
                </div>
                <div className="w-40">
                  <label className="mb-1 block text-[10px] font-bold uppercase text-bim-ink2">
                    TEAM DIRECTORY
                  </label>
                  <select
                    value={inviteDirRole}
                    onChange={(e) => setInviteDirRole(e.target.value)}
                    className="h-8 w-full cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink"
                  >
                    <option value="Auto match by email">Auto match by email</option>
                    <option value="AR Lead">AR Lead</option>
                    <option value="ST Lead">ST Lead</option>
                    <option value="MEP Lead">MEP Lead</option>
                    <option value="Owner / PM">Owner / PM</option>
                  </select>
                </div>
                <RichTooltip layout="contents" title={isTH ? "เชิญสมาชิกโครงการ" : "Invite project member"}
                  description={isTH ? "เพิ่มบัญชีที่กรอกเข้าโครงการ" : "Add the entered account to the project."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="submit"
                    className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <Plus className="h-3.5 w-3.5" strokeWidth={2.2} />
                    <span>{isTH ? "เชิญสมาชิก" : "Invite"}</span>
                  </button>
                </RichTooltip>
              </form>

              {/* Status & Presence Filter Strip */}
              {(() => {
                const counts = {
                  all: projectMembers.length,
                  online: 0,
                  active: 0,
                  invited: 0,
                  "susp-project": 0,
                  "susp-global": 0,
                };
                for (const m of projectMembers) {
                  const st = resolveMemberPresenceState(m);
                  if (st === "online") counts.online++;
                  else if (st === "active") counts.active++;
                  else if (st === "invited") counts.invited++;
                  else if (st === "suspended_project") counts["susp-project"]++;
                  else if (st === "suspended_global") counts["susp-global"]++;
                }
                const pills: Array<{
                  key: typeof statusFilter;
                  label: string;
                  dotClass?: string;
                }> = [
                  {
                    key: "all",
                    label: isTH ? `ทั้งหมด (${counts.all})` : `All (${counts.all})`,
                  },
                  {
                    key: "online",
                    label: `Online (${counts.online})`,
                    dotClass: "bg-emerald-600 shadow-[0_0_0_2px_rgba(22,163,74,0.22)]",
                  },
                  {
                    key: "active",
                    label: `Active (${counts.active})`,
                    dotClass: "bg-emerald-600",
                  },
                  {
                    key: "invited",
                    label: `Invited (${counts.invited})`,
                    dotClass: "bg-amber-600",
                  },
                  {
                    key: "susp-project",
                    label: isTH
                      ? `ระงับโปรเจกต์ (${counts["susp-project"]})`
                      : `Project Disabled (${counts["susp-project"]})`,
                    dotClass: "bg-amber-700",
                  },
                  {
                    key: "susp-global",
                    label: isTH
                      ? `ระงับทั้งบัญชี (${counts["susp-global"]})`
                      : `Account Disabled (${counts["susp-global"]})`,
                    dotClass: "bg-red-600",
                  },
                ];
                return (
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex flex-wrap items-center gap-1.5">
                      {pills.map((p) => (
                        <RichTooltip layout="contents" key={p.key} title={p.label}
                          description={isTH ? "แสดงสมาชิกตามสถานะนี้" : "Show members with this status."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <button
                            type="button"
                            onClick={() => setStatusFilter(p.key)}
                            className={`inline-flex h-7 cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-semibold transition-colors ${
                              statusFilter === p.key
                                ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                                : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-sky-50"
                            }`}
                          >
                            {p.dotClass && (
                              <span className={`h-1.5 w-1.5 rounded-full ${p.dotClass}`} />
                            )}
                            <span>{p.label}</span>
                          </button>
                        </RichTooltip>
                      ))}
                    </div>
                    <span className="inline-flex items-center gap-1.5 text-[10.5px] text-bim-ink3">
                      <span className="h-1.5 w-1.5 rounded-full bg-emerald-600 shadow-[0_0_0_2px_rgba(22,163,74,0.22)]" />
                      <span>
                        {isTH
                          ? "Online = ใช้งานภายใน 5 นาทีล่าสุด (Web / Desktop)"
                          : "Online = Active within last 5 minutes (Web / Desktop)"}
                      </span>
                    </span>
                  </div>
                );
              })()}

              <div className="overflow-x-auto rounded-lg border border-bim-line">
                <table className="w-full border-collapse text-left text-xs">
                  <thead>
                    <tr className="border-b border-bim-line bg-bim-surfaceAlt text-[11px] font-bold text-bim-ink2">
                      <th className="whitespace-nowrap px-3 py-2">{isTH ? "ชื่อสมาชิก" : "Member"}</th>
                      <th className="whitespace-nowrap px-3 py-2">{isTH ? "อีเมล" : "Email"}</th>
                      <th className="whitespace-nowrap px-3 py-2">{isTH ? "ระบบ Login" : "Provider"}</th>
                      <th className="whitespace-nowrap px-3 py-2">{isTH ? "บทบาท" : "Role"}</th>
                      <th className="whitespace-nowrap px-3 py-2">
                        {isTH ? "สถานะ & การใช้งานล่าสุด" : "Status & Last Seen"}
                      </th>
                      <th className="whitespace-nowrap px-3 py-2 text-right">{isTH ? "จัดการ" : "Action"}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {projectMembers
                      .filter((m) => {
                        if (statusFilter === "all") return true;
                        const st = resolveMemberPresenceState(m);
                        if (statusFilter === "online") return st === "online";
                        if (statusFilter === "active") return st === "active";
                        if (statusFilter === "invited") return st === "invited";
                        if (statusFilter === "susp-project") return st === "suspended_project";
                        if (statusFilter === "susp-global") return st === "suspended_global";
                        return true;
                      })
                      .map((m, i) => {
                      const provider = m.providerHint || inferEmailProviderHint(m.email);
                      const provPill = provider.includes("Google")
                        ? "bg-bim-brandSoft text-bim-brandDark"
                        : provider.includes("Microsoft")
                          ? "bg-bim-infoSoft text-bim-info"
                          : "bg-bim-neutralSoft text-bim-ink2";
                      const avatarBg =
                        AVATAR_TONE_HEX[m.avatarTone ?? "brand"] ?? AVATAR_TONE_HEX.brand;
                      const subtitleParts = [
                        m.directoryRole || "BIM Member",
                        m.department ?? m.company,
                        m.disciplineCode,
                      ].filter(Boolean);
                      const isEditingThis = editingMember?.id === m.id;
                      const rowAccess = canModifyTargetMember(
                        currentUser,
                        project.id,
                        members,
                        m.email,
                        superAdminEmails
                      );
                      const targetIsSuperAdmin = rowAccess.isTargetSuperAdmin;
                      const lockedBySuperAdmin = !currentUser.isSuperAdmin && targetIsSuperAdmin;

                      const presenceState = resolveMemberPresenceState(m);
                      const isSuspendedProject = presenceState === "suspended_project";
                      const isSuspendedGlobal = presenceState === "suspended_global";
                      const isAnySuspended = isSuspendedProject || isSuspendedGlobal;
                      const lockedByGlobalBan = !currentUser.isSuperAdmin && isSuspendedGlobal;

                      const cornerDotClass =
                        isSuspendedGlobal
                          ? "bg-red-600"
                          : isSuspendedProject
                            ? "bg-amber-600"
                            : presenceState === "online"
                              ? "bg-emerald-600"
                              : presenceState === "active"
                                ? "bg-slate-400"
                                : "";

                      const lastSeenRel = formatLastSeenRelative(m.lastSeenAtUtc, lang);
                      const lastSeenText = m.lastSeenClient
                        ? `${lastSeenRel} · ${m.lastSeenClient}`
                        : lastSeenRel;
                      const exactTimeStr = m.lastSeenAtUtc
                        ? new Date(m.lastSeenAtUtc).toLocaleString(isTH ? "th-TH" : "en-US")
                        : "";
                      const suspAtStr = m.suspendedAtUtc
                        ? new Date(m.suspendedAtUtc).toLocaleDateString(isTH ? "th-TH" : "en-US")
                        : "";

                      return (
                        <tr
                          key={m.id}
                          className={`border-b border-bim-line last:border-b-0 ${
                            isEditingThis
                              ? "bg-sky-50/70"
                              : isSuspendedGlobal
                                ? "bg-red-50/45"
                                : isSuspendedProject
                                  ? "bg-amber-50/45"
                                  : i % 2 === 1
                                    ? "bg-bim-rowAlt"
                                    : "bg-bim-surface"
                          }`}
                        >
                          <td className="min-w-[180px] px-3 py-2">
                            <div
                              className={`flex items-center gap-2 ${
                                isAnySuspended ? "opacity-75" : ""
                              }`}
                            >
                              <div className="relative h-7 w-7 shrink-0">
                                <span
                                  style={{ backgroundColor: avatarBg }}
                                  className="flex h-7 w-7 items-center justify-center rounded-full text-[10px] font-bold text-white"
                                >
                                  {getInitials(m.displayName || m.email)}
                                </span>
                                {cornerDotClass && (
                                  <span
                                    aria-hidden="true"
                                    className={`absolute -bottom-0.5 -right-0.5 h-2.5 w-2.5 rounded-full border-2 border-white ${cornerDotClass}`}
                                  />
                                )}
                              </div>
                              <div className="min-w-0">
                                <div className="flex flex-wrap items-center gap-1.5">
                                  <span className="truncate font-bold text-bim-ink">
                                    {m.displayName}
                                  </span>
                                  {targetIsSuperAdmin && (
                                    <span className="inline-flex shrink-0 items-center gap-0.5 whitespace-nowrap rounded-full border border-bim-gold/35 bg-bim-goldSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-gold">
                                      <Shield className="h-2.5 w-2.5 shrink-0" strokeWidth={2.2} />
                                      <span>Super Admin</span>
                                    </span>
                                  )}
                                </div>
                                <div className="truncate text-[10px] text-bim-ink3">
                                  {subtitleParts.join(" · ")}
                                </div>
                              </div>
                            </div>
                          </td>
                          <td className="whitespace-nowrap px-3 py-2 font-mono text-[11px] text-bim-ink">
                            <span className="block max-w-[230px] truncate" title={m.email}>
                              {m.email}
                            </span>
                          </td>
                          <td className="whitespace-nowrap px-3 py-2">
                            <span className={`inline-block whitespace-nowrap rounded-full px-2 py-0.5 text-[10px] font-bold ${provPill}`}>
                              {provider}
                            </span>
                          </td>
                          <td className="whitespace-nowrap px-3 py-2">
                            {lockedBySuperAdmin || lockedByGlobalBan ? (
                              <RichTooltip
                                title={
                                  lockedByGlobalBan
                                    ? isTH
                                      ? "บัญชีถูกระงับระดับ Global"
                                      : "Account Globally Suspended"
                                    : isTH
                                      ? "บทบาทถูกล็อกโดย Super Admin"
                                      : "Role Locked by Super Admin"
                                }
                                description={
                                  lockedByGlobalBan
                                    ? isTH
                                      ? "บัญชีนี้ถูกระงับทั้งระบบโดย Super Admin"
                                      : "This account is globally suspended by a Super Admin."
                                    : isTH
                                      ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถลดสิทธิ์หรือเปลี่ยนบทบาทของบัญชี Super Admin ได้"
                                      : "Super Admin outranks TeamAdmin — role cannot be modified."
                                }
                                hint={isTH ? "Super Admin สามารถตรวจสอบการล็อกนี้ได้" : "A Super Admin can review this lock."}
                              >
                                <span className="inline-flex h-7 cursor-not-allowed items-center gap-1 whitespace-nowrap rounded border border-bim-line bg-bim-surfaceAlt px-2 text-[11px] font-semibold text-bim-ink2">
                                  <Lock className="h-3 w-3 shrink-0 text-bim-gold" strokeWidth={2} />
                                  <span>{m.role}</span>
                                </span>
                              </RichTooltip>
                            ) : (
                              <select
                                value={m.role}
                                onChange={(e) =>
                                  void handleRoleUpdate(m.id, e.target.value as ProjectRole)
                                }
                                className="h-7 cursor-pointer rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold text-bim-ink"
                              >
                                <option value="TeamAdmin">TeamAdmin</option>
                                <option value="Assignee">Assignee</option>
                                <option value="Watcher">Watcher</option>
                              </select>
                            )}
                          </td>
                          <td className="whitespace-nowrap px-3 py-2">
                            <RichTooltip
                              title={
                                isSuspendedGlobal
                                  ? isTH
                                    ? "ระงับทั้งบัญชีโดย Super Admin"
                                    : "Globally Suspended by Super Admin"
                                  : isSuspendedProject
                                    ? isTH
                                      ? "ระงับสิทธิ์เฉพาะโปรเจกต์นี้"
                                      : "Suspended in This Project"
                                    : presenceState === "online"
                                      ? isTH
                                        ? "กำลังใช้งานอยู่ตอนนี้"
                                        : "Currently Online"
                                      : presenceState === "invited"
                                        ? isTH
                                          ? "รอเข้าสู่ระบบครั้งแรก"
                                          : "Awaiting First Sign-In"
                                        : isTH
                                          ? "บัญชี Active (ไม่ได้ออนไลน์ขณะนี้)"
                                          : "Active Account (Offline)"
                              }
                              description={
                                isAnySuspended
                                  ? [
                                      suspAtStr
                                        ? `${isTH ? "วันที่" : "Since"}: ${suspAtStr}`
                                        : "",
                                      m.suspendedReason ||
                                        (isTH
                                          ? "ปิดกั้นการเข้าดูและซิงก์ชั่วคราว"
                                          : "Project access & sync paused."),
                                    ]
                                      .filter(Boolean)
                                      .join(" · ")
                                  : exactTimeStr
                                    ? `${isTH ? "อัปเดตล่าสุด" : "Last seen"}: ${exactTimeStr}`
                                    : lastSeenText
                              }
                              hint={isTH ? "การระงับทั้งระบบและเฉพาะโครงการมีขอบเขตต่างกัน" : "Global and project suspensions have different scopes."}
                            >
                              <div className="flex flex-col items-start gap-0.5">
                                {isSuspendedGlobal ? (
                                  <span className="inline-flex items-center gap-1 whitespace-nowrap rounded-full border border-red-300 bg-red-100 px-2 py-0.5 text-[10px] font-bold text-red-700">
                                    <ShieldOff className="h-2.5 w-2.5 shrink-0" strokeWidth={2.2} />
                                    <span>{isTH ? "ระงับทั้งบัญชี" : "Account Disabled"}</span>
                                  </span>
                                ) : isSuspendedProject ? (
                                  <span className="inline-flex items-center gap-1 whitespace-nowrap rounded-full border border-amber-300 bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">
                                    <Ban className="h-2.5 w-2.5 shrink-0" strokeWidth={2.2} />
                                    <span>{isTH ? "ระงับโปรเจกต์นี้" : "Project Disabled"}</span>
                                  </span>
                                ) : presenceState === "online" ? (
                                  <span className="inline-flex items-center gap-1.5 whitespace-nowrap rounded-full border border-emerald-200 bg-emerald-50 px-2 py-0.5 text-[10px] font-bold text-emerald-700">
                                    <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-emerald-600 shadow-[0_0_0_2px_rgba(22,163,74,0.24)]" />
                                    <span>Online</span>
                                  </span>
                                ) : presenceState === "invited" ? (
                                  <span className="whitespace-nowrap rounded-full border border-amber-200 bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">
                                    Invited
                                  </span>
                                ) : (
                                  <span className="inline-flex items-center gap-1.5 whitespace-nowrap rounded-full border border-emerald-100 bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                                    <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-emerald-600" />
                                    <span>Active</span>
                                  </span>
                                )}
                                <span
                                  className={`max-w-[200px] truncate text-[10px] ${
                                    isSuspendedGlobal
                                      ? "text-red-700"
                                      : isSuspendedProject
                                        ? "text-bim-warn"
                                        : "text-bim-ink3"
                                  }`}
                                >
                                  {isAnySuspended
                                    ? [
                                        isSuspendedGlobal
                                          ? isTH
                                            ? "ทุกโปรเจกต์ + Desktop"
                                            : "All projects + Desktop"
                                          : isTH
                                            ? "เฉพาะโปรเจกต์นี้"
                                            : "This project only",
                                        m.suspendedReason || "",
                                      ]
                                        .filter(Boolean)
                                        .join(" · ")
                                    : presenceState === "invited"
                                      ? isTH
                                        ? "รอเข้าสู่ระบบครั้งแรก"
                                        : "Pending first login"
                                      : lastSeenText}
                                </span>
                              </div>
                            </RichTooltip>
                          </td>
                          <td className="whitespace-nowrap px-3 py-2 text-right">
                            <div className="inline-flex items-center justify-end gap-1.5 whitespace-nowrap">
                              {lockedBySuperAdmin ? (
                                <RichTooltip
                                  align="right"
                                  title={
                                    isTH
                                      ? "คุ้มครองโดยสิทธิ์ Super Admin"
                                      : "Protected by Super Admin"
                                  }
                                  description={
                                    isTH
                                      ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขโปรไฟล์, ระงับสิทธิ์ หรือลบออกได้"
                                      : "Super Admin outranks TeamAdmin — profile, suspension, and membership cannot be altered."
                                  }
                                  hint={isTH ? "ใช้บัญชี Super Admin เพื่อจัดการสิทธิ์ระดับระบบ" : "Use a Super Admin account for global permissions."}
                                >
                                  <span className="inline-flex h-7 shrink-0 cursor-not-allowed items-center gap-1 whitespace-nowrap rounded border border-bim-gold/30 bg-bim-goldSoft px-2 text-[11px] font-semibold text-bim-gold">
                                    <Lock className="h-3 w-3 shrink-0" strokeWidth={2} />
                                    <span>{isTH ? "สิทธิ์สูงสุด (ล็อก)" : "Protected"}</span>
                                  </span>
                                </RichTooltip>
                              ) : lockedByGlobalBan ? (
                                <RichTooltip
                                  align="right"
                                  title={
                                    isTH
                                      ? "ระงับทั้งบัญชีโดย Super Admin"
                                      : "Globally Suspended by Super Admin"
                                  }
                                  description={
                                    isTH
                                      ? "TeamAdmin ไม่สามารถปลดล็อกบัญชีที่ถูกระงับระดับ Global ได้ ต้องให้ Super Admin เป็นผู้เปิดใช้งาน"
                                      : "Only a Super Admin can reactivate a globally suspended account."
                                  }
                                  hint={isTH ? "ติดต่อ Super Admin เพื่อตรวจสอบสิทธิ์ระดับระบบ" : "Ask a Super Admin to review global access."}
                                >
                                  <span className="inline-flex h-7 shrink-0 cursor-not-allowed items-center gap-1 whitespace-nowrap rounded border border-red-300 bg-red-50 px-2 text-[11px] font-semibold text-red-700">
                                    <Lock className="h-3 w-3 shrink-0" strokeWidth={2} />
                                    <span>
                                      {isTH ? "ระงับโดย Super Admin" : "Global Ban (Locked)"}
                                    </span>
                                  </span>
                                </RichTooltip>
                              ) : (
                                <>
                                  {cloudDirectory?.canEdit && onUpdateDirectoryMember &&
                                    directoryByEmail.has(normalizeEmail(m.email)) && !isAnySuspended && (
                                    <RichTooltip align="right" layout="contents"
                                      title={isTH ? "แก้ไขข้อมูลทีมในโปรเจกต์" : "Edit project directory entry"}
                                      description={isTH ? "ตั้งตำแหน่ง แผนก และรหัสสาขางานสำหรับโปรเจกต์นี้" : "Set the member’s position, department, and discipline code for this project."}
                                      hint={isTH ? "ข้อมูลนี้ซิงก์กับ Navisworks และ Revit" : "These fields sync with Navisworks and Revit."}>
                                      <button type="button"
                                        className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong px-2 text-[11px] font-semibold text-bim-ink2 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                        onClick={() => {
                                          setDirectoryError(false);
                                          setDirectoryDraft({ email: m.email, displayName: m.displayName,
                                            directoryRole: m.directoryRole ?? "", department: m.department ?? "",
                                            disciplineCode: m.disciplineCode ?? "" });
                                        }}>
                                        <Pencil className="h-3 w-3" aria-hidden="true" />
                                        {isTH ? "ข้อมูลทีม" : "Project directory"}
                                      </button>
                                    </RichTooltip>
                                  )}
                                  {rowAccess.allowed && (
                                    <RichTooltip
                                      align="right"
                                      title={
                                        isTH
                                          ? "แก้ไขโปรไฟล์สมาชิก"
                                          : "Edit Member Profile"
                                      }
                                      description={
                                        isTH
                                          ? "ปรับชื่อแสดงผล, ตำแหน่ง/สายงาน, บริษัท, สี Avatar, ภาษาเริ่มต้น และการแจ้งเตือนให้สมาชิกคนนี้"
                                          : "Update Display Name, Discipline, Company, Avatar color, Language, and Notifications for this member."
                                      }
                                      hint={isTH ? "กดบันทึกในแผงแก้ไขเพื่อใช้ข้อมูลใหม่" : "Save in the drawer to apply the profile changes."}
                                    >
                                      <button
                                        type="button"
                                        onClick={() => void openMemberProfileDrawer(m)}
                                        className={`inline-flex h-7 shrink-0 cursor-pointer items-center gap-1 whitespace-nowrap rounded border px-2 text-[11px] font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                                          isEditingThis
                                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-sky-50 hover:text-bim-brandDark"
                                        }`}
                                      >
                                        <Pencil className="h-3 w-3 shrink-0" strokeWidth={2} />
                                        <span>{isTH ? "แก้ไขโปรไฟล์" : "Edit Profile"}</span>
                                      </button>
                                    </RichTooltip>
                                  )}
                                  {onChangeMemberSuspension && !targetIsSuperAdmin && (
                                    isAnySuspended ? (
                                      <RichTooltip
                                        align="right"
                                        title={
                                          isTH
                                            ? "เปิดใช้งานสมาชิกอีกครั้ง"
                                            : "Reactivate Member"
                                        }
                                        description={
                                          isTH
                                            ? "ปลดล็อกการระงับสิทธิ์และคืนการเข้าถึงให้สมาชิกคนนี้ทันที"
                                            : "Lift suspension and restore access immediately."
                                        }
                                        hint={isTH ? "ตรวจขอบเขตการระงับก่อนคืนสิทธิ์" : "Check the suspension scope before restoring access."}
                                      >
                                        <button
                                          type="button"
                                          disabled={savingSuspension}
                                          onClick={() => void handleReactivateMember(m)}
                                          className="inline-flex h-7 shrink-0 cursor-pointer items-center gap-1 whitespace-nowrap rounded border border-emerald-200 bg-bim-successSoft px-2 text-[11px] font-semibold text-bim-success transition-colors hover:bg-emerald-100 disabled:opacity-50"
                                        >
                                          <CheckCircle2 className="h-3 w-3 shrink-0" strokeWidth={2.1} />
                                          <span>{isTH ? "เปิดใช้งาน" : "Reactivate"}</span>
                                        </button>
                                      </RichTooltip>
                                    ) : (
                                      <RichTooltip
                                        align="right"
                                        title={
                                          isTH
                                            ? "ระงับสิทธิ์ชั่วคราว (Hybrid)"
                                            : "Suspend Access (Hybrid)"
                                        }
                                        description={
                                          currentUser.isSuperAdmin
                                            ? isTH
                                              ? "เลือกระงับเฉพาะโปรเจกต์นี้ หรือระงับทั้งบัญชีทุกโปรเจกต์ + Desktop"
                                              : "Suspend in this project only or entire account globally."
                                            : isTH
                                              ? "ปิดกั้นการเข้าโปรเจกต์นี้ชั่วคราวโดยไม่ลบประวัติงาน"
                                              : "Suspend project access temporarily without deleting history."
                                        }
                                        hint={isTH ? "ตรวจขอบเขตที่เลือกได้ในหน้าต่างยืนยัน" : "Review the available scope in the confirmation."}
                                      >
                                        <button
                                          type="button"
                                          disabled={savingSuspension}
                                          onClick={() => openSuspendDialog(m)}
                                          className="inline-flex h-7 shrink-0 cursor-pointer items-center gap-1 whitespace-nowrap rounded border border-amber-300 bg-bim-warnSoft px-2 text-[11px] font-semibold text-bim-warn transition-colors hover:bg-amber-100 disabled:opacity-50"
                                        >
                                          <Ban className="h-3 w-3 shrink-0" strokeWidth={2} />
                                          <span>{isTH ? "ระงับสิทธิ์" : "Suspend"}</span>
                                        </button>
                                      </RichTooltip>
                                    )
                                  )}
                                  <RichTooltip
                                    align="right"
                                    title={isTH ? "นำสมาชิกออกจากโปรเจกต์" : "Remove Member"}
                                    description={
                                      isTH
                                        ? "ลบสิทธิ์การเข้าถึงโปรเจกต์นี้ของสมาชิกออกถาวร (สามารถเชิญกลับใหม่ได้ภายหลัง)"
                                        : "Remove this member from the project permanently (can be re-invited later)."
                                    }
                                    hint={isTH ? "เชิญสมาชิกอีกครั้งเพื่อคืนสถานะสมาชิกโครงการ" : "Invite the member again to restore project membership."}
                                  >
                                    <button
                                      type="button"
                                      onClick={() => void handleDeleteMember(m.id)}
                                      className="inline-flex h-7 shrink-0 cursor-pointer items-center justify-center whitespace-nowrap rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft/80 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-danger/30"
                                    >
                                      {isTH ? "นำออก" : "Remove"}
                                    </button>
                                  </RichTooltip>
                                </>
                              )}
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>
          )}

          {activeTab === "links" && (
            <div className="space-y-3">
              <div className="flex flex-wrap items-end gap-2 rounded-lg border border-bim-line bg-bim-surfaceAlt p-3">
                <div className="min-w-[220px] flex-1">
                  <label className="mb-1 block text-[10px] font-bold uppercase text-bim-ink2">
                    {isTH
                      ? "ชื่อเรียกสำหรับลิงก์แชร์ (READ-ONLY)"
                      : "SHARE LINK LABEL (READ-ONLY)"}
                  </label>
                  <input
                    type="text"
                    value={newShareLabel}
                    onChange={(e) => setNewShareLabel(e.target.value)}
                    placeholder={
                      isTH ? "เช่น ประชุมตรวจงานประจำสัปดาห์" : "e.g. Weekly Coordination Review"
                    }
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink"
                  />
                </div>
                <RichTooltip layout="contents" title={isTH ? "สร้างลิงก์แชร์" : "Create share link"}
                  description={isTH ? "สร้างลิงก์แชร์ตามขอบเขตที่เลือก" : "Create a share link for the selected scope."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => {
                      onCreateShareLink(
                        project.id,
                        newShareLabel.trim() ||
                          (isTH ? "ลิงก์แขก Read-Only" : "Guest Read-Only Link")
                      );
                      setNewShareLabel("");
                      setFeedbackMsg({
                        kind: "ok",
                        text: isTH
                          ? "สร้าง Guest Share Link ใหม่แล้ว"
                          : "Created new Guest Share Link.",
                      });
                    }}
                    className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
                  >
                    <Plus className="h-3.5 w-3.5" strokeWidth={2.2} />
                    <span>{isTH ? "สร้างลิงก์แชร์" : "Create Link"}</span>
                  </button>
                </RichTooltip>
              </div>

              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {projectLinks.length === 0 ? (
                  <div className="p-6 text-center text-xs text-bim-ink3">
                    {isTH
                      ? "ยังไม่มีลิงก์แชร์สำหรับโปรเจกต์นี้"
                      : "No guest share links created yet."}
                  </div>
                ) : (
                  projectLinks.map((lnk) => (
                    <div
                      key={lnk.id}
                      className="flex flex-wrap items-center justify-between gap-2 p-3"
                    >
                      <div>
                        <div className="text-xs font-bold text-bim-ink">{lnk.label}</div>
                        <div className="mt-0.5 flex flex-wrap items-center gap-2 text-[11px] text-bim-ink2">
                          <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
                            Read-Only
                          </span>
                          <code className="rounded bg-bim-surfaceAlt px-1.5 py-0.5 text-[10.5px]">
                            ?project={lnk.projectId}&amp;mode=view&amp;token={lnk.token}
                          </code>
                        </div>
                      </div>
                      <div className="flex items-center gap-1.5">
                        <RichTooltip layout="contents" title={isTH ? "คัดลอกลิงก์แชร์" : "Copy share URL"}
                          description={isTH ? "คัดลอกลิงก์แชร์นี้ไปยังคลิปบอร์ด" : "Copy this share link to the clipboard."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <button
                            type="button"
                            onClick={() => handleCopyShareUrl(lnk)}
                            className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                          >
                            {copiedTokenId === lnk.id ? (
                              <>
                                <Check className="h-3 w-3 text-bim-success" strokeWidth={2.2} />
                                <span>{isTH ? "คัดลอกแล้ว" : "Copied"}</span>
                              </>
                            ) : (
                              <>
                                <Copy className="h-3 w-3" strokeWidth={2} />
                                <span>{isTH ? "คัดลอกลิงก์" : "Copy URL"}</span>
                              </>
                            )}
                          </button>
                        </RichTooltip>
                        <RichTooltip layout="contents" title={isTH ? "ยกเลิกลิงก์แชร์" : "Revoke share link"}
                          description={isTH ? "ปิดการเข้าถึงผ่านลิงก์แชร์นี้" : "Disable access through this share link."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <button
                            type="button"
                            onClick={() => onRevokeShareLink(lnk.id)}
                            className="h-7 cursor-pointer rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger"
                          >
                            {isTH ? "ยกเลิก" : "Revoke"}
                          </button>
                        </RichTooltip>
                      </div>
                    </div>
                  ))
                )}
              </div>
            </div>
          )}

          {activeTab === "superadmins" && currentUser.isSuperAdmin && (
            <div className="space-y-3">
              <div className="flex items-start gap-2 rounded-lg border border-bim-gold/40 bg-bim-goldSoft px-3 py-2.5 text-[11.5px] text-bim-gold">
                <Lock className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                <span>
                  {isTH
                    ? "บัญชี Global Super Admin ถูกล็อกถาวรเฉพาะอีเมลผู้สร้างระบบทั้ง 3 บัญชีเท่านั้น ไม่สามารถเพิ่ม ลบ หรือแก้ไขรายชื่อได้"
                    : "Global Super Admin access is permanently locked to the 3 system owner accounts and cannot be added, edited, or removed."}
                </span>
              </div>

              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {Array.from(
                  new Set([
                    ...BUILTIN_SUPER_ADMIN_EMAILS,
                    ...superAdminEmails
                      .map(normalizeEmail)
                      .filter((em) => BUILTIN_SUPER_ADMIN_EMAILS.some((b) => b === em)),
                  ])
                ).map((em) => (
                  <div
                    key={em}
                    className="flex items-center justify-between px-3 py-2.5 text-xs"
                  >
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                        Super Admin
                      </span>
                      <span className="font-mono font-semibold text-bim-ink">{em}</span>
                      <span className="inline-flex items-center gap-1 rounded-full border border-bim-gold/30 bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                        <Lock className="h-2.5 w-2.5" />
                        <span>{isTH ? "ผู้สร้างระบบ · ล็อกถาวร" : "System Owner · Locked"}</span>
                      </span>
                    </div>
                    <span className="inline-flex items-center gap-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1 text-[10.5px] font-semibold text-bim-ink3">
                      <Lock className="h-3 w-3" />
                      <span>{isTH ? "ล็อกถาวร" : "Locked"}</span>
                    </span>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>

        {/* Hybrid Suspend Confirmation Dialog */}
        {pendingSuspendMember && (
          <div
            className="absolute inset-0 z-30 flex items-center justify-center bg-bim-ink/40 p-4 backdrop-blur-[1.5px]"
            onClick={() => {
              if (!savingSuspension) setPendingSuspendMember(null);
            }}
          >
            <form
              onSubmit={(e) => void handleConfirmSuspend(e)}
              onClick={(e) => e.stopPropagation()}
              className="w-full max-w-[460px] overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-2xl"
              role="dialog"
              aria-modal="true"
              aria-label={isTH ? "เลือกรูปแบบการระงับสิทธิ์ชั่วคราว" : "Choose Suspension Scope"}
            >
              <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
                <div className="flex items-center gap-2">
                  <Ban className="h-4 w-4 text-bim-warn" strokeWidth={2} />
                  <h3 className="text-[13px] font-bold text-bim-ink">
                    {isTH
                      ? "เลือกรูปแบบการระงับสิทธิ์ชั่วคราว"
                      : "Choose Suspension Scope"}
                  </h3>
                </div>
                <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                  description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button aria-label={isTH ? "ปิด" : "Close"}
                    type="button"
                    disabled={savingSuspension}
                    onClick={() => setPendingSuspendMember(null)}
                    className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                  >
                    <X className="h-3.5 w-3.5" strokeWidth={2.2} />
                  </button>
                </RichTooltip>
              </div>

              <div className="space-y-3 p-4">
                <div className="text-xs text-bim-ink2">
                  {isTH ? "เป้าหมาย: " : "Target: "}
                  <strong className="text-bim-ink">{pendingSuspendMember.displayName}</strong>{" "}
                  <span className="font-mono text-[11px] text-bim-ink3">
                    ({pendingSuspendMember.email})
                  </span>
                </div>

                <div className="grid grid-cols-1 gap-2">
                  <RichTooltip layout="contents" title={isTH ? "ระงับในโครงการนี้" : "Suspend in this project"}
                    description={isTH ? "กำหนดให้การระงับมีผลกับโครงการปัจจุบัน" : "Apply the suspension to the current project."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      disabled={savingSuspension}
                      onClick={() => setSuspendScopeChoice("project")}
                      className={`flex w-full cursor-pointer items-start gap-2.5 rounded-lg border p-2.5 text-left transition-colors ${
                        suspendScopeChoice === "project"
                          ? "border-amber-600 bg-bim-warnSoft"
                          : "border-bim-lineStrong bg-bim-surface hover:border-bim-brand"
                      }`}
                    >
                      <FolderX className="mt-0.5 h-4 w-4 shrink-0 text-bim-warn" strokeWidth={2} />
                      <div className="min-w-0 flex-1">
                        <div className="flex flex-wrap items-center justify-between gap-1">
                          <span className="text-xs font-bold text-bim-ink">
                            {isTH
                              ? `ระงับเฉพาะโปรเจกต์นี้ (${project.projectCode})`
                              : `This Project Only (${project.projectCode})`}
                          </span>
                          <span className="rounded-full border border-amber-300 bg-amber-50 px-1.5 py-0.5 text-[9.5px] font-bold text-bim-warn">
                            TeamAdmin / Super Admin
                          </span>
                        </div>
                        <p className="mt-0.5 text-[11px] text-bim-ink2">
                          {isTH
                            ? "ปิดกั้นการเข้าดูและซิงก์เฉพาะโปรเจกต์นี้ สมาชิกยังเข้าโปรเจกต์อื่นที่ตัวเองอยู่ได้ปกติ"
                            : "Blocks access and sync in this project only; member retains access to other projects."}
                        </p>
                      </div>
                    </button>
                  </RichTooltip>

                  <RichTooltip layout="contents" title={isTH ? "ระงับทั้งระบบ" : "Suspend globally"}
                    description={isTH ? "กำหนดให้การระงับบัญชีมีผลทั้งพอร์ทัล" : "Apply this account suspension across the portal."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      disabled={!currentUser.isSuperAdmin || savingSuspension}
                      onClick={() => {
                        if (currentUser.isSuperAdmin) setSuspendScopeChoice("global");
                      }}
                      className={`flex w-full items-start gap-2.5 rounded-lg border p-2.5 text-left transition-colors ${
                        !currentUser.isSuperAdmin
                          ? "cursor-not-allowed border-bim-line bg-bim-surfaceAlt opacity-60"
                          : suspendScopeChoice === "global"
                            ? "cursor-pointer border-red-600 bg-bim-dangerSoft"
                            : "cursor-pointer border-bim-lineStrong bg-bim-surface hover:border-bim-brand"
                      }`}
                    >
                      <ShieldOff className="mt-0.5 h-4 w-4 shrink-0 text-bim-danger" strokeWidth={2} />
                      <div className="min-w-0 flex-1">
                        <div className="flex flex-wrap items-center justify-between gap-1">
                          <span className="text-xs font-bold text-bim-ink">
                            {isTH
                              ? "ระงับทั้งบัญชี (ทุกโปรเจกต์ + Desktop)"
                              : "Entire Account (All Projects + Desktop)"}
                          </span>
                          <span className="rounded-full border border-bim-gold/35 bg-bim-goldSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-gold">
                            {currentUser.isSuperAdmin
                              ? isTH
                                ? "เฉพาะ Super Admin"
                                : "Super Admin Only"
                              : isTH
                                ? "ล็อก (ต้องใช้ Super Admin)"
                                : "Locked (Super Admin)"}
                          </span>
                        </div>
                        <p className="mt-0.5 text-[11px] text-bim-ink2">
                          {isTH
                            ? "ล็อกการเข้าสู่ระบบทั้ง Web Portal และ Desktop Sync ทุกโปรเจกต์ทันที (สำหรับลาออก / เครื่องหาย)"
                            : "Immediately blocks all Web Portal projects and Desktop Sync tokens across the system."}
                        </p>
                      </div>
                    </button>
                  </RichTooltip>
                </div>

                <div>
                  <label className="mb-1 block text-[11px] font-bold text-bim-ink2">
                    {isTH
                      ? "เหตุผล (ไม่บังคับ — จะแสดงให้ผู้ดูแลทีมและสมาชิกเห็น)"
                      : "Reason (Optional — shown to admins and member)"}
                  </label>
                  <input
                    type="text"
                    value={suspendReasonInput}
                    onChange={(e) => setSuspendReasonInput(e.target.value)}
                    maxLength={240}
                    disabled={savingSuspension}
                    placeholder={
                      isTH
                        ? "เช่น จบช่วงงานก่อสร้าง / ลาออกจากบริษัท"
                        : "e.g. Phase completed / Left organization"
                    }
                    className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                  />
                </div>
              </div>

              <div className="flex items-center justify-end gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-3">
                <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                  description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={savingSuspension}
                    onClick={() => setPendingSuspendMember(null)}
                    className="h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                  >
                    {isTH ? "ยกเลิก" : "Cancel"}
                  </button>
                </RichTooltip>
                <RichTooltip layout="contents" title={isTH ? "ยืนยันการระงับ" : "Confirm suspension"}
                  description={isTH ? "ระงับบัญชีตามขอบเขตที่เลือก" : "Apply the selected account suspension scope."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="submit"
                    disabled={savingSuspension}
                    className={`inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg px-4 text-xs font-semibold text-white transition-colors disabled:opacity-60 ${
                      suspendScopeChoice === "global" && currentUser.isSuperAdmin
                        ? "bg-red-600 hover:bg-red-700"
                        : "bg-amber-700 hover:bg-amber-800"
                    }`}
                  >
                    {savingSuspension ? (
                      <Loader2 className="h-3.5 w-3.5 animate-spin" />
                    ) : (
                      <Ban className="h-3.5 w-3.5" strokeWidth={2} />
                    )}
                    <span>
                      {suspendScopeChoice === "global" && currentUser.isSuperAdmin
                        ? isTH
                          ? "ระงับทั้งบัญชี (Global)"
                          : "Suspend Entire Account"
                        : isTH
                          ? "ระงับโปรเจกต์นี้"
                          : "Suspend in Project"}
                    </span>
                  </button>
                </RichTooltip>
              </div>
            </form>
          </div>
        )}

        {directoryDraft && cloudDirectory?.canEdit && onUpdateDirectoryMember && (
          <div className="absolute inset-0 z-20 flex justify-end bg-bim-ink/35">
            <form role="dialog" aria-modal="true" aria-labelledby={directoryHeadingId}
              className="flex h-full w-full max-w-[440px] flex-col gap-3 overflow-auto border-l border-bim-lineStrong bg-bim-surface p-4 shadow-2xl"
              onKeyDown={(event) => {
                if (event.key === "Escape" && !savingDirectory) {
                  event.stopPropagation();
                  setDirectoryDraft(null);
                }
              }}
              onSubmit={async (event) => {
                event.preventDefault();
                if (savingDirectory) return;
                setSavingDirectory(true);
                setDirectoryError(false);
                const { email, directoryRole, department, disciplineCode } = directoryDraft;
                try {
                  if (await onUpdateDirectoryMember(project.id, { email, directoryRole, department, disciplineCode })) {
                    setDirectoryDraft(null);
                    setFeedbackMsg({ kind: "ok", text: isTH ? "บันทึกข้อมูลทีมแล้ว" : "Project directory updated." });
                  } else {
                    setDirectoryError(true);
                  }
                } finally {
                  setSavingDirectory(false);
                }
              }}>
              <div>
                <h2 id={directoryHeadingId} className="text-sm font-bold text-bim-ink">{isTH ? "แก้ไขข้อมูลทีมในโปรเจกต์" : "Edit project directory entry"}</h2>
                <p className="text-xs text-bim-ink2">{directoryDraft.displayName} · {directoryDraft.email}</p>
              </div>
              <fieldset disabled={savingDirectory} className="grid gap-3 text-xs font-semibold text-bim-ink">
                <label className="grid gap-1">{isTH ? "ตำแหน่งงาน" : "Position / Role"}
                  <input autoFocus list={roleListId} maxLength={180} value={directoryDraft.directoryRole}
                    className="h-9 rounded-md border border-bim-lineStrong px-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    onChange={(event) => setDirectoryDraft({ ...directoryDraft, directoryRole: event.target.value })} />
                </label>
                <datalist id={roleListId}>
                  {[...new Set(cloudDirectory.rolePresets.map((preset) => preset.role))]
                    .map((role) => <option key={role} value={role} />)}
                </datalist>
                <label className="grid gap-1">{isTH ? "แผนก / บริษัท" : "Department"}
                  <input maxLength={180} value={directoryDraft.department}
                    className="h-9 rounded-md border border-bim-lineStrong px-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    onChange={(event) => setDirectoryDraft({ ...directoryDraft, department: event.target.value })} />
                </label>
                <label className="grid gap-1">{isTH ? "รหัสสาขางาน" : "Discipline code"}
                  <input maxLength={32} placeholder="BIM / MEP / ST / AR" value={directoryDraft.disciplineCode}
                    className="h-9 rounded-md border border-bim-lineStrong px-2 font-mono focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    onChange={(event) => setDirectoryDraft({ ...directoryDraft, disciplineCode: event.target.value.toUpperCase() })} />
                </label>
              </fieldset>
              {directoryError && <p role="alert" className="text-xs text-bim-danger">
                {isTH ? "บันทึกไม่สำเร็จ ลองใหม่อีกครั้ง" : "Could not save the project directory. Try again."}</p>}
              <div className="mt-auto flex justify-end gap-2">
                <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                  description={isTH ? "ปิดแผงและทิ้งการแก้ไขในครั้งนี้" : "Close the drawer and discard these edits."}
                  hint={isTH ? "กด Escape เพื่อปิด" : "Press Escape to close."}>
                  <button type="button" disabled={savingDirectory} onClick={() => setDirectoryDraft(null)}
                    className="h-9 cursor-pointer rounded-md border border-bim-lineStrong px-3 text-xs font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:opacity-50">
                    {isTH ? "ยกเลิก" : "Cancel"}
                  </button>
                </RichTooltip>
                <RichTooltip layout="contents" title={isTH ? "บันทึก" : "Save"}
                  description={isTH ? "อัปเดตข้อมูลของสมาชิกในโปรเจกต์นี้" : "Update this member’s information for the current project."}
                  hint={isTH ? "กด Enter เพื่อบันทึก" : "Press Enter to save."}>
                  <button type="submit" disabled={savingDirectory}
                    className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:opacity-50">
                    {savingDirectory ? <Loader2 className="h-3.5 w-3.5 animate-spin motion-reduce:animate-none" /> : <Save className="h-3.5 w-3.5" />}
                    {isTH ? "บันทึก" : "Save"}
                  </button>
                </RichTooltip>
              </div>
            </form>
          </div>
        )}

        {/* Slide-Over Member Profile Editor Drawer (Super Admin & TeamAdmin for non-Super-Admin targets) */}
        {editingMember &&
          canModifyTargetMember(
            currentUser,
            project.id,
            members,
            editingMember.email,
            superAdminEmails
          ).allowed && (
          <div
            className="absolute inset-0 z-20 flex justify-end bg-bim-ink/35 backdrop-blur-[1.5px]"
            onClick={() => {
              if (!savingMemberProfile) {
                setEditingMember(null);
                setDrawerError("");
              }
            }}
          >
            <form
              onSubmit={(e) => void handleSaveMemberProfile(e)}
              onClick={(e) => e.stopPropagation()}
              className="flex h-full w-full max-w-[440px] flex-col border-l border-bim-lineStrong bg-bim-surface shadow-2xl"
              aria-label={isTH ? "แก้ไขโปรไฟล์สมาชิก" : "Edit Member Profile"}
            >
              {/* Drawer Header */}
              <div className="flex items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
                <div className="flex min-w-0 items-center gap-2.5">
                  <div
                    style={{ backgroundColor: drawerAvatarColor }}
                    className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full text-xs font-bold text-white shadow-xs"
                  >
                    {getInitials(editDisplayName || editingMember.email)}
                  </div>
                  <div className="min-w-0">
                    <div className="flex items-center gap-1.5">
                      <span className="truncate text-[13px] font-bold text-bim-ink">
                        {isTH ? "แก้ไขโปรไฟล์สมาชิก" : "Edit Member Profile"}
                      </span>
                      <span
                        className={`rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${
                          isDrawerInvited
                            ? "bg-bim-warnSoft text-bim-warn"
                            : "bg-bim-successSoft text-bim-success"
                        }`}
                      >
                        {editStatus}
                      </span>
                    </div>
                    <div className="truncate font-mono text-[11px] text-bim-ink3">
                      {editingMember.email}
                    </div>
                  </div>
                </div>

                <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                  description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={savingMemberProfile}
                    onClick={() => {
                      setEditingMember(null);
                      setDrawerError("");
                    }}
                    aria-label={isTH ? "ปิดหน้าต่างแก้ไขโปรไฟล์" : "Close member profile drawer"}
                    className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                  >
                    <X className="h-3.5 w-3.5" strokeWidth={2.2} />
                  </button>
                </RichTooltip>
              </div>

              {/* Drawer Body */}
              <div className="flex-1 space-y-3 overflow-y-auto px-4 py-3.5">
                {loadingMemberProfile && (
                  <div className="flex items-center gap-2 rounded-lg border border-bim-line bg-bim-surfaceAlt px-3 py-2 text-[11px] font-semibold text-bim-ink2">
                    <Loader2 className="h-3.5 w-3.5 animate-spin text-bim-brand" />
                    <span>
                      {isTH ? "กำลังดึงข้อมูลล่าสุดจาก Cloud..." : "Loading latest cloud profile..."}
                    </span>
                  </div>
                )}

                {drawerError && (
                  <div
                    role="alert"
                    className="rounded-lg border border-bim-danger/30 bg-bim-dangerSoft px-3 py-2 text-[11.5px] font-semibold text-bim-danger"
                  >
                    {drawerError}
                  </div>
                )}

                <div
                  className={`flex items-start gap-2 rounded-lg border px-3 py-2 text-[11px] font-medium ${
                    isDrawerInvited
                      ? "border-amber-300 bg-bim-warnSoft text-bim-warn"
                      : "border-sky-200 bg-sky-50 text-bim-brandDark"
                  }`}
                >
                  <Info className="mt-0.5 h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                  <span>
                    {isDrawerInvited
                      ? isTH
                        ? "สมาชิกนี้ยังไม่เคย Login ครั้งแรก (Invited) สามารถตั้งชื่อแสดงผล ตำแหน่ง และบริษัทล่วงหน้าไว้ในโปรเจกต์ได้ทันที"
                        : "This member has not signed in yet (Invited). Display name, discipline, and company will be pre-configured in project records."
                      : isTH
                        ? "บัญชี Active — การบันทึกจะอัปเดต Supabase Cloud Auth และซิงก์ชื่อไปยังทุกโปรเจกต์ของสมาชิกนี้"
                        : "Active account — saving updates Supabase Cloud Auth and syncs the display name across projects."}
                  </span>
                </div>

                {/* Avatar Color Swatches */}
                <div className="flex items-center justify-between gap-3 rounded-lg border border-bim-line bg-bim-surface p-3">
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "สีประจำตัว Avatar" : "Avatar Accent Color"}
                    </div>
                    <div className="text-[10.5px] text-bim-ink3">
                      {isTH
                        ? "แสดงที่แถบด้านบนและรายชื่อสมาชิก"
                        : "Displayed in header and member lists"}
                    </div>
                  </div>
                  <div className="flex items-center gap-1.5">
                    {AVATAR_TONES.map((tone) => {
                      const hex = AVATAR_TONE_HEX[tone.id];
                      const selected = editAvatarTone === tone.id;
                      return (
                        <RichTooltip layout="contents" key={tone.id} title={isTH ? "สีรูปโปรไฟล์" : "Avatar color"}
                          description={isTH ? "เลือกสีที่จะใช้กับรูปโปรไฟล์ของสมาชิก" : "Choose the color to use for this member’s avatar."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <button
                            type="button"
                            disabled={isDrawerInvited || savingMemberProfile}
                            onClick={() => setEditAvatarTone(tone.id)}
                            aria-label={isTH ? tone.labelTh : tone.labelEn}
                            style={{ backgroundColor: hex }}
                            className={`inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-full text-white transition-shadow disabled:cursor-not-allowed disabled:opacity-45 ${
                              selected ? "ring-2 ring-bim-ink ring-offset-2" : ""
                            }`}
                          >
                            {selected && <Check className="h-3.5 w-3.5" strokeWidth={3} />}
                          </button>
                        </RichTooltip>
                      );
                    })}
                  </div>
                </div>

                {/* Form Grid */}
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <div>
                    <label className="mb-1 block text-[10.5px] font-bold text-bim-ink2">
                      {isTH ? "ชื่อแสดงผล (Display Name) *" : "Display Name *"}
                    </label>
                    <input
                      type="text"
                      value={editDisplayName}
                      onChange={(e) => setEditDisplayName(e.target.value)}
                      maxLength={80}
                      disabled={savingMemberProfile}
                      className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                    />
                  </div>

                  <div>
                    <label className="mb-1 block text-[10.5px] font-bold text-bim-ink2">
                      {isTH ? "อีเมลบัญชี (อ่านอย่างเดียว)" : "Account Email (Read-Only)"}
                    </label>
                    <input
                      type="text"
                      value={editingMember.email}
                      readOnly
                      className="h-9 w-full cursor-default rounded-lg border border-bim-line bg-bim-surfaceAlt px-2.5 font-mono text-[11px] text-bim-ink3"
                    />
                  </div>

                  <div>
                    <label className="mb-1 block text-[10.5px] font-bold text-bim-ink2">
                      {isTH ? "ตำแหน่ง / สายงาน (Discipline)" : "Discipline / Job Role"}
                    </label>
                    <select
                      value={editJobRole}
                      onChange={(e) => setEditJobRole(e.target.value)}
                      disabled={savingMemberProfile}
                      className="h-9 w-full cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                    >
                      <option value="">{isTH ? "— ไม่ระบุ —" : "— Unspecified —"}</option>
                      {hasCustomJobRole && (
                        <option value={editJobRole.trim()}>{editJobRole.trim()}</option>
                      )}
                      {USER_JOB_ROLE_OPTIONS.map((opt) => (
                        <option key={opt} value={opt}>
                          {opt}
                        </option>
                      ))}
                    </select>
                  </div>

                  <div>
                    <label className="mb-1 block text-[10.5px] font-bold text-bim-ink2">
                      {isTH ? "บริษัท / องค์กร" : "Company / Organization"}
                    </label>
                    <input
                      type="text"
                      value={editCompany}
                      onChange={(e) => setEditCompany(e.target.value)}
                      maxLength={120}
                      placeholder="CN-Thai Engineering"
                      disabled={savingMemberProfile}
                      className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                    />
                  </div>
                </div>

                {/* Default Language */}
                <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-line bg-bim-surface p-3">
                  <div className="text-xs font-bold text-bim-ink">
                    {isTH ? "ภาษาเริ่มต้น (Default Language)" : "Default Language"}
                  </div>
                  <div className="inline-flex rounded-lg border border-bim-lineStrong bg-bim-surfaceAlt p-0.5">
                    {(["th", "en"] as const).map((lng) => (
                      <RichTooltip layout="contents" key={lng} title={isTH ? "ภาษาที่ต้องการ" : "Preferred language"}
                        description={isTH ? "ตั้งค่าภาษาเริ่มต้นของสมาชิก" : "Set the member’s default interface language."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          disabled={isDrawerInvited || savingMemberProfile}
                          onClick={() => setEditDefaultLang(lng)}
                          className={`h-7 cursor-pointer rounded-md px-2.5 text-[11px] font-semibold transition-colors disabled:cursor-not-allowed disabled:opacity-45 ${
                            editDefaultLang === lng
                              ? "bg-bim-surface text-bim-brandDark shadow-xs"
                              : "text-bim-ink2 hover:text-bim-ink"
                          }`}
                        >
                          {lng === "th" ? "ไทย (TH)" : "English (EN)"}
                        </button>
                      </RichTooltip>
                    ))}
                  </div>
                </div>

                {/* Notification Preferences */}
                <div className="rounded-lg border border-bim-line bg-bim-surface p-3">
                  <div className="mb-2 text-xs font-bold text-bim-ink">
                    {isTH ? "การแจ้งเตือนที่ต้องการรับ" : "Notification Preferences"}
                  </div>
                  <div className="space-y-2">
                    <label className="flex cursor-pointer items-center justify-between gap-2 text-xs text-bim-ink2">
                      <span>
                        {isTH ? "เมื่อถูก @Mention ในคอมเมนต์" : "When @Mentioned in comments"}
                      </span>
                      <input
                        type="checkbox"
                        checked={editNotifPrefs.mentions}
                        disabled={isDrawerInvited || savingMemberProfile}
                        onChange={(e) =>
                          setEditNotifPrefs((p) => ({ ...p, mentions: e.target.checked }))
                        }
                        className="h-4 w-4 cursor-pointer accent-bim-brand"
                      />
                    </label>
                    <label className="flex cursor-pointer items-center justify-between gap-2 text-xs text-bim-ink2">
                      <span>
                        {isTH
                          ? "เมื่อได้รับมอบหมายประเด็นใหม่ (Assignee)"
                          : "When assigned to an issue"}
                      </span>
                      <input
                        type="checkbox"
                        checked={editNotifPrefs.assigned}
                        disabled={isDrawerInvited || savingMemberProfile}
                        onChange={(e) =>
                          setEditNotifPrefs((p) => ({ ...p, assigned: e.target.checked }))
                        }
                        className="h-4 w-4 cursor-pointer accent-bim-brand"
                      />
                    </label>
                    <label className="flex cursor-pointer items-center justify-between gap-2 text-xs text-bim-ink2">
                      <span>
                        {isTH
                          ? "เมื่อสถานะประเด็นหรือรูป After ถูกอัปเดต"
                          : "When issue status or After photo updates"}
                      </span>
                      <input
                        type="checkbox"
                        checked={editNotifPrefs.statusChanges}
                        disabled={isDrawerInvited || savingMemberProfile}
                        onChange={(e) =>
                          setEditNotifPrefs((p) => ({
                            ...p,
                            statusChanges: e.target.checked,
                          }))
                        }
                        className="h-4 w-4 cursor-pointer accent-bim-brand"
                      />
                    </label>
                  </div>
                </div>
              </div>

              {/* Drawer Footer */}
              <div className="flex items-center justify-end gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-3">
                <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                  description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={savingMemberProfile}
                    onClick={() => {
                      setEditingMember(null);
                      setDrawerError("");
                    }}
                    className="h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                  >
                    {isTH ? "ยกเลิก" : "Cancel"}
                  </button>
                </RichTooltip>
                <RichTooltip layout="contents" title={isTH ? "บันทึก" : "Save"}
                  description={isTH ? "ใช้การเปลี่ยนแปลงที่กรอกไว้" : "Apply the changes entered here."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="submit"
                    disabled={savingMemberProfile || loadingMemberProfile}
                    className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg bg-bim-brand px-4 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-60"
                  >
                    {savingMemberProfile ? (
                      <Loader2 className="h-3.5 w-3.5 animate-spin" />
                    ) : (
                      <Save className="h-3.5 w-3.5" strokeWidth={2} />
                    )}
                    <span>
                      {savingMemberProfile
                        ? isTH
                          ? "กำลังบันทึก..."
                          : "Saving..."
                        : isTH
                          ? "บันทึกโปรไฟล์สมาชิก"
                          : "Save Member Profile"}
                    </span>
                  </button>
                </RichTooltip>
              </div>
            </form>
          </div>
        )}
      </div>
    </div>
  );
}
