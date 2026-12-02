"use client";

import React, { useEffect, useState } from "react";
import { createBrowserSupabase } from "@/lib/supabase";

export default function AuthCallbackPage() {
  const [statusMsg, setStatusMsg] = useState("กำลังยืนยันตัวตนและจับคู่สิทธิ์ทีม BIM...");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  useEffect(() => {
    let active = true;

    async function completeOAuth() {
      try {
        const params = new URLSearchParams(window.location.search);
        const err = params.get("error_description") || params.get("error");
        if (err) {
          if (active) setErrorMsg(err);
          return;
        }

        const supabase = createBrowserSupabase();
        if (!supabase) {
          window.location.replace("/");
          return;
        }

        const code = params.get("code");
        if (code) {
          const { error: exErr } = await supabase.auth.exchangeCodeForSession(code);
          if (exErr) {
            if (active) setErrorMsg(exErr.message);
            return;
          }
        }

        // Bind any pending pre-invited email rows in app_admins / project_members to auth.uid()
        try {
          await supabase.rpc("fn_claim_my_memberships");
        } catch {
          // Soft fallback if migration 003 has not been applied yet
        }

        if (active) {
          setStatusMsg("ยืนยันตัวตนสำเร็จ กำลังเข้าสู่ระบบ...");
          window.location.replace("/");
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
            <button
              type="button"
              onClick={() => window.location.replace("/")}
              className="mt-4 h-8 rounded-md bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
            >
              กลับหน้าเข้าสู่ระบบ (Back to Sign In)
            </button>
          </>
        ) : (
          <p className="mt-2 text-xs text-bim-ink2">{statusMsg}</p>
        )}
      </div>
    </main>
  );
}
