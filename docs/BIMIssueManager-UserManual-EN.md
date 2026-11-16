# BIM Issue Manager — User Manual
### Complete Reference Guide for Autodesk Navisworks Manage 2027 (Version 2.2.0.0)

> **Title:** BIM Issue Manager — Complete User Manual (English Edition)  
> **Software Version:** 2.2.0.0 (SQLite Database Schema v16)  
> **Target Platform:** Autodesk Navisworks Manage 2027 (64-bit)  
> **Publication Edition:** November 2026 Release (`2026-11-16`)  

---

## Preface

Modern BIM coordination workflows often suffer from fragmented issue tracking spread across Navisworks viewpoints, static spreadsheets, and disconnected email threads. Valuable context—such as clash pairs, 3D surface pin locations, marked-up screenshots, reference drawings, and audit trails—is easily lost between design teams and subcontractors.

**BIM Issue Manager** brings end-to-end issue management natively inside **Autodesk Navisworks Manage 2027**. From Clash Detective discovery, 3D Pushpin placement, built-in image annotation, reference attachments, live analytics dashboards, and multi-page PDF reporting to safe team collaboration over Shared LAN storage or portable `.bimsync` delta packages, every coordination task lives in one cohesive workspace.

This manual is organized like a complete reference book for **BIM Coordinators**, **Clash Managers**, **Discipline Modelers**, and **Project Managers**.

---

## Table of Contents

