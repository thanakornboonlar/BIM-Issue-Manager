import type { IfcStoreyInfo } from "./types";

export type MeasureToolMode = "off" | "distance" | "elevation" | "coordinate";
export type SpotKind = "elevation" | "coordinate";
export type SpotUnit = "m" | "mm";
export type SpotCoordNotation = "NE" | "XYZ";

export interface SpotAnnotation {
  id: string;
  kind: SpotKind;
  bimMeters: { x: number; y: number; z: number };
  elementLabel?: string;
  storeyRelativeLabel?: string;
  gridLabel?: string;
}

/**
 * Formats a linear coordinate or elevation value in meters or millimeters.
 * Uses clean zero formatting (avoids `-0.000` / `-0`) and optional leading `+` when positive.
 */
export function formatSpotNumber(meters: number, unit: SpotUnit, signed = false): string {
  if (!Number.isFinite(meters)) return unit === "mm" ? "0" : "0.000";
  if (unit === "mm") {
    const rawMm = Math.round(meters * 1000);
    const mm = Object.is(rawMm, -0) || rawMm === 0 ? 0 : rawMm;
    const formatted = Math.abs(mm).toLocaleString("en-US");
    if (mm < 0) return `-${formatted}`;
    if (signed && mm > 0) return `+${formatted}`;
    return formatted;
  }
  const rounded = Math.round(meters * 1000) / 1000;
  const clean = Object.is(rounded, -0) || rounded === 0 ? 0 : rounded;
  const fixed = Math.abs(clean).toFixed(3);
  if (clean < 0) return `-${fixed}`;
  if (signed && clean > 0) return `+${fixed}`;
  return fixed;
}

/**
 * Formats a coordinate or elevation value with explicit unit suffix (`m` or `mm`).
 */
export function formatSpotLength(meters: number, unit: SpotUnit, signed = false): string {
  return `${formatSpotNumber(meters, unit, signed)} ${unit}`;
}

/**
 * Formats height relative to the nearest floor/storey at or just below `zMeters`
 * (or relative to the lowest storey if below all storeys).
 */
export function formatRelativeStoreyElevation(
  zMeters: number,
  storeys: readonly IfcStoreyInfo[],
  unit: SpotUnit
): string | undefined {
  if (!Number.isFinite(zMeters) || !storeys || storeys.length === 0) return undefined;
  const sorted = [...storeys]
    .filter((s) => Number.isFinite(s.elevationMeters))
    .sort((a, b) => a.elevationMeters - b.elevationMeters);
  if (sorted.length === 0) return undefined;

  let ref = sorted[0];
  for (const s of sorted) {
    if (s.elevationMeters <= zMeters + 0.05) {
      ref = s;
    } else {
      break;
    }
  }

  const rawName = (ref.name || "").trim() || `EL ${formatSpotNumber(ref.elevationMeters, "m", true)}m`;
  const trimmedName = rawName.length > 20 ? `${rawName.slice(0, 19).trimEnd()}…` : rawName;
  const deltaM = zMeters - ref.elevationMeters;
  return `${trimmedName} ${formatSpotLength(deltaM, unit, true)}`;
}

/**
 * Formats the primary readout shown inside live hover previews and pinned Spot tags.
 */
export function formatSpotMainText(
  kind: SpotKind,
  bim: { x: number; y: number; z: number },
  unit: SpotUnit,
  notation: SpotCoordNotation
): string {
  if (kind === "elevation") {
    return `EL ${formatSpotLength(bim.z, unit, true)}`;
  }
  if (notation === "XYZ") {
    return `X ${formatSpotNumber(bim.x, unit)} · Y ${formatSpotNumber(bim.y, unit)} · Z ${formatSpotNumber(bim.z, unit, true)} ${unit}`;
  }
  return `N ${formatSpotNumber(bim.y, unit)} · E ${formatSpotNumber(bim.x, unit)} · EL ${formatSpotNumber(bim.z, unit, true)} ${unit}`;
}

/**
 * Formats the clipboard text for a pinned Spot Annotation.
 */
export function formatSpotCopyText(
  ann: SpotAnnotation,
  unit: SpotUnit,
  notation: SpotCoordNotation
): string {
  const main = formatSpotMainText(ann.kind, ann.bimMeters, unit, notation);
  const extras = [ann.storeyRelativeLabel, ann.gridLabel].filter(
    (part): part is string => Boolean(part && part.trim())
  );
  return extras.length > 0 ? `${main} · ${extras.join(" · ")}` : main;
}
