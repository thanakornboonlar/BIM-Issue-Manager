import { Line3, Ray, Triangle, Vector3 } from "three";
import { threeToBimMeters } from "./coord-3d";
import { matchesSelection } from "./clash-selection-matcher";
import type { ClashResult, ClashTest, Point, SelectionSet } from "./clash-xml-parser";
import type { BatchedElementRange, MergedIfcBatch } from "./ifc-mesh-batcher";
import type { IfcGridAxisLine, IfcStoreyInfo, OriginOffset, IssueCameraPose } from "./types";

export type ClashBatch = Pick<MergedIfcBatch, "positions" | "indices" | "discipline" | "elementRanges"> & {
  modelId: string;
  modelName: string;
};
export interface GeometryContext {
  batches: ClashBatch[];
  anchor: Point;
  origin: OriginOffset;
  storeys: IfcStoreyInfo[];
  grids: IfcGridAxisLine[];
}
const axes = ["x", "y", "z"] as const;
const eps = 1e-8;
const vector = (p: Point) => new Vector3(p.x, p.y, p.z);
const plain = (v: Point) => ({ x: v.x, y: v.y, z: v.z });
export function clashViewpoint(point: Point): IssueCameraPose {
  const length = Math.hypot(3, 3, 2.5);
  return {
    isPerspective: true,
    fov: 48,
    posX: point.x + 3,
    posY: point.y - 3,
    posZ: point.z + 2.5,
    dirX: -3 / length,
    dirY: 3 / length,
    dirZ: -2.5 / length,
    upX: 0,
    upY: 0,
    upZ: 1,
    sectionBox: {
      minX: point.x - 3,
      minY: point.y - 3,
      minZ: point.z - 2.8,
      maxX: point.x + 3,
      maxY: point.y + 3,
      maxZ: point.z + 2.8,
    },
  };
}
export function spatialLocation(p: Point, storeys: IfcStoreyInfo[], grids: IfcGridAxisLine[]) {
  const level =
    [...storeys]
      .sort((a, b) => b.elevationMeters - a.elevationMeters)
      .find((s) => s.elevationMeters <= p.z + 0.001)?.name ?? "";
  const nearest = new Map<string, { tag: string; d: number }>();
  for (const g of grids) {
    const dx = g.p2.x - g.p1.x,
      dy = g.p2.y - g.p1.y;
    const length = Math.hypot(dx, dy);
    if (!length) continue;
    const d = Math.abs(dx * (p.y - g.p1.y) - dy * (p.x - g.p1.x)) / length;
    if (d < (nearest.get(g.axisGroup)?.d ?? Infinity)) nearest.set(g.axisGroup, { tag: g.tag, d });
  }
  return { level, gridLocation: ["U", "V", "W"].flatMap((k) => nearest.get(k)?.tag ?? []).join("-") };
}
function edges(t: Triangle) {
  return [new Line3(t.a, t.b), new Line3(t.b, t.c), new Line3(t.c, t.a)];
}
// Three's ray/triangle test clips each finite edge to the opposite triangle.
// Coplanar triangles need a separate closest-edge / containment check.
export function triangleContact(a: Triangle, b: Triangle, clearance = 0) {
  for (const k of axes) {
    if (
      Math.max(a.a[k], a.b[k], a.c[k]) + clearance + eps < Math.min(b.a[k], b.b[k], b.c[k]) ||
      Math.max(b.a[k], b.b[k], b.c[k]) + clearance + eps < Math.min(a.a[k], a.b[k], a.c[k])
    )
      return null;
  }
  if (a.getArea() < eps * eps || b.getArea() < eps * eps) return null;
  let bestDistance = Infinity;
  let bestPoint = new Vector3();
  function consider(p: Vector3, q: Vector3) {
    const d = p.distanceTo(q);
    if (d < bestDistance) {
      bestDistance = d;
      bestPoint = p.clone().lerp(q, 0.5);
    }
  }
  for (const [source, target] of [
    [a, b],
    [b, a],
  ]) {
    for (const edge of edges(source)) {
      const dir = edge.delta(new Vector3());
      const length = dir.length();
      if (!length) continue;
      const ray = new Ray(edge.start, dir.normalize());
      const hit = ray.intersectTriangle(target.a, target.b, target.c, false, new Vector3());
      if (hit && edge.start.distanceTo(hit) <= length + eps) return { point: plain(hit), distance: 0 };
      consider(edge.start, target.closestPointToPoint(edge.start, new Vector3()));
      for (const other of edges(target)) {
        const p = new Vector3(),
          q = new Vector3();
        ray.distanceSqToSegment(other.start, other.end, p, q);
        if (p.distanceTo(edge.start) <= length + eps) consider(p, q);
      }
    }
  }
  return bestDistance <= clearance + eps ? { point: plain(bestPoint), distance: bestDistance } : null;
}
type Entry = { b: ClashBatch; r: BatchedElementRange; key: string };
function triangle(e: Entry, i: number) {
  const vertex = (j: number) => new Vector3().fromArray(e.b.positions, 3 * e.b.indices[i + j]);
  return new Triangle(vertex(0), vertex(1), vertex(2));
}
function insideClosedSurface(point: Vector3, entry: Entry) {
  const depths: number[] = [];
  // An oblique ray avoids axis-aligned IFC faces. Count coincident hits just once.
  const ray = new Ray(point, new Vector3(0.813, 0.473, 0.339).normalize());
  for (let i = entry.r.indexStart; i < entry.r.indexStart + entry.r.indexCount; i += 3) {
    const t = triangle(entry, i),
      hit = ray.intersectTriangle(t.a, t.b, t.c, false, new Vector3());
    if (hit) depths.push(hit.distanceTo(point));
  }
  depths.sort((a, b) => a - b);
  return depths.filter((d, i) => d > eps && (!i || d - depths[i - 1] > eps)).length % 2 === 1;
}
function hasClosedTopology(entry: Entry) {
  const edges = new Map<string, number>();
  const key = (p: Vector3) => [p.x, p.y, p.z].join(",");
  for (let i = entry.r.indexStart; i < entry.r.indexStart + entry.r.indexCount; i += 3) {
    const t = triangle(entry, i),
      vertices = [key(t.a), key(t.b), key(t.c)];
    for (let j = 0; j < 3; j++) {
      const k = [vertices[j], vertices[(j + 1) % 3]].sort().join("/");
      edges.set(k, (edges.get(k) ?? 0) + 1);
    }
  }
  return edges.size > 0 && Array.from(edges.values()).every((count) => count === 2);
}
// AABB overlap is only a broad-phase bound. Project onto both sets of surface
// normals to obtain a tighter penetration estimate for rotated IFC elements.
function penetrationEstimate(a: Entry, b: Entry, cap: number) {
  const points = (e: Entry) => {
    const vertices = new Set(e.b.indices.subarray(e.r.indexStart, e.r.indexStart + e.r.indexCount));
    return Array.from(vertices, (i) => new Vector3().fromArray(e.b.positions, 3 * i));
  };
  const left = points(a),
    right = points(b),
    tested = new Set<string>();
  let depth = Math.max(0, cap);
  for (const entry of [a, b])
    for (let i = entry.r.indexStart; i < entry.r.indexStart + entry.r.indexCount && depth > eps; i += 3) {
      const normal = triangle(entry, i).getNormal(new Vector3());
      if (normal.lengthSq() < eps) continue;
      if (normal.x < 0 || (!normal.x && normal.y < 0)) normal.negate();
      const key = normal
        .toArray()
        .map((v) => v.toFixed(5))
        .join(",");
      if (tested.has(key)) continue;
      tested.add(key);
      const interval = (vertices: Vector3[]) => {
        let min = Infinity,
          max = -Infinity;
        for (const v of vertices) {
          const d = v.dot(normal);
          min = Math.min(min, d);
          max = Math.max(max, d);
        }
        return { min, max };
      };
      const l = interval(left),
        r = interval(right);
      depth = Math.min(depth, l.max - r.min, r.max - l.min);
    }
  return Math.max(0, depth);
}
export function overlapDepth(a: BatchedElementRange, b: BatchedElementRange) {
  return Math.min(
    ...axes.map((k) => Math.min(a.boundsMax[k], b.boundsMax[k]) - Math.max(a.boundsMin[k], b.boundsMin[k])),
  );
}
function cells(r: BatchedElementRange, pad: number) {
  const lo = axes.map((k) => Math.floor((r.boundsMin[k] - pad) / 3)),
    hi = axes.map((k) => Math.floor((r.boundsMax[k] + pad) / 3));
  if ((hi[0] - lo[0] + 1) * (hi[1] - lo[1] + 1) * (hi[2] - lo[2] + 1) > 4096) return null;
  const keys: string[] = [];
  for (let x = lo[0]; x <= hi[0]; x++)
    for (let y = lo[1]; y <= hi[1]; y++) for (let z = lo[2]; z <= hi[2]; z++) keys.push([x, y, z].join(","));
  return keys;
}
export function runClashTest(
  test: ClashTest,
  sets: SelectionSet[],
  ctx: GeometryContext,
  progress: (pct: number) => void,
  matched?: (left: number, right: number) => void,
) {
  const leftRule = sets.find((s) => s.locator === test.leftLocator),
    rightRule = sets.find((s) => s.locator === test.rightLocator);
  if (!leftRule || !rightRule) throw new Error("Missing selection set: " + test.name);
  // A symmetric test compares distinct elements in the same selection set (e.g. CT24).
  if (!["hard", "hard_conservative", "clearance"].includes(test.testType))
    throw new Error("Unsupported test type: " + test.testType);
  const left: Entry[] = [],
    right: Entry[] = [];
  for (const b of ctx.batches)
    for (const r of b.elementRanges) {
      const entry = { b, r, key: b.modelId + ":" + r.expressId };
      if (matchesSelection(leftRule, r, b.discipline)) left.push(entry);
      if (matchesSelection(rightRule, r, b.discipline)) right.push(entry);
    }
  matched?.(new Set(left.map((e) => e.key)).size, new Set(right.map((e) => e.key)).size);
  const pad = test.testType === "clearance" ? test.toleranceMeters : 0;
  const hash = new Map<string, Entry[]>(),
    large: Entry[] = [];
  for (const e of right) {
    const keys = cells(e.r, pad);
    if (!keys) large.push(e);
    else
      for (const k of keys) {
        const bucket = hash.get(k);
        if (bucket) bucket.push(e);
        else hash.set(k, [e]);
      }
  }
  const results: ClashResult[] = [],
    found = new Set<string>();
  const closed = new Map<Entry, boolean>();
  const contains = (solid: Entry, p: Vector3) => {
    if (!closed.has(solid)) closed.set(solid, hasClosedTopology(solid));
    return closed.get(solid) && insideClosedSurface(p, solid);
  };
  let last = -1;
  for (const [i, a] of left.entries()) {
    const pct = Math.floor((i * 100) / left.length);
    if (pct !== last) {
      progress(pct);
      last = pct;
    }
    const keys = cells(a.r, 0);
    const candidates = new Set(keys ? large : right);
    if (keys)
      for (const key of keys) {
        for (const candidate of hash.get(key) ?? []) candidates.add(candidate);
      }
    for (const b of candidates) {
      const pair = JSON.stringify([a.key, b.key].sort());
      const depth = overlapDepth(a.r, b.r);
      if (a.key === b.key || found.has(pair) || depth < (pad ? -pad : test.toleranceMeters) - eps) continue;
      let point: Point | undefined;
      for (let ai = a.r.indexStart; !point && ai < a.r.indexStart + a.r.indexCount; ai += 3) {
        const at = triangle(a, ai);
        for (let bi = b.r.indexStart; bi < b.r.indexStart + b.r.indexCount; bi += 3) {
          const hit = triangleContact(at, triangle(b, bi), pad);
          if (hit) {
            point = hit.point;
            break;
          }
        }
      }
      if (!point) {
        const pa = triangle(a, a.r.indexStart).a,
          pb = triangle(b, b.r.indexStart).a;
        if (contains(b, pa)) point = plain(pa);
        else if (contains(a, pb)) point = plain(pb);
      }
      if (!point) continue;
      const penetration = penetrationEstimate(a, b, depth);
      if (test.testType !== "clearance" && penetration + eps < test.toleranceMeters) continue;
      found.add(pair);
      const pin = threeToBimMeters(vector(point).add(vector(ctx.anchor)), ctx.origin);
      const sides = [a, b].map((e) => ({
        key: e.key,
        elementId: Number(e.r.revitElementId) || e.r.expressId,
        idKind: Number(e.r.revitElementId) > 0 ? "revit" as const : "ifcExpress" as const,
        ifcGlobalId: e.r.globalId,
        model: e.b.modelName,
        name: e.r.name,
        category: e.r.ifcType,
      }));
      const cameraPose = clashViewpoint(pin);
      results.push({
        cameraPose,
        sectionBox: cameraPose.sectionBox,
        id: pair,
        testGuid: test.guid,
        name: "Clash " + (results.length + 1),
        status: "New",
        pointMeters: pin,
        contactPointThree: point,
        penetrationMeters: penetration,
        sides,
        ...spatialLocation(pin, ctx.storeys, ctx.grids),
        assignedTo: test.defaultAssignee,
        foundAt: new Date().toISOString(),
      });
    }
  }
  progress(100);
  return results;
}
export type GroupMode = "Ungrouped" | "Level + Grid" | "Side A Element" | "Proximity" | "Report groups";
export function groupClashes(rows: ClashResult[], mode: GroupMode) {
  const groups = new Map<string, ClashResult[]>();
  const parents = rows.map((_, i) => i);
  function root(i: number): number {
    while (parents[i] !== i) {
      parents[i] = parents[parents[i]];
      i = parents[i];
    }
    return i;
  }
  if (mode === "Proximity") {
    const bins = new Map<string, number[]>();
    rows.forEach((row, i) => {
      const p = row.pointMeters;
      if (!p) return;
      const x = Math.floor(p.x / 1.5),
        y = Math.floor(p.y / 1.5),
        z = Math.floor(p.z / 1.5);
      for (let a = x - 1; a <= x + 1; a++)
        for (let b = y - 1; b <= y + 1; b++)
          for (let c = z - 1; c <= z + 1; c++) {
            for (const j of bins.get([a, b, c].join(",")) ?? []) {
              const q = rows[j].pointMeters!;
              if (Math.hypot(p.x - q.x, p.y - q.y, p.z - q.z) <= 1.5) parents[root(i)] = root(j);
            }
          }
      const k = [x, y, z].join(","),
        bucket = bins.get(k);
      if (bucket) bucket.push(i);
      else bins.set(k, [i]);
    });
  }
  rows.forEach((r, i) => {
    const key =
      mode === "Level + Grid"
        ? [r.level, r.gridLocation].join(" / ")
        : mode === "Side A Element"
          ? r.sides[0]?.key
          : mode === "Proximity"
            ? rows[root(i)].id
            : mode === "Report groups"
              ? (r.groupGuid ?? r.groupName)
              : r.id;
    const k = key || r.id;
    const group = groups.get(k);
    if (group) group.push(r);
    else groups.set(k, [r]);
  });
  return groups;
}
