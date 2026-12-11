"use client";

import { useCallback, useEffect, useRef, useState, type ImgHTMLAttributes } from "react";
import { ImageOff } from "lucide-react";
import { portalAuthFetch } from "@/lib/auth-fetch";
import { authorizedIssueMediaUrlFromSource, fetchAuthorizedMediaObjectUrl, resolveMediaRetryState } from "@/lib/issue-media-client";

type IssueMediaImageProps = Omit<ImgHTMLAttributes<HTMLImageElement>, "src" | "alt" | "onError"> & {
  src?: string;
  alt: string;
  lang: "th" | "en";
  accessToken?: string | null;
  compact?: boolean;
};

export function IssueMediaImage(props: IssueMediaImageProps) {
  return <ImageRequest key={JSON.stringify([props.src, Boolean(props.accessToken)])} {...props} />;
}

function ImageRequest({ src, alt, lang, accessToken, compact, className, onLoad, ...imgProps }: IssueMediaImageProps) {
  const [objectUrl, setObjectUrl] = useState<string>();
  const [failed, setFailed] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const attempts = useRef(0);
  const failedSources = useRef(new Set<string>());
  const request = useRef<AbortController | null>(null);
  const allocatedUrl = useRef<string | null>(null);
  const currentSrc = objectUrl ?? src;
  useEffect(() => () => {
    request.current?.abort();
    if (allocatedUrl.current) URL.revokeObjectURL(allocatedUrl.current);
  }, []);

  const handleError = useCallback(async (failedSource: string) => {
    if (request.current || failedSources.current.has(failedSource)) return;
    failedSources.current.add(failedSource);
    const next = resolveMediaRetryState({
      attempts: attempts.current, authorizedUrl: authorizedIssueMediaUrlFromSource(src), hasAccessToken: Boolean(accessToken),
    });
    if (next.status === "failed" || !accessToken) {
      setFailed(true);
      if (allocatedUrl.current) {
        URL.revokeObjectURL(allocatedUrl.current);
        allocatedUrl.current = null;
      }
      return;
    }
    attempts.current = next.attempts;
    setLoaded(false);
    const abort = new AbortController();
    request.current = abort;
    try {
      const url = await fetchAuthorizedMediaObjectUrl(
        next.url,
        accessToken,
        abort.signal,
        (input, init) => portalAuthFetch(input, init, { mode: "background" })
      );
      if (abort.signal.aborted) {
        URL.revokeObjectURL(url);
        return;
      }
      allocatedUrl.current = url;
      setObjectUrl(url);
    } catch {
      if (!abort.signal.aborted) setFailed(true);
    } finally {
      if (request.current === abort) request.current = null;
    }
  }, [accessToken, src]);

  const checkCachedImage = useCallback((node: HTMLImageElement | null) => {
    if (!node?.complete) return;
    if (node.naturalWidth > 0) setLoaded(true);
    else if (currentSrc) queueMicrotask(() => { if (node.isConnected) void handleError(currentSrc); });
  }, [currentSrc, handleError]);

  if (!currentSrc || failed) {
    if (compact) {
      return (
        <span role="status" aria-label={alt}
          className={`${className ?? ""} flex items-center justify-center bg-bim-surfaceAlt text-bim-ink3`}>
          <ImageOff size={14} aria-hidden="true" className="shrink-0" />
        </span>
      );
    }
    return (
      <span role="status" aria-label={alt}
        className={`${className ?? ""} flex min-h-8 items-center justify-center gap-1.5 overflow-hidden rounded bg-bim-surfaceAlt px-1.5 text-center text-[10px] text-bim-ink2`}>
        <ImageOff size={14} aria-hidden="true" className="shrink-0" />
        <span>{lang === "th" ? "โหลดรูปไม่สำเร็จ" : "Image unavailable"}</span>
      </span>
    );
  }
  return (
    // eslint-disable-next-line @next/next/no-img-element -- retry can render a local object URL
    <img {...imgProps} ref={checkCachedImage} src={currentSrc} alt={alt} decoding="async"
      className={`${className ?? ""} ${!loaded && !currentSrc.startsWith("data:") ? "bg-bim-surfaceAlt motion-safe:animate-pulse" : ""}`}
      onLoad={(event) => { setLoaded(true); onLoad?.(event); }}
      onError={() => { void handleError(currentSrc); }}
    />
  );
}
