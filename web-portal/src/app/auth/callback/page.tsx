"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useState } from "react";
import { createBrowserSupabase } from "@/lib/supabase";
import { sanitizeReturnPath } from "@/lib/portal-routes";

export default function AuthCallbackPage() {
  const [statusMsg, setStatusMsg] = useState("กำลังยืนยันตัวตนและจับคู่สิทธิ์ทีม BIM...");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  useEffect(() => {
    let active = true;

    async function completeOAuth() {
      try {
        const params = new URLSearchParams(window.location.search);
        const hashParams = new URLSearchParams(window.location.hash.replace(/^#/, ""));
        const queryNext = params.get("next");
        const storedNext = window.sessionStorage.getItem("bim_post_auth_redirect");
        const targetNext = sanitizeReturnPath(queryNext, sanitizeReturnPath(storedNext, "/projects"));
        window.sessionStorage.removeItem("bim_post_auth_redirect");

        const errCode = params.get("error_code") || hashParams.get("error_code") || "";
        const err =
          params.get("error_description") ||
          params.get("error") ||
          hashParams.get("error_description") ||
          hashParams.get("error");
        if (err || errCode) {
          if (active) {
            if (errCode === "otp_expired") {
              setErrorMsg(
                "ลิงก์ยืนยันทางอีเมลหมดอายุหรือถูกระบบความปลอดภัยอีเมล (Outlook/Safe Links) สแกนใช้ล่วงหน้าแล้ว — กรุณากลับไปขอรหัสแล้วพิมพ์ \"รหัส OTP ตัวเลข 6 หลัก\" แทนการคลิกลิงก์ (Email link expired / pre-scanned by Safe Links. Enter the 6-digit OTP code on the sign-in screen instead.)"
              );
            } else {
              setErrorMsg(err || errCode);
            }
          }
          return;
        }

        const supabase = createBrowserSupabase();
        if (!supabase) {
          window.location.replace(targetNext);
          return;
        }

        const code = params.get("code");
        if (code) {
          const { error: exErr } = await supabase.auth.exchangeCodeForSession(code);
          if (exErr) {
            if (active) setErrorMsg(exErr.message);
            return;
          }
        } else if (hashParams.get("access_token")) {
          // Ensure @supabase/supabase-js parses and persists the implicit/magic-link hash session
          await supabase.auth.getSession();
        }

        // Bind any pending pre-invited email rows in app_admins / project_members to auth.uid()
        try {
          await supabase.rpc("fn_claim_my_memberships");
        } catch {
          // Soft fallback if migration 003 has not been applied yet
        }

        if (active) {
          setStatusMsg("ยืนยันตัวตนสำเร็จ กำลังพาไปยังหน้าถัดไป...");
          window.location.replace(targetNext);
        }
      } catch (ex) {
        if (active) {
          setErrorMsg(ex instanceof Error ? ex.message : "OAuth sign-in callback failed.");
        }
      }
    }

    void completeOAuth();
    return () => {
      active = false;
    };
  }, []);

  return (
    <main className="flex min-h-screen items-center justify-center bg-bim-canvas p-4">
      <div className="w-full max-w-md rounded-xl border border-bim-line bg-bim-surface p-6 text-center shadow-md">
        <div className="mx-auto mb-3 flex h-11 w-11 items-center justify-center rounded-[24%] bg-bim-brand text-xl font-bold text-white shadow">
          B
        </div>
        <h1 className="text-base font-bold text-bim-ink">BIM Issue Manager</h1>
        {errorMsg ? (
          <>
            <p className="mt-2 rounded-md border border-bim-dangerSoft bg-bim-dangerSoft px-3 py-2 text-xs font-semibold text-bim-danger">
              {errorMsg}
            </p>
            <RichTooltip layout="contents" title="กลับหน้าเว็บ / Back to portal"
              description="กลับไปหน้าเริ่มต้นของเว็บ / Return to the portal home."
              hint="กด Enter เพื่อเปิด / Press Enter to open.">
              <button
                type="button"
                onClick={() => window.location.replace("/")}
                className="mt-4 h-8 cursor-pointer rounded-md bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                กลับหน้าเข้าสู่ระบบ (Back to Sign In)
              </button>
            </RichTooltip>
          </>
        ) : (
          <p className="mt-2 text-xs text-bim-ink2">{statusMsg}</p>
        )}
      </div>
    </main>
  );
}
