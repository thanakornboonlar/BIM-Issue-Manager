"use client";

import React, { useMemo, useState } from "react";
import { Lock } from "lucide-react";
import {
  canRemoveOrDemoteMember,
  canRemoveSuperAdmin,
  getInitials,
  inferEmailProviderHint,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  type AuthUserSession,
  type GuestShareLinkRecord,
  type ProjectMemberRecord,
  type ProjectRole,
} from "@/lib/auth-rbac";
import type { ProjectWorkspace } from "@/lib/types";

interface ProjectMembersModalProps {
  lang: "th" | "en";
  isOpen: boolean;
  onClose: () => void;
  currentUser: AuthUserSession;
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
  onAddSuperAdmin: (email: string) => Promise<string | null> | string | null;
  onRemoveSuperAdmin: (email: string) => Promise<string | null> | string | null;
  onCreateShareLink: (projectId: string, label: string) => void;
  onRevokeShareLink: (linkId: string) => void;
}

export function ProjectMembersModal({
  lang,
  isOpen,
  onClose,
  currentUser,
  project,
  members,
  superAdminEmails,
  shareLinks,
  onInviteMember,
  onChangeMemberRole,
  onRemoveMember,
  onAddSuperAdmin,
  onRemoveSuperAdmin,
  onCreateShareLink,
  onRevokeShareLink,
}: ProjectMembersModalProps) {
  const isTH = lang === "th";
  const [activeTab, setActiveTab] = useState<"members" | "links" | "superadmins">("members");
  const [inviteEmail, setInviteEmail] = useState("");
  const [inviteRole, setInviteRole] = useState<ProjectRole>("Assignee");
  const [inviteDirRole, setInviteDirRole] = useState("Auto match by email");
  const [newSuperAdminEmail, setNewSuperAdminEmail] = useState("");
  const [newShareLabel, setNewShareLabel] = useState("");
  const [copiedTokenId, setCopiedTokenId] = useState<string | null>(null);
  const [feedbackMsg, setFeedbackMsg] = useState<{ kind: "err" | "ok"; text: string } | null>(null);

  const projectMembers = useMemo(
    () => members.filter((m) => m.projectId === project.id),
    [members, project.id]
  );

  const projectLinks = useMemo(
    () => shareLinks.filter((s) => s.projectId === project.id),
    [shareLinks, project.id]
  );

  if (!isOpen) return null;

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
        text: isTH ? "อีเมลนี้อยู่ในสมาชิกของโปรเจกต์แล้ว" : "This email is already a member of this project.",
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
    const guard = canRemoveOrDemoteMember(members, memberId, nextRole);
    if (!guard.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH ? "ไม่สามารถลดสิทธิ์ TeamAdmin คนสุดท้ายของโปรเจกต์ได้" : guard.reason ?? "Action blocked.",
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
    const guard = canRemoveOrDemoteMember(members, memberId);
    if (!guard.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH ? "ไม่สามารถลบ TeamAdmin คนสุดท้ายของโปรเจกต์ได้" : guard.reason ?? "Action blocked.",
      });
      return;
    }
    const err = await onRemoveMember(memberId);
    if (err) {
      setFeedbackMsg({ kind: "err", text: err });
    }
  };

  const handleAddSuper = async (e: React.FormEvent) => {
    e.preventDefault();
    setFeedbackMsg(null);
    const clean = normalizeEmail(newSuperAdminEmail);
    if (!clean || !clean.includes("@")) {
      setFeedbackMsg({ kind: "err", text: isTH ? "กรุณากรอกอีเมลให้ถูกต้อง" : "Enter a valid email." });
      return;
    }
    const err = await onAddSuperAdmin(clean);
    if (err) {
      setFeedbackMsg({ kind: "err", text: err });
    } else {
      setNewSuperAdminEmail("");
      setFeedbackMsg({
        kind: "ok",
        text: isTH ? `เพิ่ม Super Admin: ${clean}` : `Added Super Admin: ${clean}`,
      });
    }
  };

  const handleDeleteSuper = async (email: string) => {
    setFeedbackMsg(null);
    if (isBuiltInSuperAdminEmail(email)) {
      setFeedbackMsg({
        kind: "err",
        text: isTH
          ? "บัญชีผู้สร้างระบบหลักทั้ง 3 อีเมลถูกล็อกถาวร ไม่สามารถถอดสิทธิ์ได้"
          : "System Owner Super Admin is permanently locked and cannot be removed.",
      });
      return;
    }
    const guard = canRemoveSuperAdmin(superAdminEmails, email);
    if (!guard.allowed) {
      setFeedbackMsg({
        kind: "err",
        text: isTH ? "ไม่สามารถลบ Super Admin คนสุดท้ายของระบบได้" : guard.reason ?? "Action blocked.",
      });
      return;
    }
    const err = await onRemoveSuperAdmin(email);
    if (err) setFeedbackMsg({ kind: "err", text: err });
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

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-bim-ink/40 p-4"
      onClick={onClose}
    >
      <div
        className="flex max-h-[88vh] w-full max-w-4xl flex-col overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-xl"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h2 className="text-sm font-bold text-bim-ink">
                👥 {isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Members & Access Control"}
              </h2>
              <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
                {project.projectCode} · {project.projectName}
              </span>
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
            className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink2 hover:bg-bim-surfaceAlt"
          >
            ✕ {isTH ? "ปิด" : "Close"}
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
            className={`h-8 rounded-md px-3 text-xs font-semibold ${
              activeTab === "members"
                ? "bg-bim-brand text-white"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt"
            }`}
          >
            👥 {isTH ? `สมาชิกโปรเจกต์ (${projectMembers.length})` : `Project Members (${projectMembers.length})`}
          </button>
          <button
            type="button"
            onClick={() => {
              setActiveTab("links");
              setFeedbackMsg(null);
            }}
            className={`h-8 rounded-md px-3 text-xs font-semibold ${
              activeTab === "links"
                ? "bg-bim-brand text-white"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt"
            }`}
          >
            🔗 {isTH ? `ลิงก์แขก Read-Only (${projectLinks.length})` : `Guest Share Links (${projectLinks.length})`}
          </button>
          {currentUser.isSuperAdmin && (
            <button
              type="button"
              onClick={() => {
                setActiveTab("superadmins");
                setFeedbackMsg(null);
              }}
              className={`h-8 rounded-md px-3 text-xs font-semibold ${
                activeTab === "superadmins"
                  ? "bg-bim-brand text-white"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              👑 {isTH ? `Super Admin ระบบ (${superAdminEmails.length})` : `Global Super Admins (${superAdminEmails.length})`}
            </button>
          )}
        </div>

        {/* Feedback Banner */}
        {feedbackMsg && (
          <div
            className={`mx-4 mt-3 rounded-md border px-3 py-2 text-xs font-semibold ${
              feedbackMsg.kind === "err"
                ? "border-bim-danger/30 bg-bim-dangerSoft text-bim-danger"
                : "border-bim-success/30 bg-bim-successSoft text-bim-success"
            }`}
          >
            {feedbackMsg.text}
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
                    {isTH ? "อีเมลทีมงาน (GMAIL / OUTLOOK / เมลบริษัท)" : "TEAM EMAIL (GMAIL / OUTLOOK / CORPORATE)"}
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
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink"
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
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink"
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
                  className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  + {isTH ? "เชิญสมาชิก" : "Invite"}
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
                      return (
                        <tr
                          key={m.id}
                          className={`border-b border-bim-line last:border-b-0 ${
                            i % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"
                          }`}
                        >
                          <td className="px-3 py-2">
                            <div className="flex items-center gap-2">
                              <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-bim-brand text-[10px] font-bold text-white">
                                {getInitials(m.displayName || m.email)}
                              </span>
                              <div>
                                <div className="font-bold text-bim-ink">{m.displayName}</div>
                                <div className="text-[10px] text-bim-ink3">{m.directoryRole || "BIM Member"}</div>
                              </div>
                            </div>
                          </td>
                          <td className="px-3 py-2 font-mono text-[11px] text-bim-ink">{m.email}</td>
                          <td className="px-3 py-2">
                            <span className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${provPill}`}>
                              {provider}
                            </span>
                          </td>
                          <td className="px-3 py-2">
                            <select
                              value={m.role}
                              onChange={(e) => void handleRoleUpdate(m.id, e.target.value as ProjectRole)}
                              className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold text-bim-ink"
                            >
                              <option value="TeamAdmin">TeamAdmin</option>
                              <option value="Assignee">Assignee</option>
                              <option value="Watcher">Watcher</option>
                            </select>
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
                            <button
                              type="button"
                              onClick={() => void handleDeleteMember(m.id)}
                              className="h-7 rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger hover:bg-bim-dangerSoft/80"
                            >
                              {isTH ? "นำออก" : "Remove"}
                            </button>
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
                    {isTH ? "ชื่อเรียกสำหรับลิงก์แชร์ (READ-ONLY)" : "SHARE LINK LABEL (READ-ONLY)"}
                  </label>
                  <input
                    type="text"
                    value={newShareLabel}
                    onChange={(e) => setNewShareLabel(e.target.value)}
                    placeholder={isTH ? "เช่น ประชุมตรวจงานประจำสัปดาห์" : "e.g. Weekly Coordination Review"}
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink"
                  />
                </div>
                <button
                  type="button"
                  onClick={() => {
                    onCreateShareLink(
                      project.id,
                      newShareLabel.trim() || (isTH ? "ลิงก์แขก Read-Only" : "Guest Read-Only Link")
                    );
                    setNewShareLabel("");
                    setFeedbackMsg({
                      kind: "ok",
                      text: isTH ? "สร้าง Guest Share Link ใหม่แล้ว" : "Created new Guest Share Link.",
                    });
                  }}
                  className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  + {isTH ? "สร้างลิงก์แชร์" : "Create Link"}
                </button>
              </div>

              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {projectLinks.length === 0 ? (
                  <div className="p-6 text-center text-xs text-bim-ink3">
                    {isTH ? "ยังไม่มีลิงก์แชร์สำหรับโปรเจกต์นี้" : "No guest share links created yet."}
                  </div>
                ) : (
                  projectLinks.map((lnk) => (
                    <div key={lnk.id} className="flex flex-wrap items-center justify-between gap-2 p-3">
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
                          className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                        >
                          {copiedTokenId === lnk.id
                            ? isTH
                              ? "✓ คัดลอกแล้ว"
                              : "✓ Copied"
                            : isTH
                            ? "📋 คัดลอกลิงก์"
                            : "📋 Copy URL"}
                        </button>
                        <button
                          type="button"
                          onClick={() => onRevokeShareLink(lnk.id)}
                          className="h-7 rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger"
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
              <div className="rounded-lg border border-bim-gold/40 bg-bim-goldSoft px-3 py-2 text-[11.5px] text-bim-gold">
                👑{" "}
                {isTH
                  ? "แบบ A: เฉพาะ Global Super Admin ที่สร้าง/ลบ Project ใหม่ และแต่งตั้ง Super Admin ท่านอื่นได้ (ระบบป้องกันการลบ Super Admin คนสุดท้าย)"
                  : "Option A: Only Global Super Admins can create/delete projects or manage other Super Admins (last Super Admin is protected)."}
              </div>

              <form
                onSubmit={(e) => void handleAddSuper(e)}
                className="flex flex-wrap items-end gap-2 rounded-lg border border-bim-line bg-bim-surfaceAlt p-3"
              >
                <div className="min-w-[240px] flex-1">
                  <label className="mb-1 block text-[10px] font-bold uppercase text-bim-ink2">
                    {isTH ? "เพิ่มอีเมล SUPER ADMIN ใหม่ (app_admins)" : "ADD GLOBAL SUPER ADMIN EMAIL"}
                  </label>
                  <input
                    type="email"
                    value={newSuperAdminEmail}
                    onChange={(e) => setNewSuperAdminEmail(e.target.value)}
                    placeholder="director@company.co.th"
                    className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink"
                  />
                </div>
                <button
                  type="submit"
                  className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  + {isTH ? "เพิ่ม Super Admin" : "Add Super Admin"}
                </button>
              </form>

              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {superAdminEmails.map((em) => {
                  const lockedOwner = isBuiltInSuperAdminEmail(em);
                  return (
                    <div key={em} className="flex items-center justify-between px-3 py-2.5 text-xs">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                          Super Admin
                        </span>
                        <span className="font-mono font-semibold text-bim-ink">{em}</span>
                        {lockedOwner && (
                          <span className="inline-flex items-center gap-1 rounded-full border border-bim-gold/30 bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                            <Lock className="h-2.5 w-2.5" />
                            <span>{isTH ? "ผู้สร้างระบบ · ล็อกถาวร" : "System Owner · Locked"}</span>
                          </span>
                        )}
                      </div>
                      {lockedOwner ? (
                        <span className="inline-flex items-center gap-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1 text-[10.5px] font-semibold text-bim-ink3">
                          <Lock className="h-3 w-3" />
                          <span>{isTH ? "ล็อกถาวร" : "Locked"}</span>
                        </span>
                      ) : (
                        <button
                          type="button"
                          onClick={() => void handleDeleteSuper(em)}
                          className="h-7 cursor-pointer rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger"
                        >
                          {isTH ? "นำออก" : "Remove"}
                        </button>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
