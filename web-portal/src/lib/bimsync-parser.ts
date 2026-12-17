import JSZip from "jszip";
import { ensureGuid, isCanonicalGuid } from "./bimsync-exporter";
import { normalizeClashAutoAssignRules, webSourceReference } from "./clash-dedup";
import { XMLParser, XMLValidator } from "fast-xml-parser";
import { autoMatchIssueToRoom } from "./spatial-link";
import type {
  BimCustomFieldDefinition,
  BimIssueModel,
  DeletedSourceTombstone,
  IssueSourceType,
  FloorModel,
  ImageRole,
  IssueAttachmentEntry,
  IssueCameraPose,
  IssueElementRef,
  IssueImageEntry,
  IssuePriority,
  IssueStatus,
  IssueTimelineEntry,
  RoomModel,
  SyncImportSummary,
  TeamMemberModel,
} from "./types";

export const MAX_BIMSYNC_ARCHIVE_BYTES = 64 * 1024 * 1024;
const MAX_INLINE_ATTACHMENT_BYTES = 10 * 1024 * 1024;
const MAX_ZIP_ENTRIES = 10_000;
const MAX_TOTAL_UNCOMPRESSED_BYTES = 160 * 1024 * 1024;
const MAX_MANIFEST_XML_BYTES = 24 * 1024 * 1024;
const MAX_TEAM_DIRECTORY_BYTES = 2 * 1024 * 1024;
const MAX_SINGLE_IMAGE_BYTES = 25 * 1024 * 1024;
const MAX_SINGLE_MEDIA_EXTRACT_BYTES = 50 * 1024 * 1024;

interface UncompressedBudget {
  totalBytes: number;
  maxTotalBytes: number;
}

interface DestroyableReadableStream {
  on(event: "data", listener: (chunk: Uint8Array) => void): this;
  on(event: "end", listener: () => void): this;
  on(event: "error", listener: (err: Error) => void): this;
  destroy?: () => void;
}

function decodeUtf8Text(bytes: Uint8Array): string {
  return new TextDecoder("utf-8").decode(bytes).replace(/^\uFEFF/, "");
}

async function readZipEntryBytesBounded(
  entry: JSZip.JSZipObject,
  maxBytes: number,
  budget?: UncompressedBudget
): Promise<Uint8Array> {
  const declared = (entry as unknown as { _data?: { uncompressedSize?: number } })._data?.uncompressedSize;
  if (typeof declared === "number" && declared > maxBytes) {
    throw new Error(`Archive entry "${entry.name}" exceeds maximum allowed size (${maxBytes} bytes).`);
  }

  const streamFactory = (entry as unknown as { nodeStream?: (type?: "nodebuffer") => DestroyableReadableStream }).nodeStream;
  if (typeof streamFactory === "function") {
    return await new Promise<Uint8Array>((resolve, reject) => {
      const stream = streamFactory.call(entry, "nodebuffer");
      const chunks: Uint8Array[] = [];
      let entryBytes = 0;
      let settled = false;

      const fail = (err: Error) => {
        if (settled) return;
        settled = true;
        try { stream.destroy?.(); } catch { /* ignore */ }
        reject(err);
      };

      stream.on("data", (chunk: Uint8Array) => {
        if (settled) return;
        const view = chunk instanceof Uint8Array ? chunk : new Uint8Array(chunk);
        entryBytes += view.byteLength;
        if (budget) budget.totalBytes += view.byteLength;
        if (entryBytes > maxBytes) {
          fail(new Error(`Archive entry "${entry.name}" exceeds maximum allowed uncompressed size (${maxBytes} bytes).`));
          return;
        }
        if (budget && budget.totalBytes > budget.maxTotalBytes) {
          fail(new Error(`The .bimsync archive total uncompressed content exceeds maximum allowed size (${budget.maxTotalBytes} bytes).`));
          return;
        }
        chunks.push(view);
      });
      stream.on("end", () => {
        if (settled) return;
        settled = true;
        const combined = new Uint8Array(entryBytes);
        let offset = 0;
        for (const chunk of chunks) {
          combined.set(chunk, offset);
          offset += chunk.byteLength;
        }
        resolve(combined);
      });
      stream.on("error", (err: Error) => fail(err));
    });
  }

  const out = await entry.async("uint8array");
  if (budget) budget.totalBytes += out.byteLength;
  if (out.byteLength > maxBytes) {
    throw new Error(`Archive entry "${entry.name}" exceeds maximum allowed uncompressed size (${maxBytes} bytes).`);
  }
  if (budget && budget.totalBytes > budget.maxTotalBytes) {
    throw new Error(`The .bimsync archive total uncompressed content exceeds maximum allowed size (${budget.maxTotalBytes} bytes).`);
  }
  return out;
}

