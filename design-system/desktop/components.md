# Desktop WinForms Components (`design-system/desktop/components.md`)

> Canonical component patterns shared across **Navisworks (`Presentation/`)** and **Revit (`Revit/Presentation/`)**, implemented in [Presentation/UiTheme.cs](../../Presentation/UiTheme.cs) and companion shared controls.

---

## 1. Button Hierarchy

| Variant | `UiTheme` Helper | Height | Colors | Usage |
| :--- | :--- | :--- | :--- | :--- |
| **Primary CTA** | `StylePrimaryButton(btn)` | `26px` (pane) / `30px` (dialog) | `#0F6CBD` fill, White bold, `#0B5AA0` hover | Main creation/commit action (`+ New`, `Zoom 3D`, `Save`, `Create`) |
| **Neutral Action** | `StyleActionButton(btn)` | `26px` (pane) / `28px` (batch) / `30px` (dialog) | `#FFFFFF` fill, `1px #E2E8F0` border, `#F7F9FC` hover | One-shot actions (`Sync Now`, `Settings`, `Edit`, `Copy IDs`, `Cancel`) |
| **Filter / State Toggle** | `StyleFilterButton(btn, active)` | `26px` | Idle: `#FFFFFF` + `#CBD5E1`; Active: `#E8F1FB` + `#0F6CBD` border + Bold | Persistent ON/OFF toggles (`Pushpins`, `All`/`Mine`/`Watching`, `Highlight`) |
| **Danger Action** | `StyleDangerButton(btn)` | `26px` / `28px` | `#FFFFFF` fill, `#B42318` ink, `#FDECEA` hover | `Delete issue` / destructive clear actions |
| **Uniform Dialog Footer** | `AlignButtonRow(b1, b2, ...)` | `30px` | Mixed Action + Primary (`Cancel` left of `Save`) | Bottom-right modal action rows (`MinimumSize = (0, 30)`) |

---

## 2. Unified Split-Button (`Primary | ▾`)

Used identically across Navisworks (`+ New issue | ▾`, `Set pin | ▾`) and Revit (`Section Box | ▾`, and target standard for Revit `+ New | ▾`):

- **Geometry:** `FlowLayoutPanel` (`AutoSize = true`, `WrapContents = false`, `Padding = Empty`) containing:
  1. **Primary Button**: `Height = 26px`, `Margin = 0`, `UseMnemonic = false`, styled via `StylePrimaryButton` or `StyleActionButton`. Executes the immediate default action.
  2. **Chevron Button (`"▾"`)**: `AutoSize = false`, `Size = (22, 26)`, `Margin = new Padding(1, 0, 0, 0)`, `Padding = Empty`, `UseMnemonic = false`, styled with the exact matching button variant (`StylePrimaryButton` for `+ New`, `StyleActionButton` for `Section Box`). Opens attached `ContextMenuStrip` on click (`menu.Show(primaryBtn, new Point(0, primaryBtn.Height))`).
- **Tooltips & Localization:** Both primary button and chevron button receive distinct `"Tip.*"` Rich Tooltips, and every item inside the attached `ContextMenuStrip` sets `ToolTipText` with `UiTheme.AttachMenuRichToolTips(menu)`.
- **Menu Escaping Rule:** Any `ToolStripMenuItem.Text` containing `&` (e.g. `"Pick 3D pin & create"`) MUST escape as `.Replace("&", "&&")`.

---

## 3. `PillLabel` (`Presentation/UiTheme.cs`)

Rounded capsule badge (`CornerRadius = Height / 2`) for Status, Priority, Draft, Coordinate Mode, and Sync State:

