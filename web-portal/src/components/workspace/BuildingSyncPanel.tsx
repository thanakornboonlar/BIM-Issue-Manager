"use client";

import { useRef } from "react";
import { AlertCircle, CheckCircle2, Download, Upload } from "lucide-react";
import { CloudSyncPanel } from "@/components/CloudSyncPanel";
import { usePortal } from "@/components/portal/PortalProvider";
import { RichTooltip } from "@/components/ui/RichTooltip";

const actionClass = "inline-flex h-9 cursor-pointer items-center gap-2 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink2 transition-colors duration-150 hover:border-bim-brand hover:bg-bim-canvas hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 motion-reduce:transition-none";

export function BuildingSyncPanel() {
  const {
    lang, authUser, authAccessToken, syncError, lastCloudPullUtc, lastCloudPushUtc,
    cloudSyncBusy, activeProject, effectiveReadOnly, isProjectAdmin, activeBuilding,
    lastSync, isTH, handleImportBimsync, handleExportBimsync, pullCloudUpdatesNow, supabaseReady,
  } = usePortal();
  const fileInputRef = useRef<HTMLInputElement>(null);
  if (!activeProject || !activeBuilding) return null;

  const importLabel = isTH ? `นำเข้า .bimsync เข้า ${activeBuilding.buildingCode}` : `Import .bimsync into ${activeBuilding.buildingCode}`;
  const exportLabel = isTH ? "ส่งออก .bimsync" : "Export .bimsync";

  return (
    <div className="h-full min-h-0 flex-1 overflow-y-auto pr-0.5">
      <div className="space-y-3">
        <CloudSyncPanel
          key={JSON.stringify([activeProject.id, activeBuilding.id, authUser?.id])}
          lang={lang}
          projectId={activeProject.id}
          buildingId={activeBuilding.id}
          accessToken={authAccessToken}
          canManageTokens={!effectiveReadOnly && isProjectAdmin}
          supabaseReady={supabaseReady}
          lastCloudPullUtc={lastCloudPullUtc}
          lastCloudPushUtc={lastCloudPushUtc}
          cloudSyncBusy={cloudSyncBusy}
          onPullNow={() => pullCloudUpdatesNow({ silent: false })}
        />

        <section aria-labelledby="offline-sync-title" className="rounded-lg border border-bim-line bg-bim-surface p-4">
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div className="min-w-0">
              <h2 id="offline-sync-title" className="text-sm font-bold text-bim-ink">
                {isTH ? "ซิงก์แบบออฟไลน์และสำรองไฟล์ (.bimsync)" : "Offline Sync & Backup (.bimsync)"}
              </h2>
              <p className="mt-1 text-xs text-bim-ink2">
                {isTH
                  ? "ใช้สำหรับส่งต่อไฟล์แบบออฟไลน์ ส่งมอบงานภายนอก หรือทำงานบนเครื่องที่ไม่ได้เชื่อมต่อ Cloud Sync"
                  : "Transfer files offline, hand over work externally, or sync with a machine that is offline."}
              </p>
              <p className="mt-1 break-words text-xs text-bim-ink2">
                {isTH ? "อาคารปัจจุบัน" : "Current building"}{" "}
                <strong className="font-semibold tabular-nums text-bim-ink">
                  {activeProject.projectCode} › {activeBuilding.buildingCode} ({activeBuilding.buildingName})
                </strong>
              </p>
            </div>
            <div className="flex flex-wrap gap-2">
              {!effectiveReadOnly && (
                <>
                  <RichTooltip title={importLabel}
                    description={isTH ? "เลือกแพ็กเกจจาก Navisworks หรือ Revit" : "Choose a package from Navisworks or Revit."}
                    hint={isTH ? "ระบบจะนำข้อมูลเข้าอาคารที่แสดงอยู่เท่านั้น" : "The package is imported into the building shown here."}>
                    <button type="button" onClick={() => fileInputRef.current?.click()} className={actionClass}>
                      <Upload size={16} strokeWidth={1.85} aria-hidden />{importLabel}
                    </button>
                  </RichTooltip>
                  <input ref={fileInputRef} type="file" accept=".bimsync,.zip" hidden
                    onChange={(event) => void handleImportBimsync(event, { projectId: activeProject.id, buildingId: activeBuilding.id })} />
                </>
              )}
              <RichTooltip title={exportLabel}
                description={isTH ? "ดาวน์โหลดแพ็กเกจของอาคารปัจจุบัน" : "Download a package for the current building."}
                hint={isTH ? "ใช้ไฟล์เพื่อสำรองข้อมูลหรือส่งต่อแบบออฟไลน์" : "Use the file for backups or offline handover."}>
                <button type="button" onClick={() => void handleExportBimsync()} className={actionClass}>
                  <Download size={16} strokeWidth={1.85} aria-hidden />{exportLabel}
                </button>
              </RichTooltip>
            </div>
          </div>

          {syncError && (
            <div role="alert" className="mt-3 flex items-start gap-2 rounded-md border border-bim-danger/30 bg-bim-dangerSoft p-2.5 text-xs text-bim-danger">
              <AlertCircle size={15} className="shrink-0" aria-hidden />{syncError}
            </div>
          )}

          {lastSync && (
            <div className="mt-3 rounded-md border border-bim-line bg-bim-surfaceAlt p-3 text-xs">
              <h3 className="flex items-start gap-2 font-bold text-bim-ink">
                <CheckCircle2 size={16} className="shrink-0 text-bim-success" aria-hidden />
                <span className="min-w-0 break-words">
                  {isTH ? "แพ็กเกจล่าสุด" : "Latest package"}{lastSync.sourceModelName && ` · ${lastSync.sourceModelName}`}
                </span>
              </h3>
              <div className="mt-1 flex flex-wrap gap-x-3 gap-y-1 text-bim-ink2">
                <span>{lastSync.sourceHostApp}</span>
                <span>{isTH ? "พิกัด" : "Coordinates"} <strong>{lastSync.coordinateMode}</strong></span>
                <span>{isTH ? "ประเด็น" : "Issues"} <strong className="tabular-nums">{lastSync.issueCount}</strong></span>
                <span>{isTH ? "รูปก่อนแก้" : "Before photos"} <strong className="tabular-nums">{lastSync.beforeCount}</strong></span>
                <span>{isTH ? "รูปหลังแก้" : "After photos"} <strong className="tabular-nums">{lastSync.afterCount}</strong></span>
                <span>{isTH ? "สมาชิกในแพ็กเกจ" : "Members in package"} <strong className="tabular-nums">{lastSync.teamMemberCount}</strong></span>
              </div>
            </div>
          )}
        </section>
      </div>
    </div>
  );
}
