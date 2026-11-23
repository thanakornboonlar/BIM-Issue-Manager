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
                "• v3.2.3.10: Sharp Team Activity Preview Image Fix — Loaded full-resolution issue snapshots directly in Team Activity Center Preview (up to 960×540 aspect-preserved with HighQualityBicubic rendering and LRU cache) instead of stretching tiny 64×48 / 72×54 card thumbnails across both Revit and Navisworks\r\n"
                + "• v3.2.3.9: Deleted-Issue Sync Error Fix — Skipped already-tombstoned issue GUIDs when analyzing older un-archived .bimsync channel packages so Revit/Navisworks auto-sync no longer loops on 'Issue was deleted. Reopen sync preview.' while still blocking deleted GUID resurrection and importing live issues cleanly\r\n"
                + "• v3.2.3.8: Responsive Preview Vertical Scroller (Team Activity) — Enabled smooth vertical scrolling across the entire Preview pane with auto-sized Activity Timeline & Description blocks and mouse-wheel forwarding so timeline cards never squish on shorter windows\r\n"
                + "• v3.2.3.7: Team Activity Card Text Rendering Fix — Fixed missing text on activity cards below the first row (e.Index >= 1) by resetting GDI+ transform and drawing BufferedGraphics cards in item-local (0, 0) coordinates so GDI TextRenderer aligns with card frames\r\n"
                + "• v3.2.3.6: Grouped Team Activity Cards (1 Issue = 1 Card) — Consolidated multiple setup steps (Created, Clash import, Images, ViewpointReference) and lifecycle updates into a single card per issue in Team Activity Center (Navisworks & Revit), added full per-issue Activity Timeline in the Preview pane, and aligned unread badges/KPIs to count distinct unread issues\r\n"
                + "• v3.2.3.5: Recreated Clash Sync & Auto-Recovery Fix — Released deleted source tombstones during peer sync so issues deleted and recreated from the same Clash/Group Clash sync cleanly to Revit (while preserving deleted GUID protection), applied tombstone deletes before new inserts in the same .bimsync package, auto-retried previously interrupted SyncPackages entries on Revit, isolated corrupt packages in the pull loop, auto-applied non-conflicting new issues alongside conflicts, and added Group Clash snapshot/viewpoint fallbacks\r\n"
                + "• v3.2.3.4: Group Clash Sync & Spatial Fallback Fix — Added startup unpushed-issue detection, auto-retry & close flush in OneDriveAutoSyncCoordinator, sanitized invalid XML control characters in .bimsync export, added ClashResultGroup fallback to RepresentativeResult/child center & bounds for Revit pins/grids, and deferred Revit pane refresh when background sync runs before pane open\r\n"
                + "• v3.2.3.3: Assignee & Watchers Picker Fix — Fixed ObjectDisposedException ('ContextMenuStrip') when picking Assignee/Watchers in the Issue Editor (including creating an issue from Clash Detective) by safely reusing and disposing picker menus with the dialog\r\n"
                + "• v3.2.3.2: Team Activity & Issue Card UI Polish — Fixed KPI card bottom clipping in Team Activity Center, cleaned up Preview empty state & spacing, fixed missing '&' button text (UseMnemonic = false), and increased IssueCardListBox card heights for Actor Spotlight\r\n"
                + "• v3.2.3.1: Team Activity Center Crash Fix — Fixed WinForms SplitContainer initial size ordering before setting SplitterDistance, added GDI clip-state save/restore & safe error guards when opening Activity\r\n"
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
                "• v3.2.3.10: แก้ภาพหน้า Activity Preview ไม่ชัด — โหลดภาพต้นฉบับความละเอียดสูงโดยตรงในหน้า Preview ของ Team Activity Center (คงสัดส่วนเดิมสูงสุด 960×540 พร้อมเรนเดอร์แบบ HighQualityBicubic และจัดการแคชอัตโนมัติ) แทนการนำ thumbnail การ์ดขนาดเล็ก 64×48 / 72×54 มายืดขยาย ทั้งฝั่ง Revit และ Navisworks\r\n"
                + "• v3.2.3.9: แก้ปัญหา 'Sync Error: Issue was deleted. Reopen sync preview.' — ข้ามรายการ Issue ที่ GUID ถูกลบไปแล้ว (อยู่ใน DeletedIssueTombstones) ตอนวิเคราะห์แพ็กเกจ .bimsync เก่าที่ยังค้างในช่องทาง OneDrive ทำให้ไม่วนลูปขึ้น Sync Error ซ้ำๆ โดยยังคงกันไม่ให้ Issue เก่าฟื้นคืนชีพ และนำเข้า Issue อื่นในไฟล์เดียวกันได้ครบ\r\n"
                + "• v3.2.3.8: Scroller แนวตั้งแบบ Responsive ในหน้า Preview (Team Activity) — แยกกล่อง Activity Timeline และคำอธิบายให้ขยายความสูงเต็มที่ตามข้อความจริง พร้อมแถบเลื่อนแนวตั้งทั้งฝั่ง Preview และการส่งต่อ Mouse Wheel เพื่อให้หน้าต่างขนาดเล็กหรือมีประวัติหลายรายการอ่านครบไม่โดนบีบ\r\n"
                + "• v3.2.3.7: แก้ปัญหาตัวหนังสือหายในการ์ดหน้า Team Activity แถวที่ 2 เป็นต้นไป — รีเซ็ต GDI+ transform ของ BufferedGraphics และคำนวณพิกัดวาดการ์ดจาก (0, 0) ภายในแถว เพื่อให้ TextRenderer.DrawText วาดข้อความตรงตำแหน่งในทุกแถวทั้ง Navisworks และ Revit\r\n"
                + "• v3.2.3.6: รวมการ์ดหน้า Team Activity (1 Issue = 1 การ์ด) — ยุบรวมขั้นตอนสร้าง Issue จาก Clash (สร้างใหม่, Clash import, Images, ViewpointReference) และประวัติการอัปเดตให้อยู่ในการ์ดเดียวต่อ 1 Issue ทั้งใน Navisworks & Revit พร้อมแสดงไทม์ไลน์กิจกรรมทั้งหมดของ Issue ในฝั่ง Preview ด้านขวา และนับป้ายยังไม่อ่านตามจำนวน Issue\r\n"
                + "• v3.2.3.5: แก้การซิงค์ Issue ที่ลบแล้วสร้างใหม่จาก Clash เดิม & กู้คืนแพ็กเกจค้างอัตโนมัติ — ปลดล็อก Source Tombstone ตอนรับ Issue ใหม่จาก Clash/Group Clash เดิมฝั่ง Revit (โดยยังกันไม่ให้ GUID เก่าที่ลบไปแล้วฟื้นคืนชีพ), ย้ายการลบตาม Tombstone ไปทำก่อนการเพิ่ม Issue ใหม่ในแพ็กเกจเดียวกัน, กู้คืนและลองนำเข้าแพ็กเกจ .bimsync ที่เคยค้างใน SyncPackages ให้อัตโนมัติ, แยก Error รายไฟล์ไม่ให้ขวางแพ็กเกจใหม่, นำเข้า Issue ใหม่ทันทีแม้ในแพ็กเกจมีรายการ Conflict, และเพิ่ม Fallback รูป/มุมมองสำหรับ Group Clash\r\n"
                + "• v3.2.3.4: แก้การซิงค์ Group Clash ไป Revit & ความเสถียร Auto-Sync — เพิ่มการตรวจจับและ Push Issue ที่ค้างตอนเปิด Pane, Retry เมื่อ Push ไม่สำเร็จ, Flush ก่อนปิดโปรแกรม, ล้างอักขระควบคุมที่ผิดมาตรฐาน XML ใน .bimsync, รองรับ Center/Bounds จาก RepresentativeResult ของ Group Clash และอัปเดตรายการ Revit ทันทีเมื่อเปิด Pane\r\n"
                + "• v3.2.3.3: แก้ Error 'ContextMenuStrip' เมื่อเลือกผู้รับผิดชอบ/ผู้ติดตาม — แก้ปัญหาหน้าต่างแจ้ง Cannot access a disposed object ('ContextMenuStrip') ตอนกดปุ่มเลือก Assignee/Watchers (เช่น ตอนสร้าง Issue จาก Clash) โดยจัดการอายุ ContextMenuStrip ให้ปิดและคืนทรัพยากรพร้อมฟอร์มอย่างปลอดภัย\r\n"
                + "• v3.2.3.2: ปรับแต่ง UI การ์ดหน้า Activity & รายการ Issue ไม่ให้ตกขอบ — แก้การ์ดสรุป KPI ด้านบนโดนตัดขอบล่าง, ซ่อนแถบฟ้าค้างในหน้า Preview เมื่อยังไม่มีรายการ, แก้ข้อความปุ่มมีตัว '&' หาย (UseMnemonic = false) และเพิ่มความสูง IssueCardListBox รองรับแถบ Actor Spotlight\r\n"
                + "• v3.2.3.1: แก้ไขอาการ Navisworks เด้งเมื่อกดปุ่ม Activity — แก้ลำดับการกำหนดขนาด SplitContainer ก่อนตั้งค่า SplitterDistance, ป้องกัน GDI clip/bounds, และเพิ่มการดัก Error อย่างปลอดภัย\r\n"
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
