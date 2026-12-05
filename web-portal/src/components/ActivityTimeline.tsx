"use client";

import React, { useMemo, useRef, useState } from "react";
import { ChevronDown, ChevronUp, Eye, User } from "lucide-react";
import { extractMentionQuery } from "@/lib/issue-permissions";
import {
  consolidateTimelineEntries,
  DEFAULT_VISIBLE_TIMELINE_COUNT,
  splitMentionTokens,
} from "@/lib/timeline-utils";
import type { IssueTimelineEntry, TeamMemberModel } from "@/lib/types";
import { RichTooltip } from "./ui/RichTooltip";

interface ActivityTimelineProps {
  entries: IssueTimelineEntry[];
  lang: "th" | "en";
  teamMembers?: TeamMemberModel[];
  /**
   * Previous (snapshot) mention names that were superseded by the saved profile name in the
   * database. They are still highlighted so older comments keep their @mention chips.
   */
  mentionAliasNames?: string[];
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

export function ActivityTimeline({
  entries,
  lang,
  teamMembers = [],
  mentionAliasNames = [],
}: ActivityTimelineProps) {
  const [filter, setFilter] = useState<"all" | "comments" | "changes">("all");
  const [expanded, setExpanded] = useState(false);
  const isTH = lang === "th";

  const teamMemberNames = useMemo(
    () =>
      Array.from(
        new Set(
          [...teamMembers.map((m) => m.displayName), ...mentionAliasNames]
            .map((n) => (n ?? "").trim())
            .filter(Boolean)
        )
      ),
    [teamMembers, mentionAliasNames]
  );

  const consolidated = useMemo(() => {
    const filtered = entries.filter((e) => {
      if (filter === "comments") return e.category === "COMMENT";
      if (filter === "changes") return e.category !== "COMMENT";
      return true;
    });
    return consolidateTimelineEntries(filtered);
  }, [entries, filter]);

  const hasOverflow = consolidated.length > DEFAULT_VISIBLE_TIMELINE_COUNT;
  const visible = expanded
    ? consolidated
    : consolidated.slice(0, DEFAULT_VISIBLE_TIMELINE_COUNT);
  const hiddenCount = Math.max(0, consolidated.length - visible.length);

  return (
    <div className="rounded-md border border-bim-line bg-bim-surface p-2.5">
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <span className="text-[10.5px] font-bold uppercase tracking-wide text-bim-ink3">
          {isTH
            ? `ประวัติกิจกรรม (${consolidated.length})`
            : `Activity Timeline (${consolidated.length})`}
        </span>
        <div className="flex items-center gap-1">
          {(["all", "comments", "changes"] as const).map((mode) => (
            <RichTooltip layout="contents" key={mode} title={isTH ? "กรองกิจกรรม" : "Filter timeline"}
              description={isTH ? "แสดงรายการกิจกรรมตามหมวดที่เลือก" : "Show entries in this activity category."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => {
                  setFilter(mode);
                  setExpanded(false);
                }}
                className={`cursor-pointer rounded-full border px-2 py-0.5 text-[10px] font-bold transition-colors ${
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
            </RichTooltip>
          ))}
        </div>
      </div>

      <div className="space-y-1.5">
        {visible.map((ev) => {
          const st = CAT_STYLES[ev.category];
          const timeText = formatTimestamp(ev.occurredAtUtc);
          return (
            <div
              key={ev.id}
              className={`rounded border border-l-[3px] px-2.5 py-1.5 ${st.border} ${st.bg}`}
            >
              <div className="flex items-start justify-between gap-2">
                <div className="flex min-w-0 flex-wrap items-center gap-1.5">
                  <span
                    className={`rounded px-1.5 py-0.5 text-[9.5px] font-bold ${st.badgeBg} ${st.badgeFg}`}
                  >
                    {ev.category}
                  </span>
                  <div className="min-w-0 text-[11.5px] font-semibold text-bim-ink">
                    {ev.category === "COMMENT" &&
                      splitMentionTokens(ev.commentBody ?? "", teamMemberNames).map(
                        (part, idx) =>
                          part.isMention ? (
                            <span
                              key={idx}
                              className="rounded bg-bim-brandSoft px-1 font-bold text-bim-brandDark"
                            >
                              {part.text}
                            </span>
                          ) : (
                            <React.Fragment key={idx}>{part.text}</React.Fragment>
                          )
                      )}
                    {ev.category === "STATUS" && (
                      <span className="inline-flex flex-wrap items-center gap-1">
                        <span className="text-bim-ink2">{ev.previousValue || "Open"}</span>
                        <span>→</span>
                        <span className="font-bold text-bim-brandDark">
                          {ev.newValue || "InReview"}
                        </span>
                        {ev.groupedCount > 1 && (
                          <span className="rounded bg-bim-warnSoft px-1 py-0.5 text-[9.5px] font-bold text-bim-warn">
                            {ev.groupedCount} {isTH ? "ขั้น" : "steps"}
                          </span>
                        )}
                      </span>
                    )}
                    {ev.category === "UPDATE" && (
                      <span>
                        {ev.fieldName}:{" "}
                        {ev.previousValue ? (
                          <>
                            <span className="line-through text-bim-ink3">
                              {ev.previousValue}
                            </span>{" "}
                            →{" "}
                          </>
                        ) : ev.fieldName?.toLowerCase() === "assignee" ? (
                          <>
                            <span className="line-through text-bim-ink3">Unassigned</span> →{" "}
                          </>
                        ) : null}
                        {ev.newValue ? (
                          <span className="rounded bg-bim-brandSoft px-1 font-bold text-bim-brandDark">
                            {ev.newValue}
                          </span>
                        ) : (
                          <span className="italic text-bim-ink3">
                            ({isTH ? "ลบออก" : "cleared"})
                          </span>
                        )}
                        {ev.groupedCount > 1 && (
                          <span className="ml-1 rounded bg-bim-neutralSoft px-1 py-0.5 text-[9.5px] font-bold text-bim-ink2">
                            ×{ev.groupedCount}
                          </span>
                        )}
                      </span>
                    )}
                    {ev.category === "MEDIA" &&
                      (ev.groupedCount > 1
                        ? isTH
                          ? `แนบรูปภาพ / Viewpoint (×${ev.groupedCount})`
                          : `${ev.groupedCount} media updates (${ev.fieldName || "Images"})`
                        : isTH
                          ? "แนบรูปภาพ / Viewpoint ล่าสุด"
                          : `Media updated (${ev.fieldName || "Images"})`)}
                    {ev.category === "CREATED" &&
                      (isTH ? "สร้างประเด็นใหม่" : "Created issue")}
                  </div>
                </div>
                <span className="shrink-0 font-mono text-[10px] font-semibold tabular-nums text-bim-ink3">
                  {timeText}
                </span>
              </div>
              <div className="mt-1 flex items-center gap-1 text-[10.5px] font-medium text-bim-ink2">
                <User className="h-3 w-3 shrink-0 text-bim-ink3" strokeWidth={2} />
                <span className="truncate">{ev.actor || "Team"}</span>
              </div>
            </div>
          );
        })}

        {visible.length === 0 && (
          <div className="rounded border border-dashed border-bim-line bg-bim-surfaceAlt/50 px-3 py-2 text-center text-[11px] text-bim-ink3">
            {isTH ? "ยังไม่มีประวัติในหมวดนี้" : "No timeline entries in this filter"}
          </div>
        )}
      </div>

      {hasOverflow && (
        <RichTooltip layout="contents" title={isTH ? "ขยายรายการกิจกรรม" : "Expand timeline"}
          description={isTH ? "แสดงรายการกิจกรรมเพิ่มขึ้นหรือน้อยลง" : "Show more or fewer timeline entries."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            onClick={() => setExpanded((v) => !v)}
            className="mt-2 flex h-7 w-full cursor-pointer items-center justify-center gap-1 rounded border border-bim-lineStrong bg-bim-surfaceAlt text-[11px] font-semibold text-bim-brandDark transition-colors hover:border-bim-brand hover:bg-bim-brandSoft"
          >
            {expanded ? (
              <>
                <ChevronUp className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                <span>
                  {isTH
                    ? `ย่อรายการ (แสดง ${DEFAULT_VISIBLE_TIMELINE_COUNT} ล่าสุด)`
                    : `Show less (latest ${DEFAULT_VISIBLE_TIMELINE_COUNT})`}
                </span>
              </>
            ) : (
              <>
                <ChevronDown className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                <span>
                  {isTH
                    ? `แสดงเพิ่มเติม (อีก ${hiddenCount} รายการ)`
                    : `Show more (${hiddenCount} more)`}
                </span>
              </>
            )}
          </button>
        </RichTooltip>
      )}
    </div>
  );
}

interface IssueCommentComposerProps {
  lang: ActivityTimelineProps["lang"];
  canComment: boolean;
  teamMembers: TeamMemberModel[];
  onPostComment: (body: string) => void;
}

export function IssueCommentComposer({
  lang,
  canComment,
  teamMembers,
  onPostComment,
}: IssueCommentComposerProps) {
  const isTH = lang === "th";
  const [draft, setDraft] = useState("");
  const [mentionIdx, setMentionIdx] = useState(0);
  const inputRef = useRef<HTMLInputElement | null>(null);

  const mentionQuery = useMemo(() => extractMentionQuery(draft), [draft]);
  const mentionSuggestions = useMemo(() => {
    if (mentionQuery === null) return [];
    const q = mentionQuery.trim().toLowerCase();
    return teamMembers
      .filter((m) => {
        if (!q) return true;
        return (
          m.displayName.toLowerCase().includes(q) ||
          m.disciplineCode.toLowerCase().includes(q) ||
          m.role.toLowerCase().includes(q)
        );
      })
      .slice(0, 6);
  }, [mentionQuery, teamMembers]);

  const insertMention = (member: TeamMemberModel) => {
    const nextDraft = draft.replace(/@([^\s@]*)$/, `@${member.displayName} `);
    setDraft(nextDraft);
    setMentionIdx(0);
    inputRef.current?.focus();
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = draft.trim();
    if (!trimmed) return;
    onPostComment(trimmed);
    setDraft("");
  };

  return (
    <div className="relative z-20 shrink-0 border-t border-bim-line bg-bim-surface px-3 py-2">
      {canComment ? (
        <div className="relative">
          {mentionSuggestions.length > 0 && (
            <div className="absolute bottom-full left-0 right-12 z-30 mb-1 max-h-48 overflow-y-auto rounded-lg border border-bim-lineStrong bg-bim-surface p-1 shadow-lg">
              <div className="border-b border-bim-line px-2 py-1 text-[9.5px] font-bold uppercase tracking-wide text-bim-ink3">
                {isTH ? "เลือกทีมเพื่อ @Mention" : "Pick teammate to @Mention"}
              </div>
              {mentionSuggestions.map((m, idx) => (
                <RichTooltip layout="contents" key={`${m.displayName}-${m.email}`} title={isTH ? "กล่าวถึงสมาชิก" : "Mention team member"}
                  description={isTH ? "แทรกชื่อสมาชิกคนนี้ในความคิดเห็น" : "Insert this team member into the comment."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onMouseDown={(ev) => {
                      ev.preventDefault();
                      insertMention(m);
                    }}
                    className={`flex w-full cursor-pointer items-center justify-between gap-2 rounded px-2 py-1 text-left text-[11px] ${
                      idx === mentionIdx
                        ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                        : "text-bim-ink hover:bg-bim-surfaceAlt"
                    }`}
                  >
                    <span className="truncate">
                      <b>@{m.displayName}</b>{" "}
                      <span className="text-[10px] text-bim-ink3">· {m.role}</span>
                    </span>
                    {m.disciplineCode && (
                      <span className="shrink-0 rounded bg-bim-brandSoft px-1.5 py-0.5 text-[9px] font-bold text-bim-brandDark">
                        [{m.disciplineCode}]
                      </span>
                    )}
                  </button>
                </RichTooltip>
              ))}
            </div>
          )}

          <form onSubmit={handleSubmit} className="flex gap-1.5">
            <input
              ref={inputRef}
              type="text"
              aria-label={isTH ? "เขียนคอมเมนต์" : "Write a comment"}
              value={draft}
              onChange={(e) => {
                setDraft(e.target.value);
                setMentionIdx(0);
              }}
              onKeyDown={(e) => {
                if (mentionSuggestions.length === 0) return;
                if (e.key === "ArrowDown") {
                  e.preventDefault();
                  setMentionIdx((i) => (i + 1) % mentionSuggestions.length);
                } else if (e.key === "ArrowUp") {
                  e.preventDefault();
                  setMentionIdx(
                    (i) => (i - 1 + mentionSuggestions.length) % mentionSuggestions.length
                  );
                } else if (e.key === "Enter" || e.key === "Tab") {
                  e.preventDefault();
                  const chosen = mentionSuggestions[mentionIdx] ?? mentionSuggestions[0];
                  if (chosen) insertMention(chosen);
                } else if (e.key === "Escape") {
                  e.preventDefault();
                  setDraft((d) => d.replace(/@([^\s@]*)$/, "$1"));
                }
              }}
              placeholder={
                isTH
                  ? "พิมพ์ @ เพื่อแท็กทีม หรือเขียนคอมเมนต์..."
                  : "Type @ to mention teammate or comment..."
              }
              className="h-8 min-w-0 flex-1 rounded border border-bim-lineStrong px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
            />
            <RichTooltip
              title={isTH ? "ส่งคอมเมนต์" : "Post comment"}
              description={isTH ? "เพิ่มข้อความในประวัติกิจกรรมของ Issue นี้" : "Add a message to this issue’s activity timeline"}
              hint={isTH ? "กด Enter เพื่อส่งเมื่อปิดรายการ @Mention" : "Press Enter to send when the mention list is closed"}
              side="top"
              align="right"
            >
              <button
                type="submit"
                className="h-8 cursor-pointer rounded bg-bim-brand px-3 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                {isTH ? "ส่ง" : "Post"}
              </button>
            </RichTooltip>
          </form>
        </div>
      ) : (
        <div className="flex items-center justify-center gap-1.5 rounded border border-bim-line bg-bim-surfaceAlt px-2.5 py-1.5 text-[10.5px] font-medium text-bim-ink3">
          <Eye className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
          <span>
            {isTH
              ? "โหมดอ่านอย่างเดียว — ไม่สามารถส่งคอมเมนต์ได้"
              : "Read-only access — commenting disabled"}
          </span>
        </div>
      )}
    </div>
  );
}
