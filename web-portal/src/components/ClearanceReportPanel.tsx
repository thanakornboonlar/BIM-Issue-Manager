"use client";

import React from "react";
import type { BimIssueModel, RoomModel } from "@/lib/types";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";
import { serializeRoomsCsv } from "@/lib/gas-import";

interface ClearanceReportPanelProps {
  lang: "th" | "en";
  projectCode: string;
  projectName: string;
  rooms: RoomModel[];
  issues: BimIssueModel[];
  onInspectIssue: (issueId: string) => void;
}

export function ClearanceReportPanel({
  lang,
  projectCode,
  projectName,
  rooms,
  issues,
  onInspectIssue,
}: ClearanceReportPanelProps) {
  const isTH = lang === "th";
  const clearedCount = rooms.filter((r) => computeEffectiveRoomStatus(r, issues).effectiveStatus === "Cleared").length;
  const holdCount = rooms.filter((r) => computeEffectiveRoomStatus(r, issues).effectiveStatus === "Hold").length;
  const totalSqm = rooms.reduce((acc, r) => acc + (r.areaSqm ?? 0), 0);

  const handleDownloadCsv = () => {
    const csv = "\uFEFF" + serializeRoomsCsv(rooms);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${projectCode || "bim"}-clearance-report.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5 print:hidden">
        <span className="text-xs font-bold text-bim-ink">
          📄 {isTH ? "รายงานสรุปความพร้อมห้อง & Clash (Migrated from page_report.html)" : "Clearance & Clash Summary Report"}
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
                {projectCode} · {projectName} — Clearance &amp; BIM Clash Report
              </h2>
              <div className="mt-0.5 text-xs text-bim-ink2">
                {isTH
                  ? "รายงานสรุปสถานะห้อง 2D, พื้นที่ (m²) และประเด็น BIM Issue แบบเรียลไทม์"
                  : "Unified 2D Room Clearance, Area Metrics, and 3D BIM Issue Status"}
              </div>
            </div>
            <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {new Date().toISOString().slice(0, 10)}
            </span>
          </div>

          <div className="my-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
              <div className="text-[10px] font-bold uppercase text-bim-ink3">Total Rooms</div>
              <div className="mt-1 text-xl font-bold text-bim-ink">{rooms.length}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-successSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-success">Cleared</div>
              <div className="mt-1 text-xl font-bold text-bim-success">{clearedCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-dangerSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-danger">Hold (Open Clash)</div>
              <div className="mt-1 text-xl font-bold text-bim-danger">{holdCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-brandSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-brandDark">Total Area</div>
              <div className="mt-1 text-xl font-bold text-bim-brandDark">{totalSqm.toFixed(1)} m²</div>
            </div>
          </div>

          {rooms.length > 0 && (
            <div className="mb-5 overflow-x-auto">
              <h3 className="mb-2 text-xs font-bold uppercase text-bim-ink3">Room Clearance Schedule</h3>
              <table className="w-full border-collapse text-left text-xs">
                <thead>
                  <tr className="bg-[#1E3A5F] text-[11px] font-bold text-white">
                    <th className="px-3 py-2">Code</th>
                    <th className="px-3 py-2">Room Name</th>
                    <th className="px-3 py-2">Zone</th>
                    <th className="px-3 py-2">Area (m²)</th>
                    <th className="px-3 py-2">Linked Issues</th>
                    <th className="px-3 py-2">Effective Status</th>
                  </tr>
                </thead>
                <tbody>
                  {rooms.map((rm, idx) => {
                    const ru = computeEffectiveRoomStatus(rm, issues);
                    return (
                      <tr key={rm.id} className={idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"}>
                        <td className="border-b border-bim-line px-3 py-2 font-bold">{rm.code}</td>
                        <td className="border-b border-bim-line px-3 py-2">{rm.roomName}</td>
                        <td className="border-b border-bim-line px-3 py-2">{rm.zone}</td>
                        <td className="border-b border-bim-line px-3 py-2">{rm.areaSqm?.toFixed(2) ?? "—"}</td>
                        <td className="border-b border-bim-line px-3 py-2">{ru.openCount} Open ({ru.totalCount})</td>
                        <td className="border-b border-bim-line px-3 py-2 font-bold">{ru.effectiveStatus}</td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}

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
                    <td className="border-b border-bim-line px-3 py-2">{iss.level || "—"}</td>
                    <td className="border-b border-bim-line px-3 py-2">{iss.assignee || "Unassigned"}</td>
                    <td className="border-b border-bim-line px-3 py-2 print:hidden">
                      <button
                        type="button"
                        onClick={() => onInspectIssue(iss.id)}
                        className="rounded border border-bim-lineStrong px-2 py-0.5 text-[11px] font-semibold hover:bg-bim-surfaceAlt"
                      >
                        {isTH ? "ตรวจสอบ" : "Inspect"}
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
