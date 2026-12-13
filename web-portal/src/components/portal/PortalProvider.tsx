"use client";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { mergeSourceHistory } from "@/lib/issue-snapshot-merge";
import { subscribeBuildingSnapshotRealtime } from "@/lib/cloud-realtime-sync";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { CloudRolePreset, CloudTeamDirectory } from "@/lib/cloud-team-directory";
import { DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import type { ParsedBimsyncPackage } from "@/lib/bimsync-parser";
import {
  BUILDING_CACHE_SCHEMA_VERSION,
  clearAllCachedBuildingIssues,
  computeBuildingIssueSummary,
  isBuildingSummaryFresh,
  loadCachedBuildingIssues,
  mapWithConcurrency,
  saveCachedBuildingIssues,
  type CachedBuildingIssuesRecord,
} from "@/lib/building-issue-cache";
import {
  clearAllPendingOutbox,
  filterRecoverableOutboxEntries,
  isTransientPushError,
  loadPendingOutboxForBuilding,
  markPendingOutboxError,
  removePendingOutboxEdits,
  savePendingOutboxEdit,
  type WebPendingOutboxEntry,
  WEB_PENDING_OUTBOX_SCHEMA_VERSION,
} from "@/lib/web-pending-outbox";
import { hydrateIssueMediaDataUrls } from "@/lib/issue-media-client";
import {
  createDebouncedPushCoalescer,
  markPendingEditAccepted,
  mergeQueuedIssueMetadata,
  overlayPendingIssueEdits,
  shouldEvictAcceptedPendingEdit,
  type PendingIssueEdit,
} from "@/lib/debounced-issue-push";
import { applyCanonicalDisplayIds, discardFailedIssueEdit, mergeProjectedIssues } from "@/lib/issue-snapshot-merge";
import { autoMatchIssueToRoom } from "@/lib/spatial-link";
import { clearAllCachedFrags, listCachedFrags } from "@/lib/frag-cache";
import { evaluateWizardGates } from "@/lib/setup-wizard-logic";
import type { BuildingMetadataPatch } from "@/lib/cloud-workspace-store";
import { uploadFileToPresignedUrl, type CloudUploadProgress } from "@/lib/r2-client-upload";
import {
  Ban, CheckCircle2, Clock, Copy, LogOut,
  RefreshCw, ShieldOff, AlertTriangle, X
} from "lucide-react";
import { buildUserIdentityTokens, canViewIssueOnWeb } from "@/lib/issue-permissions";
import {
  buildTeamNotifications,
  loadNotificationReadState,
  saveNotificationReadState,
  type TeamNotificationReadState,
} from "@/lib/team-notifications";
import type {
  BimIssueModel,
  BuildingIssueSnapshotPayload,
  BuildingIssueSummary,
  BuildingWorkspace,
  DeletedSourceTombstone,
  FederatedModelEntry,
  FloorModel, ProjectWorkspace,
  IssueDeletion,
  TeamMemberModel,
  WorkspaceTabId
} from "@/lib/types";
import { AuthSignInScreen } from "@/components/AuthSignInScreen";
import {
  SessionReAuthModal,
  type ReAuthVerifiedPayload,
} from "@/components/SessionReAuthModal";
import {
  createAuthFetchController,
  isSameAuthenticatedAccount,
  registerPortalAuthFetchController,
  type AuthFetchController,
  type AuthFetchOptions,
} from "@/lib/auth-fetch";
import type { CloudSyncPackageItem } from "@/lib/cloud-sync-shared";
import {
  ProjectMembersModal,
  type MemberProfileUpdateInput,
  type MemberProfileUpdateResult,
  type MemberSuspensionChangeInput,
  type MemberSuspensionChangeResult,
} from "@/components/ProjectMembersModal";
import { UserProfileModal } from "@/components/UserProfileModal";
import { createBrowserSupabase } from "@/lib/supabase";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  canChangeMemberSuspension,
  canCreateProject,
  canDeleteProject,
  canEditProjectContent,
  canManageBuildingsOrModels,
  canManageProjectMembers,
  canModifyTargetMember,
  canRemoveOrDemoteMember,
  filterAccessibleProjects,
  formatProviderLabel, inferEmailProviderHint,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseUserProfileMetadata,
  resolveUserProjectRole,
  upsertTeamMemberProfile,
  type AuthUserSession,
  type GuestShareLinkRecord,
  type MemberSuspendScope,
  type ProjectMemberRecord,
  type ProjectRole
} from "@/lib/auth-rbac";

import { useParams, usePathname, useRouter, useSearchParams } from "next/navigation";
import { buildBuildingTabUrl, buildProjectUrl, buildProjectsUrl, isWorkspaceRouteTab, mapLegacyTabToRouteTab, type WorkspaceRouteTab } from "@/lib/portal-routes";
import { PortalTopbar } from "./PortalTopbar";
import { getGuestWorkspace } from "@/app/(portal)/guest-workspace";

export function dedupeBuildingFloors(floors: FloorModel[]): FloorModel[] {
  const seen = new Set<string>();
  return floors.map((fl, idx) => {
    const base = fl.id || `fl-${idx}`;
    const uniqueId = seen.has(base) ? `${base}-${idx}` : base;
    seen.add(uniqueId);
    return uniqueId === fl.id ? fl : { ...fl, id: uniqueId };
  });
}

