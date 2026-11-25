using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SyncMergePreviewForm : Form
    {
        private readonly IssueSyncService _syncService;
        private readonly SyncPackageAnalysis _analysis;

        private readonly FlowLayoutPanel _filterBar;
        private readonly DataGridView _itemsGrid;
        private readonly Label _inspectorTitleLabel;
        private readonly DataGridView _diffGrid;
        private readonly RadioButton _useIncomingRadio;
        private readonly RadioButton _keepLocalRadio;
        private readonly RadioButton _commentsOnlyRadio;
        private readonly Panel _conflictDecisionPanel;
        private readonly Label _appendNoteLabel;
        private readonly Label _footerSummaryLabel;
        private readonly Button _applyButton;
        private readonly Button _cancelButton;

        private SyncItemActionKind? _kindFilter;
        private IList<SyncAnalysisItem> _visibleItems = new List<SyncAnalysisItem>();
        private SyncAnalysisItem _selectedItem;
        private bool _suppressRadioEvents;

        public SyncMergeResult MergeResult { get; private set; }

        private readonly Action _checkDocument;

        public SyncMergePreviewForm(IssueSyncService syncService, SyncPackageAnalysis analysis, Action checkDocument = null)
        {
            _checkDocument = checkDocument;
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));

            Text = Loc.Format("Merge.WindowTitle", Path.GetFileName(_analysis.PackageFilePath));
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(920, 620);
            ClientSize = new Size(1060, 700);
            Icon = UiTheme.GetAppIcon();

            _filterBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(0, 0, 0, 6)
            };

            _itemsGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = UiTheme.Surface,
                GridColor = UiTheme.Line,
                BorderStyle = BorderStyle.FixedSingle,
                ColumnHeadersHeight = 40
            };
            ConfigureItemsGrid();

            _inspectorTitleLabel = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(460, 0),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Padding = new Padding(0, 2, 0, 6),
                UseMnemonic = false
            };

            _diffGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                AutoGenerateColumns = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = UiTheme.Surface,
                GridColor = UiTheme.Line,
                BorderStyle = BorderStyle.FixedSingle,
                ColumnHeadersHeight = 28
            };
            _diffGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Field", HeaderText = Loc.Get("Merge.FieldCol"), Width = 110 });
            _diffGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Local", HeaderText = Loc.Get("Merge.LocalCol"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _diffGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Incoming", HeaderText = Loc.Get("Merge.IncomingCol"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

            _useIncomingRadio = new RadioButton { AutoSize = true, Text = Loc.Get("Merge.DecisionIncoming"), UseMnemonic = false, Margin = new Padding(0, 2, 12, 2) };
            _keepLocalRadio = new RadioButton { AutoSize = true, Text = Loc.Get("Merge.DecisionLocal"), UseMnemonic = false, Margin = new Padding(0, 2, 12, 2) };
            _commentsOnlyRadio = new RadioButton { AutoSize = true, Text = Loc.Get("Merge.DecisionCommentsOnly"), UseMnemonic = false, Margin = new Padding(0, 2, 0, 2) };
            _useIncomingRadio.CheckedChanged += DecisionRadio_CheckedChanged;
            _keepLocalRadio.CheckedChanged += DecisionRadio_CheckedChanged;
            _commentsOnlyRadio.CheckedChanged += DecisionRadio_CheckedChanged;

            _conflictDecisionPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.WarnSoft,
                Padding = new Padding(10, 6, 10, 6),
                Margin = new Padding(0, 8, 0, 4),
                Visible = false
            };
            var decFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true
            };
            decFlow.Controls.Add(_useIncomingRadio);
            decFlow.Controls.Add(_keepLocalRadio);
            decFlow.Controls.Add(_commentsOnlyRadio);
            _conflictDecisionPanel.Controls.Add(decFlow);

            _appendNoteLabel = new Label
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                MaximumSize = new Size(415, 0),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Success,
                Padding = new Padding(0, 8, 0, 6),
                UseMnemonic = false
            };

            _footerSummaryLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Padding = new Padding(0, 7, 0, 0),
                UseMnemonic = false
            };

            _applyButton = new Button
            {
                Text = Loc.Get("Merge.ApplyButton"),
                AutoSize = true,
                MinimumSize = new Size(195, 32),
                Height = 32
            };
            _applyButton.Click += ApplyButton_Click;

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                Height = 32
            };

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_applyButton);
            UiTheme.StyleActionButton(_cancelButton);

            BuildLayout();
            RefreshFilterBar();
            RefreshGridRows();
            AcceptButton = _applyButton;
            CancelButton = _cancelButton;
        }

        private void ConfigureItemsGrid()
        {
            _itemsGrid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Include",
                HeaderText = string.Empty,
                Width = 30,
                ReadOnly = true
            });
            _itemsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "AssignedId",
                HeaderText = Loc.Get("Merge.ColId"),
                Width = 98,
                ReadOnly = true
            });
            _itemsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Kind",
                HeaderText = Loc.Get("Merge.ColKind"),
                Width = 76,
                ReadOnly = true
            });
            _itemsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Title",
                HeaderText = Loc.Get("Merge.ColTitle"),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                ReadOnly = true
            });
            _itemsGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Resolution",
                HeaderText = Loc.Get("Merge.ColResolution"),
                Width = 128,
                ReadOnly = true
            });

            _itemsGrid.CellClick += ItemsGrid_CellClick;
            _itemsGrid.SelectionChanged += (s, e) => ShowSelectedInspector();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 12),
                Height = 62
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Merge.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Format(
                    "Merge.Subheading",
                    _analysis.Manifest.CreatedBy,
                    Loc.FormatLocalDateTime(_analysis.Manifest.CreatedAtUtc),
                    _analysis.NextSequentialDisplayId),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            if (!_analysis.IsExactModelHashMatch && !string.IsNullOrWhiteSpace(_analysis.Manifest.SourceModelPath))
            {
                var banner = new Panel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    BackColor = UiTheme.BrandSoft,
                    Padding = new Padding(14, 7, 14, 7)
                };
                banner.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Font = UiTheme.SmallFont,
                    ForeColor = UiTheme.BrandDark,
                    Text = Loc.Format(
                        "Merge.PathNoticeMismatch",
                        _analysis.Manifest.SourceModelName,
                        _analysis.Manifest.SourceModelPath),
                    UseMnemonic = false
                });
                root.Controls.Add(banner, 0, 1);
            }
            else
            {
                root.Controls.Add(new Panel { Height = 0 }, 0, 1);
            }

            var split = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(12)
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var leftCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 8, 0)
            };
            var leftLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            leftLayout.Controls.Add(_filterBar, 0, 0);
            leftLayout.Controls.Add(_itemsGrid, 0, 1);
            leftCard.Controls.Add(leftLayout);
            split.Controls.Add(leftCard, 0, 0);

            var rightCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(12),
                Margin = new Padding(8, 0, 0, 0)
            };
            var inspCap = UiTheme.CreateFieldCaption(Loc.Get("Merge.InspectorCaption"));
            inspCap.Dock = DockStyle.Top;
            inspCap.Height = 22;

            var diffHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            diffHost.Controls.Add(_diffGrid);

            rightCard.Controls.Add(diffHost);
            rightCard.Controls.Add(_conflictDecisionPanel);
            rightCard.Controls.Add(_inspectorTitleLabel);
            rightCard.Controls.Add(inspCap);
            rightCard.Controls.Add(_appendNoteLabel);
            split.Controls.Add(rightCard, 1, 0);
            root.Controls.Add(split, 0, 2);

            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 52
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };
            _footerSummaryLabel.Dock = DockStyle.Left;
            var btnRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            btnRight.Controls.Add(_applyButton);
            btnRight.Controls.Add(_cancelButton);
            footer.Controls.Add(btnRight);
            footer.Controls.Add(_footerSummaryLabel);
            root.Controls.Add(footer, 0, 3);

            Controls.Add(root);
        }

        private void RefreshFilterBar()
        {
            _filterBar.SuspendLayout();
            _filterBar.Controls.Clear();

            var items = _analysis.Items;
            AddFilterPill(null, Loc.Format("Merge.FilterAll", items.Count));
            AddFilterPill(SyncItemActionKind.NewIssue, Loc.Format("Merge.FilterNew", items.Count(i => i.Kind == SyncItemActionKind.NewIssue)));
            AddFilterPill(SyncItemActionKind.FastForwardUpdate, Loc.Format("Merge.FilterUpdated", items.Count(i => i.Kind == SyncItemActionKind.FastForwardUpdate)));
            AddFilterPill(SyncItemActionKind.Conflict, Loc.Format("Merge.FilterConflict", items.Count(i => i.Kind == SyncItemActionKind.Conflict)));
            AddFilterPill(SyncItemActionKind.DeletedTombstone, Loc.Format("Merge.FilterDeleted", items.Count(i => i.Kind == SyncItemActionKind.DeletedTombstone)));

            if (items.Any(i => i.Kind == SyncItemActionKind.Conflict))
            {
                var useIncBtn = new Button { Text = Loc.Get("Merge.AllUseIncoming"), AutoSize = true, Margin = new Padding(8, 1, 4, 1) };
                UiTheme.StyleActionButton(useIncBtn);
                useIncBtn.Click += (s, e) => ResolveAllConflicts(SyncResolutionDecision.ApplyIncoming);

                var keepLocBtn = new Button { Text = Loc.Get("Merge.AllKeepLocal"), AutoSize = true, Margin = new Padding(0, 1, 0, 1) };
                UiTheme.StyleActionButton(keepLocBtn);
                keepLocBtn.Click += (s, e) => ResolveAllConflicts(SyncResolutionDecision.KeepLocal);

                _filterBar.Controls.Add(useIncBtn);
                _filterBar.Controls.Add(keepLocBtn);
            }

            _filterBar.ResumeLayout(true);
        }

        private void AddFilterPill(SyncItemActionKind? kind, string text)
        {
            var active = _kindFilter == kind;
            var btn = new Button
            {
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Font = active ? UiTheme.SmallBoldFont : UiTheme.SmallFont,
                BackColor = active ? UiTheme.BrandSoft : UiTheme.SurfaceAlt,
                ForeColor = active ? UiTheme.BrandDark : UiTheme.Ink2,
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(0, 1, 4, 1),
                Text = text,
                UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = active ? UiTheme.Brand : UiTheme.LineStrong;
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (s, e) =>
            {
                _kindFilter = kind;
                RefreshFilterBar();
                RefreshGridRows();
            };
            _filterBar.Controls.Add(btn);
        }

        private void RefreshGridRows()
        {
            _visibleItems = _analysis.Items
                .Where(item => !_kindFilter.HasValue || item.Kind == _kindFilter.Value)
                .ToList();

            _itemsGrid.Rows.Clear();
            foreach (var item in _visibleItems)
            {
                var idx = _itemsGrid.Rows.Add(
                    item.Included,
                    item.PlannedAssignedDisplayId,
                    FormatKindText(item.Kind),
                    item.Title,
                    FormatDecisionText(item));
                var row = _itemsGrid.Rows[idx];
                row.Tag = item;
                if (item.Kind == SyncItemActionKind.Conflict)
                {
                    row.DefaultCellStyle.BackColor = UiTheme.WarnSoft;
                }
            }

            if (_itemsGrid.Rows.Count > 0)
            {
                _itemsGrid.Rows[0].Selected = true;
            }

            ShowSelectedInspector();
            UpdateFooterSummary();
        }

        private void ItemsGrid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0)
            {
                return;
            }

            var item = _itemsGrid.Rows[e.RowIndex].Tag as SyncAnalysisItem;
            if (item == null || item.Kind == SyncItemActionKind.Unchanged)
            {
                return;
            }

            item.Included = !item.Included;
            if (item.Kind == SyncItemActionKind.DeletedTombstone)
            {
                item.Decision = item.Included ? SyncResolutionDecision.DeleteLocal : SyncResolutionDecision.Skip;
            }

            _itemsGrid.Rows[e.RowIndex].Cells[0].Value = item.Included;
            _itemsGrid.Rows[e.RowIndex].Cells[4].Value = FormatDecisionText(item);
            UpdateFooterSummary();
        }

        private void ShowSelectedInspector()
        {
            _selectedItem = _itemsGrid.SelectedRows.Count > 0
                ? _itemsGrid.SelectedRows[0].Tag as SyncAnalysisItem
                : (_visibleItems.Count > 0 ? _visibleItems[0] : null);

            _diffGrid.Rows.Clear();
            if (_selectedItem == null)
            {
                _inspectorTitleLabel.Text = string.Empty;
                _conflictDecisionPanel.Visible = false;
                _appendNoteLabel.Text = string.Empty;
                return;
            }

            _inspectorTitleLabel.Text = _selectedItem.PlannedAssignedDisplayId + " · " + _selectedItem.Title;
            var tombstone = _selectedItem.Kind == SyncItemActionKind.DeletedTombstone;
            _conflictDecisionPanel.Visible = _selectedItem.Kind == SyncItemActionKind.Conflict ||
                (tombstone && _selectedItem.LocalIssue != null);

            if (_conflictDecisionPanel.Visible)
            {
                _suppressRadioEvents = true;
                try
                {
                    _useIncomingRadio.Text = Loc.Get(tombstone ? "Merge.DecisionDelete" : "Merge.DecisionIncoming");
                    _commentsOnlyRadio.Visible = !tombstone;
                    _useIncomingRadio.Checked = _selectedItem.Included &&
                        (_selectedItem.Decision == SyncResolutionDecision.ApplyIncoming || _selectedItem.Decision == SyncResolutionDecision.DeleteLocal);
                    _keepLocalRadio.Checked = _selectedItem.Included && _selectedItem.Decision == SyncResolutionDecision.KeepLocal;
                    _commentsOnlyRadio.Checked = _selectedItem.Decision == SyncResolutionDecision.MergeCommentsOnly;
                }
                finally
                {
                    _suppressRadioEvents = false;
                }
            }

            if (_selectedItem.FieldDiffs != null && _selectedItem.FieldDiffs.Count > 0)
            {
                foreach (var diff in _selectedItem.FieldDiffs)
                {
                    if (!diff.IsDifferent && _selectedItem.Kind != SyncItemActionKind.Conflict)
                    {
                        continue;
                    }

                    var rowIdx = _diffGrid.Rows.Add(diff.FieldLabel, diff.LocalValue, diff.IncomingValue);
                    if (diff.IsDifferent)
                    {
                        _diffGrid.Rows[rowIdx].Cells[1].Style.BackColor = Color.FromArgb(0xFE, 0xF9, 0xC3);
                        _diffGrid.Rows[rowIdx].Cells[2].Style.BackColor = Color.FromArgb(0xE0, 0xF2, 0xFE);
                    }
                }
            }
            else if (_selectedItem.IncomingRecord?.Issue != null)
            {
                var inc = _selectedItem.IncomingRecord.Issue;
                _diffGrid.Rows.Add(Loc.Get("Grid.Status"), "-", IssueStatusDisplay.GetDisplayName(inc.Status));
                _diffGrid.Rows.Add(Loc.Get("Grid.Priority"), "-", Loc.Priority(inc.Priority));
                _diffGrid.Rows.Add(Loc.Get("Grid.Assignee"), "-", inc.Assignee);
                _diffGrid.Rows.Add(Loc.Get("Grid.DueDate"), "-", inc.DueDate?.ToString("yyyy-MM-dd") ?? "-");
                if (!string.IsNullOrWhiteSpace(inc.Level))
                {
                    _diffGrid.Rows.Add(Loc.Get("Detail.Level"), "-", inc.Level);
                }
                if (!string.IsNullOrWhiteSpace(inc.Location))
                {
                    _diffGrid.Rows.Add(Loc.Get("Detail.Location"), "-", inc.Location);
                }
                if (!string.IsNullOrWhiteSpace(inc.RootCause))
                {
                    _diffGrid.Rows.Add(Loc.Get("Detail.RootCause"), "-", Loc.RootCausePresetLabel(inc.RootCause));
                }
                if (inc.ElementRefs != null && inc.ElementRefs.Count > 0)
                {
                    _diffGrid.Rows.Add("Revit Elements", "-", SpatialMetadataSerializer.FormatElementRefsSummary(inc.ElementRefs));
                }
                if (inc.CameraPose != null)
                {
                    _diffGrid.Rows.Add("3D Camera", "-", "Updated");
                }
                if (!string.IsNullOrWhiteSpace(inc.CreatedBy))
                {
                    _diffGrid.Rows.Add(Loc.Text("Created by", "สร้างโดย"), "-", inc.CreatedBy);
                }
            }

            _appendNoteLabel.Text = Loc.Format(
                "Merge.AppendNote",
                _selectedItem.NewCommentsCount,
                _selectedItem.NewImagesCount,
                _selectedItem.NewAttachmentsCount);
        }

        private void DecisionRadio_CheckedChanged(object sender, EventArgs e)
        {
            if (_suppressRadioEvents || _selectedItem == null)
            {
                return;
            }

            if (!(sender is RadioButton radio) || !radio.Checked)
                return;
            if (_useIncomingRadio.Checked) _selectedItem.Decision = _selectedItem.Tombstone == null
                ? SyncResolutionDecision.ApplyIncoming : SyncResolutionDecision.DeleteLocal;
            else if (_keepLocalRadio.Checked) _selectedItem.Decision = SyncResolutionDecision.KeepLocal;
            else if (_commentsOnlyRadio.Checked) _selectedItem.Decision = SyncResolutionDecision.MergeCommentsOnly;

            _selectedItem.Included = true;
            foreach (DataGridViewRow row in _itemsGrid.Rows)
            {
                if (ReferenceEquals(row.Tag, _selectedItem))
                {
                    row.Cells[0].Value = true;
                    row.Cells[4].Value = FormatDecisionText(_selectedItem);
                    break;
                }
            }
            UpdateFooterSummary();
        }

        private void ResolveAllConflicts(SyncResolutionDecision decision)
        {
            foreach (var item in _analysis.Items)
            {
                if (item.Kind == SyncItemActionKind.Conflict)
                {
                    item.Included = true;
                    item.Decision = decision;
                }
            }

            RefreshGridRows();
        }

        private void UpdateFooterSummary()
        {
            var inc = _analysis.Items.Where(i => i.Included && i.Decision != SyncResolutionDecision.Skip).ToList();
            var addC = inc.Count(i => i.Kind == SyncItemActionKind.NewIssue);
            var updC = inc.Count(i => i.Kind == SyncItemActionKind.FastForwardUpdate || i.Kind == SyncItemActionKind.Conflict);
            var delC = inc.Count(i => i.Kind == SyncItemActionKind.DeletedTombstone && i.Decision == SyncResolutionDecision.DeleteLocal);
            _footerSummaryLabel.Text = Loc.Format("Merge.CompletedNotice", addC, updC, delC);
            _applyButton.Enabled = inc.Count > 0;
        }

        private static string FormatKindText(SyncItemActionKind kind)
        {
            switch (kind)
            {
                case SyncItemActionKind.NewIssue: return Loc.Get("Merge.KindNew");
                case SyncItemActionKind.FastForwardUpdate: return Loc.Get("Merge.KindUpdated");
                case SyncItemActionKind.Conflict: return Loc.Get("Merge.KindConflict");
                case SyncItemActionKind.DeletedTombstone: return Loc.Get("Merge.KindDeleted");
                default: return Loc.Get("Merge.KindUnchanged");
            }
        }

        private static string FormatDecisionText(SyncAnalysisItem item)
        {
            if (!item.Included || item.Decision == SyncResolutionDecision.Skip)
            {
                return Loc.Get("Merge.DecisionSkip");
            }

            if (item.Kind == SyncItemActionKind.NewIssue)
            {
                return Loc.Format("Merge.DecisionAdd", item.PlannedAssignedDisplayId);
            }

            if (item.Kind == SyncItemActionKind.DeletedTombstone)
            {
                return Loc.Get(item.Decision == SyncResolutionDecision.KeepLocal ? "Merge.DecisionLocal" : "Merge.DecisionDelete");
            }

            switch (item.Decision)
            {
                case SyncResolutionDecision.KeepLocal: return Loc.Get("Merge.DecisionLocal");
                case SyncResolutionDecision.MergeCommentsOnly: return Loc.Get("Merge.DecisionCommentsOnly");
                default: return Loc.Get("Merge.DecisionIncoming");
            }
        }

        private void ApplyButton_Click(object sender, EventArgs e)
        {
            try
            {
                _checkDocument?.Invoke();
                MergeResult = _syncService.ApplyMerge(_analysis);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
