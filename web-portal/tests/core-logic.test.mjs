import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import JSZip from "jszip";
import { XMLParser } from "fast-xml-parser";
import ts from "typescript";
import * as Three from "three";


const require = createRequire(import.meta.url);
const RoomCore = require("../src/lib/room-core.js");

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const rootDir = path.resolve(__dirname, "..");

test("RoomCore accepts concave L-shape polygon and rejects self-intersecting polygon", () => {
  const lShape = [
    { x: 0, y: 0 },
    { x: 60, y: 0 },
    { x: 60, y: 30 },
    { x: 30, y: 30 },
    { x: 30, y: 60 },
    { x: 0, y: 60 },
  ];
  const normalized = RoomCore.ring(lShape);
  assert.equal(normalized.length, 6);
  const box = RoomCore.bounds([normalized]);
  assert.deepEqual(box, { x: 0, y: 0, w: 60, h: 60 });

  const bowtie = [
    { x: 0, y: 0 },
    { x: 50, y: 50 },
    { x: 50, y: 0 },
    { x: 0, y: 50 },
  ];
  assert.throws(() => RoomCore.ring(bowtie), /ตัด|สัมผัส/);
});

test("RoomCore pack/unpack preserves multi-polygon geometry and clearance check round-trip", () => {
  const samplePolys = [
    [
      { x: 10, y: 12 },
      { x: 40, y: 12 },
      { x: 40, y: 35 },
      { x: 10, y: 35 },
    ],
  ];
  const packed = RoomCore.pack({
    polygons: samplePolys,
    checkItems: [
      { id: "chk-1", text: "Ceiling clearance", status: "Passed", note: "OK" },
    ],
  });
  assert.equal(Array.isArray(packed), true);
  assert.equal(packed.length, 5);

  const row = [...Array(21).fill(""), ...packed];
  const unpacked = RoomCore.unpack(row);
  assert.equal(unpacked.polygons.length, 1);
  assert.equal(unpacked.polygons[0].length, 4);
  assert.deepEqual(unpacked.polygons[0][0], { x: 10, y: 12 });
  assert.equal(RoomCore.canClear(unpacked), true);
  assert.equal(RoomCore.status(unpacked), "Cleared");
});

test("Synthetic .bimsync ZIP parses sync-manifest.xml v2 with Before/After roles and Spatial Refs", async () => {
  const manifestXml = `<?xml version="1.0" encoding="utf-8"?>
<SyncPackage formatVersion="2" schemaVersion="21" projectKey="PRJ-01" projectName="Unified Tower" sender="BIM-Lead" channel="default" exportedAtUtc="2026-12-02T10:00:00Z">
  <Issues>
    <Issue id="11111111-1111-1111-1111-111111111111" displayId="ISS-0101" title="Chilled Water Pipe Clash" status="Open" priority="Critical" discipline="MEP" assignedTo="MEP Team" createdBy="Navis" createdAtUtc="2026-12-01T08:00:00Z" updatedAtUtc="2026-12-02T09:00:00Z">
      <PinMetersX>12.5</PinMetersX>
      <PinMetersY>8.4</PinMetersY>
      <PinMetersZ>3.2</PinMetersZ>
      <Images>
        <Image id="img-b1" path="media/11111111/before.png" createdAtUtc="2026-12-01T08:05:00Z" order="0" role="Before" />
        <Image id="img-a1" path="media/11111111/after.png" createdAtUtc="2026-12-02T08:55:00Z" order="1" role="After" />
      </Images>
      <ElementRefs>
        <Ref role="Primary" model="MEP_CHW.rvt" elementId="884120" />
      </ElementRefs>
    </Issue>
  </Issues>
  <DeletedIssues>
    <DeletedIssue id="22222222-2222-2222-2222-222222222222" displayId="ISS-0099" deletedAtUtc="2026-12-02T07:00:00Z" deletedBy="BIM-Lead" />
  </DeletedIssues>
</SyncPackage>`;

  const zip = new JSZip();
  zip.file("sync-manifest.xml", manifestXml);
  zip.file("media/11111111/before.png", Buffer.from([137, 80, 78, 71]));
  zip.file("media/11111111/after.png", Buffer.from([137, 80, 78, 71]));

  const buffer = await zip.generateAsync({ type: "uint8array" });
  const loaded = await JSZip.loadAsync(buffer);
  const xmlText = await loaded.file("sync-manifest.xml").async("string");

  const parser = new XMLParser({
    ignoreAttributes: false,
    attributeNamePrefix: "@_",
    isArray: (name) => ["Issue", "Image", "Ref", "DeletedIssue"].includes(name),
  });
  const doc = parser.parse(xmlText);
  const pkg = doc.SyncPackage;
  assert.equal(String(pkg["@_formatVersion"]), "2");
  assert.equal(String(pkg["@_schemaVersion"]), "21");
  assert.equal(pkg.Issues.Issue.length, 1);

  const issue = pkg.Issues.Issue[0];
  assert.equal(issue["@_displayId"], "ISS-0101");
  assert.equal(Number(issue.PinMetersX), 12.5);
  assert.equal(issue.Images.Image.length, 2);
  assert.equal(issue.Images.Image[0]["@_role"], "Before");
  assert.equal(issue.Images.Image[1]["@_role"], "After");
  assert.equal(String(issue.ElementRefs.Ref[0]["@_elementId"]), "884120");
  assert.equal(pkg.DeletedIssues.DeletedIssue[0]["@_displayId"], "ISS-0099");
});

test("Unified Supabase SQL migration contains core tables and room clearance view", () => {
  const sqlPath = path.join(rootDir, "supabase", "migrations", "001_unified_bim_schema.sql");
  const sql = fs.readFileSync(sqlPath, "utf8");

  const expectedObjects = [
    "CREATE TABLE IF NOT EXISTS projects",
    "CREATE TABLE IF NOT EXISTS buildings",
    "CREATE TABLE IF NOT EXISTS floors",
    "CREATE TABLE IF NOT EXISTS rooms",
    "CREATE TABLE IF NOT EXISTS issues",
    "CREATE TABLE IF NOT EXISTS issue_images",
    "image_role",
    "CREATE TABLE IF NOT EXISTS deleted_issue_tombstones",
    "trg_prevent_issue_resurrection",
    "CREATE TABLE IF NOT EXISTS clash_test_snapshots",
    "CREATE TABLE IF NOT EXISTS sync_packages",
    "CREATE OR REPLACE VIEW v_room_clearance_rollup",
  ];

  for (const snippet of expectedObjects) {
    assert.ok(sql.includes(snippet), `Missing expected SQL snippet: ${snippet}`);
  }
});

function loadTsModule(relPath, extraMocks = {}) {
  const fullPath = path.join(rootDir, relPath);
  const src = fs.readFileSync(fullPath, "utf8");
  const { outputText } = ts.transpileModule(src, {
    compilerOptions: {
      module: ts.ModuleKind.CommonJS,
      target: ts.ScriptTarget.ES2022,
      esModuleInterop: true,
    },
  });
  const mod = { exports: {} };
  const customRequire = (spec) => {
    if (spec in extraMocks) return extraMocks[spec];
    return require(spec);
  };
  const fn = new Function("exports", "require", "module", outputText);
  fn(mod.exports, customRequire, mod);
  return mod.exports;
}

const {
  buildCoalescedPushSummary,
  createDebouncedPushCoalescer,
  markPendingEditAccepted,
  mergeQueuedIssueMetadata,
  overlayPendingIssueEdits,
  shouldEvictAcceptedPendingEdit,
} = loadTsModule("src/lib/debounced-issue-push.ts");

function createIssuePushTestQueue(options = {}) {
  let now = 0;
  let nextHandle = 0;
  const callbacks = new Map();
  const flushed = [];
  const queue = createDebouncedPushCoalescer({
    ...options,
    onFlush: (batch) => flushed.push(batch),
    scheduleTimer: (run, delay) => {
      const handle = ++nextHandle;
      callbacks.set(handle, { at: now + delay, run });
      return handle;
    },
    cancelTimer: (handle) => callbacks.delete(handle),
  });
  return {
    queue,
    flushed,
    callbacks,
    advance(ms) {
      now += ms;
      const due = [...callbacks].filter(([, timer]) => timer.at <= now).sort((a, b) => a[1].at - b[1].at);
      for (const [handle, timer] of due) {
        if (callbacks.delete(handle)) timer.run();
      }
    },
  };
}

function queuedTestEdit(buildingId, changedIssueId, summary, revision) {
  return {
    project: { id: "p1", revision },
    building: { id: buildingId, revision },
    changedIssueId,
    summary,
  };
}

test("rapid edits to one issue wait 700ms after the final click and send its latest snapshot", () => {
  const { queue, advance, flushed, callbacks } = createIssuePushTestQueue();
  const items = ["Status", "Assignee", "Watcher 1", "Watcher 2"].map(
    (summary, index) => queuedTestEdit("b1", "iss-1", summary, index + 1)
  );
  queue.enqueue("b1", items[0]);
  const staleCallback = callbacks.values().next().value.run;
  for (const item of items.slice(1)) {
    advance(200);
    queue.enqueue("b1", item);
  }
  staleCallback();
  assert.equal(callbacks.size, 1);
  assert.equal(queue.hasPending("b1"), true);
  advance(699);
  assert.deepEqual(flushed, []);
  advance(1);
  assert.deepEqual(flushed, [{
    project: items[3].project,
    building: items[3].building,
    changedIssueIds: ["iss-1"],
    summary: "Watcher 2 (+3 rapid edit(s), 1 issue(s))",
    editCount: 4,
  }]);
  assert.equal(queue.hasPending(), false);
});

test("rapid edits across issues share a delta and keep the latest snapshots", () => {
  const { queue, advance, flushed } = createIssuePushTestQueue({ delayMs: 10 });
  const latest = queuedTestEdit("b1", "iss-2", "Participants", 2);
  queue.enqueue("b1", queuedTestEdit("b1", "iss-1", "Status", 1));
  queue.enqueue("b1", latest);
  advance(9);
  assert.equal(flushed.length, 0);
  advance(1);
  assert.deepEqual(flushed, [{
    project: latest.project,
    building: latest.building,
    changedIssueIds: ["iss-1", "iss-2"],
    summary: "Participants (+1 rapid edit(s), 2 issue(s))",
    editCount: 2,
  }]);
});

test("building timers are independent and flushAll also drains hidden and unmount batches", () => {
  const { queue, advance, flushed, callbacks } = createIssuePushTestQueue();
  queue.enqueue("b1", queuedTestEdit("b1", "iss-1", "b1 first", 1));
  advance(100);
  queue.enqueue("b2", queuedTestEdit("b2", "iss-2", "b2 first", 1));
  advance(600);
  assert.deepEqual(flushed.map((batch) => batch.building.id), ["b1"]);
  assert.equal(queue.hasPending("b1"), false);
  assert.equal(queue.hasPending("b2"), true);
  queue.enqueue("b1", queuedTestEdit("b1", "iss-3", "b1 second", 2));
  queue.flushAll();
  assert.deepEqual(flushed.map((batch) => [batch.building.id, batch.changedIssueIds]), [
    ["b1", ["iss-1"]], ["b2", ["iss-2"]], ["b1", ["iss-3"]],
  ]);
  assert.equal(callbacks.size, 0);
});

test("takePending absorbs a batch with no duplicate flush and dispose cancels other timers", () => {
  const { queue, advance, callbacks, flushed } = createIssuePushTestQueue();
  queue.enqueue("b1", queuedTestEdit("b1", "iss-1", "Status", 1));
  queue.enqueue("b1", queuedTestEdit("b1", "iss-2", "Assignee", 2));
  queue.enqueue("b2", queuedTestEdit("b2", "iss-3", "Unrelated building", 1));
  const absorbed = queue.takePending("b1");
  assert.deepEqual(absorbed.changedIssueIds, ["iss-1", "iss-2"]);
  assert.equal(absorbed.editCount, 2);
  assert.equal(queue.takePending("b1"), null);
  assert.equal(queue.hasPending("b2"), true);
  assert.equal(callbacks.size, 1);
  queue.dispose();
  advance(700);
  assert.deepEqual(flushed, []);
  assert.equal(queue.hasPending(), false);
  assert.equal(callbacks.size, 0);
  assert.equal(buildCoalescedPushSummary(["Status"], 1), "Status");
  assert.equal(buildCoalescedPushSummary([], 1, "Somchai"), "Web Portal update (1 issue(s)) by Somchai");
});

test("overlaying unsent issue edits keeps rollback identity and honors deletion tombstones", () => {
  const before = { id: "iss-1", status: "Open", updatedAtUtc: "2026-12-05T00:00:00Z" };
  const active = { ...before, status: "Closed", updatedAtUtc: "2026-12-05T00:00:01Z" };
  const cloud = { ...before, status: "InReview", updatedAtUtc: "2026-12-05T00:00:02Z" };
  const created = { id: "iss-2", status: "Open" };
  const unrelated = { id: "iss-3", status: "Pending" };
  const pending = new Map([["iss-1", { issue: active, previous: before }], ["iss-2", { issue: created }]]);
  const rows = overlayPendingIssueEdits([cloud, unrelated], pending, new Set());
  assert.strictEqual(rows[0], active);
  assert.strictEqual(rows[1], unrelated);
  assert.strictEqual(rows[2], created);
  assert.deepEqual(overlayPendingIssueEdits([cloud, unrelated], pending, new Set(["iss-1", "iss-2"])), [unrelated]);
  assert.equal(pending.size, 2);
});

test("an immediate comment or photo absorbs queued metadata even with an older issue snapshot", () => {
  const base = { id: "iss-1", status: "Open", assignee: "", watchers: [], timeline: [] };
  const status = { id: "status", occurredAtUtc: "2026-12-05T00:00:01Z" };
  const assignee = { id: "assignee", occurredAtUtc: "2026-12-05T00:00:02Z" };
  const comment = { id: "comment", occurredAtUtc: "2026-12-05T00:00:03Z" };
  const queued = { ...base, status: "InReview", assignee: "Somchai", watchers: ["Karn"], timeline: [assignee, status] };
  const immediate = { ...base, timeline: [comment, status], images: [{ id: "after", imageRole: "After" }] };
  const merged = mergeQueuedIssueMetadata(immediate, queued);
  assert.deepEqual([merged.status, merged.assignee, merged.watchers], ["InReview", "Somchai", ["Karn"]]);
  assert.deepEqual(merged.timeline, [comment, assignee, status]);
  assert.strictEqual(merged.images, immediate.images);
  assert.strictEqual(mergeQueuedIssueMetadata(merged, queued), merged);
});

const spatialLink = loadTsModule("src/lib/spatial-link.ts", { "./types": {}, "./room-core": RoomCore });
const dedup = loadTsModule("src/lib/clash-dedup.ts");
const bimsyncExporter = loadTsModule("src/lib/bimsync-exporter.ts", { "./types": {}, "./clash-dedup": dedup });
const bimsyncParser = loadTsModule("src/lib/bimsync-parser.ts", {
  "./bimsync-exporter": bimsyncExporter,
  "./clash-dedup": dedup,
  "./spatial-link": spatialLink,
  "./types": {},
});
const coord3d = loadTsModule("src/lib/coord-3d.ts", { "./types": {} });
const gasImport = loadTsModule("src/lib/gas-import.ts", { "./room-core": RoomCore, "./types": {} });
const authRbac = loadTsModule("src/lib/auth-rbac.ts");
const viewCubeMath = loadTsModule("src/lib/viewcube-math.ts");
const ifcGridPlan = loadTsModule("src/lib/ifc-grid-plan.ts", { "./types": {} });
const roomCsvExport = loadTsModule("src/lib/room-csv-export.ts", { "./room-core": RoomCore, "./types": {} });
const localDb = loadTsModule("src/lib/local-db.ts", { "./types": {}, "./auth-rbac": authRbac });
const issueSnapshotMerge = loadTsModule("src/lib/issue-snapshot-merge.ts");
const buildingIssueCache = loadTsModule("src/lib/building-issue-cache.ts", {
  "./local-db": localDb,
  "./issue-snapshot-merge": issueSnapshotMerge,
  "./types": {},
});
const issueMediaClient = loadTsModule("src/lib/issue-media-client.ts", {
  "./building-issue-cache": buildingIssueCache,
});
const setupWizardLogic = loadTsModule("src/lib/setup-wizard-logic.ts", { "./types": {} });
const ifcMeshBatcher = loadTsModule("src/lib/ifc-mesh-batcher.ts");
const modelManagerUtils = loadTsModule("src/lib/model-manager-utils.ts");
const elementRefsHelper = loadTsModule("src/lib/element-refs.ts", {
  "./types": {},
  "./model-manager-utils": modelManagerUtils,
});
const portalRoutes = loadTsModule("src/lib/portal-routes.ts");
const issuePermissions = loadTsModule("src/lib/issue-permissions.ts", { "./types": {}, "./portal-routes": portalRoutes });
const reportFilter = loadTsModule("src/lib/report-filter.ts", {
  "./issue-media-client": issueMediaClient,
  "./issue-permissions": issuePermissions,
});

const reportNow = "2026-12-05T10:00:00Z";
const reportIssues = [
  {
    id: "eleven", displayId: "ISSUE-11", title: "Duct", description: "แก้ไขแนวท่อ",
    status: "InReview", priority: "High", level: " L02 ", location: "Ceiling void", assignee: " Ben ",
    watchers: ["Ana", "Model team"], dueDate: "2026-12-04", issueType: "Coordination",
    sourceType: "Clash", clashTestName: " MEP vs STR ", rootCause: " Clearance ",
    images: [{ imageRole: "Reference", dataUrl: "data:image/png;base64,AA==" }, { imageRole: "After", mediaUrl: "/api/issues/media/after" }],
    updatedAtUtc: "2026-12-03T08:00:00Z",
  },
  {
    id: "two", displayId: "ISSUE-2", title: "Pipe", status: "Open", priority: "Critical",
    level: "L01", assignee: " ", dueDate: "2026-12-05", sourceType: "Manual",
    images: [{ imageRole: "Before", mediaUrl: "/api/issues/media/before" }, { imageRole: "After", mediaUrl: " " }],
    updatedAtUtc: "2026-12-04T08:00:00Z",
  },
  {
    id: "three", displayId: "ISSUE-3", title: "Beam", status: "Closed", priority: "Normal", level: "L02",
    assignee: "Ana", dueDate: "2026-12-01", sourceType: "Viewpoint", clashTestName: "Ceiling", rootCause: "Access",
    images: [{ imageRole: "After", mediaUrl: "/api/issues/media/other" }],
    updatedAtUtc: "2026-12-02T08:00:00Z",
  },
  {
    id: "four", displayId: "ISSUE-4", title: "Door", status: "Pending", priority: "Low",
    level: "", assignee: "Ben", clashTestName: "MEP vs STR", rootCause: "Clearance",
    images: [{ imageRole: "After", r2Key: "unresolved" }], updatedAtUtc: "2026-12-01T08:00:00Z",
  },
];

test("report filter options trim, deduplicate, sort and detect available data", () => {
  assert.deepEqual(reportFilter.extractReportFilterOptions(reportIssues), {
    levels: ["L01", "L02"], assignees: ["Ana", "Ben"], clashTests: ["Ceiling", "MEP vs STR"],
    rootCauses: ["Access", "Clearance"], hasUnassigned: true, hasSources: true,
  });
  assert.deepEqual(reportFilter.extractReportFilterOptions([]), {
    levels: [], assignees: [], clashTests: [], rootCauses: [], hasUnassigned: false, hasSources: false,
  });
});

test("report filters combine status, priority, level, people, source, cause, search and overdue", () => {
  const ids = (filter) => reportFilter.filterAndSortReportIssues(
    reportIssues, { ...reportFilter.DEFAULT_REPORT_FILTER, ...filter }, reportNow,
  ).map((issue) => issue.id);

  assert.deepEqual(ids({ statuses: ["Open", "InReview"] }), ["two", "eleven"]);
  assert.deepEqual(ids({ priority: "Critical" }), ["two"]);
  assert.deepEqual(ids({ level: "L02" }), ["three", "eleven"]);
  assert.deepEqual(ids({ level: "(No Level)" }), ["four"]);
  assert.deepEqual(ids({ assignee: "__unassigned__" }), ["two"]);
  assert.deepEqual(ids({ assignee: "Ben" }), ["four", "eleven"]);
  assert.deepEqual(ids({ sourceType: "Clash" }), ["eleven"]);
  assert.deepEqual(ids({ sourceType: "Manual" }), ["two"]);
  assert.deepEqual(ids({ sourceType: "Viewpoint" }), ["three"]);
  assert.deepEqual(ids({ clashTestName: "MEP vs STR" }), ["four", "eleven"]);
  assert.deepEqual(ids({ rootCause: "Clearance" }), ["four", "eleven"]);
  assert.deepEqual(ids({ overdueOnly: true }), ["eleven"]);
  for (const query of [" issue-11 ", "DUCT", "ท่อ", "l02", "ceiling void", "bEn", "mep vs str", "clearance"]) {
    assert.ok(ids({ search: query }).includes("eleven"), query);
  }
  assert.deepEqual(ids({ search: "คนละเรื่อง" }), []);
  assert.deepEqual(ids({ statuses: ["Open", "InReview"], priority: "High", level: "L02", overdueOnly: true }), ["eleven"]);
  assert.deepEqual(ids({ statuses: ["Closed"], overdueOnly: true }), []);
});

test("report photo modes count valid sources and distinguish before and after", () => {
  const ids = (photoFilter) => reportFilter.filterAndSortReportIssues(
    reportIssues, { ...reportFilter.DEFAULT_REPORT_FILTER, photoFilter }, reportNow,
  ).map((issue) => issue.id);
  assert.deepEqual(ids("all"), ["two", "three", "four", "eleven"]);
  assert.deepEqual(ids("has_before_after"), ["eleven"]);
  assert.deepEqual(ids("missing_after"), ["two", "four"]);
  assert.deepEqual(ids("has_image"), ["two", "three", "eleven"]);
});

test("report sorting preserves shared order and deterministically reverses it", () => {
  for (const [sortBy, expected] of Object.entries({
    issueNo: ["two", "three", "four", "eleven"],
    due: ["three", "eleven", "two", "four"],
    updated: ["two", "eleven", "three", "four"],
    priority: ["two", "eleven", "three", "four"],
  })) {
    for (const sortDir of ["asc", "desc"]) {
      const filter = { ...reportFilter.DEFAULT_REPORT_FILTER, sortBy, sortDir };
      const actual = reportFilter.filterAndSortReportIssues(reportIssues, filter).map((issue) => issue.id);
      assert.deepEqual(actual, sortDir === "asc" ? expected : [...expected].reverse(), `${sortBy} ${sortDir}`);
    }
  }
  const tied = [reportIssues[0], { ...reportIssues[0], id: "newer", updatedAtUtc: reportNow }];
  const filter = { ...reportFilter.DEFAULT_REPORT_FILTER };
  assert.deepEqual(reportFilter.filterAndSortReportIssues(tied, filter).map(({ id }) => id), ["newer", "eleven"]);
  assert.deepEqual(reportFilter.filterAndSortReportIssues(tied, { ...filter, sortDir: "desc" }).map(({ id }) => id), ["eleven", "newer"]);
  assert.equal(tied[0].id, "eleven");
});

test("report filter summary is bilingual and ignores sort and blank search", () => {
  const defaultFilter = { ...reportFilter.DEFAULT_REPORT_FILTER, sortDir: "desc", search: "  " };
  assert.equal(reportFilter.hasActiveReportFilters(defaultFilter), false);
  assert.deepEqual(reportFilter.buildReportFilterSummary(defaultFilter, "en"), []);
  assert.deepEqual(reportFilter.buildReportFilterSummary(defaultFilter, "th"), []);
  const filter = {
    ...defaultFilter, search: " ท่อ ", statuses: ["Open", "InProgress"], level: "ระดับพื้นชั้น 1",
    assignee: "__unassigned__", overdueOnly: true, photoFilter: "has_before_after", priority: "High",
    sourceType: "Clash", clashTestName: "MEP vs STR", rootCause: "Clearance",
  };
  assert.equal(reportFilter.hasActiveReportFilters(filter), true);
  assert.deepEqual(reportFilter.buildReportFilterSummary(filter, "en"), [
    'Search: "ท่อ"', "Status: Open, InProgress", "Priority: High", "Level: ระดับพื้นชั้น 1", "Assignee: Unassigned",
    "Source: Clash", "Clash test: MEP vs STR", "Root cause: Clearance", "Overdue only", "Photo: Before + After",
  ]);
  assert.deepEqual(reportFilter.buildReportFilterSummary(filter, "th"), [
    'ค้นหา: "ท่อ"', "สถานะ: เปิด, กำลังดำเนินการ", "ความสำคัญ: สูง", "ชั้น: ระดับพื้นชั้น 1", "ผู้รับผิดชอบ: ยังไม่มอบหมาย",
    "แหล่งที่มา: การตรวจชน", "ชุดทดสอบการชน: MEP vs STR", "สาเหตุหลัก: Clearance", "เฉพาะที่เลยกำหนด", "รูปภาพ: รูปก่อนและหลังแก้ไข",
  ]);
});

test("report CSV includes BIM fields and escapes formula prefixes and special characters", () => {
  const issue = {
    ...reportIssues[0], displayId: "=2+2", title: '+SUM(1,2)', location: "-1+2", assignee: "@SUM(A1)",
    clashTestName: " \t=1", rootCause: 'Route "A", then B',
    description: 'ท่อ "A"\r\nแก้ไขแล้ว',
  };
  const csv = reportFilter.serializeReportIssuesCsv([issue], { nowUtcIso: reportNow });
  assert.equal(csv, [
    "DisplayId,Title,Status,Priority,Level,Location,Assignee,Watchers,DueDate,Overdue,IssueType,SourceType,ClashTest,RootCause,ImageCount,UpdatedAtUtc,Description",
    `'=2+2,"'+SUM(1,2)",InReview,High, L02 ,'-1+2,'@SUM(A1),Ana; Model team,2026-12-04,Yes,Coordination,Clash,' \t=1,"Route ""A"", then B",2,2026-12-03T08:00:00Z,"ท่อ ""A""\r\nแก้ไขแล้ว"`,
  ].join("\r\n"));
  const withoutDescription = reportFilter.serializeReportIssuesCsv(reportIssues.slice(1), { includeDescription: false, nowUtcIso: reportNow });
  assert.match(withoutDescription, /UpdatedAtUtc\r\nISSUE-2/);
  assert.match(withoutDescription, /Unassigned,,2026-12-05,No/);
  assert.doesNotMatch(withoutDescription, /,Description/);
  assert.match(reportFilter.serializeReportIssuesCsv([issue]), /UpdatedAtUtc,Description\r\n/);
});

test("report CSV filenames sanitize project and level names and record scope and date", () => {
  const filename = (project, filter) => reportFilter.buildReportExportFilename(
    project, { ...reportFilter.DEFAULT_REPORT_FILTER, ...filter }, "csv", reportNow,
  );
  assert.equal(filename(" PSC / B14 ", {}), "PSC-B14-issues-report-all-2026-12-05.csv");
  assert.equal(filename("PSC<>:*?B14", { statuses: ["InReview"] }), "PSC-B14-issues-report-inreview-2026-12-05.csv");
  assert.equal(filename("PSC / B14", { level: "ชั้น 1 / A" }), "PSC-B14-issues-report-ชั้น-1-a-2026-12-05.csv");
  assert.equal(filename(".. /", { statuses: ["Open"], overdueOnly: true }), "bim-issues-report-filtered-2026-12-05.csv");
  assert.equal(filename("PSC", { statuses: ["Open", "InProgress"] }), "PSC-issues-report-filtered-2026-12-05.csv");
});
const teamNotifications = loadTsModule("src/lib/team-notifications.ts", {
  "./auth-rbac": authRbac,
  "./issue-permissions": issuePermissions,
});
const statusThemeHelper = loadTsModule("src/lib/status-theme.ts", { "./types": {} });
const cloudSyncShared = loadTsModule("src/lib/cloud-sync-shared.ts");
const r2Storage = loadTsModule("src/lib/r2-storage.ts");
const cloudIssuesRelational = loadTsModule("src/lib/cloud-issues-relational.ts");
const cloudRealtimeSync = loadTsModule("src/lib/cloud-realtime-sync.ts");
const cloudClientHandshake = loadTsModule("src/lib/cloud-client-handshake.ts");
const cloudIssuesStore = loadTsModule("src/lib/cloud-issues-store.ts", {
  "./cloud-issues-relational": cloudIssuesRelational,
  "./building-issue-cache": buildingIssueCache,
  "./bimsync-parser": bimsyncParser,
  "./issue-permissions": issuePermissions,
  "./issue-snapshot-merge": issueSnapshotMerge,
  "./r2-storage": r2Storage,
  "./supabase": { createServiceSupabase: () => null },
});
const clashMasterSort = loadTsModule("src/lib/clash-master-sort.ts", {
  "./clash-xml-parser": { clashStatuses: ["New", "Active", "Reviewed", "Approved", "Resolved"] },
});
const clashResultSort = loadTsModule("src/lib/clash-result-sort.ts", {
  "./clash-xml-parser": { clashStatuses: ["New", "Active", "Reviewed", "Approved", "Resolved"] },
  "./clash-master-sort": clashMasterSort,
});
const issueSort = loadTsModule("src/lib/issue-sort.ts", {
  "./types": {},
  "./issue-permissions": issuePermissions,
});
const issueStatusFilter = loadTsModule("src/lib/issue-status-filter.ts", { "./types": {} });
const mentionDirectory = loadTsModule("src/lib/mention-directory.ts", {
  "./types": {},
  "./auth-rbac": authRbac,
});

const projectionScope = {
  projectId: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
  buildingId: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
};

const notificationTime = (day) => `2026-12-${String(day).padStart(2, "0")}T09:00:00.000Z`;
const notificationComment = (id, day, commentBody, actor = "Kanya") => ({
  id, kind: "CommentAdded", category: "COMMENT", actor, occurredAtUtc: notificationTime(day), commentBody,
});
const notificationIssue = (timeline, fields = {}) => ({
  id: "issue-1", displayId: "ISS-001", title: "Duct clearance", assignee: "Somchai P.", watchers: [],
  createdBy: "Kanya", updatedBy: "Kanya", updatedAtUtc: notificationTime(1), timeline, ...fields,
});
const notificationBuilding = (issues, id = "tower-a") => ({
  id, buildingCode: id === "tower-a" ? "A" : "B", buildingName: id === "tower-a" ? "Tower A" : "Tower B", issues,
});
const notificationProject = (buildings, id = "project-1") => ({ id, buildings });

const notificationFeed = (timeline, options = {}, issueFields = {}) => teamNotifications.buildTeamNotifications({
  projects: [notificationProject([notificationBuilding([notificationIssue(timeline, issueFields)])])],
  userIdentityTokens: issuePermissions.buildUserIdentityTokens({ displayName: "Somchai P.", email: "somchai@example.com" }),
  readState: { readIds: [] },
  ...options,
});

test("team notifications hydrate from loaded issues, scope the project, and sort and deduplicate stable activity IDs", () => {
  const newer = notificationComment("c-new", 5, "Ready for review");
  const older = notificationComment("c-old", 2, "Please check the duct");
  const otherBuilding = notificationComment("c-new", 4, "A different building and issue activity");
  const projects = [
    notificationProject([
      notificationBuilding([notificationIssue([older, newer, { ...newer }, { ...newer, occurredAtUtc: notificationTime(1) }])]),
      notificationBuilding([notificationIssue([otherBuilding])], "tower-b"),
    ]),
    notificationProject([notificationBuilding([notificationIssue([notificationComment("outside", 6, "Different project")])])], "project-2"),
  ];
  const options = { projects, activeProjectId: "project-1", activeBuildingId: "tower-a" };
  const feed = notificationFeed([], options);
  const ids = ["project-1:tower-a:issue-1:c-new", "project-1:tower-b:issue-1:c-new", "project-1:tower-a:issue-1:c-old"];
  assert.deepEqual(feed.map(({ id }) => id), ids);
  assert.equal(feed[1].buildingLabel, "B · Tower B");
  assert.equal(feed[0].summaryEn, "Ready for review");
  assert.deepEqual(notificationFeed([], { ...options, projects: structuredClone(projects) }).map(({ id }) => id), ids);
  assert.deepEqual(notificationFeed([], { ...options, maxItems: 1 }), [feed[0]]);
  assert.equal(notificationFeed(Array.from({ length: 54 }, (_, i) => notificationComment(`comment-${i}`, 1, "Note"))).length, 50);
});

test("team notifications match personal actors by clean identity and keep included self activity read", () => {
  const { isSelfActor } = teamNotifications;
  assert.equal(isSelfActor("  SOMCHAI  P. ", ["Somchai P."]), true);
  assert.equal(isSelfActor("Somchai P. <somchai@example.com>", ["somchai@example.com"]), true);
  assert.equal(isSelfActor("OFFICE\\somchai", ["somchai"]), true);
  assert.equal(isSelfActor("Sam Somchai", ["sam"]), false);
  assert.equal(isSelfActor("BIM\\jo", ["jo"]), false);
  assert.equal(isSelfActor(" JO ", ["jo"]), true);
  assert.equal(isSelfActor("", [""]), false);

  const timeline = [
    notificationComment("mine", 5, "My note", " OFFICE\\Somchai "),
    notificationComment("team", 4, "Team note", "Somchaiwat"),
  ];
  assert.deepEqual(notificationFeed(timeline).map(({ actor }) => actor), ["Somchaiwat"]);
  const feed = notificationFeed(timeline, { includeSelf: true });
  assert.equal(feed[0].isSelfActor, true);
  assert.equal(feed[0].unread, false);
  assert.equal(feed[1].isSelfActor, false);
  assert.equal(feed[1].unread, true);
});

test("team notifications evaluate each comment for mentions and scope ordinary activity to participants and admins", () => {
  const timeline = [
    notificationComment("general", 5, "A general update"),
    notificationComment("mention", 4, "Please check @Somchai P. today"),
    notificationComment("email", 3, "Email somchai@example.com"),
    { ...notificationComment("update", 2, "@Somchai"), kind: "Updated", category: "UPDATE" },
    notificationComment("similar", 1, "Please check @Somchaiwat and @Somchai.Other"),
  ];
  const watched = notificationFeed(timeline, {}, { assignee: "Other", watchers: ["[Somchai P.]"] });
  assert.deepEqual(watched.map(({ category, isMention }) => [category, isMention]), [
    ["COMMENT", false], ["MENTION", true], ["COMMENT", false], ["UPDATE", false], ["COMMENT", false],
  ]);
  assert.match(watched[1].summaryEn, /@Mention: Please check/);
  assert.deepEqual(notificationFeed(timeline, {}, { assignee: "Other" }), [watched[1]]);
  assert.deepEqual(notificationFeed(timeline, { isProjectAdmin: true }, { assignee: "Other" }), watched);
  assert.equal(issuePermissions.detectMentionMatch("Please ask @[คุณ สมชาย ทีมระบบ] and @someone", ["คุณ สมชาย ทีมระบบ"]), true);
  assert.equal(issuePermissions.detectMentionMatch("Please ask @[Somchai Other]", ["Somchai"]), false);
});

test("team notification preferences independently gate mentions, assignments, and status with ordinary activity retained", () => {
  const common = { actor: "Kanya", occurredAtUtc: notificationTime(4), kind: "Updated" };
  const timeline = [
    notificationComment("mention", 4, "Hello @Somchai"),
    notificationComment("comment", 4, "Regular comment"),
    { ...common, id: "created", kind: "Created", category: "CREATED" },
    { ...common, id: "assigned", category: "UPDATE", fieldName: " Assignee ", newValue: "Somchai P." },
    { ...common, id: "assigned-by-value", category: "UPDATE", newValue: "Somchai P. <somchai@example.com>" },
    { ...common, id: "status", kind: "StatusChanged", category: "STATUS", previousValue: "Open", newValue: "InReview" },
    { ...common, id: "media", category: "MEDIA", fieldName: "Images" },
    { ...common, id: "update", category: "UPDATE", fieldName: "Title" },
  ];
  const defaults = notificationFeed(timeline);
  const assignmentItems = defaults.filter(({ isAssignedToMe }) => isAssignedToMe);
  assert.equal(assignmentItems.length, 3);
  assert.ok(assignmentItems.every(({ category, summaryEn }) => category === "ASSIGNED" && summaryEn === "Assigned to you"));
  const status = defaults.find(({ category }) => category === "STATUS");
  assert.equal(status.summaryEn, "Open → InReview");
  assert.notEqual(status.summaryTh, status.summaryEn);

  for (const [pref, category] of [["mentions", "MENTION"], ["assigned", "ASSIGNED"], ["statusChanges", "STATUS"]]) {
    const notifPrefs = { ...authRbac.DEFAULT_USER_NOTIF_PREFS, [pref]: false };
    assert.deepEqual(notificationFeed(timeline, { notifPrefs }), defaults.filter((item) => item.category !== category));
  }
  const notifPrefs = { mentions: false, assigned: false, statusChanges: false };
  assert.deepEqual(notificationFeed(timeline, { notifPrefs }).map(({ category }) => category), ["COMMENT", "MEDIA", "UPDATE"]);
  assert.ok(notificationFeed(timeline, { notifPrefs }, { assignee: "Other", watchers: ["Somchai P."] })
    .some(({ category }) => category === "CREATED"));
});

test("team notifications evaluate per-item reads and inclusive mark-all cutoffs for incoming activity", () => {
  const explicitlyRead = "project-1:tower-a:issue-1:known";
  const readState = { readIds: [explicitlyRead], markAllReadBeforeUtc: notificationTime(2) };
  const timeline = [
    notificationComment("before", 1, "Old"),
    notificationComment("equal", 2, "At the cutoff"),
    notificationComment("known", 3, "Already read"),
    notificationComment("new", 4, "Arrived after the cutoff"),
  ];
  assert.deepEqual(notificationFeed(timeline, { readState }).map(({ unread }) => unread), [true, false, false, false]);
});

test("team notifications synthesize stable activity for legacy issues and timeline entries without IDs", () => {
  const [created] = notificationFeed([], {}, { assignee: "Other", watchers: ["Somchai P."] });
  assert.equal(created.id, `project-1:tower-a:issue-1:${notificationTime(1)}:Created`);
  assert.equal(created.category, "CREATED");
  assert.equal(created.actor, "Kanya");
  const fields = { updatedBy: "Nok", updatedAtUtc: notificationTime(5) };
  const [updated] = notificationFeed([], {}, fields);
  assert.equal(updated.id, `project-1:tower-a:issue-1:${notificationTime(5)}:Updated`);
  assert.equal(updated.category, "UPDATE");
  assert.equal(updated.actor, "Nok");
  assert.equal(notificationFeed([], { readState: { readIds: [updated.id] } }, fields)[0].unread, false);
  const [idless] = notificationFeed([notificationComment("", 3, "Older comment")]);
  assert.equal(idless.id, `project-1:tower-a:issue-1:${notificationTime(3)}:CommentAdded`);
});

test("reparsing a legacy .bimsync package retains notification reads and classifies attachment activity", async () => {
  const zip = new JSZip();
  zip.file("sync-manifest.xml", `<BimSyncPackage>
    <Issues><Issue id="issue-1"><Assignee>Somchai P.</Assignee>
      <UpdatedAtUtc>${notificationTime(3)}</UpdatedAtUtc>
      <Comments><Comment author="Kanya">Please check @Somchai</Comment></Comments>
      <History><Entry actor="Kanya" occurredAtUtc="${notificationTime(2)}">
        <Change field="Attachments" new="duct.pdf" />
        <Change field="Status" old="Open" new="InReview" />
      </Entry></History>
    </Issue></Issues>
  </BimSyncPackage>`);

  const first = await bimsyncParser.parseBimsyncArchive(zip);
  const second = await bimsyncParser.parseBimsyncArchive(zip);
  const initialFeed = notificationFeed(first.issues[0].timeline);
  const reloadedFeed = notificationFeed(second.issues[0].timeline, { readState: { readIds: initialFeed.map(({ id }) => id) } });
  assert.equal(initialFeed.length, 3);
  assert.deepEqual(reloadedFeed.map(({ id }) => id), initialFeed.map(({ id }) => id));
  assert.ok(reloadedFeed.every(({ unread }) => !unread));
  assert.equal(reloadedFeed[0].occurredAtUtc, notificationTime(3));
  assert.equal(reloadedFeed.find(({ category }) => category === "MEDIA").summaryEn, "Added a photo or attachment");
});

test("team notification read storage is SSR safe, account-scoped, validated, and capped at the most recent 300 IDs", (t) => {
  const { loadNotificationReadState, saveNotificationReadState } = teamNotifications;
  assert.deepEqual(loadNotificationReadState("one"), { readIds: [] });
  assert.doesNotThrow(() => saveNotificationReadState("one", { readIds: ["ssr"] }));

  const storage = new Map();
  const realWindow = Object.getOwnPropertyDescriptor(globalThis, "window");
  t.after(() => {
    if (realWindow) Object.defineProperty(globalThis, "window", realWindow);
    else delete globalThis.window;
  });
  Object.defineProperty(globalThis, "window", { configurable: true, value: { localStorage: {
    getItem: (key) => storage.get(key) ?? null,
    setItem: (key, value) => storage.set(key, value),
  } } });
  const readIds = Array.from({ length: 325 }, (_, i) => `id-${i}`);
  const markAllReadBeforeUtc = notificationTime(3);
  saveNotificationReadState("one", { readIds, markAllReadBeforeUtc });
  const stored = JSON.parse(storage.get("bim_notif_read_v1:one"));
  assert.equal(stored.readIds.length, 300);
  assert.deepEqual(loadNotificationReadState("one"), { readIds: readIds.slice(25), markAllReadBeforeUtc });
  assert.deepEqual(loadNotificationReadState("two"), { readIds: [] });

  storage.set("bim_notif_read_v1:bad", "{");
  assert.deepEqual(loadNotificationReadState("bad"), { readIds: [] });
  storage.set("bim_notif_read_v1:bad", JSON.stringify({ readIds: [3, "", "valid"], markAllReadBeforeUtc: "invalid" }));
  assert.deepEqual(loadNotificationReadState("bad"), { readIds: ["valid"], markAllReadBeforeUtc: null });
  Object.defineProperty(window, "localStorage", { get() { throw new Error("Storage unavailable"); } });
  assert.deepEqual(loadNotificationReadState("one"), { readIds: [] });
  assert.doesNotThrow(() => saveNotificationReadState("one", { readIds }));
});
const projectionIssueId = "cccccccc-cccc-4ccc-8ccc-cccccccccccc";
const projectionImageId = "dddddddd-dddd-4ddd-8ddd-dddddddddddd";

test("failed optimistic edit eviction preserves a newer mutation for the same issue", () => {
  const first = { status: "Pending" };
  const newer = { status: "Closed" };
  const pending = new Map([[projectionIssueId, newer]]);
  assert.equal(issueSnapshotMerge.discardFailedIssueEdit(pending, projectionIssueId, first), false);
  assert.equal(pending.get(projectionIssueId), newer);
  assert.equal(issueSnapshotMerge.discardFailedIssueEdit(pending, projectionIssueId, newer), true);
  assert.equal(pending.has(projectionIssueId), false);
});

test("signed media route bounds private cache lifetime and rejects tampered requests before R2", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  let authCalls = 0, resolved = 0;
  const now = Math.floor(Date.now() / 1000);
  const ref = { ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId, kind: "image",
    pkgId: "pkg-1", path: "images/issue/sample.png" };
  const route = loadTsModule("src/app/api/issues/media/route.ts", {
    "next/server": { NextResponse },
    "@/lib/cloud-issues-store": { ...cloudIssuesStore, resolveIssueMediaBytes: async () => {
      resolved++;
      return { redirect: "https://r2.example.invalid/asset" };
    } },
    "@/lib/bimsync-parser": bimsyncParser,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/r2-storage": { verifyIssueMediaToken: (scope, exp, sig) => r2Storage.verifyIssueMediaToken(scope, exp, sig, now, "test-secret") },
    "@/lib/server-auth": { authenticateWebRequest: async () => { authCalls++; return { ok: false, status: 403, error: "Suspended" }; } },
  });
  const request = (params) => new NextRequest("https://portal.example.invalid/api/issues/media?" + new URLSearchParams(params));
  const signedParams = { ...ref, exp: now + 30, sig: r2Storage.signIssueMediaToken(ref, now + 30, "test-secret") };
  const ok = await route.GET(request(signedParams));
  assert.equal(ok.status, 302);
  assert.match(ok.headers.get("cache-control"), /^private, max-age=(?:[1-2]?\d|30)$/);
  assert.equal((await route.GET(request({ ...signedParams, path: "images/issue/other.png" }))).status, 403);
  assert.equal((await route.GET(request(ref))).status, 403);
  assert.equal(authCalls, 1);
  assert.equal(resolved, 1);
});

test("media route streams same-origin bytes for proxy=1, CORS fetch, and Authorization requests instead of 302 R2 redirects", async (t) => {
  const { NextRequest, NextResponse } = require("next/server");
  const now = Math.floor(Date.now() / 1000);
  const ref = { ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId, kind: "image",
    pkgId: "pkg-1", path: "images/issue/sample.png" };
  const calls = [];
  let forceRedirectEvenOnPreferBytes = false;
  const route = loadTsModule("src/app/api/issues/media/route.ts", {
    "next/server": { NextResponse, after: () => {} },
    "@/lib/cloud-issues-store": {
      ...cloudIssuesStore,
      findIssueMediaScope: async () => ref,
      resolveIssueMediaBytes: async (_scope, opts) => {
        calls.push(Boolean(opts?.preferBytes));
        if (opts?.preferBytes && !forceRedirectEvenOnPreferBytes) {
          return {
            bytes: Uint8Array.of(1, 2, 3),
            headers: { "Content-Type": "image/png", "X-Content-Type-Options": "nosniff" },
          };
        }
        return { redirect: "https://r2.example.invalid/asset" };
      },
    },
    "@/lib/bimsync-parser": bimsyncParser,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/r2-storage": { verifyIssueMediaToken: (scope, exp, sig) => r2Storage.verifyIssueMediaToken(scope, exp, sig, now, "test-secret") },
    "@/lib/server-auth": { authenticateWebRequest: async () => ({ ok: true, user: { id: "u1" } }) },
  });
  const signedParams = { ...ref, exp: now + 30, sig: r2Storage.signIssueMediaToken(ref, now + 30, "test-secret") };
  const req = (params, headers = {}) => new NextRequest(
    "https://portal.example.invalid/api/issues/media?" + new URLSearchParams(params),
    { headers }
  );

  // Plain no-cors img navigation retains 302 redirect + Vary
  const imgResp = await route.GET(req(signedParams));
  assert.equal(imgResp.status, 302);
  assert.equal(imgResp.headers.get("vary"), "Authorization, Sec-Fetch-Mode");
  assert.equal(calls.at(-1), false);

  // Explicit proxy=1 streams bytes (no cross-origin redirect)
  const proxyResp = await route.GET(req({ ...signedParams, proxy: "1" }));
  assert.equal(proxyResp.status, 200);
  assert.equal(proxyResp.headers.get("vary"), "Authorization, Sec-Fetch-Mode");
  assert.equal(proxyResp.headers.get("x-content-type-options"), "nosniff");
  assert.deepEqual(new Uint8Array(await proxyResp.arrayBuffer()), Uint8Array.of(1, 2, 3));
  assert.equal(calls.at(-1), true);

  // CORS fetch() without proxy param streams bytes automatically
  const corsResp = await route.GET(req(signedParams, { "sec-fetch-mode": "cors" }));
  assert.equal(corsResp.status, 200);
  assert.equal(calls.at(-1), true);

  // Authenticated Authorization header streams bytes automatically
  const authResp = await route.GET(req(ref, { authorization: "Bearer token" }));
  assert.equal(authResp.status, 200);
  assert.equal(calls.at(-1), true);

  // Server-side fallback if upstream helper still returns { redirect } under preferBytes
  forceRedirectEvenOnPreferBytes = true;
  t.mock.method(globalThis, "fetch", async (url, init) => {
    assert.equal(url, "https://r2.example.invalid/asset");
    assert.equal(init.cache, "no-store");
    return new Response(Uint8Array.of(9, 8), { status: 200, headers: { "content-type": "image/webp" } });
  });
  const fallbackResp = await route.GET(req({ ...signedParams, proxy: "1" }));
  assert.equal(fallbackResp.status, 200);
  assert.equal(fallbackResp.headers.get("content-type"), "image/webp");
  assert.deepEqual(new Uint8Array(await fallbackResp.arrayBuffer()), Uint8Array.of(9, 8));
});

test("authorized media R2 hit skips the package table", async (t) => {
  const store = loadTsModule("src/lib/cloud-issues-store.ts", {
    "./cloud-issues-relational": cloudIssuesRelational,
    "./building-issue-cache": buildingIssueCache, "./bimsync-parser": bimsyncParser,
    "./issue-permissions": issuePermissions, "./issue-snapshot-merge": issueSnapshotMerge,
    "./r2-storage": { ...r2Storage, isR2Configured: () => true, createR2PresignedUrl: ({ method }) => `https://r2.example.invalid/${method}` },
    "./supabase": { createServiceSupabase: () => { throw new Error("Should not open the package store"); } },
  });
  const fetchMock = t.mock.method(globalThis, "fetch", async (url) => {
    assert.equal(url, "https://r2.example.invalid/HEAD");
    return new Response(null, { status: 200 });
  });
  const media = await store.resolveIssueMediaBytes({ ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId,
    kind: "image", pkgId: "pkg-1", path: "images/issue/sample.png" });
  assert.deepEqual(media, { redirect: "https://r2.example.invalid/GET" });
  assert.equal(fetchMock.mock.callCount(), 1);
  assert.equal(fetchMock.mock.calls[0].arguments[1]?.method, "HEAD");
});

test("R5 address keys and signed media URLs preserve the legacy signature and bind the SHA-256", () => {
  const hash = "a".repeat(64);
  const key = r2Storage.buildContentAddressedMediaR2Key("project A", hash.toUpperCase(), ".PNG");
  assert.equal(key, `media/project_A/${hash}.png`);
  assert.equal(r2Storage.isValidContentAddressedMediaR2Key(key, "project A"), true);
  assert.equal(r2Storage.isValidContentAddressedMediaR2Key(key, "other"), false);
  assert.equal(r2Storage.isValidContentAddressedMediaR2Key(`media/project_A/folder/${hash}.png`, "project A"), false);
  assert.throws(() => r2Storage.buildContentAddressedMediaR2Key("p", "invalid", ".png"));
  assert.throws(() => r2Storage.buildContentAddressedMediaR2Key("p", hash, "../png"));
  const ref = { ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId, kind: "image",
    pkgId: "pkg-1", path: "images/issue/sample.png" };
  const now = 10000, expires = now + 120, secret = "R5 test secret";
  const current = { ...ref, sha256: hash };
  const legacy = require("node:crypto").createHmac("sha256", secret).update("issue-media-v1\n")
    .update(JSON.stringify([ref.projectId, ref.buildingId, ref.issueId, ref.mediaId, ref.pkgId, ref.path, ref.kind, "", expires])).digest("hex");
  assert.equal(r2Storage.signIssueMediaToken(ref, expires, secret), legacy);
  assert.equal(r2Storage.verifyIssueMediaToken(ref, expires, legacy, now, secret), true);
  const signature = r2Storage.signIssueMediaToken(current, expires, secret);
  assert.equal(r2Storage.verifyIssueMediaToken(current, expires, signature, now, secret), true);
  assert.equal(r2Storage.verifyIssueMediaToken(ref, expires, signature, now, secret), false);
  assert.equal(r2Storage.verifyIssueMediaToken({ ...current, sha256: "b".repeat(64) }, expires, signature, now, secret), false);
});

function r5Store(r2, svc) {
  return loadTsModule("src/lib/cloud-issues-store.ts", {
    "./cloud-issues-relational": cloudIssuesRelational,
    "./building-issue-cache": buildingIssueCache, "./bimsync-parser": bimsyncParser,
    "./issue-permissions": issuePermissions,
    "./issue-snapshot-merge": issueSnapshotMerge, "./r2-storage": { ...r2Storage, isR2Configured: () => true, ...r2 },
    "./supabase": { createServiceSupabase: svc },
  });
}

test("R5 staged upload cleanup is receipt scoped and successful push stores the validated bytes at a durable key", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const { projectId, buildingId } = projectionScope;
  const packageId = "test-package";
  const userId = "uploader";
  const storageKey = r2Storage.buildBimsyncStagingR2Key(projectId, buildingId, projectionImageId);
  const scope = { projectId, buildingId, packageId, userId, storageKey };
  const secret = "test-upload-secret";
  const receipt = r2Storage.signUploadReceipt({ ...scope, scope: "bimsync_staging" }, secret);
  const deleted = [], promoted = [];
  const r2 = {
    ...r2Storage, isR2Configured: () => false,
    verifyUploadReceipt: (value, expected) => r2Storage.verifyUploadReceipt(value, expected, secret),
    deleteR2Object: async (key) => { deleted.push(key); return { ok: true }; },
    putR2ObjectBytes: async (key, bytes) => { promoted.push({ key, bytes }); return true; },
  };
  const staging = loadTsModule("src/lib/cloud-sync-staging.ts", { "./r2-storage": r2 });
  assert.equal(staging.verifyStagedBimsyncUpload(receipt, scope), true);
  assert.equal(staging.verifyStagedBimsyncUpload(receipt, { ...scope, userId: "another" }), false);
  assert.equal(staging.verifyStagedBimsyncUpload(receipt, { ...scope, packageId: "other" }), false);
  assert.equal(staging.verifyStagedBimsyncUpload(receipt, { ...scope, storageKey: r2Storage.buildBimsyncR2Key(projectId, buildingId, packageId) }), false);
  const approvedBytes = Uint8Array.of(9, 8, 7);
  let deny = true;
  const route = loadTsModule("src/app/api/cloud-sync/web-push/route.ts", {
    "next/server": { NextResponse },
    "@/lib/bimsync-parser": bimsyncParser,
    "@/lib/cloud-sync-store": {
      CloudStoreError: Error,
      pushCloudSyncPackage: async (input) => {
        assert.equal(input.storageKey, promoted[0].key);
        assert.equal(input.stagedUpload, true);
        return { ok: true, mode: "local_dev", packageId };
      },
    },
    "@/lib/cloud-issues-store": cloudIssuesStore,
    "@/lib/r2-storage": r2,
    "@/lib/server-auth": { authenticateWebRequest: async () => ({ ok: true, user: { id: userId } }) },
    "@/lib/cloud-sync-staging": staging,
    "@/lib/cloud-sync-push-guard": { enforceSyncPushRbac: async (input) => {
      assert.equal(input.stagedUpload, true);
      return deny ? { ok: false, status: 403, error: "RBAC rejected" } : { ok: true, storageBytes: approvedBytes };
    } },
  });
  const send = (uploadReceipt) => route.POST(new NextRequest("https://portal.test/api/cloud-sync/web-push", {
    method: "POST", body: JSON.stringify({ projectId, buildingId, packageId, storageKey, storageProvider: "r2", uploadReceipt }),
  }));
  assert.equal((await send("bad-receipt")).status, 403);
  assert.deepEqual(deleted, []);
  assert.equal((await send(receipt)).status, 403);
  assert.deepEqual(deleted, [storageKey]);
  deny = false;
  assert.equal((await send(receipt)).status, 200);
  assert.deepEqual(deleted, [storageKey, storageKey]);
  assert.deepEqual(promoted[0].bytes, approvedBytes);
  assert.equal(r2Storage.isValidBimsyncR2Key(promoted[0].key, projectId, buildingId), true);
  assert.equal(r2Storage.isValidDirectBimsyncUploadKey(promoted[0].key, projectId, buildingId), false);
});

test("R5 hashed media resolves before legacy and reads ZIP only on cache miss", async (t) => {
  const raw = Uint8Array.of(12, 34, 56);
  const sha256 = require("node:crypto").createHash("sha256").update(raw).digest("hex");
  const ref = { ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId, kind: "image",
    pkgId: "pkg-1", path: `images/${projectionIssueId}/${projectionImageId}.png`, sha256 };
  const address = r2Storage.buildContentAddressedMediaR2Key(ref.projectId, sha256, "png");
  const legacy = r2Storage.buildIssueMediaR2Key(ref);
  const zip = await projectionArchive("", [[ref.path, raw]]);
  const r2Operations = [], dbOperations = [];
  let available = address;
  let snapshot = {
    revision: 1, package_cursor: 1, issue_summary_json: {},
    issues_json: [round2Issue(projectionIssueId, "ISSUE-001", { images: [{ id: ref.mediaId, archivePath: ref.path, archivePackageId: ref.pkgId }] })],
  };
  const svc = {
    from(table) {
      dbOperations.push(table);
      const q = { select: () => q, eq: () => q, abortSignal: () => q, maybeSingle: async () => ({
        data: table === "cloud_building_issue_snapshots" ? snapshot : { package_base64: Buffer.from(zip).toString("base64") },
      }) };
      return q;
    },
    rpc(name, { payload }) {
      return { async abortSignal() {
        if (name === "fn_sync_relational_cloud_issues") return { error: { code: "42P01" } };
        snapshot = payload;
        return { data: true };
      } };
    },
  };
  const store = r5Store({
    verifyR2ObjectExists: async (key) => { r2Operations.push(key); return { ok: key === available }; },
    createR2PresignedUrl: ({ method, key }) => `https://r2.test/${method}/${key}`,
    putR2ObjectBytes: async (key, bytes) => { assert.equal(key, address); assert.deepEqual(bytes, raw); available = key; return true; },
  }, () => svc);
  t.mock.method(globalThis, "fetch", async (url, options) => {
    assert.equal(url, `https://r2.test/HEAD/${legacy}`);
    assert.equal(options.method, "HEAD");
    r2Operations.push(legacy);
    return new Response(null, { status: available === legacy ? 200 : 404 });
  });
  assert.deepEqual(await store.resolveIssueMediaBytes(ref), { redirect: `https://r2.test/GET/${address}` });
  assert.deepEqual(r2Operations, [address]);
  assert.deepEqual(dbOperations, []);
  available = legacy;
  assert.deepEqual(await store.resolveIssueMediaBytes(ref), { redirect: `https://r2.test/GET/${legacy}` });
  assert.deepEqual(r2Operations.slice(1), [address, legacy]);
  assert.deepEqual(dbOperations, []);
  available = null;
  const fallback = await store.resolveIssueMediaBytes(ref);
  assert.deepEqual(fallback.bytes, raw);
  assert.equal(await fallback.backfill(), true);
  assert.equal(snapshot.issues_json[0].images[0].contentSha256, sha256);
  const { sha256: _omitted, ...oldRef } = ref;
  assert.deepEqual(await store.resolveIssueMediaBytes(oldRef), { redirect: `https://r2.test/GET/${address}` });
});

test("resolveIssueMediaBytes returns image bytes directly instead of redirect when preferBytes is true", async (t) => {
  const hash = "b".repeat(64);
  const raw = Uint8Array.of(137, 80, 78, 71);
  const addressKey = r2Storage.buildContentAddressedMediaR2Key(projectionScope.projectId, hash, "png");
  const ref = { ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId, kind: "image",
    pkgId: "pkg-1", path: "images/issue/sample.png", sha256: hash };
  const store = loadTsModule("src/lib/cloud-issues-store.ts", {
    "./cloud-issues-relational": cloudIssuesRelational,
    "./building-issue-cache": buildingIssueCache, "./bimsync-parser": bimsyncParser,
    "./issue-permissions": issuePermissions, "./issue-snapshot-merge": issueSnapshotMerge,
    "./r2-storage": { ...r2Storage, isR2Configured: () => true, createR2PresignedUrl: ({ method, key }) => `https://r2.test/${method}/${key}` },
    "./supabase": { createServiceSupabase: () => { throw new Error("Should not hit package table"); } },
  });
  const fetched = [];
  t.mock.method(globalThis, "fetch", async (url, init) => {
    fetched.push({ url, method: init?.method ?? "GET", cache: init?.cache });
    return new Response(raw, { status: 200 });
  });

  // Content-addressed image with preferBytes=true returns bytes instead of { redirect }
  const addressedBytes = await store.resolveIssueMediaBytes(ref, { preferBytes: true });
  assert.ok("bytes" in addressedBytes);
  assert.deepEqual(addressedBytes.bytes, raw);
  assert.equal(addressedBytes.headers["Content-Type"], "image/png");
  assert.equal(fetched[0].url, `https://r2.test/GET/${addressKey}`);
  assert.equal(fetched[0].cache, "no-store");

  // Legacy key without sha256 with preferBytes=true also fetches GET directly (no HEAD redirect)
  const legacyKey = r2Storage.buildIssueMediaR2Key(ref);
  const { sha256: _noHash, ...legacyRef } = ref;
  const legacyBytes = await store.resolveIssueMediaBytes(legacyRef, { preferBytes: true });
  assert.ok("bytes" in legacyBytes);
  assert.deepEqual(legacyBytes.bytes, raw);
  assert.equal(fetched[1].url, `https://r2.test/GET/${legacyKey}`);
  assert.equal(fetched[1].method, "GET");
});

test("R5 compaction keeps recent and unprojected archives, requires both image and attachment, and protects rebuild", async (t) => {
  const now = new Date("2026-12-06T00:00:00Z");
  const { projectId, buildingId } = projectionScope;
  const packageRow = (id, cursor, date, provider = "r2") => ({
    package_id: id, projection_cursor: cursor, created_at_utc: date,
    storage_provider: provider, storage_key: r2Storage.buildBimsyncR2Key(projectId, buildingId, id),
  });
  const candidate = packageRow("old-r2", 1, "2026-10-01T00:00:00Z");
  const inline = packageRow("old-inline", 2, "2026-10-02T00:00:00Z", "inline");
  const future = packageRow("pending", 9, "2026-10-04T00:00:00Z");
  const recent = packageRow("recent", 5, "2026-12-01T00:00:00Z");
  const kept = packageRow("kept", 4, "2026-11-01T00:00:00Z");
  const packages = [candidate, inline, future, recent, kept];
  const img = `images/${projectionIssueId}/${projectionImageId}.png`;
  const att = `files/${projectionIssueId}/attachment.png`;
  const mediaBytes = Uint8Array.of(1, 2, 3, 4);
  let zip = await projectionArchive("", [[img, mediaBytes]]);
  let snapshot = {
    project_id: projectId, building_id: buildingId, revision: 3, package_cursor: 5,
    watermark_package_id: recent.package_id, watermark_created_utc: recent.created_at_utc, tombstones_json: ["deleted"],
    team_members_json: [], last_sync_json: null, issue_summary_json: {},
    issues_json: [round2Issue(projectionIssueId, "ISSUE-001", {
      images: [{ id: projectionImageId, archivePath: img, archivePackageId: candidate.package_id }],
      attachments: [{ id: "attachment", fileName: "report.png", archivePath: att, archivePackageId: candidate.package_id }],
    })],
  };
  const r2 = new Map(), deleted = [];
  const svc = {
    from(table) {
      const q = { select: () => q, eq: () => q, abortSignal: () => q,
        maybeSingle: async () => { assert.equal(table, "cloud_building_issue_snapshots"); return { data: snapshot }; },
        gt(field, cursor) { assert.equal(field, "projection_cursor"); assert.equal(cursor, 5, "rebuild must use checkpoint"); return q; },
        order: () => q, limit: () => q, then(resolve) { return Promise.resolve({ data: [] }).then(resolve); },
      };
      return q;
    },
    rpc(name, { expected_revision, payload }) {
      if (name === "fn_sync_relational_cloud_issues") return { async abortSignal() { return { error: { code: "PGRST202" } }; } };
      assert.equal(expected_revision, snapshot.revision);
      return { async abortSignal() { snapshot = payload; return { data: true }; } };
    },
  };
  const store = r5Store({
    verifyR2ObjectExists: async (key) => ({ ok: r2.has(key) }),
    putR2ObjectBytes: async (key, bytes, type) => { assert.equal(type, "image/png"); r2.set(key, bytes); return true; },
    createR2PresignedUrl: ({ method, key }) => `https://r2.test/${method}/${key}`,
    signIssueMediaToken: () => "test-media-signature",
  }, () => svc);
  t.mock.method(globalThis, "fetch", async (url) => {
    assert.equal(url, `https://r2.test/GET/${candidate.storage_key}`);
    return zip ? new Response(zip, { status: 200 }) : new Response(null, { status: 404 });
  });
  const compaction = loadTsModule("src/lib/cloud-sync-compaction.ts", { "./cloud-issues-store": store, "./r2-storage": r2Storage });
  const policy = { now, retentionDays: 30, minKeepPackages: 2 };
  assert.deepEqual(compaction.planBuildingPackageCompaction(packages, 5, policy), [candidate]);
  assert.deepEqual(compaction.planBuildingPackageCompaction(packages, 0, policy), []);
  assert.deepEqual(compaction.planBuildingPackageCompaction(packages, 10, { ...policy, retentionDays: 90 }), []);
  assert.deepEqual(compaction.planBuildingPackageCompaction(packages, 10, { ...policy, minKeepPackages: 5 }), []);
  const work = {
    load: async () => ({ snapshotCursor: 5, packages }),
    prepare: (pkg) => store.preparePackageCompaction(svc, projectionScope, pkg),
    storageReady: () => true,
    deleteObjects: async ([key]) => {
      assert.equal(key, candidate.storage_key);
      assert.equal(snapshot.issues_json[0].images[0].contentSha256, snapshot.issues_json[0].attachments[0].contentSha256);
      assert.equal(snapshot.issue_summary_json.compactedThroughCursor, 1);
      zip = null;
      return { deletedCount: 1, failedKeys: [] };
    },
    removeRow: async (pkg) => { assert.equal(zip, null); deleted.push(pkg.package_id); },
  };
  const dry = await compaction.compactBuildingSyncPackages(svc, projectionScope, policy, work);
  assert.deepEqual(dry.candidates, [candidate.package_id]);
  assert.equal(dry.dryRun, true);
  assert.equal(r2.size, 0);
  const blocked = await compaction.compactBuildingSyncPackages(svc, projectionScope, { ...policy, dryRun: false }, work);
  assert.deepEqual(blocked.deleted, []);
  assert.deepEqual(deleted, []);
  assert.equal(snapshot.issue_summary_json.compactedThroughCursor, undefined);
  zip = await projectionArchive("", [[img, mediaBytes], [att, mediaBytes]]);
  const complete = await compaction.compactBuildingSyncPackages(svc, projectionScope, { ...policy, dryRun: false }, work);
  assert.deepEqual(complete.deleted, [candidate.package_id]);
  assert.equal(r2.size, 1, "identical image and attachment bytes share a single object with image MIME");
  const rebuilt = await store.getBuildingIssueSnapshot(projectionScope, { client: svc, forceRebuild: true });
  assert.equal(rebuilt.issues[0].id, projectionIssueId);
  assert.deepEqual(rebuilt.deletedIssueIds, ["deleted"]);
  assert.match(rebuilt.issues[0].attachments[0].mediaUrl, /sha256=/);
});

test("R9 relational rows round-trip issue metadata, optional attachments, and media order", () => {
  const sameIdInAnotherBuilding = { ...projectionScope, buildingId: "other-building" };
  const snapshotEntry = (id, content) => ({
    id, kind: "Updated", category: "UPDATE", actor: "Tester", occurredAtUtc: "2026-12-06T10:00:00Z", newValue: content,
  });
  const issue = round2Issue(projectionIssueId, "ISSUE-011", {
    isPublished: false,
    priority: "Critical",
    issueSubtype: "Hard clash",
    customFieldValues: { "cf-example": "001" },
    startDate: "2026-12-05",
    closedAtUtc: "",
    timeline: [snapshotEntry("duplicate-id", "First"), snapshotEntry("duplicate-id", "Second")],
    images: [
      { id: "img-a", imageRole: "After", archivePath: "images/example.png", archivePackageId: "pkg-1", contentSha256: "e".repeat(64) },
      { id: "img-b", imageRole: "Before", archivePath: "images/before.png", archivePackageId: "pkg-1" },
    ],
    attachments: [{ id: "file", fileName: "review.pdf", archivePath: "files/review.pdf", archivePackageId: "pkg-1" }],
  });
  const legacy = round2Issue("legacy", "ISSUE-012", { attachments: undefined });
  delete legacy.attachments;
  const empty = round2Issue("empty", "ISSUE-013", { attachments: [] });
  const rows = cloudIssuesRelational.projectIssuesToRelationalRows(projectionScope, [issue, legacy, empty]);
  const other = cloudIssuesRelational.projectIssuesToRelationalRows(sameIdInAnotherBuilding, [{ ...issue, timeline: [snapshotEntry("other", "Other")] }]);
  assert.equal(rows.issueRows[0].status, issue.status);
  assert.equal(rows.issueRows[0].payload_json.timeline, undefined);
  assert.deepEqual(cloudIssuesRelational.assembleIssuesFromRelationalRows(rows.issueRows,
    [...rows.timelineRows].reverse().concat(other.timelineRows), [...rows.mediaRows].reverse().concat(other.mediaRows)),
  [issue, legacy, empty]);
});

test("R9 projection is revision-scoped, filters tombstones, and tolerates missing migration 014", async () => {
  const signal = new AbortController().signal;
  const issues = [round2Issue(projectionIssueId, "ISSUE-021"), round2Issue("deleted", "ISSUE-022")];
  let response = { error: { code: "42P01" } };
  const svc = { rpc: (name, params) => {
    assert.equal(name, "fn_sync_relational_cloud_issues");
    assert.equal(params.p_project_id, projectionScope.projectId);
    assert.equal(params.p_building_id, projectionScope.buildingId);
    assert.equal(params.p_revision, 7);
    assert.deepEqual(params.p_issues.map((row) => row.issue_id), [projectionIssueId]);
    assert.deepEqual(params.p_tombstones, ["deleted"]);
    return { abortSignal: async (value) => { assert.equal(value, signal); return response; } };
  } };
  const sync = () => cloudIssuesRelational.syncRelationalIssueProjection(svc, projectionScope, issues, ["DELETED"], signal, 7);
  assert.equal(await sync(), false);
  response = { error: { code: "PGRST202" } };
  assert.equal(await sync(), false);
  response = { data: true };
  assert.equal(await sync(), true);
  response = { data: false };
  assert.equal(await sync(), false);
});

test("R9 opt-in relational query falls back to a filtered snapshot page until projection is current", async () => {
  const open = round2Issue(projectionIssueId, "ISSUE-021", { status: "Open" });
  const closed = round2Issue("closed", "ISSUE-022", { status: "Closed" });
  let response = { error: { code: "42P01" } };
  const svc = { from: (table) => {
    assert.equal(table, "cloud_issues");
    const filters = {};
    const query = { select: () => query, eq: (field, value) => { filters[field] = value; return query; },
      order: () => query, range: (start, end) => { assert.deepEqual([start, end], [0, 0]); return query; },
      abortSignal: async () => {
        assert.equal(filters.snapshot_revision, 3);
        assert.equal(filters.status, "Open");
        return response;
      } };
    return query;
  } };
  const query = () => cloudIssuesRelational.queryRelationalBuildingIssues(svc, projectionScope,
    { revision: 3, issues: [closed, open] }, { status: "Open", limit: 1 });
  assert.deepEqual(await query(), { issues: [open], total: 1, source: "snapshot" });
  const [row] = cloudIssuesRelational.projectIssuesToRelationalRows(projectionScope, [open]).issueRows;
  response = { count: 1, data: [{ ...row, cloud_issue_timeline: [], cloud_issue_media: [] }] };
  assert.deepEqual(await query(), { issues: [open], total: 1, source: "relational" });
});

test("R9 Realtime filters workspace and revision, coalesces events, and stops on cleanup", async (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const { projectId, buildingId } = projectionScope;
  const current = { activeProjectId: projectId, activeBuildingId: buildingId, currentRevision: 5 };
  const event = { eventProjectId: projectId, eventBuildingId: buildingId, eventRevision: "6" };
  assert.equal(cloudRealtimeSync.shouldRefreshOnRealtimeSnapshotEvent({ ...current, ...event }), true);
  for (const mismatch of [{ eventProjectId: "foreign" }, { eventBuildingId: "foreign" },
    { eventRevision: 5 }, { eventRevision: "5.5" }, { eventRevision: "9007199254740992" }]) {
    assert.equal(cloudRealtimeSync.shouldRefreshOnRealtimeSnapshotEvent({ ...current, ...event, ...mismatch }), false);
  }
  const listeners = new Map(), refreshed = [];
  let removals = 0;
  const channel = {
    on(_type, filter, listener) {
      assert.equal(filter.filter, `project_id=eq.${projectId}`);
      assert.equal(filter.table, "cloud_building_revision_signals");
      listeners.set(filter.event, listener);
      return channel;
    },
    subscribe: () => channel,
  };
  const client = { channel: () => channel, removeChannel: async (removed) => {
    assert.equal(removed, channel);
    removals++;
  } };
  const options = { client, projectId, buildingId, getCurrentRevision: () => 5, onRefresh: (n) => refreshed.push(n) };
  cloudRealtimeSync.subscribeBuildingSnapshotRealtime({ ...options, isGuest: true })();
  assert.equal(listeners.size, 0);
  const unsubscribe = cloudRealtimeSync.subscribeBuildingSnapshotRealtime(options);
  const emit = (event, revision, building = buildingId) => listeners.get(event)({ new: {
    project_id: projectId, building_id: building, revision,
  } });
  emit("INSERT", 6);
  emit("UPDATE", 7);
  emit("UPDATE", 8, "different-building");
  t.mock.timers.tick(300);
  await Promise.resolve();
  assert.deepEqual(refreshed, [7]);
  emit("UPDATE", 7);
  emit("UPDATE", 8);
  unsubscribe();
  t.mock.timers.tick(300);
  await Promise.resolve();
  assert.deepEqual(refreshed, [7]);
  assert.equal(removals, 1);
});

test("R9 expired signed media retries once through a same-origin authenticated URL", async (t) => {
  const url = issueMediaClient.buildAuthorizedIssueMediaUrl(projectionScope, "issue=one", "media #two", "image");
  assert.match(url, /issueId=issue%3Done&mediaId=media\+%23two&kind=image$/);
  assert.equal(issueMediaClient.authorizedIssueMediaUrlFromSource(url + "&sig=expired&sha256=a"), url);
  assert.equal(issueMediaClient.authorizedIssueMediaUrlFromSource("https://example.invalid" + url), null);
  const retry = issueMediaClient.resolveMediaRetryState({ attempts: 0, authorizedUrl: url, hasAccessToken: true });
  assert.deepEqual(retry, { status: "retry", attempts: 1, url });
  assert.deepEqual(issueMediaClient.resolveMediaRetryState({ attempts: retry.attempts, authorizedUrl: url, hasAccessToken: true }),
    { status: "failed", attempts: 1 });
  assert.equal(issueMediaClient.resolveMediaRetryState({ attempts: 0, authorizedUrl: url, hasAccessToken: false }).status, "failed");
  let status = 200;
  const fetchMock = t.mock.method(globalThis, "fetch", async (requestUrl, options) => {
    assert.equal(requestUrl, url);
    assert.equal(options.headers.Authorization, "Bearer fake-session");
    return new Response("image bytes", { status, headers: { "Content-Type": "image/png" } });
  });
  const objectUrl = await issueMediaClient.fetchAuthorizedMediaObjectUrl(url, "fake-session");
  assert.match(objectUrl, /^blob:/);
  URL.revokeObjectURL(objectUrl);
  status = 404;
  await assert.rejects(() => issueMediaClient.fetchAuthorizedMediaObjectUrl(url, "fake-session"), /404/);
  await assert.rejects(() => issueMediaClient.fetchAuthorizedMediaObjectUrl("https://example.invalid" + url, "fake-session"), /Invalid/);
  assert.equal(fetchMock.mock.callCount(), 2);
});

test("R10 handshake compares all four parts and schema with safe legacy defaults", () => {
  const config = { BIM_MIN_CLIENT_VERSION: "3.4.1.1", BIM_LATEST_CLIENT_VERSION: "3.9.0.10",
    BIM_MIN_SCHEMA_VERSION: "20", BIM_LATEST_SCHEMA_VERSION: "21", BIM_CLIENT_DOWNLOAD_URL: "https://portal.test/download" };
  const check = (clientVersion, schemaVersion) => cloudClientHandshake.evaluateClientHandshake({ clientVersion, schemaVersion, hostApp: "Revit" }, config);
  assert.equal(check("3.9.0.10", 21).clientUpdateStatus, "up_to_date");
  assert.equal(check("3.9.0.9", 21).clientUpdateStatus, "update_recommended");
  assert.equal(check("3.4.1.0", 21).clientUpdateStatus, "update_required");
  assert.equal(check("3.9.0.10", 20).clientUpdateStatus, "update_recommended");
  assert.equal(check("3.9.0.10", 19).clientUpdateStatus, "update_required");
  const legacy = check(null, null);
  assert.equal(legacy.clientUpdateStatus, "up_to_date");
  assert.equal(legacy.minSupportedClientVersion, "3.4.1.1");
  assert.equal(legacy.latestSchemaVersion, 21);
  assert.equal(legacy.clientDownloadUrl, config.BIM_CLIENT_DOWNLOAD_URL);
  assert.match(check("3.4.1.0", 21).clientUpdateMessage, /Revit/);
  assert.equal(cloudClientHandshake.evaluateClientHandshake({ clientVersion: "0.0.0.1", schemaVersion: 1 }).clientUpdateStatus, "up_to_date");
  assert.equal(cloudClientHandshake.evaluateClientHandshake({}, { BIM_CLIENT_DOWNLOAD_URL: "javascript:alert(1)" }).clientDownloadUrl, null);
});

test("R10 ping presents metadata to current clients and retains ok for missing headers", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const route = loadTsModule("src/app/api/cloud-sync/ping/route.ts", {
    "next/server": { NextResponse },
    "@/lib/cloud-sync-store": { CloudStoreError: Error },
    "@/lib/cloud-sync-desktop-auth": { authorizeDesktopCloudSync: async () => ({ ok: true, user: { email: "user@example.invalid" } }) },
    "@/lib/cloud-client-handshake": { readClientHandshake: (headers) => cloudClientHandshake.evaluateClientHandshake({
      clientVersion: headers.get("X-BIM-Client-Version"), schemaVersion: headers.get("X-BIM-Schema-Version"), hostApp: headers.get("X-BIM-Client-Host"),
    }, { BIM_MIN_SCHEMA_VERSION: "21" }) },
  });
  const url = "https://portal.test/api/cloud-sync/ping";
  const legacy = await (await route.GET(new NextRequest(url))).json();
  assert.equal(legacy.ok, true);
  assert.equal(legacy.clientUpdateStatus, "up_to_date");
  const current = await (await route.GET(new NextRequest(url, { headers: {
    "X-BIM-Schema-Version": "20", "X-BIM-Client-Version": "3.9.0.0", "X-BIM-Client-Host": "Navisworks",
  } }))).json();
  assert.equal(current.ok, true);
  assert.equal(current.clientUpdateStatus, "update_required");
  assert.match(current.clientUpdateMessage, /Navisworks/);
});

test("migration 014 creates scoped relational issue RLS, a revision lock, and idempotent Realtime publication", () => {
  const migration = fs.readFileSync(path.join(rootDir, "supabase/migrations/014_relational_cloud_issues_and_realtime.sql"), "utf8");
  for (const fragment of ["CREATE TABLE IF NOT EXISTS public.cloud_issues", "CREATE TABLE IF NOT EXISTS public.cloud_issue_timeline",
    "CREATE TABLE IF NOT EXISTS public.cloud_issue_media", "(project_id, building_id, status)", "(project_id, building_id, updated_at_utc DESC)",
    "(project_id, building_id, display_id)", "REFERENCES public.buildings (project_id, id) ON DELETE CASCADE",
    "ENABLE ROW LEVEL SECURITY", "fn_user_has_project_access(project_id)", "bim_account_suspended",
    "FOR UPDATE", "current_revision IS DISTINCT FROM p_revision", "pg_catalog.pg_publication_tables",
    "ALTER PUBLICATION supabase_realtime ADD TABLE public.cloud_building_issue_snapshots"]) {
    assert.ok(migration.includes(fragment), fragment);
  }
});

test("R10 readClientHandshake uses synced defaults when env vars are unset and allows env overrides", () => {
  const keys = [
    "BIM_MIN_CLIENT_VERSION",
    "BIM_LATEST_CLIENT_VERSION",
    "BIM_MIN_SCHEMA_VERSION",
    "BIM_LATEST_SCHEMA_VERSION",
    "BIM_CLIENT_DOWNLOAD_URL",
  ];
  const saved = Object.fromEntries(keys.map((k) => [k, process.env[k]]));
  try {
    for (const k of keys) delete process.env[k];
    const older = cloudClientHandshake.readClientHandshake(new Headers({
      "X-BIM-Client-Version": "3.8.0.0",
      "X-BIM-Schema-Version": cloudClientHandshake.DEFAULT_LATEST_SCHEMA_VERSION,
      "X-BIM-Client-Host": "Navisworks",
    }));
    assert.equal(older.latestClientVersion, cloudClientHandshake.DEFAULT_LATEST_CLIENT_VERSION);
    assert.equal(older.latestSchemaVersion, Number(cloudClientHandshake.DEFAULT_LATEST_SCHEMA_VERSION));
    assert.equal(older.clientUpdateStatus, "update_recommended");

    const current = cloudClientHandshake.readClientHandshake(new Headers({
      "X-BIM-Client-Version": cloudClientHandshake.DEFAULT_LATEST_CLIENT_VERSION,
      "X-BIM-Schema-Version": cloudClientHandshake.DEFAULT_LATEST_SCHEMA_VERSION,
      "X-BIM-Client-Host": "Revit",
    }));
    assert.equal(current.clientUpdateStatus, "up_to_date");

    process.env.BIM_LATEST_CLIENT_VERSION = "9.9.9.9";
    const overridden = cloudClientHandshake.readClientHandshake(new Headers({
      "X-BIM-Client-Version": cloudClientHandshake.DEFAULT_LATEST_CLIENT_VERSION,
      "X-BIM-Schema-Version": cloudClientHandshake.DEFAULT_LATEST_SCHEMA_VERSION,
    }));
    assert.equal(overridden.latestClientVersion, "9.9.9.9");
    assert.equal(overridden.clientUpdateStatus, "update_recommended");
  } finally {
    for (const k of keys) {
      if (saved[k] === undefined) delete process.env[k];
      else process.env[k] = saved[k];
    }
  }
});

test("migration 009 allows service_role/postgres admin SQL runs while blocking non-SuperAdmin modifications", () => {
  const migration = fs.readFileSync(path.join(rootDir, "supabase/migrations/009_protect_super_admin_members.sql"), "utf8");
  assert.ok(migration.includes("current_user IN ('postgres', 'supabase_admin', 'service_role')"));
  assert.ok(migration.includes("COALESCE(auth.role(), '') = 'service_role'"));
  assert.ok(migration.includes("IF target_is_super AND NOT fn_is_super_admin() THEN"));
  assert.ok(migration.includes("RAISE EXCEPTION 'TeamAdmin cannot modify role or remove a Super Admin member.'"));
});

test("issue snapshot route limits guest access to the share scope and requires admin for rebuild", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const expiry = new Date(Date.now() + 30000).toISOString();
  let row = { building_id: projectionScope.buildingId, expires_at_utc: expiry };
  let snapshotCalls = 0;
  const filters = new Map();
  const route = loadTsModule("src/app/api/issues/route.ts", {
    "next/server": { NextResponse },
    "@/lib/building-issue-cache": buildingIssueCache,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/cloud-issues-store": { ...cloudIssuesStore, getBuildingIssueSnapshot: async (scope, options) => {
      snapshotCalls++;
      assert.deepEqual(scope, projectionScope);
      assert.equal(options.mediaValidUntil, Math.floor(Date.parse(expiry) / 1000));
      assert.equal(options.publishedOnly, true);
      return { issues: [], teamMembers: [{ email: "private@example.invalid" }] };
    } },
    "@/lib/server-auth": { extractBearerToken: () => "", authenticateWebRequest: async (_req, options) => {
      assert.equal(options.minRole, "admin");
      return { ok: false, status: 403, error: "Admin required" };
    } },
    "@/lib/supabase": { createServiceSupabase: () => ({ from(table) {
      assert.equal(table, "project_share_links");
      const query = { select: () => query, eq: (key, value) => { filters.set(key, value); return query; },
        maybeSingle: async () => ({ data: row }) };
      return query;
    } }) },
  });
  const request = (params) => new NextRequest("https://portal.example.invalid/api/issues?" + new URLSearchParams({
    ...projectionScope, token: "guest-test", ...params,
  }));
  const allowed = await route.GET(request());
  assert.equal(allowed.status, 200);
  assert.deepEqual((await allowed.json()).teamMembers, []);
  assert.equal(filters.get("token"), "guest-test");
  assert.equal(filters.get("is_active"), true);
  row = { ...row, building_id: projectionIssueId };
  assert.equal((await route.GET(request())).status, 403);
  assert.equal((await route.GET(request({ forceRebuild: "1" }))).status, 403);
  assert.equal(snapshotCalls, 1);
});

async function projectionArchive(issueXml, media = [], tombstone = "") {
  const zip = new JSZip();
  zip.file("sync-manifest.xml", `<BimSyncPackage version="1.0"><Issues>${issueXml}</Issues><Tombstones>${tombstone}</Tombstones></BimSyncPackage>`);
  for (const [entry, bytes] of media) zip.file(entry, bytes);
  return zip.generateAsync({ type: "uint8array" });
}

test("metadata-only .bimsync projection retains media references and reads exactly one validated file when requested", async () => {
  const imagePath = `images/${projectionIssueId}/${projectionImageId}.png`;
  const attachmentPath = `files/${projectionIssueId}/reference.pdf`;
  const imageBytes = Uint8Array.of(137, 80, 78, 71);
  const attachmentBytes = Uint8Array.of(37, 80, 68, 70);
  const archive = await projectionArchive(
    `<Issue id="${projectionIssueId}"><Images><Image id="${projectionImageId}" path="${imagePath}" role="Before"/></Images>
      <Attachments><Attachment id="file-1" name="reference.pdf" path="${attachmentPath}" size="4"/></Attachments></Issue>`,
    [[imagePath, imageBytes], [attachmentPath, attachmentBytes]],
  );
  const parsed = await bimsyncParser.parseBimsyncArchive(archive, [], [], false, "pkg-1");
  assert.equal(parsed.issues[0].images[0].archivePath, imagePath);
  assert.equal(parsed.issues[0].attachments[0].archivePackageId, "pkg-1");
  assert.equal(parsed.issues[0].images[0].dataUrl, undefined);
  assert.equal(parsed.issues[0].attachments[0].dataUrl, undefined);
  assert.deepEqual(await bimsyncParser.extractSingleMediaFromBimsync(archive, attachmentPath), attachmentBytes);
  assert.equal(await bimsyncParser.extractSingleMediaFromBimsync(archive, "files/../sync-manifest.xml"), null);
  assert.equal(await bimsyncParser.extractSingleMediaFromBimsync(archive, "sync-manifest.xml"), null);
  const legacy = await bimsyncParser.parseBimsyncArchive(archive);
  assert.equal(legacy.issues[0].attachments[0].dataUrl, "data:application/pdf;base64,JVBERg==");
});

test("snapshot catch-up merges Desktop and Web packages, retries CAS, keeps tombstones, and answers unchanged without archive reads", async () => {
  const issue = (status, date, content = "") => `<Issue id="${projectionIssueId}">
    <Title>Clash</Title><Status>${status}</Status><UpdatedAtUtc>${date}T00:00:00Z</UpdatedAtUtc>${content}</Issue>`;
  const imagePath = `images/${projectionIssueId}/${projectionImageId}.png`;
  const archives = await Promise.all([
    projectionArchive(issue("Open", "2026-11-01", `<Images><Image id="${projectionImageId}" path="${imagePath}" role="Before"/></Images>`), [[imagePath, Uint8Array.of(1)]]),
    projectionArchive(issue("Closed", "2026-11-02", `<DeletedImages><Media id="${projectionImageId}"/></DeletedImages>
      <Comments><Comment id="1" author="Web">Resolved</Comment></Comments>`)),
    projectionArchive(issue("Open", "2026-11-01", '<Comments><Comment id="2" author="Desktop">Checked</Comment></Comments>')),
    projectionArchive("", [], `<DeletedIssue id="${projectionIssueId}" />`),
    projectionArchive(issue("Open", "2026-11-03")),
  ]);
  const packages = archives.map((bytes, index) => ({
    // R3: the server receive time is after every client edit time (no clock skew in this fixture).
    package_id: `pkg-${index + 1}`, projection_cursor: index + 1, created_at_utc: "2026-11-10T00:00:00Z",
    storage_provider: "inline", package_base64: Buffer.from(bytes).toString("base64"),
  }));
  for (let index = packages.length; index < 25; index++) {
    packages.push({ ...packages[4], package_id: `pkg-${index + 1}`, projection_cursor: index + 1 });
  }
  let count = 3, snapshot = null, attempts = 0, archiveReads = 0, queueReads = 0;
  const dualWrites = [];
  const svc = {
    from(table) {
      let fields, offset = 0, limit = Infinity;
      const filters = new Map();
      const q = {
        select(value) { fields = value; return q; }, eq(k, v) { filters.set(k, v); return q; },
        gt(k, v) { assert.equal(k, "projection_cursor"); offset = v; return q; },
        order() { return q; }, limit(n) { limit = n; return q; }, abortSignal() { return q; },
        async maybeSingle() {
          if (table === "buildings") return { data: { id: projectionScope.buildingId } };
          if (table === "cloud_building_issue_snapshots") {
            return { data: fields === "*" || !snapshot ? snapshot : { revision: snapshot.revision, package_cursor: snapshot.package_cursor } };
          }
          assert.equal(fields, "package_base64");
          archiveReads++;
          return { data: packages.find((item) => item.package_id === filters.get("package_id")) };
        },
        then(resolve) {
          queueReads++;
          assert.equal(table, "cloud_sync_packages");
          assert.doesNotMatch(fields, /package_base64/);
          return Promise.resolve({ data: packages.slice(0, count).filter((pkg) => pkg.projection_cursor > offset).slice(0, limit) }).then(resolve);
        },
      };
      return q;
    },
    rpc(name, { expected_revision, payload, p_revision }) {
      if (name === "fn_sync_relational_cloud_issues") {
        assert.equal(p_revision, snapshot?.revision, "dual-write starts only after the matching snapshot has committed");
        dualWrites.push(p_revision);
        return { async abortSignal() { return { error: { code: "PGRST202" } }; } };
      }
      assert.equal(name, "fn_commit_building_issue_snapshot");
      assert.equal(expected_revision, snapshot?.revision ?? 0);
      return { async abortSignal() {
        if (attempts++ === 0) return { data: false };
        snapshot = payload;
        return { data: true };
      } };
    },
  };
  const first = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc });
  assert.equal(attempts, 2);
  assert.deepEqual(dualWrites, [first.revision]);
  assert.equal(first.issues[0].status, "Closed");
  assert.deepEqual(first.issues[0].images, []);
  // R2: a package issue without a display id receives the next canonical number plus its IssueNumber entry.
  assert.equal(first.issues[0].displayId, "ISSUE-001");
  assert.deepEqual(new Set(first.issues[0].timeline.map((entry) => entry.id)), new Set(["1", "2", `renum-${projectionIssueId}-1`]));
  assert.equal(first.issueSummary.closedIssues, 1);
  const beforeUnchanged = archiveReads;
  const unchanged = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc, sinceRevision: first.revision });
  assert.equal(unchanged.unchanged, true);
  assert.equal(beforeUnchanged, archiveReads);
  count = 5;
  const update = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc, sinceRevision: first.revision });
  assert.deepEqual(update.issues, []);
  assert.equal(update.watermarkPackageId, "pkg-5");
  assert.equal(archiveReads - beforeUnchanged, 2);
  const rebuilt = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc, forceRebuild: true });
  assert.deepEqual(rebuilt.issues, update.issues);
  for (const size of [12, 24, 25]) {
    count = size;
    const before = queueReads;
    const result = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc, forceRebuild: true });
    assert.equal(result.watermarkPackageId, `pkg-${size}`);
    assert.equal(queueReads - before, Math.floor(size / 12) + 1);
    assert.deepEqual(result.issues, []);
  }
});

test("snapshot uses legacy fallback only when the projection schema is unavailable", async () => {
  const resultFor = (code) => cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: {
    from() {
      const q = { select: () => q, eq: () => q, abortSignal: () => q, maybeSingle: async () => ({ error: { code } }) };
      return q;
    },
  } });
  assert.deepEqual(await resultFor("42P01"), { fallbackToLegacyPull: true });
  assert.deepEqual(await resultFor("PGRST205"), { fallbackToLegacyPull: true });
  await assert.rejects(resultFor("42501"), /snapshot revision/);
});

test("media signatures bind scope, archive identity, kind, name and expiry", () => {
  const secret = "unit-test-secret";
  const ref = {
    ...projectionScope, issueId: projectionIssueId, mediaId: projectionImageId,
    pkgId: "pkg-1", path: "files/issue/document.pdf", kind: "attachment", fileName: "report.pdf",
  };
  const signed = r2Storage.signIssueMediaToken(ref, 4000, secret);
  const valid = (testRef, expiration = 4000, now = 1000) => r2Storage.verifyIssueMediaToken(testRef, expiration, signed, now, secret);
  assert.equal(valid(ref), true);
  for (const [key, value] of Object.entries({
    projectId: "other", buildingId: "other", issueId: "other", mediaId: "other", pkgId: "other",
    path: "files/issue/other.pdf", kind: "image", fileName: "other.pdf",
  })) assert.equal(valid({ ...ref, [key]: value }), false, key);
  assert.equal(valid(ref, 4000, 4001), false);
  assert.equal(valid(ref, 4600, 1000), false);
  assert.equal(bimsyncParser.isIssueMediaArchivePath("files/issue/%2E%2E", "attachment"), false);
  assert.equal(bimsyncParser.isIssueMediaArchivePath("files/issue/report.pdf", "image"), false);
  const key = r2Storage.buildIssueMediaR2Key(ref);
  assert.equal(r2Storage.isValidIssueMediaR2Key(key, ref.projectId, ref.buildingId), true);
  assert.equal(r2Storage.isValidIssueMediaR2Key(key, "other", ref.buildingId), false);
  assert.notEqual(key, r2Storage.buildIssueMediaR2Key({ ...ref, pkgId: "pkg-2" }));
});

test("web status delta is a Desktop v1 ZIP with one issue, no saved photo bytes, and compatible deletion entries", async () => {
  const imagePath = `images/${projectionIssueId}/${projectionImageId}.png`;
  const prior = await projectionArchive(`<Issue id="${projectionIssueId}"><Status>Open</Status>
    <Images><Image id="${projectionImageId}" path="${imagePath}" role="Before"/></Images></Issue>`,
  [[imagePath, new Uint8Array(60000).fill(12)]]);
  const loaded = await bimsyncParser.parseBimsyncArchive(prior, [], [], false, "pkg-older");
  const delta = await bimsyncExporter.exportBimsyncArchive([{ ...loaded.issues[0], status: "Closed" }], {}, [],
    { isDelta: true, deletedIssueIds: [projectionImageId] });
  assert.ok(delta.length < 50000);
  const deltaZip = await JSZip.loadAsync(delta);
  assert.equal(deltaZip.file(imagePath), null);
  const manifest = await deltaZip.file("sync-manifest.xml").async("string");
  assert.match(manifest, /<BimSyncPackage version="1.0"/);
  const parsed = await bimsyncParser.parseBimsyncArchive(delta);
  assert.deepEqual(parsed.issues.map((issue) => [issue.id, issue.status]), [[projectionIssueId, "Closed"]]);
  assert.deepEqual(parsed.deletedIssueIds, [projectionImageId]);
});

test("manual export hydrates deferred image and attachment bytes and leaves the metadata record unchanged", async (t) => {
  const image = Uint8Array.of(137, 80, 78, 71);
  const attachment = Uint8Array.of(37, 80, 68, 70);
  const readMedia = t.mock.method(globalThis, "fetch", async (url) =>
    url === "/image"
      ? new Response(image, { headers: { "Content-Type": "image/png" } })
      : new Response(attachment, { headers: { "Content-Type": "application/octet-stream" } })
  );
  const previousReader = Object.getOwnPropertyDescriptor(globalThis, "FileReader");
  Object.defineProperty(globalThis, "FileReader", { configurable: true, value: class {
    async readAsDataURL(blob) {
      this.result = `data:${blob.type};base64,${Buffer.from(await blob.arrayBuffer()).toString("base64")}`;
      this.onload();
    }
  } });
  t.after(() => {
    if (previousReader) Object.defineProperty(globalThis, "FileReader", previousReader);
    else delete globalThis.FileReader;
  });
  const archive = await projectionArchive(`<Issue id="${projectionIssueId}"/>
`);
  const { issues: [issue] } = await bimsyncParser.parseBimsyncArchive(archive);
  issue.images = [{ id: projectionImageId, mediaUrl: "/image", imageRole: "Before", displayOrder: 0 }];
  issue.attachments = [{ id: "document", fileName: "drawing.pdf", mediaUrl: "/attachment" }];
  const hydrated = await issueMediaClient.hydrateIssueMediaDataUrls([issue]);
  const bytes = await bimsyncExporter.exportBimsyncArchive(hydrated);
  const exported = await JSZip.loadAsync(bytes);
  assert.equal(readMedia.mock.callCount(), 2);
  assert.equal(issue.images[0].dataUrl, undefined);
  assert.equal(issue.attachments[0].dataUrl, undefined);
  assert.deepEqual(await exported.file(`images/${projectionIssueId}/${projectionImageId}.png`).async("uint8array"), image);
  const file = Object.values(exported.files).find((entry) => !entry.dir && entry.name.startsWith("files/"));
  assert.deepEqual(await file.async("uint8array"), attachment);
});

test("buildProxiedIssueMediaUrl and hydrateIssueMediaDataUrls force proxy=1 and no-store for signed media URLs only", async (t) => {
  const signedUrl = `/api/issues/media?projectId=p1&buildingId=b1&issueId=${projectionIssueId}&mediaId=${projectionImageId}&kind=image&exp=9999&sig=abc`;
  const proxiedUrl = issueMediaClient.buildProxiedIssueMediaUrl(signedUrl);
  assert.equal(new URLSearchParams(proxiedUrl.split("?")[1]).get("proxy"), "1");
  assert.equal(new URLSearchParams(proxiedUrl.split("?")[1]).get("sig"), "abc");
  assert.equal(issueMediaClient.buildProxiedIssueMediaUrl(proxiedUrl), proxiedUrl);
  assert.equal(issueMediaClient.buildProxiedIssueMediaUrl("/image"), "/image");
  assert.equal(issueMediaClient.buildProxiedIssueMediaUrl("data:image/png;base64,AA=="), "data:image/png;base64,AA==");

  const previousReader = Object.getOwnPropertyDescriptor(globalThis, "FileReader");
  Object.defineProperty(globalThis, "FileReader", { configurable: true, value: class {
    async readAsDataURL(blob) {
      this.result = `data:${blob.type};base64,${Buffer.from(await blob.arrayBuffer()).toString("base64")}`;
      this.onload();
    }
  } });
  t.after(() => {
    if (previousReader) Object.defineProperty(globalThis, "FileReader", previousReader);
    else delete globalThis.FileReader;
  });

  const calls = [];
  const fetcher = async (url, init) => {
    calls.push({ url, cache: init?.cache });
    return new Response(Uint8Array.of(137, 80, 78, 71), { headers: { "Content-Type": "image/png" } });
  };
  const hydrated = await issueMediaClient.hydrateIssueMediaDataUrls(
    [{ id: projectionIssueId, images: [{ id: projectionImageId, mediaUrl: signedUrl, imageRole: "Before", displayOrder: 0 }], attachments: [] }],
    { imagesOnly: true, fetcher }
  );
  assert.equal(calls.length, 1);
  assert.equal(calls[0].url, proxiedUrl);
  assert.equal(calls[0].cache, "no-store");
  assert.match(hydrated[0].images[0].dataUrl, /^data:image\/png;base64,/);
});

test("pickIssueBeforeThumbnail prefers earliest Before image, falls back to non-After, and ignores After-only or sourceless entries", () => {
  assert.equal(issueMediaClient.pickIssueBeforeThumbnail([]), null);
  assert.equal(issueMediaClient.pickIssueBeforeThumbnail(undefined), null);
  assert.equal(
    issueMediaClient.pickIssueBeforeThumbnail([
      { id: "a1", imageRole: "After", displayOrder: 0, dataUrl: "data:image/png;base64,AA==" },
      { id: "b-empty", imageRole: "Before", displayOrder: 1 },
    ]),
    null
  );
  assert.equal(
    issueMediaClient.pickIssueBeforeThumbnail([
      { id: "ref2", imageRole: "Reference", displayOrder: 2, mediaUrl: "/ref2" },
      { id: "after0", imageRole: "After", displayOrder: 0, dataUrl: "data:image/png;base64,AA==" },
      { id: "ref1", imageRole: "Reference", displayOrder: 1, mediaUrl: "/ref1" },
    ])?.id,
    "ref1"
  );
  assert.equal(
    issueMediaClient.pickIssueBeforeThumbnail([
      { id: "ref0", imageRole: "Reference", displayOrder: 0, mediaUrl: "/ref0" },
      { id: "before2", imageRole: "Before", displayOrder: 2, mediaUrl: "/before2" },
      { id: "before1", imageRole: "Before", displayOrder: 1, dataUrl: "data:image/png;base64,AA==" },
    ])?.id,
    "before1"
  );
});

test("sortIssueImagesBeforeFirst keeps Before photos first on the left in BeforeAfterWipe regardless of displayOrder", () => {
  const input = [
    { id: "after-new", imageRole: "After", displayOrder: 0 },
    { id: "ref-0", imageRole: "Reference", displayOrder: 0 },
    { id: "before-2", imageRole: "Before", displayOrder: 2 },
    { id: "before-1", imageRole: "Before", displayOrder: 1 },
    { id: "after-2", imageRole: "After", displayOrder: 3 },
  ];
  const snapshot = input.map((x) => x.id);
  const sorted = issueMediaClient.sortIssueImagesBeforeFirst(input);
  assert.deepEqual(
    sorted.map((x) => x.id),
    ["before-1", "before-2", "after-new", "after-2", "ref-0"]
  );
  assert.deepEqual(input.map((x) => x.id), snapshot, "input array must not be mutated");
  assert.deepEqual(issueMediaClient.sortIssueImagesBeforeFirst([]), []);
  assert.deepEqual(issueMediaClient.sortIssueImagesBeforeFirst(null), []);

  const wipeSrc = fs.readFileSync(path.join(rootDir, "src/components/BeforeAfterWipe.tsx"), "utf8");
  assert.ok(
    wipeSrc.includes("sortIssueImagesBeforeFirst(images)"),
    "BeforeAfterWipe must sort Before thumbnails to the left via sortIssueImagesBeforeFirst"
  );
});
const serverAuth = loadTsModule("src/lib/server-auth.ts", {
  "./auth-rbac": authRbac,
  "./supabase": { createServiceSupabase: () => null, isSupabaseConfigured: () => false },
});
const cloudModelsStore = loadTsModule("src/lib/cloud-models-store.ts", {
  "./coord-3d": coord3d,
  "./model-manager-utils": modelManagerUtils,
  "./supabase": { createServiceSupabase: () => null },
  "./r2-storage": r2Storage,
  "./server-auth": serverAuth,
});
const cloudWorkspaceStore = loadTsModule("src/lib/cloud-workspace-store.ts", {
  "./auth-rbac": authRbac,
  "./building-issue-cache": buildingIssueCache,
  "./coord-3d": coord3d,
  "./cloud-models-store": cloudModelsStore,
  "./r2-storage": r2Storage,
  "./server-auth": serverAuth,
  "./supabase": { createServiceSupabase: () => null },
  "./types": {},
});
const cloudSyncStore = loadTsModule("src/lib/cloud-sync-store.ts", {
  "./supabase": { createServiceSupabase: () => null },
  "./cloud-sync-shared": cloudSyncShared,
  "./cloud-workspace-store": cloudWorkspaceStore,
  "./r2-storage": r2Storage,
  "./server-auth": serverAuth,
  "./types": {},
});
const desktopAuthStore = loadTsModule("src/lib/desktop-auth-store.ts", {
  "./auth-rbac": authRbac,
  "./server-auth": serverAuth,
  "./supabase": { createServiceSupabase: () => null },
});
const timelineUtils = loadTsModule("src/lib/timeline-utils.ts", { "./types": {} });
const sectionBoxUtils = loadTsModule("src/lib/section-box-utils.ts");
const r2ClientUpload = loadTsModule("src/lib/r2-client-upload.ts");
const cloudSyncDesktopAuth = loadTsModule("src/lib/cloud-sync-desktop-auth.ts", {
  "./auth-rbac": authRbac,
  "./cloud-sync-store": cloudSyncStore,
  "./cloud-sync-shared": cloudSyncShared,
  "./cloud-workspace-store": cloudWorkspaceStore,
  "./desktop-auth-store": desktopAuthStore,
  "./server-auth": serverAuth,
  "./supabase": { createServiceSupabase: () => null },
  "./types": {},
});

test("projectMetersToPlanPct returns null for out-of-bounds real-world coordinates instead of clamping to (100,100)", () => {
  const calib = spatialLink.computeTwoPointCalibration(
    { metersX: 0, metersY: 24, pctX: 0, pctY: 0 },
    { metersX: 40, metersY: 0, pctX: 100, pctY: 100 }
  );

  // Valid in-bounds coordinate works normally
  const inside = spatialLink.projectMetersToPlanPct(20, 12, calib);
  assert.deepEqual(inside, { xPct: 50, yPct: 50 });

  // Far-away real-world model coordinate should return null (not clamp to 100,100)
  const farAway = spatialLink.projectMetersToPlanPct(120, 85, calib);
  assert.equal(farAway, null);
});

test("autoFitIssueCoordinateBounds spreads real-world issues within 8..92% with higher Y mapped closer to top (North up)", () => {
  const sampleIssues = [
    { id: "a", pinMetersX: 100, pinMetersY: 200 },
    { id: "b", pinMetersX: 150, pinMetersY: 260 },
    { id: "c", pinMetersX: 125, pinMetersY: 230 },
    { id: "no-coords" },
  ];

  const { bounds, positions } = spatialLink.autoFitIssueCoordinateBounds(sampleIssues);
  assert.ok(bounds);
  assert.equal(bounds.mappedCount, 3);
  assert.equal(bounds.minX, 100);
  assert.equal(bounds.maxX, 150);

  const posA = positions.get("a");
  const posB = positions.get("b");
  const posC = positions.get("c");
  assert.ok(posA && posB && posC);
  assert.equal(positions.has("no-coords"), false);

  for (const p of [posA, posB, posC]) {
    assert.ok(p.xPct >= 8 && p.xPct <= 92, `xPct out of range: ${p.xPct}`);
    assert.ok(p.yPct >= 8 && p.yPct <= 92, `yPct out of range: ${p.yPct}`);
  }
  assert.ok(posB.xPct > posA.xPct, "Higher X should be further right");
  assert.ok(posB.yPct < posA.yPct, "Higher Y (North) should have smaller SVG yPct (higher on plan)");
});

test("parseBimsyncArchive deduplicates Comment history entries and sorts images by order", async () => {
  const manifestXml = `<?xml version="1.0" encoding="utf-8"?>
<BimSyncPackage PackageId="pkg-1" SourceModelName="INTEQC_PROJECT.rvt" SourceHostApp="Revit" CoordinateMode="Shared">
  <Issues>
    <Issue id="iss-1" displayId="ISSUE-030">
      <Title>โครงปรับโคลง ไม่มียัพพอร์ท ติดตั้ง</Title>
      <Status>Open</Status>
      <Priority>High</Priority>
      <Assignee>Thanakorn Boonlar</Assignee>
      <PinMetersX>45.2</PinMetersX>
      <PinMetersY>18.7</PinMetersY>
      <PinMetersZ>3.5</PinMetersZ>
      <Images>
        <Image id="img-2" path="media/shot2.png" order="2" role="" />
        <Image id="img-0" path="media/shot0.png" order="0" role="Before" />
      </Images>
      <Comments>
        <Comment id="c-1" author="Thanakorn Boonlar" createdAtUtc="2026-12-02T08:50:00Z">@Thanakorn PC. อยู่ตำแหน่งไหน</Comment>
      </Comments>
      <History>
        <Entry id="h-1" action="Updated" actor="Thanakorn Boonlar" occurredAtUtc="2026-12-02T08:50:00Z">
          <Change field="Comment" old="" new="@Thanakorn PC. อยู่ตำแหน่งไหน" />
          <Change field="Assignee" old="" new="Thanakorn Boonlar" />
        </Entry>
      </History>
    </Issue>
  </Issues>
</BimSyncPackage>`;

  const zip = new JSZip();
  zip.file("sync-manifest.xml", manifestXml);
  zip.file("media/shot0.png", Buffer.from([137, 80, 78, 71]));
  zip.file("media/shot2.png", Buffer.from([137, 80, 78, 71]));

  const buffer = await zip.generateAsync({ type: "uint8array" });
  const result = await bimsyncParser.parseBimsyncArchive(buffer, [], [], false);

  assert.equal(result.issues.length, 1);
  const iss = result.issues[0];
  assert.equal(iss.images[0].id, "img-0");
  assert.equal(iss.images[1].id, "img-2");
  // Comment entry + Assignee UPDATE entry only (duplicate Comment UPDATE dropped)
  assert.equal(iss.timeline.filter((t) => t.category === "COMMENT").length, 1);
  assert.equal(iss.timeline.filter((t) => t.fieldName === "Comment").length, 0);
  assert.equal(iss.timeline.filter((t) => t.fieldName === "Assignee").length, 1);
  assert.equal(iss.timeline.find((t) => t.fieldName === "Assignee")?.previousValue, undefined);
});

test("SQL migration 002 defines Auth/RLS, share links, and federated 3D columns", () => {
  const sqlPath = path.join(rootDir, "supabase", "migrations", "002_auth_federated_3d_and_room_parity.sql");
  const sql = fs.readFileSync(sqlPath, "utf8");
  for (const snippet of [
    "CREATE TABLE IF NOT EXISTS project_members",
    "CREATE TABLE IF NOT EXISTS project_share_links",
    "file_hash",
    "version_tag",
    "ENABLE ROW LEVEL SECURITY",
    "fn_user_has_project_access",
  ]) {
    assert.ok(sql.includes(snippet), `Missing expected SQL snippet in 002: ${snippet}`);
  }
});

test("coord-3d transforms Z-Up BIM meters to Y-Up Three.js and back cleanly with offset and rotation", () => {
  const origin = { x: 100, y: 200, z: 5, rotDeg: 35 };
  const pin = { x: 142.65, y: 218.4, z: 8.15 };
  const threePt = coord3d.bimMetersToThree(pin, origin);
  assert.equal(threePt.y, 3.15);

  const restored = coord3d.threeToBimMeters(threePt, origin);
  assert.ok(Math.abs(restored.x - pin.x) < 0.002);
  assert.ok(Math.abs(restored.y - pin.y) < 0.002);
  assert.ok(Math.abs(restored.z - pin.z) < 0.002);
});

test("Two-Way .bimsync export -> import round-trips issues, After PNG, timeline, and team directory", async () => {
  const pngDataUrl =
    "data:image/png;base64," + Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]).toString("base64");
  const sampleIssues = [
    {
      id: "iss-roundtrip-1",
      displayId: "ISSUE-099",
      title: "Duct vs Beam Clash",
      description: "Shift duct down 120mm",
      status: "InReview",
      priority: "High",
      assignee: "Somchai K.",
      watchers: ["Thanakorn Boonlar"],
      level: "Level 02",
      location: "Grid B-4",
      rootCause: "Coordination",
      isPublished: true,
      coordinateMode: "Shared",
      pinMetersX: 12.5,
      pinMetersY: 8.2,
      pinMetersZ: 3.1,
      elementRefs: [{ role: "Primary", model: "MEP.rvt", elementId: 90210 }],
      images: [
        {
          id: "img-after-1",
          imageRole: "After",
          displayOrder: 0,
          createdAtUtc: "2026-12-02T10:00:00Z",
          dataUrl: pngDataUrl,
        },
      ],
      timeline: [
        {
          id: "c-10",
          kind: "CommentAdded",
          category: "COMMENT",
          actor: "Somchai K.",
          occurredAtUtc: "2026-12-02T10:05:00Z",
          commentBody: "@Thanakorn Verified in 3D Track A",
        },
      ],
      createdBy: "Navisworks",
      updatedBy: "Somchai K.",
      updatedAtUtc: "2026-12-02T10:05:00Z",
    },
  ];
  const sampleTeam = [
    {
      displayName: "Thanakorn Boonlar",
      email: "thanakorn@bim.local",
      role: "BIM Coordinator",
      department: "BIM",
      disciplineCode: "BIM",
      isAdmin: true,
    },
  ];

  const bytes = await bimsyncExporter.exportBimsyncArchive(
    sampleIssues,
    { sourceModelName: "INTEQC_FED.nwd" },
    sampleTeam
  );
  const exportedZip = await JSZip.loadAsync(bytes);
  const exportedXml = await exportedZip.file("sync-manifest.xml").async("string");
  const imgMatch = exportedXml.match(/<Image[^>]+path="([^"]+)"/);
  assert.ok(imgMatch, "Image tag has path attribute");
  assert.match(imgMatch[1], /^images\/[0-9a-f-]{36}\/[0-9a-f-]{36}\.png$/);
  assert.ok(exportedZip.file(imgMatch[1]), "Canonical image entry exists in ZIP");

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], true);

  assert.equal(parsed.issues.length, 1);
  assert.equal(parsed.issues[0].displayId, "ISSUE-099");
  assert.equal(parsed.issues[0].status, "InReview");
  assert.equal(parsed.issues[0].images.length, 1);
  assert.equal(parsed.issues[0].images[0].imageRole, "After");
  assert.ok(parsed.issues[0].images[0].dataUrl?.startsWith("data:image/png;base64,"));
  assert.equal(parsed.issues[0].timeline[0].commentBody, "@Thanakorn Verified in 3D Track A");
  assert.equal(parsed.teamMembers.length, 1);
});

test("parseGasRoomPlannerJson parses GAS v3.2.0 export and validates geometry/schedule via RoomCore", () => {
  const sampleGasExport = JSON.stringify({
    project: { ProjectCode: "PRJ-GAS", ProjectName: "GAS Tower" },
    floors: [
      {
        FloorID: "fl-1",
        FloorCode: "L01",
        FloorName: "Level 01",
        ScaleJSON: JSON.stringify({ widthM: 50, aspect: 1.5 }),
      },
    ],
    rooms: [
      {
        RoomID: "rm-1",
        FloorID: "fl-1",
        Code: "RM-101",
        RoomName: "Lobby Lounge",
        Zone: "CIRC",
        Status: "Pending",
        PolygonsJSON: JSON.stringify([[{ x: 10, y: 10 }, { x: 30, y: 10 }, { x: 30, y: 30 }, { x: 10, y: 30 }]]),
        CheckItemsJSON: JSON.stringify([{ id: "c1", text: "Check ceiling", status: "Passed", note: "OK" }]),
        ScheduleJSON: JSON.stringify({ assignee: "Wichai", startDate: "2026-11-20", dueDate: "2026-12-05", progress: 80, discipline: "AR" }),
      },
    ],
  });

  const res = gasImport.parseGasRoomPlannerJson(sampleGasExport);
  assert.equal(res.projectCode, "PRJ-GAS");
  assert.equal(res.floors.length, 1);
  assert.equal(res.rooms.length, 1);
  assert.equal(res.rooms[0].code, "RM-101");
  assert.equal(res.rooms[0].schedule?.progress, 80);
  assert.ok((res.rooms[0].areaSqm ?? 0) > 0);
});

test("SQL migration 003 defines app_admins, Super Admin RLS helpers, auto-claim RPC, and last-admin trigger", () => {
  const sqlPath = path.join(rootDir, "supabase", "migrations", "003_super_admin_and_auth_bindings.sql");
  const sql = fs.readFileSync(sqlPath, "utf8");

  const expected = [
    "CREATE TABLE IF NOT EXISTS app_admins",
    "fn_is_super_admin()",
    "fn_user_has_project_access",
    "p_projects_super_admin_insert",
    "fn_claim_my_memberships()",
    "fn_prevent_last_project_admin_removal()",
    "trg_prevent_last_project_admin",
  ];
  for (const snippet of expected) {
    assert.ok(sql.includes(snippet), `Missing expected migration 003 snippet: ${snippet}`);
  }
});

test("auth-rbac enforces Option A permissions, Last-Admin lockout, Super Admin guard, and email provider detection", () => {
  const superAdmin = {
    id: "u-super",
    email: "thanakorn.bim@gmail.com",
    displayName: "Thanakorn",
    provider: "google",
    providerLabel: "Google",
    isSuperAdmin: true,
  };
  const projectAdmin = {
    id: "u-admin",
    email: "kanya.pm@outlook.com",
    displayName: "Kanya",
    provider: "azure",
    providerLabel: "Microsoft",
    isSuperAdmin: false,
  };
  const assignee = {
    id: "u-assign",
    email: "wichai.mep@bangkok-eng.co.th",
    displayName: "Wichai",
    provider: "azure",
    providerLabel: "Microsoft 365",
    isSuperAdmin: false,
  };
  const watcher = {
    id: "u-watch",
    email: "suda.qa@owner-group.co.th",
    displayName: "Suda",
    provider: "azure",
    providerLabel: "Microsoft 365",
    isSuperAdmin: false,
  };
  const uninvited = {
    id: "u-outsider",
    email: "outsider@external.com",
    displayName: "Outsider",
    provider: "google",
    providerLabel: "Google",
    isSuperAdmin: false,
  };

  const members = [
    { id: "m1", projectId: "prj-1", email: "kanya.pm@outlook.com", displayName: "Kanya", providerHint: "Microsoft", role: "TeamAdmin", status: "Active", userId: "u-admin" },
    { id: "m2", projectId: "prj-1", email: "wichai.mep@bangkok-eng.co.th", displayName: "Wichai", providerHint: "Corporate", role: "Assignee", status: "Active", userId: "u-assign" },
    { id: "m3", projectId: "prj-1", email: "suda.qa@owner-group.co.th", displayName: "Suda", providerHint: "Corporate", role: "Watcher", status: "Active", userId: "u-watch" },
  ];

  // Option A: only Super Admin may create or delete projects
  assert.equal(authRbac.canCreateProject(superAdmin), true);
  assert.equal(authRbac.canCreateProject(projectAdmin), false);
  assert.equal(authRbac.canCreateProject(assignee), false);
  assert.equal(authRbac.canCreateProject(watcher), false);
  assert.equal(authRbac.canCreateProject(null), false);
  assert.equal(authRbac.canDeleteProject(superAdmin), true);
  assert.equal(authRbac.canDeleteProject(projectAdmin), false);

  // Project management permissions
  assert.equal(authRbac.canManageProjectMembers(superAdmin, "prj-1", members), true);
  assert.equal(authRbac.canManageProjectMembers(projectAdmin, "prj-1", members), true);
  assert.equal(authRbac.canManageProjectMembers(assignee, "prj-1", members), false);
  assert.equal(authRbac.canManageBuildingsOrModels(watcher, "prj-1", members), false);

  // Content edit permissions
  assert.equal(authRbac.canEditProjectContent(assignee, "prj-1", members), true);
  assert.equal(authRbac.canEditProjectContent(watcher, "prj-1", members), false);
  assert.equal(authRbac.canEditProjectContent(uninvited, "prj-1", members), false);

  // Last-TeamAdmin lockout guard
  assert.equal(authRbac.canRemoveOrDemoteMember(members, "m1").allowed, false);
  assert.equal(authRbac.canRemoveOrDemoteMember(members, "m1", "Assignee").allowed, false);
  assert.equal(authRbac.canRemoveOrDemoteMember(members, "m2").allowed, true);
  const withTwoAdmins = [
    ...members,
    { id: "m4", projectId: "prj-1", email: "co-admin@gmail.com", displayName: "CoAdmin", providerHint: "Google", role: "TeamAdmin", status: "Active" },
  ];
  assert.equal(authRbac.canRemoveOrDemoteMember(withTwoAdmins, "m1").allowed, true);

  // Strict 3-owner SuperAdmin lockout guard (no external additions or removals allowed)
  assert.equal(authRbac.canRemoveSuperAdmin(["thanakorn.boonlar@gmail.com"], "thanakorn.boonlar@gmail.com").allowed, false);
  assert.equal(
    authRbac.canRemoveSuperAdmin(["thanakorn.boonlar@gmail.com", "director@company.co.th"], "director@company.co.th").allowed,
    false
  );

  // Project filtering per account
  const allProjects = [{ id: "prj-1" }, { id: "prj-2" }];
  assert.equal(authRbac.filterAccessibleProjects(allProjects, superAdmin, members, false).length, 2);
  assert.deepEqual(
    authRbac.filterAccessibleProjects(allProjects, assignee, members, false).map((p) => p.id),
    ["prj-1"]
  );
  assert.equal(authRbac.filterAccessibleProjects(allProjects, uninvited, members, false).length, 0);
  assert.equal(authRbac.filterAccessibleProjects(allProjects, null, members, true).length, 2);

  // Provider detection & email parsing
  assert.equal(authRbac.inferEmailProviderHint("user@gmail.com"), "Google");
  assert.equal(authRbac.inferEmailProviderHint("pm@outlook.com"), "Microsoft");
  assert.equal(authRbac.inferEmailProviderHint("lead@company.co.th"), "Corporate (Google / M365)");
  assert.deepEqual(
    authRbac.parseSuperAdminEmails(" Admin@Co.TH , second@gmail.com;admin@co.th "),
    ["admin@co.th", "second@gmail.com"]
  );

  // Built-in Super Admin accounts (Gmail + Hotmail/Outlook + CN-Thai)
  const expectedBuiltins = [
    "thanakorn.boonlar@gmail.com",
    "bol1.2@hotmail.com",
    "thanakbo@cn-thai.co.th",
  ];
  for (const em of expectedBuiltins) {
    assert.ok(authRbac.BUILTIN_SUPER_ADMIN_EMAILS.includes(em), `Missing built-in Super Admin: ${em}`);
    assert.equal(authRbac.isBuiltInSuperAdminEmail(em.toUpperCase()), true);
  }
  const mergedSupers = authRbac.getEffectiveSuperAdminEmails("extra@company.co.th", ["db@company.co.th"]);
  assert.deepEqual(mergedSupers, expectedBuiltins);
  assert.equal(mergedSupers.includes("extra@company.co.th"), false);
  assert.equal(mergedSupers.includes("db@company.co.th"), false);

  const sql003 = fs.readFileSync(
    path.join(rootDir, "supabase", "migrations", "003_super_admin_and_auth_bindings.sql"),
    "utf8"
  );
  for (const em of expectedBuiltins) {
    assert.ok(sql003.includes(em), `Migration 003 should seed built-in Super Admin: ${em}`);
  }
});

test("viewcube-math converts matrixWorldInverse cleanly without scientific notation and aligns compass directions", () => {
  const identity = [
    1, 1e-16, 0, 0,
    -1e-15, 1, 0, 0,
    0, 0, 1, 0,
    12, -5, 8, 1,
  ];
  const cssIdentity = viewCubeMath.threeMatrixInverseToCss3d(identity);
  assert.equal(cssIdentity, "matrix3d(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1)");
  assert.equal(cssIdentity.includes("e-"), false);

  // Shortest angle delta stays within [-PI, PI] across wrap boundary
  const deltaWrap = viewCubeMath.shortestAngleDelta(Math.PI - 0.1, -Math.PI + 0.1);
  assert.ok(Math.abs(deltaWrap - 0.2) < 1e-6);
  const deltaWrapBack = viewCubeMath.shortestAngleDelta(-Math.PI + 0.1, Math.PI - 0.1);
  assert.ok(Math.abs(deltaWrapBack + 0.2) < 1e-6);

  // Canonical directions align with coord-3d (+X East, +Y Up, -Z North, +Z South)
  assert.ok(viewCubeMath.VIEWCUBE_DIRECTIONS.NORTH.z < 0);
  assert.ok(viewCubeMath.VIEWCUBE_DIRECTIONS.SOUTH.z > 0);
  assert.ok(viewCubeMath.VIEWCUBE_DIRECTIONS.EAST.x > 0);
  assert.ok(viewCubeMath.VIEWCUBE_DIRECTIONS.WEST.x < 0);
  assert.ok(viewCubeMath.VIEWCUBE_DIRECTIONS.TOP.y > 0.99);
});

test("ifc-grid-plan extracts millimeter IfcGrid axes with ObjectPlacement and computes calibrated 2D bounds", () => {
  const IFCGRID = 3009269134;
  const IFCBUILDINGSTOREY = 3124254112;
  const IFCSIUNIT = 448429030;

  const lines = new Map([
    [1, { UnitType: { value: "LENGTHUNIT" }, Name: { value: "METRE" }, Prefix: { value: "MILLI" } }],
    [10, { LongName: { value: "Level 02" }, Elevation: { value: 3600 } }],
    [11, { Name: { value: "Level 01" }, Elevation: { value: 0 } }],
    [20, { Coordinates: [{ value: 1000 }, { value: 2000 }] }],
    [21, { Location: { value: 20 } }],
    [22, { RelativePlacement: { value: 21 } }],
    [30, { Coordinates: [{ value: 0 }, { value: 0 }] }],
    [31, { Coordinates: [{ value: 0 }, { value: 20000 }] }],
    [32, { Points: [{ value: 30 }, { value: 31 }] }],
    [33, { AxisTag: { value: "A" }, AxisCurve: { value: 32 } }],
    [40, { Coordinates: [{ value: 0 }, { value: 5000 }] }],
    [41, { Coordinates: [{ value: 15000 }, { value: 5000 }] }],
    [42, { Points: [{ value: 40 }, { value: 41 }] }],
    [43, { AxisTag: { value: "1" }, AxisCurve: { value: 42 } }],
    [50, { ObjectPlacement: { value: 22 }, UAxes: [{ value: 33 }], VAxes: [{ value: 43 }] }],
  ]);

  const mockIfcApi = {
    GetLineIDsWithType: (_modelId, type) => {
      if (type === IFCSIUNIT) return [1];
      if (type === IFCBUILDINGSTOREY) return [10, 11];
      if (type === IFCGRID) return [50];
      return [];
    },
    GetLine: (_modelId, id) => lines.get(id) ?? null,
  };

  const { gridAxes, storeys, unitScale } = ifcGridPlan.extractIfcGridsAndStoreys(mockIfcApi, 0, {
    IFCGRID,
    IFCBUILDINGSTOREY,
    IFCSIUNIT,
  });

  assert.equal(unitScale, 0.001);
  assert.equal(storeys.length, 2);
  assert.equal(storeys[0].name, "Level 01");
  assert.equal(storeys[0].elevationMeters, 0);
  assert.equal(storeys[1].name, "Level 02");
  assert.equal(storeys[1].elevationMeters, 3.6);

  assert.equal(gridAxes.length, 2);
  assert.equal(gridAxes[0].tag, "A");
  assert.deepEqual(gridAxes[0].p1, { x: 1, y: 2 });
  assert.deepEqual(gridAxes[0].p2, { x: 1, y: 22 });
  assert.equal(gridAxes[1].tag, "1");
  assert.deepEqual(gridAxes[1].p1, { x: 1, y: 7 });
  assert.deepEqual(gridAxes[1].p2, { x: 16, y: 7 });

  const { calibration, scale } = ifcGridPlan.computePlanCalibrationFromBounds(
    { minX: 1, maxX: 16, minY: 2, maxY: 22 },
    1.613
  );
  assert.equal(scale.widthM, 15);
  assert.equal(scale.ortho, true);

  const projA = ifcGridPlan.projectGridAxisToPlanPct(gridAxes[0], calibration);
  assert.deepEqual(projA.p1, { xPct: 0, yPct: 100 });
  assert.deepEqual(projA.p2, { xPct: 0, yPct: 0 });
});

test("room-csv-export sorts rooms cleanly and builds RFC4180 CSV with UTF-8 BOM", () => {
  const mkRoom = (id, zone, code, x, y, name, checkStatus = "Passed") => ({
    id,
    floorId: "fl-1",
    code,
    roomName: name,
    zone,
    color: "#0F6CBD",
    polygons: [[{ x, y }, { x: x + 10, y }, { x: x + 10, y: y + 8 }, { x, y: y + 8 }]],
    manualStatus: "Pending",
    areaSqm: 24.5,
    gridLine: "A-B / 1-2",
    phase: "Phase 1",
    checkItems: [{ id: "c1", text: "HVAC", status: checkStatus, note: "Verified" }],
  });

  const rBottom = mkRoom("r1", "Zone A", "RM-102", 10, 40, "X-Ray");
  const rTopRight = mkRoom("r2", "Zone B", "RM-103", 50, 10, "CT Room");
  const rTopLeft = mkRoom("r3", "Zone A", "RM-101", 10, 10, 'Room "A", Special');

  const topDown = roomCsvExport.sortRoomsTopToBottom([rBottom, rTopRight, rTopLeft]);
  assert.deepEqual(topDown.map((r) => r.code), ["RM-101", "RM-103", "RM-102"]);

  const byZone = roomCsvExport.sortRoomsByZone([rBottom, rTopRight, rTopLeft]);
  assert.deepEqual(byZone.map((r) => r.code), ["RM-101", "RM-102", "RM-103"]);

  const csv = roomCsvExport.buildRoomsCsv([
    { projectCode: "HOSP-01", buildingCode: "BLD-A", floorName: "Level 01", room: rTopLeft },
  ]);
  assert.ok(csv.startsWith("\uFEFFProject,Building,Floor,Zone,Code,RoomName,AreaSqm,GridLine,Phase,Status,ChecklistSummary"));
  assert.ok(csv.includes('"Room ""A"", Special"'));
  assert.ok(csv.includes("24.5"));
});

test("local-db persists, validates, measures stats, and clears workspace snapshots across reloads", async () => {
  const mem = localDb.createMemoryKvAdapter();

  const snapshot = localDb.buildWorkspaceSnapshot({
    savedAtUtc: "2026-12-02T14:00:00.000Z",
    projects: [
      {
        id: "proj-1",
        projectCode: "PRJ-01",
        projectName: "Hospital Wing",
        client: "MOH",
        status: "Active",
        teamMembers: [],
        createdAtUtc: "2026-12-01T00:00:00Z",
        updatedAtUtc: "2026-12-02T14:00:00Z",
        buildings: [
          {
            id: "bld-1",
            buildingCode: "BLD-A",
            buildingName: "Main Tower",
            floors: [
              {
                id: "fl-1",
                buildingId: "bld-1",
                floorCode: "L01",
                floorName: "Level 01",
                planImageUrl: "data:image/png;base64,iVBORw0KGgo=",
                viewerTrack: "ifc_frag",
                modelAssetName: "ARCH.ifc",
              },
            ],
            rooms: [
              {
                id: "rm-1",
                floorId: "fl-1",
                code: "RM-101",
                roomName: "OR-01",
                zone: "Zone A",
                color: "#0F6CBD",
                polygons: [[{ x: 10, y: 10 }, { x: 30, y: 10 }, { x: 30, y: 30 }, { x: 10, y: 30 }]],
                manualStatus: "Pending",
                areaSqm: 42.5,
                checkItems: [],
              },
            ],
            issues: [
              {
                id: "iss-1",
                displayId: "ISS-001",
                title: "Duct clash with beam",
                status: "Open",
                priority: "High",
                assignee: "Thanakorn",
                reporter: "QA",
                level: "Level 01",
                location: "Grid A-1",
                floorId: "fl-1",
                roomId: "rm-1",
                images: [],
                timeline: [],
                elementRefs: [],
                createdAtUtc: "2026-12-01T00:00:00Z",
                updatedAtUtc: "2026-12-02T00:00:00Z",
              },
            ],
            federatedModels: [],
            ifcGridAxes: [
              { id: "g1", tag: "A", axisGroup: "U", p1: { x: 0, y: 0 }, p2: { x: 0, y: 20 } },
            ],
            originOffset: { x: 0, y: 0, z: 0, rotDeg: 0 },
            uploadedPlanUrl: "data:image/png;base64,iVBORw0KGgo=",
            lastSync: null,
            isImportedCoordinateMode: false,
          },
        ],
      },
    ],
    projectMembers: [
      {
        id: "pm-1",
        projectId: "proj-1",
        email: "thanakorn.boonlar@gmail.com",
        displayName: "Thanakorn",
        providerHint: "Google / Gmail",
        role: "TeamAdmin",
        status: "Active",
      },
    ],
    shareLinks: [
      {
        id: "sl-1",
        projectId: "proj-1",
        token: "tok-1",
        label: "Guest Review",
        expiresAtUtc: "2026-12-31T23:59:59Z",
        isActive: true,
      },
    ],
    superAdminEmails: ["thanakorn.boonlar@gmail.com"],
    nav: {
      activeProjectId: "proj-1",
      activeBuildingId: "bld-1",
      floorId: "fl-1",
      selectedRoomId: "rm-1",
      selectedIssueId: "iss-1",
      viewLevel: "workspace",
      wsTab: "view3d",
      lang: "th",
    },
  });

  const savedOk = await localDb.saveWorkspaceSnapshot(snapshot, mem);
  assert.equal(savedOk, true);

  const loaded = await localDb.loadWorkspaceSnapshot(mem);
  assert.ok(loaded);
  assert.equal(loaded.projects.length, 1);
  assert.equal(loaded.projects[0].buildings[0].floors[0].planImageUrl, "data:image/png;base64,iVBORw0KGgo=");
  assert.equal(loaded.projects[0].buildings[0].rooms[0].code, "RM-101");
  assert.equal(loaded.projects[0].buildings[0].issues[0].displayId, "ISS-001");
  assert.equal(loaded.projects[0].buildings[0].ifcGridAxes?.length, 1);
  assert.equal(loaded.projectMembers[0].email, "thanakorn.boonlar@gmail.com");
  assert.equal(loaded.shareLinks[0].token, "tok-1");
  assert.equal(loaded.nav.wsTab, "view3d");
  assert.equal(loaded.nav.viewLevel, "workspace");

  // Legacy 2D/Schedule tab values migrate safely to view3d instead of invalidating IndexedDB snapshots
  const migratedPlan2d = localDb.validateWorkspaceSnapshot({
    ...snapshot,
    nav: { ...snapshot.nav, wsTab: "plan2d" },
  });
  assert.equal(migratedPlan2d?.nav.wsTab, "view3d");
  const migratedSchedule = localDb.validateWorkspaceSnapshot({
    ...snapshot,
    nav: { ...snapshot.nav, wsTab: "schedule" },
  });
  assert.equal(migratedSchedule?.nav.wsTab, "view3d");

  // Validation rejects corrupt, empty-projects, or mismatched schemaVersion payloads
  assert.equal(localDb.validateWorkspaceSnapshot(null), null);
  assert.equal(localDb.validateWorkspaceSnapshot({ ...snapshot, projects: [] }), null);
  assert.equal(localDb.validateWorkspaceSnapshot({ ...snapshot, schemaVersion: 999 }), null);

  // Stats computation
  const stats = localDb.computeSnapshotStats(loaded);
  assert.equal(stats.hasSnapshot, true);
  assert.equal(stats.projectCount, 1);
  assert.equal(stats.buildingCount, 1);
  assert.equal(stats.roomCount, 1);
  assert.equal(stats.issueCount, 1);
  assert.ok(stats.approxBytes > 100);

  const emptyStats = localDb.computeSnapshotStats(null);
  assert.equal(emptyStats.hasSnapshot, false);
  assert.equal(emptyStats.approxBytes, 0);

  // Clear removes persisted snapshot
  await localDb.clearWorkspaceSnapshot(mem);
  const afterClear = await localDb.loadWorkspaceSnapshot(mem);
  assert.equal(afterClear, null);
});

test("parseBimsyncArchive handles UTF-8 BOM, nested manifest path, tombstones, and legacy PinX fallback", async () => {
  const bomManifest =
    "\uFEFF" +
    `<?xml version="1.0" encoding="utf-8"?>
<BimSyncPackage version="2.0">
  <PackageId>pkg-bom-1</PackageId>
  <SourceModelName>ITG-T5.nwd</SourceModelName>
  <SourceHostApp>Navisworks</SourceHostApp>
  <CoordinateMode>Shared</CoordinateMode>
  <Issues>
    <Issue id="iss-legacy-1" displayId="ISS-001">
      <Title>Valve interference</Title>
      <Status>Open</Status>
      <Priority>High</Priority>
      <Level>Level 02</Level>
      <PinX>650012.5</PinX>
      <PinY>1500024.25</PinY>
      <PinZ>4.2</PinZ>
    </Issue>
  </Issues>
  <Tombstones>
    <DeletedIssue id="iss-deleted-9" displayId="ISS-009">Removed old clash</DeletedIssue>
  </Tombstones>
</BimSyncPackage>`;

  const zip = new JSZip();
  zip.file("nested/Sync-Manifest.xml", bomManifest);
  const bytes = await zip.generateAsync({ type: "uint8array" });

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], false);
  assert.equal(parsed.issues.length, 1);
  assert.equal(parsed.issues[0].pinMetersX, 650012.5);
  assert.equal(parsed.issues[0].pinMetersY, 1500024.25);
  assert.equal(parsed.issues[0].pinMetersZ, 4.2);
  assert.deepEqual(parsed.deletedIssueIds, ["iss-deleted-9"]);
  assert.equal(parsed.summary.tombstoneCount, 1);
});

test("web-ifc streams Shared-Coordinate IFC4 mesh without flatMesh.delete() crash and rebases in Float64", async () => {
  const WebIFC = require("web-ifc");
  const api = new WebIFC.IfcAPI();
  await api.Init(undefined, true);
  const ifc = `ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('ViewDefinition [ReferenceView_V1.2]'),'2;1');
FILE_NAME('test.ifc','2026-12-02T00:00:00',(''),(''),'Revit','Revit','');
FILE_SCHEMA(('IFC4'));
ENDSEC;
DATA;
#1=IFCPROJECT('0001',$,'Proj',$,$,$,$,(#10),#15);
#10=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#11,$);
#11=IFCAXIS2PLACEMENT3D(#12,$,$);
#12=IFCCARTESIANPOINT((0.,0.,0.));
#15=IFCUNITASSIGNMENT((#16));
#16=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
#20=IFCSITE('0002',$,'Site',$,$,#21,$,$,.ELEMENT.,$,$,$,$,$);
#21=IFCLOCALPLACEMENT($,#22);
#22=IFCAXIS2PLACEMENT3D(#23,$,$);
#23=IFCCARTESIANPOINT((650000000.,1500000000.,0.));
#30=IFCWALL('0003',$,'Wall1',$,$,#31,#40,'12345',.STANDARD.);
#31=IFCLOCALPLACEMENT(#21,#32);
#32=IFCAXIS2PLACEMENT3D(#33,$,$);
#33=IFCCARTESIANPOINT((0.,0.,0.));
#40=IFCPRODUCTDEFINITIONSHAPE($,$,(#41));
#41=IFCSHAPEREPRESENTATION(#10,'Body','SweptSolid',(#42));
#42=IFCEXTRUDEDAREASOLID(#43,#44,#45,3000.);
#43=IFCRECTANGLEPROFILEDEF(.AREA.,$,#46,5000.,200.);
#44=IFCAXIS2PLACEMENT3D(#12,$,$);
#45=IFCDIRECTION((0.,0.,1.));
#46=IFCAXIS2PLACEMENT2D(#47,$);
#47=IFCCARTESIANPOINT((0.,0.));
#50=IFCRELAGGREGATES('0004',$,$,$,#1,(#20));
#51=IFCRELCONTAINEDINSPATIALSTRUCTURE('0005',$,$,$,(#30),#20);
ENDSEC;
END-ISO-10303-21;`;

  const mid = api.OpenModel(new TextEncoder().encode(ifc), { COORDINATE_TO_ORIGIN: false });
  let meshCount = 0;
  let typeName = "";
  let rebased = [0, 0, 0];
  try {
    api.StreamAllMeshes(
      mid,
      (fm) => {
        const line = api.GetLine(mid, fm.expressID, false);
        typeName = api.GetNameFromTypeCode(Number(line.type));
        const p = fm.geometries.get(0);
        const g = api.GetGeometry(mid, p.geometryExpressID);
        const v = api.GetVertexArray(g.GetVertexData(), g.GetVertexDataSize());
        const idx = new Uint32Array(api.GetIndexArray(g.GetIndexData(), g.GetIndexDataSize()));
        assert.ok(v.length > 0 && idx.length > 0);
        const m = Array.from(p.flatTransformation);
        const anc = { x: 650000, y: 1.5, z: -1500000 };
        rebased = [m[12] - anc.x, m[13] - anc.y, m[14] - anc.z];
        if (typeof g.delete === "function") g.delete();
        meshCount++;
      },
      true
    );
  } finally {
    api.CloseModel(mid);
    api.Dispose();
  }

  assert.equal(meshCount, 1);
  assert.equal(typeName.toUpperCase(), "IFCWALL");
  assert.ok(Math.abs(rebased[0]) < 1e-6);
  assert.ok(Math.abs(rebased[1]) < 1e-6);
  assert.ok(Math.abs(rebased[2]) < 1e-6);
});

test("setup-wizard-logic enforces strict 4-step sequential gates and Strict 3A .bimsync preflight", () => {
  const baseBuilding = {
    id: "bld-test",
    buildingCode: "BLD-T5",
    buildingName: "ITG-T5 Main",
    floors: [
      {
        id: "fl-1",
        buildingId: "bld-test",
        floorCode: "L01",
        floorName: "Level 01",
        viewerTrack: "ifc_frag",
        modelAssetName: "",
      },
    ],
    rooms: [],
    issues: [],
    federatedModels: [],
    originOffset: { x: 0, y: 0, z: 0, rotDeg: 0 },
    uploadedPlanUrl: null,
    lastSync: null,
    isImportedCoordinateMode: false,
    setupState: {
      coordinateMode: "Shared",
      floorSourceMode: "auto_ifc",
      step1Confirmed: false,
      bimsyncSkipped: false,
      launched: false,
    },
  };

  // Fresh building locks Steps 2..4 and workspace
  let g = setupWizardLogic.evaluateWizardGates(baseBuilding);
  assert.equal(g.maxUnlockedStep, 1);
  assert.equal(g.isWorkspaceUnlocked, false);

  // Confirm Step 1 -> unlocks Step 2 only
  const afterStep1 = {
    ...baseBuilding,
    setupState: { ...baseBuilding.setupState, step1Confirmed: true },
  };
  g = setupWizardLogic.evaluateWizardGates(afterStep1);
  assert.equal(g.step1Pass, true);
  assert.equal(g.maxUnlockedStep, 2);

  // Load real IFC (meshes > 0 + bounds) -> unlocks Step 3 (.bimsync) directly without 2D floor calibration
  const afterStep2 = {
    ...afterStep1,
    ifcMeshCount: 420,
    ifcBoundsMeters: { minX: 650000, maxX: 650060, minY: 1500000, maxY: 1500040, minZ: 0, maxZ: 12 },
    federatedModels: [
      {
        id: "mdl-1",
        name: "T5_AR.ifc",
        discipline: "FEDERATED",
        versionTag: "V1",
        fileHash: "abc",
        sizeBytes: 1024,
        visible: true,
        elementCount: 100,
        sourceKind: "ifc",
      },
    ],
  };
  g = setupWizardLogic.evaluateWizardGates(afterStep2);
  assert.equal(g.step2Pass, true);
  assert.equal(g.maxUnlockedStep, 3);

  // Strict 3A Preflight checks in Step 3:
  const emptyPreflight = setupWizardLogic.checkBimsyncPreflight(
    { summary: { packageId: "p1", sourceModelName: "M", sourceHostApp: "Navisworks", coordinateMode: "Shared", issueCount: 0, imageCount: 0, beforeCount: 0, afterCount: 0, teamMemberCount: 0, tombstoneCount: 0 }, issues: [] },
    afterStep2
  );
  assert.equal(emptyPreflight.ok, false);
  assert.equal(emptyPreflight.blockReason, "empty_delta");

  const mismatchPreflight = setupWizardLogic.checkBimsyncPreflight(
    {
      summary: { packageId: "p2", sourceModelName: "M", sourceHostApp: "Revit", coordinateMode: "ProjectInternal", issueCount: 1, imageCount: 0, beforeCount: 0, afterCount: 0, teamMemberCount: 0, tombstoneCount: 0 },
      issues: [{ id: "i1", displayId: "ISS-01", title: "Clash", status: "Open", priority: "High", assignee: "A", level: "Level 01", location: "", watchers: [], elementRefs: [], images: [], timeline: [], updatedAtUtc: "2026-12-02T00:00:00Z", pinMetersX: 650020, pinMetersY: 1500020 }],
    },
    afterStep2
  );
  assert.equal(mismatchPreflight.ok, false);
  assert.equal(mismatchPreflight.blockReason, "coord_mode_mismatch");

  const outOfBoundsPreflight = setupWizardLogic.checkBimsyncPreflight(
    {
      summary: { packageId: "p3", sourceModelName: "M", sourceHostApp: "Navisworks", coordinateMode: "Shared", issueCount: 1, imageCount: 0, beforeCount: 0, afterCount: 0, teamMemberCount: 0, tombstoneCount: 0 },
      issues: [{ id: "i1", displayId: "ISS-01", title: "Clash", status: "Open", priority: "High", assignee: "A", level: "Level 01", location: "", watchers: [], elementRefs: [], images: [], timeline: [], updatedAtUtc: "2026-12-02T00:00:00Z", pinMetersX: 12, pinMetersY: 15 }],
    },
    afterStep2
  );
  assert.equal(outOfBoundsPreflight.ok, false);
  assert.equal(outOfBoundsPreflight.blockReason, "out_of_bounds");
  assert.equal(outOfBoundsPreflight.matchPct, 0);

  const validPreflight = setupWizardLogic.checkBimsyncPreflight(
    {
      summary: { packageId: "p4", sourceModelName: "M", sourceHostApp: "Navisworks", coordinateMode: "Shared", issueCount: 1, imageCount: 1, beforeCount: 1, afterCount: 0, teamMemberCount: 2, tombstoneCount: 0 },
      issues: [{ id: "i1", displayId: "ISS-01", title: "Clash", status: "Open", priority: "High", assignee: "A", level: "Level 01", location: "", watchers: [], elementRefs: [], images: [], timeline: [], updatedAtUtc: "2026-12-02T00:00:00Z", pinMetersX: 650030, pinMetersY: 1500020 }],
    },
    afterStep2
  );
  assert.equal(validPreflight.ok, true);
  assert.equal(validPreflight.blockReason, null);
  assert.equal(validPreflight.matchPct, 100);

  // Synced issues -> unlocks Step 4; Launching unlocks workspace
  const afterStep3 = {
    ...afterStep2,
    lastSync: validPreflight,
    issues: [{ id: "i1" }],
  };
  g = setupWizardLogic.evaluateWizardGates(afterStep3);
  assert.equal(g.step3Pass, true);
  assert.equal(g.maxUnlockedStep, 4);
  assert.equal(g.isWorkspaceUnlocked, false);

  const afterLaunch = {
    ...afterStep3,
    setupState: { ...afterStep3.setupState, launched: true },
  };
  g = setupWizardLogic.evaluateWizardGates(afterLaunch);
  assert.equal(g.step4Pass, true);
  assert.equal(g.isWorkspaceUnlocked, true);
});

test("ifc-mesh-batcher merges same-material meshes, separates mirrored geometry, supports O(log N) face picking & hide/isolate", () => {
  const mkTri = (expId, tx, detSign = 1) => ({
    pos: new Float32Array([0, 0, 0, 1, 0, 0, 0, 1, 0]),
    norm: new Float32Array([0, 0, 1, 0, 0, 1, 0, 0, 1]),
    idxCopy: new Uint32Array([0, 1, 2]),
    matArr: [detSign, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, tx, 2, -100, 1],
    r: 0.5,
    g: 0.5,
    b: 0.5,
    opacity: 1,
    discipline: "ST",
    expId,
    revitTag: String(expId * 10),
    ifcTypeName: "IFCBEAM",
    elemName: `Beam-${expId}`,
  });

  const anchor = { x: 1000, y: 0, z: -100 };
  const batches = ifcMeshBatcher.batchIfcSubMeshes(
    [mkTri(101, 1005, 1), mkTri(102, 1015, 1), mkTri(103, 1025, -1)],
    anchor
  );

  // Two batches: FrontSide (101 + 102 merged) and DoubleSide (mirrored 103)
  assert.equal(batches.length, 2);
  const front = batches.find((b) => !b.doubleSided);
  const mirrored = batches.find((b) => b.doubleSided);
  assert.ok(front && mirrored);
  assert.equal(front.elementRanges.length, 2);
  assert.equal(front.indices.length, 6);
  // First vertex of beam 101 shifted by 1005 - 1000 = 5
  assert.ok(Math.abs(front.positions[0] - 5) < 1e-5);
  assert.ok(Math.abs(front.positions[2] - 0) < 1e-5);

  // O(log N) binary search picking by faceIndex
  const hit0 = ifcMeshBatcher.findElementRangeByFaceIndex(front.elementRanges, 0);
  const hit1 = ifcMeshBatcher.findElementRangeByFaceIndex(front.elementRanges, 1);
  assert.equal(hit0?.expressId, 101);
  assert.equal(hit1?.expressId, 102);

  // Hide filtering omits expressId 101
  const filtered = ifcMeshBatcher.buildFilteredIndices(front.indices, front.elementRanges, new Set([101]));
  assert.equal(filtered.length, 3);
  assert.deepEqual(Array.from(filtered), [3, 4, 5]);

  // Slice extraction isolates expressId 102
  const slice = ifcMeshBatcher.extractElementSliceIndices(front.indices, front.elementRanges, new Set([102]));
  assert.deepEqual(Array.from(slice), [3, 4, 5]);
  const overlay = ifcMeshBatcher.buildStandaloneOverlayArrays(front.positions, front.normals, slice);
  assert.equal(overlay.positions.length, 9);
});

test("extractIfcGridsAndStoreys honors IfcDirection.DirectionRatios and nested 3D placements matching web-ifc 3D column coordinates", async () => {
  const WebIFC = require("web-ifc");
  const api = new WebIFC.IfcAPI();
  await api.Init(undefined, true);
  const ifc = `ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('ViewDefinition [ReferenceView_V1.2]'),'2;1');
FILE_NAME('rotated-grid.ifc','2026-12-02T00:00:00',(''),(''),'Revit','Revit','');
FILE_SCHEMA(('IFC4'));
ENDSEC;
DATA;
#1=IFCPROJECT('0001',$,'RotProj',$,$,$,$,(#10),#15);
#10=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#11,$);
#11=IFCAXIS2PLACEMENT3D(#12,$,$);
#12=IFCCARTESIANPOINT((0.,0.,0.));
#15=IFCUNITASSIGNMENT((#16));
#16=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
#19=IFCDIRECTION((0.,1.,0.));
#18=IFCDIRECTION((0.,0.,1.));
#20=IFCSITE('0002',$,'SiteRot',$,$,#21,$,$,.ELEMENT.,$,$,$,$,$);
#21=IFCLOCALPLACEMENT($,#22);
#22=IFCAXIS2PLACEMENT3D(#23,#18,#19);
#23=IFCCARTESIANPOINT((650000000.,1500000000.,0.));
#25=IFCBUILDING('0003',$,'BldOff',$,$,#26,$,$,.ELEMENT.,$,$,$);
#26=IFCLOCALPLACEMENT(#21,#27);
#27=IFCAXIS2PLACEMENT3D(#28,$,$);
#28=IFCCARTESIANPOINT((10000.,20000.,0.));
#30=IFCCOLUMN('0004',$,'Col-A1',$,$,#31,#40,'C1',.COLUMN.);
#31=IFCLOCALPLACEMENT(#26,#32);
#32=IFCAXIS2PLACEMENT3D(#33,$,$);
#33=IFCCARTESIANPOINT((4000.,5000.,0.));
#40=IFCPRODUCTDEFINITIONSHAPE($,$,(#41));
#41=IFCSHAPEREPRESENTATION(#10,'Body','SweptSolid',(#42));
#42=IFCEXTRUDEDAREASOLID(#43,#44,#45,3000.);
#43=IFCRECTANGLEPROFILEDEF(.AREA.,$,#46,400.,400.);
#44=IFCAXIS2PLACEMENT3D(#12,$,$);
#45=IFCDIRECTION((0.,0.,1.));
#46=IFCAXIS2PLACEMENT2D(#47,$);
#47=IFCCARTESIANPOINT((0.,0.));
#60=IFCGRID('0005',$,'MainGrid',$,$,#26,$,(#61),(#65),$);
#61=IFCGRIDAXIS('A',#62,.T.);
#62=IFCPOLYLINE((#63,#64));
#63=IFCCARTESIANPOINT((4000.,0.));
#64=IFCCARTESIANPOINT((4000.,10000.));
#65=IFCGRIDAXIS('1',#66,.T.);
#66=IFCPOLYLINE((#67,#68));
#67=IFCCARTESIANPOINT((0.,5000.));
#68=IFCCARTESIANPOINT((10000.,5000.));
#70=IFCRELAGGREGATES('0006',$,$,$,#1,(#20));
#71=IFCRELAGGREGATES('0007',$,$,$,#20,(#25));
#72=IFCRELCONTAINEDINSPATIALSTRUCTURE('0008',$,$,$,(#30,#60),#25);
ENDSEC;
END-ISO-10303-21;`;

  const mid = api.OpenModel(new TextEncoder().encode(ifc), { COORDINATE_TO_ORIGIN: false });
  let colWorldBimXY = null;
  let gridRes = null;
  try {
    api.StreamAllMeshes(
      mid,
      (fm) => {
        const p = fm.geometries.get(0);
        const m = Array.from(p.flatTransformation);
        // web-ifc transforms IFC Z-Up to Three.js Y-Up: (X_three = X_bim, Z_three = -Y_bim)
        colWorldBimXY = { x: m[12], y: -m[14] };
      },
      true
    );
    gridRes = ifcGridPlan.extractIfcGridsAndStoreys(api, mid, {
      IFCGRID: WebIFC.IFCGRID,
      IFCBUILDINGSTOREY: WebIFC.IFCBUILDINGSTOREY,
      IFCSIUNIT: WebIFC.IFCSIUNIT,
    });
  } finally {
    api.CloseModel(mid);
    api.Dispose();
  }

  assert.ok(colWorldBimXY && gridRes);
  assert.equal(gridRes.gridAxes.length, 2);
  const axisA = gridRes.gridAxes.find((a) => a.tag === "A");
  const axis1 = gridRes.gridAxes.find((a) => a.tag === "1");
  assert.ok(axisA && axis1);

  // Axis A runs rotated +90deg -> horizontal in BIM Y: X varies [649990..650000], constant Y = 1500014
  assert.ok(Math.abs(axisA.p1.y - colWorldBimXY.y) < 1e-3);
  assert.ok(Math.abs(axisA.p2.y - colWorldBimXY.y) < 1e-3);
  // Axis 1 runs rotated +90deg -> vertical in BIM X: constant X = 649975, Y varies [1500010..1500020]
  assert.ok(Math.abs(axis1.p1.x - colWorldBimXY.x) < 1e-3);
  assert.ok(Math.abs(axis1.p2.x - colWorldBimXY.x) < 1e-3);
});

test("extractIfcGridsAndStoreys extracts IFC4 IfcIndexedPolyCurve grids (IfcCartesianPointList2D/3D with null and explicit Segments)", async () => {
  const WebIFC = require("web-ifc");
  const api = new WebIFC.IfcAPI();
  await api.Init(undefined, true);
  const ifc = `ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('ViewDefinition [ReferenceView_V1.2]'),'2;1');
FILE_NAME('PSC-B14-ST-ALL.ifc','2026-12-10T00:00:00',(''),(''),'Revit','Revit','');
FILE_SCHEMA(('IFC4'));
ENDSEC;
DATA;
#1=IFCPROJECT('0001',$,'IndexedGridProj',$,$,$,$,(#10),#15);
#10=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#11,$);
#11=IFCAXIS2PLACEMENT3D(#12,$,$);
#12=IFCCARTESIANPOINT((0.,0.,0.));
#15=IFCUNITASSIGNMENT((#16));
#16=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
#20=IFCLOCALPLACEMENT($,#21);
#21=IFCAXIS2PLACEMENT3D(#22,$,$);
#22=IFCCARTESIANPOINT((1000.,2000.,0.));
#30=IFCCARTESIANPOINTLIST2D(((63410.,-108225.28),(63410.,32336.74)));
#31=IFCINDEXEDPOLYCURVE(#30,$,.F.);
#32=IFCGRIDAXIS('12',#31,.T.);
#40=IFCCARTESIANPOINTLIST3D(((0.,5000.,0.),(20000.,5000.,0.),(80000.,5000.,0.)));
#41=IFCINDEXEDPOLYCURVE(#40,(IFCLINEINDEX((1,3))),.F.);
#42=IFCGRIDAXIS('A',#41,.T.);
#50=IFCGRID('2iJiUBsDu0Qf2qL7GBS$B8',$,'Default Grid',$,$,#20,$,(#32),(#42),$,$);
ENDSEC;
END-ISO-10303-21;`;

  const mid = api.OpenModel(new TextEncoder().encode(ifc), { COORDINATE_TO_ORIGIN: false });
  let gridRes = null;
  try {
    gridRes = ifcGridPlan.extractIfcGridsAndStoreys(api, mid, {
      IFCGRID: WebIFC.IFCGRID,
      IFCBUILDINGSTOREY: WebIFC.IFCBUILDINGSTOREY,
      IFCSIUNIT: WebIFC.IFCSIUNIT,
    });
  } finally {
    api.CloseModel(mid);
    api.Dispose();
  }

  assert.ok(gridRes);
  assert.equal(gridRes.unitScale, 0.001);
  assert.equal(gridRes.gridAxes.length, 2);
  const axis12 = gridRes.gridAxes.find((a) => a.tag === "12");
  const axisA = gridRes.gridAxes.find((a) => a.tag === "A");
  assert.ok(axis12 && axisA);

  // Axis 12: (63410 + 1000)mm = 64.41m, Y: -106.2253m .. 34.3367m
  assert.ok(Math.abs(axis12.p1.x - 64.41) < 1e-3);
  assert.ok(Math.abs(axis12.p1.y - -106.22528) < 1e-3);
  assert.ok(Math.abs(axis12.p2.y - 34.33674) < 1e-3);

  // Axis A: (0 + 1000)mm = 1m .. (80000 + 1000)mm = 81m, Y = 7m
  assert.ok(Math.abs(axisA.p1.x - 1) < 1e-3);
  assert.ok(Math.abs(axisA.p2.x - 81) < 1e-3);
  assert.ok(Math.abs(axisA.p1.y - 7) < 1e-3);
});

test("element-refs groups 15 refs by Revit model, deduplicates IDs, infers discipline badges, and formats Revit Select-by-ID string", () => {
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("02-ST_For Shop Drawing.rvt"), { badge: "ST", tone: "st" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("01-SN-FP_For Shop Drawing.rvt"), { badge: "SN-FP", tone: "mep" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_AR_Main.rvt"), { badge: "AR", tone: "ar" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_EE_Power.rvt"), { badge: "EE", tone: "mep" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_ME_Chiller.rvt"), { badge: "ME", tone: "mep" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_MEP_ME_R01.rvt"), { badge: "ME", tone: "mep" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_ME+EE_R01.rvt"), { badge: "ME-EE", tone: "mep" });
  assert.deepEqual(elementRefsHelper.inferModelDisciplineBadge("T5C_PROC_R01.rvt"), { badge: "PROC", tone: "default" });

  const refs = [
    { role: "Primary", model: "02-ST_For Shop Drawing INTEQC T5C ITG PET CARE_V26_detached.rvt", elementId: 4674399 },
    { role: "Secondary", model: "01-SN-FP_For Shop Drawing INTEQC T5C ITG PET CARE_V26.rvt", elementId: 12666624 },
    { role: "Secondary", model: "01-SN-FP_For Shop Drawing INTEQC T5C ITG PET CARE_V26.rvt", elementId: 13744679 },
    { role: "Secondary", model: "01-SN-FP_For Shop Drawing INTEQC T5C ITG PET CARE_V26.rvt", elementId: 13744679 }, // duplicate ignored
    { role: "Secondary", model: "01-SN-FP_For Shop Drawing INTEQC T5C ITG PET CARE_V26.rvt", elementId: 13747233 },
  ];

  const grouped = elementRefsHelper.groupElementRefsByModel(refs);
  assert.equal(grouped.length, 2);
  assert.equal(grouped[0].badge, "ST");
  assert.deepEqual(grouped[0].elementIds, [4674399]);
  assert.equal(grouped[1].badge, "SN-FP");
  assert.deepEqual(grouped[1].elementIds, [12666624, 13744679, 13747233]);

  assert.equal(
    elementRefsHelper.formatElementIdsForRevit([4674399, 12666624, 12666624, 13744679]),
    "4674399, 12666624, 13744679"
  );
});

test("issue-permissions allows Assignees all 5 statuses incl. Closed, limits Watchers, and detects overdue issues", () => {
  assert.deepEqual(issuePermissions.ALL_ISSUE_STATUSES, [
    "Open",
    "InProgress",
    "Pending",
    "InReview",
    "Closed",
  ]);

  const tokens = issuePermissions.buildUserIdentityTokens({
    displayName: "Somchai MEP",
    email: "somchai@bim.local",
    teamMembers: [
      { displayName: "Somchai MEP", email: "somchai@bim.local", role: "MEP Modeler", department: "MEP", disciplineCode: "MEP", isAdmin: false },
    ],
  });

  const myIssue = { assignee: "Somchai MEP", watchers: ["[ST]"], status: "InReview", dueDate: "2020-01-01" };
  const watchingIssue = { assignee: "Other Modeler", watchers: ["[MEP]"], status: "Open", dueDate: "2099-12-31" };
  const closedOverdue = { assignee: "Somchai MEP", watchers: [], status: "Closed", dueDate: "2020-01-01" };

  assert.equal(issuePermissions.resolveIssueParticipantRole(myIssue, tokens), "Assignee");
  assert.equal(issuePermissions.resolveIssueParticipantRole(watchingIssue, tokens), "Watcher");

  // Assignee can transition to any status incl. Closed; Read-Only blocks all edits
  assert.equal(issuePermissions.canChangeIssueStatusOnWeb({ issue: myIssue, isReadOnly: false, isAdmin: false, userTokens: tokens }), true);
  assert.equal(issuePermissions.canChangeIssueStatusOnWeb({ issue: myIssue, isReadOnly: true, isAdmin: false, userTokens: tokens }), false);

  // Watcher cannot change status unless Admin, but can attach After photo & comment
  assert.equal(issuePermissions.canChangeIssueStatusOnWeb({ issue: watchingIssue, isReadOnly: false, isAdmin: false, userTokens: tokens }), false);
  assert.equal(issuePermissions.canChangeIssueStatusOnWeb({ issue: watchingIssue, isReadOnly: false, isAdmin: true, userTokens: tokens }), true);
  assert.equal(issuePermissions.canAttachOrReplyOnWeb({ issue: watchingIssue, isReadOnly: false, isAdmin: false, userTokens: tokens }), true);
  assert.equal(issuePermissions.canAttachOrReplyOnWeb({ issue: watchingIssue, isReadOnly: true, isAdmin: false, userTokens: tokens }), false);

  assert.equal(issuePermissions.isIssueOverdue(myIssue, "2026-12-03T00:00:00Z"), true);
  assert.equal(issuePermissions.isIssueOverdue(watchingIssue, "2026-12-03T00:00:00Z"), false);
  assert.equal(issuePermissions.isIssueOverdue(closedOverdue, "2026-12-03T00:00:00Z"), false);
});

test("cloud-sync-shared builds/parses bimcloud://v1 codes and rejects malformed inputs", () => {
  const code = cloudSyncShared.buildConnectionCode({
    apiBaseUrl: "https://portal.example.com/api/cloud-sync/",
    projectId: "prj-01",
    buildingId: "bld-a",
    token: "bimsync_live_abc123",
  });
  assert.ok(code.startsWith("bimcloud://v1?"));
  const parsed = cloudSyncShared.parseConnectionCode(code);
  assert.deepEqual(parsed, {
    apiBaseUrl: "https://portal.example.com",
    projectId: "prj-01",
    buildingId: "bld-a",
    token: "bimsync_live_abc123",
  });

  assert.equal(cloudSyncShared.parseConnectionCode("bimcloud://v1?project=p1"), null);
  assert.equal(cloudSyncShared.parseConnectionCode("ftp://bad-host?project=p1&building=b1&token=t1&url=ftp://x"), null);
});

test("cloud-sync-store creates tokens, relays Navisworks <-> Web packages, and blocks revoked tokens", async () => {
  const tempDir = fs.mkdtempSync(path.join(fs.realpathSync(process.env.TEMP || "/tmp"), "cloudsync-test-"));
  try {
    const created = await cloudSyncStore.createPairingToken(
      { projectId: "prj-1", buildingId: "bld-1", label: "Coord PC", createdBy: "Ball", originUrl: "http://localhost:3000" },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(created.mode, "local_dev");
    assert.ok(created.rawToken.startsWith("bimsync_live_"));
    assert.ok(created.connectionCode.includes("prj-1"));

    const verified = await cloudSyncStore.verifyPairingToken(created.rawToken, "prj-1", "bld-1", { devDir: tempDir, forceLocal: true });
    assert.ok(verified && verified.token.id === created.token.id);

    // Push from Navisworks -> Pull by Web
    const pushNw = await cloudSyncStore.pushCloudSyncPackage(
      {
        rawToken: created.rawToken,
        projectId: "prj-1",
        buildingId: "bld-1",
        sourceClient: "navisworks",
        actor: "Ball",
        issueCount: 1,
        packageId: "pkg-nw-1",
        packageBase64: Buffer.from("dummy-nw-zip").toString("base64"),
      },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(pushNw.ok, true);

    const webPull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-1", buildingId: "bld-1", excludeClient: "web" },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(webPull.packages.length, 1);
    assert.equal(webPull.packages[0].packageId, "pkg-nw-1");

    // Push from Web -> Pull by Navisworks (excludes web echo? No, excludeClient="navisworks" keeps only web packages!)
    const pushWeb = await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-1",
        buildingId: "bld-1",
        sourceClient: "web",
        actor: "Somchai",
        issueCount: 1,
        packageId: "pkg-web-1",
        packageBase64: Buffer.from("dummy-web-zip").toString("base64"),
      },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(pushWeb.ok, true);

    const nwPull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-1", buildingId: "bld-1", excludeClient: "navisworks" },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(nwPull.packages.length, 1);
    assert.equal(nwPull.packages[0].packageId, "pkg-web-1");

    // Revoke rejects subsequent Navisworks push
    await cloudSyncStore.revokePairingToken(created.token.id, { devDir: tempDir, forceLocal: true });
    const rejected = await cloudSyncStore.pushCloudSyncPackage(
      {
        rawToken: created.rawToken,
        projectId: "prj-1",
        buildingId: "bld-1",
        sourceClient: "navisworks",
        packageBase64: Buffer.from("x").toString("base64"),
      },
      { devDir: tempDir, forceLocal: true }
    );
    assert.equal(rejected.ok, false);
    assert.equal(rejected.status, 401);
  } finally {
    fs.rmSync(tempDir, { recursive: true, force: true });
  }
});

test("bimsync-exporter emits C#-compatible version=\"1.0\" XML with deterministic UUIDs and parses back", async () => {
  const bytes = await bimsyncExporter.exportBimsyncArchive(
    [
      {
        id: "demo-iss-1",
        displayId: "ISSUE-001",
        title: "Pipe Clash",
        description: "Check duct",
        status: "InReview",
        priority: "High",
        assignee: "Somchai",
        watchers: ["[MEP]"],
        level: "L2",
        location: "Zone A",
        rootCause: "Coordination",
        isPublished: true,
        coordinateMode: "Shared",
        pinMetersX: 10.5,
        pinMetersY: 20.25,
        pinMetersZ: 3.1,
        elementRefs: [{ role: "Primary", model: "MEP.rvt", elementId: 123456 }],
        images: [
          {
            id: "after-1",
            imageRole: "After",
            displayOrder: 0,
            createdAtUtc: "2026-12-03T00:00:00Z",
            dataUrl: "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
          },
        ],
        timeline: [
          {
            id: "cmt-1",
            kind: "CommentAdded",
            category: "COMMENT",
            actor: "Somchai",
            occurredAtUtc: "2026-12-03T00:05:00Z",
            commentBody: "Fixed clearance",
          },
        ],
        createdBy: "Coordinator",
        updatedBy: "Somchai",
        updatedAtUtc: "2026-12-03T00:06:00Z",
      },
    ],
    { packageId: "web-123", sourceModelName: "TowerA", sourceHostApp: "BIMUnifiedWebPortal" }
  );

  const zip = await JSZip.loadAsync(bytes);
  const xml = await zip.file("sync-manifest.xml").async("string");
  assert.ok(xml.includes('version="1.0"'));
  assert.match(xml, /<PackageId>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}<\/PackageId>/);
  assert.match(xml, /<Issue id="[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}" displayId="ISSUE-001">/);

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], true);
  assert.equal(parsed.issues.length, 1);
  assert.equal(parsed.issues[0].status, "InReview");
  assert.equal(parsed.issues[0].images.length, 1);
  assert.equal(parsed.issues[0].images[0].imageRole, "After");
});

test("issue-permissions handles @Mention detection, @email false-positive guard, query extraction, and sorting", () => {
  assert.equal(issuePermissions.extractMentionQuery("Hello @Som"), "Som");
  assert.equal(issuePermissions.extractMentionQuery("user@domain.com"), null);
  assert.equal(issuePermissions.extractMentionQuery("Check @"), "");

  const tokens = ["Somchai MEP", "somchai", "MEP"];
  assert.equal(issuePermissions.detectMentionMatch("Please check @Somchai MEP ASAP", tokens), true);
  assert.equal(issuePermissions.detectMentionMatch("Email somchai@bim.local for detail", tokens), false);

  const sample = [
    { id: "1", displayId: "ISSUE-030", priority: "Low", dueDate: "2026-12-20", updatedAtUtc: "2026-12-01T10:00:00Z" },
    { id: "2", displayId: "ISSUE-002", priority: "Critical", dueDate: "2026-12-10", updatedAtUtc: "2026-12-02T10:00:00Z" },
    { id: "3", displayId: "ISSUE-001", priority: "High", dueDate: "2026-12-05", updatedAtUtc: "2026-12-03T09:00:00Z" },
    { id: "4", displayId: "ISSUE-10", priority: "Low", dueDate: "2026-12-25", updatedAtUtc: "2026-12-01T08:00:00Z" },
  ];
  assert.deepEqual(issuePermissions.sortIssues(sample, "issueNo").map((x) => x.displayId), [
    "ISSUE-001",
    "ISSUE-002",
    "ISSUE-10",
    "ISSUE-030",
  ]);
  assert.deepEqual(issuePermissions.sortIssues(sample, "due").map((x) => x.id), ["3", "2", "1", "4"]);
  assert.deepEqual(issuePermissions.sortIssues(sample, "priority").map((x) => x.id), ["2", "3", "1", "4"]);
  assert.deepEqual(issuePermissions.sortIssues(sample, "updated").map((x) => x.id), ["3", "2", "1", "4"]);
});

test("issue-sort defaults to Issue No. descending and toggles asc/desc for every mode", () => {
  const mk = (id, displayId, extra = {}) => ({
    id,
    displayId,
    title: `Issue ${displayId}`,
    description: "",
    status: "Open",
    priority: "Normal",
    assignee: "",
    watchers: [],
    level: "",
    location: "",
    rootCause: "",
    isPublished: false,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "",
    updatedBy: "",
    updatedAtUtc: "2026-12-01T00:00:00Z",
    ...extra,
  });

  const sample = [
    mk("1", "#BIM-002", { priority: "Low", dueDate: "2026-12-20", updatedAtUtc: "2026-12-01T10:00:00Z" }),
    mk("2", "#BIM-006", { priority: "Critical", dueDate: "2026-12-10", updatedAtUtc: "2026-12-03T10:00:00Z" }),
    mk("3", "#BIM-003", { priority: "High", updatedAtUtc: "2026-12-02T09:00:00Z" }),
    mk("4", "#BIM-010", { priority: "Low", dueDate: "2026-12-25" }),
  ];
  const ids = (state) => issueSort.sortIssuesDirectional(sample, state).map((x) => x.id);

  // Default = Issue No. descending: highest number on top (numeric, not lexicographic).
  assert.deepEqual(issueSort.DEFAULT_ISSUE_SORT, { mode: "issueNo", dir: "desc" });
  assert.deepEqual(ids(issueSort.DEFAULT_ISSUE_SORT), ["4", "2", "3", "1"]);

  // Every mode supports both directions.
  assert.deepEqual(ids({ mode: "issueNo", dir: "asc" }), ["1", "3", "2", "4"]);
  assert.deepEqual(ids({ mode: "updated", dir: "asc" }), ["4", "1", "3", "2"]);
  assert.deepEqual(ids({ mode: "updated", dir: "desc" }), ["2", "3", "1", "4"]);
  assert.deepEqual(ids({ mode: "due", dir: "asc" }), ["2", "1", "4", "3"]);
  // Blank due date stays at the bottom in both directions.
  assert.deepEqual(ids({ mode: "due", dir: "desc" }), ["4", "1", "2", "3"]);
  assert.deepEqual(ids({ mode: "priority", dir: "asc" }), ["1", "4", "3", "2"]);
  // Descending never flips equal rows (Low/Low keeps natural issue-no order).
  assert.deepEqual(ids({ mode: "priority", dir: "desc" }), ["2", "3", "1", "4"]);

  // Toggle + mode-switch helpers.
  assert.deepEqual(issueSort.toggleIssueSort({ mode: "issueNo", dir: "desc" }), { mode: "issueNo", dir: "asc" });
  assert.deepEqual(issueSort.toggleIssueSort({ mode: "due", dir: "asc" }), { mode: "due", dir: "desc" });
  assert.deepEqual(issueSort.changeIssueSortMode({ mode: "issueNo", dir: "asc" }, "due"), { mode: "due", dir: "asc" });
  assert.deepEqual(issueSort.changeIssueSortMode({ mode: "priority", dir: "asc" }, "updated"), { mode: "updated", dir: "desc" });
  assert.deepEqual(issueSort.changeIssueSortMode({ mode: "due", dir: "desc" }, "due"), { mode: "due", dir: "desc" });
  assert.deepEqual(issueSort.ISSUE_SORT_MODES, ["issueNo", "updated", "due", "priority"]);

  // Value helpers.
  assert.equal(issueSort.issuePriorityRank("Critical"), 4);
  assert.equal(issueSort.issuePriorityRank("Low"), 1);
  assert.equal(issueSort.issuePriorityRank("bogus"), 0);
  assert.equal(issueSort.issueDueDateValue({ dueDate: " 2026-12-25T00:00:00Z " }), "2026-12-25");
  assert.equal(issueSort.issueDueDateValue({}), "");
  assert.equal(issueSort.issueDueDateValue({ dueDate: "25/12/2026" }), "");
  assert.equal(issueSort.compareIssueNoText("ISSUE-2", "ISSUE-10") < 0, true);

  // Bilingual labels used by the select + direction button.
  assert.equal(issueSort.issueSortModeLabel("due", false), "Due Date");
  assert.equal(issueSort.issueSortModeLabel("due", true), "กำหนดส่ง");
  assert.equal(issueSort.issueSortDirLabel("desc", true), "มาก → น้อย");
  assert.equal(issueSort.issueSortDirLabel("asc", false), "Low → High");

  // No mutation + edge cases.
  const originalOrder = sample.map((x) => x.id);
  const sorted = issueSort.sortIssuesDirectional(sample, { mode: "due", dir: "desc" });
  assert.notEqual(sorted, sample);
  assert.deepEqual(sample.map((x) => x.id), originalOrder);
  assert.deepEqual(issueSort.sortIssuesDirectional([], issueSort.DEFAULT_ISSUE_SORT), []);
  assert.deepEqual(
    issueSort.sortIssuesDirectional([sample[0]], issueSort.DEFAULT_ISSUE_SORT).map((x) => x.id),
    ["1"],
  );

  // The print/report ordering in issue-permissions stays ascending (frozen legacy behaviour).
  assert.deepEqual(issuePermissions.sortIssues(sample, "issueNo").map((x) => x.displayId), [
    "#BIM-002",
    "#BIM-003",
    "#BIM-006",
    "#BIM-010",
  ]);
});

test("issue-status-filter multi-select normalises, toggles, and matches statuses", () => {
  const f = issueStatusFilter;

  // Canonical workflow order is the single source of truth for the UI chips.
  assert.deepEqual(f.ISSUE_STATUS_ORDER, ["Open", "InProgress", "Pending", "InReview", "Closed"]);

  // Empty selection = every status (no filter), unknown legacy cells pass through too.
  assert.deepEqual(f.normalizeStatusFilters([]), []);
  assert.deepEqual(f.normalizeStatusFilters(null), []);
  assert.deepEqual(f.normalizeStatusFilters(undefined), []);
  assert.equal(f.matchesStatusFilter([], "Closed"), true);
  assert.equal(f.matchesStatusFilter([], "In Review"), true);

  // Toggle accumulates in canonical order, never in click order.
  let selection = f.toggleStatusFilter([], "Closed");
  assert.deepEqual(selection, ["Closed"]);
  selection = f.toggleStatusFilter(selection, "Open");
  assert.deepEqual(selection, ["Open", "Closed"]);
  selection = f.toggleStatusFilter(selection, "Pending");
  assert.deepEqual(selection, ["Open", "Pending", "Closed"]);

  // Duplicates + unknown / legacy labels are dropped instead of leaking into state.
  assert.deepEqual(
    f.normalizeStatusFilters(["Closed", "Open", "Open", "Hold", "In Review"]),
    ["Open", "Closed"],
  );

  // Toggling off, and removing the last status falls back to "all".
  assert.deepEqual(f.toggleStatusFilter(selection, "Open"), ["Pending", "Closed"]);
  assert.deepEqual(f.toggleStatusFilter(["Closed"], "Closed"), []);
  assert.deepEqual(f.toggleStatusFilter([], "Open"), ["Open"]);

  // Provider filter: only the selected statuses survive.
  const selected = ["Open", "InReview"];
  assert.equal(f.matchesStatusFilter(selected, "Open"), true);
  assert.equal(f.matchesStatusFilter(selected, "InReview"), true);
  assert.equal(f.matchesStatusFilter(selected, "InProgress"), false);
  assert.equal(f.matchesStatusFilter(selected, "Closed"), false);

  // Counts + bilingual summary used by the segment badge and aria/tooltips.
  assert.equal(f.statusFilterSelectedCount(selected), 2);
  assert.equal(f.statusFilterSelectedCount([]), 0);
  assert.equal(f.statusFilterSelectedCount(["Open", "Open"]), 1);
  assert.equal(f.statusFilterSummary([], "th"), "ทุกสถานะ");
  assert.equal(f.statusFilterSummary([], "en"), "All statuses");
  assert.equal(f.statusFilterSummary(["Pending", "Open"], "en"), "Open · Pending");
  assert.equal(f.statusFilterSummary(["Pending", "Open"], "th"), "Open · Pending");

  // Order-insensitive equality helper.
  assert.equal(f.statusFiltersEqual(["Closed", "Open"], ["Open", "Closed"]), true);
  assert.equal(f.statusFiltersEqual([], []), true);
  assert.equal(f.statusFiltersEqual(["Open"], []), false);
  assert.equal(f.statusFiltersEqual(["Open"], ["Open", "Closed"]), false);

  // Never mutates the caller's array (React state stays immutable).
  const original = ["Pending"];
  const next = f.toggleStatusFilter(original, "Closed");
  assert.deepEqual(original, ["Pending"]);
  assert.deepEqual(next, ["Pending", "Closed"]);
  assert.notEqual(next, original);
});

test("bimsync-exporter and parser round-trip CameraPose, Attachments, and DeletedImages tombstones", async () => {
  const bytes = await bimsyncExporter.exportBimsyncArchive(
    [
      {
        id: "iss-cam-att",
        displayId: "ISSUE-007",
        title: "Beam Penetration",
        description: "",
        status: "Open",
        priority: "High",
        assignee: "Somchai",
        watchers: [],
        level: "L02",
        location: "Grid A-1",
        rootCause: "Design Conflict",
        isPublished: true,
        coordinateMode: "Shared",
        pinMetersX: 12,
        pinMetersY: 8,
        pinMetersZ: 3,
        cameraPose: {
          isPerspective: true,
          fov: 45,
          posX: 15,
          posY: 10,
          posZ: 4,
          dirX: -0.7,
          dirY: -0.7,
          dirZ: 0,
          upX: 0,
          upY: 0,
          upZ: 1,
        },
        attachments: [
          {
            id: "att-1",
            fileName: "ShopDWG_R01.pdf",
            fileSizeBytes: 5,
            createdAtUtc: "2026-12-03T00:00:00Z",
            mimeType: "application/pdf",
            dataUrl: "data:application/pdf;base64,SGVsbG8=",
          },
        ],
        deletedImageIds: ["old-img-99"],
        elementRefs: [],
        images: [],
        timeline: [],
        createdBy: "Coord",
        updatedBy: "Coord",
        updatedAtUtc: "2026-12-03T01:00:00Z",
      },
    ],
    { packageId: "web-cam-att" }
  );

  const zip = await JSZip.loadAsync(bytes);
  const xml = await zip.file("sync-manifest.xml").async("string");
  assert.ok(xml.includes("<DeletedImages>"));
  assert.ok(xml.includes('name="ShopDWG_R01.pdf"'));
  const attMatch = xml.match(/<Attachment[^>]+path="([^"]+)"[^>]+size="(\d+)"/);
  assert.ok(attMatch, "Attachment tag has path and size");
  assert.match(attMatch[1], /^files\/[0-9a-f-]{36}\/[0-9a-f-]{36}\.pdf$/);
  assert.equal(attMatch[2], "5");
  assert.ok(zip.file(attMatch[1]), "Canonical attachment entry exists in ZIP");

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], true);
  assert.equal(parsed.issues.length, 1);
  assert.ok(parsed.issues[0].cameraPose);
  assert.equal(parsed.issues[0].cameraPose.posX, 15);
  assert.equal(parsed.issues[0].attachments?.length, 1);
  assert.equal(parsed.issues[0].attachments[0].fileName, "ShopDWG_R01.pdf");
  assert.ok(parsed.issues[0].attachments[0].dataUrl?.startsWith("data:application/pdf;base64,"));
});

test("element-refs classifies Primary/SideA/ClashA (Red) vs Secondary/SideB/ClashB (Green) without duplicate overlap", () => {
  assert.equal(elementRefsHelper.classifyElementRefSide("Primary"), "sideA");
  assert.equal(elementRefsHelper.classifyElementRefSide("Side A"), "sideA");
  assert.equal(elementRefsHelper.classifyElementRefSide("ClashA"), "sideA");
  assert.equal(elementRefsHelper.classifyElementRefSide("Secondary"), "sideB");
  assert.equal(elementRefsHelper.classifyElementRefSide("Side B"), "sideB");
  assert.equal(elementRefsHelper.classifyElementRefSide("ClashB"), "sideB");
  assert.equal(elementRefsHelper.classifyElementRefSide("Clash B"), "sideB");

  const split = elementRefsHelper.splitIssueRefIdsBySide([
    { role: "Primary", model: "ST.rvt", elementId: 1001 },
    { role: "Secondary", model: "MEP.rvt", elementId: 2001 },
    { role: "Secondary", model: "MEP.rvt", elementId: 1001 }, // Side A takes precedence if duplicated
  ]);

  assert.deepEqual(Array.from(split.sideAIds), ["1001"]);
  assert.deepEqual(Array.from(split.sideBIds), ["2001"]);
  assert.deepEqual(Array.from(split.allIds), ["1001", "2001"]);

  // Navisworks ClashA / ClashB split
  const navisSplit = elementRefsHelper.splitIssueRefIdsBySide([
    { role: "ClashA", model: "02-ST_For Shop Drawing INTEQ.rvt", elementId: 3571902 },
    { role: "ClashB", model: "01-EE_For Shop Drawing INTEQ.rvt", elementId: 4120001 },
  ]);
  assert.deepEqual(Array.from(navisSplit.sideAIds), ["3571902"]);
  assert.deepEqual(Array.from(navisSplit.sideBIds), ["4120001"]);

  // Multi-model fallback when all refs have role="Primary"
  const multiModelFallback = elementRefsHelper.splitIssueRefIdsBySide([
    { role: "Primary", model: "02-ST.rvt", elementId: 111 },
    { role: "Primary", model: "01-EE.rvt", elementId: 222 },
  ]);
  assert.deepEqual(Array.from(multiModelFallback.sideAIds), ["111"]);
  assert.deepEqual(Array.from(multiModelFallback.sideBIds), ["222"]);

  // Single-model Primary refs remain together on Side A
  const singleModelPrimary = elementRefsHelper.splitIssueRefIdsBySide([
    { role: "Primary", model: "02-ST.rvt", elementId: 111 },
    { role: "Primary", model: "02-ST.rvt", elementId: 333 },
  ]);
  assert.deepEqual(Array.from(singleModelPrimary.sideAIds), ["111", "333"]);
  assert.deepEqual(Array.from(singleModelPrimary.sideBIds), []);
});

test("status-theme defines all 5 IssueStatus & 4 IssuePriority entries and resolves legacy badges", () => {
  const statuses = ["Open", "InProgress", "Pending", "InReview", "Closed"];
  for (const st of statuses) {
    const entry = statusThemeHelper.ISSUE_STATUS_THEME[st];
    assert.ok(entry, `Missing ISSUE_STATUS_THEME entry for ${st}`);
    assert.ok(entry.dotClass.length > 0);
    assert.ok(entry.badgeClass.length > 0);
    assert.ok(entry.pillActiveClass.length > 0);
    assert.ok(entry.actionActiveClass.length > 0);
    assert.ok(entry.actionHoverClass.length > 0);
    assert.equal(statusThemeHelper.getStatusBadgeClass(st), entry.badgeClass);
  }

  for (const pr of ["Critical", "High", "Normal", "Low"]) {
    assert.ok(statusThemeHelper.ISSUE_PRIORITY_THEME[pr]?.badgeClass);
  }

  assert.equal(
    statusThemeHelper.getStatusBadgeClass("In Review"),
    statusThemeHelper.ISSUE_STATUS_THEME.InReview.badgeClass
  );
  assert.equal(
    statusThemeHelper.getStatusBadgeClass("Cleared"),
    statusThemeHelper.ISSUE_STATUS_THEME.Closed.badgeClass
  );
  assert.ok(statusThemeHelper.getStatusBadgeClass("Unknown").includes("bg-bim-neutralSoft"));
});

test("issue-permissions resolves ?issue= deep-link by displayId or id and formats deep-link URLs cleanly", () => {
  const sampleIssues = [
    { id: "uuid-101", displayId: "ISS-0001" },
    { id: "uuid-102", displayId: "ISS-0010" },
  ];

  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, "iss-0001"), "uuid-101");
  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, "  ISS-0010 "), "uuid-102");
  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, "uuid-102"), "uuid-102");
  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, "ISS-9999"), null);
  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, "   "), null);
  assert.equal(issuePermissions.resolveIssueIdFromQuery(sampleIssues, null), null);

  const fullUrl = issuePermissions.buildIssueDeepLinkUrl("https://bim.example.com", "/workspace", {
    projectId: "proj-1",
    buildingId: "bld-5c",
    issueKey: "ISS-0010",
  });
  assert.equal(fullUrl, "https://bim.example.com/projects/proj-1/buildings/bld-5c/3d?issue=ISS-0010");
  assert.equal(issuePermissions.buildIssueDeepLinkUrl("https://bim.example.com", "/", {
    projectId: "p", buildingId: "b", issueKey: "I", mode: "view", token: "scope+token",
  }), "https://bim.example.com/projects/p/buildings/b/3d?issue=I&mode=view&token=scope%2Btoken");

  const minimalUrl = issuePermissions.buildIssueDeepLinkUrl("http://localhost:3000", "/", {
    issueKey: "ISS-0001",
  });
  assert.equal(minimalUrl, "http://localhost:3000/?tab=view3d&issue=ISS-0001");

  assert.equal(elementRefsHelper.formatElementIdsForRevit([123, 456, 123, NaN]), "123, 456");
});

test("portal URLs map legacy views and preserve guest and issue context", () => {
  const { buildProjectUrl, buildBuildingTabUrl, resolveLegacyRootRedirect } = portalRoutes;
  assert.equal(buildProjectUrl("A/B", { mode: "view", token: "a&b" }), "/projects/A%2FB?mode=view&token=a%26b");
  assert.equal(buildBuildingTabUrl("p", "b", "report", { issue: "ISS 1", mode: "view", token: "t" }), "/projects/p/buildings/b/report?issue=ISS+1&mode=view&token=t");
  assert.equal(resolveLegacyRootRedirect({}), "/projects");
  assert.equal(resolveLegacyRootRedirect({ project: ["p", "other"] }), "/projects/p");
  assert.equal(resolveLegacyRootRedirect(new URLSearchParams("project=p&mode=view&token=t")), "/projects/p?mode=view&token=t");
  for (const [tab, expected] of Object.entries({ report: "report", sync: "sync", plan2d: "3d", schedule: "3d", setup: "settings", view3d: "3d" })) {
    assert.equal(resolveLegacyRootRedirect({ project: "p", building: "b", tab, issue: "I" }), `/projects/p/buildings/b/${expected}?issue=I`);
  }
  assert.equal(resolveLegacyRootRedirect({ project: "..", building: "b" }), "/projects");
});

test("portal return paths reject external and encoded separator redirects", () => {
  for (const target of ["//evil.test", "https://evil.test", "/\\evil.test", "/%5cevil.test", "/%252fevil.test", "/\tevil.test"]) {
    assert.equal(portalRoutes.sanitizeReturnPath(target, "/projects"), "/projects", target);
  }
  assert.equal(portalRoutes.sanitizeReturnPath("/projects/p?mode=view&token=%252f"), "/projects/p?mode=view&token=%252f");
  assert.equal(portalRoutes.sanitizeReturnPath(null, "//evil.test"), "/");
});

test("building route gates prioritize setup and restrict unlocked admin tabs", () => {
  const { resolveBuildingRouteTab } = portalRoutes;
  assert.equal(resolveBuildingRouteTab("report", false, false), "settings");
  assert.equal(resolveBuildingRouteTab("3d", false, true), "settings");
  assert.equal(resolveBuildingRouteTab(null, true, true), "3d");
  assert.equal(resolveBuildingRouteTab("settings", true, false), "3d");
  assert.equal(resolveBuildingRouteTab("sync", true, false), "3d");
  assert.equal(resolveBuildingRouteTab("report", true, false), "report");
  assert.equal(resolveBuildingRouteTab("sync", true, true), "sync");
});

test("r2-storage normalizes endpoint/accountId, builds safe keys, and signs deterministic AWS SigV4 presigned URLs", () => {
  assert.equal(
    r2Storage.normalizeR2AccountId("https://052fecff7b5a5f012efbe6501f1f170a.r2.cloudflarestorage.com/"),
    "052fecff7b5a5f012efbe6501f1f170a"
  );
  assert.equal(r2Storage.normalizeR2AccountId("abc123"), "abc123");

  assert.equal(
    r2Storage.buildBimsyncR2Key("prj 01", "../bld-5c", "pkg-1"),
    "bimsync-packages/prj_01/bld-5c/pkg-1.bimsync"
  );
  assert.equal(
    r2Storage.buildModelR2Key("prj-1", "bld-5c", "ITG-T5C-MEP (V2).ifc"),
    "models/prj-1/bld-5c/ITG-T5C-MEP_V2_.ifc"
  );

  const testCfg = {
    accountId: "052fecff7b5a5f012efbe6501f1f170a",
    accessKeyId: "test-access-key",
    secretAccessKey: "test-secret-key",
    bucketName: "bim-issue-manager-files",
  };
  const fixedDate = new Date("2026-12-03T08:00:00.000Z");
  const putUrl = r2Storage.createR2PresignedUrl({
    method: "PUT",
    key: "bimsync-packages/prj-1/bld-5c/pkg-1.bimsync",
    expiresInSeconds: 900,
    config: testCfg,
    nowDate: fixedDate,
  });
  assert.ok(putUrl && putUrl.startsWith("https://052fecff7b5a5f012efbe6501f1f170a.r2.cloudflarestorage.com/bim-issue-manager-files/bimsync-packages/prj-1/bld-5c/pkg-1.bimsync?"));
  const parsedUrl = new URL(putUrl);
  assert.equal(parsedUrl.searchParams.get("X-Amz-Algorithm"), "AWS4-HMAC-SHA256");
  assert.equal(parsedUrl.searchParams.get("X-Amz-Date"), "20261203T080000Z");
  assert.equal(parsedUrl.searchParams.get("X-Amz-Expires"), "900");
  assert.equal(parsedUrl.searchParams.get("X-Amz-SignedHeaders"), "host");
  assert.equal(parsedUrl.searchParams.get("X-Amz-Credential"), "test-access-key/20261203/auto/s3/aws4_request");
  assert.match(parsedUrl.searchParams.get("X-Amz-Signature") || "", /^[0-9a-f]{64}$/);

  const headUrl = r2Storage.createR2PresignedUrl({
    method: "HEAD",
    key: "",
    expiresInSeconds: 120,
    config: testCfg,
    nowDate: fixedDate,
  });
  assert.ok(headUrl && new URL(headUrl).pathname === "/bim-issue-manager-files");
});

test("cloud-sync-store and cloud-models-store support R2 storageProvider pointers and daily IFC version replacement", async () => {
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-r2-sync-"));
  try {
    const pushRes = await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        sourceClient: "web",
        packageId: "pkg-r2-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-t5c/bld-t5c/pkg-r2-1.bimsync",
        byteSize: 11250000,
        issueCount: 30,
      },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(pushRes.ok, true);
    assert.equal(pushRes.storageProvider, "r2");

    const pullForNavis = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-t5c", buildingId: "bld-t5c", excludeClient: "navisworks" },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(pullForNavis.packages.length, 1);
    assert.equal(pullForNavis.packages[0].storageProvider, "r2");
    assert.equal(pullForNavis.packages[0].storageKey, "bimsync-packages/prj-t5c/bld-t5c/pkg-r2-1.bimsync");
    assert.equal(pullForNavis.packages[0].packageBase64, "");
    assert.equal(pullForNavis.packages[0].byteSize, 11250000);

    // Daily IFC upload #1 then #2 with same fileName replaces hash cleanly without duplicate slot
    await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        fileName: "T5C-MEP.ifc",
        storageKey: "models/prj-t5c/bld-t5c/T5C-MEP.ifc",
        fileHash: "hash-day-1",
        sizeBytes: 42000000,
        versionTag: "2026-12-03",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        fileName: "T5C-MEP.ifc",
        storageKey: "models/prj-t5c/bld-t5c/T5C-MEP.ifc",
        fileHash: "hash-day-2",
        sizeBytes: 42500000,
        versionTag: "2026-12-04",
      },
      { devDir: tmpDir, forceLocal: true }
    );

    const listed = await cloudModelsStore.listCloudBuildingModels("prj-t5c", "bld-t5c", {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(listed.models.length, 1);
    assert.equal(listed.models[0].fileHash, "hash-day-2");
    assert.equal(listed.models[0].versionTag, "2026-12-04");

    const deact = await cloudModelsStore.deactivateCloudBuildingModel(listed.models[0].id, {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(deact.ok, true);
    const afterDeact = await cloudModelsStore.listCloudBuildingModels("prj-t5c", "bld-t5c", {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(afterDeact.models.length, 0);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("r2-storage key validation and HMAC upload receipts prevent cross-project key spoofing and expiry bypass", () => {
  assert.equal(
    r2Storage.isValidBimsyncR2Key("bimsync-packages/prj-1/bld-1/pkg-abc.bimsync", "prj-1", "bld-1"),
    true
  );
  assert.equal(
    r2Storage.isValidBimsyncR2Key("bimsync-packages/prj-OTHER/bld-1/pkg-abc.bimsync", "prj-1", "bld-1"),
    false
  );
  assert.equal(
    r2Storage.isValidBimsyncR2Key("bimsync-packages/prj-1/bld-1/sub/pkg-abc.bimsync", "prj-1", "bld-1"),
    false
  );
  assert.equal(
    r2Storage.isValidModelR2Key("models/prj-1/bld-1/T5C-MEP.ifc", "prj-1", "bld-1", "T5C-MEP.ifc"),
    true
  );
  assert.equal(
    r2Storage.isValidModelR2Key("models/prj-OTHER/bld-1/T5C-MEP.ifc", "prj-1", "bld-1", "T5C-MEP.ifc"),
    false
  );

  const nowMs = 1_796_290_000_000;
  const receipt = r2Storage.signUploadReceipt(
    {
      scope: "model",
      projectId: "prj-1",
      buildingId: "bld-1",
      storageKey: "models/prj-1/bld-1/T5C-MEP.ifc",
      fileName: "T5C-MEP.ifc",
      expUtcMs: nowMs + 60_000,
    },
    "unit-test-secret"
  );

  assert.equal(
    r2Storage.verifyUploadReceipt(
      receipt,
      {
        scope: "model",
        projectId: "prj-1",
        buildingId: "bld-1",
        storageKey: "models/prj-1/bld-1/T5C-MEP.ifc",
        fileName: "T5C-MEP.ifc",
      },
      "unit-test-secret",
      nowMs + 1000
    ),
    true
  );
  // Wrong project / expired receipt must fail
  assert.equal(
    r2Storage.verifyUploadReceipt(
      receipt,
      {
        scope: "model",
        projectId: "prj-2",
        buildingId: "bld-1",
        storageKey: "models/prj-1/bld-1/T5C-MEP.ifc",
        fileName: "T5C-MEP.ifc",
      },
      "unit-test-secret",
      nowMs + 1000
    ),
    false
  );
  assert.equal(
    r2Storage.verifyUploadReceipt(
      receipt,
      {
        scope: "model",
        projectId: "prj-1",
        buildingId: "bld-1",
        storageKey: "models/prj-1/bld-1/T5C-MEP.ifc",
        fileName: "T5C-MEP.ifc",
      },
      "unit-test-secret",
      nowMs + 120_000
    ),
    false
  );
});

test("server-auth and cloud stores fail closed on production/Supabase write errors without local_dev fallback", async () => {
  assert.equal(serverAuth.hasRequiredProjectRole("Watcher", false, "member"), true);
  assert.equal(serverAuth.hasRequiredProjectRole("Watcher", false, "admin"), false);
  assert.equal(serverAuth.hasRequiredProjectRole("TeamAdmin", false, "admin"), true);
  assert.equal(serverAuth.hasRequiredProjectRole(null, true, "admin"), true);
  assert.equal(serverAuth.hasRequiredProjectRole(null, false, "member"), false);

  assert.equal(serverAuth.isLocalDevFallbackAllowed({ NODE_ENV: "production" }, false), false);
  assert.equal(
    serverAuth.isLocalDevFallbackAllowed({ NODE_ENV: "production", ALLOW_LOCAL_DEV_FALLBACK: "true" }, false),
    true
  );
  assert.equal(serverAuth.isLocalDevFallbackAllowed({ NODE_ENV: "development" }, false), true);
  assert.equal(serverAuth.isLocalDevFallbackAllowed({ NODE_ENV: "development" }, true), false);

  const failingSupabase = {
    from: () => ({
      upsert: async () => ({ error: { message: "simulated postgres outage" } }),
      insert: async () => ({ error: { message: "simulated postgres outage" } }),
      update: () => ({ eq: async () => ({ error: { message: "simulated postgres outage" } }) }),
      select: () => ({
        eq: () => ({
          eq: () => ({
            eq: () => ({
              order: async () => ({ data: null, error: { message: "simulated query failure" } }),
            }),
            order: async () => ({ data: null, error: { message: "simulated query failure" } }),
          }),
        }),
      }),
    }),
  };

  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-fail-closed-"));
  try {
    // 1. Failing Supabase write must return ok:false 502 and MUST NOT create local_dev file
    const pushFail = await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        sourceClient: "web",
        packageBase64: "AQID",
      },
      { devDir: tmpDir, supabaseOverride: failingSupabase }
    );
    assert.equal(pushFail.ok, false);
    assert.equal(pushFail.status, 502);
    assert.equal(fs.existsSync(path.join(tmpDir, "cloud-sync-state.json")), false);

    // 2. Unconfigured Supabase in production (allowLocalFallbackOverride: false) returns 503 and writes nothing
    const pushUnconf = await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        sourceClient: "web",
        packageBase64: "AQID",
      },
      { devDir: tmpDir, supabaseOverride: null, allowLocalFallbackOverride: false }
    );
    assert.equal(pushUnconf.ok, false);
    assert.equal(pushUnconf.status, 503);
    assert.equal(fs.existsSync(path.join(tmpDir, "cloud-sync-state.json")), false);

    // 3. Failing Supabase on cloud-models upsert must return ok:false 502 and write nothing locally
    const modelFail = await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-t5c",
        buildingId: "bld-t5c",
        fileName: "T5C-MEP.ifc",
        storageKey: "models/prj-t5c/bld-t5c/T5C-MEP.ifc",
      },
      { devDir: tmpDir, supabaseOverride: failingSupabase }
    );
    assert.equal(modelFail.ok, false);
    assert.equal(modelFail.status, 502);
    assert.equal(fs.existsSync(path.join(tmpDir, "cloud-models-state.json")), false);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("locked Super Admin owner protection, writer role guard, and desktop device-code auth flow", async () => {
  // 1. All 3 system owner Super Admin emails are permanently locked against removal
  const fourAdmins = [
    "thanakorn.boonlar@gmail.com",
    "bol1.2@hotmail.com",
    "thanakbo@cn-thai.co.th",
    "co-admin@example.com",
  ];
  for (const ownerEmail of [
    "thanakorn.boonlar@gmail.com",
    "  BOL1.2@HOTMAIL.COM ",
    "Thanakbo@CN-Thai.co.th",
  ]) {
    assert.equal(authRbac.isLockedOwnerSuperAdmin(ownerEmail), true);
    const guard = authRbac.canRemoveSuperAdmin(fourAdmins, ownerEmail);
    assert.equal(guard.allowed, false);
    assert.match(guard.reason || "", /permanently locked/i);
  }

  // Non-owner Super Admin cannot be added or removed once directory is locked to 3 system owners
  assert.equal(authRbac.canRemoveSuperAdmin(fourAdmins, "co-admin@example.com").allowed, false);

  // 2. Writer role check excludes Watcher, allows Assignee / TeamAdmin / SuperAdmin
  assert.equal(serverAuth.hasRequiredProjectRole("Watcher", false, "writer"), false);
  assert.equal(serverAuth.hasRequiredProjectRole("Assignee", false, "writer"), true);
  assert.equal(serverAuth.hasRequiredProjectRole("TeamAdmin", false, "writer"), true);
  assert.equal(serverAuth.hasRequiredProjectRole(null, true, "writer"), true);

  // 3. Provider labels map email, google, azure cleanly
  assert.equal(authRbac.formatProviderLabel("email").provider, "email");
  assert.equal(authRbac.formatProviderLabel("azure").provider, "azure");
  assert.equal(authRbac.formatProviderLabel("google").provider, "google");

  // 4. Desktop device-code auth end-to-end flow (one-time handoff + verify + revoke + deny)
  const started = await desktopAuthStore.startDesktopAuthSession({
    hostApp: "Navisworks",
    machineName: "BIM-WS-01",
    windowsUser: "DOMAIN\\thanakbo",
    origin: "https://bim.example.com",
  });
  assert.ok(started.deviceCode.length >= 32);
  assert.match(started.userCode, /^BIM-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/);
  assert.equal(
    started.verificationUrl,
    `https://bim.example.com/auth/desktop?code=${encodeURIComponent(started.userCode)}`
  );

  const preview = await desktopAuthStore.previewDesktopAuthSession(started.userCode);
  assert.equal(preview?.status, "pending");
  assert.equal(preview?.hostApp, "Navisworks");

  await desktopAuthStore.approveOrDenyDesktopAuthSession({
    userCode: started.userCode,
    decision: "approve",
    user: {
      id: "uid-owner-1",
      email: "thanakorn.boonlar@gmail.com",
      displayName: "Thanakorn Boonlar",
      provider: "email",
      isSuperAdmin: true,
      isLockedOwner: true,
    },
  });

  const poll1 = await desktopAuthStore.pollDesktopAuthSession(started.deviceCode);
  assert.equal(poll1.status, "approved");
  assert.ok(poll1.desktopToken.startsWith("bim_desk_"));
  assert.equal(poll1.user.isSuperAdmin, true);
  assert.equal(poll1.user.isLockedOwner, true);
  assert.equal(poll1.user.email, "thanakorn.boonlar@gmail.com");

  // Second poll MUST NOT leak token again
  const poll2 = await desktopAuthStore.pollDesktopAuthSession(started.deviceCode);
  assert.equal(poll2.status, "consumed");

  // Verify token + revoke token
  const verified = await desktopAuthStore.verifyDesktopToken(poll1.desktopToken);
  assert.equal(verified?.user.email, "thanakorn.boonlar@gmail.com");
  assert.equal(verified?.user.isLockedOwner, true);

  const revoked = await desktopAuthStore.revokeDesktopToken(poll1.desktopToken);
  assert.equal(revoked, true);
  const afterRevoke = await desktopAuthStore.verifyDesktopToken(poll1.desktopToken);
  assert.equal(afterRevoke, null);

  // Deny flow
  const startedDeny = await desktopAuthStore.startDesktopAuthSession({
    hostApp: "Revit",
    origin: "http://localhost:3000",
  });
  await desktopAuthStore.approveOrDenyDesktopAuthSession({
    userCode: startedDeny.userCode,
    decision: "deny",
    user: {
      id: "uid-user-2",
      email: "modeler@example.com",
      displayName: "Modeler",
      provider: "google",
      isSuperAdmin: false,
      isLockedOwner: false,
    },
  });
  const pollDeny = await desktopAuthStore.pollDesktopAuthSession(startedDeny.deviceCode);
  assert.equal(pollDeny.status, "denied");
});

test("strict 3-owner app_admins binding, mandatory desktop sync auth, and approved-session expiry revocation", async () => {
  // 1. Same-row email + user_id binding for app_admins (no OR loophole, no non-owners)
  const sampleAdminRows = [
    {
      id: "row-1",
      email: "thanakorn.boonlar@gmail.com",
      user_id: "uid-owner-1",
      is_locked_owner: true,
    },
    {
      id: "row-2",
      email: "bol1.2@hotmail.com",
      user_id: null,
      is_locked_owner: true,
    },
    {
      id: "row-3",
      email: "thanakbo@cn-thai.co.th",
      user_id: "uid-owner-3",
      is_locked_owner: false,
    },
    {
      id: "row-4",
      email: "outsider@company.co.th",
      user_id: "uid-outsider",
      is_locked_owner: true,
    },
  ];

  // Bound owner matches exact email + user_id
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-owner-1", "thanakorn.boonlar@gmail.com").isSuperAdmin,
    true
  );
  // Unbound locked owner allowed for initial bind
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-first-login", "bol1.2@hotmail.com").isSuperAdmin,
    true
  );
  // Changed email with old uid must NOT keep Super Admin
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-owner-1", "other@gmail.com").isSuperAdmin,
    false
  );
  // Already bound owner email with mismatched uid must NOT grant Super Admin
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-impersonator", "thanakorn.boonlar@gmail.com").isSuperAdmin,
    false
  );
  // Locked flag disabled or non-owner email must NOT grant Super Admin
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-owner-3", "thanakbo@cn-thai.co.th").isSuperAdmin,
    false
  );
  assert.equal(
    serverAuth.matchesSuperAdminRow(sampleAdminRows, "uid-outsider", "outsider@company.co.th").isSuperAdmin,
    false
  );

  // 2. authenticateDesktopSyncRequest strictly enforces desktop token + project role
  const mkHeaders = (tok) =>
    new Headers(tok ? { "x-bim-desktop-token": tok } : {});

  const noHeader = await desktopAuthStore.authenticateDesktopSyncRequest(
    { headers: mkHeaders("") },
    { projectId: "prj-1", minRole: "writer" }
  );
  assert.equal(noHeader.ok, false);
  assert.equal(noHeader.status, 401);

  const badToken = await desktopAuthStore.authenticateDesktopSyncRequest(
    { headers: mkHeaders("bim_desk_invalid") },
    {
      projectId: "prj-1",
      minRole: "writer",
      verifyDesktopTokenFn: async () => null,
    }
  );
  assert.equal(badToken.ok, false);
  assert.equal(badToken.status, 401);

  const watcherProfile = {
    tokenId: "t1",
    expiresAtUtc: new Date(Date.now() + 60_000).toISOString(),
    user: {
      id: "u-watch",
      email: "watcher@example.com",
      displayName: "Watcher User",
      provider: "google",
      providerLabel: "Google / Gmail",
      isSuperAdmin: false,
      isLockedOwner: false,
      projectRoles: [{ projectId: "prj-1", role: "Watcher" }],
    },
  };
  const watcherPush = await desktopAuthStore.authenticateDesktopSyncRequest(
    { headers: mkHeaders("bim_desk_watch") },
    {
      projectId: "prj-1",
      minRole: "writer",
      verifyDesktopTokenFn: async () => watcherProfile,
    }
  );
  assert.equal(watcherPush.ok, false);
  assert.equal(watcherPush.status, 403);

  const watcherPull = await desktopAuthStore.authenticateDesktopSyncRequest(
    { headers: mkHeaders("bim_desk_watch") },
    {
      projectId: "prj-1",
      minRole: "member",
      verifyDesktopTokenFn: async () => watcherProfile,
    }
  );
  assert.equal(watcherPull.ok, true);

  const assigneePush = await desktopAuthStore.authenticateDesktopSyncRequest(
    { headers: mkHeaders("bim_desk_assign") },
    {
      projectId: "prj-1",
      minRole: "writer",
      verifyDesktopTokenFn: async () => ({
        ...watcherProfile,
        user: {
          ...watcherProfile.user,
          id: "u-assign",
          displayName: "Modeler One",
          projectRoles: [{ projectId: "prj-1", role: "Assignee" }],
        },
      }),
    }
  );
  assert.equal(assigneePush.ok, true);
  assert.equal(assigneePush.verifiedActor, "Modeler One");

  // 3. Approved desktop auth session expires cleanly past 10 minutes AND revokes unclaimed token
  const memTokensBefore = globalThis.__bimDesktopAuthMem?.tokens?.length ?? 0;
  const expiredApprovePoll = await desktopAuthStore.startDesktopAuthSession({
    hostApp: "Navisworks",
    origin: "https://bim.example.com",
  });
  await desktopAuthStore.approveOrDenyDesktopAuthSession({
    userCode: expiredApprovePoll.userCode,
    decision: "approve",
    user: {
      id: "uid-owner-1",
      email: "thanakorn.boonlar@gmail.com",
      displayName: "Thanakorn Boonlar",
      provider: "email",
      isSuperAdmin: true,
      isLockedOwner: true,
    },
  });
  const issuedTok1 = globalThis.__bimDesktopAuthMem.tokens[memTokensBefore];
  assert.equal(issuedTok1.is_revoked, false);

  const pastExpiryMs = Date.parse(expiredApprovePoll.expiresAtUtc) + 1000;
  const pollPastExpiry = await desktopAuthStore.pollDesktopAuthSession(
    expiredApprovePoll.deviceCode,
    { nowMs: pastExpiryMs }
  );
  assert.equal(pollPastExpiry.status, "expired");
  assert.equal(issuedTok1.is_revoked, true);

  // previewDesktopAuthSession past expiry on an approved session also expires and revokes
  const expiredApprovePreview = await desktopAuthStore.startDesktopAuthSession({
    hostApp: "Revit",
    origin: "https://bim.example.com",
  });
  await desktopAuthStore.approveOrDenyDesktopAuthSession({
    userCode: expiredApprovePreview.userCode,
    decision: "approve",
    user: {
      id: "uid-owner-2",
      email: "bol1.2@hotmail.com",
      displayName: "Thanakorn Boonlar",
      provider: "azure",
      isSuperAdmin: true,
      isLockedOwner: true,
    },
  });
  const issuedTok2 = globalThis.__bimDesktopAuthMem.tokens[memTokensBefore + 1];
  assert.equal(issuedTok2.is_revoked, false);
  const previewPastExpiry = await desktopAuthStore.previewDesktopAuthSession(
    expiredApprovePreview.userCode,
    { nowMs: Date.parse(expiredApprovePreview.expiresAtUtc) + 1000 }
  );
  assert.equal(previewPastExpiry?.status, "expired");
  assert.equal(issuedTok2.is_revoked, true);

  // 4. Migration 007 locks app_admins strictly and enforces same-row email+uid binding
  const sql007 = fs.readFileSync(
    path.join(rootDir, "supabase", "migrations", "007_strict_owner_lock_and_desktop_expiry.sql"),
    "utf8"
  );
  assert.match(sql007, /before insert or update or delete on public\.app_admins/i);
  assert.match(sql007, /revoke insert, update, delete on table public\.app_admins from anon, authenticated/i);
  assert.match(sql007, /fn_is_super_admin/i);
  assert.match(sql007, /aa\.is_locked_owner = true/i);
});

test("model-manager-utils and cloud-models-store support Option 2 Add/Replace by new filename and explicit deactivation", async () => {
  // 1. Discipline options, sub-discipline precedence over MEP & false-positive guards
  assert.deepEqual(
    Array.from(modelManagerUtils.MODEL_DISCIPLINE_OPTIONS),
    ["AR", "ST", "MEP", "ME", "EE", "SN", "FP", "HVAC", "FEDERATED"]
  );
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_AR_R01.ifc"), "AR");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("Tower5_STRUCT_V2.ifc"), "ST");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("B1_MEP_R03.bimfrag"), "MEP");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("B1_Fire_FP.ifc"), "FP");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_SN_R01.ifc"), "SN");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_EE_R01.ifc"), "EE");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_ME_R01.ifc"), "ME");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_ME_R01.ifc"), "ME");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_EE_R01.ifc"), "EE");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_SN_R01.ifc"), "SN");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_FP_R01.ifc"), "FP");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_HVAC_R01.ifc"), "HVAC");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_FRAME_R01.ifc"), "FEDERATED");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_NAME_R01.ifc"), "FEDERATED");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("CombinedModel.ifc"), "FEDERATED");

  // 1b. Universal delimiter parsing, multi-discipline, specialist & custom discipline tags
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP-EE_R01.ifc"), "EE");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5 MEP EE R01.ifc"), "EE");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("01-SN-FP_For Shop Drawing.ifc"), "SN+FP");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_MEP_SN-FP+EE_R01.ifc"), "EE+SN+FP");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_AR_ID_R01.ifc"), "AR+ID");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_ME-PROC_R01.ifc"), "ME+PROC");
  assert.equal(modelManagerUtils.inferModelDisciplineFromFileName("T5_PROC_R01.ifc"), "PROC");

  for (const variant of ["ME+EE", "ME EE", "ME-EE", "ME_EE", "ME/EE", "ME&EE", "EE, ME"]) {
    assert.deepEqual(modelManagerUtils.parseModelDisciplines(variant), ["ME", "EE"]);
    assert.equal(modelManagerUtils.formatModelDisciplines(modelManagerUtils.parseModelDisciplines(variant)), "ME+EE");
  }
  assert.deepEqual(modelManagerUtils.parseModelDisciplines("MEP_EE"), ["EE"]);
  assert.deepEqual(modelManagerUtils.parseModelDisciplines("MEP-EE"), ["EE"]);
  assert.deepEqual(modelManagerUtils.parseModelDisciplines("EQ GAS"), ["EQ", "GAS"]);
  assert.equal(modelManagerUtils.formatModelDisciplines(modelManagerUtils.parseModelDisciplines("EQ-GAS")), "EQ+GAS");
  assert.equal(modelManagerUtils.formatModelDisciplines(modelManagerUtils.parseModelDisciplines("FEDERATED+EQ")), "EQ");

  // 1c. resolvePreferredModelDiscipline: sub-discipline always wins over generic MEP / FEDERATED & narrows multi-tag batches
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "ME"), "ME");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "EE"), "EE");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "SN"), "SN");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "FP"), "FP");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "HVAC"), "HVAC");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "SN+FP"), "SN+FP");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("EE", "MEP"), "EE");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("SN", "FEDERATED"), "SN");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("MEP", "AR"), "MEP");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("ME+EE", "EE"), "EE");
  assert.equal(modelManagerUtils.resolvePreferredModelDiscipline("SN+FP", "AR"), "SN+FP");

  // 1d. inferElementDisciplineFromIfcType separates EE, SN, ME, HVAC, FP, ST, AR
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCCABLECARRIERSEGMENT"), "EE");
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCLIGHTFIXTURE"), "EE");
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCSANITARYTERMINAL"), "SN");
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCCHILLER"), "ME");
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCDUCTSEGMENT"), "HVAC");
  assert.equal(modelManagerUtils.inferElementDisciplineFromIfcType("IFCFIRESUPPRESSIONTERMINAL"), "FP");

  assert.equal(modelManagerUtils.suggestNextVersionTag("V1"), "V2");
  assert.equal(modelManagerUtils.suggestNextVersionTag("R01"), "R02");
  assert.equal(modelManagerUtils.suggestNextVersionTag("custom"), "V2");
  assert.equal(modelManagerUtils.formatBytesShort(2 * 1024 * 1024), "2.0 MB");

  // 2. Suggested replace target matching (stem, exact, unique discipline, unrelated null)
  const existingModels = [
    { id: "mdl-ar", name: "T5_AR_R01.ifc", discipline: "AR", versionTag: "V1", fileHash: "h1", sizeBytes: 100, visible: true, elementCount: 10, sourceKind: "ifc" },
    { id: "mdl-mep", name: "T5_MEP_R01.ifc", discipline: "MEP", versionTag: "V1", fileHash: "h2", sizeBytes: 200, visible: true, elementCount: 20, sourceKind: "ifc" },
    { id: "mdl-sn", name: "T5_SN_R01.ifc", discipline: "SN", versionTag: "V1", fileHash: "h3", sizeBytes: 150, visible: true, elementCount: 15, sourceKind: "ifc" },
    { id: "mdl-ee", name: "T5_EE_R01.ifc", discipline: "EE", versionTag: "V1", fileHash: "h4", sizeBytes: 160, visible: true, elementCount: 16, sourceKind: "ifc" },
    { id: "mdl-me", name: "T5_ME_R01.ifc", discipline: "ME", versionTag: "V1", fileHash: "h5", sizeBytes: 170, visible: true, elementCount: 17, sourceKind: "ifc" },
    { id: "mdl-combo", name: "T5_ME_EE_R01.ifc", discipline: "ME+EE", versionTag: "V1", fileHash: "h6", sizeBytes: 180, visible: true, elementCount: 18, sourceKind: "ifc" },
    { id: "mdl-proc", name: "T5_PROC_R01.ifc", discipline: "PROC", versionTag: "V1", fileHash: "h7", sizeBytes: 190, visible: true, elementCount: 19, sourceKind: "ifc" },
  ];
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_MEP_R02.ifc", existingModels)?.id, "mdl-mep");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_AR_R01.ifc", existingModels)?.id, "mdl-ar");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("NewWing_AR.ifc", existingModels)?.id, "mdl-ar");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_MEP_SN_R02.ifc", existingModels)?.id, "mdl-sn");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("NewWing_EE.ifc", existingModels)?.id, "mdl-ee");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_MEP_ME_R02.ifc", existingModels)?.id, "mdl-me");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_EE-ME_R02.ifc", existingModels)?.id, "mdl-combo");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("New_PROC_V2.ifc", existingModels)?.id, "mdl-proc");
  assert.equal(modelManagerUtils.findSuggestedReplaceTarget("T5_FP_R01.ifc", existingModels), null);

  // 3. Replacing an existing cloud model with a DIFFERENT filename deactivates the old record cleanly
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-model-replace-"));
  try {
    const oldSave = await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-1",
        buildingId: "bld-1",
        fileName: "T5_MEP_R01.ifc",
        discipline: "MEP",
        storageKey: "models/prj-1/bld-1/T5_MEP_R01.ifc",
        fileHash: "hash-r01",
        versionTag: "V1",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-2",
        buildingId: "bld-9",
        fileName: "T5_MEP_R01.ifc",
        discipline: "MEP",
        storageKey: "models/prj-2/bld-9/T5_MEP_R01.ifc",
        fileHash: "hash-other",
        versionTag: "V1",
      },
      { devDir: tmpDir, forceLocal: true }
    );

    await cloudModelsStore.upsertCloudBuildingModel(
      {
        projectId: "prj-1",
        buildingId: "bld-1",
        fileName: "T5_MEP_R02.ifc",
        discipline: "MEP",
        storageKey: "models/prj-1/bld-1/T5_MEP_R02.ifc",
        fileHash: "hash-r02",
        versionTag: "V2",
        replaceModelId: oldSave.model.id,
        replaceFileName: "T5_MEP_R01.ifc",
      },
      { devDir: tmpDir, forceLocal: true }
    );

    const b1List = await cloudModelsStore.listCloudBuildingModels("prj-1", "bld-1", {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(b1List.models.length, 1);
    assert.equal(b1List.models[0].fileName, "T5_MEP_R02.ifc");
    assert.equal(b1List.models[0].versionTag, "V2");

    // Other project with same filename MUST remain untouched
    const b9List = await cloudModelsStore.listCloudBuildingModels("prj-2", "bld-9", {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(b9List.models.length, 1);
    assert.equal(b9List.models[0].fileName, "T5_MEP_R01.ifc");

    // Delete fallback by fileName deactivates cleanly
    const delRes = await cloudModelsStore.deactivateCloudBuildingModelByFileName(
      "prj-1",
      "bld-1",
      "T5_MEP_R02.ifc",
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(delRes.ok, true);
    const b1AfterDel = await cloudModelsStore.listCloudBuildingModels("prj-1", "bld-1", {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(b1AfterDel.models.length, 0);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("User Profile metadata parser & sanitizer enforce bounds and strip privilege fields", () => {
  // Defaults on empty/missing metadata
  const defaults = authRbac.parseUserProfileMetadata(null);
  assert.equal(defaults.displayName, undefined);
  assert.equal(defaults.avatarTone, "brand");
  assert.equal(defaults.defaultLang, "th");
  assert.deepEqual(defaults.notifPrefs, {
    mentions: true,
    assigned: true,
    statusChanges: true,
  });

  // Invalid tone / lang clamp back to safe defaults; long fields clamp cleanly
  const clamped = authRbac.parseUserProfileMetadata({
    full_name: "  BestBall   ",
    job_role: "BIM Manager",
    company: "CN-Thai",
    avatar_tone: "hacker_red",
    default_lang: "fr",
    notif_prefs: { mentions: false, assigned: "yes", statusChanges: true },
  });
  assert.equal(clamped.displayName, "BestBall");
  assert.equal(clamped.jobRole, "BIM Manager");
  assert.equal(clamped.company, "CN-Thai");
  assert.equal(clamped.avatarTone, "brand");
  assert.equal(clamped.defaultLang, "th");
  assert.deepEqual(clamped.notifPrefs, {
    mentions: false,
    assigned: true,
    statusChanges: true,
  });

  // Patch sanitizer rejects blank displayName & non-object payload
  const blankErr = authRbac.sanitizeProfilePatchInput({ displayName: "   " });
  assert.equal(blankErr.ok, false);
  const arrErr = authRbac.sanitizeProfilePatchInput([]);
  assert.equal(arrErr.ok, false);

  // Patch sanitizer strips injected privilege/email fields
  const validPatch = authRbac.sanitizeProfilePatchInput({
    displayName: "Thanakorn B.",
    jobRole: "MEP Engineer",
    company: "BKK Studio",
    avatarTone: "emerald",
    defaultLang: "en",
    notifPrefs: { mentions: true, assigned: false, statusChanges: false },
    email: "spoof@evil.com",
    isSuperAdmin: true,
    isLockedOwner: true,
    app_metadata: { role: "owner" },
  });
  assert.equal(validPatch.ok, true);
  assert.deepEqual(Object.keys(validPatch.data).sort(), [
    "avatarTone",
    "company",
    "defaultLang",
    "displayName",
    "jobRole",
    "notifPrefs",
  ]);
  assert.equal(validPatch.data.avatarTone, "emerald");
  assert.equal(validPatch.data.defaultLang, "en");
  assert.equal(validPatch.data.notifPrefs.assigned, false);
});

test("Desktop device list & revocation strictly isolate tokens per authenticated userId", async () => {
  const issueTokenFor = async (opts) => {
    const started = await desktopAuthStore.startDesktopAuthSession({
      hostApp: opts.hostApp,
      machineName: opts.machineName,
      windowsUser: opts.windowsUser,
      origin: "https://bim.example.com",
    });
    await desktopAuthStore.approveOrDenyDesktopAuthSession({
      userCode: started.userCode,
      decision: "approve",
      user: {
        id: opts.userId,
        email: opts.email,
        displayName: opts.displayName,
        provider: "google",
        isSuperAdmin: false,
        isLockedOwner: false,
      },
    });
    const polled = await desktopAuthStore.pollDesktopAuthSession(started.deviceCode);
    assert.equal(polled.status, "approved");
    return polled.desktopToken;
  };

  const tokA1 = await issueTokenFor({
    hostApp: "Navisworks",
    machineName: "WS-ALPHA-01",
    windowsUser: "CORP\\userA",
    userId: "uid-prof-a",
    email: "usera@example.com",
    displayName: "User A",
  });
  const tokA2 = await issueTokenFor({
    hostApp: "Revit",
    machineName: "WS-ALPHA-02",
    windowsUser: "CORP\\userA",
    userId: "uid-prof-a",
    email: "usera@example.com",
    displayName: "User A",
  });
  const tokB1 = await issueTokenFor({
    hostApp: "Navisworks",
    machineName: "WS-BETA-01",
    windowsUser: "CORP\\userB",
    userId: "uid-prof-b",
    email: "userb@example.com",
    displayName: "User B",
  });

  const listA = await desktopAuthStore.listUserDesktopTokens("uid-prof-a");
  assert.equal(listA.length, 2);
  for (const dev of listA) {
    assert.equal("token_hash" in dev, false);
    assert.equal("tokenHash" in dev, false);
    assert.equal(dev.isRevoked, false);
    assert.equal(dev.isExpired, false);
  }

  const targetA1 = listA.find((d) => d.machineName === "WS-ALPHA-01");
  assert.ok(targetA1);

  // Cross-user revocation MUST fail cleanly and keep User A's token valid
  const crossRevoke = await desktopAuthStore.revokeDesktopTokenById("uid-prof-b", targetA1.id);
  assert.equal(crossRevoke, false);
  assert.ok(await desktopAuthStore.verifyDesktopToken(tokA1));

  // Owner revocation succeeds and immediately blocks token verification
  const ownRevoke = await desktopAuthStore.revokeDesktopTokenById("uid-prof-a", targetA1.id);
  assert.equal(ownRevoke, true);
  assert.equal(await desktopAuthStore.verifyDesktopToken(tokA1), null);
  assert.ok(await desktopAuthStore.verifyDesktopToken(tokA2));

  // Revoke All revokes remaining User A tokens without touching User B's token
  const revokedCount = await desktopAuthStore.revokeAllUserDesktopTokens("uid-prof-a");
  assert.equal(revokedCount, 1);
  assert.equal(await desktopAuthStore.verifyDesktopToken(tokA2), null);
  assert.ok(await desktopAuthStore.verifyDesktopToken(tokB1));
});

test("timelineUtils consolidates burst MEDIA/STATUS/UPDATE entries while preserving COMMENT and full @mentions", () => {
  const sampleEntries = [
    // Burst of 2 chained STATUS transitions within 5 min by same actor -> Open -> Pending (groupedCount: 2)
    {
      id: "e-s2",
      category: "STATUS",
      actor: "Thanakorn Boonlar (CN-Thai M365)",
      previousValue: "InProgress",
      newValue: "Pending",
      occurredAtUtc: "2026-12-03T01:59:45Z",
    },
    {
      id: "e-s1",
      category: "STATUS",
      actor: "Thanakorn Boonlar (CN-Thai M365)",
      previousValue: "Open",
      newValue: "InProgress",
      occurredAtUtc: "2026-12-03T01:59:10Z",
    },
    // Back-to-back COMMENTS at exact same timestamp MUST NEVER merge
    {
      id: "e-c2",
      category: "COMMENT",
      actor: "Thanakorn Boonlar",
      commentBody: "@Thanakorn Boonlar อยู่ตำแหน่งไหน",
      occurredAtUtc: "2026-11-28T22:58:20Z",
    },
    {
      id: "e-c1",
      category: "COMMENT",
      actor: "Thanakorn Boonlar",
      commentBody: "@Thanakorn PC. อยู่ตำแหน่งไหน",
      occurredAtUtc: "2026-11-28T22:58:00Z",
    },
    // Burst of 3 MEDIA updates within 10 min by same actor -> groupedCount: 3
    {
      id: "e-m3",
      category: "MEDIA",
      actor: "Thanakorn Boonlar",
      fieldName: "Images",
      occurredAtUtc: "2026-11-28T19:21:40Z",
    },
    {
      id: "e-m2",
      category: "MEDIA",
      actor: "Thanakorn Boonlar",
      fieldName: "Images",
      occurredAtUtc: "2026-11-28T19:21:10Z",
    },
    {
      id: "e-m1",
      category: "MEDIA",
      actor: "Thanakorn Boonlar",
      fieldName: "Images",
      occurredAtUtc: "2026-11-28T19:20:00Z",
    },
    // Older MEDIA > 10 min earlier MUST remain separate
    {
      id: "e-m0",
      category: "MEDIA",
      actor: "Thanakorn Boonlar",
      fieldName: "Images",
      occurredAtUtc: "2026-11-26T21:29:10Z",
    },
    {
      id: "e-cr",
      category: "CREATED",
      actor: "Thanakorn Boonlar",
      occurredAtUtc: "2026-11-26T21:29:00Z",
    },
  ];

  const grouped = timelineUtils.consolidateTimelineEntries(sampleEntries);
  assert.equal(grouped.length, 6);

  assert.equal(grouped[0].category, "STATUS");
  assert.equal(grouped[0].previousValue, "Open");
  assert.equal(grouped[0].newValue, "Pending");
  assert.equal(grouped[0].groupedCount, 2);

  assert.equal(grouped[1].category, "COMMENT");
  assert.equal(grouped[2].category, "COMMENT");
  assert.equal(grouped[3].category, "MEDIA");
  assert.equal(grouped[3].groupedCount, 3);
  assert.equal(grouped[4].category, "MEDIA");
  assert.equal(grouped[4].groupedCount, 1);
  assert.equal(grouped[5].category, "CREATED");

  // Full @mention token highlighting without partial cutoff or swallowing Thai prose
  const p1 = timelineUtils.splitMentionTokens(
    "@Thanakorn Boonlar อยู่ตำแหน่งไหน",
    ["Thanakorn Boonlar"]
  );
  assert.deepEqual(p1, [
    { text: "@Thanakorn Boonlar", isMention: true },
    { text: " อยู่ตำแหน่งไหน", isMention: false },
  ]);

  const p2 = timelineUtils.splitMentionTokens(
    "@Thanakorn PC. please check user@company.com",
    ["Thanakorn PC."]
  );
  assert.deepEqual(p2, [
    { text: "@Thanakorn PC.", isMention: true },
    { text: " please check user@company.com", isMention: false },
  ]);
});

test("sectionBoxUtils clips raycast hits outside 6-plane Section Box and keeps anchor locked", () => {
  // Construct 6 inward-facing planes matching Three.js Plane(normal, constant) where dot(n,p)+c >= 0 is inside
  const min = { x: 10, y: 0, z: -12 };
  const max = { x: 16, y: 5, z: -6 };
  const planes = [
    { distanceToPoint: (p) => p.x - min.x },
    { distanceToPoint: (p) => max.x - p.x },
    { distanceToPoint: (p) => p.y - min.y },
    { distanceToPoint: (p) => max.y - p.y },
    { distanceToPoint: (p) => p.z - min.z },
    { distanceToPoint: (p) => max.z - p.z },
  ];

  // Empty planes -> always inside (Section Box off)
  assert.equal(
    sectionBoxUtils.isPointInsideClipPlanes({ x: 999, y: -50, z: 400 }, []),
    true
  );

  // Inside & boundary within epsilon -> true
  assert.equal(
    sectionBoxUtils.isPointInsideClipPlanes({ x: 13, y: 2.5, z: -9 }, planes),
    true
  );
  assert.equal(
    sectionBoxUtils.isPointInsideClipPlanes({ x: 10 - 5e-5, y: 5, z: -6 }, planes),
    true
  );

  // Outside each of the 6 faces -> false
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 9.9, y: 2.5, z: -9 }, planes), false);
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 16.1, y: 2.5, z: -9 }, planes), false);
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 13, y: -0.1, z: -9 }, planes), false);
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 13, y: 5.1, z: -9 }, planes), false);
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 13, y: 2.5, z: -12.1 }, planes), false);
  assert.equal(sectionBoxUtils.isPointInsideClipPlanes({ x: 13, y: 2.5, z: -5.9 }, planes), false);

  // Anchor resolution locks to Issue pin unless explicitly anchored at point
  assert.deepEqual(
    sectionBoxUtils.resolveSectionBoxCenter({
      anchor: { kind: "issue" },
      issuePinScenePoint: { x: 12, y: 3, z: -8 },
      fallbackCenter: { x: 0, y: 0, z: 0 },
    }),
    { x: 12, y: 3, z: -8 }
  );

  assert.deepEqual(
    sectionBoxUtils.resolveSectionBoxCenter({
      anchor: { kind: "point", center: { x: 20, y: 4, z: -15 } },
      issuePinScenePoint: { x: 12, y: 3, z: -8 },
      fallbackCenter: { x: 0, y: 0, z: 0 },
    }),
    { x: 20, y: 4, z: -15 }
  );
});

test("r2Storage deleteR2Object & deleteR2Objects sign DELETE requests and handle 204/404", async () => {
  const cfg = {
    accountId: "abc123def456",
    accessKeyId: "test-access-key",
    secretAccessKey: "test-secret-key",
    bucketName: "bim-test-bucket",
  };

  const calls = [];
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url, init) => {
    calls.push({ url: String(url), method: init?.method });
    if (String(url).includes("missing.ifc")) {
      return new Response(null, { status: 404 });
    }
    return new Response(null, { status: 204 });
  };

  try {
    const emptyRes = await r2Storage.deleteR2Object("", cfg);
    assert.equal(emptyRes.ok, false);

    const single = await r2Storage.deleteR2Object("models/p1/b1/AR.ifc", cfg);
    assert.equal(single.ok, true);
    assert.equal(calls.length, 1);
    assert.equal(calls[0].method, "DELETE");
    assert.match(calls[0].url, /^https:\/\/abc123def456\.r2\.cloudflarestorage\.com\/bim-test-bucket\/models\/p1\/b1\/AR\.ifc\?/);
    assert.match(calls[0].url, /X-Amz-Signature=[0-9a-f]{64}/);

    const batch = await r2Storage.deleteR2Objects(
      ["models/p1/b1/AR.ifc", "models/p1/b1/AR.ifc", "models/p1/b1/missing.ifc", ""],
      cfg
    );
    assert.equal(batch.deletedCount, 2);
    assert.deepEqual(batch.failedKeys, []);
    assert.equal(calls.length, 3);
  } finally {
    globalThis.fetch = origFetch;
  }
});

test("cloudWorkspaceStore supports 0-start CRUD, RBAC project isolation, metadata persistence, and cascade delete", async () => {
  const tmpDir = fs.mkdtempSync(path.join(rootDir, ".tmp-cloud-ws-"));
  try {
    // 1. Clean 0-project start
    const initList = await cloudWorkspaceStore.listCloudWorkspace(
      { userId: "uid-super", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(initList.ok, true);
    assert.equal(initList.projects.length, 0);

    // 2. Create project -> UUID project + BLD-A + creator membership
    const created = await cloudWorkspaceStore.createCloudProject(
      {
        projectCode: "11879",
        projectName: "TOWER 5 PET FOOD",
        client: "INTEQC",
        status: "Active",
        creatorUserId: "uid-super",
        creatorEmail: "thanakorn.boonlar@gmail.com",
        creatorDisplayName: "BestBall",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(created.ok, true);
    assert.ok(created.project);
    assert.match(created.project.id, /^[0-9a-f-]{36}$/i);
    assert.equal(created.project.buildings.length, 1);

    const projId = created.project.id;
    const bldAId = created.project.buildings[0].id;

    // 3. RBAC isolation: uninvited outsider sees 0 projects; SuperAdmin sees 1
    const outsiderList = await cloudWorkspaceStore.listCloudWorkspace(
      { userId: "uid-outsider", email: "outsider@example.com", isSuperAdmin: false },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(outsiderList.projects.length, 0);

    const adminList = await cloudWorkspaceStore.listCloudWorkspace(
      { userId: "uid-super", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(adminList.projects.length, 1);

    // 4. Create second building + update setupState & originOffset
    const bldBRes = await cloudWorkspaceStore.createCloudBuilding(
      projId,
      { buildingCode: "T5C", buildingName: "TOWER 5 C", floorCodes: ["L01"] },
      "BestBall",
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(bldBRes.ok, true);
    const bldBId = bldBRes.building.id;

    const updBld = await cloudWorkspaceStore.updateCloudBuilding(
      projId,
      bldBId,
      {
        setupState: {
          coordinateMode: "Shared",
          floorSourceMode: "auto_ifc",
          step1Confirmed: true,
          bimsyncSkipped: false,
          launched: true,
        },
        originOffset: { x: 100, y: 200, z: 5, rotDeg: 15 },
      },
      "BestBall",
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(updBld.ok, true);

    const afterUpd = await cloudWorkspaceStore.listCloudWorkspace(
      { userId: "uid-super", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true },
      { devDir: tmpDir, forceLocal: true }
    );
    const reloadedB = afterUpd.projects[0].buildings.find((b) => b.id === bldBId);
    assert.equal(reloadedB?.setupState?.launched, true);
    assert.deepEqual(reloadedB?.originOffset, { x: 100, y: 200, z: 5, rotDeg: 15 });

    // 5. Delete building + delete project cleanly back to 0
    const delBld = await cloudWorkspaceStore.deleteCloudBuilding(projId, bldAId, {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(delBld.ok, true);

    const delProj = await cloudWorkspaceStore.deleteCloudProject(projId, {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(delProj.ok, true);

    const afterAllDel = await cloudWorkspaceStore.listCloudWorkspace(
      { userId: "uid-super", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(afterAllDel.projects.length, 0);

    // 6. Verify the portal and building modules do not use @/lib/local-db or DEMO_PROJECT
    // and TrackAViewport no longer embeds the built-in 3D demo scene
    const wsSrc = ["portal/PortalProvider", "workspace/BuildingWorkspaceProvider", "workspace/Building3dWorkspace"]
      .map((file) => fs.readFileSync(path.join(rootDir, "src/components", file + ".tsx"), "utf8")).join("\n");
    assert.equal(wsSrc.includes("@/lib/local-db"), false);
    assert.equal(wsSrc.includes("bim-unified-local-db"), false);
    assert.equal(wsSrc.includes("DEMO_PROJECT"), false);
    assert.equal(wsSrc.includes("DEFAULT_DEMO_GRID_AXES"), false);

    const vpSrc = fs.readFileSync(
      path.join(rootDir, "src/components/TrackAViewport.tsx"),
      "utf8"
    );
    assert.equal(vpSrc.includes("buildDemoBimGroup"), false);
    assert.equal(vpSrc.includes("model-demo-federated"), false);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("r2ClientUpload helpers compute MB/percent and emit XHR progress events", async () => {
  assert.equal(r2ClientUpload.computeUploadPercent(50, 100), 50);
  assert.equal(r2ClientUpload.computeUploadPercent(150, 100), 100);
  assert.equal(r2ClientUpload.computeUploadPercent(0, 0), 0);
  assert.equal(r2ClientUpload.computeUploadPercent(-10, 100), 0);

  assert.equal(r2ClientUpload.formatUploadMb(23.3 * 1024 * 1024), "23.3 MB");
  assert.equal(r2ClientUpload.formatUploadMb(0), "0.0 MB");
  assert.equal(
    r2ClientUpload.formatUploadProgressLabel(5 * 1024 * 1024, 10 * 1024 * 1024),
    "5.0 MB / 10.0 MB"
  );

  const origXhr = globalThis.XMLHttpRequest;
  const mockStatusRef = { status: 200 };
  class MockXMLHttpRequest {
    constructor() {
      this.status = 0;
      this.upload = { onprogress: null };
      this.onload = null;
      this.onerror = null;
      this.onabort = null;
      this.method = "";
      this.url = "";
    }
    open(method, url) {
      this.method = method;
      this.url = url;
    }
    send(body) {
      assert.equal(this.method, "PUT");
      const size = body.size ?? 100;
      this.upload.onprogress?.({ lengthComputable: true, loaded: size / 2, total: size });
      this.status = mockStatusRef.status;
      this.onload?.();
    }
  }

  try {
    globalThis.XMLHttpRequest = MockXMLHttpRequest;
    const events = [];
    const blob = new Blob([new Uint8Array(100)], { type: "application/octet-stream" });

    const okRes = await r2ClientUpload.uploadFileToPresignedUrl(
      "https://r2.example.com/presigned",
      blob,
      (p) => events.push(p.percent)
    );
    assert.deepEqual(okRes, { ok: true, status: 200 });
    assert.deepEqual(events, [50, 100]);

    mockStatusRef.status = 403;
    const errEvents = [];
    const failRes = await r2ClientUpload.uploadFileToPresignedUrl(
      "https://r2.example.com/presigned",
      blob,
      (p) => errEvents.push(p.percent)
    );
    assert.deepEqual(failRes, { ok: false, status: 403 });
    assert.deepEqual(errEvents, [50]);
  } finally {
    if (origXhr === undefined) {
      delete globalThis.XMLHttpRequest;
    } else {
      globalThis.XMLHttpRequest = origXhr;
    }
  }
});

test("pullCloudSyncPackages with includeSelf hydrates web and navisworks .bimsync packages", async () => {
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-pull-self-"));
  try {
    await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-self",
        buildingId: "bld-self",
        sourceClient: "web",
        packageId: "pkg-web-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-self/bld-self/pkg-web-1.bimsync",
        byteSize: 4096,
        issueCount: 30,
      },
      { devDir: tmpDir, forceLocal: true }
    );
    await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-self",
        buildingId: "bld-self",
        sourceClient: "navisworks",
        packageId: "pkg-nw-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-self/bld-self/pkg-nw-1.bimsync",
        byteSize: 2048,
        issueCount: 1,
      },
      { devDir: tmpDir, forceLocal: true }
    );

    // Without includeSelf (excludeClient: "web"): web-uploaded package was hidden
    const legacyWebPull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-self", buildingId: "bld-self", excludeClient: "web" },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.deepEqual(
      legacyWebPull.packages.map((p) => p.packageId),
      ["pkg-nw-1"]
    );

    // With includeSelf (excludeClient: undefined): both web and navisworks packages hydrate in order
    const selfHydratePull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-self", buildingId: "bld-self", excludeClient: undefined },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.deepEqual(
      selfHydratePull.packages.map((p) => p.packageId),
      ["pkg-web-1", "pkg-nw-1"]
    );

    // Navisworks pull still excludes navisworks packages
    const navisPull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-self", buildingId: "bld-self", excludeClient: "navisworks" },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.deepEqual(
      navisPull.packages.map((p) => p.packageId),
      ["pkg-web-1"]
    );

    const routeSrc = fs.readFileSync(
      path.join(rootDir, "src/app/api/cloud-sync/pull/route.ts"),
      "utf8"
    );
    assert.equal(routeSrc.includes("includeSelf"), true);

    const wsSrc = fs.readFileSync(
      path.join(rootDir, "src/components/portal/PortalProvider.tsx"),
      "utf8"
    );
    assert.equal(wsSrc.includes('includeSelf: "1"'), true);
    assert.equal(wsSrc.includes("hydratedCloudBuildingIdsRef"), true);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("3-way Cloud Sync supports revit, navisworks, and web clients with includeSelf hydration", async () => {
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-3way-cloud-"));
  try {
    const revPush = await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-3way",
        buildingId: "bld-3way",
        sourceClient: "revit",
        sourceHostApp: "Autodesk Revit",
        packageId: "pkg-revit-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-3way/bld-3way/pkg-revit-1.bimsync",
        byteSize: 2048,
        issueCount: 5,
      },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(revPush.ok, true);

    await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-3way",
        buildingId: "bld-3way",
        sourceClient: "navisworks",
        sourceHostApp: "Autodesk Navisworks",
        packageId: "pkg-nw-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-3way/bld-3way/pkg-nw-1.bimsync",
        byteSize: 3072,
        issueCount: 5,
      },
      { devDir: tmpDir, forceLocal: true }
    );

    await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: "prj-3way",
        buildingId: "bld-3way",
        sourceClient: "web",
        packageId: "pkg-web-1",
        storageProvider: "r2",
        storageKey: "bimsync-packages/prj-3way/bld-3way/pkg-web-1.bimsync",
        byteSize: 4096,
        issueCount: 5,
      },
      { devDir: tmpDir, forceLocal: true }
    );

    // Revit with includeSelf (excludeClient: undefined) receives Web + Navisworks + Revit logs
    const revitPull = await cloudSyncStore.pullCloudSyncPackages(
      { projectId: "prj-3way", buildingId: "bld-3way", excludeClient: undefined },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.deepEqual(
      revitPull.packages.map((p) => p.packageId),
      ["pkg-revit-1", "pkg-nw-1", "pkg-web-1"]
    );
    assert.equal(revitPull.logs.some((l) => l.sourceHostApp === "Autodesk Revit" && l.direction === "navis_to_web"), true);

    // Check API routes support revit desktop client
    for (const routeRel of [
      "src/app/api/cloud-sync/presign/route.ts",
      "src/app/api/cloud-sync/push/route.ts",
      "src/app/api/cloud-sync/pull/route.ts",
    ]) {
      const src = fs.readFileSync(path.join(rootDir, routeRel), "utf8");
      assert.equal(src.includes("revit"), true, `${routeRel} should support revit`);
    }
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Desktop Cloud Picker catalog & account-bound auth enforce member RBAC, Watcher pull-only, and building existence", async () => {
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-cloud-picker-auth-"));
  try {
    const p1 = await cloudWorkspaceStore.createCloudProject(
      {
        projectCode: "11879",
        projectName: "INTEQC TOWER 5",
        creatorUserId: "uid-owner",
        creatorEmail: "thanakorn.boonlar@gmail.com",
        creatorDisplayName: "BestBall",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(p1.ok, true);
    const b1 = await cloudWorkspaceStore.createCloudBuilding(
      p1.project.id,
      { buildingCode: "T5C", buildingName: "Main Building", setupState: { coordinateMode: "Shared", floorSourceMode: "auto_ifc", step1Confirmed: true, bimsyncSkipped: false, launched: true } },
      "BestBall",
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(b1.ok, true);

    // Add Assignee + Watcher members to p1 in local workspace state
    const wsStatePath = path.join(tmpDir, "cloud-workspace-state.json");
    const wsState = JSON.parse(fs.readFileSync(wsStatePath, "utf8"));
    wsState.projectMembers.push(
      {
        id: "pm-test-mep",
        projectId: p1.project.id,
        email: "mep.modeler@cn-thai.co.th",
        displayName: "MEP Modeler",
        providerHint: "Corporate (Google / M365)",
        role: "Assignee",
        status: "Active",
        userId: "uid-mep",
      },
      {
        id: "pm-test-viewer",
        projectId: p1.project.id,
        email: "viewer.qc@cn-thai.co.th",
        displayName: "Viewer QC",
        providerHint: "Corporate (Google / M365)",
        role: "Watcher",
        status: "Active",
        userId: "uid-viewer",
      }
    );
    fs.writeFileSync(wsStatePath, JSON.stringify(wsState, null, 2), "utf8");

    // Second project where viewer.qc has no membership
    const p2 = await cloudWorkspaceStore.createCloudProject(
      {
        projectCode: "11902",
        projectName: "BKK LOGISTICS",
        creatorUserId: "uid-owner",
        creatorEmail: "thanakorn.boonlar@gmail.com",
        creatorDisplayName: "BestBall",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    assert.equal(p2.ok, true);

    // Record a cloud sync package for b1 to verify catalog stats hydration
    await cloudSyncStore.pushCloudSyncPackage(
      {
        skipTokenCheck: true,
        projectId: p1.project.id,
        buildingId: b1.building.id,
        sourceClient: "navisworks",
        packageId: "pkg-stats-1",
        issueCount: 30,
        packageBase64: Buffer.from("demo").toString("base64"),
      },
      { devDir: tmpDir, forceLocal: true }
    );

    // 1. Catalog for Watcher lists only p1 with effectiveRole=Watcher & canWrite=false + issueCount=30
    const viewerUser = {
      id: "uid-viewer",
      email: "viewer.qc@cn-thai.co.th",
      displayName: "Viewer QC",
      provider: "email",
      providerLabel: "Email OTP",
      isSuperAdmin: false,
      isLockedOwner: false,
      projectRoles: [{ projectId: p1.project.id, role: "Watcher" }],
    };
    const viewerCatalog = await cloudSyncDesktopAuth.buildDesktopCloudCatalog(viewerUser, {
      devDir: tmpDir,
      forceLocal: true,
    });
    assert.equal(viewerCatalog.ok, true);
    assert.equal(viewerCatalog.projects.length, 1);
    assert.equal(viewerCatalog.projects[0].projectCode, "11879");
    assert.equal(viewerCatalog.projects[0].effectiveRole, "Watcher");
    assert.equal(viewerCatalog.projects[0].canWrite, false);
    const t5cCatalogBld = viewerCatalog.projects[0].buildings.find((b) => b.id === b1.building.id);
    assert.ok(t5cCatalogBld);
    assert.equal(t5cCatalogBld.buildingCode, "T5C");
    assert.equal(t5cCatalogBld.issueCount, 30);

    // 2. Account-bound auth (no pairing token): Watcher allowed on minRole="member", blocked on "writer"
    const verifyFnFor = (profile) => async (tok) =>
      tok === "dtok-valid"
        ? { tokenId: "t1", expiresAtUtc: "2099-01-01T00:00:00.000Z", user: profile }
        : null;

    const fakeReq = { headers: new Headers() };
    const watcherRead = await cloudSyncDesktopAuth.authorizeDesktopCloudSync(fakeReq, {
      projectId: p1.project.id,
      buildingId: b1.building.id,
      minRole: "member",
      options: {
        devDir: tmpDir,
        forceLocal: true,
        desktopTokenOverride: "dtok-valid",
        verifyDesktopTokenFn: verifyFnFor(viewerUser),
      },
    });
    assert.equal(watcherRead.ok, true);
    assert.equal(watcherRead.authKind, "account");
    assert.equal(watcherRead.canWrite, false);
    assert.equal(watcherRead.projectCode, "11879");
    assert.equal(watcherRead.buildingCode, "T5C");

    const watcherWrite = await cloudSyncDesktopAuth.authorizeDesktopCloudSync(fakeReq, {
      projectId: p1.project.id,
      buildingId: b1.building.id,
      minRole: "writer",
      options: {
        devDir: tmpDir,
        forceLocal: true,
        desktopTokenOverride: "dtok-valid",
        verifyDesktopTokenFn: verifyFnFor(viewerUser),
      },
    });
    assert.equal(watcherWrite.ok, false);
    assert.equal(watcherWrite.status, 403);

    // 3. Assignee can write, unknown building returns 404, non-member project returns 403
    const mepUser = {
      id: "uid-mep",
      email: "mep.modeler@cn-thai.co.th",
      displayName: "MEP Modeler",
      provider: "email",
      providerLabel: "Email OTP",
      isSuperAdmin: false,
      isLockedOwner: false,
      projectRoles: [{ projectId: p1.project.id, role: "Assignee" }],
    };
    const mepWrite = await cloudSyncDesktopAuth.authorizeDesktopCloudSync(fakeReq, {
      projectId: p1.project.id,
      buildingId: b1.building.id,
      minRole: "writer",
      options: {
        devDir: tmpDir,
        forceLocal: true,
        desktopTokenOverride: "dtok-valid",
        verifyDesktopTokenFn: verifyFnFor(mepUser),
      },
    });
    assert.equal(mepWrite.ok, true);
    assert.equal(mepWrite.canWrite, true);

    const missingBld = await cloudSyncDesktopAuth.authorizeDesktopCloudSync(fakeReq, {
      projectId: p1.project.id,
      buildingId: "bld-does-not-exist",
      minRole: "member",
      options: {
        devDir: tmpDir,
        forceLocal: true,
        desktopTokenOverride: "dtok-valid",
        verifyDesktopTokenFn: verifyFnFor(mepUser),
      },
    });
    assert.equal(missingBld.ok, false);
    assert.equal(missingBld.status, 404);

    const forbiddenProj = await cloudSyncDesktopAuth.authorizeDesktopCloudSync(fakeReq, {
      projectId: p2.project.id,
      buildingId: p2.project.buildings[0].id,
      minRole: "member",
      options: {
        devDir: tmpDir,
        forceLocal: true,
        desktopTokenOverride: "dtok-valid",
        verifyDesktopTokenFn: verifyFnFor(mepUser),
      },
    });
    assert.equal(forbiddenProj.ok, false);
    assert.equal(forbiddenProj.status, 403);

    // 4. Verify catalog & ping routes wire authorizeDesktopCloudSync / buildDesktopCloudCatalog
    const catalogRouteSrc = fs.readFileSync(
      path.join(rootDir, "src/app/api/cloud-sync/catalog/route.ts"),
      "utf8"
    );
    assert.equal(catalogRouteSrc.includes("buildDesktopCloudCatalog"), true);
    const pingRouteSrc = fs.readFileSync(
      path.join(rootDir, "src/app/api/cloud-sync/ping/route.ts"),
      "utf8"
    );
    assert.equal(pingRouteSrc.includes("authorizeDesktopCloudSync"), true);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Web Portal RBAC enforces TeamAdmin full issue edit, Assignee per-issue edit, and skips admin PATCH for Watcher/Assignee", () => {
  const projId = "proj-rbac-1";
  const adminUser = {
    id: "u-admin",
    email: "coord@cn-thai.co.th",
    displayName: "Chawarin TeamAdmin",
    provider: "google",
    providerLabel: "Google / Gmail",
    isSuperAdmin: false,
  };
  const assigneeUser = {
    id: "u-ass",
    email: "chawarin.ws@gmail.com",
    displayName: "Chawarin",
    provider: "google",
    providerLabel: "Google / Gmail",
    isSuperAdmin: false,
  };
  const watcherUser = {
    id: "u-watch",
    email: "viewer@cn-thai.co.th",
    displayName: "PM Watcher",
    provider: "email",
    providerLabel: "Email OTP",
    isSuperAdmin: false,
  };
  const members = [
    { id: "m1", projectId: projId, email: adminUser.email, displayName: adminUser.displayName, providerHint: "Google", role: "TeamAdmin", status: "Active", userId: adminUser.id },
    { id: "m2", projectId: projId, email: assigneeUser.email, displayName: assigneeUser.displayName, providerHint: "Google", role: "Assignee", status: "Active", userId: assigneeUser.id },
    { id: "m3", projectId: projId, email: watcherUser.email, displayName: watcherUser.displayName, providerHint: "Corporate", role: "Watcher", status: "Active", userId: watcherUser.id },
  ];

  // Role gates from auth-rbac.ts
  assert.equal(authRbac.canManageBuildingsOrModels(adminUser, projId, members), true);
  assert.equal(authRbac.canManageBuildingsOrModels(assigneeUser, projId, members), false);
  assert.equal(authRbac.canManageBuildingsOrModels(watcherUser, projId, members), false);
  assert.equal(authRbac.canEditProjectContent(assigneeUser, projId, members), true);
  assert.equal(authRbac.canEditProjectContent(watcherUser, projId, members), false);

  const othersIssue = { assignee: "Thanakorn Boonlar", watchers: [] };
  const ownIssue = { assignee: "Chawarin", watchers: [] };

  // TeamAdmin (isAdmin: true) can edit/reply on others' issues too
  assert.equal(
    issuePermissions.canChangeIssueStatusOnWeb({ issue: othersIssue, isReadOnly: false, isAdmin: true, userTokens: ["Chawarin TeamAdmin"] }),
    true
  );
  assert.equal(
    issuePermissions.canAttachOrReplyOnWeb({ issue: othersIssue, isReadOnly: false, isAdmin: true, userTokens: ["Chawarin TeamAdmin"] }),
    true
  );

  // Assignee cannot edit others' issues, only own issues
  assert.equal(
    issuePermissions.canChangeIssueStatusOnWeb({ issue: othersIssue, isReadOnly: false, isAdmin: false, userTokens: ["Chawarin"] }),
    false
  );
  assert.equal(
    issuePermissions.canChangeIssueStatusOnWeb({ issue: ownIssue, isReadOnly: false, isAdmin: false, userTokens: ["Chawarin"] }),
    true
  );

  // Source guards for project roles and viewer permissions
  const wsSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalProvider.tsx"), "utf8");
  assert.equal(wsSrc.includes('currentProjectRole === "TeamAdmin"'), true, "isProjectAdmin must recognize TeamAdmin");
  assert.equal(wsSrc.includes('currentProjectRole === "ProjectAdmin"'), false, "stale ProjectAdmin check must be gone");
  assert.equal(wsSrc.includes("canManageBuildingsOrModels(authUser, projId, projectMembers)"), true, "persist helpers must guard with canManageBuildingsOrModels");
  const workspaceSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/Building3dWorkspace.tsx"), "utf8");
  assert.equal(workspaceSrc.includes("canCaptureAfter={canAttachOrReplyOnWeb("), true, "3D Capture After button must respect issue permission");
});

test("6-direction Section Box utilities adjust each face independently, clamp min span, and map BIM axes accurately", () => {
  const baseBox = {
    min: { x: 7, y: -0.3, z: -11 },
    max: { x: 13, y: 5.3, z: -5 },
  };
  let offsets = { ...sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS };
  assert.equal(sectionBoxUtils.hasSectionBoxOffsets(offsets), false);

  // Expand Top (+Z BIM -> +Y Three.js) by +1m -> only max.y changes
  offsets = sectionBoxUtils.stepSectionBoxFace(baseBox, offsets, "top", 1);
  assert.equal(sectionBoxUtils.hasSectionBoxOffsets(offsets), true);
  let eff = sectionBoxUtils.applySectionBoxOffsets(baseBox, offsets);
  assert.deepEqual(eff.max, { x: 13, y: 6.3, z: -5 });
  assert.deepEqual(eff.min, { x: 7, y: -0.3, z: -11 });

  // Expand Left (-X BIM -> -X Three.js) by +2m -> only min.x decreases by 2
  offsets = sectionBoxUtils.stepSectionBoxFace(baseBox, offsets, "left", 2);
  eff = sectionBoxUtils.applySectionBoxOffsets(baseBox, offsets);
  assert.equal(eff.min.x, 5);
  assert.equal(eff.max.x, 13);

  // Expand Front (-Y BIM -> +Z Three.js) by +1.5m and Back (+Y BIM -> -Z Three.js) by +0.5m
  offsets = sectionBoxUtils.stepSectionBoxFace(baseBox, offsets, "front", 1.5);
  offsets = sectionBoxUtils.stepSectionBoxFace(baseBox, offsets, "back", 0.5);
  eff = sectionBoxUtils.applySectionBoxOffsets(baseBox, offsets);
  assert.equal(eff.max.z, -3.5);
  assert.equal(eff.min.z, -11.5);

  const dims = sectionBoxUtils.getSectionBoxDimensions(eff);
  assert.deepEqual(dims, { widthX: 8, depthY: 8, heightZ: 6.6 });

  // Minimum span clamp (0.5m): aggressively shrinking "right" cannot invert past min.x + 0.5
  const clampedOffsets = sectionBoxUtils.stepSectionBoxFace(baseBox, offsets, "right", -50);
  const clampedEff = sectionBoxUtils.applySectionBoxOffsets(baseBox, clampedOffsets);
  assert.equal(clampedEff.max.x - clampedEff.min.x, sectionBoxUtils.SECTION_BOX_MIN_SPAN);
  assert.equal(sectionBoxUtils.canShrinkSectionBoxFace(baseBox, clampedOffsets, "right"), false);
  assert.equal(sectionBoxUtils.canShrinkSectionBoxFace(baseBox, clampedOffsets, "top"), true);

  // Step All: +1m expands all 6 faces; -50m shrinks symmetrically down to minSpan cube
  const expandedAll = sectionBoxUtils.stepAllSectionBoxFaces(baseBox, sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS, 1);
  assert.deepEqual(expandedAll, { top: 1, bottom: 1, right: 1, left: 1, front: 1, back: 1 });
  const shrunkAll = sectionBoxUtils.stepAllSectionBoxFaces(baseBox, sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS, -50);
  const shrunkEff = sectionBoxUtils.applySectionBoxOffsets(baseBox, shrunkAll);
  assert.deepEqual(sectionBoxUtils.getSectionBoxDimensions(shrunkEff), {
    widthX: 0.5,
    depthY: 0.5,
    heightZ: 0.5,
  });

  // Face centers & outward normals match Three.js Y-Up <-> BIM Z-Up + ViewCube
  assert.deepEqual(sectionBoxUtils.getSectionBoxFaceCenterAndNormal(baseBox, "top"), {
    center: { x: 10, y: 5.3, z: -8 },
    normal: { x: 0, y: 1, z: 0 },
  });
  assert.deepEqual(sectionBoxUtils.getSectionBoxFaceCenterAndNormal(baseBox, "bottom"), {
    center: { x: 10, y: -0.3, z: -8 },
    normal: { x: 0, y: -1, z: 0 },
  });
  assert.deepEqual(sectionBoxUtils.getSectionBoxFaceCenterAndNormal(baseBox, "front"), {
    center: { x: 10, y: 2.5, z: -5 },
    normal: { x: 0, y: 0, z: 1 },
  });
  assert.deepEqual(sectionBoxUtils.getSectionBoxFaceCenterAndNormal(baseBox, "back"), {
    center: { x: 10, y: 2.5, z: -11 },
    normal: { x: 0, y: 0, z: -1 },
  });

  // Signed offsets from base center for HUD display
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "top"), 3.8);
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "bottom"), -2.8);
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "left"), -5);
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "right"), 3);
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "front"), -4.5);
  assert.equal(sectionBoxUtils.getSectionBoxFaceSignedOffsetFromBaseCenter(baseBox, eff, "back"), 3.5);
});

test("whole-building Section Box supports 3D X/Y/Z handle dragging, head-on fallback, and >100m inward cuts", () => {
  const buildingBox = {
    min: { x: -100, y: 0, z: -75 },
    max: { x: 100, y: 40, z: 75 },
  };

  // Far isometric camera framing a 200x150x40m building (where 1m < 8px on screen)
  const isoCam = new Three.PerspectiveCamera(45, 1280 / 720, 0.1, 2000);
  isoCam.position.set(240, 180, 220);
  isoCam.lookAt(0, 20, 0);
  isoCam.updateMatrixWorld();
  isoCam.updateProjectionMatrix();

  const scratch = new Three.Vector3();
  const projectWith = (cam) => (pt) => {
    scratch.set(pt.x, pt.y, pt.z).project(cam);
    return { x: scratch.x, y: scratch.y, z: scratch.z };
  };

  const rightProj = sectionBoxUtils.computeSectionHandleScreenProjection({
    box: buildingBox,
    face: "right",
    cameraPosition: isoCam.position,
    cameraFovDeg: isoCam.fov,
    viewportWidth: 1280,
    viewportHeight: 720,
    projectToNdc: projectWith(isoCam),
  });
  const frontProj = sectionBoxUtils.computeSectionHandleScreenProjection({
    box: buildingBox,
    face: "front",
    cameraPosition: isoCam.position,
    cameraFovDeg: isoCam.fov,
    viewportWidth: 1280,
    viewportHeight: 720,
    projectToNdc: projectWith(isoCam),
  });
  const topProj = sectionBoxUtils.computeSectionHandleScreenProjection({
    box: buildingBox,
    face: "top",
    cameraPosition: isoCam.position,
    cameraFovDeg: isoCam.fov,
    viewportWidth: 1280,
    viewportHeight: 720,
    projectToNdc: projectWith(isoCam),
  });

  for (const [label, proj] of [["right", rightProj], ["front", frontProj], ["top", topProj]]) {
    assert.equal(proj.visible, true, `${label} handle must be visible`);
    assert.equal(proj.isHeadOn, false, `${label} handle must not falsely trigger head-on at building zoom`);
    assert.ok(
      proj.pixelsPerMeter >= sectionBoxUtils.SECTION_BOX_MIN_DRAG_PIXELS_PER_METER,
      `${label} pixelsPerMeter (${proj.pixelsPerMeter}) must pass drag threshold`
    );
    assert.ok(proj.pixelsPerMeter < 8, `${label} proves old <8px guard blocked building drag`);
    assert.ok(Math.abs(Math.hypot(proj.snx, proj.sny) - 1) < 1e-4, `${label} screen vector must be unit length`);
  }
  assert.ok(topProj.sny < -0.5, "top face normal must point upward on screen");
  assert.ok(rightProj.snx > 0.3, "right (+X) face normal must point rightward from (+X,+Z) iso camera");

  // Strictly head-on Top View camera looking straight down at the top face
  const topCam = new Three.PerspectiveCamera(45, 1280 / 720, 0.1, 2000);
  topCam.position.set(0, 400, 0.001);
  topCam.lookAt(0, 20, 0);
  topCam.updateMatrixWorld();
  topCam.updateProjectionMatrix();

  const headOnTop = sectionBoxUtils.computeSectionHandleScreenProjection({
    box: buildingBox,
    face: "top",
    cameraPosition: topCam.position,
    cameraFovDeg: topCam.fov,
    viewportWidth: 1280,
    viewportHeight: 720,
    projectToNdc: projectWith(topCam),
  });
  assert.equal(headOnTop.visible, true);
  assert.equal(headOnTop.isHeadOn, true);
  assert.equal(headOnTop.snx, 0);
  assert.equal(headOnTop.sny, -1);
  assert.ok(
    headOnTop.pixelsPerMeter >= sectionBoxUtils.SECTION_BOX_MIN_DRAG_PIXELS_PER_METER,
    "head-on fallback pixelsPerMeter must still allow dragging"
  );

  // Inward cuts > 100m on 200m-wide building are not clipped by SECTION_BOX_MAX_DELTA=100
  const deepCut = sectionBoxUtils.stepSectionBoxFace(
    buildingBox,
    sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS,
    "right",
    -180
  );
  assert.equal(deepCut.right, -180);
  const deepCutEff = sectionBoxUtils.applySectionBoxOffsets(buildingBox, deepCut);
  assert.equal(deepCutEff.max.x - deepCutEff.min.x, 20);

  const clampedCut = sectionBoxUtils.stepSectionBoxFace(
    buildingBox,
    sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS,
    "right",
    -250
  );
  const clampedEff = sectionBoxUtils.applySectionBoxOffsets(buildingBox, clampedCut);
  assert.equal(clampedEff.max.x - clampedEff.min.x, sectionBoxUtils.SECTION_BOX_MIN_SPAN);

  const shrunkAll = sectionBoxUtils.stepAllSectionBoxFaces(
    buildingBox,
    sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS,
    -120
  );
  const shrunkAllEff = sectionBoxUtils.applySectionBoxOffsets(buildingBox, shrunkAll);
  assert.deepEqual(sectionBoxUtils.getSectionBoxDimensions(shrunkAllEff), {
    widthX: 0.5,
    depthY: 0.5,
    heightZ: 0.5,
  });

  assert.equal(sectionBoxUtils.SECTION_BOX_STEP_OPTIONS.includes(10), true);

  const viewportSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.equal(viewportSrc.includes("computeSectionHandleScreenProjection"), true);
  assert.equal(viewportSrc.includes("SECTION_BOX_MIN_DRAG_PIXELS_PER_METER"), true);
  assert.equal(viewportSrc.includes("drag.pixelsPerMeter < 8"), false);
});

test("parseUserProfileMetadata prioritizes app-owned bim_display_name over OAuth full_name and profile endpoints stay uncached", () => {
  const parsed = authRbac.parseUserProfileMetadata({
    bim_display_name: "Thanakorn Boonlar",
    full_name: "BestBall",
    name: "BestBall",
    job_role: "BIM Coordinator",
    company: "CN-Thai",
    avatar_tone: "teal",
    default_lang: "en",
    notif_prefs: { mentions: true, assigned: false, statusChanges: true },
  });

  assert.equal(parsed.displayName, "Thanakorn Boonlar");
  assert.equal(parsed.jobRole, "BIM Coordinator");
  assert.equal(parsed.company, "CN-Thai");
  assert.equal(parsed.avatarTone, "teal");
  assert.equal(parsed.defaultLang, "en");
  assert.deepEqual(parsed.notifPrefs, { mentions: true, assigned: false, statusChanges: true });

  // Source guards for uncached cloud persistence across reloads & re-logins
  const profileRouteSrc = fs.readFileSync(path.join(rootDir, "src/app/api/auth/profile/route.ts"), "utf8");
  const contextRouteSrc = fs.readFileSync(path.join(rootDir, "src/app/api/auth/context/route.ts"), "utf8");
  const wsSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalProvider.tsx"), "utf8");
  const modalSrc = fs.readFileSync(path.join(rootDir, "src/components/UserProfileModal.tsx"), "utf8");

  assert.equal(profileRouteSrc.includes("bim_display_name: profile.displayName"), true);
  assert.equal(profileRouteSrc.includes('export const dynamic = "force-dynamic"'), true);
  assert.equal(contextRouteSrc.includes('export const dynamic = "force-dynamic"'), true);
  assert.equal(contextRouteSrc.includes("admin.getUserById"), true);
  assert.equal(wsSrc.includes('fetch("/api/auth/context", {\n          cache: "no-store"') || wsSrc.includes('cache: "no-store"'), true);
  assert.equal(modalSrc.includes("refreshSession()"), true);
});

test("Super Admin and TeamAdmin member profile RBAC enforces Super Admin supremacy across roles and profiles", () => {
  const projId = "proj-1";
  const superAdminUser = { id: "u-super", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true };
  const teamAdminUser = { id: "u-ta", email: "chawarin.ws@gmail.com", isSuperAdmin: false };
  const assigneeUser = { id: "u-asg", email: "nattapong@arch-studio.co.th", isSuperAdmin: false };

  const projectMembers = [
    {
      id: "pm-super",
      projectId: projId,
      email: "thanakorn.boonlar@gmail.com",
      displayName: "Thanakorn",
      providerHint: "Google",
      role: "TeamAdmin",
      status: "Active",
      userId: "u-super",
    },
    {
      id: "pm-ta",
      projectId: projId,
      email: "chawarin.ws@gmail.com",
      displayName: "Chawarin",
      providerHint: "Google",
      role: "TeamAdmin",
      status: "Active",
      userId: "u-ta",
    },
    {
      id: "pm-asg",
      projectId: projId,
      email: "nattapong@arch-studio.co.th",
      displayName: "Nattapong",
      providerHint: "Corporate",
      role: "Assignee",
      status: "Invited",
      userId: null,
    },
  ];

  // 1. Super Admin can edit ANY member (TeamAdmin, Assignee, or Super Admin) + change roles/remove TeamAdmin
  assert.equal(
    authRbac.canModifyTargetMember(superAdminUser, projId, projectMembers, "chawarin.ws@gmail.com").allowed,
    true
  );
  assert.equal(
    authRbac.canModifyTargetMember(superAdminUser, projId, projectMembers, "thanakorn.boonlar@gmail.com").allowed,
    true
  );
  assert.equal(
    authRbac.canRemoveOrDemoteMember(projectMembers, "pm-ta", "Assignee", superAdminUser).allowed,
    true
  );

  // 2. TeamAdmin CAN edit profile/role/remove Assignee/Watcher/other TeamAdmin in their project
  assert.equal(
    authRbac.canModifyTargetMember(teamAdminUser, projId, projectMembers, "nattapong@arch-studio.co.th").allowed,
    true
  );
  assert.equal(
    authRbac.canModifyTargetMember(teamAdminUser, projId, projectMembers, "chawarin.ws@gmail.com").allowed,
    true
  );
  assert.equal(
    authRbac.canRemoveOrDemoteMember(projectMembers, "pm-asg", "Watcher", teamAdminUser).allowed,
    true
  );

  // 3. TeamAdmin CANNOT edit profile, change role, or remove a Super Admin account (even though two TeamAdmins exist)
  const teamAdminOnSuper = authRbac.canModifyTargetMember(
    teamAdminUser,
    projId,
    projectMembers,
    "thanakorn.boonlar@gmail.com"
  );
  assert.equal(teamAdminOnSuper.allowed, false);
  assert.equal(teamAdminOnSuper.isTargetSuperAdmin, true);
  assert.equal(
    authRbac.canRemoveOrDemoteMember(projectMembers, "pm-super", "Assignee", teamAdminUser).allowed,
    false
  );
  assert.equal(
    authRbac.canRemoveOrDemoteMember(projectMembers, "pm-super", undefined, teamAdminUser).allowed,
    false
  );

  // 4. Assignee/Watcher CANNOT edit other members' profiles
  assert.equal(
    authRbac.canModifyTargetMember(assigneeUser, projId, projectMembers, "nattapong@arch-studio.co.th").allowed,
    false
  );
  assert.equal(authRbac.canEditOtherMemberProfile(null), false);

  const initialTeam = [
    {
      displayName: "Thanakorn",
      email: "thanakorn.boonlar@gmail.com",
      role: "BIM Coordinator",
      department: "CN-Thai",
      disciplineCode: "BIM",
      isAdmin: true,
    },
  ];

  // Update existing member case-insensitively without duplication
  const updatedTeam = authRbac.upsertTeamMemberProfile(initialTeam, {
    email: "THANAKORN.BOONLAR@GMAIL.COM",
    displayName: "Thanakorn Boonlar",
    jobRole: "BIM Manager",
    company: "CN-Thai Engineering",
  });
  assert.equal(updatedTeam.length, 1);
  assert.equal(updatedTeam[0].displayName, "Thanakorn Boonlar");
  assert.equal(updatedTeam[0].role, "BIM Manager");
  assert.equal(updatedTeam[0].department, "CN-Thai Engineering");

  // Insert pre-configured Invited member into project team_members_json
  const withInvited = authRbac.upsertTeamMemberProfile(updatedTeam, {
    email: "nattapong@arch-studio.co.th",
    displayName: "Nattapong Arch",
    jobRole: "Architect",
    company: "Arch Studio",
    isAdmin: false,
  });
  assert.equal(withInvited.length, 2);
  assert.equal(withInvited[1].displayName, "Nattapong Arch");
  assert.equal(withInvited[1].role, "Architect");

  // Source guards for TeamAdmin + Super Admin supremacy across API, Modal UI, and SQL trigger
  const memberProfileRouteSrc = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/member-profile/route.ts"),
    "utf8"
  );
  const membersModalSrc = fs.readFileSync(
    path.join(rootDir, "src/components/ProjectMembersModal.tsx"),
    "utf8"
  );
  const migration009Src = fs.readFileSync(
    path.join(rootDir, "supabase/migrations/009_protect_super_admin_members.sql"),
    "utf8"
  );

  assert.equal(memberProfileRouteSrc.includes("isTargetSuperAdminInDb"), true);
  assert.equal(memberProfileRouteSrc.includes("isEmailMemberOfProject"), true);
  assert.equal(memberProfileRouteSrc.includes('minRole: "admin"'), true);
  assert.equal(memberProfileRouteSrc.includes("status: 403"), true);
  assert.equal(memberProfileRouteSrc.includes("sanitizeProfilePatchInput"), true);
  assert.equal(memberProfileRouteSrc.includes("bim_display_name: profile.displayName"), true);
  assert.equal(memberProfileRouteSrc.includes('export const dynamic = "force-dynamic"'), true);
  assert.equal(membersModalSrc.includes("canModifyTargetMember("), true);
  assert.equal(membersModalSrc.includes("/api/auth/member-profile?"), true);
  assert.equal(migration009Src.includes("trg_protect_super_admin_project_members"), true);
  assert.equal(migration009Src.includes("fn_is_super_admin()"), true);
});

test("Member Online/Last-Seen presence and Hybrid Suspension RBAC enforce 5-min window, project vs global scopes, and Super Admin lock", () => {
  const nowMs = Date.parse("2026-12-04T12:00:00.000Z");

  // 1. Presence state resolution (5-min window)
  assert.equal(
    authRbac.resolveMemberPresenceState(
      { status: "Active", userId: "u1", lastSeenAtUtc: "2026-12-04T11:57:00.000Z" },
      nowMs
    ),
    "online"
  );
  assert.equal(
    authRbac.resolveMemberPresenceState(
      { status: "Active", userId: "u1", lastSeenAtUtc: "2026-12-04T11:40:00.000Z" },
      nowMs
    ),
    "active"
  );
  assert.equal(
    authRbac.resolveMemberPresenceState({ status: "Invited", userId: null }, nowMs),
    "invited"
  );
  assert.equal(
    authRbac.resolveMemberPresenceState(
      { status: "Active", userId: "u1", isSuspended: true, suspendScope: "project", lastSeenAtUtc: "2026-12-04T11:59:00.000Z" },
      nowMs
    ),
    "suspended_project"
  );
  assert.equal(
    authRbac.resolveMemberPresenceState(
      { status: "Active", userId: "u1", accountSuspended: true, suspendScope: "global", isSuspended: true },
      nowMs
    ),
    "suspended_global"
  );

  // Relative formatting
  assert.equal(
    authRbac.formatLastSeenRelative("2026-12-04T11:58:00.000Z", "en", nowMs),
    "Active now"
  );
  assert.equal(
    authRbac.formatLastSeenRelative("2026-12-04T11:36:00.000Z", "en", nowMs),
    "Last seen 24m ago"
  );
  assert.equal(
    authRbac.formatLastSeenRelative("2026-12-04T09:00:00.000Z", "th", nowMs),
    "ใช้งานล่าสุด 3 ชม. ที่แล้ว"
  );

  // 2. Hybrid suspension RBAC matrix
  const projId = "proj-1";
  const superAdmin = { id: "u-sup", email: "thanakorn.boonlar@gmail.com", isSuperAdmin: true };
  const teamAdmin = { id: "u-ta", email: "chawarin.ws@gmail.com", isSuperAdmin: false };
  const assignee = { id: "u-asg", email: "somchai@cn-thai.co.th", isSuperAdmin: false };

  const members = [
    {
      id: "m-sup",
      projectId: projId,
      email: "thanakorn.boonlar@gmail.com",
      displayName: "Thanakorn",
      providerHint: "Google",
      role: "TeamAdmin",
      status: "Active",
      userId: "u-sup",
    },
    {
      id: "m-ta",
      projectId: projId,
      email: "chawarin.ws@gmail.com",
      displayName: "Chawarin",
      providerHint: "Google",
      role: "TeamAdmin",
      status: "Active",
      userId: "u-ta",
    },
    {
      id: "m-asg",
      projectId: projId,
      email: "somchai@cn-thai.co.th",
      displayName: "Somchai",
      providerHint: "Corporate",
      role: "Assignee",
      status: "Active",
      userId: "u-asg",
    },
  ];

  // TeamAdmin CAN suspend Assignee within project, CANNOT apply global ban, CANNOT touch Super Admin, CANNOT lift global ban
  assert.equal(
    authRbac.canChangeMemberSuspension(teamAdmin, projId, members, "somchai@cn-thai.co.th", "none", "project").allowed,
    true
  );
  assert.equal(
    authRbac.canChangeMemberSuspension(teamAdmin, projId, members, "somchai@cn-thai.co.th", "none", "global").allowed,
    false
  );
  assert.equal(
    authRbac.canChangeMemberSuspension(teamAdmin, projId, members, "thanakorn.boonlar@gmail.com", "none", "project").allowed,
    false
  );
  assert.equal(
    authRbac.canChangeMemberSuspension(teamAdmin, projId, members, "somchai@cn-thai.co.th", "global", "none").allowed,
    false
  );

  // Super Admin CAN suspend globally and lift global ban on non-Super-Admin
  assert.equal(
    authRbac.canChangeMemberSuspension(superAdmin, projId, members, "somchai@cn-thai.co.th", "none", "global").allowed,
    true
  );
  assert.equal(
    authRbac.canChangeMemberSuspension(superAdmin, projId, members, "somchai@cn-thai.co.th", "global", "none").allowed,
    true
  );

  // Assignee CANNOT suspend anyone
  assert.equal(
    authRbac.canChangeMemberSuspension(assignee, projId, members, "somchai@cn-thai.co.th", "none", "project").allowed,
    false
  );

  // Cannot suspend the last active TeamAdmin of a project
  const onlyOneAdminList = members.filter((m) => m.id !== "m-sup");
  assert.equal(
    authRbac.canChangeMemberSuspension(superAdmin, projId, onlyOneAdminList, "chawarin.ws@gmail.com", "none", "project").allowed,
    false
  );

  // filterAccessibleProjects hides project when member isSuspended, and hides ALL when accountSuspended
  const projs = [{ id: projId }, { id: "proj-2" }];
  const mixedMembers = [
    { ...members[2], projectId: projId, isSuspended: true, suspendScope: "project" },
    { ...members[2], id: "m-asg-2", projectId: "proj-2", isSuspended: false, suspendScope: "none" },
  ];
  assert.deepEqual(
    authRbac.filterAccessibleProjects(projs, assignee, mixedMembers, false).map((p) => p.id),
    ["proj-2"]
  );
  assert.deepEqual(
    authRbac.filterAccessibleProjects(projs, { ...assignee, accountSuspended: true }, mixedMembers, false),
    []
  );

  // 3. Source guards for SQL migration 010, API routes, Desktop Sync & Modal UI
  const migration010 = fs.readFileSync(
    path.join(rootDir, "supabase/migrations/010_member_presence_and_suspend.sql"),
    "utf8"
  );
  const heartbeatRoute = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/heartbeat/route.ts"),
    "utf8"
  );
  const memberStatusRoute = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/member-status/route.ts"),
    "utf8"
  );
  const desktopAuthSrc = fs.readFileSync(
    path.join(rootDir, "src/lib/desktop-auth-store.ts"),
    "utf8"
  );
  const membersModalSrc = fs.readFileSync(
    path.join(rootDir, "src/components/ProjectMembersModal.tsx"),
    "utf8"
  );

  assert.equal(migration010.includes("is_suspended"), true);
  assert.equal(migration010.includes("last_seen_at_utc"), true);
  assert.equal(migration010.includes("COALESCE(pm.is_suspended, FALSE) = FALSE"), true);
  assert.equal(heartbeatRoute.includes("bim_last_seen_utc"), true);
  assert.equal(memberStatusRoute.includes("bim_account_suspended"), true);
  assert.equal(memberStatusRoute.includes("is_suspended"), true);
  assert.equal(desktopAuthSrc.includes("parseAccountSuspensionMetadata"), true);
  assert.equal(desktopAuthSrc.includes("!m.is_suspended"), true);
  assert.equal(membersModalSrc.includes("resolveMemberPresenceState"), true);
  assert.equal(membersModalSrc.includes("onChangeMemberSuspension"), true);
});

test("Hub & Building Issue Speed Optimization: summary counts, IndexedDB cache, concurrency pool, wizard gate & lazy profile lookup", async () => {
  // 1. computeBuildingIssueSummary & resolveBuildingIssueCounts (all 4 tiers)
  const sampleIssues = [
    { id: "i1", status: "Open", images: [{ id: "img-1", dataUrl: "data:image/png;base64,AA==", mediaUrl: "/api/issues/media?sig=sample" }],
      attachments: [{ id: "file-1", dataUrl: "data:application/pdf;base64,AA==", archivePackageId: "pkg-99" }] },
    { id: "i2", status: "Closed", images: [] },
    { id: "i3", status: "InProgress", images: [] },
  ];
  const summary = buildingIssueCache.computeBuildingIssueSummary(sampleIssues, {
    lastPackageId: "pkg-99",
    lastSyncUtc: "2026-12-04T12:00:00.000Z",
    sourceModelName: "T5C.nwd",
  });
  assert.deepEqual(summary, {
    totalIssues: 3,
    openIssues: 2,
    closedIssues: 1,
    lastPackageId: "pkg-99",
    lastSyncUtc: "2026-12-04T12:00:00.000Z",
    sourceModelName: "T5C.nwd",
  });

  const baseBld = {
    id: "bld-1",
    buildingCode: "T5C",
    buildingName: "Tower 5C",
    floors: [],
    rooms: [],
    issues: [],
    federatedModels: [],
    originOffset: { x: 0, y: 0, z: 0, rotDeg: 0 },
    uploadedPlanUrl: null,
    lastSync: null,
    isImportedCoordinateMode: false,
  };

  // Tier 1: live issues array takes precedence
  assert.deepEqual(
    buildingIssueCache.resolveBuildingIssueCounts({ ...baseBld, issues: sampleIssues, issueSummary: summary }),
    { totalIssues: 3, openIssues: 2, closedIssues: 1, hasLoadedIssues: true, isExactSummary: true }
  );

  // Tier 2: server issueSummary when issues[] not hydrated yet
  assert.deepEqual(
    buildingIssueCache.resolveBuildingIssueCounts({ ...baseBld, issueSummary: summary }),
    { totalIssues: 3, openIssues: 2, closedIssues: 1, hasLoadedIssues: false, isExactSummary: true }
  );

  // Tier 3: latestCloudPackageIssueCount fallback when summary not backfilled yet
  assert.deepEqual(
    buildingIssueCache.resolveBuildingIssueCounts({ ...baseBld, latestCloudPackageIssueCount: 30 }),
    { totalIssues: 30, openIssues: 30, closedIssues: 0, hasLoadedIssues: false, isExactSummary: false }
  );

  // Tier 4: empty building
  assert.deepEqual(
    buildingIssueCache.resolveBuildingIssueCounts(baseBld),
    { totalIssues: 0, openIssues: 0, closedIssues: 0, hasLoadedIssues: false, isExactSummary: true }
  );

  // isBuildingSummaryFresh
  assert.equal(buildingIssueCache.isBuildingSummaryFresh(baseBld), true);
  assert.equal(
    buildingIssueCache.isBuildingSummaryFresh({ ...baseBld, latestCloudPackageId: "pkg-99", issueSummary: summary }),
    true
  );
  assert.equal(
    buildingIssueCache.isBuildingSummaryFresh({ ...baseBld, latestCloudPackageId: "pkg-100", issueSummary: summary }),
    false
  );

  // 2. mapWithConcurrency preserves order and bounds concurrency
  let active = 0;
  let maxObserved = 0;
  const out = await buildingIssueCache.mapWithConcurrency([10, 20, 30, 40, 50, 60], 3, async (val) => {
    active++;
    if (active > maxObserved) maxObserved = active;
    await new Promise((r) => setTimeout(r, val === 10 ? 15 : 3));
    active--;
    return val * 2;
  });
  assert.deepEqual(out, [20, 40, 60, 80, 100, 120]);
  assert.equal(maxObserved <= 3, true);

  // 3. IndexedDB record save/load round-trip with createMemoryKvAdapter
  const memAdapter = localDb.createMemoryKvAdapter();
  const savedOk = await buildingIssueCache.saveCachedBuildingIssues(
    {
      schemaVersion: buildingIssueCache.BUILDING_CACHE_SCHEMA_VERSION,
      projectId: "proj-1",
      buildingId: "bld-1",
      savedAtUtc: "2026-12-04T12:00:00.000Z",
      lastPullUtc: "2026-12-04T12:00:00.000Z",
      seenPackageIds: ["pkg-99"],
      revision: 7,
      watermarkPackageId: "pkg-99",
      legacyTombstoneIds: ["removed-issue"],
      issues: sampleIssues,
      lastSync: null,
      issueSummary: summary,
    },
    memAdapter
  );
  assert.equal(savedOk, true);
  const loadedMap = await buildingIssueCache.loadAllCachedBuildingRecords(["bld-1", "bld-missing"], memAdapter);
  assert.equal(loadedMap.size, 1);
  assert.equal(loadedMap.get("bld-1")?.issues.length, 3);
  assert.equal(loadedMap.get("bld-1")?.lastPullUtc, "2026-12-04T12:00:00.000Z");
  assert.equal(loadedMap.get("bld-1")?.revision, 7);
  assert.equal(loadedMap.get("bld-1")?.watermarkPackageId, "pkg-99");
  assert.deepEqual(loadedMap.get("bld-1")?.legacyTombstoneIds, ["removed-issue"]);
  assert.equal(loadedMap.get("bld-1")?.issues[0].images[0].dataUrl, undefined);
  assert.equal(loadedMap.get("bld-1")?.issues[0].images[0].mediaUrl, "/api/issues/media?sig=sample");
  assert.equal(loadedMap.get("bld-1")?.issues[0].attachments[0].dataUrl, "data:application/pdf;base64,AA==");
  assert.equal(loadedMap.get("bld-1")?.issues[0].attachments[0].archivePackageId, "pkg-99");

  // 4. evaluateWizardGates passes step3Pass when issueSummary.totalIssues > 0
  const gateWithSummary = setupWizardLogic.evaluateWizardGates({
    ...baseBld,
    federatedModels: [{ id: "m1", name: "AR.ifc", sourceKind: "ifc", visible: true, elementCount: 10, discipline: "AR", versionTag: "V1", fileHash: "abc", sizeBytes: 100 }],
    ifcMeshCount: 10,
    setupState: {
      coordinateMode: "Shared",
      floorSourceMode: "auto_ifc",
      step1Confirmed: true,
      bimsyncSkipped: false,
      launched: false,
      issueSummary: summary,
    },
    issueSummary: summary,
  });
  assert.equal(gateWithSummary.step3Pass, true);

  // 5. listCloudWorkspace skips auth.admin.getUserById unless includeMemberProfiles: true
  let getUserByIdCalls = 0;
  const projectScopes = [];
  const buildChain = (rows, table) => {
    const res = { data: rows, error: null };
    const chain = {
      select() { return chain; },
      eq(column, value) {
        if (table === "projects" && column === "id") projectScopes.push(value);
        return chain;
      },
      in() { return chain; },
      ilike() { return chain; },
      order() { return chain; },
      limit() { return chain; },
      then(resolve) { return Promise.resolve(res).then(resolve); },
    };
    return chain;
  };
  const mockSvc = {
    from(table) {
      if (table === "projects") {
        return buildChain([
          { id: "proj-1", project_code: "11879", project_name: "T5", client: "INTEQC", status: "Active", team_members_json: [], created_at_utc: "2026-12-01T00:00:00Z", updated_at_utc: "2026-12-01T00:00:00Z" },
        ], table);
      }
      if (table === "buildings") {
        return buildChain([
          { id: "bld-1", project_id: "proj-1", building_code: "T5C", building_name: "Tower 5C", sort_order: 1, setup_state_json: { coordinateMode: "Shared", floorSourceMode: "auto_ifc", step1Confirmed: true, bimsyncSkipped: false, launched: true, issueSummary: summary }, origin_offset_json: {}, ifc_grid_axes_json: [], ifc_storeys_json: [], ifc_bounds_json: null, ifc_mesh_count: 5, ifc_unit_label: "m" },
        ]);
      }
      if (table === "project_members") {
        return buildChain([
          { id: "pm-1", project_id: "proj-1", user_id: "uid-1", email: "user@test.com", role: "TeamAdmin", display_name: "Stale Copy", created_at_utc: "2026-12-01T00:00:00Z", is_suspended: false },
        ]);
      }
      if (table === "cloud_building_models") return buildChain([]);
      if (table === "cloud_sync_packages") {
        return buildChain([{ building_id: "bld-1", package_id: "pkg-99", issue_count: 3, created_at_utc: "2026-12-04T12:00:00Z" }]);
      }
      return buildChain([]);
    },
    auth: {
      admin: {
        async getUserById() {
          getUserByIdCalls++;
          return { data: { user: { user_metadata: { bim_display_name: "BestBall" }, app_metadata: {} } }, error: null };
        },
      },
    },
  };

  const fastHubRes = await cloudWorkspaceStore.listCloudWorkspace(
    { userId: "uid-1", email: "user@test.com", isSuperAdmin: true },
    { supabaseOverride: mockSvc }
  );
  assert.equal(fastHubRes.ok, true);
  assert.equal(getUserByIdCalls, 0);
  assert.equal(fastHubRes.projects[0].buildings[0].issueSummary?.totalIssues, 3);
  assert.equal(fastHubRes.projects[0].buildings[0].latestCloudPackageId, "pkg-99");

  const fullProfileRes = await cloudWorkspaceStore.listCloudWorkspace(
    { userId: "uid-1", email: "user@test.com", isSuperAdmin: true, includeMemberProfiles: true, projectId: "proj-1" },
    { supabaseOverride: mockSvc }
  );
  assert.equal(fullProfileRes.ok, true);
  assert.equal(getUserByIdCalls, 1);
  assert.deepEqual(projectScopes, ["proj-1"]);
  assert.equal(fullProfileRes.projectMembers[0].displayName, "BestBall");
  assert.equal(fullProfileRes.projectMembers[0].profileDisplayName, "BestBall");
});

test("TrackAViewport federated model loading uses single-flight queue and avoids premature restored marks", () => {
  const trackASrc = fs.readFileSync(
    path.join(rootDir, "src/components/TrackAViewport.tsx"),
    "utf8"
  );
  assert.equal(trackASrc.includes("modelLoadQueueRunningRef"), true);
  assert.equal(trackASrc.includes("sceneSessionIdRef"), true);
  assert.equal(trackASrc.includes("deferredNoUrlThisPass"), true);
  assert.equal(trackASrc.includes("retryFailedModels"), true);
  assert.equal(trackASrc.includes("restoredModelIdsRef.current.add(mdl.id)"), false);
  assert.equal(trackASrc.includes("if (!cancelled) setLoadingMsg(\"\")"), false);
});

const tooltipPosition = loadTsModule("src/lib/tooltip-position.ts");

test("computeTooltipPosition flips vertically and clamps horizontally within viewport", () => {
  const viewport = { width: 1024, height: 768 };
  const tipSize = { width: 256, height: 90 };

  // 1. Normal bottom placement
  const normal = tooltipPosition.computeTooltipPosition(
    { top: 100, bottom: 128, left: 200, right: 280, width: 80, height: 28 },
    tipSize,
    viewport,
    { align: "left", side: "bottom" }
  );
  assert.deepEqual(normal, { top: 135, left: 200, resolvedSide: "bottom" });

  // 2. Flip from bottom to top when near bottom edge
  const flipUp = tooltipPosition.computeTooltipPosition(
    { top: 700, bottom: 728, left: 200, right: 280, width: 80, height: 28 },
    tipSize,
    viewport,
    { align: "left", side: "bottom" }
  );
  assert.deepEqual(flipUp, { top: 603, left: 200, resolvedSide: "top" });

  // 3. Flip from top to bottom when near top edge
  const flipDown = tooltipPosition.computeTooltipPosition(
    { top: 40, bottom: 68, left: 200, right: 280, width: 80, height: 28 },
    tipSize,
    viewport,
    { align: "left", side: "top" }
  );
  assert.deepEqual(flipDown, { top: 75, left: 200, resolvedSide: "bottom" });

  // 4. Horizontal right-edge clamp (align: left near right edge)
  const clampRight = tooltipPosition.computeTooltipPosition(
    { top: 200, bottom: 228, left: 900, right: 980, width: 80, height: 28 },
    tipSize,
    viewport,
    { align: "left", side: "bottom" }
  );
  assert.deepEqual(clampRight, { top: 235, left: 760, resolvedSide: "bottom" });

  // 5. Horizontal left-edge clamp (align: right near left edge)
  const clampLeft = tooltipPosition.computeTooltipPosition(
    { top: 200, bottom: 228, left: 20, right: 100, width: 80, height: 28 },
    tipSize,
    viewport,
    { align: "right", side: "bottom" }
  );
  assert.deepEqual(clampLeft, { top: 235, left: 8, resolvedSide: "bottom" });

  // 6. Center alignment clamping (near right edge and near left edge)
  const clampCenterRight = tooltipPosition.computeTooltipPosition(
    { top: 200, bottom: 228, left: 950, right: 1010, width: 60, height: 28 },
    tipSize,
    viewport,
    { align: "center", side: "bottom" }
  );
  assert.deepEqual(clampCenterRight, { top: 235, left: 760, resolvedSide: "bottom" });

  const clampCenterLeft = tooltipPosition.computeTooltipPosition(
    { top: 200, bottom: 228, left: 10, right: 70, width: 60, height: 28 },
    tipSize,
    viewport,
    { align: "center", side: "bottom" }
  );
  assert.deepEqual(clampCenterLeft, { top: 235, left: 8, resolvedSide: "bottom" });
});

const clashXml = loadTsModule("src/lib/clash-xml-parser.ts", { "./bimsync-exporter": bimsyncExporter });
const clashMatrix = fs.readFileSync(path.join(rootDir, "tests/fixtures/ITG_T5C_ClashTests.xml"), "utf8");
const matcher = loadTsModule("src/lib/clash-selection-matcher.ts", {
  "./model-manager-utils": modelManagerUtils,
});
const geometry = loadTsModule("src/lib/clash-geometry.ts", {
  three: Three,
  "./coord-3d": coord3d,
  "./clash-selection-matcher": matcher,
});

const clashIssues = loadTsModule("src/lib/clash-workspace.ts");

test("migration 015 owns team metadata and restricts the atomic update to service_role", () => {
  const sql = fs.readFileSync(path.join(rootDir, "supabase/migrations/015_unified_cloud_team_directory.sql"), "utf8");
  for (const column of ["directory_role", "department", "discipline_code"]) {
    assert.match(sql, new RegExp(`ADD COLUMN IF NOT EXISTS ${column} text NOT NULL DEFAULT ''`, "i"));
  }
  for (const column of ["role_presets_json", "clash_auto_assign_rules_json"]) {
    assert.match(sql, new RegExp(`ADD COLUMN IF NOT EXISTS ${column} jsonb NOT NULL DEFAULT '\\[\\]'`, "i"));
  }
  assert.match(sql, /WHERE member\.project_id = p_project_id AND NOT member\.is_suspended/i);
  assert.match(sql, /lower\(member\.email\) = lower\(change->>'email'\)/i);
  assert.match(sql, /REVOKE ALL ON FUNCTION .* FROM PUBLIC, anon, authenticated/i);
  assert.match(sql, /GRANT EXECUTE ON FUNCTION .* TO service_role/i);
  assert.doesNotMatch(sql, /\bDELETE\s+FROM|\bSET\s+role\s*=/i);
});

test("Cloud project directory drives mention and assignment pickers even when a legacy name differs", () => {
  const projectMembers = [
    { id: "1", projectId: "project", email: "OWNER@example.test", displayName: "Thanakorn Boonlar", department: "BIM",
      directoryRole: "BIM Coordinator", disciplineCode: "BIM", role: "TeamAdmin" },
    { id: "2", projectId: "project", email: "removed@example.test", displayName: "Suspended", isSuspended: true },
  ];
  const teamMembers = [
    { email: "owner@example.test", displayName: "ธนกร บุญหล้า", role: "Old role" },
    { displayName: "ธนกร บุญหล้า" },
    { email: "legacy@example.test", displayName: "Former member" },
  ];
  const common = { projectId: "project", projectMembers, teamMembers, cloudAuthoritative: true };
  const mention = mentionDirectory.buildMentionDirectory({ ...common, loadedProfiles: new Map([["1", "Old profile"]]) });
  assert.deepEqual(mention.members.map((row) => [row.displayName, row.role, row.department, row.disciplineCode]),
    [["Thanakorn Boonlar", "BIM Coordinator", "BIM", "BIM"]]);
  assert.deepEqual(mention.aliasNames, ["ธนกร บุญหล้า"]);
  const picker = clashIssues.buildMemberPickerOptions({ ...common,
    existingIssues: [{ assignee: "ธนกร บุญหล้า", watchers: ["Former member"] }] });
  assert.deepEqual(picker.map((row) => row.label), ["Thanakorn Boonlar"]);
});

test("Cloud team directory accepts Web and Desktop members for GET, gates PUT on admins, and falls back on pre-015", async () => {
  const projectId = "8aefbfac-9f8b-4eba-a53b-a0d9eb5c2e06";
  let migrationReady = true;
  const writes = [];
  const project = { id: projectId, role_presets_json: [{ role: "Coordinator", code: "BIM" }],
    clash_auto_assign_rules_json: [{ id: "1", pattern: "MEP" }] };
  const members = [
    { id: "1", project_id: projectId, email: "owner@example.test", display_name: "Owner", role: "TeamAdmin", is_suspended: false, directory_role: "Coordinator" },
    { id: "2", project_id: projectId, email: "member@example.test", display_name: "Member", role: "Assignee", is_suspended: false },
    { id: "3", project_id: projectId, email: "suspended@example.test", display_name: "Suspended", role: "Assignee", is_suspended: true },
  ];
  const svc = {
    from(table) {
      let columns = "";
      let rows = table === "projects" ? [project] : table === "project_members" ? members : [{ email: "member@example.test" }];
      const result = () => !migrationReady && /role_presets_json|directory_role/.test(columns)
        ? { error: { code: "42703" }, data: null }
        : { error: null, data: rows.map((row) =>
            Object.fromEntries(columns.split(",").map((column) => [column, row[column]]))) };
      return {
        select(value) { columns = value; return this; },
        eq(field, value) { rows = rows.filter((row) => row[field] === value); return this; },
        order() { return this; },
        range(from, to) { rows = rows.slice(from, to + 1); return this; },
        async maybeSingle() { const value = result(); return { ...value, data: value.data?.[0] ?? null }; },
        then(resolve) { return Promise.resolve(result()).then(resolve); },
      };
    },
    async rpc(name, params) {
      assert.equal(name, "fn_update_cloud_team_directory");
      if (!migrationReady) return { error: { code: "PGRST202" }, data: null };
      writes.push(params);
      return { error: null, data: true };
    },
  };
  const store = loadTsModule("src/lib/cloud-team-directory.ts", { "./auth-rbac": authRbac, "./clash-dedup": dedup });
  const authorize = (desktop) => async (request, options) => {
    assert.equal(options.projectId, projectId);
    const header = request.headers.get(desktop ? "X-BIM-Desktop-Token" : "Authorization");
    if (!header) return { ok: false, status: 401, error: "Unauthorized" };
    const role = header.endsWith("admin") ? "TeamAdmin" : "Assignee";
    if (options.minRole === "admin" && role !== "TeamAdmin") return { ok: false, status: 403, error: "Forbidden" };
    return { ok: true, user: desktop ? { projectRoles: [{ projectId, role }] } : { projectRole: role } };
  };
  const route = loadTsModule("src/app/api/cloud-sync/team-directory/route.ts", {
    "next/server": { NextResponse: { json: (body, init) => Response.json(body, init) } },
    "@/lib/desktop-auth-store": { authenticateDesktopSyncRequest: authorize(true) },
    "@/lib/server-auth": { authenticateWebRequest: authorize(false) },
    "@/lib/supabase": { createServiceSupabase: () => svc },
    "@/lib/cloud-team-directory": store,
  });
  const request = (header, token, input) => ({
    nextUrl: new URL(`https://portal.example.test/api/cloud-sync/team-directory?projectId=${projectId}`),
    headers: new Headers(header ? { [header]: token } : undefined),
    json: async () => ({ projectId, ...input }),
  });
  assert.equal((await route.GET(request())).status, 401);
  for (const header of ["Authorization", "X-BIM-Desktop-Token"]) {
    const result = await route.GET(request(header, "member"));
    assert.equal(result.status, 200);
    const body = await result.json();
    assert.equal(body.canEdit, false);
    assert.deepEqual(body.members.map(({ displayName, isAdmin }) => [displayName, isAdmin]), [["Member", true], ["Owner", true]]);
    assert.equal(body.rolePresets[0].role, "Coordinator");
    assert.equal(body.autoAssignRules[0].pattern, "MEP");
    assert.equal((await route.PUT(request(header, "member"))).status, 403);
    assert.equal((await route.PUT(request(header, "admin", { members: [{
      email: " OWNER@example.test ", role: "Watcher", directoryRole: "Engineer", isAdmin: false,
    }], autoAssignRules: [] }))).status, 200);
    assert.deepEqual(writes.at(-1).p_members, [{ email: "owner@example.test", directoryRole: "Engineer" }]);
    assert.deepEqual(writes.at(-1).p_rules, []);
  }
  migrationReady = false;
  const fallback = await (await route.GET(request("Authorization", "admin"))).json();
  assert.equal(fallback.schemaReady, false);
  assert.equal(fallback.canEdit, false);
  assert.equal(fallback.members.length, 2);
  assert.equal((await route.PUT(request("Authorization", "admin"))).status, 409);
  assert.equal(writes.length, 2);
});

const rolePresetsHelper = loadTsModule("src/lib/role-presets.ts");

test("role-presets merges standard + project presets, collects DB departments/codes, and appends custom presets", () => {
  const projectPresets = [
    { group: "2. Custom", role: "Process Engineer", department: "ฝ่ายวิศวกรรมกระบวนการ (PROC)", code: "proc", isCore: false },
    { group: "1. Core", role: "Mechanical Engineer", department: "Custom ME Dept (ME)", code: "ME", isCore: true },
  ];
  const merged = rolePresetsHelper.mergeRolePresets(projectPresets);
  assert.equal(merged[0].role, "Process Engineer");
  assert.equal(merged[0].code, "PROC");
  assert.equal(rolePresetsHelper.findRolePreset("Mechanical Engineer", merged)?.department, "Custom ME Dept (ME)");
  assert.equal(rolePresetsHelper.findRolePreset("BIM Modelor", merged)?.role, "BIM Modeler");
  assert.equal(rolePresetsHelper.findRolePreset("Site Engineer", merged)?.code, "SITE");
  assert.equal(rolePresetsHelper.findRolePreset("Plumbing / Sanitary Engineer", merged)?.code, "SN");

  const dbMembers = [
    { directoryRole: "Refrigeration Lead", department: "ฝ่ายทำความเย็น (REF)", disciplineCode: "ref" },
    { directoryRole: "Process Engineer", department: "ฝ่ายวิศวกรรมกระบวนการ (PROC)", disciplineCode: "PROC" },
  ];
  const depts = rolePresetsHelper.collectDepartmentOptions(dbMembers, projectPresets, [
    "ฝ่ายทำความเย็น (REF)",
    "Cross-Project Safety (HSE)",
  ]);
  assert.equal(depts[0], "ฝ่ายทำความเย็น (REF)");
  assert.equal(depts[1], "ฝ่ายวิศวกรรมกระบวนการ (PROC)");
  assert.equal(depts[2], "Custom ME Dept (ME)");
  assert.equal(depts[3], "Cross-Project Safety (HSE)");
  assert.equal(depts.filter((d) => d.toLowerCase() === "ฝ่ายทำความเย็น (ref)").length, 1);

  const codes = rolePresetsHelper.collectDisciplineCodeOptions(dbMembers, projectPresets);
  assert.equal(codes[0], "REF");
  assert.equal(codes[1], "PROC");
  assert.ok(codes.includes("SN"));
  assert.ok(codes.includes("EE"));
  assert.ok(codes.includes("ME"));

  assert.equal(rolePresetsHelper.inferCodeForDepartment("ฝ่ายทำความเย็น (REF)", dbMembers, merged), "REF");
  assert.equal(rolePresetsHelper.inferCodeForDepartment("ฝ่ายควบคุมคุณภาพ (QAQC)", [], merged), "QAQC");
  assert.equal(rolePresetsHelper.inferDisciplineCodeFromRole("Utility Engineer", "Utility (UTIL)"), "UTIL");

  const appended = rolePresetsHelper.appendCustomRolePreset(projectPresets, {
    role: "HSE Officer",
    department: "ฝ่ายความปลอดภัย (HSE)",
    code: "hse",
  });
  assert.equal(appended[0].role, "HSE Officer");
  assert.equal(appended[0].code, "HSE");
  const updatedExisting = rolePresetsHelper.appendCustomRolePreset(appended, {
    role: "hse officer",
    department: "Safety Department (HSE)",
    code: "HSE",
  });
  assert.equal(updatedExisting.filter((p) => p.role.toLowerCase() === "hse officer").length, 1);
  assert.equal(updatedExisting.find((p) => p.role.toLowerCase() === "hse officer")?.department, "Safety Department (HSE)");
});

test("ITG T5C real test matrix preserves units, selection sets, flags and CT23 repair", () => {
  const p = clashXml.parseClashXml(clashMatrix);
  assert.equal(p.mode, "test_definitions");
  assert.equal(p.tests.length, 24);
  assert.equal(p.selectionSets.length, 15);
  assert.equal(p.sourceUnits, "ft");
  assert.ok(Math.abs(p.tests[0].toleranceMeters * 1000 - 5) < 1e-6);
  const beam = p.selectionSets.find((s) => s.name === "STR_Beam");
  assert.equal(beam.conditions.find((c) => c.flags === 432).negated, true);
  assert.equal(beam.conditions.find((c) => c.flags === 464).logicalOp, "OR");
  const ct23 = p.tests.find((t) => t.name.startsWith("CT23"));
  assert.deepEqual(p.warnings, [
    {
      testGuid: ct23.guid,
      code: "LEFT_EQUALS_RIGHT",
      suggestedRightLocator: ct23.leftLocator.replace("MEP_CableTray", "MEP_Conduit"),
    },
  ]);
  assert.equal(clashXml.parseClashXml(clashMatrix).tests[0].guid, p.tests[0].guid);
  assert.throws(() => clashXml.parseClashXml("<exchange/>"));
});

test("XML report ZIP retains group, source GUIDs, element IDs, pin, status and local image", async () => {
  const xml =
    '<exchange units="mm"><batchtest name="B"><clashtests><clashtest name="CT" guid="t"><clashresults><clashgroup name="Group" guid="g"><clashresults><clashresult name="C" guid="c" status="approved" href="job_files/a.jpg" distance="-5"><clashpoint><pos3f x="1000" y="0" z="-2000"/></clashpoint><gridlocation>A-1</gridlocation><clashobjects><clashobject><objectattribute><name>Element ID</name><value>123</value></objectattribute><pathlink><node>a.rvt</node><node>Wall</node></pathlink></clashobject></clashobjects></clashresult></clashresults></clashgroup></clashresults></clashtest></clashtests></batchtest></exchange>';
  const zip = new JSZip();
  zip.file("dir/job.xml", xml);
  zip.file("dir/job_files/a.jpg", Buffer.from([255, 216, 255]));
  const bytes = await zip.generateAsync({ type: "arraybuffer" });
  const p = await clashXml.importClashExchange({ name: "report.zip", arrayBuffer: async () => bytes });
  assert.equal(p.mode, "clash_report");
  const [r] = p.reportItems;
  assert.deepEqual(r.pointMeters, { x: 1, y: 0, z: -2 });
  assert.equal(r.penetrationMeters, 0.005);
  assert.equal(r.status, "Approved");
  assert.equal(r.sides[0].elementId, 123);
  assert.equal(r.gridLocation, "A-1");
  assert.equal(r.groupGuid, "g");
  assert.equal(r.beforeImage, "data:image/jpeg;base64,/9j/");
  assert.equal(dedup.clashReference("CT", r), "clash:t:c");
  assert.equal(dedup.clashReference("CT", r, true), "clash-group:t:g");
});

test("same-named Navisworks report groups keep their own GUID, point, image, and child membership", () => {
  const groupName = "ท่อ ชนกับ ผนัง";
  const xml = (withGuids) => `<exchange><batchtest><clashtests><clashtest name="CT" guid="t"><clashresults>
    <clashgroup name="${groupName}" ${withGuids ? 'guid="g1"' : ""} href="first.jpg">
      <clashpoint><pos3f x="1" y="0" z="0" /></clashpoint>
      <clashresults><clashresult name="First" guid="c1" /></clashresults>
    </clashgroup>
    <clashgroup name="${groupName}" ${withGuids ? 'guid="g2"' : ""} href="second.jpg">
      <clashpoint><pos3f x="2" y="0" z="0" /></clashpoint>
      <clashresults><clashresult name="Second" guid="c2" /></clashresults>
    </clashgroup>
  </clashresults></clashtest></clashtests></batchtest></exchange>`;

  for (const withGuids of [true, false]) {
    const input = xml(withGuids);
    const parsed = clashXml.parseClashXml(input);
    const guids = parsed.reportGroups.map(({ guid }) => guid);
    assert.equal(new Set(guids).size, 2);
    assert.deepEqual(parsed.reportItems.map(({ groupGuid }) => groupGuid), guids);
    assert.deepEqual(clashXml.parseClashXml(input).reportGroups.map(({ guid }) => guid), guids);
    if (withGuids) assert.deepEqual(guids, ["g1", "g2"]);

    const second = parsed.reportItems[1];
    const groups = [{ ...parsed.reportGroups[1], testGuid: "other-test" }, ...parsed.reportGroups];
    const meta = clashXml.findClashReportGroup(groups, second.testGuid, second.groupGuid, second.groupName);
    assert.deepEqual(meta.pointMeters, { x: 2, y: 0, z: 0 });
    assert.equal(meta.imageHref, "second.jpg");
    assert.equal(clashXml.findClashReportGroup(groups, "t", "unknown-guid", groupName), undefined);
    assert.equal(clashXml.findClashReportGroup(groups, "t", undefined, groupName), parsed.reportGroups[0]);
  }
});

test("identical GUID-less sibling groups and their individual clashes still receive independent identities", () => {
  const group = '<clashgroup name="ท่อ ชนกับ ผนัง"><clashresults><clashresult name="Same" /></clashresults></clashgroup>';
  const xml = `<exchange><batchtest><clashtests><clashtest name="CT" guid="t"><clashresults>
    ${group}${group}
  </clashresults></clashtest></clashtests></batchtest></exchange>`;
  const { reportGroups, reportItems } = clashXml.parseClashXml(xml);
  assert.equal(new Set(reportGroups.map(({ guid }) => guid)).size, 2);
  assert.equal(new Set(reportItems.map(({ id }) => id)).size, 2);
  const refs = reportItems.flatMap((row) => [dedup.clashReference("CT", row), dedup.clashReference("CT", row, true)]);
  assert.equal(new Set(refs).size, 4);
  assert.ok(refs.every(dedup.isStructuredClashReference));
});

test("real IFC category rules distinguish structural, architectural and MEP selections", () => {
  const { selectionSets } = clashXml.parseClashXml(clashMatrix);
  const cases = [
    ["STR_Foundation", "IFCPILE", "Pile", "ST"],
    ["STR_Beam", "IFCBEAM", "B1", "ST"],
    ["STR_Column", "IFCCOLUMN", "C1", "ST"],
    ["STR_Slab", "IFCSLAB", "F2", "ST"],
    ["ARC_Ceiling", "IFCCOVERING", "CLG", "AR"],
    ["ARC_Wall", "IFCWALLSTANDARDCASE", "W", "AR"],
    ["ARC_Door", "IFCDOOR", "D1", "AR"],
    ["ARC_FloorFinish", "IFCSLAB", "Floor", "AR"],
    ["MEP_Duct", "IFCDUCTSEGMENT", "D", "HVAC"],
    ["MEP_Pipe", "IFCPIPEFITTING", "Elbow", "SN"],
    ["MEP_Pipe", "IFCFLOWSEGMENT", "Sanitary Pipe", "SN"],
    ["MEP_Pipe", "IFCFLOWSEGMENT", "Chilled Water Pipe", "ME"],
    ["MEP_Pipe", "IFCFLOWSEGMENT", "Combined Sanitary & Fire Pipe", "SN+FP"],
    ["MEP_Pipe", "IFCFLOWSEGMENT", "Mechanical Process Pipe", "ME+PROC"],
    ["MEP_Conduit", "IFCCABLECARRIERSEGMENT", "Conduit", "EE"],
    ["MEP_Conduit", "IFCCABLECARRIERSEGMENT", "Conduit Combo", "ME+EE"],
    ["MEP_Conduit", "IFCCABLECARRIERSEGMENT", "Conduit Variant", "MEP_EE"],
    ["ARC_FloorFinish", "IFCSLAB", "Floor", "AR+ID"],
    ["MEP_CableTray", "IFCCABLECARRIERFITTING", "Tray", "EE"],
    ["MEP_Equipment", "IFCELECTRICDISTRIBUTIONBOARD", "Panel", "EE"],
    ["MEP_Lighting", "IFCLIGHTFIXTURE", "Light", "EE"],
  ];
  const ok = (set, ifcType, name, discipline) =>
    matcher.matchesSelection(
      selectionSets.find((s) => s.name === set),
      { ifcType, name },
      discipline,
    );
  for (const c of cases) assert.ok(ok(...c), c[0]);
  assert.equal(ok("STR_Slab", "IFCSLAB", "F1", "ST"), false);
  assert.equal(ok("STR_Beam", "IFCBEAM", "gj", "ST"), false);
  assert.equal(ok("STR_Beam", "IFCBEAM", "gj sb", "ST"), true);
  assert.equal(ok("MEP_Conduit", "IFCCABLECARRIERFITTING", "Tray", "EE"), false);
  assert.equal(ok("ARC_FloorFinish", "IFCSLAB", "Floor", "ST"), false);
});

test("triangle contact rejects AABB false positives, includes transverse and coplanar hits", () => {
  const { Triangle, Vector3 } = Three;
  const triangle = (...p) => new Triangle(...p.map((a) => new Vector3(...a)));
  const a = triangle([0, 0, 0], [3, 0, 0], [0, 3, 0]);
  assert.ok(geometry.triangleContact(a, triangle([1, 1, -1], [1, 1, 1], [1, 2, 1])));
  assert.ok(geometry.triangleContact(a, triangle([0.2, 0.2, 0], [0.7, 0.2, 0], [0.2, 0.7, 0])));
  assert.equal(geometry.triangleContact(a, triangle([2, 2, 0], [3, 2, 0], [2, 3, 0])), null);
  assert.ok(geometry.triangleContact(a, triangle([0, 0, 0.1], [1, 0, 0.1], [0, 1, 0.1]), 0.11));
});

test("worker geometry keeps equal express IDs in different models, enriches pin and groups transitively", () => {
  const mk = (modelId, type, coords) => ({
    modelId,
    modelName: modelId,
    discipline: "ST",
    positions: Float32Array.from(coords.flat()),
    indices: Uint32Array.from([0, 1, 2]),
    elementRanges: [
      {
        expressId: 1,
        revitElementId: "42",
        name: "x",
        ifcType: type,
        indexStart: 0,
        indexCount: 3,
        boundsMin: { x: 0, y: 0, z: -1 },
        boundsMax: { x: 3, y: 3, z: 1 },
      },
    ],
  });
  const [a, b] = ["Walls", "Pipes"].map((value) => ({
    name: value,
    locator: value,
    conditions: [{ value, test: "equals", property: "Category", logicalOp: "AND", negated: false }],
  }));
  const ctx = {
    batches: [
      mk("a", "IFCWALL", [
        [0, 0, 0],
        [3, 0, 0],
        [0, 3, 0],
      ]),
      mk("b", "IFCPIPESEGMENT", [
        [1, 1, -1],
        [1, 1, 1],
        [1, 2, 1],
      ]),
    ],
    anchor: { x: 10, y: 0, z: 0 },
    origin: { x: 1, y: 0, z: 0, rotDeg: 0 },
    storeys: [{ name: "L1", elevationMeters: 0 }],
    grids: [],
  };
  const progress = [];
  const [r] = geometry.runClashTest(
    { guid: "t", testType: "hard", leftLocator: "Walls", rightLocator: "Pipes", toleranceMeters: 0 },
    [a, b],
    ctx,
    (n) => progress.push(n),
  );
  assert.equal(r.pointMeters.x, 12);
  assert.equal(r.level, "L1");
  assert.equal(progress.at(-1), 100);
  const rows = [0, 1.4, 2.8].map((x, i) => ({ ...r, id: String(i), pointMeters: { x, y: 0, z: 0 } }));
  for (const m of ["Level + Grid", "Side A Element", "Proximity"])
    assert.equal(geometry.groupClashes(rows, m).size, 1);
  assert.equal(geometry.groupClashes(rows, "Ungrouped").size, 3);
});

test("duplicate guard recognizes Desktop references, both sides and exact 0.5m boundary; tombstones survive later packages", () => {
  const refs = [
    { role: "SideA", elementId: 1, model: "a.rvt" },
    { role: "SideB", elementId: 2, model: "b.rvt" },
  ];
  const issue = {
    id: "i",
    sourceType: "Clash",
    sourceReference: "Clash/t/c",
    elementRefs: refs,
    pinMetersX: 0,
    pinMetersY: 0,
    pinMetersZ: 0,
  };
  assert.equal(dedup.clashGuard("clash:t:c", [], undefined, [issue], []).duplicate, issue);
  const g = (r, z) => dedup.clashGuard("other", r, { x: 0, y: 0, z }, [issue], []).duplicate;
  assert.equal(g(refs, 0.5), issue);
  assert.equal(g(refs, 0.5001), undefined);
  assert.equal(g(refs.slice(0, 1), 0), undefined);
  const summary = issueSnapshotMerge.mergeSourceHistory(null, [issue], {
    summary: {},
    deletedIssueIds: ["i"],
  });
  const later = issueSnapshotMerge.mergeSourceHistory(summary, [], { summary: {}, deletedIssueIds: [] });
  assert.equal(
    dedup.clashGuard("clash:t:c", [], undefined, [], later.deletedSourceTombstones).tombstone.issueId,
    "i",
  );
});

test("structured group and clash references remain independent at the same or nearby pins", () => {
  const refs = [
    { role: "SideA", elementId: 1, model: "a.rvt" },
    { role: "SideB", elementId: 2, model: "b.rvt" },
  ];
  const base = { elementRefs: refs, pinMetersX: 0, pinMetersY: 0, pinMetersZ: 0 };
  const candidates = [
    { id: "group-a", sourceReference: "ClashGroup/t/g1" },
    { id: "group-b", sourceReference: "clash-group:t:g2" },
    { id: "clash-a", sourceReference: "Clash/t/c1" },
    { id: "clash-b", sourceReference: "clash:t:c2" },
    { id: "other-test", sourceReference: "clash:t2:c1" },
  ];
  for (const candidate of candidates) {
    assert.equal(dedup.isStructuredClashReference(candidate.sourceReference), true);
    for (const issue of candidates) {
      const stored = { ...base, ...issue };
      const point = { x: candidate.id.startsWith("group") || issue.id.startsWith("group") ? 0 : 0.1, y: 0, z: 0 };
      const { duplicate } = dedup.clashGuard(candidate.sourceReference, refs, point, [stored], []);
      assert.equal(duplicate, candidate.id === issue.id ? stored : undefined, `${candidate.id} vs ${issue.id}`);
    }
  }

  const legacy = { ...base, id: "legacy", sourceReference: "clash-web:CT:a:b" };
  const exact = { ...base, ...candidates[2] };
  const point = { x: 0.1, y: 0, z: 0 };
  assert.equal(dedup.isStructuredClashReference(legacy.sourceReference), false);
  assert.equal(dedup.clashGuard("clash:t:c1", refs, point, [legacy, exact], []).duplicate, exact);
  assert.equal(dedup.clashGuard(legacy.sourceReference, refs, point, [exact], []).duplicate, exact);
  assert.equal(dedup.clashGuard("clash:t:c1", refs, point, [legacy], []).duplicate, legacy);
  const deleted = [{ issueId: "group-a", sourceReference: "ClashGroup/t/g1" }];
  assert.equal(dedup.clashGuard("clash-group:t:g1", refs, point, [], deleted).tombstone, deleted[0]);
  assert.equal(dedup.clashGuard("clash:t:c1", refs, point, [], deleted).tombstone, undefined);
});

test("Master Issues totals count group and individual issues once without adding clash rows", () => {
  const tests = [{ guid: "t1", name: "CT1" }, { guid: "t2", name: "CT2" }];
  const sides = [{ key: "a:1", elementId: 1, model: "a" }, { key: "b:2", elementId: 2, model: "b" }];
  const at = (id, testGuid, x) => ({ id, guid: id, testGuid, sides, status: "New", pointMeters: { x, y: 0, z: 0 } });
  const rows = [at("c1", "t1", 0), at("c2", "t1", 0), at("c3", "t1", 10), at("c4", "t1", 10.1)];
  const issue = (id, sourceReference, x) => ({ id, sourceReference, elementRefs: dedup.sideRefs({ sides }), pinMetersX: x, pinMetersY: 0, pinMetersZ: 0 });
  const issues = [
    issue("ISSUE-031", "ClashGroup/t1/g1", 0),
    issue("ISSUE-032", "clash:t1:c1", 0),
    issue("ISSUE-033", "clash-web:CT1:a:b", 10),
    issue("ISSUE-034", "clash-group:t2:g1", 0),
    issue("ISSUE-035", "clash-group:elsewhere:g1", 0),
  ];
  const counts = dedup.countLinkedClashIssues(tests, rows, [...issues, issues[0]]);
  const tableRows = clashMasterSort.buildClashTestRows(tests, rows, counts);
  assert.deepEqual([...counts], [["t1", 3], ["t2", 1]]);
  assert.deepEqual(tableRows.map(({ links, counts }) => [links, counts.total]), [[3, 4], [1, 0]]);
  assert.equal(dedup.countLinkedClashIssues(tests, [...rows, at("c5", "t2", 10)], issues).get("t1"), 2);
});

test("new clash issues allocate sequential labels and round-trip Before JPEG, meters and deletion provenance", async () => {
  const pose = {
    isPerspective: true,
    fov: 45,
    posX: 1,
    posY: 2,
    posZ: 3,
    dirX: 1,
    dirY: 0,
    dirZ: 0,
    upX: 0,
    upY: 0,
    upZ: 1,
  };
  const capture = { image: "data:image/jpeg;base64,/9j/", cameraPose: pose };
  const make = () =>
    clashIssues.newSpatialIssue({ x: 1, y: 2, z: 3 }, capture, {
      sourceType: "Clash",
      sourceReference: "clash:29aa00e3-77ef-4efd-801e-592f7a1f4177:79c8c246-08cd-41b2-ae77-3ee7d89344bc",
      clashTestName: "CT",
    });
  const [a, b] = clashIssues.assignDisplayIds([{ displayId: "ISSUE-009" }], [make(), make()], "Writer");
  assert.deepEqual([a.displayId, b.displayId], ["ISSUE-010", "ISSUE-011"]);
  const deleted = {
    issueId: b.id,
    sourceType: "Clash",
    sourceReference: "clash-group:t:g",
    deletedAtUtc: "2026-01-01T00:00:00Z",
    deletedBy: "Writer",
  };
  const zip = await JSZip.loadAsync(
    await bimsyncExporter.exportBimsyncArchive([a], {}, [], { deletedSourceTombstones: [deleted] }),
  );
  assert.match(await zip.file("sync-manifest.xml").async("string"), /<PinUnit>Meters<\/PinUnit>/);
  assert.match(
    await zip.file("sync-manifest.xml").async("string"),
    /<SourceReference>Clash\/29aa00e3-77ef-4efd-801e-592f7a1f4177\//,
  );
  const pkg = await bimsyncParser.parseBimsyncArchive(zip);
  assert.equal(pkg.issues[0].sourceReference, a.sourceReference);
  assert.equal(pkg.issues[0].sourceType, "Clash");
  assert.equal(pkg.issues[0].images[0].dataUrl, capture.image);
  assert.equal(pkg.issues[0].clashTestName, "CT");
  assert.deepEqual(pkg.deletedSourceTombstones, [deleted]);
  assert.deepEqual(pkg.deletedIssueIds, [b.id]);
});

test("Real Navisworks clash report XML splits Grid/Level, extracts pathlink/summary/comments/groups, pairs folder JPGs, and matches Definition testGuid", async () => {
  const reportXml = `<?xml version="1.0" encoding="UTF-8" ?>
  <exchange units="m">
    <batchtest name="Report" internal_name="Report" units="m">
      <clashtests>
        <clashtest name="CT03_STR_Beam vs MEP_Pipe" test_type="hard" tolerance="0.005" priority="1">
          <summary total="78" new="0" active="3" reviewed="3" approved="0" resolved="72"/>
          <clashresults>
            <clashgroup name="ท่อ ชนกับ คาน" guid="ae82a162-24d4-494f-a0c8-6e8a4174c96e" href="ITG_T5C_Combine_V26_files\\cd_2_0003.jpg" status="active" distance="-0.028">
              <resultstatus>Active</resultstatus>
              <clashpoint><pos3f x="2298.738" y="3080.594" z="0.264"/></clashpoint>
              <gridlocation>C.H-C.1 : ระดับฐานราก</gridlocation>
              <assignedto>Thanakorn Boonlar</assignedto>
              <clashobjects>
                <clashobject>
                  <objectattribute><name>Element ID</name><value>4674399</value></objectattribute>
                  <layer>ระดับพื้นชั้น 1</layer>
                  <pathlink><node>File</node><node>File</node><node>ITG_T5C_ST_ALL_V26.nwc</node><node>ระดับพื้นชั้น 1</node><node>Structural Framing</node><node>RC Rectangular Beam (On Ground)</node><node>GB2 350x700mm</node><node>RC Rectangular Beam (On Ground)</node><node>GB2</node></pathlink>
                  <smarttags><smarttag><name>Item Name</name><value>GB2</value></smarttag></smarttags>
                </clashobject>
              </clashobjects>
              <clashresults>
                <clashresult name="Clash85" guid="11111111-2222-3333-4444-555555555555" href="ITG_T5C_Combine_V26_files\\cd_2_0004.jpg" status="reviewed" distance="-0.072">
                  <clashpoint><pos3f x="2300.870" y="3078.385" z="0.270"/></clashpoint>
                  <gridlocation>C.H-C.1 : ระดับฐานราก</gridlocation>
                  <createddate><date year="2026" month="11" day="9" hour="5" minute="39" second="8"/></createddate>
                  <comments><comment user="Thanakorn Boonlar" status="new"><body>Reopened clash</body><createddate><date year="2026" month="11" day="17" hour="6" minute="9" second="5"/></createddate></comment></comments>
                  <clashobjects>
                    <clashobject>
                      <objectattribute><name>Element ID</name><value>4307810</value></objectattribute>
                      <layer>ระดับพื้นชั้น 1</layer>
                      <pathlink><node>File</node><node>File</node><node>ITG_T5C_ST_ALL_V26.nwc</node><node>ระดับพื้นชั้น 1</node><node>Structural Framing</node><node>RC Rectangular Beam (On Ground)</node><node>GB2 350x700mm</node></pathlink>
                    </clashobject>
                  </clashobjects>
                </clashresult>
              </clashresults>
            </clashgroup>
          </clashresults>
        </clashtest>
        <clashtest name="CT06_STR_Beam vs MEP_Lighting" test_type="hard" tolerance="0.005" priority="0">
          <summary total="0" new="0" active="0" reviewed="0" approved="0" resolved="0"/>
          <clashresults/>
        </clashtest>
      </clashtests>
    </batchtest>
  </exchange>`;

  const parsed = clashXml.parseClashXml(reportXml);
  assert.equal(parsed.mode, "clash_report");
  assert.equal(parsed.tests[0].summary.total, 78);
  assert.equal(parsed.tests[0].summary.resolved, 72);
  assert.equal(parsed.tests[1].priorityRank, 0);

  // Definition XML ("ITG_T5C_Combine_V26") and Report XML ("Report") must yield identical testGuid for CT06
  const defParsed = clashXml.parseClashXml(clashMatrix);
  const defCt06 = defParsed.tests.find((t) => t.name === "CT06_STR_Beam vs MEP_Lighting");
  const repCt06 = parsed.tests.find((t) => t.name === "CT06_STR_Beam vs MEP_Lighting");
  assert.ok(defCt06 && repCt06 && defCt06.guid === repCt06.guid);

  assert.equal(parsed.reportGroups.length, 1);
  const grp = parsed.reportGroups[0];
  assert.equal(grp.gridLocation, "C.H-C.1");
  assert.equal(grp.level, "ระดับฐานราก");
  assert.equal(grp.childCount, 1);
  assert.equal(grp.sides[0].category, "Structural Framing");
  assert.equal(grp.sides[0].family, "RC Rectangular Beam (On Ground)");
  assert.equal(grp.sides[0].typeName, "GB2 350x700mm");

  const [item] = parsed.reportItems;
  assert.equal(item.gridLocation, "C.H-C.1");
  assert.equal(item.level, "ระดับฐานราก");
  assert.equal(item.foundAt, "2026-11-09 05:39:08");
  assert.equal(item.comments.length, 1);
  assert.equal(item.comments[0].createdAt, "2026-11-17 06:09:05");

  // Multi-file folder pairing with backslash paths & mixed case
  const jpgBytes = Uint8Array.from([255, 216, 255]).buffer;
  const importedFolder = await clashXml.importClashFiles([
    { name: "ITG_T5C_Combine_V26.xml", webkitRelativePath: "Exported/ITG_T5C_Combine_V26.xml", text: async () => reportXml, arrayBuffer: async () => new TextEncoder().encode(reportXml).buffer },
    { name: "cd_2_0003.jpg", webkitRelativePath: "Exported/ITG_T5C_Combine_V26_files/CD_2_0003.JPG", arrayBuffer: async () => jpgBytes },
    { name: "cd_2_0004.jpg", webkitRelativePath: "Exported/ITG_T5C_Combine_V26_files/cd_2_0004.jpg", arrayBuffer: async () => jpgBytes },
  ]);
  assert.equal(importedFolder.reportGroups[0].beforeImage, "data:image/jpeg;base64,/9j/");
  assert.equal(importedFolder.reportItems[0].beforeImage, "data:image/jpeg;base64,/9j/");

  // ZIP pairing with backslash href inside nested folder for both group & child item
  const zip = new JSZip();
  zip.file("ReportPkg/report.xml", reportXml);
  zip.file("ReportPkg/ITG_T5C_Combine_V26_files/cd_2_0003.jpg", Buffer.from([255, 216, 255]));
  zip.file("ReportPkg/ITG_T5C_Combine_V26_files/cd_2_0004.jpg", Buffer.from([255, 216, 255]));
  const zipBytes = await zip.generateAsync({ type: "arraybuffer" });
  const importedZip = await clashXml.importClashExchange({ name: "report.zip", arrayBuffer: async () => zipBytes });
  assert.equal(importedZip.reportGroups[0].beforeImage, "data:image/jpeg;base64,/9j/");
  assert.equal(importedZip.reportItems[0].beforeImage, "data:image/jpeg;base64,/9j/");
});

test("clashModelMatches bridges underscore NWC vs hyphen IFC names without cross-matching wrong disciplines", () => {
  const loaded = [
    "ITG-T5C-EE-ALL-V26.ifc",
    "ITG-T5C-SN-ALL-V26.ifc",
    "ITG-T5C-AR-ALL-V26.ifc",
    "ITG-T5C-ST-ALL-V26.ifc",
  ];
  assert.equal(dedup.normalizeModelKey("ITG_T5C_ST_ALL_V26.nwc"), dedup.normalizeModelKey("ITG-T5C-ST-ALL-V26.ifc"));
  assert.equal(dedup.clashModelMatches("ITG_T5C_ST_ALL_V26.nwc", "ITG-T5C-ST-ALL-V26.ifc", loaded), true);
  assert.equal(dedup.clashModelMatches("ITG_T5C_ST_ALL_V26.nwc", "ITG-T5C-SN-ALL-V26.ifc", loaded), false);
  assert.equal(dedup.clashModelMatches("ITG_T5C_SN_ALL_V26.nwc", "ITG-T5C-SN-ALL-V26.ifc", loaded), true);
  // Renamed IFC fallback: only falls back when none of the loaded models match the Navisworks source name
  assert.equal(dedup.clashModelMatches("CustomRenamedModel.nwc", "AnyOther.ifc", ["AnyOther.ifc"]), true);
});

const cloudClashReportStore = loadTsModule("src/lib/cloud-clash-report-store.ts", {
  "./cloud-workspace-store": cloudWorkspaceStore,
  "./r2-storage": r2Storage,
  "./types": {},
});

test("Cloud clash report R2 keys, receipts, ZIP packaging, and persistence survive building updates cleanly", async () => {
  const key = r2Storage.buildClashReportR2Key("prj-1", "bld-1", "rep-123", "ITG_T5C_Combine_V26.zip");
  assert.equal(key, "clash-reports/prj-1/bld-1/rep-123-ITG_T5C_Combine_V26.zip");
  assert.equal(r2Storage.isValidClashReportR2Key(key, "prj-1", "bld-1", "rep-123", "ITG_T5C_Combine_V26.zip"), true);
  assert.equal(r2Storage.isValidClashReportR2Key("clash-reports/prj-1/../rep-123-x.zip", "prj-1", "bld-1", "rep-123", "ITG_T5C_Combine_V26.zip"), false);
  assert.equal(r2Storage.isValidClashReportR2Key(key, "prj-other", "bld-1", "rep-123", "ITG_T5C_Combine_V26.zip"), false);

  const receipt = r2Storage.signUploadReceipt(
    { scope: "clash_report", projectId: "prj-1", buildingId: "bld-1", storageKey: key, fileName: "ITG_T5C_Combine_V26.zip", packageId: "rep-123" },
    "secret-1"
  );
  assert.equal(
    r2Storage.verifyUploadReceipt(receipt, { scope: "clash_report", projectId: "prj-1", buildingId: "bld-1", storageKey: key, fileName: "ITG_T5C_Combine_V26.zip", packageId: "rep-123" }, "secret-1"),
    true
  );
  assert.equal(
    r2Storage.verifyUploadReceipt(receipt, { scope: "model", projectId: "prj-1", buildingId: "bld-1", storageKey: key, fileName: "ITG_T5C_Combine_V26.zip", packageId: "rep-123" }, "secret-1"),
    false
  );

  // Multi-file XML + JPG packaging round-trip
  const sampleXml = `<?xml version="1.0" encoding="UTF-8" ?>
  <exchange units="m"><batchtest name="Report" units="m"><clashtests><clashtest name="CT03_STR_Beam vs MEP_Pipe" tolerance="0.005" priority="1"><summary total="1" new="0" active="1" reviewed="0" approved="0" resolved="0"/><clashresults><clashgroup name="G1" guid="grp-1" href="ITG_files\\g1.jpg" status="active"><gridlocation>A-1 : L1</gridlocation><clashresults><clashresult name="C1" guid="c-1" href="ITG_files\\c1.jpg" status="active"><gridlocation>A-1 : L1</gridlocation><clashpoint><pos3f x="1" y="2" z="3"/></clashpoint></clashresult></clashresults></clashgroup></clashresults></clashtest></clashtests></batchtest></exchange>`;
  const jpgBytes = Uint8Array.from([255, 216, 255]).buffer;
  const packaged = await clashXml.packageClashFilesAsZip([
    { name: "ITG_T5C.xml", webkitRelativePath: "Rep/ITG_T5C.xml", text: async () => sampleXml, arrayBuffer: async () => new TextEncoder().encode(sampleXml).buffer },
    { name: "g1.jpg", webkitRelativePath: "Rep/ITG_files/g1.jpg", arrayBuffer: async () => jpgBytes },
    { name: "c1.jpg", webkitRelativePath: "Rep/ITG_files/c1.jpg", arrayBuffer: async () => jpgBytes },
  ]);
  assert.equal(packaged.fileName, "ITG_T5C.zip");
  assert.equal(packaged.imageCount, 2);
  const zipBuf = await packaged.blob.arrayBuffer();
  const unpacked = await clashXml.importClashExchange({ name: packaged.fileName, size: zipBuf.byteLength, arrayBuffer: async () => zipBuf });
  assert.equal(unpacked.reportGroups[0].beforeImage, "data:image/jpeg;base64,/9j/");
  assert.equal(unpacked.reportItems[0].beforeImage, "data:image/jpeg;base64,/9j/");

  // Cloud Clash Report store persistence & updateCloudBuilding preservation
  const tmpDir = fs.mkdtempSync(path.join(fs.realpathSync(process.env.TEMP || "/tmp"), "clash-cloud-test-"));
  try {
    const p = await cloudWorkspaceStore.createCloudProject(
      {
        projectCode: "P1",
        projectName: "Proj",
        client: "C",
        creatorUserId: "u1",
        creatorEmail: "thanakorn.boonlar@gmail.com",
        creatorDisplayName: "Ball",
      },
      { devDir: tmpDir, forceLocal: true }
    );
    const b = await cloudWorkspaceStore.createCloudBuilding(
      p.project.id,
      { buildingCode: "T5C", buildingName: "Tower 5C", floorCodes: ["L1"] },
      "Ball",
      { devDir: tmpDir, forceLocal: true }
    );
    cloudClashReportStore.writeLocalDevClashReportBytes(key, Buffer.from(zipBuf), tmpDir);
    assert.ok(cloudClashReportStore.readLocalDevClashReportBytes(key, tmpDir));
    assert.throws(() => cloudClashReportStore.resolveLocalClashReportPath("../bad.zip", tmpDir));

    const meta = {
      id: "rep-123",
      fileName: "ITG_T5C_Combine_V26.zip",
      storageKey: key,
      sizeBytes: zipBuf.byteLength,
      mode: "clash_report",
      batchName: "Report",
      testCount: 1,
      clashCount: 1,
      groupCount: 1,
      imageCount: 2,
      uploadedAtUtc: "2026-12-05T10:00:00Z",
      uploadedBy: "Ball",
    };
    const saved = await cloudClashReportStore.saveCloudClashReport(p.project.id, b.building.id, meta, "Ball", { devDir: tmpDir, forceLocal: true });
    assert.equal(saved.ok, true);

    // Unrelated updateCloudBuilding (e.g. updating issueSummary) must preserve clashReport
    await cloudWorkspaceStore.updateCloudBuilding(
      p.project.id,
      b.building.id,
      { issueSummary: { totalIssues: 5, openIssues: 3, closedIssues: 2 } },
      "Ball",
      { devDir: tmpDir, forceLocal: true }
    );

    const loaded = await cloudClashReportStore.getCloudClashReport(p.project.id, b.building.id, { devDir: tmpDir, forceLocal: true });
    assert.equal(loaded.ok, true);
    assert.equal(loaded.report?.id, "rep-123");
    assert.equal(loaded.report?.storageKey, key);
    assert.match(loaded.downloadUrl || "", /\/api\/cloud-clash-reports\?/);

    const del = await cloudClashReportStore.deleteCloudClashReport(p.project.id, b.building.id, "Ball", { devDir: tmpDir, forceLocal: true });
    assert.equal(del.ok, true);
    assert.equal(del.deletedStorageKey, key);
    cloudClashReportStore.deleteLocalDevClashReportBytes(key, tmpDir);
    assert.equal(cloudClashReportStore.readLocalDevClashReportBytes(key, tmpDir), null);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("buildMemberPickerOptions merges active project members, team directory, and DB assignees/watchers", () => {
  const options = clashIssues.buildMemberPickerOptions({
    projectId: "proj-1",
    projectMembers: [
      {
        id: "pm-1",
        projectId: "proj-1",
        email: "somchai@bim.co",
        displayName: "Somchai",
        directoryRole: "BIM Lead",
        providerHint: "google",
        role: "Admin",
        status: "Active",
      },
      {
        id: "pm-2",
        projectId: "proj-1",
        email: "suspended@bim.co",
        displayName: "SuspendedUser",
        providerHint: "google",
        role: "Editor",
        status: "Active",
        isSuspended: true,
      },
      {
        id: "pm-3",
        projectId: "proj-1",
        email: "acct-suspended@bim.co",
        displayName: "AcctSuspended",
        providerHint: "google",
        role: "Viewer",
        status: "Active",
        accountSuspended: true,
      },
      {
        id: "pm-other",
        projectId: "proj-2",
        email: "other@bim.co",
        displayName: "OtherProjectMember",
        providerHint: "google",
        role: "Editor",
        status: "Active",
      },
    ],
    teamMembers: [
      {
        displayName: "somchai",
        email: "somchai@bim.co",
        role: "Coordinator",
        department: "BIM",
        disciplineCode: "BIM",
        isAdmin: true,
      },
      {
        displayName: "Ananda",
        email: "ananda@bim.co",
        role: "MEP Engineer",
        department: "MEP",
        disciplineCode: "MEP",
        isAdmin: false,
      },
    ],
    existingIssues: [
      {
        assignee: "Wipa",
        watchers: ["Somchai", "Ananda", "Kanya", "  "],
      },
      {
        assignee: "wipa",
        watchers: [],
      },
    ],
  });

  assert.deepEqual(
    options.map((o) => o.label),
    ["Ananda", "Kanya", "Somchai", "Wipa"],
  );
  const somchai = options.find((o) => o.label === "Somchai");
  assert.equal(somchai?.badge, "BIM Lead");
  assert.equal(somchai?.email, "somchai@bim.co");
  const ananda = options.find((o) => o.label === "Ananda");
  assert.equal(ananda?.badge, "MEP · MEP Engineer");
  const kanya = options.find((o) => o.label === "Kanya");
  assert.equal(kanya?.badge, undefined);
});

test("buildMentionDirectory prefers the saved database profile name over the stale .bimsync snapshot name", () => {
  const dir = mentionDirectory.buildMentionDirectory({
    projectId: "proj-1",
    projectMembers: [
      {
        id: "pm-1",
        projectId: "proj-1",
        email: "Thanakorn@BIM.co",
        displayName: "Thanakorn Boonlar",
        directoryRole: "BIM Coordinator",
        company: "CN-Thai",
        providerHint: "google",
        role: "TeamAdmin",
        status: "Active",
        suspendScope: "none",
      },
      {
        id: "pm-2",
        projectId: "proj-1",
        email: "somchai@bim.co",
        displayName: "somchai",
        providerHint: "google",
        role: "Assignee",
        status: "Active",
        suspendScope: "none",
      },
      {
        id: "pm-3",
        projectId: "proj-1",
        email: "suspended@bim.co",
        displayName: "Suspended Member",
        providerHint: "google",
        role: "Assignee",
        status: "Active",
        isSuspended: true,
        suspendScope: "project",
      },
      {
        id: "pm-4",
        projectId: "proj-2",
        email: "other@bim.co",
        displayName: "Other Project Member",
        providerHint: "google",
        role: "Assignee",
        status: "Active",
        suspendScope: "none",
      },
    ],
    teamMembers: [
      { displayName: "BestBall", email: "thanakorn@bim.co", role: "BIM Member", department: "", disciplineCode: "BIM", isAdmin: true },
      { displayName: "Somchai Jaidee", email: "somchai@bim.co", role: "AR Lead", department: "AR", disciplineCode: "AR", isAdmin: false },
      { displayName: "Nattapong Snapshot", email: "nattapong@arch.co", role: "MEP Engineer", department: "MEP", disciplineCode: "MEP", isAdmin: false },
    ],
  });

  // The profile saved in the database wins; a snapshot-only member is still offered.
  assert.deepEqual(
    dir.members.map((m) => m.displayName).sort(),
    ["Nattapong Snapshot", "Somchai Jaidee", "Thanakorn Boonlar"]
  );

  const tanakorn = dir.members.find((m) => m.email === "thanakorn@bim.co");
  assert.equal(tanakorn.displayName, "Thanakorn Boonlar");
  assert.equal(tanakorn.role, "BIM Coordinator");
  assert.equal(tanakorn.department, "CN-Thai");
  assert.equal(tanakorn.isAdmin, true);

  // A profile name that is only the email local part must not replace the richer snapshot name.
  assert.equal(dir.members.find((m) => m.email === "somchai@bim.co").displayName, "Somchai Jaidee");

  // The superseded snapshot name is kept as an alias so older comments still render a mention chip.
  assert.deepEqual(dir.aliasNames, ["BestBall"]);

  // Suspended accounts and members of other projects are never offered.
  assert.equal(dir.members.some((m) => m.displayName === "Suspended Member"), false);
  assert.equal(dir.members.some((m) => m.displayName === "Other Project Member"), false);

  const empty = mentionDirectory.buildMentionDirectory({});
  assert.deepEqual(empty.members, []);
  assert.deepEqual(empty.aliasNames, []);
});

test("mentions follow the signed-in profile and scoped auth profiles while retaining old comment aliases", () => {
  const member = (id, email, displayName, extra = {}) => ({
    id, projectId: "proj-1", email, displayName, role: "Assignee", status: "Active", ...extra,
  });
  const snapshot = (email, displayName) => ({
    email, displayName, role: "BIM Coordinator", disciplineCode: "BIM", department: "", isAdmin: false,
  });
  const currentProfile = {
    id: "self-id", email: "SELF@bim.test", displayName: "Thanakorn Boonlar",
  };
  const teamMembers = [
    snapshot("self@bim.test", "BestBall"),
    snapshot("team@bim.test", "Old teammate name"),
    snapshot("blocked@bim.test", "Old blocked name"),
  ];
  const dir = mentionDirectory.buildMentionDirectory({
    projectId: "proj-1",
    currentProfile,
    loadedProfiles: new Map([["team-row", "team"]]),
    projectMembers: [
      member("self-row", "self@bim.test", "BestBall", { profileDisplayName: "Stale Copy" }),
      member("team-row", "team@bim.test", "Old teammate name"),
      member("blocked-row", "blocked@bim.test", "Blocked", { isSuspended: true }),
    ],
    teamMembers,
  });
  assert.deepEqual(dir.members.map((m) => m.displayName).sort(), ["Thanakorn Boonlar", "team"]);
  assert.deepEqual(dir.aliasNames.sort(), ["BestBall", "Old teammate name"]);
  const snapshotOnly = mentionDirectory.buildMentionDirectory({ projectId: "proj-1", currentProfile, teamMembers });
  assert.equal(snapshotOnly.members.find((m) => m.email === "self@bim.test").displayName, "Thanakorn Boonlar");
});

test("buildMemberPickerOptions never duplicates a member whose saved profile name replaced the snapshot name", () => {
  const options = clashIssues.buildMemberPickerOptions({
    projectId: "proj-1",
    projectMembers: [
      {
        id: "pm-1",
        projectId: "proj-1",
        email: "best@bim.co",
        displayName: "Thanakorn Boonlar",
        directoryRole: "BIM Coordinator",
        providerHint: "google",
        role: "TeamAdmin",
        status: "Active",
      },
    ],
    teamMembers: [
      {
        displayName: "BestBall",
        email: "best@bim.co",
        role: "BIM Member",
        department: "",
        disciplineCode: "BIM",
        isAdmin: false,
      },
    ],
    existingIssues: [{ assignee: "BestBall", watchers: [] }],
  });

  // The stale snapshot name must never appear as a second person for the same email.
  const withEmail = options.filter((o) => o.email === "best@bim.co");
  assert.equal(withEmail.length, 1);
  assert.equal(withEmail[0].label, "Thanakorn Boonlar");
  assert.equal(withEmail[0].badge, "BIM Coordinator");

  // The legacy snapshot name survives only as a bare value already stored on an existing issue so
  // the assignee of that issue stays selectable and is not silently dropped.
  const legacy = options.find((o) => o.label === "BestBall");
  assert.equal(legacy?.email, undefined);
  assert.deepEqual(options.map((o) => o.label), ["BestBall", "Thanakorn Boonlar"]);
});

test("parseTeamMemberJsonList normalizes team snapshots for the @Mention profile sync", () => {
  const parsed = authRbac.parseTeamMemberJsonList(
    '[{"displayName":" BestBall ","email":" Best@BIM.co ","role":"BIM Coordinator","department":"BIM","disciplineCode":"BIM","isAdmin":true}]'
  );
  assert.equal(parsed.length, 1);
  assert.equal(parsed[0].displayName, "BestBall");
  assert.equal(parsed[0].email, "best@bim.co");
  assert.equal(parsed[0].role, "BIM Coordinator");
  assert.equal(parsed[0].isAdmin, true);
  assert.deepEqual(authRbac.parseTeamMemberJsonList("not-json"), []);
  assert.deepEqual(authRbac.parseTeamMemberJsonList(null), []);
  assert.deepEqual(authRbac.parseTeamMemberJsonList({ displayName: "x" }), []);

  const updated = authRbac.upsertTeamMemberProfile(parsed, {
    email: "best@bim.co",
    displayName: "Thanakorn Boonlar",
    jobRole: "BIM Coordinator",
    company: "CN-Thai",
  });
  assert.equal(updated[0].displayName, "Thanakorn Boonlar");
  assert.equal(updated[0].department, "CN-Thai");
});

test("migration 012 and the profile APIs keep the saved display name authoritative everywhere", () => {
  const sql = fs.readFileSync(
    path.join(rootDir, "supabase", "migrations", "012_project_members_display_name.sql"),
    "utf8"
  );
  for (const snippet of [
    "ADD COLUMN IF NOT EXISTS display_name TEXT NOT NULL DEFAULT ''",
    "idx_project_members_email_lower",
    "raw_user_meta_data ->> 'bim_display_name'",
    "LOWER(BTRIM(pm.email)) = u.email_key",
  ]) {
    assert.ok(sql.includes(snippet), `Missing expected SQL snippet in 012: ${snippet}`);
  }

  // A profile save must rewrite both the column and the project team snapshot with the shared helpers
  // so the @Mention picker, assignee pickers and activity actors follow the database name.
  const profileRoute = fs.readFileSync(
    path.join(rootDir, "src", "app", "api", "auth", "profile", "route.ts"),
    "utf8"
  );
  for (const snippet of ["parseTeamMemberJsonList", "upsertTeamMemberProfile", "team_members_json"]) {
    assert.ok(profileRoute.includes(snippet), `Missing expected profile-route snippet: ${snippet}`);
  }

  // The member-profile route must reuse the shared parser instead of keeping a duplicate copy.
  const memberProfileRoute = fs.readFileSync(
    path.join(rootDir, "src", "app", "api", "auth", "member-profile", "route.ts"),
    "utf8"
  );
  assert.ok(memberProfileRoute.includes("parseTeamMemberJsonList"));
  assert.equal(/function parseTeamMembersJson/.test(memberProfileRoute), false);
  // A TeamAdmin / SuperAdmin profile edit must also rewrite the stored project_members display name.
  assert.ok(memberProfileRoute.includes("update({ display_name: profile.displayName })"));

  // The signed-in user's own profile save patches the in-memory team lists via one shared helper.
  const provider = fs.readFileSync(
    path.join(rootDir, "src", "components", "portal", "PortalProvider.tsx"),
    "utf8"
  );
  assert.ok(provider.includes("applySavedSelfProfile"));
  // Exposed from usePortalState and destructured by PortalProvider (return list + consumer list).
  assert.equal((provider.match(/applySavedSelfProfile,/g) ?? []).length >= 2, true);
});

test("clash master table sorting: metrics, natural name order, filters and tri-state header cycle", () => {
  const linkedIssueCounts = new Map([["t10", 1]]);
  const tests = [
    {
      guid: "t10",
      name: "CT10 - MEP vs ST",
      priorityRank: 2,
      summary: { total: 4, new: 1, active: 1, reviewed: 1, approved: 1, resolved: 0 },
    },
    { guid: "t2", name: "CT2 - AR vs ST", priorityRank: 1, lastRun: "2026-12-01T00:00:00Z" },
    { guid: "t3", name: "CT3 - FP vs HV", priorityRank: 0 },
  ];
  const reportRows = [
    { id: "r1", testGuid: "t10", status: "New" },
    { id: "r2", testGuid: "t10", status: "Active" },
    { id: "r3", testGuid: "t2", status: "Reviewed" },
  ];

  const built = clashMasterSort.buildClashTestRows(tests, reportRows, linkedIssueCounts, "test_definitions");
  assert.deepEqual(
    built.map((row) => row.test.name),
    ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(built[0].counts, { total: 4, byStatus: [1, 1, 1, 1, 0] });
  assert.equal(built[0].links, 1);
  assert.equal(built[0].statusRank, clashMasterSort.CLASH_TEST_STATUS_FOUND);
  // No summary → counts come from the imported rows (Reviewed only).
  assert.deepEqual(built[1].counts, { total: 1, byStatus: [0, 0, 1, 0, 0] });
  assert.equal(built[1].statusRank, clashMasterSort.CLASH_TEST_STATUS_FOUND);
  // Zero clashes on an imported test-definitions exchange → "not run".
  assert.equal(built[2].counts.total, 0);
  assert.equal(built[2].statusRank, clashMasterSort.CLASH_TEST_STATUS_NOT_RUN);
  // …but a clash-report exchange is always "done".
  const reportModeRows = clashMasterSort.buildClashTestRows([tests[2]], [], linkedIssueCounts, "clash_report");
  assert.equal(reportModeRows[0].statusRank, clashMasterSort.CLASH_TEST_STATUS_DONE);

  assert.deepEqual(clashMasterSort.clashMasterKpiTotals(built), { total: 5, byStatus: [1, 1, 2, 1, 0] });

  const ns = (rows) => rows.map((row) => row.test.name);
  // Natural (numeric-aware) ordering so CT2 sorts before CT10.
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "name", dir: "asc" })),
    ["CT2 - AR vs ST", "CT3 - FP vs HV", "CT10 - MEP vs ST"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "total", dir: "desc" })),
    ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "priority", dir: "asc" })),
    ["CT2 - AR vs ST", "CT10 - MEP vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "issues", dir: "desc" })),
    ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "issues", dir: "asc" })),
    ["CT2 - AR vs ST", "CT3 - FP vs HV", "CT10 - MEP vs ST"],
  );
  // Status bucket: rank ties fall back to natural name order, descending flips the rank only.
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "status", dir: "asc" })),
    ["CT2 - AR vs ST", "CT10 - MEP vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: "status", dir: "desc" })),
    ["CT3 - FP vs HV", "CT2 - AR vs ST", "CT10 - MEP vs ST"],
  );
  // Per-status column sorting (count:<index>) keeps unique values on top across directions.
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: clashMasterSort.clashMasterCountSortKey(0), dir: "desc" })),
    ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"],
  );
  assert.deepEqual(
    ns(clashMasterSort.sortClashTestRows(built, { key: clashMasterSort.clashMasterCountSortKey(2), dir: "desc" })),
    ["CT2 - AR vs ST", "CT10 - MEP vs ST", "CT3 - FP vs HV"],
  );
  // No sort state → export order untouched (same array instance, no mutation).
  assert.equal(clashMasterSort.sortClashTestRows(built, null), built);
  assert.deepEqual(ns(built), ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"]);

  assert.equal(clashMasterSort.clashMasterCountSortKey(3), "count:3");
  assert.equal(clashMasterSort.isClashMasterCountSortKey("count:3"), true);
  assert.equal(clashMasterSort.isClashMasterCountSortKey("total"), false);
  assert.equal(clashMasterSort.clashMasterCountSortIndex("count:3"), 3);
  assert.equal(clashMasterSort.clashMasterCountSortIndex("name"), -1);

  // Filter pills keep the pre-sort semantics (search, New/Active, priority 1, linked issues).
  const filtered = (search, filter) =>
    clashMasterSort.filterClashTestRows(built, search, filter).map((row) => row.test.name);
  assert.deepEqual(filtered("ct10", 0), ["CT10 - MEP vs ST"]);
  assert.deepEqual(filtered("", 0), ["CT10 - MEP vs ST", "CT2 - AR vs ST", "CT3 - FP vs HV"]);
  assert.deepEqual(filtered("", 1), ["CT10 - MEP vs ST"]);
  assert.deepEqual(filtered("", 2), ["CT2 - AR vs ST"]);
  assert.deepEqual(filtered("", 3), ["CT10 - MEP vs ST"]);

  // Header click cycle: off → ascending → descending → off, and a new column starts ascending.
  const first = clashMasterSort.nextClashMasterSort(null, "total");
  assert.deepEqual(first, { key: "total", dir: "asc" });
  const second = clashMasterSort.nextClashMasterSort(first, "total");
  assert.deepEqual(second, { key: "total", dir: "desc" });
  assert.equal(clashMasterSort.nextClashMasterSort(second, "total"), null);
  assert.deepEqual(clashMasterSort.nextClashMasterSort(second, "name"), { key: "name", dir: "asc" });
  assert.deepEqual(clashMasterSort.nextClashMasterSort(null, clashMasterSort.clashMasterCountSortKey(1)), {
    key: "count:1",
    dir: "asc",
  });
});

test("clash priority formatting and master sorting keep unset ranks last in both directions", () => {
  const { buildClashTestRows, formatClashPriority, normalizeClashPriorityRank, sortClashTestRows } = clashMasterSort;
  assert.deepEqual([1, 2, 3].map(formatClashPriority), ["1 - High", "2 - Medium", "3 - Low"]);
  assert.deepEqual([1, 2, 3].map(normalizeClashPriorityRank), [1, 2, 3]);
  for (const rank of [0, undefined, null, -1, 4, 2.5, NaN, Infinity]) {
    assert.equal(formatClashPriority(rank), "—");
    assert.ok(Number.isNaN(normalizeClashPriorityRank(rank)));
  }

  const tests = [
    { guid: "zero", name: "CT10", priorityRank: 0 },
    { guid: "high-10", name: "High 10", priorityRank: 1 },
    { guid: "low", name: "Low", priorityRank: 3 },
    { guid: "missing", name: "CT2" },
    { guid: "medium", name: "Medium", priorityRank: 2 },
    { guid: "high-2", name: "High 2", priorityRank: 1 },
    { guid: "invalid", name: "CT1", priorityRank: 4 },
  ];
  const rows = buildClashTestRows(tests, [], new Map());
  const ids = (dir) => sortClashTestRows(rows, { key: "priority", dir }).map(({ test }) => test.guid);
  assert.deepEqual(ids("asc"), ["high-2", "high-10", "medium", "low", "invalid", "missing", "zero"]);
  assert.deepEqual(ids("desc"), ["low", "medium", "high-2", "high-10", "invalid", "missing", "zero"]);
});

test("Navisworks XML retains result priorities and distinguishes missing ranks from explicit unset values", () => {
  const exchange = clashXml.parseClashXml(`
    <exchange><batchtest><clashtests>
      <clashtest name="Ranked" priority="2"><clashresults>
        <clashresult name="High" priority="1" />
        <clashresult name="Medium" priority="2" />
        <clashgroup name="Group"><clashresults><clashresult name="Low" priority="3" /></clashresults></clashgroup>
        <clashresult name="Unset" priority="0" />
        <clashresult name="Invalid" priority="2.5" />
        <clashresult name="Inherited" />
      </clashresults></clashtest>
      <clashtest name="No priority" />
      <clashtest name="Invalid priority" priority="9" />
    </clashtests></batchtest></exchange>
  `);
  assert.deepEqual(exchange.tests.map(({ priorityRank }) => priorityRank), [2, 0, 0]);
  const rowsByName = new Map(exchange.reportItems.map((row) => [row.name, row]));
  assert.deepEqual(["High", "Medium", "Low", "Unset", "Invalid"].map((name) => rowsByName.get(name).priorityRank), [1, 2, 3, 0, 0]);
  assert.equal(Object.hasOwn(rowsByName.get("Inherited"), "priorityRank"), false);
  assert.deepEqual(clashResultSort.sortClashResults(exchange.reportItems, { key: "priority", dir: "asc" }, {
    defaultPriorityRank: exchange.tests[0].priorityRank,
  }).map(({ name }) => name), ["High", "Inherited", "Medium", "Low", "Invalid", "Unset"]);
});

test("clash drill-down priority sorts row ranks and inherited test ranks with stable name and ID ties", () => {
  const rows = [
    { id: "unset", name: "Clash 10", priorityRank: 0 },
    { id: "inherits", name: "Clash 4" },
    { id: "high-10", name: "Clash 2", priorityRank: 1 },
    { id: "high-2", name: "Clash 2", priorityRank: 1 },
    { id: "low", name: "Clash 1", priorityRank: 3 },
    { id: "medium", name: "Clash 3", priorityRank: 2 },
    { id: "invalid", name: "Clash 6", priorityRank: 9 },
  ];
  const ids = (dir, ctx) => clashResultSort.sortClashResults(rows, { key: "priority", dir }, ctx).map(({ id }) => id);
  const ctx = { defaultPriorityRank: 2 };
  assert.deepEqual(ids("asc", ctx), ["high-2", "high-10", "medium", "inherits", "low", "invalid", "unset"]);
  assert.deepEqual(ids("desc", ctx), ["low", "medium", "inherits", "high-2", "high-10", "invalid", "unset"]);
  assert.deepEqual(ids("asc"), ["high-2", "high-10", "medium", "low", "inherits", "invalid", "unset"]);
  assert.deepEqual(ids("desc", { ...ctx, priorityRank: (row) => row.id === "low" ? 0 : undefined }),
    ["medium", "inherits", "high-2", "high-10", "low", "invalid", "unset"]);
});

test("clash drill-down result sorting: workflow order, dates, blanks last, proximity and tri-state cycle", () => {
  const rows = [
    {
      id: "r3",
      name: "Hard clash 10",
      status: "Resolved",
      level: "L02",
      gridLocation: "—",
      assignedTo: "Wipa",
      foundAt: "2026-11-17 14:45",
      pointMeters: { x: 3, y: 0, z: 0 },
    },
    {
      id: "r1",
      name: "Hard clash 2",
      status: "New",
      level: "L01",
      gridLocation: "A.G-A.1",
      assignedTo: "",
      foundAt: "2026-11-09 05:39",
      pointMeters: { x: 0, y: 0, z: 0 },
    },
    {
      id: "r2",
      name: "Hard clash 1",
      status: "Active",
      level: "L01",
      gridLocation: "B.G-B.1",
      assignedTo: "Ananda",
      foundAt: "2026-11-17 14:45",
    },
  ];
  const ids = (list) => list.map((row) => row.id);
  const sort = (key, dir, ctx) => ids(clashResultSort.sortClashResults(rows, { key, dir }, ctx));

  // Status buckets follow the clash workflow (New → Active → Reviewed → Approved → Resolved).
  assert.equal(clashResultSort.clashResultStatusRank("New"), 0);
  assert.equal(clashResultSort.clashResultStatusRank("Resolved"), 4);
  assert.equal(clashResultSort.clashResultStatusRank("Unknown"), 5);
  // The report writes "YYYY-MM-DD HH:mm", which must order like a real timestamp.
  assert.ok(
    clashResultSort.clashResultFoundAtValue("2026-11-09 05:39") <
      clashResultSort.clashResultFoundAtValue("2026-11-17T14:45:00"),
  );
  assert.ok(Number.isNaN(clashResultSort.clashResultFoundAtValue("")));
  assert.equal(clashResultSort.isEmptyClashCell("  "), true);
  assert.equal(clashResultSort.isEmptyClashCell("—"), true);
  assert.equal(clashResultSort.isEmptyClashCell("L01"), false);

  // Natural name ordering (Hard clash 1 < Hard clash 2 < Hard clash 10).
  assert.deepEqual(sort("name", "asc"), ["r2", "r1", "r3"]);
  assert.deepEqual(sort("name", "desc"), ["r3", "r1", "r2"]);
  // Status ranks match the matrix columns; equal ranks fall back to the name order.
  assert.deepEqual(sort("status", "asc"), ["r1", "r2", "r3"]);
  assert.deepEqual(sort("status", "desc"), ["r3", "r2", "r1"]);
  assert.deepEqual(sort("level", "asc"), ["r2", "r1", "r3"]);
  // Blank / placeholder cells always sink to the bottom, in both directions.
  assert.deepEqual(sort("grid", "asc"), ["r1", "r2", "r3"]);
  assert.deepEqual(sort("grid", "desc"), ["r2", "r1", "r3"]);
  assert.deepEqual(sort("assignee", "asc"), ["r2", "r3", "r1"]);
  assert.deepEqual(sort("assignee", "desc"), ["r3", "r2", "r1"]);
  // Found dates: oldest first when ascending, newest first when descending.
  assert.deepEqual(sort("found", "asc"), ["r1", "r2", "r3"]);
  assert.deepEqual(sort("found", "desc"), ["r2", "r3", "r1"]);
  // BIM Issue column: linked ids sort naturally, unlinked results sink.
  const issueIds = new Map([
    ["r1", "BIM-12"],
    ["r2", "BIM-2"],
    ["r3", ""],
  ]);
  const issueCtx = { issueId: (row) => issueIds.get(row.id) ?? "" };
  assert.deepEqual(sort("issue", "asc", issueCtx), ["r2", "r1", "r3"]);
  assert.deepEqual(sort("issue", "desc", issueCtx), ["r1", "r2", "r3"]);
  // Proximity sorting (context action) reuses the same state machine as a distance key.
  const origin = { x: 0, y: 0, z: 0 };
  assert.deepEqual(sort("distance", "asc", { origin }), ["r1", "r3", "r2"]);
  assert.deepEqual(sort("distance", "desc", { origin }), ["r3", "r1", "r2"]);
  assert.equal(clashResultSort.clashResultDistance(rows[2], origin), Number.NaN);

  // No sort state → the imported report order is returned untouched (same instance).
  assert.equal(clashResultSort.sortClashResults(rows, null), rows);
  assert.deepEqual(ids(rows), ["r3", "r1", "r2"]);

  // Header click cycle: off → ascending → descending → off, and a new column starts ascending.
  const first = clashResultSort.nextClashResultSort(null, "found");
  assert.deepEqual(first, { key: "found", dir: "asc" });
  const second = clashResultSort.nextClashResultSort(first, "found");
  assert.deepEqual(second, { key: "found", dir: "desc" });
  assert.equal(clashResultSort.nextClashResultSort(second, "found"), null);
  assert.deepEqual(clashResultSort.nextClashResultSort(second, "assignee"), { key: "assignee", dir: "asc" });
});

const workspaceSidebarLayout = loadTsModule("src/lib/workspace-sidebar-layout.ts");

test("mobile workspace opens the center 3D tab with issues on the left and detail on the right", () => {
  assert.equal(workspaceSidebarLayout.DEFAULT_MOBILE_WORKSPACE_TAB, "3d");
  assert.deepEqual(workspaceSidebarLayout.MOBILE_WORKSPACE_TABS, ["list", "3d", "detail"]);
});

test("normal workspace shows one mobile panel and all three desktop tracks", () => {
  const { MOBILE_WORKSPACE_TABS: tabs, resolveWorkspacePanelDisplay: display } = workspaceSidebarLayout;
  for (const activeTab of tabs) {
    for (const panel of tabs) {
      assert.equal(display(panel, activeTab, false, false), panel === activeTab ? "flex" : "hidden lg:flex");
    }
  }
});

test("clash review keeps the issue panels hidden and displays the model when a test is open", () => {
  const { MOBILE_WORKSPACE_TABS: tabs, resolveWorkspacePanelDisplay: display } = workspaceSidebarLayout;
  for (const activeTab of tabs) {
    assert.equal(display("list", activeTab, true, true), "hidden");
    assert.equal(display("detail", activeTab, true, true), "hidden");
    assert.equal(display("3d", activeTab, true, false), "hidden");
    assert.equal(display("3d", activeTab, true, true), "flex");
  }
});

test("resolveWorkspaceGridColumns keeps every sidebar permutation on static Tailwind grid classes", () => {
  const columns = (leftOpen, rightOpen) =>
    workspaceSidebarLayout.resolveWorkspaceGridColumns({
      reviewing: false,
      hasClashTest: false,
      leftOpen,
      rightOpen,
    });

  // Both sidebars expanded → full 320px list + viewport + full 410px detail panel.
  assert.equal(columns(true, true), "lg:grid-cols-[320px_minmax(0,1fr)_410px]");
  // Left expanded, right collapsed to its 36px rail.
  assert.equal(columns(true, false), "lg:grid-cols-[320px_minmax(0,1fr)_36px]");
  // Left collapsed to its 36px rail, right expanded.
  assert.equal(columns(false, true), "lg:grid-cols-[36px_minmax(0,1fr)_410px]");
  // Both collapsed → viewport takes everything except the two rails.
  assert.equal(columns(false, false), "lg:grid-cols-[36px_minmax(0,1fr)_36px]");

  // The exact static strings must be present (never interpolated) for Tailwind JIT.
  for (const leftOpen of [true, false]) {
    for (const rightOpen of [true, false]) {
      const cls = columns(leftOpen, rightOpen);
      assert.ok(cls.startsWith("lg:grid-cols-[") && cls.endsWith("]"), `unexpected grid class: ${cls}`);
      assert.equal(cls.includes("${") || cls.includes("+"), false, `grid class must be static: ${cls}`);
    }
  }

  // Clash Detective keeps its own layout and ignores both sidebar flags.
  const clash = (hasClashTest) =>
    workspaceSidebarLayout.resolveWorkspaceGridColumns({
      reviewing: true,
      hasClashTest,
      leftOpen: false,
      rightOpen: false,
    });
  assert.equal(clash(true), "lg:grid-cols-[minmax(0,52fr)_minmax(0,48fr)]");
  assert.equal(clash(false), "lg:grid-cols-1");
  assert.equal(clash(true), workspaceSidebarLayout.resolveWorkspaceGridColumns({
    reviewing: true,
    hasClashTest: true,
    leftOpen: true,
    rightOpen: true,
  }));
});

test("resolveEffectiveRightSidebarOpen keeps a locked panel open and honours an unlocked flag", () => {
  // Locked always wins, even when the open flag was cleared (never hides the panel).
  assert.equal(workspaceSidebarLayout.resolveEffectiveRightSidebarOpen(false, true), true);
  // Unlocked + closed → the slim 36px rail.
  assert.equal(workspaceSidebarLayout.resolveEffectiveRightSidebarOpen(false, false), false);
  // Unlocked + opened by selecting an issue.
  assert.equal(workspaceSidebarLayout.resolveEffectiveRightSidebarOpen(true, false), true);
  assert.equal(workspaceSidebarLayout.resolveEffectiveRightSidebarOpen(true, true), true);
});

test("load/saveWorkspaceSidebarPrefs are SSR-safe and validate persisted booleans", () => {
  assert.equal(workspaceSidebarLayout.WORKSPACE_SIDEBAR_STORAGE_KEY, "bim_3d_sidebar_prefs_v1");
  assert.deepEqual(workspaceSidebarLayout.DEFAULT_WORKSPACE_SIDEBAR_PREFS, {
    leftOpen: true,
    rightLocked: false,
  });

  // Node has no `window`: loading falls back to the defaults and saving is a no-op.
  assert.equal(typeof globalThis.window, "undefined");
  assert.deepEqual(workspaceSidebarLayout.loadWorkspaceSidebarPrefs(), {
    leftOpen: true,
    rightLocked: false,
  });
  assert.doesNotThrow(() =>
    workspaceSidebarLayout.saveWorkspaceSidebarPrefs({ leftOpen: false, rightLocked: true })
  );

  // Simulate a browser localStorage round-trip, including malformed payloads.
  const store = new Map();
  globalThis.window = {
    localStorage: {
      getItem: (key) => (store.has(key) ? store.get(key) : null),
      setItem: (key, value) => store.set(key, String(value)),
    },
  };
  try {
    workspaceSidebarLayout.saveWorkspaceSidebarPrefs({ leftOpen: false, rightLocked: true });
    assert.equal(
      store.get("bim_3d_sidebar_prefs_v1"),
      JSON.stringify({ leftOpen: false, rightLocked: true })
    );
    assert.deepEqual(workspaceSidebarLayout.loadWorkspaceSidebarPrefs(), {
      leftOpen: false,
      rightLocked: true,
    });

    // Wrong/absent field types fall back per field instead of trusting the payload.
    store.set("bim_3d_sidebar_prefs_v1", JSON.stringify({ leftOpen: "no", rightLocked: true }));
    assert.deepEqual(workspaceSidebarLayout.loadWorkspaceSidebarPrefs(), {
      leftOpen: true,
      rightLocked: true,
    });

    // Corrupt JSON must not throw — defaults are used.
    store.set("bim_3d_sidebar_prefs_v1", "{not-json");
    assert.deepEqual(workspaceSidebarLayout.loadWorkspaceSidebarPrefs(), {
      leftOpen: true,
      rightLocked: false,
    });
  } finally {
    delete globalThis.window;
  }
  assert.equal(typeof globalThis.window, "undefined");
});

test("load/saveWorkspaceFiltersOpen are SSR-safe, default collapsed, and validate stored values", () => {
  assert.equal(workspaceSidebarLayout.WORKSPACE_FILTERS_STORAGE_KEY, "bim_3d_sidebar_filters_open_v1");
  assert.equal(workspaceSidebarLayout.DEFAULT_WORKSPACE_FILTERS_OPEN, false);
  assert.equal(typeof globalThis.window, "undefined");
  assert.equal(workspaceSidebarLayout.loadWorkspaceFiltersOpen(), false);
  assert.doesNotThrow(() => workspaceSidebarLayout.saveWorkspaceFiltersOpen(true));

  const store = new Map();
  globalThis.window = {
    localStorage: {
      getItem: (key) => (store.has(key) ? store.get(key) : null),
      setItem: (key, value) => store.set(key, String(value)),
    },
  };
  try {
    workspaceSidebarLayout.saveWorkspaceFiltersOpen(true);
    assert.equal(store.get("bim_3d_sidebar_filters_open_v1"), "1");
    assert.equal(workspaceSidebarLayout.loadWorkspaceFiltersOpen(), true);

    workspaceSidebarLayout.saveWorkspaceFiltersOpen(false);
    assert.equal(store.get("bim_3d_sidebar_filters_open_v1"), "0");
    assert.equal(workspaceSidebarLayout.loadWorkspaceFiltersOpen(), false);

    store.set("bim_3d_sidebar_filters_open_v1", "invalid");
    assert.equal(workspaceSidebarLayout.loadWorkspaceFiltersOpen(), false);
  } finally {
    delete globalThis.window;
  }
});

test("canEditIssueParticipantsOnWeb gates reassignment to Admins and the current Assignee", () => {
  const tokens = issuePermissions.buildUserIdentityTokens({
    displayName: "Somchai MEP",
    email: "somchai@bim.local",
  });
  const assignedToMe = { assignee: "Somchai MEP", watchers: ["Karn"] };
  const watchingOnly = { assignee: "Other Modeler", watchers: ["somchai@bim.local"] };
  const unassigned = { assignee: "", watchers: [] };

  // Current Assignee may reassign / edit watchers while the project is writable.
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: assignedToMe, isReadOnly: false, isAdmin: false, userTokens: tokens }),
    true
  );
  // Project admins can always edit participants (even without a matching token).
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: assignedToMe, isReadOnly: false, isAdmin: true, userTokens: [] }),
    true
  );
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: watchingOnly, isReadOnly: false, isAdmin: true, userTokens: tokens }),
    true
  );

  // Watchers and unrelated users can comment but never reassign.
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: watchingOnly, isReadOnly: false, isAdmin: false, userTokens: tokens }),
    false
  );
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: unassigned, isReadOnly: false, isAdmin: false, userTokens: tokens }),
    false
  );

  // Read-only (share link / suspended account) blocks everyone, Admins included.
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: assignedToMe, isReadOnly: true, isAdmin: true, userTokens: tokens }),
    false
  );
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: watchingOnly, isReadOnly: true, isAdmin: true, userTokens: tokens }),
    false
  );

  // No selected issue → nothing to edit.
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: null, isReadOnly: false, isAdmin: true, userTokens: tokens }),
    false
  );
  assert.equal(
    issuePermissions.canEditIssueParticipantsOnWeb({ issue: undefined, isReadOnly: false, isAdmin: true, userTokens: tokens }),
    false
  );
});

test("normalizeWatcherList trims, drops blanks, and de-dupes case-insensitively without mutating input", () => {
  assert.deepEqual(
    issuePermissions.normalizeWatcherList([" Somchai ", "somchai", "", "   ", "Karn", "SOMCHAI"]),
    ["Somchai", "Karn"]
  );
  assert.deepEqual(issuePermissions.normalizeWatcherList(["Karn", "karn ", "Ball"]), ["Karn", "Ball"]);
  assert.deepEqual(issuePermissions.normalizeWatcherList(null), []);
  assert.deepEqual(issuePermissions.normalizeWatcherList(undefined), []);
  assert.deepEqual(issuePermissions.normalizeWatcherList([]), []);
  assert.deepEqual(issuePermissions.normalizeWatcherList(["", "  "]), []);

  // First-seen casing + order wins and the caller's array is untouched.
  const original = ["  Ball ", "ball", "Nan"];
  assert.deepEqual(issuePermissions.normalizeWatcherList(original), ["Ball", "Nan"]);
  assert.deepEqual(original, ["  Ball ", "ball", "Nan"]);

  // Re-normalizing is idempotent (safe to run on every render / every re-export).
  const once = issuePermissions.normalizeWatcherList([" MEP Team ", "karn", "Karn"]);
  assert.deepEqual(issuePermissions.normalizeWatcherList(once), once);
});

test(".bimsync round-trip keeps Assignee/Watchers editable and always emits <Watchers> so Desktop can clear them", async () => {
  const base = {
    id: "iss-participants",
    displayId: "ISSUE-021",
    title: "Duct vs Beam",
    description: "",
    status: "Open",
    priority: "Normal",
    assignee: "",
    watchers: [],
    level: "L03",
    location: "",
    rootCause: "",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "Coord",
    updatedBy: "Coord",
    updatedAtUtc: "2026-12-04T00:00:00Z",
  };

  // 1) Assigning + adding watchers survives export → parse.
  const bytes = await bimsyncExporter.exportBimsyncArchive(
    [{ ...base, assignee: "Somchai MEP", watchers: ["Somchai MEP", "Karn W."] }],
    { packageId: "web-participants" }
  );
  const zip = await JSZip.loadAsync(bytes);
  const xml = await zip.file("sync-manifest.xml").async("string");
  assert.ok(xml.includes("<Assignee>Somchai MEP</Assignee>"));
  assert.ok(xml.includes("<Watchers>"));
  assert.ok(xml.includes("<Watcher>Somchai MEP</Watcher>"));
  assert.ok(xml.includes("<Watcher>Karn W.</Watcher>"));

  const updated = await bimsyncParser.parseBimsyncArchive(bytes, [], [], true);
  assert.equal(updated.issues.length, 1);
  assert.equal(updated.issues[0].assignee, "Somchai MEP");
  assert.deepEqual(updated.issues[0].watchers, ["Somchai MEP", "Karn W."]);

  // 2) Clearing everything must STILL emit <Watchers></Watchers>: Desktop
  //    IssueSyncService.cs only overwrites local watchers on a non-null element.
  const clearedBytes = await bimsyncExporter.exportBimsyncArchive(
    [{ ...base, assignee: "", watchers: [] }],
    { packageId: "web-participants-cleared" }
  );
  const clearedZip = await JSZip.loadAsync(clearedBytes);
  const clearedXml = await clearedZip.file("sync-manifest.xml").async("string");
  assert.ok(clearedXml.includes("<Watchers></Watchers>"), "empty <Watchers> tag must be emitted");
  assert.equal(clearedXml.includes("<Watcher>"), false, "no watcher children when the list is empty");

  const cleared = await bimsyncParser.parseBimsyncArchive(clearedBytes, [], [], true);
  assert.equal(cleared.issues.length, 1);
  assert.equal(cleared.issues[0].assignee, "");
  assert.equal(cleared.issues[0].watchers.length, 0);
});


test("R11/R1: exportBimsyncArchive emits building <ChannelId> and round-trips Desktop metadata without corrupting CreatedAtUtc", async () => {
  const buildingId = "5F0C2A1E-7B3D-4C8E-9A61-2D4B8E6F1C37";
  const channel = buildingId.toLowerCase();
  // Shared rule with Desktop CloudChannelIdentity.FromBuildingId.
  assert.equal(bimsyncExporter.cloudChannelIdForBuilding(buildingId), channel);
  assert.equal(bimsyncExporter.cloudChannelIdForBuilding(` ${channel} `), channel);
  assert.equal(bimsyncExporter.cloudChannelIdForBuilding("bld-local-dev"), undefined);
  assert.equal(bimsyncExporter.cloudChannelIdForBuilding("{5f0c2a1e-7b3d-4c8e-9a61-2d4b8e6f1c37}"), undefined);
  assert.equal(bimsyncExporter.cloudChannelIdForBuilding("00000000-0000-0000-0000-000000000000"), undefined);

  const cfId = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d";
  const viewpointId = "7d1e0c4b-2a3f-4b5c-9d6e-1f2a3b4c5d6e";
  const desktopIssue = {
    id: "3b2a1c0d-9e8f-4a7b-8c6d-5e4f3a2b1c0d",
    displayId: "ISSUE-042",
    title: "Duct vs Beam",
    description: "",
    status: "Closed",
    priority: "Normal",
    assignee: "Somchai MEP",
    watchers: [],
    level: "L03",
    location: "Grid A/3",
    rootCause: "Design",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "Coord",
    updatedBy: "Web User",
    updatedAtUtc: "2026-12-04T00:00:00.000Z",
    createdAtUtc: "2026-01-02T03:04:05.000Z",
    startDate: "2026-01-10",
    issueSubtype: "Hard Clash",
    closedBy: "Karn W.",
    closedAtUtc: "2026-11-30T10:00:00.000Z",
    viewpointReference: viewpointId,
    customFieldValues: { [cfId]: "0012 & <A>", "not-a-guid": "dropped" },
  };
  const summary = {
    packageId: "r1-roundtrip",
    customFields: [{ id: cfId, name: "Zone", fieldType: "Text", displayOrder: 1, isRequired: false, isActive: true, optionsText: "" }],
  };

  const bytes = await bimsyncExporter.exportBimsyncArchive([desktopIssue], summary, [], { channelId: buildingId });
  const xml = await (await JSZip.loadAsync(bytes)).file("sync-manifest.xml").async("string");
  assert.ok(xml.includes(`<ChannelId>${channel}</ChannelId>`), "building channel emitted lowercase");
  assert.ok(xml.includes("<CreatedAtUtc>2026-01-02T03:04:05.000Z</CreatedAtUtc>"), "real CreatedAtUtc emitted");
  assert.equal(xml.includes("<CreatedAtUtc>2026-12-04T00:00:00.000Z</CreatedAtUtc>"), false, "UpdatedAtUtc must not overwrite CreatedAtUtc");
  assert.ok(xml.includes(`<Field id="${cfId}" type="Text"`), "custom field definition re-emitted");
  assert.ok(xml.includes(`<Value fieldId="${cfId}">0012 &amp; &lt;A&gt;</Value>`), "custom field value escaped");
  assert.equal(xml.includes("not-a-guid"), false, "non-GUID custom field ids are never sent to Desktop");

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], false);
  const roundTripped = parsed.issues[0];
  assert.equal(roundTripped.createdAtUtc, "2026-01-02T03:04:05.000Z");
  assert.equal(roundTripped.startDate, "2026-01-10");
  assert.equal(roundTripped.issueSubtype, "Hard Clash");
  assert.equal(roundTripped.closedBy, "Karn W.");
  assert.equal(roundTripped.closedAtUtc, "2026-11-30T10:00:00.000Z");
  assert.equal(roundTripped.viewpointReference, viewpointId);
  assert.deepEqual(roundTripped.customFieldValues, { [cfId]: "0012 & <A>" }, "numeric-looking codes survive losslessly");
  assert.equal(parsed.summary.customFields[0].name, "Zone");

  // Re-export of the parsed issue is stable (Desktop metadata survives a second Web hop).
  const second = await bimsyncParser.parseBimsyncArchive(
    await bimsyncExporter.exportBimsyncArchive(parsed.issues, parsed.summary, [], { channelId: buildingId }), [], [], false);
  assert.equal(second.issues[0].createdAtUtc, "2026-01-02T03:04:05.000Z");
  assert.deepEqual(second.issues[0].customFieldValues, { [cfId]: "0012 & <A>" });

  // Web-only issue: optional Desktop metadata is omitted (Desktop keeps its values); no channel without a building.
  const webOnly = { ...desktopIssue, createdAtUtc: undefined, startDate: undefined, issueSubtype: undefined, closedBy: undefined,
    closedAtUtc: undefined, viewpointReference: undefined, customFieldValues: undefined };
  const webXml = await (await JSZip.loadAsync(await bimsyncExporter.exportBimsyncArchive([webOnly], {}, []))).file("sync-manifest.xml").async("string");
  for (const tag of ["ChannelId", "StartDate", "IssueSubtype", "ClosedBy", "ClosedAtUtc", "ViewpointReference", "CustomFieldValues", "CustomFields"]) {
    assert.equal(webXml.includes(`<${tag}>`), false, `<${tag}> omitted when unknown to the Web`);
  }
  assert.ok(webXml.includes("<Level>L03</Level>") && webXml.includes("<RootCause>Design</RootCause>"), "Web-known fields always emitted");

  // Explicitly empty values are emitted as empty elements so Desktop clears them.
  const clearedXml = await (await JSZip.loadAsync(await bimsyncExporter.exportBimsyncArchive([{ ...desktopIssue, startDate: "", rootCause: "" }], {}, [])))
    .file("sync-manifest.xml").async("string");
  assert.ok(clearedXml.includes("<StartDate></StartDate>") && clearedXml.includes("<RootCause></RootCause>"));

  // Snapshot merge: an older Web delta lacking Desktop metadata must not drop it or rewrite CreatedAtUtc.
  const staleDelta = { ...webOnly, status: "InProgress", createdAtUtc: "2026-12-05T00:00:00.000Z", updatedAtUtc: "2026-12-05T00:00:00.000Z" };
  const merged = issueSnapshotMerge.mergeProjectedIssues([roundTripped], [staleDelta], [])[0];
  assert.equal(merged.status, "InProgress");
  assert.equal(merged.createdAtUtc, "2026-01-02T03:04:05.000Z");
  assert.equal(merged.startDate, "2026-01-10");
  assert.equal(merged.viewpointReference, viewpointId);
  assert.deepEqual(merged.customFieldValues, { [cfId]: "0012 & <A>" });
});

// ---------------- Phase 1 / Round 2: R2 canonical display ids, R3 field-level merge ----------------
function round2Issue(id, displayId, overrides = {}) {
  return {
    id, displayId, title: "Duct clash", description: "", status: "Open", priority: "Normal", assignee: "", watchers: [],
    level: "L1", location: "A/1", rootCause: "", isPublished: true, coordinateMode: "Shared", elementRefs: [], images: [],
    attachments: [], timeline: [], createdBy: "Somchai", updatedBy: "Somchai",
    createdAtUtc: "2026-12-01T00:00:00.000Z", updatedAtUtc: "2026-12-01T00:00:00.000Z", ...overrides,
  };
}
const round2Entry = (id, occurredAtUtc, fields) => ({ id, kind: "Updated", category: "UPDATE", actor: "User", occurredAtUtc, ...fields });

test("R2 display id helpers parse ISSUE-/ISS- numbers and format canonical ids", () => {
  const m = issueSnapshotMerge;
  assert.equal(m.parseIssueDisplayNumber("ISSUE-032"), 32);
  assert.equal(m.parseIssueDisplayNumber("ISS-032"), 32);
  assert.equal(m.parseIssueDisplayNumber(" issue-1200 "), 1200);
  for (const bad of ["", null, undefined, "ISSUE-", "ISSUE-000", "BUG-7", "ISSUE-3a", "ISSUE--3"]) assert.equal(m.parseIssueDisplayNumber(bad), 0, String(bad));
  assert.equal(m.formatCanonicalDisplayId(7), "ISSUE-007");
  assert.equal(m.formatCanonicalDisplayId(1234), "ISSUE-1234");
});

test("R2 concurrent ISSUE-032 from two UUIDs: second becomes ISSUE-033 with an IssueNumber entry, idempotent on replay", () => {
  const m = issueSnapshotMerge;
  const uuidA = "aaaaaaaa-0000-4000-8000-000000000001";
  const uuidB = "bbbbbbbb-0000-4000-8000-000000000002";
  const serverReceivedAtUtc = "2026-12-05T10:00:00.000Z";
  const a = round2Issue(uuidA, "ISSUE-032");
  const b = round2Issue(uuidB, "ISSUE-032", { title: "Pipe clash" });
  const first = m.mergeProjectedIssues([], [a], []);
  const second = m.mergeProjectedIssues(first, [b], [], { serverReceivedAtUtc });
  const byId = new Map(second.map((issue) => [issue.id, issue]));
  assert.equal(byId.get(uuidA).displayId, "ISSUE-032");
  assert.equal(byId.get(uuidB).displayId, "ISSUE-033");
  const renumber = byId.get(uuidB).timeline.find((entry) => entry.fieldName === "IssueNumber");
  assert.deepEqual(renumber, {
    id: `renum-${uuidB}-33`, kind: "Updated", category: "UPDATE", actor: "Cloud Sync", occurredAtUtc: serverReceivedAtUtc,
    fieldName: "IssueNumber", previousValue: "ISSUE-032", newValue: "ISSUE-033",
  });
  assert.equal(new Set(second.map((issue) => issue.displayId)).size, second.length, "no duplicate display ids");

  // Replaying both packages (and a later Desktop update still carrying the stale number) changes nothing.
  const replay = m.mergeProjectedIssues(second, [a, b], [], { serverReceivedAtUtc });
  assert.deepEqual(replay, second);
  const staleUpdate = { ...b, status: "InProgress", updatedAtUtc: "2026-12-05T10:05:00.000Z",
    timeline: [{ id: "st-1", kind: "StatusChanged", category: "STATUS", actor: "Desktop", occurredAtUtc: "2026-12-05T10:05:00.000Z", previousValue: "Open", newValue: "InProgress" }] };
  const afterStale = m.mergeProjectedIssues(replay, [staleUpdate], [], { serverReceivedAtUtc: "2026-12-05T10:05:01.000Z" });
  assert.equal(afterStale.find((issue) => issue.id === uuidB).displayId, "ISSUE-033");
  assert.equal(afterStale.find((issue) => issue.id === uuidB).status, "InProgress");

  // Several colliding/invalid new issues in one package get consecutive numbers.
  const burst = m.mergeProjectedIssues(second, [
    round2Issue("cccccccc-0000-4000-8000-000000000003", "ISSUE-033"),
    round2Issue("dddddddd-0000-4000-8000-000000000004", ""),
    round2Issue("eeeeeeee-0000-4000-8000-000000000005", "ISSUE-090"),
  ], []);
  assert.deepEqual(burst.map((issue) => issue.displayId), ["ISSUE-032", "ISSUE-033", "ISSUE-034", "ISSUE-035", "ISSUE-090"]);
});

test("R2 explicit IssueNumber renumber is adopted only when the number is free; canonical map round-trips", () => {
  const m = issueSnapshotMerge;
  const uuidA = "aaaaaaaa-0000-4000-8000-000000000001";
  const uuidB = "bbbbbbbb-0000-4000-8000-000000000002";
  const base = m.mergeProjectedIssues([], [round2Issue(uuidA, "ISSUE-001"), round2Issue(uuidB, "ISSUE-002")], []);
  const renumberTo = (displayId) => ({ ...round2Issue(uuidB, displayId, { updatedAtUtc: "2026-12-02T00:00:00.000Z" }),
    timeline: [round2Entry(`desk-${displayId}`, "2026-12-02T00:00:00.000Z", { fieldName: "IssueNumber", previousValue: "ISSUE-002", newValue: displayId })] });
  const free = m.mergeProjectedIssues(base, [renumberTo("ISSUE-010")], []);
  assert.equal(free.find((issue) => issue.id === uuidB).displayId, "ISSUE-010");
  const taken = m.mergeProjectedIssues(base, [renumberTo("ISSUE-001")], []);
  assert.equal(taken.find((issue) => issue.id === uuidB).displayId, "ISSUE-002", "occupied number is refused");
  const noEntry = m.mergeProjectedIssues(base, [round2Issue(uuidB, "ISSUE-077", { updatedAtUtc: "2026-12-02T00:00:00.000Z" })], []);
  assert.equal(noEntry.find((issue) => issue.id === uuidB).displayId, "ISSUE-002", "a bare displayId change is not a renumber");

  const canonical = m.collectCanonicalDisplayIds(free);
  assert.deepEqual(canonical, { [uuidA]: "ISSUE-001", [uuidB]: "ISSUE-010" });
  const optimistic = [round2Issue(uuidA.toUpperCase(), "ISSUE-001"), round2Issue(uuidB, "ISSUE-002")];
  const reconciled = m.applyCanonicalDisplayIds(optimistic, canonical);
  assert.equal(reconciled[1].displayId, "ISSUE-010");
  assert.equal(reconciled[0], optimistic[0], "unchanged rows keep their identity");
  assert.equal(m.applyCanonicalDisplayIds(reconciled, canonical), reconciled, "no-op returns the same array");
  assert.equal(m.applyCanonicalDisplayIds(optimistic, undefined), optimistic);
});

test("R3 resolveEffectiveTimestampMs clamps future client clocks to the server receive time", () => {
  const m = issueSnapshotMerge;
  const server = "2026-12-05T10:00:00.000Z";
  const serverMs = Date.parse(server);
  assert.equal(m.resolveEffectiveTimestampMs("2026-12-05T10:00:30.000Z", server), serverMs + 30_000, "within 60s skew is trusted");
  assert.equal(m.resolveEffectiveTimestampMs("2026-12-05T10:10:00.000Z", server), serverMs, "10 min ahead is clamped");
  assert.equal(m.resolveEffectiveTimestampMs("2026-12-05T09:00:00.000Z", server), serverMs - 3_600_000, "past is trusted");
  assert.equal(m.resolveEffectiveTimestampMs("not-a-date", server), serverMs);
  assert.equal(m.resolveEffectiveTimestampMs(undefined, undefined), 0);
  assert.equal(m.resolveEffectiveTimestampMs("2026-12-05T10:10:00.000Z", undefined), serverMs + 600_000, "no server time: client kept");
  assert.equal(m.resolveEffectiveTimestampMs("2026-12-05T10:00:05.000Z", server, 1_000), serverMs, "custom skew");
});

test("R3 field-level merge keeps concurrent edits to different fields and lets the later same-field edit win", () => {
  const m = issueSnapshotMerge;
  const id = "ffffffff-0000-4000-8000-000000000006";
  const created = { id: "created", kind: "Created", category: "CREATED", actor: "Somchai", occurredAtUtc: "2026-12-01T00:00:00.000Z" };
  const base = round2Issue(id, "ISSUE-005", { timeline: [created] });
  // Desktop edited Title at 10:01 (already projected).
  const desktop = { ...base, title: "Desktop title", updatedBy: "Desktop", updatedAtUtc: "2026-12-05T10:01:00.000Z",
    timeline: [round2Entry("d-title", "2026-12-05T10:01:00.000Z", { fieldName: "Title", previousValue: base.title, newValue: "Desktop title" }), created] };
  const snapshot = m.mergeProjectedIssues([base], [desktop], []);
  // Web, still on the base copy, changed Status and Assignee at 10:02.
  const web = { ...base, status: "InProgress", assignee: "Karn W.", updatedBy: "Web", updatedAtUtc: "2026-12-05T10:02:00.000Z",
    timeline: [
      { id: "w-status", kind: "StatusChanged", category: "STATUS", actor: "Web", occurredAtUtc: "2026-12-05T10:02:00.000Z", previousValue: "Open", newValue: "InProgress" },
      round2Entry("w-assignee", "2026-12-05T10:02:00.000Z", { fieldName: "Assignee", previousValue: "", newValue: "Karn W." }),
      created,
    ] };
  const merged = m.mergeProjectedIssues(snapshot, [web], [], { serverReceivedAtUtc: "2026-12-05T10:02:01.000Z" })[0];
  assert.equal(merged.title, "Desktop title", "Desktop title edit survives the newer Web package");
  assert.equal(merged.status, "InProgress");
  assert.equal(merged.assignee, "Karn W.");
  assert.equal(merged.updatedAtUtc, "2026-12-05T10:02:00.000Z");
  assert.equal(merged.updatedBy, "Web");
  assert.equal(merged.createdAtUtc, "2026-12-01T00:00:00.000Z");
  assert.deepEqual(merged.timeline.map((entry) => entry.id), ["w-status", "w-assignee", "d-title", "created"]);

  // Same field edited on both sides: the later edit wins even if it arrives first.
  const webTitle = { ...base, title: "Web title (later)", updatedAtUtc: "2026-12-05T10:03:00.000Z",
    timeline: [round2Entry("w-title", "2026-12-05T10:03:00.000Z", { fieldName: "title", newValue: "Web title (later)" }), created] };
  const deskTitleOlder = { ...base, title: "Desktop title (older)", updatedAtUtc: "2026-12-05T10:02:30.000Z",
    timeline: [round2Entry("d-title-2", "2026-12-05T10:02:30.000Z", { fieldName: "Title", newValue: "Desktop title (older)" }), created] };
  const first = m.mergeProjectedIssues([base], [webTitle], [], { serverReceivedAtUtc: "2026-12-05T10:03:01.000Z" });
  const sameField = m.mergeProjectedIssues(first, [deskTitleOlder], [], { serverReceivedAtUtc: "2026-12-05T10:03:05.000Z" })[0];
  assert.equal(sameField.title, "Web title (later)");
  assert.equal(sameField.updatedAtUtc, "2026-12-05T10:03:00.000Z");
});

test("R3 a skewed future clock cannot hijack a field edited moments earlier", () => {
  const m = issueSnapshotMerge;
  const id = "abababab-0000-4000-8000-000000000007";
  const serverReceivedAtUtc = "2026-12-05T10:00:00.000Z";
  const base = round2Issue(id, "ISSUE-008");
  // Previous edit (honest clock) at server time + 5 s.
  const previous = { ...base, priority: "High", updatedBy: "Honest", updatedAtUtc: "2026-12-05T10:00:05.000Z",
    timeline: [round2Entry("p-priority", "2026-12-05T10:00:05.000Z", { fieldName: "Priority", newValue: "High" })] };
  const snapshot = m.mergeProjectedIssues([base], [previous], []);
  // Next claims +10 min but the server received it at 10:00:00.
  const skewed = { ...base, priority: "Low", updatedBy: "Skewed", updatedAtUtc: "2026-12-05T10:10:00.000Z",
    timeline: [round2Entry("n-priority", "2026-12-05T10:10:00.000Z", { fieldName: "Priority", newValue: "Low" })] };
  const merged = m.mergeProjectedIssues(snapshot, [skewed], [], { serverReceivedAtUtc })[0];
  assert.equal(merged.priority, "High", "previous edit is not hijacked by the future clock");
  assert.equal(merged.updatedAtUtc, "2026-12-05T10:00:05.000Z");
  assert.equal(merged.updatedBy, "Honest");
  // Without the server time the legacy client clock decides (backward compatible).
  assert.equal(m.mergeProjectedIssues(snapshot, [skewed], [])[0].priority, "Low");
});

test("R3 legacy records without timelines fall back to last-writer-wins and keep media/timeline unions", () => {
  const m = issueSnapshotMerge;
  const id = "cdcdcdcd-0000-4000-8000-000000000008";
  const older = round2Issue(id, "ISSUE-009", { title: "Old", updatedAtUtc: "2026-12-05T09:00:00.000Z",
    images: [{ id: "img-1", imageRole: "Before", displayOrder: 0, createdAtUtc: "2026-12-05T09:00:00.000Z" }] });
  const newer = round2Issue(id, "ISSUE-009", { title: "New", level: "L9", updatedAtUtc: "2026-12-05T09:30:00.000Z", createdAtUtc: "2026-12-03T00:00:00.000Z",
    images: [{ id: "img-2", imageRole: "After", displayOrder: 1, createdAtUtc: "2026-12-05T09:30:00.000Z" }] });
  const merged = m.mergeProjectedIssues([older], [newer], [])[0];
  assert.equal(merged.title, "New");
  assert.equal(merged.level, "L9");
  assert.deepEqual(merged.images.map((image) => image.id), ["img-1", "img-2"]);
  assert.equal(merged.createdAtUtc, "2026-12-01T00:00:00.000Z", "earliest createdAtUtc");
  const reversed = m.mergeProjectedIssues([newer], [older], [])[0];
  assert.equal(reversed.title, "New", "an older legacy record does not overwrite");
  assert.equal(reversed.updatedAtUtc, "2026-12-05T09:30:00.000Z");
});

// ---------------- R7: server-side Cloud Sync RBAC + project suspension ----------------
const cloudSyncRbac = loadTsModule("src/lib/cloud-sync-rbac.ts", { "./issue-permissions": issuePermissions, "./types": {} });
const r7Tokens = issuePermissions.buildUserIdentityTokens({ displayName: "Karn", email: "karn@example.com" });
const r7Ids = {
  assigned: "a7a7a7a7-0000-4000-8000-000000000001",
  watched: "a7a7a7a7-0000-4000-8000-000000000002",
  other: "a7a7a7a7-0000-4000-8000-000000000003",
  fresh: "a7a7a7a7-0000-4000-8000-000000000004",
};
const r7Image = (id, imageRole = "Before") => ({ id, imageRole, displayOrder: 0, createdAtUtc: "2026-12-01T00:00:00.000Z", fileName: `${id}.png` });
function r7Snapshot() {
  return [
    round2Issue(r7Ids.assigned, "ISSUE-001", { assignee: "Karn", watchers: ["Mali"], images: [r7Image("img-a")] }),
    round2Issue(r7Ids.watched, "ISSUE-002", { assignee: "Somchai", watchers: ["Mali", "Karn"], images: [r7Image("img-w")],
      dueDate: "2026-12-20", timeline: [{ id: "tl-w-1", kind: "Created", category: "CREATED", actor: "Somchai", occurredAtUtc: "2026-12-01T00:00:00.000Z" }] }),
    round2Issue(r7Ids.other, "ISSUE-003", { assignee: "Somchai", watchers: ["Mali"], pinMetersX: 12.5 }),
  ];
}
const r7Edit = (issue, fields) => ({ ...structuredClone(issue), updatedAtUtc: "2026-12-06T08:00:00.000Z", updatedBy: "Karn", ...fields });
const r7Comment = (id) => ({ id, kind: "CommentAdded", category: "COMMENT", actor: "Karn", occurredAtUtc: "2026-12-06T08:00:00.000Z", commentBody: "Checked on site" });
const r7Validate = (issues, opts = {}) => cloudSyncRbac.validateSyncPackageMutationsRbac({
  parsed: { issues, deletedIssueIds: opts.deleted ?? [], teamMembers: opts.teamMembers ?? [] },
  existingIssues: opts.existing ?? r7Snapshot(), actorTokens: opts.tokens ?? r7Tokens, isAdmin: Boolean(opts.isAdmin),
});

test("R15 lifecycle permissions allow project admins and the creator of their own draft", () => {
  const [assigned, watched, other] = r7Snapshot();
  const draft = { ...other, createdBy: "  Karn  ", isPublished: false };
  for (const check of [issuePermissions.canDeleteIssueOnWeb, issuePermissions.canToggleIssuePublishOnWeb]) {
    const allowed = (issue, isAdmin = false, isReadOnly = false) =>
      check({ issue, isAdmin, isReadOnly, userTokens: r7Tokens });
    assert.equal(allowed(draft), true);
    assert.equal(allowed({ ...draft, isPublished: true }), false);
    assert.equal(allowed({ ...draft, isPublished: undefined }), false);
    assert.equal(allowed({ ...assigned, isPublished: false }), false, "Assignee");
    assert.equal(allowed({ ...watched, isPublished: false }), false, "Watcher");
    assert.equal(allowed({ ...other, isPublished: false }), false, "Non-participant");
    assert.equal(allowed(other, true), true);
    assert.equal(allowed(draft, true, true), false);
    assert.equal(allowed(null, true), false);
  }
});

test("R15 Web deletion exports a Desktop tombstone, retains the clash source, and blocks replay", async () => {
  const reference = "clash-group:29aa00e3-77ef-4efd-801e-592f7a1f4177:79c8c246-08cd-41b2-ae77-3ee7d89344bc";
  const issue = round2Issue(r7Ids.other, "ISSUE-003", { sourceType: "Clash", sourceReference: reference });
  const deletion = { issueId: issue.id, deletedAtUtc: "2026-12-06T08:00:00.000Z", deletedBy: "BIM & Admin" };
  const source = { ...deletion, sourceType: "Clash", sourceReference: reference };
  const manual = { ...deletion, issueId: r7Ids.assigned };
  const bytes = await bimsyncExporter.exportBimsyncArchive([], {
    deletedSourceTombstones: [{ ...source, issueId: r7Ids.fresh }],
  }, [], { channelId: r7Ids.watched, isDelta: true, deletions: [deletion, manual], deletedSourceTombstones: [source] });
  const zip = await require("jszip").loadAsync(bytes);
  const manifest = await zip.file("sync-manifest.xml").async("string");
  assert.match(manifest, /sourceType="Clash" sourceReference="ClashGroup\/29aa00e3/);
  const parsed = await bimsyncParser.parseBimsyncArchive(bytes, [], [], false);
  assert.deepEqual(new Set(parsed.deletedIssueIds), new Set([issue.id, manual.issueId]));
  assert.deepEqual(parsed.deletionDetails.find((item) => item.issueId === manual.issueId), manual);
  assert.deepEqual(parsed.deletedSourceTombstones, [source]);
  const summary = issueSnapshotMerge.mergeSourceHistory(null, [issue], parsed);
  assert.deepEqual(summary.deletedSourceTombstones, [source]);
  const merged = issueSnapshotMerge.mergeProjectedIssues([issue], [], parsed.deletedIssueIds);
  assert.deepEqual(merged, []);
  assert.deepEqual(issueSnapshotMerge.mergeProjectedIssues(merged, [issue], parsed.deletedIssueIds), []);
  assert.deepEqual(dedup.clashGuard(reference, [], undefined, merged, summary.deletedSourceTombstones).tombstone, source);
});

test("R15 publication round-trip enforces per-issue RBAC and preserves explicit visibility on legacy replay", async () => {
  const [assigned, watched, other] = r7Snapshot();
  const withdrawal = r7Edit(other, { isPublished: false, timeline: [
    round2Entry(r7Ids.fresh, "2026-12-06T08:00:00.000Z", { fieldName: "IsPublished", previousValue: "Published", newValue: "Draft" }),
  ] });
  const parseDelta = async (issue) => (await bimsyncParser.parseBimsyncArchive(
    await bimsyncExporter.exportBimsyncArchive([issue], {}, [], { isDelta: true }), [], [], false,
  )).issues[0];
  const parsed = await parseDelta(withdrawal);
  assert.equal(parsed.isPublished, false);
  assert.equal(r7Validate([parsed], { isAdmin: true }).ok, true);
  assert.equal(r7Validate([parsed]).status, 403);
  for (const issue of [assigned, watched]) {
    const result = r7Validate([r7Edit(issue, { isPublished: false })]);
    assert.equal(result.status, 403);
    assert.equal(result.violations[0].reason, "visibility");
  }
  assert.equal(r7Validate([r7Edit(assigned, { timeline: withdrawal.timeline })]).status, 403, "History-only visibility edit");
  const draft = issueSnapshotMerge.mergeProjectedIssues([{ ...other, createdBy: "Draft author" }], [parsed], [])[0];
  assert.equal(draft.isPublished, false);
  const editedAt = "2026-12-06T08:01:00.000Z";
  const legacy = await parseDelta({ ...draft, title: "Edited on an old client", isPublished: undefined, updatedAtUtc: editedAt });
  assert.equal(legacy.isPublished, undefined);
  const merged = issueSnapshotMerge.mergeProjectedIssues([draft], [legacy], [])[0];
  assert.equal(merged.isPublished, false);
  assert.equal(merged.title, legacy.title);

  const publish = { ...draft, isPublished: true, updatedAtUtc: "2026-12-06T08:02:00.000Z", timeline: [
    round2Entry(r7Ids.watched, "2026-12-06T08:02:00.000Z", { fieldName: "IsPublished", previousValue: "Draft", newValue: "Published" }),
    ...draft.timeline,
  ] };
  const creator = issuePermissions.buildUserIdentityTokens({ displayName: draft.createdBy });
  assert.equal(r7Validate([publish], { existing: [draft], tokens: creator }).ok, true);
  assert.equal(r7Validate([{ ...publish, title: "Also edit metadata" }], { existing: [draft], tokens: creator }).status, 403);
  assert.equal(issueSnapshotMerge.mergeProjectedIssues([merged], [publish], [])[0].isPublished, true);
  const reassignedCreator = issueSnapshotMerge.mergeProjectedIssues([draft], [
    r7Edit(draft, { createdBy: "Karn", updatedAtUtc: editedAt }),
  ], [])[0];
  assert.equal(reassignedCreator.createdBy, draft.createdBy, "A later package cannot claim authorship");
});

test("R7 admin package may create, update, delete issues and merge the team directory", () => {
  const [assigned, watched, other] = r7Snapshot();
  const res = r7Validate([
    r7Edit(other, { status: "Closed", title: "Renamed", assignee: "Mali", watchers: [] }),
    round2Issue(r7Ids.fresh, "ISSUE-004"),
  ], { isAdmin: true, deleted: [assigned.id, watched.id], teamMembers: [{ displayName: "New Admin", isAdmin: true }] });
  assert.deepEqual(res, { ok: true, allowTeamDirectoryMerge: true });
});

test("R7 issue Assignee may change status, assignee, watchers, comments and media but never merges the team directory", () => {
  const [assigned] = r7Snapshot();
  const res = r7Validate([
    r7Edit(assigned, {
      status: "InProgress", assignee: "Somchai", watchers: ["Mali", "Karn"], priority: "High",
      timeline: [r7Comment("tl-a-1")], images: [r7Image("img-a"), r7Image("img-a-after", "After")],
    }),
    round2Issue(r7Ids.fresh, "ISSUE-004", { createdBy: "Karn" }),
  ], { teamMembers: [{ displayName: "Karn", isAdmin: true }] });
  assert.deepEqual(res, { ok: true, allowTeamDirectoryMerge: false });
});

test("R7 issue Watcher may add comments, After photos and image roles but not status, assignee, watchers or title", () => {
  const [, watched] = r7Snapshot();
  const allowed = r7Validate([r7Edit(watched, {
    timeline: [r7Comment("tl-w-2"), { id: "tl-w-3", kind: "Updated", category: "MEDIA", actor: "Karn", occurredAtUtc: "2026-12-06T08:00:00.000Z", fieldName: "Images" }, ...watched.timeline],
    images: [r7Image("img-w", "After"), r7Image("img-w-after", "After")],
  })]);
  assert.deepEqual(allowed, { ok: true, allowTeamDirectoryMerge: false });

  for (const [label, fields] of [
    ["status", { status: "Closed" }],
    ["assignee", { assignee: "Karn" }],
    ["watchers", { watchers: ["Mali", "Karn", "Somchai"] }],
    ["title", { title: "Watcher rename" }],
    ["status history", { timeline: [{ id: "tl-w-9", kind: "StatusChanged", category: "STATUS", actor: "Karn", occurredAtUtc: "2026-12-06T08:00:00.000Z", previousValue: "Open", newValue: "Closed" }] }],
  ]) {
    const res = r7Validate([r7Edit(watched, fields)]);
    assert.equal(res.ok, false, label);
    assert.equal(res.status, 403, label);
    assert.deepEqual(res.violatedIssueIds, [r7Ids.watched], label);
    assert.match(res.error, /ISSUE-002/, label);
  }
});

test("R7 non-participant is rejected on someone else's issue but unchanged full-snapshot copies pass", () => {
  const snapshot = r7Snapshot();
  const [, , other] = snapshot;
  for (const fields of [{ status: "Closed" }, { timeline: [r7Comment("tl-o-1")] }, { images: [r7Image("img-o")] }, { pinMetersX: 14 }]) {
    const res = r7Validate([r7Edit(other, fields)]);
    assert.equal(res.ok, false, JSON.stringify(fields));
    assert.equal(res.status, 403);
    assert.deepEqual(res.violatedIssueIds, [r7Ids.other]);
    assert.equal(res.violations[0].role, "None");
  }

  // A full snapshot re-sends everybody's issues with harmless representation differences.
  const fullSnapshot = snapshot.map((issue) => ({
    ...structuredClone(issue),
    displayId: issue.displayId.replace("ISSUE-", "ISS-"),
    updatedAtUtc: "2026-12-06T09:00:00.000Z",
    title: ` ${issue.title} `,
    watchers: [...issue.watchers].reverse().map((w) => w.toUpperCase()),
    dueDate: issue.dueDate ? `${issue.dueDate}T00:00:00` : undefined,
    pinMetersX: issue.pinMetersX === undefined ? undefined : issue.pinMetersX + 0.00001,
    customFieldValues: {},
  }));
  assert.deepEqual(r7Validate(fullSnapshot), { ok: true, allowTeamDirectoryMerge: false });

  // A strictly older stale copy cannot win the snapshot merge, so it is not a mutation...
  const stale = { ...structuredClone(other), status: "Open", priority: "Low", updatedAtUtc: "2026-11-30T00:00:00.000Z" };
  assert.deepEqual(r7Validate([stale], { existing: [{ ...other, status: "InProgress" }] }), { ok: true, allowTeamDirectoryMerge: false });
  // ...but an equal timestamp may win the tie and is evaluated.
  assert.equal(r7Validate([{ ...stale, updatedAtUtc: other.updatedAtUtc }], { existing: [{ ...other, status: "InProgress" }] }).status, 403);
  // Nothing to compare against (Local Dev Store): every issue is new.
  assert.equal(r7Validate([r7Edit(other, { status: "Closed" })], { existing: [] }).ok, true);
});

test("R7 non-admin delete of an existing issue is 403; stale tombstones and own unpublished drafts are allowed", () => {
  const snapshot = r7Snapshot();
  const del = r7Validate([], { deleted: [r7Ids.assigned.toUpperCase()] });
  assert.equal(del.ok, false);
  assert.equal(del.status, 403);
  assert.deepEqual(del.violatedIssueIds, [r7Ids.assigned]);
  assert.equal(del.violations[0].reason, "delete");

  assert.deepEqual(r7Validate([], { deleted: ["dead0000-0000-4000-8000-000000000000"] }), { ok: true, allowTeamDirectoryMerge: false });
  const draft = round2Issue(r7Ids.fresh, "ISSUE-004", { isPublished: false, createdBy: "Karn" });
  assert.deepEqual(r7Validate([], { existing: [...snapshot, draft], deleted: [draft.id] }), { ok: true, allowTeamDirectoryMerge: false });
  const othersDraft = { ...draft, createdBy: "Somchai" };
  assert.equal(r7Validate([], { existing: [...snapshot, othersDraft], deleted: [draft.id] }).status, 403);
});

test("R7 push guard parses the package: 403 before acceptance, team_directory.json stripped for non-admins", async () => {
  const JSZip = require("jszip");
  const guardModule = loadTsModule("src/lib/cloud-sync-push-guard.ts", {
    "./bimsync-parser": bimsyncParser,
    "./cloud-issues-store": { getSnapshotStateForRbac: async () => { throw new Error("deps.loadSnapshot expected"); } },
    "./cloud-sync-rbac": cloudSyncRbac,
    "./issue-permissions": issuePermissions,
    "./r2-storage": r2Storage,
    "./types": {},
  });
  const team = [{ displayName: "Karn", email: "karn@example.com", role: "Modeler", department: "", disciplineCode: "MEP", isAdmin: true }];
  const baseline = await bimsyncParser.parseBimsyncArchive(await bimsyncExporter.exportBimsyncArchive(r7Snapshot(), {}, []), [], [], false);
  const loadSnapshot = async () => ({ issues: baseline.issues, teamMembers: [] });
  const scope = { projectId: "prj-r7", buildingId: "bld-r7" };
  const actor = { displayName: "Karn", email: "karn@example.com" };
  const toBase64 = (bytes) => Buffer.from(bytes).toString("base64");

  const [, watched] = r7Snapshot();
  const commentPkg = await bimsyncExporter.exportBimsyncArchive(
    [r7Edit(watched, { timeline: [r7Comment("tl-w-2"), ...watched.timeline] })], {}, team, { isDelta: true });
  const ok = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: false, actor, storageProvider: "inline", packageBase64: toBase64(commentPkg) }, { loadSnapshot });
  assert.equal(ok.ok, true);
  assert.equal(ok.strippedTeamDirectory, true);
  const sanitized = await JSZip.loadAsync(Buffer.from(ok.packageBase64, "base64"));
  assert.equal(sanitized.file("team_directory.json"), null, "non-admin team directory removed");
  assert.ok(sanitized.file("sync-manifest.xml"));
  assert.equal(ok.byteSize, Buffer.from(ok.packageBase64, "base64").byteLength);

  const statusPkg = await bimsyncExporter.exportBimsyncArchive([r7Edit(watched, { status: "Closed" })], {}, [], { isDelta: true });
  const denied = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: false, actor, storageProvider: "inline", packageBase64: toBase64(statusPkg) }, { loadSnapshot });
  assert.equal(denied.ok, false);
  assert.equal(denied.status, 403);
  assert.deepEqual(denied.violatedIssueIds, [r7Ids.watched]);

  // R2: the sanitized object is written back to the same key; admins skip the download entirely.
  let written = null;
  const r2 = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: false, actor, storageProvider: "r2", storageKey: "bimsync/prj-r7/bld-r7/x.bimsync" },
    { loadSnapshot, readR2Bytes: async () => commentPkg, writeR2Bytes: async (key, bytes) => { written = { key, bytes }; return true; } });
  assert.equal(r2.ok, true);
  assert.equal(written.key, "bimsync/prj-r7/bld-r7/x.bimsync");
  assert.equal((await JSZip.loadAsync(written.bytes)).file("team_directory.json"), null);
  const admin = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: true, actor, storageProvider: "r2", storageKey: "k" },
    { readR2Bytes: async () => { throw new Error("admin pushes are not downloaded"); } });
  assert.deepEqual(admin, { ok: true, strippedTeamDirectory: false });

  const unreadable = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: false, actor, storageProvider: "r2", storageKey: "k" }, { loadSnapshot, readR2Bytes: async () => null });
  assert.equal(unreadable.ok, false);
  assert.equal(unreadable.status, 503);
  const noSnapshot = await guardModule.enforceSyncPushRbac(
    { ...scope, isAdmin: false, actor, storageProvider: "inline", packageBase64: toBase64(commentPkg) }, { loadSnapshot: async () => null });
  assert.equal(noSnapshot.status, 503);
});

test("R7 suspended project members are excluded from the projected team directory", () => {
  const members = [
    { displayName: "Karn", email: "karn@example.com" },
    { displayName: "Mali", email: "" },
    { displayName: "Somchai", email: "somchai@example.com" },
  ];
  assert.deepEqual(
    cloudIssuesStore.excludeSuspendedTeamMembers(members, [{ email: "KARN@example.com", display_name: "" }, { email: null, display_name: "mali" }]),
    [{ displayName: "Somchai", email: "somchai@example.com" }]);
  assert.equal(cloudIssuesStore.excludeSuspendedTeamMembers(members, []), members);
});

test("R7 project-level is_suspended member is blocked with 403 on Desktop Cloud Sync auth", async () => {
  const headers = { get: (name) => (name.toLowerCase() === "x-bim-desktop-token" ? "bim_desk_suspended" : null) };
  const profile = (userPatch) => ({
    tokenId: "t-susp", expiresAtUtc: new Date(Date.now() + 60_000).toISOString(),
    user: { id: "u-susp", email: "karn@example.com", displayName: "Karn", provider: "google", providerLabel: "Google / Gmail",
      isSuperAdmin: false, isLockedOwner: false, projectRoles: [{ projectId: "prj-2", role: "Assignee" }], ...userPatch },
  });

  // Supabase path: suspended memberships are listed separately from projectRoles.
  const supabaseSuspended = profile({ suspendedProjectIds: ["prj-1"] });
  for (const minRole of ["member", "writer"]) {
    const res = await desktopAuthStore.authenticateDesktopSyncRequest({ headers }, { projectId: "prj-1", minRole, verifyDesktopTokenFn: async () => supabaseSuspended });
    assert.equal(res.ok, false, minRole);
    assert.equal(res.status, 403, minRole);
    assert.match(res.error, /suspended/i);
  }
  // Same account still syncs a project where it is not suspended.
  assert.equal((await desktopAuthStore.authenticateDesktopSyncRequest({ headers }, { projectId: "prj-2", minRole: "writer", verifyDesktopTokenFn: async () => supabaseSuspended })).ok, true);

  // Local Dev rows flag suspension inline on the role entry.
  const inlineSuspended = profile({ projectRoles: [{ projectId: "prj-1", role: "TeamAdmin", isSuspended: true }] });
  const inline = await desktopAuthStore.authenticateDesktopSyncRequest({ headers }, { projectId: "prj-1", minRole: "member", verifyDesktopTokenFn: async () => inlineSuspended });
  assert.equal(inline.status, 403);
  assert.match(inline.error, /suspended/i);
  assert.equal(desktopAuthStore.isDesktopProjectSuspended(inlineSuspended.user, "prj-1"), true);
  assert.equal(desktopAuthStore.isDesktopProjectSuspended(supabaseSuspended.user, "prj-2"), false);

  // The shared Desktop Cloud Sync gate (ping / pull / push / presign) returns the same 403.
  const authz = await cloudSyncDesktopAuth.authorizeDesktopCloudSync({ headers }, {
    projectId: "prj-1", buildingId: "bld-1", minRole: "member",
    options: { verifyDesktopTokenFn: async () => supabaseSuspended },
  });
  assert.equal(authz.ok, false);
  assert.equal(authz.status, 403);
  assert.match(authz.error, /suspended/i);
});

test("R7 snapshot projection drops suspended project_members from a bundled team directory", async () => {
  const directory = JSON.stringify({ Members: [
    { DisplayName: "Karn", Email: "karn@example.com", IsAdmin: false },
    { DisplayName: "Somchai", Email: "somchai@example.com", IsAdmin: true },
  ] });
  const bytes = await projectionArchive(`<Issue id="${projectionIssueId}"><Title>Clash</Title><Status>Open</Status></Issue>`,
    [["team_directory.json", Buffer.from(directory)]]);
  const pkg = { package_id: "pkg-dir", projection_cursor: 1, created_at_utc: "2026-11-10T00:00:00Z", storage_provider: "inline",
    package_base64: Buffer.from(bytes).toString("base64") };
  let snapshot = null;
  const memberQueries = [];
  const svc = {
    from(table) {
      let fields;
      const filters = new Map();
      const q = {
        select(value) { fields = value; return q; }, eq(k, v) { filters.set(k, v); return q; },
        gt() { return q; }, order() { return q; }, limit() { return q; }, abortSignal() { return q; },
        async maybeSingle() {
          if (table === "buildings") return { data: { id: projectionScope.buildingId } };
          if (table === "cloud_building_issue_snapshots") return { data: snapshot };
          return { data: pkg };
        },
        then(resolve) {
          if (table === "project_members") {
            memberQueries.push(Object.fromEntries(filters));
            return Promise.resolve({ data: [{ email: "karn@example.com", display_name: "Karn" }] }).then(resolve);
          }
          return Promise.resolve({ data: snapshot ? [] : [pkg] }).then(resolve);
        },
      };
      return q;
    },
    rpc(name, { payload }) {
      return { async abortSignal() {
        if (name === "fn_sync_relational_cloud_issues") return { error: { code: "PGRST202" } };
        snapshot = payload;
        return { data: true };
      } };
    },
  };
  const result = await cloudIssuesStore.getBuildingIssueSnapshot(projectionScope, { client: svc });
  assert.deepEqual(result.teamMembers.map((m) => m.displayName), ["Somchai"]);
  assert.deepEqual(memberQueries, [{ project_id: projectionScope.projectId, is_suspended: true }]);
});

test("R13 restores direction, up, FOV and rotated Section Box without translating directions", () => {
  const origin = { x: 20, y: 10, z: 2, rotDeg: 45 };
  const direction = { x: 1, y: 0, z: 0 };
  assert.deepEqual(coord3d.bimDirectionToThree(direction, origin),
    coord3d.bimDirectionToThree(direction, { ...origin, x: 0, y: 0, z: 0 }));
  const source = { posX: 20, posY: 10, posZ: 4, dirX: 1, dirY: 0, dirZ: 0, upX: 0, upY: 0, upZ: 2, fov: 130, isPerspective: false };
  const pose = coord3d.bimCameraPoseToThree(source, origin);
  assert.deepEqual(pose.up, { x: 0, y: 1, z: -0 });
  assert.equal(pose.fov, 120);
  assert.equal(pose.isPerspective, false);
  assert.ok(Math.abs(pose.target.x - Math.sqrt(18)) < 1e-8);
  const fallback = coord3d.bimCameraPoseToThree({ ...source, dirX: 0, upZ: NaN, fov: NaN }, origin);
  assert.deepEqual(fallback.up, { x: 0, y: 1, z: 0 });
  assert.equal(fallback.target.z, -6);
  assert.equal(fallback.fov, 48);
  const box = { minX: 20, maxX: 22, minY: 10, maxY: 12, minZ: 2, maxZ: 2.1 };
  const bounds = coord3d.bimSectionBoxToThreeBounds(box, origin);
  assert.deepEqual(bounds, { min: { x: -1.4142, y: 0, z: -2.8284 }, max: { x: 1.4142, y: 0.1, z: -0 } });
  assert.deepEqual(sectionBoxUtils.applySectionBoxOffsets(bounds, sectionBoxUtils.ZERO_SECTION_BOX_OFFSETS, undefined, true), bounds);
  assert.equal(coord3d.bimSectionBoxToThreeBounds({ ...box, maxX: 19 }, origin), undefined);
});

test("R14 round-trips typed element references and only matches IDs in the appropriate namespace", async () => {
  const zip = new JSZip();
  zip.file("sync-manifest.xml", '<BimSyncPackage><Issues><Issue id="ed2dbb96-0d99-456f-bea1-55d95d35b957"><ElementRefs><Ref role="SideA" model="STR-V1.ifc" elementId="42" idKind="ifcExpress" ifcGlobalId="Ifc42"/><Ref model="STR_V1.nwc" elementId="42"/></ElementRefs></Issue></Issues></BimSyncPackage>');
  const imported = await bimsyncParser.parseBimsyncArchive(zip);
  const [ifc, legacy] = imported.issues[0].elementRefs;
  assert.equal(legacy.idKind, "revit");
  assert.equal(ifc.ifcGlobalId, "Ifc42");
  const exported = await bimsyncExporter.exportBimsyncArchive(imported.issues);
  const reimported = await bimsyncParser.parseBimsyncArchive(exported);
  assert.deepEqual(reimported.issues[0].elementRefs, [ifc, legacy]);
  const names = ["STR-V2.ifc", "ARC-V1.ifc"];
  assert.equal(dedup.issueRefMatchesIfcElement(legacy, { expressId: 42 }, names[0], names), false);
  assert.equal(dedup.issueRefMatchesIfcElement(legacy, { expressId: 4, revitElementId: "42" }, names[0], names), true);
  assert.equal(dedup.issueRefMatchesIfcElement(ifc, { expressId: 42, globalId: "Different" }, names[0], names), false);
  assert.equal(dedup.issueRefMatchesIfcElement(ifc, { expressId: 43, globalId: "Ifc42" }, names[0], names), true);
  assert.equal(dedup.issueRefMatchesIfcElement(ifc, { expressId: 42, globalId: "Ifc42" }, names[1], names), false);

  // Renamed NWC vs IFC fallback for Revit refs (e.g. SN-FP NWC vs SN IFC) + Name ":<id>" suffix fallback,
  // while exact-stem models stay scoped and ifcExpress refs never cross-match another model.
  const towerModels = ["ITG-T5C-EE-ALL-V26", "ITG-T5C-SN-ALL-V26", "ITG-T5C-AR-ALL-V26", "ITG-T5C-ST-ALL-V26"];
  const snFpRef = { role: "SideB", model: "ITG_T5C_SN-FP_ALL_V26.nwc", elementId: 1684603, idKind: "revit" };
  const stRef = { role: "SideA", model: "ITG_T5C_ST_ALL_V26.nwc", elementId: 9931331, idKind: "revit" };
  const ifcMissingModelRef = { role: "SideA", model: "UNLOADED-MODEL.ifc", elementId: 77, idKind: "ifcExpress" };
  assert.equal(dedup.issueRefMatchesIfcElement(snFpRef, { expressId: 12, revitElementId: "1684603" }, "ITG-T5C-SN-ALL-V26", towerModels), true);
  assert.equal(dedup.issueRefMatchesIfcElement(snFpRef, { expressId: 12, name: "Pipe Types:Standard:1684603" }, "ITG-T5C-SN-ALL-V26", towerModels), true);
  assert.equal(dedup.issueRefMatchesIfcElement(snFpRef, { expressId: 1684603 }, "ITG-T5C-SN-ALL-V26", towerModels), false);
  assert.equal(dedup.issueRefMatchesIfcElement(stRef, { expressId: 5, revitElementId: "9931331" }, "ITG-T5C-ST-ALL-V26", towerModels), true);
  assert.equal(dedup.issueRefMatchesIfcElement(stRef, { expressId: 5, revitElementId: "9931331" }, "ITG-T5C-SN-ALL-V26", towerModels), false);
  assert.equal(dedup.issueRefMatchesIfcElement(ifcMissingModelRef, { expressId: 77 }, "ITG-T5C-ST-ALL-V26", towerModels), false);
});

test("R6 falls back to the building origin and aligns independently calibrated models", () => {
  const building = { x: 10, y: 3, z: 0, rotDeg: 0 };
  const model = { x: 12, y: 4, z: 2, rotDeg: 90 };
  assert.equal(coord3d.resolveModelOriginOffset(undefined, building), building);
  assert.equal(coord3d.resolveModelOriginOffset(model, building), model);
  assert.equal(coord3d.parseModelOriginOffset({ ...model, x: Infinity }), undefined);
  assert.deepEqual(coord3d.modelOriginTransform(undefined, building, { x: 3200, y: 0, z: 0 }),
    { angle: 0, translation: { x: 0, y: 0, z: 0 } });
  const transform = coord3d.modelOriginTransform(model, building, { x: 0, y: 0, z: 0 });
  assert.deepEqual(transform, { angle: -Math.PI / 2, translation: { x: 2, y: 2, z: -1 } });
});

test("R6 persists and clears an origin only for the scoped cloud model", async () => {
  const devDir = fs.mkdtempSync(path.join(require("node:os").tmpdir(), "bim-origin-test-"));
  const opts = { devDir, forceLocal: true, allowLocalFallbackOverride: true };
  try {
    const model = await cloudModelsStore.upsertCloudBuildingModel({
      projectId: "p", buildingId: "b", id: "m", fileName: "part.ifc", storageKey: "part.ifc",
    }, opts);
    assert.equal(model.ok, true);
    const offset = { x: 1, y: 2, z: 3, rotDeg: 45 };
    assert.equal((await cloudModelsStore.updateCloudModelOriginOffset("p", "other", "m", offset, opts)).status, 404);
    assert.equal((await cloudModelsStore.updateCloudModelOriginOffset("p", "b", "m", offset, opts)).ok, true);
    assert.deepEqual((await cloudModelsStore.listCloudBuildingModels("p", "b", opts)).models[0].originOffset, offset);
    assert.equal((await cloudModelsStore.updateCloudModelOriginOffset("p", "b", "m", null, opts)).ok, true);
    assert.equal((await cloudModelsStore.listCloudBuildingModels("p", "b", opts)).models[0].originOffset, undefined);
  } finally {
    fs.rmSync(devDir, { recursive: true, force: true });
  }
});

test("R6 cloud readers keep existing models available before migration 013", async () => {
  const selections = [];
  const row = { id: "m", project_id: "p", building_id: "b", file_name: "legacy.ifc", is_active: true };
  const oldSchema = {
    from() {
      let hasNewField = false;
      const chain = {
        select(fields) { selections.push(fields); hasNewField = fields.includes("origin_offset_json"); return chain; },
        eq() { return chain; },
        order() { return chain; },
        then(resolve) {
          return Promise.resolve(hasNewField
            ? { data: null, error: { code: "42703", message: "column origin_offset_json does not exist" } }
            : { data: [row], error: null }).then(resolve);
        },
      };
      return chain;
    },
  };
  const result = await cloudModelsStore.listCloudBuildingModels("p", "b", { supabaseOverride: oldSchema });
  assert.equal(result.ok, true);
  assert.equal(result.models[0].originOffset, undefined);
  assert.deepEqual(selections.map(fields => fields.includes("origin_offset_json")), [true, false]);
});

// ── Web Orbit / Clash Auto-Assign / Viewpoint parity round ───────────────────────────────────
const navisOrbit = loadTsModule("src/lib/navis-orbit-math.ts");
const v3 = (x, y, z) => ({ x, y, z });
const vsub = (a, b) => v3(a.x - b.x, a.y - b.y, a.z - b.z);
const vlen = (a) => Math.hypot(a.x, a.y, a.z);
const vnorm = (a) => { const l = vlen(a); return v3(a.x / l, a.y / l, a.z / l); };
const vdot = (a, b) => a.x * b.x + a.y * b.y + a.z * b.z;
const vcross = (a, b) => v3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

test("navis orbit: zero delta never moves the camera and an off-axis pivot keeps its distance", () => {
  const cameraPos = v3(10, 6, 12);
  const target = v3(0, 0, 0);
  const pivot = v3(4, 1, -3); // deliberately off the view axis
  const still = navisOrbit.orbitAroundOffAxisPivot({ cameraPos, target, pivot, deltaAzimuth: 0, deltaElevation: 0 });
  assert.deepEqual(still.cameraPos, cameraPos, "no camera jump on pointer down");
  assert.deepEqual(still.target, target, "target untouched");
  assert.notEqual(still.cameraPos, cameraPos, "returns a copy, not the caller's vector");

  const startDist = vlen(vsub(cameraPos, pivot));
  let cam = cameraPos;
  let tgt = target;
  for (const [az, el] of [[0.3, 0.1], [-0.7, 0.2], [1.4, -0.35], [0.05, 0.05]]) {
    const next = navisOrbit.orbitAroundOffAxisPivot({ cameraPos: cam, target: tgt, pivot, deltaAzimuth: az, deltaElevation: el });
    cam = next.cameraPos;
    tgt = next.target;
    assert.ok(Math.abs(vlen(vsub(cam, pivot)) - startDist) < 1e-9, "camera stays on the pivot sphere");
  }
  // Camera and target rotate together: the view distance is rigid as well.
  assert.ok(Math.abs(vlen(vsub(cam, tgt)) - vlen(vsub(cameraPos, target))) < 1e-9, "camera-target distance preserved");
});

test("navis orbit: turntable yaw introduces no roll and pitch clamps at the poles", () => {
  const up = navisOrbit.WORLD_UP;
  let cam = v3(8, 3, 8);
  let tgt = v3(0, 1, 0);
  for (let i = 0; i < 12; i++) {
    const next = navisOrbit.orbitAroundOffAxisPivot({ cameraPos: cam, target: tgt, pivot: v3(1, 0, 2), deltaAzimuth: 0.4, deltaElevation: 0.05 });
    cam = next.cameraPos;
    tgt = next.target;
    // No roll: the camera's right vector stays horizontal (perpendicular to world up).
    const forward = vnorm(vsub(tgt, cam));
    const right = vnorm(vcross(forward, up));
    assert.ok(Math.abs(vdot(right, up)) < 1e-9, "right vector stays horizontal");
  }

  const minPolar = 0.05;
  const maxPolar = Math.PI - 0.05;
  const up90 = navisOrbit.orbitAroundOffAxisPivot({ cameraPos: v3(0, 2, 10), target: v3(0, 0, 0), pivot: v3(0, 0, 0), deltaAzimuth: 0, deltaElevation: 10, minPolar, maxPolar });
  const polarTop = navisOrbit.polarAngleOf(up90.cameraPos, up90.target);
  assert.ok(polarTop >= minPolar - 1e-9, `never flips over the top (polar ${polarTop})`);
  const down90 = navisOrbit.orbitAroundOffAxisPivot({ cameraPos: v3(0, 2, 10), target: v3(0, 0, 0), pivot: v3(0, 0, 0), deltaAzimuth: 0, deltaElevation: -10, minPolar, maxPolar });
  const polarBottom = navisOrbit.polarAngleOf(down90.cameraPos, down90.target);
  assert.ok(polarBottom <= maxPolar + 1e-9, `never flips under the bottom (polar ${polarBottom})`);
  assert.ok(Math.abs(down90.appliedElevation) < 10, "elevation was clamped");
});

test("navis dolly: zooming never stalls near the target and pushes the target forward", () => {
  const minTargetDist = 0.6;
  let cam = v3(0, 0, 10);
  let tgt = v3(0, 0, 0);
  let pushed = false;
  for (let i = 0; i < 40; i++) {
    const dir = vnorm(vsub(tgt, cam));
    const next = navisOrbit.computeDepthAwareDolly({ cameraPos: cam, target: tgt, cursorRayDir: dir, wheelDelta: -240, minTargetDist });
    assert.ok(next.moveDistance > 0, `step ${i} still moves the camera`);
    assert.ok(next.moveDistance >= minTargetDist * 0.05, `step ${i} does not shrink towards zero`);
    pushed ||= next.targetPushed;
    assert.ok(vlen(vsub(next.target, next.cameraPos)) >= minTargetDist - 1e-9, "target stays at least minTargetDist ahead");
    cam = next.cameraPos;
    tgt = next.target;
  }
  assert.ok(pushed, "target was pushed forward once the camera reached it");
  assert.ok(cam.z < 0, "camera flew past the original target instead of stalling");

  // Depth under the cursor drives the step size: a near surface means small steps.
  const near = navisOrbit.computeDepthAwareDolly({ cameraPos: v3(0, 0, 10), target: v3(0, 0, 0), cursorRayDir: v3(0, 0, -1), hitDistance: 2, wheelDelta: -100, minTargetDist });
  const far = navisOrbit.computeDepthAwareDolly({ cameraPos: v3(0, 0, 10), target: v3(0, 0, 0), cursorRayDir: v3(0, 0, -1), hitDistance: 50, wheelDelta: -100, minTargetDist });
  assert.ok(near.moveDistance < far.moveDistance, "near hit gives a finer step");
  // Zoom in then out by the same delta returns to the start along the ray.
  const back = navisOrbit.computeDepthAwareDolly({ cameraPos: far.cameraPos, target: far.target, cursorRayDir: v3(0, 0, -1), hitDistance: 50 - far.moveDistance, wheelDelta: 100, minTargetDist });
  assert.ok(Math.abs(back.cameraPos.z - 10) < 1e-6, `zoom out mirrors zoom in (z=${back.cameraPos.z})`);
  assert.ok(far.moveDistance > 10 && far.moveDistance < 15, `100px notch steps ~24% of depth (${far.moveDistance})`);
});

test("navis dolly glide: exponential smoothing is frame-rate consistent and snaps cleanly to goal", () => {
  const start = { cameraPos: v3(0, 0, 20), target: v3(0, 0, 0) };
  const goal = { goalCameraPos: v3(0, 0, 10), goalTarget: v3(0, 0, -2) };

  // Two 16ms ticks equal one 32ms tick (frame-rate independent half-life glide).
  const one32 = navisOrbit.stepSmoothZoomGlide({ ...start, ...goal, dtMs: 32, halfLifeMs: 38 });
  const twoA = navisOrbit.stepSmoothZoomGlide({ ...start, ...goal, dtMs: 16, halfLifeMs: 38 });
  const twoB = navisOrbit.stepSmoothZoomGlide({ cameraPos: twoA.cameraPos, target: twoA.target, ...goal, dtMs: 16, halfLifeMs: 38 });
  assert.ok(!one32.done && one32.cameraPos.z < 20 && one32.cameraPos.z > 10);
  assert.ok(Math.abs(one32.cameraPos.z - twoB.cameraPos.z) < 1e-9);
  assert.ok(Math.abs(one32.target.z - twoB.target.z) < 1e-9);

  // dtMs = 0 leaves position unchanged and does not crash; huge dtMs clamps cleanly.
  const zero = navisOrbit.stepSmoothZoomGlide({ ...start, ...goal, dtMs: 0, halfLifeMs: 38 });
  assert.deepEqual(zero.cameraPos, start.cameraPos);
  assert.equal(zero.done, false);

  // Near the goal within snapEpsilon, stepSmoothZoomGlide snaps exactly and finishes.
  const nearDone = navisOrbit.stepSmoothZoomGlide({
    cameraPos: v3(0, 0, 10.0005),
    target: v3(0, 0, -1.9996),
    ...goal,
    dtMs: 16,
    halfLifeMs: 38,
    snapEpsilon: 1e-3,
  });
  assert.equal(nearDone.done, true);
  assert.deepEqual(nearDone.cameraPos, goal.goalCameraPos);
  assert.deepEqual(nearDone.target, goal.goalTarget);
});

test("navis pivot: the point under the cursor beats an off-screen selection", () => {
  const fallbackTarget = v3(0, 0, 0);
  const selectedCenter = v3(50, 0, 50);
  const cursorHit = v3(3, 1, 2);
  assert.deepEqual(navisOrbit.selectOrbitPivot({ cursorHit, selectedCenter, isSelectedInView: false, fallbackTarget }),
    { point: cursorHit, source: "cursor" });
  assert.equal(navisOrbit.selectOrbitPivot({ cursorHit, selectedCenter, isSelectedInView: true, fallbackTarget }).source, "cursor");
  assert.equal(navisOrbit.selectOrbitPivot({ selectedCenter, isSelectedInView: true, screenCenterHit: v3(1, 1, 1), fallbackTarget }).source, "selection");
  assert.equal(navisOrbit.selectOrbitPivot({ selectedCenter, isSelectedInView: false, screenCenterHit: v3(1, 1, 1), fallbackTarget }).source, "screen-center");
  assert.equal(navisOrbit.selectOrbitPivot({ selectedCenter, isSelectedInView: false, fallbackTarget }).source, "target");
  assert.ok(navisOrbit.isNdcInView(v3(0.2, -0.9, 0.5)));
  assert.ok(!navisOrbit.isNdcInView(v3(1.2, 0, 0.5)), "off to the side");
  assert.ok(!navisOrbit.isNdcInView(v3(0, 0, 1.2)), "behind the camera");
});

test("clash auto-assign: '|' and ';' patterns, case-insensitive, inactive rules skipped, first match wins", () => {
  const rules = [
    { id: "r0", isActive: false, pattern: "MEP", assignee: "Inactive", defaultPriority: "Critical" },
    { id: "r1", isActive: true, pattern: "  ", assignee: "Blank" },
    { id: "r2", isActive: true, pattern: "ST vs AR | arch", assignee: "Somchai", defaultPriority: "High" },
    { id: "r3", isActive: true, pattern: "mep;Duct", assignee: "Karn", defaultPriority: "Low" },
    { id: "r4", isActive: true, pattern: "duct", assignee: "Later" },
  ];
  assert.equal(dedup.matchClashAutoAssignRule("01_st VS ar_Columns", rules)?.id, "r2");
  assert.equal(dedup.matchClashAutoAssignRule("Architecture walls", rules)?.id, "r2");
  assert.equal(dedup.matchClashAutoAssignRule("MEP_vs_ST", rules)?.id, "r3", "inactive r0 skipped");
  assert.equal(dedup.matchClashAutoAssignRule("DUCTWORK", rules)?.id, "r3", "first match wins over r4");
  assert.equal(dedup.matchClashAutoAssignRule("Plumbing", rules), null);
  assert.equal(dedup.matchClashAutoAssignRule("", rules), null);
  assert.equal(dedup.matchClashAutoAssignRule("MEP", null), null);

  // Desktop camelCase JSON (string or ordinal priority, missing isActive = active).
  const normalized = dedup.normalizeClashAutoAssignRules([
    { id: "a", pattern: "MEP", assignee: "Karn", defaultPriority: "high" },
    { Id: "b", IsActive: false, Pattern: "ST", Assignee: "Nok", DefaultPriority: 3 },
    { id: "c", pattern: "AR", assignee: "Bee", defaultPriority: "" },
  ]);
  assert.equal(normalized[0].isActive, true);
  assert.equal(normalized[0].defaultPriority, "High");
  assert.equal(normalized[1].isActive, false);
  assert.equal(normalized[1].defaultPriority, "Critical");
  assert.equal(normalized[2].defaultPriority, undefined);
});

test("clash auto-assign: rules fill only an empty assignee; batch overrides win", () => {
  const rules = [{ id: "r", isActive: true, pattern: "MEP", assignee: "Karn", defaultPriority: "High" }];
  const fromRule = dedup.resolveClashIssueAssignment({ clashTestName: "MEP vs ST", clashAssignee: "", fallbackPriority: "Normal", rules });
  assert.equal(fromRule.assignee, "Karn");
  assert.equal(fromRule.priority, "High");
  assert.ok(fromRule.assigneeFromRule && fromRule.priorityFromRule);

  const existing = dedup.resolveClashIssueAssignment({ clashTestName: "MEP vs ST", clashAssignee: "Nok", fallbackPriority: "Normal", rules });
  assert.equal(existing.assignee, "Nok", "clash report assignee kept");
  assert.equal(existing.priority, "Normal");
  assert.ok(!existing.assigneeFromRule && !existing.priorityFromRule);

  const fixed = dedup.resolveClashIssueAssignment({ clashTestName: "MEP vs ST", fallbackPriority: "Normal", rules,
    overrides: { assigneeMode: "fixed", assignee: "Bee", priorityMode: "fixed", priority: "Low" } });
  assert.equal(fixed.assignee, "Bee");
  assert.equal(fixed.priority, "Low");
  assert.ok(!fixed.assigneeFromRule && !fixed.priorityFromRule);

  const noMatch = dedup.resolveClashIssueAssignment({ clashTestName: "AR", fallbackPriority: "Low", rules });
  assert.equal(noMatch.assignee, "");
  assert.equal(noMatch.priority, "Low");
});

test("team_directory.json AutoAssignRules round-trip through exporter, parser and snapshot history", async () => {
  const issue = round2Issue("6c0a8f5e-1a2b-4c3d-8e9f-0a1b2c3d4e5f", "ISSUE-001", { title: "Rule carrier" });
  const members = [{ displayName: "Karn", email: "karn@example.com", role: "MEP", department: "", disciplineCode: "MEP", isAdmin: true }];
  const rules = [
    { id: "r1", isActive: true, pattern: "MEP|Duct", assignee: "Karn", defaultPriority: "High", updatedAtUtc: "2026-11-01T00:00:00.000Z" },
    { id: "r2", isActive: false, pattern: "ST", assignee: "Nok" },
  ];
  const bytes = await bimsyncExporter.exportBimsyncArchive([issue], { clashAutoAssignRules: rules }, members);
  const zip = await JSZip.loadAsync(bytes);
  const dir = JSON.parse(await zip.file("team_directory.json").async("string"));
  assert.equal(dir.AutoAssignRules.length, 2);
  assert.equal(dir.AutoAssignRules[1].DefaultPriority, "", "missing priority exported as empty string");

  const parsed = await bimsyncParser.parseBimsyncArchive(bytes);
  assert.deepEqual(parsed.summary.clashAutoAssignRules.map((r) => [r.id, r.isActive, r.pattern, r.assignee, r.defaultPriority]),
    [["r1", true, "MEP|Duct", "Karn", "High"], ["r2", false, "ST", "Nok", undefined]]);
  assert.equal(parsed.teamMembers[0].displayName, "Karn");

  // Backward compatibility: no rules key → summary has no clashAutoAssignRules, and history keeps the last rules.
  const legacyBytes = await bimsyncExporter.exportBimsyncArchive([issue], {}, members);
  const legacyDir = JSON.parse(await (await JSZip.loadAsync(legacyBytes)).file("team_directory.json").async("string"));
  assert.equal("AutoAssignRules" in legacyDir, false, "no rules written when the summary never had any");
  const legacy = await bimsyncParser.parseBimsyncArchive(legacyBytes);
  assert.equal("clashAutoAssignRules" in legacy.summary, false);
  const carried = issueSnapshotMerge.mergeSourceHistory(parsed.summary, legacy.issues, legacy);
  assert.equal(carried.clashAutoAssignRules.length, 2, "package without rules keeps the previous rules");
  const cleared = issueSnapshotMerge.mergeSourceHistory(parsed.summary, parsed.issues, { ...parsed, summary: { ...parsed.summary, clashAutoAssignRules: [] } });
  assert.deepEqual(cleared.clashAutoAssignRules, [], "an explicit empty rule list clears the rules");

  // Desktop camelCase team directory (members + autoAssignRules) parses too.
  const desktopZip = await JSZip.loadAsync(legacyBytes);
  desktopZip.file("team_directory.json", "﻿" + JSON.stringify({
    members: [{ displayName: "Somchai", email: "s@example.com", role: "ST", disciplineCode: "ST", isAdmin: false }],
    autoAssignRules: [{ id: "d1", isActive: true, pattern: "st vs ar", assignee: "Somchai", defaultPriority: "Critical" }],
  }));
  const desktop = await bimsyncParser.parseBimsyncArchive(await desktopZip.generateAsync({ type: "uint8array" }));
  assert.equal(desktop.teamMembers[0].displayName, "Somchai");
  assert.equal(desktop.summary.clashAutoAssignRules[0].defaultPriority, "Critical");
  assert.equal(dedup.matchClashAutoAssignRule("ST VS AR level 3", desktop.summary.clashAutoAssignRules)?.assignee, "Somchai");
});

test("getPriorityTheme returns dotClass and badgeClass with Normal fallback", () => {
  const statusTheme = loadTsModule("src/lib/status-theme.ts", { "./types": {} });
  assert.deepEqual(statusTheme.getPriorityTheme("Critical"), statusTheme.ISSUE_PRIORITY_THEME.Critical);
  assert.deepEqual(statusTheme.getPriorityTheme("High"), statusTheme.ISSUE_PRIORITY_THEME.High);
  assert.deepEqual(statusTheme.getPriorityTheme("Normal"), statusTheme.ISSUE_PRIORITY_THEME.Normal);
  assert.deepEqual(statusTheme.getPriorityTheme("Low"), statusTheme.ISSUE_PRIORITY_THEME.Low);
  assert.equal(statusTheme.getPriorityTheme("Critical").dotClass, "bg-bim-danger");
  assert.equal(statusTheme.getPriorityTheme("High").dotClass, "bg-bim-warn");
  assert.equal(statusTheme.getPriorityTheme("Normal").dotClass, "bg-bim-ink3");
  assert.equal(statusTheme.getPriorityTheme("Low").dotClass, "bg-slate-400");
  assert.deepEqual(statusTheme.getPriorityTheme(undefined), statusTheme.ISSUE_PRIORITY_THEME.Normal);
  assert.deepEqual(statusTheme.getPriorityTheme(null), statusTheme.ISSUE_PRIORITY_THEME.Normal);
  assert.deepEqual(statusTheme.getPriorityTheme("Unknown"), statusTheme.ISSUE_PRIORITY_THEME.Normal);

  const workspaceSrc = fs.readFileSync(
    path.join(rootDir, "src/components/workspace/Building3dWorkspace.tsx"),
    "utf8"
  );
  const priorityIdx = workspaceSrc.indexOf("priorityTheme.badgeClass");
  const statusIdx = workspaceSrc.indexOf("getStatusBadgeClass(iss.status)");
  assert.ok(priorityIdx > 0, "Sidebar issue card should render Priority badge");
  assert.ok(workspaceSrc.includes("priorityTheme.dotClass"), "Sidebar issue card should pair Priority color with dot");
  assert.ok(statusIdx > priorityIdx, "Sidebar issue card should render Priority badge before Status badge");
  assert.ok(workspaceSrc.includes("pickIssueBeforeThumbnail(iss.images)"), "Sidebar issue card should select Before thumbnail");
  assert.ok(workspaceSrc.includes("h-20 w-[92px]"), "Sidebar issue card should render 92x80 Before thumbnail");
  assert.ok(workspaceSrc.includes("min-h-[90px]"), "Sidebar issue card should have 1.5x (~90px) min height");
  assert.ok(workspaceSrc.includes("px-1.5 py-1"), "Sidebar issue card should use halved 4x6px (py-1 px-1.5) padding");
  assert.ok(workspaceSrc.includes("lg:w-[320px]"), "Left sidebar should widen to 320px so Critical and InProgress fit on one row");
  assert.ok(workspaceSrc.includes("loadWorkspaceFiltersOpen") && workspaceSrc.includes("saveWorkspaceFiltersOpen"), "Sidebar should persist collapsible filter panel state");
  assert.ok(workspaceSrc.includes("activeFilterChips") && workspaceSrc.includes("aria-expanded={filtersOpen}"), "Option 1 filter toggle and active filter chips should be wired");
  assert.ok(workspaceSrc.includes("IssueMediaImage"), "Sidebar issue card should use IssueMediaImage");
});

test("parseClashDescription parses Navisworks clash summary and returns null for plain text", () => {
  const issueDesc = loadTsModule("src/lib/issue-description.ts");
  const sample = "Clash Test: CT16_ARC_Wall vs MEP_Conduit (ท่อ ชนกับ ผนัง) Location: C.F-C.1 : ระดับฐานราก Penetration: 24.0 mm Side A: Default Wall · Walls · ITG_T5C_AR_ALL_V26.nwc · #9931331 Side B: Conduit without Fittings · Conduits · ITG_T5C_EE_ALL_V26.nwc · #1684603";
  const parsed = issueDesc.parseClashDescription(sample);
  assert.ok(parsed);
  assert.equal(parsed.testName, "CT16_ARC_Wall vs MEP_Conduit");
  assert.equal(parsed.location, "C.F-C.1 : ระดับฐานราก");
  assert.equal(parsed.penetration, "24.0 mm");
  assert.equal(parsed.sideA, "Default Wall · Walls · ITG_T5C_AR_ALL_V26.nwc · #9931331");
  assert.equal(parsed.sideB, "Conduit without Fittings · Conduits · ITG_T5C_EE_ALL_V26.nwc · #1684603");

  assert.equal(issueDesc.parseClashDescription("ท่อเดินชนผนังบริเวณ Grid C.F-C.1"), null);
  assert.equal(issueDesc.parseClashDescription("Clash Test: note without metrics"), null);
  assert.equal(issueDesc.parseClashDescription(""), null);
  assert.equal(issueDesc.isLongPlainDescription("Short note"), false);
  assert.equal(issueDesc.isLongPlainDescription("Line 1\nLine 2\nLine 3"), true);
});

test("formatSectionBoxToolbarSuffix handles building mode, offsets, and bilingual labels", () => {
  const sec = loadTsModule("src/lib/section-box-utils.ts");
  assert.equal(sec.SECTION_BOX_BUILDING_MARGIN_M, 0.5);
  assert.equal(sec.formatSectionBoxToolbarSuffix("off", false, true), "");
  assert.equal(sec.formatSectionBoxToolbarSuffix("building", false, true), ": ทั้งอาคาร");
  assert.equal(sec.formatSectionBoxToolbarSuffix("building", false, false), ": Building");
  assert.equal(sec.formatSectionBoxToolbarSuffix("building", true, true), ": Custom");
  assert.equal(sec.formatSectionBoxToolbarSuffix("3m", false, true), ": ±3m");
  assert.equal(sec.formatSectionBoxToolbarSuffix("fit", false, false), ": Fit");
});

test("formatCompactModelLabels trims shared prefix and suffix segments across sibling models", () => {
  const pill = loadTsModule("src/lib/model-pill-label.ts");
  assert.deepEqual(
    pill.formatCompactModelLabels([
      "ITG-T5C-EE-ALL-V26",
      "ITG-T5C-SN-ALL-V26",
      "ITG-T5C-AR-ALL-V26",
      "ITG-T5C-ST-ALL-V26",
    ]),
    ["EE", "SN", "AR", "ST"]
  );
  assert.deepEqual(pill.formatCompactModelLabels(["ITG-T5C-EE-ALL-V26"]), ["ITG-T5C-EE-ALL-V26"]);
  assert.deepEqual(
    pill.formatCompactModelLabels(["BuildingA_MEP", "BuildingB_ARC"]),
    ["BuildingA_MEP", "BuildingB_ARC"]
  );
});

test("computeClashMarkerVisuals & buildClashCrosshairVertices keep 3D clash targets scaled and unobstructed", () => {
  const markerMath = loadTsModule("src/lib/clash-marker-math.ts");

  // 1. Tight close zoom (0.45m) clamps to min scale, softens opacity, and keeps pinpoint core tiny (< 3mm)
  const closeVis = markerMath.computeClashMarkerVisuals(0.45);
  assert.equal(closeVis.scale, markerMath.CLASH_MARKER_MIN_SCALE);
  assert.ok(closeVis.ringOpacity < 0.92 && closeVis.ringOpacity > 0.65);
  assert.ok(closeVis.coreOpacity < 0.48 && closeVis.coreOpacity > 0.30);
  assert.ok(closeVis.scale * markerMath.CLASH_MARKER_CORE_RADIUS < 0.003);

  // 2. Mid & far zoom scale linearly with 0.038 * dist and keep full contrast
  const midVis = markerMath.computeClashMarkerVisuals(2.0);
  assert.ok(Math.abs(midVis.scale - 2.0 * markerMath.CLASH_MARKER_SCREEN_FACTOR) < 1e-9);
  assert.equal(midVis.ringOpacity, 0.92);
  assert.equal(midVis.crosshairOpacity, 0.90);

  const farVis = markerMath.computeClashMarkerVisuals(10.0);
  assert.ok(Math.abs(farVis.scale - 10.0 * markerMath.CLASH_MARKER_SCREEN_FACTOR) < 1e-9);

  // 3. Extreme zoom-out clamps to max scale and invalid inputs degrade safely
  assert.equal(markerMath.computeClashMarkerVisuals(50).scale, markerMath.CLASH_MARKER_MAX_SCALE);
  assert.equal(markerMath.computeClashMarkerVisuals(-5).scale, markerMath.CLASH_MARKER_MIN_SCALE);
  assert.equal(markerMath.computeClashMarkerVisuals(Number.NaN).scale, markerMath.CLASH_MARKER_MIN_SCALE);

  // 4. 3D crosshair builds 6 segments (36 floats) with an open hollow center
  const verts = markerMath.buildClashCrosshairVertices();
  assert.equal(verts.length, 36);
  for (let i = 0; i < verts.length; i += 3) {
    const radial = Math.hypot(verts[i], verts[i + 1], verts[i + 2]);
    assert.ok(Number.isFinite(radial));
    assert.ok(radial >= markerMath.CLASH_MARKER_CROSSHAIR_GAP - 1e-6);
  }

  // 5. TrackAViewport uses the camera-scaled crosshair/ring rig instead of the legacy 0.16m solid sphere
  const viewportSource = fs.readFileSync(
    path.join(rootDir, "src", "components", "TrackAViewport.tsx"),
    "utf8"
  );
  assert.equal(viewportSource.includes("SphereGeometry(0.16, 16, 12)"), false);
  assert.ok(viewportSource.includes("computeClashMarkerVisuals"));
});

test("clash-dedup subtype & group description helpers and UI Navisworks parity round-trip", async () => {
  const issueDesc = loadTsModule("src/lib/issue-description.ts");

  // 1. resolveClashIssueSubtype mirrors Navisworks ClashIntegrationService.ResolveIssueSubtype
  assert.equal(dedup.resolveClashIssueSubtype("hard"), "Hard Clash");
  assert.equal(dedup.resolveClashIssueSubtype("hard_conservative"), "Hard Clash");
  assert.equal(dedup.resolveClashIssueSubtype("Hard Clash"), "Hard Clash");
  assert.equal(dedup.resolveClashIssueSubtype("clearance"), "Clearance");
  assert.equal(dedup.resolveClashIssueSubtype("duplicate"), "Duplicate");
  assert.equal(dedup.resolveClashIssueSubtype("Custom Rule"), "Custom Rule");
  assert.equal(dedup.resolveClashIssueSubtype(""), "");

  // 2. formatClashIssueDescription produces Group · N clashes header and parses cleanly
  const sampleRow = {
    id: "r1",
    name: "Clash 101",
    testGuid: "11111111-1111-1111-1111-111111111111",
    groupGuid: "22222222-2222-2222-2222-222222222222",
    status: "New",
    level: "FL02",
    gridLocation: "C.H-C.1",
    assignedTo: "",
    foundAt: "",
    penetrationMeters: 0.024,
    sides: [
      { key: "a", model: "ST.ifc", name: "Slab 200", category: "Floors", elementId: 1001 },
      { key: "b", model: "MEP.ifc", name: "Pipe 100", category: "Pipes", elementId: 2002 },
    ],
  };
  const groupDesc = dedup.formatClashIssueDescription("CT11_STR_Slab vs MEP_Pipe", sampleRow, {
    isGroup: true,
    memberCount: 2,
  });
  assert.ok(groupDesc.startsWith("Clash Test: CT11_STR_Slab vs MEP_Pipe (Group · 2 clashes)"));
  const parsedGroupDesc = issueDesc.parseClashDescription(groupDesc);
  assert.ok(parsedGroupDesc);
  assert.equal(parsedGroupDesc.testName, "CT11_STR_Slab vs MEP_Pipe");
  assert.equal(parsedGroupDesc.penetration, "24.0 mm");

  const singleDesc = dedup.formatClashIssueDescription("CT11_STR_Slab vs MEP_Pipe", sampleRow);
  assert.ok(singleDesc.startsWith("Clash Test: CT11_STR_Slab vs MEP_Pipe (Clash 101)"));

  // 3. End-to-end .bimsync round-trip for a Web-created Clash Group Draft issue with Subtype, StartDate & CustomFieldValues
  const cfId = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
  const clashGroupIssue = {
    id: "33333333-3333-4333-8333-333333333333",
    displayId: "ISSUE-055",
    title: "CT11 · New Group",
    description: groupDesc,
    issueType: "Clash",
    issueSubtype: dedup.resolveClashIssueSubtype("hard"),
    status: "InProgress",
    priority: "High",
    assignee: "Wichai",
    watchers: ["Suda"],
    startDate: "2026-12-06",
    dueDate: "2026-12-20",
    level: "WHEEL TRUCK LOADING",
    location: "C.H-C.1",
    rootCause: "Design Conflict",
    isPublished: false,
    coordinateMode: "Shared",
    sourceType: "Clash",
    sourceReference: dedup.clashReference("CT11_STR_Slab vs MEP_Pipe", sampleRow, true),
    clashTestName: "CT11_STR_Slab vs MEP_Pipe",
    elementRefs: dedup.sideRefs(sampleRow),
    images: [],
    timeline: [],
    createdBy: "Web Lead",
    updatedBy: "Web Lead",
    updatedAtUtc: "2026-12-06T12:00:00.000Z",
    customFieldValues: { [cfId]: "Zone-B" },
  };
  const bytes = await bimsyncExporter.exportBimsyncArchive([clashGroupIssue], {}, []);
  const xml = await (await JSZip.loadAsync(bytes)).file("sync-manifest.xml").async("string");
  assert.ok(xml.includes("<SourceReference>ClashGroup/11111111-1111-1111-1111-111111111111/22222222-2222-2222-2222-222222222222</SourceReference>"));
  assert.ok(xml.includes("<IssueSubtype>Hard Clash</IssueSubtype>"));
  assert.ok(xml.includes("<StartDate>2026-12-06</StartDate>"));
  assert.ok(xml.includes("<IsPublished>false</IsPublished>"));

  const roundTripped = (await bimsyncParser.parseBimsyncArchive(bytes, [], [], false)).issues[0];
  assert.equal(roundTripped.status, "InProgress");
  assert.equal(roundTripped.issueSubtype, "Hard Clash");
  assert.equal(roundTripped.startDate, "2026-12-06");
  assert.equal(roundTripped.isPublished, false);
  assert.equal(roundTripped.level, "WHEEL TRUCK LOADING");
  assert.equal(roundTripped.location, "C.H-C.1");
  assert.deepEqual(roundTripped.customFieldValues, { [cfId]: "Zone-B" });

  // 4. Component source regression assertions for group checkboxes & Navisworks fields
  const splitSrc = fs.readFileSync(path.join(rootDir, "src", "components", "ClashDrillDownSplitView.tsx"), "utf8");
  const modalSrc = fs.readFileSync(path.join(rootDir, "src", "components", "CreateIssueModal.tsx"), "utf8");
  assert.ok(splitSrc.includes("checkedGroups") && splitSrc.includes("toggleGroupSelection"));
  for (const token of ["issueSubtype", "startDate", "isPublished", "customFieldDefinitions", 'field("level"', 'field("location"']) {
    assert.ok(modalSrc.includes(token), `CreateIssueModal missing expected parity token: ${token}`);
  }
});

test("navis orbit v2: sticky pivot, aspect-calibrated speed, 1:1 cursor-depth pan & Free Orbit", () => {
  // 1. Pinned pivot beats selection & cursor; preferSelectionOverCursor keeps in-view element as pivot
  const pinnedPivot = v3(1, 2, 3);
  const selectedCenter = v3(5, 6, 7);
  const cursorHit = v3(9, 10, 11);
  const fallbackTarget = v3(0, 0, 0);

  assert.deepEqual(
    navisOrbit.selectOrbitPivot({
      pinnedPivot,
      preferSelectionOverCursor: true,
      cursorHit,
      selectedCenter,
      isSelectedInView: true,
      fallbackTarget,
    }),
    { point: pinnedPivot, source: "pinned" }
  );
  assert.deepEqual(
    navisOrbit.selectOrbitPivot({
      preferSelectionOverCursor: true,
      cursorHit,
      selectedCenter,
      isSelectedInView: true,
      fallbackTarget,
    }),
    { point: selectedCenter, source: "selection" }
  );
  assert.deepEqual(
    navisOrbit.selectOrbitPivot({
      preferSelectionOverCursor: true,
      cursorHit,
      selectedCenter,
      isSelectedInView: false,
      fallbackTarget,
    }),
    { point: cursorHit, source: "cursor" }
  );

  // 2. Aspect-calibrated dragToOrbitAngles scales horizontal orbit by viewport width
  const narrow = navisOrbit.dragToOrbitAngles(100, 0, 800, 1, 800);
  const wide = navisOrbit.dragToOrbitAngles(100, 0, 800, 1, 1600);
  assert.ok(Math.abs(wide.deltaAzimuth - narrow.deltaAzimuth / 2) < 1e-12);
  assert.ok(Math.abs(narrow.deltaAzimuth + Math.PI * 1.45 * (100 / 800)) < 1e-12);

  // 3. computeCursorDepthPan shifts camera + target identically 1:1 to surface depth at cursor
  const panStartCam = v3(0, 0, 10);
  const panStartTarget = v3(0, 0, 0);
  const fovDeg = 60;
  const vh = 1000;
  const panDepth = 5;
  const panRes = navisOrbit.computeCursorDepthPan({
    cameraPos: panStartCam,
    target: panStartTarget,
    cameraUp: v3(0, 1, 0),
    dx: 100,
    dy: 50,
    viewportHeight: vh,
    fovDeg,
    panDepth,
  });
  const expectedUnitsPerPx = (2 * panDepth * Math.tan((fovDeg * Math.PI) / 360)) / vh;
  assert.ok(Math.abs(panRes.cameraPos.x + 100 * expectedUnitsPerPx) < 1e-9);
  assert.ok(Math.abs(panRes.cameraPos.y - 50 * expectedUnitsPerPx) < 1e-9);
  assert.deepEqual(vsub(panRes.target, panRes.cameraPos), vsub(panStartTarget, panStartCam));

  // Upside-down cameraUp in Free Orbit still pans smoothly with reversed right vector
  const flippedPan = navisOrbit.computeCursorDepthPan({
    cameraPos: panStartCam,
    target: panStartTarget,
    cameraUp: v3(0, -1, 0),
    dx: 100,
    dy: 0,
    viewportHeight: vh,
    fovDeg,
    panDepth,
  });
  assert.ok(flippedPan.cameraPos.x > 0, "right-hand screen pan flips when cameraUp is inverted");

  // 4. orbitFreeAroundOffAxisPivot crosses > 180 deg pitch cleanly without polar clamp or roll drift
  const pivot = v3(2, 1, -1);
  let fCam = v3(2, 1, 9);
  let fTgt = v3(2, 1, -1);
  let fUp = v3(0, 1, 0);
  const initialPivotDist = vlen(vsub(fCam, pivot));
  const initialViewDist = vlen(vsub(fTgt, fCam));
  for (let i = 0; i < 16; i++) {
    const res = navisOrbit.orbitFreeAroundOffAxisPivot({
      cameraPos: fCam,
      target: fTgt,
      cameraUp: fUp,
      pivot,
      deltaAzimuth: 0.15,
      deltaElevation: 0.35, // 16 * 0.35 = 5.6 rad (> 320 deg, crossing both poles)
    });
    fCam = res.cameraPos;
    fTgt = res.target;
    fUp = res.cameraUp;
    assert.ok(Math.abs(vlen(vsub(fCam, pivot)) - initialPivotDist) < 1e-7);
    assert.ok(Math.abs(vlen(vsub(fTgt, fCam)) - initialViewDist) < 1e-7);
    const fwd = vnorm(vsub(fTgt, fCam));
    assert.ok(Math.abs(vdot(fwd, fUp)) < 1e-9, "cameraUp remains orthogonal to forward");
    assert.ok(Math.abs(vlen(fUp) - 1) < 1e-9, "cameraUp stays unit length");
  }

  // 5. TrackAViewport wires sticky pivot, 1:1 cursor pan, selection-first pivot & Free Orbit mode
  const vpSrc = fs.readFileSync(path.join(rootDir, "src", "components", "TrackAViewport.tsx"), "utf8");
  for (const token of [
    "orbitFreeAroundOffAxisPivot",
    "computeCursorDepthPan",
    "pinnedPivotRef",
    "preferSelectionOverCursor: true",
    '"freeOrbit"',
  ]) {
    assert.ok(vpSrc.includes(token), `TrackAViewport missing Navisworks Orbit token: ${token}`);
  }
});

test("pin-settings normalizes, persists SSR-safely, formats labels & culls pins by render distance", () => {
  const pinSettings = loadTsModule("src/lib/pin-settings.ts", { "./types": {} });

  // 1. SSR-safe null storage + corrupt JSON fallback
  assert.deepEqual(pinSettings.loadWebPushpinSettings(null), pinSettings.DEFAULT_WEB_PUSHPIN_SETTINGS);
  assert.deepEqual(
    pinSettings.loadWebPushpinSettings({ getItem: () => "{broken json" }),
    pinSettings.DEFAULT_WEB_PUSHPIN_SETTINGS
  );

  // 2. Normalization expands #RGB hex, falls back on invalid shape/size, and saves round-trip
  const mem = new Map();
  const mockStorage = {
    getItem: (k) => mem.get(k) ?? null,
    setItem: (k, v) => mem.set(k, v),
  };
  const saved = pinSettings.saveWebPushpinSettings(
    {
      shape: "Hexagon",
      size: "L",
      labelFormat: "PrefixCode",
      showCrosshairReticle: false,
      dimUnselected: false,
      defaultShowPushpins: false,
      maxRenderDistanceMeters: 30,
      statusColors: {
        Open: "#f00",
        InProgress: "bad-color",
        InReview: "#ca8a04",
        Pending: "#16a34a",
        Closed: "#64748b",
      },
    },
    mockStorage
  );
  assert.equal(saved.statusColors.Open, "#FF0000");
  assert.equal(saved.statusColors.InProgress, pinSettings.WEB_PORTAL_PIN_COLORS.InProgress);
  assert.deepEqual(pinSettings.loadWebPushpinSettings(mockStorage), saved);

  // Invalid shape/size degrades gracefully
  const fallbackNorm = pinSettings.normalizePushpinSettings({ shape: "Star", size: "XL", maxRenderDistanceMeters: -10 });
  assert.equal(fallbackNorm.shape, "Lollipop");
  assert.equal(fallbackNorm.size, "S");
  assert.equal(fallbackNorm.maxRenderDistanceMeters, null);

  // 3. Label formatting & scale mirror C# AppSettings
  assert.equal(pinSettings.parseIssueNumberFromDisplayId("ISSUE-007"), 7);
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-001", "ShortNumber"), "#1");
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-099", "ShortNumber"), "#99");
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-100", "ShortNumber"), "100");
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-005", "PrefixCode"), "IS-05");
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-120", "PrefixCode"), "IS-120");
  assert.equal(pinSettings.formatPushpinLabel("ISSUE-005", "None"), "");

  assert.equal(pinSettings.getPushpinScale("S"), 1.0);
  assert.equal(pinSettings.getPushpinScale("M"), 1.22);
  assert.equal(pinSettings.getPushpinScale("L"), 1.44);

  // 4. Distance culling keeps selected pins visible at any distance and respects limits for unselected pins
  assert.equal(pinSettings.shouldShowPushpinAtDistance(45, 50, false), true);
  assert.equal(pinSettings.shouldShowPushpinAtDistance(68, 50, false), false);
  assert.equal(pinSettings.shouldShowPushpinAtDistance(68, 50, true), true);
  assert.equal(pinSettings.shouldShowPushpinAtDistance(300, null, false), true);

  // 5. UI integration regression assertions
  const vpSrc = fs.readFileSync(path.join(rootDir, "src", "components", "TrackAViewport.tsx"), "utf8");
  const settingsPanelSrc = fs.readFileSync(
    path.join(rootDir, "src", "components", "workspace", "BuildingSettingsPanel.tsx"),
    "utf8"
  );
  assert.ok(vpSrc.includes("PushpinMarkerSvg") && vpSrc.includes("PushpinSettingsModal"));
  assert.ok(vpSrc.includes("shouldShowPushpinAtDistance"));
  assert.ok(settingsPanelSrc.includes("PushpinSettingsPanel"));
});

test("canEditIssueDetailsOnWeb & applyIssueEditDraft enforce RBAC, R1 presence contract & timeline diffs", () => {
  const issueEdit = loadTsModule("src/lib/issue-edit.ts", {
    "./issue-permissions": issuePermissions,
    "./types": {},
  });

  const inactiveCfId = "11111111-1111-4111-8111-111111111111";
  const activeCfId = "22222222-2222-4222-8222-222222222222";
  const baseIssue = {
    id: "iss-edit-1",
    displayId: "ISSUE-029",
    title: "Conduit clash",
    description: "Old desc",
    issueType: "Clash",
    status: "Open",
    priority: "Normal",
    assignee: "Wichai",
    watchers: ["Suda"],
    dueDate: "2026-12-10",
    level: "FL02",
    location: "C.H-C.1",
    rootCause: "Design Conflict",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "Admin",
    updatedBy: "Admin",
    updatedAtUtc: "2026-12-01T00:00:00.000Z",
    customFieldValues: { [inactiveCfId]: "KeepMe", [activeCfId]: "Zone-A" },
  };

  // 1. RBAC checks: Admin & Assignee allowed; Watcher, Non-participant, Read-only denied
  assert.equal(
    issuePermissions.canEditIssueDetailsOnWeb({ issue: baseIssue, isReadOnly: false, isAdmin: true, userTokens: ["Admin"] }),
    true
  );
  assert.equal(
    issuePermissions.canEditIssueDetailsOnWeb({ issue: baseIssue, isReadOnly: false, isAdmin: false, userTokens: ["Wichai"] }),
    true
  );
  assert.equal(
    issuePermissions.canEditIssueDetailsOnWeb({ issue: baseIssue, isReadOnly: false, isAdmin: false, userTokens: ["Suda"] }),
    false
  );
  assert.equal(
    issuePermissions.canEditIssueDetailsOnWeb({ issue: baseIssue, isReadOnly: false, isAdmin: false, userTokens: ["Outsider"] }),
    false
  );
  assert.equal(
    issuePermissions.canEditIssueDetailsOnWeb({ issue: baseIssue, isReadOnly: true, isAdmin: true, userTokens: ["Admin"] }),
    false
  );

  // 2. Unchanged draft returns empty changedFields
  const cleanDraft = issueEdit.createIssueEditDraft(baseIssue);
  const noop = issueEdit.applyIssueEditDraft(baseIssue, cleanDraft, {
    actor: "Wichai",
    nowUtc: "2026-12-07T08:00:00.000Z",
    allowPublishToggle: false,
  });
  assert.deepEqual(noop.changedFields, []);

  // 3. Assignee edits multiple fields (without toggling publish, even if draft flips it) + closes issue
  const editedDraft = {
    ...cleanDraft,
    title: "Conduit clash fixed",
    priority: "High",
    status: "Closed",
    dueDate: "", // explicitly cleared previous date -> "" so Desktop clears it
    level: "FL03",
    isPublished: false, // ignored because allowPublishToggle: false
    customFieldValues: { ...cleanDraft.customFieldValues, [activeCfId]: "Zone-B" },
  };
  const customFieldDefinitions = [
    { id: inactiveCfId, name: "LegacyTag", fieldType: "Text", isRequired: false, isActive: false, displayOrder: 0 },
    { id: activeCfId, name: "Zone", fieldType: "Dropdown", optionsText: "Zone-A|Zone-B", isRequired: true, isActive: true, displayOrder: 1 },
  ];

  let seq = 0;
  const applied = issueEdit.applyIssueEditDraft(baseIssue, editedDraft, {
    actor: "Wichai",
    nowUtc: "2026-12-07T09:00:00.000Z",
    allowPublishToggle: false,
    customFieldDefinitions,
    newTimelineId: () => `tl-${++seq}`,
  });

  assert.equal(applied.changedFields.includes("Visibility"), false);
  for (const f of ["Title", "Priority", "Status", "Due Date", "Level", "Custom Fields"]) {
    assert.ok(applied.changedFields.includes(f), `Missing expected changed field: ${f}`);
  }
  assert.equal(applied.updatedIssue.title, "Conduit clash fixed");
  assert.equal(applied.updatedIssue.dueDate, "");
  assert.equal(applied.updatedIssue.startDate, undefined, "untouched optional startDate stays undefined (R1)");
  assert.equal(applied.updatedIssue.isPublished, true, "Assignee cannot toggle published flag without lifecycle permission");
  assert.equal(applied.updatedIssue.closedBy, "Wichai");
  assert.equal(applied.updatedIssue.closedAtUtc, "2026-12-07T09:00:00.000Z");
  assert.equal(applied.updatedIssue.customFieldValues[inactiveCfId], "KeepMe", "inactive custom field preserved");
  assert.equal(applied.updatedIssue.customFieldValues[activeCfId], "Zone-B");
  assert.ok(applied.timelineEntries.some((e) => e.kind === "StatusChanged" && e.newValue === "Closed"));
  // #6: Per-field custom field history uses "CF:<Name>" with prev -> next values
  const cfTimeline = applied.timelineEntries.find((e) => e.fieldName === "CF:Zone");
  assert.ok(cfTimeline, "Expected per-field custom field timeline entry CF:Zone");
  assert.equal(cfTimeline.previousValue, "Zone-A");
  assert.equal(cfTimeline.newValue, "Zone-B");

  // 4. Assignee edit passes server-side cloud-sync-rbac validation cleanly (no 403)
  const rbacResult = cloudSyncRbac.validateSyncPackageMutationsRbac({
    parsed: { issues: [applied.updatedIssue] },
    existingIssues: [baseIssue],
    actorTokens: ["wichai"],
    isAdmin: false,
  });
  assert.equal(rbacResult.ok, true);

  // 5. Building3dWorkspace wires EditIssueModal, canEditIssueDetails, handleUpdateIssueDetails & rejected-save error state (#5)
  const wsSrc = fs.readFileSync(
    path.join(rootDir, "src", "components", "workspace", "Building3dWorkspace.tsx"),
    "utf8"
  );
  for (const token of ["EditIssueModal", "canEditIssueDetails", "handleUpdateIssueDetails", "EyeOff", "result.ok", "setEditSaveError", "saveError={editSaveError}"]) {
    assert.ok(wsSrc.includes(token), `Building3dWorkspace missing Edit Issue token: ${token}`);
  }
});

test("Edit Issue handles concurrent polls (#1), canonical timeline merge (#2), empty IssueType (#3), required CF (#4) & UI rules (#7,#8)", async () => {
  const issueEdit = loadTsModule("src/lib/issue-edit.ts", {
    "./issue-permissions": issuePermissions,
    "./types": {},
  });

  const cfZoneId = "22222222-2222-4222-8222-222222222222";
  const cfCheckId = "33333333-3333-4333-8333-333333333333";
  const defs = [
    { id: cfZoneId, name: "Zone", fieldType: "Text", isRequired: true, isActive: true, displayOrder: 1 },
    { id: cfCheckId, name: "Verified", fieldType: "Checkbox", isRequired: true, isActive: true, displayOrder: 2 },
  ];

  // #1 Concurrent poll safety: dialog opened with snapshot `dialogBaseIssue`; poll changes status & cfCheckId while open.
  // Assignee A only touches `level` and clears `issueType`. Live changes from Admin B must survive cleanly.
  const dialogBaseIssue = {
    id: "iss-conc-1",
    displayId: "ISSUE-029",
    title: "Pipe vs Beam",
    description: "Check height",
    issueType: "Clash",
    issueSubtype: "Hard Clash",
    status: "Open",
    priority: "Normal",
    assignee: "AssigneeA",
    watchers: [],
    level: "FL02",
    location: "G1",
    rootCause: "",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "AdminB",
    updatedBy: "AdminB",
    updatedAtUtc: "2026-12-07T08:00:00.000Z",
    customFieldValues: { [cfZoneId]: "Zone-A", [cfCheckId]: "" },
  };
  const livePolledIssue = {
    ...dialogBaseIssue,
    status: "InReview",
    updatedBy: "AdminB",
    updatedAtUtc: "2026-12-07T08:30:00.000Z",
    customFieldValues: { [cfZoneId]: "Zone-A", [cfCheckId]: "true" },
  };

  const userDraft = {
    ...issueEdit.createIssueEditDraft(dialogBaseIssue),
    level: "FL03",
    issueType: "",
  };
  let seq = 0;
  const concRes = issueEdit.applyIssueEditDraft(livePolledIssue, userDraft, {
    actor: "AssigneeA",
    nowUtc: "2026-12-07T09:00:00.000Z",
    allowPublishToggle: false,
    baseIssue: dialogBaseIssue,
    customFieldDefinitions: defs,
    newTimelineId: () => `tl-conc-${++seq}`,
  });

  assert.deepEqual(concRes.changedFields.sort(), ["Level", "Type"]);
  assert.equal(concRes.updatedIssue.status, "InReview", "concurrent poll status change preserved");
  assert.equal(concRes.updatedIssue.customFieldValues[cfCheckId], "true", "concurrent poll custom field change preserved");
  assert.equal(concRes.updatedIssue.level, "FL03");
  assert.equal(concRes.updatedIssue.issueType, "");
  assert.equal(concRes.timelineEntries.some((e) => e.kind === "StatusChanged"), false, "no spurious StatusChanged timeline entry");

  // #2 Canonical field names in timeline ("IssueType", "IssueSubtype", "IsPublished") participate in per-field merge
  const canonDraft = {
    ...issueEdit.createIssueEditDraft(dialogBaseIssue),
    issueType: "RFI",
    issueSubtype: "Clearance",
    isPublished: false,
  };
  const webTypeEdit = issueEdit.applyIssueEditDraft(dialogBaseIssue, canonDraft, {
    actor: "AdminB",
    nowUtc: "2026-12-07T09:00:00.000Z",
    allowPublishToggle: true,
    newTimelineId: () => `tl-canon-${++seq}`,
  });
  assert.ok(webTypeEdit.timelineEntries.some((e) => e.fieldName === "IssueType" && e.previousValue === "Clash" && e.newValue === "RFI"));
  assert.ok(webTypeEdit.timelineEntries.some((e) => e.fieldName === "IssueSubtype" && e.previousValue === "Hard Clash" && e.newValue === "Clearance"));
  assert.ok(webTypeEdit.timelineEntries.some((e) => e.fieldName === "IsPublished" && e.previousValue === "Published" && e.newValue === "Draft"));

  const desktopTitleEdit = {
    ...dialogBaseIssue,
    title: "Pipe vs Beam (Updated Title)",
    updatedAtUtc: "2026-12-07T09:01:00.000Z",
    updatedBy: "DesktopUser",
    timeline: [
      {
        id: "tl-desk-1",
        kind: "Updated",
        category: "UPDATE",
        actor: "DesktopUser",
        occurredAtUtc: "2026-12-07T09:01:00.000Z",
        fieldName: "Title",
        previousValue: "Pipe vs Beam",
        newValue: "Pipe vs Beam (Updated Title)",
      },
    ],
  };
  const [merged] = issueSnapshotMerge.mergeProjectedIssues([webTypeEdit.updatedIssue], [desktopTitleEdit], []);
  assert.equal(merged.title, "Pipe vs Beam (Updated Title)");
  assert.equal(merged.issueType, "RFI", "Web IssueType edit survives newer Desktop Title edit via FIELD_MERGE_KEYS");
  assert.equal(merged.issueSubtype, "Clearance", "Web IssueSubtype edit survives newer Desktop Title edit");
  assert.equal(merged.isPublished, false, "Web IsPublished edit survives newer Desktop Title edit");

  // #3 Clearing IssueType emits <IssueType></IssueType> and round-trips as "" while undefined omits it
  const clearedArchive = await bimsyncExporter.exportBimsyncArchive([concRes.updatedIssue], {}, []);
  const clearedXml = await (await JSZip.loadAsync(clearedArchive)).file("sync-manifest.xml").async("string");
  assert.ok(clearedXml.includes("<IssueType></IssueType>"), "cleared issueType must emit empty <IssueType> tag");
  const reparsedCleared = (await bimsyncParser.parseBimsyncArchive(clearedArchive, [], [], false)).issues[0];
  assert.equal(reparsedCleared.issueType, "");

  const omittedIssue = { ...concRes.updatedIssue, issueType: undefined };
  const omittedXml = await (await JSZip.loadAsync(await bimsyncExporter.exportBimsyncArchive([omittedIssue], {}, []))).file("sync-manifest.xml").async("string");
  assert.equal(omittedXml.includes("<IssueType>"), false, "undefined issueType still omits <IssueType> per R1");

  // P2: XML entity encoding on IssueType round-trips cleanly without double-decoding
  const literalIssue = { ...concRes.updatedIssue, issueType: "Literal &lt; text" };
  const literalArchive = await bimsyncExporter.exportBimsyncArchive([literalIssue], {}, []);
  const literalReparsed = (await bimsyncParser.parseBimsyncArchive(literalArchive, [], [], false)).issues[0];
  assert.equal(literalReparsed.issueType, "Literal &lt; text", "IssueType must not be double-decoded");
  const entityArchive = await bimsyncExporter.exportBimsyncArchive([{ ...concRes.updatedIssue, issueType: `A & <B> "C" 'D'` }], {}, []);
  const entityReparsed = (await bimsyncParser.parseBimsyncArchive(entityArchive, [], [], false)).issues[0];
  assert.equal(entityReparsed.issueType, `A & <B> "C" 'D'`, "XML entities in IssueType round-trip cleanly");

  // #4 Required custom fields helper blocks empty text & unchecked checkbox
  assert.deepEqual(
    issueEdit.getMissingRequiredCustomFields(defs, { [cfZoneId]: "", [cfCheckId]: "" }).map((d) => d.id),
    [cfZoneId, cfCheckId]
  );
  assert.deepEqual(
    issueEdit.getMissingRequiredCustomFields(defs, { [cfZoneId]: "Zone-B", [cfCheckId]: "true" }),
    []
  );

  // P2: Live-merged required custom fields unblocked when teammate fills them concurrently,
  // unless user explicitly touched & cleared that field
  const baseWithMissingCf = { ...dialogBaseIssue, customFieldValues: { [cfZoneId]: "", [cfCheckId]: "" } };
  const liveFilledCf = { ...baseWithMissingCf, customFieldValues: { [cfZoneId]: "Zone-B", [cfCheckId]: "true" } };
  const untouchedCfDraft = { ...issueEdit.createIssueEditDraft(baseWithMissingCf), level: "FL04" };
  const effectiveLiveValid = issueEdit.resolveEffectiveCustomFieldValues(
    baseWithMissingCf.customFieldValues,
    liveFilledCf.customFieldValues,
    untouchedCfDraft.customFieldValues,
    [],
  );
  assert.deepEqual(issueEdit.getMissingRequiredCustomFields(defs, effectiveLiveValid), []);
  const clearedCfDraft = { ...untouchedCfDraft, customFieldValues: { [cfZoneId]: "", [cfCheckId]: "true" } };
  const effectiveCleared = issueEdit.resolveEffectiveCustomFieldValues(
    baseWithMissingCf.customFieldValues,
    liveFilledCf.customFieldValues,
    clearedCfDraft.customFieldValues,
    [cfZoneId],
  );
  assert.deepEqual(issueEdit.getMissingRequiredCustomFields(defs, effectiveCleared).map((d) => d.id), [cfZoneId]);

  // P3: Concurrent identical edit produces changedFields: [] so provider closes cleanly without duplicate push
  const idempotentLive = { ...dialogBaseIssue, level: "FL03" };
  const idempotentDraft = { ...issueEdit.createIssueEditDraft(dialogBaseIssue), level: "FL03" };
  const idempotentRes = issueEdit.applyIssueEditDraft(idempotentLive, idempotentDraft, {
    actor: "AssigneeA",
    nowUtc: "2026-12-07T09:05:00.000Z",
    allowPublishToggle: false,
    baseIssue: dialogBaseIssue,
  });
  assert.deepEqual(idempotentRes.changedFields, []);
  const providerSrc = fs.readFileSync(path.join(rootDir, "src", "components", "workspace", "BuildingWorkspaceProvider.tsx"), "utf8");
  assert.ok(providerSrc.includes("Already up to date — latest issue matches your edits.") && providerSrc.includes("return { ok: true };"));

  // #4, #7, #8 EditIssueModal UI compliance checks
  const modalSrc = fs.readFileSync(path.join(rootDir, "src", "components", "EditIssueModal.tsx"), "utf8");
  assert.ok(modalSrc.includes("required={cf.isRequired}"), "EditIssueModal enforces required on custom fields");
  assert.ok(modalSrc.includes("getMissingRequiredCustomFields"), "EditIssueModal validates required custom fields even off-tab");
  assert.ok(modalSrc.includes("resolveEffectiveCustomFieldValues"), "EditIssueModal validates against live-merged custom fields");
  assert.ok(modalSrc.includes("focus-visible:ring-2"), "EditIssueModal enforces visible focus rings");
  assert.equal(modalSrc.includes("h-8 "), false, "EditIssueModal uses h-9 (no h-8) for inputs/actions per AGENTS.md");
  assert.ok(modalSrc.includes('title={th ? "ปิดหน้าต่างแก้ไข" : "Close Edit Dialog"}'));
  assert.ok(modalSrc.includes('title={th ? "แท็บข้อมูลทั่วไป" : "General Details Tab"}'));
  assert.ok(modalSrc.includes('title={th ? "แท็บฟิลด์กำหนดเอง" : "Custom Fields Tab"}'));
  assert.ok(modalSrc.includes('title={th ? "เพิ่มผู้ติดตาม" : "Add Watcher"}'));
  assert.ok(modalSrc.includes('title={th ? "ยกเลิกการแก้ไข" : "Cancel Edits"}'));
  assert.ok(modalSrc.includes('title={th ? "บันทึกการแก้ไข" : "Save Changes"}'));
});

test("issue-presets matches Desktop IssueTypePresets & PresetComboBox is wired across Create/Edit/Batch modals", () => {
  const presets = loadTsModule("src/lib/issue-presets.ts");
  assert.deepEqual(Array.from(presets.ISSUE_TYPE_PRESETS), [
    "Coordination",
    "Clash",
    "Design",
    "Quality",
    "Safety",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("Clash")), [
    "Hard Clash",
    "Clearance",
    "Duplicate",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("clash")), [
    "Hard Clash",
    "Clearance",
    "Duplicate",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("Coordination")), [
    "Cross-Discipline",
    "Routing",
    "Access & Maintenance",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("Design")), [
    "Architectural",
    "Structural",
    "MEP",
    "Missing Info",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("Quality")), [
    "Modeling Standard",
    "Naming / Metadata",
    "Geometry",
  ]);
  assert.deepEqual(Array.from(presets.getIssueSubtypePresets("Safety")), [
    "Egress / Fire",
    "Guardrail / Fall",
    "Equipment Clearance",
  ]);
  assert.deepEqual(
    Array.from(presets.getIssueSubtypePresets("")),
    Array.from(presets.ALL_ISSUE_SUBTYPE_PRESETS),
  );
  assert.deepEqual(
    Array.from(presets.getIssueSubtypePresets("", { fallbackToAll: false })),
    [],
  );

  const comboSrc = fs.readFileSync(path.join(rootDir, "src", "components", "ui", "PresetComboBox.tsx"), "utf8");
  for (const token of [
    "h-9",
    "focus-within:ring-2",
    "focus-visible:ring-2",
    "RichTooltip",
    'role="listbox"',
    "stopPropagation",
    'document.addEventListener("keydown"',
    "inputRef.current?.focus()",
    "toggleAriaLabel",
    "safeActiveIndex",
  ]) {
    assert.ok(comboSrc.includes(token), `PresetComboBox missing expected token: ${token}`);
  }

  const sharedFieldsSrc = fs.readFileSync(
    path.join(rootDir, "src", "components", "ui", "IssueTypeSubtypeFields.tsx"),
    "utf8",
  );
  for (const token of ["PresetComboBox", "ISSUE_TYPE_PRESETS", "getIssueSubtypePresets", "htmlFor"]) {
    assert.ok(sharedFieldsSrc.includes(token), `IssueTypeSubtypeFields missing expected token: ${token}`);
  }

  for (const rel of ["EditIssueModal.tsx", "CreateIssueModal.tsx", "BatchClashCreateModal.tsx"]) {
    const src = fs.readFileSync(path.join(rootDir, "src", "components", rel), "utf8");
    assert.ok(src.includes("IssueTypeSubtypeFields"), `${rel} must use shared IssueTypeSubtypeFields`);
  }

  const createSrc = fs.readFileSync(path.join(rootDir, "src", "components", "CreateIssueModal.tsx"), "utf8");
  assert.ok(createSrc.includes("issue.issueType?.trim()"), "CreateIssueModal trims issueType before save");

  const editSrc = fs.readFileSync(path.join(rootDir, "src", "components", "EditIssueModal.tsx"), "utf8");
  assert.ok(
    editSrc.includes("prev.filter((id) => id !== key)"),
    "EditIssueModal clears key from touchedCustomFieldIds when reverted to baseline",
  );
});

test("Wave 1 P0 hardening: migration 016 RLS, R7 identity tokens & spoofing guards", () => {
  // P0-1 & P0-2: Migration 016 locks down tables, restores Super Admin, blocks suspended JWTs, and protects projects DELETE
  const mig016 = fs.readFileSync(
    path.join(rootDir, "supabase/migrations/016_rls_and_suspend_hardening.sql"),
    "utf8"
  );
  for (const fragment of [
    "bim_account_suspended",
    "public.fn_is_super_admin()",
    "'cloud_sync_tokens'",
    "'cloud_sync_packages'",
    "'cloud_sync_logs'",
    "'cloud_building_models'",
    "issues_assignee_or_member_update",
    "'issue_images'",
    "'team_members'",
    "'sync_packages'",
    "ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM anon, authenticated",
    "p_projects_super_admin_delete",
    "ALTER PUBLICATION supabase_realtime DROP TABLE",
  ]) {
    assert.ok(mig016.includes(fragment), `Migration 016 missing security fragment: ${fragment}`);
  }

  const memberStatusSrc = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/member-status/route.ts"),
    "utf8"
  );
  assert.ok(
    memberStatusSrc.includes("desktop_user_tokens") && memberStatusSrc.includes("is_revoked: true"),
    "member-status global suspend must revoke desktop_user_tokens"
  );

  const memberProfileSrc = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/member-profile/route.ts"),
    "utf8"
  );
  assert.ok(
    memberProfileSrc.includes("isActorSuperAdmin || targetUserId === auth.user.id"),
    "member-profile must restrict global user_metadata updates to SuperAdmin or self"
  );

  const profileRouteSrc = fs.readFileSync(
    path.join(rootDir, "src/app/api/auth/profile/route.ts"),
    "utf8"
  );
  assert.ok(
    profileRouteSrc.includes("status: 409"),
    "profile PATCH must block conflicting project member display names"
  );

  // P0-3: sanitizeProfilePatchInput rejects 1-char names ("a")
  assert.equal(authRbac.sanitizeProfilePatchInput({ displayName: "a" }).ok, false);
  assert.equal(authRbac.sanitizeProfilePatchInput({ displayName: "Al" }).ok, true);

  // P0-3: disciplineCode "AR" never escalates Assignee on "Karn", "Mark", or "Structural", while keeping "[AR]" Watcher
  const arTokens = issuePermissions.buildUserIdentityTokens({
    displayName: "Wichai R.",
    email: "wichai@bim.local",
    teamMembers: [
      { displayName: "Wichai R.", email: "wichai@bim.local", role: "Architect", department: "AR", disciplineCode: "AR", isAdmin: false },
      { displayName: "Karn", email: "karn@bim.local", role: "Coordinator", department: "BIM", disciplineCode: "MEP", isAdmin: true },
    ],
  });
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Karn", watchers: [] }, arTokens), "None");
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Mark", watchers: [] }, arTokens), "None");
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Structural", watchers: [] }, arTokens), "None");
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Karn", watchers: ["[AR]"] }, arTokens), "Watcher");
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Wichai R. (Architect)", watchers: [] }, arTokens), "Assignee");

  // P0-3: Spoofing displayName="a" or another member's displayName ("Karn") cannot bypass R7 RBAC
  const spoofTokens = issuePermissions.buildUserIdentityTokens({
    displayName: "Karn",
    email: "attacker@bim.local",
    teamMembers: [
      { displayName: "Karn", email: "karn@bim.local", role: "MEP Lead", department: "MEP", disciplineCode: "MEP", isAdmin: false },
    ],
  });
  assert.equal(
    issuePermissions.resolveIssueParticipantRole({ assignee: "Someone", watchers: ["[MEP]"] }, spoofTokens),
    "None",
    "email-mismatched user must never inherit another member's disciplineCode via displayName"
  );

  const aSpoofTokens = issuePermissions.buildUserIdentityTokens({ displayName: "a", email: "attacker@bim.local" });
  assert.equal(issuePermissions.resolveIssueParticipantRole({ assignee: "Karn", watchers: ["Suda"] }, aSpoofTokens), "None");
});

test("Wave 2 #6 & #8: presign defaults staged, push verifies uploadReceipt & promotes direct/staged R2 keys, rejects duplicate cross-scope packageId and oversized archives", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const os = await import("node:os");
  const tmpDir = fs.mkdtempSync(path.join(os.default.tmpdir(), "bim-w2-push-"));
  try {
    const projectId = "prj-w2", buildingId = "bld-w2", userId = "uid-w2";
    const directPkgId = "pkg-direct-1";
    const directKey = r2Storage.buildBimsyncR2Key(projectId, buildingId, directPkgId);
    const secret = "test-secret-w2";
    const receipt = r2Storage.signUploadReceipt(
      { scope: "bimsync", projectId, buildingId, storageKey: directKey, packageId: directPkgId, userId },
      secret
    );
    const deleted = [], promoted = [];
    const r2Mock = {
      ...r2Storage,
      isR2Configured: () => false,
      verifyUploadReceipt: (value, expected) => r2Storage.verifyUploadReceipt(value, expected, secret),
      deleteR2Object: async (key) => { deleted.push(key); return { ok: true }; },
      putR2ObjectBytes: async (key, bytes) => { promoted.push({ key, bytes }); return true; },
    };
    const stagingMock = loadTsModule("src/lib/cloud-sync-staging.ts", { "./r2-storage": r2Mock });

    const validZip = await projectionArchive(`<Issue id="${projectionIssueId}"><Title>Test</Title><Status>Open</Status></Issue>`);
    const pushRoute = loadTsModule("src/app/api/cloud-sync/push/route.ts", {
      "next/server": { after: () => {}, NextResponse },
      "@/lib/bimsync-parser": bimsyncParser,
      "@/lib/cloud-sync-desktop-auth": {
        authorizeDesktopCloudSync: async () => ({
          ok: true, mode: "local_dev", authKind: "account", projectId, buildingId,
          projectCode: "100", projectName: "P", buildingCode: "B", buildingName: "Bld",
          coordinateMode: "Shared", label: "P/B", verifiedActor: "Admin", effectiveRole: "SuperAdmin", canWrite: true,
          user: { id: userId, email: "admin@example.com", displayName: "Admin", provider: "email", providerLabel: "Email", isSuperAdmin: true, isLockedOwner: true, projectRoles: [] },
        }),
      },
      "@/lib/cloud-issues-store": cloudIssuesStore,
      "@/lib/cloud-sync-push-guard": {
        enforceSyncPushRbac: async (input) => {
          assert.equal(input.stagedUpload, true, "push/route.ts must promote all R2 pushes via stagedUpload validation");
          return { ok: true, storageBytes: validZip, byteSize: validZip.byteLength, strippedTeamDirectory: false };
        },
      },
      "@/lib/cloud-sync-staging": stagingMock,
      "@/lib/cloud-sync-store": cloudSyncStore,
      "@/lib/r2-storage": r2Mock,
    });

    // Reject missing/bad uploadReceipt on non-staged direct R2 key without deleting unverified key
    const badReceiptRes = await pushRoute.POST(new NextRequest("https://portal.test/api/cloud-sync/push", {
      method: "POST",
      body: JSON.stringify({ projectId, buildingId, packageId: directPkgId, storageProvider: "r2", storageKey: directKey, uploadReceipt: "bad" }),
    }));
    assert.equal(badReceiptRes.status, 403);
    assert.deepEqual(deleted, []);

    // Reject oversized inline payload (> 64 MB) with 413
    const hugeBase64 = "A".repeat(Math.ceil((bimsyncParser.MAX_BIMSYNC_ARCHIVE_BYTES + 1024) * 4 / 3));
    const tooLargeRes = await pushRoute.POST(new NextRequest("https://portal.test/api/cloud-sync/push", {
      method: "POST",
      body: JSON.stringify({ projectId, buildingId, packageId: "pkg-huge", storageProvider: "inline", packageBase64: hugeBase64 }),
    }));
    assert.equal(tooLargeRes.status, 413);

    // presign defaults staged=true when omitted
    const presignRoute = loadTsModule("src/app/api/cloud-sync/presign/route.ts", {
      "@/lib/cloud-sync-desktop-auth": {
        authorizeDesktopCloudSync: async () => ({
          ok: true, user: { id: userId },
        }),
      },
      "@/lib/cloud-sync-store": cloudSyncStore,
      "@/lib/r2-storage": { ...r2Storage, isR2Configured: () => true, createR2PresignedUrl: ({ key }) => `https://r2.test/put/${key}` },
      "@/lib/server-auth": { authenticateWebRequest: async () => ({ ok: true, user: { id: userId } }) },
    });
    const presignRes = await presignRoute.POST(new NextRequest("https://portal.test/api/cloud-sync/presign", {
      method: "POST",
      body: JSON.stringify({ projectId, buildingId, packageId: directPkgId, client: "navisworks" }),
    }));
    const presignJson = await presignRes.json();
    assert.equal(presignJson.ok, true);
    assert.equal(r2Storage.isValidBimsyncStagingR2Key(presignJson.storageKey, projectId, buildingId), true);

    // cloud-sync-store never overwrites an existing packageId and rejects cross-scope/cross-client collisions with 409
    const first = await cloudSyncStore.pushCloudSyncPackage({
      skipTokenCheck: true, projectId: "p-a", buildingId: "b-a", sourceClient: "navisworks",
      packageId: "pkg-immutable-1", packageBase64: Buffer.from("one").toString("base64"),
    }, { devDir: tmpDir, forceLocal: true });
    assert.equal(first.ok, true);

    const sameRetry = await cloudSyncStore.pushCloudSyncPackage({
      skipTokenCheck: true, projectId: "p-a", buildingId: "b-a", sourceClient: "navisworks",
      packageId: "pkg-immutable-1", packageBase64: Buffer.from("tampered").toString("base64"),
    }, { devDir: tmpDir, forceLocal: true });
    assert.equal(sameRetry.ok, true);
    assert.equal(sameRetry.reusedExisting, true);

    const crossScope = await cloudSyncStore.pushCloudSyncPackage({
      skipTokenCheck: true, projectId: "p-other", buildingId: "b-a", sourceClient: "navisworks",
      packageId: "pkg-immutable-1", packageBase64: Buffer.from("tampered").toString("base64"),
    }, { devDir: tmpDir, forceLocal: true });
    assert.equal(crossScope.ok, false);
    assert.equal(crossScope.status, 409);

    // Unused valid direct key promotion check via staging + route
    assert.equal(stagingMock.verifyStagedBimsyncUpload(receipt, { projectId, buildingId, storageKey: directKey, packageId: directPkgId, userId }), false);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("Wave 2 #7: timeline ID case-insensitivity and tampered payload guard in RBAC + mergeProjectedIssues", () => {
  const issueId = "11111111-1111-4111-8111-111111111111";
  const tlIdLower = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
  const tlIdUpper = "AAAAAAAA-AAAA-4AAA-8AAA-AAAAAAAAAAAA";
  const existing = round2Issue(issueId, "ISSUE-001", {
    assignee: "Karn",
    status: "Open",
    updatedAtUtc: "2026-12-01T10:00:00Z",
    timeline: [
      { id: tlIdLower, kind: "Updated", category: "UPDATE", actor: "Admin", occurredAtUtc: "2026-12-01T10:00:00Z", fieldName: "Title", previousValue: "A", newValue: "B" },
    ],
  });

  // Tampered payload reusing uppercase timeline ID on older copy must NOT be treated as stale carry-over
  const tamperedIncoming = {
    ...existing,
    status: "Closed",
    updatedAtUtc: "2026-12-01T09:00:00Z",
    timeline: [
      { id: tlIdUpper, kind: "StatusChanged", category: "STATUS", actor: "Attacker", occurredAtUtc: "2026-12-01T09:00:00Z", previousValue: "Open", newValue: "Closed" },
    ],
  };
  const rbac = cloudSyncRbac.validateSyncPackageMutationsRbac({
    parsed: { issues: [tamperedIncoming], deletedIssueIds: [], teamMembers: [], deletedSourceTombstones: [], summary: { packageId: "p", sourceModelName: "", sourceHostApp: "Revit", coordinateMode: "Shared", issueCount: 1, imageCount: 0, beforeCount: 0, afterCount: 0, teamMemberCount: 0, tombstoneCount: 0, deletedSourceTombstones: [] } },
    existingIssues: [existing],
    actorTokens: ["somchai"],
    isAdmin: false,
  });
  assert.equal(rbac.ok, false);
  assert.equal(rbac.status, 403);

  // Merge: previous timeline entry stays immutable and casing variants collapse to 1 entry
  const merged = issueSnapshotMerge.mergeProjectedIssues([existing], [tamperedIncoming], []);
  assert.equal(merged[0].timeline.length, 1);
  assert.equal(merged[0].timeline[0].id, tlIdLower);
  assert.equal(merged[0].status, "Open");
});

test("Wave 2 #8 & #22: parseBimsyncArchive bounds decompressed attachment size (spoofed @_size) and preserves DueDate absent vs cleared", async () => {
  // #22: omitted DueDate -> undefined (carries prior); explicit <DueDate></DueDate> -> "" (clears prior)
  const zipOmitted = await projectionArchive(`<Issue id="${projectionIssueId}" displayId="ISSUE-001"><Title>T</Title><Status>Open</Status></Issue>`);
  const parsedOmitted = await bimsyncParser.parseBimsyncArchive(zipOmitted, [], [], false);
  assert.equal(parsedOmitted.issues[0].dueDate, undefined);

  const zipCleared = await projectionArchive(`<Issue id="${projectionIssueId}" displayId="ISSUE-001"><Title>T</Title><Status>Open</Status><DueDate></DueDate></Issue>`);
  const parsedCleared = await bimsyncParser.parseBimsyncArchive(zipCleared, [], [], false);
  assert.equal(parsedCleared.issues[0].dueDate, "");

  const baseWithDue = round2Issue(projectionIssueId, "ISSUE-001", { dueDate: "2026-12-20", updatedAtUtc: "2026-12-01T10:00:00Z" });
  const deltaNoDue = { ...parsedOmitted.issues[0], title: "Renamed", updatedAtUtc: "2026-12-01T11:00:00Z" };
  assert.equal(issueSnapshotMerge.mergeProjectedIssues([baseWithDue], [deltaNoDue], [])[0].dueDate, "2026-12-20");

  const deltaClearDue = { ...parsedCleared.issues[0], title: "Cleared", updatedAtUtc: "2026-12-01T12:00:00Z" };
  assert.equal(issueSnapshotMerge.mergeProjectedIssues([baseWithDue], [deltaClearDue], [])[0].dueDate, "");

  // #8: reject malformed attachment exceeding MAX_SINGLE_MEDIA_EXTRACT_BYTES even if @_size lies ("10")
  const JSZip = require("jszip");
  const oversizedBuf = Buffer.alloc(51 * 1024 * 1024, 0x41);
  const bombZip = new JSZip();
  bombZip.file("sync-manifest.xml", `<?xml version="1.0" encoding="utf-8"?><BimSyncPackage packageId="p" channelId="c" createdAtUtc="2026-12-01T00:00:00Z"><Issues><Issue id="${projectionIssueId}"><Title>B</Title><Status>Open</Status><Attachments><Attachment id="att-1" name="bomb.bin" path="files/${projectionIssueId}/bomb.bin" size="10" /></Attachments></Issue></Issues></BimSyncPackage>`);
  bombZip.file(`files/${projectionIssueId}/bomb.bin`, oversizedBuf);
  const bombBytes = await bombZip.generateAsync({ type: "uint8array", compression: "DEFLATE" });
  await assert.rejects(
    () => bimsyncParser.parseBimsyncArchive(bombBytes, [], [], true),
    /exceeds maximum allowed/i
  );
});

test("Wave 2 #21: verifyDesktopToken & getSnapshotStateForRbac fail closed on outage or unprojected packages", async () => {
  const errStore = loadTsModule("src/lib/desktop-auth-store.ts", {
    "./auth-rbac": authRbac,
    "./server-auth": serverAuth,
    "./supabase": {
      createServiceSupabase: () => ({
        from: (table) => {
          const q = {
            select: () => q, update: () => q, eq: () => q, or: () => q, limit: () => q, maybeSingle: async () => ({ data: null, error: null }),
            then(resolve) {
              if (table === "desktop_user_tokens") {
                return Promise.resolve({
                  data: [{ id: "tok-1", user_id: "uid-1", email: "user@example.com", display_name: "User", provider: "email", host_app: "Navisworks", is_revoked: false, expires_at_utc: "2099-01-01T00:00:00Z" }],
                  error: null,
                }).then(resolve);
              }
              return Promise.resolve({ data: [], error: null }).then(resolve);
            },
          };
          return q;
        },
        auth: {
          admin: {
            getUserById: async () => ({ data: { user: null }, error: { message: "Auth outage" } }),
          },
        },
      }),
    },
  });
  await assert.rejects(
    () => errStore.verifyDesktopToken("bim_desk_test_token_value"),
    (err) => err && err.status === 503
  );

  // getSnapshotStateForRbac returns null (503) if catch-up fails AND unprojected packages exist in cloud_sync_packages
  let headerCalls = 0;
  const unprojectedStore = r5Store({}, () => ({
    from(table) {
      const q = {
        select: () => q, eq: () => q, gt: () => q, order: () => q, limit: () => q, abortSignal: () => q,
        async maybeSingle() {
          if (table === "cloud_building_issue_snapshots") {
            headerCalls++;
            if (headerCalls === 1) throw new Error("projection timeout");
            return { data: { package_cursor: 5, issues_json: [], team_members_json: [] }, error: null };
          }
          return { data: null, error: null };
        },
        then(resolve) {
          if (table === "cloud_sync_packages") {
            return Promise.resolve({ data: [{ projection_cursor: 6 }], error: null }).then(resolve);
          }
          return Promise.resolve({ data: [], error: null }).then(resolve);
        },
      };
      return q;
    },
  }));
  assert.equal(await unprojectedStore.getSnapshotStateForRbac(projectionScope), null);
});

test("Wave 3 #13 & #23: pending edit eviction resists future clock skew, updates canonicalDisplayIds, and merges full queued metadata", () => {
  const baseIssue = {
    id: "11111111-1111-4111-8111-111111111111",
    displayId: "ISSUE-999",
    title: "Old Title",
    description: "Old desc",
    status: "Open",
    priority: "Normal",
    assignee: "",
    watchers: [],
    level: "L01",
    location: "Grid A",
    rootCause: "Coordination",
    updatedAtUtc: "2026-12-08T10:00:00Z",
    timeline: [{ id: "tl-0", kind: "Created", category: "CREATED", actor: "Admin", occurredAtUtc: "2026-12-08T10:00:00Z" }],
  };
  // Client clock is 10 minutes ahead of server, so server clamped projected updatedAtUtc to 10:01:00Z
  const tlEditId = "22222222-2222-4222-8222-222222222222";
  const editedIssue = {
    ...baseIssue,
    title: "New Title",
    priority: "High",
    issueType: "RFI",
    dueDate: "2026-12-20",
    customFieldValues: { "cf-1": "Zone B" },
    updatedAtUtc: "2026-12-08T10:11:00Z",
    timeline: [
      { id: tlEditId, kind: "Updated", category: "UPDATE", actor: "Alice", occurredAtUtc: "2026-12-08T10:11:00Z", fieldName: "Title", previousValue: "Old Title", newValue: "New Title" },
      ...baseIssue.timeline,
    ],
  };

  const pendingMap = new Map();
  const mutation = { issue: editedIssue, previous: baseIssue };
  pendingMap.set(editedIssue.id, mutation);
  markPendingEditAccepted(mutation, pendingMap, {
    baseRevision: 5,
    packageId: "pkg-w3-1",
    canonicalDisplayIds: { [editedIssue.id]: "ISSUE-042" },
  });
  assert.equal(mutation.issue.displayId, "ISSUE-042", "canonicalDisplayIds updates accepted pending edit");

  // Not yet projected -> stay pending
  assert.equal(
    shouldEvictAcceptedPendingEdit(mutation, {
      deletedIds: new Set(),
      projected: baseIssue,
      snapshotRevision: 5,
      watermarkPackageId: "pkg-prev",
    }),
    false
  );

  // Projected with server-clamped timestamp < client clock -> evicts via timeline inclusion!
  const serverProjected = {
    ...editedIssue,
    displayId: "ISSUE-042",
    updatedAtUtc: "2026-12-08T10:01:00Z",
    timeline: [
      { ...editedIssue.timeline[0], id: tlEditId.toUpperCase(), occurredAtUtc: "2026-12-08T10:01:00Z" },
      ...baseIssue.timeline,
    ],
  };
  assert.equal(
    shouldEvictAcceptedPendingEdit(mutation, {
      deletedIds: new Set(),
      projected: serverProjected,
      snapshotRevision: 6,
      watermarkPackageId: "pkg-other",
    }),
    true
  );

  // #23: mergeQueuedIssueMetadata preserves all editable metadata fields and stays reference-idempotent
  const immediateComment = {
    ...baseIssue,
    timeline: [
      { id: "tl-cmt", kind: "CommentAdded", category: "COMMENT", actor: "Alice", occurredAtUtc: "2026-12-08T10:12:00Z", commentBody: "Check" },
      ...baseIssue.timeline,
    ],
  };
  const merged = mergeQueuedIssueMetadata(immediateComment, editedIssue);
  assert.equal(merged.title, "New Title");
  assert.equal(merged.priority, "High");
  assert.equal(merged.issueType, "RFI");
  assert.equal(merged.dueDate, "2026-12-20");
  assert.deepEqual(merged.customFieldValues, { "cf-1": "Zone B" });
  assert.strictEqual(mergeQueuedIssueMetadata(merged, editedIssue), merged);

  const bwpSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/BuildingWorkspaceProvider.tsx"), "utf8");
  for (const fnName of ["handleAttachAfter", "handleSetImageRole", "handleDeleteImage", "handlePostComment"]) {
    const start = bwpSrc.indexOf(`const ${fnName}`);
    const body = bwpSrc.slice(start, start + 300);
    assert.ok(body.includes("getIssueForEdit(activeBuilding, issueId)"), `${fnName} must use getIssueForEdit`);
  }
});

test("Wave 3 #16: unpublished draft isolation across canViewIssueOnWeb, /api/issues, reports, and notifications", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const aliceDraft = {
    id: "d1111111-1111-4111-8111-111111111111",
    displayId: "ISSUE-010",
    title: "Alice Draft",
    description: "",
    status: "Open",
    priority: "Normal",
    assignee: "Bob",
    watchers: ["Carol"],
    level: "L99-Private",
    location: "",
    rootCause: "PrivateCause",
    isPublished: false,
    createdBy: "Alice",
    updatedBy: "Alice",
    updatedAtUtc: "2026-12-08T09:00:00Z",
    images: [],
    elementRefs: [],
    timeline: [
      { id: "tl-d1", kind: "CommentAdded", category: "COMMENT", actor: "Alice", occurredAtUtc: "2026-12-08T09:00:00Z", commentBody: "Hi @Bob" },
    ],
  };
  const pubIssue = {
    ...aliceDraft,
    id: "p2222222-2222-4222-8222-222222222222",
    displayId: "ISSUE-011",
    title: "Public Issue",
    level: "L01",
    rootCause: "PublicCause",
    isPublished: true,
    timeline: [],
  };

  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: aliceDraft, isAdmin: false, userTokens: ["Alice"] }), true);
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: aliceDraft, isAdmin: false, userTokens: ["Bob"] }), false);
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: aliceDraft, isAdmin: true, userTokens: ["Bob"] }), true);
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: pubIssue, isAdmin: false, userTokens: ["Bob"] }), true);

  // Team notifications exclude unpublished drafts even on @mention / assignee
  const notifs = teamNotifications.buildTeamNotifications({
    projects: [{ id: "prj", buildings: [{ id: "bld", buildingCode: "A", buildingName: "A", issues: [aliceDraft] }] }],
    userIdentityTokens: ["Bob"],
    readState: { readIds: [] },
    isProjectAdmin: true,
  });
  assert.equal(notifs.length, 0);

  // Report options, filter, and CSV exclude unpublished drafts by default
  const opts = reportFilter.extractReportFilterOptions([aliceDraft, pubIssue]);
  assert.deepEqual(opts.levels, ["L01"]);
  assert.deepEqual(opts.rootCauses, ["PublicCause"]);
  assert.deepEqual(reportFilter.filterAndSortReportIssues([aliceDraft, pubIssue], reportFilter.DEFAULT_REPORT_FILTER).map((i) => i.id), [pubIssue.id]);
  const csv = reportFilter.serializeReportIssuesCsv([aliceDraft, pubIssue]);
  assert.equal(csv.includes("Alice Draft"), false);
  assert.equal(csv.includes("Public Issue"), true);

  // /api/issues hides Alice's draft from Bob (non-admin member) and keeps it for Alice / TeamAdmin
  let role = "Assignee", viewerName = "Bob", viewerEmail = "bob@example.com";
  const issuesRoute = loadTsModule("src/app/api/issues/route.ts", {
    "next/server": { NextResponse },
    "@/lib/building-issue-cache": buildingIssueCache,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/cloud-issues-store": {
      ...cloudIssuesStore,
      getBuildingIssueSnapshot: async () => ({
        ...projectionScope, revision: 1, watermarkPackageId: "p1", watermarkCreatedAtUtc: "2026-12-08T09:00:00Z",
        issues: [aliceDraft, pubIssue], teamMembers: [], lastSync: null,
        issueSummary: buildingIssueCache.computeBuildingIssueSummary([aliceDraft, pubIssue]),
        serverTimeUtc: "2026-12-08T09:00:00Z", mediaExpiresAtUtc: "2026-12-08T10:00:00Z",
      }),
    },
    "@/lib/server-auth": {
      extractBearerToken: () => "tok",
      authenticateWebRequest: async () => ({ ok: true, user: { id: "u", displayName: viewerName, email: viewerEmail, isSuperAdmin: false, projectRole: role } }),
    },
    "@/lib/supabase": { createServiceSupabase: () => null },
  });
  const callApi = async () => (await issuesRoute.GET(new NextRequest(`https://portal.test/api/issues?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();

  const bobView = await callApi();
  assert.deepEqual(bobView.issues.map((i) => i.id), [pubIssue.id]);
  assert.equal(bobView.issueSummary.totalIssues, 1);

  viewerName = "Alice"; viewerEmail = "alice@example.com";
  const aliceView = await callApi();
  assert.deepEqual(aliceView.issues.map((i) => i.id), [aliceDraft.id, pubIssue.id]);

  role = "TeamAdmin"; viewerName = "Carol"; viewerEmail = "carol@example.com";
  const adminView = await callApi();
  assert.deepEqual(adminView.issues.map((i) => i.id), [aliceDraft.id, pubIssue.id]);
});

test("Wave 3 #24: resolveClosedAuditPatch & mergeProjectedIssues stamp/clear closedBy and closedAtUtc", () => {
  const issueEdit = loadTsModule("src/lib/issue-edit.ts", {
    "./bimsync-exporter": bimsyncExporter,
    "./issue-permissions": issuePermissions,
    "./types": {},
  });
  const closed = issueEdit.resolveClosedAuditPatch({ status: "InReview" }, "Closed", "Somchai", "2026-12-08T10:00:00Z");
  assert.deepEqual(closed, { closedBy: "Somchai", closedAtUtc: "2026-12-08T10:00:00Z" });

  const reopened = issueEdit.resolveClosedAuditPatch(
    { status: "Closed", closedBy: "Somchai", closedAtUtc: "2026-12-08T10:00:00Z" },
    "InProgress",
    "Alice",
    "2026-12-08T11:00:00Z"
  );
  assert.deepEqual(reopened, { closedBy: "", closedAtUtc: "" });

  // Concurrent merge: reopened status wins cleanly without stale closedBy coming back via CARRIED_DESKTOP_METADATA
  const baseClosed = round2Issue(projectionIssueId, "ISSUE-001", {
    status: "Closed",
    closedBy: "Somchai",
    closedAtUtc: "2026-12-08T10:00:00Z",
    updatedAtUtc: "2026-12-08T10:00:00Z",
    timeline: [{ id: "t1", kind: "StatusChanged", category: "STATUS", actor: "Somchai", occurredAtUtc: "2026-12-08T10:00:00Z", previousValue: "InReview", newValue: "Closed" }],
  });
  const incomingReopen = {
    ...baseClosed,
    status: "InProgress",
    closedBy: "",
    closedAtUtc: "",
    updatedAtUtc: "2026-12-08T11:00:00Z",
    timeline: [
      { id: "t2", kind: "StatusChanged", category: "STATUS", actor: "Alice", occurredAtUtc: "2026-12-08T11:00:00Z", previousValue: "Closed", newValue: "InProgress" },
      ...baseClosed.timeline,
    ],
  };
  const merged = issueSnapshotMerge.mergeProjectedIssues([baseClosed], [incomingReopen], []);
  assert.equal(merged[0].status, "InProgress");
  assert.equal(merged[0].closedBy, "");
  assert.equal(merged[0].closedAtUtc, "");
});

test("Wave 3 #14, #15 & #25: BuildingWorkspaceProvider deps and TrackAViewport disposal, WebGL context recovery & O(1) IFC index", () => {
  const bwpSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/BuildingWorkspaceProvider.tsx"), "utf8");
  assert.ok(bwpSrc.includes("[setSelectedIssueId]"), "dispatchViewportCommand must list setSelectedIssueId in useCallback deps");

  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.ok(vpSrc.includes("disposeObjectResources"), "TrackAViewport must use shared-material-safe disposeObjectResources");
  assert.ok(vpSrc.includes("clearAndDisposeGroup(measureGroupRef.current"), "measureGroup clears must dispose child geometries/materials");
  assert.ok(vpSrc.includes("webglcontextlost") && vpSrc.includes("webglcontextrestored"), "TrackAViewport must handle WebGL context loss/restore");
  assert.ok(vpSrc.indexOf('removeEventListener("webglcontextlost"') < vpSrc.indexOf("renderer.forceContextLoss()"),
    "webglcontextlost listener must be detached before intentional forceContextLoss on unmount");
  assert.ok(vpSrc.includes("const indexByExpressId = new Map"), "StreamAllMeshes must use O(1) Map lookup");
  assert.equal(vpSrc.includes("extractedIndex.some("), false, "StreamAllMeshes must not scan extractedIndex with O(N^2) .some()");
  assert.ok(vpSrc.includes("if (modelsRoot.children.length === 0)"), "disposeAndRemoveModelGroup must reset sceneAnchorRef when last model is removed");
});

test("auth-fetch controller handles single-flight silent refresh, interactive re-auth replay/cancel, background 401, and account checks", async () => {
  const authFetchMod = loadTsModule("src/lib/auth-fetch.ts");

  // 1. Account identity match guard (case-insensitive email + exact id)
  assert.equal(
    authFetchMod.isSameAuthenticatedAccount(
      { id: "u-1", email: "Ball@Example.com" },
      { id: "u-1", email: "ball@example.com" }
    ),
    true
  );
  assert.equal(
    authFetchMod.isSameAuthenticatedAccount(
      { id: "u-1", email: "ball@example.com" },
      { id: "u-2", email: "ball@example.com" }
    ),
    false
  );
  assert.equal(
    authFetchMod.isSameAuthenticatedAccount(
      { id: "u-1", email: "ball@example.com" },
      { id: "u-1", email: "other@example.com" }
    ),
    false
  );

  // 2. Single-flight silent refresh: 3 concurrent 401s trigger refreshAccessToken once and replay all 3 with new Bearer token
  let activeToken = "tok-expired";
  let refreshCount = 0;
  let reAuthTriggered = 0;
  const seenAuthHeaders = [];
  const c1 = authFetchMod.createAuthFetchController({
    getAccessToken: () => activeToken,
    refreshAccessToken: async () => {
      refreshCount++;
      await new Promise((r) => setTimeout(r, 15));
      activeToken = "tok-refreshed";
      return activeToken;
    },
    onReAuthRequired: () => {
      reAuthTriggered++;
    },
    fetchImpl: async (_input, init) => {
      const auth = new Headers(init?.headers).get("Authorization");
      seenAuthHeaders.push(auth);
      if (auth === "Bearer tok-refreshed") {
        return new Response(JSON.stringify({ ok: true }), { status: 200 });
      }
      return new Response(JSON.stringify({ error: "Invalid token" }), { status: 401 });
    },
  });

  const batch = await Promise.all([
    c1.authFetch("/api/projects"),
    c1.authFetch("/api/issues"),
    c1.authFetch("/api/cloud-models"),
  ]);
  assert.deepEqual(batch.map((r) => r.status), [200, 200, 200]);
  assert.equal(refreshCount, 1);
  assert.equal(reAuthTriggered, 0);
  assert.deepEqual(
    seenAuthHeaders.filter((h) => h === "Bearer tok-refreshed").length,
    3
  );

  // 3. Interactive mode waits for modal re-auth and auto-replays paused write request; background mode returns 401 immediately
  let modalOpenCount = 0;
  let c2Token = "tok-dead";
  const c2 = authFetchMod.createAuthFetchController({
    getAccessToken: () => c2Token,
    refreshAccessToken: async () => null,
    onReAuthRequired: () => {
      modalOpenCount++;
    },
    fetchImpl: async (_input, init) => {
      const auth = new Headers(init?.headers).get("Authorization");
      if (auth === "Bearer tok-relogin") {
        return new Response(JSON.stringify({ saved: true }), { status: 200 });
      }
      return new Response(JSON.stringify({ error: "Expired" }), { status: 401 });
    },
  });

  const bgRes = await c2.authFetch("/api/cloud-sync/team-directory", {}, { mode: "background" });
  assert.equal(bgRes.status, 401);
  assert.equal(modalOpenCount, 1);
  assert.equal(c2.hasPendingReAuth(), false);

  const interactivePromise = c2.authFetch("/api/auth/profile", { method: "PATCH" }, { mode: "interactive" });
  await new Promise((r) => setTimeout(r, 15));
  assert.equal(c2.hasPendingReAuth(), true);
  c2Token = "tok-relogin";
  c2.resolveReAuth("tok-relogin");
  const interactiveRes = await interactivePromise;
  assert.equal(interactiveRes.status, 200);
  assert.equal(c2.hasPendingReAuth(), false);

  // 4. Cancel re-auth (Sign Out) unblocks awaiting interactive callers cleanly with 401
  c2Token = "tok-dead";
  const waitingPromise = c2.authFetch("/api/projects", { method: "POST" }, { mode: "interactive" });
  await new Promise((r) => setTimeout(r, 15));
  assert.equal(c2.hasPendingReAuth(), true);
  c2.cancelReAuth();
  const cancelledRes = await waitingPromise;
  assert.equal(cancelledRes.status, 401);
  assert.equal(c2.hasPendingReAuth(), false);

  // 5. Retry still returning 401 triggers re-auth without looping indefinitely
  let retryCalls = 0;
  let retryModalCount = 0;
  const c3 = authFetchMod.createAuthFetchController({
    getAccessToken: () => "tok-1",
    refreshAccessToken: async () => "tok-2",
    onReAuthRequired: () => {
      retryModalCount++;
    },
    fetchImpl: async () => {
      retryCalls++;
      return new Response(null, { status: 401 });
    },
  });
  const deadRes = await c3.authFetch("/api/issues", {}, { mode: "background" });
  assert.equal(deadRes.status, 401);
  assert.equal(retryCalls, 2);
  assert.equal(retryModalCount, 1);

  // 6. Source wiring & security guards across PortalProvider, SessionReAuthModal, callback & desktop page
  const portalSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalProvider.tsx"), "utf8");
  const modalSrc = fs.readFileSync(path.join(rootDir, "src/components/SessionReAuthModal.tsx"), "utf8");
  const callbackSrc = fs.readFileSync(path.join(rootDir, "src/app/auth/callback/page.tsx"), "utf8");
  const desktopPageSrc = fs.readFileSync(path.join(rootDir, "src/app/auth/desktop/page.tsx"), "utf8");

  assert.ok(portalSrc.includes("<SessionReAuthModal"), "PortalProvider must render SessionReAuthModal");
  assert.ok(portalSrc.includes("isSameAuthenticatedAccount"), "PortalProvider must verify re-authed account identity");
  assert.ok(portalSrc.includes("registerPortalAuthFetchController"), "PortalProvider must register portalAuthFetch controller");
  assert.ok(!portalSrc.includes("res.status === 401 && !retriedAfterRefresh"),
    "PortalProvider must handle 401 on retry without falling through to fallbackUser");
  assert.ok(portalSrc.includes('scope: "local"'), "PortalProvider must clear local session on cold-boot 401");
  assert.ok(modalSrc.includes("skipBrowserRedirect: true"), "SessionReAuthModal must use OAuth popup without full-page redirect");
  assert.ok(modalSrc.includes("REAUTH_BROADCAST_CHANNEL"), "SessionReAuthModal must listen via BroadcastChannel");
  assert.ok(callbackSrc.includes("REAUTH_BROADCAST_CHANNEL") && callbackSrc.includes('get("popup")'),
    "OAuth callback must support popup=1 and BroadcastChannel notification");
  assert.ok(desktopPageSrc.includes("res.status === 401") && desktopPageSrc.includes("noticeMsg={sessionNotice}"),
    "Desktop approval page must refresh/re-prompt on 401 while keeping ?code=");
});

test("IfcModelUploadModal declares all React hooks unconditionally before early return (prevents React #310)", () => {
  const modalSrc = fs.readFileSync(path.join(rootDir, "src/components/IfcModelUploadModal.tsx"), "utf8");
  const earlyReturnMarker = "if (!isOpen) return null;";
  const splitIdx = modalSrc.indexOf(earlyReturnMarker);
  assert.ok(splitIdx > 0, "Expected early return guard in IfcModelUploadModal");
  const afterEarlyReturn = modalSrc.slice(splitIdx + earlyReturnMarker.length);
  assert.equal(
    /\buse(State|Memo|Effect|Callback|Ref|LayoutEffect|Id|Context|Reducer)\s*[<(]/.test(afterEarlyReturn),
    false,
    "No React hooks may appear after if (!isOpen) return null;"
  );
});

test("rayIntersectsAabb and raycastBatchedElementRanges accelerate batched IFC hits with clipping & sidedness", () => {
  const positions = new Float32Array([
    // Element A (closer, z = 2, x in [0..2], y in [0..2])
    0, 0, 2,  2, 0, 2,  0, 2, 2,
    // Element B (farther, z = 5, x in [0..2], y in [0..2])
    0, 0, 5,  2, 0, 5,  0, 2, 5,
    // Element C (off to the side, x in [10..12])
    10, 0, 1, 12, 0, 1, 10, 2, 1,
  ]);
  const indices = new Uint32Array([0, 1, 2, 3, 4, 5, 6, 7, 8]);
  const ranges = [
    {
      expressId: 101,
      revitElementId: "1001",
      ifcType: "IfcWall",
      name: "Wall A",
      indexStart: 0,
      indexCount: 3,
      center: { x: 0.67, y: 0.67, z: 2 },
      boundsMin: { x: 0, y: 0, z: 2 },
      boundsMax: { x: 2, y: 2, z: 2 },
    },
    {
      expressId: 102,
      revitElementId: "1002",
      ifcType: "IfcSlab",
      name: "Slab B",
      indexStart: 3,
      indexCount: 3,
      center: { x: 0.67, y: 0.67, z: 5 },
      boundsMin: { x: 0, y: 0, z: 5 },
      boundsMax: { x: 2, y: 2, z: 5 },
    },
    {
      expressId: 103,
      revitElementId: "1003",
      ifcType: "IfcColumn",
      name: "Col C",
      indexStart: 6,
      indexCount: 3,
      center: { x: 10.67, y: 0.67, z: 1 },
      boundsMin: { x: 10, y: 0, z: 1 },
      boundsMax: { x: 12, y: 2, z: 1 },
    },
  ];

  // Ray from z=0 along +z at (0.5, 0.5)
  const ray = { origin: { x: 0.5, y: 0.5, z: 0 }, direction: { x: 0, y: 0, z: 1 } };
  assert.equal(ifcMeshBatcher.rayIntersectsAabb(ray, ranges[0].boundsMin, ranges[0].boundsMax), 2);
  assert.equal(ifcMeshBatcher.rayIntersectsAabb(ray, ranges[2].boundsMin, ranges[2].boundsMax), null);

  // Closest hit is Element A (expressId 101, faceIndex 0, z = 2)
  const closest = ifcMeshBatcher.raycastBatchedElementRanges(ray, positions, indices, ranges);
  assert.ok(closest);
  assert.equal(closest.element.expressId, 101);
  assert.equal(closest.faceIndex, 0);
  assert.ok(Math.abs(closest.distanceLocal - 2) < 1e-6);

  // Clipping predicate rejects z < 3 -> automatically hits Slab B behind it (expressId 102, faceIndex 1, z = 5)
  const clipped = ifcMeshBatcher.raycastBatchedElementRanges(ray, positions, indices, ranges, {
    isLocalPointAccepted: (_x, _y, z) => z >= 3,
  });
  assert.ok(clipped);
  assert.equal(clipped.element.expressId, 102);
  assert.equal(clipped.faceIndex, 1);
  assert.ok(Math.abs(clipped.distanceLocal - 5) < 1e-6);

  // Single-sided check respects winding: triangle 0 has normal +z, so ray moving +z hits back face unless doubleSided=true
  const frontOnlyMiss = ifcMeshBatcher.raycastBatchedElementRanges(ray, positions, indices, ranges, {
    doubleSided: false,
  });
  assert.equal(frontOnlyMiss, null);

  // Source guards preventing regression of 3D Pin hover stutter in TrackAViewport
  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.ok(vpSrc.includes("raycastBatchedElementRanges"), "TrackAViewport must use fast AABB-filtered batched raycasting");
  assert.ok(vpSrc.includes("syncMaterialClippingPlanes"), "TrackAViewport must guard material.needsUpdate behind plane count changes");
  assert.equal(vpSrc.includes("setHoverPinScreen("), false, "Hover pin cursor must move via GPU transform ref without React state updates");
  assert.equal(vpSrc.includes("setHoverPin("), false, "Hover pin readout must update via DOM ref without React re-renders");
});

test("BuildingWorkspaceProvider & Building3dWorkspace support null selectedIssue, URL clearing, and sidebar auto-collapse on deselect", () => {
  const bwpSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/BuildingWorkspaceProvider.tsx"), "utf8");
  const wsSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/Building3dWorkspace.tsx"), "utf8");

  assert.equal(
    bwpSrc.includes("visibleIssues[0] ?? issues[0]"),
    false,
    "selectedIssue must default to null when unselected rather than forcing visibleIssues[0]"
  );
  assert.ok(bwpSrc.includes("setClearedQueryIssue"), "Clearing ?issue= query param must take effect immediately");
  assert.ok(bwpSrc.includes("issue: undefined"), "Deselecting must strip ?issue= from the 3D route URL");

  assert.ok(wsSrc.includes("handleDeselectIssue"), "Issue cards must support click-to-deselect toggle");
  assert.ok(wsSrc.includes("if (!rightSidebarLocked) setRightSidebarOpen(false);"), "Deselecting must auto-collapse right sidebar unless locked");
  assert.ok(wsSrc.includes("aria-pressed={isSel}"), "Issue card button must expose aria-pressed selection state");
  assert.ok(wsSrc.includes("คลิกอีกครั้งเพื่อยกเลิกการเลือกประเด็นนี้"), "Selected card must show bilingual deselect hint");
});

test("TrackAViewport renders synchronously inside ResizeObserver and matches 3D scene backdrop to prevent white flash", () => {
  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.ok(vpSrc.includes("bg-[#DCE7F3]"), "Canvas container must use #DCE7F3 matching Three.js scene.background");
  assert.ok(vpSrc.includes('renderer.domElement.style.display = "block"'), "WebGL canvas should render as block element");

  const resizeStart = vpSrc.indexOf("const resize = () => {");
  assert.ok(resizeStart >= 0, "Expected resize handler inside ResizeObserver setup");
  const resizeEnd = vpSrc.indexOf("const resizeObserver = new ResizeObserver(resize);", resizeStart);
  const resizeBody = vpSrc.slice(resizeStart, resizeEnd);
  assert.ok(resizeBody.includes("renderer.setSize(w, h);"), "resize() must update renderer size");
  assert.ok(resizeBody.includes("renderer.render(scene, camera);"), "resize() must re-render synchronously before browser Paint");
  assert.ok(resizeBody.includes("projectPinsToScreen();"), "resize() must re-project 3D pins in sync with the resized frame");
  assert.ok(
    resizeBody.indexOf("renderer.setSize(w, h);") < resizeBody.indexOf("renderer.render(scene, camera);"),
    "Synchronous render must happen after renderer.setSize(w, h)"
  );
});

test("Option 1 After photo Split-Button & Icon Zoom live inside BeforeAfterWipe and 3D top toolbar Capture After is removed", () => {
  const wipeSrc = fs.readFileSync(path.join(rootDir, "src/components/BeforeAfterWipe.tsx"), "utf8");
  const wsSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/Building3dWorkspace.tsx"), "utf8");
  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");

  assert.ok(wipeSrc.includes("onCaptureAfter?: () => void;"), "BeforeAfterWipe must accept onCaptureAfter callback");
  assert.ok(wipeSrc.includes('aria-haspopup="menu"'), "BeforeAfterWipe must expose Split-Button dropdown menu");
  assert.ok(wipeSrc.includes("เลือกไฟล์ภาพ After...") && wipeSrc.includes("วางจาก Clipboard"),
    "Split-Button menu must provide both file upload and clipboard paste options");
  assert.ok(wipeSrc.includes("แคป After") && wipeSrc.includes("แคปใหม่"),
    "Primary Split-Button label must switch between แคป After and แคปใหม่");
  assert.equal(wipeSrc.includes("h-7 w-7"), false, "Single Viewpoint header Zoom button must be removed");
  assert.ok(wipeSrc.includes("ขยาย Before") && wipeSrc.includes("setLightboxUrl(beforeSrc)"),
    "Option 2 Before Frosted HUD Zoom button must zoom beforeSrc");
  assert.ok(wipeSrc.includes("ขยาย After") && wipeSrc.includes("setLightboxUrl(afterSrc)"),
    "Option 2 After Frosted HUD Zoom button must zoom afterSrc");
  assert.ok(wipeSrc.includes("setLightboxUrl(thumbSrc)") && wipeSrc.includes("group-hover:opacity-100"),
    "Thumbnail strip must provide per-thumbnail hover Zoom button");

  assert.ok(wsSrc.includes('dispatchViewportCommand(selectedIssue.id, "captureAfter")'),
    "Building3dWorkspace must wire BeforeAfterWipe onCaptureAfter to viewport captureAfter command");
  assert.equal(vpSrc.includes('<span>{isTH ? "แคป After" : "Capture After"}</span>'), false,
    "Top 3D toolbar Capture After button must be removed");
  assert.ok(vpSrc.includes('viewportCommand.action === "captureAfter"'),
    "TrackAViewport must preserve viewportCommand captureAfter handling for Viewpoint card & context menu");
});

test("grid-3d-math builds 4-sided CAD bubbles, rotated bays, deduplicates coincident axes, and formats m/mm", () => {
  const grid3d = loadTsModule("src/lib/grid-3d-math.ts", { "./types": {} });
  const orthoAxes = [
    { id: "u-a", tag: "A", axisGroup: "U", p1: { x: 0, y: -4 }, p2: { x: 0, y: 22 } },
    { id: "u-b", tag: "B", axisGroup: "U", p1: { x: 8, y: -4 }, p2: { x: 8, y: 22 } },
    { id: "u-b-dup", tag: "B2", axisGroup: "U", p1: { x: 8.01, y: -4 }, p2: { x: 8.01, y: 10 } },
    { id: "u-c", tag: "C", axisGroup: "U", p1: { x: 14, y: -4 }, p2: { x: 14, y: 22 } },
    { id: "v-1", tag: "1", axisGroup: "V", p1: { x: -4, y: 0 }, p2: { x: 18, y: 0 } },
    { id: "v-2", tag: "2", axisGroup: "V", p1: { x: -4, y: 6 }, p2: { x: 18, y: 6 } },
    { id: "zero", tag: "Z", axisGroup: "W", p1: { x: 1, y: 1 }, p2: { x: 1, y: 1 } },
  ];

  const bothM = grid3d.build3dGridLayout(orthoAxes, { dimMode: "both", unit: "m", totalPrefix: "รวม" });
  assert.equal(bothM.lines.length, 5, "Coincident (<5cm) and zero-length axes must be filtered");
  assert.equal(bothM.bubbles.length, 10, "Each remaining axis places flat bubbles at both ends (4 sides)");
  for (const b of bothM.bubbles) {
    assert.ok(Math.hypot(b.pos.x - b.lineEnd.x, b.pos.y - b.lineEnd.y) > bothM.bubbleRadiusMeters);
  }
  const bays = bothM.dimensions.filter((d) => !d.isTotal);
  const totals = bothM.dimensions.filter((d) => d.isTotal);
  assert.equal(bays.length, 6, "2 U bays x 2 sides + 1 V bay x 2 sides = 6 bay spans");
  assert.equal(totals.length, 4, "1 U total x 2 sides + 1 V total x 2 sides = 4 total spans");
  assert.ok(bays.some((d) => d.label === "8.00 m"));
  assert.ok(bays.some((d) => d.label === "6.00 m"));
  assert.ok(totals.some((d) => d.label === "รวม 14.00 m"));
  assert.ok(totals.some((d) => d.label === "รวม 6.00 m"));

  const mmBayOnly = grid3d.build3dGridLayout(orthoAxes, { dimMode: "bay", unit: "mm" });
  assert.equal(mmBayOnly.dimensions.filter((d) => d.isTotal).length, 0);
  assert.ok(mmBayOnly.dimensions.some((d) => d.label === "8,000"));
  assert.ok(mmBayOnly.dimensions.some((d) => d.label === "6,000"));

  const dimOff = grid3d.build3dGridLayout(orthoAxes, { dimMode: "off" });
  assert.equal(dimOff.dimensions.length, 0);
  assert.equal(dimOff.bubbles.length, 10);

  // Rotated 30-deg grid spaced 5.00m apart along normal (-sin30, cos30)
  const rad = Math.PI / 6;
  const u = { x: Math.cos(rad), y: Math.sin(rad) };
  const n = { x: -Math.sin(rad), y: Math.cos(rad) };
  const rotAxes = [
    { id: "r1", tag: "R1", axisGroup: "U", p1: { x: 0, y: 0 }, p2: { x: u.x * 20, y: u.y * 20 } },
    {
      id: "r2",
      tag: "R2",
      axisGroup: "U",
      p1: { x: n.x * 5, y: n.y * 5 },
      p2: { x: u.x * 20 + n.x * 5, y: u.y * 20 + n.y * 5 },
    },
  ];
  const rotLayout = grid3d.build3dGridLayout(rotAxes, { dimMode: "bay", unit: "m" });
  assert.equal(rotLayout.dimensions.length, 2);
  assert.equal(rotLayout.dimensions[0].label, "5.00 m");
});

test("TrackAViewport renders Flat CAD 3D IFC Grid Datum on 4 sides with dimensions and Grids popover", () => {
  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.ok(vpSrc.includes("build3dGridLayout("), "TrackAViewport must delegate 4-sided grid + dim layout to build3dGridLayout");
  assert.ok(vpSrc.includes("makeFlatBubbleMesh("), "3D grid bubbles must render flat on the CAD datum plane (no half-sunk upright sprites)");
  assert.ok(vpSrc.includes("makeFlatDimPillMesh("), "3D grid must render flat bay & total dimension labels");
  assert.ok(vpSrc.includes("geom.rotateX(-Math.PI / 2)"), "Flat grid CAD planes must lie horizontal in XZ plane");
  assert.ok(vpSrc.includes("polygonOffset: true"), "Flat grid CAD planes must avoid z-fighting on floor slabs");
  assert.ok(
    vpSrc.includes("gridDimMode") && vpSrc.includes("gridDimUnit") && vpSrc.includes("gridElevationOverride"),
    "TrackAViewport must expose Grids Split-Button controls for Dimensions, Unit, and Level datum"
  );
  const gridEffectStart = vpSrc.indexOf("const makeFlatBubbleMesh =");
  const gridEffectEnd = vpSrc.indexOf("requestRender();", gridEffectStart);
  assert.ok(gridEffectStart > 0 && gridEffectEnd > gridEffectStart, "Flat 3D grid effect block must exist");
  const gridEffectBlock = vpSrc.slice(gridEffectStart, gridEffectEnd);
  assert.ok(gridEffectBlock.includes("depthTest: true"), "3D grid meshes and lines must enable depthTest so building walls occlude them");
  assert.equal(gridEffectBlock.includes("depthTest: false"), false, "3D grid must not X-ray through building walls");
});

test("Admin-only Closed issue visibility across canViewIssueOnWeb, APIs, media guard, reports, notifications, and UI filter", async () => {
  const { NextRequest, NextResponse } = require("next/server");

  const closedPublished = {
    id: "c1111111-1111-4111-8111-111111111111",
    displayId: "ISSUE-003",
    title: "เสา จบที่ระดับเท่าไหร่",
    description: "",
    status: "Closed",
    priority: "Normal",
    assignee: "Bob",
    watchers: ["Carol"],
    level: "ระดับหัวเสา",
    location: "",
    rootCause: "Coordination",
    isPublished: true,
    createdBy: "Bob",
    updatedBy: "Admin",
    updatedAtUtc: "2026-12-10T09:00:00Z",
    images: [],
    elementRefs: [],
    timeline: [
      { id: "tl-c1", kind: "CommentAdded", category: "COMMENT", actor: "Admin", occurredAtUtc: "2026-12-10T09:00:00Z", commentBody: "Closed check @Bob" },
    ],
  };
  const closedDraftByBob = {
    ...closedPublished,
    id: "c2222222-2222-4222-8222-222222222222",
    displayId: "ISSUE-009",
    isPublished: false,
  };
  const openIssue = {
    ...closedPublished,
    id: "o3333333-3333-4333-8333-333333333333",
    displayId: "ISSUE-004",
    title: "Floor:RS1C-ไม่มีคานรับพื้น",
    status: "Open",
    level: "ระดับพื้น ชั้น 2",
    rootCause: "Design",
    timeline: [],
  };

  // 1. Core rule: canViewIssueOnWeb
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: false, userTokens: ["Bob"] }), false, "Assignee must not see Closed issue");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: false, userTokens: ["Carol"] }), false, "Watcher must not see Closed issue");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: false, userTokens: [] }), false, "Guest must not see Closed issue");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedDraftByBob, isAdmin: false, userTokens: ["Bob"] }), false, "Creator non-admin must not see Closed draft");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: true, userTokens: ["Alice"] }), true, "Admin must see Closed issue");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedDraftByBob, isAdmin: true, userTokens: ["Alice"] }), true, "Admin must see Closed draft");
  assert.equal(issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: false, userTokens: ["Bob"], allowClosedForNonAdmin: true }), true, "Desktop sync override retains Closed issue");
  for (const st of ["Open", "InProgress", "Pending", "InReview"]) {
    assert.equal(issuePermissions.canViewIssueOnWeb({ issue: { ...openIssue, status: st }, isAdmin: false, userTokens: ["Carol"] }), true, `${st} issue stays visible to non-admin`);
  }

  // 2. Team notifications hide Closed issues for non-admin, show for admin
  const notifParams = {
    projects: [{ id: "prj", buildings: [{ id: "bld", buildingCode: "A", buildingName: "Tower A", issues: [closedPublished] }] }],
    userIdentityTokens: ["Bob"],
    readState: { readIds: [] },
  };
  assert.equal(teamNotifications.buildTeamNotifications({ ...notifParams, isProjectAdmin: false }).length, 0);
  assert.equal(teamNotifications.buildTeamNotifications({ ...notifParams, isProjectAdmin: true }).length, 1);

  // 3. Reports hide Closed issues when includeClosed=false, retain when true or omitted
  assert.deepEqual(reportFilter.extractReportFilterOptions([closedPublished, openIssue], { includeClosed: false }).levels, ["ระดับพื้น ชั้น 2"]);
  assert.deepEqual(reportFilter.extractReportFilterOptions([closedPublished, openIssue], { includeClosed: true }).levels.sort(), ["ระดับพื้น ชั้น 2", "ระดับหัวเสา"].sort());
  assert.deepEqual(reportFilter.filterAndSortReportIssues([closedPublished, openIssue], { ...reportFilter.DEFAULT_REPORT_FILTER, includeClosed: false }).map((i) => i.id), [openIssue.id]);
  assert.deepEqual(reportFilter.filterAndSortReportIssues([closedPublished, openIssue], reportFilter.DEFAULT_REPORT_FILTER).map((i) => i.id), [closedPublished.id, openIssue.id]);
  const nonAdminCsv = reportFilter.serializeReportIssuesCsv([closedPublished, openIssue], { includeClosed: false });
  assert.equal(nonAdminCsv.includes("ISSUE-003"), false);
  assert.equal(nonAdminCsv.includes("ISSUE-004"), true);

  // 4. /api/issues excludes Closed issues + recomputes summary for non-admin & Guest, retains for TeamAdmin & SuperAdmin
  let viewerRole = "Member";
  let viewerSuperAdmin = false;
  let guestShareRow = { building_id: projectionScope.buildingId, expires_at_utc: new Date(Date.now() + 60000).toISOString() };
  const snapshotOptionsSeen = [];
  const issuesRoute = loadTsModule("src/app/api/issues/route.ts", {
    "next/server": { NextResponse },
    "@/lib/building-issue-cache": buildingIssueCache,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/cloud-issues-store": {
      ...cloudIssuesStore,
      getBuildingIssueSnapshot: async (_scope, opts) => {
        snapshotOptionsSeen.push(opts);
        const rows = [closedPublished, openIssue].filter((iss) =>
          (!opts.publishedOnly || iss.isPublished !== false) &&
          (!opts.excludeClosed || iss.status !== "Closed")
        );
        return {
          ...projectionScope, revision: 2, watermarkPackageId: "p2", watermarkCreatedAtUtc: "2026-12-10T09:00:00Z",
          issues: [closedPublished, openIssue],
          teamMembers: [], lastSync: null,
          issueSummary: buildingIssueCache.computeBuildingIssueSummary(rows),
          serverTimeUtc: "2026-12-10T09:00:00Z", mediaExpiresAtUtc: "2026-12-10T10:00:00Z",
        };
      },
    },
    "@/lib/server-auth": {
      extractBearerToken: (req) => req.headers.get("authorization")?.replace(/^Bearer\s+/i, "") || "",
      authenticateWebRequest: async () => ({
        ok: true,
        user: { id: "u1", displayName: "Bob", email: "bob@example.com", isSuperAdmin: viewerSuperAdmin, projectRole: viewerRole },
      }),
    },
    "@/lib/supabase": {
      createServiceSupabase: () => ({
        from: () => {
          const q = { select: () => q, eq: () => q, maybeSingle: async () => ({ data: guestShareRow }) };
          return q;
        },
      }),
    },
  });

  const nonAdminRes = await (await issuesRoute.GET(new NextRequest(`https://portal.test/api/issues?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapshotOptionsSeen.at(-1).excludeClosed, true);
  assert.deepEqual(nonAdminRes.issues.map((i) => i.id), [openIssue.id]);
  assert.equal(nonAdminRes.issueSummary.totalIssues, 1);
  assert.equal(nonAdminRes.issueSummary.closedIssues, 0);

  const guestRes = await (await issuesRoute.GET(new NextRequest(`https://portal.test/api/issues?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}&token=guest-tok`))).json();
  assert.equal(snapshotOptionsSeen.at(-1).publishedOnly, true);
  assert.equal(snapshotOptionsSeen.at(-1).excludeClosed, true);
  assert.deepEqual(guestRes.issues.map((i) => i.id), [openIssue.id]);

  viewerRole = "TeamAdmin";
  const teamAdminRes = await (await issuesRoute.GET(new NextRequest(`https://portal.test/api/issues?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapshotOptionsSeen.at(-1).excludeClosed, false);
  assert.deepEqual(teamAdminRes.issues.map((i) => i.id), [closedPublished.id, openIssue.id]);
  assert.equal(teamAdminRes.issueSummary.closedIssues, 1);

  viewerRole = "Member";
  viewerSuperAdmin = true;
  const superAdminRes = await (await issuesRoute.GET(new NextRequest(`https://portal.test/api/issues?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapshotOptionsSeen.at(-1).excludeClosed, false);
  assert.deepEqual(superAdminRes.issues.map((i) => i.id), [closedPublished.id, openIssue.id]);

  // 5. /api/cloud-sync/snapshot: Web non-admin strips Closed; Web admin & Desktop non-admin keep Closed
  let snapRole = "Assignee";
  const snapOptsSeen = [];
  const snapRoute = loadTsModule("src/app/api/cloud-sync/snapshot/route.ts", {
    "next/server": { NextResponse },
    "@/lib/building-issue-cache": buildingIssueCache,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/cloud-issues-store": {
      ...cloudIssuesStore,
      getBuildingIssueSnapshot: async (_scope, opts) => {
        snapOptsSeen.push(opts);
        return {
          ...projectionScope, revision: 2, watermarkPackageId: "p2", watermarkCreatedAtUtc: "2026-12-10T09:00:00Z",
          issues: [closedPublished, openIssue], teamMembers: [], lastSync: null,
          issueSummary: buildingIssueCache.computeBuildingIssueSummary([closedPublished, openIssue]),
          serverTimeUtc: "2026-12-10T09:00:00Z", mediaExpiresAtUtc: "2026-12-10T10:00:00Z",
        };
      },
    },
    "@/lib/cloud-sync-desktop-auth": {
      authorizeDesktopCloudSync: async () => ({
        ok: true, effectiveRole: "Member",
        user: { id: "u-desk", displayName: "Bob", email: "bob@example.com" },
      }),
    },
    "@/lib/server-auth": {
      extractBearerToken: () => "tok",
      authenticateWebRequest: async () => ({
        ok: true,
        user: { id: "u1", displayName: "Bob", email: "bob@example.com", isSuperAdmin: false, projectRole: snapRole },
      }),
    },
  });

  const webNonAdminSnap = await (await snapRoute.GET(new NextRequest(`https://portal.test/api/cloud-sync/snapshot?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}&client=web`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapOptsSeen.at(-1).excludeClosed, true);
  assert.deepEqual(webNonAdminSnap.issues.map((i) => i.id), [openIssue.id]);

  snapRole = "TeamAdmin";
  const webAdminSnap = await (await snapRoute.GET(new NextRequest(`https://portal.test/api/cloud-sync/snapshot?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}&client=web`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapOptsSeen.at(-1).excludeClosed, false);
  assert.deepEqual(webAdminSnap.issues.map((i) => i.id), [closedPublished.id, openIssue.id]);

  const desktopNonAdminSnap = await (await snapRoute.GET(new NextRequest(`https://portal.test/api/cloud-sync/snapshot?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}&client=revit`, {
    headers: { Authorization: "Bearer tok" },
  }))).json();
  assert.equal(snapOptsSeen.at(-1).excludeClosed, false);
  assert.deepEqual(desktopNonAdminSnap.issues.map((i) => i.id), [closedPublished.id, openIssue.id]);

  // 6. /api/issues/media passes viewer scope for non-admin unsigned request and blocks Closed issue media with 404
  const seenViewers = [];
  const mediaRoute = loadTsModule("src/app/api/issues/media/route.ts", {
    "next/server": { NextResponse, after: () => {} },
    "@/lib/cloud-issues-store": {
      ...cloudIssuesStore,
      findIssueMediaScope: async (_scope, issId, _mId, _kind, viewer) => {
        seenViewers.push(viewer);
        if (viewer && !issuePermissions.canViewIssueOnWeb({ issue: closedPublished, isAdmin: viewer.isAdmin, userTokens: viewer.userTokens })) {
          return null;
        }
        return { ...projectionScope, issueId: issId, mediaId: projectionImageId, kind: "image", pkgId: "pkg-1", path: "images/issue/sample.png" };
      },
      resolveIssueMediaBytes: async () => ({ bytes: Uint8Array.of(1), headers: { "Content-Type": "image/png" } }),
    },
    "@/lib/bimsync-parser": bimsyncParser,
    "@/lib/issue-permissions": issuePermissions,
    "@/lib/r2-storage": { verifyIssueMediaToken: () => false },
    "@/lib/server-auth": {
      authenticateWebRequest: async () => ({
        ok: true, user: { id: "u1", displayName: "Bob", email: "bob@example.com", isSuperAdmin: false, projectRole: "Assignee" },
      }),
    },
  });
  const mediaRes = await mediaRoute.GET(new NextRequest(`https://portal.test/api/issues/media?projectId=${projectionScope.projectId}&buildingId=${projectionScope.buildingId}&issueId=${closedPublished.id}&mediaId=${projectionImageId}&kind=image`, {
    headers: { Authorization: "Bearer tok" },
  }));
  assert.equal(mediaRes.status, 404);
  assert.equal(seenViewers.length, 1);
  assert.equal(seenViewers[0].isAdmin, false);

  // 7. UI guards in PortalProvider, BuildingWorkspaceProvider, CompactStatusFilter, ClearanceReportPanel
  const portalSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalProvider.tsx"), "utf8");
  assert.ok(portalSrc.includes("isAdmin: isProjectAdmin,"), "PortalProvider issue visibility must use isProjectAdmin (never Demo bypass on read-only)");
  const bwpSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/BuildingWorkspaceProvider.tsx"), "utf8");
  assert.ok(bwpSrc.includes('prev.includes("Closed")'), "BuildingWorkspaceProvider must clear stale Closed status filter for non-admin");
  const filterSrc = fs.readFileSync(path.join(rootDir, "src/components/ui/CompactStatusFilter.tsx"), "utf8");
  assert.ok(filterSrc.includes("includeClosed"), "CompactStatusFilter must support hiding Closed status for non-admin");
  const reportSrc = fs.readFileSync(path.join(rootDir, "src/components/ClearanceReportPanel.tsx"), "utf8");
  assert.ok(reportSrc.includes("includeClosed"), "ClearanceReportPanel must hide Closed status chips and KPI card for non-admin");
});

test("Phase 3 R07: safe IFC model deletion verifies HTTP status and rolls back / preserves grid metadata on failure", async () => {
  const cloudModelDelete = loadTsModule("src/lib/cloud-model-delete.ts", { "./types": {} });

  // 1. Local-only model skips Cloud DELETE call
  let calls = 0;
  const localOutcome = await cloudModelDelete.deleteCloudModelEntry(
    { id: "m-local", name: "local.ifc" },
    {
      projectId: "proj-1",
      buildingId: "bld-1",
      fetcher: async () => {
        calls++;
        throw new Error("Should not fetch");
      },
    }
  );
  assert.equal(localOutcome.ok, true);
  assert.equal(calls, 0);

  // 2. HTTP 404 is treated as idempotently deleted
  const missingOutcome = await cloudModelDelete.deleteCloudModelEntry(
    { id: "m-404", cloudId: "cm-404", name: "missing.ifc" },
    {
      projectId: "proj-1",
      buildingId: "bld-1",
      fetcher: async () => ({ ok: false, status: 404, json: async () => ({ ok: false, error: "Not found" }) }),
    }
  );
  assert.equal(missingOutcome.ok, true);
  assert.equal(missingOutcome.alreadyMissing, true);

  // 3. HTTP 502 / 403 / ok:false / network throw return ok:false with message
  const err502 = await cloudModelDelete.deleteCloudModelEntry(
    { id: "m-502", r2Key: "models/a.ifc", name: "arch.ifc" },
    {
      projectId: "proj-1",
      buildingId: "bld-1",
      fetcher: async () => ({ ok: false, status: 502, json: async () => ({ ok: false, error: "R2 unavailable" }) }),
    }
  );
  assert.equal(err502.ok, false);
  assert.match(err502.error, /R2 unavailable/);

  const netErr = await cloudModelDelete.deleteCloudModelEntry(
    { id: "m-net", cloudId: "cm-net", name: "mep.ifc" },
    {
      projectId: "proj-1",
      buildingId: "bld-1",
      fetcher: async () => {
        throw new Error("ECONNRESET");
      },
    }
  );
  assert.equal(netErr.ok, false);
  assert.match(netErr.error, /ECONNRESET/);

  // 4. Batch partial failure removes only succeeded model & preserves grid/storey metadata
  const models = [
    { id: "m1", cloudId: "cm1", name: "arch.ifc", discipline: "ARC", versionTag: "v1", fileHash: "h1", sizeBytes: 10, visible: true, elementCount: 1, sourceKind: "ifc" },
    { id: "m2", cloudId: "cm2", name: "str.ifc", discipline: "STR", versionTag: "v1", fileHash: "h2", sizeBytes: 10, visible: true, elementCount: 1, sourceKind: "ifc" },
  ];
  const buildingSnap = {
    federatedModels: models,
    ifcGridAxes: [{ name: "A", axis: "X", startM: [0, 0, 0], endM: [10, 0, 0] }],
    ifcStoreys: [{ name: "Level 1", elevationMeters: 0 }],
    ifcBoundsMeters: { minX: 0, minY: 0, minZ: 0, maxX: 10, maxY: 10, maxZ: 5 },
    ifcMeshCount: 42,
    ifcUnitLabel: "m",
  };

  const partialBatch = await cloudModelDelete.deleteCloudModelBatch(models, {
    projectId: "proj-1",
    buildingId: "bld-1",
    fetcher: async (url) => {
      if (url.includes("cm1")) {
        return { ok: true, status: 200, json: async () => ({ ok: true }) };
      }
      return { ok: false, status: 502, json: async () => ({ ok: false, error: "Supabase timeout" }) };
    },
  });
  assert.equal(partialBatch.allSucceeded, false);
  assert.equal(partialBatch.failed.length, 1);
  const afterPartial = cloudModelDelete.applyBatchModelRemovalResult(buildingSnap, partialBatch);
  assert.deepEqual(afterPartial.federatedModels.map((m) => m.id), ["m2"]);
  assert.equal(afterPartial.ifcGridAxes.length, 1);
  assert.equal(afterPartial.ifcStoreys.length, 1);
  assert.equal(afterPartial.ifcMeshCount, 42);

  // 5. Full batch success removes all models AND clears IFC metadata
  const fullBatch = await cloudModelDelete.deleteCloudModelBatch(models, {
    projectId: "proj-1",
    buildingId: "bld-1",
    fetcher: async () => ({ ok: true, status: 200, json: async () => ({ ok: true }) }),
  });
  assert.equal(fullBatch.allSucceeded, true);
  const afterFull = cloudModelDelete.applyBatchModelRemovalResult(buildingSnap, fullBatch);
  assert.equal(afterFull.federatedModels.length, 0);
  assert.equal(afterFull.ifcGridAxes.length, 0);
  assert.equal(afterFull.ifcStoreys.length, 0);
  assert.equal(afterFull.ifcMeshCount, 0);
  assert.equal(afterFull.ifcBoundsMeters, undefined);

  // 6. Source checks for R07 integration
  const bwpSrc = fs.readFileSync(path.join(rootDir, "src/components/workspace/BuildingWorkspaceProvider.tsx"), "utf8");
  assert.ok(bwpSrc.includes("deleteCloudModelEntry") && bwpSrc.includes("deleteCloudModelBatch"));
  const wizardSrc = fs.readFileSync(path.join(rootDir, "src/components/GuidedSetupWizard.tsx"), "utf8");
  assert.ok(wizardSrc.includes("await onRemoveIfcModels()"));
  const vpSrc = fs.readFileSync(path.join(rootDir, "src/components/TrackAViewport.tsx"), "utf8");
  assert.ok(vpSrc.includes("const removed = await onRemoveModel(mdl);"));
});

test("Phase 3 R08: durable IndexedDB outbox persists, coalesces concurrently, guards timestamp races, and reconciles on reload", async () => {
  const outbox = loadTsModule("src/lib/web-pending-outbox.ts", { "./local-db": localDb, "./types": {} });
  const mem = localDb.createMemoryKvAdapter();

  const makeIssue = (id, updatedAtUtc, timelineIds = []) => ({
    id,
    displayId: id,
    title: `Title ${id}`,
    description: "",
    status: "Open",
    priority: "High",
    discipline: "MEP",
    assignee: "Bob",
    dueDate: "2026-12-31",
    level: "L1",
    location: "",
    xMeters: 0,
    yMeters: 0,
    zMeters: 0,
    floorId: "",
    roomId: "",
    pin2dXPct: 0,
    pin2dYPct: 0,
    createdBy: "Alice",
    createdAtUtc: "2026-12-10T00:00:00Z",
    updatedAtUtc,
    images: [],
    comments: [],
    timeline: timelineIds.map((tlId) => ({
      id: tlId,
      kind: "StatusChanged",
      actor: "Alice",
      occurredAtUtc: updatedAtUtc,
      summary: "Changed",
    })),
    customFieldValues: {},
  });

  // 1. Save + load round-trip and concurrent multi-issue write serialization
  await Promise.all([
    outbox.savePendingOutboxEdit({
      schemaVersion: outbox.WEB_PENDING_OUTBOX_SCHEMA_VERSION,
      userId: "User-A",
      projectId: "proj-1",
      buildingId: "bld-1",
      issueId: "iss-1",
      issue: makeIssue("iss-1", "2026-12-13T10:00:00Z", ["tl-1"]),
      summary: "Edit 1",
      queuedAtUtc: "2026-12-13T10:00:00Z",
      updatedAtUtc: "2026-12-13T10:00:00Z",
      attempts: 0,
    }, mem),
    outbox.savePendingOutboxEdit({
      schemaVersion: outbox.WEB_PENDING_OUTBOX_SCHEMA_VERSION,
      userId: "User-A",
      projectId: "proj-1",
      buildingId: "bld-1",
      issueId: "iss-2",
      issue: makeIssue("iss-2", "2026-12-13T10:00:01Z", ["tl-2"]),
      summary: "Edit 2",
      queuedAtUtc: "2026-12-13T10:00:01Z",
      updatedAtUtc: "2026-12-13T10:00:01Z",
      attempts: 0,
    }, mem),
  ]);

  // Coalesce update to iss-1 preserves original queuedAtUtc
  await outbox.savePendingOutboxEdit({
    schemaVersion: outbox.WEB_PENDING_OUTBOX_SCHEMA_VERSION,
    userId: "User-A",
    projectId: "proj-1",
    buildingId: "bld-1",
    issueId: "iss-1",
    issue: makeIssue("iss-1", "2026-12-13T10:00:05Z", ["tl-1", "tl-1b"]),
    summary: "Edit 1 newer",
    queuedAtUtc: "2026-12-13T10:00:05Z",
    updatedAtUtc: "2026-12-13T10:00:05Z",
    attempts: 0,
  }, mem);

  const loadedUserA = await outbox.loadPendingOutboxForBuilding("user-a", "bld-1", mem);
  assert.equal(loadedUserA.length, 2);
  const iss1Entry = loadedUserA.find((e) => e.issueId === "iss-1");
  assert.equal(iss1Entry.queuedAtUtc, "2026-12-13T10:00:00Z");
  assert.equal(iss1Entry.updatedAtUtc, "2026-12-13T10:00:05Z");

  // User-scoped isolation: User-B sees none of User-A's edits
  const loadedUserB = await outbox.loadPendingOutboxForBuilding("user-b", "bld-1", mem);
  assert.equal(loadedUserB.length, 0);

  // loadAllPendingOutboxForUser returns entries across user index
  const allUserA = await outbox.loadAllPendingOutboxForUser("User-A", mem);
  assert.equal(allUserA.length, 2);

  // 2. markPendingOutboxError increments attempts and sets lastError
  await outbox.markPendingOutboxError("User-A", "bld-1", ["iss-1"], "503 Service Unavailable", mem);
  const afterErr = await outbox.loadPendingOutboxForBuilding("User-A", "bld-1", mem);
  const iss1Err = afterErr.find((e) => e.issueId === "iss-1");
  assert.equal(iss1Err.attempts, 1);
  assert.equal(iss1Err.lastError, "503 Service Unavailable");

  // 3. removePendingOutboxEdits guards against racing newer edit timestamp
  await outbox.removePendingOutboxEdits(
    "User-A",
    "bld-1",
    ["iss-1", "iss-2"],
    {
      expectedUpdatedAtUtcByIssueId: {
        "iss-1": "2026-12-13T10:00:00Z", // stale -> must NOT delete iss-1 (at 10:00:05Z)
        "iss-2": "2026-12-13T10:00:01Z", // matches -> deleted
      },
    },
    mem
  );
  const afterRemove = await outbox.loadPendingOutboxForBuilding("User-A", "bld-1", mem);
  assert.deepEqual(afterRemove.map((e) => e.issueId), ["iss-1"]);

  // 4. filterRecoverableOutboxEntries skips deleted tombstones & committed edits, keeps newer local edits
  const tombstones = new Set(["iss-del"]);
  const filtered = outbox.filterRecoverableOutboxEntries(
    [
      { ...iss1Err, issueId: "iss-del", issue: makeIssue("iss-del", "2026-12-13T10:00:05Z") },
      { ...iss1Err, issueId: "iss-committed", issue: makeIssue("iss-committed", "2026-12-13T10:00:00Z", ["tl-c1"]) },
      iss1Err,
    ],
    {
      deletedIssueIds: tombstones,
      serverIssues: [
        makeIssue("iss-committed", "2026-12-13T10:01:00Z", ["tl-c1"]),
        makeIssue("iss-1", "2026-12-13T09:59:00Z", ["tl-1"]),
      ],
    }
  );
  assert.deepEqual(filtered.staleIds.sort(), ["iss-committed", "iss-del"]);
  assert.deepEqual(filtered.toReplay.map((e) => e.issueId), ["iss-1"]);

  // 5. Transient vs permanent HTTP status classification
  assert.equal(outbox.isTransientPushError(undefined, true), true);
  assert.equal(outbox.isTransientPushError(0, false), true);
  assert.equal(outbox.isTransientPushError(401, false), true);
  assert.equal(outbox.isTransientPushError(408, false), true);
  assert.equal(outbox.isTransientPushError(429, false), true);
  assert.equal(outbox.isTransientPushError(503, false), true);
  assert.equal(outbox.isTransientPushError(400, false), false);
  assert.equal(outbox.isTransientPushError(403, false), false);
  assert.equal(outbox.isTransientPushError(404, false), false);

  // 6. UI & lifecycle wiring checks
  const portalSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalProvider.tsx"), "utf8");
  assert.ok(portalSrc.includes("beforeunload") && portalSrc.includes("pendingOutboxCount"));
  const topbarSrc = fs.readFileSync(path.join(rootDir, "src/components/portal/PortalTopbar.tsx"), "utf8");
  assert.ok(topbarSrc.includes("retryPendingOutboxNow") && topbarSrc.includes("pendingOutboxCount"));
});
