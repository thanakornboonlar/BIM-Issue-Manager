"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useState } from "react";
import {
  AlertTriangle,
  Box,
  Check,
  CheckCircle2,
  CloudUpload,
  Loader2,
  Lock,
  RefreshCw,
  Rocket,
  Settings,
  Trash2, Building2, CircleX, Compass, Globe, MapPin, Package, Pencil, ScrollText, ShieldCheck, X, Zap, Clock,
} from "lucide-react";
import { parseBimsyncArchive, type ParsedBimsyncPackage } from "@/lib/bimsync-parser";
import { WizardStepper } from "./ui/WizardStepper";
import { analyzeAndCacheIfcFile, type IfcPreflightResult } from "@/lib/ifc-preflight";
import {
  formatUploadMb,
  formatUploadProgressLabel,
  type CloudUploadProgress,
  type IfcUploadProgressInfo,
} from "@/lib/r2-client-upload";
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
  onApplyIfcPreflight: (
    res: IfcPreflightResult,
    floorSourceMode: "auto_ifc" | "manual",
    sourceFile?: File,
    onProgress?: (p: CloudUploadProgress) => void
  ) => Promise<void> | void;
  onRemoveIfcModels: () => Promise<boolean> | boolean | void;
  onApplyBimsyncImport: (
    parsed: ParsedBimsyncPackage,
    onProgress?: (p: CloudUploadProgress) => void
  ) => Promise<void> | void;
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
  const [ifcUploadProgress, setIfcUploadProgress] = useState<IfcUploadProgressInfo | null>(null);
  const [ifcError, setIfcError] = useState("");
  const [ifcSuccessMsg, setIfcSuccessMsg] = useState("");
  const [lastAnchorText, setLastAnchorText] = useState("");

  const [bimsyncBusy, setBimsyncBusy] = useState(false);
  const [bimsyncUploadProgress, setBimsyncUploadProgress] = useState<IfcUploadProgressInfo | null>(null);
  const [bimsyncError, setBimsyncError] = useState("");
  const [bimsyncSuccessMsg, setBimsyncSuccessMsg] = useState("");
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
    setIfcSuccessMsg("");
    setIfcUploadProgress(null);
    setBimsyncError("");
    setBimsyncSuccessMsg("");
    setBimsyncUploadProgress(null);
  }, [building.id]);

  useEffect(() => {
    if (!ifcBusy && !bimsyncBusy) return;
    const handleBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", handleBeforeUnload);
    return () => {
      window.removeEventListener("beforeunload", handleBeforeUnload);
    };
  }, [ifcBusy, bimsyncBusy]);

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
    if (ifcBusy || bimsyncBusy) {
      triggerToast(
        isTH
          ? bimsyncBusy
            ? "กรุณารอให้อัปโหลดไฟล์ .bimsync ขึ้น Cloud เสร็จก่อนเปลี่ยนขั้น"
            : "กรุณารอให้อัปโหลดไฟล์ .ifc เสร็จก่อนเปลี่ยนขั้น"
          : bimsyncBusy
            ? "Please wait for the .bimsync Cloud upload to finish before switching steps."
            : "Please wait for the .ifc upload to finish before switching steps."
      );
      return;
    }
    if (targetStep > gates.maxUnlockedStep) {
      const blocking = STEPS_META[gates.maxUnlockedStep - 1];
      const msg = isTH
        ? `ข้ามขั้นไม่ได้: กรุณาทำให้ "${blocking.th}" ผ่านเงื่อนไขก่อนเพื่อป้องกัน Error`
        : `Step locked: Please complete "${blocking.en}" first to prevent downstream errors.`;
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
    if (files.length === 0 || isReadOnly || ifcBusy) return;

    setIfcBusy(true);
    setIfcError("");
    setIfcSuccessMsg("");
    let runningCount = building.federatedModels.filter((m) => m.sourceKind !== "demo").length;
    const uploadedSummary: { name: string; sizeBytes: number }[] = [];

    try {
      for (let idx = 0; idx < files.length; idx++) {
        const file = files[idx];
        setIfcUploadProgress({
          stage: "preflight",
          fileName: file.name,
          fileIndex: idx + 1,
          fileCount: files.length,
          loadedBytes: 0,
          totalBytes: file.size,
          percent: 0,
        });

        const res = await analyzeAndCacheIfcFile(file, runningCount);
        if (res.meshCount === 0) {
          const errMsg = isTH
            ? `ไม่พบเรขาคณิต 3D (0 Meshes) ในไฟล์ ${file.name} — ระบบล็อกไม่ให้ไปขั้นที่ 3 จนกว่าจะอัปโหลดไฟล์ที่สมบูรณ์`
            : `No 3D mesh geometry found (0 meshes) in ${file.name}. Export visible 3D elements before proceeding.`;
          setIfcError(errMsg);
          appendLog("BLOCK", errMsg);
          continue;
        }

        await onApplyIfcPreflight(res, floorSourceMode, file, (p) => {
          setIfcUploadProgress({
            stage: p.stage,
            fileName: file.name,
            fileIndex: idx + 1,
            fileCount: files.length,
            loadedBytes: p.loadedBytes,
            totalBytes: p.totalBytes,
            percent: p.percent,
          });
        });

        uploadedSummary.push({ name: file.name, sizeBytes: file.size });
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
              ? `อัปโหลด ${file.name} ขึ้น Cloud R2 สำเร็จ (${res.meshCount.toLocaleString()} Meshes) แต่ไม่พบ IfcGrid`
              : `Uploaded ${file.name} to Cloud R2 (${res.meshCount.toLocaleString()} meshes), 0 IfcGrid lines found.`
          );
        } else {
          appendLog(
            "PASS",
            isTH
              ? `อัปโหลด & Pre-Flight IFC ผ่าน (Cloud R2): ${file.name} (${res.meshCount.toLocaleString()} Meshes, ${res.storeys.length} Storeys, ${res.gridAxes.length} Grid Axes)`
              : `Uploaded & IFC Pre-Flight passed (Cloud R2): ${file.name} (${res.meshCount.toLocaleString()} meshes, ${res.storeys.length} storeys, ${res.gridAxes.length} grids)`
          );
        }
      }

      if (uploadedSummary.length > 0) {
        const totalBytes = uploadedSummary.reduce((sum, item) => sum + item.sizeBytes, 0);
        const successText =
          uploadedSummary.length === 1
            ? isTH
              ? `อัปโหลด ${uploadedSummary[0].name} ขึ้น Cloud R2 สำเร็จ (${formatUploadMb(uploadedSummary[0].sizeBytes)})`
              : `Uploaded ${uploadedSummary[0].name} to Cloud R2 (${formatUploadMb(uploadedSummary[0].sizeBytes)})`
            : isTH
              ? `อัปโหลด ${uploadedSummary.length} ไฟล์ขึ้น Cloud R2 สำเร็จ (รวม ${formatUploadMb(totalBytes)})`
              : `Uploaded ${uploadedSummary.length} files to Cloud R2 (total ${formatUploadMb(totalBytes)})`;
        setIfcSuccessMsg(successText);
        triggerToast(successText);
      }
    } catch (err) {
      const msg = err instanceof Error ? err.message : "Failed to inspect or upload IFC file.";
      setIfcError(msg);
      appendLog("BLOCK", msg);
      triggerToast(msg);
    } finally {
      setIfcBusy(false);
      setIfcUploadProgress(null);
    }
  };

  const handleBimsyncUpload = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file || isReadOnly || bimsyncBusy) return;

    setBimsyncBusy(true);
    setBimsyncError("");
    setBimsyncSuccessMsg("");
    setLastPkgFileName(file.name);
    setBimsyncUploadProgress({
      stage: "preflight",
      fileName: file.name,
      fileIndex: 1,
      fileCount: 1,
      loadedBytes: 0,
      totalBytes: file.size,
      percent: 0,
    });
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

      await onApplyBimsyncImport(parsed, (p) => {
        setBimsyncUploadProgress({
          stage: p.stage,
          fileName: file.name,
          fileIndex: 1,
          fileCount: 1,
          loadedBytes: p.loadedBytes,
          totalBytes: p.totalBytes,
          percent: p.percent,
        });
      });

      const okMsg = isTH
        ? `อัปโหลด ${file.name} (${report.issueCount} Issues · ${formatUploadMb(file.size)}) ขึ้น Cloud R2 สำเร็จ`
        : `Uploaded ${file.name} (${report.issueCount} issues · ${formatUploadMb(file.size)}) to Cloud R2`;
      setBimsyncSuccessMsg(okMsg);
      triggerToast(okMsg);
      appendLog(
        "PASS",
        isTH
          ? `Pre-Flight & อัปโหลด .bimsync ขึ้น Cloud R2 สำเร็จ: ${report.issueCount} Issues (ตรงกรอบอาคาร ${report.matchPct}%, Filter เริ่มต้น = ทุกชั้น)`
          : `.bimsync Pre-Flight & Cloud R2 upload passed: ${report.issueCount} issues (${report.matchPct}% bounds match, Filter = All)`
      );
    } catch (err) {
      const msg =
        err instanceof Error ? err.message : "Failed to inspect or upload .bimsync archive.";
      setBimsyncError(msg);
      appendLog("BLOCK", msg);
      triggerToast(msg);
    } finally {
      setBimsyncBusy(false);
      setBimsyncUploadProgress(null);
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
              <Compass size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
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
              {gates.isWorkspaceUnlocked ? <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <Lock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{" "}
              {gates.isWorkspaceUnlocked
                ? isTH
                  ? "ปลดล็อก Workspace แล้ว"
                  : "Workspace Unlocked"
                : isTH
                  ? `บังคับทีละขั้น (${gates.maxUnlockedStep}/4)`
                  : `Strict Sequential (${gates.maxUnlockedStep}/4)`}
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

      {/* 4-STEP MUI COLORLIB HORIZONTAL STEPPER (BIM OCEAN) */}
      <WizardStepper
        lang={lang}
        steps={STEPS_META.map((st) => {
          const passMap: Record<number, boolean> = {
            1: gates.step1Pass,
            2: gates.step2Pass,
            3: gates.step3Pass,
            4: gates.step4Pass,
          };
          const isActive = st.id === currentStep;
          const isLocked = st.id > gates.maxUnlockedStep;
          const isDone = st.id <= gates.maxUnlockedStep && passMap[st.id] && !isActive;

          const iconMap = {
            1: <Settings className="h-[19px] w-[19px]" strokeWidth={2} />,
            2: <Box className="h-[19px] w-[19px]" strokeWidth={2} />,
            3: <RefreshCw className="h-[19px] w-[19px]" strokeWidth={2} />,
            4: <Rocket className="h-[19px] w-[19px]" strokeWidth={2} />,
          };

          return {
            id: st.id,
            title: isTH ? st.th : st.en,
            subtitle: isLocked
              ? isTH
                ? "ล็อก: ทำขั้นก่อนหน้าก่อน"
                : "Locked: finish prior step"
              : isDone
                ? isTH
                  ? "ผ่านแล้ว (คลิกดู/แก้ได้)"
                  : "Passed (click to view)"
                : isTH
                  ? st.subTh
                  : st.subEn,
            icon: iconMap[st.id],
            state: isActive ? "active" : isDone ? "done" : isLocked ? "locked" : "upcoming",
          };
        })}
        onSelectStep={(id) => handleStepTabClick(id as 1 | 2 | 3 | 4)}
      />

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
                  <Building2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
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
                    <RichTooltip layout="contents" title={isTH ? "พิกัดร่วม" : "Shared coordinates"}
                      description={isTH ? "ใช้ระบบพิกัดร่วมของอาคาร" : "Use the shared coordinate system for the building."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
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
                          <span><Globe size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Shared Coordinates ({isTH ? "แนะนำ" : "Recommended"})</span>
                          {coordMode === "Shared" && (
                            <span className="rounded-full bg-bim-brand px-2 py-0.5 text-[9.5px] text-white">
                              <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                            </span>
                          )}
                        </div>
                        <p className="mt-1 text-[11px] text-bim-ink2">
                          {isTH
                            ? "ใช้พิกัดโครงการร่วมกันระหว่าง AR / ST / MEP และ Navisworks (Auto-Rebase Float64)"
                            : "Standard shared survey coordinates across Revit & Navisworks."}
                        </p>
                      </button>
                    </RichTooltip>

                    <RichTooltip layout="contents" title={isTH ? "จุดกำเนิดภายในโครงการ" : "Project internal origin"}
                      description={isTH ? "ใช้จุดกำเนิดภายในโครงการ" : "Use the project’s internal origin."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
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
                          <span><MapPin size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Project Internal Origin</span>
                          {coordMode === "ProjectInternal" && (
                            <span className="rounded-full bg-bim-brand px-2 py-0.5 text-[9.5px] text-white">
                              <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                            </span>
                          )}
                        </div>
                        <p className="mt-1 text-[11px] text-bim-ink2">
                          {isTH
                            ? "ใช้สำหรับไฟล์ที่ Export จากจุด Origin ภายในของ Revit โดยตรง"
                            : "Use when both IFC and .bimsync use Revit Project Internal origin."}
                        </p>
                      </button>
                    </RichTooltip>
                  </div>
                </div>

                <div>
                  <span className="mb-1.5 block text-[11px] font-bold text-bim-ink2">
                    {isTH ? "ที่มาของระดับชั้น (Floor Levels)" : "Floor Level Source"}
                  </span>
                  <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
                    <RichTooltip layout="contents" title={isTH ? "อ่านชั้นจาก IFC" : "Read floors from IFC"}
                      description={isTH ? "ใช้รายการชั้นที่กำหนดไว้ในโมเดล IFC ที่อัปโหลด" : "Use the storeys defined by the uploaded IFC model."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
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
                          <Zap size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ดึงจาก .ifc อัตโนมัติ (แนะนำ)" : "Auto-sync from IfcBuildingStorey"}
                        </div>
                        <p className="mt-1 text-[11px] text-bim-ink2">
                          {isTH
                            ? "ใช้ชื่อชั้นและระดับความสูงจริงจาก IfcBuildingStorey ใน Step 2"
                            : "Populate real floor names & elevations from IFC in Step 2."}
                        </p>
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "ใช้ชั้นที่กำหนดเอง" : "Keep manual floors"}
                      description={isTH ? "คงรายการชั้นที่กรอกไว้สำหรับอาคาร" : "Keep the floor list entered for the building."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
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
                          <Pencil size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "คงรายชื่อชั้นที่กำหนดไว้" : "Keep manual building floors"}
                        </div>
                        <p className="mt-1 text-[11px] text-bim-ink2">
                          {isTH
                            ? `ใช้รายการชั้นเดิมของอาคาร (${building.floors.length} ชั้น)`
                            : `Keep configured floor list (${building.floors.length} floors).`}
                        </p>
                      </button>
                    </RichTooltip>
                  </div>
                </div>
              </div>

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-2.5 text-xs">
                <span className={step1InputValid ? "font-semibold text-bim-success" : "font-semibold text-bim-danger"}>
                  {step1InputValid ? <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <AlertTriangle size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{" "}
                  {step1InputValid
                    ? isTH
                      ? "ข้อมูลอาคารครบถ้วน พร้อมไป Step 2"
                      : "Ready for Step 2"
                    : isTH
                      ? "กรุณากรอกรหัสและชื่ออาคารให้ครบ"
                      : "Enter building code and name"}
                </span>
                <RichTooltip layout="contents" title={isTH ? "ยืนยันข้อมูลอาคาร" : "Confirm building details"}
                  description={isTH ? "บันทึกข้อมูลอาคารแล้วไปตั้งค่า IFC" : "Save the building details and continue to IFC setup."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={!step1InputValid || isReadOnly}
                    onClick={handleConfirmStep1}
                    className="h-8 rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:opacity-45"
                  >
                    {isTH ? "ยืนยัน & ไปขั้นที่ 2 (.ifc) →" : "Confirm & Step 2 (.ifc) →"}
                  </button>
                </RichTooltip>
              </div>
            </>
          )}

          {/* STEP 2: IFC PRE-FLIGHT */}
          {currentStep === 2 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  <Box size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {isTH
                    ? "ขั้นที่ 2: นำเข้าโมเดล 3D (.ifc) & ตรวจ Pre-Flight Check"
                    : "Step 2: Import 3D .ifc & Pre-Flight Check"}
                </span>
                <span
                  className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                    ifcBusy
                      ? "bg-bim-brandSoft text-bim-brandDark"
                      : gates.step2Pass
                        ? "bg-bim-successSoft text-bim-success"
                        : ifcError
                          ? "bg-bim-dangerSoft text-bim-danger"
                          : "bg-bim-warnSoft text-bim-warn"
                  }`}
                >
                  {!ifcBusy && (gates.step2Pass ? <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : ifcError ? <CircleX size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <Clock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />)}
                  {ifcBusy ? (
                    <>
                      <Loader2 className="h-3 w-3 animate-spin" strokeWidth={2.2} />
                      <span>
                        {isTH ? "กำลังอัปโหลดขึ้น Cloud R2..." : "Uploading to Cloud R2..."}
                      </span>
                    </>
                  ) : gates.step2Pass ? (
                    "IFC Pre-Flight Passed"
                  ) : ifcError ? (
                    "Blocked (IFC Error)"
                  ) : isTH ? (
                    "รออัปโหลดไฟล์ .ifc"
                  ) : (
                    "Awaiting .ifc"
                  )}
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border-2 border-dashed border-bim-brand bg-bim-brandSoft p-4">
                  <div className="min-w-0 flex-1">
                    <div className="font-bold text-bim-brandDark">
                      <Package size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                      {isTH
                        ? "เลือกไฟล์ .ifc หรือ .bimfrag (เลือกหลายไฟล์พร้อมกันได้ เช่น AR.ifc, ST.ifc, MEP.ifc)"
                        : "Select .ifc or .bimfrag files (multi-select supported)"}
                    </div>
                    <div className="mt-0.5 text-[11px] text-bim-ink2">
                      {isTH
                        ? "ระบบจะตรวจ Mesh Count, หน่วย, IfcBuildingStorey, IfcGrid, Auto-Rebase Shared Coordinates และอัปโหลดขึ้น Cloud R2 + แคช 3D อัตโนมัติ"
                        : "Validates meshes, units, storeys, grids, Float64 bounds, and uploads to Cloud R2 with 3D read-only cache."}
                    </div>
                  </div>
                  <div className="flex items-center gap-2">
                    {realIfcModels.length > 0 && !isReadOnly && (
                      <RichTooltip layout="contents" title={isTH ? "ล้างรายการ IFC" : "Clear IFC list"}
                        description={isTH ? "ล้างรายการโมเดลก่อนอัปโหลด IFC ใหม่" : "Clear the model list before uploading IFC files again."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          disabled={ifcBusy}
                          onClick={async () => {
                            setIfcBusy(true);
                            try {
                              const removed = await onRemoveIfcModels();
                              if (removed === false) {
                                const msg = isTH
                                  ? "ลบโมเดลบน Cloud ไม่สำเร็จ ระบบคงข้อมูลโมเดลและกริดเดิมไว้"
                                  : "Failed to delete IFC models on Cloud. Existing models and grid metadata were kept.";
                                setIfcError(msg);
                                appendLog("BLOCK", msg);
                                return;
                              }
                              setLastAnchorText("");
                              setIfcSuccessMsg("");
                              setIfcError("");
                              appendLog("WARN", isTH ? "ล้างรายการ .ifc เพื่ออัปโหลดใหม่" : "Cleared IFC models for re-upload");
                            } finally {
                              setIfcBusy(false);
                            }
                          }}
                          className="inline-flex h-8 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink2 hover:border-bim-danger hover:text-bim-danger disabled:cursor-not-allowed disabled:opacity-45"
                        >
                          <Trash2 className="h-3.5 w-3.5" strokeWidth={2} />
                          <span>{isTH ? "ล้างไฟล์เดิม" : "Clear"}</span>
                        </button>
                      </RichTooltip>
                    )}
                    <label
                      className={`inline-flex h-8 items-center gap-1.5 rounded-md bg-bim-brand px-3.5 text-xs font-bold text-white transition-colors ${
                        isReadOnly || ifcBusy
                          ? "cursor-not-allowed opacity-75"
                          : "cursor-pointer hover:bg-bim-brandDark"
                      }`}
                    >
                      {ifcBusy ? (
                        <>
                          <Loader2 className="h-3.5 w-3.5 animate-spin" strokeWidth={2.2} />
                          <span className="tabular-nums">
                            {ifcUploadProgress?.stage === "uploading"
                              ? isTH
                                ? `กำลังอัปโหลด ${ifcUploadProgress.percent}%...`
                                : `Uploading ${ifcUploadProgress.percent}%...`
                              : ifcUploadProgress?.stage === "saving"
                                ? isTH
                                  ? "กำลังบันทึก Supabase..."
                                  : "Saving metadata..."
                                : isTH
                                  ? "กำลังตรวจ .ifc..."
                                  : "Analyzing .ifc..."}
                          </span>
                        </>
                      ) : (
                        <>
                          <CloudUpload className="h-3.5 w-3.5" strokeWidth={2} />
                          <span>{isTH ? "เลือกไฟล์ .ifc" : "Choose .ifc"}</span>
                        </>
                      )}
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

                {ifcBusy && ifcUploadProgress && (
                  <div
                    role="status"
                    aria-live="polite"
                    className="space-y-2.5 rounded-lg border border-bim-brand/40 bg-bim-brandSoft/50 p-3.5"
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="flex min-w-0 items-center gap-2">
                        <Loader2 className="h-4 w-4 shrink-0 animate-spin text-bim-brand" strokeWidth={2.2} />
                        <span className="truncate font-mono text-xs font-bold text-bim-ink">
                          {ifcUploadProgress.fileName}
                        </span>
                        {ifcUploadProgress.fileCount > 1 && (
                          <span className="shrink-0 rounded-full border border-bim-brand/30 bg-white px-2 py-0.5 text-[10px] font-bold tabular-nums text-bim-brandDark">
                            {isTH
                              ? `ไฟล์ที่ ${ifcUploadProgress.fileIndex} / ${ifcUploadProgress.fileCount}`
                              : `File ${ifcUploadProgress.fileIndex} / ${ifcUploadProgress.fileCount}`}
                          </span>
                        )}
                      </div>
                      <span className="font-mono text-xs font-bold tabular-nums text-bim-brandDark">
                        {ifcUploadProgress.stage === "uploading"
                          ? `${ifcUploadProgress.percent}% · ${formatUploadProgressLabel(
                              ifcUploadProgress.loadedBytes,
                              ifcUploadProgress.totalBytes
                            )}`
                          : formatUploadMb(ifcUploadProgress.totalBytes)}
                      </span>
                    </div>

                    <div className="text-[11px] font-semibold text-bim-brandDark">
                      {ifcUploadProgress.stage === "preflight"
                        ? isTH
                          ? "ขั้น 1/3: กำลังตรวจ Pre-Flight & เรขาคณิต 3D (web-ifc)..."
                          : "Step 1/3: Running 3D geometry Pre-Flight (web-ifc)..."
                        : ifcUploadProgress.stage === "presign"
                          ? isTH
                            ? "ขั้น 2/3: กำลังเตรียมลิงก์อัปโหลด Cloudflare R2..."
                            : "Step 2/3: Preparing Cloudflare R2 upload link..."
                          : ifcUploadProgress.stage === "uploading"
                            ? isTH
                              ? `ขั้น 2/3: กำลังอัปโหลดขึ้น Cloudflare R2 — ${ifcUploadProgress.percent}% (${formatUploadProgressLabel(
                                  ifcUploadProgress.loadedBytes,
                                  ifcUploadProgress.totalBytes
                                )})`
                              : `Step 2/3: Uploading to Cloudflare R2 — ${ifcUploadProgress.percent}% (${formatUploadProgressLabel(
                                  ifcUploadProgress.loadedBytes,
                                  ifcUploadProgress.totalBytes
                                )})`
                            : isTH
                              ? "ขั้น 3/3: กำลังบันทึกข้อมูลลง Supabase..."
                              : "Step 3/3: Saving model metadata to Supabase..."}
                    </div>

                    <div className="h-2 w-full overflow-hidden rounded-full border border-bim-brand/20 bg-white/90">
                      <div
                        className={`h-full rounded-full bg-bim-brand transition-all duration-150 ${
                          ifcUploadProgress.stage === "uploading" ? "" : "animate-pulse"
                        }`}
                        style={{
                          width: `${
                            ifcUploadProgress.stage === "preflight"
                              ? 15
                              : ifcUploadProgress.stage === "presign"
                                ? 22
                                : ifcUploadProgress.stage === "uploading"
                                  ? Math.max(4, ifcUploadProgress.percent)
                                  : 100
                          }%`,
                        }}
                      />
                    </div>

                    <div className="grid grid-cols-1 gap-1.5 sm:grid-cols-3">
                      {(
                        [
                          {
                            id: 1,
                            label: isTH ? "1. ตรวจ Pre-Flight" : "1. 3D Pre-Flight",
                            done: ifcUploadProgress.stage !== "preflight",
                            active: ifcUploadProgress.stage === "preflight",
                          },
                          {
                            id: 2,
                            label: isTH ? "2. อัปโหลด Cloud R2" : "2. Upload Cloud R2",
                            done: ifcUploadProgress.stage === "saving",
                            active:
                              ifcUploadProgress.stage === "presign" ||
                              ifcUploadProgress.stage === "uploading",
                          },
                          {
                            id: 3,
                            label: isTH ? "3. บันทึก Supabase" : "3. Save Supabase",
                            done: false,
                            active: ifcUploadProgress.stage === "saving",
                          },
                        ] as const
                      ).map((stepItem) => (
                        <div
                          key={stepItem.id}
                          className={`flex items-center gap-1.5 rounded-md border px-2.5 py-1 text-[10.5px] font-semibold ${
                            stepItem.done
                              ? "border-bim-success/30 bg-bim-successSoft text-bim-success"
                              : stepItem.active
                                ? "border-bim-brand bg-white text-bim-brandDark shadow-xs"
                                : "border-bim-line bg-white/60 text-bim-ink3"
                          }`}
                        >
                          {stepItem.done ? (
                            <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={2.5} />
                          ) : stepItem.active ? (
                            <Loader2 className="h-3 w-3 shrink-0 animate-spin" strokeWidth={2.2} />
                          ) : (
                            <span className="font-mono text-[10px]">{stepItem.id}</span>
                          )}
                          <span className="truncate">{stepItem.label}</span>
                        </div>
                      ))}
                    </div>

                    <div className="flex items-center gap-1.5 rounded border border-bim-warn/30 bg-bim-warnSoft/80 px-2.5 py-1.5 text-[11px] font-semibold text-bim-warn">
                      <AlertTriangle className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                      <span>
                        {isTH
                          ? "กรุณาอย่าปิดหรือรีเฟรชหน้านี้จนกว่าการอัปโหลดจะเสร็จสมบูรณ์"
                          : "Please do not close or refresh this tab until the upload completes."}
                      </span>
                    </div>
                  </div>
                )}

                {ifcSuccessMsg && !ifcBusy && !ifcError && (
                  <div
                    role="status"
                    className="flex items-center justify-between gap-2 rounded-md border border-bim-success/40 bg-bim-successSoft px-3 py-2 text-xs font-semibold text-bim-success"
                  >
                    <div className="flex items-center gap-2">
                      <CheckCircle2 className="h-4 w-4 shrink-0" strokeWidth={2.2} />
                      <span>{ifcSuccessMsg}</span>
                    </div>
                    <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
                      description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setIfcSuccessMsg("")}
                        aria-label={isTH ? "ปิดข้อความ" : "Dismiss"}
                        className="cursor-pointer rounded px-1.5 text-xs font-bold hover:bg-white/60"
                      >
                        <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                      </button>
                    </RichTooltip>
                  </div>
                )}

                {ifcError && (
                  <div className="rounded-md border border-bim-danger/40 bg-bim-dangerSoft p-3 text-xs text-bim-danger">
                    <div className="font-bold"><CircleX size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {ifcError}</div>
                    <ul className="mt-1 list-disc pl-5 text-[11px]">
                      <li>{isTH ? "ใน Revit กด VG แล้วตรวจว่าเปิด Model Categories ที่ต้องการไว้ใน 3D View" : "In Revit press VG and ensure 3D Model Categories are visible."}</li>
                      <li>{isTH ? "ใช้ IFC4 Reference View และเปิด Split Walls/Ducts by Level" : "Export with IFC4 Reference View."}</li>
                    </ul>
                  </div>
                )}

                {realIfcModels.length > 0 && (building.ifcGridAxes?.length ?? 0) === 0 && !ifcError && (
                  <div className="rounded-md border border-bim-warn/40 bg-bim-warnSoft p-2.5 text-[11px] text-bim-warn">
                    <strong><AlertTriangle size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "พบ 0 Grid Line (IfcGrid):" : "0 IfcGrid Axes found:"}</strong>{" "}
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
                          <td className="px-3 py-2 font-bold">{isTH ? "โมเดล 3D บน Cloud" : "Cloud 3D Models"}</td>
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
                              <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Cloud R2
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
                              <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success"><Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Pass</span>
                            ) : (
                              <span className="rounded-full bg-bim-dangerSoft px-2 py-0.5 text-[10px] font-bold text-bim-danger"><X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> 0 Meshes</span>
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
                            <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success"><Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Ready</span>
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
                              <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success"><Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Grid Ready</span>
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
                <RichTooltip layout="contents" title={isTH ? "กลับไปตั้งค่าอาคาร" : "Back to building setup"}
                  description={isTH ? "ย้อนกลับไปตรวจการตั้งค่าอาคารและพิกัด" : "Review the building and coordinate settings."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={ifcBusy}
                    onClick={() => handleStepTabClick(1)}
                    className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft disabled:cursor-not-allowed disabled:opacity-45"
                  >
                    ← {isTH ? "ย้อนกลับ Step 1" : "Back to Step 1"}
                  </button>
                </RichTooltip>
                <div className="flex items-center gap-2">
                  <span
                    className={
                      ifcBusy
                        ? "inline-flex items-center gap-1 font-semibold text-bim-brandDark"
                        : gates.step2Pass
                          ? "font-semibold text-bim-success"
                          : "inline-flex items-center gap-1 text-bim-ink3"
                    }
                  >
                    {ifcBusy ? (
                      <>
                        <Lock className="h-3.5 w-3.5" strokeWidth={2} />
                        <span>
                          {isTH
                            ? "กำลังอัปโหลดโมเดลขึ้น Cloud R2 กรุณารอสักครู่..."
                            : "Uploading model to Cloud R2, please wait..."}
                        </span>
                      </>
                    ) : gates.step2Pass ? (
                      isTH ? (
                        "พร้อมซิงก์ .bimsync ในขั้นถัดไป"
                      ) : (
                        "Ready for .bimsync sync"
                      )
                    ) : isTH ? (
                      "ต้องโหลด .ifc สำเร็จก่อน"
                    ) : (
                      "Valid IFC required"
                    )}
                  </span>
                  <RichTooltip layout="contents" title={isTH ? "ไปขั้นตอน .bimsync" : "Continue to .bimsync"}
                    description={isTH ? "ไปยังขั้นตอน .bimsync เมื่อ IFC ผ่านการตรวจ" : "Continue to .bimsync after IFC validation passes."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      disabled={!gates.step2Pass || ifcBusy}
                      onClick={() => setCurrentStep(3)}
                      className="h-8 cursor-pointer rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-45"
                    >
                      {isTH ? "ยืนยันโมเดล 3D & ไปขั้นที่ 3 →" : "Confirm 3D & Step 3 →"}
                    </button>
                  </RichTooltip>
                </div>
              </div>
            </>
          )}

          {/* STEP 3: SYNC .BIMSYNC (STRICT 3A) */}
          {currentStep === 3 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  <Package size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {isTH
                    ? "ขั้นที่ 3: Sync แพ็กเกจ .bimsync & ตรวจสอบพิกัดแบบ Strict (3A)"
                    : "Step 3: Sync .bimsync & Strict 3A Coordinate Verification"}
                </span>
                <span
                  className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-[10px] font-bold ${
                    bimsyncBusy
                      ? "bg-bim-brandSoft text-bim-brandDark"
                      : bimsyncError
                        ? "bg-bim-dangerSoft text-bim-danger"
                        : gates.step3Pass
                          ? "bg-bim-successSoft text-bim-success"
                          : preflightReport && !preflightReport.ok
                            ? "bg-bim-dangerSoft text-bim-danger"
                            : "bg-bim-warnSoft text-bim-warn"
                  }`}
                >
                  {!bimsyncBusy && (bimsyncError ? <CircleX size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : building.setupState?.bimsyncSkipped ? <AlertTriangle size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : gates.step3Pass ? <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : preflightReport && !preflightReport.ok ? <CircleX size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <Clock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />)}
                  {bimsyncBusy ? (
                    <>
                      <Loader2 className="h-3 w-3 animate-spin" strokeWidth={2.2} />
                      <span>
                        {isTH ? "กำลังอัปโหลด .bimsync ขึ้น Cloud R2..." : "Uploading .bimsync to Cloud R2..."}
                      </span>
                    </>
                  ) : bimsyncError ? (
                    isTH ? "อัปโหลด Cloud ไม่สำเร็จ" : "Cloud Upload Failed"
                  ) : building.setupState?.bimsyncSkipped ? (
                    isTH ? (
                      "ข้ามชั่วคราว (Manual)"
                    ) : (
                      "Skipped Intentionally"
                    )
                  ) : gates.step3Pass ? (
                    `${building.issues.length} Issues · Cloud R2`
                  ) : preflightReport && !preflightReport.ok ? (
                    "Blocked (Strict 3A)"
                  ) : isTH ? (
                    "รอนำเข้า .bimsync"
                  ) : (
                    "Awaiting .bimsync"
                  )}
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border-2 border-dashed border-bim-brand bg-bim-brandSoft p-4">
                  <div className="min-w-0 flex-1">
                    <div className="font-bold text-bim-brandDark">
                      <Package size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "เลือกไฟล์ .bimsync (จาก Navisworks หรือ Revit Add-in)" : "Select .bimsync package"}
                    </div>
                    <div className="mt-0.5 text-[11px] text-bim-ink2">
                      {isTH
                        ? `ตรวจ Strict 3A: โหมดพิกัดต้องตรงกับ "${building.setupState?.coordinateMode ?? coordMode}" และอัปโหลดแพ็กเกจขึ้น Cloud R2 + Supabase อัตโนมัติ`
                        : `Strict 3A: verifies coordinate mode "${building.setupState?.coordinateMode ?? coordMode}" and uploads package to Cloud R2 + Supabase.`}
                    </div>
                  </div>
                  <label
                    className={`inline-flex h-8 items-center gap-1.5 rounded-md bg-bim-brand px-3.5 text-xs font-bold text-white transition-colors ${
                      isReadOnly || bimsyncBusy
                        ? "cursor-not-allowed opacity-75"
                        : "cursor-pointer hover:bg-bim-brandDark"
                    }`}
                  >
                    {bimsyncBusy ? (
                      <>
                        <Loader2 className="h-3.5 w-3.5 animate-spin" strokeWidth={2.2} />
                        <span className="tabular-nums">
                          {bimsyncUploadProgress?.stage === "uploading"
                            ? isTH
                              ? `กำลังอัปโหลด ${bimsyncUploadProgress.percent}%...`
                              : `Uploading ${bimsyncUploadProgress.percent}%...`
                            : bimsyncUploadProgress?.stage === "saving"
                              ? isTH
                                ? "กำลังบันทึก Supabase..."
                                : "Saving metadata..."
                              : isTH
                                ? "กำลังตรวจ .bimsync..."
                                : "Checking .bimsync..."}
                        </span>
                      </>
                    ) : (
                      <>
                        <CloudUpload className="h-3.5 w-3.5" strokeWidth={2} />
                        <span>{isTH ? "เลือกไฟล์ .bimsync" : "Choose .bimsync"}</span>
                      </>
                    )}
                    <input
                      type="file"
                      accept=".bimsync,.zip"
                      disabled={isReadOnly || bimsyncBusy}
                      className="hidden"
                      onChange={handleBimsyncUpload}
                    />
                  </label>
                </div>

                {bimsyncBusy && bimsyncUploadProgress && (
                  <div
                    role="status"
                    aria-live="polite"
                    className="space-y-2.5 rounded-lg border border-bim-brand/40 bg-bim-brandSoft/50 p-3.5"
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="flex min-w-0 items-center gap-2">
                        <Loader2 className="h-4 w-4 shrink-0 animate-spin text-bim-brand" strokeWidth={2.2} />
                        <span className="truncate font-mono text-xs font-bold text-bim-ink">
                          {bimsyncUploadProgress.fileName}
                        </span>
                      </div>
                      <span className="font-mono text-xs font-bold tabular-nums text-bim-brandDark">
                        {bimsyncUploadProgress.stage === "uploading"
                          ? `${bimsyncUploadProgress.percent}% · ${formatUploadProgressLabel(
                              bimsyncUploadProgress.loadedBytes,
                              bimsyncUploadProgress.totalBytes
                            )}`
                          : formatUploadMb(bimsyncUploadProgress.totalBytes)}
                      </span>
                    </div>

                    <div className="text-[11px] font-semibold text-bim-brandDark">
                      {bimsyncUploadProgress.stage === "preflight"
                        ? isTH
                          ? "ขั้น 1/3: กำลังตรวจไฟล์ .bimsync และพิกัด Strict 3A..."
                          : "Step 1/3: Verifying .bimsync package and Strict 3A coordinates..."
                        : bimsyncUploadProgress.stage === "presign"
                          ? isTH
                            ? "ขั้น 2/3: กำลังเตรียมลิงก์อัปโหลด Cloudflare R2..."
                            : "Step 2/3: Preparing Cloudflare R2 upload link..."
                          : bimsyncUploadProgress.stage === "uploading"
                            ? isTH
                              ? `ขั้น 2/3: กำลังอัปโหลดขึ้น Cloudflare R2 — ${bimsyncUploadProgress.percent}% (${formatUploadProgressLabel(
                                  bimsyncUploadProgress.loadedBytes,
                                  bimsyncUploadProgress.totalBytes
                                )})`
                              : `Step 2/3: Uploading to Cloudflare R2 — ${bimsyncUploadProgress.percent}% (${formatUploadProgressLabel(
                                  bimsyncUploadProgress.loadedBytes,
                                  bimsyncUploadProgress.totalBytes
                                )})`
                            : isTH
                              ? "ขั้น 3/3: กำลังบันทึกข้อมูลลง Supabase..."
                              : "Step 3/3: Saving package metadata to Supabase..."}
                    </div>

                    <div className="h-2 w-full overflow-hidden rounded-full border border-bim-brand/20 bg-white/90">
                      <div
                        className={`h-full rounded-full bg-bim-brand transition-all duration-150 ${
                          bimsyncUploadProgress.stage === "uploading" ? "" : "animate-pulse"
                        }`}
                        style={{
                          width: `${
                            bimsyncUploadProgress.stage === "preflight"
                              ? 15
                              : bimsyncUploadProgress.stage === "presign"
                                ? 22
                                : bimsyncUploadProgress.stage === "uploading"
                                  ? Math.max(4, bimsyncUploadProgress.percent)
                                  : 100
                          }%`,
                        }}
                      />
                    </div>

                    <div className="grid grid-cols-1 gap-1.5 sm:grid-cols-3">
                      {(
                        [
                          {
                            id: 1,
                            label: isTH ? "1. ตรวจ Strict 3A" : "1. Strict 3A Check",
                            done: bimsyncUploadProgress.stage !== "preflight",
                            active: bimsyncUploadProgress.stage === "preflight",
                          },
                          {
                            id: 2,
                            label: isTH ? "2. อัปโหลด Cloud R2" : "2. Upload Cloud R2",
                            done: bimsyncUploadProgress.stage === "saving",
                            active:
                              bimsyncUploadProgress.stage === "presign" ||
                              bimsyncUploadProgress.stage === "uploading",
                          },
                          {
                            id: 3,
                            label: isTH ? "3. บันทึก Supabase" : "3. Save Supabase",
                            done: false,
                            active: bimsyncUploadProgress.stage === "saving",
                          },
                        ] as const
                      ).map((stepItem) => (
                        <div
                          key={stepItem.id}
                          className={`flex items-center gap-1.5 rounded-md border px-2.5 py-1 text-[10.5px] font-semibold ${
                            stepItem.done
                              ? "border-bim-success/30 bg-bim-successSoft text-bim-success"
                              : stepItem.active
                                ? "border-bim-brand bg-white text-bim-brandDark shadow-xs"
                                : "border-bim-line bg-white/60 text-bim-ink3"
                          }`}
                        >
                          {stepItem.done ? (
                            <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={2.5} />
                          ) : stepItem.active ? (
                            <Loader2 className="h-3 w-3 shrink-0 animate-spin" strokeWidth={2.2} />
                          ) : (
                            <span className="font-mono text-[10px]">{stepItem.id}</span>
                          )}
                          <span className="truncate">{stepItem.label}</span>
                        </div>
                      ))}
                    </div>

                    <div className="flex items-center gap-1.5 rounded border border-bim-warn/30 bg-bim-warnSoft/80 px-2.5 py-1.5 text-[11px] font-semibold text-bim-warn">
                      <AlertTriangle className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                      <span>
                        {isTH
                          ? "กรุณาอย่าปิดหรือรีเฟรชหน้านี้จนกว่าการอัปโหลดจะเสร็จสมบูรณ์"
                          : "Please do not close or refresh this tab until the upload completes."}
                      </span>
                    </div>
                  </div>
                )}

                {bimsyncError && !bimsyncBusy && (
                  <div
                    role="alert"
                    className="flex items-center justify-between gap-2 rounded-md border border-bim-danger/40 bg-bim-dangerSoft px-3 py-2 text-xs font-semibold text-bim-danger"
                  >
                    <div className="flex items-center gap-2">
                      <AlertTriangle className="h-4 w-4 shrink-0" strokeWidth={2} />
                      <span>{bimsyncError}</span>
                    </div>
                    <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
                      description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setBimsyncError("")}
                        aria-label={isTH ? "ปิดข้อความ" : "Dismiss"}
                        className="cursor-pointer rounded px-1.5 text-xs font-bold hover:bg-white/60"
                      >
                        <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                      </button>
                    </RichTooltip>
                  </div>
                )}

                {bimsyncSuccessMsg && !bimsyncBusy && !bimsyncError && (
                  <div
                    role="status"
                    className="flex items-center justify-between gap-2 rounded-md border border-bim-success/40 bg-bim-successSoft px-3 py-2 text-xs font-semibold text-bim-success"
                  >
                    <div className="flex items-center gap-2">
                      <CheckCircle2 className="h-4 w-4 shrink-0" strokeWidth={2.2} />
                      <span>{bimsyncSuccessMsg}</span>
                    </div>
                    <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
                      description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={() => setBimsyncSuccessMsg("")}
                        aria-label={isTH ? "ปิดข้อความ" : "Dismiss"}
                        className="cursor-pointer rounded px-1.5 text-xs font-bold hover:bg-white/60"
                      >
                        <X size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />
                      </button>
                    </RichTooltip>
                  </div>
                )}

                {preflightReport && !preflightReport.ok && !building.setupState?.bimsyncSkipped && (
                  <div className="rounded-md border border-bim-danger/40 bg-bim-dangerSoft p-3 text-xs text-bim-danger">
                    <div className="font-bold">
                      <CircleX size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Blocked ({preflightReport.blockReason}): {isTH ? preflightReport.errorMessageTh : preflightReport.errorMessageEn}
                    </div>
                    <div className="mt-1.5 flex flex-wrap gap-2">
                      <RichTooltip layout="contents" title={isTH ? "กลับไปตั้งค่าอาคาร" : "Back to building setup"}
                        description={isTH ? "กลับไปที่การตั้งค่าอาคารเพื่อแก้ข้อผิดพลาดที่แจ้ง" : "Return to the building settings to resolve the reported issue."}
                        hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                        <button
                          type="button"
                          onClick={() => handleStepTabClick(1)}
                          className="rounded border border-bim-danger/40 bg-white px-2.5 py-1 text-[11px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                        >
                          ← {isTH ? "กลับไปตรวจสอบ Coordinate Mode ที่ Step 1" : "Check Coordinate Mode in Step 1"}
                        </button>
                      </RichTooltip>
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

                <label className={`flex items-center gap-2 rounded-md border border-bim-line bg-bim-surface px-3 py-2 text-[11.5px] text-bim-ink2 ${isReadOnly || bimsyncBusy ? "cursor-not-allowed opacity-60" : "cursor-pointer hover:border-bim-brand"}`}>
                  <input
                    type="checkbox"
                    disabled={isReadOnly || bimsyncBusy}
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
                <RichTooltip layout="contents" title={isTH ? "กลับไปตั้งค่า IFC" : "Back to IFC setup"}
                  description={isTH ? "ย้อนกลับไปยังขั้นตอนโมเดล IFC" : "Return to the IFC model step."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    disabled={bimsyncBusy}
                    onClick={() => handleStepTabClick(2)}
                    className="h-8 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft disabled:cursor-not-allowed disabled:opacity-45"
                  >
                    ← {isTH ? "ย้อนกลับ Step 2" : "Back to Step 2"}
                  </button>
                </RichTooltip>
                <div className="flex items-center gap-2">
                  <span
                    className={
                      bimsyncBusy
                        ? "inline-flex items-center gap-1 font-semibold text-bim-brandDark"
                        : gates.step3Pass
                          ? "font-semibold text-bim-success"
                          : "text-bim-ink3"
                    }
                  >
                    {bimsyncBusy ? (
                      <>
                        <Lock className="h-3.5 w-3.5" strokeWidth={2} />
                        <span>
                          {isTH
                            ? "กำลังอัปโหลด .bimsync ขึ้น Cloud R2 กรุณารอสักครู่..."
                            : "Uploading .bimsync to Cloud R2, please wait..."}
                        </span>
                      </>
                    ) : gates.step3Pass ? (
                      isTH ? (
                        "พร้อมตรวจสรุปขั้นสุดท้าย"
                      ) : (
                        "Ready for Step 4"
                      )
                    ) : isTH ? (
                      "ต้องผ่าน Pre-Flight .bimsync ก่อน"
                    ) : (
                      "Valid .bimsync or opt-out required"
                    )}
                  </span>
                  <RichTooltip layout="contents" title={isTH ? "ตรวจความพร้อม" : "Review readiness"}
                    description={isTH ? "ไปตรวจความพร้อมขั้นสุดท้ายเมื่อขั้นตอนนี้ผ่าน" : "Continue to the final review once this step passes."}
                    hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                    <button
                      type="button"
                      disabled={!gates.step3Pass || bimsyncBusy}
                      onClick={() => setCurrentStep(4)}
                      className="h-8 cursor-pointer rounded-md bg-bim-brand px-4 text-xs font-bold text-white hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-45"
                    >
                      {isTH ? "สรุปความพร้อมขั้นที่ 4 →" : "Final Readiness Step 4 →"}
                    </button>
                  </RichTooltip>
                </div>
              </div>
            </>
          )}

          {/* STEP 4: FINAL READINESS & LAUNCH */}
          {currentStep === 4 && (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-4 py-2.5">
                <span className="text-xs font-bold text-bim-ink">
                  <Rocket size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ขั้นที่ 4: ตรวจสอบความพร้อมสุดท้ายก่อนเปิด 3D Workspace" : "Step 4: Final Readiness & Launch 3D BIM"}
                </span>
                <span className="rounded-full bg-bim-successSoft px-2.5 py-0.5 text-[10px] font-bold text-bim-success">
                  <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Ready to Launch
                </span>
              </div>

              <div className="space-y-3 p-4 text-xs">
                <div className="rounded-md border border-bim-success/35 bg-bim-successSoft px-3 py-2 text-xs font-semibold text-bim-success">
                  <Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {isTH
                    ? "ผ่านครบทั้ง 3 Gate แล้ว! พร้อมเปิดพื้นที่ทำงาน 3D BIM"
                    : "All 3 sequential gates passed! Ready to launch 3D BIM workspace."}
                </div>

                <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-3">
                  <div className="rounded-md border border-bim-success/35 bg-bim-successSoft p-3">
                    <div className="flex items-center justify-between font-bold text-bim-ink">
                      <span>1. {isTH ? "อาคาร & พิกัด" : "Building & Coord"}</span>
                      <span className="text-[10px] text-bim-success"><Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Locked</span>
                    </div>
                    <div className="mt-1 font-semibold">{building.buildingCode} · {building.buildingName}</div>
                    <div className="text-[10.5px] text-bim-ink2">Coordinate Mode: <code>{building.setupState?.coordinateMode ?? coordMode}</code></div>
                  </div>

                  <div className="rounded-md border border-bim-success/35 bg-bim-successSoft p-3">
                    <div className="flex items-center justify-between font-bold text-bim-ink">
                      <span>2. {isTH ? "โมเดล 3D (.ifc)" : "3D IFC Models"}</span>
                      <span className="text-[10px] text-bim-success"><Check size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Cloud R2</span>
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
                        {building.setupState?.bimsyncSkipped ? <AlertTriangle size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{" "}
                        {building.setupState?.bimsyncSkipped ? (isTH ? "ข้ามแล้ว" : "Skipped") : (isTH ? "ซิงก์แล้ว" : "Synced")}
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
                <RichTooltip layout="contents" title={isTH ? "กลับไปขั้นตอน .bimsync" : "Back to .bimsync"}
                  description={isTH ? "ย้อนกลับไปตรวจการนำเข้า .bimsync" : "Review the .bimsync import settings."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => handleStepTabClick(3)}
                    className="h-8 rounded-md border border-bim-lineStrong bg-bim-surface px-3 text-xs font-semibold text-bim-ink hover:bg-bim-brandSoft"
                  >
                    ← {isTH ? "ย้อนกลับ Step 3" : "Back to Step 3"}
                  </button>
                </RichTooltip>
                <RichTooltip layout="contents" title={isTH ? "เปิด Workspace 3D" : "Open 3D workspace"}
                  description={isTH ? "ปลดล็อกอาคารและเปิด Workspace 3D" : "Unlock the building and open the 3D workspace."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={onLaunchWorkspace}
                    className="h-8 rounded-md bg-bim-success px-4 text-xs font-bold text-white hover:brightness-95"
                  >
                    <Rocket size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ปลดล็อก & เปิดหน้า 3D BIM" : "Unlock & Open 3D BIM"}
                  </button>
                </RichTooltip>
              </div>
            </>
          )}
        </div>

        {/* RIGHT GUARDRAIL SIDEBAR */}
        <aside className="space-y-3">
          <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
              <span className="text-xs font-bold text-bim-ink">
                <ShieldCheck size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "สถานะ Gate (4 ขั้น)" : "Gate Guardrail (4 Steps)"}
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
                      {pass ? <Check size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> : isCur ? <span className="inline-block size-1.5 rounded-full bg-current align-middle" aria-hidden /> : <Lock size={12} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />}{" "}
                      {pass ? (isTH ? "ผ่าน" : "Passed") : isCur ? (isTH ? "ทำอยู่" : "In progress") : (isTH ? "ล็อก" : "Locked")}
                    </span>
                  </div>
                );
              })}
            </div>
          </div>

          <div className="overflow-hidden rounded-lg border border-bim-line bg-bim-surface">
            <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
              <span className="text-xs font-bold text-bim-ink"><ScrollText size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> Validation Audit Log</span>
              {logs.length > 0 && (
                <RichTooltip layout="contents" title={isTH ? "ล้างบันทึกการตรวจ" : "Clear audit log"}
                  description={isTH ? "ล้างบันทึกการตรวจที่แสดงในหน้านี้" : "Clear the audit entries displayed in this page."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() => setLogs([])}
                    className="text-[10.5px] font-semibold text-bim-ink3 hover:text-bim-ink"
                  >
                    {isTH ? "ล้าง" : "Clear"}
                  </button>
                </RichTooltip>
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
                    <span className={"mr-1 inline-block h-2 w-2 rounded-full " + (l.kind === "PASS" ? "bg-bim-success" : l.kind === "BLOCK" ? "bg-bim-danger" : l.kind === "WARN" ? "bg-bim-warn" : "bg-bim-brand")} aria-hidden />
                    <span className="sr-only">{l.kind} </span>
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
