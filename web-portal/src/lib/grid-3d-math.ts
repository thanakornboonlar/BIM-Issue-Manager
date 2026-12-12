import type { IfcGridAxisLine } from "./types";

export type GridDimensionMode = "both" | "bay" | "off";
export type GridDimensionUnit = "m" | "mm";

export interface Grid2dPoint {
  x: number;
  y: number;
}

export interface GridLineSegment {
  id: string;
  tag: string;
  axisGroup: "U" | "V" | "W";
  p1: Grid2dPoint;
  p2: Grid2dPoint;
}

export interface GridBubblePlacement {
  tag: string;
  pos: Grid2dPoint;
  lineEnd: Grid2dPoint;
  dirOut: Grid2dPoint;
  axisGroup: "U" | "V" | "W";
}

export interface GridDimensionSpan {
  p1: Grid2dPoint;
  p2: Grid2dPoint;
  ext1A: Grid2dPoint;
  ext1B: Grid2dPoint;
  ext2A: Grid2dPoint;
  ext2B: Grid2dPoint;
  distanceMeters: number;
  label: string;
  isTotal: boolean;
  axisGroup: "U" | "V" | "W";
}

export interface Grid3dLayout {
  lines: GridLineSegment[];
  bubbles: GridBubblePlacement[];
  dimensions: GridDimensionSpan[];
  bubbleRadiusMeters: number;
}

export function formatGridDimensionLabel(
  meters: number,
  unit: GridDimensionUnit,
  totalPrefix?: string
): string {
  const safe = Math.max(0, Number.isFinite(meters) ? meters : 0);
  const formatted =
    unit === "mm" ? Math.round(safe * 1000).toLocaleString("en-US") : `${safe.toFixed(2)} m`;
  return totalPrefix ? `${totalPrefix} ${formatted}` : formatted;
}

interface ProjectedAxis {
  axis: IfcGridAxisLine;
  u: Grid2dPoint;
  n: Grid2dPoint;
  s: number;
  tMin: number;
  tMax: number;
  length: number;
}

function dot2(a: Grid2dPoint, b: Grid2dPoint): number {
  return a.x * b.x + a.y * b.y;
}

function ptFromST(u: Grid2dPoint, n: Grid2dPoint, t: number, s: number): Grid2dPoint {
  return { x: u.x * t + n.x * s, y: u.y * t + n.y * s };
}

function median(values: number[]): number {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor(sorted.length / 2)];
}

/**
 * Builds a clean, Revit/CAD-style 3D grid layout with 4-sided grid bubbles,
 * leader stubs, and architectural bay + total dimension chains in BIM XY meters.
 */
