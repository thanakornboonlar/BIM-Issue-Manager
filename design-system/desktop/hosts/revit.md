# Revit Dockable Pane Host Layout (`design-system/desktop/hosts/revit.md`)

> Inherits all tokens and rules from [MASTER.md](../MASTER.md) and [components.md](../components.md).
> Implemented in [RevitIssueManagerControl.Layout.cs](../../../Revit/Presentation/RevitIssueManagerControl.Layout.cs) and [RevitIssueManagerControl.cs](../../../Revit/Presentation/RevitIssueManagerControl.cs).

---

## 1. Host Constraints (Narrow-First Dockable Pane)

- **Minimum Size:** `280 × 320px`; **Typical Docked Width:** `340 – 420px`.
- Every top-docked bar MUST adapt down to `280px` with **zero text overlap**, **zero clipped Thai diacritics**, and **Priority+ overflow menus**.
- Controls are added to `Controls` in **reverse bottom-to-top order** (`_splitContainer`, `_filterPanel`, `_quickViewPanel`, `_connectBannerPanel`, `_toolbarPanel`, `_headerPanel`) so WinForms top-docking stacks in exact visual order.

---

## 2. 7-Zone Revit Pane Architecture

### Zone 1: 2-Row Split Header (`60px` Total)
Governed strictly by pure math in `DockHeaderLayoutMath` ([Presentation/UiTheme.cs](../../../Presentation/UiTheme.cs)) — never use overlapping `Math.Max` X-coordinate floors.

- **Row 1 — Brand & Account Bar (`_headerTopRow`, `34px`, `BackColor = Ink` `#0F172A`):**
  - Left: `20×20px` `"B"` rounded logo mark (`#0F6CBD`, radius `5px`, `Dispose()`-safe `Paint`) + `"BIM Issues"` (`SmallBoldFont`, White, `AutoEllipsis`, hidden only below `24px` remaining space).
  - Right (placed right-to-left): `_languageToggleButton` (`34×22px`) ← `_accountButton` (`22px` height; switches seamlessly between full display name and `ExtractCompactInitials` like `★ TB` when width is narrow) ← `_activityBellButton` (`30×30..40`, positioned at `Y = 2`).
- **Row 2 — Model & Sync Strip (`_headerStatusRow`, `26px`, `BackColor = SurfaceAlt` `#F7F9FC` + `1px` `Line` bottom border):**
  - Left: Active Revit model name (`_docNameLabel`, `SmallBoldFont`, `Ink2`, `AutoEllipsis`, with full filename hover tooltip `"Tip.Revit.DocName"`).
  - Right: `_coordBadge` (`20px` `PillLabel`: `Shared` / `Internal`) + `_syncBadge` (`20px` `PillLabel`: Live Cloud/OneDrive status). When narrow (`< 320px`) with long sync messages, `ComputeStatusRow` clamps `_syncBadge` (preserving `NaturalWidth` + `EndEllipsis` with `5px` inner padding) or hides `_coordBadge` before ever compressing `_docNameLabel` below `56px`.

### Zone 2: Primary Toolbar (`36px`, `Surface`, `1px` `Line` bottom border)
- Left-to-right Priority+ order (every button `26px` height):
  1. **Unified Creation Control (Pinned Primary CTA):** Target standard **`+ New | ▾` Split-Button** (`StylePrimaryButton`, primary smart click + `22px` `▾` chevron menu: `Pick 3D pin on model & create`, `Create from selected elements`, `Open form directly (current 3D view)`, `New from template ▸`, `Manage templates...`).
  2. `Sync Now` (`StyleActionButton`)
  3. `Cloud Sync` (`StyleActionButton`)
  4. `OneDrive` (visible only when `ShouldShowLegacyOneDriveUi()` is true)
  5. `Pushpins` (`StyleFilterButton`, active `#E8F1FB` when 3D markers ON)
  6. `Pick Pin` (`StyleActionButton`)
  7. `Settings` (`StyleActionButton`)
- Overflow (`_toolbarMoreButton`): Auto-positioned on the right; contains hidden toolbar buttons + `Team Activity Center`, `Clash / Switch Language`, `About`.

### Zone 3: Connect / Warning Banner (`58px`, `WarnSoft` `#FDF3E3`)
- Shown when no Cloud/OneDrive sync channel is linked or when model isn't saved. Left `SmallFont` explanation + right CTA button.

### Zone 4: Quick View Bar (`34px`, `SurfaceAlt`, `1px` `Line` bottom border)
- Priority+ Filter Pills (`StyleFilterButton`): `All (N)`, `Mine (N)`, `Watching (N)`, `Open (N)`, `In Review (N)`, overflow `"▾"` (`_quickMoreButton`).

### Zone 5: Search & 3-Column Filter Bar (`82px`, `Surface`, `1px` `Line` bottom border)
- Search row (`26px` height): Search `TextBox` (`StyleInput`) + `26×26px` `"×"` Clear button.
- Filter row (`26px` height): Equal 3-column `ComboBox` (`Status`, `Priority`, `Source`, `DropDownList`, `StyleInput`).
- Count line (`16px` height): `SmallFont`, `Ink3` (matches count summary).

### Zone 6: Issue Card List (`IssueCardListBox`)
- Docked top half of vertical `SplitContainer` (`Panel1MinSize = 60`, `SplitterWidth = 5` `Line`). Always uses `IssueCardListBox` (never horizontal-scrolling `DataGridView`) for optimal legibility at `280–420px`.

### Zone 7: Detail Panel (`SplitContainer.Panel2`, `Surface`)
- **Header (`46px`):** `IssueId` (`BrandDark`, `SmallBoldFont`) + clickable `Draft`, `Status`, `Priority` `20px` `PillLabel`s + `DetailTitleLabel` (`TitleFont`, `AutoEllipsis`).
- **3D Action Bar (`32px`, `SurfaceAlt`):** Priority+ `26px` row: `Zoom 3D` (`StylePrimaryButton`), `Section Box | ▾` split button, `Select`, conditional `Publish` (`Draft`), `Edit`, `Capture 3D` (switches to `Capture After` when Before photo exists), `Photos (N)`, `Attach (N)`, `Copy IDs`, `History`, `Delete` (`StyleDangerButton`), `More ▾`.
- **Linked Elements Chips:** Flow of compact clickable element pills supporting Host & Link `.rvt` IDs (`#ElementId`).
- **Metadata & Description:** Author/Assignee/Watchers/Level/Location summary + multiline read-only description.
- **Comments & Reply Composer:** Scrollable activity/comment feed + reply box (`Ctrl+Enter` sends) + `+ Photo` (`+ File` / Capture After awareness) + `Send` (`StylePrimaryButton`).

---

## 3. Revit Coordinate & 3D Marker Rules

- Both `Shared` and `Internal` coordinate modes must convert cleanly through `RevitCoordinateMath` (`m` ↔ `ft`), visually indicated in the status strip via `_coordBadge`.
- 3D Pushpins (`RevitPushpinContextServer`) support both Shaded and Realistic views (`Toggle 3D Pushpins` active state tracks actual bridge visibility).
