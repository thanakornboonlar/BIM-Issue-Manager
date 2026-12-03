"use client";

import React, { useEffect, useRef, useState } from "react";
import { Check, ChevronDown } from "lucide-react";
import { ISSUE_STATUS_THEME } from "@/lib/status-theme";
import type { IssueStatus } from "@/lib/types";

interface CompactStatusFilterProps {
  lang: "th" | "en";
  value: "ALL" | IssueStatus;
  counts: Record<"ALL" | IssueStatus, number>;
  onChange: (next: "ALL" | IssueStatus) => void;
}

const SECONDARY_STATUSES: IssueStatus[] = [
  "InProgress",
  "Pending",
  "InReview",
  "Closed",
];

const COMPACT_SECONDARY_LABEL: Record<IssueStatus, string> = {
  Open: "Open",
  InProgress: "InProg",
  Pending: "Pending",
  InReview: "Review",
  Closed: "Closed",
};

export function CompactStatusFilter({
  lang,
  value,
  counts,
  onChange,
}: CompactStatusFilterProps) {
  const isTH = lang === "th";
  const [menuOpen, setMenuOpen] = useState(false);
  const wrapRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!menuOpen) return;
    const handlePointerDown = (ev: MouseEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(ev.target as Node)) {
        setMenuOpen(false);
      }
    };
    const handleKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") {
        setMenuOpen(false);
      }
    };
    window.addEventListener("mousedown", handlePointerDown, true);
    window.addEventListener("keydown", handleKeyDown);
    return () => {
      window.removeEventListener("mousedown", handlePointerDown, true);
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [menuOpen]);

  const secondaryTotal = SECONDARY_STATUSES.reduce((sum, st) => sum + (counts[st] ?? 0), 0);
  const isSecondaryActive = value !== "ALL" && value !== "Open";
  const activeSecondaryTheme = isSecondaryActive ? ISSUE_STATUS_THEME[value] : null;

  return (
    <div ref={wrapRef} className="relative mt-2 border-t border-bim-line pt-1.5">
      <div className="mb-1 flex items-center justify-between gap-2">
        <span className="text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
          {isTH ? "สถานะ" : "Status"}
        </span>
        {value !== "ALL" && (
          <button
            type="button"
            onClick={() => {
              onChange("ALL");
              setMenuOpen(false);
            }}
            className="cursor-pointer text-[10px] font-bold text-bim-brand hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
          >
            {isTH ? "ทั้งหมด" : "Reset"}
          </button>
        )}
      </div>

      {/* 1-Row Quick Segmented Bar (h-8 / 32px) */}
      <div className="grid h-8 grid-cols-[auto_1fr_auto] overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface">
        {/* Segment 1: ALL */}
        <button
          type="button"
          onClick={() => {
            onChange("ALL");
            setMenuOpen(false);
          }}
          className={`inline-flex cursor-pointer items-center justify-center gap-1 border-r border-bim-line px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
            value === "ALL"
              ? "bg-bim-brandSoft text-bim-brandDark"
              : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
          }`}
        >
          <span>{isTH ? "ทั้งหมด" : "All"}</span>
          <span className="font-mono text-[10px] font-bold tabular-nums opacity-85">
            {counts.ALL}
          </span>
        </button>

        {/* Segment 2: Open */}
        <button
          type="button"
          onClick={() => {
            onChange("Open");
            setMenuOpen(false);
          }}
          className={`inline-flex cursor-pointer items-center justify-center gap-1.5 border-r border-bim-line px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
            value === "Open"
              ? "bg-bim-infoSoft text-bim-info"
              : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
          }`}
        >
          <span className={`h-1.5 w-1.5 shrink-0 rounded-full ${ISSUE_STATUS_THEME.Open.dotClass}`} />
          <span>Open</span>
          <span className="font-mono text-[10px] font-bold tabular-nums opacity-85">
            {counts.Open}
          </span>
        </button>

        {/* Segment 3: More / Secondary Status */}
        <button
          type="button"
          aria-haspopup="menu"
          aria-expanded={menuOpen}
          onClick={() => setMenuOpen((o) => !o)}
          className={`inline-flex cursor-pointer items-center justify-center gap-1 px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
            isSecondaryActive && activeSecondaryTheme
              ? activeSecondaryTheme.badgeClass
              : menuOpen
                ? "bg-bim-surfaceAlt text-bim-ink"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
          }`}
        >
          {isSecondaryActive && activeSecondaryTheme ? (
            <>
              <span className={`h-1.5 w-1.5 shrink-0 rounded-full ${activeSecondaryTheme.dotClass}`} />
              <span>{COMPACT_SECONDARY_LABEL[value]}</span>
              <span className="font-mono text-[10px] font-bold tabular-nums opacity-85">
                {counts[value] ?? 0}
              </span>
            </>
          ) : (
            <>
              <span>{isTH ? "อื่นๆ" : "More"}</span>
              <span className="font-mono text-[10px] font-bold tabular-nums opacity-80">
                ({secondaryTotal})
              </span>
            </>
          )}
          <ChevronDown
            className={`h-3 w-3 shrink-0 transition-transform duration-150 ${
              menuOpen ? "rotate-180" : ""
            }`}
            strokeWidth={2.2}
          />
        </button>
      </div>

      {/* Popover for Secondary Statuses */}
      {menuOpen && (
        <div
          role="menu"
          aria-label={isTH ? "สถานะติดตาม / ปิดงาน" : "Workflow & Closed Statuses"}
          className="absolute left-0 right-0 top-[calc(100%+5px)] z-40 rounded-xl border border-bim-lineStrong bg-white/95 p-1.5 shadow-xl ring-1 ring-slate-900/5 backdrop-blur-md"
        >
          <div className="px-2 pb-1 pt-0.5 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
            {isTH ? "สถานะติดตาม / ปิดงาน" : "Workflow & Closed"}
          </div>
          <div className="space-y-0.5">
            {SECONDARY_STATUSES.map((st) => {
              const stTheme = ISSUE_STATUS_THEME[st];
              const isSelected = value === st;
              const cnt = counts[st] ?? 0;
              return (
                <button
                  key={st}
                  type="button"
                  role="menuitemradio"
                  aria-checked={isSelected}
                  onClick={() => {
                    onChange(st);
                    setMenuOpen(false);
                  }}
                  className={`flex w-full cursor-pointer items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-left text-[11.5px] transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                    isSelected
                      ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                      : "font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                  }`}
                >
                  <span className="inline-flex items-center gap-2">
                    <span className={`h-2 w-2 shrink-0 rounded-full ${stTheme.dotClass}`} />
                    <span>{st}</span>
                  </span>
                  <span className="inline-flex items-center gap-1.5">
                    <span
                      className={`rounded-full px-1.5 py-0.5 font-mono text-[10px] font-bold tabular-nums ${
                        isSelected
                          ? "bg-bim-brand/15 text-bim-brandDark"
                          : "bg-bim-surfaceAlt text-bim-ink2"
                      }`}
                    >
                      {cnt}
                    </span>
                    <span className="inline-flex w-3 justify-center">
                      {isSelected && <Check className="h-3 w-3 text-bim-brandDark" strokeWidth={2.5} />}
                    </span>
                  </span>
                </button>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
}
