# Desktop Modal Dialogs Blueprint (`design-system/desktop/hosts/dialogs.md`)

> Inherits all tokens and rules from [MASTER.md](../MASTER.md) and [components.md](../components.md).
> Governs shared dialogs under `Presentation/` and Revit-specific dialogs under `Revit/Presentation/`.

---

## 1. Standard Modal Form Structure

Every modal dialog (`Form`) in Navisworks and Revit MUST follow this 4-band blueprint:

1. **Form Chrome & Initialization:**
   - Call `UiTheme.ApplyForm(this)` (`BackColor = Canvas` `#EEF2F7`, `Font = BodyFont`, embedded `"B"` application icon).
   - Bind WinForms `DataSource` ComboBoxes (Status, Priority, Category, Assignee) **inside or after `OnLoad`** so initial values are not reset on handle creation.
2. **Header Band (`Surface` `#FFFFFF` + `1px` `Line` bottom border):**
   - Dialog Heading (`HeadingFont` `14pt Bold` or `TitleFont` `10.5pt Bold`, `Ink`) + 1-line subtitle / context line (e.g. `ISSUE-042 · Source: Clash` in `SmallFont`, `Ink2`).
3. **Structured Content Cards (`Surface` `#FFFFFF`, `1px` `Line` border):**
   - Form fields pair an uppercase `MicroBoldFont` caption (`UiTheme.CreateFieldCaption`, `Ink3`, `UseMnemonic = false`) immediately above each `StyleInput` control (`TextBox`, `ComboBox`, `DateTimePicker`).
   - Arrange narrow pairs side-by-side in 2 columns (`Status` + `Priority`, `Assignee` + `Due Date`, `Level` + `Location`), keeping full-width rows for `Title`, `Description`, `Watchers`, and media lists.
   - Picker helpers (`TeamDirectoryPickerHelper` for Assignee/Watchers, Multi-select filter popups): `Select all` / `Clear` aligned left, `Apply` / `Cancel` aligned right.
4. **Standard Footer (`Canvas` / `SurfaceAlt` + top `1px` `Line` divider):**
   - Left: Optional inline status/hint (`UiTheme.CreateHintLabel`, `SmallFont`, `Ink3`).
   - Right: `Cancel` (`StyleActionButton`) left of Primary commit CTA (`StylePrimaryButton`: `Save`, `Create Issue & Sync`, `Apply`, `Export`).
   - Call `UiTheme.AlignButtonRow(...)` so **all footer buttons share uniform `30px` height**.

---

## 2. Non-Negotiable Behavioral Rules Across All Dialogs

- **Cancel Rollback Guarantee:** Clicking `Cancel` or closing (`×` / `Esc`) MUST discard all staged draft mutations, temporary images/attachments, and uncommitted selection edits without mutating SQLite, `.bimsync`, or session state.
- **Tab Control & Dense Forms (`SettingsForm`, `SyncHubForm`, `MeetingPackForm`):** Use crisp white card groups over `Canvas` `#EEF2F7`, pairing every button (`Pick`, `Manage Team`, `Test Connection`, `Inspect Conflicts`) with EN/TH Rich Tooltips and checking EN/TH widths for zero truncation.
- **Image Review & Drawing (`IssueImagesForm`, `BeforeAfterImageCompareForm`, `IssueImageDrawingForm`, `RevitImageGalleryForm`):** Mark primary/Before/After badges with pill labels (`Primary`, `Before`, `After` — never color alone), place zoom/wipe controls in `26–30px` neutral bars, and dispose temporary GDI+ bitmaps cleanly on close.

---

## 3. Dialog Inventory Reference

| Scope | Key Dialogs |
| :--- | :--- |
| **Shared (Navisworks + Revit)** | `IssueEditorForm`, `SettingsForm`, `SyncHubForm`, `TeamActivityForm`, `DashboardForm`, `DesktopSignInForm`, `SyncMergePreviewForm`, `BeforeAfterImageCompareForm`, `TemplateManagerForm`, `BatchEditForm`, `ReportBuilderForm`, `MeetingPackForm`, `MeetingPresenterForm`, `AboutForm`, `CustomFieldsManagerForm`, `TeamDirectoryManagerForm` |
| **Navisworks-Specific** | `BatchClashImportForm`, `BatchViewpointImportForm`, `AutoVerifyClashForm`, `ClashAutoAssignRulesForm`, `ClashSyncForm`, `ExcelImageExportOptionsForm`, `IssueExcelImportPreviewForm`, `BcfImportPreviewForm`, `IssueImageDrawingForm`, `IssueImagesForm`, `SaveFilterViewForm` |
| **Revit-Specific** | `RevitNewIssueForm`, `RevitCloudSyncDialog`, `RevitImageGalleryForm`, `RevitOneDriveChannelDialog` |
