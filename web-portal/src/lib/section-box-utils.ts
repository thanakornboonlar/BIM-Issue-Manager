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
export const SECTION_BOX_STEP_OPTIONS = [0.5, 1, 2, 5] as const;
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

function clampDelta(val: number, maxDelta = SECTION_BOX_MAX_DELTA): number {
  return Math.max(-maxDelta, Math.min(maxDelta, val));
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
  const candidate = clampDelta(offsets[face] + deltaOutward, maxDelta);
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
    let negVal = clampDelta(offsets[negFace] + deltaOutward, maxDelta);
    let posVal = clampDelta(offsets[posFace] + deltaOutward, maxDelta);
    const totalSpan = baseSpan + negVal + posVal;
    if (totalSpan < minSpan) {
      const deficit = minSpan - totalSpan;
      negVal = clampDelta(negVal + deficit / 2, maxDelta);
      posVal = clampDelta(posVal + deficit / 2, maxDelta);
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
