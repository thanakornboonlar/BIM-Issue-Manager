using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.SQLite;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Displays plugin version, author/contact details, live storage environment
    /// diagnostics, release highlights, and quick links to documentation.
    /// </summary>
    internal sealed class AboutForm : Form
    {
        private const string DeveloperLine = "Developed by Best Ball";
        private const string DeveloperEmail = "thanakorn.boonlar@gmail.com";

        private readonly IssueDatabase _database;
        private readonly string _appVersion;
        private readonly string _sqliteVersion;
        private readonly string _installDirectory;
        private readonly string _hostLine;
        private readonly string _storageSummary;
        private readonly Color _storageColor;
        private readonly string _databasePathDisplay;

        public AboutForm(IssueDatabase database)
        {
            _database = database;

            var asm = typeof(AboutForm).Assembly;
            _appVersion = ResolveAssemblyVersion(asm);
            _sqliteVersion = ResolveAssemblyVersion(typeof(SQLiteConnection).Assembly);
            _installDirectory = Path.GetDirectoryName(asm.Location) ?? AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
            _hostLine = string.Format(
                "Autodesk Navisworks Manage 2027 · .NET Framework 4.8 ({0})",
                Environment.Is64BitProcess ? "x64" : "x86");

            ResolveStorageInfo(_database, out _storageSummary, out _storageColor, out _databasePathDisplay);

            Text = Loc.Text("About BIM Issue Manager", "เกี่ยวกับ BIM Issue Manager");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Size = new Size(585, 595);
            UiTheme.ApplyForm(this);

            BuildLayout();
        }

        private void BuildLayout()
        {
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };

            var closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.OK
            };
            UiTheme.StylePrimaryButton(closeButton);
            closeButton.MinimumSize = new Size(84, 30);
            closeButton.Margin = new Padding(0);
            UiTheme.AlignButtonRow(closeButton);

            var rightFooter = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            rightFooter.Controls.Add(closeButton);

            footer.Controls.Add(rightFooter);

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 12, 14, 10),
                BackColor = UiTheme.Canvas
            };

            var stack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Canvas
            };
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 144));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            stack.Controls.Add(BuildHeroCard(), 0, 0);
            stack.Controls.Add(BuildEnvironmentCard(), 0, 1);
            stack.Controls.Add(BuildReleaseNotesCard(), 0, 2);
            stack.Controls.Add(BuildDocumentationBar(), 0, 3);

            body.Controls.Add(stack);
            Controls.Add(body);
            Controls.Add(footer);
            AcceptButton = closeButton;
            CancelButton = closeButton;
        }

        private Control BuildHeroCard()
        {
            var hero = CreateCardPanel();
            hero.Dock = DockStyle.Fill;
            hero.Padding = new Padding(14, 12, 14, 10);

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var logoBox = new PictureBox
            {
                Size = new Size(48, 48),
                SizeMode = PictureBoxSizeMode.Zoom,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 4, 0, 0),
                Image = LoadEmbeddedLogo()
            };
            grid.Controls.Add(logoBox, 0, 0);

            var textTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Surface
            };
            textTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            textTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            textTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            textTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var titleRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            titleRow.Controls.Add(new Label
            {
                Text = "BIM Issue Manager",
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 8, 0)
            });
            titleRow.Controls.Add(new Label
            {
                Text = "v" + _appVersion,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                BackColor = UiTheme.BrandSoft,
                AutoSize = true,
                UseMnemonic = false,
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(0, 4, 0, 0)
            });

            textTable.Controls.Add(titleRow, 0, 0);
            textTable.Controls.Add(new Label
            {
                Text = Loc.Text(
                    "BIM coordination, Clash integration, 3D Pushpins & Sync add-in for Autodesk Navisworks Manage 2027",
                    "ปลั๊กอินบริหารประเด็นงาน BIM, Clash Coordination, Viewpoints และ Sync สำหรับ Autodesk Navisworks Manage 2027"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                UseMnemonic = false
            }, 0, 1);
            textTable.Controls.Add(new Label
            {
                Text = DeveloperLine,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomLeft,
                UseMnemonic = false
            }, 0, 2);

            var emailLink = new LinkLabel
            {
                Text = "Email : " + DeveloperEmail,
                Font = UiTheme.SmallFont,
                LinkColor = UiTheme.Brand,
                ActiveLinkColor = UiTheme.BrandDark,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            emailLink.LinkClicked += (s, e) => OpenEmailOrCopy();
            textTable.Controls.Add(emailLink, 0, 3);

            grid.Controls.Add(textTable, 1, 0);
            hero.Controls.Add(grid);
            return hero;
        }

        private Control BuildEnvironmentCard()
        {
            var env = CreateCardPanel();
            env.Dock = DockStyle.Fill;
            env.Padding = new Padding(14, 10, 14, 10);

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                BackColor = UiTheme.Surface
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            for (int i = 0; i < 4; i++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
            }

            var caption = new Label
            {
                Text = Loc.Text("SYSTEM & ACTIVE ENVIRONMENT", "ข้อมูลระบบและฐานข้อมูลปัจจุบัน"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Dock = DockStyle.Fill,
                UseMnemonic = false
            };
            grid.Controls.Add(caption, 0, 0);
            grid.SetColumnSpan(caption, 2);

            AddEnvRow(grid, 1, Loc.Text("Host / Runtime:", "แพลตฟอร์ม:"), _hostLine, UiTheme.Ink);
            AddEnvRow(
                grid,
                2,
                "SQLite & Schema:",
                string.Format("System.Data.SQLite {0} · Schema v{1}", _sqliteVersion, IssueDatabase.CurrentSchemaVersion),
                UiTheme.Ink);
            AddEnvRow(grid, 3, Loc.Text("Storage / Access:", "โหมดจัดเก็บ / สิทธิ์:"), _storageSummary, _storageColor);
            AddEnvRow(grid, 4, Loc.Text("Database Path:", "ไฟล์ฐานข้อมูล:"), _databasePathDisplay, UiTheme.Ink2);

            env.Controls.Add(grid);
            return env;
        }

        private Control BuildReleaseNotesCard()
        {
            var notes = CreateCardPanel();
            notes.Dock = DockStyle.Fill;
            notes.Padding = new Padding(14, 10, 14, 10);

            var topLabel = new Label
            {
                Text = Loc.TextFormat("WHAT'S NEW (v{0})", "ฟีเจอร์เด่นและอัปเดตล่าสุด (v{0})", _appVersion),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Dock = DockStyle.Top,
                Height = 24,
                UseMnemonic = false
            };

            var notesBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                Dock = DockStyle.Fill,
                Text = BuildHighlightsText()
            };

            notes.Controls.Add(notesBox);
            notes.Controls.Add(topLabel);
            return notes;
        }

        private Control BuildDocumentationBar()
        {
            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Canvas,
                Margin = new Padding(0, 4, 0, 0)
            };

            var thManualButton = new Button { Text = Loc.Text("User Manual (TH PDF)", "เปิดคู่มือการใช้งาน (ไทย PDF)") };
            UiTheme.StyleActionButton(thManualButton);
            thManualButton.Margin = new Padding(0, 2, 6, 0);
            thManualButton.Click += (s, e) => OpenPackagedDocument(
                Path.Combine("docs", "BIMIssueManager-UserManual-TH.pdf"),
                Loc.Text("Thai User Manual (PDF)", "คู่มือการใช้งานภาษาไทย (PDF)"));

            var enManualButton = new Button { Text = Loc.Text("User Manual (EN PDF)", "คู่มือภาษาอังกฤษ (EN PDF)") };
            UiTheme.StyleActionButton(enManualButton);
            enManualButton.Margin = new Padding(0, 2, 6, 0);
            enManualButton.Click += (s, e) => OpenPackagedDocument(
                Path.Combine("docs", "BIMIssueManager-UserManual-EN.pdf"),
                Loc.Text("English User Manual (PDF)", "คู่มือการใช้งานภาษาอังกฤษ (PDF)"));

            var changelogButton = new Button { Text = Loc.Text("Release Notes (Changelog)", "ประวัติเวอร์ชัน (Changelog)") };
            UiTheme.StyleActionButton(changelogButton);
            changelogButton.Margin = new Padding(0, 2, 0, 0);
            changelogButton.Click += (s, e) => OpenChangelogViewer();

            UiTheme.AlignButtonRow(thManualButton, enManualButton, changelogButton);
            bar.Controls.Add(thManualButton);
            bar.Controls.Add(enManualButton);
            bar.Controls.Add(changelogButton);
            return bar;
        }

        private static Panel CreateCardPanel()
        {
            var panel = new Panel
            {
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 8)
            };
            panel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        Math.Max(0, panel.ClientSize.Width - 1),
                        Math.Max(0, panel.ClientSize.Height - 1));
                }
            };
            return panel;
        }

        private static void AddEnvRow(TableLayoutPanel grid, int row, string key, string value, Color valueColor)
        {
            grid.Controls.Add(
                new Label
                {
                    Text = key,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink2,
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft,
                    UseMnemonic = false
                },
                0,
                row);
            grid.Controls.Add(
                new Label
                {
                    Text = value,
                    Font = UiTheme.SmallFont,
                    ForeColor = valueColor,
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft,
                    AutoEllipsis = true,
                    UseMnemonic = false
                },
                1,
                row);
        }

        private static Image LoadEmbeddedLogo()
        {
            try
            {
                var asm = typeof(AboutForm).Assembly;
                using (var stream = asm.GetManifestResourceStream("BIMIssueManager.AddIn.Resources.RibbonLogo48.png"))
                {
                    if (stream != null)
                    {
                        return Image.FromStream(stream);
                    }
                }
            }
            catch (ArgumentException) { }
            catch (IOException) { }

            var icon = UiTheme.GetAppIcon();
            return icon == null ? null : icon.ToBitmap();
        }

        private static string ResolveAssemblyVersion(Assembly assembly)
        {
            if (assembly == null)
            {
                return "0.0.0.0";
            }

            var fileVersionAttr = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();
            if (fileVersionAttr != null && !string.IsNullOrWhiteSpace(fileVersionAttr.Version))
            {
                return fileVersionAttr.Version.Trim();
            }

            var version = assembly.GetName().Version;
            return version == null ? "0.0.0.0" : version.ToString();
        }

        private static void ResolveStorageInfo(
            IssueDatabase database,
            out string storageSummary,
            out Color storageColor,
            out string databasePath)
        {
            if (database == null)
            {
                storageSummary = Loc.Text("No active model database loaded", "ยังไม่ได้เชื่อมต่อฐานข้อมูลโมเดล");
                storageColor = UiTheme.Ink3;
                databasePath = "—";
                return;
            }

            string modeName;
            switch (database.EffectiveStorageMode)
            {
                case DatabaseStorageMode.SharedSiblingFolder:
                    modeName = Loc.Text("Shared LAN Folder", "Shared LAN Folder (ข้างไฟล์โมเดล)");
                    break;
                case DatabaseStorageMode.CustomSharedFolder:
                    modeName = Loc.Text("Custom Shared Folder", "Custom Shared Folder");
                    break;
                default:
                    modeName = Loc.Text("Local SQLite", "ฐานข้อมูลในเครื่อง (Local)");
                    break;
            }

            if (database.IsReadOnly)
            {
                var owner = string.IsNullOrWhiteSpace(database.LockOwnerDisplay)
                    ? Loc.Text("Read-Only", "อ่านอย่างเดียว")
                    : Loc.TextFormat("Read-Only ({0})", "อ่านอย่างเดียว ({0})", database.LockOwnerDisplay);
                storageSummary = modeName + " · " + owner;
                storageColor = UiTheme.Danger;
            }
            else
            {
                storageSummary = modeName + " · " + Loc.Text("Writable", "แก้ไขได้ (Writable)");
                storageColor = UiTheme.Success;
            }

            databasePath = string.IsNullOrWhiteSpace(database.DatabasePath) ? "—" : database.DatabasePath;
        }

        private string BuildHighlightsText()
        {
            return Loc.Text(
                "• v4.1.0.2: Cross-System Deduplication, Dead-Code Cleanup & Modular Code Splits — Standardized attachment size limits at 25 MB across Web Portal and Desktop (centralizing MAX_IMAGE_BYTES, MAX_ATTACHMENT_BYTES, and BLOCKED_ATTACHMENT_EXTENSIONS in cloud-sync-shared.ts and linking CloudSyncClient.MaxDirectMediaDownloadBytes to IssueAttachmentService.MaxAttachmentSizeBytes); unified Navisworks/Revit custom-field control reading & numeric validation in CustomFieldControlHelper (fixing Revit unchecked Checkbox saving 'false' instead of empty); stopped redundant writes to unread relational Cloud tables (keeping SQL tables intact) and removed dead lib files (gas-import.ts, room-csv-export.ts, cloud-issues-relational.ts) plus unused v3.x pull/watermark helpers (ProcessPulledPackageFile, CloudPullWatermarkTracker, ResolvePackageBytes) while preserving v3.x quarantine recovery; and split IssueDatabase (.Media/.Sync), IssueManagerControl (.Sync/.ImportExport), and TrackAViewport bounds helpers (viewport-bounds.ts) for safer maintenance.\r\n"
                + "• v4.1.0.1: Security, Sync Integrity & Stability Audit Hardening — Fixed Cloud-Direct attachment downloads (aligned files/ path + extension suffix), blocked display-name collision RBAC spoofing and stale-status closedBy/closedAtUtc overwrites, locked down Supabase raw snapshot/relational RLS with revision-only Realtime signals (Migration 017) + admin-only /api/cloud-sync/pull, synced project_members.is_suspended on global suspend, enforced real R2 object contentLength caps with streaming media proxy, and preserved IndexedDB outbox edits on HTTP 401; prevented Desktop Cloud Sync infinite tombstone crash loops after 403 delete quarantine, eliminated snapshot-pull vs. UI-edit races under a single outer SQLite write lock, propagated cleared custom fields/pins/camera/element refs, wired QuarantinedCloudMutations into Retry Quarantined while removing dead v3.x Cloud package methods, hardened media download origin checks (IsSamePortalOrigin), and added 3-way scalar settings.xml merging (stopping Navisworks/Revit 10s overwrites); aligned Navisworks Images/Comments/Attachments RBAC with Revit, preserved hidden custom fields + Number validation in RevitNewIssueForm, fixed Backup/Restore disposed-control crashes, cached empty Revit card thumbnails, hardened uninstaller delete retries, and fixed CI diff check + repo hygiene.\r\n"
                + "• v4.1.0.0: Cloud-Direct Sync Hardening (SQLite Schema v24), Durable Web Outbox, Backup Sync Recovery & Automated CI — Hardened Desktop/Cloud sync with project/building-scoped Pending/InFlight transactional outbox (MutationVersion + AsyncLocal suppression), separate LastPushedRevision vs LastAppliedRevision cursors, cross-building switch auto-upload guard, CustomFields admin protection, chunked batch upload (200 issues / 8 MB) with server batchId idempotency & bounded R2 checks, HTTP 403 QuarantinedCloudMutations recovery queue, persistent PendingMediaDownloads retry queue, streaming SHA-256 + delta-only media presign, and pending-issue comment/media hydration; sanitized restored & cloned SQLite databases by resetting CloudSyncState revisions and clearing stale outbox/quarantine/media queues while preserving binding origin for cross-building safety; upgraded Web Portal with safe IFC model deletion (HTTP verification + grid/3D rollback on failure), durable IndexedDB pending edit outbox (topbar queue pill, retry button, reconnect replay & beforeunload guard), Admin-only Closed issue visibility, and 4-sided 3D CAD grid datum with dimensions; and added GitHub Actions CI, cross-repo version/schema parity tests, Verify-All.ps1, and modular partial splits (IssueDatabase.CloudSync.cs, IssueManagerControl.BackupRestore.cs).\r\n"
                + "• v4.0.1.0: Revit Dockable Pane Overhaul (+ New | ▾ Split-Button, 2-Row Responsive Header & Full Issue Editor Parity) + Unified Desktop Design System — Replaced Revit's overlapping header with a non-overlapping 2-Row Split Header (DockHeaderLayoutMath + PillLabel.NaturalWidth, compact account initials below 340px, and Tip.Revit.DocName); unified issue creation under a Navisworks-parity '+ New | ▾' Split-Button supporting Smart 1-Click, Pick 3D Pin on surface, From Selection, Direct Form, and Shared Templates (IssueTemplateService + TemplateManagerForm); upgraded RevitNewIssueForm (Option A) with Status (RBAC), cascading Type/Subtype, Root Cause, Start/Due Dates, Custom Fields tab, multi-photo + IssueImageDrawingForm Markup, Reference Attachments with Cancel rollback, IssueDraftStore auto-save recovery, and Common.Cancel fix; and codified design-system/desktop/ across Navisworks & Revit.\r\n"
                + "• v4.0.0.1: Navisworks Cloud-Direct Status Bar Fix, Revit Manual Badge & Legacy Conflict Cleanup — Fixed the Navisworks bottom status bar sync badge (_statusSyncLabel) to show live Cloud-Direct status (Cloud · target · rev #N / Offline pending / Error / Manual) with bilingual Rich Hover Tooltips instead of an inactive OneDrive 'Offline' badge; added explicit 'Cloud · Manual' status badge in Revit; and automatically cleared obsolete v3.x retained .bimsync conflict files once Cloud-Direct sync state is active.\r\n"
                + "• v4.0.0.0: Cloud-Direct API & SQLite Schema v22 Read/Offline Cache + Outbox — Replaced Cloud .bimsync package polling with direct field-level REST endpoints (/api/cloud-sync/snapshot, /api/cloud-sync/mutate, /api/cloud-sync/media-presign) backed by Supabase CAS + Realtime and content-addressed Cloudflare R2 storage (eliminating package replay conflicts across Navisworks, Revit, and Web Portal); added SQLite Schema v22 CloudSyncState + PendingCloudMutations transactional outbox for instant online pushes (800ms debounce / 10s poll) and automatic offline queueing; and preserved local unpublished drafts, RevitUniqueId bindings, and Navisworks .nwf ViewpointReference links while keeping manual .bimsync and OneDrive intact.\r\n"
                + "• v3.11.0.5: Desktop Navisworks/Revit Parity, RBAC Governance, Archive Hardening & Installer Isolation (Wave 4) — Enforced Navisworks metadata, inline-grid, Quick Priority pill, Batch Edit, and Batch Publish RBAC permissions using shared RevitCoordinateMath rules (preventing Watcher Assignee self-escalation and unauthorized draft publishing) plus Cloud Viewer Pull-Only guards across both Navisworks and Revit; synced Revit _bridge.ActiveCoordinateMode on Cloud Sync connect/pull, added Revit Draft badge pill + Publish / Edit / Delete actions and right-click context menu with bilingual EN/TH Rich Hover Tooltips, and hardened Revit DocumentClosed / DocumentSaved / DocumentSavedAs lifecycle plus ExternalEvent/Pushpin exception-safe draining; bounded .bimsync and .xlsx ZIP stream decompression against ZIP bombs and sanitized XML 1.0 control characters in Excel export; prevented batch clash/viewpoint import DoEvents re-entrancy and added transient retry for SQLite .operation file locks; prioritized RevitUniqueId before integer ElementId fallback across host & linked Revit models; and passed --no-revit to Navisworks ARP UninstallString so uninstalling Navisworks keeps Revit add-ins intact.\r\n"
                + "• v3.11.0.4: Web Portal Stability, 3D Memory & WebGL Recovery, Draft Isolation & Sync Coalescing (Wave 3) — Hardened optimistic edit eviction via timeline-ID inclusion and canonicalDisplayIds adoption across clock skew; protected shared 3D highlight/ghost materials while disposing model groups, measure lines, grids, and textures plus added WebGL context-loss/restore recovery UI and O(1) IFC element streaming with automatic scene anchor reset; fixed dispatchViewportCommand stale closure in BuildingWorkspaceProvider; enforced unpublished draft isolation across /api/issues, PortalProvider, Reports, and Team Notifications; preserved all editable metadata inside mergeQueuedIssueMetadata with getIssueForEdit media/comment parity; and synchronized closedBy/closedAtUtc timestamps across quick-status transitions and concurrent merges.\r\n"
                + "• v3.11.0.3: Cloud Sync Security, Anti-Freeze, DPAPI Token Encryption & Merge Parity (Wave 2) — Required upload receipts, archive size bounds (64 MB max archive / bounded stream decompression against ZIP bombs), immutable archive-* R2 promotion, and no-overwrite package inserts across /api/cloud-sync/{presign,push,web-push}; fixed case-insensitive timeline ID merge & payload tampering checks in RBAC/snapshot merge; fail-closed getSnapshotStateForRbac & Auth Admin account-suspension checks; restored DueDate/IssueType R1 presence parity; encrypted CloudSyncBinding tokens at rest via Windows DPAPI + enforced HTTPS/localhost endpoints in CloudSyncClient & DesktopAuthClient; tracked monotonic local mutation sequences across in-flight Cloud/OneDrive pushes; allowed backward pull-watermark rewind during quarantine retry; and added immediate Dispose cancellation plus Revit cross-document sync guards.\r\n"
                + "• v3.11.0.2: Security & RLS Hardening, R7 RBAC Fix, Revit Runtime Guard & Web Portal Edit/Preset Parity — Hardened Supabase RLS (Migration 016) to isolate project tables, restore Super Admin access, block globally suspended accounts, revoke desktop tokens on global suspend, and restrict project deletion to Super Admins; tightened Web R7 identity & displayName spoofing protection (exact assignee tokens & bracketed discipline watchers); enforced strict HTTPS/same-origin verificationUrl checks in DesktopSignInForm; added dynamic .NET 8/10 SDK path resolution & installer runtime compatibility guard for Revit 2025–2027; and added Web Edit Issue modal, 3D Pushpin Settings, Free Orbit parity, and Desktop-matching Type/Subtype PresetComboBox.\r\n"
                + "• v3.11.0.1: Non-Blocking Async Cloud Sync, Revit Modal Owner Fix & Cloud Picker Polish — Moved CloudSyncClient.Ping and CloudSyncCoordinator.SyncNow onto background Task.Run threads across Revit (RevitCloudSyncDialog, RevitIssueManagerControl) and Navisworks (SyncHubForm) with CancellationToken support so Connect & Sync, Sync Now, and Cancel/X stay responsive; resolved Revit WPF DockablePane modal owner via Process.MainWindowHandle; fixed literal '&&' rendering in Cloud Picker labels; and fixed Web 3D Highlight/Isolate matching, Whole Building Section Box, compact Model Pills/HUD/Header, unified Member Drawer, and mobile Issue List scroll.\r\n"
                + "• v3.11.0.0: Navisworks-Style Web 3D Orbit & Smooth Scroll Zoom — Upgraded Web 3D navigation with True Off-Axis Pivot Constrained Orbit (zero camera jump, cursor-first pivot), Select/Orbit/Pan toolbar toggle, sub-millisecond AABB depth-aware scroll zoom (~24%/notch), and 60fps smooth zoom glide (keeping Orbit/Pan crisp 1:1).\r\n"
                + "• v3.11.0.0: Web Clash-to-Issue & Viewpoint Parity — Synced Clash Auto-Assign Rules to Web Clash Creation, added Batch Clash Create Pre-fill Modal and HTML5 Canvas Before-Snapshot Image Markup Editor, applied CameraPose.SectionBox fallback clipping in Navisworks, and added 1-click Create Saved Viewpoints for Web/Revit Issues... under Tools.\r\n"
                + "• v3.11.0.0: Unified Cloud Team Directory (Migration 015) & Cloud-First UI — Unified project_members (directory_role, department, discipline_code) + role_presets_json / clash_auto_assign_rules_json as Single Source of Truth via /api/cloud-sync/team-directory, eliminated duplicate @Mention entries, auto-synced Desktop offline cache while preserving Windows Account machine bindings, and hid Legacy OneDrive Channel behind Settings (ShowLegacyOneDriveSync) while keeping Manual .bimsync.\r\n"
                + "• v3.10.0.0: Cloud Sync Integrity & Field-Level Merge — Unified deterministic building ChannelId (sameChannelPeer = true) for Cloud packages, lossless Desktop ↔ Web round-trip for StartDate / IssueSubtype / CreatedAtUtc / CustomFieldValues / ViewpointReference, canonical server DisplayId allocation, field-level merge with server clock guard + conflict alerts, and Navisworks CameraPose / PinMeters Viewpoint fallback for Web and Revit issues.\r\n"
                + "• v3.10.0.0: Governance, Safety Guards & Workflow Parity — Added Dual Auto-Sync mutual-exclusion guard (Cloud vs OneDrive), server-side per-issue RBAC + real-time is_suspended enforcement with Supabase project_members as Team Directory single source of truth (plus migration 009 service_role trigger fix), Web Draft/Publish & Delete Tombstone parity, and automatic Cloud/OneDrive watermark reset + sync pause during Backup Restore.\r\n"
                + "• v3.10.0.0: 3D Precision, Storage Compaction, Realtime & Handshake — Upgraded Web 3D camera restore (fov, up, isPerspective, rotated Section Box), typed ifcExpress vs revit element references + clashModelMatches, per-model OriginOffset (Migration 013) + Desktop CoordinateMode mismatch guard, R2 content-addressed media + safe compaction + staging lifecycle, Desktop Poison Package Quarantine (3-strike permanent-error isolation + retry), Relational Cloud Issue tables + Supabase Realtime + Signed Media auto-retry (Migration 014), and Client Version/Schema Handshake (X-BIM-Client-Version / X-BIM-Schema-Version with update banners).\r\n"
                + "• v3.9.0.0: Direct 3-Way Cloud Sync — Sync Revit ↔ Web Portal ↔ Navisworks directly through Cloudflare R2 + Supabase, with includeSelf hydration to retrieve packages uploaded by the same account or device when initializing a local database.\r\n"
                + "• v3.9.0.0: Cloud Project & Building Picker — Use the shared CloudProjectPickerControl in Revit (RevitCloudSyncDialog) and Navisworks (SyncHubForm, with separate Cloud Sync / OneDrive tabs); connect with the signed-in account (Account-Bound) without pasting a Pairing Code; support Viewer (Pull-Only), a building-switch warning with Watermark reset, and bimcloud:// codes as a secondary connection mode.\r\n"
                + "• v3.9.0.0: Web Portal API & Tooltips — Added /api/cloud-sync/catalog for accessible projects and buildings, shared project-level permission checks across ping/pull/presign/push, and bilingual EN/TH Rich Hover Tooltips for Cloud connection controls.\r\n"
                + "• v3.8.0.0: Unified Login Hub (Web + Navisworks + Revit) & Locked Owner Super Admins — Added browser Device-Code sign-in (DesktopSignInForm, /auth/desktop, Migration 006) shared automatically across Navisworks & Revit via Windows DPAPI encryption (%LocalAppData%\\BIMIssueManager\\auth-session.dat) with 14-day offline grace cache; added Header Account Pill badges + Settings Cloud Account strip + Mode A Cloud Sync sign-in gate (leaving Local SQLite & OneDrive fully usable offline); enabled Email OTP + Google + Microsoft OAuth on Web Portal; and permanently locked the 3 System Owner Super Admin emails across PostgreSQL triggers, server API (/api/auth/admins), RBAC, UI, and desktop identity verification\r\n"
                + "• v3.7.1.1: Cloud Sync Reliability & Server-Side Auth/R2 Security Hardening — Fixed Navisworks CloudSyncCoordinator pull watermark tracking (CloudPullWatermarkTracker) so transient package import failures halt cursor progression (ignoring ServerTimeUtc until clean) and automatically retry on the next sync cycle; enforced Supabase JWT authentication & project role checks across Web Portal Cloud Sync (/api/cloud-sync/*), Cloud Models (/api/cloud-models), and storage upload endpoints, derived actors server-side, validated server-bound R2 storageKeys + HMAC upload receipts + HEAD existence checks, and enforced fail-closed Supabase writes (no silent local_dev fallback in production)\r\n"
                + "• v3.7.1.0: Cloudflare R2 Presigned Cloud Sync (.bimsync & Daily .ifc) & Web Portal Option B UX — Upgraded Navisworks CloudSyncClient / CloudSyncCoordinator and Web Portal /api/cloud-sync/* to upload/download large .bimsync packages directly via Cloudflare R2 AWS SigV4 Presigned URLs (eliminating serverless 4.5 MB limits & database bloat while keeping legacy inline fallback); added Supabase Migration 005 & /api/cloud-models for daily .ifc updates with IndexedDB auto-refresh across clients; and upgraded Web Portal 3D Workspace with Issue Card Right-Click Context Menu, 1-Row Compact Status Filter, OutlinedSelect dropdowns, Colorlib Wizard Stepper, and Clash Side A/B 3D element highlighting\r\n"
                + "• v3.7.0.0: Direct Cloud Sync (Navisworks ↔ Web Portal / Supabase) & Web Modeler Workflow — Added direct Navisworks Desktop ↔ Web Portal Cloud Sync (CloudSyncClient / CloudSyncCoordinator) using 1-click bimcloud://v1 Pairing Codes inside Team Sync Hub (pushing Navisworks changes with 4s debounce and pulling Web Modeler updates every 15s in parallel with Revit OneDrive Sync); upgraded Web Portal with Next.js /api/cloud-sync/* dual-mode API (Supabase Cloud Live + Local Relay), Migration 004, Modeler Quick Views (All / My Issues / Watching / InReview / Overdue), Assignee & Priority filters, full 5-status Action Bar (including Closed for Assignees & Admins), 3D Element Focus on #ID click, Ctrl+V After photo clipboard paste, and live Notification Bell popover\r\n"
                + "• v3.6.1.0: Option A+B Activity Timeline Redesign & v3.6.0.x Polish — Rebuilt the Team Activity Center preview timeline (Navisworks & Revit) with a GDI+ vertical timeline rail, Date dividers, color-coded Category Pills (COMMENT / STATUS / MEDIA / UPDATE / CREATED) with left accent stripes, inline @Mention highlights, Status transition pills, single-field Old → New diff badges, filter chips (All / Comments / Changes / Compact), and collapsible viewpoint/setup bursts; includes v3.6.0.1 Navisworks Ribbon About button and v3.6.0.2 Revit Reply button vertical alignment fix\r\n"
                + "• v3.6.0.2: Revit Reply Button Vertical Alignment Fix — Increased Revit reply panel height from 52px to 66px and unified '+ Photo (After)' / 'Send Reply' button heights at 28px with 0px vertical padding, MiddleCenter alignment, and UseMnemonic=false so top/bottom ascenders and Thai diacritics never clip\r\n"
                + "• v3.6.0.1: Navisworks Ribbon About Button — Moved 'About BIM Issue Manager' out of the ☰ Tools menu onto the dedicated Navisworks 'BIM Issue Manager' Ribbon tab (Info panel) with a crisp UiTheme info icon so users can open version/storage diagnostics, user manual, and changelog even before opening the DockPane\r\n"
                + "• v3.6.0.0: Explicit Before / After Image Role Tagging (Option B, SQLite Schema v21) — Added persistent ImageRole tagging ('Before' / 'After' / None) across SQLite Schema v21 (with automatic v20 backfill) and .bimsync packages (backward-compatible with legacy peers); upgraded Navisworks & Revit Image Galleries with BEFORE / AFTER ✓ / REF role badges, explicit Set Before & Set After buttons (plus card right-click role menu), '+ Add File / Add After...' browse import, smart dynamic 'Capture After / Attach After Photo' labels & toasts, and Revit Detail Pane readiness indicator (Snapshots (N) · ✓ B/A); unified Before/After pair resolution across Compare Wipe Slider, Print/HTML Visual Reports, and BIM Meeting Pack, complete with bilingual EN/TH rich hover tooltips\r\n"
                + "• v3.5.0.0: BIM Meeting Pack Complete Overhaul (6 Upgrades) — (1) 1-Click 'Advance to Next Meeting →' rollover with Undo, baseline snapshot capture, Meeting # increment & +7d date shift; (2) Excel AutoFilter & Print-Ready Landscape Setup (Fit 1-Page Wide, _xlnm.Print_Titles repeating headers & Page X of Y footers); (3) Issue Scope selector (All Published, Active Only, Updated 7d, Current Main Grid Filter), 6-Sheet picker (Agenda, Minutes, Issue Log, Clash Detection, Roles, Weekly KPI Trend), Priority & Watchers ([MEP]/[ST]) columns, and Before / After photo pairs in Place-in-Cell & Floating modes; (4) Week-over-Week Delta (+ / - vs baseline) in Overview & Sheet 2 + Native Excel Clustered Bar & Line KPI Chart on Sheet 6; (5) 'Sync from Team Directory' + Role Dropdown auto-filling Read-Only Department + bilingual Rich Hover Tooltips; and (6) One-Click Bundle Export (auto-copy LINE / Teams Action Digest + Split Excel workbooks by Role / Department)\r\n"
                + "• v3.4.2.2: Revit & Navisworks Settings User Identity Alignment Polish — Balanced the SettingsForm User Identity (Issue History & Sync) 2×3 layout across both Revit and Navisworks with uniform 34px rows and a bottom filler row (preventing Row 3 stretching), symmetric 124px label columns & 50/50 input columns, vertical centering across all 6 controls, a crisp bordered Role DropDownList matching sibling inputs, and unified read-only SurfaceAlt styling\r\n"
                + "• v3.4.2.1: Menu Hover Tooltip Rendering & UI Polish — Replaced Win32 ToolTip positioning inside MenuRichToolTipController with a non-activating TopMost click-through UiTheme popup card so Tools / Import / Export / Revit Overflow hover tooltips appear reliably on both screen edges without focus loss; matched + Add Preset and + Add Member button heights to sibling inputs (with + Add Preset tooltip); fixed Dashboard Donut Chart DPI-safe centering so 'issues' no longer clips or overlaps the total count; and aligned Description, Comments, Add a comment..., and Post flush to the Detail panel edges\r\n"
                + "• v3.4.2.0: Rich Menu Hover Tooltips, Notification Popover Option 4, Role/Identity Governance & Team Directory Polish — Attached OwnerDraw UiTheme hover tooltips (EN/TH) to all Navisworks Tools / Import / Export menu items and Revit Overflow actions (plus escaped && mnemonic); upgraded Activity Notification Popover cards (Navisworks & Revit) with top-right Details › pill, bottom-left colored Status Transition pill + time, bottom-right Go to Issue ↗ link, and exact-font relative-time measurement (eliminating '1d a...' truncation); locked Windows Account & auto-derived Department/Code as read-only from the Role dropdown in both Team Directory and Settings User Identity (Navisworks & Revit), added Admin-only Unlink PC (protecting active Admin PC), removed redundant Quick Preset row, removed Renumber issues... from Tools to preserve team/sync issue IDs, and consolidated v3.4.1.1 Watcher canonicalization & @Mentions cross-system fixes\r\n"
                + "• v3.4.1.0: Hybrid Discipline Watchers (Mode C) — Watchers Pick... dropdowns across Navisworks & Revit now support dynamic discipline tags ([MEP], [ST], [AR], etc., plus 0-member disciplines and [ALL-MEP] / [ADMINS] quick groups), optional one-click Expand Discipline Tag to Members while preserving individual member checkboxes, live team-change Watcher & Revit Watching/media-attachment permission resolution without changing Status governance, Navisworks Watchers discipline filter + hover member-list tooltips, and a Watchers picker in Revit + New Issue\r\n"
                + "• v3.4.0.0: Weekly KPI Trend, Revit + New Issue, 1-Click Action Digest & Split Excel, @Mention Autocomplete & Clash Auto-Assign Rules — Added 'Weekly Trend & KPI' tab (Opened vs Closed vs Net Backlog chart & discipline turnaround table) in Dashboard and Sheet 6 in Meeting Pack (.xlsx); added '+ New Issue' in Revit DockPane & Ribbon auto-capturing selected Host/Link Element IDs, 3D pin coordinates, camera pose, and 3D snapshot (with Draft default for Modeler); added 1-Click Action Digest (LINE / MS Teams clipboard formatter) and per-team Split Excel export under Export ▾; added Team Directory @Mention autocomplete in Navisworks & Revit comments plus [@Mentions] tab & pill in the Notification Bell Popover (with @email false-positive guard); added Clash Test → Auto-Assign & Default Priority rules synced via team_directory.json into Batch Clash Import; and sorted Meeting Presentation Mode slides ascending (ISSUE-001 → N) with 2-row unclipped controls\r\n"
                + "• v3.3.0.0: Before / After Visual Compare, Meeting Presentation Mode & Resolved Clash Auto-Verify — Added shared Side-by-Side and interactive Wipe Slider comparison (BeforeAfterImageCompareForm) in Navisworks & Revit Image Galleries with permission-guarded Approve Fix & Close and optional Before / After image pair cards in Print/HTML Visual Reports; added compact Floating Meeting Presentation Mode (MeetingPresenterForm) from the toolbar, ☰ Tools menu, and issue right-click menu to step through filtered slides with Auto-Jump & Isolate, Skip Closed, live status dropdown, Compare shortcut, and instant meeting minutes posting; and added NWC Auto-Verify green banner & Verify Resolved Clashes & Batch Close dialog (ClashAutoVerifyService + AutoVerifyClashForm) to cross-check Navisworks Resolved/Approved clash results, verification photos, and role permissions before batch closing and syncing\r\n"
                + "• v3.2.14.0: NWF Unsaved Viewpoints Reminder, Smart Debounced Auto-Save & Issue Editor Draft Recovery — Added Option-A responsive unsaved .nwf indicators (amber View ↗ badge tint + dot and ⚠ Save .nwf pill in Card Activity Strip, collapsible sticky top save banner in narrow/card layouts, and bottom StatusBar links in wide table layouts); added opt-in Smart Debounced .nwf Auto-Save (15s / 30s / 60s / Batch-only) with Pause/Resume, batch coalescing, modal/OneDrive lock safety, and strict .nwf-only guards (never .nwd or read-only); and added automatic local Issue Editor Draft Recovery with Restore/Discard banner, status-permission enforcement, and clean Cancel rollback\r\n"
                + "• v3.2.13.0 — Fixed backup recovery and protected managed attachments. OneDrive sync now preserves deletion history, image order, conflict decisions, and project-specific team directories. Updated Clash permissions, 3D pins, issue editing, Activity Center, Dashboard, and Revit selection and zoom.\r\n"
                + "• v3.2.12.0: Full Import Alignment & Round-Trip Hardening — Fixed Excel scoped round-trip identity conflicts when re-importing issues with ViewpointReference, flagged existing scoped GUIDs as Duplicate - skipped in preview, excluded read-only audit/timestamp columns from Excel content hashing, imported Revit Element IDs / Created-Updated-Closed actors, and added Thai Priority/Visibility/SourceType & canonical RootCause/Team Directory resolution; added EnsureDatabaseReady/EnsureDatabaseWritable guards and automatic OneDrive Sync push triggers across Excel, BCF, Clash, Viewpoints, and SyncHub imports; upgraded BCF 2.1 import to parse <Selection> into ElementRefs without false warnings, accept .bcfzip archives, set active CoordinateMode, and localize Preview + display DueDate/Level/Location/Elements; canonicalized Batch Clash & Viewpoint Assignee/Watchers against Team Directory; enabled manual .bimsync team_directory.json merging even on 0-issue delta packages + expanded NewIssue diff inspector; preserved XML Custom Field GUIDs + atomic writes across CustomFields & Issue Templates with Thai priority/warning handling; added Meeting Pack Clash XML validation; and aligned Excel & BCF Import Preview dialogs with UiTheme\r\n"
                + "• v3.2.11.0: Export Suite Overhaul & Header EN/TH Switch — Added a live EN/TH language toggle pill directly in the Navisworks & Revit header beside Settings; fixed Excel Thai-locale status round-trip (always exporting canonical English Status while still accepting Thai/English on import), skipped missing image files cleanly with warning count instead of aborting, added 8 v3.0–v3.2 metadata columns (Revit Element IDs, Created/Updated/Closed actors & timestamps, Latest comment) + Custom Fields in Export Template + EnsureDatabaseReady guard; fixed Visual Report HTML/Print 5-status UiTheme CSS & 5-bar chart parity, Loc.ResolveActorName() Prepared-By fallback, canonical Team Directory Assignee badges, and extended card metadata; upgraded BCF 2.1 export/import with real actor tracking, DueDate, Level/Location labels, IssueCameraPose viewpoint fallback, and <Selection> Revit ElementRefs; upgraded Meeting Pack (.xlsx) with Default Published-only filtering (optional Include Drafts toggle), atomic file writes, full EN/TH localization, and canonical Assignee + Revit Element IDs + Actor columns; bundled & merged team_directory.json + CoordinateMode into manual .bimsync packages; and updated Export/Batch tooltips from PDF/Word to Print/PDF/HTML\r\n"
                + "• v3.2.10.0: Rich UiTheme Hover Tooltips (1200ms Delay) & Revit 3D Pin/Zoom Hardening — Upgraded tooltips across all buttons, badges, pills, filters, and detail actions in both Revit and Navisworks to custom UiTheme OwnerDraw cards (white surface, #0F6CBD accent stripe, bold title, clear description, and optional 💡 hint, EN/TH) with a balanced 1200ms hover delay; fixed buried Revit 3D pushpins via Camera-Ray Depth-Pull X-Ray projection + RealisticWithEdges detection; enforced Zoom 3D & Section Box to always target 'BIM Issue View'; and updated Zoom 3D to preserve active Section Box state while framing the issue cleanly via ZoomAndCenterRectangle\r\n"
                + "• v3.2.9.0: Separated Revit Zoom 3D & Section Box Split Button — Decoupled Revit Zoom 3D from Section Box cropping: Zoom 3D (plus View ↗, double-click, Activity Popover jumps, and Ribbon Zoom) now auto-clears any active Section Box and frames the issue cleanly via ZoomAndCenterRectangle with full building context, operating directly on the user's active orthographic 3D view (switching to BIM Issue View only from 2D views); added a dedicated Section Box | ▾ split button next to Zoom 3D with ±1.5 m, ±3.0 m, ±5.0 m, Fit Issue Elements, and Turn Off Section Box controls\r\n"
                + "• v3.2.8.0: Header Notification Bell, Compact Activity Popover & Batch UI Polish (Navisworks & Revit) — Added a Style-1 header notification bell (ActivityBellButton) with live unread badge to both Navisworks and Revit headers (removing the legacy toolbar Activity button); introduced the compact Style-B Activity Notification Popover with All / Unread (N) tabs, New / Earlier sections, Mark all read & overflow ⋯ menu, direct row click to jump to the issue + mark read, and per-row Details › pill / footer link opening Team Activity Center directly to that issue; polished Batch Edit Pick Watchers sizing and single-row uniform 28px Batch Action Bar with responsive More ▾ overflow\r\n"
                + "• v3.2.7.0: Complete Team Directory Integration & Startup/Revit Stability — Connected all remaining dialogs, filters, and reports to the central Team Directory (Batch Edit multi-select Watchers & Assignee pickers, Issue Templates, Batch Clash & Saved Viewpoint Imports, Clash Detective Create BIM Issue, Watchers filter, instant Settings-to-Grid refresh, Navisworks self-identity Status lock matching, Report Builder Prepared-By, Meeting Pack Recorder & Role, and Dashboard / Team Activity canonical member resolution + role badges); consolidated Settings button sizing fixes, Revit 3D DirectContext3D pushpin rendering & single-click View ↗ badge, and automatic Navisworks startup issue loading\r\n"
                + "• v3.2.6.0: Unified 3D Pushpin Designer (Navisworks & Revit), Settings Overhaul & Pin-Centered Zoom 3D — Added a dedicated '3D Pushpins' tab and live Clash Isolate Preview in Settings across both Navisworks & Revit (4 pin shapes: Lollipop, Teardrop, Hexagon, Pill; Sizes S/M/L; #1 / IS-01 / Dot-only labels; Crosshair reticle (+); Camera-Facing Billboard vs World-Z; and custom per-status colors); upgraded Revit DirectContext3D pushpins to camera-facing unlit vector billboards matching Navisworks across Shaded, Consistent Colors, Textures, Hidden Line & Wireframe; added Navisworks auto-raycast pin capture for direct issue creation and centered Revit Zoom 3D Section Box (±3.0 m) accurately on Shared/Internal pin coordinates\r\n"
                + "• v3.2.5.0: Pick 3D Pin Accuracy, Revit Zoom 3D Framing & Instant Update-Pin Sync — Prioritized the authoritative Element ID (LcRevitId) tab and outermost LcRevitComposite instance over Structural Material / Type / Level / Phase tabs, fixed model filename & category detection, guarded Revit element matching against Material/Type/View, upgraded Zoom 3D to ShowElements + ZoomToFit() with clear match feedback, and enabled Update pin / Auto-center to refresh ElementRefs, bump UpdatedAtUtc, and auto-push moved pins to Revit immediately\r\n"
                + "• v3.2.4.0: Revit Zoom 3D & Clash Element ID Resolution, Team Activity Center Overhaul, and OneDrive Sync Hardening — Resolved detached Navisworks 2026/2027 ClashResult ModelItems to live document items (with automatic Element ID backfill on sync, Revit filename-mismatch fallback, active Shared/Internal coordinate mode, single reusable 'BIM Issue View', element-anchored 3D camera & pushpins, and clean non-overlapping REVIT ELEMENTS chips); upgraded Team Activity Center to grouped 1-Issue-1-Card view with per-issue Activity Timeline, responsive vertical Preview scroller, sharp high-resolution Preview snapshots (HighQualityBicubic), and fixed card text/KPI rendering; hardened OneDrive Auto-Sync for Group Clashes, recreated clashes, deleted-issue tombstones, XML sanitization, and Issue Editor picker menus\r\n"
                + "• v3.2.3.0: Team Activity Center (2-Pane Modal) & Actor Spotlight — Track newly created issues, Status changes, and new comments across Navisworks & Revit with color-coded Actor Avatars, unread NEW / STATUS ↻ / 💬 badges, Sync actor highlights, Updated/Created sort options, and Local Time History\r\n"
                + "• v3.2.2.1: Navisworks Shutdown Crash Fix — Fixed Dispose order between WinForms ToolTip and OneDrive Auto-Sync badge updates, hardened UI/background sync teardown guards, and prevented unsafe Navisworks C++/COM overlay & save-hook calls during app exit\r\n"
                + "• v3.2.2.0: Level-1 Team Admin Governance & Navisworks Issue Permissions — Per-member Team Admin (IsAdmin) with Auto-Bootstrap & Last-Admin Guard, Non-Admin Self-Edit Only in Team Directory, Navisworks Status lock (Admin = all issues, Non-Admin = Assignee only), and Navisworks Delete lock (Admin = all issues, Non-Admin = own Drafts only)\r\n"
                + "• v3.2.1.0: Navisworks Toolbar Polish — Right-aligned 3-line Hamburger Menu (☰) with live Sync Status indicator light, right-aligned dropdown menu, and direct Team Directory & Role Presets... shortcut\r\n"
                + "• v3.2.0.0: Shared Team Directory & Role Presets Sync (Navisworks Full Team Manager + Custom Role Presets incl. BIM Modeler synced via team_directory.json, Revit Self-Identity Registration/Edit Only, Attendees & Sheet 5 Email + Team Directory, and Revit Assignee-Only Status Lock + Watcher 3D/Photo Proposals)\r\n"
                + "• v3.1.0.0: Real-Name Actor Tracking (Settings Display Name, CreatedBy / UpdatedBy / ClosedBy / ClosedAtUtc, SQLite Schema v20) + Cross-Peer .bimsync IssueHistory Sync & Revit History... Dialog + Search by Creator/Closer\r\n"
                + "• v3.0.0.0: Autodesk Revit 2025–2027 Add-in (BIMIssueManager.Revit — Resolve & Reply, 3D Section Box Zoom, Host/Link Element Highlight, IDirectContext3DServer 3D Pushpins, 1-Click 3D Snapshot Capture, Unified & Standalone Installers) + OneDrive Auto-Sync Channel (.bimsync) + SQLite Schema v19 (CameraPose & Row 0 Revit Elements)\r\n"
                + "• v2.4.5.3: Meeting Pack UI polish — DataGridView columns across Tabs 1–3 now fill flush to the right border, plus Attendees Order (#), + Add Attendee, ↑ / ↓ reorder & auto-renumber matching Agenda\r\n"
                + "• v2.4.5.2: Compact & responsive Image Viewer toolbar — added left-aligned Manage Images switch next to far-right Close on double-click preview, with Priority+ More ▾ overflow and automatic DockPane thumbnail reload\r\n"
                + "• v2.4.5.1: Open Issue status now pushes strictly to Clash Active (auto-updating New clashes to Active on Sync/Push while preserving Pull New/Active → Open)\r\n"
                + "• v2.4.5.0: Meeting Pack overhaul — Executive Navy Excel report & Place-in-cell thumbnails, direct Clash XML building import + Active row protection, Roles Manager & Multi-select Picker, multiline Purpose recovery, and Agenda Add/Reorder/Remove with auto-renumber & empty guard\r\n"
                + "• v2.4.4.0: Added Root Cause multi-select filter pill (Presets, Unspecified & Custom), Responsive Overflow support, and SavedFilterView persistence",
                "• v4.1.0.2: รวมศูนย์โค้ดกลาง, ลบโค้ดตาย & แยกโมดูลขนาดใหญ่ (Refactor Cleanup) — ปรับเพดานไฟล์แนบเป็นมาตรฐาน 25 MB ตรงกันทั้ง Web Portal และ Desktop (รวมศูนย์ MAX_IMAGE_BYTES / MAX_ATTACHMENT_BYTES / BLOCKED_ATTACHMENT_EXTENSIONS ที่ cloud-sync-shared.ts และผูก CloudSyncClient.MaxDirectMediaDownloadBytes กับ IssueAttachmentService); สร้าง CustomFieldControlHelper กลางให้ Navisworks & Revit อ่านค่าและตรวจตัวเลขเหมือนกัน (แก้ Checkbox ที่ไม่ติ๊กใน Revit บันทึก 'false' แทนค่าว่าง); หยุดเขียนข้อมูลซ้ำลงตาราง Relational Cloud ที่ไม่มีจุดอ่าน (คงตาราง SQL เดิมไว้) และลบไฟล์/เมธอดที่ไม่ได้ใช้ (gas-import.ts, room-csv-export.ts, cloud-issues-relational.ts, ProcessPulledPackageFile, CloudPullWatermarkTracker, ResolvePackageBytes) โดยยังเก็บตัวอ่านคิวกักกัน v3.x ไว้; และแยกไฟล์ขนาดใหญ่ตามหน้าที่ (IssueDatabase.Media/Sync.cs, IssueManagerControl.Sync/ImportExport.cs, viewport-bounds.ts) เพื่อความสะดวกในการดูแลระยะยาว\r\n"
                + "• v4.1.0.1: เสริมความปลอดภัย, ความแม่นยำ Cloud-Direct Sync & ความเสถียรทั้งระบบ (Audit Hardening) — แก้ไฟล์แนบ Cloud-Direct ดาวน์โหลดไม่ได้ (ปรับ path files/ + นามสกุลไฟล์), ปิดช่องโหว่สวมรอยชื่อซ้ำใน RBAC และกันแพตช์สถานะเก่าทับ closedBy/closedAtUtc, ล็อกสิทธิ์ RLS ตาราง snapshot/relational และใช้ตารางสัญญาณ revision สำหรับ Realtime (Migration 017) + จำกัด /api/cloud-sync/pull เฉพาะ Admin, อัปเดต project_members.is_suspended ทันทีเมื่อ Global Suspend, ตรวจขนาดไฟล์จริงบน R2 + stream proxy, และเก็บงานใน IndexedDB Outbox เมื่อเจอ HTTP 401; แก้ Desktop Cloud Sync ค้างถาวรจาก Tombstone หลังโดน 403 ลบประเด็น, ครอบล็อกเขียน SQLite ชั้นเดียวกัน Pull ทับงานที่เพิ่ง Save, ส่งต่อการล้างค่า Custom Fields/หมุด/กล้อง/Element Refs ครบทุกเครื่อง, เชื่อม QuarantinedCloudMutations เข้าปุ่มลองซิงก์ใหม่พร้อมตัดโค้ด v3.x เก่า, เปลี่ยนตรวจโดเมนโหลดสื่อเป็น IsSamePortalOrigin, และทำ 3-way merge ค่าตั้งค่าใน settings.xml กัน Navisworks/Revit ทับกันทุก 10 วินาที; ปรับสิทธิ์รูป/คอมเมนต์/ไฟล์แนบ Navisworks ให้ตรงกับ Revit, รักษา Custom Fields ที่ซ่อน + ตรวจตัวเลขใน RevitNewIssueForm, กัน Crash ตอนปิด Navisworks ระหว่าง Backup/Restore, แคชค่าว่าง Thumbnail การ์ด Revit, เพิ่ม retry ลบโฟลเดอร์ในตัวถอนการติดตั้ง และแก้ตรวจ CI + ลบไฟล์ขยะ\r\n"
                + "• v4.1.0.0: เสริมความแข็งแกร่ง Cloud-Direct Sync (SQLite Schema v24), Web Outbox ถาวร, ล้างคิว Restore/Clone & CI — ยกระดับความเสถียร Cloud Sync ด้วย Outbox แยกตามโครงการ/อาคารพร้อมสถานะ Pending/InFlight (MutationVersion + AsyncLocal), แยก Cursor LastPushedRevision กับ LastAppliedRevision, กันส่งข้ามอาคารอัตโนมัติ, ปกป้อง CustomFields, แบ่ง Batch สูงสุด 200 รายการ / 8 MB พร้อมตรวจ batchId ซ้ำและ R2 แบบขนาน, เพิ่มคิวกักกัน HTTP 403 (QuarantinedCloudMutations) และคิวโหลดรูปซ้ำถาวร (PendingMediaDownloads) พร้อม Streaming SHA-256 และ Presign เฉพาะ Delta; ล้าง Revision และคิวค้างใน SQLite อัตโนมัติเมื่อ Restore (คง origin ป้องกันข้ามอาคาร) และล้างทั้งหมดเมื่อ Clone โมเดล; เพิ่มการลบ IFC อย่างปลอดภัยบนเว็บ (ตรวจผล Cloud และคงโมเดล/กริด/ฉาก 3D เมื่อล้มเหลว), คิวแก้ไขค้าง IndexedDB พร้อมปุ่มสถานะบน Topbar, ส่งซ้ำเมื่อเน็ตมา และเตือนก่อนปิดแท็บ, ซ่อนประเด็น Closed สำหรับผู้ที่ไม่ใช่ Admin, และแสดงกริด 3D CAD 4 ด้านพร้อมระยะ; พร้อมเพิ่ม GitHub Actions CI, เทสต์ตรวจ Version/Schema ตรงกันข้ามระบบ, Verify-All.ps1 และแยกไฟล์โมดูล (IssueDatabase.CloudSync.cs, IssueManagerControl.BackupRestore.cs)\r\n"
                + "• v4.0.1.0: ยกเครื่องแถบ Revit Dockable Pane (Header 2 ชั้น + ปุ่ม + สร้างใหม่ | ▾ + ฟอร์มสร้าง/แก้ไขครบเทียบเท่า Navisworks) & Design System กลาง — ปรับแถบหัวข้อ Revit เป็นแบบ 2 ชั้นไม่ทับซ้อนกันถึงความกว้าง 280px (ย่อชื่อบัญชีอัตโนมัติ + Tooltip ชื่อไฟล์); รวมวิธีสร้างประเด็นไว้ในปุ่ม Split-Button '+ สร้างใหม่ | ▾' แบบเดียวกับ Navisworks (Smart 1-Click, ปักหมุด 3D บนผิวโมเดล, จากชิ้นงานที่เลือก, กรอกฟอร์มตรง, และเทมเพลตที่ใช้ร่วมกับ Navisworks); อัปเกรดหน้าต่างสร้าง/แก้ไขประเด็นใน Revit (Option A) เพิ่ม Status (ตามสิทธิ์ RBAC), Type/Subtype, Root Cause, Start/Due Date, แท็บ Custom Fields, เพิ่ม/วาด Markup บนรูป, แนบไฟล์เอกสาร (ยกเลิกย้อนกลับได้), Draft Recovery อัตโนมัติ และแก้ปุ่ม Action.Cancel → ยกเลิก; พร้อมจัดทำเอกสาร design-system/desktop/ กลางสำหรับทั้ง Navisworks และ Revit\r\n"
                + "• v4.0.0.1: แก้แถบสถานะ Cloud-Direct ใน Navisworks แสดง 'ออฟไลน์' ค้าง, ป้ายโหมดซิงก์เองใน Revit & ล้างไฟล์ขัดแย้ง v3.x ค้าง — ปรับป้ายสถานะซิงก์แถบล่างของ Navisworks (_statusSyncLabel) ให้แสดงสถานะ Cloud-Direct จริง (Cloud · rev #N / ออฟไลน์รอส่ง / ผิดพลาด / ซิงก์เอง) พร้อม Rich Hover Tooltip สองภาษา แทนค่า 'ออฟไลน์' จาก OneDrive เดิม, เพิ่มป้าย 'Cloud · ซิงก์เอง' บนแถบ Revit และล้างไฟล์ .bimsync ขัดแย้งเก่าจาก v3.x อัตโนมัติเมื่อซิงก์ Cloud-Direct v4.0 แล้ว\r\n"
                + "• v4.0.0.0: Cloud-Direct API & SQLite Schema v22 Read/Offline Cache + Outbox — ยกระดับ Cloud Sync ของ Navisworks และ Revit เป็นโหมด Cloud-Direct เต็มรูปแบบ (อ่านผ่าน /api/cloud-sync/snapshot และยิงแก้ไขรายฟิลด์ผ่าน /api/cloud-sync/mutate + /api/cloud-sync/media-presign ตรงเข้า Supabase + Cloudflare R2 โดยไม่ต้องแพ็กไฟล์ .bimsync); ลดปัญหาแพ็กเกจชนกันเมื่อแก้คนละฟิลด์, อัปเกรด SQLite Schema v22 เพิ่มตาราง CloudSyncState และคิว PendingCloudMutations เพื่อซิงก์ออนไลน์ทันที (800ms/10s) และบันทึกงานออฟไลน์ส่งอัตโนมัติเมื่อต่อเน็ต; พร้อมรักษา Draft, RevitUniqueId และ ViewpointReference ในไฟล์ .nwf ไว้ครบถ้วน (ยังคง Manual .bimsync และ OneDrive ไว้ตามเดิม)\r\n"
                + "• v3.11.0.5: ยกระดับสิทธิ์ Navisworks/Revit Parity, ความปลอดภัยไฟล์ & ตัวติดตั้ง (Wave 4) — ล็อกสิทธิ์แก้ไขฟิลด์ ตาราง ปุ่มความสำคัญ Batch Edit/Batch Publish และป้องกัน Watcher เปลี่ยน Assignee เพิ่มสิทธิ์ให้ตัวเองฝั่ง Navisworks ตามกฎกลางร่วมกับ Revit พร้อมบังคับโหมดอ่านอย่างเดียวสำหรับ Cloud Viewer (Pull-Only) ทั้งสองโปรแกรม; ซิงก์ ActiveCoordinateMode ให้ Revit ตามค่าอาคาร Cloud Sync อัตโนมัติ, เพิ่มป้าย Draft + ปุ่ม Publish/Edit/Delete และเมนูคลิกขวาพร้อม Hover Tooltip EN/TH ใน Revit, และปรับ Event ปิด/บันทึกเอกสาร (DocumentClosed/Saved/SavedAs) พร้อมกัน _pendingPushpinUpdate ค้างเมื่ออยู่นอก API Context; จำกัดขนาดแตกไฟล์ .bimsync/.xlsx กัน ZIP Bomb และกรองอักขระควบคุม XML ก่อน Export Excel; กัน DoEvents ปิดหน้าต่างกลาง Batch Import และเพิ่ม Retry ล็อกไฟล์ .operation ของ SQLite; จัดลำดับค้นหา RevitUniqueId ก่อน ElementId ทั้ง Host/Link; และใส่ธง --no-revit ใน UninstallString ของ Navisworks ไม่ให้ลบ Revit Add-in ติดไปด้วย\r\n"
                + "• v3.11.0.4: เสถียรภาพ Web Portal, จัดการหน่วยความจำ 3D & กู้คืน WebGL, แยกสิทธิ์ Draft & รวมแก้ไขระหว่าง Sync (Wave 3) — แก้การล้างแคช Pending Edit ด้วยการเทียบ Timeline ID + canonicalDisplayIds กันปัญหาเวลาเครื่องลูกคลาดเคลื่อน; ปกป้องวัสดุกลาง (ghost/highlight) ขณะคืน VRAM ของโมเดล/เส้นวัดระยะ/กริต พร้อมหน้าจอกู้คืนเมื่อ WebGL Context Loss และปรับดัชนี IFC เป็น O(1) + รีเซ็ตจุดอ้างอิงฉากเมื่อลบโมเดลหมด; แก้ stale closure ใน dispatchViewportCommand; คัดกรองประเด็นแบบร่าง (isPublished = false) ออกจาก /api/issues, รายงาน, และกระดิ่งแจ้งเตือนทีมสำหรับผู้ที่ไม่มีสิทธิ์; รักษาฟิลด์แก้ไขค้างทุกช่องใน mergeQueuedIssueMetadata และใช้ getIssueForEdit ตอนแนบรูป/คอมเมนต์; และบันทึก/ล้าง closedBy + closedAtUtc ให้ตรงกับสถานะ Closed ทั้งตอนกดเปลี่ยนด่วนและตอน Merge\r\n"
                + "• v3.11.0.3: เสริมความปลอดภัย Cloud Sync, ป้องกันโปรแกรมค้าง, เข้ารหัส Token ด้วย DPAPI & แก้การ Merge (Wave 2) — บังคับตรวจ uploadReceipt, จำกัดขนาดไฟล์ .bimsync (64 MB และจำกัดขนาดขณะแตกไฟล์กัน ZIP Bomb), ย้ายไฟล์ R2 ลง archive-* แบบแก้ทับไม่ได้ และห้ามเขียนทับ package_id เดิม; แก้บัค Timeline ID พิมพ์ใหญ่/เล็กไม่ตรงและกันปลอมไทม์ไลน์ใน RBAC/Snapshot Merge; บังคับ Fail Closed ใน getSnapshotStateForRbac เมื่อมีแพ็กเกจค้างและเวลาตรวจสอบ Global Suspend; คืนความสมบูรณ์ของ R1 Presence สำหรับ DueDate/IssueType; เข้ารหัส Cloud Token ใน settings.xml ด้วย Windows DPAPI และบังคับ HTTPS/localhost ก่อนส่ง Token; ใช้ตัวนับลำดับการแก้ไขป้องกันการแก้ไขระหว่าง Sync ตกหล่นทั้ง Cloud และ OneDrive; อนุญาตย้อน Pull Watermark ใน Quarantine Retry; และสั่งยกเลิก HTTP ทันทีใน Dispose พร้อมกันซิงก์ข้ามเอกสารใน Revit\r\n"
                + "• v3.11.0.2: เสริมความปลอดภัย Supabase RLS & R7 RBAC, ตัวตรวจ Runtime ของ Revit & ฟีเจอร์แก้ Issue บนเว็บ — อัปเกรด Supabase Migration 016 ปิดสิทธิ์อ่าน/แก้ข้ามโครงการ, คืนสิทธิ์ Super Admin, บล็อกบัญชี Global Suspend พร้อมเพิกถอน Desktop Token และจำกัดสิทธิ์ลบ Project; รัดกุมการจับคู่ตัวตน R7 RBAC บนเว็บและป้องกันสวมรอย Display Name; บังคับตรวจ https และ Origin ของ verificationUrl ใน DesktopSignInForm; ปรับ Revit .csproj เป็น Dynamic Path + ตัวกันพลาดใน Installer ระหว่าง .NET 8/.NET 10 สำหรับ Revit 2025–2027; และเพิ่มหน้าต่างแก้ไข Issue, ตั้งค่าหมุด 3D, Free Orbit และ PresetComboBox Type/Subtype บน Web Portal\r\n"
                + "• v3.11.0.1: แก้หน้า Sync Cloud ค้าง (Async + ยกเลิกได้), แก้ Owner หน้าต่าง Revit & ปรับ UX Web 3D — ย้าย Ping และ SyncNow ในหน้า Connect & Sync, Sync Cloud Now และปุ่ม Sync Now บนแถบ Revit (RevitCloudSyncDialog, RevitIssueManagerControl, SyncHubForm) ไปทำงานเบื้องหลังแบบ Async พร้อม CancellationToken ให้กด Cancel/X ได้ทันทีโดยไม่ค้างหน้าจอ; ผูกหน้าต่าง Modal ใน Revit DockablePane กับ MainWindowHandle; แก้ข้อความ '&&' เกินใน Cloud Picker; และแก้ Web 3D Highlight/Isolate (Dim/Hide) สำหรับโมเดล Revit ที่เปลี่ยนชื่อ/โหลดซ้ำ, เพิ่ม Section Box ครอบทั้งอาคาร, ย่อ Model Pills/Toolbar/Issue Header/Description, รวม Drawer แก้ไขทีม และแก้หน้าจอมือถือเลื่อนรายการ Issue\r\n"
                + "• v3.11.0.0: Web 3D Orbit แบบ Navisworks & Scroll Zoom ลื่นไหล — อัปเกรดการหมุน 3D ด้วย True Off-Axis Pivot Constrained Orbit (ไม่กระชากและยึดจุดใต้เคอร์เซอร์ก่อนเสมอ), ปุ่มสลับ Select/Orbit/Pan บนแถบเครื่องมือ, เปลี่ยน Raycast ลึกใต้เมาส์เป็น AABB ระดับต่ำกว่า 1ms พร้อมระยะซูม ~24%/notch และ 60fps Smooth Zoom Glide (โดยยังคงหมุน Orbit/Pan คม 1:1 ไร้แรงเฉื่อย)\r\n"
                + "• v3.11.0.0: Web Clash-to-Issue & Viewpoint Parity ครบชุด — ซิงก์ Clash Auto-Assign Rules เข้าหน้าสร้าง Issue จาก Clash บนเว็บ, เพิ่ม Batch Clash Create Pre-fill Modal และเครื่องมือวาด Image Markup บนภาพ Before ด้วย Canvas; ฝั่ง Navisworks รองรับ CameraPose.SectionBox fallback และคำสั่งสร้าง Saved Viewpoints สำหรับประเด็นจาก Web/Revit ในคลิกเดียว\r\n"
                + "• v3.11.0.0: Unified Cloud Team Directory (Migration 015) & Cloud-First UI — รวมรายชื่อทีม ตำแหน่ง แผนก สายงาน Role Presets และ Clash Auto-Assign Rules ไว้ที่ Supabase เป็นจุดเดียวผ่าน /api/cloud-sync/team-directory แก้ปัญหาชื่อซ้ำใน @Mention และซิงก์ลงแคชออฟไลน์บน Desktop โดยไม่ซ้ำซ้อนข้ามเครื่อง; พร้อมซ่อน Legacy OneDrive Channel ไว้ใน Settings (ShowLegacyOneDriveSync) ให้ Cloud Sync เป็นทางหลักโดยคง Manual .bimsync ครบถ้วน\r\n"
                + "• v3.10.0.0: ความสมบูรณ์ของการซิงก์ & Field-Level Merge — รวม ChannelId ของแพ็กเกจ Cloud Sync ต่ออาคารให้ตรงกัน (sameChannelPeer = true), รักษาข้อมูล StartDate / IssueSubtype / CreatedAtUtc / CustomFieldValues / ViewpointReference ครบทั้ง Web ↔ Desktop, จัดสรร DisplayId กลางบนเซิร์ฟเวอร์ป้องกันเลข Issue ชนกัน, เปลี่ยนการ Merge เป็นรายฟิลด์พร้อมตัวกัน Clock Skew + แจ้งเตือน Conflict และรองรับ Navisworks Go to Viewpoint จาก CameraPose / PinMeters สำหรับประเด็นจาก Web และ Revit\r\n"
                + "• v3.10.0.0: การคุมสิทธิ์, ระบบป้องกันซิงก์ซ้ำ & Draft/Delete Parity — ป้องกันเปิด Dual Auto-Sync (Cloud + OneDrive) พร้อมกัน, เพิ่ม Server-side Per-Issue RBAC + ตรวจ is_suspended แบบเรียลไทม์โดยยึด project_members บน Supabase เป็นแหล่งข้อมูลทีมหลักเดียว (รวมตัวแก้ Trigger migration 009 สำหรับ service_role), เพิ่มปุ่ม Draft/Publish และ Delete (Tombstone) บน Web ซิงก์ลบข้ามแพลตฟอร์ม, และรีเซ็ต Cloud/OneDrive Watermark + หยุด Auto-Sync อัตโนมัติขณะ Restore Backup\r\n"
                + "• v3.10.0.0: ความแม่นยำ 3D, R2 Compaction, Realtime & Handshake — อัปเกรด Web 3D Restore Camera (fov, up, isPerspective, rotated Section Box), แยกแท็ก Element Ref (ifcExpress vs revit) + จับคู่ชื่อโมเดลด้วย clashModelMatches, รองรับ OriginOffset รายโมเดล (Migration 013) + เตือน CoordinateMode ไม่ตรงบน Desktop, จัดเก็บสื่อบน R2 ตาม SHA-256 + Compaction + Staging Lifecycle, ระบบ Quarantine แพ็กเกจเสียถาวรครบ 3 ครั้ง + ปุ่มลองใหม่บน Desktop, ตาราง Relational Cloud Issues + Supabase Realtime + โหลดรูปซ้ำเมื่อ Signed URL หมดอายุ (Migration 014), และระบบตรวจเวอร์ชัน Client/Schema Handshake พร้อมแถบแจ้งเตือนอัปเดต\r\n"
                + "• v3.9.0.0: Direct 3-Way Cloud Sync — ซิงก์ตรง Revit ↔ Web Portal ↔ Navisworks ผ่าน Cloudflare R2 + Supabase พร้อม includeSelf hydration เพื่อดึงแพ็กเกจที่บัญชีหรืออุปกรณ์เดียวกันเคยอัปโหลดมาเติมฐานข้อมูลในเครื่องเมื่อเริ่มใช้งาน\r\n"
                + "• v3.9.0.0: เลือกโครงการและอาคารจาก Cloud โดยตรง — ใช้ CloudProjectPickerControl ร่วมกันใน Revit (RevitCloudSyncDialog) และ Navisworks (SyncHubForm แยกแท็บ Cloud Sync / OneDrive); เชื่อมด้วยบัญชีที่เข้าสู่ระบบ (Account-Bound) โดยไม่ต้องวาง Pairing Code; รองรับ Viewer (Pull-Only), แจ้งเตือนเมื่อสลับอาคารพร้อมรีเซ็ต Watermark และยังวางรหัส bimcloud:// เป็นโหมดรองได้\r\n"
                + "• v3.9.0.0: Web Portal API & Tooltips — เพิ่ม /api/cloud-sync/catalog สำหรับโครงการและอาคารที่มีสิทธิ์เข้าถึง ใช้การตรวจสิทธิ์ระดับโครงการร่วมกันทั้ง ping/pull/presign/push และเพิ่ม Rich Hover Tooltips สองภาษา EN/TH ให้ชุดควบคุมการเชื่อมต่อ Cloud\r\n"
                + "• v3.8.0.0: ระบบ Login รวมศูนย์ (Web + Navisworks + Revit) & ล็อกสิทธิ์ 3 เมล Super Admin ถาวร — เพิ่มหน้าต่างเข้าสู่ระบบผ่านเบราว์เซอร์ด้วย Device Code (DesktopSignInForm, /auth/desktop, Migration 006) ที่แชร์ Session เข้ารหัส Windows DPAPI (%LocalAppData%\\BIMIssueManager\\auth-session.dat) ร่วมกันระหว่าง Navisworks และ Revit บนเครื่องเดียวพร้อม Offline Grace 14 วัน; เพิ่มปุ่มบัญชีบน Header + แถบ Cloud Account ใน Settings พร้อม Rich Tooltip ไทย/อังกฤษ และตัวบังคับ Sign-In เฉพาะตอนใช้ Cloud Sync โหมด A (Local SQLite และ OneDrive ยังทำงานออฟไลน์ได้ตามปกติ); รองรับ Email OTP + Google + Microsoft OAuth บน Web Portal; และล็อก 3 อีเมลผู้สร้างระบบไม่ให้ถูกลบหรือลดสิทธิ์ครบทั้ง PostgreSQL Trigger, Server API (/api/auth/admins), RBAC และ Desktop\r\n"
                + "• v3.7.1.1: เสริมความเสถียร Cloud Sync (Navisworks) & ความปลอดภัย Auth/R2 ฝั่งเซิร์ฟเวอร์ — แก้ตัวนับ Watermark ขา Pull ใน Navisworks CloudSyncCoordinator (CloudPullWatermarkTracker) ให้หยุดเลื่อนเวลาซิงก์ทันทีเมื่อมีแพ็กเกจนำเข้าไม่สำเร็จและไม่เอา ServerTimeUtc มาทับ เพื่อให้ลองใหม่ในรอบถัดไปได้โดยไม่ข้ามข้อมูล; พร้อมบังคับตรวจ Supabase JWT + สิทธิ์ตามโครงการ/บทบาทบน API Cloud Sync (/api/cloud-sync/*), Cloud Models (/api/cloud-models) และ signed-upload, บันทึกชื่อผู้แก้จากบัญชีที่ยืนยันแล้ว, ตรวจ storageKey + HMAC Upload Receipt + HEAD บน R2 และบังคับ Fail Closed เมื่อ Supabase เขียนไม่สำเร็จ\r\n"
                + "• v3.7.1.0: ซิงก์ไฟล์ใหญ่ผ่าน Cloudflare R2 Presigned URL (.bimsync & .ifc รายวัน) & ยกเครื่อง Web Portal Option B — อัปเกรด Navisworks CloudSyncClient / CloudSyncCoordinator และ Web Portal /api/cloud-sync/* ให้รับ-ส่งไฟล์ .bimsync ขนาดใหญ่ตรงผ่าน Cloudflare R2 AWS SigV4 Presigned URL (ผ่านเพดาน 4.5 MB ของ Serverless และลดขนาดฐานข้อมูล Postgres โดยยังรองรับแพ็กเกจแบบเก่า); เพิ่ม Supabase Migration 005 & /api/cloud-models สำหรับอัปเดตโมเดล .ifc รายวันพร้อมดาวน์โหลดลง IndexedDB อัตโนมัติ; และปรับโฉม Web Portal ด้วยเมนูคลิกขวาการ์ด Issue, แถบกรองสถานะ 1 แถว, Dropdown แบบ OutlinedSelect, Colorlib Wizard Stepper และไฮไลต์ชิ้นงาน Clash Side A/B ใน 3D\r\n"
                + "• v3.7.0.0: ระบบซิงก์ตรง Cloud Sync (Navisworks ↔ Web Portal / Supabase) & ยกระดับ Web Modeler — เพิ่มระบบเชื่อมต่อตรงระหว่าง Navisworks Desktop กับ Web Portal ด้วย Pairing Code (bimcloud://v1?...) ในหน้า Team Sync Hub (ส่งงาน Navisworks อัตโนมัติหน่วง 4 วินาที และดึงอัปเดตจาก Web Modeler ทุก 15 วินาที ควบคู่ OneDrive ฝั่ง Revit ได้พร้อมกัน); อัปเกรด Web Portal ด้วย API /api/cloud-sync/* (รองรับทั้ง Supabase Cloud Live และ Local Relay), Migration 004, Quick Views ฝั่ง Modeler (ทั้งหมด / งานของฉัน / ติดตาม / รอตรวจ / เลยกำหนด), ตัวกรอง Assignee/Priority, ปุ่มเปลี่ยนครบ 5 สถานะ (รวม Closed สำหรับ Assignee/Admin), ซูม 3D โฟกัสเมื่อคลิก #ElementID, วางรูป After ด้วย Ctrl+V และกระดิ่งแจ้งเตือนสดบน Header\r\n"
                + "• v3.6.1.0: โฉมใหม่ Activity Timeline แบบ A+B (Navisworks & Revit) & รวมชุดแก้ไข v3.6.0.x — ออกแบบช่องไทม์ไลน์ใน Team Activity Center ใหม่ทั้งหมดด้วยเส้น Timeline แนวตั้ง (GDI+), จัดกลุ่มแยกตามวันที่, การ์ดติดป้ายหมวดสี (COMMENT / STATUS / MEDIA / UPDATE / CREATED) พร้อมแถบสีด้านซ้าย, ไฮไลต์ชื่อ @Mention ในคอมเมนต์, แคปซูลเปลี่ยนสถานะ, แสดงค่า Old → New ชัดเจนเมื่อแก้ฟิลด์เดี่ยว (เช่น Assignee), ชิปกรอง (ทั้งหมด / ความคิดเห็น / สถานะ & ประวัติ / ยุบซ้ำ) และรวมรายการบันทึกซ้ำ/Setup ตอนสร้างให้คลิกกางดูได้; รวมปุ่ม About บน Navisworks Ribbon (v3.6.0.1) และแก้ปุ่ม + Photo (After) ฝั่ง Revit (v3.6.0.2)\r\n"
                + "• v3.6.0.2: แก้ไขตัวอักษรปุ่ม '+ Photo (After)' / 'Send Reply' ฝั่ง Revit ถูกตัดขอบบน — เพิ่มความสูงแถบตอบกลับฝั่ง Revit จาก 52px เป็น 66px และปรับความสูงปุ่ม '+ แนบรูป After' และ 'ส่งคำตอบ' เป็น 28px เท่ากัน (Padding บน-ล่าง 0px, จัดกึ่งกลางแนวตั้ง และตั้ง UseMnemonic=false) เพื่อไม่ให้หัวตัวอักษรภาษาอังกฤษหรือสระบนภาษาไทยถูกตัด\r\n"
                + "• v3.6.0.1: ปุ่ม About บนแถบ Ribbon ของ Navisworks — ย้ายปุ่ม 'เกี่ยวกับ BIM Issue Manager' ออกจากเมนู ☰ Tools ไปวางเป็นปุ่มหลักบนแท็บ Ribbon 'BIM Issue Manager' (กลุ่ม Info) พร้อมไอคอนใหม่ในโทน UiTheme เพื่อเปิดดูเวอร์ชัน สถานะฐานข้อมูล คู่มือ และประวัติการพัฒนาได้ทันทีแม้ยังไม่เปิดหน้าต่าง DockPane\r\n"
                + "• v3.6.0.0: ระบบระบุบทบาทภาพ Before / After อย่างชัดเจน (Option B, SQLite Schema v21) — เพิ่มคอลัมน์ ImageRole ('Before' / 'After' / None) ในฐานข้อมูล SQLite Schema v21 (พร้อม Backfill ภาพเก่าอัตโนมัติ) และการซิงก์บทบาทภาพข้ามไฟล์ .bimsync แบบรองรับแพ็กเกจเวอร์ชันเก่า; อัปเกรดหน้าต่างจัดการรูปภาพทั้ง Navisworks และ Revit ด้วยป้ายสี BEFORE / AFTER ✓ / REF บนการ์ด, ปุ่ม Set Before / Set After (พร้อมเมนูคลิกขวาเปลี่ยนบทบาทภาพ), ปุ่ม '+ เพิ่มไฟล์ภาพ / + เพิ่มภาพหลังแก้...', การเปลี่ยนชื่อปุ่มอัตโนมัติเป็น 'จับภาพหลังแก้ (After)' / 'แนบรูปหลังแก้' พร้อมข้อความยืนยันทันที และป้ายสถานะพร้อมเทียบ (Snapshots (N) · ✓ B/A) ในหน้า Detail ฝั่ง Revit; รวมถึงใช้หลักจับคู่ Before / After เดียวกันทั้งหน้า Wipe Compare, รายงาน Print/HTML และ Meeting Pack พร้อม Hover Tooltips ไทย/อังกฤษครบชุด\r\n"
                + "• v3.5.0.0: ยกเครื่องชุดเอกสารประชุม BIM Meeting Pack ครบ 6 ฟีเจอร์ใหญ่ — (1) ปุ่ม 'เลื่อนไปประชุมครั้งถัดไป →' คลิกเดียวยกนัดหน้าขึ้นมารอบปัจจุบัน เก็บสถิติฐาน บวกเลขรอบประชุมและ +7 วัน พร้อม Undo; (2) เปิด AutoFilter หัวตารางและตั้งค่า Print-Ready แนวนอน 1 หน้ากว้าง ซ้ำหัวตาราง (_xlnm.Print_Titles) และเลขหน้า Page X of Y; (3) เลือกขอบเขต Issue (ทั้งหมด / Active / 7 วัน / ตัวกรองหน้าหลัก), เลือกส่งออกครบทั้ง 6 ชีต (แก้คำเก่าที่เขียนว่า 5 ชีต), เพิ่มคอลัมน์ Priority, Watchers ([MEP]/[ST]) และรูปคู่ Before / After ทั้งแบบ Place in cell และ Floating; (4) สรุปผลต่างเทียบสัปดาห์ก่อน (WoW Delta) ใน Overview + Sheet 2 และฝังกราฟ Excel จริง (Bar + Line) ใน Sheet 6 Weekly KPI Trend; (5) ปุ่ม Sync จากทำเนียบทีม + Role Dropdown เติม Department อัตโนมัติแบบ Read-Only + Rich Hover Tooltips (EN/TH); และ (6) ส่งออกแบบชุดเดียวจบ (คัดลอก Action Digest LINE/Teams ลงคลิปบอร์ด + ส่งออกไฟล์ย่อยแยกตาม Role / Department เช่น _MEP, _ST, _AR)\r\n"
                + "• v3.4.2.2: ปรับสมดุลการจัดวางช่อง User Identity ในหน้า Settings (Revit & Navisworks) — จัดตารางข้อมูลผู้ใช้งานแบบ 2×3 ให้สมมาตรด้วยความสูงแถวเท่ากัน 34px พร้อมแถว filler กันแถวล่างยืดเกิน, ตั้งความกว้าง Label ซ้าย-ขวา 124px เท่ากัน, จัดกึ่งกลางแนวตั้งครบทั้ง 6 ช่อง, ปรับกรอบ Dropdown ช่อง Role ให้คมชัดตรงแนวเดียวกับช่องกรอกอื่น และใช้สีพื้นหลัง SurfaceAlt ที่สม่ำเสมอสำหรับช่อง Read-Only\r\n"
                + "• v3.4.2.1: แก้การแสดงผล Hover Tooltip ในเมนู Tools และปรับความเนียนหน้าจอ — เปลี่ยนตัวแสดงผล MenuRichToolTipController เป็น TopMost Popup แบบไม่แย่งโฟกัส (Non-Activating) ทำให้ Hover Tooltip ทุกเมนูใน Tools / Import / Export (Navisworks) และเมนู Overflow (Revit) เด้งแสดงผลได้แม่นยำทั้งซ้ายและขวาจอโดยไม่โดนเมนูบัง; ปรับความสูงปุ่ม + Add Preset และ + Add Member ให้เท่าช่องกรอกข้างเคียงพร้อม Tooltip; แก้กล่องตัวเลขกลาง Donut Chart ใน Dashboard ไม่ให้คำว่า 'issues' บัง/ตัดตัวเลข; และจัดขอบ Description, Comments, ช่อง Add a comment... และปุ่ม Post ให้ตรงแนวชิดขอบเสมอกัน\r\n"
                + "• v3.4.2.0: ปรับโฉม Hover Tooltip เมนู, การ์ดแจ้งเตือน Option 4, คุมสิทธิ์ Role/Identity และทำเนียบทีมกลาง — เพิ่มการ์ด Hover Tooltip (EN/TH) เมื่อชี้ทุกเมนูใน Navisworks (Tools / Import / Export) และเมนู Overflow ของ Revit (พร้อมแก้ && ในชื่อเมนู Team Directory); ปรับการ์ด Activity Notification Popover (Navisworks & Revit) เป็นแบบที่ 4 ย้าย Details › ไปมุมขวาบน, แสดง Status Transition Pill สีสถานะ + เวลาล่างซ้าย, ปุ่ม Go to Issue ↗ ล่างขวา และแก้บั๊กตัดคำเวลา '1d a...'; ล็อกช่อง Windows Account และช่อง Department / Code ให้เป็น Read-Only ที่ดึงค่าอัตโนมัติจาก Role Dropdown ทั้งในหน้า Team Directory และ Settings → User Identity (Navisworks & Revit), เพิ่มปุ่ม Unlink PC สำหรับ Team Admin (กันปลดผูกเครื่องตัวเอง), ตัดแถว Quick Preset ที่ซ้ำซ้อนและตัด Renumber issues... ออกจากเมนู Tools เพื่อรักษาเลขอ้างอิงทีมข้าม OneDrive Sync รวมถึงรวมชุดแก้ไข v3.4.1.1 (Watcher canonicalization & ตัวกรอง @Mentions)\r\n"
                + "• v3.4.1.0: ตัวเลือกผู้ติดตามแบบ Hybrid ตามสายงาน (Mode C) — อัปเกรดเมนู Pick... ในช่อง Watchers ทั้ง Navisworks และ Revit ให้เลือกติดตามเป็น Tag สายงานอัตโนมัติ ([MEP], [ST], [AR] ฯลฯ รวมถึงสายงานที่ยังไม่มีคน และกลุ่มด่วน [ALL-MEP] / [ADMINS]) พร้อมเมนูย่อยแตก Tag เป็นรายชื่อคนเมื่อต้องการยกเว้นบางบุคคล, คำนวณสิทธิ์ Watcher และแท็บ Watching ใน Revit ตามรายชื่อทีมล่าสุดอัตโนมัติ (โดยยังล็อกสิทธิ์เปลี่ยน Status ตามเดิม), รองรับกรอง Watchers ตามสายงาน + Tooltip รายชื่อสมาชิกในหน้า Detail และเพิ่มช่อง Watchers พร้อมปุ่มเลือกในหน้าสร้าง Issue ของ Revit\r\n"
                + "• v3.4.0.0: แนวโน้มรายสัปดาห์ & KPI, สร้างประเด็นจาก Revit, Action Digest 1 คลิก, @Mention ในคอมเมนต์ และกฎ Auto-Assign Clash — เพิ่มแท็บ 'แนวโน้มรายสัปดาห์ & KPI' (กราฟเปิดใหม่ vs ปิดงาน & ค้างสะสม + ตารางแยกรายฝ่าย) ใน Dashboard และชีตที่ 6 'Weekly KPI Trend' ใน Meeting Pack (.xlsx); เพิ่มปุ่ม '+ สร้างใหม่' บน DockPane และ Ribbon ฝั่ง Revit เพื่อดึง Element ID ชิ้นงาน Host/Link, พิกัดหมุด 3D, มุมกล้อง และภาพ 3D Snapshot อัตโนมัติ (ตั้งค่าเริ่มต้น Draft สำหรับ Modeler); เพิ่มเมนู Export ▾ → 'สรุปงานค้าง 1 คลิก (LINE / Teams)' และ 'ส่งออก Excel แยกไฟล์รายทีม'; เพิ่มตัวช่วยพิมพ์ @Mention อัตโนมัติจากทำเนียบทีมในช่องคอมเมนต์ทั้ง Navisworks & Revit พร้อมแท็บ [@Mentions] และป้ายแจ้งเตือนในกระดิ่ง (ไม่แท็กผิดเป็นอีเมล @); เพิ่มหน้าต่างตั้งกฎ 'Clash Test → ผู้รับผิดชอบ & ความสำคัญอัตโนมัติ' ที่ซิงก์ร่วมกันผ่าน team_directory.json ใน Batch Clash Import; และจัดเรียงสไลด์ Presentation Mode จาก ISSUE-001 → N พร้อมแถบตัวเลือก 2 แถวไม่ตกขอบ\r\n"
                + "• v3.3.0.0: เปรียบเทียบภาพ ก่อน/หลัง (Wipe Slider), โหมดนำเสนอประชุม (Presentation Mode) และตรวจปิด Clash อัตโนมัติหลังอัปเดตโมเดล — เพิ่มหน้าต่างเปรียบเทียบภาพ ก่อน/หลัง แบบ Side-by-Side และ Wipe Slider ที่ลากเปรียบเทียบได้ทั้งฝั่ง Navisworks และ Revit พร้อมปุ่ม อนุมัติปิดประเด็น (Approve Fix & Close) ตามสิทธิ์ และตัวเลือกแสดงรูปคู่ ก่อน/หลัง ในรายงาน Print/HTML; เพิ่มแถบ Meeting Presentation Mode แบบลอยตัวจาก Toolbar, เมนู ☰ Tools และคลิกขวาประเด็น เพื่อเลื่อนสไลด์ทีละข้อ ซูม/Isolate อัตโนมัติ ข้ามข้อ Closed เปลี่ยนสถานะ เปิดเทียบภาพ และบันทึกมติประชุมทันที; และเพิ่มแถบแจ้งเตือนสีเขียว + หน้าต่าง ตรวจสอบ Clash ที่แก้ไขแล้วและปิดงานเป็นชุด เพื่อคัดกรองผล Navisworks Clash ที่เปลี่ยนเป็น Resolved/Approved คู่กับภาพยืนยันและสิทธิ์ผู้รับผิดชอบก่อนปิดงานและซิงก์\r\n"
                + "• v3.2.14.0: แจ้งเตือน Viewpoint ค้าง Save .nwf, ระบบ Auto-Save .nwf อัจฉริยะ และกู้คืน Draft ในหน้าต่างแก้ไข — เพิ่มการแสดงผลแบบ Responsive Option A (แต้มสีส้มปุ่ม View ↗ + จุดเตือน และป้าย ⚠ รอ Save .nwf ในแถบ Activity ของการ์ด, แถบ Sticky Save ด้านบนเมื่อจอแคบ และลิงก์บน StatusBar เมื่อจอกว้าง); เพิ่มตัวเลือกบันทึกไฟล์ .nwf อัตโนมัติแบบหน่วงเวลา (15 วิ / 30 วิ / 60 วิ / หลัง Batch Import) พร้อมปุ่มพัก/ทำต่อ รวมจังหวะ Batch ป้องกันไฟล์ถูกล็อกบน OneDrive และจำกัดเฉพาะไฟล์ .nwf เท่านั้น (ไม่ยุ่งกับ .nwd หรือ Read-Only); พร้อมระบบบันทึกและกู้คืน Draft อัตโนมัติใน Issue Editor ที่มีแถบ กู้คืน Draft / ลบทิ้ง เคารพสิทธิ์สถานะ และลบ Draft ทิ้งเมื่อกด Cancel\r\n"
                + "• v3.2.13.0 — แก้การกู้คืนข้อมูลและป้องกันไฟล์แนบต้นฉบับ ปรับ OneDrive Sync ให้คงประวัติการลบ ลำดับภาพ ผลการแก้ข้อมูลขัดแย้ง และทำเนียบทีมแยกตามโครงการ แก้สิทธิ์ Clash หมุด 3D การแก้ประเด็น Activity Center และ Dashboard รวมถึงการเลือกหมุดและซูมใน Revit\r\n"
                + "• v3.2.12.0: ปรับปรุงระบบ Import ทั้งหมดให้สอดคล้องและสมบูรณ์ — แก้ Excel Re-import ไฟล์โมเดลเดิมที่มี ViewpointReference ไม่ให้ชน error 'Issue identity conflict', แสดง Duplicate - skipped ตั้งแต่หน้า Preview สำหรับ GUID ซ้ำ, ตัดคอลัมน์เวลา/คอมเมนต์ออกจากการแฮช ID, นำเข้า Revit Element IDs + ผู้สร้าง/แก้ไข/ปิดงาน, รองรับ Priority/Visibility/SourceType ภาษาไทย และแปลง RootCause/Team Directory เป็นค่ามาตรฐาน; เพิ่มการตรวจ Database/สิทธิ์เขียนและกระตุ้น OneDrive Sync อัตโนมัติหลังนำเข้าครบทั้ง Excel, BCF, Clash, Viewpoints และ SyncHub; อัปเกรด BCF 2.1 Import ให้อ่าน <Selection> เป็น ElementRefs โดยไม่แจ้งเตือนเท็จ, รองรับไฟล์ .bcfzip, ตั้ง CoordinateMode ตามโมเดล และแสดง DueDate/Level/Location/Elements ในหน้า Preview; แปลงชื่อ Assignee/Watchers ผ่านทำเนียบทีมใน Batch Clash/Viewpoint; ให้ Manual .bimsync Merge team_directory.json ได้แม้เลือก Issue 0 รายการ พร้อมขยายรายละเอียด Inspector; คง GUID เดิมตอนนำเข้า Custom Fields XML + Atomic Save + รองรับ Priority ภาษาไทยใน Template; ตรวจความถูกต้อง Clash XML ทันทีใน Meeting Pack; และปรับดีไซน์ Excel/BCF Preview ตาม UiTheme\r\n"
                + "• v3.2.11.0: ปรับปรุงระบบ Export ครบชุด & ปุ่มสลับภาษา EN/TH บน Header — เพิ่มปุ่มแคปซูลสลับภาษา EN/TH ทันทีบนแถบ Header ทั้งฝั่ง Navisworks และ Revit ข้างปุ่มตั้งค่า; แก้บัคส่งออก Excel โหมดภาษาไทยให้นำเข้ากลับได้ทันที (ส่งออกค่า Status มาตรฐานภาษาอังกฤษ พร้อมรองรับการนำเข้าทั้งไทยและอังกฤษ), ข้ามรูปภาพที่ไฟล์หายพร้อมแจ้งจำนวนเตือนแทนการหยุด Export, เพิ่ม 8 คอลัมน์ข้อมูล v3.0–v3.2 (Revit Element IDs, ผู้สร้าง/ผู้แก้ไข/ผู้ปิดงาน, เวลาสร้าง/แก้ไข/ปิด, คอมเมนต์ล่าสุด) + Custom Fields ในไฟล์ Template; ปรับรายงาน Print/HTML Report ให้ครบ 5 สถานะตามสี UiTheme ทั้ง CSS และกราฟ 5 แท่ง พร้อมดึงชื่อผู้จัดทำ (Display Name), ป้ายชื่อทีม [Code] และข้อมูล Root Cause/Element IDs; อัปเกรด BCF 2.1 ให้ส่งออก/นำเข้าชื่อผู้สร้าง-แก้ไขจริง, DueDate, Level/Location, CameraPose Fallback เมื่อไม่มี Viewpoint และ <Selection> ElementRefs; ปรับ Meeting Pack (.xlsx) ให้กรองเฉพาะ Published เป็นค่าเริ่มต้น (เพิ่มตัวเลือก รวม Draft), เขียนไฟล์แบบ Atomic ปลอดภัย, รองรับ 2 ภาษา EN/TH ครบทั้ง 5 ชีต พร้อม Assignee ทีมกลาง + Revit IDs + ผู้บันทึก/ปิดงาน; แนบและรวม team_directory.json + CoordinateMode ในไฟล์ .bimsync แบบ Manual; และแก้ข้อความ Tooltip เป็น Print/PDF/HTML\r\n"
                + "• v3.2.10.0: ระบบ Hover Tooltip แบบการ์ด UiTheme (หน่วง 1200ms) & ปรับปรุงหมุด/ซูม 3D ฝั่ง Revit — ยกระดับคำอธิบายปุ่มเมื่อวางเมาส์ค้าง (1200ms) ครบทุกปุ่ม ป้ายสถานะ ตัวกรอง และแถบคำสั่งทั้งฝั่ง Revit และ Navisworks ด้วยการ์ด UiTheme OwnerDraw (พื้นขาว แถบซ้าย #0F6CBD หัวข้อหนา + คำอธิบาย + 💡 เคล็ดลับ รองรับไทย/อังกฤษ); แก้หมุด 3D จมในโมเดลทึบด้วยการดึงหมุดตามแนวกล้อง (Camera-Ray Depth-Pull) และรองรับโหมด RealisticWithEdges; บังคับให้ Zoom 3D และ Section Box สลับไปวิว 'BIM Issue View' เสมอ; และคงสถานะ Section Box เดิมไว้เมื่อกด Zoom 3D เพื่อเล็งกรอบด้วย ZoomAndCenterRectangle\r\n"
                + "• v3.2.9.0: แยกปุ่ม ซูม 3D กับ ตัด Section Box (Split Button) ฝั่ง Revit — แยกการทำงานปุ่ม ซูม 3D (รวมถึงปุ่ม View ↗, ดับเบิลคลิกการ์ด, แถบแจ้งเตือนกระดิ่ง และคำสั่ง Ribbon) ให้ปิด Section Box อัตโนมัติแล้วซูมเข้าตำแหน่งประเด็นด้วย ZoomAndCenterRectangle โดยยังเห็นบริบทอาคารครบ และทำงานบน 3D View ปัจจุบันได้ทันที (สลับไป BIM Issue View เฉพาะตอนอยู่หน้าแปลน 2D); เพิ่มปุ่ม Split Button 'ตัด Section Box | ▾' ข้างปุ่ม ซูม 3D สำหรับเลือกระยะตัด ±1.5 ม., ±3.0 ม., ±5.0 ม., ตัดพอดี Element และปุ่มปิด Section Box\r\n"
                + "• v3.2.8.0: ปุ่มกระดิ่งแจ้งเตือน, แถบ Notification Popover แบบกะทัดรัด & ปรับ UI แถบ Batch Action (Navisworks & Revit) — เพิ่มปุ่มกระดิ่งแจ้งเตือน Style 1 พร้อมป้ายตัวเลขยังไม่อ่านบนแถบหัวข้อทั้งฝั่ง Navisworks และ Revit (นำปุ่ม Activity เดิมออกจาก Toolbar); เพิ่มแถบ Notification Popover แบบกะทัดรัด (Style B) มีแท็บ ทั้งหมด | ยังไม่อ่าน (N), หมวด ใหม่ / ก่อนหน้านี้, ปุ่มอ่านแล้วทั้งหมด และเมนู ⋯, คลิกแถวเพื่อกระโดดไปประเด็น + มาร์กอ่านแล้วทันที และคลิกปุ่ม ดูรายละเอียด › / ด้านล่างเพื่อเปิด Team Activity Center ตรงไปยังประเด็นนั้น; ปรับขนาดปุ่ม เลือกผู้ติดตาม ใน Batch Edit และจัดแถบ Batch Action สูงเท่ากัน 28px แถวเดียวพร้อมเมนู เพิ่มเติม ▾ แบบ Responsive\r\n"
                + "• v3.2.7.0: เชื่อมระบบทำเนียบทีมกลาง (Team Directory) ครบทุกหน้า & ความเสถียรฝั่ง Navisworks/Revit — เชื่อมปุ่มเลือกสมาชิก/ตำแหน่งจาก Team Directory ในหน้า Batch Edit (เลือกผู้รับผิดชอบและติ๊กผู้ติดตามหลายคน), แม่แบบ Issue Templates, Batch Clash & Viewpoint Imports, คลิกขวา Clash Detective → Create BIM Issue, ตัวกรอง Watchers, รีเฟรชตารางทันทีหลังแก้ Settings, เทียบตัวตนใน Navisworks อัตโนมัติสำหรับล็อกสิทธิ์ Status, ช่อง Prepared by ใน Report Builder, ผู้บันทึก (Recorder & Role) ใน Meeting Pack และรวมชื่อบุคคลเดียวกัน + แสดงป้าย [Code] ใน Dashboard & Team Activity; รวมการแก้ปุ่ม Settings ไม่ตกขอบ, การแสดงผลหมุด 3D & ปุ่ม View ↗ คลิกเดียวใน Revit และการดึงข้อมูล Issue อัตโนมัติเมื่อเปิดไฟล์ใน Navisworks\r\n"
                + "• v3.2.6.0: ระบบปรับแต่งหมุด 3D Pushpins ร่วมกันทั้ง Navisworks & Revit, โฉมใหม่หน้า Settings และการซูม 3D กึ่งกลางหมุด (±3.0 ม.) — แยกแท็บ 'หมุด 3D (Pushpins)' พร้อมตัวอย่างแสดงผลสดคู่กับตัวอย่าง Clash Isolate ในหน้า Settings (เลือกรูปทรงหมุดได้ 4 แบบ: Lollipop, Teardrop, Hexagon, Pill, ปรับขนาด S/M/L, รูปแบบตัวเลข #1 / IS-01 / ซ่อนเลข, เป้ากากบาท (+), โหมดหันหน้าเข้าหากล้อง Billboard / World-Z และกำหนดสีแยกตาม 5 สถานะ); ยกระดับหมุด 3D ใน Revit ให้หน้าตาตรงกับ Navisworks 100% พร้อมตัวเลขคมชัดและสีสดครบทุกโหมดแสดงผล (Shaded, Consistent Colors, Textures, Hidden Line, Wireframe); เพิ่มการยิงเรย์จับพิกัดหมุดอัตโนมัติเมื่อเปิดฟอร์มสร้าง Issue โดยตรงใน Navisworks และแก้การแปลงพิกัด Shared → Internal ให้ตัด Section Box (±3.0 ม.) ตรงตำแหน่งหมุดใน Revit แม่นยำ\r\n"
                + "• v3.2.5.0: ความแม่นยำการปักหมุด 3D, การจัดกรอบ Zoom 3D ใน Revit และการซิงก์ Update Pin ทันที — จัดลำดับความสำคัญให้อ่านเลขจากแท็บ Element ID (LcRevitId) และโหนด LcRevitComposite ชั้นนอกสุดเป็นอันดับ 1 แทนแท็บ Structural Material / Type / Level / Phase, แก้การอ่านชื่อไฟล์โมเดลและ Category, กันการจับคู่ Material/ElementType/View ใน Revit, ปรับ Zoom 3D เป็น ShowElements + ZoomToFit() พร้อมข้อความแจ้งสถานะการจับคู่ชัดเจน และอัปเดตให้ปุ่ม Update pin / Auto-center อัปเดต ElementRefs, ขยับ UpdatedAtUtc และดันซิงก์พิกัด/Element ID ใหม่ไป Revit อัตโนมัติทันที\r\n"
                + "• v3.2.4.0: ยกระดับ Zoom 3D & จับคู่ Revit Element ID จาก Clash, ปรับโฉมหน้า Team Activity Center และเสริมความเสถียร OneDrive Auto-Sync — แก้การดึงเลข Revit Element ID (#...) จากโหนด ClashResult แบบ detached ใน Navisworks 2026/2027 พร้อม Auto-Backfill ตอน Sync, รองรับ Fallback จับคู่ Element ID แม้ชื่อไฟล์ .nwc/.rvt ต่างกัน, ยึดโหมดพิกัด Shared/Internal ของ Revit ทันที, ใช้ซ้ำวิว 'BIM Issue View' โดยไม่สร้างวิวซ้ำ, เล็งกล้องและหมุด 3D เกาะกับ Element จริง และจัดแถบ REVIT ELEMENTS พร้อม Tooltip ไม่ให้สโครลบาร์บัง; ยุบการ์ด Team Activity เป็น 1 Issue = 1 การ์ด พร้อมไทม์ไลน์กิจกรรม, Scroller แนวตั้งทั้งฝั่ง Preview, ภาพ Preview คมชัดความละเอียดสูง (HighQualityBicubic) และแก้ตัวหนังสือ/KPI ตกขอบ; เสริมความเสถียร OneDrive Sync สำหรับ Group Clash, Issue ที่ลบแล้วสร้างใหม่, กัน Sync Error จาก Tombstone เก่า และแก้เมนูเลือกผู้รับผิดชอบ/ผู้ติดตาม\r\n"
                + "• v3.2.3.0: ศูนย์รวมความเคลื่อนไหวทีม (Team Activity Center 2-Pane Modal) & ป้ายเน้นผู้กระทำล่าสุด — ติดตามว่าใครเพิ่งสร้าง Issue ใหม่ เปลี่ยน Status หรือคอมเมนต์ล่าสุดได้ทั้งใน Navisworks & Revit พร้อม Avatar สีแยกตามชื่อคน, ป้าย NEW / STATUS ↻ / 💬 ใหม่ บนการ์ด, สรุปชื่อคนทำตอน Sync, ตัวเลือกเรียงตาม Updated/Created และเวลา Local Time ใน History\r\n"
                + "• v3.2.2.1: แก้ไขอาการ Navisworks เด้ง Crash ตอนปิดโปรแกรม — แก้ลำดับ Dispose ของ WinForms ToolTip กับตัวอัปเดตสถานะ OneDrive Auto-Sync, เพิ่มการป้องกัน UI และ background sync ระหว่างปิด DockPane, และป้องกันการเรียกใช้ C++/COM hook หรือ Overlay ระหว่าง Navisworks กำลังปิดตัว\r\n"
                + "• v3.2.2.0: ระบบผู้คุมทีม (Team Admin ระดับ 1) & คุมสิทธิ์ใน Navisworks — กำหนดสิทธิ์ Admin รายบุคคลใน team_directory.json พร้อม Auto-Bootstrap และป้องกันการปลด Admin คนสุดท้าย, Non-Admin แก้ไขได้เฉพาะโปรไฟล์ตัวเอง, ล็อกการเปลี่ยน Status ใน Navisworks (Admin = ทุกใบ · Non-Admin = เฉพาะใบที่เป็น Assignee) และล็อกการลบ Issue (Admin = ลบได้ทุกใบ · Non-Admin = ลบได้เฉพาะ Draft ของตัวเอง)\r\n"
                + "• v3.2.1.0: ปรับโฉมแถบเครื่องมือ Navisworks — เปลี่ยนปุ่ม Tools เป็นปุ่มเมนู 3 ขีด (☰) ชิดขวาสุด พร้อมจุดไฟแสดงสถานะ Sync แบบเรียลไทม์, เมนูกางชิดขวาไม่ล้นจอ และทางลัดเข้าหน้า ทำเนียบทีมกลาง & ตำแหน่งมาตรฐาน... โดยตรง\r\n"
                + "• v3.2.0.0: ระบบทำเนียบทีมกลางและตำแหน่งมาตรฐาน (จัดการสมาชิกทั้งทีมและ Role ตั้งต้นรวม BIM Modeler ได้ใน Navisworks พร้อมซิงก์ team_directory.json, ฝั่ง Revit เพิ่ม/แก้ไขเฉพาะตัวตนตัวเอง, เพิ่มคอลัมน์ Email ใน Meeting Pack & Excel, และล็อกสิทธิ์ Status ใน Revit เฉพาะ Assignee โดย Watcher แนบรูป/Capture 3D เสนอแนวทางได้)\r\n"
                + "• v3.1.0.0: ระบบเก็บและซิงก์ชื่อผู้กระทำจริงอัตโนมัติ (ตั้งค่า Display Name ใน Settings, บันทึก CreatedBy / UpdatedBy / ClosedBy / ClosedAtUtc ใน SQLite Schema v20) + ซิงก์ประวัติ IssueHistory ข้ามไฟล์ .bimsync + ปุ่มดู History... ใน Revit และค้นหาจากชื่อผู้สร้าง/ผู้ปิดได้\r\n"
                + "• v3.0.0.0: เพิ่มปลั๊กอิน Autodesk Revit 2025–2027 (BIMIssueManager.Revit — Resolve & Reply, ซูม 3D & ตัด Section Box, ไฮไลท์ Element ทั้ง Host/Link, หมุด 3D Pushpins ด้วย IDirectContext3DServer, ถ่ายภาพ 3D Snapshot ในคลิกเดียว, ตัวติดตั้ง Unified & Standalone) + OneDrive Auto-Sync Channel (.bimsync) + SQLite Schema v19 (CameraPose และแถบ Revit Elements แถวบนสุด Row 0)\r\n"
                + "• v2.4.5.3: ปรับแต่งตาราง Meeting Pack (Tab 1–3) — ขยายคอลัมน์ทุกแท็บให้ชิดขอบขวาเต็มพื้นที่ และเพิ่มคอลัมน์ ลำดับ (#) พร้อมปุ่ม + เพิ่มรายชื่อ และ ↑ / ↓ เลื่อนลำดับรันเลขใหม่อัตโนมัติในหน้า Minutes & Attendees\r\n"
                + "• v2.4.5.2: ปรับหน้าต่างดูรูปภาพ (Double Click) แบบกระชับและ Responsive — เพิ่มปุ่ม จัดการรูปภาพ (Manage Images) ชิดซ้ายคู่กับปุ่ม ปิด (Close) ชิดขวาสุด สลับเข้าโหมดจัดการพร้อมเมนู เพิ่มเติม ▾ และรีเฟรช Thumbnail อัตโนมัติ\r\n"
                + "• v2.4.5.1: ปรับสถานะ Issue 'เปิด (Open)' ให้เปลี่ยน Clash เป็น Active เท่านั้น (Push จาก New → Active อัตโนมัติ โดยยัง Pull New/Active → Open ได้ตามเดิม)\r\n"
                + "• v2.4.5.0: ยกระดับ Meeting Pack (.xlsx) — ดีไซน์รายงาน Navy & รูป Place-in-cell, เพิ่มอาคารจากไฟล์ Clash XML ได้โดยตรงพร้อมป้องกันการทับแถว Active, จัดการ/เลือกหลายบทบาทจาก Roles Directory, กู้คืนการขึ้นบรรทัดใหม่ของวัตถุประสงค์ และ เพิ่ม/ย้ายขึ้น-ลง/ลบวาระพร้อมรันเลขใหม่อัตโนมัติ\r\n"
                + "• v2.4.4.0: เพิ่มเมนู Filter ด้วยสาเหตุหลัก (Root cause ▾) รองรับ Multi-select ค่ามาตรฐาน/พิมพ์เอง/ไม่ระบุ, เมนูเพิ่มเติมเมื่อจอกว้าง/แคบ และการบันทึกใน Saved Views");
        }

        private string ResolvePackagedPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                return null;
            }

            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(_installDirectory))
            {
                candidates.Add(Path.Combine(_installDirectory, relativePath));
                var dir = new DirectoryInfo(_installDirectory);
                for (int i = 0; i < 4 && dir.Parent != null; i++)
                {
                    dir = dir.Parent;
                    candidates.Add(Path.Combine(dir.FullName, relativePath));
                }
            }

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private void OpenPackagedDocument(string relativePath, string friendlyName)
        {
            var resolved = ResolvePackagedPath(relativePath);
            if (string.IsNullOrEmpty(resolved))
            {
                MessageBox.Show(
                    this,
                    Loc.TextFormat(
                        "Could not locate {0} in the installation folder.",
                        "ไม่พบไฟล์ {0} ในโฟลเดอร์ติดตั้งปลั๊กอิน",
                        friendlyName),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(resolved) { UseShellExecute = true });
            }
            catch (Win32Exception ex)
            {
                ShowLaunchError(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ShowLaunchError(ex.Message);
            }
        }

        private void OpenChangelogViewer()
        {
            var path = ResolvePackagedPath("CHANGELOG.md");
            var content = !string.IsNullOrEmpty(path)
                ? File.ReadAllText(path, Encoding.UTF8)
                : BuildHighlightsText();

            using (var viewer = new Form
            {
                Text = Loc.Text("BIM Issue Manager — Release Notes (CHANGELOG)", "BIM Issue Manager — ประวัติเวอร์ชัน (CHANGELOG)"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(760, 560),
                MinimumSize = new Size(560, 400)
            })
            {
                UiTheme.ApplyForm(viewer);

                var box = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Both,
                    WordWrap = true,
                    Dock = DockStyle.Fill,
                    BackColor = UiTheme.Surface,
                    ForeColor = UiTheme.Ink,
                    Font = UiTheme.BodyFont,
                    BorderStyle = BorderStyle.FixedSingle,
                    Text = content.Replace("\r\n", "\n").Replace("\n", Environment.NewLine),
                    SelectionStart = 0,
                    SelectionLength = 0
                };

                var host = new Panel
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(12)
                };
                host.Controls.Add(box);

                var closeBtn = new Button
                {
                    Text = Loc.Get("Common.Close"),
                    DialogResult = DialogResult.OK
                };
                UiTheme.StylePrimaryButton(closeBtn);
                closeBtn.MinimumSize = new Size(84, 30);

                var bottom = new Panel
                {
                    Dock = DockStyle.Bottom,
                    Height = 48,
                    BackColor = UiTheme.Surface,
                    Padding = new Padding(12, 8, 12, 8)
                };
                closeBtn.Dock = DockStyle.Right;
                bottom.Controls.Add(closeBtn);

                viewer.Controls.Add(host);
                viewer.Controls.Add(bottom);
                viewer.CancelButton = closeBtn;
                viewer.AcceptButton = closeBtn;
                viewer.ShowDialog(this);
            }
        }

        private void OpenEmailOrCopy()
        {
            try
            {
                Process.Start(new ProcessStartInfo("mailto:" + DeveloperEmail) { UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                CopyToClipboardSafe(DeveloperEmail);
                MessageBox.Show(
                    this,
                    Loc.TextFormat("Email copied to clipboard: {0}", "คัดลอกอีเมลไปยังคลิปบอร์ดแล้ว: {0}", DeveloperEmail),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private static void CopyToClipboardSafe(string text)
        {
            try
            {
                Clipboard.SetText(text ?? string.Empty);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }
        }

        private void ShowLaunchError(string detail)
        {
            MessageBox.Show(
                this,
                Loc.TextFormat("Could not open item: {0}", "ไม่สามารถเปิดรายการได้: {0}", detail),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }
}
