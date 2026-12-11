export interface Point3Like {
  x: number;
  y: number;
  z: number;
}

export interface PlaneLike<TPoint extends Point3Like = Point3Like> {
  distanceToPoint: (pt: TPoint) => number;
}

export type SectionBoxAnchor =
  | { kind: "issue" }
  | { kind: "point"; center: Point3Like }
  | { kind: "bounds"; bounds: BoxBounds3 };

export function isPointInsideClipPlanes<TPoint extends Point3Like>(
  point: TPoint,
  planes: readonly PlaneLike<TPoint>[],
  epsilon = 1e-4
): boolean {
  if (!planes || planes.length === 0) return true;
  for (let i = 0; i < planes.length; i++) {
    if (planes[i].distanceToPoint(point) < -epsilon) {
      return false;
    }
  }
  return true;
}

export function resolveSectionBoxCenter(params: {
  anchor: SectionBoxAnchor;
  issuePinScenePoint: Point3Like | null;
  fallbackCenter: Point3Like;
}): Point3Like {
  if (params.anchor.kind === "point") {
    return params.anchor.center;
  }
  if (params.anchor.kind === "bounds") {
    const { min, max } = params.anchor.bounds;
    return { x: (min.x + max.x) / 2, y: (min.y + max.y) / 2, z: (min.z + max.z) / 2 };
  }
  if (params.issuePinScenePoint) {
    return params.issuePinScenePoint;
  }
  return params.fallbackCenter;
}

export type SectionBoxFace = "top" | "bottom" | "right" | "left" | "front" | "back";

export interface SectionBoxOffsets {
  top: number;
  bottom: number;
  right: number;
  left: number;
  front: number;
  back: number;
}

export interface BoxBounds3 {
  min: Point3Like;
  max: Point3Like;
}

export const SECTION_BOX_MIN_SPAN = 0.5;
export const SECTION_BOX_MAX_DELTA = 100;
export const SECTION_BOX_MIN_DRAG_PIXELS_PER_METER = 0.25;
export const SECTION_BOX_STEP_OPTIONS = [0.5, 1, 2, 5, 10] as const;
export const SECTION_BOX_DEFAULT_STEP = 1;
export const SECTION_BOX_FACES: readonly SectionBoxFace[] = [
  "top",
  "bottom",
  "right",
  "left",
  "front",
  "back",
];

export const ZERO_SECTION_BOX_OFFSETS: SectionBoxOffsets = {
  top: 0,
  bottom: 0,
  right: 0,
  left: 0,
  front: 0,
  back: 0,
};

function roundOffset(val: number): number {
  return Math.round(val * 100) / 100;
}

function clampRange(val: number, minVal: number, maxVal: number): number {
  return Math.max(minVal, Math.min(maxVal, val));
}

export function hasSectionBoxOffsets(offsets: SectionBoxOffsets): boolean {
  return SECTION_BOX_FACES.some((face) => Math.abs(offsets[face]) > 1e-4);
}

/**
 * Applies independent 6-face outward offsets (in meters) onto a Three.js Y-Up base box:
 * - top / bottom -> Three.js +Y / -Y (BIM +Z / -Z)
 * - right / left -> Three.js +X / -X (BIM +X / -X)
 * - front / back -> Three.js +Z / -Z (BIM -Y / +Y, aligned with ViewCube FRONT/BACK)
 */
