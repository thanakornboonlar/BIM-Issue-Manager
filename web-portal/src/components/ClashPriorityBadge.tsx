"use client";

import { clashPriorityBadgeClass, formatClashPriority } from "@/lib/clash-master-sort";
import { ClashTip, type Language } from "./ClashControls";

export function ClashPriorityBadge({ lang, rank }: { lang: Language; rank?: number | null }) {
  return (
    <ClashTip
      lang={lang}
      label={["Navisworks priority", "ความสำคัญจาก Navisworks"]}
      description={[
        "Shows the imported priority as a read-only value.",
        "แสดงค่าความสำคัญที่นำเข้าในรูปแบบอ่านอย่างเดียว",
      ]}
      hint={["1 - High · 2 - Medium · 3 - Low", "1 - สูง · 2 - ปานกลาง · 3 - ต่ำ"]}
    >
      <span className={`whitespace-nowrap rounded-full px-2 py-0.5 text-[11px] font-semibold tabular-nums ${clashPriorityBadgeClass(rank)}`}>
        {formatClashPriority(rank)}
      </span>
    </ClashTip>
  );
}
