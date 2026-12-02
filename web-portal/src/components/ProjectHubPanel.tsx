"use client";

import React, { useState } from "react";
import type { BimIssueModel, FederatedModelEntry, FloorModel, RoomModel, SyncImportSummary } from "@/lib/types";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";

interface ProjectHubPanelProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  projectCode: string;
  projectName: string;
  floors: FloorModel[];
  rooms: RoomModel[];
  issues: BimIssueModel[];
  federatedModels: FederatedModelEntry[];
  lastSync: SyncImportSummary | null;
  onImportBimsync: (e: React.ChangeEvent<HTMLInputElement>) => void;
  onImportGasJson: (e: React.ChangeEvent<HTMLInputElement>) => void;
  onExportBimsync: () => void;
  onJumpTab: (tab: "plan2d" | "view3d" | "schedule" | "report") => void;
  onCopyShareLink: () => void;
}

export function ProjectHubPanel({
  lang,
  isReadOnly,
  projectCode,
  projectName,
  floors,
  rooms,
  issues,
  federatedModels,
  lastSync,
  onImportBimsync,
  onImportGasJson,
  onExportBimsync,
  onJumpTab,
  onCopyShareLink,
}: ProjectHubPanelProps) {
  const isTH = lang === "th";
  const [copiedMsg, setCopiedMsg] = useState("");

  const clearedRooms = rooms.filter((r) => computeEffectiveRoomStatus(r, issues).effectiveStatus === "Cleared").length;
  const holdRooms = rooms.filter((r) => computeEffectiveRoomStatus(r, issues).effectiveStatus === "Hold").length;
  const openIssues = issues.filter((i) => i.status !== "Closed").length;
  const totalSqm = rooms.reduce((acc, r) => acc + (r.areaSqm ?? 0), 0);
  const clearPct = rooms.length > 0 ? Math.round((clearedRooms / rooms.length) * 100) : 0;

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
        <div className="flex flex-wrap items-center gap-2">
          <span className="text-xs font-bold text-bim-ink">
            🏢 {isTH ? "ศูนย์รวมโครงการ (Migrated from page_hub.html)" : "Project Hub (Migrated from page_hub.html)"}
          </span>
          <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
            {projectCode}
          </span>
          {isReadOnly && (
            <span className="rounded-full bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">
              👁 {isTH ? "โหมดอ่านอย่างเดียว (Share Link)" : "Read-Only Share Mode"}
            </span>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          {!isReadOnly && (
            <>
              <label className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
                📥 {isTH ? "นำเข้า GAS JSON (Room Planner)" : "Import GAS JSON"}
                <input type="file" accept=".json" className="hidden" onChange={onImportGasJson} />
              </label>
              <label className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark">
                📦 {isTH ? "นำเข้า .bimsync" : "Import .bimsync"}
                <input type="file" accept=".bimsync,.zip" className="hidden" onChange={onImportBimsync} />
              </label>
              <button
                type="button"
                onClick={onExportBimsync}
                className="h-8 rounded-md border border-bim-brand bg-bim-brandSoft px-3 text-xs font-semibold text-bim-brandDark hover:bg-bim-brand hover:text-white"
              >
                📤 {isTH ? "ส่งออก .bimsync (Two-Way)" : "Export .bimsync"}
              </button>
            </>
          )}
          <button
            type="button"
            onClick={() => {
              onCopyShareLink();
              setCopiedMsg(isTH ? "คัดลอกลิงก์ Read-Only แล้ว ✓" : "Share link copied ✓");
              setTimeout(() => setCopiedMsg(""), 3000);
            }}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            🔗 {copiedMsg || (isTH ? "สร้างลิงก์แชร์ (?mode=view)" : "Copy Share Link")}
          </button>
        </div>
      </div>

      <div className="grid flex-1 grid-cols-1 gap-3 overflow-y-auto p-4 lg:grid-cols-2">
        {/* Active Workspace Card */}
        <div className="flex flex-col justify-between gap-3 rounded-lg border border-bim-line bg-bim-surface p-4 shadow-sm">
          <div className="space-y-3">
            <div className="flex items-start justify-between gap-2">
              <div>
                <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                  {projectCode}
                </span>
                <h2 className="mt-1.5 text-base font-bold text-bim-ink">{projectName}</h2>
                <div className="text-xs text-bim-ink3">
                  {floors.length} Floor(s) · {rooms.length} Rooms · {issues.length} BIM Issues
                  {lastSync ? ` · Source: ${lastSync.sourceModelName}` : ""}
                </div>
              </div>
              <span className="rounded-full bg-bim-successSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-success">
                3D Track A ({federatedModels.filter((m) => m.visible).length} Models)
              </span>
            </div>

            <div>
              <div className="mb-1 flex justify-between text-xs">
                <span className="text-bim-ink2">{isTH ? "ความคืบหน้าตรวจเคลียร์ห้อง" : "Room Clearance Progress"}</span>
                <b className="text-bim-ink">
                  {clearPct}% ({clearedRooms}/{rooms.length})
                </b>
              </div>
              <div className="h-2 w-full overflow-hidden rounded-full bg-bim-neutralSoft">
                <div className="h-full rounded-full bg-bim-brand" style={{ width: `${clearPct}%` }} />
              </div>
            </div>

            <div className="flex flex-wrap gap-1.5">
              <span className="rounded-full bg-bim-dangerSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-danger">
                {holdRooms} Hold Rooms
              </span>
              <span className="rounded-full bg-bim-warnSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-warn">
                {openIssues} Open Issues
              </span>
              <span className="rounded-full bg-bim-infoSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-info">
                Area: {totalSqm.toFixed(1)} m²
              </span>
            </div>
          </div>

          <div className="grid grid-cols-2 gap-2 pt-2 sm:grid-cols-4">
            <button
              type="button"
              onClick={() => onJumpTab("plan2d")}
              className="rounded-md bg-bim-brand px-2.5 py-2 text-xs font-semibold text-white hover:bg-bim-brandDark"
            >
              🗺 {isTH ? "แปลน 2D" : "2D Plan"}
            </button>
            <button
              type="button"
              onClick={() => onJumpTab("view3d")}
              className="rounded-md border border-bim-brand bg-bim-brandSoft px-2.5 py-2 text-xs font-semibold text-bim-brandDark hover:bg-bim-brand hover:text-white"
            >
              🧊 {isTH ? "โมเดล 3D" : "3D Track A"}
            </button>
            <button
              type="button"
              onClick={() => onJumpTab("schedule")}
              className="rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 py-2 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
            >
              📅 Gantt
            </button>
            <button
              type="button"
              onClick={() => onJumpTab("report")}
              className="rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 py-2 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
            >
              📄 Report
            </button>
          </div>
        </div>

        {/* Migration + Federated 3D Summary Card */}
        <div className="flex flex-col justify-between gap-3 rounded-lg border border-bim-line bg-bim-surface p-4 shadow-sm">
          <div>
            <h3 className="text-sm font-bold text-bim-ink">
              {isTH ? "สถานะการรวมระบบ Online (Vercel + Supabase + IndexedDB)" : "Online Collaboration & Sync Parity"}
            </h3>
            <div className="mt-2.5 space-y-2 text-xs text-bim-ink2">
              <div className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2">
                <span>1. D:\BIM Room Clash Planner (v3.2.0)</span>
                <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                  Polygon + Scale + AI Review + Gantt ✓
                </span>
              </div>
              <div className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2">
                <span>2. 3D Track A (.ifc / .bimfrag Federated)</span>
                <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                  web-ifc WASM + Section Box + Isolate ✓
                </span>
              </div>
              <div className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2">
                <span>3. Two-Way .bimsync (Navisworks / Revit)</span>
                <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                  Import + Capture After + Export ZIP ✓
                </span>
              </div>
              <div className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2">
                <span>4. Access Control &amp; Guest Viewer</span>
                <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
                  SQL RLS + ?mode=view Share Link Ready
                </span>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
