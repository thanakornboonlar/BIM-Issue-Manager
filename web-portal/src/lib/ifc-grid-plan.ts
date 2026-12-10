import type { FloorScaleData, IfcGridAxisLine, IfcStoreyInfo, PlanCalibration } from "./types";

export const DEFAULT_DEMO_GRID_AXES: IfcGridAxisLine[] = [
  { id: "grid-u-a", tag: "A", axisGroup: "U", p1: { x: 2, y: 0 }, p2: { x: 2, y: 18 } },
  { id: "grid-u-b", tag: "B", axisGroup: "U", p1: { x: 8.5, y: 0 }, p2: { x: 8.5, y: 18 } },
  { id: "grid-u-c", tag: "C", axisGroup: "U", p1: { x: 15.2, y: 0 }, p2: { x: 15.2, y: 18 } },
  { id: "grid-u-d", tag: "D", axisGroup: "U", p1: { x: 22, y: 0 }, p2: { x: 22, y: 18 } },
  { id: "grid-v-1", tag: "1", axisGroup: "V", p1: { x: 0, y: 16.5 }, p2: { x: 24, y: 16.5 } },
  { id: "grid-v-2", tag: "2", axisGroup: "V", p1: { x: 0, y: 10.5 }, p2: { x: 24, y: 10.5 } },
  { id: "grid-v-3", tag: "3", axisGroup: "V", p1: { x: 0, y: 7.2 }, p2: { x: 24, y: 7.2 } },
  { id: "grid-v-4", tag: "4", axisGroup: "V", p1: { x: 0, y: 1.5 }, p2: { x: 24, y: 1.5 } },
];

export const DEFAULT_DEMO_STOREYS: IfcStoreyInfo[] = [
  { expressId: 101, name: "Level 01 (Ground)", elevationMeters: 0.0 },
  { expressId: 102, name: "Level 02 (Clinical)", elevationMeters: 3.6 },
];

/**
 * Computes PlanCalibration & FloorScaleData from BIM Z-Up orthographic XY bounds.
 * Top of image = maxY (North Up), Bottom = minY, Left = minX, Right = maxX.
 */
export function computePlanCalibrationFromBounds(
  boundsMeters: { minX: number; maxX: number; minY: number; maxY: number },
  aspectRatio = 1.6
): { calibration: PlanCalibration; scale: FloorScaleData } {
  const widthM = Math.max(0.5, boundsMeters.maxX - boundsMeters.minX);
  const heightM = Math.max(0.5, boundsMeters.maxY - boundsMeters.minY);

  const calibration: PlanCalibration = {
    originPctX: 0,
    originPctY: 0,
    x0Meters: boundsMeters.minX,
    y0Meters: boundsMeters.maxY,
    pctPerMeterX: 100 / widthM,
    pctPerMeterY: -100 / heightM,
  };

  const scale: FloorScaleData = {
    widthM: Number(widthM.toFixed(3)),
    aspect: Number(aspectRatio.toFixed(4)),
    unit: "m",
    ortho: true,
  };

  return { calibration, scale };
}

/**
 * Maps an IfcGridAxisLine (in BIM Z-Up meters) into 2D plan percentage coordinates [0..100].
 */
export function projectGridAxisToPlanPct(
  axis: IfcGridAxisLine,
  calibration: PlanCalibration
): { p1: { xPct: number; yPct: number }; p2: { xPct: number; yPct: number } } {
  const mapPt = (pt: { x: number; y: number }) => ({
    xPct: Number((calibration.originPctX + (pt.x - calibration.x0Meters) * calibration.pctPerMeterX).toFixed(3)),
    yPct: Number((calibration.originPctY + (pt.y - calibration.y0Meters) * calibration.pctPerMeterY).toFixed(3)),
  });
  return {
    p1: mapPt(axis.p1),
    p2: mapPt(axis.p2),
  };
}

