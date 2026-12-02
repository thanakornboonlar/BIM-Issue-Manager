"use client";

import React, { useEffect, useState } from "react";
import { parseBimsyncArchive, type ParsedBimsyncPackage } from "@/lib/bimsync-parser";
import { analyzeAndCacheIfcFile, type IfcPreflightResult } from "@/lib/ifc-preflight";
import {
  checkBimsyncPreflight,
  evaluateWizardGates,
  type BimsyncPreflightReport,
} from "@/lib/setup-wizard-logic";
import type {
  BuildingWorkspace,
  ProjectWorkspace,
} from "@/lib/types";

interface GuidedSetupWizardProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  project: ProjectWorkspace;
  building: BuildingWorkspace;
  onUpdateStep1: (patch: {
    buildingCode: string;
    buildingName: string;
    coordinateMode: "Shared" | "ProjectInternal";
    floorSourceMode: "auto_ifc" | "manual";
    step1Confirmed: boolean;
  }) => void;
  onApplyIfcPreflight: (res: IfcPreflightResult, floorSourceMode: "auto_ifc" | "manual") => void;
  onRemoveIfcModels: () => void;
  onApplyBimsyncImport: (parsed: ParsedBimsyncPackage) => void;
  onSetBimsyncSkipped: (skipped: boolean) => void;
  onLaunchWorkspace: () => void;
}

interface AuditLogEntry {
  kind: "PASS" | "BLOCK" | "WARN" | "INFO";
  time: string;
  msg: string;
}

const STEPS_META = [
  {
    id: 1 as const,
    th: "1. อาคาร & พิกัด",
    en: "1. Building & Coord",
    subTh: "ล็อกโหมดพิกัดเริ่มต้น",
    subEn: "Lock coord mode",
  },
  {
    id: 2 as const,
    th: "2. นำเข้าโมเดล 3D (.ifc)",
    en: "2. Import IFC 3D",
    subTh: "Pre-Flight Mesh & Grid",
    subEn: "Pre-flight mesh & grid",
  },
  {
    id: 3 as const,
    th: "3. Sync แพ็กเกจ .bimsync",
    en: "3. Sync .bimsync",
    subTh: "ตรวจ Issue & พิกัดตรง 100%",
    subEn: "Verify issues & coords",
  },
  {
    id: 4 as const,
    th: "4. ตรวจความพร้อม & เปิดใช้",
    en: "4. Readiness & Launch",
    subTh: "สรุปผล & เปิด 3D BIM",
    subEn: "Final 3D launch check",
  },
];

