# Workspace Rules — BIM Issue Manager

## Mandatory UI Mockup Rule (All Models)

When creating, updating, or prototyping **any UI mockup** (HTML artifact, generative UI widget, interactive prototype, or WinForms layout preview) in this workspace, **always use the exact UI theme and design conventions from [BIMIssueManager-Design.md](./BIMIssueManager-Design.md) (Section 4.4) and [Presentation/UiTheme.cs](./Presentation/UiTheme.cs)**:

- **Color Tokens (`Presentation/UiTheme.cs`)**:
  - `Canvas`: `#EEF2F7`
  - `Surface`: `#FFFFFF`
  - `SurfaceAlt`: `#F7F9FC`
  - `RowAlternate`: `#FBFCFE`
  - `Line` / `LineStrong`: `#E2E8F0` / `#CBD5E1`
  - `Ink` / `Ink2` / `Ink3`: `#0F172A` / `#475569` / `#7B8794`
  - `Brand` / `BrandDark` / `BrandSoft`: `#0F6CBD` / `#0B5AA0` / `#E8F1FB`
  - `Success` / `SuccessSoft`: `#15803D` / `#E7F6EC`
  - `Warn` / `WarnSoft`: `#B45309` / `#FDF3E3`
  - `Danger` / `DangerSoft`: `#B42318` / `#FDECEA`
  - `Info` / `InfoSoft`: `#0E7490` / `#E6F6F9`
  - `Gold` / `GoldSoft`: `#9A6700` / `#FEF9C3`
  - `NeutralSoft`: `#EEF1F5`
- **Typography**: `Segoe UI` (`9pt` Body, `9pt Bold` Emphasized, `8.25pt` Small/Meta, `7.5pt Bold` Micro/Caption, `10.5pt Bold` Section Title, `14pt Bold` Heading, `20pt` Metric).
- **Layout & Branding Conventions (`BIMIssueManager-Design.md` §4)**:
  - Light-mode surface palette (`Canvas` `#EEF2F7` backdrop with crisp white `#FFFFFF` cards/panels and `1px` `#E2E8F0` borders) — do not invent off-theme dark palettes unless explicitly requested by the user.
  - Brand logo mark: white `"B"` inside `#0F6CBD` rounded square (`24%` radius).
  - Status, priority, and activity states must always pair color with clear pill/text labels (never color alone); overdue dates use `Danger` (`#B42318`) bold.
  - Maintain consistent WinForms-compatible control proportions (`30px` filter/toolbar controls, `1px` flat borders, rounded pills, right-aligned primary action + Cancel).
- Before building a new mockup, verify exact design rules and component patterns in [BIMIssueManager-Design.md](./BIMIssueManager-Design.md) and [Presentation/UiTheme.cs](./Presentation/UiTheme.cs).

## Mandatory Hover Tooltip Rule (All Models)

Whenever adding, updating, or refactoring **any interactive button, split-button, dropdown menu item, filter pill, quick-view pill, or toolbar control** in **both Navisworks (`Presentation/`) and Revit (`Revit/Presentation/`)**:

- **Always Pair With Bilingual Rich `UiTheme` Hover Tooltip (`EN/TH`)**:
  - Define matching `"Tip.*"` strings in both [StringsEn.cs](./Presentation/Localization/StringsEn.cs) and [StringsTh.cs](./Presentation/Localization/StringsTh.cs) using the standard format `"Title\nDescription"` (plus optional `"\n💡 Practical hint"` third line).
  - Standard WinForms controls (`Button`, `PillLabel`, `ComboBox`, `TextBox`, `CheckBox`) MUST use a `ToolTip` configured via `UiTheme.ConfigureRichToolTip(_toolTip)` and refresh in live language-switching methods (`ApplyAllButtonToolTips()` in Navisworks / `ApplyButtonToolTips()` in Revit).
  - `ContextMenuStrip` dropdown menus (`Tools`, `Import`, `Export`, `Overflow`, etc.) MUST attach `UiTheme.AttachMenuRichToolTips(menu)` and set `item.ToolTipText = Loc.Get("Tip....")` on every clickable `ToolStripItem`.
  - Always escape literal `&` as `&&` in `ToolStripItem.Text` (or set `UseMnemonic = false` on `Button`/`Label`) so `&` is never swallowed as a WinForms keyboard mnemonic.

## Mandatory Versioning & About Release Notes Rule (All Models)

Follow this 4-digit versioning (`vX.Y.Z.N` = `Major.Minor.Patch.Build`) and `About` changelog policy across all builds in this workspace, keeping `BIMIssueManager.AddIn.csproj`, `Revit/BIMIssueManager.Revit.csproj`, and installer filenames synchronized:

### Version Increment Matrix (`vX.Y.Z.N`)

