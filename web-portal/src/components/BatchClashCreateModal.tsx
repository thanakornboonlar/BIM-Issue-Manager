"use client";
import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { CalendarDays, Check, Eye, EyeOff, Flag, Layers, Sparkles, Tag, User, Users, Wrench } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { PresetComboBox } from "@/components/ui/PresetComboBox";
import { ClashButton, type Language } from "./ClashControls";
import {
  ISSUE_STATUS_OPTIONS,
  ROOT_CAUSE_PRESETS,
} from "./CreateIssueModal";
import { ISSUE_TYPE_PRESETS, getIssueSubtypePresets } from "@/lib/issue-presets";
import type { MemberPickerOption } from "@/lib/clash-workspace";
import type { BatchClashIssueOverrides } from "@/lib/clash-dedup";
import type { IssuePriority, IssueStatus } from "@/lib/types";

const PRIORITIES: IssuePriority[] = ["Low", "Normal", "High", "Critical"];
const inputClass =
  "h-9 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs text-bim-ink focus:border-bim-brand focus:outline-none";

export interface BatchClashCreatePreview {
  /** Selected clash rows / groups. */
  total: number;
  /** Rows that will become new issues. */
  createCount: number;
  /** Rows already linked to an issue or previously deleted (skipped). */
  skipCount: number;
  /** New issues whose assignee would come from an Auto-Assign Rule. */
  ruleMatchedCount: number;
  /** Clash test name shown in the header. */
  testName: string;
  /** Group targets included in the batch (1 group = 1 issue). */
  groupCount?: number;
  /** Standalone row targets included in the batch. */
  singleCount?: number;
  /** Default subtype resolved from the clash test type. */
  defaultSubtype?: string;
  /** Preview summary of targets that will become new issues. */
  items?: Array<{
    title: string;
    isGroup: boolean;
    memberCount: number;
    hasReportImage: boolean;
  }>;
}

/**
 * Batch Clash → Issue pre-fill (Web parity with the Navisworks Batch Clash Import form): one set of
 * shared defaults for every issue created from the selected clash rows.
 */