export function applySectionBoxOffsets(
  base: BoxBounds3,
  offsets: SectionBoxOffsets,
  minSpan = SECTION_BOX_MIN_SPAN,
  preserveBase = false,
): BoxBounds3 {
  if (preserveBase && !hasSectionBoxOffsets(offsets)) return base;
  const minimum = (axis: keyof Point3Like) => preserveBase
    ? Math.min(minSpan, base.max[axis] - base.min[axis]) : minSpan;
  let minX = base.min.x - offsets.left;
  let maxX = base.max.x + offsets.right;
  const minSpanX = minimum("x");
  if (maxX - minX < minSpanX) {
    const midX = (minX + maxX) / 2;
    minX = midX - minSpanX / 2;
    maxX = midX + minSpanX / 2;
  }

  let minY = base.min.y - offsets.bottom;
  let maxY = base.max.y + offsets.top;
  const minSpanY = minimum("y");
  if (maxY - minY < minSpanY) {
    const midY = (minY + maxY) / 2;
    minY = midY - minSpanY / 2;
    maxY = midY + minSpanY / 2;
  }

  let minZ = base.min.z - offsets.back;
  let maxZ = base.max.z + offsets.front;
  const minSpanZ = minimum("z");
  if (maxZ - minZ < minSpanZ) {
    const midZ = (minZ + maxZ) / 2;
    minZ = midZ - minSpanZ / 2;
    maxZ = midZ + minSpanZ / 2;
  }

  if (preserveBase) return { min: { x: minX, y: minY, z: minZ }, max: { x: maxX, y: maxY, z: maxZ } };
  return {
    min: { x: roundOffset(minX), y: roundOffset(minY), z: roundOffset(minZ) },
    max: { x: roundOffset(maxX), y: roundOffset(maxY), z: roundOffset(maxZ) },
  };
}

export function stepSectionBoxFace(
  base: BoxBounds3,
  offsets: SectionBoxOffsets,
  face: SectionBoxFace,
  deltaOutward: number,
  minSpan = SECTION_BOX_MIN_SPAN,
  maxDelta = SECTION_BOX_MAX_DELTA
): SectionBoxOffsets {
  const next: SectionBoxOffsets = { ...offsets };
  let baseSpan: number;
  let oppositeOffset: number;

  switch (face) {
    case "top":
      baseSpan = base.max.y - base.min.y;
      oppositeOffset = offsets.bottom;
      break;
    case "bottom":
      baseSpan = base.max.y - base.min.y;
      oppositeOffset = offsets.top;
      break;
    case "right":
      baseSpan = base.max.x - base.min.x;
      oppositeOffset = offsets.left;
      break;
    case "left":
      baseSpan = base.max.x - base.min.x;
      oppositeOffset = offsets.right;
      break;
    case "front":
      baseSpan = base.max.z - base.min.z;
      oppositeOffset = offsets.back;
      break;
    case "back":
      baseSpan = base.max.z - base.min.z;
      oppositeOffset = offsets.front;
      break;
  }

  const minAllowedOffset = minSpan - baseSpan - oppositeOffset;
  const minInward = Math.min(-maxDelta, minAllowedOffset);
  const maxOutward = Math.max(maxDelta, Math.ceil(baseSpan * 0.5));
  const candidate = clampRange(offsets[face] + deltaOutward, minInward, maxOutward);
  next[face] = roundOffset(Math.max(minAllowedOffset, candidate));
  return next;
}

export function stepAllSectionBoxFaces(
  base: BoxBounds3,
  offsets: SectionBoxOffsets,
  deltaOutward: number,
  minSpan = SECTION_BOX_MIN_SPAN,
  maxDelta = SECTION_BOX_MAX_DELTA
): SectionBoxOffsets {
  const next: SectionBoxOffsets = { ...offsets };

  const stepPair = (
    negFace: SectionBoxFace,
    posFace: SectionBoxFace,
    baseSpan: number
  ) => {
    const minInward = Math.min(-maxDelta, minSpan - baseSpan);
    const maxOutward = Math.max(maxDelta, Math.ceil(baseSpan * 0.5));
    let negVal = clampRange(offsets[negFace] + deltaOutward, minInward, maxOutward);
    let posVal = clampRange(offsets[posFace] + deltaOutward, minInward, maxOutward);
    const totalSpan = baseSpan + negVal + posVal;
    if (totalSpan < minSpan) {
      const deficit = minSpan - totalSpan;
      negVal = clampRange(negVal + deficit / 2, minInward, maxOutward);
      posVal = clampRange(posVal + deficit / 2, minInward, maxOutward);
    }
    next[negFace] = roundOffset(negVal);
    next[posFace] = roundOffset(posVal);
  };

  stepPair("bottom", "top", base.max.y - base.min.y);
  stepPair("left", "right", base.max.x - base.min.x);
  stepPair("back", "front", base.max.z - base.min.z);

  return next;
}