| Position | Name | When to Bump | Reset Rule | Examples | Update `About`? |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **`X`** (1st) | **Major** | Major architecture shift, new host platform/ecosystem, full UI/sync redesign, or breaking data/sync format change incompatible with prior major series | Reset `Y`, `Z`, `N` to `0` (`3.2.5.0` → `4.0.0.0`) | `v3.0.0.0` (Revit Add-in + OneDrive `.bimsync` + SQLite Schema v19) | Yes |
| **`Y`** (2nd) | **Minor** | Significant new module, major end-to-end feature/workflow, or new SQLite schema migration while remaining backward-compatible within the major series | Reset `Z`, `N` to `0` (`3.2.5.0` → `3.3.0.0`) | `v3.1.0.0` (Actor Tracking + Schema v20), `v3.2.0.0` (Team Directory & Role Presets Sync) | Yes |
| **`Z`** (3rd) | **Patch / Feature Update** | Meaningful enhancements to existing features, smaller standalone capabilities (e.g., toolbar/permissions/activity center), or **finalizing a verified release** that consolidates a cycle of `.1`–`.N` bug-fix builds | Reset `N` to `0` (`3.2.4.4` → `3.2.5.0`) | `v3.2.2.0` (Team Admin), `v3.2.3.0` (Team Activity Center), `v3.2.4.0`, `v3.2.5.0` | Yes (consolidate `.1`–`.N`) |
| **`N`** (4th) | **Build / Bug-Fix Sub-Version** | Incremental bug-fix iterations, targeted defect fixes during testing, or interim test builds so each build clearly tracks which defect was addressed | Increment `N` by `+1` (`3.2.5.0` → `3.2.5.1` → `3.2.5.2`) | `v3.2.4.1`–`v3.2.4.4` (Pick 3D pin, Element ID, Zoom 3D, Update-pin sync fixes) | **No** (wait for `.0` release) |

### About Release Notes Policy

- **4th Digit (`vX.Y.Z.N` where `N > 0`, e.g. `v3.2.4.1`, `v3.2.5.1`) — Bug-Fix / Sub-Version Builds**:
  - Update `<Version>`, `<AssemblyVersion>`, `<FileVersion>`, and `<InformationalVersion>` in `BIMIssueManager.AddIn.csproj` and `Revit/BIMIssueManager.Revit.csproj`, and build the matching Unified Installer (add standalone Revit-Setup only if explicitly requested).
  - **Do NOT add per-sub-version bullet points to [Presentation/AboutForm.cs](./Presentation/AboutForm.cs) (`BuildHighlightsText()`)** for intermediate `vX.Y.Z.N` (`N > 0`) builds unless explicitly requested by the user.
- **Completed / Finalized Release (`vX.Y.Z.0`, e.g. `v3.2.5.0`, `v3.3.0.0`, `v4.0.0.0`) — Update `About`**:
  - Update [Presentation/AboutForm.cs](./Presentation/AboutForm.cs) (`BuildHighlightsText()`, both English and Thai) **only when finalizing a completed, verified release version ending in `.0`**.
  - Consolidate all verified features and fixes from the preceding `.1`..`.N` bug-fix iterations into one concise release highlight entry for that `.0` version.

## Mandatory Installer Build Rule (All Models)

- **Default — Unified Installer Only**: When building installers in this workspace, **build ONLY the Unified Installer** (`installer/output/BIMIssueManager-Setup-{version}.exe`, which already compiles and bundles both the Navisworks and Revit add-in payloads) by running:
  - `powershell -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1` (do **NOT** pass `-IncludeRevit` by default).
- **Standalone Revit Installer (`Revit-Setup`) — Explicit Request Only**: Do **NOT** build `BIMIssueManager-Revit-Setup-{version}.exe` (do not pass `-IncludeRevit` and do not run `installer/Build-RevitInstaller.ps1`) **unless the user explicitly asks** to build the Revit-Setup installer as well.

## Mandatory Cross-System Impact Checklist (All Models)

Before writing code for **any new feature, new `Issue` / settings field, permission change, media/storage mutation, or SQLite schema change**, every AI agent MUST trace upstream/downstream consumers and verify every applicable touchpoint below (never implement in a single-file silo):

1. **Map Impact First (`graphify`)**:
   - Run `graphify affected "<symbol>"` / `graphify query` on shared core types (`Issue`, `IssueDatabase`, `IssueSyncService`, `OneDriveAutoSyncCoordinator`, `TeamDirectoryService`, `AppSettings`, `RevitCoordinateMath`) before editing to locate all callers and consumers.
2. **Single Source of Truth (No Split Navisworks vs. Revit Logic)**:
   - Place shared business rules (permissions, coordinate/unit math, media temp-preview safety, canonical identity matching, serialization) in `Domain/` or `Infrastructure/` instead of duplicating separate implementations in `Presentation/` and `Revit/`.
   - Never hardcode schema versions, enum counts, or magic strings across separate files (always reference `IssueDatabase.CurrentSchemaVersion`, shared enums, and `Loc` keys).
