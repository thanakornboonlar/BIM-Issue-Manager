export interface TooltipRect {
  top: number;
  bottom: number;
  left: number;
  right: number;
  width: number;
  height: number;
}

export interface TooltipSize {
  width: number;
  height: number;
}

export interface TooltipViewport {
  width: number;
  height: number;
}

export interface TooltipPositionOptions {
  align?: "left" | "center" | "right";
  side?: "bottom" | "top";
  gap?: number;
  margin?: number;
}

export interface TooltipComputedPosition {
  top: number;
  left: number;
  resolvedSide: "bottom" | "top";
}

function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(value, Math.max(min, max)));
}

/**
 * Computes fixed viewport coordinates for a portaled tooltip, flipping vertically
 * and clamping horizontally to avoid clipping inside scroll containers or viewport edges.
 */
export function computeTooltipPosition(
  trigger: TooltipRect,
  tooltip: TooltipSize,
  viewport: TooltipViewport,
  options: TooltipPositionOptions = {}
): TooltipComputedPosition {
  const align = options.align ?? "left";
  const side = options.side ?? "bottom";
  const gap = options.gap ?? 7;
  const margin = options.margin ?? 8;

  const bottomTop = trigger.bottom + gap;
  const topTop = trigger.top - gap - tooltip.height;
  const maxTop = viewport.height - tooltip.height - margin;

  let resolvedSide: "bottom" | "top" = side;
  let top: number;

  if (side === "bottom") {
    if (bottomTop + tooltip.height <= viewport.height - margin) {
      top = bottomTop;
    } else if (topTop >= margin) {
      resolvedSide = "top";
      top = topTop;
    } else {
      top = clamp(bottomTop, margin, maxTop);
    }
  } else {
    if (topTop >= margin) {
      top = topTop;
    } else if (bottomTop + tooltip.height <= viewport.height - margin) {
      resolvedSide = "bottom";
      top = bottomTop;
    } else {
      top = clamp(topTop, margin, maxTop);
    }
  }

  let rawLeft: number;
  if (align === "center") {
    rawLeft = trigger.left + (trigger.width - tooltip.width) / 2;
  } else if (align === "right") {
    rawLeft = trigger.right - tooltip.width;
  } else {
    rawLeft = trigger.left;
  }

  const left = clamp(rawLeft, margin, viewport.width - tooltip.width - margin);
  return { top, left, resolvedSide };
}
