import { issueMediaSource } from "./issue-media-client";
import { isIssueOverdue, sortIssues, type IssueSortMode } from "./issue-permissions";
import type { BimIssueModel, IssueImageEntry, IssuePriority, IssueSourceType, IssueStatus } from "./types";

export type ReportPhotoFilter = "all" | "has_before_after" | "missing_after" | "has_image";
export type ReportSourceFilter = "all" | IssueSourceType;
export type ReportSortDir = "asc" | "desc";

export interface ReportFilterState {
  search: string;
  statuses: IssueStatus[];
  priority: "all" | IssuePriority;
  level: string;
  assignee: string;
  sourceType: ReportSourceFilter;
  clashTestName: string;
  rootCause: string;
  overdueOnly: boolean;
  photoFilter: ReportPhotoFilter;
  includeDrafts?: boolean;
  includeClosed?: boolean;
  sortBy: IssueSortMode;
  sortDir: ReportSortDir;
}

export const DEFAULT_REPORT_FILTER: ReportFilterState = {
  search: "",
  statuses: [],
  priority: "all",
  level: "__all__",
  assignee: "__all__",
  sourceType: "all",
  clashTestName: "__all__",
  rootCause: "__all__",
  overdueOnly: false,
  photoFilter: "all",
  sortBy: "issueNo",
  sortDir: "asc",
};

export interface ReportExportOptions {
  includeThumbnails: boolean;
  includeDescription: boolean;
}

export const REPORT_PHOTO_LABELS = {
  has_before_after: { en: "Before + After", th: "รูปก่อนและหลังแก้ไข" },
  missing_after: { en: "Missing After", th: "ไม่มีรูปหลังแก้ไข" },
  has_image: { en: "Has Snapshot", th: "มีรูปภาพ" },
} satisfies Record<Exclude<ReportPhotoFilter, "all">, Record<"en" | "th", string>>;

const TH_STATUS_LABELS: Record<IssueStatus, string> = {
  Open: "เปิด",
  InProgress: "กำลังดำเนินการ",
  Pending: "รอดำเนินการ",
  InReview: "กำลังตรวจสอบ",
  Closed: "ปิดแล้ว",
};

const TH_PRIORITY_LABELS: Record<IssuePriority, string> = {
  Critical: "วิกฤต",
  High: "สูง",
  Normal: "ปกติ",
  Low: "ต่ำ",
};

const TH_SOURCE_LABELS: Record<IssueSourceType, string> = {
  Manual: "สร้างด้วยตนเอง",
  Clash: "การตรวจชน",
  Viewpoint: "จุดมุมมอง",
};

export function reportImageSource(image: IssueImageEntry): string | undefined {
  return issueMediaSource(image)?.trim() || undefined;
}

export function extractReportFilterOptions(
  issues: BimIssueModel[],
  options?: { includeDrafts?: boolean; includeClosed?: boolean }
) {
  const levels = new Set<string>();
  const assignees = new Set<string>();
  const clashTests = new Set<string>();
  const rootCauses = new Set<string>();
  let hasUnassigned = false;
  let hasSources = false;

  for (const issue of issues) {
    if (!options?.includeDrafts && issue.isPublished === false) continue;
    if (options?.includeClosed === false && issue.status === "Closed") continue;
    const level = issue.level?.trim();
    const assignee = issue.assignee?.trim();
    const clashTest = issue.clashTestName?.trim();
    const rootCause = issue.rootCause?.trim();
    if (level) levels.add(level);
    if (assignee) assignees.add(assignee);
    else hasUnassigned = true;
    if (clashTest) clashTests.add(clashTest);
    if (rootCause) rootCauses.add(rootCause);
    if (issue.sourceType) hasSources = true;
  }

  const sorted = (values: Set<string>) => [...values].sort((a, b) => a.localeCompare(b));
  return {
    levels: sorted(levels),
    assignees: sorted(assignees),
    clashTests: sorted(clashTests),
    rootCauses: sorted(rootCauses),
    hasUnassigned,
    hasSources,
  };
}

