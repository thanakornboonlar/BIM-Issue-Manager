import type { IssueElementRef } from "./types";
import { detectModelDisciplinesFromFileName, MEP_SUB_DISCIPLINES } from "./model-manager-utils";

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
  const detected = detectModelDisciplinesFromFileName(modelName).filter(
    (d) => d !== "FEDERATED"
  );
  if (detected.length === 0) {
    return { badge: "BIM", tone: "default" };
  }

  const allMepLike = detected.every(
    (d) => d === "MEP" || d === "ELV" || MEP_SUB_DISCIPLINES.has(d)
  );
  const badge =
    detected.length > 2 && allMepLike
      ? "MEP"
      : detected.slice(0, 2).join("-");

  let tone: ElementDisciplineTone = "default";
  if (allMepLike) {
    tone = "mep";
  } else if (detected.length === 1 && detected[0] === "ST") {
    tone = "st";
  } else if (detected.length === 1 && detected[0] === "AR") {
    tone = "ar";
  }

  return { badge, tone };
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

export type ClashSide = "sideA" | "sideB";

export function classifyElementRefSide(role: string): ClashSide {
  const norm = (role || "").trim().toLowerCase();
  if (
    norm === "b" ||
    norm === "2" ||
    norm.includes("clashb") ||
    norm.includes("clash b") ||
    norm.includes("clash2") ||
    norm.includes("clash 2") ||
    norm.includes("secondary") ||
    norm.includes("sideb") ||
    norm.includes("side b") ||
    norm.includes("item2")
  ) {
    return "sideB";
  }
  return "sideA";
}

export function splitIssueRefIdsBySide(elementRefs: IssueElementRef[]): {
  sideAIds: Set<string>;
  sideBIds: Set<string>;
  allIds: Set<string>;
} {
  const sideAIds = new Set<string>();
  const sideBIds = new Set<string>();
  const allIds = new Set<string>();
  const validRefs: IssueElementRef[] = [];

  for (const ref of elementRefs ?? []) {
    if (!ref || !Number.isFinite(ref.elementId) || ref.elementId <= 0) continue;
    validRefs.push(ref);
    const idStr = String(ref.elementId);
    allIds.add(idStr);
    const side = classifyElementRefSide(ref.role);
    if (side === "sideA") {
      sideAIds.add(idStr);
      sideBIds.delete(idStr);
    } else if (!sideAIds.has(idStr)) {
      sideBIds.add(idStr);
    }
  }

  // Fallback for multi-model issues where all refs share a Side A / default role:
  // assign the first model's elements to Side A (Red) and 2nd+ models to Side B (Green).
  if (sideBIds.size === 0 && sideAIds.size > 1) {
    const distinctModels: string[] = [];
    for (const ref of validRefs) {
      const mNorm = (ref.model || "").trim().toLowerCase();
      if (mNorm && !distinctModels.includes(mNorm)) {
        distinctModels.push(mNorm);
      }
    }
    if (distinctModels.length >= 2) {
      const firstModel = distinctModels[0];
      sideAIds.clear();
      sideBIds.clear();
      for (const ref of validRefs) {
        const idStr = String(ref.elementId);
        const mNorm = (ref.model || "").trim().toLowerCase();
        if (!mNorm || mNorm === firstModel) {
          sideAIds.add(idStr);
          sideBIds.delete(idStr);
        } else if (!sideAIds.has(idStr)) {
          sideBIds.add(idStr);
        }
      }
    }
  }

  return { sideAIds, sideBIds, allIds };
}
