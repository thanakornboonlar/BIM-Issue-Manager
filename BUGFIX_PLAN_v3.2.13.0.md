# BIM Issue Manager — Bug-Fix Master Plan (`v3.2.12.0` -> `v3.2.13.0`)

**Prepared for**: OpenAI Codex (Autonomous Execution)  
**Baseline Release**: `v3.2.12.0` (`BIMIssueManager.AddIn.csproj` & `Revit/BIMIssueManager.Revit.csproj`)  
**Target Finalized Release**: `v3.2.13.0`  
**Audit Scope**: All subsystems — Navisworks Add-in, Revit Add-in (`Revit/*`), Shared Core (`Domain/*`, `Infrastructure/*`), WinForms Presentation (`Presentation/*`), Regression Tests (`tests/BIMIssueManager.RegressionTests/*`).  
**Verified Bug Count**: **36 verified bugs** (19 High, 13 Medium, 4 Low).

---

## Mandatory Workspace & Release Rules (Read Before Coding)

Follow `AGENTS.md` strictly throughout all edits:

1. **Knowledge Graph (`graphify`)**:
   - Before doing raw text searches or reading unfamiliar modules, query the graph first:
     - `graphify query "<question>"` or `graphify affected "<symbol>"` in `d:\BIMIssueMangement`
   - After completing code edits, run `graphify update .` so `graphify-out/graph.json` stays synchronized.
2. **UI Theme (`Presentation/UiTheme.cs` & `BIMIssueManager-Design.md` §4.4)**:
   - Always preserve Light-Mode tokens: `Canvas` `#EEF2F7`, `Surface` `#FFFFFF`, `SurfaceAlt` `#F7F9FC`, `Line` `#E2E8F0`, `Ink` `#0F172A`, `Brand` `#0F6CBD`, `Success` `#15803D`, `Warn` `#B45309`, `Danger` `#B42318`, `Info` `#0E7490`.
   - Font: `Segoe UI`. Pair status/priority/activity colors with explicit pills/text labels; avoid WinForms GDI+ resource leaks (`Font`, `Pen`, `Brush`, `Bitmap`, `ToolTip`, `ContextMenuStrip`).
3. **Backward Compatibility**:
   - Preserve SQLite Schema v20 compatibility and `.bimsync` manifest compatibility (use optional/nullable fields with safe defaults so older peers do not crash).
4. **Versioning & `AboutForm.cs` (`v3.2.13.0`)**:
   - When all fixes are verified, bump `<Version>`, `<AssemblyVersion>`, `<FileVersion>`, `<InformationalVersion>` to **`3.2.13.0`** in both:
     - `BIMIssueManager.AddIn.csproj`
     - `Revit/BIMIssueManager.Revit.csproj`
   - Update `Presentation/AboutForm.cs` (`BuildHighlightsText()`, both **English** and **Thai** sections) with a concise consolidated highlight entry for `v3.2.13.0`.
