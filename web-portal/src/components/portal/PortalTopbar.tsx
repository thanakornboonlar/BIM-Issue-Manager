"use client";

import { listCachedFrags } from "@/lib/frag-cache";
import {
  ArrowRightLeft, AtSign, Bell, Box, CheckCheck, ChevronDown, ChevronRight,
  Clock, CloudUpload, Compass, Eye, FileText, LogOut, MessageSquare, Paperclip, PencilLine,
  PlusCircle, RefreshCw, RotateCcw, Settings, User, UserCheck, Users, X,
} from "lucide-react";
import {
  AVATAR_TONE_HEX, getInitials
} from "@/lib/auth-rbac";

import Link from "next/link";
import { useEffect, useId, useRef } from "react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { buildBuildingTabUrl, buildProjectUrl, buildProjectsUrl } from "@/lib/portal-routes";
import type { TeamNotificationCategory } from "@/lib/team-notifications";
import { usePortal } from "./PortalProvider";

const notificationCategories = {
  MENTION: { icon: AtSign, en: "@Mention", th: "กล่าวถึงคุณ", color: "bg-bim-brandSoft text-bim-brandDark" },
  COMMENT: { icon: MessageSquare, en: "Comment", th: "ความคิดเห็น", color: "bg-bim-surfaceAlt text-bim-ink2" },
  STATUS: { icon: ArrowRightLeft, en: "Status", th: "สถานะ", color: "bg-bim-infoSoft text-bim-info" },
  ASSIGNED: { icon: UserCheck, en: "Assigned", th: "มอบหมาย", color: "bg-bim-brandSoft text-bim-brandDark" },
  MEDIA: { icon: Paperclip, en: "Media", th: "รูปและไฟล์แนบ", color: "bg-bim-surfaceAlt text-bim-ink2" },
  CREATED: { icon: PlusCircle, en: "Created", th: "สร้างประเด็น", color: "bg-bim-successSoft text-bim-success" },
  UPDATE: { icon: PencilLine, en: "Update", th: "อัปเดต", color: "bg-bim-surfaceAlt text-bim-ink2" },
} satisfies Record<TeamNotificationCategory, { icon: typeof Bell; en: string; th: string; color: string }>;

const notifControlClass = "cursor-pointer transition-colors duration-150 motion-reduce:transition-none focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand";
const notifPillClass = `${notifControlClass} inline-flex h-7 items-center gap-1 rounded-full border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-bold text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark aria-pressed:border-bim-brand aria-pressed:bg-bim-brandSoft aria-pressed:text-bim-brandDark`;

