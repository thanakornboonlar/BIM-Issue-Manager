import type { BimIssueModel, IssuePriority } from "./types";
import type { IssueSortMode } from "./issue-permissions";

/**
 * Pure sort helpers for the interactive issue list (`Building3dWorkspace` left sidebar).
 *
 * Kept outside the components so the "เรียงตาม (Sort)" field + its asc/desc toggle share a
 * single source of truth and can be regression-tested without React.
 *
 * Direction model (canonical ascending on the *underlying value*):
 * - `issueNo`  → smallest number first (`ISSUE-002` < `ISSUE-010` < `ISSUE-030`)
 * - `updated`  → oldest timestamp first
 * - `due`      → earliest due date first
 * - `priority` → `Low → Critical`
 * `dir: "desc"` flips only the primary key. Tie-breakers (natural issue no. → newest
 * `updatedAtUtc` → id) never flip, so descending cannot reverse equally-ranked rows.
 *
 * Blank `dueDate` / `updatedAtUtc` cells always sink to the bottom in both directions
 * (same rule as `isEmptyClashCell` in `clash-result-sort.ts`).
 *
 * NOTE: `sortIssues()` in `issue-permissions.ts` stays frozen on its historical
 * report/print ordering (ascending issue no.). Do not replace one with the other.
 */

export type IssueSortDir = "asc" | "desc";
export interface IssueSortState {
  mode: IssueSortMode;
  dir: IssueSortDir;
}

export const ISSUE_SORT_MODES: readonly IssueSortMode[] = ["issueNo", "updated", "due", "priority"];

/** Highest issue number on top (`006 → 005 → … → 002`) — the sidebar default. */
export const DEFAULT_ISSUE_SORT: IssueSortState = { mode: "issueNo", dir: "desc" };

const PRIORITY_ORDER: readonly IssuePriority[] = ["Low", "Normal", "High", "Critical"];

/** Digit-aware, case-insensitive compare so `ISSUE-2` sorts before `ISSUE-10`. */
export function compareIssueNoText(a: string, b: string): number {
  return (a || "").localeCompare(b || "", undefined, { numeric: true, sensitivity: "base" });
}

/** `Low` = 1 … `Critical` = 4 (`0` for unknown/empty priorities). */
export function issuePriorityRank(priority: string): number {
  const index = PRIORITY_ORDER.indexOf((priority || "").trim() as IssuePriority);
  return index < 0 ? 0 : index + 1;
}

/** `YYYY-MM-DD` of the due date, or `""` when missing/unparseable. */
export function issueDueDateValue(issue: Pick<BimIssueModel, "dueDate">): string {
  const due = (issue.dueDate ?? "").trim().slice(0, 10);
  return /^\d{4}-\d{2}-\d{2}$/.test(due) ? due : "";
}

/** Direction applied when the user picks a mode — keeps "Due ใกล้สุด / Priority สูง" honest. */
export function defaultIssueSortDir(mode: IssueSortMode): IssueSortDir {
  return mode === "due" ? "asc" : "desc";
}

export function toggleIssueSortDir(dir: IssueSortDir): IssueSortDir {
  return dir === "asc" ? "desc" : "asc";
}

/** Switching the mode re-applies that mode's natural direction (same mode keeps the toggle). */
export function changeIssueSortMode(current: IssueSortState, mode: IssueSortMode): IssueSortState {
  if (current.mode === mode) return current;
  return { mode, dir: defaultIssueSortDir(mode) };
}

export function toggleIssueSort(state: IssueSortState): IssueSortState {
  return { mode: state.mode, dir: toggleIssueSortDir(state.dir) };
}

export function issueSortModeLabel(mode: IssueSortMode, isTH: boolean): string {
  switch (mode) {
    case "updated":
      return isTH ? "อัปเดตล่าสุด" : "Updated";
    case "due":
      return isTH ? "กำหนดส่ง" : "Due Date";
    case "priority":
      return isTH ? "ความสำคัญ" : "Priority";
    default:
      return "Issue No.";
  }
}

export function issueSortDirLabel(dir: IssueSortDir, isTH: boolean): string {
  if (dir === "asc") return isTH ? "น้อย → มาก" : "Low → High";
  return isTH ? "มาก → น้อย" : "High → Low";
}


interface SortCell {
  /** Which side is blank (always sorted last, regardless of direction). */
  empty: "none" | "a" | "b";
  value: number;
}

const SAME: SortCell = { empty: "none", value: 0 };

function compareTextCells(a: string, b: string, compare: (x: string, y: string) => number): SortCell {
  const av = (a || "").trim();
  const bv = (b || "").trim();
  if (!av && !bv) return SAME;
  if (!av) return { empty: "a", value: 0 };
  if (!bv) return { empty: "b", value: 0 };
  return { empty: "none", value: compare(av, bv) };
}

function compareCell(a: BimIssueModel, b: BimIssueModel, mode: IssueSortMode): SortCell {
  switch (mode) {
    case "updated":
      return compareTextCells(a.updatedAtUtc ?? "", b.updatedAtUtc ?? "", (x, y) => x.localeCompare(y));
    case "due":
      return compareTextCells(issueDueDateValue(a), issueDueDateValue(b), (x, y) => x.localeCompare(y));
    case "priority":
      return { empty: "none", value: issuePriorityRank(a.priority) - issuePriorityRank(b.priority) };
    default:
      return compareTextCells(a.displayId ?? "", b.displayId ?? "", compareIssueNoText);
  }
}

function issueSortTieBreak(a: BimIssueModel, b: BimIssueModel): number {
  return (
    compareIssueNoText(a.displayId ?? "", b.displayId ?? "") ||
    (b.updatedAtUtc ?? "").localeCompare(a.updatedAtUtc ?? "") ||
    (a.id ?? "").localeCompare(b.id ?? "")
  );
}

/** Primary key follows `state.dir`; blank cells stay last and ties never flip. */
export function compareIssues(a: BimIssueModel, b: BimIssueModel, state: IssueSortState): number {
  const cell = compareCell(a, b, state.mode);
  if (cell.empty !== "none") return cell.empty === "a" ? 1 : -1;
  if (cell.value !== 0) return state.dir === "desc" ? -cell.value : cell.value;
  return issueSortTieBreak(a, b);
}

/** Returns a new sorted array — the caller's input list is never mutated. */
export function sortIssuesDirectional(
  issues: readonly BimIssueModel[],
  state: IssueSortState
): BimIssueModel[] {
  return [...issues].sort((a, b) => compareIssues(a, b, state));
}
