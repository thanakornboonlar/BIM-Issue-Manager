# BIM Issue Manager Desktop — Design System Master (`MASTER.md`)

> **RESOLUTION ORDER:** When creating, updating, or prototyping **any Desktop WinForms UI** under `Presentation/` (Navisworks & Shared Dialogs) or `Revit/Presentation/` (Revit Dockable Pane & Revit Dialogs), first read this `MASTER.md`, [components.md](./components.md), and the matching host override under [hosts/](./hosts/) (`navisworks.md`, `revit.md`, or `dialogs.md`).
> *(Web Portal UI under `web-portal/` remains governed separately by [web-portal/design-system/MASTER.md](../../web-portal/design-system/MASTER.md).)*

---

- **Platforms:** Autodesk Navisworks (`net48`, WinForms `Presentation/`) + Autodesk Revit (`net10.0-windows`, WinForms `Revit/Presentation/`)
- **Single Source of Code Tokens:** [Presentation/UiTheme.cs](../../Presentation/UiTheme.cs) (linked directly into both `BIMIssueManager.AddIn.csproj` and `Revit/BIMIssueManager.Revit.csproj`)
- **Theme Mode:** Light-mode Swiss Precision WinForms (`Canvas` `#EEF2F7` + crisp `#FFFFFF` surfaces + `1px` `#E2E8F0` / `#CBD5E1` borders + subtle dark header chrome `#0F172A` reserved for narrow dockable header brand strip)

---

## 1. Color Palette (`Presentation/UiTheme.cs`)

### Surface, Ink & Brand Tokens

| Role | Hex | `UiTheme` Property | Usage |
| :--- | :--- | :--- | :--- |
| **Canvas (Backdrop)** | `#EEF2F7` | `UiTheme.Canvas` | Outer form/pane backdrop, issue card list viewport backdrop |
| **Surface** | `#FFFFFF` | `UiTheme.Surface` | Toolbar, filter card, data grid background, issue cards, modal inputs, rich tooltips |
| **SurfaceAlt** | `#F7F9FC` | `UiTheme.SurfaceAlt` | Sub-headers, quick-view bar, status strip, section headers, neutral button hover |
| **RowAlternate** | `#FBFCFE` | `UiTheme.RowAlternate` | Alternating `DataGridView` rows |
| **Line** | `#E2E8F0` | `UiTheme.Line` | Standard `1px` horizontal/panel divider (`DrawBottomBorder`), grid lines |
| **LineStrong** | `#CBD5E1` | `UiTheme.LineStrong` | Interactive button/combo borders, active tooltip frame |
| **Ink (Primary)** | `#0F172A` | `UiTheme.Ink` | Primary titles, body text, Revit top header row (`DockHeader`) |
| **Ink2 (Secondary)** | `#475569` | `UiTheme.Ink2` | Secondary labels, document title in status bar, button captions, closed status text |
| **Ink3 (Muted)** | `#7B8794` | `UiTheme.Ink3` | Field captions (`MicroBoldFont`), timestamps, counts, empty states |
| **Brand** | `#0F6CBD` | `UiTheme.Brand` | Primary CTA fill, `"B"` logo square, tooltip left accent, active filter border |
| **BrandDark** | `#0B5AA0` | `UiTheme.BrandDark` | Primary button border & hover fill, active pill text, link highlights |
| **BrandSoft** | `#E8F1FB` | `UiTheme.BrandSoft` | Active toggle/filter fill, selected grid row, Batch Action Bar backdrop |
| **NeutralSoft** | `#EEF1F5` | `UiTheme.NeutralSoft` | Closed/Neutral pills, idle `ActivityBellButton` circle fill |

### BIM Issue Status & Priority Semantics (`UiTheme.GetStatus*` / `GetPriority*`)

> **Never rely on color alone:** Status, priority, and activity indicators MUST pair semantic color with a legible text label or badge.

