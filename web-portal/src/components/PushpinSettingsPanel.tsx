"use client";

import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Check, MapPin, RotateCcw, SlidersHorizontal, X } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { PushpinMarkerSvg } from "@/components/ui/PushpinMarkerSvg";
import {
  DEFAULT_WEB_PUSHPIN_SETTINGS,
  DESKTOP_NAVIS_PIN_COLORS,
  formatPushpinLabel,
  loadWebPushpinSettings,
  PUSHPIN_DISTANCE_PRESETS,
  PUSHPIN_SETTINGS_EVENT,
  PUSHPIN_SHAPES,
  PUSHPIN_SIZES,
  saveWebPushpinSettings,
  shouldShowPushpinAtDistance,
  WEB_PORTAL_PIN_COLORS,
  type PushpinLabelFormat,
  type PushpinShapeStyle,
  type WebPushpinSettings,
} from "@/lib/pin-settings";
import type { IssueStatus } from "@/lib/types";

const STATUS_ORDER: readonly IssueStatus[] = ["Open", "InProgress", "InReview", "Pending", "Closed"];

const PREVIEW_SAMPLE_PINS: ReadonlyArray<{
  id: string;
  displayId: string;
  status: IssueStatus;
  xPct: number;
  yPct: number;
  distM: number;
}> = [
  { id: "1", displayId: "ISSUE-001", status: "Open", xPct: 50, yPct: 74, distM: 12 },
  { id: "2", displayId: "ISSUE-002", status: "InProgress", xPct: 22, yPct: 57, distM: 28 },
  { id: "3", displayId: "ISSUE-003", status: "Pending", xPct: 78, yPct: 51, distM: 45 },
  { id: "14", displayId: "ISSUE-014", status: "InReview", xPct: 34, yPct: 33, distM: 68 },
  { id: "102", displayId: "ISSUE-102", status: "Closed", xPct: 67, yPct: 26, distM: 95 },
];

export interface PushpinSettingsPanelProps {
  lang: "th" | "en";
  onSaved?: (next: WebPushpinSettings) => void;
  onCancel?: () => void;
  compact?: boolean;
}

