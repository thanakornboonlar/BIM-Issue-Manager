"use client";

import React, { useMemo, useRef, useState } from "react";
import RoomCore, { type RoomPoint } from "@/lib/room-core";
import { autoFitIssueCoordinateBounds, computeEffectiveRoomStatus } from "@/lib/spatial-link";
import type { BimIssueModel, FloorModel, FloorScaleData, RoomModel } from "@/lib/types";

interface RoomPlannerCanvasProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  isImported: boolean;
  activeFloor: FloorModel | null;
  rooms: RoomModel[];
  issues: BimIssueModel[];
  selectedRoomId: string;
  selectedIssueId: string;
  onlyOpenPins: boolean;
  uploadedPlanUrl: string | null;
  planOpacity: number;
  lastModelName?: string;
  onToggleOpenPins: () => void;
  onUploadPlanImage: (e: React.ChangeEvent<HTMLInputElement>) => void;
  onClearPlanImage: () => void;
  onChangePlanOpacity: (val: number) => void;
  onSelectRoom: (roomId: string) => void;
  onSelectIssue: (issueId: string, roomId?: string) => void;
  onUpdateRoomPolygons: (roomId: string, polygons: RoomPoint[][], areaSqm?: number) => void;
  onAddRoom: (room: RoomModel) => void;
  onUpdateFloorScale: (floorId: string, scale: FloorScaleData) => void;
  onOpen3dView: () => void;
  onCut3dByRoom: (roomId: string) => void;
}

const PIN_HEX: Record<string, string> = {
  Open: "#B42318",
  InProgress: "#0F6CBD",
  Pending: "#B45309",
  InReview: "#9A6700",
  Closed: "#15803D",
};

interface AiCandidate {
  id: string;
  code: string;
  roomName: string;
  zone: string;
  polygons: RoomPoint[][];
  confidence: number;
  verified: boolean;
  selected: boolean;
}

function shortPinLabel(displayId: string, fallbackIndex: number): string {
  const m = /(\d+)$/.exec(displayId.trim());
  if (m) return String(Number(m[1]));
  return displayId.slice(0, 4) || String(fallbackIndex + 1);
}

