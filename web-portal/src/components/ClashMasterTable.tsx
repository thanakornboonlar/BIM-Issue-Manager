"use client";
import { useMemo, useRef, useState } from "react";
import {
  ArrowDown,
  ArrowUp,
  Cloud,
  FolderOpen,
  Play,
  RefreshCw,
  RotateCcw,
  Trash2,
  Upload,
  Wrench,
  X,
} from "lucide-react";
import { clashStatuses, type ClashExchange, type ClashResult, type ClashTest } from "@/lib/clash-xml-parser";
import {
  buildClashTestRows,
  clashMasterCountSortKey,
  clashMasterKpiTotals,
  filterClashTestRows,
  nextClashMasterSort,
  sortClashTestRows,
  type ClashMasterSortKey,
  type ClashMasterSortState,
} from "@/lib/clash-master-sort";
import type { CloudClashReportMeta } from "@/lib/types";
import { formatUploadMb } from "@/lib/r2-client-upload";
import { ClashButton, ClashTip, tr, type Language, type Label } from "./ClashControls";
import { ClashSortableTh } from "./ClashSortableTh";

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
    [checked, setChecked] = useState<string[]>([]),
    [sort, setSort] = useState<ClashMasterSortState | null>(null);
  const tests = exchange?.tests ?? [],
    rows = exchange?.reportItems ?? [],
    th = lang === "th";
  // Sorting: pre-compute every sortable metric once, then filter → sort for render.
  const testRows = useMemo(
    () => buildClashTestRows(tests, rows, linked, exchange?.mode),
    [tests, rows, linked, exchange?.mode],
  );
  const kpiTotals = useMemo(() => clashMasterKpiTotals(testRows), [testRows]);
  const visibleRows = useMemo(
    () => sortClashTestRows(filterClashTestRows(testRows, search, filter), sort),
    [testRows, search, filter, sort],
  );
  const handleSort = (key: ClashMasterSortKey) =>
    setSort((current) => nextClashMasterSort(current, key));
  const sortColumnLabel = (key: ClashMasterSortKey): Label => {
    if (key === "name") return ["Test", "ชุดทดสอบ"];
    if (key === "status") return ["Status", "สถานะ"];
    if (key === "priority") return ["Priority", "ความสำคัญ"];
    if (key === "total") return ["Total clashes", "รวม Clash"];
    if (key === "issues") return ["Linked issues", "Issues ที่เชื่อมแล้ว"];
    const index = Number(key.slice("count:".length));
    return statusLabels[clashStatuses[index]] ?? ["Clash", "Clash"];
  };

  const filters: Label[] = [
    ["All", "ทั้งหมด"],
    ["New / Active", "ใหม่ / กำลังแก้"],
    ["High", "สำคัญสูง"],
    ["Linked issues", "เชื่อมประเด็นแล้ว"],
  ];
  return (
    <section className="flex min-h-0 flex-col gap-3 overflow-auto rounded-lg border border-bim-line bg-bim-surface p-3 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-base font-bold text-bim-ink">Clash Detective</h2>
        {exchange && (
          <span className="rounded bg-bim-surfaceAlt px-2 py-0.5 font-mono text-[11px] text-bim-ink2">
            {exchange.mode === "clash_report" ? "Clash Report" : "Test Definitions"} · {exchange.batchName || "Navisworks"} ·{" "}
            {exchange.reportGroups.length} {th ? "กลุ่ม" : "groups"} · {rows.length} {th ? "แถว" : "rows"}
          </span>
        )}
      </div>
      {cloudStatus && (cloudStatus.meta || cloudStatus.state !== "idle") && (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-bim-line bg-bim-canvas px-3 py-1.5 text-[11.5px]">
          <div className="flex flex-wrap items-center gap-2">
            <Cloud
              size={14}
              className={
                cloudStatus.state === "error"
                  ? "text-red-600"
                  : cloudStatus.state === "saved"
                    ? "text-bim-brand"
                    : "text-bim-ink3"
              }
            />
            {cloudStatus.state === "loading" && (
              <span className="font-semibold text-bim-brandDark">
                {th ? "กำลังโหลดรายงาน Clash จาก Cloud..." : "Loading saved clash report from Cloud..."}
              </span>
            )}
            {cloudStatus.state === "uploading" && (
              <span className="font-semibold text-bim-brandDark">
                {th
                  ? `กำลังบันทึกรายงาน Clash ขึ้น Cloud (${cloudStatus.progress}%)`
                  : `Saving clash report to Cloud (${cloudStatus.progress}%)`}
              </span>
            )}
            {cloudStatus.state === "saved" && cloudStatus.meta && (
              <span className="text-bim-ink2">
                <b className="text-bim-brandDark">{th ? "บันทึกบน Cloud แล้ว" : "Saved on Cloud"}</b> ·{" "}
                <span className="font-mono">{cloudStatus.meta.fileName}</span> ·{" "}
                {formatUploadMb(cloudStatus.meta.sizeBytes)} ·{" "}
                <span className="text-bim-ink3">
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
      <div className="flex flex-wrap items-center gap-3 rounded-md border border-bim-line bg-bim-canvas px-3 py-2">
        <b className="font-mono text-bim-ink">
          {tests.length} {th ? "ชุดทดสอบ" : "tests"} · {kpiTotals.total} clashes
        </b>
        {clashStatuses.map((s, i) => (
          <span className={"inline-flex items-center gap-1 font-semibold " + statusColors[i]} key={s}>
            <span className="inline-block h-2 w-2 rounded-full" style={{ backgroundColor: statusAccents[i] }} />
            {tr(lang, statusLabels[s])} <span className="font-mono">{kpiTotals.byStatus[i]}</span>
          </span>
        ))}
        <b className="ml-auto rounded bg-bim-brandSoft px-2 py-0.5 font-mono text-bim-brandDark">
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
        <div className="flex flex-wrap items-center gap-2">
          <ClashTip
            lang={lang}
            label={["Search tests", "ค้นหาชุดทดสอบ"]}
            description={["Filter by test code or name.", "กรองด้วยรหัสหรือชื่อชุดทดสอบ"]}
          >
            <input
              className="h-8 w-56 rounded border border-bim-lineStrong px-2"
              aria-label={th ? "ค้นหาชุดทดสอบ" : "Search tests"}
              placeholder={th ? "ค้นหาชุดทดสอบ (CT01..CT99)" : "Search tests (CT01..CT99)"}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </ClashTip>
          {sort && (
            <span className="inline-flex h-8 items-center gap-1 rounded border border-bim-lineStrong bg-bim-brandSoft px-2 text-[11px] font-semibold text-bim-brandDark">
              {th ? "เรียงตาม" : "Sorted by"} {tr(lang, sortColumnLabel(sort.key))}
              {sort.dir === "asc" ? <ArrowUp size={12} strokeWidth={2.5} /> : <ArrowDown size={12} strokeWidth={2.5} />}
              <ClashTip
                lang={lang}
                label={["Clear sort", "ล้างการเรียง"]}
                description={["Restore the imported test order.", "กลับไปใช้ลำดับชุดทดสอบตามไฟล์ที่นำเข้า"]}
              >
                <button
                  type="button"
                  aria-label={th ? "ล้างการเรียง" : "Clear sort"}
                  onClick={() => setSort(null)}
                  className="inline-flex cursor-pointer items-center rounded p-0.5 text-bim-brand hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  <RotateCcw size={12} strokeWidth={2.5} />
                </button>
              </ClashTip>
            </span>
          )}
        </div>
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
      <div className="min-h-0 flex-1 overflow-auto rounded border border-bim-line">
        <table className="w-full border-separate border-spacing-0 text-left text-xs">
          <thead className="sticky top-0 z-20 bg-bim-surfaceAlt text-[11px] font-bold text-bim-ink2">
            <tr>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-bim-line bg-bim-surfaceAlt p-1.5"></th>
              <ClashSortableTh lang={lang} label={["Test", "ชุดทดสอบ"]} sortKey="name" sort={sort} onSort={handleSort} />
              <ClashSortableTh lang={lang} label={["Status", "สถานะ"]} sortKey="status" sort={sort} onSort={handleSort} />
              <ClashSortableTh lang={lang} label={["Priority", "ความสำคัญ"]} sortKey="priority" sort={sort} onSort={handleSort} />
              <ClashSortableTh lang={lang} label={["Total clashes", "รวม Clash"]} sortKey="total" sort={sort} onSort={handleSort} align="right">
                <span>Σ</span>
              </ClashSortableTh>
              {clashStatuses.map((s, i) => (
                <ClashSortableTh
                  key={s}
                  lang={lang}
                  label={statusLabels[s]}
                  sortKey={clashMasterCountSortKey(i)}
                  sort={sort}
                  onSort={handleSort}
                  align="right"
                >
                  <span className="inline-flex items-center gap-1">
                    <span className="inline-block h-2.5 w-1 rounded" style={{ backgroundColor: statusAccents[i] }} />
                    {tr(lang, statusLabels[s])}
                  </span>
                </ClashSortableTh>
              ))}
              <ClashSortableTh lang={lang} label={["Linked issues", "Issues ที่เชื่อมแล้ว"]} sortKey="issues" sort={sort} onSort={handleSort} align="right">
                <span>Issues</span>
              </ClashSortableTh>
            </tr>
          </thead>
          <tbody>
            {visibleRows.map((row) => {
              const t = row.test,
                items = row.items,
                links = row.links,
                counts = row.counts;
              return (
                <tr
                  key={t.guid}
                  className="cursor-pointer hover:bg-bim-brandSoft [&>td]:border-t [&>td]:border-bim-line"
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
                        className="cursor-pointer text-left font-semibold text-bim-brandDark hover:underline"
                        onClick={(e) => {
                          e.stopPropagation();
                          onOpen(t.guid);
                        }}
                      >
                        {t.name}
                      </button>
                    </ClashTip>
                    {t.matchedLeft != null && (
                      <small className="block font-mono text-bim-ink2">
                        A {t.matchedLeft} · B {t.matchedRight}
                      </small>
                    )}
                  </td>
                  <td className="whitespace-nowrap p-1.5">
                    <span className="rounded-full bg-bim-surfaceAlt px-2 py-0.5 text-[11px] font-semibold text-bim-ink2">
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
                        className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-1 text-xs"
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
                  <td className="p-1.5 text-right font-mono font-bold text-bim-ink">
                    {counts.total}
                    {t.summary && items.length > 0 && items.length < t.summary.total && (
                      <small className="block font-normal text-[10px] text-bim-ink3">
                        ({items.length} {th ? "แถว" : "in XML"})
                      </small>
                    )}
                  </td>
                  {clashStatuses.map((s, i) => (
                    <td className={"p-1.5 text-right font-mono " + (counts.byStatus[i] > 0 ? "font-bold " + statusColors[i] : "text-bim-ink3")} key={s}>
                      {counts.byStatus[i]}
                    </td>
                  ))}
                  <td className="p-1.5 text-right font-mono">
                    {links > 0 ? (
                      <span className="rounded bg-bim-brandSoft px-1.5 py-0.5 font-bold text-bim-brandDark">{links}</span>
                    ) : (
                      <span className="text-bim-ink3">0</span>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {!tests.length ? (
        <p className="rounded border border-dashed border-bim-lineStrong p-4 text-center text-bim-ink2">
          {th
            ? "นำเข้า Clash Tests XML, Clash Report ZIP หรือเลือกโฟลเดอร์รายงาน (XML + *_files) เพื่อเริ่มตรวจ"
            : "Import a Clash XML, Report ZIP, or Report Folder (XML + *_files) to begin."}
        </p>
      ) : !visibleRows.length ? (
        <p className="rounded border border-dashed border-bim-lineStrong p-3 text-center text-bim-ink2">
          {th
            ? "ไม่พบชุดทดสอบที่ตรงกับตัวกรอง/คำค้น — ลองล้างตัวกรองหรือคำค้นหา"
            : "No clash test matches the current search and filters — try clearing them."}
        </p>
      ) : null}
    </section>
  );
}
