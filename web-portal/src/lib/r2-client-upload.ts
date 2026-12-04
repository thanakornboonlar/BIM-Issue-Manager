export type CloudUploadStage = "presign" | "uploading" | "saving";
export type IfcUploadStage = "preflight" | CloudUploadStage;

export interface CloudUploadProgress {
  stage: CloudUploadStage;
  loadedBytes: number;
  totalBytes: number;
  percent: number;
}

export interface IfcUploadProgressInfo {
  stage: IfcUploadStage;
  fileName: string;
  fileIndex: number;
  fileCount: number;
  loadedBytes: number;
  totalBytes: number;
  percent: number;
}

/**
 * Returns an integer percentage clamped to 0..100 for progress bars.
 */
export function computeUploadPercent(loadedBytes: number, totalBytes: number): number {
  if (!Number.isFinite(loadedBytes) || !Number.isFinite(totalBytes) || totalBytes <= 0) {
    return 0;
  }
  const pct = Math.round((loadedBytes / totalBytes) * 100);
  if (!Number.isFinite(pct)) return 0;
  return Math.max(0, Math.min(100, pct));
}

/**
 * Formats byte size as MB with 1 decimal place (e.g., "23.3 MB").
 */
export function formatUploadMb(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return "0.0 MB";
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

/**
 * Formats loaded vs total upload bytes as "11.2 MB / 23.3 MB".
 */
export function formatUploadProgressLabel(loadedBytes: number, totalBytes: number): string {
  return `${formatUploadMb(loadedBytes)} / ${formatUploadMb(totalBytes)}`;
}

/**
 * Uploads a Blob/File to a presigned PUT URL while emitting upload byte progress via XMLHttpRequest.
 * Falls back to fetch when XMLHttpRequest is unavailable (e.g. non-DOM test environments).
 */
export async function uploadFileToPresignedUrl(
  url: string,
  file: Blob,
  onProgress?: (p: { loadedBytes: number; totalBytes: number; percent: number }) => void
): Promise<{ ok: boolean; status: number }> {
  if (typeof XMLHttpRequest === "undefined") {
    onProgress?.({ loadedBytes: 0, totalBytes: file.size, percent: 0 });
    const res = await fetch(url, { method: "PUT", body: file });
    if (res.ok) {
      onProgress?.({ loadedBytes: file.size, totalBytes: file.size, percent: 100 });
    }
    return { ok: res.ok, status: res.status };
  }

  return await new Promise<{ ok: boolean; status: number }>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open("PUT", url, true);

    if (xhr.upload) {
      xhr.upload.onprogress = (e) => {
        const total = e.lengthComputable && e.total > 0 ? e.total : file.size;
        const loaded = Math.min(e.loaded, total || e.loaded);
        onProgress?.({
          loadedBytes: loaded,
          totalBytes: total,
          percent: computeUploadPercent(loaded, total),
        });
      };
    }

    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        onProgress?.({
          loadedBytes: file.size,
          totalBytes: file.size,
          percent: 100,
        });
        resolve({ ok: true, status: xhr.status });
      } else {
        resolve({ ok: false, status: xhr.status });
      }
    };

    xhr.onerror = () => {
      reject(
        new Error(
          "Network error while uploading to Cloudflare R2 (check internet connection or R2 CORS policy)."
        )
      );
    };

    xhr.onabort = () => {
      reject(
        new Error(
          "Upload to Cloudflare R2 was aborted before completing."
        )
      );
    };

    xhr.send(file);
  });
}
