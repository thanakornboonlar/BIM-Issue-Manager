"use client";

import React from "react";
import type { IssueAttachmentEntry } from "@/lib/types";

interface AttachmentsCardProps {
  lang: "th" | "en";
  attachments?: IssueAttachmentEntry[];
}

function getFileBadge(fileName: string): { label: string; style: string } {
  const lower = (fileName || "").toLowerCase();
  if (lower.endsWith(".pdf")) return { label: "PDF", style: "bg-bim-dangerSoft text-bim-danger" };
  if (lower.endsWith(".xlsx") || lower.endsWith(".xls") || lower.endsWith(".csv")) {
    return { label: "XLSX", style: "bg-bim-successSoft text-bim-success" };
  }
  if (lower.endsWith(".dwg") || lower.endsWith(".dxf")) {
    return { label: "CAD", style: "bg-bim-infoSoft text-bim-info" };
  }
  if (lower.endsWith(".png") || lower.endsWith(".jpg") || lower.endsWith(".jpeg")) {
    return { label: "IMG", style: "bg-bim-brandSoft text-bim-brandDark" };
  }
  return { label: "FILE", style: "bg-bim-neutralSoft text-bim-ink2" };
}

function formatFileSize(bytes: number): string {
  if (!bytes || bytes <= 0) return "—";
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  return `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

export function AttachmentsCard({ lang, attachments }: AttachmentsCardProps) {
  const isTH = lang === "th";
  if (!attachments || attachments.length === 0) return null;

  const handleDownload = (att: IssueAttachmentEntry) => {
    if (!att.dataUrl) return;
    const a = document.createElement("a");
    a.href = att.dataUrl;
    a.download = att.fileName || "attachment";
    a.click();
  };

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <span className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
          📎 {isTH ? `เอกสารแนบอ้างอิง (${attachments.length})` : `Reference Attachments (${attachments.length})`}
        </span>
        <span className="text-[9.5px] font-semibold text-bim-ink3">
          {isTH ? "ซิงก์จาก Navisworks" : "Synced Package"}
        </span>
      </div>

      <div className="space-y-1.5">
        {attachments.map((att) => {
          const ext = getFileBadge(att.fileName);
          return (
            <div
              key={att.id}
              className="flex items-center justify-between gap-2 rounded border border-bim-line bg-bim-surfaceAlt px-2 py-1.5 text-[11px]"
            >
              <div className="flex min-w-0 items-center gap-2">
                <span className={`shrink-0 rounded px-1.5 py-0.5 text-[9.5px] font-bold ${ext.style}`}>
                  {ext.label}
                </span>
                <div className="min-w-0">
                  <div className="truncate font-semibold text-bim-ink" title={att.fileName}>
                    {att.fileName}
                  </div>
                  <div className="text-[9.5px] text-bim-ink3">
                    {formatFileSize(att.fileSizeBytes)} · {att.createdAtUtc.slice(0, 10)}
                  </div>
                </div>
              </div>

              {att.dataUrl ? (
                <button
                  type="button"
                  onClick={() => handleDownload(att)}
                  className="shrink-0 rounded border border-bim-lineStrong bg-bim-surface px-2 py-0.5 text-[10px] font-bold text-bim-brandDark hover:border-bim-brand hover:bg-bim-brandSoft"
                >
                  ⬇ {isTH ? "โหลด" : "Download"}
                </button>
              ) : (
                <span className="shrink-0 rounded bg-bim-neutralSoft px-1.5 py-0.5 text-[9.5px] text-bim-ink3">
                  {isTH ? "เฉพาะชื่อไฟล์" : "Metadata"}
                </span>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}
