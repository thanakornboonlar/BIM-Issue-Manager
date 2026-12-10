"use client";

import {
  useCallback,
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { createPortal } from "react-dom";
import { Check, ChevronDown } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";

export interface PresetComboBoxProps {
  value: string;
  onChange: (next: string) => void;
  options: readonly string[];
  lang: "th" | "en";
  placeholder?: string;
  ariaLabel: string;
  toggleAriaLabel?: string;
  tooltipTitle: string;
  tooltipDescription: string;
  tooltipHint?: string;
  emptyLabel?: string;
  id?: string;
  disabled?: boolean;
}

interface MenuCoords {
  top?: number;
  bottom?: number;
  left: number;
  width: number;
  maxHeight: number;
  portalTarget: HTMLElement;
}

export function PresetComboBox({
  value,
  onChange,
  options,
  lang,
  placeholder,
  ariaLabel,
  toggleAriaLabel,
  tooltipTitle,
  tooltipDescription,
  tooltipHint,
  emptyLabel,
  id,
  disabled = false,
}: PresetComboBoxProps) {
  const th = lang === "th";
  const resolvedEmptyLabel = emptyLabel ?? (th ? "— ไม่ระบุ (ว่าง) —" : "— None (Clear) —");
  const resolvedToggleLabel =
    toggleAriaLabel ?? (th ? `เปิดรายการ${ariaLabel}` : `Toggle ${ariaLabel} options`);
  const containerRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const menuRef = useRef<HTMLUListElement>(null);
  const listboxId = useId();
  const [open, setOpen] = useState(false);
  const [coords, setCoords] = useState<MenuCoords | null>(null);
  const [activeIndex, setActiveIndex] = useState(0);

  const menuItems = useMemo(() => ["", ...options], [options]);
  const safeActiveIndex = Math.min(Math.max(activeIndex, 0), Math.max(0, menuItems.length - 1));

  const normalizedValue = value.trim().toLowerCase();
  const matchedIndex = useMemo(() => {
    if (!normalizedValue) return 0;
    const idx = options.findIndex((opt) => opt.trim().toLowerCase() === normalizedValue);
    return idx >= 0 ? idx + 1 : -1;
  }, [normalizedValue, options]);

  const updateMenuPosition = useCallback(() => {
    const el = containerRef.current;
    if (!el) return;
    const portalTarget = (el.closest("dialog") as HTMLElement | null) ?? document.body;
    const rect = el.getBoundingClientRect();
    const spaceBelow = window.innerHeight - rect.bottom - 12;
    const spaceAbove = rect.top - 12;
    const openUpward = spaceBelow < 200 && spaceAbove > spaceBelow;
    const width = Math.max(rect.width, 180);
    const left = Math.max(12, Math.min(rect.left, window.innerWidth - width - 12));
    if (openUpward) {
      setCoords({
        bottom: window.innerHeight - rect.top + 4,
        left,
        width,
        maxHeight: Math.min(260, Math.max(120, spaceAbove)),
        portalTarget,
      });
    } else {
      setCoords({
        top: rect.bottom + 4,
        left,
        width,
        maxHeight: Math.min(260, Math.max(120, spaceBelow)),
        portalTarget,
      });
    }
  }, []);

  useLayoutEffect(() => {
    if (!open) return;
    updateMenuPosition();
  }, [open, updateMenuPosition, options.length]);

  useEffect(() => {
    if (!open) return;
    const handlePointerDown = (e: PointerEvent) => {
      const target = e.target as Node | null;
      if (target && (containerRef.current?.contains(target) || menuRef.current?.contains(target))) {
        return;
      }
      setOpen(false);
    };
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        setOpen(false);
        inputRef.current?.focus();
      }
    };
    const handleReflow = () => updateMenuPosition();
    const handleScroll = (e: Event) => {
      if (e.target === menuRef.current) return;
      updateMenuPosition();
    };
    document.addEventListener("pointerdown", handlePointerDown, true);
    document.addEventListener("keydown", handleKeyDown, true);
    window.addEventListener("resize", handleReflow);
    window.addEventListener("scroll", handleScroll, true);
    return () => {
      document.removeEventListener("pointerdown", handlePointerDown, true);
      document.removeEventListener("keydown", handleKeyDown, true);
      window.removeEventListener("resize", handleReflow);
      window.removeEventListener("scroll", handleScroll, true);
    };
  }, [open, updateMenuPosition]);

  const openMenu = () => {
    if (disabled) return;
    setActiveIndex(matchedIndex >= 0 ? matchedIndex : 0);
    setOpen(true);
    inputRef.current?.focus();
  };

  const selectItem = (nextVal: string) => {
    onChange(nextVal);
    setOpen(false);
    inputRef.current?.focus();
  };

  const toggleButton = (
    <button
      type="button"
      disabled={disabled}
      aria-label={resolvedToggleLabel}
      aria-expanded={open}
      aria-controls={listboxId}
      onClick={() => {
        if (open) {
          setOpen(false);
          inputRef.current?.focus();
        } else {
          openMenu();
        }
      }}
      className={`inline-flex h-full w-8 shrink-0 cursor-pointer items-center justify-center rounded-r-lg border-l border-bim-line bg-bim-surfaceAlt transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/40 ${
        open
          ? "bg-bim-brandSoft text-bim-brandDark"
          : "text-bim-ink2 hover:bg-bim-brandSoft hover:text-bim-brandDark"
      } disabled:cursor-not-allowed`}
    >
      <ChevronDown
        className={`h-3.5 w-3.5 motion-safe:transition-transform motion-safe:duration-150 ${
          open ? "rotate-180" : ""
        }`}
        aria-hidden
      />
    </button>
  );

  return (
    <div ref={containerRef} className="relative flex w-full min-w-0 items-center">
      <div
        className={`flex h-9 w-full min-w-0 items-center rounded-lg border border-bim-lineStrong bg-bim-surface transition-colors focus-within:border-bim-brand focus-within:ring-2 focus-within:ring-bim-brand/40 ${
          disabled ? "opacity-60" : ""
        }`}
      >
        <input
          ref={inputRef}
          id={id}
          type="text"
          role="combobox"
          aria-label={ariaLabel}
          aria-expanded={open}
          aria-controls={listboxId}
          aria-autocomplete="list"
          aria-activedescendant={
            open && safeActiveIndex >= 0 ? `${listboxId}-opt-${safeActiveIndex}` : undefined
          }
          disabled={disabled}
          value={value}
          placeholder={placeholder}
          onChange={(e) => onChange(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "ArrowDown") {
              e.preventDefault();
              if (!open) {
                openMenu();
              } else {
                setActiveIndex((safeActiveIndex + 1) % menuItems.length);
              }
            } else if (e.key === "ArrowUp") {
              e.preventDefault();
              if (!open) {
                openMenu();
              } else {
                setActiveIndex((safeActiveIndex - 1 + menuItems.length) % menuItems.length);
              }
            } else if (
              e.key === "Enter" &&
              open &&
              safeActiveIndex >= 0 &&
              safeActiveIndex < menuItems.length
            ) {
              e.preventDefault();
              selectItem(menuItems[safeActiveIndex]);
            } else if (e.key === "Escape" && open) {
              e.preventDefault();
              e.stopPropagation();
              setOpen(false);
            } else if (e.key === "Tab" && open) {
              setOpen(false);
            }
          }}
          className="w-full min-w-0 flex-1 rounded-l-lg bg-transparent px-2.5 text-xs text-bim-ink placeholder:text-bim-ink3 focus:outline-none"
        />
        {!open ? (
          <RichTooltip
            layout="contents"
            align="right"
            title={tooltipTitle}
            description={tooltipDescription}
            hint={tooltipHint}
          >
            {toggleButton}
          </RichTooltip>
        ) : (
          toggleButton
        )}
      </div>

      {open &&
        coords &&
        typeof document !== "undefined" &&
        createPortal(
          <ul
            ref={menuRef}
            id={listboxId}
            role="listbox"
            aria-label={ariaLabel}
            style={{
              position: "fixed",
              top: coords.top,
              bottom: coords.bottom,
              left: coords.left,
              width: coords.width,
              maxHeight: coords.maxHeight,
            }}
            className="z-[70] overflow-y-auto rounded-lg border border-bim-lineStrong bg-bim-surface py-1 text-xs shadow-lg"
          >
            {menuItems.map((item, idx) => {
              const isEmpty = item === "";
              const isSelected = matchedIndex === idx;
              const isActive = safeActiveIndex === idx;
              return (
                <li
                  key={isEmpty ? "__empty__" : item}
                  id={`${listboxId}-opt-${idx}`}
                  role="option"
                  aria-selected={isSelected}
                  onMouseEnter={() => setActiveIndex(idx)}
                  onMouseDown={(e) => {
                    // Prevent input blur before selection completes
                    e.preventDefault();
                  }}
                  onClick={() => selectItem(item)}
                  className={`flex cursor-pointer items-center justify-between gap-2 px-2.5 py-1.5 transition-colors ${
                    isSelected
                      ? "bg-bim-brandSoft font-semibold text-bim-brandDark"
                      : isActive
                        ? "bg-bim-surfaceAlt text-bim-ink"
                        : "text-bim-ink hover:bg-bim-surfaceAlt"
                  }`}
                >
                  <span className={isEmpty && !isSelected ? "italic text-bim-ink3" : "truncate"}>
                    {isEmpty ? resolvedEmptyLabel : item}
                  </span>
                  {isSelected && <Check className="h-3.5 w-3.5 shrink-0 text-bim-brandDark" aria-hidden />}
                </li>
              );
            })}
          </ul>,
          coords.portalTarget
        )}
    </div>
  );
}
