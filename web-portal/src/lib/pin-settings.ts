import type { IssueStatus } from "./types";

export type PushpinShapeStyle = "Lollipop" | "Teardrop" | "Hexagon" | "Pill";
export type PushpinSizePreset = "S" | "M" | "L";
export type PushpinLabelFormat = "ShortNumber" | "PrefixCode" | "None";
export type PushpinStatusColors = Record<IssueStatus, string>;

export interface WebPushpinSettings {
  shape: PushpinShapeStyle;
  size: PushpinSizePreset;
  labelFormat: PushpinLabelFormat;
  showCrosshairReticle: boolean;
  dimUnselected: boolean;
  defaultShowPushpins: boolean;
  maxRenderDistanceMeters: number | null;
  statusColors: PushpinStatusColors;
}

export const PUSHPIN_SHAPES: readonly PushpinShapeStyle[] = ["Lollipop", "Teardrop", "Hexagon", "Pill"];
export const PUSHPIN_SIZES: readonly PushpinSizePreset[] = ["S", "M", "L"];
export const PUSHPIN_DISTANCE_PRESETS: ReadonlyArray<number | null> = [null, 15, 30, 50, 100, 200];

export const WEB_PORTAL_PIN_COLORS: Readonly<PushpinStatusColors> = Object.freeze({
  Open: "#0E7490",
  InProgress: "#B45309",
  InReview: "#A16207",
  Pending: "#15803D",
  Closed: "#475569",
});

export const DESKTOP_NAVIS_PIN_COLORS: Readonly<PushpinStatusColors> = Object.freeze({
  Open: "#DC2626",
  InProgress: "#EA580C",
  InReview: "#CA8A04",
  Pending: "#16A34A",
  Closed: "#64748B",
});

export const DEFAULT_WEB_PUSHPIN_SETTINGS: WebPushpinSettings = {
  shape: "Lollipop",
  size: "S",
  labelFormat: "ShortNumber",
  showCrosshairReticle: true,
  dimUnselected: true,
  defaultShowPushpins: true,
  maxRenderDistanceMeters: 50,
  statusColors: { ...WEB_PORTAL_PIN_COLORS },
};

export const PUSHPIN_SETTINGS_STORAGE_KEY = "bim_web_pushpin_settings_v1";
export const PUSHPIN_SETTINGS_EVENT = "bim-pushpin-settings-changed";

export function normalizeHexColor(raw: unknown, fallback: string): string {
  const text = String(raw ?? "").trim();
  const hex3 = /^#([0-9a-f]{3})$/i.exec(text);
  if (hex3) {
    const [r, g, b] = hex3[1].toUpperCase().split("");
    return `#${r}${r}${g}${g}${b}${b}`;
  }
  const hex6 = /^#([0-9a-f]{6})$/i.exec(text);
  if (hex6) {
    return `#${hex6[1].toUpperCase()}`;
  }
  return fallback;
}

function normalizeShape(raw: unknown): PushpinShapeStyle {
  return PUSHPIN_SHAPES.includes(raw as PushpinShapeStyle)
    ? (raw as PushpinShapeStyle)
    : DEFAULT_WEB_PUSHPIN_SETTINGS.shape;
}

function normalizeSize(raw: unknown): PushpinSizePreset {
  return PUSHPIN_SIZES.includes(raw as PushpinSizePreset)
    ? (raw as PushpinSizePreset)
    : DEFAULT_WEB_PUSHPIN_SETTINGS.size;
}

function normalizeLabelFormat(raw: unknown): PushpinLabelFormat {
  if (raw === "ShortNumber" || raw === "PrefixCode" || raw === "None") return raw;
  return DEFAULT_WEB_PUSHPIN_SETTINGS.labelFormat;
}

function normalizeMaxDistance(raw: unknown): number | null {
  if (raw === null || raw === "") return null;
  if (raw === undefined) return DEFAULT_WEB_PUSHPIN_SETTINGS.maxRenderDistanceMeters;
  const num = Number(raw);
  if (!Number.isFinite(num) || num <= 0) return null;
  return Math.round(num);
}

