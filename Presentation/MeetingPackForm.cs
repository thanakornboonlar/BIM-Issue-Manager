using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Reporting;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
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
                get => string.IsNullOrWhiteSpace(Source.ModelFilePath)
                    ? Source.DatabasePath
                    : (Source.IsActiveDocument
                        ? Path.GetFileName(Source.ModelFilePath) + Loc.Text(" (Active)", " (โมเดลที่เปิดอยู่)")
                        : Source.ModelFilePath);
            }

            public string IssueSummary { get; set; } = string.Empty;
            public string ClashSummary { get; set; } = string.Empty;
            public string ClashOrigin { get; set; } = string.Empty;
        }

        private readonly Document _activeDocument;
        private readonly IssueDatabase _activeDatabase;
        private readonly string _modelKey;
        private readonly MeetingPackProfile _profile;

        private readonly BindingList<BuildingGridRow> _buildingRows = new BindingList<BuildingGridRow>();
        private readonly BindingList<MeetingAgendaItem> _agendaRows = new BindingList<MeetingAgendaItem>();
        private readonly BindingList<MeetingAttendee> _attendeeRows = new BindingList<MeetingAttendee>();

        private DataGridView _buildingsGrid;
        private DataGridView _agendaGrid;
        private DataGridView _attendeesGrid;

        private TextBox _projectBox;
        private TextBox _meetingNumBox;
        private TextBox _topicBox;
        private TextBox _cycleBox;
        private TextBox _dateBox;
        private TextBox _timeRangeBox;
        private TextBox _startTimeBox;
        private TextBox _locationBox;

        private TextBox _purposeBox;
        private TextBox _overviewBox;
        private TextBox _nextDateBox;
        private TextBox _nextTimeBox;
        private TextBox _nextLocationBox;
        private TextBox _nextTopicBox;
        private TextBox _recorderNameBox;
        private TextBox _recorderRoleBox;

        private CheckBox _injectLiveStatsCheck;
        private ComboBox _imageModeCombo;
        private Label _footerSummaryLabel;
        private Button _exportButton;
        private MeetingPackDataset _currentDataset;

        public MeetingPackForm(
            Document activeDocument,
            IssueDatabase activeDatabase,
            string modelKey,
            string modelDisplayName)
        {
            _activeDocument = activeDocument;
            _activeDatabase = activeDatabase;
            _modelKey = modelKey ?? string.Empty;

            _profile = MeetingPackDataBuilder.LoadOrCreateProfile(
                _modelKey,
                modelDisplayName,
                activeDatabase == null ? string.Empty : activeDatabase.DatabasePath);

            Text = Loc.Text(
                "BIM Meeting Pack Workbook (.xlsx) — Multi-Building Report",
                "ชุดรายงานการประชุม BIM (.xlsx) — รวมหลายอาคาร / หลาย NWF");
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(980, 640);
            MinimumSize = new Size(880, 540);
            UiTheme.ApplyForm(this);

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

            _exportButton = new Button
            {
                Text = Loc.Text("Export Meeting Pack (.xlsx)...", "ส่งออกชุดรายงานประชุม (.xlsx)...")
            };
            UiTheme.StylePrimaryButton(_exportButton);
            _exportButton.Click += ExportButton_Click;
            UiTheme.AlignButtonRow(_exportButton, closeButton);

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
            _exportButton.Margin = new Padding(0, 2, 0, 0);
            rightButtons.Controls.Add(closeButton);
            rightButtons.Controls.Add(_exportButton);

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
            var tab4 = new TabPage(Loc.Text("4. Options & Summary", "4. ตัวเลือก & Export")) { BackColor = UiTheme.Canvas };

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

            var addNwfBtn = new Button { Text = Loc.Text("+ Add Building (.nwf / .db)...", "+ เพิ่มอาคาร (.nwf / .db)...") };
            UiTheme.StylePrimaryButton(addNwfBtn);
            addNwfBtn.Margin = new Padding(0, 0, 6, 0);
            addNwfBtn.Click += AddBuildingButton_Click;

            var importXmlBtn = new Button { Text = Loc.Text("+ Import Clash XML for Selected...", "+ นำเข้า Clash XML ให้อาคารที่เลือก...") };
            UiTheme.StyleActionButton(importXmlBtn);
            importXmlBtn.Margin = new Padding(0, 0, 6, 0);
            importXmlBtn.Click += ImportXmlForSelectedButton_Click;

            var refreshActiveBtn = new Button { Text = Loc.Text("Refresh Active Clash Snapshot", "รีเฟรช Clash ของโมเดลที่เปิดอยู่") };
            UiTheme.StyleActionButton(refreshActiveBtn);
            refreshActiveBtn.Margin = new Padding(0, 0, 6, 0);
            refreshActiveBtn.Click += (s, e) => RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);

            var removeBtn = new Button { Text = Loc.Text("Remove Selected", "นำอาคารออก") };
            UiTheme.StyleActionButton(removeBtn);
            removeBtn.Margin = new Padding(0);
            removeBtn.Click += RemoveSelectedBuildingButton_Click;

            UiTheme.AlignButtonRow(addNwfBtn, importXmlBtn, refreshActiveBtn, removeBtn);
            flow.Controls.AddRange(new Control[] { addNwfBtn, importXmlBtn, refreshActiveBtn, removeBtn });
            topCard.Controls.Add(flow);

            _buildingsGrid = CreateStyledGrid(_buildingRows);
            _buildingsGrid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = nameof(BuildingGridRow.Included), HeaderText = Loc.Text("Use", "รวม"), Width = 46 });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(BuildingGridRow.BuildingCode), HeaderText = Loc.Text("Building Code (Editable)", "ชื่อย่ออาคาร (แก้ไขได้)"), Width = 155 });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(BuildingGridRow.ModelDisplay), HeaderText = Loc.Text("Model (.nwf) / Database", "ไฟล์โมเดล (.nwf) / ฐานข้อมูล"), Width = 310, ReadOnly = true });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(BuildingGridRow.IssueSummary), HeaderText = Loc.Text("Issue Log", "ประเด็น"), Width = 95, ReadOnly = true });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(BuildingGridRow.ClashSummary), HeaderText = Loc.Text("Clash Tests", "ผล Clash"), Width = 145, ReadOnly = true });
            _buildingsGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(BuildingGridRow.ClashOrigin), HeaderText = Loc.Text("Clash Source", "แหล่งข้อมูล Clash"), Width = 185, ReadOnly = true });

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
            var metaPanel = new Panel { Dock = DockStyle.Top, Height = 154, BackColor = UiTheme.Surface, Padding = new Padding(12) };
            metaPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, metaPanel.ClientSize);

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

            var toolbar = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = UiTheme.Canvas, Padding = new Padding(12, 6, 12, 4) };
            toolbar.Controls.Add(new Label
            {
                Text = Loc.Text("Agenda Items (Items 3–5 auto-inject live Clash/Issue counts when enabled)", "วาระการประชุม (วาระที่ 3–5 แทรกสถิติ Clash/Issue อัตโนมัติ)"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Left,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft
            });
            var resetAgendaBtn = new Button { Text = Loc.Text("Reset Default 7 Items", "รีเซ็ตวาระมาตรฐาน 7 ข้อ"), Dock = DockStyle.Right };
            UiTheme.StyleActionButton(resetAgendaBtn);
            resetAgendaBtn.Click += (s, e) =>
            {
                _agendaRows.Clear();
                foreach (var item in MeetingStandardDirectory.CreateDefaultAgendaItems())
                {
                    _agendaRows.Add(item);
                }
            };
            toolbar.Controls.Add(resetAgendaBtn);

            _agendaGrid = CreateStyledGrid(_agendaRows);
            _agendaGrid.AllowUserToAddRows = true;
            _agendaGrid.AllowUserToDeleteRows = true;
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAgendaItem.Order), HeaderText = Loc.Text("#", "ลำดับ"), Width = 54 });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAgendaItem.Topic), HeaderText = Loc.Text("Agenda Topic", "วาระ"), Width = 240 });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAgendaItem.Details), HeaderText = Loc.Text("Details", "รายละเอียด"), Width = 330 });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAgendaItem.Presenter), HeaderText = Loc.Text("Presenter", "ผู้นำเสนอ"), Width = 190 });
            _agendaGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAgendaItem.DurationMinutes), HeaderText = Loc.Text("Minutes", "เวลา (นาที)"), Width = 85 });

            tab.Controls.Add(_agendaGrid);
            tab.Controls.Add(toolbar);
            tab.Controls.Add(metaPanel);
        }

        private void BuildMinutesTab(TabPage tab)
        {
            var topSection = new Panel { Dock = DockStyle.Top, Height = 230, BackColor = UiTheme.Surface, Padding = new Padding(12) };
            topSection.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topSection.ClientSize);

            var topGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = UiTheme.Surface };
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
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
                _overviewBox.Text = MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset);
            };
            overviewHdr.Controls.Add(autoGenBtn);
            topGrid.Controls.Add(overviewHdr, 1, 0);

            _purposeBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = UiTheme.SmallFont, Margin = new Padding(0, 4, 8, 0) };
            _overviewBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = UiTheme.SmallFont, Margin = new Padding(0, 4, 0, 0) };
            UiTheme.StyleInput(_purposeBox);
            UiTheme.StyleInput(_overviewBox);

            topGrid.Controls.Add(_purposeBox, 0, 1);
            topGrid.Controls.Add(_overviewBox, 1, 1);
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
            _recorderNameBox = AddLabeledBox(nextGrid, 1, 2, Loc.Text("Recorder:", "ผู้บันทึก:"));
            _recorderRoleBox = AddLabeledBox(nextGrid, 1, 4, Loc.Text("Role:", "ตำแหน่ง:"));
            nextPanel.Controls.Add(nextGrid);

            var attToolbar = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = UiTheme.Canvas, Padding = new Padding(12, 6, 12, 4) };
            attToolbar.Controls.Add(new Label
            {
                Text = Loc.Text("Attendees (edit directly or pick from Roles Directory):", "รายชื่อผู้เข้าร่วมการประชุม (พิมพ์เพิ่มหรือเลือกจากทำเนียบตำแหน่ง):"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Dock = DockStyle.Left,
                AutoSize = true
            });
            var pickRoleBtn = new Button { Text = Loc.Text("+ Pick Role from Directory...", "+ เลือกตำแหน่งจากทำเนียบ..."), Dock = DockStyle.Right };
            UiTheme.StyleActionButton(pickRoleBtn);
            pickRoleBtn.Click += PickRoleButton_Click;
            attToolbar.Controls.Add(pickRoleBtn);

            _attendeesGrid = CreateStyledGrid(_attendeeRows);
            _attendeesGrid.AllowUserToAddRows = true;
            _attendeesGrid.AllowUserToDeleteRows = true;
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAttendee.FullName), HeaderText = Loc.Text("Full Name", "ชื่อ-นามสกุล"), Width = 220 });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAttendee.Role), HeaderText = Loc.Text("Role", "ตำแหน่ง"), Width = 230 });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAttendee.Department), HeaderText = Loc.Text("Department", "หน่วยงาน / ฝ่าย"), Width = 240 });
            _attendeesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(MeetingAttendee.Status), HeaderText = Loc.Text("Attendance", "สถานะ (เข้าร่วม / ลาประชุม)"), Width = 160 });

            tab.Controls.Add(_attendeesGrid);
            tab.Controls.Add(attToolbar);
            tab.Controls.Add(topSection);
            tab.Controls.Add(nextPanel);
        }

        private void BuildOptionsTab(TabPage tab)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, Padding = new Padding(18) };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = UiTheme.Surface };

            _injectLiveStatsCheck = new CheckBox
            {
                Text = Loc.Text(
                    "Auto-inject live federated Clash & Issue counts into Agenda items #3, #4, and #5",
                    "แทรกตัวเลขสถิติ Clash & Issue จริงรวมทุกอาคารลงในวาระที่ 3, 4, 5 โดยอัตโนมัติ"),
                AutoSize = true,
                Checked = true,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 0, 0, 14)
            };

            var imgLabel = new Label
            {
                Text = Loc.Text("Issue Log Thumbnail Placement:", "การจัดวางรูปภาพในชีต Issue Log:"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6)
            };
            _imageModeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 440, Margin = new Padding(0, 0, 0, 18) };
            _imageModeCombo.Items.Add(Loc.Text(
                "Place in cell (Microsoft 365 — Recommended)",
                "ฝังรูปลงในเซลล์ (Place in cell) — แนะนำ (Microsoft 365)"));
            _imageModeCombo.Items.Add(Loc.Text(
                "Floating picture in cell (All Excel versions)",
                "วางรูปภาพลอยในเซลล์ (Floating) — รองรับ Excel ทุกเวอร์ชัน"));
            _imageModeCombo.SelectedIndex = 0;
            UiTheme.StyleInput(_imageModeCombo);

            var infoBox = new Label
            {
                Text = Loc.Text(
                    "Workbook includes 5 sheets:\r\n"
                    + "1. Meeting Agenda — Project details, timed agenda, and all unclosed issues across included buildings\r\n"
                    + "2. Minutes of Meeting — Purpose, Executive Overview, Attendees, 5-Status Summary (=SUM), and Next Meeting\r\n"
                    + "3. Issue Log — Continuous single sheet grouped by building header with thumbnails and latest comment resolution\r\n"
                    + "4. Clash Detection — Federated multi-building test breakdown + per-building & grand total KPI tables\r\n"
                    + "5. Roles Directory — Standard BIM Coordination & Specialist role reference list",
                    "โครงสร้างไฟล์ Excel (.xlsx) ที่จะส่งออก 5 ชีต:\r\n"
                    + "1. Meeting Agenda — หัวข้อมูล, ตารางวาระคำนวณเวลา, และรายการ Issue ค้างรวมทุกอาคาร\r\n"
                    + "2. Minutes of Meeting — วัตถุประสงค์, Executive Overview, ผู้เข้าร่วม, สรุป 5 สถานะ (=SUM), และนัดถัดไป\r\n"
                    + "3. Issue Log — เรียงต่อกันใน 1 ชีต มีหัวคั่นแยกแต่ละอาคาร พร้อมรูปภาพ Thumbnail และคอมเมนต์ล่าสุด\r\n"
                    + "4. Clash Detection — ตารางผล Clash Test รวมทุกอาคาร + กล่อง KPI สรุปรายอาคารด้วยสูตร =SUM\r\n"
                    + "5. Roles Directory — ทำเนียบตำแหน่งและหน่วยงานมาตรฐานสำหรับการประชุม BIM"),
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2
            };

            stack.Controls.Add(_injectLiveStatsCheck);
            stack.Controls.Add(imgLabel);
            stack.Controls.Add(_imageModeCombo);
            stack.Controls.Add(infoBox);
            card.Controls.Add(stack);
            tab.Controls.Add(card);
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

        private static DataGridView CreateStyledGrid(object dataSource)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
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
            _projectBox.Text = _profile.ProjectName;
            _meetingNumBox.Text = _profile.MeetingNumber;
            _topicBox.Text = _profile.MeetingTopic;
            _cycleBox.Text = _profile.ReviewCycle;
            _dateBox.Text = _profile.MeetingDate;
            _timeRangeBox.Text = _profile.MeetingTimeRange;
            _startTimeBox.Text = _profile.StartTime;
            _locationBox.Text = _profile.Location;

            _purposeBox.Text = _profile.PurposeText;
            _overviewBox.Text = _profile.ExecutiveOverview;
            _nextDateBox.Text = _profile.NextMeetingDate;
            _nextTimeBox.Text = _profile.NextMeetingTime;
            _nextLocationBox.Text = _profile.NextMeetingLocation;
            _nextTopicBox.Text = _profile.NextMeetingTopic;
            _recorderNameBox.Text = _profile.RecorderName;
            _recorderRoleBox.Text = _profile.RecorderRole;

            _injectLiveStatsCheck.Checked = _profile.InjectLiveStatsIntoAgenda;
            _imageModeCombo.SelectedIndex = _profile.ImageExportMode == ExcelImageExportMode.FloatingInCell ? 1 : 0;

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

            _attendeeRows.Clear();
            foreach (var att in _profile.Attendees)
            {
                _attendeeRows.Add(att);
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
            _profile.InjectLiveStatsIntoAgenda = _injectLiveStatsCheck.Checked;
            _profile.ImageExportMode = _imageModeCombo.SelectedIndex == 1
                ? ExcelImageExportMode.FloatingInCell
                : ExcelImageExportMode.PlaceInCell;

            _profile.Buildings = _buildingRows.Select(r => r.Source).ToList();
            _profile.AgendaItems = _agendaRows.Where(a => !string.IsNullOrWhiteSpace(a.Topic)).ToList();
            _profile.Attendees = _attendeeRows.Where(a => !string.IsNullOrWhiteSpace(a.FullName) || !string.IsNullOrWhiteSpace(a.Role)).ToList();
        }

        private void RefreshAggregatedDataset(bool autoPopulateOverviewIfEmpty)
        {
            SyncControlsToProfile();
            _currentDataset = MeetingPackDataBuilder.BuildDataset(_profile, _activeDatabase, _activeDocument);

            foreach (var row in _buildingRows)
            {
                var ds = _currentDataset.Buildings.FirstOrDefault(b => object.ReferenceEquals(b.Source, row.Source));
                if (ds == null)
                {
                    ds = MeetingPackDataBuilder.LoadBuildingDataset(row.Source, _activeDatabase, _activeDocument);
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
                _overviewBox.Text = MeetingPackDataBuilder.GenerateExecutiveOverview(_currentDataset);
            }

            _footerSummaryLabel.Text = Loc.TextFormat(
                "Included: {0} building(s) · {1} issue(s) ({2} unclosed) · {3:N0} clash(es) ({4:N0} resolved)",
                "รวม {0} อาคาร · ประเด็นทั้งหมด {1} รายการ (ค้าง {2}) · จุด Clash รวม {3:N0} จุด (Resolved {4:N0})",
                _currentDataset.Buildings.Count,
                _currentDataset.TotalIssues,
                _currentDataset.UnclosedCount,
                _currentDataset.TotalClashes,
                _currentDataset.TotalClashResolved);
            _exportButton.Enabled = _currentDataset.Buildings.Count > 0;
        }

        private void AddBuildingButton_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = Loc.Text("Select Building Model (.nwf/.nwd) or SQLite Database (.db)", "เลือกไฟล์โมเดลอาคาร (.nwf/.nwd) หรือฐานข้อมูล (.db)"),
                Filter = Loc.Text(
                    "Navisworks Models & SQLite (*.nwf;*.nwd;*.db)|*.nwf;*.nwd;*.db|All Files (*.*)|*.*",
                    "ไฟล์ Navisworks & SQLite (*.nwf;*.nwd;*.db)|*.nwf;*.nwd;*.db|ทุกไฟล์ (*.*)|*.*"),
                Multiselect = true
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                foreach (var filePath in dlg.FileNames)
                {
                    if (_buildingRows.Any(r => string.Equals(r.Source.ModelFilePath, filePath, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r.Source.DatabasePath, filePath, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    var isDb = string.Equals(Path.GetExtension(filePath), ".db", StringComparison.OrdinalIgnoreCase);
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

                RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            }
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
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    selectedRow.Source.ClashXmlPath = dlg.FileName;
                    RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
                }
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

        private void PickRoleButton_Click(object sender, EventArgs e)
        {
            var allRoles = MeetingStandardDirectory.CoreRoles.Concat(MeetingStandardDirectory.SpecialistRoles).ToList();
            using (var picker = new Form
            {
                Text = Loc.Text("Pick Role from BIM Directory", "เลือกตำแหน่งและฝ่ายจากทำเนียบมาตรฐาน"),
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(560, 440),
                MinimizeBox = false,
                MaximizeBox = false
            })
            {
                UiTheme.ApplyForm(picker);
                var list = new ListBox
                {
                    Dock = DockStyle.Fill,
                    Font = UiTheme.BodyFont
                };
                foreach (var r in allRoles)
                {
                    list.Items.Add(string.Format(CultureInfo.InvariantCulture, "{0} — {1}", r.RoleName, r.DepartmentName));
                }

                var okBtn = new Button { Text = Loc.Text("Add to Attendees", "เพิ่มเข้าตารางผู้เข้าร่วม"), DialogResult = DialogResult.OK };
                UiTheme.StylePrimaryButton(okBtn);
                okBtn.Dock = DockStyle.Right;
                var bot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = UiTheme.Surface, Padding = new Padding(10, 8, 10, 8) };
                bot.Controls.Add(okBtn);

                picker.Controls.Add(list);
                picker.Controls.Add(bot);
                picker.AcceptButton = okBtn;
                list.DoubleClick += (s, args) => { if (list.SelectedIndex >= 0) { picker.DialogResult = DialogResult.OK; picker.Close(); } };

                if (picker.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
                {
                    var chosen = allRoles[list.SelectedIndex];
                    _attendeeRows.Add(new MeetingAttendee
                    {
                        FullName = string.Empty,
                        Role = chosen.RoleName,
                        Department = chosen.DepartmentName,
                        Status = "เข้าร่วม"
                    });
                }
            }
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            RefreshAggregatedDataset(autoPopulateOverviewIfEmpty: false);
            MeetingPackDataBuilder.SaveProfile(_modelKey, _profile);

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
                    Cursor = Cursors.Default;

                    var openNow = MessageBox.Show(
                        this,
                        Loc.TextFormat(
                            "Exported BIM Meeting Pack ({0} building(s), {1} issue(s), {2:N0} clash(es)) to:{3}{4}{3}{3}Open the Excel file now?",
                            "ส่งออกชุดรายงานประชุม BIM ({0} อาคาร, {1} ประเด็น, {2:N0} จุด Clash) เรียบร้อยแล้วที่:{3}{4}{3}{3}ต้องการเปิดไฟล์ Excel ดูตอนนี้เลยหรือไม่?",
                            _currentDataset.Buildings.Count,
                            _currentDataset.TotalIssues,
                            _currentDataset.TotalClashes,
                            Environment.NewLine,
                            dlg.FileName),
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
    }
}
