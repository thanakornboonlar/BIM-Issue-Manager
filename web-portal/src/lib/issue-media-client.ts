import { mapWithConcurrency } from "./building-issue-cache";
import type { BimIssueModel, IssueImageEntry, IssueMediaReference } from "./types";

export function issueMediaSource(media?: IssueMediaReference | null): string | undefined {
  return media?.dataUrl || media?.mediaUrl;
}

export function pickIssueBeforeThumbnail(
  images?: readonly IssueImageEntry[] | null
): IssueImageEntry | null {
  if (!images?.length) return null;
  const withSrc = images
    .filter((img) => Boolean(issueMediaSource(img)))
    .sort((a, b) => a.displayOrder - b.displayOrder);
  if (withSrc.length === 0) return null;
  const before = withSrc.find((img) => img.imageRole === "Before");
  if (before) return before;
  return withSrc.find((img) => img.imageRole !== "After") ?? null;
}

function imageRoleSortRank(role?: string | null): number {
  if (role === "Before") return 0;
  if (role === "After") return 1;
  return 2;
}

export function sortIssueImagesBeforeFirst<
  T extends Pick<IssueImageEntry, "imageRole" | "displayOrder">
>(images?: readonly T[] | null): T[] {
  if (!images?.length) return [];
  return [...images].sort((a, b) => {
    const rankDiff = imageRoleSortRank(a.imageRole) - imageRoleSortRank(b.imageRole);
    if (rankDiff !== 0) return rankDiff;
    return (a.displayOrder ?? 0) - (b.displayOrder ?? 0);
  });
}

type MediaKind = "image" | "attachment";
type MediaScope = { projectId: string; buildingId: string };
const mediaEndpoint = "/api/issues/media";

export function buildAuthorizedIssueMediaUrl(scope: MediaScope, issueId: string, mediaId: string, kind: MediaKind): string {
  return `${mediaEndpoint}?${new URLSearchParams({ ...scope, issueId, mediaId, kind })}`;
}

export function buildProxiedIssueMediaUrl(src: string): string {
  if (!src.startsWith(mediaEndpoint + "?")) return src;
  const query = new URLSearchParams(src.slice(mediaEndpoint.length + 1));
  if (query.get("proxy") !== "1") query.set("proxy", "1");
  return `${mediaEndpoint}?${query}`;
}

export function authorizedIssueMediaUrlFromSource(src?: string): string | null {
  if (!src?.startsWith(mediaEndpoint + "?")) return null;
  const source = new URLSearchParams(src.slice(mediaEndpoint.length + 1));
  const projectId = source.get("projectId");
  const buildingId = source.get("buildingId");
  const issueId = source.get("issueId");
  const mediaId = source.get("mediaId");
  const kind = source.get("kind");
  if (!projectId || !buildingId || !issueId || !mediaId || (kind !== "image" && kind !== "attachment")) return null;
  return buildAuthorizedIssueMediaUrl({ projectId, buildingId }, issueId, mediaId, kind);
}

export function resolveMediaRetryState(params: { attempts: number; authorizedUrl: string | null; hasAccessToken: boolean }) {
  if (params.attempts >= 1 || !params.hasAccessToken || !params.authorizedUrl)
    return { status: "failed" as const, attempts: params.attempts };
  return { status: "retry" as const, attempts: params.attempts + 1, url: params.authorizedUrl };
}

async function fetchAuthorizedMedia(
  authorizedUrl: string,
  accessToken: string,
  signal?: AbortSignal,
  fetcher: typeof fetch = fetch
): Promise<Response> {
  if (!authorizedUrl.startsWith(mediaEndpoint + "?") || authorizedIssueMediaUrlFromSource(authorizedUrl) !== authorizedUrl) {
    throw new Error("Invalid authorized issue media URL.");
  }
  return fetcher(authorizedUrl, { headers: { Authorization: `Bearer ${accessToken}` }, cache: "no-store", signal });
}

export async function fetchAuthorizedMediaObjectUrl(
  authorizedUrl: string,
  accessToken: string,
  signal?: AbortSignal,
  fetcher: typeof fetch = fetch
): Promise<string> {
  const response = await fetchAuthorizedMedia(authorizedUrl, accessToken, signal, fetcher);
  if (!response.ok) throw new Error(`Failed to download issue media (HTTP ${response.status}).`);
  const file = await response.blob();
  signal?.throwIfAborted();
  return URL.createObjectURL(file);
}

export async function hydrateIssueMediaDataUrls(
  issues: BimIssueModel[],
  options: { imagesOnly?: boolean; accessToken?: string | null; fetcher?: typeof fetch } = {},
): Promise<BimIssueModel[]> {
  const result = issues.map((issue) => ({
    ...issue,
    images: issue.images.map((image) => ({ ...image })),
    attachments: issue.attachments?.map((attachment) => ({ ...attachment })),
  }));
  const fetcher = options.fetcher ?? fetch;
  const media = result.flatMap((issue) => [...issue.images, ...(options.imagesOnly ? [] : issue.attachments ?? [])]);
  await mapWithConcurrency(media, 6, async (item) => {
    if (item.dataUrl || !item.mediaUrl) return;
    let response = await fetcher(buildProxiedIssueMediaUrl(item.mediaUrl), { cache: "no-store" });
    if (!response.ok && options.accessToken && (response.status === 401 || response.status === 403)) {
      const authorizedUrl = authorizedIssueMediaUrlFromSource(item.mediaUrl);
      if (authorizedUrl) response = await fetchAuthorizedMedia(authorizedUrl, options.accessToken, undefined, fetcher);
    }
    if (!response.ok) throw new Error(`Failed to download issue media (HTTP ${response.status}).`);
    const blob = await response.blob();
    item.dataUrl = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result));
      reader.onerror = () => reject(reader.error);
      reader.readAsDataURL(blob);
    });
  });
  return result;
}
