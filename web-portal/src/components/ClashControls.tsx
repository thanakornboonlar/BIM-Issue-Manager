"use client";
import { RichTooltip } from "./ui/RichTooltip";
import { Button } from "./ui/Button";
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
  variant = "secondary",
  children,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  lang: Language;
  label: Label;
  description: Label;
  hint?: Label;
  active?: boolean;
  variant?: "secondary" | "primary" | "danger";
}) {
  return (
    <ClashTip {...{ lang, label, description, hint }}>
      <Button
        {...props}
        aria-pressed={active}
        active={active}
        variant={active ? "toggle" : variant}
      >
        {children}
        {tr(lang, label)}
      </Button>
    </ClashTip>
  );
}