export function canShrinkSectionBoxFace(
  base: BoxBounds3,
  offsets: SectionBoxOffsets,
  face: SectionBoxFace,
  minSpan = SECTION_BOX_MIN_SPAN
): boolean {
  const effective = applySectionBoxOffsets(base, offsets, minSpan);
  switch (face) {
    case "top":
    case "bottom":
      return effective.max.y - effective.min.y > minSpan + 1e-4;
    case "right":
    case "left":
      return effective.max.x - effective.min.x > minSpan + 1e-4;
    case "front":
    case "back":
      return effective.max.z - effective.min.z > minSpan + 1e-4;
  }
}

export function getSectionBoxFaceCenterAndNormal(
  box: BoxBounds3,
  face: SectionBoxFace
): { center: Point3Like; normal: Point3Like } {
  const midX = (box.min.x + box.max.x) / 2;
  const midY = (box.min.y + box.max.y) / 2;
  const midZ = (box.min.z + box.max.z) / 2;

  switch (face) {
    case "top":
      return { center: { x: midX, y: box.max.y, z: midZ }, normal: { x: 0, y: 1, z: 0 } };
    case "bottom":
      return { center: { x: midX, y: box.min.y, z: midZ }, normal: { x: 0, y: -1, z: 0 } };
    case "right":
      return { center: { x: box.max.x, y: midY, z: midZ }, normal: { x: 1, y: 0, z: 0 } };
    case "left":
      return { center: { x: box.min.x, y: midY, z: midZ }, normal: { x: -1, y: 0, z: 0 } };
    case "front":
      return { center: { x: midX, y: midY, z: box.max.z }, normal: { x: 0, y: 0, z: 1 } };
    case "back":
      return { center: { x: midX, y: midY, z: box.min.z }, normal: { x: 0, y: 0, z: -1 } };
  }
}

export function getSectionBoxDimensions(box: BoxBounds3): {
  widthX: number;
  depthY: number;
  heightZ: number;
} {
  return {
    widthX: roundOffset(Math.max(0, box.max.x - box.min.x)),
    depthY: roundOffset(Math.max(0, box.max.z - box.min.z)),
    heightZ: roundOffset(Math.max(0, box.max.y - box.min.y)),
  };
}

export function getSectionBoxFaceSignedOffsetFromBaseCenter(
  base: BoxBounds3,
  activeBox: BoxBounds3,
  face: SectionBoxFace
): number {
  const baseMidX = (base.min.x + base.max.x) / 2;
  const baseMidY = (base.min.y + base.max.y) / 2;
  const baseMidZ = (base.min.z + base.max.z) / 2;

  switch (face) {
    case "top":
      return roundOffset(activeBox.max.y - baseMidY);
    case "bottom":
      return roundOffset(activeBox.min.y - baseMidY);
    case "right":
      return roundOffset(activeBox.max.x - baseMidX);
    case "left":
      return roundOffset(activeBox.min.x - baseMidX);
    case "front":
      return roundOffset(-(activeBox.max.z - baseMidZ));
    case "back":
      return roundOffset(baseMidZ - activeBox.min.z);
  }
}

export type SectionBoxMode = "off" | "1.5m" | "3m" | "5m" | "fit" | "building" | "pose";

export const SECTION_BOX_BUILDING_MARGIN_M = 0.5;

export interface SectionHandleScreenProjection {
  visible: boolean;
  cx: number;
  cy: number;
  hx: number;
  hy: number;
  snx: number;
  sny: number;
  pixelsPerMeter: number;
  isHeadOn: boolean;
  angleDeg: number;
}

/**
 * Computes screen-space position, drag axis vector, and pixel-to-meter ratio
 * for a 3D Section Box face handle using a box-scale-adaptive normal probe and
 * a 3D dot-product head-on check so large whole-building boxes remain draggable.
 */
