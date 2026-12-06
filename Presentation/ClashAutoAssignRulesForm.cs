using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Configures Clash Test keyword -> Auto-Assignee & Default Priority rules
    /// persisted cleanly inside team_directory.json for cross-team sync.
    /// </summary>
    internal sealed class ClashAutoAssignRulesForm : Form
    {
        private sealed class RuleRow
        {
            public RuleRow(ClashAutoAssignRule rule)
            {
                Rule = rule?.Clone() ?? new ClashAutoAssignRule();
            }

            public ClashAutoAssignRule Rule { get; }

            public bool IsActive
            {
                get => Rule.IsActive;
                set => Rule.IsActive = value;
            }

            public string Pattern
            {
                get => Rule.Pattern;
                set => Rule.Pattern = value ?? string.Empty;
            }

            public string Assignee
            {
                get => Rule.Assignee;
                set => Rule.Assignee = value ?? string.Empty;
            }

            public string PriorityOption
            {
                get => Rule.DefaultPriority.HasValue
                    ? Rule.DefaultPriority.Value.ToString()
                    : Loc.Get("AutoAssign.PriorityDefault");
                set
                {
                    Rule.DefaultPriority = Enum.TryParse(value, true, out IssuePriority parsed)
                        ? parsed
                        : (IssuePriority?)null;
                }
            }
        }

        private readonly string _teamSyncFolder;
        private readonly IList<string> _sampleTestNames;
        private readonly BindingList<RuleRow> _rows = new BindingList<RuleRow>();

        private DataGridView _grid;
        private ListBox _previewList;
        private ContextMenuStrip _assigneePickerMenu;
        private Button _addRuleButton;
        private Button _deleteRuleButton;
        private Button _moveUpButton;
        private Button _moveDownButton;
        private Button _pickAssigneeButton;
        private Button _saveButton;
        private Button _cancelButton;

        public IList<ClashAutoAssignRule> SavedRules { get; private set; } = Array.Empty<ClashAutoAssignRule>();

        public ClashAutoAssignRulesForm(
            string teamSyncFolder,
            IList<string> sampleTestNames = null)
        {
            _teamSyncFolder = teamSyncFolder;
            _sampleTestNames = (sampleTestNames ?? Array.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var doc = TeamDirectoryService.Load(_teamSyncFolder);
            foreach (var r in doc.AutoAssignRules ?? new List<ClashAutoAssignRule>())
            {
                _rows.Add(new RuleRow(r));
            }

            Text = Loc.Get("AutoAssign.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(860, 500);
            Size = new Size(980, 560);
            UiTheme.ApplyForm(this);

            BuildLayout();
            RefreshMatchPreview();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Canvas
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Header
            var header = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 10)
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var titleLabel = new Label
            {
                Text = Loc.Get("AutoAssign.WindowTitle"),
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Dock = DockStyle.Top,
                UseMnemonic = false
            };
            var subLabel = new Label
            {
                Text = Loc.Get("AutoAssign.Subtitle"),
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(0, 4, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subLabel);
            header.Controls.Add(titleLabel);

            // Body 2-pane
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(12),
                BackColor = UiTheme.Canvas
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Left Rules Card
            var leftCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(10)
            };

            var leftTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            leftTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var strip = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = true,
                Dock = DockStyle.Top,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 8)
            };
            _addRuleButton = CreateMiniButton(Loc.Get("AutoAssign.AddRule"), (s, e) => AddRuleRow());
            _deleteRuleButton = CreateMiniButton(Loc.Get("AutoAssign.DeleteRule"), (s, e) => DeleteSelectedRule());
            _moveUpButton = CreateMiniButton(Loc.Get("AutoAssign.MoveUp"), (s, e) => MoveSelectedRule(-1));
            _moveDownButton = CreateMiniButton(Loc.Get("AutoAssign.MoveDown"), (s, e) => MoveSelectedRule(+1));
            _pickAssigneeButton = CreateMiniButton(Loc.Get("AutoAssign.PickAssignee"), (s, e) => PickAssigneeForSelectedRow());
            strip.Controls.AddRange(new Control[] { _addRuleButton, _deleteRuleButton, _moveUpButton, _moveDownButton, _pickAssigneeButton });

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = UiTheme.Line,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                EnableHeadersVisualStyles = false,
                DataSource = _rows,
                RowTemplate = { Height = 30 }
            };
            _grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.SurfaceAlt;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.Ink2;
            _grid.ColumnHeadersDefaultCellStyle.Font = UiTheme.SmallBoldFont;
            _grid.ColumnHeadersHeight = 32;
            _grid.DefaultCellStyle.SelectionBackColor = UiTheme.BrandSoft;
            _grid.DefaultCellStyle.SelectionForeColor = UiTheme.Ink;

            var colActive = new DataGridViewCheckBoxColumn
            {
                DataPropertyName = nameof(RuleRow.IsActive),
                HeaderText = Loc.Get("AutoAssign.ColActive"),
                Width = 58
            };
            var colPattern = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(RuleRow.Pattern),
                HeaderText = Loc.Get("AutoAssign.ColPattern"),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = 150
            };
            var colAssignee = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(RuleRow.Assignee),
                HeaderText = Loc.Get("AutoAssign.ColAssignee"),
                Width = 135
            };
            var colPriority = new DataGridViewComboBoxColumn
            {
                DataPropertyName = nameof(RuleRow.PriorityOption),
                HeaderText = Loc.Get("AutoAssign.ColPriority"),
                Width = 135,
                FlatStyle = FlatStyle.Flat
            };
            colPriority.Items.Add(Loc.Get("AutoAssign.PriorityDefault"));
            foreach (IssuePriority p in Enum.GetValues(typeof(IssuePriority)))
            {
                colPriority.Items.Add(p.ToString());
            }

            _grid.Columns.AddRange(colActive, colPattern, colAssignee, colPriority);
            _grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += (s, e) => RefreshMatchPreview();
            _grid.DataError += (s, e) => { e.ThrowException = false; };

            leftTable.Controls.Add(strip, 0, 0);
            leftTable.Controls.Add(_grid, 0, 1);
            leftCard.Controls.Add(leftTable);

            // Right Live Preview Card
            var rightCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(12)
            };
            var rightTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            rightTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            rightTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var previewLbl = new Label
            {
                Text = Loc.Get("AutoAssign.PreviewTitle"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                UseMnemonic = false
            };

            _previewList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.SurfaceAlt,
                Font = UiTheme.SmallFont,
                IntegralHeight = false,
                ItemHeight = 36,
                DrawMode = DrawMode.OwnerDrawFixed
            };
            _previewList.DrawItem += PreviewList_DrawItem;

            rightTable.Controls.Add(previewLbl, 0, 0);
            rightTable.Controls.Add(_previewList, 0, 1);
            rightCard.Controls.Add(rightTable);

            body.Controls.Add(leftCard, 0, 0);
            body.Controls.Add(rightCard, 1, 0);

            // Footer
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
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            var rightButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Right,
                BackColor = UiTheme.Surface,
                WrapContents = false
            };

            _saveButton = new Button
            {
                Text = Loc.Get("Action.Save"),
                AutoSize = true,
                MinimumSize = new Size(96, 30),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_saveButton);
            _saveButton.Click += SaveButton_Click;

            _cancelButton = new Button
            {
                Text = Loc.Get("Action.Cancel"),
                AutoSize = true,
                MinimumSize = new Size(84, 30),
                Margin = new Padding(8, 0, 0, 0),
                DialogResult = DialogResult.Cancel,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_cancelButton);

            rightButtons.Controls.Add(_saveButton);
            rightButtons.Controls.Add(_cancelButton);
            footer.Controls.Add(rightButtons);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(body, 0, 1);
            root.Controls.Add(footer, 0, 2);
            Controls.Add(root);
            CancelButton = _cancelButton;
        }

        private static Button CreateMiniButton(string text, EventHandler onClick)
        {
            var btn = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 0, 6, 4),
                Padding = new Padding(8, 0, 8, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(btn);
            btn.Font = UiTheme.SmallFont;
            btn.Click += onClick;
            return btn;
        }

        private void AddRuleRow()
        {
            var doc = TeamDirectoryService.Load(_teamSyncFolder);
            var firstAssignee = doc.Members?.FirstOrDefault(m => m != null && !string.IsNullOrWhiteSpace(m.DisplayName))?.DisplayName ?? string.Empty;
            var row = new RuleRow(new ClashAutoAssignRule
            {
                IsActive = true,
                Pattern = "STR vs MEP|DUCT",
                Assignee = firstAssignee,
                DefaultPriority = IssuePriority.High
            });
            _rows.Add(row);
            _grid.ClearSelection();
            var idx = _rows.Count - 1;
            if (idx >= 0) _grid.Rows[idx].Selected = true;
            RefreshMatchPreview();
        }

        private void DeleteSelectedRule()
        {
            if (_grid.CurrentRow == null || _grid.CurrentRow.Index < 0 || _grid.CurrentRow.Index >= _rows.Count)
            {
                return;
            }

            _rows.RemoveAt(_grid.CurrentRow.Index);
            RefreshMatchPreview();
        }

        private void MoveSelectedRule(int delta)
        {
            if (_grid.CurrentRow == null)
            {
                return;
            }

            var idx = _grid.CurrentRow.Index;
            var next = idx + delta;
            if (idx < 0 || next < 0 || next >= _rows.Count)
            {
                return;
            }

            var item = _rows[idx];
            _rows.RemoveAt(idx);
            _rows.Insert(next, item);
            _grid.ClearSelection();
            _grid.Rows[next].Selected = true;
            _grid.CurrentCell = _grid.Rows[next].Cells[1];
            RefreshMatchPreview();
        }

        private void PickAssigneeForSelectedRow()
        {
            if (_grid.CurrentRow == null || _grid.CurrentRow.Index < 0 || _grid.CurrentRow.Index >= _rows.Count)
            {
                return;
            }

            var row = _rows[_grid.CurrentRow.Index];
            var members = TeamDirectoryService.Load(_teamSyncFolder).Members?
                .Select(m => m.DisplayName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList() ?? new List<string>();
            TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                ref _assigneePickerMenu,
                _pickAssigneeButton,
                row.Assignee,
                members,
                (matched, name) =>
                {
                    row.Assignee = name;
                    _grid.Invalidate();
                    RefreshMatchPreview();
                });
        }

        private List<ClashAutoAssignRule> CurrentRules()
        {
            return _rows.Select(r => r.Rule.Clone()).ToList();
        }

        private void RefreshMatchPreview()
        {
            var rules = CurrentRules();
            var samples = _sampleTestNames.Count > 0
                ? _sampleTestNames
                : new List<string>
                {
                    "01_STR vs MEP_Main Ducts",
                    "02_ARC vs MEP_Sanitary",
                    "03_FP Sprinkler vs Tray"
                };

            _previewList.BeginUpdate();
            _previewList.Items.Clear();
            foreach (var testName in samples)
            {
                var matched = ClashAutoAssignMatcher.Match(testName, rules);
                _previewList.Items.Add(new KeyValuePair<string, ClashAutoAssignRule>(testName, matched));
            }
            _previewList.EndUpdate();
        }

        private void PreviewList_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _previewList.Items.Count)
            {
                return;
            }

            var pair = (KeyValuePair<string, ClashAutoAssignRule>)_previewList.Items[e.Index];
            var hasMatch = pair.Value != null;
            using (var bg = new SolidBrush(UiTheme.Surface))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
            }

            var line1 = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top + 2, e.Bounds.Width - 16, 16);
            var line2 = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top + 18, e.Bounds.Width - 16, 16);
            TextRenderer.DrawText(e.Graphics, pair.Key, UiTheme.SmallBoldFont, line1, UiTheme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var outcome = hasMatch
                ? ("→ " + (string.IsNullOrWhiteSpace(pair.Value.Assignee) ? "-" : pair.Value.Assignee)
                    + (pair.Value.DefaultPriority.HasValue ? " · " + Loc.Priority(pair.Value.DefaultPriority.Value) : string.Empty))
                : Loc.Get("AutoAssign.NoMatch");
            TextRenderer.DrawText(
                e.Graphics,
                outcome,
                UiTheme.MicroBoldFont,
                line2,
                hasMatch ? UiTheme.Success : UiTheme.Ink3,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private async void SaveButton_Click(object sender, EventArgs e)
        {
            var cloud = TeamDirectoryService.IsCloudScope(_teamSyncFolder);
            try
            {
                var rules = CurrentRules();
                if (cloud) Enabled = false;
                var doc = cloud
                    ? await System.Threading.Tasks.Task.Run(() => TeamDirectoryService.SaveAutoAssignRules(rules, _teamSyncFolder))
                    : TeamDirectoryService.SaveAutoAssignRules(rules, _teamSyncFolder);
                if (IsDisposed || Disposing) return;
                SavedRules = doc.AutoAssignRules ?? new List<ClashAutoAssignRule>();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(this, cloud ? Loc.Get("TeamDir.CloudRequestFailed") : ex.Message,
                        Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, cloud ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
            }
            finally
            {
                if (cloud && !IsDisposed && !Disposing) Enabled = true;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _assigneePickerMenu?.Dispose(); } catch { }
            }

            base.Dispose(disposing);
        }
    }
}
