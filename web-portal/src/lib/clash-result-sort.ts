import { clashStatuses, type ClashResult } from "./clash-xml-parser";
import { compareClashTestNames, normalizeClashPriorityRank } from "./clash-master-sort";

/**
 * Pure sort helpers for the clash drill-down result table
 * (`ClashDrillDownSplitView` — the rows *inside* one clash test).
 *
 * Kept outside the component so header sorting is a single source of truth and can be
 * regression-tested without React. Mirrors `clash-master-sort.ts`:
 * - numeric-aware natural text ordering (`Hard clash 2` before `Hard clash 10`)
 * - stable ties (name, then id) so descending never scrambles equal cells
 * - empty cells (`""`, `—`, `-`) always sink to the bottom in both directions
 */

export type ClashResultSortKey =
  | "name"
  | "status"
  | "priority"
  | "level"
  | "grid"
  | "found"
  | "assignee"
  | "issue"
  | "distance";
export type ClashResultSortDir = "asc" | "desc";
export interface ClashResultSortState {
  key: ClashResultSortKey;
  dir: ClashResultSortDir;
}

export interface ClashResultSortContext {
  /** Linked BIM issue display id for a result; return `""` when the clash is not linked. */
  issueId?: (row: ClashResult) => string;
  /** Anchor point (metres) for the `distance` key — normally the selected clash pin. */
  origin?: { x: number; y: number; z: number };
  /** Test priority inherited only by results with no priority of their own. */
  defaultPriorityRank?: number;
  priorityRank?: (row: ClashResult) => number | undefined;
}

/** Cells the table renders as empty placeholders must sort as "no value". */
export function isEmptyClashCell(value: string | undefined | null): boolean {
  const text = (value ?? "").trim();
  return !text || text === "—" || text === "–" || text === "-";
}

/** Workflow order of the matrix: New → Active → Reviewed → Approved → Resolved. */
export function clashResultStatusRank(status: ClashResult["status"]): number {
  const index = clashStatuses.indexOf(status);
  return index < 0 ? clashStatuses.length : index;
}

/** `NaN` when the row has no coordinate (sorts last). */
export function clashResultDistance(
  row: ClashResult,
  origin?: { x: number; y: number; z: number },
): number {
  const point = row.pointMeters;
  if (!point || !origin) return Number.NaN;
  return Math.hypot(point.x - origin.x, point.y - origin.y, point.z - origin.z);
}

/** Epoch milliseconds of the "Found" column; `NaN` when blank or unparseable. */
export function clashResultFoundAtValue(value: string): number {
  const text = (value ?? "").trim();
  if (!text) return Number.NaN;
  const iso = text.includes("T") ? text : text.replace(" ", "T");
  const parsed = Date.parse(iso);
  return Number.isNaN(parsed) ? Date.parse(text) : parsed;
}

interface CellCompare {
  /** Which side is blank (always sorted last, regardless of direction). */
  empty: "none" | "a" | "b";
  value: number;
}

const SAME: CellCompare = { empty: "none", value: 0 };

function compareTextCells(a: string, b: string): CellCompare {
  const aEmpty = isEmptyClashCell(a),
    bEmpty = isEmptyClashCell(b);
  if (aEmpty && bEmpty) return SAME;
  if (aEmpty || bEmpty) return { empty: aEmpty ? "a" : "b", value: 0 };
  return { empty: "none", value: compareClashTestNames(a, b) };
}

function compareNumberCells(a: number, b: number): CellCompare {
  const aEmpty = Number.isNaN(a),
    bEmpty = Number.isNaN(b);
  if (aEmpty && bEmpty) return SAME;
  if (aEmpty || bEmpty) return { empty: aEmpty ? "a" : "b", value: 0 };
  return { empty: "none", value: a - b };
}

function textCell(row: ClashResult, key: ClashResultSortKey): string {
  if (key === "level") return row.level ?? "";
  if (key === "grid") return row.gridLocation ?? "";
  if (key === "assignee") return row.assignedTo ?? "";
  return "";
}

function compareCell(
  a: ClashResult,
  b: ClashResult,
  key: ClashResultSortKey,
  ctx: ClashResultSortContext,
): CellCompare {
  switch (key) {
    case "name":
      return { empty: "none", value: compareClashTestNames(a.name, b.name) };
    case "status":
      return { empty: "none", value: clashResultStatusRank(a.status) - clashResultStatusRank(b.status) };
    case "priority":
      return compareNumberCells(
        normalizeClashPriorityRank(ctx.priorityRank?.(a) ?? a.priorityRank ?? ctx.defaultPriorityRank),
        normalizeClashPriorityRank(ctx.priorityRank?.(b) ?? b.priorityRank ?? ctx.defaultPriorityRank),
      );
    case "level":
    case "grid":
    case "assignee":
      return compareTextCells(textCell(a, key), textCell(b, key));
    case "found":
      return compareNumberCells(clashResultFoundAtValue(a.foundAt), clashResultFoundAtValue(b.foundAt));
    case "issue":
      return compareTextCells(ctx.issueId?.(a) ?? "", ctx.issueId?.(b) ?? "");
    case "distance":
      return compareNumberCells(clashResultDistance(a, ctx.origin), clashResultDistance(b, ctx.origin));
    default:
      return { empty: "none", value: compareClashTestNames(a.name, b.name) };
  }
}

function clashResultTieBreak(a: ClashResult, b: ClashResult): number {
  return compareClashTestNames(a.name, b.name) || compareClashTestNames(a.id, b.id);
}

/**
 * Primary comparison follows the requested direction; blank cells stay at the bottom and
 * ties always fall back to the natural name/id order.
 */
export function compareClashResults(
  a: ClashResult,
  b: ClashResult,
  sort: ClashResultSortState | null,
  ctx: ClashResultSortContext = {},
): number {
  if (!sort) return clashResultTieBreak(a, b);
  const cell = compareCell(a, b, sort.key, ctx);
  if (cell.empty !== "none") return cell.empty === "a" ? 1 : -1;
  if (cell.value !== 0) return sort.dir === "desc" ? -cell.value : cell.value;
  return clashResultTieBreak(a, b);
}

/** `null` keeps the imported report order untouched; otherwise returns a new sorted array. */
export function sortClashResults(
  rows: ClashResult[],
  sort: ClashResultSortState | null,
  ctx: ClashResultSortContext = {},
): ClashResult[] {
  if (!sort) return rows;
  return [...rows].sort((a, b) => compareClashResults(a, b, sort, ctx));
}

/** Header click cycle: off → ascending → descending → off. */
export function nextClashResultSort(
  current: ClashResultSortState | null,
  key: ClashResultSortKey,
): ClashResultSortState | null {
  if (!current || current.key !== key) return { key, dir: "asc" };
  return current.dir === "asc" ? { key, dir: "desc" } : null;
}
