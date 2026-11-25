using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ClashSyncForm : Form
    {
        private readonly Document _document;
        private readonly IssueDatabase _database;
        private readonly Func<Issue, bool> _canChangeIssue;
        private readonly BindingSource _bindingSource = new BindingSource();

        private readonly ComboBox _directionSelector;
        private readonly CheckBox _syncStatusCheckBox;
        private readonly CheckBox _syncAssigneeCheckBox;
        private readonly CheckBox _onlyOutOfSyncCheckBox;
        private readonly Panel _bannerPanel;
        private readonly Label _bannerLabel;
        private readonly Label _summaryLabel;
        private readonly Button _selectResolvedButton;
        private readonly Button _selectOutOfSyncButton;
        private readonly Button _selectAllButton;
        private readonly Button _selectNoneButton;
        private readonly DataGridView _grid;
        private readonly Button _syncButton;
        private readonly Button _cancelButton;

        private List<ClashSyncRow> _allRows = new List<ClashSyncRow>();
        private List<ClashSyncRow> _visibleRows = new List<ClashSyncRow>();

        public int SyncedCount { get; private set; }

        public ClashSyncForm(Document document, IssueDatabase database, Func<Issue, bool> canChangeIssue)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _canChangeIssue = canChangeIssue ?? throw new ArgumentNullException(nameof(canChangeIssue));

            Text = Loc.Text(
                "Two-Way Clash Synchronization — BIM Issue Manager \u2194 Clash Detective",
                "ซิงค์ข้อมูล Clash สองทาง — BIM Issue Manager \u2194 Clash Detective");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1020;
            Height = 590;
            MinimumSize = new Size(920, 480);
            UiTheme.ApplyForm(this);

            _directionSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 400
            };
            // Default to Pull so users do not accidentally overwrite model Clash states after an NWC update.
            _directionSelector.Items.Add(Loc.Text(
                "Pull: Clash Detective \u2192 BIM Issue Manager (Recommended)",
                "ดึงกลับ (Pull): Clash Detective \u2192 BIM Issue Manager (แนะนำ)"));
            _directionSelector.Items.Add(Loc.Text(
                "Push: BIM Issue Manager \u2192 Clash Detective",
                "ส่งออก (Push): BIM Issue Manager \u2192 Clash Detective"));
            _directionSelector.SelectedIndex = 0;
            UiTheme.StyleInput(_directionSelector);

            _syncStatusCheckBox = new CheckBox
            {
                Text = Loc.Text("Sync status", "ซิงค์สถานะ"),
                AutoSize = true,
                Checked = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink
            };

            _syncAssigneeCheckBox = new CheckBox
            {
                Text = Loc.Text("Sync assignee", "ซิงค์ผู้รับผิดชอบ"),
                AutoSize = true,
                Checked = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink
            };

            _onlyOutOfSyncCheckBox = new CheckBox
            {
                Text = Loc.Text("Only out-of-sync", "เฉพาะรายการที่ไม่ตรงกัน"),
                AutoSize = true,
                Checked = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2
            };

            _bannerPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.InfoSoft,
                Margin = new Padding(0, 4, 0, 4),
                Padding = new Padding(10, 0, 10, 0)
            };
            _bannerLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Info,
                UseMnemonic = false
            };
            _bannerPanel.Controls.Add(_bannerLabel);

            _summaryLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2
            };

            _selectResolvedButton = new Button
            {
                Text = Loc.Text("Select Resolved Clashes (0)", "เลือกเฉพาะที่ Clash Resolved (0)"),
                FlatStyle = FlatStyle.Flat,
                AutoSize = true,
                Height = 28,
                Font = UiTheme.SmallBoldFont
            };
            _selectOutOfSyncButton = new Button { Text = Loc.Text("Select Out of Sync", "เลือกที่ไม่ตรงกัน") };
            UiTheme.StyleFilterButton(_selectOutOfSyncButton, false);

            _selectAllButton = new Button { Text = Loc.Text("Select All", "เลือกทั้งหมด") };
            UiTheme.StyleFilterButton(_selectAllButton, false);

            _selectNoneButton = new Button { Text = Loc.Text("Select None", "ไม่เลือกเลย") };
            UiTheme.StyleFilterButton(_selectNoneButton, false);

            _grid = CreateSyncGrid();

            _syncButton = new Button
            {
                Text = Loc.Text("Pull Selected (0)", "ดึงสถานะที่เลือก (0)"),
                Enabled = false
            };
            UiTheme.StylePrimaryButton(_syncButton);

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(_cancelButton);

            BuildLayout();
            WireEvents();
            ReloadRows();
        }

        private ClashSyncDirection GetSelectedDirection()
        {
            return _directionSelector.SelectedIndex == 1
                ? ClashSyncDirection.PushToClashDetective
                : ClashSyncDirection.PullFromClashDetective;
        }

        private void BuildLayout()
        {
            var topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 148,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 8, 12, 6)
            };
            topPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topPanel.ClientSize);

            _bannerPanel.Paint += (s, e) =>
            {
                var borderColor = _bannerLabel.ForeColor;
                using (var pen = new Pen(borderColor))
                {
                    e.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        Math.Max(0, _bannerPanel.ClientSize.Width - 1),
                        Math.Max(0, _bannerPanel.ClientSize.Height - 1));
                }
            };

            var topTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Surface
            };
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

            var row1 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            row1.Controls.Add(new Label
            {
                AutoSize = true,
                Text = Loc.Text("Sync Direction:", "ทิศทางการซิงค์:"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 7, 8, 0)
            });
            _directionSelector.Margin = new Padding(0, 3, 14, 0);
            row1.Controls.Add(_directionSelector);

            _syncStatusCheckBox.Margin = new Padding(0, 6, 10, 0);
            _syncAssigneeCheckBox.Margin = new Padding(0, 6, 12, 0);
            _onlyOutOfSyncCheckBox.Margin = new Padding(0, 6, 0, 0);
            row1.Controls.Add(_syncStatusCheckBox);
            row1.Controls.Add(_syncAssigneeCheckBox);
            row1.Controls.Add(_onlyOutOfSyncCheckBox);

            var row2Table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            row2Table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row2Table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _summaryLabel.Margin = new Padding(0, 4, 0, 0);
            _summaryLabel.Dock = DockStyle.Fill;
            _summaryLabel.TextAlign = ContentAlignment.MiddleLeft;

            var selectionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _selectResolvedButton.Margin = new Padding(0, 1, 6, 0);
            _selectOutOfSyncButton.Margin = new Padding(0, 1, 4, 0);
            _selectAllButton.Margin = new Padding(0, 1, 4, 0);
            _selectNoneButton.Margin = new Padding(0, 1, 0, 0);
            selectionFlow.Controls.Add(_selectResolvedButton);
            selectionFlow.Controls.Add(_selectOutOfSyncButton);
            selectionFlow.Controls.Add(_selectAllButton);
            selectionFlow.Controls.Add(_selectNoneButton);

            row2Table.Controls.Add(_summaryLabel, 0, 0);
            row2Table.Controls.Add(selectionFlow, 1, 0);

            topTable.Controls.Add(row1, 0, 0);
            topTable.Controls.Add(_bannerPanel, 0, 1);
            topTable.Controls.Add(row2Table, 0, 2);
            topPanel.Controls.Add(topTable);

            var bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 8, 12, 8)
            };
            bottomPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, bottomPanel.ClientSize.Width, 0);
                }
            };

            var bottomTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface
            };
            bottomTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var mappingHint = UiTheme.CreateHintLabel(
                Loc.Text(
                    "Mapping: Open \u2194 Active (Pull New/Active \u2192 Open) \u00B7 In Progress / Pending / In Review \u2194 Reviewed \u00B7 Closed \u2194 Approved (Pull Resolved \u2192 Closed)",
                    "จับคู่: เปิด \u2194 Active (ดึง New/Active \u2192 เปิด) \u00B7 กำลังดำเนินการ / รอดำเนินการ / รอตรวจสอบ \u2194 Reviewed \u00B7 ปิดแล้ว \u2194 Approved (ดึง Resolved \u2192 ปิดแล้ว)"));

            var buttonsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _cancelButton.Margin = new Padding(6, 4, 0, 0);
            _syncButton.Margin = new Padding(0, 4, 0, 0);
            UiTheme.AlignButtonRow(_syncButton, _cancelButton);
            buttonsFlow.Controls.Add(_cancelButton);
            buttonsFlow.Controls.Add(_syncButton);

            bottomTable.Controls.Add(mappingHint, 0, 0);
            bottomTable.Controls.Add(buttonsFlow, 1, 0);
            bottomPanel.Controls.Add(bottomTable);

            var gridHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0),
                BackColor = UiTheme.Surface
            };
            gridHost.Controls.Add(_grid);

            Controls.Add(gridHost);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            CancelButton = _cancelButton;
        }

        private DataGridView CreateSyncGrid()
        {
            var grid = new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                BackColor = UiTheme.Surface,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 32,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    Alignment = DataGridViewContentAlignment.MiddleLeft,
                    BackColor = UiTheme.SurfaceAlt,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink3,
                    Padding = new Padding(6, 0, 0, 0),
                    SelectionBackColor = UiTheme.SurfaceAlt,
                    SelectionForeColor = UiTheme.Ink3
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = UiTheme.Surface,
                    Font = UiTheme.BodyFont,
                    ForeColor = UiTheme.Ink,
                    Padding = new Padding(6, 0, 0, 0),
                    SelectionBackColor = UiTheme.BrandSoft,
                    SelectionForeColor = UiTheme.Ink
                },
                AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = UiTheme.RowAlternate,
                    SelectionBackColor = UiTheme.BrandSoft,
                    SelectionForeColor = UiTheme.Ink
                },
                Dock = DockStyle.Fill,
                EnableHeadersVisualStyles = false,
                GridColor = UiTheme.Line,
                MultiSelect = false,
                ReadOnly = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowTemplate = { Height = 28 },
                DataSource = _bindingSource
            };

            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = nameof(ClashSyncRow.IsSelected),
                HeaderText = "",
                DataPropertyName = nameof(ClashSyncRow.IsSelected),
                Width = 36,
                ReadOnly = false,
                Resizable = DataGridViewTriState.False
            });
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.IssueId"), nameof(ClashSyncRow.IssueDisplayId), 88));
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.Title"), nameof(ClashSyncRow.Title), 185));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Issue Status", "สถานะประเด็น"), nameof(ClashSyncRow.IssueStatusDisplay), 112));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Status", "สถานะ Clash"), nameof(ClashSyncRow.ClashStatusDisplay), 96));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Issue Assignee", "ผู้รับผิดชอบ (ประเด็น)"), nameof(ClashSyncRow.IssueAssignee), 122));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Assignee", "ผู้รับผิดชอบ (Clash)"), nameof(ClashSyncRow.ClashAssignee), 122));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Sync Status", "สถานะการซิงค์"), nameof(ClashSyncRow.SyncStateDisplay), 195));

            return grid;
        }

        private static DataGridViewTextBoxColumn CreateTextColumn(
            string headerText,
            string dataPropertyName,
            int width)
        {
            return new DataGridViewTextBoxColumn
            {
                Name = dataPropertyName,
                HeaderText = headerText,
                DataPropertyName = dataPropertyName,
                Width = width,
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.Automatic
            };
        }

        private void WireEvents()
        {
            _directionSelector.SelectedIndexChanged += (s, e) => ReloadRows();
            _syncStatusCheckBox.CheckedChanged += (s, e) => UpdateSummaryAndButtons();
            _syncAssigneeCheckBox.CheckedChanged += (s, e) => UpdateSummaryAndButtons();
            _onlyOutOfSyncCheckBox.CheckedChanged += (s, e) => ApplyFilter();

            _selectResolvedButton.Click += (s, e) => SelectResolvedVisible();
            _selectOutOfSyncButton.Click += (s, e) => SelectOutOfSyncVisible();
            _selectAllButton.Click += (s, e) => SetAllVisibleSelected(true);
            _selectNoneButton.Click += (s, e) => SetAllVisibleSelected(false);

            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                {
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };

            _grid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                {
                    UpdateSummaryAndButtons();
                }
            };

            _grid.CellBeginEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _visibleRows.Count)
                {
                    return;
                }

                if (!_visibleRows[e.RowIndex].IsClashFound)
                {
                    e.Cancel = true;
                }
            };

            _grid.CellFormatting += Grid_CellFormatting;
            _syncButton.Click += SyncButton_Click;
        }

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _visibleRows.Count)
            {
                return;
            }

            var row = _visibleRows[e.RowIndex];
            if (!row.IsClashFound)
            {
                e.CellStyle.ForeColor = UiTheme.Ink3;
                e.CellStyle.SelectionForeColor = UiTheme.Ink3;
                return;
            }

            var columnName = _grid.Columns[e.ColumnIndex].Name;
            if (string.Equals(columnName, nameof(ClashSyncRow.ClashStatusDisplay), StringComparison.Ordinal)
                && row.ClashStatus == ClashResultStatus.Resolved)
            {
                e.CellStyle.Font = UiTheme.SmallBoldFont;
                e.CellStyle.ForeColor = UiTheme.Success;
                e.CellStyle.SelectionForeColor = UiTheme.Success;
                return;
            }

            if (string.Equals(columnName, nameof(ClashSyncRow.SyncStateDisplay), StringComparison.Ordinal))
            {
                e.CellStyle.Font = UiTheme.SmallBoldFont;
                var stateColor = row.IsInSync
                    ? UiTheme.Success
                    : (row.IsClashResolvedReadyToPull
                        ? UiTheme.Success
                        : (row.IsClashReopened ? UiTheme.Danger : UiTheme.Warn));
                e.CellStyle.ForeColor = stateColor;
                e.CellStyle.SelectionForeColor = stateColor;
            }
        }

        private void ReloadRows()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                var compareForPush = GetSelectedDirection() == ClashSyncDirection.PushToClashDetective;
                _allRows = ClashIntegrationService.LoadSyncRows(_document, _database, compareForPush).ToList();
                ApplyFilter();
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void ApplyFilter()
        {
            var onlyOutOfSync = _onlyOutOfSyncCheckBox.Checked;
            _visibleRows = onlyOutOfSync
                ? _allRows.Where(r => !r.IsInSync).ToList()
                : _allRows.ToList();

            _bindingSource.DataSource = new BindingList<ClashSyncRow>(_visibleRows);
            UpdateSummaryAndButtons();
        }

        private void SelectResolvedVisible()
        {
            foreach (var row in _visibleRows)
            {
                row.IsSelected = row.IsClashResolvedReadyToPull;
            }

            _grid.Refresh();
            UpdateSummaryAndButtons();
        }

        private void SelectOutOfSyncVisible()
        {
            foreach (var row in _visibleRows)
            {
                row.IsSelected = row.IsClashFound && !row.IsInSync;
            }

            _grid.Refresh();
            UpdateSummaryAndButtons();
        }

        private void SetAllVisibleSelected(bool selected)
        {
            foreach (var row in _visibleRows)
            {
                if (row.IsClashFound)
                {
                    row.IsSelected = selected;
                }
            }

            _grid.Refresh();
            UpdateSummaryAndButtons();
        }

        private void UpdateSummaryAndButtons()
        {
            var direction = GetSelectedDirection();
            var isPush = direction == ClashSyncDirection.PushToClashDetective;
            var hasFieldSelected = _syncStatusCheckBox.Checked || _syncAssigneeCheckBox.Checked;
            var blockedByReadOnly = _database.IsReadOnly;

            var totalLinked = _allRows.Count;
            var outOfSync = _allRows.Count(r => r.IsClashFound && !r.IsInSync);
            var resolvedReadyTotal = _allRows.Count(r => r.IsClashResolvedReadyToPull);
            var reopenedTotal = _allRows.Count(r => r.IsClashReopened);
            var resolvedReadyVisible = _visibleRows.Count(r => r.IsClashResolvedReadyToPull);
            var selectedCount = _visibleRows.Count(r => r.IsSelected && r.IsClashFound);

            _summaryLabel.Text = Loc.TextFormat(
                "Clash Issues: {0} \u00B7 Out of Sync: {1} (Resolved: {2} \u00B7 Re-opened: {3}) \u00B7 Selected: {4}",
                "ประเด็น Clash: {0} \u00B7 ไม่ตรงกัน: {1} (Clash Resolved: {2} \u00B7 Re-opened: {3}) \u00B7 เลือกอยู่: {4}",
                totalLinked,
                outOfSync,
                resolvedReadyTotal,
                reopenedTotal,
                selectedCount);

            _selectResolvedButton.Text = Loc.TextFormat(
                "Select Resolved Clashes ({0})",
                "เลือกเฉพาะที่ Clash Resolved ({0})",
                resolvedReadyVisible);
            _selectResolvedButton.Enabled = resolvedReadyVisible > 0;
            _selectResolvedButton.BackColor = resolvedReadyVisible > 0 ? UiTheme.SuccessSoft : UiTheme.SurfaceAlt;
            _selectResolvedButton.ForeColor = resolvedReadyVisible > 0 ? UiTheme.Success : UiTheme.Ink3;
            _selectResolvedButton.FlatAppearance.BorderColor = resolvedReadyVisible > 0 ? UiTheme.Success : UiTheme.LineStrong;

            if (isPush && !blockedByReadOnly)
            {
                _bannerPanel.BackColor = UiTheme.WarnSoft;
                _bannerLabel.ForeColor = UiTheme.Warn;
                _bannerLabel.Text = Loc.Text(
                    "Warning (Push mode): Issue statuses/assignees in BIM Issue Manager will overwrite Clash Detective results — avoid overwriting Resolved clashes.",
                    "คำเตือน (โหมด Push): สถานะใน BIM Issue Manager จะถูกส่งไปเขียนทับผล Clash Detective ในโมเดล — โปรดตรวจสอบว่าไม่ได้ทับรายการที่ Clash แก้ไขแล้ว (Resolved)");
                _syncButton.Text = Loc.TextFormat(
                    "Push Overwrite to Clash ({0})",
                    "ส่งออกทับ Clash Detective ({0})",
                    selectedCount);
                _syncButton.BackColor = UiTheme.Warn;
                _syncButton.ForeColor = UiTheme.Surface;
                _syncButton.FlatStyle = FlatStyle.Flat;
                _syncButton.FlatAppearance.BorderColor = UiTheme.Warn;
            }
            else if (blockedByReadOnly)
            {
                _bannerPanel.BackColor = UiTheme.DangerSoft;
                _bannerLabel.ForeColor = UiTheme.Danger;
                var lockDetail = string.IsNullOrWhiteSpace(_database.LockOwnerDisplay)
                    ? Loc.Text("read-only permissions", "สิทธิ์อ่านอย่างเดียว")
                    : _database.LockOwnerDisplay;
                _bannerLabel.Text = Loc.TextFormat(
                    "Read-only database ({0}). Acquire write access to synchronize clashes.",
                    "ฐานข้อมูลอยู่ในโหมดอ่านอย่างเดียว ({0}) ต้องมีสิทธิ์เขียนก่อนซิงก์ Clash",
                    lockDetail);
                _syncButton.Text = Loc.TextFormat(
                    "Pull Selected to Issues ({0})",
                    "ดึงสถานะที่เลือกเข้าประเด็น ({0})",
                    selectedCount);
                UiTheme.StylePrimaryButton(_syncButton);
            }
            else
            {
                _bannerPanel.BackColor = UiTheme.InfoSoft;
                _bannerLabel.ForeColor = UiTheme.Info;
                _bannerLabel.Text = Loc.Text(
                    "Safe mode (Default): Pulls the latest progress from Clash Detective (such as clashes Resolved after an NWC update) into BIM Issue Manager with History.",
                    "โหมดปลอดภัย (ค่าเริ่มต้น): ดึงความคืบหน้าล่าสุดจาก Clash Detective (เช่น รายการที่ NWC อัปเดตจน Resolved แล้ว) มาอัปเดตลง BIM Issue Manager พร้อมบันทึก History");
                _syncButton.Text = Loc.TextFormat(
                    "Pull Selected to Issues ({0})",
                    "ดึงสถานะที่เลือกเข้าประเด็น ({0})",
                    selectedCount);
                UiTheme.StylePrimaryButton(_syncButton);
            }

            _bannerPanel.Invalidate();
            _syncButton.Enabled = selectedCount > 0 && hasFieldSelected && !blockedByReadOnly;
        }

        private void SyncButton_Click(object sender, EventArgs e)
        {
            var selected = _visibleRows
                .Where(r => r.IsSelected && r.IsClashFound)
                .ToList();

            if (selected.Count == 0)
            {
                return;
            }

            var syncStatus = _syncStatusCheckBox.Checked;
            var syncAssignee = _syncAssigneeCheckBox.Checked;
            if (!syncStatus && !syncAssignee)
            {
                return;
            }

            var direction = GetSelectedDirection();
            if (_database.IsReadOnly)
            {
                UpdateSummaryAndButtons();
                return;
            }

            if (direction == ClashSyncDirection.PushToClashDetective && syncStatus)
            {
                var overwriteDoneCount = selected.Count(r =>
                    !r.IsStatusMatch
                    && (r.ClashStatus == ClashResultStatus.Resolved || r.ClashStatus == ClashResultStatus.Approved)
                    && r.IssueStatus != IssueStatus.Closed);
                if (overwriteDoneCount > 0)
                {
                    var confirm = MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "{0} selected issue(s) are currently marked Resolved or Approved in Navisworks Clash Detective.{1}{1}Push anyway and overwrite those Clash Detective statuses back to Open/Reviewed?",
                            "มี {0} รายการที่ใน Navisworks Clash Detective มีสถานะเป็น Resolved หรือ Approved อยู่แล้ว{1}{1}ยืนยันส่งสถานะจาก BIM Issue Manager ไปเขียนทับกลับหรือไม่?",
                            overwriteDoneCount,
                            Environment.NewLine),
                        Loc.Text("Confirm Push Overwrite", "ยืนยันการเขียนทับผล Clash Detective"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    if (confirm != DialogResult.Yes)
                    {
                        return;
                    }
                }
            }

            var synced = 0;
            var permissionSkipped = 0;
            var errors = new List<string>();

            Cursor = Cursors.WaitCursor;
            _syncButton.Enabled = false;

            try
            {
                foreach (var row in selected)
                {
                    using var write = _database.BeginWrite();
                    Infrastructure.Viewpoints.DocumentRecovery.Key(_database, _document);
                    if (direction == ClashSyncDirection.PushToClashDetective)
                    {
                        string errorMessage;
                        if (ClashIntegrationService.TryPushIssueToClash(
                            _document,
                            row.Issue,
                            out errorMessage,
                            syncStatus,
                            syncAssignee,
                            preserveResolvedClashStatus: false))
                        {
                            synced++;
                        }
                        else
                        {
                            errors.Add(row.IssueDisplayId + " (" + row.Title + "): " + errorMessage);
                        }
                    }
                    else
                    {
                        bool changed;
                        string errorMessage;
                        if (ClashIntegrationService.TryPullClashToIssue(
                            _document,
                            _database,
                            row.Issue,
                            ClashIntegrationService.FindClashResultByReference(_document, row.Issue.SourceReference),
                            out changed,
                            out var permissionDenied,
                            out errorMessage,
                            _canChangeIssue,
                            syncStatus,
                            syncAssignee))
                        {
                            if (changed)
                            {
                                synced++;
                            }
                        }
                        else if (permissionDenied)
                            permissionSkipped++;
                        else
                        {
                            errors.Add(row.IssueDisplayId + " (" + row.Title + "): " + errorMessage);
                        }
                    }
                }

                if (permissionSkipped > 0)
                    errors.Add(Loc.TextFormat("Skipped {0} issue(s) due to permissions.", "ข้าม {0} ประเด็นเนื่องจากสิทธิ์การแก้ไข", permissionSkipped));
                SyncedCount = synced;
                ReloadRows();

                if (errors.Count > 0)
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Synchronized {0} item(s) with {1} error(s):{2}{3}",
                            "ซิงค์แล้ว {0} รายการ แต่พบข้อผิดพลาด {1} รายการ:{2}{3}",
                            synced,
                            errors.Count,
                            Environment.NewLine,
                            string.Join(Environment.NewLine, errors.Take(8))),
                        Loc.Text("Clash Synchronization Completed with Warnings", "ซิงค์ข้อมูล Clash เสร็จสิ้นโดยมีคำเตือน"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Successfully synchronized {0} item(s).",
                            "ซิงค์ข้อมูลสำเร็จ {0} รายการ",
                            synced),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }

                if (synced > 0)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.IOException || ex is UnauthorizedAccessException ||
                ex is System.Data.Common.DbException)
            {
                SyncedCount = synced;
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                UpdateSummaryAndButtons();
            }
        }
    }
}
