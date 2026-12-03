# BIM Issue Manager Web Portal — Design System Master (`MASTER.md`)

> **LOGIC:** When building or updating any page/component in `web-portal/`, first check `web-portal/design-system/pages/[page-name].md`.
> If that file exists, its rules **override** this Master file.
> Otherwise, strictly follow the rules below.
> *(Desktop WinForms add-ins under `Presentation/` and `Revit/` remain governed by `Presentation/UiTheme.cs` and `BIMIssueManager-Design.md` §4.4.)*

---

- **Project:** BIM Issue Manager Web Portal (Next.js 15 + React 19 + Tailwind CSS + Three.js / web-ifc)
- **Generated & Curated With:** `ui-ux-pro-max` skill (Option B — Web Modern Engineering SaaS)
- **Style:** Swiss Precision SaaS + Subtle Frosted Glass HUD overlays (on 3D floating controls & tooltips only; crisp `#FFFFFF` cards over `#F8FAFC` canvas everywhere else)

---

## 1. Color Palette (`Option B — Engineering SaaS`)

### Core Surfaces, Ink & Primary CTA (`ui-ux-pro-max`)

| Role | Hex | Proposed Tailwind Token | Usage |
| :--- | :--- | :--- | :--- |
| **Canvas (Background)** | `#F8FAFC` | `bim-canvas` | Main page backdrop (`Slate 50`) |
| **Surface** | `#FFFFFF` | `bim-surface` | Primary cards, panels, modals, inputs |
| **SurfaceAlt** | `#F1F5F9` | `bim-surfaceAlt` | Sub-panels, filter headers, table headers (`Slate 100`) |
| **RowAlt** | `#F8FAFC` | `bim-rowAlt` | Striped table rows & alternating list items |
| **Line / LineStrong** | `#E2E8F0` / `#CBD5E1` | `bim-line` / `bim-lineStrong` | `1px` crisp structural borders (`Slate 200` / `300`) |
| **Text / Ink** | `#020617` / `#0F172A` | `bim-ink` | Primary headings, body text (`Slate 950`/`900`, contrast ≥ 15:1) |
| **Ink2 (Secondary)** | `#334155` | `bim-ink2` | Secondary labels, button resting text (`Slate 700`, contrast ≥ 9:1) |
| **Ink3 (Muted/Caption)** | `#64748B` | `bim-ink3` | Micro-headings, timestamps, disabled metadata (`Slate 500`, ≥ 4.7:1) |
| **Primary Brand / CTA** | `#0369A1` | `bim-brand` | Primary CTA buttons, active focus rings, active tab indicators |
| **BrandHover / Dark** | `#075985` | `bim-brandDark` | Primary hover fill, active badge text on soft fill |
| **BrandSoft** | `#E0F2FE` | `bim-brandSoft` | Active toggle fill, selected issue card, soft link badge |
| **Frosted HUD (3D Only)** | `rgba(255, 255, 255, 0.86)` | `bg-white/85 backdrop-blur-md` | Floating 3D ViewCube/Section HUD, RichTooltip, top sticky bar |

### BIM Issue Status & Clash Semantics (WCAG AA ≥ 4.5:1)

> Always pair color with an explicit text label or dot/icon — **never rely on color alone**.

| Domain Token | Hex (Text / Active) | Soft Fill (`Badge / Pill`) | Usage |
| :--- | :--- | :--- | :--- |
| **`Open`** | `#0E7490` | `#ECFEFF` | Newly created / active open issue |
| **`InProgress`** | `#B45309` | `#FFFBEB` | Modeler actively fixing in Revit / Navisworks |
| **`Pending`** | `#15803D` | `#F0FDF4` | Modeler fixed / awaiting verification |
| **`InReview`** | `#A16207` | `#FEFCE8` | Under Coordinator / Reviewer check |
| **`Closed`** | `#475569` | `#F1F5F9` | Verified closed / archived |
| **`Critical` / `Overdue` / `Danger`** | `#DC2626` | `#FEF2F2` | Critical priority, overdue date bold, destructive actions |
| **3D Clash Highlight Pair** | Side A `#DC2626` / Side B `#16A34A` / Picked `#0369A1` | — | Three.js Side A Red vs. Side B Green clash overlay |

