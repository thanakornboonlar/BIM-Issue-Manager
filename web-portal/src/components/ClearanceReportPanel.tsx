"use client";

import React, { useEffect, useMemo, useRef, useState } from "react";
import { flushSync } from "react-dom";
import {
  AlignLeft, ArrowUpDown, Box, ChevronLeft, ChevronRight, Clock, Download, FileText,
  Image, Printer, RotateCcw, Search, X,
} from "lucide-react";
import { ALL_ISSUE_STATUSES, isIssueOverdue, type IssueSortMode } from "@/lib/issue-permissions";
import { portalAuthFetch } from "@/lib/auth-fetch";
import { hydrateIssueMediaDataUrls } from "@/lib/issue-media-client";
import {
  DEFAULT_REPORT_FILTER, REPORT_PHOTO_LABELS, buildReportExportFilename, buildReportFilterSummary,
  extractReportFilterOptions, filterAndSortReportIssues, hasActiveReportFilters, reportImageSource,
  serializeReportIssuesCsv, type ReportExportOptions, type ReportFilterState, type ReportPhotoFilter,
} from "@/lib/report-filter";
import { getStatusDotClass } from "@/lib/status-theme";
import type { BimIssueModel, IssueImageEntry } from "@/lib/types";
import { Button } from "./ui/Button";
import { StatusBadge } from "./ui/StatusBadge";
import { RichTooltip } from "./ui/RichTooltip";
import { IssueMediaImage } from "./ui/IssueMediaImage";

interface ClearanceReportPanelProps {
  lang: "th" | "en";
  projectCode: string;
  projectName: string;
  issues: BimIssueModel[];
  initialLevel?: string;
  onInspectIssue: (issueId: string) => void;
  accessToken?: string | null;
  includeClosed?: boolean;
}

interface LightboxState {
  issueDisplayId: string;
  issueTitle: string;
  images: IssueImageEntry[];
  index: number;
}

interface PrintSnapshot {
  issues: BimIssueModel[];
  filterSummary: string[];
  selectedCount: number;
  options: ReportExportOptions;
  nowUtcIso: string;
}

const CONTROL_FOCUS = "cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40";
const CHECKBOX_CLASS = `h-4 w-4 rounded accent-bim-brand disabled:cursor-not-allowed ${CONTROL_FOCUS}`;
const DEFAULT_EXPORT_OPTIONS: ReportExportOptions = { includeThumbnails: true, includeDescription: false };

function reportSelectOptions(
  values: string[],
  current: string,
  allLabel: string,
  labels: Record<string, string> = {},
): [string, string][] {
  const available = new Set(["__all__", ...values, current]);
  return [...available].map((value) => [value, value === "__all__" ? allLabel : (Object.hasOwn(labels, value) ? labels[value] : value)]);
}

function ReportSelect<T extends string>({
  label,
  value,
  options,
  onChange,
  isTH,
  description,
}: {
  label: string;
  value: T;
  options: readonly (readonly [T, string])[];
  onChange: (value: T) => void;
  isTH: boolean;
  description?: string;
}) {
  return (
    <RichTooltip layout="contents" title={label}
      description={description ?? (isTH ? `กรองประเด็นตาม${label}` : `Filter issues by ${label.toLowerCase()}.`)}
      hint={isTH ? "ใช้ปุ่มลูกศรเพื่อเลือก" : "Use the arrow keys to choose."}>
      <label className="flex min-w-0 items-center gap-1.5 text-[11px] font-semibold text-bim-ink2">
        <span className="shrink-0">{label}</span>
        <select
          value={value}
          onChange={(event) => onChange(event.currentTarget.value as T)}
          className={`h-8 min-w-0 max-w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-xs font-normal text-bim-ink transition-colors hover:border-bim-brand disabled:cursor-not-allowed motion-reduce:transition-none sm:max-w-52 ${CONTROL_FOCUS}`}
        >
          {options.map(([key, text]) => <option key={key} value={key}>{text}</option>)}
        </select>
      </label>
    </RichTooltip>
  );
}

function pickReportThumbnails(images: IssueImageEntry[] | undefined): {
  primary: IssueImageEntry | null;
  after: IssueImageEntry | null;
  all: IssueImageEntry[];
} {
  const valid = (images ?? [])
    .filter(reportImageSource)
    .sort((a, b) => (a.displayOrder ?? 0) - (b.displayOrder ?? 0));
  if (valid.length === 0) {
    return { primary: null, after: null, all: [] };
  }
  const beforeImg =
    valid.find((img) => img.imageRole === "Before") ??
    valid.find((img) => img.imageRole !== "After") ??
    null;
  const afterImg = valid.find((img) => img.imageRole === "After") ?? null;
  const primary = beforeImg ?? afterImg ?? valid[0];
  const after = beforeImg && afterImg && afterImg.id !== beforeImg.id ? afterImg : null;
  return { primary, after, all: valid };
}

function formatImageRoleLabel(role: IssueImageEntry["imageRole"]): string {
  if (role === "Before") return "BEFORE";
  if (role === "After") return "AFTER";
  return "REF";
}

