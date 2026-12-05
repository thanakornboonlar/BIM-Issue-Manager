import type { GeometryContext } from "./clash-geometry";
import type { Point, ClashResult } from "./clash-xml-parser";
import type { BimIssueModel, IssueCameraPose } from "./types";
export interface ClashHighlight {
  row: ClashResult;
  members?: ClashResult[];
  dimOther: boolean;
  hideOther: boolean;
  showItem1: boolean;
  showItem2: boolean;
}
export interface ViewportCapture {
  image: string;
  cameraPose: IssueCameraPose;
}
export interface ClashViewportApi {
  getLoadedBatchesForClash(): GeometryContext;
  focusClashPoint(point: Point): void;
  captureCurrentViewportDataUrl(): ViewportCapture;
}
export function newSpatialIssue(
  point: Point,
  capture: ViewportCapture,
  fields: Partial<BimIssueModel>,
): BimIssueModel {
  const now = new Date().toISOString();
  return {
    id: crypto.randomUUID(),
    displayId: "",
    title: "",
    description: "",
    issueType: "",
    status: "Open",
    priority: "Normal",
    assignee: "",
    watchers: [],
    level: "",
    location: "",
    rootCause: "",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    timeline: [],
    createdBy: "",
    updatedBy: "",
    updatedAtUtc: now,
    pinMetersX: point.x,
    pinMetersY: point.y,
    pinMetersZ: point.z,
    images: [
      {
        id: crypto.randomUUID(),
        displayOrder: 0,
        imageRole: "Before",
        createdAtUtc: now,
        dataUrl: capture.image,
      },
    ],
    cameraPose: capture.cameraPose,
    ...fields,
  };
}
export function assignDisplayIds(existing: BimIssueModel[], drafts: BimIssueModel[], actor: string) {
  let max = existing.reduce(
    (n, i) => Math.max(n, Number(/^(?:ISSUE|ISS)-(\d+)$/i.exec(i.displayId)?.[1] ?? 0)),
    0,
  );
  return drafts.map((d) => ({
    ...d,
    timeline: [
      {
        id: crypto.randomUUID(),
        kind: "Created" as const,
        category: "CREATED" as const,
        actor,
        occurredAtUtc: d.updatedAtUtc,
      },
      ...d.timeline,
    ],
    displayId: "ISSUE-" + String(++max).padStart(3, "0"),
    createdBy: actor,
    updatedBy: actor,
  }));
}