/**
 * Auto-fits a list of IfcGridAxisLine into a centered uniform [8..92%] PlanCalibration box
 * when no ortho floor calibration exists yet.
 */
export function autoFitGridAxesCalibration(
  axes: IfcGridAxisLine[],
  aspectRatio = 1.613
): PlanCalibration | null {
  if (!axes || axes.length === 0) return null;
  let minX = Infinity;
  let maxX = -Infinity;
  let minY = Infinity;
  let maxY = -Infinity;

  for (const ax of axes) {
    for (const pt of [ax.p1, ax.p2]) {
      if (pt.x < minX) minX = pt.x;
      if (pt.x > maxX) maxX = pt.x;
      if (pt.y < minY) minY = pt.y;
      if (pt.y > maxY) maxY = pt.y;
    }
  }
  if (!Number.isFinite(minX)) return null;

  const spanX = Math.max(1, maxX - minX);
  const spanY = Math.max(1, maxY - minY);
  const padX = spanX * 0.1;
  const padY = spanY * 0.1;

  return computePlanCalibrationFromBounds(
    {
      minX: minX - padX,
      maxX: maxX + padX,
      minY: minY - padY,
      maxY: maxY + padY,
    },
    aspectRatio
  ).calibration;
}

interface IfcApiLike {
  GetLineIDsWithType: (modelId: number, type: number) => unknown;
  GetLine: (modelId: number, expressId: number, recursive?: boolean) => Record<string, unknown> | null | undefined;
}

function vectorToIds(vec: unknown): number[] {
  if (!vec) return [];
  if (Array.isArray(vec)) return vec.map(Number).filter(Number.isFinite);
  const v = vec as { size?: () => number; get?: (i: number) => number; [Symbol.iterator]?: () => Iterator<number> };
  if (typeof v.size === "function" && typeof v.get === "function") {
    const out: number[] = [];
    const n = v.size();
    for (let i = 0; i < n; i++) out.push(Number(v.get(i)));
    return out;
  }
  if (typeof v[Symbol.iterator] === "function") {
    return Array.from(v as Iterable<number>).map(Number).filter(Number.isFinite);
  }
  return [];
}

function readVal(field: unknown): unknown {
  if (field && typeof field === "object") {
    const obj = field as Record<string, unknown>;
    if ("value" in obj) return obj.value;
    if ("_representationValue" in obj) return obj._representationValue;
  }
  return field;
}

function readRefId(field: unknown): number | null {
  if (field == null) return null;
  if (typeof field === "number" && Number.isFinite(field)) return field;
  if (typeof field === "object") {
    const obj = field as Record<string, unknown>;
    if (typeof obj.value === "number") return obj.value;
    if (typeof obj.expressID === "number") return obj.expressID;
  }
  return null;
}

function resolveLine(ifcApi: IfcApiLike, modelHandle: number, refOrObj: unknown): Record<string, unknown> | null {
  if (!refOrObj) return null;
  if (typeof refOrObj === "object" && !("value" in (refOrObj as Record<string, unknown>))) {
    return refOrObj as Record<string, unknown>;
  }
  const id = readRefId(refOrObj);
  if (id == null) return null;
  try {
    return ifcApi.GetLine(modelHandle, id, false) ?? null;
  } catch {
    return null;
  }
}

interface Vec3 {
  x: number;
  y: number;
  z: number;
}

interface PlacementTransform3D {
  tx: number;
  ty: number;
  tz: number;
  u: Vec3;
  v: Vec3;
  w: Vec3;
}

function readCoords3D(ptObj: Record<string, unknown> | null): Vec3 | null {
  if (!ptObj) return null;
  const coords = ptObj.Coordinates;
  if (!Array.isArray(coords) || coords.length < 2) return null;
  const x = Number(readVal(coords[0]));
  const y = Number(readVal(coords[1]));
  const z = coords.length >= 3 ? Number(readVal(coords[2])) : 0;
  if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
  return { x, y, z: Number.isFinite(z) ? z : 0 };
}

