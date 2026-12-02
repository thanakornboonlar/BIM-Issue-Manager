"use client";

import React from "react";
import type { BimIssueModel } from "@/lib/types";

interface ClearanceReportPanelProps {
  lang: "th" | "en";
  projectCode: string;
  projectName: string;
  issues: BimIssueModel[];
  onInspectIssue: (issueId: string) => void;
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
  const openActiveCount = issues.filter(
    (i) => i.status === "Open" || i.status === "InProgress" || i.status === "Pending"
  ).length;
  const inReviewCount = issues.filter((i) => i.status === "InReview").length;
  const closedCount = issues.filter((i) => i.status === "Closed").length;

  const handleDownloadCsv = () => {
    const csv = "\uFEFF" + serializeIssuesCsv(issues);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${projectCode || "bim"}-issues-report.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5 print:hidden">
        <span className="text-xs font-bold text-bim-ink">
          📄 {isTH ? "รายงานสรุปประเด็น 3D BIM Issues" : "3D BIM Issues Summary Report"}
        </span>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleDownloadCsv}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            ⬇ Export CSV
          </button>
          <button
            type="button"
            onClick={() => window.print()}
            className="h-8 rounded-md bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark"
          >
            🖨 {isTH ? "พิมพ์ / Export PDF" : "Print / PDF"}
          </button>
        </div>
      </div>

      <div className="flex-1 overflow-y-auto bg-bim-canvas p-4 print:bg-white print:p-0">
        <div className="mx-auto max-w-4xl rounded-lg border border-bim-lineStrong bg-white p-6 shadow-sm print:border-0 print:shadow-none">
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
              <div className="mt-1 text-xl font-bold text-bim-ink">{issues.length}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-dangerSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-danger">Open / Active</div>
              <div className="mt-1 text-xl font-bold text-bim-danger">{openActiveCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-goldSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-gold">In Review</div>
              <div className="mt-1 text-xl font-bold text-bim-gold">{inReviewCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-successSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-success">Closed</div>
              <div className="mt-1 text-xl font-bold text-bim-success">{closedCount}</div>
            </div>
          </div>

          <div className="overflow-x-auto">
            <h3 className="mb-2 text-xs font-bold uppercase text-bim-ink3">
              BIM Issues ({issues.length})
            </h3>
            <table className="w-full border-collapse text-left text-xs">
              <thead>
                <tr className="bg-[#1E3A5F] text-[11px] font-bold text-white">
                  <th className="px-3 py-2">ID</th>
                  <th className="px-3 py-2">Title</th>
                  <th className="px-3 py-2">Status</th>
                  <th className="px-3 py-2">Priority</th>
                  <th className="px-3 py-2">Level</th>
                  <th className="px-3 py-2">Assignee</th>
                  <th className="px-3 py-2 print:hidden">Action</th>
                </tr>
              </thead>
              <tbody>
                {issues.map((iss, idx) => (
                  <tr key={iss.id} className={idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"}>
                    <td className="border-b border-bim-line px-3 py-2 font-bold text-bim-brandDark">
                      {iss.displayId}
                    </td>
                    <td className="border-b border-bim-line px-3 py-2">{iss.title}</td>
                    <td className="border-b border-bim-line px-3 py-2 font-semibold">{iss.status}</td>
                    <td className="border-b border-bim-line px-3 py-2">{iss.priority}</td>
                    <td className="border-b border-bim-line px-3 py-2">{iss.level || "—"}</td>
                    <td className="border-b border-bim-line px-3 py-2">{iss.assignee || "Unassigned"}</td>
                    <td className="border-b border-bim-line px-3 py-2 print:hidden">
                      <button
                        type="button"
                        onClick={() => onInspectIssue(iss.id)}
                        className="rounded border border-bim-lineStrong px-2 py-0.5 text-[11px] font-semibold hover:bg-bim-surfaceAlt"
                      >
                        {isTH ? "ดูใน 3D" : "Inspect in 3D"}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
}
