"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  Check,
  Cloud,
  FileBox,
  Layers,
  Loader2,
  Plus,
  RefreshCw,
  Upload,
  X,
} from "lucide-react";
import {
  findSuggestedReplaceTarget,
  formatBytesShort,
  formatModelDisciplines,
  inferModelDisciplineFromFileName,
  MEP_SUB_DISCIPLINES,
  MODEL_DISCIPLINE_OPTIONS,
  parseModelDisciplines,
  resolvePreferredModelDiscipline,
  SPECIALIST_DISCIPLINE_OPTIONS,
  suggestNextVersionTag,
} from "@/lib/model-manager-utils";
import {
  formatUploadProgressLabel,
  type CloudUploadProgress,
} from "@/lib/r2-client-upload";
import type { FederatedModelEntry } from "@/lib/types";

interface IfcModelUploadModalProps {
  lang: "th" | "en";
  isOpen: boolean;
  initialMode: "add" | "replace";
  initialTargetId?: string | null;
  models: FederatedModelEntry[];
  cloudSyncEnabled: boolean;
  onClose: () => void;
  onSubmit: (payload: {
    file: File;
    mode: "add" | "replace";
    targetModelId?: string;
    discipline: string;
    versionTag: string;
    onStep: (step: 1 | 2 | 3) => void;
    onUploadProgress: (p: CloudUploadProgress) => void;
  }) => Promise<void>;
}

