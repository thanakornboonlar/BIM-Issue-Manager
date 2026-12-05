import { clashStatuses, type ClashExchange, type ClashResult, type ClashTest } from "./clash-xml-parser";

/**
 * Pure sort / filter / KPI helpers for `ClashMasterTable`.
 *
 * Kept outside the component so the header sorting behaviour is a single source of
 * truth and can be regression-tested without React.
 */

export type ClashMasterCountSortKey = `count:${number}`;
export type ClashMasterSortKey = "name" | "status" | "priority" | "total" | "issues" | ClashMasterCountSortKey;
export type ClashMasterSortDir = "asc" | "desc";
export interface ClashMasterSortState {
  key: ClashMasterSortKey;
  dir: ClashMasterSortDir;
}

export interface ClashTestStatusCounts {
  total: number;
  byStatus: number[];
}

/** Display status bucket of a clash test: 0 = clashes found, 1 = run/done, 2 = not run. */
export const CLASH_TEST_STATUS_FOUND = 0;
export const CLASH_TEST_STATUS_DONE = 1;
export const CLASH_TEST_STATUS_NOT_RUN = 2;

export interface ClashTestRow {
  test: ClashTest;
  items: ClashResult[];
  links: number;
  counts: ClashTestStatusCounts;
  statusRank: number;
}

/** Same numbers the matrix renders: `summary` wins, otherwise the imported rows are counted. */
export function clashTestStatusCounts(t: ClashTest, items: ClashResult[]): ClashTestStatusCounts {
  if (t.summary) {
    return {
      total: t.summary.total,
      byStatus: [t.summary.new, t.summary.active, t.summary.reviewed, t.summary.approved, t.summary.resolved],
    };
  }
  return {
    total: items.length,
    byStatus: clashStatuses.map((s) => items.filter((r) => r.status === s).length),
  };
}

export function clashTestStatusRank(
  t: ClashTest,
  total: number,
  mode?: ClashExchange["mode"],
): number {
  if (total > 0) return CLASH_TEST_STATUS_FOUND;
  if (t.lastRun || mode === "clash_report") return CLASH_TEST_STATUS_DONE;
  return CLASH_TEST_STATUS_NOT_RUN;
}

/** Groups `reportItems` per clash test and pre-computes every sortable metric once. */
export function buildClashTestRows(
  tests: ClashTest[],
  rows: ClashResult[],
  linkedIssueCounts: ReadonlyMap<string, number>,
  mode?: ClashExchange["mode"],
): ClashTestRow[] {
  return tests.map((test) => {
    const items = rows.filter((r) => r.testGuid === test.guid);
    const counts = clashTestStatusCounts(test, items);
    return {
      test,
      items,
      links: linkedIssueCounts.get(test.guid) ?? 0,
      counts,
      statusRank: clashTestStatusRank(test, counts.total, mode),
    };
  });
}

export function clashMasterCountSortKey(index: number): ClashMasterCountSortKey {
  return `count:${index}`;
}

export function isClashMasterCountSortKey(key: ClashMasterSortKey): key is ClashMasterCountSortKey {
  return key.startsWith("count:");
}

export function clashMasterCountSortIndex(key: ClashMasterSortKey): number {
  if (!isClashMasterCountSortKey(key)) return -1;
  const index = Number(key.slice("count:".length));
  return Number.isInteger(index) && index >= 0 ? index : -1;
}

/** Natural ordering so `CT2` sorts before `CT10` (matches the desktop issue list). */
export function compareClashTestNames(a: string, b: string): number {
  return a.localeCompare(b, undefined, { numeric: true, sensitivity: "base" });
}

export function normalizeClashPriorityRank(rank: number | null | undefined): number {
  return rank === 1 || rank === 2 || rank === 3 ? rank : Number.NaN;
}

export function formatClashPriority(rank: number | null | undefined): string {
  switch (rank) {
    case 1: return "1 - High";
    case 2: return "2 - Medium";
    case 3: return "3 - Low";
    default: return "—";
  }
}

