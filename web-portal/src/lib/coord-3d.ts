import type { IssueCameraPose, OriginOffset } from "./types";
import type { BoxBounds3, Point3Like } from "./section-box-utils";

export const DEFAULT_ORIGIN_OFFSET: OriginOffset = {
  x: 0,
  y: 0,
  z: 0,
  rotDeg: 0,
};

export function resolveModelOriginOffset(modelOffset?: OriginOffset | null, buildingOffset?: OriginOffset | null): OriginOffset {
  return modelOffset ?? buildingOffset ?? DEFAULT_ORIGIN_OFFSET;
}

/** Map model-local Three coordinates into the building's Three coordinate frame. */
export function modelOriginTransform(
  modelOffset: OriginOffset | undefined,
  buildingOffset: OriginOffset,
  anchor: Point3Like,
) {
  const model = resolveModelOriginOffset(modelOffset, buildingOffset);
  const angle = (buildingOffset.rotDeg - model.rotDeg) * Math.PI / 180;
  const c = Math.cos(angle);
  const s = Math.sin(angle);
  const delta = bimDirectionToThree({
    x: model.x - buildingOffset.x, y: model.y - buildingOffset.y, z: model.z - buildingOffset.z,
  }, buildingOffset);
  return {
    angle,
    translation: {
      x: delta.x + (c - 1) * anchor.x + s * anchor.z,
      y: delta.y,
      z: delta.z - s * anchor.x + (c - 1) * anchor.z,
    },
  };
}

export function parseModelOriginOffset(value: unknown): OriginOffset | undefined {
  if (!value || typeof value !== "object") return undefined;
  const offset = value as Partial<OriginOffset>;
  const { x, y, z, rotDeg } = offset;
  if (typeof x !== "number" || typeof y !== "number" || typeof z !== "number" || typeof rotDeg !== "number"
    || ![x, y, z, rotDeg].every(Number.isFinite)) return undefined;
  return { x, y, z, rotDeg };
}

export function bimDirectionToThree(vec: Point3Like, origin = DEFAULT_ORIGIN_OFFSET): Point3Like {
  const angle = (origin.rotDeg || 0) * Math.PI / 180;
  const c = Math.cos(angle);
  const s = Math.sin(angle);
  return { x: vec.x * c - vec.y * s, y: vec.z, z: -(vec.x * s + vec.y * c) };
}

function unit(vec: Point3Like, fallback: Point3Like): Point3Like {
  const length = Math.hypot(vec.x, vec.y, vec.z);
  return Number.isFinite(length) && length > 1e-8
    ? { x: vec.x / length, y: vec.y / length, z: vec.z / length }
    : fallback;
}

export function bimCameraPoseToThree(pose: IssueCameraPose, origin = DEFAULT_ORIGIN_OFFSET) {
  const eye = bimMetersToThree({ x: pose.posX, y: pose.posY, z: pose.posZ }, origin);
  const forward = unit(bimDirectionToThree({ x: pose.dirX, y: pose.dirY, z: pose.dirZ }, origin), { x: 0, y: 0, z: -1 });
  const vertical = { x: 0, y: 1, z: 0 };
  let up = unit(bimDirectionToThree({ x: pose.upX, y: pose.upY, z: pose.upZ }, origin), vertical);
  const dot = forward.x * up.x + forward.y * up.y + forward.z * up.z;
  if (Math.abs(dot) > 0.999) {
    up = Math.abs(forward.y) < 0.999 ? vertical : { x: 0, y: 0, z: 1 };
  }
  const fov = Number.isFinite(pose.fov) ? Math.max(15, Math.min(120, pose.fov)) : 48;
  return {
    eye,
    target: { x: eye.x + forward.x * 6, y: eye.y + forward.y * 6, z: eye.z + forward.z * 6 },
    up,
    fov,
    isPerspective: pose.isPerspective !== false,
  };
}

export function bimSectionBoxToThreeBounds(box: IssueCameraPose["sectionBox"], origin = DEFAULT_ORIGIN_OFFSET): BoxBounds3 | undefined {
  if (!box) return undefined;
  const axes = [[box.minX, box.maxX], [box.minY, box.maxY], [box.minZ, box.maxZ]];
  if (axes.some(([min, max]) => !Number.isFinite(min) || !Number.isFinite(max) || min > max) ||
    !axes.some(([min, max]) => min < max)) return undefined;

  const min = { x: Infinity, y: Infinity, z: Infinity };
  const max = { x: -Infinity, y: -Infinity, z: -Infinity };
  for (const x of axes[0]) for (const y of axes[1]) for (const z of axes[2]) {
    const point = bimMetersToThree({ x, y, z }, origin);
    for (const axis of ["x", "y", "z"] as const) {
      min[axis] = Math.min(min[axis], point[axis]);
      max[axis] = Math.max(max[axis], point[axis]);
    }
  }
  return { min, max };
}

/**
 * Converts Navisworks / Revit Z-Up coordinates (meters) to Three.js Y-Up coordinates (meters).
 * Formula:
 *   dx = x - ox, dy = y - oy, dz = z - oz
 *   threeX = dx * cos(theta) - dy * sin(theta)
 *   threeY = dz
 *   threeZ = -(dx * sin(theta) + dy * cos(theta))
 */
export function bimMetersToThree(
  pin: { x: number; y: number; z: number },
  origin: OriginOffset = DEFAULT_ORIGIN_OFFSET
): { x: number; y: number; z: number } {
  const dx = pin.x - (origin.x || 0);
  const dy = pin.y - (origin.y || 0);
  const dz = pin.z - (origin.z || 0);
  const rad = ((origin.rotDeg || 0) * Math.PI) / 180;
  const c = Math.cos(rad);
  const s = Math.sin(rad);

  return {
    x: Math.round((dx * c - dy * s) * 10000) / 10000,
    y: Math.round(dz * 10000) / 10000,
    z: Math.round(-(dx * s + dy * c) * 10000) / 10000,
  };
}

/**
 * Inverse transform from Three.js Y-Up meters back to Navisworks / Revit Z-Up meters.
 */
export function threeToBimMeters(
  vec: { x: number; y: number; z: number },
  origin: OriginOffset = DEFAULT_ORIGIN_OFFSET
): { x: number; y: number; z: number } {
  const rad = ((origin.rotDeg || 0) * Math.PI) / 180;
  const c = Math.cos(rad);
  const s = Math.sin(rad);
  const negZ = -vec.z;
  const dx = vec.x * c + negZ * s;
  const dy = -vec.x * s + negZ * c;

  return {
    x: Math.round((dx + (origin.x || 0)) * 10000) / 10000,
    y: Math.round((dy + (origin.y || 0)) * 10000) / 10000,
    z: Math.round((vec.y + (origin.z || 0)) * 10000) / 10000,
  };
}
