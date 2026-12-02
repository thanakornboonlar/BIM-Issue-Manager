"use client";

import React, { useMemo, useState } from "react";
import { DEMO_FLOORS, DEMO_ISSUES, DEMO_PROJECT, DEMO_ROOMS, DEMO_TEAM } from "@/lib/demo-data";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";
import { parseBimsyncArchive } from "@/lib/bimsync-parser";
import type { BimIssueModel, SyncImportSummary, ViewerTrack } from "@/lib/types";
import { ActivityTimeline } from "./ActivityTimeline";
import { BeforeAfterWipe } from "./BeforeAfterWipe";

interface UnifiedWorkspaceProps {
  supabaseReady: boolean;
}

const STATUS_BADGE: Record<string, string> = {
  Open: "bg-bim-dangerSoft text-bim-danger",
  Hold: "bg-bim-dangerSoft text-bim-danger",
  InProgress: "bg-bim-infoSoft text-bim-info",
  Pending: "bg-bim-warnSoft text-bim-warn",
  InReview: "bg-bim-goldSoft text-bim-gold",
  "In Review": "bg-bim-goldSoft text-bim-gold",
  Closed: "bg-bim-successSoft text-bim-success",
  Cleared: "bg-bim-successSoft text-bim-success",
};

const PIN_HEX: Record<string, string> = {
  Open: "#B42318",
  InProgress: "#0F6CBD",
  Pending: "#B45309",
  InReview: "#9A6700",
  Closed: "#15803D",
};

