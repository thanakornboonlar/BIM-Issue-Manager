import type { IssueTimelineEntry } from "./types";

export const DEFAULT_VISIBLE_TIMELINE_COUNT = 4;

const MEDIA_MERGE_WINDOW_MS = 10 * 60 * 1000;
const CHANGE_MERGE_WINDOW_MS = 5 * 60 * 1000;

export interface ConsolidatedTimelineEntry extends IssueTimelineEntry {
  groupedCount: number;
}

function sameActor(a?: string, b?: string): boolean {
  return (a ?? "").trim().toLowerCase() === (b ?? "").trim().toLowerCase();
}

function withinTimeWindow(aIso: string, bIso: string, maxDiffMs: number): boolean {
  const aMs = Date.parse(aIso);
  const bMs = Date.parse(bIso);
  if (!Number.isFinite(aMs) || !Number.isFinite(bMs)) return false;
  return Math.abs(aMs - bMs) <= maxDiffMs;
}

export function consolidateTimelineEntries(
  entries: IssueTimelineEntry[]
): ConsolidatedTimelineEntry[] {
  const out: ConsolidatedTimelineEntry[] = [];

  for (const curr of entries) {
    const prev = out.length > 0 ? out[out.length - 1] : null;

    if (
      prev &&
      prev.category === "MEDIA" &&
      curr.category === "MEDIA" &&
      sameActor(prev.actor, curr.actor) &&
      withinTimeWindow(prev.occurredAtUtc, curr.occurredAtUtc, MEDIA_MERGE_WINDOW_MS)
    ) {
      prev.groupedCount += 1;
      continue;
    }

    if (
      prev &&
      prev.category === "STATUS" &&
      curr.category === "STATUS" &&
      sameActor(prev.actor, curr.actor) &&
      withinTimeWindow(prev.occurredAtUtc, curr.occurredAtUtc, CHANGE_MERGE_WINDOW_MS) &&
      (prev.previousValue ?? "").trim() === (curr.newValue ?? "").trim()
    ) {
      prev.previousValue = curr.previousValue;
      prev.groupedCount += 1;
      continue;
    }

    if (
      prev &&
      prev.category === "UPDATE" &&
      curr.category === "UPDATE" &&
      sameActor(prev.actor, curr.actor) &&
      (prev.fieldName ?? "").trim() !== "" &&
      (prev.fieldName ?? "").trim().toLowerCase() ===
        (curr.fieldName ?? "").trim().toLowerCase() &&
      withinTimeWindow(prev.occurredAtUtc, curr.occurredAtUtc, CHANGE_MERGE_WINDOW_MS)
    ) {
      prev.previousValue = curr.previousValue;
      prev.groupedCount += 1;
      continue;
    }

    out.push({
      ...curr,
      groupedCount: 1,
    });
  }

  return out;
}

export interface TextMentionPart {
  text: string;
  isMention: boolean;
}

const FALLBACK_MENTION_AT_START =
  /^@[A-Za-z0-9_.ก-๙]+(?:\s+[A-Z][A-Za-z0-9_.]*)?/;

export function splitMentionTokens(
  text: string,
  memberNames: string[] = []
): TextMentionPart[] {
  if (!text) return [];

  const uniqueNames = Array.from(
    new Set(memberNames.map((n) => n.trim()).filter(Boolean))
  ).sort((a, b) => b.length - a.length);

  const lowerText = text.toLowerCase();
  const out: TextMentionPart[] = [];
  let cursor = 0;
  let searchFrom = 0;

  while (searchFrom < text.length) {
    const atIdx = text.indexOf("@", searchFrom);
    if (atIdx < 0) break;

    // Guard against email addresses (e.g. foo@bar.com)
    if (atIdx > 0 && !/[\s(\["']/.test(text[atIdx - 1])) {
      searchFrom = atIdx + 1;
      continue;
    }

    let matchedToken = "";

    // 1. Try known teammate display names (longest-first, case-insensitive)
    for (const name of uniqueNames) {
      const candidateLen = 1 + name.length;
      if (atIdx + candidateLen > text.length) continue;
      if (lowerText.slice(atIdx + 1, atIdx + candidateLen) === name.toLowerCase()) {
        const afterIdx = atIdx + candidateLen;
        if (afterIdx === text.length || /[\s.,!?;:)\]"'ก-๙]/.test(text[afterIdx])) {
          matchedToken = text.slice(atIdx, candidateLen + atIdx);
          break;
        }
      }
    }

    // 2. Fallback to heuristic token match (case-sensitive on 2nd uppercase surname token)
    if (!matchedToken) {
      const m = FALLBACK_MENTION_AT_START.exec(text.slice(atIdx));
      if (m) {
        matchedToken = m[0];
      }
    }

    if (!matchedToken) {
      searchFrom = atIdx + 1;
      continue;
    }

    if (atIdx > cursor) {
      out.push({ text: text.slice(cursor, atIdx), isMention: false });
    }
    out.push({ text: matchedToken, isMention: true });
    cursor = atIdx + matchedToken.length;
    searchFrom = cursor;
  }

  if (cursor < text.length) {
    out.push({ text: text.slice(cursor), isMention: false });
  }

  return out;
}
