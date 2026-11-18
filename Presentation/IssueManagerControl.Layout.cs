using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private Button _languageToggleButton;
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
        private Label _descriptionCaptionLabel;

        private static string GetLanguageToggleButtonText()
        {
            return Loc.IsThai ? "ไทย / EN" : "EN / ไทย";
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
            _statusStorageLabel = new ToolStripStatusLabel
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = UiTheme.Ink3,
                Text = Localization.Loc.Get("Header.StorageBadge")
            };
            statusStrip.Items.Add(_statusStorageLabel);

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
                    ShowSelectedIssue();
                }
            };
            _issueCardList.SelectedIndexChanged += (sender, args) =>
            {
                if (!_suppressSelectionUpdates)
                {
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
                Height = 26,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(8, 0, 8, 0)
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
                Margin = new Padding(0, 2, 8, 2),
                Text = Localization.Loc.Get("Storage.BadgeLocal")
            };

            _languageToggleButton = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Brand,
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false,
                Margin = new Padding(0),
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
            headerRightPanel.Controls.Add(_languageToggleButton);

            layout.Controls.Add(_modelLabel, 0, 0);
            layout.Controls.Add(headerRightPanel, 1, 0);
            header.Controls.Add(layout);
            return header;
        }

        private Control CreateToolbarBar()
        {
            _toolbarBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(6, 4, 6, 4),
                Margin = new Padding(0),
                WrapContents = true
            };
            _toolbarBar.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                _toolbarBar.ClientSize);

            _toolbarBar.Controls.Add(
                CreateSplitButtonPair(_newButton, _newDropdownButton, new Padding(0, 1, 2, 1)));
            _toolbarBar.Controls.Add(_importButton);
            _toolbarBar.Controls.Add(_exportButton);
            _toolbarBar.Controls.Add(CreateToolbarSeparator());
            _toolbarBar.Controls.Add(_dashboardButton);
            _toolbarBar.Controls.Add(_toolsButton);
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
            _savedViewsBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0),
                Padding = new Padding(8, 5, 8, 5)
            };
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

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.BrandSoft,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _batchCountBadge = new Label
            {
                AutoSize = true,
                BackColor = UiTheme.Brand,
                ForeColor = Color.White,
                Font = UiTheme.SmallBoldFont,
                Padding = new Padding(8, 4, 8, 4),
                Margin = new Padding(0, 2, 8, 2),
                UseMnemonic = false
            };

            _batchEditButton = new Button
            {
                Text = Localization.Loc.Get("Batch.Edit"),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(124, 26),
                Margin = new Padding(0, 1, 6, 1)
            };
            _batchEditButton.Click += BatchEditButton_Click;

            _batchPublishButton = new Button
            {
                Text = Localization.Loc.Get("Batch.PublishDrafts"),
                AutoSize = true,
                Margin = new Padding(0, 1, 6, 1)
            };
            _batchPublishButton.Click += BatchPublishButton_Click;

            _batchReportButton = new Button
            {
                Text = Localization.Loc.Get("Batch.ReportSelected"),
                AutoSize = true,
                Margin = new Padding(0, 1, 6, 1)
            };
            _batchReportButton.Click += (s, e) => OpenReportBuilderDialog(ReportScope.Selected);

            _batchDeleteButton = new Button
            {
                Text = Localization.Loc.Get("Batch.DeleteSelected"),
                AutoSize = true,
                Margin = new Padding(0, 1, 6, 1)
            };
            _batchDeleteButton.Click += BatchDeleteButton_Click;

            _batchClearButton = new Button
            {
                Text = Localization.Loc.Get("Batch.Clear"),
                AutoSize = true,
                Margin = new Padding(0, 1, 0, 1)
            };
            _batchClearButton.Click += (s, e) => ClearCheckedIssues();

            UiTheme.StylePrimaryButton(_batchEditButton);
            UiTheme.StyleActionButton(_batchPublishButton);
            UiTheme.StyleActionButton(_batchReportButton);
            UiTheme.StyleDangerButton(_batchDeleteButton);
            UiTheme.StyleActionButton(_batchClearButton);

            flow.Controls.Add(_batchCountBadge);
            flow.Controls.Add(_batchEditButton);
            flow.Controls.Add(_batchPublishButton);
            flow.Controls.Add(_batchReportButton);
            flow.Controls.Add(_batchDeleteButton);
            flow.Controls.Add(_batchClearButton);
            _batchActionBar.Controls.Add(flow);
            return _batchActionBar;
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

            // Row 0: Search input (flex full width) + Refresh button (height 26px)
            var searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4),
                Padding = new Padding(0),
                BackColor = Color.Transparent
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28F));
            searchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var searchBox = CreateSearchBox();
            searchBox.Dock = DockStyle.Fill;
            searchBox.Margin = new Padding(0, 0, 4, 0);

            _refreshButton.Dock = DockStyle.Fill;
            _refreshButton.Margin = new Padding(0);

            searchRow.Controls.Add(searchBox, 0, 0);
            searchRow.Controls.Add(_refreshButton, 1, 0);

            // Row 1: Filter pills & View options (FlowLayoutPanel with WrapContents)
            _filterOptionsRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _statusFilter.Margin = new Padding(0, 1, 3, 1);
            _priorityFilter.Margin = new Padding(0, 1, 3, 1);
            _assigneeFilter.Margin = new Padding(0, 1, 3, 1);
            _dueFilter.Margin = new Padding(0, 1, 3, 1);
            _sourceFilter.Margin = new Padding(0, 1, 3, 1);
            _typeFilter.Margin = new Padding(0, 1, 3, 1);
            _visibilityFilter.Margin = new Padding(0, 1, 3, 1);
            _watchersFilter.Margin = new Padding(0, 1, 5, 1);
            _viewMenuButton.Margin = new Padding(0, 1, 3, 1);
            _resetFiltersButton.Margin = new Padding(0, 1, 0, 1);

            _filterOptionsRow.Controls.Add(_statusFilter);
            _filterOptionsRow.Controls.Add(_priorityFilter);
            _filterOptionsRow.Controls.Add(_assigneeFilter);
            _filterOptionsRow.Controls.Add(_dueFilter);
            _filterOptionsRow.Controls.Add(_sourceFilter);
            _filterOptionsRow.Controls.Add(_typeFilter);
            _filterOptionsRow.Controls.Add(_visibilityFilter);
            _filterOptionsRow.Controls.Add(_watchersFilter);
            _filterOptionsRow.Controls.Add(_viewMenuButton);
            _filterOptionsRow.Controls.Add(_resetFiltersButton);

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
            _visibilityFilter.Click += VisibilityFilter_Click;
            _watchersFilter.Click += WatchersFilter_Click;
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
                WrapContents = true
            };
            UiTheme.StyleDangerButton(_deleteButton);
            foreach (var button in new[]
            {
                _editButton,
                _historyButton,
                _issueImagesButton,
                _issueAttachmentsButton,
                _saveViewpointButton,
                _goToViewpointButton,
                _highlightClashButton,
                _isolateClashButton,
                _deleteButton
            })
            {
                button.Margin = new Padding(0, 2, 6, 2);
            }

            _detailsActionsFlow.Controls.Add(_editButton);
            _detailsActionsFlow.Controls.Add(_historyButton);
            _detailsActionsFlow.Controls.Add(_issueImagesButton);
            _detailsActionsFlow.Controls.Add(_issueAttachmentsButton);
            _detailsActionsFlow.Controls.Add(_saveViewpointButton);
            _detailsActionsFlow.Controls.Add(_goToViewpointButton);
            _detailsActionsFlow.Controls.Add(_highlightClashButton);
            _detailsActionsFlow.Controls.Add(_isolateClashButton);
            _detailsActionsFlow.Controls.Add(
                CreateSplitButtonPair(_setPinButton, _setPinDropdownButton, new Padding(0, 2, 6, 2)));
            _detailsActionsFlow.Controls.Add(_deleteButton);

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
            _rootCauseField = CreateDetailField(Localization.Loc.Get("Detail.RootCause"), _rootCauseComboBox, out _rootCauseCaptionLabel);
            _customFieldsField = CreateDetailField(Localization.Loc.Get("Detail.CustomFields"), _customFieldsValue, out _customFieldsCaptionLabel);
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

                _detailsBodyTable.RowCount = 9;
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

                _detailsBodyTable.Controls.Add(_levelField, 0, 0);
                _detailsBodyTable.Controls.Add(_locationField, 1, 0);
                _detailsBodyTable.Controls.Add(_typeField, 0, 1);
                _detailsBodyTable.Controls.Add(_rootCauseField, 1, 1);
                _detailsBodyTable.Controls.Add(_assigneeField, 0, 2);
                _detailsBodyTable.Controls.Add(_watchersField, 1, 2);
                _detailsBodyTable.Controls.Add(_startDateField, 0, 3);
                _detailsBodyTable.Controls.Add(_dueDateField, 1, 3);
                _detailsBodyTable.Controls.Add(_createdField, 0, 4);
                _detailsBodyTable.Controls.Add(_updatedField, 1, 4);
                _detailsBodyTable.Controls.Add(_sourceField, 0, 5);
                _detailsBodyTable.SetColumnSpan(_sourceField, 2);
                _detailsBodyTable.Controls.Add(_customFieldsField, 0, 6);
                _detailsBodyTable.SetColumnSpan(_customFieldsField, 2);
                _detailsBodyTable.Controls.Add(_descriptionField, 0, 7);
                _detailsBodyTable.SetColumnSpan(_descriptionField, 2);
                _detailsBodyTable.Controls.Add(_commentsField, 0, 8);
                _detailsBodyTable.SetColumnSpan(_commentsField, 2);
            }
            else
            {
                _detailsBodyTable.ColumnCount = 4;
                for (var index = 0; index < 4; index++)
                {
                    _detailsBodyTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                }

                _detailsBodyTable.RowCount = 5;
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                _detailsBodyTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                _detailsBodyTable.Controls.Add(_levelField, 0, 0);
                _detailsBodyTable.Controls.Add(_locationField, 1, 0);
                _detailsBodyTable.Controls.Add(_assigneeField, 2, 0);
                _detailsBodyTable.Controls.Add(_watchersField, 3, 0);
                _detailsBodyTable.Controls.Add(_typeField, 0, 1);
                _detailsBodyTable.Controls.Add(_startDateField, 1, 1);
                _detailsBodyTable.Controls.Add(_dueDateField, 2, 1);
                _detailsBodyTable.Controls.Add(_rootCauseField, 3, 1);
                _detailsBodyTable.Controls.Add(_createdField, 0, 2);
                _detailsBodyTable.Controls.Add(_updatedField, 1, 2);
                _detailsBodyTable.Controls.Add(_sourceField, 2, 2);
                _detailsBodyTable.SetColumnSpan(_sourceField, 2);
                _detailsBodyTable.Controls.Add(_customFieldsField, 0, 3);
                _detailsBodyTable.SetColumnSpan(_customFieldsField, 4);
                _detailsBodyTable.Controls.Add(_descriptionField, 0, 4);
                _detailsBodyTable.SetColumnSpan(_descriptionField, 2);
                _detailsBodyTable.Controls.Add(_commentsField, 2, 4);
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
                var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
                if (width <= 0)
                {
                    return;
                }

                if (_toolbarBar != null)
                {
                    var maxToolbar = new Size(Math.Max(120, width), 0);
                    if (_toolbarBar.MaximumSize != maxToolbar)
                    {
                        _toolbarBar.MaximumSize = maxToolbar;
                    }
                }

                if (_filterOptionsRow != null)
                {
                    var maxFilter = new Size(Math.Max(120, width - 12), 0);
                    if (_filterOptionsRow.MaximumSize != maxFilter)
                    {
                        _filterOptionsRow.MaximumSize = maxFilter;
                    }
                }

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
                UpdateSplitContainerBounds();
            }
            finally
            {
                _isApplyingResponsiveLayout = false;
            }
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

                actionsHeight = Math.Max(
                    36,
                    _detailsActionsFlow.GetPreferredSize(new Size(availableWidth, 0)).Height);
            }

            var headerHeight = 30 + actionsHeight;
            if (Math.Abs(_detailsRootTable.RowStyles[0].Height - headerHeight) > 0.5f)
            {
                _detailsRootTable.RowStyles[0].Height = headerHeight;
            }

            var metaHeight = _isCompactDetailsLayout ? 328 : 190;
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
            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                RowCount = 3
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            _commentsCaptionLabel = UiTheme.CreateFieldCaption(Loc.Get("Detail.Comments"));
            field.Controls.Add(_commentsCaptionLabel, 0, 0);

            var card = new Panel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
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
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 1
            };
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            UiTheme.StyleInput(_commentInputTextBox);
            _commentInputTextBox.Dock = DockStyle.Fill;
            _commentInputTextBox.Margin = new Padding(0, 1, 6, 0);
            _commentInputTextBox.HandleCreated += (sender, args) =>
                SendMessage(
                    _commentInputTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    Loc.Get("Detail.CommentPlaceholder"));

            UiTheme.StylePrimaryButton(_postCommentButton);
            _postCommentButton.Dock = DockStyle.Fill;
            _postCommentButton.Margin = new Padding(0);
            _postCommentButton.MinimumSize = new Size(56, 24);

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

            var isHovered = e.RowIndex == _hoveredGridViewpointRow;
            var prevSmoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var fillColor = isHovered ? UiTheme.Brand : Color.FromArgb(230, UiTheme.BrandDark);
            var borderColor = isHovered ? UiTheme.Surface : Color.FromArgb(210, 255, 255, 255);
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
                UiTheme.Surface,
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
            if (issue == null
                || string.IsNullOrWhiteSpace(issue.ViewpointReference)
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
