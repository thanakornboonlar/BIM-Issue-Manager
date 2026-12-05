"use client";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Check, Plus, User, Users, X } from "lucide-react";
import { ClashButton, tr, type Language } from "./ClashControls";
import type { MemberPickerOption } from "@/lib/clash-workspace";
import type { BimIssueModel } from "@/lib/types";

const ISSUE_TYPE_SUGGESTIONS = [
  "Clash",
  "Coordination",
  "Design Review",
  "Constructability",
  "Clearance",
  "Model Error",
  "Safety",
  "RFI",
];

const ROOT_CAUSE_PRESETS = [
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
}: {
  draft: BimIssueModel;
  lang: Language;
  onCancel: () => void;
  onSave: (issue: BimIssueModel) => Promise<void>;
  penetration?: number;
  alternateSnapshot?: { labelEn: string; labelTh: string; dataUrl: string };
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
}) {
  const [issue, setIssue] = useState(draft),
    [useAlternate, setUseAlternate] = useState(false),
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

  const field = (
    key: "title" | "issueType" | "dueDate",
    en: string,
    thai: string,
    type = "text",
  ) => (
    <label className="grid gap-1 text-xs font-medium text-bim-ink2">
      {th ? thai : en}
      <input
        required={key === "title"}
        type={type}
        list={key === "issueType" ? "create-issue-type-options" : undefined}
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
            const chosenImage = useAlternate && alternateSnapshot ? alternateSnapshot.dataUrl : issue.images[0]?.dataUrl;
            const nextImages = issue.images.length
              ? [{ ...issue.images[0], dataUrl: chosenImage }, ...issue.images.slice(1)]
              : issue.images;
            await onSave({
              ...issue,
              title: issue.title.trim(),
              assignee: issue.assignee.trim(),
              rootCause: issue.rootCause.trim(),
              images: nextImages,
            });
          } catch (err) {
            setError(String(err));
            setBusy(false);
          }
        }}
      >
        <datalist id="create-issue-type-options">
          {ISSUE_TYPE_SUGGESTIONS.map((item) => (
            <option key={item} value={item} />
          ))}
        </datalist>
        <h2 id="create-issue-title" className="text-sm font-bold text-bim-ink">
          {th ? "สร้างประเด็น BIM" : "Create BIM Issue"}
        </h2>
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
        <img
          src={useAlternate && alternateSnapshot ? alternateSnapshot.dataUrl : issue.images[0]?.dataUrl}
          alt={th ? "ภาพก่อนแก้ไข" : "Before snapshot"}
          className="max-h-44 w-full rounded border border-bim-line bg-bim-surfaceAlt object-contain"
        />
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
          {field("issueType", "Issue type", "ประเภทประเด็น")}
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            {th ? "ความสำคัญ" : "Priority"}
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
            {field("dueDate", "Due date", "กำหนดส่ง", "date")}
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
