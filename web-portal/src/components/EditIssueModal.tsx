"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Check, Layers, Pencil, Plus, User, Users, X } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import {
  ISSUE_STATUS_OPTIONS,
  ISSUE_SUBTYPE_SUGGESTIONS,
  ISSUE_TYPE_SUGGESTIONS,
  ROOT_CAUSE_PRESETS,
} from "@/components/CreateIssueModal";
import {
  createIssueEditDraft,
  getChangedIssueEditFields,
  type IssueEditDraft,
} from "@/lib/issue-edit";
import type { MemberPickerOption } from "@/lib/clash-workspace";
import type {
  BimCustomFieldDefinition,
  BimIssueModel,
  IssuePriority,
  IssueStatus,
} from "@/lib/types";

const inputClass =
  "h-9 w-full rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none";

export interface EditIssueModalProps {
  issue: BimIssueModel;
  lang: "th" | "en";
  canTogglePublish: boolean;
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
  customFieldDefinitions?: BimCustomFieldDefinition[];
  onCancel: () => void;
  onSave: (draft: IssueEditDraft) => void;
}

export function EditIssueModal({
  issue,
  lang,
  canTogglePublish,
  memberOptions = [],
  rootCauseOptions = [],
  customFieldDefinitions = [],
  onCancel,
  onSave,
}: EditIssueModalProps) {
  const th = lang === "th";
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [draft, setDraft] = useState<IssueEditDraft>(() => createIssueEditDraft(issue));
  const [modalTab, setModalTab] = useState<"general" | "custom">("general");
  const [watcherInput, setWatcherInput] = useState("");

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
    setDraft((prev) => ({
      ...prev,
      customFieldValues: {
        ...prev.customFieldValues,
        [key]: val,
      },
    }));
  };

  const changedFields = useMemo(
    () =>
      getChangedIssueEditFields(issue, draft, {
        allowPublishToggle: canTogglePublish,
      }),
    [issue, draft, canTogglePublish],
  );

  const canSubmit = Boolean(draft.title.trim()) && changedFields.length > 0;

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
          onSave(draft);
        }}
      >
        <datalist id="edit-issue-type-options">
          {ISSUE_TYPE_SUGGESTIONS.map((item) => (
            <option key={item} value={item} />
          ))}
        </datalist>
        <datalist id="edit-issue-subtype-options">
          {ISSUE_SUBTYPE_SUGGESTIONS.map((item) => (
            <option key={item} value={item} />
          ))}
        </datalist>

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
                    className="cursor-pointer accent-amber-600"
                  />
                  <span>{th ? "ฉบับร่าง (ยังไม่เผยแพร่)" : "Save as Draft (unpublished)"}</span>
                </label>
              </RichTooltip>
            )}
            <button
              type="button"
              onClick={onCancel}
              aria-label={th ? "ปิด" : "Close"}
              className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
            >
              <X className="h-4 w-4" aria-hidden />
            </button>
          </div>
        </header>

        {/* Sub-tabs */}
        {activeCustomFields.length > 0 && (
          <div className="flex items-center gap-1.5 border-b border-bim-line px-5 py-2 text-xs">
            <button
              type="button"
              onClick={() => setModalTab("general")}
              className={`cursor-pointer rounded-lg px-3 py-1.5 font-semibold transition-colors ${
                modalTab === "general"
                  ? "bg-bim-brand text-white"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
              }`}
            >
              {th ? "ข้อมูลทั่วไป (General)" : "General"}
            </button>
            <button
              type="button"
              onClick={() => setModalTab("custom")}
              className={`inline-flex cursor-pointer items-center gap-1.5 rounded-lg px-3 py-1.5 font-semibold transition-colors ${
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
            </button>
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
                  className="w-full rounded border border-bim-lineStrong bg-bim-surface p-2 text-xs leading-relaxed text-bim-ink focus:border-bim-brand focus:outline-none"
                  value={draft.description}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, description: e.target.value }))
                  }
                />
              </label>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ประเภทประเด็น (Type)" : "Issue type"}</span>
                  <input
                    type="text"
                    list="edit-issue-type-options"
                    className={inputClass}
                    value={draft.issueType}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, issueType: e.target.value }))
                    }
                  />
                </label>

                <label className="grid gap-1 font-medium text-bim-ink2">
                  <span>{th ? "ประเภทย่อย (Subtype)" : "Subtype"}</span>
                  <input
                    type="text"
                    list="edit-issue-subtype-options"
                    className={inputClass}
                    value={draft.issueSubtype}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, issueSubtype: e.target.value }))
                    }
                  />
                </label>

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
                        <button
                          key={opt.value}
                          type="button"
                          aria-pressed={selected}
                          onClick={() => toggleWatcher(opt.value)}
                          className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border px-2 text-[11px] font-medium transition ${
                            selected
                              ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                              : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                          }`}
                        >
                          {selected && <Check className="h-3 w-3 shrink-0" aria-hidden />}
                          <span>{opt.label}</span>
                        </button>
                      );
                    })}
                  </div>
                )}
                {customWatchers.length > 0 && (
                  <div className="flex flex-wrap gap-1.5">
                    {customWatchers.map((w) => (
                      <button
                        key={w}
                        type="button"
                        onClick={() => toggleWatcher(w)}
                        className="inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-medium text-bim-brandDark"
                      >
                        <span>{w}</span>
                        <X className="h-3 w-3 shrink-0" aria-hidden />
                      </button>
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
                  <button
                    type="button"
                    onClick={addCustomWatcher}
                    disabled={!watcherInput.trim()}
                    className="inline-flex h-8 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt disabled:cursor-default disabled:opacity-45"
                  >
                    <Plus className="h-3.5 w-3.5" aria-hidden />
                    <span>{th ? "เพิ่ม" : "Add"}</span>
                  </button>
                </div>
              </div>
            </div>
          )}

          {modalTab === "custom" && activeCustomFields.length > 0 && (
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              {activeCustomFields.map((cf) => {
                const key = cf.id.trim().toLowerCase();
                const val = draft.customFieldValues[key] ?? "";
                const fType = (cf.fieldType ?? "").trim().toLowerCase();
                const options = (cf.optionsText ?? "")
                  .split(/[\r\n|;]+/)
                  .map((s) => s.trim())
                  .filter(Boolean);
                const labelText = cf.isRequired ? `${cf.name} *` : cf.name;
                if (fType === "checkbox" || fType === "bool" || fType === "boolean") {
                  return (
                    <label
                      key={cf.id}
                      className="inline-flex h-9 cursor-pointer items-center gap-2 rounded border border-bim-lineStrong bg-bim-canvas px-2.5 text-xs font-medium text-bim-ink2"
                    >
                      <input
                        type="checkbox"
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
                    <label key={cf.id} className="grid gap-1 font-medium text-bim-ink2">
                      <span>{labelText}</span>
                      <select
                        className={inputClass}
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
                      className={inputClass}
                      value={val}
                      onChange={(e) => setCustomFieldValue(cf.id, e.target.value)}
                    />
                  </label>
                );
              })}
            </div>
          )}
        </div>

        {/* Footer with Diff Summary */}
        <footer className="space-y-2 border-t border-bim-line bg-bim-canvas px-5 py-3">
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
            <button
              type="button"
              onClick={onCancel}
              className="h-9 cursor-pointer rounded-lg border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt"
            >
              {th ? "ยกเลิก" : "Cancel"}
            </button>
            <button
              type="submit"
              disabled={!canSubmit}
              className="h-9 cursor-pointer rounded-lg bg-bim-brand px-5 text-xs font-semibold text-white shadow-sm transition-colors hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-45"
            >
              {th ? "บันทึกการแก้ไข" : "Save Changes"}
            </button>
          </div>
        </footer>
      </form>
    </dialog>,
    document.body,
  );
}
