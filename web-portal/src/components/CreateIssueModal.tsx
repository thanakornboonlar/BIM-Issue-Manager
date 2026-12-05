"use client";
import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { ClashButton, tr, type Language } from "./ClashControls";
import type { BimIssueModel } from "@/lib/types";
export function CreateIssueModal({
  draft,
  lang,
  onCancel,
  onSave,
  penetration,
  alternateSnapshot,
}: {
  draft: BimIssueModel;
  lang: Language;
  onCancel: () => void;
  onSave: (issue: BimIssueModel) => Promise<void>;
  penetration?: number;
  alternateSnapshot?: { labelEn: string; labelTh: string; dataUrl: string };
}) {
  const [issue, setIssue] = useState(draft),
    [useAlternate, setUseAlternate] = useState(false),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const el = dialog.current;
    el?.showModal();
    return () => el?.close();
  }, []);
  const th = lang === "th";
  const field = (
    key: "title" | "issueType" | "assignee" | "dueDate",
    en: string,
    thai: string,
    type = "text",
  ) => (
    <label className="grid gap-1 text-xs">
      {th ? thai : en}
      <input
        required={key === "title"}
        type={type}
        className="h-9 rounded border px-2"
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
      className="w-[min(36rem,95vw)] max-h-[90dvh] rounded-xl bg-white p-5 text-slate-900 shadow-xl backdrop:bg-slate-900/40"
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
            await onSave({ ...issue, title: issue.title.trim(), images: nextImages });
          } catch (err) {
            setError(String(err));
            setBusy(false);
          }
        }}
      >
        <h2 id="create-issue-title" className="font-bold">
          {th ? "สร้างประเด็น BIM" : "Create BIM Issue"}
        </h2>
        <p>
          <span className="rounded-full bg-sky-100 px-2 py-1 text-xs">
            {issue.sourceType === "Manual"
              ? tr(lang, ["Manual · 3D Pin", "สร้างเอง · หมุด 3D"])
              : tr(lang, ["Clash · Right-click", "Clash · คลิกขวา"])}
          </span>
        </p>
        <code className="break-all text-xs">{issue.sourceReference}</code>
        {alternateSnapshot && (
          <div className="flex flex-wrap items-center gap-1.5 text-xs">
            <span className="font-semibold text-slate-600">{th ? "ภาพ Before:" : "Before image:"}</span>
            <button
              type="button"
              onClick={() => setUseAlternate(false)}
              className={
                "h-7 cursor-pointer rounded border px-2 font-semibold " +
                (!useAlternate ? "border-sky-500 bg-sky-50 text-sky-800" : "border-slate-300 bg-white text-slate-700")
              }
            >
              {th ? "ภาพจาก Clash Report" : "Report Snapshot"}
            </button>
            <button
              type="button"
              onClick={() => setUseAlternate(true)}
              className={
                "h-7 cursor-pointer rounded border px-2 font-semibold " +
                (useAlternate ? "border-sky-500 bg-sky-50 text-sky-800" : "border-slate-300 bg-white text-slate-700")
              }
            >
              {tr(lang, [alternateSnapshot.labelEn, alternateSnapshot.labelTh])}
            </button>
          </div>
        )}
        <img
          src={useAlternate && alternateSnapshot ? alternateSnapshot.dataUrl : issue.images[0]?.dataUrl}
          alt={th ? "ภาพก่อนแก้ไข" : "Before snapshot"}
          className="max-h-48 w-full rounded bg-slate-100 object-contain"
        />
        <section className="rounded border bg-slate-50 p-2 text-xs">
          <p>
            {issue.level} · {issue.location} · XYZ{" "}
            {[issue.pinMetersX, issue.pinMetersY, issue.pinMetersZ].map((v) => v?.toFixed(3)).join(", ")} m
          </p>
          {issue.elementRefs.map((r, i) => (
            <p key={i}>
              {r.role} · {r.model} · #{r.elementId}
            </p>
          ))}
          {penetration != null && (
            <p>
              {th ? "ระยะซ้อนทับ" : "Penetration"} {(penetration * 1000).toFixed(1)} mm
            </p>
          )}
        </section>
        {field("title", "Title", "ชื่อประเด็น")}
        <div className="grid grid-cols-2 gap-2">
          {field("issueType", "Issue type", "ประเภทประเด็น")}
          <label className="grid text-xs">
            {th ? "ความสำคัญ" : "Priority"}
            <select
              className="h-9 rounded border"
              value={issue.priority}
              onChange={(e) => setIssue({ ...issue, priority: e.target.value as BimIssueModel["priority"] })}
            >
              {["Low", "Normal", "High", "Critical"].map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
          {field("assignee", "Assignee", "ผู้รับผิดชอบ")}
          {field("dueDate", "Due date", "กำหนดส่ง", "date")}
        </div>
        <label className="grid text-xs">
          {th ? "รายละเอียด" : "Description"}
          <textarea
            className="rounded border p-2"
            value={issue.description}
            onChange={(e) => setIssue({ ...issue, description: e.target.value })}
          />
        </label>
        {error && <p role="alert">{error}</p>}
        <footer className="flex justify-end gap-2">
          <ClashButton
            lang={lang}
            disabled={busy}
            label={["Cancel", "ยกเลิก"]}
            description={["Discard this draft.", "ทิ้งร่างประเด็นนี้"]}
            onClick={onCancel}
          />
          <ClashButton
            lang={lang}
            type="submit"
            disabled={busy || !issue.title.trim()}
            label={["Save issue", "บันทึกประเด็น"]}
            description={["Save the pin, snapshot and issue together.", "บันทึกหมุด ภาพ และประเด็นพร้อมกัน"]}
          />
        </footer>
      </form>
    </dialog>,
    document.body,
  );
}
