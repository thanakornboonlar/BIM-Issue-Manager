using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class DashboardSlice
    {
        public string Key { get; }
        public string Label { get; }
        public int Count { get; }
        public Color Color { get; }

        public DashboardSlice(string label, int count, Color color, string key = null)
        {
            Label = label ?? string.Empty;
            Count = count;
            Color = color;
            Key = key ?? Label;
        }
    }

    internal sealed class StackedSegment
    {
        public string Label { get; }
        public int Count { get; }
        public Color Color { get; }

        public StackedSegment(string label, int count, Color color)
        {
            Label = label ?? string.Empty;
            Count = count;
            Color = color;
        }
    }

    internal sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint,
                true);
        }
    }

    internal sealed class DashboardCardPanel : Panel
    {
        private Color? _topAccentColor;

        public DashboardCardPanel()
        {
            BackColor = UiTheme.Surface;
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint,
                true);
        }

        public Color? TopAccentColor
        {
            get => _topAccentColor;
            set
            {
                _topAccentColor = value;
                Invalidate();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color parentBack = Parent?.BackColor ?? UiTheme.Canvas;
            e.Graphics.Clear(parentBack);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 4 || ClientSize.Height < 4)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (GraphicsPath path = UiTheme.CreateRoundedRectangle(rect, 10))
            using (var fillBrush = new SolidBrush(BackColor))
            {
                e.Graphics.FillPath(fillBrush, path);

                if (_topAccentColor.HasValue)
                {
                    GraphicsState saved = e.Graphics.Save();
                    e.Graphics.SetClip(path);
                    using (var accentBrush = new SolidBrush(_topAccentColor.Value))
                    {
                        e.Graphics.FillRectangle(accentBrush, 0, 0, ClientSize.Width, 3);
                    }

                    e.Graphics.Restore(saved);
                }

                using (var borderPen = new Pen(UiTheme.Line, 1f))
                {
                    e.Graphics.DrawPath(borderPen, path);
                }
            }
        }
    }

    internal sealed class DashboardProgressStrip : Control
    {
        private int _percent;
        private Color _fillColor = UiTheme.Success;

        public DashboardProgressStrip()
        {
            BackColor = UiTheme.Surface;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Height = 8;
        }

        public int Percent
        {
            get => _percent;
            set
            {
                _percent = Math.Max(0, Math.Min(100, value));
                Invalidate();
            }
        }

        public Color FillColor
        {
            get => _fillColor;
            set
            {
                _fillColor = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 8 || ClientSize.Height < 4)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var trackRect = new Rectangle(0, 1, ClientSize.Width - 1, Math.Min(6, ClientSize.Height - 2));
            using (GraphicsPath trackPath = UiTheme.CreateRoundedRectangle(trackRect, 3))
            using (var trackBrush = new SolidBrush(UiTheme.NeutralSoft))
            {
                e.Graphics.FillPath(trackBrush, trackPath);
            }

            if (_percent > 0)
            {
                int fillWidth = Math.Max(6, (int)Math.Round(trackRect.Width * (_percent / 100.0)));
                fillWidth = Math.Min(trackRect.Width, fillWidth);
                var fillRect = new Rectangle(trackRect.X, trackRect.Y, fillWidth, trackRect.Height);
                using (GraphicsPath fillPath = UiTheme.CreateRoundedRectangle(fillRect, 3))
                using (var fillBrush = new SolidBrush(_fillColor))
                {
                    e.Graphics.FillPath(fillBrush, fillPath);
                }
            }
        }
    }

    internal sealed class DashboardDonutChart : Control
    {
        private const float RingThickness = 13f;
        private readonly IList<DashboardSlice> _slices;
        private readonly string _activeKey;
        private readonly List<(float StartDeg, float SweepDeg, DashboardSlice Slice)> _arcHitRegions =
            new List<(float, float, DashboardSlice)>();
        private PointF _ringCenter;
        private float _innerHitRadius;
        private float _outerHitRadius;
        private bool _isHovered;

        public event Action<DashboardSlice> SliceClicked;

        public DashboardDonutChart(IEnumerable<DashboardSlice> slices, string activeKey = null)
        {
            _slices = (slices ?? Enumerable.Empty<DashboardSlice>()).ToList();
            _activeKey = activeKey;
            BackColor = UiTheme.Surface;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
            ResizeRedraw = true;
            MinimumSize = new Size(92, 92);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || _arcHitRegions.Count == 0)
            {
                return;
            }

            float dx = e.X - _ringCenter.X;
            float dy = e.Y - _ringCenter.Y;
            double dist = Math.Sqrt((dx * dx) + (dy * dy));
            if (dist < _innerHitRadius || dist > _outerHitRadius)
            {
                return;
            }

            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            // Convert atan2 (-180..180 where 0 is +X) to start-from-top (-90) 0..360 clockwise
            double normalized = (angle + 90.0 + 360.0) % 360.0;
            foreach (var region in _arcHitRegions)
            {
                double relStart = (region.StartDeg + 90.0 + 360.0) % 360.0;
                if (normalized >= relStart && normalized <= relStart + region.SweepDeg)
                {
                    SliceClicked?.Invoke(region.Slice);
                    return;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int total = _slices.Sum(slice => slice.Count);
            int diameter = Math.Min(ClientSize.Width, ClientSize.Height) - (int)(RingThickness * 2) - 8;
            if (diameter <= 16)
            {
                return;
            }

            var bounds = new Rectangle(
                (ClientSize.Width - diameter) / 2,
                (ClientSize.Height - diameter) / 2,
                diameter,
                diameter);

            _ringCenter = new PointF(bounds.X + (bounds.Width / 2f), bounds.Y + (bounds.Height / 2f));
            _innerHitRadius = (diameter / 2f) - (RingThickness * 0.8f);
            _outerHitRadius = (diameter / 2f) + (RingThickness * 0.8f);
            _arcHitRegions.Clear();

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using (var track = new Pen(UiTheme.NeutralSoft, RingThickness))
            {
                e.Graphics.DrawEllipse(track, bounds);
            }

            if (total > 0)
            {
                var positive = _slices.Where(slice => slice.Count > 0).ToList();
                float startAngle = -90f;
                for (int i = 0; i < positive.Count; i++)
                {
                    DashboardSlice slice = positive[i];
                    float sweep = 360f * slice.Count / total;
                    bool isDimmed = !string.IsNullOrEmpty(_activeKey)
                        && !string.Equals(slice.Key, _activeKey, StringComparison.OrdinalIgnoreCase);

                    Color strokeColor = isDimmed
                        ? Color.FromArgb(90, slice.Color)
                        : slice.Color;

                    // When only 1 slice fills 100%, avoid adding an artificial gap.
                    float drawStart = positive.Count == 1 ? -90f : startAngle + 1.2f;
                    float drawSweep = positive.Count == 1 ? 360f : Math.Max(2f, sweep - 2.4f);
                    float penWidth = (!string.IsNullOrEmpty(_activeKey) && !isDimmed) || _isHovered
                        ? RingThickness + 1.5f
                        : RingThickness;

                    using (var pen = new Pen(strokeColor, penWidth))
                    {
                        pen.StartCap = LineCap.Flat;
                        pen.EndCap = LineCap.Flat;
                        e.Graphics.DrawArc(pen, bounds, drawStart, drawSweep);
                    }

                    _arcHitRegions.Add((startAngle, sweep, slice));
                    startAngle += sweep;
                }
            }

            var totalText = total.ToString(CultureInfo.CurrentCulture);
            var captionText = total == 1 ? Loc.Get("Dash.DonutIssueOne") : Loc.Get("Dash.DonutIssueMany");
            int innerDiameter = Math.Max(24, (int)Math.Floor(diameter - RingThickness) - 6);
            int textWidth = Math.Max(16, bounds.Width - 8);
            const TextFormatFlags measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

            Size captionSize = TextRenderer.MeasureText(
                e.Graphics,
                captionText,
                UiTheme.SmallFont,
                new Size(textWidth, int.MaxValue),
                measureFlags);

            Font numberFont = UiTheme.MetricFont;
            Size numberSize = TextRenderer.MeasureText(
                e.Graphics,
                totalText,
                numberFont,
                new Size(textWidth, int.MaxValue),
                measureFlags);

            if (numberSize.Width > innerDiameter || numberSize.Height + captionSize.Height + 2 > innerDiameter)
            {
                numberFont = UiTheme.HeadingFont;
                numberSize = TextRenderer.MeasureText(
                    e.Graphics,
                    totalText,
                    numberFont,
                    new Size(textWidth, int.MaxValue),
                    measureFlags);
            }

            int blockHeight = numberSize.Height + 1 + captionSize.Height;
            int blockTop = bounds.Y + ((bounds.Height - blockHeight) / 2);
            var numberRect = new Rectangle(bounds.X + 4, blockTop, textWidth, numberSize.Height);
            var captionRect = new Rectangle(bounds.X + 4, numberRect.Bottom + 1, textWidth, captionSize.Height);

            TextRenderer.DrawText(
                e.Graphics,
                totalText,
                numberFont,
                numberRect,
                UiTheme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | measureFlags);

            TextRenderer.DrawText(
                e.Graphics,
                captionText,
                UiTheme.SmallFont,
                captionRect,
                UiTheme.Ink3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | measureFlags);
        }
    }

    internal sealed class DashboardBarRowControl : Control
    {
        private readonly string _label;
        private readonly int _count;
        private readonly int _denominator;
        private readonly int _barScaleMax;
        private readonly Color _barColor;
        private readonly Color _dotColor;
        private readonly bool _showDot;
        private readonly bool _isSelected;
        private bool _isHovered;

        public DashboardBarRowControl(
            string label,
            int count,
            int denominator,
            int barScaleMax,
            Color barColor,
            bool isSelected = false,
            bool showDot = false,
            Color? dotColor = null)
        {
            _label = label ?? string.Empty;
            _count = count;
            _denominator = Math.Max(0, denominator);
            _barScaleMax = Math.Max(1, barScaleMax);
            _barColor = barColor;
            _showDot = showDot;
            _dotColor = dotColor ?? barColor;
            _isSelected = isSelected;

            BackColor = UiTheme.Surface;
            Height = 33;
            Margin = new Padding(0, 0, 0, 3);
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 20 || ClientSize.Height < 16)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var cardRect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (_isSelected || _isHovered)
            {
                using (GraphicsPath bgPath = UiTheme.CreateRoundedRectangle(cardRect, 6))
                using (var bgBrush = new SolidBrush(_isSelected ? UiTheme.BrandSoft : UiTheme.SurfaceAlt))
                {
                    e.Graphics.FillPath(bgBrush, bgPath);
                    if (_isSelected)
                    {
                        using (var borderPen = new Pen(UiTheme.Brand, 1f))
                        {
                            e.Graphics.DrawPath(borderPen, bgPath);
                        }
                    }
                }
            }

            int padX = 6;
            int topY = 4;
            int pct = _denominator > 0 ? (int)Math.Round(100.0 * _count / _denominator) : 0;
            string rightText = string.Format(CultureInfo.CurrentCulture, "{0} ({1}%)", _count, pct);
            Size rightSize = TextRenderer.MeasureText(
                e.Graphics,
                rightText,
                UiTheme.SmallBoldFont,
                new Size(140, 18),
                TextFormatFlags.NoPadding);

            int textX = padX;
            if (_showDot)
            {
                using (var dotBrush = new SolidBrush(_dotColor))
                {
                    e.Graphics.FillEllipse(dotBrush, textX + 1, topY + 5, 8, 8);
                }

                textX += 14;
            }

            int labelWidth = Math.Max(20, ClientSize.Width - textX - rightSize.Width - padX - 10);
            TextRenderer.DrawText(
                e.Graphics,
                _label,
                _isSelected ? UiTheme.SmallBoldFont : UiTheme.SmallFont,
                new Rectangle(textX, topY, labelWidth, 18),
                _isSelected ? UiTheme.BrandDark : UiTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            TextRenderer.DrawText(
                e.Graphics,
                rightText,
                UiTheme.SmallBoldFont,
                new Rectangle(ClientSize.Width - rightSize.Width - padX - 4, topY, rightSize.Width + 4, 18),
                UiTheme.Ink2,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            var trackRect = new Rectangle(padX, 23, Math.Max(10, ClientSize.Width - (padX * 2)), 7);
            using (GraphicsPath trackPath = UiTheme.CreateRoundedRectangle(trackRect, 3))
            using (var trackBrush = new SolidBrush(UiTheme.NeutralSoft))
            {
                e.Graphics.FillPath(trackBrush, trackPath);
            }

            if (_count > 0)
            {
                int fillWidth = Math.Max(6, (int)Math.Round(trackRect.Width * ((double)_count / _barScaleMax)));
                fillWidth = Math.Min(trackRect.Width, fillWidth);
                var fillRect = new Rectangle(trackRect.X, trackRect.Y, fillWidth, trackRect.Height);
                using (GraphicsPath fillPath = UiTheme.CreateRoundedRectangle(fillRect, 3))
                using (var fillBrush = new SolidBrush(_barColor))
                {
                    e.Graphics.FillPath(fillBrush, fillPath);
                }
            }
        }
    }

    internal sealed class DashboardStackedRowControl : Control
    {
        private readonly string _title;
        private readonly string _rightSummary;
        private readonly string _badgeText;
        private readonly IList<StackedSegment> _segments;
        private readonly int _maxTotal;
        private readonly bool _isSelected;
        private bool _isHovered;

        public DashboardStackedRowControl(
            string title,
            string rightSummary,
            IList<StackedSegment> segments,
            int maxTotal,
            bool isSelected = false,
            string badgeText = null)
        {
            _title = title ?? string.Empty;
            _rightSummary = rightSummary ?? string.Empty;
            _segments = segments ?? Array.Empty<StackedSegment>();
            _maxTotal = Math.Max(1, maxTotal);
            _isSelected = isSelected;
            _badgeText = badgeText;

            BackColor = UiTheme.Surface;
            Height = 42;
            Margin = new Padding(0, 0, 0, 4);
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 24 || ClientSize.Height < 18)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var cardRect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (_isSelected || _isHovered)
            {
                using (GraphicsPath bgPath = UiTheme.CreateRoundedRectangle(cardRect, 6))
                using (var bgBrush = new SolidBrush(_isSelected ? UiTheme.BrandSoft : UiTheme.SurfaceAlt))
                {
                    e.Graphics.FillPath(bgBrush, bgPath);
                    if (_isSelected)
                    {
                        using (var borderPen = new Pen(UiTheme.Brand, 1f))
                        {
                            e.Graphics.DrawPath(borderPen, bgPath);
                        }
                    }
                }
            }

            int padX = 6;
            int topY = 4;
            Size rightSize = TextRenderer.MeasureText(
                e.Graphics,
                _rightSummary,
                UiTheme.SmallFont,
                new Size(260, 18),
                TextFormatFlags.NoPadding);

            int badgeWidth = 0;
            if (!string.IsNullOrEmpty(_badgeText))
            {
                Size measuredBadge = TextRenderer.MeasureText(
                    e.Graphics,
                    _badgeText,
                    UiTheme.MicroBoldFont,
                    new Size(120, 16),
                    TextFormatFlags.NoPadding);
                badgeWidth = measuredBadge.Width + 12;
            }

            int titleMaxWidth = Math.Max(24, ClientSize.Width - (padX * 2) - rightSize.Width - badgeWidth - 16);
            Size measuredTitle = TextRenderer.MeasureText(
                e.Graphics,
                _title,
                _isSelected ? UiTheme.SmallBoldFont : UiTheme.EmphasizedFont,
                new Size(titleMaxWidth, 18),
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(
                e.Graphics,
                _title,
                _isSelected ? UiTheme.SmallBoldFont : UiTheme.EmphasizedFont,
                new Rectangle(padX, topY, Math.Min(titleMaxWidth, measuredTitle.Width + 2), 18),
                _isSelected ? UiTheme.BrandDark : UiTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            if (!string.IsNullOrEmpty(_badgeText))
            {
                int bx = padX + Math.Min(titleMaxWidth, measuredTitle.Width) + 8;
                var badgeRect = new Rectangle(bx, topY + 1, badgeWidth, 16);
                UiTheme.DrawPill(e.Graphics, badgeRect, _badgeText, UiTheme.Warn, UiTheme.WarnSoft, UiTheme.MicroBoldFont);
            }

            TextRenderer.DrawText(
                e.Graphics,
                _rightSummary,
                UiTheme.SmallFont,
                new Rectangle(ClientSize.Width - rightSize.Width - padX - 4, topY, rightSize.Width + 4, 18),
                UiTheme.Ink2,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            var trackRect = new Rectangle(padX, 27, Math.Max(10, ClientSize.Width - (padX * 2)), 8);
            using (GraphicsPath trackPath = UiTheme.CreateRoundedRectangle(trackRect, 4))
            using (var trackBrush = new SolidBrush(UiTheme.NeutralSoft))
            {
                e.Graphics.FillPath(trackBrush, trackPath);
            }

            int total = _segments.Sum(s => Math.Max(0, s.Count));
            if (total <= 0)
            {
                return;
            }

            int occupiedWidth = Math.Max(8, (int)Math.Round(trackRect.Width * ((double)total / _maxTotal)));
            occupiedWidth = Math.Min(trackRect.Width, occupiedWidth);
            var barClipRect = new Rectangle(trackRect.X, trackRect.Y, occupiedWidth, trackRect.Height);

            using (GraphicsPath barClipPath = UiTheme.CreateRoundedRectangle(barClipRect, 4))
            {
                GraphicsState saved = e.Graphics.Save();
                e.Graphics.SetClip(barClipPath);

                int cursorX = barClipRect.X;
                int remaining = barClipRect.Width;
                var positive = _segments.Where(s => s.Count > 0).ToList();
                for (int i = 0; i < positive.Count; i++)
                {
                    StackedSegment seg = positive[i];
                    int segWidth = i == positive.Count - 1
                        ? remaining
                        : Math.Max(3, (int)Math.Round(barClipRect.Width * ((double)seg.Count / total)));
                    segWidth = Math.Min(remaining, segWidth);
                    using (var segBrush = new SolidBrush(seg.Color))
                    {
                        e.Graphics.FillRectangle(segBrush, cursorX, barClipRect.Y, segWidth, barClipRect.Height);
                    }

                    cursorX += segWidth;
                    remaining -= segWidth;
                    if (remaining <= 0)
                    {
                        break;
                    }
                }

                e.Graphics.Restore(saved);
            }
        }
    }

    internal sealed class DashboardQueueRowControl : Control
    {
        private readonly string _issueKey;
        private readonly string _title;
        private readonly string _subtitle;
        private readonly string _badgeText;
        private readonly Color _badgeFore;
        private readonly Color _badgeBack;
        private bool _isHovered;

        public DashboardQueueRowControl(
            string issueKey,
            string title,
            string subtitle,
            string badgeText,
            Color badgeFore,
            Color badgeBack)
        {
            _issueKey = issueKey ?? string.Empty;
            _title = title ?? string.Empty;
            _subtitle = subtitle ?? string.Empty;
            _badgeText = badgeText ?? string.Empty;
            _badgeFore = badgeFore;
            _badgeBack = badgeBack;

            BackColor = UiTheme.Surface;
            Height = 46;
            Margin = new Padding(0, 0, 0, 5);
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 30 || ClientSize.Height < 20)
            {
                return;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (GraphicsPath path = UiTheme.CreateRoundedRectangle(rect, 7))
            using (var bgBrush = new SolidBrush(_isHovered ? UiTheme.BrandSoft : UiTheme.SurfaceAlt))
            using (var borderPen = new Pen(_isHovered ? UiTheme.Brand : UiTheme.Line, 1f))
            {
                e.Graphics.FillPath(bgBrush, path);
                e.Graphics.DrawPath(borderPen, path);
            }

            int padX = 10;
            int badgeWidth = 0;
            if (!string.IsNullOrEmpty(_badgeText))
            {
                Size measured = TextRenderer.MeasureText(
                    e.Graphics,
                    _badgeText,
                    UiTheme.MicroBoldFont,
                    new Size(140, 20),
                    TextFormatFlags.NoPadding);
                badgeWidth = Math.Max(56, measured.Width + 14);
                var badgeRect = new Rectangle(
                    ClientSize.Width - padX - badgeWidth,
                    (ClientSize.Height - 20) / 2,
                    badgeWidth,
                    20);
                UiTheme.DrawPill(e.Graphics, badgeRect, _badgeText, _badgeFore, _badgeBack, UiTheme.MicroBoldFont);
            }

            int rightReserved = badgeWidth > 0 ? badgeWidth + padX + 10 : padX;
            Size keySize = TextRenderer.MeasureText(
                e.Graphics,
                _issueKey,
                UiTheme.SmallBoldFont,
                new Size(110, 18),
                TextFormatFlags.NoPadding);

            TextRenderer.DrawText(
                e.Graphics,
                _issueKey,
                UiTheme.SmallBoldFont,
                new Rectangle(padX, 6, keySize.Width + 4, 18),
                UiTheme.Brand,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            int titleX = padX + keySize.Width + 10;
            int titleWidth = Math.Max(24, ClientSize.Width - titleX - rightReserved);
            TextRenderer.DrawText(
                e.Graphics,
                _title,
                UiTheme.EmphasizedFont,
                new Rectangle(titleX, 5, titleWidth, 19),
                UiTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            int subWidth = Math.Max(24, ClientSize.Width - padX - rightReserved);
            TextRenderer.DrawText(
                e.Graphics,
                _subtitle,
                UiTheme.SmallFont,
                new Rectangle(padX, 24, subWidth, 17),
                UiTheme.Ink3,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }
}
