"use client";

import { GuidedSetupWizard } from "@/components/GuidedSetupWizard";

import { usePortal } from "@/components/portal/PortalProvider";
import { useBuildingWorkspace } from "./BuildingWorkspaceProvider";

export function BuildingSettingsPanel() {
  const {
    lang,
    isReadOnly,
    activeProject,
    effectiveReadOnly,
    activeBuilding,
  } = usePortal();
  const {
    handleWizardUpdateStep1,
    handleWizardApplyIfcPreflight,
    handleWizardRemoveIfcModels,
    handleWizardApplyBimsyncImport,
    handleWizardSetBimsyncSkipped,
    handleWizardLaunchWorkspace,
  } = useBuildingWorkspace();
  if (!activeProject || !activeBuilding) return null;
  return (
    <GuidedSetupWizard
      lang={lang}
      isReadOnly={effectiveReadOnly}
      project={activeProject}
      building={activeBuilding}
      onUpdateStep1={handleWizardUpdateStep1}
      onApplyIfcPreflight={handleWizardApplyIfcPreflight}
      onRemoveIfcModels={handleWizardRemoveIfcModels}
      onApplyBimsyncImport={handleWizardApplyBimsyncImport}
      onSetBimsyncSkipped={handleWizardSetBimsyncSkipped}
      onLaunchWorkspace={handleWizardLaunchWorkspace}
    />
  );
}
