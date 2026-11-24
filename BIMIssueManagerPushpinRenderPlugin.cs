using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerPushpinRender",
        "BIMI",
        DisplayName = "BIM Issue Manager 3D Pushpins",
        ToolTip = "Renders BIM issue pushpins over the 3D scene."
    )]
    public class BIMIssueManagerPushpinRenderPlugin : RenderPlugin
    {
        private const int HighResCircleSegments = 64;
        private const int ReticleCircleSegments = 40;

        private readonly Dictionary<int, TextFontInfo> _boldFontCache = new Dictionary<int, TextFontInfo>();

        public override void OverlayRender(View view, Graphics graphics)
        {
            try
            {
                OverlayRenderCore(view, graphics);
            }
            catch
            {
            }
        }

        private void OverlayRenderCore(View view, Graphics graphics)
        {
            if (view == null || view.IsDisposed || graphics == null || graphics.IsReadOnly)
            {
                return;
            }

            if (!IssuePinOverlayStore.IsEnabled)
            {
                IssuePinOverlayStore.SetProjectedPins(Array.Empty<ProjectedIssuePin>());
                return;
            }

            Document document = view.Document;
            if (document == null || document.IsClear || view.Width <= 0 || view.Height <= 0)
            {
                IssuePinOverlayStore.SetProjectedPins(Array.Empty<ProjectedIssuePin>());
                return;
            }

            PinPlacementPreview preview = IssuePinOverlayStore.GetPlacementPreviewSnapshot();
            IReadOnlyList<IssuePinEntry> visiblePins = IssuePinOverlayStore.GetVisiblePins(view);
            if (visiblePins.Count == 0 && preview == null)
            {
                IssuePinOverlayStore.SetProjectedPins(Array.Empty<ProjectedIssuePin>());
                return;
            }

            try
            {
                graphics.Blend(true);
            }
            catch
            {
            }

            AppSettings settings = Loc.GetCurrentSettings() ?? new AppSettings();
            double sizeMultiplier = settings.GetPinScaleMultiplier();
            double screenMargin = 64.0 * sizeMultiplier;

            var projected = new List<ProjectedIssuePin>(visiblePins.Count);
            for (int i = 0; i < visiblePins.Count; i++)
            {
                IssuePinEntry pin = visiblePins[i];
                ProjectionResult result;
                try
                {
                    result = view.ProjectPoint(pin.ToPoint3D(), true, true);
                }
                catch
                {
                    continue;
                }

                if (result == null ||
                    double.IsNaN(result.X) || double.IsInfinity(result.X) ||
                    double.IsNaN(result.Y) || double.IsInfinity(result.Y) ||
                    double.IsNaN(result.Depth) || double.IsInfinity(result.Depth))
                {
                    continue;
                }

                if (result.X < -screenMargin || result.X > view.Width + screenMargin ||
                    result.Y < -screenMargin || result.Y > view.Height + screenMargin)
                {
                    continue;
                }

                projected.Add(new ProjectedIssuePin(pin, result.X, result.Y, result.Depth));
            }

            if (projected.Count > 0)
            {
                List<ProjectedIssuePin> ordered = projected
                    .OrderByDescending(p => p.Depth)
                    .ToList();
                IssuePinOverlayStore.SetProjectedPins(ordered);

                Guid? selectedId = IssuePinOverlayStore.SelectedIssueId;
                Guid? hoveredId = IssuePinOverlayStore.HoveredIssueId;

                Color darkSlateColor = new Color(0.06, 0.09, 0.16);    // #0F172A
                Color stemCoreColor = new Color(0.12, 0.16, 0.23);     // #1E293B
                Color whiteColor = new Color(1.0, 1.0, 1.0);
                Color selectedGoldColor = new Color(0.98, 0.80, 0.08); // #FACC15
                Color brandBlueColor = new Color(0.06, 0.42, 0.74);    // #0F6CBD

                for (int i = 0; i < ordered.Count; i++)
                {
                    ProjectedIssuePin item = ordered[i];
                    bool isSelected = selectedId.HasValue && item.Pin.IssueId == selectedId.Value;
                    bool isHovered = hoveredId.HasValue && item.Pin.IssueId == hoveredId.Value;

                    DrawCustomizedPin(
                        graphics,
                        item.ScreenX,
                        item.ScreenY,
                        item.Pin.IssueNumber,
                        GetStatusColor(settings, item.Pin.Status),
                        settings.PinShapeStyle,
                        sizeMultiplier,
                        settings.PinLabelFormat,
                        settings.PinShowCrosshairReticle,
                        isSelected,
                        isHovered,
                        whiteColor,
                        darkSlateColor,
                        stemCoreColor,
                        selectedGoldColor,
                        brandBlueColor);
                }
            }
            else
            {
                IssuePinOverlayStore.SetProjectedPins(Array.Empty<ProjectedIssuePin>());
            }

            if (preview != null)
            {
                RenderPlacementPreview(view, graphics, preview, settings);
            }

            graphics.LineWidth(1.0);
        }

        private void DrawCustomizedPin(
            Graphics graphics,
            double anchorX,
            double anchorY,
            long issueNumber,
            Color statusColor,
            PushpinShapeStyle shape,
            double baseSizeMultiplier,
            PushpinLabelFormat labelFormat,
            bool showCrosshairReticle,
            bool isSelected,
            bool isHovered,
            Color whiteColor,
            Color darkSlateColor,
            Color stemCoreColor,
            Color selectedGoldColor,
            Color brandBlueColor)
        {
            double stateBoost = isSelected ? 1.15 : (isHovered ? 1.07 : 1.0);
            double s = baseSizeMultiplier * stateBoost;
            var anchor = new Point2D(anchorX, anchorY);
            string badgeLabel = AppSettings.FormatPinBadgeLabel(issueNumber, labelFormat);

            // 1. Target reticle + crosshair (+) or minimal precision dot at exact 3D coordinate
            if (showCrosshairReticle)
            {
                double reticleRadius = 5.4 * s;
                DrawSmoothRingOutline(graphics, anchor, reticleRadius, 2.2, whiteColor, 0.98, ReticleCircleSegments);
                DrawSmoothRingOutline(graphics, anchor, reticleRadius, 1.35, isSelected ? selectedGoldColor : statusColor, 0.98, ReticleCircleSegments);

                double tickInner = 5.6 * s;
                double tickOuter = 8.8 * s;
                DrawCrosshairTicks(graphics, anchorX, anchorY, tickInner, tickOuter, 2.2, whiteColor, 0.98);
                DrawCrosshairTicks(graphics, anchorX, anchorY, tickInner, tickOuter, 1.1, darkSlateColor, 0.98);

                DrawSmoothFilledCircle(graphics, anchor, 2.1 * s, statusColor, 1.0, 24);
            }
            else
            {
                DrawSmoothFilledCircle(graphics, anchor, 2.6 * s, whiteColor, 0.98, 20);
                DrawSmoothFilledCircle(graphics, anchor, 1.8 * s, statusColor, 1.0, 20);
            }

            // 2. Trimmed vertical leader stem (+Y is upward in Navisworks screen space)
            double headCenterY = anchorY + PushpinVectorGeometry.GetHeadCenterOffsetPixels(shape, s);
            var headCenter = new Point2D(anchorX, headCenterY);
            double headRadius = 11.6 * s;
            double bezelPadding = 2.1 * s;
            double bezelRadius = headRadius + bezelPadding;
            double pillExtra = PushpinVectorGeometry.GetPillExtraHalfWidthPixels(badgeLabel, s);

            double outerPadding = isSelected
                ? (4.8 * s)
                : (isHovered ? (3.8 * s) : bezelPadding);
            double bottomBoundaryOffset = PushpinVectorGeometry.GetHeadBottomBoundaryOffsetPixels(
                shape,
                headRadius,
                outerPadding);

            double stemStartY = anchorY + (showCrosshairReticle ? (5.6 * s) : (2.0 * s));
            double stemEndY = headCenterY - bottomBoundaryOffset;
            if (stemEndY > stemStartY)
            {
                var stemStart = new Point2D(anchorX, stemStartY);
                var stemEnd = new Point2D(anchorX, stemEndY);
                graphics.LineWidth(3.4);
                graphics.Color(whiteColor, 0.98);
                graphics.Line(stemStart, stemEnd);

                graphics.LineWidth(1.7);
                graphics.Color(stemCoreColor, 0.98);
                graphics.Line(stemStart, stemEnd);
            }

            // 3 & 4. Selection / Hover Ring + White Bezel + Status Head Body
            if (shape == PushpinShapeStyle.Lollipop)
            {
                if (isSelected)
                {
                    DrawSmoothRingOutline(graphics, headCenter, headRadius + (4.4 * s), 2.6, selectedGoldColor, 0.98, HighResCircleSegments);
                }
                else if (isHovered)
                {
                    DrawSmoothRingOutline(graphics, headCenter, headRadius + (3.4 * s), 2.1, brandBlueColor, 0.95, HighResCircleSegments);
                }
                else
                {
                    DrawSmoothRingOutline(graphics, headCenter, bezelRadius + 0.3, 1.0, darkSlateColor, 0.30, HighResCircleSegments);
                }

                DrawSmoothFilledCircle(graphics, headCenter, bezelRadius, whiteColor, 1.0, HighResCircleSegments);
                DrawSmoothFilledCircle(graphics, headCenter, headRadius, statusColor, 1.0, HighResCircleSegments);
            }
            else
            {
                if (isSelected)
                {
                    PushpinVec2D[] selPoly = PushpinVectorGeometry.BuildHeadPolygon(
                        shape, anchorX, headCenterY, headRadius + (4.4 * s), pillExtra, 48);
                    DrawSmoothPolygonOutline(graphics, selPoly, 2.6, selectedGoldColor, 0.98);
                }
                else if (isHovered)
                {
                    PushpinVec2D[] hovPoly = PushpinVectorGeometry.BuildHeadPolygon(
                        shape, anchorX, headCenterY, headRadius + (3.4 * s), pillExtra, 48);
                    DrawSmoothPolygonOutline(graphics, hovPoly, 2.1, brandBlueColor, 0.95);
                }
                else
                {
                    PushpinVec2D[] hairPoly = PushpinVectorGeometry.BuildHeadPolygon(
                        shape, anchorX, headCenterY, bezelRadius + 0.35, pillExtra, 48);
                    DrawSmoothPolygonOutline(graphics, hairPoly, 1.0, darkSlateColor, 0.30);
                }

                PushpinVec2D[] bezelPoly = PushpinVectorGeometry.BuildHeadPolygon(
                    shape, anchorX, headCenterY, bezelRadius, pillExtra, 48);
                DrawSmoothFilledPolygon(graphics, headCenter, bezelPoly, whiteColor, 1.0);

                PushpinVec2D[] bodyPoly = PushpinVectorGeometry.BuildHeadPolygon(
                    shape, anchorX, headCenterY, headRadius, pillExtra, 48);
                DrawSmoothFilledPolygon(graphics, headCenter, bodyPoly, statusColor, 1.0);
            }

            // 5. Centered issue label inside head
            if (!string.IsNullOrEmpty(badgeLabel))
            {
                double textY = shape == PushpinShapeStyle.Teardrop
                    ? (headCenterY + (headRadius * 0.08))
                    : headCenterY;
                DrawCenteredBadgeLabel(graphics, badgeLabel, new Point2D(anchorX, textY), baseSizeMultiplier, whiteColor);
            }
        }

        private static void DrawSmoothFilledPolygon(
            Graphics graphics,
            Point2D fanCenter,
            PushpinVec2D[] contour,
            Color color,
            double alpha)
        {
            if (contour == null || contour.Length < 3)
            {
                return;
            }

            graphics.Color(color, alpha);
            for (int i = 0; i < contour.Length; i++)
            {
                int next = (i + 1) % contour.Length;
                graphics.Triangle(
                    fanCenter,
                    new Point2D(contour[i].X, contour[i].Y),
                    new Point2D(contour[next].X, contour[next].Y),
                    true);
            }

            // Anti-aliased edge smoothing along polygon boundary
            DrawSmoothPolygonOutline(graphics, contour, 1.2, color, alpha * 0.65);
        }

        private static void DrawSmoothPolygonOutline(
            Graphics graphics,
            PushpinVec2D[] contour,
            double lineWidth,
            Color color,
            double alpha)
        {
            if (contour == null || contour.Length < 2)
            {
                return;
            }

            graphics.LineWidth(lineWidth + 1.3);
            graphics.Color(color, alpha * 0.25);
            for (int i = 0; i < contour.Length; i++)
            {
                int next = (i + 1) % contour.Length;
                graphics.Line(
                    new Point2D(contour[i].X, contour[i].Y),
                    new Point2D(contour[next].X, contour[next].Y));
            }

            graphics.LineWidth(lineWidth);
            graphics.Color(color, alpha);
            for (int i = 0; i < contour.Length; i++)
            {
                int next = (i + 1) % contour.Length;
                graphics.Line(
                    new Point2D(contour[i].X, contour[i].Y),
                    new Point2D(contour[next].X, contour[next].Y));
            }
        }

        private static void DrawSmoothFilledCircle(
            Graphics graphics,
            Point2D center,
            double radius,
            Color color,
            double alpha,
            int segments)
        {
            graphics.Color(color, alpha * 0.22);
            graphics.Ellipse(center, radius + 0.75, radius + 0.75, true, segments);

            graphics.Color(color, alpha * 0.55);
            graphics.Ellipse(center, radius + 0.35, radius + 0.35, true, segments);

            graphics.Color(color, alpha);
            graphics.Ellipse(center, radius, radius, true, segments);
        }

        private static void DrawSmoothRingOutline(
            Graphics graphics,
            Point2D center,
            double radius,
            double lineWidth,
            Color color,
            double alpha,
            int segments)
        {
            graphics.LineWidth(lineWidth + 1.4);
            graphics.Color(color, alpha * 0.26);
            graphics.Ellipse(center, radius, radius, false, segments);

            graphics.LineWidth(lineWidth);
            graphics.Color(color, alpha);
            graphics.Ellipse(center, radius, radius, false, segments);
        }

        private static void DrawCrosshairTicks(
            Graphics graphics,
            double cx,
            double cy,
            double innerOffset,
            double outerOffset,
            double lineWidth,
            Color color,
            double alpha)
        {
            graphics.LineWidth(lineWidth);
            graphics.Color(color, alpha);
            graphics.Line(new Point2D(cx - outerOffset, cy), new Point2D(cx - innerOffset, cy));
            graphics.Line(new Point2D(cx + innerOffset, cy), new Point2D(cx + outerOffset, cy));
            graphics.Line(new Point2D(cx, cy - outerOffset), new Point2D(cx, cy - innerOffset));
            graphics.Line(new Point2D(cx, cy + innerOffset), new Point2D(cx, cy + outerOffset));
        }

        private void RenderPlacementPreview(
            View view,
            Graphics graphics,
            PinPlacementPreview preview,
            AppSettings settings)
        {
            ProjectionResult projected;
            try
            {
                projected = view.ProjectPoint(preview.ToPoint3D(), true, true);
            }
            catch
            {
                return;
            }

            if (projected == null ||
                double.IsNaN(projected.X) || double.IsInfinity(projected.X) ||
                double.IsNaN(projected.Y) || double.IsInfinity(projected.Y))
            {
                return;
            }

            var anchor = new Point2D(projected.X, projected.Y);
            bool isNew = IssuePinOverlayStore.PlacementMode == PinPlacementMode.NewIssue;
            var ringColor = new Color(0.06, 0.42, 0.74); // Brand Blue #0F6CBD
            var dotColor = isNew
                ? GetStatusColor(settings, IssueStatus.Open)
                : GetStatusColor(settings, IssueStatus.InProgress);
            var whiteColor = new Color(1.0, 1.0, 1.0);
            var darkSlateColor = new Color(0.06, 0.09, 0.16);

            DrawCrosshairTicks(graphics, anchor.X, anchor.Y, 6.0, 16.0, 2.4, whiteColor, 0.96);
            DrawCrosshairTicks(graphics, anchor.X, anchor.Y, 6.0, 16.0, 1.4, ringColor, 0.98);

            graphics.LineWidth(2.4);
            graphics.Color(whiteColor, 0.98);
            graphics.Ellipse(anchor, 11.0, 11.0, false, ReticleCircleSegments);

            graphics.LineWidth(1.6);
            graphics.Color(ringColor, 0.98);
            graphics.Ellipse(anchor, 11.0, 11.0, false, ReticleCircleSegments);

            graphics.Color(whiteColor, 1.0);
            graphics.Ellipse(anchor, 5.5, 5.5, true, 32);

            graphics.Color(dotColor, 1.0);
            graphics.Ellipse(anchor, 4.0, 4.0, true, 32);

            string fallbackLabel = isNew ? "+ Pin" : "Move";
            string localizedLabel = isNew
                ? Loc.Text("+ Pin", "+ วางหมุด")
                : Loc.Text("Move", "ย้ายหมุด");
            DrawPlacementSideLabel(
                graphics,
                localizedLabel,
                anchor,
                16,
                whiteColor,
                darkSlateColor,
                fallbackLabel);
        }

        private TextFontInfo GetBoldFont(int pointSize)
        {
            int clamped = Math.Max(6, Math.Min(16, pointSize));
            if (!_boldFontCache.TryGetValue(clamped, out TextFontInfo cached) || cached == null)
            {
                cached = new TextFontInfo("Segoe UI", clamped, 700, false, false);
                _boldFontCache[clamped] = cached;
            }

            return cached;
        }

        private void DrawCenteredBadgeLabel(
            Graphics graphics,
            string renderLabel,
            Point2D headCenter,
            double sizeMultiplier,
            Color textColor)
        {
            if (string.IsNullOrEmpty(renderLabel))
            {
                return;
            }

            try
            {
                int basePt = renderLabel.Length <= 2
                    ? 9
                    : (renderLabel.Length == 3 ? 8 : 7);
                int scaledPt = (int)Math.Round(basePt * sizeMultiplier);
                TextFontInfo fontInfo = GetBoldFont(scaledPt);

                if (!graphics.CanRenderText2D(fontInfo, renderLabel))
                {
                    TextFontInfo fallback = GetBoldFont(9);
                    if (!graphics.CanRenderText2D(fallback, renderLabel))
                    {
                        return;
                    }

                    fontInfo = fallback;
                }

                int offsetX;
                int offsetY;
                try
                {
                    using (TextExtents2D extents = graphics.Text2DExtents(fontInfo, renderLabel))
                    {
                        if (extents?.Bounds != null && !extents.Bounds.IsEmpty && extents.Bounds.Center != null)
                        {
                            offsetX = (int)Math.Round(-extents.Bounds.Center.X);
                            offsetY = (int)Math.Round(-extents.Bounds.Center.Y);
                        }
                        else
                        {
                            EstimateCenteredTextOffsets(renderLabel, sizeMultiplier, out offsetX, out offsetY);
                        }
                    }
                }
                catch
                {
                    EstimateCenteredTextOffsets(renderLabel, sizeMultiplier, out offsetX, out offsetY);
                }

                graphics.Color(textColor, 1.0);
                graphics.Text2D(fontInfo, renderLabel, headCenter, offsetX, offsetY);
            }
            catch
            {
            }
        }

        private static void EstimateCenteredTextOffsets(
            string label,
            double sizeMultiplier,
            out int offsetX,
            out int offsetY)
        {
            int len = string.IsNullOrEmpty(label) ? 1 : label.Length;
            double charWidth = (len <= 2 ? 6.2 : (len == 3 ? 5.4 : 4.8)) * sizeMultiplier;
            double capHeight = (len <= 2 ? 9.0 : 8.0) * sizeMultiplier;
            offsetX = -(int)Math.Round(len * charWidth * 0.5);
            offsetY = -(int)Math.Round(capHeight * 0.5);
        }

        private void DrawPlacementSideLabel(
            Graphics graphics,
            string label,
            Point2D center,
            int offsetX,
            Color textColor,
            Color outlineColor,
            string fallbackLabel = null)
        {
            if (string.IsNullOrEmpty(label))
            {
                return;
            }

            try
            {
                TextFontInfo fontRegular = GetBoldFont(9);
                string renderLabel = label;
                if (!graphics.CanRenderText2D(fontRegular, renderLabel))
                {
                    if (string.IsNullOrEmpty(fallbackLabel)
                        || !graphics.CanRenderText2D(fontRegular, fallbackLabel))
                    {
                        return;
                    }

                    renderLabel = fallbackLabel;
                }

                graphics.Color(outlineColor, 0.92);
                graphics.Text2D(fontRegular, renderLabel, center, offsetX + 1, -3);

                graphics.Color(textColor, 1.0);
                graphics.Text2D(fontRegular, renderLabel, center, offsetX, -4);
            }
            catch
            {
            }
        }

        private static Color GetStatusColor(AppSettings settings, IssueStatus status)
        {
            if (settings != null)
            {
                settings.GetPinStatusRgbBytes(status, out byte r, out byte g, out byte b);
                return new Color(r / 255.0, g / 255.0, b / 255.0);
            }

            return new Color(100.0 / 255.0, 116.0 / 255.0, 139.0 / 255.0);
        }
    }
}
