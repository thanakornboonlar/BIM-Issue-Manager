import type { IssueStatus } from "./types";

/**
 * Pure multi-select helpers for the workspace status filter
 * (`CompactStatusFilter` inside `Building3dWorkspace` left sidebar).
 *
 * Kept outside the components so the popover, the segmented bar and the
 * `BuildingWorkspaceProvider` filtering all share one canonical order and one
 * toggle rule, and can be regression-tested without React.
 *
 * Rules:
 * - Empty selection (`[]`) means "every status" — there is no `"ALL"` sentinel anymore.
 * - Selection is normalised to the canonical workflow order
 *   (`Open → InProgress → Pending → InReview → Closed`) and de-duplicated, so the
 *   segmented bar / chips never reorder while the user toggles.
 * - Unknown / legacy status strings are dropped instead of leaking into state.
 */

export const ISSUE_STATUS_ORDER: readonly IssueStatus[] = [
  "Open",
  "InProgress",
  "Pending",
  "InReview",
  "Closed",
];

/** Canonical order, no duplicates, unknown values dropped. Empty list = all statuses. */
export function normalizeStatusFilters(
  list: readonly IssueStatus[] | null | undefined,
): IssueStatus[] {
  if (!list || list.length === 0) return [];
  const wanted = new Set<string>(list);
  return ISSUE_STATUS_ORDER.filter((status) => wanted.has(status));
}

/** Shallow content comparison (order-insensitive) — used to skip redundant state writes. */
export function statusFiltersEqual(
  a: readonly IssueStatus[] | null | undefined,
  b: readonly IssueStatus[] | null | undefined,
): boolean {
  const left = normalizeStatusFilters(a);
  const right = normalizeStatusFilters(b);
  return left.length === right.length && left.every((status, i) => status === right[i]);
}

/** Add when missing, remove when already selected (removing the last one falls back to "all"). */
export function toggleStatusFilter(
  current: readonly IssueStatus[] | null | undefined,
  status: IssueStatus,
): IssueStatus[] {
  const base = normalizeStatusFilters(current);
  if (!ISSUE_STATUS_ORDER.includes(status)) return base;
  return base.includes(status)
    ? base.filter((item) => item !== status)
    : normalizeStatusFilters([...base, status]);
}

/** `true` when the issue passes the status filter (empty filter = pass through). */
export function matchesStatusFilter(
  filters: readonly IssueStatus[] | null | undefined,
  status: IssueStatus | string,
): boolean {
  const list = normalizeStatusFilters(filters);
  if (list.length === 0) return true;
  return list.includes(status as IssueStatus);
}

/** Number of selected statuses (`0` = no status filter). */
export function statusFilterSelectedCount(
  filters: readonly IssueStatus[] | null | undefined,
): number {
  return normalizeStatusFilters(filters).length;
}

/** Bilingual summary for `aria-label` / tooltips, e.g. `Open · InReview`. */
export function statusFilterSummary(
  filters: readonly IssueStatus[] | null | undefined,
  lang: "th" | "en",
): string {
  const list = normalizeStatusFilters(filters);
  if (list.length === 0) return lang === "th" ? "ทุกสถานะ" : "All statuses";
  return list.join(" · ");
}