5. **Installer Build Rule (CRITICAL)**:
   - Build **Unified Installer ONLY**:
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
     ```
   - Do **NOT** pass `-IncludeRevit` and do **NOT** run `installer/Build-RevitInstaller.ps1`.
6. **Clean Code**:
   - Preserve existing unrelated comments and docstrings. Avoid duplicating helpers across Navisworks/Revit when shared `Domain/` or `Infrastructure/` helpers fit.

---

## Execution Progress Checklist

- [x] **Phase 1**: SQLite Storage, Backup Recovery, Attachment Safety & Settings (`B1`–`B6`)
- [x] **Phase 2**: OneDrive Auto-Sync, `.bimsync` Engine, Conflict Resolution & Team Directory (`B7`–`B15`)
- [x] **Phase 3**: Navisworks Clash Sync, 3D Pushpins & Spatial (`B16`–`B20`)
- [x] **Phase 4**: Navisworks Main UI, Issue Editor, Filters, Batch Edit & Resource Leaks (`B21`–`B26`)
- [x] **Phase 5**: Team Activity Center & Dashboard (`B27`–`B30`)
- [x] **Phase 6**: Revit Add-in Fixes, Regression Tests, Graphify & Release `v3.2.13.0` (`B31`–`B36`)

---

## Phase 1: SQLite Storage, Backup Recovery, Attachment Safety & Settings (`B1`–`B6`)

### B1 [High] `StorageRecovery.Recover()` hardcodes `"v18"` while `IssueBackupService` writes `"v20"`
- **Files**:
  - `Infrastructure/SQLite/StorageRecovery.cs:124-126`
  - `Infrastructure/Backup/IssueBackupService.cs:673`
- **Root Cause**: After a restore swap, `IssueBackupService` writes `"v" + DatabaseSchemaVersion` (`"v20"`) to the `validated` marker file. If `StorageRecovery.Finish()` is interrupted before cleanup and runs `Recover()` on next launch, `Recover()` checks `new FileInfo(validated).Length != 3 || File.ReadAllText(validated) != "v18"`, causing every subsequent DB open to fail permanently with `InvalidDataException("Cannot confirm installed restore")`.
- **Fix**:
  - Replace the hardcoded `"v18"` check with `"v" + IssueDatabase.CurrentSchemaVersion` (and matching UTF-8 byte length via `Encoding.UTF8.GetByteCount(expected)` or accepting valid restored schema markers matching current/known version format).
- **Regression Test**: Add/extend recovery test verifying a `validated` marker created with `IssueDatabase.CurrentSchemaVersion` recovers cleanly instead of throwing.

### B2 [High] `OpenAttachment()` and `RevitImageGalleryForm.OpenSelectedExternal()` open live immutable storage files directly
- **Files**:
  - `Infrastructure/Attachments/IssueAttachmentService.cs:140-151`
  - `Revit/Presentation/RevitImageGalleryForm.cs:305-327`
  - `Infrastructure/Backup/IssueBackupService.cs:706`
  - `Infrastructure/Sync/IssueSyncService.cs:677, 1070-1072`
- **Root Cause**: Launching Excel/Word/AutoCAD/viewer directly against `attachments/files/<issueId>/<attId>.<ext>` or live `images/` holds exclusive locks (`IOException` during backup/sync), generates Office/Windows lock artifacts (`~$*`, `Thumbs.db`) that get swept into `.bimbackup` by `IssueBackupService.GetAttachmentFiles()`, and allows users to overwrite the managed file — altering its byte length/SHA-256 and causing permanent `.bimsync` `"Sync media content conflict"` errors on teammates' machines.
- **Fix**:
  - Copy the managed file to a temporary preview directory: `%TEMP%\BIMIssueManager_Preview\<mediaId>\<OriginalFileName>` (or clean filename for images).
  - Mark the temporary copy `FileAttributes.ReadOnly` (stripping previous temp copies safely/cleaning stale preview folders older than a threshold opportunistically), then `Process.Start` on the temp copy.
  - Filter out OS/Office lock artifacts (`~$*`, `.tmp`, `Thumbs.db`, `desktop.ini`, `.DS_Store`) in `IssueBackupService.GetAttachmentFiles()`.

### B3 [High] Thread-unsafe `Loc._current`, non-atomic `File.Copy`, and cross-process lost updates on `settings.xml`
- **Files**:
  - `Presentation/Localization/Loc.cs:11-105`
  - `Infrastructure/Settings/AppSettingsService.cs:43-60, 246-250, 349`
  - `Infrastructure/Sync/TeamDirectoryService.cs:927-950`
- **Root Cause**:
  1. `Loc._current` has no synchronization lock while background `OneDriveAutoSyncCoordinator` threads call `Loc.GetCurrentSettings()` / `Loc.ApplySettings()` concurrently with UI thread settings/language updates.
  2. `AppSettingsService.Save()` and `TeamDirectoryService.TryWriteFile()` use `File.Copy(temp, target, overwrite: true)` instead of atomic `File.Replace`, so concurrent Navisworks + Revit processes reading via `FileShare.ReadWrite` can read a truncated file -> `XmlException` -> `Load()` silently falls back to blank `new AppSettings()`, wiping all `OneDriveSyncBindings` and user identity on the next save.
- **Fix**:
  - Guard `Loc._current` (and `_initialized` / language state reads/writes) with a dedicated lock object.
  - Use a named cross-process `Mutex` around `settings.xml` read-modify-write, merge latest disk `OneDriveSyncBindings` (respecting intentional disconnects/updates) before writing, write to a temp file in the same directory, and commit atomically using `File.Replace` (with safe fallback when target does not exist yet).
  - In `AppSettingsService.Load()`, retry short transient `IOException`/`XmlException` before failing, and do NOT overwrite an existing corrupted/locked `settings.xml` with blank defaults automatically without preserving/backing up.

### B4 [High] `AddImportedIssues()` & `ContainsSourceReference()` miss tombstoned non-manual sources and `Clash`/`ClashGroup` symmetry
- **Files**:
  - `Infrastructure/SQLite/IssueDatabase.cs:790-825, 3904-3923`
  - `Infrastructure/SQLite/IssueDatabaseMigrator.cs:85-89`
- **Root Cause**: `AddImportedIssues()` checks `DeletedIssueTombstones` only by `IssueId`, not by `FindDeletedSourceTombstone(sourceType, sourceReference)`. Re-importing a previously deleted Clash/Viewpoint/BCF issue hits the SQLite trigger `PreventIssueResurrection` (`RAISE(ABORT)`), rolling back the entire batch import. Additionally, `ContainsSourceReference()` uses exact `SourceType = @SourceType` instead of `SourceMatchPredicate()`, breaking symmetry between `Clash/...` and `ClashGroup/...`.
- **Fix**:
  - In `AddImportedIssues()`, check `FindDeletedSourceTombstone(connection, transaction, issue.SourceType, issue.SourceReference)` alongside `IssueId` tombstone lookup and skip tombstoned items cleanly (returning skipped count/warning rather than aborting the transaction).
  - Update `ContainsSourceReference()` to use `SourceMatchPredicate()`.

### B5 [Medium] `FormatUtc()` omits `.ToUniversalTime()` while `ParseUtc()` throws `InvalidDataException`; `SaveFilterView()` resets `DisplayOrder`
- **Files**:
  - `Infrastructure/SQLite/IssueDatabase.cs:2057-2126, 3567, 4609, 4850-4882`
- **Root Cause**: `FormatUtc(DateTime)` passes local `DateTime` values straight into `"O"` formatting without `.ToUniversalTime()`, while `ParseUtc` requires UTC (`Z`) and throws `InvalidDataException` on offset timestamps. Also `SaveFilterView()` assigns a new/recomputed `DisplayOrder` when updating an existing view by `Name`.
- **Fix**:
  - In `FormatUtc(DateTime value)`, normalize: if `value.Kind == DateTimeKind.Local` call `.ToUniversalTime()`, if `DateTimeKind.Unspecified` call `DateTime.SpecifyKind(value, DateTimeKind.Utc)`.
  - In `SaveFilterView()`, preserve existing `DisplayOrder` when updating an existing saved filter view with matching `Name`.

### B6 [Low] `SharedWriterLock.CheckPrevious()` has 0ms clock-skew tolerance
- **Files**:
  - `Infrastructure/SQLite/SharedWriterLock.cs:81-84`
- **Root Cause**: `heartbeat > DateTime.UtcNow` rejects reclaiming a stale crash lock on shared/network storage if two PCs differ by even 100ms in system clock.
- **Fix**: Allow small forward clock-skew tolerance (e.g. compare heartbeat against `DateTime.UtcNow + TimeSpan.FromSeconds(60)` or treat unreasonably far-future skewed timestamps gracefully) without weakening active lock protection.

---

## Phase 2: OneDrive Auto-Sync, `.bimsync` Engine, Conflict Resolution & Team Directory (`B7`–`B15`)

### B7 [High] `PullPendingNow()` advances `LastPushWatermarkUtc` past unpushed local tombstones
- **Files**:
  - `Infrastructure/Sync/OneDriveAutoSyncCoordinator.cs:189-192, 280-302, 459-466`
- **Root Cause**:
  1. `hadUnpushedLocalBeforePull` checks updated issues/comments/media/custom fields after `LastPushWatermarkUtc` but omits `GetDeletedIssueTombstones(_binding.LastPushWatermarkUtc)`.
  2. When `AutoSyncEnabled == false`, `MarkLocalDirtyAndSchedulePush()` returns early without setting `_hasPendingLocalPush = true`.
  - When a user deletes an issue (especially with auto-sync off) and clicks **Sync Now**, `PullPendingNow()` runs first, sees nothing in `hadUnpushedLocalBeforePull`, advances `LastPushWatermarkUtc`, and permanently drops the local delete tombstone so it never reaches OneDrive.
- **Fix**:
  - Include `GetDeletedIssueTombstones(_binding.LastPushWatermarkUtc).Count > 0` inside the unpushed-local detection check.
  - Always set `_hasPendingLocalPush = true` in `MarkLocalDirtyAndSchedulePush()` even if `AutoSyncEnabled` is `false` (just skip arming the background debounce timer when disabled).

### B8 [High] `ReplaceImage()` keeps the same `image.Id`, breaking OneDrive sync with `"Sync media content conflict"`
- **Files**:
  - `Infrastructure/Images/IssueImageService.cs:48-72`
  - `Infrastructure/Sync/IssueSyncService.cs:1070-1072`
- **Root Cause**: Annotating or editing an existing snapshot overwrites the PNG in-place under the same `image.Id` GUID. Sync assumes media IDs are content-immutable; when peers pull the new package, `image.Id` already exists locally with a different SHA-256 and size, throwing `InvalidDataException("Sync media content conflict")` on every subsequent sync forever.
- **Fix**:
  - Change `ReplaceImage()` to generate a **new `Guid` `newImageId`**, insert/store the edited PNG at the **same `DisplayOrder`**, and remove the old `image.Id` (removing old file + DB row and emitting a deletion tombstone if combined with **B9**). Update `UpdatedAtUtc` and history cleanly.

### B9 [High] Deleted images/attachments & Primary Image `DisplayOrder` changes never sync (and peers resurrect deleted media)
- **Files**:
  - `Infrastructure/Sync/IssueSyncService.cs:419-440, 1004-1053`
  - `Infrastructure/SQLite/IssueDatabase.cs:1561-1575, 3427`
  - `Domain/SyncModels.cs` (manifest models)
- **Root Cause**: Sync packages and `AppendMediaAndComments()` are strictly additive — deleting a photo/attachment or reordering the primary thumbnail (`ReorderIssueImages`) never propagates, and peers re-export the deleted media on any later edit. Also `AddIssueImage()` inserts at `DisplayOrder = 0` whereas `ImportImageFromSync()` inserts at `MAX(DisplayOrder) + 1`, reversing primary thumbnails between creator and peers.
- **Fix**:
  - Track/export `DisplayOrder` on synced `IssueImage` entries (defaulting gracefully when missing from legacy packages) and apply it in `ImportImageFromSync()` / reorder updates.
  - Track media deletions (either via `IssueMediaTombstones` table or `DeletedImageIds` / `DeletedAttachmentIds` on sync manifest records emitted after `sinceUtc` — keeping Schema v20 compatibility if using existing `Deleted*` or safe additive schema/manifest fields) so peers delete removed images/attachments cleanly without resurrecting them. Note: If adding any SQLite table/column, remember the Workspace Rule and check whether Schema v21 migration + `StorageRecovery` alignment is needed or if it can be represented cleanly in schema v21 with backward-safe migration. Coordinate `IssueDatabase.CurrentSchemaVersion` if bumped! (Preferred: check existing schema/migrator conventions first via `graphify`).

### B10 [High] Conflict resolution bugs (`KeepLocal` == `MergeCommentsOnly`, unpushed winner, `DeletedTombstone` loop, disabled Apply, Revit temp leak)
- **Files**:
  - `Infrastructure/Sync/IssueSyncService.cs:481-518, 568-586, 806-901`
  - `Presentation/SyncMergePreviewForm.cs:516-531, 614-636`
  - `Presentation/IssueManagerControl.cs:6292-6332, 6501`
  - `Revit/Presentation/RevitIssueManagerControl.cs:1765-1794`
- **Root Cause**:
  1. `KeepLocal` still falls through to `AppendMediaAndComments()` at line ~899 and does not bump local `UpdatedAtUtc` or schedule push, so the local resolution is never pushed to peers.
  2. Conflicting rows in `SyncMergePreviewForm` default to `Included = false`, keeping `_applyButton` disabled and confusing users; `KeepLocal` on an incoming `DeletedTombstone` conflict is missing/not recorded, causing an endless conflict loop every 15s poll.
  3. `RevitIssueManagerControl.OpenConflictReview()` omits `finally { IssueSyncService.CleanupAnalysis(analysis); }` (leaking `%TEMP%` extraction directories) and calls `MarkLocalDirtyAndSchedulePush()` instead of pulling/clearing pending conflict files immediately like Navisworks (`PullPendingNow()`).
- **Fix**:
  - Handle `KeepLocal` as true local preservation (only append non-conflicting comments/media if explicitly `MergeCommentsOnly`, and bump/touch `UpdatedAtUtc` + trigger `MarkLocalDirtyAndSchedulePush()` / `PushPendingNow()` when resolving conflicts so local winner reaches peers).
  - Support `KeepLocal` / `AcceptIncomingDelete` on tombstone conflicts, ensure resolved conflict packages are marked/moved so they do not re-trigger every 15s, and ensure `SyncMergePreviewForm` enables Apply properly when conflict resolutions are selected.
  - Wrap `CleanupAnalysis(analysis)` in `finally` in `RevitIssueManagerControl.OpenConflictReview()` and call `_syncCoordinator?.PullPendingNow()` (plus push when local kept) + `RefreshIssuesFromDatabase()`.

### B11 [High] `CompactChannel()` archives unpulled teammate delta packages
- **Files**:
  - `Infrastructure/Sync/OneDriveSyncChannelStore.cs:163-211`
  - `Presentation/SyncHubForm.cs:1542-1548`
- **Root Cause**: `CompactChannel()` moves all `packages\*.bimsync` files directly to `archive\` without ensuring unpulled remote delta packages from teammates have been applied first and without synchronizing via `_syncGate`.
- **Fix**: Before archiving in `CompactChannel()`, acquire `_syncGate` (when coordinated) / run a full pull of pending packages, abort compaction with a clear message if any conflicts remain unresolved, then create the baseline snapshot and archive only already-processed delta packages.

### B12 [High] `ApplyIncoming()` cannot clear Watchers, CustomFieldValues, or Spatial fields, and drops incoming `ViewpointReference` updates
- **Files**:
  - `Infrastructure/Sync/IssueSyncService.cs:809-889, 1190-1235`
- **Root Cause**: `ApplyIncoming()` unions `Watchers` and merges `CustomFieldValues` only additively (so clearing a watcher or custom field on sender never clears it on receiver), falls back to local spatial coordinates/bounds if incoming cleared them, and prefers existing `local.ViewpointReference` over an updated `rec.Issue.ViewpointReference`.
- **Fix**: When `AcceptIncoming` (or non-conflicting remote newer update) applies an `Issue` snapshot, replace `Watchers`, `CustomFieldValues`, `ViewpointReference`, and spatial fields from the winning incoming `Issue` record directly (preserving values only when the package omits legacy fields via explicit presence check if needed, NOT when intentionally cleared).

### B13 [High] Remote tombstones re-stamped with local `OriginDatabase`/`DeletedBy` and out-of-order tombstones dropped
- **Files**:
  - `Infrastructure/Sync/IssueSyncService.cs:505, 705`
  - `Infrastructure/SQLite/IssueDatabase.cs:1104-1112`
- **Root Cause**: Receiving a deletion tombstone calls `_imageService.DeleteIssues()`, which inserts the tombstone stamped with the receiver's `Owner.DatabaseId` and actor name (`DateTime.UtcNow`), causing the receiver to re-export the same deletion as its own. Also, if a delete tombstone arrives for an `IssueId` not yet created in the local DB (out-of-order delivery), it is ignored, letting an older creation package resurrect it later.
- **Fix**: Add a dedicated sync tombstone apply method in `IssueDatabase` (called via sync only) that deletes the local issue if present AND records/preserves the incoming `DeletedIssueTombstone` metadata (`OriginDatabaseId`, `DeletedBy`, `DeletedAtUtc`) even if the issue does not yet exist locally.

### B14 [High] `TeamDirectoryService` cross-contaminates unrelated project channels & drops concurrent self-registrations
- **Files**:
  - `Infrastructure/Sync/TeamDirectoryService.cs:21-31, 77-161, 429-443, 702-755, 877-899`
- **Root Cause**:
  1. `GetLocalCachePath()` uses a single global file path shared across all projects, and `Load()`/`PersistDocumentToTargets()` syncs across **all** `OneDriveSyncBindings`, leaking Project A's members/roles into Project B!
  2. `MergeDocuments()` drops concurrent Navisworks/Revit self-registrations when timestamps/revisions collide or when `Revision`/`Count` match `winner`, skipping disk writes.
  3. `GetCurrentWindowsUser()` (`L21-31`) formats with `Environment.MachineName` instead of `Environment.UserDomainName` (already fixed for display elsewhere? Verify exact lines 21-31!).
- **Fix**:
  - Scope team directory local cache per active channel/folder (keeping global fallback only when no channel is bound), and stop cross-broadcasting one project's directory into unrelated `OneDriveSyncBindings`.
  - Fix `MergeDocuments()` to merge member sets union-by-identity accurately (keeping newest self-registration per unique identity and always persisting if merged content differs).
  - Fix `GetCurrentWindowsUser()` to use `Environment.UserDomainName` (falling back to `Environment.MachineName`).

### B15 [Medium] Coordinator `Dispose()` race, missing `Directory.Exists` in watcher, Custom Field rename conflict & `RenumberIssues`/`IsPublished` sync gaps
- **Files**:
  - `Infrastructure/Sync/OneDriveAutoSyncCoordinator.cs:481-505, 625-668`
  - `Infrastructure/Sync/IssueSyncService.cs:74-89, 1119-1123`
  - `Infrastructure/SQLite/IssueDatabase.cs:1265, 2246`
- **Fix**:
  - Make `_disposed` `volatile` in `OneDriveAutoSyncCoordinator`; set `_disposed = true` before teardown, stop timers/`FileSystemWatcher`, wait safely on active sync lock (instead of disposing `_database` while a pull transaction is still active), and guard `Directory.Exists` before `StartFileWatcher()`.
  - Allow syncing Custom Field renames when `Field.Id` GUID matches (`IssueSyncService.cs:1119-1123`) rather than throwing `"Sync custom field identity conflict"`.
  - Ensure `RenumberIssues()` and `IsPublished` transitions (e.g. unpublishing back to Draft) update timestamps cleanly so peers stay consistent.

---

## Phase 3: Navisworks Clash Sync, 3D Pushpins & Spatial (`B16`–`B20`)

### B16 [High] `ClashSyncForm` Push crashes on Read-Only DB & Pull bypasses status permissions
- **Files**:
  - `Presentation/ClashSyncForm.cs:568, 643, 707-750`
- **Root Cause**: Push mode remains enabled even when `_database.IsReadOnly == true`, and line 707 calls `_database.BeginWrite()` outside `try/catch`, crashing Navisworks with `InvalidOperationException`. Meanwhile, Pull mode applies status/assignee changes to issues without checking `CanCurrentUserChangeIssueStatus`.
- **Fix**:
  - Disable/block DB writes in Push mode when `_database.IsReadOnly` (and wrap write operations in `try/catch` with user-friendly warnings).
  - Enforce `CanCurrentUserChangeIssueStatus` when Pull would mutate an issue's status/assignee (skip locked issues and report how many were skipped due to role permissions).

### B17 [High] `ObjectDisposedException` (`SavedItem`) after `TestsEditResultStatus` in Clash Push & Batch Clash Import
- **Files**:
  - `Infrastructure/Clash/ClashIntegrationService.cs:1276-1320`
  - `Infrastructure/Clash/ClashImportRecovery.cs:60-85`
  - `Presentation/BatchClashImportForm.cs:970-1058`
- **Root Cause**: Calling `documentClashTests.TestsEditResultStatus(...)` performs copy-on-write replacement inside Navisworks's `ClashTest` tree, immediately disposing the old `IClashResult` / parent `SavedItem` references. Any subsequent `TestsEditResultAssignedTo`, thumbnail capture, or next clash item in the same `ClashTest` throws `ObjectDisposedException`.
- **Fix**:
  - Extract bounding boxes / viewpoint / snapshot data **before** calling `TestsEditResultStatus`, OR re-query the current `ClashTest` and `IClashResult` by GUID from `document.GetClash().TestsData` after any `TestsEditResult*` mutation before the next operation.

### B18 [High] Cross-unit 3D Pushpin bug (`SetPins` ignores `PinMeters` & `document.Units`) + Native `Viewpoint` leak per frame
- **Files**:
  - `Infrastructure/Pushpins/IssuePinOverlayStore.cs:261-291, 848, 1183`
  - `Presentation/IssueManagerControl.cs:7961`
- **Root Cause**:
  1. `SetPins()` reads raw `PinX/Y/Z` (stored in whichever Navisworks model units were active at creation) instead of converting canonical `PinMetersX/Y/Z` into current `document.Units`! Opening a model in millimeters vs meters shifts pins by 1,000x, and issues originating from BCF/Revit (with `PinMeters*` only) show no pin.
  2. `GetVisiblePins()` calls `view.CreateViewpointCopy()` on every 3D frame when pushpin distance culling is active without disposing the native COM/SWIG `Viewpoint` handle.
- **Fix**:
  - In `SetPins()`, derive render coordinates from `PinMetersX/Y/Z` multiplied by the `Meters -> ActiveDocumentUnits` conversion factor when `HasCanonicalPinMeters`, falling back to `PinX/Y/Z` only when `PinMeters` is missing.
  - Wrap `view.CreateViewpointCopy()` in `using (var vp = view.CreateViewpointCopy())` inside `GetVisiblePins()`.

### B19 [Medium] Clash Sync Pull `New <-> Open` / Unassigned mismatch & No-op `ClashTestSnapshots` churn
- **Files**:
  - `Infrastructure/Clash/ClashIntegrationService.cs:1005-1009, 1355-1418`
  - `Infrastructure/Reporting/MeetingPackDataBuilder.cs:275`
  - `Presentation/IssueManagerControl.cs:1191`
- **Fix**:
  - Map `ClashResultStatus.New` consistently against `IssueStatus.Open` and empty/unassigned assignee strings (`null`, `""`, `"Unassigned"`) consistently between Preview and Pull Apply.
  - In `SaveClashTestSnapshots()` (`IssueDatabase` / `IssueManagerControl`), diff incoming test snapshots (counts/names/statuses) against stored rows, prune snapshots whose Clash Tests no longer exist in the Navisworks model, and skip DB writes (`LocalDataMutated`) when counts haven't actually changed.

### B20 [Medium] `TryAutoSetIssuePinFromViewpoint` snaps to stale `CurrentSelection` & `GetModelItemLevel` null-ref
- **Files**:
  - `Presentation/IssueManagerControl.cs:7961-7985`
  - `Infrastructure/Clash/ClashIntegrationService.cs:788`
- **Fix**:
  - Do not blindly use an unrelated pre-existing `CurrentSelection` center instead of viewpoint center/raycast when auto-computing a viewpoint pin unless the user explicitly picked/targeted that selection for the issue.
  - Guard detached/null `ModelItem` (`item == null`, `item.AncestorsAndSelf`) cleanly inside `GetModelItemLevel()`.

---

## Phase 4: Navisworks Main UI, Issue Editor, Filters, Batch Edit & Leaks (`B21`–`B26`)

### B21 [High] `IssueEditorForm` mutates/deletes attachments on disk & SQLite immediately before clicking Save (breaking Cancel)
- **Files**:
  - `Presentation/IssueEditorForm.cs:1544-1547, 1613-1617`
- **Root Cause**: Adding or removing an attachment inside `IssueEditorForm` immediately calls `_attachmentService.AddAttachment` / `DeleteIssueAttachment` on an existing issue, permanently mutating SQLite and OneDrive even if the user clicks **Cancel**.
- **Fix**: Stage pending attachment additions and pending `AttachmentId` deletions in memory lists in `IssueEditorForm`, display the staged list in the UI, and commit changes inside `SaveButton_Click` (matching how captured snapshots work).

### B22 [High] Unhandled `DataGridView.DataError` popup loop when `Assignee` differs by casing
- **Files**:
  - `Presentation/IssueManagerControl.cs:2765-2780, 3319, 3788`
- **Root Cause**: The `Assignee` `DataGridViewComboBoxColumn` deduplicates member names case-insensitively (e.g. `"Somchai"`), while rows populate exact issue `Assignee` text (`"somchai"`). `ComboBoxCell` lookup is case-sensitive and the grid lacks a `DataError` handler, causing endless modal `DataError` dialogs during paint/scroll.
- **Fix**: Canonicalize row `Assignee` values to match the case-insensitive item in the column's `Items` list (adding missing unique strings if needed) AND attach a safe `DataError` event handler on the grid (`e.ThrowException = false;`).

### B23 [Medium] Filter `"Select All"` creates static whitelist & `RefreshAssigneeFilter` wipes 0-issue Saved Views
- **Files**:
  - `Presentation/IssueManagerControl.cs:1373, 2582`
- **Fix**:
  - Clicking `"Select All"` in multi-select filter dialogs must set the filter collection to `null` (unfiltered) rather than a fixed snapshot of current items so newly created/synced items aren't hidden.
  - Preserve Saved View filter values (like `Assignee` tokens) even when the current dataset happens to contain 0 issues for that assignee.

### B24 [Medium] `BatchEditForm` stamps unchanged/locked issues & `IssueAttachmentsForm` ignores Read-Only DB
- **Files**:
  - `Presentation/BatchEditForm.cs:495-555`
  - `Presentation/IssueManagerControl.cs:8302`
- **Fix**:
  - Skip calling `_database.Update` for issues where no effective field value actually changed or where status change is blocked by role permissions.
  - Open `IssueAttachmentsForm` with `viewOnly: _database.IsReadOnly` (and role permission checks).

### B25 [Medium] Live `EN`/`TH` language switch throws `InvalidOperationException` during grid cell edit
- **Files**:
  - `Presentation/IssueManagerControl.cs:3795`
- **Fix**: Before calling `_grid.Columns.Clear()` / rebuilding columns on `LanguageChanged`, check `if (_grid.IsCurrentCellInEditMode)` and call `_grid.EndEdit()` / `_grid.CancelEdit()`.

### B26 [Low] GDI+ / `ToolTip` / `Font` / `ContextMenuStrip` disposal leaks
- **Files**:
  - `Presentation/SyncHubForm.cs:1592`
  - `Presentation/BatchEditForm.cs:100`
  - `Presentation/ActivityNotificationPopover.cs:520-565`
- **Fix**: Track and dispose every allocated `ToolTip`, custom `Font`, and `ContextMenuStrip` in `Dispose(bool disposing)`.

---

## Phase 5: Team Activity Center & Dashboard (`B27`–`B30`)

### B27 [High] `TeamActivityForm` auto-marks unread activity as read on Open, Filter, or Search keystroke
- **Files**:
  - `Presentation/TeamActivityForm.cs:199-207, 1034-1037, 1063-1078`
- **Root Cause**: `ApplyFilters()` programmatically sets `_feedListBox.SelectedIndex = 0`, which fires `SelectedIndexChanged` and calls `MarkIssueRead` on the top unread notification before the user actually clicks or reads it.
- **Fix**: Guard programmatic selection updates inside `ApplyFilters()` with a suppression flag (e.g. `_suppressSelectionRead`) so items are only marked read on explicit user selection/click or clicking `"Mark read"`.

### B28 [High] `ActivityNotificationPopover` 30-card truncation corrupts Unread count and disables `"Mark all read"`
- **Files**:
  - `Presentation/ActivityNotificationPopover.cs:74, 142-145, 558-563`
- **Root Cause**: Truncating `_allCards` to 30 items before computing unread totals causes unread bell counts >30 to display inaccurately, and disables `"Mark all read"` if the top 30 items are read while items #31+ remain unread. Passing `activities: null` to `MarkAllRead` also prevents accurate watermark advancement.
- **Fix**: Count unread activities and drive `"Mark all read"` across the **full** `_recentActivities` collection before slicing to `MaxDisplayCards = 30` for rendering, and pass full `_recentActivities` to `MarkAllRead`.

### B29 [Medium] Broken `CreatedBy` ternary, unbounded SQLite history query, missing `Updated` badge & `SelectIssueFromPin` read sync
- **Files**:
  - `Infrastructure/SQLite/IssueDatabase.cs:2776-2815`
  - `Infrastructure/Activity/ActivityReadStateStore.cs:155`
  - `Presentation/IssueManagerControl.cs:8062`
- **Fix**:
  - Fix `IssueDatabase.cs:2813`: `string.IsNullOrWhiteSpace(issue.CreatedBy) ? actor : issue.CreatedBy`.
  - Add SQL `ORDER BY OccurredAtUtc DESC LIMIT @Limit` (bounded appropriately before C# merge) in `GetRecentTeamActivity()` instead of scanning the entire history/comments tables.
  - Ensure `ActivityReadStateStore.GetIssueBadge()` returns an unread badge (e.g. `IssueUnreadBadgeKind.Updated` or `New` equivalent) for `TeamActivityKind.Updated` items.
  - Call `MarkIssueRead` + refresh badge when selecting an issue via `SelectIssueFromPin()`.

### B30 [Medium] `DashboardForm` Draft KPI leak, `"Other"` drill-down mismatch, KPI #3 filter bug & missing `Bcf` source
- **Files**:
  - `Presentation/DashboardForm.cs:158, 219, 368, 520, 993`
- **Fix**:
  - Exclude unpublished `Draft` issues (`!i.IsPublished`) from active/KPI counts (or show Draft count separately rather than distorting Open/Overdue KPIs).
  - Match the exact Top-6 Active assignee grouping between chart rendering (`L993`) and `"Other"` drill-down (`L219`).
  - Make KPI #3 (`InProgress + Pending + InReview`) drill down using all 3 statuses instead of `InProgress` only.
  - Include `IssueSourceType.Bcf` in the Source breakdown chart & legend.

---

## Phase 6: Revit Add-in Fixes, Regression Tests & Release `v3.2.13.0` (`B31`–`B36`)

### B31 [High] Revit **Pick Pin** fails in 3D views without WorkPlane & treats `Esc` cancel as "no pin found"
- **Files**:
  - `Revit/Spatial/RevitCoordinateBridge.cs:1197-1215`
  - `Revit/Presentation/RevitIssueManagerControl.cs:1551-1568`
- **Root Cause**: `uidoc.Selection.PickPoint(...)` throws `InvalidOperationException` in `View3D` views with no active SketchPlane/WorkPlane (such as newly created `{BIM Issue View}`), or projects clicks onto an unrelated `Z=0` plane far from elevated pushpins. Additionally, catching `OperationCanceledException` returns `null`, causing `RevitIssueManagerControl` to display `"No pushpin found"` warning toast when the user pressed `Esc`.
- **Fix**:
  - Return a discriminated result (Canceled vs Picked `Guid?`) so `OperationCanceledException` (`Esc`) cancels cleanly without a false warning toast.
  - Pick via `PickObject(ObjectType.PointOnElement)` (scoring ray/3D distance against `_pushpinServer.GetMarkersSnapshot()` using active view eye/forward ray or nearest segment distance — matching billboard/floating pushpins even when pulled forward in depth!), with an automatic fallback that temporarily ensures a camera-facing/view `SketchPlane` in a rolled-back/scoped Transaction if `PickPoint` is ever used on empty space.

### B32 [High] Revit enforces permissions without `TeamDirectoryService.IsCurrentUserAdmin` & drops channel `folderPath`
- **Files**:
  - `Revit/Presentation/RevitIssueManagerControl.cs:557-592, 1175-1224`
  - `Infrastructure/Spatial/RevitCoordinateMath.cs:501-510`
- **Root Cause**: `RevitIssueManagerControl` calls `TeamDirectoryService.Load()` without the active sync `folderPath` and never checks `TeamDirectoryService.IsCurrentUserAdmin(...)`, falsely locking out **Team Admins** (and creators when appropriate) in Revit from changing status, replying, or attaching photos unless explicitly listed as `Assignee`. Also if an admin adds a member in Navisworks without `WindowsUser`, matching by email/displayName fails when `FindSelfMember` only matches `WindowsUser`.
- **Fix**:
  - Pass active channel `folderPath` (`_syncCoordinator?.Binding?.FolderPath`) into `TeamDirectoryService` lookups in Revit, include `TeamDirectoryService.IsCurrentUserAdmin(folderPath)` in Revit permission evaluation (granting admin privileges to Team Admins matching Navisworks governance), and strengthen self-member token resolution when `WindowsUser` is blank in `TeamDirectoryService`.

### B33 [High] Revit 1,200-element Model Extents cutoff & `RevitOneDriveChannelDialog` silently resetting `CoordinateMode`
- **Files**:
  - `Revit/Spatial/RevitCoordinateBridge.cs:953-1032`
  - `Revit/Pushpins/RevitPushpinContextServer.cs:1166-1185`
  - `Revit/Presentation/RevitOneDriveChannelDialog.cs:158, 285`
- **Root Cause**:
  1. `GetModelExtentsInternalFeet()` breaks out of the collector loop at `inspected >= 1200`, cutting off upper floors / separate towers in large models — corrupting `IsPointNearExtents` auto-matching AND pulling 3D pushpin depth far outside/short via `ComputeDepthPullFeet`.
  2. Opening `RevitOneDriveChannelDialog` calls `UpdateDetectedChannelPreview()` in its constructor (`L225`), which overwrites `_coordComboBox.SelectedIndex` (`L285`) with the channel's default mode even when the user previously configured this specific Revit model as `ProjectInternal` (`L158`).
- **Fix**:
  - Compute full `Outline` / bounding box across model elements cleanly without an arbitrary 1,200-element early `break` (caching per document as `_cachedModelExtentsByDoc`, using fast category filters or `Level` + link instance + physical element extents).
  - In `RevitOneDriveChannelDialog`, only auto-update `_coordComboBox.SelectedIndex` when the user actively changes the folder path to a different folder than `existingBinding.FolderPath` (never overwrite `existingBinding.CoordinateMode` on initial dialog load).

### B34 [Medium] Revit UI search floods `ExternalEvent` queue, rebuilds `RevitLinkInstance` per issue, `OnDocumentClosing` misses unsaved/detached docs & async snapshot race
- **Files**:
  - `Revit/Presentation/RevitIssueManagerControl.cs:703, 1585-1606`
  - `Revit/Spatial/RevitCoordinateBridge.cs:1057-1074`
  - `Revit/Spatial/RevitElementLocator.cs:44-55`
  - `Revit/BIMIssueManagerRevitApp.cs:182-196`
- **Fix**:
  - Add a short debounce (e.g. 150–200ms WinForms timer) on `_searchBox.TextChanged` and coalesce pending `UpdatePushpins` payloads so rapid typing executes only the latest snapshot once.
  - Pre-collect `RevitLinkInstance` metadata once per `UpdatePushpins` pass rather than running `new FilteredElementCollector(hostDoc).OfClass(typeof(RevitLinkInstance))` inside `LocateElements` for every single issue.
  - Fix `OnDocumentClosing` to clear `Bridge`/`DockableControl` even when `doc.PathName` is empty (unsaved/detached models matched by `Bridge.ActiveDocumentKey` / doc title).
  - Capture target `modelKey`, `imageService`, and `syncCoordinator` before invoking async `CaptureActiveViewSnapshot`, verifying the document hasn't changed before mutating DB/storage.

### B35 [Medium] Revit `UIView` handle leaks, `ZoomAndCenterRectangle` zero-width diagonal projection & stale Section Box state
- **Files**:
  - `Revit/Spatial/RevitCoordinateBridge.cs:397-420`
  - `Revit/Presentation/RevitIssueManagerControl.cs:129-144, 279-285`
- **Fix**:
  - Dispose all `UIView` instances returned by `uidoc.GetOpenUIViews()` after extracting the active view and performing zoom.
  - Project all 8 corners of `targetSectionBox` onto the active view's `RightDirection`/`UpDirection` (or ensure non-degenerate view-aligned diagonal bounds) before calling `ZoomAndCenterRectangle`.
  - Reset `_isSectionBoxActive` and `_sectionBoxIssueId` on document attach/detach and record the requested `issue.Id` in `JumpToIssue` rather than reading `SelectedIssue` asynchronously later.

### B36 [Low] Revit Localization keys, narrow layout overlap, redundant attachment sync trigger, `ContextMenuStrip` disposal & `.NET` compatibility note
- **Files**:
  - `Revit/Presentation/RevitImageGalleryForm.cs:138`
  - `Revit/Presentation/RevitOneDriveChannelDialog.cs:182`
  - `Revit/Presentation/RevitIssueManagerControl.cs:1687-1691, 1978, 2022, 2035-2070, 2395, 2487-2505`
  - `Revit/BIMIssueManager.Revit.csproj` (note only — check host target!)
- **Fix**:
  - Fix `Loc.Get("Close")` -> `Loc.Get("Common.Close")` and `Loc.Get("Cancel")` -> `Loc.Get("Common.Cancel")`.
  - Localize `_sourceFilterCombo` items via `Loc.Source(...)`, localize `"issues"` inside `UpdateCountStatusLabel()`, invalidate `_issueCardList` and refresh `_connectBannerLabel` in `ApplyLocalizedTexts()`, display real `_lastSectionBoxRadiusMeters` / Fit mode in `ShowActionOverflowMenu()`, guard `_detailPriorityPill` visibility/truncation when narrow so it never overlaps `_detailIdLabel`, only schedule OneDrive sync push in `OpenIssueAttachmentsDialog()` when an attachment was actually added/removed, and dispose `_toolbarOverflowMenu`, `_quickOverflowMenu`, `_actionOverflowMenu`, `_statusChangeMenu` inside `Dispose(bool)`.
  - *Note on Revit 2025 vs 2026/2027*: Currently `Revit/BIMIssueManager.Revit.csproj` targets `net10.0-windows` (for Revit 2026.5+/2027). Leave `net10.0-windows` default as configured by `Build-Installer.ps1` unless multi-targeting for Revit 2025 (`net8.0-windows`) is also desired (avoid breaking `Build-Installer.ps1` `net10.0-windows` output path).

---

## Verification & Release Protocol (Run After Phase 6)

1. **Add Regression Tests** in `tests/BIMIssueManager.RegressionTests/`:
   - `B1`: `StorageRecovery` validates marker matching `CurrentSchemaVersion` (`v20`).
   - `B2`: Attachment preview opens ReadOnly temp copy + backup skips `~$*` / `Thumbs.db`.
   - `B3`: Concurrent `Loc` / `AppSettingsService` round-trip preserves `OneDriveSyncBindings`.
   - `B4`/`B5`: `AddImportedIssues` skips source-tombstoned Clash/ClashGroup items cleanly; `FormatUtc`/`SaveFilterView` preserve UTC and `DisplayOrder`.
   - `B7`/`B8`/`B9`/`B10`/`B12`/`B13`/`B14`: Tombstone push after pull watermark, `ReplaceImage` allocates new GUID without SHA conflict, deleted media & `DisplayOrder` sync, `KeepLocal` vs `MergeCommentsOnly`, field clearing (`Watchers`/CustomFields/`ViewpointReference`), tombstone metadata preservation, project-scoped `TeamDirectoryService`.
   - `B27`/`B28`/`B29`: Activity unread suppression on filter, >30 activity popover unread accuracy, `GetRecentTeamActivity` `CreatedBy` & `Updated` badge.
   - `B32`: `RevitCoordinateMath` / `TeamDirectoryService.IsCurrentUserAdmin` parity.

2. **Build & Run All Tests**:
   ```powershell
   dotnet build BIMIssueManager.AddIn.csproj -c Release --no-restore -p:NuGetAudit=false
   dotnet build Revit\BIMIssueManager.Revit.csproj -c Release --no-restore -p:NuGetAudit=false
   dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- pure
   dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- sqlite
   dotnet run --project tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -- files
   ```
   *(Note: `BoundaryTests.cs:171` `cmd.exe mklink /J` may fail in restricted non-elevated sandboxes; verify whether that is the only pre-existing environment failure and all new/other cases pass 100%.)*

3. **Update Knowledge Graph & Release `v3.2.13.0`**:
   - Run `graphify update .`
   - Bump `3.2.12.0` -> **`3.2.13.0`** in `BIMIssueManager.AddIn.csproj` and `Revit/BIMIssueManager.Revit.csproj` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`, `<InformationalVersion>`).
   - Add `v3.2.13.0` consolidated release highlights (EN + TH) in `Presentation/AboutForm.cs`.
   - Build **Unified Installer ONLY**:
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
     ```
   - Verify output exists: `installer\output\BIMIssueManager-Setup-3.2.13.0.exe`.
