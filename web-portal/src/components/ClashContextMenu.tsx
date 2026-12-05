"use client";
import { useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { ClashButton, type Label, type Language } from "./ClashControls";
export interface ClashAction {
  label: Label;
  description: Label;
  run: () => void;
  disabled?: boolean;
}
export function ClashContextMenu({
  lang,
  x,
  y,
  actions,
  onClose,
}: {
  lang: Language;
  x: number;
  y: number;
  actions: ClashAction[];
  onClose: () => void;
}) {
  const ref = useRef<HTMLDivElement>(null),
    [pos, setPos] = useState({ x, y });
  useLayoutEffect(() => {
    const place = () => {
      const rect = ref.current?.getBoundingClientRect();
      if (rect)
        setPos({
          x: Math.max(4, Math.min(x, innerWidth - rect.width - 4)),
          y: Math.max(4, Math.min(y, innerHeight - rect.height - 4)),
        });
    };
    const outside = (e: PointerEvent) => {
      if (!ref.current?.contains(e.target as Node)) onClose();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === "Escape") onClose();
    };
    place();
    ref.current?.querySelector("button")?.focus();
    window.addEventListener("resize", place);
    window.addEventListener("pointerdown", outside);
    window.addEventListener("keydown", key);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("pointerdown", outside);
      window.removeEventListener("keydown", key);
    };
  }, [x, y, onClose]);
  return createPortal(
    <div
      ref={ref}
      role="group"
      aria-label={lang === "th" ? "คำสั่ง Clash" : "Clash actions"}
      style={{ left: pos.x, top: pos.y }}
      className="fixed z-[100] grid max-h-[90dvh] gap-1 overflow-auto rounded-lg border bg-white p-2 shadow-xl [&>div>button]:w-full [&>div>button]:text-left"
    >
      {actions.map((a) => (
        <ClashButton
          key={a.label[0]}
          lang={lang}
          label={a.label}
          description={a.description}
          disabled={a.disabled}
          onClick={() => {
            onClose();
            a.run();
          }}
        />
      ))}
    </div>,
    document.body,
  );
}
