"use client";

import { CloudSyncPanel } from "@/components/CloudSyncPanel";

import { usePortal } from "@/components/portal/PortalProvider";

export function BuildingSyncPanel() {
  const {
    lang,
    authUser,
    authAccessToken,
    syncError,
    lastCloudPullUtc,
    lastCloudPushUtc,
    cloudSyncBusy,
    activeProject,
    effectiveReadOnly,
    isProjectAdmin,
    activeBuilding,
    lastSync,
    teamMembers,
    isTH,
    handleImportBimsync,
    handleExportBimsync,
    pushWebUpdatesToCloud,
    pullCloudUpdatesNow,
    supabaseReady,
  } = usePortal();
  if (!activeProject || !activeBuilding) return null;
  return (
    <div className="h-full min-h-0 flex-1 overflow-y-auto pr-0.5">
      <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
        <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
          <h2 className="text-sm font-bold text-bim-ink">
            {isTH ? "Two-Way Sync (.bimsync)" : "Two-Way Sync (.bimsync)"}
          </h2>
          <p className="mt-1 text-xs text-bim-ink2">
            {isTH
              ? `อาคารปัจจุบัน: ${activeProject.projectCode} › ${activeBuilding.buildingCode} (${activeBuilding.buildingName}) — ซิงก์เข้าสู่อาคารนี้โดยเฉพาะ`
              : `Active Building: ${activeProject.projectCode} › ${activeBuilding.buildingCode} — Syncs strictly into this building.`}
          </p>

          <div className="mt-3 flex flex-wrap items-center gap-2">
            <label className="inline-flex cursor-pointer items-center gap-2 rounded-md bg-bim-brand px-3.5 py-2 text-xs font-semibold text-white hover:bg-bim-brandDark">
              📦 {isTH ? `นำเข้า .bimsync เข้า ${activeBuilding.buildingCode}` : `Import .bimsync into ${activeBuilding.buildingCode}`}
              <input
                type="file"
                accept=".bimsync,.zip"
                className="hidden"
                onChange={(e) =>
                  handleImportBimsync(e, { projectId: activeProject.id, buildingId: activeBuilding.id })
                }
              />
            </label>
            <button
              type="button"
              onClick={() => handleExportBimsync()}
              className="rounded-md border border-bim-brand bg-bim-brandSoft px-3.5 py-2 text-xs font-semibold text-bim-brandDark hover:bg-bim-brand hover:text-white"
            >
              📤 {isTH ? "ส่งออก .bimsync" : "Export .bimsync"}
            </button>
          </div>

          {syncError && (
            <div className="mt-3 rounded border border-bim-danger/30 bg-bim-dangerSoft p-2.5 text-xs text-bim-danger">
              {syncError}
            </div>
          )}

          {lastSync && (
            <div className="mt-3 rounded-md border border-bim-line bg-bim-surfaceAlt p-3 text-xs">
              <div className="font-bold text-bim-success">✓ Imported Package: {lastSync.sourceModelName}</div>
              <div className="mt-1 text-bim-ink2">
                Host: {lastSync.sourceHostApp} · Coord: {lastSync.coordinateMode} · Issues:{" "}
                <b>{lastSync.issueCount}</b> · Before: <b>{lastSync.beforeCount}</b> · After:{" "}
                <b>{lastSync.afterCount}</b> · Team: <b>{lastSync.teamMemberCount}</b>
              </div>
            </div>
          )}
        </div>

        <div className="rounded-lg border border-bim-line bg-bim-surface p-4">
          <h2 className="text-sm font-bold text-bim-ink">
            {isTH ? `ทำเนียบทีม (${activeProject.projectCode})` : `Team Directory (${activeProject.projectCode})`}
          </h2>
          <div className="mt-2.5 space-y-1.5">
            {teamMembers.map((m) => (
              <div
                key={m.displayName}
                className="flex items-center justify-between rounded border border-bim-line bg-bim-surfaceAlt px-3 py-2 text-xs"
              >
                <div>
                  <span className="font-bold text-bim-ink">{m.displayName}</span>{" "}
                  <span className="text-bim-ink2">· {m.role}</span>
                </div>
                <div className="flex items-center gap-1.5">
                  {m.disciplineCode && (
                    <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                      [{m.disciplineCode}]
                    </span>
                  )}
                  {m.isAdmin && (
                    <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                      Admin
                    </span>
                  )}
                </div>
              </div>
            ))}
          </div>
        </div>

        <CloudSyncPanel
          lang={lang}
          projectId={activeProject.id}
          projectCode={activeProject.projectCode}
          buildingId={activeBuilding.id}
          buildingCode={activeBuilding.buildingCode}
          currentActor={authUser?.displayName || "Coordinator"}
          accessToken={authAccessToken}
          canManageTokens={!effectiveReadOnly && isProjectAdmin}
          canPushToCloud={!effectiveReadOnly}
          supabaseReady={supabaseReady}
          lastCloudPullUtc={lastCloudPullUtc}
          lastCloudPushUtc={lastCloudPushUtc}
          cloudSyncBusy={cloudSyncBusy}
          onPullNow={() => pullCloudUpdatesNow({ silent: false })}
          onPushWebNow={() => pushWebUpdatesToCloud()}
        />
      </div>
    </div>
  );
}
