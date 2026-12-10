"use client";

import React, { useState } from "react";
import { Check, Copy, X } from "lucide-react";
import {
  formatRelativeStoreyElevation,
  formatSpotCopyText,
  formatSpotMainText,
  type MeasureToolMode,
  type SpotAnnotation,
  type SpotCoordNotation,
  type SpotKind,
  type SpotUnit,
} from "@/lib/spot-annotation-math";
import type { IfcStoreyInfo } from "@/lib/types";
import { RichTooltip } from "./ui/RichTooltip";

/**
 * Revit-style Spot Elevation icon: alternating filled 4-quadrant circle + crosshair + angled leader arrow.
 */
export function SpotElevationIcon({ className = "h-4 w-4 shrink-0" }: { className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
      <circle cx="14" cy="10" r="6" fill="#FFFFFF" stroke="currentColor" strokeWidth="1.6" />
      <path d="M14 4 A6 6 0 0 1 20 10 L14 10 Z" fill="currentColor" />
      <path d="M14 16 A6 6 0 0 1 8 10 L14 10 Z" fill="currentColor" />
      <line x1="6" y1="10" x2="22" y2="10" stroke="currentColor" strokeWidth="1.4" />
      <line x1="14" y1="2" x2="14" y2="18" stroke="currentColor" strokeWidth="1.4" />
      <path
        d="M8 10 L3.5 15.5 M3.5 15.5 H7 M3.5 15.5 V12"
        stroke="currentColor"
        strokeWidth="1.6"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  );
}

/**
 * Revit-style Spot Coordinate icon: open crosshair target circle + angled leader line.
 */
export function SpotCoordinateIcon({ className = "h-4 w-4 shrink-0" }: { className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="none" className={className} aria-hidden="true">
      <circle cx="14" cy="10" r="5.8" fill="#FFFFFF" stroke="currentColor" strokeWidth="1.6" />
      <line x1="5.5" y1="10" x2="22" y2="10" stroke="currentColor" strokeWidth="1.5" />
      <line x1="14" y1="2" x2="14" y2="18" stroke="currentColor" strokeWidth="1.5" />
      <path d="M8.5 10 L4 15.5" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" />
    </svg>
  );
}

export interface SpotAnnotationsOverlayProps {
  lang: "th" | "en";
  annotations: readonly SpotAnnotation[];
  unit: SpotUnit;
  notation: SpotCoordNotation;
  activeTool: MeasureToolMode;
  storeys?: readonly IfcStoreyInfo[];
  spotElsRef: React.MutableRefObject<Map<string, HTMLDivElement>>;
  liveSpotElRef: React.RefObject<HTMLDivElement | null>;
  liveSpotMainElRef: React.RefObject<HTMLDivElement | null>;
  liveSpotSubElRef: React.RefObject<HTMLDivElement | null>;
  onRemove: (id: string) => void;
  onCopied?: (text: string) => void;
}

