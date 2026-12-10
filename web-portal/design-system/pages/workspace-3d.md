# Workspace 3D Page Overrides (`workspace-3d.md`)

> **LOGIC:** Extends and overrides `web-portal/design-system/MASTER.md` for `UnifiedWorkspace.tsx` and `TrackAViewport.tsx`.

---

## Layout & Proportions

- **Viewport-Locked Workspace:** Full-width (`max-w-none`), desktop height `calc(100vh - 52px)` with independent scroll in the Left Issue Sidebar (`320px`) and Right Issue Detail Drawer (`360px`), keeping the center Three.js Canvas responsive (`min-w-0 flex-1`).
- **Top Sticky Navbar (`52px`):** Frosted glass (`bg-white/90 backdrop-blur-md border-b border-slate-200`) containing Brand mark (`30×30px`, white `"B"` in `#0369A1`, `rounded-[24%]`), Project/Level selectors (`h-9`), View Tabs (`Setup`, `3D & Issues`, `Report`, `Sync`), Cloud status indicator, Notification bell, Language toggle (`TH/EN`), and User avatar pill.

## 3D Viewport Toolbar (`TrackAViewport.tsx`)

- **Row 1 (Tools Left + Camera Right):**
  - Tool group: `Load .ifc/.bimfrag`, `Section (Split ▾)`, `Highlight (H)`, `Isolate (Split ▾)`, `Measure (Split ▾: Distance / Spot Elevation / Spot Coordinate)`, `Grids (N)`, plus Camera group on the right: `Focus Issue (F)` (neutral resting!), `Navis Cam` (when `cameraPose` exists), `Zoom All (Home)`.
  - All buttons use `h-8` (`32px`) + `14px` Lucide SVG icons / Revit-style Spot SVG icons + `<RichTooltip />`.
  - Pinned Spot Elevation & Spot Coordinate tags render in `SpotAnnotationsOverlay.tsx` (`m`/`mm` and `N/E/EL`↔`X/Y/Z` Frosted HUD toggles, click-to-copy, GPU `translate3d` live hover preview) and composite onto `Capture After` snapshots via `compositeSpotAnnotationsOnImage`.
- **Row 2 (Model Visibility & Presets):**
  - Left: Only uploaded `.ifc` model visibility pills (`Eye` / `EyeOff` icon + filename). Hardcoded `AR/ST/MEP/HVAC/FP` pills are hidden when real `.ifc` files are loaded.
  - Right: `Iso`, `Top`, `Front`, `Origin`, `Index`.
- **3D Clash Highlight & Section HUD:**
  - Side A Primary Red (`#DC2626`) vs. Side B Secondary Green (`#16A34A`); floating ViewCube / Section / Measure readout pills use `bg-white/85 backdrop-blur-md border border-slate-200 shadow-sm`.
- **Bottom Navigation Hint Chips (`ViewportNavHints.tsx`):**
  - Replaces the legacy plain-text Navisworks hint string in the bottom footer with 7 compact (`h-6`) focusable chips pairing crisp 14×18px custom mouse SVGs (high-contrast `#DC2626`/`#B91C1C` active buttons & wheel over `#FFFFFF` body / `#334155` outline) and `<kbd>` modifiers with `lucide-react` tool icons (`Move`, `Rotate3d`, `Crosshair`, `List`, `ZoomIn`, `Maximize2`, `Footprints`) plus bilingual top-aligned `<RichTooltip />`.
- **Bottom Navigation Hint Chips (`ViewportNavHints.tsx`):**
  - Replaces the legacy plain-text Navisworks hint string in the bottom footer with 7 compact (`h-6`) focusable chips pairing crisp 14×18px custom mouse SVGs (high-contrast `#DC2626`/`#B91C1C` active buttons & wheel over `#FFFFFF` body / `#334155` outline) and `<kbd>` modifiers with `lucide-react` tool icons (`Move`, `Rotate3d`, `Crosshair`, `List`, `ZoomIn`, `Maximize2`, `Footprints`) plus bilingual top-aligned `<RichTooltip />`.

## Left Sidebar Filters (`UnifiedWorkspace.tsx`)

