import * as THREE from "three";
import type { BatchedElementRange } from "./ifc-mesh-batcher";

export function worldElementBounds(mesh: THREE.Mesh, range: BatchedElementRange): THREE.Box3 {
  const { boundsMin, boundsMax } = range;
  return new THREE.Box3(
    new THREE.Vector3(boundsMin.x, boundsMin.y, boundsMin.z),
    new THREE.Vector3(boundsMax.x, boundsMax.y, boundsMax.z),
  ).applyMatrix4(mesh.matrixWorld);
}

/**
 * Computes a bounding box resistant to stray far-away outlier geometry (e.g. distant site origin markers).
 */
export function computeRobustBounds(root: THREE.Object3D): THREE.Box3 {
  const items: Array<{ box: THREE.Box3; center: THREE.Vector3 }> = [];
  root.traverse((obj) => {
    if (!(obj instanceof THREE.Mesh) || !obj.visible) return;
    const ud = obj.userData as { isBatched?: boolean; elementRanges?: BatchedElementRange[] };
    if (ud.isBatched && ud.elementRanges && ud.elementRanges.length > 0) {
      for (const r of ud.elementRanges) {
        if (!Number.isFinite(r.center.x)) continue;
        const box = worldElementBounds(obj, r);
        items.push({ box, center: box.getCenter(new THREE.Vector3()) });
      }
      return;
    }
    const b = new THREE.Box3().setFromObject(obj);
    if (b.isEmpty()) return;
    const c = new THREE.Vector3();
    b.getCenter(c);
    if (!Number.isFinite(c.x) || !Number.isFinite(c.y) || !Number.isFinite(c.z)) return;
    items.push({ box: b, center: c });
  });
  const out = new THREE.Box3();
  if (items.length === 0) return out;
  if (items.length <= 3) {
    for (const it of items) out.union(it.box);
    return out;
  }

  const xs = items.map((i) => i.center.x).sort((a, b) => a - b);
  const ys = items.map((i) => i.center.y).sort((a, b) => a - b);
  const zs = items.map((i) => i.center.z).sort((a, b) => a - b);
  const mid = Math.floor(items.length / 2);
  const medCenter = new THREE.Vector3(xs[mid], ys[mid], zs[mid]);

  const dists = items.map((i) => i.center.distanceTo(medCenter)).sort((a, b) => a - b);
  const medDist = dists[mid];
  const cutoff = Math.max(500, medDist * 20);

  for (const it of items) {
    if (it.center.distanceTo(medCenter) <= cutoff) {
      out.union(it.box);
    }
  }
  if (out.isEmpty()) {
    for (const it of items) out.union(it.box);
  }
  return out;
}