export function BatchClashCreateModal({
  lang,
  preview,
  memberOptions = [],
  rootCauseOptions = [],
  hasAutoAssignRules,
  busy = false,
  onCancel,
  onConfirm,
}: {
  lang: Language;
  preview: BatchClashCreatePreview;
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
  hasAutoAssignRules: boolean;
  busy?: boolean;
  onCancel: () => void;
  onConfirm: (overrides: BatchClashIssueOverrides) => void;
}) {
  const th = lang === "th";
  const dialog = useRef<HTMLDialogElement>(null);
  const [assigneeMode, setAssigneeMode] = useState<BatchClashIssueOverrides["assigneeMode"]>("rule");
  const [assignee, setAssignee] = useState("");
  const [priorityMode, setPriorityMode] = useState<BatchClashIssueOverrides["priorityMode"]>("rule");
  const [priority, setPriority] = useState<IssuePriority>("Normal");
  const [status, setStatus] = useState<IssueStatus>("Open");
  const [startDate, setStartDate] = useState("");
  const [watchers, setWatchers] = useState<string[]>([]);
  const [dueDate, setDueDate] = useState("");
  const [issueType, setIssueType] = useState("Clash");
  const [issueSubtype, setIssueSubtype] = useState(preview.defaultSubtype ?? "");
  const [rootCause, setRootCause] = useState("");
  const [isPublished, setIsPublished] = useState(true);

  useEffect(() => {
    const el = dialog.current;
    el?.showModal();
    return () => el?.close();
  }, []);

  const rootCauses = useMemo(() => {
    const byKey = new Map<string, string>();
    for (const item of [...rootCauseOptions, ...ROOT_CAUSE_PRESETS]) {
      const clean = item.trim();
      if (clean && !byKey.has(clean.toLowerCase())) byKey.set(clean.toLowerCase(), clean);
    }
    return Array.from(byKey.values());
  }, [rootCauseOptions]);
  const watcherKeys = useMemo(() => new Set(watchers.map((w) => w.toLowerCase())), [watchers]);
  const fixedAssigneeMissing = assigneeMode === "fixed" && !assignee.trim();
  const canSubmit = !busy && preview.createCount > 0 && !fixedAssigneeMissing;

  const toggleWatcher = (name: string) =>
    setWatchers((prev) =>
      prev.some((w) => w.toLowerCase() === name.toLowerCase())
        ? prev.filter((w) => w.toLowerCase() !== name.toLowerCase())
        : [...prev, name],
    );

  const choice = (
    active: boolean,
    onClick: () => void,
    label: string,
    description: string,
    hint: string,
    icon?: ReactNode,
  ) => (
    <RichTooltip layout="contents" title={label} description={description} hint={hint}>
      <button
        type="button"
        aria-pressed={active}
        onClick={onClick}
        className={
          "inline-flex h-8 cursor-pointer items-center gap-1.5 rounded border px-2.5 text-xs font-semibold transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
          (active
            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
            : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink")
        }
      >
        {active ? <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden /> : icon}
        <span>{label}</span>
      </button>
    </RichTooltip>
  );

  return createPortal(
    <dialog
      ref={dialog}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) onCancel();
      }}
      aria-labelledby="batch-clash-create-title"
      className="w-[min(40rem,95vw)] max-h-[90dvh] overflow-y-auto rounded-xl border border-bim-line bg-bim-surface p-5 text-bim-ink shadow-xl backdrop:bg-bim-ink/40"
    >
      <form
        className="grid gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!canSubmit) return;
          onConfirm({
            assigneeMode,
            assignee: assigneeMode === "fixed" ? assignee.trim() : undefined,
            priorityMode,
            priority: priorityMode === "fixed" ? priority : undefined,
            status,
            startDate: startDate || undefined,
            watchers,
            dueDate: dueDate || undefined,
            issueType: issueType.trim() || undefined,
            issueSubtype: issueSubtype.trim() || undefined,
            rootCause: rootCause.trim() || undefined,
            isPublished,
          });
        }}
      >
        <header className="grid gap-1">
          <h2 id="batch-clash-create-title" className="inline-flex items-center gap-1.5 text-sm font-bold text-bim-ink">
            <Layers className="h-4 w-4 text-bim-brand" strokeWidth={1.85} aria-hidden />
            {th ? "สร้างประเด็นจาก Clash แบบกลุ่ม" : "Batch create issues from clashes"}
          </h2>
          <p className="text-xs text-bim-ink2">
            {th ? "การทดสอบ" : "Test"}: <span className="font-semibold text-bim-ink">{preview.testName}</span>
          </p>
        </header>

        <section aria-live="polite" className="grid grid-cols-3 gap-2 rounded border border-bim-line bg-bim-canvas p-2.5 text-center">
          <div>
            <p className="font-mono text-xl font-bold tabular-nums text-bim-brandDark">{preview.createCount}</p>
            <p className="text-[11px] font-semibold text-bim-ink2">{th ? "จะสร้างใหม่" : "Will be created"}</p>
            {((preview.groupCount ?? 0) > 0 || (preview.singleCount ?? 0) > 0) && (
              <p className="text-[10.5px] text-bim-ink3">
                (
                {[
                  (preview.groupCount ?? 0) > 0
                    ? `${preview.groupCount} ${th ? "กลุ่ม" : preview.groupCount === 1 ? "group" : "groups"}`
                    : "",
                  (preview.singleCount ?? 0) > 0
                    ? `${preview.singleCount} ${th ? "เดี่ยว" : "single"}`
                    : "",
                ]
                  .filter(Boolean)
                  .join(" + ")}
                )
              </p>
            )}
          </div>
          <div>
            <p className="font-mono text-xl font-bold tabular-nums text-bim-ink3">{preview.skipCount}</p>
            <p className="text-[11px] font-semibold text-bim-ink2">{th ? "ซ้ำ/เคยลบ (ข้าม)" : "Duplicates skipped"}</p>
          </div>
          <div>
            <p className="font-mono text-xl font-bold tabular-nums text-bim-ink">{preview.ruleMatchedCount}</p>
            <p className="text-[11px] font-semibold text-bim-ink2">{th ? "ตรงกับ Auto-Assign Rule" : "Match Auto-Assign Rules"}</p>
          </div>
        </section>

        {preview.items && preview.items.length > 0 && (
          <div className="grid gap-1">
            <div className="text-[11px] font-semibold text-bim-ink2">
              {th ? "รายการที่จะสร้างประเด็นใหม่:" : "Issues to create:"}
            </div>
            <div className="max-h-36 divide-y divide-bim-line overflow-y-auto rounded border border-bim-line bg-bim-surface text-xs">
              {preview.items.map((item, idx) => (
                <div key={idx} className="flex items-center justify-between gap-2 px-2.5 py-1.5">
                  <div className="min-w-0">
                    <div className="truncate font-semibold text-bim-ink">{item.title}</div>
                    <div className="font-mono text-[10.5px] text-bim-ink3">
                      {item.isGroup
                        ? th
                          ? `clash-group · รวม ${item.memberCount} จุดชน${item.hasReportImage ? " · ใช้ภาพ JPG กลุ่ม" : ""}`
                          : `clash-group · ${item.memberCount} clashes${item.hasReportImage ? " · group JPG" : ""}`
                        : th
                          ? "clash · รายการเดี่ยว"
                          : "clash · single"}
                    </div>
                  </div>
                  <span
                    className={
                      "shrink-0 rounded px-1.5 py-0.5 text-[10.5px] font-semibold " +
                      (item.isGroup
                        ? "bg-bim-brandSoft text-bim-brandDark"
                        : "bg-bim-surfaceAlt text-bim-ink2")
                    }
                  >
                    {item.isGroup ? (th ? "กลุ่ม" : "Group") : (th ? "เดี่ยว" : "Single")}
                  </span>
                </div>
              ))}
            </div>
          </div>
        )}

        <fieldset className="grid gap-1.5">
          <legend className="mb-1 inline-flex items-center gap-1 text-xs font-medium text-bim-ink2">
            <User className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
            {th ? "ผู้รับผิดชอบ" : "Assignee"}
          </legend>
          <div className="flex flex-wrap gap-1.5">
            {choice(
              assigneeMode === "rule",
              () => setAssigneeMode("rule"),
              th ? "ใช้ตาม Auto-Assign Rule (แนะนำ)" : "Use Auto-Assign Rule (recommended)",
              th
                ? "คงผู้รับผิดชอบจาก Navisworks ไว้ ถ้าว่างจะเติมจากกฎที่ตรงกับชื่อการทดสอบ Clash"
                : "Keeps each clash's Navisworks assignee; empty ones are filled from the rule matching the clash test name.",
              hasAutoAssignRules
                ? th ? "กฎมาจาก team_directory.json ของ Navisworks" : "Rules come from the Navisworks team_directory.json."
                : th ? "ยังไม่มีกฎในโครงการนี้ ตั้งได้ใน Navisworks › Batch Clash Import" : "No rules synced yet — set them in Navisworks › Batch Clash Import.",
              <Sparkles className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />,
            )}
            {choice(
              assigneeMode === "fixed",
              () => setAssigneeMode("fixed"),
              th ? "กำหนดคนเดียวทั้งชุด" : "One assignee for all",
              th ? "มอบหมายทุกประเด็นในชุดนี้ให้ผู้รับผิดชอบคนเดียวกัน" : "Assign every issue in this batch to the same person.",
              th ? "แก้รายประเด็นได้ภายหลัง" : "You can still edit each issue later.",
              <User className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />,
            )}
          </div>
          {assigneeMode === "fixed" && (
            <div className="grid gap-1.5 sm:grid-cols-2">
              <select
                aria-label={th ? "เลือกผู้รับผิดชอบจากสมาชิกโครงการ" : "Select assignee from project members"}
                className={inputClass}
                value={memberOptions.find((m) => m.value.toLowerCase() === assignee.trim().toLowerCase())?.value ?? ""}
                onChange={(e) => setAssignee(e.target.value)}
              >
                <option value="">{th ? "— เลือกสมาชิก / พิมพ์ชื่อ —" : "— Pick a member / type —"}</option>
                {memberOptions.map((opt) => (
                  <option key={opt.value} value={opt.value}>
                    {opt.badge ? `${opt.label} (${opt.badge})` : opt.label}
                  </option>
                ))}
              </select>
              <input
                aria-label={th ? "ชื่อผู้รับผิดชอบ" : "Assignee name"}
                placeholder={th ? "หรือพิมพ์ชื่อผู้รับผิดชอบ..." : "Or type an assignee name..."}
                className={inputClass}
                value={assignee}
                onChange={(e) => setAssignee(e.target.value)}
              />
              {fixedAssigneeMissing && (
                <p role="alert" className="text-[11px] font-semibold text-bim-danger sm:col-span-2">
                  {th ? "ระบุผู้รับผิดชอบก่อนสร้าง" : "Enter an assignee before creating."}
                </p>
              )}
            </div>
          )}
        </fieldset>

        <fieldset className="grid gap-1.5">
          <legend className="mb-1 inline-flex items-center gap-1 text-xs font-medium text-bim-ink2">
            <Flag className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
            {th ? "ความสำคัญ" : "Priority"}
          </legend>
          <div className="flex flex-wrap items-center gap-1.5">
            {choice(
              priorityMode === "rule",
              () => setPriorityMode("rule"),
              th ? "ตามกฎ / ระดับการทดสอบ" : "From rule / test priority",
              th
                ? "ใช้ Default Priority ของกฎที่ตรงกัน หรือระดับความสำคัญของการทดสอบ Clash"
                : "Uses the matching rule's default priority, otherwise the clash test priority.",
              th ? "เหมือน Batch Clash Import ใน Navisworks" : "Same as Navisworks Batch Clash Import.",
            )}
            {choice(
              priorityMode === "fixed",
              () => setPriorityMode("fixed"),
              th ? "กำหนดร่วมกัน" : "Same for all",
              th ? "ใช้ความสำคัญเดียวกันกับทุกประเด็นในชุด" : "Use one priority for every issue in the batch.",
              th ? "เลือกค่าจากรายการด้านขวา" : "Pick the value on the right.",
            )}
            {priorityMode === "fixed" && (
              <select
                aria-label={th ? "ความสำคัญของทั้งชุด" : "Batch priority"}
                className={inputClass}
                value={priority}
                onChange={(e) => setPriority(e.target.value as IssuePriority)}
              >
                {PRIORITIES.map((p) => (
                  <option key={p}>{p}</option>
                ))}
              </select>
            )}
          </div>
        </fieldset>

        <div className="grid gap-1.5 rounded border border-bim-line bg-bim-canvas p-2.5 text-xs">
          <div className="flex items-center justify-between gap-2">
            <span className="inline-flex items-center gap-1 font-medium text-bim-ink2">
              <Users className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "ผู้ติดตาม (ทุกประเด็น)" : "Watchers (every issue)"}
            </span>
            <span className="font-mono text-[11px] tabular-nums text-bim-ink3">
              {watchers.length} {th ? "คน" : "selected"}
            </span>
          </div>
          {memberOptions.length > 0 ? (
            <div className="flex flex-wrap gap-1.5">
              {memberOptions.map((opt) => {
                const selected = watcherKeys.has(opt.value.toLowerCase());
                return (
                  <RichTooltip layout="contents" key={opt.value} title={opt.label}
                    description={th ? "เพิ่มหรือนำสมาชิกคนนี้ออกจากผู้ติดตามของทุกประเด็นในชุด" : "Add or remove this member as a watcher on every issue in the batch."}
                    hint={th ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      aria-pressed={selected}
                      onClick={() => toggleWatcher(opt.value)}
                      className={
                        "inline-flex h-7 cursor-pointer items-center gap-1 rounded-full border px-2 text-[11px] font-medium transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 " +
                        (selected
                          ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                          : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt")
                      }
                    >
                      {selected && <Check className="h-3 w-3 shrink-0" aria-hidden />}
                      <span>{opt.label}</span>
                    </button>
                  </RichTooltip>
                );
              })}
            </div>
          ) : (
            <p className="text-bim-ink3">{th ? "ยังไม่มีรายชื่อสมาชิกโครงการ" : "No project members available."}</p>
          )}
        </div>

        <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span>{th ? "สถานะเริ่มต้น" : "Initial status"}</span>
            <select
              aria-label={th ? "สถานะเริ่มต้น" : "Initial status"}
              className={inputClass}
              value={status}
              onChange={(e) => setStatus(e.target.value as IssueStatus)}
            >
              {ISSUE_STATUS_OPTIONS.map((st) => (
                <option key={st} value={st}>{st}</option>
              ))}
            </select>
          </label>
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <CalendarDays className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "วันที่เริ่ม" : "Start date"}
            </span>
            <input type="date" className={inputClass} value={startDate} onChange={(e) => setStartDate(e.target.value)} />
          </label>
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <CalendarDays className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "กำหนดส่ง" : "Due date"}
            </span>
            <input type="date" className={inputClass} value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
          </label>
          <div className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <Tag className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "ประเภทประเด็น" : "Issue type"}
            </span>
            <PresetComboBox
              lang={lang}
              value={issueType}
              onChange={setIssueType}
              options={ISSUE_TYPE_PRESETS}
              placeholder={th ? "เลือกหรือพิมพ์ประเภท..." : "Select or type issue type..."}
              ariaLabel={th ? "เลือกประเภทประเด็น" : "Select issue type"}
              tooltipTitle={th ? "เลือกประเภทประเด็น (Type)" : "Select Issue Type"}
              tooltipDescription={
                th
                  ? "เลือกประเภทมาตรฐาน (Coordination, Clash, Design, Quality, Safety) หรือพิมพ์เอง"
                  : "Pick a standard type (Coordination, Clash, Design, Quality, Safety) or type a custom value."
              }
              tooltipHint={th ? "ประเภทย่อยจะปรับตามประเภทที่เลือกอัตโนมัติ" : "Subtype options follow the selected Issue Type."}
            />
          </div>
          <div className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <Tag className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "ประเภทย่อย (Subtype)" : "Subtype"}
            </span>
            <PresetComboBox
              lang={lang}
              value={issueSubtype}
              onChange={setIssueSubtype}
              options={getIssueSubtypePresets(issueType)}
              placeholder={th ? "เลือกหรือพิมพ์ประเภทย่อย..." : "Select or type subtype..."}
              ariaLabel={th ? "เลือกประเภทย่อย" : "Select issue subtype"}
              tooltipTitle={th ? "เลือกประเภทย่อย (Subtype)" : "Select Issue Subtype"}
              tooltipDescription={
                th
                  ? "เลือกรายการย่อยตามประเภทที่เลือก (เช่น Hard Clash, Clearance, Duplicate) หรือพิมพ์เอง"
                  : "Pick a subtype for the chosen Issue Type (e.g. Hard Clash, Clearance, Duplicate) or enter custom text."
              }
              tooltipHint={th ? "เลือกแถวแรกเพื่อล้างค่าได้ทันที" : "Choose the first row to clear Subtype."}
            />
          </div>
          <label className="grid gap-1 text-xs font-medium text-bim-ink2">
            <span className="inline-flex items-center gap-1">
              <Wrench className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />
              {th ? "สาเหตุ (Root Cause)" : "Root cause"}
            </span>
            <select className={inputClass} value={rootCauses.find((r) => r.toLowerCase() === rootCause.trim().toLowerCase()) ?? ""}
              onChange={(e) => setRootCause(e.target.value)}>
              <option value="">{th ? "— ไม่ระบุ —" : "— None —"}</option>
              {rootCauses.map((rc) => (
                <option key={rc} value={rc}>{rc}</option>
              ))}
            </select>
          </label>
        </div>

        <fieldset className="grid gap-1.5">
          <legend className="mb-1 text-xs font-medium text-bim-ink2">{th ? "การมองเห็น" : "Visibility"}</legend>
          <div className="flex flex-wrap gap-1.5">
            {choice(
              isPublished,
              () => setIsPublished(true),
              th ? "เผยแพร่ (Published)" : "Published",
              th ? "ทีมทุกคนเห็นประเด็นทันทีหลังซิงก์" : "Everyone on the team sees the issues after sync.",
              th ? "ค่าเริ่มต้น" : "Default.",
              <Eye className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />,
            )}
            {choice(
              !isPublished,
              () => setIsPublished(false),
              th ? "ฉบับร่าง (Draft)" : "Draft",
              th ? "เก็บเป็นฉบับร่างเพื่อตรวจก่อนเผยแพร่ให้ทีม" : "Keep the issues as drafts to review before publishing to the team.",
              th ? "เผยแพร่ภายหลังได้จากรายละเอียดประเด็น" : "Publish later from the issue details.",
              <EyeOff className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />,
            )}
          </div>
        </fieldset>

        <footer className="flex flex-wrap items-center justify-end gap-2 pt-1">
          <ClashButton
            lang={lang}
            type="button"
            disabled={busy}
            label={["Cancel", "ยกเลิก"]}
            description={["Close without creating issues.", "ปิดโดยไม่สร้างประเด็น"]}
            hint={["Press Esc to cancel.", "กด Esc เพื่อยกเลิก"]}
            onClick={onCancel}
          />
          <ClashButton
            lang={lang}
            type="submit"
            variant="primary"
            disabled={!canSubmit}
            label={[`Create ${preview.createCount} issues`, `สร้าง ${preview.createCount} ประเด็น`]}
            description={[
              "Create every selected clash as an issue with these defaults.",
              "สร้างประเด็นจาก Clash ที่เลือกทั้งหมดด้วยค่าเริ่มต้นนี้",
            ]}
            hint={[
              `${preview.skipCount} duplicates are skipped automatically.`,
              `ข้ามรายการซ้ำ ${preview.skipCount} รายการอัตโนมัติ`,
            ]}
          />
        </footer>
      </form>
    </dialog>,
    document.body,
  );
}