function readCoordTuple(tuple: unknown): Vec3 | null {
  if (Array.isArray(tuple) && tuple.length >= 2) {
    const x = Number(readVal(tuple[0]));
    const y = Number(readVal(tuple[1]));
    const z = tuple.length >= 3 ? Number(readVal(tuple[2])) : 0;
    if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
    return { x, y, z: Number.isFinite(z) ? z : 0 };
  }
  if (tuple && typeof tuple === "object") {
    return readCoords3D(tuple as Record<string, unknown>);
  }
  return null;
}

function readDirection3D(dirObj: Record<string, unknown> | null): Vec3 | null {
  if (!dirObj) return null;
  const arr = Array.isArray(dirObj.DirectionRatios)
    ? dirObj.DirectionRatios
    : Array.isArray(dirObj.Coordinates)
      ? dirObj.Coordinates
      : null;
  if (!arr || arr.length < 2) return null;
  const x = Number(readVal(arr[0]));
  const y = Number(readVal(arr[1]));
  const z = arr.length >= 3 ? Number(readVal(arr[2])) : 0;
  if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
  return { x, y, z: Number.isFinite(z) ? z : 0 };
}

function vecNorm(v: Vec3): Vec3 | null {
  const len = Math.hypot(v.x, v.y, v.z);
  if (len <= 1e-10) return null;
  return { x: v.x / len, y: v.y / len, z: v.z / len };
}

function vecDot(a: Vec3, b: Vec3): number {
  return a.x * b.x + a.y * b.y + a.z * b.z;
}

function vecCross(a: Vec3, b: Vec3): Vec3 {
  return {
    x: a.y * b.z - a.z * b.y,
    y: a.z * b.x - a.x * b.z,
    z: a.x * b.y - a.y * b.x,
  };
}

function applyBasis(rot: { u: Vec3; v: Vec3; w: Vec3 }, vec: Vec3): Vec3 {
  return {
    x: vec.x * rot.u.x + vec.y * rot.v.x + vec.z * rot.w.x,
    y: vec.x * rot.u.y + vec.y * rot.v.y + vec.z * rot.w.y,
    z: vec.x * rot.u.z + vec.y * rot.v.z + vec.z * rot.w.z,
  };
}

function getPlacementTransform3D(
  ifcApi: IfcApiLike,
  modelHandle: number,
  placementRef: unknown,
  depth = 0
): PlacementTransform3D {
  const identity: PlacementTransform3D = {
    tx: 0,
    ty: 0,
    tz: 0,
    u: { x: 1, y: 0, z: 0 },
    v: { x: 0, y: 1, z: 0 },
    w: { x: 0, y: 0, z: 1 },
  };
  if (!placementRef || depth > 16) return identity;

  const pl = resolveLine(ifcApi, modelHandle, placementRef);
  if (!pl) return identity;

  const parent = pl.PlacementRelTo
    ? getPlacementTransform3D(ifcApi, modelHandle, pl.PlacementRelTo, depth + 1)
    : identity;

  let lx = 0;
  let ly = 0;
  let lz = 0;
  let w: Vec3 = { x: 0, y: 0, z: 1 };
  let u: Vec3 = { x: 1, y: 0, z: 0 };
  let v: Vec3 = { x: 0, y: 1, z: 0 };

  const rel = resolveLine(ifcApi, modelHandle, pl.RelativePlacement);
  if (rel) {
    const loc = readCoords3D(resolveLine(ifcApi, modelHandle, rel.Location));
    if (loc) {
      lx = loc.x;
      ly = loc.y;
      lz = loc.z;
    }

    const axisRaw = readDirection3D(resolveLine(ifcApi, modelHandle, rel.Axis));
    w = (axisRaw && vecNorm(axisRaw)) || { x: 0, y: 0, z: 1 };

    const refRaw = readDirection3D(resolveLine(ifcApi, modelHandle, rel.RefDirection));
    const refCandidate =
      refRaw ??
      (Math.abs(w.x) < 0.9 ? { x: 1, y: 0, z: 0 } : { x: 0, y: 1, z: 0 });
    const proj = vecDot(refCandidate, w);
    const orthoRef = {
      x: refCandidate.x - proj * w.x,
      y: refCandidate.y - proj * w.y,
      z: refCandidate.z - proj * w.z,
    };
    const uNorm = vecNorm(orthoRef);
    if (uNorm) {
      u = uNorm;
    } else {
      const fallback = Math.abs(w.x) < 0.9 ? { x: 1, y: 0, z: 0 } : { x: 0, y: 1, z: 0 };
      const fbProj = vecDot(fallback, w);
      u =
        vecNorm({
          x: fallback.x - fbProj * w.x,
          y: fallback.y - fbProj * w.y,
          z: fallback.z - fbProj * w.z,
        }) ?? { x: 1, y: 0, z: 0 };
    }
    v = vecNorm(vecCross(w, u)) ?? { x: 0, y: 1, z: 0 };
  }

  const worldOffset = applyBasis(parent, { x: lx, y: ly, z: lz });
  return {
    tx: parent.tx + worldOffset.x,
    ty: parent.ty + worldOffset.y,
    tz: parent.tz + worldOffset.z,
    u: applyBasis(parent, u),
    v: applyBasis(parent, v),
    w: applyBasis(parent, w),
  };
}

