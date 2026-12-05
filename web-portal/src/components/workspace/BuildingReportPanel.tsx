"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import {
  Layers, X
} from "lucide-react";
import { ClearanceReportPanel } from "@/components/ClearanceReportPanel";

import { usePortal } from "@/components/portal/PortalProvider";
import { useBuildingWorkspace } from "./BuildingWorkspaceProvider";

export function BuildingReportPanel() {
  const {
    lang,
    openBuildingTab,
    activeProject,
    activeBuilding,
    issues,
    isTH,
  } = usePortal();
  const {
    floorId,
    setFloorId,
    activeFloorFilterLabel,
    visibleIssues,
  } = useBuildingWorkspace();
  if (!activeProject || !activeBuilding) return null;
  return (
    <div className="flex h-full min-h-0 flex-1 flex-col gap-2 print:h-auto">
      {floorId !== "__all__" && (
        <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-brand/25 bg-bim-brandSoft px-3 py-2 text-xs text-bim-brandDark print:hidden">
          <div className="flex items-center gap-2 font-semibold">
            <Layers className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
            <span>
              {isTH
                ? `รายงานกำลังกรองเฉพาะชั้น: ${activeFloorFilterLabel}`
                : `Report filtered by level: ${activeFloorFilterLabel}`}
            </span>
          </div>
          <RichTooltip layout="contents" title={isTH ? "ล้างตัวกรองชั้น" : "Clear floor filter"}
            description={isTH ? "แสดงรายการในรายงานจากทุกชั้น" : "Show report rows from every floor."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => setFloorId("__all__")}
              className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-brand/30 bg-white px-2.5 text-[11px] font-bold text-bim-brandDark hover:bg-bim-surfaceAlt"
            >
              <X className="h-3 w-3" strokeWidth={2.2} />
              <span>{isTH ? "แสดงทุกชั้น" : "Show All Levels"}</span>
            </button>
          </RichTooltip>
        </div>
      )}
      <div className="flex min-h-0 flex-1 flex-col print:overflow-visible">
        <ClearanceReportPanel
          lang={lang}
          projectCode={`${activeProject.projectCode} / ${activeBuilding.buildingCode}`}
          projectName={`${activeProject.projectName} — ${activeBuilding.buildingName}`}
          issues={visibleIssues}
          onInspectIssue={(issueId) => openBuildingTab("3d", issueId)}
        />
      </div>
    </div>
  );
}