export function UnifiedWorkspace({ supabaseReady }: UnifiedWorkspaceProps) {
  const [lang, setLang] = useState<"th" | "en">("th");
  const [tab, setTab] = useState<"plan2d" | "view3d" | "schedule" | "sync">("plan2d");
  const [drawerMode, setDrawerMode] = useState<"issue" | "room">("issue");
  const [floorId, setFloorId] = useState(DEMO_FLOORS[0].id);
  const [selectedRoomId, setSelectedRoomId] = useState(DEMO_ROOMS[0].id);
  const [issues, setIssues] = useState<BimIssueModel[]>(DEMO_ISSUES);
  const [selectedIssueId, setSelectedIssueId] = useState(DEMO_ISSUES[0].id);
  const [teamMembers, setTeamMembers] = useState(DEMO_TEAM);
  const [onlyOpenPins, setOnlyOpenPins] = useState(false);
  const [viewerTrack, setViewerTrack] = useState<ViewerTrack>("ifc_frag");
  const [sectionBox, setSectionBox] = useState(true);
  const [lastSync, setLastSync] = useState<SyncImportSummary | null>(null);
  const [syncError, setSyncError] = useState<string>("");

  const isTH = lang === "th";
  const floorRooms = useMemo(() => DEMO_ROOMS.filter((r) => r.floorId === floorId), [floorId]);
  const floorIssues = useMemo(
    () =>
      issues.filter(
        (i) => (i.floorId === floorId || !i.floorId) && (!onlyOpenPins || i.status !== "Closed")
      ),
    [issues, floorId, onlyOpenPins]
  );

  const selectedRoom = floorRooms.find((r) => r.id === selectedRoomId) ?? floorRooms[0] ?? DEMO_ROOMS[0];
  const selectedIssue = issues.find((i) => i.id === selectedIssueId) ?? issues[0];

  const handleImportBimsync = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setSyncError("");
    try {
      const buf = await file.arrayBuffer();
      const result = await parseBimsyncArchive(buf, DEMO_FLOORS, DEMO_ROOMS, true);
      setLastSync(result.summary);
      if (result.issues.length > 0) {
        setIssues(result.issues);
        setSelectedIssueId(result.issues[0].id);
        if (result.issues[0].roomId) setSelectedRoomId(result.issues[0].roomId);
      }
      if (result.teamMembers.length > 0) {
        setTeamMembers(result.teamMembers);
      }
      setTab("plan2d");
      setDrawerMode("issue");
    } catch (err) {
      setSyncError(err instanceof Error ? err.message : "Failed to parse .bimsync package.");
    }
  };

  const handleAttachAfter = (issueId: string, dataUrl?: string) => {
    setIssues((prev) =>
      prev.map((iss) => {
        if (iss.id !== issueId) return iss;
        const newImgId = `after-${Date.now()}`;
        const updatedImages = [
          {
            id: newImgId,
            imageRole: "After" as const,
            displayOrder: 0,
            createdAtUtc: new Date().toISOString(),
            dataUrl,
            caption: isTH ? "อัปโหลดภาพ After จาก Web Portal ✓" : "Uploaded After photo from Web Portal ✓",
          },
          ...iss.images.map((im) => ({ ...im, displayOrder: im.displayOrder + 1 })),
        ];
        return {
          ...iss,
          images: updatedImages,
          timeline: [
            {
              id: `tl-${Date.now()}`,
              kind: "Updated",
              category: "MEDIA",
              actor: "Thanakorn Boonlar",
              occurredAtUtc: new Date().toISOString(),
              fieldName: "Images",
            },
            ...iss.timeline,
          ],
        };
      })
    );
  };

  const handleApproveClose = (issueId: string) => {
    setIssues((prev) =>
      prev.map((iss) =>
        iss.id !== issueId
          ? iss
          : {
              ...iss,
              status: "Closed",
              timeline: [
                {
                  id: `tl-${Date.now()}`,
                  kind: "StatusChanged",
                  category: "STATUS",
                  actor: "Thanakorn Boonlar",
                  occurredAtUtc: new Date().toISOString(),
                  previousValue: iss.status,
                  newValue: "Closed",
                },
                ...iss.timeline,
              ],
            }
      )
    );
  };

  const handlePostComment = (issueId: string, body: string) => {
    setIssues((prev) =>
      prev.map((iss) =>
        iss.id !== issueId
          ? iss
          : {
              ...iss,
              timeline: [
                {
                  id: `tl-${Date.now()}`,
                  kind: "CommentAdded",
                  category: "COMMENT",
                  actor: "Thanakorn Boonlar",
                  occurredAtUtc: new Date().toISOString(),
                  commentBody: body,
                },
                ...iss.timeline,
              ],
            }
      )
    );
  };

  return (
    <div className="flex min-h-screen flex-col">
      {/* HEADER BAR */}
      <header className="flex flex-wrap items-center justify-between gap-3 border-b border-bim-line bg-bim-surface px-4 py-2">
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white">
            B
          </div>
          <div>
            <div className="flex items-center gap-2 text-sm font-bold text-bim-ink">
              <span>BIM Unified Workspace</span>
              <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                {DEMO_PROJECT.projectCode}
              </span>
            </div>
            <div className="text-[11px] text-bim-ink3">
              BIM-Room-Clash-Planner (2D) × BIM Issue Manager (3D / .bimsync v21)
            </div>
          </div>

          <select
            value={floorId}
            onChange={(e) => setFloorId(e.target.value)}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surfaceAlt px-2.5 text-xs font-semibold text-bim-ink"
          >
            {DEMO_FLOORS.map((fl) => (
              <option key={fl.id} value={fl.id}>
                {fl.floorCode} · {fl.floorName}
              </option>
            ))}
          </select>
        </div>

        <nav className="flex flex-wrap items-center gap-1">
          {(
            [
              ["plan2d", isTH ? "🗺 แปลน 2D & ประเด็น" : "🗺 2D Plan & Issues"],
              ["view3d", isTH ? "🧊 โมเดล 3D" : "🧊 3D Model View"],
              ["schedule", isTH ? "📋 ตารางตรวจห้อง" : "📋 Room Schedule"],
              ["sync", isTH ? "🔄 ซิงก์ .bimsync & KPI" : "🔄 Sync & KPI"],
            ] as const
          ).map(([key, label]) => (
            <button
              key={key}
              type="button"
              onClick={() => setTab(key)}
              className={`h-8 rounded-md border px-3 text-xs font-semibold ${
                tab === key
                  ? "border-[#B7D4F5] bg-bim-brandSoft text-bim-brandDark"
                  : "border-transparent text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              {label}
            </button>
          ))}
        </nav>

        <div className="flex items-center gap-2">
          <span
            className={`rounded-full px-2.5 py-0.5 text-[11px] font-bold ${
              supabaseReady ? "bg-bim-successSoft text-bim-success" : "bg-bim-warnSoft text-bim-warn"
            }`}
          >
            {supabaseReady ? "● Supabase Live" : "● Local Preview Mode"}
          </span>
          <button
            type="button"
            onClick={() => setLang(isTH ? "en" : "th")}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>
        </div>
      </header>

      {/* BODY */}
      <div className="flex-1 p-3 sm:p-4">
        {(tab === "plan2d" || tab === "view3d") && (
          <div className="grid grid-cols-1 gap-3 lg:grid-cols-[minmax(0,1fr)_430px]">
            {/* LEFT CANVAS */}
            <section className="flex flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3.5 py-2">
                <div className="text-xs font-bold text-bim-ink">
                  {tab === "plan2d"
                    ? isTH
                      ? "แปลนชั้น 2D (คลิกห้องหรือหมุด Issue เพื่อตรวจสอบ)"
                      : "2D Floor Plan (Click Room Polygon or Issue Pushpin)"
                    : isTH
                      ? "โมเดล 3D (Track A: .ifc/.frag ฟรี หรือ Track B: .nwd APS)"
                      : "3D Model Viewer (Track A .ifc/.frag Free vs Track B .nwd APS)"}
                </div>
                <div className="flex flex-wrap items-center gap-1.5">
                  {tab === "plan2d" ? (
                    <>
                      <button
                        type="button"
                        onClick={() => setOnlyOpenPins(!onlyOpenPins)}
                        className={`h-7 rounded border px-2.5 text-[11px] font-semibold ${
                          onlyOpenPins
                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
                        }`}
                      >
                        {isTH ? "เฉพาะงานค้าง" : "Active Only"}
                      </button>
                      <button
                        type="button"
                        onClick={() => setTab("view3d")}
                        className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                      >
                        🧊 {isTH ? "เปิด 3D" : "3D View"}
                      </button>
                    </>
                  ) : (
                    <>
                      <button
                        type="button"
                        onClick={() => setViewerTrack("ifc_frag")}
                        className={`h-7 rounded border px-2.5 text-[11px] font-semibold ${
                          viewerTrack === "ifc_frag"
                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
                        }`}
                      >
                        .ifc / .frag ($0 Free)
                      </button>
                      <button
                        type="button"
                        onClick={() => setViewerTrack("aps_nwd")}
                        className={`h-7 rounded border px-2.5 text-[11px] font-semibold ${
                          viewerTrack === "aps_nwd"
                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
                        }`}
                      >
                        .nwd (APS)
                      </button>
                      <button
                        type="button"
                        onClick={() => setSectionBox(!sectionBox)}
                        className={`h-7 rounded border px-2.5 text-[11px] font-semibold ${
                          sectionBox
                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
                        }`}
                      >
                        ✂ Section Box
                      </button>
                    </>
                  )}
                </div>
              </div>

              {tab === "plan2d" ? (
                <div className="cad-grid-backdrop flex flex-1 items-center justify-center p-4">
                  <div className="w-full max-w-3xl rounded-md border border-bim-lineStrong bg-white p-2 shadow-lg">
                    <svg viewBox="0 0 100 62" className="w-full">
                      {/* Gridlines */}
                      <g stroke="#CBD5E1" strokeWidth="0.25" strokeDasharray="1 1">
                        <line x1="5.1" y1="3" x2="5.1" y2="59" />
                        <line x1="40.5" y1="3" x2="40.5" y2="59" />
                        <line x1="71.3" y1="3" x2="71.3" y2="59" />
                        <line x1="94.2" y1="3" x2="94.2" y2="59" />
                      </g>

                      {floorRooms.map((rm) => {
                        const rollup = computeEffectiveRoomStatus(rm, issues);
                        const isSel = rm.id === selectedRoom.id;
                        const fill =
                          rollup.effectiveStatus === "Hold"
                            ? "rgba(253,236,234,0.7)"
                            : rollup.effectiveStatus === "In Review"
                              ? "rgba(254,249,195,0.7)"
                              : "rgba(231,246,236,0.68)";
                        const stroke =
                          rollup.effectiveStatus === "Hold"
                            ? "#B42318"
                            : rollup.effectiveStatus === "In Review"
                              ? "#9A6700"
                              : "#15803D";
                        const pts = (rm.polygons[0] ?? []).map((p) => `${p.x},${p.y * 0.6}`).join(" ");
                        const anchor = rm.polygons[0]?.[0] ?? { x: 8, y: 12 };
                        return (
                          <g
                            key={rm.id}
                            className="cursor-pointer"
                            onClick={() => {
                              setSelectedRoomId(rm.id);
                              setDrawerMode("room");
                            }}
                          >
                            <polygon
                              points={pts}
                              fill={fill}
                              stroke={isSel ? "#0F172A" : stroke}
                              strokeWidth={isSel ? 0.55 : 0.35}
                            />
                            <text x={anchor.x + 1.5} y={anchor.y * 0.6 + 3.5} fontSize="2.3" fontWeight="700" fill={stroke}>
                              {rm.code} · {rollup.effectiveStatus}
                              {rollup.openCount > 0 ? ` (${rollup.openCount})` : " ✓"}
                            </text>
                            <text x={anchor.x + 1.5} y={anchor.y * 0.6 + 6.4} fontSize="1.9" fontWeight="600" fill="#0F172A">
                              {rm.roomName}
                            </text>
                          </g>
                        );
                      })}

                      {floorIssues.map((iss, idx) => {
                        const px = iss.pin2dXPct ?? 20 + idx * 14;
                        const py = (iss.pin2dYPct ?? 35) * 0.6;
                        const isSel = iss.id === selectedIssue?.id;
                        const col = PIN_HEX[iss.status] ?? "#0F6CBD";
                        return (
                          <g
                            key={iss.id}
                            className="cursor-pointer"
                            onClick={() => {
                              setSelectedIssueId(iss.id);
                              if (iss.roomId) setSelectedRoomId(iss.roomId);
                              setDrawerMode("issue");
                            }}
                          >
                            {isSel && (
                              <circle
                                cx={px}
                                cy={py}
                                r="3.2"
                                fill="none"
                                stroke="#0F6CBD"
                                strokeWidth="0.45"
                                strokeDasharray="0.7 0.5"
                              />
                            )}
                            <circle cx={px} cy={py} r="2.2" fill={col} stroke="#FFF" strokeWidth="0.4" />
                            <text x={px} y={py + 0.7} textAnchor="middle" fill="#FFF" fontSize="1.6" fontWeight="700">
                              {iss.displayId.replace("ISSUE-", "#") || idx + 1}
                            </text>
                          </g>
                        );
                      })}
                    </svg>
                  </div>
                </div>
              ) : (
                <div className="flex flex-1 flex-col justify-between bg-gradient-to-b from-[#DDE7F2] to-[#E2E8F0] p-4">
                  <div className="flex items-center justify-between text-xs text-bim-ink2">
                    <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 font-bold text-bim-brandDark">
                      {viewerTrack === "ifc_frag"
                        ? "That Open (@thatopen/fragments) · Y-Up Adapter Ready"
                        : "Autodesk APS Viewer (SVF2) · Z-Up Native"}
                    </span>
                    <span className="text-[11px]">
                      {sectionBox ? "Section Box: ±3.0 m" : "Full Building View"}
                    </span>
                  </div>
                  <svg viewBox="0 0 640 320" className="my-2 max-h-80 w-full">
                    <polygon
                      points="120,160 320,70 530,155 330,255"
                      fill="rgba(255,255,255,0.8)"
                      stroke={sectionBox ? "#0F6CBD" : "#94A3B8"}
                      strokeWidth="2"
                      strokeDasharray={sectionBox ? "6 4" : ""}
                    />
                    <line x1="170" y1="125" x2="465" y2="125" stroke="#475569" strokeWidth="16" opacity="0.75" />
                    <line x1="210" y1="75" x2="395" y2="215" stroke="#0F6CBD" strokeWidth="9" />
                    {floorIssues.slice(0, 6).map((iss, idx) => {
                      const pts = [
                        [295, 125],
                        [235, 175],
                        [360, 115],
                        [445, 140],
                        [470, 185],
                        [350, 205],
                      ][idx];
                      const col = PIN_HEX[iss.status] ?? "#0F6CBD";
                      const isSel = iss.id === selectedIssue?.id;
                      return (
                        <g
                          key={iss.id}
                          className="cursor-pointer"
                          onClick={() => {
                            setSelectedIssueId(iss.id);
                            setDrawerMode("issue");
                          }}
                        >
                          <line x1={pts[0]} y1={pts[1]} x2={pts[0]} y2={pts[1] - 32} stroke={col} strokeWidth="2.5" />
                          {isSel && (
                            <circle
                              cx={pts[0]}
                              cy={pts[1] - 42}
                              r="19"
                              fill="none"
                              stroke="#0F6CBD"
                              strokeWidth="2"
                              strokeDasharray="4 2"
                            />
                          )}
                          <circle cx={pts[0]} cy={pts[1] - 42} r="13" fill={col} stroke="#FFF" strokeWidth="2.5" />
                          <text x={pts[0]} y={pts[1] - 38} textAnchor="middle" fill="#FFF" fontSize="9" fontWeight="700">
                            {iss.displayId.replace("ISSUE-", "#") || idx + 1}
                          </text>
                        </g>
                      );
                    })}
                  </svg>
                  <div className="rounded border border-bim-line bg-white/90 px-3 py-1.5 text-[11px] text-bim-ink2">
                    📍 <b>{selectedIssue?.displayId}</b> · CoordinateMode:{" "}
                    <code>{selectedIssue?.coordinateMode}</code> · PinMeters:{" "}
                    <code>
                      ({selectedIssue?.pinMetersX ?? 0}m, {selectedIssue?.pinMetersY ?? 0}m, {selectedIssue?.pinMetersZ ?? 0}m)
                    </code>
                  </div>
                </div>
              )}
            </section>

            {/* RIGHT DRAWER */}
            <aside className="flex flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
              <div className="flex border-b border-bim-line bg-bim-surfaceAlt">
                <button
                  type="button"
                  onClick={() => setDrawerMode("issue")}
                  className={`flex-1 border-b-2 py-2.5 text-xs font-bold ${
                    drawerMode === "issue"
                      ? "border-bim-brand bg-bim-surface text-bim-brandDark"
                      : "border-transparent text-bim-ink2"
                  }`}
                >
                  📌 {isTH ? "รายละเอียด Issue" : "Issue Detail"} ({selectedIssue?.displayId})
                </button>
                <button
                  type="button"
                  onClick={() => setDrawerMode("room")}
                  className={`flex-1 border-b-2 py-2.5 text-xs font-bold ${
                    drawerMode === "room"
                      ? "border-bim-brand bg-bim-surface text-bim-brandDark"
                      : "border-transparent text-bim-ink2"
                  }`}
                >
                  🏠 {isTH ? "ห้อง & Checklist" : "Room & Checklist"} ({selectedRoom.code})
                </button>
              </div>

              <div className="flex-1 space-y-3 overflow-y-auto p-3">
                {drawerMode === "issue" && selectedIssue ? (
                  <>
                    <div>
                      <div className="mb-1 flex flex-wrap items-center justify-between gap-1.5">
                        <div className="flex items-center gap-1.5">
                          <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                            {selectedIssue.displayId}
                          </span>
                          {selectedIssue.roomId && (
                            <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                              🏠 {selectedIssue.roomId.toUpperCase()}
                            </span>
                          )}
                        </div>
                        <span
                          className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                            STATUS_BADGE[selectedIssue.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                          }`}
                        >
                          {selectedIssue.status}
                        </span>
                      </div>
                      <div className="text-sm font-bold text-bim-ink">{selectedIssue.title}</div>
                      <div className="mt-1 text-[11px] text-bim-ink2">
                        <b>Assignee:</b> {selectedIssue.assignee || "Unassigned"} ·{" "}
                        <b>Watchers:</b> {selectedIssue.watchers.join(", ") || "—"}
                      </div>
                      {selectedIssue.elementRefs.length > 0 && (
                        <div className="mt-1.5 flex flex-wrap gap-1">
                          {selectedIssue.elementRefs.map((el, i) => (
                            <span
                              key={i}
                              className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info"
                            >
                              #{el.elementId} {el.model}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>

                    <BeforeAfterWipe
                      issueTitle={selectedIssue.title}
                      images={selectedIssue.images}
                      canClose={selectedIssue.status !== "Closed"}
                      onAttachAfter={(url) => handleAttachAfter(selectedIssue.id, url)}
                      onApproveClose={() => handleApproveClose(selectedIssue.id)}
                      lang={lang}
                    />

                    <ActivityTimeline
                      entries={selectedIssue.timeline}
                      lang={lang}
                      onPostComment={(txt) => handlePostComment(selectedIssue.id, txt)}
                    />
                  </>
                ) : (
                  <>
                    <div>
                      <div className="mb-1 flex items-center justify-between gap-2">
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          {selectedRoom.code} · {selectedRoom.zone}
                        </span>
                        {(() => {
                          const ru = computeEffectiveRoomStatus(selectedRoom, issues);
                          return (
                            <span
                              className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                STATUS_BADGE[ru.effectiveStatus] ?? "bg-bim-neutralSoft text-bim-ink2"
                              }`}
                            >
                              {ru.effectiveStatus} {ru.openCount > 0 ? `(${ru.openCount} Open)` : "✓"}
                            </span>
                          );
                        })()}
                      </div>
                      <div className="text-sm font-bold text-bim-ink">{selectedRoom.roomName}</div>
                      <div className="mt-0.5 text-[11px] text-bim-ink2">
                        Area: {selectedRoom.areaSqm ?? "—"} m² · Grid: {selectedRoom.gridLine || "—"}
                      </div>
                    </div>

                    <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-2.5">
                      <div className="mb-2 text-[10px] font-bold uppercase text-bim-ink3">
                        {isTH ? "BIM Issues ในห้องนี้ (Auto-Link)" : "Linked BIM Issues"}
                      </div>
                      <div className="space-y-1.5">
                        {issues
                          .filter((i) => i.roomId === selectedRoom.id)
                          .map((ri) => (
                            <button
                              key={ri.id}
                              type="button"
                              onClick={() => {
                                setSelectedIssueId(ri.id);
                                setDrawerMode("issue");
                              }}
                              className="flex w-full items-center justify-between rounded border border-bim-line bg-bim-surface px-2.5 py-2 text-left hover:border-bim-brand"
                            >
                              <div className="min-w-0 pr-2">
                                <div className="truncate text-xs font-bold text-bim-ink">
                                  {ri.displayId} · {ri.title}
                                </div>
                                <div className="text-[10.5px] text-bim-ink2">{ri.assignee || "Unassigned"}</div>
                              </div>
                              <span
                                className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                  STATUS_BADGE[ri.status] ?? "bg-bim-neutralSoft text-bim-ink2"
                                }`}
                              >
                                {ri.status}
                              </span>
                            </button>
                          ))}
                      </div>
                    </div>

                    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
                      <div className="mb-1.5 text-[10px] font-bold uppercase text-bim-ink3">
                        Inspection Checklist ({selectedRoom.checkItems.length})
                      </div>
                      <div className="divide-y divide-bim-line">
                        {selectedRoom.checkItems.map((chk) => (
                          <div key={chk.id} className="flex items-start gap-2 py-1.5 text-xs">
                            <span
                              className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                                chk.status === "Passed"
                                  ? "bg-bim-successSoft text-bim-success"
                                  : chk.status === "Issue"
                                    ? "bg-bim-dangerSoft text-bim-danger"
                                    : "bg-bim-warnSoft text-bim-warn"
                              }`}
                            >
                              {chk.status}
                            </span>
                            <div>
                              <div className="font-semibold text-bim-ink">{chk.text}</div>
                              <div className="text-[10.5px] text-bim-ink2">
                                {chk.assignee} {chk.note ? `· ${chk.note}` : ""}
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>
                  </>
                )}
              </div>
            </aside>
          </div>
        )}

        {tab === "schedule" && (
          <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
            <div className="border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs font-bold text-bim-ink">
              {isTH ? "ตารางสรุปความพร้อมห้อง & สถานะ BIM Issue อัตโนมัติ" : "Room Clearance Schedule (Auto-Rollup)"}
            </div>
            <div className="overflow-x-auto">
              <table className="w-full border-collapse text-left text-xs">
                <thead>
                  <tr className="bg-[#1E3A5F] text-[11px] font-bold text-white">
                    <th className="px-3 py-2">Room</th>
                    <th className="px-3 py-2">Name</th>
                    <th className="px-3 py-2">Zone</th>
                    <th className="px-3 py-2">Linked Issues</th>
                    <th className="px-3 py-2">Effective Status</th>
                    <th className="px-3 py-2">Action</th>
                  </tr>
                </thead>
                <tbody>
                  {DEMO_ROOMS.map((rm, idx) => {
                    const ru = computeEffectiveRoomStatus(rm, issues);
                    return (
                      <tr key={rm.id} className={idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"}>
                        <td className="border-b border-bim-line px-3 py-2 font-bold">{rm.code}</td>
                        <td className="border-b border-bim-line px-3 py-2">{rm.roomName}</td>
                        <td className="border-b border-bim-line px-3 py-2">{rm.zone}</td>
                        <td className="border-b border-bim-line px-3 py-2">
                          {ru.openCount > 0 ? (
                            <span className="rounded-full bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger">
                              {ru.openCount} Open
                            </span>
                          ) : (
                            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                              0 Open
                            </span>
                          )}{" "}
                          <span className="text-bim-ink3">({ru.totalCount} total)</span>
                        </td>
                        <td className="border-b border-bim-line px-3 py-2">
                          <span
                            className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                              STATUS_BADGE[ru.effectiveStatus] ?? "bg-bim-neutralSoft text-bim-ink2"
                            }`}
                          >
                            {ru.effectiveStatus}
                          </span>
                        </td>
                        <td className="border-b border-bim-line px-3 py-2">
                          <button
                            type="button"
                            onClick={() => {
                              setSelectedRoomId(rm.id);
                              setDrawerMode("room");
                              setTab("plan2d");
                            }}
                            className="rounded border border-bim-lineStrong px-2 py-1 text-[11px] font-semibold hover:bg-bim-surfaceAlt"
                          >
                            {isTH ? "เปิดบนแปลน 2D" : "Open Plan"}
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>
        )}

        {tab === "sync" && (
          <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
            <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? "นำเข้าแพ็กเกจ .bimsync จาก Navisworks / Revit" : "Import .bimsync Package (Navisworks / Revit)"}
              </h2>
              <p className="mt-1 text-xs text-bim-ink2">
                {isTH
                  ? "เลือกไฟล์ .bimsync เพื่อทดสอบอ่าน Issue, พิกัด 3D, ElementRefs, ภาพ Before/After และ team_directory.json บนหน้าเว็บทันที"
                  : "Select any .bimsync archive exported from BIM Issue Manager v3.x to inspect live Issues, Before/After images, and Team Directory."}
              </p>

              <label className="mt-3 inline-flex cursor-pointer items-center gap-2 rounded-md bg-bim-brand px-3.5 py-2 text-xs font-semibold text-white hover:bg-bim-brandDark">
                📦 {isTH ? "เลือกไฟล์ .bimsync..." : "Choose .bimsync file..."}
                <input type="file" accept=".bimsync,.zip" className="hidden" onChange={handleImportBimsync} />
              </label>

              {syncError && (
                <div className="mt-3 rounded border border-bim-danger/30 bg-bim-dangerSoft p-2.5 text-xs text-bim-danger">
                  {syncError}
                </div>
              )}

              {lastSync && (
                <div className="mt-3 rounded-md border border-bim-line bg-bim-surfaceAlt p-3 text-xs">
                  <div className="font-bold text-bim-success">✓ Imported Package: {lastSync.sourceModelName}</div>
                  <div className="mt-1 text-bim-ink2">
                    Host: {lastSync.sourceHostApp} · Coord: {lastSync.coordinateMode} · Issues:{" "}
                    <b>{lastSync.issueCount}</b> · Before: <b>{lastSync.beforeCount}</b> · After:{" "}
                    <b>{lastSync.afterCount}</b> · Team: <b>{lastSync.teamMemberCount}</b>
                  </div>
                </div>
              )}
            </div>

            <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
              <h2 className="text-sm font-bold text-bim-ink">
                {isTH ? "ทำเนียบทีมกลาง (Team Directory)" : "Shared Team Directory"}
              </h2>
              <div className="mt-2.5 space-y-1.5">
                {teamMembers.map((m) => (
                  <div
                    key={m.displayName}
                    className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2 text-xs"
                  >
                    <div>
                      <span className="font-bold text-bim-ink">{m.displayName}</span>{" "}
                      <span className="text-bim-ink2">· {m.role}</span>
                    </div>
                    <div className="flex items-center gap-1.5">
                      {m.disciplineCode && (
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          [{m.disciplineCode}]
                        </span>
                      )}
                      {m.isAdmin && (
                        <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                          Admin
                        </span>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
