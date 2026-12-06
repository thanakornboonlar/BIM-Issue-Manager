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
  cloudAuthoritative = false,
}: {
  projectId?: string | null;
  projectMembers?: ProjectMemberRecord[];
  teamMembers?: TeamMemberModel[];
  existingIssues?: Array<Pick<BimIssueModel, "assignee" | "watchers">>;
  cloudAuthoritative?: boolean;
}): MemberPickerOption[] {
  const byKey = new Map<string, MemberPickerOption>();
  const knownEmails = new Set<string>();

  for (const member of projectMembers ?? []) {
    if (projectId && member.projectId !== projectId) continue;
    if (member.isSuspended || member.accountSuspended || member.suspendScope === "project" || member.suspendScope === "global") continue;
    const name = (member.displayName || member.email || "").trim();
    if (!name) continue;
    const key = name.toLowerCase();
    const email = member.email?.trim() || "";
    if (cloudAuthoritative && (!email || knownEmails.has(email.toLowerCase()))) continue;
    const badge = member.directoryRole?.trim() || member.role;
    if (!byKey.has(key)) {
      byKey.set(key, {
        value: name,
        label: name,
        badge: badge || undefined,
        email: email || undefined,
      });
    }
    if (email) knownEmails.add(email.toLowerCase());
  }

  for (const member of cloudAuthoritative ? [] : teamMembers ?? []) {
    const name = (member.displayName || member.email || "").trim();
    if (!name) continue;
    const email = member.email?.trim() || "";
    // A synced `.bimsync` snapshot may still carry the previous name for a member whose profile was
    // already updated in the database — never show the same person twice under an outdated name.
    if (email && knownEmails.has(email.toLowerCase())) continue;
    const key = name.toLowerCase();
    const badge =
      [member.disciplineCode?.trim(), member.role?.trim() || member.department?.trim()]
        .filter(Boolean)
        .join(" · ") || (member.isAdmin ? "Admin" : "");
    const existing = byKey.get(key);
    if (existing) {
      if (!existing.badge && badge) existing.badge = badge;
      if (!existing.email && email) existing.email = email;
    } else {
      byKey.set(key, {
        value: name,
        label: name,
        badge: badge || undefined,
        email: email || undefined,
      });
    }
    if (email) knownEmails.add(email.toLowerCase());
  }

  for (const issue of cloudAuthoritative ? [] : existingIssues ?? []) {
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
