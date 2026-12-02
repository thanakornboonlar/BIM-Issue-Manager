import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import JSZip from "jszip";
import { XMLParser } from "fast-xml-parser";
import ts from "typescript";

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

const spatialLink = loadTsModule("src/lib/spatial-link.ts", { "./types": {}, "./room-core": RoomCore });
const bimsyncParser = loadTsModule("src/lib/bimsync-parser.ts", {
  "./spatial-link": spatialLink,
  "./types": {},
});
const coord3d = loadTsModule("src/lib/coord-3d.ts", { "./types": {} });
const bimsyncExporter = loadTsModule("src/lib/bimsync-exporter.ts", { "./types": {} });
const gasImport = loadTsModule("src/lib/gas-import.ts", { "./room-core": RoomCore, "./types": {} });
const authRbac = loadTsModule("src/lib/auth-rbac.ts");
const viewCubeMath = loadTsModule("src/lib/viewcube-math.ts");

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

  // Last-SuperAdmin lockout guard
  assert.equal(authRbac.canRemoveSuperAdmin(["thanakorn.bim@gmail.com"], "thanakorn.bim@gmail.com").allowed, false);
  assert.equal(
    authRbac.canRemoveSuperAdmin(["thanakorn.bim@gmail.com", "director@company.co.th"], "director@company.co.th").allowed,
    true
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
  for (const em of [...expectedBuiltins, "extra@company.co.th", "db@company.co.th"]) {
    assert.ok(mergedSupers.includes(em), `Missing merged Super Admin: ${em}`);
  }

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