| Domain Value | ForeColor (`UiTheme`) | BackColor (`UiTheme`) | Visual Meaning |
| :--- | :--- | :--- | :--- |
| **Status: `Open`** | `Info` `#0E7490` | `InfoSoft` `#E6F6F9` | Newly opened / active issue |
| **Status: `InProgress`** | `Warn` `#B45309` | `WarnSoft` `#FDF3E3` | Actively being modeled / fixed |
| **Status: `Pending`** | `Success` `#15803D` | `SuccessSoft` `#E7F6EC` | Fixed / pending verification (also Synced pill) |
| **Status: `InReview`** | `Gold` `#9A6700` | `GoldSoft` `#FEF9C3` | Awaiting coordinator review (also Super Admin badge) |
| **Status: `Closed`** | `Ink2` `#475569` | `NeutralSoft` `#EEF1F5` | Verified closed / archived |
| **Priority: `Critical` / `Overdue` / `Danger`** | `Danger` `#B42318` | `DangerSoft` `#FDECEA` | Critical priority, overdue date bold, destructive action, sync error/conflict |
| **Priority: `High`** | `Warn` `#B45309` | `WarnSoft` `#FDF3E3` | High severity priority |
| **Priority: `Normal`** | `Ink2` `#475569` | `NeutralSoft` `#EEF1F5` | Normal severity priority |
| **Priority: `Low`** | `Ink3` `#7B8794` | `NeutralSoft` `#EEF1F5` | Low severity priority |

---

## 2. Typography & Thai WinForms Safety (`Segoe UI`)

| Token | Size & Weight | `UiTheme` Property | Where Used |
| :--- | :--- | :--- | :--- |
| **Metric** | `20pt Regular` | `UiTheme.MetricFont` | Dashboard KPI large numbers |
| **Heading** | `14pt Bold` | `UiTheme.HeadingFont` | Modal dialog main headings |
| **Title** | `10.5pt Bold` | `UiTheme.TitleFont` | Issue detail title, card sections |
| **Emphasized** | `9pt Bold` | `UiTheme.EmphasizedFont` | Primary buttons, batch count pill, bold grid cells |
| **Body** | `9pt Regular` | `UiTheme.BodyFont` | Standard inputs, labels, action buttons, context menus |
| **SmallBold** | `8.25pt Bold` | `UiTheme.SmallBoldFont` | Pills (`PillLabel`), active filter buttons, header pills, grid headers, tooltip titles |
| **Small** | `8.25pt Regular` | `UiTheme.SmallFont` | Metadata, hints, status bars, tooltip bodies |
| **MicroBold** | `7.5pt Bold` | `UiTheme.MicroBoldFont` | Uppercase field captions (`CreateFieldCaption`), bell unread counter, tooltip hints |

### Thai Diacritic & Mnemonic Safety Rules
1. **No Thai Vowel/Tone Clipping:** Thai upper vowels (`ิ ี ึ ื`) and tone marks (`่ ้ ๊ ๋`) plus descenders (`ุ ู ฎ ฏ`) require vertical clearance. Never squeeze text buttons or `ComboBox` rows below `26px` height, and keep horizontal padding at least `5–8px` per side.
2. **`UseMnemonic = false` & `&&` Escaping:**
   - Set `UseMnemonic = false` on all dynamic WinForms `Button` and `Label` controls (user names, `.rvt`/`.nwf` filenames, element names, localized titles).
   - Escape literal `&` as `&&` in any `ToolStripItem.Text` (`ContextMenuStrip` ignores `UseMnemonic` and uses `&` as mnemonic prefix).

---

## 3. 5-Tier Desktop Control Height Standard

| Tier | Height | Controls Using This Height |
| :--- | :--- | :--- |
| **Pill** | `20px` | `PillLabel` status, priority, draft, coordinate (`Shared`/`Internal`), and sync pills |
| **Header Compact** | `22–24px` | `_accountButton` and `_languageToggleButton` (`22px` in Revit 34px header row; `24px` in Navisworks 34px header) |
| **Pane Bar** | `26px` | Toolbar buttons, split buttons (`+ New | ▾`, `Section Box | ▾`), Quick View / Filter pills (`StyleFilterButton`), Detail Action buttons, Revit search row |
| **Dense Row / Bar** | `28px` | `DataGridView` rows (`RowTemplate.Height = 28`), Navisworks Batch Action Bar (`StyleUniformBatchButton`), Navisworks `_toolsButton` (`34×28`) |
| **Dialog & Grid Header** | `30–32px` | Modal footer & action rows (`UiTheme.AlignButtonRow` = `30px`), `ActivityBellButton` (`30×30..40`), `DataGridView` column headers (`32px`) |

---

## 4. 4-Tier Responsive Width Breakpoints (Unified Navisworks + Revit)

Both add-ins must remain overlap-free across docked side panes and wide desktop workspaces:

