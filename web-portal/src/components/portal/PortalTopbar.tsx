"use client";

import { listCachedFrags } from "@/lib/frag-cache";
import {
  Box, ChevronRight, Compass, Eye,
  FileText, LogOut,
  RefreshCw,
  RotateCcw,
  Settings, User,
  Users
} from "lucide-react";
import {
  AVATAR_TONE_HEX, getInitials
} from "@/lib/auth-rbac";

import Link from "next/link";
import { ChevronDown } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { buildBuildingTabUrl, buildProjectUrl, buildProjectsUrl } from "@/lib/portal-routes";
import { usePortal } from "./PortalProvider";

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
    notifMenuOpen,
    setNotifMenuOpen,
    notifTab,
    setNotifTab,
    notifications,
    setNotifications,
    setSyncError,
    lastCloudPullUtc,
    cloudSyncBusy,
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
    issues,
    loadCloudWorkspaceNow,
    handleClear3dCacheOnly,
    isTH,
    activeBuildingGates,
    pullCloudUpdatesNow,
    pullCloudModelsNow,
    handleSignOut,
    openIssue,
    supabaseReady,
  } = usePortal();
  const tools = [
    { tab: "3d", en: "3D & Issues", th: "3D และประเด็น", icon: Box },
    { tab: "report", en: "Report", th: "รายงาน", icon: FileText },
    { tab: "sync", en: "Sync", th: "ซิงก์", icon: RefreshCw },
    { tab: "settings", en: "Settings", th: "ตั้งค่า", icon: Settings },
  ] as const;
  const linkClass = "inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-2 text-xs font-semibold hover:bg-bim-surfaceAlt focus-visible:outline focus-visible:outline-2 focus-visible:outline-bim-brand";
  return (
    <header ref={headerRef} className="sticky top-0 z-30 flex min-h-[52px] shrink-0 flex-wrap items-center justify-between gap-x-2 border-b border-bim-line bg-white/85 px-3 py-1 backdrop-blur-md print:hidden">
      <nav className="flex min-w-0 items-center gap-1" aria-label={isTH ? "โครงการและอาคาร" : "Projects and buildings"}>
        <RichTooltip title={isTH ? "โครงการทั้งหมด" : "All projects"} description={isTH ? "เปิดหน้าเลือกโครงการ" : "Open the project hub"} hint={isTH ? "เลือกอาคารจากหน้าโครงการ" : "Choose a building from its project"}>
          <Link href={buildProjectsUrl(linkContext)} aria-label={isTH ? "โครงการทั้งหมด" : "All projects"} className="flex size-[30px] cursor-pointer items-center justify-center rounded-[24%] bg-bim-brand font-bold text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-bim-brand">B</Link>
        </RichTooltip>
        {activeProject ? (
          <>
            <ChevronRight size={14} aria-hidden />
            <RichTooltip title={activeProject.projectName} description={isTH ? "ดูรายการอาคารของโครงการ" : "View this project's buildings"} hint={isTH ? "เลือกอาคารเพื่อเปิด Workspace" : "Select a building to open its workspace"}>
              <Link href={buildProjectUrl(activeProject.id, linkContext)} className={linkClass}>{activeProject.projectCode}</Link>
            </RichTooltip>
          </>
        ) : <span className="px-2 text-xs font-semibold text-bim-ink">{isTH ? "โครงการ" : "Projects"}</span>}
        {activeProject && activeBuilding && (
          <>
            <ChevronRight size={14} aria-hidden />
            <details key={activeBuilding.id} className="relative">
              <summary className={linkClass + " list-none"}>{activeBuilding.buildingName}<ChevronDown size={14} aria-hidden /></summary>
              <div className="absolute left-0 top-full w-56 rounded-md border border-bim-line bg-white p-1 shadow-md">
                {activeProject.buildings.map((building) => (
                  <Link key={building.id} className={linkClass + " flex w-full"} href={buildBuildingTabUrl(activeProject.id, building.id, routeTab ?? "3d", linkContext)} aria-current={building.id === activeBuilding.id ? "location" : undefined}>
                    {building.buildingCode} · {building.buildingName}
                  </Link>
                ))}
              </div>
            </details>
          </>
        )}
      </nav>
      {activeProject && activeBuilding && (
        <nav className="flex flex-wrap items-center gap-0.5" aria-label={isTH ? "หน้า Workspace" : "Workspace views"}>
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
      <div className="flex items-center gap-1.5">
        {isReadOnly ? (
          <span className="inline-flex h-8 items-center gap-1.5 rounded-full border border-bim-warn/30 bg-bim-warnSoft px-2.5 text-[11px] font-bold text-bim-warn">
            <Eye className="h-3.5 w-3.5" strokeWidth={2} />
            <span>Read-Only</span>
          </span>
        ) : (
          <div className="relative">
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
              className={`flex h-8 cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-bold transition-colors ${cloudWorkspaceStatus === "error"
                  ? "border-bim-danger/40 bg-bim-dangerSoft text-bim-danger"
                  : "border-bim-success/30 bg-bim-successSoft text-bim-success hover:brightness-95"
                }`}
              title={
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
              <span className="hidden sm:inline">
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

            {localDbMenuOpen && (
              <div className="absolute right-0 top-9 z-40 w-72 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                  <div className="text-xs font-bold text-bim-ink">
                    {isTH ? "Cloud Storage (Supabase + R2)" : "Cloud Storage (Supabase + R2)"}
                  </div>
                  <button
                    type="button"
                    onClick={() => setLocalDbMenuOpen(false)}
                    className="cursor-pointer rounded px-1.5 text-xs font-bold text-bim-ink3 hover:bg-bim-neutralSoft hover:text-bim-ink"
                  >
                    ✕
                  </button>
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
                  <div className="flex gap-1.5 pt-1">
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
                      className="inline-flex h-8 flex-1 cursor-pointer items-center justify-center gap-1 rounded border border-bim-brand bg-bim-brandSoft text-[11px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white"
                    >
                      <RefreshCw className="h-3 w-3 shrink-0" strokeWidth={2} />
                      <span>{isTH ? "รีเฟรช Cloud" : "Refresh Cloud"}</span>
                    </button>
                    <button
                      type="button"
                      onClick={() => void handleClear3dCacheOnly()}
                      className="inline-flex h-8 flex-1 cursor-pointer items-center justify-center gap-1 rounded border border-bim-lineStrong bg-bim-surfaceAlt text-[11px] font-bold text-bim-ink hover:border-bim-warn hover:bg-bim-warnSoft hover:text-bim-warn"
                    >
                      <RotateCcw className="h-3 w-3 shrink-0" strokeWidth={2} />
                      <span>{isTH ? "ล้างแคช 3D" : "Clear 3D Cache"}</span>
                    </button>
                  </div>
                </div>
              </div>
            )}
          </div>
        )}

        {(() => {
          const unreadCount = notifications.filter((n) => n.unread).length;
          const mentionCount = notifications.filter((n) => n.isMention).length;
          const filteredNotifs = notifications.filter((n) => {
            if (notifTab === "unread") return n.unread;
            if (notifTab === "mentions") return Boolean(n.isMention);
            return true;
          });
          return (
            <div className="relative">
              <button
                type="button"
                onClick={() => toggleHeaderPopover("notif")}
                className="relative flex h-8 w-8 items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-xs font-bold text-bim-ink hover:border-bim-brand hover:bg-bim-brandSoft"
                title={isTH ? "แจ้งเตือน TeamSync ล่าสุด" : "TeamSync Notifications"}
              >
                <span>🔔</span>
                {unreadCount > 0 && (
                  <span className="absolute -right-1 -top-1 flex h-4 min-w-[16px] items-center justify-center rounded-full border border-bim-surface bg-bim-danger px-1 text-[9px] font-bold text-white">
                    {unreadCount}
                  </span>
                )}
              </button>

              {notifMenuOpen && (
                <div className="absolute right-0 top-9 z-40 w-80 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                  <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                    <span className="text-xs font-bold text-bim-ink">
                      🔔 {isTH ? `แจ้งเตือนทีม (${unreadCount})` : `Team Notifications (${unreadCount})`}
                    </span>
                    {notifications.length > 0 && (
                      <button
                        type="button"
                        onClick={() =>
                          setNotifications((prev) => prev.map((n) => ({ ...n, unread: false })))
                        }
                        className="text-[10.5px] font-semibold text-bim-brandDark hover:underline"
                      >
                        {isTH ? "อ่านทั้งหมดแล้ว" : "Mark all read"}
                      </button>
                    )}
                  </div>
                  <div className="flex items-center gap-1 border-b border-bim-line bg-bim-rowAlt px-3 py-1.5">
                    {(
                      [
                        ["all", isTH ? `ทั้งหมด (${notifications.length})` : `All (${notifications.length})`],
                        ["unread", isTH ? `ยังไม่อ่าน (${unreadCount})` : `Unread (${unreadCount})`],
                        ["mentions", `[@Mentions] (${mentionCount})`],
                      ] as const
                    ).map(([tabKey, tabLabel]) => (
                      <button
                        key={tabKey}
                        type="button"
                        onClick={() => setNotifTab(tabKey)}
                        className={`rounded-full border px-2 py-0.5 text-[9.5px] font-bold ${notifTab === tabKey
                            ? "border-bim-brand bg-bim-brand text-white"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                          }`}
                      >
                        {tabLabel}
                      </button>
                    ))}
                  </div>
                  <div className="max-h-72 divide-y divide-bim-line overflow-y-auto">
                    {filteredNotifs.length === 0 ? (
                      <div className="p-4 text-center text-[11px] text-bim-ink3">
                        {isTH
                          ? "ไม่มีรายการแจ้งเตือนในหมวดนี้"
                          : "No notifications in this tab"}
                      </div>
                    ) : (
                      filteredNotifs.slice(0, 20).map((n) => (
                        <button
                          key={n.id}
                          type="button"
                          onClick={() => {
                            setNotifications((prev) =>
                              prev.map((x) => (x.id === n.id ? { ...x, unread: false } : x))
                            );
                            openIssue(n.issueId);
                            setNotifMenuOpen(false);
                          }}
                          className={`flex w-full flex-col gap-0.5 px-3 py-2 text-left text-[11px] hover:bg-bim-surfaceAlt ${n.unread ? "bg-bim-brandSoft/35" : ""
                            }`}
                        >
                          <div className="flex items-center justify-between gap-1">
                            <span className="flex items-center gap-1">
                              <span className="font-bold text-bim-brandDark">{n.displayId}</span>
                              {n.isMention && (
                                <span className="rounded bg-bim-brandSoft px-1 text-[9px] font-bold text-bim-brandDark">
                                  @Mention
                                </span>
                              )}
                            </span>
                            <span className="text-[9.5px] text-bim-ink3">
                              {n.occurredAtUtc.slice(11, 16)} · {n.actor}
                            </span>
                          </div>
                          <div className="truncate font-semibold text-bim-ink">{n.title}</div>
                          <div className="text-[10.5px] text-bim-ink2">{n.summary}</div>
                        </button>
                      ))
                    )}
                  </div>
                </div>
              )}
            </div>
          );
        })()}

        <button
          type="button"
          onClick={() => setLang(isTH ? "en" : "th")}
          title={isTH ? "สลับภาษา TH / EN" : "Switch Language EN / TH"}
          className="h-8 rounded-md border border-bim-lineStrong bg-bim-surfaceAlt px-2 text-[11px] font-bold text-bim-ink hover:border-bim-brand hover:bg-bim-surface"
        >
          {isTH ? "TH" : "EN"}
        </button>

        {authUser && (
          <div className="relative">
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
                className={`rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${authUser.isSuperAdmin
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
              <span className="text-[9px] text-bim-ink3">▾</span>
            </button>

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
                {effectiveCanManageMembers && activeProject && (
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
                )}
                {viewLevel === "workspace" && isProjectAdmin && activeBuilding && (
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
                )}
                <button
                  type="button"
                  onClick={() => void handleSignOut()}
                  className="flex w-full cursor-pointer items-center gap-2 border-t border-bim-line px-3 py-2 text-left text-xs font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                >
                  <LogOut className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                  <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}</span>
                </button>
              </div>
            )}
          </div>
        )}
      </div>
    </header>
  );
}
