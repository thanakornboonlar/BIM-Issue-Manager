"use client";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { autoFitGridAxesCalibration, projectGridAxisToPlanPct } from "@/lib/ifc-grid-plan";
import RoomCore, { type RoomPoint } from "@/lib/room-core";
import { autoFitIssueCoordinateBounds, computeEffectiveRoomStatus, projectMetersToPlanPct } from "@/lib/spatial-link";
import type { BimIssueModel, FloorModel, FloorScaleData, IfcGridAxisLine, RoomModel } from "@/lib/types";

interface RoomPlannerCanvasProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  isImported: boolean;
  activeFloor: FloorModel | null;
  rooms: RoomModel[];
  issues: BimIssueModel[];
  ifcGridAxes?: IfcGridAxisLine[];
  selectedRoomId: string;
  selectedIssueId: string;
  onlyOpenPins: boolean;
  uploadedPlanUrl: string | null;
  planOpacity: number;
  lastModelName?: string;
  canUndo?: boolean;
  canRedo?: boolean;
  multiPartTargetRoomId?: string | null;
  onUndo?: () => void;
  onRedo?: () => void;
  onToggleOpenPins: () => void;
  onUploadPlanImage: (e: React.ChangeEvent<HTMLInputElement>) => void;
  onClearPlanImage: () => void;
  onChangePlanOpacity: (val: number) => void;
  onSelectRoom: (roomId: string) => void;
  onSelectIssue: (issueId: string, roomId?: string) => void;
  onUpdateRoomPolygons: (roomId: string, polygons: RoomPoint[][], areaSqm?: number, recordUndo?: boolean) => void;
  onAddRoom: (room: RoomModel) => void;
  onFinishAddRoomPart?: (roomId: string, ring: RoomPoint[]) => void;
  onCancelMultiPart?: () => void;
  onUpdateFloorScale: (floorId: string, scale: FloorScaleData) => void;
  onClearFloorScale?: (floorId: string) => void;
  onSortRooms?: (mode: "topToBottom" | "byZone") => void;
  onExportCsv?: (scope: "floor" | "building" | "project") => void;
  onAddFloor?: () => void;
  onRenameFloor?: (name: string) => void;
  onDeleteFloor?: () => void;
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
  ifcGridAxes = [],
  selectedRoomId,
  selectedIssueId,
  onlyOpenPins,
  uploadedPlanUrl,
  planOpacity,
  lastModelName,
  canUndo = false,
  canRedo = false,
  multiPartTargetRoomId = null,
  onUndo,
  onRedo,
  onToggleOpenPins,
  onUploadPlanImage,
  onClearPlanImage,
  onChangePlanOpacity,
  onSelectRoom,
  onSelectIssue,
  onUpdateRoomPolygons,
  onAddRoom,
  onFinishAddRoomPart,
  onCancelMultiPart,
  onUpdateFloorScale,
  onClearFloorScale,
  onSortRooms,
  onExportCsv,
  onAddFloor,
  onRenameFloor,
  onDeleteFloor,
  onOpen3dView,
  onCut3dByRoom,
}: RoomPlannerCanvasProps) {
  const isTH = lang === "th";
  const viewportRef = useRef<HTMLDivElement | null>(null);
  const svgRef = useRef<SVGSVGElement | null>(null);

  const [toolMode, setToolMode] = useState<"select" | "editVertex" | "drawRoom" | "scale">("select");
  const [draftPoints, setDraftPoints] = useState<RoomPoint[]>([]);
  const [hoverPoint, setHoverPoint] = useState<RoomPoint | null>(null);
  const [shiftHeld, setShiftHeld] = useState(false);
  const [orthoLocked, setOrthoLocked] = useState(false);
  const [newRoomCode, setNewRoomCode] = useState("RM-NEW");
  const [newRoomName, setNewRoomName] = useState("New MEP Zone");
  const [scalePoints, setScalePoints] = useState<RoomPoint[]>([]);
  const [scaleMetersInput, setScaleMetersInput] = useState("12.0");
  const [scaleOrtho, setScaleOrtho] = useState(true);
  const [errorToast, setErrorToast] = useState("");

  // Vertex drag or Whole-room move drag
  const [draggingVertex, setDraggingVertex] = useState<{ roomId: string; partIdx: number; ptIdx: number } | null>(null);
  const dragUndoRecordedRef = useRef(false);
  const draggingRoomMoveRef = useRef<{
    roomId: string;
    startPt: RoomPoint;
    origPolygons: RoomPoint[][];
    moved: boolean;
  } | null>(null);
  const suppressNextRoomClickRef = useRef(false);

  // CAD Viewport Zoom / Pan / Fullscreen & Display Options (GAS Parity)
  const [zoom, setZoom] = useState(1);
  const [pan, setPan] = useState<{ x: number; y: number }>({ x: 0, y: 0 });
  const [panMode, setPanMode] = useState(false);
  const [spaceHeld, setSpaceHeld] = useState(false);
  const panDragRef = useRef<{ startX: number; startY: number; origX: number; origY: number } | null>(null);
  const [isFullscreen, setIsFullscreen] = useState(false);

  const [highlightAlpha, setHighlightAlpha] = useState(0.72);
  const [hideHighlights, setHideHighlights] = useState(false);
  const [labelDensity, setLabelDensity] = useState<"full" | "compact" | "hover">("full");
  const [showRoomArea, setShowRoomArea] = useState(true);
  const [showZoneBadge, setShowZoneBadge] = useState(false);
  const [showIfcGrids, setShowIfcGrids] = useState(true);
  const [zoneFilter, setZoneFilter] = useState<string>("ALL");
  const [showSequenceTable, setShowSequenceTable] = useState(false);
  const [floorMenuOpen, setFloorMenuOpen] = useState(false);

  // AI Floor Plan Review Modal
  const [aiOpen, setAiOpen] = useState(false);
  const [aiLoading, setAiLoading] = useState(false);
  const [aiCandidates, setAiCandidates] = useState<AiCandidate[]>([]);
  const [aiNote, setAiNote] = useState("");
  const [aiZoomRoom, setAiZoomRoom] = useState(false);

  // Switch automatically into drawRoom when multi-part drawing is requested from Drawer
  useEffect(() => {
    if (multiPartTargetRoomId) {
      setDraftPoints([]);
      setToolMode("drawRoom");
    }
  }, [multiPartTargetRoomId]);

  const handleFitView = useCallback(() => {
    setZoom(1);
    setPan({ x: 0, y: 0 });
  }, []);

  // Keyboard shortcuts: Space (Pan), Shift (Ortho 90°), F (Fullscreen), Esc (Exit draw / Fullscreen)
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const tgt = e.target as HTMLElement | null;
      const inInput =
        tgt && (tgt.tagName === "INPUT" || tgt.tagName === "TEXTAREA" || tgt.tagName === "SELECT" || tgt.isContentEditable);

      if (e.key === "Shift") setShiftHeld(true);
      if (e.code === "Space" && !inInput) {
        e.preventDefault();
        setSpaceHeld(true);
      }
      if (!inInput && e.key.toLowerCase() === "f" && !e.ctrlKey && !e.metaKey && !e.altKey) {
        e.preventDefault();
        setIsFullscreen((v) => !v);
      }
      if (e.key === "Escape") {
        if (isFullscreen) {
          setIsFullscreen(false);
        } else if (toolMode === "drawRoom" || toolMode === "scale") {
          setDraftPoints([]);
          setScalePoints([]);
          setToolMode("select");
          onCancelMultiPart?.();
        }
      }
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.key === "Shift") setShiftHeld(false);
      if (e.code === "Space") setSpaceHeld(false);
    };
    const onBlur = () => {
      setShiftHeld(false);
      setSpaceHeld(false);
    };
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
    };
  }, [isFullscreen, toolMode, onCancelMultiPart]);

  const coordFit = useMemo(
    () => (isImported ? autoFitIssueCoordinateBounds(issues) : { bounds: null, positions: new Map() }),
    [isImported, issues]
  );

  // Calibrate IFC grid lines onto 2D stage (either using activeFloor.planCalibration from 3D cut or auto-fitted box)
  const gridCalibration = useMemo(() => {
    if (activeFloor?.planImageUrl && activeFloor?.planCalibration) {
      return activeFloor.planCalibration;
    }
    if (ifcGridAxes.length > 0) {
      return autoFitGridAxesCalibration(ifcGridAxes, 1.613);
    }
    return null;
  }, [activeFloor?.planImageUrl, activeFloor?.planCalibration, ifcGridAxes]);

  const zoneStats = useMemo(() => {
    const map = new Map<string, { total: number; cleared: number }>();
    for (const rm of rooms) {
      const z = rm.zone || "GENERAL";
      const cur = map.get(z) ?? { total: 0, cleared: 0 };
      cur.total++;
      if (computeEffectiveRoomStatus(rm, issues).effectiveStatus === "Cleared") {
        cur.cleared++;
      }
      map.set(z, cur);
    }
    return Array.from(map.entries()).sort((a, b) => a[0].localeCompare(b[0]));
  }, [rooms, issues]);

  const visibleRooms = useMemo(() => {
    if (zoneFilter === "ALL") return rooms;
    return rooms.filter((r) => (r.zone || "GENERAL") === zoneFilter);
  }, [rooms, zoneFilter]);

  const zoneSummary = useMemo(() => {
    if (rooms.length === 0) return { total: "—", zones: "" };
    try {
      return RoomCore.areaSummaryText(rooms, activeFloor?.scale);
    } catch {
      const total = rooms.reduce((acc, r) => acc + (r.areaSqm ?? 0), 0);
      return { total: `${total.toFixed(1)} m²`, zones: "" };
    }
  }, [rooms, activeFloor?.scale]);

  const aspect = activeFloor?.scale?.aspect ?? 1.613;

  const clientToPlanCoords = (e: React.MouseEvent<SVGSVGElement>): RoomPoint => {
    const svg = svgRef.current;
    if (!svg) return { x: 50, y: 50 };
    const rect = svg.getBoundingClientRect();
    const xPct = Math.max(0, Math.min(100, ((e.clientX - rect.left) / Math.max(1, rect.width)) * 100));
    const ySvg = Math.max(0, Math.min(62, ((e.clientY - rect.top) / Math.max(1, rect.height)) * 62));
    const yPct = Math.max(0, Math.min(100, ySvg / 0.62));
    return { x: Math.round(xPct * 100) / 100, y: Math.round(yPct * 100) / 100 };
  };

  const getEffectiveDrawPoint = (raw: RoomPoint): RoomPoint => {
    const useOrtho = orthoLocked !== shiftHeld;
    if (!useOrtho || draftPoints.length === 0) return raw;
    return RoomCore.snapOrtho(draftPoints[draftPoints.length - 1], raw, aspect);
  };

  const getEffectiveScalePoint = (raw: RoomPoint): RoomPoint => {
    const useOrtho = scaleOrtho !== shiftHeld;
    if (!useOrtho || scalePoints.length === 0) return raw;
    return RoomCore.snapOrtho(scalePoints[0], raw, aspect);
  };

  const handleViewportWheel = (e: React.WheelEvent<HTMLDivElement>) => {
    e.preventDefault();
    const vp = viewportRef.current;
    if (!vp) return;
    const rect = vp.getBoundingClientRect();
    const cx = e.clientX - rect.left;
    const cy = e.clientY - rect.top;
    const factor = e.deltaY < 0 ? 1.14 : 0.88;
    const nextZoom = Math.max(0.4, Math.min(4.5, Number((zoom * factor).toFixed(3))));
    const ratio = nextZoom / zoom;
    setPan({
      x: cx - (cx - pan.x) * ratio,
      y: cy - (cy - pan.y) * ratio,
    });
    setZoom(nextZoom);
  };

  const handleViewportMouseDown = (e: React.MouseEvent<HTMLDivElement>) => {
    if (e.button === 1 || (e.button === 0 && (panMode || spaceHeld))) {
      e.preventDefault();
      panDragRef.current = {
        startX: e.clientX,
        startY: e.clientY,
        origX: pan.x,
        origY: pan.y,
      };
    }
  };

  const handleViewportMouseMove = (e: React.MouseEvent<HTMLDivElement>) => {
    if (panDragRef.current) {
      const dx = e.clientX - panDragRef.current.startX;
      const dy = e.clientY - panDragRef.current.startY;
      setPan({ x: panDragRef.current.origX + dx, y: panDragRef.current.origY + dy });
    }
  };

  const handleViewportMouseUp = () => {
    panDragRef.current = null;
  };

  const handleSvgClick = (e: React.MouseEvent<SVGSVGElement>) => {
    if (isReadOnly || panMode || spaceHeld) return;
    if (toolMode === "drawRoom") {
      const raw = clientToPlanCoords(e);
      const pt = getEffectiveDrawPoint(raw);
      setErrorToast("");
      setDraftPoints((prev) => [...prev, pt]);
    } else if (toolMode === "scale") {
      const raw = clientToPlanCoords(e);
      const pt = scalePoints.length === 1 ? getEffectiveScalePoint(raw) : raw;
      setErrorToast("");
      setScalePoints((prev) => (prev.length >= 2 ? [pt] : [...prev, pt]));
    }
  };

  const handleSvgMouseMove = (e: React.MouseEvent<SVGSVGElement>) => {
    const pt = clientToPlanCoords(e);
    if (toolMode === "drawRoom" || toolMode === "scale") {
      setHoverPoint(pt);
    }

    if (isReadOnly) return;

    // 1. Vertex drag (with optional Shift Ortho 90° relative to previous vertex)
    if (draggingVertex) {
      const room = rooms.find((r) => r.id === draggingVertex.roomId);
      if (!room) return;
      const ring = room.polygons[draggingVertex.partIdx] ?? [];
      let snappedPt = pt;
      if ((orthoLocked !== shiftHeld) && ring.length >= 2) {
        const prevIdx = (draggingVertex.ptIdx - 1 + ring.length) % ring.length;
        snappedPt = RoomCore.snapOrtho(ring[prevIdx], pt, aspect);
      }
      const nextPolys = room.polygons.map((r, pIdx) =>
        pIdx !== draggingVertex.partIdx
          ? r
          : r.map((oldPt, vIdx) => (vIdx === draggingVertex.ptIdx ? snappedPt : oldPt))
      );
      try {
        const valid = RoomCore.polygons(nextPolys);
        let nextArea = room.areaSqm;
        if (activeFloor?.scale) {
          const m = RoomCore.roomMetrics({ polygons: valid, area: room.area }, activeFloor.scale);
          if (m.areaSqm != null) nextArea = Number(m.areaSqm.toFixed(2));
        }
        setErrorToast("");
        const pushSnap = !dragUndoRecordedRef.current;
        dragUndoRecordedRef.current = true;
        onUpdateRoomPolygons(room.id, valid, nextArea, pushSnap);
      } catch (err) {
        setErrorToast(err instanceof Error ? err.message : "Invalid vertex position");
      }
      return;
    }

    // 2. Drag whole room in Select mode
    const moveState = draggingRoomMoveRef.current;
    if (moveState) {
      const dx = pt.x - moveState.startPt.x;
      const dy = pt.y - moveState.startPt.y;
      if (Math.hypot(dx, dy) > 0.35) {
        moveState.moved = true;
        suppressNextRoomClickRef.current = true;
      }
      if (moveState.moved) {
        const shifted = moveState.origPolygons.map((ring) =>
          ring.map((p) => ({
            x: Math.max(0, Math.min(100, Number((p.x + dx).toFixed(2)))),
            y: Math.max(0, Math.min(100, Number((p.y + dy).toFixed(2)))),
          }))
        );
        const pushSnap = !dragUndoRecordedRef.current;
        dragUndoRecordedRef.current = true;
        onUpdateRoomPolygons(moveState.roomId, shifted, undefined, pushSnap);
      }
    }
  };

  const handleSvgMouseUp = () => {
    dragUndoRecordedRef.current = false;
    if (draggingVertex) {
      setDraggingVertex(null);
    }
    if (draggingRoomMoveRef.current) {
      if (draggingRoomMoveRef.current.moved) {
        setTimeout(() => {
          suppressNextRoomClickRef.current = false;
        }, 40);
      }
      draggingRoomMoveRef.current = null;
    }
  };

  const handleInsertEdgeVertex = (room: RoomModel, partIdx: number, edgeIdx: number, pt: RoomPoint) => {
    try {
      const nextPolys = RoomCore.insertVertex(room.polygons, partIdx, edgeIdx, pt);
      let nextArea = room.areaSqm;
      if (activeFloor?.scale) {
        const m = RoomCore.roomMetrics({ polygons: nextPolys, area: room.area }, activeFloor.scale);
        if (m.areaSqm != null) nextArea = Number(m.areaSqm.toFixed(2));
      }
      setErrorToast("");
      onUpdateRoomPolygons(room.id, nextPolys, nextArea, true);
    } catch (err) {
      setErrorToast(err instanceof Error ? err.message : "Cannot insert vertex");
    }
  };

  const handleRemoveVertex = (room: RoomModel, partIdx: number, ptIdx: number) => {
    try {
      const nextPolys = RoomCore.removeVertex(room.polygons, partIdx, ptIdx);
      let nextArea = room.areaSqm;
      if (activeFloor?.scale) {
        const m = RoomCore.roomMetrics({ polygons: nextPolys, area: room.area }, activeFloor.scale);
        if (m.areaSqm != null) nextArea = Number(m.areaSqm.toFixed(2));
      }
      setErrorToast("");
      onUpdateRoomPolygons(room.id, nextPolys, nextArea, true);
    } catch (err) {
      setErrorToast(err instanceof Error ? err.message : "Need at least 3 vertices");
    }
  };

  const handleFinishDrawRoom = () => {
    if (draftPoints.length < 3) {
      setErrorToast(isTH ? "กรุณาคลิกอย่างน้อย 3 จุดเพื่อปิดรูปห้อง" : "Click at least 3 points");
      return;
    }
    try {
      const validRing = RoomCore.ring(draftPoints);
      if (multiPartTargetRoomId && onFinishAddRoomPart) {
        onFinishAddRoomPart(multiPartTargetRoomId, validRing);
        setDraftPoints([]);
        setToolMode("select");
        setErrorToast("");
        return;
      }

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
      const widthM = RoomCore.computeScaleFromPoints(scalePoints[0], scalePoints[1], distM, aspect);
      onUpdateFloorScale(activeFloor.id, {
        widthM: Number(widthM.toFixed(2)),
        aspect,
        unit: "m",
        p1: scalePoints[0],
        p2: scalePoints[1],
        refMeters: distM,
        ortho: scaleOrtho,
      });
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

  // Live hover endpoint for ortho rubber-band preview
  const liveDrawPoint =
    toolMode === "drawRoom" && hoverPoint && draftPoints.length > 0 ? getEffectiveDrawPoint(hoverPoint) : null;
  const liveScaleSecond =
    toolMode === "scale" && scalePoints.length === 1 && hoverPoint ? getEffectiveScalePoint(hoverPoint) : null;
  const scaleAngleDeg = useMemo(() => {
    const p1 = scalePoints[0];
    const p2 = scalePoints[1] ?? liveScaleSecond;
    if (!p1 || !p2) return null;
    const dx = p2.x - p1.x;
    const dy = (p2.y - p1.y) / aspect;
    if (Math.hypot(dx, dy) < 0.05) return null;
    return Number((Math.atan2(Math.abs(dy), Math.abs(dx)) * (180 / Math.PI)).toFixed(1));
  }, [scalePoints, liveScaleSecond, aspect]);

  return (
    <section
      className={
        isFullscreen
          ? "fixed inset-3 z-50 flex flex-col overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-2xl"
          : "flex min-h-[380px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full"
      }
    >
      {/* Top Toolbar */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
        <div className="flex flex-wrap items-center gap-1.5 text-xs font-bold text-bim-ink">
          <span>
            {isImported
              ? isTH
                ? "แผนผัง 2D พิกัด 3D"
                : "2D Issue Coordinate Plan"
              : isTH
                ? "แปลนห้อง 2D CAD"
                : "2D CAD Room Planner"}
          </span>
          {!isImported && rooms.length > 0 && (
            <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {zoneSummary.total}
            </span>
          )}
          {activeFloor?.scale && (
            <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
              📐 {activeFloor.scale.widthM.toFixed(1)}×{(activeFloor.scale.widthM / aspect).toFixed(1)}m
            </span>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1">
          {!isReadOnly && (onUndo || onRedo) && (
            <div className="inline-flex overflow-hidden rounded border border-bim-lineStrong bg-white">
              <button
                type="button"
                disabled={!canUndo}
                onClick={onUndo}
                title={isTH ? "ย้อนกลับ (Ctrl+Z)" : "Undo (Ctrl+Z)"}
                className="h-7 border-r border-bim-line px-2 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt disabled:opacity-35"
              >
                ↶
              </button>
              <button
                type="button"
                disabled={!canRedo}
                onClick={onRedo}
                title={isTH ? "ทำซ้ำ (Ctrl+Y)" : "Redo (Ctrl+Y)"}
                className="h-7 px-2 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt disabled:opacity-35"
              >
                ↷
              </button>
            </div>
          )}

          <button
            type="button"
            onClick={onToggleOpenPins}
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              onlyOpenPins
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            {isTH ? "เฉพาะค้าง" : "Active"}
          </button>

          {!isReadOnly && (
            <>
              <button
                type="button"
                onClick={() => {
                  setDraftPoints([]);
                  onCancelMultiPart?.();
                  setToolMode(toolMode === "drawRoom" ? "select" : "drawRoom");
                }}
                className={`h-7 rounded border px-2 text-[11px] font-semibold ${
                  toolMode === "drawRoom"
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink"
                }`}
              >
                + {isTH ? "วาดห้อง" : "Draw"}
              </button>

              {rooms.length > 0 && (
                <button
                  type="button"
                  onClick={() => setToolMode(toolMode === "editVertex" ? "select" : "editVertex")}
                  title={isTH ? "ลากจุดม่วง / คลิกจุดขาวเพิ่มมุม / ดับเบิลคลิกลบมุม" : "Drag purple / click white midpoint to insert / dbl-click to remove"}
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
                🤖 AI
              </button>

              <label className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
                🖼 {isTH ? "รูปแปลน" : "Plan"}
                <input type="file" accept="image/*" className="hidden" onChange={onUploadPlanImage} />
              </label>
              {uploadedPlanUrl && (
                <button
                  type="button"
                  onClick={onClearPlanImage}
                  title={isTH ? "ลบรูปแปลน" : "Clear floor image"}
                  className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                >
                  ✕
                </button>
              )}

              {(onAddFloor || onRenameFloor || onDeleteFloor) && (
                <div className="relative">
                  <button
                    type="button"
                    onClick={() => setFloorMenuOpen((v) => !v)}
                    className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                  >
                    {isTH ? "ชั้น ▾" : "Floor ▾"}
                  </button>
                  {floorMenuOpen && (
                    <div className="absolute right-0 top-8 z-40 w-56 rounded-lg border border-bim-lineStrong bg-bim-surface p-2 text-xs shadow-xl">
                      {activeFloor && onRenameFloor && (
                        <div className="mb-2">
                          <div className="mb-1 text-[10px] font-bold uppercase text-bim-ink3">
                            {isTH ? "เปลี่ยนชื่อชั้น" : "Rename Floor"}
                          </div>
                          <input
                            type="text"
                            value={activeFloor.floorName}
                            onChange={(e) => onRenameFloor(e.target.value)}
                            className="h-7 w-full rounded border border-bim-lineStrong px-2 text-xs"
                          />
                        </div>
                      )}
                      {onAddFloor && (
                        <button
                          type="button"
                          onClick={() => {
                            onAddFloor();
                            setFloorMenuOpen(false);
                          }}
                          className="mb-1 w-full rounded px-2 py-1.5 text-left font-semibold text-bim-ink hover:bg-bim-brandSoft"
                        >
                          + {isTH ? "เพิ่มชั้นใหม่" : "Add New Floor"}
                        </button>
                      )}
                      {onDeleteFloor && (
                        <button
                          type="button"
                          onClick={() => {
                            onDeleteFloor();
                            setFloorMenuOpen(false);
                          }}
                          className="w-full rounded px-2 py-1.5 text-left font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                        >
                          🗑 {isTH ? "ลบชั้นนี้" : "Delete Floor"}
                        </button>
                      )}
                    </div>
                  )}
                </div>
              )}
            </>
          )}

          {selectedRoomId && rooms.length > 0 && (
            <button
              type="button"
              onClick={() => onCut3dByRoom(selectedRoomId)}
              className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
            >
              ✂ 3D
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

      {/* Zone Filter + Auto-Sort + Table Toggle Strip */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-1.5 border-b border-bim-line bg-white px-3 py-1 text-[11px]">
        <div className="flex flex-wrap items-center gap-1">
          <button
            type="button"
            onClick={() => setZoneFilter("ALL")}
            className={`rounded-full border px-2 py-0.5 text-[10px] font-bold ${
              zoneFilter === "ALL"
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            {isTH ? `ทุกโซน (${rooms.length})` : `All Zones (${rooms.length})`}
          </button>
          {zoneStats.map(([z, st]) => (
            <button
              key={z}
              type="button"
              onClick={() => setZoneFilter(zoneFilter === z ? "ALL" : z)}
              className={`rounded-full border px-2 py-0.5 text-[10px] font-semibold ${
                zoneFilter === z
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-line bg-bim-surfaceAlt text-bim-ink2 hover:border-bim-lineStrong"
              }`}
            >
              {z} ({st.cleared}/{st.total})
            </button>
          ))}
        </div>

        <div className="flex flex-wrap items-center gap-1">
          {!isReadOnly && onSortRooms && rooms.length > 1 && (
            <>
              <button
                type="button"
                onClick={() => onSortRooms("topToBottom")}
                className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt"
                title={isTH ? "เรียงห้องบนลงล่าง" : "Sort top to bottom"}
              >
                ⇅ {isTH ? "เรียงลำดับ" : "Sort"}
              </button>
              <button
                type="button"
                onClick={() => onSortRooms("byZone")}
                className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt"
                title={isTH ? "เรียงแยกตามกลุ่มโซน" : "Sort by zone"}
              >
                🏷 {isTH ? "แยกโซน" : "By Zone"}
              </button>
            </>
          )}
          <button
            type="button"
            onClick={() => setShowSequenceTable((v) => !v)}
            className={`rounded border px-2 py-0.5 text-[10px] font-semibold ${
              showSequenceTable
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            📋 {isTH ? `ตารางห้อง (${visibleRooms.length})` : `Room Table (${visibleRooms.length})`}
          </button>
        </div>
      </div>

      {/* Contextual Draw / Multi-Part / Vertex / Scale / Error Strip */}
      {(toolMode === "drawRoom" || toolMode === "scale" || toolMode === "editVertex" || errorToast) && (
        <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-brandSoft px-3.5 py-1.5 text-xs">
          {toolMode === "drawRoom" && (
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-bold text-bim-brandDark">
                ✏️{" "}
                {multiPartTargetRoomId
                  ? isTH
                    ? `วาดส่วนเพิ่มของห้อง (${draftPoints.length} จุด)`
                    : `Add room part (${draftPoints.length} pts)`
                  : isTH
                  ? `คลิกวางจุด (${draftPoints.length})`
                  : `Click vertices (${draftPoints.length})`}
              </span>
              {!multiPartTargetRoomId && (
                <>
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
                </>
              )}
              <button
                type="button"
                onClick={() => setOrthoLocked((v) => !v)}
                className={`h-6 rounded border px-2 text-[10.5px] font-bold ${
                  orthoLocked !== shiftHeld
                    ? "border-bim-success bg-bim-successSoft text-bim-success"
                    : "border-bim-lineStrong bg-white text-bim-ink2"
                }`}
              >
                Ortho 90° (Shift)
              </button>
              <button
                type="button"
                onClick={() => setDraftPoints((p) => p.slice(0, -1))}
                className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px] font-semibold"
              >
                ↶ {isTH ? "ย้อนจุด" : "Undo pt"}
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
                  onCancelMultiPart?.();
                }}
                className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px]"
              >
                {isTH ? "ยกเลิก" : "Cancel"}
              </button>
            </div>
          )}

          {toolMode === "editVertex" && (
            <div className="flex flex-wrap items-center gap-2 text-[11px] text-bim-brandDark">
              <b>✏️ Vertex Mode:</b>
              <span>
                {isTH
                  ? "ลากจุดม่วงปรับมุม (กด Shift ล็อก 90°) · คลิกจุดขาวกลางเส้นเพื่อเพิ่มมุม · ดับเบิลคลิกจุดม่วงเพื่อลบมุม"
                  : "Drag purple handle (Shift=Ortho) · Click white midpoint to insert · Double-click vertex to remove"}
              </span>
            </div>
          )}

          {toolMode === "scale" && (
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-bold text-bim-brandDark">
                📏 {isTH ? `คลิก 2 จุด (${scalePoints.length}/2)` : `Click 2 points (${scalePoints.length}/2)`}
                {scaleAngleDeg != null && (
                  <span className="ml-1.5 font-mono text-[10.5px]">({scaleAngleDeg}°)</span>
                )}
              </span>
              <button
                type="button"
                onClick={() => setScaleOrtho((v) => !v)}
                className={`h-6 rounded border px-2 text-[10.5px] font-bold ${
                  scaleOrtho !== shiftHeld
                    ? "border-bim-success bg-bim-successSoft text-bim-success"
                    : "border-bim-lineStrong bg-white text-bim-ink2"
                }`}
              >
                Ortho 90°
              </button>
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
                ✓ Apply
              </button>
              <button
                type="button"
                onClick={() => setScalePoints([])}
                className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px]"
              >
                ↺ {isTH ? "วัดใหม่" : "Repick"}
              </button>
              {activeFloor?.scale && onClearFloorScale && (
                <button
                  type="button"
                  onClick={() => {
                    onClearFloorScale(activeFloor.id);
                    setScalePoints([]);
                    setToolMode("select");
                  }}
                  className="h-6 rounded border border-bim-danger/40 bg-bim-dangerSoft px-2 text-[11px] font-semibold text-bim-danger"
                >
                  {isTH ? "ล้างสเกล" : "Clear Scale"}
                </button>
              )}
            </div>
          )}

          {errorToast && <span className="font-bold text-bim-danger">⚠ {errorToast}</span>}
        </div>
      )}

      {/* CAD ZOOM / PAN VIEWPORT */}
      <div
        ref={viewportRef}
        onWheel={handleViewportWheel}
        onMouseDown={handleViewportMouseDown}
        onMouseMove={handleViewportMouseMove}
        onMouseUp={handleViewportMouseUp}
        onMouseLeave={handleViewportMouseUp}
        className={`cad-grid-backdrop relative flex-1 overflow-hidden select-none ${
          panMode || spaceHeld ? "cursor-grab active:cursor-grabbing" : ""
        }`}
      >
        {/* Info Header Pill inside CAD Viewport */}
        <div className="pointer-events-none absolute left-3 top-2.5 z-20 flex flex-wrap items-center gap-2 rounded-lg border border-bim-lineStrong bg-white/95 px-2.5 py-1 text-[10.5px] text-bim-ink2 shadow-sm">
          <b>{isImported ? lastModelName || "Imported .bimsync" : activeFloor?.floorName}</b>
          {!isImported && zoneSummary.zones && <span className="text-bim-ink3">· {zoneSummary.zones}</span>}
          {isImported && coordFit.bounds && (
            <span className="font-mono text-[10px] text-bim-ink3">
              Pins: {coordFit.bounds.mappedCount}/{issues.length}
            </span>
          )}
          {unmappedCount > 0 && (
            <span className="text-bim-warn">· {unmappedCount} unmapped</span>
          )}
          <span className="text-bim-ink3">
            · {isTH ? "ล้อเมาส์: ซูม · Space+ลาก: เลื่อน" : "Wheel: Zoom · Space+Drag: Pan"}
          </span>
        </div>

        {/* Transformed CAD Stage */}
        <div
          style={{
            transform: `translate(${pan.x}px, ${pan.y}px) scale(${zoom})`,
            transformOrigin: "0 0",
          }}
          className="flex h-full w-full items-center justify-center p-4 pt-10"
        >
          <div className="w-full max-w-4xl rounded-md border border-bim-lineStrong bg-white p-1.5 shadow-lg">
            <svg
              ref={svgRef}
              viewBox="0 0 100 62"
              onClick={handleSvgClick}
              onMouseMove={handleSvgMouseMove}
              onMouseUp={handleSvgMouseUp}
              className={`w-full ${
                toolMode === "drawRoom" || toolMode === "scale" ? "cursor-crosshair" : ""
              }`}
            >
              {uploadedPlanUrl && (
                <image
                  href={uploadedPlanUrl}
                  x="0"
                  y="0"
                  width="100"
                  height="62"
                  preserveAspectRatio={activeFloor?.planImageUrl ? "none" : "xMidYMid meet"}
                  opacity={planOpacity}
                />
              )}

              {/* Fallback Subtle CAD Reference Grid when no IFC grid exists */}
              {(!showIfcGrids || !gridCalibration || ifcGridAxes.length === 0) && (
                <g stroke="#CBD5E1" strokeWidth="0.2" strokeDasharray="1 1">
                  <line x1="8" y1="6" x2="92" y2="6" />
                  <line x1="8" y1="31" x2="92" y2="31" />
                  <line x1="8" y1="56" x2="92" y2="56" />
                  <line x1="8" y1="6" x2="8" y2="56" />
                  <line x1="50" y1="6" x2="50" y2="56" />
                  <line x1="92" y1="6" x2="92" y2="56" />
                </g>
              )}

              {/* Extracted IFC Grid Lines & Axis Bubbles (A, B, C / 1, 2, 3) */}
              {showIfcGrids && gridCalibration && ifcGridAxes.length > 0 && (
                <g pointerEvents="none">
                  {ifcGridAxes.map((ax) => {
                    const proj = projectGridAxisToPlanPct(ax, gridCalibration);
                    const x1 = proj.p1.xPct;
                    const y1 = proj.p1.yPct * 0.62;
                    const x2 = proj.p2.xPct;
                    const y2 = proj.p2.yPct * 0.62;
                    return (
                      <g key={ax.id}>
                        <line
                          x1={x1}
                          y1={y1}
                          x2={x2}
                          y2={y2}
                          stroke="#0F6CBD"
                          strokeWidth="0.22"
                          strokeDasharray="1.6 0.9"
                          opacity="0.78"
                        />
                        <circle
                          cx={Math.max(2.2, Math.min(97.8, x1))}
                          cy={Math.max(2.2, Math.min(59.8, y1))}
                          r="1.75"
                          fill="#FFFFFF"
                          stroke="#0F6CBD"
                          strokeWidth="0.3"
                        />
                        <text
                          x={Math.max(2.2, Math.min(97.8, x1))}
                          y={Math.max(2.2, Math.min(59.8, y1)) + 0.65}
                          textAnchor="middle"
                          fontSize="1.65"
                          fontWeight="700"
                          fill="#0B5AA0"
                        >
                          {ax.tag}
                        </text>
                      </g>
                    );
                  })}
                </g>
              )}

              <text x="95" y="4.5" fontSize="2.1" fontWeight="700" fill="#475569">
                N ↑
              </text>

              {/* Rooms Polygons (supports Multi-part polygons, Highlight opacity, Area, Zone prefix, Vertex insert/remove) */}
              {visibleRooms.map((rm) => {
                const rollup = computeEffectiveRoomStatus(rm, issues);
                const isSel = rm.id === selectedRoomId;
                const fill = hideHighlights
                  ? "transparent"
                  : rollup.effectiveStatus === "Hold"
                  ? `rgba(253,236,234,${highlightAlpha})`
                  : rollup.effectiveStatus === "In Review"
                  ? `rgba(254,249,195,${highlightAlpha})`
                  : `rgba(231,246,236,${highlightAlpha})`;
                const stroke =
                  rollup.effectiveStatus === "Hold"
                    ? "#B42318"
                    : rollup.effectiveStatus === "In Review"
                    ? "#9A6700"
                    : "#15803D";
                const parts = rm.polygons.length > 0 ? rm.polygons : [[]];
                const anchor = parts[0]?.[0] ?? { x: 8, y: 12 };
                const areaLabelText =
                  showRoomArea && rm.areaSqm != null ? ` · ${rm.areaSqm} m²` : "";
                const prefixText = showZoneBadge && rm.zone ? `[${rm.zone.slice(0, 3)}] ` : "";

                return (
                  <g
                    key={rm.id}
                    className={`group ${
                      toolMode === "select" && !isReadOnly && !panMode && !spaceHeld
                        ? "cursor-move"
                        : "cursor-pointer"
                    }`}
                    onMouseDown={(me) => {
                      if (
                        isReadOnly ||
                        toolMode !== "select" ||
                        panMode ||
                        spaceHeld ||
                        me.button !== 0
                      ) {
                        return;
                      }
                      me.stopPropagation();
                      const startPt = clientToPlanCoords(
                        me as unknown as React.MouseEvent<SVGSVGElement>
                      );
                      draggingRoomMoveRef.current = {
                        roomId: rm.id,
                        startPt,
                        origPolygons: JSON.parse(JSON.stringify(rm.polygons)) as RoomPoint[][],
                        moved: false,
                      };
                    }}
                    onClick={(ev) => {
                      if (toolMode === "drawRoom" || toolMode === "scale") return;
                      ev.stopPropagation();
                      if (suppressNextRoomClickRef.current) return;
                      onSelectRoom(rm.id);
                    }}
                  >
                    {parts.map((ring, pIdx) => {
                      if (ring.length < 3) return null;
                      const ptsStr = ring.map((p) => `${p.x},${p.y * 0.62}`).join(" ");
                      return (
                        <polygon
                          key={pIdx}
                          points={ptsStr}
                          fill={fill}
                          stroke={hideHighlights && !isSel ? "transparent" : isSel ? "#0F172A" : stroke}
                          strokeWidth={isSel ? 0.55 : 0.35}
                        />
                      );
                    })}

                    {/* Room Label Density */}
                    <g
                      className={
                        labelDensity === "hover" && !isSel
                          ? "opacity-0 transition-opacity group-hover:opacity-100"
                          : "opacity-100"
                      }
                      pointerEvents="none"
                    >
                      <text
                        x={anchor.x + 1.2}
                        y={anchor.y * 0.62 + 3.2}
                        fontSize="2.1"
                        fontWeight="700"
                        fill={stroke}
                      >
                        {prefixText}
                        {rm.code}
                        {labelDensity === "full"
                          ? ` · ${rollup.effectiveStatus}${rollup.openCount > 0 ? ` (${rollup.openCount})` : " ✓"}${areaLabelText}`
                          : ""}
                      </text>
                      {labelDensity === "full" && (
                        <text
                          x={anchor.x + 1.2}
                          y={anchor.y * 0.62 + 5.8}
                          fontSize="1.75"
                          fontWeight="600"
                          fill="#0F172A"
                        >
                          {rm.roomName}
                        </text>
                      )}
                    </g>

                    {/* Vertex Edit Mode: Purple Corners (Drag / Dbl-Click Remove) + White Midpoints (Insert) */}
                    {toolMode === "editVertex" &&
                      isSel &&
                      !isReadOnly &&
                      parts.map((ring, pIdx) => (
                        <g key={`edit-${pIdx}`}>
                          {ring.map((pt, edgeIdx) => {
                            const nextPt = ring[(edgeIdx + 1) % ring.length];
                            if (!nextPt) return null;
                            const mid = { x: (pt.x + nextPt.x) / 2, y: (pt.y + nextPt.y) / 2 };
                            return (
                              <circle
                                key={`mid-${pIdx}-${edgeIdx}`}
                                cx={mid.x}
                                cy={mid.y * 0.62}
                                r="0.85"
                                fill="#FFFFFF"
                                stroke="#4338ca"
                                strokeWidth="0.3"
                                className="cursor-pointer"
                                onMouseDown={(me) => {
                                  me.stopPropagation();
                                  handleInsertEdgeVertex(rm, pIdx, edgeIdx, mid);
                                }}
                              >
                                <title>{isTH ? "คลิกเพิ่มมุมใหม่" : "Click to insert vertex"}</title>
                              </circle>
                            );
                          })}
                          {ring.map((pt, vIdx) => (
                            <circle
                              key={`vtx-${pIdx}-${vIdx}`}
                              cx={pt.x}
                              cy={pt.y * 0.62}
                              r="1.35"
                              fill="#4338ca"
                              stroke="#fff"
                              strokeWidth="0.35"
                              className="cursor-move"
                              onMouseDown={(me) => {
                                me.stopPropagation();
                                setDraggingVertex({ roomId: rm.id, partIdx: pIdx, ptIdx: vIdx });
                              }}
                              onDoubleClick={(de) => {
                                de.stopPropagation();
                                handleRemoveVertex(rm, pIdx, vIdx);
                              }}
                            >
                              <title>
                                {isTH ? "ลากย้ายมุม · ดับเบิลคลิกลบมุม" : "Drag to move · Double-click to remove"}
                              </title>
                            </circle>
                          ))}
                        </g>
                      ))}
                  </g>
                );
              })}

              {/* Issue Pins (prefer calibrated projectMetersToPlanPct when generated from 3D) */}
              {issues.map((iss, idx) => {
                let px: number | undefined;
                let pyRaw: number | undefined;
                if (activeFloor?.planImageUrl && activeFloor?.planCalibration && iss.pinMetersX != null && iss.pinMetersY != null) {
                  const mapped = projectMetersToPlanPct(iss.pinMetersX, iss.pinMetersY, activeFloor.planCalibration);
                  px = mapped?.xPct;
                  pyRaw = mapped?.yPct;
                } else if (isImported) {
                  const fitted = coordFit.positions.get(iss.id);
                  px = fitted?.xPct;
                  pyRaw = fitted?.yPct;
                } else {
                  px = iss.pin2dXPct ?? 20 + idx * 14;
                  pyRaw = iss.pin2dYPct ?? 35;
                }
                if (px == null || pyRaw == null) return null;
                const py = pyRaw * 0.62;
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

              {/* Draft Room Polygon + Live Ortho Rubber-Band Preview */}
              {toolMode === "drawRoom" && draftPoints.length > 0 && (
                <g pointerEvents="none">
                  <polyline
                    points={[...draftPoints, ...(liveDrawPoint ? [liveDrawPoint] : [])]
                      .map((p) => `${p.x},${p.y * 0.62}`)
                      .join(" ")}
                    fill="rgba(15,108,189,0.16)"
                    stroke="#0F6CBD"
                    strokeWidth="0.45"
                    strokeDasharray="1 0.6"
                  />
                  {draftPoints.map((p, idx) => (
                    <circle
                      key={idx}
                      cx={p.x}
                      cy={p.y * 0.62}
                      r="1.15"
                      fill="#0F6CBD"
                      stroke="#FFF"
                      strokeWidth="0.3"
                    />
                  ))}
                  {liveDrawPoint && (
                    <circle
                      cx={liveDrawPoint.x}
                      cy={liveDrawPoint.y * 0.62}
                      r="1.0"
                      fill="#15803D"
                      stroke="#FFF"
                      strokeWidth="0.25"
                    />
                  )}
                </g>
              )}

              {/* 2-Point Scale Line (with live preview & existing reference dashed line) */}
              {toolMode === "scale" && (
                <g pointerEvents="none">
                  {activeFloor?.scale?.p1 && activeFloor?.scale?.p2 && scalePoints.length === 0 && (
                    <line
                      x1={activeFloor.scale.p1.x}
                      y1={activeFloor.scale.p1.y * 0.62}
                      x2={activeFloor.scale.p2.x}
                      y2={activeFloor.scale.p2.y * 0.62}
                      stroke="#F59E0B"
                      strokeWidth="0.45"
                      strokeDasharray="1.2 0.8"
                    />
                  )}
                  {scalePoints.length >= 1 && (scalePoints[1] || liveScaleSecond) && (
                    <line
                      x1={scalePoints[0].x}
                      y1={scalePoints[0].y * 0.62}
                      x2={(scalePoints[1] ?? liveScaleSecond)!.x}
                      y2={(scalePoints[1] ?? liveScaleSecond)!.y * 0.62}
                      stroke="#4338ca"
                      strokeWidth="0.6"
                    />
                  )}
                  {scalePoints.map((p, idx) => (
                    <circle
                      key={idx}
                      cx={p.x}
                      cy={p.y * 0.62}
                      r="1.3"
                      fill="#B45309"
                      stroke="#FFF"
                      strokeWidth="0.3"
                    />
                  ))}
                </g>
              )}
            </svg>
          </div>
        </div>

        {/* FLOATING BOTTOM-RIGHT CAD VIEW CONTROL DOCK */}
        <div
          onWheel={(e) => e.stopPropagation()}
          onMouseDown={(e) => e.stopPropagation()}
          className="absolute bottom-2.5 right-2.5 z-30 flex max-w-[calc(100%-20px)] flex-wrap items-center gap-1.5 rounded-xl border border-bim-lineStrong bg-white/95 px-2.5 py-1.5 text-[11px] shadow-lg backdrop-blur"
        >
          <button
            type="button"
            onClick={() => setPanMode((v) => !v)}
            title={isTH ? "สลับมือลากแปลน (หรือ Space ค้าง)" : "Toggle Pan Tool (or hold Space)"}
            className={`rounded border px-2 py-0.5 font-semibold ${
              panMode
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surfaceAlt text-bim-ink"
            }`}
          >
            ✋
          </button>

          <div className="flex items-center gap-1">
            <button
              type="button"
              onClick={() => setZoom((z) => Math.max(0.4, Number((z - 0.2).toFixed(2))))}
              className="h-6 w-6 rounded border border-bim-lineStrong bg-bim-surfaceAlt font-bold hover:bg-bim-brandSoft"
            >
              −
            </button>
            <span className="w-10 text-center font-mono font-bold text-bim-ink">{Math.round(zoom * 100)}%</span>
            <button
              type="button"
              onClick={() => setZoom((z) => Math.min(4.5, Number((z + 0.2).toFixed(2))))}
              className="h-6 w-6 rounded border border-bim-lineStrong bg-bim-surfaceAlt font-bold hover:bg-bim-brandSoft"
            >
              +
            </button>
            <button
              type="button"
              onClick={handleFitView}
              className="rounded border border-bim-lineStrong bg-bim-surfaceAlt px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-brandSoft"
            >
              Fit
            </button>
          </div>

          <label className="flex items-center gap-1 text-[10px] text-bim-ink2">
            <span>{isTH ? "กรอบ" : "Fill"}</span>
            <input
              type="range"
              min={15}
              max={90}
              value={Math.round(highlightAlpha * 100)}
              onChange={(e) => setHighlightAlpha(Number(e.target.value) / 100)}
              className="w-12 accent-bim-brand"
            />
          </label>

          {uploadedPlanUrl && (
            <label className="flex items-center gap-1 text-[10px] text-bim-ink2">
              <span>{isTH ? "ภาพ" : "Img"}</span>
              <input
                type="range"
                min={20}
                max={100}
                step={5}
                value={Math.round(planOpacity * 100)}
                onChange={(e) => onChangePlanOpacity(Number(e.target.value) / 100)}
                className="w-12 accent-bim-brand"
              />
            </label>
          )}

          <button
            type="button"
            onClick={() => setHideHighlights((v) => !v)}
            className={`rounded border px-1.5 py-0.5 text-[10px] font-semibold ${
              hideHighlights
                ? "border-bim-warn bg-bim-warnSoft text-bim-warn"
                : "border-bim-lineStrong bg-white text-bim-ink2"
            }`}
          >
            {hideHighlights ? (isTH ? "แสดงกรอบ" : "Show Fill") : isTH ? "ซ่อนกรอบ" : "Hide Fill"}
          </button>

          <select
            value={labelDensity}
            onChange={(e) => setLabelDensity(e.target.value as "full" | "compact" | "hover")}
            className="h-6 rounded border border-bim-lineStrong bg-bim-surfaceAlt px-1 text-[10px] font-semibold text-bim-ink"
          >
            <option value="full">{isTH ? "ป้าย: เต็ม" : "Label: Full"}</option>
            <option value="compact">{isTH ? "ป้าย: ย่อ" : "Label: Code"}</option>
            <option value="hover">{isTH ? "ป้าย: ชี้ดู" : "Label: Hover"}</option>
          </select>

          <label className="flex cursor-pointer items-center gap-1 text-[10px] font-semibold text-bim-ink2">
            <input
              type="checkbox"
              checked={showRoomArea}
              onChange={(e) => setShowRoomArea(e.target.checked)}
              className="rounded"
            />
            ตร.ม.
          </label>
          <label className="flex cursor-pointer items-center gap-1 text-[10px] font-semibold text-bim-ink2">
            <input
              type="checkbox"
              checked={showZoneBadge}
              onChange={(e) => setShowZoneBadge(e.target.checked)}
              className="rounded"
            />
            [Z]
          </label>
          <label className="flex cursor-pointer items-center gap-1 text-[10px] font-semibold text-bim-brandDark">
            <input
              type="checkbox"
              checked={showIfcGrids}
              onChange={(e) => setShowIfcGrids(e.target.checked)}
              className="rounded"
            />
            Grids
          </label>

          <button
            type="button"
            onClick={() => setIsFullscreen((v) => !v)}
            title={isTH ? "เต็มจอ (F)" : "Fullscreen (F)"}
            className="h-6 rounded bg-bim-brand px-2 text-[10.5px] font-bold text-white hover:bg-bim-brandDark"
          >
            {isFullscreen ? "✕" : "⛶"}
          </button>
        </div>
      </div>

      {/* Collapsible Room-by-Room Sequence Table + CSV Export */}
      {showSequenceTable && (
        <div className="max-h-56 shrink-0 overflow-auto border-t border-bim-line bg-bim-surface">
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[11px]">
            <b className="text-bim-ink">
              {isTH ? `ลำดับตรวจรายห้อง (${visibleRooms.length})` : `Room Sequence (${visibleRooms.length})`}
            </b>
            {onExportCsv && (
              <div className="flex flex-wrap gap-1">
                <button
                  type="button"
                  onClick={() => onExportCsv("floor")}
                  className="rounded border border-bim-lineStrong bg-white px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-brandSoft"
                >
                  CSV {isTH ? "ชั้นนี้" : "Floor"}
                </button>
                <button
                  type="button"
                  onClick={() => onExportCsv("building")}
                  className="rounded border border-bim-lineStrong bg-white px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-brandSoft"
                >
                  CSV {isTH ? "อาคารนี้" : "Building"}
                </button>
                <button
                  type="button"
                  onClick={() => onExportCsv("project")}
                  className="rounded bg-bim-brand px-2 py-0.5 text-[10px] font-semibold text-white hover:bg-bim-brandDark"
                >
                  CSV {isTH ? "ทั้งโครงการ" : "Project"}
                </button>
              </div>
            )}
          </div>
          <table className="w-full border-collapse text-left text-[11px]">
            <thead>
              <tr className="border-b border-bim-line bg-bim-surfaceAlt text-[10px] font-bold uppercase text-bim-ink2">
                <th className="px-2.5 py-1.5">Zone</th>
                <th className="px-2.5 py-1.5">{isTH ? "รหัส" : "Code"}</th>
                <th className="px-2.5 py-1.5">{isTH ? "ชื่อห้อง" : "Room"}</th>
                <th className="px-2.5 py-1.5">m²</th>
                <th className="px-2.5 py-1.5">Grid</th>
                <th className="px-2.5 py-1.5">{isTH ? "เฟส" : "Phase"}</th>
                <th className="px-2.5 py-1.5">{isTH ? "สถานะ" : "Status"}</th>
              </tr>
            </thead>
            <tbody>
              {visibleRooms.map((rm, idx) => {
                const rollup = computeEffectiveRoomStatus(rm, issues);
                return (
                  <tr
                    key={rm.id}
                    onClick={() => onSelectRoom(rm.id)}
                    className={`cursor-pointer border-b border-bim-line last:border-b-0 ${
                      rm.id === selectedRoomId
                        ? "bg-bim-brandSoft/70"
                        : idx % 2 === 1
                        ? "bg-bim-rowAlt"
                        : "bg-bim-surface"
                    }`}
                  >
                    <td className="px-2.5 py-1.5 font-semibold text-bim-ink2">{rm.zone}</td>
                    <td className="px-2.5 py-1.5 font-bold text-bim-brandDark">{rm.code}</td>
                    <td className="px-2.5 py-1.5 font-semibold text-bim-ink">{rm.roomName}</td>
                    <td className="px-2.5 py-1.5 font-mono">{rm.areaSqm ?? "—"}</td>
                    <td className="px-2.5 py-1.5">{rm.gridLine || "—"}</td>
                    <td className="px-2.5 py-1.5">{rm.phase || "—"}</td>
                    <td className="px-2.5 py-1.5 font-bold">{rollup.effectiveStatus}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {/* AI REVIEW MODAL (with Fit/Zoom Room Preview & Progress) */}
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
              <div className="flex items-center gap-1.5">
                {uploadedPlanUrl && (
                  <button
                    type="button"
                    onClick={() => setAiZoomRoom((v) => !v)}
                    className="rounded border border-bim-lineStrong bg-white px-2 py-1 text-[11px] font-semibold"
                  >
                    {aiZoomRoom ? (isTH ? "ดูทั้งแปลน" : "Full Plan") : isTH ? "ขยายพรีวิว" : "Zoom Preview"}
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => setAiOpen(false)}
                  className="rounded border border-bim-lineStrong bg-white px-2.5 py-1 text-xs font-semibold"
                >
                  ✕
                </button>
              </div>
            </div>

            <div className="flex-1 space-y-2 overflow-y-auto p-4">
              {uploadedPlanUrl && !aiLoading && (
                <div className="overflow-hidden rounded border border-bim-line bg-bim-surfaceAlt p-2">
                  <svg viewBox="0 0 100 62" className={`w-full ${aiZoomRoom ? "scale-125" : ""}`}>
                    <image
                      href={uploadedPlanUrl}
                      x="0"
                      y="0"
                      width="100"
                      height="62"
                      preserveAspectRatio="xMidYMid meet"
                    />
                    {aiCandidates.map((c) => {
                      const ptsStr = (c.polygons[0] ?? []).map((p) => `${p.x},${p.y * 0.62}`).join(" ");
                      return (
                        <polygon
                          key={c.id}
                          points={ptsStr}
                          fill={c.verified ? "rgba(21,128,61,0.28)" : "rgba(15,108,189,0.22)"}
                          stroke={c.verified ? "#15803D" : "#0F6CBD"}
                          strokeWidth="0.5"
                        />
                      );
                    })}
                  </svg>
                </div>
              )}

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