export function isIssueMediaArchivePath(path: string, kind?: "image" | "attachment"): boolean {
  if (!path || path.length > 512 || /[\\:%\x00-\x1f\x7f]/.test(path)) return false;
  const segments = path.split("/");
  if (segments.length < 2 || segments.some((part) => !part || part === "." || part === "..")) return false;
  const root = segments[0];
  return kind === "image" ? root === "images" || root === "media" :
    kind === "attachment" ? root === "files" || root === "attachments" : ["images", "media", "files", "attachments"].includes(root);
}

export async function extractSingleMediaFromBimsync(bytes: Uint8Array | JSZip, path: string): Promise<Uint8Array | null> {
  if (!isIssueMediaArchivePath(path)) return null;
  if (!(bytes instanceof JSZip) && bytes.byteLength > MAX_BIMSYNC_ARCHIVE_BYTES) {
    throw new Error("The .bimsync archive exceeds the 64 MB maximum size.");
  }
  const zip = bytes instanceof JSZip ? bytes : await JSZip.loadAsync(bytes);
  if (Object.keys(zip.files).length > MAX_ZIP_ENTRIES) {
    throw new Error("The .bimsync archive exceeds the maximum allowed entry count.");
  }
  const entry = zip.file(path);
  if (!entry || (entry.unsafeOriginalName && entry.unsafeOriginalName !== path)) return null;
  const maxBytes = path.startsWith("files/") ? MAX_SINGLE_MEDIA_EXTRACT_BYTES : MAX_SINGLE_IMAGE_BYTES;
  return readZipEntryBytesBounded(entry, maxBytes);
}

