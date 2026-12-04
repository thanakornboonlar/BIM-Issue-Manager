"use client";

import React, { useEffect, useMemo, useState } from "react";
import {
  Check,
  Copy,
  Info,
  Link2,
  Loader2,
  Lock,
  Pencil,
  Plus,
  Save,
  Shield,
  Users,
  X,
} from "lucide-react";
import {
  AVATAR_TONE_HEX,
  BUILTIN_SUPER_ADMIN_EMAILS,
  canManageProjectMembers,
  canModifyTargetMember,
  canRemoveOrDemoteMember,
  DEFAULT_USER_NOTIF_PREFS,
  getInitials,
  inferEmailProviderHint,
  normalizeEmail,
  USER_JOB_ROLE_OPTIONS,
  type AuthUserSession,
  type AvatarToneId,
  type GuestShareLinkRecord,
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
  onInviteMember,
  onChangeMemberRole,
  onRemoveMember,
  onUpdateMemberProfile,
  onCreateShareLink,
  onRevokeShareLink,
}: ProjectMembersModalProps) {
  const isTH = lang === "th";
  const canManageTeam = canManageProjectMembers(currentUser, project.id, members);
  const canEditProfiles = canManageTeam;
  const [activeTab, setActiveTab] = useState<"members" | "links" | "superadmins">("members");
  const [inviteEmail, setInviteEmail] = useState("");
  const [inviteRole, setInviteRole] = useState<ProjectRole>("Assignee");
  const [inviteDirRole, setInviteDirRole] = useState("Auto match by email");
  const [newShareLabel, setNewShareLabel] = useState("");
  const [copiedTokenId, setCopiedTokenId] = useState<string | null>(null);
  const [feedbackMsg, setFeedbackMsg] = useState<{ kind: "err" | "ok"; text: string } | null>(null);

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

  const projectMembers = useMemo(
    () => members.filter((m) => m.projectId === project.id),
    [members, project.id]
  );

  const projectLinks = useMemo(
    () => shareLinks.filter((s) => s.projectId === project.id),
    [shareLinks, project.id]
  );

  useEffect(() => {
    if (!isOpen) {
      setEditingMember(null);
      setDrawerError("");
      setFeedbackMsg(null);
    }
  }, [isOpen]);

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") {
        if (editingMember) {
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
  }, [isOpen, editingMember, onClose]);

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

  const handleCopyShareUrl = (link: GuestShareLinkRecord) => {
    if (typeof window === "undefined") return;
    const url = new URL(window.location.href);
    url.searchParams.set("project", link.projectId);
    url.searchParams.set("mode", "view");
    url.searchParams.set("token", link.token);
    void navigator.clipboard?.writeText(url.toString());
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
        className="relative flex max-h-[90vh] w-full max-w-5xl flex-col overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-xl"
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

          <button
            type="button"
            onClick={onClose}
            className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
          >
            <X className="h-3.5 w-3.5" strokeWidth={2.1} />
            <span>{isTH ? "ปิด" : "Close"}</span>
          </button>
        </div>

        {/* Modal Tabs */}
        <div className="flex flex-wrap items-center gap-1 border-b border-bim-line bg-bim-surface px-4 py-2">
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
          {currentUser.isSuperAdmin && (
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
            <button
              type="button"
              onClick={() => setFeedbackMsg(null)}
              aria-label={isTH ? "ซ่อนการแจ้งเตือน" : "Dismiss message"}
              className="cursor-pointer rounded p-0.5 hover:bg-black/5"
            >
              <X className="h-3.5 w-3.5" strokeWidth={2} />
            </button>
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
                <button
                  type="submit"
                  className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <Plus className="h-3.5 w-3.5" strokeWidth={2.2} />
                  <span>{isTH ? "เชิญสมาชิก" : "Invite"}</span>
                </button>
              </form>

              <div className="overflow-x-auto rounded-lg border border-bim-line">
                <table className="w-full border-collapse text-left text-xs">
                  <thead>
                    <tr className="border-b border-bim-line bg-bim-surfaceAlt text-[11px] font-bold text-bim-ink2">
                      <th className="px-3 py-2">{isTH ? "ชื่อสมาชิก" : "Member"}</th>
                      <th className="px-3 py-2">{isTH ? "อีเมล" : "Email"}</th>
                      <th className="px-3 py-2">{isTH ? "ระบบ Login" : "Provider"}</th>
                      <th className="px-3 py-2">{isTH ? "บทบาท" : "Role"}</th>
                      <th className="px-3 py-2">{isTH ? "สถานะ" : "Status"}</th>
                      <th className="px-3 py-2 text-right">{isTH ? "จัดการ" : "Action"}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {projectMembers.map((m, i) => {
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
                        m.company || "",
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

                      return (
                        <tr
                          key={m.id}
                          className={`border-b border-bim-line last:border-b-0 ${
                            isEditingThis
                              ? "bg-sky-50/70"
                              : i % 2 === 1
                                ? "bg-bim-rowAlt"
                                : "bg-bim-surface"
                          }`}
                        >
                          <td className="px-3 py-2">
                            <div className="flex items-center gap-2">
                              <span
                                style={{ backgroundColor: avatarBg }}
                                className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full text-[10px] font-bold text-white"
                              >
                                {getInitials(m.displayName || m.email)}
                              </span>
                              <div className="min-w-0">
                                <div className="flex flex-wrap items-center gap-1.5">
                                  <span className="truncate font-bold text-bim-ink">
                                    {m.displayName}
                                  </span>
                                  {targetIsSuperAdmin && (
                                    <span className="inline-flex items-center gap-0.5 rounded-full border border-bim-gold/35 bg-bim-goldSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-gold">
                                      <Shield className="h-2.5 w-2.5" strokeWidth={2.2} />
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
                          <td className="px-3 py-2 font-mono text-[11px] text-bim-ink">
                            {m.email}
                          </td>
                          <td className="px-3 py-2">
                            <span className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${provPill}`}>
                              {provider}
                            </span>
                          </td>
                          <td className="px-3 py-2">
                            {lockedBySuperAdmin ? (
                              <RichTooltip
                                title={
                                  isTH
                                    ? "บทบาทถูกล็อกโดย Super Admin"
                                    : "Role Locked by Super Admin"
                                }
                                description={
                                  isTH
                                    ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถลดสิทธิ์หรือเปลี่ยนบทบาทของบัญชี Super Admin ได้"
                                    : "Super Admin outranks TeamAdmin — role cannot be modified."
                                }
                              >
                                <span className="inline-flex h-7 cursor-not-allowed items-center gap-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 text-[11px] font-semibold text-bim-ink2">
                                  <Lock className="h-3 w-3 text-bim-gold" strokeWidth={2} />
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
                          <td className="px-3 py-2">
                            <span
                              className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                m.status === "Active"
                                  ? "bg-bim-successSoft text-bim-success"
                                  : "bg-bim-warnSoft text-bim-warn"
                              }`}
                            >
                              {m.status}
                            </span>
                          </td>
                          <td className="px-3 py-2 text-right">
                            <div className="inline-flex items-center justify-end gap-1.5">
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
                                      ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขโปรไฟล์, เปลี่ยนบทบาท หรือลบออกได้"
                                      : "Super Admin outranks TeamAdmin — profile, role, and membership cannot be altered."
                                  }
                                >
                                  <span className="inline-flex h-7 cursor-not-allowed items-center gap-1 rounded border border-bim-gold/30 bg-bim-goldSoft px-2 text-[11px] font-semibold text-bim-gold">
                                    <Lock className="h-3 w-3" strokeWidth={2} />
                                    <span>{isTH ? "สิทธิ์สูงสุด (ล็อก)" : "Protected"}</span>
                                  </span>
                                </RichTooltip>
                              ) : (
                                <>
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
                                    >
                                      <button
                                        type="button"
                                        onClick={() => void openMemberProfileDrawer(m)}
                                        className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded border px-2 text-[11px] font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                                          isEditingThis
                                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-sky-50 hover:text-bim-brandDark"
                                        }`}
                                      >
                                        <Pencil className="h-3 w-3" strokeWidth={2} />
                                        <span>{isTH ? "แก้ไขโปรไฟล์" : "Edit Profile"}</span>
                                      </button>
                                    </RichTooltip>
                                  )}
                                  <button
                                    type="button"
                                    onClick={() => void handleDeleteMember(m.id)}
                                    className="h-7 cursor-pointer rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft/80 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-danger/30"
                                  >
                                    {isTH ? "นำออก" : "Remove"}
                                  </button>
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
                        <button
                          type="button"
                          onClick={() => onRevokeShareLink(lnk.id)}
                          className="h-7 cursor-pointer rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger"
                        >
                          {isTH ? "ยกเลิก" : "Revoke"}
                        </button>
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
                        <button
                          key={tone.id}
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
                      <button
                        key={lng}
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
              </div>
            </form>
          </div>
        )}
      </div>
    </div>
  );
}
