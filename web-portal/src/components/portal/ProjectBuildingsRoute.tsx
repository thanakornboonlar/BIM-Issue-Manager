"use client";

import { BuildingSelectorPanel } from "@/components/BuildingSelectorPanel";

import { usePortal } from "@/components/portal/PortalProvider";
import { PortalRouteState } from "./PortalRouteState";

export function ProjectBuildingsRoute() {
  const {
    lang,
    isReadOnly,
    activeBuildingId,
    openHub,
    activeProject,
    effectiveCanManageBuildings,
    updateBuilding,
    switchToBuilding,
    persistBuildingToCloud,
    handleAddBuilding,
    handleDeleteBuilding,
    handleCopyShareLink,
  } = usePortal();
  if (!activeProject) return <PortalRouteState kind="project" />;
  return (
    <BuildingSelectorPanel
      lang={lang}
      isReadOnly={isReadOnly || !effectiveCanManageBuildings}
      project={activeProject}
      activeBuildingId={activeBuildingId}
      onBackToHub={openHub}
      onOpenWorkspace={(bldId, nextTab) => switchToBuilding(activeProject.id, bldId, nextTab)}
      onAddBuilding={handleAddBuilding}
      onUpdateBuilding={(projId, bldId, patch) => {
        updateBuilding(projId, bldId, (b) => ({ ...b, ...patch }));
        void persistBuildingToCloud(projId, bldId, patch);
      }}
      onDeleteBuilding={handleDeleteBuilding}
      onCopyShareLink={(projId, bldId) => handleCopyShareLink(projId, bldId)}
    />
  );
}