function TeamNotificationPopover() {
  const {
    activeProject, authUser, isTH, markAllNotificationsRead, markNotificationRead,
    notifications, notifMenuOpen, notifTab, openIssue, setNotifMenuOpen, setNotifTab,
    setProfileModalOpen, showSelfActivity, setShowSelfActivity, toggleHeaderPopover,
  } = usePortal();
  const panelId = useId();
  const containerRef = useRef<HTMLDivElement>(null);
  const bellRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!notifMenuOpen) return;
    const handleOutsidePointerDown = (event: PointerEvent) => {
      const root = containerRef.current;
      if (root && !root.contains(event.target as Node)) {
        setNotifMenuOpen(false);
      }
    };
    document.addEventListener("pointerdown", handleOutsidePointerDown, true);
    return () => {
      document.removeEventListener("pointerdown", handleOutsidePointerDown, true);
    };
  }, [notifMenuOpen, setNotifMenuOpen]);
  const heading = isTH ? "แจ้งเตือนทีม" : "Team notifications";
  const unreadLabel = isTH ? "ยังไม่อ่าน" : "Unread";
  const unread = notifications.filter((item) => item.unread);
  const mentions = notifications.filter((item) => item.isMention);
  const visibleItems = notifTab === "unread" ? unread : notifTab === "mentions" ? mentions : notifications;
  const showBuilding = (activeProject?.buildings.filter((building) => building.issues.length > 0).length ?? 0) > 1;
  const markAllLabel = isTH ? "อ่านทั้งหมดแล้ว" : "Mark all read";
  const includeMineLabel = isTH ? "รวมรายการของฉัน" : "Include mine";
  const settingsLabel = isTH ? "ตั้งค่าการแจ้งเตือน" : "Notification settings";
  const emptyMessage = activeProject
    ? (isTH ? "ไม่มีการแจ้งเตือนในตัวกรองนี้" : "No notifications match this filter.")
    : (isTH ? "เปิดโครงการเพื่อดูการแจ้งเตือนของทีม" : "Open a project to see its team notifications.");
  const filters = [
    { id: "all", label: isTH ? "ทั้งหมด" : "All", count: notifications.length,
      description: isTH ? "แสดงรายการล่าสุดทั้งหมดในฟีด" : "Show all recent activity in this feed." },
    { id: "unread", label: unreadLabel, count: unread.length,
      description: isTH ? "แสดงรายการที่คุณยังไม่ได้อ่าน" : "Show activity you have yet to read." },
    { id: "mentions", label: isTH ? "กล่าวถึง" : "@Mentions", count: mentions.length,
      description: isTH ? "แสดงความคิดเห็นที่กล่าวถึงคุณ" : "Show comments that mention you." },
  ] as const;
  const localTime = notifMenuOpen ? new Intl.DateTimeFormat(isTH ? "th-TH" : "en-GB", {
    month: "short", day: "numeric", hour: "2-digit", minute: "2-digit",
  }) : null;

  return (
    <div
      ref={containerRef}
      onKeyDown={(event) => {
        if (notifMenuOpen && event.key === "Escape") bellRef.current?.focus();
      }}
    >
      <RichTooltip title={heading} align="right"
        description={isTH ? "ดูกิจกรรมล่าสุดและความคิดเห็นที่กล่าวถึงคุณในโครงการนี้" : "See recent activity and mentions in this project."}
        hint={isTH ? "ตัวเลขบนกระดิ่งแสดงจำนวนรายการที่ยังไม่อ่าน" : "The bell badge shows how many items are unread."}>
        <button
          ref={bellRef}
          type="button"
          onClick={() => toggleHeaderPopover("notif")}
          aria-label={`${heading} · ${unreadLabel} ${unread.length}`}
          aria-expanded={notifMenuOpen}
          aria-controls={notifMenuOpen ? panelId : undefined}
          className={`${notifControlClass} relative flex h-8 w-8 items-center justify-center rounded-md border hover:border-bim-brand hover:text-bim-brandDark ${notifMenuOpen ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark" : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-brandSoft/50"}`}
        >
          <Bell size={15} strokeWidth={1.85} aria-hidden />
          {unread.length > 0 && (
            <span aria-hidden className="absolute -right-1 -top-1 flex h-4 min-w-4 items-center justify-center rounded-full border border-white bg-bim-brand px-1 text-[9px] font-bold tabular-nums text-white">
              {unread.length}
            </span>
          )}
        </button>
      </RichTooltip>

      {notifMenuOpen && (
        <section id={panelId} aria-labelledby={`${panelId}-heading`} className="absolute inset-x-3 top-full z-40 mt-1 flex max-h-[min(32rem,calc(100dvh-7rem))] flex-col overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg sm:left-auto sm:w-[25rem]">
          <div className="flex shrink-0 flex-wrap items-center justify-between gap-x-2 gap-y-1 border-b border-bim-line px-3 py-2">
            <h2 id={`${panelId}-heading`} className="flex items-center gap-2 text-sm font-bold text-bim-ink">
              <Bell size={16} strokeWidth={1.85} className="text-bim-brand" aria-hidden />
              {heading}
            </h2>
            <RichTooltip title={markAllLabel} align="right"
              description={isTH ? "ทำเครื่องหมายว่าคุณอ่านรายการแจ้งเตือนทั้งหมดแล้ว" : "Mark all current notifications as read."}
              hint={isTH ? "กิจกรรมใหม่จะปรากฏเป็นรายการที่ยังไม่อ่าน" : "New activity still appears as unread."}>
              <button type="button" aria-disabled={unread.length === 0}
                onClick={() => { if (unread.length > 0) markAllNotificationsRead(); }}
                className={`${notifControlClass} inline-flex h-8 items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark aria-disabled:border-bim-line aria-disabled:text-bim-ink3`}>
                <CheckCheck size={14} strokeWidth={1.85} aria-hidden />{markAllLabel}
              </button>
            </RichTooltip>
          </div>

          <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-canvas px-3 py-2">
            <div role="group" aria-label={isTH ? "กรองการแจ้งเตือน" : "Filter notifications"} className="flex flex-wrap items-center gap-1">
              {filters.map(({ id, label, count, description }) => (
                <RichTooltip key={id} title={label} description={description}
                  hint={isTH ? "ตัวเลขแสดงจำนวนรายการในตัวกรองนี้" : "The count shows how many items match this filter."}>
                  <button type="button" onClick={() => setNotifTab(id)} aria-pressed={notifTab === id} className={notifPillClass}>
                    {id === "mentions" && <AtSign size={12} strokeWidth={1.85} aria-hidden />}
                    {label} <span className="tabular-nums">{count}</span>
                  </button>
                </RichTooltip>
              ))}
            </div>
            <RichTooltip title={includeMineLabel} align="right"
              description={isTH ? "แสดงกิจกรรมที่คุณทำเองร่วมกับกิจกรรมของทีม" : "Show your own actions alongside team activity."}
              hint={isTH ? "รายการของคุณจะแสดงว่าอ่านแล้วเสมอ" : "Your own actions are always shown as read."}>
              <button type="button" aria-pressed={showSelfActivity} onClick={() => setShowSelfActivity(!showSelfActivity)} className={notifPillClass}>
                <User size={12} strokeWidth={1.85} aria-hidden />{includeMineLabel}
              </button>
            </RichTooltip>
          </div>

          {visibleItems.length === 0 ? (
            <p className="px-3 py-7 text-center text-xs text-bim-ink3">{emptyMessage}</p>
          ) : (
            <ul className="min-h-0 flex-1 divide-y divide-bim-line overflow-y-auto overscroll-contain">
              {visibleItems.map((item) => {
                const { icon: Icon, en, th, color } = notificationCategories[item.category];
                const occurredAt = Date.parse(item.occurredAtUtc);
                return (
                  <li key={item.id}>
                    <RichTooltip className="w-full" title={`${isTH ? "เปิดประเด็น" : "Open issue"} ${item.displayId}`}
                      description={item.title}
                      hint={isTH ? "เปิดประเด็นและทำเครื่องหมายว่าอ่านแล้ว" : "Open the issue and mark this notification as read."}>
                      <button type="button" onClick={() => {
                        markNotificationRead(item.id);
                        openIssue(item.issueId, item);
                        setNotifMenuOpen(false);
                      }} className={`${notifControlClass} flex w-full min-w-0 flex-col gap-1 px-3 py-2.5 text-left hover:bg-bim-surfaceAlt ${item.unread ? "bg-bim-canvas" : "bg-bim-surface"}`}>
                        <span className="flex w-full items-start justify-between gap-2">
                          <span className="flex min-w-0 flex-wrap items-center gap-1.5 text-[11px] font-bold">
                            <span className="font-mono tabular-nums text-bim-brandDark">{item.displayId}</span>
                            <span className={`inline-flex items-center gap-1 rounded px-1.5 py-0.5 ${color}`}>
                              <Icon size={12} strokeWidth={1.85} aria-hidden />{isTH ? th : en}
                            </span>
                            {showBuilding && item.buildingLabel && (
                              <span className="max-w-full truncate rounded bg-bim-surfaceAlt px-1.5 py-0.5 text-bim-ink2">{item.buildingLabel}</span>
                            )}
                          </span>
                          {item.unread && <span className="mt-1.5 size-2 shrink-0 rounded-full bg-bim-brand"><span className="sr-only">{unreadLabel}</span></span>}
                        </span>
                        <span className="w-full truncate text-[13px] font-semibold text-bim-ink">{item.title}</span>
                        <span className="line-clamp-2 break-words text-xs text-bim-ink2">{isTH ? item.summaryTh : item.summaryEn}</span>
                        <span className="flex w-full items-center gap-2 text-[11px] text-bim-ink3">
                          <span className="truncate">{item.actor || (isTH ? "ไม่ทราบผู้ทำรายการ" : "Unknown actor")}</span>
                          {item.isSelfActor && <span className="shrink-0 rounded bg-bim-surfaceAlt px-1.5 font-semibold text-bim-ink2">{isTH ? "คุณ" : "You"}</span>}
                          {localTime && Number.isFinite(occurredAt) && (
                            <time dateTime={item.occurredAtUtc} className="ml-auto inline-flex shrink-0 items-center gap-1 tabular-nums">
                              <Clock size={12} strokeWidth={1.85} aria-hidden />{localTime.format(occurredAt)}
                            </time>
                          )}
                        </span>
                      </button>
                    </RichTooltip>
                  </li>
                );
              })}
            </ul>
          )}

          {authUser && (
            <div className="shrink-0 border-t border-bim-line px-2 py-1">
              <RichTooltip title={settingsLabel} side="top"
                description={isTH ? "เลือกการแจ้งเตือนที่ต้องการรับในโปรไฟล์" : "Choose which notifications to receive in your profile."}
                hint={isTH ? "ตั้งค่าการกล่าวถึง การมอบหมาย และการเปลี่ยนสถานะได้" : "Set preferences for mentions, assignments, and status changes."}>
                <button type="button" onClick={() => {
                  setNotifMenuOpen(false);
                  setProfileModalOpen(true);
                }} className={`${notifControlClass} inline-flex h-8 items-center gap-1.5 rounded-md px-2 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-brandDark`}>
                  <Settings size={14} strokeWidth={1.85} aria-hidden />{settingsLabel}
                </button>
              </RichTooltip>
            </div>
          )}
        </section>
      )}
    </div>
  );
}

