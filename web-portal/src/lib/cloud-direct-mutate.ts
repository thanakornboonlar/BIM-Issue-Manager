import {
  formatCanonicalDisplayId,
  parseIssueDisplayNumber,
  resolveEffectiveTimestampMs,
} from "./issue-snapshot-merge";
import { buildUserIdentityTokens, normalizeWatcherList, resolveVerifiedActorDisplayName } from "./issue-permissions";
import { validateSyncPackageMutationsRbac } from "./cloud-sync-rbac";
import type {
  BimCustomFieldDefinition,
  BimIssueModel,
  DeletedSourceTombstone,
  IssueAttachmentEntry,
  IssueDeletion,
  IssueImageEntry,
  IssueTimelineEntry,
  SyncImportSummary,
  TeamMemberModel,
} from "./types";

export const MAX_DIRECT_MUTATIONS_PER_BATCH = 500;

export interface CloudDirectIssuePatch {
  id: string;
  mode: "upsert" | "patch";
  changedFields?: string[];
  issue: Partial<BimIssueModel> & { id: string };
  newTimeline?: IssueTimelineEntry[];
  upsertImages?: IssueImageEntry[];
  deletedImageIds?: string[];
  upsertAttachments?: IssueAttachmentEntry[];
  deletedAttachmentIds?: string[];
  mediaReceipts?: Record<string, string>;
}

export interface CloudDirectMutateRequest {
  projectId: string;
  buildingId: string;
  batchId?: string;
  sourceClient?: "navisworks" | "revit" | "web";
  sourceHostApp?: string;
  sourceModelName?: string;
  mutations?: CloudDirectIssuePatch[];
  deleteIssueIds?: string[];
  deletionDetails?: IssueDeletion[];
  customFields?: BimCustomFieldDefinition[];
}

export interface ApplyCloudDirectMutationsInput {
  existingIssues: BimIssueModel[];
  existingTombstones: string[];
  teamMembers: TeamMemberModel[];
  lastSync: SyncImportSummary | null;
  request: CloudDirectMutateRequest;
  actor: {
    displayName?: string | null;
    email?: string | null;
  };
  isAdmin: boolean;
  serverTimeUtc: string;
}

export type ApplyCloudDirectMutationsResult =
  | {
      ok: true;
      issues: BimIssueModel[];
      tombstones: string[];
      lastSync: SyncImportSummary | null;
      canonicalDisplayIds: Record<string, string>;
      committedIssueIds: string[];
      deletedIssueIds: string[];
    }
  | {
      ok: false;
      status: 400 | 403;
      error: string;
      violatedIssueIds?: string[];
    };

const PATCHABLE_FIELD_MAP: Record<string, keyof BimIssueModel> = {
  title: "title",
  description: "description",
  status: "status",
  priority: "priority",
  discipline: "discipline",
  assignee: "assignee",
  watchers: "watchers",
  duedate: "dueDate",
  startdate: "startDate",
  level: "level",
  location: "location",
  rootcause: "rootCause",
  issuetype: "issueType",
  issuesubtype: "issueSubtype",
  ispublished: "isPublished",
  coordinatemode: "coordinateMode",
  pinmetersx: "pinMetersX",
  pinmetersy: "pinMetersY",
  pinmetersz: "pinMetersZ",
  pin2dxpct: "pin2dXPct",
  pin2dypct: "pin2dYPct",
  floorid: "floorId",
  roomid: "roomId",
  elementrefs: "elementRefs",
  camerapose: "cameraPose",
  customfieldvalues: "customFieldValues",
  viewpointreference: "viewpointReference",
  sourcetype: "sourceType",
  sourcereference: "sourceReference",
  clashtestname: "clashTestName",
  closedby: "closedBy",
  closedatutc: "closedAtUtc",
};

const FIELD_LWW_TIMELINE_KEY: Partial<Record<keyof BimIssueModel, string>> = {
  title: "title",
  description: "description",
  status: "status",
  priority: "priority",
  assignee: "assignee",
  watchers: "watchers",
  dueDate: "duedate",
  startDate: "startdate",
  level: "level",
  location: "location",
  rootCause: "rootcause",
  issueType: "issuetype",
  issueSubtype: "issuesubtype",
  isPublished: "ispublished",
};

function normText(value: unknown): string {
  return String(value ?? "").trim();
}

function lowerId(value: unknown): string {
  return normText(value).toLowerCase();
}

