/**
 * Navisworks-style 3D navigation math for the Web viewport (`TrackAViewport.tsx`).
 *
 * Pure vector math (no three.js / WebGL) so every invariant is unit-testable:
 * - `orbitAroundOffAxisPivot`: constrained turntable orbit around an arbitrary pivot. The camera
 *   AND the orbit target rotate rigidly around the pivot, so starting an orbit never re-aims the
 *   camera (zero camera jump) and the pivot stays where it is on screen.
 * - `computeDepthAwareDolly`: wheel zoom that moves along the cursor ray by a step proportional to
 *   the depth of the surface under the cursor, with a minimum step so it never stalls in tight
 *   rooms and can pass through thin pipes.
 * - `selectOrbitPivot`: Navisworks pivot priority (cursor hit → visible selection → screen centre
 *   → current target).
 */

export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

export const WORLD_UP: Readonly<Vec3> = Object.freeze({ x: 0, y: 1, z: 0 });

const EPS = 1e-9;

const vec = (x: number, y: number, z: number): Vec3 => ({ x, y, z });
const add = (a: Vec3, b: Vec3): Vec3 => vec(a.x + b.x, a.y + b.y, a.z + b.z);
const sub = (a: Vec3, b: Vec3): Vec3 => vec(a.x - b.x, a.y - b.y, a.z - b.z);
const scale = (a: Vec3, s: number): Vec3 => vec(a.x * s, a.y * s, a.z * s);
const dot = (a: Vec3, b: Vec3): number => a.x * b.x + a.y * b.y + a.z * b.z;
const cross = (a: Vec3, b: Vec3): Vec3 =>
  vec(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
const length = (a: Vec3): number => Math.sqrt(dot(a, a));
const copy = (a: Vec3): Vec3 => vec(a.x, a.y, a.z);

function normalize(a: Vec3): Vec3 | null {
  const len = length(a);
  return len > EPS ? scale(a, 1 / len) : null;
}

function isFiniteVec(a: Vec3 | null | undefined): a is Vec3 {
  return Boolean(a) && Number.isFinite(a!.x) && Number.isFinite(a!.y) && Number.isFinite(a!.z);
}

/** Rodrigues rotation of `v` around the unit `axis` by `angle` radians. */
function rotateAroundAxis(v: Vec3, axis: Vec3, angle: number): Vec3 {
  const c = Math.cos(angle);
  const s = Math.sin(angle);
  const kxv = cross(axis, v);
  const kdv = dot(axis, v);
  return vec(
    v.x * c + kxv.x * s + axis.x * kdv * (1 - c),
    v.y * c + kxv.y * s + axis.y * kdv * (1 - c),
    v.z * c + kxv.z * s + axis.z * kdv * (1 - c),
  );
}

function rotatePointAroundPivot(point: Vec3, pivot: Vec3, axis: Vec3, angle: number): Vec3 {
  return add(pivot, rotateAroundAxis(sub(point, pivot), axis, angle));
}

/** Polar angle (from world +Y) of the camera offset `cameraPos - target`, as OrbitControls measures it. */
export function polarAngleOf(cameraPos: Vec3, target: Vec3): number {
  const offset = sub(cameraPos, target);
  const len = length(offset);
  if (len <= EPS) return Math.PI / 2;
  return Math.acos(Math.max(-1, Math.min(1, offset.y / len)));
}

export interface OffAxisOrbitInput {
  cameraPos: Vec3;
  target: Vec3;
  pivot: Vec3;
  /** Turntable yaw around world +Y through the pivot (radians, + = counter-clockwise from above). */
  deltaAzimuth: number;
  /** Pitch around the camera-right axis through the pivot (radians, + = camera moves up / looks down). */
  deltaElevation: number;
  minPolar?: number;
  maxPolar?: number;
}

export interface OffAxisOrbitResult {
  cameraPos: Vec3;
  target: Vec3;
  /** Elevation actually applied after polar clamping. */
  appliedElevation: number;
}

/**
 * Constrained turntable orbit around an off-axis pivot (Navisworks "Orbit" / Revit Shift+Wheel).
 * Camera and target are rotated together, so the view direction turns with the orbit and never
 * snaps to look at the pivot. Yaw is always around world up (no roll); pitch is clamped so the
 * view polar angle stays inside `[minPolar, maxPolar]` (a polar angle already outside the range is
 * never pushed further out, and never snapped back).
 */
export function orbitAroundOffAxisPivot(input: OffAxisOrbitInput): OffAxisOrbitResult {
  const { pivot } = input;
  let cameraPos = copy(input.cameraPos);
  let target = copy(input.target);
  const deltaAzimuth = Number.isFinite(input.deltaAzimuth) ? input.deltaAzimuth : 0;
  const deltaElevation = Number.isFinite(input.deltaElevation) ? input.deltaElevation : 0;
  if ((deltaAzimuth === 0 && deltaElevation === 0) || !isFiniteVec(pivot)) {
    return { cameraPos, target, appliedElevation: 0 };
  }

  if (deltaAzimuth !== 0) {
    cameraPos = rotatePointAroundPivot(cameraPos, pivot, WORLD_UP, deltaAzimuth);
    target = rotatePointAroundPivot(target, pivot, WORLD_UP, deltaAzimuth);
  }

  let appliedElevation = 0;
  if (deltaElevation !== 0) {
    const minPolar = input.minPolar ?? 0.05;
    const maxPolar = input.maxPolar ?? Math.PI - 0.05;
    const polar = polarAngleOf(cameraPos, target);
    const desired = polar - deltaElevation;
    const lower = Math.min(minPolar, polar);
    const upper = Math.max(maxPolar, polar);
    const clamped = Math.max(lower, Math.min(upper, desired));
    appliedElevation = polar - clamped;
    // Rotating the offset (camera - target) around offset × up by +θ tilts it toward world up.
    const axis = normalize(cross(sub(cameraPos, target), WORLD_UP));
    if (axis && appliedElevation !== 0) {
      cameraPos = rotatePointAroundPivot(cameraPos, pivot, axis, appliedElevation);
      target = rotatePointAroundPivot(target, pivot, axis, appliedElevation);
    } else {
      appliedElevation = 0;
    }
  }

  return { cameraPos, target, appliedElevation };
}

export interface DepthAwareDollyInput {
  cameraPos: Vec3;
  target: Vec3;
  /** World-space direction of the ray from the camera through the cursor. */
  cursorRayDir: Vec3;
  /** Distance along the cursor ray to the first visible surface, or null/undefined when nothing is hit. */
  hitDistance?: number | null;
  /** Wheel delta in pixels (DOM `deltaY`): negative = zoom in, positive = zoom out. */
  wheelDelta: number;
  /** Closest the orbit target may sit in front of the camera (scene units); also the minimum zoom depth. */
  minTargetDist: number;
  /** Fraction-per-pixel sensitivity (default 0.0028 ≈ 24.4 % of the depth per 100 px notch). */
  sensitivity?: number;
}

export interface DepthAwareDollyResult {
  cameraPos: Vec3;
  target: Vec3;
  /** Signed distance moved along the cursor ray (+ = forward). */
  moveDistance: number;
  /** True when the target had to be pushed forward to stay `minTargetDist` ahead of the camera. */
  targetPushed: boolean;
}

/**
 * Depth-aware cursor dolly. The camera moves along the cursor ray (so the point under the cursor
 * stays under the cursor) by a fraction of the depth under the cursor. The depth never drops below
 * `minTargetDist`, so zooming never stalls near the target and passes through thin geometry. The
 * orbit target is re-seated along the unchanged view direction at the remaining depth (or pushed
 * forward to `minTargetDist`), which keeps pan speed matched to what is on screen.
 */
export function computeDepthAwareDolly(input: DepthAwareDollyInput): DepthAwareDollyResult {
  const cameraPos = copy(input.cameraPos);
  const target = copy(input.target);
  const wheelDelta = Number.isFinite(input.wheelDelta) ? input.wheelDelta : 0;
  const rayDir = normalize(input.cursorRayDir);
  const viewDir = normalize(sub(target, cameraPos));
  if (wheelDelta === 0 || !rayDir || !viewDir) {
    return { cameraPos, target, moveDistance: 0, targetPushed: false };
  }

  const minDepth = Math.max(EPS, Number.isFinite(input.minTargetDist) ? input.minTargetDist : 0.5);
  const hit = input.hitDistance;
  const rawDepth = hit != null && Number.isFinite(hit) && hit > 0 ? hit : length(sub(target, cameraPos));
  const depth = Math.max(minDepth, rawDepth);
  const sensitivity = input.sensitivity ?? 0.0028;
  const step = Math.min(0.85, 1 - Math.exp(-Math.abs(wheelDelta) * sensitivity));
  // Zoom out by step/(1-step) so one notch in then out returns to the same place.
  const moveDistance = wheelDelta < 0 ? depth * step : -depth * (step / (1 - step));
  const nextCamera = add(cameraPos, scale(rayDir, moveDistance));

  const remainingAlongRay = depth - moveDistance;
  const remainingAlongView = remainingAlongRay * Math.max(0, dot(rayDir, viewDir));
  const targetPushed = remainingAlongView < minDepth;
  const nextTarget = add(nextCamera, scale(viewDir, Math.max(minDepth, remainingAlongView)));
  return { cameraPos: nextCamera, target: nextTarget, moveDistance, targetPushed };
}

export type OrbitPivotSource = "pinned" | "cursor" | "selection" | "screen-center" | "target";

export interface OrbitPivotChoice {
  point: Vec3;
  source: OrbitPivotSource;
}

/**
 * Navisworks pivot priority:
 * 1. Explicit sticky pivot pinned by the user (`Ctrl + Middle-Click`).
 * 2. In-view selected element / focused issue when `preferSelectionOverCursor` is active
 *    (so orbiting near a selected pipe never jumps to a distant background wall).
 * 3. Surface under the cursor.
 * 4. In-view selected element (default order).
 * 5. Surface at screen centre, otherwise the current orbit target.
 */
export function selectOrbitPivot(input: {
  pinnedPivot?: Vec3 | null;
  preferSelectionOverCursor?: boolean;
  cursorHit?: Vec3 | null;
  selectedCenter?: Vec3 | null;
  isSelectedInView?: boolean;
  screenCenterHit?: Vec3 | null;
  fallbackTarget: Vec3;
}): OrbitPivotChoice {
  if (isFiniteVec(input.pinnedPivot)) return { point: copy(input.pinnedPivot), source: "pinned" };
  if (input.preferSelectionOverCursor === true && input.isSelectedInView === true && isFiniteVec(input.selectedCenter)) {
    return { point: copy(input.selectedCenter), source: "selection" };
  }
  if (isFiniteVec(input.cursorHit)) return { point: copy(input.cursorHit), source: "cursor" };
  if (input.isSelectedInView === true && isFiniteVec(input.selectedCenter)) {
    return { point: copy(input.selectedCenter), source: "selection" };
  }
  if (isFiniteVec(input.screenCenterHit)) return { point: copy(input.screenCenterHit), source: "screen-center" };
  return { point: copy(input.fallbackTarget), source: "target" };
}

/** True when a world point projects inside the visible NDC square and lies in front of the camera. */
export function isNdcInView(ndc: Vec3 | null | undefined): boolean {
  return isFiniteVec(ndc) && ndc.z > -1 && ndc.z < 1 && Math.abs(ndc.x) <= 1 && Math.abs(ndc.y) <= 1;
}

/**
 * Calibrated Navisworks-style pixel drag → orbit angles (~260° horizontal per full-width drag,
 * ~207° vertical per full-height drag). Falls back to `viewportHeight` when `viewportWidth` is omitted.
 */
export function dragToOrbitAngles(
  dx: number,
  dy: number,
  viewportHeight: number,
  speed = 1,
  viewportWidth?: number,
) {
  const h = Math.max(1, viewportHeight);
  const w = Math.max(1, viewportWidth && viewportWidth > 0 ? viewportWidth : h);
  return {
    deltaAzimuth: (-Math.PI * 1.45 * dx * speed) / w,
    deltaElevation: (Math.PI * 1.15 * dy * speed) / h,
  };
}

export interface CursorDepthPanInput {
  cameraPos: Vec3;
  target: Vec3;
  cameraUp?: Vec3 | null;
  dx: number;
  dy: number;
  viewportHeight: number;
  fovDeg: number;
  panDepth: number;
}

/**
 * Navisworks 1:1 cursor-depth screen-space pan: moves camera + target along the camera plane
 * scaled to the surface depth under the cursor at pointer down.
 */
export function computeCursorDepthPan(input: CursorDepthPanInput): { cameraPos: Vec3; target: Vec3 } {
  const cameraPos = copy(input.cameraPos);
  const target = copy(input.target);
  const dx = Number.isFinite(input.dx) ? input.dx : 0;
  const dy = Number.isFinite(input.dy) ? input.dy : 0;
  if (dx === 0 && dy === 0) {
    return { cameraPos, target };
  }

  const forward = normalize(sub(target, cameraPos));
  if (!forward) {
    return { cameraPos, target };
  }

  const rawDepth = Number.isFinite(input.panDepth) ? input.panDepth : length(sub(target, cameraPos));
  const depth = Math.max(0.25, rawDepth);
  const fovRad = (Math.max(5, Math.min(160, Number.isFinite(input.fovDeg) ? input.fovDeg : 48)) * Math.PI) / 180;
  const unitsPerPx = (2 * depth * Math.tan(fovRad / 2)) / Math.max(1, input.viewportHeight);

  const upHint = isFiniteVec(input.cameraUp) ? normalize(input.cameraUp) ?? WORLD_UP : WORLD_UP;
  const right = normalize(cross(forward, upHint)) ?? normalize(cross(forward, WORLD_UP)) ?? vec(1, 0, 0);
  const trueUp = normalize(cross(right, forward)) ?? WORLD_UP;

  const shift = add(scale(right, -dx * unitsPerPx), scale(trueUp, dy * unitsPerPx));
  return {
    cameraPos: add(cameraPos, shift),
    target: add(target, shift),
  };
}

export type OrbitStyle = "constrained" | "free";

export interface FreeOrbitInput {
  cameraPos: Vec3;
  target: Vec3;
  cameraUp: Vec3;
  pivot: Vec3;
  deltaAzimuth: number;
  deltaElevation: number;
}

export interface FreeOrbitResult {
  cameraPos: Vec3;
  target: Vec3;
  cameraUp: Vec3;
}

/**
 * Navisworks "Free Orbit": full 360° camera-local orbit around an arbitrary pivot with zero polar
 * clamping or gimbal lock. Orthonormalizes `cameraUp` at every step to prevent floating-point drift.
 */
export function orbitFreeAroundOffAxisPivot(input: FreeOrbitInput): FreeOrbitResult {
  const { pivot } = input;
  let cameraPos = copy(input.cameraPos);
  let target = copy(input.target);
  let cameraUp = normalize(input.cameraUp) ?? copy(WORLD_UP);
  const deltaAzimuth = Number.isFinite(input.deltaAzimuth) ? input.deltaAzimuth : 0;
  const deltaElevation = Number.isFinite(input.deltaElevation) ? input.deltaElevation : 0;
  if ((deltaAzimuth === 0 && deltaElevation === 0) || !isFiniteVec(pivot)) {
    return { cameraPos, target, cameraUp };
  }

  let forward = normalize(sub(target, cameraPos));
  if (!forward) {
    return { cameraPos, target, cameraUp };
  }
  let right = normalize(cross(forward, cameraUp)) ?? normalize(cross(forward, WORLD_UP)) ?? vec(1, 0, 0);
  cameraUp = normalize(cross(right, forward)) ?? cameraUp;

  if (deltaAzimuth !== 0) {
    cameraPos = rotatePointAroundPivot(cameraPos, pivot, cameraUp, deltaAzimuth);
    target = rotatePointAroundPivot(target, pivot, cameraUp, deltaAzimuth);
    forward = normalize(sub(target, cameraPos)) ?? forward;
    right = normalize(cross(forward, cameraUp)) ?? right;
  }

  if (deltaElevation !== 0) {
    cameraPos = rotatePointAroundPivot(cameraPos, pivot, right, deltaElevation);
    target = rotatePointAroundPivot(target, pivot, right, deltaElevation);
    cameraUp = rotateAroundAxis(cameraUp, right, deltaElevation);
    forward = normalize(sub(target, cameraPos)) ?? forward;
  }

  cameraUp = normalize(cross(right, forward)) ?? cameraUp;
  return { cameraPos, target, cameraUp };
}

export interface SmoothZoomGlideInput {
  cameraPos: Vec3;
  target: Vec3;
  goalCameraPos: Vec3;
  goalTarget: Vec3;
  dtMs: number;
  halfLifeMs?: number;
  snapEpsilon?: number;
}

export interface SmoothZoomGlideResult {
  cameraPos: Vec3;
  target: Vec3;
  done: boolean;
}

/**
 * Exponential decay glide toward a wheel-zoom goal so rapid or stepped scroll notches feel fluid
 * at 60+ fps without adding inertia to mouse orbit or pan.
 */
export function stepSmoothZoomGlide(input: SmoothZoomGlideInput): SmoothZoomGlideResult {
  const { cameraPos, target, goalCameraPos, goalTarget } = input;
  const clampedDt = Math.max(0, Math.min(100, Number.isFinite(input.dtMs) ? input.dtMs : 0));
  const halfLife = Math.max(1, Number.isFinite(input.halfLifeMs) ? input.halfLifeMs! : 38);
  const snapEpsilon = Math.max(EPS, Number.isFinite(input.snapEpsilon) ? input.snapEpsilon! : 1e-3);

  if (
    !isFiniteVec(cameraPos) ||
    !isFiniteVec(target) ||
    !isFiniteVec(goalCameraPos) ||
    !isFiniteVec(goalTarget)
  ) {
    return { cameraPos: copy(cameraPos), target: copy(target), done: true };
  }

  const alpha = clampedDt <= 0 ? 0 : 1 - Math.pow(0.5, clampedDt / halfLife);
  if (alpha >= 0.999) {
    return { cameraPos: copy(goalCameraPos), target: copy(goalTarget), done: true };
  }

  const nextCam = add(cameraPos, scale(sub(goalCameraPos, cameraPos), alpha));
  const nextTarget = add(target, scale(sub(goalTarget, target), alpha));
  const remCam = length(sub(goalCameraPos, nextCam));
  const remTarget = length(sub(goalTarget, nextTarget));

  if (remCam <= snapEpsilon && remTarget <= snapEpsilon) {
    return { cameraPos: copy(goalCameraPos), target: copy(goalTarget), done: true };
  }

  return { cameraPos: nextCam, target: nextTarget, done: false };
}
