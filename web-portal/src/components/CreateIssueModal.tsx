"use client";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Check, PenLine, Plus, RotateCcw, Sparkles, User, Users, X } from "lucide-react";
import { ClashButton, tr, type Language } from "./ClashControls";
import { ImageMarkupEditor } from "./ui/ImageMarkupEditor";
import { PresetComboBox } from "./ui/PresetComboBox";
import {
  ALL_ISSUE_SUBTYPE_PRESETS,
  ISSUE_TYPE_PRESETS,
  getIssueSubtypePresets,
} from "@/lib/issue-presets";
import type { MemberPickerOption } from "@/lib/clash-workspace";
import type { BimCustomFieldDefinition, BimIssueModel, IssuePriority, IssueStatus } from "@/lib/types";

/** Values a clash draft received from a matching Auto-Assign Rule (shown until the user edits them). */
export interface ClashAutoAssignPrefill {
  pattern: string;
  assignee?: string;
  priority?: IssuePriority;
}

export const ISSUE_TYPE_SUGGESTIONS: string[] = [...ISSUE_TYPE_PRESETS];

export const ISSUE_SUBTYPE_SUGGESTIONS: string[] = [...ALL_ISSUE_SUBTYPE_PRESETS];

export const ISSUE_STATUS_OPTIONS: IssueStatus[] = [
  "Open",
  "InProgress",
  "Pending",
  "InReview",
  "Closed",
];

export const ROOT_CAUSE_PRESETS = [
  "Design Conflict",
  "Modeling Error",
  "Missing Information",
  "Code / Clearance",
  "Field Condition",
  "Late Design Change",
];