export function RoomPlannerCanvas({
  lang,
  isReadOnly,
  isImported,
  activeFloor,
  rooms,
  issues,
  selectedRoomId,
  selectedIssueId,
  onlyOpenPins,
  uploadedPlanUrl,
  planOpacity,
  lastModelName,
  onToggleOpenPins,
  onUploadPlanImage,
  onClearPlanImage,
  onChangePlanOpacity,
  onSelectRoom,
  onSelectIssue,
  onUpdateRoomPolygons,
  onAddRoom,
  onUpdateFloorScale,
  onOpen3dView,
  onCut3dByRoom,
}: RoomPlannerCanvasProps) {
  const isTH = lang === "th";
  const svgRef = useRef<SVGSVGElement | null>(null);

  const [toolMode, setToolMode] = useState<"select" | "editVertex" | "drawRoom" | "scale">("select");
  const [draftPoints, setDraftPoints] = useState<RoomPoint[]>([]);
  const [newRoomCode, setNewRoomCode] = useState("RM-NEW");
  const [newRoomName, setNewRoomName] = useState("New MEP Zone");
  const [scalePoints, setScalePoints] = useState<RoomPoint[]>([]);
  const [scaleMetersInput, setScaleMetersInput] = useState("12.0");
  const [errorToast, setErrorToast] = useState("");
  const [draggingVertex, setDraggingVertex] = useState<{ roomId: string; partIdx: number; ptIdx: number } | null>(null);

  // AI Floor Plan Review Modal
  const [aiOpen, setAiOpen] = useState(false);
  const [aiLoading, setAiLoading] = useState(false);
  const [aiCandidates, setAiCandidates] = useState<AiCandidate[]>([]);
  const [aiNote, setAiNote] = useState("");

  const coordFit = useMemo(
    () => (isImported ? autoFitIssueCoordinateBounds(issues) : { bounds: null, positions: new Map() }),
    [isImported, issues]
  );

  const zoneSummary = useMemo(() => {
    if (rooms.length === 0) return { total: "—", zones: "" };
    try {
      return RoomCore.areaSummaryText(rooms, activeFloor?.scale);
    } catch {
      const total = rooms.reduce((acc, r) => acc + (r.areaSqm ?? 0), 0);
      return { total: `${total.toFixed(1)} m²`, zones: "" };
    }
  }, [rooms, activeFloor?.scale]);

  const clientToPlanCoords = (e: React.MouseEvent<SVGSVGElement>): RoomPoint => {
    const svg = svgRef.current;
    if (!svg) return { x: 50, y: 50 };
    const rect = svg.getBoundingClientRect();
    const xPct = Math.max(0, Math.min(100, ((e.clientX - rect.left) / Math.max(1, rect.width)) * 100));
    const ySvg = Math.max(0, Math.min(62, ((e.clientY - rect.top) / Math.max(1, rect.height)) * 62));
    const yPct = Math.max(0, Math.min(100, ySvg / 0.6));
    return { x: Math.round(xPct * 100) / 100, y: Math.round(yPct * 100) / 100 };
  };

  const handleSvgClick = (e: React.MouseEvent<SVGSVGElement>) => {
    if (isReadOnly) return;
    if (toolMode === "drawRoom") {
      const pt = clientToPlanCoords(e);
      setErrorToast("");
      setDraftPoints((prev) => [...prev, pt]);
    } else if (toolMode === "scale") {
      const pt = clientToPlanCoords(e);
      setErrorToast("");
      setScalePoints((prev) => (prev.length >= 2 ? [pt] : [...prev, pt]));
    }
  };

  const handleSvgMouseMove = (e: React.MouseEvent<SVGSVGElement>) => {
    if (!draggingVertex || isReadOnly) return;
    const pt = clientToPlanCoords(e);
    const room = rooms.find((r) => r.id === draggingVertex.roomId);
    if (!room) return;
    const nextPolys = room.polygons.map((ring, pIdx) =>
      pIdx !== draggingVertex.partIdx
        ? ring
        : ring.map((oldPt, vIdx) => (vIdx === draggingVertex.ptIdx ? pt : oldPt))
    );
    try {
      const valid = RoomCore.polygons(nextPolys);
      let nextArea = room.areaSqm;
      if (activeFloor?.scale) {
        const m = RoomCore.roomMetrics({ polygons: valid, area: room.area }, activeFloor.scale);
        if (m.areaSqm != null) nextArea = Number(m.areaSqm.toFixed(2));
      }
      setErrorToast("");
      onUpdateRoomPolygons(room.id, valid, nextArea);
    } catch (err) {
      setErrorToast(err instanceof Error ? err.message : "Invalid vertex position");
    }
  };

  const handleFinishDrawRoom = () => {
    if (draftPoints.length < 3) {
      setErrorToast(isTH ? "กรุณาคลิกอย่างน้อย 3 จุดเพื่อปิดรูปห้อง" : "Click at least 3 points");
      return;
    }
    try {
      const validRing = RoomCore.ring(draftPoints);
      const validPolys = [validRing];
      let areaSqm: number | undefined;
      if (activeFloor?.scale) {
        const m = RoomCore.roomMetrics({ polygons: validPolys }, activeFloor.scale);
        if (m.areaSqm != null) areaSqm = Number(m.areaSqm.toFixed(2));
      }
      const created: RoomModel = {
        id: `rm-${Date.now()}`,
        floorId: activeFloor?.id || "fl-l02",
        code: newRoomCode.trim() || `RM-${rooms.length + 1}`,
        roomName: newRoomName.trim() || "Custom Room",
        zone: "GENERAL",
        color: "#0F6CBD",
        polygons: validPolys,
        manualStatus: "Pending",
        areaSqm,
        checkItems: [],
        review: { source: "manual", status: "verified", reviewedAt: new Date().toISOString() },
      };
      onAddRoom(created);
      setDraftPoints([]);
      setToolMode("select");
      setErrorToast("");
    } catch (err) {
      setErrorToast(err instanceof Error ? err.message : "Invalid polygon geometry");
    }
  };

  const handleApplyScale = () => {
    if (scalePoints.length !== 2 || !activeFloor) return;
    const distM = Number(scaleMetersInput);
    try {
      const widthM = RoomCore.computeScaleFromPoints(scalePoints[0], scalePoints[1], distM, 1.613);
      onUpdateFloorScale(activeFloor.id, { widthM: Number(widthM.toFixed(2)), aspect: 1.613, unit: "m" });
      setScalePoints([]);
      setToolMode("select");
      setErrorToast("");
    } catch (err) {
      setErrorToast(err instanceof Error ? err.message : "Scale calibration failed");
    }
  };

  const handleOpenAiModal = async () => {
    setAiOpen(true);
    setAiLoading(true);
    setAiNote("");
    try {
      const res = await fetch("/api/ai/analyze-floor", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          floorCode: activeFloor?.floorCode ?? "L02",
          imageDataUrl: uploadedPlanUrl ?? undefined,
        }),
      });
      const json = (await res.json()) as { candidates?: AiCandidate[]; note?: string };
      setAiCandidates(json.candidates ?? []);
      setAiNote(json.note ?? "");
    } catch {
      setAiNote(isTH ? "ไม่สามารถติดต่อ AI Endpoint ได้" : "Failed to call AI endpoint");
    } finally {
      setAiLoading(false);
    }
  };

  const handleCommitAi = () => {
    const chosen = aiCandidates.filter((c) => c.verified && c.selected);
    for (const c of chosen) {
      try {
        const validPolys = RoomCore.polygons(c.polygons);
        onAddRoom({
          id: `rm-ai-${c.id}-${Date.now()}`,
          floorId: activeFloor?.id || "fl-l02",
          code: c.code,
          roomName: c.roomName,
          zone: c.zone,
          color: "#0F6CBD",
          polygons: validPolys,
          manualStatus: "Pending",
          checkItems: [],
          review: {
            source: "ai",
            status: "verified",
            confidence: c.confidence,
            reviewedAt: new Date().toISOString(),
          },
        });
      } catch {
        // skip invalid ring
      }
    }
    setAiOpen(false);
  };

  const unmappedCount = isImported ? issues.filter((i) => !coordFit.positions.has(i.id)).length : 0;

  return (
    <section className="flex min-h-[380px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3.5 py-2">
        <div className="flex flex-wrap items-center gap-2 text-xs font-bold text-bim-ink">
          <span>
            {isImported
              ? isTH
                ? "แผนผังพิกัดประเด็น 2D (Auto-Fit จากพิกัด 3D)"
                : "2D Issue Coordinate Plan"
              : isTH
                ? "แปลนห้อง 2D (Polygon + Vertex + Scale + AI)"
                : "2D Room Clash Planner"}
          </span>
          {!isImported && rooms.length > 0 && (
            <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {zoneSummary.total}
            </span>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          <button
            type="button"
            onClick={onToggleOpenPins}
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              onlyOpenPins
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            {isTH ? "เฉพาะงานค้าง" : "Active Only"}
          </button>

          {!isReadOnly && (
            <>
              <button
                type="button"
                onClick={() => {
                  setDraftPoints([]);
                  setToolMode(toolMode === "drawRoom" ? "select" : "drawRoom");
                }}
                className={`h-7 rounded border px-2 text-[11px] font-semibold ${
                  toolMode === "drawRoom"
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink"
                }`}
              >
                + {isTH ? "วาดห้อง" : "Draw Room"}
              </button>

              {rooms.length > 0 && (
                <button
                  type="button"
                  onClick={() => setToolMode(toolMode === "editVertex" ? "select" : "editVertex")}
                  className={`h-7 rounded border px-2 text-[11px] font-semibold ${
                    toolMode === "editVertex"
                      ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                      : "border-bim-lineStrong bg-bim-surface text-bim-ink"
                  }`}
                >
                  ✏️ Vertex
                </button>
              )}

              <button
                type="button"
                onClick={() => {
                  setScalePoints([]);
                  setToolMode(toolMode === "scale" ? "select" : "scale");
                }}
                className={`h-7 rounded border px-2 text-[11px] font-semibold ${
                  toolMode === "scale"
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink"
                }`}
              >
                📏 Scale
              </button>

              <button
                type="button"
                onClick={handleOpenAiModal}
                className="h-7 rounded border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white"
              >
                🤖 AI ตรวจแปลน
              </button>

              <label className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
                🖼 {isTH ? "แปลนพื้น" : "Plan"}
                <input type="file" accept="image/*" className="hidden" onChange={onUploadPlanImage} />
              </label>
              {uploadedPlanUrl && (
                <button
                  type="button"
                  onClick={onClearPlanImage}
                  className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                >
                  ✕
                </button>
              )}
            </>
          )}

          {selectedRoomId && rooms.length > 0 && (
            <button
              type="button"
              onClick={() => onCut3dByRoom(selectedRoomId)}
              className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
            >
              ✂ {isTH ? "ตัด 3D ห้องนี้" : "Cut Room 3D"}
            </button>
          )}

          <button
            type="button"
            onClick={onOpen3dView}
            className="h-7 rounded bg-bim-brand px-2.5 text-[11px] font-semibold text-white hover:bg-bim-brandDark"
          >
            🧊 3D
          </button>
        </div>
      </div>

      {/* Contextual Draw / Scale / Error Strip */}
      {(toolMode === "drawRoom" || toolMode === "scale" || errorToast) && (
        <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-brandSoft px-3.5 py-1.5 text-xs">
          {toolMode === "drawRoom" && (
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-bold text-bim-brandDark">
                ✏️ {isTH ? `คลิกลงบนแปลนเพื่อวางจุด (${draftPoints.length} จุด)` : `Click plan vertices (${draftPoints.length})`}
              </span>
              <input
                type="text"
                value={newRoomCode}
                onChange={(e) => setNewRoomCode(e.target.value)}
                className="h-6 w-20 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
                placeholder="RM-Code"
              />
              <input
                type="text"
                value={newRoomName}
                onChange={(e) => setNewRoomName(e.target.value)}
                className="h-6 w-32 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
                placeholder="Room Name"
              />
              <button
                type="button"
                onClick={() => setDraftPoints((p) => p.slice(0, -1))}
                className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px] font-semibold"
              >
                ↶ {isTH ? "ย้อนจุด" : "Undo"}
              </button>
              <button
                type="button"
                onClick={handleFinishDrawRoom}
                className="h-6 rounded bg-bim-brand px-2.5 text-[11px] font-semibold text-white"
              >
                ✓ {isTH ? "จบขอบเขต" : "Finish"}
              </button>
              <button
                type="button"
                onClick={() => {
                  setDraftPoints([]);
                  setToolMode("select");
                }}
                className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px]"
              >
                {isTH ? "ยกเลิก" : "Cancel"}
              </button>
            </div>
          )}

          {toolMode === "scale" && (
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-bold text-bim-brandDark">
                📏 {isTH ? `คลิก 2 จุดอ้างอิง (${scalePoints.length}/2)` : `Click 2 points (${scalePoints.length}/2)`}
              </span>
              <input
                type="number"
                step="0.5"
                value={scaleMetersInput}
                onChange={(e) => setScaleMetersInput(e.target.value)}
                className="h-6 w-16 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
              />
              <span>m</span>
              <button
                type="button"
                disabled={scalePoints.length !== 2}
                onClick={handleApplyScale}
                className="h-6 rounded bg-bim-brand px-2.5 text-[11px] font-semibold text-white disabled:opacity-40"
              >
                ✓ Apply Scale
              </button>
            </div>
          )}

          {errorToast && <span className="font-bold text-bim-danger">⚠ {errorToast}</span>}
        </div>
      )}

      <div className="cad-grid-backdrop flex flex-1 flex-col items-center justify-start overflow-auto p-3">
        {(isImported || uploadedPlanUrl || zoneSummary.zones) && (
          <div className="mb-2 flex w-full max-w-3xl flex-wrap items-center justify-between gap-2 rounded-md border border-bim-lineStrong bg-white/95 px-3 py-1.5 text-[11px] text-bim-ink2 shadow-sm">
            <div>
              <b>{isImported ? lastModelName || "Imported .bimsync" : activeFloor?.floorName}</b>
              {isImported && (
                <>
                  {" "}
                  · {isTH ? "ปักหมุดพิกัด 3D:" : "Mapped 3D pins:"}{" "}
                  <b>
                    {coordFit.bounds?.mappedCount ?? 0} / {issues.length}
                  </b>
                </>
              )}
              {!isImported && zoneSummary.zones && <span className="ml-2 text-bim-ink3">{zoneSummary.zones}</span>}
            </div>
            <div className="flex items-center gap-3">
              {coordFit.bounds && (
                <span className="font-mono text-[10px] text-bim-ink3">
                  X [{coordFit.bounds.minX.toFixed(1)}..{coordFit.bounds.maxX.toFixed(1)}m] · Y [
                  {coordFit.bounds.minY.toFixed(1)}..{coordFit.bounds.maxY.toFixed(1)}m]
                </span>
              )}
              {uploadedPlanUrl && (
                <label className="flex items-center gap-1 text-[10px]">
                  <span>Opacity</span>
                  <input
                    type="range"
                    min={0.2}
                    max={1}
                    step={0.05}
                    value={planOpacity}
                    onChange={(e) => onChangePlanOpacity(Number(e.target.value))}
                    className="w-16 accent-bim-brand"
                  />
                </label>
              )}
            </div>
          </div>
        )}

        <div className="w-full max-w-3xl rounded-md border border-bim-lineStrong bg-white p-2 shadow-lg">
          <svg
            ref={svgRef}
            viewBox="0 0 100 62"
            onClick={handleSvgClick}
            onMouseMove={handleSvgMouseMove}
            onMouseUp={() => setDraggingVertex(null)}
            className={`w-full ${toolMode === "drawRoom" || toolMode === "scale" ? "cursor-crosshair" : ""}`}
          >
            {uploadedPlanUrl && (
              <image
                href={uploadedPlanUrl}
                x="0"
                y="0"
                width="100"
                height="62"
                preserveAspectRatio="xMidYMid meet"
                opacity={planOpacity}
              />
            )}

            {/* Gridlines */}
            <g stroke="#CBD5E1" strokeWidth="0.22" strokeDasharray="1 1">
              <line x1="9" y1="6" x2="91" y2="6" />
              <line x1="9" y1="31" x2="91" y2="31" />
              <line x1="9" y1="56" x2="91" y2="56" />
              <line x1="9" y1="6" x2="9" y2="56" />
              <line x1="50" y1="6" x2="50" y2="56" />
              <line x1="91" y1="6" x2="91" y2="56" />
            </g>
            <text x="94" y="9" fontSize="2.2" fontWeight="700" fill="#475569">
              N ↑
            </text>

            {/* Rooms Polygons (rendered whenever floor has rooms) */}
            {rooms.map((rm) => {
              const rollup = computeEffectiveRoomStatus(rm, issues);
              const isSel = rm.id === selectedRoomId;
              const fill =
                rollup.effectiveStatus === "Hold"
                  ? "rgba(253,236,234,0.72)"
                  : rollup.effectiveStatus === "In Review"
                    ? "rgba(254,249,195,0.72)"
                    : "rgba(231,246,236,0.7)";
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
                  onClick={(ev) => {
                    if (toolMode === "drawRoom" || toolMode === "scale") return;
                    ev.stopPropagation();
                    onSelectRoom(rm.id);
                  }}
                >
                  <polygon
                    points={pts}
                    fill={fill}
                    stroke={isSel ? "#0F172A" : stroke}
                    strokeWidth={isSel ? 0.55 : 0.35}
                  />
                  <text x={anchor.x + 1.5} y={anchor.y * 0.6 + 3.5} fontSize="2.2" fontWeight="700" fill={stroke}>
                    {rm.code} · {rollup.effectiveStatus}
                    {rollup.openCount > 0 ? ` (${rollup.openCount})` : " ✓"}
                  </text>
                  <text x={anchor.x + 1.5} y={anchor.y * 0.6 + 6.2} fontSize="1.8" fontWeight="600" fill="#0F172A">
                    {rm.roomName}
                  </text>
                  {toolMode === "editVertex" &&
                    isSel &&
                    rm.polygons.map((ring, pIdx) =>
                      ring.map((pt, vIdx) => (
                        <circle
                          key={`${pIdx}-${vIdx}`}
                          cx={pt.x}
                          cy={pt.y * 0.6}
                          r="1.35"
                          fill="#4338ca"
                          stroke="#fff"
                          strokeWidth="0.35"
                          className="cursor-move"
                          onMouseDown={(me) => {
                            me.stopPropagation();
                            setDraggingVertex({ roomId: rm.id, partIdx: pIdx, ptIdx: vIdx });
                          }}
                        />
                      ))
                    )}
                </g>
              );
            })}

            {/* Axis bounds for imported coordinate mode */}
            {isImported && coordFit.bounds && (
              <g fill="#64748B" fontSize="1.8" fontWeight="600">
                <text x="9" y="59.5">{coordFit.bounds.minX.toFixed(1)}m</text>
                <text x="91" y="59.5" textAnchor="end">
                  {coordFit.bounds.maxX.toFixed(1)}m
                </text>
                <text x="2" y="8">{coordFit.bounds.maxY.toFixed(1)}m</text>
                <text x="2" y="56">{coordFit.bounds.minY.toFixed(1)}m</text>
              </g>
            )}

            {/* Issue Pins */}
            {issues.map((iss, idx) => {
              const fitted = isImported ? coordFit.positions.get(iss.id) : undefined;
              const px = isImported ? fitted?.xPct : iss.pin2dXPct ?? 20 + idx * 14;
              const pyRaw = isImported ? fitted?.yPct : iss.pin2dYPct ?? 35;
              if (px == null || pyRaw == null) return null;
              const py = pyRaw * 0.6;
              const isSel = iss.id === selectedIssueId;
              const col = PIN_HEX[iss.status] ?? "#0F6CBD";
              return (
                <g
                  key={iss.id}
                  className="cursor-pointer"
                  onClick={(ev) => {
                    if (toolMode === "drawRoom" || toolMode === "scale") return;
                    ev.stopPropagation();
                    onSelectIssue(iss.id, iss.roomId);
                  }}
                >
                  <title>{`${iss.displayId} · ${iss.title}`}</title>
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
                  <circle cx={px} cy={py} r="2.15" fill={col} stroke="#FFF" strokeWidth="0.4" />
                  <text x={px} y={py + 0.65} textAnchor="middle" fill="#FFF" fontSize="1.5" fontWeight="700">
                    {shortPinLabel(iss.displayId, idx)}
                  </text>
                </g>
              );
            })}

            {/* Draft Room Polygon Overlay */}
            {toolMode === "drawRoom" && draftPoints.length > 0 && (
              <g>
                <polyline
                  points={draftPoints.map((p) => `${p.x},${p.y * 0.6}`).join(" ")}
                  fill="rgba(15,108,189,0.16)"
                  stroke="#0F6CBD"
                  strokeWidth="0.5"
                  strokeDasharray="1 0.6"
                />
                {draftPoints.map((p, idx) => (
                  <circle key={idx} cx={p.x} cy={p.y * 0.6} r="1.2" fill="#0F6CBD" stroke="#FFF" strokeWidth="0.3" />
                ))}
              </g>
            )}

            {/* 2-Point Scale Line */}
            {toolMode === "scale" && scalePoints.length > 0 && (
              <g>
                {scalePoints.length === 2 && (
                  <line
                    x1={scalePoints[0].x}
                    y1={scalePoints[0].y * 0.6}
                    x2={scalePoints[1].x}
                    y2={scalePoints[1].y * 0.6}
                    stroke="#B45309"
                    strokeWidth="0.6"
                  />
                )}
                {scalePoints.map((p, idx) => (
                  <circle key={idx} cx={p.x} cy={p.y * 0.6} r="1.3" fill="#B45309" stroke="#FFF" strokeWidth="0.3" />
                ))}
              </g>
            )}
          </svg>
        </div>

        {isImported && unmappedCount > 0 && (
          <div className="mt-2 rounded-full border border-bim-line bg-white/90 px-3 py-1 text-[11px] text-bim-ink2">
            ℹ️{" "}
            {isTH
              ? `มี ${unmappedCount} ประเด็นที่ไม่มีพิกัด 3D — เลือกดูรายละเอียดได้จากรายการด้านซ้าย`
              : `${unmappedCount} issue(s) have no 3D PinMeters — select them from the issue list`}
          </div>
        )}
      </div>

      {/* AI REVIEW MODAL */}
      {aiOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4"
          onClick={() => setAiOpen(false)}
        >
          <div
            className="flex max-h-[88vh] w-full max-w-3xl flex-col overflow-hidden rounded-lg border border-bim-lineStrong bg-white shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <div>
                <div className="text-sm font-bold text-bim-ink">
                  🤖 {isTH ? "ตรวจทานห้องจาก AI ก่อนนำเข้า (Review Gate)" : "AI Floor Plan Review Gate"}
                </div>
                <div className="text-[11px] text-bim-ink3">
                  {aiNote ||
                    (isTH
                      ? "ยืนยันเฉพาะห้องที่ถูกต้อง ไม่เขียนทับห้องเดิมอัตโนมัติ"
                      : "Verify candidates explicitly before importing")}
                </div>
              </div>
              <button
                type="button"
                onClick={() => setAiOpen(false)}
                className="rounded border border-bim-lineStrong bg-white px-2.5 py-1 text-xs font-semibold"
              >
                ✕
              </button>
            </div>

            <div className="flex-1 space-y-2 overflow-y-auto p-4">
              {aiLoading ? (
                <div className="p-8 text-center text-xs text-bim-ink2">
                  ⏳ {isTH ? "กำลังวิเคราะห์แปลนห้องด้วย AI..." : "Analyzing floor plan with AI..."}
                </div>
              ) : (
                aiCandidates.map((c) => (
                  <div
                    key={c.id}
                    className={`flex flex-wrap items-center justify-between gap-2 rounded-md border p-3 text-xs ${
                      c.verified ? "border-bim-success bg-bim-successSoft/40" : "border-bim-line bg-bim-surfaceAlt"
                    }`}
                  >
                    <div>
                      <div className="font-bold text-bim-ink">
                        {c.code} · {c.roomName}{" "}
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] text-bim-brandDark">
                          {Math.round(c.confidence * 100)}%
                        </span>
                      </div>
                      <div className="text-[11px] text-bim-ink3">
                        Zone: {c.zone} · Vertices: {c.polygons[0]?.length ?? 0}
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() =>
                        setAiCandidates((prev) =>
                          prev.map((x) =>
                            x.id === c.id ? { ...x, verified: !x.verified, selected: !x.verified } : x
                          )
                        )
                      }
                      className={`rounded px-3 py-1.5 text-[11px] font-bold ${
                        c.verified
                          ? "bg-bim-success text-white"
                          : "border border-bim-lineStrong bg-white text-bim-ink hover:bg-bim-brandSoft"
                      }`}
                    >
                      {c.verified ? "✓ Verified" : isTH ? "ยืนยันห้องนี้" : "Verify Room"}
                    </button>
                  </div>
                ))
              )}
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <button
                type="button"
                onClick={() => setAiOpen(false)}
                className="h-8 rounded border border-bim-lineStrong bg-white px-3 text-xs font-semibold"
              >
                {isTH ? "ยกเลิก" : "Cancel"}
              </button>
              <button
                type="button"
                disabled={aiCandidates.filter((c) => c.verified && c.selected).length === 0}
                onClick={handleCommitAi}
                className="h-8 rounded bg-bim-brand px-3.5 text-xs font-semibold text-white disabled:opacity-40"
              >
                ✓ {isTH ? `นำเข้า (${aiCandidates.filter((c) => c.verified && c.selected).length}) ห้อง` : "Import Verified"}
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
