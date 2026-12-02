"use client";

import dynamic from "next/dynamic";
import React, { useEffect, useMemo, useState } from "react";
import { DEMO_FLOORS, DEMO_ISSUES, DEMO_PROJECT, DEMO_ROOMS, DEMO_TEAM } from "@/lib/demo-data";
import { DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import { exportBimsyncArchive } from "@/lib/bimsync-exporter";
import { parseBimsyncArchive } from "@/lib/bimsync-parser";
import { parseGasRoomPlannerJson } from "@/lib/gas-import";
import RoomCore, { type RoomCheckItem, type RoomPoint } from "@/lib/room-core";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";
import type {
  BuildingWorkspace,
  FederatedModelEntry,
  FloorScaleData,
  IfcElementIndexEntry,
  IssueStatus,
  ProjectWorkspace,
  RoomModel,
} from "@/lib/types";
import { ActivityTimeline } from "./ActivityTimeline";
import { BeforeAfterWipe } from "./BeforeAfterWipe";
import { BuildingSelectorPanel } from "./BuildingSelectorPanel";
import { ClearanceReportPanel } from "./ClearanceReportPanel";
import { ModelingSchedulePanel } from "./ModelingSchedulePanel";
import { ProjectHubPanel } from "./ProjectHubPanel";
import { RoomPlannerCanvas } from "./RoomPlannerCanvas";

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

  const activeProject = useMemo(
    () => projects.find((p) => p.id === activeProjectId) ?? projects[0],
    [projects, activeProjectId]
  );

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
    if (typeof window === "undefined") return;
    const params = new URLSearchParams(window.location.search);
    if (params.get("mode") === "view") {
      setIsReadOnly(true);
    }
    const pProj = params.get("project");
    const pBld = params.get("building");
    const pTab = params.get("tab");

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
  }, []);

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
    setFloorId(b.isImportedCoordinateMode && b.floors.length === 0 ? "__all__" : b.floors[0]?.id ?? "__all__");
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

  const activeFloor = floors.find((f) => f.id === floorId) ?? floors[0] ?? null;
  const floorRooms = useMemo(() => {
    if (rooms.length === 0) return [];
    if (floorId === "__all__") return rooms;
    return rooms.filter((r) => r.floorId === floorId);
  }, [rooms, floorId]);

  const visibleIssues = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return issues.filter((i) => {
      if (isImported || floorId === "__all__") {
        if (floorId !== "__all__") {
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
  }, [issues, isImported, floorId, onlyOpenPins, statusFilter, searchQuery]);

  const selectedRoom = floorRooms.find((r) => r.id === selectedRoomId) ?? floorRooms[0] ?? null;
  const selectedIssue = issues.find((i) => i.id === selectedIssueId) ?? visibleIssues[0] ?? issues[0] ?? null;

  const handleImportBimsync = async (
    e: React.ChangeEvent<HTMLInputElement>,
    target?: { projectId: string; buildingId?: string }
  ) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;
    setSyncError("");

    try {
      const buf = await file.arrayBuffer();

      // Case A: Targeted existing Building (preserves existing floors/rooms!)
      if (target?.projectId && target?.buildingId) {
        const tgtProj = projects.find((p) => p.id === target.projectId);
        const tgtBld = tgtProj?.buildings.find((b) => b.id === target.buildingId);
        if (tgtProj && tgtBld) {
          const result = await parseBimsyncArchive(buf, tgtBld.floors, tgtBld.rooms, true);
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
                          issues: result.issues,
                          lastSync: result.summary,
                          isImportedCoordinateMode: b.rooms.length === 0,
                        }
                  ),
                }
          );
          setProjects(nextProjects);
          switchToBuilding(tgtProj.id, tgtBld.id, "plan2d", nextProjects);
          return;
        }
      }

      const previewParse = await parseBimsyncArchive(buf, [], [], true);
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
                        issues: reparsed.issues,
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
    if (input.openSelector) {
      setActiveProjectId(projId);
      setActiveBuildingId("");
      setViewLevel("buildings");
    }
  };

  const handleDeleteProject = (projId: string) => {
    if (projects.length <= 1) return;
    const remaining = projects.filter((p) => p.id !== projId);
    setProjects(remaining);
    if (activeProjectId === projId) {
      setActiveProjectId(remaining[0].id);
      setActiveBuildingId(remaining[0].buildings[0]?.id ?? "");
      setViewLevel("hub");
    }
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
        updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
          ...b,
          uploadedPlanUrl: reader.result as string,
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
                  actor: "Thanakorn Boonlar",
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
                  actor: "Thanakorn Boonlar",
                  occurredAtUtc: new Date().toISOString(),
                  commentBody: body,
                },
                ...iss.timeline,
              ],
            }
      ),
    }));
  };

  const handleUpdateRoomPolygons = (roomId: string, polygons: RoomPoint[][], areaSqm?: number) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: b.rooms.map((r) => (r.id === roomId ? { ...r, polygons, areaSqm: areaSqm ?? r.areaSqm } : r)),
    }));
  };

  const handleAddRoom = (room: RoomModel) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      rooms: [...b.rooms, room],
    }));
    setSelectedRoomId(room.id);
    setDrawerMode("room");
  };

  const handleUpdateFloorScale = (targetFloorId: string, scale: FloorScaleData) => {
    if (!activeBuilding) return;
    updateBuilding(activeProject.id, activeBuilding.id, (b) => ({
      ...b,
      floors: b.floors.map((f) => (f.id === targetFloorId ? { ...f, scale } : f)),
      rooms: b.rooms.map((r) => {
        if (r.floorId !== targetFloorId) return r;
        try {
          const metrics = RoomCore.roomMetrics({ polygons: r.polygons, area: r.area }, scale);
          return metrics.areaSqm != null ? { ...r, areaSqm: Number(metrics.areaSqm.toFixed(2)) } : r;
        } catch {
          return r;
        }
      }),
    }));
  };

  const handleAddCheckItem = (roomId: string) => {
    if (!activeBuilding) return;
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
                { id: `chk-${Date.now()}`, text: txt, status: "Pending", assignee: "Thanakorn Boonlar" },
              ],
            }
      ),
    }));
    setNewCheckText("");
  };

  const handleCycleCheckStatus = (roomId: string, chkId: string) => {
    if (!activeBuilding) return;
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
              🏢 {isTH ? `โครงการทั้งหมด (${projects.length})` : `Projects (${projects.length})`}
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
          <span
            className={`hidden rounded-full px-2.5 py-0.5 text-[11px] font-bold xl:inline-block ${
              supabaseReady ? "bg-bim-successSoft text-bim-success" : "bg-bim-warnSoft text-bim-warn"
            }`}
          >
            {isReadOnly ? "👁 Read-Only Share" : supabaseReady ? "● Supabase Live" : "● Local Preview"}
          </span>
          <button
            type="button"
            onClick={() => setLang(isTH ? "en" : "th")}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>
        </div>
      </header>

      {/* MAIN BODY BY NAVIGATION LEVEL */}
      <div className="flex-1 overflow-y-auto p-3 lg:overflow-hidden">
        {effectiveLevel === "hub" && (
          <ProjectHubPanel
            lang={lang}
            isReadOnly={isReadOnly}
            projects={projects}
            activeProjectId={activeProject.id}
            onSelectProject={(projId) => {
              setActiveProjectId(projId);
              const proj = projects.find((p) => p.id === projId);
              setActiveBuildingId(proj?.buildings[0]?.id ?? "");
              setViewLevel("buildings");
            }}
            onCreateProject={handleCreateProject}
            onUpdateProject={(projId, patch) => updateProject(projId, (p) => ({ ...p, ...patch }))}
            onDeleteProject={handleDeleteProject}
            onImportBimsync={(e) => handleImportBimsync(e)}
            onImportGasJson={(e) => handleImportGasJson(e)}
          />
        )}

        {effectiveLevel === "buildings" && (
          <BuildingSelectorPanel
            lang={lang}
            isReadOnly={isReadOnly}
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
                isReadOnly={isReadOnly}
                isImported={isImported}
                activeFloor={activeFloor}
                rooms={floorRooms}
                issues={visibleIssues}
                selectedRoomId={selectedRoom?.id ?? ""}
                selectedIssueId={selectedIssue?.id ?? ""}
                onlyOpenPins={onlyOpenPins}
                uploadedPlanUrl={uploadedPlanUrl}
                planOpacity={planOpacity}
                lastModelName={lastSync?.sourceModelName}
                onToggleOpenPins={() => setOnlyOpenPins(!onlyOpenPins)}
                onUploadPlanImage={handleUploadPlanImage}
                onClearPlanImage={() =>
                  updateBuilding(activeProject.id, activeBuilding.id, (b) => ({ ...b, uploadedPlanUrl: null }))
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
                onUpdateFloorScale={handleUpdateFloorScale}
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
                isReadOnly={isReadOnly}
                issues={visibleIssues}
                selectedIssue={selectedIssue}
                selectedRoom={selectedRoom}
                activeRoomCutId={activeRoomCutId}
                originOffset={originOffset}
                federatedModels={federatedModels}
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
                      canClose={!isReadOnly && selectedIssue.status !== "Closed"}
                      isDemo={!isImported}
                      onAttachAfter={(url) => !isReadOnly && handleAttachAfter(selectedIssue.id, url)}
                      onApproveClose={() => !isReadOnly && handleApproveClose(selectedIssue.id)}
                      lang={lang}
                    />

                    <ActivityTimeline
                      entries={selectedIssue.timeline}
                      lang={lang}
                      onPostComment={(txt) => !isReadOnly && handlePostComment(selectedIssue.id, txt)}
                    />
                  </>
                ) : selectedRoom ? (
                  <>
                    <div>
                      <div className="mb-1 flex items-center justify-between gap-2">
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          {selectedRoom.code} · {selectedRoom.zone}
                        </span>
                        {(() => {
                          const ru = computeEffectiveRoomStatus(selectedRoom, issues);
                          const readyToClear = RoomCore.canClear(selectedRoom);
                          return (
                            <div className="flex items-center gap-1">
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
                        Area: {selectedRoom.areaSqm ?? "—"} m² · Grid: {selectedRoom.gridLine || "—"}
                      </div>
                    </div>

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

                    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
                      <div className="mb-1.5 flex items-center justify-between text-[10px] font-bold uppercase text-bim-ink3">
                        <span>Inspection Checklist ({selectedRoom.checkItems.length})</span>
                        <span>{isTH ? "คลิกป้ายสถานะเพื่อสลับ" : "Click status to cycle"}</span>
                      </div>
                      <div className="divide-y divide-bim-line">
                        {selectedRoom.checkItems.map((chk) => (
                          <div key={chk.id} className="flex items-start gap-2 py-1.5 text-xs">
                            <button
                              type="button"
                              disabled={isReadOnly}
                              onClick={() => handleCycleCheckStatus(selectedRoom.id, chk.id)}
                              className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                chk.status === "Passed"
                                  ? "bg-bim-successSoft text-bim-success"
                                  : chk.status === "Issue"
                                    ? "bg-bim-dangerSoft text-bim-danger"
                                    : "bg-bim-warnSoft text-bim-warn"
                              }`}
                            >
                              {chk.status}
                            </button>
                            <div>
                              <div className="font-semibold text-bim-ink">{chk.text}</div>
                              <div className="text-[10.5px] text-bim-ink2">
                                {chk.assignee} {chk.note ? `· ${chk.note}` : ""}
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                      {!isReadOnly && (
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
            isReadOnly={isReadOnly}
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
  );
}
