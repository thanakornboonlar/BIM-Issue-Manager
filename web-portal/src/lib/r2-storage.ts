import { createHash, createHmac } from "node:crypto";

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
  queryPairs.sort((a, b) => a[0].localeCompare(b[0]));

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
    const res = await fetch(headUrl, { method: "HEAD", cache: "no-store" });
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
