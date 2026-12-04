"use client";

import dynamic from "next/dynamic";
import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import { exportBimsyncArchive } from "@/lib/bimsync-exporter";
import { parseBimsyncArchive, type ParsedBimsyncPackage } from "@/lib/bimsync-parser";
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
import { hydrateIssueMediaDataUrls, issueMediaSource } from "@/lib/issue-media-client";
import { discardFailedIssueEdit, mergeProjectedIssues } from "@/lib/issue-snapshot-merge";
import { autoMatchIssueToRoom } from "@/lib/spatial-link";
import { clearAllCachedFrags, listCachedFrags } from "@/lib/frag-cache";
import type { IfcPreflightResult } from "@/lib/ifc-preflight";
import { evaluateWizardGates } from "@/lib/setup-wizard-logic";
import type { BuildingMetadataPatch } from "@/lib/cloud-workspace-store";
import { uploadFileToPresignedUrl, type CloudUploadProgress } from "@/lib/r2-client-upload";
import {
  Ban,
  Box,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  Clock,
  Compass,
  Copy,
  Eye,
  FileText,
  Layers,
  Lock,
  LogOut,
  RefreshCw,
  RotateCcw,
  Settings,
  ShieldOff,
  User,
  Users,
  X,
} from "lucide-react";
import { getStatusBadgeClass, ISSUE_STATUS_THEME } from "@/lib/status-theme";
import { CompactStatusFilter } from "./ui/CompactStatusFilter";
import { IssueCardContextMenu } from "./ui/IssueCardContextMenu";
import { OutlinedSelect } from "./ui/OutlinedSelect";
import type { ViewportCommandAction } from "./TrackAViewport";
import {
  ALL_ISSUE_STATUSES,
  buildIssueDeepLinkUrl,
  buildUserIdentityTokens,
  canAttachOrReplyOnWeb,
  canChangeIssueStatusOnWeb,
  detectMentionMatch,
  isIssueOverdue,
  resolveIssueIdFromQuery,
  resolveIssueParticipantRole,
  sortIssues,
  type IssueSortMode,
} from "@/lib/issue-permissions";
import type {
  BimIssueModel,
  BuildingIssueSnapshotPayload,
  BuildingIssueSummary,
  BuildingWorkspace,
  FederatedModelEntry,
  FloorModel,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  ImageRole,
  IssuePriority,
  IssueStatus,
  ProjectWorkspace,
  TeamMemberModel,
  WorkspaceTabId,
} from "@/lib/types";
import { ActivityTimeline } from "./ActivityTimeline";
import { AttachmentsCard } from "./AttachmentsCard";
import { AuthSignInScreen } from "./AuthSignInScreen";
import { BeforeAfterWipe } from "./BeforeAfterWipe";
import { BuildingSelectorPanel } from "./BuildingSelectorPanel";
import { ClearanceReportPanel } from "./ClearanceReportPanel";
import { CloudSyncPanel } from "./CloudSyncPanel";
import { ElementRefsCard } from "./ElementRefsCard";
import type { CloudSyncPackageItem } from "@/lib/cloud-sync-shared";
import { GuidedSetupWizard } from "./GuidedSetupWizard";
import { ProjectHubPanel } from "./ProjectHubPanel";
import {
  ProjectMembersModal,
  type MemberProfileUpdateInput,
  type MemberProfileUpdateResult,
  type MemberSuspensionChangeInput,
  type MemberSuspensionChangeResult,
} from "./ProjectMembersModal";
import { UserProfileModal } from "./UserProfileModal";
import { createBrowserSupabase } from "@/lib/supabase";
import {
  AVATAR_TONE_HEX,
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
  formatProviderLabel,
  getInitials,
  inferEmailProviderHint,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseUserProfileMetadata,
  resolveUserProjectRole,
  upsertTeamMemberProfile,
  type AuthUserSession,
  type GuestShareLinkRecord,
  type MemberSuspendScope,
  type ProjectMemberRecord,
  type ProjectRole,
} from "@/lib/auth-rbac";

const TrackAViewport = dynamic(() => import("./TrackAViewport"), {
  ssr: false,
  loading: () => (
    <div className="flex min-h-[380px] flex-1 items-center justify-center rounded-lg border border-bim-line bg-bim-surface text-xs text-bim-ink2">
      ⏳ Loading Three.js &amp; web-ifc 3D Track A Engine...
    </div>
  ),
});

interface UnifiedWorkspaceProps {
  supabaseReady: boolean;
}

function dedupeBuildingFloors(floors: FloorModel[]): FloorModel[] {
  const seen = new Set<string>();
  return floors.map((fl, idx) => {
    const base = fl.id || `fl-${idx}`;
    const uniqueId = seen.has(base) ? `${base}-${idx}` : base;
    seen.add(uniqueId);
    return uniqueId === fl.id ? fl : { ...fl, id: uniqueId };
  });
}

