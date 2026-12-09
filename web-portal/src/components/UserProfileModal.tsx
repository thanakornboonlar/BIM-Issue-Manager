"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  ArrowRight,
  Bell,
  Building2,
  Camera,
  Check,
  CheckCircle2,
  FolderKanban,
  Globe,
  Laptop,
  Layers,
  Loader2,
  Lock,
  LogOut,
  MonitorSmartphone,
  RefreshCw,
  Search,
  Shield,
  ShieldCheck,
  Trash2,
  User,
  X,
} from "lucide-react";
import {
  AVATAR_TONE_HEX,
  DEFAULT_USER_NOTIF_PREFS,
  getInitials,
  type AuthUserSession,
  type AvatarToneId,
  type UserNotificationPrefs,
} from "@/lib/auth-rbac";
import { STANDARD_ROLE_PRESETS } from "@/lib/role-presets";
import { PresetComboBox } from "./ui/PresetComboBox";
import type { DesktopDeviceSummary } from "@/lib/desktop-auth-store";
import { isIssueOverdue } from "@/lib/issue-permissions";
import { portalAuthFetch } from "@/lib/auth-fetch";
import { createBrowserSupabase } from "@/lib/supabase";
import type { ProjectWorkspace } from "@/lib/types";

type ProfileTabId = "profile" | "projects" | "devices";

const AVATAR_TONES: Array<{ id: AvatarToneId; labelTh: string; labelEn: string }> = [
  { id: "brand", labelTh: "น้ำเงินหลัก", labelEn: "Engineering Blue" },
  { id: "teal", labelTh: "ฟ้าอมเขียว", labelEn: "Teal" },
  { id: "emerald", labelTh: "เขียวมรกต", labelEn: "Emerald" },
  { id: "slate", labelTh: "เทาเข้ม", labelEn: "Slate" },
];

export interface UserProfileModalProps {
  isOpen: boolean;
  onClose: () => void;
  lang: "th" | "en";
  authUser: AuthUserSession;
  authAccessToken: string | null;
  supabaseReady: boolean;
  projects: ProjectWorkspace[];
  activeProjectId: string;
  userRoleByProject: Record<string, string>;
  onProfileSaved: (updated: Partial<AuthUserSession>, nextLang?: "th" | "en") => void;
  onOpenProject: (projectId: string) => void;
  onSignOut: () => void;
}

function formatUtcShort(iso: string | null | undefined, isTH: boolean): string {
  if (!iso) return isTH ? "ยังไม่เคยใช้งาน" : "Never used";
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return iso;
  try {
    return new Date(ms).toLocaleString(isTH ? "th-TH" : "en-US", {
      year: "numeric",
      month: "short",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
    });
  } catch {
    return iso.slice(0, 16).replace("T", " ");
  }
}

function getRolePillStyle(role: string): string {
  if (role === "SuperAdmin" || role === "Super Admin") {
    return "bg-bim-goldSoft text-bim-gold border-[#FDE68A]";
  }
  if (role === "TeamAdmin") {
    return "bg-bim-brandSoft text-bim-brandDark border-[#BAE6FD]";
  }
  if (role === "Assignee") {
    return "bg-bim-infoSoft text-bim-info border-[#A5F3FC]";
  }
  return "bg-bim-neutralSoft text-bim-ink2 border-bim-line";
}

function formatRoleLabel(role: string, isTH: boolean): string {
  if (role === "SuperAdmin") return "Super Admin";
  if (role === "TeamAdmin") return isTH ? "Team Admin (ผู้ดูแลโปรเจกต์)" : "Team Admin";
  if (role === "Assignee") return isTH ? "Assignee (ผู้รับผิดชอบ)" : "Assignee";
  if (role === "Watcher") return isTH ? "Watcher (ผู้สังเกตการณ์)" : "Watcher";
  return role || (isTH ? "สมาชิก" : "Member");
}

