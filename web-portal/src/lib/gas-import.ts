import RoomCore, { type RoomCheckItem, type RoomPoint } from "./room-core";
import type { FloorModel, FloorScaleData, RoomClearanceStatus, RoomModel, RoomScheduleData } from "./types";

export interface GasImportResult {
  projectCode: string;
  projectName: string;
  floors: FloorModel[];
  rooms: RoomModel[];
}

function asObj(v: unknown): Record<string, unknown> {
  if (!v) return {};
  if (typeof v === "string") {
    try {
      const parsed = JSON.parse(v);
      return parsed && typeof parsed === "object" ? (parsed as Record<string, unknown>) : {};
    } catch {
      return {};
    }
  }
  return typeof v === "object" ? (v as Record<string, unknown>) : {};
}

function normalizeStatus(raw: unknown): RoomClearanceStatus {
  const s = String(raw ?? "").trim().toLowerCase();
  if (s === "cleared" || s === "clear" || s === "passed") return "Cleared";
  if (s === "hold" || s === "issue") return "Hold";
  if (s === "in review" || s === "inreview" || s === "review") return "In Review";
  return "Pending";
}

function rectToPolygon(x: number, y: number, w: number, h: number): RoomPoint[][] {
  const cw = w > 0 ? w : 12;
  const ch = h > 0 ? h : 10;
  return [
    [
      { x, y },
      { x: Math.min(100, x + cw), y },
      { x: Math.min(100, x + cw), y: Math.min(100, y + ch) },
      { x, y: Math.min(100, y + ch) },
    ],
  ];
}

/**
 * Parses exported workspace/project JSON from D:\BIM Room Clash Planner (v3.1.0 / v3.2.0)
 * and validates geometry/checklists/schedules through RoomCore.
 */
