"use client";

import React, { useEffect, useMemo, useState } from "react";
import { Check, ChevronDown, Copy, Lightbulb, Link2, Search } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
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
  onFocusElement?: (elementId: number, modelName: string, ref: IssueElementRef) => void;
}

const BADGE_STYLE: Record<ElementDisciplineTone, string> = {
  st: "bg-bim-warnSoft text-bim-warn",
  mep: "bg-bim-infoSoft text-bim-info",
  ar: "bg-bim-brandSoft text-bim-brandDark",
  default: "bg-bim-neutralSoft text-bim-ink2",
};

const ICON_BTN =
  "inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40";

const ICON_BTN_OK = " border-bim-success bg-bim-successSoft text-bim-success";

const ID_CHIP =
  "inline-flex cursor-pointer items-center gap-0.5 rounded-full border border-bim-info/25 bg-bim-infoSoft px-2 py-0.5 font-mono text-[10.5px] font-bold tabular-nums text-bim-info transition-colors duration-150 hover:bg-bim-info hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40";

const ID_CHIP_OK =
  "border-bim-success bg-bim-successSoft text-bim-success hover:bg-bim-successSoft hover:text-bim-success";

const MAX_MODEL_CHIPS = 3;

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

  const revitIds = elementRefs.filter(ref => ref.idKind !== "ifcExpress").map(ref => ref.elementId);
  const totalCount = allIds.length;
  const canSearch = totalCount >= 4;
  const q = search.trim().toLowerCase();

  const filteredGroups = groups
    .map((grp) => {
      if (!q) return grp;
      const modelMatches = grp.model.toLowerCase().includes(q) || grp.badge.toLowerCase().includes(q);
      const matchedIds = modelMatches
        ? grp.elementIds
        : grp.elementIds.filter((id) => String(id).includes(q.replace(/^#/, "")));
      return { ...grp, elementIds: matchedIds };
    })
    .filter((grp) => grp.elementIds.length > 0);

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

  // Model chip = "expand + scope to this model" shortcut (search matches model name).
  const handleModelChipClick = (model: string) => {
    setExpanded(true);
    if (canSearch) setSearch(model);
  };

  return (
    <div className="mt-2 overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surfaceAlt">
      {/* Compact header: 1 row / 32px (label + total + model chips + icon actions) */}
      <div className="flex h-8 items-center gap-1.5 px-2">
        <span className="inline-flex shrink-0 items-center gap-1 text-[11px] font-bold leading-none text-bim-ink">
          <Link2 className="h-3.5 w-3.5 shrink-0 text-bim-ink3" strokeWidth={1.9} aria-hidden />
          <span>{isTH ? "ชิ้นงาน" : "Elements"}</span>
        </span>

        <span className="shrink-0 rounded-full bg-bim-infoSoft px-1.5 py-0.5 text-[10px] font-bold leading-none tabular-nums text-bim-info">
          {totalCount}
        </span>

        <span className="shrink-0 whitespace-nowrap text-[9.5px] font-bold leading-none text-bim-ink3">
          · {groups.length} {isTH ? "โมเดล" : "models"}
        </span>

        <span className="flex min-w-0 flex-1 items-center justify-end gap-1 overflow-hidden">
          {groups.slice(0, MAX_MODEL_CHIPS).map((grp) => (
            <RichTooltip
              key={grp.model}
              className="shrink-0"
              align="right"
              title={`${grp.badge} · ${grp.model}`}
              description={
                isTH
                  ? `${grp.elementIds.length} Element ในโมเดลนี้ — คลิกเพื่อขยายและกรองเฉพาะโมเดลนี้`
                  : `${grp.elementIds.length} element(s) — click to expand & scope to this model`
              }
              hint={isTH ? "เลือกโมเดลเพื่อดูรหัสชิ้นงาน" : "Select a model to see its element IDs."}
            >
              <button
                type="button"
                onClick={() => handleModelChipClick(grp.model)}
                aria-label={`${grp.badge} ${grp.model} (${grp.elementIds.length})`}
                className="inline-flex cursor-pointer items-center gap-1 rounded-full border border-bim-line bg-bim-surface px-1.5 py-0.5 text-[10px] font-bold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <span className={`shrink-0 rounded px-1 text-[9px] font-bold leading-[1.5] ${BADGE_STYLE[grp.tone]}`}>
                  {grp.badge}
                </span>
                <b className="tabular-nums text-bim-ink">{grp.elementIds.length}</b>
              </button>
            </RichTooltip>
          ))}
          {groups.length > MAX_MODEL_CHIPS && (
            <RichTooltip layout="contents" title={isTH ? "ดูโมเดลเพิ่มเติม" : "More models"}
              description={isTH ? "ขยายรายการโมเดลอ้างอิง" : "Expand the list of model references."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setExpanded(true)}
                aria-label={
                  isTH
                    ? `แสดงอีก ${groups.length - MAX_MODEL_CHIPS} โมเดล`
                    : `Show ${groups.length - MAX_MODEL_CHIPS} more model(s)`
                }
                className="inline-flex shrink-0 cursor-pointer items-center rounded-full border border-dashed border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[9.5px] font-bold tabular-nums text-bim-ink3 transition-colors duration-150 hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                +{groups.length - MAX_MODEL_CHIPS}
              </button>
            </RichTooltip>
          )}
        </span>

        <RichTooltip
          className="shrink-0"
          align="right"
          title={isTH ? "คัดลอก Element ID ทั้งหมด" : "Copy all Element IDs"}
          description={
            isTH
              ? `${totalCount} ID สำหรับวางใน Revit → Select by ID`
              : `${totalCount} ID(s) to paste into Revit → Select by ID`
          }
          hint={isTH ? "คั่นด้วยจุลภาค พร้อมวางในช่อง Select by ID" : "Comma-separated, ready for Select by ID"}
        >
          <button
            type="button"
            onClick={() => void triggerCopy(revitIds, "all")}
            aria-label={isTH ? "คัดลอก Element ID ทั้งหมด" : "Copy all Element IDs"}
            className={`${copiedKey === "all" ? `${ICON_BTN}${ICON_BTN_OK}` : ICON_BTN}`}
          >
            {copiedKey === "all" ? (
              <Check className="h-3.5 w-3.5" strokeWidth={2.4} aria-hidden />
            ) : (
              <Copy className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
            )}
          </button>
        </RichTooltip>

        <RichTooltip
          className="shrink-0"
          align="right"
          title={
            expanded
              ? isTH
                ? "ย่อรายการ"
                : "Collapse list"
              : isTH
                ? "แสดง Element ID ทั้งหมด"
                : "Show all Element IDs"
          }
          description={
            isTH
              ? `${groups.length} โมเดล · ${totalCount} ID — คลิกชิปโมเดลเพื่อกรองเฉพาะโมเดล`
              : `${groups.length} model(s) · ${totalCount} ID(s) — click a model chip to scope`
          }
          hint={isTH ? "ดูรายการแยกตามโมเดลเพื่อค้นหาชิ้นงาน" : "Group references by model to find an element."}
        >
          <button
            type="button"
            onClick={() => setExpanded((v) => !v)}
            aria-expanded={expanded}
            aria-label={isTH ? "แสดง/ซ่อนรายการ Element ID" : "Toggle Element ID list"}
            className={ICON_BTN}
          >
            <ChevronDown
              className={`h-3.5 w-3.5 transition-transform duration-150 ${expanded ? "rotate-180" : ""}`}
              strokeWidth={1.9}
              aria-hidden
            />
          </button>
        </RichTooltip>
      </div>

      {/* Expanded: filter + per-model ID chips */}
      {expanded && (
        <div className="space-y-1.5 border-t border-bim-line bg-bim-surface p-2">
          {canSearch && (
            <div className="relative">
              <Search
                className="pointer-events-none absolute left-2 top-1/2 h-3 w-3 -translate-y-1/2 text-bim-ink3"
                strokeWidth={2}
                aria-hidden
              />
              <input
                type="text"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder={
                  isTH ? "ค้นหา #ElementID หรือชื่อโมเดล..." : "Filter #ElementID or model..."
                }
                aria-label={isTH ? "กรอง Element ID หรือชื่อโมเดล" : "Filter element ID or model"}
                className="h-7 w-full rounded border border-bim-lineStrong bg-bim-surfaceAlt pl-6 pr-14 text-[11px] text-bim-ink placeholder:text-bim-ink3 focus:border-bim-brand focus:bg-bim-surface focus:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              />
              {search && (
                <RichTooltip layout="contents" title={isTH ? "ล้างคำค้นชิ้นงาน" : "Clear element search"}
                  description={isTH ? "แสดงโมเดลและชิ้นงานอ้างอิงทั้งหมดอีกครั้ง" : "Show all model and element references again."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => setSearch("")}
                    className="absolute right-1 top-1/2 h-5 -translate-y-1/2 cursor-pointer rounded px-1.5 text-[9.5px] font-bold text-bim-ink3 transition-colors duration-150 hover:bg-bim-surfaceAlt hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    {isTH ? "ล้าง" : "Clear"}
                  </button>
                </RichTooltip>
              )}
            </div>
          )}
          {filteredGroups.length === 0 ? (
            <div className="py-2 text-center text-[11px] text-bim-ink3">
              {isTH ? "ไม่พบ #ElementID ที่ตรงกับคำค้นหา" : "No matching Element IDs"}
            </div>
          ) : (
            filteredGroups.map((grp) => {
              const copyKey = `grp:${grp.model}`;
              const isCopiedGroup = copiedKey === copyKey;
              return (
                <div key={grp.model} className="rounded-md border border-bim-line bg-bim-rowAlt p-1.5">
                  <div className="mb-1 flex items-center gap-1.5">
                    <span className={`shrink-0 rounded px-1.5 py-0.5 text-[9.5px] font-bold ${BADGE_STYLE[grp.tone]}`}>
                      {grp.badge}
                    </span>
                    <span className="min-w-0 flex-1 truncate text-[10.5px] font-bold text-bim-ink" title={grp.model}>
                      {grp.model}
                    </span>
                    <span className="shrink-0 text-[10px] font-bold tabular-nums text-bim-ink3">
                      ({grp.elementIds.length})
                    </span>
                    <RichTooltip
                      className="shrink-0"
                      align="right"
                      title={isTH ? "คัดลอก ID ของโมเดลนี้" : "Copy this model's IDs"}
                      description={`${grp.elementIds.length} ID · ${grp.model}`}
                      hint={isTH ? "วางรหัสในหน้าต่าง Select by ID ของ Revit" : "Paste these IDs into Revit’s Select by ID dialog."}
                    >
                      <button
                        type="button"
                        onClick={() => void triggerCopy(elementRefs.filter(ref => ref.idKind !== "ifcExpress" && ref.model === grp.model).map(ref => ref.elementId), copyKey)}
                        aria-label={
                          isTH
                            ? `คัดลอก ${grp.elementIds.length} ID ของ ${grp.model}`
                            : `Copy ${grp.elementIds.length} ID(s) of ${grp.model}`
                        }
                        className={`inline-flex h-6 w-6 shrink-0 cursor-pointer items-center justify-center rounded border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                          isCopiedGroup
                            ? "border-bim-success bg-bim-successSoft text-bim-success"
                            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark"
                        }`}
                      >
                        {isCopiedGroup ? (
                          <Check className="h-3 w-3" strokeWidth={2.4} aria-hidden />
                        ) : (
                          <Copy className="h-3 w-3" strokeWidth={2} aria-hidden />
                        )}
                      </button>
                    </RichTooltip>
                  </div>

                  <div className="flex flex-wrap gap-1">
                    {Array.from(new Map(elementRefs
                      .filter(ref => ((ref.model || "").trim() || "Unknown Model") === grp.model && grp.elementIds.includes(ref.elementId))
                      .map(ref => [`${ref.idKind ?? "revit"}:${ref.ifcGlobalId ?? ref.elementId}`, ref])).values()).map((ref) => {
                      const id = ref.elementId;
                      const isIfc = ref.idKind === "ifcExpress";
                      const singleKey = `id:${grp.model}:${ref.idKind ?? "revit"}:${ref.ifcGlobalId ?? id}`;
                      const isCopied = copiedKey === singleKey;
                      return (
                        <RichTooltip
                          key={singleKey}
                          align="left"
                          title={isIfc ? `IFC #${id}` : `#${id}`}
                          description={
                            isIfc ? (isTH ? "ซูมไปที่ชิ้นงาน IFC" : "Focus this IFC element in 3D") : isTH
                              ? `คลิกเพื่อซูมใน 3D + คัดลอก ID (${grp.model})`
                              : `Click to focus in 3D & copy (${grp.model})`
                          }
                          hint={isIfc ? (isTH ? "ใช้รหัสชิ้นงานในโมเดล IFC" : "Uses the element identifier in the IFC model.") : isTH ? "ระบบจะคัดลอกรหัสชิ้นงานไปยังคลิปบอร์ดด้วย" : "The element ID is also copied to the clipboard."}
                        >
                          <button
                            type="button"
                            onClick={() => {
                              if (!isIfc) void triggerCopy([id], singleKey);
                              onFocusElement?.(id, ref.model, ref);
                            }}
                            className={`${ID_CHIP}${isCopied ? ` ${ID_CHIP_OK}` : ""}`}
                          >
                            {isCopied && <Check className="h-2.5 w-2.5" strokeWidth={2.6} aria-hidden />}
                            {isIfc ? `IFC #${id}` : `#${id}`}
                          </button>
                        </RichTooltip>
                      );
                    })}
                  </div>
                </div>
              );
            })
          )}
          <div className="flex items-start gap-1 text-[10px] leading-snug text-bim-ink3">
            <Lightbulb className="mt-px h-3 w-3 shrink-0 text-bim-brandDark" strokeWidth={2} aria-hidden />
            <span>
              {isTH
                ? "คลิก #ID เพื่อซูมโฟกัสใน 3D + คัดลอก หรือคัดลอกทั้งชุดด้วยปุ่ม Copy แล้ววางใน Revit → Select by ID"
                : "Click any #ID to focus in 3D & copy, or copy the whole set and paste into Revit → Select by ID."}
            </span>
          </div>
        </div>
      )}
    </div>
  );
}
