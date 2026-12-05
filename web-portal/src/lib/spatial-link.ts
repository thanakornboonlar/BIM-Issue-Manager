import type { RoomPoint } from "./room-core";
import type { BimIssueModel, FloorModel, PlanCalibration, RoomClearanceStatus, RoomModel } from "./types";

/**
 * Computes a linear calibration mapping 3D model meters (X, Y) into 2D floor plan percentage (0..100).
 */
export function computeTwoPointCalibration(
  pointA: { metersX: number; metersY: number; pctX: number; pctY: number },
  pointB: { metersX: number; metersY: number; pctX: number; pctY: number }
): PlanCalibration {
  const dxMeters = pointB.metersX - pointA.metersX;
  const dyMeters = pointB.metersY - pointA.metersY;
  if (Math.abs(dxMeters) < 1e-6 || Math.abs(dyMeters) < 1e-6) {
    throw new Error("Calibration reference points must differ in both X and Y coordinates.");
  }

  return {
    originPctX: pointA.pctX,
    originPctY: pointA.pctY,
    x0Meters: pointA.metersX,
    y0Meters: pointA.metersY,
    pctPerMeterX: (pointB.pctX - pointA.pctX) / dxMeters,
    pctPerMeterY: (pointB.pctY - pointA.pctY) / dyMeters,
  };
}

/**
 * Projects 3D PinMeters (X, Y) onto a calibrated 2D floor plan percentage coordinate, clamped cleanly.
 */
export function projectMetersToPlanPct(
  metersX: number | undefined,
  metersY: number | undefined,
  calibration: PlanCalibration | undefined
): { xPct: number; yPct: number } | null {
  if (
    metersX == null ||
    metersY == null ||
    !Number.isFinite(metersX) ||
    !Number.isFinite(metersY) ||
    !calibration
  ) {
    return null;
  }

  const rawX = calibration.originPctX + (metersX - calibration.x0Meters) * calibration.pctPerMeterX;
  const rawY = calibration.originPctY + (metersY - calibration.y0Meters) * calibration.pctPerMeterY;

  if (rawX < -25 || rawX > 125 || rawY < -25 || rawY > 125) {
    return null;
  }

  return {
    xPct: Math.max(0, Math.min(100, Math.round(rawX * 1000) / 1000)),
    yPct: Math.max(0, Math.min(100, Math.round(rawY * 1000) / 1000)),
  };
}

export interface CoordinateBounds {
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
  spanX: number;
  spanY: number;
  mappedCount: number;
}

/**
 * Fits real-world 3D PinMeters (X, Y) coordinates into a uniform-aspect 2D plan viewport (8..92%).
 */
export function autoFitIssueCoordinateBounds(issues: BimIssueModel[]): {
  bounds: CoordinateBounds | null;
  positions: Map<string, { xPct: number; yPct: number }>;
} {
  const positions = new Map<string, { xPct: number; yPct: number }>();
  const mapped = issues.filter(
    (i) =>
      i.pinMetersX != null &&
      i.pinMetersY != null &&
      Number.isFinite(i.pinMetersX) &&
      Number.isFinite(i.pinMetersY)
  );

  if (mapped.length === 0) {
    return { bounds: null, positions };
  }

  const xs = mapped.map((i) => i.pinMetersX as number);
  const ys = mapped.map((i) => i.pinMetersY as number);
  const minX = Math.min(...xs);
  const maxX = Math.max(...xs);
  const minY = Math.min(...ys);
  const maxY = Math.max(...ys);
  const spanX = Math.max(maxX - minX, 1);
  const spanY = Math.max(maxY - minY, 1);
  const centerX = (minX + maxX) / 2;
  const centerY = (minY + maxY) / 2;
  const metersPerSvgUnit = Math.max(spanX / 82, spanY / 48, 0.05);

  for (const iss of mapped) {
    const mx = iss.pinMetersX as number;
    const my = iss.pinMetersY as number;
    const rawXPct = 50 + (mx - centerX) / metersPerSvgUnit;
    const svgY = 31 - (my - centerY) / metersPerSvgUnit;
    const rawYPct = svgY / 0.6;
    positions.set(iss.id, {
      xPct: Math.max(8, Math.min(92, Math.round(rawXPct * 1000) / 1000)),
      yPct: Math.max(8, Math.min(92, Math.round(rawYPct * 1000) / 1000)),
    });
  }

  return {
    bounds: {
      minX,
      maxX,
      minY,
      maxY,
      spanX,
      spanY,
      mappedCount: mapped.length,
    },
    positions,
  };
}

