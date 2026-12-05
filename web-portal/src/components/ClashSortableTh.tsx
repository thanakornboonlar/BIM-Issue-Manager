"use client";
import type { ReactNode } from "react";
import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react";
import { ClashTip, tr, type Language, type Label } from "./ClashControls";

/** Minimal shape both clash tables' sort state satisfies (`ClashMasterSortState`, `ClashResultSortState`). */
export interface ClashSortState<Key extends string> {
  key: Key;
  dir: "asc" | "desc";
}

/**
 * Sortable header cell shared by the clash master table and the drill-down result table.
 * Click cycles off → ascending → descending → off (desktop parity) and exposes
 * `aria-sort` plus a bilingual `EN/TH` rich tooltip on the header button.
 */
export function ClashSortableTh<Key extends string>({
  lang,
  label,
  sortKey,
  sort,
  onSort,
  align = "left",
  clearHint,
  children,
}: {
  lang: Language;
  label: Label;
  sortKey: Key;
  sort: ClashSortState<Key> | null;
  onSort: (key: Key) => void;
  align?: "left" | "right";
  /** Tooltip text used for the third click, which clears this sort. */
  clearHint?: Label;
  children?: ReactNode;
}) {
  const th = lang === "th";
  const active = sort?.key === sortKey;
  const dir = sort && active ? sort.dir : null;
  const Icon = dir === "asc" ? ArrowUp : dir === "desc" ? ArrowDown : ArrowUpDown;
  const column = tr(lang, label);
  const description: Label =
    dir === "asc"
      ? ["Sort descending (largest / latest first).", "เรียงจากมากไปน้อย"]
      : dir === "desc"
        ? (clearHint ?? [
            "Clear this sort and restore the imported order.",
            "ยกเลิกการเรียงนี้ และกลับไปใช้ลำดับตามไฟล์ที่นำเข้า",
          ])
        : [`Sort ascending by ${column}.`, `เรียงจากน้อยไปมากตาม ${column}`];
  return (
    <th
      aria-sort={dir === "asc" ? "ascending" : dir === "desc" ? "descending" : "none"}
      className={
        "sticky top-0 z-20 whitespace-nowrap border-b border-bim-line bg-bim-surfaceAlt p-1 " +
        (align === "right" ? "text-right" : "text-left")
      }
    >
      <ClashTip
        lang={lang}
        label={[`Sort by ${column}`, `เรียงตาม${column}`]}
        description={description}
        hint={["Click again to reverse, a third time to clear.", "คลิกอีกครั้งเพื่อสลับทิศ และอีกครั้งเพื่อยกเลิก"]}
      >
        <button
          type="button"
          aria-label={
            th
              ? `เรียงตาม${column} (${dir === "asc" ? "น้อยไปมาก" : dir === "desc" ? "มากไปน้อย" : "ยังไม่เรียง"})`
              : `Sort by ${column} (${dir === "asc" ? "ascending" : dir === "desc" ? "descending" : "unsorted"})`
          }
          onClick={() => onSort(sortKey)}
          className={
            "inline-flex cursor-pointer items-center gap-1 rounded px-1 py-0.5 font-bold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
            (active ? "bg-bim-brandSoft text-bim-brandDark hover:bg-bim-brandSoft/70" : "text-bim-ink2 hover:bg-bim-line")
          }
        >
          {children ?? <span>{column}</span>}
          <Icon
            size={11}
            strokeWidth={2.5}
            className={active ? "text-bim-brand" : "text-bim-ink3"}
            aria-hidden="true"
          />
        </button>
      </ClashTip>
    </th>
  );
}
