"use client";

import React, { useMemo, useState } from "react";
import { computeEffectiveRoomStatus } from "@/lib/spatial-link";
import type { ProjectWorkspace } from "@/lib/types";

interface ProjectHubPanelProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  canCreateProject?: boolean;
  userRoleByProject?: Record<string, string>;
  projects: ProjectWorkspace[];
  activeProjectId: string;
  onSelectProject: (projectId: string) => void;
  onCreateProject: (input: {
    projectCode: string;
    projectName: string;
    client: string;
    status: ProjectWorkspace["status"];
    openSelector: boolean;
  }) => void;
  onUpdateProject: (
    projectId: string,
    patch: { projectCode: string; projectName: string; client: string; status: ProjectWorkspace["status"] }
  ) => void;
  onDeleteProject: (projectId: string) => void;
  onOpenMembers?: (projectId: string) => void;
  onImportBimsync: (e: React.ChangeEvent<HTMLInputElement>) => void;
  onImportGasJson: (e: React.ChangeEvent<HTMLInputElement>) => void;
}

const PROJECT_STATUS_PILL: Record<ProjectWorkspace["status"], string> = {
  Active: "bg-bim-successSoft text-bim-success",
  Planning: "bg-bim-infoSoft text-bim-info",
  Completed: "bg-bim-brandSoft text-bim-brandDark",
  Archived: "bg-bim-neutralSoft text-bim-ink3",
};

