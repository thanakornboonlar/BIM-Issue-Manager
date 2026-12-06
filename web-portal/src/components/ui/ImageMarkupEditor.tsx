"use client";
import { useCallback, useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";
import { createPortal } from "react-dom";
import { Circle, MoveUpRight, PenLine, RotateCcw, Square, Type, Undo2 } from "lucide-react";
import { RichTooltip } from "./RichTooltip";
import { ClashButton, type Language } from "../ClashControls";

type Tool = "arrow" | "ellipse" | "rect" | "pen" | "text";
type Point = { x: number; y: number };
type Shape =
  | { kind: "arrow" | "ellipse" | "rect"; color: string; width: number; from: Point; to: Point }
  | { kind: "pen"; color: string; width: number; points: Point[] }
  | { kind: "text"; color: string; size: number; at: Point; text: string };

const COLORS = [
  { hex: "#DC2626", en: "Red", th: "แดง" },
  { hex: "#D97706", en: "Orange", th: "ส้ม" },
  { hex: "#0369A1", en: "Blue", th: "น้ำเงิน" },
  { hex: "#16A34A", en: "Green", th: "เขียว" },
] as const;
/** Stroke widths in on-screen pixels (scaled to the full-resolution image when drawn). */
const WIDTHS = [2, 4, 8] as const;
const TEXT_FONT = '"Plus Jakarta Sans", "Noto Sans Thai", "Segoe UI", sans-serif';

function drawShape(ctx: CanvasRenderingContext2D, shape: Shape) {
  ctx.save();
  ctx.lineCap = "round";
  ctx.lineJoin = "round";
  if (shape.kind === "text") {
    ctx.font = `bold ${shape.size}px ${TEXT_FONT}`;
    ctx.textBaseline = "top";
    ctx.lineWidth = Math.max(2, shape.size / 6);
    ctx.strokeStyle = "rgba(255,255,255,0.92)";
    ctx.strokeText(shape.text, shape.at.x, shape.at.y);
    ctx.fillStyle = shape.color;
    ctx.fillText(shape.text, shape.at.x, shape.at.y);
    ctx.restore();
    return;
  }
  ctx.strokeStyle = shape.color;
  ctx.fillStyle = shape.color;
  ctx.lineWidth = shape.width;
  if (shape.kind === "pen") {
    ctx.beginPath();
    shape.points.forEach((p, i) => (i === 0 ? ctx.moveTo(p.x, p.y) : ctx.lineTo(p.x, p.y)));
    if (shape.points.length === 1) ctx.lineTo(shape.points[0].x + 0.01, shape.points[0].y);
    ctx.stroke();
  } else if (shape.kind === "rect") {
    ctx.strokeRect(
      Math.min(shape.from.x, shape.to.x),
      Math.min(shape.from.y, shape.to.y),
      Math.abs(shape.to.x - shape.from.x),
      Math.abs(shape.to.y - shape.from.y),
    );
  } else if (shape.kind === "ellipse") {
    ctx.beginPath();
    ctx.ellipse(
      (shape.from.x + shape.to.x) / 2,
      (shape.from.y + shape.to.y) / 2,
      Math.abs(shape.to.x - shape.from.x) / 2,
      Math.abs(shape.to.y - shape.from.y) / 2,
      0,
      0,
      Math.PI * 2,
    );
    ctx.stroke();
  } else {
    const angle = Math.atan2(shape.to.y - shape.from.y, shape.to.x - shape.from.x);
    const head = Math.max(10, shape.width * 4);
    const base = { x: shape.to.x - Math.cos(angle) * head * 0.8, y: shape.to.y - Math.sin(angle) * head * 0.8 };
    ctx.beginPath();
    ctx.moveTo(shape.from.x, shape.from.y);
    ctx.lineTo(base.x, base.y);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(shape.to.x, shape.to.y);
    ctx.lineTo(shape.to.x - Math.cos(angle - Math.PI / 7) * head, shape.to.y - Math.sin(angle - Math.PI / 7) * head);
    ctx.lineTo(shape.to.x - Math.cos(angle + Math.PI / 7) * head, shape.to.y - Math.sin(angle + Math.PI / 7) * head);
    ctx.closePath();
    ctx.fill();
  }
  ctx.restore();
}

/**
 * Lightweight HTML5 canvas markup for the issue Before snapshot (no extra dependencies).
 * Shapes are stored in full-resolution image pixels, so the canvas can be displayed responsively
 * while Save renders the original image + markup at the image's native size.
 */
export function ImageMarkupEditor({
  src,
  lang,
  onCancel,
  onSave,
}: {
  src: string;
  lang: Language;
  onCancel: () => void;
  onSave: (dataUrl: string) => void;
}) {
  const th = lang === "th";
  const dialog = useRef<HTMLDialogElement>(null);
  const canvas = useRef<HTMLCanvasElement>(null);
  const stage = useRef<HTMLDivElement>(null);
  const [image, setImage] = useState<HTMLImageElement | null>(null);
  const [error, setError] = useState("");
  const [tool, setTool] = useState<Tool>("arrow");
  const [color, setColor] = useState<string>(COLORS[0].hex);
  const [width, setWidth] = useState<number>(WIDTHS[1]);
  const [shapes, setShapes] = useState<Shape[]>([]);
  const [draft, setDraft] = useState<Shape | null>(null);
  const [textEntry, setTextEntry] = useState<{ at: Point; left: number; top: number; value: string } | null>(null);
  const drawing = useRef<number | null>(null);
  /** Mirrors `textEntry` synchronously so Enter + blur-on-unmount commits the text only once. */
  const textEntryRef = useRef(textEntry);
  textEntryRef.current = textEntry;

  useEffect(() => {
    const el = dialog.current;
    el?.showModal();
    return () => el?.close();
  }, []);

  useEffect(() => {
    let alive = true;
    const img = new Image();
    if (!src.startsWith("data:") && !src.startsWith("blob:")) img.crossOrigin = "anonymous";
    img.onload = () => alive && setImage(img);
    img.onerror = () => alive && setError(th ? "โหลดรูปภาพไม่สำเร็จ" : "Could not load the image.");
    img.src = src;
    return () => {
      alive = false;
    };
  }, [src, th]);

  const render = useCallback(
    (includeDraft: boolean) => {
      const el = canvas.current;
      const ctx = el?.getContext("2d");
      if (!el || !ctx || !image) return;
      ctx.clearRect(0, 0, el.width, el.height);
      ctx.drawImage(image, 0, 0, el.width, el.height);
      for (const shape of shapes) drawShape(ctx, shape);
      if (includeDraft && draft) drawShape(ctx, draft);
    },
    [draft, image, shapes],
  );

  useEffect(() => render(true), [render]);

  /** Screen → image pixel scale of the responsive canvas. */
  const toImage = (e: { clientX: number; clientY: number }) => {
    const el = canvas.current!;
    const rect = el.getBoundingClientRect();
    const scale = el.width / Math.max(1, rect.width);
    return {
      point: { x: (e.clientX - rect.left) * scale, y: (e.clientY - rect.top) * (el.height / Math.max(1, rect.height)) },
      scale,
    };
  };

  const commitText = () => {
    const entry = textEntryRef.current;
    textEntryRef.current = null;
    setTextEntry(null);
    if (!entry || !entry.value.trim() || !canvas.current) return;
    const { scale } = toImage({ clientX: 0, clientY: 0 });
    setShapes((prev) => [
      ...prev,
      { kind: "text", color, size: Math.round((12 + width * 2) * scale), at: entry.at, text: entry.value.trim() },
    ]);
  };

  const onPointerDown = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    if (!image || e.button !== 0) return;
    const { point, scale } = toImage(e);
    if (tool === "text") {
      if (textEntry) commitText();
      const stageRect = stage.current!.getBoundingClientRect();
      setTextEntry({ at: point, left: e.clientX - stageRect.left, top: e.clientY - stageRect.top, value: "" });
      return;
    }
    e.currentTarget.setPointerCapture(e.pointerId);
    drawing.current = e.pointerId;
    const strokeWidth = Math.max(1, width * scale);
    setDraft(
      tool === "pen"
        ? { kind: "pen", color, width: strokeWidth, points: [point] }
        : { kind: tool, color, width: strokeWidth, from: point, to: point },
    );
  };

  const onPointerMove = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    if (drawing.current !== e.pointerId) return;
    const { point } = toImage(e);
    setDraft((prev) => {
      if (!prev || prev.kind === "text") return prev;
      return prev.kind === "pen" ? { ...prev, points: [...prev.points, point] } : { ...prev, to: point };
    });
  };

  const onPointerUp = (e: ReactPointerEvent<HTMLCanvasElement>) => {
    if (drawing.current !== e.pointerId) return;
    drawing.current = null;
    const shape = draft;
    setDraft(null);
    if (!shape || shape.kind === "text") return;
    const meaningful =
      shape.kind === "pen"
        ? shape.points.length > 1
        : Math.hypot(shape.to.x - shape.from.x, shape.to.y - shape.from.y) > shape.width;
    if (meaningful) setShapes((prev) => [...prev, shape]);
  };

  const undo = () => setShapes((prev) => prev.slice(0, -1));
  const reset = () => {
    setShapes([]);
    setTextEntry(null);
  };

  const save = () => {
    const el = canvas.current;
    if (!el || !image) return;
    render(false);
    try {
      const jpeg = /^data:image\/jpe?g/i.test(src);
      onSave(jpeg ? el.toDataURL("image/jpeg", 0.92) : el.toDataURL("image/png"));
    } catch {
      setError(
        th
          ? "บันทึกภาพไม่ได้ เพราะรูปมาจากโดเมนอื่น (CORS) — ลองใช้ภาพจากการจับภาพ 3D"
          : "Could not export the image because it comes from another origin (CORS). Use a 3D capture instead.",
      );
    }
  };

  const toolButton = (value: Tool, Icon: typeof Square, label: [string, string], description: [string, string]) => (
    <RichTooltip layout="contents" key={value} title={th ? label[1] : label[0]} description={th ? description[1] : description[0]}
      hint={th ? "เลือกแล้วลากบนภาพ" : "Select, then drag on the image."}>
      <button
        type="button"
        aria-label={th ? label[1] : label[0]}
        aria-pressed={tool === value}
        onClick={() => setTool(value)}
        className={
          "inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
          (tool === value
            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink")
        }
      >
        <Icon className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
      </button>
    </RichTooltip>
  );

  return createPortal(
    <dialog
      ref={dialog}
      aria-labelledby="image-markup-title"
      onCancel={(e) => {
        e.preventDefault();
        if (textEntry) setTextEntry(null);
        else onCancel();
      }}
      onKeyDown={(e) => {
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "z" && !textEntry) {
          e.preventDefault();
          undo();
        }
      }}
      className="w-[min(64rem,96vw)] max-h-[94dvh] overflow-y-auto rounded-xl border border-bim-line bg-bim-surface p-4 text-bim-ink shadow-xl backdrop:bg-bim-ink/50"
    >
      <div className="grid gap-3">
        <h2 id="image-markup-title" className="inline-flex items-center gap-1.5 text-sm font-bold">
          <PenLine className="h-4 w-4 text-bim-brand" strokeWidth={1.85} aria-hidden />
          {th ? "วาด Markup บนภาพ Before" : "Mark up the Before image"}
        </h2>

        <div role="toolbar" aria-label={th ? "เครื่องมือ Markup" : "Markup tools"} className="flex flex-wrap items-center gap-1.5">
          {toolButton("arrow", MoveUpRight, ["Arrow", "ลูกศร"], ["Drag to point at a problem.", "ลากเพื่อชี้จุดที่มีปัญหา"])}
          {toolButton("ellipse", Circle, ["Ellipse", "วงกลม/วงรี"], ["Drag to circle an area.", "ลากเพื่อวงพื้นที่"])}
          {toolButton("rect", Square, ["Rectangle", "สี่เหลี่ยม"], ["Drag to box an area.", "ลากเพื่อตีกรอบพื้นที่"])}
          {toolButton("pen", PenLine, ["Pen", "ปากกาอิสระ"], ["Draw freehand.", "วาดเส้นอิสระ"])}
          {toolButton("text", Type, ["Text", "ข้อความ"], ["Click on the image, type, then press Enter.", "คลิกบนภาพ พิมพ์ แล้วกด Enter"])}
          <span className="mx-1 h-5 w-px bg-bim-line" aria-hidden />
          {COLORS.map((c) => (
            <RichTooltip layout="contents" key={c.hex} title={th ? `สี${c.th}` : c.en}
              description={th ? `ใช้สี${c.th} (${c.hex}) กับรูปทรงถัดไป` : `Use ${c.en.toLowerCase()} (${c.hex}) for the next shape.`}
              hint={th ? "สีแดงสำหรับจุดชนวิกฤต" : "Red for critical clash points."}>
              <button
                type="button"
                aria-label={th ? `สี${c.th}` : c.en}
                aria-pressed={color === c.hex}
                onClick={() => setColor(c.hex)}
                className={
                  "inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
                  (color === c.hex ? "border-bim-ink bg-bim-surfaceAlt" : "border-bim-lineStrong bg-bim-surface hover:bg-bim-surfaceAlt")
                }
              >
                <span className="h-4 w-4 rounded-full" style={{ backgroundColor: c.hex }} aria-hidden />
              </button>
            </RichTooltip>
          ))}
          <span className="mx-1 h-5 w-px bg-bim-line" aria-hidden />
          {WIDTHS.map((w) => (
            <RichTooltip layout="contents" key={w} title={th ? `เส้นหนา ${w}px` : `${w}px stroke`}
              description={th ? "ความหนาของเส้นและขนาดตัวอักษร" : "Stroke thickness and text size."}
              hint={th ? "ปรับตามขนาดภาพจริงอัตโนมัติ" : "Scaled to the full-resolution image."}>
              <button
                type="button"
                aria-label={th ? `เส้นหนา ${w}px` : `${w}px stroke`}
                aria-pressed={width === w}
                onClick={() => setWidth(w)}
                className={
                  "inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
                  (width === w ? "border-bim-brand bg-bim-brandSoft" : "border-bim-lineStrong bg-bim-surface hover:bg-bim-surfaceAlt")
                }
              >
                <span className="w-4 rounded-full bg-bim-ink" style={{ height: Math.max(1, w / 1.5) }} aria-hidden />
              </button>
            </RichTooltip>
          ))}
          <span className="mx-1 h-5 w-px bg-bim-line" aria-hidden />
          <RichTooltip layout="contents" title={th ? "ย้อนกลับ" : "Undo"}
            description={th ? "ลบรูปทรงล่าสุด" : "Remove the last shape."} hint="Ctrl + Z">
            <button type="button" onClick={undo} disabled={!shapes.length} aria-label={th ? "ย้อนกลับ" : "Undo"}
              className="inline-flex h-8 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-45">
              <Undo2 className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
              {th ? "ย้อนกลับ" : "Undo"}
            </button>
          </RichTooltip>
          <RichTooltip layout="contents" title={th ? "รีเซ็ตเป็นภาพต้นฉบับ" : "Reset to original"}
            description={th ? "ลบ Markup ทั้งหมดในหน้าต่างนี้" : "Remove every markup shape in this editor."}
            hint={th ? "ภาพต้นฉบับไม่ถูกแก้ไขจนกว่าจะกดบันทึก" : "The original stays untouched until you save."}>
            <button type="button" onClick={reset} disabled={!shapes.length && !textEntry} aria-label={th ? "รีเซ็ต" : "Reset"}
              className="inline-flex h-8 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-45">
              <RotateCcw className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
              {th ? "รีเซ็ต" : "Reset"}
            </button>
          </RichTooltip>
        </div>

        <div ref={stage} className="relative flex justify-center rounded border border-bim-line bg-bim-surfaceAlt p-2">
          {image ? (
            <canvas
              ref={canvas}
              width={image.naturalWidth}
              height={image.naturalHeight}
              onPointerDown={onPointerDown}
              onPointerMove={onPointerMove}
              onPointerUp={onPointerUp}
              onPointerCancel={onPointerUp}
              aria-label={th ? "พื้นที่วาด Markup บนภาพ Before" : "Before image markup canvas"}
              className={`block h-auto max-h-[62dvh] w-auto max-w-full touch-none select-none rounded ${tool === "text" ? "cursor-text" : "cursor-crosshair"}`}
            />
          ) : (
            <p role="status" className="p-8 text-xs text-bim-ink3">
              {error || (th ? "กำลังโหลดภาพ..." : "Loading image...")}
            </p>
          )}
          {textEntry && (
            <input
              autoFocus
              aria-label={th ? "ข้อความ Markup" : "Markup text"}
              value={textEntry.value}
              onChange={(e) => setTextEntry({ ...textEntry, value: e.target.value })}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  e.preventDefault();
                  commitText();
                } else if (e.key === "Escape") {
                  e.preventDefault();
                  e.stopPropagation();
                  setTextEntry(null);
                }
              }}
              onBlur={commitText}
              placeholder={th ? "พิมพ์แล้วกด Enter" : "Type, then Enter"}
              style={{ left: textEntry.left, top: textEntry.top, color }}
              className="absolute z-10 h-8 w-48 rounded border border-bim-brand bg-white/95 px-2 text-xs font-bold shadow focus:outline-none"
            />
          )}
        </div>
        {error && image && <p role="alert" className="text-xs font-semibold text-bim-danger">{error}</p>}

        <footer className="flex flex-wrap items-center justify-between gap-2">
          <span className="font-mono text-[11px] tabular-nums text-bim-ink3">
            {image ? `${image.naturalWidth} × ${image.naturalHeight} px` : ""} · {shapes.length} {th ? "รายการ" : "shapes"}
          </span>
          <div className="flex gap-2">
            <ClashButton
              lang={lang}
              type="button"
              label={["Cancel", "ยกเลิก"]}
              description={["Close without changing the image.", "ปิดโดยไม่แก้ไขภาพ"]}
              hint={["Press Esc to cancel.", "กด Esc เพื่อยกเลิก"]}
              onClick={onCancel}
            />
            <ClashButton
              lang={lang}
              type="button"
              variant="primary"
              disabled={!image || !shapes.length}
              label={["Save markup", "บันทึก Markup"]}
              description={[
                "Burn the markup into the Before image at full resolution.",
                "รวม Markup เข้ากับภาพ Before ที่ความละเอียดเต็ม",
              ]}
              hint={["You can reset to the original image from the issue form.", "รีเซ็ตกลับภาพเดิมได้จากหน้าสร้างประเด็น"]}
              onClick={save}
            />
          </div>
        </footer>
      </div>
    </dialog>,
    document.body,
  );
}