export function GuidedSetupWizard({
  lang,
  isReadOnly,
  project,
  building,
  onUpdateStep1,
  onApplyIfcPreflight,
  onRemoveIfcModels,
  onApplyBimsyncImport,
  onSetBimsyncSkipped,
  onLaunchWorkspace,
}: GuidedSetupWizardProps) {
  const isTH = lang === "th";
  const gates = evaluateWizardGates(building);

  const [currentStep, setCurrentStep] = useState<1 | 2 | 3 | 4>(() => gates.maxUnlockedStep);
  const [codeInput, setCodeInput] = useState(building.buildingCode);
  const [nameInput, setNameInput] = useState(building.buildingName);
  const [coordMode, setCoordMode] = useState<"Shared" | "ProjectInternal">(
    building.setupState?.coordinateMode ?? "Shared"
  );
  const [floorSourceMode, setFloorSourceMode] = useState<"auto_ifc" | "manual">(
    building.setupState?.floorSourceMode ?? "auto_ifc"
  );

  const [ifcBusy, setIfcBusy] = useState(false);
  const [ifcError, setIfcError] = useState("");
  const [lastAnchorText, setLastAnchorText] = useState("");

  const [bimsyncBusy, setBimsyncBusy] = useState(false);
  const [preflightReport, setPreflightReport] = useState<BimsyncPreflightReport | null>(null);
  const [lastPkgFileName, setLastPkgFileName] = useState("");

  const [toastMsg, setToastMsg] = useState("");
  const [logs, setLogs] = useState<AuditLogEntry[]>([]);

  useEffect(() => {
    setCodeInput(building.buildingCode);
    setNameInput(building.buildingName);
    setCoordMode(building.setupState?.coordinateMode ?? "Shared");
    setFloorSourceMode(building.setupState?.floorSourceMode ?? "auto_ifc");
    const nextGates = evaluateWizardGates(building);
    setCurrentStep(nextGates.maxUnlockedStep);
    setPreflightReport(null);
    setIfcError("");
  }, [building.id]);

  const appendLog = (kind: AuditLogEntry["kind"], msg: string) => {
    const time = new Date().toLocaleTimeString(isTH ? "th-TH" : "en-US", { hour12: false });
    setLogs((prev) => [{ kind, time, msg }, ...prev].slice(0, 30));
  };

  const triggerToast = (msg: string) => {
    setToastMsg(msg);
    setTimeout(() => {
      setToastMsg((cur) => (cur === msg ? "" : cur));
    }, 3400);
  };

  const handleStepTabClick = (targetStep: 1 | 2 | 3 | 4) => {
    if (targetStep > gates.maxUnlockedStep) {
      const blocking = STEPS_META[gates.maxUnlockedStep - 1];
      const msg = isTH
        ? `🔒 ข้ามขั้นไม่ได้: กรุณาทำให้ "${blocking.th}" ผ่านเงื่อนไขก่อนเพื่อป้องกัน Error`
        : `🔒 Step locked: Please complete "${blocking.en}" first to prevent downstream errors.`;
      triggerToast(msg);
      appendLog("BLOCK", msg);
      return;
    }
    setCurrentStep(targetStep);
  };

  const step1InputValid = codeInput.trim().length > 0 && nameInput.trim().length > 0;

  const handleConfirmStep1 = () => {
    if (!step1InputValid || isReadOnly) return;
    onUpdateStep1({
      buildingCode: codeInput.trim(),
      buildingName: nameInput.trim(),
      coordinateMode: coordMode,
      floorSourceMode,
      step1Confirmed: true,
    });
    appendLog(
      "PASS",
      isTH
        ? `Step 1 ผ่าน: อาคาร ${codeInput.trim()} (โหมดพิกัด ${coordMode})`
        : `Step 1 passed: ${codeInput.trim()} (${coordMode} Coordinates)`
    );
    setCurrentStep(2);
  };

  const handleIfcUpload = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files ?? []);
    e.target.value = "";
    if (files.length === 0 || isReadOnly) return;

    setIfcBusy(true);
    setIfcError("");
    let runningCount = building.federatedModels.filter((m) => m.sourceKind !== "demo").length;

    try {
      for (const file of files) {
        const res = await analyzeAndCacheIfcFile(file, runningCount);
        if (res.meshCount === 0) {
          const errMsg = isTH
            ? `ไม่พบเรขาคณิต 3D (0 Meshes) ในไฟล์ ${file.name} — ระบบล็อกไม่ให้ไปขั้นที่ 3 จนกว่าจะอัปโหลดไฟล์ที่สมบูรณ์`
            : `No 3D mesh geometry found (0 meshes) in ${file.name}. Export visible 3D elements before proceeding.`;
          setIfcError(errMsg);
          appendLog("BLOCK", errMsg);
          continue;
        }
        onApplyIfcPreflight(res, floorSourceMode);
        runningCount++;
        const anchorDist = Math.hypot(res.anchorThree.x, res.anchorThree.y, res.anchorThree.z);
        setLastAnchorText(
          anchorDist > 500
            ? `Float64 Rebase (${res.anchorThree.x.toLocaleString()}m, ${(-res.anchorThree.z).toLocaleString()}m)`
            : `Local Origin (${res.anchorThree.x}m, ${(-res.anchorThree.z)}m)`
        );
        if (res.gridAxes.length === 0) {
          appendLog(
            "WARN",
            isTH
              ? `โหลด ${file.name} สำเร็จ (${res.meshCount.toLocaleString()} Meshes) แต่ไม่พบ IfcGrid`
              : `Loaded ${file.name} (${res.meshCount.toLocaleString()} meshes), 0 IfcGrid lines found.`
          );
        } else {
          appendLog(
            "PASS",
            isTH
              ? `Pre-Flight IFC ผ่าน: ${file.name} (${res.meshCount.toLocaleString()} Meshes, ${res.storeys.length} Storeys, ${res.gridAxes.length} Grid Axes)`
              : `IFC Pre-Flight passed: ${file.name} (${res.meshCount.toLocaleString()} meshes, ${res.storeys.length} storeys, ${res.gridAxes.length} grids)`
          );
        }
      }
    } catch (err) {
      const msg = err instanceof Error ? err.message : "Failed to inspect IFC file.";
      setIfcError(msg);
      appendLog("BLOCK", msg);
    } finally {
      setIfcBusy(false);
    }
  };

  const handleBimsyncUpload = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file || isReadOnly) return;

    setBimsyncBusy(true);
    setLastPkgFileName(file.name);
    onSetBimsyncSkipped(false);

    try {
      const buf = await file.arrayBuffer();
      const parsed = await parseBimsyncArchive(buf, building.floors, building.rooms, true);
      const report = checkBimsyncPreflight(parsed, building);
      setPreflightReport(report);

      if (!report.ok) {
        appendLog("BLOCK", isTH ? report.errorMessageTh : report.errorMessageEn);
        return;
      }

      onApplyBimsyncImport(parsed);
      appendLog(
        "PASS",
        isTH
          ? `Pre-Flight .bimsync ผ่าน: นำเข้า ${report.issueCount} Issues (ตรงกรอบอาคาร ${report.matchPct}%, Filter เริ่มต้น = ทุกชั้น)`
          : `.bimsync Pre-Flight passed: imported ${report.issueCount} issues (${report.matchPct}% bounds match, Filter = All)`
      );
    } catch (err) {
      const msg = err instanceof Error ? err.message : "Failed to parse .bimsync archive.";
      appendLog("BLOCK", msg);
      triggerToast(`❌ ${msg}`);
    } finally {
      setBimsyncBusy(false);
    }
  };

  const realIfcModels = building.federatedModels.filter((m) => m.sourceKind !== "demo");

  return (
    <div className="flex h-full flex-col gap-3 overflow-y-auto bg-bim-canvas p-1">
      {/* WIZARD HEADER BANNER */}
      <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-line border-l-4 border-l-bim-brand bg-bim-surface px-4 py-2.5">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="text-sm font-bold text-bim-ink">
              🧭{" "}
              {isTH
                ? `ตัวช่วยตั้งค่าและซิงก์ทีละขั้นตอน: ${building.buildingCode} · ${building.buildingName}`
                : `Guided Setup & Sync Wizard: ${building.buildingCode} · ${building.buildingName}`}
            </h1>
            <span
              className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                gates.isWorkspaceUnlocked
                  ? "bg-bim-successSoft text-bim-success"
                  : "bg-bim-warnSoft text-bim-warn"
              }`}
            >
              {gates.isWorkspaceUnlocked
                ? isTH
                  ? "✓ ปลดล็อก Workspace แล้ว"
                  : "✓ Workspace Unlocked"
                : isTH
                  ? `🔒 บังคับทีละขั้น (${gates.maxUnlockedStep}/4)`
                  : `🔒 Strict Sequential (${gates.maxUnlockedStep}/4)`}
            </span>
          </div>
          <p className="mt-0.5 text-[11px] text-bim-ink2">
            {isTH
              ? "บังคับทำครบตามลำดับ 1) อาคาร & พิกัด → 2) โมเดล 3D (.ifc) → 3) .bimsync (Strict 3A) → 4) เปิดใช้งาน 3D BIM เพื่อป้องกัน Error โมเดลหรือ Issue ไม่แสดง"
              : "Enforces strict order: 1) Building & Coord → 2) 3D .ifc → 3) .bimsync (Strict 3A) → 4) Launch 3D BIM."}
          </p>
        </div>
        <div className="text-[11px] font-semibold text-bim-ink3">
          {project.projectCode} · {project.projectName}
        </div>
      </div>

      {/* 4-STEP LOCKED STEPPER */}
      <div className="rounded-lg border border-bim-line bg-bim-surface p-2.5">
        <div className="grid grid-cols-1 gap-2 lg:grid-cols-4">
          {STEPS_META.map((st) => {
            const passMap: Record<number, boolean> = {
              1: gates.step1Pass,
              2: gates.step2Pass,
              3: gates.step3Pass,
              4: gates.step4Pass,
            };
            const isActive = st.id === currentStep;
            const isLocked = st.id > gates.maxUnlockedStep;
            const isDone = st.id <= gates.maxUnlockedStep && passMap[st.id] && !isActive;

            return (
              <button
                key={st.id}
                type="button"
                onClick={() => handleStepTabClick(st.id)}
                className={`flex items-center gap-2.5 rounded-md border px-2.5 py-2 text-left transition-colors ${
                  isActive
                    ? "border-bim-brand bg-bim-brandSoft ring-1 ring-bim-brand/25"
                    : isDone
                      ? "border-bim-success/35 bg-bim-successSoft hover:border-bim-success"
                      : isLocked
                        ? "cursor-not-allowed border-bim-line bg-bim-neutralSoft opacity-80"
                        : "border-bim-line bg-bim-surfaceAlt hover:border-bim-brand"
                }`}
              >
                <span
                  className={`flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-[11px] font-bold ${
                    isActive
                      ? "bg-bim-brand text-white"
                      : isDone
                        ? "bg-bim-success text-white"
                        : isLocked
                          ? "border border-bim-lineStrong bg-bim-surface text-bim-ink3"
                          : "bg-bim-brandSoft text-bim-brandDark"
                  }`}
                >
                  {isDone ? "✓" : isLocked ? "🔒" : st.id}
                </span>
                <div className="min-w-0 flex-1">
                  <div className="truncate text-[11.5px] font-bold text-bim-ink">
                    {isTH ? st.th : st.en}
                  </div>
                  <div className="truncate text-[10px] text-bim-ink2">
                    {isLocked
                      ? isTH
                        ? "ล็อก: ทำขั้นก่อนหน้าก่อน"
                        : "Locked: finish prior step"
                      : isDone
                        ? isTH
                          ? "ผ่านแล้ว (คลิกดู/แก้ได้)"
                          : "Passed (click to view)"
                        : isTH
                          ? st.subTh
                          : st.subEn}
                  </div>
                </div>
              </button>
            );
          })}
        </div>
      </div>

      {/* TOAST BANNER */}
      {toastMsg && (
        <div className="rounded-md border border-bim-warn/40 bg-bim-warnSoft px-3 py-2 text-xs font-bold text-bim-warn">
          {toastMsg}
        </div>
      )}

      {/* MAIN TWO-COLUMN AREA */}
      <div className="grid grid-cols-1 gap-3 xl:grid-cols-[minmax(0,1fr)_330px]">
        {/* LEFT STEP BODY */}
        <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
          {/* STEP 1 */}
          {currentStep === 1 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  🏢{" "}
                  {isTH
                    ? "ขั้นที่ 1: กำหนดข้อมูลอาคาร & ล็อกโหมดพิกัด (Building & Coordinate Lock)"
                    : "Step 1: Building Info & Coordinate Lock"}
                </span>
                <span className="rounded-full bg-bim-brandSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-brandDark">
                  Step 1 Gate: Required
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="rounded-md border border-bim-info/30 bg-bim-infoSoft px-3 py-2 text-[11.5px] text-bim-info">
                  <strong>{isTH ? "ทำไมต้องตั้งค่านี้ก่อน?" : "Why lock coordinates first?"}</strong>{" "}
                  {isTH
                    ? "ระบบจะใช้โหมดพิกัดนี้ตรวจเช็กไฟล์ .bimsync ใน Step 3 แบบ Strict (แบบ 3A) เพื่อป้องกันหมุด Issue กระเด็นหลุดออกจากโมเดล .ifc"
                    : "This coordinate base enforces strict 3A verification against your .bimsync archive in Step 3."}
                </div>

                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <label className="block">
                    <span className="mb-1 block text-[11px] font-bold text-bim-ink2">
                      {isTH ? "รหัสอาคาร (Building Code) *" : "Building Code *"}
                    </span>
                    <input
                      type="text"
                      disabled={isReadOnly}
                      value={codeInput}
                      onChange={(e) => setCodeInput(e.target.value)}
                      placeholder="BLD-T5"
                      className="h-8 w-full rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink"
                    />
                  </label>
                  <label className="block">
                    <span className="mb-1 block text-[11px] font-bold text-bim-ink2">
                      {isTH ? "ชื่ออาคาร (Building Name) *" : "Building Name *"}
                    </span>
                    <input
                      type="text"
                      disabled={isReadOnly}
                      value={nameInput}
                      onChange={(e) => setNameInput(e.target.value)}
                      placeholder="ITG-T5 Main Building"
                      className="h-8 w-full rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs text-bim-ink"
                    />
                  </label>
                </div>

                <div>
                  <span className="mb-1.5 block text-[11px] font-bold text-bim-ink2">
                    {isTH ? "ระบบพิกัดหลักของอาคาร (Coordinate Mode) *" : "Coordinate Mode *"}
                  </span>
                  <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
                    <button
                      type="button"
                      disabled={isReadOnly}
                      onClick={() => setCoordMode("Shared")}
                      className={`rounded-md border p-3 text-left ${
                        coordMode === "Shared"
                          ? "border-bim-brand bg-bim-brandSoft ring-1 ring-bim-brand/25"
                          : "border-bim-lineStrong bg-bim-surface hover:border-bim-brand"
                      }`}
                    >
                      <div className="flex items-center justify-between font-bold text-bim-ink">
                        <span>🌐 Shared Coordinates ({isTH ? "แนะนำ" : "Recommended"})</span>
                        {coordMode === "Shared" && (
                          <span className="rounded-full bg-bim-brand px-2 py-0.5 text-[9.5px] text-white">
                            ✓
                          </span>
                        )}
                      </div>
                      <p className="mt-1 text-[11px] text-bim-ink2">
                        {isTH
                          ? "ใช้พิกัดโครงการร่วมกันระหว่าง AR / ST / MEP และ Navisworks (Auto-Rebase Float64)"
                          : "Standard shared survey coordinates across Revit & Navisworks."}
                      </p>
                    </button>

                    <button
                      type="button"
                      disabled={isReadOnly}
                      onClick={() => setCoordMode("ProjectInternal")}
                      className={`rounded-md border p-3 text-left ${
                        coordMode === "ProjectInternal"
                          ? "border-bim-brand bg-bim-brandSoft ring-1 ring-bim-brand/25"
                          : "border-bim-lineStrong bg-bim-surface hover:border-bim-brand"
                      }`}
                    >
                      <div className="flex items-center justify-between font-bold text-bim-ink">
                        <span>📍 Project Internal Origin</span>
                        {coordMode === "ProjectInternal" && (
                          <span className="rounded-full bg-bim-brand px-2 py-0.5 text-[9.5px] text-white">
                            ✓
                          </span>
                        )}
                      </div>
                      <p className="mt-1 text-[11px] text-bim-ink2">
                        {isTH
                          ? "ใช้สำหรับไฟล์ที่ Export จากจุด Origin ภายในของ Revit โดยตรง"
                          : "Use when both IFC and .bimsync use Revit Project Internal origin."}
                      </p>
                    </button>
                  </div>
                </div>

                <div>
                  <span className="mb-1.5 block text-[11px] font-bold text-bim-ink2">
                    {isTH ? "ที่มาของระดับชั้น (Floor Levels)" : "Floor Level Source"}
                  </span>
                  <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
                    <button
                      type="button"
                      disabled={isReadOnly}
                      onClick={() => setFloorSourceMode("auto_ifc")}
                      className={`rounded-md border p-3 text-left ${
                        floorSourceMode === "auto_ifc"
                          ? "border-bim-brand bg-bim-brandSoft"
                          : "border-bim-lineStrong bg-bim-surface"
                      }`}
                    >
                      <div className="font-bold text-bim-ink">
                        ⚡ {isTH ? "ดึงจาก .ifc อัตโนมัติ (แนะนำ)" : "Auto-sync from IfcBuildingStorey"}
                      </div>
                      <p className="mt-1 text-[11px] text-bim-ink2">
                        {isTH
                          ? "ใช้ชื่อชั้นและระดับความสูงจริงจาก IfcBuildingStorey ใน Step 2"
                          : "Populate real floor names & elevations from IFC in Step 2."}
                      </p>
                    </button>
                    <button
                      type="button"
                      disabled={isReadOnly}
                      onClick={() => setFloorSourceMode("manual")}
                      className={`rounded-md border p-3 text-left ${
                        floorSourceMode === "manual"
                          ? "border-bim-brand bg-bim-brandSoft"
                          : "border-bim-lineStrong bg-bim-surface"
                      }`}
                    >
                      <div className="font-bold text-bim-ink">
                        ✏️ {isTH ? "คงรายชื่อชั้นที่กำหนดไว้" : "Keep manual building floors"}
                      </div>
                      <p className="mt-1 text-[11px] text-bim-ink2">
                        {isTH
                          ? `ใช้รายการชั้นเดิมของอาคาร (${building.floors.length} ชั้น)`
                          : `Keep configured floor list (${building.floors.length} floors).`}
                      </p>
                    </button>
                  </div>
                </div>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs">
                <span className={step1InputValid ? "font-semibold text-bim-success" : "font-semibold text-bim-danger"}>
                  {step1InputValid
                    ? isTH
                      ? "✓ ข้อมูลอาคารครบถ้วน พร้อมไป Step 2"
                      : "✓ Ready for Step 2"
                    : isTH
                      ? "⚠ กรุณากรอกรหัสและชื่ออาคารให้ครบ"
                      : "⚠ Enter building code and name"}
                </span>
                <button
                  type="button"
                  disabled={!step1InputValid || isReadOnly}
                  onClick={handleConfirmStep1}
                  className="h-8 rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:opacity-45"
                >
                  {isTH ? "ยืนยัน & ไปขั้นที่ 2 (.ifc) →" : "Confirm & Step 2 (.ifc) →"}
                </button>
              </div>
            </>
          )}

          {/* STEP 2: IFC PRE-FLIGHT */}
          {currentStep === 2 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  🧊{" "}
                  {isTH
                    ? "ขั้นที่ 2: นำเข้าโมเดล 3D (.ifc) & ตรวจ Pre-Flight Check"
                    : "Step 2: Import 3D .ifc & Pre-Flight Check"}
                </span>
                <span
                  className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                    gates.step2Pass
                      ? "bg-bim-successSoft text-bim-success"
                      : ifcError
                        ? "bg-bim-dangerSoft text-bim-danger"
                        : "bg-bim-warnSoft text-bim-warn"
                  }`}
                >
                  {gates.step2Pass
                    ? "✓ IFC Pre-Flight Passed"
                    : ifcError
                      ? "✕ Blocked (IFC Error)"
                      : isTH
                        ? "⏳ รออัปโหลดไฟล์ .ifc"
                        : "⏳ Awaiting .ifc"}
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border-2 border-dashed border-bim-brand bg-bim-brandSoft p-4">
                  <div className="min-w-0 flex-1">
                    <div className="font-bold text-bim-brandDark">
                      📦{" "}
                      {isTH
                        ? "เลือกไฟล์ .ifc หรือ .bimfrag (เลือกหลายไฟล์พร้อมกันได้ เช่น AR.ifc, ST.ifc, MEP.ifc)"
                        : "Select .ifc or .bimfrag files (multi-select supported)"}
                    </div>
                    <div className="mt-0.5 text-[11px] text-bim-ink2">
                      {isTH
                        ? "ระบบจะตรวจ Mesh Count, หน่วย, IfcBuildingStorey, IfcGrid, Auto-Rebase Shared Coordinates และบันทึกลง IndexedDB"
                        : "Validates meshes, units, storeys, grids, Float64 bounds, and caches to IndexedDB."}
                    </div>
                  </div>
                  <div className="flex items-center gap-2">
                    {realIfcModels.length > 0 && !isReadOnly && (
                      <button
                        type="button"
                        onClick={() => {
                          onRemoveIfcModels();
                          setLastAnchorText("");
                          appendLog("WARN", isTH ? "ล้างรายการ .ifc เพื่ออัปโหลดใหม่" : "Cleared IFC models for re-upload");
                        }}
                        className="h-8 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 hover:border-bim-danger hover:text-bim-danger"
                      >
                        🗑 {isTH ? "ล้างไฟล์เดิม" : "Clear"}
                      </button>
                    )}
                    <label className="inline-flex h-8 cursor-pointer items-center rounded-md bg-bim-brand px-3.5 text-xs font-bold text-white hover:bg-bim-brandDark">
                      {ifcBusy
                        ? isTH
                          ? "⏳ กำลังตรวจ .ifc..."
                          : "⏳ Analyzing .ifc..."
                        : isTH
                          ? "เลือกไฟล์ .ifc"
                          : "Choose .ifc"}
                      <input
                        type="file"
                        multiple
                        accept=".ifc,.bimfrag,.zip"
                        disabled={isReadOnly || ifcBusy}
                        className="hidden"
                        onChange={handleIfcUpload}
                      />
                    </label>
                  </div>
                </div>

                {ifcError && (
                  <div className="rounded-md border border-bim-danger/40 bg-bim-dangerSoft p-3 text-xs text-bim-danger">
                    <div className="font-bold">❌ {ifcError}</div>
                    <ul className="mt-1 list-disc pl-5 text-[11px]">
                      <li>{isTH ? "ใน Revit กด VG แล้วตรวจว่าเปิด Model Categories ที่ต้องการไว้ใน 3D View" : "In Revit press VG and ensure 3D Model Categories are visible."}</li>
                      <li>{isTH ? "ใช้ IFC4 Reference View และเปิด Split Walls/Ducts by Level" : "Export with IFC4 Reference View."}</li>
                    </ul>
                  </div>
                )}

                {realIfcModels.length > 0 && (building.ifcGridAxes?.length ?? 0) === 0 && !ifcError && (
                  <div className="rounded-md border border-bim-warn/40 bg-bim-warnSoft p-2.5 text-[11px] text-bim-warn">
                    <strong>⚠️ {isTH ? "พบ 0 Grid Line (IfcGrid):" : "0 IfcGrid Axes found:"}</strong>{" "}
                    {isTH
                      ? "โมเดลโหลดสำเร็จและไปขั้นที่ 3 ได้ แต่ในหน้า 3D จะยังไม่มีเส้น Grid Line (ใน Revit: เปิด Grids ใน VG + ติ๊ก Export 2D plan view elements)"
                      : "You can proceed to Step 3, though the 3D view won't show IfcGrid lines."}
                  </div>
                )}

                {realIfcModels.length > 0 ? (
                  <div className="overflow-hidden rounded-md border border-bim-line">
                    <table className="w-full text-left text-[11.5px]">
                      <thead className="bg-bim-surfaceAlt text-[10.5px] uppercase text-bim-ink2">
                        <tr>
                          <th className="border-b border-bim-line px-3 py-2">{isTH ? "รายการ Pre-Flight" : "Pre-Flight Check"}</th>
                          <th className="border-b border-bim-line px-3 py-2">{isTH ? "ผลที่ตรวจพบ" : "Detected Value"}</th>
                          <th className="border-b border-bim-line px-3 py-2">{isTH ? "สถานะ" : "Status"}</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-bim-line">
                        <tr>
                          <td className="px-3 py-2 font-bold">{isTH ? "โมเดล 3D ที่แคชแล้ว" : "Cached 3D Models"}</td>
                          <td className="px-3 py-2">
                            <div className="flex flex-wrap gap-1">
                              {realIfcModels.map((m) => (
                                <span key={m.id} className="rounded bg-bim-neutralSoft px-2 py-0.5 text-[10.5px] font-semibold">
                                  {m.name} ({(m.sizeBytes / (1024 * 1024)).toFixed(1)} MB)
                                </span>
                              ))}
                            </div>
                          </td>
                          <td className="px-3 py-2">
                            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                              ✓ IndexedDB
                            </span>
                          </td>
                        </tr>
                        <tr>
                          <td className="px-3 py-2 font-bold">{isTH ? "จำนวน 3D Meshes" : "3D Mesh Count"}</td>
                          <td className="px-3 py-2 font-bold text-bim-ink">
                            {(building.ifcMeshCount ?? 0).toLocaleString()} meshes
                          </td>
                          <td className="px-3 py-2">
                            {(building.ifcMeshCount ?? 0) > 0 ? (
                              <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">✓ Pass</span>
                            ) : (
                              <span className="rounded-full bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger">✕ 0 Meshes</span>
                            )}
                          </td>
                        </tr>
                        <tr>
                          <td className="px-3 py-2 font-bold">{isTH ? "หน่วย & พิกัดกรอบโมเดล" : "Units & Model Bounds"}</td>
                          <td className="px-3 py-2 text-bim-ink2">
                            {building.ifcUnitLabel || "METRE"}
                            {lastAnchorText ? ` · ${lastAnchorText}` : ""}
                            {building.ifcBoundsMeters && (
                              <div className="text-[10px] text-bim-ink3">
                                X: {building.ifcBoundsMeters.minX}..{building.ifcBoundsMeters.maxX}m · Y: {building.ifcBoundsMeters.minY}..{building.ifcBoundsMeters.maxY}m
                              </div>
                            )}
                          </td>
                          <td className="px-3 py-2">
                            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">✓ Ready</span>
                          </td>
                        </tr>
                        <tr>
                          <td className="px-3 py-2 font-bold">IfcBuildingStorey / Floors</td>
                          <td className="px-3 py-2 text-bim-ink2">
                            {building.floors.map((f) => f.floorName).join(", ") || "—"}
                          </td>
                          <td className="px-3 py-2">
                            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
                              {building.floors.length} {isTH ? "ชั้น" : "floors"}
                            </span>
                          </td>
                        </tr>
                        <tr>
                          <td className="px-3 py-2 font-bold">IfcGrid Axes</td>
                          <td className="px-3 py-2 text-bim-ink2">
                            {(building.ifcGridAxes?.length ?? 0) > 0
                              ? `${building.ifcGridAxes!.length} axes (${building.ifcGridAxes!.slice(0, 8).map((g) => g.tag).join(", ")}${building.ifcGridAxes!.length > 8 ? "..." : ""})`
                              : isTH
                                ? "ไม่พบเส้น Grid"
                                : "None detected"}
                          </td>
                          <td className="px-3 py-2">
                            {(building.ifcGridAxes?.length ?? 0) > 0 ? (
                              <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">✓ Grid Ready</span>
                            ) : (
                              <span className="rounded-full bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn">Optional</span>
                            )}
                          </td>
                        </tr>
                      </tbody>
                    </table>
                  </div>
                ) : (
                  <div className="rounded-md border border-bim-line bg-bim-surfaceAlt p-6 text-center text-xs text-bim-ink3">
                    {isTH
                      ? "อัปโหลดไฟล์ .ifc อย่างน้อย 1 ไฟล์ที่มี Meshes > 0 เพื่อปลดล็อก Step 3"
                      : "Upload at least one valid .ifc file (> 0 meshes) to unlock Step 3."}
                  </div>
                )}
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs">
                <button
                  type="button"
                  onClick={() => handleStepTabClick(1)}
                  className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft"
                >
                  ← {isTH ? "ย้อนกลับ Step 1" : "Back to Step 1"}
                </button>
                <div className="flex items-center gap-2">
                  <span className={gates.step2Pass ? "font-semibold text-bim-success" : "text-bim-ink3"}>
                    {gates.step2Pass
                      ? isTH
                        ? "✓ พร้อมซิงก์ .bimsync ในขั้นถัดไป"
                        : "✓ Ready for .bimsync sync"
                      : isTH
                        ? "🔒 ต้องโหลด .ifc สำเร็จก่อน"
                        : "🔒 Valid IFC required"}
                  </span>
                  <button
                    type="button"
                    disabled={!gates.step2Pass}
                    onClick={() => setCurrentStep(3)}
                    className="h-8 rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:opacity-45"
                  >
                    {isTH ? "ยืนยันโมเดล 3D & ไปขั้นที่ 3 →" : "Confirm 3D & Step 3 →"}
                  </button>
                </div>
              </div>
            </>
          )}

          {/* STEP 3: SYNC .BIMSYNC (STRICT 3A) */}
          {currentStep === 3 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  📦{" "}
                  {isTH
                    ? "ขั้นที่ 3: Sync แพ็กเกจ .bimsync & ตรวจสอบพิกัดแบบ Strict (3A)"
                    : "Step 3: Sync .bimsync & Strict 3A Coordinate Verification"}
                </span>
                <span
                  className={`rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                    gates.step3Pass
                      ? "bg-bim-successSoft text-bim-success"
                      : preflightReport && !preflightReport.ok
                        ? "bg-bim-dangerSoft text-bim-danger"
                        : "bg-bim-warnSoft text-bim-warn"
                  }`}
                >
                  {building.setupState?.bimsyncSkipped
                    ? isTH
                      ? "⚠ ข้ามชั่วคราว (Manual)"
                      : "⚠ Skipped Intentionally"
                    : gates.step3Pass
                      ? `✓ ${building.issues.length} Issues Synced`
                      : preflightReport && !preflightReport.ok
                        ? "✕ Blocked (Strict 3A)"
                        : isTH
                          ? "⏳ รอนำเข้า .bimsync"
                          : "⏳ Awaiting .bimsync"}
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border-2 border-dashed border-bim-brand bg-bim-brandSoft p-4">
                  <div className="min-w-0 flex-1">
                    <div className="font-bold text-bim-brandDark">
                      📦 {isTH ? "เลือกไฟล์ .bimsync (จาก Navisworks หรือ Revit Add-in)" : "Select .bimsync package"}
                    </div>
                    <div className="mt-0.5 text-[11px] text-bim-ink2">
                      {isTH
                        ? `ตรวจ Strict 3A: โหมดพิกัดต้องตรงกับ "${building.setupState?.coordinateMode ?? coordMode}" และหมุดต้องอยู่ในกรอบโมเดล .ifc (ไม่คำนวณชดเชยหยาบ)`
                        : `Strict 3A: verifies coordinate mode "${building.setupState?.coordinateMode ?? coordMode}" and bounds containment.`}
                    </div>
                  </div>
                  <label className="inline-flex h-8 cursor-pointer items-center rounded-md bg-bim-brand px-3.5 text-xs font-bold text-white hover:bg-bim-brandDark">
                    {bimsyncBusy
                      ? isTH
                        ? "⏳ กำลังตรวจ .bimsync..."
                        : "⏳ Checking .bimsync..."
                      : isTH
                        ? "เลือกไฟล์ .bimsync"
                        : "Choose .bimsync"}
                    <input
                      type="file"
                      accept=".bimsync,.zip"
                      disabled={isReadOnly || bimsyncBusy}
                      className="hidden"
                      onChange={handleBimsyncUpload}
                    />
                  </label>
                </div>

                {preflightReport && !preflightReport.ok && !building.setupState?.bimsyncSkipped && (
                  <div className="rounded-md border border-bim-danger/40 bg-bim-dangerSoft p-3 text-xs text-bim-danger">
                    <div className="font-bold">
                      ❌ Blocked ({preflightReport.blockReason}): {isTH ? preflightReport.errorMessageTh : preflightReport.errorMessageEn}
                    </div>
                    <div className="mt-1.5 flex flex-wrap gap-2">
                      <button
                        type="button"
                        onClick={() => handleStepTabClick(1)}
                        className="rounded border border-bim-danger/40 bg-white px-2.5 py-1 text-[11px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                      >
                        ← {isTH ? "กลับไปตรวจสอบ Coordinate Mode ที่ Step 1" : "Check Coordinate Mode in Step 1"}
                      </button>
                    </div>
                  </div>
                )}

                {(preflightReport || (building.lastSync && building.issues.length > 0)) && !building.setupState?.bimsyncSkipped && (
                  <div className="space-y-2 rounded-md border border-bim-line bg-bim-surfaceAlt p-3">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <span className="font-bold text-bim-ink">
                        {isTH ? "ผลตรวจ Pre-Flight:" : "Pre-Flight Summary:"}{" "}
                        {lastPkgFileName || building.lastSync?.sourceModelName}
                      </span>
                      <span
                        className={`rounded-full px-2 py-0.5 text-[10px] font-bold ${
                          (preflightReport?.matchPct ?? 100) >= 80
                            ? "bg-bim-successSoft text-bim-success"
                            : "bg-bim-dangerSoft text-bim-danger"
                        }`}
                      >
                        {isTH ? "หมุดอยู่ในกรอบ .ifc:" : "Pins inside IFC bounds:"} {preflightReport?.matchPct ?? 100}%
                      </span>
                    </div>
                    <div className="h-2 overflow-hidden rounded-full border border-bim-line bg-bim-neutralSoft">
                      <div
                        className={`h-full ${
                          (preflightReport?.matchPct ?? 100) >= 80 ? "bg-bim-success" : "bg-bim-danger"
                        }`}
                        style={{ width: `${preflightReport?.matchPct ?? 100}%` }}
                      />
                    </div>
                    <div className="grid grid-cols-3 gap-2 text-[11px] text-bim-ink2">
                      <div><b>Issues:</b> {preflightReport?.issueCount ?? building.issues.length}</div>
                      <div><b>Before / After:</b> {preflightReport?.beforeCount ?? building.lastSync?.beforeCount ?? 0} / {preflightReport?.afterCount ?? building.lastSync?.afterCount ?? 0}</div>
                      <div><b>Coord Mode:</b> {preflightReport?.packageCoordMode ?? building.lastSync?.coordinateMode}</div>
                    </div>
                    {preflightReport && preflightReport.levelBreakdown.length > 0 && (
                      <div className="text-[11px] text-bim-ink2">
                        <b>{isTH ? "ชั้นที่พบ (ตั้ง Default Filter = ทุกชั้น):" : "Levels found (Default Filter = All):"}</b>{" "}
                        {preflightReport.levelBreakdown.map((l) => `${l.level} (${l.count})`).join(", ")}
                      </div>
                    )}
                  </div>
                )}

                <label className="flex cursor-pointer items-center gap-2 rounded-md border border-bim-line bg-bim-surface px-3 py-2 text-[11.5px] text-bim-ink2 hover:border-bim-brand">
                  <input
                    type="checkbox"
                    disabled={isReadOnly}
                    checked={Boolean(building.setupState?.bimsyncSkipped)}
                    onChange={(e) => {
                      onSetBimsyncSkipped(e.target.checked);
                      appendLog(
                        e.target.checked ? "WARN" : "INFO",
                        e.target.checked
                          ? isTH
                            ? "ผู้ใช้เลือก Opt-Out การนำเข้า .bimsync ชั่วคราว"
                            : "User opted to skip .bimsync temporarily"
                          : isTH
                            ? "ยกเลิกการข้าม — ต้องนำเข้า .bimsync"
                            : "Opt-out cleared"
                      );
                    }}
                  />
                  <span>
                    <strong>{isTH ? "Opt-Out โดยตั้งใจ:" : "Intentional Opt-Out:"}</strong>{" "}
                    {isTH
                      ? "ยังไม่นำเข้า .bimsync ในตอนนี้ (ขอเข้าไปดูโมเดล 3D .ifc ก่อน)"
                      : "Skip .bimsync import for now (explore 3D .ifc model first)."}
                  </span>
                </label>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs">
                <button
                  type="button"
                  onClick={() => handleStepTabClick(2)}
                  className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft"
                >
                  ← {isTH ? "ย้อนกลับ Step 2" : "Back to Step 2"}
                </button>
                <div className="flex items-center gap-2">
                  <span className={gates.step3Pass ? "font-semibold text-bim-success" : "text-bim-ink3"}>
                    {gates.step3Pass
                      ? isTH
                        ? "✓ พร้อมตรวจสรุปขั้นสุดท้าย"
                        : "✓ Ready for Step 4"
                      : isTH
                        ? "🔒 ต้องผ่าน Pre-Flight .bimsync ก่อน"
                        : "🔒 Valid .bimsync or opt-out required"}
                  </span>
                  <button
                    type="button"
                    disabled={!gates.step3Pass}
                    onClick={() => setCurrentStep(4)}
                    className="h-8 rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:opacity-45"
                  >
                    {isTH ? "สรุปความพร้อมขั้นที่ 4 →" : "Final Readiness Step 4 →"}
                  </button>
                </div>
              </div>
            </>
          )}

          {/* STEP 4: FINAL READINESS & LAUNCH */}
          {currentStep === 4 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  🚀 {isTH ? "ขั้นที่ 4: ตรวจสอบความพร้อมสุดท้ายก่อนเปิด 3D Workspace" : "Step 4: Final Readiness & Launch 3D BIM"}
                </span>
                <span className="rounded-full bg-bim-successSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-success">
                  ✓ Ready to Launch
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="rounded-md border border-bim-success/35 bg-bim-successSoft px-3 py-2 text-xs font-semibold text-bim-success">
                  ✓{" "}
                  {isTH
                    ? "ผ่านครบทั้ง 3 Gate แล้ว! พร้อมเปิดพื้นที่ทำงาน 3D BIM"
                    : "All 3 sequential gates passed! Ready to launch 3D BIM workspace."}
                </div>

                <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-3">
                  <div className="rounded-md border border-bim-success/35 bg-bim-successSoft p-3">
                    <div className="flex items-center justify-between font-bold text-bim-ink">
                      <span>1. {isTH ? "อาคาร & พิกัด" : "Building & Coord"}</span>
                      <span className="text-[10px] text-bim-success">✓ Locked</span>
                    </div>
                    <div className="mt-1 font-semibold">{building.buildingCode} · {building.buildingName}</div>
                    <div className="text-[10.5px] text-bim-ink2">Coordinate Mode: <code>{building.setupState?.coordinateMode ?? coordMode}</code></div>
                  </div>

                  <div className="rounded-md border border-bim-success/35 bg-bim-successSoft p-3">
                    <div className="flex items-center justify-between font-bold text-bim-ink">
                      <span>2. {isTH ? "โมเดล 3D (.ifc)" : "3D IFC Models"}</span>
                      <span className="text-[10px] text-bim-success">✓ Cached</span>
                    </div>
                    <div className="mt-1 font-semibold">
                      {realIfcModels.length} files · {(building.ifcMeshCount ?? 0).toLocaleString()} meshes
                    </div>
                    <div className="text-[10.5px] text-bim-ink2">
                      Grid Axes: {building.ifcGridAxes?.length ?? 0} · Storeys: {building.floors.length}
                    </div>
                  </div>

                  <div
                    className={`rounded-md border p-3 ${
                      building.setupState?.bimsyncSkipped
                        ? "border-bim-warn/35 bg-bim-warnSoft"
                        : "border-bim-success/35 bg-bim-successSoft"
                    }`}
                  >
                    <div className="flex items-center justify-between font-bold text-bim-ink">
                      <span>3. {isTH ? "รายการ .bimsync" : ".bimsync Issues"}</span>
                      <span className={`text-[10px] font-bold ${building.setupState?.bimsyncSkipped ? "text-bim-warn" : "text-bim-success"}`}>
                        {building.setupState?.bimsyncSkipped ? "⚠ Skipped" : "✓ Synced"}
                      </span>
                    </div>
                    <div className="mt-1 font-semibold">
                      {building.setupState?.bimsyncSkipped
                        ? isTH
                          ? "0 Issues (ดูโมเดล 3D ก่อน)"
                          : "0 Issues (3D model first)"
                        : `${building.issues.length} Issues`}
                    </div>
                    <div className="text-[10.5px] text-bim-ink2">
                      {isTH ? "Filter เริ่มต้น: ทุกชั้น (__all__)" : "Default Filter: All Levels"}
                    </div>
                  </div>
                </div>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs">
                <button
                  type="button"
                  onClick={() => handleStepTabClick(3)}
                  className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft"
                >
                  ← {isTH ? "ย้อนกลับ Step 3" : "Back to Step 3"}
                </button>
                <button
                  type="button"
                  onClick={onLaunchWorkspace}
                  className="h-8 rounded-md bg-bim-success px-4 text-xs font-bold text-white hover:brightness-95"
                >
                  🚀 {isTH ? "ปลดล็อก & เปิดหน้า 3D BIM" : "Unlock & Open 3D BIM"}
                </button>
              </div>
            </>
          )}
        </div>

        {/* RIGHT GUARDRAIL SIDEBAR */}
        <aside className="space-y-3">
          <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
              <span className="text-xs font-bold text-bim-ink">
                🛡 {isTH ? "สถานะ Gate (4 ขั้น)" : "Gate Guardrail (4 Steps)"}
              </span>
              <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
                Step {currentStep} / 4
              </span>
            </div>
            <div className="space-y-1.5 p-2.5 text-[11px]">
              {STEPS_META.map((st) => {
                const pass =
                  st.id === 1
                    ? gates.step1Pass
                    : st.id === 2
                      ? gates.step2Pass
                      : st.id === 3
                        ? gates.step3Pass
                        : gates.step4Pass;
                const isCur = st.id === currentStep;
                return (
                  <div
                    key={st.id}
                    className={`flex items-center justify-between rounded border px-2.5 py-1.5 ${
                      pass
                        ? "border-bim-success/30 bg-bim-successSoft"
                        : isCur
                          ? "border-bim-brand/35 bg-bim-brandSoft"
                          : "border-bim-line bg-bim-surfaceAlt"
                    }`}
                  >
                    <span className="font-semibold text-bim-ink">{isTH ? st.th : st.en}</span>
                    <span
                      className={`rounded-full px-2 py-0.5 text-[9.5px] font-bold ${
                        pass
                          ? "bg-white text-bim-success"
                          : isCur
                            ? "bg-white text-bim-brandDark"
                            : "bg-bim-neutralSoft text-bim-ink3"
                      }`}
                    >
                      {pass ? "✓ ผ่าน" : isCur ? "● ทำอยู่" : "🔒 ล็อก"}
                    </span>
                  </div>
                );
              })}
            </div>
          </div>

          <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
              <span className="text-xs font-bold text-bim-ink">📜 Validation Audit Log</span>
              {logs.length > 0 && (
                <button
                  type="button"
                  onClick={() => setLogs([])}
                  className="text-[10.5px] font-semibold text-bim-ink3 hover:text-bim-ink"
                >
                  {isTH ? "ล้าง" : "Clear"}
                </button>
              )}
            </div>
            <div className="max-h-56 space-y-1.5 overflow-y-auto p-2.5 text-[10.5px]">
              {logs.length === 0 ? (
                <div className="py-4 text-center text-bim-ink3">
                  {isTH ? "ระบบจะบันทึกผลการตรวจทุก Gate ที่นี่" : "Validation events appear here."}
                </div>
              ) : (
                logs.map((l, i) => (
                  <div key={i} className="rounded border border-bim-line bg-bim-rowAlt px-2 py-1.5 text-bim-ink2">
                    {l.kind === "PASS" ? "🟢" : l.kind === "BLOCK" ? "🔴" : l.kind === "WARN" ? "🟡" : "🔵"}{" "}
                    <strong className="text-bim-ink">[{l.time}]</strong> {l.msg}
                  </div>
                ))
              )}
            </div>
          </div>
        </aside>
      </div>
    </div>
  );
}
