import { createHash, createHmac, timingSafeEqual } from "node:crypto";
import { XMLParser } from "fast-xml-parser";

export interface R2Config {
  accountId: string;
  accessKeyId: string;
  secretAccessKey: string;
  bucketName: string;
}

export function normalizeR2AccountId(raw: string): string {
  let clean = (raw || "").trim();
  if (!clean) return "";
  clean = clean.replace(/^https?:\/\//i, "");
  clean = clean.replace(/\/.*$/, "");
  clean = clean.replace(/\.r2\.cloudflarestorage\.com$/i, "");
  return clean.trim();
}

export function getR2Config(): R2Config | null {
  const accountId = normalizeR2AccountId(process.env.R2_ACCOUNT_ID || "");
  const accessKeyId = (process.env.R2_ACCESS_KEY_ID || "").trim();
  const secretAccessKey = (process.env.R2_SECRET_ACCESS_KEY || "").trim();
  const bucketName = (process.env.R2_BUCKET_NAME || "").trim();
  if (!accountId || !accessKeyId || !secretAccessKey || !bucketName) {
    return null;
  }
  return {
    accountId,
    accessKeyId,
    secretAccessKey,
    bucketName,
  };
}

export function isR2Configured(): boolean {
  return getR2Config() !== null;
}

export function sanitizeR2Segment(raw: string, fallback = "item"): string {
  const clean = (raw || "")
    .trim()
    .replace(/\.\./g, "")
    .replace(/[^a-zA-Z0-9._-]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return clean || fallback;
}

export function buildBimsyncR2Key(
  projectId: string,
  buildingId: string,
  packageId: string
): string {
  const p = sanitizeR2Segment(projectId, "project");
  const b = sanitizeR2Segment(buildingId, "building");
  const pkg = sanitizeR2Segment(packageId, `pkg-${Date.now()}`);
  return `bimsync-packages/${p}/${b}/${pkg}.bimsync`;
}

export function buildBimsyncStagingR2Key(projectId: string, buildingId: string, uploadId: string): string {
  return `bimsync-staging/${sanitizeR2Segment(projectId, "project")}/${sanitizeR2Segment(buildingId, "building")}/${uploadId}.bimsync`;
}

export function isValidBimsyncStagingR2Key(key: string, projectId: string, buildingId: string): boolean {
  const prefix = buildBimsyncStagingR2Key(projectId, buildingId, "").slice(0, -".bimsync".length);
  return key.startsWith(prefix) && /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\.bimsync$/.test(key.slice(prefix.length));
}

export function isValidDirectBimsyncUploadKey(key: string, projectId: string, buildingId: string): boolean {
  return isValidBimsyncR2Key(key, projectId, buildingId) && !/^archive-/i.test(key.split("/").at(-1) ?? "");
}

export function buildModelR2Key(
  projectId: string,
  buildingId: string,
  fileName: string
): string {
  const p = sanitizeR2Segment(projectId, "project");
  const b = sanitizeR2Segment(buildingId, "building");
  const f = sanitizeR2Segment(fileName, `model-${Date.now()}.ifc`);
  return `models/${p}/${b}/${f}`;
}

export function isValidBimsyncR2Key(
  storageKey: string,
  projectId: string,
  buildingId: string
): boolean {
  const clean = (storageKey || "").trim();
  if (!clean || clean.includes("..") || clean.includes("\\")) return false;
  const p = sanitizeR2Segment(projectId, "project");
  const b = sanitizeR2Segment(buildingId, "building");
  const prefix = `bimsync-packages/${p}/${b}/`;
  if (!clean.startsWith(prefix) || !clean.toLowerCase().endsWith(".bimsync")) {
    return false;
  }
  const rest = clean.slice(prefix.length);
  return rest.length > ".bimsync".length && !rest.includes("/");
}

export function buildClashReportR2Key(
  projectId: string,
  buildingId: string,
  reportId: string,
  fileName: string
): string {
  const p = sanitizeR2Segment(projectId, "project");
  const b = sanitizeR2Segment(buildingId, "building");
  const r = sanitizeR2Segment(reportId, `rep-${Date.now()}`);
  const f = sanitizeR2Segment(fileName, "clash-report.zip");
  return `clash-reports/${p}/${b}/${r}-${f}`.slice(0, 512);
}

export function isValidClashReportR2Key(
  storageKey: string,
  projectId: string,
  buildingId: string,
  reportId: string,
  fileName: string
): boolean {
  const clean = (storageKey || "").trim();
  if (!clean || clean.includes("..") || clean.includes("\\")) return false;
  return clean === buildClashReportR2Key(projectId, buildingId, reportId, fileName);
}

export function isValidModelR2Key(
  storageKey: string,
  projectId: string,
  buildingId: string,
  fileName: string
): boolean {
  const clean = (storageKey || "").trim();
  if (!clean || clean.includes("..") || clean.includes("\\")) return false;
  return clean === buildModelR2Key(projectId, buildingId, fileName);
}

export interface UploadReceiptPayload {
  scope: "bimsync" | "bimsync_staging" | "model" | "clash_report" | "issue_media";
  projectId: string;
  buildingId: string;
  storageKey: string;
  fileName?: string;
  packageId?: string;
  userId?: string;
  expUtcMs?: number;
}

function getReceiptSigningSecret(secretOverride?: string): string {
  if (secretOverride && secretOverride.trim()) return secretOverride.trim();
  const r2Secret = (process.env.R2_SECRET_ACCESS_KEY || "").trim();
  if (r2Secret) return r2Secret;
  const supaSecret = (process.env.SUPABASE_SERVICE_ROLE_KEY || "").trim();
  if (supaSecret && !supaSecret.includes("YOUR_SUPABASE")) return supaSecret;
  return "bim-local-dev-receipt-secret";
}

function canonicalReceiptString(p: {
  scope: UploadReceiptPayload["scope"];
  projectId: string;
  buildingId: string;
  storageKey: string;
  fileName: string;
  packageId: string;
  expUtcMs: number;
  userId?: string;
}): string {
  return [
    p.scope,
    p.projectId,
    p.buildingId,
    p.storageKey,
    p.fileName,
    p.packageId,
    String(p.expUtcMs),
    ...(p.scope === "bimsync_staging" ? [p.userId || ""] : []),
  ].join("\n");
}

export function signUploadReceipt(
  payload: UploadReceiptPayload,
  secretOverride?: string
): string {
  const expUtcMs =
    typeof payload.expUtcMs === "number" && Number.isFinite(payload.expUtcMs)
      ? Math.floor(payload.expUtcMs)
      : Date.now() + 30 * 60 * 1000;
  const normalized = {
    scope: payload.scope,
    projectId: payload.projectId.trim(),
    buildingId: payload.buildingId.trim(),
    storageKey: payload.storageKey.trim(),
    fileName: (payload.fileName || "").trim(),
    packageId: (payload.packageId || "").trim(),
    userId: payload.userId,
    expUtcMs,
  };
  const sig = createHmac("sha256", getReceiptSigningSecret(secretOverride))
    .update(canonicalReceiptString(normalized), "utf8")
    .digest("hex");
  return `${expUtcMs}.${sig}`;
}

export function verifyUploadReceipt(
  receipt: string,
  expected: {
    scope: UploadReceiptPayload["scope"];
    projectId: string;
    buildingId: string;
    storageKey: string;
    fileName?: string;
    packageId?: string;
    userId?: string;
  },
  secretOverride?: string,
  nowMs?: number
): boolean {
  const raw = (receipt || "").trim();
  const dotIdx = raw.indexOf(".");
  if (dotIdx <= 0) return false;
  const expStr = raw.slice(0, dotIdx);
  const sigHex = raw.slice(dotIdx + 1);
  if (!/^\d+$/.test(expStr) || !/^[0-9a-f]{64}$/i.test(sigHex)) return false;

  const expUtcMs = Number(expStr);
  const currentMs = typeof nowMs === "number" ? nowMs : Date.now();
  if (!Number.isFinite(expUtcMs) || expUtcMs < currentMs) return false;

  const expectedSigHex = createHmac("sha256", getReceiptSigningSecret(secretOverride))
    .update(
      canonicalReceiptString({
        scope: expected.scope,
        projectId: expected.projectId.trim(),
        buildingId: expected.buildingId.trim(),
        storageKey: expected.storageKey.trim(),
        fileName: (expected.fileName || "").trim(),
        packageId: (expected.packageId || "").trim(),
        userId: expected.userId,
        expUtcMs,
      }),
      "utf8"
    )
    .digest("hex");

  const a = Buffer.from(sigHex.toLowerCase(), "utf8");
  const b = Buffer.from(expectedSigHex.toLowerCase(), "utf8");
  return a.length === b.length && timingSafeEqual(a, b);
}

function encodeRfc3986(value: string): string {
  return encodeURIComponent(value).replace(
    /[!'()*]/g,
    (ch) => `%${ch.charCodeAt(0).toString(16).toUpperCase()}`
  );
}

function hmacSha256(key: Buffer | string, data: string): Buffer {
  return createHmac("sha256", key).update(data, "utf8").digest();
}

function sha256Hex(data: string): string {
  return createHash("sha256").update(data, "utf8").digest("hex");
}

export function createR2PresignedUrl(params: {
  method: "GET" | "PUT" | "HEAD" | "DELETE";
  key: string;
  expiresInSeconds?: number;
  config?: R2Config | null;
  nowDate?: Date;
  list?: { prefix: string; continuationToken?: string };
}): string | null {
  const cfg = params.config ?? getR2Config();
  if (!cfg) return null;

  const expires = Math.max(60, Math.min(604800, Math.floor(params.expiresInSeconds ?? 900)));
  const now = params.nowDate ?? new Date();
  const amzDate = now.toISOString().replace(/[:-]|\.\d{3}/g, "");
  const dateStamp = amzDate.slice(0, 8);

  const host = `${cfg.accountId}.r2.cloudflarestorage.com`;
  const credentialScope = `${dateStamp}/auto/s3/aws4_request`;

  const cleanKeySegments = (params.key || "")
    .split("/")
    .map((s) => s.trim())
    .filter((s) => Boolean(s) && s !== "." && s !== "..")
    .map(encodeRfc3986);

  const canonicalUri =
    cleanKeySegments.length > 0
      ? `/${encodeRfc3986(cfg.bucketName)}/${cleanKeySegments.join("/")}`
      : `/${encodeRfc3986(cfg.bucketName)}`;

  const queryPairs: Array<[string, string]> = [
    ["X-Amz-Algorithm", "AWS4-HMAC-SHA256"],
    ["X-Amz-Credential", `${cfg.accessKeyId}/${credentialScope}`],
    ["X-Amz-Date", amzDate],
    ["X-Amz-Expires", String(expires)],
    ["X-Amz-SignedHeaders", "host"],
  ];
  if (params.list) {
    queryPairs.push(["list-type", "2"], ["prefix", params.list.prefix]);
    if (params.list.continuationToken) queryPairs.push(["continuation-token", params.list.continuationToken]);
  }
  queryPairs.sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0);

  const canonicalQueryString = queryPairs
    .map(([k, v]) => `${encodeRfc3986(k)}=${encodeRfc3986(v)}`)
    .join("&");

  const canonicalHeaders = `host:${host}\n`;
  const signedHeaders = "host";
  const payloadHash = "UNSIGNED-PAYLOAD";

  const canonicalRequest = [
    params.method,
    canonicalUri,
    canonicalQueryString,
    canonicalHeaders,
    signedHeaders,
    payloadHash,
  ].join("\n");

  const stringToSign = [
    "AWS4-HMAC-SHA256",
    amzDate,
    credentialScope,
    sha256Hex(canonicalRequest),
  ].join("\n");

  const kDate = hmacSha256(`AWS4${cfg.secretAccessKey}`, dateStamp);
  const kRegion = hmacSha256(kDate, "auto");
  const kService = hmacSha256(kRegion, "s3");
  const kSigning = hmacSha256(kService, "aws4_request");
  const signature = createHmac("sha256", kSigning)
    .update(stringToSign, "utf8")
    .digest("hex");

  return `https://${host}${canonicalUri}?${canonicalQueryString}&X-Amz-Signature=${signature}`;
}

export interface IssueMediaTokenScope {
  projectId: string;
  buildingId: string;
  issueId: string;
  mediaId: string;
  pkgId: string;
  path: string;
  kind: "image" | "attachment";
  fileName?: string;
  sha256?: string;
}

export const ISSUE_MEDIA_TOKEN_TTL_SECONDS = 3600;

export function buildContentAddressedMediaR2Key(projectId: string, sha256: string, ext: string): string {
  const extension = ext.replace(/^\./, "").toLowerCase();
  if (!projectId.trim() || !/^[a-f0-9]{64}$/i.test(sha256) || !/^[a-z0-9]{1,10}$/.test(extension)) {
    throw new Error("Invalid project, SHA-256 digest, or media extension.");
  }
  return `media/${sanitizeR2Segment(projectId)}/${sha256.toLowerCase()}.${extension}`;
}

export function isValidContentAddressedMediaR2Key(key: string, projectId: string): boolean {
  const prefix = `media/${sanitizeR2Segment(projectId)}/`;
  return Boolean(projectId.trim()) && key.startsWith(prefix) && /^[a-f0-9]{64}\.[a-z0-9]{1,10}$/.test(key.slice(prefix.length));
}

function issueMediaPrefix(projectId: string, buildingId?: string): string {
  return `media/${sanitizeR2Segment(projectId)}/${buildingId ? `${sanitizeR2Segment(buildingId)}/` : ""}`;
}

export function buildIssueMediaR2Key(scope: IssueMediaTokenScope): string {
  const version = sha256Hex(JSON.stringify([scope.issueId, scope.mediaId, scope.pkgId, scope.path, scope.kind])).slice(0, 24);
  const extension = /\.([a-z0-9]{1,10})$/i.exec(scope.path)?.[1].toLowerCase() ?? "bin";
  return `${issueMediaPrefix(scope.projectId, scope.buildingId)}${sanitizeR2Segment(scope.issueId)}/${sanitizeR2Segment(scope.mediaId)}-${version}.${extension}`;
}

export function isValidIssueMediaR2Key(key: string, projectId: string, buildingId: string): boolean {
  const prefix = issueMediaPrefix(projectId, buildingId);
  return key.startsWith(prefix) && /^[a-z0-9_-]+\/[a-z0-9_-]+\.[a-z0-9]{1,10}$/i.test(key.slice(prefix.length));
}

function issueMediaSecret(override?: string): string {
  return override || process.env.ISSUE_MEDIA_SIGNING_SECRET || process.env.SUPABASE_SERVICE_ROLE_KEY || process.env.R2_SECRET_ACCESS_KEY || "";
}

export function signIssueMediaToken(scope: IssueMediaTokenScope, exp: number, override?: string): string {
  const secret = issueMediaSecret(override);
  if (!secret || (scope.sha256 !== undefined && !/^[a-f0-9]{64}$/.test(scope.sha256))) return "";
  const fields = [scope.projectId, scope.buildingId, scope.issueId, scope.mediaId, scope.pkgId, scope.path, scope.kind, scope.fileName || "", exp];
  if (scope.sha256) fields.push(scope.sha256);
  return createHmac("sha256", secret).update(scope.sha256 ? "issue-media-v2\n" : "issue-media-v1\n")
    .update(JSON.stringify(fields)).digest("hex");
}

export function verifyIssueMediaToken(scope: IssueMediaTokenScope, exp: number, sig: string, nowSeconds = Date.now() / 1000, override?: string): boolean {
  if (!Number.isSafeInteger(exp) || exp <= nowSeconds || exp > nowSeconds + ISSUE_MEDIA_TOKEN_TTL_SECONDS || !/^[0-9a-f]{64}$/.test(sig)) return false;
  const expected = signIssueMediaToken(scope, exp, override);
  return Boolean(expected) && timingSafeEqual(Buffer.from(expected, "hex"), Buffer.from(sig, "hex"));
}

export async function putR2ObjectBytes(key: string, bytes: Uint8Array, contentType: string, disposition?: string): Promise<boolean> {
  const url = createR2PresignedUrl({ method: "PUT", key, expiresInSeconds: 180 });
  if (!url) return false;
  const response = await fetch(url, {
    method: "PUT",
    headers: { "Content-Type": contentType, ...(disposition ? { "Content-Disposition": disposition } : {}) },
    body: new Uint8Array(bytes),
    signal: AbortSignal.timeout(15000),
  });
  return response.ok;
}

export async function listIssueMediaR2Keys(projectId: string, buildingId?: string): Promise<string[]> {
  if (!isR2Configured()) return [];
  const prefix = issueMediaPrefix(projectId, buildingId);
  const parser = new XMLParser({ parseTagValue: false, isArray: (name) => name === "Contents" });
  const keys: string[] = [];
  let continuationToken: string | undefined;
  do {
    const url = createR2PresignedUrl({ method: "GET", key: "", list: { prefix, continuationToken } });
    if (!url) break;
    const res = await fetch(url, { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!res.ok) throw new Error(`Could not list issue media in R2 (HTTP ${res.status}).`);
    const result = parser.parse(await res.text())?.ListBucketResult;
    if (!result) throw new Error("Invalid R2 object list response.");
    for (const item of result.Contents ?? []) {
      if (typeof item.Key === "string" && item.Key.startsWith(prefix)) keys.push(item.Key);
    }
    const next = result.NextContinuationToken;
    if (result.IsTruncated === "true" && (!next || next === continuationToken)) throw new Error("Incomplete issue media list from R2.");
    continuationToken = next;
  } while (continuationToken);
  return keys;
}

export async function verifyR2Connection(configOverride?: R2Config | null): Promise<{
  configured: boolean;
  ok: boolean;
  bucket: string | null;
  status?: number;
  error?: string;
}> {
  const cfg = configOverride ?? getR2Config();
  if (!cfg) {
    return { configured: false, ok: false, bucket: null, error: "R2 env vars missing." };
  }
  const headUrl = createR2PresignedUrl({
    method: "HEAD",
    key: "",
    expiresInSeconds: 120,
    config: cfg,
  });
  if (!headUrl) {
    return { configured: false, ok: false, bucket: cfg.bucketName, error: "Failed to sign URL." };
  }
  try {
    const res = await fetch(headUrl, { method: "HEAD", cache: "no-store", signal: AbortSignal.timeout(3500) });
    return {
      configured: true,
      ok: res.ok,
      bucket: cfg.bucketName,
      status: res.status,
      ...(res.ok ? {} : { error: `HTTP ${res.status}` }),
    };
  } catch (err) {
    return {
      configured: true,
      ok: false,
      bucket: cfg.bucketName,
      error: err instanceof Error ? err.message : "Network error contacting R2.",
    };
  }
}

export async function verifyR2ObjectExists(
  key: string,
  configOverride?: R2Config | null
): Promise<{
  ok: boolean;
  status?: number;
  contentLength?: number;
  error?: string;
}> {
  const cleanKey = (key || "").trim();
  if (!cleanKey) {
    return { ok: false, status: 400, error: "Empty R2 object key." };
  }
  const cfg = configOverride ?? getR2Config();
  if (!cfg) {
    return { ok: false, status: 503, error: "R2 storage is not configured." };
  }
  const headUrl = createR2PresignedUrl({
    method: "HEAD",
    key: cleanKey,
    expiresInSeconds: 120,
    config: cfg,
  });
  if (!headUrl) {
    return { ok: false, status: 500, error: "Failed to sign R2 HEAD URL." };
  }
  try {
    const res = await fetch(headUrl, { method: "HEAD", cache: "no-store", signal: AbortSignal.timeout(3500) });
    const rawLen = res.headers.get("content-length");
    const parsedLen = rawLen != null && /^\d+$/.test(rawLen) ? Number(rawLen) : undefined;
    return {
      ok: res.ok,
      status: res.status,
      ...(typeof parsedLen === "number" ? { contentLength: parsedLen } : {}),
      ...(res.ok ? {} : { error: `R2 object check failed (HTTP ${res.status})` }),
    };
  } catch (err) {
    return {
      ok: false,
      status: 502,
      error: err instanceof Error ? err.message : "Network error checking R2 object.",
    };
  }
}

export async function deleteR2Object(
  key: string,
  configOverride?: R2Config | null
): Promise<{
  ok: boolean;
  status?: number;
  error?: string;
}> {
  const cleanKey = (key || "").trim();
  if (!cleanKey) {
    return { ok: false, status: 400, error: "Empty R2 object key." };
  }
  const cfg = configOverride ?? getR2Config();
  if (!cfg) {
    return { ok: false, status: 503, error: "R2 storage is not configured." };
  }
  const deleteUrl = createR2PresignedUrl({
    method: "DELETE",
    key: cleanKey,
    expiresInSeconds: 120,
    config: cfg,
  });
  if (!deleteUrl) {
    return { ok: false, status: 500, error: "Failed to sign R2 DELETE URL." };
  }
  try {
    const res = await fetch(deleteUrl, { method: "DELETE", cache: "no-store", signal: AbortSignal.timeout(5000) });
    const ok = res.ok || res.status === 204 || res.status === 404;
    return {
      ok,
      status: res.status,
      ...(ok ? {} : { error: `R2 object delete failed (HTTP ${res.status})` }),
    };
  } catch (err) {
    return {
      ok: false,
      status: 502,
      error: err instanceof Error ? err.message : "Network error deleting R2 object.",
    };
  }
}

export async function deleteR2Objects(
  keys: string[],
  configOverride?: R2Config | null
): Promise<{ deletedCount: number; failedKeys: string[] }> {
  const uniqueKeys = Array.from(
    new Set(keys.map((k) => (k || "").trim()).filter(Boolean))
  );
  if (uniqueKeys.length === 0) {
    return { deletedCount: 0, failedKeys: [] };
  }

  const cfg = configOverride ?? getR2Config();
  if (!cfg) {
    return { deletedCount: 0, failedKeys: uniqueKeys };
  }

  let deletedCount = 0;
  const failedKeys: string[] = [];
  const batchSize = 6;
  for (let i = 0; i < uniqueKeys.length; i += batchSize) {
    const batch = uniqueKeys.slice(i, i + batchSize);
    const results = await Promise.all(
      batch.map(async (k) => ({ key: k, res: await deleteR2Object(k, cfg) }))
    );
    for (const item of results) {
      if (item.res.ok) deletedCount++;
      else failedKeys.push(item.key);
    }
  }
  return { deletedCount, failedKeys };
}
