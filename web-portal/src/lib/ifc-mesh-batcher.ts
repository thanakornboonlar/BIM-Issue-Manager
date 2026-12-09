export interface RawIfcSubMesh {
  pos: Float32Array;
  norm: Float32Array;
  idxCopy: Uint32Array;
  matArr: number[];
  r: number;
  g: number;
  b: number;
  opacity: number;
  discipline: string;
  expId: number;
  revitTag: string;
  globalId?: string;
  ifcTypeName: string;
  elemName: string;
}

export interface BatchedElementRange {
  expressId: number;
  revitElementId: string;
  globalId?: string;
  ifcType: string;
  name: string;
  indexStart: number;
  indexCount: number;
  center: { x: number; y: number; z: number };
  boundsMin: { x: number; y: number; z: number };
  boundsMax: { x: number; y: number; z: number };
}

export interface MergedIfcBatch {
  batchKey: string;
  discipline: string;
  r: number;
  g: number;
  b: number;
  opacity: number;
  doubleSided: boolean;
  positions: Float32Array;
  normals: Float32Array;
  indices: Uint32Array;
  elementRanges: BatchedElementRange[];
}

function mat3Determinant(m: number[]): number {
  const a00 = m[0], a01 = m[4], a02 = m[8];
  const a10 = m[1], a11 = m[5], a12 = m[9];
  const a20 = m[2], a21 = m[6], a22 = m[10];
  return (
    a00 * (a11 * a22 - a12 * a21) -
    a01 * (a10 * a22 - a12 * a20) +
    a02 * (a10 * a21 - a11 * a20)
  );
}

/**
 * Merges raw streamed IFC sub-meshes into a small set of draw-call batches
 * grouped by (discipline, quantized color/opacity, handedness), while transforming
 * vertices in Float64 around `anchor` and preserving per-element index ranges.
 */
