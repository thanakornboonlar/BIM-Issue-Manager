export const ISSUE_TYPE_PRESETS = [
  "Coordination",
  "Clash",
  "Design",
  "Quality",
  "Safety",
] as const;

export const ISSUE_SUBTYPE_PRESETS_BY_TYPE: Record<
  (typeof ISSUE_TYPE_PRESETS)[number],
  readonly string[]
> = {
  Coordination: ["Cross-Discipline", "Routing", "Access & Maintenance"],
  Clash: ["Hard Clash", "Clearance", "Duplicate"],
  Design: ["Architectural", "Structural", "MEP", "Missing Info"],
  Quality: ["Modeling Standard", "Naming / Metadata", "Geometry"],
  Safety: ["Egress / Fire", "Guardrail / Fall", "Equipment Clearance"],
};

export const ALL_ISSUE_SUBTYPE_PRESETS: readonly string[] = (() => {
  const seen = new Set<string>();
  const all: string[] = [];
  for (const typeName of ISSUE_TYPE_PRESETS) {
    for (const subtype of ISSUE_SUBTYPE_PRESETS_BY_TYPE[typeName]) {
      const key = subtype.toLowerCase();
      if (!seen.has(key)) {
        seen.add(key);
        all.push(subtype);
      }
    }
  }
  return all;
})();

export function getIssueSubtypePresets(
  issueType?: string | null,
  options?: { fallbackToAll?: boolean },
): readonly string[] {
  const clean = (issueType ?? "").trim().toLowerCase();
  if (clean) {
    const matched = ISSUE_TYPE_PRESETS.find((t) => t.toLowerCase() === clean);
    if (matched) return ISSUE_SUBTYPE_PRESETS_BY_TYPE[matched];
  }
  return options?.fallbackToAll === false ? [] : ALL_ISSUE_SUBTYPE_PRESETS;
}
