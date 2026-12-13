"use client";

import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { useSearchParams } from "next/navigation";
import { ClashDetectionWorkspace } from "@/components/ClashDetectionWorkspace";
import { CreateIssueModal, type ClashAutoAssignPrefill } from "@/components/CreateIssueModal";
import { assignDisplayIds, buildMemberPickerOptions, type ClashHighlight, type ClashViewportApi } from "@/lib/clash-workspace";
import { buildMentionDirectory } from "@/lib/mention-directory";
import type { ProjectMemberRecord } from "@/lib/auth-rbac";
import { clashGuard } from "@/lib/clash-dedup";
import type { BimIssueModel } from "@/lib/types";
import { issueMediaSource, pickIssueBeforeThumbnail } from "@/lib/issue-media-client";
import { IssueMediaImage } from "@/components/ui/IssueMediaImage";
import {
  ArrowDown, ArrowUp, Box, FileText, ImageOff, List, SlidersHorizontal,
  Check, ChevronDown, ChevronLeft,
  ChevronRight, ChevronUp, RotateCcw, X, Clock, Eye, EyeOff, Layers, MapPin, Pencil, Plus, Target, User, UserPlus, Users, AlertTriangle, Camera, Lock, ShieldCheck,
  PanelLeftClose, PanelLeftOpen, PanelRightOpen, Send, Trash2, Unlock
} from "lucide-react";
import { getPriorityTheme, getStatusBadgeClass, ISSUE_STATUS_THEME } from "@/lib/status-theme";
import { isLongPlainDescription, parseClashDescription } from "@/lib/issue-description";
import { toggleStatusFilter } from "@/lib/issue-status-filter";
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
  DEFAULT_MOBILE_WORKSPACE_TAB,
  DEFAULT_WORKSPACE_FILTERS_OPEN,
  DEFAULT_WORKSPACE_SIDEBAR_PREFS,
  loadWorkspaceFiltersOpen,
  loadWorkspaceSidebarPrefs,
  MOBILE_WORKSPACE_TABS,
  resolveEffectiveRightSidebarOpen,
  resolveWorkspaceGridColumns,
  resolveWorkspacePanelDisplay,
  saveWorkspaceFiltersOpen,
  saveWorkspaceSidebarPrefs,
  type MobileWorkspaceTab,
} from "@/lib/workspace-sidebar-layout";
import {
  ALL_ISSUE_STATUSES,
  buildIssueDeepLinkUrl, canAttachOrReplyOnWeb,
  canChangeIssueStatusOnWeb, canEditIssueParticipantsOnWeb, isIssueOverdue,
  normalizeWatcherList, resolveIssueParticipantRole, type IssueSortMode
} from "@/lib/issue-permissions";
import type {
  IssuePriority
} from "@/lib/types";
import { ActivityTimeline, IssueCommentComposer } from "@/components/ActivityTimeline";
import { AttachmentsCard } from "@/components/AttachmentsCard";
import { BeforeAfterWipe } from "@/components/BeforeAfterWipe";
import { EditIssueModal } from "@/components/EditIssueModal";
import { ElementRefsCard } from "@/components/ElementRefsCard";

import { portalAuthFetch } from "@/lib/auth-fetch";
import { usePortal } from "@/components/portal/PortalProvider";
import { useBuildingWorkspace } from "./BuildingWorkspaceProvider";
import TrackAViewport, { type ViewportCommandAction } from "@/components/TrackAViewport";

const DESKTOP_WORKSPACE_QUERY = "(min-width: 1024px)";

