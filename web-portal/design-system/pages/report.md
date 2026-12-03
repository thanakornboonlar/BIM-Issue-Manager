# Report Page Overrides (`report.md`)

> **LOGIC:** Extends and overrides `web-portal/design-system/MASTER.md` for `ClearanceReportPanel.tsx`.

---

## Layout & Print-Safe Rules

- **Container:** `max-w-6xl mx-auto` crisp white sheet (`bg-white border border-slate-300 shadow-sm`) on `#F8FAFC` canvas; expands full-width in `@media print` (`print:max-w-none print:border-0 print:shadow-none`).
- **Action Bar (`print:hidden`):** Right-aligned `Export CSV` (`h-9` secondary) + `Print / PDF` (`h-9` primary `#0369A1` CTA) with Lucide `Download` and `Printer` icons.
- **KPI Strip (4 Cards max):** `Total Issues`, `Open / Active`, `In Review`, `Closed` — `tabular-nums` metric font (`24px` bold) with subtle `1px` borders (no excessive shadows).

## BIM Issues Summary Table

- **Header:** Deep Navy `#0F172A` (`text-white text-[11px] font-bold`), `overflow-x-auto` wrapper.
- **Snapshot Column (`รูปภาพ / Snapshot`):**
  - Displays Before & After thumbnail pair (`76×52px` each) with crisp corner tags (`BEFORE` `#0F172A`, `AFTER` `#15803D`), or single `112×68px` thumbnail with `+N` badge, or dashed `"No image"` placeholder.
  - Clicking any thumbnail opens the full-screen Lightbox (`print:hidden`, `Esc` / arrow key navigation).
- **Row Styling:** Zebra striping (`#FFFFFF` / `#F8FAFC`), `break-inside-avoid` for clean PDF page splits, Navisworks-aligned `<StatusBadge />` pill, and `"Inspect in 3D"` neutral action button (`print:hidden`).
