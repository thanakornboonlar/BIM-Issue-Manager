"use client";

import React, { useCallback, useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Lightbulb } from "lucide-react";
import { computeTooltipPosition } from "@/lib/tooltip-position";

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
  layout?: "inline" | "contents";
}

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
  layout = "inline",
}: RichTooltipProps) {
  const [open, setOpen] = useState(false);
  const [coords, setCoords] = useState<{ top: number; left: number } | null>(null);
  const triggerRef = useRef<HTMLElement | null>(null);
  const setTrigger = useCallback((node: HTMLElement | null) => { triggerRef.current = node; }, []);
  const tooltipRef = useRef<HTMLDivElement | null>(null);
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
        hideTimerRef.current = setTimeout(() => {
          setOpen(false);
          setCoords(null);
        }, autoHideMs);
      }
    }, Math.max(0, delayMs));
  }, [autoHideMs, clearTimers, delayMs]);

  const handleEnter = (event: React.SyntheticEvent<HTMLElement>) => {
    const target = event.target;
    if (target instanceof Element && target.closest("[data-rich-tooltip-trigger]") !== event.currentTarget) return;
    scheduleOpen();
  };

  const closeImmediately = useCallback(() => {
    clearTimers();
    setOpen(false);
    setCoords(null);
  }, [clearTimers]);

  const handleMouseOver = (event: React.MouseEvent<HTMLElement>) => {
    const target = event.target;
    if (target instanceof Element && target.closest("[data-rich-tooltip-trigger]") !== event.currentTarget) {
      closeImmediately();
    }
  };

  const updatePosition = useCallback(() => {
    const triggerEl = layout === "contents" ? triggerRef.current?.firstElementChild : triggerRef.current;
    const tooltipEl = tooltipRef.current;
    if (!triggerEl || !tooltipEl) return;

    const triggerRect = triggerEl.getBoundingClientRect();
    const tooltipRect = tooltipEl.getBoundingClientRect();
    const pos = computeTooltipPosition(
      {
        top: triggerRect.top,
        bottom: triggerRect.bottom,
        left: triggerRect.left,
        right: triggerRect.right,
        width: triggerRect.width,
        height: triggerRect.height,
      },
      {
        width: tooltipRect.width,
        height: tooltipRect.height,
      },
      {
        width: window.innerWidth,
        height: window.innerHeight,
      },
      { align, side }
    );
    setCoords({ top: pos.top, left: pos.left });
  }, [align, side, layout]);

  useEffect(() => clearTimers, [clearTimers]);

  useLayoutEffect(() => {
    if (!open) return;
    updatePosition();

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") closeImmediately();
    };

    window.addEventListener("scroll", closeImmediately, true);
    window.addEventListener("resize", updatePosition);
    window.addEventListener("keydown", onKeyDown);
    return () => {
      window.removeEventListener("scroll", closeImmediately, true);
      window.removeEventListener("resize", updatePosition);
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [open, updatePosition, closeImmediately]);

  const Trigger = layout === "contents" ? "span" : "div";
  return (
    <Trigger
      ref={setTrigger}
      className={`${layout === "contents" ? "contents" : "relative inline-flex"} ${className}`.trim()}
      data-rich-tooltip-trigger=""
      onMouseEnter={handleEnter}
      onMouseOver={handleMouseOver}
      onMouseLeave={closeImmediately}
      onMouseDown={closeImmediately}
      onFocus={handleEnter}
      onBlur={closeImmediately}
    >
      {children}
      {open &&
        typeof document !== "undefined" &&
        createPortal(
          <div
            ref={tooltipRef}
            role="tooltip"
            style={
              coords
                ? { top: `${coords.top}px`, left: `${coords.left}px` }
                : { top: "-9999px", left: "-9999px" }
            }
            className={`pointer-events-none fixed z-[9999] w-64 whitespace-normal rounded-lg border border-bim-lineStrong border-l-[3px] border-l-bim-brand bg-white/95 p-2.5 text-left shadow-xl backdrop-blur-md ${
              coords ? "opacity-100" : "opacity-0"
            }`}
          >
            <div className="text-[11.5px] font-bold leading-snug text-bim-ink">{title}</div>
            {description && (
              <div className="mt-0.5 text-[10.5px] leading-snug text-bim-ink2">{description}</div>
            )}
            {hint && (
              <div className="mt-1.5 flex items-center gap-1 border-t border-dashed border-bim-line pt-1.5 text-[10px] font-bold text-bim-brandDark">
                <Lightbulb className="h-3 w-3 shrink-0" strokeWidth={2} aria-hidden />
                <span>{hint}</span>
              </div>
            )}
          </div>,
          triggerRef.current?.closest("dialog[open]") ?? document.body
        )}
    </Trigger>
  );
}