function bytesToBase64(bytes: Uint8Array): string {
  if (typeof Buffer !== "undefined") return Buffer.from(bytes).toString("base64");
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

function deletedMediaIds(raw: unknown): string[] {
  const media = (raw as { Media?: Record<string, unknown>[] } | undefined)?.Media;
  return asArray(media).map((item) => String(item["@_id"] ?? "").trim()).filter(Boolean);
}

function inferAttachmentMimeType(fileName: string): string {
  const lower = (fileName || "").toLowerCase();
  if (lower.endsWith(".pdf")) return "application/pdf";
  if (lower.endsWith(".xlsx") || lower.endsWith(".xls")) return "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
  if (lower.endsWith(".csv")) return "text/csv";
  if (lower.endsWith(".png")) return "image/png";
  if (lower.endsWith(".jpg") || lower.endsWith(".jpeg")) return "image/jpeg";
  if (lower.endsWith(".txt")) return "text/plain";
  return "application/octet-stream";
}

function parseCameraElement(camEl: unknown): IssueCameraPose | undefined {
  if (!camEl || typeof camEl !== "object") return undefined;
  const c = camEl as Record<string, unknown>;
  const pos = c.Position as Record<string, unknown> | undefined;
  const dir = c.Direction as Record<string, unknown> | undefined;
  const up = c.Up as Record<string, unknown> | undefined;
  if (!pos || !dir || !up) return undefined;

  const posX = numOrUndefined(pos["@_x"]);
  const posY = numOrUndefined(pos["@_y"]);
  const posZ = numOrUndefined(pos["@_z"]);
  const dirX = numOrUndefined(dir["@_x"]);
  const dirY = numOrUndefined(dir["@_y"]);
  const dirZ = numOrUndefined(dir["@_z"]);
  const upX = numOrUndefined(up["@_x"]);
  const upY = numOrUndefined(up["@_y"]);
  const upZ = numOrUndefined(up["@_z"]);

  if (
    posX === undefined ||
    posY === undefined ||
    posZ === undefined ||
    dirX === undefined ||
    dirY === undefined ||
    dirZ === undefined ||
    upX === undefined ||
    upY === undefined ||
    upZ === undefined
  ) {
    return undefined;
  }

  let sectionBox: IssueCameraPose["sectionBox"];
  const sb = c.SectionBox as Record<string, unknown> | undefined;
  if (sb) {
    const minX = numOrUndefined(sb["@_minX"]);
    const minY = numOrUndefined(sb["@_minY"]);
    const minZ = numOrUndefined(sb["@_minZ"]);
    const maxX = numOrUndefined(sb["@_maxX"]);
    const maxY = numOrUndefined(sb["@_maxY"]);
    const maxZ = numOrUndefined(sb["@_maxZ"]);
    if (
      minX !== undefined &&
      minY !== undefined &&
      minZ !== undefined &&
      maxX !== undefined &&
      maxY !== undefined &&
      maxZ !== undefined
    ) {
      sectionBox = { minX, minY, minZ, maxX, maxY, maxZ };
    }
  }

  return {
    isPerspective: String(c["@_isPerspective"] ?? "true").toLowerCase() !== "false",
    fov: numOrUndefined(c["@_fov"]) ?? 45,
    posX,
    posY,
    posZ,
    dirX,
    dirY,
    dirZ,
    upX,
    upY,
    upZ,
    sectionBox,
  };
}

const ARRAY_TAGS = new Set([
  "Issue",
  "Image",
  "Comment",
  "Attachment",
  "Entry",
  "Change",
  "Field",
  "Ref",
  "DeletedIssue",
  "Media",
  "Watcher",
]);

function parseStatus(raw: unknown): IssueStatus {
  const s = String(raw ?? "").trim().replace(/\s+/g, "").toLowerCase();
  if (s === "inprogress") return "InProgress";
  if (s === "pending") return "Pending";
  if (s === "inreview") return "InReview";
  if (s === "closed" || s === "resolved") return "Closed";
  return "Open";
}

function parsePublication(raw: unknown): boolean | undefined {
  const value = String(raw ?? "").trim().toLowerCase();
  if (value === "true") return true;
  if (value === "false") return false;
  return undefined;
}

function parsePriority(raw: unknown): IssuePriority {
  const p = String(raw ?? "").trim().toLowerCase();
  if (p === "critical") return "Critical";
  if (p === "high") return "High";
  if (p === "low") return "Low";
  return "Normal";
}

function parseImageRole(raw: unknown): ImageRole {
  const r = String(raw ?? "").trim().toLowerCase();
  if (r === "before") return "Before";
  if (r === "after") return "After";
  return "";
}

function numOrUndefined(raw: unknown): number | undefined {
  if (raw == null || raw === "") return undefined;
  const n = Number(raw);
  return Number.isFinite(n) ? n : undefined;
}

function asArray<T>(val: T | T[] | undefined): T[] {
  if (val == null) return [];
  return Array.isArray(val) ? val : [val];
}

/**
 * Desktop round-trip fields (R1) read as raw text via `stopNodes`, so fast-xml-parser never coerces
 * codes such as "0012" into numbers. Entities are decoded here instead.
 */
const RAW_TEXT_STOP_NODES = [
  "*.DueDate",
  "*.StartDate",
  "*.IssueType",
  "*.IssueSubtype",
  "*.ClosedBy",
  "*.ClosedAtUtc",
  "*.ViewpointReference",
  "*.CustomFieldValues",
];

function decodeXmlText(raw: string): string {
  return raw.replace(/&(#x[0-9a-fA-F]+|#\d+|lt|gt|amp|quot|apos);/g, (_match, entity: string) => {
    switch (entity) {
      case "lt": return "<";
      case "gt": return ">";
      case "amp": return "&";
      case "quot": return "\"";
      case "apos": return "'";
      default:
        return String.fromCodePoint(entity[1] === "x" ? parseInt(entity.slice(2), 16) : parseInt(entity.slice(1), 10));
    }
  });
}

/** `undefined` when the element is absent; decoded text (possibly "") when present. */
function optionalRawText(raw: unknown): string | undefined {
  if (raw === undefined || raw === null) return undefined;
  return decodeXmlText(typeof raw === "string" ? raw : String(raw));
}

function parseCustomFieldValues(raw: unknown): Record<string, string> | undefined {
  if (raw === undefined || raw === null) return undefined;
  const values: Record<string, string> = {};
  const text = typeof raw === "string" ? raw : "";
  const valuePattern = /<Value\b([^>]*?)(?:\/>|>([\s\S]*?)<\/Value>)/g;
  for (let match = valuePattern.exec(text); match; match = valuePattern.exec(text)) {
    const idMatch = /\bfieldId\s*=\s*(?:"([^"]*)"|'([^']*)')/.exec(match[1]);
    const fieldId = decodeXmlText(idMatch?.[1] ?? idMatch?.[2] ?? "").trim();
    if (!isCanonicalGuid(fieldId)) continue;
    values[fieldId.toLowerCase()] = decodeXmlText(match[2] ?? "");
  }
  return values;
}

