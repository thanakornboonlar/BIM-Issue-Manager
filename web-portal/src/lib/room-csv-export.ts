import RoomCore from "./room-core";
import type { FloorScaleData, RoomModel } from "./types";

function getRoomTopLeft(room: RoomModel): { y: number; x: number } {
  const polys = RoomCore.parts(room);
  const b = RoomCore.bounds(polys);
  return { y: b.y, x: b.x };
}

export function sortRoomsTopToBottom(rooms: RoomModel[]): RoomModel[] {
  return [...rooms].sort((a, b) => {
    const ba = getRoomTopLeft(a);
    const bb = getRoomTopLeft(b);
    if (Math.abs(ba.y - bb.y) > 0.5) return ba.y - bb.y;
    return ba.x - bb.x;
  });
}

export function sortRoomsByZone(rooms: RoomModel[]): RoomModel[] {
  return [...rooms].sort((a, b) => {
    const za = (a.zone || "ZZZ").toUpperCase();
    const zb = (b.zone || "ZZZ").toUpperCase();
    if (za !== zb) return za.localeCompare(zb);
    const ba = getRoomTopLeft(a);
    const bb = getRoomTopLeft(b);
    if (Math.abs(ba.y - bb.y) > 0.5) return ba.y - bb.y;
    return ba.x - bb.x;
  });
}

function escapeCsvCell(value: unknown): string {
  const str = String(value ?? "");
  if (/[",\r\n]/.test(str)) {
    return `"${str.replace(/"/g, '""')}"`;
  }
  return str;
}

export function buildRoomsCsv(
  rows: Array<{
    projectCode: string;
    buildingCode: string;
    floorName: string;
    room: RoomModel;
    scale?: FloorScaleData;
  }>
): string {
  const header = [
    "Project",
    "Building",
    "Floor",
    "Zone",
    "Code",
    "RoomName",
    "AreaSqm",
    "GridLine",
    "Phase",
    "Status",
    "ChecklistSummary",
  ];
  const lines = [header.join(",")];

  for (const row of rows) {
    const r = row.room;
    let areaText = r.areaSqm != null ? String(r.areaSqm) : "";
    if (!areaText && row.scale) {
      try {
        areaText = RoomCore.areaCell(r, row.scale);
      } catch {
        // ignore invalid geometry
      }
    }
    const sanitizedItems = (r.checkItems ?? []).map((c) => ({
      ...c,
      note: c.note ?? "",
      evidence: c.evidence ?? "",
    }));
    const normalizedRoom = { ...r, checkItems: sanitizedItems };
    const statusText = RoomCore.status(normalizedRoom);
    const checklistText = RoomCore.summary(normalizedRoom);

    lines.push(
      [
        escapeCsvCell(row.projectCode),
        escapeCsvCell(row.buildingCode),
        escapeCsvCell(row.floorName),
        escapeCsvCell(r.zone),
        escapeCsvCell(r.code),
        escapeCsvCell(r.roomName),
        escapeCsvCell(areaText),
        escapeCsvCell(r.gridLine ?? ""),
        escapeCsvCell(r.phase ?? ""),
        escapeCsvCell(statusText),
        escapeCsvCell(checklistText),
      ].join(",")
    );
  }

  return "\uFEFF" + lines.join("\r\n");
}
