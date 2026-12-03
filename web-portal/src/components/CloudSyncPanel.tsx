"use client";

import React, { useCallback, useEffect, useState } from "react";
import type { CloudSyncActivityLog, CloudSyncTokenPublic } from "@/lib/cloud-sync-shared";

interface CloudSyncPanelProps {
  lang: "th" | "en";
  projectId: string;
  projectCode: string;
  buildingId: string;
  buildingCode: string;
  currentActor: string;
  accessToken?: string | null;
  canManageTokens: boolean;
  canPushToCloud: boolean;
  supabaseReady: boolean;
  lastCloudPullUtc: string | null;
  lastCloudPushUtc: string | null;
  cloudSyncBusy: boolean;
  onPullNow: () => Promise<void>;
  onPushWebNow: () => Promise<void>;
}

export function CloudSyncPanel({
  lang,
  projectId,
  projectCode,
  buildingId,
  buildingCode,
  currentActor,
  accessToken,
  canManageTokens,
  canPushToCloud,
  supabaseReady,
  lastCloudPullUtc,
  lastCloudPushUtc,
  cloudSyncBusy,
  onPullNow,
  onPushWebNow,
}: CloudSyncPanelProps) {
  const isTH = lang === "th";
  const [label, setLabel] = useState("Navisworks Coordinator PC");
  const [tokens, setTokens] = useState<CloudSyncTokenPublic[]>([]);
  const [logs, setLogs] = useState<CloudSyncActivityLog[]>([]);
  const [mode, setMode] = useState<"supabase" | "local_dev">("local_dev");
  const [latestCode, setLatestCode] = useState("");
  const [copied, setCopied] = useState(false);
  const [busy, setBusy] = useState(false);
  const [errMsg, setErrMsg] = useState("");

  const refreshTokens = useCallback(async () => {
    try {
      const sp = new URLSearchParams({ projectId, buildingId });
      const res = await fetch(`/api/cloud-sync/tokens?${sp.toString()}`, {
        cache: "no-store",
        headers: accessToken ? { Authorization: `Bearer ${accessToken}` } : undefined,
      });
      if (!res.ok) return;
      const data = (await res.json()) as {
        mode?: "supabase" | "local_dev";
        tokens?: CloudSyncTokenPublic[];
        logs?: CloudSyncActivityLog[];
      };
      if (data.mode) setMode(data.mode);
      if (Array.isArray(data.tokens)) setTokens(data.tokens);
      if (Array.isArray(data.logs)) setLogs(data.logs);
    } catch {
      // keep existing UI state on transient error
    }
  }, [projectId, buildingId, accessToken]);

  useEffect(() => {
    void refreshTokens();
    const timer = setInterval(() => void refreshTokens(), 8000);
    return () => clearInterval(timer);
  }, [refreshTokens]);

  const handleGenerate = async () => {
    if (!canManageTokens || busy) return;
    setBusy(true);
    setErrMsg("");
    try {
      const originUrl = typeof window !== "undefined" ? window.location.origin : "";
      const res = await fetch("/api/cloud-sync/tokens", {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
        },
        body: JSON.stringify({
          projectId,
          buildingId,
          label: label.trim() || "Navisworks Coordinator PC",
          createdBy: currentActor,
          originUrl,
        }),
      });
      const data = (await res.json()) as {
        error?: string;
        connectionCode?: string;
        token?: CloudSyncTokenPublic;
      };
      if (!res.ok || !data.connectionCode) {
        setErrMsg(data.error || "Failed to generate pairing code.");
      } else {
        setLatestCode(data.connectionCode);
        await refreshTokens();
      }
    } catch (err) {
      setErrMsg(err instanceof Error ? err.message : "Failed to generate pairing code.");
    } finally {
      setBusy(false);
    }
  };

  const handleRevoke = async (tokenId: string) => {
    if (!canManageTokens) return;
    await fetch(`/api/cloud-sync/tokens?tokenId=${encodeURIComponent(tokenId)}`, {
      method: "DELETE",
      headers: accessToken ? { Authorization: `Bearer ${accessToken}` } : undefined,
    });
    await refreshTokens();
  };

  const handleCopyCode = async () => {
    if (!latestCode) return;
    try {
      await navigator.clipboard?.writeText(latestCode);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    } catch {
      // ignore clipboard errors
    }
  };

  return (
    <div className="rounded-lg border border-bim-line bg-bim-surface p-4 lg:col-span-2">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line pb-3">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="text-sm font-bold text-bim-ink">
              ☁️ {isTH ? "ซิงก์ตรง Navisworks ↔ Web Portal (Cloud Sync)" : "Navisworks Direct Cloud Sync"}
            </h2>
            <span
              className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                supabaseReady || mode === "supabase"
                  ? "bg-bim-successSoft text-bim-success"
                  : "bg-bim-infoSoft text-bim-info"
              }`}
            >
              {supabaseReady || mode === "supabase"
                ? "● Supabase Cloud Live"
                : "⚡ Local Cloud Sync Relay"}
            </span>
          </div>
          <p className="mt-0.5 text-xs text-bim-ink2">
            {isTH
              ? `อาคาร: ${projectCode} › ${buildingCode} — Navisworks Coordinator ส่งตรงขึ้น Cloud และรับ Status/รูป After จาก Web Modeler อัตโนมัติ`
              : `Building: ${projectCode} › ${buildingCode} — Navisworks Coordinator pushes updates directly and receives Web Modeler statuses/After photos automatically.`}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          <button
            type="button"
            disabled={cloudSyncBusy}
            onClick={() => void onPullNow()}
            className="rounded-md border border-bim-lineStrong bg-bim-surfaceAlt px-3 py-1.5 text-xs font-semibold text-bim-ink hover:border-bim-brand hover:text-bim-brandDark disabled:opacity-50"
          >
            {cloudSyncBusy ? "⏳ Syncing..." : isTH ? "⬇️ ดึงอัปเดตจาก Navisworks" : "⬇️ Pull Navisworks"}
          </button>
          {canPushToCloud && (
            <button
              type="button"
              disabled={cloudSyncBusy}
              onClick={() => void onPushWebNow()}
              className="rounded-md bg-bim-brand px-3 py-1.5 text-xs font-semibold text-white hover:bg-bim-brandDark disabled:opacity-50"
            >
              {isTH ? "⬆️ ส่งอัปเดตเว็บกลับ Navisworks" : "⬆️ Push Web Changes"}
            </button>
          )}
        </div>
      </div>

      <div className="mt-2 flex flex-wrap gap-3 text-[10.5px] text-bim-ink3">
        <span>
          {isTH ? "รับข้อมูลล่าสุด:" : "Last Pulled:"}{" "}
          <b className="text-bim-ink">{lastCloudPullUtc ? new Date(lastCloudPullUtc).toLocaleTimeString() : "—"}</b>
        </span>
        <span>
          {isTH ? "ส่งขึ้นล่าสุด:" : "Last Web Push:"}{" "}
          <b className="text-bim-ink">{lastCloudPushUtc ? new Date(lastCloudPushUtc).toLocaleTimeString() : "—"}</b>
        </span>
      </div>

      <div className="mt-3 grid grid-cols-1 gap-3 lg:grid-cols-2">
        {/* Pairing Code Card */}
        <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
          <div className="text-xs font-bold text-bim-ink">
            🔑 {isTH ? "สร้างรหัสเชื่อมต่อสำหรับ Navisworks (Pairing Code)" : "Navisworks Pairing Code"}
          </div>
          <p className="mt-0.5 text-[11px] text-bim-ink2">
            {isTH
              ? "สร้างรหัส 1 ครั้ง แล้วนำไปวางใน Navisworks → Team Sync Hub → ช่อง Cloud Pairing Code"
              : "Generate once and paste into Navisworks → Team Sync Hub → Cloud Pairing Code."}
          </p>

          {canManageTokens ? (
            <div className="mt-2.5 flex flex-wrap gap-1.5">
              <input
                type="text"
                value={label}
                onChange={(e) => setLabel(e.target.value)}
                placeholder="Navisworks Coordinator PC"
                className="h-8 min-w-[180px] flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none"
              />
              <button
                type="button"
                disabled={busy}
                onClick={() => void handleGenerate()}
                className="h-8 rounded-md bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark disabled:opacity-50"
              >
                {busy ? "⏳..." : isTH ? "+ สร้างรหัสเชื่อม" : "+ Generate Code"}
              </button>
            </div>
          ) : (
            <div className="mt-2 rounded border border-bim-line bg-bim-surface px-2.5 py-1.5 text-[11px] text-bim-ink3">
              🔒 {isTH ? "เฉพาะ BIM Coordinator / Admin เท่านั้นที่สร้าง Token ได้" : "Only Coordinator / Admin can generate pairing tokens."}
            </div>
          )}

          {errMsg && (
            <div className="mt-2 rounded border border-bim-danger/30 bg-bim-dangerSoft p-2 text-[11px] text-bim-danger">
              {errMsg}
            </div>
          )}

          {latestCode && (
            <div className="mt-2.5 rounded-md border border-bim-brand/40 bg-bim-brandSoft/50 p-2.5">
              <div className="mb-1 flex items-center justify-between gap-2">
                <span className="text-[10.5px] font-bold text-bim-brandDark">
                  ✓ {isTH ? "คัดลอกรหัสนี้ไปวางใน Navisworks:" : "Copy this code into Navisworks:"}
                </span>
                <button
                  type="button"
                  onClick={() => void handleCopyCode()}
                  className="rounded border border-bim-brand bg-bim-surface px-2 py-0.5 text-[10px] font-bold text-bim-brandDark hover:bg-bim-brand hover:text-white"
                >
                  {copied ? "✓ Copied!" : "📋 Copy Code"}
                </button>
              </div>
              <code className="block break-all rounded border border-bim-lineStrong bg-bim-surface p-2 font-mono text-[10px] text-bim-ink">
                {latestCode}
              </code>
            </div>
          )}

          {tokens.length > 0 && (
            <div className="mt-2.5 space-y-1">
              <div className="text-[10px] font-bold uppercase tracking-wide text-bim-ink3">
                {isTH ? `อุปกรณ์ที่เชื่อมต่อ (${tokens.length})` : `Connected Tokens (${tokens.length})`}
              </div>
              {tokens.slice(0, 5).map((t) => (
                <div
                  key={t.id}
                  className="flex items-center justify-between gap-2 rounded border border-bim-line bg-bim-surface px-2.5 py-1.5 text-[11px]"
                >
                  <div className="min-w-0">
                    <div className="truncate font-bold text-bim-ink">
                      {t.label}{" "}
                      <span
                        className={`ml-1 rounded-full px-1.5 py-0.2 text-[9px] font-bold ${
                          t.isActive ? "bg-bim-successSoft text-bim-success" : "bg-bim-neutralSoft text-bim-ink3"
                        }`}
                      >
                        {t.isActive ? "Active" : "Revoked"}
                      </span>
                    </div>
                    <div className="text-[10px] text-bim-ink3">
                      {t.tokenPrefix} ·{" "}
                      {t.lastUsedAtUtc
                        ? `Last: ${new Date(t.lastUsedAtUtc).toLocaleTimeString()}`
                        : isTH
                          ? "ยังไม่เคยเชื่อมต่อ"
                          : "Never connected"}
                    </div>
                  </div>
                  {canManageTokens && t.isActive && (
                    <button
                      type="button"
                      onClick={() => void handleRevoke(t.id)}
                      className="shrink-0 rounded border border-bim-danger/30 bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                    >
                      {isTH ? "ยกเลิก" : "Revoke"}
                    </button>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Live Sync Activity Feed */}
        <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
          <div className="mb-1.5 flex items-center justify-between">
            <span className="text-xs font-bold text-bim-ink">
              📡 {isTH ? "ประวัติการซิงก์ Cloud ล่าสุด" : "Recent Cloud Sync Feed"}
            </span>
            <button
              type="button"
              onClick={() => void refreshTokens()}
              className="text-[10.5px] font-semibold text-bim-brandDark hover:underline"
            >
              ↻ {isTH ? "รีเฟรช" : "Refresh"}
            </button>
          </div>
          {logs.length === 0 ? (
            <div className="rounded border border-bim-line bg-bim-surface p-4 text-center text-[11px] text-bim-ink3">
              {isTH
                ? "ยังไม่มีประวัติการซิงก์ผ่าน Cloud ในอาคารนี้"
                : "No Cloud Sync activity recorded for this building yet."}
            </div>
          ) : (
            <div className="max-h-56 space-y-1.5 overflow-y-auto">
              {logs.map((l) => (
                <div
                  key={l.id}
                  className="rounded border border-bim-line bg-bim-surface px-2.5 py-1.5 text-[11px]"
                >
                  <div className="flex items-center justify-between gap-1.5">
                    <span
                      className={`rounded-full px-1.5 py-0.5 text-[9px] font-bold ${
                        l.direction === "navis_to_web"
                          ? "bg-bim-brandSoft text-bim-brandDark"
                          : "bg-bim-successSoft text-bim-success"
                      }`}
                    >
                      {l.direction === "navis_to_web" ? "Navis → Web" : "Web → Navis"}
                    </span>
                    <span className="text-[10px] text-bim-ink3">
                      {new Date(l.occurredAtUtc).toLocaleTimeString()} · {l.actor}
                    </span>
                  </div>
                  <div className="mt-1 font-medium text-bim-ink">{l.summary}</div>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
