"use client";

import React from "react";
import {
  Box,
  ChevronDown,
  Maximize2,
  Minimize2,
  Minus,
  Move,
  Plus,
  RotateCcw,
} from "lucide-react";
import {
  applySectionBoxOffsets,
  canShrinkSectionBoxFace,
  getSectionBoxDimensions,
  getSectionBoxFaceSignedOffsetFromBaseCenter,
  SECTION_BOX_STEP_OPTIONS,
  type BoxBounds3,
  type SectionBoxFace,
  type SectionBoxOffsets,
} from "@/lib/section-box-utils";
import { RichTooltip } from "./ui/RichTooltip";

interface SectionBoxHudProps {
  lang: "th" | "en";
  baseBox: BoxBounds3;
  offsets: SectionBoxOffsets;
  step: number;
  onChangeStep: (step: number) => void;
  onStepFace: (face: SectionBoxFace, deltaOutward: number) => void;
  onStepAll: (deltaOutward: number) => void;
  onReset: () => void;
  show3dHandles: boolean;
  onToggle3dHandles: () => void;
  hoveredFace: SectionBoxFace | null;
  onHoverFace: (face: SectionBoxFace | null) => void;
  collapsed: boolean;
  onToggleCollapsed: () => void;
}

interface FaceMeta {
  face: SectionBoxFace;
  short: string;
  labelTh: string;
  labelEn: string;
  badgeClass: string;
}

const AXIS_GROUPS: ReadonlyArray<{
  key: "Z" | "X" | "Y";
  headerTh: string;
  headerEn: string;
  faces: readonly FaceMeta[];
}> = [
  {
    key: "Z",
    headerTh: "แกน Z · บน / ล่าง",
    headerEn: "Z Axis · Top / Bottom",
    faces: [
      {
        face: "top",
        short: "+Z",
        labelTh: "บน (+Z Top)",
        labelEn: "Top (+Z)",
        badgeClass: "bg-sky-100 text-sky-800",
      },
      {
        face: "bottom",
        short: "−Z",
        labelTh: "ล่าง (−Z Bottom)",
        labelEn: "Bottom (−Z)",
        badgeClass: "bg-sky-100 text-sky-800",
      },
    ],
  },
  {
    key: "X",
    headerTh: "แกน X · ซ้าย / ขวา",
    headerEn: "X Axis · Left / Right",
    faces: [
      {
        face: "right",
        short: "+X",
        labelTh: "ขวา (+X Right)",
        labelEn: "Right (+X)",
        badgeClass: "bg-red-100 text-red-700",
      },
      {
        face: "left",
        short: "−X",
        labelTh: "ซ้าย (−X Left)",
        labelEn: "Left (−X)",
        badgeClass: "bg-red-100 text-red-700",
      },
    ],
  },
  {
    key: "Y",
    headerTh: "แกน Y · หน้า / หลัง",
    headerEn: "Y Axis · Front / Back",
    faces: [
      {
        face: "front",
        short: "−Y",
        labelTh: "หน้า (−Y Front)",
        labelEn: "Front (−Y)",
        badgeClass: "bg-green-100 text-green-700",
      },
      {
        face: "back",
        short: "+Y",
        labelTh: "หลัง (+Y Back)",
        labelEn: "Back (+Y)",
        badgeClass: "bg-green-100 text-green-700",
      },
    ],
  },
];

function formatSignedMeters(val: number): string {
  const absStr = Math.abs(val).toFixed(1);
  if (val > 0.001) return `+${absStr}m`;
  if (val < -0.001) return `−${absStr}m`;
  return `0.0m`;
}

