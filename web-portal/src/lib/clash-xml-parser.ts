import JSZip from "jszip";
import type { IssueCameraPose } from "./types";
import { XMLParser, XMLValidator } from "fast-xml-parser";
import { ensureGuid } from "./bimsync-exporter";

export const clashStatuses = ["New", "Active", "Reviewed", "Approved", "Resolved"] as const;
export type ClashStatus = (typeof clashStatuses)[number];
export type Point = { x: number; y: number; z: number };
export interface ClashSide {
  key: string;
  model: string;
  name: string;
  category: string;
  elementId?: number;
  idKind?: "revit" | "ifcExpress";
  ifcGlobalId?: string;
  layer?: string;
  family?: string;
  typeName?: string;
}
export interface ClashComment {
  user: string;
  body: string;
  createdAt: string;
  status?: string;
}
export interface ClashTestSummary {
  total: number;
  new: number;
  active: number;
  reviewed: number;
  approved: number;
  resolved: number;
}
export interface ClashReportGroup {
  guid: string;
  testGuid: string;
  name: string;
  status: ClashStatus;
  pointMeters?: Point;
  penetrationMeters?: number;
  level: string;
  gridLocation: string;
  assignedTo: string;
  foundAt: string;
  sides: ClashSide[];
  imageHref?: string;
  beforeImage?: string;
  childCount: number;
}

export function findClashReportGroup(
  groups: readonly ClashReportGroup[],
  testGuid: string,
  groupGuid?: string,
  groupName?: string,
): ClashReportGroup | undefined {
  return groups.find((group) =>
    group.testGuid === testGuid && (groupGuid ? group.guid === groupGuid : group.name === groupName),
  );
}

