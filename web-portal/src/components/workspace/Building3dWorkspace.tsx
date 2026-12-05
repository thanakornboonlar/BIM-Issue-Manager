"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import { useSearchParams } from "next/navigation";
import { ClashDetectionWorkspace } from "@/components/ClashDetectionWorkspace";
import { CreateIssueModal } from "@/components/CreateIssueModal";
import { assignDisplayIds, buildMemberPickerOptions, type ClashHighlight, type ClashViewportApi } from "@/lib/clash-workspace";
import { buildMentionDirectory } from "@/lib/mention-directory";
import type { ProjectMemberRecord } from "@/lib/auth-rbac";
import { clashGuard } from "@/lib/clash-dedup";
import type { BimIssueModel } from "@/lib/types";
import { issueMediaSource } from "@/lib/issue-media-client";
import {
  ArrowDown, ArrowUp,
  ChevronLeft,
  ChevronRight, RotateCcw, X, Clock, Eye, Layers, MapPin, Target, AlertTriangle, Camera, Lock, ShieldCheck,
  PanelLeftClose, PanelLeftOpen, PanelRightOpen, Unlock
} from "lucide-react";
import { getStatusBadgeClass, ISSUE_STATUS_THEME } from "@/lib/status-theme";
import { CompactStatusFilter } from "@/components/ui/CompactStatusFilter";
import { IssueCardContextMenu } from "@/components/ui/IssueCardContextMenu";
import { OutlinedSelect } from "@/components/ui/OutlinedSelect";
import { RichTooltip } from "@/components/ui/RichTooltip";
import {
  changeIssueSortMode,
  ISSUE_SORT_MODES,
  issueSortDirLabel,
  issueSortModeLabel,
  toggleIssueSort
} from "@/lib/issue-sort";
import {
  DEFAULT_WORKSPACE_SIDEBAR_PREFS,
  loadWorkspaceSidebarPrefs,
  resolveEffectiveRightSidebarOpen,
  resolveWorkspaceGridColumns,
  saveWorkspaceSidebarPrefs
} from "@/lib/workspace-sidebar-layout";
import {
  ALL_ISSUE_STATUSES,
  buildIssueDeepLinkUrl, canAttachOrReplyOnWeb,
  canChangeIssueStatusOnWeb, isIssueOverdue, resolveIssueParticipantRole, type IssueSortMode
} from "@/lib/issue-permissions";
import type {
  IssuePriority
} from "@/lib/types";
import { ActivityTimeline, IssueCommentComposer } from "@/components/ActivityTimeline";
import { AttachmentsCard } from "@/components/AttachmentsCard";
import { BeforeAfterWipe } from "@/components/BeforeAfterWipe";
import { ElementRefsCard } from "@/components/ElementRefsCard";

import { usePortal } from "@/components/portal/PortalProvider";
import { useBuildingWorkspace } from "./BuildingWorkspaceProvider";
import TrackAViewport from "@/components/TrackAViewport";