function clampIso(candidateIso: string | undefined, serverIso: string): string {
  const effectiveMs = resolveEffectiveTimestampMs(candidateIso, serverIso);
  if (!effectiveMs) return serverIso;
  const candidateMs = candidateIso ? Date.parse(candidateIso) : Number.NaN;
  if (Number.isFinite(candidateMs) && effectiveMs === candidateMs && candidateIso) {
    return new Date(candidateMs).toISOString();
  }
  return serverIso;
}

function sortTimelineDescending(entries: IssueTimelineEntry[]): IssueTimelineEntry[] {
  return [...entries].sort((a, b) => {
    const am = Date.parse(a.occurredAtUtc);
    const bm = Date.parse(b.occurredAtUtc);
    if (!Number.isNaN(am) && !Number.isNaN(bm) && am !== bm) return bm - am;
    return (b.occurredAtUtc || "").localeCompare(a.occurredAtUtc || "");
  });
}

function mergeTimelineAppendOnly(
  existing: IssueTimelineEntry[] | undefined,
  incoming: IssueTimelineEntry[] | undefined,
  serverIso: string
): IssueTimelineEntry[] {
  const map = new Map<string, IssueTimelineEntry>();
  for (const entry of existing ?? []) {
    const tid = lowerId(entry?.id);
    if (tid) map.set(tid, entry);
  }
  for (const rawEntry of incoming ?? []) {
    const tid = lowerId(rawEntry?.id);
    if (!tid || map.has(tid)) continue; // Committed timeline entries stay immutable.
    map.set(tid, {
      ...rawEntry,
      occurredAtUtc: clampIso(rawEntry.occurredAtUtc, serverIso),
    });
  }
  return sortTimelineDescending(Array.from(map.values()));
}

function mergeMediaEntries<T extends { id: string; contentSha256?: string; archivePackageId?: string; archivePath?: string; r2Key?: string; mediaUrl?: string }>(
  existing: T[] | undefined,
  incoming: T[] | undefined,
  deletedIds: Set<string>
): T[] {
  const map = new Map<string, T>();
  for (const item of existing ?? []) {
    const key = lowerId(item?.id);
    if (!key || deletedIds.has(key)) continue;
    map.set(key, item);
  }
  for (const item of incoming ?? []) {
    const key = lowerId(item?.id);
    if (!key || deletedIds.has(key)) continue;
    const prior = map.get(key);
    map.set(key, {
      ...(prior ?? {}),
      ...item,
      ...(prior?.archivePackageId && !item.archivePackageId ? { archivePackageId: prior.archivePackageId } : {}),
      ...(prior?.archivePath && !item.archivePath ? { archivePath: prior.archivePath } : {}),
      ...(prior?.r2Key && !item.r2Key ? { r2Key: prior.r2Key } : {}),
      ...(prior?.contentSha256 && !item.contentSha256 ? { contentSha256: prior.contentSha256 } : {}),
      ...(prior?.mediaUrl && !item.mediaUrl ? { mediaUrl: prior.mediaUrl } : {}),
    });
  }
  return Array.from(map.values()).filter((item) => !deletedIds.has(lowerId(item.id)));
}

function latestTimelineMsByField(entries: IssueTimelineEntry[], serverIso: string): Map<string, number> {
  const map = new Map<string, number>();
  for (const entry of entries) {
    const key = entry.kind === "StatusChanged"
      ? "status"
      : normText(entry.fieldName).toLowerCase().replace(/[\s_-]+/g, "");
    if (!key) continue;
    const atMs = resolveEffectiveTimestampMs(entry.occurredAtUtc, serverIso);
    const prev = map.get(key);
    if (prev === undefined || atMs > prev) map.set(key, atMs);
  }
  return map;
}

export function normalizeChangedFieldKey(rawField: string): keyof BimIssueModel | null {
  const normalized = normText(rawField).toLowerCase().replace(/[\s_-]+/g, "");
  return PATCHABLE_FIELD_MAP[normalized] ?? null;
}

