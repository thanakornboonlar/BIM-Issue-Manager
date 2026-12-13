"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useRef, useState } from "react";
import { Check, ChevronDown } from "lucide-react";
import { ISSUE_STATUS_THEME } from "@/lib/status-theme";
import {
  ISSUE_STATUS_ORDER,
  normalizeStatusFilters,
  statusFilterSummary,
  toggleStatusFilter,
} from "@/lib/issue-status-filter";
import type { IssueStatus } from "@/lib/types";

interface CompactStatusFilterProps {
  lang: "th" | "en";
  /** Selected statuses (multi-select). An empty array means "every status". */
  value: IssueStatus[];
  counts: Record<"ALL" | IssueStatus, number>;
  /** Receives the full next selection (already normalised to canonical order). */
  onChange: (next: IssueStatus[]) => void;
  includeClosed?: boolean;
}

/** Secondary (workflow / closed) statuses collapse into the "อื่นๆ / More" popover. */
const SECONDARY_STATUSES: IssueStatus[] = ISSUE_STATUS_ORDER.filter((st) => st !== "Open");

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
  includeClosed = true,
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

  const secondaryStatuses = includeClosed
    ? SECONDARY_STATUSES
    : SECONDARY_STATUSES.filter((st) => st !== "Closed");
  const selected = normalizeStatusFilters(value);
  const isAllSelected = selected.length === 0;
  const isOpenSelected = selected.includes("Open");
  const selectedSecondary = selected.filter((st) => secondaryStatuses.includes(st));

  // Counts describe the whole floor + quick-view scope, so the numbers stay stable
  // while statuses are toggled (they never collapse to 0).
  const secondaryScopeCount = secondaryStatuses.reduce((sum, st) => sum + (counts[st] ?? 0), 0);
  const selectedSecondaryIssues = selectedSecondary.reduce((sum, st) => sum + (counts[st] ?? 0), 0);

  const moreLabel =
    selectedSecondary.length === 1
      ? COMPACT_SECONDARY_LABEL[selectedSecondary[0]]
      : isTH
        ? "อื่นๆ"
        : "More";
  const moreIssueCount =
    selectedSecondary.length === 0 ? secondaryScopeCount : selectedSecondaryIssues;
  const moreActive = selectedSecondary.length > 0;
  const moreSummary =
    selectedSecondary.length === 0
      ? isTH
        ? includeClosed
          ? "อื่นๆ: เลือกสถานะติดตาม / ปิดงานได้หลายสถานะ"
          : "อื่นๆ: เลือกสถานะติดตามได้หลายสถานะ"
        : includeClosed
          ? "More: pick any workflow / closed statuses (multi-select)"
          : "More: pick any workflow statuses (multi-select)"
      : `${statusFilterSummary(selectedSecondary, lang)} · ${selectedSecondaryIssues} ${
          isTH ? "งาน" : "issues"
        }`;

  return (
    <div ref={wrapRef} className="relative mt-2 border-t border-bim-line pt-1.5">
      <div className="mb-1 flex items-center justify-between gap-2">
        <span className="inline-flex items-center gap-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
          <span>{isTH ? "สถานะ" : "Status"}</span>
          {selected.length > 1 && (
            <span className="rounded-full bg-bim-brandSoft px-1 font-mono text-[9px] font-bold tabular-nums text-bim-brandDark">
              {selected.length}
            </span>
          )}
        </span>
        {!isAllSelected && (
          <RichTooltip layout="contents" title={isTH ? "ล้างสถานะ" : "Reset statuses"}
            description={isTH ? "ล้างสถานะประเด็นที่เลือกไว้ทั้งหมด" : "Clear every selected issue status."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => {
                onChange([]);
                setMenuOpen(false);
              }}
              className="cursor-pointer text-[10px] font-bold text-bim-brand hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              {isTH ? "ทั้งหมด" : "Reset"}
            </button>
          </RichTooltip>
        )}
      </div>

      {/* 1-Row Quick Segmented Bar (h-8 / 32px) — every segment is a toggle */}
      <div className="grid h-8 grid-cols-[auto_1fr_auto] overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface">
        {/* Segment 1: All statuses (clears the multi-selection) */}
        <RichTooltip layout="contents" title={isTH ? "ทุกสถานะ (ล้างตัวกรองสถานะ)" : "All statuses (clears the filter)"}
          description={isTH ? "ล้างตัวกรองสถานะที่เลือก" : "Clear the selected status filters."} hint={isTH ? "ตัวเลขรวมประเด็นในขอบเขตที่กำลังดู" : "The count includes issues in the current scope."}>
          <button
            type="button"
            aria-pressed={isAllSelected}
            aria-label={isTH ? "ทุกสถานะ (ล้างตัวกรองสถานะ)" : "All statuses (clears the filter)"}
            onClick={() => {
              onChange([]);
              setMenuOpen(false);
            }}
            className={`inline-flex cursor-pointer items-center justify-center gap-1 border-r border-bim-line px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
              isAllSelected
                ? "bg-bim-brandSoft text-bim-brandDark"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
            }`}
          >
            <span>{isTH ? "ทั้งหมด" : "All"}</span>
            <span className="font-mono text-[10px] font-bold tabular-nums opacity-85">
              {counts.ALL}
            </span>
          </button>
        </RichTooltip>

        {/* Segment 2: Open toggle — combinable with the popover statuses */}
        <RichTooltip layout="contents" title={`${isTH ? "สลับ Open" : "Toggle Open"} · ${counts.Open} ${isTH ? "งาน" : "issues"}`}
          description={isTH ? "เพิ่มหรือตัดประเด็นที่เปิดอยู่ออกจากตัวกรอง" : "Include or exclude open issues."} hint={isTH ? "ใช้เมนูอื่น ๆ เพื่อเลือกหลายสถานะร่วมกัน" : "Use More to combine this with other statuses."}>
          <button
            type="button"
            aria-pressed={isOpenSelected}
            aria-label={`${isTH ? "สลับ Open" : "Toggle Open"} · ${counts.Open} ${isTH ? "งาน" : "issues"}`}
            onClick={() => onChange(toggleStatusFilter(selected, "Open"))}
            className={`inline-flex cursor-pointer items-center justify-center gap-1.5 border-r border-bim-line px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
              isOpenSelected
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
        </RichTooltip>

        {/* Segment 3: More — multi-select popover for the remaining statuses */}
        <RichTooltip layout="contents" title={moreSummary}
          description={isTH ? "เปิดตัวกรองสถานะประเด็นที่เหลือ" : "Open the remaining issue-status filters."} hint={isTH ? "เลือกพร้อมกันได้หลายสถานะ" : "You can select more than one status."}>
          <button
            type="button"
            aria-haspopup="menu"
            aria-expanded={menuOpen}
            aria-label={`${moreLabel} ${moreIssueCount} · ${moreSummary}`}
            onClick={() => setMenuOpen((o) => !o)}
            className={`inline-flex cursor-pointer items-center justify-center gap-1 px-2 text-[11px] font-bold whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
              moreActive
                ? selectedSecondary.length === 1
                  ? ISSUE_STATUS_THEME[selectedSecondary[0]].badgeClass
                  : "bg-bim-brandSoft text-bim-brandDark"
                : menuOpen
                  ? "bg-bim-surfaceAlt text-bim-ink"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
            }`}
          >
            {moreActive && (
              <span className="inline-flex shrink-0 items-center gap-0.5">
                {selectedSecondary.map((st) => (
                  <span
                    key={st}
                    className={`h-1.5 w-1.5 shrink-0 rounded-full ${ISSUE_STATUS_THEME[st].dotClass}`}
                  />
                ))}
              </span>
            )}
            <span>{moreLabel}</span>
            <span className="font-mono text-[10px] font-bold tabular-nums opacity-85">
              {moreActive ? moreIssueCount : `(${moreIssueCount})`}
            </span>
            <ChevronDown
              className={`h-3 w-3 shrink-0 transition-transform duration-150 ${
                menuOpen ? "rotate-180" : ""
              }`}
              strokeWidth={2.2}
            />
          </button>
        </RichTooltip>
      </div>

      {/* Popover — stays open while toggling so several statuses can be picked in a row */}
      {menuOpen && (
        <div
          role="menu"
          aria-multiselectable="true"
          aria-label={
            isTH
              ? includeClosed
                ? "สถานะติดตาม / ปิดงาน"
                : "สถานะติดตาม"
              : includeClosed
                ? "Workflow & Closed Statuses"
                : "Workflow Statuses"
          }
          className="absolute left-0 right-0 top-[calc(100%+5px)] z-40 rounded-xl border border-bim-lineStrong bg-white/95 p-1.5 shadow-xl ring-1 ring-slate-900/5 backdrop-blur-md"
        >
          <div className="flex items-center justify-between gap-2 px-2 pb-1 pt-0.5">
            <span className="text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
              {isTH
                ? includeClosed
                  ? "สถานะติดตาม / ปิดงาน"
                  : "สถานะติดตาม"
                : includeClosed
                  ? "Workflow & Closed"
                  : "Workflow"}
            </span>
            <span className="font-mono text-[9px] font-bold tabular-nums text-bim-ink3">
              {selectedSecondary.length}/{secondaryStatuses.length}
            </span>
          </div>
          <div className="flex flex-col gap-0.5">
            {secondaryStatuses.map((st) => {
              const stTheme = ISSUE_STATUS_THEME[st];
              const isSelected = selected.includes(st);
              const cnt = counts[st] ?? 0;
              return (
                <RichTooltip layout="contents" key={st} title={st}
                  description={isTH ? "เพิ่มหรือตัดสถานะนี้ออกจากผลลัพธ์" : "Include or exclude this status in the results."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    role="menuitemcheckbox"
                    aria-checked={isSelected}
                    onClick={() => onChange(toggleStatusFilter(selected, st))}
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
                      <span
                        className={`inline-flex h-3.5 w-3.5 items-center justify-center rounded-[4px] border ${
                          isSelected
                            ? "border-bim-brand bg-bim-brand text-white"
                            : "border-bim-lineStrong bg-white text-transparent"
                        }`}
                      >
                        <Check className="h-2.5 w-2.5" strokeWidth={3} />
                      </span>
                    </span>
                  </button>
                </RichTooltip>
              );
            })}
          </div>
          <div className="mt-1 flex items-center justify-between gap-1 border-t border-bim-line px-1 pt-1">
            <RichTooltip layout="contents"
              title={
                isTH
                  ? includeClosed
                    ? "เลือกทั้งสี่สถานะ"
                    : "เลือกทั้งสามสถานะ"
                  : includeClosed
                    ? "Select all four statuses"
                    : "Select all three statuses"
              }
              description={
                isTH
                  ? includeClosed
                    ? "เพิ่มทั้งสี่สถานะในเมนูนี้ลงในตัวกรอง"
                    : "เพิ่มทั้งสามสถานะในเมนูนี้ลงในตัวกรอง"
                  : includeClosed
                    ? "Add all four statuses from this menu to the filter."
                    : "Add all three statuses from this menu to the filter."
              }
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => onChange(normalizeStatusFilters([...selected, ...secondaryStatuses]))}
                className="cursor-pointer rounded-md px-1.5 py-1 text-[10px] font-bold text-bim-brand hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                {isTH ? `เลือกทั้ง ${secondaryStatuses.length}` : `Select all ${secondaryStatuses.length}`}
              </button>
            </RichTooltip>
            <RichTooltip layout="contents" title={isTH ? "ล้างสถานะ" : "Clear statuses"}
              description={isTH ? "นำตัวกรองสถานะออก" : "Remove the status filter."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => onChange([])}
                className="cursor-pointer rounded-md px-1.5 py-1 text-[10px] font-bold text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                {isTH ? "ล้างสถานะ" : "Clear"}
              </button>
            </RichTooltip>
          </div>
        </div>
      )}
    </div>
  );
}