export function hasActiveReportFilters(filter: ReportFilterState): boolean {
  return Boolean(filter.search.trim()) || filter.statuses.length > 0 ||
    filter.priority !== "all" || filter.level !== "__all__" || filter.assignee !== "__all__" ||
    filter.sourceType !== "all" || filter.clashTestName !== "__all__" || filter.rootCause !== "__all__" ||
    filter.overdueOnly || filter.photoFilter !== "all";
}

function matchesPhotoFilter(images: IssueImageEntry[], filter: ReportPhotoFilter): boolean {
  if (filter === "all") return true;
  const after = images.some((image) => image.imageRole === "After" && reportImageSource(image));
  if (filter === "missing_after") return !after;
  const before = images.some((image) => image.imageRole !== "After" && reportImageSource(image));
  return filter === "has_before_after" ? before && after : before || after;
}

export function filterAndSortReportIssues(
  issues: BimIssueModel[],
  filter: ReportFilterState,
  nowUtcIso = new Date().toISOString(),
): BimIssueModel[] {
  const query = filter.search.trim().toLowerCase();
  const statuses = new Set(filter.statuses);
  const filtered = issues.filter((issue) => {
    if (!filter.includeDrafts && issue.isPublished === false) return false;
    if (filter.includeClosed === false && issue.status === "Closed") return false;
    const level = issue.level?.trim() || "(No Level)";
    const assignee = issue.assignee?.trim() || "__unassigned__";
    if (statuses.size && !statuses.has(issue.status)) return false;
    if (filter.priority !== "all" && issue.priority !== filter.priority) return false;
    if (filter.level !== "__all__" && level !== filter.level) return false;
    if (filter.assignee !== "__all__" && assignee !== filter.assignee) return false;
    if (filter.sourceType !== "all" && issue.sourceType !== filter.sourceType) return false;
    if (filter.clashTestName !== "__all__" && issue.clashTestName?.trim() !== filter.clashTestName) return false;
    if (filter.rootCause !== "__all__" && issue.rootCause?.trim() !== filter.rootCause) return false;
    if (filter.overdueOnly && !isIssueOverdue(issue, nowUtcIso)) return false;
    if (!matchesPhotoFilter(issue.images ?? [], filter.photoFilter)) return false;

    return !query || [
      issue.displayId, issue.title, issue.description, issue.level, issue.location,
      issue.assignee, issue.clashTestName, issue.rootCause,
    ].some((value) => value?.toLowerCase().includes(query));
  });

  const sorted = sortIssues(filtered, filter.sortBy);
  return filter.sortDir === "desc" ? sorted.reverse() : sorted;
}

export function buildReportFilterSummary(filter: ReportFilterState, lang: "th" | "en"): string[] {
  const th = lang === "th";
  const summary: string[] = [];
  if (filter.search.trim()) summary.push(`${th ? "ค้นหา" : "Search"}: "${filter.search.trim()}"`);
  if (filter.statuses.length) {
    summary.push(`${th ? "สถานะ" : "Status"}: ${filter.statuses.map((status) => th ? TH_STATUS_LABELS[status] : status).join(", ")}`);
  }
  if (filter.priority !== "all") summary.push(`${th ? "ความสำคัญ" : "Priority"}: ${th ? TH_PRIORITY_LABELS[filter.priority] : filter.priority}`);
  if (filter.level !== "__all__") {
    const level = th && filter.level === "(No Level)" ? "ไม่ระบุชั้น" : filter.level;
    summary.push(`${th ? "ชั้น" : "Level"}: ${level}`);
  }
  if (filter.assignee !== "__all__") {
    const assignee = filter.assignee === "__unassigned__" ? (th ? "ยังไม่มอบหมาย" : "Unassigned") : filter.assignee;
    summary.push(`${th ? "ผู้รับผิดชอบ" : "Assignee"}: ${assignee}`);
  }
  if (filter.sourceType !== "all") summary.push(`${th ? "แหล่งที่มา" : "Source"}: ${th ? TH_SOURCE_LABELS[filter.sourceType] : filter.sourceType}`);
  if (filter.clashTestName !== "__all__") summary.push(`${th ? "ชุดทดสอบการชน" : "Clash test"}: ${filter.clashTestName}`);
  if (filter.rootCause !== "__all__") summary.push(`${th ? "สาเหตุหลัก" : "Root cause"}: ${filter.rootCause}`);
  if (filter.overdueOnly) summary.push(th ? "เฉพาะที่เลยกำหนด" : "Overdue only");
  if (filter.photoFilter !== "all") summary.push(`${th ? "รูปภาพ" : "Photo"}: ${REPORT_PHOTO_LABELS[filter.photoFilter][lang]}`);
  return summary;
}