export function computeSectionHandleScreenProjection(params: {
  box: BoxBounds3;
  face: SectionBoxFace;
  cameraPosition: Point3Like;
  cameraFovDeg: number;
  viewportWidth: number;
  viewportHeight: number;
  projectToNdc: (point: Point3Like) => Point3Like;
  handleOffsetPx?: number;
}): SectionHandleScreenProjection {
  const {
    box,
    face,
    cameraPosition,
    cameraFovDeg,
    viewportWidth,
    viewportHeight,
    projectToNdc,
    handleOffsetPx = 14,
  } = params;

  const hidden: SectionHandleScreenProjection = {
    visible: false,
    cx: 0,
    cy: 0,
    hx: 0,
    hy: 0,
    snx: 0,
    sny: -1,
    pixelsPerMeter: 0,
    isHeadOn: true,
    angleDeg: -90,
  };

  if (viewportWidth <= 0 || viewportHeight <= 0) return hidden;

  const { center, normal } = getSectionBoxFaceCenterAndNormal(box, face);
  const cNdc = projectToNdc(center);
  if (
    !Number.isFinite(cNdc.x) ||
    !Number.isFinite(cNdc.y) ||
    !Number.isFinite(cNdc.z) ||
    cNdc.z < -1 ||
    cNdc.z > 1
  ) {
    return hidden;
  }

  const cx = (cNdc.x * 0.5 + 0.5) * viewportWidth;
  const cy = (-cNdc.y * 0.5 + 0.5) * viewportHeight;

  const maxSpan = Math.max(
    box.max.x - box.min.x,
    box.max.y - box.min.y,
    box.max.z - box.min.z
  );
  const probeMeters = Math.max(1, maxSpan * 0.1);
  const tNdc = projectToNdc({
    x: center.x + normal.x * probeMeters,
    y: center.y + normal.y * probeMeters,
    z: center.z + normal.z * probeMeters,
  });
  const tx = (tNdc.x * 0.5 + 0.5) * viewportWidth;
  const ty = (-tNdc.y * 0.5 + 0.5) * viewportHeight;

  const dx = tx - cx;
  const dy = ty - cy;
  const rawLen = Math.hypot(dx, dy);

  const vx = center.x - cameraPosition.x;
  const vy = center.y - cameraPosition.y;
  const vz = center.z - cameraPosition.z;
  const dist = Math.hypot(vx, vy, vz);
  const viewDot =
    dist > 1e-6
      ? Math.abs((vx * normal.x + vy * normal.y + vz * normal.z) / dist)
      : 0;

  const isHeadOn = viewDot > 0.96 || !Number.isFinite(rawLen) || rawLen < 1e-3;

  let snx: number;
  let sny: number;
  let pixelsPerMeter: number;

  if (!isHeadOn) {
    snx = dx / rawLen;
    sny = dy / rawLen;
    pixelsPerMeter = rawLen / probeMeters;
  } else {
    snx = 0;
    sny = -1;
    const tanHalfFov = Math.tan(
      ((cameraFovDeg > 1 ? cameraFovDeg : 45) * Math.PI) / 360
    );
    pixelsPerMeter =
      dist > 1e-3 && tanHalfFov > 1e-6
        ? viewportHeight / (2 * dist * tanHalfFov)
        : 0;
  }

  const angleDeg = (Math.atan2(sny, snx) * 180) / Math.PI;
  const offsetPx = isHeadOn ? 0 : handleOffsetPx;
  const hx = cx + snx * offsetPx;
  const hy = cy + sny * offsetPx;

  return {
    visible: true,
    cx,
    cy,
    hx,
    hy,
    snx,
    sny,
    pixelsPerMeter,
    isHeadOn,
    angleDeg,
  };
}

export function formatSectionBoxToolbarSuffix(
  mode: SectionBoxMode,
  hasOffsets: boolean,
  isTH: boolean
): string {
  if (mode === "off") return "";
  if (mode === "pose" || hasOffsets) return ": Custom";
  if (mode === "fit") return ": Fit";
  if (mode === "building") return isTH ? ": ทั้งอาคาร" : ": Building";
  return `: ±${mode}`;
}