---

## 2. Typography & Thai-Friendly Spacing

- **Primary Font Stack (`next/font/google`):** `"Plus Jakarta Sans"`, `"Noto Sans Thai"`, `"Segoe UI"`, sans-serif
- **Monospace (`tabular-nums`):** `"JetBrains Mono"`, Consolas, monospace — for `ISSUE-001`, Revit Element IDs (`3571902`), XYZ coordinates, and KPI counters.
- **Line Height:** `1.5` default (`leading-normal` / `leading-relaxed`) to prevent Thai upper/lower vowels and tone marks from clipping in compact controls.
- **Scale:**
  - Metric KPI: `24px`–`28px` (`font-bold tracking-tight tabular-nums`)
  - Page / Report Heading: `18px` (`font-bold`)
  - Section / Issue Detail Title: `14px` (`font-bold`)
  - Body / Card Title: `12.5px`–`13px` (`font-normal` / `font-semibold`)
  - Meta / Action Button: `12px` (`font-semibold`)
  - Compact Pill / Table Header: `11px` (`font-bold`)
  - Micro Group Header: `9.5px`–`10px` (`font-bold uppercase tracking-wider text-bim-ink3`)

### Thai-Friendly Web Control Height Standard

| Tier | Height | Tailwind Class | Where Used |
| :--- | :--- | :--- | :--- |
| **XS** | `28px` | `h-7` | Compact selects & 2×2 view switches in Left Sidebar |
| **SM** | `32px` | `h-8` | 3D Viewport toolbar buttons, Split-buttons, Search inputs |
| **MD** | `36px` | `h-9` | Form inputs, 5-Status Switcher, Modal footer actions (`Save` / `Cancel`) |
| **LG** | `40px` | `h-10` | Primary page CTAs, Auth buttons, Topbar actions (Navbar height `52px`) |

---

## 3. UI Component & Interaction Rules

1. **Neutral Action vs. Active Toggle:**
   - One-shot actions (`Focus Issue (F)`, `Zoom All`, `Navis Cam`, `Inspect in 3D`) MUST rest in neutral white (`bg-white border-slate-300 text-slate-700`) and highlight only on hover (`hover:border-sky-700 hover:bg-sky-50 hover:text-sky-800`).
   - Active soft-brand fill (`bg-sky-50 border-sky-700 text-sky-800`) is reserved exclusively for ON toggle states (`Highlight`, `Section`, `Isolate`, `Measure`, `Grids`).
2. **100% Lucide SVG Icons (Zero Emojis as UI Icons):**
   - Replace Unicode emojis (`🎯 📍 📸 ✂ 📏`) on interactive buttons/toolbars with `lucide-react` icons (`14px` in `h-7`/`h-8` controls, `16px` in `h-9`/`h-10` controls, `strokeWidth={1.85}`).
3. **Bilingual Rich Hover Tooltip (`<RichTooltip />`):**
   - Every toolbar button, split-button, and status switcher exposes a 3-part tooltip (`Title` + `Description` + optional `Shortcut Hint` in TH/EN) instead of raw browser `title="..."`, with a **`550ms` hover delay** (`8000ms` auto-hide, immediate dismiss on mouseleave or click).
4. **Sidebar Floating-Label Dropdowns (`<OutlinedSelect />`):**
   - Filter & Sort selects inside the left sidebar use a `34px` Material-style notched floating-border label (`Assignee`, `Priority`, `Sort`, `Root Cause`) with a clean `×` quick-clear button when an active filter is applied.
5. **Next.js App Router & Accessibility Checklist:**
   - Keep `page.tsx` / layout shells as Server Components where feasible; push `'use client'` down to interactive leaf components.
   - All clickable elements carry `cursor-pointer` and `transition-colors duration-150`.
   - Visible keyboard focus rings (`focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-700/40`).
   - Respect `prefers-reduced-motion: reduce`.
   - Wrap data tables in `overflow-x-auto`; announce form/sync errors with `role="alert"` or `aria-live="polite"`; never omit meaningful `alt` text on issue snapshots.
