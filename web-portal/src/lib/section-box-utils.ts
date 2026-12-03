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
  | { kind: "point"; center: Point3Like };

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
  if (params.issuePinScenePoint) {
    return params.issuePinScenePoint;
  }
  return params.fallbackCenter;
}
