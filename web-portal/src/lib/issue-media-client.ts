import { mapWithConcurrency } from "./building-issue-cache";
import type { BimIssueModel, IssueMediaReference } from "./types";

export function issueMediaSource(media?: IssueMediaReference | null): string | undefined {
  return media?.dataUrl || media?.mediaUrl;
}

export async function hydrateIssueMediaDataUrls(
  issues: BimIssueModel[],
  options: { imagesOnly?: boolean } = {},
): Promise<BimIssueModel[]> {
  const result = issues.map((issue) => ({
    ...issue,
    images: issue.images.map((image) => ({ ...image })),
    attachments: issue.attachments?.map((attachment) => ({ ...attachment })),
  }));
  const media = result.flatMap((issue) => [...issue.images, ...(options.imagesOnly ? [] : issue.attachments ?? [])]);
  await mapWithConcurrency(media, 6, async (item) => {
    if (item.dataUrl || !item.mediaUrl) return;
    const response = await fetch(item.mediaUrl);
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
