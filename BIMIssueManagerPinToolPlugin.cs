using System;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;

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
        public override Cursor GetCursor(View view, KeyModifiers modifier)
        {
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
            if (view == null || view.IsDisposed || !IssuePinOverlayStore.IsEnabled)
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
            if (button != 1 || view == null || view.IsDisposed || !IssuePinOverlayStore.IsEnabled)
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
    }
}
