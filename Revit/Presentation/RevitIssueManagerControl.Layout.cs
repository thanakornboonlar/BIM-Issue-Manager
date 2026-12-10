using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    internal sealed partial class RevitIssueManagerControl
    {
        private ToolTip _toolTip = new ToolTip();
        private Panel _headerPanel;
        private Panel _headerTopRow;
        private Panel _headerStatusRow;
        private Panel _brandMarkPanel;
        private Label _brandLabel;
        private Label _docNameLabel;
        private PillLabel _coordBadge;
        private PillLabel _syncBadge;
        private string _accountFullText = string.Empty;
        private string _accountCompactText = string.Empty;

        private Panel _toolbarPanel;
        private Button _newIssueButton;
        private Button _newIssueDropdownButton;
        private ContextMenuStrip _newIssueMenu;
        private Button _syncNowButton;
        private Button _cloudSyncButton;
        private Button _oneDriveButton;
        private Button _pushpinsButton;
        private Button _pickPinButton;
        private ActivityBellButton _activityBellButton;
        private Button _accountButton;
        private Button _languageToggleButton;
        private Button _settingsButton;
        private Button _toolbarMoreButton;
        private ContextMenuStrip _toolbarOverflowMenu;

        private Panel _connectBannerPanel;
        private Label _connectBannerLabel;
        private Button _connectBannerButton;

        private Panel _quickViewPanel;
        private Button _quickAllButton;
        private Button _quickMineButton;
        private Button _quickWatchingButton;
        private Button _quickOpenButton;
        private Button _quickReviewButton;
        private Button _quickMoreButton;
        private ContextMenuStrip _quickOverflowMenu;

        private Panel _filterPanel;
        private TextBox _searchBox;
        private Button _clearSearchButton;
        private ComboBox _statusFilterCombo;
        private ComboBox _priorityFilterCombo;
        private ComboBox _sourceFilterCombo;
        private Label _countStatusLabel;

        private SplitContainer _splitContainer;
        private IssueCardListBox _issueCardList;
        private ContextMenuStrip _cardContextMenu;

        private Panel _detailHostPanel;
        private Panel _detailEmptyPanel;
        private Label _detailEmptyLabel;
        private Panel _detailContentPanel;

        private Label _detailIdLabel;
        private Label _detailTitleLabel;
        private PillLabel _detailDraftPill;
        private PillLabel _detailStatusPill;
        private PillLabel _detailPriorityPill;
        private ContextMenuStrip _statusChangeMenu;

        private Panel _actionBarPanel;
        private Button _zoom3dButton;
        private Button _sectionBoxButton;
        private Button _sectionBoxDropdownButton;
        private ContextMenuStrip _sectionBoxMenu;
        private Button _publishDraftButton;
        private Button _editIssueButton;
        private Button _selectElementsButton;
        private Button _capture3dButton;
        private Button _photosButton;
        private Button _attachmentsButton;
        private Button _copyIdsButton;
        private Button _historyButton;
        private Button _deleteIssueButton;
        private Button _actionMoreButton;
        private ContextMenuStrip _actionOverflowMenu;

        private Panel _elementsPanel;
        private Label _elementsCaptionLabel;
        private FlowLayoutPanel _elementChipsFlow;
        private Label _noElementsLabel;

        private Label _detailMetaLabel;
        private TextBox _detailDescriptionBox;

        private Panel _commentsPanel;
        private Label _commentsCaptionLabel;
        private TextBox _commentsFeedBox;
        private TextBox _replyBox;
        private Button _attachPhotoButton;
        private Button _sendReplyButton;

        private Label _toastLabel;

        private void BuildLayout()
        {
            SuspendLayout();
            BackColor = UiTheme.Canvas;
            Font = UiTheme.BodyFont;
            Size = new Size(420, 680);
            MinimumSize = new Size(280, 320);

            BuildHeaderBar();
            BuildToolbar();
            BuildConnectBanner();
            BuildQuickViewBar();
            BuildFilterBar();
            BuildSplitContent();

            // Dock Top controls in reverse bottom-to-top add order so top docking stacks cleanly.
            Controls.Add(_splitContainer);
            Controls.Add(_filterPanel);
            Controls.Add(_quickViewPanel);
            Controls.Add(_connectBannerPanel);
            Controls.Add(_toolbarPanel);
            Controls.Add(_headerPanel);

            UiTheme.ConfigureRichToolTip(_toolTip);
            Resize += (s, e) => ApplyResponsiveLayouts();
            ResumeLayout(false);
            PerformLayout();
        }

        private void BuildHeaderBar()
        {
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiTheme.Ink,
                Padding = Padding.Empty
            };

            _headerTopRow = new Panel
            {
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = UiTheme.Ink,
                Padding = Padding.Empty
            };

            _brandMarkPanel = new Panel
            {
                Size = new Size(20, 20),
                Location = new Point(10, 7),
                BackColor = Color.Transparent
            };
            _brandMarkPanel.Paint += (s, e) =>
            {
                var prevSmoothing = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = UiTheme.CreateRoundedRectangle(new Rectangle(0, 0, 19, 19), 5))
                    using (var brush = new SolidBrush(UiTheme.Brand))
                    {
                        e.Graphics.FillPath(brush, path);
                    }

                    TextRenderer.DrawText(
                        e.Graphics,
                        "B",
                        UiTheme.SmallBoldFont,
                        new Rectangle(0, 0, 20, 20),
                        Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                finally
                {
                    e.Graphics.SmoothingMode = prevSmoothing;
                }
            };

            _brandLabel = new Label
            {
                Text = "BIM Issues",
                Font = UiTheme.SmallBoldFont,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                Height = 18,
                UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _activityBellButton = new ActivityBellButton();
            _activityBellButton.Click += (s, e) => ToggleActivityPopover();

            _accountFullText = Loc.Get("Auth.HeaderSignInPill");
            _accountCompactText = _accountFullText;

            _accountButton = new Button
            {
                AutoSize = false,
                AutoEllipsis = true,
                Height = 22,
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false,
                Padding = new Padding(6, 0, 6, 0),
                Margin = new Padding(0),
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false,
                Text = _accountFullText
            };
            _accountButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            _accountButton.FlatAppearance.BorderSize = 1;
            _accountButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _accountButton.Click += (s, e) => OpenDesktopSignInDialog();

            _languageToggleButton = new Button
            {
                AutoSize = false,
                Size = new Size(34, 22),
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand,
                TabStop = false,
                Padding = new Padding(0),
                Margin = new Padding(0),
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false,
                Text = Loc.ShortLanguageCode
            };
            _languageToggleButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            _languageToggleButton.FlatAppearance.BorderSize = 1;
            _languageToggleButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _languageToggleButton.Click += (s, e) => Loc.ToggleLanguage(true);

            _headerTopRow.Controls.Add(_brandMarkPanel);
            _headerTopRow.Controls.Add(_brandLabel);
            _headerTopRow.Controls.Add(_activityBellButton);
            _headerTopRow.Controls.Add(_accountButton);
            _headerTopRow.Controls.Add(_languageToggleButton);

            _headerStatusRow = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.SurfaceAlt,
                Padding = Padding.Empty
            };
            _headerStatusRow.Paint += (s, e) =>
            {
                using (var borderPen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(borderPen, 0, _headerStatusRow.Height - 1, _headerStatusRow.Width, _headerStatusRow.Height - 1);
                }
            };

            _docNameLabel = new Label
            {
                Text = "—",
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                Height = 18,
                UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _coordBadge = new PillLabel
            {
                Height = 20,
                Cursor = Cursors.Hand
            };
            _coordBadge.Click += (s, e) =>
            {
                if (ShouldShowLegacyOneDriveUi()) ShowOneDriveChannelDialog();
                else ShowCloudSyncDialog();
            };

            _syncBadge = new PillLabel
            {
                Height = 20,
                Cursor = Cursors.Hand
            };
            _syncBadge.Click += (s, e) =>
            {
                if (_cloudSyncCoordinator != null && _cloudSyncCoordinator.PendingConflictCount > 0)
                {
                    ResolveNextCloudConflict();
                }
                else if (_syncCoordinator == null && _cloudSyncCoordinator == null)
                {
                    ShowCloudSyncDialog();
                }
                else
                {
                    TriggerSyncNow(showFeedbackDialog: false);
                }
            };

            _headerStatusRow.Controls.Add(_docNameLabel);
            _headerStatusRow.Controls.Add(_coordBadge);
            _headerStatusRow.Controls.Add(_syncBadge);

            // Add Fill control before Top control so WinForms docks _headerTopRow above _headerStatusRow.
            _headerPanel.Controls.Add(_headerStatusRow);
            _headerPanel.Controls.Add(_headerTopRow);
            _headerPanel.Resize += (s, e) => ArrangeHeaderBadges();
        }

        private void BuildToolbar()
        {
            _toolbarPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = UiTheme.Surface,
                Padding = new Padding(8, 4, 8, 4)
            };
            _toolbarPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _toolbarPanel.ClientSize);

            _newIssueButton = new Button { Text = Loc.Get("RevitNew.Button"), UseMnemonic = false };
            UiTheme.StylePrimaryButton(_newIssueButton);
            _newIssueButton.Click += (s, e) => StartNewIssueFromRevit(HostNewIssueCaptureMode.SmartAuto);

            _newIssueDropdownButton = new Button { Text = "▾", UseMnemonic = false };
            UiTheme.StylePrimaryButton(_newIssueDropdownButton);
            _newIssueDropdownButton.AutoSize = false;
            _newIssueDropdownButton.Padding = Padding.Empty;
            _newIssueDropdownButton.Size = new Size(22, 26);
            _newIssueDropdownButton.Click += (s, e) => ShowNewIssueMenu();
            _newIssueMenu = new ContextMenuStrip { Font = UiTheme.BodyFont, ShowImageMargin = false };

            _syncNowButton = new Button { Text = Loc.Get("Revit.SyncNowButton") };
            UiTheme.StyleActionButton(_syncNowButton);
            _syncNowButton.Click += (s, e) => TriggerSyncNow(showFeedbackDialog: false);

            _cloudSyncButton = new Button
            {
                Text = Loc.Get("Revit.CloudSyncButton"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_cloudSyncButton);
            _cloudSyncButton.Click += (s, e) => ShowCloudSyncDialog();

            _oneDriveButton = new Button { Text = Loc.Get("Revit.OneDriveFolderButton") };
            UiTheme.StyleActionButton(_oneDriveButton);
            _oneDriveButton.Click += (s, e) => ShowOneDriveChannelDialog();

            _pushpinsButton = new Button { Text = Loc.Get("Revit.PushpinsOnButton") };
            UiTheme.StyleFilterButton(_pushpinsButton, _bridge.PushpinsVisible);
            _pushpinsButton.Click += (s, e) => TogglePushpins();

            _pickPinButton = new Button { Text = Loc.Get("Revit.PickPinButton") };
            UiTheme.StyleActionButton(_pickPinButton);
            _pickPinButton.Click += (s, e) => PickPushpinFromViewport();

            _settingsButton = new Button { Text = Loc.Get("Revit.SettingsButton") };
            UiTheme.StyleActionButton(_settingsButton);
            _settingsButton.Click += (s, e) => OpenSettingsDialog();

            _toolbarMoreButton = new Button { Text = Loc.Get("Revit.MoreButton") };
            UiTheme.StyleActionButton(_toolbarMoreButton);
            _toolbarMoreButton.Click += (s, e) => ShowToolbarOverflowMenu();

            _toolbarOverflowMenu = new ContextMenuStrip();

            _toolbarPanel.Controls.Add(_newIssueButton);
            _toolbarPanel.Controls.Add(_newIssueDropdownButton);
            _toolbarPanel.Controls.Add(_syncNowButton);
            _toolbarPanel.Controls.Add(_cloudSyncButton);
            _toolbarPanel.Controls.Add(_oneDriveButton);
            _toolbarPanel.Controls.Add(_pushpinsButton);
            _toolbarPanel.Controls.Add(_pickPinButton);
            _toolbarPanel.Controls.Add(_settingsButton);
            _toolbarPanel.Controls.Add(_toolbarMoreButton);
        }

        private void BuildConnectBanner()
        {
            _connectBannerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 58,
                BackColor = UiTheme.WarnSoft,
                Padding = new Padding(10, 6, 10, 6),
                Visible = false
            };
            _connectBannerPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _connectBannerPanel.ClientSize);

            _connectBannerLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Warn,
                Text = Loc.Get("Revit.ConnectBannerText"),
                UseMnemonic = false
            };

            var btnHost = new Panel
            {
                Dock = DockStyle.Right,
                Width = 204,
                BackColor = Color.Transparent,
                Padding = new Padding(6, 8, 0, 8)
            };

            _connectBannerButton = new Button
            {
                Text = Loc.Get("Revit.ConnectBannerCloudButton"),
                Dock = DockStyle.Fill,
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_connectBannerButton);
            _connectBannerButton.AutoSize = false;
            _connectBannerButton.Click += (s, e) => ShowCloudSyncDialog();
            btnHost.Controls.Add(_connectBannerButton);

            _connectBannerPanel.Controls.Add(_connectBannerLabel);
            _connectBannerPanel.Controls.Add(btnHost);
        }

        private void BuildQuickViewBar()
        {
            _quickViewPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(8, 3, 8, 3)
            };
            _quickViewPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _quickViewPanel.ClientSize);

            _quickAllButton = CreateQuickPill(QuickViewMode.All);
            _quickMineButton = CreateQuickPill(QuickViewMode.MyIssues);
            _quickWatchingButton = CreateQuickPill(QuickViewMode.Watching);
            _quickOpenButton = CreateQuickPill(QuickViewMode.Open);
            _quickReviewButton = CreateQuickPill(QuickViewMode.InReview);

            _quickMoreButton = new Button { Text = "▾" };
            UiTheme.StyleFilterButton(_quickMoreButton, false);
            _quickMoreButton.MinimumSize = new Size(30, 26);
            _quickMoreButton.Visible = false;
            _quickMoreButton.Click += (s, e) => ShowQuickOverflowMenu();
            _quickOverflowMenu = new ContextMenuStrip();

            _quickViewPanel.Controls.Add(_quickAllButton);
            _quickViewPanel.Controls.Add(_quickMineButton);
            _quickViewPanel.Controls.Add(_quickWatchingButton);
            _quickViewPanel.Controls.Add(_quickOpenButton);
            _quickViewPanel.Controls.Add(_quickReviewButton);
            _quickViewPanel.Controls.Add(_quickMoreButton);
        }

        private Button CreateQuickPill(QuickViewMode mode)
        {
            var btn = new Button { Tag = mode };
            UiTheme.StyleFilterButton(btn, mode == _activeQuickView);
            btn.Click += (s, e) => SetQuickView(mode);
            return btn;
        }

        private void BuildFilterBar()
        {
            _filterPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 82,
                BackColor = UiTheme.Surface,
                Padding = new Padding(8, 6, 8, 4)
            };
            _filterPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _filterPanel.ClientSize);

            var searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                ColumnCount = 2,
                RowCount = 1
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));

            _searchBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 1, 4, 0)
            };
            UiTheme.StyleInput(_searchBox);
            ApplyPlaceholder(_searchBox, Loc.Get("Revit.SearchPlaceholder"));
            _searchBox.TextChanged += (s, e) =>
            {
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            };

            _clearSearchButton = new Button
            {
                Text = "×",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 1, 0, 0)
            };
            UiTheme.StyleActionButton(_clearSearchButton);
            _clearSearchButton.AutoSize = false;
            _clearSearchButton.Click += (s, e) => _searchBox.Text = string.Empty;

            searchRow.Controls.Add(_searchBox, 0, 0);
            searchRow.Controls.Add(_clearSearchButton, 1, 0);

            var dropdownRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 4, 0, 0)
            };
            dropdownRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            dropdownRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            dropdownRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));

            _statusFilterCombo = CreateFilterCombo(0);
            _priorityFilterCombo = CreateFilterCombo(4);
            _sourceFilterCombo = CreateFilterCombo(0);

            dropdownRow.Controls.Add(_statusFilterCombo, 0, 0);
            dropdownRow.Controls.Add(_priorityFilterCombo, 1, 0);
            dropdownRow.Controls.Add(_sourceFilterCombo, 2, 0);

            _countStatusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 16,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            _filterPanel.Controls.Add(_countStatusLabel);
            _filterPanel.Controls.Add(dropdownRow);
            _filterPanel.Controls.Add(searchRow);
        }

        private ComboBox CreateFilterCombo(int rightMargin)
        {
            var combo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 2, rightMargin, 0)
            };
            UiTheme.StyleInput(combo);
            combo.SelectedIndexChanged += (s, e) =>
            {
                if (!_suppressFilterEvents)
                {
                    RefreshFilteredList();
                }
            };
            return combo;
        }

        private void BuildSplitContent()
        {
            _splitContainer = new SplitContainer
            {
                Size = new Size(420, 500),
                Orientation = Orientation.Horizontal,
                Dock = DockStyle.Fill,
                SplitterWidth = 5,
                BackColor = UiTheme.Line
            };
            try
            {
                _splitContainer.Panel1MinSize = 60;
                _splitContainer.Panel2MinSize = 80;
                _splitContainer.SplitterDistance = 210;
            }
            catch
            {
            }

            _issueCardList = new IssueCardListBox(GetIssueThumbnail, GetIssueCommentCount)
            {
                Dock = DockStyle.Fill
            };
            _issueCardList.SetActivityProviders(GetIssueLatestActivity, GetIssueUnreadBadge);
            _issueCardList.SelectedIndexChanged += (s, e) => OnSelectedIssueChanged();
            _issueCardList.MouseDown += IssueCardList_MouseDown;
            _issueCardList.MouseUp += IssueCardList_MouseUp;
            _issueCardList.MouseDoubleClick += IssueCardList_MouseDoubleClick;
            _cardContextMenu = new ContextMenuStrip { Font = UiTheme.BodyFont };
            _cardContextMenu.Opening += CardContextMenu_Opening;
            _issueCardList.ContextMenuStrip = _cardContextMenu;

            _splitContainer.Panel1.BackColor = UiTheme.Canvas;
            _splitContainer.Panel1.Controls.Add(_issueCardList);

            BuildDetailPanel();
            _splitContainer.Panel2.BackColor = UiTheme.Surface;
            _splitContainer.Panel2.Controls.Add(_detailHostPanel);
        }

        private void BuildDetailPanel()
        {
            _detailHostPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(8, 6, 8, 6)
            };

            _detailEmptyPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface
            };
            _detailEmptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Revit.NoSelectionHint"),
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink3,
                TextAlign = ContentAlignment.MiddleCenter
            };
            _detailEmptyPanel.Controls.Add(_detailEmptyLabel);

            _detailContentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Visible = false
            };

            // Title & Status Pill Header
            var titleHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = UiTheme.Surface
            };

            _detailIdLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                Location = new Point(0, 2)
            };

            _detailDraftPill = new PillLabel
            {
                Height = 20,
                Visible = false
            };
            _detailDraftPill.Click += (s, e) => PublishIssueFromRevit(SelectedIssue);

            _detailStatusPill = new PillLabel { Height = 20 };
            _detailStatusPill.Click += (s, e) => ShowStatusChangeMenu();

            _detailPriorityPill = new PillLabel { Height = 20, Cursor = Cursors.Default };

            _statusChangeMenu = new ContextMenuStrip();

            _detailTitleLabel = new Label
            {
                AutoEllipsis = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Location = new Point(0, 22),
                Height = 22,
                UseMnemonic = false
            };
            titleHeader.Controls.Add(_detailIdLabel);
            titleHeader.Controls.Add(_detailDraftPill);
            titleHeader.Controls.Add(_detailStatusPill);
            titleHeader.Controls.Add(_detailPriorityPill);
            titleHeader.Controls.Add(_detailTitleLabel);
            titleHeader.Resize += (s, e) =>
            {
                _detailTitleLabel.Width = Math.Max(120, titleHeader.ClientSize.Width);
                PositionTitlePills(titleHeader.ClientSize.Width);
            };

            // 3D Action Bar (Priority+ Auto-Overflow)
            _actionBarPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 32,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(0, 3, 0, 3)
            };
            _actionBarPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _actionBarPanel.ClientSize);

            _zoom3dButton = new Button { Text = Loc.Get("Revit.ActionZoom3D") };
            UiTheme.StylePrimaryButton(_zoom3dButton);
            _zoom3dButton.Click += (s, e) => JumpToSelectedIssue();

            _sectionBoxButton = new Button { Text = Loc.Get("Revit.ActionSectionBox"), UseMnemonic = false };
            UiTheme.StyleActionButton(_sectionBoxButton);
            _sectionBoxButton.Click += (s, e) => ToggleSectionBoxForSelectedIssue();

            _sectionBoxDropdownButton = new Button { Text = "▾", UseMnemonic = false };
            UiTheme.StyleActionButton(_sectionBoxDropdownButton);
            _sectionBoxDropdownButton.AutoSize = false;
            _sectionBoxDropdownButton.Padding = Padding.Empty;
            _sectionBoxDropdownButton.Size = new Size(22, 26);
            _sectionBoxDropdownButton.Click += (s, e) => ShowSectionBoxMenu();
            _sectionBoxMenu = new ContextMenuStrip { ShowImageMargin = true, Font = UiTheme.BodyFont };

            _selectElementsButton = new Button { Text = Loc.Get("Revit.ActionSelect"), UseMnemonic = false };
            UiTheme.StyleActionButton(_selectElementsButton);
            _selectElementsButton.Click += (s, e) => SelectAllIssueElements();

            _publishDraftButton = new Button { Text = Loc.Get("Action.Publish"), UseMnemonic = false, Visible = false };
            UiTheme.StylePrimaryButton(_publishDraftButton);
            _publishDraftButton.Click += (s, e) => PublishIssueFromRevit(SelectedIssue);

            _editIssueButton = new Button { Text = Loc.Get("Action.Edit"), UseMnemonic = false };
            UiTheme.StyleActionButton(_editIssueButton);
            _editIssueButton.Click += (s, e) => EditIssueFromRevit(SelectedIssue);

            _capture3dButton = new Button { Text = Loc.Get("Revit.Capture3DButton"), UseMnemonic = false };
            UiTheme.StyleActionButton(_capture3dButton);
            _capture3dButton.Click += (s, e) => CaptureSnapshotForSelectedIssue();

            _photosButton = new Button { Text = Loc.Format("Revit.ActionSnapshots", 0), UseMnemonic = false };
            UiTheme.StyleActionButton(_photosButton);
            _photosButton.Click += (s, e) => OpenIssuePhotosDialog();

            _attachmentsButton = new Button { Text = Loc.Format("Revit.ActionAttachments", 0), UseMnemonic = false };
            UiTheme.StyleActionButton(_attachmentsButton);
            _attachmentsButton.Click += (s, e) => OpenIssueAttachmentsDialog();

            _copyIdsButton = new Button { Text = Loc.Get("Revit.ActionCopyIds"), UseMnemonic = false };
            UiTheme.StyleActionButton(_copyIdsButton);
            _copyIdsButton.Click += (s, e) => CopySelectedElementIds();

            _historyButton = new Button { Text = Loc.Get("Revit.ActionHistory"), UseMnemonic = false };
            UiTheme.StyleActionButton(_historyButton);
            _historyButton.Click += (s, e) => OpenIssueHistoryDialog();

            _deleteIssueButton = new Button { Text = Loc.Get("Action.Delete"), UseMnemonic = false };
            UiTheme.StyleActionButton(_deleteIssueButton);
            _deleteIssueButton.ForeColor = UiTheme.Danger;
            _deleteIssueButton.Click += (s, e) => DeleteIssueFromRevit(SelectedIssue);

            _actionMoreButton = new Button { Text = "▾", UseMnemonic = false };
            UiTheme.StyleActionButton(_actionMoreButton);
            _actionMoreButton.Visible = false;
            _actionMoreButton.Click += (s, e) => ShowActionOverflowMenu();
            _actionOverflowMenu = new ContextMenuStrip();

            _actionBarPanel.Controls.Add(_zoom3dButton);
            _actionBarPanel.Controls.Add(_sectionBoxButton);
            _actionBarPanel.Controls.Add(_sectionBoxDropdownButton);
            _actionBarPanel.Controls.Add(_publishDraftButton);
            _actionBarPanel.Controls.Add(_editIssueButton);
            _actionBarPanel.Controls.Add(_selectElementsButton);
            _actionBarPanel.Controls.Add(_capture3dButton);
            _actionBarPanel.Controls.Add(_photosButton);
            _actionBarPanel.Controls.Add(_attachmentsButton);
            _actionBarPanel.Controls.Add(_copyIdsButton);
            _actionBarPanel.Controls.Add(_historyButton);
            _actionBarPanel.Controls.Add(_deleteIssueButton);
            _actionBarPanel.Controls.Add(_actionMoreButton);

            // Clickable Revit Elements Chip Strip
            _elementsPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 70,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 4)
            };
            _elementsPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _elementsPanel.ClientSize);

            _elementsCaptionLabel = UiTheme.CreateFieldCaption(Loc.Format("Revit.ElementsSectionTitle", 0));
            _elementsCaptionLabel.Dock = DockStyle.Top;
            _elementsCaptionLabel.Height = 14;

            _elementChipsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 2, 0, 0)
            };

            _noElementsLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Revit.NoElementsRecorded"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false
            };

            _elementsPanel.Controls.Add(_noElementsLabel);
            _elementsPanel.Controls.Add(_elementChipsFlow);
            _elementsPanel.Controls.Add(_elementsCaptionLabel);

            // Metadata & Read-Only Description Summary
            var metaPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 4)
            };
            metaPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, metaPanel.ClientSize);

            _detailMetaLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 18,
                AutoEllipsis = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };

            _detailDescriptionBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                ScrollBars = ScrollBars.Vertical
            };

            metaPanel.Controls.Add(_detailDescriptionBox);
            metaPanel.Controls.Add(_detailMetaLabel);

            // Comments Feed + Quick Reply Strip
            _commentsPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 0)
            };

            _commentsCaptionLabel = UiTheme.CreateFieldCaption(Loc.Format("Revit.CommentsHeader", 0));
            _commentsCaptionLabel.Dock = DockStyle.Top;
            _commentsCaptionLabel.Height = 16;

            _commentsFeedBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallFont,
                ScrollBars = ScrollBars.Vertical
            };

            var replyHost = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 66,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 6, 0, 0)
            };

            _replyBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical
            };
            UiTheme.StyleInput(_replyBox);
            ApplyPlaceholder(_replyBox, Loc.Get("Revit.ReplyPlaceholder"));
            _replyBox.KeyDown += ReplyBox_KeyDown;

            var replyButtonsPanel = new Panel
            {
                Dock = DockStyle.Right,
                Width = 156,
                Padding = new Padding(6, 0, 0, 0)
            };

            _attachPhotoButton = new Button
            {
                Text = Loc.Get("Revit.AttachPhotoButton"),
                Dock = DockStyle.Top,
                Height = 28
            };
            UiTheme.StyleActionButton(_attachPhotoButton);
            _attachPhotoButton.AutoSize = false;
            _attachPhotoButton.Padding = new Padding(8, 0, 8, 0);
            _attachPhotoButton.TextAlign = ContentAlignment.MiddleCenter;
            _attachPhotoButton.UseMnemonic = false;
            _attachPhotoButton.Click += (s, e) => OpenIssuePhotosDialog();

            _sendReplyButton = new Button
            {
                Text = Loc.Get("Revit.SendReplyButton"),
                Dock = DockStyle.Bottom,
                Height = 28
            };
            UiTheme.StylePrimaryButton(_sendReplyButton);
            _sendReplyButton.AutoSize = false;
            _sendReplyButton.Padding = new Padding(8, 0, 8, 0);
            _sendReplyButton.TextAlign = ContentAlignment.MiddleCenter;
            _sendReplyButton.UseMnemonic = false;
            _sendReplyButton.Click += (s, e) => SubmitReply();

            replyButtonsPanel.Controls.Add(_attachPhotoButton);
            replyButtonsPanel.Controls.Add(_sendReplyButton);

            replyHost.Controls.Add(_replyBox);
            replyHost.Controls.Add(replyButtonsPanel);

            _toastLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 18,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Success,
                Visible = false,
                UseMnemonic = false
            };

            _commentsPanel.Controls.Add(_commentsFeedBox);
            _commentsPanel.Controls.Add(_commentsCaptionLabel);
            _commentsPanel.Controls.Add(replyHost);
            _commentsPanel.Controls.Add(_toastLabel);

            _detailContentPanel.Controls.Add(_commentsPanel);
            _detailContentPanel.Controls.Add(metaPanel);
            _detailContentPanel.Controls.Add(_elementsPanel);
            _detailContentPanel.Controls.Add(_actionBarPanel);
            _detailContentPanel.Controls.Add(titleHeader);

            _detailHostPanel.Controls.Add(_detailContentPanel);
            _detailHostPanel.Controls.Add(_detailEmptyPanel);
        }

        private void ArrangeHeaderBadges()
        {
            if (_headerPanel == null || _headerTopRow == null || _headerStatusRow == null)
            {
                return;
            }

            var width = _headerPanel.ClientSize.Width;
            if (width <= 0)
            {
                return;
            }

            var brandNaturalW = _brandLabel != null
                ? TextRenderer.MeasureText(_brandLabel.Text ?? string.Empty, _brandLabel.Font).Width + 2
                : 0;
            var bellW = _activityBellButton?.Width ?? 0;
            var fullText = string.IsNullOrEmpty(_accountFullText)
                ? (_accountButton?.Text ?? string.Empty)
                : _accountFullText;
            var compactText = string.IsNullOrEmpty(_accountCompactText)
                ? fullText
                : _accountCompactText;
            var accountFullW = _accountButton != null
                ? TextRenderer.MeasureText(fullText, _accountButton.Font).Width + 16
                : 0;
            var accountCompactW = _accountButton != null
                ? TextRenderer.MeasureText(compactText, _accountButton.Font).Width + 16
                : 0;
            var langW = _languageToggleButton?.Width ?? 0;
            var markW = _brandMarkPanel?.Width ?? 0;

            var top = DockHeaderLayoutMath.ComputeTopRow(
                width,
                markW,
                brandNaturalW,
                bellW,
                accountFullW,
                accountCompactW,
                langW);

            if (_brandMarkPanel != null)
            {
                _brandMarkPanel.Visible = top.BrandMark.Visible;
                _brandMarkPanel.Location = new Point(top.BrandMark.X, 7);
            }

            if (_brandLabel != null)
            {
                _brandLabel.Visible = top.BrandLabel.Visible;
                _brandLabel.Bounds = new Rectangle(top.BrandLabel.X, 8, top.BrandLabel.Width, 18);
            }

            if (_activityBellButton != null)
            {
                _activityBellButton.Visible = top.ActivityBell.Visible;
                _activityBellButton.Location = new Point(top.ActivityBell.X, 2);
            }

            if (_accountButton != null)
            {
                var desiredText = top.UseCompactAccount ? compactText : fullText;
                if (!string.Equals(_accountButton.Text, desiredText, StringComparison.Ordinal))
                {
                    _accountButton.Text = desiredText;
                }

                _accountButton.Visible = top.AccountButton.Visible;
                _accountButton.Bounds = new Rectangle(top.AccountButton.X, 6, top.AccountButton.Width, 22);
            }

            if (_languageToggleButton != null)
            {
                _languageToggleButton.Visible = top.LanguageToggle.Visible;
                _languageToggleButton.Location = new Point(top.LanguageToggle.X, 6);
            }

            var hasCoord = _coordBadge != null && !string.IsNullOrEmpty(_coordBadge.Text);
            var hasSync = _syncBadge != null && !string.IsNullOrEmpty(_syncBadge.Text);
            var status = DockHeaderLayoutMath.ComputeStatusRow(
                width,
                _coordBadge?.NaturalWidth ?? 0,
                hasCoord,
                _syncBadge?.NaturalWidth ?? 0,
                hasSync);

            if (_docNameLabel != null)
            {
                _docNameLabel.Visible = status.DocName.Visible;
                _docNameLabel.Bounds = new Rectangle(status.DocName.X, 4, status.DocName.Width, 18);
            }

            if (_coordBadge != null)
            {
                _coordBadge.Visible = status.CoordBadge.Visible;
                if (status.CoordBadge.Visible)
                {
                    _coordBadge.Bounds = new Rectangle(status.CoordBadge.X, 3, status.CoordBadge.Width, 20);
                }
            }

            if (_syncBadge != null)
            {
                _syncBadge.Visible = status.SyncBadge.Visible;
                if (status.SyncBadge.Visible)
                {
                    _syncBadge.Bounds = new Rectangle(status.SyncBadge.X, 3, status.SyncBadge.Width, 20);
                }
            }

            _headerStatusRow.Invalidate();
        }

        private void PositionTitlePills(int headerWidth)
        {
            var x = _detailIdLabel.Right + 8;
            if (SelectedIssue != null && !SelectedIssue.IsPublished)
            {
                _detailDraftPill.Visible = x + _detailDraftPill.Width <= headerWidth;
                _detailDraftPill.Location = new Point(x, 1);
                x = _detailDraftPill.Right + 6;
            }
            else
            {
                _detailDraftPill.Visible = false;
            }

            _detailStatusPill.Visible = x + _detailStatusPill.Width <= headerWidth;
            _detailStatusPill.Location = new Point(x, 1);
            x = _detailStatusPill.Right + 6;
            _detailPriorityPill.Visible = x + _detailPriorityPill.Width <= headerWidth;
            _detailPriorityPill.Location = new Point(x, 1);
        }
    }
}
