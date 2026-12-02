"use client";

import React, { useState } from "react";
import type { IssueImageEntry } from "@/lib/types";

interface BeforeAfterWipeProps {
  issueTitle: string;
  images: IssueImageEntry[];
  canClose: boolean;
  onAttachAfter: (dataUrl?: string) => void;
  onApproveClose: () => void;
  lang: "th" | "en";
}

export function BeforeAfterWipe({
  issueTitle,
  images,
  canClose,
  onAttachAfter,
  onApproveClose,
  lang,
}: BeforeAfterWipeProps) {
  const [wipePct, setWipePct] = useState(52);
  const isTH = lang === "th";

  const beforeImg =
    images.find((i) => i.imageRole === "Before") ??
    (images.length > 0 ? images[images.length - 1] : undefined);
  const afterImg =
    images.find((i) => i.imageRole === "After" && i.id !== beforeImg?.id) ??
    (images.length >= 2 ? images.find((i) => i.id !== beforeImg?.id) : undefined);

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      onAttachAfter(typeof reader.result === "string" ? reader.result : undefined);
    };
    reader.readAsDataURL(file);
  };

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <span className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
          {isTH ? "เปรียบเทียบ Before / After (Wipe Slider)" : "Before / After Wipe Compare"}
        </span>
        {afterImg ? (
          <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
            ✓ B / A Ready
          </span>
        ) : (
          <label className="cursor-pointer rounded bg-bim-brand px-2 py-0.5 text-[10px] font-semibold text-white hover:bg-bim-brandDark">
            + {isTH ? "แนบรูป After" : "Attach After"}
            <input type="file" accept="image/*" className="hidden" onChange={handleFileChange} />
          </label>
        )}
      </div>

      <div className="relative h-44 w-full select-none overflow-hidden rounded-md border border-bim-lineStrong bg-bim-ink">
        <span className="absolute left-2 top-2 z-10 rounded bg-bim-brand/95 px-2 py-0.5 text-[10px] font-bold text-white">
          BEFORE
        </span>
        <span
          className={`absolute right-2 top-2 z-10 rounded px-2 py-0.5 text-[10px] font-bold text-white ${
            afterImg ? "bg-bim-success/95" : "bg-slate-600/90"
          }`}
        >
          {afterImg ? "AFTER ✓" : isTH ? "รอภาพ After" : "NO AFTER YET"}
        </span>

        {/* AFTER FULL LAYER */}
        <div className="absolute inset-0 flex items-center justify-center bg-[#0F291E]">
          {afterImg?.dataUrl ? (
            <img src={afterImg.dataUrl} alt="After fix" className="h-full w-full object-contain" />
          ) : (
            <svg viewBox="0 0 360 170" className="h-full w-full">
              <rect width="360" height="170" fill={afterImg ? "#0F291E" : "#1E293B"} />
              <rect x="36" y="34" width="288" height="26" rx="3" fill="#64748B" />
              <text x="180" y="51" textAnchor="middle" fill="#FFF" fontSize="10" fontWeight="700">
                RC BEAM B2B
              </text>
              {afterImg ? (
                <>
                  <rect x="36" y="92" width="288" height="18" rx="4" fill="#16A34A" />
                  <text x="180" y="105" textAnchor="middle" fill="#FFF" fontSize="9.5" fontWeight="700">
                    {afterImg.caption || "VERIFIED CLEARANCE ✓"}
                  </text>
                </>
              ) : (
                <text x="180" y="108" textAnchor="middle" fill="#94A3B8" fontSize="10">
                  {isTH ? "อัปโหลดรูปหลังแก้เพื่อเทียบด้านขวา" : "Upload After snapshot to compare"}
                </text>
              )}
            </svg>
          )}
        </div>

        {/* BEFORE CLIPPED LAYER */}
        <div
          className="absolute inset-0 flex items-center justify-center bg-[#231418]"
          style={{ clipPath: `inset(0 ${100 - wipePct}% 0 0)` }}
        >
          {beforeImg?.dataUrl ? (
            <img src={beforeImg.dataUrl} alt={issueTitle} className="h-full w-full object-contain" />
          ) : (
            <svg viewBox="0 0 360 170" className="h-full w-full">
              <rect width="360" height="170" fill="#231418" />
              <rect x="36" y="34" width="288" height="26" rx="3" fill="#64748B" />
              <rect x="36" y="42" width="288" height="18" rx="4" fill="#DC2626" opacity="0.92" />
              <circle cx="180" cy="51" r="22" fill="none" stroke="#FACC15" strokeWidth="2.5" strokeDasharray="4 3" />
              <text x="180" y="114" textAnchor="middle" fill="#FCA5A5" fontSize="9.5" fontWeight="700">
                {beforeImg?.caption || "CLASH DETECTED (BEFORE)"}
              </text>
            </svg>
          )}
        </div>

        <div
          className="pointer-events-none absolute bottom-0 top-0 z-20 w-0.5 bg-white shadow"
          style={{ left: `${wipePct}%` }}
        />
        <div
          className="pointer-events-none absolute top-1/2 z-20 flex h-6 w-6 -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-full border-2 border-white bg-bim-brand text-[10px] font-bold text-white shadow"
          style={{ left: `${wipePct}%` }}
        >
          ⇄
        </div>
      </div>

      <input
        type="range"
        min={5}
        max={95}
        value={wipePct}
        onChange={(e) => setWipePct(Number(e.target.value))}
        className="mt-1.5 w-full cursor-pointer accent-bim-brand"
        aria-label="Before After Wipe Slider"
      />

      <div className="mt-1 flex items-center justify-between gap-2 text-[11px] text-bim-ink2">
        <span className="truncate">{beforeImg?.caption || "Initial Snapshot (Before)"}</span>
        {canClose && afterImg && (
          <button
            type="button"
            onClick={onApproveClose}
            className="shrink-0 rounded bg-bim-brand px-2.5 py-1 text-[11px] font-semibold text-white hover:bg-bim-brandDark"
          >
            ✓ Approve & Close
          </button>
        )}
      </div>
    </div>
  );
}
