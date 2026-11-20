using System;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerPinTool",
        "BIMI",
        DisplayName = "BIM Issue Pin Picker",
        ToolTip = "Hover over or click a 3D issue pushpin to select it in BIM Issue Manager."
    )]
    public class BIMIssueManagerPinToolPlugin : ToolPlugin
    {
        private int _lastMoveTick;
        private int _lastMoveX = int.MinValue;
        private int _lastMoveY = int.MinValue;

        public override Cursor GetCursor(View view, KeyModifiers modifier)
        {
            if (IssuePinOverlayStore.IsPlacingPin)
            {
                return Cursor.Focus;
            }

            if (IssuePinOverlayStore.HoveredIssueId.HasValue)
            {
                return Cursor.HyperHand;
            }

            return base.GetCursor(view, modifier);
        }

        public override bool MouseMove(
            View view,
            KeyModifiers modifiers,
            int x,
            int y,
            double timeOffset)
        {
            if (view == null || view.IsDisposed)
            {
                return false;
            }

            if (IssuePinOverlayStore.IsPlacingPin)
            {
                int now = Environment.TickCount;
                int dx = Math.Abs(x - _lastMoveX);
                int dy = Math.Abs(y - _lastMoveY);
                if (dx < 2 && dy < 2)
                {
                    return false;
                }

                if (unchecked(now - _lastMoveTick) < 28)
                {
                    return false;
                }

                _lastMoveTick = now;
                _lastMoveX = x;
                _lastMoveY = y;

                TryPickSurfacePoint(view, x, y, out double? px, out double? py, out double? pz, out string elementName);
                IssuePinOverlayStore.SetPlacementPreview(px, py, pz, elementName);
                view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
                return false;
            }

            if (!IssuePinOverlayStore.IsEnabled)
            {
                return false;
            }

            Guid? hoveredId = IssuePinOverlayStore.TryHitTest(
                view,
                x,
                y,
                IssuePinOverlayStore.DefaultPinHitRadiusPixels,
                out IssuePinEntry hitPin)
                ? hitPin.IssueId
                : (Guid?)null;

            if (IssuePinOverlayStore.HoveredIssueId != hoveredId)
            {
                IssuePinOverlayStore.HoveredIssueId = hoveredId;
                view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
            }

            return false;
        }

        public override bool MouseLeave(View view, double timeOffset)
        {
            if (IssuePinOverlayStore.IsPlacingPin)
            {
                IssuePinOverlayStore.SetPlacementPreview(null, null, null, null);
                if (view != null && !view.IsDisposed)
                {
                    view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
                }

                return false;
            }

            if (IssuePinOverlayStore.HoveredIssueId.HasValue)
            {
                IssuePinOverlayStore.HoveredIssueId = null;
                if (view != null && !view.IsDisposed)
                {
                    view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
                }
            }

            return false;
        }

        public override TooltipResult GetTooltip(View view, int x, int y)
        {
            if (view != null && !view.IsDisposed && IssuePinOverlayStore.IsPlacingPin)
            {
                PinPlacementPreview preview = IssuePinOverlayStore.GetPlacementPreviewSnapshot();
                string label = preview != null && !string.IsNullOrWhiteSpace(preview.ElementName)
                    ? Loc.TextFormat(
                        "Click to place pin on: {0}",
                        "คลิกเพื่อวางหมุดบน: {0}",
                        preview.ElementName)
                    : Loc.Text(
                        "Move onto a model surface and click to place pin (Esc to cancel)",
                        "เลื่อนเมาส์ไปบนผิวชิ้นงานแล้วคลิกเพื่อวางหมุด (กด Esc เพื่อยกเลิก)");
                return new TooltipResult
                {
                    Id = 900001UL,
                    DisplayName = label
                };
            }

            if (view != null &&
                !view.IsDisposed &&
                IssuePinOverlayStore.IsEnabled &&
                IssuePinOverlayStore.TryHitTest(
                    view,
                    x,
                    y,
                    IssuePinOverlayStore.DefaultPinHitRadiusPixels,
                    out IssuePinEntry hitPin))
            {
                return new TooltipResult
                {
                    Id = (ulong)Math.Max(1, hitPin.IssueNumber),
                    DisplayName = hitPin.TooltipText
                };
            }

            return base.GetTooltip(view, x, y);
        }

        public override bool MouseDown(
            View view,
            KeyModifiers modifiers,
            ushort button,
            int x,
            int y,
            double timeOffset)
        {
            if (view == null || view.IsDisposed)
            {
                return false;
            }

            if (IssuePinOverlayStore.IsPlacingPin)
            {
                if (button == 3)
                {
                    IssuePinOverlayStore.CancelPinPlacement(view.Document);
                    BIMIssueManagerDockPanePlugin.NotifyPinPlacementCancelled();
                    return true;
                }

                if (button != 1)
                {
                    // Allow middle-button orbit/pan while placing pin.
                    return false;
                }

                if (!TryPickSurfacePoint(
                    view,
                    x,
                    y,
                    out double? px,
                    out double? py,
                    out double? pz,
                    out string elementName,
                    out ModelItem hitItem)
                    || !px.HasValue
                    || !py.HasValue
                    || !pz.HasValue)
                {
                    BIMIssueManagerDockPanePlugin.NotifyPinPlacementMissed();
                    return true;
                }

                IssueElementRef pickedRef = NavisworksSpatialExtractor.ExtractFromModelItem(hitItem, "Primary");
                PinPlacementResult result = IssuePinOverlayStore.CompletePinPlacement(
                    view.Document,
                    px.Value,
                    py.Value,
                    pz.Value,
                    elementName,
                    pickedRef != null ? new[] { pickedRef } : null);
                if (result != null)
                {
                    BIMIssueManagerDockPanePlugin.CompletePinPlacement(result);
                }

                return true;
            }

            if (button != 1 || !IssuePinOverlayStore.IsEnabled)
            {
                return false;
            }

            if (!IssuePinOverlayStore.TryHitTest(
                view,
                x,
                y,
                IssuePinOverlayStore.DefaultPinHitRadiusPixels,
                out IssuePinEntry hitPin))
            {
                return false;
            }

            IssuePinOverlayStore.SelectedIssueId = hitPin.IssueId;
            view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
            BIMIssueManagerDockPanePlugin.SelectIssueFromPin(hitPin.IssueId);
            return true;
        }

        public override bool KeyDown(
            View view,
            KeyModifiers modifier,
            ushort key,
            double timeOffset)
        {
            if (key == 27 && IssuePinOverlayStore.IsPlacingPin)
            {
                IssuePinOverlayStore.CancelPinPlacement(view?.Document);
                BIMIssueManagerDockPanePlugin.NotifyPinPlacementCancelled();
                return true;
            }

            // Exit Pin Picker on Escape back to Navisworks Select tool.
            if (key == 27 && view?.Document?.Tool != null)
            {
                IssuePinOverlayStore.HoveredIssueId = null;
                view.Document.Tool.Set(Tool.Select);
                view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
                return true;
            }

            return base.KeyDown(view, modifier, key, timeOffset);
        }

        private static bool TryPickSurfacePoint(
            View view,
            int x,
            int y,
            out double? px,
            out double? py,
            out double? pz,
            out string elementName)
        {
            return TryPickSurfacePoint(view, x, y, out px, out py, out pz, out elementName, out _);
        }

        private static bool TryPickSurfacePoint(
            View view,
            int x,
            int y,
            out double? px,
            out double? py,
            out double? pz,
            out string elementName,
            out ModelItem hitItem)
        {
            px = null;
            py = null;
            pz = null;
            elementName = null;
            hitItem = null;

            if (view == null || view.IsDisposed)
            {
                return false;
            }

            try
            {
                PickItemResult pick = view.PickItemFromPoint(x, y);
                if (pick?.Point == null || !IssuePinOverlayStore.IsFinitePoint(pick.Point))
                {
                    return false;
                }

                px = pick.Point.X;
                py = pick.Point.Y;
                pz = pick.Point.Z;
                hitItem = pick.ModelItem;

                string rawName = pick.ModelItem?.DisplayName;
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    rawName = pick.ModelItem?.ClassDisplayName;
                }

                if (!string.IsNullOrWhiteSpace(rawName))
                {
                    elementName = rawName.Trim();
                    if (elementName.Length > 64)
                    {
                        elementName = elementName.Substring(0, 64);
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
