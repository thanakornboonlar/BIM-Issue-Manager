"use client";

import { useState } from "react";
import { MapPin, Wrench } from "lucide-react";
import { GuidedSetupWizard } from "@/components/GuidedSetupWizard";
import { PushpinSettingsPanel } from "@/components/PushpinSettingsPanel";
import { RichTooltip } from "@/components/ui/RichTooltip";

import { usePortal } from "@/components/portal/PortalProvider";
import { useBuildingWorkspace } from "./BuildingWorkspaceProvider";

export function BuildingSettingsPanel() {
  const {
    lang,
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
  const [settingsTab, setSettingsTab] = useState<"setup" | "pushpins">("setup");
  const th = lang === "th";
  if (!activeProject || !activeBuilding) return null;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-1.5 rounded-xl border border-bim-line bg-bim-surface p-1.5 shadow-2xs">
        <RichTooltip
          layout="contents"
          title={th ? "ตั้งค่าโมเดลและการซิงก์" : "Model Setup & Sync"}
          description={th ? "จัดการพิกัดอาคาร โมเดล IFC และการซิงก์ .bimsync" : "Manage building coordinates, IFC models, and .bimsync sync."}
          hint={th ? "ใช้ตั้งค่าเริ่มต้นของอาคาร" : "Configure core building model settings."}
        >
          <button
            type="button"
            aria-pressed={settingsTab === "setup"}
            onClick={() => setSettingsTab("setup")}
            className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-lg px-3 text-xs font-semibold transition-colors ${
              settingsTab === "setup"
                ? "bg-bim-brand text-white shadow-xs"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
            }`}
          >
            <Wrench className="h-3.5 w-3.5 shrink-0" aria-hidden />
            <span>{th ? "ตั้งค่าโมเดล & ซิงก์" : "Model Setup & Sync"}</span>
          </button>
        </RichTooltip>
        <RichTooltip
          layout="contents"
          title={th ? "ตั้งค่าหมุด 3D (Pushpins)" : "3D Pushpins"}
          description={th ? "ปรับรูปทรง ขนาด ป้ายเลข ระยะซ่อนหมุด และสีสถานะของหมุด 3D" : "Configure 3D pushpin shape, size, labels, distance limit, and status colors."}
          hint={th ? "มีผลทันทีกับหน้าจอมุมมอง 3D" : "Applies immediately in the 3D viewport."}
        >
          <button
            type="button"
            aria-pressed={settingsTab === "pushpins"}
            onClick={() => setSettingsTab("pushpins")}
            className={`inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-lg px-3 text-xs font-semibold transition-colors ${
              settingsTab === "pushpins"
                ? "bg-bim-brand text-white shadow-xs"
                : "text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
            }`}
          >
            <MapPin className="h-3.5 w-3.5 shrink-0" aria-hidden />
            <span>{th ? "หมุด 3D (Pushpins)" : "3D Pushpins"}</span>
          </button>
        </RichTooltip>
      </div>

      {settingsTab === "setup" ? (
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
      ) : (
        <PushpinSettingsPanel lang={lang} />
      )}
    </div>
  );
}