export function batchIfcSubMeshes(
  rawMeshes: RawIfcSubMesh[],
  anchor: { x: number; y: number; z: number }
): MergedIfcBatch[] {
  interface Bucket {
    batchKey: string;
    discipline: string;
    r: number;
    g: number;
    b: number;
    opacity: number;
    doubleSided: boolean;
    items: RawIfcSubMesh[];
    totalFloats: number;
    totalIndices: number;
  }

  const buckets = new Map<string, Bucket>();

  for (const rm of rawMeshes) {
    if (rm.pos.length === 0 || rm.idxCopy.length === 0) continue;
    const r255 = Math.min(255, Math.max(0, Math.round(rm.r * 255)));
    const g255 = Math.min(255, Math.max(0, Math.round(rm.g * 255)));
    const b255 = Math.min(255, Math.max(0, Math.round(rm.b * 255)));
    const a255 = Math.min(255, Math.max(0, Math.round(rm.opacity * 255)));
    const doubleSided = mat3Determinant(rm.matArr) < 0;
    const key = `${rm.discipline}|${r255}_${g255}_${b255}_${a255}_${doubleSided ? "ds" : "fs"}`;

    let bucket = buckets.get(key);
    if (!bucket) {
      bucket = {
        batchKey: key,
        discipline: rm.discipline,
        r: r255 / 255,
        g: g255 / 255,
        b: b255 / 255,
        opacity: a255 / 255,
        doubleSided,
        items: [],
        totalFloats: 0,
        totalIndices: 0,
      };
      buckets.set(key, bucket);
    }
    bucket.items.push(rm);
    bucket.totalFloats += rm.pos.length;
    bucket.totalIndices += rm.idxCopy.length;
  }

  const out: MergedIfcBatch[] = [];

  for (const bucket of buckets.values()) {
    const positions = new Float32Array(bucket.totalFloats);
    const normals = new Float32Array(bucket.totalFloats);
    const indices = new Uint32Array(bucket.totalIndices);
    const elementRanges: BatchedElementRange[] = [];

    let vertOffset = 0;
    let indexCursor = 0;

    for (const rm of bucket.items) {
      const m = rm.matArr;
      const tx = m[12] - anchor.x;
      const ty = m[13] - anchor.y;
      const tz = m[14] - anchor.z;

      const m0 = m[0], m1 = m[1], m2 = m[2];
      const m4 = m[4], m5 = m[5], m6 = m[6];
      const m8 = m[8], m9 = m[9], m10 = m[10];

      const numVerts = Math.floor(rm.pos.length / 3);
      let minX = Infinity, minY = Infinity, minZ = Infinity;
      let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;

      for (let v = 0; v < numVerts; v++) {
        const i3 = v * 3;
        const lx = rm.pos[i3];
        const ly = rm.pos[i3 + 1];
        const lz = rm.pos[i3 + 2];

        const wx = m0 * lx + m4 * ly + m8 * lz + tx;
        const wy = m1 * lx + m5 * ly + m9 * lz + ty;
        const wz = m2 * lx + m6 * ly + m10 * lz + tz;

        const out3 = (vertOffset + v) * 3;
        positions[out3] = wx;
        positions[out3 + 1] = wy;
        positions[out3 + 2] = wz;

        if (wx < minX) minX = wx;
        if (wx > maxX) maxX = wx;
        if (wy < minY) minY = wy;
        if (wy > maxY) maxY = wy;
        if (wz < minZ) minZ = wz;
        if (wz > maxZ) maxZ = wz;

        const nlx = rm.norm[i3];
        const nly = rm.norm[i3 + 1];
        const nlz = rm.norm[i3 + 2];
        let wnx = m0 * nlx + m4 * nly + m8 * nlz;
        let wny = m1 * nlx + m5 * nly + m9 * nlz;
        let wnz = m2 * nlx + m6 * nly + m10 * nlz;
        const nLen = Math.hypot(wnx, wny, wnz);
        if (nLen > 1e-8) {
          wnx /= nLen;
          wny /= nLen;
          wnz /= nLen;
        }
        normals[out3] = wnx;
        normals[out3 + 1] = wny;
        normals[out3 + 2] = wnz;
      }

      const idxLen = rm.idxCopy.length;
      for (let j = 0; j < idxLen; j++) {
        indices[indexCursor + j] = rm.idxCopy[j] + vertOffset;
      }

      if (Number.isFinite(minX)) {
        elementRanges.push({
          expressId: rm.expId,
          revitElementId: rm.revitTag,
          globalId: rm.globalId,
          ifcType: rm.ifcTypeName,
          name: rm.elemName,
          indexStart: indexCursor,
          indexCount: idxLen,
          center: {
            x: (minX + maxX) * 0.5,
            y: (minY + maxY) * 0.5,
            z: (minZ + maxZ) * 0.5,
          },
          boundsMin: { x: minX, y: minY, z: minZ },
          boundsMax: { x: maxX, y: maxY, z: maxZ },
        });
      }

      vertOffset += numVerts;
      indexCursor += idxLen;
    }

    out.push({
      batchKey: bucket.batchKey,
      discipline: bucket.discipline,
      r: bucket.r,
      g: bucket.g,
      b: bucket.b,
      opacity: bucket.opacity,
      doubleSided: bucket.doubleSided,
      positions,
      normals,
      indices,
      elementRanges,
    });
  }

  return out;
}

/**
 * Binary-searches sorted `elementRanges` to resolve the BIM element struck at `faceIndex`.
 */
export function findElementRangeByFaceIndex(
  ranges: BatchedElementRange[],
  faceIndex: number
): BatchedElementRange | null {
  if (!ranges || ranges.length === 0 || faceIndex < 0) return null;
  const target = faceIndex * 3;
  let lo = 0;
  let hi = ranges.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    const r = ranges[mid];
    if (target < r.indexStart) {
      hi = mid - 1;
    } else if (target >= r.indexStart + r.indexCount) {
      lo = mid + 1;
    } else {
      return r;
    }
  }
  return null;
}

/**
 * Filters out triangles belonging to `hiddenExpressIds`.
 * Returns `origIndices` directly (zero-copy) when nothing in this batch is hidden.
 */
export function buildFilteredIndices(
  origIndices: Uint32Array,
  ranges: BatchedElementRange[],
  hiddenExpressIds: Set<number>
): Uint32Array {
  if (hiddenExpressIds.size === 0) return origIndices;

  let hasHidden = false;
  let totalVisible = 0;
  for (const r of ranges) {
    if (hiddenExpressIds.has(r.expressId)) {
      hasHidden = true;
    } else {
      totalVisible += r.indexCount;
    }
  }
  if (!hasHidden) return origIndices;

  const out = new Uint32Array(totalVisible);
  let cursor = 0;
  for (const r of ranges) {
    if (hiddenExpressIds.has(r.expressId)) continue;
    out.set(origIndices.subarray(r.indexStart, r.indexStart + r.indexCount), cursor);
    cursor += r.indexCount;
  }
  return out;
}

