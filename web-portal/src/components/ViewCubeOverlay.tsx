"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useRef } from "react";
import { Home } from "lucide-react";
import { VIEWCUBE_DIRECTIONS, type Vec3 } from "@/lib/viewcube-math";

interface ViewCubeOverlayProps {
  lang: "th" | "en";
  cubeTransformRef: React.RefObject<HTMLDivElement | null>;
  onSelectDirection: (dir: Vec3, label: string) => void;
  onDragOrbit: (dx: number, dy: number) => void;
  onResetHome: () => void;
}

interface FaceSpec {
  id: "FRONT" | "BACK" | "RIGHT" | "LEFT" | "TOP" | "BOTTOM";
  label: string;
  transform: string;
  zones: ReadonlyArray<{
    key: string;
    title: string;
    dir: Vec3;
    area: "tl" | "t" | "tr" | "l" | "c" | "r" | "bl" | "b" | "br";
  }>;
}

const CUBE_FACES: FaceSpec[] = [
  {
    id: "FRONT",
    label: "FRONT",
    transform: "rotateY(0deg) translateZ(18px)",
    zones: [
      { key: "tfr", title: "Top-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_LEFT, area: "tl" },
      { key: "tf", title: "Top-Front Edge", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT, area: "t" },
      { key: "tfl", title: "Top-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_RIGHT, area: "tr" },
      { key: "fl", title: "Front-Left Edge", dir: VIEWCUBE_DIRECTIONS.FRONT_LEFT, area: "l" },
      { key: "f", title: "Front View (+Z)", dir: VIEWCUBE_DIRECTIONS.FRONT, area: "c" },
      { key: "fr", title: "Front-Right Edge", dir: VIEWCUBE_DIRECTIONS.FRONT_RIGHT, area: "r" },
      { key: "bfl", title: "Bottom-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_LEFT, area: "bl" },
      { key: "bf", title: "Bottom-Front Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT, area: "b" },
      { key: "bfr", title: "Bottom-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_RIGHT, area: "br" },
    ],
  },
  {
    id: "BACK",
    label: "BACK",
    transform: "rotateY(180deg) translateZ(18px)",
    zones: [
      { key: "tbr", title: "Top-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_RIGHT, area: "tl" },
      { key: "tb", title: "Top-Back Edge", dir: VIEWCUBE_DIRECTIONS.TOP_BACK, area: "t" },
      { key: "tbl", title: "Top-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_LEFT, area: "tr" },
      { key: "br", title: "Back-Right Edge", dir: VIEWCUBE_DIRECTIONS.BACK_RIGHT, area: "l" },
      { key: "b", title: "Back View (-Z / North)", dir: VIEWCUBE_DIRECTIONS.BACK, area: "c" },
      { key: "bl", title: "Back-Left Edge", dir: VIEWCUBE_DIRECTIONS.BACK_LEFT, area: "r" },
      { key: "bbr", title: "Bottom-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_RIGHT, area: "bl" },
      { key: "bb", title: "Bottom-Back Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK, area: "b" },
      { key: "bbl", title: "Bottom-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_LEFT, area: "br" },
    ],
  },
  {
    id: "RIGHT",
    label: "RIGHT",
    transform: "rotateY(90deg) translateZ(18px)",
    zones: [
      { key: "tfr", title: "Top-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_RIGHT, area: "tl" },
      { key: "tr", title: "Top-Right Edge", dir: VIEWCUBE_DIRECTIONS.TOP_RIGHT, area: "t" },
      { key: "tbr", title: "Top-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_RIGHT, area: "tr" },
      { key: "fr", title: "Front-Right Edge", dir: VIEWCUBE_DIRECTIONS.FRONT_RIGHT, area: "l" },
      { key: "r", title: "Right View (+X / East)", dir: VIEWCUBE_DIRECTIONS.RIGHT, area: "c" },
      { key: "br", title: "Back-Right Edge", dir: VIEWCUBE_DIRECTIONS.BACK_RIGHT, area: "r" },
      { key: "bfr", title: "Bottom-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_RIGHT, area: "bl" },
      { key: "br2", title: "Bottom-Right Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_RIGHT, area: "b" },
      { key: "bbr", title: "Bottom-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_RIGHT, area: "br" },
    ],
  },
  {
    id: "LEFT",
    label: "LEFT",
    transform: "rotateY(-90deg) translateZ(18px)",
    zones: [
      { key: "tbl", title: "Top-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_LEFT, area: "tl" },
      { key: "tl", title: "Top-Left Edge", dir: VIEWCUBE_DIRECTIONS.TOP_LEFT, area: "t" },
      { key: "tfl", title: "Top-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_LEFT, area: "tr" },
      { key: "bl", title: "Back-Left Edge", dir: VIEWCUBE_DIRECTIONS.BACK_LEFT, area: "l" },
      { key: "l", title: "Left View (-X / West)", dir: VIEWCUBE_DIRECTIONS.LEFT, area: "c" },
      { key: "fl", title: "Front-Left Edge", dir: VIEWCUBE_DIRECTIONS.FRONT_LEFT, area: "r" },
      { key: "bbl", title: "Bottom-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_LEFT, area: "bl" },
      { key: "bl2", title: "Bottom-Left Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_LEFT, area: "b" },
      { key: "bfl", title: "Bottom-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_LEFT, area: "br" },
    ],
  },
  {
    id: "TOP",
    label: "TOP",
    transform: "rotateX(90deg) translateZ(18px)",
    zones: [
      { key: "tbl", title: "Top-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_LEFT, area: "tl" },
      { key: "tb", title: "Top-Back Edge", dir: VIEWCUBE_DIRECTIONS.TOP_BACK, area: "t" },
      { key: "tbr", title: "Top-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_BACK_RIGHT, area: "tr" },
      { key: "tl", title: "Top-Left Edge", dir: VIEWCUBE_DIRECTIONS.TOP_LEFT, area: "l" },
      { key: "top", title: "Top Plan View (+Y)", dir: VIEWCUBE_DIRECTIONS.TOP, area: "c" },
      { key: "tr", title: "Top-Right Edge", dir: VIEWCUBE_DIRECTIONS.TOP_RIGHT, area: "r" },
      { key: "tfl", title: "Top-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_LEFT, area: "bl" },
      { key: "tf", title: "Top-Front Edge", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT, area: "b" },
      { key: "tfr", title: "Top-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.TOP_FRONT_RIGHT, area: "br" },
    ],
  },
  {
    id: "BOTTOM",
    label: "BOTTOM",
    transform: "rotateX(-90deg) translateZ(18px)",
    zones: [
      { key: "bfl", title: "Bottom-Front-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_LEFT, area: "tl" },
      { key: "bf", title: "Bottom-Front Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT, area: "t" },
      { key: "bfr", title: "Bottom-Front-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_FRONT_RIGHT, area: "tr" },
      { key: "bl", title: "Bottom-Left Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_LEFT, area: "l" },
      { key: "bot", title: "Bottom View (-Y)", dir: VIEWCUBE_DIRECTIONS.BOTTOM, area: "c" },
      { key: "br", title: "Bottom-Right Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_RIGHT, area: "r" },
      { key: "bbl", title: "Bottom-Back-Left Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_LEFT, area: "bl" },
      { key: "bb", title: "Bottom-Back Edge", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK, area: "b" },
      { key: "bbr", title: "Bottom-Back-Right Isometric", dir: VIEWCUBE_DIRECTIONS.BOTTOM_BACK_RIGHT, area: "br" },
    ],
  },
];

const ZONE_RECT: Record<FaceSpec["zones"][number]["area"], React.CSSProperties> = {
  tl: { left: 0, top: 0, width: 8, height: 8 },
  t: { left: 8, top: 0, width: 20, height: 8 },
  tr: { right: 0, top: 0, width: 8, height: 8 },
  l: { left: 0, top: 8, width: 8, height: 20 },
  c: { left: 8, top: 8, width: 20, height: 20 },
  r: { right: 0, top: 8, width: 8, height: 20 },
  bl: { left: 0, bottom: 0, width: 8, height: 8 },
  b: { left: 8, bottom: 0, width: 20, height: 8 },
  br: { right: 0, bottom: 0, width: 8, height: 8 },
};

export function ViewCubeOverlay({
  lang,
  cubeTransformRef,
  onSelectDirection,
  onDragOrbit,
  onResetHome,
}: ViewCubeOverlayProps) {
  const isTH = lang === "th";
  const dragStartRef = useRef<{ x: number; y: number; lastX: number; lastY: number } | null>(null);
  const suppressNextClickRef = useRef(false);
  const cleanupListenersRef = useRef<(() => void) | null>(null);

  useEffect(() => {
    return () => {
      cleanupListenersRef.current?.();
      cleanupListenersRef.current = null;
    };
  }, []);

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    e.stopPropagation();
    if (e.button !== 0) return;

    suppressNextClickRef.current = false;
    cleanupListenersRef.current?.();

    dragStartRef.current = {
      x: e.clientX,
      y: e.clientY,
      lastX: e.clientX,
      lastY: e.clientY,
    };

    const onWindowMove = (ev: PointerEvent) => {
      const st = dragStartRef.current;
      if (!st) return;
      const totalMoved = Math.hypot(ev.clientX - st.x, ev.clientY - st.y);
      if (totalMoved > 4) {
        suppressNextClickRef.current = true;
        const dx = ev.clientX - st.lastX;
        const dy = ev.clientY - st.lastY;
        st.lastX = ev.clientX;
        st.lastY = ev.clientY;
        onDragOrbit(dx, dy);
      }
    };

    const stopDragging = () => {
      dragStartRef.current = null;
      window.removeEventListener("pointermove", onWindowMove);
      window.removeEventListener("pointerup", stopDragging);
      window.removeEventListener("pointercancel", stopDragging);
      cleanupListenersRef.current = null;
      if (suppressNextClickRef.current) {
        setTimeout(() => {
          suppressNextClickRef.current = false;
        }, 60);
      }
    };

    window.addEventListener("pointermove", onWindowMove);
    window.addEventListener("pointerup", stopDragging);
    window.addEventListener("pointercancel", stopDragging);
    cleanupListenersRef.current = stopDragging;
  };

  const triggerSelect = (dir: Vec3, label: string, e: React.MouseEvent) => {
    e.stopPropagation();
    if (suppressNextClickRef.current) return;
    onSelectDirection(dir, label);
  };

  return (
    <div
      className="group pointer-events-auto absolute right-3 top-3 z-20 h-[104px] w-[104px] select-none opacity-85 transition-opacity hover:opacity-100"
      onContextMenu={(e) => {
        e.preventDefault();
        e.stopPropagation();
      }}
      onClick={(e) => e.stopPropagation()}
    >
      {/* Home View Button (Autodesk ViewCube Style — Hover Reveal + Frosted Glass SVG) */}
      <RichTooltip layout="contents" title={isTH ? "กลับมุมมองหลัก / Zoom All (Home)" : "Home View / Zoom All (Home)"}
        description={isTH ? "คืนกล้องไปที่มุมมองเต็มโมเดล" : "Reset the camera to the fitted model view."} hint={isTH ? "คีย์ลัด Home" : "Shortcut: Home."}>
        <button
          type="button"
          onClick={(e) => {
            e.stopPropagation();
            onResetHome();
          }}
          onPointerDown={(e) => e.stopPropagation()}
          aria-label={isTH ? "กลับมุมมองหลัก / Zoom All" : "Home View / Zoom All"}
          className="pointer-events-none absolute left-0 top-0 z-30 flex h-6 w-6 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-white/90 text-bim-ink2 opacity-0 shadow-sm backdrop-blur-md transition-all duration-150 group-hover:pointer-events-auto group-hover:opacity-100 hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:pointer-events-auto focus-visible:opacity-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
        >
          <Home className="h-3.5 w-3.5" strokeWidth={2} />
        </button>
      </RichTooltip>

      {/* Interactive 3D Perspective Container (Drag to Orbit, Click Face/Edge/Corner to Snap) */}
      <RichTooltip layout="contents" title={isTH ? "คลิกด้าน/มุม/ขอบ เพื่อหมุนกล้อง หรือลาก ViewCube" : "Click face/edge/corner to snap, or drag ViewCube to orbit"}
        description={isTH ? "ลากลูกบาศก์เพื่อหมุนรอบโมเดล 3D" : "Drag the cube to orbit the 3D model."} hint={isTH ? "คลิกด้าน ขอบ หรือมุมเพื่อเปลี่ยนมุมมองทันที" : "Click a face, edge, or corner to snap to a view."}>
        <div
          onPointerDown={handlePointerDown}
          className="relative h-full w-full cursor-grab active:cursor-grabbing"
          style={{ perspective: "280px" }}
        >
          <div
            ref={cubeTransformRef}
            style={{
              position: "absolute",
              left: "50%",
              top: "54%",
              width: 0,
              height: 0,
              transformStyle: "preserve-3d",
            }}
          >
            {/* Compass Ring (N / E / S / W) directly beneath Bottom face */}
            <div
              style={{
                position: "absolute",
                left: 0,
                top: 0,
                width: 84,
                height: 84,
                marginLeft: -42,
                marginTop: -42,
                transform: "rotateX(90deg) translateZ(-20px)",
                transformStyle: "preserve-3d",
                borderRadius: "999px",
              }}
              className="pointer-events-none border-[5px] border-[#94A3B8]/45 bg-[#E2E8F0]/25 shadow-inner"
            >
              <RichTooltip layout="contents" title={isTH ? "เหนือ (−Z)" : "North (-Z)"}
              description={isTH ? "มองโมเดลจากทิศเหนือ" : "Look at the model from the north."} hint={isTH ? "ตรงกับแกน −Z" : "Aligned with −Z."}>
              <button
                  type="button"
                  onClick={(e) => triggerSelect(VIEWCUBE_DIRECTIONS.NORTH, "North (-Z)", e)}
                  className="pointer-events-auto absolute left-1/2 top-0 -translate-x-1/2 rounded px-1 text-[8.5px] font-extrabold leading-none text-bim-brandDark hover:bg-bim-brand hover:text-white"
                  aria-label={isTH ? "เหนือ (−Z)" : "North (-Z)"}
                >
                  N
                </button>
            </RichTooltip>
              <RichTooltip layout="contents" title={isTH ? "ตะวันออก (+X)" : "East (+X)"}
              description={isTH ? "มองโมเดลจากทิศตะวันออก" : "Look at the model from the east."} hint={isTH ? "ตรงกับแกน +X" : "Aligned with +X."}>
              <button
                  type="button"
                  onClick={(e) => triggerSelect(VIEWCUBE_DIRECTIONS.EAST, "East (+X)", e)}
                  className="pointer-events-auto absolute right-0.5 top-1/2 -translate-y-1/2 rounded px-1 text-[8.5px] font-bold leading-none text-bim-ink2 hover:bg-bim-brand hover:text-white"
                  aria-label={isTH ? "ตะวันออก (+X)" : "East (+X)"}
                >
                  E
                </button>
            </RichTooltip>
              <RichTooltip layout="contents" title={isTH ? "ใต้ (+Z)" : "South (+Z)"}
              description={isTH ? "มองโมเดลจากทิศใต้" : "Look at the model from the south."} hint={isTH ? "ตรงกับแกน +Z" : "Aligned with +Z."}>
              <button
                  type="button"
                  onClick={(e) => triggerSelect(VIEWCUBE_DIRECTIONS.SOUTH, "South (+Z)", e)}
                  className="pointer-events-auto absolute bottom-0 left-1/2 -translate-x-1/2 rounded px-1 text-[8.5px] font-bold leading-none text-bim-ink2 hover:bg-bim-brand hover:text-white"
                  aria-label={isTH ? "ใต้ (+Z)" : "South (+Z)"}
                >
                  S
                </button>
            </RichTooltip>
              <RichTooltip layout="contents" title={isTH ? "ตะวันตก (−X)" : "West (-X)"}
              description={isTH ? "มองโมเดลจากทิศตะวันตก" : "Look at the model from the west."} hint={isTH ? "ตรงกับแกน −X" : "Aligned with −X."}>
              <button
                  type="button"
                  onClick={(e) => triggerSelect(VIEWCUBE_DIRECTIONS.WEST, "West (-X)", e)}
                  className="pointer-events-auto absolute left-0.5 top-1/2 -translate-y-1/2 rounded px-1 text-[8.5px] font-bold leading-none text-bim-ink2 hover:bg-bim-brand hover:text-white"
                  aria-label={isTH ? "ตะวันตก (−X)" : "West (-X)"}
                >
                  W
                </button>
            </RichTooltip>
            </div>
  
            {/* 6 Cube Faces + 3x3 Interactive Hit Zones */}
            {CUBE_FACES.map((face) => (
              <div
                key={face.id}
                style={{
                  position: "absolute",
                  left: 0,
                  top: 0,
                  width: 36,
                  height: 36,
                  marginLeft: -18,
                  marginTop: -18,
                  transform: face.transform,
                  transformStyle: "preserve-3d",
                  backfaceVisibility: "hidden",
                  WebkitBackfaceVisibility: "hidden",
                }}
                className="flex items-center justify-center border border-[#64748B]/70 bg-[#DCE7F5]/90 text-[7.5px] font-bold tracking-tight text-[#1E3A5F] shadow-sm"
              >
                <span className="pointer-events-none select-none">{face.label}</span>
  
                {face.zones.map((z) => {
                  const zKey = `${face.id}-${z.area}`;
                  return (
                    <RichTooltip layout="contents" key={zKey} title={isTH ? "หมุนกล้องตาม ViewCube" : z.title}
                    description={isTH ? "หมุนกล้องไปยังด้าน ขอบ หรือมุมที่เลือก" : "Snap the camera to this face, edge, or corner."} hint={isTH ? "ลากลูกบาศก์เพื่อหมุนกล้องได้อิสระ" : "Drag the cube to orbit freely."}>
                    <button
                        type="button"
                        aria-label={z.title}
                        onClick={(e) => triggerSelect(z.dir, z.title, e)}
                        style={{
                          position: "absolute",
                          ...ZONE_RECT[z.area],
                        }}
                        className="cursor-pointer border-0 bg-transparent p-0 transition-colors hover:bg-bim-brand/40"
                      />
                  </RichTooltip>
                  );
                })}
              </div>
            ))}
          </div>
        </div>
      </RichTooltip>
    </div>
  );
}