/**
 * Ray-casting Point-in-Polygon test supporting non-convex / L-shaped room polygons.
 */
export function pointInRing(x: number, y: number, ring: RoomPoint[]): boolean {
  if (!ring || ring.length < 3) return false;
  let inside = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const xi = ring[i].x;
    const yi = ring[i].y;
    const xj = ring[j].x;
    const yj = ring[j].y;

    const intersect = yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi + 1e-12) + xi;
    if (intersect) inside = !inside;
  }
  return inside;
}

export function pointInPolygons(x: number, y: number, polygons: RoomPoint[][]): boolean {
  if (!polygons || polygons.length === 0) return false;
  return polygons.some((ring) => pointInRing(x, y, ring));
}

/**
 * Resolves Floor + Room for a BIM Issue using Level/Elevation, 2D calibration projection, and Location text fallback.
 */
export function autoMatchIssueToRoom(
  issue: Pick<BimIssueModel, "level" | "location" | "pinMetersX" | "pinMetersY" | "pin2dXPct" | "pin2dYPct">,
  floors: FloorModel[],
  rooms: RoomModel[]
): { floorId?: string; roomId?: string; xPct?: number; yPct?: number } {
  const norm = (s: string | undefined) => (s ?? "").trim().toLowerCase();
  const lvl = norm(issue.level);

  const floor =
    floors.find((f) => norm(f.floorCode) === lvl || norm(f.floorName) === lvl) ??
    floors.find((f) => lvl && (norm(f.floorName).includes(lvl) || lvl.includes(norm(f.floorCode)))) ??
    floors[0];

  if (!floor) {
    return {};
  }

  let xPct = issue.pin2dXPct;
  let yPct = issue.pin2dYPct;
  if ((xPct == null || yPct == null) && floor.planCalibration) {
    const projected = projectMetersToPlanPct(issue.pinMetersX, issue.pinMetersY, floor.planCalibration);
    if (projected) {
      xPct = projected.xPct;
      yPct = projected.yPct;
    }
  }

  const floorRooms = rooms.filter((r) => r.floorId === floor.id);
  let matchedRoom: RoomModel | undefined;

  if (xPct != null && yPct != null) {
    matchedRoom = floorRooms.find((r) => pointInPolygons(xPct!, yPct!, r.polygons));
  }

  if (!matchedRoom && issue.location) {
    const loc = norm(issue.location);
    matchedRoom = floorRooms.find(
      (r) =>
        norm(r.code) === loc ||
        loc.includes(norm(r.code)) ||
        (r.gridLine && loc.includes(norm(r.gridLine)))
    );
  }

  return {
    floorId: floor.id,
    roomId: matchedRoom?.id,
    xPct,
    yPct,
  };
}

/**
 * Mirrors v_room_clearance_rollup SQL view so Web UI and Database always agree.
 */
export function computeEffectiveRoomStatus(
  room: Pick<RoomModel, "id" | "manualStatus" | "checkItems">,
  issues: BimIssueModel[]
): { effectiveStatus: RoomClearanceStatus; openCount: number; reviewCount: number; totalCount: number } {
  const linked = issues.filter((i) => i.roomId === room.id && i.isPublished !== false);
  const openCount = linked.filter((i) => i.status === "Open" || i.status === "InProgress" || i.status === "Pending").length;
  const reviewCount = linked.filter((i) => i.status === "InReview").length;
  const hasChecklistIssue = (room.checkItems ?? []).some((c) => c.status === "Issue");

  let effectiveStatus: RoomClearanceStatus = room.manualStatus;
  if (openCount > 0 || hasChecklistIssue || room.manualStatus === "Hold") {
    effectiveStatus = "Hold";
  } else if (reviewCount > 0) {
    effectiveStatus = "In Review";
  }

  return {
    effectiveStatus,
    openCount,
    reviewCount,
    totalCount: linked.length,
  };
}