export function ProjectHubPanel({
  lang,
  isReadOnly,
  canCreateProject = true,
  userRoleByProject,
  projects,
  activeProjectId,
  onSelectProject,
  onCreateProject,
  onUpdateProject,
  onDeleteProject,
  onOpenMembers,
  onImportBimsync,
  onImportGasJson,
}: ProjectHubPanelProps) {
  const isTH = lang === "th";
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState<"ALL" | ProjectWorkspace["status"]>("ALL");

  // Create / Edit Project Modal
  const [modalOpen, setModalOpen] = useState(false);
  const [editingProjId, setEditingProjId] = useState<string | null>(null);
  const [formCode, setFormCode] = useState("");
  const [formName, setFormName] = useState("");
  const [formClient, setFormClient] = useState("");
  const [formStatus, setFormStatus] = useState<ProjectWorkspace["status"]>("Active");
  const [openSelectorAfter, setOpenSelectorAfter] = useState(true);

  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null);

  const totals = useMemo(() => {
    let totalBuildings = 0;
    let totalRooms = 0;
    let clearedRooms = 0;
    let holdRooms = 0;
    let openIssues = 0;

    for (const p of projects) {
      totalBuildings += p.buildings.length;
      for (const b of p.buildings) {
        totalRooms += b.rooms.length;
        for (const rm of b.rooms) {
          const st = computeEffectiveRoomStatus(rm, b.issues).effectiveStatus;
          if (st === "Cleared") clearedRooms++;
          if (st === "Hold") holdRooms++;
        }
        openIssues += b.issues.filter((i) => i.status !== "Closed").length;
      }
    }
    return { totalBuildings, totalRooms, clearedRooms, holdRooms, openIssues };
  }, [projects]);

  const filteredProjects = useMemo(() => {
    const q = search.trim().toLowerCase();
    return projects.filter((p) => {
      if (statusFilter !== "ALL" && p.status !== statusFilter) return false;
      if (!q) return true;
      const hay = `${p.projectCode} ${p.projectName} ${p.client} ${p.buildings
        .map((b) => `${b.buildingCode} ${b.buildingName}`)
        .join(" ")}`.toLowerCase();
      return hay.includes(q);
    });
  }, [projects, search, statusFilter]);

  const openCreateModal = () => {
    setEditingProjId(null);
    setFormCode(`PRJ-${String(projects.length + 1).padStart(2, "0")}`);
    setFormName("");
    setFormClient("");
    setFormStatus("Active");
    setOpenSelectorAfter(true);
    setModalOpen(true);
  };

  const openEditModal = (p: ProjectWorkspace, ev: React.MouseEvent) => {
    ev.stopPropagation();
    setEditingProjId(p.id);
    setFormCode(p.projectCode);
    setFormName(p.projectName);
    setFormClient(p.client);
    setFormStatus(p.status);
    setModalOpen(true);
  };

  const handleSubmitModal = (e: React.FormEvent) => {
    e.preventDefault();
    if (!formName.trim() && !formCode.trim()) return;
    if (editingProjId) {
      onUpdateProject(editingProjId, {
        projectCode: formCode.trim() || "PRJ",
        projectName: formName.trim() || formCode.trim(),
        client: formClient.trim(),
        status: formStatus,
      });
    } else {
      onCreateProject({
        projectCode: formCode.trim() || `PRJ-${projects.length + 1}`,
        projectName: formName.trim() || `Project ${projects.length + 1}`,
        client: formClient.trim(),
        status: formStatus,
        openSelector: openSelectorAfter,
      });
    }
    setModalOpen(false);
  };

  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
      {/* TOP HUB TOOLBAR */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surface px-4 py-3">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="text-base font-bold text-bim-ink">
              🏢 {isTH ? "ศูนย์รวมโครงการ (Project Hub)" : "Project Hub — All Projects"}
            </h1>
            <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {projects.length} {isTH ? "โครงการ" : "Projects"}
            </span>
            {isReadOnly && (
              <span className="rounded-full bg-bim-warnSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-warn">
                👁 {isTH ? "โหมดอ่านอย่างเดียว" : "Read-Only Mode"}
              </span>
            )}
          </div>
          <div className="mt-0.5 text-xs text-bim-ink3">
            {isTH
              ? "ขั้นที่ 1: สร้างหรือเลือกโครงการ → ระบบจะเปิดหน้าเลือกอาคารของโครงการนั้นโดยเฉพาะ"
              : "Step 1: Create or choose a project to open its dedicated Building Selector page."}
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          {!isReadOnly && canCreateProject && (
            <>
              <label className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
                📥 {isTH ? "นำเข้า GAS JSON" : "Import GAS JSON"}
                <input type="file" accept=".json" className="hidden" onChange={onImportGasJson} />
              </label>
              <label className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
                📦 {isTH ? "นำเข้า .bimsync" : "Import .bimsync"}
                <input type="file" accept=".bimsync,.zip" className="hidden" onChange={onImportBimsync} />
              </label>
              <button
                type="button"
                onClick={openCreateModal}
                className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                + {isTH ? "สร้างโครงการใหม่" : "Create New Project"}
              </button>
            </>
          )}
          {!isReadOnly && !canCreateProject && (
            <span
              title={isTH ? "แบบ A: เฉพาะ Global Super Admin สร้างโครงการใหม่ได้" : "Option A: Only Global Super Admins may create new projects"}
              className="rounded-full border border-bim-line bg-bim-surfaceAlt px-2.5 py-1 text-[11px] font-semibold text-bim-ink3"
            >
              🔒 {isTH ? "สร้างโครงการได้เฉพาะ Super Admin" : "Project Creation: Super Admin Only"}
            </span>
          )}
        </div>
      </div>

      {/* SCROLLABLE HUB CONTENT */}
      <div className="flex-1 overflow-y-auto bg-bim-canvas p-4">
        {/* 4 COMPACT KPI CARDS */}
        <div className="mb-3 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <div className="rounded-lg border border-bim-line bg-bim-surface p-3 shadow-sm">
            <div className="text-[10px] font-bold uppercase text-bim-ink3">
              {isTH ? "โครงการทั้งหมด" : "Total Projects"}
            </div>
            <div className="mt-1 text-xl font-bold text-bim-ink">{projects.length}</div>
          </div>
          <div className="rounded-lg border border-bim-line bg-bim-surface p-3 shadow-sm">
            <div className="text-[10px] font-bold uppercase text-bim-ink3">
              {isTH ? "อาคารทั้งหมด" : "Total Buildings"}
            </div>
            <div className="mt-1 text-xl font-bold text-bim-ink">{totals.totalBuildings}</div>
          </div>
          <div className="rounded-lg border border-bim-line bg-bim-surface p-3 shadow-sm">
            <div className="text-[10px] font-bold uppercase text-bim-ink3">
              {isTH ? "ห้องตรวจรวม (Cleared / Hold)" : "Rooms (Cleared / Hold)"}
            </div>
            <div className="mt-1 text-xl font-bold text-bim-brandDark">
              {totals.totalRooms}{" "}
              <span className="text-xs font-semibold text-bim-ink2">
                ({totals.clearedRooms} ✓ / {totals.holdRooms} Hold)
              </span>
            </div>
          </div>
          <div className="rounded-lg border border-bim-line bg-bim-surface p-3 shadow-sm">
            <div className="text-[10px] font-bold uppercase text-bim-ink3">
              {isTH ? "BIM Issues ค้างรวม" : "Total Open BIM Issues"}
            </div>
            <div className="mt-1 text-xl font-bold text-bim-danger">{totals.openIssues}</div>
          </div>
        </div>

        {/* FILTER TOOLBAR */}
        <div className="mb-4 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-line bg-bim-surface px-3.5 py-2">
          <input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder={isTH ? "🔍 ค้นหารหัสโครงการ, ชื่อ, ลูกค้า..." : "🔍 Search code, project, client..."}
            className="h-8 w-56 rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none sm:w-72"
          />
          <div className="flex flex-wrap items-center gap-1">
            {(["ALL", "Active", "Planning", "Completed"] as const).map((st) => (
              <button
                key={st}
                type="button"
                onClick={() => setStatusFilter(st)}
                className={`h-8 rounded-full border px-3 text-xs font-semibold ${
                  statusFilter === st
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:bg-bim-surfaceAlt"
                }`}
              >
                {st === "ALL" ? (isTH ? "ทั้งหมด" : "All") : st}
              </button>
            ))}
          </div>
        </div>

        {/* PROJECT CARDS GRID (Clicking a card opens Building Selector!) */}
        {filteredProjects.length === 0 ? (
          <div className="rounded-lg border border-bim-line bg-bim-surface p-10 text-center text-xs text-bim-ink3">
            {isTH ? "ไม่พบโครงการที่ตรงกับการค้นหา" : "No projects match your filter"}
          </div>
        ) : (
          <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-2 xl:grid-cols-3">
            {filteredProjects.map((proj) => {
              const isSelectedProj = proj.id === activeProjectId;
              const projRooms = proj.buildings.flatMap((b) => b.rooms);
              const projIssues = proj.buildings.flatMap((b) => b.issues);
              const projCleared = proj.buildings.reduce(
                (acc, b) =>
                  acc +
                  b.rooms.filter((rm) => computeEffectiveRoomStatus(rm, b.issues).effectiveStatus === "Cleared").length,
                0
              );
              const projOpenIss = projIssues.filter((i) => i.status !== "Closed").length;
              const projClosedIss = projIssues.length - projOpenIss;
              const pct =
                projRooms.length > 0
                  ? Math.round((projCleared / projRooms.length) * 100)
                  : projIssues.length > 0
                    ? Math.round((projClosedIss / projIssues.length) * 100)
                    : 0;

              return (
                <div
                  key={proj.id}
                  onClick={() => onSelectProject(proj.id)}
                  className={`flex cursor-pointer flex-col gap-3 rounded-lg border bg-bim-surface p-4 shadow-sm transition-all hover:border-bim-brand hover:shadow-md ${
                    isSelectedProj ? "border-bim-brand ring-1 ring-bim-brand/20" : "border-bim-line"
                  }`}
                >
                  {/* Card Header */}
                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-1.5">
                        <span className="max-w-[160px] truncate rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                          {proj.projectCode}
                        </span>
                        <span
                          className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${PROJECT_STATUS_PILL[proj.status]}`}
                        >
                          {proj.status}
                        </span>
                        {userRoleByProject?.[proj.id] && (
                          <span
                            className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                              userRoleByProject[proj.id] === "SuperAdmin"
                                ? "bg-bim-goldSoft text-bim-gold"
                                : userRoleByProject[proj.id] === "TeamAdmin"
                                ? "bg-bim-brandSoft text-bim-brandDark"
                                : userRoleByProject[proj.id] === "Assignee"
                                ? "bg-bim-infoSoft text-bim-info"
                                : "bg-bim-neutralSoft text-bim-ink2"
                            }`}
                          >
                            {userRoleByProject[proj.id]}
                          </span>
                        )}
                      </div>
                      <h2 className="mt-1.5 truncate text-sm font-bold text-bim-ink" title={proj.projectName}>
                        {proj.projectName}
                      </h2>
                      <div className="truncate text-[11px] text-bim-ink3">
                        {proj.client || (isTH ? "ไม่ระบุลูกค้า" : "No client specified")}
                      </div>
                    </div>

                    {!isReadOnly && (
                      <div className="flex shrink-0 items-center gap-1" onClick={(e) => e.stopPropagation()}>
                        {onOpenMembers &&
                          (userRoleByProject?.[proj.id] === "SuperAdmin" ||
                            userRoleByProject?.[proj.id] === "TeamAdmin") && (
                            <button
                              type="button"
                              onClick={() => onOpenMembers(proj.id)}
                              title={isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Manage members & permissions"}
                              className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                            >
                              👥
                            </button>
                          )}
                        {canCreateProject && (
                          <>
                            <button
                              type="button"
                              onClick={(e) => openEditModal(proj, e)}
                              title={isTH ? "แก้ไขโครงการ" : "Edit project"}
                              className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                            >
                              ✏️
                            </button>
                            {projects.length > 1 &&
                              (confirmDeleteId === proj.id ? (
                                <button
                                  type="button"
                                  onClick={() => {
                                    onDeleteProject(proj.id);
                                    setConfirmDeleteId(null);
                                  }}
                                  className="rounded bg-bim-danger px-2 py-0.5 text-[10px] font-bold text-white"
                                >
                                  {isTH ? "ยืนยันลบ" : "Confirm"}
                                </button>
                              ) : (
                                <button
                                  type="button"
                                  onClick={() => setConfirmDeleteId(proj.id)}
                                  title={isTH ? "ลบโครงการ" : "Delete project"}
                                  className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] text-bim-danger hover:bg-bim-dangerSoft"
                                >
                                  🗑
                                </button>
                              ))}
                          </>
                        )}
                      </div>
                    )}
                  </div>

                  {/* Progress Indicator */}
                  <div>
                    <div className="mb-1 flex justify-between text-[11px]">
                      <span className="text-bim-ink2">
                        {projRooms.length > 0
                          ? isTH
                            ? "ความคืบหน้าตรวจห้องรวม"
                            : "Overall Room Clearance"
                          : isTH
                            ? "ความคืบหน้าปิด Issues"
                            : "Issue Resolution"}
                      </span>
                      <b className="text-bim-ink">
                        {projRooms.length > 0
                          ? `${pct}% (${projCleared}/${projRooms.length})`
                          : projIssues.length > 0
                            ? `${pct}% (${projClosedIss}/${projIssues.length})`
                            : isTH
                              ? "ยังไม่มีข้อมูล"
                              : "Empty"}
                      </b>
                    </div>
                    <div className="h-2 w-full overflow-hidden rounded-full bg-bim-neutralSoft">
                      <div
                        className={`h-full rounded-full ${pct === 100 && (projRooms.length > 0 || projIssues.length > 0) ? "bg-bim-success" : "bg-bim-brand"}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                  </div>

                  {/* Badges Summary */}
                  <div className="flex flex-wrap gap-1.5">
                    <span className="rounded-full bg-bim-infoSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-info">
                      🏛 {proj.buildings.length} {isTH ? "อาคาร" : "Building(s)"}
                    </span>
                    <span
                      className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                        projOpenIss > 0 ? "bg-bim-dangerSoft text-bim-danger" : "bg-bim-successSoft text-bim-success"
                      }`}
                    >
                      {projOpenIss} Open Issues
                    </span>
                  </div>

                  {/* Card Footer: Select Building CTA */}
                  <div className="flex items-center justify-between gap-2 border-t border-bim-line pt-2.5">
                    <span className="truncate text-[11px] text-bim-ink3">
                      {proj.buildings.length > 0
                        ? proj.buildings.map((b) => b.buildingCode).join(", ")
                        : isTH
                          ? "รอเพิ่มอาคารแรก"
                          : "No buildings yet"}
                    </span>
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        onSelectProject(proj.id);
                      }}
                      className="h-8 shrink-0 rounded-md bg-bim-brand px-3 text-xs font-semibold text-white hover:bg-bim-brandDark"
                    >
                      {isTH ? `เลือกอาคาร (${proj.buildings.length})` : `Select Building (${proj.buildings.length})`} →
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* CREATE / EDIT PROJECT MODAL */}
      {modalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4"
          onClick={() => setModalOpen(false)}
        >
          <form
            onSubmit={handleSubmitModal}
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-md overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface shadow-2xl"
          >
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
              <strong className="text-sm text-bim-ink">
                {editingProjId
                  ? isTH
                    ? "แก้ไขรายละเอียดโครงการ"
                    : "Edit Project"
                  : isTH
                    ? "สร้างโครงการใหม่"
                    : "Create New Project"}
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
              <div className="grid grid-cols-2 gap-2.5">
                <label className="block">
                  <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                    {isTH ? "รหัสโครงการ" : "Project Code"}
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
                    {isTH ? "สถานะโครงการ" : "Status"}
                  </span>
                  <select
                    value={formStatus}
                    onChange={(e) => setFormStatus(e.target.value as ProjectWorkspace["status"])}
                    className="mt-1 h-8 w-full rounded border border-bim-lineStrong bg-bim-surfaceAlt px-2 text-xs"
                  >
                    <option value="Active">Active</option>
                    <option value="Planning">Planning</option>
                    <option value="Completed">Completed</option>
                    <option value="Archived">Archived</option>
                  </select>
                </label>
              </div>

              <label className="block">
                <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                  {isTH ? "ชื่อโครงการ" : "Project Name"}
                </span>
                <input
                  type="text"
                  required
                  value={formName}
                  onChange={(e) => setFormName(e.target.value)}
                  placeholder={isTH ? "เช่น โครงการโรงพยาบาล / โรงงาน..." : "e.g. Surgical Tower B"}
                  className="mt-1 h-8 w-full rounded border border-bim-lineStrong px-2.5 text-xs"
                />
              </label>

              <label className="block">
                <span className="text-[10.5px] font-bold uppercase text-bim-ink3">
                  {isTH ? "ลูกค้า / เจ้าของโครงการ" : "Client / Owner"}
                </span>
                <input
                  type="text"
                  value={formClient}
                  onChange={(e) => setFormClient(e.target.value)}
                  className="mt-1 h-8 w-full rounded border border-bim-lineStrong px-2.5 text-xs"
                />
              </label>

              {!editingProjId && (
                <label className="flex cursor-pointer items-center gap-2 rounded-md bg-bim-brandSoft px-3 py-2 text-xs font-semibold text-bim-brandDark">
                  <input
                    type="checkbox"
                    checked={openSelectorAfter}
                    onChange={(e) => setOpenSelectorAfter(e.target.checked)}
                  />
                  <span>
                    {isTH
                      ? "เปิดหน้าเลือกอาคารของโครงการนี้ทันทีหลังสร้าง"
                      : "Open Building Selector immediately after creating"}
                  </span>
                </label>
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
                ✓ {editingProjId ? (isTH ? "บันทึก" : "Save") : isTH ? "สร้างโครงการ" : "Create Project"}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
