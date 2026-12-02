"use client";

import dynamic from "next/dynamic";
import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { DEMO_FLOORS, DEMO_ISSUES, DEMO_PROJECT, DEMO_TEAM } from "@/lib/demo-data";
import { DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import { exportBimsyncArchive } from "@/lib/bimsync-exporter";
import { parseBimsyncArchive, type ParsedBimsyncPackage } from "@/lib/bimsync-parser";
import { clearAllCachedFrags, listCachedFrags } from "@/lib/frag-cache";
import { DEFAULT_DEMO_GRID_AXES, DEFAULT_DEMO_STOREYS } from "@/lib/ifc-grid-plan";
import type { IfcPreflightResult } from "@/lib/ifc-preflight";
import { evaluateWizardGates } from "@/lib/setup-wizard-logic";
import {
  buildWorkspaceSnapshot,
  clearWorkspaceSnapshot,
  computeSnapshotStats,
  loadWorkspaceSnapshot,
  saveWorkspaceSnapshot,
  type LocalDbStats,
} from "@/lib/local-db";
import type {
  BimIssueModel,
  BuildingWorkspace,
  FederatedModelEntry,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  IssueStatus,
  ProjectWorkspace,
  WorkspaceTabId,
} from "@/lib/types";
import { ActivityTimeline } from "./ActivityTimeline";
import { AuthSignInScreen } from "./AuthSignInScreen";
import { BeforeAfterWipe } from "./BeforeAfterWipe";
import { BuildingSelectorPanel } from "./BuildingSelectorPanel";
import { ClearanceReportPanel } from "./ClearanceReportPanel";
import { GuidedSetupWizard } from "./GuidedSetupWizard";
import { ProjectHubPanel } from "./ProjectHubPanel";
import { ProjectMembersModal } from "./ProjectMembersModal";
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
          rooms: [],
          issues: DEMO_ISSUES,
          federatedModels: DEFAULT_FEDERATED,
          originOffset: DEFAULT_ORIGIN_OFFSET,
          uploadedPlanUrl: null,
          lastSync: null,
          isImportedCoordinateMode: false,
          setupState: {
            coordinateMode: "Shared",
            floorSourceMode: "manual",
            step1Confirmed: true,
            bimsyncSkipped: false,
            launched: true,
          },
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
  const [wsTab, setWsTab] = useState<WorkspaceTabId>("view3d");

  const [projects, setProjects] = useState<ProjectWorkspace[]>(createInitialProjects);
  const [activeProjectId, setActiveProjectId] = useState<string>(DEMO_PROJECT.id);
  const [activeBuildingId, setActiveBuildingId] = useState<string>("bld-main");

  const [floorId, setFloorId] = useState<string>("__all__");
  const [selectedIssueId, setSelectedIssueId] = useState<string>(DEMO_ISSUES[0].id);

  const [searchQuery, setSearchQuery] = useState("");
  const [statusFilter, setStatusFilter] = useState<"ALL" | IssueStatus>("ALL");
  const [syncError, setSyncError] = useState("");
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
  const issues = activeBuilding?.issues ?? [];
  const federatedModels = activeBuilding?.federatedModels ?? [];
  const originOffset = activeBuilding?.originOffset ?? DEFAULT_ORIGIN_OFFSET;
  const lastSync = activeBuilding?.lastSync ?? null;
  const isImported = Boolean(activeBuilding?.isImportedCoordinateMode || (activeBuilding?.lastSync != null));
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
            const useImportedLevels = Boolean(resolvedBld.isImportedCoordinateMode || resolvedBld.lastSync != null);
            if (useImportedLevels) {
              const validLevels = new Set(resolvedBld.issues.map((i) => i.level?.trim() || "(No Level)"));
              const restoredValid = snap.nav.floorId === "__all__" || validLevels.has(snap.nav.floorId);
              setFloorId(restoredValid ? snap.nav.floorId : "__all__");
            } else {
              const hasFloor =
                snap.nav.floorId === "__all__" ||
                resolvedBld.floors.some((f) => f.id === snap.nav.floorId);
              setFloorId(hasFloor ? snap.nav.floorId : "__all__");
            }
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

          if (pTab === "plan2d" || pTab === "schedule") {
            setWsTab("view3d");
          } else if (pTab && ["setup", "view3d", "report", "sync"].includes(pTab)) {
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
          if (pTab === "plan2d" || pTab === "schedule") {
            setWsTab("view3d");
          } else if (pTab && ["setup", "view3d", "report", "sync"].includes(pTab)) {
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
          selectedRoomId: "",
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
          ? "ต้องการล้างข้อมูลที่บันทึกไว้ใน IndexedDB (โปรเจกต์ Issues และโมเดล 3D IFC) แล้วรีเซ็ตกลับเป็นข้อมูล Demo เริ่มต้นหรือไม่?"
          : "Clear all local IndexedDB workspace data (projects, issues, cached 3D IFCs) and reset to Demo data?"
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
    setActiveProjectId(DEMO_PROJECT.id);
    setActiveBuildingId("bld-main");
    setFloorId("__all__");
    setSelectedIssueId(DEMO_ISSUES[0].id);
    setViewLevel("hub");
    setWsTab("view3d");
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
    nextWsTab: WorkspaceTabId = "view3d",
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
    const gates = evaluateWizardGates(b);
    setActiveProjectId(p.id);
    setActiveBuildingId(b.id);
    setFloorId("__all__");
    setSelectedIssueId(b.issues[0]?.id ?? "");
    setStatusFilter("ALL");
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

  const visibleIssues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return issues.filter((i) => {
      if (floorId === "__all__") {
        // show all issues across levels
      } else if (isImported || importedLevelSet.has(floorId)) {
        const issLevel = i.level?.trim() || "(No Level)";
        if (issLevel !== floorId) return false;
      } else if (i.floorId && i.floorId !== floorId) {
        return false;
      }
      if (statusFilter !== "ALL" && i.status !== statusFilter) return false;
      if (q) {
        const hay = `${i.displayId} ${i.title} ${i.assignee} ${i.level} ${i.location} ${i.elementRefs
          .map((e) => `${e.elementId} ${e.model}`)
          .join(" ")}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [issues, isImported, importedLevelSet, floorId, statusFilter, searchQuery]);

  const selectedIssue = issues.find((i) => i.id === selectedIssueId) ?? visibleIssues[0] ?? issues[0] ?? null;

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
      switchToBuilding(newProjId, newBldId, "view3d", nextProjects);
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Failed to parse .bimsync package.");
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
    const nowMs = Date.now();
    const projId = `prj-${nowMs}`;
    const firstBldId = `bld-${nowMs}`;
    const draftBuilding: BuildingWorkspace = {
      id: firstBldId,
      buildingCode: "BLD-A",
      buildingName: `${input.projectName} — Main`,
      floors: [],
      rooms: [],
      issues: [],
      federatedModels: [],
      originOffset: DEFAULT_ORIGIN_OFFSET,
      uploadedPlanUrl: null,
      lastSync: null,
      isImportedCoordinateMode: false,
      setupState: {
        coordinateMode: "Shared",
        floorSourceMode: "auto_ifc",
        step1Confirmed: false,
        bimsyncSkipped: false,
        launched: false,
      },
    };
    const newProj: ProjectWorkspace = {
      id: projId,
      projectCode: input.projectCode,
      projectName: input.projectName,
      client: input.client,
      status: input.status,
      teamMembers: DEMO_TEAM,
      createdAtUtc: new Date().toISOString(),
      updatedAtUtc: new Date().toISOString(),
      buildings: [draftBuilding],
    };
    const nextProjects = [newProj, ...projects];
    setProjects(nextProjects);
    if (authUser) {
      setProjectMembers((prev) => [
        ...prev,
        {
          id: `pm-${nowMs}`,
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
      switchToBuilding(projId, firstBldId, "setup", nextProjects);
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
      setupState: {
        coordinateMode: "Shared",
        floorSourceMode: "auto_ifc",
        step1Confirmed: false,
        bimsyncSkipped: false,
        launched: false,
      },
    };

    const nextProjects = projects.map((p) =>
      p.id !== projId
        ? p
        : { ...p, updatedAtUtc: new Date().toISOString(), buildings: [...p.buildings, newBld] }
    );
    setProjects(nextProjects);
    if (input.openImmediately) {
      switchToBuilding(projId, bldId, "setup", nextProjects);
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

  const handleWizardUpdateStep1 = (patch: {
    buildingCode: string;
    buildingName: string;
    coordinateMode: "Shared" | "ProjectInternal";
    floorSourceMode: "auto_ifc" | "manual";
    step1Confirmed: boolean;
  }) => {
    if (!activeBuilding || effectiveReadOnly) return;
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
      setupState: {
        coordinateMode: patch.coordinateMode,
        floorSourceMode: patch.floorSourceMode,
        step1Confirmed: patch.step1Confirmed,
        bimsyncSkipped: b.setupState?.bimsyncSkipped ?? false,
        launched: b.setupState?.launched ?? false,
        completedAtUtc: b.setupState?.completedAtUtc,
      },
    }));
  };

  const handleWizardApplyIfcPreflight = (
    res: IfcPreflightResult,
    floorSourceMode: "auto_ifc" | "manual"
  ) => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => {
      const nextModels = [
        ...b.federatedModels.filter((m) => m.sourceKind !== "demo" && m.id !== res.model.id),
        res.model,
      ];

      // Merge grid axes safely by id/tag
      const existingGrids = b.ifcGridAxes ?? [];
      const seenGridTags = new Set(existingGrids.map((g) => `${g.tag}|${g.p1.x},${g.p1.y}`));
      const mergedGrids = [
        ...existingGrids,
        ...res.gridAxes.filter((g) => !seenGridTags.has(`${g.tag}|${g.p1.x},${g.p1.y}`)),
      ];

      // Merge storeys
      const existingStoreys = b.ifcStoreys ?? [];
      const seenStoreyNames = new Set(existingStoreys.map((s) => s.name.toLowerCase()));
      const mergedStoreys = [
        ...existingStoreys,
        ...res.storeys.filter((s) => !seenStoreyNames.has(s.name.toLowerCase())),
      ].sort((a, z) => a.elevationMeters - z.elevationMeters);

      // Union bounds in BIM meters
      let nextBounds = b.ifcBoundsMeters;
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

      // Sync floors safely if floorSourceMode === "auto_ifc"
      let nextFloors = b.floors;
      if (floorSourceMode === "auto_ifc" && mergedStoreys.length > 0) {
        const preservedFloors = b.floors.filter(
          (f) => Boolean(f.planImageUrl) || b.rooms.some((r) => r.floorId === f.id)
        );
        const preservedNames = new Set(preservedFloors.map((f) => f.floorName.toLowerCase()));
        const generatedFromIfc = mergedStoreys
          .filter((st) => !preservedNames.has(st.name.toLowerCase()))
          .map((st, idx) => ({
            id: `fl-${b.id}-ifc-${st.expressId || idx}`,
            buildingId: b.id,
            floorCode:
              st.name
                .replace(/[^A-Za-z0-9ก-ฮ]+/g, "")
                .slice(0, 8)
                .toUpperCase() || `L${String(idx + 1).padStart(2, "0")}`,
            floorName: st.name,
            elevationMeters: st.elevationMeters,
            viewerTrack: "ifc_frag" as const,
            modelAssetName: res.model.name,
          }));
        nextFloors = [...preservedFloors, ...generatedFromIfc];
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
            modelAssetName: res.model.name,
          },
        ];
      }

      return {
        ...b,
        federatedModels: nextModels,
        ifcGridAxes: mergedGrids,
        ifcStoreys: mergedStoreys,
        ifcBoundsMeters: nextBounds,
        ifcMeshCount: (b.ifcMeshCount ?? 0) + res.meshCount,
        ifcUnitLabel: res.unitLabel,
        floors: nextFloors,
      };
    });
  };

  const handleWizardRemoveIfcModels = () => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      federatedModels: [],
      ifcGridAxes: [],
      ifcStoreys: [],
      ifcBoundsMeters: undefined,
      ifcMeshCount: 0,
      ifcUnitLabel: undefined,
    }));
  };

  const handleWizardApplyBimsyncImport = (parsed: ParsedBimsyncPackage) => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      issues: mergeImportedIssues(b.issues, parsed.issues, parsed.deletedIssueIds),
      lastSync: parsed.summary,
      isImportedCoordinateMode: true,
      setupState: {
        coordinateMode: b.setupState?.coordinateMode ?? parsed.summary.coordinateMode,
        floorSourceMode: b.setupState?.floorSourceMode ?? "auto_ifc",
        step1Confirmed: b.setupState?.step1Confirmed ?? true,
        bimsyncSkipped: false,
        launched: b.setupState?.launched ?? false,
        completedAtUtc: b.setupState?.completedAtUtc,
      },
    }));
    if (parsed.teamMembers.length > 0) {
      updateProject(activeProject.id, (p) => ({ ...p, teamMembers: parsed.teamMembers }));
    }
    setFloorId("__all__");
  };

  const handleWizardSetBimsyncSkipped = (skipped: boolean) => {
    if (!activeBuilding || effectiveReadOnly) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      setupState: {
        coordinateMode: b.setupState?.coordinateMode ?? "Shared",
        floorSourceMode: b.setupState?.floorSourceMode ?? "auto_ifc",
        step1Confirmed: b.setupState?.step1Confirmed ?? true,
        bimsyncSkipped: skipped,
        launched: b.setupState?.launched ?? false,
        completedAtUtc: b.setupState?.completedAtUtc,
      },
    }));
  };

  const handleWizardLaunchWorkspace = () => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      isImportedCoordinateMode: b.issues.length > 0,
      setupState: {
        coordinateMode: b.setupState?.coordinateMode ?? "Shared",
        floorSourceMode: b.setupState?.floorSourceMode ?? "auto_ifc",
        step1Confirmed: true,
        bimsyncSkipped: b.setupState?.bimsyncSkipped ?? false,
        launched: true,
        completedAtUtc: new Date().toISOString(),
      },
    }));
    setFloorId("__all__");
    setSelectedIssueId(activeBuilding.issues[0]?.id ?? "");
    setWsTab("view3d");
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
                ["setup", isTH ? "🧭 ตั้งค่าทีละขั้น" : "🧭 Setup Wizard"],
                ["view3d", isTH ? "🧊 โมเดล 3D (.ifc)" : "🧊 3D Track A"],
                ["report", isTH ? "📄 Report" : "📄 Report"],
                ["sync", isTH ? "🔄 ซิงก์" : "🔄 Sync"],
              ] as const
            ).map(([key, label]) => {
              const lockedByWizard =
                key !== "setup" && Boolean(activeBuildingGates && !activeBuildingGates.isWorkspaceUnlocked);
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
                  className={`flex h-8 items-center gap-1 rounded-md border px-2.5 text-xs font-semibold ${
                    wsTab === key
                      ? "border-[#B7D4F5] bg-bim-brandSoft text-bim-brandDark"
                      : lockedByWizard
                        ? "cursor-not-allowed border-transparent text-bim-ink3 opacity-60"
                        : "border-transparent text-bim-ink2 hover:bg-bim-surfaceAlt"
                  }`}
                >
                  <span>{lockedByWizard ? `🔒 ${label}` : label}</span>
                  {key === "setup" && activeBuildingGates && !activeBuildingGates.isWorkspaceUnlocked && (
                    <span className="rounded-full bg-bim-warnSoft px-1.5 py-0.5 text-[9.5px] font-bold text-bim-warn">
                      {activeBuildingGates.maxUnlockedStep}/4
                    </span>
                  )}
                </button>
              );
            })}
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
                        <div className="text-[9.5px] text-bim-ink3">BIM Issues</div>
                        <div className="font-bold text-bim-ink">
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
            onExportBimsync={(projId, bldId) => handleExportBimsync(projId, bldId)}
            onCopyShareLink={(projId, bldId) => handleCopyShareLink(projId, bldId)}
          />
        )}

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "setup" && (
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

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "view3d" && (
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
                        onClick={() => setSelectedIssueId(iss.id)}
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

            {/* CENTER PANEL: 3D TRACK A */}
            <TrackAViewport
              key={activeBuilding.id}
              lang={lang}
              isReadOnly={effectiveReadOnly}
              issues={visibleIssues}
              selectedIssue={selectedIssue}
              selectedRoom={null}
              activeRoomCutId={null}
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
                    className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                      STATUS_BADGE[selectedIssue.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                    }`}
                  >
                    {selectedIssue.status}
                  </span>
                )}
              </div>

              <div className="flex-1 space-y-3 overflow-y-auto p-3">
                {selectedIssue ? (
                  <>
                    <div>
                      <div className="mb-1 flex flex-wrap items-center justify-between gap-1.5">
                        <div className="flex items-center gap-1.5">
                          <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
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

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "report" && (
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
        )}

        {effectiveLevel === "workspace" && activeBuilding && wsTab === "sync" && (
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