export function PushpinSettingsPanel({
  lang,
  onSaved,
  onCancel,
  compact = false,
}: PushpinSettingsPanelProps) {
  const th = lang === "th";
  const [draft, setDraft] = useState<WebPushpinSettings>(DEFAULT_WEB_PUSHPIN_SETTINGS);
  const [savedSnapshot, setSavedSnapshot] = useState<WebPushpinSettings>(DEFAULT_WEB_PUSHPIN_SETTINGS);
  const [previewSelected, setPreviewSelected] = useState(true);
  const [selectedSampleId, setSelectedSampleId] = useState("1");
  const [simReachM, setSimReachM] = useState(120);
  const [toast, setToast] = useState("");
  const toastTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    const initial = loadWebPushpinSettings();
    setDraft(initial);
    setSavedSnapshot(initial);

    const onExternalUpdate = (ev: Event) => {
      const custom = ev as CustomEvent<WebPushpinSettings>;
      if (custom.detail) {
        setDraft(custom.detail);
        setSavedSnapshot(custom.detail);
      }
    };
    window.addEventListener(PUSHPIN_SETTINGS_EVENT, onExternalUpdate);
    return () => {
      window.removeEventListener(PUSHPIN_SETTINGS_EVENT, onExternalUpdate);
      if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    };
  }, []);

  const flashToast = (msg: string) => {
    setToast(msg);
    if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    toastTimerRef.current = setTimeout(() => setToast(""), 2600);
  };

  const handleSave = () => {
    const saved = saveWebPushpinSettings(draft);
    setDraft(saved);
    setSavedSnapshot(saved);
    flashToast(th ? "บันทึกการตั้งค่าหมุด 3D แล้ว" : "3D Pushpin settings saved.");
    onSaved?.(saved);
  };

  const handleReset = () => {
    setDraft({
      ...DEFAULT_WEB_PUSHPIN_SETTINGS,
      statusColors: { ...WEB_PORTAL_PIN_COLORS },
    });
    flashToast(th ? "คืนค่าเริ่มต้นแล้ว — กดบันทึกเพื่อใช้งาน" : "Reset to defaults — click Save to apply.");
  };

  const handleCancel = () => {
    setDraft(savedSnapshot);
    onCancel?.();
  };

  const shapeLabel = (sh: PushpinShapeStyle) => sh;

  const visibleCount = PREVIEW_SAMPLE_PINS.filter(
    (p) =>
      p.distM <= simReachM &&
      shouldShowPushpinAtDistance(
        p.distM,
        draft.maxRenderDistanceMeters,
        previewSelected && selectedSampleId === p.id,
      ),
  ).length;

  return (
    <section className={`rounded-xl border border-bim-line bg-bim-surface ${compact ? "p-4" : "p-5"} space-y-4 shadow-sm`}>
      <header className="flex flex-wrap items-start justify-between gap-2 border-b border-bim-line pb-3">
        <div>
          <h2 className="flex items-center gap-2 text-sm font-bold text-bim-ink">
            <MapPin className="h-4 w-4 text-bim-brand" strokeWidth={2} aria-hidden />
            <span>{th ? "ตั้งค่าการแสดงผลหมุด 3D (3D Pushpins)" : "3D Pushpin Display Settings"}</span>
          </h2>
          <p className="mt-0.5 text-xs text-bim-ink3">
            {th
              ? "ปรับรูปทรง ขนาด ป้ายเลข ระยะซ่อนหมุด และสีตามสถานะ ให้ตรงกับ Navisworks & Revit"
              : "Customize pin shape, size, number format, render distance culling, and status colors."}
          </p>
        </div>
        {toast && (
          <span role="status" className="inline-flex items-center gap-1 rounded-full border border-emerald-300 bg-emerald-50 px-2.5 py-1 text-xs font-semibold text-emerald-800">
            <Check className="h-3.5 w-3.5" aria-hidden />
            {toast}
          </span>
        )}
      </header>

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12 items-start">
        {/* Left Controls Column */}
        <div className="space-y-4 lg:col-span-7">
          {/* Card 1: Pin Shape & Proportions */}
          <div className="space-y-3 rounded-xl border border-bim-line bg-bim-canvas p-4">
            <div className="flex items-center justify-between gap-2">
              <h3 className="text-[11px] font-bold uppercase tracking-wider text-bim-ink3">
                {th ? "รูปทรงและสัดส่วนหมุด (Pin Shape & Proportions)" : "Pin Shape & Proportions"}
              </h3>
              <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[11px] font-semibold text-bim-brandDark">
                Navisworks & Revit
              </span>
            </div>

            <div className="grid grid-cols-2 gap-2.5 sm:grid-cols-4">
              {PUSHPIN_SHAPES.map((shape) => {
                const active = draft.shape === shape;
                return (
                  <RichTooltip
                    layout="contents"
                    key={shape}
                    title={shapeLabel(shape)}
                    description={
                      th
                        ? `แสดงหมุด 3D รูปทรง ${shape}`
                        : `Render 3D pushpins using the ${shape} shape.`
                    }
                    hint={th ? "ดูผลตัวอย่างทันทีทางขวา" : "Live preview updates on the right."}
                  >
                    <button
                      type="button"
                      aria-pressed={active}
                      onClick={() => setDraft((prev) => ({ ...prev, shape }))}
                      className={`flex cursor-pointer flex-col items-center justify-center gap-1 rounded-xl border p-2.5 transition-all focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                        active
                          ? "border-bim-brand bg-bim-brandSoft/70 ring-2 ring-bim-brand/20"
                          : "border-bim-lineStrong bg-bim-surface hover:border-bim-brand hover:bg-bim-surfaceAlt"
                      }`}
                    >
                      <PushpinMarkerSvg
                        shape={shape}
                        color={draft.statusColors.Open}
                        label={formatPushpinLabel("ISSUE-001", draft.labelFormat)}
                        size="S"
                        selected={active && previewSelected}
                        showCrosshair={draft.showCrosshairReticle}
                        basePx={38}
                      />
                      <span className={`text-xs font-bold ${active ? "text-bim-brandDark" : "text-bim-ink"}`}>
                        {shapeLabel(shape)}
                      </span>
                    </button>
                  </RichTooltip>
                );
              })}
            </div>

            <div className="grid grid-cols-1 gap-3 pt-1 sm:grid-cols-12">
              <div className="space-y-1 sm:col-span-5">
                <div className="text-xs font-semibold text-bim-ink2">
                  {th ? "ขนาดหมุด (Pin Size)" : "Pin Size"}
                </div>
                <div className="inline-flex rounded-lg border border-bim-lineStrong bg-bim-surface p-0.5">
                  {PUSHPIN_SIZES.map((sz) => {
                    const active = draft.size === sz;
                    return (
                      <RichTooltip
                        layout="contents"
                        key={sz}
                        title={`${th ? "ขนาด" : "Size"} ${sz}`}
                        description={
                          sz === "S"
                            ? th ? "ขนาดกะทัดรัด (1.00×) เหมาะกับโมเดลที่มีหมุดหนาแน่น" : "Compact (1.00×) for dense clash zones."
                            : sz === "M"
                              ? th ? "ขนาดกลาง (1.22×) อ่านเลขอ่านง่ายสมดุล" : "Medium (1.22×) balanced legibility."
                              : th ? "ขนาดใหญ่ (1.44×) เด่นชัดบนจอใหญ่หรือแท็บเล็ต" : "Large (1.44×) for large displays or touch."
                        }
                        hint={th ? "ปรับสเกลทันทีบนโมเดล 3D" : "Updates 3D pins immediately."}
                      >
                        <button
                          type="button"
                          aria-pressed={active}
                          onClick={() => setDraft((prev) => ({ ...prev, size: sz }))}
                          className={`h-8 w-10 cursor-pointer rounded-md text-xs font-bold transition-colors ${
                            active
                              ? "bg-bim-brand text-white shadow-xs"
                              : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                          }`}
                        >
                          {sz}
                        </button>
                      </RichTooltip>
                    );
                  })}
                </div>
              </div>

              <label className="block space-y-1 sm:col-span-7">
                <span className="block text-xs font-semibold text-bim-ink2">
                  {th ? "รูปแบบป้ายเลข (Number Label)" : "Number Label"}
                </span>
                <select
                  aria-label={th ? "รูปแบบป้ายเลข" : "Number Label"}
                  value={draft.labelFormat}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, labelFormat: e.target.value as PushpinLabelFormat }))
                  }
                  className="h-9 w-full cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-medium text-bim-ink focus:border-bim-brand focus:outline-none"
                >
                  <option value="ShortNumber">{th ? "#1, #99, 100 (Short Number)" : "#1, #99, 100 (Short Number)"}</option>
                  <option value="PrefixCode">IS-01, IS-99, IS-100 (Prefix Code)</option>
                  <option value="None">{th ? "ไม่แสดงเลข (จุดสีอย่างเดียว)" : "None (Color dot only)"}</option>
                </select>
              </label>
            </div>

            <div className="grid grid-cols-1 gap-2 border-t border-bim-line pt-2.5 sm:grid-cols-2">
              <RichTooltip
                layout="contents"
                title={th ? "เป้ากากบาทพิกัด (+)" : "Crosshair reticle (+)"}
                description={th ? "แสดงเป้ากากบาทสีแดงตรงปลายพิกัด XYZ จริงของหมุด" : "Show a precision reticle right at the exact XYZ coordinate tip."}
                hint={th ? "ช่วยเช็กตำแหน่งปะทะที่มุมผนังหรือท่อ" : "Helps pinpoint edge and pipe intersections."}
              >
                <label className="flex cursor-pointer items-center gap-2 text-xs font-medium text-bim-ink">
                  <input
                    type="checkbox"
                    checked={draft.showCrosshairReticle}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, showCrosshairReticle: e.target.checked }))
                    }
                    className="h-4 w-4 cursor-pointer rounded accent-bim-brand"
                  />
                  <span>{th ? "แสดงเป้ากากบาท (+) ที่ปลายพิกัด" : "Crosshair reticle (+)"}</span>
                </label>
              </RichTooltip>

              <RichTooltip
                layout="contents"
                title={th ? "จางหมุดที่ไม่ได้เลือก" : "Dim unselected pins"}
                description={th ? "ลดความทึบหมุดอื่นลงเหลือ 60% เมื่อเลือก Issue อยู่เพื่อให้โฟกัสชัด" : "Fade non-selected pins to 60% opacity when an issue is selected."}
                hint={th ? "ชี้เมาส์ที่หมุดไหนก็จะสว่างขึ้นทันที" : "Hovering any pin highlights it back to 100%."}
              >
                <label className="flex cursor-pointer items-center gap-2 text-xs font-medium text-bim-ink">
                  <input
                    type="checkbox"
                    checked={draft.dimUnselected}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, dimUnselected: e.target.checked }))
                    }
                    className="h-4 w-4 cursor-pointer rounded accent-bim-brand"
                  />
                  <span>{th ? "จางหมุดที่ไม่ได้เลือก (60%)" : "Dim unselected pins (60%)"}</span>
                </label>
              </RichTooltip>
            </div>
          </div>

          {/* Card 2: Startup Visibility, Max Render Distance & Status Colors */}
          <div className="space-y-3 rounded-xl border border-bim-line bg-bim-canvas p-4">
            <h3 className="text-[11px] font-bold uppercase tracking-wider text-bim-ink3">
              {th ? "การแสดงผลเริ่มต้น & สีตามสถานะ" : "Startup Visibility & Status Colors"}
            </h3>

            <label className="flex cursor-pointer items-center gap-2.5 text-xs font-medium text-bim-ink">
              <input
                type="checkbox"
                checked={draft.defaultShowPushpins}
                onChange={(e) =>
                  setDraft((prev) => ({ ...prev, defaultShowPushpins: e.target.checked }))
                }
                className="h-4 w-4 cursor-pointer rounded accent-bim-brand"
              />
              <span>
                {th
                  ? "แสดงหมุด 3D อัตโนมัติเมื่อเปิดโมเดล"
                  : "Show 3D pushpins automatically when opening a model"}
              </span>
            </label>

            <div className="grid grid-cols-1 items-center gap-2 sm:grid-cols-12">
              <span className="text-xs font-semibold text-bim-ink2 sm:col-span-5">
                {th ? "ระยะแสดงผลสูงสุด (Max distance)" : "Default max render distance"}
              </span>
              <div className="sm:col-span-7">
                <select
                  aria-label={th ? "ระยะแสดงผลสูงสุด" : "Default max render distance"}
                  value={draft.maxRenderDistanceMeters ?? ""}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      maxRenderDistanceMeters: e.target.value ? Number(e.target.value) : null,
                    }))
                  }
                  className="h-9 w-full cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-medium text-bim-ink focus:border-bim-brand focus:outline-none"
                >
                  {PUSHPIN_DISTANCE_PRESETS.map((val) => (
                    <option key={val ?? "all"} value={val ?? ""}>
                      {val == null
                        ? th ? "ไม่จำกัดระยะ (แสดงทั้งหมด)" : "Unlimited (Show all)"
                        : `${th ? "ระยะ" : "Distance"}: ${val} m${val === 50 ? (th ? " (แนะนำ)" : " (Recommended)") : ""}`}
                    </option>
                  ))}
                </select>
              </div>
            </div>

            <div className="space-y-2.5 border-t border-bim-line pt-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="text-xs font-semibold text-bim-ink2">
                  {th ? "สีหมุดตามสถานะ (Status Colors):" : "Status colors:"}
                </span>
                <div className="flex flex-wrap items-center gap-1.5">
                  <RichTooltip
                    layout="contents"
                    title={th ? "ใช้ชุดสี Web Portal" : "Web Portal Palette"}
                    description={th ? "สีมาตรฐาน Web Portal คอนทราสต์สูงอ่านง่าย" : "Apply high-contrast Web Portal semantic colors."}
                    hint={th ? "Cyan / Amber / Green" : "Cyan / Amber / Green"}
                  >
                    <button
                      type="button"
                      onClick={() =>
                        setDraft((prev) => ({ ...prev, statusColors: { ...WEB_PORTAL_PIN_COLORS } }))
                      }
                      className="h-7 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 transition-colors hover:border-bim-brand hover:text-bim-brandDark"
                    >
                      {th ? "ชุดสี Web Portal" : "Web Palette"}
                    </button>
                  </RichTooltip>
                  <RichTooltip
                    layout="contents"
                    title={th ? "ใช้ชุดสี Navisworks & Revit" : "Navisworks & Revit Palette"}
                    description={th ? "ใช้สีมาตรฐานเดียวกับโปรแกรม Navisworks และ Revit Add-in" : "Match exact status colors from Desktop Navisworks & Revit add-ins."}
                    hint={th ? "Open = แดง (#DC2626)" : "Open = Red (#DC2626)"}
                  >
                    <button
                      type="button"
                      onClick={() =>
                        setDraft((prev) => ({ ...prev, statusColors: { ...DESKTOP_NAVIS_PIN_COLORS } }))
                      }
                      className="h-7 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 transition-colors hover:border-bim-brand hover:text-bim-brandDark"
                    >
                      Navisworks & Revit
                    </button>
                  </RichTooltip>
                </div>
              </div>

              <div className="grid grid-cols-2 gap-2 sm:grid-cols-5">
                {STATUS_ORDER.map((status) => (
                  <label
                    key={status}
                    className="flex cursor-pointer flex-col items-center gap-1 rounded-lg border border-bim-lineStrong bg-bim-surface p-2 transition-colors hover:border-bim-brand"
                  >
                    <input
                      type="color"
                      aria-label={status}
                      value={draft.statusColors[status]}
                      onChange={(e) =>
                        setDraft((prev) => ({
                          ...prev,
                          statusColors: {
                            ...prev.statusColors,
                            [status]: e.target.value.toUpperCase(),
                          },
                        }))
                      }
                      className="h-7 w-7 cursor-pointer rounded border-0 bg-transparent p-0"
                    />
                    <span className="max-w-full truncate text-xs font-semibold text-bim-ink">{status}</span>
                    <span className="font-mono text-[11px] text-bim-ink3">{draft.statusColors[status]}</span>
                  </label>
                ))}
              </div>
            </div>
          </div>
        </div>

        {/* Right Column: Live Pin Preview */}
        <div className="space-y-3 rounded-xl border border-bim-line bg-bim-canvas p-4 lg:col-span-5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="text-[11px] font-bold uppercase tracking-wider text-bim-ink3">
              {th ? "ตัวอย่างหมุด 3D แบบสด" : "Live Pin Preview"}
            </span>
            <div className="inline-flex rounded-lg border border-bim-lineStrong bg-bim-surface p-0.5 text-xs">
              <button
                type="button"
                onClick={() => setPreviewSelected(true)}
                className={`cursor-pointer rounded-md px-2.5 py-1 font-semibold transition-colors ${
                  previewSelected ? "bg-bim-brand text-white" : "text-bim-ink2 hover:text-bim-ink"
                }`}
              >
                {th ? "กำลังเลือก" : "Selected"}
              </button>
              <button
                type="button"
                onClick={() => setPreviewSelected(false)}
                className={`cursor-pointer rounded-md px-2.5 py-1 font-semibold transition-colors ${
                  !previewSelected ? "bg-bim-brand text-white" : "text-bim-ink2 hover:text-bim-ink"
                }`}
              >
                {th ? "ปกติ" : "Normal"}
              </button>
            </div>
          </div>

          <div className="space-y-1.5 rounded-lg border border-bim-line bg-bim-surface p-2.5">
            <div className="flex items-center justify-between gap-2 text-xs">
              <label htmlFor="pin-preview-sim-range" className="font-semibold text-bim-ink2">
                {th ? "จำลองระยะกล้อง:" : "Simulated depth:"}
              </label>
              <span className="font-mono font-bold tabular-nums text-bim-brandDark">
                {visibleCount}/{PREVIEW_SAMPLE_PINS.length} {th ? "หมุด" : "pins"} (≤ {simReachM}m)
              </span>
            </div>
            <input
              id="pin-preview-sim-range"
              type="range"
              min={15}
              max={120}
              step={5}
              value={simReachM}
              onChange={(e) => setSimReachM(Number(e.target.value))}
              className="w-full cursor-pointer accent-bim-brand"
            />
          </div>

          <div className="relative h-[290px] select-none overflow-hidden rounded-xl border border-bim-lineStrong bg-gradient-to-b from-slate-100 to-slate-200">
            <div className="pointer-events-none absolute left-2.5 right-2.5 top-2.5 flex items-center justify-between gap-2">
              <span className="rounded-md border border-slate-200 bg-white/90 px-2 py-1 text-xs font-semibold text-slate-800 shadow-xs">
                {draft.shape} · {draft.size}
              </span>
              <span className="rounded-md border border-slate-200 bg-white/90 px-2 py-1 font-mono text-xs font-bold text-bim-brandDark shadow-xs">
                {draft.maxRenderDistanceMeters == null ? "∞ m" : `≤ ${draft.maxRenderDistanceMeters} m`}
              </span>
            </div>

            <svg viewBox="0 0 420 290" aria-hidden="true" className="block h-full w-full">
              <defs>
                <pattern id="pinPreviewCadGrid" width="24" height="24" patternUnits="userSpaceOnUse">
                  <path d="M 24 0 L 0 0 0 24" fill="none" stroke="rgba(148,163,184,0.22)" strokeWidth="1" />
                </pattern>
              </defs>
              <rect width="420" height="290" fill="url(#pinPreviewCadGrid)" />
              <line x1="20" y1="258" x2="400" y2="258" stroke="#CBD5E1" strokeWidth="2" />
              <rect x="28" y="88" width="364" height="16" rx="2" fill="#86EFAC" stroke="#15803D" strokeWidth="1.5" />
              <rect x="28" y="206" width="364" height="20" rx="2" fill="#CBD5E1" stroke="#64748B" strokeWidth="1.5" />
              <rect x="192" y="38" width="36" height="226" rx="2" fill="#0284C7" stroke="#0369A1" strokeWidth="2" />
              <line x1="94" y1="68" x2="94" y2="246" stroke="#94A3B8" strokeWidth="4" />
            </svg>

            <div className="absolute inset-0">
              {PREVIEW_SAMPLE_PINS.map((pin) => {
                const isSel = previewSelected && selectedSampleId === pin.id;
                const isVisible =
                  pin.distM <= simReachM &&
                  shouldShowPushpinAtDistance(pin.distM, draft.maxRenderDistanceMeters, isSel);
                if (!isVisible) return null;
                const isDimmed = previewSelected && draft.dimUnselected && !isSel;
                const color = draft.statusColors[pin.status];
                return (
                  <button
                    key={pin.id}
                    type="button"
                    onClick={() => {
                      setSelectedSampleId(pin.id);
                      setPreviewSelected(true);
                    }}
                    style={{
                      left: `${pin.xPct}%`,
                      top: `${pin.yPct}%`,
                      transform: "translate(-50%, -84.4%)",
                      opacity: isDimmed ? 0.58 : 1,
                    }}
                    className={`absolute cursor-pointer transition-all duration-150 focus:outline-none ${
                      isSel ? "z-20" : "z-10 hover:opacity-100"
                    }`}
                    title={`${pin.displayId} · ${pin.status} · ${pin.distM}m`}
                  >
                    <PushpinMarkerSvg
                      shape={draft.shape}
                      color={color}
                      label={formatPushpinLabel(pin.displayId, draft.labelFormat)}
                      size={draft.size}
                      selected={isSel}
                      showCrosshair={draft.showCrosshairReticle}
                      basePx={42}
                    />
                    <span className="-mt-1 block rounded bg-white/85 px-1 font-mono text-[11px] font-bold text-slate-600 shadow-2xs">
                      {pin.distM}m
                    </span>
                  </button>
                );
              })}
            </div>
          </div>

          <p className="text-xs leading-relaxed text-bim-ink3">
            {th
              ? "คลิกหมุดในภาพเพื่อสลับดูวงแหวนสีทอง · หมุดของ Issue ที่เลือกจะแสดงเสมอแม้ไกลกว่าระยะที่กำหนด"
              : "Click any pin to preview gold selection ring · Selected issue pins always stay visible regardless of render distance."}
          </p>
        </div>
      </div>

      <footer className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line pt-3">
        <button
          type="button"
          onClick={handleReset}
          className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink2 transition-colors hover:border-bim-danger hover:text-bim-danger"
        >
          <RotateCcw className="h-3.5 w-3.5" aria-hidden />
          <span>{th ? "คืนค่าเริ่มต้นหมุด 3D" : "Reset Pushpin Defaults"}</span>
        </button>
        <div className="ml-auto flex items-center gap-2">
          <button
            type="button"
            onClick={handleCancel}
            className="h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt"
          >
            {th ? "ยกเลิก" : "Cancel"}
          </button>
          <button
            type="button"
            onClick={handleSave}
            className="h-9 cursor-pointer rounded-lg bg-bim-brand px-5 text-xs font-semibold text-white shadow-sm transition-colors hover:bg-bim-brandDark"
          >
            {th ? "บันทึกการตั้งค่า" : "Save"}
          </button>
        </div>
      </footer>
    </section>
  );
}

