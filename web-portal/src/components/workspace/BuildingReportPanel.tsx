"use client";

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
    isImported,
    isReadOnly,
    isProjectAdmin,
    authAccessToken,
  } = usePortal();
  const { floorId, activeFloorFilterLabel } = useBuildingWorkspace();
  if (!activeProject || !activeBuilding) return null;

  let initialLevel: string | undefined;
  if (floorId !== "__all__") {
    const floor = !isImported && activeBuilding.floors.find((item) => item.id === floorId);
    // Imported floor options use raw levels as their IDs and append counts only to the labels.
    initialLevel = floor
      ? issues.find((issue) => issue.floorId === floorId && issue.level?.trim())?.level.trim()
        ?? (issues.some((issue) => issue.level?.trim() === floor.floorName) ? floor.floorName : floor.floorCode)
      : floorId || activeFloorFilterLabel;
  }

  return (
    <ClearanceReportPanel
      key={`${activeProject.id}:${activeBuilding.id}`}
      lang={lang}
      accessToken={isReadOnly ? null : authAccessToken}
      projectCode={`${activeProject.projectCode} / ${activeBuilding.buildingCode}`}
      projectName={`${activeProject.projectName} — ${activeBuilding.buildingName}`}
      issues={issues}
      includeClosed={isProjectAdmin}
      initialLevel={initialLevel}
      onInspectIssue={(issueId) => openBuildingTab("3d", issueId)}
    />
  );
}
