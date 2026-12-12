"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import { IssueMediaImage } from "@/components/ui/IssueMediaImage";
import React, { useEffect, useMemo, useRef, useState } from "react";
import { Camera, Check, ChevronDown, ClipboardPaste, Eye, ImageIcon, MapPin, Trash2, Upload, X, ZoomIn } from "lucide-react";
import { issueMediaSource, sortIssueImagesBeforeFirst } from "@/lib/issue-media-client";
import type { ImageRole, IssueImageEntry } from "@/lib/types";

interface BeforeAfterWipeProps {
  issueTitle: string;
  images: IssueImageEntry[];
  canClose: boolean;
  canAttachAfter?: boolean;
  isDemo?: boolean;
  onAttachAfter: (dataUrl?: string) => void;
  onCaptureAfter?: () => void;
  onSetImageRole?: (imageId: string, role: ImageRole) => void;
  onDeleteImage?: (imageId: string) => void;
  onApproveClose: () => void;
  lang: "th" | "en";
  accessToken?: string | null;
}

export function BeforeAfterWipe({
  issueTitle,
  images,
  canClose,
  canAttachAfter = true,
  isDemo = false,
  onAttachAfter,
  onCaptureAfter,
  onSetImageRole,
  onDeleteImage,
  onApproveClose,
  lang,
  accessToken,
}: BeforeAfterWipeProps) {
  const [wipePct, setWipePct] = useState(52);
  const [activeIdx, setActiveIdx] = useState(0);
  const [selectedThumbId, setSelectedThumbId] = useState<string | null>(null);
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null);
  const [attachMenuOpen, setAttachMenuOpen] = useState(false);
  const [pasteHint, setPasteHint] = useState<string | null>(null);
  const splitMenuRef = useRef<HTMLDivElement | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const isTH = lang === "th";

  const orderedImages = useMemo(
    () => sortIssueImagesBeforeFirst(images),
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

  useEffect(() => {
    if (!attachMenuOpen) return;
    const onOutside = (ev: MouseEvent | PointerEvent) => {
      if (splitMenuRef.current && !splitMenuRef.current.contains(ev.target as Node)) {
        setAttachMenuOpen(false);
      }
    };
    const onKey = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") setAttachMenuOpen(false);
    };
    document.addEventListener("pointerdown", onOutside, true);
    window.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("pointerdown", onOutside, true);
      window.removeEventListener("keydown", onKey);
    };
  }, [attachMenuOpen]);

  useEffect(() => {
    if (!pasteHint) return;
    const timer = window.setTimeout(() => setPasteHint(null), 3500);
    return () => window.clearTimeout(timer);
  }, [pasteHint]);

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      onAttachAfter(typeof reader.result === "string" ? reader.result : undefined);
    };
    reader.readAsDataURL(file);
  };

  const handlePasteFromClipboardButton = async () => {
    try {
      const clipboard = navigator.clipboard as Clipboard & {
        read?: () => Promise<Array<{ types: readonly string[]; getType: (type: string) => Promise<Blob> }>>;
      };
      if (clipboard?.read) {
        const items = await clipboard.read();
        for (const item of items) {
          const imgType = item.types.find((t) => t.startsWith("image/"));
          if (!imgType) continue;
          const blob = await item.getType(imgType);
          const reader = new FileReader();
          reader.onload = () => {
            if (typeof reader.result === "string") {
              onAttachAfter(reader.result);
            }
          };
          reader.readAsDataURL(blob);
          return;
        }
      }
    } catch {
      // Clipboard API permission denied or unsupported; guide user to Ctrl+V shortcut
    }
    setPasteHint(
      isTH
        ? "กด Ctrl+V เพื่อวางภาพจาก Clipboard ได้ทันที"
        : "Press Ctrl+V to paste an image from your clipboard."
    );
  };

  const splitPrimaryLabel = afterImg
    ? isTH
      ? "แคปใหม่"
      : "Recapture"
    : isTH
      ? "แคป After"
      : "Capture After";

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <span className="min-w-0 truncate text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
          {compareMode
            ? isTH
              ? "เปรียบเทียบ Before / After"
              : "Before / After"
            : isTH
              ? `ภาพถ่าย Viewpoint (${images.length})`
              : `Viewpoint (${images.length})`}
        </span>
        <div className="flex shrink-0 items-center gap-1.5">
          {afterImg && (
            <span className="inline-flex shrink-0 items-center gap-0.5 rounded-full bg-bim-successSoft px-1.5 py-0.5 text-[10px] font-bold text-bim-success">
              <Check size={12} strokeWidth={2.2} className="inline-block shrink-0" aria-hidden /> B/A Ready
            </span>
          )}
          {canAttachAfter ? (
            <div ref={splitMenuRef} className="relative inline-flex shrink-0 items-stretch rounded-md shadow-xs">
              <RichTooltip
                layout="contents"
                title={
                  onCaptureAfter
                    ? isTH
                      ? "แคปมุมกล้อง 3D ปัจจุบันเป็นภาพ After"
                      : "Capture current 3D view as After"
                    : isTH
                      ? "แนบรูปภาพ After"
                      : "Attach After photo"
                }
                description={
                  onCaptureAfter
                    ? isTH
                      ? "ถ่ายภาพหน้าจอโมเดล 3D ปัจจุบันบันทึกเป็นภาพ After ของประเด็นนี้ทันที"
                      : "Captures the active 3D canvas as the After verification snapshot on this issue."
                    : isTH
                      ? "เลือกไฟล์ภาพหรือวางจาก Clipboard"
                      : "Choose an image file or paste from Clipboard."
                }
                hint={
                  onCaptureAfter
                    ? isTH
                      ? "จัดมุมกล้อง 3D ให้ตรงจุดแก้ไขแล้วคลิก หรือกด ▾ เพื่อแนบไฟล์/Ctrl+V"
                      : "Frame the fixed area in 3D then click, or click ▾ to upload / Ctrl+V."
                    : isTH
                      ? "วางรูปด้วย Ctrl+V ได้"
                      : "Paste an image with Ctrl+V."
                }
              >
                <button
                  type="button"
                  onClick={() => {
                    setAttachMenuOpen(false);
                    if (onCaptureAfter) onCaptureAfter();
                    else fileInputRef.current?.click();
                  }}
                  className="inline-flex h-7 cursor-pointer items-center gap-1 rounded-l-md bg-bim-brand px-2.5 text-[11px] font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <Camera size={13} strokeWidth={2} className="shrink-0" aria-hidden />
                  <span>{splitPrimaryLabel}</span>
                </button>
              </RichTooltip>
              {!attachMenuOpen ? (
                <RichTooltip
                  layout="contents"
                  align="right"
                  title={isTH ? "แนบไฟล์ภาพ หรือวางจาก Clipboard" : "Upload image or Paste (Ctrl+V)"}
                  description={
                    isTH
                      ? "เปิดตัวเลือกอัปโหลดไฟล์ภาพ (.png/.jpg) หรือวางภาพจาก Clipboard"
                      : "Choose an image file (.png/.jpg) or paste directly from your clipboard."
                  }
                  hint={isTH ? "สามารถกด Ctrl+V วางภาพได้ทันที" : "Press Ctrl+V anytime to paste an image."}
                >
                  <button
                    type="button"
                    aria-haspopup="menu"
                    aria-expanded={attachMenuOpen}
                    aria-label={isTH ? "ตัวเลือกแนบรูป After เพิ่มเติม" : "More After attachment options"}
                    onClick={() => setAttachMenuOpen((prev) => !prev)}
                    className="inline-flex h-7 w-6 cursor-pointer items-center justify-center rounded-r-md border-l border-white/25 bg-bim-brand text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <ChevronDown size={12} strokeWidth={2.3} aria-hidden />
                  </button>
                </RichTooltip>
              ) : (
                <button
                  type="button"
                  aria-haspopup="menu"
                  aria-expanded={attachMenuOpen}
                  aria-label={isTH ? "ตัวเลือกแนบรูป After เพิ่มเติม" : "More After attachment options"}
                  onClick={() => setAttachMenuOpen(false)}
                  className="inline-flex h-7 w-6 cursor-pointer items-center justify-center rounded-r-md border-l border-white/25 bg-bim-brandDark text-white transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <ChevronDown size={12} strokeWidth={2.3} className="rotate-180" aria-hidden />
                </button>
              )}

              {attachMenuOpen && (
                <div
                  role="menu"
                  className="absolute right-0 top-[calc(100%+4px)] z-30 min-w-[215px] rounded-lg border border-bim-lineStrong bg-bim-surface p-1 shadow-lg"
                >
                  <button
                    type="button"
                    role="menuitem"
                    onClick={() => {
                      setAttachMenuOpen(false);
                      fileInputRef.current?.click();
                    }}
                    className="flex w-full cursor-pointer items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-left text-[11.5px] font-semibold text-bim-ink transition-colors hover:bg-bim-brandSoft hover:text-bim-brandDark"
                  >
                    <span className="inline-flex items-center gap-1.5">
                      <Upload size={13} strokeWidth={2} className="shrink-0 text-bim-brand" aria-hidden />
                      <span>{isTH ? "เลือกไฟล์ภาพ After..." : "Upload After image..."}</span>
                    </span>
                    <span className="rounded border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] text-bim-ink3">
                      .png/.jpg
                    </span>
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    onClick={() => {
                      setAttachMenuOpen(false);
                      void handlePasteFromClipboardButton();
                    }}
                    className="flex w-full cursor-pointer items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-left text-[11.5px] font-semibold text-bim-ink transition-colors hover:bg-bim-brandSoft hover:text-bim-brandDark"
                  >
                    <span className="inline-flex items-center gap-1.5">
                      <ClipboardPaste size={13} strokeWidth={2} className="shrink-0 text-bim-brand" aria-hidden />
                      <span>{isTH ? "วางจาก Clipboard" : "Paste from Clipboard"}</span>
                    </span>
                    <span className="rounded border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] text-bim-ink3">
                      Ctrl+V
                    </span>
                  </button>
                </div>
              )}

              <input
                ref={fileInputRef}
                type="file"
                accept="image/*"
                className="hidden"
                onChange={handleFileChange}
              />
            </div>
          ) : !afterImg ? (
            <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-semibold text-bim-ink3">
              <Eye size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "อ่านอย่างเดียว" : "Read-Only"}
            </span>
          ) : null}
        </div>
      </div>

      {pasteHint && (
        <div
          role="status"
          className="mb-1.5 flex items-center justify-between gap-2 rounded border border-sky-200 bg-bim-brandSoft/70 px-2 py-1 text-[11px] font-medium text-bim-brandDark"
        >
          <span>{pasteHint}</span>
          <button
            type="button"
            onClick={() => setPasteHint(null)}
            aria-label={isTH ? "ปิดข้อความ" : "Dismiss"}
            className="cursor-pointer rounded p-0.5 hover:bg-white/60"
          >
            <X size={12} />
          </button>
        </div>
      )}

      {!compareMode ? (
        <div className="relative h-52 w-full select-none overflow-hidden rounded-md border border-bim-lineStrong bg-[#0F172A]">
          {beforeSrc ? (
            <>
              <span className="absolute left-2 top-2 z-10 rounded bg-bim-brand/95 px-2 py-0.5 text-[10px] font-bold text-white shadow-sm">
                {beforeImg?.imageRole === "Before" ? "BEFORE" : `VIEWPOINT ${activeIdx + 1}`}
              </span>
              <IssueMediaImage lang={lang} accessToken={accessToken}
                src={beforeSrc}
                alt={issueTitle}
                onClick={() => setLightboxUrl(beforeSrc ?? null)}
                className="h-full w-full cursor-zoom-in object-contain"
              />
              <RichTooltip layout="contents" side="top" align="left"
                title={isTH ? "ขยายดูภาพนี้เต็มจอ" : "Zoom image"}
                description={isTH ? "เปิดดูภาพมุมกล้องนี้แบบขยายเต็มหน้าจอ" : "Inspect this snapshot at full screen."}
                hint={isTH ? "กด Esc เพื่อปิดภาพขยาย" : "Press Esc to close the lightbox."}>
                <button
                  type="button"
                  onClick={() => setLightboxUrl(beforeSrc)}
                  aria-label={isTH ? (beforeImg?.imageRole === "Before" ? "ขยาย Before" : "ขยายรูป") : (beforeImg?.imageRole === "Before" ? "Zoom Before" : "Zoom image")}
                  className="absolute bottom-2 left-2 z-20 inline-flex h-[26px] cursor-pointer items-center gap-1 rounded-md border border-white/60 bg-white/90 px-2 text-[10px] font-bold text-bim-ink shadow-sm backdrop-blur-md transition-colors hover:border-bim-brand hover:bg-white hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <ZoomIn size={12} strokeWidth={2.1} aria-hidden />
                  <span>{isTH ? (beforeImg?.imageRole === "Before" ? "ขยาย Before" : "ขยายรูป") : (beforeImg?.imageRole === "Before" ? "Zoom Before" : "Zoom")}</span>
                </button>
              </RichTooltip>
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
                <IssueMediaImage lang={lang} accessToken={accessToken}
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
                <IssueMediaImage lang={lang} accessToken={accessToken} src={beforeSrc} alt={issueTitle} className="h-full w-full object-contain" />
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

            {beforeSrc && (
              <RichTooltip layout="contents" side="top" align="left"
                title={isTH ? "ขยายดูภาพ Before เต็มจอ" : "Zoom Before snapshot"}
                description={isTH ? "เปิดดูภาพก่อนแก้ไข (Before) แบบขยายเต็มจอ" : "Inspect the Before snapshot at full size."}
                hint={isTH ? "กด Esc เพื่อกลับไปเปรียบเทียบ" : "Press Esc to return to comparison."}>
                <button
                  type="button"
                  onClick={() => setLightboxUrl(beforeSrc)}
                  aria-label={isTH ? "ขยาย Before" : "Zoom Before"}
                  className="absolute bottom-2 left-2 z-20 inline-flex h-[26px] cursor-pointer items-center gap-1 rounded-md border border-white/60 bg-white/90 px-2 text-[10px] font-bold text-bim-ink shadow-sm backdrop-blur-md transition-colors hover:border-bim-brand hover:bg-white hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <ZoomIn size={12} strokeWidth={2.1} aria-hidden />
                  <span>{isTH ? "ขยาย Before" : "Zoom Before"}</span>
                </button>
              </RichTooltip>
            )}

            {afterSrc && (
              <RichTooltip layout="contents" side="top" align="right"
                title={isTH ? "ขยายดูภาพ After เต็มจอ" : "Zoom After snapshot"}
                description={isTH ? "เปิดดูภาพหลังแก้ไข (After) แบบขยายเต็มจอ" : "Inspect the After snapshot at full size."}
                hint={isTH ? "กด Esc เพื่อกลับไปเปรียบเทียบ" : "Press Esc to return to comparison."}>
                <button
                  type="button"
                  onClick={() => setLightboxUrl(afterSrc)}
                  aria-label={isTH ? "ขยาย After" : "Zoom After"}
                  className="absolute bottom-2 right-2 z-20 inline-flex h-[26px] cursor-pointer items-center gap-1 rounded-md border border-white/60 bg-white/90 px-2 text-[10px] font-bold text-bim-ink shadow-sm backdrop-blur-md transition-colors hover:border-bim-brand hover:bg-white hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <ZoomIn size={12} strokeWidth={2.1} aria-hidden />
                  <span>{isTH ? "ขยาย After" : "Zoom After"}</span>
                </button>
              </RichTooltip>
            )}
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
              const thumbSrc = issueMediaSource(img);

              return (
                <div key={img.id} className="group relative">
                  <RichTooltip layout="contents" title={isTH ? `เลือกภาพที่ ${i + 1}` : `Select snapshot ${i + 1}`}
                    description={isTH ? "เลือกภาพนี้เพื่อเปรียบเทียบหรือแก้ไข" : "Select this snapshot for comparison or editing."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      onClick={() => {
                        setSelectedThumbId(img.id);
                        if (beforePos >= 0) setActiveIdx(beforePos);
                      }}
                      className={`flex w-[74px] cursor-pointer flex-col gap-0.5 overflow-hidden rounded border p-0.5 text-left ${
                        isSelected
                          ? "border-bim-brand bg-bim-brandSoft/40 ring-1 ring-bim-brand"
                          : "border-bim-lineStrong bg-bim-surfaceAlt opacity-85 hover:opacity-100"
                      }`}
                    >
                      <span className={`block w-full rounded px-1 py-0.2 text-center text-[8.5px] font-bold ${roleBadge.cls}`}>
                        {img.imageRole === "After" && <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{roleBadge.label}
                      </span>
                      {thumbSrc ? (
                        <IssueMediaImage lang={lang} accessToken={accessToken} loading="lazy" src={thumbSrc} alt={`Shot ${i + 1}`} className="h-9 w-full rounded object-cover" />
                      ) : (
                        <span className="flex h-9 w-full items-center justify-center rounded bg-bim-ink text-[10px] font-semibold text-white">
                          #{i + 1}
                        </span>
                      )}
                    </button>
                  </RichTooltip>
                  {thumbSrc && (
                    <RichTooltip layout="contents" side="top"
                      title={isTH ? `ขยายดูภาพ ${roleBadge.label}` : `Zoom ${roleBadge.label}`}
                      description={isTH ? "เปิดดูภาพนี้แบบเต็มจอทันที" : "Open this thumbnail image at full screen."}
                      hint={isTH ? "กด Esc เพื่อปิดภาพขยาย" : "Press Esc to close."}>
                      <button
                        type="button"
                        onClick={(e) => {
                          e.stopPropagation();
                          setLightboxUrl(thumbSrc);
                        }}
                        aria-label={isTH ? `ขยายภาพ ${roleBadge.label} ที่ ${i + 1}` : `Zoom ${roleBadge.label} snapshot ${i + 1}`}
                        className="absolute bottom-1 right-1 z-10 inline-flex h-[18px] w-[18px] cursor-pointer items-center justify-center rounded border border-white/50 bg-slate-900/75 text-white opacity-0 transition-opacity hover:bg-bim-brand focus-visible:opacity-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 group-hover:opacity-100 motion-reduce:transition-none"
                      >
                        <ZoomIn size={10} strokeWidth={2.1} aria-hidden />
                      </button>
                    </RichTooltip>
                  )}
                </div>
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
            <IssueMediaImage lang={lang} accessToken={accessToken} src={lightboxUrl} alt={issueTitle} className="max-h-[86vh] w-auto max-w-full object-contain" />
          </div>
        </div>
      )}
    </div>
  );
}
