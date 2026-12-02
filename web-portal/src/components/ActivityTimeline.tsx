"use client";

import React, { useState } from "react";
import type { IssueTimelineEntry } from "@/lib/types";

interface ActivityTimelineProps {
  entries: IssueTimelineEntry[];
  lang: "th" | "en";
  canComment?: boolean;
  onPostComment: (body: string) => void;
}

function renderMentions(text: string) {
  const parts = text.split(/(@[A-Za-z0-9_.ก-๙]+(?:\s+[A-Za-zก-๙]\.?)?)/g);
  return parts.map((part, idx) =>
    part.startsWith("@") ? (
      <span
        key={idx}
        className="rounded bg-bim-brandSoft px-1 font-bold text-bim-brandDark"
      >
        {part}
      </span>
    ) : (
      <React.Fragment key={idx}>{part}</React.Fragment>
    )
  );
}

const CAT_STYLES: Record<
  IssueTimelineEntry["category"],
  { border: string; bg: string; badgeBg: string; badgeFg: string }
> = {
  COMMENT: {
    border: "border-l-bim-brand border-[#C7DDF6]",
    bg: "bg-[#F7FAFF]",
    badgeBg: "bg-bim-brandSoft",
    badgeFg: "text-bim-brandDark",
  },
  STATUS: {
    border: "border-l-bim-warn border-[#F3DEC0]",
    bg: "bg-[#FFFDF8]",
    badgeBg: "bg-bim-warnSoft",
    badgeFg: "text-bim-warn",
  },
  MEDIA: {
    border: "border-l-bim-info border-[#C7E8EF]",
    bg: "bg-[#F7FCFD]",
    badgeBg: "bg-bim-infoSoft",
    badgeFg: "text-bim-info",
  },
  UPDATE: {
    border: "border-l-slate-500 border-bim-lineStrong",
    bg: "bg-bim-surfaceAlt",
    badgeBg: "bg-bim-neutralSoft",
    badgeFg: "text-bim-ink2",
  },
  CREATED: {
    border: "border-l-bim-success border-[#C4E8CE]",
    bg: "bg-[#F6FCF8]",
    badgeBg: "bg-bim-successSoft",
    badgeFg: "text-bim-success",
  },
};

function formatTimestamp(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) {
    return iso.slice(11, 16) || "Now";
  }
  const dd = String(d.getDate()).padStart(2, "0");
  const mm = String(d.getMonth() + 1).padStart(2, "0");
  const hh = String(d.getHours()).padStart(2, "0");
  const min = String(d.getMinutes()).padStart(2, "0");
  return `${dd}/${mm} ${hh}:${min}`;
}

export function ActivityTimeline({ entries, lang, canComment = true, onPostComment }: ActivityTimelineProps) {
  const [filter, setFilter] = useState<"all" | "comments" | "changes">("all");
  const [draft, setDraft] = useState("");
  const isTH = lang === "th";

  const visible = entries.filter((e) => {
    if (filter === "comments") return e.category === "COMMENT";
    if (filter === "changes") return e.category !== "COMMENT";
    return true;
  });

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = draft.trim();
    if (!trimmed) return;
    onPostComment(trimmed);
    setDraft("");
  };

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <span className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
          {isTH ? `ไทม์ไลน์กิจกรรม Option A+B (${visible.length})` : `Activity Timeline Option A+B (${visible.length})`}
        </span>
        <div className="flex items-center gap-1">
          {(["all", "comments", "changes"] as const).map((mode) => (
            <button
              key={mode}
              type="button"
              onClick={() => setFilter(mode)}
              className={`rounded-full border px-2 py-0.5 text-[10px] font-bold ${
                filter === mode
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              {mode === "all"
                ? isTH
                  ? "ทั้งหมด"
                  : "All"
                : mode === "comments"
                  ? isTH
                    ? "ความคิดเห็น"
                    : "Comments"
                  : isTH
                    ? "สถานะ & ประวัติ"
                    : "Changes"}
            </button>
          ))}
        </div>
      </div>

      <div className="space-y-1.5">
        {visible.map((ev) => {
          const st = CAT_STYLES[ev.category];
          const timeText = formatTimestamp(ev.occurredAtUtc);
          return (
            <div key={ev.id} className={`rounded border border-l-[3px] p-2 ${st.border} ${st.bg}`}>
              <div className="flex items-start justify-between gap-2">
                <div className="flex min-w-0 flex-wrap items-center gap-1.5">
                  <span className={`rounded px-1.5 py-0.5 text-[9.5px] font-bold ${st.badgeBg} ${st.badgeFg}`}>
                    {ev.category}
                  </span>
                  <div className="text-[11.5px] font-semibold text-bim-ink">
                    {ev.category === "COMMENT" && renderMentions(ev.commentBody ?? "")}
                    {ev.category === "STATUS" && (
                      <span>
                        <span className="text-bim-ink2">{ev.previousValue || "Open"}</span> →{" "}
                        <span className="font-bold text-bim-brandDark">{ev.newValue || "InReview"}</span>
                      </span>
                    )}
                    {ev.category === "UPDATE" && (
                      <span>
                        {ev.fieldName}:{" "}
                        {ev.previousValue ? (
                          <>
                            <span className="line-through text-bim-ink3">{ev.previousValue}</span> →{" "}
                          </>
                        ) : ev.fieldName?.toLowerCase() === "assignee" ? (
                          <>
                            <span className="line-through text-bim-ink3">Unassigned</span> →{" "}
                          </>
                        ) : null}
                        {ev.newValue ? (
                          <span className="rounded bg-bim-brandSoft px-1 font-bold text-bim-brandDark">{ev.newValue}</span>
                        ) : (
                          <span className="italic text-bim-ink3">({isTH ? "ลบออก" : "cleared"})</span>
                        )}
                      </span>
                    )}
                    {ev.category === "MEDIA" && (isTH ? "แนบรูปภาพ / Viewpoint ล่าสุด" : `Media updated (${ev.fieldName || "Images"})`)}
                    {ev.category === "CREATED" && (isTH ? "สร้างประเด็นใหม่" : "Created issue")}
                  </div>
                </div>
                <span className="shrink-0 text-[10px] font-semibold text-bim-ink3">{timeText}</span>
              </div>
              <div className="mt-1 text-[10.5px] font-medium text-bim-ink2">👤 {ev.actor || "Team"}</div>
            </div>
          );
        })}
      </div>

      {canComment ? (
        <form onSubmit={handleSubmit} className="mt-2 flex gap-1.5">
          <input
            type="text"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder={isTH ? "พิมพ์คอมเมนต์หรือ @Mention..." : "Write a comment or @Mention..."}
            className="h-7 flex-1 rounded border border-bim-lineStrong px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
          />
          <button
            type="submit"
            className="h-7 rounded bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark"
          >
            {isTH ? "ส่ง" : "Post"}
          </button>
        </form>
      ) : (
        <div className="mt-2 rounded border border-bim-line bg-bim-surfaceAlt px-2.5 py-1.5 text-center text-[10.5px] font-medium text-bim-ink3">
          👁 {isTH ? "โหมดอ่านอย่างเดียว — ไม่สามารถส่งคอมเมนต์ได้" : "Read-only access — commenting disabled"}
        </div>
      )}
    </div>
  );
}