function filenamePart(value: string): string {
  return value.normalize("NFC").trim()
    .replace(/[^\p{L}\p{M}\p{N}_-]+/gu, "-")
    .slice(0, 64)
    .replace(/^[-_]+|[-_]+$/g, "");
}

export function buildReportExportFilename(
  projectCode: string,
  filter: ReportFilterState,
  ext: "csv",
  nowUtcIso = new Date().toISOString(),
): string {
  const summary = buildReportFilterSummary(filter, "en");
  let scope = summary.length ? "filtered" : "all";
  if (summary.length === 1) {
    const singleScope = filter.statuses.length === 1 ? filter.statuses[0] : filter.level;
    if (singleScope !== "__all__") scope = filenamePart(singleScope.toLowerCase()) || scope;
  }
  return `${filenamePart(projectCode) || "bim"}-issues-report-${scope}-${nowUtcIso.slice(0, 10)}.${ext}`;
}

function escapeCsvCell(value: string): string {
  // Excel can interpret a formula after leading whitespace or control characters.
  const safe = /^[\s\p{Cc}]*[=+\-@]|^[\t\r\n]/u.test(value) ? `'${value}` : value;
  return /[",\r\n]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe;
}

export function serializeReportIssuesCsv(
  issues: BimIssueModel[],
  options?: { includeDescription?: boolean; includeDrafts?: boolean; includeClosed?: boolean; nowUtcIso?: string },
): string {
  const includeDescription = options?.includeDescription !== false;
  const nowUtcIso = options?.nowUtcIso ?? new Date().toISOString();
  const exportRows = issues.filter(
    (issue) =>
      (options?.includeDrafts || issue.isPublished !== false) &&
      (options?.includeClosed !== false || issue.status !== "Closed")
  );
  const columns = [
    "DisplayId", "Title", "Status", "Priority", "Level", "Location", "Assignee", "Watchers",
    "DueDate", "Overdue", "IssueType", "SourceType", "ClashTest", "RootCause", "ImageCount", "UpdatedAtUtc",
  ];
  if (includeDescription) columns.push("Description");

  const rows = exportRows.map((issue) => {
    const cells = [
      issue.displayId || issue.id, issue.title ?? "", issue.status ?? "", issue.priority ?? "",
      issue.level ?? "", issue.location ?? "", issue.assignee?.trim() || "Unassigned",
      (issue.watchers ?? []).join("; "), issue.dueDate ?? "", isIssueOverdue(issue, nowUtcIso) ? "Yes" : "No",
      issue.issueType ?? "", issue.sourceType ?? "", issue.clashTestName ?? "", issue.rootCause ?? "",
      String((issue.images ?? []).filter(reportImageSource).length), issue.updatedAtUtc ?? "",
    ];
    if (includeDescription) cells.push(issue.description ?? "");
    return cells.map(escapeCsvCell).join(",");
  });

  return [columns.join(","), ...rows].join("\r\n");
}
