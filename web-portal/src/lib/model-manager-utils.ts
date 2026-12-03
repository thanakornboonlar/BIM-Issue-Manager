import type { FederatedModelEntry } from "./types";

export const MODEL_DISCIPLINE_OPTIONS = [
  "AR",
  "ST",
  "MEP",
  "HVAC",
  "FP",
  "FEDERATED",
] as const;

export function inferModelDisciplineFromFileName(fileName: string): string {
  const clean = (fileName || "").trim().toUpperCase();
  if (!clean) return "FEDERATED";
  if (/(^|[_\-\s.])AR($|[_\-\s.])/.test(clean) || clean.includes("ARCH")) return "AR";
  if (/(^|[_\-\s.])(ST|STR|STRUCT)($|[_\-\s.])/.test(clean)) return "ST";
  if (/(^|[_\-\s.])MEP($|[_\-\s.])/.test(clean)) return "MEP";
  if (/(^|[_\-\s.])HVAC($|[_\-\s.])/.test(clean)) return "HVAC";
  if (/(^|[_\-\s.])(FP|FIRE)($|[_\-\s.])/.test(clean)) return "FP";
  return "FEDERATED";
}

export function suggestNextVersionTag(currentVersion?: string): string {
  const clean = (currentVersion || "").trim();
  const vMatch = /^V(\d+)$/i.exec(clean);
  if (vMatch) {
    return `V${Number(vMatch[1]) + 1}`;
  }
  const rMatch = /^R(\d+)$/i.exec(clean);
  if (rMatch) {
    const nextNum = Number(rMatch[1]) + 1;
    return `R${String(nextNum).padStart(rMatch[1].length, "0")}`;
  }
  if (/^\d{4}-\d{2}-\d{2}$/.test(clean)) {
    const today = new Date().toISOString().slice(0, 10);
    return clean === today ? "V2" : today;
  }
  return "V2";
}

function normalizeModelStem(fileName: string): string {
  const withoutExt = (fileName || "").replace(/\.(ifc|bimfrag|zip)$/i, "").trim().toLowerCase();
  return withoutExt
    .replace(/[_\-\s.](r|v|rev)\d+$/i, "")
    .replace(/[_\-\s.]\d{4}-\d{2}-\d{2}$/i, "")
    .trim();
}

export function findSuggestedReplaceTarget(
  fileName: string,
  models: FederatedModelEntry[]
): FederatedModelEntry | null {
  const realModels = models.filter((m) => m.id !== "demo-federated" && m.sourceKind !== "demo");
  if (realModels.length === 0) return null;

  const cleanLower = (fileName || "").trim().toLowerCase();
  if (!cleanLower) return null;

  const exact = realModels.find((m) => m.name.trim().toLowerCase() === cleanLower);
  if (exact) return exact;

  const stem = normalizeModelStem(fileName);
  if (stem) {
    const stemMatch = realModels.find((m) => normalizeModelStem(m.name) === stem);
    if (stemMatch) return stemMatch;
  }

  const disc = inferModelDisciplineFromFileName(fileName);
  if (disc !== "FEDERATED") {
    const sameDisc = realModels.filter(
      (m) => (m.discipline || inferModelDisciplineFromFileName(m.name)).toUpperCase() === disc
    );
    if (sameDisc.length === 1) return sameDisc[0];
  }

  return null;
}

export function formatBytesShort(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return "0 KB";
  const mb = bytes / (1024 * 1024);
  if (mb >= 1) return `${mb.toFixed(1)} MB`;
  const kb = Math.max(1, Math.round(bytes / 1024));
  return `${kb} KB`;
}
