import type { ProjectMemberRecord } from "./auth-rbac";
import type { GeometryContext } from "./clash-geometry";
import type { Point, ClashResult } from "./clash-xml-parser";
import type { BimIssueModel, IssueCameraPose, TeamMemberModel } from "./types";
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

export interface MemberPickerOption {
  value: string;
  label: string;
  badge?: string;
  email?: string;
}

export function buildMemberPickerOptions({
  projectId,
  projectMembers,
  teamMembers,
  existingIssues,
}: {
  projectId?: string | null;
  projectMembers?: ProjectMemberRecord[];
  teamMembers?: TeamMemberModel[];
  existingIssues?: Array<Pick<BimIssueModel, "assignee" | "watchers">>;
}): MemberPickerOption[] {
  const byKey = new Map<string, MemberPickerOption>();

  for (const member of projectMembers ?? []) {
    if (projectId && member.projectId !== projectId) continue;
    if (member.isSuspended || member.accountSuspended) continue;
    const name = (member.displayName || member.email || "").trim();
    if (!name) continue;
    const key = name.toLowerCase();
    const badge = member.directoryRole?.trim() || member.role;
    if (!byKey.has(key)) {
      byKey.set(key, {
        value: name,
        label: name,
        badge: badge || undefined,
        email: member.email?.trim() || undefined,
      });
    }
  }

  for (const member of teamMembers ?? []) {
    const name = (member.displayName || member.email || "").trim();
    if (!name) continue;
    const key = name.toLowerCase();
    const badge =
      [member.disciplineCode?.trim(), member.role?.trim() || member.department?.trim()]
        .filter(Boolean)
        .join(" · ") || (member.isAdmin ? "Admin" : "");
    const existing = byKey.get(key);
    if (existing) {
      if (!existing.badge && badge) existing.badge = badge;
      if (!existing.email && member.email?.trim()) existing.email = member.email.trim();
    } else {
      byKey.set(key, {
        value: name,
        label: name,
        badge: badge || undefined,
        email: member.email?.trim() || undefined,
      });
    }
  }

  for (const issue of existingIssues ?? []) {
    const candidates = [issue.assignee, ...(issue.watchers ?? [])];
    for (const raw of candidates) {
      const name = raw?.trim();
      if (!name) continue;
      const key = name.toLowerCase();
      if (!byKey.has(key)) {
        byKey.set(key, { value: name, label: name });
      }
    }
  }

  return Array.from(byKey.values()).sort((a, b) =>
    a.label.localeCompare(b.label, undefined, { sensitivity: "base" }),
  );
}