export function PortalTopbar() {
  const {
    setLang,
    isReadOnly,
    linkContext,
    viewLevel,
    routeTab,
    openBuildingTab,
    authUser,
    setMembersModalOpen,
    setMembersModalProjectId,
    userMenuOpen,
    setUserMenuOpen,
    setProfileModalOpen,
    projects,
    setSyncError,
    lastCloudPullUtc,
    cloudSyncBusy,
    pendingOutboxCount,
    pendingOutboxError,
    retryPendingOutboxNow,
    lastPullUtcByBuildingRef,
    hydratedCloudBuildingIdsRef,
    cloudWorkspaceStatus,
    cloudLastSyncUtc,
    cachedModelCount,
    setCachedModelCount,
    localDbMenuOpen,
    setLocalDbMenuOpen,
    headerRef,
    toggleHeaderPopover,
    activeProject,
    userRoleByProject,
    effectiveCanManageMembers,
    isProjectAdmin,
    activeBuilding,
    loadCloudWorkspaceNow,
    handleClear3dCacheOnly,
    isTH,
    activeBuildingGates,
    pullCloudUpdatesNow,
    pullCloudModelsNow,
    handleSignOut,
    supabaseReady,
  } = usePortal();
  const userMenuRef = useRef<HTMLDivElement>(null);
  const localDbMenuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!userMenuOpen && !localDbMenuOpen) return;
    const handleOutsidePointerDown = (event: PointerEvent) => {
      const target = event.target as Node;
      if (userMenuOpen && userMenuRef.current && !userMenuRef.current.contains(target)) {
        setUserMenuOpen(false);
      }
      if (localDbMenuOpen && localDbMenuRef.current && !localDbMenuRef.current.contains(target)) {
        setLocalDbMenuOpen(false);
      }
    };
    document.addEventListener("pointerdown", handleOutsidePointerDown, true);
    return () => {
      document.removeEventListener("pointerdown", handleOutsidePointerDown, true);
    };
  }, [userMenuOpen, localDbMenuOpen, setUserMenuOpen, setLocalDbMenuOpen]);

  const tools = [
    { tab: "3d", en: "3D & Issues", th: "3D และประเด็น", icon: Box },
    { tab: "report", en: "Report", th: "รายงาน", icon: FileText },
    { tab: "sync", en: "Sync", th: "ซิงก์", icon: RefreshCw },
    { tab: "settings", en: "Settings", th: "ตั้งค่า", icon: Settings },
  ] as const;
  const linkClass = "inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-2 text-xs font-semibold hover:bg-bim-surfaceAlt focus-visible:outline focus-visible:outline-2 focus-visible:outline-bim-brand";
  return (
    <header ref={headerRef} className="sticky top-0 z-30 grid shrink-0 grid-cols-[minmax(0,1fr)_auto] items-center gap-x-2 border-b border-bim-line bg-white/95 px-3 py-0.5 backdrop-blur-md lg:flex lg:min-h-[52px] lg:flex-wrap lg:justify-between lg:bg-white/85 lg:py-1 print:hidden">
      <nav className="flex min-w-0 items-center gap-1 max-lg:col-start-1 max-lg:row-start-1 max-lg:min-h-[44px]" aria-label={isTH ? "โครงการและอาคาร" : "Projects and buildings"}>
        <RichTooltip title={isTH ? "โครงการทั้งหมด" : "All projects"} description={isTH ? "เปิดหน้าเลือกโครงการ" : "Open the project hub"} hint={isTH ? "เลือกอาคารจากหน้าโครงการ" : "Choose a building from its project"}>
          <Link href={buildProjectsUrl(linkContext)} aria-label={isTH ? "โครงการทั้งหมด" : "All projects"} className="flex size-[30px] cursor-pointer items-center justify-center rounded-[24%] bg-bim-brand font-bold text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-bim-brand">B</Link>
        </RichTooltip>
        {activeProject ? (
          <>
            <ChevronRight size={14} className={activeBuilding ? "hidden lg:block" : ""} aria-hidden />
            <RichTooltip className={activeBuilding ? "max-lg:hidden" : "min-w-0"} title={activeProject.projectName} description={isTH ? "ดูรายการอาคารของโครงการ" : "View this project's buildings"} hint={isTH ? "เลือกอาคารเพื่อเปิด Workspace" : "Select a building to open its workspace"}>
              <Link href={buildProjectUrl(activeProject.id, linkContext)} className={linkClass + " max-lg:max-w-full"}><span className="max-lg:truncate">{activeProject.projectCode}</span></Link>
            </RichTooltip>
          </>
        ) : <span className="px-2 text-xs font-semibold text-bim-ink">{isTH ? "โครงการ" : "Projects"}</span>}
        {activeProject && activeBuilding && (
          <>
            <ChevronRight size={14} className="hidden lg:block" aria-hidden />
            <details key={activeBuilding.id} className="relative min-w-0">
              <summary className={linkClass + " list-none max-lg:max-w-full max-lg:px-1.5 [&::-webkit-details-marker]:hidden"}>
                <span className="max-lg:truncate"><span className="lg:hidden">{activeProject.projectCode} · </span>{activeBuilding.buildingName}</span><ChevronDown size={14} className="max-lg:shrink-0" aria-hidden />
              </summary>
              <div className="absolute left-0 top-full w-56 rounded-md border border-bim-line bg-white p-1 shadow-md max-lg:z-10 max-lg:max-h-[50dvh] max-lg:overflow-y-auto">
                <Link href={buildProjectUrl(activeProject.id, linkContext)} className={linkClass + " mb-1 flex w-full border-b border-bim-line text-bim-brandDark lg:hidden"}>
                  <span className="truncate">{activeProject.projectName}</span>
                </Link>
                {activeProject.buildings.map((building) => (
                  <Link key={building.id} className={linkClass + " flex w-full"} href={buildBuildingTabUrl(activeProject.id, building.id, routeTab ?? "3d", linkContext)} aria-current={building.id === activeBuilding.id ? "location" : undefined}>
                    <span className="max-lg:truncate">{building.buildingCode} · {building.buildingName}</span>
                  </Link>
                ))}
              </div>
            </details>
          </>
        )}
      </nav>
      {activeProject && activeBuilding && (
        <nav className="flex items-center gap-0.5 max-lg:col-span-2 max-lg:row-start-2 max-lg:h-[34px] max-lg:overflow-x-auto max-lg:whitespace-nowrap max-lg:[scrollbar-width:none] max-lg:[&>*]:shrink-0 lg:flex-wrap [@media(max-width:480px)]:justify-between" aria-label={isTH ? "หน้า Workspace" : "Workspace views"}>
          {tools.filter(({ tab }) => (tab !== "sync" || isProjectAdmin) && (tab !== "settings" || isProjectAdmin || !activeBuildingGates?.isWorkspaceUnlocked)).map(({ tab, en, th, icon: Icon }) => (
            <RichTooltip key={tab} title={isTH ? th : en} description={isTH ? "เปิดหน้านี้ของอาคาร" : "Open this building view"} hint={isTH ? "สลับหน้าภายในอาคารเดิมได้" : "Switch views within this building"}>
              <Link prefetch={false} href={buildBuildingTabUrl(activeProject.id, activeBuilding.id, tab, linkContext)} aria-current={routeTab === tab ? "page" : undefined} className={linkClass + (routeTab === tab ? " bg-bim-brandSoft text-bim-brandDark" : " text-bim-ink2")}>
                <Icon size={14} aria-hidden />{isTH ? th : en}
              </Link>
            </RichTooltip>
          ))}
        </nav>
      )}
      {/* RIGHT: Compact Status/DB + Bell + Lang + Unified User Profile */}
      <div className="flex items-center gap-1 max-lg:col-start-2 max-lg:row-start-1 lg:gap-1.5">
        {isReadOnly ? (
          <span className="inline-flex h-8 items-center gap-1.5 rounded-full border border-bim-warn/30 bg-bim-warnSoft px-2.5 text-[11px] font-bold text-bim-warn max-sm:w-8 max-sm:justify-center max-sm:px-0">
            <Eye className="h-3.5 w-3.5" strokeWidth={2} aria-hidden />
            <span className="max-sm:sr-only">Read-Only</span>
          </span>
        ) : (
          <>
            {pendingOutboxCount > 0 && (
              <RichTooltip
                layout="contents"
                align="right"
                title={
                  isTH
                    ? cloudSyncBusy
                      ? `กำลังส่ง ${pendingOutboxCount} รายการขึ้น Cloud`
                      : `รอส่ง ${pendingOutboxCount} รายการ (บันทึกในเบราว์เซอร์แล้ว)`
                    : cloudSyncBusy
                      ? `Uploading ${pendingOutboxCount} pending edit(s)`
                      : `${pendingOutboxCount} unsent edit(s) saved locally`
                }
                description={
                  isTH
                    ? pendingOutboxError
                      ? `การส่งล่าสุดขัดข้อง (${pendingOutboxError}) ระบบเก็บการแก้ไขไว้ใน IndexedDB แล้วและจะส่งซ้ำอัตโนมัติเมื่อเชื่อมต่อได้`
                      : "ระบบสำรองการแก้ไขไว้ใน IndexedDB ของเบราว์เซอร์แล้ว เพื่อป้องกันข้อมูลสูญหายหากปิดแท็บ"
                    : pendingOutboxError
                      ? `Last push failed (${pendingOutboxError}). Edits are safely queued in IndexedDB and will auto-retry when online.`
                      : "Your unsent edits are persisted safely in browser IndexedDB so closing the tab will not lose work."
                }
                hint={
                  isTH
                    ? "คลิกเพื่อลองส่งข้อมูลขึ้น Cloud ทันที"
                    : "Click to retry uploading pending edits now."
                }
              >
                <button
                  type="button"
                  onClick={() => void retryPendingOutboxNow()}
                  className={`flex h-8 cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-bold transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand motion-reduce:transition-none max-lg:w-8 max-lg:justify-center max-lg:px-0 ${
                    cloudSyncBusy
                      ? "border-bim-brand/40 bg-bim-brandSoft text-bim-brandDark hover:brightness-95"
                      : "border-bim-warn/40 bg-bim-warnSoft text-bim-warn hover:brightness-95"
                  }`}
                  aria-label={
                    isTH
                      ? `รอส่ง ${pendingOutboxCount} รายการขึ้น Cloud — คลิกเพื่อส่งซ้ำ`
                      : `${pendingOutboxCount} unsent edit(s) queued — click to retry`
                  }
                >
                  <CloudUpload
                    className={`h-3.5 w-3.5 shrink-0 ${cloudSyncBusy ? "animate-pulse motion-reduce:animate-none" : ""}`}
                    strokeWidth={2}
                    aria-hidden
                  />
                  <span className="max-lg:sr-only tabular-nums">
                    {cloudSyncBusy
                      ? isTH
                        ? `กำลังส่ง ${pendingOutboxCount} รายการ...`
                        : `Saving ${pendingOutboxCount}...`
                      : isTH
                        ? `รอส่ง ${pendingOutboxCount} รายการ`
                        : `${pendingOutboxCount} unsent`}
                  </span>
                </button>
              </RichTooltip>
            )}
            <div ref={localDbMenuRef} className="lg:relative">
            <RichTooltip layout="contents" title={
                isTH
                  ? "สถานะ Cloud Storage (Supabase + Cloudflare R2) — คลิกเพื่อดูรายละเอียด"
                  : "Cloud Storage Status (Supabase + Cloudflare R2)"
              }
              description={isTH ? "ดูสถานะการเชื่อมต่อและรายละเอียดแคชในเครื่อง" : "View the connection status and local cache details."} hint={isTH ? "ใช้รีเฟรช Cloud เพื่อโหลดข้อมูลอาคารใหม่" : "Use Refresh Cloud to reload the building data."}>
              <button
                type="button"
                onClick={() => {
                  if (!localDbMenuOpen) {
                    void listCachedFrags()
                      .then((frags) => setCachedModelCount(frags.length))
                      .catch(() => { });
                  }
                  toggleHeaderPopover("localdb");
                }}
                className={`flex h-8 cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-bold transition-colors max-lg:w-8 max-lg:justify-center max-lg:px-0 ${cloudWorkspaceStatus === "error"
                    ? "border-bim-danger/40 bg-bim-dangerSoft text-bim-danger"
                    : "border-bim-success/30 bg-bim-successSoft text-bim-success hover:brightness-95"
                  }`}
                aria-label={
                isTH
                  ? "สถานะ Cloud Storage (Supabase + Cloudflare R2) — คลิกเพื่อดูรายละเอียด"
                  : "Cloud Storage Status (Supabase + Cloudflare R2)"
              }
              >
                <span
                  className={`h-2 w-2 rounded-full ${cloudWorkspaceStatus === "error"
                      ? "bg-bim-danger"
                      : cloudWorkspaceStatus === "loading" ||
                        cloudWorkspaceStatus === "saving" ||
                        cloudSyncBusy
                        ? "bg-bim-brand"
                        : "bg-bim-success"
                    }`}
                />
                <span className="max-lg:sr-only">
                  {cloudWorkspaceStatus === "saving" || cloudSyncBusy
                    ? isTH
                      ? "กำลังซิงก์..."
                      : "Syncing..."
                    : cloudWorkspaceStatus === "loading"
                      ? isTH
                        ? "กำลังโหลด Cloud..."
                        : "Loading..."
                      : cloudWorkspaceStatus === "error"
                        ? isTH
                          ? "Cloud Error"
                          : "Cloud Error"
                        : supabaseReady
                          ? "Cloud Live"
                          : isTH
                            ? "Cloud พร้อม"
                            : "Cloud Ready"}
                </span>
              </button>
            </RichTooltip>

            {localDbMenuOpen && (
              <div className="absolute right-3 top-[46px] z-40 w-72 max-w-[calc(100vw-1.5rem)] overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg lg:right-0 lg:top-9">
                <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                  <div className="text-xs font-bold text-bim-ink">
                    {isTH ? "Cloud Storage (Supabase + R2)" : "Cloud Storage (Supabase + R2)"}
                  </div>
                  <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                    description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button aria-label={isTH ? "ปิด" : "Close"}
                      type="button"
                      onClick={() => setLocalDbMenuOpen(false)}
                      className="cursor-pointer rounded px-1.5 text-xs font-bold text-bim-ink3 hover:bg-bim-neutralSoft hover:text-bim-ink"
                    >
                      <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                    </button>
                  </RichTooltip>
                </div>
                <div className="space-y-2 p-3 text-[11px]">
                  <div className="rounded border border-bim-line bg-bim-surfaceAlt p-2 text-[10.5px] text-bim-ink2">
                    <div>
                      Database:{" "}
                      <b className="text-bim-ink">
                        {supabaseReady ? "Supabase Cloud (100%)" : "Local Cloud Dev Store"}
                      </b>
                    </div>
                    <div>
                      3D &amp; .bimsync:{" "}
                      <b className="text-bim-ink">Cloudflare R2 + Presigned URL</b>
                    </div>
                    <div>
                      3D Read-Only Cache:{" "}
                      <code className="font-semibold text-bim-ink">bim-frag-cache</code>
                    </div>
                  </div>
                  <div className="grid grid-cols-2 gap-1.5 text-bim-ink2">
                    <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                      <div className="text-[9.5px] text-bim-ink3">Projects / Buildings</div>
                      <div className="font-bold text-bim-ink">
                        {projects.length} /{" "}
                        {projects.reduce((s, p) => s + p.buildings.length, 0)}
                      </div>
                    </div>
                    <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                      <div className="text-[9.5px] text-bim-ink3">BIM Issues</div>
                      <div className="font-bold text-bim-ink">
                        {projects.reduce(
                          (s, p) => s + p.buildings.reduce((sb, b) => sb + b.issues.length, 0),
                          0
                        )}
                      </div>
                    </div>
                    <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                      <div className="text-[9.5px] text-bim-ink3">
                        {isTH ? "แคช 3D (.ifc) ในเครื่อง" : "3D IFC Cache"}
                      </div>
                      <div className="font-bold text-bim-ink">{cachedModelCount}</div>
                    </div>
                    <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                      <div className="text-[9.5px] text-bim-ink3">
                        {isTH ? "ซิงก์ล่าสุด" : "Last Cloud Sync"}
                      </div>
                      <div className="font-bold text-bim-ink">
                        {cloudLastSyncUtc || lastCloudPullUtc
                          ? new Date(
                            (cloudLastSyncUtc || lastCloudPullUtc)!
                          ).toLocaleTimeString()
                          : "—"}
                      </div>
                    </div>
                  </div>
                  {pendingOutboxCount > 0 && (
                    <div className="rounded border border-bim-warn/40 bg-bim-warnSoft p-2 text-[10.5px] text-bim-warn">
                      <div className="flex items-center justify-between gap-2 font-bold">
                        <span>
                          {isTH
                            ? `คิวรอส่งในเครื่อง: ${pendingOutboxCount} รายการ`
                            : `Local Outbox Queue: ${pendingOutboxCount} item(s)`}
                        </span>
                        <RichTooltip
                          layout="contents"
                          title={isTH ? "ส่งคิวที่ค้างตอนนี้" : "Retry queued edits now"}
                          description={
                            isTH
                              ? "ส่งการแก้ไขประเด็นที่บันทึกค้างอยู่ใน IndexedDB ขึ้น Cloud ทันที"
                              : "Flush pending issue edits from IndexedDB to Cloud now."
                          }
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when focused."}
                        >
                          <button
                            type="button"
                            disabled={cloudSyncBusy}
                            onClick={() => void retryPendingOutboxNow()}
                            className="inline-flex h-6 cursor-pointer items-center gap-1 rounded border border-bim-warn/40 bg-bim-surface px-2 text-[10px] font-bold text-bim-warn hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand disabled:cursor-not-allowed disabled:opacity-50"
                          >
                            <CloudUpload className="h-3 w-3 shrink-0" strokeWidth={2} aria-hidden />
                            <span>{isTH ? "ส่งซ้ำตอนนี้" : "Retry now"}</span>
                          </button>
                        </RichTooltip>
                      </div>
                      {pendingOutboxError && (
                        <div className="mt-1 line-clamp-2 text-[10px] text-bim-danger">
                          {pendingOutboxError}
                        </div>
                      )}
                    </div>
                  )}
                  <div className="flex gap-1.5 pt-1">
                    <RichTooltip layout="contents" title={isTH ? "รีเฟรช Cloud" : "Refresh Cloud"}
                      description={isTH ? "โหลด Workspace และข้อมูล Cloud ของอาคารปัจจุบันอีกครั้ง" : "Reload the workspace and the active building’s Cloud data."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => {
                          hydratedCloudBuildingIdsRef.current.clear();
                          lastPullUtcByBuildingRef.current.clear();
                          void loadCloudWorkspaceNow();
                          if (activeBuilding) {
                            void pullCloudUpdatesNow({ silent: false, forceFull: true });
                            void pullCloudModelsNow();
                          }
                        }}
                        className="inline-flex h-8 flex-1 cursor-pointer items-center justify-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface text-[11px] font-bold text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
                      >
                        <RefreshCw className="h-3 w-3 shrink-0" strokeWidth={2} />
                        <span>{isTH ? "รีเฟรช Cloud" : "Refresh Cloud"}</span>
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "ล้างแคช 3D" : "Clear 3D cache"}
                      description={isTH ? "ล้างแคชโมเดล 3D ที่ดาวน์โหลดไว้ในเครื่อง" : "Clear the local cache of downloaded 3D models."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => void handleClear3dCacheOnly()}
                        className="inline-flex h-8 flex-1 cursor-pointer items-center justify-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface text-[11px] font-bold text-bim-ink2 hover:border-bim-warn hover:bg-bim-warnSoft hover:text-bim-warn"
                      >
                        <RotateCcw className="h-3 w-3 shrink-0" strokeWidth={2} />
                        <span>{isTH ? "ล้างแคช 3D" : "Clear 3D Cache"}</span>
                      </button>
                    </RichTooltip>
                  </div>
                </div>
              </div>
            )}
          </div>
          </>
        )}

        <TeamNotificationPopover />

        <RichTooltip layout="contents" title={isTH ? "สลับภาษา TH / EN" : "Switch Language EN / TH"}
          description={isTH ? "สลับภาษาแสดงผลของเว็บระหว่างไทยและอังกฤษ" : "Switch the portal interface between Thai and English."} hint={isTH ? "ป้ายชื่อและคำแนะนำจะเปลี่ยนภาษาทันที" : "Labels and tooltips update immediately."}>
          <button
            type="button"
            onClick={() => setLang(isTH ? "en" : "th")}
            aria-label={isTH ? "สลับภาษา TH / EN" : "Switch Language EN / TH"}
            className="inline-flex h-8 min-w-8 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold leading-none text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
          >
            {isTH ? "TH" : "EN"}
          </button>
        </RichTooltip>

        {authUser && (
          <div ref={userMenuRef} className="relative">
            <RichTooltip layout="contents" title={isTH ? "เมนูบัญชี" : "Account menu"}
              description={isTH ? "เปิดโปรไฟล์และคำสั่งโครงการสำหรับบัญชีนี้" : "Open the profile and project actions for your account."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => toggleHeaderPopover("user")}
                className="flex h-8 cursor-pointer items-center gap-1.5 rounded-full border border-bim-lineStrong bg-bim-surfaceAlt pl-1 pr-2 text-xs hover:border-bim-brand hover:bg-bim-brandSoft"
              >
                <span
                  className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-[10px] font-bold text-white transition-colors"
                  style={{
                    backgroundColor:
                      AVATAR_TONE_HEX[authUser.avatarTone ?? "brand"] ?? AVATAR_TONE_HEX.brand,
                  }}
                >
                  {getInitials(authUser.displayName || authUser.email)}
                </span>
                <span className="hidden max-w-[110px] truncate font-bold text-bim-ink xl:inline">
                  {authUser.displayName}
                </span>
                <span
                  className={`hidden rounded-full px-1.5 py-0.5 text-[9.5px] font-bold sm:inline ${authUser.isSuperAdmin
                      ? "bg-bim-goldSoft text-bim-gold"
                      : "bg-bim-brandSoft text-bim-brandDark"
                    }`}
                >
                  {authUser.isSuperAdmin
                    ? "Super Admin"
                    : activeProject
                      ? userRoleByProject[activeProject.id] ?? "Member"
                      : "Member"}
                </span>
                <span className="text-[9px] text-bim-ink3"><ChevronDown size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /></span>
              </button>
            </RichTooltip>

            {userMenuOpen && (
              <div className="absolute right-0 top-9 z-40 w-64 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                <div className="border-b border-bim-line bg-bim-surfaceAlt px-3 py-2.5">
                  <div className="truncate text-xs font-bold text-bim-ink">{authUser.displayName}</div>
                  <div className="truncate text-[10.5px] text-bim-ink2">{authUser.email}</div>
                  {(authUser.jobRole || authUser.company) && (
                    <div className="mt-0.5 truncate text-[10.5px] text-bim-ink3">
                      {[authUser.jobRole, authUser.company].filter(Boolean).join(" · ")}
                    </div>
                  )}
                  <div className="mt-1.5 flex flex-wrap gap-1">
                    <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[9.5px] font-bold text-bim-info">
                      {authUser.providerLabel}
                    </span>
                    {authUser.isSuperAdmin && (
                      <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[9.5px] font-bold text-bim-gold">
                        Super Admin
                      </span>
                    )}
                  </div>
                </div>
                <RichTooltip layout="contents" title={isTH ? "โปรไฟล์" : "Profile"}
                  description={isTH ? "เปิดโปรไฟล์และการตั้งค่าการแจ้งเตือน" : "Open your profile and notification preferences."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => {
                      setUserMenuOpen(false);
                      setProfileModalOpen(true);
                    }}
                    className="flex w-full cursor-pointer items-center gap-2 border-b border-bim-line px-3 py-2 text-left text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft hover:text-bim-brandDark"
                  >
                    <User className="h-3.5 w-3.5 shrink-0 text-bim-brand" strokeWidth={2} />
                    <span>{isTH ? "โปรไฟล์ & บัญชีของฉัน" : "My Profile & Account"}</span>
                  </button>
                </RichTooltip>
                {effectiveCanManageMembers && activeProject && (
                  <RichTooltip layout="contents" title={isTH ? "จัดการสมาชิกโครงการ" : "Manage project members"}
                    description={isTH ? "เปิดรายการสมาชิกและสิทธิ์ของโครงการนี้" : "Open this project’s members and permissions."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => {
                        setUserMenuOpen(false);
                        setMembersModalProjectId(activeProject.id);
                        setMembersModalOpen(true);
                      }}
                      className="flex w-full cursor-pointer items-center gap-2 px-3 py-2 text-left text-xs font-medium text-bim-ink hover:bg-bim-brandSoft hover:text-bim-brandDark"
                    >
                      <Users className="h-3.5 w-3.5 shrink-0 text-bim-ink2" strokeWidth={2} />
                      <span>{isTH ? "จัดการสมาชิก & สิทธิ์" : "Manage Members & Permissions"}</span>
                    </button>
                  </RichTooltip>
                )}
                {viewLevel === "workspace" && isProjectAdmin && activeBuilding && (
                  <RichTooltip layout="contents" title={isTH ? "ตั้งค่าอาคาร" : "Building settings"}
                    description={isTH ? "เปิดการตั้งค่าของอาคารที่เลือก" : "Open settings for the selected building."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => {
                        setUserMenuOpen(false);
                        setSyncError("");
                        openBuildingTab("settings");
                      }}
                      className="flex w-full cursor-pointer items-center gap-2 px-3 py-2 text-left text-xs font-medium text-bim-ink hover:bg-bim-brandSoft hover:text-bim-brandDark"
                    >
                      <Compass className="h-3.5 w-3.5 shrink-0 text-bim-ink2" strokeWidth={2} />
                      <span>{isTH ? "Setup Wizard (ตั้งค่าอาคาร)" : "Setup Wizard (Building Config)"}</span>
                    </button>
                  </RichTooltip>
                )}
                <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
                  description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => void handleSignOut()}
                    className="flex w-full cursor-pointer items-center gap-2 border-t border-bim-line px-3 py-2 text-left text-xs font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                  >
                    <LogOut className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                    <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}</span>
                  </button>
                </RichTooltip>
              </div>
            )}
          </div>
        )}
      </div>
    </header>
  );
}