export function parseGasRoomPlannerJson(rawText: string): GasImportResult {
  const parsed = JSON.parse(rawText) as Record<string, unknown> | unknown[];
  const root = Array.isArray(parsed) ? { rooms: parsed } : parsed;

  const projectObj = asObj(root.project ?? (Array.isArray(root.projects) ? root.projects[0] : undefined));
  const projectCode = String(projectObj.ProjectCode ?? projectObj.projectCode ?? "GAS-PRJ");
  const projectName = String(projectObj.ProjectName ?? projectObj.projectName ?? "Imported GAS Project");

  const rawFloors = Array.isArray(root.floors) ? (root.floors as Record<string, unknown>[]) : [];
  const rawRooms = Array.isArray(root.rooms) ? (root.rooms as Record<string, unknown>[]) : [];

  const floors: FloorModel[] = rawFloors.map((f, idx) => {
    const scaleObj = asObj(f.ScaleJSON ?? f.scale);
    let scale: FloorScaleData | undefined;
    try {
      const valid = RoomCore.floorScale(scaleObj);
      if (valid) {
        scale = { widthM: valid.widthM, aspect: valid.aspect, unit: "m" };
      }
    } catch {
      scale = undefined;
    }

    return {
      id: String(f.FloorID ?? f.id ?? `fl-gas-${idx + 1}`),
      buildingId: String(f.BuildingID ?? f.buildingId ?? "bld-gas-1"),
      floorCode: String(f.FloorCode ?? f.floorCode ?? `L0${idx + 1}`),
      floorName: String(f.FloorName ?? f.floorName ?? `Level ${idx + 1}`),
      scale,
      viewerTrack: "ifc_frag",
      modelAssetName: String(f.FloorCode ?? "Model"),
      revision: Number(f.Revision ?? 1),
    };
  });

  if (floors.length === 0) {
    floors.push({
      id: "fl-gas-1",
      buildingId: "bld-gas-1",
      floorCode: "L01",
      floorName: "Imported Level 01",
      viewerTrack: "ifc_frag",
      modelAssetName: "Imported",
      revision: 1,
    });
  }

  const floorByName = new Map<string, string>();
  for (const fl of floors) {
    floorByName.set(fl.floorName.trim().toLowerCase(), fl.id);
    floorByName.set(fl.floorCode.trim().toLowerCase(), fl.id);
    floorByName.set(fl.id.trim().toLowerCase(), fl.id);
  }

  const rooms: RoomModel[] = rawRooms.map((r, idx) => {
    const rawPolys = r.polygons ?? (typeof r.PolygonsJSON === "string" ? JSON.parse(r.PolygonsJSON || "[]") : r.PolygonsJSON);
    let polygons: RoomPoint[][] = [];
    try {
      polygons = RoomCore.polygons(rawPolys);
    } catch {
      polygons = [];
    }
    if (polygons.length === 0) {
      const x = Number(r.X ?? r.x ?? 8 + ((idx * 18) % 70));
      const y = Number(r.Y ?? r.y ?? 10 + Math.floor(idx / 4) * 20);
      const w = Number(r.W ?? r.w ?? 16);
      const h = Number(r.H ?? r.h ?? 14);
      polygons = rectToPolygon(x, y, w, h);
    }

    const rawChecks = r.checkItems ?? (typeof r.CheckItemsJSON === "string" ? JSON.parse(r.CheckItemsJSON || "[]") : r.CheckItemsJSON);
    let checkItems: RoomCheckItem[] = [];
    try {
      checkItems = RoomCore.items(rawChecks);
    } catch {
      checkItems = [];
    }

    const schedObj = asObj(r.ScheduleJSON ?? r.schedule);
    let schedule: RoomScheduleData | undefined;
    try {
      const s = RoomCore.schedule(schedObj);
      if (s.assignee || s.startDate || s.dueDate || s.progress != null || s.discipline) {
        schedule = s;
      }
    } catch {
      schedule = undefined;
    }

    const areaObj = asObj(r.AreaJSON ?? r.area);
    const manualSqm = typeof areaObj.manualSqm === "number" ? areaObj.manualSqm : undefined;

    const rawFloorRef = String(r.FloorID ?? r.floorId ?? r.FloorName ?? "").trim().toLowerCase();
    const resolvedFloorId = floorByName.get(rawFloorRef) ?? floors[0].id;
    const floor = floors.find((f) => f.id === resolvedFloorId);
    let calcSqm = manualSqm;
    if (calcSqm == null && floor?.scale) {
      const metrics = RoomCore.roomMetrics({ polygons, area: areaObj }, floor.scale);
      if (metrics.areaSqm != null) calcSqm = Number(metrics.areaSqm.toFixed(2));
    }

    return {
      id: String(r.RoomID ?? r.id ?? `rm-gas-${idx + 1}`),
      floorId: resolvedFloorId,
      code: String(r.Code ?? r.code ?? `RM-${idx + 1}`),
      roomName: String(r.RoomName ?? r.roomName ?? `Room ${idx + 1}`),
      zone: String(r.Zone ?? r.zone ?? "GENERAL"),
      color: String(r.Color ?? r.color ?? "#0F6CBD"),
      polygons,
      manualStatus: normalizeStatus(r.Status ?? r.manualStatus),
      areaSqm: calcSqm,
      gridLine: String(r.GridLine ?? r.gridLine ?? ""),
      checkItems,
      schedule,
      area: areaObj,
    };
  });

  return {
    projectCode,
    projectName,
    floors,
    rooms,
  };
}

/**
 * Generates CSV report string matching D:\BIM Room Clash Planner report/CSV export.
 */
export function serializeRoomsCsv(rooms: RoomModel[]): string {
  const esc = (v: unknown) => `"${String(v ?? "").replace(/"/g, '""')}"`;
  const headers = ["Code", "RoomName", "Zone", "GridLine", "AreaSqm", "Status", "Discipline", "ProgressPct", "DueDate", "ChecklistCount"];
  const rows = rooms.map((r) =>
    [
      r.code,
      r.roomName,
      r.zone,
      r.gridLine ?? "",
      r.areaSqm ?? "",
      r.manualStatus,
      r.schedule?.discipline ?? "",
      r.schedule?.progress ?? "",
      r.schedule?.dueDate ?? "",
      r.checkItems.length,
    ]
      .map(esc)
      .join(",")
  );
  return [headers.join(","), ...rows].join("\n");
}
