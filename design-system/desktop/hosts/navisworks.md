# Navisworks Host Layout (`design-system/desktop/hosts/navisworks.md`)

> Inherits all tokens and rules from [MASTER.md](../MASTER.md) and [components.md](../components.md).
> Implemented in [IssueManagerControl.Layout.cs](../../../Presentation/IssueManagerControl.Layout.cs) and [IssueManagerControl.cs](../../../Presentation/IssueManagerControl.cs).

---

## 1. Host Form Factor & Breakpoints

- **Host:** Navisworks DockPane / Standalone Workspace Control (`Size(1080, 620)` nominal, designed cleanly down to compact side-docks and full `≥ 960px` wide workspaces).
- **Responsive View Switch (`ShouldUseCardLayout`):** Automatically switches the list pane between `DataGridView` (`≥ NarrowLayoutWidthThreshold`) and `IssueCardListBox` (`< NarrowLayoutWidthThreshold`) while preserving the selected issue.

---

## 2. 7-Zone Dock Architecture (Top to Bottom)

1. **Header Bar (`34px`, `BackColor = SurfaceAlt`, `1px` `Line` bottom border):**
   - Left (`100%`): Active `.nwf`/`.nwd` model filename (`_modelLabel`, `AutoEllipsis = true`, `SmallFont`, `Ink2`).
   - Right (`FlowLayoutPanel`): Storage/Sync Badge (`_headerStorageBadge`, hidden below `CompactHeaderWidthThreshold`), `ActivityBellButton` (`30×30..40`), Account Pill (`_accountButton`, `MinSize(56, 24)`, `MaxSize(170, 24)`, `GoldSoft` Super Admin or `BrandSoft` signed-in), Language Toggle (`_languageToggleButton`, `34×24`).
2. **Primary Toolbar (`TableLayoutPanel`, `Surface`, `1px` `Line` bottom border):**
   - Left (`FlowLayoutPanel`, `WrapContents = false`):
     - `_newIssueGroup`: Split-Button `+ New issue | ▾` (`Pick 3D pin`, `Open form directly`, `New from template ▸`, `Manage templates...`)
     - `Import ▾` (`From Clash Detective (Batch)...`, `From Saved Viewpoints (Batch)...`, `From Excel...`, `From BCF...`, `Import .bimsync...`)
     - `Export ▾` (Excel, Visual HTML/PDF Report, BCF, Meeting Pack, `.bimsync`)
     - Vertical separator (`1×16px`, `Line`)
     - `Dashboard`, `Present` (`MeetingPresenterForm`)
     - Priority+ Overflow button `More ▾` (`_toolbarMoreButton`, auto-shown when horizontal width cannot fit all items)
   - Right pinned column: Icon-only `34×28px` Gear button (`_toolsButton`) opening `Tools & Settings` `ContextMenuStrip` (Settings, Team Sync Hub, Cloud Auth, Team Activity Center, Clash Auto-Assign Rules, Renumber Issues, Backup/Restore, About).
3. **Saved Views Bar (`Surface`, `1px` `Line` bottom border):**
   - Built-in + user saved filter chips + `Save View` action + Priority+ `More ▾`.
4. **Search & Multi-Filter Bar (`SurfaceAlt`, `1px` `Line` bottom border):**
   - Row 0 (`26px` height): Search `TextBox` (with `EM_SETCUEBANNER` cue text), `View Menu`, `Reset Filters`, icon-painted `28×26px` `Refresh` button.
   - Row 1 (`FlowLayoutPanel`): Priority+ Filter Chips (`Status`, `Priority`, `Assignee`, `Due`, `Source`, `Type`, `RootCause`, `Visibility`, `Watchers`) turning `BrandSoft` when active (`StyleFilterButton`), with `More` overflow chip.
5. **Conditional Batch Action Bar (`BrandSoft` `#E8F1FB`):**
   - Visible only when 1+ rows/cards are checked. Uniform `28px` buttons (`StyleUniformBatchButton`): Selected Count Pill (`Brand`), `Batch Edit`, `Publish Drafts`, `Report Selected`, `Delete Selected` (`StyleDangerButton`), `Clear`, `More ▾`.
6. **Split Content Area (`SplitContainer`, `DockStyle.Fill`, `5px` `Line` splitter):**
   - **Panel 1 (List):** Conditional `WarnSoft` banners (`NwfSaveBanner`, `AutoVerifyBanner`) stacked cleanly above `_issuesGrid` (`DataGridView`) / `_issueCardList` (`IssueCardListBox`).
   - **Panel 2 (Details):** Issue header (`ID` + Draft/Status/Priority pills + Title), Action strip (`Edit`, `Highlight Clash`, `Isolate Clash`, `Set pin | ▾`, `Go to Viewpoint`, `Capture`, `Photos`, `Attachments`, `History`, `Delete`, `More ▾`), Metadata grid with `MicroBoldFont` uppercase captions, Description, Linked Revit Elements, Comment feed + reply composer.
7. **Status Strip (`StatusStrip`, `SurfaceAlt`):**
   - Count label, Ready/Status info, clickable Live Sync status link (`Success`), clickable Cloud Conflict link (`Warn`), right-aligned Storage label, and NWF Auto-Save status/pause links.

---

## 3. Navisworks Ribbon Icon Rules

- Maintain crisp `"B"` `#0F6CBD` rounded-square (`24%` radius) icons at `16×16px` and `32×32px` inside `Images/` referenced via relative paths in Ribbon XAML, keeping `EnsureRibbonIcon` embedded resource fallback in `BIMIssueManagerPlugin.cs` with `Size = Large`, `Orientation = Vertical`, and `1–3px` transparent margin.
