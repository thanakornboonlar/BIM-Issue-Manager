"use client";

import { type SetStateAction, useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { AlertCircle, Check, Info, Layers, Pencil, Plus, User, Users, X } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { PresetComboBox } from "@/components/ui/PresetComboBox";
import {
  ISSUE_STATUS_OPTIONS,
  ROOT_CAUSE_PRESETS,
} from "@/components/CreateIssueModal";
import { ISSUE_TYPE_PRESETS, getIssueSubtypePresets } from "@/lib/issue-presets";
import {
  createIssueEditDraft,
  customFieldsDiffer,
  getChangedIssueEditFields,
  getMissingRequiredCustomFields,
  resolveEffectiveCustomFieldValues,
  type IssueEditDraft,
} from "@/lib/issue-edit";
import type { MemberPickerOption } from "@/lib/clash-workspace";
import type {
  BimCustomFieldDefinition,
  BimIssueModel,
  IssuePriority,
  IssueStatus,
} from "@/lib/types";

const focusRingClass =
  "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40";
const inputClass =
  `h-9 w-full rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none ${focusRingClass}`;

export interface EditIssueModalProps {
  issue: BimIssueModel;
  lang: "th" | "en";
  canTogglePublish: boolean;
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
  customFieldDefinitions?: BimCustomFieldDefinition[];
  liveIssue?: BimIssueModel;
  liveUpdatedAtUtc?: string;
  saveError?: string | null;
  onClearSaveError?: () => void;
  onCancel: () => void;
  onSave: (draft: IssueEditDraft, touchedCustomFieldIds?: string[]) => void;
}

export function EditIssueModal({
  issue,
  lang,
  canTogglePublish,
  memberOptions = [],
  rootCauseOptions = [],
  customFieldDefinitions = [],
  liveIssue,
  liveUpdatedAtUtc,
  saveError,
  onClearSaveError,
  onCancel,
  onSave,
}: EditIssueModalProps) {
  const th = lang === "th";
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [draft, setDraftState] = useState<IssueEditDraft>(() => createIssueEditDraft(issue));
  const [modalTab, setModalTab] = useState<"general" | "custom">("general");
  const [watcherInput, setWatcherInput] = useState("");
  const [touchedCustomFieldIds, setTouchedCustomFieldIds] = useState<string[]>([]);

  const setDraft = (updater: SetStateAction<IssueEditDraft>) => {
    onClearSaveError?.();
    setDraftState(updater);
  };

  useEffect(() => {
    const el = dialogRef.current;
    el?.showModal();
    return () => el?.close();
  }, []);

  const activeCustomFields = useMemo(
    () =>
      (customFieldDefinitions ?? [])
        .filter((f) => f.isActive && f.id.trim())
        .slice()
        .sort((a, b) => a.displayOrder - b.displayOrder),
    [customFieldDefinitions],
  );

  const mergedRootCauses = useMemo(() => {
    const byKey = new Map<string, string>();
    for (const item of [...rootCauseOptions, ...ROOT_CAUSE_PRESETS]) {
      const clean = item.trim();
      if (clean && !byKey.has(clean.toLowerCase())) {
        byKey.set(clean.toLowerCase(), clean);
      }
    }
    return Array.from(byKey.values());
  }, [rootCauseOptions]);

  const matchedAssigneeOption = useMemo(() => {
    const cur = draft.assignee.trim().toLowerCase();
    if (!cur) return "";
    return memberOptions.find((m) => m.value.toLowerCase() === cur)?.value ?? "";
  }, [draft.assignee, memberOptions]);

  const matchedRootCauseOption = useMemo(() => {
    const cur = draft.rootCause.trim().toLowerCase();
    if (!cur) return "";
    return mergedRootCauses.find((r) => r.toLowerCase() === cur) ?? "";
  }, [draft.rootCause, mergedRootCauses]);

  const watcherSet = useMemo(
    () => new Set(draft.watchers.map((w) => w.trim().toLowerCase()).filter(Boolean)),
    [draft.watchers],
  );

  const customWatchers = useMemo(() => {
    const memberKeys = new Set(memberOptions.map((m) => m.value.toLowerCase()));
    return draft.watchers.filter((w) => {
      const k = w.trim().toLowerCase();
      return k && !memberKeys.has(k);
    });
  }, [draft.watchers, memberOptions]);

  const toggleWatcher = (name: string) => {
    const clean = name.trim();
    if (!clean) return;
    const key = clean.toLowerCase();
    setDraft((prev) => {
      const exists = prev.watchers.some((w) => w.trim().toLowerCase() === key);
      return {
        ...prev,
        watchers: exists
          ? prev.watchers.filter((w) => w.trim().toLowerCase() !== key)
          : [...prev.watchers, clean],
      };
    });
  };

  const addCustomWatcher = () => {
    const clean = watcherInput.trim();
    if (!clean) return;
    const key = clean.toLowerCase();
    setDraft((prev) =>
      prev.watchers.some((w) => w.trim().toLowerCase() === key)
        ? prev
        : { ...prev, watchers: [...prev.watchers, clean] },
    );
    setWatcherInput("");
  };

  const setCustomFieldValue = (fieldId: string, val: string) => {
    const key = fieldId.trim().toLowerCase();
    if (!key) return;
    setTouchedCustomFieldIds((prev) => (prev.includes(key) ? prev : [...prev, key]));
    setDraft((prev) => ({
      ...prev,
      customFieldValues: {
        ...prev.customFieldValues,
        [key]: val,
      },
    }));
  };

  const effectiveCustomFieldValues = useMemo(
    () =>
      resolveEffectiveCustomFieldValues(
        issue.customFieldValues,
        liveIssue?.customFieldValues,
        draft.customFieldValues,
        touchedCustomFieldIds,
      ),
    [
      issue.customFieldValues,
      liveIssue?.customFieldValues,
      draft.customFieldValues,
      touchedCustomFieldIds,
    ],
  );

  const changedFields = useMemo(() => {
    const fields = getChangedIssueEditFields(issue, draft, {
      allowPublishToggle: canTogglePublish,
    });
    if (
      !fields.includes("Custom Fields") &&
      touchedCustomFieldIds.length > 0 &&
      customFieldsDiffer(
        liveIssue?.customFieldValues ?? issue.customFieldValues,
        effectiveCustomFieldValues,
      )
    ) {
      fields.push("Custom Fields");
    }
    return fields;
  }, [
    issue,
    draft,
    canTogglePublish,
    touchedCustomFieldIds,
    liveIssue?.customFieldValues,
    effectiveCustomFieldValues,
  ]);

  const missingRequiredCustomFields = useMemo(
    () => getMissingRequiredCustomFields(activeCustomFields, effectiveCustomFieldValues),
    [activeCustomFields, effectiveCustomFieldValues],
  );
  const missingCustomFieldIdSet = useMemo(
    () => new Set(missingRequiredCustomFields.map((cf) => cf.id.trim().toLowerCase())),
    [missingRequiredCustomFields],
  );

  const effectiveLiveUpdatedAtUtc = liveIssue?.updatedAtUtc ?? liveUpdatedAtUtc;
  const hasRemoteUpdateWhileOpen =
    Boolean(effectiveLiveUpdatedAtUtc) && effectiveLiveUpdatedAtUtc !== issue.updatedAtUtc;

  const canSubmit =
    Boolean(draft.title.trim()) &&
    changedFields.length > 0 &&
    missingRequiredCustomFields.length === 0;

  if (typeof document === "undefined") return null;

  return createPortal(
    <dialog
      ref={dialogRef}
      onCancel={(e) => {
        e.preventDefault();
        onCancel();
      }}
      aria-labelledby="edit-issue-modal-title"
      className="m-auto flex max-h-[92dvh] w-[min(44rem,96vw)] flex-col overflow-hidden rounded-2xl border border-bim-line bg-bim-surface p-0 text-bim-ink shadow-2xl backdrop:bg-slate-950/45"
    >
      <form
        className="flex min-h-0 flex-1 flex-col"
        onSubmit={(e) => {
          e.preventDefault();
          if (!canSubmit) return;
          onSave(draft, touchedCustomFieldIds);
        }}
      >
        {/* Modal Header */}
        <header className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-canvas px-5 py-3.5">
          <div className="flex items-center gap-2">
            <span className="rounded bg-bim-brand px-2 py-0.5 font-mono text-xs font-bold text-white">
              {issue.displayId || "ISSUE"}
            </span>
            <h2 id="edit-issue-modal-title" className="inline-flex items-center gap-1.5 text-sm font-bold text-bim-ink">
              <Pencil className="h-3.5 w-3.5 text-bim-brand" aria-hidden />
              <span>{th ? "แก้ไขรายละเอียดประเด็น" : "Edit Issue Details"}</span>
            </h2>
          </div>
          <div className="flex items-center gap-2">
            {canTogglePublish && (
              <RichTooltip
                layout="contents"
                title={th ? "บันทึกเป็นฉบับร่าง" : "Save as Draft"}
                description={
                  th
                    ? "ซ่อนประเด็นนี้จากผู้ร่วมทีมทั่วไปจนกว่าจะเผยแพร่อีกครั้ง"
                    : "Keep this issue hidden from general team members until published."
                }
                hint={th ? "ปรับการเผยแพร่ได้ทุกเมื่อ" : "You can change publication anytime."}
              >
                <label className="inline-flex cursor-pointer items-center gap-1.5 rounded border border-bim-line bg-bim-surface px-2.5 py-1 text-xs font-semibold text-amber-800">
                  <input
                    type="checkbox"
                    checked={!draft.isPublished}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, isPublished: !e.target.checked }))
                    }
                    className={`cursor-pointer accent-amber-600 ${focusRingClass}`}
                  />
                  <span>{th ? "ฉบับร่าง (ยังไม่เผยแพร่)" : "Save as Draft (unpublished)"}</span>
                </label>
              </RichTooltip>
            )}
            <RichTooltip
              layout="contents"
              align="right"
              title={th ? "ปิดหน้าต่างแก้ไข" : "Close Edit Dialog"}
              description={
                th
                  ? "ปิดหน้าต่างนี้โดยไม่บันทึกการเปลี่ยนแปลง"
                  : "Close this dialog without saving pending changes."
              }
              hint={th ? "กด Esc เพื่อยกเลิกได้เช่นกัน" : "You can also press Esc to cancel."}
            >
              <button
                type="button"
                onClick={onCancel}
                aria-label={th ? "ปิด" : "Close"}
                className={`inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink ${focusRingClass}`}
              >
                <X className="h-4 w-4" aria-hidden />
              </button>
            </RichTooltip>
          </div>
        </header>

        {/* Sub-tabs */}
        {activeCustomFields.length > 0 && (
          <div className="flex items-center gap-1.5 border-b border-bim-line px-5 py-2 text-xs">
            <RichTooltip
              layout="contents"
              align="left"
              title={th ? "แท็บข้อมูลทั่วไป" : "General Details Tab"}
              description={
                th
                  ? "แก้ไขหัวข้อ รายละเอียด ประเภท สถานะ ความสำคัญ ผู้รับผิดชอบ วันที่ และตำแหน่ง"
                  : "Edit title, description, type, status, priority, assignee, dates, and location."
              }
              hint={th ? "รวมฟิลด์หลักของประเด็นทั้งหมด" : "Contains all core issue metadata."}
            >
              <button
                type="button"
                onClick={() => setModalTab("general")}
                className={`cursor-pointer rounded-lg px-3 py-1.5 font-semibold transition-colors ${focusRingClass} ${
                  modalTab === "general"
                    ? "bg-bim-brand text-white"
                    : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                }`}
              >
                {th ? "ข้อมูลทั่วไป (General)" : "General"}
              </button>
            </RichTooltip>
            <RichTooltip
              layout="contents"
              align="left"
              title={th ? "แท็บฟิลด์กำหนดเอง" : "Custom Fields Tab"}
              description={
                th
                  ? "กรอกหรือปรับค่าฟิลด์กำหนดเองของโปรเจกต์ที่ซิงก์กับ Navisworks และ Revit"
                  : "Fill or update project custom fields synced with Navisworks and Revit."
              }
              hint={
                missingRequiredCustomFields.length > 0
                  ? th
                    ? `ยังมีฟิลด์บังคับ ${missingRequiredCustomFields.length} รายการที่ต้องกรอก`
                    : `${missingRequiredCustomFields.length} required field(s) still missing.`
                  : th
                    ? "ฟิลด์ที่มีเครื่องหมาย * จำเป็นต้องกรอก"
                    : "Fields marked with * are required."
              }
            >
              <button
                type="button"
                onClick={() => setModalTab("custom")}
                className={`inline-flex cursor-pointer items-center gap-1.5 rounded-lg px-3 py-1.5 font-semibold transition-colors ${focusRingClass} ${
                  modalTab === "custom"
                    ? "bg-bim-brand text-white"
                    : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                }`}
              >
                <Layers className="h-3.5 w-3.5" aria-hidden />
                <span>
                  {th
                    ? `ฟิลด์กำหนดเอง (${activeCustomFields.length})`
                    : `Custom Fields (${activeCustomFields.length})`}
                </span>
                {missingRequiredCustomFields.length > 0 && (
                  <span
                    className={`rounded-full px-1.5 py-0.5 text-[10px] font-bold leading-none ${
                      modalTab === "custom"
                        ? "bg-white/25 text-white"
                        : "bg-red-100 text-red-700"
                    }`}
                  >
                    {missingRequiredCustomFields.length}
                  </span>
                )}
              </button>
            </RichTooltip>
          </div>
        )}

        {hasRemoteUpdateWhileOpen && (
          <div className="flex items-start gap-2 border-b border-sky-200 bg-sky-50 px-5 py-2 text-[11px] text-sky-900">
            <Info className="mt-0.5 h-3.5 w-3.5 shrink-0 text-sky-700" aria-hidden />
            <span>
              {th
                ? "ประเด็นนี้มีการอัปเดตใหม่จากสมาชิกอื่นระหว่างเปิดหน้าต่าง — ระบบจะบันทึกเฉพาะฟิลด์ที่คุณแก้ไขเท่านั้น เพื่อไม่ให้ทับงานของผู้อื่น"
                : "This issue received a team update while open — only fields you modify here will be saved so other edits are preserved."}
            </span>
          </div>
        )}

        {/* Body */}
        <div className="min-h-0 flex-1 space-y-3 overflow-y-auto p-5 text-xs">
          {modalTab === "general" && (
            <div className="space-y-3">
              <label className="grid gap-1 font-medium text-bim-ink2">
                <span>{th ? "หัวข้อประเด็น (Title) *" : "Title *"}</span>
                <input
                  required
                  type="text"
                  className={inputClass}
                  value={draft.title}
                  onChange={(e) => setDraft((prev) => ({ ...prev, title: e.target.value }))}
                />
              </label>

              <label className="grid gap-1 font-medium text-bim-ink2">
                <span>{th ? "รายละเอียด (Description)" : "Description"}</span>
                <textarea
                  rows={3}
                  className={`w-full rounded border border-bim-lineStrong bg-bim-surface p-2 text-xs leading-relaxed text-bim-ink focus:border-bim-brand focus:outline-none ${focusRingClass}`}
                  value={draft.description}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, description: e.target.value }))
                  }
                />
              </label>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <div className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ประเภทประเด็น (Type)" : "Issue type"}</span>
                  <PresetComboBox
                    lang={lang}
                    value={draft.issueType}
                    onChange={(nextType) =>
                      setDraft((prev) => ({ ...prev, issueType: nextType }))
                    }
                    options={ISSUE_TYPE_PRESETS}
                    placeholder={th ? "เลือกหรือพิมพ์ประเภท..." : "Select or type issue type..."}
                    ariaLabel={th ? "เลือกประเภทประเด็น" : "Select issue type"}
                    tooltipTitle={th ? "เลือกประเภทประเด็น (Type)" : "Select Issue Type"}
                    tooltipDescription={
                      th
                        ? "เลือกประเภทมาตรฐาน (Coordination, Clash, Design, Quality, Safety) หรือพิมพ์เอง"
                        : "Pick a standard type (Coordination, Clash, Design, Quality, Safety) or enter custom text."
                    }
                    tooltipHint={th ? "ประเภทย่อยจะปรับตามประเภทที่เลือกอัตโนมัติ" : "Subtype options update dynamically when Type changes."}
                  />
                </div>

                <div className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ประเภทย่อย (Subtype)" : "Subtype"}</span>
                  <PresetComboBox
                    lang={lang}
                    value={draft.issueSubtype}
                    onChange={(nextSubtype) =>
                      setDraft((prev) => ({ ...prev, issueSubtype: nextSubtype }))
                    }
                    options={getIssueSubtypePresets(draft.issueType)}
                    placeholder={th ? "เลือกหรือพิมพ์ประเภทย่อย..." : "Select or type subtype..."}
                    ariaLabel={th ? "เลือกประเภทย่อย" : "Select issue subtype"}
                    tooltipTitle={th ? "เลือกประเภทย่อย (Subtype)" : "Select Issue Subtype"}
                    tooltipDescription={
                      th
                        ? "เลือกรายการย่อยตามประเภทที่เลือก (เช่น Hard Clash, Clearance, Duplicate) หรือพิมพ์เอง"
                        : "Pick a subtype for the selected Issue Type (e.g. Hard Clash, Clearance, Duplicate) or enter custom text."
                    }
                    tooltipHint={th ? "เลือกแถวแรกเพื่อล้างค่าได้ทันที" : "Choose the first row to clear Subtype."}
                  />
                </div>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "สถานะ (Status)" : "Status"}</span>
                  <select
                    className={inputClass}
                    value={draft.status}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, status: e.target.value as IssueStatus }))
                    }
                  >
                    {ISSUE_STATUS_OPTIONS.map((st) => (
                      <option key={st} value={st}>
                        {st}
                      </option>
                    ))}
                  </select>
                </label>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ความสำคัญ (Priority)" : "Priority"}</span>
                  <select
                    className={inputClass}
                    value={draft.priority}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, priority: e.target.value as IssuePriority }))
                    }
                  >
                    {(["Low", "Normal", "High", "Critical"] as const).map((p) => (
                      <option key={p} value={p}>
                        {p}
                      </option>
                    ))}
                  </select>
                </label>

                <div className="grid gap-1 font-medium text-bim-ink2">
                  <span className="inline-flex items-center gap-1">
                    <User className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
                    {th ? "ผู้รับผิดชอบ (Assignee)" : "Assignee"}
                  </span>
                  <select
                    aria-label={th ? "เลือกผู้รับผิดชอบ" : "Select assignee"}
                    className={inputClass}
                    value={matchedAssigneeOption}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, assignee: e.target.value }))
                    }
                  >
                    <option value="">
                      {th ? "— ยังไม่ระบุ / พิมพ์ชื่อด้านล่าง —" : "— Unassigned / Custom below —"}
                    </option>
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
                    className={inputClass}
                    value={draft.assignee}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, assignee: e.target.value }))
                    }
                  />
                </div>

                <div className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "สาเหตุ (Root Cause)" : "Root Cause"}</span>
                  <select
                    aria-label={th ? "เลือกสาเหตุ" : "Select root cause"}
                    className={inputClass}
                    value={matchedRootCauseOption}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, rootCause: e.target.value }))
                    }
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
                    className={inputClass}
                    value={draft.rootCause}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, rootCause: e.target.value }))
                    }
                  />
                </div>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "วันที่เริ่ม (Start Date)" : "Start Date"}</span>
                  <input
                    type="date"
                    className={inputClass}
                    value={draft.startDate}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, startDate: e.target.value }))
                    }
                  />
                </label>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "กำหนดส่ง (Due Date)" : "Due Date"}</span>
                  <input
                    type="date"
                    className={inputClass}
                    value={draft.dueDate}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, dueDate: e.target.value }))
                    }
                  />
                </label>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ชั้น / ระดับ (Level)" : "Level"}</span>
                  <input
                    type="text"
                    className={inputClass}
                    value={draft.level}
                    onChange={(e) => setDraft((prev) => ({ ...prev, level: e.target.value }))}
                  />
                </label>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ตำแหน่ง (Location / Grid)" : "Location (Grid)"}</span>
                  <input
                    type="text"
                    className={inputClass}
                    value={draft.location}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, location: e.target.value }))
                    }
                  />
                </label>
              </div>

              {/* Watchers */}
              <div className="grid gap-2 rounded border border-bim-line bg-bim-canvas p-2.5">
                <div className="flex items-center justify-between gap-2">
                  <span className="inline-flex items-center gap-1 font-medium text-bim-ink2">
                    <Users className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
                    {th ? "ผู้ติดตาม (Watchers)" : "Watchers"}
                  </span>
                  <span className="font-mono text-[11px] tabular-nums text-bim-ink3">
                    {draft.watchers.length} {th ? "คน" : "selected"}
                  </span>
                </div>
                {memberOptions.length > 0 && (
                  <div className="flex flex-wrap gap-1.5">
                    {memberOptions.map((opt) => {
                      const selected = watcherSet.has(opt.value.toLowerCase());
                      return (
                        <RichTooltip
                          key={opt.value}
                          layout="contents"
                          title={
                            selected
                              ? th
                                ? `นำ ${opt.label} ออกจากผู้ติดตาม`
                                : `Remove ${opt.label} from Watchers`
                              : th
                                ? `เพิ่ม ${opt.label} เป็นผู้ติดตาม`
                                : `Add ${opt.label} as Watcher`
                          }
                          description={
                            selected
                              ? th
                                ? "คลิกเพื่อยกเลิกการแจ้งเตือนประเด็นนี้สำหรับสมาชิกคนนี้"
                                : "Click to stop notifying this team member about this issue."
                              : th
                                ? "คลิกเพื่อเพิ่มสมาชิกนี้เป็นผู้ติดตามและรับการแจ้งเตือน"
                                : "Click to follow updates on this issue."
                          }
                          hint={th ? "ซิงก์รายชื่อผู้ติดตามไปทุกแพลตฟอร์ม" : "Watchers sync across Web, Navisworks, and Revit."}
                        >
                          <button
                            type="button"
                            aria-pressed={selected}
                            onClick={() => toggleWatcher(opt.value)}
                            className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border px-2 text-[11px] font-medium transition ${focusRingClass} ${
                              selected
                                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                                : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                            }`}
                          >
                            {selected && <Check className="h-3 w-3 shrink-0" aria-hidden />}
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
                      <RichTooltip
                        key={w}
                        layout="contents"
                        title={th ? `นำ ${w} ออกจากผู้ติดตาม` : `Remove ${w} from Watchers`}
                        description={
                          th
                            ? "คลิกเพื่อนำผู้ติดตามที่พิมพ์เพิ่มเองคนนี้ออก"
                            : "Click to remove this custom watcher from the issue."
                        }
                        hint={th ? "สามารถพิมพ์เพิ่มใหม่ได้ตลอดเวลา" : "You can re-add them anytime below."}
                      >
                        <button
                          type="button"
                          onClick={() => toggleWatcher(w)}
                          className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-medium text-bim-brandDark ${focusRingClass}`}
                        >
                          <span>{w}</span>
                          <X className="h-3 w-3 shrink-0" aria-hidden />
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
                    className={`h-9 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none ${focusRingClass}`}
                  />
                  <RichTooltip
                    layout="contents"
                    align="right"
                    title={th ? "เพิ่มผู้ติดตาม" : "Add Watcher"}
                    description={
                      th
                        ? "เพิ่มชื่อจากช่องด้านซ้ายเข้าสู่รายการผู้ติดตามของประเด็นนี้"
                        : "Add the entered name to this issue's watchers list."
                    }
                    hint={th ? "กด Enter ในช่องชื่อเพื่อเพิ่มได้ทันที" : "Press Enter in the input to quick-add."}
                  >
                    <button
                      type="button"
                      onClick={addCustomWatcher}
                      disabled={!watcherInput.trim()}
                      className={`inline-flex h-9 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt disabled:cursor-default disabled:opacity-45 ${focusRingClass}`}
                    >
                      <Plus className="h-3.5 w-3.5" aria-hidden />
                      <span>{th ? "เพิ่ม" : "Add"}</span>
                    </button>
                  </RichTooltip>
                </div>
              </div>
            </div>
          )}

          {modalTab === "custom" && activeCustomFields.length > 0 && (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              {activeCustomFields.map((cf) => {
                const key = cf.id.trim().toLowerCase();
                const val = effectiveCustomFieldValues[key] ?? "";
                const fType = (cf.fieldType ?? "").trim().toLowerCase();
                const options = (cf.optionsText ?? "")
                  .split(/[\r\n|;]+/)
                  .map((s) => s.trim())
                  .filter(Boolean);
                const labelText = cf.isRequired ? `${cf.name} *` : cf.name;
                const isMissingRequired = missingCustomFieldIdSet.has(key);
                const cfInputClass = isMissingRequired
                  ? `h-9 w-full rounded border border-bim-danger bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-danger focus:outline-none ${focusRingClass}`
                  : inputClass;
                if (fType === "checkbox" || fType === "bool" || fType === "boolean") {
                  return (
                    <label
                      key={cf.id}
                      className={`inline-flex h-9 cursor-pointer items-center gap-2 rounded border bg-bim-canvas px-2.5 text-xs font-medium ${
                        isMissingRequired
                          ? "border-bim-danger text-red-700"
                          : "border-bim-lineStrong text-bim-ink2"
                      }`}
                    >
                      <input
                        type="checkbox"
                        required={cf.isRequired}
                        checked={val.toLowerCase() === "true"}
                        onChange={(e) => setCustomFieldValue(cf.id, e.target.checked ? "true" : "")}
                        className={`cursor-pointer accent-bim-brand ${focusRingClass}`}
                      />
                      <span>{labelText}</span>
                    </label>
                  );
                }
                if ((fType === "dropdown" || fType === "list" || fType === "select") && options.length > 0) {
                  return (
                    <label key={cf.id} className="grid gap-1 font-medium text-bim-ink2">
                      <span>{labelText}</span>
                      <select
                        required={cf.isRequired}
                        aria-invalid={isMissingRequired}
                        className={cfInputClass}
                        value={val}
                        onChange={(e) => setCustomFieldValue(cf.id, e.target.value)}
                      >
                        <option value="">{th ? "— ไม่ระบุ —" : "— None —"}</option>
                        {options.map((opt) => (
                          <option key={opt} value={opt}>
                            {opt}
                          </option>
                        ))}
                      </select>
                    </label>
                  );
                }
                return (
                  <label key={cf.id} className="grid gap-1 font-medium text-bim-ink2">
                    <span>{labelText}</span>
                    <input
                      type={fType === "date" ? "date" : "text"}
                      required={cf.isRequired}
                      aria-invalid={isMissingRequired}
                      className={cfInputClass}
                      value={val}
                      onChange={(e) => setCustomFieldValue(cf.id, e.target.value)}
                    />
                  </label>
                );
              })}
            </div>
          )}
        </div>

        {/* Footer with Diff Summary, Required Validation & Save Error */}
        <footer className="space-y-2 border-t border-bim-line bg-bim-canvas px-5 py-3">
          {saveError && (
            <div
              role="alert"
              className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs font-medium text-red-800"
            >
              <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-red-600" aria-hidden />
              <span>{saveError}</span>
            </div>
          )}
          {missingRequiredCustomFields.length > 0 && (
            <div
              role="status"
              className="flex items-start gap-2 rounded-lg border border-amber-200 bg-amber-50 px-3 py-1.5 text-[11px] font-medium text-amber-900"
            >
              <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-amber-700" aria-hidden />
              <span>
                {th
                  ? `กรุณากรอกฟิลด์กำหนดเองที่บังคับก่อนบันทึก: ${missingRequiredCustomFields.map((cf) => cf.name).join(", ")}`
                  : `Fill required custom fields before saving: ${missingRequiredCustomFields.map((cf) => cf.name).join(", ")}`}
              </span>
            </div>
          )}
          <div
            aria-live="polite"
            className={`text-xs ${
              changedFields.length > 0
                ? "font-semibold text-bim-brandDark"
                : "font-medium text-bim-ink3"
            }`}
          >
            {changedFields.length > 0
              ? th
                ? `แก้ไขแล้ว (${changedFields.length}): ${changedFields.join(", ")}`
                : `Modified (${changedFields.length}): ${changedFields.join(", ")}`
              : th
                ? "ยังไม่มีการเปลี่ยนแปลงฟิลด์"
                : "No fields changed yet"}
          </div>
          <div className="flex items-center justify-end gap-2">
            <RichTooltip
              layout="contents"
              align="right"
              title={th ? "ยกเลิกการแก้ไข" : "Cancel Edits"}
              description={
                th
                  ? "ละทิ้งการแก้ไขที่ยังไม่บันทึกและปิดหน้าต่างนี้"
                  : "Discard unsaved edits and close this dialog."
              }
              hint={th ? "ข้อมูลเดิมของประเด็นจะไม่ถูกเปลี่ยน" : "Existing issue data remains unchanged."}
            >
              <button
                type="button"
                onClick={onCancel}
                className={`h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt ${focusRingClass}`}
              >
                {th ? "ยกเลิก" : "Cancel"}
              </button>
            </RichTooltip>
            <RichTooltip
              layout="contents"
              align="right"
              title={th ? "บันทึกการแก้ไข" : "Save Changes"}
              description={
                th
                  ? "อัปเดตเฉพาะฟิลด์ที่แก้ไข บันทึกประวัติ และซิงก์ขึ้น Cloud และ .bimsync"
                  : "Save only edited fields, record timeline history, and sync to Cloud and .bimsync."
              }
              hint={
                canSubmit
                  ? th
                    ? `พร้อมบันทึก ${changedFields.length} รายการ`
                    : `Ready to save ${changedFields.length} modified field(s).`
                  : missingRequiredCustomFields.length > 0
                    ? th
                      ? "กรอกฟิลด์กำหนดเองที่บังคับให้ครบก่อน"
                      : "Complete required custom fields first."
                    : th
                      ? "แก้ไขอย่างน้อย 1 ฟิลด์และต้องมีหัวข้อประเด็น"
                      : "Modify at least 1 field with a non-empty title."
              }
            >
              <button
                type="submit"
                disabled={!canSubmit}
                className={`h-9 cursor-pointer rounded-lg bg-bim-brand px-5 text-xs font-semibold text-white shadow-sm transition-colors hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-45 ${focusRingClass}`}
              >
                {th ? "บันทึกการแก้ไข" : "Save Changes"}
              </button>
            </RichTooltip>
          </div>
        </footer>
      </form>
    </dialog>,
    document.body,
  );
}