- **3 Separated Groups (`FilterGroup`):**
  1. `View` (`2×2` grid, `h-7`/`min-h-[30px]`): `All`, `My Issues`, `Watching`, `Overdue`.
  2. `Status` (**multi-select** — compact `h-8` 1-row segmented bar + multi-select popover): `All` (clears the selection), `Open` (toggle), `อื่นๆ / More (n)` (opens the popover for `InProgress`, `Pending`, `InReview`, `Closed` — each row is a `menuitemcheckbox` with a `6px` color dot + count, and the popover **stays open** so several statuses can be ticked in a row; footer = `เลือกทั้ง 4` / `ล้างสถานะ`).
     - State is an `IssueStatus[]` (`[]` = every status — there is no `"ALL"` sentinel) normalised to `Open → InProgress → Pending → InReview → Closed` by `src/lib/issue-status-filter.ts`; any combination is allowed (e.g. `Open + Closed`).
     - The `อื่นๆ` segment turns active when ≥1 popover status is selected, showing the selected status dots + total issue count (or the short label when exactly one is selected); the header shows a count badge when `>1` statuses are selected, and `Reset` / `ทั้งหมด` clears the whole selection.
     - Per-status counts describe the floor + quick-view scope and must never collapse to `0` while toggling; `aria-pressed` (segments), `aria-multiselectable` (menu) and `aria-checked` (rows) mirror the state.
  3. `Filter & Sort` (`2×2` grid of `h-7` selects): `Assignee`, `Priority`, `Sort (default: Issue No. ↓ newest number on top)`, `Root Cause` + top-right `Reset` ghost button when any filter is active.
     - **Sort direction toggle:** a `30×34px` icon button (`ArrowDown`/`ArrowUp`, `border-bim-lineStrong`, `hover:bg-bim-surfaceAlt hover:text-bim-brand`, `focus-visible:ring-2`) sits immediately right of the `Sort` select inside the same grid cell.
     - `Issue No.` default = **descending** (`ISSUE-006 → … → ISSUE-002`, digit-aware so `ISSUE-10` sorts above `ISSUE-9`); the arrow flips to ascending on click. Switching the field re-applies that field's natural direction (`Due Date` → asc, `Updated` / `Priority` → desc).
     - Blank `Due Date` / `Updated` cells always sink to the bottom in both directions, and descending never reverses equally-ranked rows (tie-break: issue no. → newest `updatedAt` → id).
     - The button carries a bilingual `EN/TH` `<RichTooltip />` (title + description + 💡 hint) and an `aria-label` such as `ทิศทางการเรียง: มาก → น้อย`.

## Right Issue Detail Drawer — Status Switcher (`เปลี่ยนสถานะ Issue`)

- **Placement & Card (`mt-1.5 rounded-md border border-bim-line bg-bim-surfaceAlt p-1.5`):** Positioned directly below the issue title (`selectedIssue.title`), matching the spacing and micro-header (`9.5px` uppercase `tracking-wider`) of the Participants card + participant role pill (`Assignee` / `Admin / Coord` / `Watcher` / `View Only`).
- **Segmented Status Bar (`h-8` / `32px`, SM tier):** Single-row `role="group"` segmented track (`flex items-center gap-0.5 rounded-md border border-bim-line bg-bim-surface p-0.5`) containing `Open`, `InProgress`, `Pending`, `InReview`, and `Closed`.
- **Flexible Segment Buttons (`flex-auto`):** `h-8`, `11px` (`text-[11px] font-semibold leading-none whitespace-nowrap`), `aria-pressed`, `transition-colors duration-150`, `focus-visible:ring-2 focus-visible:ring-bim-brand/40`, and bilingual `<RichTooltip />`.
  - **Inactive:** Transparent fill with a `6px` (`h-1.5 w-1.5`) status color dot (`ISSUE_STATUS_THEME[st].dotClass`) + `text-bim-ink2` label, highlighting on hover via `ISSUE_STATUS_THEME[st].actionHoverClass`.
  - **Active:** Solid semantic fill (`ISSUE_STATUS_THEME[st].actionActiveClass`) + bold text + `shadow-sm`.

## Right Issue Detail Drawer — `ElementRefsCard` (`ชิ้นงานที่เกี่ยวข้อง`)

- **Compact single row (`h-8` / `32px`, replaces the old ≈`76px` 2-row block):** `Link2` icon + `ชิ้นงาน / Elements` label + total-count pill (`bg-bim-infoSoft text-bim-info`, `tabular-nums`) + `· N โมเดล / models` meta + model chips + two `h-7 w-7` icon buttons.
- **Model chips (`AR 1`, `EE 2`):** discipline badge (`BADGE_STYLE`: AR = `brandSoft/brandDark`, MEP/EE = `infoSoft/info`, ST = `warnSoft/warn`, default = `neutralSoft/ink2`) + element count. Max `3` chips, then a dashed `+N` chip; clicking a chip expands the panel and scopes the filter to that model.
- **Icon actions:** `Copy` (all IDs for Revit → Select by ID, swaps to `Check` on `success` colours for `2s`) and `ChevronDown` (`aria-expanded`, rotates `180°` when open) — `lucide-react` `14px` / `strokeWidth 1.9`, never emoji.
- **Expanded panel (`border-t border-bim-line bg-bim-surface p-2`):** `h-7` filter input (only when `>3` IDs; matches `#ID` or model name, with a `ล้าง / Clear` shortcut), per-model cards (`bg-bim-rowAlt`: badge + truncated filename + `(n)` + per-model copy `h-6 w-6`), and `#ID` chips (`bg-bim-infoSoft text-bim-info font-mono tabular-nums`; hover fills `bim-info`; click = zoom in 3D + copy).
- **Tooltips & a11y:** every chip/button carries a bilingual `<RichTooltip />`, `aria-label` mirrors the action, focus uses `focus-visible:ring-2 ring-bim-brand/40`, all controls are `cursor-pointer transition-colors duration-150`.
- **Mockup reference:** `web-portal/design-system/mockups/element-refs-card-mockup.html` (variants A / B / C — **A** is implemented).

