import type { DeletedSourceTombstone, SyncImportSummary } from "./types";
import type { ParsedBimsyncPackage } from "./bimsync-parser";

export function mergeSourceHistory(previous: SyncImportSummary | null, issues: { id:string; sourceType?:DeletedSourceTombstone["sourceType"]; sourceReference?:string }[], parsed: ParsedBimsyncPackage) {
  const history=new Map(previous?.deletedSourceTombstones?.map(t=>[t.issueId,t]));
  const deleted=new Set(parsed.deletedIssueIds.map(id=>id.toLowerCase()));
  const details=new Map(parsed.deletionDetails?.map(t=>[t.issueId.toLowerCase(),t]));
  for(const issue of issues) if(deleted.has(issue.id.toLowerCase()) && issue.sourceType && issue.sourceReference)
    history.set(issue.id,{issueId:issue.id,sourceType:issue.sourceType,sourceReference:issue.sourceReference,deletedAtUtc:"",...details.get(issue.id.toLowerCase())});
  for(const t of parsed.deletedSourceTombstones ?? []) history.set(t.issueId,t);
  return { ...parsed.summary, deletedSourceTombstones:Array.from(history.values()) };
}
import type { BimIssueModel, IssueMediaReference } from "./types";

/**
 * Presence-aware Desktop metadata (R1): when the newer record never received one of these fields
 * (undefined, e.g. an older Web delta), keep the value from the other record instead of dropping it.
 * `dueDate` / `issueType` are excluded because their parser conflates "absent" with "cleared".
 */
const CARRIED_DESKTOP_METADATA = [
  "startDate",
  "issueSubtype",
  "closedBy",
  "closedAtUtc",
  "viewpointReference",
  "customFieldValues",
] as const satisfies readonly (keyof BimIssueModel)[];

export function discardFailedIssueEdit<T>(pending: Map<string, T> | undefined, issueId: string, failed: T): boolean {
  if (!pending || pending.get(issueId) !== failed) return false;
  return pending.delete(issueId);
}

export function stripInlineMediaDataUrls(issues: BimIssueModel[]): BimIssueModel[] {
  function strip<T extends IssueMediaReference>({ dataUrl: _dataUrl, ...reference }: T): Omit<T, "dataUrl"> {
    // An archive reference alone cannot render through issueMediaSource.
    return reference.mediaUrl ? reference : { ...reference, dataUrl: _dataUrl };
  }
  return issues.map((issue) => ({
    ...issue,
    images: issue.images.map(strip),
    attachments: issue.attachments?.map(strip),
  }));
}

export function mergeProjectedIssues(
  existing: BimIssueModel[],
  incoming: BimIssueModel[],
  tombstones: string[],
): BimIssueModel[] {
  const removed = new Set(tombstones.map((id) => id.toLowerCase()));
  const byId = new Map(existing.map((issue) => [issue.id.toLowerCase(), issue]));
  for (const id of removed) byId.delete(id);
  for (const next of incoming) {
    const id = next.id.toLowerCase();
    if (removed.has(id)) continue;
    const previous = byId.get(id);
    const takeNext = !previous || Date.parse(next.updatedAtUtc) >= Date.parse(previous.updatedAtUtc);
    const winner = takeNext ? next : previous!;
    const other = takeNext ? previous : next;
    const deletedImages = new Set([...(previous?.deletedImageIds ?? []), ...(next.deletedImageIds ?? [])].map((value) => value.toLowerCase()));
    const deletedAttachments = new Set([...(previous?.deletedAttachmentIds ?? []), ...(next.deletedAttachmentIds ?? [])].map((value) => value.toLowerCase()));
    function mergeMedia<T extends IssueMediaReference & { id: string }>(primary: T[], secondary: T[], deleted: Set<string>) {
      const entries = new Map(secondary.map((item) => [item.id.toLowerCase(), item]));
      for (const item of primary) {
        const key = item.id.toLowerCase();
        const prior = entries.get(key);
        entries.set(key, {
          ...prior,
          ...item,
          ...(!item.archivePackageId && prior?.archivePackageId ? {
            archivePackageId: prior.archivePackageId,
            archivePath: prior.archivePath,
            r2Key: prior.r2Key,
            mediaUrl: prior.mediaUrl,
          } : {}),
        });
      }
      return Array.from(entries.values()).filter((item) => !deleted.has(item.id.toLowerCase()));
    }
    const timeline = new Map(other?.timeline.map((entry) => [entry.id, entry]));
    for (const entry of winner.timeline) timeline.set(entry.id, entry);
    const carried: Partial<BimIssueModel> = {};
    for (const key of CARRIED_DESKTOP_METADATA) {
      if (winner[key] === undefined && other?.[key] !== undefined) {
        Object.assign(carried, { [key]: other[key] });
      }
    }
    // CreatedAtUtc never changes: prefer the existing non-empty value over a newer record's.
    const createdAtUtc = previous?.createdAtUtc || next.createdAtUtc;
    byId.set(id, {
      ...winner,
      ...carried,
      ...(createdAtUtc ? { createdAtUtc } : {}),
      images: mergeMedia(winner.images, other?.images ?? [], deletedImages)
        .sort((a, b) => a.displayOrder - b.displayOrder),
      attachments: mergeMedia(winner.attachments ?? [], other?.attachments ?? [], deletedAttachments),
      deletedImageIds: Array.from(deletedImages),
      deletedAttachmentIds: Array.from(deletedAttachments),
      timeline: Array.from(timeline.values()).sort((a, b) => b.occurredAtUtc.localeCompare(a.occurredAtUtc)),
    });
  }
  return Array.from(byId.values());
}
