import JSZip from "jszip";
import { DEFAULT_ORIGIN_OFFSET, threeToBimMeters } from "./coord-3d";
import { clearOldFragVersions, computeSha256Hex, getCachedFrag, putCachedFrag } from "./frag-cache";
import { extractIfcGridsAndStoreys } from "./ifc-grid-plan";
import type {
  FederatedModelEntry,
  IfcBoundsMeters,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
} from "./types";

export interface IfcPreflightResult {
  model: FederatedModelEntry;
  elementIndex: IfcElementIndexEntry[];
  meshCount: number;
  unitScale: number;
  unitLabel: string;
  boundsMeters: IfcBoundsMeters | null;
  anchorThree: { x: number; y: number; z: number };
  gridAxes: IfcGridAxisLine[];
  storeys: IfcStoreyInfo[];
}

function inferDiscipline(ifcTypeName: string): string {
  const t = ifcTypeName.toUpperCase();
  if (/BEAM|COLUMN|FOOTING|PILE|SLAB|STRUCTURAL/.test(t)) return "ST";
  if (/DUCT|AIRTERMINAL|DAMPER|FAN/.test(t)) return "HVAC";
  if (/FIRESUPPRESSION|SPRINKLER/.test(t)) return "FP";
  if (/PIPE|VALVE|PUMP|PLUMBING|SANITARY|FLOW/.test(t)) return "MEP";
  return "AR";
}

function formatUnitLabel(unitScale: number): string {
  if (Math.abs(unitScale - 0.001) < 1e-6) return "MILLIMETRE → m (×0.001)";
  if (Math.abs(unitScale - 0.01) < 1e-6) return "CENTIMETRE → m (×0.01)";
  if (Math.abs(unitScale - 0.1) < 1e-6) return "DECIMETRE → m (×0.1)";
  return "METRE (×1)";
}

/**
 * Inspects an uploaded `.ifc` / `.bimfrag` file with web-ifc in the browser,
 * extracts mesh counts, units, Float64 bounds, IfcGrid axes, and IfcBuildingStorey elevations,
 * and caches the validated payload into IndexedDB (`bim-frag-cache`).
 */
