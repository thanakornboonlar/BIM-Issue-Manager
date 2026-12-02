"use client";

import React, { useState } from "react";
import {
  DEFAULT_LOCAL_PREVIEW_PERSONAS,
  getInitials,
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
}

export function AuthSignInScreen({
  lang,
  supabaseReady,
  onToggleLang,
  onLocalSignIn,
  onEnterDemoMode,
}: AuthSignInScreenProps) {
  const isTH = lang === "th";
  const [busyProvider, setBusyProvider] = useState<"google" | "azure" | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [previewProviderModal, setPreviewProviderModal] = useState<"google" | "azure" | null>(null);
  const [guestTipOpen, setGuestTipOpen] = useState(false);

  const handleOAuthClick = async (provider: "google" | "azure") => {
    setErrorMsg(null);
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
      const redirectTo = `${window.location.origin}/auth/callback`;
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

  const handleChoosePreviewPersona = (p: LocalPreviewPersona) => {
    setPreviewProviderModal(null);
    onLocalSignIn({
      id: p.id,
      email: p.email,
      displayName: p.displayName,
      provider: p.provider as AuthProviderKind,
      providerLabel: p.providerLabel,
      isSuperAdmin: p.isSuperAdmin,
      isDemo: false,
    });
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
              Unified Web Portal · Option A (Super Admin + Project Roles)
            </div>
          </div>
        </div>

        <div className="flex items-center gap-2">
          <span
            className={`rounded-full px-2.5 py-0.5 text-[10.5px] font-bold ${
              supabaseReady ? "bg-bim-successSoft text-bim-success" : "bg-bim-warnSoft text-bim-warn"
            }`}
          >
            {supabaseReady ? "● Supabase OAuth Live" : "● Local Preview Mode"}
          </span>
          <button
            type="button"
            onClick={onToggleLang}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-bold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            {isTH ? "TH / EN" : "EN / TH"}
          </button>
        </div>
      </header>

      {/* Center Split Login Card */}
      <div className="mx-auto flex w-full max-w-[1000px] flex-1 items-center px-4 py-8">
        <div className="grid w-full grid-cols-1 overflow-hidden rounded-xl border border-bim-line bg-bim-surface shadow-md md:grid-cols-[1.06fr_1fr]">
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
                  ? "เข้าสู่ระบบทีม BIM ด้วย Gmail หรือ Outlook / เมลบริษัท"
                  : "Sign in with your Google or Microsoft corporate email"}
              </h1>
              <p className="mt-1.5 text-xs text-bim-ink2">
                {isTH
                  ? "ไม่ต้องตั้งรหัสผ่านใหม่ ระบบตรวจสอบอีเมลจาก OAuth แล้วจับคู่สิทธิ์ Super Admin / TeamAdmin / Assignee / Watcher ให้อัตโนมัติ"
                  : "Zero passwords needed. Verified OAuth emails automatically resolve Super Admin, TeamAdmin, Assignee, and Watcher permissions."}
              </p>

              <div className="mt-4 space-y-2.5">
                <div className="flex items-start gap-2.5 rounded-lg border border-bim-line bg-bim-surface p-2.5">
                  <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded bg-bim-goldSoft text-xs">
                    👑
                  </span>
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "แบบ A — ควบคุมระดับองค์กรด้วย Super Admin" : "Option A — Enterprise Super Admin Governance"}
                    </div>
                    <div className="text-[11px] text-bim-ink2">
                      {isTH
                        ? "เฉพาะ Super Admin สร้างโปรเจกต์ใหม่ได้ ส่วน TeamAdmin จัดการสมาชิกและโมเดลในโปรเจกต์ของตน"
                        : "Only Super Admins can create/delete projects; TeamAdmins manage members and 3D models per project."}
                    </div>
                  </div>
                </div>

                <div className="flex items-start gap-2.5 rounded-lg border border-bim-line bg-bim-surface p-2.5">
                  <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded bg-bim-brandSoft text-xs">
                    🔗
                  </span>
                  <div>
                    <div className="text-xs font-bold text-bim-ink">
                      {isTH ? "ซิงก์รายชื่อจาก team_directory.json & RLS" : "Linked to team_directory.json & Supabase RLS"}
                    </div>
                    <div className="text-[11px] text-bim-ink2">
                      {isTH
                        ? "เห็นเฉพาะโปรเจกต์และอาคารที่อีเมลของคุณได้รับเชิญเท่านั้น"
                        : "Strict project-level isolation enforced at the PostgreSQL RLS layer."}
                    </div>
                  </div>
                </div>
              </div>
            </div>

            <div className="border-t border-bim-line pt-3.5">
              <div className="mb-2 text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
                {isTH ? "บัญชีและโดเมนอีเมลที่รองรับ" : "Supported Email Providers & Domains"}
              </div>
              <div className="flex flex-wrap gap-1.5">
                <span className="rounded-full border border-[#C6DCF7] bg-bim-brandSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                  @gmail.com
                </span>
                <span className="rounded-full border border-[#BAE3EE] bg-bim-infoSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-info">
                  Google Workspace
                </span>
                <span className="rounded-full border border-[#C6DCF7] bg-bim-brandSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-brandDark">
                  @outlook.com / @hotmail.com
                </span>
                <span className="rounded-full border border-[#BAE3EE] bg-bim-infoSoft px-2.5 py-0.5 text-[10.5px] font-bold text-bim-info">
                  Microsoft 365 / Entra ID
                </span>
              </div>
            </div>
          </div>

          {/* Right Panel: Sign In Actions */}
          <div className="flex flex-col justify-center p-7">
            <h2 className="text-lg font-bold text-bim-ink">
              {isTH ? "เข้าสู่ระบบ (Sign In)" : "Sign In"}
            </h2>
            <p className="mt-1 text-xs text-bim-ink2">
              {isTH ? "เลือกผู้ให้บริการอีเมลของคุณเพื่อเข้าสู่ Workspace" : "Select your email provider to open your BIM workspace"}
            </p>

            {errorMsg && (
              <div className="mt-3 rounded-md border border-bim-danger/30 bg-bim-dangerSoft px-3 py-2 text-xs font-semibold text-bim-danger">
                {errorMsg}
              </div>
            )}

            <div className="mt-4 space-y-2.5">
              {/* Google / Gmail / Google Workspace */}
              <button
                type="button"
                disabled={busyProvider !== null}
                onClick={() => void handleOAuthClick("google")}
                className="flex w-full items-center gap-3 rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 py-3 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft disabled:opacity-60"
              >
                <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md border border-bim-line bg-white">
                  <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true">
                    <path fill="#EA4335" d="M12 10.2v3.9h5.5c-.24 1.25-.96 2.31-2.04 3.02l3.3 2.56c1.92-1.77 3.04-4.38 3.04-7.48 0-.72-.06-1.41-.19-2.08H12z" />
                    <path fill="#4285F4" d="M12 22c2.7 0 4.96-.9 6.62-2.42l-3.3-2.56c-.91.61-2.08.97-3.32.97-2.55 0-4.71-1.72-5.48-4.04H3.1v2.64C4.75 19.86 8.11 22 12 22z" />
                    <path fill="#FBBC05" d="M6.52 13.95A5.96 5.96 0 0 1 6.2 12c0-.68.12-1.34.32-1.95V7.41H3.1A9.97 9.97 0 0 0 2 12c0 1.61.39 3.13 1.1 4.59l3.42-2.64z" />
                    <path fill="#34A853" d="M12 6.01c1.47 0 2.79.51 3.83 1.5l2.87-2.87C16.95 3.01 14.69 2 12 2 8.11 2 4.75 4.14 3.1 7.41l3.42 2.64c.77-2.32 2.93-4.04 5.48-4.04z" />
                  </svg>
                </span>
                <div className="min-w-0 flex-1">
                  <div className="text-sm font-bold text-bim-ink">
                    {busyProvider === "google" ? "Redirecting to Google..." : "Continue with Google"}
                  </div>
                  <div className="text-[11px] text-bim-ink2">
                    {isTH
                      ? "Gmail ส่วนตัว (@gmail.com) และ Google Workspace (เมลบริษัท)"
                      : "Personal Gmail (@gmail.com) & Corporate Google Workspace"}
                  </div>
                </div>
                <span className="text-sm font-bold text-bim-brand">→</span>
              </button>

              {/* Microsoft / Outlook / M365 */}
              <button
                type="button"
                disabled={busyProvider !== null}
                onClick={() => void handleOAuthClick("azure")}
                className="flex w-full items-center gap-3 rounded-lg border border-bim-lineStrong bg-bim-surface px-3.5 py-3 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft disabled:opacity-60"
              >
                <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md border border-bim-line bg-white">
                  <svg width="18" height="18" viewBox="0 0 21 21" aria-hidden="true">
                    <rect x="1" y="1" width="9" height="9" fill="#F25022" />
                    <rect x="11" y="1" width="9" height="9" fill="#7FBA00" />
                    <rect x="1" y="11" width="9" height="9" fill="#00A4EF" />
                    <rect x="11" y="11" width="9" height="9" fill="#FFB900" />
                  </svg>
                </span>
                <div className="min-w-0 flex-1">
                  <div className="text-sm font-bold text-bim-ink">
                    {busyProvider === "azure" ? "Redirecting to Microsoft..." : "Continue with Microsoft"}
                  </div>
                  <div className="text-[11px] text-bim-ink2">
                    {isTH
                      ? "Outlook / Hotmail และ Microsoft 365 / Entra ID (เมลบริษัท)"
                      : "Outlook / Hotmail & Corporate Microsoft 365 / Entra ID"}
                  </div>
                </div>
                <span className="text-sm font-bold text-bim-brand">→</span>
              </button>
            </div>

            {/* Corporate Email Guide */}
            <div className="mt-3 rounded-lg border border-[#BAE3EE] bg-bim-infoSoft px-3 py-2.5 text-[11px]">
              <div className="font-bold text-bim-info">
                💡 {isTH ? "เมลบริษัท (@company.co.th) กดปุ่มไหน?" : "Which button for Corporate Email (@company.co.th)?"}
              </div>
              <ul className="mt-1 list-disc space-y-0.5 pl-4 text-bim-ink2">
                <li>
                  {isTH
                    ? "บริษัทใช้ Gmail / Google Workspace → กด Continue with Google"
                    : "Company uses Gmail / Google Workspace → Continue with Google"}
                </li>
                <li>
                  {isTH
                    ? "บริษัทใช้ Outlook / Microsoft Teams / M365 → กด Continue with Microsoft"
                    : "Company uses Outlook / Microsoft Teams / M365 → Continue with Microsoft"}
                </li>
              </ul>
            </div>

            <div className="my-4 flex items-center gap-2 text-[11px] text-bim-ink3">
              <div className="h-px flex-1 bg-bim-line" />
              <span>{isTH ? "หรือเข้าใช้งานแบบอื่น" : "Or alternative access"}</span>
              <div className="h-px flex-1 bg-bim-line" />
            </div>

            <div className="grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => setGuestTipOpen((v) => !v)}
                className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                🔗 {isTH ? "Guest Link" : "Guest Link"}
              </button>
              <button
                type="button"
                onClick={onEnterDemoMode}
                className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
              >
                🧪 {isTH ? "Demo Mode (Offline)" : "Demo Mode (Offline)"}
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
                className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-xs font-bold text-bim-ink2 hover:bg-bim-surfaceAlt"
              >
                ✕
              </button>
            </div>

            <div className="space-y-2 p-4">
              {modalPersonas.map((p) => (
                <button
                  key={p.id}
                  type="button"
                  onClick={() => handleChoosePreviewPersona(p)}
                  className="flex w-full items-center gap-3 rounded-lg border border-bim-line bg-bim-surface p-2.5 text-left transition hover:border-bim-brand hover:bg-bim-brandSoft"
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
