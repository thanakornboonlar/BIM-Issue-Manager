"use client";

import React, { useMemo, useState } from "react";
import type { RoomModel } from "@/lib/types";

interface ModelingSchedulePanelProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  rooms: RoomModel[];
  onUpdateRoomSchedule: (
    roomId: string,
    patch: { progress?: number | null; startDate?: string; dueDate?: string; discipline?: string; assignee?: string }
  ) => void;
  onOpenRoomInPlan: (roomId: string) => void;
}

const DEFAULT_WINDOW_START = "2026-11-18";
const DEFAULT_WINDOW_END = "2026-12-18";

function toEpoch(iso?: string): number | null {
  if (!iso) return null;
  const t = Date.parse(iso + "T00:00:00Z");
  return Number.isFinite(t) ? t : null;
}

export function ModelingSchedulePanel({
  lang,
  isReadOnly,
  rooms,
  onUpdateRoomSchedule,
  onOpenRoomInPlan,
}: ModelingSchedulePanelProps) {
  const isTH = lang === "th";
  const [discFilter, setDiscFilter] = useState("ALL");

  const startMs = toEpoch(DEFAULT_WINDOW_START) ?? 0;
  const endMs = toEpoch(DEFAULT_WINDOW_END) ?? 1;
  const todayPct = Math.max(
    0,
    Math.min(100, (((toEpoch("2026-12-02") ?? startMs) - startMs) / (endMs - startMs)) * 100)
  );

  const disciplines = useMemo(() => {
    const s = new Set<string>();
    rooms.forEach((r) => {
      if (r.schedule?.discipline) s.add(r.schedule.discipline);
    });
    return ["ALL", ...Array.from(s).sort()];
  }, [rooms]);

  const filtered = useMemo(
    () =>
      rooms.filter(
        (r) => discFilter === "ALL" || (r.schedule?.discipline || "") === discFilter
      ),
    [rooms, discFilter]
  );

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
        <div className="flex flex-wrap items-center gap-2">
          <span className="text-xs font-bold text-bim-ink">
            📅 {isTH ? "ตารางแผนงานโมเดล BIM (Migrated from page_schedule.html)" : "BIM Modeling Schedule & Gantt"}
          </span>
          <span className="rounded-full bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger">
            Today: 2026-12-02
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-1.5">
          {disciplines.map((d) => (
            <button
              key={d}
              type="button"
              onClick={() => setDiscFilter(d)}
              className={`rounded-full border px-2.5 py-0.5 text-[10px] font-bold ${
                discFilter === d
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
              }`}
            >
              {d === "ALL" ? (isTH ? "ทุกแผนก" : "All") : d}
            </button>
          ))}
        </div>
      </div>

      <div className="flex-1 overflow-auto">
        <table className="w-full border-collapse text-left text-xs">
          <thead>
            <tr className="sticky top-0 z-10 bg-[#1E3A5F] text-[11px] font-bold text-white">
              <th className="px-3 py-2">Room / Zone</th>
              <th className="px-3 py-2">Discipline</th>
              <th className="px-3 py-2">Assignee</th>
              <th className="px-3 py-2">Start</th>
              <th className="px-3 py-2">Due</th>
              <th className="px-3 py-2">Progress</th>
              <th className="min-w-[260px] px-3 py-2">Gantt Timeline (18 Nov — 18 Dec)</th>
              <th className="px-3 py-2">Action</th>
            </tr>
          </thead>
          <tbody>
            {filtered.map((rm, idx) => {
              const s = rm.schedule ?? {};
              const prog = s.progress ?? 0;
              const sMs = toEpoch(s.startDate) ?? startMs + 2 * 86400000;
              const eMs = toEpoch(s.dueDate) ?? sMs + 10 * 86400000;
              const leftPct = Math.max(0, Math.min(95, ((sMs - startMs) / (endMs - startMs)) * 100));
              const widthPct = Math.max(4, Math.min(100 - leftPct, ((eMs - sMs) / (endMs - startMs)) * 100));

              return (
                <tr key={rm.id} className={idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"}>
                  <td className="border-b border-bim-line px-3 py-2">
                    <div className="font-bold text-bim-ink">
                      {rm.code} · {rm.roomName}
                    </div>
                    <div className="text-[10px] text-bim-ink3">{rm.zone}</div>
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                      {s.discipline || "BIM"}
                    </span>
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">{s.assignee || "—"}</td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <input
                      type="date"
                      disabled={isReadOnly}
                      value={s.startDate ?? ""}
                      onChange={(e) => onUpdateRoomSchedule(rm.id, { startDate: e.target.value })}
                      className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[11px]"
                    />
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <input
                      type="date"
                      disabled={isReadOnly}
                      value={s.dueDate ?? ""}
                      onChange={(e) => onUpdateRoomSchedule(rm.id, { dueDate: e.target.value })}
                      className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[11px]"
                    />
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <div className="flex items-center gap-1.5">
                      <input
                        type="range"
                        min={0}
                        max={100}
                        step={5}
                        disabled={isReadOnly}
                        value={prog}
                        onChange={(e) => onUpdateRoomSchedule(rm.id, { progress: Number(e.target.value) })}
                        className="w-16 accent-bim-brand"
                      />
                      <span className="w-8 text-right font-bold">{prog}%</span>
                    </div>
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <div className="relative h-5 rounded border border-bim-line bg-bim-surfaceAlt">
                      <div
                        className={`absolute bottom-0.5 top-0.5 rounded ${
                          prog >= 100 ? "bg-bim-success" : "bg-bim-brand"
                        }`}
                        style={{ left: `${leftPct}%`, width: `${widthPct}%`, opacity: 0.88 }}
                      />
                      <div
                        className="absolute bottom-0 top-0 w-0.5 bg-bim-danger"
                        style={{ left: `${todayPct}%` }}
                        title="Today (2026-12-02)"
                      />
                    </div>
                  </td>
                  <td className="border-b border-bim-line px-3 py-2">
                    <button
                      type="button"
                      onClick={() => onOpenRoomInPlan(rm.id)}
                      className="rounded border border-bim-lineStrong px-2 py-1 text-[11px] font-semibold hover:bg-bim-surfaceAlt"
                    >
                      {isTH ? "เปิดแปลน" : "Open"}
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}
