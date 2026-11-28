using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ActivityNotificationPopoverControl : UserControl
    {
        private enum PopoverTabMode
        {
            All = 0,
            Unread = 1,
            Mentions = 2
        }

        private sealed class PopoverCard
        {
            public Guid IssueId { get; set; }
            public TeamActivityItem Primary { get; set; }
            public bool HasUnread { get; set; }
            public bool HasMentionToSelf { get; set; }
            public TeamActivityItem LatestMentionEvent { get; set; }
        }

        private sealed class PopoverRow
        {
            public bool IsSection { get; set; }
            public string SectionTitle { get; set; }
            public bool ShowSeeAll { get; set; }
            public PopoverCard Card { get; set; }
        }

        private const int PopoverWidth = 428;
        private const int PopoverHeight = 472;
        private const int MaxDisplayCards = 30;
        private const int SectionRowHeight = 28;
        private const int CardRowHeight = 62;

        private readonly BufferedGraphicsContext _itemBuffer = new BufferedGraphicsContext();
        private readonly List<PopoverCard> _allCards = new List<PopoverCard>();
        private readonly List<PopoverRow> _rows = new List<PopoverRow>();
        private readonly Font _menuButtonFont = new Font("Segoe UI", 12F, FontStyle.Bold);
        private readonly Font _markReadFont = new Font("Segoe UI", 11F, FontStyle.Bold);
        private IList<TeamActivityItem> _recentActivities = Array.Empty<TeamActivityItem>();

        private Dictionary<Guid, Issue> _issuesById = new Dictionary<Guid, Issue>();
        private IList<TeamMemberEntry> _teamMembers = Array.Empty<TeamMemberEntry>();
        private ActivityReadStateStore _readStore;
        private IList<string> _selfTokens = Array.Empty<string>();
        private PopoverTabMode _tabMode = PopoverTabMode.All;

        private int _hoverIndex = -1;
        private bool _hoverOnDetailsPill;
        private bool _hoverOnSeeAll;

        private Panel _bodySurface;
        private Panel _headerPanel;
        private Label _titleLabel;
        private Button _moreDotsButton;
        private Panel _tabsPanel;
        private Button _allTabButton;
        private Button _unreadTabButton;
        private Button _mentionsTabButton;
        private Button _quickMarkAllButton;
        private Panel _feedHostPanel;
        private ListBox _feedListBox;
        private Label _emptyLabel;
        private Panel _footerPanel;
        private Button _footerOpenCenterButton;

        private Panel _moreMenuPanel;
        private Button _menuMarkAllButton;
        private Button _menuOpenCenterButton;

        public event Action<Guid> JumpToIssueRequested;
        public event Action<Guid?> OpenCenterRequested;
        public event Action ReadStateChanged;

        internal int VisibleCardCount => _rows.Count(r => !r.IsSection);
        internal int UnreadCardCount => _allCards.Count(c => c.HasUnread);
        internal int MentionCardCount => _allCards.Count(c => c.HasMentionToSelf);
        internal bool IsUnreadTabActive => _tabMode == PopoverTabMode.Unread;
        internal bool IsMentionsTabActive => _tabMode == PopoverTabMode.Mentions;

        public ActivityNotificationPopoverControl()
        {
            Size = new Size(PopoverWidth, PopoverHeight);
            MinimumSize = new Size(340, 320);
            Padding = new Padding(1);
            BackColor = UiTheme.LineStrong;
            Font = UiTheme.BodyFont;

            BuildLayout();
            ApplyLocalization();
        }

        public void Bind(
            IList<TeamActivityItem> activities,
            IList<Issue> allIssues,
            ActivityReadStateStore readStore,
            IEnumerable<string> selfTokens,
            string teamSyncFolder = null)
        {
            _readStore = readStore;
            _recentActivities = (activities ?? Array.Empty<TeamActivityItem>()).Where(a => a != null).ToList();
            _selfTokens = (selfTokens ?? Array.Empty<string>())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            _teamMembers = TeamDirectoryService.Load(teamSyncFolder).Members ?? new List<TeamMemberEntry>();
            _issuesById = (allIssues ?? Array.Empty<Issue>())
                .Where(i => i != null && i.Id != Guid.Empty)
                .GroupBy(i => i.Id)
                .ToDictionary(g => g.Key, g => g.First());

            _allCards.Clear();
            var grouped = _recentActivities
                .Where(a => a != null && a.IssueId != Guid.Empty)
                .OrderByDescending(a => a.OccurredAtUtc)
                .ThenBy(a => (int)a.Kind)
                .GroupBy(a => a.IssueId);

            foreach (var group in grouped)
            {
                var events = group.ToList();
                if (events.Count == 0)
                {
                    continue;
                }

                var createdEvent = events.FirstOrDefault(e => e.Kind == TeamActivityKind.Created);
                var primary = events.FirstOrDefault(e => !e.IsCreationSetupNoise(createdEvent)) ?? events[0];
                var hasUnread = _readStore != null && events.Any(e => _readStore.IsUnread(e, _selfTokens));
                var latestMention = events.FirstOrDefault(e =>
                    e.Kind == TeamActivityKind.CommentAdded
                    && MentionParser.IsUserMentioned(e.CommentBody, _selfTokens, _teamMembers));

                _allCards.Add(new PopoverCard
                {
                    IssueId = group.Key,
                    Primary = primary,
                    HasUnread = hasUnread,
                    HasMentionToSelf = latestMention != null,
                    LatestMentionEvent = latestMention
                });
            }

            _allCards.Sort((a, b) =>
            {
                var cmp = b.Primary.OccurredAtUtc.CompareTo(a.Primary.OccurredAtUtc);
                if (cmp != 0) return cmp;
                cmp = ((int)a.Primary.Kind).CompareTo((int)b.Primary.Kind);
                if (cmp != 0) return cmp;
                return b.Primary.IssueNumber.CompareTo(a.Primary.IssueNumber);
            });

            HideMoreMenu();
            ApplyLocalization();
            RebuildRows();
        }

        public void ApplyLocalization()
        {
            _titleLabel.Text = Loc.Get("Activity.PopoverTitle");
            _allTabButton.Text = Loc.Get("Activity.PopoverTabAll");
            _unreadTabButton.Text = Loc.Format("Activity.PopoverTabUnreadCount", UnreadCardCount);
            if (_mentionsTabButton != null)
            {
                _mentionsTabButton.Text = MentionCardCount > 0
                    ? Loc.Format("Mention.PopoverTabCount", MentionCardCount)
                    : Loc.Get("Mention.PopoverTab");
            }
            _quickMarkAllButton.Text = Loc.Get("Activity.PopoverMarkAllShort");
            _footerOpenCenterButton.Text = Loc.Get("Activity.PopoverOpenCenter");
            _menuMarkAllButton.Text = "✓  " + Loc.Get("Activity.MarkAllRead");
            _menuOpenCenterButton.Text = "↗  " + Loc.Get("Activity.PopoverMenuOpenCenter");
            UpdateTabVisualStates();
            UpdateEmptyStateText();
            _feedListBox.Invalidate();
        }

        internal void SimulateSelectTab(bool unreadOnly)
        {
            SelectTab(unreadOnly ? PopoverTabMode.Unread : PopoverTabMode.All);
        }

        internal void SimulateSelectMentionsTab()
        {
            SelectTab(PopoverTabMode.Mentions);
        }

        internal bool SimulateClickCard(int cardOrdinal, bool clickDetailsPill)
        {
            var currentOrdinal = 0;
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (row.IsSection || row.Card == null)
                {
                    continue;
                }

                if (currentOrdinal == cardOrdinal)
                {
                    ActivateCardRow(row.Card, clickDetailsPill);
                    return true;
                }

                currentOrdinal++;
            }

            return false;
        }

        internal void SimulateMarkAllRead()
        {
            MarkAllRead();
        }

        internal void SimulateClickFooterOpenCenter()
        {
            HideMoreMenu();
            OpenCenterRequested?.Invoke(null);
        }

        private void BuildLayout()
        {
            _bodySurface = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface
            };
            Controls.Add(_bodySurface);

            // Bottom Footer
            _footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(10, 7, 10, 7)
            };
            _footerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, _footerPanel.ClientSize.Width, 0);
                }
            };

            _footerOpenCenterButton = new Button
            {
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.SmallBoldFont,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                UseMnemonic = false
            };
            _footerOpenCenterButton.FlatAppearance.BorderSize = 1;
            _footerOpenCenterButton.FlatAppearance.BorderColor = UiTheme.LineStrong;
            _footerOpenCenterButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _footerOpenCenterButton.Click += (s, e) =>
            {
                HideMoreMenu();
                OpenCenterRequested?.Invoke(null);
            };
            _footerPanel.Controls.Add(_footerOpenCenterButton);

            // Feed Area
            _feedHostPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(0, 4, 0, 4)
            };

            _feedListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                DrawMode = DrawMode.OwnerDrawVariable,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                BackColor = UiTheme.Surface,
                SelectionMode = SelectionMode.One
            };
            _feedListBox.MeasureItem += FeedListBox_MeasureItem;
            _feedListBox.DrawItem += FeedListBox_DrawItem;
            _feedListBox.MouseMove += FeedListBox_MouseMove;
            _feedListBox.MouseLeave += (s, e) => ClearHover();
            _feedListBox.MouseClick += FeedListBox_MouseClick;

            _emptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink3,
                BackColor = UiTheme.Surface,
                Visible = false,
                UseMnemonic = false
            };

            _feedHostPanel.Controls.Add(_feedListBox);
            _feedHostPanel.Controls.Add(_emptyLabel);

            // Tabs + Mark all read row
            _tabsPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 38,
                BackColor = UiTheme.Surface,
                Padding = new Padding(12, 4, 12, 6)
            };
            _tabsPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _tabsPanel.ClientSize);

            var tabFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                WrapContents = false,
                BackColor = UiTheme.Surface,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _allTabButton = new Button { UseMnemonic = false };
            _allTabButton.Click += (s, e) => SelectTab(PopoverTabMode.All);

            _unreadTabButton = new Button { UseMnemonic = false };
            _unreadTabButton.Click += (s, e) => SelectTab(PopoverTabMode.Unread);

            _mentionsTabButton = new Button { UseMnemonic = false };
            _mentionsTabButton.Click += (s, e) => SelectTab(PopoverTabMode.Mentions);

            tabFlow.Controls.Add(_allTabButton);
            tabFlow.Controls.Add(_unreadTabButton);
            tabFlow.Controls.Add(_mentionsTabButton);

            _quickMarkAllButton = new Button
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Brand,
                Font = UiTheme.SmallBoldFont,
                Cursor = Cursors.Hand,
                Padding = new Padding(6, 0, 6, 0),
                UseVisualStyleBackColor = false,
                UseMnemonic = false
            };
            _quickMarkAllButton.FlatAppearance.BorderSize = 0;
            _quickMarkAllButton.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            _quickMarkAllButton.Click += (s, e) => MarkAllRead();

            _tabsPanel.Controls.Add(tabFlow);
            _tabsPanel.Controls.Add(_quickMarkAllButton);

            // Header
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 40,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 6, 10, 4)
            };

            _titleLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = _menuButtonFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            _moreDotsButton = new Button
            {
                Dock = DockStyle.Right,
                Width = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink2,
                Font = _markReadFont,
                Text = "⋯",
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                UseMnemonic = false
            };
            _moreDotsButton.FlatAppearance.BorderSize = 0;
            _moreDotsButton.FlatAppearance.MouseOverBackColor = UiTheme.NeutralSoft;
            _moreDotsButton.Click += (s, e) => ToggleMoreMenu();

            _headerPanel.Controls.Add(_titleLabel);
            _headerPanel.Controls.Add(_moreDotsButton);

            // Dock order inside _bodySurface
            _bodySurface.Controls.Add(_feedHostPanel);
            _bodySurface.Controls.Add(_tabsPanel);
            _bodySurface.Controls.Add(_headerPanel);
            _bodySurface.Controls.Add(_footerPanel);

            // Overlay overflow menu for ⋯ button
            _moreMenuPanel = new Panel
            {
                Size = new Size(228, 72),
                BackColor = UiTheme.Surface,
                Visible = false,
                Padding = new Padding(5)
            };
            _moreMenuPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.LineStrong))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _moreMenuPanel.Width - 1, _moreMenuPanel.Height - 1);
                }
            };

            _menuMarkAllButton = CreateMenuItemButton();
            _menuMarkAllButton.Click += (s, e) =>
            {
                HideMoreMenu();
                MarkAllRead();
            };

            _menuOpenCenterButton = CreateMenuItemButton();
            _menuOpenCenterButton.Click += (s, e) =>
            {
                HideMoreMenu();
                OpenCenterRequested?.Invoke(null);
            };

            _moreMenuPanel.Controls.Add(_menuOpenCenterButton);
            _moreMenuPanel.Controls.Add(_menuMarkAllButton);
            _bodySurface.Controls.Add(_moreMenuPanel);
            _moreMenuPanel.BringToFront();

            _headerPanel.Click += (s, e) => HideMoreMenu();
            _tabsPanel.Click += (s, e) => HideMoreMenu();
        }

        private static Button CreateMenuItemButton()
        {
            var btn = new Button
            {
                Dock = DockStyle.Top,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                Font = UiTheme.BodyFont,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 6, 0),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                UseMnemonic = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            return btn;
        }

        private void ToggleMoreMenu()
        {
            if (_moreMenuPanel.Visible)
            {
                HideMoreMenu();
                return;
            }

            _moreMenuPanel.Location = new Point(
                Math.Max(8, _bodySurface.ClientSize.Width - _moreMenuPanel.Width - 10),
                _headerPanel.Bottom - 2);
            _moreMenuPanel.Visible = true;
            _moreMenuPanel.BringToFront();
        }

        private void HideMoreMenu()
        {
            if (_moreMenuPanel != null && _moreMenuPanel.Visible)
            {
                _moreMenuPanel.Visible = false;
            }
        }

        private void SelectTab(PopoverTabMode mode)
        {
            HideMoreMenu();
            if (_tabMode == mode)
            {
                return;
            }

            _tabMode = mode;
            UpdateTabVisualStates();
            RebuildRows();
        }

        private void UpdateTabVisualStates()
        {
            UiTheme.StyleFilterButton(_allTabButton, _tabMode == PopoverTabMode.All);
            UiTheme.StyleFilterButton(_unreadTabButton, _tabMode == PopoverTabMode.Unread);
            if (_mentionsTabButton != null)
            {
                UiTheme.StyleFilterButton(_mentionsTabButton, _tabMode == PopoverTabMode.Mentions);
                _mentionsTabButton.MinimumSize = new Size(76, 26);
            }
            _allTabButton.MinimumSize = new Size(44, 26);
            _unreadTabButton.MinimumSize = new Size(64, 26);
            _quickMarkAllButton.Enabled = UnreadCardCount > 0;
            _quickMarkAllButton.ForeColor = UnreadCardCount > 0 ? UiTheme.Brand : UiTheme.Ink3;
            _menuMarkAllButton.Enabled = UnreadCardCount > 0;
        }

        private void UpdateEmptyStateText()
        {
            if (_tabMode == PopoverTabMode.Mentions)
            {
                _emptyLabel.Text = Loc.Get("Mention.PopoverEmpty");
            }
            else if (_tabMode == PopoverTabMode.Unread)
            {
                _emptyLabel.Text = Loc.Get("Activity.PopoverEmptyUnread");
            }
            else
            {
                _emptyLabel.Text = Loc.Get("Activity.PopoverEmptyAll");
            }
        }

        private void RebuildRows()
        {
            _rows.Clear();
            ClearHover(invalidate: false);

            IEnumerable<PopoverCard> filtered;
            if (_tabMode == PopoverTabMode.Unread)
            {
                filtered = _allCards.Where(c => c.HasUnread);
            }
            else if (_tabMode == PopoverTabMode.Mentions)
            {
                filtered = _allCards.Where(c => c.HasMentionToSelf);
            }
            else
            {
                filtered = _allCards;
            }

            var visibleCards = filtered.Take(MaxDisplayCards).ToList();

            var newCards = visibleCards.Where(c => c.HasUnread).ToList();
            var earlierCards = visibleCards.Where(c => !c.HasUnread).ToList();

            var showSeeAllOnFirstSection = true;
            if (newCards.Count > 0)
            {
                _rows.Add(new PopoverRow
                {
                    IsSection = true,
                    SectionTitle = Loc.Get("Activity.PopoverSectionNew"),
                    ShowSeeAll = showSeeAllOnFirstSection
                });
                showSeeAllOnFirstSection = false;
                foreach (var card in newCards)
                {
                    _rows.Add(new PopoverRow { IsSection = false, Card = card });
                }
            }

            if (earlierCards.Count > 0)
            {
                _rows.Add(new PopoverRow
                {
                    IsSection = true,
                    SectionTitle = Loc.Get("Activity.PopoverSectionEarlier"),
                    ShowSeeAll = showSeeAllOnFirstSection
                });
                foreach (var card in earlierCards)
                {
                    _rows.Add(new PopoverRow { IsSection = false, Card = card });
                }
            }

            _feedListBox.BeginUpdate();
            _feedListBox.Items.Clear();
            foreach (var row in _rows)
            {
                _feedListBox.Items.Add(row);
            }
            _feedListBox.EndUpdate();

            var hasRows = _rows.Count > 0;
            _feedListBox.Visible = hasRows;
            _emptyLabel.Visible = !hasRows;
            UpdateEmptyStateText();
            UpdateTabVisualStates();
        }

        private void MarkAllRead()
        {
            HideMoreMenu();
            if (_readStore == null || UnreadCardCount == 0)
            {
                return;
            }

            _readStore.MarkAllRead(_recentActivities, _issuesById.Values);
            foreach (var card in _allCards)
            {
                card.HasUnread = false;
            }

            ApplyLocalization();
            RebuildRows();
            ReadStateChanged?.Invoke();
        }

        private void ActivateCardRow(PopoverCard card, bool openDetailsModal)
        {
            HideMoreMenu();
            if (card == null || card.IssueId == Guid.Empty)
            {
                return;
            }

            if (openDetailsModal)
            {
                OpenCenterRequested?.Invoke(card.IssueId);
                return;
            }

            if (card.HasUnread && _readStore != null && _readStore.MarkIssueRead(card.IssueId))
            {
                card.HasUnread = false;
                ApplyLocalization();
                RebuildRows();
                ReadStateChanged?.Invoke();
            }

            JumpToIssueRequested?.Invoke(card.IssueId);
        }

        private void FeedListBox_MeasureItem(object sender, MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _rows.Count)
            {
                e.ItemHeight = CardRowHeight;
                return;
            }

            e.ItemHeight = _rows[e.Index].IsSection ? SectionRowHeight : CardRowHeight;
        }

        private void FeedListBox_MouseMove(object sender, MouseEventArgs e)
        {
            HideMoreMenuIfOutside(e.Location);
            var index = _feedListBox.IndexFromPoint(e.Location);
            var nextDetailsHover = false;
            var nextSeeAllHover = false;

            if (index >= 0 && index < _rows.Count)
            {
                var itemRect = _feedListBox.GetItemRectangle(index);
                var row = _rows[index];
                if (row.IsSection)
                {
                    if (row.ShowSeeAll)
                    {
                        nextSeeAllHover = GetSectionSeeAllRect(itemRect).Contains(e.Location);
                    }
                }
                else if (row.Card != null)
                {
                    nextDetailsHover = GetCardDetailsPillRect(itemRect, row.Card.HasUnread).Contains(e.Location);
                }
            }

            if (index != _hoverIndex
                || nextDetailsHover != _hoverOnDetailsPill
                || nextSeeAllHover != _hoverOnSeeAll)
            {
                var prevIndex = _hoverIndex;
                _hoverIndex = index;
                _hoverOnDetailsPill = nextDetailsHover;
                _hoverOnSeeAll = nextSeeAllHover;

                var isHand = index >= 0
                    && index < _rows.Count
                    && (!_rows[index].IsSection || nextSeeAllHover);
                _feedListBox.Cursor = isHand ? Cursors.Hand : Cursors.Default;

                if (prevIndex >= 0 && prevIndex < _rows.Count)
                {
                    _feedListBox.Invalidate(_feedListBox.GetItemRectangle(prevIndex));
                }
                if (_hoverIndex >= 0 && _hoverIndex < _rows.Count)
                {
                    _feedListBox.Invalidate(_feedListBox.GetItemRectangle(_hoverIndex));
                }
            }
        }

        private void HideMoreMenuIfOutside(Point feedPoint)
        {
            // Keep open while interacting inside menu; close only on clicks or explicit actions.
        }

        private void ClearHover(bool invalidate = true)
        {
            if (_hoverIndex == -1 && !_hoverOnDetailsPill && !_hoverOnSeeAll)
            {
                return;
            }

            var prevIndex = _hoverIndex;
            _hoverIndex = -1;
            _hoverOnDetailsPill = false;
            _hoverOnSeeAll = false;
            if (_feedListBox != null)
            {
                _feedListBox.Cursor = Cursors.Default;
                if (invalidate && prevIndex >= 0 && prevIndex < _rows.Count)
                {
                    _feedListBox.Invalidate(_feedListBox.GetItemRectangle(prevIndex));
                }
            }
        }

        private void FeedListBox_MouseClick(object sender, MouseEventArgs e)
        {
            HideMoreMenu();
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            var index = _feedListBox.IndexFromPoint(e.Location);
            if (index < 0 || index >= _rows.Count)
            {
                return;
            }

            var row = _rows[index];
            var itemRect = _feedListBox.GetItemRectangle(index);
            if (row.IsSection)
            {
                if (row.ShowSeeAll && GetSectionSeeAllRect(itemRect).Contains(e.Location))
                {
                    OpenCenterRequested?.Invoke(null);
                }

                return;
            }

            if (row.Card == null)
            {
                return;
            }

            var clickedDetails = GetCardDetailsPillRect(itemRect, row.Card.HasUnread).Contains(e.Location);
            ActivateCardRow(row.Card, clickedDetails);
        }

        private static Rectangle GetSectionSeeAllRect(Rectangle itemBounds)
        {
            var text = Loc.Get("Activity.PopoverSeeAll");
            var w = Math.Max(46, TextRenderer.MeasureText(text, UiTheme.SmallBoldFont).Width + 14);
            return new Rectangle(Math.Max(itemBounds.X, itemBounds.Right - w - 10), itemBounds.Y + 3, w, 22);
        }

        private static Rectangle GetCardDetailsPillRect(Rectangle itemBounds, bool hasUnread)
        {
            var card = GetCardRect(itemBounds);
            var rightPadding = hasUnread ? 20 : 10;
            var label = Loc.Get("Activity.PopoverDetailsPill");
            var pillWidth = Math.Max(68, TextRenderer.MeasureText(label, UiTheme.MicroBoldFont, new Size(int.MaxValue, 20), TextFormatFlags.NoPrefix).Width + 16);
            var contentRight = card.Right - rightPadding;
            return new Rectangle(Math.Max(card.X + 54, contentRight - pillWidth), card.Y + 6, pillWidth, 20);
        }

        private static Rectangle GetCardRect(Rectangle itemBounds)
        {
            return new Rectangle(
                itemBounds.X + 6,
                itemBounds.Y + 2,
                Math.Max(1, itemBounds.Width - 12),
                Math.Max(1, itemBounds.Height - 4));
        }

        private void FeedListBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _rows.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0)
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
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var localBounds = new Rectangle(0, 0, e.Bounds.Width, e.Bounds.Height);
                using (var bg = new SolidBrush(UiTheme.Surface))
                {
                    g.FillRectangle(bg, localBounds);
                }

                var row = _rows[e.Index];
                if (row.IsSection)
                {
                    DrawSectionRow(g, localBounds, row, e.Index == _hoverIndex && _hoverOnSeeAll);
                }
                else if (row.Card != null)
                {
                    DrawCardRow(
                        g,
                        localBounds,
                        row.Card,
                        isRowHovered: e.Index == _hoverIndex,
                        isDetailsHovered: e.Index == _hoverIndex && _hoverOnDetailsPill);
                }

                buffered.Render(e.Graphics);
            }
        }

        private static void DrawSectionRow(Graphics g, Rectangle localBounds, PopoverRow row, bool isSeeAllHovered)
        {
            TextRenderer.DrawText(
                g,
                row.SectionTitle ?? string.Empty,
                UiTheme.EmphasizedFont,
                new Rectangle(14, 4, Math.Max(40, localBounds.Width - 96), localBounds.Height - 6),
                UiTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (!row.ShowSeeAll)
            {
                return;
            }

            var seeAllRect = GetSectionSeeAllRect(localBounds);
            if (isSeeAllHovered)
            {
                using (var pillPath = UiTheme.CreateRoundedRectangle(seeAllRect, 5))
                using (var hoverBrush = new SolidBrush(UiTheme.BrandSoft))
                {
                    g.FillPath(hoverBrush, pillPath);
                }
            }

            TextRenderer.DrawText(
                g,
                Loc.Get("Activity.PopoverSeeAll"),
                UiTheme.SmallBoldFont,
                seeAllRect,
                UiTheme.Brand,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private void DrawCardRow(
            Graphics g,
            Rectangle localBounds,
            PopoverCard card,
            bool isRowHovered,
            bool isDetailsHovered)
        {
            var item = (_tabMode == PopoverTabMode.Mentions && card.LatestMentionEvent != null)
                ? card.LatestMentionEvent
                : card.Primary;
            if (item == null)
            {
                return;
            }

            var cardRect = GetCardRect(localBounds);
            var cardBack = card.HasUnread
                ? (isRowHovered ? UiTheme.BrandSoft : Color.FromArgb(0xF4, 0xF9, 0xFF))
                : (isRowHovered ? UiTheme.SurfaceAlt : UiTheme.Surface);

            using (var path = UiTheme.CreateRoundedRectangle(cardRect, 7))
            {
                using (var fill = new SolidBrush(cardBack))
                {
                    g.FillPath(fill, path);
                }

                if (isRowHovered)
                {
                    using (var border = new Pen(UiTheme.Line))
                    {
                        g.DrawPath(border, path);
                    }
                }
            }

            // 36x36 actor avatar + 16x16 activity icon badge at bottom-right
            var resolvedActor = ResolveActorDisplay(item.Actor);
            var avatarRect = new Rectangle(cardRect.X + 8, cardRect.Y + 11, 36, 36);
            UiTheme.DrawActorAvatar(
                g,
                avatarRect,
                string.IsNullOrWhiteSpace(resolvedActor) ? item.Actor : resolvedActor,
                UiTheme.SmallBoldFont);

            DrawActivityTypeBadge(g, avatarRect, item.Kind);

            if (card.HasUnread)
            {
                using (var dotBrush = new SolidBrush(UiTheme.Brand))
                {
                    g.FillEllipse(dotBrush, cardRect.Right - 14, cardRect.Y + 12, 8, 8);
                }
            }

            var contentLeft = avatarRect.Right + 10;
            var contentRight = cardRect.Right - (card.HasUnread ? 20 : 10);

            // Top-Right: Details › pill
            var detailsRect = GetCardDetailsPillRect(localBounds, card.HasUnread);
            DrawDetailsPill(g, detailsRect, isDetailsHovered);

            // Row 1: Issue ID pill + actor (bounded left of top-right Details › pill)
            var row1Right = Math.Max(contentLeft + 24, detailsRect.Left - 8);
            _issuesById.TryGetValue(item.IssueId, out var issue);
            var displayId = !string.IsNullOrWhiteSpace(item.IssueDisplayId)
                ? item.IssueDisplayId
                : (issue?.DisplayId ?? "ISSUE");
            var maxIdWidth = Math.Max(24, row1Right - contentLeft);
            var idPillWidth = Math.Min(maxIdWidth, Math.Min(86, TextRenderer.MeasureText(g, displayId, UiTheme.MicroBoldFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 12));
            var idPillRect = new Rectangle(contentLeft, cardRect.Y + 7, idPillWidth, 18);
            UiTheme.DrawPill(g, idPillRect, displayId, UiTheme.BrandDark, UiTheme.BrandSoft, UiTheme.MicroBoldFont);

            var actorDisplay = FormatActorBadgeOrName(item.Actor);
            if (string.IsNullOrWhiteSpace(actorDisplay))
            {
                actorDisplay = "User";
            }

            var actorLeft = idPillRect.Right + 6;
            if (actorLeft + 12 < row1Right)
            {
                TextRenderer.DrawText(
                    g,
                    actorDisplay,
                    UiTheme.SmallBoldFont,
                    new Rectangle(actorLeft, cardRect.Y + 7, row1Right - actorLeft, 18),
                    UiTheme.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // Row 2 Right: Go to Issue ↗ link aligned bottom-right under Details ›
            var goToText = Loc.Get("Activity.PopoverGoToIssueHint");
            var goToWidth = Math.Min(
                Math.Max(24, contentRight - contentLeft),
                TextRenderer.MeasureText(g, goToText, UiTheme.MicroBoldFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 2);
            var goToRect = new Rectangle(
                Math.Max(contentLeft, contentRight - goToWidth),
                cardRect.Y + 32,
                goToWidth,
                18);
            TextRenderer.DrawText(
                g,
                goToText,
                UiTheme.MicroBoldFont,
                goToRect,
                isRowHovered && !isDetailsHovered ? UiTheme.Brand : UiTheme.Ink3,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Row 2 Left: @Mention badge (optional) + Status Pill or summary + · Relative time
            var row2Right = Math.Max(contentLeft, goToRect.Left - 8);
            var cursorX = contentLeft;

            if (card.HasMentionToSelf && cursorX + 24 < row2Right)
            {
                var badgeText = Loc.Get("Mention.Badge");
                var badgeW = Math.Min(
                    Math.Max(24, row2Right - cursorX),
                    TextRenderer.MeasureText(g, badgeText, UiTheme.MicroBoldFont, new Size(int.MaxValue, 16), TextFormatFlags.NoPrefix).Width + 10);
                var badgeRect = new Rectangle(cursorX, cardRect.Y + 33, badgeW, 16);
                UiTheme.DrawPill(g, badgeRect, badgeText, UiTheme.BrandDark, UiTheme.BrandSoft, UiTheme.MicroBoldFont);
                cursorX = badgeRect.Right + 5;
            }

            var relFont = card.HasUnread ? UiTheme.MicroBoldFont : UiTheme.SmallFont;
            var relBase = Loc.FormatRelativeTime(item.OccurredAtUtc);
            var relWithDot = "· " + relBase;
            var relWithDotWidth = TextRenderer.MeasureText(g, relWithDot, relFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 2;

            var hasLeadingContent = false;
            if (item.Kind == TeamActivityKind.StatusChanged)
            {
                var statusText = FormatStatusTransition(item);
                if (!string.IsNullOrWhiteSpace(statusText) && cursorX + 24 < row2Right)
                {
                    var foreColor = UiTheme.BrandDark;
                    var backColor = UiTheme.BrandSoft;
                    if (IssueStatusDisplay.TryParseFlexible(item.NewStatus, out var nextStatus))
                    {
                        foreColor = UiTheme.GetStatusForeColor(nextStatus);
                        backColor = UiTheme.GetStatusBackColor(nextStatus);
                    }

                    var avail = row2Right - cursorX;
                    var reserve = avail > relWithDotWidth + 56 ? relWithDotWidth + 5 : 0;
                    var desiredWidth = TextRenderer.MeasureText(g, statusText, UiTheme.MicroBoldFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 22;
                    var pillWidth = Math.Min(Math.Max(24, avail - reserve), desiredWidth);
                    var pillRect = new Rectangle(cursorX, cardRect.Y + 32, pillWidth, 18);
                    DrawStatusTransitionPill(g, pillRect, statusText, foreColor, backColor);
                    cursorX = pillRect.Right + 5;
                    hasLeadingContent = true;
                }
            }
            else
            {
                var summaryText = FormatCompactSummary(item, issue);
                if (!string.IsNullOrWhiteSpace(summaryText))
                {
                    var maxSummaryWidth = row2Right - cursorX - relWithDotWidth - 5;
                    if (maxSummaryWidth >= 24)
                    {
                        var summaryWidth = TextRenderer.MeasureText(g, summaryText, UiTheme.SmallFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 2;
                        var drawnSummaryWidth = Math.Min(summaryWidth, maxSummaryWidth);
                        TextRenderer.DrawText(
                            g,
                            summaryText,
                            UiTheme.SmallFont,
                            new Rectangle(cursorX, cardRect.Y + 32, drawnSummaryWidth, 18),
                            UiTheme.Ink2,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        cursorX += drawnSummaryWidth + 5;
                        hasLeadingContent = true;
                    }
                }
            }

            if (cursorX + 14 < row2Right)
            {
                var relDisplay = hasLeadingContent ? relWithDot : relBase;
                var relAvail = row2Right - cursorX;
                var relWidth = Math.Min(
                    relAvail,
                    TextRenderer.MeasureText(g, relDisplay, relFont, new Size(int.MaxValue, 18), TextFormatFlags.NoPrefix).Width + 2);
                TextRenderer.DrawText(
                    g,
                    relDisplay,
                    relFont,
                    new Rectangle(cursorX, cardRect.Y + 32, relWidth, 18),
                    card.HasUnread ? UiTheme.Brand : UiTheme.Ink3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        private static void DrawActivityTypeBadge(Graphics g, Rectangle avatarRect, TeamActivityKind kind)
        {
            Color badgeColor;
            switch (kind)
            {
                case TeamActivityKind.Created:
                    badgeColor = UiTheme.Success;
                    break;
                case TeamActivityKind.StatusChanged:
                    badgeColor = UiTheme.Brand;
                    break;
                case TeamActivityKind.CommentAdded:
                    badgeColor = UiTheme.Info;
                    break;
                default:
                    badgeColor = UiTheme.Warn;
                    break;
            }

            var badgeRect = new Rectangle(avatarRect.Right - 13, avatarRect.Bottom - 13, 16, 16);
            var haloRect = new Rectangle(badgeRect.X - 2, badgeRect.Y - 2, badgeRect.Width + 4, badgeRect.Height + 4);
            using (var haloBrush = new SolidBrush(Color.White))
            {
                g.FillEllipse(haloBrush, haloRect);
            }

            using (var fillBrush = new SolidBrush(badgeColor))
            {
                g.FillEllipse(fillBrush, badgeRect);
            }

            var cx = badgeRect.X + (badgeRect.Width * 0.5f);
            var cy = badgeRect.Y + (badgeRect.Height * 0.5f);
            using (var pen = new Pen(Color.White, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case TeamActivityKind.Created:
                        g.DrawLine(pen, cx - 3.2f, cy, cx + 3.2f, cy);
                        g.DrawLine(pen, cx, cy - 3.2f, cx, cy + 3.2f);
                        break;
                    case TeamActivityKind.StatusChanged:
                        g.DrawArc(pen, cx - 3.4f, cy - 3.4f, 6.8f, 6.8f, 35f, 250f);
                        g.DrawLine(pen, cx + 2.1f, cy - 3.0f, cx + 3.8f, cy - 0.8f);
                        break;
                    case TeamActivityKind.CommentAdded:
                        using (var bubbleFill = new SolidBrush(Color.White))
                        {
                            g.FillEllipse(bubbleFill, cx - 3.3f, cy - 2.6f, 6.6f, 4.6f);
                        }
                        g.DrawLine(pen, cx - 1.5f, cy + 1.6f, cx - 2.6f, cy + 3.2f);
                        break;
                    default:
                        g.DrawLine(pen, cx, cy - 3.1f, cx, cy + 0.5f);
                        using (var dotFill = new SolidBrush(Color.White))
                        {
                            g.FillEllipse(dotFill, cx - 0.9f, cy + 2.0f, 1.8f, 1.8f);
                        }
                        break;
                }
            }
        }

        private static void DrawDetailsPill(Graphics g, Rectangle pillRect, bool isHovered)
        {
            var bg = isHovered ? UiTheme.BrandSoft : UiTheme.Surface;
            var borderColor = isHovered ? UiTheme.Brand : UiTheme.LineStrong;
            var fg = isHovered ? UiTheme.BrandDark : UiTheme.Ink2;

            using (var path = UiTheme.CreateRoundedRectangle(pillRect, pillRect.Height / 2))
            {
                using (var fill = new SolidBrush(bg))
                {
                    g.FillPath(fill, path);
                }

                using (var border = new Pen(borderColor, 1f))
                {
                    g.DrawPath(border, path);
                }
            }

            TextRenderer.DrawText(
                g,
                Loc.Get("Activity.PopoverDetailsPill"),
                UiTheme.MicroBoldFont,
                pillRect,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private static void DrawStatusTransitionPill(
            Graphics g,
            Rectangle pillRect,
            string text,
            Color foreColor,
            Color backColor)
        {
            if (pillRect.Width <= 0 || pillRect.Height <= 0)
            {
                return;
            }

            using (var path = UiTheme.CreateRoundedRectangle(pillRect, pillRect.Height / 2))
            {
                using (var fill = new SolidBrush(backColor))
                {
                    g.FillPath(fill, path);
                }

                using (var border = new Pen(Color.FromArgb(64, foreColor), 1f))
                {
                    g.DrawPath(border, path);
                }
            }

            var dotSize = 5;
            var dotRect = new Rectangle(
                pillRect.X + 7,
                pillRect.Y + ((pillRect.Height - dotSize) / 2),
                dotSize,
                dotSize);
            using (var dotBrush = new SolidBrush(foreColor))
            {
                g.FillEllipse(dotBrush, dotRect);
            }

            var textRect = new Rectangle(
                dotRect.Right + 4,
                pillRect.Y,
                Math.Max(8, pillRect.Right - (dotRect.Right + 4) - 6),
                pillRect.Height);
            TextRenderer.DrawText(
                g,
                text ?? string.Empty,
                UiTheme.MicroBoldFont,
                textRect,
                foreColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static string FormatStatusTransition(TeamActivityItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            var prev = FormatStatusName(item.PreviousStatus);
            var next = FormatStatusName(item.NewStatus);
            if (string.IsNullOrWhiteSpace(prev))
            {
                return next;
            }

            if (string.IsNullOrWhiteSpace(next))
            {
                return prev;
            }

            return $"{prev} → {next}";
        }

        private string FormatCompactSummary(TeamActivityItem item, Issue issue)
        {
            var title = !string.IsNullOrWhiteSpace(issue?.Title) ? issue.Title : (item.IssueTitle ?? string.Empty);
            switch (item.Kind)
            {
                case TeamActivityKind.Created:
                    return string.IsNullOrWhiteSpace(title)
                        ? Loc.Get("Activity.KindCreated")
                        : title;
                case TeamActivityKind.StatusChanged:
                    var prev = FormatStatusName(item.PreviousStatus);
                    var next = FormatStatusName(item.NewStatus);
                    return string.IsNullOrWhiteSpace(title) ? $"{prev} → {next}" : $"{prev} → {next} · {title}";
                case TeamActivityKind.CommentAdded:
                    var comment = (item.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                    return string.IsNullOrWhiteSpace(comment) ? Loc.Get("Activity.KindComment") : $"\"{comment}\"";
                default:
                    return string.IsNullOrWhiteSpace(title) ? Loc.Get("Activity.KindUpdated") : title;
            }
        }

        private static string FormatStatusName(string raw)
        {
            return IssueStatusDisplay.TryParseFlexible(raw, out var parsed)
                ? IssueStatusDisplay.GetDisplayName(parsed)
                : (raw ?? string.Empty);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _itemBuffer.Dispose();
                _menuButtonFont.Dispose();
                _markReadFont.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    internal sealed class ActivityNotificationPopoverHost : IDisposable
    {
        private ToolStripDropDown _dropDown;
        private ToolStripControlHost _controlHost;
        private ActivityNotificationPopoverControl _control;
        private ActivityBellButton _attachedBell;
        private DateTime _lastClosedByBellClickUtc = DateTime.MinValue;
        private bool _disposed;

        private Action _onReadStateChanged;
        private Action<Guid> _onJumpToIssue;
        private Action<Guid?> _onOpenCenter;
        private Control _ownerControl;

        public bool IsOpen => _dropDown != null && _dropDown.Visible;

        public bool ShouldSuppressReopenToggle(ActivityBellButton bellButton)
        {
            if (_disposed)
            {
                return true;
            }

            if (_dropDown != null && _dropDown.Visible)
            {
                _dropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
                return true;
            }

            if (bellButton != null
                && ReferenceEquals(bellButton, _attachedBell)
                && (DateTime.UtcNow - _lastClosedByBellClickUtc).TotalMilliseconds <= 300.0)
            {
                _lastClosedByBellClickUtc = DateTime.MinValue;
                return true;
            }

            return false;
        }

        public void Show(
            ActivityBellButton bellButton,
            Control ownerControl,
            IList<TeamActivityItem> activities,
            IList<Issue> allIssues,
            ActivityReadStateStore readStore,
            IEnumerable<string> selfTokens,
            Action onReadStateChanged,
            Action<Guid> onJumpToIssue,
            Action<Guid?> onOpenCenter,
            string teamSyncFolder = null)
        {
            if (_disposed || bellButton == null || bellButton.IsDisposed)
            {
                return;
            }

            EnsureDropDown();
            _attachedBell = bellButton;
            _ownerControl = ownerControl;
            _onReadStateChanged = onReadStateChanged;
            _onJumpToIssue = onJumpToIssue;
            _onOpenCenter = onOpenCenter;

            _control.Bind(activities, allIssues, readStore, selfTokens, teamSyncFolder);

            var bellScreenRect = bellButton.RectangleToScreen(bellButton.ClientRectangle);
            var workingArea = Screen.FromControl(bellButton).WorkingArea;
            var popSize = _control.Size;

            var x = bellScreenRect.Right - popSize.Width;
            var y = bellScreenRect.Bottom + 4;
            if (x < workingArea.Left + 6)
            {
                x = workingArea.Left + 6;
            }
            if (x + popSize.Width > workingArea.Right - 6)
            {
                x = Math.Max(workingArea.Left + 6, workingArea.Right - popSize.Width - 6);
            }
            if (y + popSize.Height > workingArea.Bottom - 6)
            {
                y = Math.Max(workingArea.Top + 6, bellScreenRect.Top - popSize.Height - 4);
            }

            bellButton.SetPopoverOpen(true);
            _dropDown.Show(new Point(x, y));
        }

        public void RefreshLanguageIfOpen()
        {
            if (!_disposed && _control != null && !_control.IsDisposed)
            {
                _control.ApplyLocalization();
            }
        }

        public void Close()
        {
            if (_dropDown != null && _dropDown.Visible)
            {
                _dropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
            }
        }

        private void EnsureDropDown()
        {
            if (_dropDown != null && !_dropDown.IsDisposed)
            {
                return;
            }

            _control = new ActivityNotificationPopoverControl();
            _control.ReadStateChanged += () => _onReadStateChanged?.Invoke();
            _control.JumpToIssueRequested += issueId =>
            {
                var callback = _onJumpToIssue;
                var owner = _ownerControl;
                CloseFromSelection();
                DispatchToOwner(owner, () => callback?.Invoke(issueId));
            };
            _control.OpenCenterRequested += initialIssueId =>
            {
                var callback = _onOpenCenter;
                var owner = _ownerControl;
                CloseFromSelection();
                DispatchToOwner(owner, () => callback?.Invoke(initialIssueId));
            };

            _controlHost = new ToolStripControlHost(_control)
            {
                AutoSize = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                Size = _control.Size
            };

            _dropDown = new ToolStripDropDown
            {
                AutoClose = true,
                AutoSize = true,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                DropShadowEnabled = true
            };
            _dropDown.Items.Add(_controlHost);
            _dropDown.Closing += DropDown_Closing;
            _dropDown.Closed += (s, e) =>
            {
                if (_attachedBell != null && !_attachedBell.IsDisposed)
                {
                    _attachedBell.SetPopoverOpen(false);
                }
            };
        }

        private void CloseFromSelection()
        {
            _lastClosedByBellClickUtc = DateTime.MinValue;
            if (_dropDown != null && _dropDown.Visible)
            {
                _dropDown.Close(ToolStripDropDownCloseReason.ItemClicked);
            }
        }

        private void DropDown_Closing(object sender, ToolStripDropDownClosingEventArgs e)
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked
                && _attachedBell != null
                && !_attachedBell.IsDisposed)
            {
                var bellRect = _attachedBell.RectangleToScreen(_attachedBell.ClientRectangle);
                if (bellRect.Contains(Control.MousePosition))
                {
                    _lastClosedByBellClickUtc = DateTime.UtcNow;
                }
            }
        }

        private static void DispatchToOwner(Control owner, Action action)
        {
            if (action == null)
            {
                return;
            }

            if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
            {
                owner.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (_dropDown != null && !_dropDown.IsDisposed)
                {
                    _dropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
                    _dropDown.Dispose();
                }
            }
            catch
            {
            }

            _dropDown = null;
            _controlHost = null;
            try
            {
                _control?.Dispose();
            }
            catch
            {
            }

            _control = null;
            _attachedBell = null;
            _ownerControl = null;
        }
    }
}