export interface ClashResult {
  id: string;
  guid?: string;
  groupGuid?: string;
  groupName?: string;
  name: string;
  testGuid: string;
  status: ClashStatus;
  priorityRank?: number;
  pointMeters?: Point;
  contactPointThree?: Point;
  penetrationMeters?: number;
  level: string;
  gridLocation: string;
  assignedTo: string;
  foundAt: string;
  sides: ClashSide[];
  imageHref?: string;
  beforeImage?: string;
  comments?: ClashComment[];
  cameraPose?: IssueCameraPose;
  sectionBox?: IssueCameraPose["sectionBox"];
}
export interface Condition {
  test: string;
  property: string;
  value: string;
  flags: number;
  logicalOp: "OR" | "AND";
  negated: boolean;
  caseInsensitive: boolean;
}
export interface SelectionSet {
  name: string;
  locator: string;
  mode: string;
  conditions: Condition[];
}
export interface ClashTest {
  guid: string;
  name: string;
  testType: string;
  leftLocator: string;
  rightLocator: string;
  toleranceMeters: number;
  priorityRank: number;
  selfIntersect: boolean;
  mergeComposites: boolean;
  defaultAssignee: string;
  summary?: ClashTestSummary;
  lastRun?: string;
  matchedLeft?: number;
  matchedRight?: number;
}
export interface ClashExchange {
  mode: "test_definitions" | "clash_report";
  batchName: string;
  sourceUnits: string;
  tests: ClashTest[];
  selectionSets: SelectionSet[];
  reportItems: ClashResult[];
  reportGroups: ClashReportGroup[];
  warnings: { testGuid: string; code: string; suggestedRightLocator?: string }[];
}
// XML nodes have dynamic tag names and can be a scalar, an object or an array.
type Xml = Record<string, any>;
const list = (v: Xml | Xml[] | undefined): Xml[] => (!v ? [] : Array.isArray(v) ? v : [v]);
const value = (v: any): string => String(v?.["#text"] ?? (typeof v === "object" ? "" : (v ?? ""))).trim();
function parsePriorityRank(raw: unknown): number | undefined {
  if (raw == null) return undefined;
  const rank = Number(value(raw));
  return rank === 1 || rank === 2 || rank === 3 ? rank : 0;
}
const pad2 = (n: string | number | undefined) => {
  const s = String(n ?? "").trim();
  return s ? s.padStart(2, "0") : "";
};
function formatCreatedDate(node: Xml | undefined): string {
  const date = node?.date;
  if (!date) return "";
  const y = String(date.year ?? date["@year"] ?? "").trim();
  const m = pad2(date.month ?? date["@month"]);
  const d = pad2(date.day ?? date["@day"]);
  if (!y || !m || !d) return [y, m, d].filter(Boolean).join("-");
  const h = pad2(date.hour ?? date["@hour"]);
  const min = pad2(date.minute ?? date["@minute"]);
  const sec = pad2(date.second ?? date["@second"]);
  return h && min && sec ? `${y}-${m}-${d} ${h}:${min}:${sec}` : `${y}-${m}-${d}`;
}
function splitGridAndLevel(rawGrid: string, rawLevel: string, fallbackLayer: string) {
  const cleanedGrid = rawGrid.trim();
  const cleanedLevel = rawLevel.trim();
  if (cleanedLevel) {
    const gridOnly = cleanedGrid.includes(" : ") ? cleanedGrid.split(/\s*:\s*/)[0].trim() : cleanedGrid;
    return { gridLocation: gridOnly, level: cleanedLevel };
  }
  const sepIdx = cleanedGrid.indexOf(" : ");
  if (sepIdx > 0) {
    return {
      gridLocation: cleanedGrid.slice(0, sepIdx).trim(),
      level: cleanedGrid.slice(sepIdx + 3).trim() || fallbackLayer,
    };
  }
  return { gridLocation: cleanedGrid, level: fallbackLayer };
}
function parseSides(parent: Xml): ClashSide[] {
  return list(parent?.clashobject)
    .slice(0, 2)
    .map((o) => {
      const attrs = [...list(o.objectattribute), ...list(o.objectattributes?.objectattribute)];
      const tags = list(o.pathlink?.node).map(value);
      const smartTags = list(o.smarttags?.smarttag);
      const elementId = Number(value(attrs.find((a) => /element\s*id|^id$/i.test(value(a.name)))?.value));
      const modelIdx = tags.findIndex((s) => /\.(ifc|rvt|nwc|nwd)$/i.test(s));
      const model = modelIdx >= 0 ? tags[modelIdx] : "";
      const layer = value(o.layer) || (modelIdx >= 0 ? tags[modelIdx + 1] ?? "" : "");
      const category = (modelIdx >= 0 ? tags[modelIdx + 2] ?? "" : "") || tags.at(-3) || "";
      const family = modelIdx >= 0 ? tags[modelIdx + 3] || undefined : undefined;
      const typeName = modelIdx >= 0 ? tags[modelIdx + 4] || undefined : undefined;
      const itemTag = smartTags.find((st) => /item\s*name/i.test(value(st.name)));
      const name = (itemTag ? value(itemTag.value) : "") || tags.at(-1) || value(o["@name"]);
      return {
        key: model + ":" + (elementId || name),
        elementId: elementId || undefined,
        model,
        name,
        category,
        ...(layer ? { layer } : {}),
        ...(family ? { family } : {}),
        ...(typeName ? { typeName } : {}),
      };
    });
}
function parseComments(raw: Xml | undefined): ClashComment[] | undefined {
  const items = list(raw?.comment)
    .map((c) => {
      const body = value(c.body);
      if (!body) return null;
      return {
        user: value(c.user),
        body,
        createdAt: formatCreatedDate(c.createddate),
        ...(value(c["@status"]) ? { status: value(c["@status"]) } : {}),
      } as ClashComment;
    })
    .filter((x): x is ClashComment => Boolean(x));
  return items.length ? items : undefined;
}
function parseStatus(node: Xml): ClashStatus {
  const raw = value(node.resultstatus || node["@status"]).toLowerCase();
  return clashStatuses.find((s) => s.toLowerCase() === raw) ?? "New";
}
function parsePoint(node: Xml, scale: number): Point | undefined {
  const p = node.clashpoint?.pos3f;
  const xyz = ["x", "y", "z"].map((k) => (p?.["@" + k] == null ? NaN : Number(p["@" + k]) * scale));
  return xyz.every(Number.isFinite) ? { x: xyz[0], y: xyz[1], z: xyz[2] } : undefined;
}
export function decodeFlags(flags: number) {
  return {
    flags,
    logicalOp: flags & 64 ? ("OR" as const) : ("AND" as const),
    negated: Boolean(flags & 32),
    caseInsensitive: Boolean(flags & 16),
  };
}
function readSets(parent: Xml, path: string, sets: SelectionSet[]) {
  for (const folder of list(parent?.viewfolder)) readSets(folder, path + "/" + folder["@name"], sets);
  for (const node of list(parent?.selectionset)) {
    const name = value(node["@name"]);
    sets.push({
      name,
      locator: path + "/" + name,
      mode: node.findspec?.["@mode"] ?? "all",
      conditions: list(node.findspec?.conditions?.condition).map((c) => ({
        test: value(c["@test"]),
        ...decodeFlags(Number(c["@flags"])),
        property: value(c.property?.name?.["@internal"] || c.property?.name),
        value: value(c.value?.data),
      })),
    });
  }
}
function reportRows(
  parent: Xml,
  test: ClashTest,
  scale: number,
  rows: ClashResult[],
  groups: ClashReportGroup[],
  group?: Xml,
  resultOccurrences = new Map<string, number>(),
) {
  for (const [index, g] of list(parent?.clashgroup).entries()) {
    const name = value(g["@name"]);
    const pointMeters = parsePoint(g, scale);
    const gSides = parseSides(g.clashobjects);
    const gSpatial = splitGridAndLevel(value(g.gridlocation), value(g.level), gSides[0]?.layer ?? "");
    const children = g.clashresults ?? g;
    const childList = list(children.clashresult);
    const gGuid = value(g["@guid"]).toLowerCase() || ensureGuid(JSON.stringify([
      test.guid, value(group?.["@guid"]), index, name, pointMeters,
      childList.map((child) => value(child["@guid"]).toLowerCase() || value(child["@name"])).sort(),
    ]), "group");
    groups.push({
      guid: gGuid,
      testGuid: test.guid,
      name: name || "Clash Group",
      status: parseStatus(g),
      pointMeters,
      penetrationMeters: g["@distance"] == null ? undefined : Math.abs(Number(g["@distance"])) * scale,
      gridLocation: gSpatial.gridLocation,
      level: gSpatial.level,
      assignedTo: value(g.assignedto?.["@display_name"] || g.assignedto),
      foundAt: formatCreatedDate(g.createddate),
      sides: gSides,
      imageHref: value(g["@href"]) || undefined,
      childCount: childList.length,
    });
    reportRows(children, test, scale, rows, groups, { ...g, "@guid": gGuid }, resultOccurrences);
  }
  for (const c of list(parent?.clashresult)) {
    const sides = parseSides(c.clashobjects);
    const guid = value(c["@guid"]).toLowerCase() || undefined;
    const name = value(c["@name"]);
    const pointMeters = parsePoint(c, scale);
    const xyz = pointMeters ? [pointMeters.x, pointMeters.y, pointMeters.z] : [NaN, NaN, NaN];
    const spatial = splitGridAndLevel(value(c.gridlocation), value(c.level), sides[0]?.layer ?? "");
    const comments = parseComments(c.comments);
    const priorityRank = parsePriorityRank(c["@priority"]);
    let id = guid;
    if (!id) {
      const baseId = ensureGuid(test.guid + name + sides.map((s) => s.key).join("|") + xyz.join(","), "result");
      const occurrence = resultOccurrences.get(baseId) ?? 0;
      resultOccurrences.set(baseId, occurrence + 1);
      id = occurrence === 0 ? baseId : ensureGuid(JSON.stringify([baseId, occurrence]), "result");
    }
    rows.push({
      id,
      guid,
      testGuid: test.guid,
      name,
      groupGuid: value(group?.["@guid"]) || undefined,
      groupName: value(group?.["@name"]) || undefined,
      pointMeters,
      penetrationMeters: c["@distance"] == null ? undefined : Math.abs(Number(c["@distance"])) * scale,
      gridLocation: spatial.gridLocation,
      level: spatial.level,
      assignedTo: value(c.assignedto?.["@display_name"] || c.assignedto),
      foundAt: formatCreatedDate(c.createddate),
      status: parseStatus(c),
      ...(priorityRank !== undefined ? { priorityRank } : {}),
      sides,
      imageHref: value(c["@href"]) || undefined,
      ...(comments ? { comments } : {}),
    });
  }
}
export function parseClashXml(xml: string): ClashExchange {
  if (xml.length > 32_000_000 || /<!DOCTYPE/i.test(xml) || XMLValidator.validate(xml) !== true)
    throw new Error("Invalid Clash XML");
  const root = new XMLParser({
    ignoreAttributes: false,
    attributeNamePrefix: "@",
    parseTagValue: false,
  }).parse(xml).exchange;
  const batch = root?.batchtest;
  if (!batch?.clashtests) throw new Error("Missing Navisworks clash tests");
  const sourceUnits = value(batch["@units"] || root["@units"] || "m").toLowerCase();
  const scale = ({ ft: 0.3048, in: 0.0254, mm: 0.001, cm: 0.01, m: 1 } as Record<string, number>)[
    sourceUnits
  ];
  if (!scale) throw new Error("Unsupported units: " + sourceUnits);
  const batchName = value(batch["@name"]);
  const out: ClashExchange = {
    mode: "test_definitions",
    batchName,
    sourceUnits,
    tests: [],
    selectionSets: [],
    reportItems: [],
    reportGroups: [],
    warnings: [],
  };
  readSets(batch.selectionsets ?? root.selectionsets, "lcop_selection_set_tree", out.selectionSets);
  for (const n of list(batch.clashtests.clashtest)) {
    const name = value(n["@name"]);
    const priorityRank = parsePriorityRank(n["@priority"]) ?? 0;
    const sNode = n.summary;
    const summary: ClashTestSummary | undefined = sNode
      ? {
          total: Number(sNode["@total"] || 0),
          new: Number(sNode["@new"] || 0),
          active: Number(sNode["@active"] || 0),
          reviewed: Number(sNode["@reviewed"] || 0),
          approved: Number(sNode["@approved"] || 0),
          resolved: Number(sNode["@resolved"] || 0),
        }
      : undefined;
    const test: ClashTest = {
      name,
      guid: value(n["@guid"]).toLowerCase() || ensureGuid("clashtest:" + name.trim().toLowerCase(), "test"),
      testType: value(n["@test_type"] || "hard"),
      toleranceMeters: Number(n["@tolerance"] || 0) * scale,
      priorityRank,
      defaultAssignee: value(n.default_assignee?.["@display_name"]),
      leftLocator: value(n.left?.clashselection?.locator),
      rightLocator: value(n.right?.clashselection?.locator),
      mergeComposites: n["@merge_composites"] === "1",
      selfIntersect: n.left?.clashselection?.["@selfintersect"] === "1",
      ...(summary ? { summary } : {}),
    };
    out.tests.push(test);
    if (n.clashresults !== undefined) {
      out.mode = "clash_report";
      reportRows(n.clashresults, test, scale, out.reportItems, out.reportGroups);
    }
    if (test.leftLocator && test.leftLocator === test.rightLocator && !test.selfIntersect) {
      const right = name.split(/\s+vs\.?\s+/i).at(-1);
      if (!test.leftLocator.endsWith("/" + right)) {
        out.warnings.push({
          testGuid: test.guid,
          code: "LEFT_EQUALS_RIGHT",
          suggestedRightLocator: out.selectionSets.find((s) => s.name === right)?.locator,
        });
      }
    }
  }
  return out;
}
function normalizeImageKey(p: string): string {
  return p.replace(/\\/g, "/").replace(/^\/+/, "").toLowerCase();
}
function isSafeHref(href?: string): href is string {
  if (!href) return false;
  const norm = href.replace(/\\/g, "/");
  return !/(?:^\/|:|(?:^|\/)\.\.(?:\/|$))/.test(norm) && /\.(png|jpe?g)$/i.test(norm);
}
async function fileToDataUrl(file: { name: string; arrayBuffer(): Promise<ArrayBuffer> }): Promise<string> {
  const bytes = new Uint8Array(await file.arrayBuffer());
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  const b64 = typeof Buffer !== "undefined" ? Buffer.from(bytes).toString("base64") : btoa(binary);
  return "data:image/" + (/\.png$/i.test(file.name) ? "png" : "jpeg") + ";base64," + b64;
}
export type ImportableClashFile = {
  name: string;
  webkitRelativePath?: string;
  size?: number;
  arrayBuffer(): Promise<ArrayBuffer>;
  text?(): Promise<string>;
};
export async function importClashFiles(filesInput: FileList | ImportableClashFile[]): Promise<ClashExchange> {
  const files = Array.from(filesInput);
  if (!files.length) throw new Error("No clash file selected");
  const totalBytes = files.reduce((sum, f) => sum + (f.size ?? 0), 0);
  if (totalBytes > 128 * 1024 * 1024) throw new Error("Clash import exceeds 128 MB");

  if (files.length === 1 && /\.zip$/i.test(files[0].name)) {
    const zip = await JSZip.loadAsync(await files[0].arrayBuffer());
    const xml = Object.values(zip.files).find((f) => !f.dir && /\.xml$/i.test(f.name));
    if (!xml) throw new Error("Missing XML in ZIP");
    const result = parseClashXml(await xml.async("string"));
    const folder = xml.name.slice(0, xml.name.lastIndexOf("/") + 1);
    const entryMap = new Map<string, JSZip.JSZipObject>();
    for (const zf of Object.values(zip.files)) {
      if (zf.dir || !/\.(png|jpe?g)$/i.test(zf.name)) continue;
      entryMap.set(normalizeImageKey(zf.name), zf);
      const base = zf.name.split("/").at(-1)?.toLowerCase();
      if (base && !entryMap.has(base)) entryMap.set(base, zf);
    }
    const attach = async (target: { imageHref?: string; beforeImage?: string }) => {
      if (!isSafeHref(target.imageHref)) return;
      const rel = normalizeImageKey(target.imageHref);
      const withFolder = normalizeImageKey(folder + target.imageHref);
      const base = rel.split("/").at(-1) ?? "";
      const image = entryMap.get(withFolder) ?? entryMap.get(rel) ?? entryMap.get(base);
      if (image) {
        target.beforeImage =
          "data:image/" +
          (/\.png$/i.test(target.imageHref) ? "png" : "jpeg") +
          ";base64," +
          (await image.async("base64"));
      }
    };
    for (const row of result.reportItems) await attach(row);
    for (const grp of result.reportGroups) await attach(grp);
    return result;
  }

  const xmlFile = files.find((f) => /\.xml$/i.test(f.name));
  if (!xmlFile) throw new Error("Missing Clash XML file");
  const xmlText = xmlFile.text ? await xmlFile.text() : new TextDecoder().decode(await xmlFile.arrayBuffer());
  const result = parseClashXml(xmlText);
  const imageFiles = files.filter((f) => /\.(png|jpe?g)$/i.test(f.name));
  if (imageFiles.length) {
    const imgMap = new Map<string, ImportableClashFile>();
    for (const f of imageFiles) {
      const relPath = f.webkitRelativePath ? normalizeImageKey(f.webkitRelativePath) : "";
      if (relPath) imgMap.set(relPath, f);
      const base = normalizeImageKey(f.name).split("/").at(-1) ?? "";
      if (base && !imgMap.has(base)) imgMap.set(base, f);
      // Also index `<folder>/<file>` tail so `ITG_T5C_Combine_V26_files/cd_2_0001.jpg` resolves regardless of parent folder name
      if (relPath.includes("/")) {
        const parts = relPath.split("/");
        if (parts.length >= 2) imgMap.set(parts.slice(-2).join("/"), f);
      }
    }
    const dataCache = new Map<ImportableClashFile, string>();
    const attachLocal = async (target: { imageHref?: string; beforeImage?: string }) => {
      if (!isSafeHref(target.imageHref)) return;
      const norm = normalizeImageKey(target.imageHref);
      const parts = norm.split("/");
      const tail2 = parts.length >= 2 ? parts.slice(-2).join("/") : norm;
      const base = parts.at(-1) ?? "";
      const match = imgMap.get(norm) ?? imgMap.get(tail2) ?? imgMap.get(base);
      if (!match) return;
      let url = dataCache.get(match);
      if (!url) {
        url = await fileToDataUrl(match);
        dataCache.set(match, url);
      }
      target.beforeImage = url;
    };
    for (const row of result.reportItems) await attachLocal(row);
    for (const grp of result.reportGroups) await attachLocal(grp);
  }
  return result;
}
export async function importClashExchange(file: File): Promise<ClashExchange> {
  return importClashFiles([file]);
}
export async function packageClashFilesAsZip(
  filesInput: FileList | ImportableClashFile[],
): Promise<{ blob: Blob; fileName: string; imageCount: number }> {
  const files = Array.from(filesInput);
  if (!files.length) throw new Error("No clash files to package.");
  if (files.length === 1 && /\.zip$/i.test(files[0].name)) {
    const raw = files[0] instanceof Blob ? files[0] : new Blob([await files[0].arrayBuffer()], { type: "application/zip" });
    return { blob: raw, fileName: files[0].name, imageCount: 0 };
  }
  const xmlFile = files.find((f) => /\.xml$/i.test(f.name));
  if (!xmlFile) throw new Error("Missing Clash XML file.");
  const stem = xmlFile.name.replace(/\.xml$/i, "");
  const zip = new JSZip();
  const xmlText = xmlFile.text ? await xmlFile.text() : new TextDecoder().decode(await xmlFile.arrayBuffer());
  zip.file(xmlFile.name.split(/[\\/]/).at(-1) || "clash-report.xml", xmlText, { compression: "DEFLATE" });

  let imageCount = 0;
  for (const f of files) {
    if (!/\.(png|jpe?g)$/i.test(f.name)) continue;
    let rel = (f.webkitRelativePath || "").replace(/\\/g, "/").replace(/^\/+/, "");
    if (rel) {
      const parts = rel.split("/").filter(Boolean);
      rel = parts.length >= 2 ? parts.slice(-2).join("/") : `${stem}_files/${parts[0]}`;
    } else {
      rel = `${stem}_files/${f.name.split(/[\\/]/).at(-1)}`;
    }
    zip.file(rel, await f.arrayBuffer(), { compression: "STORE" });
    imageCount++;
  }
  const blob = await zip.generateAsync({ type: "blob" });
  return { blob, fileName: `${stem}.zip`, imageCount };
}