export function UnifiedWorkspace({ supabaseReady }: UnifiedWorkspaceProps) {
  const [lang, setLang] = useState<"th" | "en">("th");
  const [isReadOnly, setIsReadOnly] = useState(false);

  // Auth + Option A RBAC state (Global Super Admin + Project TeamAdmin / Assignee / Watcher)
  const [authUser, setAuthUser] = useState<AuthUserSession | null>(null);
  const [authAccessToken, setAuthAccessToken] = useState<string | null>(null);
  const authAccessTokenRef = useRef<string | null>(null);
  const [authChecked, setAuthChecked] = useState<boolean>(!supabaseReady);
  const [projectMembers, setProjectMembers] = useState<ProjectMemberRecord[]>([]);
  const [superAdminEmails, setSuperAdminEmails] = useState<string[]>([...BUILTIN_SUPER_ADMIN_EMAILS]);
  const [shareLinks, setShareLinks] = useState<GuestShareLinkRecord[]>([]);
  const [membersModalOpen, setMembersModalOpen] = useState(false);
  const [membersModalProjectId, setMembersModalProjectId] = useState<string>("");
  const [userMenuOpen, setUserMenuOpen] = useState(false);
  const [profileModalOpen, setProfileModalOpen] = useState(false);
  const profileLangAppliedRef = useRef(false);

  // 3-Level Navigation: 'hub' (Projects) -> 'buildings' (Building Selector) -> 'workspace' (Active Building)
  const [viewLevel, setViewLevel] = useState<"hub" | "buildings" | "workspace">("hub");
  const [wsTab, setWsTab] = useState<WorkspaceTabId>("view3d");

  const [projects, setProjects] = useState<ProjectWorkspace[]>([]);
  const [activeProjectId, setActiveProjectId] = useState<string>("");
  const [activeBuildingId, setActiveBuildingId] = useState<string>("");

  const [floorId, setFloorId] = useState<string>("__all__");
  const [selectedIssueId, setSelectedIssueId] = useState<string>("");

  const [searchQuery, setSearchQuery] = useState("");
  const [statusFilter, setStatusFilter] = useState<"ALL" | IssueStatus>("ALL");
  const [quickView, setQuickView] = useState<"all" | "my_issues" | "watching" | "overdue">("all");
  const [assigneeFilter, setAssigneeFilter] = useState<string>("ALL");
  const [priorityFilter, setPriorityFilter] = useState<"ALL" | IssuePriority>("ALL");
  const [rootCauseFilter, setRootCauseFilter] = useState<string>("ALL");
  const [sortMode, setSortMode] = useState<IssueSortMode>("issueNo");
  const [focusElementRequest, setFocusElementRequest] = useState<{
    elementId: number;
    modelName?: string;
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
  const [actionToast, setActionToast] = useState<string | null>(null);
  const toastTimerRef = useRef<number | null>(null);
  const [quickGallery, setQuickGallery] = useState<{
    issueId: string;
    index: number;
  } | null>(null);
  const [notifMenuOpen, setNotifMenuOpen] = useState(false);
  const [notifTab, setNotifTab] = useState<"all" | "unread" | "mentions">("all");
  const [notifications, setNotifications] = useState<
    Array<{
      id: string;
      issueId: string;
      displayId: string;
      title: string;
      summary: string;
      actor: string;
      occurredAtUtc: string;
      unread: boolean;
      isMention?: boolean;
    }>
  >([]);
  const [syncError, setSyncError] = useState("");
  const [lastCloudPullUtc, setLastCloudPullUtc] = useState<string | null>(null);
  const [lastCloudPushUtc, setLastCloudPushUtc] = useState<string | null>(null);
  const [cloudSyncBusy, setCloudSyncBusy] = useState(false);
  const seenCloudPackageIdsRef = useRef<Set<string>>(new Set());
  const lastPullUtcByBuildingRef = useRef<Map<string, string>>(new Map());
  const cloudPullInFlightSetRef = useRef<Set<string>>(new Set());
  const issueCacheLoadsRef = useRef(new Map<string, Promise<CachedBuildingIssuesRecord | null>>());
  const issueRevisionsRef = useRef(new Map<string, { revision: number; mediaExpiresAtUtc: string }>());
  const pendingIssueEditsRef = useRef(new Map<string, Map<string, { issue: BimIssueModel; previous?: BimIssueModel }>>());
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
  const initialUrlParamsRef = useRef<{
    project?: string | null;
    building?: string | null;
    tab?: string | null;
    issue?: string | null;
    token?: string | null;
  } | null>(null);
  const appliedUrlDeepLinkRef = useRef(false);
  const [cloudWorkspaceStatus, setCloudWorkspaceStatus] = useState<
    "loading" | "idle" | "saving" | "saved" | "error"
  >("idle");
  const [cloudLastSyncUtc, setCloudLastSyncUtc] = useState<string | null>(null);
  const [cachedModelCount, setCachedModelCount] = useState(0);
  const [localDbMenuOpen, setLocalDbMenuOpen] = useState(false);
  const [switcherMenuOpen, setSwitcherMenuOpen] = useState(false);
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
    setSwitcherMenuOpen(false);
    setLocalDbMenuOpen(false);
    setNotifMenuOpen(false);
    setUserMenuOpen(false);
  }, []);

  const toggleHeaderPopover = useCallback((target: "switcher" | "localdb" | "notif" | "user") => {
    setSwitcherMenuOpen((v) => (target === "switcher" ? !v : false));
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
    () => filterAccessibleProjects(projects, authUser, projectMembers, isReadOnly),
    [projects, authUser, projectMembers, isReadOnly]
  );

  const activeProject = useMemo<ProjectWorkspace | null>(
    () =>
      accessibleProjects.find((p) => p.id === activeProjectId) ??
      accessibleProjects[0] ??
      projects[0] ??
      null,
    [accessibleProjects, projects, activeProjectId]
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
    [authUser, activeProject]
  );

  const activeBuilding = useMemo<BuildingWorkspace | null>(
    () =>
      activeProject?.buildings.find((b) => b.id === activeBuildingId) ??
      activeProject?.buildings[0] ??
      null,
    [activeProject, activeBuildingId]
  );

  const floors = activeBuilding?.floors ?? [];
  const issues = activeBuilding?.issues ?? [];
  const federatedModels = activeBuilding?.federatedModels ?? [];
  const originOffset = activeBuilding?.originOffset ?? DEFAULT_ORIGIN_OFFSET;
  const lastSync = activeBuilding?.lastSync ?? null;
  const isImported = Boolean(activeBuilding?.isImportedCoordinateMode || (activeBuilding?.lastSync != null));
  const teamMembers = activeProject?.teamMembers ?? [];

  useEffect(() => {
    if (typeof window === "undefined") return;

    const params = new URLSearchParams(window.location.search);
    if (params.get("mode") === "view") {
      setIsReadOnly(true);
    }
    initialUrlParamsRef.current = {
      project: params.get("project"),
      building: params.get("building"),
      tab: params.get("tab"),
      issue: params.get("issue"),
      token: params.get("mode") === "view" ? params.get("token") : null,
    };

    void listCachedFrags()
      .then((frags) => setCachedModelCount(frags.length))
      .catch(() => {});
  }, []);

  useEffect(() => {
    authUserRef.current = authUser;
  }, [authUser]);

  useEffect(() => {
    projectMembersRef.current = projectMembers;
  }, [projectMembers]);

  const loadCloudWorkspaceNow = useCallback(
    async (
      tokenOverride?: string | null,
      options?: { includeProfiles?: boolean }
    ) => {
      if (cloudWorkspaceInFlightRef.current && !options?.includeProfiles) return;
      const tok = tokenOverride ?? authAccessTokenRef.current;
      if (supabaseReady && !tok) return;

      cloudWorkspaceInFlightRef.current = true;
      setCloudWorkspaceStatus("loading");
      try {
        const projectsUrl = options?.includeProfiles
          ? "/api/projects?includeProfiles=1"
          : "/api/projects";
        const res = await fetch(projectsUrl, {
          cache: "no-store",
          headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
        });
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

        // Apply URL deep-links once when first hydrated
        const urlInit = initialUrlParamsRef.current;
        if (!appliedUrlDeepLinkRef.current) {
          appliedUrlDeepLinkRef.current = true;
          const pProj = urlInit?.project;
          const pBld = urlInit?.building;
          const pTab = urlInit?.tab;
          const resolvedProj =
            (pProj ? incomingProjects.find((p) => p.id === pProj) : null) ??
            incomingProjects[0] ??
            null;
          const resolvedBld =
            (pBld ? resolvedProj?.buildings.find((b) => b.id === pBld) : null) ??
            resolvedProj?.buildings[0] ??
            null;
          if (resolvedProj) setActiveProjectId(resolvedProj.id);
          if (resolvedBld) setActiveBuildingId(resolvedBld.id);

          if (pProj && pBld) {
            setViewLevel("workspace");
          } else if (pProj) {
            setViewLevel("buildings");
          }
          if (pTab === "plan2d" || pTab === "schedule") {
            setWsTab("view3d");
          } else if (pTab && ["setup", "view3d", "report", "sync"].includes(pTab)) {
            setWsTab(pTab as typeof wsTab);
          }
        }

        setCloudLastSyncUtc(new Date().toISOString());
        setCloudWorkspaceStatus("saved");
      } catch {
        setCloudWorkspaceStatus("error");
      } finally {
        cloudWorkspaceInFlightRef.current = false;
      }
    },
    [supabaseReady]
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

    const syncSession = async (accessToken: string | null, fallbackUser?: {
      id: string;
      email?: string;
      user_metadata?: Record<string, unknown>;
      app_metadata?: Record<string, unknown>;
    } | null) => {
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
        // fallback below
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

    void supabase.auth.getSession().then(({ data }) => {
      void syncSession(data.session?.access_token ?? null, data.session?.user ?? null);
    });

    const { data: authSub } = supabase.auth.onAuthStateChange((_ev, session) => {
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

  // Lazy-load full Auth Admin member profiles & global ban flags only when ProjectMembersModal opens
  useEffect(() => {
    if (!membersModalOpen || !supabaseReady || isReadOnly) return;
    if (!authAccessTokenRef.current) return;
    void loadCloudWorkspaceNow(undefined, { includeProfiles: true });
  }, [membersModalOpen, supabaseReady, isReadOnly, loadCloudWorkspaceNow]);

  // Send lightweight Web Presence Heartbeat every 90s while tab is visible (for 5-min Online indicator)
  useEffect(() => {
    if (isReadOnly || !supabaseReady || !authUser || !authAccessToken || authUser.accountSuspended) {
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
      if (typeof document !== "undefined" && document.visibilityState === "hidden") return;
      const tok = authAccessTokenRef.current;
      if (!tok) return;
      void fetch("/api/auth/heartbeat", {
        method: "POST",
        cache: "no-store",
        headers: {
          "Content-Type": "application/json",
          Authorization: `Bearer ${tok}`,
        },
        body: JSON.stringify({ client: detectClientLabel() }),
      }).catch(() => {});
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
  }, [isReadOnly, supabaseReady, authUser, authAccessToken]);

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
    projId: string,
    bldId: string,
    nextWsTab: WorkspaceTabId = "view3d",
    overrideProjList?: ProjectWorkspace[]
  ) => {
    const src = overrideProjList ?? projects;
    const p = src.find((x) => x.id === projId) ?? src[0];
    if (!p) {
      setViewLevel("hub");
      return;
    }
    const b = p.buildings.find((x) => x.id === bldId) ?? p.buildings[0];
    if (!b) {
      setActiveProjectId(p.id);
      setActiveBuildingId("");
      setViewLevel("buildings");
      return;
    }
    const gates = evaluateWizardGates(b);
    setActiveProjectId(p.id);
    setActiveBuildingId(b.id);
    setFloorId("__all__");
    setSelectedIssueId(b.issues[0]?.id ?? "");
    setStatusFilter("ALL");
    setQuickView("all");
    setAssigneeFilter("ALL");
    setPriorityFilter("ALL");
    setRootCauseFilter("ALL");
    setSortMode("issueNo");
    setSearchQuery("");
    setWsTab(gates.isWorkspaceUnlocked ? nextWsTab : "setup");
    setViewLevel("workspace");
  };

  const activeBuildingGates = useMemo(
    () => (activeBuilding ? evaluateWizardGates(activeBuilding) : null),
    [activeBuilding]
  );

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

  const hasActiveIssueFilters =
    floorId !== "__all__" ||
    quickView !== "all" ||
    statusFilter !== "ALL" ||
    assigneeFilter !== "ALL" ||
    priorityFilter !== "ALL" ||
    rootCauseFilter !== "ALL" ||
    searchQuery.trim() !== "";

  const handleResetIssueFilters = useCallback(() => {
    setFloorId("__all__");
    setSearchQuery("");
    setQuickView("all");
    setStatusFilter("ALL");
    setAssigneeFilter("ALL");
    setPriorityFilter("ALL");
    setRootCauseFilter("ALL");
  }, []);

  const visibleIssues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    const filtered = issues.filter((i) => {
      if (!matchesIssueFloorScope(i) || !matchesQuickView(i)) return false;
      if (statusFilter !== "ALL" && i.status !== statusFilter) return false;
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
    return sortIssues(filtered, sortMode);
  }, [
    issues,
    matchesIssueFloorScope,
    matchesQuickView,
    statusFilter,
    assigneeFilter,
    priorityFilter,
    rootCauseFilter,
    sortMode,
    searchQuery,
  ]);

  const selectedIssue = issues.find((i) => i.id === selectedIssueId) ?? visibleIssues[0] ?? issues[0] ?? null;
  const issueLoadState = activeBuilding ? issueLoadStates[activeBuilding.id] : undefined;
  const issueListLoading = issues.length === 0 && !issueLoadState;

  const mergeImportedIssues = (
    existing: BimIssueModel[],
    incoming: BimIssueModel[],
    deletedIds: string[]
  ): BimIssueModel[] => {
    const deletedSet = new Set(deletedIds);
    const byId = new Map<string, BimIssueModel>();
    for (const iss of existing) {
      if (!deletedSet.has(iss.id)) byId.set(iss.id, iss);
    }
    for (const inc of incoming) {
      if (!deletedSet.has(inc.id)) byId.set(inc.id, inc);
    }
    return Array.from(byId.values());
  };

  const stageLocalIssueImport = (buildingId: string, parsed: ParsedBimsyncPackage) => {
    const previous = stagedIssueImportsRef.current.get(buildingId);
    const issues = new Map(previous?.issues);
    const deletedIds = new Set(previous?.deletedIds);
    for (const issue of parsed.issues) {
      if (!deletedIds.has(issue.id)) issues.set(issue.id, issue);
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
          const result = await parseBimsyncArchive(buf, tgtBld.floors, tgtBld.rooms, true);
          const isEmptyPackage = result.issues.length === 0 && result.deletedIssueIds.length === 0;
          if (isEmptyPackage) {
            setSyncError(emptyDeltaWarning);
          }
          const nextIssues = isEmptyPackage
            ? tgtBld.issues
            : mergeImportedIssues(tgtBld.issues, result.issues, result.deletedIssueIds);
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
                          lastSync: result.summary,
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

      const previewParse = await parseBimsyncArchive(buf, [], [], true);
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
            ? await parseBimsyncArchive(buf, primaryBld.floors, primaryBld.rooms, true)
            : previewParse;
        const isEmptyReparse =
          reparsed.issues.length === 0 && reparsed.deletedIssueIds.length === 0;
        const nextIssues = isEmptyReparse
          ? primaryBld.issues
          : mergeImportedIssues(primaryBld.issues, reparsed.issues, reparsed.deletedIssueIds);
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
                        lastSync: reparsed.summary,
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
      bytes = await exportBimsyncArchive(
        await hydrateIssueMediaDataUrls(b.issues),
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

  const pushWebUpdatesToCloud = useCallback(
    async (
      projOverride?: ProjectWorkspace,
      bldOverride?: BuildingWorkspace,
      summaryOverride?: string,
      options?: {
        onProgress?: (p: CloudUploadProgress) => void;
        throwOnError?: boolean;
        changedIssueId?: string;
        includeExistingImages?: boolean;
        deletedIssueIds?: string[];
      }
    ) => {
      const p = projOverride ?? activeProject;
      const b = bldOverride ?? activeBuilding;
      if (!p || !b || effectiveReadOnly) return;
      const editedIssue = b.issues.find((issue) => issue.id === options?.changedIssueId);
      const isDelta = Boolean(editedIssue && issueRevisionsRef.current.has(b.id));
      const stagedImport = isDelta ? undefined : stagedIssueImportsRef.current.get(b.id);
      let mutation: { issue: BimIssueModel; previous?: BimIssueModel } | undefined;
      if (editedIssue) {
        const pending = pendingIssueEditsRef.current.get(b.id) ?? new Map();
        mutation = { issue: editedIssue, previous: pending.get(editedIssue.id)?.previous ??
          activeBuilding?.issues.find((issue) => issue.id === editedIssue.id) };
        pending.set(editedIssue.id, mutation);
        pendingIssueEditsRef.current.set(b.id, pending);
      }
      const previousPush = issuePushQueuesRef.current.get(b.id);
      let completePush!: () => void;
      const queuedPush = new Promise<void>((resolve) => { completePush = resolve; });
      issuePushQueuesRef.current.set(b.id, queuedPush);
      await previousPush;
      setCloudSyncBusy(true);
      setSyncError("");
      let accepted = false;
      try {
        const issuesToExport = editedIssue && isDelta
          ? (options?.includeExistingImages
              ? await hydrateIssueMediaDataUrls([editedIssue], { imagesOnly: true })
              : [editedIssue])
          : await hydrateIssueMediaDataUrls(b.issues);
        const bytes = await exportBimsyncArchive(
          issuesToExport,
          b.lastSync ?? { sourceModelName: `${p.projectCode}_${b.buildingCode}`, sourceHostApp: "BIMUnifiedWebPortal" },
          p.teamMembers,
          { isDelta, deletedIssueIds: Array.from(new Set([...(stagedImport?.deletedIds ?? []), ...(options?.deletedIssueIds ?? [])])) }
        );
        const afterCount = issuesToExport.reduce(
          (sum, iss) => sum + iss.images.filter((im) => im.imageRole === "After" && im.dataUrl).length,
          0
        );
        const pushedModelName =
          b.lastSync?.sourceModelName || `${p.projectCode}_${b.buildingCode}`;
        const pushedSummary = computeBuildingIssueSummary(b.issues, {
          sourceModelName: pushedModelName,
          sourceHostApp: "BIMUnifiedWebPortal",
        });

        const recordSuccessfulPush = (finalPkgId?: string) => {
          accepted = true;
          acceptedIssuePushesRef.current.set(b.id, {});
          const newer = editedIssue && pendingIssueEditsRef.current.get(b.id)?.get(editedIssue.id);
          if (newer && newer !== mutation) newer.previous = editedIssue;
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
            issues: b.issues, lastSync: b.lastSync, teamMembers: p.teamMembers, issueSummary: nextSummary,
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
          const preRes = await fetch("/api/cloud-sync/presign", {
            method: "POST",
            headers: { "Content-Type": "application/json", ...authHdrs },
            body: JSON.stringify({
              projectId: p.id,
              buildingId: b.id,
              client: "web",
            }),
          });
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
                const commitRes = await fetch("/api/cloud-sync/web-push", {
                  method: "POST",
                  headers: { "Content-Type": "application/json", ...authHdrs },
                  body: JSON.stringify({
                    projectId: p.id,
                    buildingId: b.id,
                    packageId: preData.packageId,
                    sourceModelName: pushedModelName,
                    actor: authUser?.displayName || "Web Modeler",
                    issueCount: issuesToExport.length,
                    afterCount,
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
                });
                if (commitRes.ok) {
                  const commitData = (await commitRes.json().catch(() => ({}))) as {
                    packageId?: string;
                  };
                  const committedPkgId = commitData.packageId || preData.packageId;
                  pushedViaR2 = true;
                  recordSuccessfulPush(committedPkgId);
                } else {
                  const errBody = (await commitRes.json().catch(() => ({}))) as { error?: string };
                  const errMsg =
                    errBody.error ||
                    `Failed to save .bimsync metadata to Supabase (HTTP ${commitRes.status})`;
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
                if (options?.throwOnError) {
                  throw new Error(r2ErrMsg);
                }
              }
            }
          } else {
            const preErr = (await preRes.json().catch(() => ({}))) as { error?: string };
            if (preRes.status >= 400 && preRes.status !== 503) {
              r2ErrMsg = preErr.error || `Cloud presign failed (HTTP ${preRes.status})`;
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
          const res = await fetch("/api/cloud-sync/web-push", {
            method: "POST",
            headers: { "Content-Type": "application/json", ...authHdrs },
            body: JSON.stringify({
              projectId: p.id,
              buildingId: b.id,
              packageId: presignedPackageId,
              sourceModelName: pushedModelName,
              actor: authUser?.displayName || "Web Modeler",
              issueCount: issuesToExport.length,
              afterCount,
              summary:
                summaryOverride ||
                `Web Portal update (${b.issues.length} issue(s)) by ${authUser?.displayName || "Web Modeler"}`,
              packageBase64: bytesToBase64Browser(bytes),
              issueSummary: pushedSummary,
              isDelta,
            }),
          });
          if (res.ok) {
            const inlineData = (await res.json().catch(() => ({}))) as { packageId?: string };
            const inlinePkgId = inlineData.packageId || presignedPackageId;
            recordSuccessfulPush(inlinePkgId);
          } else {
            const errBody = (await res.json().catch(() => ({}))) as { error?: string };
            const errMsg =
              errBody.error ||
              (lang === "th"
                ? `บันทึก .bimsync ลง Cloud ไม่สำเร็จ (HTTP ${res.status})`
                : `Failed to save .bimsync package (HTTP ${res.status})`);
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
        setSyncError(msg);
        if (options?.throwOnError) {
          throw err instanceof Error ? err : new Error(msg);
        }
      } finally {
        if (editedIssue && !accepted && mutation) {
          const pending = pendingIssueEditsRef.current.get(b.id);
          if (discardFailedIssueEdit(pending, editedIssue.id, mutation)) {
            issueRevisionsRef.current.delete(b.id);
            const previous = mutation.previous;
            if (previous) updateBuilding(p.id, b.id, (current) => ({
              ...current,
              issues: current.issues.map((issue) => issue === editedIssue ? previous : issue),
            }));
          }
        }
        setCloudSyncBusy(false);
        completePush();
        if (issuePushQueuesRef.current.get(b.id) === queuedPush) issuePushQueuesRef.current.delete(b.id);
      }
    },
    [activeProject, activeBuilding, effectiveReadOnly, authUser, lang, updateBuilding]
  );

  const pullCloudUpdatesForBuilding = useCallback(
    async (
      p: ProjectWorkspace,
      b: BuildingWorkspace,
      { silent = false, forceFull = false }: { silent?: boolean; forceFull?: boolean } = {}
    ) => {
      if (!p || !b || cloudPullInFlightSetRef.current.has(b.id)) return;
      cloudPullInFlightSetRef.current.add(b.id);
      const accessToken = authAccessTokenRef.current;
      const cacheGeneration = issueCacheGenerationRef.current;
      const acceptedPush = acceptedIssuePushesRef.current.get(b.id);
      const isCurrentPull = () => authAccessTokenRef.current === accessToken && issueCacheGenerationRef.current === cacheGeneration;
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
        const guestLink = initialUrlParamsRef.current;
        const guestToken = !accessToken && guestLink?.project === p.id ? guestLink.token : null;
        const snapshotParams = new URLSearchParams({ projectId: p.id, buildingId: b.id,
          ...(guestToken ? { token: guestToken } : {}),
          ...(sinceRevision !== undefined ? { sinceRevision: String(sinceRevision) } : {}) });
        const snapshotRes = await fetch(`/api/issues?${snapshotParams}`, { cache: "no-store", headers: authHeaders });
        if (!snapshotRes.ok) throw new Error(isTH ? "โหลดประเด็นไม่สำเร็จ ระบบจะลองอีกครั้ง" : "Could not load issues. Retrying automatically.");
        const snapshot = await snapshotRes.json() as BuildingIssueSnapshotPayload |
          { fallbackToLegacyPull: true } | { unchanged: true; serverTimeUtc: string };
        if (!isCurrentPull()) return;
        if (!("fallbackToLegacyPull" in snapshot)) {
          markLoad("loaded");
          if ("unchanged" in snapshot) {
            if (!silent) setLastCloudPullUtc(snapshot.serverTimeUtc);
            return;
          }
          const projectedIssues = snapshot.issues.map((issue) => {
            const match = autoMatchIssueToRoom(issue, b.floors, b.rooms);
            return { ...issue, floorId: match.floorId, roomId: match.roomId, pin2dXPct: match.xPct, pin2dYPct: match.yPct };
          });
          const pending = pendingIssueEditsRef.current.get(b.id);
          const latestStage = stagedIssueImportsRef.current.get(b.id);
          const staged = latestStage ?? stagedAtFetch;
          const issuesWithImports = staged
            ? mergeImportedIssues(projectedIssues, Array.from(staged.issues.values()), Array.from(staged.deletedIds))
            : projectedIssues;
          const issueRows: BimIssueModel[] = issuesWithImports.map((issue) => {
            const edit = pending?.get(issue.id)?.issue;
            if (!edit) return issue;
            if (Date.parse(edit.updatedAtUtc) > Date.parse(issue.updatedAtUtc)) return edit;
            pending?.delete(issue.id);
            return issue;
          });
          if (!stagedAtFetch || latestStage) {
            issueRevisionsRef.current.set(b.id, { revision: snapshot.revision, mediaExpiresAtUtc: snapshot.mediaExpiresAtUtc });
          }
          const previousIssues = b.issues.length ? b.issues : cached?.projectId === p.id ? cached.issues : [];
          if (!wasEmpty && version?.revision !== snapshot.revision && !seenCloudPackageIdsRef.current.has(snapshot.watermarkPackageId)) {
            const previousById = new Map(previousIssues.map((item) => [item.id, item]));
            const updates = projectedIssues.filter((item) => {
              const previous = previousById.get(item.id);
              return !previous || previous.updatedAtUtc !== item.updatedAtUtc || previous.timeline.length !== item.timeline.length;
            }).slice(0, 5).map((item) => {
              const comment = item.timeline.find((entry) => entry.category === "COMMENT");
              const isMention = Boolean(comment?.commentBody && detectMentionMatch(comment.commentBody, userIdentityTokens));
              const source = snapshot.lastSync?.sourceHostApp || "Cloud Sync";
              return {
                id: `notif-${snapshot.watermarkPackageId}-${item.id}`, issueId: item.id,
                displayId: item.displayId || item.id.slice(0, 8), title: item.title,
                summary: isMention ? `@Mention: ${comment?.commentBody}` :
                  (isTH ? `อัปเดตจาก ${source} · สถานะ ${item.status}` : `Updated from ${source} · Status ${item.status}`),
                actor: item.updatedBy || source, occurredAtUtc: item.updatedAtUtc, unread: true, isMention,
              };
            });
            if (updates.length) setNotifications((prev) => [...updates, ...prev].slice(0, 30));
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
          legacyIssueTombstonesRef.current.set(b.id, new Set(legacyCache.legacyTombstoneIds));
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
        const res = await fetch(`/api/cloud-sync/pull?${sp.toString()}`, {
          cache: "no-store",
          headers: authHeaders,
        });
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

        let prevIds = new Set(b.issues.map((x) => x.id));
        const parsedPackages: Array<{ pkg: CloudSyncPackageItem; parsed: ParsedBimsyncPackage }> =
          [];
        const newNotifs: Array<{
          id: string;
          issueId: string;
          displayId: string;
          title: string;
          summary: string;
          actor: string;
          occurredAtUtc: string;
          unread: boolean;
          isMention?: boolean;
        }> = [];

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
            const parsed = await parseBimsyncArchive(bytes, b.floors, b.rooms, true);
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

          if (!wasEmpty && (parsed.issues.length > 0 || parsed.deletedIssueIds.length > 0)) {
            const sourceLabel =
              pkg.sourceClient === "web"
                ? "Web Portal"
                : pkg.sourceClient === "revit"
                  ? "Revit"
                  : "Navisworks";
            for (const inc of parsed.issues.slice(0, 5)) {
              const isNew = !prevIds.has(inc.id);
              const latestComment = inc.timeline.find((t) => t.category === "COMMENT");
              const isMention = Boolean(
                latestComment?.commentBody &&
                  detectMentionMatch(latestComment.commentBody, userIdentityTokens)
              );
              newNotifs.push({
                id: `notif-${pkg.packageId}-${inc.id}`,
                issueId: inc.id,
                displayId: inc.displayId || inc.id.slice(0, 8),
                title: inc.title,
                summary:
                  isMention && latestComment?.commentBody
                    ? `@Mention: ${latestComment.commentBody}`
                    : isNew
                      ? isTH
                        ? `🆕 ประเด็นใหม่จาก ${sourceLabel} (${pkg.actor || "Coordinator"})`
                        : `🆕 New issue from ${sourceLabel} (${pkg.actor || "Coordinator"})`
                      : isTH
                        ? `🔄 อัปเดตจาก ${sourceLabel} · สถานะ ${inc.status}`
                        : `🔄 Updated from ${sourceLabel} · Status ${inc.status}`,
                actor: pkg.actor || "Coordinator",
                occurredAtUtc: pkg.createdAtUtc,
                unread: true,
                isMention,
              });
            }
            prevIds = new Set([...prevIds, ...parsed.issues.map((x) => x.id)]);
          }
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
          for (const { parsed } of parsedPackages) {
            if (parsed.issues.length > 0 || parsed.deletedIssueIds.length > 0) {
              parsed.deletedIssueIds.forEach((id) => tombstones.add(id));
              computedMergedIssues = mergeProjectedIssues(
                computedMergedIssues,
                parsed.issues,
                Array.from(tombstones)
              );
            }
            if (parsed.teamMembers.length > 0) {
              computedTeamMembers = parsed.teamMembers;
            }
            computedLatestSync = parsed.summary;
          }
          legacyIssueTombstonesRef.current.set(b.id, tombstones);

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
                for (const { parsed } of parsedPackages) {
                  if (parsed.issues.length > 0 || parsed.deletedIssueIds.length > 0) {
                    parsed.deletedIssueIds.forEach((id) => replayTombstones.add(id));
                    mergedIssues = mergeProjectedIssues(
                      mergedIssues,
                      parsed.issues,
                      Array.from(replayTombstones)
                    );
                  }
                  if (parsed.teamMembers.length > 0) {
                    nextTeamMembers = parsed.teamMembers;
                  }
                  latestSummary = parsed.summary;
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
            void fetch("/api/buildings", {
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
            }).catch(() => {});
          }

          if (newNotifs.length > 0) {
            setNotifications((prev) => [...newNotifs, ...prev].slice(0, 30));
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
        cloudPullInFlightSetRef.current.delete(b.id);
        if (showedBusy) {
          setCloudSyncBusy(false);
        }
      }
    },
    [isTH, isReadOnly, userIdentityTokens]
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
    if (!p || !b || cloudModelsInFlightRef.current) return;
    cloudModelsInFlightRef.current = true;
    try {
      const sp = new URLSearchParams({ projectId: p.id, buildingId: b.id });
      const res = await fetch(`/api/cloud-models?${sp.toString()}`, {
        cache: "no-store",
        headers: authAccessTokenRef.current
          ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
          : undefined,
      });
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
  }, [activeProject, activeBuilding, updateBuilding]);

  const pullCloudUpdatesRef = useRef(pullCloudUpdatesNow);
  const pullCloudUpdatesForBuildingRef = useRef(pullCloudUpdatesForBuilding);
  const pullCloudModelsRef = useRef(pullCloudModelsNow);
  useEffect(() => {
    pullCloudUpdatesRef.current = pullCloudUpdatesNow;
  }, [pullCloudUpdatesNow]);
  useEffect(() => {
    pullCloudUpdatesForBuildingRef.current = pullCloudUpdatesForBuilding;
  }, [pullCloudUpdatesForBuilding]);
  useEffect(() => {
    pullCloudModelsRef.current = pullCloudModelsNow;
  }, [pullCloudModelsNow]);

  useEffect(() => {
    if (projects.length === 0) return;
    if (supabaseReady && !authAccessToken) return;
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
  }, [projects, supabaseReady, authAccessToken]);

  useEffect(() => {
    if (!activeProject?.id || !activeBuilding?.id || viewLevel !== "workspace") return;
    void pullCloudUpdatesRef.current({ silent: true });
    void pullCloudModelsRef.current();
    const id = setInterval(() => {
      if (typeof document === "undefined" || document.visibilityState === "visible") {
        void pullCloudUpdatesRef.current({ silent: true });
        void pullCloudModelsRef.current();
      }
    }, 15000);
    return () => clearInterval(id);
  }, [activeProject?.id, activeBuilding?.id, viewLevel]);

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
      if (supabaseReady && !tok) return;
      setCloudWorkspaceStatus("saving");
      try {
        const res = await fetch("/api/projects", {
          method: "PATCH",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify({ projectId: projId, ...patch }),
        });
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
    [isReadOnly, supabaseReady, authUser, projectMembers]
  );

  const persistBuildingToCloud = useCallback(
    async (projId: string, bldId: string, patch: BuildingMetadataPatch) => {
      if (
        isReadOnly ||
        (!authUser?.isDemo && !canManageBuildingsOrModels(authUser, projId, projectMembers))
      ) {
        return;
      }
      const tok = authAccessTokenRef.current;
      if (supabaseReady && !tok) return;
      setCloudWorkspaceStatus("saving");
      try {
        const res = await fetch("/api/buildings", {
          method: "PATCH",
          headers: {
            "Content-Type": "application/json",
            ...(tok ? { Authorization: `Bearer ${tok}` } : {}),
          },
          body: JSON.stringify({ projectId: projId, buildingId: bldId, ...patch }),
        });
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
    [isReadOnly, supabaseReady, authUser, projectMembers]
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
    if (supabaseReady && !tok) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await fetch("/api/projects", {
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
      });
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
    if (supabaseReady && !tok) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await fetch(`/api/projects?id=${encodeURIComponent(projId)}`, {
        method: "DELETE",
        headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
      });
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
        setActiveProjectId(remaining[0]?.id ?? "");
        setActiveBuildingId(remaining[0]?.buildings[0]?.id ?? "");
        setViewLevel("hub");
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
    setUserMenuOpen(false);
    setLocalDbMenuOpen(false);
    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) await supabase.auth.signOut();
    }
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
    setActiveProjectId("");
    setActiveBuildingId("");
    setAuthUser(null);
    setViewLevel("hub");
  };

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
        const { data, error } = await supabase
          .from("project_members")
          .insert({
            project_id: input.projectId,
            email: cleanEmail,
            role: input.role,
          })
          .select("id, user_id")
          .single();
        if (error) return error.message;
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

    const tok = authAccessTokenRef.current;
    if (supabaseReady && tok) {
      const res = await fetch("/api/auth/member-profile", {
        method: "PATCH",
        cache: "no-store",
        headers: {
          "Content-Type": "application/json",
          Authorization: `Bearer ${tok}`,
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
        }),
      });
      const data = (await res.json().catch(() => ({}))) as {
        ok?: boolean;
        error?: string;
        status?: "Active" | "Invited";
        targetUserId?: string | null;
        profile?: typeof savedProfile;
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
    }

    setProjectMembers((prev) =>
      prev.map((m) =>
        normalizeEmail(m.email) !== cleanEmail
          ? m
          : {
              ...m,
              displayName: savedProfile.displayName,
              directoryRole: savedProfile.jobRole || undefined,
              company: savedProfile.company || undefined,
              avatarTone: savedProfile.avatarTone,
              defaultLang: savedProfile.defaultLang,
              notifPrefs: savedProfile.notifPrefs,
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
          void sb.auth.refreshSession().catch(() => {});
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
    if (supabaseReady && tok) {
      const res = await fetch("/api/auth/member-status", {
        method: "PATCH",
        cache: "no-store",
        headers: {
          "Content-Type": "application/json",
          Authorization: `Bearer ${tok}`,
        },
        body: JSON.stringify(input),
      });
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

  const handleCreateGuestShareLink = (projId: string, label: string) => {
    const rnd = Math.random().toString(16).slice(2, 10);
    setShareLinks((prev) => [
      {
        id: `sl-${Date.now()}`,
        projectId: projId,
        token: `view-${rnd}`,
        label,
        expiresAtUtc: "2027-01-31T23:59:59Z",
        isActive: true,
      },
      ...prev,
    ]);
  };

  const handleRevokeGuestShareLink = (linkId: string) => {
    setShareLinks((prev) => prev.filter((l) => l.id !== linkId));
  };

  const handleAddBuilding = async (
    projId: string,
    input: { buildingCode: string; buildingName: string; floorCodes: string[]; openImmediately: boolean }
  ) => {
    const tok = authAccessTokenRef.current;
    if (supabaseReady && !tok) return;

    setCloudWorkspaceStatus("saving");
    try {
      const res = await fetch("/api/buildings", {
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
      });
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
    if (supabaseReady && !tok) return;

    setCloudWorkspaceStatus("saving");
    try {
      const sp = new URLSearchParams({ projectId: projId, buildingId: bldId });
      const res = await fetch(`/api/buildings?${sp.toString()}`, {
        method: "DELETE",
        headers: tok ? { Authorization: `Bearer ${tok}` } : undefined,
      });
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
        const proj = nextProjects.find((p) => p.id === projId);
        setActiveBuildingId(proj?.buildings[0]?.id ?? "");
        if (viewLevel === "workspace") {
          setViewLevel("buildings");
        }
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

  const dispatchViewportCommand = useCallback(
    (issueId: string, action: ViewportCommandAction) => {
      setSelectedIssueId(issueId);
      setViewportCommand((prev) => ({
        action,
        issueId,
        seq: (prev?.seq ?? 0) + 1,
      }));
    },
    []
  );

  const handleAttachAfter = (issueId: string, dataUrl?: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = activeBuilding.issues.find((iss) => iss.id === issueId);
    if (
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const newImgId = `after-${Date.now()}`;
    const updatedIssues = activeBuilding.issues.map((iss) => {
      if (iss.id !== issueId) return iss;
      const updatedImages = [
        {
          id: newImgId,
          imageRole: "After" as const,
          displayOrder: 0,
          createdAtUtc: nowUtc,
          dataUrl,
          caption: isTH ? "อัปโหลดภาพ After จาก Web Portal / 3D ✓" : "Attached After snapshot ✓",
        },
        ...iss.images.map((im) => ({ ...im, displayOrder: im.displayOrder + 1 })),
      ];
      return {
        ...iss,
        images: updatedImages,
        updatedAtUtc: nowUtc,
        updatedBy: actorName,
        timeline: [
          {
            id: `tl-${Date.now()}`,
            kind: "Updated" as const,
            category: "MEDIA" as const,
            actor: actorName,
            occurredAtUtc: nowUtc,
            fieldName: "Images",
          },
          ...iss.timeline,
        ],
      };
    });
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: updatedIssues,
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: updatedIssues },
      `${target?.displayId || issueId}: Attached After snapshot (${actorName})`,
      { changedIssueId: issueId, includeExistingImages: true }
    );
  };

  const handleChangeIssueStatus = (issueId: string, nextStatus: IssueStatus) => {
    if (!activeProject || !activeBuilding) return;
    const target = activeBuilding.issues.find((iss) => iss.id === issueId);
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
    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const nextIssues = activeBuilding.issues.map((iss) =>
      iss.id !== issueId
        ? iss
        : {
            ...iss,
            status: nextStatus,
            updatedAtUtc: nowUtc,
            updatedBy: actorName,
            timeline: [
              {
                id: `tl-${Date.now()}`,
                kind: "StatusChanged" as const,
                category: "STATUS" as const,
                actor: actorName,
                occurredAtUtc: nowUtc,
                previousValue: iss.status,
                newValue: nextStatus,
              },
              ...iss.timeline,
            ],
          }
    );
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: nextIssues,
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target.displayId || issueId}: Status ${target.status} -> ${nextStatus} (${actorName})`,
      { changedIssueId: issueId }
    );
  };

  const handleApproveClose = (issueId: string) => {
    handleChangeIssueStatus(issueId, "Closed");
  };

  const handleSetImageRole = (issueId: string, imageId: string, role: ImageRole) => {
    if (!activeProject || !activeBuilding) return;
    const target = activeBuilding.issues.find((iss) => iss.id === issueId);
    if (
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const updatedIssues = activeBuilding.issues.map((iss) => {
      if (iss.id !== issueId) return iss;
      const updatedImages = iss.images.map((im) => {
        if (im.id === imageId) return { ...im, imageRole: role };
        if (role !== "" && im.imageRole === role) return { ...im, imageRole: "" as ImageRole };
        return im;
      });
      return {
        ...iss,
        images: updatedImages,
        updatedAtUtc: nowUtc,
        updatedBy: actorName,
        timeline: [
          {
            id: `tl-${Date.now()}`,
            kind: "Updated" as const,
            category: "MEDIA" as const,
            actor: actorName,
            occurredAtUtc: nowUtc,
            fieldName: "ImageRole",
            newValue: role || "None",
          },
          ...iss.timeline,
        ],
      };
    });
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: updatedIssues,
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: updatedIssues },
      `${target?.displayId || issueId}: Set image role ${role || "None"} (${actorName})`,
      { changedIssueId: issueId, includeExistingImages: true }
    );
  };

  const handleDeleteImage = (issueId: string, imageId: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = activeBuilding.issues.find((iss) => iss.id === issueId);
    if (
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const updatedIssues = activeBuilding.issues.map((iss) => {
      if (iss.id !== issueId) return iss;
      const deletedSet = new Set(iss.deletedImageIds ?? []);
      deletedSet.add(imageId);
      return {
        ...iss,
        images: iss.images.filter((im) => im.id !== imageId),
        deletedImageIds: Array.from(deletedSet),
        updatedAtUtc: nowUtc,
        updatedBy: actorName,
        timeline: [
          {
            id: `tl-${Date.now()}`,
            kind: "Updated" as const,
            category: "MEDIA" as const,
            actor: actorName,
            occurredAtUtc: nowUtc,
            fieldName: "Images",
            previousValue: "1 photo",
            newValue: "Removed",
          },
          ...iss.timeline,
        ],
      };
    });
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: updatedIssues,
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: updatedIssues },
      `${target?.displayId || issueId}: Removed photo (${actorName})`,
      { changedIssueId: issueId }
    );
  };

  const handlePostComment = (issueId: string, body: string) => {
    if (!activeProject || !activeBuilding) return;
    const target = activeBuilding.issues.find((iss) => iss.id === issueId);
    if (
      !canAttachOrReplyOnWeb({
        issue: target,
        isReadOnly: effectiveReadOnly,
        isAdmin: isProjectAdmin,
        userTokens: userIdentityTokens,
      })
    ) {
      return;
    }
    const actorName = authUser?.displayName || "Modeler";
    const nowUtc = new Date().toISOString();
    const nextIssues = activeBuilding.issues.map((iss) =>
      iss.id !== issueId
        ? iss
        : {
            ...iss,
            updatedAtUtc: nowUtc,
            updatedBy: actorName,
            timeline: [
              {
                id: `tl-${Date.now()}`,
                kind: "CommentAdded" as const,
                category: "COMMENT" as const,
                actor: actorName,
                occurredAtUtc: nowUtc,
                commentBody: body,
              },
              ...iss.timeline,
            ],
          }
    );
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: nextIssues,
    }));
    void pushWebUpdatesToCloud(
      activeProject,
      { ...activeBuilding, issues: nextIssues },
      `${target?.displayId || issueId}: Comment by ${actorName}`,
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

  const handleWizardRemoveIfcModels = async () => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const pId = activeProject.id;
    const bId = activeBuilding.id;
    const existingModels = activeBuilding.federatedModels.filter((m) => m.sourceKind !== "demo");

    updateBuilding(pId, bId, (b) => ({
      ...b,
      federatedModels: [],
      ifcGridAxes: [],
      ifcStoreys: [],
      ifcBoundsMeters: undefined,
      ifcMeshCount: 0,
      ifcUnitLabel: undefined,
    }));

    const tok = authAccessTokenRef.current;
    const authHdrs: Record<string, string> = tok ? { Authorization: `Bearer ${tok}` } : {};
    await Promise.all(
      existingModels.map(async (m) => {
        try {
          const sp = m.cloudId
            ? new URLSearchParams({ id: m.cloudId })
            : new URLSearchParams({ projectId: pId, buildingId: bId, fileName: m.name });
          await fetch(`/api/cloud-models?${sp.toString()}`, {
            method: "DELETE",
            headers: authHdrs,
          });
        } catch {
          // ignore individual network failure
        }
      })
    );

    await persistBuildingToCloud(pId, bId, {
      ifcGridAxes: [],
      ifcStoreys: [],
      ifcBoundsMeters: null,
      ifcMeshCount: 0,
      ifcUnitLabel: "",
    });
  };

  const handleWizardApplyBimsyncImport = async (
    parsed: ParsedBimsyncPackage,
    onProgress?: (p: CloudUploadProgress) => void
  ) => {
    if (!activeProject || !activeBuilding || effectiveReadOnly) return;
    const p = activeProject;
    const b = activeBuilding;
    const nextIssues = mergeImportedIssues(b.issues, parsed.issues, parsed.deletedIssueIds);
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
      lastSync: parsed.summary,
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
      lastSync: parsed.summary,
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
    setSelectedIssueId(activeBuilding.issues[0]?.id ?? "");
    setWsTab("view3d");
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

  const handleRemoveModel = async (model: FederatedModelEntry) => {
    const p = activeProject;
    const b = activeBuilding;
    if (!p || !b) return;
    updateBuilding(p.id, b.id, (curBld) => ({
      ...curBld,
      federatedModels: curBld.federatedModels.filter((m) => m.id !== model.id),
    }));

    if (!effectiveReadOnly && effectiveCanManageBuildings && (model.cloudId || model.r2Key)) {
      const authHdrs: Record<string, string> = authAccessTokenRef.current
        ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
        : {};
      try {
        const sp = model.cloudId
          ? new URLSearchParams({ id: model.cloudId })
          : new URLSearchParams({
              projectId: p.id,
              buildingId: b.id,
              fileName: model.name,
            });
        await fetch(`/api/cloud-models?${sp.toString()}`, {
          method: "DELETE",
          headers: authHdrs,
        });
      } catch {
        // local removal already applied
      }
    }

    showActionToast(
      isTH ? `ลบโมเดล ${model.name} แล้ว` : `Removed model ${model.name}`
    );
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
      if (!supabaseReady && !authAccessTokenRef.current) return null;
      const authHdrs: Record<string, string> = authAccessTokenRef.current
        ? { Authorization: `Bearer ${authAccessTokenRef.current}` }
        : {};

      options?.onProgress?.({
        stage: "presign",
        loadedBytes: 0,
        totalBytes: file.size,
        percent: 0,
      });

      const preRes = await fetch("/api/cloud-models", {
        method: "POST",
        headers: { "Content-Type": "application/json", ...authHdrs },
        body: JSON.stringify({
          action: "presign",
          projectId: targetProjId,
          buildingId: targetBldId,
          fileName: meta.fileName,
        }),
      });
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

      const commitRes = await fetch("/api/cloud-models", {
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
      });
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

  const handleCopyShareLink = (projId = activeProject?.id ?? "", bldId?: string) => {
    if (typeof window === "undefined" || !projId) return;
    const url = new URL(window.location.href);
    url.searchParams.set("project", projId);
    if (bldId) {
      url.searchParams.set("building", bldId);
      url.searchParams.set("tab", wsTab);
    } else {
      url.searchParams.delete("building");
    }
    url.searchParams.set("mode", "view");
    void navigator.clipboard?.writeText(url.toString());
  };

  const effectiveLevel = !activeProject
    ? "hub"
    : viewLevel === "workspace" && !activeBuilding
      ? "buildings"
      : viewLevel;

  if (!isReadOnly && supabaseReady && !authChecked) {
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

  if (!isReadOnly && !authUser) {
    return (
      <AuthSignInScreen
        lang={lang}
        supabaseReady={supabaseReady}
        onToggleLang={() => setLang(isTH ? "en" : "th")}
        onLocalSignIn={(session) => {
          setAuthUser(session);
          setViewLevel("hub");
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
            <button
              type="button"
              onClick={() => setLang(isTH ? "en" : "th")}
              className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink"
            >
              {isTH ? "TH / EN" : "EN / TH"}
            </button>
            <button
              type="button"
              onClick={() => void handleSignOut()}
              className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger"
            >
              <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
              <span>{isTH ? "ออกจากระบบ" : "Sign Out"}</span>
            </button>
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
              <button
                type="button"
                onClick={() => void handleSignOut()}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
                <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}</span>
              </button>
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
            <button
              type="button"
              onClick={() => setLang(isTH ? "en" : "th")}
              className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink"
            >
              {isTH ? "TH / EN" : "EN / TH"}
            </button>
            <button
              type="button"
              onClick={() => void handleSignOut()}
              className="h-8 cursor-pointer rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger"
            >
              {isTH ? "ออกจากระบบ" : "Sign Out"}
            </button>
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
              <button
                type="button"
                onClick={() => void navigator.clipboard?.writeText(authUser.email)}
                className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                <Copy className="h-3.5 w-3.5" strokeWidth={2} />
                <span>{isTH ? "คัดลอกอีเมล" : "Copy Email"}</span>
              </button>
              <button
                type="button"
                onClick={() => void handleSignOut()}
                className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                <RefreshCw className="h-3.5 w-3.5" strokeWidth={2} />
                <span>{isTH ? "เปลี่ยนบัญชี (Switch Account)" : "Switch Account"}</span>
              </button>
            </div>
          </div>
        </div>
      </main>
    );
  }

  return (
    <div className="flex min-h-screen flex-col lg:h-screen lg:overflow-hidden print:h-auto print:overflow-visible">
      {/* HEADER BAR — OPTION 1: SINGLE-BAR CLEAN SWITCHER */}
      <header
        ref={headerRef}
        className="relative z-30 flex min-h-[52px] shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-white/90 px-4 py-1.5 backdrop-blur-md print:hidden"
      >
        {/* LEFT: Brand Logo + Unified Project/Building Switcher + Floor Selector */}
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => {
              closeAllHeaderPopovers();
              setViewLevel("hub");
            }}
            title={isTH ? "กลับหน้า Project Hub" : "Go to Project Hub"}
            className="flex h-8 w-8 shrink-0 cursor-pointer items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white shadow-sm transition-colors hover:bg-bim-brandDark"
          >
            B
          </button>

          {effectiveLevel === "hub" && (
            <span className="rounded-md bg-bim-brandSoft px-2.5 py-1 text-xs font-bold text-bim-brandDark">
              🏢 {isTH ? `โครงการทั้งหมด (${accessibleProjects.length})` : `Projects (${accessibleProjects.length})`}
            </span>
          )}

          {effectiveLevel === "buildings" && activeProject && (
            <nav className="flex flex-wrap items-center gap-1 text-xs">
              <button
                type="button"
                onClick={() => setViewLevel("hub")}
                className="rounded-md px-2 py-1 font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
              >
                🏢 {isTH ? `โครงการทั้งหมด (${accessibleProjects.length})` : `Projects (${accessibleProjects.length})`}
              </button>
              <span className="text-bim-ink3">›</span>
              <span className="rounded-md bg-bim-surfaceAlt px-2.5 py-1 font-bold text-bim-ink">
                🏗 {activeProject.projectCode} · {activeProject.projectName}
              </span>
            </nav>
          )}

          {effectiveLevel === "workspace" && activeProject && activeBuilding && (
            <>
              <div className="relative">
                <button
                  type="button"
                  onClick={() => toggleHeaderPopover("switcher")}
                  title={isTH ? "สลับอาคาร หรือกลับหน้าโครงการทั้งหมด" : "Switch building or open Project Hub"}
                  className="flex h-9 max-w-[290px] cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt"
                >
                  <span className="shrink-0 font-bold text-bim-brandDark">{activeProject.projectCode}</span>
                  <span className="shrink-0 text-bim-ink3">/</span>
                  <span className="truncate font-bold text-bim-ink">
                    {activeBuilding.buildingCode} · {activeBuilding.buildingName}
                  </span>
                  <span className="shrink-0 text-[10px] text-bim-ink3">▾</span>
                </button>

                {switcherMenuOpen && (
                  <div className="absolute left-0 top-9 z-40 w-72 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                    <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                      <span className="text-[10.5px] font-bold uppercase tracking-wide text-bim-ink3">
                        {isTH ? `สลับอาคารใน ${activeProject.projectCode}` : `Switch Building (${activeProject.projectCode})`}
                      </span>
                      <span className="rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-brandDark">
                        {activeProject.buildings.length}
                      </span>
                    </div>
                    <div className="max-h-56 divide-y divide-bim-line/60 overflow-y-auto p-1">
                      {activeProject.buildings.map((bld) => {
                        const isCur = bld.id === activeBuilding.id;
                        return (
                          <button
                            key={bld.id}
                            type="button"
                            onClick={() => {
                              setSwitcherMenuOpen(false);
                              switchToBuilding(activeProject.id, bld.id, wsTab);
                            }}
                            className={`flex w-full items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-left text-xs ${
                              isCur
                                ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                                : "text-bim-ink hover:bg-bim-surfaceAlt"
                            }`}
                          >
                            <span className="truncate">
                              🏛 <b>{bld.buildingCode}</b> · {bld.buildingName}
                            </span>
                            <span className="shrink-0 text-[10px] text-bim-ink3">
                              {isCur ? "✓" : `${bld.issues.length}`}
                            </span>
                          </button>
                        );
                      })}
                    </div>
                    <div className="border-t border-bim-line bg-bim-surfaceAlt p-1">
                      <button
                        type="button"
                        onClick={() => {
                          setSwitcherMenuOpen(false);
                          setViewLevel("buildings");
                        }}
                        className="flex w-full items-center justify-between rounded-md px-2.5 py-1.5 text-left text-xs font-semibold text-bim-ink hover:bg-bim-surface"
                      >
                        <span>🏗 {isTH ? "ดูหน้าเลือกอาคารทั้งหมด..." : "All Buildings..."}</span>
                        <span className="text-bim-ink3">↗</span>
                      </button>
                      <button
                        type="button"
                        onClick={() => {
                          setSwitcherMenuOpen(false);
                          setViewLevel("hub");
                        }}
                        className="flex w-full items-center justify-between rounded-md px-2.5 py-1.5 text-left text-xs font-semibold text-bim-brandDark hover:bg-bim-surface"
                      >
                        <span>
                          🏢{" "}
                          {isTH
                            ? `กลับหน้า Project Hub (${accessibleProjects.length})`
                            : `Back to Project Hub (${accessibleProjects.length})`}
                        </span>
                        <span className="text-bim-ink3">↗</span>
                      </button>
                    </div>
                  </div>
                )}
              </div>
            </>
          )}
        </div>

        {/* CENTER: Segmented Workspace Module Tabs (Level 3 only) */}
        {effectiveLevel === "workspace" && activeBuilding && (
          <nav className="flex items-center gap-1.5">
            <div className="inline-flex items-center gap-0.5 rounded-lg border border-bim-line bg-bim-surfaceAlt p-0.5">
              {activeBuildingGates && !activeBuildingGates.isWorkspaceUnlocked && (
                <button
                  type="button"
                  onClick={() => {
                    setSyncError("");
                    setWsTab("setup");
                  }}
                  className={`flex h-8 cursor-pointer items-center gap-1.5 rounded-md px-2.5 text-xs font-semibold transition-colors ${
                    wsTab === "setup"
                      ? "border border-[#B7D4F5] bg-bim-surface font-bold text-bim-brandDark shadow-sm"
                      : "text-bim-warn hover:bg-bim-surface/70"
                  }`}
                >
                  <Compass className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                  <span>{isTH ? "ตั้งค่า" : "Setup"}</span>
                  <span className="rounded-full bg-bim-warnSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-warn">
                    {activeBuildingGates.maxUnlockedStep}/4
                  </span>
                </button>
              )}

              {(
                [
                  ["view3d", isTH ? "3D & ประเด็น" : "3D & Issues", Box, true],
                  ["report", isTH ? "รายงาน" : "Report", FileText, true],
                  ["sync", isTH ? "ซิงก์" : "Sync", RefreshCw, isProjectAdmin || wsTab === "sync"],
                ] as const
              )
                .filter(([, , , show]) => show)
                .map(([key, label, TabIcon]) => {
                  const lockedByWizard = Boolean(activeBuildingGates && !activeBuildingGates.isWorkspaceUnlocked);
                  const active = wsTab === key;
                  return (
                    <button
                      key={key}
                      type="button"
                      onClick={() => {
                        if (lockedByWizard) {
                          setWsTab("setup");
                          setSyncError(
                            isTH
                              ? `🔒 กรุณาทำ Setup Wizard (Step ${activeBuildingGates?.maxUnlockedStep ?? 1}/4) ให้ครบก่อนเปิดหน้า 3D เพื่อป้องกัน Error`
                              : `🔒 Complete the Guided Setup Wizard (Step ${activeBuildingGates?.maxUnlockedStep ?? 1}/4) before opening 3D tabs.`
                          );
                          return;
                        }
                        setSyncError("");
                        setWsTab(key);
                      }}
                      title={
                        lockedByWizard
                          ? isTH
                            ? "ล็อก: ต้องตั้งค่าใน Setup Wizard ให้เสร็จก่อน"
                            : "Locked until Setup Wizard finishes"
                          : undefined
                      }
                      className={`flex h-8 items-center gap-1.5 rounded-md px-2.5 text-xs transition-colors ${
                        active
                          ? "cursor-pointer border border-[#B7D4F5] bg-bim-surface font-bold text-bim-brandDark shadow-sm"
                          : lockedByWizard
                            ? "cursor-not-allowed text-bim-ink3 opacity-60"
                            : "cursor-pointer font-semibold text-bim-ink2 hover:bg-bim-surface/70 hover:text-bim-ink"
                      }`}
                    >
                      {lockedByWizard ? (
                        <Lock className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                      ) : (
                        <TabIcon className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                      )}
                      <span>{label}</span>
                      {key === "sync" && !lockedByWizard && (
                        <span
                          className={`h-1.5 w-1.5 rounded-full ${
                            cloudSyncBusy ? "bg-bim-brand" : "bg-bim-success"
                          }`}
                        />
                      )}
                    </button>
                  );
                })}
            </div>

            {isProjectAdmin && activeBuildingGates?.isWorkspaceUnlocked && (
              <button
                type="button"
                onClick={() => {
                  setSyncError("");
                  setWsTab("setup");
                }}
                title={isTH ? "Setup Wizard (ตั้งค่าอาคาร / อัปโหลด IFC)" : "Setup Wizard (Building & IFC Config)"}
                className={`flex h-8 w-8 cursor-pointer items-center justify-center rounded-md border text-xs transition-colors ${
                  wsTab === "setup"
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-ink"
                }`}
              >
                <Settings className="h-4 w-4" strokeWidth={1.9} />
              </button>
            )}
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
                      .catch(() => {});
                  }
                  toggleHeaderPopover("localdb");
                }}
                className={`flex h-8 cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-bold transition-colors ${
                  cloudWorkspaceStatus === "error"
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
                  className={`h-2 w-2 rounded-full ${
                    cloudWorkspaceStatus === "error"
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
                          className={`rounded-full border px-2 py-0.5 text-[9.5px] font-bold ${
                            notifTab === tabKey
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
                              setSelectedIssueId(n.issueId);
                              if (activeBuilding) {
                                setViewLevel("workspace");
                                setWsTab("view3d");
                              }
                              setNotifMenuOpen(false);
                            }}
                            className={`flex w-full flex-col gap-0.5 px-3 py-2 text-left text-[11px] hover:bg-bim-surfaceAlt ${
                              n.unread ? "bg-bim-brandSoft/35" : ""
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
                  className={`rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${
                    authUser.isSuperAdmin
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
                  {effectiveLevel === "workspace" && isProjectAdmin && activeBuilding && (
                    <button
                      type="button"
                      onClick={() => {
                        setUserMenuOpen(false);
                        setSyncError("");
                        setWsTab("setup");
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

      {/* MAIN BODY BY NAVIGATION LEVEL */}
      <div className="flex flex-1 flex-col overflow-y-auto p-3 lg:overflow-hidden print:overflow-visible print:p-0">
        {syncError && (
          <div className="mb-2 flex shrink-0 items-center justify-between gap-2 rounded-md border border-bim-danger/40 bg-bim-dangerSoft px-3 py-2 text-xs font-medium text-bim-danger">
            <span>⚠️ {syncError}</span>
            <button
              type="button"
              onClick={() => setSyncError("")}
              className="shrink-0 rounded px-1.5 py-0.5 font-bold hover:bg-bim-surface/60"
            >
              ✕
            </button>
          </div>
        )}
        <div className="flex min-h-0 flex-1 flex-col print:overflow-visible">
        {effectiveLevel === "hub" && (
          <ProjectHubPanel
            lang={lang}
            isReadOnly={isReadOnly}
            canCreateProject={effectiveCanCreateProject}
            userRoleByProject={userRoleByProject}
            projects={accessibleProjects}
            activeProjectId={activeProject?.id ?? ""}
            onSelectProject={(projId) => {
              setActiveProjectId(projId);
              const proj = accessibleProjects.find((p) => p.id === projId);
              setActiveBuildingId(proj?.buildings[0]?.id ?? "");
              setViewLevel("buildings");
            }}
            onCreateProject={handleCreateProject}
            onUpdateProject={(projId, patch) => {
              updateProject(projId, (p) => ({ ...p, ...patch }));
              void persistProjectToCloud(projId, patch);
            }}
            onDeleteProject={handleDeleteProject}
            onOpenMembers={(projId) => {
              setMembersModalProjectId(projId);
              setMembersModalOpen(true);
            }}
          />
        )}

        {effectiveLevel === "buildings" && activeProject && (
          <BuildingSelectorPanel
            lang={lang}
            isReadOnly={isReadOnly || !effectiveCanManageBuildings}
            project={activeProject}
            activeBuildingId={activeBuildingId}
            onBackToHub={() => setViewLevel("hub")}
            onOpenWorkspace={(bldId, nextTab) => switchToBuilding(activeProject.id, bldId, nextTab)}
            onAddBuilding={handleAddBuilding}
            onUpdateBuilding={(projId, bldId, patch) => {
              updateBuilding(projId, bldId, (b) => ({ ...b, ...patch }));
              void persistBuildingToCloud(projId, bldId, patch);
            }}
            onDeleteBuilding={handleDeleteBuilding}
            onCopyShareLink={(projId, bldId) => handleCopyShareLink(projId, bldId)}
          />
        )}

        {effectiveLevel === "workspace" && activeProject && activeBuilding && wsTab === "setup" && (
          <GuidedSetupWizard
            lang={lang}
            isReadOnly={effectiveReadOnly}
            project={activeProject}
            building={activeBuilding}
            onUpdateStep1={handleWizardUpdateStep1}
            onApplyIfcPreflight={handleWizardApplyIfcPreflight}
            onRemoveIfcModels={handleWizardRemoveIfcModels}
            onApplyBimsyncImport={handleWizardApplyBimsyncImport}
            onSetBimsyncSkipped={handleWizardSetBimsyncSkipped}
            onLaunchWorkspace={handleWizardLaunchWorkspace}
          />
        )}

        {effectiveLevel === "workspace" && activeProject && activeBuilding && wsTab === "view3d" && (
          <div className="grid grid-cols-1 gap-3 lg:h-full lg:grid-cols-[270px_minmax(0,1fr)_410px]">
            {/* LEFT: ISSUE LIST PANEL */}
            <aside className="flex max-h-[420px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full lg:max-h-none">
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
                      <button
                        type="button"
                        onClick={handleResetIssueFilters}
                        className="inline-flex cursor-pointer items-center gap-1 text-[10.5px] font-bold text-bim-brand hover:underline"
                      >
                        <RotateCcw className="h-3 w-3" strokeWidth={2} />
                        <span>{isTH ? "ล้างตัวกรอง" : "Reset"}</span>
                      </button>
                    )}
                    <span className="max-w-[110px] truncate rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-brandDark">
                      {activeBuilding.buildingCode}
                    </span>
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
                        ["all", isTH ? "ทั้งหมด" : "All", quickViewCounts.all],
                        ["my_issues", isTH ? "🎯 งานของฉัน" : "🎯 My Issues", quickViewCounts.myIssues],
                        ["watching", isTH ? "👁 ติดตาม" : "👁 Watching", quickViewCounts.watching],
                        ["overdue", isTH ? "⚠️ เลยกำหนด" : "⚠️ Overdue", quickViewCounts.overdue],
                      ] as const
                    ).map(([key, label, cnt]) => {
                      const active = quickView === key;
                      return (
                        <button
                          key={key}
                          type="button"
                          onClick={() => setQuickView(key)}
                          className={`flex min-h-[30px] cursor-pointer items-center justify-between rounded-md border px-2 py-1 text-[11px] font-bold transition-colors ${
                            active
                              ? key === "overdue"
                                ? "border-bim-danger bg-bim-danger text-white"
                                : "border-bim-brand bg-bim-brand text-white"
                              : "border-bim-line bg-bim-surface text-bim-ink2 hover:border-bim-lineStrong hover:bg-bim-surfaceAlt"
                          }`}
                        >
                          <span className="truncate">{label}</span>
                          <span
                            className={`ml-1 shrink-0 rounded px-1 font-mono text-[9.5px] font-bold ${
                              active ? "bg-white/20 text-white" : "bg-bim-neutralSoft text-bim-ink2"
                            }`}
                          >
                            {cnt}
                          </span>
                        </button>
                      );
                    })}
                  </div>
                </div>

                {/* Group 2: Status (Compact 1-Row Segmented + Secondary Popover) */}
                <CompactStatusFilter
                  lang={lang}
                  value={statusFilter}
                  counts={statusCounts}
                  onChange={setStatusFilter}
                />

                {/* Group 3: Filter & Sort */}
                <div className="mt-2 border-t border-bim-line pt-1.5">
                  <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                    {isTH ? "ตัวกรอง & เรียงลำดับ" : "Filter & Sort"}
                  </div>
                  <div className="grid grid-cols-2 gap-1.5">
                    <OutlinedSelect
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
                    <OutlinedSelect
                      label={isTH ? "เรียงตาม (Sort)" : "Sort"}
                      ariaLabel="Sort Issues"
                      value={sortMode}
                      onChange={(v) => setSortMode(v as IssueSortMode)}
                      options={[
                        { value: "issueNo", label: "Issue No." },
                        { value: "updated", label: isTH ? "อัปเดตล่าสุด" : "Updated" },
                        { value: "due", label: isTH ? "Due ใกล้สุด" : "Due Date" },
                        { value: "priority", label: isTH ? "Priority สูง" : "Priority" },
                      ]}
                    />
                    <OutlinedSelect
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
                      <button
                        key={iss.id}
                        type="button"
                        onClick={() => setSelectedIssueId(iss.id)}
                        onContextMenu={(e) => {
                          e.preventDefault();
                          setSelectedIssueId(iss.id);
                          setCardContextMenu({
                            issueId: iss.id,
                            x: e.clientX,
                            y: e.clientY,
                          });
                        }}
                        className={`flex w-full cursor-pointer flex-col gap-1 px-2.5 py-2 text-left transition-colors ${
                          isSel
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
                                🎯
                              </span>
                            )}
                            {pRole === "Watcher" && (
                              <span className="rounded bg-bim-infoSoft px-1 text-[8.5px] font-bold text-bim-info">
                                👁
                              </span>
                            )}
                            {overdue && (
                              <span className="rounded bg-bim-dangerSoft px-1 text-[8.5px] font-bold text-bim-danger">
                                ⏰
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
                            {iss.images.length > 0 ? `📷 ${iss.images.length}` : ""}
                            {iss.level ? ` · ${iss.level}` : ""}
                          </span>
                        </div>
                      </button>
                    );
                  })
                )}
              </div>
            </aside>

            {/* CENTER PANEL: 3D TRACK A */}
            <TrackAViewport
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
              onSelectIssue={(issId) => setSelectedIssueId(issId)}
              onCaptureAfter={(dataUrl) => {
                if (selectedIssue) handleAttachAfter(selectedIssue.id, dataUrl);
              }}
            />

            {/* RIGHT DRAWER: ISSUE DETAIL ONLY */}
            <aside className="flex flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full">
              <div className="flex shrink-0 items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2.5">
                <span className="text-xs font-bold text-bim-brandDark">
                  📌 {isTH ? "รายละเอียด Issue" : "Issue Detail"} ({selectedIssue?.displayId || "—"})
                </span>
                {selectedIssue && (
                  <span
                    className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${getStatusBadgeClass(selectedIssue.status)}`}
                  >
                    {selectedIssue.status}
                  </span>
                )}
              </div>

              <div className="flex-1 space-y-3 overflow-y-auto p-3">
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
                              📐 {selectedIssue.level}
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
                              {isIssueOverdue(selectedIssue) ? " ⏰" : ""}
                            </span>
                          )}
                        </div>
                      </div>

                      {(() => {
                        const pRole = resolveIssueParticipantRole(selectedIssue, userIdentityTokens);
                        const canChangeStatus = canChangeIssueStatusOnWeb({
                          issue: selectedIssue,
                          isReadOnly: effectiveReadOnly,
                          isAdmin: isProjectAdmin,
                          userTokens: userIdentityTokens,
                        });
                        const canAttachReply = canAttachOrReplyOnWeb({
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
                                  className={`rounded-full px-1.5 py-0.5 text-[9px] font-bold ${
                                    pRole === "Assignee"
                                      ? "bg-bim-brandSoft text-bim-brandDark"
                                      : isProjectAdmin
                                        ? "bg-bim-goldSoft text-bim-gold"
                                        : pRole === "Watcher"
                                          ? "bg-bim-infoSoft text-bim-info"
                                          : "bg-bim-neutralSoft text-bim-ink3"
                                  }`}
                                >
                                  {pRole === "Assignee"
                                    ? isTH
                                      ? "🎯 ผู้รับผิดชอบ (Assignee)"
                                      : "🎯 Assignee"
                                    : isProjectAdmin
                                      ? "👑 Admin / Coord"
                                      : pRole === "Watcher"
                                        ? isTH
                                          ? "👁 ผู้ติดตาม (ดู/ตอบกลับ)"
                                          : "👁 Watcher"
                                        : isTH
                                          ? "🔒 อ่านอย่างเดียว"
                                          : "🔒 View Only"}
                                </span>
                              </div>
                              <div className="grid grid-cols-5 gap-1">
                                {ALL_ISSUE_STATUSES.map((st) => {
                                  const isCur = selectedIssue.status === st;
                                  const stTheme = ISSUE_STATUS_THEME[st];
                                  return (
                                    <button
                                      key={st}
                                      type="button"
                                      disabled={!canChangeStatus}
                                      onClick={() => handleChangeIssueStatus(selectedIssue.id, st)}
                                      className={`h-9 rounded-md border px-1 text-[10.5px] font-bold transition-colors ${
                                        isCur
                                          ? stTheme.actionActiveClass
                                          : canChangeStatus
                                            ? `cursor-pointer border-bim-lineStrong bg-bim-surface text-bim-ink2 ${stTheme.actionHoverClass}`
                                            : "cursor-not-allowed border-bim-line bg-bim-surfaceAlt text-bim-ink3 opacity-55"
                                      }`}
                                    >
                                      {st}
                                    </button>
                                  );
                                })}
                              </div>
                              {!canChangeStatus && (
                                <div className="mt-1 text-[9.5px] text-bim-ink3">
                                  {effectiveReadOnly
                                    ? isTH
                                      ? "🔒 ลิงก์/สิทธิ์นี้อยู่ในโหมดอ่านอย่างเดียว"
                                      : "🔒 Read-only view — status locked"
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
                                canComment={canAttachReply}
                                teamMembers={teamMembers}
                                onPostComment={(txt) => canAttachReply && handlePostComment(selectedIssue.id, txt)}
                              />
                            </div>
                          </>
                        );
                      })()}
                    </div>
                  </>
                ) : (
                  <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-6 text-center text-xs text-bim-ink2">
                    <div className="mb-1 text-lg">📌</div>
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
            </aside>
          </div>
        )}

        {effectiveLevel === "workspace" && activeProject && activeBuilding && wsTab === "report" && (
          <div className="flex h-full min-h-0 flex-1 flex-col gap-2 print:h-auto">
            {floorId !== "__all__" && (
              <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-brand/25 bg-bim-brandSoft px-3 py-2 text-xs text-bim-brandDark print:hidden">
                <div className="flex items-center gap-2 font-semibold">
                  <Layers className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                  <span>
                    {isTH
                      ? `รายงานกำลังกรองเฉพาะชั้น: ${activeFloorFilterLabel}`
                      : `Report filtered by level: ${activeFloorFilterLabel}`}
                  </span>
                </div>
                <button
                  type="button"
                  onClick={() => setFloorId("__all__")}
                  className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-brand/30 bg-white px-2.5 text-[11px] font-bold text-bim-brandDark hover:bg-bim-surfaceAlt"
                >
                  <X className="h-3 w-3" strokeWidth={2.2} />
                  <span>{isTH ? "แสดงทุกชั้น" : "Show All Levels"}</span>
                </button>
              </div>
            )}
            <div className="flex min-h-0 flex-1 flex-col print:overflow-visible">
              <ClearanceReportPanel
                lang={lang}
                projectCode={`${activeProject.projectCode} / ${activeBuilding.buildingCode}`}
                projectName={`${activeProject.projectName} — ${activeBuilding.buildingName}`}
                issues={visibleIssues}
                onInspectIssue={(issId) => {
                  setSelectedIssueId(issId);
                  setWsTab("view3d");
                }}
              />
            </div>
          </div>
        )}

        {effectiveLevel === "workspace" && activeProject && activeBuilding && wsTab === "sync" && (
          <div className="h-full min-h-0 flex-1 overflow-y-auto pr-0.5">
            <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
            <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? "Two-Way Sync (.bimsync)" : "Two-Way Sync (.bimsync)"}
              </h2>
              <p className="mt-1 text-xs text-bim-ink2">
                {isTH
                  ? `อาคารปัจจุบัน: ${activeProject.projectCode} › ${activeBuilding.buildingCode} (${activeBuilding.buildingName}) — ซิงก์เข้าสู่อาคารนี้โดยเฉพาะ`
                  : `Active Building: ${activeProject.projectCode} › ${activeBuilding.buildingCode} — Syncs strictly into this building.`}
              </p>

              <div className="mt-3 flex flex-wrap items-center gap-2">
                <label className="inline-flex cursor-pointer items-center gap-2 rounded-md bg-bim-brand px-3.5 py-2 text-xs font-semibold text-white hover:bg-bim-brandDark">
                  📦 {isTH ? `นำเข้า .bimsync เข้า ${activeBuilding.buildingCode}` : `Import .bimsync into ${activeBuilding.buildingCode}`}
                  <input
                    type="file"
                    accept=".bimsync,.zip"
                    className="hidden"
                    onChange={(e) =>
                      handleImportBimsync(e, { projectId: activeProject.id, buildingId: activeBuilding.id })
                    }
                  />
                </label>
                <button
                  type="button"
                  onClick={() => handleExportBimsync()}
                  className="rounded-md border border-bim-brand bg-bim-brandSoft px-3.5 py-2 text-xs font-semibold text-bim-brandDark hover:bg-bim-brand hover:text-white"
                >
                  📤 {isTH ? "ส่งออก .bimsync" : "Export .bimsync"}
                </button>
              </div>

              {syncError && (
                <div className="mt-3 rounded border border-bim-danger/30 bg-bim-dangerSoft p-2.5 text-xs text-bim-danger">
                  {syncError}
                </div>
              )}

              {lastSync && (
                <div className="mt-3 rounded-md border border-bim-line bg-bim-surfaceAlt p-3 text-xs">
                  <div className="font-bold text-bim-success">✓ Imported Package: {lastSync.sourceModelName}</div>
                  <div className="mt-1 text-bim-ink2">
                    Host: {lastSync.sourceHostApp} · Coord: {lastSync.coordinateMode} · Issues:{" "}
                    <b>{lastSync.issueCount}</b> · Before: <b>{lastSync.beforeCount}</b> · After:{" "}
                    <b>{lastSync.afterCount}</b> · Team: <b>{lastSync.teamMemberCount}</b>
                  </div>
                </div>
              )}
            </div>

            <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? `ทำเนียบทีม (${activeProject.projectCode})` : `Team Directory (${activeProject.projectCode})`}
              </h2>
              <div className="mt-2.5 space-y-1.5">
                {teamMembers.map((m) => (
                  <div
                    key={m.displayName}
                    className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2 text-xs"
                  >
                    <div>
                      <span className="font-bold text-bim-ink">{m.displayName}</span>{" "}
                      <span className="text-bim-ink2">· {m.role}</span>
                    </div>
                    <div className="flex items-center gap-1.5">
                      {m.disciplineCode && (
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          [{m.disciplineCode}]
                        </span>
                      )}
                      {m.isAdmin && (
                        <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                          Admin
                        </span>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            </div>

            <CloudSyncPanel
              lang={lang}
              projectId={activeProject.id}
              projectCode={activeProject.projectCode}
              buildingId={activeBuilding.id}
              buildingCode={activeBuilding.buildingCode}
              currentActor={authUser?.displayName || "Coordinator"}
              accessToken={authAccessToken}
              canManageTokens={!effectiveReadOnly && isProjectAdmin}
              canPushToCloud={!effectiveReadOnly}
              supabaseReady={supabaseReady}
              lastCloudPullUtc={lastCloudPullUtc}
              lastCloudPushUtc={lastCloudPushUtc}
              cloudSyncBusy={cloudSyncBusy}
              onPullNow={() => pullCloudUpdatesNow({ silent: false })}
              onPushWebNow={() => pushWebUpdatesToCloud()}
            />
            </div>
          </div>
        )}
        </div>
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
                    <button
                      type="button"
                      onClick={() => setQuickGallery(null)}
                      className="cursor-pointer rounded-lg p-1 text-bim-ink2 transition-colors hover:bg-bim-line/60 hover:text-bim-ink"
                      aria-label={isTH ? "ปิด" : "Close"}
                    >
                      <X className="h-4 w-4" strokeWidth={2} />
                    </button>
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
              setActiveProjectId(projId);
              setActiveBuildingId(target?.buildings[0]?.id ?? "");
              setViewLevel("buildings");
            }
          }}
          onSignOut={() => void handleSignOut()}
        />
      )}
    </div>
  );
}