function WorkspaceSidebar({ side, open, isDesktop, display, rail, children }: {
  side: "left" | "right";
  open: boolean;
  isDesktop: boolean;
  display: string;
  rail: ReactNode;
  children: ReactNode;
}) {
  const desktopRail = side === "left" ? "lg:left-0" : "lg:right-0";
  const desktopPanel = side === "left" ? "lg:left-0 lg:w-[320px]" : "lg:right-0 lg:w-[410px]";
  const panelTranslation = open ? "lg:transform-none" : side === "left" ? "lg:-translate-x-full" : "lg:translate-x-full";
  return (
    <div className={`${display} relative min-h-0 min-w-0 flex-col overflow-hidden lg:h-full`}>
      <div inert={open}
        className={`hidden motion-safe:transition-[grid-template-rows,opacity] motion-safe:duration-200 motion-safe:ease-in-out lg:absolute lg:inset-y-0 lg:grid lg:w-9 lg:grid-rows-[1fr] ${desktopRail} ${open ? "opacity-0" : "opacity-100"}`}>
        <div className="min-h-0 overflow-hidden">{rail}</div>
      </div>
      <div inert={isDesktop && !open}
        className={`grid min-h-0 flex-1 grid-rows-[minmax(0,1fr)] lg:absolute lg:inset-y-0 lg:grid-rows-[1fr] ${desktopPanel}`}>
        <div className="min-h-0 overflow-hidden">
          <div className={`h-full motion-safe:transition-transform motion-safe:duration-200 motion-safe:ease-in-out ${panelTranslation}`}>
            {children}
          </div>
        </div>
      </div>
    </div>
  );
}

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
    loadedCloudDirectories,
    supabaseReady,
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
    publicationFilter,
    setPublicationFilter,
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
    activeIssueFilterCount,
    handleResetIssueFilters,
    visibleIssues,
    selectedIssue,
    issueLoadState,
    issueListLoading,
    dispatchViewportCommand,
    handleAttachAfter,
    handleChangeIssueStatus,
    lifecycleBusy,
    canDeleteIssue,
    canToggleIssuePublish,
    canEditIssueDetails,
    handleDeleteIssue,
    handleToggleIssuePublish,
    handleUpdateIssueParticipants,
    handleUpdateIssueDetails,
    handleApproveClose,
    handleSetImageRole,
    handleDeleteImage,
    handlePostComment,
    handleIfcMetadataExtracted,
    handleRegisterModel,
    handleRemoveModel,
    handlePublishModelToCloudR2,
  } = useBuildingWorkspace();
  const hasActiveIssueFilters = activeIssueFilterCount > 0;
  const deleteDialog = useRef<HTMLDialogElement>(null);
  const deleteDialogTitle = useId();
  const deleteDialogDescription = useId();
  const [issueToDelete, setIssueToDelete] = useState<BimIssueModel | null>(null);
  const [editingIssue, setEditingIssue] = useState<BimIssueModel | null>(null);
  const [editSaveError, setEditSaveError] = useState<string | null>(null);
  const liveEditingIssue = useMemo(
    () => (editingIssue ? issues.find((issue) => issue.id === editingIssue.id) : undefined),
    [editingIssue, issues],
  );
  const [descExpanded, setDescExpanded] = useState(false);
  useEffect(() => {
    setDescExpanded(false);
  }, [selectedIssue?.id]);
  useEffect(() => {
    if (!isActive) {
      deleteDialog.current?.close();
      setEditingIssue(null);
      setEditSaveError(null);
    }
  }, [isActive]);
  const draftLabel = isTH ? "ฉบับร่าง" : "Draft";
  const editIssueLabel = isTH ? "แก้ไขประเด็น" : "Edit issue";
  const deleteLabel = isTH ? "ลบประเด็น" : "Delete issue";
  const togglePublicationLabel = selectedIssue?.isPublished === false
    ? (isTH ? "เผยแพร่" : "Publish")
    : (isTH ? "เปลี่ยนเป็นฉบับร่าง" : "Set as draft");
  const issueActionClass = "inline-flex min-h-8 cursor-pointer items-center gap-1.5 rounded-md border px-2 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-50";
  const issueIconActionClass = "inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-50";
  const api=useRef<ClashViewportApi|null>(null);
  const [clashOpen,setClashOpen]=useState(false),[testId,setTestId]=useState("");
  const [highlight,setHighlight]=useState<ClashHighlight|null>(null);
  const [draft,setDraft]=useState<{issue:BimIssueModel;penetration?:number;confirmedDeletion?:string;alternateSnapshot?:{labelEn:string;labelTh:string;dataUrl:string};autoAssign?:ClashAutoAssignPrefill}|null>(null);
  const saving=useRef(false);
  const canCreate=!effectiveReadOnly && issueLoadState==="loaded";
  useEffect(()=>{if(!isActive || !canCreate){setDraft(null);setClashOpen(false);setHighlight(null);}},[isActive,canCreate]);
  const mentionProjectId = activeProject?.id;
  const cloudAuthoritative = supabaseReady && !authUser?.isDemo;
  const cloudDirectory = mentionProjectId ? loadedCloudDirectories?.[mentionProjectId] : undefined;
  const pickerMembers = useMemo<ProjectMemberRecord[]>(() => {
    if (!cloudDirectory || !mentionProjectId) return projectMembers;
    const records = new Map(projectMembers.filter((member) => member.projectId === mentionProjectId)
      .map((member) => [member.email.trim().toLowerCase(), member]));
    return cloudDirectory.members.map((member) => ({
      ...records.get(member.email),
      ...member,
      projectId: mentionProjectId,
      role: member.role === "TeamAdmin" || member.role === "Watcher" ? member.role : "Assignee",
      providerHint: records.get(member.email)?.providerHint ?? "",
      status: records.get(member.email)?.status ?? "Invited",
    }));
  }, [cloudDirectory, mentionProjectId, projectMembers]);
  const memberPickerOptions = useMemo(
    () =>
      buildMemberPickerOptions({
        projectId: activeProject?.id,
        projectMembers: pickerMembers,
        teamMembers,
        existingIssues: issues,
        cloudAuthoritative,
      }),
    [activeProject?.id, pickerMembers, teamMembers, issues, cloudAuthoritative],
  );
  const cloudPickerAliases = useMemo(() => {
    const aliases = new Map<string, string>();
    if (!cloudAuthoritative) return aliases;
    const optionsByEmail = new Map<string, string>();
    for (const option of memberPickerOptions) {
      aliases.set(option.value.toLowerCase(), option.value);
      if (option.email) {
        optionsByEmail.set(option.email.toLowerCase(), option.value);
        aliases.set(option.email.toLowerCase(), option.value);
      }
    }
    for (const member of teamMembers ?? []) {
      const value = optionsByEmail.get(member.email?.trim().toLowerCase() ?? "");
      const alias = member.displayName.trim().toLowerCase();
      if (value && alias && !aliases.has(alias)) aliases.set(alias, value);
    }
    return aliases;
  }, [cloudAuthoritative, memberPickerOptions, teamMembers]);
  const [loadedMentionProfiles, setLoadedMentionProfiles] = useState<ReadonlyMap<string, string>>();
  const shouldLoadMentionProfiles = !cloudAuthoritative && isActive && Boolean(selectedIssue) && !effectiveReadOnly;
  useEffect(() => {
    if (!mentionProjectId || !authAccessToken || !shouldLoadMentionProfiles) return;
    const controller = new AbortController();
    const query = new URLSearchParams({ includeProfiles: "1", projectId: mentionProjectId });
    void (async () => {
      try {
        const response = await portalAuthFetch(
          `/api/projects?${query}`,
          {
            cache: "no-store",
            headers: { Authorization: `Bearer ${authAccessToken}` },
            signal: controller.signal,
          },
          { mode: "background" }
        );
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
      projectMembers: pickerMembers,
      teamMembers,
      currentProfile: authUser,
      loadedProfiles: loadedMentionProfiles,
      cloudAuthoritative,
    }),
    [mentionProjectId, pickerMembers, teamMembers, authUser, loadedMentionProfiles, cloudAuthoritative],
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
  const [mobileTab, setMobileTab] = useState<MobileWorkspaceTab>(DEFAULT_MOBILE_WORKSPACE_TAB);
  const [filtersOpen, setFiltersOpen] = useState(DEFAULT_WORKSPACE_FILTERS_OPEN);
  const [isDesktop, setIsDesktop] = useState(() =>
    typeof window !== "undefined" && window.matchMedia(DESKTOP_WORKSPACE_QUERY).matches,
  );
  useEffect(() => {
    const media = window.matchMedia(DESKTOP_WORKSPACE_QUERY);
    const update = () => setIsDesktop(media.matches);
    update();
    media.addEventListener("change", update);
    return () => media.removeEventListener("change", update);
  }, []);
  const sidebarId = useId();
  const issueListId = `${sidebarId}-issue-list`;
  const issueDetailId = `${sidebarId}-issue-detail`;
  const modelPanelId = `${sidebarId}-model`;
  const advancedFiltersId = `${sidebarId}-filters`;
  const leftExpandRef = useRef<HTMLButtonElement>(null);
  const leftCollapseRef = useRef<HTMLButtonElement>(null);
  const rightExpandRef = useRef<HTMLButtonElement>(null);
  const rightCollapseRef = useRef<HTMLButtonElement>(null);
  const prefsLoadedRef = useRef(false);
  const prevUrlIssueRef = useRef<string | null>(urlIssueParam);

  // Restore the persisted prefs once on mount; a locked panel must dock open.
  useEffect(() => {
    const saved = loadWorkspaceSidebarPrefs();
    setLeftSidebarOpen(saved.leftOpen);
    setRightSidebarLocked(saved.rightLocked);
    if (saved.rightLocked) setRightSidebarOpen(true);
    setFiltersOpen(loadWorkspaceFiltersOpen());
    prefsLoadedRef.current = true;
  }, []);

  // Persist only user-relevant prefs (the right *open* flag stays session state).
  useEffect(() => {
    if (!prefsLoadedRef.current) return;
    saveWorkspaceSidebarPrefs({ leftOpen: leftSidebarOpen, rightLocked: rightSidebarLocked });
  }, [leftSidebarOpen, rightSidebarLocked]);

  useEffect(() => {
    if (!prefsLoadedRef.current) return;
    saveWorkspaceFiltersOpen(filtersOpen);
  }, [filtersOpen]);

  // Deep links (`?issue=...` from the notification bell / report "Inspect in 3D")
  // must reveal the detail panel. `selectedIssue` starts unselected (`null`) until
  // explicitly chosen by the user or opened via deep link.
  useEffect(() => {
    if (urlIssueParam && urlIssueParam !== prevUrlIssueRef.current) setRightSidebarOpen(true);
    prevUrlIssueRef.current = urlIssueParam;
  }, [urlIssueParam]);

  // ── Assignee / Watchers editing state (session only, never leaks between issues) ──
  const [customAssigneeMode, setCustomAssigneeMode] = useState(false);
  const [customAssigneeInput, setCustomAssigneeInput] = useState("");
  const [watcherPickerOpen, setWatcherPickerOpen] = useState(false);
  const [watcherInput, setWatcherInput] = useState("");
  // Floating watcher popover anchor + close-on-outside-click / Escape. Both hooks
  // stay ABOVE the `if (!activeProject || !activeBuilding) return null;` guard.
  const watcherPickerRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    setCustomAssigneeMode(false);
    setCustomAssigneeInput("");
    setWatcherPickerOpen(false);
    setWatcherInput("");
  }, [selectedIssue?.id]);
  useEffect(() => {
    if (!watcherPickerOpen) return;
    const onDocMouseDown = (event: MouseEvent) => {
      const node = watcherPickerRef.current;
      if (node && !node.contains(event.target as Node)) setWatcherPickerOpen(false);
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") setWatcherPickerOpen(false);
    };
    document.addEventListener("mousedown", onDocMouseDown);
    window.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("mousedown", onDocMouseDown);
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [watcherPickerOpen]);

  const effectiveRightOpen = resolveEffectiveRightSidebarOpen(rightSidebarOpen, rightSidebarLocked);

  const toggleSidebar = (side: "left" | "right", open: boolean) => {
    if (side === "right" && !open && rightSidebarLocked) return;
    const nextFocus = side === "left"
      ? (open ? leftCollapseRef : leftExpandRef)
      : (open ? rightCollapseRef : rightExpandRef);
    if (side === "left") setLeftSidebarOpen(open);
    else setRightSidebarOpen(open);
    requestAnimationFrame(() => nextFocus.current?.focus({ preventScroll: true }));
  };

  const draftPinPoint =
    draft && draft.issue.pinMetersX != null && draft.issue.pinMetersY != null
      ? { x: draft.issue.pinMetersX, y: draft.issue.pinMetersY, z: draft.issue.pinMetersZ ?? 2.8 }
      : null;
  if (!activeProject || !activeBuilding) return null;
  const reviewing=clashOpen && canCreate;
  const hasClashTest = Boolean(testId);
  const panelDisplay = (panel: MobileWorkspaceTab) => resolveWorkspacePanelDisplay(panel, mobileTab, reviewing, hasClashTest);
  const mobileTabInfo = {
    list: { icon: List, label: isTH ? "ประเด็น" : "Issues", panelId: issueListId },
    "3d": { icon: Box, label: isTH ? "โมเดล 3D" : "3D Model", panelId: modelPanelId },
    detail: { icon: FileText, label: isTH ? "รายละเอียด" : "Detail", panelId: issueDetailId },
  };
  const openMobileTab = (tab: MobileWorkspaceTab) => {
    setMobileTab(tab);
    requestAnimationFrame(() => document.getElementById(`${sidebarId}-tab-${tab}`)?.focus({ preventScroll: true }));
  };
  const showIssueInViewport = (issueId: string, action: ViewportCommandAction) => {
    if (!isDesktop) openMobileTab("3d");
    dispatchViewportCommand(issueId, action);
  };
  const quickViews = [
    ["all", isTH ? "ทั้งหมด" : "All", quickViewCounts.all, null],
    ["my_issues", isTH ? "งานของฉัน" : "My Issues", quickViewCounts.myIssues, Target],
    ["watching", isTH ? "ติดตาม" : "Watching", quickViewCounts.watching, Eye],
    ["overdue", isTH ? "เลยกำหนด" : "Overdue", quickViewCounts.overdue, AlertTriangle],
  ] as const;
  const mobileQuickFilters = [
    quickViews[0], quickViews[1], ["open", "Open", statusCounts.Open], quickViews[2], quickViews[3],
  ] as const;
  const activeFilterChips: Array<{ key: string; label: string; dotClass?: string; onClear: () => void }> = [];
  if (quickView !== "all") {
    const qvLabel = quickViews.find(([k]) => k === quickView)?.[1] ?? quickView;
    activeFilterChips.push({
      key: `qv:${quickView}`,
      label: qvLabel,
      onClear: () => setQuickView("all"),
    });
  }
  for (const st of statusFilters) {
    activeFilterChips.push({
      key: `st:${st}`,
      label: st,
      dotClass: ISSUE_STATUS_THEME[st].dotClass,
      onClear: () => setStatusFilters(toggleStatusFilter(statusFilters, st)),
    });
  }
  if (floorId !== "__all__") {
    const floorLabel = floorFilterOptions.find((opt) => opt.value === floorId)?.label ?? floorId;
    activeFilterChips.push({
      key: "floor",
      label: floorLabel,
      onClear: () => setFloorId("__all__"),
    });
  }
  if (assigneeFilter !== "ALL") {
    activeFilterChips.push({
      key: "assignee",
      label: assigneeFilter,
      onClear: () => setAssigneeFilter("ALL"),
    });
  }
  if (priorityFilter !== "ALL") {
    activeFilterChips.push({
      key: "priority",
      label: priorityFilter,
      dotClass: getPriorityTheme(priorityFilter).dotClass,
      onClear: () => setPriorityFilter("ALL"),
    });
  }
  if (rootCauseFilter !== "ALL") {
    activeFilterChips.push({
      key: "rootCause",
      label: rootCauseFilter,
      onClear: () => setRootCauseFilter("ALL"),
    });
  }
  if (!isReadOnly && publicationFilter !== "all") {
    activeFilterChips.push({
      key: "publication",
      label: publicationFilter === "published" ? (isTH ? "เผยแพร่แล้ว" : "Published") : draftLabel,
      onClear: () => setPublicationFilter("all"),
    });
  }
  /**
   * Every user-driven issue selection (list card, 3D pin, linked clash, saved
   * manual pin) also reveals the right detail panel — even when that same issue
   * is already selected — so details are never hidden behind a collapsed rail.
   */
  const handleSelectIssueAndOpen = (issueId: string) => {
    setSelectedIssueId(issueId);
    setRightSidebarOpen(true);
  };

  const handleDeselectIssue = () => {
    setSelectedIssueId("");
    if (!rightSidebarLocked) setRightSidebarOpen(false);
  };

  const canAttachReply = canAttachOrReplyOnWeb({
    issue: selectedIssue,
    isReadOnly: effectiveReadOnly,
    isAdmin: isProjectAdmin,
    userTokens: userIdentityTokens,
  });

  // ── Assignee / Watchers editing (admins + the current Assignee only) ──────────
  const canEditParticipants = canEditIssueParticipantsOnWeb({
    issue: selectedIssue,
    isReadOnly: effectiveReadOnly,
    isAdmin: isProjectAdmin,
    userTokens: userIdentityTokens,
  });
  const assigneeOptionValues = memberPickerOptions.map((opt) => opt.value.trim());
  const assigneeName = (selectedIssue?.assignee || "").trim();
  const selectedAssigneeValue = cloudPickerAliases.get(assigneeName.toLowerCase()) ?? assigneeName;
  // Keep a legacy/custom assignee (e.g. inherited from Navisworks, or one whose
  // casing differs from the member record) selectable so the <select> never
  // silently falls back to "— Unassigned —".
  const showUnlistedAssigneeOption =
    Boolean(selectedAssigneeValue) && !assigneeOptionValues.includes(selectedAssigneeValue);
  const currentWatchers = normalizeWatcherList(selectedIssue?.watchers);
  const memberKey = (name: string) => {
    const key = name.trim().toLowerCase();
    return cloudPickerAliases.get(key)?.toLowerCase() ?? key;
  };

  const commitCustomAssignee = () => {
    if (!selectedIssue) return;
    handleUpdateIssueParticipants(selectedIssue.id, { assignee: customAssigneeInput });
    setCustomAssigneeMode(false);
  };
  const toggleWatcher = (name: string) => {
    if (!selectedIssue) return;
    const key = memberKey(name);
    if (!key) return;
    const alreadyAdded = currentWatchers.some((w) => memberKey(w) === key);
    handleUpdateIssueParticipants(selectedIssue.id, {
      watchers: alreadyAdded
        ? currentWatchers.filter((w) => memberKey(w) !== key)
        : [...currentWatchers, name.trim()],
    });
  };
  const addWatcherFromInput = () => {
    if (!selectedIssue) return;
    if (!watcherInput.trim()) return;
    const next = currentWatchers.some((watcher) => memberKey(watcher) === memberKey(watcherInput))
      ? currentWatchers : normalizeWatcherList([...currentWatchers, watcherInput]);
    setWatcherInput("");
    handleUpdateIssueParticipants(selectedIssue.id, { watchers: next });
  };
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
      <div className={`grid min-h-0 flex-1 grid-cols-1 gap-3 max-lg:p-2 lg:h-full ${reviewing ? (hasClashTest ? "max-lg:grid-rows-[minmax(0,2fr)_minmax(0,3fr)]" : "max-lg:grid-rows-1") : "max-lg:grid-rows-1 motion-safe:lg:transition-[grid-template-columns] motion-safe:lg:duration-200 motion-safe:lg:ease-in-out"} ${resolveWorkspaceGridColumns({ reviewing, hasClashTest, leftOpen: leftSidebarOpen, rightOpen: effectiveRightOpen })}`}>
        {canCreate && <div className={reviewing ? "flex min-h-0 min-w-0 flex-col max-lg:overflow-y-auto" : "hidden"}>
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
            testId={testId} onTest={setTestId} onExit={exitClash} onHighlight={setHighlight} onDraft={(issue,penetration,confirmedDeletion,alternateSnapshot,autoAssign)=>setDraft({issue,penetration,confirmedDeletion,alternateSnapshot,autoAssign})}
            autoAssignRules={cloudDirectory?.schemaReady ? cloudDirectory.autoAssignRules :
              cloudAuthoritative && !cloudDirectory ? [] : activeBuilding.lastSync?.clashAutoAssignRules ?? []}
            memberOptions={memberPickerOptions}
            rootCauseOptions={rootCauseOptions}
            onSave={saveIssues} onLinked={id=>{exitClash();handleSelectIssueAndOpen(id);}}/>
        </div>}
        {/* LEFT: ISSUE LIST PANEL */}
        <WorkspaceSidebar side="left" open={leftSidebarOpen} isDesktop={isDesktop} display={panelDisplay("list")} rail={
          <div className="flex items-center justify-between rounded-lg border border-bim-line bg-bim-surface px-2.5 py-1.5 lg:h-full lg:flex-col lg:justify-start lg:gap-2 lg:px-1 lg:py-2.5">
            <RichTooltip layout="contents"
              title={isTH ? "เปิดแถบรายการประเด็น" : "Expand issues sidebar"}
              description={isTH ? "แสดงรายการประเด็นและตัวกรองทั้งหมดอีกครั้ง" : "Bring back the full issue list and its filters."}
              hint={isTH ? "กดอีกครั้งที่ไอคอนซ่อนเพื่อย่อ" : "Use the collapse icon in the list header to hide it again."}>
              <button
                ref={leftExpandRef}
                type="button"
                onClick={() => toggleSidebar("left", true)}
                aria-controls={issueListId}
                aria-expanded={leftSidebarOpen}
                aria-label={isTH ? "เปิดแถบรายการประเด็น" : "Expand issues sidebar"}
                className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <PanelLeftOpen size={15} strokeWidth={2} />
              </button>
            </RichTooltip>
            <span className="text-[11px] font-bold tabular-nums text-bim-ink2 lg:hidden">
              {isTH ? "รายการประเด็น" : "Issues"} ({visibleIssues.length})
            </span>
            <span className="hidden rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[10px] font-bold tabular-nums text-bim-brandDark lg:inline-flex">
              {visibleIssues.length}
            </span>
          </div>
        }>
        <aside id={issueListId} className="flex h-full min-h-0 flex-col overflow-y-auto rounded-lg border border-bim-line bg-bim-surface lg:overflow-hidden">
          <div className="relative z-20 shrink-0 border-b border-bim-line bg-bim-surfaceAlt p-2.5">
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
                    ref={leftCollapseRef}
                    type="button"
                    onClick={() => toggleSidebar("left", false)}
                    aria-controls={issueListId}
                    aria-expanded={leftSidebarOpen}
                    aria-label={isTH ? "ซ่อนแถบรายการประเด็น" : "Collapse issues sidebar"}
                    className="hidden h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 lg:inline-flex"
                  >
                    <PanelLeftClose size={14} strokeWidth={2} />
                  </button>
                </RichTooltip>
              </div>
            </div>
            <div className="flex items-center gap-1.5">
              <input
                type="text"
                aria-label={isTH ? "ค้นหาประเด็น" : "Search issues"}
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                placeholder={isTH ? "ค้นหา ID, หัวข้อ, ผู้รับผิดชอบ..." : "Search ID, title, assignee..."}
                className="h-8 w-full min-w-0 flex-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              />
              <RichTooltip layout="contents" title={isTH ? "ตัวกรองและเรียงลำดับ" : "Filters & Sorting"}
                description={isTH ? "พับหรือกางมุมมอง สถานะ ตัวกรอง และการเรียงลำดับ" : "Collapse or expand View, Status, Filter, and Sort controls."}
                hint={isTH ? "พับเก็บไว้เพื่อเพิ่มพื้นที่แสดงการ์ดประเด็น" : "Collapse filters to show more issue cards."}>
                <button type="button" aria-controls={advancedFiltersId} aria-expanded={filtersOpen}
                  onClick={() => setFiltersOpen((open) => !open)}
                  className={`inline-flex h-8 shrink-0 cursor-pointer items-center gap-1 whitespace-nowrap rounded-md border px-2 text-[11px] font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                    filtersOpen
                      ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                      : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark"
                  }`}>
                  <SlidersHorizontal size={13} strokeWidth={2} aria-hidden />
                  <span>{isTH ? "ตัวกรอง" : "Filters"}</span>
                  {hasActiveIssueFilters && (
                    <span className={`rounded-full px-1.5 font-mono text-[9.5px] font-bold tabular-nums leading-tight ${
                      filtersOpen ? "bg-bim-brand text-white" : "bg-bim-brandSoft text-bim-brandDark"
                    }`}>
                      {activeIssueFilterCount}
                    </span>
                  )}
                  <ChevronDown
                    size={13}
                    strokeWidth={2.2}
                    aria-hidden
                    className={`transition-transform duration-150 motion-reduce:transition-none ${filtersOpen ? "rotate-180" : ""}`}
                  />
                </button>
              </RichTooltip>
            </div>
            {!filtersOpen && activeFilterChips.length > 0 && (
              <div
                className="mt-1.5 flex flex-wrap items-center gap-1"
                role="region"
                aria-label={isTH ? "ตัวกรองที่ใช้งานอยู่" : "Active filters"}
              >
                {activeFilterChips.map((chip) => (
                  <button
                    key={chip.key}
                    type="button"
                    onClick={chip.onClear}
                    aria-label={isTH ? `ลบตัวกรอง ${chip.label}` : `Remove filter ${chip.label}`}
                    className="inline-flex h-[22px] max-w-full cursor-pointer items-center gap-1 rounded-full border border-bim-brand/25 bg-bim-brandSoft px-1.5 text-[10px] font-bold text-bim-brandDark transition-colors hover:bg-sky-200/70 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    {chip.dotClass && (
                      <span className={`h-[5px] w-[5px] shrink-0 rounded-full ${chip.dotClass}`} aria-hidden />
                    )}
                    <span className="max-w-[140px] truncate">{chip.label}</span>
                    <X size={10} strokeWidth={2.4} className="shrink-0" aria-hidden />
                  </button>
                ))}
              </div>
            )}
            <div className="mt-2 flex gap-1.5 overflow-x-auto px-0.5 pb-0.5 [scrollbar-width:none] lg:hidden" aria-label={isTH ? "ตัวกรองด่วน" : "Quick filters"} role="group">
              {mobileQuickFilters.map(([key, label, count]) => {
                const active = key === "open" ? statusFilters.includes("Open") : quickView === key && (key !== "all" || statusFilters.length === 0);
                return (
                  <RichTooltip key={key} layout="contents" title={label}
                    description={isTH ? "กรองรายการประเด็นด้วยตัวเลือกนี้" : "Filter the issue list with this option."}
                    hint={isTH ? "เลื่อนแถบเพื่อดูตัวกรองด่วนเพิ่มเติม" : "Swipe the row to see more quick filters."}>
                    <button type="button" aria-pressed={active} onClick={() => {
                      if (key === "open") {
                        setStatusFilters(toggleStatusFilter(statusFilters, "Open"));
                        return;
                      }
                      setQuickView(key);
                      if (key === "all") setStatusFilters([]);
                    }} className="inline-flex h-7 shrink-0 cursor-pointer items-center gap-1.5 whitespace-nowrap rounded-full border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink2 transition-colors hover:border-bim-brand focus-visible:ring-inset aria-pressed:border-sky-200 aria-pressed:bg-bim-brandSoft aria-pressed:text-bim-brandDark">
                      {label}<span className="font-mono text-[10px] tabular-nums">{count}</span>
                    </button>
                  </RichTooltip>
                );
              })}
            </div>

            <div id={advancedFiltersId} className={filtersOpen ? "block" : "hidden"}>
            {/* Group 1: View */}
            <div className="mt-2">
              <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                {isTH ? "มุมมอง" : "View"}
              </div>
              <div className="grid grid-cols-2 gap-1">
                {quickViews.map(([key, label, cnt, Icon]) => {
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
              includeClosed={isProjectAdmin}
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
                {!isReadOnly && (
                  <RichTooltip layout="contents" title={isTH ? "การเผยแพร่" : "Publication"}
                    description={isTH ? "กรองตามสถานะการเผยแพร่ของประเด็น" : "Filter issues by publication status."}
                    hint={isTH ? "เลือกฉบับร่างเพื่อดูประเด็นที่ยังไม่เผยแพร่" : "Choose Draft to see unpublished issues."}>
                    <OutlinedSelect
                      lang={lang}
                      label={isTH ? "การเผยแพร่" : "Publication"}
                      value={publicationFilter}
                      onChange={(value) => setPublicationFilter(value as typeof publicationFilter)}
                      active={publicationFilter !== "all"}
                      options={[
                        { value: "all", label: isTH ? "ทั้งหมด" : "All" },
                        { value: "published", label: isTH ? "เผยแพร่แล้ว" : "Published" },
                        { value: "draft", label: draftLabel },
                      ]}
                    />
                  </RichTooltip>
                )}
              </div>
            </div>
            </div>
          </div>

          <div className="divide-y divide-bim-line lg:min-h-0 lg:flex-1 lg:overflow-y-auto">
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
                const priorityLabel = iss.priority || "Normal";
                const priorityTheme = getPriorityTheme(priorityLabel);
                const beforeThumb = pickIssueBeforeThumbnail(iss.images);
                const beforeThumbSrc = issueMediaSource(beforeThumb);
                return (
                  <RichTooltip layout="contents" key={iss.id} title={`${iss.displayId || iss.id.slice(0, 8)} · ${iss.title}`}
                    description={
                      isSel
                        ? (isTH ? "คลิกอีกครั้งเพื่อยกเลิกการเลือกประเด็นนี้" : "Click again to deselect this issue.")
                        : (isTH ? "เลือกประเด็นนี้และแสดงรายละเอียด" : "Select this issue and show its details.")
                    }
                    hint={
                      isSel
                        ? (isTH ? "เมื่อยกเลิกการเลือก หมุดทั้งหมดบน 3D จะกลับมาสว่างเท่ากัน" : "Deselecting restores all 3D pushpins and clears clash highlight.")
                        : (isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused.")
                    }>
                    <button
                      type="button"
                      aria-pressed={isSel}
                      onClick={() => {
                        if (isSel) {
                          handleDeselectIssue();
                        } else {
                          handleSelectIssueAndOpen(iss.id);
                          if (!isDesktop) openMobileTab("detail");
                        }
                      }}
                      onContextMenu={(e) => {
                        e.preventDefault();
                        setSelectedIssueId(iss.id);
                        setCardContextMenu({
                          issueId: iss.id,
                          x: e.clientX,
                          y: e.clientY,
                        });
                      }}
                      className={`flex min-h-[90px] w-full cursor-pointer items-start gap-[7px] px-1.5 py-1 text-left transition-colors ${isSel
                          ? "bg-bim-brandSoft/55 ring-1 ring-inset ring-bim-brand/40"
                          : isMenuTarget
                            ? "bg-bim-surfaceAlt ring-1 ring-inset ring-bim-brand/30"
                            : "hover:bg-bim-surfaceAlt"
                        }`}
                    >
                      <div className="relative h-20 w-[92px] shrink-0 overflow-hidden rounded-md border border-bim-line bg-bim-surfaceAlt">
                        {beforeThumbSrc ? (
                          <>
                            <IssueMediaImage
                              compact
                              loading="lazy"
                              src={beforeThumbSrc}
                              accessToken={isReadOnly ? null : authAccessToken}
                              lang={lang}
                              alt={`${iss.displayId || iss.id.slice(0, 8)} Before`}
                              className="h-full w-full object-cover"
                            />
                            {beforeThumb?.imageRole === "Before" && (
                              <span
                                aria-hidden="true"
                                className="absolute left-0.5 top-0.5 rounded bg-bim-brand/85 px-1 text-[7.5px] font-bold leading-[1.35] text-white"
                              >
                                B
                              </span>
                            )}
                          </>
                        ) : (
                          <div className="flex h-full w-full flex-col items-center justify-center gap-0.5 text-bim-ink3">
                            <ImageOff size={14} strokeWidth={1.8} aria-hidden />
                            <span className="text-[8px] font-semibold leading-none">{isTH ? "ไม่มีรูป" : "No img"}</span>
                          </div>
                        )}
                        {iss.images.length > 0 && (
                          <span className="absolute bottom-0.5 right-0.5 inline-flex items-center gap-0.5 rounded bg-slate-900/75 px-1 py-px font-mono text-[8.5px] font-bold leading-tight tabular-nums text-white backdrop-blur-[2px]">
                            <Camera size={9} strokeWidth={2} aria-hidden />
                            {iss.images.length}
                          </span>
                        )}
                      </div>

                      <div className="flex min-h-20 min-w-0 flex-1 flex-col justify-between gap-0.5">
                        <div className="flex items-center justify-between gap-1">
                          <div className="flex shrink-0 items-center gap-1">
                            <span className="font-mono text-[10.5px] font-bold tabular-nums text-bim-brandDark">
                              {iss.displayId || iss.id.slice(0, 8)}
                            </span>
                            {pRole === "Assignee" && (
                              <span className="rounded bg-bim-brandSoft px-0.5 text-[8.5px] font-bold text-bim-brandDark">
                                <Target size={11} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                              </span>
                            )}
                            {pRole === "Watcher" && (
                              <span className="rounded bg-bim-infoSoft px-0.5 text-[8.5px] font-bold text-bim-info">
                                <Eye size={11} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                              </span>
                            )}
                            {overdue && (
                              <span className="rounded bg-bim-dangerSoft px-0.5 text-[8.5px] font-bold text-bim-danger">
                                <Clock size={11} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                              </span>
                            )}
                          </div>
                          <div className="flex shrink-0 items-center justify-end gap-1 whitespace-nowrap">
                            {iss.isPublished === false && (
                              <span className="shrink-0 whitespace-nowrap rounded-full bg-bim-neutralSoft px-1.5 py-px text-[9px] font-bold text-bim-ink2">{draftLabel}</span>
                            )}
                            <span
                              className={`inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-full px-1.5 py-px text-[9px] ${priorityTheme.badgeClass}`}
                            >
                              <span className={`h-[5px] w-[5px] shrink-0 rounded-full ${priorityTheme.dotClass}`} aria-hidden />
                              <span>{priorityLabel}</span>
                            </span>
                            <span className={`shrink-0 whitespace-nowrap rounded-full px-1.5 py-px text-[9px] font-bold ${getStatusBadgeClass(iss.status)}`}>
                              {iss.status}
                            </span>
                          </div>
                        </div>
                        <div className="line-clamp-2 text-[12.5px] font-semibold leading-[1.38] text-bim-ink">{iss.title}</div>
                        <div className="flex items-center justify-between gap-1 text-[10px] text-bim-ink3">
                          <span className="min-w-0 truncate">{iss.assignee || "Unassigned"}</span>
                          {iss.level && (
                            <span className="max-w-[55%] shrink-0 truncate">{iss.level}</span>
                          )}
                        </div>
                      </div>
                    </button>
                  </RichTooltip>
                );
              })
            )}
          </div>
        </aside>
        </WorkspaceSidebar>

        {/* CENTER PANEL: 3D TRACK A */}
        <div id={modelPanelId} className={`${panelDisplay("3d")} relative min-h-0 min-w-0 flex-col lg:h-full`}>
        <TrackAViewport
          clashApiRef={api} activeClashHighlight={reviewing?highlight:null}
          draftPinPoint={draftPinPoint}
          onPinDraft={canCreate?issue=>setDraft({issue}):undefined}
          onClashToggle={canCreate?()=>{if(reviewing)exitClash();else setClashOpen(true);}:undefined} clashOpen={reviewing}
          isActive={isActive && (reviewing ? hasClashTest : isDesktop || mobileTab === "3d")}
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
          onChangeModelOriginOffset={!effectiveReadOnly && effectiveCanManageBuildings ? async (model, next) => {
            if (model.cloudId) {
              const response = await portalAuthFetch(
                "/api/cloud-models",
                {
                  method: "PATCH",
                  headers: {
                    "Content-Type": "application/json",
                    ...(authAccessToken ? { Authorization: `Bearer ${authAccessToken}` } : {}),
                  },
                  body: JSON.stringify({
                    projectId: activeProject.id, buildingId: activeBuilding.id,
                    modelId: model.cloudId, originOffset: next,
                  }),
                },
                { mode: "interactive" }
              );
              if (!response.ok) {
                const body = await response.json().catch(() => null);
                throw new Error(body?.error || (isTH ? "บันทึกออฟเซ็ตโมเดลไม่สำเร็จ" : "Could not save the model offset."));
              }
            }
            updateBuilding(activeProject.id, activeBuilding.id, building => ({
              ...building,
              federatedModels: building.federatedModels.map(entry => entry.id === model.id
                ? { ...entry, originOffset: next ?? undefined } : entry),
            }));
          } : undefined}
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
        {selectedIssue && !reviewing && (
          <div className="absolute inset-x-2 bottom-2 z-20 flex min-w-0 items-center justify-between gap-2 rounded-xl border border-bim-lineStrong bg-white/[0.92] px-2.5 py-1.5 shadow-md backdrop-blur-md lg:hidden">
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-1.5">
                <span className="truncate font-mono text-[11px] font-bold tabular-nums text-bim-brandDark">{selectedIssue.displayId}</span>
                <span className={`shrink-0 rounded-full px-1.5 text-[10px] font-bold ${getStatusBadgeClass(selectedIssue.status)}`}>{selectedIssue.status}</span>
              </div>
              <p className="truncate text-xs font-semibold text-bim-ink">{selectedIssue.title}</p>
            </div>
            <RichTooltip layout="contents" side="top" align="right" title={isTH ? "ดูรายละเอียด" : "Details"}
              description={isTH ? "เปิดรายละเอียดของประเด็นที่เลือกอยู่" : "Open the details of the selected issue."}
              hint={isTH ? "สลับกลับมาที่โมเดล 3D ได้จากแถบด้านล่าง" : "Return to the model from the bottom bar."}>
              <button type="button" onClick={() => openMobileTab("detail")}
                className={`${issueActionClass} shrink-0 border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark`}>
                {isTH ? "ดูรายละเอียด" : "Details"}<ChevronRight size={14} aria-hidden />
              </button>
            </RichTooltip>
          </div>
        )}
        </div>
        {draft && canCreate && isActive && (
          <CreateIssueModal
            key={draft.issue.id}
            lang={lang}
            draft={draft.issue}
            penetration={draft.penetration}
            alternateSnapshot={draft.alternateSnapshot}
            autoAssign={draft.autoAssign}
            memberOptions={memberPickerOptions}
            rootCauseOptions={rootCauseOptions}
            customFieldDefinitions={activeBuilding.lastSync?.customFields}
            onCancel={()=>setDraft(null)}
            onSave={issue=>saveIssues([issue],draft.confirmedDeletion)}
          />
        )}
        {editingIssue && canEditIssueDetails(editingIssue) && isActive && (
          <EditIssueModal
            key={editingIssue.id}
            issue={editingIssue}
            lang={lang}
            canTogglePublish={canToggleIssuePublish(editingIssue)}
            memberOptions={memberPickerOptions}
            rootCauseOptions={rootCauseOptions}
            customFieldDefinitions={activeBuilding.lastSync?.customFields}
            liveIssue={liveEditingIssue}
            liveUpdatedAtUtc={liveEditingIssue?.updatedAtUtc}
            saveError={editSaveError}
            onClearSaveError={() => setEditSaveError(null)}
            onCancel={() => {
              setEditSaveError(null);
              setEditingIssue(null);
            }}
            onSave={(editDraft, touchedCustomFieldIds) => {
              const result = handleUpdateIssueDetails(
                editingIssue.id,
                editDraft,
                editingIssue,
                touchedCustomFieldIds,
              );
              if (result.ok) {
                setEditSaveError(null);
                setEditingIssue(null);
              } else {
                setEditSaveError(
                  result.error ??
                    (isTH ? "ไม่สามารถบันทึกการแก้ไขได้" : "Could not save changes."),
                );
              }
            }}
          />
        )}
        <dialog ref={deleteDialog} onClose={() => setIssueToDelete(null)}
          aria-labelledby={deleteDialogTitle} aria-describedby={deleteDialogDescription}
          className="m-auto w-[min(26rem,calc(100%-2rem))] rounded-lg border border-bim-line bg-bim-surface p-5 text-bim-ink shadow-xl backdrop:bg-slate-950/35">
          <h2 id={deleteDialogTitle} className="text-base font-bold">{deleteLabel}</h2>
          <p className="mt-2 text-sm font-semibold">{issueToDelete?.displayId} {issueToDelete?.title}</p>
          <p id={deleteDialogDescription} className="mt-2 text-sm text-bim-ink2">
            {isTH
              ? "ระบบจะสร้างบันทึกการลบ (Tombstone) และซิงก์เพื่อลบประเด็นนี้จาก Web Portal, Navisworks และ Revit"
              : "This creates a tombstone that syncs the deletion to Web Portal, Navisworks, and Revit."}
          </p>
          <div className="mt-4 flex justify-end gap-2">
            <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
              description={isTH ? "ปิดหน้าต่างยืนยันและเก็บประเด็นไว้" : "Close the confirmation and keep the issue."}
              hint={isTH ? "กด Esc เพื่อยกเลิกได้เช่นกัน" : "You can also press Esc."}>
              <button autoFocus type="button" onClick={() => deleteDialog.current?.close()}
                className={`${issueActionClass} min-h-9 border-bim-lineStrong hover:bg-bim-surfaceAlt`}>
                {isTH ? "ยกเลิก" : "Cancel"}
              </button>
            </RichTooltip>
            <RichTooltip layout="contents" title={deleteLabel}
              description={isTH ? "ยืนยันการลบและส่งบันทึกการลบไปยัง Cloud" : "Confirm deletion and send the tombstone to Cloud Sync."}
              hint={isTH ? "ตรวจสอบรหัสประเด็นก่อนยืนยัน" : "Check the issue ID before confirming."}>
              <button type="button" disabled={!issueToDelete || lifecycleBusy} onClick={() => {
                if (!issueToDelete) return;
                const issueId = issueToDelete.id;
                deleteDialog.current?.close();
                void handleDeleteIssue(issueId);
              }} className={`${issueActionClass} min-h-9 border-bim-danger bg-bim-dangerSoft text-bim-danger hover:bg-red-100`}>
                <Trash2 size={14} aria-hidden /> {deleteLabel}
              </button>
            </RichTooltip>
          </div>
        </dialog>
        {/* RIGHT DRAWER: ISSUE DETAIL ONLY */}
        <WorkspaceSidebar side="right" open={effectiveRightOpen} isDesktop={isDesktop} display={panelDisplay("detail")} rail={
          <div className="flex items-center justify-between rounded-lg border border-bim-line bg-bim-surface px-2.5 py-1.5 lg:h-full lg:flex-col lg:justify-start lg:gap-2 lg:px-1 lg:py-2.5">
            <RichTooltip layout="contents"
              title={isTH ? "เปิดแถบรายละเอียด Issue" : "Open Issue Detail sidebar"}
              description={isTH ? "แสดงรายละเอียดของประเด็นที่เลือกอยู่" : "Show the details of the currently selected issue."}
              hint={isTH ? "คลิกประเด็นใดก็ได้เพื่อเปิดอัตโนมัติ" : "Clicking any issue opens it automatically."}>
              <button
                ref={rightExpandRef}
                type="button"
                onClick={() => toggleSidebar("right", true)}
                aria-controls={issueDetailId}
                aria-expanded={effectiveRightOpen}
                aria-label={isTH ? "เปิดแถบรายละเอียด Issue" : "Open Issue Detail sidebar"}
                className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <PanelRightOpen size={15} strokeWidth={2} />
              </button>
            </RichTooltip>
            <span className="text-[11px] font-bold text-bim-ink2 lg:hidden">
              {isTH ? "รายละเอียด Issue" : "Issue Detail"}
            </span>
          </div>
        }>
        <aside id={issueDetailId} className="flex h-full min-h-0 flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
          <div className="flex shrink-0 items-center justify-between gap-1 border-b border-bim-line bg-bim-surfaceAlt px-3 py-2.5">
            <span className="min-w-0 truncate text-xs font-bold text-bim-brandDark">
              <MapPin size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "รายละเอียด Issue" : "Issue Detail"} ({selectedIssue?.displayId || "—"})
            </span>
            <div className="flex shrink-0 items-center gap-1">
              {selectedIssue && (
                <>
                  <span className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${getStatusBadgeClass(selectedIssue.status)}`}>
                    {selectedIssue.status}
                  </span>
                  <RichTooltip layout="contents" align="right" title={isTH ? "ดูใน 3D" : "View 3D"}
                    description={isTH ? "เปิดโมเดลและโฟกัสที่ประเด็นนี้" : "Open the model and focus on this issue."}
                    hint={isTH ? "เลือกแท็บโมเดล 3D หากต้องการกลับโดยไม่โฟกัสใหม่" : "Use the 3D Model tab to return with the current camera."}>
                    <button type="button" onClick={() => showIssueInViewport(selectedIssue.id, "focus")}
                      className={`${issueActionClass} shrink-0 border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark lg:hidden`}>
                      <Box size={14} aria-hidden />{isTH ? "ดูใน 3D" : "View 3D"}
                    </button>
                  </RichTooltip>
                </>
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
                    ? "hidden h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-brand bg-bim-brandSoft text-bim-brandDark transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 lg:inline-flex"
                    : "hidden h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 lg:inline-flex"}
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
                  ref={rightCollapseRef}
                  type="button"
                  disabled={rightSidebarLocked}
                  onClick={() => toggleSidebar("right", false)}
                  aria-controls={issueDetailId}
                  aria-expanded={effectiveRightOpen}
                  aria-label={isTH ? "ปิดแถบรายละเอียด" : "Close detail sidebar"}
                  className="hidden h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-danger/40 hover:bg-bim-dangerSoft hover:text-bim-danger disabled:cursor-not-allowed disabled:opacity-40 transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 lg:inline-flex"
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
                  <div className="mb-1 flex items-start justify-between gap-1.5">
                    <div className="flex min-h-7 min-w-0 flex-1 flex-wrap items-center gap-1.5">
                      <span className="shrink-0 rounded-full bg-bim-brandSoft px-2 py-0.5 font-mono text-[10px] font-bold tabular-nums text-bim-brandDark">
                        {selectedIssue.displayId}
                      </span>
                      {selectedIssue.isPublished === false && (
                        <span className="shrink-0 rounded-full border border-bim-line bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">{draftLabel}</span>
                      )}
                      {selectedIssue.level && (
                        <span className="inline-flex max-w-full items-center gap-1 rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                          <Layers size={13} strokeWidth={1.85} className="shrink-0" aria-hidden />
                          <span className="truncate">{selectedIssue.level}</span>
                        </span>
                      )}
                      <RichTooltip
                        layout="contents"
                        title={isTH ? "ระดับความสำคัญของประเด็น" : "Issue Priority"}
                        description={isTH ? "ใช้จัดลำดับความเร่งด่วนในการแก้ไขข้าม Navisworks, Revit และ Web Portal" : "Indicates resolution urgency across Navisworks, Revit, and the Web Portal."}
                        hint={isTH ? "สามารถกรองตามความสำคัญได้ที่แถบด้านซ้าย" : "Filter by priority in the left sidebar."}
                      >
                        <span
                          tabIndex={0}
                          className={`inline-flex shrink-0 cursor-help items-center gap-1 rounded-full px-2 py-0.5 text-[10px] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${getPriorityTheme(selectedIssue.priority).badgeClass}`}
                        >
                          <span className={`h-1.5 w-1.5 shrink-0 rounded-full ${getPriorityTheme(selectedIssue.priority).dotClass}`} aria-hidden />
                          <span>{selectedIssue.priority}</span>
                        </span>
                      </RichTooltip>
                    </div>
                    {(canEditIssueDetails(selectedIssue) || canToggleIssuePublish(selectedIssue) || canDeleteIssue(selectedIssue)) && (
                      <div className="flex shrink-0 items-center gap-1" aria-busy={lifecycleBusy}>
                        {canEditIssueDetails(selectedIssue) && (
                          <RichTooltip
                            layout="contents"
                            align="right"
                            title={editIssueLabel}
                            description={isTH
                              ? "แก้ไขหัวข้อ รายละเอียด ประเภท ความสำคัญ วันที่ ชั้น ตำแหน่ง สาเหตุ และฟิลด์กำหนดเองทั้งหมด"
                              : "Edit title, description, type, priority, dates, level, location, root cause, and custom fields."}
                            hint={isTH ? "เหมือนหน้าต่าง Issue Editor ของ Navisworks" : "Matches the Desktop Navisworks Issue Editor."}
                          >
                            <button
                              type="button"
                              disabled={lifecycleBusy}
                              aria-label={editIssueLabel}
                              onClick={() => {
                                setEditSaveError(null);
                                setEditingIssue(selectedIssue);
                              }}
                              className="inline-flex h-7 cursor-pointer items-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-50"
                            >
                              <Pencil size={13} strokeWidth={1.9} aria-hidden />
                              <span>{isTH ? "แก้ไข" : "Edit"}</span>
                            </button>
                          </RichTooltip>
                        )}
                        {canToggleIssuePublish(selectedIssue) && (
                          <RichTooltip
                            layout="contents"
                            align="right"
                            title={togglePublicationLabel}
                            description={isTH ? "ซิงก์การเปลี่ยนสถานะการเผยแพร่ไปยัง Cloud" : "Sync this publication change to the cloud."}
                            hint={isTH ? "รายการจะแสดงตามตัวกรองการเผยแพร่" : "The issue list follows the publication filter."}
                          >
                            <button
                              type="button"
                              disabled={lifecycleBusy}
                              aria-label={togglePublicationLabel}
                              onClick={() => void handleToggleIssuePublish(selectedIssue.id)}
                              className={`${issueIconActionClass} ${
                                selectedIssue.isPublished === false
                                  ? "border-bim-brand/40 bg-bim-brandSoft text-bim-brandDark hover:border-bim-brand hover:bg-bim-brand hover:text-white"
                                  : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-warn/60 hover:bg-bim-warnSoft hover:text-bim-warn"
                              }`}
                            >
                              {selectedIssue.isPublished === false
                                ? <Send size={14} strokeWidth={1.85} aria-hidden />
                                : <EyeOff size={14} strokeWidth={1.85} aria-hidden />}
                            </button>
                          </RichTooltip>
                        )}
                        {(canEditIssueDetails(selectedIssue) || canToggleIssuePublish(selectedIssue)) && canDeleteIssue(selectedIssue) && (
                          <span className="h-4 w-px shrink-0 bg-bim-line" aria-hidden />
                        )}
                        {canDeleteIssue(selectedIssue) && (
                          <RichTooltip
                            layout="contents"
                            align="right"
                            title={deleteLabel}
                            description={isTH ? "เปิดหน้าต่างยืนยันการลบประเด็นข้ามระบบ" : "Open the confirmation to delete this issue across apps."}
                            hint={isTH ? "ตรวจสอบรหัสประเด็นในหน้าต่างยืนยัน" : "Review the issue ID in the confirmation."}
                          >
                            <button
                              type="button"
                              disabled={lifecycleBusy}
                              aria-label={deleteLabel}
                              onClick={() => {
                                setIssueToDelete(selectedIssue);
                                deleteDialog.current?.showModal();
                              }}
                              className={`${issueIconActionClass} border-bim-lineStrong bg-bim-surface text-bim-ink3 hover:border-bim-danger/50 hover:bg-bim-dangerSoft hover:text-bim-danger`}
                            >
                              <Trash2 size={14} strokeWidth={1.85} aria-hidden />
                            </button>
                          </RichTooltip>
                        )}
                      </div>
                    )}
                  </div>
                  <div className="text-sm font-bold text-bim-ink">{selectedIssue.title}</div>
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
                      <div className="mt-1.5 rounded-md border border-bim-line bg-bim-surfaceAlt p-1.5">
                        <div className="mb-1 flex items-center justify-between gap-1">
                          <span className="text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                            {isTH ? "เปลี่ยนสถานะ Issue (Modeler / Admin)" : "Change Issue Status"}
                          </span>
                          <span
                            className={`inline-flex items-center rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${pRole === "Assignee"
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
                        <div
                          role="group"
                          aria-label={isTH ? "เปลี่ยนสถานะ Issue" : "Change Issue Status"}
                          className="flex items-center gap-0.5 rounded-md border border-bim-line bg-bim-surface p-0.5"
                        >
                          {ALL_ISSUE_STATUSES.map((st) => {
                            const isCur = selectedIssue.status === st;
                            const stTheme = ISSUE_STATUS_THEME[st];
                            return (
                              <RichTooltip layout="contents" key={st} title={st}
                                description={isTH ? "เปลี่ยนประเด็นที่เลือกเป็นสถานะนี้" : "Set the selected issue to this status."}
                                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                                <button
                                  type="button"
                                  aria-pressed={isCur}
                                  disabled={!canChangeStatus}
                                  onClick={() => handleChangeIssueStatus(selectedIssue.id, st)}
                                  className={`inline-flex h-8 flex-auto items-center justify-center gap-1 rounded border px-1.5 text-[11px] font-semibold leading-none whitespace-nowrap transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${isCur
                                      ? `${stTheme.actionActiveClass} font-bold shadow-sm`
                                      : canChangeStatus
                                        ? `cursor-pointer border-transparent bg-transparent text-bim-ink2 ${stTheme.actionHoverClass}`
                                        : "cursor-not-allowed border-transparent bg-transparent text-bim-ink3 opacity-55"
                                    }`}
                                >
                                  {!isCur && (
                                    <span className={`h-1.5 w-1.5 shrink-0 rounded-full ${stTheme.dotClass}`} aria-hidden />
                                  )}
                                  <span>{st}</span>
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
                    );
                  })()}
                  {selectedIssue.description && (() => {
                    const clashDesc = parseClashDescription(selectedIssue.description);
                    if (clashDesc) {
                      return (
                        <div className="mt-1.5 rounded-md border border-bim-line bg-bim-canvas px-2 py-1.5 text-[11px] text-bim-ink2">
                          <div className="flex items-center justify-between gap-2">
                            <div className="flex min-w-0 flex-1 items-center gap-1.5">
                              {clashDesc.penetration && (
                                <span className="shrink-0 rounded bg-bim-dangerSoft px-1.5 py-0.5 font-mono text-[10px] font-bold tabular-nums text-bim-danger">
                                  {clashDesc.penetration}
                                </span>
                              )}
                              <span className="truncate font-medium text-bim-ink2" title={clashDesc.testName}>
                                {clashDesc.testName}
                              </span>
                            </div>
                            <RichTooltip
                              layout="contents"
                              align="right"
                              title={descExpanded ? (isTH ? "ย่อรายละเอียด Clash" : "Collapse clash details") : (isTH ? "ดูรายละเอียด Clash" : "Expand clash details")}
                              description={descExpanded
                                ? (isTH ? "ซ่อนข้อมูล Side A และ Side B เพื่อประหยัดพื้นที่" : "Hide Side A and Side B details to keep the header compact.")
                                : (isTH ? "แสดงข้อมูล Side A, Side B และตำแหน่งอ้างอิง" : "Show Side A, Side B, and reference details.")}
                              hint={isTH ? "คลิกเพื่อสลับการแสดงผล" : "Click to toggle."}
                            >
                              <button
                                type="button"
                                aria-expanded={descExpanded}
                                onClick={() => setDescExpanded((prev) => !prev)}
                                className="inline-flex shrink-0 cursor-pointer items-center gap-0.5 text-[11px] font-semibold text-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                              >
                                <span>{descExpanded ? (isTH ? "ย่อ" : "Less") : (isTH ? "รายละเอียด" : "Details")}</span>
                                {descExpanded ? <ChevronUp size={13} strokeWidth={2} aria-hidden /> : <ChevronDown size={13} strokeWidth={2} aria-hidden />}
                              </button>
                            </RichTooltip>
                          </div>
                          {descExpanded && (
                            <div className="mt-1.5 space-y-0.5 border-t border-bim-line pt-1.5 text-[10.5px] leading-snug text-bim-ink2">
                              {clashDesc.sideA && (
                                <div className="break-words">
                                  <span className="mr-1 inline-block h-1.5 w-1.5 rounded-full bg-bim-danger align-middle" aria-hidden />
                                  <b className="text-bim-ink">Side A:</b> {clashDesc.sideA}
                                </div>
                              )}
                              {clashDesc.sideB && (
                                <div className="break-words">
                                  <span className="mr-1 inline-block h-1.5 w-1.5 rounded-full bg-emerald-600 align-middle" aria-hidden />
                                  <b className="text-bim-ink">Side B:</b> {clashDesc.sideB}
                                </div>
                              )}
                              {clashDesc.location && (
                                <div className="break-words">
                                  <b className="text-bim-ink">Location:</b> {clashDesc.location}
                                </div>
                              )}
                            </div>
                          )}
                        </div>
                      );
                    }

                    const isLong = isLongPlainDescription(selectedIssue.description);
                    return (
                      <div className="mt-1.5 rounded-md border border-bim-line bg-bim-canvas px-2 py-1.5 text-[11px] text-bim-ink2">
                        <div className={descExpanded || !isLong ? "whitespace-pre-line leading-snug" : "line-clamp-2 whitespace-pre-line leading-snug"}>
                          {selectedIssue.description}
                        </div>
                        {isLong && (
                          <div className="mt-1 flex justify-end">
                            <RichTooltip
                              layout="contents"
                              align="right"
                              title={descExpanded ? (isTH ? "ย่อคำอธิบาย" : "Collapse description") : (isTH ? "ดูคำอธิบายทั้งหมด" : "Show full description")}
                              description={descExpanded
                                ? (isTH ? "ย่อข้อความกลับเหลือ 2 บรรทัด" : "Collapse text back to two lines.")
                                : (isTH ? "ขยายข้อความคำอธิบายทั้งหมดของประเด็นนี้" : "Expand the full description text for this issue.")}
                              hint={isTH ? "คลิกเพื่อสลับการแสดงผล" : "Click to toggle."}
                            >
                              <button
                                type="button"
                                aria-expanded={descExpanded}
                                onClick={() => setDescExpanded((prev) => !prev)}
                                className="inline-flex cursor-pointer items-center gap-0.5 text-[11px] font-semibold text-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                              >
                                <span>{descExpanded ? (isTH ? "ย่อ" : "Less") : (isTH ? "ดูทั้งหมด" : "More")}</span>
                                {descExpanded ? <ChevronUp size={13} strokeWidth={2} aria-hidden /> : <ChevronDown size={13} strokeWidth={2} aria-hidden />}
                              </button>
                            </RichTooltip>
                          </div>
                        )}
                      </div>
                    );
                  })()}
                  <div className="mt-1.5 grid grid-cols-2 gap-x-2 gap-y-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1.5 text-[10.5px] text-bim-ink2">
                    <div className="truncate">
                      <b>Location:</b> {selectedIssue.location || "—"}
                    </div>
                    <div className="truncate">
                      <b>Root Cause:</b> {selectedIssue.rootCause || "—"}
                    </div>
                    {(selectedIssue.issueType || selectedIssue.issueSubtype) && (
                      <div className="col-span-2 truncate">
                        <b>Type:</b> {[selectedIssue.issueType, selectedIssue.issueSubtype].filter(Boolean).join(" · ")}
                      </div>
                    )}
                    <div className="truncate">
                      <b>Created By:</b> {selectedIssue.createdBy || "—"}
                    </div>
                    <div className="truncate">
                      <b>Updated:</b> {selectedIssue.updatedBy || "—"}
                      {selectedIssue.startDate && (
                        <span> · Start {selectedIssue.startDate.slice(0, 10)}</span>
                      )}
                      {selectedIssue.dueDate && (
                        <span className={isIssueOverdue(selectedIssue) ? " font-bold text-bim-danger" : ""}>
                          {" "}· Due {selectedIssue.dueDate.slice(0, 10)}
                          {isIssueOverdue(selectedIssue) && <Clock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}
                        </span>
                      )}
                    </div>
                  </div>
                  {(() => {
                    const cfDefs = activeBuilding.lastSync?.customFields ?? [];
                    const cfVals = selectedIssue.customFieldValues ?? {};
                    const populated = cfDefs
                      .filter((f) => f.isActive && (cfVals[f.id.trim().toLowerCase()] ?? "").trim())
                      .sort((a, b) => a.displayOrder - b.displayOrder);
                    if (populated.length === 0) return null;
                    return (
                      <div className="mt-1.5 grid grid-cols-2 gap-x-2 gap-y-1 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1.5 text-[10.5px] text-bim-ink2">
                        {populated.map((cf) => (
                          <div key={cf.id} className="truncate">
                            <b>{cf.name}:</b> {cfVals[cf.id.trim().toLowerCase()]}
                          </div>
                        ))}
                      </div>
                    );
                  })()}

                  {/* Participants: Assignee + Watchers — RBAC-gated, synced to Cloud + .bimsync */}
                  <div className="mt-1.5 space-y-1.5 rounded-md border border-bim-line bg-bim-surfaceAlt p-1.5">
                    <div className="space-y-1">
                      <div className="flex items-center gap-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                        <User size={12} strokeWidth={2} aria-hidden />
                        <span>{isTH ? "ผู้รับผิดชอบ (Assignee)" : "Assignee"}</span>
                        {!canEditParticipants && <Lock size={10} strokeWidth={2} aria-hidden />}
                      </div>
                      {canEditParticipants ? (
                        <>
                          <div className="flex items-center gap-1">
                            <select
                              value={selectedAssigneeValue}
                              onChange={(e) => handleUpdateIssueParticipants(selectedIssue.id, { assignee: e.target.value })}
                              aria-label={isTH ? "เลือกผู้รับผิดชอบ" : "Select assignee"}
                              className="h-7 min-w-0 flex-1 cursor-pointer rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                            >
                              <option value="">{isTH ? "— ยังไม่ระบุ (Unassigned) —" : "— Unassigned —"}</option>
                              {showUnlistedAssigneeOption && (
                                <option value={selectedAssigneeValue} disabled={cloudAuthoritative}>{selectedAssigneeValue}</option>
                              )}
                              {memberPickerOptions.map((opt) => (
                                <option key={opt.value} value={opt.value}>
                                  {opt.badge ? `${opt.label} (${opt.badge})` : opt.label}
                                </option>
                              ))}
                            </select>
                            <RichTooltip layout="contents"
                              title={customAssigneeMode
                                ? (isTH ? "ปิดช่องพิมพ์ชื่อเอง" : "Close custom assignee")
                                : (isTH ? "พิมพ์ชื่อผู้รับผิดชอบเอง" : "Enter custom assignee")}
                              description={isTH ? "ใช้เมื่อชื่อผู้รับผิดชอบไม่อยู่ในรายชื่อสมาชิกโครงการ" : "Use this when the assignee is not in the project member list."}
                              hint={isTH ? "กด Enter เพื่อบันทึก" : "Press Enter to save."}>
                              <button
                                type="button"
                                aria-pressed={customAssigneeMode}
                                onClick={() => {
                                  setCustomAssigneeInput(customAssigneeMode ? "" : selectedIssue.assignee || "");
                                  setCustomAssigneeMode((prev) => !prev);
                                }}
                                aria-label={isTH ? "พิมพ์ชื่อผู้รับผิดชอบเอง" : "Enter custom assignee"}
                                className={customAssigneeMode
                                  ? "inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-brand bg-bim-brandSoft text-bim-brandDark transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                  : "inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"}
                              >
                                <Pencil size={13} strokeWidth={2} />
                              </button>
                            </RichTooltip>
                          </div>
                          {customAssigneeMode && (
                            <div className="flex items-center gap-1">
                              <input
                                type="text"
                                value={customAssigneeInput}
                                onChange={(e) => setCustomAssigneeInput(e.target.value)}
                                onKeyDown={(e) => {
                                  if (e.key === "Enter") {
                                    e.preventDefault();
                                    commitCustomAssignee();
                                  } else if (e.key === "Escape") {
                                    e.preventDefault();
                                    setCustomAssigneeMode(false);
                                  }
                                }}
                                placeholder={isTH ? "พิมพ์ชื่อผู้รับผิดชอบ" : "Type an assignee name"}
                                aria-label={isTH ? "ชื่อผู้รับผิดชอบแบบกำหนดเอง" : "Custom assignee name"}
                                className="h-7 min-w-0 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                              />
                              <RichTooltip layout="contents"
                                title={isTH ? "บันทึกผู้รับผิดชอบ" : "Save assignee"}
                                description={isTH ? "ตั้งชื่อที่พิมพ์ให้เป็นผู้รับผิดชอบของประเด็นนี้" : "Assign the typed name to this issue."}
                                hint={isTH ? "กด Enter ก็บันทึกได้" : "Enter also saves."}>
                                <button
                                  type="button"
                                  onClick={commitCustomAssignee}
                                  aria-label={isTH ? "บันทึกผู้รับผิดชอบ" : "Save assignee"}
                                  className="inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-brand bg-bim-brandSoft text-bim-brandDark transition-colors hover:bg-bim-brand hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                >
                                  <Check size={13} strokeWidth={2.5} />
                                </button>
                              </RichTooltip>
                              <RichTooltip layout="contents"
                                title={isTH ? "ยกเลิก" : "Cancel"}
                                description={isTH ? "ปิดช่องพิมพ์ชื่อโดยไม่เปลี่ยนผู้รับผิดชอบ" : "Close the input without changing the assignee."}
                                hint={isTH ? "กด Escape ก็ปิดได้" : "Escape also closes it."}>
                                <button
                                  type="button"
                                  onClick={() => {
                                    setCustomAssigneeMode(false);
                                    setCustomAssigneeInput("");
                                  }}
                                  aria-label={isTH ? "ยกเลิก" : "Cancel"}
                                  className="inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-danger/40 hover:bg-bim-dangerSoft hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                >
                                  <X size={13} strokeWidth={2.5} />
                                </button>
                              </RichTooltip>
                            </div>
                          )}
                        </>
                      ) : (
                        <div className="truncate text-xs font-semibold text-bim-ink">
                          {selectedIssue.assignee || (isTH ? "ยังไม่ระบุ" : "Unassigned")}
                        </div>
                      )}
                    </div>

                    <div ref={watcherPickerRef} className="relative border-t border-bim-line pt-1.5">
                      <div className="flex flex-wrap items-center gap-1">
                        <span className="inline-flex shrink-0 items-center gap-1 text-[10px] font-bold text-bim-ink3">
                          <Users size={11} strokeWidth={2} aria-hidden />
                          <span>{isTH ? "ผู้ติดตาม:" : "Watchers:"}</span>
                          {!canEditParticipants && <Lock size={10} strokeWidth={2} aria-hidden />}
                        </span>
                        {currentWatchers.length === 0 && (
                          <span className="text-[10.5px] text-bim-ink3">—</span>
                        )}
                        {(watcherPickerOpen ? currentWatchers : currentWatchers.slice(0, 3)).map((watcher) => (
                          <span
                            key={watcher}
                            className="inline-flex h-[22px] items-center gap-1 rounded-full border border-bim-brand/35 bg-bim-brandSoft px-1.5 text-[10px] font-semibold text-bim-brandDark"
                          >
                            <span className="max-w-[115px] truncate">{watcher}</span>
                            {canEditParticipants && (
                              <RichTooltip layout="contents"
                                title={isTH ? `เอา ${watcher} ออก` : `Remove ${watcher}`}
                                description={isTH ? "ยกเลิกการติดตามประเด็นนี้ทันที" : "Stop watching this issue immediately."}
                                hint={isTH ? "บันทึกขึ้น Cloud อัตโนมัติ" : "Saved to Cloud automatically."}>
                                <button
                                  type="button"
                                  onClick={() => handleUpdateIssueParticipants(selectedIssue.id, {
                                    watchers: currentWatchers.filter((w) => w !== watcher),
                                  })}
                                  aria-label={isTH ? `เอา ${watcher} ออก` : `Remove ${watcher}`}
                                  className="cursor-pointer rounded-full text-bim-brandDark transition-colors hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                >
                                  <X size={10} strokeWidth={2.5} />
                                </button>
                              </RichTooltip>
                            )}
                          </span>
                        ))}
                        {!watcherPickerOpen && currentWatchers.length > 3 && (
                          <RichTooltip layout="contents"
                            title={isTH ? `ดูผู้ติดตามทั้งหมด ${currentWatchers.length} คน` : `Show all ${currentWatchers.length} watchers`}
                            description={isTH ? "เปิดรายการเพื่อตรวจและแก้ไขผู้ติดตามทั้งหมด" : "Open the list to review and edit every watcher."}
                            hint={isTH ? "ปิดด้วยการคลิกข้างนอกหรือกด Escape" : "Close by clicking outside or pressing Escape."}>
                            <button
                              type="button"
                              onClick={() => setWatcherPickerOpen(true)}
                              aria-expanded={watcherPickerOpen}
                              aria-label={isTH ? `ดูผู้ติดตามทั้งหมด ${currentWatchers.length} คน` : `Show all ${currentWatchers.length} watchers`}
                              className="inline-flex h-[22px] shrink-0 cursor-pointer items-center rounded-full border border-bim-lineStrong bg-bim-surface px-1.5 text-[10px] font-bold tabular-nums text-bim-ink2 transition-colors hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                            >
                              +{currentWatchers.length - 3}
                            </button>
                          </RichTooltip>
                        )}
                        {canEditParticipants && (
                          <RichTooltip layout="contents"
                            title={watcherPickerOpen
                              ? (isTH ? "ปิดรายชื่อสมาชิก" : "Close member list")
                              : (isTH ? "เพิ่มผู้ติดตาม" : "Add watchers")}
                            description={isTH ? "เลือกสมาชิกในโครงการหรือพิมพ์ชื่อเองเพื่อติดตามประเด็นนี้" : "Pick a project member or type a name to watch this issue."}
                            hint={isTH ? "รายการเปิดแบบลอย จึงไม่ดันภาพ Before/After ลง" : "The list floats, so it never pushes the Before/After images down."}>
                            <button
                              type="button"
                              onClick={() => setWatcherPickerOpen((prev) => !prev)}
                              aria-expanded={watcherPickerOpen}
                              aria-label={isTH ? "เพิ่มผู้ติดตาม" : "Add watchers"}
                              className={watcherPickerOpen
                                ? "inline-flex h-[22px] shrink-0 cursor-pointer items-center justify-center rounded-full border border-bim-brand bg-bim-brandSoft px-1.5 text-bim-brandDark transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                : "inline-flex h-[22px] shrink-0 cursor-pointer items-center justify-center rounded-full border border-bim-lineStrong bg-bim-surface px-1.5 text-bim-ink2 transition-colors hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"}
                            >
                              <UserPlus size={11} strokeWidth={2.2} />
                            </button>
                          </RichTooltip>
                        )}
                      </div>
                      {canEditParticipants && watcherPickerOpen && (
                        <div className="absolute right-0 top-full z-30 mt-1 w-64 space-y-1.5 rounded-lg border border-bim-lineStrong bg-bim-surface p-2 shadow-lg">
                          <div className="flex items-center justify-between gap-1 border-b border-bim-line pb-1">
                            <span className="text-[10.5px] font-bold text-bim-ink">
                              {isTH ? "ผู้ติดตาม" : "Watchers"} <span className="tabular-nums text-bim-ink3">({currentWatchers.length})</span>
                            </span>
                            <div className="flex shrink-0 items-center gap-1">
                              {currentWatchers.length > 0 && (
                                <RichTooltip layout="contents"
                                  title={isTH ? "ล้างผู้ติดตามทั้งหมด" : "Clear all watchers"}
                                  description={isTH ? "เอาผู้ติดตามออกทั้งหมด (ซิงก์ไปยัง Navisworks/Revit ด้วย)" : "Remove every watcher (also synced to Navisworks/Revit)."}
                                  hint={isTH ? "ย้อนกลับได้โดยเพิ่มชื่อใหม่" : "Re-add anyone to undo this."}>
                                  <button
                                    type="button"
                                    onClick={() => handleUpdateIssueParticipants(selectedIssue.id, { watchers: [] })}
                                    aria-label={isTH ? "ล้างผู้ติดตามทั้งหมด" : "Clear all watchers"}
                                    className="cursor-pointer text-[10px] font-bold text-bim-danger hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                  >
                                    {isTH ? "ล้างทั้งหมด" : "Clear all"}
                                  </button>
                                </RichTooltip>
                              )}
                              <RichTooltip layout="contents"
                                title={isTH ? "ปิดรายชื่อ" : "Close"}
                                description={isTH ? "ปิดหน้าต่างเลือกผู้ติดตาม" : "Close the watcher picker."}
                                hint={isTH ? "กด Escape ก็ปิดได้" : "Escape also closes it."}>
                                <button
                                  type="button"
                                  onClick={() => setWatcherPickerOpen(false)}
                                  aria-label={isTH ? "ปิดรายชื่อผู้ติดตาม" : "Close watcher picker"}
                                  className="inline-flex h-5 w-5 cursor-pointer items-center justify-center rounded-full text-bim-ink3 transition-colors hover:bg-bim-neutralSoft hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                >
                                  <X size={11} strokeWidth={2.5} />
                                </button>
                              </RichTooltip>
                            </div>
                          </div>
                          {memberPickerOptions.length > 0 && (
                            <div className="flex max-h-36 flex-wrap items-start gap-1 overflow-y-auto">
                              {memberPickerOptions.map((opt) => {
                                const included = currentWatchers.some(
                                  (w) => memberKey(w) === memberKey(opt.value)
                                );
                                return (
                                  <RichTooltip layout="contents" key={opt.value}
                                    title={opt.badge ? `${opt.label} (${opt.badge})` : opt.label}
                                    description={included
                                      ? (isTH ? "กดเพื่อเลิกติดตามประเด็นนี้" : "Click to stop watching this issue.")
                                      : (isTH ? "กดเพื่อเพิ่มเป็นผู้ติดตาม" : "Click to add as a watcher.")}
                                    hint={isTH ? "บันทึกขึ้น Cloud อัตโนมัติ" : "Saved to Cloud automatically."}>
                                    <button
                                      type="button"
                                      onClick={() => toggleWatcher(opt.value)}
                                      aria-pressed={included}
                                      aria-label={opt.label}
                                      className={included
                                        ? "inline-flex cursor-pointer items-center gap-1 rounded-full border border-bim-brand bg-bim-brandSoft px-1.5 py-0.5 text-[10px] font-bold text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                                        : "inline-flex cursor-pointer items-center gap-1 rounded-full border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10px] font-semibold text-bim-ink2 transition-colors hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"}
                                    >
                                      {included && <Check size={11} strokeWidth={2.5} />}
                                      <span className="max-w-[110px] truncate">{opt.label}</span>
                                    </button>
                                  </RichTooltip>
                                );
                              })}
                            </div>
                          )}
                          <div className="flex items-center gap-1">
                            <input
                              type="text"
                              value={watcherInput}
                              onChange={(e) => setWatcherInput(e.target.value)}
                              onKeyDown={(e) => {
                                if (e.key === "Enter") {
                                  e.preventDefault();
                                  addWatcherFromInput();
                                }
                              }}
                              placeholder={isTH ? "พิมพ์ชื่อผู้ติดตาม" : "Type a watcher name"}
                              aria-label={isTH ? "ชื่อผู้ติดตามใหม่" : "New watcher name"}
                              className="h-7 min-w-0 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] text-bim-ink focus:border-bim-brand focus:outline-none"
                            />
                            <RichTooltip layout="contents"
                              title={isTH ? "เพิ่มชื่อนี้เป็นผู้ติดตาม" : "Add this name"}
                              description={isTH ? "ใช้เมื่อผู้ติดตามไม่อยู่ในรายชื่อสมาชิกโครงการ" : "Use this when the watcher is not in the project member list."}
                              hint={isTH ? "กด Enter ก็เพิ่มได้" : "Enter also adds it."}>
                              <button
                                type="button"
                                onClick={addWatcherFromInput}
                                aria-label={isTH ? "เพิ่มผู้ติดตาม" : "Add watcher"}
                                className="inline-flex h-7 shrink-0 cursor-pointer items-center gap-0.5 rounded border border-bim-brand bg-bim-brandSoft px-1.5 text-[10px] font-bold text-bim-brandDark transition-colors hover:bg-bim-brand hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                              >
                                <Plus size={11} strokeWidth={2.4} />
                                {isTH ? "เพิ่ม" : "Add"}
                              </button>
                            </RichTooltip>
                          </div>
                        </div>
                      )}
                    </div>
                  </div>

                  {(() => {
                    const canChangeStatus = canChangeIssueStatusOnWeb({
                      issue: selectedIssue,
                      isReadOnly: effectiveReadOnly,
                      isAdmin: isProjectAdmin,
                      userTokens: userIdentityTokens,
                    });
                    return (
                      <>
                        <ElementRefsCard
                          lang={lang}
                          issueKey={selectedIssue.id}
                          elementRefs={selectedIssue.elementRefs}
                          onFocusElement={(elementId, modelName, ref) => {
                            if (!isDesktop) openMobileTab("3d");
                            setFocusElementRequest((prev) => ({
                              elementId,
                              modelName,
                              idKind: ref.idKind,
                              ifcGlobalId: ref.ifcGlobalId,
                              seq: (prev?.seq ?? 0) + 1,
                            }));
                          }}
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
                            onCaptureAfter={
                              canAttachReply
                                ? () =>
                                    isDesktop
                                      ? dispatchViewportCommand(selectedIssue.id, "captureAfter")
                                      : showIssueInViewport(selectedIssue.id, "captureAfter")
                                : undefined
                            }
                            onSetImageRole={(imgId, role) => canAttachReply && handleSetImageRole(selectedIssue.id, imgId, role)}
                            onDeleteImage={(imgId) => canAttachReply && handleDeleteImage(selectedIssue.id, imgId)}
                            onApproveClose={() => canChangeStatus && handleApproveClose(selectedIssue.id)}
                            lang={lang}
                            accessToken={isReadOnly ? null : authAccessToken}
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
        </WorkspaceSidebar>
      </div>
      {!reviewing && (
        <nav aria-label={isTH ? "มุมมองประเด็นและโมเดล" : "Issue and model views"}
          className="z-30 shrink-0 border-t border-bim-lineStrong bg-white/95 pb-[env(safe-area-inset-bottom)] backdrop-blur-md lg:hidden">
          <div className="grid h-[54px] grid-cols-3 gap-1.5 px-2 py-1">
            {MOBILE_WORKSPACE_TABS.map((tab) => {
              const { icon: Icon, label, panelId } = mobileTabInfo[tab];
              const active = mobileTab === tab;
              return (
                <RichTooltip key={tab} layout="contents" side="top" align="center" title={label}
                  description={isTH ? "สลับแผงที่แสดงใน Workspace" : "Switch the panel shown in the workspace."}
                  hint={isTH ? "โมเดลจะเก็บมุมกล้องไว้ขณะสลับแผง" : "The model keeps its camera when you switch panels."}>
                  <button id={`${sidebarId}-tab-${tab}`} type="button" aria-controls={panelId} aria-current={active || undefined}
                    onClick={() => setMobileTab(tab)}
                    className={`flex min-w-0 cursor-pointer flex-col items-center justify-center gap-0.5 rounded-lg border px-1 text-[11px] transition-colors motion-reduce:transition-none focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${active
                      ? "border-sky-200 bg-bim-brandSoft font-bold text-bim-brandDark"
                      : "border-transparent font-semibold text-bim-ink3 hover:bg-bim-surfaceAlt hover:text-bim-ink"}`}>
                    <span className="flex items-center gap-1">
                      <Icon size={16} strokeWidth={1.85} aria-hidden />
                      {tab === "list" && (
                        <span className="rounded-full bg-bim-surfaceAlt px-1.5 font-mono text-[10px] font-bold tabular-nums text-bim-ink2">{visibleIssues.length}</span>
                      )}
                      {tab === "detail" && selectedIssue && (
                        <>
                          <span className="size-1.5 rounded-full bg-bim-brand" aria-hidden />
                          <span className="sr-only">{isTH ? "เลือกประเด็นแล้ว" : "Issue selected"}</span>
                        </>
                      )}
                    </span>
                    <span>{label}</span>
                  </button>
                </RichTooltip>
              );
            })}
          </div>
        </nav>
      )}
      {cardContextMenu &&
        activeProject &&
        activeBuilding &&
        (() => {
          const ctxIssue = issues.find((i) => i.id === cardContextMenu.issueId);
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
                showIssueInViewport(ctxIssue.id, "focus");
              }}
              onNavisCamera={() => {
                showIssueInViewport(ctxIssue.id, "navisCam");
              }}
              onIsolateDim={() => {
                showIssueInViewport(ctxIssue.id, "isolateDim");
              }}
              onSectionBox3m={() => {
                showIssueInViewport(ctxIssue.id, "section3m");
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
                showIssueInViewport(ctxIssue.id, "captureAfter");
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
          const galIssue = issues.find((i) => i.id === quickGallery.issueId);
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
                  <IssueMediaImage
                    lang={lang}
                    accessToken={isReadOnly ? null : authAccessToken}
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
