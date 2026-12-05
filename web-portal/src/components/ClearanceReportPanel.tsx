"use client";

import React, { useEffect, useMemo, useRef, useState } from "react";
import { flushSync } from "react-dom";
import { Box, Download, FileText, Printer, ChevronLeft, ChevronRight, X } from "lucide-react";
import { sortIssues } from "@/lib/issue-permissions";
import { hydrateIssueMediaDataUrls, issueMediaSource } from "@/lib/issue-media-client";
import type { BimIssueModel, IssueImageEntry } from "@/lib/types";
import { Button } from "./ui/Button";
import { StatusBadge } from "./ui/StatusBadge";
import { RichTooltip } from "./ui/RichTooltip";

interface ClearanceReportPanelProps {
  lang: "th" | "en";
  projectCode: string;
  projectName: string;
  issues: BimIssueModel[];
  onInspectIssue: (issueId: string) => void;
}

interface LightboxState {
  issueDisplayId: string;
  issueTitle: string;
  images: IssueImageEntry[];
  index: number;
}

function pickReportThumbnails(images: IssueImageEntry[] | undefined): {
  primary: IssueImageEntry | null;
  after: IssueImageEntry | null;
  all: IssueImageEntry[];
} {
  const valid = (images ?? [])
    .filter((img) => Boolean(issueMediaSource(img)))
    .slice()
    .sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0));
  if (valid.length === 0) {
    return { primary: null, after: null, all: [] };
  }
  const beforeImg =
    valid.find((img) => img.imageRole === "Before") ??
    valid.find((img) => img.imageRole !== "After") ??
    null;
  const afterImg = valid.find((img) => img.imageRole === "After") ?? null;
  const primary = beforeImg ?? afterImg ?? valid[0];
  const after = beforeImg && afterImg && afterImg.id !== beforeImg.id ? afterImg : null;
  return { primary, after, all: valid };
}

function formatImageRoleLabel(role: IssueImageEntry["imageRole"]): string {
  if (role === "Before") return "BEFORE";
  if (role === "After") return "AFTER";
  return "REF";
}