function parseCustomFieldDefinitions(raw: unknown): BimCustomFieldDefinition[] | undefined {
  if (raw === undefined || raw === null) return undefined;
  // An empty <CustomFields /> parses to "" and simply yields no definitions.
  const fieldsRaw = typeof raw === "object" ? (raw as { Field?: Record<string, unknown> | Record<string, unknown>[] }).Field : undefined;
  return asArray(fieldsRaw).flatMap((field) => {
    const id = String(field["@_id"] ?? "").trim();
    if (!isCanonicalGuid(id)) return [];
    return [{
      id: id.toLowerCase(),
      name: String(field.Name ?? ""),
      fieldType: String(field["@_type"] ?? "Text"),
      displayOrder: Number(field["@_order"] ?? 0) || 0,
      isRequired: String(field["@_required"] ?? "false").toLowerCase() === "true",
      isActive: String(field["@_active"] ?? "true").toLowerCase() !== "false",
      optionsText: String(field.OptionsText ?? ""),
    }];
  });
}

function sourceType(raw: unknown): IssueSourceType | undefined {
  return ["Manual", "Clash", "Viewpoint"].find(value => value.toLowerCase() === String(raw).toLowerCase()) as IssueSourceType | undefined;
}

export interface ParsedBimsyncPackage {
  deletionDetails?: { issueId:string; deletedAtUtc:string; deletedBy:string }[];
  deletedSourceTombstones: DeletedSourceTombstone[];
  summary: SyncImportSummary;
  issues: BimIssueModel[];
  teamMembers: TeamMemberModel[];
  deletedIssueIds: string[];
}

/**
 * Parses a .bimsync ZIP archive exported by Navisworks or Revit BIM Issue Manager v3.x.
 */
