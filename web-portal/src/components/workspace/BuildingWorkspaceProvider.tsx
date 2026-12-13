"use client";
import { mergeSourceHistory } from "@/lib/issue-snapshot-merge";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { type ParsedBimsyncPackage } from "@/lib/bimsync-parser";
import type { IfcPreflightResult } from "@/lib/ifc-preflight";
import {
  applyBatchModelRemovalResult,
  deleteCloudModelBatch,
  deleteCloudModelEntry,
} from "@/lib/cloud-model-delete";
import { uploadFileToPresignedUrl, type CloudUploadProgress } from "@/lib/r2-client-upload";
import type { ViewportCommandAction } from "@/components/TrackAViewport";
import {
  canAttachOrReplyOnWeb,
  canChangeIssueStatusOnWeb,
  canDeleteIssueOnWeb,
  canEditIssueDetailsOnWeb,
  canToggleIssuePublishOnWeb,
  canEditIssueParticipantsOnWeb,
  isIssueOverdue,
  normalizeWatcherList,
  resolveIssueIdFromQuery,
  resolveIssueParticipantRole
} from "@/lib/issue-permissions";
import { applyIssueEditDraft, resolveClosedAuditPatch, type IssueEditDraft } from "@/lib/issue-edit";
import {
  DEFAULT_ISSUE_SORT,
  sortIssuesDirectional,
  type IssueSortState
} from "@/lib/issue-sort";
import { matchesStatusFilter } from "@/lib/issue-status-filter";
import type {
  BimIssueModel, BuildingWorkspace,
  FederatedModelEntry, IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  ImageRole,
  IssuePriority,
  IssueStatus,
  IssueTimelineEntry
} from "@/lib/types";

import { buildBuildingTabUrl } from "@/lib/portal-routes";
import { dedupeBuildingFloors, usePortal } from "@/components/portal/PortalProvider";