function buildPatchedCandidate(
  existing: BimIssueModel,
  patch: CloudDirectIssuePatch,
  verifiedActor: string,
  serverIso: string
): BimIssueModel {
  const normalizedKeys = new Set<keyof BimIssueModel>();
  for (const raw of patch.changedFields ?? []) {
    const mapped = normalizeChangedFieldKey(raw);
    if (mapped) normalizedKeys.add(mapped);
  }

  const next: BimIssueModel = {
    ...existing,
    watchers: [...(existing.watchers ?? [])],
    elementRefs: [...(existing.elementRefs ?? [])],
    images: [...(existing.images ?? [])],
    attachments: existing.attachments ? [...existing.attachments] : undefined,
    timeline: [...(existing.timeline ?? [])],
  };

  const incomingTimeline = patch.newTimeline ?? patch.issue.timeline ?? [];
  const incomingFieldMs = latestTimelineMsByField(incomingTimeline, serverIso);
  const existingFieldMs = latestTimelineMsByField(existing.timeline ?? [], serverIso);
  const fallbackPatchMs = resolveEffectiveTimestampMs(patch.issue.updatedAtUtc, serverIso);

  let statusApplied = false;
  for (const field of normalizedKeys) {
    if (!Object.prototype.hasOwnProperty.call(patch.issue, field)) continue;
    const lwwKey = FIELD_LWW_TIMELINE_KEY[field];
    if (lwwKey) {
      const exAt = existingFieldMs.get(lwwKey);
      const inAt = incomingFieldMs.get(lwwKey) ?? fallbackPatchMs;
      if (exAt !== undefined && inAt < exAt) {
        // Concurrent server edit for the exact same field is strictly newer; preserve it while keeping history.
        continue;
      }
    }

    const incomingValue = patch.issue[field];
    if (field === "watchers") {
      next.watchers = normalizeWatcherList(Array.isArray(incomingValue) ? (incomingValue as string[]) : []);
    } else if (field === "customFieldValues") {
      next.customFieldValues = incomingValue && typeof incomingValue === "object"
        ? { ...(incomingValue as Record<string, string>) }
        : undefined;
    } else {
      Object.assign(next, { [field]: incomingValue });
    }
    if (field === "status") {
      statusApplied = true;
    }
  }

  if (statusApplied) {
    if (next.status === "Closed") {
      const patchClosedBy = normText(patch.issue.closedBy);
      next.closedBy = patchClosedBy || verifiedActor || existing.closedBy || "";
      next.closedAtUtc = clampIso(patch.issue.closedAtUtc || patch.issue.updatedAtUtc, serverIso);
    } else {
      next.closedBy = "";
      next.closedAtUtc = "";
    }
  }

  const deletedImages = new Set<string>([
    ...(existing.deletedImageIds ?? []),
    ...(patch.deletedImageIds ?? []),
    ...(patch.issue.deletedImageIds ?? []),
  ].map(lowerId).filter(Boolean));
  const deletedAttachments = new Set<string>([
    ...(existing.deletedAttachmentIds ?? []),
    ...(patch.deletedAttachmentIds ?? []),
    ...(patch.issue.deletedAttachmentIds ?? []),
  ].map(lowerId).filter(Boolean));

  const mergedImages = mergeMediaEntries(
    existing.images,
    patch.upsertImages ?? patch.issue.images,
    deletedImages
  ).sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0));

  const mergedAttachments = mergeMediaEntries(
    existing.attachments,
    patch.upsertAttachments ?? patch.issue.attachments,
    deletedAttachments
  );

  const mergedTimeline = mergeTimelineAppendOnly(existing.timeline, incomingTimeline, serverIso);

  const patchEffectiveMs = resolveEffectiveTimestampMs(patch.issue.updatedAtUtc, serverIso);
  const existingEffectiveMs = resolveEffectiveTimestampMs(existing.updatedAtUtc, serverIso);
  const nextUpdatedAtUtc = patchEffectiveMs >= existingEffectiveMs
    ? clampIso(patch.issue.updatedAtUtc, serverIso)
    : existing.updatedAtUtc;

  return {
    ...next,
    images: mergedImages,
    ...(mergedAttachments.length > 0 || existing.attachments !== undefined || (patch.upsertAttachments?.length ?? 0) > 0 || deletedAttachments.size > 0
      ? { attachments: mergedAttachments }
      : {}),
    deletedImageIds: Array.from(deletedImages),
    deletedAttachmentIds: Array.from(deletedAttachments),
    timeline: mergedTimeline,
    updatedAtUtc: nextUpdatedAtUtc,
    updatedBy: verifiedActor || normText(patch.issue.updatedBy) || existing.updatedBy,
  };
}