export function CreateIssueModal({
  draft,
  lang,
  onCancel,
  onSave,
  penetration,
  alternateSnapshot,
  memberOptions = [],
  rootCauseOptions = [],
  customFieldDefinitions = [],
  autoAssign,
}: {
  draft: BimIssueModel;
  lang: Language;
  onCancel: () => void;
  onSave: (issue: BimIssueModel) => Promise<void>;
  penetration?: number;
  alternateSnapshot?: { labelEn: string; labelTh: string; dataUrl: string };
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
  customFieldDefinitions?: BimCustomFieldDefinition[];
  autoAssign?: ClashAutoAssignPrefill;
}) {
  const [issue, setIssue] = useState(draft),
    [useAlternate, setUseAlternate] = useState(false),
    // Markup can replace either snapshot; the originals stay available for Reset.
    [alternateUrl, setAlternateUrl] = useState(alternateSnapshot?.dataUrl),
    [markupOpen, setMarkupOpen] = useState(false),
    [watcherInput, setWatcherInput] = useState(""),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const el = dialog.current;
    el?.showModal();
    return () => el?.close();
  }, []);
  const th = lang === "th";
  const originalPrimary = draft.images[0]?.dataUrl;
  const shownImage = useAlternate && alternateSnapshot ? alternateUrl : issue.images[0]?.dataUrl;
  const shownIsMarked = useAlternate && alternateSnapshot
    ? alternateUrl !== alternateSnapshot.dataUrl
    : shownImage !== originalPrimary;
  const applyShownImage = (dataUrl: string | undefined) => {
    if (useAlternate && alternateSnapshot) {
      setAlternateUrl(dataUrl);
      return;
    }
    setIssue((prev) =>
      prev.images.length ? { ...prev, images: [{ ...prev.images[0], dataUrl }, ...prev.images.slice(1)] } : prev,
    );
  };
  const assigneeFromRule = Boolean(autoAssign?.assignee) && issue.assignee.trim() === autoAssign?.assignee?.trim();
  const priorityFromRule = Boolean(autoAssign?.priority) && issue.priority === autoAssign?.priority;
  const ruleBadge = (
    <RichTooltip layout="contents" title={th ? "เติมจาก Auto-Assign Rule" : "Filled by Auto-Assign Rule"}
      description={th
        ? `ชื่อการทดสอบ Clash ตรงกับกฎ "${autoAssign?.pattern ?? ""}" จาก team_directory.json`
        : `The clash test name matches the rule "${autoAssign?.pattern ?? ""}" from team_directory.json.`}
      hint={th ? "แก้ไขทับได้ตามต้องการ" : "You can override it."}>
      <span tabIndex={0} className="inline-flex h-5 items-center gap-0.5 rounded-full bg-bim-brandSoft px-1.5 text-[10px] font-bold text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40">
        <Sparkles className="h-3 w-3" strokeWidth={1.9} aria-hidden />
        {th ? "จากกฎ" : "Rule"}
      </span>
    </RichTooltip>
  );

  const mergedRootCauses = useMemo(() => {
    const byKey = new Map<string, string>();
    for (const item of [...rootCauseOptions, ...ROOT_CAUSE_PRESETS]) {
      const trimmed = item.trim();
      if (!trimmed) continue;
      const key = trimmed.toLowerCase();
      if (!byKey.has(key)) byKey.set(key, trimmed);
    }
    return Array.from(byKey.values());
  }, [rootCauseOptions]);

  const matchedAssigneeOption = useMemo(() => {
    const cur = (issue.assignee ?? "").trim().toLowerCase();
    if (!cur) return "";
    return memberOptions.find((m) => m.value.toLowerCase() === cur)?.value ?? "";
  }, [issue.assignee, memberOptions]);

  const matchedRootCauseOption = useMemo(() => {
    const cur = (issue.rootCause ?? "").trim().toLowerCase();
    if (!cur) return "";
    return mergedRootCauses.find((r) => r.toLowerCase() === cur) ?? "";
  }, [issue.rootCause, mergedRootCauses]);

  const watcherSet = useMemo(
    () => new Set((issue.watchers ?? []).map((w) => w.trim().toLowerCase()).filter(Boolean)),
    [issue.watchers],
  );

  const customWatchers = useMemo(() => {
    const memberKeys = new Set(memberOptions.map((m) => m.value.toLowerCase()));
    return (issue.watchers ?? []).filter((w) => {
      const k = w.trim().toLowerCase();
      return k && !memberKeys.has(k);
    });
  }, [issue.watchers, memberOptions]);

  const toggleWatcher = (name: string) => {
    const clean = name.trim();
    if (!clean) return;
    const key = clean.toLowerCase();
    setIssue((prev) => {
      const current = prev.watchers ?? [];
      const exists = current.some((w) => w.trim().toLowerCase() === key);
      return {
        ...prev,
        watchers: exists ? current.filter((w) => w.trim().toLowerCase() !== key) : [...current, clean],
      };
    });
  };

  const addCustomWatcher = () => {
    const clean = watcherInput.trim();
    if (!clean) return;
    const key = clean.toLowerCase();
    setIssue((prev) => {
      const current = prev.watchers ?? [];
      if (current.some((w) => w.trim().toLowerCase() === key)) return prev;
      return { ...prev, watchers: [...current, clean] };
    });
    setWatcherInput("");
  };

  const activeCustomFields = useMemo(
    () =>
      (customFieldDefinitions ?? [])
        .filter((f) => f.isActive && f.id.trim())
        .slice()
        .sort((a, b) => a.displayOrder - b.displayOrder),
    [customFieldDefinitions],
  );

  const setCustomFieldValue = (fieldId: string, rawVal: string) => {
    const key = fieldId.trim().toLowerCase();
    setIssue((prev) => {
      const next = { ...(prev.customFieldValues ?? {}) };
      if (rawVal === "") {
        delete next[key];
      } else {
        next[key] = rawVal;
      }
      return {
        ...prev,
        customFieldValues: Object.keys(next).length > 0 ? next : undefined,
      };
    });
  };

  const field = (
    key: "title" | "startDate" | "dueDate" | "level" | "location",
    en: string,
    thai: string,
    type = "text",
  ) => (
    <label className="grid gap-1 text-xs font-medium text-bim-ink2">
      {th ? thai : en}
      <input
        required={key === "title"}
        type={type}
        className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
        value={issue[key] ?? ""}
        onChange={(e) => setIssue({ ...issue, [key]: e.target.value })}
      />
    </label>
  );
  return createPortal(
    <dialog
      ref={dialog}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) onCancel();
      }}
      aria-labelledby="create-issue-title"
      className="w-[min(38rem,95vw)] max-h-[90dvh] overflow-y-auto rounded-xl border border-bim-line bg-bim-surface p-5 text-bim-ink shadow-xl backdrop:bg-bim-ink/40"
    >
      <form
        className="grid gap-3"
        onSubmit={async (e) => {
          e.preventDefault();
          if (!issue.title.trim() || busy) return;
          setBusy(true);
          try {
            const chosenImage = useAlternate && alternateSnapshot ? alternateUrl : issue.images[0]?.dataUrl;
            const nextImages = issue.images.length
              ? [{ ...issue.images[0], dataUrl: chosenImage }, ...issue.images.slice(1)]
              : issue.images;
            const cleanSubtype = issue.issueSubtype?.trim() || undefined;
            const cleanStartDate = issue.startDate?.trim() || undefined;
            const cleanedCustomFields = issue.customFieldValues
              ? Object.fromEntries(
                  Object.entries(issue.customFieldValues)
                    .map(([k, v]) => [k.trim().toLowerCase(), v.trim()] as const)
                    .filter(([k, v]) => k && v),
                )
              : undefined;
            await onSave({
              ...issue,
              title: issue.title.trim(),
              assignee: issue.assignee.trim(),
              rootCause: issue.rootCause.trim(),
              level: issue.level.trim(),
              location: issue.location.trim(),
              issueSubtype: cleanSubtype,
              startDate: cleanStartDate,
              customFieldValues:
                cleanedCustomFields && Object.keys(cleanedCustomFields).length > 0
                  ? cleanedCustomFields
                  : undefined,
              images: nextImages,
            });
          } catch (err) {
            setError(String(err));
            setBusy(false);
          }
        }}
      >
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="create-issue-title" className="text-sm font-bold text-bim-ink">
            {th ? "สร้างประเด็น BIM" : "Create BIM Issue"}
          </h2>
          <RichTooltip
            layout="contents"
            title={th ? "บันทึกเป็นฉบับร่าง" : "Save as Draft"}
            description={th
              ? "ซ่อนประเด็นนี้จากผู้ร่วมทีมทั่วไปจนกว่าจะกดเผยแพร่ภายหลัง"
              : "Keep this issue hidden from general team members until published later."}
            hint={th ? "เหมือนช่อง Save as Draft ใน Navisworks" : "Matches Navisworks Save as Draft (unpublished)."}
          >
            <label className="inline-flex cursor-pointer items-center gap-1.5 rounded border border-bim-line bg-bim-canvas px-2 py-1 text-xs font-semibold text-amber-800">
              <input
                type="checkbox"
                checked={issue.isPublished === false}
                onChange={(e) => setIssue({ ...issue, isPublished: !e.target.checked })}
                className="cursor-pointer accent-amber-600"
              />
              <span>{th ? "ฉบับร่าง (ยังไม่เผยแพร่)" : "Save as Draft (unpublished)"}</span>
            </label>
          </RichTooltip>
        </div>
        <p>
          <span className="rounded-full bg-bim-brandSoft px-2 py-1 text-xs font-semibold text-bim-brandDark">
            {issue.sourceType === "Manual"
              ? tr(lang, ["Manual · 3D Pin", "สร้างเอง · หมุด 3D"])
              : tr(lang, ["Clash · Right-click", "Clash · คลิกขวา"])}
          </span>
        </p>
        <code className="break-all font-mono text-xs text-bim-ink2">{issue.sourceReference}</code>
        {alternateSnapshot && (
          <div className="flex flex-wrap items-center gap-1.5 text-xs">
            <span className="font-semibold text-bim-ink2">{th ? "ภาพ Before:" : "Before image:"}</span>
            <RichTooltip layout="contents" title={th ? "ภาพจากรายงาน" : "Report snapshot"}
              description={th ? "ใช้ภาพที่แนบมากับรายงานการชน" : "Use the snapshot included with the clash report."}
              hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setUseAlternate(false)}
                className={
                  "h-7 cursor-pointer rounded border px-2 font-semibold " +
                  (!useAlternate ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark" : "border-bim-lineStrong bg-bim-surface text-bim-ink2")
                }
              >
                {th ? "ภาพจาก Clash Report" : "Report Snapshot"}
              </button>
            </RichTooltip>
            <RichTooltip layout="contents" title={th ? "ภาพทางเลือก" : "Alternate snapshot"}
              description={th ? "ใช้ภาพทางเลือกกับประเด็นนี้" : "Use the alternate snapshot for this issue."}
              hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => setUseAlternate(true)}
                className={
                  "h-7 cursor-pointer rounded border px-2 font-semibold " +
                  (useAlternate ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark" : "border-bim-lineStrong bg-bim-surface text-bim-ink2")
                }
              >
                {tr(lang, [alternateSnapshot.labelEn, alternateSnapshot.labelTh])}
              </button>
            </RichTooltip>
          </div>
        )}
        <div className="relative">
          <img
            src={shownImage}
            alt={th ? "ภาพก่อนแก้ไข" : "Before snapshot"}
            className="max-h-44 w-full rounded border border-bim-line bg-bim-surfaceAlt object-contain"
          />
          {shownImage && (
            <div className="absolute right-1.5 top-1.5 flex gap-1">
              {shownIsMarked && (
                <RichTooltip layout="contents" title={th ? "คืนภาพก่อนวาด" : "Reset markup"}
                  description={th ? "ย้อนภาพที่แสดงกลับเป็นภาพก่อนวาด Markup" : "Restore the shown snapshot to its pre-markup image."}
                  hint={th ? "ภาพอีกตัวเลือกไม่ได้รับผลกระทบ" : "The other snapshot option is not affected."}>
                  <button
                    type="button"
                    onClick={() =>
                      applyShownImage(useAlternate && alternateSnapshot ? alternateSnapshot.dataUrl : originalPrimary)
                    }
                    className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-white/90 px-2 text-[11px] font-semibold text-bim-ink2 backdrop-blur-sm transition-colors duration-150 hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <RotateCcw className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
                    {th ? "รีเซ็ต" : "Reset"}
                  </button>
                </RichTooltip>
              )}
              <RichTooltip layout="contents" title={th ? "วาด Markup" : "Markup"}
                description={th
                  ? "วาดลูกศร วงกลม กรอบ ปากกา หรือข้อความบนภาพ Before ก่อนบันทึกประเด็น"
                  : "Draw arrows, ellipses, boxes, pen strokes or text on the Before image before saving."}
                hint={th ? "บันทึกที่ความละเอียดเต็มของภาพ" : "Saved at the image's full resolution."}>
                <button
                  type="button"
                  onClick={() => setMarkupOpen(true)}
                  className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-white/90 px-2 text-[11px] font-semibold text-bim-ink2 backdrop-blur-sm transition-colors duration-150 hover:border-bim-brand hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <PenLine className="h-3.5 w-3.5" strokeWidth={1.9} aria-hidden />
                  {th ? "วาด Markup" : "Markup"}
                </button>
              </RichTooltip>
            </div>
          )}
        </div>
        {markupOpen && shownImage && (
          <ImageMarkupEditor
            src={shownImage}
            lang={lang}
            onCancel={() => setMarkupOpen(false)}
            onSave={(dataUrl) => {
              applyShownImage(dataUrl);
              setMarkupOpen(false);
            }}
          />
        )}
        <section className="rounded border border-bim-line bg-bim-canvas p-2 text-xs text-bim-ink2">
          <p>
            {issue.level} · {issue.location} · XYZ{" "}
            <span className="font-mono tabular-nums">
              {[issue.pinMetersX, issue.pinMetersY, issue.pinMetersZ].map((v) => v?.toFixed(3)).join(", ")} m
            </span>
          </p>
          {issue.elementRefs.map((r, i) => (
            <p key={i} className="font-mono text-[11px] text-bim-ink2">
              {r.role} · {r.model} · #{r.elementId}
            </p>
          ))}
          {penetration != null && (
            <p>
              {th ? "ระยะซ้อนทับ" : "Penetration"}{" "}
              <span className="font-mono tabular-nums">{(penetration * 1000).toFixed(1)} mm</span>
            </p>
          )}
        </section>
        {field("title", "Title", "ชื่อประเด็น")}
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          <div className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span>{th ? "ประเภทประเด็น (Type)" : "Issue type"}</span>
            <PresetComboBox
              lang={lang}
              value={issue.issueType ?? ""}
              onChange={(nextType) => setIssue({ ...issue, issueType: nextType })}
              options={ISSUE_TYPE_PRESETS}
              placeholder={th ? "เลือกหรือพิมพ์ประเภท..." : "Select or type issue type..."}
              ariaLabel={th ? "เลือกประเภทประเด็น" : "Select issue type"}
              tooltipTitle={th ? "เลือกประเภทประเด็น (Type)" : "Select Issue Type"}
              tooltipDescription={
                th
                  ? "เลือกประเภทมาตรฐาน (Coordination, Clash, Design, Quality, Safety) หรือพิมพ์เอง"
                  : "Pick a standard type (Coordination, Clash, Design, Quality, Safety) or type a custom value."
              }
              tooltipHint={th ? "ประเภทย่อยจะปรับตามประเภทที่เลือกอัตโนมัติ" : "Subtype suggestions update dynamically from Type."}
            />
          </div>
          <div className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span>{th ? "ประเภทย่อย (Subtype)" : "Subtype"}</span>
            <PresetComboBox
              lang={lang}
              value={issue.issueSubtype ?? ""}
              onChange={(nextSubtype) => setIssue({ ...issue, issueSubtype: nextSubtype })}
              options={getIssueSubtypePresets(issue.issueType)}
              placeholder={th ? "เลือกหรือพิมพ์ประเภทย่อย..." : "Select or type subtype..."}
              ariaLabel={th ? "เลือกประเภทย่อย" : "Select issue subtype"}
              tooltipTitle={th ? "เลือกประเภทย่อย (Subtype)" : "Select Issue Subtype"}
              tooltipDescription={
                th
                  ? "เลือกรายการย่อยตามประเภทที่เลือก (เช่น Hard Clash, Clearance, Duplicate) หรือพิมพ์เอง"
                  : "Pick a subtype matching the chosen Issue Type (e.g. Hard Clash, Clearance, Duplicate) or enter custom text."
              }
              tooltipHint={th ? "เลือกช่องแรกเพื่อล้างค่าได้ทันที" : "Select the first row to clear Subtype."}
            />
          </div>
        </div>
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span>{th ? "สถานะ (Status)" : "Status"}</span>
            <select
              className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              value={issue.status}
              onChange={(e) => setIssue({ ...issue, status: e.target.value as IssueStatus })}
            >
              {ISSUE_STATUS_OPTIONS.map((v) => (
                <option key={v} value={v}>{v}</option>
              ))}
            </select>
          </label>
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1.5">
              {th ? "ความสำคัญ" : "Priority"}
              {priorityFromRule && ruleBadge}
            </span>
            <select
              className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              value={issue.priority}
              onChange={(e) => setIssue({ ...issue, priority: e.target.value as BimIssueModel["priority"] })}
            >
              {["Low", "Normal", "High", "Critical"].map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>

          <div className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <User className="h-3.5 w-3.5 text-bim-ink3" />
              {th ? "ผู้รับผิดชอบ (จากฐานข้อมูล / กำหนดเอง)" : "Assignee (Member DB / Custom)"}
              {assigneeFromRule && ruleBadge}
            </span>
            <select
              aria-label={th ? "เลือกผู้รับผิดชอบจากฐานข้อมูล" : "Select assignee from project members"}
              className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              value={matchedAssigneeOption}
              onChange={(e) => setIssue({ ...issue, assignee: e.target.value })}
            >
              <option value="">{th ? "— ยังไม่ระบุ / พิมพ์ชื่อด้านล่าง —" : "— Unassigned / Custom below —"}</option>
              {memberOptions.map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.badge ? `${opt.label} (${opt.badge})` : opt.label}
                </option>
              ))}
            </select>
            <input
              type="text"
              aria-label={th ? "ระบุชื่อผู้รับผิดชอบ" : "Assignee name"}
              placeholder={th ? "หรือพิมพ์ชื่อผู้รับผิดชอบ..." : "Or type assignee name..."}
              className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              value={issue.assignee}
              onChange={(e) => setIssue({ ...issue, assignee: e.target.value })}
            />
          </div>

          <div className="grid content-start gap-2">
            <div className="grid gap-1 text-xs font-medium text-bim-ink2">
              <span>{th ? "สาเหตุ (Root Cause)" : "Root Cause"}</span>
              <select
                aria-label={th ? "เลือกสาเหตุ" : "Select root cause"}
                className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                value={matchedRootCauseOption}
                onChange={(e) => setIssue({ ...issue, rootCause: e.target.value })}
              >
                <option value="">{th ? "— เลือกสาเหตุ / พิมพ์เอง —" : "— Select / Custom —"}</option>
                {mergedRootCauses.map((rc) => (
                  <option key={rc} value={rc}>
                    {rc}
                  </option>
                ))}
              </select>
              <input
                type="text"
                aria-label={th ? "ระบุสาเหตุ" : "Root cause"}
                placeholder={th ? "หรือพิมพ์สาเหตุเพิ่มเติม..." : "Or type root cause..."}
                className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                value={issue.rootCause ?? ""}
                onChange={(e) => setIssue({ ...issue, rootCause: e.target.value })}
              />
            </div>
          </div>
        </div>
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          {field("startDate", "Start date", "วันที่เริ่ม", "date")}
          {field("dueDate", "Due date", "กำหนดส่ง", "date")}
          {field("level", "Level", "ชั้น / ระดับ")}
          {field("location", "Location (Grid)", "ตำแหน่ง (Grid)")}
        </div>

        <div className="grid gap-1.5 rounded border border-bim-line bg-bim-canvas p-2.5 text-xs">
          <div className="flex items-center justify-between gap-2">
            <span className="inline-flex items-center gap-1 font-medium text-bim-ink2">
              <Users className="h-3.5 w-3.5 text-bim-ink3" />
              {th ? "ผู้ติดตาม (Watchers)" : "Watchers"}
            </span>
            <span className="font-mono text-[11px] tabular-nums text-bim-ink3">
              {(issue.watchers ?? []).length} {th ? "คน" : "selected"}
            </span>
          </div>
          {memberOptions.length > 0 && (
            <div className="flex flex-wrap gap-1.5">
              {memberOptions.map((opt) => {
                const selected = watcherSet.has(opt.value.toLowerCase());
                return (
                  <RichTooltip layout="contents" key={opt.value} title={opt.label}
                    description={th ? "เพิ่มหรือนำสมาชิกคนนี้ออกจากผู้ติดตาม" : "Add or remove this member as a watcher."}
                    hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      aria-pressed={selected}
                      onClick={() => toggleWatcher(opt.value)}
                      className={
                        "inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border px-2 text-[11px] font-medium transition " +
                        (selected
                          ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                          : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt")
                      }
                    >
                      {selected && <Check className="h-3 w-3 shrink-0" />}
                      <span>{opt.label}</span>
                    </button>
                  </RichTooltip>
                );
              })}
            </div>
          )}
          {customWatchers.length > 0 && (
            <div className="flex flex-wrap gap-1.5">
              {customWatchers.map((w) => (
                <RichTooltip layout="contents" key={w} title={w}
                  description={th ? "นำผู้ติดตามคนนี้ออกจากร่างประเด็น" : "Remove this watcher from the draft issue."}
                  hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => toggleWatcher(w)}
                    className="inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-medium text-bim-brandDark"
                  >
                    <span>{w}</span>
                    <X className="h-3 w-3 shrink-0" />
                  </button>
                </RichTooltip>
              ))}
            </div>
          )}
          <div className="flex items-center gap-1.5">
            <input
              type="text"
              value={watcherInput}
              onChange={(e) => setWatcherInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  e.preventDefault();
                  addCustomWatcher();
                }
              }}
              placeholder={th ? "เพิ่มผู้ติดตามด้วยชื่อ..." : "Quick-add watcher name..."}
              className="h-8 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
            />
            <RichTooltip layout="contents" title={th ? "เพิ่มผู้ติดตาม" : "Add watcher"}
              description={th ? "เพิ่มชื่อที่กรอกลงในรายการผู้ติดตาม" : "Add the entered name to the watcher list."}
              hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={addCustomWatcher}
                disabled={!watcherInput.trim()}
                className="inline-flex h-8 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt disabled:cursor-default disabled:opacity-45"
              >
                <Plus className="h-3.5 w-3.5" />
                <span>{th ? "เพิ่ม" : "Add"}</span>
              </button>
            </RichTooltip>
          </div>
        </div>

        <label className="grid gap-1 text-xs font-medium text-bim-ink2">
          {th ? "รายละเอียด" : "Description"}
          <textarea
            rows={2}
            className="rounded border border-bim-lineStrong bg-bim-surface p-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
            value={issue.description}
            onChange={(e) => setIssue({ ...issue, description: e.target.value })}
          />
        </label>
        {activeCustomFields.length > 0 && (
          <div className="grid gap-2 rounded border border-bim-line bg-bim-canvas p-2.5 text-xs">
            <div className="font-semibold text-bim-ink2">
              {th ? "ฟิลด์กำหนดเองจาก Desktop (Custom Fields)" : "Custom Fields"}
            </div>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
              {activeCustomFields.map((cf) => {
                const key = cf.id.trim().toLowerCase();
                const val = issue.customFieldValues?.[key] ?? "";
                const fType = (cf.fieldType ?? "").trim().toLowerCase();
                const options = (cf.optionsText ?? "")
                  .split(/[\r\n|;]+/)
                  .map((s) => s.trim())
                  .filter(Boolean);
                const labelText = cf.isRequired ? `${cf.name} *` : cf.name;
                if (fType === "checkbox" || fType === "bool" || fType === "boolean") {
                  return (
                    <label key={cf.id} className="inline-flex h-9 cursor-pointer items-center gap-2 rounded border border-bim-line bg-bim-surface px-2.5 text-xs font-medium text-bim-ink2">
                      <input
                        type="checkbox"
                        required={cf.isRequired}
                        checked={val.toLowerCase() === "true"}
                        onChange={(e) => setCustomFieldValue(cf.id, e.target.checked ? "true" : "")}
                        className="cursor-pointer accent-bim-brand"
                      />
                      <span>{labelText}</span>
                    </label>
                  );
                }
                if ((fType === "dropdown" || fType === "list" || fType === "select") && options.length > 0) {
                  return (
                    <label key={cf.id} className="grid gap-1 text-xs font-medium text-bim-ink2">
                      <span>{labelText}</span>
                      <select
                        required={cf.isRequired}
                        className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                        value={val}
                        onChange={(e) => setCustomFieldValue(cf.id, e.target.value)}
                      >
                        <option value="">{th ? "— เลือก —" : "— Select —"}</option>
                        {options.map((opt) => (
                          <option key={opt} value={opt}>{opt}</option>
                        ))}
                      </select>
                    </label>
                  );
                }
                return (
                  <label key={cf.id} className="grid gap-1 text-xs font-medium text-bim-ink2">
                    <span>{labelText}</span>
                    <input
                      type={fType === "date" ? "date" : "text"}
                      required={cf.isRequired}
                      className="h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                      value={val}
                      onChange={(e) => setCustomFieldValue(cf.id, e.target.value)}
                    />
                  </label>
                );
              })}
            </div>
          </div>
        )}
        {error && <p role="alert" className="text-xs font-semibold text-red-700">{error}</p>}
        <footer className="flex justify-end gap-2 pt-1">
          <ClashButton
            lang={lang}
            disabled={busy}
            label={["Cancel", "ยกเลิก"]}
            description={["Discard this draft.", "ทิ้งร่างประเด็นนี้"]}
            hint={["Press Esc or click Cancel to discard without saving.", "กด Esc หรือยกเลิกเพื่อปิดโดยไม่บันทึก"]}
            onClick={onCancel}
          />
          <ClashButton
            lang={lang}
            type="submit"
            variant="primary"
            disabled={busy || !issue.title.trim()}
            label={["Save issue", "บันทึกประเด็น"]}
            description={["Save the pin, snapshot and issue together.", "บันทึกหมุด ภาพ และประเด็นพร้อมกัน"]}
            hint={["Saves assignee, watchers, snapshot and 3D pin to cloud.", "บันทึกผู้รับผิดชอบ ผู้ติดตาม ภาพ และหมุด 3D ลง Cloud"]}
          />
        </footer>
      </form>
    </dialog>,
    document.body,
  );
}
