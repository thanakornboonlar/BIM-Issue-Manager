export type AuthFetchMode = "interactive" | "background";

export interface AuthFetchOptions {
  mode?: AuthFetchMode;
  skipAuthHeader?: boolean;
}

export interface AuthAccountIdentity {
  id?: string | null;
  email?: string | null;
}

export const REAUTH_BROADCAST_CHANNEL = "bim_portal_reauth";

export interface ReAuthPopupMessage {
  type: "bim_reauth_complete";
  ok: boolean;
  error?: string;
}

export type ReAuthResolution =
  | { status: "authenticated"; accessToken: string }
  | { status: "cancelled" };

export interface AuthFetchControllerConfig {
  fetchImpl?: typeof fetch;
  getAccessToken: () => string | null;
  refreshAccessToken: () => Promise<string | null>;
  onReAuthRequired: (reason: string) => void;
  isAuthActive?: () => boolean;
}

export interface AuthFetchController {
  authFetch: (
    input: RequestInfo | URL,
    init?: RequestInit,
    options?: AuthFetchOptions
  ) => Promise<Response>;
  resolveReAuth: (newAccessToken: string) => void;
  cancelReAuth: () => void;
  hasPendingReAuth: () => boolean;
}

export function isSameAuthenticatedAccount(
  prev: AuthAccountIdentity | null | undefined,
  next: AuthAccountIdentity | null | undefined
): boolean {
  const prevId = String(prev?.id ?? "").trim();
  const nextId = String(next?.id ?? "").trim();
  const prevEmail = String(prev?.email ?? "").trim().toLowerCase();
  const nextEmail = String(next?.email ?? "").trim().toLowerCase();
  if (!prevId || !nextId || !prevEmail || !nextEmail) return false;
  return prevId === nextId && prevEmail === nextEmail;
}

export function withBearerHeader(
  headers: HeadersInit | undefined,
  accessToken: string | null | undefined
): Headers {
  const nextHeaders = new Headers(headers);
  const cleanToken = String(accessToken ?? "").trim();
  if (cleanToken) {
    nextHeaders.set("Authorization", `Bearer ${cleanToken}`);
  }
  return nextHeaders;
}

function buildInitWithToken(
  input: RequestInfo | URL,
  init: RequestInit | undefined,
  token: string | null | undefined,
  skipAuthHeader?: boolean
): RequestInit | undefined {
  if (skipAuthHeader || !token) return init;
  const baseHeaders =
    init?.headers ??
    (typeof Request !== "undefined" && input instanceof Request ? input.headers : undefined);
  return {
    ...(init ?? {}),
    headers: withBearerHeader(baseHeaders, token),
  };
}

function raceWithAbort<T>(promise: Promise<T>, signal?: AbortSignal | null): Promise<T> {
  if (!signal) return promise;
  if (signal.aborted) {
    return Promise.reject(new DOMException("Aborted", "AbortError"));
  }
  return new Promise<T>((resolve, reject) => {
    const onAbort = () => {
      reject(new DOMException("Aborted", "AbortError"));
    };
    signal.addEventListener("abort", onAbort, { once: true });
    promise.then(
      (val) => {
        signal.removeEventListener("abort", onAbort);
        resolve(val);
      },
      (err) => {
        signal.removeEventListener("abort", onAbort);
        reject(err);
      }
    );
  });
}

export function createAuthFetchController(
  config: AuthFetchControllerConfig
): AuthFetchController {
  const callFetch: typeof fetch =
    config.fetchImpl ?? ((...args) => globalThis.fetch(...args));

  let inFlightRefresh: Promise<string | null> | null = null;
  let pendingReAuth: {
    promise: Promise<ReAuthResolution>;
    resolve: (res: ReAuthResolution) => void;
  } | null = null;

  const ensurePendingReAuthPromise = (): Promise<ReAuthResolution> => {
    if (!pendingReAuth) {
      let resolver!: (res: ReAuthResolution) => void;
      const promise = new Promise<ReAuthResolution>((resolve) => {
        resolver = resolve;
      });
      pendingReAuth = { promise, resolve: resolver };
    }
    return pendingReAuth.promise;
  };

  const triggerSingleFlightRefresh = (): Promise<string | null> => {
    if (!inFlightRefresh) {
      inFlightRefresh = Promise.resolve()
        .then(() => config.refreshAccessToken())
        .catch(() => null)
        .finally(() => {
          inFlightRefresh = null;
        });
    }
    return inFlightRefresh;
  };

  const authFetch = async (
    input: RequestInfo | URL,
    init?: RequestInit,
    options?: AuthFetchOptions
  ): Promise<Response> => {
    if (config.isAuthActive && !config.isAuthActive()) {
      return callFetch(input, init);
    }

    const mode: AuthFetchMode = options?.mode ?? "interactive";
    const initialToken = config.getAccessToken();
    const firstRes = await callFetch(
      input,
      buildInitWithToken(input, init, initialToken, options?.skipAuthHeader)
    );

    if (firstRes.status !== 401) {
      return firstRes;
    }

    let failedRes = firstRes;
    const refreshedToken = await triggerSingleFlightRefresh();
    if (refreshedToken && refreshedToken !== initialToken) {
      const retryRes = await callFetch(
        input,
        buildInitWithToken(input, init, refreshedToken, options?.skipAuthHeader)
      );
      if (retryRes.status !== 401) {
        return retryRes;
      }
      failedRes = retryRes;
    }

    config.onReAuthRequired("session_expired");

    if (mode === "background") {
      return failedRes;
    }

    const resolution = await raceWithAbort(ensurePendingReAuthPromise(), init?.signal);
    if (resolution.status === "cancelled") {
      return failedRes;
    }

    return callFetch(
      input,
      buildInitWithToken(input, init, resolution.accessToken, options?.skipAuthHeader)
    );
  };

  const resolveReAuth = (newAccessToken: string) => {
    const clean = newAccessToken.trim();
    if (!pendingReAuth) return;
    const current = pendingReAuth;
    pendingReAuth = null;
    current.resolve(
      clean
        ? { status: "authenticated", accessToken: clean }
        : { status: "cancelled" }
    );
  };

  const cancelReAuth = () => {
    if (!pendingReAuth) return;
    const current = pendingReAuth;
    pendingReAuth = null;
    current.resolve({ status: "cancelled" });
  };

  const hasPendingReAuth = () => pendingReAuth !== null;

  return {
    authFetch,
    resolveReAuth,
    cancelReAuth,
    hasPendingReAuth,
  };
}

let activePortalAuthFetchController: AuthFetchController | null = null;

export function registerPortalAuthFetchController(
  controller: AuthFetchController | null
): void {
  activePortalAuthFetchController = controller;
}

export async function portalAuthFetch(
  input: RequestInfo | URL,
  init?: RequestInit,
  options?: AuthFetchOptions
): Promise<Response> {
  if (activePortalAuthFetchController) {
    return activePortalAuthFetchController.authFetch(input, init, options);
  }
  return globalThis.fetch(input, init);
}
