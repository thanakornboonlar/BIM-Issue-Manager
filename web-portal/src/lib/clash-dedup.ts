import type { BimIssueModel, DeletedSourceTombstone, IssueElementRef } from "./types";
import type { ClashResult, Point } from "./clash-xml-parser";

export function clashReference(testName: string, row: ClashResult, group = false) {
  const guid = group ? row.groupGuid : row.guid;
  if (guid && row.testGuid)
    return (group ? "clash-group:" : "clash:") + row.testGuid.toLowerCase() + ":" + guid.toLowerCase();
  return "clash-web:" + [testName, ...row.sides.map((s) => s.key)].map(encodeURIComponent).join(":");
}
export function sideRefs(row: ClashResult): IssueElementRef[] {
  return row.sides.flatMap((s, i) =>
    s.elementId ? [{ role: i === 0 ? "SideA" : "SideB", model: s.model, elementId: s.elementId }] : [],
  );
}
export function desktopSourceReference(value?: string) {
  const match =
    /^(clash|clash-group):([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}):([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})$/i.exec(
      value ?? "",
    );
  return match
    ? (match[1].toLowerCase() === "clash" ? "Clash/" : "ClashGroup/") +
        match[2].toLowerCase() +
        "/" +
        match[3].toLowerCase()
    : value;
}
export function webSourceReference(value?: string) {
  return value
    ?.replace(/^ClashGroup\/([^/]+)\/([^/]+)$/i, "clash-group:$1:$2")
    .replace(/^Clash\/([^/]+)\/([^/]+)$/i, "clash:$1:$2");
}
function canonicalReference(value?: string) {
  return webSourceReference(value?.trim())?.toLowerCase();
}
function roleKey(role: string) {
  const key = role.toLowerCase().replace(/[ _-]/g, "");
  if (["b", "2", "clashb", "clash2", "secondary", "sideb", "item2"].includes(key)) return "sideb";
  if (["a", "1", "clasha", "clash1", "primary", "sidea", "item1"].includes(key)) return "sidea";
  return key;
}
export function normalizeModelKey(model?: string): string {
  const base = (model ?? "")
    .split(/[\\/]/)
    .at(-1)
    ?.replace(/\.(?:bimfrag\.zip|rvt|nwc|ifc|nwd|zip)$/i, "")
    .toLowerCase();
  return (base ?? "").replace(/[^a-z0-9]/g, "");
}
function looseModelStem(key: string): string {
  return key.replace(/(?:v\d+|detached)+$/i, "");
}
export function clashModelMatches(
  sideModel: string | undefined,
  loadedModelName: string,
  allLoadedModelNames: string[],
): boolean {
  const sideKey = normalizeModelKey(sideModel);
  if (!sideKey) return true;
  const targetKey = normalizeModelKey(loadedModelName);
  if (!targetKey) return false;
  if (sideKey === targetKey || looseModelStem(sideKey) === looseModelStem(targetKey)) return true;
  const anyModelMatched = allLoadedModelNames.some((name) => {
    const k = normalizeModelKey(name);
    return k && (k === sideKey || looseModelStem(k) === looseModelStem(sideKey));
  });
  return !anyModelMatched;
}
function modelKey(model: string) {
  return normalizeModelKey(model);
}
export function clashGuard(
  reference: string,
  refs: IssueElementRef[],
  point: Point | undefined,
  issues: BimIssueModel[],
  deleted: DeletedSourceTombstone[],
) {
  const duplicate = issues.find((issue) => {
    if (canonicalReference(issue.sourceReference) === canonicalReference(reference)) return true;
    if (!point || issue.pinMetersX == null || issue.pinMetersY == null || issue.pinMetersZ == null)
      return false;
    const overlaps = ["sidea", "sideb"].every((role) =>
      refs.some(
        (ref) =>
          roleKey(ref.role) === role &&
          issue.elementRefs.some(
            (other) =>
              roleKey(other.role) === role &&
              other.elementId === ref.elementId &&
              (!other.model || !ref.model || modelKey(other.model) === modelKey(ref.model)),
          ),
      ),
    );
    return (
      overlaps &&
      Math.hypot(point.x - issue.pinMetersX, point.y - issue.pinMetersY, point.z - issue.pinMetersZ) <= 0.5
    );
  });
  return {
    duplicate,
    tombstone: deleted.find((t) => canonicalReference(t.sourceReference) === canonicalReference(reference)),
  };
}
