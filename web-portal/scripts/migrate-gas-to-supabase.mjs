#!/usr/bin/env node
/**
 * Stage 1 Migration Helper: Imports exported GAS BIM-Room-Clash-Planner sheets
 * (Projects, Buildings, Floors, Rooms_Schedule), validates concave polygons using
 * room-core.js, prints canonical SHA-256 hashes, and optionally upserts into Supabase.
 *
 * Usage:
 *   node scripts/migrate-gas-to-supabase.mjs ./gas-export.json
 */
import fs from "node:fs";
import crypto from "node:crypto";
import path from "node:path";
import { createRequire } from "node:module";
import { createClient } from "@supabase/supabase-js";

const require = createRequire(import.meta.url);
const RoomCore = require(path.resolve(process.cwd(), "src/lib/room-core.js"));

function canonicalHash(value) {
  const sortDeep = (v) => {
    if (Array.isArray(v)) return v.map(sortDeep);
    if (v && typeof v === "object") {
      return Object.keys(v)
        .sort()
        .reduce((acc, k) => {
          acc[k] = sortDeep(v[k]);
          return acc;
        }, {});
    }
    return v;
  };
  return crypto.createHash("sha256").update(JSON.stringify(sortDeep(value))).digest("hex");
}

function parseJsonSafe(raw, fallback) {
  if (raw == null || raw === "") return fallback;
  if (typeof raw === "object") return raw;
  return JSON.parse(String(raw));
}

async function main() {
  const inputPath = process.argv[2] || process.env.GAS_EXPORT_JSON_PATH;
  if (!inputPath || !fs.existsSync(inputPath)) {
    console.error("Usage: node scripts/migrate-gas-to-supabase.mjs <gas-export.json>");
    process.exit(1);
  }

  const raw = JSON.parse(fs.readFileSync(inputPath, "utf8"));
  const projects = raw.Projects || raw.projects || [];
  const buildings = raw.Buildings || raw.buildings || [];
  const floors = raw.Floors || raw.floors || [];
  const rooms = raw.Rooms_Schedule || raw.rooms || [];

  const validatedRooms = rooms.map((row) => {
    const rawPolys = parseJsonSafe(row.PolygonsJSON, []);
    const validatedPolys = RoomCore.polygons(rawPolys);
    const checkItems = parseJsonSafe(row.CheckItemsJSON, []);
    const review = parseJsonSafe(row.ReviewJSON, { status: "unreviewed" });
    return {
      legacy_sheet_id: String(row.RoomID),
      legacy_project_id: String(row.ProjectID),
      legacy_building_id: String(row.BuildingID),
      legacy_floor_id: String(row.FloorID),
      code: String(row.Code || ""),
      room_name: String(row.RoomName || ""),
      color: String(row.Color || "#0F6CBD"),
      x_pct: Number(row.X || 0),
      y_pct: Number(row.Y || 0),
      w_pct: Number(row.W || 0),
      h_pct: Number(row.H || 0),
      grid_line: String(row.GridLine || ""),
      phase: String(row.Phase || ""),
      zone: String(row.Zone || ""),
      manual_status: String(row.Status || "Pending"),
      checklist_notes: String(row.Checklist || ""),
      polygons_json: validatedPolys,
      check_items_json: checkItems,
      review_json: review,
      schedule_json: parseJsonSafe(row.ScheduleJSON, {}),
      area_json: parseJsonSafe(row.AreaJSON, {}),
    };
  });

  const digest = canonicalHash({ projects, buildings, floors, rooms: validatedRooms });
  console.log(`Validated ${projects.length} projects, ${buildings.length} buildings, ${floors.length} floors, ${validatedRooms.length} rooms.`);
  console.log(`Canonical SHA-256: ${digest}`);

  const url = process.env.NEXT_PUBLIC_SUPABASE_URL;
  const serviceKey = process.env.SUPABASE_SERVICE_ROLE_KEY;
  if (!url || !serviceKey || url.includes("YOUR_PROJECT")) {
    console.log("DRY RUN complete (set NEXT_PUBLIC_SUPABASE_URL and SUPABASE_SERVICE_ROLE_KEY to write to Supabase).");
    return;
  }

  const supabase = createClient(url, serviceKey, { auth: { persistSession: false } });
  const { error: pErr } = await supabase.from("projects").upsert(
    projects.map((p) => ({
      legacy_sheet_id: String(p.ProjectID),
      project_code: String(p.ProjectCode || "PRJ"),
      project_name: String(p.ProjectName || "Project"),
      client: String(p.Client || ""),
      status: String(p.Status || "Active"),
      legacy_drive_id: String(p.DriveFolderId || ""),
      revision: Number(p.Revision || 1),
      updated_by: String(p.UpdatedBy || ""),
    })),
    { onConflict: "legacy_sheet_id" }
  );
  if (pErr) throw pErr;
  console.log("Projects synced cleanly. Extend building/floor/room ID lookup mapping as needed.");
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
