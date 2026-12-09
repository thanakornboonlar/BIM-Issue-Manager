"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertTriangle,
  Globe,
  Grid2X2,
  KeyRound,
  Loader2,
  Lock,
  LogOut,
  Mail,
  RefreshCw,
} from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import {
  AVATAR_TONE_HEX,
  getInitials,
  normalizeEmail,
  type AuthUserSession,
  type ProjectRole,
} from "@/lib/auth-rbac";
import {
  REAUTH_BROADCAST_CHANNEL,
  type ReAuthPopupMessage,
} from "@/lib/auth-fetch";
import { sanitizeReturnPath } from "@/lib/portal-routes";
import { createBrowserSupabase } from "@/lib/supabase";

export interface ReAuthVerifiedMembership {
  id: string;
  project_id: string;
  email: string;
  role: ProjectRole;
  user_id?: string | null;
  is_suspended?: boolean | null;
  suspended_at_utc?: string | null;
  suspended_reason?: string | null;
  suspended_by?: string | null;
  last_seen_at_utc?: string | null;
  last_seen_client?: string | null;
}

export interface ReAuthVerifiedPayload {
  accessToken: string;
  user: AuthUserSession;
  superAdmins?: string[];
  memberships?: ReAuthVerifiedMembership[];
}

interface SessionReAuthModalProps {
  isOpen: boolean;
  lang: "th" | "en";
  authUser: AuthUserSession;
  reason?: string;
  onToggleLang: () => void;
  onVerified: (payload: ReAuthVerifiedPayload) => void;
  onSignOut: () => void;
}

