import type { IssueElementRef } from "./types";

export type ElementDisciplineTone = "st" | "mep" | "ar" | "default";

export interface GroupedElementRef {
  model: string;
  badge: string;
  tone: ElementDisciplineTone;
  elementIds: number[];
}

export function inferModelDisciplineBadge(modelName: string): {
  badge: string;
  tone: ElementDisciplineTone;
} {
  const upper = (modelName || "").toUpperCase();
  if (/(^|[\W_])(SN[-_]?FP|FP[-_]?SN)([\W_]|$)/.test(upper)) {
    return { badge: "SN-FP", tone: "mep" };
  }
  if (/(^|[\W_])(HVAC|AC)([\W_]|$)/.test(upper)) {
    return { badge: "HVAC", tone: "mep" };
  }
  if (/(^|[\W_])(FP|FIRE)([\W_]|$)/.test(upper)) {
    return { badge: "FP", tone: "mep" };
  }
  if (/(^|[\W_])(SN|SAN|PL|PLUMB)([\W_]|$)/.test(upper)) {
    return { badge: "SN", tone: "mep" };
  }
  if (/(^|[\W_])(EE|EL|ELEC)([\W_]|$)/.test(upper)) {
    return { badge: "EE", tone: "mep" };
  }
  if (/(^|[\W_])MEP([\W_]|$)/.test(upper)) {
    return { badge: "MEP", tone: "mep" };
  }
  if (/(^|[\W_])(ST|STR|STRUCT)([\W_]|$)/.test(upper)) {
    return { badge: "ST", tone: "st" };
  }
  if (/(^|[\W_])(AR|ARCH)([\W_]|$)/.test(upper)) {
    return { badge: "AR", tone: "ar" };
  }
  return { badge: "BIM", tone: "default" };
}

export function groupElementRefsByModel(refs: IssueElementRef[]): GroupedElementRef[] {
  const byModel = new Map<string, { badge: string; tone: ElementDisciplineTone; seen: Set<number>; ids: number[] }>();

  for (const ref of refs) {
    if (!Number.isFinite(ref.elementId)) continue;
    const model = (ref.model || "").trim() || "Unknown Model";
    let bucket = byModel.get(model);
    if (!bucket) {
      const { badge, tone } = inferModelDisciplineBadge(model);
      bucket = { badge, tone, seen: new Set<number>(), ids: [] };
      byModel.set(model, bucket);
    }
    if (!bucket.seen.has(ref.elementId)) {
      bucket.seen.add(ref.elementId);
      bucket.ids.push(ref.elementId);
    }
  }

  return Array.from(byModel.entries()).map(([model, b]) => ({
    model,
    badge: b.badge,
    tone: b.tone,
    elementIds: b.ids,
  }));
}

export function formatElementIdsForRevit(ids: number[]): string {
  const seen = new Set<number>();
  const unique: number[] = [];
  for (const id of ids) {
    if (!Number.isFinite(id) || seen.has(id)) continue;
    seen.add(id);
    unique.push(id);
  }
  return unique.join(", ");
}
