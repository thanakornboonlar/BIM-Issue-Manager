"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { Suspense, useCallback, useEffect, useRef, useState } from "react";
import { useSearchParams } from "next/navigation";
import {
  CheckCircle2,
  Laptop,
  Lock,
  ShieldAlert,
  ShieldCheck,
  XCircle,
} from "lucide-react";
import { AuthSignInScreen } from "@/components/AuthSignInScreen";
import { isBuiltInSuperAdminEmail, type AuthUserSession } from "@/lib/auth-rbac";
import { createBrowserSupabase, isSupabaseConfigured } from "@/lib/supabase";

interface DesktopSessionPreviewDto {
  userCode: string;
  hostApp: string;
  machineName: string;
  windowsUser: string;
  status: "pending" | "approved" | "consumed" | "denied" | "expired";
  expiresAtUtc: string;
}

interface PreviewApiUserDto {
  id: string;
  email: string;
  displayName: string;
  provider: string;
  providerLabel: string;
  isSuperAdmin: boolean;
  isLockedOwner: boolean;
}

function DesktopApproveInner() {
  const searchParams = useSearchParams();
  const codeParam = (searchParams.get("code") || "").trim().toUpperCase();

  const [lang, setLang] = useState<"th" | "en">("th");
  const isTH = lang === "th";
  const supabaseReady = isSupabaseConfigured();

  const [loading, setLoading] = useState(true);
  const [accessToken, setAccessToken] = useState<string | null>(null);
  const [localSession, setLocalSession] = useState<AuthUserSession | null>(null);
  const [previewSession, setPreviewSession] = useState<DesktopSessionPreviewDto | null>(null);
  const [verifiedUser, setVerifiedUser] = useState<PreviewApiUserDto | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [sessionNotice, setSessionNotice] = useState<string | null>(null);
  const [busyDecision, setBusyDecision] = useState<"approve" | "deny" | null>(null);
  const [finalOutcome, setFinalOutcome] = useState<"approved" | "denied" | null>(null);
  const lastFetchedKeyRef = useRef<string | null>(null);
  const inFlightKeyRef = useRef<string | null>(null);

  const loadApprovalContext = useCallback(
    async (tokenOverride?: string | null, force = false) => {
      try {
        let token: string | null =
          tokenOverride !== undefined ? tokenOverride : null;

        if (tokenOverride === undefined) {
          if (supabaseReady) {
            const supabase = createBrowserSupabase();
            if (supabase) {
              const { data } = await supabase.auth.getSession();
              let session = data.session ?? null;
              const expiresAtMs =
                typeof session?.expires_at === "number" ? session.expires_at * 1000 : null;
              if (session?.access_token && expiresAtMs !== null && expiresAtMs <= Date.now() + 30_000) {
                const refreshed = await supabase.auth
                  .refreshSession()
                  .catch(() => ({ data: { session: null } }));
                session = refreshed.data.session ?? null;
              }
              token = session?.access_token ?? null;
            }
          } else if (localSession) {
            token = "local-dev-token";
          }
        }

        const fetchKey = `${token || "anon"}::${codeParam}`;
        if (
          !force &&
          (lastFetchedKeyRef.current === fetchKey || inFlightKeyRef.current === fetchKey)
        ) {
          return;
        }
        inFlightKeyRef.current = fetchKey;

        setLoading(true);
        setErrorMsg(null);
        setAccessToken(token);

        if (!token) {
          setPreviewSession(null);
          setVerifiedUser(null);
          lastFetchedKeyRef.current = fetchKey;
          return;
        }

        if (!codeParam) {
          setErrorMsg(
            "ไม่พบรหัสเชื่อมต่อ Desktop (?code=...) กรุณากดปุ่มเข้าสู่ระบบจาก Navisworks หรือ Revit ใหม่อีกครั้ง (Missing desktop pairing code.)"
          );
          lastFetchedKeyRef.current = fetchKey;
          return;
        }

        const approvalUrl = `/api/auth/desktop/approve?code=${encodeURIComponent(codeParam)}`;
        let activeTok = token;
        let res = await fetch(approvalUrl, {
          cache: "no-store",
          headers: { Authorization: `Bearer ${activeTok}` },
        });
        if (res.status === 401 && supabaseReady) {
          const supabase = createBrowserSupabase();
          if (supabase) {
            const refreshed = await supabase.auth
              .refreshSession()
              .catch(() => ({ data: { session: null } }));
            const nextTok = refreshed.data.session?.access_token ?? null;
            if (nextTok && nextTok !== activeTok) {
              activeTok = nextTok;
              setAccessToken(nextTok);
              res = await fetch(approvalUrl, {
                cache: "no-store",
                headers: { Authorization: `Bearer ${nextTok}` },
              });
            }
          }
        }

        if (res.status === 401) {
          if (supabaseReady) {
            void createBrowserSupabase()?.auth.signOut({ scope: "local" }).catch(() => { });
          }
          lastFetchedKeyRef.current = null;
          setAccessToken(null);
          setPreviewSession(null);
          setVerifiedUser(null);
          setSessionNotice(
            isTH
              ? "เซสชันเดิมหมดอายุแล้ว กรุณาเข้าสู่ระบบใหม่อีกครั้งเพื่ออนุมัติรหัส Desktop นี้"
              : "Your session expired. Sign in again below to authorize this Desktop code."
          );
          return;
        }

        const data = (await res.json()) as {
          ok?: boolean;
          error?: string;
          session?: DesktopSessionPreviewDto;
          user?: PreviewApiUserDto;
        };

        lastFetchedKeyRef.current = `${activeTok || "anon"}::${codeParam}`;

        if (!res.ok || !data.ok || !data.session) {
          setErrorMsg(data.error || "Desktop code not found or expired.");
          setPreviewSession(null);
          setVerifiedUser(data.user ?? null);
          return;
        }

        setSessionNotice(null);
        setPreviewSession(data.session);
        setVerifiedUser(data.user ?? null);
      } catch (err) {
        setErrorMsg(err instanceof Error ? err.message : "Failed to load desktop approval.");
      } finally {
        inFlightKeyRef.current = null;
        setLoading(false);
      }
    },
    [codeParam, isTH, localSession, supabaseReady]
  );

  useEffect(() => {
    void loadApprovalContext();
  }, [loadApprovalContext]);

  useEffect(() => {
    if (!supabaseReady) return;
    const supabase = createBrowserSupabase();
    if (!supabase) return;
    const { data: sub } = supabase.auth.onAuthStateChange((ev, session) => {
      if (ev === "SIGNED_OUT") {
        lastFetchedKeyRef.current = null;
        setAccessToken(null);
        setPreviewSession(null);
        setVerifiedUser(null);
        setLoading(false);
        return;
      }
      if ((ev === "SIGNED_IN" || ev === "USER_UPDATED") && session?.access_token) {
        void loadApprovalContext(session.access_token);
      }
    });
    return () => {
      sub.subscription.unsubscribe();
    };
  }, [loadApprovalContext, supabaseReady]);

  const handleDecision = async (decision: "approve" | "deny") => {
    if (!accessToken || !codeParam) return;
    setBusyDecision(decision);
    setErrorMsg(null);
    try {
      const postApprove = (tok: string) =>
        fetch("/api/auth/desktop/approve", {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            Authorization: `Bearer ${tok}`,
          },
          body: JSON.stringify({ code: codeParam, decision }),
        });

      let res = await postApprove(accessToken);
      if (res.status === 401 && supabaseReady) {
        const supabase = createBrowserSupabase();
        if (supabase) {
          const refreshed = await supabase.auth
            .refreshSession()
            .catch(() => ({ data: { session: null } }));
          const nextTok = refreshed.data.session?.access_token ?? null;
          if (nextTok && nextTok !== accessToken) {
            setAccessToken(nextTok);
            res = await postApprove(nextTok);
          }
        }
      }
      if (res.status === 401) {
        if (supabaseReady) {
          void createBrowserSupabase()?.auth.signOut({ scope: "local" }).catch(() => { });
        }
        lastFetchedKeyRef.current = null;
        setAccessToken(null);
        setPreviewSession(null);
        setVerifiedUser(null);
        setSessionNotice(
          isTH
            ? "เซสชันหมดอายุระหว่างทำรายการ กรุณาเข้าสู่ระบบใหม่อีกครั้งเพื่ออนุมัติ Desktop"
            : "Your session expired. Sign in again below to complete Desktop authorization."
        );
        setBusyDecision(null);
        return;
      }
      const data = (await res.json()) as {
        ok?: boolean;
        status?: "approved" | "denied";
        error?: string;
      };
      if (!res.ok || !data.ok) {
        setErrorMsg(data.error || "Failed to process approval.");
        setBusyDecision(null);
        return;
      }
      setFinalOutcome(data.status ?? (decision === "approve" ? "approved" : "denied"));
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Request failed.");
    } finally {
      setBusyDecision(null);
    }
  };

  if (!loading && !accessToken) {
    const returnUrl = codeParam
      ? `/auth/desktop?code=${encodeURIComponent(codeParam)}`
      : "/auth/desktop";
    return (
      <div className="min-h-screen bg-bim-canvas">
        <div className="border-b border-bim-brand/20 bg-bim-brandSoft px-4 py-2 text-center text-xs font-semibold text-bim-brandDark">
          {isTH
            ? `กำลังเชื่อมต่อกับ Desktop Add-in${codeParam ? ` (${codeParam})` : ""} — เข้าสู่ระบบด้านล่างเพื่ออนุมัติสิทธิ์`
            : `Desktop Add-in Sign-In${codeParam ? ` (${codeParam})` : ""} — Sign in below to authorize`}
        </div>
        <AuthSignInScreen
          lang={lang}
          supabaseReady={supabaseReady}
          noticeMsg={sessionNotice}
          onToggleLang={() => setLang((l) => (l === "th" ? "en" : "th"))}
          onLocalSignIn={(s) => setLocalSession(s)}
          postAuthRedirect={returnUrl}
          onAuthSuccess={() => void loadApprovalContext()}
        />
      </div>
    );
  }

  const activeEmail = verifiedUser?.email || localSession?.email || "";
  const isOwner =
    Boolean(verifiedUser?.isLockedOwner) || isBuiltInSuperAdminEmail(activeEmail);
  const isSuper = Boolean(verifiedUser?.isSuperAdmin) || isOwner;

  return (
    <main className="flex min-h-screen flex-col bg-bim-canvas">
      <header className="flex items-center justify-between border-b border-bim-line bg-bim-surface px-4 py-2.5">
        <div className="flex items-center gap-2.5">
          <div className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white shadow-sm">
            B
          </div>
          <div>
            <div className="text-xs font-bold text-bim-ink">BIM Issue Manager</div>
            <div className="text-[10.5px] text-bim-ink2">
              Desktop Device Authorization (Navisworks &amp; Revit)
            </div>
          </div>
        </div>
        <RichTooltip layout="contents" title={isTH ? "สลับภาษา" : "Change language"}
          description={isTH ? "สลับการแสดงผลระหว่างภาษาไทยและอังกฤษ" : "Switch between Thai and English."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            onClick={() => setLang((l) => (l === "th" ? "en" : "th"))}
            className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>
        </RichTooltip>
      </header>

      <div className="mx-auto flex w-full max-w-lg flex-1 items-center px-4 py-10">
        <div className="w-full overflow-hidden rounded-xl border border-bim-line bg-bim-surface shadow-md">
          <div className="border-b border-bim-line bg-bim-surfaceAlt px-6 py-4">
            <div className="flex items-center gap-3">
              <div className="flex h-10 w-10 items-center justify-center rounded-lg bg-bim-brandSoft text-bim-brand">
                <Laptop className="h-5 w-5" />
              </div>
              <div>
                <h1 className="text-base font-bold text-bim-ink">
                  {isTH ? "ยืนยันการเข้าสู่ระบบบน Desktop" : "Authorize Desktop Sign-In"}
                </h1>
                <p className="text-xs text-bim-ink2">
                  {isTH
                    ? "ตรวจสอบรายละเอียดเครื่องและบัญชีของคุณก่อนกดอนุมัติ"
                    : "Verify the device details and account below before approving."}
                </p>
              </div>
            </div>
          </div>

          <div className="space-y-4 p-6">
            {loading && (
              <div className="py-6 text-center text-xs text-bim-ink2">
                {isTH ? "กำลังตรวจสอบคำขอเชื่อมต่อ Desktop..." : "Checking desktop authorization request..."}
              </div>
            )}

            {errorMsg && (
              <div className="flex items-start gap-2 rounded-lg border border-bim-danger/30 bg-bim-dangerSoft p-3 text-xs font-semibold text-bim-danger">
                <ShieldAlert className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{errorMsg}</span>
              </div>
            )}

            {finalOutcome === "approved" && (
              <div className="space-y-3 rounded-lg border border-bim-success/30 bg-bim-successSoft p-4 text-center">
                <CheckCircle2 className="mx-auto h-9 w-9 text-bim-success" />
                <div className="text-sm font-bold text-bim-success">
                  {isTH ? "อนุมัติการเข้าสู่ระบบเรียบร้อยแล้ว!" : "Desktop Sign-In Approved!"}
                </div>
                <p className="text-xs text-bim-ink2">
                  {isTH
                    ? "คุณสามารถปิดแท็บเบราว์เซอร์นี้ แล้วกลับไปใช้งาน Navisworks / Revit ได้ทันที (ใช้งานร่วมกันทั้งสองโปรแกรมโดยไม่ต้องล็อกอินซ้ำ)"
                    : "You can close this browser tab and return to Navisworks or Revit immediately."}
                </p>
              </div>
            )}

            {finalOutcome === "denied" && (
              <div className="space-y-2 rounded-lg border border-bim-warn/30 bg-bim-warnSoft p-4 text-center">
                <XCircle className="mx-auto h-8 w-8 text-bim-warn" />
                <div className="text-sm font-bold text-bim-warn">
                  {isTH ? "ปฏิเสธคำขอเข้าสู่ระบบแล้ว" : "Desktop Sign-In Denied"}
                </div>
                <p className="text-xs text-bim-ink2">
                  {isTH ? "ไม่มีการส่ง Token ไปยังเครื่องปลายทาง" : "No session token was issued to the requesting device."}
                </p>
              </div>
            )}

            {!loading && previewSession && !finalOutcome && (
              <>
                <div className="rounded-lg border border-bim-line bg-bim-surfaceAlt p-4 text-center">
                  <div className="text-[10.5px] font-bold uppercase tracking-wider text-bim-ink3">
                    {isTH ? "รหัสจับคู่อุปกรณ์ (DEVICE CODE)" : "VERIFICATION CODE"}
                  </div>
                  <div className="mt-1 font-mono text-2xl font-extrabold tracking-[0.2em] text-bim-brandDark">
                    {previewSession.userCode}
                  </div>
                  <div className="mt-2 flex flex-wrap justify-center gap-2 text-[11px] text-bim-ink2">
                    <span className="rounded bg-bim-surface px-2 py-0.5 font-semibold border border-bim-line">
                      App: {previewSession.hostApp}
                    </span>
                    {previewSession.machineName && (
                      <span className="rounded bg-bim-surface px-2 py-0.5 font-semibold border border-bim-line">
                        PC: {previewSession.machineName}
                      </span>
                    )}
                    {previewSession.windowsUser && (
                      <span className="rounded bg-bim-surface px-2 py-0.5 font-semibold border border-bim-line">
                        WinUser: {previewSession.windowsUser}
                      </span>
                    )}
                  </div>
                </div>

                {verifiedUser && (
                  <div className="rounded-lg border border-bim-line bg-bim-surface p-3.5">
                    <div className="text-[10.5px] font-bold uppercase tracking-wider text-bim-ink3">
                      {isTH ? "บัญชีที่จะเชื่อมกับ Desktop" : "ACCOUNT TO AUTHORIZE"}
                    </div>
                    <div className="mt-1.5 flex items-center justify-between gap-2">
                      <div>
                        <div className="text-xs font-bold text-bim-ink">{verifiedUser.displayName}</div>
                        <div className="font-mono text-[11.5px] text-bim-ink2">{verifiedUser.email}</div>
                      </div>
                      <div className="flex flex-wrap items-center gap-1.5">
                        {isSuper && (
                          <span className="inline-flex items-center gap-1 rounded-full bg-bim-goldSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-gold">
                            {isOwner ? <Lock className="h-3 w-3" /> : <ShieldCheck className="h-3 w-3" />}
                            <span>
                              {isOwner
                                ? isTH
                                  ? "Super Admin (Owner Locked)"
                                  : "Super Admin (Locked)"
                                : "Super Admin"}
                            </span>
                          </span>
                        )}
                      </div>
                    </div>
                  </div>
                )}

                {previewSession.status !== "pending" ? (
                  <div className="rounded-md border border-bim-warn/30 bg-bim-warnSoft px-3 py-2 text-xs font-semibold text-bim-warn">
                    {isTH
                      ? `รหัสนี้มีสถานะ "${previewSession.status}" แล้ว กรุณากด Sign In ใหม่จาก Desktop`
                      : `This code is already ${previewSession.status}. Please click Sign In again in Desktop.`}
                  </div>
                ) : (
                  <div className="flex items-center justify-end gap-2 pt-2">
                    <RichTooltip layout="contents" title={isTH ? "ปฏิเสธการเข้าสู่ระบบ Desktop" : "Decline desktop sign-in"}
                      description={isTH ? "ปฏิเสธคำขอจากแอป Desktop" : "Decline the request from the desktop app."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        disabled={busyDecision !== null}
                        onClick={() => void handleDecision("deny")}
                        className="h-9 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt disabled:opacity-60"
                      >
                        {isTH ? "ปฏิเสธ" : "Deny"}
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "อนุมัติการเข้าสู่ระบบ Desktop" : "Approve desktop sign-in"}
                      description={isTH ? "อนุญาตให้แอป Desktop ที่ส่งคำขอเข้าสู่ระบบ" : "Allow the requesting desktop app to sign in."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        disabled={busyDecision !== null}
                        onClick={() => void handleDecision("approve")}
                        className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-5 text-xs font-bold text-white hover:bg-bim-brandDark disabled:opacity-60"
                      >
                        <CheckCircle2 className="h-4 w-4" />
                        <span>
                          {busyDecision === "approve"
                            ? isTH
                              ? "กำลังอนุมัติ..."
                              : "Approving..."
                            : isTH
                            ? "อนุมัติและเชื่อมต่อ Desktop"
                            : "Approve & Connect Desktop"}
                        </span>
                      </button>
                    </RichTooltip>
                  </div>
                )}
              </>
            )}
          </div>
        </div>
      </div>
    </main>
  );
}

export default function DesktopApprovePage() {
  return (
    <Suspense
      fallback={
        <main className="flex min-h-screen items-center justify-center bg-bim-canvas text-xs text-bim-ink2">
          Loading Desktop Authorization...
        </main>
      }
    >
      <DesktopApproveInner />
    </Suspense>
  );
}