function ReportSnapshots({
  images, displayId, printing, isTH, onOpen, accessToken,
}: {
  images: IssueImageEntry[];
  displayId: string;
  printing: boolean;
  isTH: boolean;
  onOpen: (images: IssueImageEntry[], target: IssueImageEntry) => void;
  accessToken?: string | null;
}) {
  const { primary, after, all } = pickReportThumbnails(images);
  if (!primary) {
    return (
      <div className="flex h-[52px] w-[112px] items-center justify-center rounded border border-dashed border-bim-lineStrong bg-bim-surfaceAlt text-[10px] font-medium text-bim-ink3">
        {isTH ? "ไม่มีรูป" : "No image"}
      </div>
    );
  }

  return (
    <div className="flex items-center gap-1.5">
      {(after ? [primary, after] : [primary]).map((image) => {
        const isAfter = image === after;
        const role = after ? (isAfter ? "After" : "Before") : "Snapshot";
        const label = isTH
          ? (after ? (isAfter ? "ขยายรูปหลังแก้ไข" : "ขยายรูปก่อนแก้ไข") : "ขยายรูปภาพ")
          : `Enlarge ${role.toLowerCase()}`;
        return (
          <RichTooltip key={image.id} layout="contents" title={label}
            description={isTH ? "เปิดรูปขนาดใหญ่ในตัวดูภาพของรายงาน" : "Open the full-size image in the report viewer."}
            hint={isTH ? "กด Esc เพื่อปิดตัวดูภาพ" : "Press Esc to close the viewer."}>
            <button type="button" onClick={() => onOpen(all, image)} aria-label={label}
              className={`group relative shrink-0 overflow-hidden rounded border border-bim-lineStrong bg-bim-surfaceAlt hover:border-bim-brand ${CONTROL_FOCUS}`}>
              <IssueMediaImage lang={isTH ? "th" : "en"} accessToken={accessToken} loading={printing ? "eager" : "lazy"} src={reportImageSource(image)} alt={`${displayId} ${role}`}
                className={`${after ? "h-[52px] w-[76px] print:h-10 print:w-14" : "h-[68px] w-[112px] print:h-12 print:w-20"} object-cover transition-transform group-hover:scale-105 motion-reduce:transform-none motion-reduce:transition-none print:transform-none`} />
              {after && (
                <span className={`absolute bottom-0.5 left-0.5 rounded px-1 py-0.5 text-[8px] font-bold leading-none text-white ${isAfter ? "bg-bim-success" : "bg-slate-900/80"} print:bg-white print:text-bim-ink`}>
                  {role.toUpperCase()}
                </span>
              )}
              {!after && all.length > 1 && (
                <span className="absolute right-1 top-1 rounded bg-slate-900/75 px-1.5 py-0.5 text-[9px] font-bold tabular-nums text-white print:hidden">
                  +{all.length - 1}
                </span>
              )}
            </button>
          </RichTooltip>
        );
      })}
    </div>
  );
}

