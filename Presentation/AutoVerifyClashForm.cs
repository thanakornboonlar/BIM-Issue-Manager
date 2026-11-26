using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Batch verification and close dialog for open Clash issues whose linked
    /// Navisworks ClashResult has become Resolved or Approved after a model update.
    /// </summary>
    internal sealed class AutoVerifyClashForm : Form
    {
        private sealed class CandidateRow
        {
            public CandidateRow(AutoVerifyClashCandidate candidate)
            {
                Candidate = candidate;
            }

            public AutoVerifyClashCandidate Candidate { get; }

            public bool Selected
            {
                get => Candidate.IsSelected;
                set => Candidate.IsSelected = Candidate.CanCurrentUserClose && value;
            }

            public string IssueDisplayId => Candidate.IssueDisplayId;
            public string Title => Candidate.Title;
            public string Assignee => Candidate.Assignee ?? string.Empty;
            public string ClashStatusText => Candidate.ClashStatus.ToString();
            public string CurrentStatusText => IssueStatusDisplay.GetDisplayName(Candidate.Issue.Status);
            public string PhotoStatusText => Candidate.HasVerificationPhoto
                ? Loc.Format("AutoVerify.PhotoVerified", Candidate.ImageCount)
                : Loc.Get("AutoVerify.PhotoMissing");
            public string PermissionText => Candidate.CanCurrentUserClose
                ? Loc.Get("AutoVerify.PermAllowed")
                : Loc.Get("AutoVerify.PermLocked");
        }

        private readonly IssueDatabase _database;
        private readonly IssueImageService _imageService;
        private readonly List<AutoVerifyClashCandidate> _candidates;
        private readonly BindingList<CandidateRow> _rows = new BindingList<CandidateRow>();

        private Label _titleLabel;
        private Label _subtitleLabel;
        private CheckBox _onlyVerifiedPhotoCheck;
        private Button _selectVerifiedButton;
        private Button _selectAllowedButton;
        private Button _selectNoneButton;
        private Label _doubleClickHintLabel;
        private DataGridView _grid;
        private CheckBox _addCommentCheck;
        private TextBox _commentTextBox;
        private Label _readOnlyNoteLabel;
        private Button _cancelButton;
        private Button _closeSelectedButton;

        public int ClosedCount { get; private set; }
        public List<Issue> ClosedIssues { get; } = new List<Issue>();

        public AutoVerifyClashForm(
            IssueDatabase database,
            IssueImageService imageService,
            IList<AutoVerifyClashCandidate> candidates)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
            _candidates = (candidates ?? Array.Empty<AutoVerifyClashCandidate>()).ToList();

            foreach (var candidate in _candidates)
            {
                _rows.Add(new CandidateRow(candidate));
            }

            Text = Loc.Get("AutoVerify.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(820, 500);
            Size = new Size(920, 580);
            BackColor = UiTheme.Canvas;
            Font = UiTheme.BodyFont;

            BuildLayout();
            UpdateActionButtons();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Canvas,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Header
            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 10),
                Margin = new Padding(0)
            };
            headerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, headerPanel.Height - 1, headerPanel.Width, headerPanel.Height - 1);
                }
            };

            var headerStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            headerStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            _titleLabel = new Label
            {
                Text = Loc.Get("AutoVerify.WindowTitle"),
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 2)
            };
            _subtitleLabel = new Label
            {
                Text = Loc.Get("AutoVerify.Subtitle"),
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6)
            };
            _onlyVerifiedPhotoCheck = new CheckBox
            {
                Text = Loc.Get("AutoVerify.OnlyVerifiedPhoto"),
                Checked = true,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0)
            };
            _onlyVerifiedPhotoCheck.CheckedChanged += OnlyVerifiedPhotoCheck_CheckedChanged;

            headerStack.Controls.Add(_titleLabel, 0, 0);
            headerStack.Controls.Add(_subtitleLabel, 0, 1);
            headerStack.Controls.Add(_onlyVerifiedPhotoCheck, 0, 2);
            headerPanel.Controls.Add(headerStack);
            root.Controls.Add(headerPanel, 0, 0);

            // Action strip
            var strip = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(14, 6, 14, 6),
                Margin = new Padding(0)
            };
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            strip.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, strip.Height - 1, strip.Width, strip.Height - 1);
                }
            };

            var leftActions = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            _selectVerifiedButton = CreateStripButton(Loc.Get("AutoVerify.SelectVerified"), (s, e) => ApplySelectionPreset(onlyVerifiedPhoto: true, selectAllAllowed: false));
            _selectAllowedButton = CreateStripButton(Loc.Get("AutoVerify.SelectAllowed"), (s, e) => ApplySelectionPreset(onlyVerifiedPhoto: false, selectAllAllowed: true));
            _selectNoneButton = CreateStripButton(Loc.Get("AutoVerify.SelectNone"), (s, e) => ApplySelectionPreset(onlyVerifiedPhoto: false, selectAllAllowed: false));
            leftActions.Controls.Add(_selectVerifiedButton);
            leftActions.Controls.Add(_selectAllowedButton);
            leftActions.Controls.Add(_selectNoneButton);

            _doubleClickHintLabel = new Label
            {
                Text = Loc.Text(
                    "Double-click a row to compare Before / After images",
                    "ดับเบิลคลิกแถวเพื่อเปรียบเทียบภาพ ก่อน / หลัง"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Margin = new Padding(8, 0, 0, 0)
            };

            strip.Controls.Add(leftActions, 0, 0);
            strip.Controls.Add(_doubleClickHintLabel, 1, 0);
            root.Controls.Add(strip, 0, 1);

            // Grid
            var gridContainer = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 10, 12, 10),
                BackColor = UiTheme.Canvas
            };

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                MultiSelect = false,
                RowHeadersVisible = false,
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
            _grid.DefaultCellStyle.BackColor = UiTheme.Surface;
            _grid.DefaultCellStyle.ForeColor = UiTheme.Ink;
            _grid.DefaultCellStyle.SelectionBackColor = UiTheme.BrandSoft;
            _grid.DefaultCellStyle.SelectionForeColor = UiTheme.Ink;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.RowAlternate;

            var colSelected = new DataGridViewCheckBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.Selected),
                HeaderText = string.Empty,
                Width = 34,
                Resizable = DataGridViewTriState.False,
                ReadOnly = false
            };
            var colId = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.IssueDisplayId),
                HeaderText = Loc.Get("Grid.Id"),
                Width = 90,
                ReadOnly = true
            };
            var colTitle = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.Title),
                HeaderText = Loc.Get("Grid.Title"),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = 180,
                ReadOnly = true
            };
            var colAssignee = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.Assignee),
                HeaderText = Loc.Get("Grid.Assignee"),
                Width = 115,
                ReadOnly = true
            };
            var colClash = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.ClashStatusText),
                HeaderText = Loc.Get("AutoVerify.ColClash"),
                Width = 105,
                ReadOnly = true
            };
            var colStatus = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.CurrentStatusText),
                HeaderText = Loc.Get("AutoVerify.ColCurrentStatus"),
                Width = 105,
                ReadOnly = true
            };
            var colPhoto = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.PhotoStatusText),
                HeaderText = Loc.Get("AutoVerify.ColPhoto"),
                Width = 135,
                ReadOnly = true
            };
            var colPerm = new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(CandidateRow.PermissionText),
                HeaderText = Loc.Get("AutoVerify.ColPermission"),
                Width = 130,
                ReadOnly = true
            };

            _grid.Columns.AddRange(colSelected, colId, colTitle, colAssignee, colClash, colStatus, colPhoto, colPerm);
            _grid.CurrentCellDirtyStateChanged += Grid_CurrentCellDirtyStateChanged;
            _grid.CellValueChanged += (s, e) => UpdateActionButtons();
            _grid.CellFormatting += Grid_CellFormatting;
            _grid.CellBeginEdit += Grid_CellBeginEdit;
            _grid.CellDoubleClick += Grid_CellDoubleClick;

            gridContainer.Controls.Add(_grid);
            root.Controls.Add(gridContainer, 0, 2);

            // Footer
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 12)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            var footerTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _addCommentCheck = new CheckBox
            {
                Text = Loc.Get("AutoVerify.AddCommentCheck"),
                Checked = true,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 4)
            };
            _commentTextBox = new TextBox
            {
                Text = Loc.Get("AutoVerify.DefaultComment"),
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 0, 12, 0)
            };
            _addCommentCheck.CheckedChanged += (s, e) =>
            {
                _commentTextBox.Enabled = _addCommentCheck.Checked;
            };

            _readOnlyNoteLabel = new Label
            {
                Text = _database.IsReadOnly
                    ? Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason)
                    : string.Empty,
                Visible = _database.IsReadOnly,
                ForeColor = UiTheme.Danger,
                Font = UiTheme.SmallBoldFont,
                AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Bottom
            };

            var commentCol = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 10, 0)
            };
            commentCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            commentCol.Controls.Add(_addCommentCheck, 0, 0);
            commentCol.Controls.Add(_commentTextBox, 0, 1);

            var buttonsFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
                Margin = new Padding(0)
            };

            _closeSelectedButton = new Button
            {
                AutoSize = true,
                MinimumSize = new Size(135, 30),
                Margin = new Padding(0)
            };
            UiTheme.StylePrimaryButton(_closeSelectedButton);
            _closeSelectedButton.Click += CloseSelectedButton_Click;

            _cancelButton = new Button
            {
                Text = Loc.Get("Action.Cancel"),
                AutoSize = true,
                MinimumSize = new Size(82, 30),
                Margin = new Padding(8, 0, 0, 0),
                DialogResult = DialogResult.Cancel
            };
            UiTheme.StyleActionButton(_cancelButton);

            buttonsFlow.Controls.Add(_closeSelectedButton);
            buttonsFlow.Controls.Add(_cancelButton);

            footerTable.Controls.Add(commentCol, 0, 0);
            footerTable.Controls.Add(buttonsFlow, 1, 0);
            footerTable.SetRowSpan(buttonsFlow, 2);
            footerTable.Controls.Add(_readOnlyNoteLabel, 0, 1);
            footer.Controls.Add(footerTable);
            root.Controls.Add(footer, 0, 3);

            Controls.Add(root);
            CancelButton = _cancelButton;
        }

        private static Button CreateStripButton(string text, EventHandler onClick)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 0, 6, 0),
                Padding = new Padding(8, 0, 8, 0)
            };
            UiTheme.StyleActionButton(button);
            button.Font = UiTheme.SmallFont;
            button.Click += onClick;
            return button;
        }

        private void OnlyVerifiedPhotoCheck_CheckedChanged(object sender, EventArgs e)
        {
            ApplySelectionPreset(_onlyVerifiedPhotoCheck.Checked, !_onlyVerifiedPhotoCheck.Checked);
        }

        private void ApplySelectionPreset(bool onlyVerifiedPhoto, bool selectAllAllowed)
        {
            foreach (var row in _rows)
            {
                if (!row.Candidate.CanCurrentUserClose)
                {
                    row.Selected = false;
                }
                else if (onlyVerifiedPhoto)
                {
                    row.Selected = row.Candidate.HasVerificationPhoto;
                }
                else
                {
                    row.Selected = selectAllAllowed;
                }
            }

            _grid.Invalidate();
            UpdateActionButtons();
        }

        private void Grid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell != null && _grid.CurrentCell.ColumnIndex == 0)
            {
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        private void Grid_CellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count || e.ColumnIndex != 0)
            {
                e.Cancel = true;
                return;
            }

            if (!_rows[e.RowIndex].Candidate.CanCurrentUserClose || _database.IsReadOnly)
            {
                e.Cancel = true;
            }
        }

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count)
            {
                return;
            }

            var candidate = _rows[e.RowIndex].Candidate;
            var colName = _grid.Columns[e.ColumnIndex].DataPropertyName;

            if (!candidate.CanCurrentUserClose)
            {
                e.CellStyle.ForeColor = UiTheme.Ink3;
                if (colName == nameof(CandidateRow.PermissionText))
                {
                    e.CellStyle.BackColor = UiTheme.WarnSoft;
                    e.CellStyle.ForeColor = UiTheme.Warn;
                }
                return;
            }

            if (colName == nameof(CandidateRow.ClashStatusText))
            {
                e.CellStyle.BackColor = UiTheme.SuccessSoft;
                e.CellStyle.ForeColor = UiTheme.Success;
                e.CellStyle.Font = UiTheme.SmallBoldFont;
            }
            else if (colName == nameof(CandidateRow.PhotoStatusText))
            {
                if (candidate.HasVerificationPhoto)
                {
                    e.CellStyle.BackColor = UiTheme.SuccessSoft;
                    e.CellStyle.ForeColor = UiTheme.Success;
                    e.CellStyle.Font = UiTheme.SmallBoldFont;
                }
                else
                {
                    e.CellStyle.ForeColor = UiTheme.Ink3;
                }
            }
        }

        private void Grid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count)
            {
                return;
            }

            var issue = _rows[e.RowIndex].Candidate.Issue;
            var images = _imageService.GetIssueImages(issue.Id);
            if (images.Count >= 2)
            {
                using (var compareDialog = new BeforeAfterImageCompareForm(issue, images, _imageService, canApproveAndClose: false))
                {
                    compareDialog.ShowDialog(this);
                }
            }
            else
            {
                using (var gallery = new IssueImagesForm(
                    issue,
                    string.Empty,
                    _imageService,
                    viewOnly: true,
                    canSwitchToManage: false,
                    canApproveAndClose: false))
                {
                    gallery.ShowDialog(this);
                }
            }
        }

        private void UpdateActionButtons()
        {
            var selectedCount = _rows.Count(r => r.Selected && r.Candidate.CanCurrentUserClose);
            _closeSelectedButton.Text = Loc.Format("AutoVerify.CloseSelected", selectedCount);
            _closeSelectedButton.Enabled = selectedCount > 0 && !_database.IsReadOnly;
        }

        private void CloseSelectedButton_Click(object sender, EventArgs e)
        {
            if (_database.IsReadOnly)
            {
                MessageBox.Show(
                    this,
                    Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var targets = _rows
                .Where(r => r.Selected && r.Candidate.CanCurrentUserClose && r.Candidate.Issue.Status != IssueStatus.Closed)
                .Select(r => r.Candidate.Issue)
                .ToList();
            if (targets.Count == 0)
            {
                return;
            }

            var commentText = _addCommentCheck.Checked ? (_commentTextBox.Text ?? string.Empty).Trim() : string.Empty;
            var actor = Loc.ResolveActorName();
            var now = DateTime.UtcNow;

            ClosedIssues.Clear();
            using (_database.BeginWrite())
            {
                foreach (var issue in targets)
                {
                    var updated = new Issue(
                        issue.Id,
                        issue.Title,
                        issue.Description,
                        IssueStatus.Closed,
                        issue.Priority,
                        issue.Assignee,
                        issue.CreatedAtUtc,
                        now,
                        issue.SourceType,
                        issue.SourceReference,
                        issue.ViewpointReference,
                        issue.DueDate,
                        issue.Level,
                        issue.Location,
                        issue.IssueNumber,
                        issue.RootCause,
                        issue.PinX,
                        issue.PinY,
                        issue.PinZ,
                        issue.IssueType,
                        issue.IssueSubtype,
                        issue.StartDate,
                        issue.IsPublished,
                        issue.Watchers,
                        issue.CustomFieldValues,
                        issue.CoordinateMode,
                        issue.PinMetersX,
                        issue.PinMetersY,
                        issue.PinMetersZ,
                        issue.CameraPose,
                        issue.ElementRefs);
                    _database.Update(updated);
                    if (commentText.Length > 0)
                    {
                        _database.AddComment(issue.Id, commentText, actor);
                    }
                    ClosedIssues.Add(updated);
                }
            }

            ClosedCount = ClosedIssues.Count;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