export function normalizePushpinSettings(raw: unknown): WebPushpinSettings {
  if (!raw || typeof raw !== "object") {
    return {
      ...DEFAULT_WEB_PUSHPIN_SETTINGS,
      statusColors: { ...WEB_PORTAL_PIN_COLORS },
    };
  }
  const obj = raw as Record<string, unknown>;
  const rawColors =
    obj.statusColors && typeof obj.statusColors === "object"
      ? (obj.statusColors as Record<string, unknown>)
      : {};

  return {
    shape: normalizeShape(obj.shape),
    size: normalizeSize(obj.size),
    labelFormat: normalizeLabelFormat(obj.labelFormat),
    showCrosshairReticle:
      typeof obj.showCrosshairReticle === "boolean"
        ? obj.showCrosshairReticle
        : DEFAULT_WEB_PUSHPIN_SETTINGS.showCrosshairReticle,
    dimUnselected:
      typeof obj.dimUnselected === "boolean"
        ? obj.dimUnselected
        : DEFAULT_WEB_PUSHPIN_SETTINGS.dimUnselected,
    defaultShowPushpins:
      typeof obj.defaultShowPushpins === "boolean"
        ? obj.defaultShowPushpins
        : DEFAULT_WEB_PUSHPIN_SETTINGS.defaultShowPushpins,
    maxRenderDistanceMeters: normalizeMaxDistance(obj.maxRenderDistanceMeters),
    statusColors: {
      Open: normalizeHexColor(rawColors.Open, WEB_PORTAL_PIN_COLORS.Open),
      InProgress: normalizeHexColor(rawColors.InProgress, WEB_PORTAL_PIN_COLORS.InProgress),
      InReview: normalizeHexColor(rawColors.InReview, WEB_PORTAL_PIN_COLORS.InReview),
      Pending: normalizeHexColor(rawColors.Pending, WEB_PORTAL_PIN_COLORS.Pending),
      Closed: normalizeHexColor(rawColors.Closed, WEB_PORTAL_PIN_COLORS.Closed),
    },
  };
}

export function loadWebPushpinSettings(
  storage?: Pick<Storage, "getItem"> | null,
): WebPushpinSettings {
  const store = storage === undefined && typeof window !== "undefined" ? window.localStorage : storage;
  if (!store) {
    return normalizePushpinSettings(null);
  }
  try {
    const raw = store.getItem(PUSHPIN_SETTINGS_STORAGE_KEY);
    if (!raw) return normalizePushpinSettings(null);
    return normalizePushpinSettings(JSON.parse(raw));
  } catch {
    return normalizePushpinSettings(null);
  }
}

export function saveWebPushpinSettings(
  settings: WebPushpinSettings,
  storage?: Pick<Storage, "setItem"> | null,
): WebPushpinSettings {
  const normalized = normalizePushpinSettings(settings);
  const store = storage === undefined && typeof window !== "undefined" ? window.localStorage : storage;
  if (store) {
    try {
      store.setItem(PUSHPIN_SETTINGS_STORAGE_KEY, JSON.stringify(normalized));
    } catch {
      /* Ignore storage quota or private browsing write failures. */
    }
  }
  if (typeof window !== "undefined" && typeof CustomEvent === "function") {
    try {
      window.dispatchEvent(new CustomEvent(PUSHPIN_SETTINGS_EVENT, { detail: normalized }));
    } catch {
      /* Ignore synthetic environment failures. */
    }
  }
  return normalized;
}

/** Mirrors C# `AppSettings.ParseIssueNumberFromDisplayId` (extracts trailing digits). */
export function parseIssueNumberFromDisplayId(displayId?: string | null): number {
  const text = (displayId ?? "").trim();
  if (!text) return 0;
  let end = text.length - 1;
  while (end >= 0 && !/\d/.test(text[end])) end--;
  if (end < 0) return 0;
  let start = end;
  while (start > 0 && /\d/.test(text[start - 1])) start--;
  const parsed = Number.parseInt(text.slice(start, end + 1), 10);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : 0;
}

/** Formats badge text for `ShortNumber` (`#1`, `#99`, `100`), `PrefixCode` (`IS-01`), or `None`. */
export function formatPushpinLabel(
  displayId: string | undefined | null,
  format: PushpinLabelFormat,
): string {
  if (format === "None") return "";
  const safeNum = Math.max(0, parseIssueNumberFromDisplayId(displayId));
  if (format === "PrefixCode") {
    return safeNum < 100 ? `IS-${String(safeNum).padStart(2, "0")}` : `IS-${safeNum}`;
  }
  const digits = String(safeNum);
  return digits.length <= 2 ? `#${digits}` : digits;
}

export function getPushpinScale(size: PushpinSizePreset): number {
  switch (size) {
    case "M":
      return 1.22;
    case "L":
      return 1.44;
    default:
      return 1.0;
  }
}

export function shouldShowPushpinAtDistance(
  distanceMeters: number,
  maxRenderDistanceMeters: number | null,
  isSelected: boolean,
): boolean {
  if (isSelected) return true;
  if (maxRenderDistanceMeters == null || maxRenderDistanceMeters <= 0) return true;
  return Number.isFinite(distanceMeters) && distanceMeters <= maxRenderDistanceMeters;
}