function applyTransform3DToXY(
  pt: { x: number; y: number; z?: number },
  tf: PlacementTransform3D,
  unitScale: number
): { x: number; y: number } {
  const pz = pt.z ?? 0;
  const wx = (tf.tx + pt.x * tf.u.x + pt.y * tf.v.x + pz * tf.w.x) * unitScale;
  const wy = (tf.ty + pt.x * tf.u.y + pt.y * tf.v.y + pz * tf.w.y) * unitScale;
  return {
    x: Number(wx.toFixed(4)),
    y: Number(wy.toFixed(4)),
  };
}

function detectLengthUnitScale(ifcApi: IfcApiLike, modelHandle: number, ifcSiUnitType?: number): number {
  if (!ifcSiUnitType) return 1;
  try {
    const ids = vectorToIds(ifcApi.GetLineIDsWithType(modelHandle, ifcSiUnitType));
    for (const id of ids) {
      const unit = ifcApi.GetLine(modelHandle, id, false);
      if (!unit) continue;
      const uType = String(readVal(unit.UnitType) ?? "");
      const uName = String(readVal(unit.Name) ?? "");
      if (uType.includes("LENGTHUNIT") && uName.includes("METRE")) {
        const prefix = String(readVal(unit.Prefix) ?? "");
        if (prefix.includes("MILLI")) return 0.001;
        if (prefix.includes("CENTI")) return 0.01;
        if (prefix.includes("DECI")) return 0.1;
        return 1;
      }
    }
  } catch {
    // ignore and assume meters
  }
  return 1;
}

