"use client";

import React, { useEffect, useMemo, useState } from "react";
import {
  formatElementIdsForRevit,
  groupElementRefsByModel,
  type ElementDisciplineTone,
} from "@/lib/element-refs";
import type { IssueElementRef } from "@/lib/types";

interface ElementRefsCardProps {
  lang: "th" | "en";
  issueKey: string;
  elementRefs: IssueElementRef[];
  onFocusElement?: (elementId: number, modelName: string) => void;
}

const BADGE_STYLE: Record<ElementDisciplineTone, string> = {
  st: "bg-bim-warnSoft text-bim-warn",
  mep: "bg-bim-infoSoft text-bim-info",
  ar: "bg-bim-brandSoft text-bim-brandDark",
  default: "bg-bim-neutralSoft text-bim-ink2",
};

export function ElementRefsCard({ lang, issueKey, elementRefs, onFocusElement }: ElementRefsCardProps) {
  const isTH = lang === "th";
  const [expanded, setExpanded] = useState(false);
  const [search, setSearch] = useState("");
  const [copiedKey, setCopiedKey] = useState<string | null>(null);

  useEffect(() => {
    setExpanded(false);
    setSearch("");
    setCopiedKey(null);
  }, [issueKey]);

  const groups = useMemo(() => groupElementRefsByModel(elementRefs), [elementRefs]);
  const allIds = useMemo(() => groups.flatMap((g) => g.elementIds), [groups]);

  if (groups.length === 0) return null;

  const totalCount = allIds.length;
  const q = search.trim().toLowerCase();

  const triggerCopy = async (ids: number[], key: string) => {
    const text = formatElementIdsForRevit(ids);
    if (!text) return;
    try {
      await navigator.clipboard?.writeText(text);
    } catch {
      // ignore clipboard permission fallback
    }
    setCopiedKey(key);
    setTimeout(() => {
      setCopiedKey((cur) => (cur === key ? null : cur));
    }, 2000);
  };

  return (
    <div className="mt-2 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surfaceAlt">
      {/* Header Summary Bar */}
      <div className="flex flex-wrap items-center justify-between gap-1.5 px-2.5 py-1.5">
        <div className="flex min-w-0 items-center gap-1.5">
          <span className="text-[11px] font-bold text-bim-ink">
            🔗 {isTH ? "ชิ้นงานที่เกี่ยวข้อง:" : "Linked Elements:"}
          </span>
          <span className="rounded-full bg-bim-infoSoft px-2 py-0.5 text-[10px] font-bold text-bim-info">
            {totalCount} Elements · {groups.length} {isTH ? "โมเดล" : "model(s)"}
          </span>
        </div>

        <div className="flex items-center gap-1">
          <button
            type="button"
            onClick={() => void triggerCopy(allIds, "all")}
            title={
              isTH
                ? `คัดลอก Element ID ทั้ง ${totalCount} ชิ้น สำหรับวางใน Revit Select by ID`
                : `Copy all ${totalCount} Element IDs for Revit Select by ID`
            }
            className={`rounded border px-2 py-0.5 text-[10px] font-bold transition-colors ${
              copiedKey === "all"
                ? "border-bim-success bg-bim-successSoft text-bim-success"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink hover:border-bim-brand hover:text-bim-brandDark"
            }`}
          >
            {copiedKey === "all"
              ? isTH
                ? "✓ คัดลอกแล้ว"
                : "✓ Copied"
              : "📋 Copy IDs"}
          </button>

          <button
            type="button"
            onClick={() => setExpanded((v) => !v)}
            className="rounded border border-bim-brand bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white"
          >
            {expanded
              ? isTH
                ? "พับเก็บ ▴"
                : "Collapse ▴"
              : isTH
                ? "แสดงทั้งหมด ▾"
                : "Show All ▾"}
          </button>
        </div>
      </div>

      {/* Collapsed Mode: Model Summary Pills */}
      {!expanded ? (
        <div className="flex flex-wrap items-center gap-1 border-t border-bim-line bg-bim-surface px-2.5 py-1.5">
          {groups.map((grp) => (
            <button
              key={grp.model}
              type="button"
              onClick={() => setExpanded(true)}
              title={`${grp.model} (${grp.elementIds.length})`}
              className="inline-flex max-w-full items-center gap-1 rounded-full border border-bim-line bg-bim-surfaceAlt px-2 py-0.5 text-[10px] font-semibold text-bim-ink2 hover:border-bim-brand"
            >
              <span className={`shrink-0 rounded px-1 text-[9px] font-bold ${BADGE_STYLE[grp.tone]}`}>
                {grp.badge}
              </span>
              <span className="max-w-[155px] truncate">{grp.model}</span>
              <b className="shrink-0 text-bim-ink">({grp.elementIds.length})</b>
            </button>
          ))}
        </div>
      ) : (
        /* Expanded Mode: Filter + Per-Model Cards */
        <div className="space-y-2 border-t border-bim-line bg-bim-surface p-2.5">
          {totalCount >= 4 && (
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder={
                isTH
                  ? "ค้นหา #ElementID หรือชื่อโมเดล (เช่น 1374...)"
                  : "Filter #ElementID or model..."
              }
              className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surfaceAlt px-2 text-[11px] text-bim-ink focus:border-bim-brand focus:bg-bim-surface focus:outline-none"
            />
          )}

          <div className="space-y-1.5">
            {(() => {
              const filtered = groups
                .map((grp) => {
                  if (!q) return grp;
                  const modelMatches = grp.model.toLowerCase().includes(q) || grp.badge.toLowerCase().includes(q);
                  const matchedIds = modelMatches
                    ? grp.elementIds
                    : grp.elementIds.filter((id) => String(id).includes(q.replace(/^#/, "")));
                  return { ...grp, elementIds: matchedIds };
                })
                .filter((g) => g.elementIds.length > 0);

              if (filtered.length === 0) {
                return (
                  <div className="py-2 text-center text-[11px] text-bim-ink3">
                    {isTH ? "ไม่พบ #ElementID ที่ตรงกับคำค้นหา" : "No matching Element IDs"}
                  </div>
                );
              }

              return filtered.map((grp) => {
                const copyKey = `grp:${grp.model}`;
                return (
                  <div
                    key={grp.model}
                    className="rounded-md border border-bim-line bg-bim-rowAlt p-2"
                  >
                    <div className="mb-1.5 flex items-center justify-between gap-1.5">
                      <div className="flex min-w-0 items-center gap-1.5">
                        <span className={`shrink-0 rounded px-1.5 py-0.5 text-[9.5px] font-bold ${BADGE_STYLE[grp.tone]}`}>
                          {grp.badge}
                        </span>
                        <span
                          className="truncate text-[10.5px] font-bold text-bim-ink"
                          title={grp.model}
                        >
                          {grp.model}
                        </span>
                        <span className="shrink-0 text-[10px] font-bold text-bim-ink3">
                          ({grp.elementIds.length})
                        </span>
                      </div>
                      <button
                        type="button"
                        onClick={() => void triggerCopy(grp.elementIds, copyKey)}
                        className={`shrink-0 rounded border px-1.5 py-0.5 text-[9.5px] font-bold transition-colors ${
                          copiedKey === copyKey
                            ? "border-bim-success bg-bim-successSoft text-bim-success"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark"
                        }`}
                      >
                        {copiedKey === copyKey ? "✓" : "📋 Copy"}
                      </button>
                    </div>

                    <div className="flex flex-wrap gap-1">
                      {grp.elementIds.map((id) => {
                        const singleKey = `id:${grp.model}:${id}`;
                        const isCopied = copiedKey === singleKey;
                        return (
                          <button
                            key={id}
                            type="button"
                            onClick={() => {
                              void triggerCopy([id], singleKey);
                              onFocusElement?.(id, grp.model);
                            }}
                            title={
                              isTH
                                ? `คลิกเพื่อซูมดูใน 3D และคัดลอก #${id} (${grp.model})`
                                : `Click to focus in 3D & copy #${id} (${grp.model})`
                            }
                            className={`rounded-full border px-2 py-0.5 font-mono text-[10.5px] font-bold transition-colors ${
                              isCopied
                                ? "border-bim-success bg-bim-successSoft text-bim-success"
                                : "border-bim-info/25 bg-bim-infoSoft text-bim-info hover:bg-bim-info hover:text-white"
                            }`}
                          >
                            {isCopied ? `✓ #${id}` : `#${id}`}
                          </button>
                        );
                      })}
                    </div>
                  </div>
                );
              });
            })()}
          </div>

          <div className="text-[10px] text-bim-ink3">
            💡{" "}
            {isTH
              ? "คลิกที่ #ID เพื่อซูมโฟกัสใน 3D + คัดลอก หรือกด Copy เพื่อวางใน Revit → Select by ID"
              : "Click any #ID to focus in 3D & copy, or Copy IDs for Revit → Select by ID."}
          </div>
        </div>
      )}
    </div>
  );
}
