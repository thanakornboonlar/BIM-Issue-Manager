"use client";
import { useCallback, useMemo, useState } from "react";
import { ArrowDown, ArrowLeft, ArrowUp, FileDown, ListChecks, MoreHorizontal, RotateCcw, X } from "lucide-react";
import { clashReference } from "@/lib/clash-dedup";
import { groupClashes, type GroupMode } from "@/lib/clash-geometry";
import { clashStatuses, findClashReportGroup, type ClashReportGroup, type ClashResult, type ClashTest } from "@/lib/clash-xml-parser";
import { ensureGuid } from "@/lib/bimsync-exporter";
import type { BimIssueModel, DeletedSourceTombstone } from "@/lib/types";
import type { ClashHighlight } from "@/lib/clash-workspace";
import {
  nextClashResultSort,
  sortClashResults,
  type ClashResultSortKey,
  type ClashResultSortState,
} from "@/lib/clash-result-sort";
import { ClashButton, ClashTip, tr, type Language, type Label } from "./ClashControls";
import { ClashContextMenu, type ClashAction } from "./ClashContextMenu";
import { ClashPriorityBadge } from "./ClashPriorityBadge";
import { ClashSortableTh } from "./ClashSortableTh";
import { statusLabels, statusColors } from "./ClashMasterTable";
export type Guard = { duplicate?: BimIssueModel; tombstone?: DeletedSourceTombstone };
export interface ClashTarget {
  row: ClashResult;
  group?: boolean;
  members?: ClashResult[];
}
export function ClashDrillDownSplitView({
  lang,
  test,
  tests,
  rows,
  reportGroups = [],
  current,
  currentIsGroup = false,
  onSelect,
  onTest,
  onBack,
  onEdit,
  onCreate,
  guard,
  onLinked,
  busy,
  options,
  onOptions,
}: {
  lang: Language;
  test: ClashTest;
  tests: ClashTest[];
  rows: ClashResult[];
  reportGroups?: ClashReportGroup[];
  current?: ClashResult;
  currentIsGroup?: boolean;
  onSelect: (r: ClashResult, members?: ClashResult[]) => void;
  onTest: (id: string) => void;
  onBack: () => void;
  onEdit: (id: string, change: Partial<ClashResult>) => void;
  onCreate: (rows: ClashTarget[], batch: boolean) => void;
  guard: (target: ClashTarget) => Guard;
  onLinked: (id: string) => void;
  busy: boolean;
  options: Omit<ClashHighlight, "row">;
  onOptions: (o: Omit<ClashHighlight, "row">) => void;
}) {
  const [mode, setMode] = useState<GroupMode>(
      rows.some((r) => r.groupGuid || r.groupName) ? "Report groups" : "Ungrouped",
    ),
    [checked, setChecked] = useState<string[]>([]),
    [checkedGroups, setCheckedGroups] = useState<string[]>([]),
    [collapsed, setCollapsed] = useState<string[]>([]);
  const [menu, setMenu] = useState<{ target: ClashTarget; x: number; y: number } | null>(null),
    [resultSort, setResultSort] = useState<ClashResultSortState | null>(null);
  const close = useCallback(() => setMenu(null), []),
    th = lang === "th";
  // Linked issue ids are resolved once per render pass so the comparator stays O(1).
  const issueIds = useMemo(() => {
    const ids = new Map<string, string>();
    rows.forEach((row) => {
      const duplicate = guard({ row }).duplicate;
      ids.set(row.id, duplicate ? String(duplicate.displayId) : "");
    });
    return ids;
  }, [rows, guard]);
  const sorted = useMemo(
    () =>
      sortClashResults(rows, resultSort, {
        origin: current?.pointMeters,
        issueId: (row) => issueIds.get(row.id) ?? "",
        defaultPriorityRank: test.priorityRank,
      }),
    [rows, resultSort, current, issueIds, test.priorityRank],
  );
  const groups = useMemo(() => groupClashes(sorted, mode), [sorted, mode]);
  const groupEntries = useMemo(
    () =>
      Array.from(groups, ([k, items]) => {
        const first = items[0];
        const gMeta =
          mode === "Report groups"
            ? findClashReportGroup(reportGroups, test.guid, first.groupGuid, first.groupName)
            : undefined;
        const target: ClashTarget = {
          row: {
            ...first,
            name: gMeta?.name || first.groupName || k,
            level: gMeta?.level || first.level,
            gridLocation: gMeta?.gridLocation || first.gridLocation,
            assignedTo: gMeta?.assignedTo || first.assignedTo,
            pointMeters: gMeta?.pointMeters ?? first.pointMeters,
            penetrationMeters: gMeta?.penetrationMeters ?? first.penetrationMeters,
            sides: gMeta?.sides.length ? gMeta.sides : first.sides,
            beforeImage: gMeta?.beforeImage || first.beforeImage,
            groupGuid:
              mode === "Report groups" && (first.groupGuid || gMeta?.guid)
                ? first.groupGuid || gMeta?.guid
                : ensureGuid(
                    test.guid +
                      mode +
                      items
                        .map((r) => r.id)
                        .sort()
                        .join("|"),
                    "group",
                  ),
          },
          group: true,
          members: items,
        };
        const isRealGroup =
          mode !== "Ungrouped" &&
          (mode !== "Report groups" || Boolean(first.groupGuid || first.groupName));
        const groupGuard = isRealGroup ? guard(target) : {};
        return {
          key: k,
          items,
          gMeta,
          target,
          isRealGroup,
          linkedGroupIssue: groupGuard.duplicate,
          groupTombstone: groupGuard.tombstone,
        };
      }),
    [groups, mode, reportGroups, test.guid, guard],
  );
  const handleSort = (key: ClashResultSortKey) =>
    setResultSort((currentSort) => nextClashResultSort(currentSort, key));
  const sortColumnLabel = (key: ClashResultSortKey): Label => {
    switch (key) {
      case "name":
        return ["Name", "ชื่อ"];
      case "status":
        return ["Status", "สถานะ"];
      case "priority":
        return ["Priority", "ความสำคัญ"];
      case "level":
        return ["Level", "ชั้น"];
      case "grid":
        return ["Grid", "Grid"];
      case "found":
        return ["Found", "วันที่พบ"];
      case "assignee":
        return ["Assignee", "ผู้รับผิดชอบ"];
      case "issue":
        return ["BIM Issue", "BIM Issue"];
      default:
        return ["Distance from pin", "ระยะจากหมุด"];
    }
  };
  const checkedGroupSet = useMemo(() => new Set(checkedGroups), [checkedGroups]);
  const checkedRowSet = useMemo(() => new Set(checked), [checked]);
  const checkedGroupEntries = useMemo(
    () => groupEntries.filter((entry) => entry.isRealGroup && checkedGroupSet.has(entry.key)),
    [groupEntries, checkedGroupSet],
  );
  const childIdsInCheckedGroups = useMemo(
    () => new Set(checkedGroupEntries.flatMap((entry) => entry.items.map((r) => r.id))),
    [checkedGroupEntries],
  );
  const selectedStandaloneRows = useMemo(
    () =>
      rows
        .filter((r) => checkedRowSet.has(r.id) && !childIdsInCheckedGroups.has(r.id))
        .map((row) => ({ row })),
    [rows, checkedRowSet, childIdsInCheckedGroups],
  );
  const selectedTargets: ClashTarget[] = useMemo(
    () => [...checkedGroupEntries.map((entry) => entry.target), ...selectedStandaloneRows],
    [checkedGroupEntries, selectedStandaloneRows],
  );
  const selected = useMemo(
    () => rows.filter((r) => checkedRowSet.has(r.id)).map((row) => ({ row })),
    [rows, checkedRowSet],
  );
  const selectableGroupKeys = useMemo(
    () =>
      groupEntries
        .filter((entry) => entry.isRealGroup && !entry.linkedGroupIssue && !entry.groupTombstone)
        .map((entry) => entry.key),
    [groupEntries],
  );
  const selectableStandaloneRowIds = useMemo(
    () =>
      groupEntries
        .filter((entry) => !entry.isRealGroup)
        .flatMap((entry) => entry.items)
        .filter((r) => {
          const g = guard({ row: r });
          return !g.duplicate && !g.tombstone;
        })
        .map((r) => r.id),
    [groupEntries, guard],
  );
  const totalSelectableCount = selectableGroupKeys.length + selectableStandaloneRowIds.length;
  const selectedSelectableCount =
    selectableGroupKeys.filter((k) => checkedGroupSet.has(k)).length +
    selectableStandaloneRowIds.filter((id) => checkedRowSet.has(id)).length;
  const allSelectableChecked = totalSelectableCount > 0 && selectedSelectableCount === totalSelectableCount;
  const someSelectableChecked = selectedSelectableCount > 0 && !allSelectableChecked;
  const groupSelCount = checkedGroupEntries.length;
  const singleSelCount = selectedStandaloneRows.length;
  const coveredClashesCount = selectedTargets.reduce((sum, t) => sum + (t.members?.length ?? 1), 0);
  const batchCreateLabel: Label = [
    selectedTargets.length === 0
      ? "Batch create (0)"
      : groupSelCount > 0 && singleSelCount > 0
        ? `Batch create (${groupSelCount} ${groupSelCount === 1 ? "group" : "groups"} + ${singleSelCount} ${singleSelCount === 1 ? "item" : "items"})`
        : groupSelCount > 0
          ? `Batch create (${groupSelCount} ${groupSelCount === 1 ? "group" : "groups"})`
          : `Batch create (${singleSelCount})`,
    selectedTargets.length === 0
      ? "สร้างเป็นชุด (0)"
      : groupSelCount > 0 && singleSelCount > 0
        ? `สร้างเป็นชุด (${groupSelCount} กลุ่ม + ${singleSelCount} รายการ)`
        : groupSelCount > 0
          ? `สร้างเป็นชุด (${groupSelCount} กลุ่ม)`
          : `สร้างเป็นชุด (${singleSelCount})`,
  ];
  const selectAllUnlinked = () => {
    setCheckedGroups(selectableGroupKeys);
    setChecked(selectableStandaloneRowIds);
  };
  const clearAllSelection = () => {
    setCheckedGroups([]);
    setChecked([]);
  };
  const toggleGroupSelection = (groupKey: string, items: ClashResult[], checkedNext: boolean) => {
    if (checkedNext) {
      const childSet = new Set(items.map((item) => item.id));
      setCheckedGroups((prev) => (prev.includes(groupKey) ? prev : [...prev, groupKey]));
      setChecked((prev) => prev.filter((id) => !childSet.has(id)));
    } else {
      setCheckedGroups((prev) => prev.filter((k) => k !== groupKey));
    }
  };
  const entries: ClashAction[] = [];
  if (menu) {
    const { target } = menu,
      { row } = target,
      { duplicate } = guard(target);
    const edit = (change: Partial<ClashResult>) =>
      (target.members ?? [row]).forEach((r) => onEdit(r.id, change));
    entries.push(
      {
        label: ["Create BIM issue", "สร้างประเด็น BIM"],
        description: ["Capture this clash in the shared editor.", "บันทึก Clash ผ่านหน้าต่างสร้างประเด็น"],
        disabled: busy || !!duplicate,
        run: () => onCreate([target], false),
      },
      {
        label: batchCreateLabel,
        description: ["Create one issue per selected group or clash, skipping linked and deleted items.", "สร้าง 1 ประเด็นต่อ 1 กลุ่มหรือรายการที่เลือก ข้ามรายการซ้ำและที่เคยลบ"],
        disabled: busy || !selectedTargets.length,
        run: () => onCreate(selectedTargets, true),
      },
      {
        label: ["Open linked issue", "เปิดประเด็นที่เชื่อม"],
        description: ["Show the issue in the building workspace.", "แสดงประเด็นในพื้นที่ทำงานอาคาร"],
        disabled: !duplicate,
        run: () => duplicate && onLinked(duplicate.id),
      },
      ...clashStatuses.map((s) => ({
        label: statusLabels[s],
        description: ["Set clash status.", "เปลี่ยนสถานะ Clash"] as Label,
        run: () => edit({ status: s }),
      })),
      {
        label: ["Assign to", "มอบหมาย"],
        description: ["Set the assignee for this result.", "ตั้งผู้รับผิดชอบรายการนี้"],
        run: () => {
          const v = prompt(th ? "ผู้รับผิดชอบ" : "Assignee", row.assignedTo);
          if (v !== null) edit({ assignedTo: v.trim() });
        },
      },
      {
        label: ["Copy name", "คัดลอกชื่อ"],
        description: ["Copy the result name.", "คัดลอกชื่อรายการ"],
        run: () => void navigator.clipboard.writeText(row.name),
      },
      {
        label: ["Rename", "เปลี่ยนชื่อ"],
        description: ["Edit the clash name.", "แก้ไขชื่อ Clash"],
        run: () => {
          const v = prompt(th ? "ชื่อใหม่" : "New name", row.name);
          if (v?.trim()) edit({ name: v.trim() });
        },
      },
      {
        label: ["Group selected", "จัดกลุ่มรายการที่เลือก"],
        description: ["Combine checked clashes into a group.", "รวมรายการที่เลือกเป็นกลุ่ม"],
        disabled: selected.length < 2,
        run: () => {
          const g = crypto.randomUUID();
          selected.forEach((t) => onEdit(t.row.id, { groupGuid: g, groupName: row.name }));
          setMode("Report groups");
        },
      },
      {
        label: ["Ungroup", "แยกกลุ่ม"],
        description: ["Remove report group membership.", "ยกเลิกการจัดกลุ่มรายการนี้"],
        run: () => edit({ groupGuid: undefined, groupName: undefined }),
      },
      {
        label: ["Sort by proximity", "เรียงตามระยะ"],
        description: ["Order results by distance from this pin.", "เรียงตามระยะจากหมุดนี้"],
        run: () => {
          onSelect(row, target.members);
          setResultSort({ key: "distance", dir: "asc" });
        },
      },
    );
  }
  const open = (e: { preventDefault(): void; clientX: number; clientY: number }, target: ClashTarget) => {
    e.preventDefault();
    onSelect(target.row, target.members);
    setMenu({ target, x: e.clientX, y: e.clientY });
  };
  const report = () => {
    const cell = (s: string) => '"' + (/^[=+@-]/.test(s) ? "'" : "") + s.replace(/"/g, '""') + '"';
    const lines = [
      ["Name", "Status", "Level", "Grid", "Assignee", "Issue"],
      ...sorted.map((r) => [
        r.name,
        r.status,
        r.level,
        r.gridLocation,
        r.assignedTo,
        guard({ row: r }).duplicate?.displayId ?? "",
      ]),
    ];
    const url = URL.createObjectURL(
      new Blob(["\uFEFF" + lines.map((line) => line.map(cell).join(",")).join("\r\n")], {
        type: "text/csv;charset=utf-8",
      }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = test.name + ".csv";
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };
  return (
    <section className="flex min-h-0 min-w-0 flex-col gap-2 overflow-auto rounded-lg border bg-bim-surface p-3 text-xs">
      <div className="flex flex-wrap items-center gap-2">
        <ClashButton
          lang={lang}
          label={["All " + tests.length + " tests", "ทั้งหมด " + tests.length + " ชุด"]}
          description={["Return to the master table.", "กลับไปตารางชุดทดสอบ"]}
          onClick={onBack}
        >
          <ArrowLeft size={14} />
        </ClashButton>
        <ClashTip
          lang={lang}
          label={["Switch test", "เลือกชุดทดสอบ"]}
          description={["Inspect a different test.", "เปิดรายละเอียดชุดทดสอบอื่น"]}
        >
          <select
            className="h-8 min-w-0 max-w-full rounded border"
            aria-label={th ? "เลือกชุดทดสอบ" : "Switch test"}
            value={test.guid}
            onChange={(e) => onTest(e.target.value)}
          >
            {tests.map((t) => (
              <option key={t.guid} value={t.guid}>
                {t.name}
              </option>
            ))}
          </select>
        </ClashTip>
        {test.lastRun && <time>{new Date(test.lastRun).toLocaleString(lang)}</time>}
        {resultSort && (
          <span className="ml-auto inline-flex h-8 items-center gap-1 rounded border border-bim-lineStrong bg-bim-brandSoft px-2 text-[11px] font-semibold text-bim-brandDark">
            {th ? "เรียงตาม" : "Sorted by"} {tr(lang, sortColumnLabel(resultSort.key))}
            {resultSort.dir === "asc" ? (
              <ArrowUp size={12} strokeWidth={2.5} aria-hidden="true" />
            ) : (
              <ArrowDown size={12} strokeWidth={2.5} aria-hidden="true" />
            )}
            <ClashTip
              lang={lang}
              label={["Clear sort", "ล้างการเรียง"]}
              description={[
                "Restore the report order of this test.",
                "กลับไปใช้ลำดับรายการตามรายงานที่นำเข้า",
              ]}
            >
              <button
                type="button"
                aria-label={th ? "ล้างการเรียง" : "Clear sort"}
                onClick={() => setResultSort(null)}
                className="inline-flex cursor-pointer items-center rounded p-0.5 text-bim-brand hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
              >
                <RotateCcw size={12} strokeWidth={2.5} aria-hidden="true" />
              </button>
            </ClashTip>
          </span>
        )}
      </div>
      <div className="flex flex-wrap items-center gap-2 rounded bg-bim-canvas p-2">
        {clashStatuses.map((s, i) => {
          const val = test.summary
            ? test.summary[s.toLowerCase() as keyof NonNullable<ClashTest["summary"]>]
            : rows.filter((r) => r.status === s).length;
          return (
            <b className={statusColors[i]} key={s}>
              {tr(lang, statusLabels[s])} {val}
            </b>
          );
        })}
        {test.summary && test.summary.total > rows.length && (
          <span className="ml-auto font-mono text-[11px] text-bim-ink2">
            {test.summary.total} {th ? "รวมทั้งหมด" : "total"} ({rows.length} {th ? "ในรายงาน" : "in report"})
          </span>
        )}
      </div>
      <div className="flex flex-wrap gap-1">
        <ClashTip
          lang={lang}
          label={["Grouping", "จัดกลุ่ม"]}
          description={["Choose how results are grouped.", "เลือกรูปแบบการจัดกลุ่มรายการ"]}
        >
          <select
            className="h-8 rounded border"
            aria-label={th ? "จัดกลุ่ม" : "Grouping"}
            value={mode}
            onChange={(e) => {
              setMode(e.target.value as GroupMode);
              setCheckedGroups([]);
              setChecked([]);
            }}
          >
            {(["Ungrouped", "Level + Grid", "Side A Element", "Proximity", "Report groups"] as const).map(
              (m, i) => (
                <option value={m} key={m}>
                  {th ? ["รายรายการ", "ชั้น + กริด", "ชิ้นงาน A", "ระยะ 1.5 ม.", "กลุ่มรายงาน"][i] : m}
                </option>
              ),
            )}
          </select>
        </ClashTip>
        {(["dimOther", "hideOther", "showItem1", "showItem2"] as const).map((k, i) => (
          <ClashButton
            key={k}
            lang={lang}
            label={
              (
                [
                  ["Dim other", "จางชิ้นอื่น"],
                  ["Hide other", "ซ่อนชิ้นอื่น"],
                  ["Item 1", "ชิ้นที่ 1"],
                  ["Item 2", "ชิ้นที่ 2"],
                ] as Label[]
              )[i]
            }
            description={["Change model visibility for this clash.", "ปรับการแสดงชิ้นงานสำหรับ Clash นี้"]}
            active={options[k]}
            onClick={() => onOptions({ ...options, [k]: !options[k] })}
          />
        ))}
        <ClashButton
          lang={lang}
          label={
            mode === "Ungrouped"
              ? ["Select unlinked", "เลือกทุกรายการที่ยังไม่สร้าง"]
              : ["Select unlinked groups", "เลือกทุกกลุ่มที่ยังไม่สร้าง"]
          }
          description={[
            "Select all groups and standalone clashes without an existing or deleted issue (1 group = 1 issue).",
            "เลือกทุกกลุ่มและรายการอิสระที่ยังไม่เชื่อมประเด็นและไม่เคยถูกลบ (1 กลุ่ม = 1 ประเด็น)",
          ]}
          disabled={busy || totalSelectableCount === 0}
          onClick={selectAllUnlinked}
        >
          <ListChecks size={14} />
        </ClashButton>
        {selectedTargets.length > 0 && (
          <ClashButton
            lang={lang}
            label={["Clear", "ล้างที่เลือก"]}
            description={["Clear all checked groups and results.", "ล้างการเลือกกลุ่มและรายการทั้งหมด"]}
            disabled={busy}
            onClick={clearAllSelection}
          >
            <X size={14} />
          </ClashButton>
        )}
        <ClashButton
          lang={lang}
          label={batchCreateLabel}
          description={[
            "Create issues for checked groups (1 group = 1 issue) and results.",
            "สร้างประเด็นจากกลุ่มที่เลือก (1 กลุ่ม = 1 ประเด็น) และรายการที่ติ๊กไว้",
          ]}
          disabled={busy || !selectedTargets.length}
          onClick={() => onCreate(selectedTargets, true)}
        />
        <ClashButton
          lang={lang}
          label={["Report", "รายงาน"]}
          description={["Download test results as CSV.", "ดาวน์โหลดผลเป็น CSV"]}
          onClick={report}
        >
          <FileDown size={14} />
        </ClashButton>
      </div>
      {selectedTargets.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded border border-bim-brand/30 bg-bim-brandSoft px-2.5 py-1.5 text-[11px] text-bim-brandDark">
          <span className="font-semibold">
            {th
              ? `เลือกอยู่ ${[
                  groupSelCount > 0 ? `${groupSelCount} กลุ่ม` : "",
                  singleSelCount > 0 ? `${singleSelCount} รายการ` : "",
                ]
                  .filter(Boolean)
                  .join(" + ")} (ครอบคลุม ${coveredClashesCount} จุดชน) → จะสร้าง ${selectedTargets.length} ประเด็น BIM`
              : `Selected ${[
                  groupSelCount > 0 ? `${groupSelCount} ${groupSelCount === 1 ? "group" : "groups"}` : "",
                  singleSelCount > 0 ? `${singleSelCount} ${singleSelCount === 1 ? "item" : "items"}` : "",
                ]
                  .filter(Boolean)
                  .join(" + ")} (${coveredClashesCount} clashes covered) → Will create ${selectedTargets.length} BIM issue${selectedTargets.length === 1 ? "" : "s"}`}
          </span>
          <span className="font-mono text-[10.5px]">
            {groupSelCount > 0 ? "clash-group:... (Navisworks parity)" : "clash:..."}
          </span>
        </div>
      )}
      <div className="min-h-20 flex-1 overflow-auto">
        <table className="w-full border-separate border-spacing-0 whitespace-nowrap text-left">
          <thead className="sticky top-0 z-20 bg-bim-surfaceAlt text-[11px] font-bold text-bim-ink2">
            <tr>
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-bim-line bg-bim-surfaceAlt p-1 text-center">
                <ClashTip
                  lang={lang}
                  label={
                    mode === "Ungrouped"
                      ? ["Select all unlinked", "เลือกทั้งหมดที่ยังไม่สร้างประเด็น"]
                      : ["Select all unlinked groups", "เลือกทุกกลุ่มที่ยังไม่สร้างประเด็น"]
                  }
                  description={[
                    "Toggle selection of all groups and standalone clashes that have not been linked or deleted.",
                    "สลับเลือกทุกกลุ่มและรายการอิสระที่ยังไม่เชื่อมประเด็นและไม่เคยถูกลบ",
                  ]}
                >
                  <input
                    ref={(el) => {
                      if (el) el.indeterminate = someSelectableChecked;
                    }}
                    type="checkbox"
                    aria-label={th ? "เลือกทั้งหมดที่ยังไม่สร้างประเด็น" : "Select all unlinked"}
                    disabled={totalSelectableCount === 0}
                    checked={allSelectableChecked}
                    onChange={(e) => (e.target.checked ? selectAllUnlinked() : clearAllSelection())}
                    className="cursor-pointer accent-bim-brand align-middle"
                  />
                </ClashTip>
              </th>
              <ClashSortableTh
                lang={lang}
                label={["Name", "ชื่อ"]}
                sortKey="name"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Status", "สถานะ"]}
                sortKey="status"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Priority", "ความสำคัญ"]}
                sortKey="priority"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Level", "ชั้น"]}
                sortKey="level"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Grid", "Grid"]}
                sortKey="grid"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Found", "วันที่พบ"]}
                sortKey="found"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["Assignee", "ผู้รับผิดชอบ"]}
                sortKey="assignee"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <ClashSortableTh
                lang={lang}
                label={["BIM Issue", "BIM Issue"]}
                sortKey="issue"
                sort={resultSort}
                onSort={handleSort}
                clearHint={["Clear this sort and restore the report order.", "ยกเลิกการเรียง และกลับไปใช้ลำดับตามรายงาน"]}
              />
              <th className="sticky top-0 z-20 whitespace-nowrap border-b border-bim-line bg-bim-surfaceAlt p-1">
                <span className="sr-only">{th ? "คำสั่ง" : "Actions"}</span>
              </th>
            </tr>
          </thead>
          {groupEntries.map(({ key: k, items, gMeta, target: group, isRealGroup, linkedGroupIssue, groupTombstone }) => {
            const groupChecked = isRealGroup && checkedGroupSet.has(k);
            const groupDisabled = Boolean(linkedGroupIssue || groupTombstone);
            return (
              <tbody key={k}>
                {isRealGroup && (
                  <tr
                    className={
                      "cursor-pointer hover:bg-bim-line/70 " +
                      (groupChecked ? "bg-bim-brandSoft" : "bg-bim-surfaceAlt")
                    }
                    onClick={() => onSelect(group.row, items)}
                    onContextMenu={(e) => open(e, group)}
                  >
                    <td className="p-1 text-center" onClick={(e) => e.stopPropagation()}>
                      <ClashTip
                        lang={lang}
                        label={
                          groupDisabled
                            ? ["Group already handled", "กลุ่มนี้เชื่อมหรือเคยลบแล้ว"]
                            : ["Select group (1 group = 1 issue)", "เลือกกลุ่มนี้ (1 กลุ่ม = 1 ประเด็น)"]
                        }
                        description={[
                          groupDisabled
                            ? "Already linked to an issue or previously deleted."
                            : "Create a single BIM issue representing this entire clash group.",
                          groupDisabled
                            ? "กลุ่มนี้มีประเด็นเชื่อมอยู่แล้ว หรือเคยถูกลบไปแล้ว"
                            : "สร้าง 1 ประเด็น BIM สำหรับกลุ่มนี้ (รวม Element สมาชิกทุกจุดในกลุ่ม)",
                        ]}
                      >
                        <input
                          aria-label={(th ? "เลือกกลุ่ม " : "Select group ") + group.row.name}
                          type="checkbox"
                          disabled={groupDisabled}
                          checked={groupChecked}
                          onChange={(e) => toggleGroupSelection(k, items, e.target.checked)}
                          className="cursor-pointer accent-bim-brand align-middle disabled:cursor-not-allowed disabled:opacity-40"
                        />
                      </ClashTip>
                    </td>
                    <td colSpan={9}>
                      <ClashTip
                        lang={lang}
                        label={["Expand / collapse", "ขยาย / ย่อ"]}
                        description={["Show or hide this group’s results.", "แสดงหรือซ่อนรายการในกลุ่ม"]}
                      >
                        <button
                          className="cursor-pointer p-1 font-semibold"
                          onClick={(e) => {
                            e.stopPropagation();
                            setCollapsed(
                              collapsed.includes(k) ? collapsed.filter((v) => v !== k) : [...collapsed, k],
                            );
                          }}
                        >
                          {collapsed.includes(k) ? "+" : "−"} {group.row.name} ({items.length})
                        </button>
                      </ClashTip>{" "}
                      {linkedGroupIssue?.displayId ? (
                        <button
                          type="button"
                          onClick={(e) => {
                            e.stopPropagation();
                            onLinked(linkedGroupIssue.id);
                          }}
                          className="cursor-pointer rounded bg-bim-brandSoft px-1.5 py-0.5 font-mono text-[10px] font-bold text-bim-brandDark underline"
                        >
                          #{linkedGroupIssue.displayId}
                        </button>
                      ) : groupTombstone ? (
                        <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[10px] font-semibold text-amber-800">
                          {th ? "เคยลบ" : "Deleted"}
                        </span>
                      ) : null}
                      {groupChecked && (
                        <span className="ml-1 rounded bg-bim-brand px-1.5 py-0.5 text-[10px] font-semibold text-white">
                          {th ? "1 กลุ่ม = 1 ประเด็น" : "1 group = 1 issue"}
                        </span>
                      )}
                      {gMeta?.beforeImage && (
                        <span className="ml-1 rounded bg-bim-line px-1.5 py-0.5 font-mono text-[10px] text-bim-ink2">
                          JPG
                        </span>
                      )}
                      <ClashTip
                        lang={lang}
                        label={["Group actions", "คำสั่งกลุ่ม"]}
                        description={["Open commands for this group.", "เปิดคำสั่งสำหรับกลุ่มนี้"]}
                      >
                        <button
                          aria-label={th ? "คำสั่งกลุ่ม" : "Group actions"}
                          onClick={(e) => open(e, group)}
                        >
                          <MoreHorizontal size={14} />
                        </button>
                      </ClashTip>
                    </td>
                  </tr>
                )}
                {!collapsed.includes(k) &&
                  items.map((r) => {
                    const { duplicate, tombstone } = guard({ row: r });
                    const rowChecked = !groupChecked && checkedRowSet.has(r.id);
                    const rowDisabled = groupChecked || Boolean(duplicate || tombstone);
                    return (
                      <tr
                        key={r.id}
                        className={
                          "cursor-pointer [&>td]:border-t [&>td]:border-bim-line " +
                          (current?.id === r.id
                            ? "bg-bim-brandSoft"
                            : groupChecked
                              ? "bg-bim-brandSoft/30 text-bim-ink2"
                              : "")
                        }
                        onClick={() => onSelect(r)}
                        onContextMenu={(e) => open(e, { row: r })}
                      >
                        <td className="text-center" onClick={(e) => e.stopPropagation()}>
                          {groupChecked ? (
                            <ClashTip
                              lang={lang}
                              label={["Included in checked group", "รวมในกลุ่มที่เลือกแล้ว"]}
                              description={[
                                "Uncheck the parent group row above if you want to pick individual clashes instead.",
                                "หากต้องการเลือกแยกเป็นรายจุด ให้เอาติ๊กที่แถวหัวกลุ่มด้านบนออกก่อน",
                              ]}
                            >
                              <span className="inline-block font-bold text-bim-brandDark">↳</span>
                            </ClashTip>
                          ) : (
                            <ClashTip
                              lang={lang}
                              label={["Select result", "เลือกรายการ"]}
                              description={[
                                "Include this result in batch actions.",
                                "รวมรายการนี้ในคำสั่งแบบกลุ่ม",
                              ]}
                            >
                              <input
                                aria-label={r.name}
                                type="checkbox"
                                disabled={rowDisabled}
                                checked={rowChecked}
                                onChange={(e) =>
                                  setChecked(
                                    e.target.checked ? [...checked, r.id] : checked.filter((v) => v !== r.id),
                                  )
                                }
                                className="cursor-pointer accent-bim-brand align-middle disabled:cursor-not-allowed disabled:opacity-40"
                              />
                            </ClashTip>
                          )}
                        </td>
                        <td className={"p-1 " + (isRealGroup ? "pl-4" : "")}>
                          <span>{r.name}</span>
                          {groupChecked && (
                            <span className="ml-1.5 text-[10.5px] font-medium text-bim-brandDark">
                              {th ? "(รวมในกลุ่มแล้ว)" : "(In group)"}
                            </span>
                          )}
                        </td>
                        <td>
                          <ClashTip
                            lang={lang}
                            label={["Clash status", "สถานะ Clash"]}
                            description={[
                              "Update this result in the current session.",
                              "บันทึกสถานะรายการนี้ในเซสชันปัจจุบัน",
                            ]}
                          >
                            <select
                              aria-label={th ? "สถานะ Clash" : "Clash status"}
                              value={r.status}
                              onChange={(e) =>
                                onEdit(r.id, { status: e.target.value as ClashResult["status"] })
                              }
                            >
                              {clashStatuses.map((s) => (
                                <option value={s} key={s}>
                                  {tr(lang, statusLabels[s])}
                                </option>
                              ))}
                            </select>
                          </ClashTip>
                        </td>
                        <td className="p-1">
                          <ClashPriorityBadge lang={lang} rank={r.priorityRank ?? test.priorityRank} />
                        </td>
                        <td>{r.level}</td>
                        <td>{r.gridLocation}</td>
                        <td className="font-mono text-[11px]">{r.foundAt.slice(0, 16)}</td>
                        <td>{r.assignedTo}</td>
                        <td>
                          {duplicate ? (
                            <ClashTip
                              lang={lang}
                              label={["Open issue", "เปิดประเด็น"]}
                              description={["Show the linked BIM issue.", "แสดงประเด็น BIM ที่เชื่อมไว้"]}
                            >
                              <button
                                className="text-bim-brandDark underline"
                                onClick={(e) => {
                                  e.stopPropagation();
                                  onLinked(duplicate.id);
                                }}
                              >
                                #{duplicate.displayId}
                              </button>
                            </ClashTip>
                          ) : tombstone ? (
                            th ? (
                              "เคยลบ"
                            ) : (
                              "Deleted"
                            )
                          ) : (
                            "—"
                          )}
                        </td>
                        <td>
                          <ClashButton
                            lang={lang}
                            label={["Actions", "คำสั่ง"]}
                            description={["Open clash actions.", "เปิดคำสั่ง Clash"]}
                            onClick={(e) => open(e, { row: r })}
                          >
                            <MoreHorizontal size={14} />
                          </ClashButton>
                        </td>
                      </tr>
                    );
                  })}
              </tbody>
            );
          })}
        </table>
      </div>
      {current && (
        <details open className="rounded-md border border-bim-line bg-bim-canvas p-2.5">
          <summary className="cursor-pointer font-semibold text-bim-ink">
            {th ? "ชิ้นงานและรายละเอียด (Items & Details)" : "Items & Details"} ·{" "}
            <span className="font-mono text-[11px] font-normal text-bim-ink2">
              {((current.penetrationMeters ?? 0) * 1000).toFixed(1)} mm
            </span>
          </summary>
          <div className="mt-2 grid gap-2 sm:grid-cols-2">
            {current.sides.map((s, i) => (
              <div
                key={i}
                className={
                  "rounded border border-bim-line bg-bim-surface p-2 text-[11px] " +
                  (i === 0 ? "border-l-4 border-l-red-600" : "border-l-4 border-l-green-600")
                }
              >
                <div className={i ? "font-bold text-green-700" : "font-bold text-red-700"}>
                  {i === 0 ? "Side A" : "Side B"} · {s.category || "—"}
                </div>
                <div className="font-semibold text-bim-ink">{s.name || "—"}</div>
                <div className="text-bim-ink2">
                  {[s.family, s.typeName, s.layer].filter(Boolean).join(" · ") || "—"}
                </div>
                <div className="font-mono text-[10.5px] text-bim-ink3">
                  {s.model || "—"} {s.elementId ? `· #${s.elementId}` : ""}
                </div>
              </div>
            ))}
          </div>
          <div className="mt-2 flex flex-wrap items-center justify-between gap-2 text-[11px] text-bim-ink2">
            <span>
              <b>{th ? "พิกัด XYZ:" : "XYZ:"}</b>{" "}
              <span className="font-mono">
                {current.pointMeters
                  ? [current.pointMeters.x, current.pointMeters.y, current.pointMeters.z]
                      .map((v) => v.toFixed(3))
                      .join(", ") + " m"
                  : "—"}
              </span>
            </span>
            <code className="break-all rounded bg-bim-line/70 px-1.5 py-0.5 text-[10.5px]">
              {clashReference(test.name, current, currentIsGroup)}
            </code>
          </div>
          {current.comments?.length ? (
            <div className="mt-2 rounded border border-bim-line bg-bim-surface p-2 text-[11px]">
              <div className="font-semibold text-bim-ink2">Navisworks Log ({current.comments.length})</div>
              {current.comments.map((cm, idx) => (
                <div key={idx} className="mt-0.5 text-bim-ink2">
                  <span className="font-mono text-[10px] text-bim-ink3">[{cm.createdAt}]</span> <b>{cm.user}:</b>{" "}
                  {cm.body}
                </div>
              ))}
            </div>
          ) : null}
          {current.beforeImage && (
            <img
              className="mt-2 max-h-28 rounded border border-bim-lineStrong bg-bim-surface object-contain"
              alt={th ? "ภาพรายงาน" : "Report image"}
              src={current.beforeImage}
            />
          )}
        </details>
      )}
      {menu && <ClashContextMenu {...{ lang, ...menu, actions: entries, onClose: close }} />}
    </section>
  );
}
