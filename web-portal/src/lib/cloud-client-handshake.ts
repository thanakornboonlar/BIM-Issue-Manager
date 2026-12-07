type UpdateStatus = "up_to_date" | "update_recommended" | "update_required";
type Version = [number, number, number, number];
type HandshakeInput = { clientVersion?: string | null; schemaVersion?: string | number | null; hostApp?: string | null };
type HandshakeConfig = Partial<Record<
  "BIM_MIN_CLIENT_VERSION" | "BIM_LATEST_CLIENT_VERSION" | "BIM_MIN_SCHEMA_VERSION" | "BIM_LATEST_SCHEMA_VERSION" | "BIM_CLIENT_DOWNLOAD_URL",
  string
>>;

// Synced with BIMIssueManager.AddIn.csproj <Version> and IssueDatabase.CurrentSchemaVersion on every release.
export const DEFAULT_LATEST_CLIENT_VERSION = "3.11.0.2";
export const DEFAULT_LATEST_SCHEMA_VERSION = "21";

const unspecifiedVersion: Version = [0, 0, 0, 0];

function parseVersion(value?: string | null): Version | null {
  if (!/^\d{1,10}(\.\d{1,10}){3}$/.test(value?.trim() ?? "")) return null;
  const parts = value!.trim().split(".").map(Number);
  return parts.every((part) => part <= 2147483647) ? parts as Version : null;
}

function compareVersions(a: Version, b: Version): number {
  for (let index = 0; index < a.length; index++) {
    if (a[index] !== b[index]) return Math.sign(a[index] - b[index]);
  }
  return 0;
}

function parseSchema(value?: string | number | null): number | null {
  const text = String(value ?? "").trim();
  if (!/^\d{1,10}$/.test(text)) return null;
  const schema = Number(text);
  return schema > 0 && schema <= 2147483647 ? schema : null;
}

function downloadUrl(value?: string): string | null {
  try {
    const url = new URL(value ?? "");
    return url.protocol === "https:" && !url.username && !url.password ? url.href : null;
  } catch { return null; }
}

export function evaluateClientHandshake(input: HandshakeInput, config: HandshakeConfig = {}) {
  const minimum = parseVersion(config.BIM_MIN_CLIENT_VERSION) ?? unspecifiedVersion;
  const configuredLatest = parseVersion(config.BIM_LATEST_CLIENT_VERSION) ?? minimum;
  const latest = compareVersions(configuredLatest, minimum) >= 0 ? configuredLatest : minimum;
  const minSupportedSchemaVersion = parseSchema(config.BIM_MIN_SCHEMA_VERSION) ?? 0;
  const latestSchemaVersion = Math.max(parseSchema(config.BIM_LATEST_SCHEMA_VERSION) ?? 0, minSupportedSchemaVersion);
  const client = parseVersion(input.clientVersion);
  const schema = parseSchema(input.schemaVersion);
  const clientUpdateStatus: UpdateStatus =
    (client && compareVersions(client, minimum) < 0) || (schema !== null && schema < minSupportedSchemaVersion)
      ? "update_required"
      : (client && compareVersions(client, latest) < 0) || (schema !== null && schema < latestSchemaVersion)
        ? "update_recommended" : "up_to_date";
  const host = input.hostApp?.trim().toLowerCase();
  const addIn = host === "navisworks" ? "Navisworks" : host === "revit" ? "Revit" : "Desktop";
  const clientUpdateMessage = clientUpdateStatus === "update_required"
    ? `Update the ${addIn} add-in to meet the portal's minimum client and schema versions.`
    : clientUpdateStatus === "update_recommended" ? `A newer ${addIn} add-in or schema version is available.` : null;
  return {
    minSupportedClientVersion: minimum.join("."),
    latestClientVersion: latest.join("."),
    minSupportedSchemaVersion,
    latestSchemaVersion,
    clientUpdateStatus,
    clientUpdateMessage,
    clientDownloadUrl: downloadUrl(config.BIM_CLIENT_DOWNLOAD_URL),
  };
}

export function readClientHandshake(headers: Headers) {
  return evaluateClientHandshake({
    clientVersion: headers.get("X-BIM-Client-Version"),
    schemaVersion: headers.get("X-BIM-Schema-Version"),
    hostApp: headers.get("X-BIM-Client-Host"),
  }, {
    BIM_MIN_CLIENT_VERSION: process.env.BIM_MIN_CLIENT_VERSION,
    BIM_LATEST_CLIENT_VERSION: process.env.BIM_LATEST_CLIENT_VERSION?.trim() || DEFAULT_LATEST_CLIENT_VERSION,
    BIM_MIN_SCHEMA_VERSION: process.env.BIM_MIN_SCHEMA_VERSION,
    BIM_LATEST_SCHEMA_VERSION: process.env.BIM_LATEST_SCHEMA_VERSION?.trim() || DEFAULT_LATEST_SCHEMA_VERSION,
    BIM_CLIENT_DOWNLOAD_URL: process.env.BIM_CLIENT_DOWNLOAD_URL,
  });
}
