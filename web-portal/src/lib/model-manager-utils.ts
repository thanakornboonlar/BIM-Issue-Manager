import type { FederatedModelEntry } from "./types";

export const MODEL_DISCIPLINE_OPTIONS = [
  "AR",
  "ST",
  "MEP",
  "ME",
  "EE",
  "SN",
  "FP",
  "HVAC",
  "FEDERATED",
] as const;

export const SPECIALIST_DISCIPLINE_OPTIONS = [
  "ID",
  "LA",
  "CV",
  "ELV",
  "FAC",
  "VT",
  "PROC",
] as const;

export const ALL_PRESET_DISCIPLINE_OPTIONS = [
  ...MODEL_DISCIPLINE_OPTIONS,
  ...SPECIALIST_DISCIPLINE_OPTIONS,
] as const;

export const MEP_SUB_DISCIPLINES: ReadonlySet<string> = new Set([
  "ME",
  "EE",
  "SN",
  "FP",
  "HVAC",
]);

const CANONICAL_DISCIPLINE_ORDER = [
  "AR",
  "ST",
  "MEP",
  "ME",
  "EE",
  "SN",
  "FP",
  "HVAC",
  "ID",
  "LA",
  "CV",
  "ELV",
  "FAC",
  "VT",
  "PROC",
  "FEDERATED",
] as const;

const CANONICAL_ORDER_INDEX: ReadonlyMap<string, number> = new Map(
  CANONICAL_DISCIPLINE_ORDER.map((code, idx) => [code, idx])
);

export const MAX_MODEL_DISCIPLINE_TAGS = 6;
export const MAX_MODEL_DISCIPLINE_LENGTH = 64;

export const DISCIPLINE_TOKEN_ALIASES: Readonly<Record<string, string>> = {
  AR: "AR",
  ARC: "AR",
  ARCH: "AR",
  ARCHITECT: "AR",
  ARCHITECTURAL: "AR",
  ST: "ST",
  STR: "ST",
  STRUCT: "ST",
  STRUCTURAL: "ST",
  STRUCTURE: "ST",
  MEP: "MEP",
  ME: "ME",
  MECH: "ME",
  MECHANICAL: "ME",
  EE: "EE",
  EL: "EE",
  ELEC: "EE",
  ELECTRICAL: "EE",
  SN: "SN",
  SAN: "SN",
  SANITARY: "SN",
  PL: "SN",
  PLUMB: "SN",
  PLUMBING: "SN",
  FP: "FP",
  FIRE: "FP",
  FIREPROTECTION: "FP",
  SPRINKLER: "FP",
  HVAC: "HVAC",
  ACMV: "HVAC",
  ID: "ID",
  INT: "ID",
  INTERIOR: "ID",
  LA: "LA",
  LAND: "LA",
  LANDSCAPE: "LA",
  CV: "CV",
  CIVIL: "CV",
  INFRA: "CV",
  INFRASTRUCTURE: "CV",
  ELV: "ELV",
  ICT: "ELV",
  TELECOM: "ELV",
  FAC: "FAC",
  FACADE: "FAC",
  VT: "VT",
  LIFT: "VT",
  ELEVATOR: "VT",
  PROC: "PROC",
  PROCESS: "PROC",
  FEDERATED: "FEDERATED",
  FED: "FEDERATED",
  COMBINED: "FEDERATED",
};

const COMPOUND_DISCIPLINE_TOKENS: Readonly<Record<string, readonly string[]>> = {
  SNFP: ["SN", "FP"],
  FPSN: ["SN", "FP"],
};

export function sanitizeDisciplineToken(raw: string): string {
  const clean = (raw || "").trim().toUpperCase().replace(/[^A-Z0-9]/g, "");
  if (!clean) return "";
  return clean.slice(0, 16);
}

function expandDisciplineTokens(rawToken: string): string[] {
  const clean = sanitizeDisciplineToken(rawToken);
  if (!clean) return [];
  const compound = COMPOUND_DISCIPLINE_TOKENS[clean];
  if (compound) return [...compound];
  const alias = DISCIPLINE_TOKEN_ALIASES[clean];
  return [alias ?? clean];
}

export function normalizeModelDisciplineList(tokens: Iterable<string>): string[] {
  const unique = new Set<string>();
  for (const raw of tokens) {
    for (const code of expandDisciplineTokens(raw)) {
      if (code) unique.add(code);
    }
  }

  // Specific MEP sub-disciplines override generic MEP.
  if (unique.has("MEP")) {
    for (const sub of MEP_SUB_DISCIPLINES) {
      if (unique.has(sub)) {
        unique.delete("MEP");
        break;
      }
    }
  }

  // Specific disciplines override generic FEDERATED.
  if (unique.size > 1 && unique.has("FEDERATED")) {
    unique.delete("FEDERATED");
  }

  if (unique.size === 0) {
    return ["FEDERATED"];
  }

  const sorted = Array.from(unique).sort((a, b) => {
    const ia = CANONICAL_ORDER_INDEX.get(a);
    const ib = CANONICAL_ORDER_INDEX.get(b);
    if (ia !== undefined && ib !== undefined) return ia - ib;
    if (ia !== undefined) return -1;
    if (ib !== undefined) return 1;
    return a.localeCompare(b);
  });

  const out: string[] = [];
  let totalLen = 0;
  for (const code of sorted) {
    if (out.length >= MAX_MODEL_DISCIPLINE_TAGS) break;
    const nextLen = totalLen === 0 ? code.length : totalLen + 1 + code.length;
    if (nextLen > MAX_MODEL_DISCIPLINE_LENGTH) break;
    out.push(code);
    totalLen = nextLen;
  }

  return out.length > 0 ? out : ["FEDERATED"];
}

