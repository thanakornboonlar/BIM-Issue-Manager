using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Owner-drawn, vertically stacked issue cards for narrow dock panes.
    /// Bind it to the same BindingSource as the issue grid so selection stays
    /// in sync between the Table and Card layouts.
    /// </summary>
    internal sealed class IssueCardListBox : ListBox
    {
        private const int CardMarginX = 8;
        private const int CardMarginY = 4;
        private const int InnerPadding = 8;
        private const int AccentWidth = 4;
        private const int PillHeight = 18;
        private const int ViewpointButtonHeight = 20;
        private const int ViewpointOverlayHeight = 19;
        private const int CheckBoxSize = 15;
        private const int CheckBoxSlotWidth = 22;
        private const int SpotlightHeight = 19;

        private readonly Func<Guid, Image> _thumbnailProvider;
        private readonly Func<Guid, int> _commentCountProvider;
        private readonly Func<Guid, bool> _checkedProvider;
        private Func<Guid, IssueLatestActivitySummary> _latestActivityProvider;
        private Func<Guid, IssueUnreadBadgeKind> _unreadBadgeProvider;
        private Func<Guid, bool> _pendingNwfSaveProvider;
        private Func<Issue, bool> _viewpointAvailabilityProvider;
        private bool _contextMenuBlocked;
        private int _hoveredViewpointIndex = -1;
        private readonly BufferedGraphicsContext _itemBuffer = new BufferedGraphicsContext();

        public IssueCardListBox(
            Func<Guid, Image> thumbnailProvider,
            Func<Guid, int> commentCountProvider = null,
            Func<Guid, bool> checkedProvider = null)
        {
            _thumbnailProvider = thumbnailProvider;
            _commentCountProvider = commentCountProvider;
            _checkedProvider = checkedProvider;
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = UiTheme.Canvas;
            ItemHeight = 114;
            SelectionMode = SelectionMode.One;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        internal void SetActivityProviders(
            Func<Guid, IssueLatestActivitySummary> latestActivityProvider,
            Func<Guid, IssueUnreadBadgeKind> unreadBadgeProvider)
        {
            _latestActivityProvider = latestActivityProvider;
            _unreadBadgeProvider = unreadBadgeProvider;
            Invalidate();
        }

        internal void SetPendingNwfSaveProvider(Func<Guid, bool> pendingNwfSaveProvider)
        {
            _pendingNwfSaveProvider = pendingNwfSaveProvider;
            Invalidate();
        }

        /// <summary>
        /// Lets the host decide which issues show the card "View" button. Defaults to issues with a
        /// saved ViewpointReference; Navisworks also enables CameraPose / pin fallbacks (R12).
        /// </summary>
        internal void SetViewpointAvailabilityProvider(Func<Issue, bool> viewpointAvailabilityProvider)
        {
            _viewpointAvailabilityProvider = viewpointAvailabilityProvider;
            Invalidate();
        }

        private bool HasNavigableViewpoint(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return _viewpointAvailabilityProvider != null
                ? _viewpointAvailabilityProvider(issue)
                : !string.IsNullOrWhiteSpace(issue.ViewpointReference);
        }

        /// <summary>Card height for Compact / Normal / Relaxed row density.</summary>
        public void SetDensity(int densityIndex)
        {
            var heights = new[] { 98, 114, 130 };
            var height = heights[Math.Max(0, Math.Min(2, densityIndex))];
            if (ItemHeight != height)
            {
                ItemHeight = height;
                Invalidate();
            }
        }

        internal bool HasItemAt(Point location)
        {
            var index = IndexFromPoint(location);
            return index >= 0 && index < Items.Count;
        }

        internal bool IsPointOnThumbnail(Point location)
        {
            var index = IndexFromPoint(location);
            if (index < 0 || index >= Items.Count)
            {
                return false;
            }

            Rectangle card;
            bool showThumbnail;
            Rectangle thumbRect;
            GetCardGeometry(GetItemRectangle(index), out card, out showThumbnail, out thumbRect);
            return showThumbnail && thumbRect.Contains(location);
        }

        internal bool TryHitCheckBox(Point location, out Issue issue)
        {
            issue = null;
            if (_checkedProvider == null)
            {
                return false;
            }

            var index = IndexFromPoint(location);
            if (index < 0 || index >= Items.Count)
            {
                return false;
            }

            issue = Items[index] as Issue;
            if (issue == null)
            {
                return false;
            }

            Rectangle card;
            bool showThumbnail;
            Rectangle thumbRect;
            GetCardGeometry(GetItemRectangle(index), out card, out showThumbnail, out thumbRect);
            var hitRect = new Rectangle(
                card.X + AccentWidth,
                card.Y,
                CheckBoxSlotWidth + InnerPadding + 2,
                card.Height);
            return hitRect.Contains(location);
        }

        internal bool TryHitPill(
            Point location,
            out Issue issue,
            out Rectangle pillScreenBounds,
            out bool isStatusPill)
        {
            issue = null;
            pillScreenBounds = Rectangle.Empty;
            isStatusPill = false;

            var index = IndexFromPoint(location);
            if (index < 0 || index >= Items.Count)
            {
                return false;
            }

            issue = Items[index] as Issue;
            if (issue == null)
            {
                return false;
            }

            Rectangle statusRect;
            Rectangle priorityRect;
            bool pillsFit;
            using (var graphics = CreateGraphics())
            {
                GetLine1PillRects(
                    GetItemRectangle(index),
                    issue,
                    graphics,
                    out _,
                    out _,
                    out _,
                    out statusRect,
                    out priorityRect,
                    out pillsFit);
            }

            if (!pillsFit)
            {
                return false;
            }

            if (statusRect.Contains(location))
            {
                isStatusPill = true;
                pillScreenBounds = RectangleToScreen(statusRect);
                return true;
            }

            if (priorityRect.Contains(location))
            {
                isStatusPill = false;
                pillScreenBounds = RectangleToScreen(priorityRect);
                return true;
            }

            return false;
        }

        internal bool TryHitViewpointButton(Point location, out Issue issue)
        {
            var btnRect = GetViewpointButtonRectAtPoint(location, out _, out issue);
            if (!btnRect.IsEmpty && btnRect.Contains(location))
            {
                return true;
            }

            issue = null;
            return false;
        }

        private Rectangle GetViewpointButtonRectAtPoint(Point location, out int index, out Issue issue)
        {
            issue = null;
            index = IndexFromPoint(location);
            if (index < 0 || index >= Items.Count)
            {
                return Rectangle.Empty;
            }

            issue = Items[index] as Issue;
            if (!HasNavigableViewpoint(issue))
            {
                issue = null;
                return Rectangle.Empty;
            }

            Rectangle card;
            bool showThumbnail;
            Rectangle thumbRect;
            GetCardGeometry(GetItemRectangle(index), out card, out showThumbnail, out thumbRect);
            var textLeft = showThumbnail
                ? thumbRect.Right + 10
                : card.X + AccentWidth + InnerPadding + (_checkedProvider != null ? CheckBoxSlotWidth : 0);

            using (var graphics = CreateGraphics())
            {
                var isPendingNwf = _pendingNwfSaveProvider != null && _pendingNwfSaveProvider(issue.Id);
                return GetViewpointButtonRect(card, showThumbnail, thumbRect, textLeft, graphics, issue, isPendingNwf, out _);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var btnRect = GetViewpointButtonRectAtPoint(e.Location, out var index, out _);
            var nextHover = !btnRect.IsEmpty && btnRect.Contains(e.Location) ? index : -1;
            UpdateHoveredViewpointIndex(nextHover);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            UpdateHoveredViewpointIndex(-1);
            base.OnMouseLeave(e);
        }

        private void UpdateHoveredViewpointIndex(int nextIndex)
        {
            var expectedCursor = nextIndex >= 0 ? Cursors.Hand : Cursors.Default;
            if (Cursor != expectedCursor)
            {
                Cursor = expectedCursor;
            }

            if (_hoveredViewpointIndex == nextIndex)
            {
                return;
            }

            var prev = _hoveredViewpointIndex;
            _hoveredViewpointIndex = nextIndex;
            if (prev >= 0 && prev < Items.Count)
            {
                Invalidate(GetItemRectangle(prev));
            }

            if (nextIndex >= 0 && nextIndex < Items.Count)
            {
                Invalidate(GetItemRectangle(nextIndex));
            }
        }

        internal bool ShouldCancelContextMenu()
        {
            var blocked = _contextMenuBlocked || SelectedIndex < 0;
            _contextMenuBlocked = false;
            return blocked;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            _contextMenuBlocked = false;
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Right-click selects the card under the cursor before the
            // context menu opens, matching the grid behaviour.
            if (e.Button == MouseButtons.Right)
            {
                var index = IndexFromPoint(e.Location);
                if (index >= 0 && index < Items.Count)
                {
                    _contextMenuBlocked = false;
                    SelectedIndex = index;
                }
                else
                {
                    _contextMenuBlocked = true;
                }
            }
            else
            {
                _contextMenuBlocked = false;
            }

            base.OnMouseDown(e);
        }

        protected override void WndProc(ref Message m)
        {
            const int WmEraseBkgnd = 0x0014;
            if (m.Msg == WmEraseBkgnd
                && m.WParam != IntPtr.Zero
                && ClientRectangle.Width > 0
                && ClientRectangle.Height > 0)
            {
                // Avoid erasing visible cards to white before OnDrawItem repaints them;
                // only fill the empty area below the last visible item (or empty state).
                using (var graphics = Graphics.FromHdc(m.WParam))
                {
                    if (Items.Count == 0)
                    {
                        using (var brush = new SolidBrush(BackColor))
                        {
                            graphics.FillRectangle(brush, ClientRectangle);
                        }

                        TextRenderer.DrawText(
                            graphics,
                            Loc.Get("Card.NoIssues"),
                            UiTheme.BodyFont,
                            ClientRectangle,
                            UiTheme.Ink3,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                    else
                    {
                        var lastRect = GetItemRectangle(Items.Count - 1);
                        if (lastRect.Bottom < ClientRectangle.Bottom)
                        {
                            var trailing = new Rectangle(
                                0,
                                Math.Max(0, lastRect.Bottom),
                                ClientRectangle.Width,
                                ClientRectangle.Bottom - Math.Max(0, lastRect.Bottom));
                            using (var brush = new SolidBrush(BackColor))
                            {
                                graphics.FillRectangle(brush, trailing);
                            }
                        }
                    }
                }

                m.Result = (IntPtr)1;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            // Fill the area below the last card; cards paint themselves.
            using (var brush = new SolidBrush(BackColor))
            {
                pevent.Graphics.FillRectangle(brush, ClientRectangle);
            }

            if (Items.Count == 0 && ClientRectangle.Width > 0 && ClientRectangle.Height > 0)
            {
                TextRenderer.DrawText(
                    pevent.Graphics,
                    Loc.Get("Card.NoIssues"),
                    UiTheme.BodyFont,
                    ClientRectangle,
                    UiTheme.Ink3,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0
                || e.Index >= Items.Count
                || e.Bounds.Width <= 0
                || e.Bounds.Height <= 0)
            {
                return;
            }

            var issue = Items[e.Index] as Issue;
            if (issue == null)
            {
                using (var background = new SolidBrush(BackColor))
                {
                    e.Graphics.FillRectangle(background, e.Bounds);
                }

                return;
            }

            var capacity = _itemBuffer.MaximumBuffer;
            if (e.Bounds.Width > capacity.Width || e.Bounds.Height > capacity.Height)
            {
                _itemBuffer.MaximumBuffer = new Size(
                    Math.Max(e.Bounds.Width, capacity.Width),
                    Math.Max(e.Bounds.Height, capacity.Height));
            }

            // The GDI-backed buffer lets TextRenderer blend glyphs against the painted card.
            using (var buffer = _itemBuffer.Allocate(e.Graphics, e.Bounds))
            {
                // GDI text and GDI+ shapes share item-local coordinates. Render places the row.
                buffer.Graphics.ResetTransform();
                var bufferedArgs = new DrawItemEventArgs(
                    buffer.Graphics,
                    e.Font,
                    new Rectangle(Point.Empty, e.Bounds.Size),
                    e.Index,
                    e.State,
                    e.ForeColor,
                    e.BackColor);
                DrawCardItem(bufferedArgs, issue);
                buffer.Render();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _itemBuffer.Dispose();
            }

            base.Dispose(disposing);
        }

        private void DrawCardItem(DrawItemEventArgs e, Issue issue)
        {
            var graphics = e.Graphics;
            using (var background = new SolidBrush(BackColor))
            {
                graphics.FillRectangle(background, e.Bounds);
            }

            var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Rectangle card;
            bool showThumbnail;
            Rectangle thumbRect;
            Rectangle statusRect;
            Rectangle priorityRect;
            bool pillsFit;
            GetLine1PillRects(
                e.Bounds,
                issue,
                graphics,
                out card,
                out showThumbnail,
                out thumbRect,
                out statusRect,
                out priorityRect,
                out pillsFit);

            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = UiTheme.CreateRoundedRectangle(card, 6))
            {
                using (var fill = new SolidBrush(selected ? UiTheme.BrandSoft : UiTheme.Surface))
                {
                    graphics.FillPath(fill, path);
                }

                // Status accent strip on the left edge.
                using (var previousClip = graphics.Clip)
                {
                    graphics.SetClip(path, CombineMode.Intersect);
                    using (var accent = new SolidBrush(UiTheme.GetStatusForeColor(issue.Status)))
                    {
                        graphics.FillRectangle(
                            accent,
                            new Rectangle(card.X, card.Y, AccentWidth, card.Height));
                    }

                    graphics.Clip = previousClip;
                }

                using (var border = new Pen(selected ? UiTheme.Brand : UiTheme.Line))
                {
                    graphics.DrawPath(border, path);
                }
            }

            var contentTop = card.Y + InnerPadding;
            var checkBoxLeft = card.X + AccentWidth + InnerPadding;
            var isChecked = _checkedProvider != null && _checkedProvider(issue.Id);
            if (_checkedProvider != null)
            {
                var checkRect = new Rectangle(
                    checkBoxLeft,
                    card.Y + ((card.Height - CheckBoxSize) / 2),
                    CheckBoxSize,
                    CheckBoxSize);
                UiTheme.DrawCheckBox(graphics, checkRect, isChecked);
            }

            var textLeft = showThumbnail
                ? thumbRect.Right + 10
                : checkBoxLeft + (_checkedProvider != null ? CheckBoxSlotWidth : 0);
            var isPendingNwf = _pendingNwfSaveProvider != null && _pendingNwfSaveProvider(issue.Id);
            string vpButtonText;
            var vpButtonRect = GetViewpointButtonRect(card, showThumbnail, thumbRect, textLeft, graphics, issue, isPendingNwf, out vpButtonText);
            if (showThumbnail)
            {
                DrawThumbnail(graphics, thumbRect, issue, !vpButtonRect.IsEmpty);
            }

            var textRight = card.Right - InnerPadding;
            var textWidth = Math.Max(1, textRight - textLeft);
            graphics.SmoothingMode = SmoothingMode.None;

            // Line 1: Issue ID + status / priority pills.
            var line1 = new Rectangle(textLeft, contentTop, textWidth, PillHeight);
            var statusText = IssueStatusDisplay.GetDisplayName(issue.Status);
            var priorityText = Loc.Priority(issue.Priority);
            var pillsRight = line1.Right;
            if (pillsFit)
            {
                UiTheme.DrawPill(
                    graphics,
                    statusRect,
                    statusText,
                    UiTheme.GetStatusForeColor(issue.Status),
                    UiTheme.GetStatusBackColor(issue.Status),
                    UiTheme.MicroBoldFont);
                UiTheme.DrawPill(
                    graphics,
                    priorityRect,
                    priorityText,
                    UiTheme.GetPriorityForeColor(issue.Priority),
                    UiTheme.GetPriorityBackColor(issue.Priority),
                    UiTheme.MicroBoldFont);
                graphics.SmoothingMode = SmoothingMode.None;
                pillsRight = statusRect.X - 6;
            }

            var idText = string.IsNullOrEmpty(issue.DisplayId) ? Loc.Get("Card.New") : issue.DisplayId;
            if (!pillsFit)
            {
                idText += " · " + statusText + " · " + priorityText;
            }

            var idAreaWidth = Math.Max(1, pillsRight - line1.X);
            var unreadBadge = _unreadBadgeProvider == null ? IssueUnreadBadgeKind.None : _unreadBadgeProvider(issue.Id);
            var cursorX = line1.X;
            var remainingLine1Width = idAreaWidth;

            if (!issue.IsPublished)
            {
                var idMeasured = TextRenderer.MeasureText(graphics, idText, UiTheme.SmallBoldFont).Width + 4;
                var draftText = Loc.Get("Card.DraftBadge");
                var draftPillWidth = MeasurePill(graphics, draftText);
                if (remainingLine1Width > idMeasured + draftPillWidth + 6)
                {
                    DrawText(
                        graphics,
                        idText,
                        UiTheme.SmallBoldFont,
                        UiTheme.Ink3,
                        new Rectangle(cursorX, line1.Y, idMeasured, line1.Height));
                    UiTheme.DrawPill(
                        graphics,
                        new Rectangle(cursorX + idMeasured + 2, line1.Y, draftPillWidth, PillHeight),
                        draftText,
                        UiTheme.Warn,
                        UiTheme.WarnSoft,
                        UiTheme.MicroBoldFont);
                    cursorX += idMeasured + 2 + draftPillWidth + 4;
                    remainingLine1Width = Math.Max(0, pillsRight - cursorX);
                }
                else
                {
                    DrawText(
                        graphics,
                        idText + " · " + draftText,
                        UiTheme.SmallBoldFont,
                        UiTheme.Warn,
                        new Rectangle(cursorX, line1.Y, remainingLine1Width, line1.Height));
                    remainingLine1Width = 0;
                }
            }
            else
            {
                var idMeasured = TextRenderer.MeasureText(graphics, idText, UiTheme.SmallBoldFont).Width + 4;
                var drawWidth = unreadBadge != IssueUnreadBadgeKind.None
                    ? Math.Min(idMeasured, remainingLine1Width)
                    : remainingLine1Width;
                DrawText(
                    graphics,
                    idText,
                    UiTheme.SmallBoldFont,
                    UiTheme.Ink3,
                    new Rectangle(cursorX, line1.Y, drawWidth, line1.Height));
                cursorX += drawWidth + 3;
                remainingLine1Width = Math.Max(0, pillsRight - cursorX);
            }

            if (unreadBadge != IssueUnreadBadgeKind.None && remainingLine1Width >= 34)
            {
                string badgeLabel;
                Color badgeFore;
                Color badgeBack;
                switch (unreadBadge)
                {
                    case IssueUnreadBadgeKind.NewIssue:
                        badgeLabel = Loc.Get("Card.BadgeNew");
                        badgeFore = UiTheme.Success;
                        badgeBack = UiTheme.SuccessSoft;
                        break;
                    case IssueUnreadBadgeKind.StatusUpdated:
                        badgeLabel = Loc.Get("Card.BadgeStatus");
                        badgeFore = UiTheme.BrandDark;
                        badgeBack = UiTheme.BrandSoft;
                        break;
                    case IssueUnreadBadgeKind.Updated:
                        badgeLabel = Loc.Get("Activity.KindUpdated");
                        badgeFore = UiTheme.Info;
                        badgeBack = UiTheme.InfoSoft;
                        break;
                    default:
                        badgeLabel = Loc.Get("Card.BadgeComment");
                        badgeFore = UiTheme.Gold;
                        badgeBack = UiTheme.GoldSoft;
                        break;
                }

                var badgeWidth = Math.Min(remainingLine1Width, MeasurePill(graphics, badgeLabel));
                UiTheme.DrawPill(
                    graphics,
                    new Rectangle(cursorX, line1.Y, badgeWidth, PillHeight),
                    badgeLabel,
                    badgeFore,
                    badgeBack,
                    UiTheme.MicroBoldFont);
                graphics.SmoothingMode = SmoothingMode.None;
            }

            // Line 2: title.
            var y = line1.Bottom + 2;
            DrawText(
                graphics,
                issue.Title,
                UiTheme.EmphasizedFont,
                UiTheme.Ink,
                new Rectangle(textLeft, y, textWidth, 20));
            y += 20;

            var locationText = BuildLocationText(issue);
            var assigneeText = string.IsNullOrWhiteSpace(issue.Assignee)
                ? Loc.Get("Common.Unassigned")
                : issue.Assignee;
            var commentCount = _commentCountProvider == null ? 0 : _commentCountProvider(issue.Id);
            var watcherCount = issue.Watchers == null ? 0 : issue.Watchers.Count;
            var commentSuffix = string.Empty;
            if (commentCount > 0)
            {
                commentSuffix += " · 💬 " + commentCount.ToString(CultureInfo.CurrentCulture);
            }

            if (watcherCount > 0)
            {
                commentSuffix += " · 👁 " + watcherCount.ToString(CultureInfo.CurrentCulture);
            }
            var dueText = issue.DueDate.HasValue
                ? Loc.Format("Card.DuePrefix", Loc.FormatShortDate(issue.DueDate.Value))
                : string.Empty;
            var overdue = IsOverdue(issue);
            var spotlightStripHeight = SpotlightHeight + 3;
            var remaining = card.Bottom - InnerPadding - spotlightStripHeight - y;

            var metaWidth = (!vpButtonRect.IsEmpty && !showThumbnail)
                ? Math.Max(1, vpButtonRect.X - textLeft - 8)
                : textWidth;

            if (remaining >= 32)
            {
                // Two meta lines: location, then assignee (+ comment count) + due date.
                DrawText(
                    graphics,
                    locationText,
                    UiTheme.SmallFont,
                    UiTheme.Ink2,
                    new Rectangle(textLeft, y, metaWidth, 16));
                y += 16;
                DrawMetaLine(graphics, textLeft, y, metaWidth, assigneeText + commentSuffix, dueText, overdue);
            }
            else if (remaining >= 14)
            {
                DrawMetaLine(
                    graphics,
                    textLeft,
                    y,
                    metaWidth,
                    locationText + " · " + assigneeText + commentSuffix,
                    dueText,
                    overdue);
            }

            DrawActorSpotlightStrip(graphics, card, issue, checkBoxLeft, unreadBadge, isPendingNwf);

            if (!vpButtonRect.IsEmpty)
            {
                var isHovered = _hoveredViewpointIndex == e.Index;
                var prevSmoothing = graphics.SmoothingMode;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color fillColor;
                Color borderColor;
                Color foreColor;
                if (isPendingNwf)
                {
                    fillColor = showThumbnail
                        ? (isHovered ? Color.FromArgb(0xFB, 0xE6, 0xC4) : Color.FromArgb(245, 0xFD, 0xF3, 0xE3))
                        : (isHovered ? Color.FromArgb(0xFB, 0xE6, 0xC4) : UiTheme.WarnSoft);
                    borderColor = Color.FromArgb(0xF5, 0x9E, 0x0B);
                    foreColor = UiTheme.Warn;
                }
                else
                {
                    fillColor = showThumbnail
                        ? (isHovered ? UiTheme.Brand : Color.FromArgb(230, UiTheme.BrandDark))
                        : (isHovered ? UiTheme.Brand : UiTheme.BrandSoft);
                    borderColor = showThumbnail
                        ? (isHovered ? UiTheme.Surface : Color.FromArgb(210, 255, 255, 255))
                        : UiTheme.Brand;
                    foreColor = showThumbnail || isHovered ? UiTheme.Surface : UiTheme.BrandDark;
                }

                using (var btnPath = UiTheme.CreateRoundedRectangle(vpButtonRect, 4))
                {
                    using (var fill = new SolidBrush(fillColor))
                    {
                        graphics.FillPath(fill, btnPath);
                    }

                    using (var border = new Pen(borderColor, 1F))
                    {
                        graphics.DrawPath(border, btnPath);
                    }
                }

                var labelBounds = vpButtonRect;
                if (isPendingNwf && !string.Equals(vpButtonText, "↗", StringComparison.Ordinal))
                {
                    var dotSize = 5;
                    var dotRect = new Rectangle(
                        vpButtonRect.X + 5,
                        vpButtonRect.Y + ((vpButtonRect.Height - dotSize) / 2),
                        dotSize,
                        dotSize);
                    using (var dotBrush = new SolidBrush(Color.FromArgb(0xD9, 0x77, 0x06)))
                    {
                        graphics.FillEllipse(dotBrush, dotRect);
                    }

                    labelBounds = new Rectangle(
                        vpButtonRect.X + 9,
                        vpButtonRect.Y,
                        Math.Max(1, vpButtonRect.Width - 10),
                        vpButtonRect.Height);
                }

                graphics.SmoothingMode = prevSmoothing;
                DrawText(
                    graphics,
                    vpButtonText,
                    UiTheme.MicroBoldFont,
                    foreColor,
                    labelBounds,
                    TextFormatFlags.HorizontalCenter);
            }
        }

        private static void DrawMetaLine(
            Graphics graphics,
            int left,
            int top,
            int width,
            string leftText,
            string dueText,
            bool overdue)
        {
            var dueWidth = 0;
            if (!string.IsNullOrEmpty(dueText))
            {
                var dueFont = overdue ? UiTheme.SmallBoldFont : UiTheme.SmallFont;
                dueWidth = Math.Min(
                    width / 2,
                    TextRenderer.MeasureText(graphics, dueText, dueFont).Width + 4);
                DrawText(
                    graphics,
                    dueText,
                    dueFont,
                    overdue ? UiTheme.Danger : UiTheme.Ink2,
                    new Rectangle(left + width - dueWidth, top, dueWidth, 16),
                    TextFormatFlags.Right);
            }

            DrawText(
                graphics,
                leftText,
                UiTheme.SmallFont,
                UiTheme.Ink2,
                new Rectangle(left, top, Math.Max(1, width - dueWidth - 6), 16));
        }

        private void DrawThumbnail(Graphics graphics, Rectangle bounds, Issue issue, bool shiftNoImageLabel)
        {
            Image thumbnail = null;
            try
            {
                thumbnail = _thumbnailProvider == null ? null : _thumbnailProvider(issue.Id);
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            using (var fill = new SolidBrush(UiTheme.NeutralSoft))
            {
                graphics.FillRectangle(fill, bounds);
            }

            if (thumbnail == null)
            {
                var textBounds = shiftNoImageLabel && bounds.Height > 34
                    ? new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height - ViewpointOverlayHeight - 2)
                    : bounds;
                DrawText(
                    graphics,
                    Loc.Get("Grid.NoImage"),
                    UiTheme.MicroBoldFont,
                    UiTheme.Ink3,
                    textBounds,
                    TextFormatFlags.HorizontalCenter);
                return;
            }

            var scale = Math.Min(
                (double)bounds.Width / thumbnail.Width,
                (double)bounds.Height / thumbnail.Height);
            var width = Math.Max(1, (int)(thumbnail.Width * scale));
            var height = Math.Max(1, (int)(thumbnail.Height * scale));
            var destination = new Rectangle(
                bounds.X + ((bounds.Width - width) / 2),
                bounds.Y + ((bounds.Height - height) / 2),
                width,
                height);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(thumbnail, destination);
            using (var border = new Pen(UiTheme.Line))
            {
                graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }
        }

        private static string BuildLocationText(Issue issue)
        {
            var typePrefix = string.IsNullOrWhiteSpace(issue.IssueType)
                ? string.Empty
                : Loc.IssueTypeLabel(issue.IssueType) + " · ";
            var hasLevel = !string.IsNullOrWhiteSpace(issue.Level);
            var hasLocation = !string.IsNullOrWhiteSpace(issue.Location);
            if (hasLevel && hasLocation)
            {
                return typePrefix + issue.Level + " · " + issue.Location;
            }

            if (hasLevel)
            {
                return typePrefix + issue.Level;
            }

            return typePrefix + (hasLocation ? issue.Location : Loc.Get("Card.NoLocation"));
        }

        private static int MeasurePill(Graphics graphics, string text)
        {
            return TextRenderer.MeasureText(graphics, text, UiTheme.MicroBoldFont).Width + 14;
        }

        private static void DrawText(
            Graphics graphics,
            string text,
            Font font,
            Color color,
            Rectangle bounds,
            TextFormatFlags extraFlags = TextFormatFlags.Left)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            TextRenderer.DrawText(
                graphics,
                text ?? string.Empty,
                font,
                bounds,
                color,
                extraFlags
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.SingleLine
                    | TextFormatFlags.NoPrefix);
        }

        private static void GetLine1PillRects(
            Rectangle itemBounds,
            Issue issue,
            Graphics graphics,
            out Rectangle card,
            out bool showThumbnail,
            out Rectangle thumbRect,
            out Rectangle statusRect,
            out Rectangle priorityRect,
            out bool pillsFit)
        {
            GetCardGeometry(itemBounds, out card, out showThumbnail, out thumbRect);
            var contentTop = card.Y + InnerPadding;
            var textLeft = showThumbnail
                ? thumbRect.Right + 10
                : card.X + AccentWidth + InnerPadding + CheckBoxSlotWidth;
            var textRight = card.Right - InnerPadding;
            var textWidth = Math.Max(1, textRight - textLeft);

            var statusText = IssueStatusDisplay.GetDisplayName(issue.Status);
            var priorityText = Loc.Priority(issue.Priority);
            var statusWidth = MeasurePill(graphics, statusText);
            var priorityWidth = MeasurePill(graphics, priorityText);

            pillsFit = textWidth >= statusWidth + priorityWidth + 70;
            if (!pillsFit)
            {
                statusRect = Rectangle.Empty;
                priorityRect = Rectangle.Empty;
                return;
            }

            priorityRect = new Rectangle(
                textRight - priorityWidth,
                contentTop,
                priorityWidth,
                PillHeight);
            statusRect = new Rectangle(
                priorityRect.X - 4 - statusWidth,
                contentTop,
                statusWidth,
                PillHeight);
        }

        private static void GetCardGeometry(
            Rectangle itemBounds,
            out Rectangle card,
            out bool showThumbnail,
            out Rectangle thumbRect)
        {
            card = new Rectangle(
                itemBounds.X + CardMarginX,
                itemBounds.Y + CardMarginY,
                Math.Max(1, itemBounds.Width - (CardMarginX * 2)),
                Math.Max(1, itemBounds.Height - (CardMarginY * 2)));

            var contentTop = card.Y + InnerPadding;
            var contentHeight = Math.Max(1, card.Height - (InnerPadding * 2) - SpotlightHeight - 4);
            var thumbHeight = Math.Max(24, contentHeight);
            var thumbWidth = Math.Min(96, (thumbHeight * 4) / 3);
            thumbRect = new Rectangle(
                card.X + AccentWidth + InnerPadding + CheckBoxSlotWidth,
                contentTop,
                thumbWidth,
                thumbHeight);

            // Hide the thumbnail on very narrow panes so text stays readable.
            showThumbnail = card.Width >= 330;
        }

        private Rectangle GetViewpointButtonRect(
            Rectangle card,
            bool showThumbnail,
            Rectangle thumbRect,
            int textLeft,
            Graphics graphics,
            Issue issue,
            bool isPendingNwf,
            out string label)
        {
            label = string.Empty;
            if (!HasNavigableViewpoint(issue))
            {
                return Rectangle.Empty;
            }

            var dotExtra = isPendingNwf ? 8 : 0;
            if (showThumbnail)
            {
                var badgeLabel = Loc.Get("Card.ViewBadge");
                var badgeWidth = TextRenderer.MeasureText(graphics, badgeLabel, UiTheme.MicroBoldFont).Width + 10 + dotExtra;
                int btnWidth;
                if (thumbRect.Width >= badgeWidth + 8)
                {
                    label = badgeLabel;
                    btnWidth = badgeWidth;
                }
                else
                {
                    label = "↗";
                    btnWidth = 22;
                }

                return new Rectangle(
                    thumbRect.Right - btnWidth - 3,
                    thumbRect.Bottom - ViewpointOverlayHeight - 3,
                    btnWidth,
                    ViewpointOverlayHeight);
            }

            // Ultra-narrow pane (< 330px) hides the thumbnail, so fall back to bottom-right.
            var textRight = card.Right - InnerPadding;
            var availableWidth = textRight - textLeft;
            var fullLabel = Loc.Get("Card.ViewBadge");
            var fullWidth = TextRenderer.MeasureText(graphics, fullLabel, UiTheme.MicroBoldFont).Width + 12 + dotExtra;

            int fallbackWidth;
            if (availableWidth >= fullWidth + 70)
            {
                label = fullLabel;
                fallbackWidth = fullWidth;
            }
            else if (availableWidth >= 90)
            {
                label = "↗";
                fallbackWidth = 24;
            }
            else
            {
                return Rectangle.Empty;
            }

            var btnY = card.Bottom - InnerPadding - SpotlightHeight - 4 - ViewpointButtonHeight;
            return new Rectangle(
                textRight - fallbackWidth,
                btnY,
                fallbackWidth,
                ViewpointButtonHeight);
        }

        private void DrawActorSpotlightStrip(
            Graphics graphics,
            Rectangle card,
            Issue issue,
            int checkBoxLeft,
            IssueUnreadBadgeKind unreadBadge,
            bool isPendingNwf)
        {
            var summary = _latestActivityProvider?.Invoke(issue.Id);
            if (summary == null)
            {
                var hasUpdated = !string.IsNullOrWhiteSpace(issue.UpdatedBy) && issue.UpdatedAtUtc > issue.CreatedAtUtc.AddSeconds(5);
                summary = new IssueLatestActivitySummary
                {
                    IssueId = issue.Id,
                    Kind = hasUpdated ? TeamActivityKind.Updated : TeamActivityKind.Created,
                    Actor = hasUpdated ? issue.UpdatedBy : issue.CreatedBy,
                    OccurredAtUtc = hasUpdated ? issue.UpdatedAtUtc : issue.CreatedAtUtc,
                    NewStatus = issue.Status.ToString()
                };
            }

            var hasActor = !string.IsNullOrWhiteSpace(summary.Actor);
            if (!hasActor && !isPendingNwf)
            {
                return;
            }

            var stripLeft = checkBoxLeft + (_checkedProvider != null ? CheckBoxSlotWidth : 0);
            var stripWidth = Math.Max(1, card.Right - InnerPadding - stripLeft);
            var stripRect = new Rectangle(stripLeft, card.Bottom - InnerPadding - SpotlightHeight, stripWidth, SpotlightHeight);
            if (stripRect.Width < 90)
            {
                return;
            }

            Color backColor;
            Color borderColor;
            Color actionColor;
            if (!hasActor && isPendingNwf)
            {
                backColor = UiTheme.SurfaceAlt;
                borderColor = UiTheme.Line;
                actionColor = UiTheme.Ink2;
            }
            else if (unreadBadge == IssueUnreadBadgeKind.NewIssue || (unreadBadge == IssueUnreadBadgeKind.None && summary.Kind == TeamActivityKind.Created))
            {
                backColor = unreadBadge != IssueUnreadBadgeKind.None ? UiTheme.SuccessSoft : UiTheme.SurfaceAlt;
                borderColor = unreadBadge != IssueUnreadBadgeKind.None ? Color.FromArgb(0x86, 0xEF, 0xAC) : UiTheme.Line;
                actionColor = UiTheme.Success;
            }
            else if (unreadBadge == IssueUnreadBadgeKind.StatusUpdated || summary.Kind == TeamActivityKind.StatusChanged)
            {
                backColor = unreadBadge != IssueUnreadBadgeKind.None ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;
                borderColor = unreadBadge != IssueUnreadBadgeKind.None ? Color.FromArgb(0x93, 0xC5, 0xFD) : UiTheme.Line;
                actionColor = UiTheme.BrandDark;
            }
            else if (unreadBadge == IssueUnreadBadgeKind.CommentAdded || summary.Kind == TeamActivityKind.CommentAdded)
            {
                backColor = unreadBadge != IssueUnreadBadgeKind.None ? UiTheme.GoldSoft : UiTheme.SurfaceAlt;
                borderColor = unreadBadge != IssueUnreadBadgeKind.None ? Color.FromArgb(0xFD, 0xE0, 0x47) : UiTheme.Line;
                actionColor = UiTheme.Gold;
            }
            else
            {
                backColor = UiTheme.SurfaceAlt;
                borderColor = UiTheme.Line;
                actionColor = UiTheme.Ink2;
            }

            var prevSmoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = UiTheme.CreateRoundedRectangle(stripRect, 4))
            using (var fill = new SolidBrush(backColor))
            using (var pen = new Pen(borderColor))
            {
                graphics.FillPath(fill, path);
                graphics.DrawPath(pen, path);
            }

            var textX = stripRect.X + 4;
            if (hasActor)
            {
                var avatarRect = new Rectangle(stripRect.X + 4, stripRect.Y + 2, 15, 15);
                UiTheme.DrawActorAvatar(graphics, avatarRect, summary.Actor, UiTheme.MicroBoldFont);
                textX = avatarRect.Right + 5;
            }

            var rightEdge = stripRect.Right - 4;
            var timeText = hasActor ? Loc.FormatRelativeTime(summary.OccurredAtUtc) : string.Empty;
            var timeWidth = hasActor
                ? Math.Min(stripRect.Width / 3, TextRenderer.MeasureText(graphics, timeText, UiTheme.SmallFont).Width + 4)
                : 0;
            var showTime = hasActor && (!isPendingNwf || stripRect.Width >= 260);
            if (showTime && timeWidth > 0)
            {
                var timeRect = new Rectangle(rightEdge - timeWidth, stripRect.Y, timeWidth, stripRect.Height);
                graphics.SmoothingMode = prevSmoothing;
                DrawText(graphics, timeText, UiTheme.SmallFont, UiTheme.Ink3, timeRect, TextFormatFlags.Right);
                rightEdge = timeRect.X - 4;
            }

            if (isPendingNwf)
            {
                var nwfText = stripRect.Width < 300 ? Loc.Get("Card.NwfPendingShort") : Loc.Get("Card.NwfPending");
                var maxPillWidth = Math.Max(42, rightEdge - textX - 4);
                var pillWidth = Math.Min(
                    maxPillWidth,
                    TextRenderer.MeasureText(graphics, nwfText, UiTheme.MicroBoldFont).Width + 10);
                var pillRect = new Rectangle(
                    Math.Max(textX, rightEdge - pillWidth),
                    stripRect.Y + 2,
                    pillWidth,
                    Math.Max(12, stripRect.Height - 4));
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pillPath = UiTheme.CreateRoundedRectangle(pillRect, 3))
                using (var pillFill = new SolidBrush(UiTheme.WarnSoft))
                using (var pillBorder = new Pen(Color.FromArgb(0xF5, 0x9E, 0x0B), 1F))
                {
                    graphics.FillPath(pillFill, pillPath);
                    graphics.DrawPath(pillBorder, pillPath);
                }

                graphics.SmoothingMode = prevSmoothing;
                DrawText(
                    graphics,
                    nwfText,
                    UiTheme.MicroBoldFont,
                    UiTheme.Warn,
                    pillRect,
                    TextFormatFlags.HorizontalCenter);
                rightEdge = pillRect.X - 4;
            }
            else
            {
                graphics.SmoothingMode = prevSmoothing;
            }

            if (!hasActor)
            {
                return;
            }

            string actionLabel;
            if (summary.Kind == TeamActivityKind.Created)
            {
                actionLabel = " · " + Loc.Get("Card.CreatedShort");
            }
            else if (summary.Kind == TeamActivityKind.StatusChanged)
            {
                var statusLabel = IssueStatusDisplay.TryParseFlexible(summary.NewStatus, out var parsed)
                    ? IssueStatusDisplay.GetDisplayName(parsed)
                    : (summary.NewStatus ?? string.Empty);
                actionLabel = " · " + Loc.Format("Card.StatusToShort", statusLabel);
            }
            else if (summary.Kind == TeamActivityKind.CommentAdded)
            {
                var body = (summary.CommentBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                actionLabel = string.IsNullOrEmpty(body) ? " · 💬" : " · 💬 " + body;
            }
            else
            {
                actionLabel = " · " + Loc.Get("Card.UpdatedShort");
            }

            var textAvail = Math.Max(0, rightEdge - textX - 2);
            if (textAvail <= 4)
            {
                return;
            }

            var actorWidth = Math.Min(
                textAvail,
                TextRenderer.MeasureText(graphics, summary.Actor, UiTheme.SmallBoldFont).Width + 2);
            DrawText(
                graphics,
                summary.Actor,
                UiTheme.SmallBoldFont,
                UiTheme.Ink,
                new Rectangle(textX, stripRect.Y, actorWidth, stripRect.Height));

            var actionWidth = Math.Max(0, textAvail - actorWidth);
            if (actionWidth > 12)
            {
                DrawText(
                    graphics,
                    actionLabel,
                    UiTheme.SmallFont,
                    actionColor,
                    new Rectangle(textX + actorWidth, stripRect.Y, actionWidth, stripRect.Height));
            }
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Closed;
        }
    }
}
