export interface ClashMarkerVisuals {
  scale: number;
  ringOpacity: number;
  haloOpacity: number;
  crosshairOpacity: number;
  coreOpacity: number;
}

export const CLASH_MARKER_MIN_SCALE = 0.018;
export const CLASH_MARKER_MAX_SCALE = 0.45;
export const CLASH_MARKER_SCREEN_FACTOR = 0.038;
export const CLASH_MARKER_CROSSHAIR_GAP = 0.48;
export const CLASH_MARKER_CROSSHAIR_ARM = 1.45;
export const CLASH_MARKER_RING_INNER = 0.84;
export const CLASH_MARKER_RING_OUTER = 1.0;
export const CLASH_MARKER_HALO_INNER = 0.98;
export const CLASH_MARKER_HALO_OUTER = 1.24;
export const CLASH_MARKER_CORE_RADIUS = 0.14;

/**
 * Computes camera-distance-scaled dimensions and subtle close-range fade
 * so the 3D clash target stays legible from afar without obstructing
 * small MEP elements when zoomed in tightly.
 */
export function computeClashMarkerVisuals(cameraDistanceMeters: number): ClashMarkerVisuals {
  const d =
    Number.isFinite(cameraDistanceMeters) && cameraDistanceMeters > 0
      ? cameraDistanceMeters
      : 0;
  const scale = Math.max(
    CLASH_MARKER_MIN_SCALE,
    Math.min(CLASH_MARKER_MAX_SCALE, d * CLASH_MARKER_SCREEN_FACTOR)
  );
  const closeT = Math.max(0, Math.min(1, (d - 0.3) / 0.9));
  const fade = 0.72 + 0.28 * closeT;

  return {
    scale,
    ringOpacity: Number((0.92 * fade).toFixed(4)),
    haloOpacity: Number((0.24 * fade).toFixed(4)),
    crosshairOpacity: Number((0.90 * fade).toFixed(4)),
    coreOpacity: Number((0.48 * fade).toFixed(4)),
  };
}

/**
 * Builds 6 symmetric 3-axis crosshair segments (+X, -X, +Y, -Y, +Z, -Z)
 * starting at `gap` and ending at `arm`, leaving the center unobstructed.
 */
export function buildClashCrosshairVertices(
  gap = CLASH_MARKER_CROSSHAIR_GAP,
  arm = CLASH_MARKER_CROSSHAIR_ARM
): Float32Array {
  return new Float32Array([
    gap, 0, 0, arm, 0, 0,
    -gap, 0, 0, -arm, 0, 0,
    0, gap, 0, 0, arm, 0,
    0, -gap, 0, 0, -arm, 0,
    0, 0, gap, 0, 0, arm,
    0, 0, -gap, 0, 0, -arm,
  ]);
}