function usePortalState(supabaseReady: boolean) {
  const [lang, setLang] = useState<"th" | "en">("th");
  const router = useRouter();
  const pathname = usePathname();
  const params = useParams<{ projectId?: string; buildingId?: string }>();
  const search = useSearchParams();
  const mode = search.get("mode");
  const token = search.get("token");
  const isReadOnly = mode === "view";
  const linkContext = useMemo(() => ({ mode, token }), [mode, token]);
  const activeProjectId = params.projectId ?? "";
  const activeBuildingId = params.buildingId ?? "";
  const viewLevel = activeBuildingId ? "workspace" : activeProjectId ? "buildings" : "hub";
  const segment = pathname.split("/").filter(Boolean).at(-1);
  const routeTab = activeBuildingId && isWorkspaceRouteTab(segment) ? segment : null;

  const openHub = () => router.push(buildProjectsUrl(linkContext));
  const openProject = (projectId: string) => router.push(buildProjectUrl(projectId, linkContext));
  const openBuildingTab = (tab: WorkspaceRouteTab, issue?: string) => {
    if (!activeProjectId || !activeBuildingId) return;
    setSyncError("");
    router.push(buildBuildingTabUrl(activeProjectId, activeBuildingId, tab, { ...linkContext, issue }));
  };
  const guestToken = isReadOnly ? token : null;
  const guestScope = guestToken ? activeProjectId + ":" + guestToken : "";
  const [guestWorkspace, setGuestWorkspace] = useState<{
    scope: string;
    project: ProjectWorkspace | null;
  } | null>(null);
  const [guestReload, setGuestReload] = useState(0);

  useEffect(() => {
    if (!guestToken) return;
    let cancelled = false;
    void getGuestWorkspace(activeProjectId, guestToken)
      .then((project) => {
        if (!cancelled) setGuestWorkspace({ scope: guestScope, project });
      })
      .catch(() => {
        if (!cancelled) setGuestWorkspace({ scope: guestScope, project: null });
      });
    return () => { cancelled = true; };
  }, [activeProjectId, guestToken, guestScope, guestReload]);

  // Auth + Option A RBAC state (Global Super Admin + Project TeamAdmin / Assignee / Watcher)
  const [authUser, setAuthUser] = useState<AuthUserSession | null>(null);
  const [authAccessToken, setAuthAccessToken] = useState<string | null>(null);
  const authAccessTokenRef = useRef<string | null>(null);
  const [authChecked, setAuthChecked] = useState<boolean>(!supabaseReady);
  const [reAuthModalState, setReAuthModalState] = useState<{ open: boolean; reason: string } | null>(null);
  const [signInNotice, setSignInNotice] = useState<string | null>(null);
  const [reAuthResumeNonce, setReAuthResumeNonce] = useState(0);
  const reAuthModalOpen = Boolean(reAuthModalState?.open);
  const reAuthModalOpenRef = useRef(false);
  reAuthModalOpenRef.current = reAuthModalOpen;
  const manualSignOutRef = useRef(false);
  const [projectMembers, setProjectMembers] = useState<ProjectMemberRecord[]>([]);
  const [cloudDirectories, setCloudDirectories] = useState<{
    token: string; projects: Record<string, CloudTeamDirectory>;
  }>();
  const directorySaveRevision = useRef(0);
  const [superAdminEmails, setSuperAdminEmails] = useState<string[]>([...BUILTIN_SUPER_ADMIN_EMAILS]);
  const [shareLinks, setShareLinks] = useState<GuestShareLinkRecord[]>([]);
  const [membersModalOpen, setMembersModalOpen] = useState(false);
  const [membersModalProjectId, setMembersModalProjectId] = useState<string>("");
  const modalDirectoryId = membersModalOpen ? membersModalProjectId || activeProjectId : "";
  const [userMenuOpen, setUserMenuOpen] = useState(false);
  const [profileModalOpen, setProfileModalOpen] = useState(false);
  const profileLangAppliedRef = useRef(false);

  // 3-Level Navigation: 'hub' (Projects) -> 'buildings' (Building Selector) -> 'workspace' (Active Building)

  const [projects, setProjects] = useState<ProjectWorkspace[]>([]);

  const [actionToast, setActionToast] = useState<string | null>(null);
  const toastTimerRef = useRef<number | null>(null);
  const [notifMenuOpen, setNotifMenuOpen] = useState(false);
  const [notifTab, setNotifTab] = useState<"all" | "unread" | "mentions">("all");
  const [showSelfActivity, setShowSelfActivity] = useState(false);
  const notificationUserKey = authUser?.id || authUser?.email || "guest";
  const [notifReadState, setNotifReadState] = useState<{ userKey: string; state: TeamNotificationReadState } | null>(null);
  const notifReadStateRef = useRef(notifReadState);

  useEffect(() => {
    if (notifReadStateRef.current?.userKey === notificationUserKey) return;
    const next = { userKey: notificationUserKey, state: loadNotificationReadState(notificationUserKey) };
    notifReadStateRef.current = next;
    setNotifReadState(next);
    setShowSelfActivity(false);
  }, [notificationUserKey]);

  const updateNotificationReadState = (update: (state: TeamNotificationReadState) => TeamNotificationReadState) => {
    const current = notifReadStateRef.current;
    const state = update(current?.userKey === notificationUserKey ? current.state : loadNotificationReadState(notificationUserKey));
    const next = { userKey: notificationUserKey, state };
    notifReadStateRef.current = next;
    setNotifReadState(next);
    saveNotificationReadState(notificationUserKey, state);
  };
  const [syncError, setSyncError] = useState("");
  const [lastCloudPullUtc, setLastCloudPullUtc] = useState<string | null>(null);
  const [lastCloudPushUtc, setLastCloudPushUtc] = useState<string | null>(null);
  const [cloudSyncBusy, setCloudSyncBusy] = useState(false);
  const [pendingOutboxCount, setPendingOutboxCount] = useState(0);
  const [pendingOutboxError, setPendingOutboxError] = useState("");
  const pendingOutboxCountRef = useRef(0);
  const cloudSyncBusyRef = useRef(false);
  cloudSyncBusyRef.current = cloudSyncBusy;
  const replayingOutboxBuildingsRef = useRef<Set<string>>(new Set());
  const hydratedOutboxBuildingsRef = useRef<Set<string>>(new Set());
  const projectsRef = useRef(projects);
  projectsRef.current = projects;
  const activeProjectIdRef = useRef(activeProjectId);
  activeProjectIdRef.current = activeProjectId;
  const seenCloudPackageIdsRef = useRef<Set<string>>(new Set());
  const lastPullUtcByBuildingRef = useRef<Map<string, string>>(new Map());
  const cloudPullInFlightRef = useRef(new Map<string, Promise<void>>());
  const issueCacheLoadsRef = useRef(new Map<string, Promise<CachedBuildingIssuesRecord | null>>());
  const issueRevisionsRef = useRef(new Map<string, { revision: number; mediaExpiresAtUtc: string }>());
  const pendingIssueEditsRef = useRef(new Map<string, Map<string, PendingIssueEdit>>());
  const debouncedPushCoalescerRef = useRef<ReturnType<typeof createDebouncedPushCoalescer<ProjectWorkspace, BuildingWorkspace>> | null>(null);
  const issueCacheGenerationRef = useRef(0);
  const acceptedIssuePushesRef = useRef(new Map<string, object>());
  const stagedIssueImportsRef = useRef(new Map<string, { issues: Map<string, BimIssueModel>; deletedIds: Set<string> }>());
  const issuePushQueuesRef = useRef(new Map<string, Promise<void>>());
  const legacyIssueTombstonesRef = useRef(new Map<string, Set<string>>());
  const [issueLoadStates, setIssueLoadStates] = useState<Record<string, "loaded" | "error">>({});
  const hydratedCloudBuildingIdsRef = useRef<Set<string>>(new Set());
  const cloudModelsInFlightRef = useRef(false);
  const cloudWorkspaceInFlightRef = useRef(false);
  const authUserRef = useRef<AuthUserSession | null>(null);
  const projectMembersRef = useRef<ProjectMemberRecord[]>([]);
  const [cloudWorkspaceStatus, setCloudWorkspaceStatus] = useState<
    "loading" | "idle" | "saving" | "saved" | "error"
  >("idle");
  const [cloudLastSyncUtc, setCloudLastSyncUtc] = useState<string | null>(null);
  const [cachedModelCount, setCachedModelCount] = useState(0);
  const [localDbMenuOpen, setLocalDbMenuOpen] = useState(false);
  const headerRef = useRef<HTMLElement | null>(null);

  const showActionToast = useCallback((msg: string) => {
    setActionToast(msg);
    if (toastTimerRef.current != null) {
      window.clearTimeout(toastTimerRef.current);
    }
    toastTimerRef.current = window.setTimeout(() => {
      setActionToast(null);
      toastTimerRef.current = null;
    }, 2200);
  }, []);

  const closeAllHeaderPopovers = useCallback(() => {
    setLocalDbMenuOpen(false);
    setNotifMenuOpen(false);
    setUserMenuOpen(false);
  }, []);

  const toggleHeaderPopover = useCallback((target: "localdb" | "notif" | "user") => {
    setLocalDbMenuOpen((v) => (target === "localdb" ? !v : false));
    setNotifMenuOpen((v) => (target === "notif" ? !v : false));
    setUserMenuOpen((v) => (target === "user" ? !v : false));
  }, []);

  useEffect(() => {
    const handleDocMouseDown = (ev: MouseEvent) => {
      if (headerRef.current && !headerRef.current.contains(ev.target as Node)) {
        closeAllHeaderPopovers();
      }
    };
    const handleKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") closeAllHeaderPopovers();
    };
    document.addEventListener("mousedown", handleDocMouseDown);
    window.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handleDocMouseDown);
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [closeAllHeaderPopovers]);

  const accessibleProjects = useMemo(
    () => guestToken
      ? (guestWorkspace?.scope === guestScope && guestWorkspace.project ? [guestWorkspace.project] : [])
      : filterAccessibleProjects(projects, authUser, projectMembers, false),
    [projects, authUser, projectMembers, guestToken, guestWorkspace, guestScope]
  );

  const activeProject = useMemo<ProjectWorkspace | null>(
    () =>
      accessibleProjects.find((p) => p.id === activeProjectId) ?? null,
    [accessibleProjects, activeProjectId]
  );

  const userRoleByProject = useMemo(() => {
    const map: Record<string, string> = {};
    for (const p of projects) {
      if (isReadOnly) {
        map[p.id] = "GuestReadOnly";
      } else if (authUser?.isDemo) {
        map[p.id] = "SuperAdmin";
      } else {
        const r = resolveUserProjectRole(authUser, p.id, projectMembers);
        if (r) map[p.id] = r;
      }
    }
    return map;
  }, [projects, authUser, projectMembers, isReadOnly]);

  const effectiveCanCreateProject = !isReadOnly && canCreateProject(authUser);
  const effectiveCanManageBuildings =
    !isReadOnly &&
    Boolean(activeProject) &&
    (Boolean(authUser?.isDemo) || canManageBuildingsOrModels(authUser, activeProject!.id, projectMembers));
  const effectiveCanManageMembers =
    !isReadOnly &&
    Boolean(activeProject) &&
    (Boolean(authUser?.isDemo) || canManageProjectMembers(authUser, activeProject!.id, projectMembers));
  const effectiveReadOnly =
    isReadOnly ||
    !activeProject ||
    (!Boolean(authUser?.isDemo) && !canEditProjectContent(authUser, activeProject.id, projectMembers));
  const currentProjectRole = authUser?.isDemo
    ? "SuperAdmin"
    : activeProject
      ? userRoleByProject[activeProject.id] ?? "Member"
      : "Member";
  const isProjectAdmin = Boolean(
    !isReadOnly &&
    (authUser?.isSuperAdmin ||
      authUser?.isDemo ||
      effectiveCanManageBuildings ||
      currentProjectRole === "TeamAdmin")
  );
  const userIdentityTokens = useMemo(
    () =>
      buildUserIdentityTokens({
        displayName: authUser?.displayName,
        email: authUser?.email,
        teamMembers: activeProject?.teamMembers,
      }),
    [authUser, activeProject?.teamMembers]
  );
  // Role and discipline aliases can address a group, so only personal identities match actors.
  const actorIdentityTokens = useMemo(() => buildUserIdentityTokens({
    displayName: authUser?.displayName,
    email: authUser?.email,
  }), [authUser?.displayName, authUser?.email]);

  const notifications = useMemo(() => {
    if (!activeProject || notifReadState?.userKey !== notificationUserKey) return [];
    return buildTeamNotifications({
      projects: [activeProject],
      activeProjectId: activeProject.id,
      activeBuildingId,
      userIdentityTokens,
      actorIdentityTokens,
      notifPrefs: authUser?.notifPrefs,
      readState: notifReadState.state,
      isProjectAdmin,
      includeSelf: showSelfActivity,
    });
  }, [activeProject, activeBuildingId, userIdentityTokens, actorIdentityTokens, authUser?.notifPrefs,
    notifReadState, notificationUserKey, isProjectAdmin, showSelfActivity]);

  const markNotificationRead = (id: string) => {
    if (!notifications.some((item) => item.id === id && item.unread)) return;
    updateNotificationReadState((state) => state.readIds.includes(id) ? state : { ...state, readIds: [...state.readIds, id] });
  };

  const markAllNotificationsRead = () => updateNotificationReadState((state) => {
    let cutoff = Math.max(Date.now(), Date.parse(state.markAllReadBeforeUtc ?? "") || 0);
    const readIds = new Set(state.readIds);
    for (const notification of notifications) {
      const occurredAt = Date.parse(notification.occurredAtUtc);
      if (Number.isFinite(occurredAt)) cutoff = Math.max(cutoff, occurredAt);
      else readIds.add(notification.id);
    }
    return { readIds: Array.from(readIds), markAllReadBeforeUtc: new Date(cutoff).toISOString() };
  });

  const activeBuilding = useMemo<BuildingWorkspace | null>(
    () => activeProject?.buildings.find((b) => b.id === activeBuildingId) ?? null,
    [activeProject, activeBuildingId]
  );

  const floors = activeBuilding?.floors ?? [];
  const issues = useMemo(
    () =>
      (activeBuilding?.issues ?? []).filter((issue) =>
        canViewIssueOnWeb({
          issue,
          isAdmin: isProjectAdmin,
          userTokens: actorIdentityTokens,
        })
      ),
    [activeBuilding?.issues, isProjectAdmin, actorIdentityTokens]
  );
  const federatedModels = activeBuilding?.federatedModels ?? [];
  const originOffset = activeBuilding?.originOffset ?? DEFAULT_ORIGIN_OFFSET;
  const lastSync = activeBuilding?.lastSync ?? null;
  const isImported = Boolean(activeBuilding?.isImportedCoordinateMode || (activeBuilding?.lastSync != null));
  const teamMembers = activeProject?.teamMembers ?? [];

  useEffect(() => {
    if (typeof window === "undefined") return;

    void listCachedFrags()
      .then((frags) => setCachedModelCount(frags.length))
      .catch(() => { });
  }, []);

  useEffect(() => {
    authUserRef.current = authUser;
  }, [authUser]);

  useEffect(() => {
    projectMembersRef.current = projectMembers;
  }, [projectMembers]);

  const langRef = useRef(lang);
  langRef.current = lang;

  const authFetchControllerRef = useRef<AuthFetchController | null>(null);
  if (!authFetchControllerRef.current) {
    authFetchControllerRef.current = createAuthFetchController({
      getAccessToken: () => authAccessTokenRef.current,
      isAuthActive: () => supabaseReady && !isReadOnly && !guestToken,
      refreshAccessToken: async () => {
        if (!supabaseReady) return null;
        const supabase = createBrowserSupabase();
        if (!supabase) return null;
        const { data, error } = await supabase.auth
          .refreshSession()
          .catch(() => ({ data: { session: null }, error: new Error("refresh failed") }));
        const nextToken = data.session?.access_token ?? null;
        if (error || !nextToken) return null;
        authAccessTokenRef.current = nextToken;
        setAuthAccessToken(nextToken);
        return nextToken;
      },
      onReAuthRequired: (reason) => {
        authAccessTokenRef.current = null;
        setAuthAccessToken(null);
        if (authUserRef.current) {
          setReAuthModalState((prev) => (prev?.open ? prev : { open: true, reason }));
        } else {
          if (supabaseReady) {
            void createBrowserSupabase()?.auth.signOut({ scope: "local" }).catch(() => { });
          }
          setAuthUser(null);
          setSignInNotice(
            langRef.current === "th"
              ? "เซสชันเดิมหมดอายุแล้ว กรุณาเข้าสู่ระบบใหม่อีกครั้ง"
              : "Your previous session expired. Please sign in again."
          );
          setAuthChecked(true);
        }
      },
    });
  }

  useEffect(() => {
    const controller = authFetchControllerRef.current;
    registerPortalAuthFetchController(controller);
    return () => {
      registerPortalAuthFetchController(null);
    };
  }, []);

  const authFetch = useCallback(
    (input: RequestInfo | URL, init?: RequestInit, options?: AuthFetchOptions) =>
      authFetchControllerRef.current!.authFetch(input, init, options),
    []
  );

  const loadCloudWorkspaceNow = useCallback(
    async (
      tokenOverride?: string | null,
      options?: { includeProfiles?: boolean }
    ) => {
      if (reAuthModalOpenRef.current && !tokenOverride) return;
      if (cloudWorkspaceInFlightRef.current && !options?.includeProfiles) return;
      const tok = tokenOverride ?? authAccessTokenRef.current;
      if (supabaseReady && !tok) return;

      cloudWorkspaceInFlightRef.current = true;
      setCloudWorkspaceStatus("loading");
      try {
        const projectsUrl = options?.includeProfiles
          ? "/api/projects?includeProfiles=1"
          : "/api/projects";
        const res = await authFetch(
          projectsUrl,
          {
            cache: "no-store",
            headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
          },
          { mode: "background" }
        );
        if (!res.ok) {
          const errBody = (await res.json().catch(() => ({}))) as { error?: string };
          if (errBody.error) setSyncError(errBody.error);
          setCloudWorkspaceStatus("error");
          return;
        }

        const data = (await res.json()) as {
          ok?: boolean;
          projects?: ProjectWorkspace[];
          projectMembers?: ProjectMemberRecord[];
        };
        if (!data.ok || !Array.isArray(data.projects)) {
          setCloudWorkspaceStatus("error");
          return;
        }

        const incomingProjects = data.projects.map((p) => ({
          ...p,
          buildings: p.buildings.map((b) => ({
            ...b,
            floors: dedupeBuildingFloors(b.floors),
          })),
        }));

        // Preserve any already-pulled issues / lastSync on matching buildings so background refresh stays seamless
        setProjects((prevProjects) => {
          const prevBldMap = new Map<string, BuildingWorkspace>();
          for (const pp of prevProjects) {
            for (const pb of pp.buildings) {
              prevBldMap.set(pb.id, pb);
            }
          }
          return incomingProjects.map((np) => ({
            ...np,
            buildings: np.buildings.map((nb) => {
              const prevBld = prevBldMap.get(nb.id);
              if (!prevBld) return nb;
              const serverLatestId = nb.latestCloudPackageId ?? nb.issueSummary?.lastPackageId ?? null;
              const prevLatestId = prevBld.latestCloudPackageId ?? prevBld.issueSummary?.lastPackageId ?? null;
              const keepPrevIssues = prevBld.issues.length > 0;
              return {
                ...nb,
                issues: keepPrevIssues ? prevBld.issues : nb.issues,
                lastSync: prevBld.lastSync ?? nb.lastSync,
                issueSummary:
                  nb.issueSummary ??
                  (keepPrevIssues && (!serverLatestId || serverLatestId === prevLatestId)
                    ? prevBld.issueSummary ?? computeBuildingIssueSummary(prevBld.issues)
                    : prevBld.issueSummary ?? null),
                latestCloudPackageId: nb.latestCloudPackageId ?? prevBld.latestCloudPackageId ?? null,
                latestCloudPackageIssueCount:
                  nb.latestCloudPackageIssueCount ?? prevBld.latestCloudPackageIssueCount ?? 0,
                isImportedCoordinateMode:
                  prevBld.isImportedCoordinateMode || nb.isImportedCoordinateMode,
                federatedModels:
                  nb.federatedModels.length > 0
                    ? nb.federatedModels.map((nm) => {
                      const prevMdl = prevBld.federatedModels.find(
                        (pm) =>
                          (pm.cloudId && pm.cloudId === nm.cloudId) ||
                          pm.name.toLowerCase() === nm.name.toLowerCase()
                      );
                      return prevMdl
                        ? {
                          ...nm,
                          visible: prevMdl.visible,
                          elementCount: prevMdl.elementCount || nm.elementCount,
                        }
                        : nm;
                    })
                    : prevBld.federatedModels,
              };
            }),
          }));
        });

        if (Array.isArray(data.projectMembers)) {
          setProjectMembers(data.projectMembers);
        }

        setCloudLastSyncUtc(new Date().toISOString());
        setCloudWorkspaceStatus("saved");
      } catch {
        setCloudWorkspaceStatus("error");
      } finally {
        cloudWorkspaceInFlightRef.current = false;
      }
    },
    [supabaseReady, authFetch]
  );

  const handleClear3dCacheOnly = useCallback(async () => {
    setLocalDbMenuOpen(false);
    issueCacheGenerationRef.current++;
    await clearAllCachedFrags();
    await clearAllCachedBuildingIssues();
    lastPullUtcByBuildingRef.current.clear();
    seenCloudPackageIdsRef.current.clear();
    issueCacheLoadsRef.current.clear();
    issueRevisionsRef.current.clear();
    legacyIssueTombstonesRef.current.clear();
    hydratedCloudBuildingIdsRef.current.clear();
    setCachedModelCount(0);
    showActionToast(
      lang === "th"
        ? "ล้างแคชโมเดล 3D และแคช Issue ในเครื่องเรียบร้อย (ข้อมูลบน Cloud ยังอยู่ครบ)"
        : "Cleared local 3D model and issue cache (Cloud data unchanged)"
    );
  }, [lang, showActionToast]);

  // Hydrate Supabase Auth session + Option A Super Admin / Project Memberships
  useEffect(() => {
    if (!supabaseReady) {
      setAuthChecked(true);
      return;
    }

    const supabase = createBrowserSupabase();
    if (!supabase) {
      setAuthChecked(true);
      return;
    }

    let cancelled = false;

    const syncSession = async (
      accessToken: string | null,
      fallbackUser?: {
        id: string;
        email?: string;
        user_metadata?: Record<string, unknown>;
        app_metadata?: Record<string, unknown>;
      } | null,
      retriedAfterRefresh = false
    ) => {
      if (!accessToken || !fallbackUser) {
        if (!cancelled) {
          authAccessTokenRef.current = null;
          setAuthAccessToken(null);
          setAuthUser(null);
          setAuthChecked(true);
        }
        return;
      }

      if (!cancelled) {
        authAccessTokenRef.current = accessToken;
        setAuthAccessToken(accessToken);
      }

      try {
        const res = await fetch("/api/auth/context", {
          cache: "no-store",
          headers: { Authorization: `Bearer ${accessToken}` },
        });
        if (res.status === 401) {
          if (!retriedAfterRefresh) {
            const { data: refreshed } = await supabase.auth.refreshSession().catch(() => ({ data: { session: null } }));
            if (!cancelled && refreshed.session?.access_token && refreshed.session.access_token !== accessToken) {
              await syncSession(refreshed.session.access_token, refreshed.session.user ?? null, true);
              return;
            }
          }
          if (!cancelled) {
            authAccessTokenRef.current = null;
            setAuthAccessToken(null);
            if (authUserRef.current) {
              setReAuthModalState({ open: true, reason: "session_expired" });
            } else {
              void supabase.auth.signOut({ scope: "local" }).catch(() => { });
              setAuthUser(null);
              setSignInNotice(
                langRef.current === "th"
                  ? "เซสชันเดิมหมดอายุแล้ว กรุณาเข้าสู่ระบบใหม่อีกครั้ง"
                  : "Your previous session expired. Please sign in again."
              );
            }
            setAuthChecked(true);
          }
          return;
        }
        if (res.ok) {
          const data = (await res.json()) as {
            configured: boolean;
            user?: AuthUserSession;
            isSuperAdmin?: boolean;
            superAdmins?: string[];
            memberships?: Array<{
              id: string;
              project_id: string;
              email: string;
              role: ProjectRole;
              user_id?: string | null;
              is_suspended?: boolean | null;
              suspended_at_utc?: string | null;
              suspended_reason?: string | null;
              suspended_by?: string | null;
              last_seen_at_utc?: string | null;
              last_seen_client?: string | null;
            }>;
          };
          if (!cancelled && data.user) {
            setSignInNotice(null);
            setReAuthModalState(null);
            setAuthUser(data.user);
            if (!profileLangAppliedRef.current && (data.user.defaultLang === "th" || data.user.defaultLang === "en")) {
              profileLangAppliedRef.current = true;
              setLang(data.user.defaultLang);
            }
            if (Array.isArray(data.superAdmins) && data.superAdmins.length > 0) {
              setSuperAdminEmails(data.superAdmins);
            }
            if (Array.isArray(data.memberships) && data.memberships.length > 0) {
              setProjectMembers(
                data.memberships.map((m) => ({
                  id: String(m.id),
                  projectId: String(m.project_id),
                  email: String(m.email),
                  displayName: String(m.email).split("@")[0],
                  providerHint: inferEmailProviderHint(String(m.email)),
                  role: m.role,
                  status: m.user_id ? "Active" : "Invited",
                  userId: m.user_id ?? null,
                  isSuspended: Boolean(m.is_suspended),
                  suspendScope: m.is_suspended ? "project" : "none",
                  suspendedAtUtc: m.suspended_at_utc ?? null,
                  suspendedReason: m.suspended_reason ?? "",
                  suspendedBy: m.suspended_by ?? "",
                  lastSeenAtUtc: m.last_seen_at_utc ?? null,
                  lastSeenClient: m.last_seen_client ?? "",
                }))
              );
            }
            setAuthChecked(true);
            void loadCloudWorkspaceNow(accessToken);
            return;
          }
        }
      } catch {
        // fallback below on transient 502/503/network errors only
      }

      if (!cancelled) {
        const em = normalizeEmail(fallbackUser.email ?? "");
        const providerRaw = String(fallbackUser.app_metadata?.provider ?? "email");
        const providerMeta = formatProviderLabel(providerRaw);
        const isLockedOwner = isBuiltInSuperAdminEmail(em);
        const profileMeta = parseUserProfileMetadata(fallbackUser.user_metadata);
        if (!profileLangAppliedRef.current) {
          profileLangAppliedRef.current = true;
          setLang(profileMeta.defaultLang);
        }
        setAuthUser({
          id: fallbackUser.id,
          email: em,
          displayName: profileMeta.displayName || em.split("@")[0] || "BIM User",
          provider: providerMeta.provider,
          providerLabel: providerMeta.providerLabel,
          isSuperAdmin: isLockedOwner || superAdminEmails.includes(em),
          isLockedOwner,
          jobRole: profileMeta.jobRole,
          company: profileMeta.company,
          avatarTone: profileMeta.avatarTone,
          defaultLang: profileMeta.defaultLang,
          notifPrefs: profileMeta.notifPrefs,
        });
        setAuthChecked(true);
        void loadCloudWorkspaceNow(accessToken);
      }
    };

    void supabase.auth.getSession().then(async ({ data }) => {
      let activeSession = data.session ?? null;
      const expiresAtMs = typeof activeSession?.expires_at === "number" ? activeSession.expires_at * 1000 : null;
      if (activeSession?.access_token && expiresAtMs !== null && expiresAtMs <= Date.now() + 30_000) {
        const refreshed = await supabase.auth.refreshSession().catch(() => ({ data: { session: null } }));
        activeSession = refreshed.data.session ?? null;
      }
      if (!cancelled) {
        void syncSession(activeSession?.access_token ?? null, activeSession?.user ?? null);
      }
    });

    const { data: authSub } = supabase.auth.onAuthStateChange((ev, session) => {
      if (ev === "SIGNED_OUT") {
        if (!manualSignOutRef.current && authUserRef.current) {
          authAccessTokenRef.current = null;
          setAuthAccessToken(null);
          setReAuthModalState((prev) => (prev?.open ? prev : { open: true, reason: "session_signed_out" }));
          return;
        }
        void syncSession(null, null);
        return;
      }
      if (reAuthModalOpenRef.current) {
        // SessionReAuthModal handles verifying the refreshed/new session explicitly.
        return;
      }
      void syncSession(session?.access_token ?? null, session?.user ?? null);
    });

    return () => {
      cancelled = true;
      authSub.subscription.unsubscribe();
    };
  }, [supabaseReady, loadCloudWorkspaceNow]);

  useEffect(() => {
    if (!supabaseReady && (authUser || isReadOnly)) {
      void loadCloudWorkspaceNow(null);
    }
  }, [supabaseReady, authUser, isReadOnly, loadCloudWorkspaceNow]);

  useEffect(() => {
    if (!supabaseReady || isReadOnly || !authAccessToken || reAuthModalOpen) return;
    const ids = [...new Set([activeProjectId, modalDirectoryId].filter(Boolean))];
    if (!ids.length) return;
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    const refresh = async () => {
      if (reAuthModalOpenRef.current) return;
      const revision = directorySaveRevision.current;
      let authRejected = false;
      await Promise.all(ids.map(async (id) => {
        try {
          const query = new URLSearchParams({ projectId: id });
          const response = await authFetch(
            `/api/cloud-sync/team-directory?${query}`,
            { headers: { Authorization: `Bearer ${authAccessToken}` }, signal: controller.signal },
            { mode: "background" }
          );
          if (controller.signal.aborted || revision !== directorySaveRevision.current) return;
          if ([401, 403, 404].includes(response.status)) {
            if (response.status === 401) {
              authRejected = true;
            }
            setCloudDirectories((previous) => {
              if (!previous || previous.token !== authAccessToken) return previous;
              const projects = { ...previous.projects };
              delete projects[id];
              return { ...previous, projects };
            });
            return;
          }
          if (!response.ok) return;
          const directory = await response.json() as CloudTeamDirectory;
          const activeTok = authAccessTokenRef.current ?? authAccessToken;
          if (!controller.signal.aborted && revision === directorySaveRevision.current)
            setCloudDirectories((previous) => ({
              token: activeTok,
              projects: { ...(previous?.token === activeTok ? previous.projects : {}), [id]: directory },
            }));
        } catch {
          // Keep the current project directory during a temporary connection failure.
        }
      }));
      if (!controller.signal.aborted && !authRejected && !reAuthModalOpenRef.current) {
        timer = setTimeout(refresh, 30_000);
      }
    };
    void refresh();
    return () => { controller.abort(); clearTimeout(timer); };
  }, [supabaseReady, isReadOnly, authAccessToken, activeProjectId, modalDirectoryId, projectMembers, reAuthModalOpen, reAuthResumeNonce, authFetch]);

  const updateDirectoryMember = async (projectId: string, metadata: {
    email: string; directoryRole: string; department: string; disciplineCode: string; rolePresets?: CloudRolePreset[];
  }): Promise<boolean> => {
    if ((!authAccessTokenRef.current && !reAuthModalOpenRef.current) || isReadOnly) return false;
    try {
      const bodyPayload: Record<string, unknown> = {
        projectId,
        members: [{
          email: metadata.email,
          directoryRole: metadata.directoryRole,
          department: metadata.department,
          disciplineCode: metadata.disciplineCode,
        }],
      };
      if (metadata.rolePresets) {
        bodyPayload.rolePresets = metadata.rolePresets;
      }
      const response = await authFetch(
        "/api/cloud-sync/team-directory",
        {
          method: "PUT",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(bodyPayload),
        },
        { mode: "interactive" }
      );
      const latestToken = authAccessTokenRef.current;
      if (!response.ok || !latestToken) return false;
      const directory = await response.json() as CloudTeamDirectory;
      if (authAccessTokenRef.current !== latestToken) return false;
      directorySaveRevision.current++;
      setCloudDirectories((previous) => ({
        token: latestToken,
        projects: { ...(previous?.token === latestToken ? previous.projects : {}), [projectId]: directory },
      }));
      return true;
    } catch {
      return false;
    }
  };
  const loadedCloudDirectories = !isReadOnly && cloudDirectories?.token === authAccessToken
    ? cloudDirectories?.projects : undefined;

  // Lazy-load full Auth Admin member profiles & global ban flags only when ProjectMembersModal opens
  useEffect(() => {
    if (!membersModalOpen || !supabaseReady || isReadOnly) return;
    if (!authAccessTokenRef.current) return;
    void loadCloudWorkspaceNow(undefined, { includeProfiles: true });
  }, [membersModalOpen, supabaseReady, isReadOnly, loadCloudWorkspaceNow]);

  useEffect(() => {
    if (!membersModalOpen || !supabaseReady || isReadOnly || !membersModalProjectId || !authAccessToken) return;
    const client = createBrowserSupabase();
    if (!client) return;
    let cancelled = false;
    void client.from("project_share_links")
      .select("id,project_id,building_id,label,token,expires_at_utc,is_active")
      .eq("project_id", membersModalProjectId)
      .order("created_at_utc", { ascending: false })
      .then(({ data, error }) => {
        if (cancelled || error) return;
        const links: GuestShareLinkRecord[] = (data ?? []).map((link) => ({
          id: link.id,
          projectId: link.project_id,
          buildingId: link.building_id,
          label: link.label,
          token: link.token,
          expiresAtUtc: link.expires_at_utc ?? "",
          isActive: link.is_active,
        }));
        setShareLinks((current) => [...current.filter((link) => link.projectId !== membersModalProjectId), ...links]);
      });
    return () => { cancelled = true; };
  }, [membersModalOpen, membersModalProjectId, supabaseReady, isReadOnly, authAccessToken]);

  // Send lightweight Web Presence Heartbeat every 90s while tab is visible (for 5-min Online indicator)
  useEffect(() => {
    if (isReadOnly || !supabaseReady || !authUser || !authAccessToken || authUser.accountSuspended || reAuthModalOpen) {
      return;
    }

    const detectClientLabel = () => {
      if (typeof navigator === "undefined") return "Web";
      const ua = navigator.userAgent || "";
      if (/iPad|Macintosh.*Mobile/i.test(ua)) return "Web (iPad)";
      if (/iPhone|Android.*Mobile/i.test(ua)) return "Web (Mobile)";
      return "Web";
    };

    const sendHeartbeat = () => {
      if (reAuthModalOpenRef.current) return;
      if (typeof document !== "undefined" && document.visibilityState === "hidden") return;
      const tok = authAccessTokenRef.current;
      if (!tok) return;
      void authFetch(
        "/api/auth/heartbeat",
        {
          method: "POST",
          cache: "no-store",
          headers: {
            "Content-Type": "application/json",
            Authorization: `Bearer ${tok}`,
          },
          body: JSON.stringify({ client: detectClientLabel() }),
        },
        { mode: "background" }
      ).catch(() => { });
    };

    sendHeartbeat();
    const timer = setInterval(sendHeartbeat, 90_000);
    const onVisible = () => {
      if (document.visibilityState === "visible") sendHeartbeat();
    };
    document.addEventListener("visibilitychange", onVisible);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", onVisible);
    };
  }, [isReadOnly, supabaseReady, authUser, authAccessToken, reAuthModalOpen, reAuthResumeNonce, authFetch]);

  const isTH = lang === "th";

  const updateProject = useCallback((projId: string, updater: (p: ProjectWorkspace) => ProjectWorkspace) => {
    setProjects((prev) =>
      prev.map((p) => {
        if (p.id !== projId) return p;
        const next = updater(p);
        return next === p ? p : { ...next, updatedAtUtc: new Date().toISOString() };
      })
    );
  }, []);

  const updateBuilding = useCallback(
    (
      projId: string,
      bldId: string,
      updater: (b: BuildingWorkspace) => BuildingWorkspace
    ) => {
      updateProject(projId, (p) => {
        let changed = false;
        const nextBuildings = p.buildings.map((b) => {
          if (b.id !== bldId) return b;
          const next = updater(b);
          if (next !== b) changed = true;
          return next;
        });
        return changed ? { ...p, buildings: nextBuildings } : p;
      });
    },
    [updateProject]
  );

  const switchToBuilding = (
    projId: string, bldId: string, nextWsTab: WorkspaceTabId = "view3d", catalog = accessibleProjects
  ) => {
    const building = catalog.find((p) => p.id === projId)?.buildings.find((b) => b.id === bldId);
    if (!building) return;
    const tab = evaluateWizardGates(building).isWorkspaceUnlocked ? mapLegacyTabToRouteTab(nextWsTab) : "settings";
    router.push(buildBuildingTabUrl(projId, bldId, tab, linkContext));
  };

  const activeBuildingGates = useMemo(
    () => (activeBuilding ? evaluateWizardGates(activeBuilding) : null),
    [activeBuilding]
  );

  const mergeImportedIssues = (
    buildingId: string,
    existing: BimIssueModel[],
    incoming: BimIssueModel[],
    deletedIds: string[]
  ): BimIssueModel[] => {
    const deletedSet = new Set(legacyIssueTombstonesRef.current.get(buildingId));
    for (const id of deletedIds) deletedSet.add(id.toLowerCase());
    const byId = new Map<string, BimIssueModel>();
    for (const iss of existing) {
      const id = iss.id.toLowerCase();
      if (!deletedSet.has(id)) byId.set(id, iss);
    }
    for (const inc of incoming) {
      const id = inc.id.toLowerCase();
      if (deletedSet.has(id)) continue;
      const previous = byId.get(id);
      byId.set(id, { ...inc, isPublished: inc.isPublished ?? previous?.isPublished ?? true });
    }
    return Array.from(byId.values());
  };

  const stageLocalIssueImport = (buildingId: string, parsed: ParsedBimsyncPackage) => {
    const previous = stagedIssueImportsRef.current.get(buildingId);
    const issues = new Map(previous?.issues);
    const deletedIds = new Set(previous?.deletedIds);
    for (const issue of parsed.issues) {
      if (!deletedIds.has(issue.id) && !legacyIssueTombstonesRef.current.get(buildingId)?.has(issue.id.toLowerCase())) {
        issues.set(issue.id, issue);
      }
    }
    for (const id of parsed.deletedIssueIds) {
      issues.delete(id);
      deletedIds.add(id);
    }
    if (issues.size || deletedIds.size) stagedIssueImportsRef.current.set(buildingId, { issues, deletedIds });
  };

  const handleImportBimsync = async (
    e: React.ChangeEvent<HTMLInputElement>,
    target?: { projectId: string; buildingId?: string }
  ) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;
    setSyncError("");

    const emptyDeltaWarning = isTH
      ? "แพ็กเกจ .bimsync นี้ไม่มีรายการ Issue อยู่เลย (อาจเป็นแพ็กเกจเปลี่ยนแปลงย่อยแบบว่าง — แนะนำให้ Export แบบ Full Package จาก Navisworks/Revit)"
      : "This .bimsync package contains 0 issues (possibly an empty incremental delta — export a Full Package from Navisworks/Revit).";

    try {
      const buf = await file.arrayBuffer();

      // Case A: Targeted existing Building (preserves existing floors/rooms!)
      if (target?.projectId && target?.buildingId) {
        const tgtProj = projects.find((p) => p.id === target.projectId);
        const tgtBld = tgtProj?.buildings.find((b) => b.id === target.buildingId);
        if (tgtProj && tgtBld) {
          const result = await (await import('@/lib/bimsync-parser')).parseBimsyncArchive(buf, tgtBld.floors, tgtBld.rooms, true);
          const isEmptyPackage = result.issues.length === 0 && result.deletedIssueIds.length === 0;
          if (isEmptyPackage) {
            setSyncError(emptyDeltaWarning);
          }
          const nextIssues = isEmptyPackage
            ? tgtBld.issues
            : mergeImportedIssues(tgtBld.id, tgtBld.issues, result.issues, result.deletedIssueIds);
          if (!isEmptyPackage) stageLocalIssueImport(tgtBld.id, result);

          const nextProjects = projects.map((p) =>
            p.id !== tgtProj.id
              ? p
              : {
                ...p,
                teamMembers: result.teamMembers.length > 0 ? result.teamMembers : p.teamMembers,
                updatedAtUtc: new Date().toISOString(),
                buildings: p.buildings.map((b) =>
                  b.id !== tgtBld.id
                    ? b
                    : {
                      ...b,
                      issues: nextIssues,
                      lastSync: mergeSourceHistory(b.lastSync,b.issues,result),
                      isImportedCoordinateMode: b.rooms.length === 0,
                    }
                ),
              }
          );
          setProjects(nextProjects);
          switchToBuilding(tgtProj.id, tgtBld.id, "view3d", nextProjects);
          return;
        }
      }

      const previewParse = await (await import('@/lib/bimsync-parser')).parseBimsyncArchive(buf, [], [], true);
      if (previewParse.issues.length === 0) {
        setSyncError(emptyDeltaWarning);
      }
      const modelName = (previewParse.summary.sourceModelName || file.name.replace(/\.bimsync$/i, "")).trim();

      // Case B: Targeted existing Project (create new Building inside that Project)
      if (target?.projectId) {
        const tgtProj = projects.find((p) => p.id === target.projectId);
        if (tgtProj) {
          const newBldId = `bld-${Date.now()}`;
          const newBld: BuildingWorkspace = {
            id: newBldId,
            buildingCode: `BLD-${tgtProj.buildings.length + 1}`,
            buildingName: modelName,
            floors: [],
            rooms: [],
            issues: previewParse.issues,
            federatedModels: [],
            originOffset: DEFAULT_ORIGIN_OFFSET,
            uploadedPlanUrl: null,
            lastSync: previewParse.summary,
            isImportedCoordinateMode: true,
          };
          const nextProjects = projects.map((p) =>
            p.id !== tgtProj.id
              ? p
              : {
                ...p,
                teamMembers: previewParse.teamMembers.length > 0 ? previewParse.teamMembers : p.teamMembers,
                updatedAtUtc: new Date().toISOString(),
                buildings: [...p.buildings, newBld],
              }
          );
          setProjects(nextProjects);
          switchToBuilding(tgtProj.id, newBldId, "view3d", nextProjects);
          return;
        }
      }

      // Case C: Global Import from Hub -> Match existing project by name or create a clean isolated Project
      const normName = modelName.toLowerCase();
      const existing = projects.find(
        (p) => p.projectCode.toLowerCase() === normName || p.projectName.toLowerCase() === normName
      );

      if (existing && existing.buildings.length > 0) {
        const primaryBld = existing.buildings[0];
        const reparsed =
          primaryBld.rooms.length > 0
            ? await (await import('@/lib/bimsync-parser')).parseBimsyncArchive(buf, primaryBld.floors, primaryBld.rooms, true)
            : previewParse;
        const isEmptyReparse =
          reparsed.issues.length === 0 && reparsed.deletedIssueIds.length === 0;
        const nextIssues = isEmptyReparse
          ? primaryBld.issues
          : mergeImportedIssues(primaryBld.id, primaryBld.issues, reparsed.issues, reparsed.deletedIssueIds);
        if (!isEmptyReparse) stageLocalIssueImport(primaryBld.id, reparsed);

        const nextProjects = projects.map((p) =>
          p.id !== existing.id
            ? p
            : {
              ...p,
              teamMembers: reparsed.teamMembers.length > 0 ? reparsed.teamMembers : p.teamMembers,
              updatedAtUtc: new Date().toISOString(),
              buildings: p.buildings.map((b, i) =>
                i !== 0
                  ? b
                  : {
                    ...b,
                    issues: nextIssues,
                    lastSync: mergeSourceHistory(b.lastSync,b.issues,reparsed),
                    isImportedCoordinateMode: b.rooms.length === 0,
                  }
              ),
            }
        );
        setProjects(nextProjects);
        switchToBuilding(existing.id, primaryBld.id, "view3d", nextProjects);
        return;
      }

      const newProjId = `prj-${Date.now()}`;
      const newBldId = `bld-${Date.now()}`;
      const newProj: ProjectWorkspace = {
        id: newProjId,
        projectCode: modelName.slice(0, 28) || "BIMSYNC",
        projectName: modelName,
        client: `${previewParse.summary.sourceHostApp} (.bimsync)`,
        status: "Active",
        teamMembers: previewParse.teamMembers,
        createdAtUtc: new Date().toISOString(),
        updatedAtUtc: new Date().toISOString(),
        buildings: [
          {
            id: newBldId,
            buildingCode: "BLD-1",
            buildingName: modelName,
            floors: [],
            rooms: [],
            issues: previewParse.issues,
            federatedModels: [],
            originOffset: DEFAULT_ORIGIN_OFFSET,
            uploadedPlanUrl: null,
            lastSync: previewParse.summary,
            isImportedCoordinateMode: true,
          },
        ],
      };

      const nextProjects = [newProj, ...projects];
      setProjects(nextProjects);
      switchToBuilding(newProjId, newBldId, "view3d", nextProjects);
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Failed to parse .bimsync package.");
    }
  };

  const handleExportBimsync = async (projId = activeProject?.id ?? "", bldId = activeBuilding?.id ?? "") => {
    const p = projects.find((x) => x.id === projId) ?? activeProject;
    if (!p) return;
    const b = p.buildings.find((x) => x.id === bldId) ?? activeBuilding;
    if (!b) return;
    let bytes: Uint8Array;
    try {
      bytes = await (await import('@/lib/bimsync-exporter')).exportBimsyncArchive(
        await hydrateIssueMediaDataUrls(b.issues, { accessToken: isReadOnly ? null : authAccessTokenRef.current }),
        b.lastSync ?? { sourceModelName: `${p.projectCode}_${b.buildingCode}`, sourceHostApp: "BIMUnifiedWebPortal" },
        p.teamMembers
      );
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Could not export issue media.");
      return;
    }
    const copy = new Uint8Array(bytes.length);
    copy.set(bytes);
    const blob = new Blob([copy], { type: "application/octet-stream" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${p.projectCode || "bim"}-${b.buildingCode || "bld"}.bimsync`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const bytesToBase64Browser = (bytes: Uint8Array): string => {
    let bin = "";
    const chunk = 0x8000;
    for (let i = 0; i < bytes.length; i += chunk) {
      bin += String.fromCharCode(...bytes.subarray(i, i + chunk));
    }
    return btoa(bin);
  };

  const base64ToBytesBrowser = (b64: string): Uint8Array => {
    const bin = atob(b64);
    const out = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) {
      out[i] = bin.charCodeAt(i);
    }
    return out;
  };

  const getOutboxUserId = useCallback(() => {
    return authUserRef.current?.id || authUserRef.current?.email || "";
  }, []);

  const recomputePendingOutboxCount = useCallback(() => {
    let count = 0;
    for (const buildingPending of pendingIssueEditsRef.current.values()) {
      for (const edit of buildingPending.values()) {
        if (!edit.accepted) count++;
      }
    }
    pendingOutboxCountRef.current = count;
    setPendingOutboxCount(count);
    if (count === 0) {
      setPendingOutboxError("");
    }
    return count;
  }, []);

  const registerPendingIssueEdit = useCallback((
    buildingId: string,
    issue: BimIssueModel,
    previous?: BimIssueModel,
    outboxMeta?: { projectId?: string; summary?: string },
  ): PendingIssueEdit => {
    const pending = pendingIssueEditsRef.current.get(buildingId) ?? new Map<string, PendingIssueEdit>();
    const existing = pending.get(issue.id);
    const mutation = { issue, previous: existing ? existing.previous : previous };
    pending.set(issue.id, mutation);
    pendingIssueEditsRef.current.set(buildingId, pending);

    const outboxUserId = getOutboxUserId();
    const outboxProjectId = outboxMeta?.projectId ?? activeProjectIdRef.current;
    if (!isReadOnly && outboxUserId && outboxProjectId) {
      const nowUtc = new Date().toISOString();
      void savePendingOutboxEdit({
        schemaVersion: WEB_PENDING_OUTBOX_SCHEMA_VERSION,
        userId: outboxUserId,
        projectId: outboxProjectId,
        buildingId,
        issueId: issue.id,
        issue,
        summary: outboxMeta?.summary || "Web Portal edit",
        queuedAtUtc: nowUtc,
        updatedAtUtc: issue.updatedAtUtc || nowUtc,
        attempts: 0,
      });
    }
    recomputePendingOutboxCount();
    return mutation;
  }, [getOutboxUserId, isReadOnly, recomputePendingOutboxCount]);

  const pushWebUpdatesToCloud = useCallback(
    async (
      projOverride?: ProjectWorkspace,
      bldOverride?: BuildingWorkspace,
      summaryOverride?: string,
      options?: {
        onProgress?: (p: CloudUploadProgress) => void;
        throwOnError?: boolean;
        changedIssueId?: string;
        changedIssueIds?: string[];
        includeExistingImages?: boolean;
        deletedIssueIds?: string[];
        deletion?: IssueDeletion;
        deletedSource?: DeletedSourceTombstone;
        fromDebouncedBatch?: boolean;
      }
    ) => {
      const p = projOverride ?? activeProject;
      const original = bldOverride ?? activeBuilding;
      if (!p || !original || (isReadOnly && !options?.fromDebouncedBatch) ||
          (!authUser?.isDemo && !canEditProjectContent(authUser, p.id, projectMembers))) {
        if (options?.throwOnError) throw new Error(lang === "th" ? "คุณไม่มีสิทธิ์แก้ไขประเด็นในอาคารนี้" : "You do not have permission to edit issues in this building.");
        return;
      }
      const deletion = options?.deletion;
      const deletedId = deletion?.issueId.toLowerCase();
      const withoutDeleted = (issues: BimIssueModel[]) => deletedId
        ? issues.filter((issue) => issue.id.toLowerCase() !== deletedId)
        : issues;
      const explicitIds = new Set(
        [...(options?.changedIssueIds ?? []), options?.changedIssueId].filter((id): id is string => Boolean(id))
      );
      if (explicitIds.size === 0 && (options?.changedIssueIds !== undefined || options?.changedIssueId !== undefined)) return;
      // Keep explicit full uploads (including imports and their tombstones) queued behind the delta.
      if (explicitIds.size === 0) debouncedPushCoalescerRef.current?.flush(original.id);
      const absorbed = explicitIds.size > 0 ? debouncedPushCoalescerRef.current?.takePending(original.id) : null;
      const requested = new Set(explicitIds);
      let b = original;
      if (absorbed) {
        const rows = new Map(original.issues.map((issue) => [issue.id, issue]));
        const replacements = new Map<BimIssueModel, BimIssueModel>();
        const missingRows: BimIssueModel[] = [];
        const pending = pendingIssueEditsRef.current.get(original.id);
        for (const id of absorbed.changedIssueIds) {
          const queued = pending?.get(id)?.issue;
          if (!queued) continue;
          const row = rows.get(id);
          const merged = row && explicitIds.has(id) ? mergeQueuedIssueMetadata(row, queued) : queued;
          rows.set(id, merged);
          requested.add(id);
          if (!row) missingRows.push(merged);
          else if (merged !== row) replacements.set(row, merged);
        }
        if (replacements.size > 0 || missingRows.length > 0) {
          updateBuilding(p.id, original.id, (current) => {
            const currentIds = new Set(current.issues.map((issue) => issue.id));
            return {
              ...current,
              issues: [
                ...current.issues.map((issue) => replacements.get(issue) ?? issue),
                ...missingRows.filter((issue) => !currentIds.has(issue.id)),
              ],
            };
          });
        }
        b = { ...original, issues: [...rows.values()] };
      }
      const editedIssues = b.issues.filter(issue => requested.has(issue.id));
      if (requested.size > 0 && editedIssues.length === 0) return;
      const isDelta = Boolean(deletion) || (editedIssues.length > 0 && (
        options?.changedIssueIds !== undefined || Boolean(absorbed) || issueRevisionsRef.current.has(b.id)
      ));
      const stagedImport = isDelta ? undefined : stagedIssueImportsRef.current.get(b.id);
      const previousIssues = activeProject?.id === p.id && activeBuilding?.id === b.id ? activeBuilding.issues : undefined;
      const mutations = editedIssues.map((issue) => registerPendingIssueEdit(
        b.id,
        issue,
        previousIssues?.find((previous) => previous.id === issue.id),
        { projectId: p.id, summary: summaryOverride || "Web Portal update" }
      ));
      const previousPush = issuePushQueuesRef.current.get(b.id);
      let completePush!: () => void;
      const queuedPush = new Promise<void>((resolve) => { completePush = resolve; });
      issuePushQueuesRef.current.set(b.id, queuedPush);
      await previousPush;
      setCloudSyncBusy(true);
      setSyncError("");
      let accepted = false;
      let lastFailureStatus: number | null = null;
      let lastFailureIsNetwork = false;
      let lastFailureMsg = "";
      try {
        let issuesToExport = editedIssues;
        if (!isDelta) {
          issuesToExport = await hydrateIssueMediaDataUrls(b.issues, { accessToken: authAccessTokenRef.current });
        } else if (options?.includeExistingImages) {
          const mediaIssues = editedIssues.filter((issue) => explicitIds.has(issue.id));
          const hydrated = await hydrateIssueMediaDataUrls(mediaIssues, { imagesOnly: true, accessToken: authAccessTokenRef.current });
          const hydratedById = new Map(hydrated.map((issue) => [issue.id, issue]));
          issuesToExport = editedIssues.map((issue) => hydratedById.get(issue.id) ?? issue);
        }
        const bytes = await (await import('@/lib/bimsync-exporter')).exportBimsyncArchive(
          issuesToExport,
          { ...b.lastSync, packageId: crypto.randomUUID(), sourceModelName: b.lastSync?.sourceModelName || `${p.projectCode}_${b.buildingCode}`, sourceHostApp: "BIMUnifiedWebPortal" },
          // R7: Supabase project_members is the team-directory source of truth; only a Project
          // Admin push may carry team_directory.json (the server strips it from other pushes too).
          (authUser?.isDemo || canManageProjectMembers(authUser, p.id, projectMembers)) ? p.teamMembers : [],
          {
            isDelta,
            deletedIssueIds: Array.from(new Set([...(stagedImport?.deletedIds ?? []), ...(options?.deletedIssueIds ?? [])])),
            deletions: deletion ? [deletion] : undefined,
            deletedSourceTombstones: options?.deletedSource ? [options.deletedSource] : undefined,
            // R11: same-building Cloud channel shared with Navisworks/Revit CloudSyncCoordinator.
            channelId: b.id,
          }
        );
        const mediaImageCount = issuesToExport.reduce((n,issue)=>n+issue.images.filter(im=>im.dataUrl).length,0);
        const afterCount = issuesToExport.reduce(
          (sum, iss) => sum + iss.images.filter((im) => im.imageRole === "After" && im.dataUrl).length,
          0
        );
        const pushedModelName =
          b.lastSync?.sourceModelName || `${p.projectCode}_${b.buildingCode}`;
        const pushedSummary = computeBuildingIssueSummary(withoutDeleted(b.issues), {
          sourceModelName: pushedModelName,
          sourceHostApp: "BIMUnifiedWebPortal",
        });

        const baseRevisionBeforePush = issueRevisionsRef.current.get(b.id)?.revision;
        const recordSuccessfulPush = (finalPkgId?: string, canonicalDisplayIds?: Record<string, string>) => {
          accepted = true;
          // R2: the server owns display ids; adopt any canonical renumber of optimistic Web numbers.
          const canonicalIssues = applyCanonicalDisplayIds(withoutDeleted(b.issues), canonicalDisplayIds);
          acceptedIssuePushesRef.current.set(b.id, {});
          if (deletion && deletedId) {
            const tombstones = legacyIssueTombstonesRef.current.get(b.id) ?? new Set<string>();
            tombstones.add(deletedId);
            legacyIssueTombstonesRef.current.set(b.id, tombstones);
            pendingIssueEditsRef.current.get(b.id)?.delete(deletion.issueId);
            issueRevisionsRef.current.delete(b.id);
          }
          const withSourceTombstone = (lastSync: BuildingWorkspace["lastSync"]) => {
            const source = options?.deletedSource;
            if (!source) return lastSync;
            const deletedSourceTombstones = new Map(lastSync?.deletedSourceTombstones?.map((t) => [t.issueId.toLowerCase(), t]));
            deletedSourceTombstones.set(source.issueId.toLowerCase(), source);
            return {
              ...(lastSync ?? { packageId: finalPkgId ?? "", sourceModelName: pushedModelName, sourceHostApp: "BIMUnifiedWebPortal",
                coordinateMode: "Shared" as const, issueCount: canonicalIssues.length, imageCount: 0, beforeCount: 0,
                afterCount: 0, teamMemberCount: 0, tombstoneCount: 1 }),
              deletedSourceTombstones: [...deletedSourceTombstones.values()],
            };
          };
          const pendingForBuilding = pendingIssueEditsRef.current.get(b.id);
          for (const mutation of mutations) {
            markPendingEditAccepted(mutation, pendingForBuilding, {
              baseRevision: baseRevisionBeforePush,
              packageId: finalPkgId,
              canonicalDisplayIds,
            });
          }
          const outboxUserId = getOutboxUserId();
          if (outboxUserId) {
            const expectedMap: Record<string, string> = {};
            const idsToRemove: string[] = [];
            for (const mutation of mutations) {
              idsToRemove.push(mutation.issue.id);
              if (mutation.issue.updatedAtUtc) {
                expectedMap[mutation.issue.id] = mutation.issue.updatedAtUtc;
              }
            }
            if (deletion?.issueId) {
              idsToRemove.push(deletion.issueId);
            }
            if (idsToRemove.length > 0) {
              void removePendingOutboxEdits(outboxUserId, b.id, idsToRemove, {
                expectedUpdatedAtUtcByIssueId: expectedMap,
              });
            }
          }
          recomputePendingOutboxCount();
          setPendingOutboxError("");
          const nowPushUtc = new Date().toISOString();
          if (finalPkgId) {
            seenCloudPackageIdsRef.current.add(finalPkgId);
          }
          if (stagedImport && stagedImport === stagedIssueImportsRef.current.get(b.id)) {
            stagedIssueImportsRef.current.delete(b.id);
            issueRevisionsRef.current.delete(b.id);
          }
          const nextSummary: BuildingIssueSummary = {
            ...pushedSummary,
            ...(finalPkgId ? { lastPackageId: finalPkgId } : {}),
            lastSyncUtc: nowPushUtc,
          };
          updateBuilding(p.id, b.id, (curBld) => ({
            ...curBld,
            issues: applyCanonicalDisplayIds(withoutDeleted(curBld.issues), canonicalDisplayIds),
            lastSync: withSourceTombstone(curBld.lastSync),
            issueSummary: nextSummary,
            ...(finalPkgId ? { latestCloudPackageId: finalPkgId } : {}),
          }));
          // Keep the accepted edit visible on reload but request a fresh server revision.
          const legacyTombstones = legacyIssueTombstonesRef.current.get(b.id);
          void saveCachedBuildingIssues({
            schemaVersion: BUILDING_CACHE_SCHEMA_VERSION, projectId: p.id, buildingId: b.id,
            savedAtUtc: nowPushUtc, lastPullUtc: lastPullUtcByBuildingRef.current.get(b.id) || "",
            seenPackageIds: Array.from(seenCloudPackageIdsRef.current),
            ...(legacyTombstones ? { legacyTombstoneIds: Array.from(legacyTombstones) } : {}),
            issues: canonicalIssues, lastSync: withSourceTombstone(b.lastSync), teamMembers: p.teamMembers, issueSummary: nextSummary,
          });
          setLastCloudPushUtc(nowPushUtc);
        };

        let pushedViaR2 = false;
        let presignedPackageId: string | undefined;
        let r2ErrMsg = "";
        const authHdrs: Record<string, string> = authAccessTokenRef.current
          ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
          : {};

        options?.onProgress?.({
          stage: "presign",
          loadedBytes: 0,
          totalBytes: bytes.byteLength,
          percent: 0,
        });

        try {
          const preRes = await authFetch(
            "/api/cloud-sync/presign",
            {
              method: "POST",
              headers: { "Content-Type": "application/json", ...authHdrs },
              body: JSON.stringify({
                projectId: p.id,
                buildingId: b.id,
                client: "web",
                staged: true,
              }),
            },
            { mode: "interactive" }
          );
          if (preRes.ok) {
            const preData = (await preRes.json()) as {
              mode?: "r2" | "inline";
              packageId?: string;
              storageKey?: string;
              uploadUrl?: string;
              uploadReceipt?: string;
            };
            presignedPackageId = preData.packageId;
            if (preData.mode === "r2" && preData.uploadUrl && preData.storageKey) {
              const rawBlob = new Blob([bytes.buffer as ArrayBuffer], {
                type: "application/octet-stream",
              });
              const putRes = await uploadFileToPresignedUrl(
                preData.uploadUrl,
                rawBlob,
                (prog) => {
                  options?.onProgress?.({
                    stage: "uploading",
                    loadedBytes: prog.loadedBytes,
                    totalBytes: prog.totalBytes,
                    percent: prog.percent,
                  });
                }
              );
              if (putRes.ok) {
                options?.onProgress?.({
                  stage: "saving",
                  loadedBytes: bytes.byteLength,
                  totalBytes: bytes.byteLength,
                  percent: 100,
                });
                const commitRes = await authFetch(
                  "/api/cloud-sync/web-push",
                  {
                    method: "POST",
                    headers: { "Content-Type": "application/json", ...authHdrs },
                    body: JSON.stringify({
                      projectId: p.id,
                      buildingId: b.id,
                      packageId: preData.packageId,
                      sourceModelName: pushedModelName,
                      actor: authUser?.displayName || "Web Modeler",
                      issueCount: issuesToExport.length,
                      afterCount, mediaImageCount,
                      summary:
                        summaryOverride ||
                        `Web Portal update (${b.issues.length} issue(s)) by ${authUser?.displayName || "Web Modeler"}`,
                      storageProvider: "r2",
                      storageKey: preData.storageKey,
                      uploadReceipt: preData.uploadReceipt,
                      byteSize: bytes.byteLength,
                      issueSummary: pushedSummary,
                      isDelta,
                    }),
                  },
                  { mode: "interactive" }
                );
                if (commitRes.ok) {
                  const commitData = (await commitRes.json().catch(() => ({}))) as {
                    packageId?: string;
                    canonicalDisplayIds?: Record<string, string>;
                  };
                  const committedPkgId = commitData.packageId || preData.packageId;
                  pushedViaR2 = true;
                  recordSuccessfulPush(committedPkgId, commitData.canonicalDisplayIds);
                } else {
                  const errBody = (await commitRes.json().catch(() => ({}))) as { error?: string };
                  const errMsg =
                    errBody.error ||
                    `Failed to save .bimsync metadata to Supabase (HTTP ${commitRes.status})`;
                  lastFailureStatus = commitRes.status;
                  lastFailureIsNetwork = false;
                  lastFailureMsg = errMsg;
                  if (commitRes.status >= 400) {
                    setSyncError(errMsg);
                    if (options?.throwOnError) {
                      throw new Error(errMsg);
                    }
                    return;
                  }
                }
              } else {
                r2ErrMsg =
                  lang === "th"
                    ? `อัปโหลด .bimsync ขึ้น Cloudflare R2 ไม่สำเร็จ (HTTP ${putRes.status})`
                    : `R2 upload failed for .bimsync (HTTP ${putRes.status})`;
                lastFailureStatus = putRes.status;
                lastFailureMsg = r2ErrMsg;
                if (options?.throwOnError) {
                  throw new Error(r2ErrMsg);
                }
              }
            }
          } else {
            const preErr = (await preRes.json().catch(() => ({}))) as { error?: string };
            if (preRes.status >= 400 && preRes.status !== 503) {
              r2ErrMsg = preErr.error || `Cloud presign failed (HTTP ${preRes.status})`;
              lastFailureStatus = preRes.status;
              lastFailureMsg = r2ErrMsg;
              if (options?.throwOnError) {
                throw new Error(r2ErrMsg);
              }
            }
          }
        } catch (r2Err) {
          r2ErrMsg =
            r2Err instanceof Error
              ? r2Err.message
              : "Network error while uploading .bimsync to Cloudflare R2.";
          if (lastFailureStatus === null) {
            lastFailureIsNetwork = true;
          }
          if (!lastFailureMsg) {
            lastFailureMsg = r2ErrMsg;
          }
          if (options?.throwOnError) {
            throw r2Err instanceof Error ? r2Err : new Error(r2ErrMsg);
          }
        }

        if (!pushedViaR2) {
          if (bytes.byteLength > 3 * 1024 * 1024) {
            const sizeMsg =
              lang === "th"
                ? `แพ็กเกจ .bimsync (${(bytes.byteLength / 1024 / 1024).toFixed(1)} MB) ใหญ่เกินขีดจำกัด API (โปรดตรวจสอบ Cloudflare R2 / CORS)`
                : `Cloud Sync package (${(bytes.byteLength / 1024 / 1024).toFixed(1)} MB) exceeds serverless API limit (verify Cloudflare R2 / CORS).`;
            if (!lastFailureMsg) {
              lastFailureMsg = r2ErrMsg || sizeMsg;
            }
            if (lastFailureStatus === null && !lastFailureIsNetwork) {
              lastFailureStatus = 413;
            }
            setSyncError(r2ErrMsg || sizeMsg);
            if (options?.throwOnError) {
              throw new Error(r2ErrMsg || sizeMsg);
            }
            return;
          }
          options?.onProgress?.({
            stage: "saving",
            loadedBytes: bytes.byteLength,
            totalBytes: bytes.byteLength,
            percent: 100,
          });
          const res = await authFetch(
            "/api/cloud-sync/web-push",
            {
              method: "POST",
              headers: { "Content-Type": "application/json", ...authHdrs },
              body: JSON.stringify({
                projectId: p.id,
                buildingId: b.id,
                packageId: presignedPackageId,
                sourceModelName: pushedModelName,
                actor: authUser?.displayName || "Web Modeler",
                issueCount: issuesToExport.length,
                afterCount, mediaImageCount,
                summary:
                  summaryOverride ||
                  `Web Portal update (${b.issues.length} issue(s)) by ${authUser?.displayName || "Web Modeler"}`,
                packageBase64: bytesToBase64Browser(bytes),
                issueSummary: pushedSummary,
                isDelta,
              }),
            },
            { mode: "interactive" }
          );
          if (res.ok) {
            const inlineData = (await res.json().catch(() => ({}))) as {
              packageId?: string;
              canonicalDisplayIds?: Record<string, string>;
            };
            const inlinePkgId = inlineData.packageId || presignedPackageId;
            recordSuccessfulPush(inlinePkgId, inlineData.canonicalDisplayIds);
          } else {
            const errBody = (await res.json().catch(() => ({}))) as { error?: string };
            const errMsg =
              errBody.error ||
              (lang === "th"
                ? `บันทึก .bimsync ลง Cloud ไม่สำเร็จ (HTTP ${res.status})`
                : `Failed to save .bimsync package (HTTP ${res.status})`);
            lastFailureStatus = res.status;
            lastFailureIsNetwork = false;
            lastFailureMsg = errMsg;
            setSyncError(errMsg);
            if (options?.throwOnError) {
              throw new Error(errMsg);
            }
          }
        }
      } catch (err) {
        const msg =
          err instanceof Error
            ? err.message
            : lang === "th"
              ? "อัปโหลด .bimsync ขึ้น Cloud ไม่สำเร็จ"
              : "Failed to upload .bimsync package to Cloud.";
        if (lastFailureStatus === null) {
          lastFailureIsNetwork = true;
        }
        if (!lastFailureMsg) {
          lastFailureMsg = msg;
        }
        setSyncError(msg);
        if (options?.throwOnError) {
          throw err instanceof Error ? err : new Error(msg);
        }
      } finally {
        if (!accepted && mutations.length > 0) {
          const transient = isTransientPushError(lastFailureStatus, lastFailureIsNetwork);
          const outboxUserId = getOutboxUserId();
          if (!transient) {
            const discardedIds: string[] = [];
            const discardedMap: Record<string, string> = {};
            for (const mutation of mutations) {
              const editedIssue = mutation.issue;
              const pending = pendingIssueEditsRef.current.get(b.id);
              if (discardFailedIssueEdit(pending, editedIssue.id, mutation)) {
                discardedIds.push(editedIssue.id);
                if (editedIssue.updatedAtUtc) {
                  discardedMap[editedIssue.id] = editedIssue.updatedAtUtc;
                }
                issueRevisionsRef.current.delete(b.id);
                const previous = mutation.previous;
                updateBuilding(p.id, b.id, (current) => ({
                  ...current,
                  issues: current.issues.flatMap(issue => issue !== editedIssue ? [issue] : previous ? [previous] : []),
                }));
              }
            }
            if (outboxUserId && discardedIds.length > 0) {
              void removePendingOutboxEdits(outboxUserId, b.id, discardedIds, {
                expectedUpdatedAtUtcByIssueId: discardedMap,
              });
            }
          } else {
            const failedIds = mutations.map((m) => m.issue.id);
            if (outboxUserId && failedIds.length > 0) {
              void markPendingOutboxError(outboxUserId, b.id, failedIds, lastFailureMsg);
            }
            if (lastFailureMsg) {
              setPendingOutboxError(lastFailureMsg);
            }
          }
        }
        recomputePendingOutboxCount();
        setCloudSyncBusy(false);
        completePush();
        if (issuePushQueuesRef.current.get(b.id) === queuedPush) issuePushQueuesRef.current.delete(b.id);
      }
    },
    [activeProject, activeBuilding, isReadOnly, authUser, projectMembers, lang, registerPendingIssueEdit, updateBuilding, authFetch, getOutboxUserId, recomputePendingOutboxCount]
  );

  const pushWebUpdatesRef = useRef(pushWebUpdatesToCloud);
  pushWebUpdatesRef.current = pushWebUpdatesToCloud;

  const getIssueForEdit = useCallback((building: BuildingWorkspace, issueId: string) => {
    const row = building.issues.find((issue) => issue.id === issueId);
    const pending = pendingIssueEditsRef.current.get(building.id)?.get(issueId);
    return row && pending && !pending.accepted ? pending.issue : row;
  }, []);

  const queueDebouncedWebPush = useCallback((
    project: ProjectWorkspace,
    building: BuildingWorkspace,
    summary: string,
    changedIssueId: string,
  ) => {
    if (!project || !building || !changedIssueId || effectiveReadOnly) return;
    const editedIssue = building.issues.find((issue) => issue.id === changedIssueId);
    if (!editedIssue) return;
    const previous = activeBuilding?.id === building.id
      ? activeBuilding.issues.find((issue) => issue.id === changedIssueId)
      : undefined;
    registerPendingIssueEdit(building.id, editedIssue, previous, {
      projectId: project.id,
      summary,
    });
    debouncedPushCoalescerRef.current ??= createDebouncedPushCoalescer<ProjectWorkspace, BuildingWorkspace>({
      onFlush(batch) {
        const pending = pendingIssueEditsRef.current.get(batch.building.id);
        const rows = new Map(batch.building.issues.map((issue) => [issue.id, issue]));
        const changedIssueIds = batch.changedIssueIds.filter((id) => {
          const edit = pending?.get(id);
          if (!edit) return false;
          rows.set(id, edit.issue);
          return true;
        });
        if (changedIssueIds.length > 0) {
          return pushWebUpdatesRef.current(batch.project, { ...batch.building, issues: [...rows.values()] },
            batch.summary, { changedIssueIds, fromDebouncedBatch: true });
        }
      },
    });
    debouncedPushCoalescerRef.current.enqueue(building.id, { project, building, changedIssueId, summary });
  }, [activeBuilding, effectiveReadOnly, registerPendingIssueEdit]);

  const retryPendingOutboxNow = useCallback(async () => {
    if (isReadOnly) return;
    debouncedPushCoalescerRef.current?.flushAll();
    const curProjects = projectsRef.current;
    const tasks: Promise<void>[] = [];
    for (const [bId, pendingMap] of pendingIssueEditsRef.current.entries()) {
      const unaccepted = Array.from(pendingMap.values()).filter((edit) => !edit.accepted);
      if (unaccepted.length === 0 || issuePushQueuesRef.current.has(bId)) continue;
      let targetProj: ProjectWorkspace | undefined;
      let targetBld: BuildingWorkspace | undefined;
      for (const proj of curProjects) {
        const found = proj.buildings.find((bld) => bld.id === bId);
        if (found) {
          targetProj = proj;
          targetBld = found;
          break;
        }
      }
      if (!targetProj || !targetBld) continue;
      const mergedIssues = overlayPendingIssueEdits(
        targetBld.issues,
        new Map(unaccepted.map((e) => [e.issue.id, e])),
        new Set()
      );
      tasks.push(
        pushWebUpdatesRef.current(
          targetProj,
          { ...targetBld, issues: mergedIssues },
          undefined,
          { changedIssueIds: unaccepted.map((e) => e.issue.id), fromDebouncedBatch: true }
        )
      );
    }
    if (tasks.length > 0) {
      await Promise.allSettled(tasks);
    }
  }, [isReadOnly]);

  useEffect(() => {
    const flushWhenHidden = () => {
      if (document.visibilityState === "hidden") debouncedPushCoalescerRef.current?.flushAll();
    };
    const flushOnPageHide = () => {
      debouncedPushCoalescerRef.current?.flushAll();
    };
    const handleBeforeUnload = (e: BeforeUnloadEvent) => {
      const hasPendingWork =
        pendingOutboxCountRef.current > 0 ||
        cloudSyncBusyRef.current ||
        Boolean(debouncedPushCoalescerRef.current?.hasPending());
      if (!hasPendingWork) return;
      debouncedPushCoalescerRef.current?.flushAll();
      e.preventDefault();
      e.returnValue = "";
    };
    const handleOnline = () => {
      if (pendingOutboxCountRef.current > 0) {
        void retryPendingOutboxNow();
      }
    };
    document.addEventListener("visibilitychange", flushWhenHidden);
    window.addEventListener("pagehide", flushOnPageHide);
    window.addEventListener("beforeunload", handleBeforeUnload);
    window.addEventListener("online", handleOnline);
    return () => {
      document.removeEventListener("visibilitychange", flushWhenHidden);
      window.removeEventListener("pagehide", flushOnPageHide);
      window.removeEventListener("beforeunload", handleBeforeUnload);
      window.removeEventListener("online", handleOnline);
      debouncedPushCoalescerRef.current?.flushAll();
    };
  }, [retryPendingOutboxNow]);

  useEffect(() => {
    const buildingId = activeBuilding?.id;
    return () => {
      if (buildingId) debouncedPushCoalescerRef.current?.flush(buildingId);
    };
  }, [activeBuilding?.id]);

  const hydrateAndReplayBuildingOutbox = useCallback(async (params: {
    project: ProjectWorkspace;
    building: BuildingWorkspace;
    baseIssues: BimIssueModel[];
    deletedIds: ReadonlySet<string>;
    isCurrentPull: () => boolean;
  }): Promise<{ overlaidIssues?: BimIssueModel[] }> => {
    const { project: proj, building: bld, baseIssues, deletedIds, isCurrentPull } = params;
    const outboxUserId = getOutboxUserId();
    const curUser = authUserRef.current;
    const canReplayOutbox =
      !isReadOnly &&
      Boolean(outboxUserId) &&
      Boolean(curUser) &&
      (curUser!.isDemo || canEditProjectContent(curUser, proj.id, projectMembersRef.current));
    if (!canReplayOutbox || hydratedOutboxBuildingsRef.current.has(bld.id)) {
      return {};
    }
    const persisted = await loadPendingOutboxForBuilding(outboxUserId, bld.id);
    if (!isCurrentPull()) return {};
    hydratedOutboxBuildingsRef.current.add(bld.id);
    if (persisted.length === 0) return {};

    const { toReplay, staleIds } = filterRecoverableOutboxEntries(persisted, {
      serverIssues: baseIssues,
      deletedIssueIds: deletedIds,
    });
    if (staleIds.length > 0) {
      void removePendingOutboxEdits(outboxUserId, bld.id, staleIds);
    }
    if (toReplay.length === 0) return {};

    let pending = pendingIssueEditsRef.current.get(bld.id);
    if (!pending) {
      pending = new Map<string, PendingIssueEdit>();
      pendingIssueEditsRef.current.set(bld.id, pending);
    }
    const baseById = new Map(baseIssues.map((iss) => [iss.id, iss]));
    const newlyHydrated: WebPendingOutboxEntry[] = [];
    for (const entry of toReplay) {
      if (!pending.has(entry.issueId)) {
        pending.set(entry.issueId, {
          issue: entry.issue,
          previous: baseById.get(entry.issueId),
        });
        newlyHydrated.push(entry);
      }
    }
    const overlaidIssues = overlayPendingIssueEdits(baseIssues, pending, deletedIds);
    recomputePendingOutboxCount();

    if (
      newlyHydrated.length > 0 &&
      !reAuthModalOpenRef.current &&
      !issuePushQueuesRef.current.has(bld.id) &&
      !replayingOutboxBuildingsRef.current.has(bld.id) &&
      (typeof navigator === "undefined" || navigator.onLine !== false)
    ) {
      replayingOutboxBuildingsRef.current.add(bld.id);
      const replayIds = newlyHydrated.map((entry) => entry.issueId);
      const replaySummary = newlyHydrated[0].summary;
      void Promise.resolve()
        .then(() =>
          pushWebUpdatesRef.current(proj, { ...bld, issues: overlaidIssues }, replaySummary, {
            changedIssueIds: replayIds,
            fromDebouncedBatch: true,
          })
        )
        .finally(() => {
          replayingOutboxBuildingsRef.current.delete(bld.id);
        });
    }

    return { overlaidIssues };
  }, [getOutboxUserId, isReadOnly, recomputePendingOutboxCount]);

  const pullCloudUpdatesForBuilding = useCallback(
    async (
      p: ProjectWorkspace,
      b: BuildingWorkspace,
      { silent = false, forceFull = false }: { silent?: boolean; forceFull?: boolean } = {}
    ) => {
      if (!p || !b || cloudPullInFlightRef.current.has(b.id)) return;
      if (silent && reAuthModalOpenRef.current) return;
      let completePull!: () => void;
      cloudPullInFlightRef.current.set(b.id, new Promise<void>((resolve) => { completePull = resolve; }));
      const accessToken = authAccessTokenRef.current;
      const pullUserId = authUserRef.current?.id ?? null;
      const cacheGeneration = issueCacheGenerationRef.current;
      const acceptedPush = acceptedIssuePushesRef.current.get(b.id);
      const isCurrentPull = () =>
        (authUserRef.current?.id ?? null) === pullUserId &&
        issueCacheGenerationRef.current === cacheGeneration &&
        acceptedIssuePushesRef.current.get(b.id) === acceptedPush;
      const authHeaders = accessToken ? { Authorization: `Bearer ${accessToken}` } : undefined;
      let wasEmpty = b.issues.length === 0;
      const markLoad = (state: "loaded" | "error") => {
        if (!isCurrentPull()) return;
        setIssueLoadStates((prev) => prev[b.id] === state ? prev : { ...prev, [b.id]: state });
      };
      let showedBusy = !silent;
      if (showedBusy) {
        setCloudSyncBusy(true);
      }
      try {
        const cacheKey = `${p.id}/${b.id}`;
        let cacheLoad = issueCacheLoadsRef.current.get(cacheKey);
        if (!cacheLoad) {
          cacheLoad = loadCachedBuildingIssues(b.id);
          issueCacheLoadsRef.current.set(cacheKey, cacheLoad);
        }
        const cached = await cacheLoad;
        if (!isCurrentPull()) return;
        issueCacheLoadsRef.current.set(cacheKey, Promise.resolve(null));
        if (cached?.projectId === p.id && !issueRevisionsRef.current.has(b.id)) {
          if (cached.legacyTombstoneIds) {
            legacyIssueTombstonesRef.current.set(b.id, new Set([
              ...(legacyIssueTombstonesRef.current.get(b.id) ?? []), ...cached.legacyTombstoneIds,
            ]));
          }
          if (cached.revision !== undefined) {
            issueRevisionsRef.current.set(b.id, {
              revision: cached.revision, mediaExpiresAtUtc: cached.mediaExpiresAtUtc || "",
            });
          }
          if (wasEmpty && cached.issues.length) {
            wasEmpty = false;
            setProjects((prev) => prev.map((proj) => proj.id !== p.id ? proj : ({
              ...proj,
              teamMembers: proj.teamMembers.length ? proj.teamMembers : cached.teamMembers ?? [],
              buildings: proj.buildings.map((current) => current.id !== b.id || current.issues.length ? current : ({
                ...current, issues: cached.issues, lastSync: cached.lastSync,
                issueSummary: cached.issueSummary, isImportedCoordinateMode: current.rooms.length === 0,
              })),
            })));
          }
        }

        const version = issueRevisionsRef.current.get(b.id);
        const stagedAtFetch = stagedIssueImportsRef.current.get(b.id);
        const sinceRevision = !forceFull && version && Date.parse(version.mediaExpiresAtUtc) > Date.now() + 120000
          ? version.revision : undefined;
        const snapshotParams = new URLSearchParams({
          projectId: p.id, buildingId: b.id,
          ...(sinceRevision !== undefined ? { sinceRevision: String(sinceRevision) } : {})
        });
        const snapshotRes = await authFetch(
          `/api/issues?${snapshotParams}`,
          { cache: "no-store", headers: authHeaders },
          { mode: silent ? "background" : "interactive" }
        );
        if (!snapshotRes.ok) throw new Error(isTH ? "โหลดประเด็นไม่สำเร็จ ระบบจะลองอีกครั้ง" : "Could not load issues. Retrying automatically.");
        const snapshot = await snapshotRes.json() as BuildingIssueSnapshotPayload |
        { fallbackToLegacyPull: true } | { unchanged: true; serverTimeUtc: string };
        if (!isCurrentPull()) return;
        if (!("fallbackToLegacyPull" in snapshot)) {
          markLoad("loaded");
          if ("unchanged" in snapshot) {
            const baseForUnchanged = b.issues.length ? b.issues : cached?.projectId === p.id ? cached.issues : [];
            const unchangedDeletes = legacyIssueTombstonesRef.current.get(b.id) ?? new Set<string>();
            const { overlaidIssues } = await hydrateAndReplayBuildingOutbox({
              project: p,
              building: b,
              baseIssues: baseForUnchanged,
              deletedIds: unchangedDeletes,
              isCurrentPull,
            });
            if (!isCurrentPull()) return;
            if (overlaidIssues) {
              setProjects((prev) => prev.map((proj) => proj.id !== p.id ? proj : ({
                ...proj,
                buildings: proj.buildings.map((current) => current.id !== b.id ? current : ({
                  ...current,
                  issues: overlaidIssues,
                  issueSummary: computeBuildingIssueSummary(overlaidIssues, current.issueSummary ?? undefined),
                })),
              })));
            }
            if (!silent) setLastCloudPullUtc(snapshot.serverTimeUtc);
            return;
          }
          const pending = pendingIssueEditsRef.current.get(b.id);
          const latestStage = stagedIssueImportsRef.current.get(b.id);
          const staged = latestStage ?? stagedAtFetch;
          const committedDeletes = new Set([
            ...(legacyIssueTombstonesRef.current.get(b.id) ?? []),
            ...(snapshot.deletedIssueIds ?? []).map((id) => id.toLowerCase()),
            ...(snapshot.lastSync?.deletedSourceTombstones?.map((entry) => entry.issueId.toLowerCase()) ?? []),
          ]);
          legacyIssueTombstonesRef.current.set(b.id, committedDeletes);
          const projectedIssues = snapshot.issues
            .filter((issue) => !committedDeletes.has(issue.id.toLowerCase()))
            .map((issue) => {
              const match = autoMatchIssueToRoom(issue, b.floors, b.rooms);
              return { ...issue, floorId: match.floorId, roomId: match.roomId, pin2dXPct: match.xPct, pin2dYPct: match.yPct };
            });
          const issuesWithImports = staged
            ? mergeImportedIssues(b.id, projectedIssues, Array.from(staged.issues.values()), Array.from(staged.deletedIds))
            : projectedIssues;
          const deletedIds = new Set([
            ...committedDeletes,
            ...Array.from(staged?.deletedIds ?? [], (id) => id.toLowerCase()),
          ]);
          const projectedById = new Map(projectedIssues.map((issue) => [issue.id, issue]));
          if (pending?.size) {
            for (const [id, edit] of pending) {
              if (
                shouldEvictAcceptedPendingEdit(edit, {
                  deletedIds,
                  projected: projectedById.get(id),
                  snapshotRevision: snapshot.revision,
                  watermarkPackageId: snapshot.watermarkPackageId,
                })
              ) {
                pending.delete(id);
              }
            }
          }
          const { overlaidIssues } = await hydrateAndReplayBuildingOutbox({
            project: p,
            building: b,
            baseIssues: issuesWithImports,
            deletedIds,
            isCurrentPull,
          });
          if (!isCurrentPull()) return;
          const issueRows = overlaidIssues
            ?? (pending?.size ? overlayPendingIssueEdits(issuesWithImports, pending, deletedIds) : issuesWithImports);
          recomputePendingOutboxCount();
          if (!stagedAtFetch || latestStage) {
            issueRevisionsRef.current.set(b.id, { revision: snapshot.revision, mediaExpiresAtUtc: snapshot.mediaExpiresAtUtc });
          }
          setProjects((prev) => prev.map((proj) => proj.id !== p.id ? proj : ({
            ...proj,
            teamMembers: !staged && snapshot.teamMembers.length ? snapshot.teamMembers : proj.teamMembers,
            buildings: proj.buildings.map((current) => current.id !== b.id ? current : ({
              ...current, issues: issueRows,
              lastSync: staged ? current.lastSync : snapshot.lastSync,
              issueSummary: staged ? computeBuildingIssueSummary(issueRows, snapshot.issueSummary) : snapshot.issueSummary,
              latestCloudPackageId: snapshot.watermarkPackageId || current.latestCloudPackageId,
              isImportedCoordinateMode: current.rooms.length === 0,
            })),
          })));
          if (acceptedPush === acceptedIssuePushesRef.current.get(b.id)) void saveCachedBuildingIssues({
            schemaVersion: BUILDING_CACHE_SCHEMA_VERSION, projectId: p.id, buildingId: b.id,
            savedAtUtc: snapshot.serverTimeUtc, lastPullUtc: snapshot.watermarkCreatedAtUtc || "",
            revision: snapshot.revision, watermarkPackageId: snapshot.watermarkPackageId,
            mediaExpiresAtUtc: snapshot.mediaExpiresAtUtc, seenPackageIds: [],
            legacyTombstoneIds: Array.from(committedDeletes),
            issues: projectedIssues, lastSync: snapshot.lastSync,
            teamMembers: snapshot.teamMembers, issueSummary: snapshot.issueSummary,
          });
          if (!silent || version?.revision !== snapshot.revision) setLastCloudPullUtc(snapshot.serverTimeUtc);
          return;
        }

        issueRevisionsRef.current.delete(b.id);
        // Old v2 records have no tombstone checkpoint and may have lost their inline media.
        const legacyCache = cached?.projectId === p.id && cached.legacyTombstoneIds ? cached : undefined;
        if (legacyCache && !lastPullUtcByBuildingRef.current.has(b.id)) {
          lastPullUtcByBuildingRef.current.set(b.id, legacyCache.lastPullUtc);
          legacyIssueTombstonesRef.current.set(b.id, new Set([
            ...(legacyIssueTombstonesRef.current.get(b.id) ?? []), ...legacyCache.legacyTombstoneIds!,
          ]));
          for (const id of legacyCache.seenPackageIds) seenCloudPackageIdsRef.current.add(id);
        }
        const cachedSince = !forceFull ? lastPullUtcByBuildingRef.current.get(b.id) : undefined;
        const canUseIncrementalSince = Boolean(
          cachedSince && (b.issues.length > 0 || seenCloudPackageIdsRef.current.size > 0)
        );
        const sp = new URLSearchParams({
          projectId: p.id,
          buildingId: b.id,
          client: "web",
          includeSelf: "1",
          ...(canUseIncrementalSince && cachedSince ? { since: cachedSince } : {}),
        });
        const res = await authFetch(
          `/api/cloud-sync/pull?${sp.toString()}`,
          {
            cache: "no-store",
            headers: authHeaders,
          },
          { mode: silent ? "background" : "interactive" }
        );
        if (!res.ok) throw new Error(isTH ? "โหลดประเด็นไม่สำเร็จ ระบบจะลองอีกครั้ง" : "Could not load issues. Retrying automatically.");
        const data = (await res.json()) as {
          packages?: CloudSyncPackageItem[];
          serverTimeUtc?: string;
        };

        if (!isCurrentPull()) return;
        const unseen = (data.packages ?? []).filter(
          (pkg) => pkg.packageId && !seenCloudPackageIdsRef.current.has(pkg.packageId)
        );
        if (!silent || unseen.length > 0) {
          setLastCloudPullUtc(data.serverTimeUtc || new Date().toISOString());
        }
        if (unseen.length === 0) {
          markLoad("loaded");
          return;
        }

        if (!showedBusy) {
          showedBusy = true;
          setCloudSyncBusy(true);
        }

        const parsedPackages: Array<{ pkg: CloudSyncPackageItem; parsed: ParsedBimsyncPackage }> =
          [];

        let firstDlError: string | null = null;
        const downloadedResults = await mapWithConcurrency(unseen, 5, async (pkg) => {
          let bytes: Uint8Array | null = null;
          if (pkg.downloadUrl) {
            try {
              const dlRes = await fetch(pkg.downloadUrl);
              if (!dlRes.ok) {
                if (!firstDlError) {
                  firstDlError = isTH
                    ? `ดาวน์โหลดแพ็กเกจ .bimsync จาก Cloudflare R2 ไม่สำเร็จ (HTTP ${dlRes.status} — ตรวจสอบ CORS หรือการเชื่อมต่อ)`
                    : `Failed to download .bimsync package from Cloudflare R2 (HTTP ${dlRes.status}).`;
                }
                return null;
              }
              bytes = new Uint8Array(await dlRes.arrayBuffer());
            } catch {
              if (!firstDlError) {
                firstDlError = isTH
                  ? "ดาวน์โหลดแพ็กเกจ .bimsync จาก Cloudflare R2 ไม่สำเร็จ (ตรวจสอบ CORS หรือการเชื่อมต่อ)"
                  : "Failed to download .bimsync package from Cloudflare R2 (check CORS or network).";
              }
              return null;
            }
          }
          if (!bytes && pkg.packageBase64) {
            bytes = base64ToBytesBrowser(pkg.packageBase64);
          }
          if (!bytes) return null;

          try {
            const parsed = await (await import('@/lib/bimsync-parser')).parseBimsyncArchive(bytes, b.floors, b.rooms, true);
            return { pkg, parsed };
          } catch {
            return null;
          }
        });
        if (!isCurrentPull()) return;

        if (firstDlError && (!silent || wasEmpty)) {
          setSyncError(firstDlError);
        }

        for (const entry of downloadedResults) {
          if (!entry) break;
          const { pkg, parsed } = entry;
          seenCloudPackageIdsRef.current.add(pkg.packageId);
          parsedPackages.push({ pkg, parsed });
        }

        if (parsedPackages.length > 0) {
          const latestParsedPkg = parsedPackages[parsedPackages.length - 1].pkg;
          const nextPullUtc =
            latestParsedPkg.createdAtUtc || data.serverTimeUtc || new Date().toISOString();
          lastPullUtcByBuildingRef.current.set(b.id, nextPullUtc);

          let computedMergedIssues = b.issues.length ? b.issues : cached?.projectId === p.id ? cached.issues : [];
          let computedLatestSync = b.lastSync;
          let computedTeamMembers = p.teamMembers;
          const pastTombstones = legacyIssueTombstonesRef.current.get(b.id) ?? new Set<string>();
          const tombstones = new Set(pastTombstones);
          for (const { pkg: parsedPkg, parsed } of parsedPackages) {
            computedLatestSync = mergeSourceHistory(computedLatestSync,computedMergedIssues,parsed);
            if (parsed.issues.length > 0 || parsed.deletedIssueIds.length > 0) {
              parsed.deletedIssueIds.forEach((id) => tombstones.add(id.toLowerCase()));
              computedMergedIssues = mergeProjectedIssues(
                computedMergedIssues,
                parsed.issues,
                Array.from(tombstones),
                { serverReceivedAtUtc: parsedPkg.createdAtUtc }
              );
            }
            if (parsed.teamMembers.length > 0) {
              computedTeamMembers = parsed.teamMembers;
            }

          }
          legacyIssueTombstonesRef.current.set(b.id, tombstones);
          const pending = pendingIssueEditsRef.current.get(b.id);
          const mergedById = new Map(computedMergedIssues.map((iss) => [iss.id, iss]));
          if (pending?.size) {
            const pulledPkgIds = new Set(parsedPackages.map(({ pkg }) => pkg.packageId).filter(Boolean));
            for (const [id, edit] of pending) {
              if (
                tombstones.has(id.toLowerCase()) ||
                (edit.accepted && edit.acceptedPackageId && pulledPkgIds.has(edit.acceptedPackageId)) ||
                shouldEvictAcceptedPendingEdit(edit, {
                  deletedIds: tombstones,
                  projected: mergedById.get(id),
                })
              ) {
                pending.delete(id);
              }
            }
          }
          await hydrateAndReplayBuildingOutbox({
            project: p,
            building: b,
            baseIssues: computedMergedIssues,
            deletedIds: tombstones,
            isCurrentPull,
          });
          if (!isCurrentPull()) return;
          recomputePendingOutboxCount();

          const nextSummary = computeBuildingIssueSummary(computedMergedIssues, {
            lastPackageId:
              latestParsedPkg.packageId ||
              b.issueSummary?.lastPackageId ||
              b.latestCloudPackageId ||
              undefined,
            lastSyncUtc: nextPullUtc,
            sourceModelName: computedLatestSync?.sourceModelName,
            sourceHostApp: computedLatestSync?.sourceHostApp,
          });

          setProjects((prev) =>
            prev.map((proj) => {
              if (proj.id !== p.id) return proj;
              let nextTeamMembers = proj.teamMembers;
              const nextBuildings = proj.buildings.map((bld) => {
                if (bld.id !== b.id) return bld;
                let mergedIssues = bld.issues;
                let latestSummary = bld.lastSync;
                const replayTombstones = new Set(pastTombstones);
                for (const { pkg: parsedPkg, parsed } of parsedPackages) {
                  latestSummary = mergeSourceHistory(latestSummary,mergedIssues,parsed);
                  if (parsed.issues.length > 0 || parsed.deletedIssueIds.length > 0) {
                    parsed.deletedIssueIds.forEach((id) => replayTombstones.add(id.toLowerCase()));
                    mergedIssues = mergeProjectedIssues(
                      mergedIssues,
                      parsed.issues,
                      Array.from(replayTombstones),
                      { serverReceivedAtUtc: parsedPkg.createdAtUtc }
                    );
                  }
                  if (parsed.teamMembers.length > 0) {
                    nextTeamMembers = parsed.teamMembers;
                  }

                }
                const pendingEdits = pendingIssueEditsRef.current.get(b.id);
                if (pendingEdits?.size) {
                  const unaccepted = new Map([...pendingEdits].filter(([, edit]) => !edit.accepted));
                  if (unaccepted.size) mergedIssues = overlayPendingIssueEdits(mergedIssues, unaccepted, replayTombstones);
                }
                const updatedSummary = computeBuildingIssueSummary(mergedIssues, {
                  lastPackageId:
                    latestParsedPkg.packageId ||
                    bld.issueSummary?.lastPackageId ||
                    bld.latestCloudPackageId ||
                    undefined,
                  lastSyncUtc: nextPullUtc,
                  sourceModelName: latestSummary?.sourceModelName,
                  sourceHostApp: latestSummary?.sourceHostApp,
                });
                return {
                  ...bld,
                  issues: mergedIssues,
                  lastSync: latestSummary,
                  issueSummary: updatedSummary,
                  latestCloudPackageId:
                    updatedSummary.lastPackageId ?? bld.latestCloudPackageId ?? null,
                  isImportedCoordinateMode: bld.rooms.length === 0,
                };
              });
              return {
                ...proj,
                teamMembers: nextTeamMembers,
                updatedAtUtc: new Date().toISOString(),
                buildings: nextBuildings,
              };
            })
          );

          if (acceptedPush === acceptedIssuePushesRef.current.get(b.id)) void saveCachedBuildingIssues({
            schemaVersion: BUILDING_CACHE_SCHEMA_VERSION,
            projectId: p.id,
            buildingId: b.id,
            savedAtUtc: new Date().toISOString(),
            lastPullUtc: nextPullUtc,
            seenPackageIds: Array.from(seenCloudPackageIdsRef.current),
            legacyTombstoneIds: Array.from(tombstones),
            issues: computedMergedIssues,
            lastSync: computedLatestSync,
            teamMembers: computedTeamMembers,
            issueSummary: nextSummary,
          });

          const curUser = authUserRef.current;
          const canBackfillSummary =
            !isReadOnly &&
            Boolean(authAccessTokenRef.current) &&
            canEditProjectContent(curUser, p.id, projectMembersRef.current);
          const summaryNeedsBackfill =
            !b.issueSummary ||
            b.issueSummary.lastPackageId !== nextSummary.lastPackageId ||
            b.issueSummary.totalIssues !== nextSummary.totalIssues ||
            b.issueSummary.closedIssues !== nextSummary.closedIssues;
          if (canBackfillSummary && summaryNeedsBackfill) {
            void authFetch(
              "/api/buildings",
              {
                method: "PATCH",
                headers: {
                  "Content-Type": "application/json",
                  Authorization: `Bearer ${authAccessTokenRef.current}`,
                },
                body: JSON.stringify({
                  projectId: p.id,
                  buildingId: b.id,
                  issueSummary: nextSummary,
                }),
              },
              { mode: "background" }
            ).catch(() => { });
          }
        }
        if (downloadedResults.some((entry) => !entry)) {
          throw new Error(firstDlError || (isTH ? "โหลดแพ็กเกจประเด็นไม่สำเร็จ ระบบจะลองอีกครั้ง" : "Could not load a sync package. Retrying automatically."));
        }
        markLoad("loaded");
      } catch (err) {
        markLoad("error");
        if (!silent) setSyncError(err instanceof Error ? err.message : "Could not load issues.");
      } finally {
        cloudPullInFlightRef.current.delete(b.id);
        completePull();
        if (showedBusy) {
          setCloudSyncBusy(false);
        }
      }
    },
    [isTH, isReadOnly, authFetch, hydrateAndReplayBuildingOutbox, recomputePendingOutboxCount]
  );

  const pullCloudUpdatesNow = useCallback(
    async ({ silent = false, forceFull = false }: { silent?: boolean; forceFull?: boolean } = {}) => {
      if (!activeProject || !activeBuilding) return;
      await pullCloudUpdatesForBuilding(activeProject, activeBuilding, { silent, forceFull });
    },
    [activeProject, activeBuilding, pullCloudUpdatesForBuilding]
  );

  const pullCloudModelsNow = useCallback(async () => {
    const p = activeProject;
    const b = activeBuilding;
    if (!p || !b || cloudModelsInFlightRef.current || reAuthModalOpenRef.current) return;
    cloudModelsInFlightRef.current = true;
    try {
      const sp = new URLSearchParams({ projectId: p.id, buildingId: b.id });
      const res = await authFetch(
        `/api/cloud-models?${sp.toString()}`,
        {
          cache: "no-store",
          headers: authAccessTokenRef.current
            ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
            : undefined,
        },
        { mode: "background" }
      );
      if (!res.ok) return;
      const data = (await res.json()) as {
        models?: Array<{
          id: string;
          fileName: string;
          discipline: string;
          sourceKind: "ifc" | "bimfrag";
          storageKey: string;
          fileHash: string;
          sizeBytes: number;
          versionTag: string;
          uploadedBy: string;
          updatedAtUtc: string;
          downloadUrl?: string;
          originOffset?: FederatedModelEntry["originOffset"];
        }>;
      };
      const remoteList = data.models ?? [];

      updateBuilding(p.id, b.id, (curBld) => {
        let changed = false;
        const remoteCloudIds = new Set(remoteList.map((r) => r.id));
        const remoteNamesLower = new Set(remoteList.map((r) => r.fileName.toLowerCase()));

        // Prune cloud-synced models that were deactivated/replaced in Supabase while keeping local-only models
        const nextModels = curBld.federatedModels.filter((m) => {
          if (m.id === "demo-federated") {
            if (remoteList.length > 0) changed = true;
            return remoteList.length === 0;
          }
          if (!m.r2Key) return true;
          const stillActive =
            (m.cloudId && remoteCloudIds.has(m.cloudId)) ||
            remoteNamesLower.has(m.name.toLowerCase());
          if (!stillActive) changed = true;
          return stillActive;
        });

        for (const rm of remoteList) {
          const modelId = rm.fileHash ? `mdl-${rm.fileHash.slice(0, 10)}` : rm.id;
          const existingIdx = nextModels.findIndex(
            (m) =>
              (m.cloudId && m.cloudId === rm.id) ||
              m.name.toLowerCase() === rm.fileName.toLowerCase() ||
              m.id === modelId
          );
          const nextEntry: FederatedModelEntry = {
            id: modelId,
            cloudId: rm.id,
            name: rm.fileName,
            discipline: rm.discipline || "FEDERATED",
            versionTag: rm.versionTag || "Cloud",
            fileHash: rm.fileHash,
            sizeBytes: rm.sizeBytes,
            visible: existingIdx >= 0 ? nextModels[existingIdx].visible : true,
            elementCount: existingIdx >= 0 ? nextModels[existingIdx].elementCount : 0,
            sourceKind: rm.sourceKind,
            r2Key: rm.storageKey,
            downloadUrl: rm.downloadUrl,
            originOffset: rm.originOffset,
            uploadedBy: rm.uploadedBy,
            updatedAtUtc: rm.updatedAtUtc,
          };
          if (existingIdx >= 0) {
            const cur = nextModels[existingIdx];
            if (
              cur.id !== nextEntry.id ||
              cur.cloudId !== nextEntry.cloudId ||
              cur.fileHash !== nextEntry.fileHash ||
              cur.r2Key !== nextEntry.r2Key ||
              cur.versionTag !== nextEntry.versionTag ||
              cur.discipline !== nextEntry.discipline ||
              JSON.stringify(cur.originOffset) !== JSON.stringify(nextEntry.originOffset) ||
              (!cur.downloadUrl && Boolean(nextEntry.downloadUrl))
            ) {
              nextModels[existingIdx] = nextEntry;
              changed = true;
            }
          } else {
            nextModels.push(nextEntry);
            changed = true;
          }
        }
        if (!changed) return curBld;
        return { ...curBld, federatedModels: nextModels };
      });
    } catch {
      // keep existing local models when offline
    } finally {
      cloudModelsInFlightRef.current = false;
    }
  }, [activeProject, activeBuilding, updateBuilding, authFetch]);

  const pullCloudUpdatesForBuildingRef = useRef(pullCloudUpdatesForBuilding);
  const realtimeTargetRef = useRef({ project: activeProject, building: activeBuilding });
  realtimeTargetRef.current = { project: activeProject, building: activeBuilding };
  useEffect(() => {
    pullCloudUpdatesForBuildingRef.current = pullCloudUpdatesForBuilding;
  }, [pullCloudUpdatesForBuilding]);

  const realtimeProjectId = activeProject?.id;
  const realtimeBuildingId = activeBuilding?.id;
  const realtimeUserId = authUser && !authUser.isDemo && !authUser.accountSuspended ? authUser.id : undefined;
  const hasRealtimeSession = Boolean(authAccessToken);
  useEffect(() => {
    if (!supabaseReady || isReadOnly || !realtimeUserId || !hasRealtimeSession || !realtimeProjectId || !realtimeBuildingId) return;
    const client = createBrowserSupabase();
    let cancelled = false;
    const getCurrentRevision = () => issueRevisionsRef.current.get(realtimeBuildingId)?.revision;
    const unsubscribe = subscribeBuildingSnapshotRealtime({
      client, projectId: realtimeProjectId, buildingId: realtimeBuildingId, getCurrentRevision,
      onRefresh: async (revision) => {
        let activePull = cloudPullInFlightRef.current.get(realtimeBuildingId);
        while (activePull && !cancelled) {
          await activePull;
          activePull = cloudPullInFlightRef.current.get(realtimeBuildingId);
        }
        if (cancelled || (getCurrentRevision() ?? 0) >= revision) return;
        const { project, building } = realtimeTargetRef.current;
        if (project?.id === realtimeProjectId && building?.id === realtimeBuildingId) {
          await pullCloudUpdatesForBuildingRef.current(project, building, { silent: true });
        }
      },
    });
    return () => { cancelled = true; unsubscribe(); };
  }, [supabaseReady, isReadOnly, realtimeUserId, hasRealtimeSession, realtimeProjectId, realtimeBuildingId]);

  useEffect(() => {
    if (guestToken) return;
    if (projects.length === 0) return;
    if (supabaseReady && (!authAccessToken || reAuthModalOpen)) return;
    const pendingTargets: Array<{ project: ProjectWorkspace; building: BuildingWorkspace }> = [];
    for (const p of projects) {
      for (const b of p.buildings) {
        const needsHubPull =
          b.issues.length === 0 &&
          !isBuildingSummaryFresh(b) &&
          Boolean(b.latestCloudPackageId) &&
          !hydratedCloudBuildingIdsRef.current.has(b.id);
        if (needsHubPull) {
          hydratedCloudBuildingIdsRef.current.add(b.id);
          pendingTargets.push({ project: p, building: b });
        }
      }
    }
    if (pendingTargets.length === 0) return;
    let cancelled = false;
    void mapWithConcurrency(pendingTargets, 2, async (item) => {
      if (cancelled) return;
      await pullCloudUpdatesForBuildingRef.current(item.project, item.building, {
        silent: true,
      });
    });
    return () => {
      cancelled = true;
    };
  }, [projects, supabaseReady, authAccessToken, guestToken, reAuthModalOpen, reAuthResumeNonce]);

  useEffect(() => {
    const projectId = activeProject?.id;
    const buildingId = activeBuilding?.id;
    if (!guestToken || !projectId || !buildingId) return;
    const abort = new AbortController();
    let inFlight = false;
    const load = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const params = new URLSearchParams({ projectId, buildingId, token: guestToken });
        const response = await fetch("/api/issues?" + params, { cache: "no-store", signal: abort.signal });
        if (!response.ok) {
          if (response.status === 403 && !abort.signal.aborted) setGuestWorkspace({ scope: guestScope, project: null });
          throw new Error("Guest issue snapshot unavailable.");
        }
        const snapshot = await response.json() as BuildingIssueSnapshotPayload;
        if (abort.signal.aborted) return;
        setGuestWorkspace((previous) => {
          if (!previous?.project || previous.scope !== guestScope) return previous;
          return {
            ...previous,
            project: {
              ...previous.project,
              buildings: previous.project.buildings.map((b) => b.id === buildingId ? {
                ...b,
                issues: snapshot.issues,
                lastSync: snapshot.lastSync,
                isImportedCoordinateMode: b.rooms.length === 0,
              } : b),
            },
          };
        });
        setIssueLoadStates((current) => current[buildingId] === "loaded" ? current : { ...current, [buildingId]: "loaded" });
      } catch {
        if (!abort.signal.aborted) setIssueLoadStates((current) => ({ ...current, [buildingId]: "error" }));
      } finally {
        inFlight = false;
      }
    };
    void load();
    const timer = window.setInterval(() => {
      if (document.visibilityState === "visible") void load();
    }, 15_000);
    return () => { abort.abort(); window.clearInterval(timer); };
  }, [activeProject?.id, activeBuilding?.id, guestToken, guestScope]);

  const persistProjectToCloud = useCallback(
    async (
      projId: string,
      patch: {
        projectCode?: string;
        projectName?: string;
        client?: string;
        status?: ProjectWorkspace["status"];
        teamMembers?: TeamMemberModel[];
      }
    ) => {
      if (
        isReadOnly ||
        (!authUser?.isDemo && !canManageBuildingsOrModels(authUser, projId, projectMembers))
      ) {
        return;
      }
      const tok = authAccessTokenRef.current;
      if (supabaseReady && !tok && !authUserRef.current) return;
      setCloudWorkspaceStatus("saving");
      try {
        const res = await authFetch(
          "/api/projects",
          {
            method: "PATCH",
            headers: {
              "Content-Type": "application/json",
              ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
            },
            body: JSON.stringify({ projectId: projId, ...patch }),
          },
          { mode: "interactive" }
        );
        if (!res.ok) {
          const errBody = (await res.json().catch(() => ({}))) as { error?: string };
          if (errBody.error) setSyncError(errBody.error);
          setCloudWorkspaceStatus("error");
          return;
        }
        setCloudLastSyncUtc(new Date().toISOString());
        setCloudWorkspaceStatus("saved");
      } catch {
        setCloudWorkspaceStatus("error");
      }
    },
    [isReadOnly, supabaseReady, authUser, projectMembers, authFetch]
  );

  const persistBuildingToCloud = useCallback(
    async (projId: string, bldId: string, patch: BuildingMetadataPatch): Promise<boolean> => {
      if (
        isReadOnly ||
        (!authUser?.isDemo && !canManageBuildingsOrModels(authUser, projId, projectMembers))
      ) {
        return false;
      }
      const tok = authAccessTokenRef.current;
      if (supabaseReady && !tok && !authUserRef.current) return false;
      setCloudWorkspaceStatus("saving");
      try {
        const res = await authFetch(
          "/api/buildings",
          {
            method: "PATCH",
            headers: {
              "Content-Type": "application/json",
              ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
            },
            body: JSON.stringify({ projectId: projId, buildingId: bldId, ...patch }),
          },
          { mode: "interactive" }
        );
        if (!res.ok) {
          const errBody = (await res.json().catch(() => ({}))) as { error?: string };
          setSyncError(
            errBody.error ||
              (lang === "th"
                ? `บันทึกข้อมูลอาคารลง Cloud ไม่สำเร็จ (HTTP ${res.status})`
                : `Failed to save building metadata to Cloud (HTTP ${res.status})`)
          );
          setCloudWorkspaceStatus("error");
          return false;
        }
        setCloudLastSyncUtc(new Date().toISOString());
        setCloudWorkspaceStatus("saved");
        return true;
      } catch (err) {
        setSyncError(
          err instanceof Error
            ? err.message
            : lang === "th"
              ? "เชื่อมต่อ Cloud ไม่สำเร็จระหว่างบันทึกข้อมูลอาคาร"
              : "Network error while saving building metadata to Cloud."
        );
        setCloudWorkspaceStatus("error");
        return false;
      }
    },
    [isReadOnly, supabaseReady, authUser, projectMembers, authFetch, lang]
  );

  const handleCreateProject = async (input: {
    projectCode: string;
    projectName: string;
    client: string;
    status: ProjectWorkspace["status"];
    openSelector: boolean;
  }) => {
    if (!canCreateProject(authUser) && !authUser?.isDemo) return;
    const tok = authAccessTokenRef.current;
    if (supabaseReady && !tok && !authUserRef.current) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await authFetch(
        "/api/projects",
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify({
            projectCode: input.projectCode,
            projectName: input.projectName,
            client: input.client,
            status: input.status,
          }),
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        project?: ProjectWorkspace;
        creatorMember?: ProjectMemberRecord;
      };
      if (!res.ok || !data.ok || !data.project) {
        setSyncError(
          data.error ||
          (isTH ? "สร้างโครงการบน Cloud ไม่สำเร็จ" : "Failed to create project on Cloud.")
        );
        setCloudWorkspaceStatus("error");
        return;
      }

      const createdProj = data.project;
      const firstBldId = createdProj.buildings[0]?.id ?? "";
      const nextProjects = [createdProj, ...projects];
      setProjects(nextProjects);
      if (data.creatorMember) {
        setProjectMembers((prev) => [...prev, data.creatorMember!]);
      }
      setCloudLastSyncUtc(new Date().toISOString());
      setCloudWorkspaceStatus("saved");
      showActionToast(
        isTH
          ? `สร้างโครงการ ${createdProj.projectCode} บน Cloud เรียบร้อย`
          : `Created ${createdProj.projectCode} on Cloud`
      );
      if (input.openSelector && firstBldId) {
        switchToBuilding(createdProj.id, firstBldId, "setup", nextProjects);
      }
    } catch {
      setCloudWorkspaceStatus("error");
    }
  };

  const handleDeleteProject = async (projId: string) => {
    if (!canDeleteProject(authUser) && !authUser?.isDemo) return;
    const tok = authAccessTokenRef.current;
    if (supabaseReady && !tok && !authUserRef.current) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await authFetch(
        `/api/projects?id=${encodeURIComponent(projId)}`,
        {
          method: "DELETE",
          headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        deletedR2Count?: number;
      };
      if (!res.ok || !data.ok) {
        setSyncError(
          data.error ||
          (isTH ? "ลบโครงการบน Cloud ไม่สำเร็จ" : "Failed to delete project on Cloud.")
        );
        setCloudWorkspaceStatus("error");
        return;
      }

      const remaining = projects.filter((p) => p.id !== projId);
      setProjects(remaining);
      setProjectMembers((prev) => prev.filter((m) => m.projectId !== projId));
      if (activeProjectId === projId) {
        openHub();
      }
      setCloudLastSyncUtc(new Date().toISOString());
      setCloudWorkspaceStatus("saved");
      showActionToast(
        isTH
          ? `ลบโครงการและไฟล์บน Cloud เรียบร้อย${data.deletedR2Count ? ` (${data.deletedR2Count} ไฟล์ R2)` : ""}`
          : `Deleted project and Cloud assets`
      );
    } catch {
      setCloudWorkspaceStatus("error");
    }
  };

  const handleSignOut = async () => {
    manualSignOutRef.current = true;
    setUserMenuOpen(false);
    setLocalDbMenuOpen(false);
    authFetchControllerRef.current?.cancelReAuth();
    const canFlushBeforeSignOut =
      !reAuthModalOpenRef.current && Boolean(authAccessTokenRef.current);
    setReAuthModalState(null);
    setSignInNotice(null);
    try {
      if (canFlushBeforeSignOut && debouncedPushCoalescerRef.current?.hasPending()) {
        debouncedPushCoalescerRef.current.flushAll();
        await Promise.all(issuePushQueuesRef.current.values());
      }
      if (supabaseReady) {
        const supabase = createBrowserSupabase();
        if (supabase) await supabase.auth.signOut();
      }
    } finally {
      manualSignOutRef.current = false;
    }
    authAccessTokenRef.current = null;
    setAuthAccessToken(null);
    seenCloudPackageIdsRef.current.clear();
    lastPullUtcByBuildingRef.current.clear();
    issueCacheLoadsRef.current.clear();
    issueRevisionsRef.current.clear();
    pendingIssueEditsRef.current.clear();
    acceptedIssuePushesRef.current.clear();
    stagedIssueImportsRef.current.clear();
    legacyIssueTombstonesRef.current.clear();
    setIssueLoadStates({});
    hydratedCloudBuildingIdsRef.current.clear();
    hydratedOutboxBuildingsRef.current.clear();
    replayingOutboxBuildingsRef.current.clear();
    pendingOutboxCountRef.current = 0;
    setPendingOutboxCount(0);
    setPendingOutboxError("");
    void clearAllCachedBuildingIssues();
    void clearAllPendingOutbox();
    setProjects([]);
    setProjectMembers([]);
    setCloudDirectories(undefined);
    setAuthUser(null);
    openHub();
  };

  const handleReAuthVerified = useCallback(
    (payload: ReAuthVerifiedPayload) => {
      const prevUser = authUserRef.current;
      const isSameAccount = isSameAuthenticatedAccount(prevUser, payload.user);

      const applyContextRoles = () => {
        if (Array.isArray(payload.superAdmins) && payload.superAdmins.length > 0) {
          setSuperAdminEmails(payload.superAdmins);
        }
        if (Array.isArray(payload.memberships) && payload.memberships.length > 0) {
          setProjectMembers(
            payload.memberships.map((m) => ({
              id: String(m.id),
              projectId: String(m.project_id),
              email: String(m.email),
              displayName: String(m.email).split("@")[0],
              providerHint: inferEmailProviderHint(String(m.email)),
              role: m.role,
              status: m.user_id ? "Active" : "Invited",
              userId: m.user_id ?? null,
              isSuspended: Boolean(m.is_suspended),
              suspendScope: m.is_suspended ? "project" : "none",
              suspendedAtUtc: m.suspended_at_utc ?? null,
              suspendedReason: m.suspended_reason ?? "",
              suspendedBy: m.suspended_by ?? "",
              lastSeenAtUtc: m.last_seen_at_utc ?? null,
              lastSeenClient: m.last_seen_client ?? "",
            }))
          );
        }
      };

      if (isSameAccount) {
        authAccessTokenRef.current = payload.accessToken;
        setAuthAccessToken(payload.accessToken);
        setAuthUser(payload.user);
        applyContextRoles();
        setSignInNotice(null);
        setSyncError("");
        setReAuthModalState(null);
        authFetchControllerRef.current?.resolveReAuth(payload.accessToken);
        setReAuthResumeNonce((n) => n + 1);
        if (debouncedPushCoalescerRef.current?.hasPending()) {
          debouncedPushCoalescerRef.current.flushAll();
        }
        showActionToast(
          langRef.current === "th"
            ? "ยืนยันตัวตนเรียบร้อยแล้ว ทำงานต่อได้ทันที"
            : "Session restored — you can continue working"
        );
        return;
      }

      // Different account signed in: clear User A workspace state & caches before loading User B
      authFetchControllerRef.current?.cancelReAuth();
      seenCloudPackageIdsRef.current.clear();
      lastPullUtcByBuildingRef.current.clear();
      issueCacheLoadsRef.current.clear();
      issueRevisionsRef.current.clear();
      pendingIssueEditsRef.current.clear();
      acceptedIssuePushesRef.current.clear();
      stagedIssueImportsRef.current.clear();
      legacyIssueTombstonesRef.current.clear();
      setIssueLoadStates({});
      hydratedCloudBuildingIdsRef.current.clear();
      void clearAllCachedBuildingIssues();
      setProjects([]);
      setProjectMembers([]);
      setCloudDirectories(undefined);

      authAccessTokenRef.current = payload.accessToken;
      setAuthAccessToken(payload.accessToken);
      setAuthUser(payload.user);
      if (payload.user.defaultLang === "th" || payload.user.defaultLang === "en") {
        profileLangAppliedRef.current = true;
        setLang(payload.user.defaultLang);
      }
      applyContextRoles();
      setSignInNotice(null);
      setSyncError("");
      setReAuthModalState(null);
      setReAuthResumeNonce((n) => n + 1);
      openHub();
      void loadCloudWorkspaceNow(payload.accessToken);
      showActionToast(
        langRef.current === "th"
          ? `สลับบัญชีเป็น ${payload.user.email} เรียบร้อยแล้ว`
          : `Switched account to ${payload.user.email}`
      );
    },
    [loadCloudWorkspaceNow, showActionToast]
  );

  const handleInviteMember = async (input: {
    projectId: string;
    email: string;
    displayName: string;
    directoryRole: string;
    role: ProjectRole;
  }): Promise<string | null> => {
    const cleanEmail = normalizeEmail(input.email);
    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) {
        const membership = { project_id: input.projectId, email: cleanEmail, role: input.role };
        const invite = (fields: typeof membership & { display_name?: string; directory_role?: string }) =>
          supabase.from("project_members").insert(fields)
            .select("id, user_id")
            .single();
        const displayName = input.displayName.trim();
        let { data, error } = await invite({
          ...membership, display_name: displayName, directory_role: input.directoryRole.trim(),
        });
        if (error && /directory_role|display_name/i.test(error.message) && ["42703", "PGRST204"].includes(error.code))
          ({ data, error } = await invite({ ...membership, display_name: displayName }));
        if (error && /display_name/i.test(error.message) && ["42703", "PGRST204"].includes(error.code))
          ({ data, error } = await invite(membership));
        if (error) return error.message;
        if (!data) return isTH ? "ไม่ได้รับข้อมูลสมาชิกที่เชิญ" : "The invited member was not returned.";
        setProjectMembers((prev) => [
          ...prev,
          {
            id: String(data.id),
            projectId: input.projectId,
            email: cleanEmail,
            displayName: input.displayName,
            directoryRole: input.directoryRole,
            providerHint: inferEmailProviderHint(cleanEmail),
            role: input.role,
            status: data.user_id ? "Active" : "Invited",
            userId: data.user_id ?? null,
          },
        ]);
        return null;
      }
    }

    setProjectMembers((prev) => [
      ...prev,
      {
        id: `pm-${Date.now()}`,
        projectId: input.projectId,
        email: cleanEmail,
        displayName: input.displayName,
        directoryRole: input.directoryRole,
        providerHint: inferEmailProviderHint(cleanEmail),
        role: input.role,
        status: "Invited",
      },
    ]);
    return null;
  };

  const handleChangeMemberRole = async (memberId: string, nextRole: ProjectRole): Promise<string | null> => {
    const guard = canRemoveOrDemoteMember(
      projectMembers,
      memberId,
      nextRole,
      authUser,
      superAdminEmails
    );
    if (!guard.allowed) return guard.reason ?? "Action blocked.";

    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) {
        const { error } = await supabase.from("project_members").update({ role: nextRole }).eq("id", memberId);
        if (error) return error.message;
      }
    }

    setProjectMembers((prev) => prev.map((m) => (m.id === memberId ? { ...m, role: nextRole } : m)));
    return null;
  };

  const handleRemoveMember = async (memberId: string): Promise<string | null> => {
    const guard = canRemoveOrDemoteMember(
      projectMembers,
      memberId,
      undefined,
      authUser,
      superAdminEmails
    );
    if (!guard.allowed) return guard.reason ?? "Action blocked.";

    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) {
        const { error } = await supabase.from("project_members").delete().eq("id", memberId);
        if (error) return error.message;
      }
    }

    setProjectMembers((prev) => prev.filter((m) => m.id !== memberId));
    return null;
  };

  const handleUpdateMemberProfile = async (
    input: MemberProfileUpdateInput
  ): Promise<MemberProfileUpdateResult> => {
    const access = canModifyTargetMember(
      authUser,
      input.projectId,
      projectMembers,
      input.email,
      superAdminEmails
    );
    if (!access.allowed) {
      return {
        ok: false,
        error: isTH
          ? access.isTargetSuperAdmin
            ? "สิทธิ์ Super Admin อยู่เหนือ TeamAdmin — ไม่สามารถแก้ไขโปรไฟล์ของ Super Admin ได้"
            : "ต้องใช้สิทธิ์ TeamAdmin หรือ Super Admin เพื่อแก้ไขโปรไฟล์สมาชิก"
          : access.reason ?? "Action blocked.",
      };
    }

    const cleanEmail = normalizeEmail(input.email);
    let savedProfile = {
      displayName: input.displayName,
      jobRole: input.jobRole,
      company: input.company,
      avatarTone: input.avatarTone,
      defaultLang: input.defaultLang,
      notifPrefs: input.notifPrefs,
    };
    let resolvedStatus: "Active" | "Invited" | undefined;
    let resolvedUserId = input.userId ?? null;
    let returnedDirectory: CloudTeamDirectory | null = null;

    const tok = authAccessTokenRef.current;
    if (supabaseReady && (tok || authUserRef.current)) {
      const res = await authFetch(
        "/api/auth/member-profile",
        {
          method: "PATCH",
          cache: "no-store",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify({
            projectId: input.projectId,
            email: cleanEmail,
            userId: input.userId ?? null,
            displayName: input.displayName,
            jobRole: input.jobRole,
            company: input.company,
            avatarTone: input.avatarTone,
            defaultLang: input.defaultLang,
            notifPrefs: input.notifPrefs,
            ...(input.projectDirectory ? { projectDirectory: input.projectDirectory } : {}),
          }),
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        status?: "Active" | "Invited";
        targetUserId?: string | null;
        profile?: typeof savedProfile;
        directory?: CloudTeamDirectory;
      };
      if (!res.ok || !data.ok) {
        return {
          ok: false,
          error:
            data.error ||
            (isTH ? "บันทึกโปรไฟล์สมาชิกไม่สำเร็จ" : "Failed to update member profile."),
        };
      }
      if (data.profile) savedProfile = data.profile;
      if (data.status) resolvedStatus = data.status;
      if (data.targetUserId !== undefined) resolvedUserId = data.targetUserId;
      if (data.directory) returnedDirectory = data.directory;
    }

    const latestDirectoryTok = authAccessTokenRef.current ?? tok;
    if (returnedDirectory && latestDirectoryTok) {
      directorySaveRevision.current++;
      const nextDirectory = returnedDirectory;
      setCloudDirectories((previous) => ({
        token: latestDirectoryTok,
        projects: {
          ...(previous?.token === latestDirectoryTok ? previous.projects : {}),
          [input.projectId]: nextDirectory,
        },
      }));
    }

    setProjectMembers((prev) =>
      prev.map((m) =>
        normalizeEmail(m.email) !== cleanEmail
          ? m
          : {
            ...m,
            displayName: savedProfile.displayName,
            company: savedProfile.company || undefined,
            avatarTone: savedProfile.avatarTone,
            defaultLang: savedProfile.defaultLang,
            notifPrefs: savedProfile.notifPrefs,
            ...(m.projectId === input.projectId && input.projectDirectory
              ? {
                directoryRole: input.projectDirectory.directoryRole || undefined,
                department: input.projectDirectory.department || undefined,
                disciplineCode: input.projectDirectory.disciplineCode || undefined,
              }
              : m.projectId === input.projectId && savedProfile.jobRole
                ? { directoryRole: savedProfile.jobRole }
                : {}),
            ...(resolvedStatus ? { status: resolvedStatus } : {}),
            ...(resolvedUserId ? { userId: resolvedUserId } : {}),
          }
      )
    );

    setProjects((prev) =>
      prev.map((p) => {
        const hasMember =
          p.id === input.projectId ||
          projectMembers.some(
            (pm) => pm.projectId === p.id && normalizeEmail(pm.email) === cleanEmail
          );
        if (!hasMember) return p;
        return {
          ...p,
          teamMembers: upsertTeamMemberProfile(p.teamMembers ?? [], {
            email: cleanEmail,
            displayName: savedProfile.displayName,
            jobRole: savedProfile.jobRole,
            company: savedProfile.company,
          }),
        };
      })
    );

    if (authUser && normalizeEmail(authUser.email) === cleanEmail) {
      setAuthUser((prev) =>
        prev
          ? {
            ...prev,
            displayName: savedProfile.displayName,
            jobRole: savedProfile.jobRole || undefined,
            company: savedProfile.company || undefined,
            avatarTone: savedProfile.avatarTone,
            defaultLang: savedProfile.defaultLang,
            notifPrefs: savedProfile.notifPrefs,
          }
          : prev
      );
      if (savedProfile.defaultLang === "th" || savedProfile.defaultLang === "en") {
        profileLangAppliedRef.current = true;
        setLang(savedProfile.defaultLang);
      }
      if (supabaseReady) {
        const sb = createBrowserSupabase();
        if (sb) {
          void sb.auth.refreshSession().catch(() => { });
        }
      }
    }

    showActionToast(
      isTH
        ? `บันทึกโปรไฟล์ของ "${savedProfile.displayName}" เรียบร้อยแล้ว`
        : `Updated profile for "${savedProfile.displayName}"`
    );

    return {
      ok: true,
      status: resolvedStatus,
      profile: savedProfile,
    };
  };

  /**
   * Propagates the profile that the signed-in user just saved in `UserProfileModal` into the
   * in-memory workspace state, so the `@Mention` directory, assignee/watcher pickers and the
   * Activity timeline show the database name immediately (no refetch required).
   * `project_members.display_name` and `projects.team_members_json` are already written by
   * `/api/auth/profile`; this only mirrors that result locally.
   */
  const applySavedSelfProfile = (profile: Partial<AuthUserSession> | null | undefined): void => {
    const cleanEmail = normalizeEmail(authUser?.email ?? "");
    const nextDisplayName = (profile?.displayName ?? "").trim();
    if (!cleanEmail || !nextDisplayName) return;

    const isSelf = (email?: string | null) => normalizeEmail(email ?? "") === cleanEmail;
    const memberProjectIds = new Set(
      projectMembers.filter((pm) => isSelf(pm.email)).map((pm) => pm.projectId)
    );

    setProjectMembers((prev) =>
      prev.map((m) =>
        isSelf(m.email)
          ? {
            ...m,
            displayName: nextDisplayName,
            directoryRole: profile?.jobRole || m.directoryRole,
            company: profile?.company || m.company,
            avatarTone: profile?.avatarTone ?? m.avatarTone,
            defaultLang: profile?.defaultLang ?? m.defaultLang,
            notifPrefs: profile?.notifPrefs ?? m.notifPrefs,
          }
          : m
      )
    );

    setProjects((prev) =>
      prev.map((p) => {
        // Update every project the signed-in user belongs to, either through the saved member rows or
        // only through the synced `.bimsync` team snapshot.
        const isMember =
          memberProjectIds.has(p.id) || (p.teamMembers ?? []).some((tm) => isSelf(tm.email));
        if (!isMember) return p;
        return {
          ...p,
          teamMembers: upsertTeamMemberProfile(p.teamMembers ?? [], {
            email: cleanEmail,
            displayName: nextDisplayName,
            jobRole: profile?.jobRole,
            company: profile?.company,
          }),
        };
      })
    );
  };

  const handleChangeMemberSuspension = async (
    input: MemberSuspensionChangeInput
  ): Promise<MemberSuspensionChangeResult> => {
    const cleanEmail = normalizeEmail(input.email);
    const targetMember = projectMembers.find(
      (m) => m.projectId === input.projectId && normalizeEmail(m.email) === cleanEmail
    );
    const currentScope: MemberSuspendScope =
      targetMember?.suspendScope ??
      (targetMember?.accountSuspended ? "global" : targetMember?.isSuspended ? "project" : "none");
    const requestedScope: MemberSuspendScope = input.action === "reactivate" ? "none" : input.scope;
    const access = canChangeMemberSuspension(
      authUser,
      input.projectId,
      projectMembers,
      cleanEmail,
      currentScope,
      requestedScope,
      superAdminEmails
    );
    if (!access.allowed) {
      return {
        ok: false,
        error: access.reason ?? "Action blocked.",
      };
    }

    let nextScope: MemberSuspendScope = requestedScope;
    let nextAt: string | null = input.action === "suspend" ? new Date().toISOString() : null;
    let nextReason = input.action === "suspend" ? input.reason ?? "" : "";
    let nextBy = input.action === "suspend" ? authUser?.email ?? "" : "";

    const tok = authAccessTokenRef.current;
    if (supabaseReady && (tok || authUserRef.current)) {
      const res = await authFetch(
        "/api/auth/member-status",
        {
          method: "PATCH",
          cache: "no-store",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify(input),
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        suspendScope?: typeof nextScope;
        suspendedAtUtc?: string | null;
        suspendedReason?: string;
        suspendedBy?: string;
      };
      if (!res.ok || !data.ok) {
        return {
          ok: false,
          error:
            data.error ||
            (isTH ? "ไม่สามารถปรับสถานะสมาชิกได้" : "Failed to update member status."),
        };
      }
      if (data.suspendScope) nextScope = data.suspendScope;
      if (data.suspendedAtUtc !== undefined) nextAt = data.suspendedAtUtc;
      if (data.suspendedReason !== undefined) nextReason = data.suspendedReason;
      if (data.suspendedBy !== undefined) nextBy = data.suspendedBy;
    }

    setProjectMembers((prev) =>
      prev.map((m) => {
        if (normalizeEmail(m.email) !== cleanEmail) return m;
        if (input.scope === "global" || (input.action === "reactivate" && currentScope === "global")) {
          return {
            ...m,
            accountSuspended: nextScope === "global",
            isSuspended: nextScope === "global" ? m.isSuspended : false,
            suspendScope: nextScope,
            suspendedAtUtc: nextAt,
            suspendedReason: nextReason,
            suspendedBy: nextBy,
          };
        }
        if (m.projectId !== input.projectId) return m;
        return {
          ...m,
          isSuspended: nextScope === "project",
          suspendScope: m.accountSuspended ? "global" : nextScope,
          suspendedAtUtc: nextAt,
          suspendedReason: nextReason,
          suspendedBy: nextBy,
        };
      })
    );

    showActionToast(
      isTH
        ? input.action === "reactivate"
          ? `เปิดใช้งาน "${targetMember?.displayName || cleanEmail}" แล้ว`
          : `ระงับสิทธิ์ "${targetMember?.displayName || cleanEmail}" เรียบร้อยแล้ว`
        : input.action === "reactivate"
          ? `Reactivated ${targetMember?.displayName || cleanEmail}`
          : `Suspended ${targetMember?.displayName || cleanEmail}`
    );

    return {
      ok: true,
      suspendScope: nextScope,
      suspendedAtUtc: nextAt,
      suspendedReason: nextReason,
      suspendedBy: nextBy,
    };
  };

  const handleAddSuperAdmin = async (_email: string): Promise<string | null> => {
    return isTH
      ? "รายชื่อ Global Super Admin ถูกล็อกถาวรเฉพาะ 3 อีเมลผู้สร้างระบบเท่านั้น"
      : "Global Super Admin access is permanently locked to the 3 system owner accounts.";
  };

  const handleRemoveSuperAdmin = async (_email: string): Promise<string | null> => {
    return isTH
      ? "รายชื่อ Global Super Admin ถูกล็อกถาวรเฉพาะ 3 อีเมลผู้สร้างระบบเท่านั้น"
      : "Global Super Admin access is permanently locked to the 3 system owner accounts.";
  };

  const handleCreateGuestShareLink = async (projectId: string, label: string, buildingId?: string) => {
    const client = createBrowserSupabase();
    if (isReadOnly || !client || !authAccessTokenRef.current || !canManageProjectMembers(authUser, projectId, projectMembers)) {
      showActionToast(isTH ? "ต้องมีสิทธิ์ผู้ดูแลโครงการเพื่อสร้างลิงก์แชร์" : "A project administrator must create the share link.");
      return null;
    }
    const token = crypto.randomUUID();
    const expiresAtUtc = new Date(Date.now() + 30 * 24 * 60 * 60 * 1000).toISOString();
    const { data, error } = await client.from("project_share_links").insert({
      project_id: projectId,
      building_id: buildingId ?? null,
      token,
      label,
      expires_at_utc: expiresAtUtc,
      created_by: authUser?.email ?? "",
    }).select("id").single();
    if (error || !data) {
      showActionToast(isTH ? "สร้างลิงก์แชร์ไม่สำเร็จ" : "Could not create the share link.");
      return null;
    }
    const link: GuestShareLinkRecord = { id: data.id, projectId, buildingId, token, label, expiresAtUtc, isActive: true };
    setShareLinks((current) => [link, ...current]);
    return link;
  };

  const handleRevokeGuestShareLink = async (linkId: string) => {
    const client = createBrowserSupabase();
    if (isReadOnly || !client || !authAccessTokenRef.current) return;
    const { data, error } = await client.from("project_share_links")
      .update({ is_active: false }).eq("id", linkId).select("id").maybeSingle();
    if (error || !data) {
      showActionToast(isTH ? "เพิกถอนลิงก์แชร์ไม่สำเร็จ" : "Could not revoke the share link.");
      return;
    }
    setShareLinks((prev) => prev.map((link) => link.id === linkId ? { ...link, isActive: false } : link));
  };

  const handleAddBuilding = async (
    projId: string,
    input: { buildingCode: string; buildingName: string; floorCodes: string[]; openImmediately: boolean }
  ) => {
    const tok = authAccessTokenRef.current;
    if (supabaseReady && !tok && !authUserRef.current) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await authFetch(
        "/api/buildings",
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify({
            projectId: projId,
            buildingCode: input.buildingCode,
            buildingName: input.buildingName,
            floorCodes: input.floorCodes,
          }),
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        building?: BuildingWorkspace;
      };
      if (!res.ok || !data.ok || !data.building) {
        setSyncError(
          data.error ||
          (isTH ? "เพิ่มอาคารบน Cloud ไม่สำเร็จ" : "Failed to create building on Cloud.")
        );
        setCloudWorkspaceStatus("error");
        return;
      }

      const newBld = data.building;
      const nextProjects = projects.map((p) =>
        p.id !== projId
          ? p
          : { ...p, updatedAtUtc: new Date().toISOString(), buildings: [...p.buildings, newBld] }
      );
      setProjects(nextProjects);
      setCloudLastSyncUtc(new Date().toISOString());
      setCloudWorkspaceStatus("saved");
      if (input.openImmediately) {
        switchToBuilding(projId, newBld.id, "setup", nextProjects);
      }
    } catch {
      setCloudWorkspaceStatus("error");
    }
  };

  const handleDeleteBuilding = async (projId: string, bldId: string) => {
    const tok = authAccessTokenRef.current;
    if (supabaseReady && !tok && !authUserRef.current) return;

    setCloudWorkspaceStatus("saving");
    try {
      const sp = new URLSearchParams({ projectId: projId, buildingId: bldId });
      const res = await authFetch(
        `/api/buildings?${sp.toString()}`,
        {
          method: "DELETE",
          headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
        },
        { mode: "interactive" }
      );
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        deletedR2Count?: number;
      };
      if (!res.ok || !data.ok) {
        setSyncError(
          data.error ||
          (isTH ? "ลบอาคารบน Cloud ไม่สำเร็จ" : "Failed to delete building on Cloud.")
        );
        setCloudWorkspaceStatus("error");
        return;
      }

      const nextProjects = projects.map((p) =>
        p.id !== projId
          ? p
          : { ...p, updatedAtUtc: new Date().toISOString(), buildings: p.buildings.filter((b) => b.id !== bldId) }
      );
      setProjects(nextProjects);
      if (activeBuildingId === bldId) {
        openProject(projId);
      }
      setCloudLastSyncUtc(new Date().toISOString());
      setCloudWorkspaceStatus("saved");
      showActionToast(
        isTH ? "ลบอาคารและไฟล์บน Cloud เรียบร้อย" : "Deleted building and Cloud files"
      );
    } catch {
      setCloudWorkspaceStatus("error");
    }
  };

  useEffect(() => {
    return () => {
      if (toastTimerRef.current != null) {
        window.clearTimeout(toastTimerRef.current);
      }
    };
  }, []);

  const copyToClipboard = useCallback(
    async (text: string, successMsg: string) => {
      try {
        if (navigator.clipboard?.writeText) {
          await navigator.clipboard.writeText(text);
        } else {
          const ta = document.createElement("textarea");
          ta.value = text;
          ta.style.position = "fixed";
          ta.style.opacity = "0";
          document.body.appendChild(ta);
          ta.select();
          document.execCommand("copy");
          document.body.removeChild(ta);
        }
        showActionToast(successMsg);
      } catch {
        showActionToast(lang === "th" ? "คัดลอกไม่สำเร็จ" : "Copy failed");
      }
    },
    [lang, showActionToast]
  );

  const openIssue = (issueId: string, scope?: { projectId: string; buildingId: string }) => {
    for (const project of accessibleProjects) {
      if (scope && project.id !== scope.projectId) continue;
      const building = project.buildings.find((b) =>
        (!scope || b.id === scope.buildingId) && b.issues.some((issue) => issue.id === issueId)
      );
      if (!building) continue;
      const href = buildBuildingTabUrl(project.id, building.id, "3d", { ...linkContext, issue: issueId });
      if (project.id === activeProjectId && building.id === activeBuildingId && routeTab === "3d") {
        router.replace(href, { scroll: false });
      } else {
        router.push(href);
      }
      return;
    }
  };

  const handleCopyShareLink = async (projectId: string, buildingId?: string) => {
    const existing = shareLinks.find((link) => link.projectId === projectId && link.isActive &&
      (link.buildingId ?? undefined) === buildingId && (!link.expiresAtUtc || Date.parse(link.expiresAtUtc) > Date.now()));
    const shareToken = guestToken ?? existing?.token ??
      (await handleCreateGuestShareLink(projectId, buildingId ? "Building" : "Project", buildingId))?.token;
    if (!shareToken) return;
    const options = { mode: "view", token: shareToken };
    const path = buildingId
      ? buildBuildingTabUrl(projectId, buildingId, "3d", options)
      : buildProjectUrl(projectId, options);
    void copyToClipboard(window.location.origin + path, isTH ? "คัดลอกลิงก์แล้ว" : "Link copied");
  };
  return {
    guestToken,
    guestLoading: Boolean(guestToken && guestWorkspace?.scope !== guestScope),
    retryGuestWorkspace: () => setGuestReload((count) => count + 1),
    floors,
    issueLoadStates,
    mergeImportedIssues,
    lang,
    setLang,
    router,
    pathname,
    isReadOnly,
    linkContext,
    activeProjectId,
    activeBuildingId,
    viewLevel,
    routeTab,
    openHub,
    openProject,
    openBuildingTab,
    authUser,
    authAccessToken,
    authAccessTokenRef,
    authFetch,
    reAuthModalOpen,
    reAuthModalState,
    reAuthResumeNonce,
    signInNotice,
    handleReAuthVerified,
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
    markNotificationRead,
    markAllNotificationsRead,
    showSelfActivity,
    setShowSelfActivity,
    syncError,
    setSyncError,
    lastCloudPullUtc,
    lastCloudPushUtc,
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
    showActionToast,
    toggleHeaderPopover,
    accessibleProjects,
    activeProject,
    userRoleByProject,
    effectiveCanCreateProject,
    effectiveCanManageBuildings,
    effectiveCanManageMembers,
    effectiveReadOnly,
    isProjectAdmin,
    userIdentityTokens,
    actorIdentityTokens,
    activeBuilding,
    issues,
    federatedModels,
    originOffset,
    lastSync,
    isImported,
    teamMembers,
    loadCloudWorkspaceNow,
    loadedCloudDirectories,
    updateDirectoryMember,
    handleClear3dCacheOnly,
    isTH,
    updateProject,
    updateBuilding,
    switchToBuilding,
    activeBuildingGates,
    handleImportBimsync,
    handleExportBimsync,
    pushWebUpdatesToCloud,
    queueDebouncedWebPush,
    getIssueForEdit,
    pullCloudUpdatesNow,
    pullCloudModelsNow,
    persistProjectToCloud,
    persistBuildingToCloud,
    handleCreateProject,
    handleDeleteProject,
    handleSignOut,
    handleAddBuilding,
    handleDeleteBuilding,
    copyToClipboard,
    openIssue,
    handleCopyShareLink,
    setAuthUser,
    authChecked,
    projectMembers,
    superAdminEmails,
    shareLinks,
    membersModalOpen,
    membersModalProjectId,
    profileModalOpen,
    profileLangAppliedRef,
    actionToast,
    handleInviteMember,
    handleChangeMemberRole,
    handleRemoveMember,
    handleUpdateMemberProfile,
    applySavedSelfProfile,
    handleChangeMemberSuspension,
    handleAddSuperAdmin,
    handleRemoveSuperAdmin,
    handleCreateGuestShareLink,
    handleRevokeGuestShareLink,
    supabaseReady,
    search,
  };
}

const PortalContext = React.createContext<ReturnType<typeof usePortalState> | null>(null);

export function usePortal() {
  const portal = React.useContext(PortalContext);
  if (!portal) throw new Error("PortalProvider is required");
  return portal;
}

export function PortalProvider({ supabaseReady, children }: { supabaseReady: boolean; children: React.ReactNode }) {
  const portal = usePortalState(supabaseReady);
  const {
    lang,
    setLang,
    isReadOnly,
    activeProjectId,
    openProject,
    authUser,
    setAuthUser,
    authAccessToken,
    authChecked,
    projectMembers,
    superAdminEmails,
    shareLinks,
    membersModalOpen,
    setMembersModalOpen,
    membersModalProjectId,
    profileModalOpen,
    setProfileModalOpen,
    profileLangAppliedRef,
    projects,
    actionToast,
    syncError,
    setSyncError,
    showActionToast,
    accessibleProjects,
    activeProject,
    userRoleByProject,
    isTH,
    switchToBuilding,
    handleSignOut,
    handleReAuthVerified,
    handleInviteMember,
    handleChangeMemberRole,
    handleRemoveMember,
    handleUpdateMemberProfile,
    applySavedSelfProfile,
    handleChangeMemberSuspension,
    handleAddSuperAdmin,
    handleRemoveSuperAdmin,
    handleCreateGuestShareLink,
    handleRevokeGuestShareLink,
  } = portal;
  const { loadedCloudDirectories, updateDirectoryMember } = portal;
  if (!portal.guestToken && supabaseReady && !authChecked) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-bim-canvas p-4">
        <div className="w-full max-w-sm rounded-xl border border-bim-line bg-bim-surface p-6 text-center shadow">
          <div className="mx-auto mb-3 flex h-10 w-10 items-center justify-center rounded-[24%] bg-bim-brand text-lg font-bold text-white">
            B
          </div>
          <div className="text-sm font-bold text-bim-ink">BIM Issue Manager</div>
          <div className="mt-1 text-xs text-bim-ink2">
            {isTH ? "กำลังตรวจสอบสิทธิ์เข้าสู่ระบบ..." : "Verifying authentication session..."}
          </div>
        </div>
      </main>
    );
  }

  if (!portal.guestToken && !authUser) {
    return (
      <AuthSignInScreen
        lang={lang}
        supabaseReady={supabaseReady}
        noticeMsg={portal.signInNotice}
        onToggleLang={() => setLang(isTH ? "en" : "th")}
        onLocalSignIn={(session) => {
          setAuthUser(session);
        }}
      />
    );
  }

  if (!isReadOnly && authUser && authUser.accountSuspended && !authUser.isSuperAdmin) {
    return (
      <main className="flex min-h-screen flex-col bg-bim-canvas">
        <header className="flex items-center justify-between border-b border-bim-line bg-bim-surface px-4 py-2.5">
          <div className="flex items-center gap-2">
            <div className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white">
              B
            </div>
            <span className="text-xs font-bold text-bim-ink">BIM Issue Manager</span>
          </div>
          <div className="flex items-center gap-2">
            <RichTooltip layout="contents" title={isTH ? "สลับภาษา" : "Change language"}
              description={isTH ? "สลับการแสดงผลระหว่างภาษาไทยและอังกฤษ" : "Switch between Thai and English."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setLang(isTH ? "en" : "th")}
                className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink"
              >
                {isTH ? "TH / EN" : "EN / TH"}
              </button>
            </RichTooltip>
            <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
              description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => void handleSignOut()}
                className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger"
              >
                <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
                <span>{isTH ? "ออกจากระบบ" : "Sign Out"}</span>
              </button>
            </RichTooltip>
          </div>
        </header>

        <div className="flex flex-1 items-center justify-center p-4">
          <div className="w-full max-w-lg rounded-xl border border-bim-lineStrong bg-bim-surface p-7 text-center shadow-md">
            <div className="mx-auto mb-3 flex h-12 w-12 items-center justify-center rounded-full border border-red-200 bg-bim-dangerSoft text-bim-danger">
              <ShieldOff className="h-6 w-6" strokeWidth={2} />
            </div>
            <span className="inline-flex items-center rounded-full border border-red-200 bg-bim-dangerSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-danger">
              {isTH ? "บัญชีถูกระงับการใช้งานทั้งหมด (Global)" : "Account Globally Suspended"}
            </span>
            <h1 className="mt-2 text-base font-bold text-bim-ink">
              {isTH
                ? "บัญชีของคุณถูกระงับการใช้งานชั่วคราว"
                : "Your account has been temporarily suspended"}
            </h1>
            <p className="mt-2 text-xs text-bim-ink2">
              {isTH
                ? "ผู้ดูแลระดับ Super Admin ได้ระงับการเข้าใช้งานบัญชีนี้ทั้งบน Web Portal ทุกโปรเจกต์และ Desktop Sync กรุณาติดต่อผู้ดูแลระบบ"
                : "A Super Admin has temporarily suspended this account across all Web Portal projects and Desktop Sync."}
            </p>
            <div className="mt-4 space-y-1.5 rounded-lg border border-bim-line bg-bim-surfaceAlt p-3 text-left text-xs">
              <div className="flex justify-between gap-2">
                <span className="font-semibold text-bim-ink3">
                  {isTH ? "บัญชีที่เข้าสู่ระบบ:" : "Account:"}
                </span>
                <span className="font-mono font-bold text-bim-ink">{authUser.email}</span>
              </div>
              {authUser.suspendedAtUtc && (
                <div className="flex justify-between gap-2">
                  <span className="font-semibold text-bim-ink3">
                    {isTH ? "ระงับเมื่อ:" : "Suspended at:"}
                  </span>
                  <span className="font-mono text-bim-ink2">
                    {new Date(authUser.suspendedAtUtc).toLocaleString(isTH ? "th-TH" : "en-US")}
                  </span>
                </div>
              )}
              {authUser.suspendedReason && (
                <div className="flex justify-between gap-2">
                  <span className="font-semibold text-bim-ink3">
                    {isTH ? "เหตุผล:" : "Reason:"}
                  </span>
                  <span className="text-right font-semibold text-bim-danger">
                    {authUser.suspendedReason}
                  </span>
                </div>
              )}
            </div>
            <div className="mt-5 flex justify-center">
              <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
                description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => void handleSignOut()}
                  className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                >
                  <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
                  <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}</span>
                </button>
              </RichTooltip>
            </div>
          </div>
        </div>
      </main>
    );
  }

  if (!isReadOnly && authUser && !authUser.isSuperAdmin && accessibleProjects.length === 0) {
    const cleanMyEmail = normalizeEmail(authUser.email);
    const mySuspendedMemberships = projectMembers.filter(
      (m) =>
        (m.isSuspended || m.suspendScope === "project") &&
        ((m.userId && m.userId === authUser.id) || normalizeEmail(m.email) === cleanMyEmail)
    );
    const isProjectSuspendedOnly = mySuspendedMemberships.length > 0;
    const firstSusp = mySuspendedMemberships[0];

    return (
      <main className="flex min-h-screen flex-col bg-bim-canvas">
        <header className="flex items-center justify-between border-b border-bim-line bg-bim-surface px-4 py-2.5">
          <div className="flex items-center gap-2">
            <div className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white">
              B
            </div>
            <span className="text-xs font-bold text-bim-ink">BIM Issue Manager</span>
          </div>
          <div className="flex items-center gap-2">
            <RichTooltip layout="contents" title={isTH ? "สลับภาษา" : "Change language"}
              description={isTH ? "สลับการแสดงผลระหว่างภาษาไทยและอังกฤษ" : "Switch between Thai and English."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setLang(isTH ? "en" : "th")}
                className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink"
              >
                {isTH ? "TH / EN" : "EN / TH"}
              </button>
            </RichTooltip>
            <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
              description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => void handleSignOut()}
                className="h-8 cursor-pointer rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger"
              >
                {isTH ? "ออกจากระบบ" : "Sign Out"}
              </button>
            </RichTooltip>
          </div>
        </header>

        <div className="flex flex-1 items-center justify-center p-4">
          <div className="w-full max-w-lg rounded-xl border border-bim-lineStrong bg-bim-surface p-7 text-center shadow-md">
            <div className="mx-auto mb-3 flex h-12 w-12 items-center justify-center rounded-full border border-bim-warn/40 bg-bim-warnSoft text-bim-warn">
              {isProjectSuspendedOnly ? (
                <Ban className="h-6 w-6" strokeWidth={2} />
              ) : (
                <Clock className="h-6 w-6" strokeWidth={2} />
              )}
            </div>
            <h1 className="text-base font-bold text-bim-ink">
              {isProjectSuspendedOnly
                ? isTH
                  ? "สิทธิ์การเข้าถึงโปรเจกต์ถูกระงับชั่วคราว"
                  : "Project access temporarily suspended"
                : isTH
                  ? "บัญชีนี้ยังไม่ได้รับสิทธิ์เข้าถึงโปรเจกต์"
                  : "Account authenticated, awaiting project invite"}
            </h1>
            <p className="mt-2 text-xs text-bim-ink2">
              {isProjectSuspendedOnly
                ? isTH
                  ? "TeamAdmin หรือ Super Admin ได้พักสิทธิ์ของคุณในโปรเจกต์ไว้ชั่วคราว ข้อมูลงานและรูปภาพทั้งหมดยังคงอยู่ในระบบ"
                  : "A TeamAdmin or Super Admin temporarily paused your access in this project. All activity and snapshots remain preserved."
                : isTH
                  ? "คุณยืนยันตัวตนสำเร็จแล้ว แต่อีเมลนี้ยังไม่อยู่ในรายชื่อสมาชิก (project_members) หรือ Global Super Admin (app_admins)"
                  : "You signed in successfully, but this email is not listed in project_members or app_admins yet."}
            </p>
            {isProjectSuspendedOnly && firstSusp?.suspendedReason && (
              <div className="mt-3 rounded-lg border border-amber-200 bg-bim-warnSoft px-3 py-2 text-xs font-semibold text-bim-warn">
                {isTH ? "เหตุผล: " : "Reason: "}
                {firstSusp.suspendedReason}
              </div>
            )}
            <div className="mt-4 inline-flex flex-wrap items-center justify-center gap-2 rounded-lg border border-bim-line bg-bim-surfaceAlt px-3.5 py-2">
              <code className="text-xs font-bold text-bim-brandDark">{authUser.email}</code>
              <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
                {authUser.providerLabel}
              </span>
            </div>
            <p className="mt-3 text-[11.5px] text-bim-ink3">
              {isProjectSuspendedOnly
                ? isTH
                  ? "กรุณาติดต่อ TeamAdmin หรือ Super Admin เพื่อเปิดใช้งานสิทธิ์อีกครั้ง"
                  : "Please contact your TeamAdmin or Super Admin to reactivate your access."
                : isTH
                  ? "กรุณาส่งอีเมลนี้ให้ Super Admin หรือ TeamAdmin ของโปรเจกต์เพื่อเชิญเข้าร่วม"
                  : "Share this email with your Super Admin or Project TeamAdmin so they can invite you."}
            </p>
            <div className="mt-5 flex flex-wrap justify-center gap-2">
              <RichTooltip layout="contents" title={isTH ? "คัดลอกอีเมลบัญชี" : "Copy account email"}
                description={isTH ? "คัดลอกอีเมลของบัญชีนี้ไปยังคลิปบอร์ด" : "Copy this account’s email address to the clipboard."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => void navigator.clipboard?.writeText(authUser.email)}
                  className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  <Copy className="h-3.5 w-3.5" strokeWidth={2} />
                  <span>{isTH ? "คัดลอกอีเมล" : "Copy Email"}</span>
                </button>
              </RichTooltip>
              <RichTooltip layout="contents" title={isTH ? "ออกจากระบบ" : "Sign out"}
                description={isTH ? "ออกจากเซสชัน Web Portal ปัจจุบัน" : "End the current Web Portal session."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => void handleSignOut()}
                  className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                >
                  <RefreshCw className="h-3.5 w-3.5" strokeWidth={2} />
                  <span>{isTH ? "เปลี่ยนบัญชี (Switch Account)" : "Switch Account"}</span>
                </button>
              </RichTooltip>
            </div>
          </div>
        </div>
      </main>
    );
  }

  return (
    <PortalContext.Provider value={portal}>
      <div className="flex min-h-screen flex-col max-lg:has-[[data-active-3d-workspace]]:h-dvh max-lg:has-[[data-active-3d-workspace]]:min-h-0 lg:h-screen lg:overflow-hidden print:h-auto print:overflow-visible">
        <PortalTopbar />
        <main className="flex min-h-0 flex-1 flex-col overflow-y-auto p-3 max-lg:has-[[data-active-3d-workspace]]:overflow-hidden max-lg:has-[[data-active-3d-workspace]]:p-0 lg:overflow-hidden print:overflow-visible print:p-0">
          {syncError && (
            <div className="mb-2 flex shrink-0 items-center justify-between gap-2 rounded-md border border-bim-danger/40 bg-bim-dangerSoft px-3 py-2 text-xs font-medium text-bim-danger">
              <span><AlertTriangle size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {syncError}</span>
              <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
                description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button aria-label={isTH ? "ปิดข้อความ" : "Dismiss message"}
                  type="button"
                  onClick={() => setSyncError("")}
                  className="shrink-0 rounded px-1.5 py-0.5 font-bold hover:bg-bim-surface/60"
                >
                  <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                </button>
              </RichTooltip>
            </div>
          )}

          {children}
        </main>
        {actionToast && (
          <div
            role="status"
            aria-live="polite"
            className="fixed bottom-4 right-4 z-50 inline-flex items-center gap-2 rounded-lg border border-slate-700/60 bg-slate-900/95 px-3.5 py-2 text-xs font-semibold text-white shadow-lg backdrop-blur-md"
          >
            <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" strokeWidth={2} />
            <span>{actionToast}</span>
          </div>
        )}

        {authUser && membersModalOpen && (() => {
          const membersModalProj =
            projects.find((p) => p.id === membersModalProjectId) ?? activeProject;
          if (!membersModalProj) return null;
          return (
            <ProjectMembersModal
              lang={lang}
              isOpen={membersModalOpen}
              onClose={() => setMembersModalOpen(false)}
              currentUser={authUser}
              authAccessToken={authAccessToken}
              supabaseReady={supabaseReady}
              project={membersModalProj}
              members={projectMembers}
              superAdminEmails={superAdminEmails}
              shareLinks={shareLinks}
              onInviteMember={handleInviteMember}
              onChangeMemberRole={handleChangeMemberRole}
              onRemoveMember={handleRemoveMember}
              onUpdateMemberProfile={handleUpdateMemberProfile}
              cloudDirectory={loadedCloudDirectories?.[membersModalProj.id]}
              onUpdateDirectoryMember={updateDirectoryMember}
              onChangeMemberSuspension={handleChangeMemberSuspension}
              onAddSuperAdmin={handleAddSuperAdmin}
              onRemoveSuperAdmin={handleRemoveSuperAdmin}
              onCreateShareLink={handleCreateGuestShareLink}
              onRevokeShareLink={handleRevokeGuestShareLink}
            />
          );
        })()}

        {authUser && profileModalOpen && (
          <UserProfileModal
            isOpen={profileModalOpen}
            onClose={() => setProfileModalOpen(false)}
            lang={lang}
            authUser={authUser}
            authAccessToken={authAccessToken}
            supabaseReady={supabaseReady}
            projects={accessibleProjects}
            activeProjectId={activeProject?.id ?? ""}
            userRoleByProject={userRoleByProject}
            onProfileSaved={(updated, nextLang) => {
              setAuthUser((prev) => (prev ? { ...prev, ...updated } : prev));
              // Keep the in-memory team lists (@Mention picker, assignee pickers, activity actor)
              // aligned with the profile that was just saved in the database.
              applySavedSelfProfile(updated);
              if (nextLang === "th" || nextLang === "en") {
                profileLangAppliedRef.current = true;
                setLang(nextLang);
              }
              showActionToast(
                (nextLang ?? lang) === "th"
                  ? "บันทึกโปรไฟล์เรียบร้อยแล้ว"
                  : "Profile saved"
              );
            }}
            onOpenProject={(projId) => {
              const target = accessibleProjects.find((p) => p.id === projId);
              if (target && target.buildings.length === 1) {
                switchToBuilding(projId, target.buildings[0].id);
              } else {
                openProject(projId);
              }
            }}
            onSignOut={() => void handleSignOut()}
          />
        )}

        {authUser && portal.reAuthModalState?.open && (
          <SessionReAuthModal
            isOpen={Boolean(portal.reAuthModalState?.open)}
            lang={lang}
            authUser={authUser}
            reason={portal.reAuthModalState.reason}
            onToggleLang={() => setLang(isTH ? "en" : "th")}
            onVerified={handleReAuthVerified}
            onSignOut={() => void handleSignOut()}
          />
        )}
      </div>
    </PortalContext.Provider>
  );
}
