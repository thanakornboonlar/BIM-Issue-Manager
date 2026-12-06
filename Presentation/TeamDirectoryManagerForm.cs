using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Navisworks-only manager for the Shared Team Directory and Master Role Presets.
    /// Allows adding, editing, deleting, and syncing all project team members as well as
    /// customizing the initial Role &amp; Department presets (synced via team_directory.json).
    /// </summary>
    internal sealed class TeamDirectoryManagerForm : Form
    {
        private sealed class MemberGridRow
        {
            public TeamMemberEntry Entry { get; }
            public bool Selected { get; set; }

            public MemberGridRow(TeamMemberEntry entry, bool selected = false)
            {
                Entry = entry ?? new TeamMemberEntry();
                Selected = selected;
            }

            public string DisplayName
            {
                get => Entry.DisplayName;
                set => Entry.DisplayName = (value ?? string.Empty).Trim();
            }

            public string Email
            {
                get => Entry.Email;
                set => Entry.Email = (value ?? string.Empty).Trim();
            }

            public string Role
            {
                get => Entry.Role;
                set => Entry.Role = (value ?? string.Empty).Trim();
            }

            public string Department
            {
                get => Entry.Department;
                set => Entry.Department = (value ?? string.Empty).Trim();
            }

            public string DisciplineCode
            {
                get => Entry.DisciplineCode;
                set => Entry.DisciplineCode = (value ?? string.Empty).Trim().ToUpperInvariant();
            }

            public string WindowsUser
            {
                get => Entry.WindowsUser;
                set => Entry.WindowsUser = (value ?? string.Empty).Trim();
            }

            public bool IsAdmin
            {
                get => Entry.IsAdmin;
                set => Entry.IsAdmin = value;
            }

            public string RegisteredVia => string.IsNullOrWhiteSpace(Entry.RegisteredVia) ? "Navisworks" : Entry.RegisteredVia;
        }

        private sealed class PresetGridRow
        {
            public RoleDirectoryEntry Entry { get; }

            public PresetGridRow(RoleDirectoryEntry entry)
            {
                Entry = entry ?? new RoleDirectoryEntry();
            }

            public string GroupTitle
            {
                get => Entry.GroupTitle;
                set
                {
                    Entry.GroupTitle = (value ?? string.Empty).Trim();
                    Entry.IsCore = Entry.GroupTitle.TrimStart().StartsWith("1.", StringComparison.Ordinal);
                }
            }

            public string RoleName
            {
                get => Entry.RoleName;
                set => Entry.RoleName = (value ?? string.Empty).Trim();
            }

            public string DepartmentName
            {
                get => Entry.DepartmentName;
                set => Entry.DepartmentName = (value ?? string.Empty).Trim();
            }

            public string DisciplineCode
            {
                get => Entry.DisciplineCode;
                set => Entry.DisciplineCode = (value ?? string.Empty).Trim().ToUpperInvariant();
            }
        }

        private readonly bool _allowPick;
        private readonly string _explicitSyncFolder;
        private readonly bool _cloudLinked;
        private TeamDirectoryDocument _cloudOriginal;
        private readonly BindingList<MemberGridRow> _memberRows = new BindingList<MemberGridRow>();
        private readonly BindingList<PresetGridRow> _presetRows = new BindingList<PresetGridRow>();
        private bool _isCurrentUserAdmin;
        private string _currentWindowsUser;

        private Label _bannerSubtitleLabel;
        private Button _syncCloudButton;
        private Button _cloudRulesButton;
        private Button _saveButton;
        private TabControl _tabs;
        private DataGridView _membersGrid;
        private DataGridViewComboBoxColumn _memberRoleGridColumn;
        private DataGridView _presetsGrid;

        // Tab 1 Quick Add & Action controls
        private Panel _membersAddCard;
        private Button _unlinkPcBtn;
        private Button _deleteMemberBtn;
        private TextBox _addNameBox;
        private TextBox _addEmailBox;
        private ComboBox _addRoleBox;
        private TextBox _addDeptBox;
        private TextBox _addCodeBox;

        // Tab 2 Quick Add & Action controls
        private Panel _presetsAddCard;
        private Button _deletePresetBtn;
        private Button _resetPresetsBtn;
        private ComboBox _addPresetGroupCombo;
        private TextBox _addPresetRoleBox;
        private TextBox _addPresetDeptBox;
        private TextBox _addPresetCodeBox;

        private Label _statusLabel;
        private bool _suppressPresetAutoFill;
        private readonly ToolTip _toolTip = new ToolTip();

        public bool DirectorySaved { get; private set; }
        public IList<TeamMemberEntry> PickedMembers { get; private set; } = new List<TeamMemberEntry>();

        public TeamDirectoryManagerForm(bool allowPick = false, int initialTabIndex = 0, string explicitSyncFolder = null)
        {
            _allowPick = allowPick;
            _explicitSyncFolder = explicitSyncFolder;
            _cloudLinked = TeamDirectoryService.IsCloudScope(explicitSyncFolder);

            Text = Loc.Text(
                "Shared Team Directory & Role Presets (Navisworks)",
                "จัดการทำเนียบทีมกลาง & รายการ Role ตั้งต้น (เฉพาะ Navisworks)");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(880, 560);
            ClientSize = new Size(1060, 650);
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            LoadFromDirectory();
            BuildLayout(initialTabIndex);
            RefreshPresetLookups();
            UpdateStatusBar();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip?.Dispose();
            }

            base.Dispose(disposing);
        }

        private void LoadFromDirectory()
        {
            _currentWindowsUser = TeamDirectoryService.GetCurrentWindowsUser();
            var doc = TeamDirectoryService.Load(_explicitSyncFolder);
            _isCurrentUserAdmin = TeamDirectoryService.IsCurrentUserAdmin(doc, _explicitSyncFolder);
            if (_cloudLinked)
            {
                _cloudOriginal = doc;
                _isCurrentUserAdmin = _isCurrentUserAdmin && doc.CloudSchemaReady;
            }

            _memberRows.Clear();
            foreach (var m in doc.Members ?? new List<TeamMemberEntry>())
            {
                _memberRows.Add(new MemberGridRow(m.Clone()));
            }

            if (!_cloudLinked && _isCurrentUserAdmin && _memberRows.Count > 0 && !_memberRows.Any(r => r.IsAdmin))
            {
                var tempDoc = new TeamDirectoryDocument
                {
                    Members = _memberRows.Select(r => r.Entry).ToList()
                };
                TeamDirectoryService.EnsureAtLeastOneAdmin(tempDoc, _currentWindowsUser);
            }

            if (!_cloudLinked && !_isCurrentUserAdmin
                && !_memberRows.Any(r => TeamDirectoryService.MatchesWindowsUser(r.WindowsUser, _currentWindowsUser)))
            {
                var current = Loc.GetCurrentSettings();
                var selfName = string.IsNullOrWhiteSpace(current.UserDisplayName)
                    ? Environment.UserName
                    : current.UserDisplayName.Trim();
                _memberRows.Add(new MemberGridRow(new TeamMemberEntry
                {
                    Id = "u_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                    DisplayName = selfName,
                    Email = current.UserEmail ?? string.Empty,
                    Role = current.UserRole ?? string.Empty,
                    Department = current.UserDepartment ?? string.Empty,
                    DisciplineCode = string.IsNullOrWhiteSpace(current.UserDisciplineCode)
                        ? MeetingStandardDirectory.InferDisciplineCode(current.UserRole, current.UserDepartment)
                        : current.UserDisciplineCode,
                    WindowsUser = _currentWindowsUser,
                    RegisteredVia = "Navisworks",
                    IsAdmin = false,
                    UpdatedAtUtc = DateTime.UtcNow
                }));
            }

            _presetRows.Clear();
            var presets = doc.CloudSchemaReady || (doc.RolePresets != null && doc.RolePresets.Count > 0) || doc.HasCustomRolePresets
                ? doc.RolePresets
                : MeetingStandardDirectory.CreateDefaultRolesDirectory();
            foreach (var p in presets)
            {
                _presetRows.Add(new PresetGridRow(p.Clone()));
            }
        }

        private void BuildLayout(int initialTabIndex)
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));

            // Header Banner
            var banner = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10)
            };
            banner.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, banner.ClientSize);

            var titleLabel = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Text(
                    "Shared Project Team Directory & Role Presets",
                    "ทำเนียบทีมกลางโครงการ & รายการตำแหน่งมาตรฐาน (ซิงก์ร่วมกันทั้งทีมอัตโนมัติ)"),
                UseMnemonic = false
            };
            _bannerSubtitleLabel = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Padding = new Padding(0, 3, 0, 0),
                Text = _cloudLinked ? Loc.Get("TeamDir.CloudBanner") : _isCurrentUserAdmin
                    ? Loc.Text(
                        "You are a Team Admin. Manage all project members, Admin roles, and Master Role Presets (synced via team_directory.json).",
                        "คุณเป็น Team Admin (ผู้คุมทีม) — จัดการสมาชิกทั้งทีม ตั้งสิทธิ์ Admin และ Role ตั้งต้นได้เต็มรูปแบบ (ซิงก์ร่วมกันผ่าน team_directory.json)")
                    : Loc.Text(
                        "Non-Admin mode: Team management & Role Presets are locked to Team Admins. You can edit only your own profile row.",
                        "โหมดสมาชิกทั่วไป (Non-Admin): การจัดการทำเนียบทีมและ Role ตั้งต้นล็อกไว้เฉพาะ Team Admin คุณแก้ไขได้เฉพาะแถวโปรไฟล์ของตัวเอง"),
                UseMnemonic = false
            };
            banner.Controls.Add(_bannerSubtitleLabel);
            banner.Controls.Add(titleLabel);
            if (_cloudLinked)
            {
                var actions = new FlowLayoutPanel
                {
                    AutoSize = true, Dock = DockStyle.Bottom, WrapContents = false, Padding = new Padding(0, 4, 0, 0)
                };
                _syncCloudButton = new Button { Text = Loc.Get("TeamDir.SyncFromCloud") };
                _cloudRulesButton = new Button { Text = Loc.Get("TeamDir.CloudAutoAssignRules") };
                UiTheme.StyleActionButton(_syncCloudButton);
                UiTheme.StyleActionButton(_cloudRulesButton);
                _toolTip.SetToolTip(_syncCloudButton, Loc.Get("Tip.TeamDir.SyncFromCloud"));
                _toolTip.SetToolTip(_cloudRulesButton, Loc.Get("Tip.TeamDir.CloudAutoAssignRules"));
                _syncCloudButton.Click += SyncCloudDirectory_Click;
                _cloudRulesButton.Click += (s, e) =>
                {
                    using var dialog = new ClashAutoAssignRulesForm(_explicitSyncFolder);
                    if (dialog.ShowDialog(this) == DialogResult.OK) DirectorySaved = true;
                };
                actions.Controls.Add(_syncCloudButton);
                actions.Controls.Add(_cloudRulesButton);
                banner.Controls.Add(actions);
                actions.BringToFront();
            }

            // Tabs
            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6),
                Font = UiTheme.SmallBoldFont
            };
            var membersTab = new TabPage(Loc.Text("1. Team Directory (Members)", "1. รายชื่อสมาชิกทีมกลาง (Team Members)"))
            {
                BackColor = UiTheme.Canvas,
                Padding = new Padding(8)
            };
            var presetsTab = new TabPage(Loc.Text("2. Master Role Presets (Add/Edit/Reset)", "2. จัดการ Role & หน่วยงานตั้งต้น (เพิ่ม/ลด/แก้/Reset)"))
            {
                BackColor = UiTheme.Canvas,
                Padding = new Padding(8)
            };

            BuildMembersTab(membersTab);
            BuildPresetsTab(presetsTab);

            _tabs.TabPages.Add(membersTab);
            _tabs.TabPages.Add(presetsTab);
            if (initialTabIndex >= 0 && initialTabIndex < _tabs.TabPages.Count)
            {
                _tabs.SelectedIndex = initialTabIndex;
            }

            // Footer
            var footer = new Panel
            {
                Dock = DockStyle.Fill,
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

            _statusLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            var saveBtnText = _allowPick
                ? (_isCurrentUserAdmin
                    ? Loc.Text("Save Directory & Add Checked", "บันทึกทำเนียบ & นำรายชื่อที่ติ๊กไปใช้")
                    : Loc.Text("Save My Profile & Add Checked", "บันทึกโปรไฟล์ตัวเอง & นำรายชื่อที่ติ๊กไปใช้"))
                : (_isCurrentUserAdmin
                    ? Loc.Text("Save & Sync Directory", "บันทึก & ซิงก์ทำเนียบทีมกลาง")
                    : Loc.Text("Save My Profile", "บันทึกโปรไฟล์ของตัวเอง"));
            var saveBtn = _saveButton = new Button { Text = saveBtnText.Replace("&", "&&"), Margin = new Padding(0, 0, 6, 0) };
            var cancelBtn = new Button { Text = Loc.Get("Common.Cancel"), DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
            UiTheme.StylePrimaryButton(saveBtn);
            UiTheme.StyleActionButton(cancelBtn);
            UiTheme.AlignButtonRow(saveBtn, cancelBtn);
            saveBtn.Click += SaveButton_Click;

            var btnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface
            };
            btnFlow.Controls.Add(saveBtn);
            btnFlow.Controls.Add(cancelBtn);

            footer.Controls.Add(_statusLabel);
            footer.Controls.Add(btnFlow);

            root.Controls.Add(banner, 0, 0);
            root.Controls.Add(_tabs, 0, 1);
            root.Controls.Add(footer, 0, 2);
            Controls.Add(root);
            ApplyPermissionMode();
            CancelButton = cancelBtn;
        }

        private void BuildMembersTab(TabPage tab)
        {
            // Quick Add Card
            _membersAddCard = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 0, 8)
            };
            _membersAddCard.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _membersAddCard.ClientSize);

            var addGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 6,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Display Name *", "ชื่อ-สกุล (Display Name) *")), 0, 0);
            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Email *", "อีเมล (Email) *")), 1, 0);
            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Role (Dropdown)", "ตำแหน่ง (เลือกจากรายการ)")), 2, 0);
            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Department (Auto)", "หน่วยงาน / ฝ่าย (อัตโนมัติ)")), 3, 0);
            addGrid.Controls.Add(CreateFieldCaption("Code"), 4, 0);

            _addNameBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _addEmailBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _addRoleBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 6, 2) };
            _addDeptBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, TabStop = false, Margin = new Padding(0, 2, 6, 2) };
            _addCodeBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, TabStop = false, Margin = new Padding(0, 2, 6, 2) };
            UiTheme.StyleInput(_addNameBox);
            UiTheme.StyleInput(_addEmailBox);
            UiTheme.StyleInput(_addRoleBox);
            UiTheme.StyleInput(_addDeptBox);
            UiTheme.StyleInput(_addCodeBox);
            _addDeptBox.BackColor = UiTheme.SurfaceAlt;
            _addDeptBox.ForeColor = UiTheme.Ink2;
            _addCodeBox.BackColor = UiTheme.SurfaceAlt;
            _addCodeBox.ForeColor = UiTheme.Ink2;
            _toolTip.SetToolTip(_addRoleBox, Loc.Get("Tip.TeamDir.RoleInput"));
            _toolTip.SetToolTip(_addDeptBox, Loc.Get("Tip.TeamDir.DeptAuto"));
            _toolTip.SetToolTip(_addCodeBox, Loc.Get("Tip.TeamDir.CodeInput"));

            _addRoleBox.SelectedIndexChanged += (s, e) => AutoFillQuickAddFromRole();

            var addMemberBtn = new Button
            {
                Text = Loc.Text("+ Add Member", "+ เพิ่มสมาชิก")
            };
            UiTheme.StylePrimaryButton(addMemberBtn);
            MatchInlineInputButton(addMemberBtn, _addNameBox, _addEmailBox, _addRoleBox, _addDeptBox, _addCodeBox);
            addMemberBtn.Click += AddMemberBtn_Click;
            _toolTip.SetToolTip(addMemberBtn, Loc.Get("Tip.TeamDir.AddMember"));

            addGrid.Controls.Add(_addNameBox, 0, 1);
            addGrid.Controls.Add(_addEmailBox, 1, 1);
            addGrid.Controls.Add(_addRoleBox, 2, 1);
            addGrid.Controls.Add(_addDeptBox, 3, 1);
            addGrid.Controls.Add(_addCodeBox, 4, 1);
            addGrid.Controls.Add(addMemberBtn, 5, 1);
            _membersAddCard.Controls.Add(addGrid);

            // Members Action Strip
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(2, 6, 2, 6),
                BackColor = UiTheme.Canvas
            };

            if (_allowPick)
            {
                var checkAllBtn = new Button { Text = Loc.Text("Check All", "ติ๊กทั้งหมด"), Margin = new Padding(0, 0, 6, 0) };
                var uncheckAllBtn = new Button { Text = Loc.Text("Uncheck All", "ล้างที่ติ๊ก"), Margin = new Padding(0, 0, 10, 0) };
                UiTheme.StyleActionButton(checkAllBtn);
                UiTheme.StyleActionButton(uncheckAllBtn);
                UiTheme.AlignButtonRow(checkAllBtn, uncheckAllBtn);
                checkAllBtn.Click += (s, e) => { foreach (var r in _memberRows) r.Selected = true; _membersGrid.Refresh(); UpdateStatusBar(); };
                uncheckAllBtn.Click += (s, e) => { foreach (var r in _memberRows) r.Selected = false; _membersGrid.Refresh(); UpdateStatusBar(); };
                toolbar.Controls.Add(checkAllBtn);
                toolbar.Controls.Add(uncheckAllBtn);
            }

            _unlinkPcBtn = new Button { Text = Loc.Text("Unlink PC", "ปลดผูกเครื่อง (Unlink PC)"), Margin = new Padding(0, 0, 6, 0) };
            _deleteMemberBtn = new Button { Text = Loc.Text("Remove Selected Row(s)", "ลบสมาชิกที่เลือก") };
            UiTheme.StyleActionButton(_unlinkPcBtn);
            UiTheme.StyleDangerButton(_deleteMemberBtn);
            UiTheme.AlignButtonRow(_unlinkPcBtn, _deleteMemberBtn);
            _unlinkPcBtn.Click += (s, e) => UnlinkSelectedMembersPc();
            _deleteMemberBtn.Click += (s, e) => RemoveSelectedMembers();
            _toolTip.SetToolTip(_unlinkPcBtn, Loc.Get("Tip.TeamDir.UnlinkPc"));
            _toolTip.SetToolTip(_deleteMemberBtn, Loc.Get("Tip.TeamDir.RemoveMember"));
            toolbar.Controls.Add(_unlinkPcBtn);
            toolbar.Controls.Add(_deleteMemberBtn);

            // Members Grid
            _membersGrid = CreateGrid(_memberRows);
            _membersGrid.DataError += (s, e) => { e.ThrowException = false; };
            if (_allowPick)
            {
                _membersGrid.Columns.Add(new DataGridViewCheckBoxColumn
                {
                    DataPropertyName = nameof(MemberGridRow.Selected),
                    HeaderText = Loc.Text("Pick", "เลือก"),
                    Width = 48,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.None
                });
            }

            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.DisplayName),
                HeaderText = Loc.Text("Display Name", "ชื่อ-สกุล"),
                FillWeight = 18F,
                MinimumWidth = 110
            });
            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.Email),
                HeaderText = "Email",
                FillWeight = 20F,
                MinimumWidth = 130
            });
            _memberRoleGridColumn = new DataGridViewComboBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.Role),
                HeaderText = Loc.Text("Role", "ตำแหน่ง (Role)"),
                FillWeight = 19F,
                MinimumWidth = 130,
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton
            };
            PopulateMemberRoleGridColumnItems();
            _membersGrid.Columns.Add(_memberRoleGridColumn);
            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.Department),
                HeaderText = Loc.Text("Department", "หน่วยงาน / ฝ่าย"),
                FillWeight = 21F,
                MinimumWidth = 130,
                ReadOnly = !_cloudLinked,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = UiTheme.Ink2 }
            });
            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.DisciplineCode),
                HeaderText = "Code",
                Width = 68,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ReadOnly = !_cloudLinked,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = UiTheme.Ink2 }
            });
            _membersGrid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.IsAdmin),
                HeaderText = Loc.Text("Admin", "Admin"),
                Width = 64,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None
            });
            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.WindowsUser),
                HeaderText = "Windows Account",
                FillWeight = 15F,
                MinimumWidth = 110,
                ReadOnly = true,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = UiTheme.Ink3 }
            });
            _membersGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MemberGridRow.RegisteredVia),
                HeaderText = Loc.Text("Source", "ที่มา"),
                Width = 90,
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = UiTheme.Ink3 }
            });

            _membersGrid.RowPrePaint += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.RowIndex < _memberRows.Count)
                {
                    var row = _memberRows[e.RowIndex];
                    var isSelf = !string.IsNullOrWhiteSpace(row.WindowsUser)
                        && TeamDirectoryService.MatchesWindowsUser(row.WindowsUser, _currentWindowsUser);
                    _membersGrid.Rows[e.RowIndex].DefaultCellStyle.BackColor = isSelf
                        ? Color.FromArgb(0xF0, 0xFD, 0xF4)
                        : UiTheme.Surface;
                }
            };
            _membersGrid.CellBeginEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _memberRows.Count || e.ColumnIndex < 0)
                {
                    return;
                }

                var prop = _membersGrid.Columns[e.ColumnIndex].DataPropertyName;
                var row = _memberRows[e.RowIndex];
                if (prop == nameof(MemberGridRow.Selected))
                {
                    return;
                }

                if (_cloudLinked)
                {
                    e.Cancel = !_isCurrentUserAdmin || prop == nameof(MemberGridRow.Email) || prop == nameof(MemberGridRow.IsAdmin)
                        || prop == nameof(MemberGridRow.WindowsUser) || prop == nameof(MemberGridRow.RegisteredVia);
                    return;
                }

                if (prop == nameof(MemberGridRow.Department)
                    || prop == nameof(MemberGridRow.DisciplineCode)
                    || prop == nameof(MemberGridRow.WindowsUser)
                    || prop == nameof(MemberGridRow.RegisteredVia))
                {
                    e.Cancel = true;
                    return;
                }

                if (!_isCurrentUserAdmin)
                {
                    var isSelf = !string.IsNullOrWhiteSpace(row.WindowsUser)
                        && TeamDirectoryService.MatchesWindowsUser(row.WindowsUser, _currentWindowsUser);
                    if (!isSelf || prop == nameof(MemberGridRow.IsAdmin))
                    {
                        e.Cancel = true;
                    }
                    return;
                }

                if (prop == nameof(MemberGridRow.IsAdmin)
                    && row.IsAdmin
                    && _memberRows.Count(r => r.IsAdmin) <= 1)
                {
                    e.Cancel = true;
                    MessageBox.Show(
                        this,
                        Loc.Text("At least one Team Admin is required.", "ต้องมีผู้คุมทีม (Team Admin) อย่างน้อย 1 คนเสมอ"),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };
            _membersGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_membersGrid.IsCurrentCellDirty
                    && (_membersGrid.CurrentCell is DataGridViewCheckBoxCell
                        || _membersGrid.CurrentCell is DataGridViewComboBoxCell))
                {
                    _membersGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            _membersGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.RowIndex < _memberRows.Count)
                {
                    var row = _memberRows[e.RowIndex];
                    var prop = e.ColumnIndex >= 0 ? _membersGrid.Columns[e.ColumnIndex].DataPropertyName : string.Empty;
                    if (prop == nameof(MemberGridRow.IsAdmin) && !row.IsAdmin && _memberRows.Count(r => r.IsAdmin) == 0)
                    {
                        row.IsAdmin = true;
                        _membersGrid.Refresh();
                    }
                    if (prop == nameof(MemberGridRow.Role))
                    {
                        ApplyRoleDerivedFields(row);
                        _membersGrid.Refresh();
                    }
                    UpdateStatusBar();
                }
            };

            tab.Controls.Add(_membersGrid);
            tab.Controls.Add(toolbar);
            tab.Controls.Add(_membersAddCard);
        }

        private void BuildPresetsTab(TabPage tab)
        {
            _presetsAddCard = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(10, 8, 10, 10)
            };
            _presetsAddCard.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _presetsAddCard.ClientSize);

            var addGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 5,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76F));
            addGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Group", "หมวดหมู่")), 0, 0);
            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Preset Role Name *", "ตำแหน่งตั้งต้น (Role) *")), 1, 0);
            addGrid.Controls.Add(CreateFieldCaption(Loc.Text("Department / Team", "หน่วยงาน / ฝ่าย")), 2, 0);
            addGrid.Controls.Add(CreateFieldCaption("Code"), 3, 0);

            _addPresetGroupCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 6, 2) };
            _addPresetGroupCombo.Items.Add(MeetingStandardDirectory.CoreGroupTitle);
            _addPresetGroupCombo.Items.Add(MeetingStandardDirectory.SpecialistGroupTitle);
            _addPresetGroupCombo.SelectedIndex = 0;
            _addPresetRoleBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _addPresetDeptBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _addPresetCodeBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            UiTheme.StyleInput(_addPresetGroupCombo);
            UiTheme.StyleInput(_addPresetRoleBox);
            UiTheme.StyleInput(_addPresetDeptBox);
            UiTheme.StyleInput(_addPresetCodeBox);

            var addPresetBtn = new Button { Text = Loc.Text("+ Add Preset", "+ เพิ่ม Role ตั้งต้น") };
            UiTheme.StylePrimaryButton(addPresetBtn);
            MatchInlineInputButton(addPresetBtn, _addPresetGroupCombo, _addPresetRoleBox, _addPresetDeptBox, _addPresetCodeBox);
            addPresetBtn.Click += AddPresetBtn_Click;
            _toolTip.SetToolTip(addPresetBtn, Loc.Get("Tip.TeamDir.AddPreset"));

            addGrid.Controls.Add(_addPresetGroupCombo, 0, 1);
            addGrid.Controls.Add(_addPresetRoleBox, 1, 1);
            addGrid.Controls.Add(_addPresetDeptBox, 2, 1);
            addGrid.Controls.Add(_addPresetCodeBox, 3, 1);
            addGrid.Controls.Add(addPresetBtn, 4, 1);
            _presetsAddCard.Controls.Add(addGrid);

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(2, 6, 2, 6),
                BackColor = UiTheme.Canvas
            };

            _deletePresetBtn = new Button { Text = Loc.Text("Remove Selected Preset", "ลบตำแหน่งที่เลือก"), Margin = new Padding(0, 0, 6, 0) };
            _resetPresetsBtn = new Button { Text = Loc.Text("Reset Default (24 Roles)", "คืนค่าเริ่มต้น (24 ตำแหน่งรวม BIM Modeler)") };
            UiTheme.StyleDangerButton(_deletePresetBtn);
            UiTheme.StyleActionButton(_resetPresetsBtn);
            UiTheme.AlignButtonRow(_deletePresetBtn, _resetPresetsBtn);
            _deletePresetBtn.Click += (s, e) => RemoveSelectedPresets();
            _resetPresetsBtn.Click += (s, e) => ResetPresetsToDefault();
            toolbar.Controls.Add(_deletePresetBtn);
            toolbar.Controls.Add(_resetPresetsBtn);

            _presetsGrid = CreateGrid(_presetRows);
            var groupCol = new DataGridViewComboBoxColumn
            {
                DataPropertyName = nameof(PresetGridRow.GroupTitle),
                HeaderText = Loc.Text("Group", "หมวดหมู่"),
                FillWeight = 26F,
                MinimumWidth = 170,
                FlatStyle = FlatStyle.Flat
            };
            groupCol.Items.Add(MeetingStandardDirectory.CoreGroupTitle);
            groupCol.Items.Add(MeetingStandardDirectory.SpecialistGroupTitle);
            _presetsGrid.Columns.Add(groupCol);

            _presetsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(PresetGridRow.RoleName),
                HeaderText = Loc.Text("Role Name", "ตำแหน่งตั้งต้น (Role)"),
                FillWeight = 28F,
                MinimumWidth = 160
            });
            _presetsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(PresetGridRow.DepartmentName),
                HeaderText = Loc.Text("Department", "หน่วยงาน / ฝ่าย"),
                FillWeight = 34F,
                MinimumWidth = 180
            });
            _presetsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(PresetGridRow.DisciplineCode),
                HeaderText = "Code",
                Width = 76,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None
            });

            _presetsGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    RefreshPresetLookups();
                    SyncMembersDepartmentAndCodeFromPresets();
                    UpdateStatusBar();
                }
            };

            tab.Controls.Add(_presetsGrid);
            tab.Controls.Add(toolbar);
            tab.Controls.Add(_presetsAddCard);
        }

        private void ApplyPermissionMode()
        {
            if (_cloudLinked)
            {
                _membersAddCard.Visible = false;
                _deleteMemberBtn.Visible = false;
                _unlinkPcBtn.Enabled = _isCurrentUserAdmin;
                _presetsAddCard.Enabled = _isCurrentUserAdmin;
                _deletePresetBtn.Enabled = _isCurrentUserAdmin;
                _resetPresetsBtn.Enabled = _isCurrentUserAdmin;
                _presetsGrid.ReadOnly = !_isCurrentUserAdmin;
                _cloudRulesButton.Enabled = _isCurrentUserAdmin;
                _saveButton.Text = _isCurrentUserAdmin ? Loc.Get("TeamDir.CloudSave")
                    : _allowPick ? Loc.Get("TeamDir.CloudUseSelected") : Loc.Get("TeamDir.CloudClose");
                _toolTip.SetToolTip(_saveButton, Loc.Get("Tip.TeamDir.CloudSave"));
                return;
            }

            if (_isCurrentUserAdmin)
            {
                return;
            }

            if (_membersAddCard != null)
            {
                _membersAddCard.Enabled = false;
            }

            if (_unlinkPcBtn != null)
            {
                _unlinkPcBtn.Enabled = false;
            }

            if (_deleteMemberBtn != null)
            {
                _deleteMemberBtn.Enabled = false;
            }

            if (_presetsAddCard != null)
            {
                _presetsAddCard.Enabled = false;
            }

            if (_deletePresetBtn != null)
            {
                _deletePresetBtn.Enabled = false;
            }

            if (_resetPresetsBtn != null)
            {
                _resetPresetsBtn.Enabled = false;
            }

            if (_presetsGrid != null)
            {
                _presetsGrid.ReadOnly = true;
            }
        }

        private void RefreshPresetLookups()
        {
            _suppressPresetAutoFill = true;
            try
            {
                var presets = _presetRows.Select(r => r.Entry).Where(e => !string.IsNullOrWhiteSpace(e.RoleName)).ToList();

                var selectedRole = (_addRoleBox.SelectedItem as string ?? string.Empty).Trim();
                _addRoleBox.Items.Clear();
                foreach (var p in presets)
                {
                    if (!_addRoleBox.Items.Contains(p.RoleName))
                    {
                        _addRoleBox.Items.Add(p.RoleName);
                    }
                }

                if (!string.IsNullOrWhiteSpace(selectedRole))
                {
                    var matchIdx = -1;
                    for (var i = 0; i < _addRoleBox.Items.Count; i++)
                    {
                        if (string.Equals(_addRoleBox.Items[i]?.ToString(), selectedRole, StringComparison.OrdinalIgnoreCase))
                        {
                            matchIdx = i;
                            break;
                        }
                    }
                    _addRoleBox.SelectedIndex = matchIdx;
                }
                else
                {
                    _addRoleBox.SelectedIndex = -1;
                }

                PopulateMemberRoleGridColumnItems();
            }
            finally
            {
                _suppressPresetAutoFill = false;
            }

            AutoFillQuickAddFromRole();
        }

        private void PopulateMemberRoleGridColumnItems()
        {
            if (_memberRoleGridColumn == null)
            {
                return;
            }

            var items = new List<string> { string.Empty };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { string.Empty };

            foreach (var p in _presetRows.Select(r => r.Entry).Where(e => !string.IsNullOrWhiteSpace(e.RoleName)))
            {
                var name = p.RoleName.Trim();
                if (seen.Add(name))
                {
                    items.Add(name);
                }
            }

            // Preserve any existing custom/legacy role strings on member rows so ComboBox cells never throw DataError
            foreach (var m in _memberRows)
            {
                var role = (m.Role ?? string.Empty).Trim();
                if (role.Length == 0)
                {
                    continue;
                }

                if (!_cloudLinked && MeetingStandardDirectory.TryFindPresetByRole(
                        role,
                        _presetRows.Select(p => p.Entry),
                        out var canonical)
                    && !string.IsNullOrWhiteSpace(canonical?.RoleName))
                {
                    var canonicalName = canonical.RoleName.Trim();
                    if (!string.Equals(m.Role, canonicalName, StringComparison.Ordinal))
                    {
                        m.Role = canonicalName;
                    }
                    if (seen.Add(canonicalName))
                    {
                        items.Add(canonicalName);
                    }
                }
                else if (seen.Add(role))
                {
                    items.Add(role);
                }
            }

            _memberRoleGridColumn.Items.Clear();
            foreach (var item in items)
            {
                _memberRoleGridColumn.Items.Add(item);
            }
        }

        private void ApplyRoleDerivedFields(MemberGridRow row)
        {
            if (row == null)
            {
                return;
            }

            if (MeetingStandardDirectory.TryFindPresetByRole(
                    row.Role,
                    _presetRows.Select(p => p.Entry),
                    out var matched))
            {
                row.Department = matched.DepartmentName;
                row.DisciplineCode = matched.DisciplineCode;
            }
            else if (string.IsNullOrWhiteSpace(row.Role))
            {
                row.Department = string.Empty;
                row.DisciplineCode = string.Empty;
            }
            else
            {
                row.DisciplineCode = MeetingStandardDirectory.InferDisciplineCode(row.Role, row.Department);
            }

            row.Entry.UpdatedAtUtc = DateTime.UtcNow;
        }

        private void SyncMembersDepartmentAndCodeFromPresets()
        {
            var changed = false;
            var presets = _presetRows.Select(p => p.Entry).ToList();
            foreach (var row in _memberRows)
            {
                if (MeetingStandardDirectory.TryFindPresetByRole(row.Role, presets, out var matched))
                {
                    if (!string.Equals(row.Department, matched.DepartmentName, StringComparison.Ordinal)
                        || !string.Equals(row.DisciplineCode, matched.DisciplineCode, StringComparison.Ordinal))
                    {
                        row.Department = matched.DepartmentName;
                        row.DisciplineCode = matched.DisciplineCode;
                        row.Entry.UpdatedAtUtc = DateTime.UtcNow;
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                _membersGrid?.Refresh();
            }
        }

        private void AutoFillQuickAddFromRole()
        {
            if (_suppressPresetAutoFill)
            {
                return;
            }

            var selectedRole = (_addRoleBox.SelectedItem as string ?? string.Empty).Trim();
            if (MeetingStandardDirectory.TryFindPresetByRole(
                    selectedRole,
                    _presetRows.Select(r => r.Entry),
                    out var matched))
            {
                _addDeptBox.Text = matched.DepartmentName;
                _addCodeBox.Text = matched.DisciplineCode;
            }
            else
            {
                _addDeptBox.Clear();
                _addCodeBox.Clear();
            }
        }

        private void AddMemberBtn_Click(object sender, EventArgs e)
        {
            var name = (_addNameBox.Text ?? string.Empty).Trim();
            var email = (_addEmailBox.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text("Please enter Display Name.", "กรุณากรอกชื่อ-สกุล (Display Name)"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                _addNameBox.Focus();
                return;
            }

            var role = (_addRoleBox.SelectedItem as string ?? string.Empty).Trim();
            var dept = string.Empty;
            var code = string.Empty;
            if (MeetingStandardDirectory.TryFindPresetByRole(
                    role,
                    _presetRows.Select(r => r.Entry),
                    out var matched))
            {
                role = matched.RoleName;
                dept = matched.DepartmentName;
                code = matched.DisciplineCode;
            }
            else if (role.Length > 0)
            {
                code = MeetingStandardDirectory.InferDisciplineCode(role, dept);
            }

            var entry = new TeamMemberEntry
            {
                Id = "u_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                DisplayName = name,
                Email = email,
                Role = role,
                Department = dept,
                DisciplineCode = code,
                WindowsUser = string.Empty,
                RegisteredVia = "Navisworks",
                UpdatedAtUtc = DateTime.UtcNow
            };

            _memberRows.Add(new MemberGridRow(entry, selected: _allowPick));
            _addNameBox.Clear();
            _addEmailBox.Clear();
            _addRoleBox.SelectedIndex = -1;
            _addDeptBox.Clear();
            _addCodeBox.Clear();
            _addNameBox.Focus();
            UpdateStatusBar();
        }

        private void UnlinkSelectedMembersPc()
        {
            if (!_isCurrentUserAdmin)
            {
                return;
            }

            if (_membersGrid.IsCurrentCellInEditMode)
            {
                _membersGrid.EndEdit();
            }

            var targets = new HashSet<MemberGridRow>();
            foreach (DataGridViewRow row in _membersGrid.SelectedRows)
            {
                if (!row.IsNewRow && row.DataBoundItem is MemberGridRow item)
                {
                    targets.Add(item);
                }
            }

            if (targets.Count == 0 && _membersGrid.CurrentRow?.DataBoundItem is MemberGridRow cur)
            {
                targets.Add(cur);
            }

            if (targets.Count == 0)
            {
                return;
            }

            var skippedSelf = false;
            var eligible = new List<MemberGridRow>();
            foreach (var item in targets)
            {
                if (string.IsNullOrWhiteSpace(item.WindowsUser))
                {
                    continue;
                }

                if (TeamDirectoryService.MatchesWindowsUser(item.WindowsUser, _currentWindowsUser))
                {
                    skippedSelf = true;
                    continue;
                }

                eligible.Add(item);
            }

            if (eligible.Count == 0)
            {
                MessageBox.Show(
                    this,
                    skippedSelf
                        ? Loc.Text(
                            "You cannot unlink your own active Windows Account.",
                            "ไม่สามารถปลดการผูก Windows Account ของเครื่องที่คุณกำลังใช้งานอยู่ได้")
                        : Loc.Text(
                            "The selected row(s) do not have a linked Windows Account.",
                            "แถวที่เลือกยังไม่ได้ผูกกับ Windows Account ใด ๆ"),
                    Text,
                    MessageBoxButtons.OK,
                    skippedSelf ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                return;
            }

            var confirmMessage = Loc.TextFormat(
                "Clear Windows Account from {0} selected member(s)? They will automatically re-link on next startup when signing in with matching Email or Display Name.",
                "ล้างการผูก Windows Account ออกจากสมาชิก {0} คนที่เลือกหรือไม่? เมื่อสมาชิกเปิดโปรแกรมบนเครื่องใหม่ด้วย Email หรือ Display Name เดิม ระบบจะผูกเครื่องใหม่ให้อัตโนมัติ",
                eligible.Count);
            if (skippedSelf)
            {
                confirmMessage += Environment.NewLine + Environment.NewLine + Loc.Text(
                    "(Your own active PC row was excluded to prevent Admin lockout.)",
                    "(ข้ามแถวเครื่องของตัวคุณเองไว้ให้เพื่อป้องกันสิทธิ์ Admin หลุด)");
            }

            if (MessageBox.Show(
                    this,
                    confirmMessage,
                    Loc.Text("Unlink Windows Account", "ปลดการผูกเครื่อง (Unlink PC)"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            var now = DateTime.UtcNow;
            foreach (var item in eligible)
            {
                item.WindowsUser = string.Empty;
                item.Entry.UpdatedAtUtc = now;
            }

            _membersGrid.Refresh();
            UpdateStatusBar();
        }

        private void RemoveSelectedMembers()
        {
            if (!_isCurrentUserAdmin)
            {
                return;
            }

            if (_membersGrid.IsCurrentCellInEditMode)
            {
                _membersGrid.EndEdit();
            }

            var targets = new HashSet<MemberGridRow>();
            foreach (DataGridViewRow row in _membersGrid.SelectedRows)
            {
                if (!row.IsNewRow && row.DataBoundItem is MemberGridRow item)
                {
                    targets.Add(item);
                }
            }

            if (targets.Count == 0 && _membersGrid.CurrentRow?.DataBoundItem is MemberGridRow cur)
            {
                targets.Add(cur);
            }

            if (targets.Count == 0)
            {
                return;
            }

            var remainingAdmins = _memberRows.Count(r => r.IsAdmin && !targets.Contains(r));
            if (_memberRows.Any(r => r.IsAdmin) && remainingAdmins == 0 && _memberRows.Count > targets.Count)
            {
                MessageBox.Show(
                    this,
                    Loc.Text("At least one Team Admin must remain in the directory.", "ต้องเหลือผู้คุมทีม (Team Admin) อย่างน้อย 1 คนในทำเนียบ"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            foreach (var item in targets)
            {
                _memberRows.Remove(item);
            }

            UpdateStatusBar();
        }

        private void AddPresetBtn_Click(object sender, EventArgs e)
        {
            var role = (_addPresetRoleBox.Text ?? string.Empty).Trim();
            if (role.Length == 0)
            {
                MessageBox.Show(
                    this,
                    Loc.Text("Please enter Preset Role Name.", "กรุณากรอกชื่อตำแหน่งตั้งต้น (Role)"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                _addPresetRoleBox.Focus();
                return;
            }

            if (_presetRows.Any(p => string.Equals(p.RoleName, role, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(
                    this,
                    Loc.Text("This role already exists in the preset list.", "มีตำแหน่งนี้อยู่ในรายการตั้งต้นแล้ว"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var groupTitle = _addPresetGroupCombo.SelectedItem as string ?? MeetingStandardDirectory.CoreGroupTitle;
            var dept = (_addPresetDeptBox.Text ?? string.Empty).Trim();
            var code = (_addPresetCodeBox.Text ?? string.Empty).Trim().ToUpperInvariant();
            _presetRows.Add(new PresetGridRow(new RoleDirectoryEntry(groupTitle, role, dept, null, code)));

            _addPresetRoleBox.Clear();
            _addPresetDeptBox.Clear();
            _addPresetCodeBox.Clear();
            RefreshPresetLookups();
            UpdateStatusBar();
        }

        private void RemoveSelectedPresets()
        {
            if (_presetsGrid.IsCurrentCellInEditMode)
            {
                _presetsGrid.EndEdit();
            }

            var targets = new HashSet<PresetGridRow>();
            foreach (DataGridViewRow row in _presetsGrid.SelectedRows)
            {
                if (!row.IsNewRow && row.DataBoundItem is PresetGridRow item)
                {
                    targets.Add(item);
                }
            }

            if (targets.Count == 0 && _presetsGrid.CurrentRow?.DataBoundItem is PresetGridRow cur)
            {
                targets.Add(cur);
            }

            foreach (var item in targets)
            {
                _presetRows.Remove(item);
            }

            RefreshPresetLookups();
            UpdateStatusBar();
        }

        private void ResetPresetsToDefault()
        {
            _presetRows.Clear();
            foreach (var def in MeetingStandardDirectory.CreateDefaultRolesDirectory())
            {
                _presetRows.Add(new PresetGridRow(def));
            }

            RefreshPresetLookups();
            UpdateStatusBar();
        }

        private async void SyncCloudDirectory_Click(object sender, EventArgs e)
        {
            _membersGrid.EndEdit();
            _presetsGrid.EndEdit();
            if (_isCurrentUserAdmin && HasUnsavedCloudEdits()
                && MessageBox.Show(this, Loc.Get("TeamDir.CloudRefreshDiscard"), Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            if (!await RunDirectoryCloudActionAsync(() =>
            {
                var binding = TeamDirectoryService.FindCloudBinding(_explicitSyncFolder)
                    ?? throw new InvalidOperationException("Cloud project is disconnected.");
                TeamDirectoryService.RefreshCloudTeamDirectory(binding);
            })) return;
            LoadFromDirectory();
            RefreshPresetLookups();
            ApplyPermissionMode();
            UpdateStatusBar();
            DirectorySaved = true;
        }

        private async Task<bool> RunDirectoryCloudActionAsync(Action action)
        {
            _syncCloudButton.Enabled = _saveButton.Enabled = _cloudRulesButton.Enabled = _tabs.Enabled = false;
            try
            {
                await Task.Run(action);
                return !IsDisposed && !Disposing;
            }
            catch (Exception)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(this, Loc.Get("TeamDir.CloudRequestFailed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    _syncCloudButton.Enabled = _saveButton.Enabled = _tabs.Enabled = true;
                    _cloudRulesButton.Enabled = _isCurrentUserAdmin;
                }
            }
        }

        private bool HasUnsavedCloudEdits()
        {
            var current = BuildDirectoryDocument();
            var original = current.Clone();
            original.Members = _cloudOriginal.Members;
            original.RolePresets = _cloudOriginal.RolePresets;
            return TeamDirectoryService.SerializeJson(current) != TeamDirectoryService.SerializeJson(original);
        }

        private async void SaveButton_Click(object sender, EventArgs e)
        {
            _membersGrid?.EndEdit();
            _presetsGrid?.EndEdit();

            if (!_isCurrentUserAdmin)
            {
                var selfRow = _memberRows.FirstOrDefault(r =>
                    !string.IsNullOrWhiteSpace(r.WindowsUser)
                    && TeamDirectoryService.MatchesWindowsUser(r.WindowsUser, _currentWindowsUser));
                if (!_cloudLinked && selfRow != null)
                {
                    TeamDirectoryService.UpsertSelfFromNavisworks(selfRow.Entry.Clone(), _explicitSyncFolder);
                    DirectorySaved = true;
                }

                PickedMembers = _allowPick
                    ? _memberRows.Where(r => r.Selected).Select(r => r.Entry.Clone()).ToList()
                    : new List<TeamMemberEntry>();
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            var doc = BuildDirectoryDocument();
            if (_cloudLinked)
            {
                if (!await RunDirectoryCloudActionAsync(() => TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    doc, _explicitSyncFolder, cloudOriginal: _cloudOriginal))) return;
            }
            else
            {
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(doc, _explicitSyncFolder);
            }
            DirectorySaved = true;
            PickedMembers = _allowPick
                ? _memberRows.Where(r => r.Selected).Select(r => r.Entry.Clone()).ToList()
                : new List<TeamMemberEntry>();

            DialogResult = DialogResult.OK;
            Close();
        }

        private TeamDirectoryDocument BuildDirectoryDocument()
        {
            return new TeamDirectoryDocument
            {
                Members = _memberRows
                    .Select(r => r.Entry.Clone())
                    .Where(m => !string.IsNullOrWhiteSpace(m.DisplayName)
                        || !string.IsNullOrWhiteSpace(m.Email)
                        || !string.IsNullOrWhiteSpace(m.WindowsUser))
                    .ToList(),
                RolePresets = _presetRows
                    .Select(r => r.Entry.Clone())
                    .Where(p => !string.IsNullOrWhiteSpace(p.RoleName))
                    .ToList(),
                HasCustomRolePresets = true,
                AutoAssignRules = TeamDirectoryService.Load(_explicitSyncFolder).AutoAssignRules
            };
        }

        private void UpdateStatusBar()
        {
            var pickedPart = _allowPick
                ? Loc.TextFormat(" · {0} checked", " · ติ๊กเลือก {0} คน", _memberRows.Count(r => r.Selected))
                : string.Empty;
            var modePart = _isCurrentUserAdmin
                ? Loc.Text(" · Admin Full Manage", " · Admin เต็มสิทธิ์")
                : Loc.Text(" · Non-Admin (Self-Edit Only)", " · Non-Admin (แก้เฉพาะตัวเอง)");
            _statusLabel.Text = Loc.TextFormat(
                "{0} team member(s) · {1} role preset(s){2}{3}",
                "สมาชิกในทำเนียบ {0} คน · ตำแหน่งตั้งต้น {1} รายการ{2}{3}",
                _memberRows.Count,
                _presetRows.Count,
                pickedPart,
                modePart);
        }

        private static Label CreateFieldCaption(string text)
        {
            var lbl = UiTheme.CreateFieldCaption(text);
            lbl.Height = 16;
            lbl.UseMnemonic = false;
            return lbl;
        }

        private static void MatchInlineInputButton(Button button, params Control[] inputs)
        {
            if (button == null)
            {
                return;
            }

            var inputHeight = 23;
            if (inputs != null)
            {
                foreach (var input in inputs)
                {
                    if (input == null)
                    {
                        continue;
                    }

                    var h = input is TextBoxBase tb
                        ? tb.PreferredHeight
                        : (input is ComboBox cb ? cb.PreferredHeight : input.Height);
                    if (h > inputHeight)
                    {
                        inputHeight = h;
                    }
                }
            }

            button.AutoSize = false;
            button.MinimumSize = Size.Empty;
            button.Padding = new Padding(8, 0, 8, 0);
            button.Margin = new Padding(0, 2, 0, 2);
            button.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            var btnWidth = Math.Max(104, TextRenderer.MeasureText(button.Text ?? string.Empty, button.Font).Width + 24);
            button.Size = new Size(btnWidth, Math.Max(22, inputHeight));
        }

        private static DataGridView CreateGrid(object dataSource)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 30,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                EnableHeadersVisualStyles = false,
                GridColor = UiTheme.Line,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowTemplate = { Height = 26 },
                DataSource = dataSource
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink3,
                Font = UiTheme.SmallBoldFont,
                Padding = new Padding(6, 0, 0, 0)
            };
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                Padding = new Padding(6, 0, 0, 0),
                SelectionBackColor = UiTheme.BrandSoft,
                SelectionForeColor = UiTheme.Ink
            };
            return grid;
        }
    }
}
