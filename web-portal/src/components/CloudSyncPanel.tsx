"use client";

import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { AlertCircle, Check, ChevronDown, Clock, Cloud, Copy, KeyRound, Lock, Plus, Radio, RefreshCw, Trash2 } from "lucide-react";
import { RichTooltip } from "@/components/ui/RichTooltip";
import { portalAuthFetch } from "@/lib/auth-fetch";
import type { CloudSyncActivityLog, CloudSyncTokenPublic } from "@/lib/cloud-sync-shared";

interface CloudSyncPanelProps {
  lang: "th" | "en";
  projectId: string;
  buildingId: string;
  accessToken?: string | null;
  canManageTokens: boolean;
  supabaseReady: boolean;
  lastCloudPullUtc: string | null;
  lastCloudPushUtc: string | null;
  cloudSyncBusy: boolean;
  onPullNow?: () => Promise<void>;
}

const actionClass = "inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-canvas hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand disabled:cursor-not-allowed disabled:opacity-50 motion-reduce:transition-none";
const defaultDeviceName = "Navisworks Coordinator PC";

export function CloudSyncPanel({
  lang, projectId, buildingId, accessToken, canManageTokens, supabaseReady,
  lastCloudPullUtc, lastCloudPushUtc, cloudSyncBusy, onPullNow,
}: CloudSyncPanelProps) {
  const isTH = lang === "th";
  const [label, setLabel] = useState("");
  const [tokens, setTokens] = useState<CloudSyncTokenPublic[]>([]);
  const [logs, setLogs] = useState<CloudSyncActivityLog[]>([]);
  const [mode, setMode] = useState<"supabase" | "local_dev" | null>(null);
  const [latestCode, setLatestCode] = useState<{ code: string; tokenId: string } | null>(null);
  const [copied, setCopied] = useState(false);
  const [tokenAction, setTokenAction] = useState<"generate" | "revoke" | null>(null);
  const [tokenError, setTokenError] = useState<"generate" | "revoke" | "copy" | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [refreshError, setRefreshError] = useState(false);
  const requestIdRef = useRef(0);
  const appliedRequestRef = useRef(0);
  const deviceId = useId();

  const refreshTokens = useCallback(async () => {
    const requestId = ++requestIdRef.current;
    try {
      const query = new URLSearchParams({ projectId, buildingId });
      const res = await portalAuthFetch(
        `/api/cloud-sync/tokens?${query}`,
        {
          cache: "no-store",
          headers: accessToken ? { Authorization: `Bearer ${accessToken}` } : undefined,
        },
        { mode: "background" }
      );
      if (!res.ok) return false;
      const data = (await res.json()) as {
        mode?: "supabase" | "local_dev";
        tokens?: CloudSyncTokenPublic[];
        logs?: CloudSyncActivityLog[];
      };
      if (requestId > appliedRequestRef.current) {
        appliedRequestRef.current = requestId;
        if (data.mode) setMode(data.mode);
        if (Array.isArray(data.tokens)) {
          const refreshedTokens = data.tokens;
          setTokens(refreshedTokens);
          setLatestCode((current) => current && refreshedTokens.some((token) => token.id === current.tokenId && !token.isActive) ? null : current);
        }
        if (Array.isArray(data.logs)) setLogs(data.logs);
        setRefreshError(false);
      }
      return true;
    } catch {
      return false;
    }
  }, [projectId, buildingId, accessToken]);

  useEffect(() => {
    void refreshTokens();
    const timer = window.setInterval(() => void refreshTokens(), 8000);
    return () => window.clearInterval(timer);
  }, [refreshTokens]);

  useEffect(() => {
    if (!copied) return;
    const timer = window.setTimeout(() => setCopied(false), 2000);
    return () => window.clearTimeout(timer);
  }, [copied]);

  const handleRefresh = async () => {
    setRefreshing(true);
    setRefreshError(false);
    const [feed, pull] = await Promise.allSettled([refreshTokens(), onPullNow?.()]);
    setRefreshError(feed.status === "rejected" || !feed.value || pull.status === "rejected");
    setRefreshing(false);
  };

  const handleGenerate = async () => {
    if (!canManageTokens || tokenAction) return;
    setTokenAction("generate");
    setTokenError(null);
    try {
      const res = await portalAuthFetch(
        "/api/cloud-sync/tokens",
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
          },
          body: JSON.stringify({ projectId, buildingId, label: label.trim() || defaultDeviceName, originUrl: window.location.origin }),
        },
        { mode: "interactive" }
      );
      const data = (await res.json()) as { connectionCode?: string; token?: CloudSyncTokenPublic };
      if (!res.ok || !data.connectionCode || !data.token) {
        setTokenError("generate");
        return;
      }
      // Responses started before the mutation can still contain the old token list.
      appliedRequestRef.current = requestIdRef.current;
      const token = data.token;
      setTokens((current) => [token, ...current.filter((item) => item.id !== token.id)]);
      setCopied(false);
      setLatestCode({ code: data.connectionCode, tokenId: token.id });
      await refreshTokens();
    } catch {
      setTokenError("generate");
    } finally {
      setTokenAction(null);
    }
  };

  const handleRevoke = async (tokenId: string) => {
    if (!canManageTokens || tokenAction) return;
    setTokenAction("revoke");
    setTokenError(null);
    try {
      const res = await portalAuthFetch(
        `/api/cloud-sync/tokens?tokenId=${encodeURIComponent(tokenId)}`,
        {
          method: "DELETE",
          headers: accessToken ? { Authorization: `Bearer ${accessToken}` } : undefined,
        },
        { mode: "interactive" }
      );
      if (!res.ok) {
        setTokenError("revoke");
        return;
      }
      appliedRequestRef.current = requestIdRef.current;
      setTokens((current) => current.map((token) => token.id === tokenId ? { ...token, isActive: false } : token));
      setLatestCode((current) => current?.tokenId === tokenId ? null : current);
      await refreshTokens();
    } catch {
      setTokenError("revoke");
    } finally {
      setTokenAction(null);
    }
  };

  const handleCopyCode = async () => {
    if (!latestCode) return;
    setTokenError(null);
    try {
      await navigator.clipboard.writeText(latestCode.code);
      setCopied(true);
    } catch {
      setTokenError("copy");
    }
  };

  const dateTime = useMemo(() => new Intl.DateTimeFormat(isTH ? "th-TH" : "en-GB", {
    month: "short", day: "numeric", hour: "2-digit", minute: "2-digit",
  }), [isTH]);
  const formatTime = (utc: string | null | undefined) => {
    const time = Date.parse(utc ?? "");
    return Number.isFinite(time) ? dateTime.format(time) : null;
  };
  const latestSyncUtc = [lastCloudPullUtc, lastCloudPushUtc, logs[0]?.occurredAtUtc]
    .filter((utc): utc is string => Boolean(utc && Number.isFinite(Date.parse(utc))))
    .sort((a, b) => Date.parse(b) - Date.parse(a))[0];
  const activeTokens = tokens.filter((token) => token.isActive);
  const isCloud = mode === null ? supabaseReady : mode === "supabase";
  const refreshLabel = isTH ? "รีเฟรช" : "Refresh";
  const legacyLabel = isTH ? "ขั้นสูง: รหัสเชื่อมต่อแบบเก่า" : "Advanced: Legacy Pairing Code";
  const generateLabel = isTH ? "สร้างรหัสเชื่อม" : "Generate Code";
  const copyLabel = isTH ? "คัดลอกรหัส" : "Copy code";
  const revokeLabel = isTH ? "ยกเลิก" : "Revoke";
  const isRefreshing = refreshing || cloudSyncBusy;

  const tokenErrors = {
    generate: isTH ? "สร้างรหัสเชื่อมต่อไม่สำเร็จ" : "Could not generate a pairing code.",
    revoke: isTH ? "ยกเลิกรหัสเชื่อมต่อไม่สำเร็จ" : "Could not revoke the pairing token.",
    copy: isTH ? "คัดลอกอัตโนมัติไม่สำเร็จ เลือกข้อความรหัสแล้วคัดลอกได้" : "Clipboard unavailable. Select the code and copy it manually.",
  };

  return (
    <section aria-labelledby="cloud-sync-title" className="rounded-lg border border-bim-line bg-bim-surface">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-bim-line p-4">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h2 id="cloud-sync-title" className="flex items-start gap-2 text-sm font-bold text-bim-ink">
              <Cloud size={18} strokeWidth={1.85} className="shrink-0 text-bim-brand" aria-hidden />
              {isTH ? "ซิงก์อัตโนมัติผ่าน Cloud (Navisworks · Revit · Web)" : "Automatic Cloud Sync (Navisworks · Revit · Web)"}
            </h2>
            <span className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-bold ${isCloud ? "bg-bim-successSoft text-bim-success" : "bg-bim-infoSoft text-bim-info"}`}>
              <span className="size-1.5 rounded-full bg-current" aria-hidden />
              {isCloud ? "Supabase Cloud Live" : "Local Cloud Sync Relay"}
            </span>
          </div>
          <p className="mt-1 text-xs text-bim-ink2">
            {isTH
              ? <>เชื่อมต่อ Navisworks หรือ Revit ด้วย <strong>Sign in with Browser</strong> แล้วเลือกโครงการและอาคารใน Cloud Project Picker เว็บจะรับและส่งการเปลี่ยนแปลงโดยอัตโนมัติ</>
              : <>Connect Navisworks or Revit with <strong>Sign in with Browser</strong> and choose the building in the Cloud Project Picker. The Web Portal sends and receives changes automatically.</>}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {latestSyncUtc && (
            <div className="inline-flex items-center gap-1.5 text-xs text-bim-ink2">
              <Clock size={14} strokeWidth={1.85} aria-hidden />
              <span>{isTH ? "ซิงก์ล่าสุด" : "Latest sync"}</span>
              <time dateTime={latestSyncUtc} className="font-semibold tabular-nums text-bim-ink">{formatTime(latestSyncUtc)}</time>
            </div>
          )}
          <RichTooltip title={refreshLabel} align="right"
            description={isTH ? "โหลดฟีดใหม่และดึงการเปลี่ยนแปลงล่าสุดของอาคาร" : "Reload the feed and pull the latest changes for this building."}
            hint={isTH ? "ใช้เมื่อต้องการดูข้อมูลก่อนรอบซิงก์อัตโนมัติถัดไป" : "Use this to update before the next automatic sync."}>
            <button type="button" onClick={() => void handleRefresh()} disabled={isRefreshing} className={actionClass}>
              <RefreshCw size={14} strokeWidth={1.85} className={isRefreshing ? "motion-safe:animate-spin" : undefined} aria-hidden />
              {isRefreshing ? (isTH ? "กำลังรีเฟรช" : "Refreshing") : refreshLabel}
            </button>
          </RichTooltip>
        </div>
      </div>

      <div className="p-4">
        <h3 id="cloud-sync-feed-title" className="mb-2 flex items-center gap-2 text-xs font-bold text-bim-ink">
          <Radio size={15} strokeWidth={1.85} className="text-bim-brand" aria-hidden />
          {isTH ? "ประวัติการซิงก์ Cloud ล่าสุด" : "Recent Cloud Sync Activity"}
        </h3>
        {refreshError && (
          <p role="alert" className="mb-2 flex items-start gap-2 rounded-md border border-bim-danger/30 bg-bim-dangerSoft p-2 text-xs text-bim-danger">
            <AlertCircle size={14} className="shrink-0" aria-hidden />{isTH ? "รีเฟรชข้อมูล Cloud ไม่สำเร็จ" : "Could not refresh Cloud Sync activity."}
          </p>
        )}
        {logs.length ? (
          <ul aria-labelledby="cloud-sync-feed-title" className="max-h-[340px] divide-y divide-bim-line overflow-y-auto rounded-md border border-bim-line">
            {logs.map((log) => {
              const fromWeb = log.direction === "web_to_navis";
              const source = /revit/i.test(log.sourceHostApp) ? "Revit" : "Navis";
              const time = formatTime(log.occurredAtUtc);
              return (
                <li key={log.id} className="flex flex-wrap items-start justify-between gap-x-4 gap-y-1 px-3 py-2.5 even:bg-bim-canvas">
                  <div className="flex min-w-0 flex-wrap items-start gap-x-2.5 gap-y-1 text-xs">
                    <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-bold ${fromWeb ? "bg-bim-successSoft text-bim-success" : "bg-bim-brandSoft text-bim-brandDark"}`}>
                      {fromWeb ? "Web → Cloud" : `${source} → Web`}
                    </span>
                    <span className="min-w-0 break-words font-semibold leading-6 text-bim-ink">{log.summary || (isTH ? <>ซิงก์ <span className="tabular-nums">{log.issueCount}</span> ประเด็น</> : <><span className="tabular-nums">{log.issueCount}</span> issues synced</>)}</span>
                  </div>
                  <div className="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1 text-xs leading-6 text-bim-ink2">
                    {log.actor && <span className="min-w-0 break-words">{log.actor}</span>}
                    {time && <time dateTime={log.occurredAtUtc} className="whitespace-nowrap tabular-nums">{time}</time>}
                  </div>
                </li>
              );
            })}
          </ul>
        ) : (
          <p className="rounded-md border border-bim-line bg-bim-canvas px-3 py-6 text-center text-xs text-bim-ink2">
            {isTH ? "ยังไม่มีประวัติการซิงก์ผ่าน Cloud ในอาคารนี้" : "No Cloud Sync activity recorded for this building yet."}
          </p>
        )}
      </div>

      <details className="group rounded-b-lg border-t border-bim-line bg-bim-canvas">
        <summary className="list-none cursor-pointer rounded-b-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand [&::-webkit-details-marker]:hidden">
          <RichTooltip title={legacyLabel} layout="contents"
            description={isTH ? "เปิดรายการรหัสเชื่อมต่อแบบเก่าและเครื่องมือจัดการรหัส" : "Open legacy pairing codes and token controls."}
            hint={isTH ? "สำหรับเครื่องที่จำเป็นต้องเชื่อมต่อด้วยรหัส" : "For desktops that still need a pairing code."}>
            <span className="flex min-h-9 w-full items-center gap-2 px-4 py-2 text-xs font-semibold text-bim-ink2 hover:text-bim-brandDark">
              <KeyRound size={15} strokeWidth={1.85} className="shrink-0" aria-hidden />
              <span className="min-w-0">{legacyLabel}</span>
              {activeTokens.length > 0 && (
                <span className="shrink-0 rounded-full bg-bim-surfaceAlt px-2 py-0.5 text-[11px] tabular-nums" aria-label={isTH ? `รหัสที่ใช้งานอยู่ ${activeTokens.length} รายการ` : `${activeTokens.length} active tokens`}>
                  {activeTokens.length}
                </span>
              )}
              <ChevronDown size={15} strokeWidth={1.85} className="ml-auto shrink-0 transition-transform group-open:rotate-180 motion-reduce:transition-none" aria-hidden />
            </span>
          </RichTooltip>
        </summary>

        <div className="space-y-3 px-4 pb-4 pt-1 text-xs">
          <p className="text-bim-ink2">
            {isTH
              ? <>สำหรับ Navisworks และ Revit รุ่น 3 ขึ้นไป แนะนำให้ใช้ <strong>Sign in with Browser</strong> ใช้รหัสนี้เฉพาะกับเครื่องที่ต้องเชื่อมต่อผ่าน Cloud Pairing Code</>
              : <>On Navisworks and Revit v3 or newer, use <strong>Sign in with Browser</strong>. Keep pairing codes for machines that need the Cloud Pairing Code field.</>}
          </p>

          {canManageTokens ? (
            <div className="flex flex-wrap items-end gap-2">
              <div className="w-full max-w-72">
                <label htmlFor={deviceId} className="mb-1 block font-semibold text-bim-ink2">{isTH ? "ชื่ออุปกรณ์" : "Device name"}</label>
                <input id={deviceId} type="text" value={label} onChange={(event) => setLabel(event.target.value)} placeholder={defaultDeviceName}
                  className="h-8 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand" />
              </div>
              <RichTooltip title={generateLabel}
                description={isTH ? "สร้างรหัสแบบเก่าสำหรับอุปกรณ์นี้" : "Create a legacy pairing code for this device."}
                hint={isTH ? "คัดลอกรหัสไปวางในช่อง Cloud Pairing Code บน Desktop" : "Paste the code into Cloud Pairing Code on the desktop."}>
                <button type="button" disabled={tokenAction !== null} onClick={() => void handleGenerate()} className={actionClass}>
                  <Plus size={14} strokeWidth={1.85} aria-hidden />
                  {tokenAction === "generate" ? (isTH ? "กำลังสร้างรหัส" : "Generating") : generateLabel}
                </button>
              </RichTooltip>
            </div>
          ) : (
            <p className="flex items-start gap-2 text-bim-ink2">
              <Lock size={14} className="shrink-0" aria-hidden />
              {isTH ? "ผู้ดูแลโครงการสามารถสร้างหรือยกเลิกรหัสเชื่อมต่อได้" : "Project admins can generate or revoke legacy pairing codes."}
            </p>
          )}

          {tokenError && <p role="alert" className="flex items-start gap-2 text-bim-danger"><AlertCircle size={14} className="shrink-0" aria-hidden />{tokenErrors[tokenError]}</p>}

          {canManageTokens && latestCode && (
            <div className="rounded-md border border-bim-lineStrong bg-bim-surface p-2.5">
              <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
                <span className="font-semibold text-bim-ink">{isTH ? "รหัสเชื่อมต่อใหม่" : "New pairing code"}</span>
                <RichTooltip title={copyLabel}
                  description={isTH ? "คัดลอกรหัสเชื่อมต่อไปยังคลิปบอร์ด" : "Copy the pairing code to the clipboard."}
                  hint={isTH ? "นำรหัสไปวางในช่อง Cloud Pairing Code" : "Paste it into the Cloud Pairing Code field."}>
                  <button type="button" onClick={() => void handleCopyCode()} className={actionClass}>
                    {copied ? <Check size={14} aria-hidden /> : <Copy size={14} aria-hidden />}
                    <span aria-live="polite">{copied ? (isTH ? "คัดลอกแล้ว" : "Copied") : copyLabel}</span>
                  </button>
                </RichTooltip>
              </div>
              <code className="block select-all break-all rounded border border-bim-line bg-bim-canvas p-2 font-mono text-[11px] text-bim-ink">{latestCode.code}</code>
            </div>
          )}

          {tokens.length > 0 && (
            <ul aria-label={isTH ? "รหัสของอุปกรณ์" : "Device tokens"} className="max-h-60 divide-y divide-bim-line overflow-y-auto rounded-md border border-bim-line bg-bim-surface">
              {[...activeTokens, ...tokens.filter((token) => !token.isActive)].map((token) => {
                const lastUsed = formatTime(token.lastUsedAtUtc);
                return (
                  <li key={token.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <span className="min-w-0 break-words font-semibold text-bim-ink">{token.label}</span>
                        <span className={`rounded-full px-2 py-0.5 text-[11px] font-bold ${token.isActive ? "bg-bim-successSoft text-bim-success" : "bg-bim-surfaceAlt text-bim-ink2"}`}>
                          {token.isActive ? (isTH ? "ใช้งานอยู่" : "Active") : (isTH ? "ยกเลิกแล้ว" : "Revoked")}
                        </span>
                      </div>
                      <div className="mt-0.5 flex flex-wrap gap-x-2 text-[11px] text-bim-ink2">
                        <code className="break-all">{token.tokenPrefix}</code>
                        {lastUsed && token.lastUsedAtUtc ? (
                          <span>{isTH ? "ใช้ล่าสุด" : "Last used"} <time dateTime={token.lastUsedAtUtc} className="tabular-nums">{lastUsed}</time></span>
                        ) : <span>{isTH ? "ยังไม่เคยเชื่อมต่อ" : "Never connected"}</span>}
                      </div>
                    </div>
                    {canManageTokens && token.isActive && (
                      <RichTooltip title={revokeLabel}
                        description={isTH ? `ยกเลิกรหัสเชื่อมต่อของ ${token.label}` : `Revoke the pairing code for ${token.label}.`}
                        hint={isTH ? "อุปกรณ์จะเชื่อมต่อด้วยรหัสนี้ไม่ได้อีก" : "The device can no longer connect with this code."}>
                        <button type="button" disabled={tokenAction !== null} onClick={() => void handleRevoke(token.id)} className={`${actionClass} hover:border-bim-danger/40 hover:bg-bim-dangerSoft hover:text-bim-danger`}>
                          <Trash2 size={14} strokeWidth={1.85} aria-hidden />{revokeLabel}
                        </button>
                      </RichTooltip>
                    )}
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      </details>
    </section>
  );
}
