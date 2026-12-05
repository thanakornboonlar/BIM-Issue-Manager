"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useCallback, useEffect, useMemo, useState } from "react";
import { ImageOff, Check, Eye, ImageIcon, MapPin, Trash2, X, ZoomIn } from "lucide-react";
import { issueMediaSource } from "@/lib/issue-media-client";
import type { ImageRole, IssueImageEntry } from "@/lib/types";

interface BeforeAfterWipeProps {
  issueTitle: string;
  images: IssueImageEntry[];
  canClose: boolean;
  canAttachAfter?: boolean;
  isDemo?: boolean;
  onAttachAfter: (dataUrl?: string) => void;
  onSetImageRole?: (imageId: string, role: ImageRole) => void;
  onDeleteImage?: (imageId: string) => void;
  onApproveClose: () => void;
  lang: "th" | "en";
}

function IssueSnapshotImage({ src, alt, className, onClick, lang }: {
  src: string;
  alt: string;
  className: string;
  onClick?: () => void;
  lang: "th" | "en";
}) {
  const [result, setResult] = useState<{ src: string; failed: boolean }>();
  const checkCachedImage = useCallback((image: HTMLImageElement | null) => {
    if (image?.complete) setResult({ src, failed: image.naturalWidth === 0 });
  }, [src]);
  const loading = !src.startsWith("data:") && result?.src !== src;
  if (result?.src === src && result.failed) {
    return (
      <div role="status" className="flex h-full w-full items-center justify-center gap-2 rounded border border-bim-line bg-bim-surfaceAlt px-2 text-center text-xs text-bim-ink2">
        <ImageOff size={16} aria-hidden="true" />
        {lang === "th" ? "โหลดรูปไม่สำเร็จ" : "Could not load image"}
      </div>
    );
  }
  return (
    <div className="relative h-full w-full">
      {loading && <div aria-hidden="true" className="absolute inset-0 bg-bim-surfaceAlt motion-safe:animate-pulse" />}
      <img
        ref={checkCachedImage}
        src={src}
        alt={alt}
        decoding="async"
        onLoad={() => setResult({ src, failed: false })}
        onError={() => setResult({ src, failed: true })}
        onClick={onClick}
        className={`${className} ${loading ? "opacity-0" : ""}`}
      />
    </div>
  );
}

