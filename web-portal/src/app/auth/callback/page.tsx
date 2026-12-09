"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useState } from "react";
import { REAUTH_BROADCAST_CHANNEL, type ReAuthPopupMessage } from "@/lib/auth-fetch";
import { createBrowserSupabase } from "@/lib/supabase";
import { sanitizeReturnPath } from "@/lib/portal-routes";

function notifyReAuthOpener(payload: { ok: boolean; error?: string }): void {
  const message: ReAuthPopupMessage = {
    type: "bim_reauth_complete",
    ok: payload.ok,
    error: payload.error,
  };
  try {
    if (typeof BroadcastChannel !== "undefined") {
      const bc = new BroadcastChannel(REAUTH_BROADCAST_CHANNEL);
      bc.postMessage(message);
      bc.close();
    }
  } catch {
    // ignore BroadcastChannel failures on restricted contexts
  }
  try {
    if (typeof window !== "undefined" && window.opener && !window.opener.closed) {
      window.opener.postMessage(message, window.location.origin);
    }
  } catch {
    // ignore COOP opener restrictions
  }
}

export default function AuthCallbackPage() {
  const [statusMsg, setStatusMsg] = useState("กำลังยืนยันตัวตนและจับคู่สิทธิ์ทีม BIM...");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [isPopupMode, setIsPopupMode] = useState(false);
  const [popupCompleted, setPopupCompleted] = useState(false);

  useEffect(() => {
    let active = true;

    async function completeOAuth() {
      const params = new URLSearchParams(window.location.search);
      const isPopup = params.get("popup") === "1";
      if (active) setIsPopupMode(isPopup);

      try {
        const hashParams = new URLSearchParams(window.location.hash.replace(/^#/, ""));
        const queryNext = params.get("next");
        const storedNext = window.sessionStorage.getItem("bim_post_auth_redirect");
        const targetNext = sanitizeReturnPath(queryNext, sanitizeReturnPath(storedNext, "/projects"));
        if (!isPopup) {
          window.sessionStorage.removeItem("bim_post_auth_redirect");
        }

        const errCode = params.get("error_code") || hashParams.get("error_code") || "";
        const err =
          params.get("error_description") ||
          params.get("error") ||
          hashParams.get("error_description") ||
          hashParams.get("error");
        if (err || errCode) {
          const formattedErr =
            errCode === "otp_expired"
              ? "ลิงก์ยืนยันทางอีเมลหมดอายุหรือถูกระบบความปลอดภัยอีเมล (Outlook/Safe Links) สแกนใช้ล่วงหน้าแล้ว — กรุณากลับไปขอรหัสแล้วพิมพ์ \"รหัส OTP ตัวเลข 6 หลัก\" แทนการคลิกลิงก์ (Email link expired / pre-scanned by Safe Links. Enter the 6-digit OTP code on the sign-in screen instead.)"
              : err || errCode;
          if (isPopup) {
            notifyReAuthOpener({ ok: false, error: formattedErr });
          }
          if (active) {
            setErrorMsg(formattedErr);
          }
          return;
        }

        const supabase = createBrowserSupabase();
        if (!supabase) {
          if (isPopup) {
            notifyReAuthOpener({ ok: false, error: "Supabase client unavailable." });
            if (active) setErrorMsg("Supabase client unavailable.");
          } else {
            window.location.replace(targetNext);
          }
          return;
        }

        const code = params.get("code");
        if (code) {
          const { error: exErr } = await supabase.auth.exchangeCodeForSession(code);
          if (exErr) {
            if (isPopup) notifyReAuthOpener({ ok: false, error: exErr.message });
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

        if (isPopup) {
          notifyReAuthOpener({ ok: true });
          if (active) {
            setPopupCompleted(true);
            setStatusMsg("ยืนยันตัวตนสำเร็จแล้ว กำลังปิดหน้าต่างนี้...");
          }
          try {
            window.close();
          } catch {
            // fallback UI below lets user close manually if browser blocks window.close()
          }
          return;
        }

        if (active) {
          setStatusMsg("ยืนยันตัวตนสำเร็จ กำลังพาไปยังหน้าถัดไป...");
          window.location.replace(targetNext);
        }
      } catch (ex) {
        const msg = ex instanceof Error ? ex.message : "OAuth sign-in callback failed.";
        if (isPopup) {
          notifyReAuthOpener({ ok: false, error: msg });
        }
        if (active) {
          setErrorMsg(msg);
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
            {isPopupMode ? (
              <RichTooltip layout="contents" title="ปิดหน้าต่างนี้ / Close Window"
                description="ปิดหน้าต่างยืนยันตัวตน / Close this authentication window.">
                <button
                  type="button"
                  onClick={() => window.close()}
                  className="mt-4 h-8 cursor-pointer rounded-md bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  ปิดหน้าต่างนี้ (Close Window)
                </button>
              </RichTooltip>
            ) : (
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
            )}
          </>
        ) : (
          <>
            <p className="mt-2 text-xs text-bim-ink2">{statusMsg}</p>
            {isPopupMode && popupCompleted && (
              <RichTooltip layout="contents" title="ปิดหน้าต่างนี้ / Close Window"
                description="หากหน้าต่างไม่ปิดอัตโนมัติ สามารถกดปุ่มนี้เพื่อกลับไปยังหน้าหลัก">
                <button
                  type="button"
                  onClick={() => window.close()}
                  className="mt-4 h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-4 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                >
                  ปิดหน้าต่างนี้ (Close Window)
                </button>
              </RichTooltip>
            )}
          </>
        )}
      </div>
    </main>
  );
}