export function clashPriorityBadgeClass(rank: number | null | undefined): string {
  switch (rank) {
    case 1: return "bg-bim-dangerSoft text-bim-dangerDark";
    case 2: return "bg-bim-warnSoft text-bim-warn";
    case 3: return "bg-bim-surfaceAlt text-bim-ink2";
    default: return "bg-bim-surface text-bim-ink3";
  }
}

function compareByKey(a: ClashTestRow, b: ClashTestRow, key: Exclude<ClashMasterSortKey, "priority">): number {
  const countIndex = clashMasterCountSortIndex(key);
  if (countIndex >= 0) return (a.counts.byStatus[countIndex] ?? 0) - (b.counts.byStatus[countIndex] ?? 0);
  switch (key) {
    case "name":
      return compareClashTestNames(a.test.name, b.test.name);
    case "status":
      return a.statusRank - b.statusRank;
    case "total":
      return a.counts.total - b.counts.total;
    case "issues":
      return a.links - b.links;
    default:
      return 0;
  }
}

/** Primary comparison follows the requested direction; ties always fall back to name. */
export function compareClashTestRows(
  a: ClashTestRow,
  b: ClashTestRow,
  sort: ClashMasterSortState | null,
): number {
  if (!sort) return compareClashTestNames(a.test.name, b.test.name);
  let primary: number;
  if (sort.key === "priority") {
    const aRank = normalizeClashPriorityRank(a.test.priorityRank);
    const bRank = normalizeClashPriorityRank(b.test.priorityRank);
    const aEmpty = Number.isNaN(aRank);
    const bEmpty = Number.isNaN(bRank);
    if (aEmpty !== bEmpty) return aEmpty ? 1 : -1;
    primary = aEmpty ? 0 : aRank - bRank;
  } else {
    primary = compareByKey(a, b, sort.key);
  }
  if (primary !== 0) return sort.dir === "desc" ? -primary : primary;
  return compareClashTestNames(a.test.name, b.test.name);
}

/** `null` keeps the export order untouched; otherwise returns a new sorted array. */
export function sortClashTestRows(
  rows: ClashTestRow[],
  sort: ClashMasterSortState | null,
): ClashTestRow[] {
  if (!sort) return rows;
  return [...rows].sort((a, b) => compareClashTestRows(a, b, sort));
}

/** Header click cycle: off → ascending → descending → off. */
export function nextClashMasterSort(
  current: ClashMasterSortState | null,
  key: ClashMasterSortKey,
): ClashMasterSortState | null {
  if (!current || current.key !== key) return { key, dir: "asc" };
  return current.dir === "asc" ? { key, dir: "desc" } : null;
}

/** Filter pills index: 0 = all, 1 = New/Active, 2 = priority 1, 3 = linked issues. */
export function filterClashTestRows(
  rows: ClashTestRow[],
  search: string,
  filterIndex: number,
): ClashTestRow[] {
  const needle = search.toLowerCase();
  return rows.filter((row) => {
    const t = row.test;
    if (needle && !t.name.toLowerCase().includes(needle)) return false;
    if (
      filterIndex === 1 &&
      row.counts.byStatus[0] + row.counts.byStatus[1] === 0 &&
      !row.items.some((r) => r.status === "Active" || r.status === "New")
    ) {
      return false;
    }
    if (filterIndex === 2 && t.priorityRank !== 1) return false;
    if (filterIndex === 3 && !row.links) return false;
    return true;
  });
}

export function clashMasterKpiTotals(rows: ClashTestRow[]): ClashTestStatusCounts {
  const byStatus = clashStatuses.map(() => 0);
  let total = 0;
  for (const row of rows) {
    total += row.counts.total;
    row.counts.byStatus.forEach((value, index) => {
      byStatus[index] += value;
    });
  }
  return { total, byStatus };
}