export function SpotAnnotationsOverlay({
  lang,
  annotations,
  unit,
  notation,
  activeTool,
  storeys,
  spotElsRef,
  liveSpotElRef,
  liveSpotMainElRef,
  liveSpotSubElRef,
  onRemove,
  onCopied,
}: SpotAnnotationsOverlayProps) {
  const isTH = lang === "th";
  const [copiedId, setCopiedId] = useState<string | null>(null);
  const spotToolActive = activeTool === "elevation" || activeTool === "coordinate";

  const handleCopy = (ann: SpotAnnotation) => {
    const relStorey = storeys
      ? formatRelativeStoreyElevation(ann.bimMeters.z, storeys, unit) ?? ann.storeyRelativeLabel
      : ann.storeyRelativeLabel;
    const text = formatSpotCopyText(
      relStorey ? { ...ann, storeyRelativeLabel: relStorey } : ann,
      unit,
      notation
    );
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      navigator.clipboard.writeText(text).catch(() => {});
    }
    setCopiedId(ann.id);
    window.setTimeout(() => {
      setCopiedId((cur) => (cur === ann.id ? null : cur));
    }, 1500);
    onCopied?.(text);
  };

  return (
    <div className="pointer-events-none absolute inset-0 z-[15] overflow-hidden">
      {annotations.map((ann) => {
        const isElev = ann.kind === "elevation";
        const mainText = formatSpotMainText(ann.kind, ann.bimMeters, unit, notation);
        const relStorey = storeys
          ? formatRelativeStoreyElevation(ann.bimMeters.z, storeys, unit) ?? ann.storeyRelativeLabel
          : ann.storeyRelativeLabel;
        const subParts = [ann.elementLabel, relStorey, ann.gridLabel].filter(
          (part): part is string => Boolean(part && part.trim())
        );
        const subText = subParts.join(" · ");
        const isCopied = copiedId === ann.id;
        const leaderStroke = isElev ? "#B45309" : "#0369A1";

        return (
          <div
            key={ann.id}
            ref={(el) => {
              if (el) spotElsRef.current.set(ann.id, el);
              else spotElsRef.current.delete(ann.id);
            }}
            style={{ left: 0, top: 0, display: "none" }}
            className="pointer-events-auto absolute will-change-transform"
          >
            {/* 8px Anchor Dot on 3D hit point */}
            <span
              className={`pointer-events-none absolute -left-1 -top-1 h-2 w-2 rounded-full border-[1.5px] border-white shadow ${
                isElev ? "bg-bim-warn" : "bg-bim-brand"
              }`}
              aria-hidden
            />
            {/* Angled Leader Line */}
            <svg
              viewBox="0 0 24 28"
              className="pointer-events-none absolute left-0 -top-7 h-7 w-6 overflow-visible"
              aria-hidden="true"
            >
              <polyline
                points="0,28 11,4 22,4"
                fill="none"
                stroke={leaderStroke}
                strokeWidth="1.6"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
            </svg>
            {/* Frosted Callout Card */}
            <div
              className={`absolute -top-[46px] left-5 inline-flex items-center gap-1.5 whitespace-nowrap rounded-md border border-bim-lineStrong border-l-[3px] bg-white/95 py-1 pl-2 pr-1.5 shadow-md backdrop-blur-md transition-colors hover:border-bim-brand ${
                isElev ? "border-l-bim-warn" : "border-l-bim-brand"
              }`}
            >
              <span className={isElev ? "text-bim-warn" : "text-bim-brand"}>
                {isElev ? (
                  <SpotElevationIcon className="h-4 w-4 shrink-0" />
                ) : (
                  <SpotCoordinateIcon className="h-4 w-4 shrink-0" />
                )}
              </span>
              <div className="flex flex-col leading-tight">
                <span className="font-mono text-[11px] font-bold tabular-nums text-bim-ink">
                  {mainText}
                </span>
                {subText && (
                  <span className="max-w-[230px] truncate text-[9.5px] font-semibold text-bim-ink3">
                    {subText}
                  </span>
                )}
              </div>
              <div className="ml-0.5 flex items-center gap-0.5 border-l border-bim-line pl-1">
                <RichTooltip
                  layout="contents"
                  title={isTH ? "คัดลอกค่า" : "Copy value"}
                  description={
                    isTH
                      ? "คัดลอกค่าระดับ/พิกัดนี้ไปยังคลิปบอร์ดสำหรับวางในรายงานหรือคอมเมนต์"
                      : "Copy this elevation or coordinate readout to the clipboard."
                  }
                  hint={isCopied ? (isTH ? "คัดลอกเรียบร้อยแล้ว" : "Copied!") : undefined}
                >
                  <button
                    type="button"
                    onClick={(ev) => {
                      ev.stopPropagation();
                      handleCopy(ann);
                    }}
                    aria-label={isTH ? `คัดลอก ${mainText}` : `Copy ${mainText}`}
                    className={`inline-flex h-5 w-5 cursor-pointer items-center justify-center rounded transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                      isCopied
                        ? "bg-bim-successSoft text-bim-success"
                        : "text-bim-ink3 hover:bg-bim-brandSoft hover:text-bim-brandDark"
                    }`}
                  >
                    {isCopied ? <Check className="h-3 w-3" strokeWidth={2.3} /> : <Copy className="h-3 w-3" strokeWidth={2} />}
                  </button>
                </RichTooltip>
                <RichTooltip
                  layout="contents"
                  title={isTH ? "ลบป้ายนี้" : "Remove tag"}
                  description={isTH ? "เอาป้ายวัดนี้ออกจากหน้าจอ 3D" : "Remove this pinned spot tag from the 3D view."}
                >
                  <button
                    type="button"
                    onClick={(ev) => {
                      ev.stopPropagation();
                      onRemove(ann.id);
                    }}
                    aria-label={isTH ? "ลบป้ายนี้" : "Remove spot tag"}
                    className="inline-flex h-5 w-5 cursor-pointer items-center justify-center rounded text-bim-ink3 transition-colors duration-150 hover:bg-bim-dangerSoft hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <X className="h-3 w-3" strokeWidth={2.3} />
                  </button>
                </RichTooltip>
              </div>
            </div>
          </div>
        );
      })}

      {/* 60fps GPU Live Hover Preview Cursor */}
      {spotToolActive && (
        <div
          ref={liveSpotElRef}
          className="pointer-events-none absolute left-0 top-0 z-30 will-change-transform"
          style={{ opacity: 0, transform: "translate3d(-9999px, -9999px, 0)" }}
        >
          <span
            className={`absolute -left-1 -top-1 h-2 w-2 rounded-full border border-white shadow ${
              activeTool === "elevation" ? "bg-amber-400" : "bg-sky-400"
            }`}
          />
          <div className="inline-flex translate-x-3 -translate-y-9 items-center gap-1.5 whitespace-nowrap rounded-md bg-slate-900/90 px-2.5 py-1 text-white shadow-lg backdrop-blur-md">
            <span className={activeTool === "elevation" ? "text-amber-400" : "text-sky-400"}>
              {activeTool === "elevation" ? (
                <SpotElevationIcon className="h-4 w-4 shrink-0" />
              ) : (
                <SpotCoordinateIcon className="h-4 w-4 shrink-0" />
              )}
            </span>
            <div className="flex flex-col leading-tight">
              <div
                ref={liveSpotMainElRef}
                className="font-mono text-[11px] font-bold tabular-nums text-white"
              />
              <div
                ref={liveSpotSubElRef}
                className="max-w-[230px] truncate text-[9.5px] font-medium text-slate-300"
              />
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

function drawRoundedRectPath(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  w: number,
  h: number,
  r: number
) {
  const radius = Math.min(r, w / 2, h / 2);
  ctx.beginPath();
  ctx.moveTo(x + radius, y);
  ctx.lineTo(x + w - radius, y);
  ctx.quadraticCurveTo(x + w, y, x + w, y + radius);
  ctx.lineTo(x + w, y + h - radius);
  ctx.quadraticCurveTo(x + w, y + h, x + w - radius, y + h);
  ctx.lineTo(x + radius, y + h);
  ctx.quadraticCurveTo(x, y + h, x, y + h - radius);
  ctx.lineTo(x, y + radius);
  ctx.quadraticCurveTo(x, y, x + radius, y);
  ctx.closePath();
}

export interface CompositedSpotItem {
  x: number;
  y: number;
  kind: SpotKind;
  mainText: string;
  subText?: string;
}

/**
 * Composites pinned Spot Elevation / Spot Coordinate tags cleanly onto the rendered WebGL snapshot
 * so Capture After images include the exact elevation/coordinate callouts seen in the viewport.
 */
export function compositeSpotAnnotationsOnImage(
  sourceCanvas: HTMLCanvasElement,
  items: ReadonlyArray<CompositedSpotItem>
): string {
  if (!items || items.length === 0) {
    return sourceCanvas.toDataURL("image/png");
  }

  const out = document.createElement("canvas");
  out.width = sourceCanvas.width;
  out.height = sourceCanvas.height;
  const ctx = out.getContext("2d");
  if (!ctx) {
    return sourceCanvas.toDataURL("image/png");
  }

  ctx.drawImage(sourceCanvas, 0, 0);

  const scaleX = sourceCanvas.clientWidth > 0 ? sourceCanvas.width / sourceCanvas.clientWidth : 1;
  const scaleY = sourceCanvas.clientHeight > 0 ? sourceCanvas.height / sourceCanvas.clientHeight : 1;
  const scale = Math.max(0.75, Math.min(2.5, (scaleX + scaleY) * 0.5));

  for (const item of items) {
    const px = item.x * scaleX;
    const py = item.y * scaleY;
    const isElev = item.kind === "elevation";
    const accent = isElev ? "#B45309" : "#0369A1";

    // Leader polyline
    const elbowX = px + 11 * scale;
    const elbowY = py - 24 * scale;
    const endX = px + 22 * scale;

    ctx.save();
    ctx.strokeStyle = accent;
    ctx.lineWidth = 1.8 * scale;
    ctx.lineCap = "round";
    ctx.lineJoin = "round";
    ctx.beginPath();
    ctx.moveTo(px, py);
    ctx.lineTo(elbowX, elbowY);
    ctx.lineTo(endX, elbowY);
    ctx.stroke();

    // Anchor dot
    ctx.fillStyle = accent;
    ctx.strokeStyle = "#FFFFFF";
    ctx.lineWidth = 1.6 * scale;
    ctx.beginPath();
    ctx.arc(px, py, 4 * scale, 0, Math.PI * 2);
    ctx.fill();
    ctx.stroke();

    // Measure card text
    const mainFont = `700 ${Math.round(11.5 * scale)}px "JetBrains Mono", Consolas, monospace`;
    const subFont = `600 ${Math.round(9.5 * scale)}px "Plus Jakarta Sans", "Noto Sans Thai", "Segoe UI", sans-serif`;
    ctx.font = mainFont;
    const mainW = ctx.measureText(item.mainText).width;
    let subW = 0;
    if (item.subText) {
      ctx.font = subFont;
      subW = Math.min(240 * scale, ctx.measureText(item.subText).width);
    }

    const padX = 8 * scale;
    const padY = 5 * scale;
    const boxW = Math.max(mainW, subW) + padX * 2 + 5 * scale;
    const boxH = item.subText ? 34 * scale : 22 * scale;
    const boxX = Math.min(out.width - boxW - 6 * scale, Math.max(6 * scale, endX - 2 * scale));
    const boxY = Math.max(6 * scale, elbowY - boxH * 0.55);

    ctx.shadowColor = "rgba(15, 23, 42, 0.2)";
    ctx.shadowBlur = 8 * scale;
    ctx.shadowOffsetY = 2 * scale;
    drawRoundedRectPath(ctx, boxX, boxY, boxW, boxH, 6 * scale);
    ctx.fillStyle = "rgba(255, 255, 255, 0.96)";
    ctx.fill();

    ctx.shadowColor = "transparent";
    ctx.strokeStyle = "#CBD5E1";
    ctx.lineWidth = 1 * scale;
    ctx.stroke();

    // Colored left accent stripe
    ctx.fillStyle = accent;
    drawRoundedRectPath(ctx, boxX, boxY, 3.5 * scale, boxH, 2 * scale);
    ctx.fill();

    // Text content
    const textX = boxX + padX + 3 * scale;
    ctx.fillStyle = "#0F172A";
    ctx.font = mainFont;
    ctx.textBaseline = "top";
    ctx.fillText(item.mainText, textX, boxY + padY);

    if (item.subText) {
      ctx.fillStyle = "#64748B";
      ctx.font = subFont;
      ctx.fillText(item.subText, textX, boxY + padY + 14 * scale, 240 * scale);
    }
    ctx.restore();
  }

  return out.toDataURL("image/png");
}