export function PushpinSettingsModal({
  lang,
  onClose,
  onSaved,
}: {
  lang: "th" | "en";
  onClose: () => void;
  onSaved?: (next: WebPushpinSettings) => void;
}) {
  const th = lang === "th";
  const dialogRef = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const el = dialogRef.current;
    el?.showModal();
    return () => el?.close();
  }, []);

  if (typeof document === "undefined") return null;

  return createPortal(
    <dialog
      ref={dialogRef}
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
      aria-label={th ? "ตั้งค่าหมุด 3D" : "3D Pushpin Settings"}
      className="m-auto w-[min(66rem,96vw)] max-h-[92dvh] overflow-y-auto rounded-2xl border border-bim-line bg-bim-canvas p-3 text-bim-ink shadow-2xl backdrop:bg-slate-950/45 sm:p-4"
    >
      <div className="mb-2 flex items-center justify-between gap-2 px-1">
        <span className="inline-flex items-center gap-1.5 text-xs font-bold uppercase tracking-wider text-bim-ink3">
          <SlidersHorizontal className="h-3.5 w-3.5 text-bim-brand" aria-hidden />
          {th ? "ตั้งค่าด่วนจากแถบเครื่องมือ 3D" : "3D Viewport Quick Settings"}
        </span>
        <button
          type="button"
          onClick={onClose}
          aria-label={th ? "ปิดหน้าต่างตั้งค่า" : "Close settings"}
          className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
        >
          <X className="h-4 w-4" aria-hidden />
        </button>
      </div>
      <PushpinSettingsPanel
        lang={lang}
        compact
        onCancel={onClose}
        onSaved={(next) => {
          onSaved?.(next);
        }}
      />
    </dialog>,
    document.body,
  );
}
