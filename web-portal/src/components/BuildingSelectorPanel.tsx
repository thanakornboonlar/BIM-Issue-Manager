"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useState } from "react";
import {
  ArrowRight,
  Check,
  Compass,
  FileText,
  Link2,
  Lock,
  Pencil,
  Trash2, Building, Building2, X,
} from "lucide-react";
import { resolveBuildingIssueCounts } from "@/lib/building-issue-cache";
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
            <RichTooltip layout="contents" title={isTH ? "ศูนย์รวมโครงการ" : "Project Hub"}
              description={isTH ? "กลับไปยังรายการโครงการ" : "Return to the list of projects."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={onBackToHub}
                className="h-7 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-[11px] font-semibold text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
              >
                ← {isTH ? "กลับหน้าโครงการทั้งหมด" : "Back to Projects"}
              </button>
            </RichTooltip>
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
            <Building2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? `เลือกอาคารในโครงการ: ${project.projectName}` : `Buildings in ${project.projectName}`}
          </h1>
          <div className="mt-0.5 text-xs text-bim-ink3">
            {isTH
              ? `ขั้นที่ 2: เลือกอาคารที่ต้องการเข้าทำงาน หรือสร้างอาคารใหม่เฉพาะโครงการ ${project.projectCode}`
              : `Step 2: Choose a building or create a new building inside ${project.projectCode}`}{" "}
            · Client: <b className="text-bim-ink2">{project.client || "—"}</b>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          <RichTooltip layout="contents" title={isTH ? "แชร์โครงการ" : "Share project"}
            description={isTH ? "คัดลอกลิงก์สำหรับแชร์โครงการนี้" : "Copy a share link scoped to this project."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => {
                onCopyShareLink(project.id);
                setCopiedKey("proj");
                setTimeout(() => setCopiedKey(null), 2500);
              }}
              className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt"
            >
              {copiedKey === "proj" ? <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <Link2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{" "}
              {copiedKey === "proj"
                ? isTH
                  ? "คัดลอกลิงก์โครงการแล้ว"
                  : "Project Link Copied"
                : isTH
                  ? "แชร์ลิงก์โครงการ"
                  : "Share Project"}
            </button>
          </RichTooltip>

          {!isReadOnly && (
            <RichTooltip layout="contents" title={isTH ? "เพิ่มอาคาร" : "Add building"}
              description={isTH ? "เปิดตัวช่วยตั้งค่าอาคารใหม่" : "Open the guided setup for a new building."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={startNewBuildingWizard}
                className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                <Compass size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> + {isTH ? "เพิ่มอาคารใหม่ (Wizard)" : "Add Building (Wizard)"}
              </button>
            </RichTooltip>
          )}
        </div>
      </div>

      {/* BUILDINGS GRID OR EMPTY STATE */}
      <div className="flex-1 overflow-y-auto bg-bim-canvas p-4">
        {project.buildings.length === 0 ? (
          <div className="mx-auto mt-6 max-w-xl rounded-xl border-2 border-dashed border-bim-lineStrong bg-bim-surface p-8 text-center shadow-sm">
            <div className="mb-2 text-4xl"><Building size={32} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /></div>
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
                <RichTooltip layout="contents" title={isTH ? "เพิ่มอาคาร" : "Add building"}
                  description={isTH ? "เปิดตัวช่วยตั้งค่าอาคารใหม่" : "Open the guided setup for a new building."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={startNewBuildingWizard}
                    className="h-9 rounded-md bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
                  >
                    <Compass size={16} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "เริ่มตั้งค่าอาคารแรกด้วย Wizard 4 ขั้นตอน" : "Start First Building with 4-Step Wizard"}
                  </button>
                </RichTooltip>
              </div>
            )}
          </div>
        ) : (
          <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-2 xl:grid-cols-3">
            {project.buildings.map((bld) => {
              const isActive = bld.id === activeBuildingId;
              const gates = evaluateWizardGates(bld);
              const counts = resolveBuildingIssueCounts(bld);
              const totalIssues = counts.totalIssues;
              const openIssues = counts.openIssues;
              const closedIssues = counts.closedIssues;
              const pct =
                totalIssues > 0
                  ? Math.round((closedIssues / totalIssues) * 100)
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
                            <span className="mr-1 inline-block size-1.5 rounded-full bg-current align-middle" aria-hidden />{isTH ? "ใช้งานอยู่" : "Active"}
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
                          <span className="inline-flex items-center gap-1 rounded-full bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">
                            <Compass className="h-3 w-3 shrink-0" strokeWidth={2} />
                            <span>Step {gates.maxUnlockedStep}/4</span>
                          </span>
                        )}
                      </div>
                      <h2 className="mt-1.5 truncate text-sm font-bold text-bim-ink" title={bld.buildingName}>
                        {bld.buildingName}
                      </h2>
                      <div className="truncate text-[11px] text-bim-ink3">
                        {totalIssues} Issues · {bld.federatedModels.length} 3D Model(s)
                      </div>
                    </div>

                    {!isReadOnly && (
                      <div className="flex shrink-0 items-center gap-1">
                        <RichTooltip layout="contents" title={isTH ? "แก้ไขชื่ออาคาร" : "Edit building"}
                          description={isTH ? "เปิดข้อมูลอาคารเพื่อแก้ไข" : "Open the building details for editing."} hint={isTH ? "กดบันทึกในหน้าต่างแก้ไขเพื่อใช้ข้อมูลใหม่" : "Save in the dialog to apply the change."}>
                          <button
                            type="button"
                            onClick={() => openEditModal(bld.id, bld.buildingCode, bld.buildingName)}
                            aria-label={isTH ? "แก้ไขชื่ออาคาร" : "Edit building"}
                            className="flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:bg-bim-surfaceAlt hover:text-bim-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                          >
                            <Pencil className="h-3.5 w-3.5" strokeWidth={1.9} />
                          </button>
                        </RichTooltip>
                        {confirmDeleteBldId === bld.id ? (
                          <RichTooltip layout="contents" title={isTH ? "ยืนยันลบอาคาร" : "Confirm delete building"}
                            description={isTH ? "ลบอาคารนี้หลังจากยืนยัน" : "Delete this building after confirmation."}
                            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                            <button
                              type="button"
                              onClick={() => {
                                onDeleteBuilding(project.id, bld.id);
                                setConfirmDeleteBldId(null);
                              }}
                              className="h-7 cursor-pointer rounded bg-bim-danger px-2 text-[10px] font-bold text-white"
                            >
                              {isTH ? "ยืนยัน" : "Confirm"}
                            </button>
                          </RichTooltip>
                        ) : (
                          <RichTooltip layout="contents" title={isTH ? "ลบอาคาร" : "Delete building"}
                            description={isTH ? "เปิดหน้าต่างยืนยันการลบอาคารนี้" : "Open the confirmation for deleting this building."} hint={isTH ? "ตรวจชื่ออาคารในหน้าต่างยืนยัน" : "Check the building name in the confirmation."}>
                            <button
                              type="button"
                              onClick={() => setConfirmDeleteBldId(bld.id)}
                              aria-label={isTH ? "ลบอาคาร" : "Delete building"}
                              className="flex h-7 w-7 cursor-pointer items-center justify-center rounded border border-bim-lineStrong bg-bim-surface text-bim-danger transition-colors hover:bg-bim-dangerSoft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                            >
                              <Trash2 className="h-3.5 w-3.5" strokeWidth={1.9} />
                            </button>
                          </RichTooltip>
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
                        {pct}% ({closedIssues}/{totalIssues})
                      </b>
                    </div>
                    <div className="h-2 w-full overflow-hidden rounded-full bg-bim-neutralSoft">
                      <div
                        className={`h-full rounded-full ${pct === 100 && totalIssues > 0 ? "bg-bim-success" : "bg-bim-brand"}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                  </div>

                  {!gates.isWorkspaceUnlocked && (
                    <div className="flex items-center gap-2 rounded-md border border-bim-line bg-bim-surfaceAlt px-2.5 py-1.5 text-[11px] text-bim-ink2">
                      <Lock className="h-3.5 w-3.5 shrink-0 text-bim-ink3" strokeWidth={2} />
                      <span>
                        {isTH
                          ? "หน้า 3D ล็อกไว้จนกว่าจะตั้งค่าครบ 4 ขั้นตอนใน Setup Wizard"
                          : "3D tabs are locked until 4-step Guided Setup completes."}
                      </span>
                    </div>
                  )}

                  {/* Option A: Single Clean Action Row */}
                  <div className="mt-auto flex items-center gap-1.5 border-t border-bim-line pt-2.5">
                    <RichTooltip layout="contents" title={isTH ? "เปิดอาคาร" : "Open building"}
                      description={isTH ? "เข้า Workspace ของอาคารนี้หรือเปิดตัวช่วยตั้งค่าต่อ" : "Enter this building’s workspace or resume setup."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() =>
                          onOpenWorkspace(bld.id, gates.isWorkspaceUnlocked ? "view3d" : "setup")
                        }
                        className={`inline-flex h-9 flex-1 cursor-pointer items-center justify-center gap-1.5 rounded-lg px-3 text-xs font-semibold text-white transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand focus-visible:ring-offset-1 ${
                          gates.isWorkspaceUnlocked
                            ? "bg-bim-brand hover:bg-bim-brandDark"
                            : "bg-bim-warn hover:brightness-95"
                        }`}
                      >
                        {!gates.isWorkspaceUnlocked && (
                          <Compass className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                        )}
                        <span className="truncate">
                          {gates.isWorkspaceUnlocked
                            ? isTH
                              ? "เปิดพื้นที่ทำงาน 3D BIM"
                              : "Open 3D BIM"
                            : isTH
                              ? `ตั้งค่าต่อ (Step ${gates.maxUnlockedStep}/4)`
                              : `Continue Setup (Step ${gates.maxUnlockedStep}/4)`}
                        </span>
                        <ArrowRight className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                      </button>
                    </RichTooltip>

                    {gates.isWorkspaceUnlocked && (
                      <RichTooltip layout="contents" title={isTH ? "เปิดหน้ารายงานของอาคารนี้" : "Open building report"}
                        description={isTH ? "ดูสรุปประเด็นและผลตรวจของอาคารนี้" : "View the issues and clearance summary for this building."} hint={isTH ? "ส่งออกหรือพิมพ์สรุปได้จากหน้ารายงาน" : "Use the report to export or print the summary."}>
                        <button
                          type="button"
                          onClick={() => onOpenWorkspace(bld.id, "report")}
                          aria-label={isTH ? "เปิดหน้ารายงานของอาคารนี้" : "Open building report"}
                          className="inline-flex h-9 shrink-0 cursor-pointer items-center gap-1.5 rounded-lg border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                        >
                          <FileText className="h-3.5 w-3.5 shrink-0 text-bim-ink2" strokeWidth={1.9} />
                          <span>{isTH ? "รายงาน" : "Report"}</span>
                        </button>
                      </RichTooltip>
                    )}

                    <RichTooltip layout="contents" title={
                        copiedKey === bld.id
                          ? isTH
                            ? "คัดลอกลิงก์แล้ว"
                            : "Copied share link"
                          : isTH
                            ? "คัดลอกลิงก์อาคารนี้"
                            : "Copy building share link"
                      }
                      description={isTH ? "คัดลอกลิงก์ของอาคารนี้" : "Copy a link to this building."} hint={isTH ? "วางลิงก์ในข้อความเมื่อต้องการแชร์" : "Paste the link into a message to share it."}>
                      <button
                        type="button"
                        onClick={() => {
                          onCopyShareLink(project.id, bld.id);
                          setCopiedKey(bld.id);
                          setTimeout(() => setCopiedKey(null), 2500);
                        }}
                        aria-label={isTH ? "คัดลอกลิงก์อาคารนี้" : "Copy building share link"}
                        className="flex h-9 w-9 shrink-0 cursor-pointer items-center justify-center rounded-lg border border-bim-lineStrong bg-bim-surface text-bim-brandDark transition-colors hover:border-bim-brand hover:bg-bim-brandSoft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand"
                      >
                        {copiedKey === bld.id ? (
                          <Check className="h-4 w-4 text-bim-success" strokeWidth={2.2} />
                        ) : (
                          <Link2 className="h-4 w-4" strokeWidth={2} />
                        )}
                      </button>
                    </RichTooltip>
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
              <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
                description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button aria-label={isTH ? "ปิด" : "Close"}
                  type="button"
                  onClick={() => setModalOpen(false)}
                  className="rounded-md border border-bim-lineStrong bg-bim-surface px-2 py-0.5 text-xs"
                >
                  <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                </button>
              </RichTooltip>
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
              <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
                description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => setModalOpen(false)}
                  className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold"
                >
                  {isTH ? "ยกเลิก" : "Cancel"}
                </button>
              </RichTooltip>
              <RichTooltip layout="contents" title={isTH ? "บันทึก" : "Save"}
                description={isTH ? "ใช้การเปลี่ยนแปลงที่กรอกไว้" : "Apply the changes entered here."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="submit"
                  className="h-8 rounded bg-bim-brand px-4 text-xs font-semibold text-white hover:bg-bim-brandDark"
                >
                  <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {editingBldId ? (isTH ? "บันทึก" : "Save") : isTH ? "เพิ่มอาคาร & เปิด Wizard" : "Add & Open Wizard"}
                </button>
              </RichTooltip>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
