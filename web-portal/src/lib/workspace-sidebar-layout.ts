/**
 * Pure helpers for the 3D workspace sidebar chrome (`Building3dWorkspace`).
 *
 * The 3D viewport is the most valuable surface of the building workspace, so the
 * issue list (left) and the issue detail panel (right) both collapse into slim
 * `36px` rails. The left open/closed flag and the right panel's "locked open"
 * preference persist per browser through `localStorage`, while the right panel's
 * *open* flag stays session state (it auto-opens whenever an issue is selected).
 *
 * Tailwind note: `resolveWorkspaceGridColumns()` returns COMPLETE static class
 * strings (e.g. `lg:grid-cols-[320px_minmax(0,1fr)_410px]`). Never interpolate the
 * column sizes at runtime — the Tailwind JIT scanner only sees literal text, so a
 * template string would silently drop the rule from the generated CSS.
 */

export interface WorkspaceSidebarPrefs {
  leftOpen: boolean;
  rightLocked: boolean;
}

export const DEFAULT_WORKSPACE_SIDEBAR_PREFS: WorkspaceSidebarPrefs = {
  leftOpen: true,
  rightLocked: false,
};

export const WORKSPACE_SIDEBAR_STORAGE_KEY = "bim_3d_sidebar_prefs_v1";
export const WORKSPACE_FILTERS_STORAGE_KEY = "bim_3d_sidebar_filters_open_v1";
export const DEFAULT_WORKSPACE_FILTERS_OPEN = false;

export const MOBILE_WORKSPACE_TABS = ["list", "3d", "detail"] as const;
export type MobileWorkspaceTab = (typeof MOBILE_WORKSPACE_TABS)[number];
export const DEFAULT_MOBILE_WORKSPACE_TAB: MobileWorkspaceTab = "3d";

/** Keep all three desktop tracks and let Clash Review override the mobile tab. */
export function resolveWorkspacePanelDisplay(
  panel: MobileWorkspaceTab,
  activeTab: MobileWorkspaceTab,
  reviewing: boolean,
  hasClashTest: boolean,
): string {
  if (reviewing) return panel === "3d" && hasClashTest ? "flex" : "hidden";
  return panel === activeTab ? "flex" : "hidden lg:flex";
}

/** A locked right panel always stays docked open, whatever the open flag says. */
export function resolveEffectiveRightSidebarOpen(rightOpen: boolean, rightLocked: boolean): boolean {
  return Boolean(rightOpen || rightLocked);
}

/**
 * Desktop (`lg:`) grid template for the 3D workspace.
 *
 * - Clash Detective (`reviewing`) keeps its own 2-column split, or a single column
 *   when no clash test is loaded yet — both sidebars disappear in that mode.
 * - Otherwise the three tracks are `left | viewport (flex) | right`, where each
 *   sidebar is either its full width (`320px` / `410px`) or its `36px` rail.
 */
export function resolveWorkspaceGridColumns(params: {
  reviewing: boolean;
  hasClashTest: boolean;
  leftOpen: boolean;
  rightOpen: boolean;
}): string {
  if (params.reviewing) {
    return params.hasClashTest
      ? "lg:grid-cols-[minmax(0,52fr)_minmax(0,48fr)]"
      : "lg:grid-cols-1";
  }
  if (params.leftOpen && params.rightOpen) return "lg:grid-cols-[320px_minmax(0,1fr)_410px]";
  if (params.leftOpen) return "lg:grid-cols-[320px_minmax(0,1fr)_36px]";
  if (params.rightOpen) return "lg:grid-cols-[36px_minmax(0,1fr)_410px]";
  return "lg:grid-cols-[36px_minmax(0,1fr)_36px]";
}

/** SSR-safe read of the persisted sidebar prefs (defaults on any failure). */
export function loadWorkspaceSidebarPrefs(): WorkspaceSidebarPrefs {
  if (typeof window === "undefined") return DEFAULT_WORKSPACE_SIDEBAR_PREFS;
  try {
    const raw = window.localStorage.getItem(WORKSPACE_SIDEBAR_STORAGE_KEY);
    if (!raw) return DEFAULT_WORKSPACE_SIDEBAR_PREFS;
    const parsed = JSON.parse(raw) as Partial<WorkspaceSidebarPrefs> | null;
    if (!parsed || typeof parsed !== "object") return DEFAULT_WORKSPACE_SIDEBAR_PREFS;
    return {
      leftOpen:
        typeof parsed.leftOpen === "boolean"
          ? parsed.leftOpen
          : DEFAULT_WORKSPACE_SIDEBAR_PREFS.leftOpen,
      rightLocked:
        typeof parsed.rightLocked === "boolean"
          ? parsed.rightLocked
          : DEFAULT_WORKSPACE_SIDEBAR_PREFS.rightLocked,
    };
  } catch {
    return DEFAULT_WORKSPACE_SIDEBAR_PREFS;
  }
}

/** SSR-safe write of the persisted sidebar prefs (never throws). */
export function saveWorkspaceSidebarPrefs(prefs: WorkspaceSidebarPrefs): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(
      WORKSPACE_SIDEBAR_STORAGE_KEY,
      JSON.stringify({ leftOpen: Boolean(prefs.leftOpen), rightLocked: Boolean(prefs.rightLocked) })
    );
  } catch {
    // Private-mode / quota failures must never break the 3D workspace.
  }
}

/** SSR-safe read of the persisted filter-panel collapse state (defaults collapsed). */
export function loadWorkspaceFiltersOpen(): boolean {
  if (typeof window === "undefined") return DEFAULT_WORKSPACE_FILTERS_OPEN;
  try {
    const raw = window.localStorage.getItem(WORKSPACE_FILTERS_STORAGE_KEY);
    if (raw === "1" || raw === "true") return true;
    if (raw === "0" || raw === "false") return false;
    return DEFAULT_WORKSPACE_FILTERS_OPEN;
  } catch {
    return DEFAULT_WORKSPACE_FILTERS_OPEN;
  }
}

/** SSR-safe write of the persisted filter-panel collapse state (never throws). */
export function saveWorkspaceFiltersOpen(open: boolean): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(WORKSPACE_FILTERS_STORAGE_KEY, open ? "1" : "0");
  } catch {
    // Private-mode / quota failures must never break the 3D workspace.
  }
}
