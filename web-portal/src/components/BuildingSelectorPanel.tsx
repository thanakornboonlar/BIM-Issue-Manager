"use client";

import React, { useState } from "react";
import { evaluateWizardGates } from "@/lib/setup-wizard-logic";
import type { ProjectWorkspace, WorkspaceTabId } from "@/lib/types";

interface BuildingSelectorPanelProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  project: ProjectWorkspace;
  activeBuildingId: string;
  onBackToHub: () => void;
  onOpenWorkspace: (
    buildingId: string,
    nextTab: WorkspaceTabId
  ) => void;
  onAddBuilding: (
    projectId: string,
    input: {
      buildingCode: string;
      buildingName: string;
      floorCodes: string[];
      openImmediately: boolean;
    }
  ) => void;
  onUpdateBuilding: (
    projectId: string,
    buildingId: string,
    patch: { buildingCode: string; buildingName: string }
  ) => void;
  onDeleteBuilding: (projectId: string, buildingId: string) => void;
  onImportBimsync: (
    e: React.ChangeEvent<HTMLInputElement>,
    target?: { projectId: string; buildingId?: string }
  ) => void;
  onExportBimsync: (projectId: string, buildingId: string) => void;
  onCopyShareLink: (projectId: string, buildingId?: string) => void;
}

const PROJECT_STATUS_PILL: Record<ProjectWorkspace["status"], string> = {
  Active: "bg-bim-successSoft text-bim-success",
  Planning: "bg-bim-infoSoft text-bim-info",
  Completed: "bg-bim-brandSoft text-bim-brandDark",
  Archived: "bg-bim-neutralSoft text-bim-ink3",
};

