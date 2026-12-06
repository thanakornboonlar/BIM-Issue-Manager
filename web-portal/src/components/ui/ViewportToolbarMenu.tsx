"use client";

import { useLayoutEffect, useRef, type ReactNode } from "react";
import { computeTooltipPosition } from "@/lib/tooltip-position";

export function ViewportToolbarMenu({ className, role, onDismiss, children }: {
  className: string;
  role?: "menu";
  onDismiss: () => void;
  children: ReactNode;
}) {
  const menuRef = useRef<HTMLDivElement>(null);

  useLayoutEffect(() => {
    const menu = menuRef.current;
    const anchor = menu?.parentElement;
    if (!menu || !anchor) return;

    const desktop = window.matchMedia("(min-width: 1024px)");
    const positionMenu = () => {
      if (desktop.matches) return;
      const { top, left } = computeTooltipPosition(
        anchor.getBoundingClientRect(),
        { width: menu.offsetWidth, height: menu.offsetHeight },
        { width: document.documentElement.clientWidth, height: window.innerHeight },
        { gap: 4 },
      );
      menu.style.setProperty("--viewport-menu-top", `${top}px`);
      menu.style.setProperty("--viewport-menu-left", `${left}px`);
    };
    const dismissOnScroll = (event: Event) => {
      if (!desktop.matches && !(event.target instanceof Node && menu.contains(event.target))) onDismiss();
    };

    positionMenu();
    window.addEventListener("resize", positionMenu);
    window.addEventListener("scroll", dismissOnScroll, true);
    return () => {
      window.removeEventListener("resize", positionMenu);
      window.removeEventListener("scroll", dismissOnScroll, true);
    };
  }, [onDismiss]);

  // Fixed positioning escapes the mobile strips' overflow while preserving tab order.
  return (
    <div ref={menuRef} role={role}
      className={`fixed z-40 max-lg:left-[var(--viewport-menu-left,-9999px)] max-lg:top-[var(--viewport-menu-top,-9999px)] max-lg:max-h-[calc(100dvh-1rem)] max-lg:max-w-[calc(100vw-1rem)] max-lg:overflow-y-auto max-lg:whitespace-normal lg:absolute ${className}`}>
      {children}
    </div>
  );
}