export async function analyzeAndCacheIfcFile(
  file: File,
  existingModelCount = 0
): Promise<IfcPreflightResult> {
  const rawBuf = await file.arrayBuffer();
  const fileHash = await computeSha256Hex(rawBuf);
  const modelId = `mdl-${fileHash.slice(0, 10)}`;

  let ifcBytes = rawBuf;
  let sourceKind: "ifc" | "bimfrag" = "ifc";
  const lowerName = file.name.toLowerCase();

  if (lowerName.endsWith(".bimfrag") || lowerName.endsWith(".zip")) {
    sourceKind = "bimfrag";
    const zip = await JSZip.loadAsync(rawBuf);
    const ifcEntry = Object.values(zip.files).find((f) => !f.dir && f.name.toLowerCase().endsWith(".ifc"));
    if (!ifcEntry) {
      throw new Error(".bimfrag archive is missing embedded .ifc geometry.");
    }
    ifcBytes = await ifcEntry.async("arraybuffer");
  } else {
    const cached = await getCachedFrag(fileHash);
    if (cached?.ifcBytes) {
      ifcBytes = cached.ifcBytes;
    }
  }

  const WebIFC = await import("web-ifc");
  const ifcApi = new WebIFC.IfcAPI();
  ifcApi.SetWasmPath("/wasm/", true);
  await ifcApi.Init(undefined, true);

  const modelHandle = ifcApi.OpenModel(new Uint8Array(ifcBytes), {
    COORDINATE_TO_ORIGIN: false,
  });

  const elementIndex: IfcElementIndexEntry[] = [];
  const seenExpressIds = new Set<number>();
  const meshBoxes: Array<{
    minX: number;
    maxX: number;
    minY: number;
    maxY: number;
    minZ: number;
    maxZ: number;
    cx: number;
    cy: number;
    cz: number;
  }> = [];

  let meshCount = 0;
  let gridAxes: IfcGridAxisLine[] = [];
  let storeys: IfcStoreyInfo[] = [];
  let unitScale = 1;

  try {
    ifcApi.StreamAllMeshes(
      modelHandle,
      (flatMesh) => {
        const expId = flatMesh.expressID;
        let ifcTypeName = "IfcProduct";
        let revitTag = "";
        let globalId = "";
        let elemName = "";

        if (!seenExpressIds.has(expId)) {
          seenExpressIds.add(expId);
          try {
            const line = ifcApi.GetLine(modelHandle, expId, false) as Record<string, unknown> | undefined;
            if (line) {
              const typeCode = Number(line.type);
              if (Number.isFinite(typeCode)) {
                try {
                  const resolved = ifcApi.GetNameFromTypeCode(typeCode);
                  if (resolved) ifcTypeName = resolved;
                } catch {
                  ifcTypeName = String(typeCode);
                }
              }
              const tagObj = line.Tag as { value?: unknown } | undefined;
              const gidObj = line.GlobalId as { value?: unknown } | undefined;
              const nameObj = line.Name as { value?: unknown } | undefined;
              if (tagObj?.value != null) revitTag = String(tagObj.value);
              if (gidObj?.value != null) globalId = String(gidObj.value);
              if (nameObj?.value != null) elemName = String(nameObj.value);
            }
          } catch {
            // ignore optional metadata error
          }

          elementIndex.push({
            expressId: expId,
            revitElementId: revitTag || undefined,
            globalId: globalId || undefined,
            ifcType: ifcTypeName,
            name: elemName || undefined,
            discipline: inferDiscipline(ifcTypeName),
            modelId,
          });
        }

        const count = flatMesh.geometries.size();
        for (let i = 0; i < count; i++) {
          const placed = flatMesh.geometries.get(i);
          const geom = ifcApi.GetGeometry(modelHandle, placed.geometryExpressID);
          try {
            const verts = ifcApi.GetVertexArray(geom.GetVertexData(), geom.GetVertexDataSize());
            const indices = ifcApi.GetIndexArray(geom.GetIndexData(), geom.GetIndexDataSize());
            const numVerts = Math.floor(verts.length / 6);
            if (numVerts === 0 || indices.length === 0) continue;

            meshCount++;
            const m = placed.flatTransformation;
            let bMinX = Infinity, bMinY = Infinity, bMinZ = Infinity;
            let bMaxX = -Infinity, bMaxY = -Infinity, bMaxZ = -Infinity;

            // Sample bounding corners from all vertices in Float64
            let lMinX = Infinity, lMinY = Infinity, lMinZ = Infinity;
            let lMaxX = -Infinity, lMaxY = -Infinity, lMaxZ = -Infinity;
            for (let v = 0; v < numVerts; v++) {
              const vx = verts[v * 6];
              const vy = verts[v * 6 + 1];
              const vz = verts[v * 6 + 2];
              if (vx < lMinX) lMinX = vx;
              if (vx > lMaxX) lMaxX = vx;
              if (vy < lMinY) lMinY = vy;
              if (vy > lMaxY) lMaxY = vy;
              if (vz < lMinZ) lMinZ = vz;
              if (vz > lMaxZ) lMaxZ = vz;
            }
            const corners = [
              [lMinX, lMinY, lMinZ],
              [lMaxX, lMinY, lMinZ],
              [lMinX, lMaxY, lMinZ],
              [lMaxX, lMaxY, lMinZ],
              [lMinX, lMinY, lMaxZ],
              [lMaxX, lMinY, lMaxZ],
              [lMinX, lMaxY, lMaxZ],
              [lMaxX, lMaxY, lMaxZ],
            ];
            for (const [cx, cy, cz] of corners) {
              const wx = m[0] * cx + m[4] * cy + m[8] * cz + m[12];
              const wy = m[1] * cx + m[5] * cy + m[9] * cz + m[13];
              const wz = m[2] * cx + m[6] * cy + m[10] * cz + m[14];
              if (wx < bMinX) bMinX = wx;
              if (wx > bMaxX) bMaxX = wx;
              if (wy < bMinY) bMinY = wy;
              if (wy > bMaxY) bMaxY = wy;
              if (wz < bMinZ) bMinZ = wz;
              if (wz > bMaxZ) bMaxZ = wz;
            }
            if (Number.isFinite(bMinX)) {
              meshBoxes.push({
                minX: bMinX,
                maxX: bMaxX,
                minY: bMinY,
                maxY: bMaxY,
                minZ: bMinZ,
                maxZ: bMaxZ,
                cx: (bMinX + bMaxX) * 0.5,
                cy: (bMinY + bMaxY) * 0.5,
                cz: (bMinZ + bMaxZ) * 0.5,
              });
            }
          } finally {
            if (typeof (geom as { delete?: () => void }).delete === "function") {
              (geom as { delete: () => void }).delete();
            }
          }
        }
        const fmAny = flatMesh as { delete?: () => void; geometries?: { delete?: () => void } };
        if (typeof fmAny.geometries?.delete === "function") fmAny.geometries.delete();
        if (typeof fmAny.delete === "function") fmAny.delete();
      },
      true
    );

    const meta = extractIfcGridsAndStoreys(ifcApi, modelHandle, {
      IFCGRID: WebIFC.IFCGRID,
      IFCBUILDINGSTOREY: WebIFC.IFCBUILDINGSTOREY,
      IFCSIUNIT: WebIFC.IFCSIUNIT,
    });
    gridAxes = meta.gridAxes;
    storeys = meta.storeys;
    unitScale = meta.unitScale;
  } finally {
    try {
      ifcApi.CloseModel(modelHandle);
    } catch {
      // ignore close error
    }
    try {
      ifcApi.Dispose();
    } catch {
      // ignore dispose error
    }
  }

  let anchorThree = { x: 0, y: 0, z: 0 };
  let boundsMeters: IfcBoundsMeters | null = null;

  if (meshBoxes.length > 0) {
    const xs = meshBoxes.map((b) => b.cx).sort((a, b) => a - b);
    const ys = meshBoxes.map((b) => b.cy).sort((a, b) => a - b);
    const zs = meshBoxes.map((b) => b.cz).sort((a, b) => a - b);
    const mid = Math.floor(meshBoxes.length / 2);
    const medX = xs[mid];
    const medY = ys[mid];
    const medZ = zs[mid];

    anchorThree = {
      x: Number(medX.toFixed(3)),
      y: Number(medY.toFixed(3)),
      z: Number(medZ.toFixed(3)),
    };

    const dists = meshBoxes
      .map((b) => Math.hypot(b.cx - medX, b.cy - medY, b.cz - medZ))
      .sort((a, b) => a - b);
    const cutoff = Math.max(500, dists[mid] * 20);

    let tMinX = Infinity, tMaxX = -Infinity;
    let tMinY = Infinity, tMaxY = -Infinity;
    let tMinZ = Infinity, tMaxZ = -Infinity;
    for (const b of meshBoxes) {
      if (meshBoxes.length <= 3 || Math.hypot(b.cx - medX, b.cy - medY, b.cz - medZ) <= cutoff) {
        if (b.minX < tMinX) tMinX = b.minX;
        if (b.maxX > tMaxX) tMaxX = b.maxX;
        if (b.minY < tMinY) tMinY = b.minY;
        if (b.maxY > tMaxY) tMaxY = b.maxY;
        if (b.minZ < tMinZ) tMinZ = b.minZ;
        if (b.maxZ > tMaxZ) tMaxZ = b.maxZ;
      }
    }
    if (Number.isFinite(tMinX)) {
      const pMin = threeToBimMeters({ x: tMinX, y: tMinY, z: tMaxZ }, DEFAULT_ORIGIN_OFFSET);
      const pMax = threeToBimMeters({ x: tMaxX, y: tMaxY, z: tMinZ }, DEFAULT_ORIGIN_OFFSET);
      boundsMeters = {
        minX: Number(Math.min(pMin.x, pMax.x).toFixed(3)),
        maxX: Number(Math.max(pMin.x, pMax.x).toFixed(3)),
        minY: Number(Math.min(pMin.y, pMax.y).toFixed(3)),
        maxY: Number(Math.max(pMin.y, pMax.y).toFixed(3)),
        minZ: Number(Math.min(pMin.z, pMax.z).toFixed(3)),
        maxZ: Number(Math.max(pMin.z, pMax.z).toFixed(3)),
      };
    }
  }

  if (meshCount > 0) {
    await putCachedFrag({
      fileHash,
      modelKey: file.name,
      name: file.name,
      discipline: "FEDERATED",
      versionTag: `V${existingModelCount + 1}`,
      sizeBytes: ifcBytes.byteLength,
      sourceKind,
      ifcBytes,
      elementIndex,
      cachedAtUtc: new Date().toISOString(),
    });
    await clearOldFragVersions(file.name, fileHash);
  }

  return {
    model: {
      id: modelId,
      name: file.name,
      discipline: "FEDERATED",
      versionTag: `V${existingModelCount + 1}`,
      fileHash,
      sizeBytes: ifcBytes.byteLength,
      visible: true,
      elementCount: elementIndex.length,
      sourceKind,
    },
    elementIndex,
    meshCount,
    unitScale,
    unitLabel: formatUnitLabel(unitScale),
    boundsMeters,
    anchorThree,
    gridAxes,
    storeys,
  };
}