export function UserProfileModal({
  isOpen,
  onClose,
  lang,
  authUser,
  authAccessToken,
  supabaseReady,
  projects,
  activeProjectId,
  userRoleByProject,
  onProfileSaved,
  onOpenProject,
  onSignOut,
}: UserProfileModalProps) {
  const isTH = lang === "th";
  const [activeTab, setActiveTab] = useState<ProfileTabId>("profile");

  // Tab 1: Profile & Identity state
  const [displayName, setDisplayName] = useState(authUser.displayName || "");
  const [jobRole, setJobRole] = useState(authUser.jobRole || "");
  const [company, setCompany] = useState(authUser.company || "");
  const [avatarTone, setAvatarTone] = useState<AvatarToneId>(authUser.avatarTone || "brand");
  const [defaultLang, setDefaultLang] = useState<"th" | "en">(authUser.defaultLang || lang);
  const [notifPrefs, setNotifPrefs] = useState<UserNotificationPrefs>(
    authUser.notifPrefs ?? { ...DEFAULT_USER_NOTIF_PREFS }
  );
  const [savingProfile, setSavingProfile] = useState(false);
  const [profileFeedback, setProfileFeedback] = useState<{
    kind: "ok" | "err";
    text: string;
  } | null>(null);

  // Tab 2: Projects & Roles search
  const [projectSearch, setProjectSearch] = useState("");

  // Tab 3: Desktop Devices state
  const [devices, setDevices] = useState<DesktopDeviceSummary[]>([]);
  const [devicesLoading, setDevicesLoading] = useState(false);
  const [devicesLoadedOnce, setDevicesLoadedOnce] = useState(false);
  const [devicesError, setDevicesError] = useState("");
  const [revokingId, setRevokingId] = useState<string | null>(null);
  const [confirmRevokeAll, setConfirmRevokeAll] = useState(false);
  const [revokingAll, setRevokingAll] = useState(false);

  // Sync form state whenever modal opens
  useEffect(() => {
    if (!isOpen) return;
    setDisplayName(authUser.displayName || "");
    setJobRole(authUser.jobRole || "");
    setCompany(authUser.company || "");
    setAvatarTone(authUser.avatarTone || "brand");
    setDefaultLang(authUser.defaultLang || lang);
    setNotifPrefs(authUser.notifPrefs ? { ...authUser.notifPrefs } : { ...DEFAULT_USER_NOTIF_PREFS });
    setProfileFeedback(null);
    setConfirmRevokeAll(false);
  }, [isOpen, authUser, lang]);

  // Escape key closes modal
  useEffect(() => {
    if (!isOpen) return;
    const onKey = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") onClose();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [isOpen, onClose]);

  const loadDesktopDevices = useCallback(async () => {
    setDevicesLoading(true);
    setDevicesError("");
    try {
      const headers: Record<string, string> = {};
      if (authAccessToken) headers.Authorization = `Bearer ${authAccessToken}`;
      const res = await portalAuthFetch(
        "/api/auth/desktop/devices",
        { headers },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        devices?: DesktopDeviceSummary[];
        error?: string;
      };
      if (!res.ok || !data.ok) {
        throw new Error(
          data.error ||
            (isTH ? "ไม่สามารถโหลดรายการอุปกรณ์ Desktop ได้" : "Failed to load desktop devices.")
        );
      }
      setDevices(Array.isArray(data.devices) ? data.devices : []);
      setDevicesLoadedOnce(true);
    } catch (err) {
      setDevicesError(
        err instanceof Error
          ? err.message
          : isTH
            ? "ไม่สามารถเชื่อมต่อเซิร์ฟเวอร์ได้"
            : "Could not reach server."
      );
    } finally {
      setDevicesLoading(false);
    }
  }, [authAccessToken, supabaseReady, isTH]);

  useEffect(() => {
    if (isOpen && activeTab === "devices" && !devicesLoadedOnce && !devicesLoading) {
      void loadDesktopDevices();
    }
  }, [isOpen, activeTab, devicesLoadedOnce, devicesLoading, loadDesktopDevices]);

  const handleSaveProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanName = displayName.trim();
    if (!cleanName) {
      setProfileFeedback({
        kind: "err",
        text: isTH ? "กรุณากรอกชื่อแสดงผล (Display Name)" : "Display name is required.",
      });
      return;
    }

    setSavingProfile(true);
    setProfileFeedback(null);
    const payload = {
      displayName: cleanName.slice(0, 80),
      jobRole: jobRole.trim().slice(0, 80),
      company: company.trim().slice(0, 120),
      avatarTone,
      defaultLang,
      notifPrefs,
    };

    try {
      if (supabaseReady) {
        const res = await portalAuthFetch(
          "/api/auth/profile",
          {
            method: "PATCH",
            cache: "no-store",
            headers: {
              "Content-Type": "application/json",
              ...(authAccessToken ? { Authorization: `Bearer ${authAccessToken}` } : {}),
            },
            body: JSON.stringify(payload),
          },
          { mode: "interactive" }
        );
        const data = (await res.json().catch(() => ({}))) as {
          ok?: boolean;
          error?: string;
          profile?: {
            displayName: string;
            jobRole: string;
            company: string;
            avatarTone: AvatarToneId;
            defaultLang: "th" | "en";
            notifPrefs: UserNotificationPrefs;
          };
        };
        if (!res.ok || !data.ok) {
          throw new Error(
            data.error || (isTH ? "บันทึกข้อมูลโปรไฟล์ไม่สำเร็จ" : "Failed to save profile.")
          );
        }
        const sb = createBrowserSupabase();
        if (sb) {
          await sb.auth.refreshSession().catch(() => {});
        }
        const saved = data.profile ?? payload;
        onProfileSaved(
          {
            displayName: saved.displayName,
            jobRole: saved.jobRole || undefined,
            company: saved.company || undefined,
            avatarTone: saved.avatarTone,
            defaultLang: saved.defaultLang,
            notifPrefs: saved.notifPrefs,
          },
          saved.defaultLang
        );
      } else {
        onProfileSaved(
          {
            displayName: payload.displayName,
            jobRole: payload.jobRole || undefined,
            company: payload.company || undefined,
            avatarTone: payload.avatarTone,
            defaultLang: payload.defaultLang,
            notifPrefs: payload.notifPrefs,
          },
          payload.defaultLang
        );
      }

      setProfileFeedback({
        kind: "ok",
        text: isTH
          ? "บันทึกโปรไฟล์และการตั้งค่าบัญชีเรียบร้อยแล้ว"
          : "Profile and account preferences saved.",
      });
    } catch (err) {
      setProfileFeedback({
        kind: "err",
        text:
          err instanceof Error
            ? err.message
            : isTH
              ? "เกิดข้อผิดพลาดระหว่างบันทึก"
              : "Error saving profile.",
      });
    } finally {
      setSavingProfile(false);
    }
  };

  const handleRevokeOneDevice = async (tokenId: string) => {
    setRevokingId(tokenId);
    setDevicesError("");
    try {
      const headers: Record<string, string> = {};
      if (authAccessToken) headers.Authorization = `Bearer ${authAccessToken}`;
      const res = await portalAuthFetch(
        `/api/auth/desktop/devices?id=${encodeURIComponent(tokenId)}`,
        {
          method: "DELETE",
          headers,
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as { ok?: boolean; error?: string };
      if (!res.ok || !data.ok) {
        throw new Error(data.error || (isTH ? "ยกเลิกสิทธิ์ไม่สำเร็จ" : "Failed to revoke device."));
      }
      setDevices((prev) =>
        prev.map((d) => (d.id === tokenId ? { ...d, isRevoked: true } : d))
      );
    } catch (err) {
      setDevicesError(
        err instanceof Error
          ? err.message
          : isTH
            ? "ยกเลิกสิทธิ์อุปกรณ์ไม่สำเร็จ"
            : "Could not revoke device session."
      );
    } finally {
      setRevokingId(null);
    }
  };

  const handleRevokeAllDevices = async () => {
    setRevokingAll(true);
    setDevicesError("");
    try {
      const headers: Record<string, string> = {};
      if (authAccessToken) headers.Authorization = `Bearer ${authAccessToken}`;
      const res = await portalAuthFetch(
        "/api/auth/desktop/devices?all=true",
        {
          method: "DELETE",
          headers,
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as { ok?: boolean; error?: string };
      if (!res.ok || !data.ok) {
        throw new Error(
          data.error || (isTH ? "ยกเลิกสิทธิ์ทั้งหมดไม่สำเร็จ" : "Failed to revoke all devices.")
        );
      }
      setDevices((prev) => prev.map((d) => ({ ...d, isRevoked: true })));
      setConfirmRevokeAll(false);
    } catch (err) {
      setDevicesError(
        err instanceof Error
          ? err.message
          : isTH
            ? "เกิดข้อผิดพลาดระหว่างยกเลิกสิทธิ์ทั้งหมด"
            : "Error revoking all sessions."
      );
    } finally {
      setRevokingAll(false);
    }
  };

  // Tab 2 derived capabilities & project stats
  const allRoles = useMemo(
    () => Object.values(userRoleByProject),
    [userRoleByProject]
  );
  const canCreateOrDeleteProjects = Boolean(authUser.isSuperAdmin);
  const canManageModels =
    Boolean(authUser.isSuperAdmin) || allRoles.some((r) => r === "TeamAdmin");
  const canUpdateIssues =
    Boolean(authUser.isSuperAdmin) ||
    allRoles.some((r) => r === "TeamAdmin" || r === "Assignee");
  const canUseDesktopSync = Boolean(authUser.isSuperAdmin) || allRoles.length > 0;

  const projectSummaries = useMemo(() => {
    const q = projectSearch.trim().toLowerCase();
    return projects
      .filter((p) => {
        if (!q) return true;
        return (
          p.projectName.toLowerCase().includes(q) ||
          (p.projectCode || "").toLowerCase().includes(q)
        );
      })
      .map((p) => {
        const allIssues = p.buildings.flatMap((b) => b.issues ?? []);
        const openCount = allIssues.filter((i) => i.status !== "Closed").length;
        const overdueCount = allIssues.filter((i) => isIssueOverdue(i)).length;
        const role = authUser.isSuperAdmin
          ? "SuperAdmin"
          : userRoleByProject[p.id] ?? "Member";
        return {
          project: p,
          openCount,
          overdueCount,
          role,
        };
      });
  }, [projects, projectSearch, authUser.isSuperAdmin, userRoleByProject]);

  const activeDeviceCount = useMemo(
    () => devices.filter((d) => !d.isRevoked && !d.isExpired).length,
    [devices]
  );

  if (!isOpen) return null;

  const avatarColor = AVATAR_TONE_HEX[avatarTone] ?? AVATAR_TONE_HEX.brand;
  const initials = getInitials(displayName || authUser.displayName || authUser.email);

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4 backdrop-blur-[2px]"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
      role="dialog"
      aria-modal="true"
      aria-labelledby="bim-profile-modal-title"
    >
      <div className="flex max-h-[90vh] w-full max-w-[720px] flex-col overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-2xl">
        {/* HEADER */}
        <div className="flex items-start justify-between gap-4 border-b border-bim-line bg-bim-surface px-5 py-4">
          <div className="flex min-w-0 items-center gap-3.5">
            <div
              className="flex h-11 w-11 shrink-0 items-center justify-center rounded-full text-sm font-bold text-white shadow-sm transition-colors"
              style={{ backgroundColor: avatarColor }}
            >
              {initials}
            </div>
            <div className="min-w-0">
              <div className="flex flex-wrap items-center gap-2">
                <h2
                  id="bim-profile-modal-title"
                  className="truncate text-base font-bold text-bim-ink"
                >
                  {displayName.trim() || authUser.displayName}
                </h2>
                {authUser.isSuperAdmin && (
                  <span className="inline-flex items-center gap-1 rounded-full border border-[#FDE68A] bg-bim-goldSoft px-2 py-0.5 text-[10.5px] font-bold text-bim-gold">
                    <ShieldCheck className="h-3 w-3 shrink-0" strokeWidth={2} />
                    <span>Super Admin</span>
                  </span>
                )}
              </div>
              <div className="mt-0.5 flex flex-wrap items-center gap-2 text-xs text-bim-ink2">
                <span className="truncate">{authUser.email}</span>
                <span className="inline-flex items-center rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-semibold text-bim-info">
                  {authUser.providerLabel}
                </span>
                {jobRole.trim() && (
                  <span className="truncate text-[11px] text-bim-ink3">
                    · {jobRole.trim()}
                  </span>
                )}
              </div>
            </div>
          </div>

          <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
            description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={onClose}
              aria-label={isTH ? "ปิดหน้าต่างโปรไฟล์" : "Close profile modal"}
              className="flex h-8 w-8 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-line bg-bim-surface text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
            >
              <X className="h-4 w-4" strokeWidth={2} />
            </button>
          </RichTooltip>
        </div>

        {/* 3-TAB NAV BAR */}
        <div className="flex items-center gap-1 border-b border-bim-line bg-bim-surfaceAlt px-5 pt-2">
          {(
            [
              {
                id: "profile" as const,
                icon: User,
                label: isTH ? "โปรไฟล์ & บัญชี" : "Profile & Identity",
              },
              {
                id: "projects" as const,
                icon: FolderKanban,
                label: isTH
                  ? `โปรเจกต์ & สิทธิ์ (${projects.length})`
                  : `Projects & Roles (${projects.length})`,
              },
              {
                id: "devices" as const,
                icon: Laptop,
                label: isTH
                  ? "อุปกรณ์ Desktop & ความปลอดภัย"
                  : "Desktop Devices & Security",
              },
            ] as const
          ).map((tab) => {
            const Icon = tab.icon;
            const active = activeTab === tab.id;
            return (
              <RichTooltip layout="contents" key={tab.id} title={isTH ? "ส่วนโปรไฟล์" : "Profile section"}
                description={isTH ? "เปิดส่วนนี้ของโปรไฟล์คุณ" : "Open this section of your profile."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => setActiveTab(tab.id)}
                  className={`inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-t-lg border-b-2 px-3.5 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand ${
                    active
                      ? "border-bim-brand bg-bim-surface text-bim-brandDark"
                      : "border-transparent text-bim-ink2 hover:bg-bim-surface/60 hover:text-bim-ink"
                  }`}
                >
                  <Icon className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                  <span>{tab.label}</span>
                </button>
              </RichTooltip>
            );
          })}
        </div>

        {/* BODY */}
        <div className="min-h-0 flex-1 overflow-y-auto px-5 py-4">
          {/* TAB 1: PROFILE & IDENTITY */}
          {activeTab === "profile" && (
            <form onSubmit={(e) => void handleSaveProfile(e)} className="space-y-4">
              {/* Avatar + Accent Tone */}
              <div className="rounded-lg border border-bim-line bg-bim-surfaceAlt/60 p-3.5">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-center gap-3">
                    <div
                      className="flex h-12 w-12 shrink-0 items-center justify-center rounded-full text-base font-bold text-white shadow-sm transition-colors"
                      style={{ backgroundColor: avatarColor }}
                    >
                      {initials}
                    </div>
                    <div>
                      <div className="text-xs font-bold text-bim-ink">
                        {isTH ? "สีประจำตัว Avatar" : "Avatar Accent Tone"}
                      </div>
                      <div className="text-[11px] text-bim-ink2">
                        {isTH
                          ? "แสดงที่แถบด้านบนและประวัติกิจกรรมทีม"
                          : "Displayed in the top bar and team activity feed."}
                      </div>
                    </div>
                  </div>

                  <div className="flex items-center gap-2">
                    {AVATAR_TONES.map((tone) => {
                      const hex = AVATAR_TONE_HEX[tone.id];
                      const selected = avatarTone === tone.id;
                      return (
                        <RichTooltip layout="contents" key={tone.id} title={isTH ? tone.labelTh : tone.labelEn}
                          description={isTH ? "เลือกสีนี้สำหรับรูปโปรไฟล์" : "Choose this color for your profile avatar."} hint={isTH ? "บันทึกโปรไฟล์เพื่อใช้สีที่เลือก" : "Save your profile to apply the color."}>
                          <button
                            type="button"
                            onClick={() => setAvatarTone(tone.id)}
                            aria-label={isTH ? tone.labelTh : tone.labelEn}
                            aria-pressed={selected}
                            className={`flex h-8 w-8 cursor-pointer items-center justify-center rounded-full border-2 transition-transform hover:scale-105 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand focus-visible:ring-offset-2 ${
                              selected ? "border-bim-ink shadow-sm" : "border-white"
                            }`}
                            style={{ backgroundColor: hex }}
                          >
                            {selected && <Check className="h-4 w-4 text-white" strokeWidth={2.5} />}
                          </button>
                        </RichTooltip>
                      );
                    })}
                  </div>
                </div>
              </div>

              {/* Identity Form Fields */}
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div>
                  <label
                    htmlFor="profile-display-name"
                    className="mb-1 block text-xs font-semibold text-bim-ink"
                  >
                    {isTH ? "ชื่อแสดงผล (Display Name)" : "Display Name"}{" "}
                    <span className="text-bim-danger">*</span>
                  </label>
                  <input
                    id="profile-display-name"
                    type="text"
                    required
                    maxLength={80}
                    value={displayName}
                    onChange={(e) => setDisplayName(e.target.value)}
                    placeholder={isTH ? "เช่น BestBall (BIM Lead)" : "e.g. BestBall (BIM Lead)"}
                    className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface px-3 text-xs text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
                  />
                </div>

                <div>
                  <label
                    htmlFor="profile-email-readonly"
                    className="mb-1 flex items-center justify-between text-xs font-semibold text-bim-ink"
                  >
                    <span>{isTH ? "อีเมลบัญชี (ยืนยันแล้ว)" : "Verified Email"}</span>
                    <span className="inline-flex items-center gap-1 text-[10.5px] font-medium text-bim-ink3">
                      <Lock className="h-3 w-3" strokeWidth={2} />
                      {isTH ? "อ่านอย่างเดียว" : "Read-only"}
                    </span>
                  </label>
                  <input
                    id="profile-email-readonly"
                    type="email"
                    readOnly
                    value={authUser.email}
                    className="h-9 w-full cursor-not-allowed rounded-lg border border-bim-line bg-bim-surfaceAlt px-3 text-xs text-bim-ink2 focus:outline-none"
                  />
                </div>

                <div className="min-w-0">
                  <label
                    htmlFor="profile-job-role"
                    className="mb-1 block text-xs font-semibold text-bim-ink"
                  >
                    {isTH ? "ตำแหน่ง / สายงาน (Discipline / Role)" : "Discipline / Job Role"}
                  </label>
                  <PresetComboBox
                    id="profile-job-role"
                    value={jobRole}
                    onChange={setJobRole}
                    options={STANDARD_ROLE_PRESETS.map((p) => p.role)}
                    lang={lang}
                    placeholder={isTH ? "เลือกตำแหน่ง หรือพิมพ์ตำแหน่งใหม่..." : "Select preset or type custom role..."}
                    ariaLabel={isTH ? "ตำแหน่ง / สายงาน" : "Discipline / Job Role"}
                    tooltipTitle={isTH ? "ตำแหน่ง / สายงาน" : "Discipline / Job Role"}
                    tooltipDescription={
                      isTH
                        ? "เลือกจากตำแหน่งมาตรฐาน BIM หรือพิมพ์ตำแหน่งของคุณเองได้ทันที"
                        : "Pick from standard BIM coordination roles or type any custom title."
                    }
                  />
                </div>

                <div>
                  <label
                    htmlFor="profile-company"
                    className="mb-1 block text-xs font-semibold text-bim-ink"
                  >
                    {isTH ? "บริษัท / องค์กร" : "Company / Organization"}
                  </label>
                  <div className="relative">
                    <Building2
                      className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-bim-ink3"
                      strokeWidth={1.8}
                    />
                    <input
                      id="profile-company"
                      type="text"
                      maxLength={120}
                      value={company}
                      onChange={(e) => setCompany(e.target.value)}
                      placeholder={isTH ? "เช่น CN-Thai Engineering" : "e.g. CN-Thai Engineering"}
                      className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface pl-8 pr-3 text-xs text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
                    />
                  </div>
                </div>
              </div>

              {/* Default Language */}
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-bim-line bg-bim-surface p-3">
                <div className="flex items-center gap-2.5">
                  <Globe className="h-4 w-4 shrink-0 text-bim-brand" strokeWidth={2} />
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "ภาษาเริ่มต้น (Default Language)" : "Default Language"}
                    </div>
                    <div className="text-[11px] text-bim-ink2">
                      {isTH
                        ? "สลับภาษาเมนูและป้ายกำกับทันทีเมื่อบันทึก"
                        : "Applies immediately across the portal upon saving."}
                    </div>
                  </div>
                </div>

                <div className="inline-flex rounded-lg border border-bim-line bg-bim-surfaceAlt p-0.5">
                  {(
                    [
                      { code: "th" as const, label: "ไทย (TH)" },
                      { code: "en" as const, label: "English (EN)" },
                    ] as const
                  ).map((item) => {
                    const active = defaultLang === item.code;
                    return (
                      <RichTooltip layout="contents" key={item.code} title={isTH ? "ภาษาที่ต้องการ" : "Preferred language"}
                        description={isTH ? "ตั้งค่าภาษาเริ่มต้นของโปรไฟล์" : "Set the default interface language for your profile."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          onClick={() => setDefaultLang(item.code)}
                          className={`h-8 cursor-pointer rounded-md px-3 text-xs font-semibold transition-colors ${
                            active
                              ? "bg-bim-surface text-bim-brandDark shadow-sm"
                              : "text-bim-ink2 hover:text-bim-ink"
                          }`}
                        >
                          {item.label}
                        </button>
                      </RichTooltip>
                    );
                  })}
                </div>
              </div>

              {/* Notification Preferences */}
              <div className="rounded-lg border border-bim-line bg-bim-surface">
                <div className="flex items-center gap-2 border-b border-bim-line bg-bim-surfaceAlt/60 px-3.5 py-2.5">
                  <Bell className="h-3.5 w-3.5 text-bim-brand" strokeWidth={2} />
                  <span className="text-xs font-bold text-bim-ink">
                    {isTH ? "การแจ้งเตือนที่ต้องการรับ" : "Notification Preferences"}
                  </span>
                </div>
                <div className="divide-y divide-bim-line">
                  {(
                    [
                      {
                        key: "mentions" as const,
                        title: isTH ? "เมื่อถูก @Mention ในคอมเมนต์" : "@Mentions in comments",
                        desc: isTH
                          ? "แจ้งเตือนเมื่อมีทีมงานแท็กชื่อคุณในประเด็น"
                          : "Alert when teammates mention you on an issue",
                      },
                      {
                        key: "assigned" as const,
                        title: isTH ? "เมื่อได้รับมอบหมายประเด็นใหม่" : "Assigned issues",
                        desc: isTH
                          ? "แจ้งเตือนเมื่อคุณถูกกำหนดเป็น Assignee"
                          : "Alert when an issue is assigned to you",
                      },
                      {
                        key: "statusChanges" as const,
                        title: isTH
                          ? "เมื่อสถานะประเด็นหรือรูป After ถูกอัปเดต"
                          : "Status & After-photo updates",
                        desc: isTH
                          ? "ติดตามความคืบหน้าของประเด็นที่คุณเกี่ยวข้อง"
                          : "Follow status transitions on issues you track",
                      },
                    ] as const
                  ).map((pref) => {
                    const checked = notifPrefs[pref.key];
                    return (
                      <label
                        key={pref.key}
                        className="flex cursor-pointer items-center justify-between gap-3 px-3.5 py-2.5 hover:bg-bim-surfaceAlt/40"
                      >
                        <div>
                          <div className="text-xs font-semibold text-bim-ink">{pref.title}</div>
                          <div className="text-[11px] text-bim-ink2">{pref.desc}</div>
                        </div>
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={(e) =>
                            setNotifPrefs((prev) => ({
                              ...prev,
                              [pref.key]: e.target.checked,
                            }))
                          }
                          className="h-4 w-4 cursor-pointer rounded border-bim-lineStrong text-bim-brand focus:ring-bim-brand"
                        />
                      </label>
                    );
                  })}
                </div>
              </div>

              {profileFeedback && (
                <div
                  role="alert"
                  className={`flex items-center gap-2 rounded-lg border px-3.5 py-2.5 text-xs font-semibold ${
                    profileFeedback.kind === "ok"
                      ? "border-[#BBF7D0] bg-bim-successSoft text-bim-success"
                      : "border-[#FECACA] bg-bim-dangerSoft text-bim-danger"
                  }`}
                >
                  {profileFeedback.kind === "ok" ? (
                    <CheckCircle2 className="h-4 w-4 shrink-0" strokeWidth={2} />
                  ) : (
                    <AlertTriangle className="h-4 w-4 shrink-0" strokeWidth={2} />
                  )}
                  <span>{profileFeedback.text}</span>
                </div>
              )}

              {/* Footer Actions */}
              <div className="flex items-center justify-end gap-2 border-t border-bim-line pt-3">
                <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                  description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={onClose}
                    className="h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                  >
                    {isTH ? "ยกเลิก" : "Cancel"}
                  </button>
                </RichTooltip>
                <RichTooltip layout="contents" title={isTH ? "บันทึก" : "Save"}
                  description={isTH ? "ใช้การเปลี่ยนแปลงที่กรอกไว้" : "Apply the changes entered here."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="submit"
                    disabled={savingProfile}
                    className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg bg-bim-brand px-4 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand focus-visible:ring-offset-1"
                  >
                    {savingProfile && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                    <span>
                      {savingProfile
                        ? isTH
                          ? "กำลังบันทึก..."
                          : "Saving..."
                        : isTH
                          ? "บันทึกโปรไฟล์"
                          : "Save Changes"}
                    </span>
                  </button>
                </RichTooltip>
              </div>
            </form>
          )}

          {/* TAB 2: MY PROJECTS & ROLES */}
          {activeTab === "projects" && (
            <div className="space-y-4">
              {/* Capabilities Matrix */}
              <div className="rounded-lg border border-bim-line bg-bim-surfaceAlt/60 p-3">
                <div className="mb-2 flex items-center gap-1.5 text-xs font-bold text-bim-ink">
                  <Shield className="h-3.5 w-3.5 text-bim-brand" strokeWidth={2} />
                  <span>
                    {isTH ? "สิทธิ์ความสามารถรวมของบัญชีนี้" : "Effective Account Capabilities"}
                  </span>
                </div>
                <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                  {(
                    [
                      {
                        allowed: canCreateOrDeleteProjects,
                        icon: FolderKanban,
                        label: isTH
                          ? "สร้าง / ลบโปรเจกต์ระบบ"
                          : "Create / Delete Projects",
                      },
                      {
                        allowed: canManageModels,
                        icon: Layers,
                        label: isTH
                          ? "จัดการอาคาร & โมเดล 3D IFC"
                          : "Manage Buildings & 3D IFC",
                      },
                      {
                        allowed: canUpdateIssues,
                        icon: Camera,
                        label: isTH
                          ? "อัปเดตสถานะ & ภาพ After"
                          : "Update Status & After Photo",
                      },
                      {
                        allowed: canUseDesktopSync,
                        icon: Laptop,
                        label: isTH
                          ? "ซิงก์กับ Navisworks / Revit"
                          : "Desktop Cloud Sync",
                      },
                    ] as const
                  ).map((cap, idx) => {
                    const CapIcon = cap.icon;
                    return (
                      <div
                        key={idx}
                        className={`flex items-center justify-between gap-2 rounded-md border px-2.5 py-2 text-xs ${
                          cap.allowed
                            ? "border-[#BBF7D0] bg-bim-surface text-bim-ink"
                            : "border-bim-line bg-bim-surface/60 text-bim-ink3"
                        }`}
                      >
                        <span className="flex items-center gap-2 font-medium">
                          <CapIcon className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                          <span>{cap.label}</span>
                        </span>
                        <span
                          className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                            cap.allowed
                              ? "bg-bim-successSoft text-bim-success"
                              : "bg-bim-neutralSoft text-bim-ink3"
                          }`}
                        >
                          {cap.allowed
                            ? isTH
                              ? "อนุญาต"
                              : "Allowed"
                            : isTH
                              ? "จำกัดสิทธิ์"
                              : "Restricted"}
                        </span>
                      </div>
                    );
                  })}
                </div>
              </div>

              {/* Search Box */}
              <div className="relative">
                <Search
                  className="pointer-events-none absolute left-3 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-bim-ink3"
                  strokeWidth={2}
                />
                <input
                  type="search"
                  value={projectSearch}
                  onChange={(e) => setProjectSearch(e.target.value)}
                  placeholder={
                    isTH ? "ค้นหาชื่อหรือรหัสโปรเจกต์..." : "Search by project name or code..."
                  }
                  className="h-9 w-full rounded-lg border border-bim-lineStrong bg-bim-surface pl-9 pr-3 text-xs text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
                />
              </div>

              {/* Project List */}
              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {projectSummaries.length === 0 ? (
                  <div className="p-6 text-center text-xs text-bim-ink3">
                    {isTH
                      ? "ไม่พบโปรเจกต์ที่ตรงกับคำค้นหา"
                      : "No accessible projects match your search."}
                  </div>
                ) : (
                  projectSummaries.map(({ project: p, openCount, overdueCount, role }) => {
                    const isCurrent = p.id === activeProjectId;
                    return (
                      <div
                        key={p.id}
                        className="flex flex-wrap items-center justify-between gap-3 p-3.5 hover:bg-bim-surfaceAlt/50"
                      >
                        <div className="min-w-0 flex-1">
                          <div className="flex flex-wrap items-center gap-2">
                            {p.projectCode && (
                              <span className="rounded bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[10.5px] font-bold text-bim-ink2">
                                {p.projectCode}
                              </span>
                            )}
                            <span className="truncate text-xs font-bold text-bim-ink">
                              {p.projectName}
                            </span>
                            {isCurrent && (
                              <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                                {isTH ? "กำลังเปิดอยู่" : "Active"}
                              </span>
                            )}
                          </div>

                          <div className="mt-1.5 flex flex-wrap items-center gap-2 text-[11px] text-bim-ink2">
                            <span
                              className={`inline-flex items-center rounded-full border px-2 py-0.5 text-[10px] font-bold ${getRolePillStyle(
                                role
                              )}`}
                            >
                              {formatRoleLabel(role, isTH)}
                            </span>
                            <span>
                              {p.buildings.length} {isTH ? "อาคาร" : "buildings"}
                            </span>
                            <span>·</span>
                            <span className="font-mono tabular-nums">
                              {openCount} {isTH ? "เปิดอยู่" : "open"}
                            </span>
                            {overdueCount > 0 && (
                              <>
                                <span>·</span>
                                <span className="font-mono font-bold tabular-nums text-bim-danger">
                                  {overdueCount} {isTH ? "เลยกำหนด" : "overdue"}
                                </span>
                              </>
                            )}
                          </div>
                        </div>

                        <RichTooltip layout="contents" title={isTH ? "เปิดโครงการ" : "Open project"}
                          description={isTH ? "เปิดโครงการที่เลือกจากรายการสมาชิกของคุณ" : "Open the selected project from your membership list."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <button
                            type="button"
                            onClick={() => {
                              onOpenProject(p.id);
                              onClose();
                            }}
                            className="inline-flex h-8 shrink-0 cursor-pointer items-center gap-1 rounded-lg border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                          >
                            <span>{isTH ? "เปิดโปรเจกต์" : "Open Project"}</span>
                            <ArrowRight className="h-3.5 w-3.5" strokeWidth={2} />
                          </button>
                        </RichTooltip>
                      </div>
                    );
                  })
                )}
              </div>
            </div>
          )}

          {/* TAB 3: DESKTOP DEVICES & SECURITY */}
          {activeTab === "devices" && (
            <div className="space-y-4">
              {/* Unified Auth Overview Card */}
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-[#BAE6FD] bg-bim-brandSoft/50 p-3.5">
                <div className="flex items-start gap-2.5">
                  <MonitorSmartphone
                    className="mt-0.5 h-4 w-4 shrink-0 text-bim-brandDark"
                    strokeWidth={2}
                  />
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH
                        ? "Unified Desktop Auth (Navisworks & Revit)"
                        : "Unified Desktop Auth (Navisworks & Revit)"}
                    </div>
                    <div className="mt-0.5 text-[11px] text-bim-ink2">
                      {isTH
                        ? "เครื่อง Desktop ที่ยืนยันตัวตนผ่านบัญชีนี้สามารถซิงก์ Cloud Sync ตามสิทธิ์ของคุณได้ทันที สามารถถอนสิทธิ์เครื่องที่ไม่ได้ใช้แล้วได้ทุกเมื่อ"
                        : "Authorised Navisworks and Revit add-in sessions inherit your project roles. Revoke any unused machine immediately below."}
                    </div>
                  </div>
                </div>

                <div className="flex items-center gap-2">
                  <RichTooltip layout="contents" title={isTH ? "รีเฟรชเซสชัน Desktop" : "Refresh desktop sessions"}
                    description={isTH ? "โหลดรายการอุปกรณ์ Desktop ที่เข้าสู่ระบบอีกครั้ง" : "Reload the list of signed-in desktop devices."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => void loadDesktopDevices()}
                      disabled={devicesLoading}
                      className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink transition-colors hover:bg-bim-surfaceAlt disabled:opacity-60"
                    >
                      <RefreshCw
                        className={`h-3.5 w-3.5 ${devicesLoading ? "animate-spin" : ""}`}
                        strokeWidth={2}
                      />
                      <span>{isTH ? "รีเฟรช" : "Refresh"}</span>
                    </button>
                  </RichTooltip>

                  {activeDeviceCount > 0 && !confirmRevokeAll && (
                    <RichTooltip layout="contents" title={isTH ? "ยกเลิกทุกเซสชัน Desktop" : "Revoke all desktop sessions"}
                      description={isTH ? "เปิดหน้าต่างยืนยันการยกเลิกทุกเซสชัน Desktop" : "Open the confirmation for revoking all desktop sessions."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setConfirmRevokeAll(true)}
                        className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-lg border border-[#FECACA] bg-bim-surface px-2.5 text-xs font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft"
                      >
                        <Trash2 className="h-3.5 w-3.5" strokeWidth={2} />
                        <span>
                          {isTH
                            ? `ยกเลิกทั้งหมด (${activeDeviceCount})`
                            : `Revoke All (${activeDeviceCount})`}
                        </span>
                      </button>
                    </RichTooltip>
                  )}
                </div>
              </div>

              {/* Inline Confirm Bar for Revoke All */}
              {confirmRevokeAll && (
                <div
                  role="alert"
                  className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-[#FECACA] bg-bim-dangerSoft px-3.5 py-2.5 text-xs"
                >
                  <span className="font-semibold text-bim-danger">
                    {isTH
                      ? `ยืนยันยกเลิกการเชื่อมต่อ Desktop ทั้ง ${activeDeviceCount} เครื่อง? เครื่องเหล่านั้นจะต้อง Sign In ใหม่อีกครั้ง`
                      : `Revoke all ${activeDeviceCount} active desktop sessions? Those workstations will need to sign in again.`}
                  </span>
                  <div className="flex items-center gap-2">
                    <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                      description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setConfirmRevokeAll(false)}
                        className="h-7 cursor-pointer rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                      >
                        {isTH ? "ยกเลิก" : "Cancel"}
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "ยืนยันยกเลิกทุกเซสชัน" : "Confirm revoke all sessions"}
                      description={isTH ? "ยุติการเข้าถึงจากอุปกรณ์ Desktop ทั้งหมดในรายการ" : "End access from all listed desktop devices."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        disabled={revokingAll}
                        onClick={() => void handleRevokeAllDevices()}
                        className="inline-flex h-7 cursor-pointer items-center gap-1 rounded bg-bim-danger px-3 text-[11px] font-semibold text-white hover:opacity-90 disabled:opacity-60"
                      >
                        {revokingAll && <Loader2 className="h-3 w-3 animate-spin" />}
                        <span>{isTH ? "ยืนยันยกเลิกทั้งหมด" : "Confirm Revoke All"}</span>
                      </button>
                    </RichTooltip>
                  </div>
                </div>
              )}

              {devicesError && (
                <div
                  role="alert"
                  className="flex items-center gap-2 rounded-lg border border-[#FECACA] bg-bim-dangerSoft px-3.5 py-2.5 text-xs font-semibold text-bim-danger"
                >
                  <AlertTriangle className="h-4 w-4 shrink-0" strokeWidth={2} />
                  <span>{devicesError}</span>
                </div>
              )}

              {/* Device Session List */}
              <div className="divide-y divide-bim-line rounded-lg border border-bim-line bg-bim-surface">
                {devicesLoading && !devicesLoadedOnce ? (
                  <div className="flex items-center justify-center gap-2 p-8 text-xs text-bim-ink2">
                    <Loader2 className="h-4 w-4 animate-spin text-bim-brand" />
                    <span>
                      {isTH ? "กำลังโหลดรายการอุปกรณ์ Desktop..." : "Loading desktop sessions..."}
                    </span>
                  </div>
                ) : devices.length === 0 ? (
                  <div className="p-8 text-center">
                    <Laptop className="mx-auto mb-2 h-7 w-7 text-bim-ink3" strokeWidth={1.6} />
                    <div className="text-xs font-semibold text-bim-ink">
                      {isTH
                        ? "ยังไม่มีเครื่อง Desktop ที่เชื่อมต่อกับบัญชีนี้"
                        : "No Desktop devices connected to this account yet"}
                    </div>
                    <div className="mt-1 text-[11px] text-bim-ink3">
                      {isTH
                        ? "เมื่อคุณกด Sign In ใน Navisworks หรือ Revit Add-in รายการเครื่องจะมาแสดงที่นี่"
                        : "When you sign in from Navisworks or Revit Add-in, authorized sessions will appear here."}
                    </div>
                  </div>
                ) : (
                  devices.map((dev) => {
                    const isRevoked = dev.isRevoked;
                    const isExpired = dev.isExpired && !isRevoked;
                    const isActive = !isRevoked && !isExpired;
                    return (
                      <div
                        key={dev.id}
                        className="flex flex-wrap items-center justify-between gap-3 p-3.5"
                      >
                        <div className="min-w-0 flex-1">
                          <div className="flex flex-wrap items-center gap-2">
                            <span className="rounded bg-bim-brandSoft px-2 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                              {dev.hostApp}
                            </span>
                            <span className="truncate text-xs font-bold text-bim-ink">
                              {dev.machineName || (isTH ? "ไม่ระบุชื่อเครื่อง" : "Unknown Machine")}
                            </span>
                            {isActive ? (
                              <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                                {isTH ? "ใช้งานอยู่" : "Active"}
                              </span>
                            ) : isRevoked ? (
                              <span className="rounded-full bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger">
                                {isTH ? "ยกเลิกแล้ว" : "Revoked"}
                              </span>
                            ) : (
                              <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink3">
                                {isTH ? "หมดอายุ" : "Expired"}
                              </span>
                            )}
                          </div>

                          <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-0.5 text-[11px] text-bim-ink2">
                            {dev.windowsUser && (
                              <span>
                                Windows: <strong className="font-medium">{dev.windowsUser}</strong>
                              </span>
                            )}
                            {dev.tokenPrefix && (
                              <span className="font-mono text-[10.5px] text-bim-ink3">
                                Token: {dev.tokenPrefix}••••
                              </span>
                            )}
                            <span>
                              {isTH ? "ใช้ล่าสุด:" : "Last used:"}{" "}
                              {formatUtcShort(dev.lastUsedAtUtc, isTH)}
                            </span>
                            <span>
                              {isTH ? "หมดอายุ:" : "Expires:"}{" "}
                              {formatUtcShort(dev.expiresAtUtc, isTH)}
                            </span>
                          </div>
                        </div>

                        {isActive && (
                          <RichTooltip layout="contents" title={isTH ? "ยกเลิกเซสชัน Desktop" : "Revoke desktop session"}
                            description={isTH ? "ยุติการเข้าถึงของอุปกรณ์ Desktop เครื่องนี้" : "End access for this desktop device."}
                            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                            <button
                              type="button"
                              disabled={revokingId === dev.id}
                              onClick={() => void handleRevokeOneDevice(dev.id)}
                              className="inline-flex h-8 shrink-0 cursor-pointer items-center gap-1 rounded-lg border border-[#FECACA] bg-bim-surface px-3 text-xs font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft disabled:opacity-60"
                            >
                              {revokingId === dev.id && (
                                <Loader2 className="h-3 w-3 animate-spin" />
                              )}
                              <span>{isTH ? "ยกเลิกสิทธิ์" : "Revoke"}</span>
                            </button>
                          </RichTooltip>
                        )}
                      </div>
                    );
                  })
                )}
              </div>

              {/* Account Sign-Out Strip */}
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-bim-line bg-bim-surfaceAlt px-4 py-3">
                <div>
                  <div className="text-xs font-bold text-bim-ink">
                    {isTH ? "การออกจากระบบบนเว็บเบราว์เซอร์นี้" : "Web Browser Session"}
                  </div>
                  <div className="text-[11px] text-bim-ink2">
                    {isTH
                      ? "ออกจากระบบหรือสลับไปใช้บัญชีผู้ใช้งานอื่นในเบราว์เซอร์นี้"
                      : "Sign out or switch to another BIM account on this browser."}
                  </div>
                </div>
                <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
                  description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => {
                      onClose();
                      onSignOut();
                    }}
                    className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-[#FECACA] bg-bim-surface px-3.5 text-xs font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft"
                  >
                    <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
                    <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}</span>
                  </button>
                </RichTooltip>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
