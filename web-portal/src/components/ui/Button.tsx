"use client";

import React from "react";

export type ButtonVariant = "primary" | "secondary" | "toggle" | "ghost" | "danger";
export type ButtonSize = "xs" | "sm" | "md" | "lg";

export interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
  active?: boolean;
  size?: ButtonSize;
  leftIcon?: React.ReactNode;
  rightIcon?: React.ReactNode;
}

const SIZE_CLASSES: Record<ButtonSize, string> = {
  xs: "h-7 px-2.5 text-[11px]",
  sm: "h-8 px-2.5 text-xs",
  md: "h-9 px-3.5 text-xs",
  lg: "h-10 px-4 text-[13px]",
};

export function getButtonClasses({
  variant = "secondary",
  active = false,
  size = "sm",
  className = "",
}: {
  variant?: ButtonVariant;
  active?: boolean;
  size?: ButtonSize;
  className?: string;
}): string {
  const base =
    "inline-flex cursor-pointer items-center justify-center gap-1.5 rounded-md border font-semibold whitespace-nowrap transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-45";

  let tone =
    "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark";

  if (variant === "primary") {
    tone =
      "border-bim-brand bg-bim-brand font-bold text-white hover:border-bim-brandDark hover:bg-bim-brandDark";
  } else if (variant === "toggle") {
    tone = active
      ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
      : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink";
  } else if (variant === "ghost") {
    tone = "border-transparent bg-transparent text-bim-brand hover:bg-bim-brandSoft";
  } else if (variant === "danger") {
    tone =
      "border-bim-danger/40 bg-bim-dangerSoft font-bold text-bim-danger hover:bg-bim-danger hover:text-white";
  }

  return `${base} ${SIZE_CLASSES[size]} ${tone} ${className}`.trim();
}

export function Button({
  variant = "secondary",
  active = false,
  size = "sm",
  leftIcon,
  rightIcon,
  className = "",
  type = "button",
  children,
  ...rest
}: ButtonProps) {
  return (
    <button
      type={type}
      className={getButtonClasses({ variant, active, size, className })}
      {...rest}
    >
      {leftIcon}
      {children}
      {rightIcon}
    </button>
  );
}
