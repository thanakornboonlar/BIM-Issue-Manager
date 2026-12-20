export type CloudSyncClientKind = "navisworks" | "revit" | "web";

export interface CloudSyncTokenPublic {
  id: string;
  projectId: string;
  buildingId: string;
  label: string;
  tokenPrefix: string;
  createdBy: string;
  createdAtUtc: string;
  lastUsedAtUtc: string | null;
  isActive: boolean;
}

export interface CloudSyncActivityLog {
  id: string;
  projectId: string;
  buildingId: string;
  direction: "navis_to_web" | "web_to_navis";
  actor: string;
  sourceHostApp: string;
  issueCount: number;
  summary: string;
  occurredAtUtc: string;
}

export interface CloudSyncPackageItem {
  packageId: string;
  projectId: string;
  buildingId: string;
  sourceClient: CloudSyncClientKind;
  sourceHostApp: string;
  sourceModelName: string;
  actor: string;
  issueCount: number;
  afterCount: number;
  summary: string;
  packageBase64: string;
  storageProvider?: "r2" | "inline";
  storageKey?: string;
  byteSize?: number;
  downloadUrl?: string;
  createdAtUtc: string;
}

export interface ParsedCloudConnectionCode {
  apiBaseUrl: string;
  projectId: string;
  buildingId: string;
  token: string;
}

export function normalizePortalOrigin(rawUrl: string): string {
  let trimmed = (rawUrl || "").trim();
  if (!trimmed) return "";
  trimmed = trimmed.replace(/\/+$/, "");
  if (trimmed.toLowerCase().endsWith("/api/cloud-sync")) {
    trimmed = trimmed.slice(0, -"/api/cloud-sync".length);
  }
  return trimmed.replace(/\/+$/, "");
}

export function buildConnectionCode(params: ParsedCloudConnectionCode): string {
  const apiBaseUrl = normalizePortalOrigin(params.apiBaseUrl);
  const projectId = (params.projectId || "").trim();
  const buildingId = (params.buildingId || "").trim();
  const token = (params.token || "").trim();
  const query = new URLSearchParams({
    url: apiBaseUrl,
    project: projectId,
    building: buildingId,
    token,
  });
  return `bimcloud://v1?${query.toString()}`;
}

export function parseConnectionCode(rawCode: string): ParsedCloudConnectionCode | null {
  const raw = (rawCode || "").trim();
  if (!raw) return null;

  let queryPart = "";
  if (raw.toLowerCase().startsWith("bimcloud://")) {
    const qIndex = raw.indexOf("?");
    if (qIndex < 0) return null;
    queryPart = raw.slice(qIndex + 1);
  } else if (raw.includes("token=") && raw.includes("url=")) {
    const qIndex = raw.indexOf("?");
    queryPart = qIndex >= 0 ? raw.slice(qIndex + 1) : raw;
  } else {
    return null;
  }

  const sp = new URLSearchParams(queryPart);
  const apiBaseUrl = normalizePortalOrigin(sp.get("url") || "");
  const projectId = (sp.get("project") || sp.get("projectId") || "").trim();
  const buildingId = (sp.get("building") || sp.get("buildingId") || "").trim();
  const token = (sp.get("token") || "").trim();

  if (!apiBaseUrl || !/^https?:\/\//i.test(apiBaseUrl)) return null;
  if (!projectId || !buildingId || !token) return null;

  return {
    apiBaseUrl,
    projectId,
    buildingId,
    token,
  };
}

export const MAX_IMAGE_BYTES = 25 * 1024 * 1024;
export const MAX_ATTACHMENT_BYTES = 25 * 1024 * 1024;
export const BLOCKED_ATTACHMENT_EXTENSIONS = new Set([
  "exe", "dll", "bat", "cmd", "ps1", "msi", "msp", "scr", "vbs", "vbe", "js", "jse",
  "wsf", "wsh", "com", "pif", "cpl", "hta", "reg", "lnk", "chm", "iso", "vhd", "vhdx",
  "jar", "msc", "url", "scf",
]);
