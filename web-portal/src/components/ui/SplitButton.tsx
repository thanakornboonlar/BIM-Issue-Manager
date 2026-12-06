"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { Check, ChevronDown, X } from "lucide-react";
import { RichTooltip } from "./RichTooltip";
import { ViewportToolbarMenu } from "./ViewportToolbarMenu";

export interface SplitButtonItem {
  value: string;
  label: string;
  icon?: React.ReactNode;
  dividerBefore?: boolean;
  tooltip?: { title: string; description: string; hint: string };
}

interface SplitButtonProps {
  lang: "en" | "th";
  label: string;
  icon?: React.ReactNode;
  active?: boolean;
  items: readonly SplitButtonItem[];
  selectedValue?: string;
  onMainClick: () => void;
  onSelectItem: (value: string) => void;
  offLabel?: string;
  onOffClick?: () => void;
  mainTooltip: { title: string; description: string; hint: string };
}

export function SplitButton({
  lang,
  label,
  icon,
  active = false,
  items,
  selectedValue,
  onMainClick,
  onSelectItem,
  offLabel,
  onOffClick,
  mainTooltip,
}: SplitButtonProps) {
  const isTH = lang === "th";
  const [open, setOpen] = useState(false);
  const closeMenu = useCallback(() => setOpen(false), []);
  const rootRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!open) return;
    const onPointerDown = (e: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") setOpen(false);
    };
    window.addEventListener("mousedown", onPointerDown);
    window.addEventListener("keydown", onKeyDown);
    return () => {
      window.removeEventListener("mousedown", onPointerDown);
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [open]);

  const toneCls = active
    ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
    : "border-bim-lineStrong bg-bim-surface font-semibold text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink";
  const optionsLabel = isTH ? `ตัวเลือก ${mainTooltip.title}` : `${mainTooltip.title} options`;

  return (
    <div ref={rootRef} className="relative inline-flex">
      <RichTooltip layout="contents" {...mainTooltip}>
        <button
          type="button"
          onClick={onMainClick}
          aria-pressed={active}
          className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-l-md border border-r-0 px-2.5 text-xs whitespace-nowrap transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${toneCls}`}
        >
          {icon}
          <span>{label}</span>
        </button>
      </RichTooltip>
      <RichTooltip layout="contents" title={optionsLabel}
        description={isTH ? "เปิดรายการโหมดที่ใช้กับเครื่องมือนี้" : "Open the available modes for this tool."}
        hint={isTH ? "กด Esc เพื่อปิดตัวเลือก" : "Press Esc to close the options."}>
        <button
          type="button"
          onClick={() => setOpen((v) => !v)}
          aria-label={optionsLabel}
          aria-expanded={open}
          className={`inline-flex h-8 cursor-pointer items-center justify-center rounded-r-md border px-1.5 transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${toneCls}`}
        >
          <ChevronDown size={14} strokeWidth={2} aria-hidden />
        </button>
      </RichTooltip>

      {open && (
        <ViewportToolbarMenu onDismiss={closeMenu} className="w-56 rounded-lg border border-bim-lineStrong bg-white/95 p-1 text-xs shadow-xl backdrop-blur-md lg:left-0 lg:top-9 lg:overflow-hidden">
          {items.map((item) => {
            const isSelected = selectedValue === item.value;
            const tipTitle = item.tooltip?.title ?? item.label;
            const tipDesc = item.tooltip?.description ?? (isTH ? "ใช้โหมดนี้กับเครื่องมือปัจจุบัน" : "Apply this mode to the current tool.");
            const tipHint = item.tooltip?.hint ?? (isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused.");
            return (
              <React.Fragment key={item.value}>
                {item.dividerBefore && <div className="my-1 h-px bg-bim-line" />}
                <RichTooltip layout="contents" title={tipTitle} description={tipDesc} hint={tipHint}>
                  <button
                    type="button"
                    onClick={() => {
                      onSelectItem(item.value);
                      setOpen(false);
                    }}
                    className={`flex w-full cursor-pointer items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-left font-semibold transition-colors ${
                      isSelected
                        ? "bg-bim-brandSoft text-bim-brandDark"
                        : "text-bim-ink hover:bg-bim-surfaceAlt"
                    }`}
                  >
                    <span className="inline-flex items-center gap-1.5 truncate">
                      {item.icon}
                      <span className="truncate">{item.label}</span>
                    </span>
                    {isSelected && <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={2.2} />}
                  </button>
                </RichTooltip>
              </React.Fragment>
            );
          })}
          {offLabel && onOffClick && (
            <>
              <div className="my-1 h-px bg-bim-line" />
              <RichTooltip layout="contents" title={offLabel}
                description={isTH ? "ปิดการทำงานของเครื่องมือนี้และปิดเมนู" : "Deactivate this tool and close its menu."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => {
                    onOffClick();
                    setOpen(false);
                  }}
                  className="flex w-full cursor-pointer items-center gap-1.5 rounded-md px-2.5 py-1.5 text-left font-semibold text-bim-danger transition-colors hover:bg-bim-dangerSoft"
                >
                  <X className="h-3.5 w-3.5 shrink-0" strokeWidth={2.2} />
                  <span>{offLabel}</span>
                </button>
              </RichTooltip>
            </>
          )}
        </ViewportToolbarMenu>
      )}
    </div>
  );
}