export function build3dGridLayout(
  axes: readonly IfcGridAxisLine[],
  options: {
    dimMode?: GridDimensionMode;
    unit?: GridDimensionUnit;
    totalPrefix?: string;
  } = {}
): Grid3dLayout {
  const dimMode = options.dimMode ?? "both";
  const unit = options.unit ?? "m";
  const totalPrefix = options.totalPrefix ?? "TOTAL";

  const families: Array<{ u: Grid2dPoint; n: Grid2dPoint; members: ProjectedAxis[] }> = [];

  for (const ax of axes) {
    const dx = ax.p2.x - ax.p1.x;
    const dy = ax.p2.y - ax.p1.y;
    const length = Math.hypot(dx, dy);
    if (!Number.isFinite(length) || length < 1e-3) continue;

    let ux = dx / length;
    let uy = dy / length;
    if (ux < -1e-6 || (Math.abs(ux) <= 1e-6 && uy < 0)) {
      ux = -ux;
      uy = -uy;
    }

    let family = families.find((f) => Math.abs(f.u.x * ux + f.u.y * uy) > 0.995);
    if (!family) {
      const u = { x: ux, y: uy };
      const n = { x: -uy, y: ux };
      family = { u, n, members: [] };
      families.push(family);
    }

    const t1 = dot2(ax.p1, family.u);
    const t2 = dot2(ax.p2, family.u);
    const tMin = Math.min(t1, t2);
    const tMax = Math.max(t1, t2);
    const s = dot2(ax.p1, family.n);

    family.members.push({
      axis: ax,
      u: family.u,
      n: family.n,
      s,
      tMin,
      tMax,
      length,
    });
  }

  // Deduplicate near-coincident parallel axes (< 5cm apart) while keeping the longer span
  const cleanedFamilies = families.map((fam) => {
    const sorted = [...fam.members].sort((a, b) => a.s - b.s);
    const deduped: ProjectedAxis[] = [];
    for (const m of sorted) {
      const prev = deduped[deduped.length - 1];
      if (prev && Math.abs(m.s - prev.s) < 0.05) {
        if (m.length > prev.length) deduped[deduped.length - 1] = m;
        continue;
      }
      deduped.push(m);
    }
    return { ...fam, members: deduped };
  });

  // Compute responsive bubble radius from median adjacent bay spacing
  const spacings: number[] = [];
  for (const fam of cleanedFamilies) {
    for (let i = 0; i < fam.members.length - 1; i++) {
      const gap = fam.members[i + 1].s - fam.members[i].s;
      if (gap >= 0.4) spacings.push(gap);
    }
  }
  const medGap = median(spacings);
  const R =
    medGap > 0
      ? Math.max(0.75, Math.min(1.35, medGap * 0.16))
      : 1.05;

  const lines: GridLineSegment[] = [];
  const bubbles: GridBubblePlacement[] = [];
  const dimensions: GridDimensionSpan[] = [];

  for (const fam of cleanedFamilies) {
    const { u, n, members } = fam;
    if (members.length === 0) continue;

    let famTMin = Infinity;
    let famTMax = -Infinity;
    for (const m of members) {
      if (m.tMin < famTMin) famTMin = m.tMin;
      if (m.tMax > famTMax) famTMax = m.tMax;
      const p1 = ptFromST(u, n, m.tMin, m.s);
      const p2 = ptFromST(u, n, m.tMax, m.s);
      lines.push({
        id: m.axis.id,
        tag: m.axis.tag,
        axisGroup: m.axis.axisGroup,
        p1,
        p2,
      });

      const dirMin = { x: -u.x, y: -u.y };
      const dirMax = { x: u.x, y: u.y };

      // Leader stubs stop cleanly at bubble rim; bubbles sit just outside each axis end
      bubbles.push({
        tag: m.axis.tag,
        lineEnd: p1,
        pos: ptFromST(u, n, m.tMin - 1.75 * R, m.s),
        dirOut: dirMin,
        axisGroup: m.axis.axisGroup,
      });
      bubbles.push({
        tag: m.axis.tag,
        lineEnd: p2,
        pos: ptFromST(u, n, m.tMax + 1.75 * R, m.s),
        dirOut: dirMax,
        axisGroup: m.axis.axisGroup,
      });
    }

    if (dimMode === "off" || members.length < 2) continue;

    const baySides: Array<{ tDim: number; extStart: number; extEnd: number; totDim: number; totExtEnd: number }> = [
      {
        tDim: famTMin - 3.55 * R,
        extStart: famTMin - 2.95 * R,
        extEnd: famTMin - 3.9 * R,
        totDim: famTMin - 5.15 * R,
        totExtEnd: famTMin - 5.55 * R,
      },
      {
        tDim: famTMax + 3.55 * R,
        extStart: famTMax + 2.95 * R,
        extEnd: famTMax + 3.9 * R,
        totDim: famTMax + 5.15 * R,
        totExtEnd: famTMax + 5.55 * R,
      },
    ];

    for (const side of baySides) {
      for (let i = 0; i < members.length - 1; i++) {
        const a = members[i];
        const b = members[i + 1];
        const dist = b.s - a.s;
        if (dist < 0.05) continue;
        dimensions.push({
          p1: ptFromST(u, n, side.tDim, a.s),
          p2: ptFromST(u, n, side.tDim, b.s),
          ext1A: ptFromST(u, n, side.extStart, a.s),
          ext1B: ptFromST(u, n, side.extEnd, a.s),
          ext2A: ptFromST(u, n, side.extStart, b.s),
          ext2B: ptFromST(u, n, side.extEnd, b.s),
          distanceMeters: dist,
          label: formatGridDimensionLabel(dist, unit),
          isTotal: false,
          axisGroup: a.axis.axisGroup,
        });
      }

      if (dimMode === "both") {
        const first = members[0];
        const last = members[members.length - 1];
        const totalDist = last.s - first.s;
        if (totalDist >= 0.05) {
          dimensions.push({
            p1: ptFromST(u, n, side.totDim, first.s),
            p2: ptFromST(u, n, side.totDim, last.s),
            ext1A: ptFromST(u, n, side.extEnd, first.s),
            ext1B: ptFromST(u, n, side.totExtEnd, first.s),
            ext2A: ptFromST(u, n, side.extEnd, last.s),
            ext2B: ptFromST(u, n, side.totExtEnd, last.s),
            distanceMeters: totalDist,
            label: formatGridDimensionLabel(totalDist, unit, totalPrefix),
            isTotal: true,
            axisGroup: first.axis.axisGroup,
          });
        }
      }
    }
  }

  return { lines, bubbles, dimensions, bubbleRadiusMeters: R };
}