/**
 * Parses arbitrary delimiter-separated discipline strings
 * (`MEP_EE`, `MEP-EE`, `ME+EE`, `ME EE`, `SN/FP`, `EQ GAS`, etc.)
 * into a canonical list of discipline tags.
 */
export function parseModelDisciplines(value?: string | null): string[] {
  const raw = (value || "").trim();
  if (!raw) return ["FEDERATED"];
  const parts = raw.split(/[^A-Za-z0-9]+/).filter(Boolean);
  if (parts.length === 0) return ["FEDERATED"];
  return normalizeModelDisciplineList(parts);
}

export function formatModelDisciplines(disciplines: Iterable<string>): string {
  return normalizeModelDisciplineList(disciplines).join("+");
}

/**
 * Extracts recognized discipline codes from a model filename regardless of delimiter
 * (`_`, `-`, `+`, space, `/`, `.`, etc.) while ignoring non-discipline words like `FRAME` or `NAME`.
 */
export function detectModelDisciplinesFromFileName(fileName: string): string[] {
  const withoutExt = (fileName || "")
    .trim()
    .replace(/\.(ifc|bimfrag|zip|rvt|nwc|nwd|nwf)$/i, "");
  if (!withoutExt) return ["FEDERATED"];
  const tokens = withoutExt.toUpperCase().split(/[^A-Z0-9]+/).filter(Boolean);
  const matched: string[] = [];
  for (const token of tokens) {
    const compound = COMPOUND_DISCIPLINE_TOKENS[token];
    if (compound) {
      matched.push(...compound);
      continue;
    }
    const mapped = DISCIPLINE_TOKEN_ALIASES[token];
    if (mapped) {
      matched.push(mapped);
    }
  }
  return matched.length > 0 ? normalizeModelDisciplineList(matched) : ["FEDERATED"];
}

/**
 * Resolves the effective model discipline when combining two candidates
 * (for example target model discipline + file/element discipline).
 * When `MEP` appears alongside explicit MEP sub-disciplines (`ME`, `EE`, `SN`, `FP`, `HVAC`),
 * the specific sub-disciplines always win. When `primary` has multiple tags (e.g. `ME+EE`) and
 * `secondary` is a matching single element discipline (`EE`), narrows to `EE`.
 */
export function resolvePreferredModelDiscipline(
  primary?: string | null,
  secondary?: string | null
): string {
  const pList = parseModelDisciplines(primary);
  const sList = parseModelDisciplines(secondary);
  const pIsFed = pList.length === 1 && pList[0] === "FEDERATED";
  const sIsFed = sList.length === 1 && sList[0] === "FEDERATED";
  const pIsMep = pList.length === 1 && pList[0] === "MEP";
  const sIsMep = sList.length === 1 && sList[0] === "MEP";
  const sHasMepSub = sList.some((d) => MEP_SUB_DISCIPLINES.has(d));
  const pHasMepSub = pList.some((d) => MEP_SUB_DISCIPLINES.has(d));

  if (pIsFed && !sIsFed) {
    return formatModelDisciplines(sList);
  }
  if (pIsMep && sHasMepSub) {
    return formatModelDisciplines(sList);
  }
  if (sIsMep && pHasMepSub) {
    return formatModelDisciplines(pList);
  }
  if (pList.length > 1 && sList.length === 1 && !sIsFed && pList.includes(sList[0])) {
    return sList[0];
  }
  return formatModelDisciplines(pList);
}

export function inferModelDisciplineFromFileName(fileName: string): string {
  return formatModelDisciplines(detectModelDisciplinesFromFileName(fileName));
}

export function inferElementDisciplineFromIfcType(ifcTypeName: string): string {
  const t = (ifcTypeName || "").toUpperCase();
  if (/BEAM|COLUMN|FOOTING|PILE|SLAB|STRUCTURAL/.test(t)) return "ST";
  if (/FIRESUPPRESSION|SPRINKLER/.test(t)) return "FP";
  if (/DUCT|AIRTERMINAL|DAMPER|FAN/.test(t)) return "HVAC";
  if (/CABLECARRIER|ELECTRIC|LIGHTFIXTURE|OUTLET|SWITCHINGDEVICE/.test(t)) return "EE";
  if (/PLUMBING|SANITARY/.test(t)) return "SN";
  if (/CHILLER|BOILER|COIL|COMPRESSOR|HEATEXCHANGER|COOLINGTOWER|UNITARYEQUIPMENT/.test(t)) return "ME";
  if (/PIPE|VALVE|PUMP|FLOW/.test(t)) return "MEP";
  return "AR";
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
      (m) => formatModelDisciplines(parseModelDisciplines(m.discipline || inferModelDisciplineFromFileName(m.name))) === disc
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
