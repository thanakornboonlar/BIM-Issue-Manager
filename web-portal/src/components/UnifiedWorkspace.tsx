"use client";

import dynamic from "next/dynamic";
import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { DEMO_FLOORS, DEMO_ISSUES, DEMO_PROJECT, DEMO_ROOMS, DEMO_TEAM } from "@/lib/demo-data";
import { DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import { exportBimsyncArchive } from "@/lib/bimsync-exporter";
import { parseBimsyncArchive } from "@/lib/bimsync-parser";
import { clearAllCachedFrags, listCachedFrags } from "@/lib/frag-cache";
import { parseGasRoomPlannerJson } from "@/lib/gas-import";
import { DEFAULT_DEMO_GRID_AXES, DEFAULT_DEMO_STOREYS } from "@/lib/ifc-grid-plan";
import {
  buildWorkspaceSnapshot,
  clearWorkspaceSnapshot,
  computeSnapshotStats,
  loadWorkspaceSnapshot,
  saveWorkspaceSnapshot,
  type LocalDbStats,
} from "@/lib/local-db";
import { buildRoomsCsv, sortRoomsByZone, sortRoomsTopToBottom } from "@/lib/room-csv-export";
import RoomCore, { type RoomCheckItem, type RoomPoint } from "@/lib/room-core";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";
import type {
  BimIssueModel,
  BuildingWorkspace,
  FederatedModelEntry,
  FloorScaleData,
  GeneratedFloorPlanPayload,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  IssueStatus,
  ProjectWorkspace,
  RoomModel,
} from "@/lib/types";
import { ActivityTimeline } from "./ActivityTimeline";
import { AuthSignInScreen } from "./AuthSignInScreen";
import { BeforeAfterWipe } from "./BeforeAfterWipe";
import { BuildingSelectorPanel } from "./BuildingSelectorPanel";
import { ClearanceReportPanel } from "./ClearanceReportPanel";
import { ModelingSchedulePanel } from "./ModelingSchedulePanel";
import { ProjectHubPanel } from "./ProjectHubPanel";
import { ProjectMembersModal } from "./ProjectMembersModal";
import { RoomPlannerCanvas } from "./RoomPlannerCanvas";
import { createBrowserSupabase } from "@/lib/supabase";
import {
  BUILTIN_SUPER_ADMIN_EMAILS,
  canCreateProject,
  canDeleteProject,
  canEditProjectContent,
  canManageBuildingsOrModels,
  canManageProjectMembers,
  canRemoveOrDemoteMember,
  canRemoveSuperAdmin,
  createInitialProjectMembers,
  filterAccessibleProjects,
  getInitials,
  inferEmailProviderHint,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  resolveUserProjectRole,
  type AuthUserSession,
  type GuestShareLinkRecord,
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

const STATUS_BADGE: Record<string, string> = {
  Open: "bg-bim-dangerSoft text-bim-danger",
  Hold: "bg-bim-dangerSoft text-bim-danger",
  InProgress: "bg-bim-infoSoft text-bim-info",
  Pending: "bg-bim-warnSoft text-bim-warn",
  InReview: "bg-bim-goldSoft text-bim-gold",
  "In Review": "bg-bim-goldSoft text-bim-gold",
  Closed: "bg-bim-successSoft text-bim-success",
  Cleared: "bg-bim-successSoft text-bim-success",
};

const DEFAULT_FEDERATED: FederatedModelEntry[] = [
  {
    id: "demo-federated",
    name: "TowerB_Demo.frag",
    discipline: "FEDERATED",
    versionTag: "V1",
    fileHash: "demo",
    sizeBytes: 4200000,
    visible: true,
    elementCount: 7,
    sourceKind: "demo",
  },
];

function createInitialProjects(): ProjectWorkspace[] {
  return [
    {
      id: DEMO_PROJECT.id,
      projectCode: DEMO_PROJECT.projectCode,
      projectName: DEMO_PROJECT.projectName,
      client: DEMO_PROJECT.client,
      status: "Active",
      teamMembers: DEMO_TEAM,
      createdAtUtc: "2026-12-01T00:00:00Z",
      updatedAtUtc: "2026-12-02T00:00:00Z",
      buildings: [
        {
          id: "bld-main",
          buildingCode: "BLD-A",
          buildingName: "Main Clinical Tower",
          floors: DEMO_FLOORS,
          rooms: DEMO_ROOMS,
          issues: DEMO_ISSUES,
          federatedModels: DEFAULT_FEDERATED,
          originOffset: DEFAULT_ORIGIN_OFFSET,
          uploadedPlanUrl: null,
          lastSync: null,
          isImportedCoordinateMode: false,
        },
      ],
    },
  ];
}

export function UnifiedWorkspace({ supabaseReady }: UnifiedWorkspaceProps) {
  const [lang, setLang] = useState<"th" | "en">("th");
  const [isReadOnly, setIsReadOnly] = useState(false);

  // Auth + Option A RBAC state (Global Super Admin + Project TeamAdmin / Assignee / Watcher)
  const [authUser, setAuthUser] = useState<AuthUserSession | null>(null);
  const [authChecked, setAuthChecked] = useState<boolean>(!supabaseReady);
  const [projectMembers, setProjectMembers] = useState<ProjectMemberRecord[]>(() =>
    createInitialProjectMembers(DEMO_PROJECT.id)
  );
  const [superAdminEmails, setSuperAdminEmails] = useState<string[]>([...BUILTIN_SUPER_ADMIN_EMAILS]);
  const [shareLinks, setShareLinks] = useState<GuestShareLinkRecord[]>([
    {
      id: "sl-demo-1",
      projectId: DEMO_PROJECT.id,
      token: "hb02-view-demo",
      label: "Weekly Coordination Review (Read-Only)",
      expiresAtUtc: "2026-12-31T23:59:59Z",
      isActive: true,
    },
  ]);
  const [membersModalOpen, setMembersModalOpen] = useState(false);
  const [membersModalProjectId, setMembersModalProjectId] = useState<string>(DEMO_PROJECT.id);
  const [userMenuOpen, setUserMenuOpen] = useState(false);

  // 3-Level Navigation: 'hub' (Projects) -> 'buildings' (Building Selector) -> 'workspace' (Active Building)
  const [viewLevel, setViewLevel] = useState<"hub" | "buildings" | "workspace">("hub");
  const [wsTab, setWsTab] = useState<"plan2d" | "view3d" | "schedule" | "report" | "sync">("plan2d");
  const [drawerMode, setDrawerMode] = useState<"issue" | "room">("issue");

  const [projects, setProjects] = useState<ProjectWorkspace[]>(createInitialProjects);
  const [activeProjectId, setActiveProjectId] = useState<string>(DEMO_PROJECT.id);
  const [activeBuildingId, setActiveBuildingId] = useState<string>("bld-main");

  const [floorId, setFloorId] = useState<string>(DEMO_FLOORS[0].id);
  const [selectedRoomId, setSelectedRoomId] = useState<string>(DEMO_ROOMS[0].id);
  const [selectedIssueId, setSelectedIssueId] = useState<string>(DEMO_ISSUES[0].id);

  const [onlyOpenPins, setOnlyOpenPins] = useState(false);
  const [searchQuery, setSearchQuery] = useState("");
  const [statusFilter, setStatusFilter] = useState<"ALL" | IssueStatus>("ALL");
  const [planOpacity, setPlanOpacity] = useState(0.85);
  const [activeRoomCutId, setActiveRoomCutId] = useState<string | null>(null);
  const [newCheckText, setNewCheckText] = useState("");
  const [syncError, setSyncError] = useState("");
  const [multiPartTargetRoomId, setMultiPartTargetRoomId] = useState<string | null>(null);
  const [manualAreaInput, setManualAreaInput] = useState("");
  const [historyVersion, setHistoryVersion] = useState(0);
  const floorHistoryRef = useRef<
    Record<string, { undo: Array<{ rooms: RoomModel[]; floors: BuildingWorkspace["floors"] }>; redo: Array<{ rooms: RoomModel[]; floors: BuildingWorkspace["floors"] }> }>
  >({});
  const [localDbHydrated, setLocalDbHydrated] = useState(false);
  const [localDbStatus, setLocalDbStatus] = useState<"loading" | "idle" | "saving" | "saved" | "error">("loading");
  const [localDbStats, setLocalDbStats] = useState<LocalDbStats | null>(null);
  const [cachedModelCount, setCachedModelCount] = useState(0);
  const [localDbMenuOpen, setLocalDbMenuOpen] = useState(false);

  const accessibleProjects = useMemo(
    () => filterAccessibleProjects(projects, authUser, projectMembers, isReadOnly),
    [projects, authUser, projectMembers, isReadOnly]
  );

  const activeProject = useMemo(
    () =>
      accessibleProjects.find((p) => p.id === activeProjectId) ??
      accessibleProjects[0] ??
      projects[0],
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
    !isReadOnly && (Boolean(authUser?.isDemo) || canManageBuildingsOrModels(authUser, activeProject.id, projectMembers));
  const effectiveCanManageMembers =
    !isReadOnly && (Boolean(authUser?.isDemo) || canManageProjectMembers(authUser, activeProject.id, projectMembers));
  const effectiveReadOnly =
    isReadOnly || (!Boolean(authUser?.isDemo) && !canEditProjectContent(authUser, activeProject.id, projectMembers));

  const activeBuilding = useMemo<BuildingWorkspace | null>(
    () =>
      activeProject.buildings.find((b) => b.id === activeBuildingId) ??
      activeProject.buildings[0] ??
      null,
    [activeProject, activeBuildingId]
  );

  const floors = activeBuilding?.floors ?? [];
  const rooms = activeBuilding?.rooms ?? [];
  const issues = activeBuilding?.issues ?? [];
  const federatedModels = activeBuilding?.federatedModels ?? [];
  const originOffset = activeBuilding?.originOffset ?? DEFAULT_ORIGIN_OFFSET;
  const uploadedPlanUrl = activeBuilding?.uploadedPlanUrl ?? null;
  const lastSync = activeBuilding?.lastSync ?? null;
  const isImported = Boolean(activeBuilding?.isImportedCoordinateMode && rooms.length === 0);
  const teamMembers = activeProject.teamMembers;

  useEffect(() => {
    if (typeof window === "undefined") {
      setLocalDbHydrated(true);
      setLocalDbStatus("idle");
      return;
    }

    let cancelled = false;
    const params = new URLSearchParams(window.location.search);
    if (params.get("mode") === "view") {
      setIsReadOnly(true);
    }
    const pProj = params.get("project");
    const pBld = params.get("building");
    const pTab = params.get("tab");

    (async () => {
      try {
        const [snap, frags] = await Promise.all([loadWorkspaceSnapshot(), listCachedFrags()]);
        if (cancelled) return;
        setCachedModelCount(frags.length);

        if (snap) {
          setProjects(snap.projects);
          if (snap.projectMembers.length > 0) setProjectMembers(snap.projectMembers);
          if (snap.shareLinks.length > 0) setShareLinks(snap.shareLinks);
          if (snap.superAdminEmails.length > 0) setSuperAdminEmails(snap.superAdminEmails);

          const targetProjId = pProj || snap.nav.activeProjectId;
          const resolvedProj = snap.projects.find((p) => p.id === targetProjId) ?? snap.projects[0];
          const targetBldId = pBld || snap.nav.activeBuildingId;
          const resolvedBld =
            resolvedProj?.buildings.find((b) => b.id === targetBldId) ?? resolvedProj?.buildings[0];

          if (resolvedProj) setActiveProjectId(resolvedProj.id);
          if (resolvedBld) {
            setActiveBuildingId(resolvedBld.id);
            const useImportedLevels = Boolean(resolvedBld.isImportedCoordinateMode && resolvedBld.rooms.length === 0);
            if (useImportedLevels) {
              const validLevels = new Set(resolvedBld.issues.map((i) => i.level?.trim() || "(No Level)"));
              const restoredValid = snap.nav.floorId === "__all__" || validLevels.has(snap.nav.floorId);
              setFloorId(restoredValid ? snap.nav.floorId : "__all__");
            } else {
              const hasFloor =
                snap.nav.floorId === "__all__" ||
                resolvedBld.floors.some((f) => f.id === snap.nav.floorId);
              setFloorId(hasFloor ? snap.nav.floorId : resolvedBld.floors[0]?.id ?? "__all__");
            }
            const hasRoom = resolvedBld.rooms.some((r) => r.id === snap.nav.selectedRoomId);
            setSelectedRoomId(hasRoom ? snap.nav.selectedRoomId : resolvedBld.rooms[0]?.id ?? "");
            const hasIssue = resolvedBld.issues.some((i) => i.id === snap.nav.selectedIssueId);
            setSelectedIssueId(hasIssue ? snap.nav.selectedIssueId : resolvedBld.issues[0]?.id ?? "");
          }

          if (pProj && pBld) {
            setViewLevel("workspace");
          } else if (pProj) {
            setViewLevel("buildings");
          } else {
            setViewLevel(snap.nav.viewLevel);
          }

          if (pTab && ["plan2d", "view3d", "schedule", "report", "sync"].includes(pTab)) {
            setWsTab(pTab as typeof wsTab);
          } else {
            setWsTab(snap.nav.wsTab);
          }

          setLang(snap.nav.lang);
          setLocalDbStats(computeSnapshotStats(snap));
          setLocalDbStatus("saved");
        } else {
          if (pProj) setActiveProjectId(pProj);
          if (pBld) setActiveBuildingId(pBld);
          if (pTab && ["plan2d", "view3d", "schedule", "report", "sync"].includes(pTab)) {
            setWsTab(pTab as typeof wsTab);
          }
          if (pProj && pBld) {
            setViewLevel("workspace");
          } else if (pProj) {
            setViewLevel("buildings");
          }
          setLocalDbStatus("idle");
        }
      } catch {
        if (!cancelled) setLocalDbStatus("error");
      } finally {
        if (!cancelled) setLocalDbHydrated(true);
      }
    })();

    return () => {
      cancelled = true;
    };
  }, []);

  const persistCurrentSnapshotNow = useCallback(async () => {
    if (isReadOnly) return;
    setLocalDbStatus("saving");
    try {
      const snap = buildWorkspaceSnapshot({
        projects,
        projectMembers,
        shareLinks,
        superAdminEmails,
        nav: {
          activeProjectId,
          activeBuildingId,
          floorId,
          selectedRoomId,
          selectedIssueId,
          viewLevel,
          wsTab,
          lang,
        },
      });
      const ok = await saveWorkspaceSnapshot(snap);
      const frags = await listCachedFrags();
      setCachedModelCount(frags.length);
      if (ok) {
        setLocalDbStats(computeSnapshotStats(snap));
        setLocalDbStatus("saved");
      } else {
        setLocalDbStatus("error");
      }
    } catch {
      setLocalDbStatus("error");
    }
  }, [
    isReadOnly,
    projects,
    projectMembers,
    shareLinks,
    superAdminEmails,
    activeProjectId,
    activeBuildingId,
    floorId,
    selectedRoomId,
    selectedIssueId,
    viewLevel,
    wsTab,
    lang,
  ]);

  useEffect(() => {
    if (!localDbHydrated || isReadOnly) return;
    setLocalDbStatus("saving");
    const timer = window.setTimeout(() => {
      void persistCurrentSnapshotNow();
    }, 450);
    return () => window.clearTimeout(timer);
  }, [
    localDbHydrated,
    isReadOnly,
    projects,
    projectMembers,
    shareLinks,
    superAdminEmails,
    activeProjectId,
    activeBuildingId,
    floorId,
    selectedRoomId,
    selectedIssueId,
    viewLevel,
    wsTab,
    lang,
    persistCurrentSnapshotNow,
  ]);

  const handleResetLocalDb = async () => {
    if (typeof window !== "undefined") {
      const ok = window.confirm(
        isTH
          ? "ต้องการล้างข้อมูลที่บันทึกไว้ใน IndexedDB (โปรเจกต์ ห้อง แปลน 2D Issues และโมเดล 3D IFC) แล้วรีเซ็ตกลับเป็นข้อมูล Demo เริ่มต้นหรือไม่?"
          : "Clear all local IndexedDB workspace data (projects, rooms, 2D plans, issues, cached 3D IFCs) and reset to Demo data?"
      );
      if (!ok) return;
    }
    setLocalDbMenuOpen(false);
    setUserMenuOpen(false);
    await clearWorkspaceSnapshot();
    await clearAllCachedFrags();
    setProjects(createInitialProjects());
    setProjectMembers(createInitialProjectMembers(DEMO_PROJECT.id));
    setShareLinks([
      {
        id: "sl-demo-1",
        projectId: DEMO_PROJECT.id,
        token: "hb02-view-demo",
        label: "Weekly Coordination Review (Read-Only)",
        expiresAtUtc: "2026-12-31T23:59:59Z",
        isActive: true,
      },
    ]);
    setSuperAdminEmails([...BUILTIN_SUPER_ADMIN_EMAILS]);
    floorHistoryRef.current = {};
    setHistoryVersion((v) => v + 1);
    setActiveProjectId(DEMO_PROJECT.id);
    setActiveBuildingId("bld-main");
    setFloorId(DEMO_FLOORS[0].id);
    setSelectedRoomId(DEMO_ROOMS[0].id);
    setSelectedIssueId(DEMO_ISSUES[0].id);
    setViewLevel("hub");
    setWsTab("plan2d");
    setCachedModelCount(0);
    setLocalDbStats(null);
    setLocalDbStatus("idle");
  };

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
          setAuthUser(null);
          setAuthChecked(true);
        }
        return;
      }

      try {
        const res = await fetch("/api/auth/context", {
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
            }>;
          };
          if (!cancelled && data.user) {
            setAuthUser(data.user);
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
                }))
              );
            }
            setAuthChecked(true);
            return;
          }
        }
      } catch {
        // fallback below
      }

      if (!cancelled) {
        const em = normalizeEmail(fallbackUser.email ?? "");
        const providerRaw = String(fallbackUser.app_metadata?.provider ?? "google");
        const provider = providerRaw === "azure" ? "azure" : "google";
        setAuthUser({
          id: fallbackUser.id,
          email: em,
          displayName: String(
            fallbackUser.user_metadata?.full_name || fallbackUser.user_metadata?.name || em.split("@")[0] || "BIM User"
          ),
          provider,
          providerLabel: provider === "azure" ? "Microsoft / M365" : "Google / Gmail",
          isSuperAdmin: isBuiltInSuperAdminEmail(em) || superAdminEmails.includes(em),
        });
        setAuthChecked(true);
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
  }, [supabaseReady]);

  const isTH = lang === "th";

  const updateProject = (projId: string, updater: (p: ProjectWorkspace) => ProjectWorkspace) => {
    setProjects((prev) =>
      prev.map((p) =>
        p.id === projId ? { ...updater(p), updatedAtUtc: new Date().toISOString() } : p
      )
    );
  };

  const updateBuilding = (
    projId: string,
    bldId: string,
    updater: (b: BuildingWorkspace) => BuildingWorkspace
  ) => {
    updateProject(projId, (p) => ({
      ...p,
      buildings: p.buildings.map((b) => (b.id === bldId ? updater(b) : b)),
    }));
  };

  const switchToBuilding = (
    projId: string,
    bldId: string,
    nextWsTab: "plan2d" | "view3d" | "schedule" | "report" | "sync" = "plan2d",
    overrideProjList?: ProjectWorkspace[]
  ) => {
    const src = overrideProjList ?? projects;
    const p = src.find((x) => x.id === projId) ?? src[0];
    const b = p.buildings.find((x) => x.id === bldId) ?? p.buildings[0];
    if (!b) {
      setActiveProjectId(p.id);
      setActiveBuildingId("");
      setViewLevel("buildings");
      return;
    }
    setActiveProjectId(p.id);
    setActiveBuildingId(b.id);
    const useImportedLevels = Boolean(b.isImportedCoordinateMode && b.rooms.length === 0);
    setFloorId(useImportedLevels ? "__all__" : b.floors[0]?.id ?? "__all__");
    setSelectedRoomId(b.rooms[0]?.id ?? "");
    setSelectedIssueId(b.issues[0]?.id ?? "");
    setStatusFilter("ALL");
    setSearchQuery("");
    setOnlyOpenPins(false);
    setActiveRoomCutId(null);
    setDrawerMode(b.issues.length > 0 ? "issue" : "room");
    setWsTab(nextWsTab);
    setViewLevel("workspace");
  };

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

  const activeFloor = floors.find((f) => f.id === floorId) ?? floors[0] ?? null;
  const floorRooms = useMemo(() => {
    if (rooms.length === 0) return [];
    if (floorId === "__all__") return rooms;
    return rooms.filter((r) => r.floorId === floorId);
  }, [rooms, floorId]);

  const visibleIssues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return issues.filter((i) => {
      if (floorId === "__all__") {
        // show all issues across levels
      } else if (isImported) {
        if (importedLevelSet.has(floorId)) {
          const issLevel = i.level?.trim() || "(No Level)";
          if (issLevel !== floorId) return false;
        }
      } else if (i.floorId && i.floorId !== floorId) {
        return false;
      }
      if (onlyOpenPins && i.status === "Closed") return false;
      if (statusFilter !== "ALL" && i.status !== statusFilter) return false;
      if (q) {
        const hay = `${i.displayId} ${i.title} ${i.assignee} ${i.level} ${i.location} ${i.elementRefs
          .map((e) => `${e.elementId} ${e.model}`)
          .join(" ")}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [issues, isImported, importedLevelSet, floorId, onlyOpenPins, statusFilter, searchQuery]);

  const selectedRoom = floorRooms.find((r) => r.id === selectedRoomId) ?? floorRooms[0] ?? null;
  const selectedIssue = issues.find((i) => i.id === selectedIssueId) ?? visibleIssues[0] ?? issues[0] ?? null;

  useEffect(() => {
    const manual = selectedRoom?.area && typeof selectedRoom.area === "object"
      ? (selectedRoom.area as { manualSqm?: unknown }).manualSqm
      : null;
    setManualAreaInput(manual != null ? String(manual) : "");
  }, [selectedRoom?.id, selectedRoom?.area]);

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
          switchToBuilding(tgtProj.id, tgtBld.id, wsTab === "view3d" ? "view3d" : "plan2d", nextProjects);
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
          switchToBuilding(tgtProj.id, newBldId, "plan2d", nextProjects);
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
        switchToBuilding(existing.id, primaryBld.id, "plan2d", nextProjects);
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
        teamMembers: previewParse.teamMembers.length > 0 ? previewParse.teamMembers : DEMO_TEAM,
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
      switchToBuilding(newProjId, newBldId, "plan2d", nextProjects);
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Failed to parse .bimsync package.");
    }
  };

  const handleImportGasJson = async (
    e: React.ChangeEvent<HTMLInputElement>,
    targetProjectId?: string
  ) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;
    setSyncError("");

    try {
      const txt = await file.text();
      const imported = parseGasRoomPlannerJson(txt);

      if (targetProjectId) {
        const tgtProj = projects.find((p) => p.id === targetProjectId);
        if (tgtProj) {
          const newBldId = `bld-gas-${Date.now()}`;
          const newBld: BuildingWorkspace = {
            id: newBldId,
            buildingCode: `BLD-${tgtProj.buildings.length + 1}`,
            buildingName: imported.projectName,
            floors: imported.floors,
            rooms: imported.rooms,
            issues: [],
            federatedModels: [],
            originOffset: DEFAULT_ORIGIN_OFFSET,
            uploadedPlanUrl: null,
            lastSync: null,
            isImportedCoordinateMode: false,
          };
          const nextProjects = projects.map((p) =>
            p.id !== tgtProj.id
              ? p
              : { ...p, updatedAtUtc: new Date().toISOString(), buildings: [...p.buildings, newBld] }
          );
          setProjects(nextProjects);
          switchToBuilding(tgtProj.id, newBldId, "plan2d", nextProjects);
          return;
        }
      }

      const existing = projects.find(
        (p) => p.projectCode.toLowerCase() === imported.projectCode.toLowerCase()
      );
      if (existing && existing.buildings.length > 0) {
        const bld = existing.buildings[0];
        const nextProjects = projects.map((p) =>
          p.id !== existing.id
            ? p
            : {
                ...p,
                projectName: imported.projectName,
                updatedAtUtc: new Date().toISOString(),
                buildings: p.buildings.map((b, i) =>
                  i !== 0 ? b : { ...b, floors: imported.floors, rooms: imported.rooms, isImportedCoordinateMode: false }
                ),
              }
        );
        setProjects(nextProjects);
        switchToBuilding(existing.id, bld.id, "plan2d", nextProjects);
        return;
      }

      const newProjId = `prj-gas-${Date.now()}`;
      const newBldId = `bld-gas-${Date.now()}`;
      const newProj: ProjectWorkspace = {
        id: newProjId,
        projectCode: imported.projectCode,
        projectName: imported.projectName,
        client: "D:\\BIM Room Clash Planner",
        status: "Active",
        teamMembers: DEMO_TEAM,
        createdAtUtc: new Date().toISOString(),
        updatedAtUtc: new Date().toISOString(),
        buildings: [
          {
            id: newBldId,
            buildingCode: "BLD-1",
            buildingName: imported.projectName,
            floors: imported.floors,
            rooms: imported.rooms,
            issues: [],
            federatedModels: [],
            originOffset: DEFAULT_ORIGIN_OFFSET,
            uploadedPlanUrl: null,
            lastSync: null,
            isImportedCoordinateMode: false,
          },
        ],
      };

      const nextProjects = [newProj, ...projects];
      setProjects(nextProjects);
      switchToBuilding(newProjId, newBldId, "plan2d", nextProjects);
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Failed to parse GAS Room Planner JSON.");
    }
  };

  const handleExportBimsync = async (projId = activeProject.id, bldId = activeBuilding?.id ?? "") => {
    const p = projects.find((x) => x.id === projId) ?? activeProject;
    const b = p.buildings.find((x) => x.id === bldId) ?? activeBuilding;
    if (!b) return;
    const bytes = await exportBimsyncArchive(
      b.issues,
      b.lastSync ?? { sourceModelName: `${p.projectCode}_${b.buildingCode}`, sourceHostApp: "BIMUnifiedWebPortal" },
      p.teamMembers
    );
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

  const handleCreateProject = (input: {
    projectCode: string;
    projectName: string;
    client: string;
    status: ProjectWorkspace["status"];
    openSelector: boolean;
  }) => {
    if (!canCreateProject(authUser) && !authUser?.isDemo) return;
    const projId = `prj-${Date.now()}`;
    const newProj: ProjectWorkspace = {
      id: projId,
      projectCode: input.projectCode,
      projectName: input.projectName,
      client: input.client,
      status: input.status,
      teamMembers: DEMO_TEAM,
      createdAtUtc: new Date().toISOString(),
      updatedAtUtc: new Date().toISOString(),
      buildings: [],
    };
    const nextProjects = [newProj, ...projects];
    setProjects(nextProjects);
    if (authUser) {
      setProjectMembers((prev) => [
        ...prev,
        {
          id: `pm-${Date.now()}`,
          projectId: projId,
          email: authUser.email,
          displayName: authUser.displayName,
          directoryRole: "Super Admin Creator",
          providerHint: authUser.providerLabel,
          role: "TeamAdmin",
          status: "Active",
          userId: authUser.id,
        },
      ]);
    }
    if (input.openSelector) {
      setActiveProjectId(projId);
      setActiveBuildingId("");
      setViewLevel("buildings");
    }
  };

  const handleDeleteProject = (projId: string) => {
    if (!canDeleteProject(authUser) && !authUser?.isDemo) return;
    if (projects.length <= 1) return;
    const remaining = projects.filter((p) => p.id !== projId);
    setProjects(remaining);
    if (activeProjectId === projId) {
      setActiveProjectId(remaining[0].id);
      setActiveBuildingId(remaining[0].buildings[0]?.id ?? "");
      setViewLevel("hub");
    }
  };

  const handleSignOut = async () => {
    setUserMenuOpen(false);
    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) await supabase.auth.signOut();
    }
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
    const guard = canRemoveOrDemoteMember(projectMembers, memberId, nextRole);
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
    const guard = canRemoveOrDemoteMember(projectMembers, memberId);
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

  const handleAddSuperAdmin = async (email: string): Promise<string | null> => {
    const clean = normalizeEmail(email);
    if (superAdminEmails.includes(clean)) {
      return isTH ? "อีเมลนี้เป็น Super Admin อยู่แล้ว" : "Already a Super Admin.";
    }
    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) {
        const { error } = await supabase.from("app_admins").insert({ email: clean });
        if (error) return error.message;
      }
    }
    setSuperAdminEmails((prev) => [...prev, clean]);
    return null;
  };

  const handleRemoveSuperAdmin = async (email: string): Promise<string | null> => {
    const guard = canRemoveSuperAdmin(superAdminEmails, email);
    if (!guard.allowed) return guard.reason ?? "Action blocked.";

    const clean = normalizeEmail(email);
    if (supabaseReady) {
      const supabase = createBrowserSupabase();
      if (supabase) {
        const { error } = await supabase.from("app_admins").delete().ilike("email", clean);
        if (error) return error.message;
      }
    }
    setSuperAdminEmails((prev) => prev.filter((e) => normalizeEmail(e) !== clean));
    return null;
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

  const handleAddBuilding = (
    projId: string,
    input: { buildingCode: string; buildingName: string; floorCodes: string[]; openImmediately: boolean }
  ) => {
    const bldId = `bld-${Date.now()}`;
    const newBld: BuildingWorkspace = {
      id: bldId,
      buildingCode: input.buildingCode,
      buildingName: input.buildingName,
      floors: input.floorCodes.map((fc, idx) => ({
        id: `fl-${bldId}-${idx + 1}`,
        buildingId: bldId,
        floorCode: fc,
        floorName: fc,
        viewerTrack: "ifc_frag",
        modelAssetName: "",
        revision: 1,
      })),
      rooms: [],
      issues: [],
      federatedModels: [],
      originOffset: DEFAULT_ORIGIN_OFFSET,
      uploadedPlanUrl: null,
      lastSync: null,
      isImportedCoordinateMode: false,
    };

    const nextProjects = projects.map((p) =>
      p.id !== projId
        ? p
        : { ...p, updatedAtUtc: new Date().toISOString(), buildings: [...p.buildings, newBld] }
    );
    setProjects(nextProjects);
    if (input.openImmediately) {
      switchToBuilding(projId, bldId, "plan2d", nextProjects);
    }
  };

  const handleDeleteBuilding = (projId: string, bldId: string) => {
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
  };

  const handleUploadPlanImage = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (!activeBuilding) return;
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      if (typeof reader.result === "string") {
        const imgData = reader.result;
        const targetFlId = activeFloor?.id;
        updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
          ...b,
          uploadedPlanUrl: imgData,
          floors: targetFlId
            ? b.floors.map((f) => (f.id === targetFlId ? { ...f, planImageUrl: imgData } : f))
            : b.floors,
        }));
      }
    };
    reader.readAsDataURL(file);
  };

  const handleAttachAfter = (issueId: string, dataUrl?: string) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) => {
        if (iss.id !== issueId) return iss;
        const newImgId = `after-${Date.now()}`;
        const updatedImages = [
          {
            id: newImgId,
            imageRole: "After" as const,
            displayOrder: 0,
            createdAtUtc: new Date().toISOString(),
            dataUrl,
            caption: isTH ? "อัปโหลดภาพ After จาก Web Portal / 3D ✓" : "Attached After snapshot ✓",
          },
          ...iss.images.map((im) => ({ ...im, displayOrder: im.displayOrder + 1 })),
        ];
        return {
          ...iss,
          images: updatedImages,
          timeline: [
            {
              id: `tl-${Date.now()}`,
              kind: "Updated",
              category: "MEDIA",
              actor: "Thanakorn Boonlar",
              occurredAtUtc: new Date().toISOString(),
              fieldName: "Images",
            },
            ...iss.timeline,
          ],
        };
      }),
    }));
  };

  const handleApproveClose = (issueId: string) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) =>
        iss.id !== issueId
          ? iss
          : {
              ...iss,
              status: "Closed",
              timeline: [
                {
                  id: `tl-${Date.now()}`,
                  kind: "StatusChanged",
                  category: "STATUS",
                  actor: authUser?.displayName || "Thanakorn Boonlar",
                  occurredAtUtc: new Date().toISOString(),
                  previousValue: iss.status,
                  newValue: "Closed",
                },
                ...iss.timeline,
              ],
            }
      ),
    }));
  };

  const handlePostComment = (issueId: string, body: string) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: b.issues.map((iss) =>
        iss.id !== issueId
          ? iss
          : {
              ...iss,
              timeline: [
                {
                  id: `tl-${Date.now()}`,
                  kind: "CommentAdded",
                  category: "COMMENT",
                  actor: authUser?.displayName || "Thanakorn Boonlar",
                  occurredAtUtc: new Date().toISOString(),
                  commentBody: body,
                },
                ...iss.timeline,
              ],
            }
      ),
    }));
  };

  const getBuildingHistory = (buildingId: string) => {
    if (!floorHistoryRef.current[buildingId]) {
      floorHistoryRef.current[buildingId] = { undo: [], redo: [] };
    }
    return floorHistoryRef.current[buildingId];
  };

  const pushFloorUndo = (building: BuildingWorkspace) => {
    const hist = getBuildingHistory(building.id);
    const snap = JSON.parse(
      JSON.stringify({ rooms: building.rooms, floors: building.floors })
    ) as { rooms: RoomModel[]; floors: BuildingWorkspace["floors"] };
    hist.undo.push(snap);
    if (hist.undo.length > 50) hist.undo.shift();
    hist.redo = [];
    setHistoryVersion((v) => v + 1);
  };

  const canUndoFloor = useMemo(() => {
    if (!activeBuilding) return false;
    void historyVersion;
    return (floorHistoryRef.current[activeBuilding.id]?.undo.length ?? 0) > 0;
  }, [activeBuilding, historyVersion]);

  const canRedoFloor = useMemo(() => {
    if (!activeBuilding) return false;
    void historyVersion;
    return (floorHistoryRef.current[activeBuilding.id]?.redo.length ?? 0) > 0;
  }, [activeBuilding, historyVersion]);

  const handleUndoFloor = useCallback(() => {
    if (!activeBuilding || effectiveReadOnly) return;
    const hist = floorHistoryRef.current[activeBuilding.id];
    if (!hist || hist.undo.length === 0) return;
    const prev = hist.undo.pop()!;
    const currentSnap = JSON.parse(
      JSON.stringify({ rooms: activeBuilding.rooms, floors: activeBuilding.floors })
    ) as { rooms: RoomModel[]; floors: BuildingWorkspace["floors"] };
    hist.redo.push(currentSnap);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: prev.rooms,
      floors: prev.floors,
    }));
    setHistoryVersion((v) => v + 1);
  }, [activeBuilding, activeProject?.id, effectiveReadOnly]);

  const handleRedoFloor = useCallback(() => {
    if (!activeBuilding || effectiveReadOnly) return;
    const hist = floorHistoryRef.current[activeBuilding.id];
    if (!hist || hist.redo.length === 0) return;
    const next = hist.redo.pop()!;
    const currentSnap = JSON.parse(
      JSON.stringify({ rooms: activeBuilding.rooms, floors: activeBuilding.floors })
    ) as { rooms: RoomModel[]; floors: BuildingWorkspace["floors"] };
    hist.undo.push(currentSnap);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: next.rooms,
      floors: next.floors,
    }));
    setHistoryVersion((v) => v + 1);
  }, [activeBuilding, activeProject?.id, effectiveReadOnly]);

  useEffect(() => {
    if (typeof window === "undefined") return;
    const onKeyDown = (ev: KeyboardEvent) => {
      if (viewLevel !== "workspace" || wsTab !== "plan2d" || effectiveReadOnly) return;
      const target = ev.target as HTMLElement | null;
      const tag = target?.tagName?.toLowerCase();
      if (tag === "input" || tag === "textarea" || tag === "select" || target?.isContentEditable) {
        return;
      }
      if ((ev.ctrlKey || ev.metaKey) && !ev.altKey) {
        const key = ev.key.toLowerCase();
        if (key === "z" && !ev.shiftKey) {
          ev.preventDefault();
          handleUndoFloor();
        } else if (key === "y" || (key === "z" && ev.shiftKey)) {
          ev.preventDefault();
          handleRedoFloor();
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [viewLevel, wsTab, effectiveReadOnly, handleUndoFloor, handleRedoFloor]);

  const computeAreaWithFallback = (
    room: RoomModel,
    polygons: RoomPoint[][],
    scale: FloorScaleData | undefined,
    explicitAreaSqm?: number
  ) => {
    if (typeof explicitAreaSqm === "number" && Number.isFinite(explicitAreaSqm)) {
      return Number(explicitAreaSqm.toFixed(2));
    }
    try {
      const m = RoomCore.roomMetrics({ polygons, area: room.area }, scale ?? null);
      if (m.areaSqm != null && Number.isFinite(m.areaSqm)) {
        return Number(m.areaSqm.toFixed(2));
      }
    } catch {
      // ignore invalid polygon
    }
    return room.areaSqm;
  };

  const handleUpdateRoomPolygons = (
    roomId: string,
    polygons: RoomPoint[][],
    areaSqm?: number,
    recordUndo = true
  ) => {
    if (!activeBuilding || effectiveReadOnly) return;
    if (recordUndo) pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => {
        if (r.id !== roomId) return r;
        const flScale = b.floors.find((f) => f.id === r.floorId)?.scale;
        return {
          ...r,
          polygons,
          areaSqm: computeAreaWithFallback(r, polygons, flScale, areaSqm),
        };
      }),
    }));
  };

  const handleAddRoom = (room: RoomModel) => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: [...b.rooms, room],
    }));
    setSelectedRoomId(room.id);
    setDrawerMode("room");
  };

  const handleFinishAddRoomPart = (roomId: string, ring: RoomPoint[]) => {
    if (!activeBuilding || effectiveReadOnly || ring.length < 3) {
      setMultiPartTargetRoomId(null);
      return;
    }
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => {
        if (r.id !== roomId) return r;
        const nextPolygons = [...(r.polygons ?? []), ring];
        const flScale = b.floors.find((f) => f.id === r.floorId)?.scale;
        return {
          ...r,
          polygons: nextPolygons,
          areaSqm: computeAreaWithFallback(r, nextPolygons, flScale),
        };
      }),
    }));
    setMultiPartTargetRoomId(null);
  };

  const handleRemoveRoomPart = (roomId: string, partIndex: number) => {
    if (!activeBuilding || effectiveReadOnly) return;
    const room = activeBuilding.rooms.find((r) => r.id === roomId);
    if (!room || (room.polygons?.length ?? 0) <= 1) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => {
        if (r.id !== roomId) return r;
        const nextPolygons = r.polygons.filter((_, idx) => idx !== partIndex);
        const flScale = b.floors.find((f) => f.id === r.floorId)?.scale;
        return {
          ...r,
          polygons: nextPolygons,
          areaSqm: computeAreaWithFallback(r, nextPolygons, flScale),
        };
      }),
    }));
  };

  const handleUpdateRoomMeta = (
    roomId: string,
    patch: Partial<RoomModel>,
    recordUndo = false
  ) => {
    if (!activeBuilding || effectiveReadOnly) return;
    if (recordUndo) pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => (r.id === roomId ? { ...r, ...patch } : r)),
    }));
  };

  const handleDeleteRoom = (roomId: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);
    const remaining = activeBuilding.rooms.filter((r) => r.id !== roomId);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.filter((r) => r.id !== roomId),
    }));
    if (multiPartTargetRoomId === roomId) setMultiPartTargetRoomId(null);
    if (selectedRoomId === roomId) {
      const nextOnFloor = remaining.find((r) => r.floorId === floorId) ?? remaining[0];
      setSelectedRoomId(nextOnFloor?.id ?? "");
    }
  };

  const handleApplyManualArea = (roomId: string, rawVal?: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    const str = (rawVal ?? manualAreaInput).trim();
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => {
        if (r.id !== roomId) return r;
        const flScale = b.floors.find((f) => f.id === r.floorId)?.scale;
        if (!str) {
          const nextArea = { ...(r.area ?? {}) };
          delete nextArea.manualSqm;
          let autoSqm: number | undefined = undefined;
          try {
            const m = RoomCore.roomMetrics({ polygons: r.polygons, area: nextArea }, flScale ?? null);
            if (m.areaSqm != null && Number.isFinite(m.areaSqm)) autoSqm = Number(m.areaSqm.toFixed(2));
          } catch {
            // ignore
          }
          return { ...r, area: nextArea, areaSqm: autoSqm };
        }
        const parsed = Number.parseFloat(str);
        if (!Number.isFinite(parsed) || parsed <= 0) return r;
        const rounded = Number(parsed.toFixed(2));
        return {
          ...r,
          area: { ...(r.area ?? {}), manualSqm: rounded },
          areaSqm: rounded,
        };
      }),
    }));
  };

  const handleUpdateFloorScale = (targetFloorId: string, scale: FloorScaleData) => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: b.floors.map((f) => (f.id === targetFloorId ? { ...f, scale } : f)),
      rooms: b.rooms.map((r) => {
        if (r.floorId !== targetFloorId) return r;
        return {
          ...r,
          areaSqm: computeAreaWithFallback(r, r.polygons, scale),
        };
      }),
    }));
  };

  const handleClearFloorScale = (targetFloorId: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: b.floors.map((f) => (f.id === targetFloorId ? { ...f, scale: undefined } : f)),
      rooms: b.rooms.map((r) => {
        if (r.floorId !== targetFloorId) return r;
        const manual = r.area && typeof r.area.manualSqm === "number" ? r.area.manualSqm : undefined;
        return { ...r, areaSqm: manual };
      }),
    }));
  };

  const handleSortRooms = (mode: "topToBottom" | "byZone") => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => {
      const targetRooms =
        floorId === "__all__" ? b.rooms : b.rooms.filter((r) => r.floorId === floorId);
      const otherRooms =
        floorId === "__all__" ? [] : b.rooms.filter((r) => r.floorId !== floorId);
      const sorted = mode === "byZone" ? sortRoomsByZone(targetRooms) : sortRoomsTopToBottom(targetRooms);
      return { ...b, rooms: [...otherRooms, ...sorted] };
    });
  };

  const handleExportRoomsCsv = (scope: "floor" | "building" | "project") => {
    if (!activeBuilding || typeof window === "undefined") return;
    const rows: Array<{
      projectCode: string;
      buildingCode: string;
      floorName: string;
      room: RoomModel;
      scale?: FloorScaleData;
    }> = [];

    if (scope === "project") {
      for (const bld of activeProject.buildings) {
        const flMap = new Map(bld.floors.map((fl) => [fl.id, fl]));
        for (const r of bld.rooms) {
          const fl = flMap.get(r.floorId);
          rows.push({
            projectCode: activeProject.projectCode,
            buildingCode: bld.buildingCode,
            floorName: fl?.floorName ?? r.floorId,
            room: r,
            scale: fl?.scale,
          });
        }
      }
    } else {
      const flMap = new Map(activeBuilding.floors.map((fl) => [fl.id, fl]));
      const targetRooms =
        scope === "floor" && floorId !== "__all__"
          ? activeBuilding.rooms.filter((r) => r.floorId === floorId)
          : activeBuilding.rooms;
      for (const r of targetRooms) {
        const fl = flMap.get(r.floorId);
        rows.push({
          projectCode: activeProject.projectCode,
          buildingCode: activeBuilding.buildingCode,
          floorName: fl?.floorName ?? r.floorId,
          room: r,
          scale: fl?.scale,
        });
      }
    }

    const csv = buildRoomsCsv(rows);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `rooms-${activeProject.projectCode}-${scope}-${new Date().toISOString().slice(0, 10)}.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };

  const handleAddFloor = () => {
    if (!activeBuilding || effectiveReadOnly) return;
    const nextNum = activeBuilding.floors.length + 1;
    const namePrompt =
      typeof window !== "undefined"
        ? window.prompt(
            isTH ? "ชื่อชั้นใหม่ (เช่น ชั้น 03 - L03):" : "New floor name (e.g. Level 03):",
            `Level ${String(nextNum).padStart(2, "0")}`
          )
        : `Level ${String(nextNum).padStart(2, "0")}`;
    const trimmed = namePrompt?.trim();
    if (!trimmed) return;
    pushFloorUndo(activeBuilding);
    const newFloorId = `fl-${Date.now()}`;
    const codeMatch = trimmed.match(/[A-Za-z0-9]+/)?.[0] ?? `L${String(nextNum).padStart(2, "0")}`;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: [
        ...b.floors,
        {
          id: newFloorId,
          buildingId: b.id,
          floorCode: codeMatch.toUpperCase().slice(0, 8),
          floorName: trimmed,
          viewerTrack: "ifc_frag",
          modelAssetName: `${codeMatch}.ifc`,
        },
      ],
    }));
    setFloorId(newFloorId);
  };

  const handleRenameFloor = (nextName: string) => {
    if (!activeBuilding || effectiveReadOnly || !activeFloor) return;
    const trimmed = nextName.trim();
    if (!trimmed) return;
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: b.floors.map((f) => (f.id === activeFloor.id ? { ...f, floorName: trimmed } : f)),
    }));
  };

  const handleDeleteFloor = () => {
    if (!activeBuilding || effectiveReadOnly || !activeFloor) return;
    if (activeBuilding.floors.length <= 1) return;
    const remainingFloors = activeBuilding.floors.filter((f) => f.id !== activeFloor.id);
    pushFloorUndo(activeBuilding);
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: remainingFloors,
      rooms: b.rooms.filter((r) => r.floorId !== activeFloor.id),
    }));
    setFloorId(remainingFloors[0]?.id ?? "__all__");
  };

  const handleAddCheckItem = (roomId: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    const txt = newCheckText.trim();
    if (!txt) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) =>
        r.id !== roomId
          ? r
          : {
              ...r,
              checkItems: [
                ...r.checkItems,
                {
                  id: `chk-${Date.now()}`,
                  text: txt,
                  status: "Pending",
                  assignee: authUser?.displayName || "Thanakorn Boonlar",
                  note: "",
                  evidence: "",
                  updatedAt: new Date().toISOString(),
                },
              ],
            }
      ),
    }));
    setNewCheckText("");
  };

  const handleCycleCheckStatus = (roomId: string, chkId: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    const order: RoomCheckItem["status"][] = ["Pending", "Passed", "Issue", "NA"];
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => {
        if (r.id !== roomId) return r;
        return {
          ...r,
          checkItems: r.checkItems.map((c) => {
            if (c.id !== chkId) return c;
            const next = order[(order.indexOf(c.status) + 1) % order.length];
            const needNote = (next === "Passed" || next === "NA") && !c.note && !c.evidence;
            return {
              ...c,
              status: next,
              note: needNote ? "Verified on Web Portal" : c.note,
              updatedAt: new Date().toISOString(),
            };
          }),
        };
      }),
    }));
  };

  const handleUpdateCheckItem = (
    roomId: string,
    chkId: string,
    patch: Partial<RoomCheckItem>
  ) => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) =>
        r.id !== roomId
          ? r
          : {
              ...r,
              checkItems: r.checkItems.map((c) =>
                c.id === chkId ? { ...c, ...patch, updatedAt: new Date().toISOString() } : c
              ),
            }
      ),
    }));
  };

  const handleDeleteCheckItem = (roomId: string, chkId: string) => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) =>
        r.id !== roomId
          ? r
          : { ...r, checkItems: r.checkItems.filter((c) => c.id !== chkId) }
      ),
    }));
  };

  const handleIfcMetadataExtracted = (meta: {
    gridAxes: IfcGridAxisLine[];
    storeys: IfcStoreyInfo[];
  }) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      ifcGridAxes: meta.gridAxes.length > 0 ? meta.gridAxes : b.ifcGridAxes,
      ifcStoreys: meta.storeys.length > 0 ? meta.storeys : b.ifcStoreys,
    }));
  };

  const handleGenerate2dPlanFrom3d = (plan: GeneratedFloorPlanPayload) => {
    if (!activeBuilding || effectiveReadOnly) return;
    pushFloorUndo(activeBuilding);

    const existingFloor =
      (plan.storeyName
        ? activeBuilding.floors.find(
            (f) => f.floorName.toLowerCase() === plan.storeyName!.toLowerCase()
          )
        : undefined) ??
      activeFloor ??
      activeBuilding.floors[0];

    const targetFloorId = existingFloor?.id ?? `fl-ifc-${Date.now()}`;

    updateBuilding(activeProject.id, activeBuilding.id, (b) => {
      const hasTarget = b.floors.some((f) => f.id === targetFloorId);
      const nextFloors = hasTarget
        ? b.floors.map((f) =>
            f.id === targetFloorId
              ? {
                  ...f,
                  elevationMeters: plan.elevationMeters,
                  scale: plan.scale,
                  planCalibration: plan.calibration,
                  planImageUrl: plan.imageDataUrl,
                }
              : f
          )
        : [
            ...b.floors,
            {
              id: targetFloorId,
              buildingId: b.id,
              floorCode: plan.storeyName?.slice(0, 8).toUpperCase() || "IFC",
              floorName: plan.storeyName || `Level (${plan.elevationMeters.toFixed(1)}m)`,
              elevationMeters: plan.elevationMeters,
              scale: plan.scale,
              planCalibration: plan.calibration,
              planImageUrl: plan.imageDataUrl,
              viewerTrack: "ifc_frag" as const,
              modelAssetName: "SectionCut.ifc",
            },
          ];

      return {
        ...b,
        uploadedPlanUrl: plan.imageDataUrl,
        ifcGridAxes: plan.gridAxes.length > 0 ? plan.gridAxes : b.ifcGridAxes,
        floors: nextFloors,
        rooms: b.rooms.map((r) =>
          r.floorId === targetFloorId
            ? { ...r, areaSqm: computeAreaWithFallback(r, r.polygons, plan.scale) }
            : r
        ),
      };
    });

    setFloorId(targetFloorId);
    setWsTab("plan2d");
  };

  const handleRegisterModel = (model: FederatedModelEntry, _entries: IfcElementIndexEntry[]) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      federatedModels: [
        ...b.federatedModels.filter((m) => m.id !== "demo-federated" && m.id !== model.id),
        model,
      ],
    }));
  };

  const handleCopyShareLink = (projId = activeProject.id, bldId?: string) => {
    if (typeof window === "undefined") return;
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

  const effectiveLevel = viewLevel === "workspace" && !activeBuilding ? "buildings" : viewLevel;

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
        onEnterDemoMode={() => {
          setAuthUser({
            id: "demo-local-user",
            email: "offline-demo@local",
            displayName: "Demo Engineer",
            provider: "demo",
            providerLabel: "Offline Demo",
            isSuperAdmin: true,
            isDemo: true,
          });
          setViewLevel("hub");
        }}
      />
    );
  }

  if (!isReadOnly && authUser && !authUser.isSuperAdmin && accessibleProjects.length === 0) {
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
              className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink"
            >
              {isTH ? "TH / EN" : "EN / TH"}
            </button>
            <button
              type="button"
              onClick={() => void handleSignOut()}
              className="h-8 rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger"
            >
              {isTH ? "ออกจากระบบ" : "Sign Out"}
            </button>
          </div>
        </header>

        <div className="flex flex-1 items-center justify-center p-4">
          <div className="w-full max-w-lg rounded-xl border border-bim-lineStrong bg-bim-surface p-7 text-center shadow-md">
            <div className="mx-auto mb-3 flex h-12 w-12 items-center justify-center rounded-full border border-bim-warn/40 bg-bim-warnSoft text-xl text-bim-warn">
              ⏳
            </div>
            <h1 className="text-base font-bold text-bim-ink">
              {isTH ? "บัญชีนี้ยังไม่ได้รับสิทธิ์เข้าถึงโปรเจกต์" : "Account authenticated, awaiting project invite"}
            </h1>
            <p className="mt-2 text-xs text-bim-ink2">
              {isTH
                ? "คุณยืนยันตัวตนสำเร็จแล้ว แต่อีเมลนี้ยังไม่อยู่ในรายชื่อสมาชิก (project_members) หรือ Global Super Admin (app_admins)"
                : "You signed in successfully, but this email is not listed in project_members or app_admins yet."}
            </p>
            <div className="mt-4 inline-flex flex-wrap items-center justify-center gap-2 rounded-lg border border-bim-line bg-bim-surfaceAlt px-3.5 py-2">
              <code className="text-xs font-bold text-bim-brandDark">{authUser.email}</code>
              <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
                {authUser.providerLabel}
              </span>
            </div>
            <p className="mt-3 text-[11.5px] text-bim-ink3">
              {isTH
                ? "กรุณาส่งอีเมลนี้ให้ Super Admin หรือ TeamAdmin ของโปรเจกต์เพื่อเชิญเข้าร่วม"
                : "Share this email with your Super Admin or Project TeamAdmin so they can invite you."}
            </p>
            <div className="mt-5 flex flex-wrap justify-center gap-2">
              <button
                type="button"
                onClick={() => void navigator.clipboard?.writeText(authUser.email)}
                className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                📋 {isTH ? "คัดลอกอีเมล" : "Copy Email"}
              </button>
              <button
                type="button"
                onClick={() => void handleSignOut()}
                className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                🔄 {isTH ? "เปลี่ยนบัญชี (Switch Account)" : "Switch Account"}
              </button>
            </div>
          </div>
        </div>
      </main>
    );
  }

  return (
    <div className="flex min-h-screen flex-col lg:h-screen lg:overflow-hidden">
      {/* HEADER BAR WITH 3-LEVEL BREADCRUMB */}
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surface px-4 py-2 print:hidden">
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => setViewLevel("hub")}
            title={isTH ? "กลับหน้า Project Hub" : "Go to Project Hub"}
            className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white"
          >
            B
          </button>

          {/* Interactive Breadcrumb */}
          <nav className="flex flex-wrap items-center gap-1 text-xs">
            <button
              type="button"
              onClick={() => setViewLevel("hub")}
              className={`rounded-md px-2 py-1 font-semibold ${
                effectiveLevel === "hub"
                  ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                  : "text-bim-brandDark hover:bg-bim-brandSoft"
              }`}
            >
              🏢 {isTH ? `โครงการทั้งหมด (${accessibleProjects.length})` : `Projects (${accessibleProjects.length})`}
            </button>

            {effectiveLevel === "buildings" && (
              <>
                <span className="text-bim-ink3">›</span>
                <span className="rounded-md bg-bim-surfaceAlt px-2 py-1 font-bold text-bim-ink">
                  🏗 {activeProject.projectCode} · {activeProject.projectName} ({isTH ? "เลือกอาคาร" : "Select Building"})
                </span>
              </>
            )}

            {effectiveLevel === "workspace" && activeBuilding && (
              <>
                <span className="text-bim-ink3">›</span>
                <button
                  type="button"
                  onClick={() => setViewLevel("buildings")}
                  className="max-w-[150px] truncate rounded-md px-2 py-1 font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                >
                  {activeProject.projectCode}
                </button>
                <span className="text-bim-ink3">›</span>
                <span className="max-w-[180px] truncate rounded-md bg-bim-surfaceAlt px-2 py-1 font-bold text-bim-ink">
                  🏛 {activeBuilding.buildingCode} · {activeBuilding.buildingName}
                </span>
              </>
            )}
          </nav>

          {effectiveLevel === "workspace" && activeBuilding && (
            <select
              value={floorId}
              onChange={(e) => setFloorId(e.target.value)}
              className="h-8 max-w-[190px] rounded-md border border-bim-lineStrong bg-bim-surfaceAlt px-2 text-xs font-semibold text-bim-ink"
            >
              {isImported || floors.length === 0 ? (
                <>
                  <option value="__all__">
                    {isTH ? `ทุกชั้น (${issues.length})` : `All Levels (${issues.length})`}
                  </option>
                  {importedLevels.map(([lvl, cnt]) => (
                    <option key={lvl} value={lvl}>
                      {lvl} ({cnt})
                    </option>
                  ))}
                </>
              ) : (
                <>
                  {floors.map((fl) => (
                    <option key={fl.id} value={fl.id}>
                      {fl.floorCode} · {fl.floorName}
                    </option>
                  ))}
                  <option value="__all__">{isTH ? "ทุกชั้น" : "All Floors"}</option>
                </>
              )}
            </select>
          )}
        </div>

        {/* Workspace Module Tabs (Level 3 only) */}
        {effectiveLevel === "workspace" && activeBuilding && (
          <nav className="flex flex-wrap items-center gap-1">
            {(
              [
                ["plan2d", isTH ? "🗺 แปลน 2D" : "🗺 2D Planner"],
                ["view3d", isTH ? "🧊 โมเดล 3D (.ifc)" : "🧊 3D Track A"],
                ["schedule", isTH ? "📅 Schedule" : "📅 Schedule"],
                ["report", isTH ? "📄 Report" : "📄 Report"],
                ["sync", isTH ? "🔄 ซิงก์" : "🔄 Sync"],
              ] as const
            ).map(([key, label]) => (
              <button
                key={key}
                type="button"
                onClick={() => setWsTab(key)}
                className={`h-8 rounded-md border px-2.5 text-xs font-semibold ${
                  wsTab === key
                    ? "border-[#B7D4F5] bg-bim-brandSoft text-bim-brandDark"
                    : "border-transparent text-bim-ink2 hover:bg-bim-surfaceAlt"
                }`}
              >
                {label}
              </button>
            ))}
          </nav>
        )}

        <div className="flex flex-wrap items-center gap-1.5">
          {effectiveLevel === "workspace" && (
            <button
              type="button"
              onClick={() => setViewLevel("buildings")}
              className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
            >
              ← {isTH ? "เปลี่ยนอาคาร" : "Switch Building"}
            </button>
          )}
          {effectiveCanManageMembers && authUser && (
            <button
              type="button"
              onClick={() => {
                setMembersModalProjectId(activeProject.id);
                setMembersModalOpen(true);
              }}
              className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
            >
              👥 {isTH ? "สมาชิก" : "Members"}
            </button>
          )}
          {isReadOnly || supabaseReady ? (
            <span
              className={`hidden rounded-full px-2.5 py-0.5 text-[11px] font-bold xl:inline-block ${
                supabaseReady ? "bg-bim-successSoft text-bim-success" : "bg-bim-warnSoft text-bim-warn"
              }`}
            >
              {isReadOnly ? "👁 Read-Only Share" : "● Supabase Live"}
            </span>
          ) : (
            <div className="relative">
              <button
                type="button"
                onClick={() => setLocalDbMenuOpen((v) => !v)}
                className={`flex h-8 items-center gap-1.5 rounded-full border px-2.5 text-[11px] font-bold transition-colors ${
                  localDbStatus === "error"
                    ? "border-bim-danger/40 bg-bim-dangerSoft text-bim-danger"
                    : localDbStatus === "saved"
                      ? "border-bim-success/30 bg-bim-successSoft text-bim-success"
                      : "border-bim-info/30 bg-bim-infoSoft text-bim-info"
                }`}
                title={isTH ? "สถานะฐานข้อมูลจำลอง IndexedDB (Dev Mode)" : "Local IndexedDB Status (Dev Mode)"}
              >
                <span>💾 IndexedDB</span>
                <span className="hidden sm:inline">
                  ·{" "}
                  {localDbStatus === "saving"
                    ? isTH
                      ? "กำลังบันทึก..."
                      : "Saving..."
                    : localDbStatus === "saved"
                      ? isTH
                        ? "บันทึกแล้ว"
                        : "Saved"
                      : localDbStatus === "error"
                        ? isTH
                          ? "บันทึกล้มเหลว"
                          : "Error"
                        : isTH
                          ? "โหมด Dev"
                          : "Dev Ready"}
                </span>
              </button>

              {localDbMenuOpen && (
                <div className="absolute right-0 top-9 z-40 w-72 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                  <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "Local IndexedDB Storage (Dev)" : "Local IndexedDB Storage (Dev)"}
                    </div>
                    <button
                      type="button"
                      onClick={() => setLocalDbMenuOpen(false)}
                      className="rounded px-1.5 text-xs font-bold text-bim-ink3 hover:bg-bim-neutralSoft hover:text-bim-ink"
                    >
                      ✕
                    </button>
                  </div>
                  <div className="space-y-2 p-3 text-[11px]">
                    <div className="rounded border border-bim-line bg-bim-surfaceAlt p-2 text-[10.5px] text-bim-ink2">
                      <div>
                        DB: <code className="font-semibold text-bim-ink">bim-unified-local-db</code>
                      </div>
                      <div>
                        3D Cache: <code className="font-semibold text-bim-ink">bim-frag-cache</code>
                      </div>
                    </div>
                    <div className="grid grid-cols-2 gap-1.5 text-bim-ink2">
                      <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                        <div className="text-[9.5px] text-bim-ink3">Projects / Buildings</div>
                        <div className="font-bold text-bim-ink">
                          {localDbStats?.projectCount ?? projects.length} /{" "}
                          {localDbStats?.buildingCount ??
                            projects.reduce((s, p) => s + p.buildings.length, 0)}
                        </div>
                      </div>
                      <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                        <div className="text-[9.5px] text-bim-ink3">Rooms / Issues</div>
                        <div className="font-bold text-bim-ink">
                          {localDbStats?.roomCount ??
                            projects.reduce(
                              (s, p) => s + p.buildings.reduce((sb, b) => sb + b.rooms.length, 0),
                              0
                            )}{" "}
                          /{" "}
                          {localDbStats?.issueCount ??
                            projects.reduce(
                              (s, p) => s + p.buildings.reduce((sb, b) => sb + b.issues.length, 0),
                              0
                            )}
                        </div>
                      </div>
                      <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                        <div className="text-[9.5px] text-bim-ink3">
                          {isTH ? "โมเดล 3D IFC แคช" : "Cached 3D IFCs"}
                        </div>
                        <div className="font-bold text-bim-ink">{cachedModelCount}</div>
                      </div>
                      <div className="rounded border border-bim-line bg-bim-surface px-2 py-1">
                        <div className="text-[9.5px] text-bim-ink3">
                          {isTH ? "ขนาด Snapshot" : "Snapshot Size"}
                        </div>
                        <div className="font-bold text-bim-ink">
                          {localDbStats
                            ? localDbStats.approxBytes >= 1024 * 1024
                              ? `${(localDbStats.approxBytes / (1024 * 1024)).toFixed(2)} MB`
                              : `${Math.max(1, Math.round(localDbStats.approxBytes / 1024))} KB`
                            : "—"}
                        </div>
                      </div>
                    </div>
                    <div className="text-[10px] text-bim-ink3">
                      {isTH ? "บันทึกล่าสุด:" : "Last Saved:"}{" "}
                      {localDbStats?.savedAtUtc
                        ? new Date(localDbStats.savedAtUtc).toLocaleTimeString()
                        : isTH
                          ? "ยังไม่บันทึก"
                          : "Not yet"}
                    </div>
                    <div className="flex gap-1.5 pt-1">
                      <button
                        type="button"
                        onClick={() => void persistCurrentSnapshotNow()}
                        className="flex-1 rounded border border-bim-brand bg-bim-brandSoft py-1.5 text-[11px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white"
                      >
                        💾 {isTH ? "บันทึกทันที" : "Save Now"}
                      </button>
                      <button
                        type="button"
                        onClick={() => void handleResetLocalDb()}
                        className="flex-1 rounded border border-bim-danger/40 bg-bim-dangerSoft py-1.5 text-[11px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                      >
                        ↺ {isTH ? "รีเซ็ต Demo" : "Reset Demo"}
                      </button>
                    </div>
                  </div>
                </div>
              )}
            </div>
          )}
          <button
            type="button"
            onClick={() => setLang(isTH ? "en" : "th")}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>

          {authUser && (
            <div className="relative">
              <button
                type="button"
                onClick={() => setUserMenuOpen((v) => !v)}
                className="flex h-8 items-center gap-1.5 rounded-full border border-bim-lineStrong bg-bim-surfaceAlt pl-1 pr-2.5 text-xs hover:border-bim-brand hover:bg-bim-brandSoft"
              >
                <span className="flex h-6 w-6 items-center justify-center rounded-full bg-bim-brand text-[10px] font-bold text-white">
                  {getInitials(authUser.displayName || authUser.email)}
                </span>
                <span className="hidden max-w-[110px] truncate font-bold text-bim-ink sm:inline">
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
                    : userRoleByProject[activeProject.id] ?? "Member"}
                </span>
              </button>

              {userMenuOpen && (
                <div className="absolute right-0 top-9 z-40 w-60 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-lg">
                  <div className="border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
                    <div className="truncate text-xs font-bold text-bim-ink">{authUser.displayName}</div>
                    <div className="truncate text-[10.5px] text-bim-ink2">{authUser.email}</div>
                    <div className="mt-1 flex flex-wrap gap-1">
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
                  {effectiveCanManageMembers && (
                    <button
                      type="button"
                      onClick={() => {
                        setUserMenuOpen(false);
                        setMembersModalProjectId(activeProject.id);
                        setMembersModalOpen(true);
                      }}
                      className="flex w-full items-center px-3 py-2 text-left text-xs font-medium text-bim-ink hover:bg-bim-brandSoft hover:text-bim-brandDark"
                    >
                      👥 {isTH ? "จัดการสมาชิก & สิทธิ์" : "Manage Members & Permissions"}
                    </button>
                  )}
                  {!isReadOnly && !supabaseReady && (
                    <button
                      type="button"
                      onClick={() => void handleResetLocalDb()}
                      className="flex w-full items-center px-3 py-2 text-left text-xs font-medium text-bim-warn hover:bg-bim-warnSoft"
                    >
                      ↺ {isTH ? "รีเซ็ตข้อมูล Demo (IndexedDB)" : "Reset Local DB (Demo)"}
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => void handleSignOut()}
                    className="flex w-full items-center px-3 py-2 text-left text-xs font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                  >
                    🚪 {isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch Account"}
                  </button>
                </div>
              )}
            </div>
          )}
        </div>
      </header>

      {/* MAIN BODY BY NAVIGATION LEVEL */}
      <div className="flex flex-1 flex-col overflow-y-auto p-3 lg:overflow-hidden">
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
        <div className="min-h-0 flex-1">
        {effectiveLevel === "hub" && (
          <ProjectHubPanel
            lang={lang}
            isReadOnly={isReadOnly}
            canCreateProject={effectiveCanCreateProject}
            userRoleByProject={userRoleByProject}
            projects={accessibleProjects}
            activeProjectId={activeProject.id}
            onSelectProject={(projId) => {
              setActiveProjectId(projId);
              const proj = accessibleProjects.find((p) => p.id === projId);
              setActiveBuildingId(proj?.buildings[0]?.id ?? "");
              setViewLevel("buildings");
            }}
            onCreateProject={handleCreateProject}
            onUpdateProject={(projId, patch) => updateProject(projId, (p) => ({ ...p, ...patch }))}
            onDeleteProject={handleDeleteProject}
            onOpenMembers={(projId) => {
              setMembersModalProjectId(projId);
              setMembersModalOpen(true);
            }}
            onImportBimsync={(e) => handleImportBimsync(e)}
            onImportGasJson={(e) => handleImportGasJson(e)}
          />
        )}

        {effectiveLevel === "buildings" && (
          <BuildingSelectorPanel
            lang={lang}
            isReadOnly={isReadOnly || !effectiveCanManageBuildings}
            project={activeProject}
            activeBuildingId={activeBuildingId}
            onBackToHub={() => setViewLevel("hub")}
            onOpenWorkspace={(bldId, nextTab) => switchToBuilding(activeProject.id, bldId, nextTab)}
            onAddBuilding={handleAddBuilding}
            onUpdateBuilding={(projId, bldId, patch) =>
              updateBuilding(projId, bldId, (b) => ({ ...b, ...patch }))
            }
            onDeleteBuilding={handleDeleteBuilding}
            onImportBimsync={handleImportBimsync}
            onImportGasJson={handleImportGasJson}
            onExportBimsync={(projId, bldId) => handleExportBimsync(projId, bldId)}
            onCopyShareLink={(projId, bldId) => handleCopyShareLink(projId, bldId)}
          />
        )}

        {effectiveLevel === "workspace" && activeBuilding && (wsTab === "plan2d" || wsTab === "view3d") && (
          <div className="grid grid-cols-1 gap-3 lg:h-full lg:grid-cols-[270px_minmax(0,1fr)_410px]">
            {/* LEFT: ISSUE LIST PANEL */}
            <aside className="flex max-h-[420px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full lg:max-h-none">
              <div className="border-b border-bim-line bg-bim-surfaceAlt p-2.5">
                <div className="mb-1.5 flex items-center justify-between text-xs font-bold text-bim-ink">
                  <span>
                    {isTH ? `รายการประเด็น (${visibleIssues.length})` : `Issues (${visibleIssues.length})`}
                  </span>
                  <span className="max-w-[110px] truncate rounded-full bg-bim-brandSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-brandDark">
                    {activeBuilding.buildingCode}
                  </span>
                </div>
                <input
                  type="text"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder={isTH ? "ค้นหา ID, หัวข้อ, ผู้รับผิดชอบ..." : "Search ID, title, assignee..."}
                  className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                />
                <div className="mt-1.5 flex flex-wrap gap-1">
                  {(["ALL", "Open", "InProgress", "InReview", "Closed"] as const).map((st) => (
                    <button
                      key={st}
                      type="button"
                      onClick={() => setStatusFilter(st)}
                      className={`rounded-full border px-2 py-0.5 text-[9.5px] font-bold ${
                        statusFilter === st
                          ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                          : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                      }`}
                    >
                      {st === "ALL" ? (isTH ? "ทั้งหมด" : "All") : st}
                    </button>
                  ))}
                </div>
              </div>

              <div className="flex-1 divide-y divide-bim-line overflow-y-auto">
                {visibleIssues.length === 0 ? (
                  <div className="p-4 text-center text-xs text-bim-ink3">
                    {isTH ? "ยังไม่มีประเด็น Clash ในอาคารนี้" : "No issues in this building"}
                  </div>
                ) : (
                  visibleIssues.map((iss) => {
                    const isSel = iss.id === selectedIssue?.id;
                    return (
                      <button
                        key={iss.id}
                        type="button"
                        onClick={() => {
                          setSelectedIssueId(iss.id);
                          if (iss.roomId) setSelectedRoomId(iss.roomId);
                          setDrawerMode("issue");
                        }}
                        className={`flex w-full flex-col gap-1 px-2.5 py-2 text-left transition-colors ${
                          isSel ? "bg-bim-brandSoft/55 ring-1 ring-inset ring-bim-brand/40" : "hover:bg-bim-surfaceAlt"
                        }`}
                      >
                        <div className="flex items-center justify-between gap-1.5">
                          <span className="text-[11px] font-bold text-bim-brandDark">
                            {iss.displayId || iss.id.slice(0, 8)}
                          </span>
                          <span
                            className={`rounded-full px-1.5 py-0.5 text-[9.5px] font-bold ${
                              STATUS_BADGE[iss.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                            }`}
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

            {/* CENTER PANEL: 2D ROOM PLANNER OR 3D TRACK A */}
            {wsTab === "plan2d" ? (
              <RoomPlannerCanvas
                lang={lang}
                isReadOnly={effectiveReadOnly}
                isImported={isImported}
                activeFloor={activeFloor}
                rooms={floorRooms}
                issues={visibleIssues}
                selectedRoomId={selectedRoom?.id ?? ""}
                selectedIssueId={selectedIssue?.id ?? ""}
                onlyOpenPins={onlyOpenPins}
                uploadedPlanUrl={activeFloor?.planImageUrl ?? uploadedPlanUrl}
                planOpacity={planOpacity}
                lastModelName={lastSync?.sourceModelName}
                ifcGridAxes={activeBuilding.ifcGridAxes ?? DEFAULT_DEMO_GRID_AXES}
                canUndo={canUndoFloor}
                canRedo={canRedoFloor}
                multiPartTargetRoomId={multiPartTargetRoomId}
                onToggleOpenPins={() => setOnlyOpenPins(!onlyOpenPins)}
                onUploadPlanImage={handleUploadPlanImage}
                onClearPlanImage={() =>
                  updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
                    ...b,
                    uploadedPlanUrl: null,
                    floors: activeFloor
                      ? b.floors.map((f) => (f.id === activeFloor.id ? { ...f, planImageUrl: null } : f))
                      : b.floors,
                  }))
                }
                onChangePlanOpacity={setPlanOpacity}
                onSelectRoom={(rmId) => {
                  setSelectedRoomId(rmId);
                  setDrawerMode("room");
                }}
                onSelectIssue={(issId, rmId) => {
                  setSelectedIssueId(issId);
                  if (rmId) setSelectedRoomId(rmId);
                  setDrawerMode("issue");
                }}
                onUpdateRoomPolygons={handleUpdateRoomPolygons}
                onAddRoom={handleAddRoom}
                onFinishAddRoomPart={handleFinishAddRoomPart}
                onCancelMultiPart={() => setMultiPartTargetRoomId(null)}
                onUpdateFloorScale={handleUpdateFloorScale}
                onClearFloorScale={handleClearFloorScale}
                onUndo={handleUndoFloor}
                onRedo={handleRedoFloor}
                onSortRooms={handleSortRooms}
                onExportCsv={handleExportRoomsCsv}
                onAddFloor={handleAddFloor}
                onRenameFloor={handleRenameFloor}
                onDeleteFloor={handleDeleteFloor}
                onOpen3dView={() => setWsTab("view3d")}
                onCut3dByRoom={(rmId) => {
                  setActiveRoomCutId(rmId);
                  setWsTab("view3d");
                }}
              />
            ) : (
              <TrackAViewport
                key={activeBuilding.id}
                lang={lang}
                isReadOnly={effectiveReadOnly}
                issues={visibleIssues}
                selectedIssue={selectedIssue}
                selectedRoom={selectedRoom}
                activeRoomCutId={activeRoomCutId}
                originOffset={originOffset}
                federatedModels={federatedModels}
                ifcGridAxes={activeBuilding.ifcGridAxes ?? DEFAULT_DEMO_GRID_AXES}
                ifcStoreys={activeBuilding.ifcStoreys ?? DEFAULT_DEMO_STOREYS}
                onChangeOriginOffset={(next) =>
                  updateBuilding(activeProject.id, activeBuilding.id, (b) => ({ ...b, originOffset: next }))
                }
                onRegisterModel={handleRegisterModel}
                onToggleModelVisible={(id) =>
                  updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
                    ...b,
                    federatedModels: b.federatedModels.map((m) =>
                      m.id === id ? { ...m, visible: !m.visible } : m
                    ),
                  }))
                }
                onIfcMetadataExtracted={handleIfcMetadataExtracted}
                onGenerate2dPlanFrom3d={handleGenerate2dPlanFrom3d}
                onSelectIssue={(issId) => {
                  setSelectedIssueId(issId);
                  setDrawerMode("issue");
                }}
                onCaptureAfter={(dataUrl) => {
                  if (selectedIssue) handleAttachAfter(selectedIssue.id, dataUrl);
                }}
              />
            )}

            {/* RIGHT DRAWER */}
            <aside className="flex flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full">
              <div className="flex shrink-0 border-b border-bim-line bg-bim-surfaceAlt">
                <button
                  type="button"
                  onClick={() => setDrawerMode("issue")}
                  className={`flex-1 border-b-2 py-2.5 text-xs font-bold ${
                    drawerMode === "issue"
                      ? "border-bim-brand bg-bim-surface text-bim-brandDark"
                      : "border-transparent text-bim-ink2"
                  }`}
                >
                  📌 {isTH ? "รายละเอียด Issue" : "Issue Detail"} ({selectedIssue?.displayId || "—"})
                </button>
                <button
                  type="button"
                  onClick={() => setDrawerMode("room")}
                  className={`flex-1 border-b-2 py-2.5 text-xs font-bold ${
                    drawerMode === "room"
                      ? "border-bim-brand bg-bim-surface text-bim-brandDark"
                      : "border-transparent text-bim-ink2"
                  }`}
                >
                  🏠 {isTH ? "ห้อง & Checklist" : "Room & Checklist"} ({selectedRoom?.code ?? "—"})
                </button>
              </div>

              <div className="flex-1 space-y-3 overflow-y-auto p-3">
                {drawerMode === "issue" && selectedIssue ? (
                  <>
                    <div>
                      <div className="mb-1 flex flex-wrap items-center justify-between gap-1.5">
                        <div className="flex items-center gap-1.5">
                          <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                            {selectedIssue.displayId}
                          </span>
                          {selectedIssue.roomId && (
                            <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                              🏠 {selectedIssue.roomId.toUpperCase()}
                            </span>
                          )}
                          {selectedIssue.level && (
                            <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                              📐 {selectedIssue.level}
                            </span>
                          )}
                        </div>
                        <span
                          className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                            STATUS_BADGE[selectedIssue.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                          }`}
                        >
                          {selectedIssue.status}
                        </span>
                      </div>
                      <div className="text-sm font-bold text-bim-ink">{selectedIssue.title}</div>
                      {selectedIssue.description && (
                        <div className="mt-1 rounded bg-bim-surfaceAlt px-2 py-1.5 text-[11px] text-bim-ink2">
                          {selectedIssue.description}
                        </div>
                      )}
                      <div className="mt-1 text-[11px] text-bim-ink2">
                        <b>Assignee:</b> {selectedIssue.assignee || "Unassigned"} ·{" "}
                        <b>Watchers:</b> {selectedIssue.watchers.join(", ") || "—"}
                      </div>
                      {selectedIssue.elementRefs.length > 0 && (
                        <div className="mt-1.5 flex flex-wrap gap-1">
                          {selectedIssue.elementRefs.map((el, i) => (
                            <span
                              key={i}
                              className="max-w-full truncate rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info"
                            >
                              #{el.elementId} {el.model}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>

                    <BeforeAfterWipe
                      key={selectedIssue.id}
                      issueTitle={selectedIssue.title}
                      images={selectedIssue.images}
                      canClose={!effectiveReadOnly && selectedIssue.status !== "Closed"}
                      isDemo={!isImported}
                      onAttachAfter={(url) => !effectiveReadOnly && handleAttachAfter(selectedIssue.id, url)}
                      onApproveClose={() => !effectiveReadOnly && handleApproveClose(selectedIssue.id)}
                      lang={lang}
                    />

                    <ActivityTimeline
                      entries={selectedIssue.timeline}
                      lang={lang}
                      onPostComment={(txt) => !effectiveReadOnly && handlePostComment(selectedIssue.id, txt)}
                    />
                  </>
                ) : selectedRoom ? (
                  <>
                    {/* ROOM HEADER + STATUS & VERIFICATION BADGES */}
                    <div>
                      <div className="mb-1.5 flex items-center justify-between gap-2">
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          {selectedRoom.code} · {selectedRoom.zone}
                        </span>
                        {(() => {
                          const ru = computeEffectiveRoomStatus(selectedRoom, issues);
                          const readyToClear = RoomCore.canClear({
                            ...selectedRoom,
                            checkItems: selectedRoom.checkItems.map((c) => ({
                              ...c,
                              note: c.note ?? "",
                              evidence: c.evidence ?? "",
                            })),
                          });
                          return (
                            <div className="flex flex-wrap items-center gap-1">
                              <span
                                className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                  STATUS_BADGE[ru.effectiveStatus] ?? "bg-bim-neutralSoft text-bim-ink2"
                                }`}
                              >
                                {ru.effectiveStatus} {ru.openCount > 0 ? `(${ru.openCount} Open)` : "✓"}
                              </span>
                              <span
                                className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                  readyToClear ? "bg-bim-successSoft text-bim-success" : "bg-bim-neutralSoft text-bim-ink3"
                                }`}
                              >
                                {readyToClear ? "Clearance Gate ✓" : "Checklist Pending"}
                              </span>
                            </div>
                          );
                        })()}
                      </div>
                      <div className="text-sm font-bold text-bim-ink">{selectedRoom.roomName}</div>
                      <div className="mt-0.5 text-[11px] text-bim-ink2">
                        Area: {selectedRoom.areaSqm != null ? `${selectedRoom.areaSqm} m²` : "—"}
                        {selectedRoom.area && typeof selectedRoom.area.manualSqm === "number"
                          ? isTH
                            ? " (กำหนดเอง)"
                            : " (manual)"
                          : ""}
                        {" · "}Grid: {selectedRoom.gridLine || "—"}
                        {selectedRoom.phase ? ` · ${selectedRoom.phase}` : ""}
                      </div>
                    </div>

                    {/* ROOM INSPECTOR EDITOR */}
                    <div className="space-y-2 rounded-md border border-bim-line bg-bim-surfaceAlt p-2.5 text-xs">
                      <div className="flex items-center justify-between">
                        <span className="text-[10px] font-bold uppercase text-bim-ink3">
                          {isTH ? "แก้ไขข้อมูลห้อง (Room Inspector)" : "Room Inspector"}
                        </span>
                        <div className="flex items-center gap-1">
                          <button
                            type="button"
                            disabled={effectiveReadOnly}
                            onClick={() => {
                              const nextVerified = selectedRoom.review?.status === "verified" ? "unreviewed" : "verified";
                              handleUpdateRoomMeta(selectedRoom.id, {
                                review: {
                                  ...(selectedRoom.review ?? {}),
                                  status: nextVerified,
                                  reviewedAt: new Date().toISOString(),
                                },
                              });
                            }}
                            className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
                              selectedRoom.review?.status === "verified"
                                ? "border-bim-success bg-bim-successSoft text-bim-success"
                                : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand"
                            } disabled:opacity-50`}
                          >
                            {selectedRoom.review?.status === "verified"
                              ? isTH
                                ? "✓ ยืนยันขอบเขตแล้ว"
                                : "✓ Verified"
                              : isTH
                                ? "ยืนยันขอบเขต"
                                : "Verify Boundary"}
                          </button>
                        </div>
                      </div>

                      <div className="grid grid-cols-2 gap-1.5">
                        <label className="block">
                          <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">
                            {isTH ? "รหัสห้อง (Code)" : "Code"}
                          </span>
                          <input
                            type="text"
                            disabled={effectiveReadOnly}
                            value={selectedRoom.code}
                            onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { code: e.target.value })}
                            className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink disabled:bg-bim-surfaceAlt"
                          />
                        </label>
                        <label className="block">
                          <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">Zone</span>
                          <input
                            type="text"
                            disabled={effectiveReadOnly}
                            value={selectedRoom.zone}
                            onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { zone: e.target.value })}
                            className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink disabled:bg-bim-surfaceAlt"
                          />
                        </label>
                      </div>

                      <label className="block">
                        <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">
                          {isTH ? "ชื่อห้อง (Room Name)" : "Room Name"}
                        </span>
                        <input
                          type="text"
                          disabled={effectiveReadOnly}
                          value={selectedRoom.roomName}
                          onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { roomName: e.target.value })}
                          className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink disabled:bg-bim-surfaceAlt"
                        />
                      </label>

                      <div className="grid grid-cols-3 gap-1.5">
                        <label className="block">
                          <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">Grid Line</span>
                          <input
                            type="text"
                            disabled={effectiveReadOnly}
                            value={selectedRoom.gridLine ?? ""}
                            placeholder="A-C / 2-4"
                            onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { gridLine: e.target.value })}
                            className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink disabled:bg-bim-surfaceAlt"
                          />
                        </label>
                        <label className="block">
                          <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">Phase</span>
                          <input
                            type="text"
                            disabled={effectiveReadOnly}
                            value={selectedRoom.phase ?? ""}
                            placeholder="Phase 1"
                            onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { phase: e.target.value })}
                            className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink disabled:bg-bim-surfaceAlt"
                          />
                        </label>
                        <label className="block">
                          <span className="mb-0.5 block text-[10px] font-semibold text-bim-ink3">
                            {isTH ? "สถานะห้อง" : "Status"}
                          </span>
                          <select
                            disabled={effectiveReadOnly}
                            value={selectedRoom.manualStatus}
                            onChange={(e) =>
                              handleUpdateRoomMeta(
                                selectedRoom.id,
                                { manualStatus: e.target.value as RoomModel["manualStatus"] },
                                true
                              )
                            }
                            className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold text-bim-ink disabled:bg-bim-surfaceAlt"
                          >
                            <option value="Pending">Pending</option>
                            <option value="In Review">In Review</option>
                            <option value="Hold">Hold</option>
                            <option value="Cleared">Cleared</option>
                          </select>
                        </label>
                      </div>

                      {/* Color Picker + Presets */}
                      <div>
                        <span className="mb-1 block text-[10px] font-semibold text-bim-ink3">
                          {isTH ? "สีห้อง (Color)" : "Room Color"}
                        </span>
                        <div className="flex flex-wrap items-center gap-1.5">
                          <input
                            type="color"
                            disabled={effectiveReadOnly}
                            value={selectedRoom.color || "#0F6CBD"}
                            onChange={(e) => handleUpdateRoomMeta(selectedRoom.id, { color: e.target.value })}
                            className="h-6 w-8 cursor-pointer rounded border border-bim-lineStrong bg-bim-surface p-0.5 disabled:opacity-50"
                          />
                          {["#0F6CBD", "#15803D", "#B45309", "#B42318", "#0E7490", "#7C3AED", "#475569"].map(
                            (clr) => (
                              <button
                                key={clr}
                                type="button"
                                disabled={effectiveReadOnly}
                                onClick={() => handleUpdateRoomMeta(selectedRoom.id, { color: clr }, true)}
                                title={clr}
                                className={`h-5 w-5 rounded-full border ${
                                  selectedRoom.color?.toLowerCase() === clr.toLowerCase()
                                    ? "scale-110 border-bim-ink ring-2 ring-bim-brandSoft"
                                    : "border-bim-lineStrong"
                                } disabled:opacity-50`}
                                style={{ backgroundColor: clr }}
                              />
                            )
                          )}
                        </div>
                      </div>

                      {/* Manual Area Override */}
                      <div>
                        <span className="mb-1 block text-[10px] font-semibold text-bim-ink3">
                          {isTH ? "พื้นที่ห้อง (ตร.ม. — กำหนดเอง/อัตโนมัติ)" : "Area Override (m²)"}
                        </span>
                        <div className="flex items-center gap-1">
                          <input
                            type="number"
                            step="0.01"
                            min="0"
                            disabled={effectiveReadOnly}
                            value={manualAreaInput}
                            onChange={(e) => setManualAreaInput(e.target.value)}
                            placeholder={selectedRoom.areaSqm != null ? String(selectedRoom.areaSqm) : "Auto"}
                            className="h-7 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink disabled:bg-bim-surfaceAlt"
                          />
                          <button
                            type="button"
                            disabled={effectiveReadOnly}
                            onClick={() => handleApplyManualArea(selectedRoom.id)}
                            className="h-7 rounded border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white disabled:opacity-50"
                          >
                            {isTH ? "ตั้งค่า" : "Apply"}
                          </button>
                          <button
                            type="button"
                            disabled={effectiveReadOnly}
                            onClick={() => {
                              setManualAreaInput("");
                              handleApplyManualArea(selectedRoom.id, "");
                            }}
                            className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] text-bim-ink2 hover:border-bim-brand disabled:opacity-50"
                          >
                            Auto
                          </button>
                        </div>
                      </div>

                      {/* Multi-part Polygon Controls + Delete Room */}
                      <div className="border-t border-bim-line pt-2">
                        <div className="mb-1 flex items-center justify-between">
                          <span className="text-[10px] font-semibold text-bim-ink3">
                            {isTH
                              ? `รูปหลายส่วน (${selectedRoom.polygons?.length ?? 1} ส่วน)`
                              : `Polygon Parts (${selectedRoom.polygons?.length ?? 1})`}
                          </span>
                          {!effectiveReadOnly && (
                            <button
                              type="button"
                              onClick={() => {
                                if (multiPartTargetRoomId === selectedRoom.id) {
                                  setMultiPartTargetRoomId(null);
                                } else {
                                  setMultiPartTargetRoomId(selectedRoom.id);
                                  setWsTab("plan2d");
                                }
                              }}
                              className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
                                multiPartTargetRoomId === selectedRoom.id
                                  ? "border-bim-warn bg-bim-warnSoft text-bim-warn"
                                  : "border-bim-brand bg-bim-surface text-bim-brandDark hover:bg-bim-brandSoft"
                              }`}
                            >
                              {multiPartTargetRoomId === selectedRoom.id
                                ? isTH
                                  ? "✕ ยกเลิกวาดส่วนเพิ่ม"
                                  : "✕ Cancel Part"
                                : isTH
                                  ? "+ เพิ่มส่วน"
                                  : "+ Add Part"}
                            </button>
                          )}
                        </div>
                        <div className="flex flex-wrap gap-1">
                          {(selectedRoom.polygons ?? []).map((ptList, idx) => (
                            <span
                              key={idx}
                              className="inline-flex items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10px] text-bim-ink2"
                            >
                              Part {idx + 1} ({ptList.length}pt)
                              {!effectiveReadOnly && (selectedRoom.polygons?.length ?? 0) > 1 && (
                                <button
                                  type="button"
                                  onClick={() => handleRemoveRoomPart(selectedRoom.id, idx)}
                                  className="font-bold text-bim-danger hover:underline"
                                  title={isTH ? "ลบส่วนนี้" : "Remove part"}
                                >
                                  ×
                                </button>
                              )}
                            </span>
                          ))}
                        </div>
                        {!effectiveReadOnly && (
                          <div className="mt-2 flex justify-end">
                            <button
                              type="button"
                              onClick={() => handleDeleteRoom(selectedRoom.id)}
                              className="rounded border border-bim-danger/40 bg-bim-dangerSoft px-2.5 py-1 text-[10.5px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                            >
                              {isTH ? "🗑 ลบห้องนี้" : "🗑 Delete Room"}
                            </button>
                          </div>
                        )}
                      </div>
                    </div>

                    {/* LINKED BIM ISSUES */}
                    <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-2.5">
                      <div className="mb-2 text-[10px] font-bold uppercase text-bim-ink3">
                        {isTH ? "BIM Issues ในห้องนี้ (Auto-Link)" : "Linked BIM Issues"}
                      </div>
                      <div className="space-y-1.5">
                        {issues
                          .filter((i) => i.roomId === selectedRoom.id)
                          .map((ri) => (
                            <button
                              key={ri.id}
                              type="button"
                              onClick={() => {
                                setSelectedIssueId(ri.id);
                                setDrawerMode("issue");
                              }}
                              className="flex w-full items-center justify-between rounded border border-bim-line bg-bim-surface px-2.5 py-2 text-left hover:border-bim-brand"
                            >
                              <div className="min-w-0 pr-2">
                                <div className="truncate text-xs font-bold text-bim-ink">
                                  {ri.displayId} · {ri.title}
                                </div>
                                <div className="text-[10.5px] text-bim-ink2">{ri.assignee || "Unassigned"}</div>
                              </div>
                              <span
                                className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                  STATUS_BADGE[ri.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                                }`}
                              >
                                {ri.status}
                              </span>
                            </button>
                          ))}
                      </div>
                    </div>

                    {/* 5-FIELD INSPECTION CHECKLIST CARDS */}
                    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
                      <div className="mb-2 flex items-center justify-between text-[10px] font-bold uppercase text-bim-ink3">
                        <span>Inspection Checklist ({selectedRoom.checkItems.length})</span>
                        <span>{isTH ? "คลิกสถานะเพื่อสลับ" : "Click status to cycle"}</span>
                      </div>
                      <div className="space-y-2">
                        {selectedRoom.checkItems.map((chk) => (
                          <div
                            key={chk.id}
                            className="space-y-1.5 rounded border border-bim-line bg-bim-surfaceAlt p-2 text-xs"
                          >
                            <div className="flex items-center justify-between gap-1.5">
                              <button
                                type="button"
                                disabled={effectiveReadOnly}
                                onClick={() => handleCycleCheckStatus(selectedRoom.id, chk.id)}
                                className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                  chk.status === "Passed"
                                    ? "bg-bim-successSoft text-bim-success"
                                    : chk.status === "Issue"
                                      ? "bg-bim-dangerSoft text-bim-danger"
                                      : chk.status === "NA"
                                        ? "bg-bim-neutralSoft text-bim-ink3"
                                        : "bg-bim-warnSoft text-bim-warn"
                                }`}
                              >
                                {chk.status}
                              </button>
                              <input
                                type="text"
                                disabled={effectiveReadOnly}
                                value={chk.text}
                                onChange={(e) =>
                                  handleUpdateCheckItem(selectedRoom.id, chk.id, { text: e.target.value })
                                }
                                className="h-6 min-w-0 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-xs font-semibold text-bim-ink disabled:bg-bim-surfaceAlt"
                              />
                              {!effectiveReadOnly && (
                                <button
                                  type="button"
                                  onClick={() => handleDeleteCheckItem(selectedRoom.id, chk.id)}
                                  className="shrink-0 rounded px-1.5 py-0.5 text-[11px] font-bold text-bim-danger hover:bg-bim-dangerSoft"
                                  title={isTH ? "ลบหัวข้อตรวจ" : "Delete item"}
                                >
                                  ×
                                </button>
                              )}
                            </div>
                            <div className="grid grid-cols-2 gap-1">
                              <input
                                type="text"
                                disabled={effectiveReadOnly}
                                value={chk.assignee ?? ""}
                                placeholder={isTH ? "ผู้รับผิดชอบ" : "Assignee"}
                                onChange={(e) =>
                                  handleUpdateCheckItem(selectedRoom.id, chk.id, { assignee: e.target.value })
                                }
                                className="h-6 rounded border border-bim-line bg-bim-surface px-1.5 text-[11px] text-bim-ink2 disabled:bg-bim-surfaceAlt"
                              />
                              <input
                                type="date"
                                disabled={effectiveReadOnly}
                                value={chk.dueDate ?? ""}
                                onChange={(e) =>
                                  handleUpdateCheckItem(selectedRoom.id, chk.id, { dueDate: e.target.value })
                                }
                                className="h-6 rounded border border-bim-line bg-bim-surface px-1.5 text-[11px] text-bim-ink2 disabled:bg-bim-surfaceAlt"
                              />
                            </div>
                            <div className="grid grid-cols-2 gap-1">
                              <input
                                type="text"
                                disabled={effectiveReadOnly}
                                value={chk.note ?? ""}
                                placeholder={isTH ? "หมายเหตุ (Note)" : "Note"}
                                onChange={(e) =>
                                  handleUpdateCheckItem(selectedRoom.id, chk.id, { note: e.target.value })
                                }
                                className="h-6 rounded border border-bim-line bg-bim-surface px-1.5 text-[11px] text-bim-ink2 disabled:bg-bim-surfaceAlt"
                              />
                              <input
                                type="text"
                                disabled={effectiveReadOnly}
                                value={chk.evidence ?? ""}
                                placeholder={isTH ? "หลักฐาน / อ้างอิง" : "Evidence / Ref"}
                                onChange={(e) =>
                                  handleUpdateCheckItem(selectedRoom.id, chk.id, { evidence: e.target.value })
                                }
                                className="h-6 rounded border border-bim-line bg-bim-surface px-1.5 text-[11px] text-bim-ink2 disabled:bg-bim-surfaceAlt"
                              />
                            </div>
                          </div>
                        ))}
                      </div>
                      {!effectiveReadOnly && (
                        <div className="mt-2 flex gap-1.5">
                          <input
                            type="text"
                            value={newCheckText}
                            onChange={(e) => setNewCheckText(e.target.value)}
                            placeholder={isTH ? "เพิ่มหัวข้อตรวจ..." : "Add checklist item..."}
                            className="h-7 flex-1 rounded border border-bim-lineStrong px-2 text-xs"
                          />
                          <button
                            type="button"
                            onClick={() => handleAddCheckItem(selectedRoom.id)}
                            className="h-7 rounded bg-bim-brand px-2.5 text-xs font-semibold text-white"
                          >
                            + Add
                          </button>
                        </div>
                      )}
                    </div>
                  </>
                ) : (
                  <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-4 text-center text-xs text-bim-ink2">
                    <div className="mb-1 text-base">🏠</div>
                    <div className="font-bold text-bim-ink">
                      {isTH ? "ยังไม่มีข้อมูลห้องในอาคารนี้" : "No rooms in this building yet"}
                    </div>
                    <p className="mt-1 text-[11px] text-bim-ink3">
                      {isTH
                        ? "คุณสามารถกด '+ วาดห้อง' บนแปลน 2D หรือใช้ '🤖 AI ตรวจแปลน' เพิ่มห้องเข้าอาคารนี้ได้เลย"
                        : "Use '+ Draw Room' on the 2D Planner or 'AI Floor Scan' to add rooms to this building."}
                    </p>
                  </div>
                )}
              </div>
            </aside>
          </div>
        )}

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "schedule" && (
          <ModelingSchedulePanel
            lang={lang}
            isReadOnly={effectiveReadOnly}
            rooms={rooms}
            onUpdateRoomSchedule={(roomId, patch) =>
              updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
                ...b,
                rooms: b.rooms.map((r) =>
                  r.id === roomId ? { ...r, schedule: { ...r.schedule, ...patch } } : r
                ),
              }))
            }
            onOpenRoomInPlan={(rmId) => {
              setSelectedRoomId(rmId);
              setDrawerMode("room");
              setWsTab("plan2d");
            }}
          />
        )}

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "report" && (
          <ClearanceReportPanel
            lang={lang}
            projectCode={`${activeProject.projectCode} / ${activeBuilding.buildingCode}`}
            projectName={`${activeProject.projectName} — ${activeBuilding.buildingName}`}
            rooms={rooms}
            issues={visibleIssues}
            onInspectIssue={(issId) => {
              setSelectedIssueId(issId);
              setDrawerMode("issue");
              setWsTab("plan2d");
            }}
          />
        )}

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "sync" && (
          <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
            <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? "Two-Way Sync (.bimsync) & GAS Room Planner Import" : "Two-Way .bimsync & GAS JSON Import"}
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
          </div>
        )}
        </div>
      </div>

      {authUser && membersModalOpen && (
        <ProjectMembersModal
          lang={lang}
          isOpen={membersModalOpen}
          onClose={() => setMembersModalOpen(false)}
          currentUser={authUser}
          project={projects.find((p) => p.id === membersModalProjectId) ?? activeProject}
          members={projectMembers}
          superAdminEmails={superAdminEmails}
          shareLinks={shareLinks}
          onInviteMember={handleInviteMember}
          onChangeMemberRole={handleChangeMemberRole}
          onRemoveMember={handleRemoveMember}
          onAddSuperAdmin={handleAddSuperAdmin}
          onRemoveSuperAdmin={handleRemoveSuperAdmin}
          onCreateShareLink={handleCreateGuestShareLink}
          onRevokeShareLink={handleRevokeGuestShareLink}
        />
      )}
    </div>
  );
}
