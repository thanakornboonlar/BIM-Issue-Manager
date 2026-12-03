"use client";

import React from "react";
import { getStatusBadgeClass, getStatusDotClass } from "@/lib/status-theme";

interface StatusBadgeProps {
  status: string;
  showDot?: boolean;
  count?: number;
  className?: string;
}

export function StatusBadge({
  status,
  showDot = false,
  count,
  className = "",
}: StatusBadgeProps) {
  const badgeCls = getStatusBadgeClass(status);
  const dotCls = showDot ? getStatusDotClass(status) : null;

  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-[10.5px] font-bold leading-tight ${badgeCls} ${className}`.trim()}
    >
      {dotCls && <span className={`h-1.5 w-1.5 shrink-0 rounded-full ${dotCls}`} />}
      <span>{status}</span>
      {typeof count === "number" && <span className="font-mono opacity-80">({count})</span>}
    </span>
  );
}
