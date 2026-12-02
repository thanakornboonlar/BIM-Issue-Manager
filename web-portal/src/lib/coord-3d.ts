import type { OriginOffset } from "./types";

export const DEFAULT_ORIGIN_OFFSET: OriginOffset = {
  x: 0,
  y: 0,
  z: 0,
  rotDeg: 0,
};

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
