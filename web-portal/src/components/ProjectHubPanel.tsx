"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useMemo, useState } from "react";
import { FolderPlus, Plus, Building2, Check, Eye, Lock, Pencil, Trash2, Users, X, Search } from "lucide-react";
import { resolveBuildingIssueCounts } from "@/lib/building-issue-cache";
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
    let totalModels = 0;
    let totalIssues = 0;
    let closedIssues = 0;
    let openIssues = 0;

    for (const p of projects) {
      totalBuildings += p.buildings.length;
      for (const b of p.buildings) {
        totalModels += b.federatedModels.filter((m) => m.sourceKind !== "demo").length;
        const c = resolveBuildingIssueCounts(b);
        totalIssues += c.totalIssues;
        closedIssues += c.closedIssues;
        openIssues += c.openIssues;
      }
    }
    return { totalBuildings, totalModels, totalIssues, closedIssues, openIssues };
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
              <Building2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ศูนย์รวมโครงการ (Project Hub)" : "Project Hub — All Projects"}
            </h1>
            <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {projects.length} {isTH ? "โครงการ" : "Projects"}
            </span>
            {isReadOnly && (
              <span className="rounded-full bg-bim-warnSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-warn">
                <Eye size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "โหมดอ่านอย่างเดียว" : "Read-Only Mode"}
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
            <RichTooltip layout="contents" title={isTH ? "สร้างโครงการ" : "Create project"}
              description={isTH ? "เปิดแบบฟอร์มสร้างโครงการใหม่" : "Open the form for a new project."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={openCreateModal}
                className="h-8 rounded-md bg-bim-brand px-3.5 text-xs font-semibold text-white hover:bg-bim-brandDark"
              >
                + {isTH ? "สร้างโครงการใหม่" : "Create New Project"}
              </button>
            </RichTooltip>
          )}
          {!isReadOnly && !canCreateProject && (
            <span
              title={isTH ? "แบบ A: เฉพาะ Global Super Admin สร้างโครงการใหม่ได้" : "Option A: Only Global Super Admins may create new projects"}
              className="rounded-full border border-bim-line bg-bim-surfaceAlt px-2.5 py-1 text-[11px] font-semibold text-bim-ink3"
            >
              <Lock size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "สร้างโครงการได้เฉพาะ Super Admin" : "Project Creation: Super Admin Only"}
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
              {isTH ? "โมเดล 3D (.ifc) / Issues ปิดแล้ว" : "3D Models / Closed Issues"}
            </div>
            <div className="mt-1 text-xl font-bold text-bim-brandDark">
              {totals.totalModels}{" "}
              <span className="text-xs font-semibold text-bim-ink2">
                ({totals.closedIssues}/{totals.totalIssues} Closed)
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
          <div className="relative">
            <Search size={14} strokeWidth={1.85} className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 text-bim-ink3" aria-hidden />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder={isTH ? "ค้นหารหัสโครงการ, ชื่อ, ลูกค้า..." : "Search code, project, client..."}
              className="h-8 w-56 rounded-md border border-bim-lineStrong bg-bim-surface pl-8 pr-2.5 text-xs text-bim-ink focus:border-bim-brand focus:outline-none sm:w-72"
            />
          </div>
          <div className="flex flex-wrap items-center gap-1">
            {(["ALL", "Active", "Planning", "Completed"] as const).map((st) => (
              <RichTooltip layout="contents" key={st} title={st === "ALL" ? (isTH ? "ทุกสถานะ" : "All statuses") : st}
                description={isTH ? "แสดงโครงการตามสถานะที่เลือก" : "Show projects that match the selected status."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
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
              </RichTooltip>
            ))}
          </div>
        </div>

        {/* PROJECT CARDS GRID (Clicking a card opens Building Selector!) */}
        {projects.length === 0 ? (
          <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-bim-lineStrong bg-bim-surface px-6 py-14 text-center shadow-sm">
            <div className="mb-3 flex h-12 w-12 items-center justify-center rounded-full bg-bim-brandSoft text-bim-brandDark">
              <FolderPlus className="h-6 w-6" strokeWidth={1.8} />
            </div>
            <h2 className="text-sm font-bold text-bim-ink">
              {isTH ? "ยังไม่มีโครงการในระบบ (เริ่มต้นที่ 0)" : "No projects yet (clean start)"}
            </h2>
            <p className="mt-1 max-w-md text-xs text-bim-ink2">
              {isTH
                ? "สร้างโครงการใหม่เพื่อเริ่มต้นจัดการอาคาร โมเดล 3D IFC และประเด็น .bimsync"
                : "Create your first BIM project to start adding buildings, 3D IFC models, and .bimsync issues."}
            </p>
            {!isReadOnly && canCreateProject && (
              <RichTooltip layout="contents" title={isTH ? "สร้างโครงการ" : "Create project"}
                description={isTH ? "เปิดแบบฟอร์มสร้างโครงการใหม่" : "Open the form for a new project."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={openCreateModal}
                  className="mt-4 inline-flex h-10 cursor-pointer items-center gap-1.5 rounded-lg bg-bim-brand px-4 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand focus-visible:ring-offset-1"
                >
                  <Plus className="h-4 w-4" strokeWidth={2.2} />
                  <span>{isTH ? "สร้างโครงการแรก" : "Create First Project"}</span>
                </button>
              </RichTooltip>
            )}
          </div>
        ) : filteredProjects.length === 0 ? (
          <div className="rounded-lg border border-bim-line bg-bim-surface p-10 text-center text-xs text-bim-ink3">
            {isTH ? "ไม่พบโครงการที่ตรงกับการค้นหา" : "No projects match your filter"}
          </div>
        ) : (
          <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-2 xl:grid-cols-3">
            {filteredProjects.map((proj) => {
              const isSelectedProj = proj.id === activeProjectId;
              let projTotalIss = 0;
              let projClosedIss = 0;
              let projOpenIss = 0;
              for (const b of proj.buildings) {
                const c = resolveBuildingIssueCounts(b);
                projTotalIss += c.totalIssues;
                projClosedIss += c.closedIssues;
                projOpenIss += c.openIssues;
              }
              const pct =
                projTotalIss > 0
                  ? Math.round((projClosedIss / projTotalIss) * 100)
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
                            <RichTooltip layout="contents" title={isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Manage members & permissions"}
                              description={isTH ? "เปิดการจัดการสมาชิกและสิทธิ์ของโครงการ" : "Open project membership and access settings."} hint={isTH ? "ตรวจบทบาทของสมาชิกได้ในรายการ" : "Use the member list to review project roles."}>
                              <button
                                type="button"
                                onClick={() => onOpenMembers(proj.id)}
                                aria-label={isTH ? "จัดการสมาชิกและสิทธิ์เข้าถึง" : "Manage members & permissions"}
                                className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                              >
                                <Users size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                              </button>
                            </RichTooltip>
                          )}
                        {canCreateProject && (
                          <>
                            <RichTooltip layout="contents" title={isTH ? "แก้ไขโครงการ" : "Edit project"}
                              description={isTH ? "เปิดรายละเอียดโครงการเพื่อแก้ไข" : "Open the project details for editing."} hint={isTH ? "กดบันทึกในหน้าต่างแก้ไขเพื่อใช้ข้อมูลใหม่" : "Save in the dialog to apply the change."}>
                              <button
                                type="button"
                                onClick={(e) => openEditModal(proj, e)}
                                aria-label={isTH ? "แก้ไขโครงการ" : "Edit project"}
                                className="rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                              >
                                <Pencil size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                              </button>
                            </RichTooltip>
                            {confirmDeleteId === proj.id ? (
                              <RichTooltip layout="contents" title={isTH ? "ยืนยันลบโครงการ" : "Confirm delete project"}
                                description={isTH ? "ลบโครงการนี้หลังจากยืนยัน" : "Delete this project after confirmation."}
                                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                                <button
                                  type="button"
                                  onClick={() => {
                                    onDeleteProject(proj.id);
                                    setConfirmDeleteId(null);
                                  }}
                                  className="cursor-pointer rounded bg-bim-danger px-2 py-0.5 text-[10px] font-bold text-white"
                                >
                                  {isTH ? "ยืนยันลบ" : "Confirm"}
                                </button>
                              </RichTooltip>
                            ) : (
                              <RichTooltip layout="contents" title={isTH ? "ลบโครงการ" : "Delete project"}
                                description={isTH ? "เปิดหน้าต่างยืนยันการลบโครงการนี้" : "Open the confirmation for deleting this project."} hint={isTH ? "ตรวจชื่อโครงการก่อนยืนยัน" : "Check the project name before confirming."}>
                                <button
                                  type="button"
                                  onClick={() => setConfirmDeleteId(proj.id)}
                                  aria-label={isTH ? "ลบโครงการ" : "Delete project"}
                                  className="cursor-pointer rounded border border-bim-lineStrong bg-bim-surface px-1.5 py-0.5 text-[10.5px] text-bim-danger hover:bg-bim-dangerSoft"
                                >
                                  <Trash2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                                </button>
                              </RichTooltip>
                            )}
                          </>
                        )}
                      </div>
                    )}
                  </div>

                  {/* Progress Indicator */}
                  <div>
                    <div className="mb-1 flex justify-between text-[11px]">
                      <span className="text-bim-ink2">
                        {isTH ? "ความคืบหน้าปิด Issues" : "Issue Resolution"}
                      </span>
                      <b className="text-bim-ink">
                        {projTotalIss > 0
                          ? `${pct}% (${projClosedIss}/${projTotalIss})`
                          : isTH
                            ? "ยังไม่มีข้อมูล"
                            : "Empty"}
                      </b>
                    </div>
                    <div className="h-2 w-full overflow-hidden rounded-full bg-bim-neutralSoft">
                      <div
                        className={`h-full rounded-full ${pct === 100 && projTotalIss > 0 ? "bg-bim-success" : "bg-bim-brand"}`}
                        style={{ width: `${pct}%` }}
                      />
                    </div>
                  </div>

                  {/* Badges Summary */}
                  <div className="flex flex-wrap gap-1.5">
                    <span className="rounded-full bg-bim-infoSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-info">
                      <Building2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {proj.buildings.length} {isTH ? "อาคาร" : "Building(s)"}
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
                    <RichTooltip layout="contents" title={isTH ? "เปิดโครงการ" : "Open project"}
                      description={isTH ? "ดูอาคารภายในโครงการนี้" : "View the buildings in this project."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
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
                    </RichTooltip>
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
                  <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {editingProjId ? (isTH ? "บันทึก" : "Save") : isTH ? "สร้างโครงการ" : "Create Project"}
                </button>
              </RichTooltip>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
