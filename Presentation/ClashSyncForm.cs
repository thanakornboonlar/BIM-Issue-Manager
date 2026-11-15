using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ClashSyncForm : Form
    {
        private readonly Document _document;
        private readonly IssueDatabase _database;
        private readonly BindingSource _bindingSource = new BindingSource();

        private readonly ComboBox _directionSelector;
        private readonly CheckBox _onlyOutOfSyncCheckBox;
        private readonly Label _summaryLabel;
        private readonly Button _selectOutOfSyncButton;
        private readonly Button _selectAllButton;
        private readonly Button _selectNoneButton;
        private readonly DataGridView _grid;
        private readonly Button _syncButton;
        private readonly Button _cancelButton;

        private List<ClashSyncRow> _allRows = new List<ClashSyncRow>();
        private List<ClashSyncRow> _visibleRows = new List<ClashSyncRow>();

        public int SyncedCount { get; private set; }

        public ClashSyncForm(Document document, IssueDatabase database)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _database = database ?? throw new ArgumentNullException(nameof(database));

            Text = Loc.Text(
                "Two-Way Clash Synchronization — BIM Issue Manager \u2194 Clash Detective",
                "ซิงค์ข้อมูล Clash สองทาง — BIM Issue Manager \u2194 Clash Detective");
            StartPosition = FormStartPosition.CenterParent;
            Width = 980;
            Height = 580;
            MinimumSize = new Size(780, 440);
            UiTheme.ApplyForm(this);

            _directionSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 360
            };
            _directionSelector.Items.Add(Loc.Text(
                "Push: BIM Issue Manager \u2192 Navisworks Clash Detective",
                "ส่งออก (Push): BIM Issue Manager \u2192 Navisworks Clash Detective"));
            _directionSelector.Items.Add(Loc.Text(
                "Pull: Navisworks Clash Detective \u2192 BIM Issue Manager",
                "ดึงกลับ (Pull): Navisworks Clash Detective \u2192 BIM Issue Manager"));
            _directionSelector.SelectedIndex = 0;
            UiTheme.StyleInput(_directionSelector);

            _onlyOutOfSyncCheckBox = new CheckBox
            {
                Text = Loc.Text("Show only out-of-sync issues", "แสดงเฉพาะประเด็นที่ข้อมูลยังไม่ตรงกัน"),
                AutoSize = true,
                Checked = false,
                ForeColor = UiTheme.Ink
            };

            _summaryLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2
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
                Text = Loc.Text("Sync Selected (0)", "ซิงค์ที่เลือก (0)"),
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

        private void BuildLayout()
        {
            var topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 78,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 8, 12, 6)
            };
            topPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topPanel.ClientSize);

            var topTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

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
                Margin = new Padding(0, 6, 8, 0)
            });
            _directionSelector.Margin = new Padding(0, 2, 16, 0);
            row1.Controls.Add(_directionSelector);

            _onlyOutOfSyncCheckBox.Margin = new Padding(0, 5, 0, 0);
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

            _summaryLabel.Margin = new Padding(0, 6, 0, 0);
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
            _selectOutOfSyncButton.Margin = new Padding(0, 1, 4, 0);
            _selectAllButton.Margin = new Padding(0, 1, 4, 0);
            _selectNoneButton.Margin = new Padding(0, 1, 0, 0);
            selectionFlow.Controls.Add(_selectOutOfSyncButton);
            selectionFlow.Controls.Add(_selectAllButton);
            selectionFlow.Controls.Add(_selectNoneButton);

            row2Table.Controls.Add(_summaryLabel, 0, 0);
            row2Table.Controls.Add(selectionFlow, 1, 0);

            topTable.Controls.Add(row1, 0, 0);
            topTable.Controls.Add(row2Table, 0, 1);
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
                    "Mapping: Open \u2194 New/Active \u00B7 In Progress \u2194 Reviewed \u00B7 Resolved \u2194 Resolved \u00B7 Closed \u2194 Approved",
                    "การจับคู่สถานะ: เปิด \u2194 New/Active \u00B7 กำลังดำเนินการ \u2194 Reviewed \u00B7 แก้ไขแล้ว \u2194 Resolved \u00B7 ปิดงาน \u2194 Approved"));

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
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.IssueId"), nameof(ClashSyncRow.IssueDisplayId), 90));
            grid.Columns.Add(CreateTextColumn(Loc.Get("Grid.Title"), nameof(ClashSyncRow.Title), 190));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Issue Status", "สถานะประเด็น"), nameof(ClashSyncRow.IssueStatusDisplay), 110));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Status", "สถานะ Clash"), nameof(ClashSyncRow.ClashStatusDisplay), 110));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Issue Assignee", "ผู้รับผิดชอบ (ประเด็น)"), nameof(ClashSyncRow.IssueAssignee), 130));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Clash Assignee", "ผู้รับผิดชอบ (Clash)"), nameof(ClashSyncRow.ClashAssignee), 130));
            grid.Columns.Add(CreateTextColumn(Loc.Text("Sync Status", "สถานะการซิงค์"), nameof(ClashSyncRow.SyncStateDisplay), 130));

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
            _onlyOutOfSyncCheckBox.CheckedChanged += (s, e) => ApplyFilter();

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

            if (string.Equals(
                _grid.Columns[e.ColumnIndex].Name,
                nameof(ClashSyncRow.SyncStateDisplay),
                StringComparison.Ordinal))
            {
                e.CellStyle.Font = UiTheme.SmallBoldFont;
                e.CellStyle.ForeColor = row.IsInSync ? UiTheme.Success : UiTheme.Warn;
            }
        }

        private void ReloadRows()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                _allRows = ClashIntegrationService.LoadSyncRows(_document, _database).ToList();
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
            var totalLinked = _allRows.Count;
            var outOfSync = _allRows.Count(r => r.IsClashFound && !r.IsInSync);
            var selectedCount = _visibleRows.Count(r => r.IsSelected && r.IsClashFound);

            _summaryLabel.Text = Loc.TextFormat(
                "Linked Clash Issues: {0} \u00B7 Out of Sync: {1} \u00B7 Selected: {2}",
                "ประเด็น Clash ที่เชื่อมไว้: {0} \u00B7 ยังไม่ตรงกัน: {1} \u00B7 เลือกอยู่: {2}",
                totalLinked,
                outOfSync,
                selectedCount);

            _syncButton.Text = Loc.TextFormat(
                "Sync Selected ({0})",
                "ซิงค์ที่เลือก ({0})",
                selectedCount);
            _syncButton.Enabled = selectedCount > 0;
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

            var direction = (ClashSyncDirection)Math.Max(0, _directionSelector.SelectedIndex);
            var synced = 0;
            var errors = new List<string>();

            Cursor = Cursors.WaitCursor;
            _syncButton.Enabled = false;

            try
            {
                foreach (var row in selected)
                {
                    if (direction == ClashSyncDirection.PushToClashDetective)
                    {
                        string errorMessage;
                        if (ClashIntegrationService.TryPushIssueToClash(_document, row.Issue, out errorMessage))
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
                            row.ClashItem,
                            out changed,
                            out errorMessage))
                        {
                            if (changed)
                            {
                                synced++;
                            }
                        }
                        else
                        {
                            errors.Add(row.IssueDisplayId + " (" + row.Title + "): " + errorMessage);
                        }
                    }
                }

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
            finally
            {
                Cursor = Cursors.Default;
                UpdateSummaryAndButtons();
            }
        }
    }
}