function buildUpsertCandidate(
  patch: CloudDirectIssuePatch,
  verifiedActor: string,
  serverIso: string
): BimIssueModel {
  const src = patch.issue;
  const createdAtUtc = clampIso(src.createdAtUtc || src.updatedAtUtc, serverIso);
  const updatedAtUtc = clampIso(src.updatedAtUtc || createdAtUtc, serverIso);
  const deletedImages = Array.from(new Set([...(patch.deletedImageIds ?? []), ...(src.deletedImageIds ?? [])].map(lowerId).filter(Boolean)));
  const deletedAttachments = Array.from(new Set([...(patch.deletedAttachmentIds ?? []), ...(src.deletedAttachmentIds ?? [])].map(lowerId).filter(Boolean)));
  const delImgSet = new Set(deletedImages);
  const delAttSet = new Set(deletedAttachments);

  const images = (patch.upsertImages ?? src.images ?? [])
    .filter((img) => img?.id && !delImgSet.has(lowerId(img.id)))
    .sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0));
  const attachments = (patch.upsertAttachments ?? src.attachments ?? [])
    .filter((att) => att?.id && !delAttSet.has(lowerId(att.id)));

  const incomingTimeline = mergeTimelineAppendOnly([], patch.newTimeline ?? src.timeline, serverIso);
  const actor = verifiedActor || normText(src.updatedBy) || normText(src.createdBy) || "BIM User";
  const status = src.status ?? "Open";

  return {
    id: src.id,
    displayId: normText(src.displayId),
    title: normText(src.title) || "Untitled Issue",
    description: src.description ?? "",
    status,
    priority: src.priority ?? "Normal",
    discipline: src.discipline,
    assignee: src.assignee ?? "",
    watchers: normalizeWatcherList(src.watchers),
    dueDate: src.dueDate,
    startDate: src.startDate,
    level: src.level ?? "",
    location: src.location ?? "",
    rootCause: src.rootCause ?? "",
    issueType: src.issueType,
    issueSubtype: src.issueSubtype,
    isPublished: src.isPublished ?? true,
    coordinateMode: src.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared",
    pinMetersX: src.pinMetersX,
    pinMetersY: src.pinMetersY,
    pinMetersZ: src.pinMetersZ,
    pin2dXPct: src.pin2dXPct,
    pin2dYPct: src.pin2dYPct,
    floorId: src.floorId,
    roomId: src.roomId,
    elementRefs: Array.isArray(src.elementRefs) ? src.elementRefs : [],
    images,
    ...(attachments.length > 0 || src.attachments !== undefined || deletedAttachments.length > 0 ? { attachments } : {}),
    cameraPose: src.cameraPose,
    deletedImageIds: deletedImages,
    deletedAttachmentIds: deletedAttachments,
    timeline: incomingTimeline,
    createdBy: normText(src.createdBy) || actor,
    updatedBy: actor,
    createdAtUtc,
    updatedAtUtc,
    closedBy: status === "Closed" ? (normText(src.closedBy) || actor) : "",
    closedAtUtc: status === "Closed" ? clampIso(src.closedAtUtc || updatedAtUtc, serverIso) : "",
    viewpointReference: src.viewpointReference,
    customFieldValues: src.customFieldValues,
    sourceType: src.sourceType,
    sourceReference: src.sourceReference,
    clashTestName: src.clashTestName,
  };
}

