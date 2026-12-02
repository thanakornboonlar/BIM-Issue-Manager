import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import JSZip from "jszip";
import { XMLParser } from "fast-xml-parser";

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