export function ClearanceReportPanel({
  lang,
  projectCode,
  projectName,
  issues,
  initialLevel,
  onInspectIssue,
  accessToken,
  includeClosed = true,
}: ClearanceReportPanelProps) {
  const isTH = lang === "th";
  const allLabel = isTH ? "ทั้งหมด" : "All";
  const unassignedLabel = isTH ? "ยังไม่มอบหมาย" : "Unassigned";
  const resetLabel = isTH ? "ล้างตัวกรอง" : "Reset Filters";
  const enterHint = isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused.";
  const checkboxHint = isTH ? "กด Space เพื่อเปลี่ยนการเลือก" : "Press Space to change the selection.";
  const [filter, setFilter] = useState<ReportFilterState>(() => ({
    ...DEFAULT_REPORT_FILTER, level: initialLevel ?? DEFAULT_REPORT_FILTER.level,
  }));
  const [selectedIds, setSelectedIds] = useState<Set<string>>(() => new Set());
  const [exportOptions, setExportOptions] = useState(DEFAULT_EXPORT_OPTIONS);
  const [lightbox, setLightbox] = useState<LightboxState | null>(null);
  const [printSnapshot, setPrintSnapshot] = useState<PrintSnapshot | null>(null);
  const [printing, setPrinting] = useState(false);
  const [printError, setPrintError] = useState("");
  const reportRef = useRef<HTMLDivElement>(null);
  const selectAllRef = useRef<HTMLInputElement>(null);
  const nowUtcIso = new Date().toISOString();
  const todayUtc = nowUtcIso.slice(0, 10);
  const reportEligibleIssues = useMemo(
    () => issues.filter((issue) => issue.isPublished !== false && (includeClosed || issue.status !== "Closed")),
    [issues, includeClosed]
  );
  const visibleStatuses = useMemo(
    () => (includeClosed ? ALL_ISSUE_STATUSES : ALL_ISSUE_STATUSES.filter((s) => s !== "Closed")),
    [includeClosed]
  );
  const filterOptions = useMemo(() => extractReportFilterOptions(reportEligibleIssues, { includeClosed }), [reportEligibleIssues, includeClosed]);
  const filteredIssues = useMemo(() => filterAndSortReportIssues(reportEligibleIssues, { ...filter, includeClosed }, todayUtc), [reportEligibleIssues, filter, includeClosed, todayUtc]);
  const selectedIssues = useMemo(() => filteredIssues.filter((issue) => selectedIds.has(issue.id)), [filteredIssues, selectedIds]);
  const exportTargetIssues = selectedIssues.length ? selectedIssues : filteredIssues;
  const allSelected = selectedIssues.length > 0 && selectedIssues.length === filteredIssues.length;
  const hasActiveFilters = hasActiveReportFilters(filter);
  const filterSummary = buildReportFilterSummary(filter, lang);
  const layout = printSnapshot?.options ?? exportOptions;
  const renderedIssues = printSnapshot?.issues ?? filteredIssues;
  const kpiIssues = printSnapshot?.issues ?? exportTargetIssues;
  const reportSelectedCount = printSnapshot?.selectedCount ?? selectedIssues.length;
  const reportFilterSummary = printSnapshot?.filterSummary ?? filterSummary;
  const reportDate = printSnapshot?.nowUtcIso ?? nowUtcIso;
  const selectedLabel = isTH ? `เลือก ${reportSelectedCount} ประเด็น`
    : `Selected: ${reportSelectedCount} ${reportSelectedCount === 1 ? "issue" : "issues"}`;
  const selectAllLabel = isTH ? "เลือกทุกแถวที่กรอง" : "Select all filtered rows";
  const statusCounts = useMemo(() => {
    const counts = new Map<string, number>();
    for (const { status } of reportEligibleIssues) counts.set(status, (counts.get(status) ?? 0) + 1);
    return counts;
  }, [reportEligibleIssues]);

  const openActiveCount = kpiIssues.filter((issue) =>
    issue.status === "Open" || issue.status === "InProgress" || issue.status === "Pending").length;
  const inReviewCount = kpiIssues.filter((issue) => issue.status === "InReview").length;
  const closedCount = kpiIssues.filter((issue) => issue.status === "Closed").length;
  const levelOptions = reportSelectOptions(filterOptions.levels, filter.level, allLabel, { "(No Level)": isTH ? "ไม่ระบุชั้น" : "No Level" });
  const assigneeOptions = reportSelectOptions(
    filterOptions.hasUnassigned ? ["__unassigned__", ...filterOptions.assignees] : filterOptions.assignees,
    filter.assignee, allLabel, { "__unassigned__": unassignedLabel },
  );
  const showSource = filterOptions.hasSources || filter.sourceType !== "all";
  const showClashTest = filterOptions.clashTests.length > 0 || filter.clashTestName !== "__all__";
  const showRootCause = filterOptions.rootCauses.length > 0 || filter.rootCause !== "__all__";

  useEffect(() => {
    const level = initialLevel ?? DEFAULT_REPORT_FILTER.level;
    setFilter((current) => current.level === level ? current : { ...current, level });
  }, [initialLevel]);

  useEffect(() => {
    if (includeClosed) return;
    setFilter((current) =>
      current.statuses.includes("Closed")
        ? { ...current, statuses: current.statuses.filter((status) => status !== "Closed") }
        : current
    );
  }, [includeClosed]);

  useEffect(() => {
    setSelectedIds((current) => {
      if (!current.size) return current;
      const next = new Set(filteredIssues.filter((issue) => current.has(issue.id)).map((issue) => issue.id));
      return next.size === current.size ? current : next;
    });
  }, [filteredIssues]);

  useEffect(() => {
    if (selectAllRef.current) selectAllRef.current.indeterminate = selectedIssues.length > 0 && !allSelected;
  }, [allSelected, selectedIssues.length]);

  function updateFilter<K extends keyof ReportFilterState>(key: K, value: ReportFilterState[K]) {
    setFilter((current) => ({ ...current, [key]: value }));
  }

  function resetFilters() {
    setFilter(DEFAULT_REPORT_FILTER);
    setSelectedIds(new Set());
  }

  function toggleRow(id: string) {
    setSelectedIds((current) => {
      const next = new Set(current);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  useEffect(() => {
    if (!lightbox) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setLightbox(null);
      } else if (e.key === "ArrowLeft") {
        setLightbox((prev) =>
          prev && prev.images.length > 1
            ? { ...prev, index: (prev.index - 1 + prev.images.length) % prev.images.length }
            : prev
        );
      } else if (e.key === "ArrowRight") {
        setLightbox((prev) =>
          prev && prev.images.length > 1
            ? { ...prev, index: (prev.index + 1) % prev.images.length }
            : prev
        );
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [lightbox]);

  const openThumbnailLightbox = (
    iss: BimIssueModel,
    allImages: IssueImageEntry[],
    target: IssueImageEntry
  ) => {
    const idx = allImages.findIndex((x) => x.id === target.id);
    setLightbox({
      issueDisplayId: iss.displayId || iss.id,
      issueTitle: iss.title || "",
      images: allImages,
      index: idx >= 0 ? idx : 0,
    });
  };

  const handleDownloadCsv = () => {
    const csv = "\uFEFF" + serializeReportIssuesCsv(exportTargetIssues, { includeClosed, nowUtcIso });
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = buildReportExportFilename(projectCode, filter, "csv", nowUtcIso);
    a.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 0);
  };

  const handlePrint = async () => {
    if (printing || !exportTargetIssues.length) return;
    setPrinting(true);
    setPrintError("");
    setLightbox(null);
    try {
      const printRows = exportOptions.includeThumbnails
        ? await hydrateIssueMediaDataUrls(exportTargetIssues, {
            imagesOnly: true,
            accessToken,
            fetcher: (input, init) => portalAuthFetch(input, init, { mode: "interactive" }),
          })
        : exportTargetIssues;
      if (!reportRef.current) return;
      flushSync(() => setPrintSnapshot({
        issues: printRows, filterSummary, options: exportOptions,
        selectedCount: selectedIssues.length, nowUtcIso,
      }));
      if (exportOptions.includeThumbnails) {
        await Promise.all(Array.from(reportRef.current.querySelectorAll("img")).map((img) => img.decode()));
      }
      if (!reportRef.current) return;
      window.print();
    } catch {
      setPrintError(isTH ? "โหลดรูปไม่ครบสำหรับพิมพ์ กรุณาลองอีกครั้ง" : "Pictures could not be loaded for printing. Please retry.");
    } finally {
      setPrintSnapshot(null);
      setPrinting(false);
    }
  };

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface print:block print:h-auto print:overflow-visible print:border-0">
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5 print:hidden">
        <span className="inline-flex items-center gap-1.5 text-xs font-bold text-bim-ink">
          <FileText className="h-4 w-4 text-bim-brand" strokeWidth={2} />
          <span>{isTH ? "รายงานสรุปประเด็น 3D BIM Issues" : "3D BIM Issues Summary Report"}</span>
        </span>
        <div className="flex items-center gap-2">
          <RichTooltip layout="contents" title={isTH ? "ส่งออก CSV" : "Export CSV"}
            description={isTH ? "ดาวน์โหลดแถวที่เลือก หรือทุกแถวที่ผ่านตัวกรองเป็นไฟล์ CSV" : "Download checked rows, or all filtered rows, as a CSV file."}
            hint={enterHint}>
            <Button
              variant="secondary"
              size="md"
              className="tabular-nums motion-reduce:transition-none"
              leftIcon={<Download className="h-4 w-4 shrink-0" strokeWidth={1.9} />}
              disabled={exportTargetIssues.length === 0}
              onClick={handleDownloadCsv}
            >
              {isTH ? "ส่งออก CSV" : "Export CSV"} ({exportTargetIssues.length})
            </Button>
          </RichTooltip>
          <RichTooltip
            align="right"
            title={isTH ? "พิมพ์รายงาน" : "Print report"}
            description={isTH ? "เปิดหน้าพิมพ์สำหรับแถวในขอบเขตส่งออก" : "Open the print dialog for the rows in the export scope."}
            hint={isTH ? "เลือกบันทึกเป็น PDF ในหน้าพิมพ์ได้" : "Choose Save as PDF in the print dialog."}
          >
            <Button
              variant="primary"
              size="md"
              className="tabular-nums motion-reduce:transition-none"
              leftIcon={<Printer className="h-4 w-4 shrink-0" strokeWidth={1.9} />}
              disabled={printing || exportTargetIssues.length === 0}
              onClick={() => void handlePrint()}
            >
              {printing ? (isTH ? "กำลังเตรียมพิมพ์…" : "Preparing print…")
                : `${isTH ? "พิมพ์ / ส่งออก PDF" : "Print / Export PDF"} (${exportTargetIssues.length})`}
            </Button>
          </RichTooltip>
        </div>
      </div>
      <fieldset disabled={printing} className="min-w-0 shrink-0 space-y-2.5 border-b border-bim-line bg-bim-surface px-4 py-3 print:hidden">
        <legend className="sr-only">{isTH ? "ตัวกรองและขอบเขตการส่งออก" : "Report filters and export scope"}</legend>
        <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
          <div className="relative w-full sm:w-56">
            <Search aria-hidden className="pointer-events-none absolute left-2.5 top-2.5 h-3 w-3 text-bim-ink3" strokeWidth={1.85} />
            <RichTooltip layout="contents" title={isTH ? "ค้นหาประเด็น" : "Search issues"}
              description={isTH ? "ค้นหาจากรหัส ชื่อ รายละเอียด ชั้น ตำแหน่ง ผู้รับผิดชอบ ชุดทดสอบ หรือสาเหตุ" : "Search by ID, title, description, level, location, assignee, clash test, or root cause."}
              hint={isTH ? "ผลลัพธ์อัปเดตขณะพิมพ์" : "Results update as you type."}>
              <input
                type="search"
                aria-label={isTH ? "ค้นหาประเด็น" : "Search issues"}
                placeholder={isTH ? "ค้นหาประเด็น…" : "Search issues…"}
                value={filter.search}
                onChange={(event) => updateFilter("search", event.currentTarget.value)}
                className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface pl-8 pr-9 text-xs text-bim-ink outline-none hover:border-bim-brand focus-visible:ring-2 focus-visible:ring-bim-brand/40 [&::-webkit-search-cancel-button]:hidden"
              />
            </RichTooltip>
            {filter.search && (
              <RichTooltip layout="contents" title={isTH ? "ล้างคำค้นหา" : "Clear search"}
                description={isTH ? "ลบข้อความในช่องค้นหา" : "Remove the text in the search field."} hint={enterHint}>
                <button type="button" aria-label={isTH ? "ล้างคำค้นหา" : "Clear search"}
                  onClick={() => updateFilter("search", "")}
                  className={`absolute right-1 top-0.5 grid h-7 w-7 place-items-center rounded text-bim-ink2 hover:bg-bim-surfaceAlt ${CONTROL_FOCUS}`}>
                  <X aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />
                </button>
              </RichTooltip>
            )}
          </div>

          <div role="group" aria-label={isTH ? "สถานะ" : "Status"} className="flex flex-wrap items-center gap-1.5">
            <RichTooltip layout="contents" title={isTH ? "ทุกสถานะ" : "All statuses"}
              description={isTH ? "แสดงทุกสถานะ จำนวนบนป้ายนับจากทั้งอาคาร" : "Show every status. Counts are for the entire building."} hint={enterHint}>
              <Button variant="toggle" size="xs" active={filter.statuses.length === 0}
                aria-pressed={filter.statuses.length === 0} onClick={() => updateFilter("statuses", [])}
                className="rounded-full tabular-nums motion-reduce:transition-none">
                {allLabel} <span>({reportEligibleIssues.length})</span>
              </Button>
            </RichTooltip>
            {visibleStatuses.map((status) => {
              const active = filter.statuses.includes(status);
              return (
                <RichTooltip key={status} layout="contents" title={status}
                  description={isTH ? `เพิ่มหรือนำสถานะ ${status} ออกจากตัวกรอง จำนวนบนป้ายนับจากทั้งอาคาร`
                    : `Toggle ${status} in the status filter. Counts are for the entire building.`} hint={enterHint}>
                  <Button variant="toggle" size="xs" active={active} aria-pressed={active}
                    onClick={() => updateFilter("statuses", active
                      ? filter.statuses.filter((item) => item !== status)
                      : [...filter.statuses, status])}
                    className="rounded-full tabular-nums motion-reduce:transition-none">
                    <span aria-hidden className={`h-1.5 w-1.5 rounded-full ${getStatusDotClass(status) ?? ""}`} />
                    {status} <span>({statusCounts.get(status) ?? 0})</span>
                  </Button>
                </RichTooltip>
              );
            })}
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <RichTooltip layout="contents" title={isTH ? "เลยกำหนด" : "Overdue"}
              description={isTH ? "แสดงประเด็นที่ยังไม่ปิดและเลยวันครบกำหนดแล้ว" : "Show unresolved issues past their due date."} hint={enterHint}>
              <Button variant="toggle" size="xs" active={filter.overdueOnly} aria-pressed={filter.overdueOnly}
                className="rounded-full motion-reduce:transition-none"
                leftIcon={<Clock aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}
                onClick={() => updateFilter("overdueOnly", !filter.overdueOnly)}>
                {isTH ? "เลยกำหนด" : "Overdue"}
              </Button>
            </RichTooltip>
            {(hasActiveFilters || selectedIds.size > 0) && (
              <RichTooltip layout="contents" title={resetLabel}
                description={isTH ? "คืนค่าตัวกรองและการเรียงลำดับ พร้อมล้างแถวที่เลือก" : "Restore the default filters and sort, and clear checked rows."} hint={enterHint}>
                <Button size="xs" className="rounded-full motion-reduce:transition-none"
                  leftIcon={<RotateCcw aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />} onClick={resetFilters}>
                  {resetLabel}
                </Button>
              </RichTooltip>
            )}
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
          <ReportSelect isTH={isTH} label={isTH ? "ความสำคัญ" : "Priority"} value={filter.priority}
            onChange={(value) => updateFilter("priority", value)}
            options={[["all", allLabel], ["Critical", "Critical"], ["High", "High"], ["Normal", "Normal"], ["Low", "Low"]]} />
          <ReportSelect isTH={isTH} label={isTH ? "ชั้น" : "Level"} value={filter.level}
            onChange={(value) => updateFilter("level", value)}
            options={levelOptions} />
          <ReportSelect isTH={isTH} label={isTH ? "ผู้รับผิดชอบ" : "Assignee"} value={filter.assignee}
            onChange={(value) => updateFilter("assignee", value)}
            options={assigneeOptions} />
          <ReportSelect<ReportPhotoFilter> isTH={isTH} label={isTH ? "รูปภาพ" : "Photo"} value={filter.photoFilter}
            onChange={(value) => updateFilter("photoFilter", value)}
            options={[
              ["all", allLabel],
              ["has_before_after", REPORT_PHOTO_LABELS.has_before_after[lang]],
              ["missing_after", REPORT_PHOTO_LABELS.missing_after[lang]],
              ["has_image", REPORT_PHOTO_LABELS.has_image[lang]],
            ]} />
          {showSource && <ReportSelect isTH={isTH} label={isTH ? "แหล่งที่มา" : "Source"} value={filter.sourceType}
            onChange={(value) => updateFilter("sourceType", value)}
            options={[["all", allLabel], ["Manual", "Manual"], ["Clash", "Clash"], ["Viewpoint", "Viewpoint"]]} />}
          {showClashTest && <ReportSelect isTH={isTH} label={isTH ? "ชุดทดสอบการชน" : "Clash Test"} value={filter.clashTestName}
            onChange={(value) => updateFilter("clashTestName", value)}
            options={reportSelectOptions(filterOptions.clashTests, filter.clashTestName, allLabel)} />}
          {showRootCause && <ReportSelect isTH={isTH} label={isTH ? "สาเหตุหลัก" : "Root Cause"} value={filter.rootCause}
            onChange={(value) => updateFilter("rootCause", value)}
            options={reportSelectOptions(filterOptions.rootCauses, filter.rootCause, allLabel)} />}
          <div className="flex items-center gap-1">
            <ReportSelect<IssueSortMode> isTH={isTH} label={isTH ? "เรียงตาม" : "Sort"} value={filter.sortBy}
              description={isTH ? "เลือกหลักการเรียงแถวในตารางและไฟล์ส่งออก" : "Choose the row order for the table and exports."}
              onChange={(value) => updateFilter("sortBy", value)}
              options={[
                ["issueNo", isTH ? "รหัสประเด็น" : "Issue #"], ["updated", isTH ? "อัปเดตล่าสุด" : "Updated"],
                ["due", isTH ? "วันครบกำหนด" : "Due Date"], ["priority", isTH ? "ความสำคัญ" : "Priority"],
              ]} />
            <RichTooltip layout="contents" title={isTH ? "สลับทิศทางการเรียง" : "Reverse sort order"}
              description={isTH ? "กลับลำดับแถวในตารางและไฟล์ส่งออก" : "Reverse the row order for the table and exports."} hint={enterHint}>
              <Button size="sm" className="motion-reduce:transition-none" onClick={() => updateFilter("sortDir", filter.sortDir === "asc" ? "desc" : "asc")}
                aria-pressed={filter.sortDir === "desc"} aria-label={isTH ? "กลับลำดับการเรียง" : "Reverse sort order"}
                leftIcon={<ArrowUpDown aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}>
                {filter.sortDir === "asc" ? (isTH ? "ปกติ" : "Default") : (isTH ? "กลับลำดับ" : "Reversed")}
              </Button>
            </RichTooltip>
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 border-t border-bim-line pt-2.5">
          <div className="flex flex-wrap items-center gap-2">
            <p aria-live="polite" className="text-xs font-semibold tabular-nums text-bim-ink2">
              {selectedIssues.length > 0
                ? (isTH ? `เลือกส่งออก ${selectedIssues.length} จาก ${filteredIssues.length} ประเด็นที่กรอง`
                  : `Exporting ${selectedIssues.length} of ${filteredIssues.length} filtered issues`)
                : (isTH ? `แสดง ${filteredIssues.length} / ${reportEligibleIssues.length} ประเด็น · พร้อมส่งออก ${exportTargetIssues.length} รายการ`
                  : `Showing ${filteredIssues.length} of ${reportEligibleIssues.length} issues · Ready to export ${exportTargetIssues.length}`)}
            </p>
            {selectedIssues.length > 0 && (
              <RichTooltip layout="contents" title={isTH ? "ล้างการเลือก" : "Clear selection"}
                description={isTH ? "ส่งออกทุกแถวที่ผ่านตัวกรอง" : "Return to exporting all filtered rows."} hint={enterHint}>
                <Button size="xs" className="rounded-full motion-reduce:transition-none" onClick={() => setSelectedIds(new Set())}
                  leftIcon={<X aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}>
                  {isTH ? "ล้างการเลือก" : "Clear selection"}
                </Button>
              </RichTooltip>
            )}
          </div>
          <div role="group" aria-label={isTH ? "รูปแบบตารางและ PDF" : "Table and PDF layout"} className="flex flex-wrap items-center gap-1.5">
            <RichTooltip layout="contents" title={isTH ? "แสดงรูปภาพ" : "Show Snapshots"}
              description={isTH ? "แสดงหรือซ่อนคอลัมน์รูปภาพในตารางและ PDF" : "Show or hide the Snapshot column in the table and PDF."} hint={enterHint}>
              <Button variant="toggle" size="xs" active={exportOptions.includeThumbnails} aria-pressed={exportOptions.includeThumbnails}
                className="rounded-full motion-reduce:transition-none"
                leftIcon={<Image aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}
                onClick={() => setExportOptions((current) => ({ ...current, includeThumbnails: !current.includeThumbnails }))}>
                {isTH ? "แสดงรูปภาพ" : "Show Snapshots"}
              </Button>
            </RichTooltip>
            <RichTooltip layout="contents" title={isTH ? "แสดงรายละเอียด" : "Show Details"}
              description={isTH ? "แสดงรายละเอียด ตำแหน่ง วันครบกำหนด และสาเหตุในตารางและ PDF" : "Show description, location, due date, and root cause in the table and PDF."} hint={enterHint}>
              <Button variant="toggle" size="xs" active={exportOptions.includeDescription} aria-pressed={exportOptions.includeDescription}
                className="rounded-full motion-reduce:transition-none"
                leftIcon={<AlignLeft aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}
                onClick={() => setExportOptions((current) => ({ ...current, includeDescription: !current.includeDescription }))}>
                {isTH ? "แสดงรายละเอียด" : "Show Details"}
              </Button>
            </RichTooltip>
          </div>
        </div>
      </fieldset>
      {printError && <p role="alert" className="px-4 py-2 text-xs text-bim-danger print:hidden">{printError}</p>}

      <div ref={reportRef} className="min-h-0 flex-1 overflow-y-auto bg-bim-canvas p-4 print:overflow-visible print:bg-white print:p-0">
        <div className="mx-auto max-w-6xl rounded-lg border border-bim-lineStrong bg-white p-4 shadow-sm sm:p-6 print:max-w-none print:border-0 print:p-2 print:shadow-none">
          <div className="flex flex-wrap items-start justify-between gap-2 border-b-2 border-bim-brand pb-3">
            <div>
              <h2 className="text-base font-bold text-bim-ink">
                {projectCode} · {projectName} — BIM Clash &amp; Issue Report
              </h2>
              <div className="mt-0.5 text-xs text-bim-ink2">
                {isTH
                  ? "รายงานสรุปสถานะประเด็น 3D BIM Issue จากโมเดล .ifc และแพ็กเกจ .bimsync"
                  : "Unified 3D BIM Issue Tracking Status across .ifc and .bimsync"}
              </div>
            </div>
            <time dateTime={reportDate.slice(0, 10)} className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold tabular-nums text-bim-brandDark">
              {reportDate.slice(0, 10)}
            </time>
          </div>
          {(reportFilterSummary.length > 0 || reportSelectedCount > 0) && (
            <ul aria-label={isTH ? "ขอบเขตรายงาน" : "Report scope"} className="mt-3 flex flex-wrap gap-1.5 text-[11px]">
              {reportFilterSummary.map((summary) => (
                <li key={summary} className="min-w-0 max-w-full whitespace-pre-wrap break-words rounded-md border border-bim-line bg-bim-surfaceAlt px-2 py-0.5 text-bim-ink2">
                  {summary}
                </li>
              ))}
              {reportSelectedCount > 0 && (
                <li className="rounded-md border border-bim-brand/30 bg-bim-brandSoft px-2 py-0.5 font-bold tabular-nums text-bim-brandDark">
                  {selectedLabel}
                </li>
              )}
            </ul>
          )}

          <div className={`my-4 grid grid-cols-2 gap-3 print:break-inside-avoid ${includeClosed ? "sm:grid-cols-4 print:grid-cols-4" : "sm:grid-cols-3 print:grid-cols-3"}`}>
            <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
              <div className="text-[10px] font-bold uppercase text-bim-ink3">{isTH ? "ประเด็นทั้งหมด" : "Total Issues"}</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-ink">{kpiIssues.length}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-dangerSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-danger">{isTH ? "เปิด / กำลังดำเนินการ" : "Open / Active"}</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-danger">{openActiveCount}</div>
            </div>
            <div className="rounded-md border border-bim-line bg-bim-goldSoft p-3">
              <div className="text-[10px] font-bold uppercase text-bim-gold">{isTH ? "กำลังตรวจสอบ" : "In Review"}</div>
              <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-gold">{inReviewCount}</div>
            </div>
            {includeClosed && (
              <div className="rounded-md border border-bim-line bg-bim-successSoft p-3">
                <div className="text-[10px] font-bold uppercase text-bim-success">{isTH ? "ปิดแล้ว" : "Closed"}</div>
                <div className="mt-1 font-mono text-2xl font-bold tabular-nums text-bim-success">{closedCount}</div>
              </div>
            )}
          </div>

          {renderedIssues.length === 0 ? (
            <div className="flex flex-col items-center gap-3 rounded-md border border-dashed border-bim-lineStrong bg-bim-canvas px-4 py-8 text-center">
              <p className="text-sm font-semibold text-bim-ink2">
                {hasActiveFilters
                  ? (isTH ? "ไม่พบประเด็นที่ตรงกับตัวกรอง" : "No issues match the current filters.")
                  : (isTH ? "อาคารนี้ยังไม่มีประเด็น" : "This building has no issues yet.")}
              </p>
              {hasActiveFilters && (
                <RichTooltip layout="contents" title={resetLabel}
                  description={isTH ? "แสดงประเด็นทั้งหมดในอาคาร" : "Show all issues in the building."} hint={enterHint}>
                  <Button size="sm" onClick={resetFilters} className="motion-reduce:transition-none print:hidden"
                    leftIcon={<RotateCcw aria-hidden className="h-3.5 w-3.5" strokeWidth={1.85} />}>
                    {resetLabel}
                  </Button>
                </RichTooltip>
              )}
            </div>
          ) : (
          <div className="overflow-x-auto print:overflow-visible">
            <h3 className="mb-2 text-xs font-bold uppercase tabular-nums text-bim-ink3">
              {isTH ? "ประเด็น BIM" : "BIM Issues"}{" "}
              <span className="print:hidden">({renderedIssues.length})</span>
              <span className="hidden print:inline">({kpiIssues.length})</span>
            </h3>
            <table className="w-full border-collapse text-left text-xs print:text-[10px] print:[&_td]:px-1.5 print:[&_th]:px-1.5">
              <thead>
                <tr className="bg-[#0F172A] text-[11px] font-bold text-white print:bg-bim-surfaceAlt print:text-bim-ink">
                  <th scope="col" className="w-10 px-3 py-2.5 print:hidden">
                    <RichTooltip layout="contents" title={selectAllLabel}
                      description={isTH ? "เลือกหรือล้างการเลือกทุกแถวที่ผ่านตัวกรอง" : "Check or uncheck every filtered row."}
                      hint={checkboxHint}>
                      <input
                        ref={selectAllRef} type="checkbox" checked={allSelected} disabled={printing}
                        aria-label={selectAllLabel}
                        onChange={(event) => setSelectedIds(new Set(event.currentTarget.checked ? filteredIssues.map((issue) => issue.id) : []))}
                        className={`${CHECKBOX_CLASS} align-middle focus-visible:ring-white/70 print:hidden`}
                      />
                    </RichTooltip>
                  </th>
                  <th scope="col" className="px-3 py-2.5">{isTH ? "รหัส" : "ID"}</th>
                  {layout.includeThumbnails && <th scope="col" className="px-3 py-2.5">{isTH ? "รูปภาพ" : "Snapshot"}</th>}
                  <th scope="col" className="px-3 py-2.5">{isTH ? "ชื่อประเด็น" : "Title"}</th>
                  <th scope="col" className="px-3 py-2.5">{isTH ? "สถานะ" : "Status"}</th>
                  <th scope="col" className="px-3 py-2.5">{isTH ? "ความสำคัญ" : "Priority"}</th>
                  <th scope="col" className="px-3 py-2.5">{isTH ? "ชั้น" : "Level"}</th>
                  <th scope="col" className="px-3 py-2.5">{isTH ? "ผู้รับผิดชอบ" : "Assignee"}</th>
                  <th scope="col" className="px-3 py-2.5 print:hidden">{isTH ? "การดำเนินการ" : "Action"}</th>
                </tr>
              </thead>
              <tbody>
                {renderedIssues.map((iss, idx) => {
                  const selected = selectedIds.has(iss.id);
                  const displayId = iss.displayId || iss.id;
                  const rowSelectLabel = isTH ? `เลือกประเด็น ${displayId}` : `Select issue ${displayId}`;
                  const overdue = layout.includeDescription && isIssueOverdue(iss, reportDate);
                  return (
                    <tr
                      key={iss.id}
                      className={`break-inside-avoid align-top ${selected ? "bg-bim-brandSoft/40 print:bg-white"
                        : idx % 2 === 1 ? "bg-bim-rowAlt" : "bg-bim-surface"} ${
                        !printSnapshot && reportSelectedCount > 0 && !selected ? "print:hidden" : ""
                      }`}
                    >
                      <td className="border-b border-bim-line px-3 py-2.5 print:hidden">
                        <RichTooltip layout="contents" title={rowSelectLabel}
                          description={isTH ? "รวมแถวนี้ในขอบเขตส่งออก" : "Include this row in the export scope."} hint={checkboxHint}>
                          <input
                            type="checkbox" checked={selected} disabled={printing} aria-label={rowSelectLabel}
                            onChange={() => toggleRow(iss.id)} className={`${CHECKBOX_CLASS} align-middle print:hidden`}
                          />
                        </RichTooltip>
                      </td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5 font-mono font-bold tabular-nums text-bim-brandDark print:whitespace-normal print:[overflow-wrap:anywhere]">
                        {displayId}
                      </td>
                      {layout.includeThumbnails && (
                        <td className="border-b border-bim-line px-3 py-2">
                          <ReportSnapshots images={iss.images} displayId={displayId} isTH={isTH}
                            accessToken={accessToken}
                            printing={Boolean(printSnapshot)}
                            onOpen={(images, target) => openThumbnailLightbox(iss, images, target)} />
                        </td>
                      )}
                      <td className="min-w-32 border-b border-bim-line px-3 py-2.5 text-bim-ink [overflow-wrap:anywhere] print:min-w-24">
                        <div className="font-semibold">{iss.title}</div>
                        {layout.includeDescription && (
                          <div className="mt-1 space-y-0.5 text-[11px] leading-normal text-bim-ink2">
                            {iss.description?.trim() && <p className="whitespace-pre-line">{iss.description}</p>}
                            {iss.location?.trim() && <p>{isTH ? "ตำแหน่ง" : "Location"}: {iss.location}</p>}
                            {iss.dueDate?.trim() && (
                              <p className={`tabular-nums ${overdue ? "font-bold text-bim-danger" : ""}`}>
                                {isTH ? "ครบกำหนด" : "Due"}: {iss.dueDate.trim().slice(0, 10)}
                                {overdue && ` (${isTH ? "เลยกำหนด" : "Overdue"})`}
                              </p>
                            )}
                            {iss.rootCause?.trim() && <p>{isTH ? "สาเหตุหลัก" : "Root cause"}: {iss.rootCause}</p>}
                          </div>
                        )}
                      </td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5">
                        <StatusBadge status={iss.status} showDot />
                      </td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5">{iss.priority}</td>
                      <td className="border-b border-bim-line px-3 py-2.5">{iss.level || "—"}</td>
                      <td className="border-b border-bim-line px-3 py-2.5">{iss.assignee?.trim() || unassignedLabel}</td>
                      <td className="whitespace-nowrap border-b border-bim-line px-3 py-2.5 print:hidden">
                        <RichTooltip layout="contents" title={isTH ? "ดูในมุมมอง 3D" : "Inspect in 3D"}
                          description={isTH ? "เปิดประเด็นนี้ใน Workspace 3D" : "Open this issue in the 3D workspace."}
                          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                          <Button
                            variant="secondary"
                            size="xs"
                            disabled={printing}
                            className="motion-reduce:transition-none"
                            leftIcon={<Box className="h-3 w-3 shrink-0" strokeWidth={1.9} />}
                            onClick={() => onInspectIssue(iss.id)}
                          >
                            {isTH ? "ดูใน 3D" : "Inspect in 3D"}
                          </Button>
                        </RichTooltip>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          )}
        </div>
      </div>

      {lightbox && lightbox.images[lightbox.index] && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/75 p-4 print:hidden"
          onClick={() => setLightbox(null)}
        >
          <div
            className="flex max-h-[90vh] w-full max-w-4xl flex-col overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <div className="flex min-w-0 items-center gap-2">
                <span className="shrink-0 rounded bg-bim-brandSoft px-2 py-0.5 text-xs font-bold tabular-nums text-bim-brandDark">
                  {lightbox.issueDisplayId}
                </span>
                <span
                  className={`shrink-0 rounded px-1.5 py-0.5 text-[10px] font-bold ${
                    lightbox.images[lightbox.index].imageRole === "After"
                      ? "bg-bim-success text-white"
                      : lightbox.images[lightbox.index].imageRole === "Before"
                        ? "bg-slate-800 text-white"
                        : "bg-bim-neutralSoft text-bim-ink2"
                  }`}
                >
                  {formatImageRoleLabel(lightbox.images[lightbox.index].imageRole)}
                </span>
                <span className="truncate text-xs font-semibold text-bim-ink">{lightbox.issueTitle}</span>
              </div>
              <div className="flex shrink-0 items-center gap-2">
                <span className="text-[11px] font-semibold tabular-nums text-bim-ink2">
                  {lightbox.index + 1} / {lightbox.images.length}
                </span>
                <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                  description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button aria-label={isTH ? "ปิด" : "Close"}
                    type="button"
                    onClick={() => setLightbox(null)}
                    className={`rounded border border-bim-lineStrong bg-bim-surface px-2 py-0.5 text-xs font-bold text-bim-ink hover:bg-bim-dangerSoft hover:text-bim-danger ${CONTROL_FOCUS}`}
                  >
                    <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              </div>
            </div>

            <div className="relative flex flex-1 items-center justify-center overflow-auto bg-slate-900 p-3">
              {lightbox.images.length > 1 && (
                <RichTooltip layout="contents" title={isTH ? "ภาพก่อนหน้า" : "Previous image"}
                  description={isTH ? "แสดงภาพก่อนหน้า" : "Show the preceding snapshot."}
                  hint={isTH ? "คีย์ลัดลูกศรซ้าย" : "Shortcut: Left Arrow."}>
                  <button
                    type="button"
                    onClick={() =>
                      setLightbox((prev) =>
                        prev
                          ? { ...prev, index: (prev.index - 1 + prev.images.length) % prev.images.length }
                          : prev
                      )
                    }
                    aria-label={isTH ? "ภาพก่อนหน้า" : "Previous image"}
                    className={`absolute left-3 top-1/2 -translate-y-1/2 rounded-full bg-white/90 px-3 py-1.5 text-sm font-bold text-bim-ink shadow hover:bg-white ${CONTROL_FOCUS}`}
                  >
                    <ChevronLeft size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              )}
              <IssueMediaImage
                lang={lang}
                accessToken={accessToken}
                src={reportImageSource(lightbox.images[lightbox.index])}
                alt={`${lightbox.issueDisplayId} ${lightbox.index + 1}`}
                className="max-h-[74vh] max-w-full rounded object-contain"
              />
              {lightbox.images.length > 1 && (
                <RichTooltip layout="contents" title={isTH ? "ภาพถัดไป" : "Next image"}
                  description={isTH ? "แสดงภาพถัดไป" : "Show the following snapshot."}
                  hint={isTH ? "คีย์ลัดลูกศรขวา" : "Shortcut: Right Arrow."}>
                  <button
                    type="button"
                    onClick={() =>
                      setLightbox((prev) =>
                        prev ? { ...prev, index: (prev.index + 1) % prev.images.length } : prev
                      )
                    }
                    aria-label={isTH ? "ภาพถัดไป" : "Next image"}
                    className={`absolute right-3 top-1/2 -translate-y-1/2 rounded-full bg-white/90 px-3 py-1.5 text-sm font-bold text-bim-ink shadow hover:bg-white ${CONTROL_FOCUS}`}
                  >
                    <ChevronRight size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                  </button>
                </RichTooltip>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
