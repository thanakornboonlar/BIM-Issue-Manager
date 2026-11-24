using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Shared GDI+ preview painter for SettingsForm's Clash Isolate Preview card
    /// and 3D Pushpins Live Preview &amp; Shape Selector cards (Navisworks &amp; Revit).
    /// </summary>
    internal static class PushpinPreviewPainter
    {
        public static void DrawClashIsolatePreview(
            Graphics g,
            Rectangle bounds,
            Color sideAColor,
            Color sideBColor,
            ClashIsolateMode isolateMode,
            int dimPercent,
            string othersCaption)
        {
            if (g == null || bounds.Width <= 10 || bounds.Height <= 10)
            {
                return;
            }

            var prevSmooth = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var bg = new SolidBrush(Color.FromArgb(0xF8, 0xFA, 0xFC)))
                {
                    g.FillRectangle(bg, bounds);
                }

                int w = bounds.Width;
                int h = bounds.Height;

                if (isolateMode == ClashIsolateMode.DimOthers)
                {
                    int clampedPct = AppSettings.ClampDimTransparencyPercent(dimPercent);
                    int alpha = Math.Max(14, Math.Min(230, (int)Math.Round(255.0 * (1.0 - (clampedPct / 100.0)))));
                    using (var ctxFill = new SolidBrush(Color.FromArgb(alpha, 0x94, 0xA3, 0xB8)))
                    using (var ctxPen = new Pen(Color.FromArgb(alpha, 0x64, 0x74, 0x8B), 1f))
                    {
                        var colLeft = new Rectangle(bounds.X + 36, bounds.Y + 12, 26, Math.Max(16, h - 24));
                        var colRight = new Rectangle(bounds.Right - 80, bounds.Y + 12, 26, Math.Max(16, h - 24));
                        var slab = new Rectangle(bounds.X + 24, bounds.Bottom - 26, Math.Max(40, w - 48), 14);
                        g.FillRectangle(ctxFill, colLeft);
                        g.DrawRectangle(ctxPen, colLeft);
                        g.FillRectangle(ctxFill, colRight);
                        g.DrawRectangle(ctxPen, colRight);
                        g.FillRectangle(ctxFill, slab);
                        g.DrawRectangle(ctxPen, slab);
                    }
                }

                int beamX = bounds.X + (int)(w * 0.44f);
                var sideBRect = new Rectangle(beamX, bounds.Y + 14, 46, Math.Max(20, h - 28));
                using (var bFill = new SolidBrush(sideBColor))
                using (var bPen = new Pen(Color.FromArgb(120, 15, 23, 42), 1.2f))
                {
                    g.FillRectangle(bFill, sideBRect);
                    g.DrawRectangle(bPen, sideBRect);
                }

                int pipeY = bounds.Y + (int)(h * 0.42f);
                var sideARect = new Rectangle(bounds.X + 96, pipeY, Math.Max(60, w - 192), 20);
                using (var aFill = new SolidBrush(sideAColor))
                using (var aPen = new Pen(Color.FromArgb(120, 15, 23, 42), 1.2f))
                {
                    g.FillRectangle(aFill, sideARect);
                    g.DrawRectangle(aPen, sideARect);
                }

                var clashZone = new Rectangle(beamX - 3, pipeY - 3, 52, 26);
                using (var clashPen = new Pen(Color.FromArgb(0xFA, 0xCC, 0x15), 2f))
                {
                    clashPen.DashStyle = DashStyle.Dash;
                    g.DrawRectangle(clashPen, clashZone);
                }

                TextRenderer.DrawText(
                    g,
                    "Side A (Item 1)",
                    UiTheme.MicroBoldFont,
                    new Point(sideARect.X + 4, Math.Max(bounds.Y + 2, pipeY - 16)),
                    UiTheme.Ink);
                TextRenderer.DrawText(
                    g,
                    "Side B (Item 2)",
                    UiTheme.MicroBoldFont,
                    new Point(sideBRect.Right + 8, bounds.Y + 16),
                    UiTheme.Ink);

                if (!string.IsNullOrEmpty(othersCaption))
                {
                    var rightRect = new Rectangle(bounds.X + 8, bounds.Bottom - 44, w - 18, 16);
                    TextRenderer.DrawText(
                        g,
                        othersCaption,
                        UiTheme.SmallFont,
                        rightRect,
                        UiTheme.Ink2,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                using (var border = new Pen(UiTheme.LineStrong, 1f))
                {
                    g.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
            }
        }

        public static void DrawScenePreview(
            Graphics g,
            Rectangle bounds,
            PushpinShapeStyle shape,
            PushpinSizePreset sizePreset,
            PushpinLabelFormat labelFormat,
            bool showCrosshair,
            bool billboardCamera,
            bool heroSelected,
            IssueStatus heroStatus,
            Color openColor,
            Color inProgColor,
            Color inRevColor,
            Color pendingColor,
            Color closedColor,
            bool isRevitHost)
        {
            if (g == null || bounds.Width <= 10 || bounds.Height <= 10)
            {
                return;
            }

            var prevSmooth = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                int w = bounds.Width;
                int h = bounds.Height;

                if (isRevitHost)
                {
                    using (var bg = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(bg, bounds);
                    }

                    var slabRect = new Rectangle(bounds.X + 16, bounds.Y + (int)(h * 0.67f), Math.Max(20, w - 32), 16);
                    var colRect = new Rectangle(bounds.X + (int)(w * 0.45f), bounds.Y + 22, 22, Math.Max(24, h - 38));
                    using (var slabFill = new SolidBrush(Color.FromArgb(0xE2, 0xE8, 0xF0)))
                    using (var colFill = new SolidBrush(Color.FromArgb(0x02, 0x84, 0xC7)))
                    using (var linePen = new Pen(UiTheme.Ink, 1f))
                    {
                        g.FillRectangle(slabFill, slabRect);
                        g.DrawRectangle(linePen, slabRect);
                        g.FillRectangle(colFill, colRect);
                        g.DrawRectangle(linePen, colRect);
                    }
                }
                else
                {
                    using (var sky = new LinearGradientBrush(
                        bounds,
                        Color.FromArgb(0xE2, 0xEC, 0xF7),
                        Color.FromArgb(0xF8, 0xFA, 0xFC),
                        LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(sky, bounds);
                    }

                    var slabRect = new Rectangle(bounds.X + 14, bounds.Y + (int)(h * 0.67f), Math.Max(20, w - 28), 16);
                    var pipeRect = new Rectangle(bounds.X + 14, bounds.Y + (int)(h * 0.36f), Math.Max(20, w - 28), 10);
                    var colRect = new Rectangle(bounds.X + (int)(w * 0.45f), bounds.Y + 22, 22, Math.Max(24, h - 38));
                    using (var slabFill = new SolidBrush(Color.FromArgb(0xCB, 0xD5, 0xE1)))
                    using (var pipeFill = new SolidBrush(Color.FromArgb(0x86, 0xEF, 0xAC)))
                    using (var pipePen = new Pen(Color.FromArgb(0x15, 0x80, 0x3D), 1f))
                    using (var colFill = new SolidBrush(Color.FromArgb(0x02, 0x84, 0xC7)))
                    {
                        g.FillRectangle(slabFill, slabRect);
                        g.FillRectangle(pipeFill, pipeRect);
                        g.DrawRectangle(pipePen, pipeRect);
                        g.FillRectangle(colFill, colRect);
                    }
                }

                float sizeMult = sizePreset == PushpinSizePreset.Large
                    ? 1.40f
                    : (sizePreset == PushpinSizePreset.Medium ? 1.20f : 1.00f);
                float tiltX = billboardCamera ? 1.0f : 0.74f;

                Color ResolveColor(IssueStatus st)
                {
                    switch (st)
                    {
                        case IssueStatus.Open: return openColor;
                        case IssueStatus.InProgress: return inProgColor;
                        case IssueStatus.InReview: return inRevColor;
                        case IssueStatus.Pending: return pendingColor;
                        default: return closedColor;
                    }
                }

                // Secondary background pins
                DrawPinGdi(
                    g,
                    bounds.X + (w * 0.22f),
                    bounds.Y + (h * 0.64f),
                    shape,
                    ResolveColor(IssueStatus.InProgress),
                    AppSettings.FormatPinBadgeLabel(2, labelFormat),
                    sizeMult * 0.88f,
                    isSelected: false,
                    showCrosshair: showCrosshair,
                    tiltScaleX: tiltX);

                DrawPinGdi(
                    g,
                    bounds.X + (w * 0.78f),
                    bounds.Y + (h * 0.60f),
                    shape,
                    ResolveColor(IssueStatus.Pending),
                    AppSettings.FormatPinBadgeLabel(3, labelFormat),
                    sizeMult * 0.88f,
                    isSelected: false,
                    showCrosshair: showCrosshair,
                    tiltScaleX: tiltX);

                // Center hero pin
                DrawPinGdi(
                    g,
                    bounds.X + (w * 0.50f),
                    bounds.Y + (h * 0.74f),
                    shape,
                    ResolveColor(heroStatus),
                    AppSettings.FormatPinBadgeLabel(1, labelFormat),
                    sizeMult * 1.06f,
                    isSelected: heroSelected,
                    showCrosshair: showCrosshair,
                    tiltScaleX: tiltX);

                string hostHeader = (isRevitHost ? "Revit 2026" : "Navisworks 2027")
                    + " · "
                    + (billboardCamera ? "Billboard ON" : "World-Z");
                TextRenderer.DrawText(
                    g,
                    hostHeader,
                    UiTheme.MicroBoldFont,
                    new Point(bounds.X + 6, bounds.Y + 5),
                    UiTheme.Ink2);

                using (var border = new Pen(UiTheme.LineStrong, 1f))
                {
                    g.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
            }
        }

        public static void DrawPinGdi(
            Graphics g,
            float anchorX,
            float anchorY,
            PushpinShapeStyle shape,
            Color statusColor,
            string badgeLabel,
            float scale,
            bool isSelected,
            bool showCrosshair,
            float tiltScaleX = 1.0f)
        {
            if (g == null)
            {
                return;
            }

            float s = scale * (isSelected ? 1.15f : 1.0f);
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(anchorX, anchorY);
                if (Math.Abs(tiltScaleX - 1.0f) > 0.01f)
                {
                    g.ScaleTransform(Math.Max(0.25f, tiltScaleX), 1.0f);
                }

                Color goldColor = Color.FromArgb(0xFA, 0xCC, 0x15);
                Color slateColor = Color.FromArgb(0x0F, 0x17, 0x2A);
                Color stemCore = Color.FromArgb(0x1E, 0x29, 0x3B);

                // 1. Anchor Reticle or minimal precision dot
                if (showCrosshair)
                {
                    float rR = 5.0f * s;
                    float tIn = 5.2f * s;
                    float tOut = 8.4f * s;

                    using (var whitePen = new Pen(Color.White, 2.2f))
                    using (var darkPen = new Pen(slateColor, 1.1f))
                    {
                        g.DrawLine(whitePen, -tOut, 0, -tIn, 0);
                        g.DrawLine(whitePen, tIn, 0, tOut, 0);
                        g.DrawLine(whitePen, 0, -tOut, 0, -tIn);
                        g.DrawLine(whitePen, 0, tIn, 0, tOut);

                        g.DrawLine(darkPen, -tOut, 0, -tIn, 0);
                        g.DrawLine(darkPen, tIn, 0, tOut, 0);
                        g.DrawLine(darkPen, 0, -tOut, 0, -tIn);
                        g.DrawLine(darkPen, 0, tIn, 0, tOut);
                    }

                    using (var ringWhite = new Pen(Color.White, 2.1f))
                    using (var ringCol = new Pen(isSelected ? goldColor : statusColor, 1.3f))
                    {
                        g.DrawEllipse(ringWhite, -rR, -rR, rR * 2f, rR * 2f);
                        g.DrawEllipse(ringCol, -rR, -rR, rR * 2f, rR * 2f);
                    }

                    float dotR = 2.0f * s;
                    using (var dotBrush = new SolidBrush(statusColor))
                    {
                        g.FillEllipse(dotBrush, -dotR, -dotR, dotR * 2f, dotR * 2f);
                    }
                }
                else
                {
                    float wDot = 2.3f * s;
                    float cDot = 1.6f * s;
                    using (var wb = new SolidBrush(Color.White))
                    using (var cb = new SolidBrush(statusColor))
                    {
                        g.FillEllipse(wb, -wDot, -wDot, wDot * 2f, wDot * 2f);
                        g.FillEllipse(cb, -cDot, -cDot, cDot * 2f, cDot * 2f);
                    }
                }

                // 2. Trimmed Stem
                float hr = 11.2f * s;
                float bez = 2.1f * s;
                float headY = -(shape == PushpinShapeStyle.Teardrop ? 21.0f : 26.5f) * s;
                float pillExtra = (!string.IsNullOrEmpty(badgeLabel) && badgeLabel.Length >= 4) ? (8.5f * s) : 0f;
                float outerPad = isSelected ? (bez + (2.3f * s)) : bez;
                float bottomOff = shape == PushpinShapeStyle.Teardrop
                    ? (hr + outerPad) * 1.40f
                    : (shape == PushpinShapeStyle.Pill ? (hr * 0.86f) + outerPad : hr + outerPad);

                float stemStart = showCrosshair ? (-5.2f * s) : (-1.8f * s);
                float stemEnd = headY + bottomOff;
                if (stemEnd < stemStart)
                {
                    using (var wStem = new Pen(Color.White, 3.2f))
                    using (var cStem = new Pen(stemCore, 1.6f))
                    {
                        g.DrawLine(wStem, 0, stemStart, 0, stemEnd);
                        g.DrawLine(cStem, 0, stemStart, 0, stemEnd);
                    }
                }

                // 3. Selection Ring or Subtle Hairline
                if (isSelected)
                {
                    using (var selPath = CreatePinHeadPath(shape, 0f, headY, hr + bez + (2.1f * s), pillExtra))
                    using (var goldPen = new Pen(goldColor, 2.5f))
                    {
                        g.DrawPath(goldPen, selPath);
                    }
                }
                else
                {
                    using (var hairPath = CreatePinHeadPath(shape, 0f, headY, hr + bez + 0.5f, pillExtra))
                    using (var hairPen = new Pen(Color.FromArgb(72, 15, 23, 42), 1.0f))
                    {
                        g.DrawPath(hairPen, hairPath);
                    }
                }

                // 4. White Bezel + Status Body
                using (var bezelPath = CreatePinHeadPath(shape, 0f, headY, hr + bez, pillExtra))
                using (var bodyPath = CreatePinHeadPath(shape, 0f, headY, hr, pillExtra))
                using (var whiteBrush = new SolidBrush(Color.White))
                using (var statusBrush = new SolidBrush(statusColor))
                {
                    g.FillPath(whiteBrush, bezelPath);
                    g.FillPath(statusBrush, bodyPath);
                }

                // 5. Centered Badge Text
                if (!string.IsNullOrEmpty(badgeLabel))
                {
                    float fontPt = Math.Max(6.0f, (badgeLabel.Length >= 4 ? 6.6f : 7.8f) * s);
                    float textCenterY = shape == PushpinShapeStyle.Teardrop ? (headY - (hr * 0.08f)) : headY;
                    using (var font = new Font("Segoe UI", fontPt, FontStyle.Bold))
                    using (var sf = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center,
                        FormatFlags = StringFormatFlags.NoWrap
                    })
                    {
                        g.DrawString(badgeLabel, font, Brushes.White, new PointF(0f, textCenterY + 0.4f), sf);
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static GraphicsPath CreatePinHeadPath(
            PushpinShapeStyle shape,
            float cx,
            float cy,
            float r,
            float pillExtra)
        {
            var path = new GraphicsPath();
            float safeR = Math.Max(2f, r);

            switch (shape)
            {
                case PushpinShapeStyle.Hexagon:
                {
                    var pts = new PointF[6];
                    float rx = safeR * 1.08f;
                    for (int i = 0; i < 6; i++)
                    {
                        double ang = (-Math.PI / 2.0) + (i * Math.PI / 3.0);
                        pts[i] = new PointF(
                            cx + (float)(Math.Cos(ang) * rx),
                            cy + (float)(Math.Sin(ang) * rx));
                    }

                    path.AddPolygon(pts);
                    break;
                }
                case PushpinShapeStyle.Teardrop:
                {
                    // Smooth 32-point teardrop contour with circular crown and pointed tip
                    const int arcSteps = 22;
                    var pts = new PointF[arcSteps + 3];
                    float topCy = cy - (safeR * 0.08f);
                    float topR = safeR * 0.96f;
                    double startAng = Math.PI * 0.80;
                    double endAng = Math.PI * 2.20;
                    for (int i = 0; i <= arcSteps; i++)
                    {
                        double t = (double)i / arcSteps;
                        double a = startAng + ((endAng - startAng) * t);
                        pts[i] = new PointF(
                            cx + (float)(Math.Cos(a) * topR),
                            topCy + (float)(Math.Sin(a) * topR));
                    }

                    pts[arcSteps + 1] = new PointF(cx + (topR * 0.34f), cy + (safeR * 0.92f));
                    pts[arcSteps + 2] = new PointF(cx, cy + (safeR * 1.46f));
                    var fullPts = new PointF[arcSteps + 4];
                    Array.Copy(pts, fullPts, pts.Length);
                    fullPts[arcSteps + 3] = new PointF(cx - (topR * 0.34f), cy + (safeR * 0.92f));
                    path.AddPolygon(fullPts);
                    break;
                }
                case PushpinShapeStyle.Pill:
                {
                    float hw = Math.Max(safeR * 1.38f, (safeR * 1.08f) + pillExtra);
                    float hh = Math.Max(2f, safeR * 0.86f);
                    float d = hh * 2f;
                    path.AddArc(cx - hw, cy - hh, d, d, 90f, 180f);
                    path.AddArc(cx + hw - d, cy - hh, d, d, 270f, 180f);
                    path.CloseFigure();
                    break;
                }
                default:
                {
                    path.AddEllipse(cx - safeR, cy - safeR, safeR * 2f, safeR * 2f);
                    break;
                }
            }

            return path;
        }
    }
}