export function SectionBoxHud({
  lang,
  baseBox,
  offsets,
  step,
  onChangeStep,
  onStepFace,
  onStepAll,
  onReset,
  show3dHandles,
  onToggle3dHandles,
  hoveredFace,
  onHoverFace,
  collapsed,
  onToggleCollapsed,
}: SectionBoxHudProps) {
  const isTH = lang === "th";
  const effectiveBox = applySectionBoxOffsets(baseBox, offsets);
  const dims = getSectionBoxDimensions(effectiveBox);
  const dimText = `${dims.widthX.toFixed(1)}×${dims.depthY.toFixed(1)}×${dims.heightZ.toFixed(1)}m`;

  return (
    <aside
      aria-label={isTH ? "แผงปรับ Section Box 6 ทิศทาง" : "6-Direction Section Box Controls"}
      onPointerDown={(e) => e.stopPropagation()}
      onClick={(e) => e.stopPropagation()}
      onWheel={(e) => e.stopPropagation()}
      className={`absolute bottom-3 right-3 z-20 rounded-xl border border-bim-lineStrong bg-white/90 shadow-lg backdrop-blur-md transition-[width] duration-150 ${
        collapsed ? "min-w-[214px]" : "w-[282px] max-w-[calc(100%-24px)]"
      }`}
    >
      {/* Header */}
      <div
        className={`flex items-center justify-between gap-2 bg-slate-50/90 px-2.5 py-2 ${
          collapsed ? "rounded-xl" : "rounded-t-xl border-b border-bim-line"
        }`}
      >
        <div className="flex min-w-0 items-center gap-1.5">
          <span
            aria-hidden="true"
            className="inline-flex h-6 w-6 shrink-0 items-center justify-center rounded-md bg-bim-brandSoft text-bim-brandDark"
          >
            <Box className="h-3.5 w-3.5" strokeWidth={2} />
          </span>
          <span className="truncate text-[11.5px] font-bold text-bim-ink">
            {isTH ? "ปรับ Section Box (6 ทิศ)" : "Section Box (6-Dir)"}
          </span>
        </div>

        <div className="flex shrink-0 items-center gap-1">
          <span className="rounded-full border border-bim-line bg-white px-1.5 py-0.5 font-mono text-[10px] font-bold tabular-nums text-bim-brandDark">
            {dimText}
          </span>

          <RichTooltip
            side="top"
            align="right"
            title={isTH ? "พับ / กางแผงควบคุม 6 ทิศทาง" : "Collapse / Expand 6-Dir HUD"}
            description={
              isTH
                ? "ย่อเหลือแถบขนาดกะทัดรัดเพื่อให้เห็นโมเดล 3D ได้เต็มตาบน iPad หรือจอเล็ก"
                : "Minimize into a compact pill to free 3D viewport space on iPad or smaller screens."
            }
            hint={isTH ? "ระยะขั้นกำหนดว่าขยับเท่าไรต่อการคลิก" : "The step controls the distance moved per click."}
          >
            <button
              type="button"
              onClick={onToggleCollapsed}
              aria-expanded={!collapsed}
              aria-label={isTH ? "พับหรือกางแผง Section Box" : "Toggle Section Box HUD"}
              className="inline-flex h-6 w-6 cursor-pointer items-center justify-center rounded-md border border-transparent text-bim-ink2 transition-colors duration-150 hover:border-bim-line hover:bg-white hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              <ChevronDown
                className={`h-3.5 w-3.5 transition-transform duration-150 ${
                  collapsed ? "rotate-180" : ""
                }`}
                strokeWidth={2.2}
              />
            </button>
          </RichTooltip>
        </div>
      </div>

      {/* Body */}
      {!collapsed && (
        <div className="flex flex-col gap-2 p-2.5">
          {/* Step Selector */}
          <div className="flex items-center justify-between gap-2">
            <span className="text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
              {isTH ? "ระยะปรับ (Step)" : "Step"}
            </span>
            <div
              role="group"
              aria-label={isTH ? "ระยะปรับต่อครั้ง" : "Adjustment step size"}
              className="inline-flex items-center gap-0.5 rounded-lg border border-bim-line bg-bim-surfaceAlt p-0.5"
            >
              {SECTION_BOX_STEP_OPTIONS.map((opt) => {
                const active = Math.abs(step - opt) < 1e-6;
                return (
                  <RichTooltip layout="contents" key={opt} title={isTH ? "ระยะปรับแต่ละครั้ง" : "Adjustment step"}
                    description={isTH ? "กำหนดระยะที่กล่องตัดขยับต่อการคลิก" : "Set how far the section box moves per click."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => onChangeStep(opt)}
                      className={`h-[22px] cursor-pointer rounded-md px-1.5 font-mono text-[10px] font-bold tabular-nums transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                        active
                          ? "bg-bim-brand text-white shadow-xs"
                          : "text-bim-ink2 hover:bg-white/80 hover:text-bim-ink"
                      }`}
                    >
                      {opt}m
                    </button>
                  </RichTooltip>
                );
              })}
            </div>
          </div>

          {/* 6 Faces grouped by BIM Z / X / Y */}
          <div className="flex flex-col gap-1">
            {AXIS_GROUPS.map((grp) => (
              <React.Fragment key={grp.key}>
                <div className="px-0.5 pt-0.5 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                  {isTH ? grp.headerTh : grp.headerEn}
                </div>
                {grp.faces.map((meta) => {
                  const isHot = hoveredFace === meta.face;
                  const canShrink = canShrinkSectionBoxFace(baseBox, offsets, meta.face);
                  const signedDist = getSectionBoxFaceSignedOffsetFromBaseCenter(
                    baseBox,
                    effectiveBox,
                    meta.face
                  );
                  const faceLabel = isTH ? meta.labelTh : meta.labelEn;
                  return (
                    <div
                      key={meta.face}
                      onMouseEnter={() => onHoverFace(meta.face)}
                      onMouseLeave={() => onHoverFace(null)}
                      className={`grid grid-cols-[1fr_auto_auto_auto] items-center gap-1.5 rounded-lg border px-1.5 py-1 transition-colors duration-150 ${
                        isHot
                          ? "border-bim-brand bg-sky-50/95"
                          : "border-bim-line bg-white/95 hover:border-bim-brand/70 hover:bg-bim-brandSoft/50/70"
                      }`}
                    >
                      <div className="flex min-w-0 items-center gap-1.5">
                        <span
                          className={`inline-flex h-[18px] w-[22px] shrink-0 items-center justify-center rounded font-mono text-[9.5px] font-bold ${meta.badgeClass}`}
                        >
                          {meta.short}
                        </span>
                        <span className="truncate text-[11.5px] font-semibold text-bim-ink">
                          {faceLabel}
                        </span>
                      </div>

                      <span className="min-w-[44px] text-right font-mono text-[10.5px] font-semibold tabular-nums text-bim-ink2">
                        {formatSignedMeters(signedDist)}
                      </span>

                      <RichTooltip
                        side="top"
                        align="right"
                        title={isTH ? `หดด้าน ${faceLabel}` : `Shrink ${faceLabel}`}
                        description={
                          isTH
                            ? `เลื่อนระนาบฝั่ง ${meta.short} เข้ามา ${step} เมตร`
                            : `Pull the ${meta.short} clipping plane inward by ${step}m.`
                        }
                        hint={isTH ? "เลือกระยะขั้นที่เล็กลงเพื่อปรับให้ละเอียดขึ้น" : "Use a smaller step for finer adjustments."}
                      >
                        <button
                          type="button"
                          disabled={!canShrink}
                          onClick={() => onStepFace(meta.face, -step)}
                          aria-label={isTH ? `หดด้าน ${faceLabel}` : `Shrink ${faceLabel}`}
                          className="inline-flex h-6 w-[26px] cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors duration-150 hover:border-amber-700 hover:bg-amber-50 hover:text-amber-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-40"
                        >
                          <Minus className="h-3 w-3" strokeWidth={2.3} />
                        </button>
                      </RichTooltip>

                      <RichTooltip
                        side="top"
                        align="right"
                        title={isTH ? `ขยายด้าน ${faceLabel}` : `Expand ${faceLabel}`}
                        description={
                          isTH
                            ? `ดันระนาบฝั่ง ${meta.short} ออกไป ${step} เมตร`
                            : `Push the ${meta.short} clipping plane outward by ${step}m.`
                        }
                        hint={isTH ? "ปรับระยะขั้นเพื่อกำหนดระยะขยับต่อคลิก" : "Adjust the step to control how far each click moves."}
                      >
                        <button
                          type="button"
                          onClick={() => onStepFace(meta.face, step)}
                          aria-label={isTH ? `ขยายด้าน ${faceLabel}` : `Expand ${faceLabel}`}
                          className="inline-flex h-6 w-[26px] cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-brandDark transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                        >
                          <Plus className="h-3 w-3" strokeWidth={2.3} />
                        </button>
                      </RichTooltip>
                    </div>
                  );
                })}
              </React.Fragment>
            ))}
          </div>

          {/* Global Shrink / Expand All */}
          <div className="grid grid-cols-2 gap-1.5 pt-0.5">
            <RichTooltip
              side="top"
              align="left"
              title={isTH ? "หดทุกด้านพร้อมกัน" : "Shrink All 6 Faces"}
              description={
                isTH
                  ? `ลดขอบเขต Section Box ทั้ง 6 ด้านเข้ามาด้านละ ${step} เมตร`
                  : `Pull all 6 clipping faces inward by ${step}m.`
              }
              hint={isTH ? "ใช้เพื่อให้กล่องตัดกระชับรอบพื้นที่ทำงาน" : "Use this to tighten the box around the working area."}
            >
              <button
                type="button"
                onClick={() => onStepAll(-step)}
                className="inline-flex h-7 w-full cursor-pointer items-center justify-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <Minimize2 className="h-3 w-3 shrink-0" strokeWidth={2} />
                <span className="font-mono tabular-nums">
                  {isTH ? `−${step}m ทุกด้าน` : `−${step}m All`}
                </span>
              </button>
            </RichTooltip>

            <RichTooltip
              side="top"
              align="right"
              title={isTH ? "ขยายทุกด้านพร้อมกัน" : "Expand All 6 Faces"}
              description={
                isTH
                  ? `ขยายขอบเขต Section Box ทั้ง 6 ด้านออกไปด้านละ ${step} เมตร`
                  : `Push all 6 clipping faces outward by ${step}m.`
              }
              hint={
                isTH
                  ? "เหมาะสำหรับดูบริบทรอบจุดชนเพิ่มอย่างรวดเร็ว"
                  : "Quickly reveal surrounding context around the clash"
              }
            >
              <button
                type="button"
                onClick={() => onStepAll(step)}
                className="inline-flex h-7 w-full cursor-pointer items-center justify-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-brandDark transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <Maximize2 className="h-3 w-3 shrink-0" strokeWidth={2} />
                <span className="font-mono tabular-nums">
                  {isTH ? `+${step}m ทุกด้าน` : `+${step}m All`}
                </span>
              </button>
            </RichTooltip>
          </div>

          {/* Footer: 3D Face Handles Toggle + Reset */}
          <div className="flex items-center gap-1.5 border-t border-bim-line pt-1.5">
            <RichTooltip
              side="top"
              align="left"
              className="flex-1"
              title={isTH ? "แสดงลูกศร 6 ด้านบนกล่อง 3D" : "Show 3D Face Handles"}
              description={
                isTH
                  ? "เปิด/ปิดปุ่มลูกศรที่หน้ากล่อง Section Box (คลิกเพื่อขยาย, Shift+คลิก เพื่อหด, หรือลากดึงหน้ากล่อง)"
                  : "Toggle interactive arrows on the 6 faces (click to expand, Shift+Click to shrink, or drag face)."
              }
              hint={isTH ? "ลากจุดจับในมุมมอง 3D ได้โดยตรง" : "Drag the handles directly in the viewport."}
            >
              <button
                type="button"
                onClick={onToggle3dHandles}
                className={`inline-flex h-[26px] w-full cursor-pointer items-center justify-center gap-1 rounded-md border px-2 text-[11px] font-semibold transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                  show3dHandles
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
                }`}
              >
                <Move className="h-3 w-3 shrink-0" strokeWidth={2} />
                <span>{isTH ? "ลูกศรบนกล่อง 3D" : "3D Box Handles"}</span>
              </button>
            </RichTooltip>

            <RichTooltip
              side="top"
              align="right"
              title={isTH ? "รีเซ็ตขนาดกล่อง Section Box" : "Reset Section Box"}
              description={
                isTH
                  ? "คืนค่าขอบเขตทั้ง 6 ด้านกลับไปที่ขนาดเริ่มต้นของ Preset ปัจจุบัน"
                  : "Reset all 6 faces back to the active preset extent."
              }
              hint={isTH ? "รีเซ็ตเมื่อต้องการจัดกรอบประเด็นใหม่" : "Reset when you want to reframe the issue."}
            >
              <button
                type="button"
                onClick={onReset}
                className="inline-flex h-[26px] cursor-pointer items-center justify-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <RotateCcw className="h-3 w-3 shrink-0" strokeWidth={2} />
                <span>{isTH ? "รีเซ็ต" : "Reset"}</span>
              </button>
            </RichTooltip>
          </div>
        </div>
      )}
    </aside>
  );
}