function newIssueEditTimelineId(): string {
  return globalThis.crypto?.randomUUID?.() ?? `tl-edit-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

function useBuildingState() {
  const {
    router,
    search,
    isReadOnly,
    linkContext,
    routeTab,
    openBuildingTab,
    authUser,
    authAccessTokenRef,
    authFetch,
    reAuthModalOpen,
    reAuthResumeNonce,
    issueLoadStates,
    setSyncError,
    showActionToast,
    activeProject,
    effectiveCanManageBuildings,
    effectiveReadOnly,
    isProjectAdmin,
    userIdentityTokens,
    actorIdentityTokens,
    activeBuilding,
    floors,
    issues,
    federatedModels,
    lastSync,
    isImported,
    teamMembers,
    isTH,
    updateProject,
    updateBuilding,
    mergeImportedIssues,
    pushWebUpdatesToCloud,
    queueDebouncedWebPush,
    getIssueForEdit,
    persistProjectToCloud,
    persistBuildingToCloud,
    supabaseReady,
    guestToken,
    pullCloudUpdatesNow,
    pullCloudModelsNow,
  } = usePortal();
  // The catalog owns issue cache writes so an in-flight sync can finish after navigation.
  // This building owns when its polling starts and stops.
  const pullRef = useRef(pullCloudUpdatesNow);
  const pullModelsRef = useRef(pullCloudModelsNow);
  useEffect(() => {
    pullRef.current = pullCloudUpdatesNow;
    pullModelsRef.current = pullCloudModelsNow;
  }, [pullCloudUpdatesNow, pullCloudModelsNow]);

  useEffect(() => {
    if (guestToken || !activeProject?.id || !activeBuilding?.id || reAuthModalOpen) return;
    const pull = () => {
      void pullRef.current({ silent: true });
      void pullModelsRef.current();
    };
    pull();
    const timer = window.setInterval(() => {
      if (document.visibilityState === "visible") pull();
    }, 15_000);
    return () => window.clearInterval(timer);
  }, [activeProject?.id, activeBuilding?.id, guestToken, reAuthModalOpen, reAuthResumeNonce]);

  const [floorId, setFloorId] = useState<string>("__all__");
  const [publicationFilter, setPublicationFilter] = useState<"all" | "published" | "draft">("all");
  const [lifecycleBusy, setLifecycleBusy] = useState(false);
  const lifecycleInFlight = useRef(false);
  const removingModelIdsRef = useRef<Set<string>>(new Set());
  const [selectedIssueId, rememberIssueId] = useState("");
  const [clearedQueryIssue, setClearedQueryIssue] = useState<string | null>(null);
  const queryIssue = routeTab === "3d" ? resolveIssueIdFromQuery(issues, search.get("issue")) : null;
  const effectiveQueryIssue =
    queryIssue && queryIssue !== clearedQueryIssue ? queryIssue : null;
  const activeIssueId = effectiveQueryIssue ?? selectedIssueId;

  useEffect(() => {
    if (!queryIssue) {
      setClearedQueryIssue(null);
      return;
    }
    if (queryIssue !== clearedQueryIssue) {
      setClearedQueryIssue(null);
      rememberIssueId(queryIssue);
    }
  }, [queryIssue, clearedQueryIssue]);

  const setSelectedIssueId = useCallback(
    (issueId: string) => {
      rememberIssueId(issueId);
      if (!issueId) {
        if (queryIssue) setClearedQueryIssue(queryIssue);
        if (routeTab === "3d" && activeProject && activeBuilding && search.get("issue")) {
          router.replace(
            buildBuildingTabUrl(activeProject.id, activeBuilding.id, "3d", {
              ...linkContext,
              issue: undefined,
            }),
            { scroll: false }
          );
        }
        return;
      }
      setClearedQueryIssue(null);
      if (routeTab !== "3d" || !activeProject || !activeBuilding) return;
      const issue = issues.find((item) => item.id === issueId);
      if (issue && queryIssue !== issue.id) {
        router.replace(buildBuildingTabUrl(activeProject.id, activeBuilding.id, "3d", {
          ...linkContext,
          issue: issue.displayId || issue.id,
        }), { scroll: false });
      }
    },
    [routeTab, activeProject, activeBuilding, issues, queryIssue, router, linkContext, search]
  );

  const [searchQuery, setSearchQuery] = useState("");
  // Multi-select status filter: empty array = every status (no filter).
  const [statusFilters, setStatusFilters] = useState<IssueStatus[]>([]);

  useEffect(() => {
    if (isProjectAdmin) return;
    setStatusFilters((prev) => (prev.includes("Closed") ? prev.filter((st) => st !== "Closed") : prev));
  }, [isProjectAdmin]);
  const [quickView, setQuickView] = useState<"all" | "my_issues" | "watching" | "overdue">("all");
  const [assigneeFilter, setAssigneeFilter] = useState<string>("ALL");
  const [priorityFilter, setPriorityFilter] = useState<"ALL" | IssuePriority>("ALL");
  const [rootCauseFilter, setRootCauseFilter] = useState<string>("ALL");
  const [issueSort, setIssueSort] = useState<IssueSortState>(DEFAULT_ISSUE_SORT);
  const [focusElementRequest, setFocusElementRequest] = useState<{
    elementId: number;
    modelName?: string;
    idKind?: "revit" | "ifcExpress";
    ifcGlobalId?: string;
    seq: number;
  } | null>(null);
  const [cardContextMenu, setCardContextMenu] = useState<{
    issueId: string;
    x: number;
    y: number;
  } | null>(null);
  const [viewportCommand, setViewportCommand] = useState<{
    action: ViewportCommandAction;
    issueId: string;
    seq: number;
  } | null>(null);

  const [quickGallery, setQuickGallery] = useState<{
    issueId: string;
    index: number;
  } | null>(null);

  const importedLevels = useMemo(() => {
    const counts = new Map<string, number>();
    for (const iss of issues) {
      const lvl = iss.level?.trim() || "(No Level)";
      counts.set(lvl, (counts.get(lvl) ?? 0) + 1);
    }
    return Array.from(counts.entries()).sort((a, b) => a[0].localeCompare(b[0]));
  }, [issues]);

  const importedLevelSet = useMemo(
    () => new Set(importedLevels.map(([lvl]) => lvl)),
    [importedLevels]
  );

  const assigneeOptions = useMemo(() => {
    const names = new Set<string>();
    for (const iss of issues) {
      const a = iss.assignee?.trim();
      if (a) names.add(a);
    }
    return Array.from(names).sort((a, b) => a.localeCompare(b));
  }, [issues]);

  const rootCauseOptions = useMemo(() => {
    const set = new Set<string>();
    for (const iss of issues) {
      const rc = iss.rootCause?.trim();
      if (rc) set.add(rc);
    }
    return Array.from(set).sort((a, b) => a.localeCompare(b));
  }, [issues]);

  const matchesIssueFloorScope = useCallback(
    (i: BimIssueModel) => {
      if (floorId === "__all__") return true;
      if (isImported || importedLevelSet.has(floorId)) {
        const issLevel = i.level?.trim() || "(No Level)";
        return issLevel === floorId;
      }
      return !(i.floorId && i.floorId !== floorId);
    },
    [floorId, isImported, importedLevelSet]
  );

  const matchesQuickView = useCallback(
    (i: BimIssueModel) => {
      if (quickView === "my_issues") return resolveIssueParticipantRole(i, userIdentityTokens) === "Assignee";
      if (quickView === "watching") return resolveIssueParticipantRole(i, userIdentityTokens) === "Watcher";
      if (quickView === "overdue") return isIssueOverdue(i);
      return true;
    },
    [quickView, userIdentityTokens]
  );

  const quickViewCounts = useMemo(() => {
    let all = 0;
    let myIssues = 0;
    let watching = 0;
    let overdue = 0;
    for (const iss of issues) {
      if (!matchesIssueFloorScope(iss)) continue;
      all++;
      const role = resolveIssueParticipantRole(iss, userIdentityTokens);
      if (role === "Assignee") myIssues++;
      if (role === "Watcher") watching++;
      if (isIssueOverdue(iss)) overdue++;
    }
    return { all, myIssues, watching, overdue };
  }, [issues, matchesIssueFloorScope, userIdentityTokens]);

  const statusCounts = useMemo(() => {
    const counts: Record<"ALL" | IssueStatus, number> = {
      ALL: 0,
      Open: 0,
      InProgress: 0,
      Pending: 0,
      InReview: 0,
      Closed: 0,
    };
    for (const iss of issues) {
      if (!matchesIssueFloorScope(iss) || !matchesQuickView(iss)) continue;
      counts.ALL++;
      if (iss.status in counts) {
        counts[iss.status]++;
      }
    }
    return counts;
  }, [issues, matchesIssueFloorScope, matchesQuickView]);

  const floorFilterOptions = useMemo(() => {
    if (isImported || floors.length === 0) {
      return [
        {
          value: "__all__",
          label: isTH ? `ทุกชั้น (${issues.length})` : `All Levels (${issues.length})`,
        },
        ...importedLevels.map(([lvl, cnt]) => ({
          value: lvl,
          label: `${lvl} (${cnt})`,
        })),
      ];
    }
    const seenIds = new Set<string>();
    const uniqueFloors = floors.filter((fl) => {
      if (!fl.id || seenIds.has(fl.id)) return false;
      seenIds.add(fl.id);
      return true;
    });
    return [
      {
        value: "__all__",
        label: isTH ? `ทุกชั้น (${issues.length})` : `All Floors (${issues.length})`,
      },
      ...uniqueFloors.map((fl) => ({
        value: fl.id,
        label: `${fl.floorCode} · ${fl.floorName}`,
      })),
    ];
  }, [isImported, floors, importedLevels, issues.length, isTH]);

  const activeFloorFilterLabel = useMemo(() => {
    if (floorId === "__all__") return "";
    return floorFilterOptions.find((opt) => opt.value === floorId)?.label ?? floorId;
  }, [floorId, floorFilterOptions]);

  const activeIssueFilterCount = [
    floorId !== "__all__",
    publicationFilter !== "all",
    quickView !== "all",
    statusFilters.length > 0,
    assigneeFilter !== "ALL",
    priorityFilter !== "ALL",
    rootCauseFilter !== "ALL",
    searchQuery.trim() !== "",
  ].filter(Boolean).length;

  const handleResetIssueFilters = useCallback(() => {
    setFloorId("__all__");
    setPublicationFilter("all");
    setSearchQuery("");
    setQuickView("all");
    setStatusFilters([]);
    setAssigneeFilter("ALL");
    setPriorityFilter("ALL");
    setRootCauseFilter("ALL");
  }, []);

  const visibleIssues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    const filtered = issues.filter((i) => {
      if (!matchesIssueFloorScope(i) || !matchesQuickView(i)) return false;
      if (publicationFilter !== "all" && (i.isPublished === false) !== (publicationFilter === "draft")) return false;
      if (!matchesStatusFilter(statusFilters, i.status)) return false;
      if (assigneeFilter !== "ALL" && (i.assignee?.trim() || "Unassigned") !== assigneeFilter) return false;
      if (priorityFilter !== "ALL" && i.priority !== priorityFilter) return false;
      if (rootCauseFilter !== "ALL" && (i.rootCause?.trim() || "") !== rootCauseFilter) return false;
      if (q) {
        const hay = `${i.displayId} ${i.title} ${i.assignee} ${i.level} ${i.location} ${i.rootCause} ${i.elementRefs
          .map((e) => `${e.elementId} ${e.model}`)
          .join(" ")}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
    return sortIssuesDirectional(filtered, issueSort);
  }, [
    issues,
    matchesIssueFloorScope,
    matchesQuickView,
    publicationFilter,
    statusFilters,
    assigneeFilter,
    priorityFilter,
    rootCauseFilter,
    issueSort,
    searchQuery,
  ]);

  const selectedIssue = activeIssueId ? (issues.find((i) => i.id === activeIssueId) ?? null) : null;
  const issueLoadState = activeBuilding ? issueLoadStates[activeBuilding.id] : undefined;
  const issueListLoading = issues.length === 0 && !issueLoadState;


  useEffect(() => {
    if (!quickGallery) return;
    const onKey = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") {
        setQuickGallery(null);
      } else if (ev.key === "ArrowLeft") {
        setQuickGallery((prev) => (prev ? { ...prev, index: prev.index - 1 } : null));
      } else if (ev.key === "ArrowRight") {
        setQuickGallery((prev) => (prev ? { ...prev, index: prev.index + 1 } : null));
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [quickGallery]);


  const dispatchViewportCommand = useCallback(
    (issueId: string, action: ViewportCommandAction) => {
      setSelectedIssueId(issueId);
      setViewportCommand((prev) => ({
        action,
        issueId,
        seq: (prev?.seq ?? 0) + 1,
      }));
    },
    [setSelectedIssueId]
  );

  const handleAttachAfter = (issueId: string, dataUrl?: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const newImgId = globalThis.crypto?.randomUUID?.() ?? `after-${Date.now()}`;
    const updatedImages = [
      {
        id: newImgId,
        imageRole: "After" as const,
        displayOrder: 0,
        createdAtUtc: nowUtc,
        dataUrl,
        caption: isTH ? "อัปโหลดภาพ After จาก Web Portal / 3D ✓" : "Attached After snapshot ✓",
      },
      ...target.images.map((im) => ({ ...im, displayOrder: im.displayOrder + 1 })),
    ];
    const editedIssue: BimIssueModel = {
      ...target,
      images: updatedImages,
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [
        {
          id: newIssueEditTimelineId(),
          kind: "Updated" as const,
          category: "MEDIA" as const,
          actor: actorName,
          occurredAtUtc: nowUtc,
          fieldName: "Images",
        },
        ...target.timeline,
      ],
    };
    const nextIssues = activeBuilding.issues.map((iss) => (iss.id === issueId ? editedIssue : iss));
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) => (iss.id === issueId ? editedIssue : iss)),
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target.displayId || issueId}: Attached After snapshot (${actorName})`,
      { changedIssueId: issueId, includeExistingImages: true }
    );
  };

  const lifecyclePermissions = { isReadOnly: effectiveReadOnly, isAdmin: isProjectAdmin, userTokens: actorIdentityTokens };
  const canDeleteIssue = (issue: BimIssueModel | null) => canDeleteIssueOnWeb({ issue, ...lifecyclePermissions });
  const canToggleIssuePublish = (issue: BimIssueModel | null) => canToggleIssuePublishOnWeb({ issue, ...lifecyclePermissions });
  const canEditIssueDetails = (issue: BimIssueModel | null) =>
    canEditIssueDetailsOnWeb({
      issue,
      isReadOnly: effectiveReadOnly,
      isAdmin: isProjectAdmin,
      userTokens: userIdentityTokens,
    });

  const handleToggleIssuePublish = async (issueId: string) => {
    if (!activeProject || !activeBuilding || lifecycleInFlight.current) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (!target || !canToggleIssuePublish(target)) return;

    const isPublished = target.isPublished === false;
    const now = new Date().toISOString();
    const actor = authUser?.displayName || authUser?.email || "Modeler";
    const edited: BimIssueModel = {
      ...target, isPublished, updatedAtUtc: now, updatedBy: actor,
      timeline: [{
        id: newIssueEditTimelineId(), kind: "Updated", category: "UPDATE", actor, occurredAtUtc: now,
        fieldName: "IsPublished", previousValue: isPublished ? "Draft" : "Published", newValue: isPublished ? "Published" : "Draft",
      }, ...target.timeline],
    };
    const nextIssues = activeBuilding.issues.map((issue) => issue.id === issueId ? edited : issue);
    lifecycleInFlight.current = true;
    setLifecycleBusy(true);
    updateBuilding(activeProject.id, activeBuilding.id, (building) => ({
      ...building, issues: building.issues.map((issue) => issue.id === issueId ? edited : issue),
    }));
    try {
      await pushWebUpdatesToCloud(activeProject, { ...activeBuilding, issues: nextIssues },
        `${target.displayId}: ${isPublished ? "Published" : "Set as draft"}`,
        { changedIssueIds: [issueId], throwOnError: true });
    } catch {
      updateBuilding(activeProject.id, activeBuilding.id, (building) => ({
        ...building, issues: building.issues.map((issue) => issue === edited ? target : issue),
      }));
      showActionToast(isTH ? "เปลี่ยนสถานะการเผยแพร่ไม่สำเร็จ" : "Could not change issue publication.");
    } finally {
      lifecycleInFlight.current = false;
      setLifecycleBusy(false);
    }
  };

  const handleDeleteIssue = async (issueId: string) => {
    if (!activeProject || !activeBuilding || lifecycleInFlight.current) return;
    const issue = getIssueForEdit(activeBuilding, issueId);
    if (!issue || !canDeleteIssue(issue)) return;
    const deletion = { issueId, deletedAtUtc: new Date().toISOString(), deletedBy: authUser?.displayName || authUser?.email || "Modeler" };
    lifecycleInFlight.current = true;
    setLifecycleBusy(true);
    try {
      await pushWebUpdatesToCloud(activeProject, activeBuilding, `${issue.displayId}: Deleted`, {
        deletion,
        deletedSource: issue.sourceType && issue.sourceReference
          ? { ...deletion, sourceType: issue.sourceType, sourceReference: issue.sourceReference }
          : undefined,
        throwOnError: true,
      });
      showActionToast(isTH ? "ลบประเด็นแล้ว" : "Issue deleted.");
    } catch {
      showActionToast(isTH ? "ลบประเด็นไม่สำเร็จ" : "Could not delete the issue.");
    } finally {
      lifecycleInFlight.current = false;
      setLifecycleBusy(false);
    }
  };

  const handleChangeIssueStatus = (issueId: string, nextStatus: IssueStatus) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      target.status === nextStatus ||
      !canChangeIssueStatusOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const closedPatch = resolveClosedAuditPatch(target, nextStatus, actorName, nowUtc);
    const edited: BimIssueModel = {
      ...target,
      status: nextStatus,
      ...closedPatch,
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [
        {
          id: newIssueEditTimelineId(),
          kind: "StatusChanged",
          category: "STATUS",
          actor: actorName,
          occurredAtUtc: nowUtc,
          previousValue: target.status,
          newValue: nextStatus,
        },
        ...target.timeline,
      ],
    };
    queueDebouncedWebPush(
      activeProject,
      { ...activeBuilding, issues: activeBuilding.issues.map((issue) => issue.id === issueId ? edited : issue) },
      `${target.displayId || issueId}: Status ${target.status} -> ${nextStatus} (${actorName})`,
      issueId
    );
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((issue) => issue.id === issueId ? edited : issue),
    }));
  };

  /**
   * Reassign an issue and/or rewrite its watcher list (Web Portal parity with the
   * Navisworks/Revit participant editors). Every accepted change lands as an
   * `UPDATE` timeline entry (`fieldName: "Assignee"` / `"Watchers"`) so
   * `team-notifications.ts` can notify the new assignee. Rapid edits share one
   * Cloud delta for the building, which Desktop picks up through `.bimsync`.
   */
  const handleUpdateIssueParticipants = (
    issueId: string,
    patch: { assignee?: string; watchers?: string[] }
  ) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      !canEditIssueParticipantsOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }

    const nextAssignee = patch.assignee !== undefined ? patch.assignee.trim() : (target.assignee || "").trim();
    const prevAssignee = (target.assignee || "").trim();
    const nextWatchers = patch.watchers !== undefined ? normalizeWatcherList(patch.watchers) : normalizeWatcherList(target.watchers);
    const prevWatchers = normalizeWatcherList(target.watchers);
    const assigneeChanged = nextAssignee !== prevAssignee;
    const watchersChanged =
      nextWatchers.length !== prevWatchers.length || nextWatchers.some((w, i) => w !== prevWatchers[i]);
    if (!assigneeChanged && !watchersChanged) return;

    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const addedEntries: IssueTimelineEntry[] = [];
    if (assigneeChanged) {
      addedEntries.push({
        id: newIssueEditTimelineId(),
        kind: "Updated",
        category: "UPDATE",
        actor: actorName,
        occurredAtUtc: nowUtc,
        fieldName: "Assignee",
        previousValue: prevAssignee || "Unassigned",
        newValue: nextAssignee || "Unassigned",
      });
    }
    if (watchersChanged) {
      addedEntries.push({
        id: newIssueEditTimelineId(),
        kind: "Updated",
        category: "UPDATE",
        actor: actorName,
        occurredAtUtc: nowUtc,
        fieldName: "Watchers",
        previousValue: prevWatchers.join(", ") || "—",
        newValue: nextWatchers.join(", ") || "—",
      });
    }

    const edited: BimIssueModel = {
      ...target,
      assignee: nextAssignee,
      watchers: nextWatchers,
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [...addedEntries, ...target.timeline],
    };
    queueDebouncedWebPush(
      activeProject,
      { ...activeBuilding, issues: activeBuilding.issues.map((issue) => issue.id === issueId ? edited : issue) },
      `${target.displayId || issueId}: Participants updated (${actorName})`,
      issueId
    );
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((issue) => issue.id === issueId ? edited : issue),
    }));
    showActionToast(
      isTH
        ? `อัปเดตผู้รับผิดชอบ/ผู้ติดตามของ ${target.displayId || issueId} แล้ว`
        : `Updated assignee/watchers for ${target.displayId || issueId}`
    );
  };

  const handleUpdateIssueDetails = (
    issueId: string,
    editDraft: IssueEditDraft,
    baseIssue?: BimIssueModel,
    touchedCustomFieldIds?: string[],
  ): { ok: boolean; error?: string } => {
    if (!activeProject || !activeBuilding) {
      const error = isTH
        ? "ไม่สามารถบันทึกได้: ไม่พบอาคารที่ใช้งานอยู่"
        : "Cannot save: no active building selected.";
      showActionToast(error);
      return { ok: false, error };
    }
    const target = getIssueForEdit(activeBuilding, issueId);
    if (!target) {
      const error = isTH
        ? "ไม่สามารถบันทึกได้: ประเด็นนี้ถูกลบหรือไม่พบในระบบแล้ว"
        : "Cannot save: this issue was deleted or is no longer available.";
      showActionToast(error);
      return { ok: false, error };
    }
    if (!canEditIssueDetails(target)) {
      const error = isTH
        ? "ไม่สามารถบันทึกได้: สิทธิ์การแก้ไขของคุณเปลี่ยนไปแล้ว (ถูกโอนผู้รับผิดชอบหรือเป็นโหมดอ่านอย่างเดียว)"
        : "Cannot save: your edit permission changed (reassigned or read-only).";
      showActionToast(error);
      return { ok: false, error };
    }

    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const { changedFields, updatedIssue } = applyIssueEditDraft(target, editDraft, {
      actor: actorName,
      nowUtc,
      allowPublishToggle: canToggleIssuePublish(target),
      baseIssue,
      customFieldDefinitions: activeBuilding.lastSync?.customFields,
      touchedCustomFieldIds,
      newTimelineId: newIssueEditTimelineId,
    });
    if (changedFields.length === 0) {
      showActionToast(
        isTH
          ? "ข้อมูลล่าสุดตรงกับค่าที่แก้ไขแล้ว"
          : "Already up to date — latest issue matches your edits."
      );
      return { ok: true };
    }

    queueDebouncedWebPush(
      activeProject,
      {
        ...activeBuilding,
        issues: activeBuilding.issues.map((issue) => (issue.id === issueId ? updatedIssue : issue)),
      },
      `${target.displayId || issueId}: Updated (${changedFields.join(", ")})`,
      issueId
    );
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((issue) => (issue.id === issueId ? updatedIssue : issue)),
    }));
    showActionToast(
      isTH
        ? `บันทึกการแก้ไข ${target.displayId || issueId} แล้ว (${changedFields.length} รายการ)`
        : `Updated ${target.displayId || issueId} (${changedFields.join(", ")})`
    );
    return { ok: true };
  };

  const handleApproveClose = (issueId: string) => {
    handleChangeIssueStatus(issueId, "Closed");
  };

  const handleSetImageRole = (issueId: string, imageId: string, role: ImageRole) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const updatedImages = target.images.map((im) => {
      if (im.id === imageId) return { ...im, imageRole: role };
      if (role !== "" && im.imageRole === role) return { ...im, imageRole: "" as ImageRole };
      return im;
    });
    const editedIssue: BimIssueModel = {
      ...target,
      images: updatedImages,
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [
        {
          id: newIssueEditTimelineId(),
          kind: "Updated" as const,
          category: "MEDIA" as const,
          actor: actorName,
          occurredAtUtc: nowUtc,
          fieldName: "ImageRole",
          newValue: role || "None",
        },
        ...target.timeline,
      ],
    };
    const nextIssues = activeBuilding.issues.map((iss) => (iss.id === issueId ? editedIssue : iss));
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) => (iss.id === issueId ? editedIssue : iss)),
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target.displayId || issueId}: Set image role ${role || "None"} (${actorName})`,
      { changedIssueId: issueId, includeExistingImages: true }
    );
  };

  const handleDeleteImage = (issueId: string, imageId: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const deletedSet = new Set(target.deletedImageIds ?? []);
    deletedSet.add(imageId);
    const editedIssue: BimIssueModel = {
      ...target,
      images: target.images.filter((im) => im.id !== imageId),
      deletedImageIds: Array.from(deletedSet),
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [
        {
          id: newIssueEditTimelineId(),
          kind: "Updated" as const,
          category: "MEDIA" as const,
          actor: actorName,
          occurredAtUtc: nowUtc,
          fieldName: "Images",
          previousValue: "1 photo",
          newValue: "Removed",
        },
        ...target.timeline,
      ],
    };
    const nextIssues = activeBuilding.issues.map((iss) => (iss.id === issueId ? editedIssue : iss));
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) => (iss.id === issueId ? editedIssue : iss)),
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target.displayId || issueId}: Removed photo (${actorName})`,
      { changedIssueId: issueId }
    );
  };

  const handlePostComment = (issueId: string, body: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = getIssueForEdit(activeBuilding, issueId);
    if (
      !target ||
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || authUser?.email || "Modeler";
    const nowUtc = new Date().toISOString();
    const editedIssue: BimIssueModel = {
      ...target,
      updatedAtUtc: nowUtc,
      updatedBy: actorName,
      timeline: [
        {
          id: newIssueEditTimelineId(),
          kind: "CommentAdded" as const,
          category: "COMMENT" as const,
          actor: actorName,
          occurredAtUtc: nowUtc,
          commentBody: body,
        },
        ...target.timeline,
      ],
    };
    const nextIssues = activeBuilding.issues.map((iss) => (iss.id === issueId ? editedIssue : iss));
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) => (iss.id === issueId ? editedIssue : iss)),
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target.displayId || issueId}: Comment by ${actorName}`,
      { changedIssueId: issueId }
    );
  };

  const handleIfcMetadataExtracted = (meta: {
    gridAxes: IfcGridAxisLine[];
    storeys: IfcStoreyInfo[];
  }) => {
    if (!activeProject || !activeBuilding) return;
    const nextGrids = meta.gridAxes.length > 0 ? meta.gridAxes : activeBuilding.ifcGridAxes;
    const nextStoreys = meta.storeys.length > 0 ? meta.storeys : activeBuilding.ifcStoreys;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      ifcGridAxes: nextGrids,
      ifcStoreys: nextStoreys,
    }));
    if (effectiveCanManageBuildings) {
      void persistBuildingToCloud(activeProject.id, activeBuilding.id, {
        ...(nextGrids ? { ifcGridAxes: nextGrids } : {}),
        ...(nextStoreys ? { ifcStoreys: nextStoreys } : {}),
      });
    }
  };

  const handleWizardUpdateStep1 = (patch: {
    buildingCode: string;
    buildingName: string;
    coordinateMode: "Shared" | "ProjectInternal";
    floorSourceMode: "auto_ifc" | "manual";
    step1Confirmed: boolean;
  }) => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const nextSetupState = {
      coordinateMode: patch.coordinateMode,
      floorSourceMode: patch.floorSourceMode,
      step1Confirmed: patch.step1Confirmed,
      bimsyncSkipped: activeBuilding.setupState?.bimsyncSkipped ?? false,
      launched: activeBuilding.setupState?.launched ?? false,
      completedAtUtc: activeBuilding.setupState?.completedAtUtc,
    };
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      buildingCode: patch.buildingCode,
      buildingName: patch.buildingName,
      floors:
        patch.floorSourceMode === "manual" && b.floors.length === 0
          ? [
            {
              id: `fl-${b.id}-1`,
              buildingId: b.id,
              floorCode: "L01",
              floorName: "Level 01",
              elevationMeters: 0,
              viewerTrack: "ifc_frag",
              modelAssetName: "",
              revision: 1,
            },
          ]
          : b.floors,
      setupState: nextSetupState,
    }));
    void persistBuildingToCloud(activeProject.id, activeBuilding.id, {
      buildingCode: patch.buildingCode,
      buildingName: patch.buildingName,
      setupState: nextSetupState,
    });
  };

  const handleWizardApplyIfcPreflight = async (
    res: IfcPreflightResult,
    floorSourceMode: "auto_ifc" | "manual",
    sourceFile?: File,
    onProgress?: (p: CloudUploadProgress) => void
  ) => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const pId = activeProject.id;
    const bId = activeBuilding.id;

    let committedCloudModel: {
      id?: string;
      storageKey: string;
      downloadUrl?: string;
      updatedAtUtc: string;
      versionTag: string;
      discipline?: string;
    } | null = null;

    if (sourceFile) {
      committedCloudModel = await handlePublishModelToCloudR2(
        sourceFile,
        {
          modelId: res.model.id,
          fileName: res.model.name,
          discipline: res.model.discipline,
          versionTag: res.model.versionTag,
          sourceKind: res.model.sourceKind === "bimfrag" ? "bimfrag" : "ifc",
          fileHash: res.model.fileHash,
        },
        { projectId: pId, buildingId: bId, onProgress }
      );
    }

    // Compute updated metadata deterministically for both state & Supabase persistence
    const existingGrids = activeBuilding.ifcGridAxes ?? [];
    const seenGridTags = new Set(existingGrids.map((g) => `${g.tag}|${g.p1.x},${g.p1.y}`));
    const mergedGrids = [
      ...existingGrids,
      ...res.gridAxes.filter((g) => !seenGridTags.has(`${g.tag}|${g.p1.x},${g.p1.y}`)),
    ];

    const existingStoreys = activeBuilding.ifcStoreys ?? [];
    const seenStoreyNames = new Set(existingStoreys.map((s) => s.name.toLowerCase()));
    const mergedStoreys = [
      ...existingStoreys,
      ...res.storeys.filter((s) => !seenStoreyNames.has(s.name.toLowerCase())),
    ].sort((a, z) => a.elevationMeters - z.elevationMeters);

    let nextBounds = activeBuilding.ifcBoundsMeters;
    if (res.boundsMeters) {
      nextBounds = nextBounds
        ? {
          minX: Math.min(nextBounds.minX, res.boundsMeters.minX),
          maxX: Math.max(nextBounds.maxX, res.boundsMeters.maxX),
          minY: Math.min(nextBounds.minY, res.boundsMeters.minY),
          maxY: Math.max(nextBounds.maxY, res.boundsMeters.maxY),
          minZ: Math.min(nextBounds.minZ, res.boundsMeters.minZ),
          maxZ: Math.max(nextBounds.maxZ, res.boundsMeters.maxZ),
        }
        : res.boundsMeters;
    }
    const nextMeshCount = (activeBuilding.ifcMeshCount ?? 0) + res.meshCount;

    const mergedModel: FederatedModelEntry = committedCloudModel
      ? {
        ...res.model,
        cloudId: committedCloudModel.id ?? res.model.cloudId,
        r2Key: committedCloudModel.storageKey,
        downloadUrl: committedCloudModel.downloadUrl,
        versionTag: committedCloudModel.versionTag ?? res.model.versionTag,
        discipline: committedCloudModel.discipline ?? res.model.discipline,
        updatedAtUtc: committedCloudModel.updatedAtUtc,
      }
      : res.model;

    updateBuilding(pId, bId, (b) => {
      const nextModels = [
        ...b.federatedModels.filter((m) => m.sourceKind !== "demo" && m.id !== mergedModel.id),
        mergedModel,
      ];

      let nextFloors = b.floors;
      if (floorSourceMode === "auto_ifc" && mergedStoreys.length > 0) {
        const preservedFloors = b.floors.filter(
          (f) => Boolean(f.planImageUrl) || b.rooms.some((r) => r.floorId === f.id)
        );
        const preservedNames = new Set(preservedFloors.map((f) => f.floorName.toLowerCase()));
        const generatedFromIfc = mergedStoreys
          .filter((st) => !preservedNames.has(st.name.toLowerCase()))
          .map((st, idx) => ({
            id: `fl-${b.id}-ifc-${idx}-${st.expressId || 0}`,
            buildingId: b.id,
            floorCode:
              st.name
                .replace(/[^A-Za-z0-9ก-ฮ]+/g, "")
                .slice(0, 8)
                .toUpperCase() || `L${String(idx + 1).padStart(2, "0")}`,
            floorName: st.name,
            elevationMeters: st.elevationMeters,
            viewerTrack: "ifc_frag" as const,
            modelAssetName: mergedModel.name,
          }));
        nextFloors = dedupeBuildingFloors([...preservedFloors, ...generatedFromIfc]);
      }
      if (nextFloors.length === 0) {
        nextFloors = [
          {
            id: `fl-${b.id}-fallback-1`,
            buildingId: b.id,
            floorCode: "L01",
            floorName: "Level 01",
            elevationMeters: 0,
            viewerTrack: "ifc_frag" as const,
            modelAssetName: mergedModel.name,
          },
        ];
      }

      return {
        ...b,
        federatedModels: nextModels,
        ifcGridAxes: mergedGrids,
        ifcStoreys: mergedStoreys,
        ifcBoundsMeters: nextBounds,
        ifcMeshCount: nextMeshCount,
        ifcUnitLabel: res.unitLabel,
        floors: nextFloors,
      };
    });

    const totalSize = sourceFile?.size ?? res.model.sizeBytes;
    onProgress?.({
      stage: "saving",
      loadedBytes: totalSize,
      totalBytes: totalSize,
      percent: 100,
    });
    await persistBuildingToCloud(pId, bId, {
      ifcGridAxes: mergedGrids,
      ifcStoreys: mergedStoreys,
      ifcBoundsMeters: nextBounds ?? null,
      ifcMeshCount: nextMeshCount,
      ifcUnitLabel: res.unitLabel,
    });
  };

  const handleWizardRemoveIfcModels = async (): Promise<boolean> => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return false;
    const pId = activeProject.id;
    const bId = activeBuilding.id;
    const existingModels = activeBuilding.federatedModels.filter((m) => m.sourceKind !== "demo");
    const hasCloudModels = existingModels.some((m) => Boolean(m.cloudId || m.r2Key));

    if (effectiveCanManageBuildings && hasCloudModels) {
      const tok = authAccessTokenRef.current;
      const authHdrs: Record<string, string> = tok ? { Authorization: `Bearer ${tok}` } : {};
      const batchResult = await deleteCloudModelBatch(existingModels, {
        projectId: pId,
        buildingId: bId,
        authHeaders: authHdrs,
        fetcher: (url, init) => authFetch(url, init, { mode: "interactive" }),
      });

      if (!batchResult.allSucceeded) {
        updateBuilding(pId, bId, (b) => applyBatchModelRemovalResult(b, batchResult));
        const firstErr = batchResult.failed[0]?.error || (isTH ? "เชื่อมต่อ Cloud ไม่สำเร็จ" : "Cloud error");
        const errMsg = isTH
          ? `ลบโมเดลบน Cloud ไม่สำเร็จ ${batchResult.failed.length}/${existingModels.length} ไฟล์ (${firstErr}) — ระบบคงโมเดลและข้อมูลกริดเดิมไว้`
          : `Failed to remove ${batchResult.failed.length}/${existingModels.length} model(s) on Cloud (${firstErr}). Remaining models and grid metadata were kept.`;
        setSyncError(errMsg);
        showActionToast(errMsg);
        return false;
      }
    }

    const metaSaved = await persistBuildingToCloud(pId, bId, {
      ifcGridAxes: [],
      ifcStoreys: [],
      ifcBoundsMeters: null,
      ifcMeshCount: 0,
      ifcUnitLabel: "",
    });
    if (!metaSaved) {
      // Cloud models were already deleted if any existed; strip deleted models locally but keep toast clear.
      updateBuilding(pId, bId, (b) => ({
        ...b,
        federatedModels: b.federatedModels.filter((m) => m.sourceKind === "demo"),
      }));
      const warnMsg = isTH
        ? "ลบไฟล์โมเดลแล้ว แต่ล้างข้อมูลกริด/ชั้นบน Cloud ไม่สำเร็จ"
        : "Deleted Cloud models, but failed to clear grid/storey metadata on Cloud.";
      showActionToast(warnMsg);
      return false;
    }

    updateBuilding(pId, bId, (b) => ({
      ...b,
      federatedModels: [],
      ifcGridAxes: [],
      ifcStoreys: [],
      ifcBoundsMeters: undefined,
      ifcMeshCount: 0,
      ifcUnitLabel: undefined,
    }));
    showActionToast(
      isTH ? "ล้างรายการโมเดลและข้อมูลกริดบน Cloud แล้ว" : "Cleared IFC models and grid metadata on Cloud"
    );
    return true;
  };

  const handleWizardApplyBimsyncImport = async (
    parsed: ParsedBimsyncPackage,
    onProgress?: (p: CloudUploadProgress) => void
  ) => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const p = activeProject;
    const b = activeBuilding;
    const nextIssues = mergeImportedIssues(b.id, b.issues, parsed.issues, parsed.deletedIssueIds);
    const nextSetupState = {
      coordinateMode: b.setupState?.coordinateMode ?? parsed.summary.coordinateMode,
      floorSourceMode: b.setupState?.floorSourceMode ?? ("auto_ifc" as const),
      step1Confirmed: b.setupState?.step1Confirmed ?? true,
      bimsyncSkipped: false,
      launched: b.setupState?.launched ?? false,
      completedAtUtc: b.setupState?.completedAtUtc,
    };

    const nextProject =
      parsed.teamMembers.length > 0 ? { ...p, teamMembers: parsed.teamMembers } : p;
    const nextBuilding: BuildingWorkspace = {
      ...b,
      issues: nextIssues,
      lastSync: mergeSourceHistory(b.lastSync,b.issues,parsed),
      isImportedCoordinateMode: true,
      setupState: nextSetupState,
    };

    await pushWebUpdatesToCloud(
      nextProject,
      nextBuilding,
      `Setup Wizard imported ${parsed.summary.issueCount} issue(s) from ${parsed.summary.sourceModelName}`,
      { onProgress, throwOnError: true, deletedIssueIds: parsed.deletedIssueIds }
    );

    updateBuilding(p.id, b.id, (cur) => ({
      ...cur,
      issues: nextIssues,
      lastSync: nextBuilding.lastSync,
      isImportedCoordinateMode: true,
      setupState: nextSetupState,
    }));
    if (parsed.teamMembers.length > 0) {
      updateProject(p.id, (proj) => ({ ...proj, teamMembers: parsed.teamMembers }));
      await persistProjectToCloud(p.id, { teamMembers: parsed.teamMembers });
    }
    setFloorId("__all__");

    await persistBuildingToCloud(p.id, b.id, { setupState: nextSetupState });
  };

  const handleWizardSetBimsyncSkipped = (skipped: boolean) => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const nextSetupState = {
      coordinateMode: activeBuilding.setupState?.coordinateMode ?? ("Shared" as const),
      floorSourceMode: activeBuilding.setupState?.floorSourceMode ?? ("auto_ifc" as const),
      step1Confirmed: activeBuilding.setupState?.step1Confirmed ?? true,
      bimsyncSkipped: skipped,
      launched: activeBuilding.setupState?.launched ?? false,
      completedAtUtc: activeBuilding.setupState?.completedAtUtc,
    };
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      setupState: nextSetupState,
    }));
    void persistBuildingToCloud(activeProject.id, activeBuilding.id, {
      setupState: nextSetupState,
    });
  };

  const handleWizardLaunchWorkspace = () => {
    if (!activeProject || !activeBuilding) return;
    const nextSetupState = {
      coordinateMode: activeBuilding.setupState?.coordinateMode ?? ("Shared" as const),
      floorSourceMode: activeBuilding.setupState?.floorSourceMode ?? ("auto_ifc" as const),
      step1Confirmed: true,
      bimsyncSkipped: activeBuilding.setupState?.bimsyncSkipped ?? false,
      launched: true,
      completedAtUtc: new Date().toISOString(),
    };
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      isImportedCoordinateMode: b.issues.length > 0,
      setupState: nextSetupState,
    }));
    void persistBuildingToCloud(activeProject.id, activeBuilding.id, {
      setupState: nextSetupState,
    });
    setFloorId("__all__");
    setSelectedIssueId("");
    openBuildingTab("3d", search.get("issue") ?? undefined);
  };

  const handleRegisterModel = (
    model: FederatedModelEntry,
    _entries: IfcElementIndexEntry[],
    replaceModelId?: string
  ) => {
    if (!activeProject || !activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => {
      const cleaned = b.federatedModels.filter((m) => m.id !== "demo-federated");
      if (replaceModelId) {
        const targetIdx = cleaned.findIndex((m) => m.id === replaceModelId);
        if (targetIdx >= 0) {
          const prevTarget = cleaned[targetIdx];
          const replacedEntry: FederatedModelEntry = {
            ...model,
            visible: prevTarget.visible,
          };
          const out: FederatedModelEntry[] = [];
          for (let i = 0; i < cleaned.length; i++) {
            if (i === targetIdx) {
              out.push(replacedEntry);
              continue;
            }
            const cur = cleaned[i];
            if (cur.id === model.id || cur.name.toLowerCase() === model.name.toLowerCase()) {
              continue;
            }
            out.push(cur);
          }
          return { ...b, federatedModels: out };
        }
      }

      return {
        ...b,
        federatedModels: [
          ...cleaned.filter(
            (m) =>
              m.id !== model.id &&
              m.name.toLowerCase() !== model.name.toLowerCase()
          ),
          model,
        ],
      };
    });
  };

  const handleRemoveModel = async (model: FederatedModelEntry): Promise<boolean> => {
    const p = activeProject;
    const b = activeBuilding;
    if (!p || !b) return false;
    if (removingModelIdsRef.current.has(model.id)) return false;
    removingModelIdsRef.current.add(model.id);

    try {
      if (!effectiveReadOnly && effectiveCanManageBuildings && (model.cloudId || model.r2Key)) {
        const authHdrs: Record<string, string> = authAccessTokenRef.current
          ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
          : {};
        const outcome = await deleteCloudModelEntry(model, {
          projectId: p.id,
          buildingId: b.id,
          authHeaders: authHdrs,
          fetcher: (url, init) => authFetch(url, init, { mode: "interactive" }),
        });
        if (!outcome.ok) {
          const reason = outcome.error || (isTH ? "เชื่อมต่อ Cloud ไม่สำเร็จ" : "Cloud error");
          const errMsg = isTH
            ? `ลบโมเดล "${model.name}" จาก Cloud ไม่สำเร็จ: ${reason}`
            : `Failed to delete model "${model.name}" from Cloud: ${reason}`;
          setSyncError(errMsg);
          showActionToast(errMsg);
          return false;
        }
      }

      updateBuilding(p.id, b.id, (curBld) => ({
        ...curBld,
        federatedModels: curBld.federatedModels.filter((m) => m.id !== model.id),
      }));

      showActionToast(
        isTH ? `ลบโมเดล ${model.name} แล้ว` : `Removed model ${model.name}`
      );
      return true;
    } finally {
      removingModelIdsRef.current.delete(model.id);
    }
  };

  const handlePublishModelToCloudR2 = useCallback(
    async (
      file: File,
      meta: {
        modelId: string;
        fileName: string;
        discipline: string;
        versionTag?: string;
        sourceKind: "ifc" | "bimfrag";
        fileHash: string;
        replaceModelId?: string;
        replaceFileName?: string;
      },
      options?: {
        projectId?: string;
        buildingId?: string;
        onProgress?: (p: CloudUploadProgress) => void;
      }
    ) => {
      const targetProjId = options?.projectId || activeProject?.id || "";
      const targetBldId = options?.buildingId || activeBuilding?.id || "";
      if (!targetProjId || !targetBldId || effectiveReadOnly || !effectiveCanManageBuildings) {
        return null;
      }
      if (!supabaseReady && !authAccessTokenRef.current && !authUser) return null;
      const authHdrs: Record<string, string> = authAccessTokenRef.current
        ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
        : {};

      options?.onProgress?.({
        stage: "presign",
        loadedBytes: 0,
        totalBytes: file.size,
        percent: 0,
      });

      const preRes = await authFetch(
        "/api/cloud-models",
        {
          method: "POST",
          headers: { "Content-Type": "application/json", ...authHdrs },
          body: JSON.stringify({
            action: "presign",
            projectId: targetProjId,
            buildingId: targetBldId,
            fileName: meta.fileName,
          }),
        },
        { mode: "interactive" }
      );
      if (!preRes.ok) {
        if (preRes.status === 503) {
          // R2 storage not configured on server; skip R2 presign cleanly
          return null;
        }
        const preErr = (await preRes.json().catch(() => ({}))) as { error?: string };
        throw new Error(preErr.error || `Model presign failed (HTTP ${preRes.status})`);
      }
      const preData = (await preRes.json()) as {
        ok?: boolean;
        storageKey?: string;
        uploadUrl?: string;
        uploadReceipt?: string;
      };
      if (!preData.ok || !preData.uploadUrl || !preData.storageKey) {
        throw new Error("Server did not return a valid R2 upload URL.");
      }

      const putRes = await uploadFileToPresignedUrl(preData.uploadUrl, file, (p) => {
        options?.onProgress?.({
          stage: "uploading",
          loadedBytes: p.loadedBytes,
          totalBytes: p.totalBytes,
          percent: p.percent,
        });
      });
      if (!putRes.ok) {
        const msg = isTH
          ? `อัปโหลด ${meta.fileName} ขึ้น R2 ไม่สำเร็จ (HTTP ${putRes.status})`
          : `R2 upload failed for ${meta.fileName} (HTTP ${putRes.status})`;
        showActionToast(msg);
        throw new Error(msg);
      }

      options?.onProgress?.({
        stage: "saving",
        loadedBytes: file.size,
        totalBytes: file.size,
        percent: 100,
      });

      const commitRes = await authFetch(
        "/api/cloud-models",
        {
          method: "POST",
          headers: { "Content-Type": "application/json", ...authHdrs },
          body: JSON.stringify({
            action: "commit",
            id: meta.modelId,
            projectId: targetProjId,
            buildingId: targetBldId,
            fileName: meta.fileName,
            discipline: meta.discipline,
            sourceKind: meta.sourceKind,
            storageKey: preData.storageKey,
            uploadReceipt: preData.uploadReceipt,
            fileHash: meta.fileHash,
            sizeBytes: file.size,
            versionTag: meta.versionTag || new Date().toISOString().slice(0, 10),
            uploadedBy: authUser?.displayName || "Coordinator",
            replaceModelId: meta.replaceModelId,
            replaceFileName: meta.replaceFileName,
          }),
        },
        { mode: "interactive" }
      );
      if (!commitRes.ok) {
        const commitErr = (await commitRes.json().catch(() => ({}))) as { error?: string };
        throw new Error(commitErr.error || `Failed to save cloud model metadata (HTTP ${commitRes.status})`);
      }

      const committed = (await commitRes.json()) as {
        model?: {
          id?: string;
          storageKey: string;
          downloadUrl?: string;
          updatedAtUtc: string;
          versionTag: string;
          discipline?: string;
        };
      };
      updateBuilding(targetProjId, targetBldId, (curBld) => ({
        ...curBld,
        federatedModels: curBld.federatedModels.map((m) =>
          m.id === meta.modelId || m.name.toLowerCase() === meta.fileName.toLowerCase()
            ? {
              ...m,
              cloudId: committed.model?.id ?? m.cloudId,
              r2Key: committed.model?.storageKey ?? preData.storageKey,
              downloadUrl: committed.model?.downloadUrl,
              versionTag: committed.model?.versionTag ?? m.versionTag,
              discipline: committed.model?.discipline ?? m.discipline,
              updatedAtUtc: committed.model?.updatedAtUtc,
            }
            : m
        ),
      }));
      showActionToast(
        isTH
          ? `อัปโหลด ${meta.fileName} ขึ้น Cloudflare R2 แล้ว (ทีมจะซิงก์อัตโนมัติ)`
          : `Uploaded ${meta.fileName} to Cloudflare R2`
      );
      return committed.model ?? null;
    },
    [
      activeProject,
      activeBuilding,
      effectiveReadOnly,
      effectiveCanManageBuildings,
      supabaseReady,
      authUser,
      isTH,
      showActionToast,
      updateBuilding,
    ]
  );

  return {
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
    activeFloorFilterLabel,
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
    handleWizardUpdateStep1,
    handleWizardApplyIfcPreflight,
    handleWizardRemoveIfcModels,
    handleWizardApplyBimsyncImport,
    handleWizardSetBimsyncSkipped,
    handleWizardLaunchWorkspace,
    handleRegisterModel,
    handleRemoveModel,
    handlePublishModelToCloudR2,
  };
}

const BuildingContext = React.createContext<ReturnType<typeof useBuildingState> | null>(null);

export function BuildingWorkspaceProvider({ children }: { children: React.ReactNode }) {
  const workspace = useBuildingState();
  return <BuildingContext.Provider value={workspace}>{children}</BuildingContext.Provider>;
}

export function useBuildingWorkspace() {
  const workspace = React.useContext(BuildingContext);
  if (!workspace) throw new Error("BuildingWorkspaceProvider is required");
  return workspace;
}