3. **Cross-System Touchpoint Matrix (Check Every Applicable Row)**:
   - **SQLite & Recovery**: `IssueDatabase`, `IssueDatabaseMigrator`, `StorageRecovery` (schema marker), `DeletedIssueTombstones` / `PreventIssueResurrection` triggers, UTC normalization (`FormatUtc` / `ParseUtc`).
   - **Backup & Restore**: `IssueBackupService` (manifest, media/attachment filtering, restore validation).
   - **OneDrive Sync & `.bimsync`**: `IssueSyncService` (export, `AnalyzePackage`, `ApplyIncoming` including **clearing/deleting** values, conflict resolution `KeepLocal` / `AcceptIncoming` / `DeletedTombstone`, backward compatibility), `OneDriveAutoSyncCoordinator` (watermarks, `AutoSyncEnabled == false`, `CompactChannel`), and `TeamDirectoryService` (channel isolation & atomic writes).
   - **Import / Export / Reporting**: Excel Import/Export, BCF Import/Export, HTML/PDF Print Reports, Meeting Pack, Batch Clash/Viewpoint Import, Custom Fields XML, Templates (verify full round-trip parity).
   - **Navisworks & Revit UI Parity**: Both `Presentation/` and `Revit/Presentation/` (Grid/Card binding, `IssueEditorForm` **Cancel** rollback semantics, `BatchEditForm`, Filters / `"Select All"` / Saved Views, 3D Pushpins across model units `m` ↔ `mm`, `DashboardForm`, `TeamActivityForm` & `ActivityNotificationPopover`, and Rich `UiTheme` Hover Tooltips (`EN/TH`) on every interactive button & menu item).
   - **Governance, Edge Cases & Concurrency**: Role permissions (`TeamAdmin` / `Assignee` / `Watcher`) enforced consistently across Navisworks, Clash Sync, Batch Edit, and Revit; **Read-Only DB** safety; concurrent **Navisworks + Revit** atomic file writes (`settings.xml`, `team_directory.json`); live **EN/TH** switching (`StringsEn.cs` + `StringsTh.cs`, valid `Loc.Get` keys); WinForms GDI+ / native handle `Dispose()`.
4. **Cross-System Regression Verification**:
   - Add or update regression tests in `tests/BIMIssueManager.RegressionTests/` covering negative/edge cases (Cancel, Read-Only, Tombstone, Conflict, Permissions, Round-Trip) — not just the happy path — and run `dotnet build` for **both** `BIMIssueManager.AddIn.csproj` and `Revit/BIMIssueManager.Revit.csproj` plus the regression suites (`pure`, `sqlite`, `files`).

## graphify (Mandatory — All Projects)

Always use the **graphify** knowledge graph (`graphify-out/graph.json`) for every code project:

1. **Auto-Build If Missing**: When starting work in any code project that does not yet have `graphify-out/graph.json`, build the local AST graph first (no LLM API cost):
   - Run `graphify extract . --code-only` and `graphify cluster-only . --no-label`
   - Ensure `graphify-out/` is in `.gitignore`
   - If the project is a Git repo without graphify hooks, run `graphify hook install`
2. **Always Check the Map First (Mandatory)**: Before running raw `grep`, text search, or reading source files to explore code or architecture:
   - When the user types `/graphify`, use the installed graphify skill or instructions before doing anything else.
   - Prefer `graphify` MCP tools (`query_graph`, `get_node`, `affected`, `shortest_path`, `get_section`, `god_nodes`) — **always pass `project_path` set to the active workspace root** so the right project's graph is queried — OR run CLI `graphify query "<question>"`, `graphify path "<A>" "<B>"`, `graphify explain "<concept>"`, `graphify affected "<symbol>"`, `graphify section "<heading>"`.
   - Include this graph-first rule in every subagent prompt that explores code.
   - Read raw source files only for specific files/lines already located by the graph or an earlier read.
   - If `graphify-out/wiki/index.md` exists, navigate it instead of raw source browsing.
   - Read `graphify-out/GRAPH_REPORT.md` only for broad architecture review when targeted queries do not surface enough context.
3. **Auto-Update After Code Changes**: After modifying, adding, or deleting code files in any session, run `graphify update .` (AST-only, no API cost) so `graphify-out/graph.json` stays current automatically.
4. **Ignore Dirty Graph Diffs**: Dirty `graphify-out/` files are expected after hooks or incremental updates and are never a reason to skip graphify. Only skip graphify if the user explicitly asks to skip it or the task is debugging stale graph output.
5. A committed `graphify-out/graph.json` is rewritten whole on every build, so a large diff to it in a pull request is expected. Do not flag it as churn or suggest skipping the graph rebuild or its hooks.