export function Building3dWorkspace({ isActive }: { isActive: boolean }) {
  const {
    lang,
    pathname,
    linkContext,
    isReadOnly,
    showActionToast,
    activeProject,
    effectiveCanManageBuildings,
    effectiveReadOnly,
    isProjectAdmin,
    userIdentityTokens,
    activeBuilding,
    issues,
    federatedModels,
    originOffset,
    isImported,
    teamMembers,
    projectMembers,
    isTH,
    updateBuilding,
    persistBuildingToCloud,
    copyToClipboard,
    pushWebUpdatesToCloud,
    authUser,
    authAccessToken,
    authAccessTokenRef,
  } = usePortal();
  const {
    floorId,
    setFloorId,
    setSelectedIssueId,
    searchQuery,
    setSearchQuery,
    statusFilters,
    setStatusFilters,
    quickView,
    setQuickView,
    assigneeFilter,
    setAssigneeFilter,
    priorityFilter,
    setPriorityFilter,
    rootCauseFilter,
    setRootCauseFilter,
    issueSort,
    setIssueSort,
    focusElementRequest,
    setFocusElementRequest,
    cardContextMenu,
    setCardContextMenu,
    viewportCommand,
    quickGallery,
    setQuickGallery,
    assigneeOptions,
    rootCauseOptions,
    quickViewCounts,
    statusCounts,
    floorFilterOptions,
    hasActiveIssueFilters,
    handleResetIssueFilters,
    visibleIssues,
    selectedIssue,
    issueLoadState,
    issueListLoading,
    dispatchViewportCommand,
    handleAttachAfter,
    handleChangeIssueStatus,
    handleApproveClose,
    handleSetImageRole,
    handleDeleteImage,
    handlePostComment,
    handleIfcMetadataExtracted,
    handleRegisterModel,
    handleRemoveModel,
    handlePublishModelToCloudR2,
  } = useBuildingWorkspace();
  const api=useRef<ClashViewportApi|null>(null);
  const [clashOpen,setClashOpen]=useState(false),[testId,setTestId]=useState("");
  const [highlight,setHighlight]=useState<ClashHighlight|null>(null);
  const [draft,setDraft]=useState<{issue:BimIssueModel;penetration?:number;confirmedDeletion?:string;alternateSnapshot?:{labelEn:string;labelTh:string;dataUrl:string}}|null>(null);
  const saving=useRef(false);
  const canCreate=!effectiveReadOnly && issueLoadState==="loaded";
  useEffect(()=>{if(!isActive || !canCreate){setDraft(null);setClashOpen(false);setHighlight(null);}},[isActive,canCreate]);
  const memberPickerOptions = useMemo(
    () =>
      buildMemberPickerOptions({
        projectId: activeProject?.id,
        projectMembers,
        teamMembers,
        existingIssues: issues,
      }),
    [activeProject?.id, projectMembers, teamMembers, issues],
  );
  const [loadedMentionProfiles, setLoadedMentionProfiles] = useState<ReadonlyMap<string, string>>();
  const mentionProjectId = activeProject?.id;
  const shouldLoadMentionProfiles = isActive && Boolean(selectedIssue) && !effectiveReadOnly;
  useEffect(() => {
    if (!mentionProjectId || !authAccessToken || !shouldLoadMentionProfiles) return;
    const controller = new AbortController();
    const query = new URLSearchParams({ includeProfiles: "1", projectId: mentionProjectId });
    void (async () => {
      try {
        const response = await fetch(`/api/projects?${query}`, {
          cache: "no-store",
          headers: { Authorization: `Bearer ${authAccessToken}` },
          signal: controller.signal,
        });
        if (!response.ok) return;
        const { projectMembers: members } = (await response.json()) as {
          projectMembers?: ProjectMemberRecord[];
        };
        if (controller.signal.aborted || !Array.isArray(members)) return;
        const profiles = new Map<string, string>();
        for (const member of members) {
          if (member.projectId !== mentionProjectId) continue;
          const name = member.profileDisplayName?.trim();
          if (name) profiles.set(member.id, name);
        }
        setLoadedMentionProfiles(profiles);
      } catch {
        // Keep the names already available to the workspace if the lookup fails.
      }
    })();
    return () => controller.abort();
  }, [mentionProjectId, authAccessToken, shouldLoadMentionProfiles, projectMembers]);

  const mentionDirectory = useMemo(
    () => buildMentionDirectory({
      projectId: mentionProjectId,
      projectMembers,
      teamMembers,
      currentProfile: authUser,
      loadedProfiles: loadedMentionProfiles,
    }),
    [mentionProjectId, projectMembers, teamMembers, authUser, loadedMentionProfiles],
  );

  // ── Collapsible sidebars (maximum 3D viewport width) ─────────────────────────
  // Left issue list can collapse to a 36px rail (persisted). The right detail
  // panel starts closed so the viewport gets the width, auto-opens on every issue
  // selection, and can be locked open (persisted). Hooks stay above the
  // `if (!activeProject || !activeBuilding) return null;` guard below.
  const searchParams = useSearchParams();
  const urlIssueParam = searchParams.get("issue");
  const [leftSidebarOpen, setLeftSidebarOpen] = useState(DEFAULT_WORKSPACE_SIDEBAR_PREFS.leftOpen);
  const [rightSidebarLocked, setRightSidebarLocked] = useState(DEFAULT_WORKSPACE_SIDEBAR_PREFS.rightLocked);
  const [rightSidebarOpen, setRightSidebarOpen] = useState(Boolean(urlIssueParam));
  const prefsLoadedRef = useRef(false);
  const prevUrlIssueRef = useRef<string | null>(urlIssueParam);

  // Restore the persisted prefs once on mount; a locked panel must dock open.
  useEffect(() => {
    const saved = loadWorkspaceSidebarPrefs();
    setLeftSidebarOpen(saved.leftOpen);
    setRightSidebarLocked(saved.rightLocked);
    if (saved.rightLocked) setRightSidebarOpen(true);
    prefsLoadedRef.current = true;
  }, []);

  // Persist only user-relevant prefs (the right *open* flag stays session state).
  useEffect(() => {
    if (!prefsLoadedRef.current) return;
    saveWorkspaceSidebarPrefs({ leftOpen: leftSidebarOpen, rightLocked: rightSidebarLocked });
  }, [leftSidebarOpen, rightSidebarLocked]);

  // Deep links (`?issue=...` from the notification bell / report "Inspect in 3D")
  // must reveal the detail panel. NOTE: never watch `selectedIssue` here —
  // `BuildingWorkspaceProvider` auto-defaults it to `visibleIssues[0]` on load.
  useEffect(() => {
    if (urlIssueParam && urlIssueParam !== prevUrlIssueRef.current) setRightSidebarOpen(true);
    prevUrlIssueRef.current = urlIssueParam;
  }, [urlIssueParam]);

  const effectiveRightOpen = resolveEffectiveRightSidebarOpen(rightSidebarOpen, rightSidebarLocked);

  const draftPinPoint =
    draft && draft.issue.pinMetersX != null && draft.issue.pinMetersY != null
      ? { x: draft.issue.pinMetersX, y: draft.issue.pinMetersY, z: draft.issue.pinMetersZ ?? 2.8 }
      : null;
  if (!activeProject || !activeBuilding) return null;
  const reviewing=clashOpen && canCreate;
  /**
   * Every user-driven issue selection (list card, 3D pin, linked clash, saved
   * manual pin) also reveals the right detail panel — even when that same issue
   * is already selected — so details are never hidden behind a collapsed rail.
   */
  const handleSelectIssueAndOpen = (issueId: string) => {
    setSelectedIssueId(issueId);
    setRightSidebarOpen(true);
  };

  const canAttachReply = canAttachOrReplyOnWeb({
    issue: selectedIssue,
    isReadOnly: effectiveReadOnly,
    isAdmin: isProjectAdmin,
    userTokens: userIdentityTokens,
  });
  function exitClash(){setClashOpen(false);setHighlight(null);}
  async function saveIssues(drafts:BimIssueModel[],confirmedDeletion?:string){
    if(!canCreate || !activeProject || !activeBuilding || saving.current)throw new Error(isTH?"ยังบันทึกไม่ได้":"Cannot save issues now");
    const created=assignDisplayIds(issues,drafts,authUser?.displayName || authUser?.email || "Web Modeler").map(d=>({
      ...d,coordinateMode:activeBuilding.setupState?.coordinateMode ?? activeBuilding.lastSync?.coordinateMode ?? d.coordinateMode}));
    const next=[...issues];
    for(const issue of created){
      if(issue.sourceType==="Clash"){
        const result=clashGuard(issue.sourceReference!,issue.elementRefs,
          {x:issue.pinMetersX!,y:issue.pinMetersY!,z:issue.pinMetersZ!},next,activeBuilding.lastSync?.deletedSourceTombstones ?? []);
        if(result.duplicate)throw new Error(isTH?"Clash นี้เชื่อมกับประเด็นแล้ว":"Clash already linked");
        if(result.tombstone && result.tombstone.issueId!==confirmedDeletion)throw new Error(isTH?"ข้อมูลการลบเปลี่ยนแล้ว กรุณาเปิดรายการใหม่":"Deletion history changed. Reopen this result.");
      }
      next.push(issue);
    }
    saving.current=true;
    try {
      updateBuilding(activeProject.id,activeBuilding.id,b=>({...b,issues:[...b.issues,...created]}));
      await pushWebUpdatesToCloud(activeProject,{...activeBuilding,issues:next},undefined,{changedIssueIds:created.map(d=>d.id),throwOnError:true});
      setDraft(null);
      if (created.length === 1 && created[0].sourceType === "Manual") {
        handleSelectIssueAndOpen(created[0].id);
        showActionToast(
          isTH
            ? `บันทึกประเด็น ${created[0].displayId} พร้อมหมุด 3D แล้ว`
            : `Saved ${created[0].displayId} with 3D pin`,
        );
      }
    } finally {saving.current=false;}
  }
  return (
    <>
      <div className={"grid grid-cols-1 gap-3 lg:h-full " + resolveWorkspaceGridColumns({ reviewing, hasClashTest: Boolean(testId), leftOpen: leftSidebarOpen, rightOpen: effectiveRightOpen })}>
        {canCreate && <div className={reviewing?"flex min-h-0 min-w-0 flex-col":"hidden"}>
          <ClashDetectionWorkspace
            projectId={activeProject.id}
            buildingId={activeBuilding.id}
            initialCloudReport={activeBuilding.setupState?.clashReport ?? null}
            getAccessToken={() => authAccessTokenRef.current || null}
            onCloudReportChange={(meta) =>
              updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
                ...b,
                setupState: b.setupState
                  ? { ...b.setupState, clashReport: meta ?? undefined }
                  : {
                      coordinateMode: "Shared",
                      floorSourceMode: "auto_ifc",
                      step1Confirmed: true,
                      bimsyncSkipped: false,
                      launched: true,
                      ...(meta ? { clashReport: meta } : {}),
                    },
              }))
            }
            canUploadCloud={canCreate}
            canDeleteCloud={canCreate && isProjectAdmin}
            lang={lang} api={api} issues={issues} deleted={activeBuilding.lastSync?.deletedSourceTombstones ?? []} active={reviewing && isActive}
            testId={testId} onTest={setTestId} onExit={exitClash} onHighlight={setHighlight} onDraft={(issue,penetration,confirmedDeletion,alternateSnapshot)=>setDraft({issue,penetration,confirmedDeletion,alternateSnapshot})}
            onSave={saveIssues} onLinked={id=>{exitClash();handleSelectIssueAndOpen(id);}}/>
        </div>}
        {/* LEFT: ISSUE LIST PANEL */}
        <aside style={reviewing?{display:"none"}:undefined} className={(leftSidebarOpen?"flex":"hidden")+" max-h-[420px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full lg:max-h-none"}>
          <div className="relative z-20 border-b border-bim-line bg-bim-surfaceAlt p-2.5">
            <div className="mb-1.5 flex items-center justify-between gap-1 text-xs font-bold text-bim-ink">
              <span>
                {isTH ? "รายการประเด็น" : "Issues"}
                {issueListLoading
                  ? (activeBuilding.issueSummary ? ` (${activeBuilding.issueSummary.totalIssues})` : "")
                  : ` (${visibleIssues.length})`}
              </span>
              <div className="flex items-center gap-1.5">
                {hasActiveIssueFilters && (
                  <RichTooltip layout="contents" title={isTH ? "ล้างตัวกรอง" : "Reset filters"}
                    description={isTH ? "ล้างคำค้นหาและตัวกรองประเด็น" : "Clear the issue search and filters."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={handleResetIssueFilters}
                      className="inline-flex cursor-pointer items-center gap-1 text-[10.5px] font-bold text-bim-brand hover:underline"
                    >
                      <RotateCcw className="h-3 w-3" strokeWidth={2} />
                      <span>{isTH ? "ล้างตัวกรอง" : "Reset"}</span>
                    </button>
                  </RichTooltip>
                )}
                <span className="max-w-[110px] truncate rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-brandDark">
                  {activeBuilding.buildingCode}
                </span>
                <RichTooltip layout="contents"
                  title={isTH ? "ซ่อนแถบรายการประเด็น" : "Collapse issues sidebar"}
                  description={isTH ? "ย่อรายการประเด็นเหลือแถบเล็ก เพื่อคืนพื้นที่ให้โมเดล 3D" : "Collapse the issue list into a slim rail and give the width back to the 3D model."}
                  hint={isTH ? "กดปุ่มเปิดที่แถบด้านซ้ายเพื่อแสดงรายการอีกครั้ง" : "Use the expand button on the left rail to bring the list back."}>
                  <button
                    type="button"
                    onClick={() => setLeftSidebarOpen(false)}
                    aria-label={isTH ? "ซ่อนแถบรายการประเด็น" : "Collapse issues sidebar"}
                    className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <PanelLeftClose size={14} strokeWidth={2} />
                  </button>
                </RichTooltip>
              </div>
            </div>
            <input
              type="text"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder={isTH ? "ค้นหา ID, หัวข้อ, ผู้รับผิดชอบ..." : "Search ID, title, assignee..."}
              className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
            />

            {/* Group 1: View */}
            <div className="mt-2">
              <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                {isTH ? "มุมมอง" : "View"}
              </div>
              <div className="grid grid-cols-2 gap-1">
                {(
                  [
                    ["all", isTH ? "ทั้งหมด" : "All", quickViewCounts.all, null],
                    ["my_issues", isTH ? "งานของฉัน" : "My Issues", quickViewCounts.myIssues, Target],
                    ["watching", isTH ? "ติดตาม" : "Watching", quickViewCounts.watching, Eye],
                    ["overdue", isTH ? "เลยกำหนด" : "Overdue", quickViewCounts.overdue, AlertTriangle],
                  ] as const
                ).map(([key, label, cnt, Icon]) => {
                  const active = quickView === key;
                  return (
                    <RichTooltip layout="contents" key={key} title={label}
                      description={isTH ? "แสดงประเด็นตามมุมมองที่เลือก" : "Show issues for this quick view."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setQuickView(key)}
                        aria-pressed={active}
                        className={`flex min-h-[30px] cursor-pointer items-center justify-between rounded-md border px-2 py-1 text-[11px] font-bold transition-colors ${active
                            ? key === "overdue"
                              ? "border-bim-danger bg-bim-dangerSoft text-bim-danger"
                              : "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-line bg-bim-surface text-bim-ink2 hover:border-bim-lineStrong hover:bg-bim-surfaceAlt"
                          }`}
                      >
                        <span className="inline-flex min-w-0 items-center gap-1">{Icon && <Icon size={14} strokeWidth={1.85} className="shrink-0" aria-hidden />}<span className="truncate">{label}</span></span>
                        <span
                          className={`ml-1 shrink-0 rounded px-1 font-mono text-[9.5px] font-bold ${active ? "bg-bim-surface text-current" : "bg-bim-neutralSoft text-bim-ink2"
                            }`}
                        >
                          {cnt}
                        </span>
                      </button>
                    </RichTooltip>
                  );
                })}
              </div>
            </div>

            {/* Group 2: Status (Compact 1-Row Segmented + Multi-Select Popover) */}
            <CompactStatusFilter
              lang={lang}
              value={statusFilters}
              counts={statusCounts}
              onChange={setStatusFilters}
            />

            {/* Group 3: Filter & Sort */}
            <div className="mt-2 border-t border-bim-line pt-1.5">
              <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                {isTH ? "ตัวกรอง & เรียงลำดับ" : "Filter & Sort"}
              </div>
              <div className="grid grid-cols-2 gap-1.5">
                <OutlinedSelect
                  lang={lang}
                  className="col-span-2"
                  label={isTH ? "ชั้น / ระดับ (Level)" : "Level / Floor"}
                  ariaLabel={isTH ? "เลือกชั้น" : "Select Level"}
                  value={floorId}
                  onChange={setFloorId}
                  active={floorId !== "__all__"}
                  clearable
                  onClear={() => setFloorId("__all__")}
                  options={floorFilterOptions}
                />
                <OutlinedSelect
                  lang={lang}
                  label={isTH ? "ผู้รับผิดชอบ" : "Assignee"}
                  ariaLabel="Filter by Assignee"
                  value={assigneeFilter}
                  onChange={setAssigneeFilter}
                  active={assigneeFilter !== "ALL"}
                  clearable
                  onClear={() => setAssigneeFilter("ALL")}
                  options={[
                    { value: "ALL", label: isTH ? "ทั้งหมด" : "All" },
                    ...assigneeOptions.map((a) => ({ value: a, label: a })),
                  ]}
                />
                <OutlinedSelect
                  lang={lang}
                  label={isTH ? "ความสำคัญ" : "Priority"}
                  ariaLabel="Filter by Priority"
                  value={priorityFilter}
                  onChange={(v) => setPriorityFilter(v as "ALL" | IssuePriority)}
                  active={priorityFilter !== "ALL"}
                  clearable
                  onClear={() => setPriorityFilter("ALL")}
                  options={[
                    { value: "ALL", label: isTH ? "ทั้งหมด" : "All" },
                    ...(["Critical", "High", "Normal", "Low"] as const).map((pr) => ({
                      value: pr,
                      label: pr,
                    })),
                  ]}
                />
                <div className="flex items-end gap-1">
                  <div className="min-w-0 flex-1">
                    <OutlinedSelect
                      lang={lang}
                      label={isTH ? "เรียงตาม (Sort)" : "Sort"}
                      ariaLabel={isTH ? "เลือกฟิลด์สำหรับเรียงลำดับ" : "Sort issues by"}
                      value={issueSort.mode}
                      onChange={(v) => setIssueSort((prev) => changeIssueSortMode(prev, v as IssueSortMode))}
                      options={ISSUE_SORT_MODES.map((mode) => ({
                        value: mode,
                        label: issueSortModeLabel(mode, isTH),
                      }))}
                    />
                  </div>
                  <RichTooltip
                    side="top"
                    align="right"
                    title={`${isTH ? "สลับทิศทางการเรียง" : "Sort direction"} · ${issueSortDirLabel(issueSort.dir, true)} / ${issueSortDirLabel(issueSort.dir, false)}`}
                    description={isTH ? "ใช้กับช่อง «เรียงตาม» ด้านซ้าย: Issue No. / อัปเดตล่าสุด / กำหนดส่ง / ความสำคัญ" : "ทิศทางการเรียง — applies to the «Sort» field on the left"}
                    hint={isTH ? "กดอีกครั้งเพื่อสลับ น้อย→มาก / มาก→น้อย" : "Click again to flip Low→High / High→Low"}
                  >
                    <button
                      type="button"
                      onClick={() => setIssueSort((prev) => toggleIssueSort(prev))}
                      aria-label={`${isTH ? "ทิศทางการเรียง" : "Sort direction"}: ${issueSortDirLabel(issueSort.dir, isTH)}`}
                      className="inline-flex h-[34px] w-[30px] cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-ink3 hover:bg-bim-surfaceAlt hover:text-bim-brand focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    >
                      {issueSort.dir === "asc" ? (
                        <ArrowUp className="h-3.5 w-3.5" strokeWidth={2.2} />
                      ) : (
                        <ArrowDown className="h-3.5 w-3.5" strokeWidth={2.2} />
                      )}
                    </button>
                  </RichTooltip>
                </div>
                <OutlinedSelect
                  lang={lang}
                  label={isTH ? "สาเหตุ" : "Root Cause"}
                  ariaLabel="Filter by Root Cause"
                  value={rootCauseFilter}
                  onChange={setRootCauseFilter}
                  active={rootCauseFilter !== "ALL"}
                  clearable
                  onClear={() => setRootCauseFilter("ALL")}
                  options={[
                    { value: "ALL", label: isTH ? "ทั้งหมด" : "All" },
                    ...rootCauseOptions.map((rc) => ({ value: rc, label: rc })),
                  ]}
                />
              </div>
            </div>
          </div>

          <div className="flex-1 divide-y divide-bim-line overflow-y-auto">
            {issueListLoading ? (
              <div role="status" className="space-y-2 p-3">
                <p className="text-xs text-bim-ink3">{isTH ? "กำลังโหลดประเด็น…" : "Loading issues…"}</p>
                {Array.from({ length: Math.min(5, Math.max(1, activeBuilding.issueSummary?.totalIssues ?? 3)) }, (_, index) => (
                  <div key={index} aria-hidden="true" className="space-y-2 rounded-md border border-bim-line p-3 motion-safe:animate-pulse">
                    <div className="h-2 w-16 rounded bg-bim-neutralSoft" />
                    <div className="h-3 w-3/4 rounded bg-bim-neutralSoft" />
                  </div>
                ))}
              </div>
            ) : issueLoadState === "error" && issues.length === 0 ? (
              <p role="status" className="p-4 text-xs text-bim-ink3">
                {isTH ? "โหลดประเด็นไม่สำเร็จ ระบบจะลองอีกครั้ง" : "Could not load issues. Retrying automatically."}
              </p>
            ) : visibleIssues.length === 0 ? (
              <div className="p-4 text-center text-xs text-bim-ink3">
                {isTH ? "ยังไม่มีประเด็น Clash ในอาคารนี้" : "No issues in this building"}
              </div>
            ) : (
              visibleIssues.map((iss) => {
                const isSel = iss.id === selectedIssue?.id;
                const isMenuTarget = cardContextMenu?.issueId === iss.id;
                const pRole = resolveIssueParticipantRole(iss, userIdentityTokens);
                const overdue = isIssueOverdue(iss);
                return (
                  <RichTooltip layout="contents" key={iss.id} title={`${iss.displayId || iss.id.slice(0, 8)} · ${iss.title}`}
                    description={isTH ? "เลือกประเด็นนี้และแสดงรายละเอียด" : "Select this issue and show its details."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => handleSelectIssueAndOpen(iss.id)}
                      onContextMenu={(e) => {
                        e.preventDefault();
                        setSelectedIssueId(iss.id);
                        setCardContextMenu({
                          issueId: iss.id,
                          x: e.clientX,
                          y: e.clientY,
                        });
                      }}
                      className={`flex w-full cursor-pointer flex-col gap-1 px-2.5 py-2 text-left transition-colors ${isSel
                          ? "bg-bim-brandSoft/55 ring-1 ring-inset ring-bim-brand/40"
                          : isMenuTarget
                            ? "bg-bim-surfaceAlt ring-1 ring-inset ring-bim-brand/30"
                            : "hover:bg-bim-surfaceAlt"
                        }`}
                    >
                      <div className="flex items-center justify-between gap-1.5">
                        <div className="flex items-center gap-1">
                          <span className="font-mono text-[11px] font-bold tabular-nums text-bim-brandDark">
                            {iss.displayId || iss.id.slice(0, 8)}
                          </span>
                          {pRole === "Assignee" && (
                            <span className="rounded bg-bim-brandSoft px-1 text-[8.5px] font-bold text-bim-brandDark">
                              <Target size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                            </span>
                          )}
                          {pRole === "Watcher" && (
                            <span className="rounded bg-bim-infoSoft px-1 text-[8.5px] font-bold text-bim-info">
                              <Eye size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                            </span>
                          )}
                          {overdue && (
                            <span className="rounded bg-bim-dangerSoft px-1 text-[8.5px] font-bold text-bim-danger">
                              <Clock size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                            </span>
                          )}
                        </div>
                        <span
                          className={`rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${getStatusBadgeClass(iss.status)}`}
                        >
                          {iss.status}
                        </span>
                      </div>
                      <div className="line-clamp-2 text-xs font-semibold text-bim-ink">{iss.title}</div>
                      <div className="flex items-center justify-between gap-1 text-[10px] text-bim-ink3">
                        <span className="truncate">{iss.assignee || "Unassigned"}</span>
                        <span className="shrink-0">
                          {iss.images.length > 0 && <><Camera size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> <span className="tabular-nums">{iss.images.length}</span></>}
                          {iss.level ? ` · ${iss.level}` : ""}
                        </span>
                      </div>
                    </button>
                  </RichTooltip>
                );
              })
            )}
          </div>
        </aside>

        {/* LEFT RAIL: collapsed issue list (36px) — restores the list on click */}
        {!reviewing && !leftSidebarOpen && (
          <aside className="flex items-center justify-between rounded-lg border border-bim-line bg-bim-surface px-2.5 py-1.5 lg:h-full lg:flex-col lg:justify-start lg:gap-2 lg:px-1 lg:py-2.5">
            <RichTooltip layout="contents"
              title={isTH ? "เปิดแถบรายการประเด็น" : "Expand issues sidebar"}
              description={isTH ? "แสดงรายการประเด็นและตัวกรองทั้งหมดอีกครั้ง" : "Bring back the full issue list and its filters."}
              hint={isTH ? "กดอีกครั้งที่ไอคอนซ่อนเพื่อย่อ" : "Use the collapse icon in the list header to hide it again."}>
              <button
                type="button"
                onClick={() => setLeftSidebarOpen(true)}
                aria-label={isTH ? "เปิดแถบรายการประเด็น" : "Expand issues sidebar"}
                className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <PanelLeftOpen size={15} strokeWidth={2} />
              </button>
            </RichTooltip>
            <span className="text-[11px] font-bold text-bim-ink2 lg:hidden">
              {isTH ? "รายการประเด็น" : "Issues"} ({visibleIssues.length})
            </span>
            <span className="hidden rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[10px] font-bold tabular-nums text-bim-brandDark lg:inline-flex">
              {visibleIssues.length}
            </span>
          </aside>
        )}

        {/* CENTER PANEL: 3D TRACK A */}
        <div className={reviewing&&!testId?"hidden":"flex min-h-0 min-w-0 flex-col lg:h-full"}>
        <TrackAViewport
          clashApiRef={api} activeClashHighlight={reviewing?highlight:null}
          draftPinPoint={draftPinPoint}
          onPinDraft={canCreate?issue=>setDraft({issue}):undefined}
          onClashToggle={canCreate?()=>{if(reviewing)exitClash();else setClashOpen(true);}:undefined} clashOpen={reviewing}
          isActive={isActive && !(reviewing&&!testId)}
          key={activeBuilding.id}
          lang={lang}
          isReadOnly={effectiveReadOnly}
          canManageModels={!effectiveReadOnly && effectiveCanManageBuildings}
          canCaptureAfter={canAttachOrReplyOnWeb({
            issue: selectedIssue,
            isReadOnly: effectiveReadOnly,
            isAdmin: isProjectAdmin,
            userTokens: userIdentityTokens,
          })}
          issues={visibleIssues}
          selectedIssue={selectedIssue}
          selectedRoom={null}
          activeRoomCutId={null}
          originOffset={originOffset}
          federatedModels={federatedModels}
          ifcGridAxes={activeBuilding.ifcGridAxes ?? []}
          ifcStoreys={activeBuilding.ifcStoreys ?? []}
          onChangeOriginOffset={(next) => {
            updateBuilding(activeProject.id, activeBuilding.id, (b) => ({ ...b, originOffset: next }));
            void persistBuildingToCloud(activeProject.id, activeBuilding.id, { originOffset: next });
          }}
          onRegisterModel={handleRegisterModel}
          onRemoveModel={
            !effectiveReadOnly && effectiveCanManageBuildings ? handleRemoveModel : undefined
          }
          onToggleModelVisible={(id) =>
            updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
              ...b,
              federatedModels: b.federatedModels.map((m) =>
                m.id === id ? { ...m, visible: !m.visible } : m
              ),
            }))
          }
          onIfcMetadataExtracted={handleIfcMetadataExtracted}
          focusElementRequest={focusElementRequest}
          viewportCommand={viewportCommand}
          onPublishModelToCloud={
            !effectiveReadOnly && effectiveCanManageBuildings
              ? handlePublishModelToCloudR2
              : undefined
          }
          onSelectIssue={handleSelectIssueAndOpen}
          onCaptureAfter={(dataUrl) => {
            if (selectedIssue) handleAttachAfter(selectedIssue.id, dataUrl);
          }}
        />

        </div>
        {draft && canCreate && isActive && (
          <CreateIssueModal
            key={draft.issue.id}
            lang={lang}
            draft={draft.issue}
            penetration={draft.penetration}
            alternateSnapshot={draft.alternateSnapshot}
            memberOptions={memberPickerOptions}
            rootCauseOptions={rootCauseOptions}
            onCancel={()=>setDraft(null)}
            onSave={issue=>saveIssues([issue],draft.confirmedDeletion)}
          />
        )}
        {/* RIGHT DRAWER: ISSUE DETAIL ONLY */}
        <aside style={reviewing?{display:"none"}:undefined} className={(effectiveRightOpen?"flex":"hidden")+" min-h-0 max-h-[75dvh] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full lg:max-h-none"}>
          <div className="flex shrink-0 items-center justify-between gap-1 border-b border-bim-line bg-bim-surfaceAlt px-3 py-2.5">
            <span className="min-w-0 truncate text-xs font-bold text-bim-brandDark">
              <MapPin size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "รายละเอียด Issue" : "Issue Detail"} ({selectedIssue?.displayId || "—"})
            </span>
            <div className="flex shrink-0 items-center gap-1">
              {selectedIssue && (
                <span
                  className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${getStatusBadgeClass(selectedIssue.status)}`}
                >
                  {selectedIssue.status}
                </span>
              )}
              <RichTooltip layout="contents"
                title={rightSidebarLocked
                  ? (isTH ? "ปลดล็อกแถบรายละเอียด" : "Unlock detail sidebar")
                  : (isTH ? "ล็อกแถบรายละเอียด" : "Lock detail sidebar")}
                description={rightSidebarLocked
                  ? (isTH ? "แถบด้านขวาถูกตรึงไว้ ให้ปลดล็อกก่อนจึงจะปิดได้" : "The right panel is docked open — unlock it before closing.")
                  : (isTH ? "ตรึงแถบด้านขวาให้แสดงค้างไว้ตลอด" : "Keep the right detail panel docked open.")}
                hint={isTH ? "คลิกอีกครั้งเพื่อปลดล็อกและปิดได้" : "Click again to unlock and allow closing."}>
                <button
                  type="button"
                  onClick={() =>
                    setRightSidebarLocked((prev) => {
                      const next = !prev;
                      if (next) setRightSidebarOpen(true);
                      return next;
                    })
                  }
                  aria-pressed={rightSidebarLocked}
                  aria-label={rightSidebarLocked
                    ? (isTH ? "ปลดล็อกแถบรายละเอียด" : "Unlock detail sidebar")
                    : (isTH ? "ล็อกแถบรายละเอียด" : "Lock detail sidebar")}
                  className={rightSidebarLocked
                    ? "inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-brand bg-bim-brandSoft text-bim-brandDark transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    : "inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"}
                >
                  {rightSidebarLocked ? <Lock size={14} strokeWidth={2} /> : <Unlock size={14} strokeWidth={2} />}
                </button>
              </RichTooltip>
              <RichTooltip layout="contents"
                title={rightSidebarLocked
                  ? (isTH ? "ปลดล็อกก่อนเพื่อปิดแถบ" : "Unlock first to close panel")
                  : (isTH ? "ปิดแถบรายละเอียด" : "Close detail sidebar")}
                description={rightSidebarLocked
                  ? (isTH ? "แถบนี้ถูกล็อกไว้ให้แสดงตลอดเวลา" : "This panel is locked open, so it cannot be closed.")
                  : (isTH ? "ย่อแถบรายละเอียดเป็นแถบเล็กเพื่อขยายพื้นที่โมเดล 3D" : "Collapse the detail panel into a slim rail to widen the 3D viewport.")}
                hint={rightSidebarLocked
                  ? (isTH ? "กดปุ่มล็อก/ปลดล็อกก่อน" : "Use the lock toggle first.")
                  : (isTH ? "คลิกประเด็นใดก็ได้เพื่อเปิดกลับ" : "Click any issue to open it again.")}>
                <button
                  type="button"
                  disabled={rightSidebarLocked}
                  onClick={() => { if (!rightSidebarLocked) setRightSidebarOpen(false); }}
                  aria-label={isTH ? "ปิดแถบรายละเอียด" : "Close detail sidebar"}
                  className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-danger/40 hover:bg-bim-dangerSoft hover:text-bim-danger disabled:cursor-not-allowed disabled:opacity-40 transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <X size={14} strokeWidth={2} />
                </button>
              </RichTooltip>
            </div>
          </div>

          <div className="min-h-0 flex-1 space-y-3 overflow-y-auto p-3">
            {issueListLoading ? (
              <div aria-hidden="true" className="space-y-3 motion-safe:animate-pulse">
                <div className="h-4 w-2/3 rounded bg-bim-neutralSoft" />
                <div className="h-3 w-1/3 rounded bg-bim-neutralSoft" />
                <div className="h-52 rounded-md border border-bim-line bg-bim-surfaceAlt" />
              </div>
            ) : selectedIssue ? (
              <>
                <div>
                  <div className="mb-1 flex flex-wrap items-center justify-between gap-1.5">
                    <div className="flex items-center gap-1.5">
                      <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 font-mono text-[10px] font-bold tabular-nums text-bim-brandDark">
                        {selectedIssue.displayId}
                      </span>
                      {selectedIssue.level && (
                        <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                          <Layers size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {selectedIssue.level}
                        </span>
                      )}
                    </div>
                    <span className="rounded-full bg-bim-surfaceAlt px-2 py-0.5 text-[10px] font-semibold text-bim-ink2">
                      {selectedIssue.priority}
                    </span>
                  </div>
                  <div className="text-sm font-bold text-bim-ink">{selectedIssue.title}</div>
                  {selectedIssue.description && (
                    <div className="mt-1 rounded bg-bim-surfaceAlt px-2 py-1.5 text-[11px] text-bim-ink2">
                      {selectedIssue.description}
                    </div>
                  )}
                  <div className="mt-1.5 grid grid-cols-2 gap-x-2 gap-y-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1.5 text-[10.5px] text-bim-ink2">
                    <div className="truncate">
                      <b>Assignee:</b> {selectedIssue.assignee || "Unassigned"}
                    </div>
                    <div className="truncate">
                      <b>Watchers:</b> {selectedIssue.watchers.join(", ") || "—"}
                    </div>
                    <div className="truncate">
                      <b>Location:</b> {selectedIssue.location || "—"}
                    </div>
                    <div className="truncate">
                      <b>Root Cause:</b> {selectedIssue.rootCause || "—"}
                    </div>
                    <div className="truncate">
                      <b>Created By:</b> {selectedIssue.createdBy || "—"}
                    </div>
                    <div className="truncate">
                      <b>Updated:</b> {selectedIssue.updatedBy || "—"}
                      {selectedIssue.dueDate && (
                        <span className={isIssueOverdue(selectedIssue) ? " font-bold text-bim-danger" : ""}>
                          {" "}· Due {selectedIssue.dueDate.slice(0, 10)}
                          {isIssueOverdue(selectedIssue) && <Clock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}
                        </span>
                      )}
                    </div>
                  </div>

                  {(() => {
                    const pRole = resolveIssueParticipantRole(selectedIssue, userIdentityTokens);
                    const RoleIcon = pRole === "Assignee" ? Target : isProjectAdmin ? ShieldCheck : pRole === "Watcher" ? Eye : Lock;
                    const canChangeStatus = canChangeIssueStatusOnWeb({
                      issue: selectedIssue,
                      isReadOnly: effectiveReadOnly,
                      isAdmin: isProjectAdmin,
                      userTokens: userIdentityTokens,
                    });
                    return (
                      <>
                        <div className="mt-2 rounded-md border border-bim-line bg-bim-surfaceAlt p-2">
                          <div className="mb-1 flex items-center justify-between gap-1">
                            <span className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
                              {isTH ? "เปลี่ยนสถานะ Issue (Modeler / Admin)" : "Change Issue Status"}
                            </span>
                            <span
                              className={`rounded-full px-1.5 py-0.5 text-[9px] font-bold ${pRole === "Assignee"
                                  ? "bg-bim-brandSoft text-bim-brandDark"
                                  : isProjectAdmin
                                    ? "bg-bim-goldSoft text-bim-gold"
                                    : pRole === "Watcher"
                                      ? "bg-bim-infoSoft text-bim-info"
                                      : "bg-bim-neutralSoft text-bim-ink3"
                                }`}
                            >
                              <RoleIcon size={12} strokeWidth={1.85} className="mr-1 inline-block align-[-0.125em]" aria-hidden />
                              {pRole === "Assignee"
                                ? isTH
                                  ? "ผู้รับผิดชอบ (Assignee)"
                                  : "Assignee"
                                : isProjectAdmin
                                  ? "Admin / Coord"
                                  : pRole === "Watcher"
                                    ? isTH
                                      ? "ผู้ติดตาม (ดู/ตอบกลับ)"
                                      : "Watcher"
                                    : isTH
                                      ? "อ่านอย่างเดียว"
                                      : "View Only"}
                            </span>
                          </div>
                          <div className="grid grid-cols-5 gap-1">
                            {ALL_ISSUE_STATUSES.map((st) => {
                              const isCur = selectedIssue.status === st;
                              const stTheme = ISSUE_STATUS_THEME[st];
                              return (
                                <RichTooltip layout="contents" key={st} title={st}
                                  description={isTH ? "เปลี่ยนประเด็นที่เลือกเป็นสถานะนี้" : "Set the selected issue to this status."}
                                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                                  <button
                                    type="button"
                                    disabled={!canChangeStatus}
                                    onClick={() => handleChangeIssueStatus(selectedIssue.id, st)}
                                    className={`h-9 rounded-md border px-1 text-[10.5px] font-bold transition-colors ${isCur
                                        ? stTheme.actionActiveClass
                                        : canChangeStatus
                                          ? `cursor-pointer border-bim-lineStrong bg-bim-surface text-bim-ink2 ${stTheme.actionHoverClass}`
                                          : "cursor-not-allowed border-bim-line bg-bim-surfaceAlt text-bim-ink3 opacity-55"
                                      }`}
                                  >
                                    {st}
                                  </button>
                                </RichTooltip>
                              );
                            })}
                          </div>
                          {!canChangeStatus && (
                            <div className="mt-1 text-[9.5px] text-bim-ink3">
                              {effectiveReadOnly && <Lock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}
                              {effectiveReadOnly
                                ? isTH
                                  ? "ลิงก์/สิทธิ์นี้อยู่ในโหมดอ่านอย่างเดียว"
                                  : "Read-only view — status locked"
                                : isTH
                                  ? "เฉพาะผู้รับผิดชอบ (Assignee) หรือ BIM Coordinator/Admin เท่านั้นที่เปลี่ยนสถานะได้"
                                  : "Only the assigned Modeler or Admin/Coordinator can change status"}
                            </div>
                          )}
                        </div>

                        <ElementRefsCard
                          lang={lang}
                          issueKey={selectedIssue.id}
                          elementRefs={selectedIssue.elementRefs}
                          onFocusElement={(elementId, modelName) =>
                            setFocusElementRequest((prev) => ({
                              elementId,
                              modelName,
                              seq: (prev?.seq ?? 0) + 1,
                            }))
                          }
                        />

                        <div className="mt-3 space-y-3">
                          <AttachmentsCard lang={lang} attachments={selectedIssue.attachments} />

                          <BeforeAfterWipe
                            key={`wipe-${selectedIssue.id}`}
                            issueTitle={selectedIssue.title}
                            images={selectedIssue.images}
                            canClose={canChangeStatus && selectedIssue.status !== "Closed"}
                            canAttachAfter={canAttachReply}
                            isDemo={!isImported}
                            onAttachAfter={(url) => canAttachReply && handleAttachAfter(selectedIssue.id, url)}
                            onSetImageRole={(imgId, role) => canAttachReply && handleSetImageRole(selectedIssue.id, imgId, role)}
                            onDeleteImage={(imgId) => canAttachReply && handleDeleteImage(selectedIssue.id, imgId)}
                            onApproveClose={() => canChangeStatus && handleApproveClose(selectedIssue.id)}
                            lang={lang}
                          />

                          <ActivityTimeline
                            key={`timeline-${selectedIssue.id}`}
                            entries={selectedIssue.timeline}
                            lang={lang}
                            teamMembers={mentionDirectory.members}
                            mentionAliasNames={mentionDirectory.aliasNames}
                          />
                        </div>
                      </>
                    );
                  })()}
                </div>
              </>
            ) : (
              <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-6 text-center text-xs text-bim-ink2">
                <div className="mb-1 text-lg"><MapPin size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /></div>
                <div className="font-bold text-bim-ink">
                  {isTH ? "ยังไม่ได้เลือก Issue" : "No Issue Selected"}
                </div>
                <p className="mt-1 text-[11px] text-bim-ink3">
                  {isTH
                    ? "เลือกประเด็นจากรายการด้านซ้าย หรือคลิกหมุดในโมเดล 3D เพื่อดูรายละเอียด ภาพ Before/After และประวัติการทำงาน"
                    : "Select an issue from the list or click a 3D pushpin to inspect details, Before/After photos, and activity timeline."}
                </p>
              </div>
            )}
          </div>
          {!issueListLoading && selectedIssue && (
            <IssueCommentComposer
              key={selectedIssue.id}
              lang={lang}
              canComment={canAttachReply}
              teamMembers={mentionDirectory.members}
              onPostComment={(text) => canAttachReply && handlePostComment(selectedIssue.id, text)}
            />
          )}
        </aside>

        {/* RIGHT RAIL: collapsed issue detail (36px) — reopens the panel on click */}
        {!reviewing && !effectiveRightOpen && (
          <aside className="flex items-center justify-between rounded-lg border border-bim-line bg-bim-surface px-2.5 py-1.5 lg:h-full lg:flex-col lg:justify-start lg:gap-2 lg:px-1 lg:py-2.5">
            <RichTooltip layout="contents"
              title={isTH ? "เปิดแถบรายละเอียด Issue" : "Open Issue Detail sidebar"}
              description={isTH ? "แสดงรายละเอียดของประเด็นที่เลือกอยู่" : "Show the details of the currently selected issue."}
              hint={isTH ? "คลิกประเด็นใดก็ได้เพื่อเปิดอัตโนมัติ" : "Clicking any issue opens it automatically."}>
              <button
                type="button"
                onClick={() => setRightSidebarOpen(true)}
                aria-label={isTH ? "เปิดแถบรายละเอียด Issue" : "Open Issue Detail sidebar"}
                className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <PanelRightOpen size={15} strokeWidth={2} />
              </button>
            </RichTooltip>
            <span className="text-[11px] font-bold text-bim-ink2 lg:hidden">
              {isTH ? "รายละเอียด Issue" : "Issue Detail"}
            </span>
          </aside>
        )}
      </div>
      {cardContextMenu &&
        activeProject &&
        activeBuilding &&
        (() => {
          const ctxIssue = activeBuilding.issues.find((i) => i.id === cardContextMenu.issueId);
          if (!ctxIssue) return null;
          const pRole = resolveIssueParticipantRole(ctxIssue, userIdentityTokens);
          const canChangeStatus = canChangeIssueStatusOnWeb({
            issue: ctxIssue,
            isReadOnly: effectiveReadOnly,
            isAdmin: isProjectAdmin,
            userTokens: userIdentityTokens,
          });
          const canAttachReply = canAttachOrReplyOnWeb({
            issue: ctxIssue,
            isReadOnly: effectiveReadOnly,
            isAdmin: isProjectAdmin,
            userTokens: userIdentityTokens,
          });
          const roleLabel =
            effectiveReadOnly
              ? isTH
                ? "ดูอย่างเดียว"
                : "Read Only"
              : pRole === "Watcher"
                ? isTH
                  ? "ผู้ติดตาม"
                  : "Watcher"
                : isTH
                  ? "ดูอย่างเดียว"
                  : "View Only";

          return (
            <IssueCardContextMenu
              issue={ctxIssue}
              x={cardContextMenu.x}
              y={cardContextMenu.y}
              lang={lang}
              canChangeStatus={canChangeStatus}
              canAttachReply={canAttachReply}
              isReadOnly={effectiveReadOnly}
              roleLabel={roleLabel}
              onClose={() => setCardContextMenu(null)}
              onFocus3D={() => {
                dispatchViewportCommand(ctxIssue.id, "focus");
              }}
              onNavisCamera={() => {
                dispatchViewportCommand(ctxIssue.id, "navisCam");
              }}
              onIsolateDim={() => {
                dispatchViewportCommand(ctxIssue.id, "isolateDim");
              }}
              onSectionBox3m={() => {
                dispatchViewportCommand(ctxIssue.id, "section3m");
              }}
              onChangeStatus={(nextStatus) => {
                handleChangeIssueStatus(ctxIssue.id, nextStatus);
                showActionToast(
                  isTH
                    ? `เปลี่ยนสถานะ ${ctxIssue.displayId} → ${nextStatus}`
                    : `Updated ${ctxIssue.displayId} → ${nextStatus}`
                );
              }}
              onCopyRevitIds={(formattedIds) => {
                void copyToClipboard(
                  formattedIds,
                  isTH ? `คัดลอก Revit IDs แล้ว (${formattedIds})` : `Copied Revit IDs (${formattedIds})`
                );
              }}
              onCopyIdTitle={() => {
                const text = `${ctxIssue.displayId || ctxIssue.id.slice(0, 8)} · ${ctxIssue.title}`;
                void copyToClipboard(
                  text,
                  isTH ? `คัดลอก ${ctxIssue.displayId || "รหัส + หัวข้อ"} แล้ว` : `Copied ${ctxIssue.displayId || "ID + Title"}`
                );
              }}
              onCopyIssueLink={() => {
                const origin = typeof window !== "undefined" ? window.location.origin : "";
                const pathname = typeof window !== "undefined" ? window.location.pathname : "/";
                const url = buildIssueDeepLinkUrl(origin, pathname, {
                  ...linkContext,
                  projectId: activeProject.id,
                  buildingId: activeBuilding.id,
                  issueKey: ctxIssue.displayId || ctxIssue.id,
                });
                void copyToClipboard(
                  url,
                  isTH ? `คัดลอกลิงก์ ${ctxIssue.displayId} แล้ว` : `Copied link for ${ctxIssue.displayId}`
                );
              }}
              onViewBeforeAfter={() => {
                const validImgs = ctxIssue.images.filter((img) => Boolean(issueMediaSource(img)));
                if (validImgs.length === 0) return;
                setQuickGallery({ issueId: ctxIssue.id, index: 0 });
              }}
              onCaptureAfter={() => {
                dispatchViewportCommand(ctxIssue.id, "captureAfter");
                showActionToast(
                  isTH ? `บันทึกภาพ After ให้ ${ctxIssue.displayId} แล้ว` : `Captured 3D After for ${ctxIssue.displayId}`
                );
              }}
            />
          );
        })()}

      {quickGallery &&
        activeBuilding &&
        (() => {
          const galIssue = activeBuilding.issues.find((i) => i.id === quickGallery.issueId);
          const imgs = galIssue?.images.filter((img) => Boolean(issueMediaSource(img))) ?? [];
          if (!galIssue || imgs.length === 0) return null;
          const safeIdx = ((quickGallery.index % imgs.length) + imgs.length) % imgs.length;
          const curImg = imgs[safeIdx];
          return (
            <div
              role="dialog"
              aria-modal="true"
              aria-label={isTH ? "ดูภาพประกอบ Issue" : "Issue Snapshot Gallery"}
              onClick={() => setQuickGallery(null)}
              onKeyDown={(e) => {
                if (e.key === "Escape") setQuickGallery(null);
              }}
              className="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/75 p-4 backdrop-blur-sm"
            >
              <div
                onClick={(e) => e.stopPropagation()}
                className="relative flex max-h-[88vh] w-full max-w-4xl flex-col overflow-hidden rounded-xl border border-bim-line bg-white shadow-2xl"
              >
                <div className="flex items-center justify-between gap-3 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                  <div className="flex min-w-0 items-center gap-2">
                    <span className="font-mono text-xs font-bold tabular-nums text-bim-brandDark">
                      {galIssue.displayId}
                    </span>
                    <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                      {curImg.imageRole}
                    </span>
                    <span className="truncate text-xs font-semibold text-bim-ink">
                      {galIssue.title}
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    <span className="font-mono text-[11px] font-semibold tabular-nums text-bim-ink3">
                      {safeIdx + 1} / {imgs.length}
                    </span>
                    <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                      description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setQuickGallery(null)}
                        className="cursor-pointer rounded-lg p-1 text-bim-ink2 transition-colors hover:bg-bim-line/60 hover:text-bim-ink"
                        aria-label={isTH ? "ปิด" : "Close"}
                      >
                        <X className="h-4 w-4" strokeWidth={2} />
                      </button>
                    </RichTooltip>
                  </div>
                </div>

                <div className="relative flex flex-1 items-center justify-center bg-slate-900/95 p-4">
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img
                    src={issueMediaSource(curImg)}
                    alt={curImg.caption || `${galIssue.displayId} ${curImg.imageRole}`}
                    className="max-h-[68vh] w-auto max-w-full rounded object-contain shadow-lg"
                  />
                  {imgs.length > 1 && (
                    <>
                      <RichTooltip layout="contents" title={isTH ? "ภาพก่อนหน้า" : "Previous image"}
                        description={isTH ? "แสดงภาพก่อนหน้า" : "Show the preceding snapshot."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          onClick={() =>
                            setQuickGallery({
                              issueId: galIssue.id,
                              index: (safeIdx - 1 + imgs.length) % imgs.length,
                            })
                          }
                          aria-label={isTH ? "ภาพก่อนหน้า" : "Previous image"}
                          className="absolute left-3 top-1/2 -translate-y-1/2 cursor-pointer rounded-full border border-white/20 bg-white/90 p-2 text-bim-ink shadow-md backdrop-blur-md transition-colors hover:bg-white"
                        >
                          <ChevronLeft className="h-4 w-4" strokeWidth={2} />
                        </button>
                      </RichTooltip>
                      <RichTooltip layout="contents" title={isTH ? "ภาพถัดไป" : "Next image"}
                        description={isTH ? "แสดงภาพถัดไป" : "Show the following snapshot."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          onClick={() =>
                            setQuickGallery({
                              issueId: galIssue.id,
                              index: (safeIdx + 1) % imgs.length,
                            })
                          }
                          aria-label={isTH ? "ภาพถัดไป" : "Next image"}
                          className="absolute right-3 top-1/2 -translate-y-1/2 cursor-pointer rounded-full border border-white/20 bg-white/90 p-2 text-bim-ink shadow-md backdrop-blur-md transition-colors hover:bg-white"
                        >
                          <ChevronRight className="h-4 w-4" strokeWidth={2} />
                        </button>
                      </RichTooltip>
                    </>
                  )}
                </div>

                {curImg.caption && (
                  <div className="border-t border-bim-line bg-bim-surfaceAlt px-4 py-2 text-xs text-bim-ink2">
                    {curImg.caption}
                  </div>
                )}
              </div>
            </div>
          );
        })()}
    </>
  );
}