- [Chapter 1: Introduction & System Requirements](#chapter-1-introduction--system-requirements)
- [Chapter 2: Installation & Getting Started](#chapter-2-installation--getting-started)
- [Chapter 3: Workspace & User Interface Tour](#chapter-3-workspace--user-interface-tour)
- [Chapter 4: Creating, Editing & Managing Issues](#chapter-4-creating-editing--managing-issues)
- [Chapter 5: 3D Viewpoints, 3D Pushpins & Clash Detective Integration](#chapter-5-3d-viewpoints-3d-pushpins--clash-detective-integration)
- [Chapter 6: Snapshots, Markup & Reference Attachments](#chapter-6-snapshots-markup--reference-attachments)
- [Chapter 7: Standardizing Team Data — Templates & Custom Fields](#chapter-7-standardizing-team-data--templates--custom-fields)
- [Chapter 8: Analytics Dashboard & Visual Report Builder](#chapter-8-analytics-dashboard--visual-report-builder)
- [Chapter 9: Team Collaboration, Sync (`.bimsync` / Shared LAN) & Backup/Restore](#chapter-9-team-collaboration-sync-bimsync--shared-lan--backuprestore)
- [Chapter 10: Application Settings & Display Preferences](#chapter-10-application-settings--display-preferences)
- [Appendix A: File Extensions & Storage Paths Reference](#appendix-a-file-extensions--storage-paths-reference)
- [Appendix B: Troubleshooting & FAQ](#appendix-b-troubleshooting--faq)
- [Appendix C: Glossary](#appendix-c-glossary)

---

## Chapter 1: Introduction & System Requirements

### 1.1 Key Capabilities Overview
1. **Native Navisworks DockPane:** Switches automatically between a full **Table** layout and an owner-drawn **Cards** layout when docked narrowly.
2. **Direct 3D Model Context:** Auto-saves Navisworks Viewpoints, renders interactive **3D Pushpins** directly in the viewport, and integrates bi-directionally with **Clash Detective** (Side A/B highlighting & Hide/Dim isolation).
3. **Flexible Project Extensibility:** Supports reusable **Issue Templates**, 5 dynamic **Custom Field** types, and per-issue **Reference Attachments** (`PDF`, `DWG`, `XLSX`, etc.).
4. **Executive Visibility:** Features an interactive GDI+ **Coordination Dashboard** with click-to-filter charts plus a dual-engine **Visual Report Builder** (WinForms Live Print Preview + Standalone HTML5/SVG for Browser Save-as-PDF).
5. **Safe Multi-User Collaboration:** Offers **Shared LAN Folder** storage (`.bimissues` next to the model) with cooperative `.bimlock` Read-Only protection alongside portable **`.bimsync` incremental delta packages** with a side-by-side Conflict Resolution UI.

### 1.2 System Requirements
- **Operating System:** Windows 10 or Windows 11 (64-bit)
- **Host Application:** Autodesk Navisworks Manage 2027 (64-bit)
- **Runtime:** .NET Framework 4.8 (built into Windows 10/11)
- **Permissions:** Administrator elevation during installation into Navisworks' `Plugins` folder

---

## Chapter 2: Installation & Getting Started

### 2.1 Installing via Setup (`BIMIssueManager-Setup-2.2.0.0.exe`)
1. Close all open instances of **Autodesk Navisworks Manage 2027**.
2. Double-click `BIMIssueManager-Setup-2.2.0.0.exe` (or `BIMIssueManager-Setup.exe`).
3. Approve the Windows UAC elevation prompt, verify the target Navisworks Manage 2027 installation folder, and proceed.
4. Setup deploys all required binaries (including `System.Data.SQLite.dll` and x64/x86 native interop libraries) into `Plugins\BIMIssueManager\` and registers the entry in Windows Installed Apps.

> **Command-Line Automation Flags (IT Deployment):**
> - `BIMIssueManager-Setup-2.2.0.0.exe --silent` — Quiet unattended install/upgrade
> - `BIMIssueManager-Setup-2.2.0.0.exe --uninstall` — Quiet uninstallation
> - `BIMIssueManager-Setup-2.2.0.0.exe --extract=<folder>` — Extract add-in payload only without installing

### 2.2 Launching the Add-In & Switching Languages
1. Launch Navisworks Manage 2027 and open a model document (`.nwf`, `.nwd`, or `.nwc`).
2. Navigate to the Ribbon tab **BIM Issue Manager** → **Issues** panel → click **BIM Issue Manager**.
3. The **BIM Issue Manager** DockPane appears and attaches automatically to the active document's SQLite database.
4. Click **`ไทย / EN`** in the top-right header bar at any time to toggle between **English** and **Thai** interfaces instantly without restarting Navisworks.

---

## Chapter 3: Workspace & User Interface Tour

The DockPane consists of six main vertical bands:

1. **Header Bar:**
   - **Left:** Active model name (or *"No document open"* when cleared).
   - **Right:** Clickable **Storage Badge** (shows `Local SQLite`, `Shared LAN (R/W)`, or red `READ-ONLY · <Owner>` and opens the Team Sync & Storage Hub when clicked) plus the **`ไทย / EN`** language toggle.
2. **Main Toolbar:**
   - **`+ New issue` (Split Button `▾`):** Click main button to pick a 3D pin location on the model first; click `▾` to open the form directly or instantiate from an Issue Template.
   - **`Import ▾`:** Import from Clash Detective (Batch), Saved Viewpoints (Batch), Excel (`.xlsx`), BCF (`.bcf`/`.bcfzip`), or `.bimsync`.
   - **`Export ▾`:** Export to Excel (`.xlsx`), BCF 2.1 (`.bcf`), Visual Report Builder (`PDF / Print / HTML`), or `.bimsync`.
   - **`Dashboard`:** Opens the interactive coordination analytics window.
   - **`Tools ▾`:** Sync with Clash Detective, Team Sync (`.bimsync`), Backup, Restore, Renumber issues, Manage issue templates, Custom fields, and Settings.
3. **Saved Filter Views Bar:**
   - Built-in quick views (`All`, `Open Critical`, `Overdue`, `Drafts`) alongside custom user-saved filter views created via **`+ Save View...`** (right-click custom views to delete).
4. **Search & Multi-Filter Bar:**
   - Live search box matching ID, title, description, level, location, and assignee, paired with a **`Refresh`** button (reloads database and refreshes lock state).
   - Multi-select filter pills: **`Status ▾`**, **`Priority ▾`**, **`Assignee ▾`**, **`Due ▾`**, **`Source ▾`**, **`Type ▾`**, **`Visibility ▾`**, and **`Watcher ▾`**.
   - **Filter Logic:** Selections *within* one filter combine with **OR**; selections *across different* filters combine with **AND**.
   - **`View ▾` Menu:** Controls Layout (`Auto`, `Table`, `Cards`), Sort column/direction, Table height (`Compact`/`Normal`/`Large`), Row density, and **3D Pushpins** options.
5. **Issue List (Table / Cards) & Batch Action Bar:**
   - Checkboxes allow multi-selection across both Table and Card layouts. Checking one or more items reveals the **Batch Action Bar** (`Batch Edit...`, `Publish Selected`, `Visual Report...`, `Delete Selected`).
6. **Details Inspector & Status Strip:**
   - Displays full metadata, clickable **`Status ▾`** and **`Priority ▾`** pills, action buttons (`Edit...`, `History...`, `Manage images...`, `Attachments...`, `Save/Update viewpoint`, `Go to viewpoint`, `Highlight clash`, `Isolate ▾`, `Set/Update pin`, `Delete`), **Root cause** selector, and **Comments** thread.
   - The bottom status strip reports total/filtered issue counts, connection/lock notices, and storage status.

---

## Chapter 4: Creating, Editing & Managing Issues

### 4.1 Creating Issues (`+ New issue`)
Three creation workflows are supported:
1. **Pick 3D Pin on Model (Default Click):**
   - Cursor enters 3D surface pick mode (Right-click or press `Esc` to cancel).
   - Clicking any 3D geometry opens `IssueEditorForm` pre-loaded with the captured camera Viewpoint, snapshot, and 3D pushpin coordinates.
2. **Open Form Directly:** Click the `▾` dropdown → **`Open form directly (without picking pin)`**.
3. **From Template:** Click `▾` → **`New from template`** → select a template to prefill Type, Subtype, Watchers, Root Cause, and relative Due Date.

### 4.2 Issue Editor Tabs (`IssueEditorForm`)
- **Tab 1 — Core Details:**
  - **Title *:** Required field.
  - **Type / Subtype:** Disciplines and sub-categories (editable or templated).
  - **Status / Priority:** `Open`, `In Progress`, `Resolved`, `Closed` and `Low`, `Normal`, `High`, `Critical`.
  - **Assignee & Watchers:** Enter comma/semicolon-separated names or click **`Pick...`** to select known team members.
  - **Start Date & Due Date:** Automatically validates that Start Date is not later than Due Date.
  - **Level, Location, Root Cause & Description.**
  - **`Save as Draft (unpublished)`:** Keeps personal WIP issues private (excluded from `.bimsync` team exports and optional in reports; draft pins can be hidden in 3D view).
  - Snapshot capture/annotation gallery and **Pending Attachments** list.
- **Tab 2 — Custom Fields:** Displays all active project custom fields defined by the coordinator.

### 4.3 Quick Updates, Comments & Audit History
- **Inline Grid Editing:** Modify Status, Priority, Assignee, Due Date, Level, and Location directly inside the table.
- **Quick Pills:** Click the Status or Priority pill inside the Details header to change values in one click.
- **Comment Thread:** Enter notes at the bottom of the Details panel and click **`Post`**. Comments store Windows author identity and UTC timestamp.
- **Audit History (`History...`):** Lists every `Created`, `Updated`, `Comment`, `ImageEdited`, `AttachmentAdded/Deleted`, and `Renumbered` event with before/after values.

### 4.4 Renumbering Issues (`Tools ▸ Renumber issues...`)
Sequential IDs (`ISSUE-001`, `ISSUE-002`, ...) never reuse deleted numbers while issues remain (the counter resets automatically to `1` only when all issues are deleted). Use **Tools ▾ → Renumber issues...** to cleanly re-sequence existing issues `1..N` by creation order while preserving GUIDs, snapshots, attachments, and viewpoints.

### 4.5 Batch Operations (`Batch Edit / Publish / Delete`)
Select multiple issues using the row/card checkboxes to:
- **`Batch Edit...`:** Toggle only the specific fields you want to overwrite across all checked issues inside a single atomic SQLite transaction.
- **`Publish Selected`:** Promote selected Draft issues to Published status.
- **`Delete Selected`:** Batch-remove checked issues along with their snapshots, attachments, and saved viewpoints.

---

## Chapter 5: 3D Viewpoints, 3D Pushpins & Clash Detective Integration

### 5.1 Viewpoint Synchronization
- New issues created inside a model automatically store a Navisworks Saved Viewpoint inside folder **`BIM Issue Manager`**, named `<ISSUE-0xx> · <Title>`.
- Click **`Go to viewpoint`** to restore the saved camera immediately.
- Reposition the camera and click **`Save viewpoint` / `Update viewpoint`** to update the linked viewpoint *in place*.

> **Important Reminder:** Saved Viewpoints are stored inside the Navisworks document itself. Always **Save your `.nwf` / `.nwd` model file** in Navisworks to keep newly created or updated viewpoints permanently.

### 5.2 Interactive 3D Pushpins
- **Setting / Updating Pins:** Select an issue and click **`Set pin`** to pick a 3D surface point, or click `▾` → **`Pin from selected items / view center`**.
- **3D Display Controls (`View ▾ → 3D pushpins`):**
  - Toggle **`Show 3D pushpins`**
  - Toggle **`Pick issue pins in 3D view`**: Click any rendered pushpin in the 3D viewport to select that issue immediately in the DockPane.
  - Toggle **`Hide draft issue pins`**
  - Set max render distance (`All`, `15 m`, `30 m`, `50 m`, `100 m`).

### 5.3 Clash Detective Integration
1. **Clash Result Context Menu:** Right-click a clash result inside Navisworks Clash Detective → create BIM Issue. Auto-populates `Clash Test: <Name>`, computes **Level** and **Grid Intersection** from the Active Grid System (with item-property fallback), captures a snapshot, and prevents duplicate imports.
2. **Batch Clash Import:** **`Import ▾ → From Clash Detective (Batch)...`** imports multiple clash results at once filtered by test and status.
3. **Batch Viewpoint Import:** **`Import ▾ → From Saved Viewpoints (Batch)...`** converts existing Navisworks Saved Viewpoints into tracked issues with snapshots.
4. **Visual Highlight & Isolate (`Highlight clash` / `Isolate ▾`):**
   - Highlights Side A and Side B items using configured colors.
   - Isolate modes: **`Hide other elements`** or **`Dim other elements`** (50%–95% transparent), plus **`Reset model appearance`**.
5. **Status Sync (`Tools ▾ → Sync with Clash Detective...`):** Synchronizes resolution statuses back and forth between BIM Issue Manager and Navisworks Clash Detective results.

---

## Chapter 6: Snapshots, Markup & Reference Attachments

### 6.1 Managing Multiple Images (`Manage images...`)
- Each issue supports multiple PNG snapshots. **Image #1** acts as the thumbnail/primary image across the DockPane, Excel exports, and visual reports.
- Reorder images **Up / Down** persistently, capture additional live views, or remove outdated screenshots.

### 6.2 Built-in Markup Canvas & Edit in Paint
- **Built-in Markup Editor:** Annotate directly onto existing snapshots using **Pen**, **Line**, **Arrow**, **Rectangle**, **Ellipse**, **Text**, and **Eraser** with configurable stroke color/width, Undo/Redo, and Clear. Saves atomically over the image and logs `ImageEdited` in History.
- **Edit in Paint:** Launches Windows Paint (`mspaint.exe`) with automatic file-change monitoring; saving in Paint updates the database snapshot and records history automatically.

### 6.3 Reference File Attachments (`Attachments...`)
- Attach engineering documents (`.pdf`, `.dwg`, `.xlsx`, `.docx`, images, etc.) up to **25 MB per file**.
- Supports queuing **Pending Attachments** before an issue is saved for the first time, exporting attachments to disk, and automatic cleanup upon issue deletion.
- Executable and script extensions (`.exe`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.js`, `.msi`, `.dll`, etc.) are blocked automatically for security.

---

## Chapter 7: Standardizing Team Data — Templates & Custom Fields

### 7.1 Issue Templates (`Tools ▾ → Manage issue templates...`)
- Includes starter templates plus full Create / Edit / Duplicate / Delete management.
- Supports **XML Import/Export** so BIM Managers can distribute standardized Type, Subtype, Watchers, Root Cause, and SLA due-date offsets across teams.

### 7.2 Custom Fields (`Tools ▾ → Custom fields...`)
- Define custom metadata schemas with 5 data types: **`Text`**, **`Number`**, **`Dropdown`**, **`Date`**, and **`Checkbox`**.
- Reorder active fields, share field definitions between models via XML, inspect changes in History (`CF:<FieldName>`), and exchange values seamlessly in Excel `CF:` columns and `.bimsync` packages.

---

## Chapter 8: Analytics Dashboard & Visual Report Builder

### 8.1 Coordination Dashboard (`Dashboard`)
- Visualizes either the currently filtered subset or all saved issues:
  - **KPI Cards:** Total Issues (with Clash / Viewpoint / Manual mix), Open %, In Progress %, Resolution Rate %, and Overdue & Urgent count.
  - **Interactive Charts:** Status Donut, Priority Breakdown, Top Root Causes, Assignee Workload, and Attention Queue / **Level Hotspots** tabs.
  - **Cross-Filtering:** Click any chart bar or source badge to filter the dashboard dynamically (click again to clear).

### 8.2 Visual Print & HTML/PDF Report Builder (`Export ▾ → Visual PDF / Print Report...`)
- **Organization Branding:** Configure **Project Name**, **Document Code**, **Prepared By**, and **Company Logo** (saved persistently in `settings.xml`).
- **Layout Options:** Select scope (`Filtered`, `Checked Selected`, `All`), template (`Detailed Issue Cards` or `Compact Summary Table`), orientation (`Portrait` / `Landscape`), and Draft/Attachment inclusion toggles.
- **Dual Output Modes:**
  1. **Built-in Live Print Preview:** Multi-page paginated WinForms preview (`Prev` / `Next` / `Fit Page`) with direct **`Print...`** support (physical printer or Microsoft Print to PDF).
  2. **Standalone HTML5 & Browser PDF:** **`Open in Browser (Save as PDF)...`** and **`Export .HTML...`** generate self-contained HTML5 reports with crisp vector SVG charts and embedded Base64 snapshots.

---

## Chapter 9: Team Collaboration, Sync (`.bimsync` / Shared LAN) & Backup/Restore

### 9.1 Selecting the Right Storage Mode
Open **Tools ▾ → Team Sync (.bimsync)...** or click the **Header Storage Badge**:

| Storage Mode | Best For | Advantages & Guidelines |
|---|---|---|
| **Local AppData + `.bimsync` (Recommended)** | Distributed teams, external subcontractors, OneDrive/Teams exchange | Maximum SQLite performance, offline-capable, zero risk of database file locks |
| **Shared LAN Folder Next to Model (`.bimissues`)** | Co-located office teams opening `.nwf`/`.nwd` on a local Windows/SMB file server | Shared live DB next to the model with automatic cooperative `.bimlock` Read-Only protection |
| **Custom Shared Folder** | Organizations centralizing BIM issue databases on a dedicated NAS/server path | Flexible server layout with guided migration (`CopyDatabaseTo`) from local DB |

> ⚠️ **Cloud Sync Warning:** Do **not** store live SQLite `issues.db` files directly inside **OneDrive, Google Drive, or Dropbox** synced folders. Background cloud synchronization can lock the database or create conflicted copies. Always use **Local AppData + `.bimsync`** for cloud-based collaboration.

### 9.2 Cooperative Writer Lock & Read-Only Mode
- In Shared LAN modes, the first user acquires write access (`Shared LAN (R/W)`) and maintains an active `issues.db.bimlock` file (with automatic 10-minute stale-lock expiration if a session terminates unexpectedly).
- Additional teammates—or users accessing an NTFS Read-Only share—automatically open in **Read-Only Mode** with a clear red indicator **`READ-ONLY · <Owner>`**:
  - **Allowed:** Browsing, filtering, 3D viewpoints/pushpins, Clash highlight/isolate, viewing attachments/images, Dashboard, Print/PDF Reports, and `.bimsync`/Excel/BCF Exports.
  - **Protected (Disabled):** Creating, editing, deleting, commenting, or importing data.
- Once the lock holder closes the model or Navisworks, teammates simply click **Refresh** (or **`Refresh / Acquire Write Lock`** in Team Sync Hub) to unlock write access immediately. Administrators can also use **`Force Take Over Lock...`** if needed.

### 9.3 Exporting & Merging `.bimsync` Packages
**Exporting (`Export .bimsync...`):**
1. Choose scope: **Incremental Delta** (changes since last Export Watermark), **Current Filtered Subset**, or **All Published Issues** (private Drafts are always excluded).
2. Choose whether to include PNG snapshots, reference attachments, and deleted issue tombstones, inspect the live `sync-manifest.xml` summary, and save `.bimsync`.

**Importing & Resolving Conflicts (`Import .bimsync package...`):**
1. The analyzer matches models across machines by `ModelKeyHash` or model filename and groups changes in **Review & Merge (`SyncMergePreviewForm`)**:
   - **New:** Brand-new incoming issues **automatically receive the next sequential `ISSUE-xxx`** on the destination database (preventing duplicate ID collisions while recording the source ID in History).
   - **Updated (Fast-Forward):** Clean updates where the local copy was not modified since the previous sync watermark.
   - **Conflict:** Issues modified on both machines—inspect the **Side-by-Side Diff** table and choose **Use Incoming**, **Keep Local**, or **Merge Comments & Files Only** (individually or via bulk buttons).
   - **Deleted Tombstone:** Notifies you when an issue was deleted remotely (*Skip* by default until explicitly checked).
2. **Append-Only Guarantee:** Comments, snapshots, and attachments are always merged additively without erasing existing local records.

### 9.4 Excel (`.xlsx`), BCF 2.1 & Full Backup (`.bimbackup`)
- **Excel (`.xlsx`):** Export filtered issues with primary thumbnails using either **Place in cell** (Microsoft 365 rich values) or **Floating picture in cell** (legacy Excel). Import validates rows in a preview dialog before committing.
- **BCF 2.1:** Bi-directional `.bcf` / `.bcfzip` topic exchange with camera viewpoints, snapshots, and GUID deduplication.
- **Backup & Restore (`Tools ▸ Backup... / Restore...`):** Archives the SQLite database plus all images and attachments into `.bimbackup`, validating model identity and schema integrity before creating an automatic pre-restore safety backup.

---

## Chapter 10: Application Settings & Display Preferences

Access **Tools ▾ → Settings...** (`SettingsForm`):
1. **Language & Date Tab:** Choose UI language (**English** / **ภาษาไทย**) and date format (**Gregorian CE 2026** or **Buddhist Era BE 2569**) with live preview.
2. **Clash & Pushpins Tab:** Customize Clash Side A & Side B highlight colors, choose default Isolate behavior (**Hide others** or **Dim others %**), toggle startup 3D Pushpin visibility, and set default maximum render distance.

> **Compatibility Note:** Underlying database enums, BCF topics, and Excel column headers remain standardized in English so multilingual teams can collaborate on the same datasets seamlessly.

---

## Appendix A: File Extensions & Storage Paths Reference

| Extension / Folder | Description |
|---|---|
| `issues.db` | Model SQLite database (Schema v16) |
| `attachments\images\` & `files\` | PNG snapshots and reference file attachments stored alongside `issues.db` |
| `issues.db.bimlock` | Cooperative writer lock metadata file for Shared LAN storage |
| `*.bimsync` | Portable compressed delta package (`sync-manifest.xml` + media/attachments) |
| `*.bimbackup` | Full per-model disaster-recovery archive (DB + snapshots + attachments) |
| `%LocalAppData%\BIMIssueManager\settings.xml` | Per-user preferences, report branding, and storage mode configuration |
| `%LocalAppData%\BIMIssueManager\<sha256>\` | Default local SQLite directory keyed by SHA-256 of normalized model path |
| `<ModelDir>\<ModelName>.bimissues\` | Sibling Shared LAN database folder located next to the Navisworks model |

---

## Appendix B: Troubleshooting & FAQ

- **Q: Why are Create, Edit, Delete, and Import buttons disabled alongside a red `READ-ONLY` badge?**
  - **A:** Another teammate holds the active Shared LAN `.bimlock` write lock, or your Windows NTFS permissions on the shared folder are Read-Only. Have them close the model/Navisworks and click **Refresh**, or open **Team Sync** to check lock ownership / force take over if a session crashed.
- **Q: Why didn't my new Saved Viewpoints persist after reopening Navisworks?**
  - **A:** Saved Viewpoints reside inside the Navisworks `.nwf`/`.nwd` file. Save the document in Navisworks after creating or updating viewpoints.
- **Q: Why did an imported `.bimsync` issue get assigned a higher `ISSUE-xxx` number?**
  - **A:** By design, new incoming issues auto-increment from your local database's highest `ISSUE-xxx` sequence so IDs never collide with issues created locally on your machine. Identity matching uses the underlying GUID, and the original remote ID is recorded in History.
- **Q: The BIM Issue Manager Ribbon tab does not appear in Navisworks.**
  - **A:** Confirm Autodesk Navisworks Manage 2027 (64-bit) is installed, verify files exist under `C:\Program Files\Autodesk\Navisworks Manage 2027\Plugins\BIMIssueManager\`, and restart Navisworks.

---

## Appendix C: Glossary

- **BIM Issue:** A tracked coordination defect, RFI, or design comment tied to model geometry and accountability metadata.
- **3D Pushpin:** A spatial 3D marker rendered at recorded world coordinates in the Navisworks viewport.
- **Tombstone:** A lightweight deletion record stored in `DeletedIssueTombstones` (Schema v16) so deletions can be reviewed when syncing via `.bimsync`.
- **Watermark (`SyncHistoryLog`):** The UTC timestamp of the latest sync exchange used to compute incremental deltas.
- **Append-Only Merge:** A merge strategy that adds incoming comments, snapshots, and attachments without ever deleting existing local entries.