- **Default Size:** `Height = 20px` (headers/detail strips) or `22px` (`PillLabel` default).
- **Dynamic Measurement:** Calling `pill.SetPill(text, foreColor, backColor)` records `NaturalWidth = MeasureText + 22` and sets `Width = NaturalWidth`.
- **Responsive Clamping:** Layout managers (`DockHeaderLayoutMath`) may temporarily reduce `pill.Width` below `pill.NaturalWidth` on narrow docks without mutating `NaturalWidth`. `UiTheme.DrawPill` deflates text bounds by `5px` horizontally with `TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix` so ellipsis never collides with rounded caps.

---

## 4. `ActivityBellButton` & `ActivityNotificationPopover`

- **Bell Button ([UiTheme.cs](../../Presentation/UiTheme.cs)):** Custom double-buffered `Control`, `Height = 30px`, dynamic width (`30px` for `0` unread, `34px` for `1–9`, `36px` for `10–99`, `40px` for `99+`). Always center vertically (`Y = 2`) inside `34px` header rows so the floating red `#B42318` halo badge (`15px` tall) is never clipped.
- **States:** Idle `#EEF1F5` circle + `#475569` bell → Unread `#E8F1FB` circle + `#0F6CBD` bell → Popover Open `#0F6CBD` fill + White bell.
- **Popover ([ActivityNotificationPopover.cs](../../Presentation/ActivityNotificationPopover.cs)):** Anchored below bell via `PointToScreen`; uses `ShouldSuppressReopenToggle` to prevent click-bounce reopen on outside click.

---

## 5. Lists, Cards & Data Grids

- **Issue Card List ([IssueCardListBox.cs](../../Presentation/IssueCardListBox.cs)):** Owner-drawn virtualized cards used at narrow widths (`< 560px` or in Revit Dock Pane). Renders Issue ID, status/priority pills, overdue bold date, before/after thumbnail preview, comment/activity count, and optional pending `.nwf` badge.
- **Data Grid (`UiTheme.StyleDataGridView`):** Used in wide Navisworks mode (`≥ 560px`).
  - `EnableHeadersVisualStyles = false`, Column Header `Height = 32px` (`SurfaceAlt`, `Ink2`, `SmallBoldFont`)
  - Body Row `Height = 28px`, `RowAlternate` `#FBFCFE`, Selection `BrandSoft` `#E8F1FB` with `Ink` `#0F172A`, single horizontal `#E2E8F0` dividers.

---

## 6. Banners & Batch Bar

- **Warning / Connection / NWF Banner:** Full-width `DockStyle.Top`, `WarnSoft` `#FDF3E3` background, `UiTheme.DrawBottomBorder`, left `SmallFont` message + compact right CTA (`StylePrimaryButton` or `StyleActionButton`). Visible only when disconnected, read-only, pending NWF save, or auto-verify clash candidates exist.
- **Multi-Select Batch Action Bar:** Conditional `BrandSoft` `#E8F1FB` bar with `#B6D4F2` bottom border, `Brand` `#0F6CBD` selected-count badge, uniform `28px`-tall actions (`StyleUniformBatchButton`), and Priority+ `More ▾` overflow.

---

## 7. `ContextMenuStrip` & Rich Hover Tooltips

- **Controls:** Configure every `ToolTip` component via `UiTheme.ConfigureRichToolTip(_toolTip)` (`1200ms` initial delay, `360ms` reshow, `8000ms` autopop, white `#FFFFFF` card, `3px` left `#0F6CBD` accent stripe, `maxWidth 292px` text).
- **Menus:** Attach `UiTheme.AttachMenuRichToolTips(menu)` (`450ms` delay) on every `ContextMenuStrip` (`Toolbar`, `QuickView`, `Action`, `Import`, `Export`, `Tools`, `SectionBox`, `Status`).
- **3-Line Format:**
  1. Line 1: **Short Title** (`SmallBoldFont`, `Ink`)
  2. Line 2: **Concise Action Description** (`SmallFont`, `Ink2`)
  3. Line 3 (optional, starts with `💡`): **Practical Tip / Shortcut** (`MicroBoldFont`, `Ink3`)