/**
 * Extracts triangle indices for highlighted/isolated `targetExpressIds`.
 */
export function extractElementSliceIndices(
  origIndices: Uint32Array,
  ranges: BatchedElementRange[],
  targetExpressIds: Set<number>
): Uint32Array {
  if (targetExpressIds.size === 0) return new Uint32Array(0);

  let totalCount = 0;
  for (const r of ranges) {
    if (targetExpressIds.has(r.expressId)) {
      totalCount += r.indexCount;
    }
  }
  if (totalCount === 0) return new Uint32Array(0);

  const out = new Uint32Array(totalCount);
  let cursor = 0;
  for (const r of ranges) {
    if (!targetExpressIds.has(r.expressId)) continue;
    out.set(origIndices.subarray(r.indexStart, r.indexStart + r.indexCount), cursor);
    cursor += r.indexCount;
  }
  return out;
}

/**
 * Builds standalone position/normal buffers from a triangle slice so temporary
 * highlight overlays can be `.dispose()`d without touching shared batch attributes.
 */
export function buildStandaloneOverlayArrays(
  batchPositions: Float32Array,
  batchNormals: Float32Array,
  sliceIndices: Uint32Array
): { positions: Float32Array; normals: Float32Array } {
  const count = sliceIndices.length;
  const positions = new Float32Array(count * 3);
  const normals = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) {
    const src3 = sliceIndices[i] * 3;
    const dst3 = i * 3;
    positions[dst3] = batchPositions[src3];
    positions[dst3 + 1] = batchPositions[src3 + 1];
    positions[dst3 + 2] = batchPositions[src3 + 2];
    normals[dst3] = batchNormals[src3];
    normals[dst3 + 1] = batchNormals[src3 + 1];
    normals[dst3 + 2] = batchNormals[src3 + 2];
  }
  return { positions, normals };
}

export interface Ray3Like {
  origin: { x: number; y: number; z: number };
  direction: { x: number; y: number; z: number };
}

export interface BatchedTriangleHit {
  distanceLocal: number;
  faceIndex: number;
  pointLocal: { x: number; y: number; z: number };
  element: BatchedElementRange;
}

/**
 * Slab ray-AABB test returning the nearest non-negative entry distance along `ray`,
 * or `0` when the origin starts inside the box, or `null` if the box is missed/behind.
 */
export function rayIntersectsAabb(
  ray: Ray3Like,
  min: { x: number; y: number; z: number },
  max: { x: number; y: number; z: number }
): number | null {
  const ox = ray.origin.x;
  const oy = ray.origin.y;
  const oz = ray.origin.z;
  const dx = ray.direction.x;
  const dy = ray.direction.y;
  const dz = ray.direction.z;

  let tMin = 0;
  let tMax = Infinity;

  if (Math.abs(dx) < 1e-12) {
    if (ox < min.x || ox > max.x) return null;
  } else {
    const inv = 1 / dx;
    let t0 = (min.x - ox) * inv;
    let t1 = (max.x - ox) * inv;
    if (t0 > t1) {
      const tmp = t0;
      t0 = t1;
      t1 = tmp;
    }
    if (t0 > tMin) tMin = t0;
    if (t1 < tMax) tMax = t1;
    if (tMax < tMin) return null;
  }

  if (Math.abs(dy) < 1e-12) {
    if (oy < min.y || oy > max.y) return null;
  } else {
    const inv = 1 / dy;
    let t0 = (min.y - oy) * inv;
    let t1 = (max.y - oy) * inv;
    if (t0 > t1) {
      const tmp = t0;
      t0 = t1;
      t1 = tmp;
    }
    if (t0 > tMin) tMin = t0;
    if (t1 < tMax) tMax = t1;
    if (tMax < tMin) return null;
  }

  if (Math.abs(dz) < 1e-12) {
    if (oz < min.z || oz > max.z) return null;
  } else {
    const inv = 1 / dz;
    let t0 = (min.z - oz) * inv;
    let t1 = (max.z - oz) * inv;
    if (t0 > t1) {
      const tmp = t0;
      t0 = t1;
      t1 = tmp;
    }
    if (t0 > tMin) tMin = t0;
    if (t1 < tMax) tMax = t1;
    if (tMax < tMin) return null;
  }

  return tMax >= 0 ? tMin : null;
}

