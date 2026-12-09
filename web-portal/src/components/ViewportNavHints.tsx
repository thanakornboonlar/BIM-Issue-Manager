"use client";

import React from "react";
import {
  Crosshair,
  Footprints,
  List,
  Maximize2,
  Move,
  Rotate3d,
  ZoomIn,
} from "lucide-react";
import { RichTooltip } from "./ui/RichTooltip";

export type MouseHintKind = "midRight" | "mid" | "right" | "wheel" | null;
export type NavHintId = "pan" | "orbit" | "pivot" | "menu" | "zoom" | "fit" | "walk";

export interface NavHintItem {
  id: NavHintId;
  mouse: MouseHintKind;
  kbd: string | null;
  badge2x: boolean;
  title: { th: string; en: string };
  desc: { th: string; en: string };
  hint: { th: string; en: string };
}

export const NAV_HINT_ITEMS: readonly NavHintItem[] = [
  {
    id: "pan",
    mouse: "midRight",
    kbd: null,
    badge2x: false,
    title: { th: "แพนมุมมอง (Pan)", en: "Pan Camera" },
    desc: {
      th: "ลากเมาส์ปุ่มกลางหรือปุ่มขวาค้างไว้ เพื่อเลื่อนมุมมองซ้าย-ขวา-บน-ล่าง",
      en: "Hold Middle or Right mouse button and drag to pan the view.",
    },
    hint: { th: "กดลากเมาส์กลาง หรือ คลิกขวาแล้วลาก", en: "Middle-Drag or Right-Drag" },
  },
  {
    id: "orbit",
    mouse: "midRight",
    kbd: "Shift",
    badge2x: false,
    title: { th: "หมุนรอบโมเดล (Orbit)", en: "Orbit Around Pivot" },
    desc: {
      th: "กด Shift ค้างไว้แล้วลากเมาส์กลางหรือขวา เพื่อหมุนมุมมอง 3D รอบจุดหมุน",
      en: "Hold Shift while dragging Middle or Right button to orbit 3D view.",
    },
    hint: { th: "Shift + ลากเมาส์กลาง/ขวา", en: "Shift + Mid/Right-Drag" },
  },
  {
    id: "pivot",
    mouse: "mid",
    kbd: "Ctrl",
    badge2x: false,
    title: { th: "ปักจุดหมุนชั่วคราว (Pin Pivot)", en: "Pin Orbit Pivot" },
    desc: {
      th: "กด Ctrl + คลิกเมาส์กลางบนชิ้นงาน เพื่อตั้งจุดศูนย์กลางการหมุนใหม่",
      en: "Ctrl + Middle-click any surface to pin a custom orbit pivot.",
    },
    hint: { th: "Ctrl + คลิกปุ่มกลาง", en: "Ctrl + Middle-Click" },
  },
  {
    id: "menu",
    mouse: "right",
    kbd: null,
    badge2x: false,
    title: { th: "เมนูคำสั่ง 3D (Context Menu)", en: "3D Context Menu" },
    desc: {
      th: "คลิกขวาบนโมเดลหรือชิ้นงานเพื่อ ซ่อน, แยกแสดง, โฟกัส, หรือแคป After",
      en: "Right-click any element for Hide, Isolate, Focus, or Capture After.",
    },
    hint: { th: "คลิกขวา (ไม่ต้องลาก)", en: "Right-Click" },
  },
  {
    id: "zoom",
    mouse: "wheel",
    kbd: null,
    badge2x: false,
    title: { th: "ซูมเข้า-ออก (Zoom)", en: "Smooth Zoom" },
    desc: {
      th: "หมุนลูกกลิ้งเมาส์เพื่อซูมเข้า-ออกตามตำแหน่งเคอร์เซอร์",
      en: "Scroll mouse wheel to zoom smoothly toward the cursor.",
    },
    hint: { th: "หมุนลูกกลิ้งขึ้น/ลง", en: "Mouse Wheel Up/Down" },
  },
  {
    id: "fit",
    mouse: "mid",
    kbd: null,
    badge2x: true,
    title: { th: "ซูมพอดีทั้งโมเดล (Zoom Fit)", en: "Zoom Fit All" },
    desc: {
      th: "ดับเบิลคลิกปุ่มกลางเมาส์ หรือกดปุ่ม Home เพื่อแสดงทั้งอาคารพอดีจอ",
      en: "Double-click Middle button or press Home to frame the whole model.",
    },
    hint: { th: "2× ปุ่มกลาง หรือคีย์ลัด Home", en: "Double Middle-Click or Home" },
  },
  {
    id: "walk",
    mouse: null,
    kbd: "WASD/QE",
    badge2x: false,
    title: { th: "เดินสำรวจภายใน (Walk)", en: "First-Person Walk" },
    desc: {
      th: "ใช้ปุ่ม W A S D เพื่อเดินหน้า-ถอยหลัง-ซ้าย-ขวา และ Q / E เพื่อเลื่อนขึ้น-ลง",
      en: "Use W A S D to walk horizontally and Q / E to elevate vertically.",
    },
    hint: { th: "กดคีย์บอร์ด WASD / QE", en: "Keyboard: WASD / QE" },
  },
];

function MouseMidRightSvg() {
  return (
    <svg width="14" height="18" viewBox="0 0 18 24" fill="none" aria-hidden="true" className="shrink-0">
      <rect x="2" y="1.5" width="14" height="21" rx="7" fill="#FFFFFF" stroke="#334155" strokeWidth="1.45" />
      <path d="M9 1.5h1a6 6 0 0 1 6 6V10H9V1.5Z" fill="#DC2626" stroke="#B91C1C" strokeWidth="1.45" />
      <line x1="2" y1="10" x2="16" y2="10" stroke="#334155" strokeWidth="1.2" />
      <line x1="9" y1="1.5" x2="9" y2="10" stroke="#334155" strokeWidth="1.2" />
      <rect x="7.1" y="3.2" width="3.8" height="6" rx="1.9" fill="#B91C1C" stroke="#FFFFFF" strokeWidth="0.9" />
    </svg>
  );
}