function extractCurveEndpoints(
  ifcApi: IfcApiLike,
  modelHandle: number,
  curveRef: unknown,
  depth = 0
): { p1: Vec3; p2: Vec3 } | null {
  if (depth > 6) return null;
  const curve = resolveLine(ifcApi, modelHandle, curveRef);
  if (!curve) return null;

  // 1. IfcPolyline
  if (Array.isArray(curve.Points) && curve.Points.length >= 2) {
    const first = readCoords3D(resolveLine(ifcApi, modelHandle, curve.Points[0]));
    const last = readCoords3D(resolveLine(ifcApi, modelHandle, curve.Points[curve.Points.length - 1]));
    if (first && last) return { p1: first, p2: last };
  }

  // 2. IfcIndexedPolyCurve (IFC4 Revit Reference View grids: Points -> IfcCartesianPointList2D/3D)
  if (curve.Points && !Array.isArray(curve.Points)) {
    const pointList = resolveLine(ifcApi, modelHandle, curve.Points);
    const coordList = pointList?.CoordList;
    if (Array.isArray(coordList) && coordList.length >= 2) {
      const pts = coordList.map((row) => readCoordTuple(row));
      if (Array.isArray(curve.Segments) && curve.Segments.length > 0) {
        const segIndices: number[] = [];
        for (const seg of curve.Segments) {
          const rawSeg = readVal(seg);
          const arr = Array.isArray(rawSeg) ? rawSeg : [];
          for (const item of arr) {
            const idx = Number(readVal(item));
            if (Number.isInteger(idx) && idx >= 1 && idx <= pts.length) {
              segIndices.push(idx);
            }
          }
        }
        if (segIndices.length >= 2) {
          const first = pts[segIndices[0] - 1];
          const last = pts[segIndices[segIndices.length - 1] - 1];
          if (first && last) return { p1: first, p2: last };
        }
      }
      const validPts = pts.filter((p): p is Vec3 => p !== null);
      if (validPts.length >= 2) {
        return { p1: validPts[0], p2: validPts[validPts.length - 1] };
      }
    }
  }

  // 3. IfcTrimmedCurve wrapping IfcLine
  if (curve.BasisCurve) {
    const basis = resolveLine(ifcApi, modelHandle, curve.BasisCurve);
    const pnt = basis ? readCoords3D(resolveLine(ifcApi, modelHandle, basis.Pnt)) : null;
    const dirObj = basis ? resolveLine(ifcApi, modelHandle, basis.Dir) : null;
    const dirVecRaw = dirObj ? readDirection3D(resolveLine(ifcApi, modelHandle, dirObj.Orientation)) : null;
    const dirNorm = dirVecRaw ? vecNorm(dirVecRaw) : null;
    const magRaw = dirObj ? Number(readVal(dirObj.Magnitude) ?? 1) : 1;
    const mag = Number.isFinite(magRaw) && Math.abs(magRaw) > 1e-10 ? magRaw : 1;

    if (pnt && dirNorm) {
      const vx = dirNorm.x * mag;
      const vy = dirNorm.y * mag;
      const vz = dirNorm.z * mag;
      const t1Arr = Array.isArray(curve.Trim1) ? curve.Trim1 : [];
      const t2Arr = Array.isArray(curve.Trim2) ? curve.Trim2 : [];
      const pickPtOrParam = (arr: unknown[]) => {
        for (const item of arr) {
          const pt = readCoords3D(resolveLine(ifcApi, modelHandle, item));
          if (pt) return { kind: "pt" as const, pt };
          const num = Number(readVal(item));
          if (Number.isFinite(num)) return { kind: "param" as const, val: num };
        }
        return null;
      };
      const tr1 = pickPtOrParam(t1Arr);
      const tr2 = pickPtOrParam(t2Arr);
      const resolveTrim = (tr: ReturnType<typeof pickPtOrParam>, fallbackT: number): Vec3 => {
        if (!tr) return { x: pnt.x + vx * fallbackT, y: pnt.y + vy * fallbackT, z: pnt.z + vz * fallbackT };
        if (tr.kind === "pt") return tr.pt;
        return { x: pnt.x + vx * tr.val, y: pnt.y + vy * tr.val, z: pnt.z + vz * tr.val };
      };
      return { p1: resolveTrim(tr1, 0), p2: resolveTrim(tr2, 10) };
    }
  }

  // 4. IfcCompositeCurve
  if (Array.isArray(curve.Segments) && curve.Segments.length > 0) {
    const resolvedSegments: Array<{ p1: Vec3; p2: Vec3 }> = [];
    for (const seg of curve.Segments) {
      const segObj = resolveLine(ifcApi, modelHandle, seg);
      if (!segObj?.ParentCurve) continue;
      const ep = extractCurveEndpoints(ifcApi, modelHandle, segObj.ParentCurve, depth + 1);
      if (!ep) continue;
      if (readVal(segObj.SameSense) === false) {
        resolvedSegments.push({ p1: ep.p2, p2: ep.p1 });
      } else {
        resolvedSegments.push(ep);
      }
    }
    if (resolvedSegments.length > 0) {
      return {
        p1: resolvedSegments[0].p1,
        p2: resolvedSegments[resolvedSegments.length - 1].p2,
      };
    }
  }

  return null;
}

