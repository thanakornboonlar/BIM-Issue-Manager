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
  if (field && typeof field === "object" && "value" in (field as Record<string, unknown>)) {
    return (field as { value: unknown }).value;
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

function readCoords2D(ptObj: Record<string, unknown> | null): { x: number; y: number } | null {
  if (!ptObj) return null;
  const coords = ptObj.Coordinates;
  if (!Array.isArray(coords) || coords.length < 2) return null;
  const x = Number(readVal(coords[0]));
  const y = Number(readVal(coords[1]));
  if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
  return { x, y };
}

function getPlacementTransform2D(
  ifcApi: IfcApiLike,
  modelHandle: number,
  placementRef: unknown,
  depth = 0
): { tx: number; ty: number; cos: number; sin: number } {
  const identity = { tx: 0, ty: 0, cos: 1, sin: 0 };
  if (!placementRef || depth > 10) return identity;

  const pl = resolveLine(ifcApi, modelHandle, placementRef);
  if (!pl) return identity;

  const parent = pl.PlacementRelTo
    ? getPlacementTransform2D(ifcApi, modelHandle, pl.PlacementRelTo, depth + 1)
    : identity;

  let lx = 0;
  let ly = 0;
  let lcos = 1;
  let lsin = 0;

  const rel = resolveLine(ifcApi, modelHandle, pl.RelativePlacement);
  if (rel) {
    const loc = readCoords2D(resolveLine(ifcApi, modelHandle, rel.Location));
    if (loc) {
      lx = loc.x;
      ly = loc.y;
    }
    const refDir = readCoords2D(resolveLine(ifcApi, modelHandle, rel.RefDirection));
    if (refDir) {
      const len = Math.hypot(refDir.x, refDir.y);
      if (len > 1e-8) {
        lcos = refDir.x / len;
        lsin = refDir.y / len;
      }
    }
  }

  return {
    tx: parent.tx + (lx * parent.cos - ly * parent.sin),
    ty: parent.ty + (lx * parent.sin + ly * parent.cos),
    cos: parent.cos * lcos - parent.sin * lsin,
    sin: parent.sin * lcos + parent.cos * lsin,
  };
}

function applyTransform2D(
  pt: { x: number; y: number },
  tf: { tx: number; ty: number; cos: number; sin: number },
  unitScale: number
): { x: number; y: number } {
  const wx = (tf.tx + pt.x * tf.cos - pt.y * tf.sin) * unitScale;
  const wy = (tf.ty + pt.x * tf.sin + pt.y * tf.cos) * unitScale;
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
  curveRef: unknown
): { p1: { x: number; y: number }; p2: { x: number; y: number } } | null {
  const curve = resolveLine(ifcApi, modelHandle, curveRef);
  if (!curve) return null;

  // 1. IfcPolyline
  if (Array.isArray(curve.Points) && curve.Points.length >= 2) {
    const first = readCoords2D(resolveLine(ifcApi, modelHandle, curve.Points[0]));
    const last = readCoords2D(resolveLine(ifcApi, modelHandle, curve.Points[curve.Points.length - 1]));
    if (first && last) return { p1: first, p2: last };
  }

  // 2. IfcTrimmedCurve wrapping IfcLine
  if (curve.BasisCurve) {
    const basis = resolveLine(ifcApi, modelHandle, curve.BasisCurve);
    const pnt = basis ? readCoords2D(resolveLine(ifcApi, modelHandle, basis.Pnt)) : null;
    const dirObj = basis ? resolveLine(ifcApi, modelHandle, basis.Dir) : null;
    const dirVec = dirObj ? resolveLine(ifcApi, modelHandle, dirObj.Orientation) : null;
    const ratios = dirVec && Array.isArray(dirVec.DirectionRatios) ? dirVec.DirectionRatios : null;

    if (pnt && ratios && ratios.length >= 2) {
      const dx = Number(readVal(ratios[0])) || 0;
      const dy = Number(readVal(ratios[1])) || 0;
      const t1Arr = Array.isArray(curve.Trim1) ? curve.Trim1 : [];
      const t2Arr = Array.isArray(curve.Trim2) ? curve.Trim2 : [];
      const pickPtOrParam = (arr: unknown[]) => {
        for (const item of arr) {
          const pt = readCoords2D(resolveLine(ifcApi, modelHandle, item));
          if (pt) return { kind: "pt" as const, pt };
          const num = Number(readVal(item));
          if (Number.isFinite(num)) return { kind: "param" as const, val: num };
        }
        return null;
      };
      const tr1 = pickPtOrParam(t1Arr);
      const tr2 = pickPtOrParam(t2Arr);
      const resolveTrim = (tr: ReturnType<typeof pickPtOrParam>, fallbackT: number) => {
        if (!tr) return { x: pnt.x + dx * fallbackT, y: pnt.y + dy * fallbackT };
        if (tr.kind === "pt") return tr.pt;
        return { x: pnt.x + dx * tr.val, y: pnt.y + dy * tr.val };
      };
      return { p1: resolveTrim(tr1, 0), p2: resolveTrim(tr2, 10) };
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
      const tf = getPlacementTransform2D(ifcApi, modelHandle, grid.ObjectPlacement);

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

          const p1 = applyTransform2D(endpoints.p1, tf, unitScale);
          const p2 = applyTransform2D(endpoints.p2, tf, unitScale);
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