export function BuildingSelectorPanel({
  lang,
  isReadOnly,
  project,
  activeBuildingId,
  onBackToHub,
  onOpenWorkspace,
  onAddBuilding,
  onUpdateBuilding,
  onDeleteBuilding,
  onImportBimsync,
  onExportBimsync,
  onCopyShareLink,
}: BuildingSelectorPanelProps) {
  const isTH = lang === "th";
  const [copiedKey, setCopiedKey] = useState<string | null>(null);
  const [confirmDeleteBldId, setConfirmDeleteBldId] = useState<string | null>(null);

  // Add / Edit Building Modal
  const [modalOpen, setModalOpen] = useState(false);
  const [editingBldId, setEditingBldId] = useState<string | null>(null);
  const [formCode, setFormCode] = useState("");
  const [formName, setFormName] = useState("");
  const [formFloors, setFormFloors] = useState("L01, L02, L03");
  const [openImmediately, setOpenImmediately] = useState(true);

  const openAddModal = () => {
    setEditingBldId(null);
    const nextIdx = project.buildings.length + 1;
    const suffix = String.fromCharCode(64 + Math.min(26, nextIdx));
    setFormCode(`BLD-${suffix}`);
    setFormName("");
    setFormFloors("L01, L02, L03");
    setOpenImmediately(true);
    setModalOpen(true);
  };

  const startNewBuildingWizard = () => {
    const nextIdx = project.buildings.length + 1;
    const suffix = String.fromCharCode(64 + Math.min(26, nextIdx));
    const code = `BLD-${suffix}`;
    onAddBuilding(project.id, {
      buildingCode: code,
      buildingName: `${project.projectName} — ${code}`,
      floorCodes: [],
      openImmediately: true,
    });
  };

  const openEditModal = (bldId: string, code: string, name: string) => {
    setEditingBldId(bldId);
    setFormCode(code);
    setFormName(name);
    setModalOpen(true);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const code = formCode.trim() || `BLD-${project.buildings.length + 1}`;
    const name = formName.trim() || code;
    if (editingBldId) {
      onUpdateBuilding(project.id, editingBldId, { buildingCode: code, buildingName: name });
    } else {
      const floorCodes = formFloors
        .split(",")
        .map((s) => s.trim())
        .filter(Boolean);
      onAddBuilding(project.id, {
        buildingCode: code,
        buildingName: name,
        floorCodes: floorCodes.length > 0 ? floorCodes : ["L01"],
        openImmediately,
      });
    }
    setModalOpen(false);
  };

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      {/* PROJECT BANNER HEADER */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-b border-bim-line bg-bim-surface px-4 py-3">
        <div>
          <div className="mb-1 flex flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={onBackToHub}
              className="h-7 rounded border border-bim-lineStrong bg-bim-surfaceAlt px-2.5 text-[11px] font-semibold text-bim-ink hover:bg-bim-line"
            >
              ← {isTH ? "กลับหน้าโครงการทั้งหมด" : "Back to Projects"}
            </button>
            <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {project.projectCode}
            </span>
            <span
              className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${PROJECT_STATUS_PILL[project.status]}`}
            >
              {project.status}
            </span>
          </div>
          <h1 className="text-base font-bold text-bim-ink">
            🏛 {isTH ? `เลือกอาคารในโครงการ: ${project.projectName}` : `Buildings in ${project.projectName}`}
          </h1>
          <div className="mt-0.5 text-xs text-bim-ink3">
            {isTH
              ? `ขั้นที่ 2: เลือกอาคารที่ต้องการเข้าทำงาน หรือสร้างอาคารใหม่เฉพาะโครงการ ${project.projectCode}`
              : `Step 2: Choose a building or create a new building inside ${project.projectCode}`}{" "}
            · Client: <b className="text-bim-ink2">{project.client || "—"}</b>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          <button
            type="button"
            onClick={() => {
              onCopyShareLink(project.id);
              setCopiedKey("proj");
              setTimeout(() => setCopiedKey(null), 2500);
            }}
            className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
          >
            🔗{" "}
            {copiedKey === "proj"
              ? isTH
                ? "คัดลอกลิงก์โครงการแล้ว ✓"
                : "Project Link Copied ✓"
              : isTH
                ? "แชร์ลิงก์โครงการ"
                : "Share Project"}
          </button>

          {!isReadOnly && (
            <button
              type="button"
              onClick={startNewBuildingWizard}
              className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
            >
              🧭 + {isTH ? "เพิ่มอาคารใหม่ (Wizard)" : "Add Building (Wizard)"}
            </button>
          )}
        </div>
      </div>

      {/* BUILDINGS GRID OR EMPTY STATE */}
      <div className="flex-1 overflow-y-auto bg-bim-canvas p-4">
        {project.buildings.length === 0 ? (
          <div className="mx-auto mt-6 max-w-xl rounded-xl border-2 border-dashed border-bim-lineStrong bg-bim-surface p-8 text-center shadow-sm">
            <div className="mb-2 text-4xl">🏗</div>
            <h2 className="text-base font-bold text-bim-ink">
              {isTH
                ? `โครงการ "${project.projectName}" ยังไม่มีอาคาร`
                : `Project "${project.projectName}" has no buildings yet`}
            </h2>
            <p className="mt-1.5 text-xs text-bim-ink2">
              {isTH
                ? "เริ่มต้นโดยการเพิ่มอาคารแรกของโครงการ เพื่อเตรียมโมเดล 3D (.ifc/.frag) และโหลดไฟล์ .bimsync เข้าสู่อาคารนี้"
                : "Add your first building to configure 3D Track A (.ifc/.frag) models and import a .bimsync package."}
            </p>
            {!isReadOnly && (
              <div className="mt-5 flex flex-wrap justify-center gap-2">
                <button
                  type="button"
                  onClick={startNewBuildingWizard}
                  className="h-9 rounded-md bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  🧭 {isTH ? "เริ่มตั้งค่าอาคารแรกด้วย Wizard 4 ขั้นตอน" : "Start First Building with 4-Step Wizard"}
                </button>
              </div>
            )}
          </div>
        ) : (
          <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-2 xl:grid-cols-3">
            {project.buildings.map((bld) => {
              const isActive = bld.id === activeBuildingId;
              const gates = evaluateWizardGates(bld);
              const openIssues = bld.issues.filter((i) => i.status !== "Closed").length;
              const closedIssues = bld.issues.length - openIssues;
              const pct =
                bld.issues.length > 0
                  ? Math.round((closedIssues / bld.issues.length) * 100)
                  : 0;

              return (
                <div
                  key={bld.id}
                  className={`flex flex-col gap-3 rounded-lg border bg-bim-surface p-4 shadow-sm transition-shadow hover:shadow-md ${
                    isActive ? "border-bim-brand ring-1 ring-bim-brand/25" : "border-bim-line"
                  }`}
                >
                  {/* Card Header */}
                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          {bld.buildingCode}
                        </span>
                        {isActive && (
                          <span className="rounded-full bg-bim-goldSoft px-2 py-0.5 text-[10px] font-bold text-bim-gold">
                            ● Active
                          </span>
                        )}
                        <span
                          className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                            openIssues > 0 ? "bg-bim-dangerSoft text-bim-danger" : "bg-bim-successSoft text-bim-success"
                          }`}
                        >
                          {openIssues} Open Issues
                        </span>
                        {!gates.isWorkspaceUnlocked && (
                          <span className="rounded-full bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">
                            🧭 Step {gates.maxUnlockedStep}/4
                          </span>
                        )}
                      </div>
                      <h2 className="mt-1.5 truncate text-sm font-bold text-bim-ink" title={bld.buildingName}>
                        {bld.buildingName}
                      </h2>
                      <div className="truncate text-[11px] text-bim-ink3">
                        {bld.issues.length} Issues · {bld.federatedModels.length} 3D Model(s)
                      </div>
                    </div>

                    {!isReadOnly && (
                      <div className="flex shrink-0 items-center gap-1">
                        <button
                          type="button"
                          onClick={() => openEditModal(bld.id, bld.buildingCode, bld.buildingName)}
                          title={isTH ? "แก้ไขชื่ออาคาร" : "Edit building"}
                          className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] text-bim-ink2 hover:bg-bim-surfaceAlt"
                        >
                          ✏️
                        </button>
                        {confirmDeleteBldId === bld.id ? (
                          <button
                            type="button"
                            onClick={() => {
                              onDeleteBuilding(project.id, bld.id);
                              setConfirmDeleteBldId(null);
                            }}
                            className="rounded bg-bim-danger px-2 py-0.5 text-[10px] font-bold text-white"
                          >
                            {isTH ? "ยืนยัน" : "Confirm"}
                          </button>
                        ) : (
                          <button
                            type="button"
                            onClick={() => setConfirmDeleteBldId(bld.id)}
                            title={isTH ? "ลบอาคาร" : "Delete building"}
                            className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] text-bim-danger hover:bg-bim-dangerSoft"
                          >
                            🗑
                          </button>
                        )}
                      </div>
                    )}
                  </div>

                  {/* Floors Badges */}
                  <div className="flex flex-wrap items-center gap-1">
                    <span className="text-[10px] font-bold uppercase text-bim-ink3">Floors:</span>
                    {bld.floors.length > 0 ? (
                      bld.floors.slice(0, 6).map((fl, idx) => (
                        <span
                          key={`${fl.id}-${idx}`}
                          className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] font-semibold text-bim-ink2"
                        >
                          {fl.floorCode}
                        </span>
                      ))
                    ) : (
                      <span className="rounded-full bg-bim-neutralSoft px-2 py-0.5 text-[10px] text-bim-ink3">
                        Auto-Levels (.bimsync)
                      </span>
                    )}
                  </div>

                  {/* Progress Bar */}
                  <div>
                    <div className="mb-1 flex justify-between text-[11px]">
                      <span className="text-bim-ink2">
                        {isTH ? "ปิดประเด็น Issues แล้ว" : "Issues Resolved"}
                      </span>
                      <b className="text-bim-ink">
                        {pct}% ({closedIssues}/{bld.issues.length})
                      </b>
                    </div>
                    <div className="h-2 w-full overflow-hidden rounded-full bg-bim-neutralSoft">
                      <div
                        className={`h-full rounded-full ${pct === 100 && bld.issues.length > 0 ? "bg-bim-success" : "bg-bim-brand"}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                  </div>

                  {/* Primary CTA + Quick Jump */}
                  <button
                    type="button"
                    onClick={() => onOpenWorkspace(bld.id, gates.isWorkspaceUnlocked ? "view3d" : "setup")}
                    className={`h-8 w-full rounded-md text-xs font-semibold text-white ${
                      gates.isWorkspaceUnlocked
                        ? "bg-bim-brand hover:bg-bim-brandDark"
                        : "bg-bim-warn hover:brightness-95"
                    }`}
                  >
                    {gates.isWorkspaceUnlocked
                      ? isTH
                        ? "เปิดพื้นที่ทำงาน 3D BIM →"
                        : "Open 3D BIM Workspace →"
                      : isTH
                        ? `🧭 ตั้งค่าทีละขั้นตอนต่อ (Step ${gates.maxUnlockedStep}/4) →`
                        : `🧭 Continue Guided Setup (Step ${gates.maxUnlockedStep}/4) →`}
                  </button>

                  {gates.isWorkspaceUnlocked ? (
                    <div className="grid grid-cols-3 gap-1">
                      <button
                        type="button"
                        onClick={() => onOpenWorkspace(bld.id, "setup")}
                        title={isTH ? "เปิดตัวช่วยตั้งค่า 4 ขั้นตอน" : "Open 4-Step Setup Wizard"}
                        className="rounded border border-bim-lineStrong bg-bim-surfaceAlt py-1 text-[10.5px] font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                      >
                        🧭 Setup
                      </button>
                      <button
                        type="button"
                        onClick={() => onOpenWorkspace(bld.id, "view3d")}
                        className="rounded border border-bim-brand bg-bim-brandSoft py-1 text-[10.5px] font-semibold text-bim-brandDark hover:bg-bim-brand hover:text-white"
                      >
                        🧊 3D BIM
                      </button>
                      <button
                        type="button"
                        onClick={() => onOpenWorkspace(bld.id, "report")}
                        className="rounded border border-bim-lineStrong bg-bim-surface py-1 text-[10.5px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
                      >
                        📄 Report
                      </button>
                    </div>
                  ) : (
                    <div className="rounded border border-bim-line bg-bim-surfaceAlt px-2.5 py-1.5 text-[10.5px] text-bim-ink2">
                      🔒{" "}
                      {isTH
                        ? "หน้า 3D ล็อกไว้จนกว่าจะตั้งค่าครบ 4 ขั้นตอนใน Setup Wizard เพื่อป้องกัน Error"
                        : "3D tabs are locked until 4-step Guided Setup completes."}
                    </div>
                  )}

                  {/* Building Footer: Sync & Share */}
                  <div className="flex flex-wrap items-center justify-between gap-1.5 border-t border-bim-line pt-2 text-[10.5px]">
                    {!isReadOnly ? (
                      <div className="flex items-center gap-1">
                        {gates.isWorkspaceUnlocked && (
                          <label
                            title={isTH ? "นำเข้า .bimsync เข้าสู่อาคารนี้" : "Import .bimsync into this building"}
                            className="cursor-pointer rounded border border-bim-lineStrong bg-bim-surfaceAlt px-2 py-1 font-semibold text-bim-ink hover:border-bim-brand"
                          >
                            📦 Import .bimsync
                            <input
                              type="file"
                              accept=".bimsync,.zip"
                              className="hidden"
                              onChange={(e) => onImportBimsync(e, { projectId: project.id, buildingId: bld.id })}
                            />
                          </label>
                        )}
                        <button
                          type="button"
                          onClick={() => onExportBimsync(project.id, bld.id)}
                          className="rounded border border-bim-lineStrong bg-bim-surface px-2 py-1 font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                        >
                          📤 Export
                        </button>
                      </div>
                    ) : (
                      <span />
                    )}
                    <button
                      type="button"
                      onClick={() => {
                        onCopyShareLink(project.id, bld.id);
                        setCopiedKey(bld.id);
                        setTimeout(() => setCopiedKey(null), 2500);
                      }}
                      className="rounded border border-bim-lineStrong bg-bim-surface px-2 py-1 font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                    >
                      🔗 {copiedKey === bld.id ? (isTH ? "คัดลอก ✓" : "Copied ✓") : "Share"}
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* ADD / EDIT BUILDING MODAL */}
      {modalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4"
          onClick={() => setModalOpen(false)}
        >
          <form
            onSubmit={handleSubmit}
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-md overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-2xl"
          >
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <strong className="text-sm text-bim-ink">
                {editingBldId
                  ? isTH
                    ? "แก้ไขรายละเอียดอาคาร"
                    : "Edit Building"
                  : isTH
                    ? `เพิ่มอาคารใหม่เข้าสู่ ${project.projectCode}`
                    : `Add Building to ${project.projectCode}`}
              </strong>
              <button
                type="button"
                onClick={() => setModalOpen(false)}
                className="rounded border border-bim-lineStrong bg-white px-2 py-0.5 text-xs"
              >
                ✕
              </button>
            </div>

            <div className="space-y-3 p-4 text-xs">
              <div className="grid grid-cols-[120px_minmax(0,1fr)] gap-2.5">
                <label className="block">
                  <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                    {isTH ? "รหัสอาคาร" : "Building Code"}
                  </span>
                  <input
                    type="text"
                    required
                    value={formCode}
                    onChange={(e) => setFormCode(e.target.value)}
                    className="mt-1 h-8 w-full rounded border border-bim-lineStrong px-2.5 text-xs"
                  />
                </label>
                <label className="block">
                  <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                    {isTH ? "ชื่ออาคาร" : "Building Name"}
                  </span>
                  <input
                    type="text"
                    required
                    value={formName}
                    onChange={(e) => setFormName(e.target.value)}
                    placeholder={isTH ? "เช่น อาคารผู้ป่วยใน / Warehouse A" : "e.g. Clinical Wing A"}
                    className="mt-1 h-8 w-full rounded border border-bim-lineStrong px-2.5 text-xs"
                  />
                </label>
              </div>

              {!editingBldId && (
                <>
                  <label className="block">
                    <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                      {isTH ? "ชั้นเริ่มต้น (คั่นด้วยลูกน้ำ)" : "Initial Floors (comma-separated)"}
                    </span>
                    <input
                      type="text"
                      value={formFloors}
                      onChange={(e) => setFormFloors(e.target.value)}
                      className="mt-1 h-8 w-full rounded border border-bim-lineStrong px-2.5 text-xs"
                    />
                  </label>
                  <label className="flex cursor-pointer items-center gap-2 rounded-md bg-bim-brandSoft px-3 py-2 text-xs font-semibold text-bim-brandDark">
                    <input
                      type="checkbox"
                      checked={openImmediately}
                      onChange={(e) => setOpenImmediately(e.target.checked)}
                    />
                    <span>
                      {isTH
                        ? "เปิดตัวช่วยตั้งค่า 4 ขั้นตอน (Guided Setup Wizard) ทันทีหลังสร้างอาคาร"
                        : "Open Guided 4-Step Setup Wizard immediately after creating"}
                    </span>
                  </label>
                </>
              )}
            </div>

            <div className="flex items-center justify-end gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <button
                type="button"
                onClick={() => setModalOpen(false)}
                className="h-8 rounded border border-bim-lineStrong bg-white px-3 text-xs font-semibold"
              >
                {isTH ? "ยกเลิก" : "Cancel"}
              </button>
              <button
                type="submit"
                className="h-8 rounded bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                ✓ {editingBldId ? (isTH ? "บันทึก" : "Save") : isTH ? "เพิ่มอาคาร & เปิด Wizard" : "Add & Open Wizard"}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