/**
 * Fast AABB-filtered triangle raycaster for merged IFC batches.
 * Eliminates >95% of triangles on large models by testing each element's local AABB
 * first, sorting hit candidates front-to-back, and stopping as soon as an element's
 * AABB entry distance exceeds the closest accepted triangle hit.
 */
export function raycastBatchedElementRanges(
  localRay: Ray3Like,
  positions: Float32Array,
  indices: Uint32Array | Uint16Array,
  elementRanges: readonly BatchedElementRange[],
  options?: {
    doubleSided?: boolean;
    isLocalPointAccepted?: (x: number, y: number, z: number) => boolean;
  }
): BatchedTriangleHit | null {
  if (elementRanges.length === 0 || indices.length < 3) return null;

  const candidates: Array<{ range: BatchedElementRange; tMin: number }> = [];
  for (let idx = 0; idx < elementRanges.length; idx++) {
    const r = elementRanges[idx];
    if (r.indexCount < 3) continue;
    const tMin = rayIntersectsAabb(localRay, r.boundsMin, r.boundsMax);
    if (tMin !== null) {
      candidates.push({ range: r, tMin });
    }
  }
  if (candidates.length === 0) return null;
  if (candidates.length > 1) {
    candidates.sort((a, b) => a.tMin - b.tMin);
  }

  const ox = localRay.origin.x;
  const oy = localRay.origin.y;
  const oz = localRay.origin.z;
  const dx = localRay.direction.x;
  const dy = localRay.direction.y;
  const dz = localRay.direction.z;
  const doubleSided = options?.doubleSided !== false;
  const isAccepted = options?.isLocalPointAccepted;

  let bestDist = Infinity;
  let bestFaceIndex = -1;
  let bestX = 0;
  let bestY = 0;
  let bestZ = 0;
  let bestElement: BatchedElementRange | null = null;

  for (let c = 0; c < candidates.length; c++) {
    const { range, tMin } = candidates[c];
    if (tMin >= bestDist) break;

    const start = range.indexStart;
    const end = Math.min(indices.length, start + range.indexCount) - 2;
    for (let i = start; i < end; i += 3) {
      const i0 = indices[i] * 3;
      const i1 = indices[i + 1] * 3;
      const i2 = indices[i + 2] * 3;

      const ax = positions[i0];
      const ay = positions[i0 + 1];
      const az = positions[i0 + 2];

      const e1x = positions[i1] - ax;
      const e1y = positions[i1 + 1] - ay;
      const e1z = positions[i1 + 2] - az;

      const e2x = positions[i2] - ax;
      const e2y = positions[i2 + 1] - ay;
      const e2z = positions[i2 + 2] - az;

      // pvec = dir x edge2
      const px = dy * e2z - dz * e2y;
      const py = dz * e2x - dx * e2z;
      const pz = dx * e2y - dy * e2x;

      const det = e1x * px + e1y * py + e1z * pz;
      if (doubleSided) {
        if (det > -1e-10 && det < 1e-10) continue;
      } else {
        if (det < 1e-10) continue;
      }

      const invDet = 1 / det;
      const tx = ox - ax;
      const ty = oy - ay;
      const tz = oz - az;

      const u = (tx * px + ty * py + tz * pz) * invDet;
      if (u < -1e-6 || u > 1 + 1e-6) continue;

      // qvec = tvec x edge1
      const qx = ty * e1z - tz * e1y;
      const qy = tz * e1x - tx * e1z;
      const qz = tx * e1y - ty * e1x;

      const v = (dx * qx + dy * qy + dz * qz) * invDet;
      if (v < -1e-6 || u + v > 1 + 1e-6) continue;

      const t = (e2x * qx + e2y * qy + e2z * qz) * invDet;
      if (t <= 1e-6 || t >= bestDist) continue;

      const hx = ox + dx * t;
      const hy = oy + dy * t;
      const hz = oz + dz * t;
      if (isAccepted && !isAccepted(hx, hy, hz)) continue;

      bestDist = t;
      bestFaceIndex = (i / 3) | 0;
      bestX = hx;
      bestY = hy;
      bestZ = hz;
      bestElement = range;
    }
  }

  if (!bestElement || bestFaceIndex < 0) return null;
  return {
    distanceLocal: bestDist,
    faceIndex: bestFaceIndex,
    pointLocal: { x: bestX, y: bestY, z: bestZ },
    element: bestElement,
  };
}
