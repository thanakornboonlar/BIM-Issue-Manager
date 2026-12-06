import type { BimIssueModel, ClashAutoAssignRuleModel, DeletedSourceTombstone, IssueElementRef, IssuePriority, IssueStatus } from "./types";
import type { ClashResult, ClashTest, Point } from "./clash-xml-parser";

const GUID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const STRUCTURED_CLASH_REFERENCE = /^(?:clash|clash-group):([^:]+):[^:]+$/i;

export function clashReference(testName: string, row: ClashResult, group = false) {
  // Report rows without an XML GUID still have a deterministic ID. Local worker rows retain their legacy reference.
  const guid = group ? row.groupGuid : row.guid || (GUID.test(row.id) ? row.id : undefined);
  if (guid && row.testGuid)
    return (group ? "clash-group:" : "clash:") + row.testGuid.toLowerCase() + ":" + guid.toLowerCase();
  return "clash-web:" + [testName, ...row.sides.map((s) => s.key)].map(encodeURIComponent).join(":");
}
export function sideRefs(row: ClashResult): IssueElementRef[] {
  return row.sides.flatMap((s, i) =>
    s.elementId ? [{ role: i === 0 ? "SideA" : "SideB", model: s.model, elementId: s.elementId,
      ...(s.idKind ? { idKind: s.idKind } : {}), ...(s.ifcGlobalId ? { ifcGlobalId: s.ifcGlobalId } : {}) }] : [],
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
export function isStructuredClashReference(value?: string): boolean {
  return STRUCTURED_CLASH_REFERENCE.test(canonicalReference(value) ?? "");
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
export function issueRefMatchesIfcElement(
  ref: Pick<IssueElementRef, "elementId" | "model" | "idKind" | "ifcGlobalId">,
  entry: { expressId?: number; revitElementId?: string; globalId?: string; name?: string },
  modelName: string,
  loadedNames: string[],
): boolean {
  const isIfc = ref.idKind === "ifcExpress";
  const modelCandidates = isIfc && ref.model ? [...loadedNames, ref.model] : loadedNames;
  if (!clashModelMatches(ref.model, modelName, modelCandidates)) return false;
  if (isIfc) {
    if (ref.ifcGlobalId && entry.globalId) return ref.ifcGlobalId === entry.globalId;
    return entry.expressId === ref.elementId;
  }
  const targetId = String(ref.elementId);
  if (entry.revitElementId?.trim() === targetId) return true;
  const nameId = entry.name ? /:(\d+)$/.exec(entry.name.trim())?.[1] : undefined;
  return nameId === targetId;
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
  const canonical = canonicalReference(reference);
  const exact = canonical ? issues.find((issue) => canonicalReference(issue.sourceReference) === canonical) : undefined;
  const structured = isStructuredClashReference(reference);
  const duplicate = exact ?? issues.find((issue) => {
    if (structured && isStructuredClashReference(issue.sourceReference)) return false;
    if (!point || issue.pinMetersX == null || issue.pinMetersY == null || issue.pinMetersZ == null)
      return false;
    const overlaps = ["sidea", "sideb"].every((role) =>
      refs.some(
        (ref) =>
          roleKey(ref.role) === role &&
          issue.elementRefs.some(
            (other) =>
              roleKey(other.role) === role &&
              (other.idKind ?? "revit") === (ref.idKind ?? "revit") &&
              (other.ifcGlobalId && ref.ifcGlobalId
                ? other.ifcGlobalId === ref.ifcGlobalId
                : other.elementId === ref.elementId) &&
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
    tombstone: canonical ? deleted.find((t) => canonicalReference(t.sourceReference) === canonical) : undefined,
  };
}

export function countLinkedClashIssues(
  tests: readonly ClashTest[],
  rows: readonly ClashResult[],
  issues: BimIssueModel[],
): Map<string, number> {
  const testsByGuid = new Map(tests.map((test) => [test.guid.toLowerCase(), test]));
  const issueIdsByTest = new Map(tests.map((test) => [test.guid, new Set<string>()]));
  let hasLegacyIssues = false;

  for (const issue of issues) {
    const match = STRUCTURED_CLASH_REFERENCE.exec(canonicalReference(issue.sourceReference) ?? "");
    if (match) {
      const test = testsByGuid.get(match[1]);
      if (test) issueIdsByTest.get(test.guid)?.add(issue.id.toLowerCase());
    } else {
      hasLegacyIssues = true;
    }
  }

  if (hasLegacyIssues) {
    const legacyMatches = new Map<string, Set<string>>();
    for (const row of rows) {
      const test = testsByGuid.get(row.testGuid.toLowerCase());
      if (!test) continue;
      const { duplicate } = clashGuard(clashReference(test.name, row), sideRefs(row), row.pointMeters, issues, []);
      if (!duplicate || isStructuredClashReference(duplicate.sourceReference)) continue;
      const recordedTest = duplicate.clashTestName?.trim().toLowerCase();
      if (recordedTest && recordedTest !== test.name.trim().toLowerCase()) continue;
      const id = duplicate.id.toLowerCase();
      const matches = legacyMatches.get(id) ?? new Set<string>();
      matches.add(test.guid);
      legacyMatches.set(id, matches);
    }
    // A legacy spatial match can point at multiple rows. Count it once when its test is unambiguous.
    for (const [id, matches] of legacyMatches) {
      if (matches.size === 1) {
        for (const testGuid of matches) issueIdsByTest.get(testGuid)?.add(id);
      }
    }
  }

  return new Map(Array.from(issueIdsByTest, ([testGuid, ids]) => [testGuid, ids.size]));
}

const ISSUE_PRIORITIES: readonly IssuePriority[] = ["Low", "Normal", "High", "Critical"];

/** Mirrors C# `Enum.TryParse<IssuePriority>(raw, ignoreCase: true)` (names or 0–3 ordinals). */
export function parseIssuePriority(raw: unknown): IssuePriority | undefined {
  const text = String(raw ?? "").trim();
  if (!text) return undefined;
  if (/^\d+$/.test(text)) return ISSUE_PRIORITIES[Number(text)];
  return ISSUE_PRIORITIES.find((p) => p.toLowerCase() === text.toLowerCase());
}

function readKeyIgnoreCase(obj: Record<string, unknown>, key: string): unknown {
  if (key in obj) return obj[key];
  const lower = key.toLowerCase();
  for (const k of Object.keys(obj)) if (k.toLowerCase() === lower) return obj[k];
  return undefined;
}

/** Normalizes raw `autoAssignRules` JSON (Desktop camelCase or Web PascalCase) into Web models. */
export function normalizeClashAutoAssignRules(raw: unknown): ClashAutoAssignRuleModel[] {
  if (!Array.isArray(raw)) return [];
  const rules: ClashAutoAssignRuleModel[] = [];
  for (const item of raw) {
    if (!item || typeof item !== "object") continue;
    const obj = item as Record<string, unknown>;
    const active = readKeyIgnoreCase(obj, "isActive");
    const priority = parseIssuePriority(readKeyIgnoreCase(obj, "defaultPriority"));
    const updatedAtUtc = String(readKeyIgnoreCase(obj, "updatedAtUtc") ?? "").trim();
    rules.push({
      id: String(readKeyIgnoreCase(obj, "id") ?? "").trim(),
      // Desktop ReadBool(dict, "isActive", true): missing means active.
      isActive: active == null ? true : active === true || String(active).toLowerCase() === "true",
      pattern: String(readKeyIgnoreCase(obj, "pattern") ?? ""),
      assignee: String(readKeyIgnoreCase(obj, "assignee") ?? ""),
      ...(priority ? { defaultPriority: priority } : {}),
      ...(updatedAtUtc ? { updatedAtUtc } : {}),
    });
  }
  return rules;
}

/**
 * 1:1 port of C# `ClashAutoAssignMatcher.Match`: first active rule (in order) whose `|` / `;`
 * separated keywords (trimmed, empty skipped) occur in the clash test name, case-insensitively.
 */
export function matchClashAutoAssignRule(
  clashTestName: string | null | undefined,
  rules: readonly ClashAutoAssignRuleModel[] | null | undefined,
): ClashAutoAssignRuleModel | null {
  if (!clashTestName || !clashTestName.trim() || !rules) return null;
  const haystack = clashTestName.toUpperCase();
  for (const rule of rules) {
    if (!rule || !rule.isActive || !rule.pattern || !rule.pattern.trim()) continue;
    for (const keyword of rule.pattern.split(/[|;]/)) {
      const kw = keyword.trim();
      if (kw.length > 0 && haystack.includes(kw.toUpperCase())) return rule;
    }
  }
  return null;
}

export function resolveClashIssueSubtype(testType?: string | null): string {
  const raw = (testType ?? "").trim();
  const key = raw.toLowerCase().replace(/[\s_-]+/g, "");
  if (key === "hard" || key === "hardconservative" || key === "hardclash") return "Hard Clash";
  if (key === "clearance") return "Clearance";
  if (key === "duplicate" || key === "duplicates") return "Duplicate";
  return raw;
}

export function formatClashIssueDescription(
  testName: string,
  row: ClashResult,
  groupInfo?: { isGroup: boolean; memberCount: number },
): string {
  const header =
    groupInfo?.isGroup && groupInfo.memberCount > 0
      ? `Clash Test: ${testName} (Group · ${groupInfo.memberCount} clashes)`
      : `Clash Test: ${testName} (${row.name})`;
  const lines = [header];
  if (row.gridLocation || row.level) {
    lines.push(`Location: ${[row.gridLocation, row.level].filter(Boolean).join(" : ")}`);
  }
  if (row.penetrationMeters != null) {
    lines.push(`Penetration: ${(row.penetrationMeters * 1000).toFixed(1)} mm`);
  }
  row.sides.forEach((s, idx) => {
    const tag = idx === 0 ? "Side A" : "Side B";
    const parts = [s.name, s.category, s.model, s.elementId ? `#${s.elementId}` : ""].filter(Boolean);
    if (parts.length) lines.push(`${tag}: ${parts.join(" · ")}`);
  });
  if (row.comments?.length) {
    lines.push("Navisworks Log:");
    row.comments.forEach((c) => {
      lines.push(`- [${c.createdAt || "-"}] ${c.user}: ${c.body}`);
    });
  }
  return lines.join("\n");
}

/** Shared defaults chosen in the Batch Clash → Issue pre-fill modal. */
export interface BatchClashIssueOverrides {
  /** "rule" = clash assignee, else the matching Auto-Assign Rule (recommended); "fixed" = one assignee for all. */
  assigneeMode: "rule" | "fixed";
  assignee?: string;
  /** "rule" = matching rule's default priority, else the clash test priority; "fixed" = one priority for all. */
  priorityMode: "rule" | "fixed";
  priority?: IssuePriority;
  status?: IssueStatus;
  startDate?: string;
  watchers?: string[];
  dueDate?: string;
  issueType?: string;
  issueSubtype?: string;
  rootCause?: string;
  /** Published (true) or Draft (false, R15) for every created issue. */
  isPublished?: boolean;
}

export interface ClashIssueAssignment {
  assignee: string;
  priority: IssuePriority;
  rule: ClashAutoAssignRuleModel | null;
  assigneeFromRule: boolean;
  priorityFromRule: boolean;
}

/**
 * Assignee / priority for an issue created from a clash: a fixed batch value wins; otherwise the
 * clash's own assignee is kept and, only when it is empty, the matching Auto-Assign Rule fills the
 * assignee and its default priority (the clash test priority is the fallback).
 */
export function resolveClashIssueAssignment(input: {
  clashTestName: string;
  clashAssignee?: string | null;
  fallbackPriority: IssuePriority;
  rules?: readonly ClashAutoAssignRuleModel[] | null;
  overrides?: Pick<BatchClashIssueOverrides, "assigneeMode" | "assignee" | "priorityMode" | "priority"> | null;
}): ClashIssueAssignment {
  const rule = matchClashAutoAssignRule(input.clashTestName, input.rules);
  const clashAssignee = (input.clashAssignee ?? "").trim();
  const fixedAssignee = input.overrides?.assigneeMode === "fixed" ? (input.overrides.assignee ?? "").trim() : "";
  const ruleApplies = Boolean(rule) && !clashAssignee && !fixedAssignee;
  const ruleAssignee = ruleApplies ? (rule!.assignee ?? "").trim() : "";
  const assignee = fixedAssignee || clashAssignee || ruleAssignee;

  const fixedPriority = input.overrides?.priorityMode === "fixed" ? input.overrides.priority : undefined;
  const rulePriority = ruleApplies || (rule && input.overrides?.assigneeMode === "fixed") ? rule?.defaultPriority : undefined;
  const priority = fixedPriority ?? rulePriority ?? input.fallbackPriority;
  return {
    assignee,
    priority,
    rule,
    assigneeFromRule: Boolean(ruleAssignee) && assignee === ruleAssignee,
    priorityFromRule: !fixedPriority && Boolean(rulePriority),
  };
}
