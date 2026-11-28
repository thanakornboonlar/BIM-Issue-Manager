using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class TeamActivityForm : Form
    {
        private enum ActivityFilterKind
        {
            All = 0,
            Created = 1,
            StatusChanged = 2,
            CommentAdded = 3,
            Unread = 4,
            Mentions = 5
        }

        private enum ActivityPeriodKind
        {
            Today = 0,
            Last7Days = 1,
            All = 2
        }

        private enum TimelineFilterMode
        {
            All = 0,
            Comments = 1,
            Changes = 2
        }

        private sealed class GroupedActivityCard
        {
            public Guid IssueId { get; set; }
            public TeamActivityItem Primary { get; set; }
            public IList<TeamActivityItem> AllIssueEvents { get; set; }
            public bool HasUnread { get; set; }
            public bool HasMentionToSelf { get; set; }
            public bool OnlyCreationSetup { get; set; }
            public bool HasCreationSnapshot { get; set; }
            public bool HasCreationViewpoint { get; set; }
            public int MeaningfulEventCount { get; set; }
        }

        private sealed class ActorComboItem
        {
            public ActorComboItem(string canonicalName, string displayText)
            {
                CanonicalName = canonicalName ?? string.Empty;
                DisplayText = displayText ?? string.Empty;
            }

            public string CanonicalName { get; }
            public string DisplayText { get; }

            public override string ToString()
            {
                return DisplayText;
            }
        }

        private readonly IList<TeamActivityItem> _allActivities;
        private readonly Dictionary<Guid, List<TeamActivityItem>> _eventsByIssue;
        private readonly Dictionary<Guid, Issue> _issuesById;
        private readonly IList<TeamMemberEntry> _teamMembers;
        private const int MaxPreviewCacheCount = 24;
        private const int MaxPreviewImageWidth = 960;
        private const int MaxPreviewImageHeight = 540;

        private readonly ActivityReadStateStore _readStore;
        private readonly IList<string> _selfTokens;
        private readonly Func<Guid, Image> _thumbnailProvider;
        private readonly Func<Guid, string> _previewImagePathProvider;
        private readonly Dictionary<Guid, Image> _previewImageCache = new Dictionary<Guid, Image>();
        private readonly Queue<Guid> _previewImageOrder = new Queue<Guid>();
        private readonly HashSet<Guid> _missingPreviewImages = new HashSet<Guid>();
        private readonly BufferedGraphicsContext _itemBuffer = new BufferedGraphicsContext();

        private readonly List<GroupedActivityCard> _filteredCards = new List<GroupedActivityCard>();
        private ActivityFilterKind _filterKind = ActivityFilterKind.All;
        private ActivityPeriodKind _periodKind = ActivityPeriodKind.All;
        private string _actorFilter = string.Empty;
        private string _searchQuery = string.Empty;
        private bool _suppressFilterEvents;
        private SplitContainer _splitContainer;

        private Panel _kpiCreatedPanel;
        private Label _kpiCreatedValueLabel;
        private Label _kpiCreatedWhoLabel;
        private Panel _kpiStatusPanel;
        private Label _kpiStatusValueLabel;
        private Label _kpiStatusWhoLabel;
        private Panel _kpiUnreadPanel;
        private Label _kpiUnreadValueLabel;

        private Button _filterAllBtn;
        private Button _filterCreatedBtn;
        private Button _filterStatusBtn;
        private Button _filterCommentsBtn;
        private Button _filterUnreadBtn;
        private Button _filterMentionsBtn;
        private ComboBox _actorCombo;
        private ComboBox _periodCombo;
        private TextBox _searchBox;

        private ListBox _feedListBox;
        private bool _suppressSelectionRead;
        private Label _emptyFeedLabel;

        // Right preview pane controls
        private Label _previewHeaderLabel;
        private Label _previewTitleLabel;
        private PillLabel _previewStatusPill;
        private PillLabel _previewPriorityPill;
        private Panel _previewImgHost;
        private PictureBox _previewPictureBox;
        private Label _previewNoImageLabel;
        private Panel _previewSpotlightPanel;
        private Panel _previewAvatarBox;
        private Label _previewSpotlightTitle;
        private Label _previewSpotlightDetail;
        private Panel _previewTimelineHeaderPanel;
        private Label _previewTimelineHeaderLabel;
        private Button _tlFilterAllBtn;
        private Button _tlFilterCommentsBtn;
        private Button _tlFilterChangesBtn;
        private Button _tlCollapseBtn;
        private ActivityTimelinePanel _previewTimelinePanel;
        private IList<TeamActivityItem> _currentTimelineEvents = Array.Empty<TeamActivityItem>();
        private TimelineFilterMode _timelineFilterMode = TimelineFilterMode.All;
        private bool _collapseTimelineNoise = true;
        private readonly ToolTip _toolTip = new ToolTip();
        private Label _previewDescHeaderLabel;
        private TextBox _previewDescBox;
        private Label _previewMetaLabel;
        private Label _previewEmptyStateLabel;
        private Panel _previewContentHost;

        private Label _countSummaryLabel;
        private Button _markAllReadButton;
        private Button _jumpButton;
        private Button _closeButton;

        public Guid? SelectedJumpIssueId { get; private set; }
        public bool AnyReadStateChanged { get; private set; }
        internal Guid? SelectedIssueIdInFeed => GetSelectedCard()?.IssueId;
        internal int VisibleCardCount => _filteredCards.Count;
        internal int MentionCardCount => _eventsByIssue.Values.Count(evts =>
            evts != null && evts.Any(e => e.Kind == TeamActivityKind.CommentAdded
                && MentionParser.IsUserMentioned(e.CommentBody, _selfTokens, _teamMembers)));
        internal void SelectMentionsFilterForTest() => SetFilterKind(ActivityFilterKind.Mentions);
        internal bool IsPreviewVerticalScrollVisible => _previewContentHost != null && _previewContentHost.VerticalScroll.Visible;
        internal int PreviewTimelineBoxHeight => _previewTimelinePanel?.Height ?? 0;
        internal int TimelineRenderedEntryCount => _previewTimelinePanel?.RenderedEntryCount ?? 0;
        internal void SetTimelineFilterForTest(int mode)
        {
            var next = mode == 1
                ? TimelineFilterMode.Comments
                : mode == 2
                    ? TimelineFilterMode.Changes
                    : TimelineFilterMode.All;
            SetTimelineFilterMode(next);
        }

        internal void SetTimelineCollapseForTest(bool collapse)
        {
            if (_collapseTimelineNoise != collapse)
            {
                _collapseTimelineNoise = collapse;
                RefreshPreviewTimeline();
            }
        }
        internal Size PreviewImageSize => _previewPictureBox?.Image?.Size ?? Size.Empty;
        internal TeamActivityKind? GetVisibleCardPrimaryKind(int index) =>
            index >= 0 && index < _filteredCards.Count ? _filteredCards[index].Primary?.Kind : (TeamActivityKind?)null;
        internal int GetVisibleCardTimelineCount(int index) =>
            index >= 0 && index < _filteredCards.Count ? (_filteredCards[index].AllIssueEvents?.Count ?? 0) : 0;
        internal Rectangle GetFeedCardBoundsOnForm(int index)
        {
            if (_feedListBox == null || index < 0 || index >= _feedListBox.Items.Count)
            {
                return Rectangle.Empty;
            }

            var itemRect = _feedListBox.GetItemRectangle(index);
            var screenPt = _feedListBox.PointToScreen(itemRect.Location);
            var formPt = PointToClient(screenPt);
            return new Rectangle(formPt, itemRect.Size);
        }

        public TeamActivityForm(
            IList<TeamActivityItem> activities,
            IList<Issue> allIssues,
            ActivityReadStateStore readStore,
            IEnumerable<string> selfTokens,
            Func<Guid, Image> thumbnailProvider,
            Func<Guid, string> previewImagePathProvider = null,
            Guid? initialSelectedIssueId = null,
            string teamSyncFolder = null)
        {
            _allActivities = (activities ?? new List<TeamActivityItem>())
                .Where(a => a != null && a.IssueId != Guid.Empty)
                .OrderByDescending(a => a.OccurredAtUtc)
                .ThenBy(a => (int)a.Kind)
                .ToList();
            _eventsByIssue = _allActivities
                .GroupBy(a => a.IssueId)
                .ToDictionary(g => g.Key, g => g.ToList());
            _issuesById = (allIssues ?? new List<Issue>())
                .Where(i => i != null && i.Id != Guid.Empty)
                .GroupBy(i => i.Id)
                .ToDictionary(g => g.Key, g => g.First());
            _teamMembers = TeamDirectoryService.Load(teamSyncFolder).Members ?? new List<TeamMemberEntry>();
            _readStore = readStore;
            _selfTokens = (selfTokens ?? Array.Empty<string>())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            _thumbnailProvider = thumbnailProvider;
            _previewImagePathProvider = previewImagePathProvider;

            Text = Loc.Get("Activity.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            Width = 980;
            Height = 680;
            MinimumSize = new Size(760, 440);
            KeyPreview = true;
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            BuildLayout();
            PopulateActorAndPeriodCombos();
            RefreshKpis();
            ApplyFilters();
            if (initialSelectedIssueId.HasValue && initialSelectedIssueId.Value != Guid.Empty)
            {
                var matchIndex = _filteredCards.FindIndex(c => c.IssueId == initialSelectedIssueId.Value);
                if (matchIndex >= 0 && matchIndex < _feedListBox.Items.Count)
                {
                    _suppressSelectionRead = true;
                    try { _feedListBox.SelectedIndex = matchIndex; }
                    finally { _suppressSelectionRead = false; }
                }
            }

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Close();
                }
            };
        }

        private void BuildLayout()
        {
            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 8, 14, 6)
            };
            headerPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, headerPanel.ClientSize);

            var titleLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 20,
                Text = Loc.Get("Activity.Heading"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            var subLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Activity.Subheading"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };
            headerPanel.Controls.Add(subLabel);
            headerPanel.Controls.Add(titleLabel);

            // Top KPI Strip (3 cards)
            var kpiHost = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 90,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = UiTheme.Canvas,
                Padding = new Padding(10, 8, 10, 8)
            };
            kpiHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            kpiHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            kpiHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            kpiHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _kpiCreatedPanel = CreateKpiCard(
                Loc.Get("Activity.KpiCreatedToday"),
                UiTheme.Success,
                ActivityFilterKind.Created,
                out _kpiCreatedValueLabel,
                out _kpiCreatedWhoLabel);
            _kpiStatusPanel = CreateKpiCard(
                Loc.Get("Activity.KpiStatusToday"),
                UiTheme.Brand,
                ActivityFilterKind.StatusChanged,
                out _kpiStatusValueLabel,
                out _kpiStatusWhoLabel);
            _kpiUnreadPanel = CreateKpiCard(
                Loc.Get("Activity.KpiUnread"),
                UiTheme.Danger,
                ActivityFilterKind.Unread,
                out _kpiUnreadValueLabel,
                out _);

            kpiHost.Controls.Add(_kpiCreatedPanel, 0, 0);
            kpiHost.Controls.Add(_kpiStatusPanel, 1, 0);
            kpiHost.Controls.Add(_kpiUnreadPanel, 2, 0);

            // Filter Bar
            var filterPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = UiTheme.Surface,
                Padding = new Padding(10, 6, 10, 8)
            };
            filterPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, filterPanel.ClientSize);

            var pillsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 32,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            _filterAllBtn = CreateKindButton(Loc.Get("Activity.FilterAll"), ActivityFilterKind.All);
            _filterCreatedBtn = CreateKindButton(Loc.Get("Activity.FilterCreated"), ActivityFilterKind.Created);
            _filterStatusBtn = CreateKindButton(Loc.Get("Activity.FilterStatus"), ActivityFilterKind.StatusChanged);
            _filterCommentsBtn = CreateKindButton(Loc.Get("Activity.FilterComments"), ActivityFilterKind.CommentAdded);
            _filterUnreadBtn = CreateKindButton(Loc.Get("Activity.FilterUnread"), ActivityFilterKind.Unread);
            _filterMentionsBtn = CreateKindButton(Loc.Get("Mention.PopoverTab"), ActivityFilterKind.Mentions);

            pillsFlow.Controls.Add(_filterAllBtn);
            pillsFlow.Controls.Add(_filterCreatedBtn);
            pillsFlow.Controls.Add(_filterStatusBtn);
            pillsFlow.Controls.Add(_filterCommentsBtn);
            pillsFlow.Controls.Add(_filterUnreadBtn);
            pillsFlow.Controls.Add(_filterMentionsBtn);

            var searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = UiTheme.Surface
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185f));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130f));

            _searchBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 1, 6, 0) };
            UiTheme.StyleInput(_searchBox);
            _searchBox.TextChanged += (s, e) =>
            {
                _searchQuery = (_searchBox.Text ?? string.Empty).Trim();
                ApplyFilters();
            };

            _actorCombo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 1, 6, 0)
            };
            UiTheme.StyleInput(_actorCombo);
            _actorCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_suppressFilterEvents) return;
                _actorFilter = _actorCombo.SelectedIndex <= 0
                    ? string.Empty
                    : ((_actorCombo.SelectedItem as ActorComboItem)?.CanonicalName ?? string.Empty);
                ApplyFilters();
            };

            _periodCombo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 1, 0, 0)
            };
            UiTheme.StyleInput(_periodCombo);
            _periodCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_suppressFilterEvents) return;
                if (_periodCombo.SelectedIndex == 0) _periodKind = ActivityPeriodKind.Today;
                else if (_periodCombo.SelectedIndex == 1) _periodKind = ActivityPeriodKind.Last7Days;
                else _periodKind = ActivityPeriodKind.All;
                ApplyFilters();
            };

            searchRow.Controls.Add(_searchBox, 0, 0);
            searchRow.Controls.Add(_actorCombo, 1, 0);
            searchRow.Controls.Add(_periodCombo, 2, 0);

            filterPanel.Controls.Add(searchRow);
            filterPanel.Controls.Add(pillsFlow);

            // Center 2-Pane SplitContainer (set Size before MinSize/SplitterDistance to avoid WinForms bounds exception)
            var split = new SplitContainer
            {
                Size = new Size(940, 420),
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = UiTheme.Line
            };
            _splitContainer = split;
            ApplySafeSplitterDistance(split, 525, 320, 260);
            split.Panel1.BackColor = UiTheme.Canvas;
            split.Panel2.BackColor = UiTheme.Surface;
            Shown += (s, e) => ApplySafeSplitterDistance(_splitContainer, 525, 320, 260);

            _feedListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 82,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                BackColor = UiTheme.Canvas
            };
            _feedListBox.DrawItem += FeedListBox_DrawItem;
            _feedListBox.SelectedIndexChanged += (s, e) => OnFeedSelectionChanged();
            _feedListBox.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && _feedListBox.IndexFromPoint(e.Location) >= 0)
                    OnFeedSelectionChanged();
            };
            _feedListBox.DoubleClick += (s, e) => RequestJumpSelected();

            _emptyFeedLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Activity.EmptyList"),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink3,
                Visible = false
            };

            split.Panel1.Controls.Add(_feedListBox);
            split.Panel1.Controls.Add(_emptyFeedLabel);
            BuildPreviewPane(split.Panel2);

            // Bottom Footer
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(12, 8, 12, 8)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };

            _markAllReadButton = new Button
            {
                Text = Loc.Get("Activity.MarkAllRead"),
                AutoSize = true,
                Dock = DockStyle.Left,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_markAllReadButton);
            _markAllReadButton.Click += (s, e) => MarkAllAsRead();

            _countSummaryLabel = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };

            var rightBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            _closeButton = new Button { Text = Loc.Get("Activity.CloseButton"), UseMnemonic = false };
            UiTheme.StyleActionButton(_closeButton);
            _closeButton.Click += (s, e) => Close();

            _jumpButton = new Button
            {
                Text = Loc.Format("Activity.JumpButton", "Issue"),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_jumpButton);
            _jumpButton.Click += (s, e) => RequestJumpSelected();

            UiTheme.AlignButtonRow(_markAllReadButton, _jumpButton, _closeButton);
            rightBtns.Controls.Add(_closeButton);
            rightBtns.Controls.Add(_jumpButton);

            footer.Controls.Add(_countSummaryLabel);
            footer.Controls.Add(_markAllReadButton);
            footer.Controls.Add(rightBtns);

            Controls.Add(split);
            Controls.Add(filterPanel);
            Controls.Add(kpiHost);
            Controls.Add(headerPanel);
            Controls.Add(footer);
        }

        private Panel CreateKpiCard(
            string caption,
            Color accentColor,
            ActivityFilterKind clickFilter,
            out Label valueLabel,
            out Label subLabel)
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Margin = new Padding(4, 0, 4, 0),
                Padding = new Padding(12, 7, 10, 7),
                Cursor = Cursors.Hand
            };
            card.Paint += (s, e) =>
            {
                var isActive = _filterKind == clickFilter;
                using (var border = new Pen(isActive ? UiTheme.Brand : UiTheme.Line, isActive ? 2f : 1f))
                {
                    e.Graphics.DrawRectangle(border, 0, 0, card.Width - 1, card.Height - 1);
                }

                using (var bar = new SolidBrush(accentColor))
                {
                    e.Graphics.FillRectangle(bar, 0, 0, 4, card.Height);
                }
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var capLbl = new Label
            {
                Dock = DockStyle.Fill,
                Text = caption,
                Font = UiTheme.MicroBoldFont,
                ForeColor = accentColor,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            valueLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Text = "0",
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            subLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Activity.NoneYet"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };

            layout.Controls.Add(capLbl, 0, 0);
            layout.SetColumnSpan(capLbl, 2);
            layout.Controls.Add(valueLabel, 0, 1);
            layout.Controls.Add(subLabel, 1, 1);

            EventHandler toggle = (s, e) =>
            {
                SetFilterKind(_filterKind == clickFilter ? ActivityFilterKind.All : clickFilter);
            };
            card.Click += toggle;
            layout.Click += toggle;
            capLbl.Click += toggle;
            valueLabel.Click += toggle;
            subLabel.Click += toggle;

            card.Controls.Add(layout);
            return card;
        }

        private Button CreateKindButton(string text, ActivityFilterKind kind)
        {
            var btn = new Button { Text = text };
            UiTheme.StyleFilterButton(btn, kind == _filterKind);
            btn.Click += (s, e) => SetFilterKind(kind);
            return btn;
        }

        private void BuildPreviewPane(Control host)
        {
            _previewEmptyStateLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Activity.EmptyList"),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink3,
                BackColor = UiTheme.Surface,
                Visible = false
            };

            _previewContentHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                BackColor = UiTheme.Surface,
                AutoScroll = true,
                AutoScrollMargin = new Size(0, 12)
            };
            _previewContentHost.ClientSizeChanged += (s, e) => UpdatePreviewBlockHeights();

            var topBar = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = UiTheme.Surface };
            _previewHeaderLabel = new Label
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Text = "PREVIEW",
                UseMnemonic = false
            };
            var pillsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                BackColor = Color.Transparent
            };
            _previewStatusPill = new PillLabel();
            _previewPriorityPill = new PillLabel();
            pillsFlow.Controls.Add(_previewStatusPill);
            pillsFlow.Controls.Add(_previewPriorityPill);
            topBar.Controls.Add(pillsFlow);
            topBar.Controls.Add(_previewHeaderLabel);

            _previewTitleLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 36,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            _previewImgHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 152,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 8)
            };
            var imgBorder = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.NeutralSoft
            };
            _previewPictureBox = new HighQualityPictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = UiTheme.NeutralSoft
            };
            _previewNoImageLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Grid.NoImage"),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3
            };
            imgBorder.Controls.Add(_previewNoImageLabel);
            imgBorder.Controls.Add(_previewPictureBox);
            _previewImgHost.Controls.Add(imgBorder);

            var spotlightWrapper = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 0, 0, 8)
            };
            _previewSpotlightPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.BrandSoft,
                Padding = new Padding(10, 6, 10, 6)
            };
            _previewAvatarBox = new Panel
            {
                Dock = DockStyle.Left,
                Width = 36,
                BackColor = Color.Transparent
            };
            _previewAvatarBox.Paint += (s, e) =>
            {
                var current = GetSelectedItem();
                if (current != null)
                {
                    var size = 30;
                    var rect = new Rectangle(2, (_previewAvatarBox.Height - size) / 2, size, size);
                    UiTheme.DrawActorAvatar(e.Graphics, rect, ResolveActorDisplay(current.Actor), UiTheme.EmphasizedFont);
                }
            };
            var spotlightTexts = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0), BackColor = Color.Transparent };
            _previewSpotlightTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 16,
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.BrandDark,
                UseMnemonic = false
            };
            _previewSpotlightDetail = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            spotlightTexts.Controls.Add(_previewSpotlightDetail);
            spotlightTexts.Controls.Add(_previewSpotlightTitle);
            _previewSpotlightPanel.Controls.Add(spotlightTexts);
            _previewSpotlightPanel.Controls.Add(_previewAvatarBox);
            spotlightWrapper.Controls.Add(_previewSpotlightPanel);

            _previewMetaLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 40,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false,
                Padding = new Padding(0, 2, 0, 4)
            };

            _previewTimelineHeaderPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 50,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 4)
            };

            _previewTimelineHeaderLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 18,
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.BottomLeft,
                Padding = new Padding(0, 0, 0, 2),
                UseMnemonic = false
            };

            var tlChipsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };

            _tlFilterAllBtn = CreateTimelineChipButton(Loc.Get("Activity.TimelineFilterAll"), "Tip.Activity.TimelineFilterAll");
            _tlFilterAllBtn.Click += (s, e) => SetTimelineFilterMode(TimelineFilterMode.All);

            _tlFilterCommentsBtn = CreateTimelineChipButton(Loc.Get("Activity.TimelineFilterComments"), "Tip.Activity.TimelineFilterComments");
            _tlFilterCommentsBtn.Click += (s, e) => SetTimelineFilterMode(TimelineFilterMode.Comments);

            _tlFilterChangesBtn = CreateTimelineChipButton(Loc.Get("Activity.TimelineFilterChanges"), "Tip.Activity.TimelineFilterChanges");
            _tlFilterChangesBtn.Click += (s, e) => SetTimelineFilterMode(TimelineFilterMode.Changes);

            _tlCollapseBtn = CreateTimelineChipButton(Loc.Get("Activity.TimelineCollapseNoise"), "Tip.Activity.TimelineCollapseNoise");
            _tlCollapseBtn.Click += (s, e) =>
            {
                _collapseTimelineNoise = !_collapseTimelineNoise;
                RefreshPreviewTimeline();
            };

            tlChipsFlow.Controls.Add(_tlFilterAllBtn);
            tlChipsFlow.Controls.Add(_tlFilterCommentsBtn);
            tlChipsFlow.Controls.Add(_tlFilterChangesBtn);
            tlChipsFlow.Controls.Add(_tlCollapseBtn);

            _previewTimelineHeaderPanel.Controls.Add(tlChipsFlow);
            _previewTimelineHeaderPanel.Controls.Add(_previewTimelineHeaderLabel);

            _previewTimelinePanel = new ActivityTimelinePanel(
                ResolveActorDisplay,
                raw =>
                {
                    var resolved = ResolveActorDisplay(raw);
                    if (string.IsNullOrWhiteSpace(resolved))
                    {
                        return null;
                    }

                    var member = TeamDirectoryService.FindMemberByToken(_teamMembers, resolved);
                    return member == null ? null : WatcherDisciplineResolver.ResolveMemberDisciplineCode(member);
                },
                _teamMembers)
            {
                Dock = DockStyle.Top,
                Height = 56
            };
            _previewTimelinePanel.TimelineHeightChanged += (s, e) => UpdatePreviewBlockHeights();

            _previewDescHeaderLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.BottomLeft,
                Text = Loc.Get("Detail.Description"),
                Padding = new Padding(0, 8, 0, 3),
                UseMnemonic = false
            };

            _previewDescBox = new TextBox
            {
                Dock = DockStyle.Top,
                Height = 52,
                Multiline = true,
                ReadOnly = true,
                WordWrap = true,
                ScrollBars = ScrollBars.None,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.SmallFont,
                TabStop = false
            };

            _previewTimelinePanel.MouseWheel += ForwardPreviewMouseWheel;
            _previewDescBox.MouseWheel += ForwardPreviewMouseWheel;
            _previewPictureBox.MouseWheel += ForwardPreviewMouseWheel;

            // Reverse order for DockStyle.Top so topBar appears at the very top and _previewDescBox at the bottom.
            _previewContentHost.Controls.Add(_previewDescBox);
            _previewContentHost.Controls.Add(_previewDescHeaderLabel);
            _previewContentHost.Controls.Add(_previewTimelinePanel);
            _previewContentHost.Controls.Add(_previewTimelineHeaderPanel);
            _previewContentHost.Controls.Add(_previewMetaLabel);
            _previewContentHost.Controls.Add(spotlightWrapper);
            _previewContentHost.Controls.Add(_previewImgHost);
            _previewContentHost.Controls.Add(_previewTitleLabel);
            _previewContentHost.Controls.Add(topBar);
            host.Controls.Add(_previewContentHost);
            host.Controls.Add(_previewEmptyStateLabel);
        }

        private Button CreateTimelineChipButton(string text, string tipKey)
        {
            var btn = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, 22),
                Height = 22,
                Padding = new Padding(7, 0, 7, 0),
                Margin = new Padding(0, 1, 5, 1),
                Text = text,
                UseMnemonic = false
            };
            UiTheme.StyleFilterButton(btn, false);
            btn.Font = UiTheme.MicroBoldFont;
            if (!string.IsNullOrWhiteSpace(tipKey))
            {
                _toolTip.SetToolTip(btn, Loc.Get(tipKey));
            }
            return btn;
        }

        private void SetTimelineFilterMode(TimelineFilterMode mode)
        {
            if (_timelineFilterMode != mode)
            {
                _timelineFilterMode = mode;
                RefreshPreviewTimeline();
            }
        }

        private void RefreshPreviewTimeline()
        {
            if (_previewTimelinePanel == null)
            {
                return;
            }

            var events = _currentTimelineEvents ?? Array.Empty<TeamActivityItem>();
            _previewTimelinePanel.Bind(events, _timelineFilterMode, _collapseTimelineNoise);

            var renderedCount = _previewTimelinePanel.RenderedEntryCount;
            var allCount = events.Count;
            _previewTimelineHeaderLabel.Text = allCount > 0 && renderedCount != allCount
                ? Loc.Format("Activity.TimelineHeading", renderedCount) + $" / {allCount}"
                : Loc.Format("Activity.TimelineHeading", allCount);

            var commentCount = events.Count(e => e != null && e.Kind == TeamActivityKind.CommentAdded);
            var changeCount = Math.Max(0, allCount - commentCount);
            if (_tlFilterAllBtn != null)
            {
                _tlFilterAllBtn.Text = $"{Loc.Get("Activity.TimelineFilterAll")} ({allCount})";
                UiTheme.StyleFilterButton(_tlFilterAllBtn, _timelineFilterMode == TimelineFilterMode.All);
                _tlFilterAllBtn.Font = UiTheme.MicroBoldFont;
            }
            if (_tlFilterCommentsBtn != null)
            {
                _tlFilterCommentsBtn.Text = $"{Loc.Get("Activity.TimelineFilterComments")} ({commentCount})";
                UiTheme.StyleFilterButton(_tlFilterCommentsBtn, _timelineFilterMode == TimelineFilterMode.Comments);
                _tlFilterCommentsBtn.Font = UiTheme.MicroBoldFont;
            }
            if (_tlFilterChangesBtn != null)
            {
                _tlFilterChangesBtn.Text = $"{Loc.Get("Activity.TimelineFilterChanges")} ({changeCount})";
                UiTheme.StyleFilterButton(_tlFilterChangesBtn, _timelineFilterMode == TimelineFilterMode.Changes);
                _tlFilterChangesBtn.Font = UiTheme.MicroBoldFont;
            }
            if (_tlCollapseBtn != null)
            {
                _tlCollapseBtn.Text = Loc.Get("Activity.TimelineCollapseNoise");
                UiTheme.StyleFilterButton(_tlCollapseBtn, _collapseTimelineNoise);
                _tlCollapseBtn.Font = UiTheme.MicroBoldFont;
            }

            UpdatePreviewBlockHeights();
        }

        private string ResolveActorDisplay(string rawActor)
        {
            if (string.IsNullOrWhiteSpace(rawActor))
            {
                return string.Empty;
            }

            return TeamDirectoryService.ResolveCanonicalMemberName(_teamMembers, rawActor, out _);
        }

        private string FormatActorBadgeOrName(string rawActor)
        {
            var resolved = ResolveActorDisplay(rawActor);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return string.Empty;
            }

            var member = TeamDirectoryService.FindMemberByToken(_teamMembers, resolved);
            return TeamDirectoryService.FormatMemberCompactBadge(member, resolved);
        }

        private void PopulateActorAndPeriodCombos()
        {
            _suppressFilterEvents = true;
            try
            {
                _actorCombo.Items.Clear();
                _actorCombo.Items.Add(new ActorComboItem(string.Empty, Loc.Get("Activity.ActorAll")));
                var distinctActors = _allActivities
                    .Select(a => ResolveActorDisplay(a.Actor))
                    .Concat((_teamMembers ?? Array.Empty<TeamMemberEntry>()).Select(m => m?.DisplayName))
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Select(a => a.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase);
                foreach (var actor in distinctActors)
                {
                    _actorCombo.Items.Add(new ActorComboItem(actor, FormatActorBadgeOrName(actor)));
                }
                _actorCombo.SelectedIndex = 0;

                _periodCombo.Items.Clear();
                _periodCombo.Items.Add(Loc.Get("Activity.PeriodToday"));
                _periodCombo.Items.Add(Loc.Get("Activity.Period7Days"));
                _periodCombo.Items.Add(Loc.Get("Activity.PeriodAll"));
                _periodCombo.SelectedIndex = 2; // All time by default so team never sees blank screen on Monday morning
                _periodKind = ActivityPeriodKind.All;
            }
            finally
            {
                _suppressFilterEvents = false;
            }
        }

        private static void ApplySafeSplitterDistance(
            SplitContainer split,
            int preferredDistance,
            int preferredMin1,
            int preferredMin2)
        {
            if (split == null || split.IsDisposed || split.Width <= 0)
            {
                return;
            }

            try
            {
                var min1 = Math.Min(preferredMin1, Math.Max(80, split.Width / 3));
                var min2 = Math.Min(preferredMin2, Math.Max(80, split.Width / 3));
                var maxDistance = Math.Max(min1, split.Width - min2 - split.SplitterWidth);
                split.Panel1MinSize = min1;
                split.Panel2MinSize = min2;
                split.SplitterDistance = Math.Max(min1, Math.Min(preferredDistance, maxDistance));
            }
            catch
            {
            }
        }

        private void SetFilterKind(ActivityFilterKind kind)
        {
            _filterKind = kind;
            UiTheme.StyleFilterButton(_filterAllBtn, kind == ActivityFilterKind.All);
            UiTheme.StyleFilterButton(_filterCreatedBtn, kind == ActivityFilterKind.Created);
            UiTheme.StyleFilterButton(_filterStatusBtn, kind == ActivityFilterKind.StatusChanged);
            UiTheme.StyleFilterButton(_filterCommentsBtn, kind == ActivityFilterKind.CommentAdded);
            UiTheme.StyleFilterButton(_filterUnreadBtn, kind == ActivityFilterKind.Unread);
            if (_filterMentionsBtn != null)
            {
                UiTheme.StyleFilterButton(_filterMentionsBtn, kind == ActivityFilterKind.Mentions);
            }
            _kpiCreatedPanel.Invalidate();
            _kpiStatusPanel.Invalidate();
            _kpiUnreadPanel.Invalidate();
            ApplyFilters();
        }

        private void RefreshKpis()
        {
            var localToday = DateTime.Now.Date;
            var createdToday = _allActivities
                .Where(a => a.Kind == TeamActivityKind.Created && a.OccurredAtUtc.ToLocalTime().Date == localToday)
                .GroupBy(a => a.IssueId)
                .Select(g => g.First())
                .ToList();
            var statusToday = _allActivities
                .Where(a => a.Kind == TeamActivityKind.StatusChanged && a.OccurredAtUtc.ToLocalTime().Date == localToday)
                .ToList();
            var unreadCount = _readStore == null ? 0 : _readStore.CountUnreadIssues(_allActivities, _selfTokens);

            _kpiCreatedValueLabel.Text = createdToday.Count.ToString();
            _kpiCreatedWhoLabel.Text = createdToday.Count > 0
                ? Loc.Format("Activity.LatestPrefix", ResolveActorDisplay(createdToday[0].Actor))
                : Loc.Get("Activity.NoneYet");

            _kpiStatusValueLabel.Text = statusToday.Count.ToString();
            _kpiStatusWhoLabel.Text = statusToday.Count > 0
                ? Loc.Format("Activity.LatestPrefix", ResolveActorDisplay(statusToday[0].Actor))
                : Loc.Get("Activity.NoneYet");

            _kpiUnreadValueLabel.Text = unreadCount.ToString();
            if (_filterMentionsBtn != null)
            {
                var mentions = MentionCardCount;
                _filterMentionsBtn.Text = mentions > 0
                    ? Loc.Format("Mention.PopoverTabCount", mentions)
                    : Loc.Get("Mention.PopoverTab");
            }
        }

        private void ApplyFilters()
        {
            _filteredCards.Clear();
            var localToday = DateTime.Now.Date;
            var cutoff7DaysUtc = DateTime.UtcNow.AddDays(-7);

            foreach (var pair in _eventsByIssue)
            {
                var issueEvents = pair.Value;
                if (issueEvents == null || issueEvents.Count == 0)
                {
                    continue;
                }

                var createdEvent = issueEvents.FirstOrDefault(e => e.Kind == TeamActivityKind.Created);
                var matchedEvents = new List<TeamActivityItem>();

                foreach (var item in issueEvents)
                {
                    if (_filterKind == ActivityFilterKind.Created && item.Kind != TeamActivityKind.Created) continue;
                    if (_filterKind == ActivityFilterKind.StatusChanged && item.Kind != TeamActivityKind.StatusChanged) continue;
                    if (_filterKind == ActivityFilterKind.CommentAdded && item.Kind != TeamActivityKind.CommentAdded) continue;
                    if (_filterKind == ActivityFilterKind.Unread && (_readStore == null || !_readStore.IsUnread(item, _selfTokens))) continue;
                    if (_filterKind == ActivityFilterKind.Mentions
                        && !(item.Kind == TeamActivityKind.CommentAdded
                            && MentionParser.IsUserMentioned(item.CommentBody, _selfTokens, _teamMembers))) continue;

                    if (_periodKind == ActivityPeriodKind.Today && item.OccurredAtUtc.ToLocalTime().Date != localToday) continue;
                    if (_periodKind == ActivityPeriodKind.Last7Days && item.OccurredAtUtc < cutoff7DaysUtc) continue;

                    var canonicalActor = ResolveActorDisplay(item.Actor);
                    if (!string.IsNullOrEmpty(_actorFilter)
                        && !string.Equals(canonicalActor, _actorFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(_searchQuery))
                    {
                        var match = ContainsText(item.IssueDisplayId, _searchQuery)
                            || ContainsText(item.IssueTitle, _searchQuery)
                            || ContainsText(item.Actor, _searchQuery)
                            || ContainsText(canonicalActor, _searchQuery)
                            || ContainsText(item.PreviousStatus, _searchQuery)
                            || ContainsText(item.NewStatus, _searchQuery)
                            || ContainsText(item.CommentBody, _searchQuery)
                            || ContainsText(item.ChangedFieldsSummary, _searchQuery);
                        if (!match)
                        {
                            continue;
                        }
                    }

                    matchedEvents.Add(item);
                }

                if (matchedEvents.Count == 0)
                {
                    continue;
                }

                // Prefer the newest meaningful (non-setup-noise) event so Clash creation
                // shows cleanly as a single "Created" card instead of "Updated (Clash import)".
                var primary = matchedEvents.FirstOrDefault(e => !e.IsCreationSetupNoise(createdEvent))
                    ?? matchedEvents[0];

                var meaningfulCount = issueEvents.Count(e => !e.IsCreationSetupNoise(createdEvent));
                var onlyCreationSetup = createdEvent != null
                    && issueEvents.All(e => e.Kind == TeamActivityKind.Created || e.IsCreationSetupNoise(createdEvent));
                var hasSnapshot = issueEvents.Any(e => e.HasChangedFieldToken("Images"));
                var hasViewpoint = issueEvents.Any(e => e.HasChangedFieldToken("ViewpointReference") || e.HasChangedFieldToken("Viewpoint"));
                var hasUnread = _readStore != null && issueEvents.Any(e => _readStore.IsUnread(e, _selfTokens));
                var hasMentionToSelf = issueEvents.Any(e =>
                    e.Kind == TeamActivityKind.CommentAdded
                    && MentionParser.IsUserMentioned(e.CommentBody, _selfTokens, _teamMembers));

                _filteredCards.Add(new GroupedActivityCard
                {
                    IssueId = pair.Key,
                    Primary = primary,
                    AllIssueEvents = issueEvents,
                    HasUnread = hasUnread,
                    HasMentionToSelf = hasMentionToSelf,
                    OnlyCreationSetup = onlyCreationSetup,
                    HasCreationSnapshot = hasSnapshot,
                    HasCreationViewpoint = hasViewpoint,
                    MeaningfulEventCount = Math.Max(1, meaningfulCount)
                });
            }

            _filteredCards.Sort((a, b) =>
            {
                var cmp = b.Primary.OccurredAtUtc.CompareTo(a.Primary.OccurredAtUtc);
                if (cmp != 0) return cmp;
                cmp = ((int)a.Primary.Kind).CompareTo((int)b.Primary.Kind);
                if (cmp != 0) return cmp;
                return b.Primary.IssueNumber.CompareTo(a.Primary.IssueNumber);
            });

            _feedListBox.BeginUpdate();
            _suppressSelectionRead = true;
            try
            {
                _feedListBox.Items.Clear();
                foreach (var card in _filteredCards)
                    _feedListBox.Items.Add(card);
                if (_filteredCards.Count > 0)
                    _feedListBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressSelectionRead = false;
                _feedListBox.EndUpdate();
            }

            _emptyFeedLabel.Visible = _filteredCards.Count == 0;
            _feedListBox.Visible = _filteredCards.Count > 0;
            _countSummaryLabel.Text = Loc.Format("Activity.CountIssuesSummary", _filteredCards.Count);

            UpdatePreviewPane();
        }

        private static bool ContainsText(string source, string query)
        {
            return !string.IsNullOrWhiteSpace(source)
                && source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private GroupedActivityCard GetSelectedCard()
        {
            return _feedListBox?.SelectedItem as GroupedActivityCard;
        }

        private TeamActivityItem GetSelectedItem()
        {
            return GetSelectedCard()?.Primary;
        }

        private void OnFeedSelectionChanged()
        {
            if (_suppressSelectionRead)
                return;
            var selected = GetSelectedCard();
            if (selected != null && selected.HasUnread && _readStore != null)
            {
                if (_readStore.MarkIssueRead(selected.IssueId))
                {
                    selected.HasUnread = false;
                    AnyReadStateChanged = true;
                    RefreshKpis();
                    _feedListBox.Invalidate();
                }
            }

            UpdatePreviewPane();
        }

        private void UpdatePreviewPane()
        {
            var card = GetSelectedCard();
            var item = card?.Primary;
            if (card == null || item == null)
            {
                _jumpButton.Enabled = false;
                _jumpButton.Text = Loc.Format("Activity.JumpButton", "Issue");
                _previewContentHost.Visible = false;
                _previewEmptyStateLabel.Visible = true;
                _previewPictureBox.Image = null;
                return;
            }

            _previewEmptyStateLabel.Visible = false;
            _previewContentHost.Visible = true;

            _issuesById.TryGetValue(item.IssueId, out var issue);
            var displayId = !string.IsNullOrWhiteSpace(item.IssueDisplayId)
                ? item.IssueDisplayId
                : (issue?.DisplayId ?? "ISSUE");

            _jumpButton.Enabled = true;
            _jumpButton.Text = Loc.Format("Activity.JumpButton", displayId);
            _previewHeaderLabel.Text = "PREVIEW · " + displayId;
            _previewTitleLabel.Text = issue?.Title ?? item.IssueTitle ?? string.Empty;

            var status = issue?.Status ?? item.CurrentStatus;
            var priority = issue?.Priority ?? item.CurrentPriority;
            _previewStatusPill.SetPill(
                IssueStatusDisplay.GetDisplayName(status),
                UiTheme.GetStatusForeColor(status),
                UiTheme.GetStatusBackColor(status));
            _previewPriorityPill.SetPill(
                Loc.Priority(priority),
                UiTheme.GetPriorityForeColor(priority),
                UiTheme.GetPriorityBackColor(priority));

            var previewImage = ResolvePreviewImage(item.IssueId);
            _previewPictureBox.Image = previewImage;
            _previewPictureBox.Invalidate();
            _previewNoImageLabel.Visible = previewImage == null;

            string spotCaption;
            Color spotBg;
            Color spotFg;
            string detailText;
            var localTime = Loc.FormatLocalDateTime(item.OccurredAtUtc);
            var actorDisplay = FormatActorBadgeOrName(item.Actor);
            if (string.IsNullOrWhiteSpace(actorDisplay))
            {
                actorDisplay = "User";
            }

            switch (item.Kind)
            {
                case TeamActivityKind.Created:
                    spotCaption = Loc.Get("Activity.SpotlightCreated");
                    spotBg = UiTheme.SuccessSoft;
                    spotFg = UiTheme.Success;
                    detailText = $"{actorDisplay} · {Loc.Get("Activity.KindCreated")} · {localTime}";
                    break;
                case TeamActivityKind.StatusChanged:
                    spotCaption = Loc.Get("Activity.SpotlightStatus");
                    spotBg = UiTheme.BrandSoft;
                    spotFg = UiTheme.BrandDark;
                    detailText = $"{actorDisplay} · {FormatStatusName(item.PreviousStatus)} → {FormatStatusName(item.NewStatus)} · {localTime}";
                    break;
                case TeamActivityKind.CommentAdded:
                    spotCaption = Loc.Get("Activity.SpotlightComment");
                    spotBg = UiTheme.GoldSoft;
                    spotFg = UiTheme.Gold;
                    detailText = $"{actorDisplay} · {Loc.Get("Activity.KindComment")} · {localTime}";
                    break;
                default:
                    spotCaption = Loc.Get("Activity.SpotlightUpdated");
                    spotBg = UiTheme.SurfaceAlt;
                    spotFg = UiTheme.Ink2;
                    detailText = $"{actorDisplay} · {FormatStepSummary(item)} · {localTime}";
                    break;
            }

            _previewSpotlightPanel.BackColor = spotBg;
            _previewSpotlightTitle.Text = spotCaption;
            _previewSpotlightTitle.ForeColor = spotFg;
            _previewSpotlightDetail.Text = detailText;
            _previewAvatarBox.Invalidate();

            var rawCreatedBy = !string.IsNullOrWhiteSpace(issue?.CreatedBy) ? issue.CreatedBy : item.Actor;
            var createdBy = FormatActorBadgeOrName(rawCreatedBy);
            if (string.IsNullOrWhiteSpace(createdBy))
            {
                createdBy = rawCreatedBy;
            }

            var assignee = string.IsNullOrWhiteSpace(issue?.Assignee)
                ? Loc.Get("Common.Unassigned")
                : FormatActorBadgeOrName(issue.Assignee);
            var level = string.IsNullOrWhiteSpace(issue?.Level) ? Loc.Get("Common.NotSet") : issue.Level;
            var location = string.IsNullOrWhiteSpace(issue?.Location) ? Loc.Get("Common.NotSet") : issue.Location;
            _previewMetaLabel.Text = string.Format(
                "{0}: {1}  ·  {2}: {3}\r\n{4}: {5}  ·  {6}: {7}",
                Loc.Get("Activity.PreviewCreatedBy"), createdBy,
                Loc.Get("Activity.PreviewAssignee"), assignee,
                Loc.Get("Activity.PreviewLevel"), level,
                Loc.Get("Activity.PreviewLocation"), location);

            _currentTimelineEvents = card.AllIssueEvents ?? Array.Empty<TeamActivityItem>();
            _previewDescHeaderLabel.Text = Loc.Get("Detail.Description");
            _previewDescBox.Text = string.IsNullOrWhiteSpace(issue?.Description) ? "—" : issue.Description.Trim();
            _previewContentHost.AutoScrollPosition = Point.Empty;
            RefreshPreviewTimeline();
        }

        private void UpdatePreviewBlockHeights()
        {
            if (_previewContentHost == null || _previewTimelinePanel == null || _previewDescBox == null)
            {
                return;
            }

            var availWidth = Math.Max(
                180,
                _previewContentHost.ClientSize.Width
                - _previewContentHost.Padding.Horizontal
                - SystemInformation.VerticalScrollBarWidth
                - 14);

            const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            var descSize = TextRenderer.MeasureText(
                string.IsNullOrEmpty(_previewDescBox.Text) ? " " : _previewDescBox.Text,
                _previewDescBox.Font,
                new Size(availWidth, int.MaxValue),
                flags);

            var nextTlHeight = Math.Max(56, _previewTimelinePanel.MeasureRequiredHeight(availWidth));
            var nextDescHeight = Math.Max(52, descSize.Height + 16);
            if (_previewTimelinePanel.Height != nextTlHeight || _previewDescBox.Height != nextDescHeight)
            {
                _previewContentHost.SuspendLayout();
                _previewTimelinePanel.Height = nextTlHeight;
                _previewDescBox.Height = nextDescHeight;
                _previewContentHost.ResumeLayout(true);
            }
        }

        private void ForwardPreviewMouseWheel(object sender, MouseEventArgs e)
        {
            if (_previewContentHost == null || e == null || e.Delta == 0)
            {
                return;
            }

            var cur = _previewContentHost.AutoScrollPosition;
            var step = (int)Math.Round((e.Delta / 120.0) * 40.0);
            if (step == 0)
            {
                step = e.Delta > 0 ? 20 : -20;
            }

            var nextY = Math.Max(0, -cur.Y - step);
            _previewContentHost.AutoScrollPosition = new Point(-cur.X, nextY);
            if (e is HandledMouseEventArgs handled)
            {
                handled.Handled = true;
            }
        }

        private static string FormatStepSummary(TeamActivityItem ev)
        {
            if (ev == null)
            {
                return string.Empty;
            }

            switch (ev.Kind)
            {
                case TeamActivityKind.Created:
                    return Loc.Get("Activity.KindCreated");
                case TeamActivityKind.StatusChanged:
                    return $"{FormatStatusName(ev.PreviousStatus)} → {FormatStatusName(ev.NewStatus)}";
                case TeamActivityKind.CommentAdded:
                    var body = (ev.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                    return $"\"{body}\"";
                default:
                    if (ev.HasChangedFieldToken("Clash import"))
                    {
                        return Loc.Get("Activity.StepClashImport");
                    }

                    if (ev.HasChangedFieldToken("ViewpointReference") || ev.HasChangedFieldToken("Viewpoint"))
                    {
                        return Loc.Get("Activity.StepViewpointSaved");
                    }

                    if (ev.HasChangedFieldToken("Images"))
                    {
                        return Loc.Get("Activity.StepImageAdded");
                    }

                    return string.IsNullOrWhiteSpace(ev.ChangedFieldsSummary)
                        ? Loc.Get("Activity.KindUpdated")
                        : ev.ChangedFieldsSummary;
            }
        }

        private void MarkAllAsRead()
        {
            if (_readStore == null)
            {
                return;
            }

            _readStore.MarkAllRead(_allActivities, _issuesById.Values);
            foreach (var c in _filteredCards)
            {
                c.HasUnread = false;
            }

            AnyReadStateChanged = true;
            RefreshKpis();
            if (_filterKind == ActivityFilterKind.Unread)
            {
                ApplyFilters();
            }
            else
            {
                _feedListBox.Invalidate();
            }
        }

        private void RequestJumpSelected()
        {
            var item = GetSelectedItem();
            if (item == null)
            {
                return;
            }

            if (_readStore != null && _readStore.MarkIssueRead(item.IssueId))
            {
                AnyReadStateChanged = true;
            }

            SelectedJumpIssueId = item.IssueId;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void FeedListBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _feedListBox.Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0)
            {
                return;
            }

            var groupedCard = _feedListBox.Items[e.Index] as GroupedActivityCard;
            var item = groupedCard?.Primary;
            if (groupedCard == null || item == null)
            {
                return;
            }

            var capacity = _itemBuffer.MaximumBuffer;
            if (e.Bounds.Width > capacity.Width || e.Bounds.Height > capacity.Height)
            {
                _itemBuffer.MaximumBuffer = new Size(
                    Math.Max(e.Bounds.Width, capacity.Width),
                    Math.Max(e.Bounds.Height, capacity.Height));
            }

            using (var buffered = _itemBuffer.Allocate(e.Graphics, e.Bounds))
            {
                var g = buffered.Graphics;
                g.ResetTransform();
                var localBounds = new Rectangle(0, 0, e.Bounds.Width, e.Bounds.Height);
                using (var bg = new SolidBrush(UiTheme.Canvas))
                {
                    g.FillRectangle(bg, localBounds);
                }

                var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                var card = new Rectangle(8, 3, Math.Max(1, localBounds.Width - 16), Math.Max(1, localBounds.Height - 6));

                Color stripeColor;
                Color pillFore;
                Color pillBack;
                string kindText;
                switch (item.Kind)
                {
                    case TeamActivityKind.Created:
                        stripeColor = UiTheme.Success;
                        pillFore = UiTheme.Success;
                        pillBack = UiTheme.SuccessSoft;
                        kindText = Loc.Get("Activity.KindCreated");
                        break;
                    case TeamActivityKind.StatusChanged:
                        stripeColor = UiTheme.Brand;
                        pillFore = UiTheme.BrandDark;
                        pillBack = UiTheme.BrandSoft;
                        kindText = Loc.Get("Activity.KindStatus");
                        break;
                    case TeamActivityKind.CommentAdded:
                        stripeColor = UiTheme.Gold;
                        pillFore = UiTheme.Gold;
                        pillBack = UiTheme.GoldSoft;
                        kindText = Loc.Get("Activity.KindComment");
                        break;
                    default:
                        stripeColor = UiTheme.Ink3;
                        pillFore = UiTheme.Ink2;
                        pillBack = UiTheme.NeutralSoft;
                        kindText = Loc.Get("Activity.KindUpdated");
                        break;
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = UiTheme.CreateRoundedRectangle(card, 6))
                {
                    using (var fill = new SolidBrush(selected ? UiTheme.BrandSoft : UiTheme.Surface))
                    {
                        g.FillPath(fill, path);
                    }

                    var clipState = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    using (var accent = new SolidBrush(stripeColor))
                    {
                        g.FillRectangle(accent, new Rectangle(card.X, card.Y, 4, card.Height));
                    }
                    g.Restore(clipState);

                    using (var border = new Pen(selected ? UiTheme.Brand : UiTheme.Line, selected ? 1.5f : 1f))
                    {
                        g.DrawPath(border, path);
                    }
                }

                var isUnread = groupedCard.HasUnread;
                var leftX = card.X + 12;
                if (isUnread)
                {
                    using (var dotBrush = new SolidBrush(stripeColor))
                    {
                        g.FillEllipse(dotBrush, leftX, card.Y + 18, 7, 7);
                    }
                    leftX += 11;
                }

                var resolvedActor = ResolveActorDisplay(item.Actor);
                var avatarRect = new Rectangle(leftX, card.Y + 10, 26, 26);
                UiTheme.DrawActorAvatar(g, avatarRect, string.IsNullOrWhiteSpace(resolvedActor) ? item.Actor : resolvedActor, UiTheme.SmallBoldFont);

                var contentLeft = avatarRect.Right + 8;
                var contentRight = card.Right - 10;
                var relText = Loc.FormatRelativeTime(item.OccurredAtUtc);
                var relWidth = Math.Min(110, TextRenderer.MeasureText(g, relText, UiTheme.SmallBoldFont).Width + 4);
                var relRect = new Rectangle(Math.Max(contentLeft, contentRight - relWidth), card.Y + 8, Math.Max(1, relWidth), 18);
                TextRenderer.DrawText(
                    g,
                    relText,
                    UiTheme.SmallBoldFont,
                    relRect,
                    UiTheme.Ink2,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                var actorAreaRight = relRect.X - 6;
                var availActorWidth = Math.Max(1, actorAreaRight - contentLeft);
                var badgedActor = FormatActorBadgeOrName(item.Actor);
                var actorName = string.IsNullOrWhiteSpace(badgedActor) ? "User" : badgedActor;
                var actorWidth = Math.Max(1, Math.Min(availActorWidth, TextRenderer.MeasureText(g, actorName, UiTheme.EmphasizedFont).Width + 4));
                TextRenderer.DrawText(
                    g,
                    actorName,
                    UiTheme.EmphasizedFont,
                    new Rectangle(contentLeft, card.Y + 8, actorWidth, 18),
                    UiTheme.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                var kindWidth = TextRenderer.MeasureText(g, kindText, UiTheme.MicroBoldFont).Width + 14;
                var kindX = contentLeft + actorWidth + 4;
                if (kindX + kindWidth <= actorAreaRight)
                {
                    UiTheme.DrawPill(g, new Rectangle(kindX, card.Y + 8, kindWidth, 18), kindText, pillFore, pillBack, UiTheme.MicroBoldFont);

                    var nextX = kindX + kindWidth + 4;
                    if (!groupedCard.OnlyCreationSetup && groupedCard.MeaningfulEventCount > 1)
                    {
                        var chipText = Loc.Format("Activity.PreviousUpdatesChip", groupedCard.MeaningfulEventCount - 1);
                        var chipWidth = TextRenderer.MeasureText(g, chipText, UiTheme.MicroBoldFont).Width + 12;
                        if (nextX + chipWidth <= actorAreaRight)
                        {
                            UiTheme.DrawPill(g, new Rectangle(nextX, card.Y + 8, chipWidth, 18), chipText, UiTheme.Ink2, UiTheme.NeutralSoft, UiTheme.MicroBoldFont);
                            nextX += chipWidth + 4;
                        }
                    }

                    if (groupedCard.HasMentionToSelf)
                    {
                        var mentionBadgeText = Loc.Get("Mention.Badge");
                        var mentionBadgeWidth = TextRenderer.MeasureText(g, mentionBadgeText, UiTheme.MicroBoldFont).Width + 12;
                        if (nextX + mentionBadgeWidth <= actorAreaRight)
                        {
                            UiTheme.DrawPill(g, new Rectangle(nextX, card.Y + 8, mentionBadgeWidth, 18), mentionBadgeText, UiTheme.Brand, UiTheme.BrandSoft, UiTheme.MicroBoldFont);
                        }
                    }
                }

                var line2Text = $"{item.IssueDisplayId} · {item.IssueTitle}";
                TextRenderer.DrawText(
                    g,
                    line2Text,
                    UiTheme.SmallFont,
                    new Rectangle(contentLeft, card.Y + 28, Math.Max(1, contentRight - contentLeft), 16),
                    UiTheme.Ink2,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                string line3Text;
                if (item.Kind == TeamActivityKind.StatusChanged)
                {
                    line3Text = $"{FormatStatusName(item.PreviousStatus)} → {FormatStatusName(item.NewStatus)}";
                }
                else if (item.Kind == TeamActivityKind.CommentAdded)
                {
                    line3Text = "💬 " + (item.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                }
                else if (item.Kind == TeamActivityKind.Created
                    && groupedCard.OnlyCreationSetup
                    && (groupedCard.HasCreationSnapshot || groupedCard.HasCreationViewpoint))
                {
                    var setupLabel = groupedCard.HasCreationSnapshot && groupedCard.HasCreationViewpoint
                        ? Loc.Get("Activity.CreatedWithSetup")
                        : (groupedCard.HasCreationSnapshot
                            ? Loc.Get("Activity.CreatedWithSnapshot")
                            : Loc.Get("Activity.CreatedWithViewpoint"));
                    line3Text = $"{Loc.FormatLocalDateTime(item.OccurredAtUtc)} · {setupLabel}";
                }
                else
                {
                    line3Text = Loc.FormatLocalDateTime(item.OccurredAtUtc);
                }

                TextRenderer.DrawText(
                    g,
                    line3Text,
                    UiTheme.SmallBoldFont,
                    new Rectangle(contentLeft, card.Y + 46, Math.Max(1, contentRight - contentLeft), 16),
                    item.Kind == TeamActivityKind.StatusChanged ? UiTheme.BrandDark : UiTheme.Ink3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                buffered.Render(e.Graphics);
            }
        }

        private static string FormatStatusName(string raw)
        {
            return IssueStatusDisplay.TryParseFlexible(raw, out var parsed)
                ? IssueStatusDisplay.GetDisplayName(parsed)
                : (raw ?? string.Empty);
        }

        private Image ResolvePreviewImage(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                return null;
            }

            if (_previewImageCache.TryGetValue(issueId, out var cached))
            {
                return cached;
            }

            if (_previewImagePathProvider != null && !_missingPreviewImages.Contains(issueId))
            {
                try
                {
                    var imagePath = _previewImagePathProvider(issueId);
                    if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
                    {
                        var loaded = LoadHighResPreviewBitmap(imagePath);
                        if (loaded != null)
                        {
                            while (_previewImageCache.Count >= MaxPreviewCacheCount && _previewImageOrder.Count > 0)
                            {
                                var oldestId = _previewImageOrder.Dequeue();
                                if (_previewImageCache.TryGetValue(oldestId, out var oldestImg))
                                {
                                    _previewImageCache.Remove(oldestId);
                                    if (ReferenceEquals(_previewPictureBox?.Image, oldestImg))
                                    {
                                        _previewPictureBox.Image = null;
                                    }

                                    oldestImg?.Dispose();
                                }
                            }

                            _previewImageCache[issueId] = loaded;
                            _previewImageOrder.Enqueue(issueId);
                            return loaded;
                        }
                    }

                    _missingPreviewImages.Add(issueId);
                }
                catch
                {
                    _missingPreviewImages.Add(issueId);
                }
            }

            try
            {
                return _thumbnailProvider?.Invoke(issueId);
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap LoadHighResPreviewBitmap(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var source = Image.FromStream(fs))
            {
                if (source.Width <= 0 || source.Height <= 0)
                {
                    return null;
                }

                var scale = Math.Min(
                    1.0,
                    Math.Min(
                        (double)MaxPreviewImageWidth / source.Width,
                        (double)MaxPreviewImageHeight / source.Height));
                var targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
                var targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale));

                var result = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(result))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    using (var attrs = new ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(
                            source,
                            new Rectangle(0, 0, targetWidth, targetHeight),
                            0,
                            0,
                            source.Width,
                            source.Height,
                            GraphicsUnit.Pixel,
                            attrs);
                    }
                }

                return result;
            }
        }

        private sealed class HighQualityPictureBox : PictureBox
        {
            public HighQualityPictureBox()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            protected override void OnPaint(PaintEventArgs pe)
            {
                pe.Graphics.Clear(BackColor);
                var img = Image;
                if (img == null || ClientSize.Width <= 0 || ClientSize.Height <= 0 || img.Width <= 0 || img.Height <= 0)
                {
                    return;
                }

                var scale = Math.Min(
                    (double)ClientSize.Width / img.Width,
                    (double)ClientSize.Height / img.Height);
                var drawWidth = Math.Max(1, (int)Math.Round(img.Width * scale));
                var drawHeight = Math.Max(1, (int)Math.Round(img.Height * scale));
                var destRect = new Rectangle(
                    (ClientSize.Width - drawWidth) / 2,
                    (ClientSize.Height - drawHeight) / 2,
                    drawWidth,
                    drawHeight);

                var prevInterpolation = pe.Graphics.InterpolationMode;
                var prevSmoothing = pe.Graphics.SmoothingMode;
                var prevPixelOffset = pe.Graphics.PixelOffsetMode;
                var prevCompositing = pe.Graphics.CompositingQuality;
                try
                {
                    pe.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    pe.Graphics.SmoothingMode = SmoothingMode.HighQuality;
                    pe.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    pe.Graphics.CompositingQuality = CompositingQuality.HighQuality;
                    using (var attrs = new ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        pe.Graphics.DrawImage(
                            img,
                            destRect,
                            0,
                            0,
                            img.Width,
                            img.Height,
                            GraphicsUnit.Pixel,
                            attrs);
                    }
                }
                finally
                {
                    pe.Graphics.InterpolationMode = prevInterpolation;
                    pe.Graphics.SmoothingMode = prevSmoothing;
                    pe.Graphics.PixelOffsetMode = prevPixelOffset;
                    pe.Graphics.CompositingQuality = prevCompositing;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                if (_previewPictureBox != null)
                {
                    _previewPictureBox.Image = null;
                }

                foreach (var img in _previewImageCache.Values)
                {
                    try
                    {
                        img?.Dispose();
                    }
                    catch
                    {
                    }
                }

                _previewImageCache.Clear();
                _previewImageOrder.Clear();
                _missingPreviewImages.Clear();
                _itemBuffer.Dispose();
            }

            base.Dispose(disposing);
        }

        private sealed class ActivityTimelinePanel : Control
        {
            private enum TimelineCategory
            {
                Comment = 0,
                Status = 1,
                Media = 2,
                Update = 3,
                Created = 4
            }

            private sealed class TimelineNodeModel
            {
                public TeamActivityItem Event { get; set; }
                public TimelineCategory Category { get; set; }
                public IList<TeamActivityItem> BurstChildren { get; } = new List<TeamActivityItem>();
                public IList<TeamActivityItem> SetupChildren { get; } = new List<TeamActivityItem>();
                public bool IsBurstChild { get; set; }
                public bool IsSetupChild { get; set; }
            }

            private sealed class TimelineDateGroup
            {
                public DateTime LocalDate { get; set; }
                public string HeaderText { get; set; }
                public IList<TimelineNodeModel> Nodes { get; } = new List<TimelineNodeModel>();
            }

            private sealed class ActionHit
            {
                public Rectangle Bounds { get; set; }
                public Guid AnchorId { get; set; }
                public bool IsSetupToggle { get; set; }
            }

            private readonly Func<string, string> _resolveActor;
            private readonly Func<string, string> _resolveCode;
            private readonly IList<TeamMemberEntry> _members;
            private readonly HashSet<Guid> _expandedBurstIds = new HashSet<Guid>();
            private readonly HashSet<Guid> _expandedSetupIds = new HashSet<Guid>();
            private readonly List<ActionHit> _actionHits = new List<ActionHit>();
            private IList<TeamActivityItem> _sourceEvents = Array.Empty<TeamActivityItem>();
            private TimelineFilterMode _filterMode = TimelineFilterMode.All;
            private bool _collapseNoise = true;
            private IList<TimelineDateGroup> _groups = Array.Empty<TimelineDateGroup>();

            public int RenderedEntryCount { get; private set; }
            public event EventHandler TimelineHeightChanged;

            public ActivityTimelinePanel(
                Func<string, string> resolveActor,
                Func<string, string> resolveCode,
                IList<TeamMemberEntry> members)
            {
                _resolveActor = resolveActor ?? (s => s ?? string.Empty);
                _resolveCode = resolveCode ?? (_ => null);
                _members = members ?? Array.Empty<TeamMemberEntry>();
                BackColor = UiTheme.Surface;
                DoubleBuffered = true;
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.UserPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.ResizeRedraw,
                    true);
            }

            public void Bind(IList<TeamActivityItem> events, TimelineFilterMode filterMode, bool collapseNoise)
            {
                _sourceEvents = events ?? Array.Empty<TeamActivityItem>();
                _filterMode = filterMode;
                _collapseNoise = collapseNoise;
                RebuildGroups();
                Invalidate();
            }

            public int MeasureRequiredHeight(int targetWidth)
            {
                var width = Math.Max(220, targetWidth);
                if (_groups == null || _groups.Count == 0)
                {
                    return 64;
                }

                var y = 4;
                for (var g = 0; g < _groups.Count; g++)
                {
                    y += 26; // date header
                    var group = _groups[g];
                    for (var i = 0; i < group.Nodes.Count; i++)
                    {
                        y += MeasureCardHeight(group.Nodes[i], width) + 8;
                    }
                    y += 4;
                }

                return Math.Max(64, y);
            }

            private void RebuildGroups()
            {
                var source = (_sourceEvents ?? Array.Empty<TeamActivityItem>())
                    .Where(e => e != null)
                    .Where(e => _filterMode == TimelineFilterMode.All
                        || (_filterMode == TimelineFilterMode.Comments && e.Kind == TeamActivityKind.CommentAdded)
                        || (_filterMode == TimelineFilterMode.Changes && e.Kind != TeamActivityKind.CommentAdded))
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .ToList();

                var createdEvent = source.FirstOrDefault(e => e.Kind == TeamActivityKind.Created);
                var setupSet = new HashSet<TeamActivityItem>();
                var setupItems = new List<TeamActivityItem>();
                if (_collapseNoise && _filterMode != TimelineFilterMode.Comments && createdEvent != null)
                {
                    foreach (var ev in source)
                    {
                        if (ev.IsCreationSetupNoise(createdEvent))
                        {
                            setupSet.Add(ev);
                            setupItems.Add(ev);
                        }
                    }
                }

                var flat = new List<TimelineNodeModel>();
                for (var i = 0; i < source.Count; i++)
                {
                    var ev = source[i];
                    if (setupSet.Contains(ev))
                    {
                        continue;
                    }

                    var cat = ClassifyCategory(ev);
                    if (_collapseNoise && flat.Count > 0)
                    {
                        var prev = flat[flat.Count - 1];
                        var burstKey = GetBurstKey(ev);
                        var prevKey = GetBurstKey(prev.Event);
                        if (!string.IsNullOrEmpty(burstKey)
                            && string.Equals(burstKey, prevKey, StringComparison.Ordinal)
                            && string.Equals(_resolveActor(prev.Event.Actor), _resolveActor(ev.Actor), StringComparison.OrdinalIgnoreCase)
                            && Math.Abs((prev.Event.OccurredAtUtc - ev.OccurredAtUtc).TotalMinutes) <= 10.0)
                        {
                            prev.BurstChildren.Add(ev);
                            continue;
                        }
                    }

                    var node = new TimelineNodeModel { Event = ev, Category = cat };
                    if (ev == createdEvent && setupItems.Count > 0)
                    {
                        foreach (var s in setupItems)
                        {
                            node.SetupChildren.Add(s);
                        }
                    }

                    flat.Add(node);
                }

                // Materialize expanded burst/setup children into display list
                var expanded = new List<TimelineNodeModel>();
                for (var i = 0; i < flat.Count; i++)
                {
                    var node = flat[i];
                    expanded.Add(node);

                    if (node.BurstChildren.Count > 0 && _expandedBurstIds.Contains(node.Event.ActivityId))
                    {
                        foreach (var child in node.BurstChildren)
                        {
                            expanded.Add(new TimelineNodeModel
                            {
                                Event = child,
                                Category = ClassifyCategory(child),
                                IsBurstChild = true
                            });
                        }
                    }

                    if (node.SetupChildren.Count > 0 && _expandedSetupIds.Contains(node.Event.ActivityId))
                    {
                        foreach (var child in node.SetupChildren)
                        {
                            expanded.Add(new TimelineNodeModel
                            {
                                Event = child,
                                Category = ClassifyCategory(child),
                                IsSetupChild = true
                            });
                        }
                    }
                }

                RenderedEntryCount = expanded.Count;

                var groups = new List<TimelineDateGroup>();
                for (var i = 0; i < expanded.Count; i++)
                {
                    var node = expanded[i];
                    var localDate = node.Event.OccurredAtUtc.ToLocalTime().Date;
                    TimelineDateGroup grp = groups.Count > 0 && groups[groups.Count - 1].LocalDate == localDate
                        ? groups[groups.Count - 1]
                        : null;
                    if (grp == null)
                    {
                        grp = new TimelineDateGroup { LocalDate = localDate };
                        groups.Add(grp);
                    }

                    grp.Nodes.Add(node);
                }

                for (var i = 0; i < groups.Count; i++)
                {
                    var dateText = Loc.FormatShortDate(groups[i].LocalDate);
                    groups[i].HeaderText = i == 0 && groups.Count > 1
                        ? dateText + " · " + Loc.Get("Activity.TimelineLatestTag")
                        : dateText;
                }

                _groups = groups;
            }

            private static TimelineCategory ClassifyCategory(TeamActivityItem ev)
            {
                if (ev == null)
                {
                    return TimelineCategory.Update;
                }

                switch (ev.Kind)
                {
                    case TeamActivityKind.CommentAdded:
                        return TimelineCategory.Comment;
                    case TeamActivityKind.StatusChanged:
                        return TimelineCategory.Status;
                    case TeamActivityKind.Created:
                        return TimelineCategory.Created;
                    default:
                        if (ev.HasChangedFieldToken("Images")
                            || ev.HasChangedFieldToken("ImageRole")
                            || ev.HasChangedFieldToken("ViewpointReference")
                            || ev.HasChangedFieldToken("Viewpoint")
                            || ev.HasChangedFieldToken("Clash import"))
                        {
                            return TimelineCategory.Media;
                        }

                        return TimelineCategory.Update;
                }
            }

            private static string GetBurstKey(TeamActivityItem ev)
            {
                if (ev == null || ev.Kind != TeamActivityKind.Updated)
                {
                    return null;
                }

                if (ev.HasChangedFieldToken("ViewpointReference") || ev.HasChangedFieldToken("Viewpoint"))
                {
                    return "Media:Viewpoint";
                }

                if (ev.HasChangedFieldToken("Images"))
                {
                    return "Media:Images";
                }

                if (ev.HasChangedFieldToken("Clash import"))
                {
                    return "Media:ClashImport";
                }

                return null;
            }

            private static void GetCategoryStyle(
                TimelineCategory category,
                out string label,
                out Color dotColor,
                out Color pillFg,
                out Color pillBg,
                out Color cardBg,
                out Color cardBorder)
            {
                switch (category)
                {
                    case TimelineCategory.Comment:
                        label = Loc.Get("Activity.TimelineCatComment");
                        dotColor = UiTheme.Brand;
                        pillFg = UiTheme.BrandDark;
                        pillBg = UiTheme.BrandSoft;
                        cardBg = Color.FromArgb(0xF7, 0xFA, 0xFF);
                        cardBorder = Color.FromArgb(0xC7, 0xDD, 0xF6);
                        break;
                    case TimelineCategory.Status:
                        label = Loc.Get("Activity.TimelineCatStatus");
                        dotColor = UiTheme.Warn;
                        pillFg = UiTheme.Warn;
                        pillBg = UiTheme.WarnSoft;
                        cardBg = Color.FromArgb(0xFF, 0xFD, 0xF8);
                        cardBorder = Color.FromArgb(0xF3, 0xDE, 0xC0);
                        break;
                    case TimelineCategory.Media:
                        label = Loc.Get("Activity.TimelineCatMedia");
                        dotColor = UiTheme.Info;
                        pillFg = UiTheme.Info;
                        pillBg = UiTheme.InfoSoft;
                        cardBg = Color.FromArgb(0xF7, 0xFC, 0xFD);
                        cardBorder = Color.FromArgb(0xC7, 0xE8, 0xEF);
                        break;
                    case TimelineCategory.Created:
                        label = Loc.Get("Activity.TimelineCatCreated");
                        dotColor = UiTheme.Success;
                        pillFg = UiTheme.Success;
                        pillBg = UiTheme.SuccessSoft;
                        cardBg = Color.FromArgb(0xF6, 0xFC, 0xF8);
                        cardBorder = Color.FromArgb(0xC4, 0xE8, 0xCE);
                        break;
                    default:
                        label = Loc.Get("Activity.TimelineCatUpdate");
                        dotColor = Color.FromArgb(0x64, 0x74, 0x8B);
                        pillFg = UiTheme.Ink2;
                        pillBg = UiTheme.NeutralSoft;
                        cardBg = UiTheme.SurfaceAlt;
                        cardBorder = UiTheme.LineStrong;
                        break;
                }
            }

            private int MeasureCardHeight(TimelineNodeModel node, int totalWidth)
            {
                var cardX = 24;
                var cardW = Math.Max(140, totalWidth - cardX - 2);
                const int pillW = 62;
                var timeStr = node.Event.OccurredAtUtc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
                var timeW = TextRenderer.MeasureText(timeStr, UiTheme.SmallFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                var headX = cardX + 10 + pillW + 8;
                var headW = Math.Max(60, (cardX + cardW - 10 - timeW - 8) - headX);

                var headH = MeasureHeadlineHeight(node, headW);
                var row1H = Math.Max(20, headH);
                const int row2H = 18;
                return 8 + row1H + 6 + row2H + 8;
            }

            private int MeasureHeadlineHeight(TimelineNodeModel node, int headW)
            {
                var ev = node.Event;
                if (ev.Kind == TeamActivityKind.CommentAdded)
                {
                    var tokens = TokenizeMentions((ev.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim());
                    return LayoutWrappedTokens(null, tokens, 0, 0, headW, paint: false);
                }

                if (ev.Kind == TeamActivityKind.StatusChanged)
                {
                    var prevText = FormatStatusName(ev.PreviousStatus);
                    var nextText = FormatStatusName(ev.NewStatus);
                    var prevW = MeasurePillWidth(prevText, UiTheme.MicroBoldFont);
                    var nextW = MeasurePillWidth(nextText, UiTheme.MicroBoldFont);
                    var arrowW = 16;
                    return prevW + arrowW + nextW <= headW ? 20 : 42;
                }

                if (ev.Kind == TeamActivityKind.Updated
                    && (!string.IsNullOrWhiteSpace(ev.FieldChangePreviousValue) || !string.IsNullOrWhiteSpace(ev.FieldChangeNewValue)))
                {
                    var fieldLabel = string.IsNullOrWhiteSpace(ev.ChangedFieldsSummary)
                        ? Loc.Get("Activity.KindUpdated") + ":"
                        : ev.ChangedFieldsSummary + ":";
                    var oldText = string.IsNullOrWhiteSpace(ev.FieldChangePreviousValue)
                        ? (string.Equals(ev.ChangedFieldsSummary, "Assignee", StringComparison.OrdinalIgnoreCase)
                            ? Loc.Get("Common.Unassigned")
                            : Loc.Get("Common.NotSet"))
                        : ev.FieldChangePreviousValue;
                    var newText = string.IsNullOrWhiteSpace(ev.FieldChangeNewValue)
                        ? Loc.Get("Common.NotSet")
                        : ev.FieldChangeNewValue;
                    var fW = TextRenderer.MeasureText(fieldLabel, UiTheme.SmallBoldFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                    var oW = TextRenderer.MeasureText(oldText, UiTheme.SmallFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                    var nW = MeasurePillWidth(newText, UiTheme.MicroBoldFont);
                    return fW + 6 + oW + 18 + nW <= headW ? 20 : 42;
                }

                var stepText = BuildDisplayHeadlineText(node);
                var toggleW = node.BurstChildren.Count > 0 ? 64 : 0;
                var availTextW = Math.Max(48, headW - toggleW);
                var size = TextRenderer.MeasureText(
                    stepText,
                    UiTheme.SmallBoldFont,
                    new Size(availTextW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                return Math.Max(18, size.Height);
            }

            private string BuildDisplayHeadlineText(TimelineNodeModel node)
            {
                var step = FormatStepSummary(node.Event);
                if (node.BurstChildren.Count > 0 && !_expandedBurstIds.Contains(node.Event.ActivityId))
                {
                    return Loc.Format("Activity.TimelineBurstFormat", step, node.BurstChildren.Count + 1);
                }

                return step;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                _actionHits.Clear();

                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(BackColor);

                if (_groups == null || _groups.Count == 0)
                {
                    TextRenderer.DrawText(
                        g,
                        Loc.Get("Activity.TimelineEmptyFiltered"),
                        UiTheme.SmallFont,
                        new Rectangle(8, 12, Math.Max(80, ClientSize.Width - 16), 36),
                        UiTheme.Ink3,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    return;
                }

                var y = 4;
                var width = Math.Max(220, ClientSize.Width);
                for (var gIdx = 0; gIdx < _groups.Count; gIdx++)
                {
                    var group = _groups[gIdx];
                    DrawDateDivider(g, group.HeaderText, y, width);
                    y += 26;

                    if (group.Nodes.Count == 0)
                    {
                        continue;
                    }

                    var nodeRects = new List<Rectangle>(group.Nodes.Count);
                    var scanY = y;
                    for (var nIdx = 0; nIdx < group.Nodes.Count; nIdx++)
                    {
                        var h = MeasureCardHeight(group.Nodes[nIdx], width);
                        nodeRects.Add(new Rectangle(24, scanY, Math.Max(140, width - 26), h));
                        scanY += h + 8;
                    }

                    if (nodeRects.Count > 1)
                    {
                        var railTop = nodeRects[0].Top + 14;
                        var railBottom = nodeRects[nodeRects.Count - 1].Top + 14;
                        using (var railPen = new Pen(UiTheme.Line, 2f))
                        {
                            g.DrawLine(railPen, 11, railTop, 11, railBottom);
                        }
                    }

                    for (var nIdx = 0; nIdx < group.Nodes.Count; nIdx++)
                    {
                        DrawNode(g, group.Nodes[nIdx], nodeRects[nIdx]);
                    }

                    y = scanY + 4;
                }
            }

            private static void DrawDateDivider(Graphics g, string text, int y, int width)
            {
                var pillW = MeasurePillWidth(text, UiTheme.MicroBoldFont);
                var pillRect = new Rectangle(4, y + 3, pillW, 18);
                UiTheme.DrawPill(g, pillRect, text, UiTheme.Ink2, UiTheme.NeutralSoft, UiTheme.MicroBoldFont);

                var lineX = pillRect.Right + 8;
                if (lineX < width - 4)
                {
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        g.DrawLine(pen, lineX, y + 12, width - 4, y + 12);
                    }
                }
            }

            private void DrawNode(Graphics g, TimelineNodeModel node, Rectangle cardRect)
            {
                GetCategoryStyle(
                    node.Category,
                    out var catLabel,
                    out var dotColor,
                    out var pillFg,
                    out var pillBg,
                    out var cardBg,
                    out var cardBorder);

                // Left rail dot
                var dotDiameter = (node.IsBurstChild || node.IsSetupChild) ? 10 : 14;
                var dotRect = new Rectangle(11 - (dotDiameter / 2), cardRect.Top + 15 - (dotDiameter / 2), dotDiameter, dotDiameter);
                using (var halo = new SolidBrush(BackColor))
                {
                    g.FillEllipse(halo, dotRect.X - 2, dotRect.Y - 2, dotRect.Width + 4, dotRect.Height + 4);
                }
                using (var dotBrush = new SolidBrush(dotColor))
                {
                    g.FillEllipse(dotBrush, dotRect);
                }
                using (var innerBrush = new SolidBrush(Color.White))
                {
                    var inner = dotDiameter >= 14 ? 4 : 3;
                    g.FillEllipse(innerBrush, dotRect.X + (dotRect.Width - inner) / 2, dotRect.Y + (dotRect.Height - inner) / 2, inner, inner);
                }

                // Card background + rounded border + left accent bar
                using (var path = UiTheme.CreateRoundedRectangle(cardRect, 5))
                {
                    using (var bgBrush = new SolidBrush(cardBg))
                    {
                        g.FillPath(bgBrush, path);
                    }

                    var prevClip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var stripeBrush = new SolidBrush(dotColor))
                    {
                        g.FillRectangle(stripeBrush, cardRect.X, cardRect.Y, 3, cardRect.Height);
                    }
                    g.Clip = prevClip;

                    using (var borderPen = new Pen(cardBorder))
                    {
                        g.DrawPath(borderPen, path);
                    }
                }

                // Top Row: Category Pill + Right Timestamp + Headline
                const int pillW = 62;
                var pillRect = new Rectangle(cardRect.X + 10, cardRect.Y + 8, pillW, 18);
                UiTheme.DrawPill(g, pillRect, catLabel, pillFg, pillBg, UiTheme.MicroBoldFont);

                var timeText = node.Event.OccurredAtUtc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
                var timeW = TextRenderer.MeasureText(timeText, UiTheme.SmallFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
                var timeRect = new Rectangle(cardRect.Right - 10 - timeW, cardRect.Y + 8, timeW + 2, 18);
                TextRenderer.DrawText(g, timeText, UiTheme.SmallFont, timeRect, UiTheme.Ink3, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                var headX = pillRect.Right + 8;
                var headW = Math.Max(60, timeRect.Left - 8 - headX);
                var headY = cardRect.Y + 8;
                var usedHeadH = DrawHeadline(g, node, headX, headY, headW);

                // Row 2: Actor avatar + Name + [CODE] + optional Setup collapse toggle
                var row2Y = headY + Math.Max(20, usedHeadH) + 5;
                var actorName = _resolveActor(node.Event.Actor);
                if (string.IsNullOrWhiteSpace(actorName))
                {
                    actorName = "User";
                }

                var avatarRect = new Rectangle(pillRect.X, row2Y + 1, 16, 16);
                UiTheme.DrawActorAvatar(g, avatarRect, actorName, UiTheme.MicroBoldFont);

                var curX = avatarRect.Right + 6;
                var nameSize = TextRenderer.MeasureText(actorName, UiTheme.SmallBoldFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                var maxNameW = Math.Max(40, cardRect.Right - 12 - curX);
                var nameRect = new Rectangle(curX, row2Y, Math.Min(nameSize.Width + 2, maxNameW), 18);
                TextRenderer.DrawText(g, actorName, UiTheme.SmallBoldFont, nameRect, UiTheme.Ink2, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                curX = nameRect.Right + 5;

                var code = _resolveCode(node.Event.Actor);
                if (!string.IsNullOrWhiteSpace(code) && curX + 36 < cardRect.Right - 8)
                {
                    var codeW = MeasurePillWidth(code, UiTheme.MicroBoldFont);
                    var codeRect = new Rectangle(curX, row2Y + 1, codeW, 16);
                    UiTheme.DrawPill(g, codeRect, code, UiTheme.Ink2, UiTheme.NeutralSoft, UiTheme.MicroBoldFont);
                    curX = codeRect.Right + 6;
                }

                if (node.SetupChildren.Count > 0 && curX + 70 < cardRect.Right - 8)
                {
                    var isExpanded = _expandedSetupIds.Contains(node.Event.ActivityId);
                    if (!isExpanded)
                    {
                        var noteText = Loc.Format("Activity.TimelineSetupCollapsed", node.SetupChildren.Count);
                        var noteW = TextRenderer.MeasureText(noteText, UiTheme.SmallFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                        var toggleText = $"{Loc.Get("Activity.TimelineExpand")} (+{node.SetupChildren.Count})";
                        var toggleW = MeasurePillWidth(toggleText, UiTheme.MicroBoldFont);
                        if (curX + noteW + 8 + toggleW < cardRect.Right - 8)
                        {
                            TextRenderer.DrawText(g, noteText, UiTheme.SmallFont, new Rectangle(curX, row2Y, noteW + 2, 18), UiTheme.Ink3, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                            curX += noteW + 6;
                        }

                        var toggleRect = new Rectangle(curX, row2Y + 1, toggleW, 16);
                        DrawToggleChip(g, toggleRect, toggleText);
                        _actionHits.Add(new ActionHit { Bounds = toggleRect, AnchorId = node.Event.ActivityId, IsSetupToggle = true });
                    }
                    else
                    {
                        var hideText = Loc.Get("Activity.TimelineHide");
                        var hideW = MeasurePillWidth(hideText, UiTheme.MicroBoldFont);
                        var toggleRect = new Rectangle(curX, row2Y + 1, hideW, 16);
                        DrawToggleChip(g, toggleRect, hideText);
                        _actionHits.Add(new ActionHit { Bounds = toggleRect, AnchorId = node.Event.ActivityId, IsSetupToggle = true });
                    }
                }
            }

            private int DrawHeadline(Graphics g, TimelineNodeModel node, int x, int y, int maxWidth)
            {
                var ev = node.Event;
                if (ev.Kind == TeamActivityKind.CommentAdded)
                {
                    var tokens = TokenizeMentions((ev.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim());
                    return LayoutWrappedTokens(g, tokens, x, y, maxWidth, paint: true);
                }

                if (ev.Kind == TeamActivityKind.StatusChanged)
                {
                    var prevValid = IssueStatusDisplay.TryParseFlexible(ev.PreviousStatus, out var prevEnum);
                    var nextValid = IssueStatusDisplay.TryParseFlexible(ev.NewStatus, out var nextEnum);
                    var prevText = prevValid ? IssueStatusDisplay.GetDisplayName(prevEnum) : FormatStatusName(ev.PreviousStatus);
                    var nextText = nextValid ? IssueStatusDisplay.GetDisplayName(nextEnum) : FormatStatusName(ev.NewStatus);
                    var prevFg = prevValid ? UiTheme.GetStatusForeColor(prevEnum) : UiTheme.Ink2;
                    var prevBg = prevValid ? UiTheme.GetStatusBackColor(prevEnum) : UiTheme.NeutralSoft;
                    var nextFg = nextValid ? UiTheme.GetStatusForeColor(nextEnum) : UiTheme.BrandDark;
                    var nextBg = nextValid ? UiTheme.GetStatusBackColor(nextEnum) : UiTheme.BrandSoft;

                    var prevW = MeasurePillWidth(prevText, UiTheme.MicroBoldFont);
                    var nextW = MeasurePillWidth(nextText, UiTheme.MicroBoldFont);
                    var curX = x;
                    var curY = y;
                    UiTheme.DrawPill(g, new Rectangle(curX, curY, prevW, 18), prevText, prevFg, prevBg, UiTheme.MicroBoldFont);
                    curX += prevW + 2;
                    TextRenderer.DrawText(g, "→", UiTheme.SmallBoldFont, new Rectangle(curX, curY, 16, 18), UiTheme.Ink2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    curX += 16;

                    if (curX + nextW > x + maxWidth)
                    {
                        curX = x;
                        curY += 22;
                    }

                    UiTheme.DrawPill(g, new Rectangle(curX, curY, nextW, 18), nextText, nextFg, nextBg, UiTheme.MicroBoldFont);
                    return curY == y ? 20 : 42;
                }

                if (ev.Kind == TeamActivityKind.Updated
                    && (!string.IsNullOrWhiteSpace(ev.FieldChangePreviousValue) || !string.IsNullOrWhiteSpace(ev.FieldChangeNewValue)))
                {
                    var fieldLabel = string.IsNullOrWhiteSpace(ev.ChangedFieldsSummary)
                        ? Loc.Get("Activity.KindUpdated") + ":"
                        : ev.ChangedFieldsSummary + ":";
                    var oldText = string.IsNullOrWhiteSpace(ev.FieldChangePreviousValue)
                        ? (string.Equals(ev.ChangedFieldsSummary, "Assignee", StringComparison.OrdinalIgnoreCase)
                            ? Loc.Get("Common.Unassigned")
                            : Loc.Get("Common.NotSet"))
                        : ev.FieldChangePreviousValue;
                    var newText = string.IsNullOrWhiteSpace(ev.FieldChangeNewValue)
                        ? Loc.Get("Common.NotSet")
                        : ev.FieldChangeNewValue;

                    var curX = x;
                    var curY = y;
                    var fW = TextRenderer.MeasureText(fieldLabel, UiTheme.SmallBoldFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                    TextRenderer.DrawText(g, fieldLabel, UiTheme.SmallBoldFont, new Rectangle(curX, curY, Math.Min(fW + 2, maxWidth), 18), UiTheme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    curX += fW + 6;

                    var oW = TextRenderer.MeasureText(oldText, UiTheme.SmallFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                    using (var strikeFont = new Font(UiTheme.SmallFont, FontStyle.Strikeout))
                    {
                        TextRenderer.DrawText(g, oldText, strikeFont, new Rectangle(curX, curY, Math.Min(oW + 2, Math.Max(20, x + maxWidth - curX)), 18), UiTheme.Ink3, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    }
                    curX += oW + 2;

                    TextRenderer.DrawText(g, "→", UiTheme.SmallBoldFont, new Rectangle(curX, curY, 16, 18), UiTheme.Ink2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    curX += 16;

                    var nW = MeasurePillWidth(newText, UiTheme.MicroBoldFont);
                    if (curX + nW > x + maxWidth)
                    {
                        curX = x;
                        curY += 22;
                        nW = Math.Min(nW, maxWidth);
                    }

                    UiTheme.DrawPill(g, new Rectangle(curX, curY, nW, 18), newText, UiTheme.BrandDark, UiTheme.BrandSoft, UiTheme.MicroBoldFont);
                    return curY == y ? 20 : 42;
                }

                var stepText = BuildDisplayHeadlineText(node);
                var hasBurstToggle = node.BurstChildren.Count > 0;
                var toggleText = hasBurstToggle
                    ? Loc.Get(_expandedBurstIds.Contains(ev.ActivityId) ? "Activity.TimelineHide" : "Activity.TimelineExpand")
                    : string.Empty;
                var toggleW = hasBurstToggle ? MeasurePillWidth(toggleText, UiTheme.MicroBoldFont) : 0;
                var textW = Math.Max(48, hasBurstToggle ? maxWidth - toggleW - 6 : maxWidth);
                var measured = TextRenderer.MeasureText(
                    stepText,
                    UiTheme.SmallBoldFont,
                    new Size(textW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                var drawH = Math.Max(18, measured.Height);
                TextRenderer.DrawText(
                    g,
                    stepText,
                    UiTheme.SmallBoldFont,
                    new Rectangle(x, y, textW, drawH),
                    UiTheme.Ink,
                    TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);

                if (hasBurstToggle)
                {
                    var chipX = Math.Min(x + Math.Min(measured.Width + 6, textW + 4), x + maxWidth - toggleW);
                    var toggleRect = new Rectangle(chipX, y + 1, toggleW, 17);
                    DrawToggleChip(g, toggleRect, toggleText);
                    _actionHits.Add(new ActionHit { Bounds = toggleRect, AnchorId = ev.ActivityId, IsSetupToggle = false });
                }

                return drawH;
            }

            private static void DrawToggleChip(Graphics g, Rectangle rect, string text)
            {
                using (var path = UiTheme.CreateRoundedRectangle(rect, rect.Height / 2))
                using (var bg = new SolidBrush(UiTheme.Surface))
                using (var pen = new Pen(UiTheme.LineStrong) { DashStyle = DashStyle.Dash })
                {
                    g.FillPath(bg, path);
                    g.DrawPath(pen, path);
                }

                TextRenderer.DrawText(
                    g,
                    text,
                    UiTheme.MicroBoldFont,
                    rect,
                    UiTheme.BrandDark,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            private sealed class TextRunToken
            {
                public string Text { get; set; }
                public bool IsMention { get; set; }
            }

            private IList<TextRunToken> TokenizeMentions(string text)
            {
                var tokens = new List<TextRunToken>();
                if (string.IsNullOrEmpty(text))
                {
                    return tokens;
                }

                var pos = 0;
                while (pos < text.Length)
                {
                    if (text[pos] == '@')
                    {
                        var mentionLen = MatchMemberMentionLength(text, pos);
                        if (mentionLen <= 1)
                        {
                            var end = pos + 1;
                            while (end < text.Length && !char.IsWhiteSpace(text[end]))
                            {
                                end++;
                            }
                            mentionLen = end - pos;
                        }

                        if (mentionLen > 1)
                        {
                            tokens.Add(new TextRunToken { Text = text.Substring(pos, mentionLen), IsMention = true });
                            pos += mentionLen;
                            continue;
                        }
                    }

                    // Consume whitespace or next word
                    if (char.IsWhiteSpace(text[pos]))
                    {
                        var end = pos + 1;
                        while (end < text.Length && char.IsWhiteSpace(text[end]))
                        {
                            end++;
                        }
                        tokens.Add(new TextRunToken { Text = text.Substring(pos, end - pos), IsMention = false });
                        pos = end;
                    }
                    else
                    {
                        var end = pos + 1;
                        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '@')
                        {
                            end++;
                        }
                        tokens.Add(new TextRunToken { Text = text.Substring(pos, end - pos), IsMention = false });
                        pos = end;
                    }
                }

                return tokens;
            }

            private int MatchMemberMentionLength(string text, int atIndex)
            {
                var afterAt = text.Substring(atIndex + 1);
                var best = 0;
                if (_members != null)
                {
                    for (var i = 0; i < _members.Count; i++)
                    {
                        var name = _members[i]?.DisplayName;
                        if (string.IsNullOrWhiteSpace(name) || name.Length <= best)
                        {
                            continue;
                        }

                        if (afterAt.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                        {
                            var afterLen = name.Length;
                            if (afterLen == afterAt.Length || char.IsWhiteSpace(afterAt[afterLen]) || afterAt[afterLen] == ',' || afterAt[afterLen] == ')')
                            {
                                best = 1 + afterLen;
                            }
                        }
                    }
                }

                return best;
            }

            private static int LayoutWrappedTokens(Graphics g, IList<TextRunToken> tokens, int startX, int startY, int maxWidth, bool paint)
            {
                if (tokens == null || tokens.Count == 0)
                {
                    return 18;
                }

                const int lineH = 20;
                var curX = startX;
                var curY = startY;
                for (var i = 0; i < tokens.Count; i++)
                {
                    var tok = tokens[i];
                    var raw = tok.Text;
                    if (curX == startX && string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    var font = tok.IsMention ? UiTheme.SmallBoldFont : UiTheme.SmallBoldFont;
                    var measuredW = TextRenderer.MeasureText(raw, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                    var tokenW = tok.IsMention ? measuredW + 8 : measuredW;

                    if (curX > startX && curX + tokenW > startX + maxWidth)
                    {
                        curX = startX;
                        curY += lineH;
                        if (string.IsNullOrWhiteSpace(raw))
                        {
                            continue;
                        }
                    }

                    if (paint && g != null)
                    {
                        if (tok.IsMention)
                        {
                            var pillRect = new Rectangle(curX, curY + 1, Math.Min(tokenW, maxWidth), 17);
                            using (var p = UiTheme.CreateRoundedRectangle(pillRect, 3))
                            using (var bg = new SolidBrush(UiTheme.BrandSoft))
                            {
                                g.FillPath(bg, p);
                            }
                            TextRenderer.DrawText(g, raw, font, pillRect, UiTheme.BrandDark, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                        }
                        else
                        {
                            var drawW = Math.Min(tokenW + 2, startX + maxWidth - curX);
                            TextRenderer.DrawText(g, raw, font, new Rectangle(curX, curY, Math.Max(4, drawW), lineH), UiTheme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                        }
                    }

                    curX += tokenW;
                }

                return (curY - startY) + lineH;
            }

            private static int MeasurePillWidth(string text, Font font)
            {
                var w = TextRenderer.MeasureText(text ?? string.Empty, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                return Math.Max(26, w + 12);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                var hit = FindHit(e.Location);
                Cursor = hit != null ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                var hit = FindHit(e.Location);
                if (hit == null)
                {
                    return;
                }

                var set = hit.IsSetupToggle ? _expandedSetupIds : _expandedBurstIds;
                if (!set.Add(hit.AnchorId))
                {
                    set.Remove(hit.AnchorId);
                }

                RebuildGroups();
                TimelineHeightChanged?.Invoke(this, EventArgs.Empty);
                Invalidate();
            }

            private ActionHit FindHit(Point pt)
            {
                for (var i = 0; i < _actionHits.Count; i++)
                {
                    if (_actionHits[i].Bounds.Contains(pt))
                    {
                        return _actionHits[i];
                    }
                }
                return null;
            }
        }
    }
}