export function BeforeAfterWipe({
  issueTitle,
  images,
  canClose,
  canAttachAfter = true,
  isDemo = false,
  onAttachAfter,
  onSetImageRole,
  onDeleteImage,
  onApproveClose,
  lang,
}: BeforeAfterWipeProps) {
  const [wipePct, setWipePct] = useState(52);
  const [activeIdx, setActiveIdx] = useState(0);
  const [selectedThumbId, setSelectedThumbId] = useState<string | null>(null);
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null);
  const isTH = lang === "th";

  const orderedImages = useMemo(
    () => [...images].sort((a, b) => a.displayOrder - b.displayOrder),
    [images]
  );

  const selectedThumb = useMemo(
    () => orderedImages.find((i) => i.id === selectedThumbId) ?? orderedImages[0] ?? null,
    [orderedImages, selectedThumbId]
  );

  const afterImg = useMemo(
    () => images.find((i) => i.imageRole === "After"),
    [images]
  );

  const beforeCandidates = useMemo(() => {
    const rest = images.filter((i) => i.id !== afterImg?.id);
    rest.sort((a, b) => {
      if (a.imageRole === "Before" && b.imageRole !== "Before") return -1;
      if (a.imageRole !== "Before" && b.imageRole === "Before") return 1;
      return a.displayOrder - b.displayOrder;
    });
    return rest;
  }, [images, afterImg]);

  const beforeImg =
    beforeCandidates[Math.min(activeIdx, Math.max(0, beforeCandidates.length - 1))];

  const beforeSrc = issueMediaSource(beforeImg);
  const afterSrc = issueMediaSource(afterImg);
  const compareMode = Boolean(afterImg && (afterSrc || isDemo));

  useEffect(() => {
    if (!lightboxUrl) return;
    const onKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") setLightboxUrl(null);
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [lightboxUrl]);

  useEffect(() => {
    if (!canAttachAfter) return;
    const onPaste = (ev: ClipboardEvent) => {
      const target = ev.target as HTMLElement | null;
      if (target && (target.tagName === "INPUT" || target.tagName === "TEXTAREA")) return;
      const items = ev.clipboardData?.items;
      if (!items) return;
      for (const item of Array.from(items)) {
        if (item.type.startsWith("image/")) {
          const blob = item.getAsFile();
          if (!blob) continue;
          const reader = new FileReader();
          reader.onload = () => {
            if (typeof reader.result === "string") {
              onAttachAfter(reader.result);
            }
          };
          reader.readAsDataURL(blob);
          ev.preventDefault();
          break;
        }
      }
    };
    window.addEventListener("paste", onPaste);
    return () => window.removeEventListener("paste", onPaste);
  }, [canAttachAfter, onAttachAfter]);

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
          {compareMode
            ? isTH
              ? "เปรียบเทียบ Before / After (Wipe Slider)"
              : "Before / After Wipe Compare"
            : isTH
              ? `ภาพถ่าย Viewpoint (${images.length})`
              : `Issue Snapshot (${images.length})`}
        </span>
        <div className="flex items-center gap-1.5">
          {beforeSrc && (
            <RichTooltip layout="contents" title={isTH ? "ขยายดูภาพเต็มจอ" : "Zoom full image"}
              description={isTH ? "ตรวจภาพที่เลือกแบบเต็มจอ" : "Inspect the selected snapshot at full size."} hint={isTH ? "กด Esc เพื่อกลับไปดูภาพเปรียบเทียบ" : "Press Esc to return to the comparison."}>
              <button
                type="button"
                onClick={() => setLightboxUrl(beforeSrc ?? null)}
                className="inline-flex h-7 items-center gap-1 rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
                aria-label={isTH ? "ขยายดูภาพเต็มจอ" : "Zoom full image"}
              >
                <ZoomIn size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ขยาย" : "Zoom"}
              </button>
            </RichTooltip>
          )}
          {afterImg ? (
            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
              <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> B / A Ready
            </span>
          ) : canAttachAfter ? (
            <RichTooltip layout="contents" title={isTH ? "เลือกไฟล์ภาพ หรือกด Ctrl+V เพื่อวางภาพจาก Clipboard" : "Choose image file or press Ctrl+V to paste"}
              description={isTH ? "แนบรูปเข้ากับประเด็นนี้" : "Attach a photo to this issue."} hint={isTH ? "วางรูปด้วย Ctrl+V ได้" : "Paste an image with Ctrl+V."}>
              <label
                className="cursor-pointer rounded bg-bim-brand px-2 py-0.5 text-[10px] font-semibold text-white hover:bg-bim-brandDark"
              >
                + {isTH ? "แนบรูป After (Ctrl+V)" : "Attach After (Ctrl+V)"}
                <input type="file" accept="image/*" className="hidden" onChange={handleFileChange} />
              </label>
            </RichTooltip>
          ) : (
            <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-semibold text-bim-ink3">
              <Eye size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "อ่านอย่างเดียว" : "Read-Only"}
            </span>
          )}
        </div>
      </div>

      {!compareMode ? (
        <div className="relative h-52 w-full select-none overflow-hidden rounded-md border border-bim-lineStrong bg-[#0F172A]">
          {beforeSrc ? (
            <>
              <span className="absolute left-2 top-2 z-10 rounded bg-bim-brand/95 px-2 py-0.5 text-[10px] font-bold text-white shadow-sm">
                {beforeImg?.imageRole === "Before" ? "BEFORE" : `VIEWPOINT ${activeIdx + 1}`}
              </span>
              <IssueSnapshotImage lang={lang}
                src={beforeSrc}
                alt={issueTitle}
                onClick={() => setLightboxUrl(beforeSrc ?? null)}
                className="h-full w-full cursor-zoom-in object-contain"
              />
            </>
          ) : isDemo ? (
            <>
              <span className="absolute left-2 top-2 z-10 rounded bg-bim-brand/95 px-2 py-0.5 text-[10px] font-bold text-white">
                BEFORE
              </span>
              <svg viewBox="0 0 360 170" className="h-full w-full">
                <rect width="360" height="170" fill="#231418" />
                <rect x="36" y="34" width="288" height="26" rx="3" fill="#64748B" />
                <rect x="36" y="42" width="288" height="18" rx="4" fill="#DC2626" opacity="0.92" />
                <circle cx="180" cy="51" r="22" fill="none" stroke="#FACC15" strokeWidth="2.5" strokeDasharray="4 3" />
                <text x="180" y="114" textAnchor="middle" fill="#FCA5A5" fontSize="9.5" fontWeight="700">
                  {beforeImg?.caption || "CLASH DETECTED (BEFORE)"}
                </text>
              </svg>
            </>
          ) : (
            <div className="flex h-full flex-col items-center justify-center gap-1 bg-bim-surfaceAlt px-4 text-center text-xs text-bim-ink3">
              <span className="text-lg"><ImageIcon size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /></span>
              <span className="font-semibold text-bim-ink2">
                {isTH ? "ไม่มีรูปภาพแนบในประเด็นนี้" : "No snapshot attached"}
              </span>
              <span className="text-[10.5px]">
                {isTH ? "สามารถอัปโหลดรูป After เพื่อยืนยันการแก้ไขได้" : "Attach an After image to verify fix"}
              </span>
            </div>
          )}
        </div>
      ) : (
        <>
          <div className="relative h-52 w-full select-none overflow-hidden rounded-md border border-bim-lineStrong bg-bim-ink">
            <span className="absolute left-2 top-2 z-10 rounded bg-bim-brand/95 px-2 py-0.5 text-[10px] font-bold text-white">
              BEFORE
            </span>
            <span className="absolute right-2 top-2 z-10 rounded bg-bim-success/95 px-2 py-0.5 text-[10px] font-bold text-white">
              AFTER <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
            </span>

            {/* AFTER FULL LAYER */}
            <div className="absolute inset-0 flex items-center justify-center bg-[#0F291E]">
              {afterSrc ? (
                <IssueSnapshotImage lang={lang}
                  src={afterSrc}
                  alt="After fix"
                  onClick={() => setLightboxUrl(afterSrc ?? null)}
                  className="h-full w-full cursor-zoom-in object-contain"
                />
              ) : (
                <svg viewBox="0 0 360 170" className="h-full w-full">
                  <rect width="360" height="170" fill="#0F291E" />
                  <rect x="36" y="34" width="288" height="26" rx="3" fill="#64748B" />
                  <text x="180" y="51" textAnchor="middle" fill="#FFF" fontSize="10" fontWeight="700">
                    RC BEAM B2B
                  </text>
                  <rect x="36" y="92" width="288" height="18" rx="4" fill="#16A34A" />
                  <text x="180" y="105" textAnchor="middle" fill="#FFF" fontSize="9.5" fontWeight="700">
                    {afterImg?.caption || "VERIFIED CLEARANCE"}
                  </text>
                </svg>
              )}
            </div>

            {/* BEFORE CLIPPED LAYER */}
            <div
              className="absolute inset-0 flex items-center justify-center bg-[#231418]"
              style={{ clipPath: `inset(0 ${100 - wipePct}% 0 0)` }}
            >
              {beforeSrc ? (
                <IssueSnapshotImage lang={lang} src={beforeSrc} alt={issueTitle} className="h-full w-full object-contain" />
              ) : isDemo ? (
                <svg viewBox="0 0 360 170" className="h-full w-full">
                  <rect width="360" height="170" fill="#231418" />
                  <rect x="36" y="34" width="288" height="26" rx="3" fill="#64748B" />
                  <rect x="36" y="42" width="288" height="18" rx="4" fill="#DC2626" opacity="0.92" />
                  <circle cx="180" cy="51" r="22" fill="none" stroke="#FACC15" strokeWidth="2.5" strokeDasharray="4 3" />
                  <text x="180" y="114" textAnchor="middle" fill="#FCA5A5" fontSize="9.5" fontWeight="700">
                    {beforeImg?.caption || "CLASH DETECTED (BEFORE)"}
                  </text>
                </svg>
              ) : null}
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
        </>
      )}

      {orderedImages.length > 0 && (
        <div className="mt-2">
          <div className="flex flex-wrap gap-1.5">
            {orderedImages.map((img, i) => {
              const isSelected = selectedThumb?.id === img.id;
              const roleBadge =
                img.imageRole === "Before"
                  ? { label: "BEFORE", cls: "bg-bim-dangerSoft text-bim-danger" }
                  : img.imageRole === "After"
                    ? { label: "AFTER", cls: "bg-bim-successSoft text-bim-success" }
                    : { label: "REF", cls: "bg-bim-neutralSoft text-bim-ink2" };
              const beforePos = beforeCandidates.findIndex((c) => c.id === img.id);

              return (
                <RichTooltip layout="contents" key={img.id} title={isTH ? `เลือกภาพที่ ${i + 1}` : `Select snapshot ${i + 1}`}
                  description={isTH ? "เลือกภาพนี้เพื่อเปรียบเทียบหรือแก้ไข" : "Select this snapshot for comparison or editing."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => {
                      setSelectedThumbId(img.id);
                      if (beforePos >= 0) setActiveIdx(beforePos);
                    }}
                    className={`flex w-[74px] flex-col gap-0.5 overflow-hidden rounded border p-0.5 text-left ${
                      isSelected
                        ? "border-bim-brand bg-bim-brandSoft/40 ring-1 ring-bim-brand"
                        : "border-bim-lineStrong bg-bim-surfaceAlt opacity-85 hover:opacity-100"
                    }`}
                  >
                    <span className={`block w-full rounded px-1 py-0.2 text-center text-[8.5px] font-bold ${roleBadge.cls}`}>
                      {img.imageRole === "After" && <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{roleBadge.label}
                    </span>
                    {issueMediaSource(img) ? (
                      <img loading="lazy" src={issueMediaSource(img)} alt={`Shot ${i + 1}`} className="h-9 w-full rounded object-cover" />
                    ) : (
                      <span className="flex h-9 w-full items-center justify-center rounded bg-bim-ink text-[10px] font-semibold text-white">
                        #{i + 1}
                      </span>
                    )}
                  </button>
                </RichTooltip>
              );
            })}
          </div>

          {canAttachAfter && selectedThumb && (onSetImageRole || onDeleteImage) && (
            <div className="mt-1.5 flex flex-wrap items-center gap-1">
              {onSetImageRole && (
                <>
                  <RichTooltip layout="contents" title={isTH ? "ตั้งเป็น Before" : "Set Before"}
                    description={isTH ? "ใช้ภาพที่เลือกเป็นภาพก่อนแก้" : "Use the selected photo as the Before snapshot."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => onSetImageRole(selectedThumb.id, "Before")}
                      className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
                        selectedThumb.imageRole === "Before"
                          ? "border-bim-danger bg-bim-dangerSoft text-bim-danger"
                          : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand"
                      }`}
                    >
                      <MapPin size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ตั้งเป็น Before" : "Set Before"}
                    </button>
                  </RichTooltip>
                  <RichTooltip layout="contents" title={isTH ? "ตั้งเป็น After" : "Set After"}
                    description={isTH ? "ใช้ภาพที่เลือกเป็นภาพหลังแก้" : "Use the selected photo as the After snapshot."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => onSetImageRole(selectedThumb.id, "After")}
                      className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
                        selectedThumb.imageRole === "After"
                          ? "border-bim-success bg-bim-successSoft text-bim-success"
                          : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand"
                      }`}
                    >
                      <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ตั้งเป็น After" : "Set After"}
                    </button>
                  </RichTooltip>
                </>
              )}
              {onDeleteImage && (
                <RichTooltip layout="contents" title={isTH ? "ลบรูปที่เลือก" : "Delete selected photo"}
                  description={isTH ? "ลบภาพที่เลือกออกจากประเด็นนี้" : "Remove the selected snapshot from this issue."} hint={isTH ? "ตรวจภาพย่อที่เลือกก่อนลบ" : "Check which thumbnail is selected before deleting."}>
                  <button
                    type="button"
                    onClick={() => onDeleteImage(selectedThumb.id)}
                    className="ml-auto rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                    aria-label={isTH ? "ลบรูปที่เลือก" : "Delete selected photo"}
                  >
                    <Trash2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ลบรูป" : "Delete"}
                  </button>
                </RichTooltip>
              )}
            </div>
          )}
        </div>
      )}

      <div className="mt-1.5 flex items-center justify-between gap-2 text-[11px] text-bim-ink2">
        <span className="truncate">
          {beforeImg?.caption ||
            (beforeImg?.imageRole === "Before"
              ? isTH
                ? "ภาพก่อนแก้ไข (Before)"
                : "Initial Snapshot (Before)"
              : images.length > 0
                ? isTH
                  ? `ภาพที่ ${activeIdx + 1} จาก ${beforeCandidates.length}`
                  : `Snapshot ${activeIdx + 1} of ${beforeCandidates.length}`
                : "")}
        </span>
        {canClose && afterImg && (
          <RichTooltip layout="contents" title={isTH ? "อนุมัติและปิด" : "Approve & Close"}
            description={isTH ? "อนุมัติและปิดประเด็นนี้" : "Approve the issue and close it."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={onApproveClose}
              className="inline-flex h-8 shrink-0 items-center gap-1 rounded-md bg-bim-brand px-2.5 text-xs font-bold text-white hover:bg-bim-brandDark"
            >
              <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "อนุมัติและปิด" : "Approve & Close"}
            </button>
          </RichTooltip>
        )}
      </div>

      {lightboxUrl && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/80 p-4"
          onClick={() => setLightboxUrl(null)}
        >
          <div
            className="relative max-h-[92vh] max-w-5xl overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-ink p-2 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
              description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button aria-label={isTH ? "ปิด" : "Close"}
                type="button"
                onClick={() => setLightboxUrl(null)}
                className="absolute right-3 top-3 z-10 rounded-full bg-black/75 px-2.5 py-1 text-xs font-bold text-white hover:bg-black"
              >
                <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ปิด" : "Close"}
              </button>
            </RichTooltip>
            <img src={lightboxUrl} alt={issueTitle} className="max-h-[86vh] w-auto max-w-full object-contain" />
          </div>
        </div>
      )}
    </div>
  );
}
