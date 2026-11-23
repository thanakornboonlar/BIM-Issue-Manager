using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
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
        private TextFontInfo _labelFontInfo;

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

            var projected = new List<ProjectedIssuePin>(visiblePins.Count);
            const double screenMargin = 32.0;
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

                Color darkBorderColor = new Color(0.09, 0.11, 0.15);
                Color whiteColor = new Color(1.0, 1.0, 1.0);
                Color selectedRingColor = new Color(1.0, 0.85, 0.22);

                for (int i = 0; i < ordered.Count; i++)
                {
                    ProjectedIssuePin item = ordered[i];
                    bool isSelected = selectedId.HasValue && item.Pin.IssueId == selectedId.Value;
                    bool isHovered = hoveredId.HasValue && item.Pin.IssueId == hoveredId.Value;

                    double radius = isSelected ? 12.0 : (isHovered ? 11.0 : 9.0);
                    var center = new Point2D(item.ScreenX, item.ScreenY);

                    // Selection or hover halo
                    if (isSelected)
                    {
                        graphics.LineWidth(3.0);
                        graphics.Color(selectedRingColor, 0.96);
                        graphics.Circle(center, radius + 4.0, false);
                    }
                    else if (isHovered)
                    {
                        graphics.LineWidth(2.0);
                        graphics.Color(whiteColor, 0.9);
                        graphics.Circle(center, radius + 3.0, false);
                    }

                    // Status fill
                    graphics.Color(GetStatusColor(item.Pin.Status), 0.92);
                    graphics.Circle(center, radius, true);

                    // Crisp border outline
                    graphics.LineWidth(2.0);
                    graphics.Color(darkBorderColor, 0.95);
                    graphics.Circle(center, radius, false);

                    // Center pin dot
                    graphics.Color(whiteColor, 0.95);
                    graphics.Circle(center, isSelected ? 3.5 : 2.5, true);

                    // Issue number badge label
                    DrawPinLabel(graphics, item.Pin.BadgeText, center, (int)(radius + 6), whiteColor);
                }
            }
            else
            {
                IssuePinOverlayStore.SetProjectedPins(Array.Empty<ProjectedIssuePin>());
            }

            if (preview != null)
            {
                RenderPlacementPreview(view, graphics, preview);
            }

            graphics.LineWidth(1.0);
        }

        private void RenderPlacementPreview(
            View view,
            Graphics graphics,
            PinPlacementPreview preview)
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

            var center = new Point2D(projected.X, projected.Y);
            bool isNew = IssuePinOverlayStore.PlacementMode == PinPlacementMode.NewIssue;
            var ringColor = new Color(0.06, 0.65, 0.91);
            var dotColor = isNew ? new Color(0.94, 0.27, 0.27) : new Color(0.96, 0.62, 0.04);
            var whiteColor = new Color(1.0, 1.0, 1.0);

            graphics.LineWidth(1.5);
            graphics.Color(ringColor, 0.92);
            graphics.Line(new Point2D(center.X - 20.0, center.Y), new Point2D(center.X + 20.0, center.Y));
            graphics.Line(new Point2D(center.X, center.Y - 20.0), new Point2D(center.X, center.Y + 20.0));

            graphics.LineWidth(2.5);
            graphics.Color(ringColor, 0.96);
            graphics.Circle(center, 13.0, false);

            graphics.Color(dotColor, 0.96);
            graphics.Circle(center, 6.0, true);

            graphics.LineWidth(1.5);
            graphics.Color(whiteColor, 0.98);
            graphics.Circle(center, 6.0, false);

            string fallbackLabel = isNew ? "+ Pin" : "Move";
            string localizedLabel = isNew
                ? Loc.Text("+ Pin", "+ วางหมุด")
                : Loc.Text("Move", "ย้ายหมุด");
            DrawPinLabel(
                graphics,
                localizedLabel,
                center,
                18,
                whiteColor,
                fallbackLabel);
        }

        private void DrawPinLabel(
            Graphics graphics,
            string label,
            Point2D center,
            int offsetX,
            Color textColor,
            string fallbackLabel = null)
        {
            if (string.IsNullOrEmpty(label))
            {
                return;
            }

            try
            {
                if (_labelFontInfo == null)
                {
                    _labelFontInfo = new TextFontInfo("Segoe UI", 9, 700, false, false);
                }

                string renderLabel = label;
                if (!graphics.CanRenderText2D(_labelFontInfo, renderLabel))
                {
                    if (string.IsNullOrEmpty(fallbackLabel)
                        || !graphics.CanRenderText2D(_labelFontInfo, fallbackLabel))
                    {
                        return;
                    }

                    renderLabel = fallbackLabel;
                }

                graphics.Color(new Color(0.06, 0.08, 0.12), 0.92);
                graphics.Text2D(_labelFontInfo, renderLabel, center, offsetX + 1, 1);

                graphics.Color(textColor, 1.0);
                graphics.Text2D(_labelFontInfo, renderLabel, center, offsetX, 0);
            }
            catch
            {
                // Ignore if font rendering is unsupported in current graphics context.
            }
        }

        private static Color GetStatusColor(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return new Color(0.90, 0.24, 0.24);
                case IssueStatus.InProgress:
                    return new Color(0.93, 0.57, 0.14);
                case IssueStatus.Pending:
                    return new Color(0.15, 0.67, 0.36);
                case IssueStatus.InReview:
                    return new Color(0.86, 0.68, 0.08);
                case IssueStatus.Closed:
                default:
                    return new Color(0.44, 0.50, 0.58);
            }
        }
    }
}