export function applyCloudDirectMutations(input: ApplyCloudDirectMutationsInput): ApplyCloudDirectMutationsResult {
  const request = input.request;
  const mutations = Array.isArray(request.mutations) ? request.mutations : [];
  const deleteIds = Array.from(new Set((request.deleteIssueIds ?? []).map(lowerId).filter(Boolean)));
  if (mutations.length > MAX_DIRECT_MUTATIONS_PER_BATCH) {
    return {
      ok: false,
      status: 400,
      error: `Too many mutations in one batch (maximum ${MAX_DIRECT_MUTATIONS_PER_BATCH}).`,
    };
  }

  const verifiedDisplayName = resolveVerifiedActorDisplayName(input.actor, input.teamMembers);
  const verifiedActor =
    verifiedDisplayName ||
    normText(input.actor.email) ||
    "BIM Coordinator";

  const existingById = new Map<string, BimIssueModel>();
  for (const issue of input.existingIssues ?? []) {
    if (issue?.id) existingById.set(lowerId(issue.id), issue);
  }
  const priorTombstones = new Set((input.existingTombstones ?? []).map(lowerId).filter(Boolean));
  const deleteSet = new Set(deleteIds);

  // Build candidate issues only for requested mutations; never resurrect tombstoned IDs.
  const candidateById = new Map<string, BimIssueModel>();
  for (const patch of mutations) {
    const id = lowerId(patch?.id || patch?.issue?.id);
    if (!id || priorTombstones.has(id) || deleteSet.has(id)) continue;

    const base = candidateById.get(id) ?? existingById.get(id);
    const normalizedPatch: CloudDirectIssuePatch = {
      ...patch,
      id: patch.id || patch.issue.id,
      issue: { ...patch.issue, id: patch.issue?.id || patch.id },
    };

    if (base && normalizedPatch.mode === "patch") {
      candidateById.set(id, buildPatchedCandidate(base, normalizedPatch, verifiedActor, input.serverTimeUtc));
    } else if (base) {
      // Upsert on an already-existing issue merges fields cleanly using patch-style semantics when changedFields exist,
      // or full upsert with timeline/media union via buildUpsertCandidate merged onto base.
      const upsertCandidate = buildUpsertCandidate(normalizedPatch, verifiedActor, input.serverTimeUtc);
      const mergedUpsert = buildPatchedCandidate(
        base,
        {
          id: base.id,
          mode: "patch",
          changedFields: Object.keys(normalizedPatch.issue).filter((k) => k !== "id" && k !== "displayId"),
          issue: upsertCandidate,
          newTimeline: upsertCandidate.timeline,
          upsertImages: upsertCandidate.images,
          deletedImageIds: upsertCandidate.deletedImageIds,
          upsertAttachments: upsertCandidate.attachments,
          deletedAttachmentIds: upsertCandidate.deletedAttachmentIds,
        },
        verifiedActor,
        input.serverTimeUtc
      );
      candidateById.set(id, mergedUpsert);
    } else if (normalizedPatch.mode === "upsert" || normText(normalizedPatch.issue.title)) {
      candidateById.set(id, buildUpsertCandidate(normalizedPatch, verifiedActor, input.serverTimeUtc));
    }
  }

  const candidateIssues = Array.from(candidateById.values());

  // Enforce server-side R7 RBAC identically to .bimsync package validation.
  const verdict = validateSyncPackageMutationsRbac({
    parsed: {
      issues: candidateIssues,
      deletedIssueIds: deleteIds,
    },
    existingIssues: input.existingIssues ?? [],
    actorTokens: buildUserIdentityTokens({
      displayName: verifiedDisplayName,
      email: input.actor.email,
      teamMembers: input.teamMembers,
    }),
    creatorTokens: buildUserIdentityTokens({
      displayName: verifiedDisplayName,
      email: input.actor.email,
    }),
    isAdmin: input.isAdmin,
  });
  if (!verdict.ok) {
    return {
      ok: false,
      status: 403,
      error: verdict.error,
      violatedIssueIds: verdict.violatedIssueIds,
    };
  }

  // Merge candidates and deletes into snapshot while keeping displayIds canonical (R2).
  const allTombstones = Array.from(new Set([...priorTombstones, ...deleteIds]));
  const tombstoneSet = new Set(allTombstones);
  const survivingById = new Map<string, BimIssueModel>();
  const usedNumbers = new Map<number, string>();
  let maxNumber = 0;

  for (const issue of input.existingIssues ?? []) {
    const id = lowerId(issue.id);
    if (!id || tombstoneSet.has(id)) continue;
    survivingById.set(id, issue);
    const num = parseIssueDisplayNumber(issue.displayId);
    if (num > 0 && !usedNumbers.has(num)) {
      usedNumbers.set(num, id);
      maxNumber = Math.max(maxNumber, num);
    }
  }

  const committedIssueIds: string[] = [];
  for (const candidate of candidateIssues) {
    const id = lowerId(candidate.id);
    if (!id || tombstoneSet.has(id)) continue;
    const existing = survivingById.get(id);
    let finalIssue = candidate;
    if (existing) {
      finalIssue = { ...candidate, displayId: existing.displayId };
    } else {
      const requestedNum = parseIssueDisplayNumber(candidate.displayId);
      if (requestedNum > 0 && !usedNumbers.has(requestedNum)) {
        usedNumbers.set(requestedNum, id);
        maxNumber = Math.max(maxNumber, requestedNum);
        finalIssue = { ...candidate, displayId: formatCanonicalDisplayId(requestedNum) };
      } else {
        const allocated = ++maxNumber;
        usedNumbers.set(allocated, id);
        const canonicalDisplayId = formatCanonicalDisplayId(allocated);
        const renumEntry: IssueTimelineEntry = {
          id: `renum-${candidate.id}-${allocated}`,
          kind: "Updated",
          category: "UPDATE",
          actor: "Cloud Sync",
          occurredAtUtc: input.serverTimeUtc,
          fieldName: "IssueNumber",
          previousValue: candidate.displayId || "",
          newValue: canonicalDisplayId,
        };
        finalIssue = {
          ...candidate,
          displayId: canonicalDisplayId,
          timeline: sortTimelineDescending([
            renumEntry,
            ...(candidate.timeline ?? []).filter((entry) => entry.id !== renumEntry.id),
          ]),
        };
      }
    }
    survivingById.set(id, finalIssue);
    committedIssueIds.push(finalIssue.id);
  }

  // Repair any legacy surviving issues missing numbers.
  for (const [id, issue] of survivingById) {
    const num = parseIssueDisplayNumber(issue.displayId);
    if (num <= 0 || usedNumbers.get(num) !== id) {
      const allocated = ++maxNumber;
      usedNumbers.set(allocated, id);
      survivingById.set(id, { ...issue, displayId: formatCanonicalDisplayId(allocated) });
    }
  }

  const finalIssues = Array.from(survivingById.values());
  const canonicalDisplayIds: Record<string, string> = {};
  for (const issue of finalIssues) {
    if (issue.id && issue.displayId) {
      canonicalDisplayIds[lowerId(issue.id)] = issue.displayId;
    }
  }

  // Update deletedSourceTombstones + customFields in lastSync summary.
  const sourceHistory = new Map(
    (input.lastSync?.deletedSourceTombstones ?? []).map((t) => [lowerId(t.issueId), t])
  );
  const deletionDetails = new Map(
    (request.deletionDetails ?? []).map((d) => [lowerId(d.issueId), d])
  );
  for (const deletedId of deleteIds) {
    const victim = existingById.get(deletedId);
    if (victim?.sourceType && victim.sourceReference) {
      const detail = deletionDetails.get(deletedId);
      sourceHistory.set(deletedId, {
        issueId: victim.id,
        sourceType: victim.sourceType,
        sourceReference: victim.sourceReference,
        deletedAtUtc: detail?.deletedAtUtc || input.serverTimeUtc,
        deletedBy: detail?.deletedBy || verifiedActor,
      });
    }
  }

  const imageCount = finalIssues.reduce((sum, iss) => sum + (iss.images?.length ?? 0), 0);
  const beforeCount = finalIssues.reduce(
    (sum, iss) => sum + (iss.images?.filter((img) => img.imageRole === "Before").length ?? 0),
    0
  );
  const afterCount = finalIssues.reduce(
    (sum, iss) => sum + (iss.images?.filter((img) => img.imageRole === "After").length ?? 0),
    0
  );
  const batchToken = (request.batchId || "").trim() || input.serverTimeUtc;

  const nextCustomFields =
    input.isAdmin && Array.isArray(request.customFields) && request.customFields.length > 0
      ? request.customFields
      : input.lastSync?.customFields;

  const nextLastSync: SyncImportSummary = {
    packageId: input.lastSync?.packageId || `direct:${batchToken}`,
    sourceModelName: request.sourceModelName || input.lastSync?.sourceModelName || "",
    sourceHostApp: request.sourceHostApp || input.lastSync?.sourceHostApp || "BIM Issue Manager",
    coordinateMode: input.lastSync?.coordinateMode || "Shared",
    issueCount: finalIssues.length,
    imageCount,
    beforeCount,
    afterCount,
    teamMemberCount: input.teamMembers.length,
    tombstoneCount: allTombstones.length,
    ...(nextCustomFields ? { customFields: nextCustomFields } : {}),
    ...(input.lastSync?.clashAutoAssignRules !== undefined
      ? { clashAutoAssignRules: input.lastSync.clashAutoAssignRules }
      : {}),
    deletedSourceTombstones: Array.from(sourceHistory.values()),
  };

  return {
    ok: true,
    issues: finalIssues,
    tombstones: allTombstones,
    lastSync: nextLastSync,
    canonicalDisplayIds,
    committedIssueIds,
    deletedIssueIds: deleteIds,
  };
}