export async function parseBimsyncArchive(
  bytes: ArrayBuffer | Uint8Array | JSZip,
  floors: FloorModel[] = [],
  rooms: RoomModel[] = [],
  includeImageDataUrls = true,
  archivePackageId?: string,
  validateXml = false,
): Promise<ParsedBimsyncPackage> {
  if (!(bytes instanceof JSZip) && bytes.byteLength > MAX_BIMSYNC_ARCHIVE_BYTES) {
    throw new Error("The .bimsync archive exceeds the 64 MB maximum size.");
  }
  const zip = bytes instanceof JSZip ? bytes : await JSZip.loadAsync(bytes);
  if (Object.keys(zip.files).length > MAX_ZIP_ENTRIES) {
    throw new Error("The .bimsync archive exceeds the maximum allowed entry count.");
  }
  const budget: UncompressedBudget = { totalBytes: 0, maxTotalBytes: MAX_TOTAL_UNCOMPRESSED_BYTES };

  const manifestFile =
    zip.file("sync-manifest.xml") ??
    Object.values(zip.files).find((f) => !f.dir && f.name.toLowerCase().endsWith("sync-manifest.xml"));
  if (!manifestFile) {
    throw new Error("The .bimsync archive is missing sync-manifest.xml.");
  }

  const xmlText = decodeUtf8Text(await readZipEntryBytesBounded(manifestFile, MAX_MANIFEST_XML_BYTES, budget));
  if (validateXml && XMLValidator.validate(xmlText) !== true) throw new Error("Invalid sync-manifest.xml.");
  const parser = new XMLParser({
    ignoreAttributes: false,
    attributeNamePrefix: "@_",
    isArray: (name) => ARRAY_TAGS.has(name),
    stopNodes: RAW_TEXT_STOP_NODES,
  });

  const parsed = parser.parse(xmlText);
  const pkg = parsed?.BimSyncPackage ?? parsed?.SyncPackage;
  if (!pkg) {
    throw new Error("Invalid sync-manifest.xml root element.");
  }

  // Optional team_directory.json bundled in .bimsync packages. Desktop writes camelCase keys
  // (`members`, `displayName`, `autoAssignRules`); older Web exports wrote PascalCase.
  const teamMembers: TeamMemberModel[] = [];
  let clashAutoAssignRules: ReturnType<typeof normalizeClashAutoAssignRules> | undefined;
  const dirFile = zip.file("team_directory.json");
  if (dirFile) {
    try {
      const dirText = decodeUtf8Text(await readZipEntryBytesBounded(dirFile, MAX_TEAM_DIRECTORY_BYTES, budget));
      const dirJson = JSON.parse(dirText) as Record<string, unknown>;
      const key = (obj: Record<string, unknown>, name: string) => {
        if (name in obj) return obj[name];
        const lower = name.toLowerCase();
        const match = Object.keys(obj).find((k) => k.toLowerCase() === lower);
        return match === undefined ? undefined : obj[match];
      };
      for (const m of asArray<Record<string, unknown>>(key(dirJson, "members") as Record<string, unknown>[])) {
        if (!m || typeof m !== "object") continue;
        const displayName = String(key(m, "displayName") ?? "").trim();
        if (!displayName) continue;
        teamMembers.push({
          displayName,
          email: String(key(m, "email") ?? ""),
          role: String(key(m, "role") ?? ""),
          department: String(key(m, "department") ?? ""),
          disciplineCode: String(key(m, "disciplineCode") ?? ""),
          isAdmin: key(m, "isAdmin") === true || String(key(m, "isAdmin") ?? "").toLowerCase() === "true",
        });
      }
      const rawRules = key(dirJson, "autoAssignRules");
      if (rawRules !== undefined) clashAutoAssignRules = normalizeClashAutoAssignRules(rawRules);
    } catch (err) {
      if (err instanceof Error && err.message.includes("exceeds maximum allowed")) {
        throw err;
      }
      // Ignore malformed optional team_directory.json
    }
  }

  const rawIssues = asArray<Record<string, unknown>>(pkg?.Issues?.Issue);
  const tombstones = asArray<Record<string, unknown>>(
    pkg?.Tombstones?.DeletedIssue ?? pkg?.DeletedIssues?.DeletedIssue
  );
  const deletedIssueIds = tombstones
    .map((t) => String(t["@_id"] ?? t.Id ?? "").trim())
    .filter(Boolean);
  const deletedSourceTombstones = tombstones.flatMap(t => {
    const issueId = String(t["@_id"] ?? t.Id ?? "").trim();
    const type = sourceType(t["@_sourceType"] ?? t.SourceType);
    const reference = webSourceReference(String(t["@_sourceReference"] ?? t.SourceReference ?? "").trim());
    return issueId && type && reference ? [{ issueId, sourceType: type, sourceReference: reference,
      deletedAtUtc: String(t["@_deletedAtUtc"] ?? ""), deletedBy: String(t["@_deletedBy"] ?? "") }] : [];
  });
  const issues: BimIssueModel[] = [];
  let totalImages = 0;
  let beforeCount = 0;
  let afterCount = 0;

  for (const el of rawIssues) {
    const id = String(el["@_id"] ?? el.Id ?? "").trim();
    if (!id) continue;

    const watchersRaw = el.Watchers as Record<string, unknown> | string | undefined;
    let watchers: string[] = [];
    if (typeof watchersRaw === "string") {
      watchers = watchersRaw.split(/[;,]/).map((s) => s.trim()).filter(Boolean);
    } else if (watchersRaw && typeof watchersRaw === "object") {
      watchers = asArray<unknown>(watchersRaw.Watcher).map((w) => String(w ?? "").trim()).filter(Boolean);
    }

    const refsRaw = asArray<Record<string, unknown>>((el.ElementRefs as Record<string, unknown> | undefined)?.Ref as Record<string, unknown>[]);
    const elementRefs: IssueElementRef[] = refsRaw
      .map((r) => ({
        role: String(r["@_role"] ?? "Primary"),
        model: String(r["@_model"] ?? ""),
        elementId: Number(r["@_elementId"] ?? 0),
        idKind: r["@_idKind"] === "ifcExpress" ? "ifcExpress" as const : "revit" as const,
        ...(r["@_ifcGlobalId"] ? { ifcGlobalId: String(r["@_ifcGlobalId"]) } : {}),
      }))
      .filter((r) => r.elementId > 0);

    const imgsRaw = asArray<Record<string, unknown>>((el.Images as Record<string, unknown> | undefined)?.Image as Record<string, unknown>[]);
    const images: IssueImageEntry[] = [];
    for (let idx = 0; idx < imgsRaw.length; idx++) {
      const im = imgsRaw[idx];
      const imgId = String(im["@_id"] ?? `${id}-img-${idx}`);
      const role = parseImageRole(im["@_role"]);
      if (role === "Before") beforeCount++;
      if (role === "After") afterCount++;
      totalImages++;

      let dataUrl: string | undefined;
      const archiveRel = String(im["@_path"] ?? "").replace(/\\/g, "/");
      if (includeImageDataUrls && archiveRel) {
        const entry = zip.file(archiveRel) || zip.file(archiveRel.replace(/^\/+/, ""));
        if (entry) {
          const imgBytes = await readZipEntryBytesBounded(entry, MAX_SINGLE_IMAGE_BYTES, budget);
          const b64 = bytesToBase64(imgBytes);
          const ext = archiveRel.toLowerCase().endsWith(".jpg") || archiveRel.toLowerCase().endsWith(".jpeg") ? "jpeg" : "png";
          dataUrl = `data:image/${ext};base64,${b64}`;
        }
      }

      images.push({
        id: imgId,
        imageRole: role,
        displayOrder: Number(im["@_order"] ?? idx),
        createdAtUtc: String(im["@_createdAtUtc"] ?? new Date().toISOString()),
        dataUrl,
        ...(archivePackageId && isIssueMediaArchivePath(archiveRel, "image") && zip.file(archiveRel)
          ? { archivePackageId, archivePath: archiveRel } : {}),
      });
    }
    images.sort((a, b) => a.displayOrder - b.displayOrder);

    const attsRaw = asArray<Record<string, unknown>>(
      (el.Attachments as Record<string, unknown> | undefined)?.Attachment as Record<string, unknown>[]
    );
    const attachments: IssueAttachmentEntry[] = [];
    for (let aIdx = 0; aIdx < attsRaw.length; aIdx++) {
      const att = attsRaw[aIdx];
      const attId = String(att["@_id"] ?? `${id}-att-${aIdx}`);
      const fileName = String(att["@_name"] ?? `Attachment_${aIdx + 1}`);
      const fileSizeBytes = Number(att["@_size"] ?? 0) || 0;
      const createdAtUtc = String(att["@_createdAtUtc"] ?? new Date().toISOString());
      const archiveRel = String(att["@_path"] ?? "").replace(/\\/g, "/");
      const mimeType = inferAttachmentMimeType(fileName);

      let dataUrl: string | undefined;
      if (includeImageDataUrls && archiveRel && fileSizeBytes <= MAX_INLINE_ATTACHMENT_BYTES) {
        const entry = zip.file(archiveRel) || zip.file(archiveRel.replace(/^\/+/, ""));
        if (entry) {
          const rawBytes = await readZipEntryBytesBounded(entry, MAX_SINGLE_MEDIA_EXTRACT_BYTES, budget);
          if (rawBytes.byteLength <= MAX_INLINE_ATTACHMENT_BYTES) {
            const b64 = bytesToBase64(rawBytes);
            dataUrl = `data:${mimeType};base64,${b64}`;
          }
        }
      }

      attachments.push({
        id: attId,
        fileName,
        fileSizeBytes,
        createdAtUtc,
        mimeType,
        dataUrl,
        ...(archivePackageId && isIssueMediaArchivePath(archiveRel, "attachment") && zip.file(archiveRel)
          ? { archivePackageId, archivePath: archiveRel } : {}),
      });
    }

    const cameraPose = parseCameraElement(el.Camera);

    const timeline: IssueTimelineEntry[] = [];
    const updatedAtUtc = String(el.UpdatedAtUtc ?? "").trim();
    const fallbackActivityTime = updatedAtUtc || String(pkg.ExportedAtUtc ?? pkg["@_exportedAtUtc"] ?? "");
    const commentsRaw = asArray<Record<string, unknown>>((el.Comments as Record<string, unknown> | undefined)?.Comment as Record<string, unknown>[]);
    for (const c of commentsRaw) {
      const actor = String(c["@_author"] ?? "User");
      const timestamp = String(c["@_createdAtUtc"] ?? "").trim();
      const commentBody = String(c["#text"] ?? c ?? "");
      timeline.push({
        id: String(c["@_id"] ?? "").trim() || ensureGuid(JSON.stringify([timestamp, actor, commentBody]), `cmt-${id}`),
        kind: "CommentAdded",
        category: "COMMENT",
        actor,
        occurredAtUtc: timestamp || fallbackActivityTime,
        commentBody,
      });
    }

    const historyRaw = asArray<Record<string, unknown>>((el.History as Record<string, unknown> | undefined)?.Entry as Record<string, unknown>[]);
    for (const h of historyRaw) {
      const entryId = String(h["@_id"] ?? "").trim();
      const action = String(h["@_action"] ?? "Updated");
      const actor = String(h["@_actor"] ?? "User");
      const timestamp = String(h["@_occurredAtUtc"] ?? "").trim();
      const occurredAtUtc = timestamp || fallbackActivityTime;
      const changes = asArray<Record<string, unknown>>(h.Change as Record<string, unknown>[]);
      if (action === "Created") {
        const activityId = entryId || ensureGuid(JSON.stringify([timestamp, actor, action]), `hist-${id}`);
        timeline.push({ id: activityId, kind: "Created", category: "CREATED", actor, occurredAtUtc });
      } else {
        for (let cIdx = 0; cIdx < changes.length; cIdx++) {
          const ch = changes[cIdx];
          const field = String(ch["@_field"] ?? "").trim();
          if (field.toLowerCase() === "comment" && commentsRaw.length > 0) {
            continue;
          }
          const rawPrev = ch["@_old"] != null ? String(ch["@_old"]).trim() : "";
          const rawNext = ch["@_new"] != null ? String(ch["@_new"]).trim() : "";
          const prev = rawPrev.length > 0 ? rawPrev : undefined;
          const next = rawNext.length > 0 ? rawNext : undefined;
          const itemId = entryId
            ? (changes.length === 1 ? entryId : `${entryId}-${cIdx}`)
            : ensureGuid(JSON.stringify([timestamp, actor, action, field, prev, next]), `hist-${id}`);
          if (field.toLowerCase() === "status") {
            timeline.push({ id: itemId, kind: "StatusChanged", category: "STATUS", actor, occurredAtUtc, previousValue: prev, newValue: next });
          } else {
            const isMedia = ["Images", "ImageRole", "Attachments", "Viewpoint", "ViewpointReference"].includes(field);
            timeline.push({ id: itemId, kind: "Updated", category: isMedia ? "MEDIA" : "UPDATE", actor, occurredAtUtc, fieldName: field, previousValue: prev, newValue: next });
          }
        }
      }
    }
    timeline.sort((a, b) => b.occurredAtUtc.localeCompare(a.occurredAtUtc));

    const issueDraft: BimIssueModel = {
      id,
      sourceType: sourceType(el.SourceType),
      sourceReference: webSourceReference(el.SourceReference ? String(el.SourceReference) : undefined),
      clashTestName: el.ClashTestName ? String(el.ClashTestName) : undefined,
      issueType: optionalRawText(el.IssueType),
      displayId: String(el["@_displayId"] ?? el.DisplayId ?? ""),
      title: String(el.Title ?? "Untitled Issue"),
      description: String(el.Description ?? ""),
      status: parseStatus(el.Status),
      priority: parsePriority(el.Priority),
      assignee: String(el.Assignee ?? ""),
      watchers,
      dueDate: optionalRawText(el.DueDate),
      level: String(el.Level ?? ""),
      location: String(el.Location ?? ""),
      rootCause: String(el.RootCause ?? ""),
      isPublished: parsePublication(el.IsPublished),
      coordinateMode: String(el.CoordinateMode ?? pkg.CoordinateMode ?? "Shared") === "ProjectInternal" ? "ProjectInternal" : "Shared",
      pinMetersX: numOrUndefined(el.PinMetersX ?? el.PinX),
      pinMetersY: numOrUndefined(el.PinMetersY ?? el.PinY),
      pinMetersZ: numOrUndefined(el.PinMetersZ ?? el.PinZ),
      elementRefs,
      images,
      attachments: attachments.length > 0 ? attachments : undefined,
      deletedImageIds: deletedMediaIds(el.DeletedImages),
      deletedAttachmentIds: deletedMediaIds(el.DeletedAttachments),
      cameraPose,
      timeline,
      createdBy: String(el.CreatedBy ?? ""),
      updatedBy: String(el.UpdatedBy ?? ""),
      updatedAtUtc: updatedAtUtc || fallbackActivityTime || new Date().toISOString(),
      createdAtUtc: String(el.CreatedAtUtc ?? "").trim() || undefined,
      startDate: optionalRawText(el.StartDate),
      issueSubtype: optionalRawText(el.IssueSubtype),
      closedBy: optionalRawText(el.ClosedBy),
      closedAtUtc: optionalRawText(el.ClosedAtUtc),
      viewpointReference: optionalRawText(el.ViewpointReference),
      customFieldValues: parseCustomFieldValues(el.CustomFieldValues),
    };

    const match = autoMatchIssueToRoom(issueDraft, floors, rooms);
    issueDraft.floorId = match.floorId;
    issueDraft.roomId = match.roomId;
    issueDraft.pin2dXPct = match.xPct;
    issueDraft.pin2dYPct = match.yPct;

    issues.push(issueDraft);
  }

  return {
    summary: {
      packageId: String(pkg.PackageId ?? ""),
      sourceModelName: String(pkg.SourceModelName ?? ""),
      sourceHostApp: String(pkg.SourceHostApp ?? "Navisworks"),
      coordinateMode: String(pkg.CoordinateMode ?? "Shared") === "ProjectInternal" ? "ProjectInternal" : "Shared",
      issueCount: issues.length,
      imageCount: totalImages,
      beforeCount,
      afterCount,
      teamMemberCount: teamMembers.length,
      tombstoneCount: tombstones.length,
      deletedSourceTombstones,
      ...(pkg.CustomFields !== undefined ? { customFields: parseCustomFieldDefinitions(pkg.CustomFields) } : {}),
      ...(clashAutoAssignRules !== undefined ? { clashAutoAssignRules } : {}),
    },
    issues,
    teamMembers,
    deletedIssueIds,
    deletionDetails: tombstones.map(t=>({ issueId:String(t["@_id"] ?? t.Id ?? ""), deletedAtUtc:String(t["@_deletedAtUtc"] ?? ""),deletedBy:String(t["@_deletedBy"] ?? "") })),
    deletedSourceTombstones,
  };
}
