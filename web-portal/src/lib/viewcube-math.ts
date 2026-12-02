export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

export function normalizeDir(v: Vec3): Vec3 {
  const len = Math.hypot(v.x, v.y, v.z);
  if (len < 1e-8) return { x: 0, y: 0, z: 1 };
  return { x: v.x / len, y: v.y / len, z: v.z / len };
}

/**
 * Shortest signed angular delta in radians within [-PI, PI].
 */
export function shortestAngleDelta(fromRad: number, toRad: number): number {
  let diff = (toRad - fromRad) % (Math.PI * 2);
  if (diff > Math.PI) diff -= Math.PI * 2;
  if (diff < -Math.PI) diff += Math.PI * 2;
  return diff;
}

function clampCssFloat(n: number): number {
  if (Math.abs(n) < 1e-6) return 0;
  return Number(n.toFixed(6));
}

/**
 * Converts a Three.js column-major 4x4 matrixWorldInverse into a CSS matrix3d(...)
 * centered at the ViewCube origin (translation zeroed) using basis flip S = diag(1, -1, 1)
 * between Three.js Y-Up and CSS Y-Down coordinate frames:
 *   M_css = S * R * S
 */
export function threeMatrixInverseToCss3d(elements: ArrayLike<number>): string {
  const m00 = clampCssFloat(elements[0] ?? 1);
  const m10 = clampCssFloat(-(elements[1] ?? 0));
  const m20 = clampCssFloat(elements[2] ?? 0);

  const m01 = clampCssFloat(-(elements[4] ?? 0));
  const m11 = clampCssFloat(elements[5] ?? 1);
  const m21 = clampCssFloat(-(elements[6] ?? 0));

  const m02 = clampCssFloat(elements[8] ?? 0);
  const m12 = clampCssFloat(-(elements[9] ?? 0));
  const m22 = clampCssFloat(elements[10] ?? 1);

  return `matrix3d(${m00},${m10},${m20},0,${m01},${m11},${m21},0,${m02},${m12},${m22},0,0,0,0,1)`;
}

/**
 * Autodesk Navisworks / Revit ViewCube canonical directions aligned with coord-3d.ts:
 *   +X = East / RIGHT, -X = West / LEFT
 *   +Y = Up / TOP,     -Y = Down / BOTTOM
 *   -Z = North / BACK, +Z = South / FRONT
 */
export const VIEWCUBE_DIRECTIONS = {
  // 6 Primary Faces
  TOP: normalizeDir({ x: 0, y: 1, z: 0.04 }),
  BOTTOM: normalizeDir({ x: 0, y: -1, z: 0.04 }),
  FRONT: normalizeDir({ x: 0, y: 0, z: 1 }),
  BACK: normalizeDir({ x: 0, y: 0, z: -1 }),
  RIGHT: normalizeDir({ x: 1, y: 0, z: 0 }),
  LEFT: normalizeDir({ x: -1, y: 0, z: 0 }),

  // 8 Isometric Corners
  TOP_FRONT_RIGHT: normalizeDir({ x: 1, y: 0.85, z: 1 }),
  TOP_FRONT_LEFT: normalizeDir({ x: -1, y: 0.85, z: 1 }),
  TOP_BACK_RIGHT: normalizeDir({ x: 1, y: 0.85, z: -1 }),
  TOP_BACK_LEFT: normalizeDir({ x: -1, y: 0.85, z: -1 }),
  BOTTOM_FRONT_RIGHT: normalizeDir({ x: 1, y: -0.85, z: 1 }),
  BOTTOM_FRONT_LEFT: normalizeDir({ x: -1, y: -0.85, z: 1 }),
  BOTTOM_BACK_RIGHT: normalizeDir({ x: 1, y: -0.85, z: -1 }),
  BOTTOM_BACK_LEFT: normalizeDir({ x: -1, y: -0.85, z: -1 }),

  // 12 Edges
  TOP_FRONT: normalizeDir({ x: 0, y: 0.9, z: 1 }),
  TOP_BACK: normalizeDir({ x: 0, y: 0.9, z: -1 }),
  TOP_RIGHT: normalizeDir({ x: 1, y: 0.9, z: 0 }),
  TOP_LEFT: normalizeDir({ x: -1, y: 0.9, z: 0 }),
  BOTTOM_FRONT: normalizeDir({ x: 0, y: -0.9, z: 1 }),
  BOTTOM_BACK: normalizeDir({ x: 0, y: -0.9, z: -1 }),
  BOTTOM_RIGHT: normalizeDir({ x: 1, y: -0.9, z: 0 }),
  BOTTOM_LEFT: normalizeDir({ x: -1, y: -0.9, z: 0 }),
  FRONT_RIGHT: normalizeDir({ x: 1, y: 0, z: 1 }),
  FRONT_LEFT: normalizeDir({ x: -1, y: 0, z: 1 }),
  BACK_RIGHT: normalizeDir({ x: 1, y: 0, z: -1 }),
  BACK_LEFT: normalizeDir({ x: -1, y: 0, z: -1 }),

  // 4 Compass Ring Cardinal Points
  NORTH: normalizeDir({ x: 0, y: 0.42, z: -1 }),
  SOUTH: normalizeDir({ x: 0, y: 0.42, z: 1 }),
  EAST: normalizeDir({ x: 1, y: 0.42, z: 0 }),
  WEST: normalizeDir({ x: -1, y: 0.42, z: 0 }),
} as const;
