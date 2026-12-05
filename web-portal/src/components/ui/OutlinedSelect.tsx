"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React from "react";
import { ChevronDown, X } from "lucide-react";

export interface OutlinedSelectOption {
  value: string;
  label: string;
}

interface OutlinedSelectProps {
  lang: "th" | "en";
  label: string;
  value: string;
  onChange: (value: string) => void;
  options: readonly OutlinedSelectOption[];
  active?: boolean;
  clearable?: boolean;
  onClear?: () => void;
  ariaLabel?: string;
  surfaceBackdrop?: "surfaceAlt" | "surface";
  className?: string;
}

export function OutlinedSelect({
  lang,
  label,
  value,
  onChange,
  options,
  active = false,
  clearable = false,
  onClear,
  ariaLabel,
  surfaceBackdrop = "surfaceAlt",
  className = "",
}: OutlinedSelectProps) {
  const isTH = lang === "th";
  const showClear = Boolean(clearable && active && onClear);
  const labelBackdrop =
    surfaceBackdrop === "surfaceAlt"
      ? "bg-[linear-gradient(to_bottom,#F1F5F9_52%,#FFFFFF_52%)]"
      : "bg-bim-surface";

  return (
    <div
      className={`group relative mt-1.5 flex h-[34px] items-center rounded-md border bg-bim-surface transition-colors focus-within:border-bim-brand focus-within:ring-2 focus-within:ring-bim-brand/20 ${
        active ? "border-bim-brand" : "border-bim-lineStrong hover:border-bim-ink3"
      } ${className}`.trim()}
    >
      <span
        className={`pointer-events-none absolute -top-[7px] left-2 whitespace-nowrap px-1 text-[10px] font-bold leading-[1.2] transition-colors ${labelBackdrop} ${
          active ? "text-bim-brand" : "text-bim-ink3 group-focus-within:text-bim-brand"
        }`}
      >
        {label}
      </span>

      <select
        value={value}
        onChange={(e) => onChange(e.target.value)}
        aria-label={ariaLabel || label}
        className={`h-full w-full cursor-pointer appearance-none truncate bg-transparent pt-0.5 pl-2.5 text-[11.5px] font-semibold text-bim-ink outline-none ${
          showClear ? "pr-10" : "pr-6"
        }`}
      >
        {options.map((opt) => (
          <option key={opt.value} value={opt.value}>
            {opt.label}
          </option>
        ))}
      </select>

      <div className="pointer-events-none absolute right-1.5 top-1/2 flex -translate-y-1/2 items-center gap-0.5">
        {showClear && (
          <RichTooltip layout="contents" title={isTH ? `ล้างตัวกรอง ${label}` : `Clear ${label}`}
            description={isTH ? "คืนค่าตัวกรองเป็นค่าเริ่มต้น" : "Return this filter to its default value."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={(e) => {
                e.stopPropagation();
                onClear?.();
              }}
              aria-label={`Clear ${label}`}
              className="pointer-events-auto inline-flex h-4 w-4 cursor-pointer items-center justify-center rounded-full text-bim-ink3 transition-colors hover:bg-bim-surfaceAlt hover:text-bim-danger"
            >
              <X className="h-3 w-3" strokeWidth={2.2} />
            </button>
          </RichTooltip>
        )}
        <ChevronDown className="h-3.5 w-3.5 text-bim-ink3" strokeWidth={2} />
      </div>
    </div>
  );
}
