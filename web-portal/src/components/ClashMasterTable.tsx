"use client";
import { useRef, useState } from "react";
import { Cloud, FolderOpen, Play, RefreshCw, Trash2, Upload, Wrench, X } from "lucide-react";
import { clashStatuses, type ClashExchange, type ClashResult, type ClashTest } from "@/lib/clash-xml-parser";
import type { CloudClashReportMeta } from "@/lib/types";
import { formatUploadMb } from "@/lib/r2-client-upload";
import { ClashButton, ClashTip, tr, type Language, type Label } from "./ClashControls";

export interface CloudClashStatusInfo {
  meta: CloudClashReportMeta | null;
  state: "idle" | "loading" | "uploading" | "saved" | "error";
  progress: number;
  error: string;
  canDelete: boolean;
  onReload: () => void;
  onRetryUpload?: () => void;
  onDelete: () => void;
}
export const statusLabels: Record<string, Label> = {
  New: ["New", "ใหม่"],
  Active: ["Active", "กำลังแก้"],
  Reviewed: ["Reviewed", "ตรวจแล้ว"],
  Approved: ["Approved", "อนุมัติ"],
  Resolved: ["Resolved", "แก้แล้ว"],
};
export const statusColors = [
  "text-red-700",
  "text-amber-700",
  "text-sky-700",
  "text-green-700",
  "text-yellow-800",
];
export const statusAccents = ["#DC2626", "#F59E0B", "#06B6D4", "#16A34A", "#EAB308"];
function testStatusCounts(t: ClashTest, items: ClashResult[]) {
  if (t.summary) {
    return {
      total: t.summary.total,
      byStatus: [
        t.summary.new,
        t.summary.active,
        t.summary.reviewed,
        t.summary.approved,
        t.summary.resolved,
      ],
    };
  }
  return {
    total: items.length,
    byStatus: clashStatuses.map((s) => items.filter((r) => r.status === s).length),
  };
}
export function ClashMasterTable({
  lang,
  exchange,
  onImport,
  onRun,
  onOpen,
  onFix,
  onPriority,
  linked,
  progress,
  onCancel,
  cloudStatus,
}: {
  lang: Language;
  exchange: ClashExchange | null;
  onImport: (files: FileList | File[]) => void;
  onRun: (tests: ClashTest[]) => void;
  onOpen: (id: string) => void;
  onFix: (id: string) => void;
  onPriority: (id: string, p: number) => void;
  linked: (r: ClashResult) => boolean;
  progress: number | null;
  onCancel: () => void;
  cloudStatus?: CloudClashStatusInfo;
}) {
  const file = useRef<HTMLInputElement>(null),
    folderRef = useRef<HTMLInputElement>(null),
    [search, setSearch] = useState(""),
    [filter, setFilter] = useState(0),
    [checked, setChecked] = useState<string[]>([]);
  const tests = exchange?.tests ?? [],
    rows = exchange?.reportItems ?? [],
    th = lang === "th";
  const kpiTotals = tests.reduce(
    (acc, t) => {
      const items = rows.filter((r) => r.testGuid === t.guid);
      const counts = testStatusCounts(t, items);
      acc.total += counts.total;
      counts.byStatus.forEach((v, idx) => {
        acc.byStatus[idx] += v;
      });
      return acc;
    },
    { total: 0, byStatus: [0, 0, 0, 0, 0] },
  );
  const filters: Label[] = [
    ["All", "ทั้งหมด"],
    ["New / Active", "ใหม่ / กำลังแก้"],
    ["High", "สำคัญสูง"],
    ["Linked issues", "เชื่อมประเด็นแล้ว"],
  ];
  return (
    <section className="flex min-h-0 flex-col gap-3 overflow-auto rounded-lg border border-slate-200 bg-white p-3 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-base font-bold text-slate-900">Clash Detective</h2>
        {exchange && (
          <span className="rounded bg-slate-100 px-2 py-0.5 font-mono text-[11px] text-slate-600">
            {exchange.mode === "clash_report" ? "Clash Report" : "Test Definitions"} · {exchange.batchName || "Navisworks"} ·{" "}
            {exchange.reportGroups.length} {th ? "กลุ่ม" : "groups"} · {rows.length} {th ? "แถว" : "rows"}
          </span>
        )}
      </div>
      {cloudStatus && (cloudStatus.meta || cloudStatus.state !== "idle") && (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-slate-200 bg-slate-50 px-3 py-1.5 text-[11.5px]">
          <div className="flex flex-wrap items-center gap-2">
            <Cloud
              size={14}
              className={
                cloudStatus.state === "error"
                  ? "text-red-600"
                  : cloudStatus.state === "saved"
                    ? "text-sky-700"
                    : "text-slate-500"
              }
            />
            {cloudStatus.state === "loading" && (
              <span className="font-semibold text-sky-800">
                {th ? "กำลังโหลดรายงาน Clash จาก Cloud..." : "Loading saved clash report from Cloud..."}
              </span>
            )}
            {cloudStatus.state === "uploading" && (
              <span className="font-semibold text-sky-800">
                {th
                  ? `กำลังบันทึกรายงาน Clash ขึ้น Cloud (${cloudStatus.progress}%)`
                  : `Saving clash report to Cloud (${cloudStatus.progress}%)`}
              </span>
            )}
            {cloudStatus.state === "saved" && cloudStatus.meta && (
              <span className="text-slate-700">
                <b className="text-sky-800">{th ? "บันทึกบน Cloud แล้ว" : "Saved on Cloud"}</b> ·{" "}
                <span className="font-mono">{cloudStatus.meta.fileName}</span> ·{" "}
                {formatUploadMb(cloudStatus.meta.sizeBytes)} ·{" "}
                <span className="text-slate-500">
                  {cloudStatus.meta.uploadedBy || "Team"} (
                  {cloudStatus.meta.uploadedAtUtc ? new Date(cloudStatus.meta.uploadedAtUtc).toLocaleString(lang) : ""})
                </span>
              </span>
            )}
            {cloudStatus.state === "error" && (
              <span className="font-semibold text-red-700">
                {th ? "บันทึก/โหลด Cloud ไม่สำเร็จ: " : "Cloud sync error: "}
                {cloudStatus.error}
              </span>
            )}
          </div>
          <div className="flex items-center gap-1.5">
            {cloudStatus.onRetryUpload && (
              <ClashButton
                lang={lang}
                label={["Retry Save", "ลองบันทึกใหม่"]}
                description={["Retry uploading this clash report to Cloud.", "ลองบันทึกรายงาน Clash ขึ้น Cloud อีกครั้ง"]}
                onClick={cloudStatus.onRetryUpload}
              />
            )}
            <ClashButton
              lang={lang}
              disabled={cloudStatus.state === "loading" || cloudStatus.state === "uploading"}
              label={["Reload Cloud", "โหลดจาก Cloud"]}
              description={["Fetch the latest shared clash report from Cloud.", "ดึงรายงาน Clash ล่าสุดจาก Cloud"]}
              onClick={cloudStatus.onReload}
            >
              <RefreshCw size={13} />
            </ClashButton>
            {cloudStatus.canDelete && cloudStatus.meta && (
              <ClashButton
                lang={lang}
                disabled={cloudStatus.state === "loading" || cloudStatus.state === "uploading"}
                label={["Delete Cloud", "ลบจาก Cloud"]}
                description={["Remove the shared clash report archive from Cloud (Admin).", "ลบไฟล์รายงาน Clash ออกจาก Cloud (Admin)"]}
                onClick={cloudStatus.onDelete}
              >
                <Trash2 size={13} />
              </ClashButton>
            )}
          </div>
        </div>
      )}
      <div className="flex flex-wrap items-center gap-3 rounded-md border border-slate-200 bg-slate-50 px-3 py-2">
        <b className="font-mono text-slate-900">
          {tests.length} {th ? "ชุดทดสอบ" : "tests"} · {kpiTotals.total} clashes
        </b>
        {clashStatuses.map((s, i) => (
          <span className={"inline-flex items-center gap-1 font-semibold " + statusColors[i]} key={s}>
            <span className="inline-block h-2 w-2 rounded-full" style={{ backgroundColor: statusAccents[i] }} />
            {tr(lang, statusLabels[s])} <span className="font-mono">{kpiTotals.byStatus[i]}</span>
          </span>
        ))}
        <b className="ml-auto rounded bg-sky-50 px-2 py-0.5 font-mono text-sky-800">
          Issues {rows.filter(linked).length}
        </b>
      </div>
      <div className="flex flex-wrap items-center gap-1.5">
        <input
          hidden
          multiple
          ref={file}
          type="file"
          accept=".xml,.zip,.jpg,.jpeg,.png"
          onChange={(e) => {
            if (e.target.files?.length) onImport(e.target.files);
            e.target.value = "";
          }}
        />
        <input
          hidden
          ref={folderRef}
          type="file"
          {...({ webkitdirectory: "", directory: "" } as Record<string, string>)}
          onChange={(e) => {
            if (e.target.files?.length) onImport(e.target.files);
            e.target.value = "";
          }}
        />
        <ClashButton
          lang={lang}
          disabled={progress !== null}
          label={["Import XML / ZIP", "นำเข้า XML / ZIP"]}
          description={[
            "Open Navisworks XML, report ZIP, or multi-select XML + JPGs.",
            "เปิด XML, ไฟล์ ZIP รายงาน หรือเลือกหลายไฟล์พร้อมรูป JPG",
          ]}
          onClick={() => file.current?.click()}
        >
          <Upload size={14} />
        </ClashButton>
        <ClashButton
          lang={lang}
          disabled={progress !== null}
          label={["Report Folder", "เลือกโฟลเดอร์รายงาน"]}
          description={[
            "Select the exported Navisworks report folder containing XML and *_files JPGs.",
            "เลือกโฟลเดอร์รายงานจาก Navisworks เพื่อดึงไฟล์ XML และรูปใน *_files ทั้งหมดอัตโนมัติ",
          ]}
          onClick={() => folderRef.current?.click()}
        >
          <FolderOpen size={14} />
        </ClashButton>
        <ClashButton
          lang={lang}
          disabled={!tests.length || progress !== null}
          label={["All tests", "รันทั้งหมด"]}
          description={[
            "Run the imported rules on loaded IFC geometry.",
            "ตรวจชุดกฎกับ geometry ที่โหลดแล้ว",
          ]}
          onClick={() => onRun(tests)}
        >
          <Play size={14} />
        </ClashButton>
        <ClashButton
          lang={lang}
          disabled={!checked.length || progress !== null}
          label={["Selected tests (" + checked.length + ")", "รันที่เลือก (" + checked.length + ")"]}
          description={["Run checked tests.", "ตรวจเฉพาะชุดที่เลือก"]}
          onClick={() => onRun(tests.filter((t) => checked.includes(t.guid)))}
        />
        {progress !== null && (
          <ClashButton
            lang={lang}
            label={["Cancel " + progress + "%", "ยกเลิก " + progress + "%"]}
            description={["Stop the worker.", "หยุดการประมวลผล"]}
            onClick={onCancel}
          >
            <X size={14} />
          </ClashButton>
        )}
      </div>
      {exchange?.warnings.map((w) => (
        <ClashButton
          key={w.testGuid}
          lang={lang}
          disabled={!w.suggestedRightLocator}
          label={[
            tests.find((t) => t.guid === w.testGuid)?.name + " · Left = Right",
            tests.find((t) => t.guid === w.testGuid)?.name + " · ซ้าย = ขวา",
          ]}
          description={[
            "Apply suggested right set: " + w.suggestedRightLocator,
            "เปลี่ยนชุดด้านขวาเป็น " + w.suggestedRightLocator,
          ]}
          onClick={() => onFix(w.testGuid)}
        >
          <Wrench size={14} />
        </ClashButton>
      ))}
      <div className="flex flex-wrap items-center justify-between gap-2">
        <ClashTip
          lang={lang}
          label={["Search tests", "ค้นหาชุดทดสอบ"]}
          description={["Filter by test code or name.", "กรองด้วยรหัสหรือชื่อชุดทดสอบ"]}
        >
          <input
            className="h-8 w-56 rounded border border-slate-300 px-2"
            aria-label={th ? "ค้นหาชุดทดสอบ" : "Search tests"}
            placeholder={th ? "ค้นหาชุดทดสอบ (CT01..CT99)" : "Search tests (CT01..CT99)"}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </ClashTip>
        <div className="flex flex-wrap gap-1">
          {filters.map((f, i) => (
            <ClashButton
              key={i}
              lang={lang}
              label={f}
              description={["Filter the test matrix.", "กรองตารางชุดทดสอบ"]}
              active={filter === i}
              onClick={() => setFilter(i)}
            />
          ))}
        </div>
      </div>
      <div className="min-h-0 flex-1 overflow-auto rounded border border-slate-200">
        <table className="w-full border-separate border-spacing-0 text-left text-xs">
          <thead className="sticky top-0 z-20 bg-slate-100 text-[11px] font-bold text-slate-700">
            <tr>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5"></th>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5">{th ? "ชุดทดสอบ" : "Test"}</th>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5">{th ? "สถานะ" : "Status"}</th>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5">{th ? "ความสำคัญ" : "Priority"}</th>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5 text-right">Σ</th>
              {clashStatuses.map((s, i) => (
                <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5 text-right" key={s}>
                  <span className="inline-flex items-center gap-1">
                    <span className="inline-block h-2.5 w-1 rounded" style={{ backgroundColor: statusAccents[i] }} />
                    {tr(lang, statusLabels[s])}
                  </span>
                </th>
              ))}
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-slate-200 bg-slate-100 p-1.5 text-right">Issues</th>
            </tr>
          </thead>
          <tbody>
            {tests.map((t) => {
              const items = rows.filter((r) => r.testGuid === t.guid),
                links = items.filter(linked).length,
                counts = testStatusCounts(t, items);
              if (
                !t.name.toLowerCase().includes(search.toLowerCase()) ||
                (filter === 1 && counts.byStatus[0] + counts.byStatus[1] === 0 && !items.some((r) => ["Active", "New"].includes(r.status))) ||
                (filter === 2 && t.priorityRank !== 1) ||
                (filter === 3 && !links)
              )
                return null;
              return (
                <tr
                  key={t.guid}
                  className="cursor-pointer hover:bg-sky-50 [&>td]:border-t [&>td]:border-slate-200"
                  onClick={() => onOpen(t.guid)}
                >
                  <td className="p-1.5" onClick={(e) => e.stopPropagation()}>
                    <ClashTip
                      lang={lang}
                      label={["Select test", "เลือกชุดทดสอบ"]}
                      description={["Include this row in selected tests.", "รวมรายการนี้ในการรันชุดที่เลือก"]}
                    >
                      <input
                        type="checkbox"
                        aria-label={t.name}
                        checked={checked.includes(t.guid)}
                        onChange={(e) =>
                          setChecked(
                            e.target.checked ? [...checked, t.guid] : checked.filter((id) => id !== t.guid),
                          )
                        }
                      />
                    </ClashTip>
                  </td>
                  <td className="p-1.5">
                    <ClashTip
                      lang={lang}
                      label={[t.name, t.name]}
                      description={["Inspect clashes in 3D.", "เปิดรายการ Clash และโมเดล 3D"]}
                    >
                      <button
                        type="button"
                        className="cursor-pointer text-left font-semibold text-sky-800 hover:underline"
                        onClick={(e) => {
                          e.stopPropagation();
                          onOpen(t.guid);
                        }}
                      >
                        {t.name}
                      </button>
                    </ClashTip>
                    {t.matchedLeft != null && (
                      <small className="block font-mono text-slate-600">
                        A {t.matchedLeft} · B {t.matchedRight}
                      </small>
                    )}
                  </td>
                  <td className="whitespace-nowrap p-1.5">
                    <span className="rounded-full bg-slate-100 px-2 py-0.5 text-[11px] font-semibold text-slate-700">
                      {counts.total > 0
                        ? th
                          ? "พบ Clash"
                          : "Clashes found"
                        : t.lastRun || exchange?.mode === "clash_report"
                          ? th
                            ? "ตรวจแล้ว"
                            : "Done"
                          : th
                            ? "ยังไม่รัน"
                            : "Not run"}
                    </span>
                  </td>
                  <td className="p-1.5" onClick={(e) => e.stopPropagation()}>
                    <ClashTip
                      lang={lang}
                      label={["Priority", "ความสำคัญ"]}
                      description={["Set the priority of this test.", "กำหนดความสำคัญของชุดทดสอบนี้"]}
                    >
                      <select
                        className="h-7 rounded border border-slate-300 bg-white px-1 text-xs"
                        aria-label={th ? "ความสำคัญ" : "Priority"}
                        value={t.priorityRank}
                        onChange={(e) => onPriority(t.guid, Number(e.target.value))}
                      >
                        <option value={0}>—</option>
                        {[1, 2, 3].map((v) => (
                          <option value={v} key={v}>{v}</option>
                        ))}
                      </select>
                    </ClashTip>
                  </td>
                  <td className="p-1.5 text-right font-mono font-bold text-slate-900">
                    {counts.total}
                    {t.summary && items.length > 0 && items.length < t.summary.total && (
                      <small className="block font-normal text-[10px] text-slate-500">
                        ({items.length} {th ? "แถว" : "in XML"})
                      </small>
                    )}
                  </td>
                  {clashStatuses.map((s, i) => (
                    <td className={"p-1.5 text-right font-mono " + (counts.byStatus[i] > 0 ? "font-bold " + statusColors[i] : "text-slate-400")} key={s}>
                      {counts.byStatus[i]}
                    </td>
                  ))}
                  <td className="p-1.5 text-right font-mono">
                    {links > 0 ? (
                      <span className="rounded bg-sky-100 px-1.5 py-0.5 font-bold text-sky-800">{links}</span>
                    ) : (
                      <span className="text-slate-400">0</span>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {!tests.length && (
        <p className="rounded border border-dashed border-slate-300 p-4 text-center text-slate-600">
          {th
            ? "นำเข้า Clash Tests XML, Clash Report ZIP หรือเลือกโฟลเดอร์รายงาน (XML + *_files) เพื่อเริ่มตรวจ"
            : "Import a Clash XML, Report ZIP, or Report Folder (XML + *_files) to begin."}
        </p>
      )}
    </section>
  );
}