/**
 * Extracts IfcGrid (U/V/W axes with AxisTag + AxisCurve) and IfcBuildingStorey elevations
 * from an opened web-ifc model handle.
 */
export function extractIfcGridsAndStoreys(
  ifcApi: IfcApiLike,
  modelHandle: number,
  constants: { IFCGRID: number; IFCBUILDINGSTOREY: number; IFCSIUNIT?: number }
): { gridAxes: IfcGridAxisLine[]; storeys: IfcStoreyInfo[]; unitScale: number } {
  const unitScale = detectLengthUnitScale(ifcApi, modelHandle, constants.IFCSIUNIT);
  const storeys: IfcStoreyInfo[] = [];

  try {
    const storeyIds = vectorToIds(ifcApi.GetLineIDsWithType(modelHandle, constants.IFCBUILDINGSTOREY));
    for (const id of storeyIds) {
      const st = ifcApi.GetLine(modelHandle, id, false);
      if (!st) continue;
      const name = String(readVal(st.LongName) ?? readVal(st.Name) ?? `Storey #${id}`);
      const elevRaw = Number(readVal(st.Elevation) ?? 0);
      const elevationMeters = Number(((Number.isFinite(elevRaw) ? elevRaw : 0) * unitScale).toFixed(3));
      storeys.push({ expressId: id, name, elevationMeters });
    }
    storeys.sort((a, b) => a.elevationMeters - b.elevationMeters);
  } catch {
    // optional storeys
  }

  const gridAxes: IfcGridAxisLine[] = [];
  const seenKeys = new Set<string>();

  try {
    const gridIds = vectorToIds(ifcApi.GetLineIDsWithType(modelHandle, constants.IFCGRID));
    for (const gridId of gridIds) {
      const grid = ifcApi.GetLine(modelHandle, gridId, false);
      if (!grid) continue;
      const tf = getPlacementTransform3D(ifcApi, modelHandle, grid.ObjectPlacement);

      const groups: Array<{ group: "U" | "V" | "W"; list: unknown }> = [
        { group: "U", list: grid.UAxes },
        { group: "V", list: grid.VAxes },
        { group: "W", list: grid.WAxes },
      ];

      for (const { group, list } of groups) {
        if (!Array.isArray(list)) continue;
        for (let idx = 0; idx < list.length; idx++) {
          const axisLine = resolveLine(ifcApi, modelHandle, list[idx]);
          if (!axisLine) continue;
          const tag = String(readVal(axisLine.AxisTag) ?? `${group}${idx + 1}`).trim();
          const endpoints = extractCurveEndpoints(ifcApi, modelHandle, axisLine.AxisCurve);
          if (!endpoints) continue;

          const p1 = applyTransform3DToXY(endpoints.p1, tf, unitScale);
          const p2 = applyTransform3DToXY(endpoints.p2, tf, unitScale);
          if (Math.hypot(p2.x - p1.x, p2.y - p1.y) < 1e-4) continue;

          const dedupKey = `${tag}|${p1.x},${p1.y}|${p2.x},${p2.y}`;
          if (seenKeys.has(dedupKey)) continue;
          seenKeys.add(dedupKey);

          gridAxes.push({
            id: `ifc-grid-${gridId}-${group}-${idx}`,
            tag,
            axisGroup: group,
            p1,
            p2,
          });
        }
      }
    }
  } catch {
    // optional grids
  }

  return { gridAxes, storeys, unitScale };
}
