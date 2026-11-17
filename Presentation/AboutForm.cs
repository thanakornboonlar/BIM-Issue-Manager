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

            var copyInfoButton = new Button
            {
                Text = Loc.Text("Copy System Info", "คัดลอกข้อมูลระบบ")
            };
            UiTheme.StyleActionButton(copyInfoButton);
            copyInfoButton.Margin = new Padding(0, 0, 6, 0);
            copyInfoButton.Click += (s, e) => CopySystemInfo();

            var openFolderButton = new Button
            {
                Text = Loc.Text("Open Add-in Folder", "เปิดโฟลเดอร์ปลั๊กอิน")
            };
            UiTheme.StyleActionButton(openFolderButton);
            openFolderButton.Margin = new Padding(0);
            openFolderButton.Click += (s, e) => OpenInstallFolder();

            var leftFooter = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            leftFooter.Controls.Add(copyInfoButton);
            leftFooter.Controls.Add(openFolderButton);

            var closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.OK
            };
            UiTheme.StylePrimaryButton(closeButton);
            closeButton.MinimumSize = new Size(84, 30);
            closeButton.Margin = new Padding(0);
            UiTheme.AlignButtonRow(copyInfoButton, openFolderButton, closeButton);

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

            footer.Controls.Add(leftFooter);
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
                "• v2.2.4.0: Added About dialog with live environment diagnostics, Copy System Info & quick access to TH/EN PDF manuals & Changelog\r\n"
                + "• v2.2.3.0: Safer Clash Sync with Pull default, Select Resolved Clashes, Push overwrite confirmation & Draft layout fix\r\n"
                + "• v2.2.2.0: Quick View ↗ badge at the bottom-right corner of Card thumbnails\r\n"
                + "• v2.2.1.0: Auto-fill Clash Type & Subtype from Navisworks Clash Tests\r\n"
                + "• v2.2.0.0: Shared LAN Folder (.bimissues) storage & cooperative .bimlock read-only protection",
                "• v2.2.4.0: เพิ่มเมนูและหน้าต่าง About แสดงข้อมูลระบบจริง, คัดลอกข้อมูลระบบ และเปิดคู่มือ PDF (ไทย/อังกฤษ) + Changelog\r\n"
                + "• v2.2.3.0: ปรับ Clash Sync เริ่มต้นเป็นโหมด Pull พร้อมปุ่มเลือกเฉพาะ Clash Resolved, คำเตือนก่อน Push ทับ และแก้ Save as Draft ตกขอบ\r\n"
                + "• v2.2.2.0: เพิ่มปุ่ม ดู ↗ / View ↗ มุมขวาล่าง Thumbnail บน Card View\r\n"
                + "• v2.2.1.0: ดึง Type และ Subtype ของ Clash Test เข้าหน้าสร้างประเด็นอัตโนมัติ\r\n"
                + "• v2.2.0.0: รองรับ Shared LAN Folder (.bimissues) และระบบล็อก (.bimlock) ป้องกันการเขียนชนกัน");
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

        private void OpenInstallFolder()
        {
            if (string.IsNullOrWhiteSpace(_installDirectory) || !Directory.Exists(_installDirectory))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(_installDirectory) { UseShellExecute = true });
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

        private void CopySystemInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("BIM Issue Manager v" + _appVersion);
            sb.AppendLine(DeveloperLine);
            sb.AppendLine("Email: " + DeveloperEmail);
            sb.AppendLine("Host: " + _hostLine);
            sb.AppendLine("SQLite: System.Data.SQLite " + _sqliteVersion + " (Schema v" + IssueDatabase.CurrentSchemaVersion + ")");
            sb.AppendLine("Storage: " + _storageSummary);
            sb.AppendLine("Database Path: " + _databasePathDisplay);
            sb.AppendLine("Install Folder: " + _installDirectory);
            sb.AppendLine("OS: " + Environment.OSVersion);

            CopyToClipboardSafe(sb.ToString());
            MessageBox.Show(
                this,
                Loc.Text("System info copied to clipboard.", "คัดลอกข้อมูลระบบลงคลิปบอร์ดแล้ว"),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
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