function escapeCsvCell(value: string): string {
  if (/[",\r\n]/.test(value)) {
    return `"${value.replace(/"/g, '""')}"`;
  }
  return value;
}

function serializeIssuesCsv(issues: BimIssueModel[]): string {
  const header = [
    "DisplayId",
    "Title",
    "Status",
    "Priority",
    "Level",
    "Assignee",
    "Location",
    "UpdatedAtUtc",
  ].join(",");

  const rows = issues.map((iss) =>
    [
      escapeCsvCell(iss.displayId || iss.id),
      escapeCsvCell(iss.title || ""),
      escapeCsvCell(iss.status || ""),
      escapeCsvCell(iss.priority || ""),
      escapeCsvCell(iss.level || ""),
      escapeCsvCell(iss.assignee || "Unassigned"),
      escapeCsvCell(iss.location || ""),
      escapeCsvCell(iss.updatedAtUtc || ""),
    ].join(",")
  );

  return [header, ...rows].join("\r\n");
}

export function ClearanceReportPanel({
  lang,
  projectCode,
  projectName,
  issues,
  onInspectIssue,
}: ClearanceReportPanelProps) {
  const isTH = lang === "th";
  const [lightbox, setLightbox] = useState<LightboxState | null>(null);
  const [printIssues, setPrintIssues] = useState<BimIssueModel[] | null>(null);
  const [printing, setPrinting] = useState(false);
  const [printError, setPrintError] = useState("");
  const reportRef = useRef<HTMLDivElement>(null);
  const sortedIssues = useMemo(() => sortIssues(printIssues ?? issues, "issueNo"), [issues, printIssues]);

  const openActiveCount = issues.filter(
    (i) => i.status === "Open" || i.status === "InProgress" || i.status === "Pending"
  ).length;
  const inReviewCount = issues.filter((i) => i.status === "InReview").length;
  const closedCount = issues.filter((i) => i.status === "Closed").length;

  useEffect(() => {
    if (!lightbox) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setLightbox(null);
      } else if (e.key === "ArrowLeft") {
        setLightbox((prev) =>
          prev && prev.images.length > 1
            ? { ...prev, index: (prev.index - 1 + prev.images.length) % prev.images.length }
            : prev
        );
      } else if (e.key === "ArrowRight") {
        setLightbox((prev) =>
          prev && prev.images.length > 1
            ? { ...prev, index: (prev.index + 1) % prev.images.length }
            : prev
        );
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [lightbox]);

  const openThumbnailLightbox = (
    iss: BimIssueModel,
    allImages: IssueImageEntry[],
    target: IssueImageEntry
  ) => {
    const idx = allImages.findIndex((x) => x.id === target.id);
    setLightbox({
      issueDisplayId: iss.displayId || iss.id,
      issueTitle: iss.title || "",
      images: allImages,
      index: idx >= 0 ? idx : 0,
    });
  };

  const handleDownloadCsv = () => {
    const csv = "\uFEFF" + serializeIssuesCsv(sortedIssues);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${projectCode || "bim"}-issues-report.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const handlePrint = async () => {
    setPrinting(true);
    setPrintError("");
    try {
      const hydrated = await hydrateIssueMediaDataUrls(issues, { imagesOnly: true });
      flushSync(() => setPrintIssues(hydrated));
      await Promise.all(Array.from(reportRef.current?.querySelectorAll("img") ?? []).map((img) => img.decode()));
      window.print();
    } catch {
      setPrintError(isTH ? "โหลดรูปไม่ครบสำหรับพิมพ์ กรุณาลองอีกครั้ง" : "Pictures could not be loaded for printing. Please retry.");
    } finally {
      setPrintIssues(null);
      setPrinting(false);
    }
  };

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface print:h-auto print:overflow-visible print:border-0">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5 print:hidden">
        <span className="inline-flex items-center gap-1.5 text-xs font-bold text-bim-ink">
          <FileText className="h-4 w-4 text-bim-brand" strokeWidth={2} />
          <span>{isTH ? "รายงานสรุปประเด็น 3D BIM Issues" : "3D BIM Issues Summary Report"}</span>
        </span>
        <div className="flex items-center gap-2">
          <RichTooltip layout="contents" title={isTH ? "ส่งออก CSV" : "Export CSV"}
            description={isTH ? "ดาวน์โหลดประเด็นที่แสดงในรายงานปัจจุบัน" : "Download the issues shown in the current report."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <Button
              variant="secondary"
              size="md"
              leftIcon={<Download className="h-4 w-4 shrink-0" strokeWidth={1.9} />}
              onClick={handleDownloadCsv}
            >
              Export CSV
            </Button>
          </RichTooltip>
          <RichTooltip
            align="right"
            title={isTH ? "พิมพ์รายงาน" : "Print report"}
            description={isTH ? "โหลดรูปก่อนเปิดหน้าพิมพ์" : "Load snapshots before opening the print dialog."}
            hint={isTH ? "เลือกบันทึกเป็น PDF ในหน้าพิมพ์ได้" : "Choose Save as PDF in the print dialog."}
          >
            <Button
              variant="primary"
              size="md"
              leftIcon={<Printer className="h-4 w-4 shrink-0" strokeWidth={1.9} />}
              disabled={printing}
              onClick={() => void handlePrint()}
            >
              {printing ? (isTH ? "กำลังโหลดรูป…" : "Loading pictures…") : (isTH ? "พิมพ์ / Export PDF" : "Print / PDF")}
            </Button>
          </RichTooltip>
        </div>
      </div>
      {printError && <p role="alert" className="px-4 py-2 text-xs text-bim-danger print:hidden">{printError}</p>}

      <div ref={reportRef} className="min-h-0 flex-1 overflow-y-auto bg-bim-canvas p-4 print:overflow-visible print:bg-white print:p-0">
        <div className="mx-auto max-w-6xl rounded-lg border border-bim-lineStrong bg-white p-6 shadow-sm print:max-w-none print:border-0 print:p-2 print:shadow-none">
          <div className="flex flex-wrap items-start justify-between gap-2 border-b-2 border-bim-brand pb-3">
            <div>
              <h2 className="text-base font-bold text-bim-ink">
                {projectCode} · {projectName} — BIM Clash &amp; Issue Report
              </h2>
              <div className="mt-0.5 text-xs text-bim-ink2">
                {isTH
                  ? "รายงานสรุปสถานะประเด็น 3D BIM Issue จากโมเดล .ifc และแพ็กเกจ .bimsync"
                  : "Unified 3D BIM Issue Tracking Status across .ifc and .bimsync"}
              </div>
            </div>
            <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {new Date().toISOString().slice(0, 10)}
            </span>
          </div>

          <div className="my-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
              <div className="text-[10px] font-bold uppercase text-bim-ink3">Total Issues</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-ink">{issues.length}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-dangerSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-danger">Open / Active</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-danger">{openActiveCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-goldSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-gold">In Review</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-gold">{inReviewCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-successSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-success">Closed</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-success">{closedCount}</div>
            </div>
          </div>

          <div className="overflow-x-auto">
            <h3 className="mb-2 text-xs font-bold uppercase text-bim-ink3">
              BIM Issues ({sortedIssues.length})
            </h3>
            <table className="w-full border-collapse text-left text-xs">
              <thead>
                <tr className="bg-[#0F172A] text-[11px] font-bold text-white">
                  <th className="px-3 py-2.5">ID</th>
                  <th className="px-3 py-2.5">{isTH ? "รูปภาพ" : "Snapshot"}</th>
                  <th className="px-3 py-2.5">Title</th>
                  <th className="px-3 py-2.5">Status</th>
                  <th className="px-3 py-2.5">Priority</th>
                  <th className="px-3 py-2.5">Level</th>
                  <th className="px-3 py-2.5">Assignee</th>
                  <th className="px-3 py-2.5 print:hidden">Action</th>
                </tr>
              </thead>
              <tbody>
                {sortedIssues.map((iss, idx) => {
                  const thumbs = pickReportThumbnails(iss.images);
                  return (
                    <tr
                      key={iss.id}
                      className={`break-inside-avoid align-top ${
                        idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"
                      }`}
                    >
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5 font-mono font-bold tabular-nums text-bim-brandDark">
                        {iss.displayId}
                      </td>
                      <td className="border-b border-bim-line px-3 py-2">
                        {thumbs.primary && thumbs.after ? (
                          <div className="flex items-center gap-1.5">
                            <RichTooltip layout="contents" title={isTH ? "คลิกเพื่อขยายภาพ Before" : "Click to zoom Before image"}
                              description={isTH ? "เปิดภาพ Before ในตัวดูภาพของรายงาน" : "Open the Before snapshot in the report viewer."} hint={isTH ? "กด Esc เพื่อปิดตัวดูภาพ" : "Press Esc to close the viewer."}>
                              <button
                                type="button"
                                onClick={() => openThumbnailLightbox(iss, thumbs.all, thumbs.primary!)}
                                aria-label={isTH ? "คลิกเพื่อขยายภาพ Before" : "Click to zoom Before image"}
                                className="group relative overflow-hidden rounded border border-bim-lineStrong bg-bim-surfaceAlt hover:border-bim-brand"
                              >
                                <img
                                  loading={printIssues ? "eager" : "lazy"}
                                  src={issueMediaSource(thumbs.primary)}
                                  alt={`${iss.displayId} Before`}
                                  className="h-[52px] w-[78px] object-cover transition-transform group-hover:scale-105"
                                />
                                <span className="absolute bottom-0.5 left-0.5 rounded bg-slate-900/80 px-1 py-0.5 text-[8px] font-bold leading-none text-white">
                                  BEFORE
                                </span>
                              </button>
                            </RichTooltip>
                            <RichTooltip layout="contents" title={isTH ? "คลิกเพื่อขยายภาพ After" : "Click to zoom After image"}
                              description={isTH ? "เปิดภาพ After ในตัวดูภาพของรายงาน" : "Open the After snapshot in the report viewer."} hint={isTH ? "กด Esc เพื่อปิดตัวดูภาพ" : "Press Esc to close the viewer."}>
                              <button
                                type="button"
                                onClick={() => openThumbnailLightbox(iss, thumbs.all, thumbs.after!)}
                                aria-label={isTH ? "คลิกเพื่อขยายภาพ After" : "Click to zoom After image"}
                                className="group relative overflow-hidden rounded border border-bim-lineStrong bg-bim-surfaceAlt hover:border-bim-brand"
                              >
                                <img
                                  loading={printIssues ? "eager" : "lazy"}
                                  src={issueMediaSource(thumbs.after)}
                                  alt={`${iss.displayId} After`}
                                  className="h-[52px] w-[78px] object-cover transition-transform group-hover:scale-105"
                                />
                                <span className="absolute bottom-0.5 left-0.5 rounded bg-bim-success px-1 py-0.5 text-[8px] font-bold leading-none text-white">
                                  AFTER
                                </span>
                              </button>
                            </RichTooltip>
                          </div>
                        ) : thumbs.primary ? (
                          <RichTooltip layout="contents" title={isTH ? "คลิกเพื่อขยายภาพ" : "Click to zoom image"}
                            description={isTH ? "ตรวจรายละเอียดจากภาพขนาดใหญ่" : "Inspect the snapshot at a larger size."} hint={isTH ? "กด Esc เพื่อปิดตัวดูภาพ" : "Press Esc to close the viewer."}>
                            <button
                              type="button"
                              onClick={() => openThumbnailLightbox(iss, thumbs.all, thumbs.primary!)}
                              aria-label={isTH ? "คลิกเพื่อขยายภาพ" : "Click to zoom image"}
                              className="group relative overflow-hidden rounded border border-bim-lineStrong bg-bim-surfaceAlt hover:border-bim-brand"
                            >
                              <img
                                loading={printIssues ? "eager" : "lazy"}
                                src={issueMediaSource(thumbs.primary)}
                                alt={`${iss.displayId} Snapshot`}
                                className="h-[68px] w-[112px] object-cover transition-transform group-hover:scale-105"
                              />
                              {thumbs.all.length > 1 && (
                                <span className="absolute right-1 top-1 rounded bg-slate-900/75 px-1.5 py-0.5 text-[9px] font-bold text-white">
                                  +{thumbs.all.length - 1}
                                </span>
                              )}
                            </button>
                          </RichTooltip>
                        ) : (
                          <div className="flex h-[52px] w-[112px] items-center justify-center rounded border border-dashed border-bim-lineStrong bg-bim-surfaceAlt text-[10px] font-medium text-bim-ink3">
                            {isTH ? "ไม่มีรูป" : "No image"}
                          </div>
                        )}
                      </td>
                      <td className="border-b border-bim-line px-3 py-2.5 text-bim-ink">{iss.title}</td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5">
                        <StatusBadge status={iss.status} showDot />
                      </td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5">{iss.priority}</td>
                      <td className="border-b border-bim-line px-3 py-2.5">{iss.level || "—"}</td>
                      <td className="border-b border-bim-line px-3 py-2.5">{iss.assignee || "Unassigned"}</td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5 print:hidden">
                        <RichTooltip layout="contents" title={isTH ? "ดูในมุมมอง 3D" : "Inspect in 3D"}
                          description={isTH ? "เปิดประเด็นนี้ใน Workspace 3D" : "Open this issue in the 3D workspace."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <Button
                            variant="secondary"
                            size="xs"
                            leftIcon={<Box className="h-3 w-3 shrink-0" strokeWidth={1.9} />}
                            onClick={() => onInspectIssue(iss.id)}
                          >
                            {isTH ? "ดูใน 3D" : "Inspect in 3D"}
                          </Button>
                        </RichTooltip>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      {lightbox && lightbox.images[lightbox.index] && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/75 p-4 print:hidden"
          onClick={() => setLightbox(null)}
        >
          <div
            className="flex max-h-[90vh] w-full max-w-4xl flex-col overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <div className="flex min-w-0 items-center gap-2">
                <span className="shrink-0 rounded bg-bim-brandSoft px-2 py-0.5 text-xs font-bold text-bim-brandDark">
                  {lightbox.issueDisplayId}
                </span>
                <span
                  className={`shrink-0 rounded px-1.5 py-0.5 text-[10px] font-bold ${
                    lightbox.images[lightbox.index].imageRole === "After"
                      ? "bg-bim-success text-white"
                      : lightbox.images[lightbox.index].imageRole === "Before"
                        ? "bg-slate-800 text-white"
                        : "bg-bim-neutralSoft text-bim-ink2"
                  }`}
                >
                  {formatImageRoleLabel(lightbox.images[lightbox.index].imageRole)}
                </span>
                <span className="truncate text-xs font-semibold text-bim-ink">{lightbox.issueTitle}</span>
              </div>
              <div className="flex shrink-0 items-center gap-2">
                <span className="text-[11px] font-semibold text-bim-ink2">
                  {lightbox.index + 1} / {lightbox.images.length}
                </span>
                <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                  description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button aria-label={isTH ? "ปิด" : "Close"}
                    type="button"
                    onClick={() => setLightbox(null)}
                    className="rounded border border-bim-lineStrong bg-bim-surface px-2 py-0.5 text-xs font-bold text-bim-ink hover:bg-bim-dangerSoft hover:text-bim-danger"
                  >
                    <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              </div>
            </div>

            <div className="relative flex flex-1 items-center justify-center overflow-auto bg-slate-900 p-3">
              {lightbox.images.length > 1 && (
                <RichTooltip layout="contents" title={isTH ? "ภาพก่อนหน้า" : "Previous image"}
                  description={isTH ? "แสดงภาพก่อนหน้า" : "Show the preceding snapshot."}
                  hint={isTH ? "คีย์ลัดลูกศรซ้าย" : "Shortcut: Left Arrow."}>
                  <button
                    type="button"
                    onClick={() =>
                      setLightbox((prev) =>
                        prev
                          ? { ...prev, index: (prev.index - 1 + prev.images.length) % prev.images.length }
                          : prev
                      )
                    }
                    aria-label="Previous image"
                    className="absolute left-3 top-1/2 -translate-y-1/2 rounded-full bg-white/90 px-3 py-1.5 text-sm font-bold text-bim-ink shadow hover:bg-white"
                  >
                    <ChevronLeft size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              )}
              <img
                src={issueMediaSource(lightbox.images[lightbox.index])}
                alt={`${lightbox.issueDisplayId} ${lightbox.index + 1}`}
                className="max-h-[74vh] max-w-full rounded object-contain"
              />
              {lightbox.images.length > 1 && (
                <RichTooltip layout="contents" title={isTH ? "ภาพถัดไป" : "Next image"}
                  description={isTH ? "แสดงภาพถัดไป" : "Show the following snapshot."}
                  hint={isTH ? "คีย์ลัดลูกศรขวา" : "Shortcut: Right Arrow."}>
                  <button
                    type="button"
                    onClick={() =>
                      setLightbox((prev) =>
                        prev ? { ...prev, index: (prev.index + 1) % prev.images.length } : prev
                      )
                    }
                    aria-label="Next image"
                    className="absolute right-3 top-1/2 -translate-y-1/2 rounded-full bg-white/90 px-3 py-1.5 text-sm font-bold text-bim-ink shadow hover:bg-white"
                  >
                    <ChevronRight size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