export function IfcModelUploadModal({
  lang,
  isOpen,
  initialMode,
  initialTargetId,
  models,
  cloudSyncEnabled,
  onClose,
  onSubmit,
}: IfcModelUploadModalProps) {
  const isTH = lang === "th";
  const realModels = useMemo(
    () => models.filter((m) => m.id !== "demo-federated" && m.sourceKind !== "demo"),
    [models]
  );

  const [mode, setMode] = useState<"add" | "replace">(
    initialMode === "replace" && realModels.length > 0 ? "replace" : "add"
  );
  const [targetModelId, setTargetModelId] = useState<string>("");
  const [discipline, setDiscipline] = useState<string>("FEDERATED");
  const [showSpecialist, setShowSpecialist] = useState(false);
  const [customDisciplineInput, setCustomDisciplineInput] = useState("");
  const [versionTag, setVersionTag] = useState<string>("V1");
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [dragOver, setDragOver] = useState(false);
  const [busyStep, setBusyStep] = useState<0 | 1 | 2 | 3>(0);
  const [uploadProgress, setUploadProgress] = useState<CloudUploadProgress | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  useEffect(() => {
    if (!isOpen) return;
    const resolvedTarget =
      (initialTargetId && realModels.find((m) => m.id === initialTargetId)) ||
      realModels[0] ||
      null;
    const nextMode =
      initialMode === "replace" && realModels.length > 0 ? "replace" : "add";
    setMode(nextMode);
    setTargetModelId(resolvedTarget?.id ?? "");
    setDiscipline(
      resolvedTarget
        ? resolvePreferredModelDiscipline(
            resolvedTarget.discipline,
            inferModelDisciplineFromFileName(resolvedTarget.name)
          )
        : "FEDERATED"
    );
    setVersionTag(
      nextMode === "replace" && resolvedTarget
        ? suggestNextVersionTag(resolvedTarget.versionTag)
        : "V1"
    );
    setSelectedFile(null);
    setShowSpecialist(false);
    setCustomDisciplineInput("");
    setDragOver(false);
    setBusyStep(0);
    setUploadProgress(null);
    setErrorMsg(null);
  }, [isOpen, initialMode, initialTargetId, realModels]);

  useEffect(() => {
    if (!isOpen || busyStep === 0) return;
    const handleBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", handleBeforeUnload);
    return () => window.removeEventListener("beforeunload", handleBeforeUnload);
  }, [isOpen, busyStep]);

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && busyStep === 0) {
        onClose();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [isOpen, busyStep, onClose]);

  const targetModel = useMemo(
    () => realModels.find((m) => m.id === targetModelId) || realModels[0] || null,
    [realModels, targetModelId]
  );

  const suggestedMatch = useMemo(() => {
    if (!selectedFile || mode !== "add") return null;
    return findSuggestedReplaceTarget(selectedFile.name, realModels);
  }, [selectedFile, mode, realModels]);

  const selectedDisciplines = useMemo(
    () => parseModelDisciplines(discipline),
    [discipline]
  );

  const customTags = useMemo(() => {
    const presets = new Set<string>([
      ...MODEL_DISCIPLINE_OPTIONS,
      ...SPECIALIST_DISCIPLINE_OPTIONS,
    ]);
    return selectedDisciplines.filter((d) => !presets.has(d));
  }, [selectedDisciplines]);

  const specialistSelectedCount = useMemo(
    () =>
      selectedDisciplines.filter((d) =>
        (SPECIALIST_DISCIPLINE_OPTIONS as readonly string[]).includes(d)
      ).length,
    [selectedDisciplines]
  );

  if (!isOpen) return null;

  const isBusy = busyStep > 0;
  const replaceAllowed = realModels.length > 0;

  const handleModeChange = (nextMode: "add" | "replace") => {
    if (isBusy) return;
    if (nextMode === "replace" && !replaceAllowed) return;
    setErrorMsg(null);
    setMode(nextMode);
    if (nextMode === "replace") {
      const tgt = targetModel || realModels[0];
      if (tgt) {
        setTargetModelId(tgt.id);
        const inferredFromFile = selectedFile
          ? inferModelDisciplineFromFileName(selectedFile.name)
          : inferModelDisciplineFromFileName(tgt.name);
        setDiscipline(resolvePreferredModelDiscipline(tgt.discipline, inferredFromFile));
        setVersionTag(suggestNextVersionTag(tgt.versionTag));
      }
    } else {
      setDiscipline(
        selectedFile ? inferModelDisciplineFromFileName(selectedFile.name) : "FEDERATED"
      );
      setVersionTag("V1");
    }
  };

  const handleTargetChange = (nextId: string) => {
    setTargetModelId(nextId);
    const tgt = realModels.find((m) => m.id === nextId);
    if (tgt) {
      const inferredFromFile = selectedFile
        ? inferModelDisciplineFromFileName(selectedFile.name)
        : inferModelDisciplineFromFileName(tgt.name);
      setDiscipline(resolvePreferredModelDiscipline(tgt.discipline, inferredFromFile));
      setVersionTag(suggestNextVersionTag(tgt.versionTag));
    }
  };

  const handleFileChosen = (file: File | null | undefined) => {
    if (!file || isBusy) return;
    const lower = file.name.toLowerCase();
    if (!lower.endsWith(".ifc") && !lower.endsWith(".bimfrag") && !lower.endsWith(".zip")) {
      setErrorMsg(
        isTH
          ? "กรุณาเลือกไฟล์นามสกุล .ifc, .bimfrag หรือ .zip เท่านั้น"
          : "Please choose an .ifc, .bimfrag, or .zip model file."
      );
      return;
    }
    setErrorMsg(null);
    setSelectedFile(file);
    if (mode === "add") {
      setDiscipline(inferModelDisciplineFromFileName(file.name));
    } else if (targetModel) {
      setDiscipline(
        resolvePreferredModelDiscipline(
          targetModel.discipline,
          inferModelDisciplineFromFileName(file.name)
        )
      );
    }
  };

  const handleSwitchToSuggestedReplace = () => {
    if (!suggestedMatch || isBusy) return;
    setMode("replace");
    setTargetModelId(suggestedMatch.id);
    const inferredFromFile = selectedFile
      ? inferModelDisciplineFromFileName(selectedFile.name)
      : inferModelDisciplineFromFileName(suggestedMatch.name);
    setDiscipline(resolvePreferredModelDiscipline(suggestedMatch.discipline, inferredFromFile));
    setVersionTag(suggestNextVersionTag(suggestedMatch.versionTag));
  };

  const toggleDisciplineTag = (code: string) => {
    if (isBusy) return;
    if (code === "FEDERATED") {
      setDiscipline("FEDERATED");
      return;
    }
    if (code === "MEP") {
      if (selectedDisciplines.includes("MEP")) {
        const next = selectedDisciplines.filter((d) => d !== "MEP");
        setDiscipline(next.length > 0 ? formatModelDisciplines(next) : "FEDERATED");
      } else {
        const withoutSub = selectedDisciplines.filter(
          (d) => d !== "FEDERATED" && !MEP_SUB_DISCIPLINES.has(d)
        );
        setDiscipline(formatModelDisciplines([...withoutSub, "MEP"]));
      }
      return;
    }
    if (selectedDisciplines.includes(code)) {
      const next = selectedDisciplines.filter((d) => d !== code);
      setDiscipline(next.length > 0 ? formatModelDisciplines(next) : "FEDERATED");
    } else {
      setDiscipline(formatModelDisciplines([...selectedDisciplines, code]));
    }
  };

  const handleAddCustomDiscipline = () => {
    if (isBusy) return;
    const trimmed = customDisciplineInput.trim();
    if (!trimmed || !/[A-Za-z0-9]/.test(trimmed)) return;
    const incoming = parseModelDisciplines(trimmed);
    const hasExplicitFed = incoming.length === 1 && incoming[0] === "FEDERATED";
    if (hasExplicitFed) {
      setDiscipline("FEDERATED");
    } else {
      setDiscipline(formatModelDisciplines([...selectedDisciplines, ...incoming]));
    }
    setCustomDisciplineInput("");
  };

  const handleConfirm = async () => {
    if (!selectedFile || isBusy) return;
    if (mode === "replace" && !targetModel) return;
    setErrorMsg(null);
    setUploadProgress(null);
    try {
      await onSubmit({
        file: selectedFile,
        mode,
        targetModelId: mode === "replace" ? targetModel?.id : undefined,
        discipline: formatModelDisciplines(parseModelDisciplines(discipline)),
        versionTag: versionTag.trim() || (mode === "replace" ? "V2" : "V1"),
        onStep: (step) => setBusyStep(step),
        onUploadProgress: (p) => setUploadProgress(p),
      });
      onClose();
    } catch (err) {
      setBusyStep(0);
      setUploadProgress(null);
      setErrorMsg(
        err instanceof Error
          ? err.message
          : isTH
            ? "เกิดข้อผิดพลาดระหว่างอัปโหลดโมเดล 3D"
            : "Failed to upload or replace the 3D model."
      );
    }
  };

  const stepMeta = [
    { id: 1 as const, label: isTH ? "1. อ่านไฟล์ IFC & พิกัด" : "1. Parse & Verify IFC" },
    {
      id: 2 as const,
      label: cloudSyncEnabled
        ? isTH
          ? "2. อัปโหลดขึ้น Cloud R2"
          : "2. Upload to Cloud R2"
        : isTH
          ? "2. บันทึกแคชในเครื่อง"
          : "2. Save Local Cache",
    },
    { id: 3 as const, label: isTH ? "3. อัปเดตฉาก 3D" : "3. Update 3D Scene" },
  ];

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4 backdrop-blur-[2px]"
      onClick={() => {
        if (!isBusy) onClose();
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="ifc-upload-modal-title"
        className="w-full max-w-[560px] overflow-hidden rounded-xl border border-bim-lineStrong bg-bim-surface shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <div className="flex items-center justify-between border-b border-bim-line bg-bim-surfaceAlt px-4 py-3">
          <div className="flex items-center gap-2">
            <span className="flex h-7 w-7 items-center justify-center rounded-md bg-bim-brandSoft text-bim-brandDark">
              <Upload className="h-4 w-4" strokeWidth={2} />
            </span>
            <div>
              <h2 id="ifc-upload-modal-title" className="text-sm font-bold text-bim-ink">
                {isTH ? "เพิ่ม / แทนที่โมเดล 3D (.ifc / .bimfrag)" : "Upload or Replace 3D Model (.ifc / .bimfrag)"}
              </h2>
              <p className="text-[11px] text-bim-ink3">
                {isTH
                  ? "เลือกเพิ่มโมเดลใหม่หรือแทนที่ไฟล์เดิมพร้อมซิงก์ Cloud อัตโนมัติ"
                  : "Add a new discipline layer or swap an existing model revision cleanly."}
              </p>
            </div>
          </div>
          <RichTooltip layout="contents" title={isTH ? "ปิด" : "Close"}
            description={isTH ? "ปิดแผงนี้เพื่อกลับไปยังหน้าที่เปิดอยู่ก่อนหน้า" : "Close this panel and return to the previous view."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              disabled={isBusy}
              onClick={onClose}
              aria-label={isTH ? "ปิด" : "Close"}
              className="inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded-md border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:bg-white hover:text-bim-ink disabled:cursor-not-allowed disabled:opacity-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              <X className="h-4 w-4" strokeWidth={2} />
            </button>
          </RichTooltip>
        </div>

        {/* Body */}
        <div className="space-y-3.5 p-4 text-xs">
          {/* Error Alert */}
          {errorMsg && (
            <div
              role="alert"
              className="flex items-start gap-2 rounded-lg border border-bim-danger/30 bg-bim-dangerSoft px-3 py-2 text-[11.5px] font-semibold text-bim-danger"
            >
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" strokeWidth={2} />
              <span>{errorMsg}</span>
            </div>
          )}

          {/* Mode Radio Cards */}
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
            <RichTooltip layout="contents" title={isTH ? "เพิ่มโมเดล" : "Add a model"}
              description={isTH ? "อัปโหลดโมเดลเป็นรายการใหม่" : "Upload a model as a new entry."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                disabled={isBusy}
                onClick={() => handleModeChange("add")}
                className={`flex cursor-pointer flex-col items-start gap-1 rounded-lg border p-3 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 disabled:cursor-not-allowed ${
                  mode === "add"
                    ? "border-bim-brand bg-bim-brandSoft/60 ring-1 ring-bim-brand"
                    : "border-bim-line bg-bim-surface hover:border-bim-lineStrong"
                }`}
              >
                <div className="flex items-center gap-1.5 font-bold text-bim-ink">
                  <Layers className="h-3.5 w-3.5 text-bim-brand" strokeWidth={2} />
                  <span>{isTH ? "เพิ่มเป็นโมเดลใหม่" : "Add as New Model Layer"}</span>
                </div>
                <p className="text-[11px] leading-snug text-bim-ink3">
                  {isTH
                    ? "โหลดไฟล์เพิ่มเข้าไปแสดงร่วมกับโมเดลที่มีอยู่ในอาคาร"
                    : "Append a new discipline file alongside currently loaded models."}
                </p>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "แทนที่โมเดล" : "Replace a model"}
              description={isTH ? "อัปโหลดไฟล์เพื่อแทนที่โมเดลเดิม" : "Upload a file to replace an existing model."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                disabled={isBusy || !replaceAllowed}
                onClick={() => handleModeChange("replace")}
                className={`flex flex-col items-start gap-1 rounded-lg border p-3 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                  !replaceAllowed
                    ? "cursor-not-allowed border-bim-line bg-bim-surfaceAlt opacity-60"
                    : mode === "replace"
                      ? "cursor-pointer border-bim-brand bg-bim-brandSoft/60 ring-1 ring-bim-brand"
                      : "cursor-pointer border-bim-line bg-bim-surface hover:border-bim-lineStrong"
                }`}
              >
                <div className="flex items-center gap-1.5 font-bold text-bim-ink">
                  <RefreshCw className="h-3.5 w-3.5 text-bim-warn" strokeWidth={2} />
                  <span>{isTH ? "แทนที่โมเดลเดิม" : "Replace Existing Model"}</span>
                </div>
                <p className="text-[11px] leading-snug text-bim-ink3">
                  {replaceAllowed
                    ? isTH
                      ? "อัปเดตเวอร์ชันทับโมเดลเดิมในตำแหน่งเดิมและซิงก์ Cloud R2"
                      : "Swap an existing model revision in-place and deactivate the old copy."
                    : isTH
                      ? "ยังไม่มีโมเดลจริงในอาคารนี้ให้แทนที่"
                      : "No existing real model in this building to replace yet."}
                </p>
              </button>
            </RichTooltip>
          </div>

          {/* Target / Discipline + Version */}
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
            {mode === "replace" && targetModel ? (
              <div className="sm:col-span-2">
                <label
                  htmlFor="ifc-replace-target"
                  className="mb-1 block text-[10.5px] font-bold uppercase tracking-wide text-bim-ink3"
                >
                  {isTH ? "โมเดลปลายทางที่จะแทนที่" : "Target Model to Replace"}
                </label>
                <select
                  id="ifc-replace-target"
                  disabled={isBusy}
                  value={targetModel.id}
                  onChange={(e) => handleTargetChange(e.target.value)}
                  className="h-9 w-full cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 text-xs font-semibold text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
                >
                  {realModels.map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.name} ({m.discipline} · {m.versionTag})
                    </option>
                  ))}
                </select>
              </div>
            ) : (
              <div className="sm:col-span-2">
                <div className="mb-1 flex items-center justify-between gap-2">
                  <span className="text-[10.5px] font-bold uppercase tracking-wide text-bim-ink3">
                    {isTH ? "สายงาน (Discipline)" : "Discipline"}
                  </span>
                  <span className="font-mono text-[10.5px] font-bold text-bim-brandDark">
                    {formatModelDisciplines(selectedDisciplines)}
                  </span>
                </div>

                {/* Core multi-select discipline chips */}
                <div
                  role="group"
                  aria-label={isTH ? "เลือกสายงานโมเดล" : "Select model disciplines"}
                  className="flex flex-wrap items-center gap-1"
                >
                  {MODEL_DISCIPLINE_OPTIONS.map((d) => {
                    const active = selectedDisciplines.includes(d);
                    return (
                      <RichTooltip
                        key={d}
                        layout="contents"
                        title={d}
                        description={
                          d === "FEDERATED"
                            ? isTH
                              ? "โมเดลรวมหลายระบบหรือยังไม่แยกสายงาน"
                              : "Combined / multi-system federated model."
                            : d === "MEP"
                              ? isTH
                                ? "งานระบบรวม (จะถูกแทนด้วยสายงานย่อยอัตโนมัติหากเลือก ME/EE/SN/FP/HVAC)"
                                : "Combined MEP (sub-disciplines ME/EE/SN/FP/HVAC automatically take precedence)."
                              : isTH
                                ? `คลิกเพื่อเลือก/ยกเลิกสายงาน ${d} (เลือกได้หลายสายงาน)`
                                : `Click to toggle ${d} (multi-select supported).`
                        }
                      >
                        <button
                          type="button"
                          disabled={isBusy}
                          aria-pressed={active}
                          onClick={() => toggleDisciplineTag(d)}
                          className={`inline-flex h-7 cursor-pointer items-center rounded border px-2 text-[11px] font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                            active
                              ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                              : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
                          }`}
                        >
                          {d}
                        </button>
                      </RichTooltip>
                    );
                  })}

                  <RichTooltip
                    layout="contents"
                    title={isTH ? "สายงานอื่นๆ" : "More disciplines"}
                    description={
                      isTH
                        ? "เปิด/ซ่อนสายงานเฉพาะทาง (ID, LA, CV, ELV, FAC, VT, PROC)"
                        : "Show or hide specialist discipline tags (ID, LA, CV, ELV, FAC, VT, PROC)."
                    }
                  >
                    <button
                      type="button"
                      disabled={isBusy}
                      aria-expanded={showSpecialist || specialistSelectedCount > 0}
                      onClick={() => setShowSpecialist((prev) => !prev)}
                      className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded border px-2 text-[11px] font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                        showSpecialist || specialistSelectedCount > 0
                          ? "border-bim-brand bg-bim-brandSoft/60 text-bim-brandDark"
                          : "border-dashed border-bim-lineStrong bg-bim-surfaceAlt text-bim-ink2 hover:border-bim-brand hover:text-bim-brandDark"
                      }`}
                    >
                      <span>
                        {isTH ? "+ อื่นๆ" : "+ More"}
                        {specialistSelectedCount > 0 ? ` (${specialistSelectedCount})` : ""}
                      </span>
                    </button>
                  </RichTooltip>
                </div>

                {/* Specialist preset chips (collapsible or shown when selected) */}
                {(showSpecialist || specialistSelectedCount > 0) && (
                  <div className="mt-1.5 flex flex-wrap items-center gap-1">
                    {SPECIALIST_DISCIPLINE_OPTIONS.map((d) => {
                      const active = selectedDisciplines.includes(d);
                      return (
                        <button
                          key={d}
                          type="button"
                          disabled={isBusy}
                          aria-pressed={active}
                          onClick={() => toggleDisciplineTag(d)}
                          className={`inline-flex h-7 cursor-pointer items-center rounded border px-2 text-[11px] font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                            active
                              ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                              : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-brandSoft/50 hover:text-bim-brandDark"
                          }`}
                        >
                          {d}
                        </button>
                      );
                    })}
                  </div>
                )}

                {/* Active custom discipline tags + inline custom tag input */}
                {customTags.length > 0 && (
                  <div className="mt-1.5 flex flex-wrap items-center gap-1">
                    {customTags.map((tag) => (
                      <button
                        key={tag}
                        type="button"
                        disabled={isBusy}
                        onClick={() => toggleDisciplineTag(tag)}
                        aria-label={isTH ? `ลบสายงาน ${tag}` : `Remove discipline ${tag}`}
                        className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-brand bg-bim-brandSoft px-2 text-[11px] font-bold text-bim-brandDark transition-colors hover:bg-bim-dangerSoft hover:border-bim-danger hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                      >
                        <span>{tag}</span>
                        <X className="h-3 w-3" strokeWidth={2.2} />
                      </button>
                    ))}
                  </div>
                )}

                <div className="mt-1.5 flex items-center gap-1.5">
                  <input
                    id="ifc-model-discipline"
                    type="text"
                    disabled={isBusy}
                    value={customDisciplineInput}
                    onChange={(e) => setCustomDisciplineInput(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter") {
                        e.preventDefault();
                        handleAddCustomDiscipline();
                      }
                    }}
                    placeholder={
                      isTH
                        ? "เพิ่มสายงานเอง เช่น EQ, GAS, ME+PROC"
                        : "Add custom e.g. EQ, GAS, ME+PROC"
                    }
                    className="h-7 min-w-0 flex-1 rounded border border-bim-lineStrong bg-bim-surface px-2 font-mono text-[11px] font-semibold text-bim-ink placeholder:font-sans placeholder:font-normal placeholder:text-bim-ink3 focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
                  />
                  <RichTooltip
                    layout="contents"
                    title={isTH ? "เพิ่มสายงานกำหนดเอง" : "Add custom discipline"}
                    description={
                      isTH
                        ? "รองรับการพิมพ์หลายสายงานพร้อมกัน (เช่น EQ GAS, ME-PROC, SN/FP)"
                        : "Supports multiple delimiters (e.g. EQ GAS, ME-PROC, SN/FP)."
                    }
                    hint={isTH ? "กด Enter หรือปุ่ม +" : "Press Enter or +"}
                  >
                    <button
                      type="button"
                      disabled={isBusy || !/[A-Za-z0-9]/.test(customDisciplineInput)}
                      onClick={handleAddCustomDiscipline}
                      aria-label={isTH ? "เพิ่มสายงาน" : "Add discipline"}
                      className="inline-flex h-7 w-7 shrink-0 cursor-pointer items-center justify-center rounded border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    >
                      <Plus className="h-3.5 w-3.5" strokeWidth={2.2} />
                    </button>
                  </RichTooltip>
                </div>
              </div>
            )}

            <div>
              <label
                htmlFor="ifc-version-tag"
                className="mb-1 block text-[10.5px] font-bold uppercase tracking-wide text-bim-ink3"
              >
                {isTH ? "เวอร์ชันแท็ก" : "Version Tag"}
              </label>
              <input
                id="ifc-version-tag"
                type="text"
                disabled={isBusy}
                value={versionTag}
                onChange={(e) => setVersionTag(e.target.value)}
                placeholder={mode === "replace" ? "V2" : "V1"}
                className="h-9 w-full rounded-md border border-bim-lineStrong bg-bim-surface px-2.5 font-mono text-xs font-bold text-bim-ink focus:border-bim-brand focus:outline-none focus:ring-2 focus:ring-bim-brand/20"
              />
            </div>
          </div>

          {/* Drag & Drop File Zone */}
          <label
            onDragOver={(e) => {
              e.preventDefault();
              if (!isBusy) setDragOver(true);
            }}
            onDragLeave={() => setDragOver(false)}
            onDrop={(e) => {
              e.preventDefault();
              setDragOver(false);
              handleFileChosen(e.dataTransfer?.files?.[0]);
            }}
            className={`flex flex-col items-center justify-center gap-1.5 rounded-lg border-2 border-dashed p-4 text-center transition-colors ${
              isBusy
                ? "cursor-not-allowed border-bim-line bg-bim-surfaceAlt opacity-60"
                : dragOver
                  ? "cursor-pointer border-bim-brand bg-bim-brandSoft/50"
                  : "cursor-pointer border-bim-lineStrong bg-bim-canvas hover:border-bim-brand hover:bg-bim-brandSoft/30"
            }`}
          >
            <FileBox className="h-6 w-6 text-bim-brand" strokeWidth={1.8} />
            <div className="text-xs font-bold text-bim-ink">
              {selectedFile
                ? selectedFile.name
                : isTH
                  ? "คลิกเลือกไฟล์ หรือลากวางไฟล์ .ifc / .bimfrag ที่นี่"
                  : "Click to choose or drag & drop .ifc / .bimfrag file"}
            </div>
            <div className="font-mono text-[11px] text-bim-ink3">
              {selectedFile
                ? formatBytesShort(selectedFile.size)
                : isTH
                  ? "รองรับ .ifc, .bimfrag, .zip"
                  : "Supports .ifc, .bimfrag, .zip"}
            </div>
            <input
              type="file"
              accept=".ifc,.bimfrag,.zip"
              disabled={isBusy}
              className="hidden"
              onChange={(e) => {
                handleFileChosen(e.target.files?.[0]);
                e.target.value = "";
              }}
            />
          </label>

          {/* Suggested Auto-Match Chip when adding a file similar to existing */}
          {suggestedMatch && mode === "add" && !isBusy && (
            <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-bim-warn/40 bg-bim-warnSoft px-3 py-2 text-[11px] text-bim-warn">
              <span className="font-semibold">
                {isTH
                  ? `พบโมเดลเดิมที่คล้ายกัน: ${suggestedMatch.name} (${suggestedMatch.versionTag})`
                  : `Matches existing model: ${suggestedMatch.name} (${suggestedMatch.versionTag})`}
              </span>
              <RichTooltip layout="contents" title={isTH ? "ใช้โมเดลที่แนะนำ" : "Use suggested model"}
                description={isTH ? "เลือกโมเดลเดิมที่แนะนำให้เป็นรายการที่จะแทนที่" : "Choose the suggested existing model as the replacement target."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={handleSwitchToSuggestedReplace}
                  className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-warn/40 bg-white px-2.5 text-[11px] font-bold text-bim-warn hover:bg-bim-surfaceAlt"
                >
                  <RefreshCw className="h-3 w-3" strokeWidth={2} />
                  <span>{isTH ? "สลับเป็นแทนที่โมเดลเดิม" : "Switch to Replace"}</span>
                </button>
              </RichTooltip>
            </div>
          )}

          {/* Old -> New Comparison Preview */}
          {selectedFile && (
            <div
              className={`rounded-lg border px-3 py-2.5 text-[11.5px] ${
                mode === "replace"
                  ? "border-bim-warn/40 bg-bim-warnSoft/60"
                  : "border-bim-brand/30 bg-bim-brandSoft/40"
              }`}
            >
              {mode === "replace" && targetModel ? (
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <div>
                    <div className="text-[10px] font-bold uppercase text-bim-warn">
                      {isTH ? "โมเดลเดิม" : "Existing"}
                    </div>
                    <div className="font-mono font-bold text-bim-ink">
                      {targetModel.name} · {targetModel.versionTag} ·{" "}
                      {formatBytesShort(targetModel.sizeBytes)}
                    </div>
                  </div>
                  <span className="font-bold text-bim-warn">→</span>
                  <div className="text-right">
                    <div className="text-[10px] font-bold uppercase text-bim-success">
                      {isTH ? "ไฟล์ใหม่" : "New File"}
                    </div>
                    <div className="font-mono font-bold text-bim-ink">
                      {selectedFile.name} · {versionTag.trim() || "V2"} ·{" "}
                      {formatBytesShort(selectedFile.size)}
                    </div>
                  </div>
                </div>
              ) : (
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span className="font-bold text-bim-brandDark">
                    {isTH ? "โมเดลใหม่: " : "New Model: "}
                    <span className="font-mono">{selectedFile.name}</span>
                  </span>
                  <span className="font-mono font-bold text-bim-brandDark">
                    {discipline} · {versionTag.trim() || "V1"} ·{" "}
                    {formatBytesShort(selectedFile.size)}
                  </span>
                </div>
              )}
            </div>
          )}

          {/* 3-Step Upload & Parse Progress */}
          {busyStep > 0 && (
            <div className="space-y-2">
              <div className="grid grid-cols-1 gap-1.5 sm:grid-cols-3">
                {stepMeta.map((s) => {
                  const done = busyStep > s.id;
                  const active = busyStep === s.id;
                  return (
                    <div
                      key={s.id}
                      className={`flex items-center gap-1.5 rounded-md border px-2.5 py-1.5 text-[11px] font-semibold ${
                        done
                          ? "border-bim-success/30 bg-bim-successSoft text-bim-success"
                          : active
                            ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                            : "border-bim-line bg-bim-surfaceAlt text-bim-ink3"
                      }`}
                    >
                      {done ? (
                        <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={2.5} />
                      ) : active ? (
                        <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin" strokeWidth={2.2} />
                      ) : (
                        <span className="font-mono">{s.id}</span>
                      )}
                      <span className="truncate">{s.label}</span>
                    </div>
                  );
                })}
              </div>

              <div
                role="status"
                aria-live="polite"
                className="space-y-2 rounded-lg border border-bim-brand/30 bg-bim-brandSoft/50 p-3"
              >
                <div className="flex items-center justify-between gap-2 text-[11px] font-semibold text-bim-brandDark">
                  <div className="flex min-w-0 items-center gap-1.5">
                    <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin" strokeWidth={2.2} />
                    <span className="truncate">
                      {busyStep === 1
                        ? isTH
                          ? "กำลังอ่านไฟล์ .ifc และเตรียมฉาก 3D..."
                          : "Parsing .ifc geometry and 3D scene..."
                        : busyStep === 2
                          ? uploadProgress?.stage === "uploading"
                            ? isTH
                              ? `กำลังอัปโหลดขึ้น Cloudflare R2 — ${uploadProgress.percent}%`
                              : `Uploading to Cloudflare R2 — ${uploadProgress.percent}%`
                            : uploadProgress?.stage === "saving"
                              ? isTH
                                ? "กำลังบันทึกข้อมูลลง Supabase..."
                                : "Saving metadata to Supabase..."
                              : isTH
                                ? "กำลังเตรียมลิงก์อัปโหลด Cloudflare R2..."
                                : "Preparing Cloudflare R2 upload link..."
                          : isTH
                            ? "กำลังอัปเดตฉาก 3D..."
                            : "Updating 3D viewport..."}
                    </span>
                  </div>
                  {busyStep === 2 && uploadProgress?.stage === "uploading" && (
                    <span className="shrink-0 font-mono text-[11px] font-bold tabular-nums text-bim-brandDark">
                      {formatUploadProgressLabel(uploadProgress.loadedBytes, uploadProgress.totalBytes)}
                    </span>
                  )}
                </div>

                <div className="h-2 w-full overflow-hidden rounded-full border border-bim-brand/20 bg-white/90">
                  <div
                    className={`h-full rounded-full bg-bim-brand transition-all duration-150 ${
                      busyStep === 2 && uploadProgress?.stage === "uploading" ? "" : "animate-pulse"
                    }`}
                    style={{
                      width: `${
                        busyStep === 1
                          ? 20
                          : busyStep === 2
                            ? uploadProgress?.stage === "uploading"
                              ? Math.max(4, uploadProgress.percent)
                              : uploadProgress?.stage === "saving"
                                ? 95
                                : 25
                            : 100
                      }%`,
                    }}
                  />
                </div>

                <div className="flex items-center gap-1.5 text-[10.5px] font-semibold text-bim-warn">
                  <AlertTriangle className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                  <span>
                    {isTH
                      ? "กรุณาอย่าปิดหรือรีเฟรชแท็บระหว่างอัปโหลด"
                      : "Please do not close or refresh this tab while uploading."}
                  </span>
                </div>
              </div>
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="flex items-center justify-end gap-2 border-t border-bim-line bg-bim-surfaceAlt px-4 py-3">
          <RichTooltip layout="contents" title={isTH ? "ยกเลิก" : "Cancel"}
            description={isTH ? "ปิดโดยไม่ใช้การเปลี่ยนแปลง" : "Close without applying the changes."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              disabled={isBusy}
              onClick={onClose}
              className="h-9 cursor-pointer rounded-md border border-bim-lineStrong bg-bim-surface px-3.5 text-xs font-semibold text-bim-ink2 transition-colors hover:bg-white disabled:cursor-not-allowed disabled:opacity-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              {isTH ? "ยกเลิก" : "Cancel"}
            </button>
          </RichTooltip>
          <RichTooltip layout="contents" title={isTH ? "อัปโหลดโมเดล" : "Upload model"}
            description={isTH ? "อัปโหลดไฟล์โมเดลที่เลือกเข้าอาคารนี้" : "Upload the selected model file to this building."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              disabled={!selectedFile || isBusy || (mode === "replace" && !targetModel)}
              onClick={() => void handleConfirm()}
              className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-4 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark disabled:cursor-not-allowed disabled:opacity-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
            >
              <Cloud className="h-3.5 w-3.5" strokeWidth={2} />
              <span>
                {isBusy
                  ? isTH
                    ? "กำลังดำเนินการ..."
                    : "Processing..."
                  : mode === "replace"
                    ? isTH
                      ? "ยืนยันแทนที่โมเดล"
                      : "Confirm Replace Model"
                    : isTH
                      ? "อัปโหลดและเพิ่มโมเดล"
                      : "Upload & Add Model"}
              </span>
            </button>
          </RichTooltip>
        </div>
      </div>
    </div>
  );
}