export function SessionReAuthModal({
  isOpen,
  lang,
  authUser,
  onToggleLang,
  onVerified,
  onSignOut,
}: SessionReAuthModalProps) {
  const isTH = lang === "th";
  const [busyMode, setBusyMode] = useState<"google" | "azure" | "otp" | "retry" | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [infoMsg, setInfoMsg] = useState<string | null>(null);
  const [popupBlockedProvider, setPopupBlockedProvider] = useState<"google" | "azure" | null>(null);
  const [otpSent, setOtpSent] = useState(false);
  const [otpCode, setOtpCode] = useState("");

  const popupRef = useRef<Window | null>(null);
  const verifyingRef = useRef(false);

  const lockedEmail = normalizeEmail(authUser.email);

  const closePopupIfOpen = useCallback(() => {
    try {
      if (popupRef.current && !popupRef.current.closed) {
        popupRef.current.close();
      }
    } catch {
      // ignore cross-origin window errors
    }
    popupRef.current = null;
  }, []);

  useEffect(() => {
    if (!isOpen) {
      closePopupIfOpen();
      setBusyMode(null);
      setErrorMsg(null);
      setInfoMsg(null);
      setPopupBlockedProvider(null);
      setOtpSent(false);
      setOtpCode("");
      verifyingRef.current = false;
    }
  }, [isOpen, closePopupIfOpen]);

  useEffect(() => {
    return () => {
      closePopupIfOpen();
    };
  }, [closePopupIfOpen]);

  const verifyCurrentSession = useCallback(
    async (options?: { forceRefresh?: boolean; silentOnMissing?: boolean }): Promise<boolean> => {
      if (verifyingRef.current) return false;
      const supabase = createBrowserSupabase();
      if (!supabase) {
        setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
        return false;
      }

      verifyingRef.current = true;
      try {
        let token: string | null = null;
        if (options?.forceRefresh) {
          const { data } = await supabase.auth.refreshSession().catch(() => ({ data: { session: null } }));
          token = data.session?.access_token ?? null;
        }
        if (!token) {
          const { data } = await supabase.auth.getSession();
          token = data.session?.access_token ?? null;
          const expiresAtMs =
            typeof data.session?.expires_at === "number" ? data.session.expires_at * 1000 : null;
          if (token && expiresAtMs !== null && expiresAtMs <= Date.now() + 15_000) {
            const refreshed = await supabase.auth
              .refreshSession()
              .catch(() => ({ data: { session: null } }));
            token = refreshed.data.session?.access_token ?? token;
          }
        }

        if (!token) {
          if (!options?.silentOnMissing) {
            setErrorMsg(
              isTH
                ? "ยังไม่พบเซสชันใหม่ที่ใช้งานได้ กรุณาเข้าสู่ระบบผ่านปุ่มด้านบนหรือรหัส OTP"
                : "No valid session found yet. Please sign in above or use Email OTP."
            );
          }
          return false;
        }

        const res = await fetch("/api/auth/context", {
          cache: "no-store",
          headers: { Authorization: `Bearer ${token}` },
        });
        if (!res.ok) {
          if (!options?.silentOnMissing) {
            const body = (await res.json().catch(() => ({}))) as { error?: string };
            setErrorMsg(
              body.error ||
                (isTH
                  ? "โทเคนยังไม่ผ่านการตรวจสอบจากเซิร์ฟเวอร์ กรุณายืนยันตัวตนอีกครั้ง"
                  : "Session token verification failed. Please sign in again.")
            );
          }
          return false;
        }

        const data = (await res.json()) as {
          ok?: boolean;
          user?: AuthUserSession;
          superAdmins?: string[];
          memberships?: ReAuthVerifiedMembership[];
        };
        if (!data.user) {
          if (!options?.silentOnMissing) {
            setErrorMsg(
              isTH ? "ไม่พบข้อมูลผู้ใช้จากเซิร์ฟเวอร์" : "Authenticated user payload missing."
            );
          }
          return false;
        }

        closePopupIfOpen();
        onVerified({
          accessToken: token,
          user: data.user,
          superAdmins: data.superAdmins,
          memberships: data.memberships,
        });
        return true;
      } catch (err) {
        if (!options?.silentOnMissing) {
          setErrorMsg(err instanceof Error ? err.message : "Failed to verify session.");
        }
        return false;
      } finally {
        verifyingRef.current = false;
      }
    },
    [closePopupIfOpen, isTH, onVerified]
  );

  // Listen for OAuth popup completion via BroadcastChannel and window.postMessage
  useEffect(() => {
    if (!isOpen || typeof window === "undefined") return;

    const handlePopupPayload = (payload: ReAuthPopupMessage | null | undefined) => {
      if (!payload || payload.type !== "bim_reauth_complete") return;
      closePopupIfOpen();
      if (!payload.ok) {
        setBusyMode(null);
        setErrorMsg(
          payload.error ||
            (isTH ? "การยืนยันตัวตนผ่านหน้าต่าง Popup ไม่สำเร็จ" : "Popup authentication failed.")
        );
        return;
      }
      setBusyMode("retry");
      setErrorMsg(null);
      setInfoMsg(
        isTH ? "ยืนยันตัวตนสำเร็จ กำลังเชื่อมต่อเซสชันเดิมต่อ..." : "Authenticated! Resuming your session..."
      );
      void verifyCurrentSession({ forceRefresh: false }).finally(() => {
        setBusyMode(null);
      });
    };

    let bc: BroadcastChannel | null = null;
    if (typeof BroadcastChannel !== "undefined") {
      try {
        bc = new BroadcastChannel(REAUTH_BROADCAST_CHANNEL);
        bc.onmessage = (ev: MessageEvent<ReAuthPopupMessage>) => {
          handlePopupPayload(ev.data);
        };
      } catch {
        bc = null;
      }
    }

    const onWindowMessage = (ev: MessageEvent) => {
      if (ev.origin !== window.location.origin) return;
      handlePopupPayload(ev.data as ReAuthPopupMessage);
    };
    window.addEventListener("message", onWindowMessage);

    return () => {
      window.removeEventListener("message", onWindowMessage);
      try {
        bc?.close();
      } catch {
        // ignore
      }
    };
  }, [isOpen, isTH, closePopupIfOpen, verifyCurrentSession]);

  // Monitor popup closed manually before BroadcastChannel fires
  useEffect(() => {
    if (!isOpen || (busyMode !== "google" && busyMode !== "azure")) return;
    const timer = window.setInterval(() => {
      const win = popupRef.current;
      if (!win) return;
      try {
        if (win.closed) {
          popupRef.current = null;
          void verifyCurrentSession({ silentOnMissing: true }).then((ok) => {
            if (!ok) {
              setBusyMode(null);
            }
          });
        }
      } catch {
        // ignore COOP errors while auth provider is open
      }
    }, 500);
    return () => window.clearInterval(timer);
  }, [isOpen, busyMode, verifyCurrentSession]);

  if (!isOpen) return null;

  const handleOAuthPopup = async (provider: "google" | "azure") => {
    setErrorMsg(null);
    setInfoMsg(null);
    setPopupBlockedProvider(null);

    const supabase = createBrowserSupabase();
    if (!supabase) {
      setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
      return;
    }

    // Open popup synchronously inside user click handler to avoid popup blockers
    const width = 520;
    const height = 680;
    const left = Math.max(0, Math.round(window.screenX + (window.outerWidth - width) / 2));
    const top = Math.max(0, Math.round(window.screenY + (window.outerHeight - height) / 2));
    const popup = window.open(
      "",
      "bim_reauth_popup",
      `width=${width},height=${height},left=${left},top=${top},popup=yes,resizable=yes,scrollbars=yes`
    );

    if (!popup) {
      setPopupBlockedProvider(provider);
      setErrorMsg(
        isTH
          ? "เบราว์เซอร์บล็อกหน้าต่าง Popup — สามารถกรอกรหัส OTP 6 หลักทางอีเมลด้านล่าง (หน้าไม่รีโหลด) หรือกดปุ่มเข้าสู่ระบบในแท็บนี้แทน"
          : "Your browser blocked the sign-in popup. Use Email 6-digit OTP below (no reload) or continue in this tab."
      );
      return;
    }

    popupRef.current = popup;
    setBusyMode(provider);
    try {
      popup.document.title = "BIM Issue Manager — Sign In";
    } catch {
      // ignore if cross-origin
    }

    try {
      const redirectTo = `${window.location.origin}/auth/callback?popup=1`;
      const queryParams: Record<string, string> = {};
      if (lockedEmail) queryParams.login_hint = lockedEmail;
      if (provider === "google") queryParams.prompt = "select_account";

      const { data, error } = await supabase.auth.signInWithOAuth({
        provider,
        options: {
          skipBrowserRedirect: true,
          redirectTo,
          queryParams: Object.keys(queryParams).length > 0 ? queryParams : undefined,
          scopes: provider === "azure" ? "email profile openid" : undefined,
        },
      });
      if (error || !data?.url) {
        closePopupIfOpen();
        setBusyMode(null);
        setErrorMsg(error?.message || (isTH ? "ไม่สามารถเริ่มการเข้าสู่ระบบ OAuth ได้" : "Could not initiate OAuth sign-in."));
        return;
      }
      popup.location.href = data.url;
    } catch (err) {
      closePopupIfOpen();
      setBusyMode(null);
      setErrorMsg(err instanceof Error ? err.message : "OAuth sign-in failed.");
    }
  };

  const handleSameTabFallbackOAuth = async (provider: "google" | "azure") => {
    const supabase = createBrowserSupabase();
    if (!supabase) return;
    setBusyMode(provider);
    try {
      const currentTarget =
        sanitizeReturnPath(window.location.pathname + window.location.search, "/projects") ?? "/projects";
      window.sessionStorage.setItem("bim_post_auth_redirect", currentTarget);
      const redirectTo = `${window.location.origin}/auth/callback?next=${encodeURIComponent(currentTarget)}`;
      const { error } = await supabase.auth.signInWithOAuth({
        provider,
        options: {
          redirectTo,
          queryParams: lockedEmail ? { login_hint: lockedEmail } : undefined,
          scopes: provider === "azure" ? "email profile openid" : undefined,
        },
      });
      if (error) {
        setErrorMsg(error.message);
        setBusyMode(null);
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "OAuth redirect failed.");
      setBusyMode(null);
    }
  };

  const handleSendOtp = async () => {
    setErrorMsg(null);
    setInfoMsg(null);
    if (!lockedEmail || !lockedEmail.includes("@")) {
      setErrorMsg(isTH ? "ไม่พบอีเมลบัญชีสำหรับรับรหัส OTP" : "Account email unavailable for OTP.");
      return;
    }
    const supabase = createBrowserSupabase();
    if (!supabase) {
      setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
      return;
    }
    setBusyMode("otp");
    try {
      const { error } = await supabase.auth.signInWithOtp({
        email: lockedEmail,
        options: { shouldCreateUser: false },
      });
      if (error) {
        setErrorMsg(error.message);
      } else {
        setOtpSent(true);
        setOtpCode("");
        setInfoMsg(
          isTH
            ? `ส่งรหัส OTP 6 หลักไปยัง ${lockedEmail} แล้ว (กรอกรหัสเพื่อทำต่อโดยไม่รีโหลดหน้า)`
            : `Sent a 6-digit verification code to ${lockedEmail}. Enter it below to resume without reloading.`
        );
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Failed to send OTP code.");
    } finally {
      setBusyMode(null);
    }
  };

  const handleVerifyOtp = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    setInfoMsg(null);
    const cleanToken = otpCode.replace(/\s+/g, "").trim();
    if (!cleanToken || cleanToken.length < 6) {
      setErrorMsg(
        isTH ? "กรุณากรอกรหัส OTP 6 หลักที่ได้รับทางอีเมล" : "Please enter the 6-digit OTP sent to your email."
      );
      return;
    }
    const supabase = createBrowserSupabase();
    if (!supabase) {
      setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
      return;
    }
    setBusyMode("otp");
    try {
      const { error } = await supabase.auth.verifyOtp({
        email: lockedEmail,
        token: cleanToken,
        type: "email",
      });
      if (error) {
        setErrorMsg(error.message);
        setBusyMode(null);
        return;
      }
      await verifyCurrentSession({ forceRefresh: false });
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Failed to verify OTP code.");
    } finally {
      setBusyMode(null);
    }
  };

  const handleRetrySession = async () => {
    setErrorMsg(null);
    setInfoMsg(null);
    setBusyMode("retry");
    try {
      await verifyCurrentSession({ forceRefresh: true });
    } finally {
      setBusyMode(null);
    }
  };

  const preferredProvider = authUser.provider;
  const toneHex = AVATAR_TONE_HEX[authUser.avatarTone ?? "brand"] ?? "#0369A1";
  const isBusy = busyMode !== null;

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="reauth-modal-title"
      className="fixed inset-0 z-[80] flex items-center justify-center bg-slate-900/55 p-4 backdrop-blur-xs"
    >
      <div className="w-full max-w-md overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-2xl">
        {/* Header */}
        <div className="flex items-start justify-between gap-3 border-b border-bim-line bg-bim-surfaceAlt px-5 py-4">
          <div className="flex items-start gap-3">
            <span className="mt-0.5 flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-amber-200 bg-bim-warnSoft text-bim-warn">
              <KeyRound className="h-4.5 w-4.5" strokeWidth={2} />
            </span>
            <div>
              <h2 id="reauth-modal-title" className="text-sm font-bold text-bim-ink">
                {isTH
                  ? "เซสชันหมดอายุ — กรุณายืนยันตัวตนอีกครั้ง"
                  : "Session Expired — Please Sign In Again"}
              </h2>
              <p className="mt-0.5 text-[11.5px] leading-relaxed text-bim-ink2">
                {isTH
                  ? "หน้างาน โมเดล 3D และข้อมูลที่กำลังแก้ไขยังคงอยู่ครบ ยืนยันตัวตนเพื่อทำต่อได้ทันทีโดยไม่ต้องโหลดหน้าใหม่"
                  : "Your workspace, 3D models, and open edits remain intact. Re-authenticate to continue without reloading."}
              </p>
            </div>
          </div>

          <RichTooltip
            layout="contents"
            title={isTH ? "สลับภาษา" : "Switch language"}
            description={isTH ? "สลับการแสดงผลระหว่างภาษาไทยและอังกฤษ" : "Toggle Thai and English interface."}
          >
            <button
              type="button"
              onClick={onToggleLang}
              className="h-7 shrink-0 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-bold text-bim-ink transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              {isTH ? "TH / EN" : "EN / TH"}
            </button>
          </RichTooltip>
        </div>

        {/* Body */}
        <div className="space-y-4 p-5">
          {/* Active account summary */}
          <div className="flex items-center justify-between gap-3 rounded-lg border border-bim-line bg-bim-canvas px-3.5 py-2.5">
            <div className="flex min-w-0 items-center gap-2.5">
              <div
                className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full text-xs font-bold text-white shadow-xs"
                style={{ backgroundColor: toneHex }}
              >
                {getInitials(authUser.displayName)}
              </div>
              <div className="min-w-0">
                <div className="truncate text-xs font-bold text-bim-ink">
                  {authUser.displayName}
                </div>
                <div className="truncate font-mono text-[11px] text-bim-ink2">
                  {lockedEmail}
                </div>
              </div>
            </div>
            {authUser.providerLabel && (
              <span className="shrink-0 rounded-full border border-bim-line bg-bim-surface px-2 py-0.5 text-[10px] font-bold text-bim-ink2">
                {authUser.providerLabel}
              </span>
            )}
          </div>

          {errorMsg && (
            <div
              role="alert"
              className="flex items-start gap-2 rounded-lg border border-bim-danger/30 bg-bim-dangerSoft px-3 py-2 text-xs font-semibold text-bim-danger"
            >
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" strokeWidth={2} />
              <span>{errorMsg}</span>
            </div>
          )}

          {popupBlockedProvider && (
            <div className="flex flex-col gap-2 rounded-lg border border-amber-200 bg-bim-warnSoft px-3 py-2.5 text-[11.5px] text-bim-warn">
              <div className="font-semibold">
                {isTH
                  ? "ต้องการเปิดหน้าต่างล็อกอินในแท็บนี้แทนหรือไม่? (การเปิดในแท็บนี้จะโหลดหน้าเว็บใหม่)"
                  : "Continue sign-in in this tab instead? (This will reload the current page.)"}
              </div>
              <RichTooltip
                layout="contents"
                title={isTH ? "เข้าสู่ระบบในแท็บนี้" : "Sign in in current tab"}
                description={
                  isTH
                    ? "เปลี่ยนเส้นทางไปยังผู้ให้บริการแล้วพากลับมาที่หน้าปัจจุบันหลังยืนยันตัวตน"
                    : "Redirects this tab for OAuth and returns to the current URL."
                }
              >
                <button
                  type="button"
                  disabled={isBusy}
                  onClick={() => void handleSameTabFallbackOAuth(popupBlockedProvider)}
                  className="inline-flex h-8 w-fit cursor-pointer items-center gap-1.5 rounded-md border border-amber-300 bg-white px-3 text-xs font-bold text-amber-800 transition-colors hover:bg-amber-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                >
                  {popupBlockedProvider === "google" ? "Google" : "Microsoft 365"} —{" "}
                  {isTH ? "เข้าสู่ระบบในแท็บนี้ (จะโหลดหน้าใหม่)" : "Sign in in this tab (reloads page)"}
                </button>
              </RichTooltip>
            </div>
          )}

          {infoMsg && (
            <div
              role="status"
              className="rounded-lg border border-emerald-200 bg-emerald-50 px-3 py-2 text-xs font-semibold text-emerald-700"
            >
              {infoMsg}
            </div>
          )}

          {/* OAuth Popup Sign-in */}
          <div className="space-y-2">
            <div className="text-[10.5px] font-bold uppercase tracking-wider text-bim-ink3">
              {isTH ? "ยืนยันผ่านบัญชีที่เชื่อมต่อ (Popup ไม่รีโหลดหน้า)" : "Quick Popup Sign-In (No Reload)"}
            </div>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
              <RichTooltip
                layout="contents"
                title={isTH ? "ยืนยันตัวตนด้วย Google" : "Re-authenticate with Google"}
                description={
                  isTH
                    ? "เปิดหน้าต่าง Popup ของ Google เพื่อต่ออายุเซสชันโดยไม่ทิ้งงานที่ค้างไว้"
                    : "Opens a Google sign-in popup to restore your session without losing open work."
                }
              >
                <button
                  type="button"
                  disabled={isBusy}
                  onClick={() => void handleOAuthPopup("google")}
                  className={`inline-flex h-10 w-full cursor-pointer items-center justify-center gap-2 rounded-lg border px-3 text-xs font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-55 ${
                    preferredProvider === "google"
                      ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark hover:bg-sky-100"
                      : "border-bim-lineStrong bg-bim-surface text-bim-ink hover:bg-bim-surfaceAlt"
                  }`}
                >
                  {busyMode === "google" ? (
                    <Loader2 className="h-4 w-4 animate-spin" />
                  ) : (
                    <Globe className="h-4 w-4 text-bim-brand" strokeWidth={2} />
                  )}
                  <span>Google</span>
                </button>
              </RichTooltip>

              <RichTooltip
                layout="contents"
                title={isTH ? "ยืนยันตัวตนด้วย Microsoft" : "Re-authenticate with Microsoft"}
                description={
                  isTH
                    ? "เปิดหน้าต่าง Popup ของ Microsoft 365 / Outlook เพื่อต่ออายุเซสชัน"
                    : "Opens a Microsoft 365 / Outlook popup to restore your session."
                }
              >
                <button
                  type="button"
                  disabled={isBusy}
                  onClick={() => void handleOAuthPopup("azure")}
                  className={`inline-flex h-10 w-full cursor-pointer items-center justify-center gap-2 rounded-lg border px-3 text-xs font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-55 ${
                    preferredProvider === "azure"
                      ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark hover:bg-sky-100"
                      : "border-bim-lineStrong bg-bim-surface text-bim-ink hover:bg-bim-surfaceAlt"
                  }`}
                >
                  {busyMode === "azure" ? (
                    <Loader2 className="h-4 w-4 animate-spin" />
                  ) : (
                    <Grid2X2 className="h-4 w-4 text-bim-brand" strokeWidth={2} />
                  )}
                  <span>Microsoft 365</span>
                </button>
              </RichTooltip>
            </div>
          </div>

          <div className="flex items-center gap-3">
            <div className="h-px flex-1 bg-bim-line" />
            <span className="text-[10.5px] font-bold uppercase tracking-wider text-bim-ink3">
              {isTH ? "หรือรับรหัส OTP ทางอีเมล" : "OR USE EMAIL OTP"}
            </span>
            <div className="h-px flex-1 bg-bim-line" />
          </div>

          {/* Inline 6-Digit Email OTP */}
          <form onSubmit={(e) => void handleVerifyOtp(e)} className="space-y-2.5">
            <div>
              <label
                htmlFor="reauth-locked-email"
                className="mb-1 flex items-center justify-between text-[11px] font-bold text-bim-ink2"
              >
                <span>{isTH ? "อีเมลบัญชีปัจจุบัน" : "Current Account Email"}</span>
                <span className="inline-flex items-center gap-1 text-[10px] font-medium text-bim-ink3">
                  <Lock className="h-3 w-3" strokeWidth={2} />
                  {isTH ? "ล็อกตามบัญชีที่เปิดอยู่" : "Locked to session"}
                </span>
              </label>
              <div className="flex gap-2">
                <input
                  id="reauth-locked-email"
                  type="email"
                  readOnly
                  value={lockedEmail}
                  className="h-9 min-w-0 flex-1 cursor-not-allowed rounded-lg border border-bim-line bg-bim-surfaceAlt px-3 font-mono text-xs text-bim-ink2 focus:outline-none"
                />
                <RichTooltip
                  layout="contents"
                  title={isTH ? "ส่งรหัส OTP 6 หลัก" : "Send 6-digit OTP"}
                  description={
                    isTH
                      ? "ส่งรหัสยืนยันตัวตนไปยังอีเมลบัญชีนี้เพื่อเข้าสู่ระบบต่อใน Modal"
                      : "Sends a 6-digit OTP to this email so you can resume directly inside the modal."
                  }
                >
                  <button
                    type="button"
                    disabled={isBusy}
                    onClick={() => void handleSendOtp()}
                    className="inline-flex h-9 shrink-0 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-brand bg-bim-brandSoft px-3 text-xs font-bold text-bim-brandDark transition-colors hover:bg-sky-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-55"
                  >
                    {busyMode === "otp" && !otpSent ? (
                      <Loader2 className="h-3.5 w-3.5 animate-spin" />
                    ) : (
                      <Mail className="h-3.5 w-3.5" strokeWidth={2} />
                    )}
                    <span>{otpSent ? (isTH ? "ส่งอีกครั้ง" : "Resend") : isTH ? "ส่ง OTP" : "Send OTP"}</span>
                  </button>
                </RichTooltip>
              </div>
            </div>

            {otpSent && (
              <div className="space-y-2 rounded-lg border border-bim-line bg-bim-canvas p-3">
                <label
                  htmlFor="reauth-otp-code"
                  className="block text-[11px] font-bold text-bim-ink"
                >
                  {isTH ? "รหัส OTP 6 หลักจากอีเมล" : "6-Digit Email OTP Code"}
                </label>
                <div className="flex gap-2">
                  <input
                    id="reauth-otp-code"
                    type="text"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    maxLength={8}
                    value={otpCode}
                    onChange={(e) => setOtpCode(e.target.value)}
                    placeholder="123456"
                    className="h-9 min-w-0 flex-1 rounded-lg border border-bim-lineStrong bg-bim-surface px-3 text-center font-mono text-sm font-bold tracking-[0.25em] text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/30"
                  />
                  <RichTooltip
                    layout="contents"
                    title={isTH ? "ยืนยันรหัส OTP" : "Verify OTP code"}
                    description={
                      isTH
                        ? "ตรวจสอบรหัส OTP และกลับไปทำงานต่อบนหน้าเดิมอัตโนมัติ"
                        : "Verify the OTP code and resume your interrupted action automatically."
                    }
                  >
                    <button
                      type="submit"
                      disabled={isBusy}
                      className="inline-flex h-9 shrink-0 cursor-pointer items-center gap-1.5 rounded-lg bg-bim-brand px-4 text-xs font-bold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-55"
                    >
                      {busyMode === "otp" ? (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" />
                      ) : (
                        <KeyRound className="h-3.5 w-3.5" strokeWidth={2} />
                      )}
                      <span>{isTH ? "ยืนยันทำต่อ" : "Verify & Resume"}</span>
                    </button>
                  </RichTooltip>
                </div>
              </div>
            )}
          </form>
        </div>

        {/* Footer */}
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-5 py-3">
          <RichTooltip
            layout="contents"
            title={isTH ? "ตรวจสอบเซสชันอีกครั้ง" : "Retry session check"}
            description={
              isTH
                ? "ใช้กรณีที่เครือข่ายเพิ่งกลับมาหรือคุณเพิ่งเข้าสู่ระบบในแท็บอื่นแล้ว"
                : "Useful if network connectivity recovered or you signed in on another tab."
            }
          >
            <button
              type="button"
              disabled={isBusy}
              onClick={() => void handleRetrySession()}
              className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed disabled:opacity-55"
            >
              {busyMode === "retry" ? (
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
              ) : (
                <RefreshCw className="h-3.5 w-3.5" strokeWidth={2} />
              )}
              <span>{isTH ? "ลองเชื่อมต่ออีกครั้ง" : "Retry Session"}</span>
            </button>
          </RichTooltip>

          <RichTooltip
            layout="contents"
            title={isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign out / Switch account"}
            description={
              isTH
                ? "ล้างเซสชันปัจจุบันเพื่อกลับไปหน้าเข้าสู่ระบบและเลือกบัญชีใหม่"
                : "Sign out of this session and return to the login screen to switch accounts."
            }
          >
            <button
              type="button"
              onClick={onSignOut}
              className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-danger/35 bg-bim-dangerSoft px-3 text-xs font-semibold text-bim-danger transition-colors hover:bg-red-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-danger/40"
            >
              <LogOut className="h-3.5 w-3.5" strokeWidth={2} />
              <span>{isTH ? "ออกจากระบบ / เปลี่ยนบัญชี" : "Sign Out / Switch"}</span>
            </button>
          </RichTooltip>
        </div>
      </div>
    </div>
  );
}
