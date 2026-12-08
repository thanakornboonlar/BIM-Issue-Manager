using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private enum FilterKind
        {
            Status,
            Priority,
            Assignee,
            Due,
            Source,
            Type,
            RootCause,
            Visibility,
            Watchers
        }

        private enum DetailActionKind
        {
            Highlight,
            Isolate,
            Pin,
            Attachments
        }

        private enum BatchActionKind
        {
            Edit,
            Publish,
            Report,
            Delete,
            Clear
        }

        private sealed class SavedViewOverflowEntry
        {
            public Control Control { get; set; }
            public string BuiltInKey { get; set; }
            public SavedFilterView CustomView { get; set; }
            public string DisplayText { get; set; }
            public bool IsActive { get; set; }
        }

        private Button _accountButton;
        private Button _languageToggleButton;
        private Control _newIssueGroup;
        private FlowLayoutPanel _toolbarLeftFlow;
        private Control _toolbarSeparator;
        private Button _toolbarMoreButton;
        private ContextMenuStrip _toolbarMoreMenu;
        private readonly List<string> _hiddenToolbarKeys = new List<string>();
        private FlowLayoutPanel _savedViewsFlow;
        private Button _savedViewsMoreButton;
        private Button _saveViewButton;
        private ContextMenuStrip _savedViewsMoreMenu;
        private readonly List<SavedViewOverflowEntry> _savedViewItems = new List<SavedViewOverflowEntry>();
        private readonly List<SavedViewOverflowEntry> _hiddenSavedViewItems = new List<SavedViewOverflowEntry>();
        private readonly List<FilterKind> _hiddenFilterKinds = new List<FilterKind>();
        private Control _setPinGroup;
        private Button _detailsMoreButton;
        private ContextMenuStrip _detailsMoreMenu;
        private readonly List<DetailActionKind> _hiddenDetailActions = new List<DetailActionKind>();
        private FlowLayoutPanel _batchActionFlow;
        private Button _batchMoreButton;
        private ContextMenuStrip _batchMoreMenu;
        private readonly List<BatchActionKind> _hiddenBatchActions = new List<BatchActionKind>();
        private bool _isCompactSearchRow;
        private Label _levelCaptionLabel;
        private Label _locationCaptionLabel;
        private Label _assigneeCaptionLabel;
        private Label _dueDateCaptionLabel;
        private Label _createdCaptionLabel;
        private Label _updatedCaptionLabel;
        private Label _sourceCaptionLabel;
        private Label _rootCauseCaptionLabel;
        private Label _typeCaptionLabel;
        private Label _startDateCaptionLabel;
        private Label _watchersCaptionLabel;
        private Label _customFieldsCaptionLabel;
        private Label _revitElementsCaptionLabel;
        private Label _descriptionCaptionLabel;

        private static string GetLanguageToggleButtonText()
        {
            return Loc.ShortLanguageCode;
        }

        private void UpdateCueBanners()
        {
            if (_searchTextBox != null && _searchTextBox.IsHandleCreated)
            {
                SendMessage(
                    _searchTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Get("Filter.SearchPlaceholder"));
            }

            if (_commentInputTextBox != null && _commentInputTextBox.IsHandleCreated)
            {
                SendMessage(
                    _commentInputTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Get("Detail.CommentPlaceholder"));
            }
        }

        private void BuildLayout()
        {
            var header = CreateHeaderBar();
            var toolbar = CreateToolbarBar();
            var savedViewsBar = CreateSavedViewsBar();
            var filterBar = CreateFilterBar();
            var batchBar = CreateBatchActionBar();

            _splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Size = new Size(1080, 620),
                Panel1MinSize = 80,
                Panel2MinSize = 100,
                SplitterDistance = 270,
                BackColor = UiTheme.Line
            };
            _splitContainer.Panel1.BackColor = UiTheme.Surface;
            _splitContainer.Panel2.BackColor = UiTheme.Surface;
            _splitContainer.Panel1.Controls.Add(_issuesGrid);
            _splitContainer.Panel1.Controls.Add(_issueCardList);
            _splitContainer.Panel1.Controls.Add(CreateNwfSaveBanner());
            _splitContainer.Panel1.Controls.Add(CreateAutoVerifyBanner());
            _splitContainer.Panel2.Controls.Add(CreateDetailsPanel());

            var statusStrip = new StatusStrip
            {
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink2,
                SizingGrip = false
            };
            statusStrip.Items.Add(_countLabel);
            _statusInfoLabel = new ToolStripStatusLabel
            {
                ForeColor = UiTheme.Ink2,
                Text = Localization.Loc.Get("Status.Ready")
            };
            statusStrip.Items.Add(_statusInfoLabel);
            _statusSyncLabel = new ToolStripStatusLabel
            {
                Visible = false,
                IsLink = true,
                LinkColor = UiTheme.Success,
                ActiveLinkColor = UiTheme.BrandDark,
                ForeColor = UiTheme.Success,
                Margin = new Padding(6, 0, 6, 0)
            };
            _statusSyncLabel.Click += StatusSyncLabel_Click;
            _statusSyncLabel.MouseEnter += (sender, args) => ShowSyncStatusBadgeToolTip();
            _statusSyncLabel.MouseLeave += (sender, args) => HideSyncStatusBadgeToolTip();
            statusStrip.Items.Add(_statusSyncLabel);
            // R3: Cloud Sync conflict badge (visible only while retained Cloud conflict packages exist).
            _statusCloudConflictLabel = new ToolStripStatusLabel
            {
                Visible = false,
                IsLink = true,
                LinkColor = UiTheme.Warn,
                ActiveLinkColor = UiTheme.BrandDark,
                ForeColor = UiTheme.Warn,
                Margin = new Padding(6, 0, 6, 0)
            };
            _statusCloudConflictLabel.Click += (sender, args) => ResolveNextCloudConflict();
            _statusCloudConflictLabel.MouseEnter += (sender, args) => ShowCloudConflictBadgeToolTip();
            _statusCloudConflictLabel.MouseLeave += (sender, args) => HideCloudConflictBadgeToolTip();
            statusStrip.Items.Add(_statusCloudConflictLabel);
            _statusStorageLabel = new ToolStripStatusLabel
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = UiTheme.Ink3,
                Text = Localization.Loc.Get("Header.StorageBadge")
            };
            statusStrip.Items.Add(_statusStorageLabel);
            _statusNwfLabel = new ToolStripStatusLabel
            {
                Visible = false,
                IsLink = true,
                LinkColor = UiTheme.Warn,
                ActiveLinkColor = UiTheme.BrandDark,
                ForeColor = UiTheme.Warn,
                Margin = new Padding(8, 0, 2, 0)
            };
            _statusNwfLabel.Click += (sender, args) => OnStatusNwfLabelClick();
            statusStrip.Items.Add(_statusNwfLabel);
            _statusNwfPauseLabel = new ToolStripStatusLabel
            {
                Visible = false,
                IsLink = true,
                LinkColor = UiTheme.BrandDark,
                ActiveLinkColor = UiTheme.Brand,
                ForeColor = UiTheme.BrandDark,
                Margin = new Padding(4, 0, 4, 0)
            };
            _statusNwfPauseLabel.Click += (sender, args) => ToggleNwfAutoSavePause();
            statusStrip.Items.Add(_statusNwfPauseLabel);

            Controls.Add(_splitContainer);
            Controls.Add(batchBar);
            Controls.Add(filterBar);
            Controls.Add(savedViewsBar);
            Controls.Add(toolbar);
            Controls.Add(header);
            Controls.Add(statusStrip);

            _issuesGrid.SelectionChanged += (sender, args) =>
            {
                if (!_suppressSelectionUpdates)
                {
                    MarkIssueReadFromUserSelection();
                    ShowSelectedIssue();
                }
            };
            _issueCardList.SelectedIndexChanged += (sender, args) =>
            {
                if (!_suppressSelectionUpdates)
                {
                    MarkIssueReadFromUserSelection();
                    ShowSelectedIssue();
                }
            };
            _bindingSource.CurrentChanged += (sender, args) =>
            {
                if (!_suppressSelectionUpdates)
                {
                    ShowSelectedIssue();
                }
            };
            SizeChanged += (sender, args) => UpdateResponsiveLayout();
            _splitContainer.SizeChanged += (sender, args) => UpdateSplitContainerBounds();
            RefreshSavedViewsBar();
            UpdateResponsiveLayout();
        }

        private Control CreateHeaderBar()
        {
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(8, 2, 8, 2)
            };
            header.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                header.ClientSize);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                BackColor = UiTheme.SurfaceAlt
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _modelLabel = new Label
            {
                AutoSize = true,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0),
                Text = _modelDisplayName ?? Localization.Loc.Get("Header.NoDocument")
            };

            _headerStorageBadge = new Label
            {
                AutoSize = true,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleRight,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(6, 1, 6, 1),
                Margin = new Padding(0, 6, 8, 2),
                Text = Localization.Loc.Get("Storage.BadgeLocal")
            };

            if (_activityBellButton != null)
            {
                _activityBellButton.Margin = new Padding(0, 0, 6, 0);
            }

            _accountButton = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(56, 24),
                MaximumSize = new Size(170, 24),
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false,
                Margin = new Padding(0, 3, 6, 3),
                Padding = new Padding(8, 1, 8, 1),
                Text = Loc.Get("Auth.HeaderSignInPill")
            };
            _accountButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            _accountButton.FlatAppearance.BorderSize = 1;
            _accountButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _accountButton.Click += (sender, args) => OpenDesktopSignInDialog();

            _languageToggleButton = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(34, 24),
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Brand,
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false,
                Margin = new Padding(0, 3, 0, 3),
                Padding = new Padding(7, 1, 7, 1),
                Text = GetLanguageToggleButtonText()
            };
            _languageToggleButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            _languageToggleButton.FlatAppearance.BorderSize = 1;
            _languageToggleButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _languageToggleButton.Click += (sender, args) => Loc.ToggleLanguage(true);

            var headerRightPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            headerRightPanel.Controls.Add(_headerStorageBadge);
            if (_activityBellButton != null)
            {
                headerRightPanel.Controls.Add(_activityBellButton);
            }
            headerRightPanel.Controls.Add(_accountButton);
            headerRightPanel.Controls.Add(_languageToggleButton);

            layout.Controls.Add(_modelLabel, 0, 0);
            layout.Controls.Add(headerRightPanel, 1, 0);
            header.Controls.Add(layout);
            return header;
        }

        private Control CreateToolbarBar()
        {
            _toolbarBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(6, 4, 6, 4),
                Margin = new Padding(0)
            };
            _toolbarBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _toolbarBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _toolbarBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _toolbarBar.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                _toolbarBar.ClientSize);

            _toolbarLeftFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0),
                WrapContents = false
            };

            _newIssueGroup = CreateSplitButtonPair(_newButton, _newDropdownButton, new Padding(0, 1, 3, 1));
            _importButton.Margin = new Padding(0, 1, 3, 1);
            _exportButton.Margin = new Padding(0, 1, 3, 1);
            _toolbarSeparator = CreateToolbarSeparator();
            _dashboardButton.Margin = new Padding(0, 1, 3, 1);
            _presentButton.Margin = new Padding(0, 1, 3, 1);
            _toolTip.SetToolTip(_presentButton, Loc.Get("Presenter.Tip"));

            _toolbarMoreButton = new Button
            {
                Text = Loc.Get("Filter.More"),
                AutoSize = true,
                Visible = false
            };
            UiTheme.StyleActionButton(_toolbarMoreButton);
            _toolbarMoreButton.Margin = new Padding(0, 1, 0, 1);
            _toolbarMoreButton.Click += ToolbarMoreButton_Click;
            _toolTip.SetToolTip(_toolbarMoreButton, Loc.Get("Tip.ToolbarMore"));

            _toolbarLeftFlow.Controls.Add(_newIssueGroup);
            _toolbarLeftFlow.Controls.Add(_importButton);
            _toolbarLeftFlow.Controls.Add(_exportButton);
            _toolbarLeftFlow.Controls.Add(_toolbarSeparator);
            _toolbarLeftFlow.Controls.Add(_dashboardButton);
            _toolbarLeftFlow.Controls.Add(_presentButton);
            _toolbarLeftFlow.Controls.Add(_toolbarMoreButton);

            _toolsButton.Margin = new Padding(4, 1, 0, 1);
            _toolsButton.Anchor = AnchorStyles.Right | AnchorStyles.Top;

            _toolbarBar.Controls.Add(_toolbarLeftFlow, 0, 0);
            _toolbarBar.Controls.Add(_toolsButton, 1, 0);
            return _toolbarBar;
        }

        private static Control CreateSplitButtonPair(
            Button primaryButton,
            Button dropdownButton,
            Padding margin)
        {
            var group = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = margin,
                Padding = new Padding(0),
                WrapContents = false
            };

            primaryButton.Margin = new Padding(0);
            dropdownButton.Margin = new Padding(1, 0, 0, 0);
            int targetHeight = Math.Max(26, primaryButton.PreferredSize.Height);
            dropdownButton.Height = targetHeight;

            group.Controls.Add(primaryButton);
            group.Controls.Add(dropdownButton);
            return group;
        }

        private Control CreateSavedViewsBar()
        {
            _savedViewsBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(6, 4, 6, 4)
            };
            _savedViewsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _savedViewsBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _savedViewsBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _savedViewsBar.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                _savedViewsBar.ClientSize);
            return _savedViewsBar;
        }

        private Control CreateBatchActionBar()
        {
            _batchActionBar = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.BrandSoft,
                Padding = new Padding(10, 6, 10, 6),
                Visible = false
            };
            _batchActionBar.Paint += (sender, args) =>
            {
                using (var pen = new Pen(Color.FromArgb(0xB6, 0xD4, 0xF2)))
                {
                    args.Graphics.DrawLine(
                        pen,
                        0,
                        _batchActionBar.ClientSize.Height - 1,
                        _batchActionBar.ClientSize.Width,
                        _batchActionBar.ClientSize.Height - 1);
                }
            };

            _batchActionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.BrandSoft,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _batchCountBadge = new Label
            {
                AutoSize = true,
                BackColor = UiTheme.Brand,
                ForeColor = Color.White,
                Font = UiTheme.EmphasizedFont,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(10, 0, 10, 0),
                MinimumSize = new Size(0, 28),
                MaximumSize = new Size(500, 28),
                Margin = new Padding(0, 1, 6, 1),
                UseMnemonic = false
            };

            _batchEditButton = new Button
            {
                Text = Localization.Loc.Get("Batch.Edit")
            };
            _batchEditButton.Click += BatchEditButton_Click;

            _batchPublishButton = new Button
            {
                Text = Localization.Loc.Get("Batch.PublishDrafts")
            };
            _batchPublishButton.Click += BatchPublishButton_Click;

            _batchReportButton = new Button
            {
                Text = Localization.Loc.Get("Batch.ReportSelected")
            };
            _batchReportButton.Click += (s, e) => OpenReportBuilderDialog(ReportScope.Selected);

            _batchDeleteButton = new Button
            {
                Text = Localization.Loc.Get("Batch.DeleteSelected")
            };
            _batchDeleteButton.Click += BatchDeleteButton_Click;

            _batchClearButton = new Button
            {
                Text = Localization.Loc.Get("Batch.Clear")
            };
            _batchClearButton.Click += (s, e) => ClearCheckedIssues();

            _batchMoreButton = new Button
            {
                Text = Localization.Loc.Get("Filter.More"),
                Visible = false
            };
            _batchMoreButton.Click += BatchMoreButton_Click;

            UiTheme.StylePrimaryButton(_batchEditButton);
            UiTheme.StyleActionButton(_batchPublishButton);
            UiTheme.StyleActionButton(_batchReportButton);
            UiTheme.StyleDangerButton(_batchDeleteButton);
            UiTheme.StyleActionButton(_batchClearButton);
            UiTheme.StyleActionButton(_batchMoreButton);

            StyleUniformBatchButton(_batchEditButton);
            StyleUniformBatchButton(_batchPublishButton);
            StyleUniformBatchButton(_batchReportButton);
            StyleUniformBatchButton(_batchDeleteButton);
            StyleUniformBatchButton(_batchClearButton);
            StyleUniformBatchButton(_batchMoreButton, rightMargin: 0);

            _batchActionFlow.Controls.Add(_batchCountBadge);
            _batchActionFlow.Controls.Add(_batchEditButton);
            _batchActionFlow.Controls.Add(_batchPublishButton);
            _batchActionFlow.Controls.Add(_batchReportButton);
            _batchActionFlow.Controls.Add(_batchDeleteButton);
            _batchActionFlow.Controls.Add(_batchClearButton);
            _batchActionFlow.Controls.Add(_batchMoreButton);
            _batchActionBar.Controls.Add(_batchActionFlow);
            return _batchActionBar;
        }

        private static void StyleUniformBatchButton(Button button, int height = 28, int rightMargin = 6)
        {
            if (button == null)
            {
                return;
            }

            button.UseMnemonic = false;
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.Padding = new Padding(8, 0, 8, 0);
            button.MinimumSize = new Size(44, height);
            button.MaximumSize = new Size(500, height);
            button.Height = height;
            button.Margin = new Padding(0, 1, rightMargin, 1);
        }

        private void UpdateBatchOverflowLayout(int availableWidth)
        {
            if (_batchActionBar == null || _batchActionFlow == null || _batchMoreButton == null || _batchCountBadge == null || availableWidth <= 0)
            {
                return;
            }

            var budget = Math.Max(100, availableWidth - _batchActionBar.Padding.Horizontal - 2);
            var ordered = new (BatchActionKind Kind, Button Button)[]
            {
                (BatchActionKind.Edit, _batchEditButton),
                (BatchActionKind.Publish, _batchPublishButton),
                (BatchActionKind.Report, _batchReportButton),
                (BatchActionKind.Delete, _batchDeleteButton),
                (BatchActionKind.Clear, _batchClearButton)
            };

            var badgeWidth = MeasureOverflowItemWidth(_batchCountBadge);
            var totalAll = badgeWidth;
            foreach (var item in ordered)
            {
                totalAll += MeasureOverflowItemWidth(item.Button);
            }

            _batchActionFlow.SuspendLayout();
            try
            {
                _hiddenBatchActions.Clear();
                _batchCountBadge.Visible = true;

                if (totalAll <= budget)
                {
                    foreach (var item in ordered)
                    {
                        if (item.Button != null) item.Button.Visible = true;
                    }
                    _batchMoreButton.Visible = false;
                    return;
                }

                _batchMoreButton.Text = Loc.Get("Filter.More");
                var moreWidth = MeasureOverflowItemWidth(_batchMoreButton);
                var used = badgeWidth;
                var overflowStarted = false;

                foreach (var item in ordered)
                {
                    var itemWidth = MeasureOverflowItemWidth(item.Button);
                    if (!overflowStarted && used + itemWidth + moreWidth <= budget)
                    {
                        if (item.Button != null) item.Button.Visible = true;
                        used += itemWidth;
                    }
                    else
                    {
                        overflowStarted = true;
                        if (item.Button != null) item.Button.Visible = false;
                        _hiddenBatchActions.Add(item.Kind);
                    }
                }

                _batchMoreButton.Visible = _hiddenBatchActions.Count > 0;
                _batchActionFlow.Controls.SetChildIndex(_batchMoreButton, _batchActionFlow.Controls.Count - 1);
            }
            finally
            {
                _batchActionFlow.ResumeLayout(true);
            }
        }

        private void BatchMoreButton_Click(object sender, EventArgs e)
        {
            if (_hiddenBatchActions.Count == 0 || _batchMoreButton == null)
            {
                return;
            }

            if (_batchMoreMenu != null && !_batchMoreMenu.IsDisposed && _batchMoreMenu.Visible)
            {
                _batchMoreMenu.Close();
                return;
            }

            DisposeBatchMoreMenu();
            _batchMoreMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont,
                ShowImageMargin = false
            };

            foreach (var kind in _hiddenBatchActions)
            {
                switch (kind)
                {
                    case BatchActionKind.Edit:
                    {
                        var item = new ToolStripMenuItem(_batchEditButton.Text)
                        {
                            Enabled = _batchEditButton != null && _batchEditButton.Enabled
                        };
                        item.Click += (s, args) => BatchEditButton_Click(this, EventArgs.Empty);
                        _batchMoreMenu.Items.Add(item);
                        break;
                    }
                    case BatchActionKind.Publish:
                    {
                        var item = new ToolStripMenuItem(_batchPublishButton.Text)
                        {
                            Enabled = _batchPublishButton != null && _batchPublishButton.Enabled
                        };
                        item.Click += (s, args) => BatchPublishButton_Click(this, EventArgs.Empty);
                        _batchMoreMenu.Items.Add(item);
                        break;
                    }
                    case BatchActionKind.Report:
                    {
                        var item = new ToolStripMenuItem(_batchReportButton.Text)
                        {
                            Enabled = _batchReportButton != null && _batchReportButton.Enabled
                        };
                        item.Click += (s, args) => OpenReportBuilderDialog(ReportScope.Selected);
                        _batchMoreMenu.Items.Add(item);
                        break;
                    }
                    case BatchActionKind.Delete:
                    {
                        var enabled = _batchDeleteButton != null && _batchDeleteButton.Enabled;
                        var item = new ToolStripMenuItem(_batchDeleteButton.Text)
                        {
                            Enabled = enabled,
                            ForeColor = enabled ? UiTheme.Danger : SystemColors.GrayText
                        };
                        item.Click += (s, args) => BatchDeleteButton_Click(this, EventArgs.Empty);
                        _batchMoreMenu.Items.Add(item);
                        break;
                    }
                    case BatchActionKind.Clear:
                    {
                        var item = new ToolStripMenuItem(_batchClearButton.Text)
                        {
                            Enabled = _batchClearButton != null && _batchClearButton.Enabled
                        };
                        item.Click += (s, args) => ClearCheckedIssues();
                        _batchMoreMenu.Items.Add(item);
                        break;
                    }
                }
            }

            _batchMoreMenu.Show(_batchMoreButton, new Point(0, _batchMoreButton.Height));
        }

        private void DisposeBatchMoreMenu()
        {
            if (_batchMoreMenu != null)
            {
                _batchMoreMenu.Dispose();
                _batchMoreMenu = null;
            }
        }

        private static Control CreateToolbarSeparator()
        {
            return new Panel
            {
                BackColor = UiTheme.Line,
                Height = 16,
                Margin = new Padding(2, 4, 2, 4),
                Width = 1
            };
        }

        private Control CreateFilterBar()
        {
            var contentTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0),
                Padding = new Padding(6, 4, 6, 4)
            };
            contentTable.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                contentTable.ClientSize);
            contentTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            contentTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            contentTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Row 0: Search input (flex full width) + View menu + Reset + Refresh button (height 26px)
            var searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4),
                Padding = new Padding(0),
                BackColor = Color.Transparent
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28F));
            searchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var searchBox = CreateSearchBox();
            searchBox.MinimumSize = new Size(80, 26);
            searchBox.Dock = DockStyle.Fill;
            searchBox.Margin = new Padding(0, 0, 4, 0);

            _viewMenuButton.Dock = DockStyle.Fill;
            _viewMenuButton.Margin = new Padding(0, 0, 3, 0);
            _viewMenuButton.Padding = new Padding(6, 0, 6, 0);

            _resetFiltersButton.Dock = DockStyle.Fill;
            _resetFiltersButton.Margin = new Padding(0, 0, 3, 0);
            _resetFiltersButton.Padding = new Padding(6, 0, 6, 0);

            _refreshButton.Dock = DockStyle.Fill;
            _refreshButton.Margin = new Padding(0);

            searchRow.Controls.Add(searchBox, 0, 0);
            searchRow.Controls.Add(_viewMenuButton, 1, 0);
            searchRow.Controls.Add(_resetFiltersButton, 2, 0);
            searchRow.Controls.Add(_refreshButton, 3, 0);

            // Row 1: Priority+ single-row filters (all 8 expand when space allows; overflow collapses into More)
            _filterOptionsRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _statusFilter.Margin = new Padding(0, 1, 3, 1);
            _priorityFilter.Margin = new Padding(0, 1, 3, 1);
            _assigneeFilter.Margin = new Padding(0, 1, 3, 1);
            _dueFilter.Margin = new Padding(0, 1, 3, 1);
            _sourceFilter.Margin = new Padding(0, 1, 3, 1);
            _typeFilter.Margin = new Padding(0, 1, 3, 1);
            _rootCauseFilter.Margin = new Padding(0, 1, 3, 1);
            _visibilityFilter.Margin = new Padding(0, 1, 3, 1);
            _watchersFilter.Margin = new Padding(0, 1, 3, 1);
            _moreFiltersButton.Margin = new Padding(0, 1, 0, 1);
            _moreFiltersButton.Visible = false;

            _filterOptionsRow.Controls.Add(_statusFilter);
            _filterOptionsRow.Controls.Add(_priorityFilter);
            _filterOptionsRow.Controls.Add(_assigneeFilter);
            _filterOptionsRow.Controls.Add(_dueFilter);
            _filterOptionsRow.Controls.Add(_sourceFilter);
            _filterOptionsRow.Controls.Add(_typeFilter);
            _filterOptionsRow.Controls.Add(_rootCauseFilter);
            _filterOptionsRow.Controls.Add(_visibilityFilter);
            _filterOptionsRow.Controls.Add(_watchersFilter);
            _filterOptionsRow.Controls.Add(_moreFiltersButton);

            contentTable.Controls.Add(searchRow, 0, 0);
            contentTable.Controls.Add(_filterOptionsRow, 0, 1);

            _searchTextBox.TextChanged += (sender, args) =>
            {
                if (_suppressFilterRefresh)
                {
                    return;
                }

                OnManualFilterChanged();
                ApplyFilters();
            };
            _statusFilter.Click += StatusFilter_Click;
            _priorityFilter.Click += PriorityFilter_Click;
            _assigneeFilter.Click += AssigneeFilter_Click;
            _dueFilter.Click += DueFilter_Click;
            _sourceFilter.Click += SourceFilter_Click;
            _typeFilter.Click += TypeFilter_Click;
            _rootCauseFilter.Click += RootCauseFilter_Click;
            _visibilityFilter.Click += VisibilityFilter_Click;
            _watchersFilter.Click += WatchersFilter_Click;
            _moreFiltersButton.Click += MoreFiltersButton_Click;
            _gridSizeSelector.SelectedIndexChanged += (sender, args) => ApplyGridSize();
            _rowSizeSelector.SelectedIndexChanged += (sender, args) => ApplyRowSize();
            ApplyGridSize();
            ApplyRowSize();
            return contentTable;
        }

        private Control CreateSearchBox()
        {
            var container = new Panel
            {
                BackColor = UiTheme.Surface,
                Height = 26,
                Margin = new Padding(0),
                MinimumSize = new Size(100, 26)
            };
            container.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.LineStrong))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        container.ClientSize.Width - 1,
                        container.ClientSize.Height - 1);
                }
            };

            var searchIcon = new Panel
            {
                Size = new Size(16, 16),
                Location = new Point(5, 5),
                BackColor = Color.Transparent
            };
            searchIcon.Paint += (s, args) =>
            {
                args.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(UiTheme.Ink3, 1.5f))
                {
                    args.Graphics.DrawEllipse(pen, 2f, 2f, 8f, 8f);
                    args.Graphics.DrawLine(pen, 9f, 9f, 13f, 13f);
                }
            };

            _clearSearchLabel = new Label
            {
                Text = "✕",
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Cursor = Cursors.Hand,
                Location = new Point(Math.Max(80, container.ClientSize.Width - 18), 5),
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                BackColor = Color.Transparent,
                Visible = false
            };
            _clearSearchLabel.Click += (sender, args) =>
            {
                _searchTextBox.Clear();
                _searchTextBox.Focus();
            };
            _clearSearchLabel.MouseEnter += (sender, args) => _clearSearchLabel.ForeColor = UiTheme.Ink;
            _clearSearchLabel.MouseLeave += (sender, args) => _clearSearchLabel.ForeColor = UiTheme.Ink3;

            _searchTextBox.BorderStyle = BorderStyle.None;
            _searchTextBox.Font = UiTheme.BodyFont;
            _searchTextBox.Location = new Point(22, 5);
            _searchTextBox.Width = Math.Max(50, container.ClientSize.Width - 42);
            _searchTextBox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

            _searchTextBox.HandleCreated += (sender, args) =>
                SendMessage(
                    _searchTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Localization.Loc.Get("Filter.SearchPlaceholder"));

            _searchTextBox.TextChanged += (sender, args) =>
            {
                _clearSearchLabel.Visible = !string.IsNullOrEmpty(_searchTextBox.Text);
            };

            container.Resize += (sender, args) =>
            {
                _searchTextBox.Width = Math.Max(50, container.ClientSize.Width - 42);
                _clearSearchLabel.Location = new Point(Math.Max(70, container.ClientSize.Width - 18), 5);
            };

            container.Controls.Add(searchIcon);
            container.Controls.Add(_clearSearchLabel);
            container.Controls.Add(_searchTextBox);
            return container;
        }

        private const int EmSetCueBanner = 0x1501;

        [System.Runtime.InteropServices.DllImport(
            "user32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int message,
            IntPtr wParam,
            string lParam);

        private static Control CreateLabeledControl(string caption, Control control)
        {
            var field = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 0, 8, 0),
                WrapContents = false
            };
            field.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 5, 4, 0),
                Text = caption + ":"
            });
            control.Margin = new Padding(0);
            if (control is ComboBox comboBox)
            {
                comboBox.FlatStyle = FlatStyle.Flat;
                comboBox.BackColor = UiTheme.Surface;
                comboBox.ForeColor = UiTheme.Ink;
                comboBox.Font = UiTheme.SmallFont;
                comboBox.Width = 84;
            }

            field.Controls.Add(control);
            return field;
        }

        private Control CreateDetailsPanel()
        {
            _detailsContainer = new Panel
            {
                AutoScroll = true,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 8, 14, 10)
            };

            _detailsRootTable = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            _detailsRootTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _detailsRootTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
            _detailsRootTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _detailsRootTable.Controls.Add(CreateDetailsHeader(), 0, 0);
            _detailsRootTable.Controls.Add(CreateDetailsBody(), 0, 1);
            _detailsContainer.Controls.Add(_detailsRootTable);
            _detailsContainer.HandleCreated += (sender, args) => UpdateDetailsContainerLayout();
            _detailsContainer.SizeChanged += (sender, args) => UpdateDetailsContainerLayout();
            return _detailsContainer;
        }

        private Control CreateDetailsHeader()
        {
            _detailsHeaderTable = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(0, 2, 0, 0),
                RowCount = 2
            };
            _detailsHeaderTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _detailsHeaderTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            _detailsHeaderTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _titleValue.AutoEllipsis = true;
            _titleValue.AutoSize = false;
            _titleValue.Dock = DockStyle.Fill;
            _titleValue.Font = UiTheme.TitleFont;
            _titleValue.ForeColor = UiTheme.Ink;
            _titleValue.Margin = new Padding(0, 2, 8, 0);
            _titleValue.TextAlign = ContentAlignment.MiddleLeft;

            var pillsFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 3, 0, 0),
                Padding = new Padding(0),
                WrapContents = false
            };
            _draftPill.Margin = new Padding(0, 0, 6, 0);
            _draftPill.Visible = false;
            _statusPill.Margin = new Padding(0, 0, 6, 0);
            _priorityPill.Margin = new Padding(0, 0, 0, 0);
            pillsFlow.Controls.Add(_draftPill);
            pillsFlow.Controls.Add(_statusPill);
            pillsFlow.Controls.Add(_priorityPill);

            var titlePanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(0),
                RowCount = 1
            };
            titlePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titlePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titlePanel.Controls.Add(_titleValue, 0, 0);
            titlePanel.Controls.Add(pillsFlow, 1, 0);

            _detailsActionsFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0, 2, 0, 2),
                WrapContents = false
            };

            _highlightClashButton.Margin = new Padding(0, 2, 5, 2);
            _isolateClashButton.Margin = new Padding(0, 2, 5, 2);
            _setPinGroup = CreateSplitButtonPair(_setPinButton, _setPinDropdownButton, new Padding(0, 2, 5, 2));
            _issueAttachmentsButton.Margin = new Padding(0, 2, 5, 2);

            _detailsMoreButton = new Button
            {
                Text = Loc.Get("Filter.More"),
                AutoSize = true,
                Visible = false
            };
            UiTheme.StyleActionButton(_detailsMoreButton);
            _detailsMoreButton.Margin = new Padding(0, 2, 0, 2);
            _detailsMoreButton.Click += DetailsMoreButton_Click;
            _toolTip.SetToolTip(_detailsMoreButton, Loc.Get("Tip.DetailsMore"));

            _detailsActionsFlow.Controls.Add(_highlightClashButton);
            _detailsActionsFlow.Controls.Add(_isolateClashButton);
            _detailsActionsFlow.Controls.Add(_setPinGroup);
            _detailsActionsFlow.Controls.Add(_issueAttachmentsButton);
            _detailsActionsFlow.Controls.Add(_detailsMoreButton);

            _detailsHeaderTable.Controls.Add(titlePanel, 0, 0);
            _detailsHeaderTable.Controls.Add(_detailsActionsFlow, 0, 1);
            return _detailsHeaderTable;
        }

        private Control CreateDetailsBody()
        {
            _detailsBodyTable = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 6, 0, 0)
            };

            _levelField = CreateDetailField(Localization.Loc.Get("Detail.Level"), _levelValue, out _levelCaptionLabel);
            _locationField = CreateDetailField(Localization.Loc.Get("Detail.Location"), _locationValue, out _locationCaptionLabel);
            _assigneeField = CreateDetailField(Localization.Loc.Get("Detail.Assignee"), _assigneeValue, out _assigneeCaptionLabel);
            _watchersField = CreateDetailField(Localization.Loc.Get("Detail.Watchers"), _watchersValue, out _watchersCaptionLabel);
            _startDateField = CreateDetailField(Localization.Loc.Get("Detail.StartDate"), _startDateValue, out _startDateCaptionLabel);
            _dueDateField = CreateDetailField(Localization.Loc.Get("Detail.DueDate"), _dueDateValue, out _dueDateCaptionLabel);
            _createdField = CreateDetailField(Localization.Loc.Get("Detail.Created"), _createdValue, out _createdCaptionLabel);
            _updatedField = CreateDetailField(Localization.Loc.Get("Detail.Updated"), _updatedValue, out _updatedCaptionLabel);
            _typeField = CreateDetailField(Localization.Loc.Get("Detail.Type"), _typeValue, out _typeCaptionLabel);
            _sourceField = CreateDetailField(Localization.Loc.Get("Detail.Source"), _sourceValue, out _sourceCaptionLabel);
            _rootCauseField = CreateDetailField(Localization.Loc.Get("Detail.RootCause"), _rootCauseValue, out _rootCauseCaptionLabel);
            _customFieldsField = CreateDetailField(Localization.Loc.Get("Detail.CustomFields"), _customFieldsValue, out _customFieldsCaptionLabel);
            _revitElementsField = CreateDetailField(Localization.Loc.Get("Detail.RevitElements"), _revitElementsValue, out _revitElementsCaptionLabel);
            _descriptionField = CreateDescriptionField();
            _commentsField = CreateCommentsField();

            ArrangeDetailsBody(false);
            return _detailsBodyTable;
        }

        private void ArrangeDetailsBody(bool compact)
        {
            if (_detailsBodyTable == null
                || (_detailsBodyArranged && _isCompactDetailsLayout == compact))
            {
                return;
            }

            _detailsBodyArranged = true;
            _isCompactDetailsLayout = compact;

            _detailsBodyTable.SuspendLayout();
            _detailsBodyTable.Controls.Clear();
            _detailsBodyTable.ColumnStyles.Clear();
            _detailsBodyTable.RowStyles.Clear();

            if (compact)
            {
                _detailsBodyTable.ColumnCount = 2;
                _detailsBodyTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                _detailsBodyTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

                _detailsBodyTable.RowCount = 10;
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

                _detailsBodyTable.Controls.Add(_revitElementsField, 0, 0);
                _detailsBodyTable.SetColumnSpan(_revitElementsField, 2);
                _detailsBodyTable.Controls.Add(_levelField, 0, 1);
                _detailsBodyTable.Controls.Add(_locationField, 1, 1);
                _detailsBodyTable.Controls.Add(_typeField, 0, 2);
                _detailsBodyTable.Controls.Add(_rootCauseField, 1, 2);
                _detailsBodyTable.Controls.Add(_assigneeField, 0, 3);
                _detailsBodyTable.Controls.Add(_watchersField, 1, 3);
                _detailsBodyTable.Controls.Add(_startDateField, 0, 4);
                _detailsBodyTable.Controls.Add(_dueDateField, 1, 4);
                _detailsBodyTable.Controls.Add(_createdField, 0, 5);
                _detailsBodyTable.Controls.Add(_updatedField, 1, 5);
                _detailsBodyTable.Controls.Add(_sourceField, 0, 6);
                _detailsBodyTable.SetColumnSpan(_sourceField, 2);
                _detailsBodyTable.Controls.Add(_customFieldsField, 0, 7);
                _detailsBodyTable.SetColumnSpan(_customFieldsField, 2);
                _descriptionField.Margin = new Padding(0, 0, 0, 8);
                _detailsBodyTable.Controls.Add(_descriptionField, 0, 8);
                _detailsBodyTable.SetColumnSpan(_descriptionField, 2);
                _commentsField.Margin = Padding.Empty;
                _detailsBodyTable.Controls.Add(_commentsField, 0, 9);
                _detailsBodyTable.SetColumnSpan(_commentsField, 2);
            }
            else
            {
                _detailsBodyTable.ColumnCount = 4;
                for (var index = 0; index < 4; index++)
                {
                    _detailsBodyTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                }

                _detailsBodyTable.RowCount = 6;
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                _detailsBodyTable.Controls.Add(_revitElementsField, 0, 0);
                _detailsBodyTable.SetColumnSpan(_revitElementsField, 4);
                _detailsBodyTable.Controls.Add(_levelField, 0, 1);
                _detailsBodyTable.Controls.Add(_locationField, 1, 1);
                _detailsBodyTable.Controls.Add(_assigneeField, 2, 1);
                _detailsBodyTable.Controls.Add(_watchersField, 3, 1);
                _detailsBodyTable.Controls.Add(_typeField, 0, 2);
                _detailsBodyTable.Controls.Add(_startDateField, 1, 2);
                _detailsBodyTable.Controls.Add(_dueDateField, 2, 2);
                _detailsBodyTable.Controls.Add(_rootCauseField, 3, 2);
                _detailsBodyTable.Controls.Add(_createdField, 0, 3);
                _detailsBodyTable.Controls.Add(_updatedField, 1, 3);
                _detailsBodyTable.Controls.Add(_sourceField, 2, 3);
                _detailsBodyTable.SetColumnSpan(_sourceField, 2);
                _detailsBodyTable.Controls.Add(_customFieldsField, 0, 4);
                _detailsBodyTable.SetColumnSpan(_customFieldsField, 4);
                _descriptionField.Margin = new Padding(0, 0, 12, 0);
                _detailsBodyTable.Controls.Add(_descriptionField, 0, 5);
                _detailsBodyTable.SetColumnSpan(_descriptionField, 2);
                _commentsField.Margin = Padding.Empty;
                _detailsBodyTable.Controls.Add(_commentsField, 2, 5);
                _detailsBodyTable.SetColumnSpan(_commentsField, 2);
            }

            _detailsBodyTable.ResumeLayout(true);
        }

        private bool ShouldUseCardLayout()
        {
            if (_layoutMode == IssueListLayoutMode.Cards)
            {
                return true;
            }

            if (_layoutMode == IssueListLayoutMode.Table)
            {
                return false;
            }

            var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
            return width < NarrowLayoutWidthThreshold;
        }

        private void UpdateResponsiveLayout()
        {
            if (_isApplyingResponsiveLayout || IsDisposed)
            {
                return;
            }

            _isApplyingResponsiveLayout = true;
            try
            {
                var width = GetCurrentResponsiveWidth();
                if (width <= 0)
                {
                    return;
                }

                if (_filterOptionsRow != null)
                {
                    var maxFilter = new Size(Math.Max(120, width - 12), 0);
                    if (_filterOptionsRow.MaximumSize != maxFilter)
                    {
                        _filterOptionsRow.MaximumSize = maxFilter;
                    }
                }

                UpdateToolbarOverflowLayout(width);
                UpdateSavedViewsOverflowLayout(width);
                UpdateSearchRowCompactLayout(width);
                UpdateFiltersOverflowLayout(width);
                UpdateBatchOverflowLayout(width);

                var showStorageBadge = width >= CompactHeaderWidthThreshold;
                if (_headerStorageBadge != null && _headerStorageBadge.Visible != showStorageBadge)
                {
                    _headerStorageBadge.Visible = showStorageBadge;
                }

                if (_statusStorageLabel != null)
                {
                    if (_statusStorageLabel.Visible != showStorageBadge)
                    {
                        _statusStorageLabel.Visible = showStorageBadge;
                    }
                }

                if (_statusInfoLabel != null)
                {
                    _statusInfoLabel.Spring = !showStorageBadge;
                    _statusInfoLabel.TextAlign = ContentAlignment.MiddleLeft;
                }

                var useCards = ShouldUseCardLayout();
                if (_issueCardList != null && _issuesGrid != null
                    && (_issueCardList.Visible != useCards || _issuesGrid.Visible == useCards))
                {
                    var savedIssue = _bindingSource.Current as Issue;
                    var savedPosition = _bindingSource.Position;
                    _issuesGrid.Visible = !useCards;
                    _issueCardList.Visible = useCards;
                    RestoreSelectionAfterViewSwitch(savedIssue, savedPosition);
                }

                ArrangeDetailsBody(width < NarrowLayoutWidthThreshold);
                UpdateDetailsContainerLayout();
                UpdateNwfSaveBannerUi();
                UpdateAutoVerifyBannerUi();
                UpdateSplitContainerBounds();
            }
            finally
            {
                _isApplyingResponsiveLayout = false;
            }
        }

        private Control CreateNwfSaveBanner()
        {
            _nwfSaveBannerPanel = new Panel
            {
                BackColor = UiTheme.WarnSoft,
                Dock = DockStyle.Top,
                Height = 32,
                Margin = new Padding(0),
                Padding = new Padding(8, 3, 8, 3),
                Visible = false
            };
            _nwfSaveBannerPanel.Paint += (sender, args) =>
            {
                var borderColor = UiTheme.Line;
                if (_nwfSaveBannerPanel.Tag is Color taggedBorder)
                {
                    borderColor = taggedBorder;
                }

                using (var pen = new Pen(borderColor))
                {
                    args.Graphics.DrawLine(
                        pen,
                        0,
                        _nwfSaveBannerPanel.ClientSize.Height - 1,
                        _nwfSaveBannerPanel.ClientSize.Width,
                        _nwfSaveBannerPanel.ClientSize.Height - 1);
                }
            };

            var layout = new TableLayoutPanel
            {
                BackColor = Color.Transparent,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _nwfBannerLabel = new Label
            {
                AutoEllipsis = true,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 1, 0, 1),
                WrapContents = false
            };

            _nwfBannerPauseButton = new Button
            {
                AutoSize = true,
                Height = 22,
                MinimumSize = new Size(28, 22),
                Margin = new Padding(4, 0, 0, 0),
                Padding = new Padding(4, 0, 4, 0),
                Visible = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_nwfBannerPauseButton);
            _nwfBannerPauseButton.Font = UiTheme.MicroBoldFont;
            _nwfBannerPauseButton.Click += (sender, args) => ToggleNwfAutoSavePause();

            _nwfBannerSaveButton = new Button
            {
                AutoSize = true,
                Height = 22,
                MinimumSize = new Size(56, 22),
                Margin = new Padding(0),
                Padding = new Padding(6, 0, 6, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_nwfBannerSaveButton);
            _nwfBannerSaveButton.Font = UiTheme.MicroBoldFont;
            _nwfBannerSaveButton.Click += (sender, args) => SaveActiveNwfWithFeedback();

            actions.Controls.Add(_nwfBannerPauseButton);
            actions.Controls.Add(_nwfBannerSaveButton);
            layout.Controls.Add(_nwfBannerLabel, 0, 0);
            layout.Controls.Add(actions, 1, 0);
            _nwfSaveBannerPanel.Controls.Add(layout);
            return _nwfSaveBannerPanel;
        }

        private void UpdateNwfSaveBannerUi()
        {
            if (_nwfSaveBannerPanel == null || _nwfAutoSaveCoordinator == null || IsControlDisposingOrDisposed())
            {
                return;
            }

            var settings = Loc.GetCurrentSettings();
            var coordinator = _nwfAutoSaveCoordinator;
            var hasError = !string.IsNullOrWhiteSpace(coordinator.LastSaveError);
            var hasPending = coordinator.HasPendingChanges;
            var featureActive = settings.ShowUnsavedNwfReminder || settings.AutoSaveNwfEnabled;

            if (!featureActive || (!hasPending && !hasError))
            {
                if (_nwfSaveBannerPanel.Visible)
                {
                    _nwfSaveBannerPanel.Visible = false;
                }
                if (_statusNwfLabel != null) _statusNwfLabel.Visible = false;
                if (_statusNwfPauseLabel != null) _statusNwfPauseLabel.Visible = false;
                return;
            }

            var count = Math.Max(1, coordinator.PendingCount);
            var isEligibleNwf = coordinator.Eligibility == Infrastructure.Viewpoints.NwfDocumentSaveEligibility.EligibleNwf;
            var width = GetCurrentResponsiveWidth();
            var isCompact = width > 0 && width < 400;
            var useNarrowBanner = ShouldUseCardLayout() || (width > 0 && width < NarrowLayoutWidthThreshold);

            Color backColor;
            Color borderColor;
            Color foreColor;
            string bannerText;
            string statusText;
            bool showSaveButton;
            bool showPauseButton = false;
            string pauseText = string.Empty;

            if (!isEligibleNwf && coordinator.Eligibility == Infrastructure.Viewpoints.NwfDocumentSaveEligibility.ReadOnlyOrNwd)
            {
                backColor = UiTheme.NeutralSoft;
                borderColor = UiTheme.LineStrong;
                foreColor = UiTheme.Ink2;
                bannerText = isCompact ? Loc.Get("NwfSave.BannerReadOnlyShort") : Loc.Get("NwfSave.BannerReadOnly");
                statusText = Loc.Get("NwfSave.StatusReadOnly");
                showSaveButton = false;
            }
            else if (hasError)
            {
                backColor = UiTheme.DangerSoft;
                borderColor = Color.FromArgb(0xF5, 0xA3, 0x9E);
                foreColor = UiTheme.Danger;
                bannerText = isCompact ? Loc.Get("NwfSave.BannerErrorShort") : Loc.Format("NwfSave.BannerError", coordinator.LastSaveError);
                statusText = Loc.Get("NwfSave.StatusError");
                showSaveButton = isEligibleNwf;
            }
            else if (coordinator.IsCountingDown && settings.AutoSaveNwfEnabled)
            {
                backColor = UiTheme.BrandSoft;
                borderColor = Color.FromArgb(0x93, 0xC5, 0xFD);
                foreColor = UiTheme.BrandDark;
                bannerText = isCompact
                    ? Loc.Format("NwfSave.BannerAutoCountdownShort", coordinator.CountdownSecondsRemaining, count)
                    : Loc.Format("NwfSave.BannerAutoCountdown", coordinator.CountdownSecondsRemaining, count);
                statusText = Loc.Format("NwfSave.StatusAutoCountdown", coordinator.CountdownSecondsRemaining, count);
                showSaveButton = true;
                showPauseButton = true;
                pauseText = "⏸";
            }
            else if (coordinator.IsPaused && settings.AutoSaveNwfEnabled)
            {
                backColor = UiTheme.WarnSoft;
                borderColor = Color.FromArgb(0xF5, 0x9E, 0x0B);
                foreColor = UiTheme.Warn;
                bannerText = isCompact
                    ? Loc.Format("NwfSave.BannerPausedShort", count)
                    : Loc.Format("NwfSave.BannerPaused", count);
                statusText = Loc.Format("NwfSave.StatusPaused", count);
                showSaveButton = isEligibleNwf;
                showPauseButton = true;
                pauseText = "▶";
            }
            else
            {
                backColor = UiTheme.WarnSoft;
                borderColor = Color.FromArgb(0xF5, 0x9E, 0x0B);
                foreColor = UiTheme.Warn;
                bannerText = isCompact
                    ? Loc.Format("NwfSave.BannerManualShort", count)
                    : Loc.Format("NwfSave.BannerManual", count);
                statusText = Loc.Format("NwfSave.StatusManual", count);
                showSaveButton = isEligibleNwf;
            }

            if (useNarrowBanner)
            {
                _nwfSaveBannerPanel.BackColor = backColor;
                _nwfSaveBannerPanel.Tag = borderColor;
                if (_nwfBannerLabel != null)
                {
                    _nwfBannerLabel.ForeColor = foreColor;
                    _nwfBannerLabel.Text = bannerText;
                }

                if (_nwfBannerSaveButton != null)
                {
                    _nwfBannerSaveButton.Visible = showSaveButton;
                    _nwfBannerSaveButton.Text = hasError
                        ? Loc.Get("NwfSave.RetryButton")
                        : (isCompact ? Loc.Get("NwfSave.SaveButtonShort") : Loc.Get("NwfSave.SaveButton"));
                }

                if (_nwfBannerPauseButton != null)
                {
                    _nwfBannerPauseButton.Visible = showPauseButton;
                    _nwfBannerPauseButton.Text = pauseText;
                }

                if (!_nwfSaveBannerPanel.Visible)
                {
                    _nwfSaveBannerPanel.Visible = true;
                }
                _nwfSaveBannerPanel.Invalidate();

                if (_statusNwfLabel != null) _statusNwfLabel.Visible = false;
                if (_statusNwfPauseLabel != null) _statusNwfPauseLabel.Visible = false;
            }
            else
            {
                if (_nwfSaveBannerPanel.Visible)
                {
                    _nwfSaveBannerPanel.Visible = false;
                }

                if (_statusNwfLabel != null)
                {
                    _statusNwfLabel.ForeColor = foreColor;
                    _statusNwfLabel.LinkColor = foreColor;
                    _statusNwfLabel.IsLink = showSaveButton;
                    _statusNwfLabel.Text = statusText;
                    _statusNwfLabel.Visible = true;
                }

                if (_statusNwfPauseLabel != null)
                {
                    _statusNwfPauseLabel.Visible = showPauseButton;
                    if (showPauseButton)
                    {
                        _statusNwfPauseLabel.Text = coordinator.IsPaused
                            ? Loc.Get("NwfSave.StatusResume")
                            : Loc.Get("NwfSave.StatusPause");
                    }
                }
            }

            if (_toolTip != null && !_toolTipDisposed)
            {
                if (_nwfBannerSaveButton != null) _toolTip.SetToolTip(_nwfBannerSaveButton, Loc.Get("Tip.NwfSaveBanner"));
                if (_nwfBannerPauseButton != null) _toolTip.SetToolTip(_nwfBannerPauseButton, Loc.Get("Tip.NwfPauseAutoSave"));
            }
        }

        private Control CreateAutoVerifyBanner()
        {
            _autoVerifyBannerPanel = new Panel
            {
                BackColor = UiTheme.SuccessSoft,
                Dock = DockStyle.Top,
                Height = 32,
                Margin = new Padding(0),
                Padding = new Padding(8, 3, 8, 3),
                Visible = false
            };
            _autoVerifyBannerPanel.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Success))
                {
                    args.Graphics.DrawLine(
                        pen,
                        0,
                        _autoVerifyBannerPanel.ClientSize.Height - 1,
                        _autoVerifyBannerPanel.ClientSize.Width,
                        _autoVerifyBannerPanel.ClientSize.Height - 1);
                }
            };

            var layout = new TableLayoutPanel
            {
                BackColor = Color.Transparent,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _autoVerifyBannerLabel = new Label
            {
                AutoEllipsis = true,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Success,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 1, 0, 1),
                WrapContents = false
            };

            _autoVerifyDismissButton = new Button
            {
                Text = Loc.Get("AutoVerify.DismissButton"),
                AutoSize = true,
                Height = 22,
                MinimumSize = new Size(52, 22),
                Margin = new Padding(4, 0, 0, 0),
                Padding = new Padding(6, 0, 6, 0),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_autoVerifyDismissButton);
            _autoVerifyDismissButton.Font = UiTheme.MicroBoldFont;
            _autoVerifyDismissButton.Click += (sender, args) =>
            {
                _autoVerifyDismissed = true;
                UpdateAutoVerifyBannerUi();
            };

            _autoVerifyReviewButton = new Button
            {
                Text = Loc.Get("AutoVerify.ReviewButton"),
                AutoSize = true,
                Height = 22,
                MinimumSize = new Size(78, 22),
                Margin = new Padding(0),
                Padding = new Padding(6, 0, 6, 0),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_autoVerifyReviewButton);
            _autoVerifyReviewButton.BackColor = UiTheme.Success;
            _autoVerifyReviewButton.FlatAppearance.BorderColor = UiTheme.Success;
            _autoVerifyReviewButton.Font = UiTheme.MicroBoldFont;
            _autoVerifyReviewButton.Click += (sender, args) => OpenAutoVerifyDialog();

            actions.Controls.Add(_autoVerifyDismissButton);
            actions.Controls.Add(_autoVerifyReviewButton);
            layout.Controls.Add(_autoVerifyBannerLabel, 0, 0);
            layout.Controls.Add(actions, 1, 0);
            _autoVerifyBannerPanel.Controls.Add(layout);
            return _autoVerifyBannerPanel;
        }

        private void UpdateAutoVerifyBannerUi()
        {
            if (_autoVerifyBannerPanel == null || IsControlDisposingOrDisposed())
            {
                return;
            }

            var count = _autoVerifyCandidates != null ? _autoVerifyCandidates.Count : 0;
            if (count <= 0 || _autoVerifyDismissed || _database == null)
            {
                if (_autoVerifyBannerPanel.Visible)
                {
                    _autoVerifyBannerPanel.Visible = false;
                }
                return;
            }

            var width = GetCurrentResponsiveWidth();
            var isCompact = width > 0 && width < 430;
            if (_autoVerifyBannerLabel != null)
            {
                _autoVerifyBannerLabel.Text = isCompact
                    ? Loc.Format("AutoVerify.BannerTextShort", count)
                    : Loc.Format("AutoVerify.BannerText", count);
            }
            if (_autoVerifyReviewButton != null)
            {
                _autoVerifyReviewButton.Text = Loc.Get("AutoVerify.ReviewButton");
            }
            if (_autoVerifyDismissButton != null)
            {
                _autoVerifyDismissButton.Text = Loc.Get("AutoVerify.DismissButton");
            }

            if (!_autoVerifyBannerPanel.Visible)
            {
                _autoVerifyBannerPanel.Visible = true;
            }
            _autoVerifyBannerPanel.Invalidate();
        }

        private int GetCurrentResponsiveWidth()
        {
            return ClientSize.Width > 0 ? ClientSize.Width : Width;
        }

        private int GetCurrentDetailsWidth()
        {
            if (_detailsContainer != null && _detailsContainer.ClientSize.Width > 0)
            {
                return Math.Max(120, _detailsContainer.ClientSize.Width - _detailsContainer.Padding.Horizontal);
            }

            return Math.Max(120, GetCurrentResponsiveWidth() - 28);
        }

        private static int MeasureOverflowItemWidth(Control control)
        {
            if (control == null)
            {
                return 0;
            }

            if (control is FlowLayoutPanel flow && flow.Controls.Count > 0)
            {
                var width = flow.Padding.Horizontal;
                foreach (Control child in flow.Controls)
                {
                    var childWidth = child.AutoSize
                        ? Math.Max(child.MinimumSize.Width, child.GetPreferredSize(Size.Empty).Width)
                        : child.Width;
                    width += Math.Max(1, childWidth) + child.Margin.Horizontal;
                }

                return width + flow.Margin.Horizontal;
            }

            var preferredWidth = control.AutoSize
                ? Math.Max(control.MinimumSize.Width, control.GetPreferredSize(Size.Empty).Width)
                : control.Width;
            return Math.Max(1, preferredWidth) + control.Margin.Horizontal;
        }

        private void UpdateSearchRowCompactLayout(int width)
        {
            if (_viewMenuButton == null || _resetFiltersButton == null)
            {
                return;
            }

            var compact = width > 0 && width < 360;
            _isCompactSearchRow = compact;
            _viewMenuButton.MinimumSize = compact ? new Size(36, 26) : new Size(48, 26);
            _resetFiltersButton.MinimumSize = compact ? new Size(28, 26) : new Size(48, 26);
            _viewMenuButton.Text = compact ? "⊞ ▾" : Loc.Get("Filter.View");
            _resetFiltersButton.Text = compact ? "✕" : Loc.Get("Filter.Reset");
        }

        private void UpdateToolbarOverflowLayout(int availableWidth)
        {
            if (_toolbarBar == null || _toolbarLeftFlow == null || _toolbarMoreButton == null || _newIssueGroup == null || availableWidth <= 0)
            {
                return;
            }

            var toolsWidth = MeasureOverflowItemWidth(_toolsButton);
            var budget = Math.Max(80, availableWidth - _toolbarBar.Padding.Horizontal - toolsWidth - 6);
            var overflowable = new (string Key, Control Control)[]
            {
                ("import", _importButton),
                ("export", _exportButton),
                ("dashboard", _dashboardButton),
                ("present", _presentButton)
            };

            var newGroupWidth = MeasureOverflowItemWidth(_newIssueGroup);
            var sepWidth = MeasureOverflowItemWidth(_toolbarSeparator);
            var totalWithAll = newGroupWidth + sepWidth;
            foreach (var item in overflowable)
            {
                totalWithAll += MeasureOverflowItemWidth(item.Control);
            }

            _toolbarLeftFlow.SuspendLayout();
            try
            {
                _hiddenToolbarKeys.Clear();
                _newIssueGroup.Visible = true;

                if (totalWithAll <= budget)
                {
                    foreach (var item in overflowable)
                    {
                        if (item.Control != null) item.Control.Visible = true;
                    }
                    if (_toolbarSeparator != null) _toolbarSeparator.Visible = true;
                    _toolbarMoreButton.Visible = false;
                    return;
                }

                if (_toolbarSeparator != null) _toolbarSeparator.Visible = false;
                _toolbarMoreButton.Text = Loc.Get("Filter.More");
                var moreWidth = MeasureOverflowItemWidth(_toolbarMoreButton);
                var used = newGroupWidth;
                var overflowStarted = false;

                foreach (var item in overflowable)
                {
                    var itemWidth = MeasureOverflowItemWidth(item.Control);
                    if (!overflowStarted && used + itemWidth + moreWidth <= budget)
                    {
                        if (item.Control != null) item.Control.Visible = true;
                        used += itemWidth;
                    }
                    else
                    {
                        overflowStarted = true;
                        if (item.Control != null) item.Control.Visible = false;
                        _hiddenToolbarKeys.Add(item.Key);
                    }
                }

                _toolbarMoreButton.Visible = _hiddenToolbarKeys.Count > 0;
                _toolbarLeftFlow.Controls.SetChildIndex(_toolbarMoreButton, _toolbarLeftFlow.Controls.Count - 1);
            }
            finally
            {
                _toolbarLeftFlow.ResumeLayout(true);
            }
        }

        private void ToolbarMoreButton_Click(object sender, EventArgs e)
        {
            if (_hiddenToolbarKeys.Count == 0 || _toolbarMoreButton == null)
            {
                return;
            }

            if (_toolbarMoreMenu != null && !_toolbarMoreMenu.IsDisposed && _toolbarMoreMenu.Visible)
            {
                _toolbarMoreMenu.Close();
                return;
            }

            DisposeToolbarMoreMenu();
            _toolbarMoreMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont,
                ShowImageMargin = false
            };

            foreach (var key in _hiddenToolbarKeys)
            {
                switch (key)
                {
                    case "import":
                    {
                        var item = new ToolStripMenuItem(_importButton.Text.Replace(" ▾", string.Empty) + " ▸")
                        {
                            Enabled = _importButton.Enabled
                        };
                        item.Click += (s, args) => ShowSubmenuFromOverflow(_importMenu, _toolbarMoreButton);
                        _toolbarMoreMenu.Items.Add(item);
                        break;
                    }
                    case "export":
                    {
                        var item = new ToolStripMenuItem(_exportButton.Text.Replace(" ▾", string.Empty) + " ▸")
                        {
                            Enabled = _exportButton.Enabled
                        };
                        item.Click += (s, args) => ShowSubmenuFromOverflow(_exportMenu, _toolbarMoreButton);
                        _toolbarMoreMenu.Items.Add(item);
                        break;
                    }
                    case "dashboard":
                    {
                        var item = new ToolStripMenuItem(_dashboardButton.Text)
                        {
                            Enabled = _dashboardButton.Enabled
                        };
                        item.Click += DashboardButton_Click;
                        _toolbarMoreMenu.Items.Add(item);
                        break;
                    }
                    case "present":
                    {
                        var item = new ToolStripMenuItem(_presentButton.Text)
                        {
                            Enabled = _presentButton.Enabled
                        };
                        item.Click += PresentButton_Click;
                        _toolbarMoreMenu.Items.Add(item);
                        break;
                    }
                }
            }

            _toolbarMoreMenu.Show(_toolbarMoreButton, new Point(0, _toolbarMoreButton.Height));
        }

        private void DisposeToolbarMoreMenu()
        {
            if (_toolbarMoreMenu != null)
            {
                _toolbarMoreMenu.Dispose();
                _toolbarMoreMenu = null;
            }
        }

        private void UpdateSavedViewsOverflowLayout(int availableWidth)
        {
            if (_savedViewsBar == null || _savedViewsFlow == null || _savedViewsMoreButton == null || availableWidth <= 0)
            {
                return;
            }

            var saveWidth = MeasureOverflowItemWidth(_saveViewButton);
            var budget = Math.Max(60, availableWidth - _savedViewsBar.Padding.Horizontal - saveWidth - 6);

            var totalAll = 0;
            foreach (var entry in _savedViewItems)
            {
                totalAll += MeasureOverflowItemWidth(entry.Control);
            }

            _savedViewsFlow.SuspendLayout();
            try
            {
                _hiddenSavedViewItems.Clear();

                if (totalAll <= budget)
                {
                    foreach (var entry in _savedViewItems)
                    {
                        if (entry.Control != null) entry.Control.Visible = true;
                    }
                    _savedViewsMoreButton.Visible = false;
                    return;
                }

                // Measure active-styled More button as conservative width so active badge never clips
                var activeMoreText = Loc.Format("Filter.MoreActive", 1);
                var normalMoreText = Loc.Get("Filter.More");
                _savedViewsMoreButton.Text = activeMoreText;
                var conservativeMoreWidth = MeasureOverflowItemWidth(_savedViewsMoreButton);

                var used = 0;
                var overflowStarted = false;
                foreach (var entry in _savedViewItems)
                {
                    var itemWidth = MeasureOverflowItemWidth(entry.Control);
                    if (!overflowStarted && used + itemWidth + conservativeMoreWidth <= budget)
                    {
                        if (entry.Control != null) entry.Control.Visible = true;
                        used += itemWidth;
                    }
                    else
                    {
                        overflowStarted = true;
                        if (entry.Control != null) entry.Control.Visible = false;
                        _hiddenSavedViewItems.Add(entry);
                    }
                }

                var hasActiveHidden = _hiddenSavedViewItems.Any(v => v.IsActive);
                _savedViewsMoreButton.Text = hasActiveHidden ? activeMoreText : normalMoreText;
                ApplySavedViewPillStyle(_savedViewsMoreButton, hasActiveHidden);
                _savedViewsMoreButton.Visible = _hiddenSavedViewItems.Count > 0;
                _savedViewsFlow.Controls.SetChildIndex(_savedViewsMoreButton, _savedViewsFlow.Controls.Count - 1);
            }
            finally
            {
                _savedViewsFlow.ResumeLayout(true);
            }
        }

        private void SavedViewsMoreButton_Click(object sender, EventArgs e)
        {
            if (_hiddenSavedViewItems.Count == 0 || _savedViewsMoreButton == null)
            {
                return;
            }

            if (_savedViewsMoreMenu != null && !_savedViewsMoreMenu.IsDisposed && _savedViewsMoreMenu.Visible)
            {
                _savedViewsMoreMenu.Close();
                return;
            }

            DisposeSavedViewsMoreMenu();
            _savedViewsMoreMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };

            var hiddenCustomViews = new List<SavedFilterView>();
            foreach (var entry in _hiddenSavedViewItems)
            {
                var captured = entry;
                var item = new ToolStripMenuItem(entry.DisplayText)
                {
                    Checked = entry.IsActive
                };
                if (entry.CustomView != null)
                {
                    hiddenCustomViews.Add(entry.CustomView);
                    item.Click += (s, args) => ApplySavedFilterView(captured.CustomView);
                }
                else
                {
                    item.Click += (s, args) => ApplyBuiltInView(captured.BuiltInKey);
                }

                _savedViewsMoreMenu.Items.Add(item);
            }

            if (hiddenCustomViews.Count > 0)
            {
                _savedViewsMoreMenu.Items.Add(new ToolStripSeparator());
                var removeMenu = new ToolStripMenuItem(Loc.Get("Views.RemoveSubmenu"));
                foreach (var view in hiddenCustomViews)
                {
                    var capturedView = view;
                    removeMenu.DropDownItems.Add("× " + view.Name, null, (s, args) => DeleteCustomSavedView(capturedView));
                }
                _savedViewsMoreMenu.Items.Add(removeMenu);
            }

            _savedViewsMoreMenu.Show(_savedViewsMoreButton, new Point(0, _savedViewsMoreButton.Height));
        }

        private void DisposeSavedViewsMoreMenu()
        {
            if (_savedViewsMoreMenu != null)
            {
                _savedViewsMoreMenu.Dispose();
                _savedViewsMoreMenu = null;
            }
        }

        private void UpdateFiltersOverflowLayout(int availableWidth)
        {
            if (_filterOptionsRow == null || _moreFiltersButton == null || availableWidth <= 0)
            {
                return;
            }

            var budget = Math.Max(80, availableWidth - 14);
            var ordered = new (FilterKind Kind, Button Button)[]
            {
                (FilterKind.Status, _statusFilter),
                (FilterKind.Priority, _priorityFilter),
                (FilterKind.Assignee, _assigneeFilter),
                (FilterKind.Due, _dueFilter),
                (FilterKind.Source, _sourceFilter),
                (FilterKind.Type, _typeFilter),
                (FilterKind.RootCause, _rootCauseFilter),
                (FilterKind.Visibility, _visibilityFilter),
                (FilterKind.Watchers, _watchersFilter)
            };

            var totalAll = 0;
            foreach (var item in ordered)
            {
                totalAll += MeasureOverflowItemWidth(item.Button);
            }

            _filterOptionsRow.SuspendLayout();
            try
            {
                _hiddenFilterKinds.Clear();

                if (totalAll <= budget)
                {
                    foreach (var item in ordered)
                    {
                        if (item.Button != null) item.Button.Visible = true;
                    }
                    _moreFiltersButton.Visible = false;
                    return;
                }

                var used = 0;
                var overflowStarted = false;
                for (var i = 0; i < ordered.Length; i++)
                {
                    var itemWidth = MeasureOverflowItemWidth(ordered[i].Button);
                    var remainingActive = 0;
                    for (var j = i + 1; j < ordered.Length; j++)
                    {
                        if (IsFilterKindActive(ordered[j].Kind)) remainingActive++;
                    }

                    _moreFiltersButton.Text = remainingActive > 0
                        ? Loc.Format("Filter.MoreActive", remainingActive)
                        : Loc.Get("Filter.More");
                    var moreWidth = MeasureOverflowItemWidth(_moreFiltersButton);

                    if (!overflowStarted && used + itemWidth + moreWidth <= budget)
                    {
                        ordered[i].Button.Visible = true;
                        used += itemWidth;
                    }
                    else
                    {
                        overflowStarted = true;
                        ordered[i].Button.Visible = false;
                        _hiddenFilterKinds.Add(ordered[i].Kind);
                    }
                }

                var activeHidden = 0;
                foreach (var kind in _hiddenFilterKinds)
                {
                    if (IsFilterKindActive(kind)) activeHidden++;
                }

                _moreFiltersButton.Text = activeHidden > 0
                    ? Loc.Format("Filter.MoreActive", activeHidden)
                    : Loc.Get("Filter.More");
                UiTheme.StyleFilterButton(_moreFiltersButton, activeHidden > 0);
                _moreFiltersButton.Visible = _hiddenFilterKinds.Count > 0;
                _filterOptionsRow.Controls.SetChildIndex(_moreFiltersButton, _filterOptionsRow.Controls.Count - 1);
            }
            finally
            {
                _filterOptionsRow.ResumeLayout(true);
            }
        }

        private bool IsFilterKindActive(FilterKind kind)
        {
            GetFilterKindCounts(kind, out var selected, out var total);
            return selected > 0 && selected < total;
        }

        private void GetFilterKindCounts(FilterKind kind, out int selectedCount, out int optionCount)
        {
            switch (kind)
            {
                case FilterKind.Status:
                    selectedCount = _selectedStatuses.Count;
                    optionCount = Enum.GetValues(typeof(IssueStatus)).Length;
                    return;
                case FilterKind.Priority:
                    selectedCount = _selectedPriorities.Count;
                    optionCount = Enum.GetValues(typeof(IssuePriority)).Length;
                    return;
                case FilterKind.Assignee:
                    selectedCount = _selectedAssignees.Count;
                    optionCount = GetAssigneeFilterOptions().Count;
                    return;
                case FilterKind.Due:
                    selectedCount = _selectedDueFilters.Count;
                    optionCount = Enum.GetValues(typeof(DueDateFilterOption)).Length;
                    return;
                case FilterKind.Source:
                    selectedCount = _selectedSources.Count;
                    optionCount = Enum.GetValues(typeof(IssueSourceType)).Length;
                    return;
                case FilterKind.Type:
                    selectedCount = _selectedTypes.Count;
                    optionCount = GetTypeFilterOptions().Count;
                    return;
                case FilterKind.RootCause:
                    selectedCount = _selectedRootCauses.Count;
                    optionCount = GetRootCauseFilterOptions().Count;
                    return;
                case FilterKind.Visibility:
                    selectedCount = _selectedVisibility.Count;
                    optionCount = GetVisibilityFilterOptions().Count;
                    return;
                default:
                    selectedCount = _selectedWatchers.Count;
                    optionCount = GetWatcherFilterOptions().Count;
                    return;
            }
        }

        private string GetFilterKindCaption(FilterKind kind)
        {
            switch (kind)
            {
                case FilterKind.Status: return Loc.Get("Grid.Status");
                case FilterKind.Priority: return Loc.Get("Grid.Priority");
                case FilterKind.Assignee: return Loc.Get("Grid.Assignee");
                case FilterKind.Due: return Loc.Text("Due", "กำหนดเสร็จ");
                case FilterKind.Source: return Loc.Get("Grid.Source");
                case FilterKind.Type: return Loc.Get("Detail.Type");
                case FilterKind.RootCause: return Loc.Get("Detail.RootCause");
                case FilterKind.Visibility: return Loc.Get("Detail.Visibility");
                default: return Loc.Get("Detail.Watchers");
            }
        }

        private void InvokeFilterKindClick(FilterKind kind, object sender, EventArgs e)
        {
            switch (kind)
            {
                case FilterKind.Status: StatusFilter_Click(sender, e); break;
                case FilterKind.Priority: PriorityFilter_Click(sender, e); break;
                case FilterKind.Assignee: AssigneeFilter_Click(sender, e); break;
                case FilterKind.Due: DueFilter_Click(sender, e); break;
                case FilterKind.Source: SourceFilter_Click(sender, e); break;
                case FilterKind.Type: TypeFilter_Click(sender, e); break;
                case FilterKind.RootCause: RootCauseFilter_Click(sender, e); break;
                case FilterKind.Visibility: VisibilityFilter_Click(sender, e); break;
                case FilterKind.Watchers: WatchersFilter_Click(sender, e); break;
            }
        }

        private void MoreFiltersButton_Click(object sender, EventArgs e)
        {
            if (_hiddenFilterKinds.Count == 0 || _moreFiltersButton == null)
            {
                return;
            }

            if (_moreFiltersMenu != null && !_moreFiltersMenu.IsDisposed && _moreFiltersMenu.Visible)
            {
                _moreFiltersMenu.Close();
                return;
            }

            DisposeMoreFiltersMenu();
            _moreFiltersMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };

            var activeHidden = 0;
            foreach (var kind in _hiddenFilterKinds)
            {
                var captured = kind;
                GetFilterKindCounts(kind, out var selected, out var total);
                var active = selected > 0 && selected < total;
                if (active) activeHidden++;
                var caption = GetFilterKindCaption(kind);
                var label = active
                    ? caption + " (" + selected.ToString(CultureInfo.CurrentCulture) + ")"
                    : caption;
                var item = new ToolStripMenuItem(label)
                {
                    Checked = active
                };
                item.Click += (s, args) => InvokeFilterKindClick(captured, s, args);
                _moreFiltersMenu.Items.Add(item);
            }

            if (activeHidden > 0)
            {
                _moreFiltersMenu.Items.Add(new ToolStripSeparator());
                var clearItem = new ToolStripMenuItem(Loc.Get("Filter.ClearSecondary"));
                clearItem.Click += (s, args) => ClearHiddenFilters();
                _moreFiltersMenu.Items.Add(clearItem);
            }

            _moreFiltersMenu.Show(_moreFiltersButton, new Point(0, _moreFiltersButton.Height));
        }

        private void ClearHiddenFilters()
        {
            foreach (var kind in _hiddenFilterKinds)
            {
                switch (kind)
                {
                    case FilterKind.Status: _selectedStatuses.Clear(); break;
                    case FilterKind.Priority: _selectedPriorities.Clear(); break;
                    case FilterKind.Assignee: _selectedAssignees.Clear(); break;
                    case FilterKind.Due: _selectedDueFilters.Clear(); break;
                    case FilterKind.Source: _selectedSources.Clear(); break;
                    case FilterKind.Type: _selectedTypes.Clear(); break;
                    case FilterKind.RootCause: _selectedRootCauses.Clear(); break;
                    case FilterKind.Visibility: _selectedVisibility.Clear(); break;
                    case FilterKind.Watchers: _selectedWatchers.Clear(); break;
                }
            }

            UpdateAllFilterButtonTexts();
            OnManualFilterChanged();
            ApplyFilters();
        }

        private void DisposeMoreFiltersMenu()
        {
            if (_moreFiltersMenu != null)
            {
                _moreFiltersMenu.Dispose();
                _moreFiltersMenu = null;
            }
        }

        private void UpdateDetailsActionsOverflowLayout(int availableWidth)
        {
            if (_detailsActionsFlow == null || _detailsMoreButton == null || availableWidth <= 0)
            {
                return;
            }

            var budget = Math.Max(80, availableWidth - _detailsActionsFlow.Padding.Horizontal - 2);
            var ordered = new (DetailActionKind Kind, Control Control)[]
            {
                (DetailActionKind.Highlight, _highlightClashButton),
                (DetailActionKind.Isolate, _isolateClashButton),
                (DetailActionKind.Pin, _setPinGroup),
                (DetailActionKind.Attachments, _issueAttachmentsButton)
            };

            var totalAll = 0;
            foreach (var item in ordered)
            {
                totalAll += MeasureOverflowItemWidth(item.Control);
            }

            _detailsActionsFlow.SuspendLayout();
            try
            {
                _hiddenDetailActions.Clear();

                if (totalAll <= budget)
                {
                    foreach (var item in ordered)
                    {
                        if (item.Control != null) item.Control.Visible = true;
                    }
                    _detailsMoreButton.Visible = false;
                    return;
                }

                var currentIssue = _bindingSource?.Current as Issue;
                var activeOnIssue = currentIssue != null && _clashHighlightService.ActiveIssueId == currentIssue.Id;
                var isHighlighted = activeOnIssue && _clashHighlightService.IsHighlighted;
                var isIsolated = activeOnIssue && _clashHighlightService.IsIsolated;

                _detailsMoreButton.Text = Loc.Format("Filter.MoreActive", 2);
                var conservativeMoreWidth = MeasureOverflowItemWidth(_detailsMoreButton);

                var used = 0;
                var overflowStarted = false;
                foreach (var item in ordered)
                {
                    var itemWidth = MeasureOverflowItemWidth(item.Control);
                    if (!overflowStarted && used + itemWidth + conservativeMoreWidth <= budget)
                    {
                        if (item.Control != null) item.Control.Visible = true;
                        used += itemWidth;
                    }
                    else
                    {
                        overflowStarted = true;
                        if (item.Control != null) item.Control.Visible = false;
                        _hiddenDetailActions.Add(item.Kind);
                    }
                }

                var activeHidden = 0;
                var anyHiddenEnabled = false;
                foreach (var kind in _hiddenDetailActions)
                {
                    if (kind == DetailActionKind.Highlight)
                    {
                        if (isHighlighted) activeHidden++;
                        if (_highlightClashButton != null && _highlightClashButton.Enabled) anyHiddenEnabled = true;
                    }
                    else if (kind == DetailActionKind.Isolate)
                    {
                        if (isIsolated) activeHidden++;
                        if (_isolateClashButton != null && _isolateClashButton.Enabled) anyHiddenEnabled = true;
                    }
                    else if (kind == DetailActionKind.Pin)
                    {
                        if ((_setPinButton != null && _setPinButton.Enabled) || (_setPinDropdownButton != null && _setPinDropdownButton.Enabled))
                        {
                            anyHiddenEnabled = true;
                        }
                    }
                    else if (kind == DetailActionKind.Attachments)
                    {
                        if (_issueAttachmentsButton != null && _issueAttachmentsButton.Enabled) anyHiddenEnabled = true;
                    }
                }

                _detailsMoreButton.Text = activeHidden > 0
                    ? Loc.Format("Filter.MoreActive", activeHidden)
                    : Loc.Get("Filter.More");
                StyleToggleActionButton(_detailsMoreButton, activeHidden > 0);
                _detailsMoreButton.Margin = new Padding(0, 2, 0, 2);
                _detailsMoreButton.Enabled = anyHiddenEnabled;
                _detailsMoreButton.Visible = _hiddenDetailActions.Count > 0;

                // Ensure More button always stays on the far right of the details actions row.
                for (var idx = 0; idx < ordered.Length; idx++)
                {
                    if (ordered[idx].Control != null)
                    {
                        _detailsActionsFlow.Controls.SetChildIndex(ordered[idx].Control, idx);
                    }
                }
                _detailsActionsFlow.Controls.SetChildIndex(_detailsMoreButton, _detailsActionsFlow.Controls.Count - 1);
            }
            finally
            {
                _detailsActionsFlow.ResumeLayout(true);
            }
        }

        private void DetailsMoreButton_Click(object sender, EventArgs e)
        {
            if (_hiddenDetailActions.Count == 0 || _detailsMoreButton == null)
            {
                return;
            }

            if (_detailsMoreMenu != null && !_detailsMoreMenu.IsDisposed && _detailsMoreMenu.Visible)
            {
                _detailsMoreMenu.Close();
                return;
            }

            DisposeDetailsMoreMenu();
            _detailsMoreMenu = new ContextMenuStrip
            {
                Font = UiTheme.BodyFont
            };

            var currentIssue = _bindingSource?.Current as Issue;
            var activeOnIssue = currentIssue != null && _clashHighlightService.ActiveIssueId == currentIssue.Id;
            var isHighlighted = activeOnIssue && _clashHighlightService.IsHighlighted;
            var isIsolated = activeOnIssue && _clashHighlightService.IsIsolated;

            foreach (var kind in _hiddenDetailActions)
            {
                switch (kind)
                {
                    case DetailActionKind.Highlight:
                    {
                        var item = new ToolStripMenuItem(_highlightClashButton.Text)
                        {
                            Enabled = _highlightClashButton.Enabled,
                            Checked = isHighlighted
                        };
                        item.Click += HighlightClashButton_Click;
                        _detailsMoreMenu.Items.Add(item);
                        break;
                    }
                    case DetailActionKind.Isolate:
                    {
                        var item = new ToolStripMenuItem(_isolateClashButton.Text.Replace(" ▾", string.Empty) + " ▸")
                        {
                            Enabled = _isolateClashButton.Enabled,
                            Checked = isIsolated
                        };
                        item.Click += (s, args) => ShowSubmenuFromOverflow(_isolateMenu, _detailsMoreButton);
                        _detailsMoreMenu.Items.Add(item);
                        break;
                    }
                    case DetailActionKind.Pin:
                    {
                        var pinItem = new ToolStripMenuItem(_setPinButton.Text)
                        {
                            Enabled = _setPinButton.Enabled
                        };
                        pinItem.Click += SetPinButton_Click;
                        _detailsMoreMenu.Items.Add(pinItem);

                        var pinOptionsItem = new ToolStripMenuItem(Loc.Get("Action.PinOptions"))
                        {
                            Enabled = _setPinDropdownButton.Enabled
                        };
                        pinOptionsItem.Click += (s, args) => ShowSubmenuFromOverflow(_setPinMenu, _detailsMoreButton);
                        _detailsMoreMenu.Items.Add(pinOptionsItem);
                        break;
                    }
                    case DetailActionKind.Attachments:
                    {
                        var item = new ToolStripMenuItem(_issueAttachmentsButton.Text)
                        {
                            Enabled = _issueAttachmentsButton.Enabled
                        };
                        item.Click += IssueAttachmentsButton_Click;
                        _detailsMoreMenu.Items.Add(item);
                        break;
                    }
                }
            }

            _detailsMoreMenu.Show(_detailsMoreButton, new Point(0, _detailsMoreButton.Height));
        }

        private void DisposeDetailsMoreMenu()
        {
            if (_detailsMoreMenu != null)
            {
                _detailsMoreMenu.Dispose();
                _detailsMoreMenu = null;
            }
        }

        private void ShowSubmenuFromOverflow(ContextMenuStrip menu, Button anchor)
        {
            if (menu == null || menu.IsDisposed || anchor == null || anchor.IsDisposed || IsDisposed)
            {
                return;
            }

            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && !anchor.IsDisposed && !menu.IsDisposed)
                {
                    menu.Show(anchor, new Point(0, anchor.Height));
                }
            }));
        }

        private void UpdateDetailsContainerLayout()
        {
            if (_detailsContainer == null || _detailsRootTable == null || _detailsHeaderTable == null)
            {
                return;
            }

            if (_detailsContainer.ClientSize.Width <= 0)
            {
                return;
            }

            var availableWidth = Math.Max(
                120,
                _detailsContainer.ClientSize.Width - _detailsContainer.Padding.Horizontal);

            var actionsHeight = 38;
            if (_detailsActionsFlow != null)
            {
                var maxActions = new Size(availableWidth, 0);
                if (_detailsActionsFlow.MaximumSize != maxActions)
                {
                    _detailsActionsFlow.MaximumSize = maxActions;
                }

                UpdateDetailsActionsOverflowLayout(availableWidth);

                actionsHeight = Math.Max(
                    36,
                    _detailsActionsFlow.GetPreferredSize(new Size(availableWidth, 0)).Height);
            }

            var headerHeight = 30 + actionsHeight;
            if (Math.Abs(_detailsRootTable.RowStyles[0].Height - headerHeight) > 0.5f)
            {
                _detailsRootTable.RowStyles[0].Height = headerHeight;
            }

            var metaHeight = _isCompactDetailsLayout ? 374 : 236;
            var minDescriptionHeight = _isCompactDetailsLayout ? 230 : 120;
            var requiredHeight = headerHeight + metaHeight + minDescriptionHeight;
            var availableHeight = Math.Max(
                0,
                _detailsContainer.ClientSize.Height - _detailsContainer.Padding.Vertical);

            if (availableHeight < requiredHeight)
            {
                if (_detailsRootTable.Dock != DockStyle.Top)
                {
                    _detailsRootTable.Dock = DockStyle.Top;
                }

                if (_detailsRootTable.Height != requiredHeight)
                {
                    _detailsRootTable.Height = requiredHeight;
                }
            }
            else if (_detailsRootTable.Dock != DockStyle.Fill)
            {
                _detailsRootTable.Dock = DockStyle.Fill;
            }
        }

        private void UpdateSplitContainerBounds()
        {
            if (_splitContainer == null || _splitContainer.IsDisposed)
            {
                return;
            }

            var totalHeight = _splitContainer.Height;
            if (totalHeight <= 0)
            {
                return;
            }

            var available = totalHeight - _splitContainer.SplitterWidth;
            if (available <= 40)
            {
                _splitContainer.Panel1MinSize = 0;
                _splitContainer.Panel2MinSize = 0;
                return;
            }

            const int targetMin1 = 80;
            const int targetMin2 = 100;
            int min1;
            int min2;
            if (available >= targetMin1 + targetMin2)
            {
                min1 = targetMin1;
                min2 = targetMin2;
            }
            else
            {
                min1 = Math.Max(16, (available * 45) / 100);
                min2 = Math.Max(16, available - min1 - 1);
            }

            // Relax min sizes before clamping SplitterDistance to avoid InvalidOperationException.
            _splitContainer.Panel1MinSize = 0;
            _splitContainer.Panel2MinSize = 0;

            var maxDistance = Math.Max(min1, available - min2);
            var clampedDistance = Math.Max(min1, Math.Min(maxDistance, _splitContainer.SplitterDistance));
            if (_splitContainer.SplitterDistance != clampedDistance)
            {
                _splitContainer.SplitterDistance = clampedDistance;
            }

            _splitContainer.Panel1MinSize = min1;
            _splitContainer.Panel2MinSize = min2;
        }

        private void RestoreSelectionAfterViewSwitch(Issue savedIssue, int savedPosition)
        {
            var list = _bindingSource.List;
            if (list == null || list.Count == 0)
            {
                if (_issueCardList != null)
                {
                    _issueCardList.SelectedIndex = -1;
                }

                ShowSelectedIssue();
                return;
            }

            var targetIndex = -1;
            if (savedIssue != null)
            {
                for (var index = 0; index < list.Count; index++)
                {
                    if (list[index] is Issue item && item.Id == savedIssue.Id)
                    {
                        targetIndex = index;
                        break;
                    }
                }
            }

            if (targetIndex < 0 && savedPosition >= 0 && savedPosition < list.Count)
            {
                targetIndex = savedPosition;
            }

            if (targetIndex < 0)
            {
                targetIndex = 0;
            }

            _bindingSource.Position = targetIndex;
            SyncCardListSelection();
            if (_issuesGrid.Visible && targetIndex < _issuesGrid.Rows.Count)
            {
                var row = _issuesGrid.Rows[targetIndex];
                if (!row.Selected)
                {
                    _issuesGrid.ClearSelection();
                    row.Selected = true;
                }

                var colIndex = _issuesGrid.CurrentCell != null
                    ? _issuesGrid.CurrentCell.ColumnIndex
                    : 0;
                if (colIndex >= 0 && colIndex < _issuesGrid.ColumnCount)
                {
                    _issuesGrid.CurrentCell = row.Cells[colIndex];
                }
            }

            ShowSelectedIssue();
        }

        private void SyncCardListSelection()
        {
            if (_issueCardList == null)
            {
                return;
            }

            if (_bindingSource.Count == 0)
            {
                if (_issueCardList.SelectedIndex != -1)
                {
                    _issueCardList.SelectedIndex = -1;
                }

                return;
            }

            var targetIndex = _bindingSource.Position;
            if (targetIndex >= 0
                && targetIndex < _issueCardList.Items.Count
                && _issueCardList.SelectedIndex != targetIndex)
            {
                _issueCardList.SelectedIndex = targetIndex;
            }
        }

        private static Control CreateDetailField(
            string caption,
            Control value,
            out Label captionLabel)
        {
            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 6),
                RowCount = 2
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            captionLabel = UiTheme.CreateFieldCaption(caption);
            field.Controls.Add(captionLabel, 0, 0);
            value.Dock = DockStyle.Fill;
            value.Margin = new Padding(0);
            value.Font = UiTheme.BodyFont;
            value.ForeColor = UiTheme.Ink;
            field.Controls.Add(value, 0, 1);
            return field;
        }

        private Control CreateDescriptionField()
        {
            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                RowCount = 2
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _descriptionCaptionLabel = UiTheme.CreateFieldCaption(Loc.Get("Detail.Description"));
            field.Controls.Add(_descriptionCaptionLabel, 0, 0);

            var card = new Panel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
                Padding = new Padding(10, 8, 10, 8)
            };
            card.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            _descriptionValue.BackColor = UiTheme.SurfaceAlt;
            _descriptionValue.BorderStyle = BorderStyle.None;
            _descriptionValue.Dock = DockStyle.Fill;
            _descriptionValue.Font = UiTheme.BodyFont;
            _descriptionValue.ForeColor = UiTheme.Ink2;
            card.Controls.Add(_descriptionValue);
            field.Controls.Add(card, 0, 1);
            return field;
        }

        private Control CreateCommentsField()
        {
            UiTheme.StyleInput(_commentInputTextBox);
            var inputHeight = Math.Max(23, _commentInputTextBox.PreferredHeight);

            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                RowCount = 3
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, inputHeight + 6));

            _commentsCaptionLabel = UiTheme.CreateFieldCaption(Loc.Get("Detail.Comments"));
            field.Controls.Add(_commentsCaptionLabel, 0, 0);

            var card = new Panel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
                Padding = new Padding(10, 6, 10, 6)
            };
            card.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            _commentsHistoryBox.BackColor = UiTheme.SurfaceAlt;
            _commentsHistoryBox.BorderStyle = BorderStyle.None;
            _commentsHistoryBox.Dock = DockStyle.Fill;
            _commentsHistoryBox.Font = UiTheme.SmallFont;
            _commentsHistoryBox.ForeColor = UiTheme.Ink;
            card.Controls.Add(_commentsHistoryBox);
            field.Controls.Add(card, 0, 1);

            var inputRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                Padding = Padding.Empty,
                RowCount = 1
            };
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            inputRow.RowStyles.Add(new RowStyle(SizeType.Absolute, inputHeight));

            _commentInputTextBox.Dock = DockStyle.Fill;
            _commentInputTextBox.Margin = new Padding(0, 0, 6, 0);
            _commentInputTextBox.HandleCreated += (sender, args) =>
                SendMessage(
                    _commentInputTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Get("Detail.CommentPlaceholder"));

            UiTheme.StylePrimaryButton(_postCommentButton);
            _postCommentButton.AutoSize = true;
            _postCommentButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _postCommentButton.Dock = DockStyle.Fill;
            _postCommentButton.Margin = Padding.Empty;
            _postCommentButton.Padding = new Padding(10, 0, 10, 0);
            _postCommentButton.MinimumSize = new Size(64, inputHeight);
            _postCommentButton.MaximumSize = new Size(220, inputHeight);

            inputRow.Controls.Add(_commentInputTextBox, 0, 0);
            inputRow.Controls.Add(_postCommentButton, 1, 0);
            field.Controls.Add(inputRow, 0, 2);
            return field;
        }

        private static void DrawBottomBorder(Graphics graphics, Size clientSize)
        {
            UiTheme.DrawBottomBorder(graphics, clientSize);
        }

        private void IssuesGrid_CellPainting(
            object sender,
            DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex >= 0
                && _issuesGrid.Columns[e.ColumnIndex].Name == "Select")
            {
                if (e.RowIndex == -1)
                {
                    PaintSelectHeaderCell(e);
                    return;
                }

                if (e.RowIndex >= 0 && _issuesGrid.Rows[e.RowIndex].DataBoundItem is Issue selIssue)
                {
                    PaintSelectRowCell(e, _checkedIssueIds.Contains(selIssue.Id));
                    return;
                }
            }

            if (e.RowIndex < 0 || e.ColumnIndex < 0)
            {
                return;
            }

            var columnName = _issuesGrid.Columns[e.ColumnIndex].Name;
            var issue = _issuesGrid.Rows[e.RowIndex].DataBoundItem as Issue;
            if (issue == null)
            {
                return;
            }

            if (_issuesGrid.IsCurrentCellInEditMode
                && _issuesGrid.CurrentCellAddress.X == e.ColumnIndex
                && _issuesGrid.CurrentCellAddress.Y == e.RowIndex)
            {
                return;
            }

            switch (columnName)
            {
                case "Status":
                    PaintPillCell(
                        e,
                        IssueStatusDisplay.GetDisplayName(issue.Status),
                        UiTheme.GetStatusForeColor(issue.Status),
                        UiTheme.GetStatusBackColor(issue.Status));
                    break;
                case "Priority":
                    PaintPillCell(
                        e,
                        Loc.Priority(issue.Priority),
                        UiTheme.GetPriorityForeColor(issue.Priority),
                        UiTheme.GetPriorityBackColor(issue.Priority));
                    break;
                case "Assignee":
                    PaintAssigneeCell(e, issue.Assignee);
                    break;
                case "Due date":
                    PaintDueDateCell(e, issue);
                    break;
                case "Thumbnail":
                    PaintThumbnailCell(e, issue);
                    break;
            }
        }

        private void PaintPillCell(
            DataGridViewCellPaintingEventArgs e,
            string text,
            Color foreColor,
            Color backColor)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var font = UiTheme.SmallBoldFont;
            var textWidth = TextRenderer.MeasureText(text, font).Width;
            var width = Math.Max(36, Math.Min(e.CellBounds.Width - 12, textWidth + 22));
            var bounds = new Rectangle(
                e.CellBounds.X + 6,
                e.CellBounds.Y + ((e.CellBounds.Height - 22) / 2),
                width,
                22);
            UiTheme.DrawPill(e.Graphics, bounds, text, foreColor, backColor, font);
            e.Handled = true;
        }

        private void PaintSelectHeaderCell(DataGridViewCellPaintingEventArgs e)
        {
            e.PaintBackground(e.ClipBounds, false);
            var filteredCount = _bindingSource != null ? _bindingSource.Count : 0;
            var allSelected = filteredCount > 0 && AllFilteredIssuesChecked();
            var box = new Rectangle(
                e.CellBounds.X + ((e.CellBounds.Width - 15) / 2),
                e.CellBounds.Y + ((e.CellBounds.Height - 15) / 2),
                15,
                15);
            UiTheme.DrawCheckBox(e.Graphics, box, allSelected);
            e.Handled = true;
        }

        private void PaintSelectRowCell(DataGridViewCellPaintingEventArgs e, bool isChecked)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var box = new Rectangle(
                e.CellBounds.X + ((e.CellBounds.Width - 15) / 2),
                e.CellBounds.Y + ((e.CellBounds.Height - 15) / 2),
                15,
                15);
            UiTheme.DrawCheckBox(e.Graphics, box, isChecked);
            e.Handled = true;
        }

        private void PaintAssigneeCell(
            DataGridViewCellPaintingEventArgs e,
            string assignee)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var unassigned = string.IsNullOrWhiteSpace(assignee);
            var avatar = new Rectangle(
                e.CellBounds.X + 6,
                e.CellBounds.Y + ((e.CellBounds.Height - 22) / 2),
                22,
                22);
            using (var brush = new SolidBrush(
                unassigned ? UiTheme.NeutralSoft : Color.FromArgb(0xDC, 0xE7, 0xF5)))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(brush, avatar);
            }

            TextRenderer.DrawText(
                e.Graphics,
                UiTheme.GetInitials(assignee),
                UiTheme.MicroBoldFont,
                avatar,
                unassigned ? UiTheme.Ink3 : Color.FromArgb(0x1D, 0x4E, 0xD8),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            var textBounds = new Rectangle(
                avatar.Right + 6,
                e.CellBounds.Y,
                Math.Max(0, e.CellBounds.Right - avatar.Right - 10),
                e.CellBounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                unassigned ? Loc.Get("Common.Unassigned") : assignee,
                UiTheme.BodyFont,
                textBounds,
                unassigned ? UiTheme.Ink3 : UiTheme.Ink,
                TextFormatFlags.Left
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }

        private void PaintDueDateCell(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            if (!issue.DueDate.HasValue)
            {
                return;
            }

            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var overdue = IsOverdue(issue);
            TextRenderer.DrawText(
                e.Graphics,
                Loc.FormatShortDate(issue.DueDate.Value),
                overdue ? UiTheme.EmphasizedFont : UiTheme.BodyFont,
                new Rectangle(
                    e.CellBounds.X + 6,
                    e.CellBounds.Y,
                    Math.Max(0, e.CellBounds.Width - 10),
                    e.CellBounds.Height),
                overdue ? UiTheme.Danger : UiTheme.Ink,
                TextFormatFlags.Left
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis);
            e.Handled = true;
        }

        private void PaintThumbnailCell(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            if (!_issueThumbnails.ContainsKey(issue.Id))
            {
                PaintEmptyThumbnailCell(e, issue);
                return;
            }

            e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
            PaintThumbnailViewpointBadge(e, issue);
            e.Handled = true;
        }

        private void PaintEmptyThumbnailCell(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var box = new Rectangle(
                e.CellBounds.X + ((e.CellBounds.Width - 58) / 2),
                e.CellBounds.Y + ((e.CellBounds.Height - 34) / 2),
                58,
                34);
            using (var pen = new Pen(UiTheme.LineStrong) { DashStyle = DashStyle.Dash })
            {
                e.Graphics.DrawRectangle(pen, box);
            }

            TextRenderer.DrawText(
                e.Graphics,
                Loc.Get("Grid.NoImage"),
                UiTheme.SmallFont,
                box,
                UiTheme.Ink3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            PaintThumbnailViewpointBadge(e, issue);
            e.Handled = true;
        }

        private void PaintThumbnailViewpointBadge(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            var badgeRect = GetGridThumbnailViewpointBadgeRect(
                e.CellBounds,
                e.Graphics,
                issue,
                out var label);
            if (badgeRect.IsEmpty)
            {
                return;
            }

            var isPendingNwf = _nwfAutoSaveCoordinator != null && _nwfAutoSaveCoordinator.IsIssuePending(issue.Id);
            var isHovered = e.RowIndex == _hoveredGridViewpointRow;
            var prevSmoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color fillColor;
            Color borderColor;
            Color foreColor;
            if (isPendingNwf)
            {
                fillColor = isHovered ? Color.FromArgb(0xFB, 0xE6, 0xC4) : Color.FromArgb(245, 0xFD, 0xF3, 0xE3);
                borderColor = Color.FromArgb(0xF5, 0x9E, 0x0B);
                foreColor = UiTheme.Warn;
            }
            else
            {
                fillColor = isHovered ? UiTheme.Brand : Color.FromArgb(230, UiTheme.BrandDark);
                borderColor = isHovered ? UiTheme.Surface : Color.FromArgb(210, 255, 255, 255);
                foreColor = UiTheme.Surface;
            }

            using (var path = UiTheme.CreateRoundedRectangle(badgeRect, 3))
            {
                using (var fill = new SolidBrush(fillColor))
                {
                    e.Graphics.FillPath(fill, path);
                }

                using (var border = new Pen(borderColor, 1F))
                {
                    e.Graphics.DrawPath(border, path);
                }
            }

            e.Graphics.SmoothingMode = prevSmoothing;
            TextRenderer.DrawText(
                e.Graphics,
                label,
                UiTheme.MicroBoldFont,
                badgeRect,
                foreColor,
                TextFormatFlags.HorizontalCenter
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPadding
                    | TextFormatFlags.NoPrefix);
        }

        private Rectangle GetGridThumbnailViewpointBadgeRect(
            Rectangle cellBounds,
            Graphics graphics,
            Issue issue,
            out string label)
        {
            label = string.Empty;
            if (!IssueViewpointNavigation.CanNavigateToIssueViewpoint(issue)
                || cellBounds.Width < 20
                || cellBounds.Height < 20)
            {
                return Rectangle.Empty;
            }

            var hasThumbnail = _issueThumbnails.TryGetValue(issue.Id, out var thumbnail)
                && thumbnail != null
                && thumbnail.Width > 0
                && thumbnail.Height > 0;
            Rectangle anchorBounds;
            if (hasThumbnail)
            {
                var availW = Math.Max(1, cellBounds.Width - 2);
                var availH = Math.Max(1, cellBounds.Height - 2);
                var zoomScale = Math.Min((double)availW / thumbnail.Width, (double)availH / thumbnail.Height);
                var drawW = Math.Max(1, (int)Math.Round(thumbnail.Width * zoomScale));
                var drawH = Math.Max(1, (int)Math.Round(thumbnail.Height * zoomScale));
                anchorBounds = new Rectangle(
                    cellBounds.X + ((cellBounds.Width - drawW) / 2),
                    cellBounds.Y + ((cellBounds.Height - drawH) / 2),
                    drawW,
                    drawH);
            }
            else
            {
                anchorBounds = cellBounds;
            }

            var sizeIndex = _gridSizeSelector != null ? Math.Max(0, _gridSizeSelector.SelectedIndex) : 1;
            var edgeMargin = hasThumbnail ? 2 : 3;
            int badgeWidth;
            int badgeHeight;
            if (sizeIndex == 2)
            {
                // Large grid: Option A compact pill ("View ↗" / "ดู ↗", 17px tall).
                var fullLabel = Loc.Get("Card.ViewBadge");
                var measuredWidth = TextRenderer.MeasureText(
                    graphics,
                    fullLabel,
                    UiTheme.MicroBoldFont,
                    Size.Empty,
                    TextFormatFlags.NoPadding).Width + 8;
                badgeHeight = 17;
                if (anchorBounds.Width >= measuredWidth + (edgeMargin * 2) + 4
                    && anchorBounds.Height >= badgeHeight + (edgeMargin * 2))
                {
                    label = fullLabel;
                    badgeWidth = measuredWidth;
                }
                else
                {
                    label = "↗";
                    badgeWidth = 20;
                }
            }
            else
            {
                // Small & Medium grids: Option C icon-only ("↗", 22x18px).
                label = "↗";
                badgeWidth = 22;
                badgeHeight = 18;
            }

            var clampedWidth = Math.Min(badgeWidth, Math.Max(1, cellBounds.Width - 2));
            var clampedHeight = Math.Min(badgeHeight, Math.Max(1, cellBounds.Height - 2));
            var x = Math.Max(cellBounds.X + 1, anchorBounds.Right - clampedWidth - edgeMargin);
            var y = Math.Max(cellBounds.Y + 1, anchorBounds.Bottom - clampedHeight - edgeMargin);
            return new Rectangle(x, y, clampedWidth, clampedHeight);
        }

        private static DataGridViewPaintParts GetBackgroundPaintParts()
        {
            return DataGridViewPaintParts.Background
                | DataGridViewPaintParts.SelectionBackground
                | DataGridViewPaintParts.Border;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Closed;
        }
    }
}