| Breakpoint | Width Range | Layout Behavior |
| :--- | :--- | :--- |
| **Tier 1: Ultra-Narrow Dock** | `280–339px` | Revit `MinimumSize` floor (`280×320`). Top header compacts Account Pill to initials (`DockHeaderLayoutMath.ExtractCompactInitials`), hides secondary Coord badge if Sync pill needs room (`minDocWidth >= 56px`), Priority+ toolbar overflows secondary items into `More ▾`. |
| **Tier 2: Standard Dock Pane** | `340–559px` | Revit default dock width (`340–420px`) & compact Navisworks side dock. Full 2-row header shows brand + full name + DocName + Shared + Sync pill; primary CTA + top secondary buttons stay inline; list renders `IssueCardListBox`. |
| **Tier 3: Medium Panel** | `560–899px` | Navisworks card/compact split threshold; extended toolbar buttons visible; `DetailAction` bar expands secondary buttons before `More ▾`. |
| **Tier 4: Wide Workspace** | `≥ 900px` (`960px+`) | Navisworks full workspace: 1-row `SurfaceAlt` header, full toolbar (`New | ▾`, `Import ▾`, `Export ▾`, `Dashboard`, `Present`, Gear), full filter chip bar, `DataGridView` (`StyleDataGridView`) visible alongside details/preview. |

### Zero-Overlap Responsive Math Rule
- **Never** hardcode competing `Math.Max(fixedX, ...)` coordinates when laying out variable-width header controls or toolbars.
- Always compute right-to-left bounds sequentially against `availableWidth` (e.g. `DockHeaderLayoutMath.ComputeTopRow` / `ComputeStatusRow`), preserve un-clamped widths via properties like `PillLabel.NaturalWidth`, and push overflowing toolbar/action items cleanly into a Priority+ `More ▾` `ContextMenuStrip`.

---

## 5. Governance, Tooltips, Roles & GDI+ Hygiene

1. **Button Role Consistency:**
   - Primary CTA (`+ New`, `Zoom 3D`, `Save`, `Apply`, `Create`): `UiTheme.StylePrimaryButton` (`#0F6CBD` fill, white bold text). One clear primary CTA per bar/dialog footer.
   - Standard Neutral Action (`Sync`, `Edit`, `Settings`, `Cancel`): `UiTheme.StyleActionButton` (white surface, `1px` border, neutral hover `#F7F9FC`).
   - Toggle / Active Filter (`Pushpins On`, Quick Views, `Highlight`, `Isolate`): `UiTheme.StyleFilterButton(btn, isActive)` (`BrandSoft` `#E8F1FB` + `BrandDark` `#0B5AA0` ONLY when ON).
   - Destructive (`Delete`): `UiTheme.StyleDangerButton` (`Danger` `#B42318` text, `DangerSoft` `#FDECEA` hover).
2. **Role & Mode Visual States:**
   - **Super Admin Account Pill:** `Gold` (`#9A6700`) over `GoldSoft` (`#FEF9C3`) with `"★ "` prefix; standard signed-in user uses `BrandDark` over `BrandSoft` with `"● "` prefix; signed-out uses neutral `"Sign in"`.
   - **Read-Only / Watcher Pull-Only:** Disable mutation buttons (`+ New`, `Edit`, `Publish`, `Delete`), preserve read navigation (`Zoom 3D`, `Section Box`, `Copy IDs`, `History`), and surface reason clearly in banner/tooltip.
   - **Unpublished Draft:** Show explicit `Draft` pill on card and detail header; never hide sync state silently.
3. **Mandatory Bilingual Rich Hover Tooltips (`EN/TH`):**
   - Every clickable control, split-button, filter pill, and `ToolStripMenuItem` MUST define matching `"Tip.*"` keys in both [StringsEn.cs](../../Presentation/Localization/StringsEn.cs) and [StringsTh.cs](../../Presentation/Localization/StringsTh.cs) formatted as `"Title\nDescription\n💡 Practical hint"`.
   - Wire standard controls with `UiTheme.ConfigureRichToolTip(_toolTip)` (1200ms delay) and `ContextMenuStrip` with `UiTheme.AttachMenuRichToolTips(menu)` (450ms delay). Refresh all tooltips inside live language-switch methods.
4. **Live EN/TH Switching & Resource Lifecycle:**
   - Subscribe to `Loc.LanguageChanged` and `DesktopAuthService.SessionChanged`, and **always unsubscribe** plus dispose all dynamic `ContextMenuStrip`, `Timer`, and `ToolTip` objects in `Dispose(bool)`.
   - Inside custom `Paint` handlers (`_brandMarkPanel.Paint`, `DrawBottomBorder`, `DrawPill`, etc.), wrap every `Pen`, `SolidBrush`, and `GraphicsPath` in `using` and **never dispose shared static `UiTheme.*Font` instances**.
   - Brand icon mark: `"B"` centered white bold inside `#0F6CBD` rounded square (`24%` corner radius, e.g. `5px` on `20×20px`).
