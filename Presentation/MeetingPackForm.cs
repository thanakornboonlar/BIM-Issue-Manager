using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Reporting;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Multi-building BIM Coordination Meeting Pack builder dialog:
    /// combines Issues, Thumbnails, Comments, and Clash Test Snapshots across
    /// multiple NWF models or SQLite/Clash XML sources into a 5-sheet .xlsx workbook.
    /// </summary>
    internal sealed class MeetingPackForm : Form
    {
        private sealed class BuildingGridRow
        {
            public MeetingBuildingSource Source { get; }
            public BuildingGridRow(MeetingBuildingSource source)
            {
                Source = source ?? throw new ArgumentNullException(nameof(source));
            }

            public bool Included
            {
                get => Source.Included;
                set => Source.Included = value;
            }

            public string BuildingCode
            {
                get => Source.BuildingCode;
                set => Source.BuildingCode = value ?? string.Empty;
            }

            public string ModelDisplay
            {
                get
                {
                    if (!string.IsNullOrWhiteSpace(Source.ModelFilePath))
                    {
                        return Source.IsActiveDocument
                            ? Path.GetFileName(Source.ModelFilePath) + Loc.Text(" (Active)", " (โมเดลที่เปิดอยู่)")
                            : Source.ModelFilePath;
                    }

                    if (!string.IsNullOrWhiteSpace(Source.DatabasePath))
                    {
                        return Source.DatabasePath;
                    }

                    return Source.ClashXmlPath ?? string.Empty;
                }
            }

            public string IssueSummary { get; set; } = string.Empty;
            public string ClashSummary { get; set; } = string.Empty;
            public string ClashOrigin { get; set; } = string.Empty;
        }

        private readonly Document _activeDocument;
        private readonly IssueDatabase _activeDatabase;
        private readonly string _modelKey;
        private readonly HashSet<Guid> _activeGridFilteredIssueIds;
        private readonly string _syncChannelFolderPath;
        private readonly MeetingPackProfile _profile;

        private readonly BindingList<BuildingGridRow> _buildingRows = new BindingList<BuildingGridRow>();
        private readonly BindingList<MeetingAgendaItem> _agendaRows = new BindingList<MeetingAgendaItem>();
        private readonly BindingList<MeetingAttendee> _attendeeRows = new BindingList<MeetingAttendee>();
        private readonly ToolTip _toolTip = new ToolTip();

        private DataGridView _buildingsGrid;
        private DataGridView _agendaGrid;
        private DataGridView _attendeesGrid;
        private DataGridViewComboBoxColumn _attendeeRoleColumn;

        private TextBox _projectBox;
        private TextBox _meetingNumBox;
        private TextBox _topicBox;
        private TextBox _cycleBox;
        private TextBox _dateBox;
        private TextBox _timeRangeBox;
        private TextBox _startTimeBox;
        private TextBox _locationBox;
        private Button _advanceMeetingButton;
        private Button _undoRolloverButton;
        private Label _rolloverStatusLabel;
        private MeetingPackRolloverState _rolloverUndoState;

        private TextBox _purposeBox;
        private TextBox _overviewBox;
        private Label _deltaPreviewLabel;
        private Button _syncDirectoryButton;
        private Label _attendeeSyncStatusLabel;
        private TextBox _nextDateBox;
        private TextBox _nextTimeBox;
        private TextBox _nextLocationBox;
        private TextBox _nextTopicBox;
        private TextBox _recorderNameBox;
        private Button _pickRecorderButton;
        private TextBox _recorderRoleBox;
        private ContextMenuStrip _recorderPickerMenu;

        private ComboBox _issueScopeCombo;
        private CheckBox _injectLiveStatsCheck;
        private CheckBox _includeDraftsCheck;
        private CheckBox _priorityWatchersCheck;
        private CheckBox _beforeAfterPhotosCheck;
        private ComboBox _imageModeCombo;

        private CheckBox _sheetAgendaCheck;
        private CheckBox _sheetMinutesCheck;
        private CheckBox _sheetIssueLogCheck;
        private CheckBox _sheetClashCheck;
        private CheckBox _sheetRolesCheck;
        private CheckBox _sheetKpiCheck;
        private Label _sheetCountBadgeLabel;

        private CheckBox _autoFilterCheck;
        private CheckBox _printReadyCheck;
        private CheckBox _nativeChartCheck;
        private CheckBox _wowDeltaCheck;

        private CheckBox _copyDigestCheck;
        private CheckBox _splitByTeamCheck;
        private Button _previewDigestOptionsButton;
        private Button _footerPreviewDigestButton;

        private Label _footerSummaryLabel;
        private Button _exportButton;
        private MeetingPackDataset _currentDataset;
        private bool _suppressUiEvents;

        public MeetingPackForm(
            Document activeDocument,
            IssueDatabase activeDatabase,
            string modelKey,
            string modelDisplayName,
            IEnumerable<Guid> activeGridFilteredIssueIds = null,
            string syncChannelFolderPath = null)
        {
            _activeDocument = activeDocument;
            _activeDatabase = activeDatabase;
            _modelKey = modelKey ?? string.Empty;
            _activeGridFilteredIssueIds = activeGridFilteredIssueIds != null
                ? new HashSet<Guid>(activeGridFilteredIssueIds)
                : null;
            _syncChannelFolderPath = syncChannelFolderPath;

            _profile = MeetingPackDataBuilder.LoadOrCreateProfile(
                _modelKey,
                modelDisplayName,
                activeDatabase == null ? string.Empty : activeDatabase.DatabasePath);

            Text = Loc.Text(
                "BIM Meeting Pack Workbook (.xlsx) — Multi-Building Report",
                "ชุดรายงานการประชุม BIM (.xlsx) — รวมหลายอาคาร / หลาย NWF");
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1040, 700);
            MinimumSize = new Size(920, 590);
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            BuildLayout();
            BindProfileToControls();
            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: true);
        }

        private void BuildLayout()
        {
            var bottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10)
            };
            bottom.Paint += (s, e) =>
            {
                using (var p = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(p, 0, 0, bottom.ClientSize.Width, 0);
                }
            };

            _footerSummaryLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            var closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(closeButton);

            _footerPreviewDigestButton = new Button
            {
                Text = Loc.Get("MeetingPack.PreviewDigestButton")
            };
            UiTheme.StyleActionButton(_footerPreviewDigestButton);
            _footerPreviewDigestButton.Click += (s, e) => OpenDigestPreviewModal();
            _toolTip.SetToolTip(_footerPreviewDigestButton, Loc.Get("Tip.MeetingPack.PreviewDigest"));

            _exportButton = new Button
            {
                Text = Loc.Text("Export Meeting Pack (.xlsx)...", "ส่งออกชุดรายงานประชุม (.xlsx)...")
            };
            UiTheme.StylePrimaryButton(_exportButton);
            _exportButton.Click += ExportButton_Click;
            _toolTip.SetToolTip(_exportButton, Loc.Get("Tip.MeetingPack.Export"));
            UiTheme.AlignButtonRow(_footerPreviewDigestButton, _exportButton, closeButton);

            var rightButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            closeButton.Margin = new Padding(6, 2, 0, 0);
            _exportButton.Margin = new Padding(6, 2, 0, 0);
            _footerPreviewDigestButton.Margin = new Padding(0, 2, 0, 0);
            rightButtons.Controls.Add(closeButton);
            rightButtons.Controls.Add(_exportButton);
            rightButtons.Controls.Add(_footerPreviewDigestButton);

            bottom.Controls.Add(_footerSummaryLabel);
            bottom.Controls.Add(rightButtons);

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6),
                Font = UiTheme.SmallBoldFont
            };
            var tab1 = new TabPage(Loc.Text("1. Buildings & Sources (.nwf / XML)", "1. อาคาร & แหล่งข้อมูล (.nwf / XML)")) { BackColor = UiTheme.Canvas };
            var tab2 = new TabPage(Loc.Text("2. Meeting & Agenda", "2. ข้อมูลประชุม & วาระ (Agenda)")) { BackColor = UiTheme.Canvas };
            var tab3 = new TabPage(Loc.Text("3. Minutes & Attendees", "3. บันทึกประชุม & ผู้เข้าร่วม (Minutes)")) { BackColor = UiTheme.Canvas };
            var tab4 = new TabPage(Loc.Get("MeetingPack.Tab4Title")) { BackColor = UiTheme.Canvas };

            BuildBuildingsTab(tab1);
            BuildAgendaTab(tab2);
            BuildMinutesTab(tab3);
            BuildOptionsTab(tab4);

            tabs.TabPages.AddRange(new[] { tab1, tab2, tab3, tab4 });
            Controls.Add(tabs);
            Controls.Add(bottom);
            CancelButton = closeButton;
        }

        private void BuildBuildingsTab(TabPage tab)
        {
            var topCard = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = UiTheme.Surface, Padding = new Padding(12, 10, 12, 10) };
            topCard.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topCard.ClientSize);

            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = UiTheme.Surface };

            var addNwfBtn = new Button { Text = Loc.Text("+ Add Building (.nwf / .db / .xml)...", "+ เพิ่มอาคาร (.nwf / .db / .xml)...") };
            UiTheme.StylePrimaryButton(addNwfBtn);
            addNwfBtn.Margin = new Padding(0, 0, 6, 0);
            addNwfBtn.Click += AddBuildingButton_Click;

            var importXmlBtn = new Button { Text = Loc.Text("+ Attach / Update Clash XML...", "+ แนบ / เปลี่ยน Clash XML...") };
            UiTheme.StyleActionButton(importXmlBtn);
            importXmlBtn.Margin = new Padding(0, 0, 6, 0);
            importXmlBtn.Click += ImportXmlForSelectedButton_Click;

            var refreshActiveBtn = new Button { Text = Loc.Text("Refresh Active Clash Snapshot", "รีเฟรช Clash ของโมเดลที่เปิดอยู่") };
            UiTheme.StyleActionButton(refreshActiveBtn);
            refreshActiveBtn.Margin = new Padding(0, 0, 6, 0);
            refreshActiveBtn.Click += RefreshActiveClashButton_Click;

            var removeBtn = new Button { Text = Loc.Text("Remove Selected", "นำอาคารออก") };
            UiTheme.StyleActionButton(removeBtn);
            removeBtn.Margin = new Padding(0);
            removeBtn.Click += RemoveSelectedBuildingButton_Click;

            UiTheme.AlignButtonRow(addNwfBtn, importXmlBtn, refreshActiveBtn, removeBtn);
            _toolTip.SetToolTip(addNwfBtn, Loc.Get("Tip.MeetingPack.AddBuilding"));
            _toolTip.SetToolTip(importXmlBtn, Loc.Get("Tip.MeetingPack.AttachXml"));
            _toolTip.SetToolTip(refreshActiveBtn, Loc.Get("Tip.MeetingPack.RefreshClash"));
            _toolTip.SetToolTip(removeBtn, Loc.Get("Tip.MeetingPack.RemoveBuilding"));
            flow.Controls.AddRange(new Control[] { addNwfBtn, importXmlBtn, refreshActiveBtn, removeBtn });
            topCard.Controls.Add(flow);

            _buildingsGrid = CreateStyledGrid(_buildingRows);
            _buildingsGrid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.Included),
                HeaderText = Loc.Text("Use", "รวม"),
                Width = 46,
                MinimumWidth = 46,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Resizable = DataGridViewTriState.False
            });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.BuildingCode),
                HeaderText = Loc.Text("Building Code (Editable)", "ชื่อย่ออาคาร (แก้ไขได้)"),
                FillWeight = 16F,
                MinimumWidth = 110
            });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.ModelDisplay),
                HeaderText = Loc.Text("Model (.nwf) / Database / XML", "ไฟล์โมเดล (.nwf) / ฐานข้อมูล / XML"),
                FillWeight = 34F,
                MinimumWidth = 200,
                ReadOnly = true
            });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.IssueSummary),
                HeaderText = Loc.Text("Issue Log", "ประเด็น"),
                FillWeight = 11F,
                MinimumWidth = 80,
                ReadOnly = true
            });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.ClashSummary),
                HeaderText = Loc.Text("Clash Tests", "ผล Clash"),
                FillWeight = 16F,
                MinimumWidth = 120,
                ReadOnly = true
            });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(BuildingGridRow.ClashOrigin),
                HeaderText = Loc.Text("Clash Source", "แหล่งข้อมูล Clash"),
                FillWeight = 23F,
                MinimumWidth = 140,
                ReadOnly = true
            });

            var buildingContextMenu = new ContextMenuStrip { Font = UiTheme.SmallFont };
            var clearXmlMenuItem = new ToolStripMenuItem(Loc.Text("Clear Clash XML Override", "ล้างไฟล์ XML ของแถวนี้"));
            clearXmlMenuItem.Click += (s, e) =>
            {
                if (_buildingsGrid.CurrentRow?.DataBoundItem is BuildingGridRow row && !string.IsNullOrWhiteSpace(row.Source.ClashXmlPath))
                {
                    row.Source.ClashXmlPath = string.Empty;
                    RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
                }
            };
            buildingContextMenu.Opening += (s, e) =>
            {
                var row = _buildingsGrid.CurrentRow?.DataBoundItem as BuildingGridRow;
                clearXmlMenuItem.Enabled = row != null && !string.IsNullOrWhiteSpace(row.Source.ClashXmlPath);
            };
            buildingContextMenu.Items.Add(clearXmlMenuItem);
            _buildingsGrid.ContextMenuStrip = buildingContextMenu;
            _buildingsGrid.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    var hit = _buildingsGrid.HitTest(e.X, e.Y);
                    if (hit.RowIndex >= 0 && hit.RowIndex < _buildingsGrid.Rows.Count)
                    {
                        _buildingsGrid.ClearSelection();
                        _buildingsGrid.Rows[hit.RowIndex].Selected = true;
                        _buildingsGrid.CurrentCell = _buildingsGrid.Rows[hit.RowIndex].Cells[0];
                    }
                }
            };

            _buildingsGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_buildingsGrid.IsCurrentCellDirty && _buildingsGrid.CurrentCell is DataGridViewCheckBoxCell)
                {
                    _buildingsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            _buildingsGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
                }
            };

            tab.Controls.Add(_buildingsGrid);
            tab.Controls.Add(topCard);
        }

        private void BuildAgendaTab(TabPage tab)
        {
            var metaPanel = new Panel { Dock = DockStyle.Top, Height = 192, BackColor = UiTheme.Surface, Padding = new Padding(12, 8, 12, 10) };
            metaPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, metaPanel.ClientSize);

            var metaHeader = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 36,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(0, 0, 0, 4)
            };
            metaHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            metaHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _rolloverStatusLabel = new Label
            {
                Text = Loc.Text("CURRENT MEETING METADATA", "ข้อมูลการประชุมปัจจุบัน (MEETING METADATA)"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Brand,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            metaHeader.Controls.Add(_rolloverStatusLabel, 0, 0);

            var rolloverFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _advanceMeetingButton = new Button { Text = Loc.Get("MeetingPack.AdvanceButton") };
            UiTheme.StyleFilterButton(_advanceMeetingButton, true);
            _advanceMeetingButton.Click += AdvanceMeetingButton_Click;
            _toolTip.SetToolTip(_advanceMeetingButton, Loc.Get("Tip.MeetingPack.AdvanceMeeting"));

            _undoRolloverButton = new Button
            {
                Text = Loc.Get("MeetingPack.UndoRolloverButton"),
                Visible = false
            };
            UiTheme.StyleActionButton(_undoRolloverButton);
            _undoRolloverButton.Click += UndoRolloverButton_Click;
            _toolTip.SetToolTip(_undoRolloverButton, Loc.Get("Tip.MeetingPack.UndoRollover"));

            UiTheme.AlignButtonRow(_advanceMeetingButton, _undoRolloverButton);
            _advanceMeetingButton.Margin = new Padding(0, 1, 0, 1);
            _undoRolloverButton.Margin = new Padding(0, 1, 6, 1);
            rolloverFlow.Controls.Add(_advanceMeetingButton);
            rolloverFlow.Controls.Add(_undoRolloverButton);
            metaHeader.Controls.Add(rolloverFlow, 1, 0);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4, BackColor = UiTheme.Surface };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int r = 0; r < 4; r++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

            _projectBox = AddLabeledBox(grid, 0, 0, Loc.Text("Project:", "โครงการ:"));
            _meetingNumBox = AddLabeledBox(grid, 0, 2, Loc.Text("Meeting #:", "การประชุม:"));
            _topicBox = AddLabeledBox(grid, 1, 0, Loc.Text("Subject:", "หัวข้อประชุม:"));
            _cycleBox = AddLabeledBox(grid, 1, 2, Loc.Text("Cycle:", "รอบตรวจ:"));
            _dateBox = AddLabeledBox(grid, 2, 0, Loc.Text("Date:", "วันที่ประชุม:"));
            _timeRangeBox = AddLabeledBox(grid, 2, 2, Loc.Text("Time:", "เวลา:"));
            _locationBox = AddLabeledBox(grid, 3, 0, Loc.Text("Location:", "สถานที่:"));
            _startTimeBox = AddLabeledBox(grid, 3, 2, Loc.Text("Start Time:", "เวลาเริ่ม (HH:mm:ss):"));

            metaPanel.Controls.Add(grid);
            metaPanel.Controls.Add(metaHeader);

            var toolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = UiTheme.Canvas,
                Padding = new Padding(12, 6, 12, 6)
            };
            var toolbarLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Canvas,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            toolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            toolbarLayout.Controls.Add(new Label
            {
                Text = Loc.Text("Agenda Items (live Clash/Issue stats follow topic automatically)", "วาระการประชุม (สถิติ Clash/Issue อัปเดตตามหัวข้ออัตโนมัติ)"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);

            var actionStrip = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(8, 0, 0, 0),
                Padding = new Padding(0),
                BackColor = UiTheme.Canvas
            };

            var addAgendaBtn = new Button { Text = Loc.Text("+ Add Item", "+ เพิ่มวาระ") };
            UiTheme.StyleFilterButton(addAgendaBtn, true);
            addAgendaBtn.Click += (s, e) => AddAgendaItemButton_Click();

            var moveUpBtn = new Button { Text = "↑" };
            UiTheme.StyleActionButton(moveUpBtn);
            moveUpBtn.Click += (s, e) => MoveSelectedAgendaItem(-1);

            var moveDownBtn = new Button { Text = "↓" };
            UiTheme.StyleActionButton(moveDownBtn);
            moveDownBtn.Click += (s, e) => MoveSelectedAgendaItem(1);

            var removeAgendaBtn = new Button { Text = Loc.Text("Remove Selected", "ลบรายการที่เลือก") };
            UiTheme.StyleDangerButton(removeAgendaBtn);
            removeAgendaBtn.Click += (s, e) => TryRemoveSelectedAgendaItems(true);

            var resetAgendaBtn = new Button { Text = Loc.Text("Reset Default 7 Items", "รีเซ็ตวาระมาตรฐาน 7 ข้อ") };
            UiTheme.StyleActionButton(resetAgendaBtn);
            resetAgendaBtn.Click += (s, e) =>
            {
                _agendaRows.Clear();
                foreach (var item in MeetingStandardDirectory.CreateDefaultAgendaItems())
                {
                    _agendaRows.Add(item);
                }
                RenumberAgendaItems();
            };

            UiTheme.AlignButtonRow(addAgendaBtn, moveUpBtn, moveDownBtn, removeAgendaBtn, resetAgendaBtn);
            moveUpBtn.Width = 34;
            moveDownBtn.Width = 34;
            actionStrip.Controls.AddRange(new Control[] { addAgendaBtn, moveUpBtn, moveDownBtn, removeAgendaBtn, resetAgendaBtn });
            toolbarLayout.Controls.Add(actionStrip, 1, 0);
            toolbar.Controls.Add(toolbarLayout);

            _agendaGrid = CreateStyledGrid(_agendaRows);
            _agendaGrid.MultiSelect = true;
            _agendaGrid.AllowUserToAddRows = false;
            _agendaGrid.AllowUserToDeleteRows = false;
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAgendaItem.Order),
                HeaderText = Loc.Text("#", "ลำดับ"),
                Width = 50,
                MinimumWidth = 46,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ReadOnly = true
            });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAgendaItem.Topic),
                HeaderText = Loc.Text("Agenda Topic", "วาระ"),
                FillWeight = 28F,
                MinimumWidth = 160
            });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAgendaItem.Details),
                HeaderText = Loc.Text("Details", "รายละเอียด"),
                FillWeight = 42F,
                MinimumWidth = 200
            });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAgendaItem.Presenter),
                HeaderText = Loc.Text("Presenter", "ผู้นำเสนอ"),
                FillWeight = 20F,
                MinimumWidth = 130
            });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAgendaItem.DurationMinutes),
                HeaderText = Loc.Text("Minutes", "เวลา (นาที)"),
                Width = 80,
                MinimumWidth = 70,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None
            });

            var agendaMenu = new ContextMenuStrip();
            agendaMenu.Items.Add(Loc.Text("+ Add Item", "+ เพิ่มวาระ"), null, (s, e) => AddAgendaItemButton_Click());
            agendaMenu.Items.Add(Loc.Text("Move Up (↑)", "เลื่อนขึ้น (↑)"), null, (s, e) => MoveSelectedAgendaItem(-1));
            agendaMenu.Items.Add(Loc.Text("Move Down (↓)", "เลื่อนลง (↓)"), null, (s, e) => MoveSelectedAgendaItem(1));
            agendaMenu.Items.Add(new ToolStripSeparator());
            agendaMenu.Items.Add(Loc.Text("Delete Selected Row(s)", "ลบรายการที่เลือก"), null, (s, e) => TryRemoveSelectedAgendaItems(true));
            _agendaGrid.ContextMenuStrip = agendaMenu;
            _agendaGrid.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right)
                {
                    return;
                }
                var hit = _agendaGrid.HitTest(e.X, e.Y);
                if (hit.RowIndex >= 0 && hit.RowIndex < _agendaGrid.Rows.Count && !_agendaGrid.Rows[hit.RowIndex].Selected)
                {
                    _agendaGrid.ClearSelection();
                    _agendaGrid.Rows[hit.RowIndex].Selected = true;
                    _agendaGrid.CurrentCell = _agendaGrid.Rows[hit.RowIndex].Cells[1];
                }
            };
            _agendaGrid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete && !_agendaGrid.IsCurrentCellInEditMode)
                {
                    e.Handled = true;
                    TryRemoveSelectedAgendaItems(true);
                }
            };

            tab.Controls.Add(_agendaGrid);
            tab.Controls.Add(toolbar);
            tab.Controls.Add(metaPanel);
        }

        private void BuildMinutesTab(TabPage tab)
        {
            var topSection = new Panel { Dock = DockStyle.Top, Height = 248, BackColor = UiTheme.Surface, Padding = new Padding(12) };
            topSection.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topSection.ClientSize);

            var topGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, BackColor = UiTheme.Surface };
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            topGrid.Controls.Add(new Label
            {
                Text = Loc.Text("Purpose (1 item per line):", "วัตถุประสงค์การประชุม (บรรทัดละ 1 ข้อ):"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);

            var overviewHdr = new Panel { Dock = DockStyle.Fill };
            overviewHdr.Controls.Add(new Label
            {
                Text = Loc.Text("Executive Overview:", "สรุปภาพรวมประเด็น (Executive Overview):"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Left,
                AutoSize = true
            });
            var autoGenBtn = new Button { Text = Loc.Text("Auto-Generate from Buildings", "Auto-Generate จากข้อมูลอาคาร"), Dock = DockStyle.Right };
            UiTheme.StyleFilterButton(autoGenBtn, true);
            autoGenBtn.Click += (s, e) =>
            {
                RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
                _overviewBox.Text = NormalizeWinFormsLines(MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset));
            };
            _toolTip.SetToolTip(autoGenBtn, Loc.Get("Tip.MeetingPack.AutoGenOverview"));
            overviewHdr.Controls.Add(autoGenBtn);
            topGrid.Controls.Add(overviewHdr, 1, 0);

            _deltaPreviewLabel = new Label
            {
                Text = Loc.Get("MeetingPack.DeltaNoBaseline"),
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.Ink2,
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 2, 0, 2),
                UseMnemonic = false
            };
            _deltaPreviewLabel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _deltaPreviewLabel.ClientSize.Width - 1, _deltaPreviewLabel.ClientSize.Height - 1);
                }
            };
            topGrid.Controls.Add(_deltaPreviewLabel, 1, 1);

            _purposeBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = UiTheme.SmallFont, Margin = new Padding(0, 4, 10, 0) };
            _overviewBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = UiTheme.SmallFont, Margin = new Padding(0, 4, 0, 0) };
            UiTheme.StyleInput(_purposeBox);
            UiTheme.StyleInput(_overviewBox);

            topGrid.Controls.Add(_purposeBox, 0, 1);
            topGrid.SetRowSpan(_purposeBox, 2);
            topGrid.Controls.Add(_overviewBox, 1, 2);
            topSection.Controls.Add(topGrid);

            // Next Meeting & Recorder bar
            var nextPanel = new Panel { Dock = DockStyle.Bottom, Height = 80, BackColor = UiTheme.Surface, Padding = new Padding(12, 8, 12, 8) };
            var nextGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 2 };
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            nextGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            nextGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            nextGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            _nextDateBox = AddLabeledBox(nextGrid, 0, 0, Loc.Text("Next Date:", "นัดครั้งถัดไป:"));
            _nextTimeBox = AddLabeledBox(nextGrid, 0, 2, Loc.Text("Next Time:", "เวลา:"));
            _nextLocationBox = AddLabeledBox(nextGrid, 0, 4, Loc.Text("Next Room:", "สถานที่:"));
            _nextTopicBox = AddLabeledBox(nextGrid, 1, 0, Loc.Text("Next Topic:", "วาระสำคัญ:"));
            _recorderNameBox = AddLabeledBoxWithPicker(
                nextGrid,
                1,
                2,
                Loc.Text("Recorder:", "ผู้บันทึก:"),
                out _pickRecorderButton);
            _toolTip.SetToolTip(_pickRecorderButton, Loc.Get("Tip.MeetingPack.PickRecorder"));
            _pickRecorderButton.Click += (s, e) =>
            {
                var attendeeNames = _attendeeRows
                    .Select(a => a?.FullName)
                    .Where(n => !string.IsNullOrWhiteSpace(n));
                TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                    ref _recorderPickerMenu,
                    _pickRecorderButton,
                    _recorderNameBox.Text,
                    attendeeNames,
                    (matched, name) =>
                    {
                        _recorderNameBox.Text = name;
                        if (matched != null && !string.IsNullOrWhiteSpace(matched.Role))
                        {
                            _recorderRoleBox.Text = matched.Role;
                        }
                    },
                    includeClearOption: false);
            };
            _recorderRoleBox = AddLabeledBox(nextGrid, 1, 4, Loc.Text("Role:", "ตำแหน่ง:"));
            nextPanel.Controls.Add(nextGrid);

            var attToolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = UiTheme.Canvas,
                Padding = new Padding(12, 6, 12, 6)
            };
            var attToolbarLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Canvas,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            attToolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            attToolbarLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _attendeeSyncStatusLabel = new Label
            {
                Text = Loc.Text("Attendees (sync from directory or change Role to auto-fill Department):", "รายชื่อผู้เข้าร่วม (Sync จากทำเนียบ หรือเลือก Role เพื่อเติมแผนกอัตโนมัติ):"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            attToolbarLayout.Controls.Add(_attendeeSyncStatusLabel, 0, 0);

            var attBtnFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Canvas,
                Margin = new Padding(8, 0, 0, 0),
                Padding = Padding.Empty
            };

            _syncDirectoryButton = new Button
            {
                Text = Loc.Get("MeetingPack.SyncDirectoryButton")
            };
            UiTheme.StyleFilterButton(_syncDirectoryButton, true);
            _syncDirectoryButton.Click += SyncDirectoryButton_Click;
            _toolTip.SetToolTip(_syncDirectoryButton, Loc.Get("Tip.MeetingPack.SyncDirectory"));

            var addAttBtn = new Button
            {
                Text = Loc.Text("+ Add Attendee", "+ เพิ่มรายชื่อ")
            };
            UiTheme.StyleActionButton(addAttBtn);
            addAttBtn.Click += (s, e) => AddAttendeeButton_Click();

            var moveAttUpBtn = new Button { Text = "↑" };
            UiTheme.StyleActionButton(moveAttUpBtn);
            moveAttUpBtn.Click += (s, e) => MoveSelectedAttendeeItem(-1);

            var moveAttDownBtn = new Button { Text = "↓" };
            UiTheme.StyleActionButton(moveAttDownBtn);
            moveAttDownBtn.Click += (s, e) => MoveSelectedAttendeeItem(1);

            var pickRoleBtn = new Button
            {
                Text = Loc.Text("+ Pick / Manage Roles...", "+ เลือก / จัดการตำแหน่ง...")
            };
            UiTheme.StyleActionButton(pickRoleBtn);
            pickRoleBtn.Click += PickRoleButton_Click;
            _toolTip.SetToolTip(pickRoleBtn, Loc.Get("Tip.MeetingPack.PickRole"));

            var teamDirectoryBtn = new Button
            {
                Text = Loc.Text("Team Directory...", "ทำเนียบทีมกลาง...")
            };
            UiTheme.StyleActionButton(teamDirectoryBtn);
            teamDirectoryBtn.Click += OpenTeamDirectoryButton_Click;
            _toolTip.SetToolTip(teamDirectoryBtn, Loc.Get("Tip.MeetingPack.TeamDirectory"));

            var removeAttBtn = new Button
            {
                Text = Loc.Text("Remove Selected", "ลบรายการที่เลือก")
            };
            UiTheme.StyleDangerButton(removeAttBtn);
            removeAttBtn.Click += (s, e) => RemoveSelectedAttendeeRows();

            UiTheme.AlignButtonRow(_syncDirectoryButton, addAttBtn, moveAttUpBtn, moveAttDownBtn, pickRoleBtn, teamDirectoryBtn, removeAttBtn);
            moveAttUpBtn.Width = 34;
            moveAttDownBtn.Width = 34;
            attBtnFlow.Controls.AddRange(new Control[] { _syncDirectoryButton, addAttBtn, moveAttUpBtn, moveAttDownBtn, pickRoleBtn, teamDirectoryBtn, removeAttBtn });
            attToolbarLayout.Controls.Add(attBtnFlow, 1, 0);
            attToolbar.Controls.Add(attToolbarLayout);

            _attendeesGrid = CreateStyledGrid(_attendeeRows);
            _attendeesGrid.MultiSelect = true;
            _attendeesGrid.AllowUserToAddRows = false;
            _attendeesGrid.AllowUserToDeleteRows = false;
            _attendeesGrid.DataError += (s, e) => { e.ThrowException = false; };
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.Order),
                HeaderText = Loc.Text("#", "ลำดับ"),
                Width = 50,
                MinimumWidth = 46,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ReadOnly = true
            });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.FullName),
                HeaderText = Loc.Text("Full Name", "ชื่อ-นามสกุล"),
                FillWeight = 22F,
                MinimumWidth = 125
            });
            _attendeeRoleColumn = new DataGridViewComboBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.Role),
                HeaderText = Loc.Text("Role", "ตำแหน่ง"),
                FillWeight = 22F,
                MinimumWidth = 135,
                FlatStyle = FlatStyle.Flat,
                DisplayStyleForCurrentCellOnly = true
            };
            RefreshAttendeeRoleComboOptions();
            _attendeesGrid.Columns.Add(_attendeeRoleColumn);
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.Department),
                HeaderText = Loc.Text("Department (Auto)", "หน่วยงาน / ฝ่าย (อัตโนมัติ)"),
                FillWeight = 22F,
                MinimumWidth = 125,
                ReadOnly = true,
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = UiTheme.SurfaceAlt,
                    ForeColor = UiTheme.Ink2,
                    SelectionBackColor = UiTheme.BrandSoft,
                    SelectionForeColor = UiTheme.Ink2
                }
            });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.Email),
                HeaderText = "Email",
                FillWeight = 20F,
                MinimumWidth = 120
            });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(MeetingAttendee.Status),
                HeaderText = Loc.Text("Attendance", "สถานะ (เข้าร่วม / ลาประชุม)"),
                FillWeight = 14F,
                MinimumWidth = 100
            });

            _attendeesGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_attendeesGrid.IsCurrentCellDirty && _attendeesGrid.CurrentCell is DataGridViewComboBoxCell)
                {
                    _attendeesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            _attendeesGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _attendeeRows.Count || e.ColumnIndex < 0)
                {
                    return;
                }

                if (_attendeesGrid.Columns[e.ColumnIndex] == _attendeeRoleColumn)
                {
                    ApplyRolePresetDepartmentToAttendee(_attendeeRows[e.RowIndex]);
                    _attendeesGrid.InvalidateRow(e.RowIndex);
                }
            };

            var attContextMenu = new ContextMenuStrip { Font = UiTheme.SmallFont };
            attContextMenu.Items.Add(Loc.Text("+ Add Attendee", "+ เพิ่มรายชื่อ"), null, (s, e) => AddAttendeeButton_Click());
            attContextMenu.Items.Add(Loc.Text("Move Up (↑)", "เลื่อนขึ้น (↑)"), null, (s, e) => MoveSelectedAttendeeItem(-1));
            attContextMenu.Items.Add(Loc.Text("Move Down (↓)", "เลื่อนลง (↓)"), null, (s, e) => MoveSelectedAttendeeItem(1));
            attContextMenu.Items.Add(new ToolStripSeparator());
            var deleteRowMenuItem = new ToolStripMenuItem(Loc.Text("Delete Selected Row(s)", "ลบแถวที่เลือก"));
            deleteRowMenuItem.Click += (s, e) => RemoveSelectedAttendeeRows();
            attContextMenu.Items.Add(deleteRowMenuItem);
            _attendeesGrid.ContextMenuStrip = attContextMenu;
            _attendeesGrid.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    var hit = _attendeesGrid.HitTest(e.X, e.Y);
                    if (hit.RowIndex >= 0 && hit.RowIndex < _attendeesGrid.Rows.Count && !_attendeesGrid.Rows[hit.RowIndex].Selected)
                    {
                        _attendeesGrid.ClearSelection();
                        _attendeesGrid.Rows[hit.RowIndex].Selected = true;
                        _attendeesGrid.CurrentCell = _attendeesGrid.Rows[hit.RowIndex].Cells[1];
                    }
                }
            };
            _attendeesGrid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete && !_attendeesGrid.IsCurrentCellInEditMode)
                {
                    RemoveSelectedAttendeeRows();
                    e.Handled = true;
                }
            };

            tab.Controls.Add(_attendeesGrid);
            tab.Controls.Add(attToolbar);
            tab.Controls.Add(topSection);
            tab.Controls.Add(nextPanel);
        }

        private void BuildOptionsTab(TabPage tab)
        {
            var scrollHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Canvas,
                AutoScroll = true,
                Padding = new Padding(12)
            };

            var cardsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = UiTheme.Canvas,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            cardsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cardsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cardsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cardsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Card A: Issue Scope & Log Columns
            var cardA = CreateOptionsCard(Loc.Get("MeetingPack.CardA"), out var bodyA);
            cardA.Margin = new Padding(0, 0, 8, 8);
            var scopeRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2, RowCount = 1, BackColor = UiTheme.Surface };
            scopeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            scopeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            scopeRow.Controls.Add(new Label
            {
                Text = Loc.Get("MeetingPack.ScopeLabel"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, 0);
            _issueScopeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                Margin = new Padding(0, 2, 0, 2)
            };
            _issueScopeCombo.Items.AddRange(new object[]
            {
                Loc.Get("MeetingPack.ScopeAllPublished"),
                Loc.Get("MeetingPack.ScopeActiveOnly"),
                Loc.Get("MeetingPack.ScopeLast7Days"),
                Loc.Get("MeetingPack.ScopeCurrentGrid")
            });
            _issueScopeCombo.SelectedIndex = 0;
            _issueScopeCombo.SelectedIndexChanged += OnOptionControlChanged;
            UiTheme.StyleInput(_issueScopeCombo);
            _toolTip.SetToolTip(_issueScopeCombo, Loc.Get("Tip.MeetingPack.Scope"));
            scopeRow.Controls.Add(_issueScopeCombo, 1, 0);

            _includeDraftsCheck = CreateOptionCheckBox(
                Loc.Text("Include local Draft issues (default: Published only)", "รวมประเด็นฉบับร่าง (Draft) ในรายงานด้วย"),
                false,
                Loc.Get("Tip.MeetingPack.IncludeDrafts"));
            _priorityWatchersCheck = CreateOptionCheckBox(
                Loc.Get("MeetingPack.PriorityWatchersCheck"),
                true,
                Loc.Get("Tip.MeetingPack.PriorityWatchers"));
            _beforeAfterPhotosCheck = CreateOptionCheckBox(
                Loc.Get("MeetingPack.BeforeAfterCheck"),
                true,
                Loc.Get("Tip.MeetingPack.BeforeAfter"));
            _injectLiveStatsCheck = CreateOptionCheckBox(
                Loc.Text("Auto-inject live Clash & Issue stats into Agenda", "แทรกตัวเลขสถิติ Clash & Issue จริงลงในวาระอัตโนมัติ"),
                true,
                Loc.Get("Tip.MeetingPack.InjectStats"));

            var imgRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2, RowCount = 1, BackColor = UiTheme.Surface, Margin = new Padding(0, 6, 0, 0) };
            imgRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            imgRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            imgRow.Controls.Add(new Label
            {
                Text = Loc.Text("Thumbnails:", "โหมดแทรกรูปภาพ:"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, 0);
            _imageModeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Font = UiTheme.SmallFont, Margin = new Padding(0, 2, 0, 2) };
            _imageModeCombo.Items.Add(Loc.Text("Place in cell (Microsoft 365 — Recommended)", "ฝังรูปลงในเซลล์ (Place in cell) — Excel 365"));
            _imageModeCombo.Items.Add(Loc.Text("Floating picture in cell (All Excel versions)", "วางรูปภาพลอยในเซลล์ (Floating) — ทุกเวอร์ชัน"));
            _imageModeCombo.SelectedIndex = 0;
            UiTheme.StyleInput(_imageModeCombo);
            _toolTip.SetToolTip(_imageModeCombo, Loc.Get("Tip.MeetingPack.ImageMode"));
            imgRow.Controls.Add(_imageModeCombo, 1, 0);

            bodyA.Controls.Add(imgRow);
            bodyA.Controls.Add(_injectLiveStatsCheck);
            bodyA.Controls.Add(_beforeAfterPhotosCheck);
            bodyA.Controls.Add(_priorityWatchersCheck);
            bodyA.Controls.Add(_includeDraftsCheck);
            bodyA.Controls.Add(scopeRow);

            // Card B: Workbook Sheets (6 Sheets)
            var cardB = CreateOptionsCard(Loc.Get("MeetingPack.CardB"), out var bodyB);
            cardB.Margin = new Padding(8, 0, 0, 8);
            var sheetActionBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 28,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 4)
            };
            var selectAllSheetsBtn = new Button { Text = Loc.Get("MeetingPack.SelectAllSheets"), Height = 24, Padding = new Padding(6, 0, 6, 0), AutoSize = true };
            UiTheme.StyleActionButton(selectAllSheetsBtn);
            selectAllSheetsBtn.Height = 24;
            selectAllSheetsBtn.Click += (s, e) => SetAllSheetsChecked(true);
            var clearSheetsBtn = new Button { Text = Loc.Get("MeetingPack.ClearAllSheets"), Height = 24, Padding = new Padding(6, 0, 6, 0), AutoSize = true };
            UiTheme.StyleActionButton(clearSheetsBtn);
            clearSheetsBtn.Height = 24;
            clearSheetsBtn.Click += (s, e) => SetAllSheetsChecked(false);
            _sheetCountBadgeLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Brand,
                Padding = new Padding(8, 4, 0, 0),
                UseMnemonic = false
            };
            sheetActionBar.Controls.AddRange(new Control[] { selectAllSheetsBtn, clearSheetsBtn, _sheetCountBadgeLabel });

            _sheetAgendaCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet1Agenda"), true, null);
            _sheetMinutesCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet2Minutes"), true, null);
            _sheetIssueLogCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet3IssueLog"), true, null);
            _sheetClashCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet4Clash"), true, null);
            _sheetRolesCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet5Roles"), true, null);
            _sheetKpiCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.Sheet6Kpi"), true, null);

            bodyB.Controls.Add(_sheetKpiCheck);
            bodyB.Controls.Add(_sheetRolesCheck);
            bodyB.Controls.Add(_sheetClashCheck);
            bodyB.Controls.Add(_sheetIssueLogCheck);
            bodyB.Controls.Add(_sheetMinutesCheck);
            bodyB.Controls.Add(_sheetAgendaCheck);
            bodyB.Controls.Add(sheetActionBar);

            // Card C: Print-Ready & Native KPI Chart
            var cardC = CreateOptionsCard(Loc.Get("MeetingPack.CardC"), out var bodyC);
            cardC.Margin = new Padding(0, 8, 8, 0);
            _autoFilterCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.AutoFilterCheck"), true, Loc.Get("Tip.MeetingPack.AutoFilter"));
            _printReadyCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.PrintReadyCheck"), true, Loc.Get("Tip.MeetingPack.PrintReady"));
            _nativeChartCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.NativeChartCheck"), true, Loc.Get("Tip.MeetingPack.NativeChart"));
            _wowDeltaCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.WowDeltaCheck"), true, Loc.Get("Tip.MeetingPack.WowDelta"));

            bodyC.Controls.Add(_wowDeltaCheck);
            bodyC.Controls.Add(_nativeChartCheck);
            bodyC.Controls.Add(_printReadyCheck);
            bodyC.Controls.Add(_autoFilterCheck);

            // Card D: One-Click Bundle Export
            var cardD = CreateOptionsCard(Loc.Get("MeetingPack.CardD"), out var bodyD);
            cardD.Margin = new Padding(8, 8, 0, 0);
            _copyDigestCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.CopyDigestCheck"), true, Loc.Get("Tip.MeetingPack.CopyDigest"));
            _splitByTeamCheck = CreateOptionCheckBox(Loc.Get("MeetingPack.SplitByTeamCheck"), false, Loc.Get("Tip.MeetingPack.SplitByTeam"));

            var digestActionPanel = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = UiTheme.Surface, Padding = new Padding(0, 4, 0, 0) };
            _previewDigestOptionsButton = new Button { Text = Loc.Get("MeetingPack.PreviewDigestButton"), Dock = DockStyle.Left };
            UiTheme.StyleFilterButton(_previewDigestOptionsButton, true);
            _previewDigestOptionsButton.Click += (s, e) => OpenDigestPreviewModal();
            _toolTip.SetToolTip(_previewDigestOptionsButton, Loc.Get("Tip.MeetingPack.PreviewDigest"));
            digestActionPanel.Controls.Add(_previewDigestOptionsButton);

            bodyD.Controls.Add(digestActionPanel);
            bodyD.Controls.Add(_splitByTeamCheck);
            bodyD.Controls.Add(_copyDigestCheck);

            cardsLayout.Controls.Add(cardA, 0, 0);
            cardsLayout.Controls.Add(cardB, 1, 0);
            cardsLayout.Controls.Add(cardC, 0, 1);
            cardsLayout.Controls.Add(cardD, 1, 1);

            scrollHost.Controls.Add(cardsLayout);
            tab.Controls.Add(scrollHost);
        }

        private Panel CreateOptionsCard(string headerTitle, out Panel bodyPanel)
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 10, 12, 10)
            };
            card.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, card.ClientSize.Width - 1, card.ClientSize.Height - 1);
                }
            };

            var hdr = new Label
            {
                Text = headerTitle,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Brand,
                Dock = DockStyle.Top,
                Height = 24,
                UseMnemonic = false
            };
            hdr.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, hdr.ClientSize);

            bodyPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 8, 0, 0)
            };

            card.Controls.Add(bodyPanel);
            card.Controls.Add(hdr);
            return card;
        }

        private CheckBox CreateOptionCheckBox(string text, bool defaultChecked, string tooltipText)
        {
            var chk = new CheckBox
            {
                Text = text,
                Checked = defaultChecked,
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink,
                Padding = new Padding(0, 3, 0, 3),
                UseMnemonic = false
            };
            chk.CheckedChanged += OnOptionControlChanged;
            if (!string.IsNullOrWhiteSpace(tooltipText))
            {
                _toolTip.SetToolTip(chk, tooltipText);
            }
            return chk;
        }

        private void SetAllSheetsChecked(bool checkedState)
        {
            _suppressUiEvents = true;
            try
            {
                if (_sheetAgendaCheck != null) _sheetAgendaCheck.Checked = checkedState;
                if (_sheetMinutesCheck != null) _sheetMinutesCheck.Checked = checkedState;
                if (_sheetIssueLogCheck != null) _sheetIssueLogCheck.Checked = checkedState;
                if (_sheetClashCheck != null) _sheetClashCheck.Checked = checkedState;
                if (_sheetRolesCheck != null) _sheetRolesCheck.Checked = checkedState;
                if (_sheetKpiCheck != null) _sheetKpiCheck.Checked = checkedState;
            }
            finally
            {
                _suppressUiEvents = false;
            }

            OnOptionControlChanged(this, EventArgs.Empty);
        }

        private void OnOptionControlChanged(object sender, EventArgs e)
        {
            if (_suppressUiEvents)
            {
                return;
            }

            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
        }

        private static TextBox AddLabeledBox(TableLayoutPanel grid, int row, int col, string labelText)
        {
            grid.Controls.Add(new Label
            {
                Text = labelText,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, col, row);

            var tb = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 12, 3), Font = UiTheme.SmallFont };
            UiTheme.StyleInput(tb);
            grid.Controls.Add(tb, col + 1, row);
            return tb;
        }

        private static TextBox AddLabeledBoxWithPicker(
            TableLayoutPanel grid,
            int row,
            int col,
            string labelText,
            out Button pickButton)
        {
            grid.Controls.Add(new Label
            {
                Text = labelText,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, col, row);

            var tb = new TextBox { Font = UiTheme.SmallFont };
            UiTheme.StyleInput(tb);
            pickButton = TeamDirectoryPickerHelper.CreatePickButton();
            var host = TeamDirectoryPickerHelper.WrapInputWithPickButton(tb, pickButton, UiTheme.Surface);
            host.Margin = new Padding(0, 1, 12, 1);
            grid.Controls.Add(host, col + 1, row);
            return tb;
        }

        private static DataGridView CreateStyledGrid(object dataSource)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 32,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                EnableHeadersVisualStyles = false,
                GridColor = UiTheme.Line,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowTemplate = { Height = 28 },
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

        private void BindProfileToControls()
        {
            _suppressUiEvents = true;
            try
            {
                _projectBox.Text = _profile.ProjectName;
                _meetingNumBox.Text = _profile.MeetingNumber;
                _topicBox.Text = _profile.MeetingTopic;
                _cycleBox.Text = _profile.ReviewCycle;
                _dateBox.Text = _profile.MeetingDate;
                _timeRangeBox.Text = _profile.MeetingTimeRange;
                _startTimeBox.Text = _profile.StartTime;
                _locationBox.Text = _profile.Location;

                _purposeBox.Text = FormatPurposeMultiline(_profile.PurposeText);
                _overviewBox.Text = NormalizeWinFormsLines(_profile.ExecutiveOverview);
                _nextDateBox.Text = _profile.NextMeetingDate;
                _nextTimeBox.Text = _profile.NextMeetingTime;
                _nextLocationBox.Text = _profile.NextMeetingLocation;
                _nextTopicBox.Text = _profile.NextMeetingTopic;
                _recorderNameBox.Text = _profile.RecorderName;
                _recorderRoleBox.Text = _profile.RecorderRole;

                if (_issueScopeCombo != null)
                {
                    var scopeIdx = (int)_profile.IssueScope;
                    _issueScopeCombo.SelectedIndex = (scopeIdx >= 0 && scopeIdx < _issueScopeCombo.Items.Count) ? scopeIdx : 0;
                }
                _injectLiveStatsCheck.Checked = _profile.InjectLiveStatsIntoAgenda;
                if (_includeDraftsCheck != null) _includeDraftsCheck.Checked = _profile.IncludeDrafts;
                if (_priorityWatchersCheck != null) _priorityWatchersCheck.Checked = _profile.IncludePriorityAndWatchers;
                if (_beforeAfterPhotosCheck != null) _beforeAfterPhotosCheck.Checked = _profile.IncludeBeforeAfterPhotos;
                _imageModeCombo.SelectedIndex = _profile.ImageExportMode == ExcelImageExportMode.FloatingInCell ? 1 : 0;

                if (_sheetAgendaCheck != null) _sheetAgendaCheck.Checked = _profile.IncludeSheetAgenda;
                if (_sheetMinutesCheck != null) _sheetMinutesCheck.Checked = _profile.IncludeSheetMinutes;
                if (_sheetIssueLogCheck != null) _sheetIssueLogCheck.Checked = _profile.IncludeSheetIssueLog;
                if (_sheetClashCheck != null) _sheetClashCheck.Checked = _profile.IncludeSheetClashDetection;
                if (_sheetRolesCheck != null) _sheetRolesCheck.Checked = _profile.IncludeSheetRolesDirectory;
                if (_sheetKpiCheck != null) _sheetKpiCheck.Checked = _profile.IncludeSheetWeeklyKpi;

                if (_autoFilterCheck != null) _autoFilterCheck.Checked = _profile.EnableAutoFilter;
                if (_printReadyCheck != null) _printReadyCheck.Checked = _profile.EnablePrintReadySetup;
                if (_nativeChartCheck != null) _nativeChartCheck.Checked = _profile.EmbedWeeklyKpiChart;
                if (_wowDeltaCheck != null) _wowDeltaCheck.Checked = _profile.IncludeWowDelta;

                if (_copyDigestCheck != null) _copyDigestCheck.Checked = _profile.CopyActionDigestAfterExport;
                if (_splitByTeamCheck != null) _splitByTeamCheck.Checked = _profile.ExportSplitByTeam;

                _buildingRows.Clear();
                foreach (var b in _profile.Buildings)
                {
                    _buildingRows.Add(new BuildingGridRow(b));
                }

                _agendaRows.Clear();
                foreach (var a in _profile.AgendaItems)
                {
                    _agendaRows.Add(a);
                }
                RenumberAgendaItems();

                _attendeeRows.Clear();
                foreach (var att in _profile.Attendees)
                {
                    _attendeeRows.Add(att);
                }
                RefreshAttendeeRoleComboOptions();
                RenumberAttendeeItems();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void SyncControlsToProfile()
        {
            _profile.ProjectName = _projectBox.Text.Trim();
            _profile.MeetingNumber = _meetingNumBox.Text.Trim();
            _profile.MeetingTopic = _topicBox.Text.Trim();
            _profile.ReviewCycle = _cycleBox.Text.Trim();
            _profile.MeetingDate = _dateBox.Text.Trim();
            _profile.MeetingTimeRange = _timeRangeBox.Text.Trim();
            _profile.StartTime = _startTimeBox.Text.Trim();
            _profile.Location = _locationBox.Text.Trim();

            _profile.PurposeText = _purposeBox.Text;
            _profile.ExecutiveOverview = _overviewBox.Text;
            _profile.NextMeetingDate = _nextDateBox.Text.Trim();
            _profile.NextMeetingTime = _nextTimeBox.Text.Trim();
            _profile.NextMeetingLocation = _nextLocationBox.Text.Trim();
            _profile.NextMeetingTopic = _nextTopicBox.Text.Trim();
            _profile.RecorderName = _recorderNameBox.Text.Trim();
            _profile.RecorderRole = _recorderRoleBox.Text.Trim();

            if (_issueScopeCombo != null && _issueScopeCombo.SelectedIndex >= 0)
            {
                _profile.IssueScope = (MeetingPackIssueScope)_issueScopeCombo.SelectedIndex;
            }
            _profile.InjectLiveStatsIntoAgenda = _injectLiveStatsCheck.Checked;
            if (_includeDraftsCheck != null) _profile.IncludeDrafts = _includeDraftsCheck.Checked;
            if (_priorityWatchersCheck != null) _profile.IncludePriorityAndWatchers = _priorityWatchersCheck.Checked;
            if (_beforeAfterPhotosCheck != null) _profile.IncludeBeforeAfterPhotos = _beforeAfterPhotosCheck.Checked;
            _profile.ImageExportMode = _imageModeCombo.SelectedIndex == 1
                ? ExcelImageExportMode.FloatingInCell
                : ExcelImageExportMode.PlaceInCell;

            if (_sheetAgendaCheck != null) _profile.IncludeSheetAgenda = _sheetAgendaCheck.Checked;
            if (_sheetMinutesCheck != null) _profile.IncludeSheetMinutes = _sheetMinutesCheck.Checked;
            if (_sheetIssueLogCheck != null) _profile.IncludeSheetIssueLog = _sheetIssueLogCheck.Checked;
            if (_sheetClashCheck != null) _profile.IncludeSheetClashDetection = _sheetClashCheck.Checked;
            if (_sheetRolesCheck != null) _profile.IncludeSheetRolesDirectory = _sheetRolesCheck.Checked;
            if (_sheetKpiCheck != null) _profile.IncludeSheetWeeklyKpi = _sheetKpiCheck.Checked;

            if (_autoFilterCheck != null) _profile.EnableAutoFilter = _autoFilterCheck.Checked;
            if (_printReadyCheck != null) _profile.EnablePrintReadySetup = _printReadyCheck.Checked;
            if (_nativeChartCheck != null) _profile.EmbedWeeklyKpiChart = _nativeChartCheck.Checked;
            if (_wowDeltaCheck != null) _profile.IncludeWowDelta = _wowDeltaCheck.Checked;

            if (_copyDigestCheck != null) _profile.CopyActionDigestAfterExport = _copyDigestCheck.Checked;
            if (_splitByTeamCheck != null) _profile.ExportSplitByTeam = _splitByTeamCheck.Checked;

            _profile.Buildings = _buildingRows.Select(r => r.Source).ToList();
            RenumberAgendaItems();
            _profile.AgendaItems = _agendaRows.Where(a => !string.IsNullOrWhiteSpace(a.Topic)).ToList();
            for (int i = 0; i < _profile.AgendaItems.Count; i++)
            {
                _profile.AgendaItems[i].Order = i + 1;
            }
            RenumberAttendeeItems();
            _profile.Attendees = _attendeeRows.Where(a => !string.IsNullOrWhiteSpace(a.FullName) || !string.IsNullOrWhiteSpace(a.Role) || !string.IsNullOrWhiteSpace(a.Email)).ToList();
            for (int i = 0; i < _profile.Attendees.Count; i++)
            {
                _profile.Attendees[i].Order = i + 1;
            }
        }

        internal void RenumberAgendaItems()
        {
            for (int i = 0; i < _agendaRows.Count; i++)
            {
                if (_agendaRows[i].Order != i + 1)
                {
                    _agendaRows[i].Order = i + 1;
                }
            }
            _agendaGrid?.Refresh();
        }

        internal void AddAgendaItemButton_Click()
        {
            if (_agendaGrid != null && _agendaGrid.IsCurrentCellInEditMode)
            {
                _agendaGrid.EndEdit();
            }

            int insertIndex = _agendaRows.Count;
            if (_agendaGrid != null && _agendaGrid.CurrentRow != null &&
                _agendaGrid.CurrentRow.Index >= 0 && _agendaGrid.CurrentRow.Index < _agendaRows.Count)
            {
                insertIndex = _agendaGrid.CurrentRow.Index + 1;
            }

            var item = new MeetingAgendaItem
            {
                Order = insertIndex + 1,
                Topic = Loc.Text("New Agenda Item", "วาระเพิ่มเติม"),
                Details = string.Empty,
                Presenter = "BIM Coordinator",
                DurationMinutes = 10
            };

            _agendaRows.Insert(insertIndex, item);
            RenumberAgendaItems();

            if (_agendaGrid != null && insertIndex < _agendaGrid.Rows.Count)
            {
                _agendaGrid.ClearSelection();
                _agendaGrid.Rows[insertIndex].Selected = true;
                _agendaGrid.CurrentCell = _agendaGrid.Rows[insertIndex].Cells[1];
                _agendaGrid.BeginEdit(true);
            }
        }

        internal bool MoveSelectedAgendaItem(int delta)
        {
            return MoveSelectedGridRow(_agendaGrid, _agendaRows, delta, RenumberAgendaItems);
        }

        internal void RenumberAttendeeItems()
        {
            for (int i = 0; i < _attendeeRows.Count; i++)
            {
                if (_attendeeRows[i].Order != i + 1)
                {
                    _attendeeRows[i].Order = i + 1;
                }
            }
            _attendeesGrid?.Refresh();
        }

        internal void AddAttendeeButton_Click()
        {
            if (_attendeesGrid != null && _attendeesGrid.IsCurrentCellInEditMode)
            {
                _attendeesGrid.EndEdit();
            }

            int insertIndex = _attendeeRows.Count;
            if (_attendeesGrid != null && _attendeesGrid.CurrentRow != null &&
                _attendeesGrid.CurrentRow.Index >= 0 && _attendeesGrid.CurrentRow.Index < _attendeeRows.Count)
            {
                insertIndex = _attendeesGrid.CurrentRow.Index + 1;
            }

            var item = new MeetingAttendee
            {
                Order = insertIndex + 1,
                FullName = Loc.Text("New Attendee", "ผู้เข้าร่วมเพิ่มเติม"),
                Role = string.Empty,
                Department = string.Empty,
                Status = "เข้าร่วม"
            };

            _attendeeRows.Insert(insertIndex, item);
            RenumberAttendeeItems();

            if (_attendeesGrid != null && insertIndex < _attendeesGrid.Rows.Count)
            {
                _attendeesGrid.ClearSelection();
                _attendeesGrid.Rows[insertIndex].Selected = true;
                _attendeesGrid.CurrentCell = _attendeesGrid.Rows[insertIndex].Cells[1];
                _attendeesGrid.BeginEdit(true);
            }
        }

        internal bool MoveSelectedAttendeeItem(int delta)
        {
            return MoveSelectedGridRow(_attendeesGrid, _attendeeRows, delta, RenumberAttendeeItems);
        }

        private static bool MoveSelectedGridRow<T>(
            DataGridView grid,
            BindingList<T> rows,
            int delta,
            Action renumber)
        {
            if (grid == null || rows.Count <= 1 || delta == 0)
            {
                return false;
            }
            if (grid.IsCurrentCellInEditMode)
            {
                grid.EndEdit();
            }

            int currentIndex = grid.CurrentRow?.Index ?? -1;
            if (currentIndex < 0 && grid.SelectedRows.Count > 0)
            {
                currentIndex = grid.SelectedRows[0].Index;
            }
            if (currentIndex < 0 || currentIndex >= rows.Count)
            {
                return false;
            }

            int targetIndex = currentIndex + delta;
            if (targetIndex < 0 || targetIndex >= rows.Count)
            {
                return false;
            }

            var item = rows[currentIndex];
            rows.RemoveAt(currentIndex);
            rows.Insert(targetIndex, item);
            renumber();

            if (targetIndex < grid.Rows.Count)
            {
                grid.ClearSelection();
                grid.Rows[targetIndex].Selected = true;
                grid.CurrentCell = grid.Rows[targetIndex].Cells[1];
            }
            return true;
        }

        internal bool TryRemoveSelectedAgendaItems(bool showWarningDialog = true)
        {
            if (_agendaGrid == null)
            {
                return false;
            }
            if (_agendaGrid.IsCurrentCellInEditMode)
            {
                _agendaGrid.EndEdit();
            }

            var indices = new SortedSet<int>();
            foreach (DataGridViewRow row in _agendaGrid.SelectedRows)
            {
                if (!row.IsNewRow && row.Index >= 0 && row.Index < _agendaRows.Count)
                {
                    indices.Add(row.Index);
                }
            }
            if (indices.Count == 0 && _agendaGrid.CurrentRow != null &&
                !_agendaGrid.CurrentRow.IsNewRow &&
                _agendaGrid.CurrentRow.Index >= 0 &&
                _agendaGrid.CurrentRow.Index < _agendaRows.Count)
            {
                indices.Add(_agendaGrid.CurrentRow.Index);
            }

            if (indices.Count == 0)
            {
                return false;
            }

            if (_agendaRows.Count - indices.Count < 1)
            {
                if (showWarningDialog)
                {
                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "At least 1 agenda item must remain in the meeting pack.",
                            "ต้องมีวาระการประชุมเหลืออยู่อย่างน้อย 1 รายการ ไม่สามารถลบจนว่างทั้งหมดได้"),
                        Loc.Text("Cannot Remove All Agenda Items", "ไม่สามารถลบวาระทั้งหมดได้"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                return false;
            }

            int firstRemoved = indices.Min;
            foreach (int idx in indices.Reverse())
            {
                _agendaRows.RemoveAt(idx);
            }

            RenumberAgendaItems();

            if (_agendaGrid.Rows.Count > 0)
            {
                int nextIndex = Math.Min(firstRemoved, _agendaGrid.Rows.Count - 1);
                _agendaGrid.ClearSelection();
                _agendaGrid.Rows[nextIndex].Selected = true;
                _agendaGrid.CurrentCell = _agendaGrid.Rows[nextIndex].Cells[1];
            }

            return true;
        }

        private void RefreshAggregatedDataset(bool autoPopulateOverviewIfEmpty)
        {
            SyncControlsToProfile();
            _currentDataset = MeetingPackDataBuilder.BuildDataset(_profile, _activeDatabase, _activeDocument, _activeGridFilteredIssueIds);

            foreach (var row in _buildingRows)
            {
                var ds = _currentDataset.Buildings.FirstOrDefault(b => object.ReferenceEquals(b.Source, row.Source));
                if (ds == null)
                {
                    ds = MeetingPackDataBuilder.LoadBuildingDataset(
                        row.Source,
                        _activeDatabase,
                        _activeDocument,
                        _profile.IncludeDrafts,
                        _profile.IssueScope,
                        _activeGridFilteredIssueIds);
                }

                row.IssueSummary = string.IsNullOrWhiteSpace(ds.DatabaseWarning)
                    ? Loc.TextFormat("{0} items", "{0} รายการ", ds.Issues.Count)
                    : Loc.Text("No DB", "ไม่พบ DB");
                row.ClashSummary = string.Format(CultureInfo.InvariantCulture, "{0} tests ({1:N0})", ds.ClashTests.Count, ds.ClashTotal);
                row.ClashOrigin = string.IsNullOrWhiteSpace(ds.DatabaseWarning) ? ds.ClashDataOrigin : ds.DatabaseWarning;
            }

            _buildingsGrid?.Refresh();

            if (autoPopulateOverviewIfEmpty && string.IsNullOrWhiteSpace(_overviewBox.Text))
            {
                _overviewBox.Text = NormalizeWinFormsLines(MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset));
            }

            UpdateDeltaPreviewLabel();

            var selectedSheets = _profile.GetSelectedSheetCount();
            if (_sheetCountBadgeLabel != null)
            {
                _sheetCountBadgeLabel.Text = Loc.TextFormat("{0} / 6 sheets selected", "เลือกแล้ว {0} / 6 ชีต", selectedSheets);
                _sheetCountBadgeLabel.ForeColor = selectedSheets > 0 ? UiTheme.Brand : UiTheme.Danger;
            }

            var extras = new List<string>();
            if (_profile.EnablePrintReadySetup) extras.Add("Print-Ready");
            if (_profile.CopyActionDigestAfterExport) extras.Add("+Digest");
            if (_profile.ExportSplitByTeam) extras.Add("+Split Team");
            var extraSuffix = extras.Count > 0 ? " · " + string.Join(" · ", extras) : string.Empty;

            _footerSummaryLabel.Text = Loc.TextFormat(
                "{0} bldg(s) · {1}/6 sheets · {2} issue(s) ({3} unclosed) · {4:N0} clash(es){5}",
                "{0} อาคาร · {1}/6 ชีต · {2} ประเด็น (ค้าง {3}) · Clash {4:N0} จุด{5}",
                _currentDataset.Buildings.Count,
                selectedSheets,
                _currentDataset.TotalIssues,
                _currentDataset.UnclosedCount,
                _currentDataset.TotalClashes,
                extraSuffix);
            _exportButton.Enabled = _currentDataset.Buildings.Count > 0 && selectedSheets > 0;
        }

        private void UpdateDeltaPreviewLabel()
        {
            if (_deltaPreviewLabel == null)
            {
                return;
            }

            var d = _currentDataset?.Delta;
            if (d != null && d.HasBaseline && _profile.IncludeWowDelta)
            {
                _deltaPreviewLabel.Text = Loc.TextFormat(
                    "{0} (vs {1}): Closed {2} · Unclosed {3} · Overdue {4} · Clashes {5}",
                    "{0} ({1}): ปิดงาน {2} · ค้าง {3} · เลยกำหนด {4} · Clash {5}",
                    Loc.Get("MeetingPack.DeltaPrefix"),
                    d.BaselineLabel,
                    MeetingPackDataBuilder.FormatSignedDelta(d.ClosedDelta),
                    MeetingPackDataBuilder.FormatSignedDelta(d.UnclosedDelta),
                    MeetingPackDataBuilder.FormatSignedDelta(d.OverdueDelta),
                    MeetingPackDataBuilder.FormatSignedDelta(d.RemainingClashDelta));
                _deltaPreviewLabel.ForeColor = UiTheme.Brand;
                _deltaPreviewLabel.BackColor = UiTheme.BrandSoft;
            }
            else
            {
                _deltaPreviewLabel.Text = Loc.Get("MeetingPack.DeltaNoBaseline");
                _deltaPreviewLabel.ForeColor = UiTheme.Ink2;
                _deltaPreviewLabel.BackColor = UiTheme.SurfaceAlt;
            }
        }

        private void AdvanceMeetingButton_Click(object sender, EventArgs e)
        {
            SyncControlsToProfile();
            _rolloverUndoState = MeetingPackRolloverHelper.CaptureUndoState(_profile);

            var ds = _currentDataset ?? MeetingPackDataBuilder.BuildDataset(_profile, _activeDatabase, _activeDocument, _activeGridFilteredIssueIds);
            MeetingPackRolloverHelper.AdvanceToNextMeeting(
                _profile,
                ds.TotalIssues,
                ds.ClosedCount,
                ds.UnclosedCount,
                ds.OverdueUnclosedCount,
                ds.TotalClashes,
                ds.TotalClashRemaining);

            _suppressUiEvents = true;
            try
            {
                _meetingNumBox.Text = _profile.MeetingNumber;
                _cycleBox.Text = _profile.ReviewCycle;
                _dateBox.Text = _profile.MeetingDate;
                _timeRangeBox.Text = _profile.MeetingTimeRange;
                _locationBox.Text = _profile.Location;
                _nextDateBox.Text = _profile.NextMeetingDate;
            }
            finally
            {
                _suppressUiEvents = false;
            }

            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            _overviewBox.Text = NormalizeWinFormsLines(MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset));
            _undoRolloverButton.Visible = true;
            _rolloverStatusLabel.Text = Loc.Format("MeetingPack.RolloverToast", _profile.MeetingNumber);
            _rolloverStatusLabel.ForeColor = UiTheme.Success;
        }

        private void UndoRolloverButton_Click(object sender, EventArgs e)
        {
            if (_rolloverUndoState == null)
            {
                return;
            }

            MeetingPackRolloverHelper.RestoreUndoState(_profile, _rolloverUndoState);
            _rolloverUndoState = null;

            _suppressUiEvents = true;
            try
            {
                _meetingNumBox.Text = _profile.MeetingNumber;
                _cycleBox.Text = _profile.ReviewCycle;
                _dateBox.Text = _profile.MeetingDate;
                _timeRangeBox.Text = _profile.MeetingTimeRange;
                _locationBox.Text = _profile.Location;
                _nextDateBox.Text = _profile.NextMeetingDate;
            }
            finally
            {
                _suppressUiEvents = false;
            }

            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            _overviewBox.Text = NormalizeWinFormsLines(MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset));
            _undoRolloverButton.Visible = false;
            _rolloverStatusLabel.Text = Loc.Get("MeetingPack.UndoToast");
            _rolloverStatusLabel.ForeColor = UiTheme.Brand;
        }

        private IList<RoleDirectoryEntry> ResolveEffectiveRolePresets()
        {
            var dirDoc = TeamDirectoryService.Load(_syncChannelFolderPath);
            if (_profile != null && _profile.HasCustomRolesDirectory && _profile.RolesDirectory != null && _profile.RolesDirectory.Count > 0)
            {
                return _profile.RolesDirectory;
            }

            if (dirDoc?.RolePresets != null && dirDoc.RolePresets.Count > 0)
            {
                return dirDoc.RolePresets;
            }

            return MeetingStandardDirectory.CreateDefaultRolesDirectory();
        }

        private void RefreshAttendeeRoleComboOptions()
        {
            if (_attendeeRoleColumn == null)
            {
                return;
            }

            var options = new List<string> { string.Empty };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { string.Empty };
            foreach (var r in ResolveEffectiveRolePresets())
            {
                if (r != null && !string.IsNullOrWhiteSpace(r.RoleName) && seen.Add(r.RoleName.Trim()))
                {
                    options.Add(r.RoleName.Trim());
                }
            }

            foreach (var a in _attendeeRows)
            {
                if (a != null && !string.IsNullOrWhiteSpace(a.Role) && seen.Add(a.Role.Trim()))
                {
                    options.Add(a.Role.Trim());
                }
            }

            _attendeeRoleColumn.Items.Clear();
            foreach (var opt in options)
            {
                _attendeeRoleColumn.Items.Add(opt);
            }
        }

        private void ApplyRolePresetDepartmentToAttendee(MeetingAttendee attendee)
        {
            if (attendee == null)
            {
                return;
            }

            var role = (attendee.Role ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(role))
            {
                return;
            }

            var match = ResolveEffectiveRolePresets().FirstOrDefault(r =>
                r != null && string.Equals((r.RoleName ?? string.Empty).Trim(), role, StringComparison.OrdinalIgnoreCase));
            if (match != null && !string.IsNullOrWhiteSpace(match.DepartmentName))
            {
                attendee.Department = match.DepartmentName;
            }
        }

        private void SyncDirectoryButton_Click(object sender, EventArgs e)
        {
            var dirDoc = TeamDirectoryService.Load(_syncChannelFolderPath);
            var members = dirDoc?.Members ?? new List<TeamMemberEntry>();
            int added = 0;
            int updated = 0;

            foreach (var member in members)
            {
                if (member == null || (string.IsNullOrWhiteSpace(member.DisplayName) && string.IsNullOrWhiteSpace(member.Email)))
                {
                    continue;
                }

                var existing = _attendeeRows.FirstOrDefault(a =>
                    (!string.IsNullOrWhiteSpace(a.Email) && !string.IsNullOrWhiteSpace(member.Email)
                        && string.Equals(a.Email.Trim(), member.Email.Trim(), StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(a.FullName) && !string.IsNullOrWhiteSpace(member.DisplayName)
                        && string.Equals(a.FullName.Trim(), member.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase)));
                if (existing != null)
                {
                    existing.FullName = member.DisplayName;
                    existing.Email = member.Email;
                    existing.Role = member.Role;
                    existing.Department = member.Department;
                    ApplyRolePresetDepartmentToAttendee(existing);
                    updated++;
                }
                else
                {
                    var entry = new MeetingAttendee
                    {
                        FullName = member.DisplayName,
                        Email = member.Email,
                        Role = member.Role,
                        Department = member.Department,
                        Status = "เข้าร่วม"
                    };
                    ApplyRolePresetDepartmentToAttendee(entry);
                    _attendeeRows.Add(entry);
                    added++;
                }
            }

            RefreshAttendeeRoleComboOptions();
            RenumberAttendeeItems();
            if (_attendeeSyncStatusLabel != null)
            {
                _attendeeSyncStatusLabel.Text = Loc.Format("MeetingPack.SyncDirectoryToast", added, updated);
                _attendeeSyncStatusLabel.ForeColor = UiTheme.Success;
            }
        }

        private void OpenDigestPreviewModal()
        {
            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            var members = TeamDirectoryService.Load(_syncChannelFolderPath)?.Members;
            var digestText = MeetingPackDataBuilder.BuildActionDigestText(_currentDataset, members);

            using (var modal = new Form
            {
                Text = Loc.Get("MeetingPack.PreviewDigestTitle"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(640, 480),
                MinimumSize = new Size(520, 380)
            })
            {
                UiTheme.ApplyForm(modal);

                var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiTheme.Surface, Padding = new Padding(12, 10, 12, 10) };
                footer.Paint += (s, args) =>
                {
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                    }
                };

                var copyBtn = new Button { Text = Loc.Get("Digest.CopyButton") };
                UiTheme.StylePrimaryButton(copyBtn);
                var closeBtn = new Button { Text = Loc.Get("Common.Close"), DialogResult = DialogResult.OK };
                UiTheme.StyleActionButton(closeBtn);
                UiTheme.AlignButtonRow(copyBtn, closeBtn);

                copyBtn.Click += (s, args) =>
                {
                    try { Clipboard.SetText(digestText); } catch { }
                    MessageBox.Show(modal, Loc.Get("Digest.CopiedToast"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                };

                var btnFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = UiTheme.Surface };
                closeBtn.Margin = new Padding(6, 1, 0, 0);
                copyBtn.Margin = new Padding(0, 1, 0, 0);
                btnFlow.Controls.Add(closeBtn);
                btnFlow.Controls.Add(copyBtn);
                footer.Controls.Add(btnFlow);

                var previewBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    Dock = DockStyle.Fill,
                    Font = UiTheme.BodyFont,
                    BackColor = UiTheme.SurfaceAlt,
                    ForeColor = UiTheme.Ink,
                    Text = NormalizeWinFormsLines(digestText)
                };
                var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiTheme.Canvas };
                host.Controls.Add(previewBox);

                modal.Controls.Add(host);
                modal.Controls.Add(footer);
                modal.CancelButton = closeBtn;
                modal.ShowDialog(this);
            }
        }

        internal enum XmlImportTargetDecision
        {
            Cancel,
            AttachToSelected,
            AddAsNewBuilding
        }

        internal static bool ShouldPromptBeforeOverwritingRow(
            MeetingBuildingSource selected,
            string xmlFilePath,
            out string guessedXmlCode)
        {
            guessedXmlCode = MeetingPackDataBuilder.GuessBuildingCode(xmlFilePath);
            if (selected == null)
            {
                return false;
            }

            if (selected.IsActiveDocument)
            {
                return true;
            }

            var currentCode = (selected.BuildingCode ?? string.Empty).Trim();
            return currentCode.Length > 0
                && !string.IsNullOrWhiteSpace(guessedXmlCode)
                && !string.Equals(currentCode, guessedXmlCode.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private void AddBuildingButton_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = Loc.Text(
                    "Select Building Model (.nwf/.nwd), Database (.db), or Clash XML (.xml)",
                    "เลือกไฟล์โมเดลอาคาร (.nwf/.nwd), ฐานข้อมูล (.db) หรือ Clash XML (.xml)"),
                Filter = Loc.Text(
                    "Models, Databases & Clash XML (*.nwf;*.nwd;*.db;*.xml)|*.nwf;*.nwd;*.db;*.xml|Navisworks Models (*.nwf;*.nwd)|*.nwf;*.nwd|Clash XML Report (*.xml)|*.xml|SQLite Database (*.db)|*.db|All Files (*.*)|*.*",
                    "ไฟล์โมเดล, ฐานข้อมูล และ Clash XML (*.nwf;*.nwd;*.db;*.xml)|*.nwf;*.nwd;*.db;*.xml|ไฟล์โมเดล Navisworks (*.nwf;*.nwd)|*.nwf;*.nwd|รายงาน Clash XML (*.xml)|*.xml|ฐานข้อมูล SQLite (*.db)|*.db|ทุกไฟล์ (*.*)|*.*"),
                Multiselect = true
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                foreach (var filePath in dlg.FileNames)
                {
                    if (string.Equals(Path.GetExtension(filePath), ".xml", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            Infrastructure.Clash.NavisworksClashXmlReader.ParseFile(filePath);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(
                                this,
                                Loc.TextFormat(
                                    "The selected file is not a valid Navisworks Clash XML report:{0}{1}",
                                    "ไฟล์ที่เลือกไม่ใช่รายงาน Navisworks Clash XML ที่ถูกต้อง:{0}{1}",
                                    Environment.NewLine,
                                    ex.Message),
                                Loc.Get("Common.AppTitle"),
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                            continue;
                        }
                    }

                    AddBuildingFromFile(filePath);
                }

                RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            }
        }

        private void AddBuildingFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            var ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
            {
                AddBuildingFromXmlPath(filePath, MeetingPackDataBuilder.GuessBuildingCode(filePath));
                return;
            }

            if (_buildingRows.Any(r => string.Equals(r.Source.ModelFilePath, filePath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.Source.DatabasePath, filePath, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            var isDb = string.Equals(ext, ".db", StringComparison.OrdinalIgnoreCase);
            var src = new MeetingBuildingSource
            {
                Included = true,
                IsActiveDocument = false,
                BuildingCode = MeetingPackDataBuilder.GuessBuildingCode(filePath),
                ModelFilePath = isDb ? string.Empty : filePath,
                DatabasePath = isDb ? filePath : MeetingPackDataBuilder.ResolveDatabasePathForModel(filePath)
            };
            _buildingRows.Add(new BuildingGridRow(src));
        }

        private void AddBuildingFromXmlPath(string xmlFilePath, string buildingCode)
        {
            if (string.IsNullOrWhiteSpace(xmlFilePath))
            {
                return;
            }

            if (_buildingRows.Any(r => string.Equals(r.Source.ClashXmlPath, xmlFilePath, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            // If an inactive building row with the same BuildingCode exists and has no XML yet, attach cleanly instead of duplicating.
            var code = string.IsNullOrWhiteSpace(buildingCode)
                ? MeetingPackDataBuilder.GuessBuildingCode(xmlFilePath)
                : buildingCode.Trim();
            var matchingRow = _buildingRows.FirstOrDefault(r =>
                !r.Source.IsActiveDocument
                && string.Equals((r.Source.BuildingCode ?? string.Empty).Trim(), code, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(r.Source.ClashXmlPath));
            if (matchingRow != null)
            {
                matchingRow.Source.ClashXmlPath = xmlFilePath;
                return;
            }

            var src = new MeetingBuildingSource
            {
                Included = true,
                IsActiveDocument = false,
                BuildingCode = code,
                ModelFilePath = string.Empty,
                DatabasePath = string.Empty,
                ClashXmlPath = xmlFilePath
            };
            _buildingRows.Add(new BuildingGridRow(src));
        }

        private void ImportXmlForSelectedButton_Click(object sender, EventArgs e)
        {
            if (_buildingsGrid.CurrentRow == null || !(_buildingsGrid.CurrentRow.DataBoundItem is BuildingGridRow selectedRow))
            {
                MessageBox.Show(this, Loc.Text("Please select a building row first.", "กรุณาเลือกแถวของอาคารก่อน"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new OpenFileDialog
            {
                Title = Loc.Text("Select Navisworks Clash XML Report", "เลือกไฟล์รายงาน Clash Detective XML (.xml)"),
                Filter = "Clash XML Report (*.xml)|*.xml"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    Infrastructure.Clash.NavisworksClashXmlReader.ParseFile(dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "The selected file is not a valid Navisworks Clash XML report:{0}{1}",
                            "ไฟล์ที่เลือกไม่ใช่รายงาน Navisworks Clash XML ที่ถูกต้อง:{0}{1}",
                            Environment.NewLine,
                            ex.Message),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                string guessedXmlCode;
                if (ShouldPromptBeforeOverwritingRow(selectedRow.Source, dlg.FileName, out guessedXmlCode))
                {
                    var decision = PromptXmlTargetChoice(selectedRow.Source, dlg.FileName, guessedXmlCode);
                    if (decision == XmlImportTargetDecision.Cancel)
                    {
                        return;
                    }

                    if (decision == XmlImportTargetDecision.AddAsNewBuilding)
                    {
                        AddBuildingFromXmlPath(dlg.FileName, guessedXmlCode);
                        RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
                        return;
                    }
                }

                selectedRow.Source.ClashXmlPath = dlg.FileName;
                RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            }
        }

        private void RefreshActiveClashButton_Click(object sender, EventArgs e)
        {
            foreach (var row in _buildingRows)
            {
                if (row.Source.IsActiveDocument && !string.IsNullOrWhiteSpace(row.Source.ClashXmlPath))
                {
                    row.Source.ClashXmlPath = string.Empty;
                }
            }

            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
        }

        private XmlImportTargetDecision PromptXmlTargetChoice(
            MeetingBuildingSource selected,
            string xmlFilePath,
            string guessedXmlCode)
        {
            var newCodeDisplay = string.IsNullOrWhiteSpace(guessedXmlCode)
                ? Path.GetFileNameWithoutExtension(xmlFilePath)
                : guessedXmlCode;
            var currentDisplay = string.IsNullOrWhiteSpace(selected.BuildingCode)
                ? Loc.Text("Selected Building", "อาคารที่เลือกอยู่")
                : selected.BuildingCode;
            if (selected.IsActiveDocument)
            {
                currentDisplay += Loc.Text(" (Active Model)", " (โมเดลที่เปิดอยู่)");
            }

            using (var prompt = new Form
            {
                Text = Loc.Text("Clash XML Target Building", "เลือกตำแหน่งสำหรับนำเข้าไฟล์ Clash XML"),
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(540, 195),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false
            })
            {
                UiTheme.ApplyForm(prompt);
                var decision = XmlImportTargetDecision.Cancel;

                var msgLabel = new Label
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(16, 16, 16, 10),
                    Font = UiTheme.BodyFont,
                    ForeColor = UiTheme.Ink,
                    Text = Loc.TextFormat(
                        "You currently have \"{0}\" selected, and chose XML file \"{1}\" (Building: {2}).{3}{3}Do you want to add it as a new building or overwrite the selected row's Clash source?",
                        "คุณกำลังเลือกแถว \"{0}\" อยู่ แต่เลือกไฟล์ XML \"{1}\" (ชื่ออาคารที่ตรวจพบ: {2}){3}{3}ต้องการเพิ่มไฟล์นี้เป็นอาคารใหม่ หรือแนบทับแถวเดิมครับ?",
                        currentDisplay,
                        Path.GetFileName(xmlFilePath),
                        newCodeDisplay,
                        Environment.NewLine)
                };

                var addNewBtn = new Button
                {
                    Text = Loc.TextFormat("+ Add New \"{0}\" (Recommended)", "+ เพิ่มเป็นอาคารใหม่ \"{0}\" (แนะนำ)", newCodeDisplay),
                    Margin = new Padding(0, 0, 6, 0)
                };
                var overwriteBtn = new Button
                {
                    Text = Loc.TextFormat("Overwrite \"{0}\"", "แนบทับ \"{0}\"", selected.BuildingCode ?? string.Empty),
                    Margin = new Padding(0, 0, 6, 0)
                };
                var cancelBtn = new Button
                {
                    Text = Loc.Get("Common.Cancel"),
                    DialogResult = DialogResult.Cancel,
                    Margin = Padding.Empty
                };

                UiTheme.StylePrimaryButton(addNewBtn);
                UiTheme.StyleActionButton(overwriteBtn);
                UiTheme.StyleActionButton(cancelBtn);
                UiTheme.AlignButtonRow(addNewBtn, overwriteBtn, cancelBtn);

                addNewBtn.Click += (s, e) => { decision = XmlImportTargetDecision.AddAsNewBuilding; prompt.Close(); };
                overwriteBtn.Click += (s, e) => { decision = XmlImportTargetDecision.AttachToSelected; prompt.Close(); };
                cancelBtn.Click += (s, e) => { decision = XmlImportTargetDecision.Cancel; prompt.Close(); };

                var bot = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiTheme.Surface, Padding = new Padding(12, 10, 12, 10) };
                bot.Paint += (s, e) =>
                {
                    using (var p = new Pen(UiTheme.Line))
                    {
                        e.Graphics.DrawLine(p, 0, 0, bot.ClientSize.Width, 0);
                    }
                };
                var btnFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = UiTheme.Surface };
                btnFlow.Controls.AddRange(new Control[] { addNewBtn, overwriteBtn, cancelBtn });
                bot.Controls.Add(btnFlow);

                prompt.Controls.Add(msgLabel);
                prompt.Controls.Add(bot);
                prompt.AcceptButton = addNewBtn;
                prompt.CancelButton = cancelBtn;
                prompt.ShowDialog(this);
                return decision;
            }
        }

        private void RemoveSelectedBuildingButton_Click(object sender, EventArgs e)
        {
            if (_buildingsGrid.CurrentRow == null || !(_buildingsGrid.CurrentRow.DataBoundItem is BuildingGridRow selectedRow))
            {
                return;
            }

            if (selectedRow.Source.IsActiveDocument)
            {
                selectedRow.Included = false;
                _buildingsGrid.Refresh();
            }
            else
            {
                _buildingRows.Remove(selectedRow);
            }

            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
        }

        private static string NormalizeWinFormsLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
        }

        private static string FormatPurposeMultiline(string text)
        {
            var normalized = NormalizeWinFormsLines(text).Trim();
            if (normalized.Length == 0 || normalized.IndexOf('\n') >= 0)
            {
                return normalized;
            }

            // Recover line breaks when numbered items ("1. ...2. ...3. ...") were collapsed onto one line.
            return Regex.Replace(normalized, @"(?<=\S)\s*(?=(?:[2-9]|1\d)\.\s)", Environment.NewLine);
        }

        private void RemoveSelectedAttendeeRows()
        {
            if (_attendeesGrid == null)
            {
                return;
            }

            _attendeesGrid.EndEdit();
            var toRemove = new HashSet<MeetingAttendee>();
            foreach (DataGridViewRow gridRow in _attendeesGrid.SelectedRows)
            {
                if (!gridRow.IsNewRow && gridRow.DataBoundItem is MeetingAttendee att)
                {
                    toRemove.Add(att);
                }
            }

            if (toRemove.Count == 0 && _attendeesGrid.CurrentRow != null && !_attendeesGrid.CurrentRow.IsNewRow
                && _attendeesGrid.CurrentRow.DataBoundItem is MeetingAttendee currentAtt)
            {
                toRemove.Add(currentAtt);
            }

            foreach (var item in toRemove)
            {
                _attendeeRows.Remove(item);
            }

            RenumberAttendeeItems();

            if (_attendeesGrid.Rows.Count > 0)
            {
                int nextIndex = Math.Min(Math.Max(0, _attendeesGrid.CurrentRow?.Index ?? 0), _attendeesGrid.Rows.Count - 1);
                _attendeesGrid.ClearSelection();
                _attendeesGrid.Rows[nextIndex].Selected = true;
                _attendeesGrid.CurrentCell = _attendeesGrid.Rows[nextIndex].Cells[1];
            }
        }

        private sealed class RolePickerRow
        {
            public RoleDirectoryEntry Entry { get; set; }
            public bool Selected { get; set; }
            public string GroupLabel => Entry != null && Entry.IsCore
                ? Loc.Text("Core", "หลัก")
                : Loc.Text("Specialist", "ผู้เชี่ยวชาญ");
            public string RoleName => Entry == null ? string.Empty : Entry.RoleName;
            public string DepartmentName => Entry == null ? string.Empty : Entry.DepartmentName;
        }

        private void OpenTeamDirectoryButton_Click(object sender, EventArgs e)
        {
            using (var form = new TeamDirectoryManagerForm(allowPick: true, initialTabIndex: 0))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                if (form.PickedMembers != null && form.PickedMembers.Count > 0)
                {
                    foreach (var member in form.PickedMembers)
                    {
                        var existing = _attendeeRows.FirstOrDefault(a =>
                            (!string.IsNullOrWhiteSpace(a.Email) && !string.IsNullOrWhiteSpace(member.Email)
                                && string.Equals(a.Email.Trim(), member.Email.Trim(), StringComparison.OrdinalIgnoreCase))
                            || (!string.IsNullOrWhiteSpace(a.FullName)
                                && string.Equals(a.FullName.Trim(), member.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase)));
                        if (existing != null)
                        {
                            existing.FullName = member.DisplayName;
                            existing.Email = member.Email;
                            existing.Role = member.Role;
                            existing.Department = member.Department;
                        }
                        else
                        {
                            _attendeeRows.Add(new MeetingAttendee
                            {
                                FullName = member.DisplayName,
                                Email = member.Email,
                                Role = member.Role,
                                Department = member.Department,
                                Status = "เข้าร่วม"
                            });
                        }
                    }

                    RenumberAttendeeItems();
                }

                var updatedDoc = TeamDirectoryService.Load();
                if (updatedDoc.RolePresets != null && updatedDoc.RolePresets.Count > 0)
                {
                    _profile.HasCustomRolesDirectory = true;
                    _profile.RolesDirectory = updatedDoc.RolePresets.Select(r => r.Clone()).ToList();
                    MeetingPackDataBuilder.SaveProfile(_modelKey, _profile);
                }
            }
        }

        private void PickRoleButton_Click(object sender, EventArgs e)
        {
            Func<DialogResult, bool> applyPickerResult;
            using (var picker = CreateRolesPickerDialog(out applyPickerResult))
            {
                var result = picker.ShowDialog(this);
                applyPickerResult(result);
            }
        }

        internal Form CreateRolesPickerDialog(out Func<DialogResult, bool> applyPickerResult)
        {
            var effectiveRoles = _profile.HasCustomRolesDirectory
                ? MeetingStandardDirectory.ResolveEffectiveRoles(_profile)
                : TeamDirectoryService.Load().RolePresets;
            var workingEntries = effectiveRoles
                .Select(r => r.Clone())
                .ToList();
            var allRows = workingEntries.Select(entry => new RolePickerRow { Entry = entry, Selected = false }).ToList();
            var visibleRows = new BindingList<RolePickerRow>();
            bool directoryModified = false;

            var picker = new Form
            {
                Text = Loc.Text("Pick & Manage BIM Roles Directory", "เลือกและจัดการทำเนียบตำแหน่ง BIM (Multi-Select)"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(820, 540),
                MinimumSize = new Size(500, 440),
                MinimizeBox = false,
                MaximizeBox = true
            };
            UiTheme.ApplyForm(picker);

                var topBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = UiTheme.Surface, Padding = new Padding(12, 9, 12, 9) };
                topBar.Paint += (s, args) => UiTheme.DrawBottomBorder(args.Graphics, topBar.ClientSize);

                var topLayout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 2,
                    RowCount = 1,
                    BackColor = UiTheme.Surface,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };
                topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                topLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

                var searchBox = new TextBox
                {
                    Dock = DockStyle.Fill,
                    MaximumSize = new Size(260, 28),
                    MinimumSize = new Size(120, 24),
                    Font = UiTheme.SmallFont,
                    Margin = new Padding(0, 2, 10, 0)
                };
                UiTheme.StyleInput(searchBox);

                var isTeamAdmin = TeamDirectoryService.IsCurrentUserAdmin();
                var selectAllBtn = new Button { Text = Loc.Text("Check All", "ติ๊กทั้งหมด"), AutoSize = true };
                var clearBtn = new Button { Text = Loc.Text("Uncheck All", "ล้างที่ติ๊ก"), AutoSize = true };
                var showAddBtn = new Button { Text = Loc.Text("+ Add Role", "+ เพิ่มตำแหน่ง"), AutoSize = true, Enabled = isTeamAdmin };
                var deleteRoleBtn = new Button { Text = Loc.Text("Delete Checked", "ลบตำแหน่งที่ติ๊ก"), AutoSize = true, Enabled = isTeamAdmin };
                var resetDirBtn = new Button { Text = Loc.Text("Reset", "คืนค่าเริ่มต้น"), AutoSize = true, Enabled = isTeamAdmin };
                var moreBtn = new Button { Text = "⋯ ▾", AutoSize = true, Visible = false };

                UiTheme.StyleActionButton(selectAllBtn);
                UiTheme.StyleActionButton(clearBtn);
                UiTheme.StyleFilterButton(showAddBtn, true);
                UiTheme.StyleDangerButton(deleteRoleBtn);
                UiTheme.StyleActionButton(resetDirBtn);
                UiTheme.StyleActionButton(moreBtn);
                UiTheme.AlignButtonRow(selectAllBtn, clearBtn, showAddBtn, deleteRoleBtn, resetDirBtn, moreBtn);

                var toolFlow = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    BackColor = UiTheme.Surface,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };
                var displayButtons = new[] { selectAllBtn, clearBtn, showAddBtn, deleteRoleBtn, resetDirBtn };
                foreach (var btn in displayButtons)
                {
                    btn.Margin = new Padding(4, 0, 0, 0);
                    toolFlow.Controls.Add(btn);
                }
                moreBtn.Margin = new Padding(4, 0, 0, 0);
                toolFlow.Controls.Add(moreBtn);

                topLayout.Controls.Add(searchBox, 0, 0);
                topLayout.Controls.Add(toolFlow, 1, 0);
                topBar.Controls.Add(topLayout);

                var hiddenOverflowButtons = new List<Button>();
                var overflowMenu = new ContextMenuStrip { Font = UiTheme.SmallFont };

                void UpdatePickerToolbarOverflow()
                {
                    int clientW = Math.Max(460, picker.ClientSize.Width);
                    int budget = Math.Max(90, clientW - 24 - 165); // keep >=155px for search + 10px gap
                    int totalAll = displayButtons.Sum(b => b.PreferredSize.Width + 6);

                    toolFlow.SuspendLayout();
                    try
                    {
                        hiddenOverflowButtons.Clear();
                        if (totalAll <= budget)
                        {
                            foreach (var b in displayButtons) b.Visible = true;
                            moreBtn.Visible = false;
                            return;
                        }

                        // Priority order kept visible outside first: + Add Role, Delete Checked, Check All, Uncheck All, Reset
                        var priorityOrder = new[] { showAddBtn, deleteRoleBtn, selectAllBtn, clearBtn, resetDirBtn };
                        var keepVisible = new HashSet<Button>();
                        int used = moreBtn.PreferredSize.Width + 8;

                        foreach (var b in priorityOrder)
                        {
                            int w = b.PreferredSize.Width + 6;
                            if (used + w <= budget)
                            {
                                keepVisible.Add(b);
                                used += w;
                            }
                            else
                            {
                                hiddenOverflowButtons.Add(b);
                            }
                        }

                        foreach (var b in displayButtons)
                        {
                            b.Visible = keepVisible.Contains(b);
                        }
                        moreBtn.Visible = hiddenOverflowButtons.Count > 0;
                    }
                    finally
                    {
                        toolFlow.ResumeLayout(true);
                    }
                }

                moreBtn.Click += (s, args) =>
                {
                    if (hiddenOverflowButtons.Count == 0) return;
                    overflowMenu.Items.Clear();
                    foreach (var hb in hiddenOverflowButtons)
                    {
                        var captured = hb;
                        var item = new ToolStripMenuItem(hb.Text) { Enabled = hb.Enabled };
                        item.Click += (ms, margs) => captured.PerformClick();
                        overflowMenu.Items.Add(item);
                    }
                    overflowMenu.Show(moreBtn, new Point(0, moreBtn.Height));
                };

                // Inline Quick-Add Bar (hidden by default, wraps cleanly if narrow)
                var addBar = new Panel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    BackColor = UiTheme.BrandSoft,
                    Padding = new Padding(12, 8, 12, 8),
                    Visible = false
                };
                addBar.Paint += (s, args) => UiTheme.DrawBottomBorder(args.Graphics, addBar.ClientSize);
                var addFlow = new FlowLayoutPanel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = true,
                    BackColor = UiTheme.BrandSoft
                };
                var roleNameBox = new TextBox { Width = 190, Font = UiTheme.SmallFont, Margin = new Padding(0, 2, 6, 2) };
                var deptNameBox = new TextBox { Width = 190, Font = UiTheme.SmallFont, Margin = new Padding(0, 2, 6, 2) };
                UiTheme.StyleInput(roleNameBox);
                UiTheme.StyleInput(deptNameBox);
                var groupCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Margin = new Padding(0, 2, 6, 2) };
                groupCombo.Items.Add(Loc.Text("1. Core Role", "1. ตำแหน่งหลัก"));
                groupCombo.Items.Add(Loc.Text("2. Specialist", "2. ผู้เชี่ยวชาญ"));
                groupCombo.SelectedIndex = 0;
                UiTheme.StyleInput(groupCombo);
                var saveNewBtn = new Button { Text = Loc.Text("Save Role", "บันทึก"), Margin = new Padding(0, 0, 4, 2) };
                var cancelNewBtn = new Button { Text = Loc.Text("Cancel", "ยกเลิก"), Margin = new Padding(0, 0, 0, 2) };
                UiTheme.StylePrimaryButton(saveNewBtn);
                UiTheme.StyleActionButton(cancelNewBtn);
                UiTheme.AlignButtonRow(saveNewBtn, cancelNewBtn);
                addFlow.Controls.AddRange(new Control[]
                {
                    new Label { Text = Loc.Text("Role:", "ตำแหน่ง:"), AutoSize = true, Margin = new Padding(0, 6, 4, 2), Font = UiTheme.SmallBoldFont },
                    roleNameBox,
                    new Label { Text = Loc.Text("Dept:", "ฝ่าย:"), AutoSize = true, Margin = new Padding(0, 6, 4, 2), Font = UiTheme.SmallBoldFont },
                    deptNameBox,
                    groupCombo,
                    saveNewBtn,
                    cancelNewBtn
                });
                addBar.Controls.Add(addFlow);

                var grid = CreateStyledGrid(visibleRows);
                grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = nameof(RolePickerRow.Selected), HeaderText = Loc.Text("Pick", "เลือก"), Width = 48, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
                grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(RolePickerRow.GroupLabel), HeaderText = Loc.Text("Group", "หมวด"), Width = 90, ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
                grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(RolePickerRow.RoleName), HeaderText = Loc.Text("Role", "ตำแหน่ง"), FillWeight = 48, ReadOnly = true });
                grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(RolePickerRow.DepartmentName), HeaderText = Loc.Text("Department", "หน่วยงาน / ฝ่าย"), FillWeight = 52, ReadOnly = true });
                grid.CurrentCellDirtyStateChanged += (s, args) =>
                {
                    if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)
                    {
                        grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                    }
                };

                var statusInfo = new Label
                {
                    Dock = DockStyle.Left,
                    AutoSize = true,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.Ink2,
                    TextAlign = ContentAlignment.MiddleLeft
                };
                var okBtn = new Button { Text = Loc.Text("Add Checked to Attendees", "+ เพิ่มที่ติ๊กลงตาราง Attendees"), DialogResult = DialogResult.OK, Margin = new Padding(0, 0, 6, 0) };
                var closeBtn = new Button { Text = Loc.Text("Close", "ปิด"), DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
                UiTheme.StylePrimaryButton(okBtn);
                UiTheme.StyleActionButton(closeBtn);
                UiTheme.AlignButtonRow(okBtn, closeBtn);
                var rightBot = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = UiTheme.Surface };
                rightBot.Controls.AddRange(new Control[] { okBtn, closeBtn });

                var bot = new Panel { Dock = DockStyle.Bottom, Height = 50, BackColor = UiTheme.Surface, Padding = new Padding(12, 9, 12, 9) };
                bot.Paint += (s, args) =>
                {
                    using (var p = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawLine(p, 0, 0, bot.ClientSize.Width, 0);
                    }
                };
                bot.Controls.Add(statusInfo);
                bot.Controls.Add(rightBot);

                void RefreshVisibleRows()
                {
                    var query = (searchBox.Text ?? string.Empty).Trim();
                    visibleRows.Clear();
                    foreach (var r in allRows)
                    {
                        if (query.Length == 0
                            || r.RoleName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                            || r.DepartmentName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            visibleRows.Add(r);
                        }
                    }

                    int checkedCount = allRows.Count(x => x.Selected);
                    statusInfo.Text = Loc.TextFormat(
                        "{0} role(s) in directory · {1} checked",
                        "มีทั้งหมด {0} ตำแหน่งในทำเนียบ · ติ๊กเลือกแล้ว {1}",
                        allRows.Count,
                        checkedCount);
                    okBtn.Enabled = checkedCount > 0;
                    deleteRoleBtn.Enabled = isTeamAdmin && (checkedCount > 0 || grid.CurrentRow != null);
                }

                grid.CellValueChanged += (s, args) => { if (args.RowIndex >= 0) RefreshVisibleRows(); };
                grid.SelectionChanged += (s, args) => deleteRoleBtn.Enabled = isTeamAdmin && (allRows.Any(x => x.Selected) || grid.CurrentRow != null);
                searchBox.TextChanged += (s, args) => RefreshVisibleRows();
                selectAllBtn.Click += (s, args) => { foreach (var r in visibleRows) r.Selected = true; grid.Refresh(); RefreshVisibleRows(); };
                clearBtn.Click += (s, args) => { foreach (var r in allRows) r.Selected = false; grid.Refresh(); RefreshVisibleRows(); };
                showAddBtn.Click += (s, args) => { addBar.Visible = !addBar.Visible; if (addBar.Visible) roleNameBox.Focus(); };
                cancelNewBtn.Click += (s, args) => addBar.Visible = false;
                saveNewBtn.Click += (s, args) =>
                {
                    var rName = (roleNameBox.Text ?? string.Empty).Trim();
                    if (rName.Length == 0) return;
                    var dName = (deptNameBox.Text ?? string.Empty).Trim();
                    bool isCore = groupCombo.SelectedIndex == 0;
                    var groupTitle = isCore
                        ? "1. ตำแหน่งหลักในการประสานงาน"
                        : "2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ";
                    var newEntry = new RoleDirectoryEntry(groupTitle, rName, dName, isCore);
                    allRows.Add(new RolePickerRow { Entry = newEntry, Selected = true });
                    directoryModified = true;
                    roleNameBox.Clear();
                    deptNameBox.Clear();
                    addBar.Visible = false;
                    RefreshVisibleRows();
                };
                deleteRoleBtn.Click += (s, args) =>
                {
                    var checkedItems = allRows.Where(r => r.Selected).ToList();
                    if (checkedItems.Count == 0 && grid.CurrentRow != null && grid.CurrentRow.DataBoundItem is RolePickerRow curRow)
                    {
                        checkedItems.Add(curRow);
                    }
                    if (checkedItems.Count == 0) return;
                    foreach (var item in checkedItems)
                    {
                        allRows.Remove(item);
                    }
                    directoryModified = true;
                    RefreshVisibleRows();
                };
                resetDirBtn.Click += (s, args) =>
                {
                    allRows.Clear();
                    foreach (var def in MeetingStandardDirectory.CreateDefaultRolesDirectory())
                    {
                        allRows.Add(new RolePickerRow { Entry = def, Selected = false });
                    }
                    directoryModified = true;
                    RefreshVisibleRows();
                };

                picker.Controls.Add(grid);
                picker.Controls.Add(addBar);
                picker.Controls.Add(topBar);
                picker.Controls.Add(bot);
                picker.AcceptButton = okBtn;
                picker.CancelButton = closeBtn;
                picker.Load += (s, args) => UpdatePickerToolbarOverflow();
                picker.Resize += (s, args) => UpdatePickerToolbarOverflow();
                picker.FormClosed += (s, args) => overflowMenu.Dispose();

                RefreshVisibleRows();
                applyPickerResult = result =>
                {
                    if (directoryModified && isTeamAdmin)
                    {
                        var updatedPresets = allRows.Select(r => r.Entry.Clone()).ToList();
                        _profile.HasCustomRolesDirectory = true;
                        _profile.RolesDirectory = updatedPresets;
                        MeetingPackDataBuilder.SaveProfile(_modelKey, _profile);

                        var dirDoc = TeamDirectoryService.Load();
                        dirDoc.HasCustomRolePresets = true;
                        dirDoc.RolePresets = updatedPresets.Select(r => r.Clone()).ToList();
                        TeamDirectoryService.SaveFullDirectoryFromNavisworks(dirDoc);
                    }

                    if (result == DialogResult.OK)
                    {
                        foreach (var chosen in allRows.Where(r => r.Selected))
                        {
                            _attendeeRows.Add(new MeetingAttendee
                            {
                                FullName = string.Empty,
                                Role = chosen.RoleName,
                                Department = chosen.DepartmentName,
                                Status = "เข้าร่วม"
                            });
                        }
                        RenumberAttendeeItems();
                    }

                    RefreshAttendeeRoleComboOptions();
                    return true;
                };

                return picker;
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            if (!_profile.HasAnySheetSelected())
            {
                MessageBox.Show(
                    this,
                    Loc.Get("MeetingPack.NoSheetWarning"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var defaultFileName = string.Format(
                CultureInfo.InvariantCulture,
                "{0}-{1}-MeetingPack.xlsx",
                string.IsNullOrWhiteSpace(_profile.ProjectName) ? "BIM" : SanitizeFileName(_profile.ProjectName),
                DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));

            using (var dlg = new SaveFileDialog
            {
                Title = Loc.Text("Export BIM Meeting Pack Workbook", "บันทึกไฟล์ชุดรายงานการประชุม BIM (.xlsx)"),
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                FileName = defaultFileName
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    Cursor = Cursors.WaitCursor;
                    var exporter = new MeetingPackExcelService();
                    exporter.ExportWorkbook(_currentDataset, dlg.FileName);

                    IList<string> splitFiles = Array.Empty<string>();
                    if (_profile.ExportSplitByTeam)
                    {
                        splitFiles = exporter.ExportSplitWorkbooksByDepartment(_currentDataset, dlg.FileName);
                    }

                    bool digestCopied = false;
                    if (_profile.CopyActionDigestAfterExport)
                    {
                        var teamMembers = TeamDirectoryService.Load(_syncChannelFolderPath)?.Members;
                        var digest = MeetingPackDataBuilder.BuildActionDigestText(_currentDataset, teamMembers);
                        if (!string.IsNullOrWhiteSpace(digest))
                        {
                            try
                            {
                                Clipboard.SetText(digest);
                                digestCopied = true;
                            }
                            catch { }
                        }
                    }

                    _profile.PreviousMeetingSnapshot = MeetingPackDataBuilder.CaptureSnapshot(_currentDataset, _profile);
                    MeetingPackDataBuilder.SaveProfile(_modelKey, _profile);
                    Cursor = Cursors.Default;

                    var extraLines = string.Empty;
                    if (splitFiles.Count > 0)
                    {
                        extraLines += Environment.NewLine + Loc.TextFormat(
                            "• Exported {0} per-team split workbook(s) into the same folder.",
                            "• สร้างไฟล์ย่อยแยกตามสายงานอีก {0} ไฟล์ในโฟลเดอร์เดียวกันแล้ว",
                            splitFiles.Count);
                    }
                    if (digestCopied)
                    {
                        extraLines += Environment.NewLine + Loc.Text(
                            "• Copied 1-Click Action Digest to Clipboard (ready for LINE / Teams).",
                            "• คัดลอกข้อความ Action Digest ลงคลิปบอร์ดแล้ว (พร้อมวางใน LINE / Teams)");
                    }

                    var openNow = MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Exported BIM Meeting Pack ({0} building(s), {1} sheet(s), {2} issue(s), {3:N0} clash(es)) to:{4}{5}{6}{4}{4}Open the Excel file now?",
                            "ส่งออกชุดรายงานประชุม BIM ({0} อาคาร, {1} ชีต, {2} ประเด็น, {3:N0} จุด Clash) เรียบร้อยแล้วที่:{4}{5}{6}{4}{4}ต้องการเปิดไฟล์ Excel ดูตอนนี้เลยหรือไม่?",
                            _currentDataset.Buildings.Count,
                            _profile.GetSelectedSheetCount(),
                            _currentDataset.TotalIssues,
                            _currentDataset.TotalClashes,
                            Environment.NewLine,
                            dlg.FileName,
                            extraLines),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);
                    if (openNow == DialogResult.Yes)
                    {
                        Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                {
                    Cursor = Cursors.Default;
                    MessageBox.Show(
                        this,
                        Loc.TextFormat("Export failed: {0}", "ไม่สามารถส่งออกไฟล์ Excel ได้: {0}", ex.Message),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return new string(name.Where(c => !invalid.Contains(c)).ToArray()).Replace(' ', '_');
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _recorderPickerMenu?.Dispose();
                _recorderPickerMenu = null;
                _toolTip.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
