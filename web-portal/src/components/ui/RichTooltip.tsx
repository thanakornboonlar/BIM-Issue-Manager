"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { Lightbulb } from "lucide-react";

interface RichTooltipProps {
  title: string;
  description?: string;
  hint?: string;
  align?: "left" | "center" | "right";
  side?: "bottom" | "top";
  delayMs?: number;
  autoHideMs?: number;
  children: React.ReactNode;
  className?: string;
}

const ALIGN_CLASSES: Record<"left" | "center" | "right", string> = {
  left: "left-0",
  center: "left-1/2 -translate-x-1/2",
  right: "right-0",
};

const SIDE_CLASSES: Record<"bottom" | "top", string> = {
  bottom: "top-[calc(100%+7px)]",
  top: "bottom-[calc(100%+7px)]",
};

export function RichTooltip({
  title,
  description,
  hint,
  align = "left",
  side = "bottom",
  delayMs = 550,
  autoHideMs = 8000,
  children,
  className = "",
}: RichTooltipProps) {
  const [open, setOpen] = useState(false);
  const showTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const hideTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  const clearTimers = useCallback(() => {
    if (showTimerRef.current) {
      clearTimeout(showTimerRef.current);
      showTimerRef.current = null;
    }
    if (hideTimerRef.current) {
      clearTimeout(hideTimerRef.current);
      hideTimerRef.current = null;
    }
  }, []);

  const scheduleOpen = useCallback(() => {
    clearTimers();
    showTimerRef.current = setTimeout(() => {
      setOpen(true);
      if (autoHideMs > 0) {
        hideTimerRef.current = setTimeout(() => setOpen(false), autoHideMs);
      }
    }, Math.max(0, delayMs));
  }, [autoHideMs, clearTimers, delayMs]);

  const closeImmediately = useCallback(() => {
    clearTimers();
    setOpen(false);
  }, [clearTimers]);

  useEffect(() => clearTimers, [clearTimers]);

  return (
    <div
      className={`relative inline-flex ${className}`.trim()}
      onMouseEnter={scheduleOpen}
      onMouseLeave={closeImmediately}
      onMouseDown={closeImmediately}
      onFocus={scheduleOpen}
      onBlur={closeImmediately}
    >
      {children}
      {open && (
        <div
          role="tooltip"
          className={`pointer-events-none absolute ${SIDE_CLASSES[side]} z-50 w-64 rounded-lg border border-bim-lineStrong border-l-[3px] border-l-bim-brand bg-white/95 p-2.5 text-left shadow-xl backdrop-blur-md ${ALIGN_CLASSES[align]}`}
        >
          <div className="text-[11.5px] font-bold leading-snug text-bim-ink">{title}</div>
          {description && (
            <div className="mt-0.5 text-[10.5px] leading-snug text-bim-ink2">{description}</div>
          )}
          {hint && (
            <div className="mt-1.5 flex items-center gap-1 border-t border-dashed border-bim-line pt-1.5 text-[10px] font-bold text-bim-brandDark">
              <Lightbulb className="h-3 w-3 shrink-0" strokeWidth={2} />
              <span>{hint}</span>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
