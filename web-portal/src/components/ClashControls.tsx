"use client";
import { RichTooltip } from "./ui/RichTooltip";
import type { ButtonHTMLAttributes, ReactNode } from "react";
export type Language = "en" | "th";
export type Label = readonly [string, string];
export const tr = (lang: Language, label: Label) => label[lang === "th" ? 1 : 0];
export function ClashTip({
  lang,
  label,
  description,
  hint,
  children,
}: {
  lang: Language;
  label: Label;
  description: Label;
  hint?: Label;
  children: ReactNode;
}) {
  return (
    <RichTooltip
      title={tr(lang, label)}
      description={tr(lang, description)}
      hint={tr(lang, hint ?? ["Use Tab to focus this control.", "ใช้ Tab เพื่อเลือกคำสั่งนี้"])}
    >
      {children}
    </RichTooltip>
  );
}
export function ClashButton({
  lang,
  label,
  description,
  hint,
  active,
  children,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  lang: Language;
  label: Label;
  description: Label;
  hint?: Label;
  active?: boolean;
}) {
  return (
    <ClashTip {...{ lang, label, description, hint }}>
      <button
        type="button"
        {...props}
        aria-pressed={active}
        className={
          "inline-flex h-8 cursor-pointer items-center gap-1.5 rounded border px-2 text-xs font-semibold focus-visible:ring-2 disabled:cursor-default disabled:opacity-45 " +
          (active
            ? "border-sky-300 bg-sky-100 text-sky-800"
            : "border-slate-300 bg-white text-slate-700 hover:bg-slate-50")
        }
      >
        {children}
        {tr(lang, label)}
      </button>
    </ClashTip>
  );
}