function MouseMidSvg() {
  return (
    <svg width="14" height="18" viewBox="0 0 18 24" fill="none" aria-hidden="true" className="shrink-0">
      <rect x="2" y="1.5" width="14" height="21" rx="7" fill="#FFFFFF" stroke="#334155" strokeWidth="1.45" />
      <line x1="2" y1="10" x2="16" y2="10" stroke="#334155" strokeWidth="1.2" />
      <line x1="9" y1="1.5" x2="9" y2="10" stroke="#334155" strokeWidth="1.2" />
      <rect x="7.1" y="3.2" width="3.8" height="6" rx="1.9" fill="#B91C1C" stroke="#B91C1C" strokeWidth="0.5" />
    </svg>
  );
}

function MouseRightSvg() {
  return (
    <svg width="14" height="18" viewBox="0 0 18 24" fill="none" aria-hidden="true" className="shrink-0">
      <rect x="2" y="1.5" width="14" height="21" rx="7" fill="#FFFFFF" stroke="#334155" strokeWidth="1.45" />
      <path d="M9 1.5h1a6 6 0 0 1 6 6V10H9V1.5Z" fill="#DC2626" stroke="#B91C1C" strokeWidth="1.45" />
      <line x1="2" y1="10" x2="16" y2="10" stroke="#334155" strokeWidth="1.2" />
      <line x1="9" y1="1.5" x2="9" y2="10" stroke="#334155" strokeWidth="1.2" />
      <rect x="7.5" y="4" width="3" height="4.5" rx="1.5" fill="#FFFFFF" stroke="#64748B" strokeWidth="0.8" />
    </svg>
  );
}

function MouseWheelSvg() {
  return (
    <svg width="14" height="18" viewBox="0 0 18 24" fill="none" aria-hidden="true" className="shrink-0">
      <rect x="2" y="1.5" width="14" height="21" rx="7" fill="#FFFFFF" stroke="#334155" strokeWidth="1.45" />
      <line x1="2" y1="10" x2="16" y2="10" stroke="#334155" strokeWidth="1.2" />
      <rect x="7.1" y="3.2" width="3.8" height="6" rx="1.9" fill="#B91C1C" />
      <path
        d="M9 13.3v5.4m0-5.4-1.6 1.6M9 13.3l1.6 1.6M9 18.7l-1.6-1.6M9 18.7l1.6-1.6"
        stroke="#B91C1C"
        strokeWidth="1.5"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  );
}

function renderMouseIcon(kind: MouseHintKind) {
  switch (kind) {
    case "midRight":
      return <MouseMidRightSvg />;
    case "mid":
      return <MouseMidSvg />;
    case "right":
      return <MouseRightSvg />;
    case "wheel":
      return <MouseWheelSvg />;
    default:
      return null;
  }
}

function renderToolIcon(id: NavHintId) {
  const props = { size: 13, strokeWidth: 2, className: "shrink-0", "aria-hidden": true } as const;
  switch (id) {
    case "pan":
      return <Move {...props} />;
    case "orbit":
      return <Rotate3d {...props} />;
    case "pivot":
      return <Crosshair {...props} />;
    case "menu":
      return <List {...props} />;
    case "zoom":
      return <ZoomIn {...props} />;
    case "fit":
      return <Maximize2 {...props} />;
    case "walk":
      return <Footprints {...props} />;
  }
}

export function ViewportNavHints({ lang }: { lang: "th" | "en" }) {
  const isTH = lang === "th";
  return (
    <div
      className="flex flex-wrap items-center gap-1"
      role="group"
      aria-label={isTH ? "คำแนะนำการควบคุม 3D" : "3D Navigation Hints"}
    >
      {NAV_HINT_ITEMS.map((item, idx) => (
        <RichTooltip
          key={item.id}
          layout="contents"
          side="top"
          align={idx >= 4 ? "right" : "center"}
          title={isTH ? item.title.th : item.title.en}
          description={isTH ? item.desc.th : item.desc.en}
          hint={isTH ? item.hint.th : item.hint.en}
        >
          <span
            tabIndex={0}
            aria-label={`${isTH ? item.title.th : item.title.en} — ${isTH ? item.hint.th : item.hint.en}`}
            className="inline-flex h-6 cursor-help select-none items-center gap-1 rounded-md border border-bim-line bg-bim-surface px-1.5 text-[11px] font-semibold leading-none text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
          >
            {item.kbd && (
              <>
                <kbd className="inline-flex h-4 items-center justify-center rounded border border-bim-lineStrong bg-bim-surfaceAlt px-1 font-mono text-[9.5px] font-bold leading-none text-bim-ink2">
                  {item.kbd}
                </kbd>
                {item.mouse && <span className="text-[10px] text-bim-ink3" aria-hidden>+</span>}
              </>
            )}
            {item.badge2x && (
              <span className="rounded bg-bim-brandSoft px-1 py-0.5 font-mono text-[9px] font-bold leading-none text-bim-brandDark">
                2×
              </span>
            )}
            {renderMouseIcon(item.mouse)}
            <span className="text-[10px] text-bim-ink3" aria-hidden>→</span>
            {renderToolIcon(item.id)}
          </span>
        </RichTooltip>
      ))}
    </div>
  );
}
