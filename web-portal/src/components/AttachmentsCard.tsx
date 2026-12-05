"use client";

import React from "react";
import { Download, Paperclip } from "lucide-react";
import type { IssueAttachmentEntry } from "@/lib/types";
import { RichTooltip } from "./ui/RichTooltip";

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
    const source = att.dataUrl || att.mediaUrl;
    if (!source) return;
    const a = document.createElement("a");
    a.href = source;
    a.download = att.fileName || "attachment";
    a.click();
  };

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <span className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
          <Paperclip size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? `เอกสารแนบอ้างอิง (${attachments.length})` : `Reference Attachments (${attachments.length})`}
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

              {att.dataUrl || att.mediaUrl ? (
                <RichTooltip
                  align="right"
                  title={isTH ? "ดาวน์โหลดไฟล์แนบ" : "Download attachment"}
                  description={isTH ? "บันทึกไฟล์ต้นฉบับของประเด็นนี้" : "Save the original file attached to this issue."}
                  hint={att.fileName}
                >
                  <button
                    type="button"
                    onClick={() => handleDownload(att)}
                    className="inline-flex h-7 shrink-0 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[10px] font-bold text-bim-brandDark transition-colors hover:border-bim-brand hover:bg-bim-brandSoft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-700/40"
                  >
                    <Download className="h-3 w-3" aria-hidden="true" />
                    {isTH ? "โหลด" : "Download"}
                  </button>
                </RichTooltip>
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
