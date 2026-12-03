"use client";

import React, { useEffect, useState } from "react";
import {
  ArrowRight,
  FlaskConical,
  Info,
  KeyRound,
  Link2,
  Lock,
  Mail,
  ShieldCheck,
  X,
} from "lucide-react";
import {
  DEFAULT_LOCAL_PREVIEW_PERSONAS,
  getInitials,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  type AuthProviderKind,
  type AuthUserSession,
  type LocalPreviewPersona,
} from "@/lib/auth-rbac";
import { createBrowserSupabase } from "@/lib/supabase";

interface AuthSignInScreenProps {
  lang: "th" | "en";
  supabaseReady: boolean;
  onToggleLang: () => void;
  onLocalSignIn: (session: AuthUserSession) => void;
  onEnterDemoMode: () => void;
  postAuthRedirect?: string;
  onAuthSuccess?: () => void;
}

export function AuthSignInScreen({
  lang,
  supabaseReady,
  onToggleLang,
  onLocalSignIn,
  onEnterDemoMode,
  postAuthRedirect,
  onAuthSuccess,
}: AuthSignInScreenProps) {
  const isTH = lang === "th";
  const [busyProvider, setBusyProvider] = useState<"google" | "azure" | "email" | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [infoMsg, setInfoMsg] = useState<string | null>(null);
  const [previewProviderModal, setPreviewProviderModal] = useState<"google" | "azure" | null>(null);
  const [guestTipOpen, setGuestTipOpen] = useState(false);

  // Email OTP state
  const [otpEmail, setOtpEmail] = useState("");
  const [otpCode, setOtpCode] = useState("");
  const [otpSentToEmail, setOtpSentToEmail] = useState<string | null>(null);

  useEffect(() => {
    if (typeof window === "undefined") return;
    const hashParams = new URLSearchParams(window.location.hash.replace(/^#/, ""));
    const searchParams = new URLSearchParams(window.location.search);
    const errCode = hashParams.get("error_code") || searchParams.get("error_code") || "";
    const errDesc =
      hashParams.get("error_description") ||
      hashParams.get("error") ||
      searchParams.get("error_description") ||
      searchParams.get("error") ||
      "";
    if (!errCode && !errDesc) return;

    if (errCode === "otp_expired") {
      setErrorMsg(
        isTH
          ? "ลิงก์ยืนยันทางอีเมลหมดอายุหรือถูกระบบสแกนลิงก์ (Outlook/Safe Links) กดใช้ไปแล้ว — แนะนำให้ขอรหัสใหม่แล้วกรอก \"รหัสตัวเลข OTP\" ในช่องด้านล่างแทนการคลิกลิงก์ครับ"
          : "Email link expired or was pre-scanned by Outlook/Safe Links — request a new code and enter the 6-digit OTP directly below instead of clicking the link."
      );
    } else {
      setErrorMsg(errDesc || errCode);
    }

    if (window.location.hash) {
      window.history.replaceState(null, "", window.location.pathname + window.location.search);
    }
  }, [isTH]);

  const safePostRedirect =
    postAuthRedirect && postAuthRedirect.startsWith("/") && !postAuthRedirect.startsWith("//")
      ? postAuthRedirect
      : undefined;

  const handleOAuthClick = async (provider: "google" | "azure") => {
    setErrorMsg(null);
    setInfoMsg(null);
    if (!supabaseReady) {
      setPreviewProviderModal(provider);
      return;
    }

    const supabase = createBrowserSupabase();
    if (!supabase) {
      setPreviewProviderModal(provider);
      return;
    }

    setBusyProvider(provider);
    try {
      if (typeof window !== "undefined") {
        if (safePostRedirect) {
          window.sessionStorage.setItem("bim_post_auth_redirect", safePostRedirect);
        } else {
          window.sessionStorage.removeItem("bim_post_auth_redirect");
        }
      }

      const redirectTo = safePostRedirect
        ? `${window.location.origin}/auth/callback?next=${encodeURIComponent(safePostRedirect)}`
        : `${window.location.origin}/auth/callback`;
      const { error } = await supabase.auth.signInWithOAuth({
        provider,
        options: {
          redirectTo,
          scopes: provider === "azure" ? "email profile openid" : undefined,
        },
      });
      if (error) {
        setErrorMsg(error.message);
        setBusyProvider(null);
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "OAuth sign-in failed.");
      setBusyProvider(null);
    }
  };

  const handleSendOtp = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    setInfoMsg(null);

    const clean = normalizeEmail(otpEmail);
    if (!clean || !clean.includes("@")) {
      setErrorMsg(isTH ? "กรุณากรอกอีเมลให้ถูกต้อง" : "Please enter a valid email address.");
      return;
    }

    if (!supabaseReady) {
      const matchedPersona = DEFAULT_LOCAL_PREVIEW_PERSONAS.find(
        (p) => normalizeEmail(p.email) === clean
      );
      const isOwner = isBuiltInSuperAdminEmail(clean);
      onLocalSignIn({
        id: matchedPersona?.id ?? `preview-email-${clean}`,
        email: clean,
        displayName:
          matchedPersona?.displayName ??
          clean
            .split("@")[0]
            .replace(/[._-]+/g, " ")
            .replace(/\b\w/g, (c) => c.toUpperCase()),
        provider: "email",
        providerLabel: "Email OTP (Local Preview)",
        isSuperAdmin: matchedPersona?.isSuperAdmin ?? isOwner,
        isLockedOwner: isOwner,
        isDemo: false,
      });
      onAuthSuccess?.();
      return;
    }

    const supabase = createBrowserSupabase();
    if (!supabase) {
      setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
      return;
    }

    setBusyProvider("email");
    try {
      if (typeof window !== "undefined") {
        if (safePostRedirect) {
          window.sessionStorage.setItem("bim_post_auth_redirect", safePostRedirect);
        } else {
          window.sessionStorage.removeItem("bim_post_auth_redirect");
        }
      }
      const emailRedirectTo = safePostRedirect
        ? `${window.location.origin}/auth/callback?next=${encodeURIComponent(safePostRedirect)}`
        : `${window.location.origin}/auth/callback`;

      const { error } = await supabase.auth.signInWithOtp({
        email: clean,
        options: {
          shouldCreateUser: true,
          emailRedirectTo,
        },
      });
      if (error) {
        setErrorMsg(error.message);
      } else {
        setOtpSentToEmail(clean);
        setOtpCode("");
        setInfoMsg(
          isTH
            ? `ส่งรหัส OTP 6 หลักไปยัง ${clean} แล้ว (ตรวจสอบกล่องขาเข้าหรือ Spam)`
            : `Sent a 6-digit verification code to ${clean}. Check your inbox or spam folder.`
        );
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Failed to send OTP code.");
    } finally {
      setBusyProvider(null);
    }
  };

  const handleVerifyOtp = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    setInfoMsg(null);

    const cleanEmail = normalizeEmail(otpSentToEmail || otpEmail);
    const cleanToken = otpCode.replace(/\s+/g, "").trim();
    if (!cleanEmail || !cleanToken || cleanToken.length < 6) {
      setErrorMsg(
        isTH ? "กรุณากรอกรหัส OTP 6 หลักที่ได้รับทางอีเมล" : "Please enter the 6-digit code sent to your email."
      );
      return;
    }

    const supabase = createBrowserSupabase();
    if (!supabase) {
      setErrorMsg(isTH ? "ไม่พบการตั้งค่า Supabase Client" : "Supabase client unavailable.");
      return;
    }

    setBusyProvider("email");
    try {
      const { error } = await supabase.auth.verifyOtp({
        email: cleanEmail,
        token: cleanToken,
        type: "email",
      });
      if (error) {
        setErrorMsg(error.message);
        setBusyProvider(null);
        return;
      }

      try {
        await supabase.rpc("fn_claim_my_memberships");
      } catch {
        // Soft fallback
      }

      if (onAuthSuccess) {
        onAuthSuccess();
      } else if (safePostRedirect) {
        window.location.replace(safePostRedirect);
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : "Failed to verify OTP code.");
    } finally {
      setBusyProvider(null);
    }
  };

  const handleChoosePreviewPersona = (p: LocalPreviewPersona) => {
    setPreviewProviderModal(null);
    onLocalSignIn({
      id: p.id,
      email: p.email,
      displayName: p.displayName,
      provider: p.provider as AuthProviderKind,
      providerLabel: p.providerLabel,
      isSuperAdmin: p.isSuperAdmin,
      isLockedOwner: isBuiltInSuperAdminEmail(p.email),
      isDemo: false,
    });
    onAuthSuccess?.();
  };

  const modalPersonas = previewProviderModal
    ? DEFAULT_LOCAL_PREVIEW_PERSONAS.filter((p) => p.provider === previewProviderModal)
    : [];

  return (
    <main className="flex min-h-screen flex-col bg-bim-canvas">
      {/* Compact Top Bar */}
      <header className="flex shrink-0 items-center justify-between border-b border-bim-line bg-bim-surface px-4 py-2.5">
        <div className="flex items-center gap-2.5">
          <div className="flex h-8 w-8 items-center justify-center rounded-[24%] bg-bim-brand text-base font-bold text-white shadow-sm">
            B
          </div>
          <div>
            <div className="text-xs font-bold text-bim-ink">BIM Issue Manager</div>
            <div className="text-[10.5px] text-bim-ink2">
              Unified Identity Hub · Web + Navisworks + Revit
            </div>
          </div>
        </div>

        <div className="flex items-center gap-2">
          <span
            className={`rounded-full px-2.5 py-0.5 text-[10.5px] font-bold ${
              supabaseReady ? "bg-bim-successSoft text-bim-success" : "bg-bim-warnSoft text-bim-warn"
            }`}
          >
            {supabaseReady ? "● Supabase Auth Live" : "● Local Preview Mode"}
          </span>
          <button
            type="button"
            onClick={onToggleLang}
            className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>
        </div>
      </header>

      {/* Center Split Login Card */}
      <div className="mx-auto flex w-full max-w-[1000px] flex-1 items-center px-4 py-8">
        <div className="grid w-full grid-cols-1 overflow-hidden rounded-xl border border-bim-line bg-bim-surface shadow-md md:grid-cols-[1.04fr_1fr]">
          {/* Left Panel */}
          <div className="flex flex-col justify-between gap-5 border-b border-bim-line bg-bim-surfaceAlt p-7 md:border-b-0 md:border-r">
            <div>
              <div className="flex items-center gap-3">
                <div className="flex h-10 w-10 items-center justify-center rounded-[24%] bg-bim-brand text-xl font-bold text-white shadow-sm">
                  B
                </div>
                <div>
                  <div className="text-base font-bold text-bim-ink">BIM Issue Manager</div>
                  <div className="text-xs text-bim-ink2">
                    {isTH ? "ระบบบริหาร Issue & Room Clash สำหรับทีม BIM" : "BIM Issue & Room Clash Coordination Portal"}
                  </div>
                </div>
              </div>

              <h1 className="mt-5 text-lg font-bold text-bim-ink">
                {isTH
                  ? "บัญชีเดียวใช้ร่วมกันทั้ง Web, Revit และ Navisworks"
                  : "One verified identity across Web, Revit & Navisworks"}
              </h1>
              <p className="mt-1.5 text-xs leading-relaxed text-bim-ink2">
                {isTH
                  ? "เข้าสู่ระบบด้วย Email OTP (รหัส 6 หลัก), Google หรือ Microsoft ได้ทันที ระบบผูกสิทธิ์ Super Admin (3 เมลผู้สร้างระบบล็อกถาวร) / TeamAdmin / Assignee อัตโนมัติ"
                  : "Sign in with a 6-digit Email OTP, Google, or Microsoft account. Permissions resolve automatically for Locked System Owner Super Admins, TeamAdmins, and Assignees."}
              </p>

              <div className="mt-4 space-y-2.5">
                <div className="flex items-start gap-2.5 rounded-lg border border-bim-line bg-bim-surface p-2.5">
                  <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded bg-bim-goldSoft text-bim-gold">
                    <ShieldCheck className="h-4 w-4" />
                  </span>
                  <div>
                    <div className="flex items-center gap-1.5 text-xs font-bold text-bim-ink">
                      <span>{isTH ? "System Owner Super Admin (ล็อกถาวร)" : "System Owner Super Admin (Locked)"}</span>
                      <Lock className="h-3 w-3 text-bim-gold" />
                    </div>
                    <div className="text-[11px] text-bim-ink2">
                      {isTH
                        ? "ผู้สร้างระบบ 3 อีเมลหลักถูกล็อกสิทธิ์ใน DB ไม่สามารถถูกลบหรือลดสิทธิ์ได้ ใช้จัดการได้ทุกโปรเจกต์ทั้ง Web และ Add-in"
                        : "3 built-in owner emails are permanently locked at database and RBAC layers with full access across Web, Navisworks, and Revit."}
                    </div>
                  </div>
                </div>

                <div className="flex items-start gap-2.5 rounded-lg border border-bim-line bg-bim-surface p-2.5">
                  <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded bg-bim-brandSoft text-bim-brand">
                    <Link2 className="h-4 w-4" />
                  </span>
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "ซิงก์ตรงกับ Navisworks & Revit (โหมด A)" : "Synced with Navisworks & Revit (Mode A)"}
                    </div>
                    <div className="text-[11px] text-bim-ink2">
                      {isTH
                        ? "ใช้บัญชีกลางสำหรับ Cloud Sync และ R2 ส่วนงาน Local SQLite / OneDrive ยังทำงานออฟไลน์ได้ตามปกติ"
                        : "Cloud account signs Cloud Sync & R2 requests while Local SQLite & OneDrive workflows stay available offline."}
                    </div>
                  </div>
                </div>
              </div>
            </div>

            <div className="border-t border-bim-line pt-3.5">
              <div className="mb-2 text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
                {isTH ? "ช่องทางและโดเมนอีเมลที่รองรับ" : "Supported Sign-In Methods & Domains"}
              </div>
              <div className="flex flex-wrap gap-1.5">
                <span className="rounded-full border border-[#BAE6FD] bg-bim-brandSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                  Email OTP (6-Digit)
                </span>
                <span className="rounded-full border border-[#BAE3EE] bg-bim-infoSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-info">
                  Google / @gmail.com
                </span>
                <span className="rounded-full border border-[#BAE6FD] bg-bim-brandSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                  Hotmail / Outlook
                </span>
                <span className="rounded-full border border-[#BAE3EE] bg-bim-infoSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-info">
                  Microsoft 365 / Corporate
                </span>
              </div>
            </div>
          </div>

          {/* Right Panel: Email OTP + Google + Microsoft */}
          <div className="flex flex-col justify-center p-7">
            <h2 className="text-lg font-bold text-bim-ink">
              {isTH ? "เข้าสู่ระบบ (Sign In)" : "Sign In"}
            </h2>
            <p className="mt-1 text-xs text-bim-ink2">
              {isTH
                ? "รับรหัส OTP 6 หลักทางอีเมล หรือเข้าด้วยบัญชี Google / Microsoft"
                : "Get a 6-digit OTP code via email or continue with Google / Microsoft"}
            </p>

            {errorMsg && (
              <div className="mt-3 rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 py-2 text-xs font-semibold text-bim-danger">
                {errorMsg}
              </div>
            )}

            {infoMsg && (
              <div className="mt-3 rounded-md border border-bim-success/30 bg-bim-successSoft px-3 py-2 text-xs font-semibold text-bim-success">
                {infoMsg}
              </div>
            )}

            {/* 1. Email OTP Form (works immediately with Gmail, Hotmail, M365, Subcontractors) */}
            {!otpSentToEmail ? (
              <form onSubmit={(e) => void handleSendOtp(e)} className="mt-4 space-y-2.5 rounded-lg border border-bim-line bg-bim-surfaceAlt p-3.5">
                <label className="block text-[11px] font-bold text-bim-ink">
                  {isTH ? "เข้าสู่ระบบด้วยอีเมล (Email OTP ไม่ต้องจำรหัสผ่าน)" : "Sign in with Email (6-digit OTP, passwordless)"}
                </label>
                <div className="flex gap-2">
                  <div className="relative flex-1">
                    <Mail className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-bim-ink3" />
                    <input
                      type="email"
                      required
                      value={otpEmail}
                      onChange={(e) => setOtpEmail(e.target.value)}
                      placeholder="name@company.co.th"
                      className="h-9 w-full rounded-md border border-bim-lineStrong bg-bim-surface pl-8 pr-3 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
                    />
                  </div>
                  <button
                    type="submit"
                    disabled={busyProvider !== null}
                    className="inline-flex h-9 shrink-0 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-3.5 text-xs font-bold text-white transition hover:bg-bim-brandDark disabled:opacity-60"
                  >
                    <span>
                      {busyProvider === "email"
                        ? isTH
                          ? "กำลังส่ง..."
                          : "Sending..."
                        : supabaseReady
                        ? isTH
                          ? "ส่งรหัส OTP"
                          : "Send Code"
                        : isTH
                        ? "เข้าสู่ระบบ"
                        : "Sign In"}
                    </span>
                    <ArrowRight className="h-3.5 w-3.5" />
                  </button>
                </div>
              </form>
            ) : (
              <form onSubmit={(e) => void handleVerifyOtp(e)} className="mt-4 space-y-2.5 rounded-lg border border-bim-brand/40 bg-bim-brandSoft/50 p-3.5">
                <div className="flex items-center justify-between gap-2">
                  <span className="text-[11px] font-bold text-bim-ink">
                    {isTH ? `กรอกรหัส 6 หลักที่ส่งไปยัง` : `Enter 6-digit code sent to`}{" "}
                    <span className="font-mono text-bim-brandDark">{otpSentToEmail}</span>
                  </span>
                  <button
                    type="button"
                    onClick={() => {
                      setOtpSentToEmail(null);
                      setOtpCode("");
                      setInfoMsg(null);
                    }}
                    className="cursor-pointer text-[11px] font-semibold text-bim-brand hover:underline"
                  >
                    {isTH ? "เปลี่ยนอีเมล" : "Change"}
                  </button>
                </div>
                <div className="flex gap-2">
                  <div className="relative flex-1">
                    <KeyRound className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-bim-ink3" />
                    <input
                      type="text"
                      inputMode="numeric"
                      autoComplete="one-time-code"
                      maxLength={8}
                      value={otpCode}
                      onChange={(e) => setOtpCode(e.target.value)}
                      placeholder="123456"
                      className="h-9 w-full rounded-md border border-bim-lineStrong bg-bim-surface pl-8 pr-3 font-mono text-sm font-bold tracking-[0.25em] text-bim-ink focus:border-bim-brand focus:outline-none"
                    />
                  </div>
                  <button
                    type="submit"
                    disabled={busyProvider !== null}
                    className="inline-flex h-9 shrink-0 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-4 text-xs font-bold text-white transition hover:bg-bim-brandDark disabled:opacity-60"
                  >
                    {busyProvider === "email"
                      ? isTH
                        ? "กำลังตรวจ..."
                        : "Verifying..."
                      : isTH
                      ? "ยืนยัน OTP"
                      : "Verify Code"}
                  </button>
                </div>
                <div className="flex justify-end">
                  <button
                    type="button"
                    disabled={busyProvider !== null}
                    onClick={(e) => void handleSendOtp(e)}
                    className="cursor-pointer text-[11px] font-semibold text-bim-ink2 hover:text-bim-brand"
                  >
                    {isTH ? "ส่งรหัสใหม่อีกครั้ง" : "Resend code"}
                  </button>
                </div>
              </form>
            )}

            <div className="my-3.5 flex items-center gap-2 text-[11px] text-bim-ink3">
              <div className="h-px flex-1 bg-bim-line" />
              <span>{isTH ? "หรือเข้าสู่ระบบด้วย SSO คลิกเดียว" : "Or continue with 1-click SSO"}</span>
              <div className="h-px flex-1 bg-bim-line" />
            </div>

            <div className="space-y-2.5">
              {/* Google / Gmail / Google Workspace */}
              <button
                type="button"
                disabled={busyProvider !== null}
                onClick={() => void handleOAuthClick("google")}
                className="flex w-full cursor-pointer items-center gap-3 rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 py-2.5 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft disabled:opacity-60"
              >
                <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-md border border-bim-line bg-white">
                  <svg width="18" height="18" viewBox="0 0 24 24" aria-hidden="true">
                    <path fill="#EA4335" d="M12 10.2v3.9h5.5c-.24 1.25-.96 2.31-2.04 3.02l3.3 2.56c1.92-1.77 3.04-4.38 3.04-7.48 0-.72-.06-1.41-.19-2.08H12z" />
                    <path fill="#4285F4" d="M12 22c2.7 0 4.96-.9 6.62-2.42l-3.3-2.56c-.91.61-2.08.97-3.32.97-2.55 0-4.71-1.72-5.48-4.04H3.1v2.64C4.75 19.86 8.11 22 12 22z" />
                    <path fill="#FBBC05" d="M6.52 13.95A5.96 5.96 0 0 1 6.2 12c0-.68.12-1.34.32-1.95V7.41H3.1A9.97 9.97 0 0 0 2 12c0 1.61.39 3.13 1.1 4.59l3.42-2.64z" />
                    <path fill="#34A853" d="M12 6.01c1.47 0 2.79.51 3.83 1.5l2.87-2.87C16.95 3.01 14.69 2 12 2 8.11 2 4.75 4.14 3.1 7.41l3.42 2.64c.77-2.32 2.93-4.04 5.48-4.04z" />
                  </svg>
                </span>
                <div className="min-w-0 flex-1">
                  <div className="text-xs font-bold text-bim-ink">
                    {busyProvider === "google" ? "Redirecting to Google..." : "Continue with Google"}
                  </div>
                  <div className="text-[11px] text-bim-ink2">
                    {isTH ? "Gmail (@gmail.com) และ Google Workspace" : "Personal Gmail & Google Workspace"}
                  </div>
                </div>
                <ArrowRight className="h-4 w-4 text-bim-brand" />
              </button>

              {/* Microsoft / Outlook / M365 */}
              <button
                type="button"
                disabled={busyProvider !== null}
                onClick={() => void handleOAuthClick("azure")}
                className="flex w-full cursor-pointer items-center gap-3 rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 py-2.5 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft disabled:opacity-60"
              >
                <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-md border border-bim-line bg-white">
                  <svg width="16" height="16" viewBox="0 0 21 21" aria-hidden="true">
                    <rect x="1" y="1" width="9" height="9" fill="#F25022" />
                    <rect x="11" y="1" width="9" height="9" fill="#7FBA00" />
                    <rect x="1" y="11" width="9" height="9" fill="#00A4EF" />
                    <rect x="11" y="11" width="9" height="9" fill="#FFB900" />
                  </svg>
                </span>
                <div className="min-w-0 flex-1">
                  <div className="text-xs font-bold text-bim-ink">
                    {busyProvider === "azure" ? "Redirecting to Microsoft..." : "Continue with Microsoft"}
                  </div>
                  <div className="text-[11px] text-bim-ink2">
                    {isTH ? "Hotmail / Outlook และ Microsoft 365 (M365)" : "Hotmail / Outlook & Corporate M365"}
                  </div>
                </div>
                <ArrowRight className="h-4 w-4 text-bim-brand" />
              </button>
            </div>

            {/* Corporate Email Guide */}
            <div className="mt-3 rounded-lg border border-[#BAE3EE] bg-bim-infoSoft px-3 py-2 text-[11px]">
              <div className="flex items-center gap-1.5 font-bold text-bim-info">
                <Info className="h-3.5 w-3.5 shrink-0" />
                <span>
                  {isTH ? "คำแนะนำสำหรับเมลบริษัท (@cn-thai.co.th / คู่สัญญา)" : "Tip for Corporate & Subcontractor Emails"}
                </span>
              </div>
              <div className="mt-0.5 text-bim-ink2">
                {isTH
                  ? "ทุกอีเมลสามารถใช้ Email OTP ด้านบนได้ทันที ส่วนปุ่ม Google / Microsoft จะผูกเข้ากับบัญชีอีเมลเดียวกันโดยอัตโนมัติ"
                  : "Any email works immediately with Email OTP above; Google and Microsoft OAuth bind seamlessly to the same email identity."}
              </div>
            </div>

            <div className="my-3.5 flex items-center gap-2 text-[11px] text-bim-ink3">
              <div className="h-px flex-1 bg-bim-line" />
              <span>{isTH ? "หรือเข้าใช้งานแบบอื่น" : "Or alternative access"}</span>
              <div className="h-px flex-1 bg-bim-line" />
            </div>

            <div className="grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => setGuestTipOpen((v) => !v)}
                className="inline-flex h-8 cursor-pointer items-center justify-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                <Link2 className="h-3.5 w-3.5 text-bim-brand" />
                <span>Guest Link</span>
              </button>
              <button
                type="button"
                onClick={onEnterDemoMode}
                className="inline-flex h-8 cursor-pointer items-center justify-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                <FlaskConical className="h-3.5 w-3.5 text-bim-ink2" />
                <span>Demo Mode (Offline)</span>
              </button>
            </div>

            {guestTipOpen && (
              <div className="mt-2.5 rounded-md border border-bim-line bg-bim-surfaceAlt px-3 py-2 text-[11px] text-bim-ink2">
                {isTH
                  ? "สำหรับผู้ชมภายนอก ให้เปิดลิงก์จาก Admin ที่มีพารามิเตอร์ ?mode=view&project=... เพื่อดูแบบ Read-Only โดยไม่ต้อง Login"
                  : "External reviewers can open a Read-Only share URL (?mode=view&project=...) generated by a Project Admin without signing in."}
              </div>
            )}
          </div>
        </div>
      </div>

      {/* Simulated OAuth Account Chooser (Local Preview only when Supabase env is unset) */}
      {previewProviderModal && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-bim-ink/40 p-4"
          onClick={() => setPreviewProviderModal(null)}
        >
          <div
            className="w-full max-w-md overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
              <div>
                <div className="text-sm font-bold text-bim-ink">
                  {previewProviderModal === "google"
                    ? isTH
                      ? "เลือกบัญชีทดสอบ Google / Gmail / Workspace"
                      : "Choose Test Google / Workspace Account"
                    : isTH
                    ? "เลือกบัญชีทดสอบ Microsoft / Outlook / M365"
                    : "Choose Test Microsoft / Outlook / M365 Account"}
                </div>
                <div className="text-[11px] text-bim-ink2">
                  {isTH
                    ? "โหมดทดสอบ Local Preview (ยังไม่ได้ตั้งค่า NEXT_PUBLIC_SUPABASE_URL)"
                    : "Local Preview Mode (configure Supabase .env.local for live OAuth)"}
                </div>
              </div>
              <button
                type="button"
                onClick={() => setPreviewProviderModal(null)}
                className="inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                aria-label="Close"
              >
                <X className="h-3.5 w-3.5" />
              </button>
            </div>

            <div className="space-y-2 p-4">
              {modalPersonas.map((p) => (
                <button
                  key={p.id}
                  type="button"
                  onClick={() => handleChoosePreviewPersona(p)}
                  className="flex w-full cursor-pointer items-center gap-3 rounded-lg border border-bim-line bg-bim-surface p-2.5 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft"
                >
                  <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-bim-brand text-xs font-bold text-white">
                    {getInitials(p.displayName)}
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="truncate text-xs font-bold text-bim-ink">{p.displayName}</div>
                    <div className="truncate text-[11px] text-bim-ink2">{p.email}</div>
                    <div className="truncate text-[10px] text-bim-ink3">{p.domainNote}</div>
                  </div>
                  <span
                    className={`shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold ${
                      p.isSuperAdmin
                        ? "bg-bim-goldSoft text-bim-gold"
                        : p.defaultRoleBadge === "Not Invited"
                        ? "bg-bim-warnSoft text-bim-warn"
                        : "bg-bim-brandSoft text-bim-brandDark"
                    }`}
                  >
                    {p.defaultRoleBadge}
                  </span>
                </button>
              ))}
            </div>
          </div>
        </div>
      )}
    </main>
  );
}
