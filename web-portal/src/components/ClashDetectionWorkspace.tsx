"use client";
import { useEffect, useMemo, useRef, useState, type RefObject } from "react";
import { flushSync } from "react-dom";
import { ArrowLeft } from "lucide-react";
import {
  findClashReportGroup,
  importClashFiles,
  packageClashFilesAsZip,
  type ImportableClashFile,
  type ClashReportGroup,
  type ClashResult,
  type ClashTest,
  type ClashExchange,
} from "@/lib/clash-xml-parser";
import {
  clashGuard,
  clashReference,
  countLinkedClashIssues,
  resolveClashIssueAssignment,
  sideRefs,
  type BatchClashIssueOverrides,
} from "@/lib/clash-dedup";
import { uploadFileToPresignedUrl } from "@/lib/r2-client-upload";
import { newSpatialIssue, type ClashViewportApi, type ClashHighlight, type MemberPickerOption } from "@/lib/clash-workspace";
import { ClashMasterTable } from "./ClashMasterTable";
import { ClashDrillDownSplitView, type ClashTarget } from "./ClashDrillDownSplitView";
import { ClashButton, type Language } from "./ClashControls";
import { BatchClashCreateModal, type BatchClashCreatePreview } from "./BatchClashCreateModal";
import type { ClashAutoAssignPrefill } from "./CreateIssueModal";
import type {
  BimIssueModel,
  ClashAutoAssignRuleModel,
  CloudClashReportMeta,
  DeletedSourceTombstone,
  IssuePriority,
} from "@/lib/types";
import { clashViewpoint, spatialLocation } from "@/lib/clash-geometry";

async function blobToBase64(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

export function ClashDetectionWorkspace({
  projectId,
  buildingId,
  initialCloudReport = null,
  getAccessToken,
  onCloudReportChange,
  canUploadCloud = false,
  canDeleteCloud = false,
  lang,
  api,
  issues,
  deleted,
  testId,
  onTest,
  onExit,
  onHighlight,
  onDraft,
  onSave,
  onLinked,
  active,
  autoAssignRules = [],
  memberOptions = [],
  rootCauseOptions = [],
}: {
  projectId?: string;
  buildingId?: string;
  initialCloudReport?: CloudClashReportMeta | null;
  getAccessToken?: () => string | null;
  onCloudReportChange?: (meta: CloudClashReportMeta | null) => void;
  canUploadCloud?: boolean;
  canDeleteCloud?: boolean;
  lang: Language;
  api: RefObject<ClashViewportApi | null>;
  issues: BimIssueModel[];
  deleted: DeletedSourceTombstone[];
  testId: string;
  onTest: (id: string) => void;
  onExit: () => void;
  onHighlight: (h: ClashHighlight | null) => void;
  active: boolean;
  onDraft: (
    d: BimIssueModel,
    penetration?: number,
    confirmedDeletion?: string,
    alternateSnapshot?: { labelEn: string; labelTh: string; dataUrl: string },
    autoAssign?: ClashAutoAssignPrefill,
  ) => void;
  onSave: (d: BimIssueModel[]) => Promise<void>;
  onLinked: (id: string) => void;
  /** Desktop team_directory.json Auto-Assign Rules (via the building's last sync summary). */
  autoAssignRules?: ClashAutoAssignRuleModel[];
  memberOptions?: MemberPickerOption[];
  rootCauseOptions?: string[];
}) {
  const [data, setData] = useState<ClashExchange | null>(null),
    [progress, setProgress] = useState<number | null>(null);
  const [cloudMeta, setCloudMeta] = useState<CloudClashReportMeta | null>(initialCloudReport),
    [cloudState, setCloudState] = useState<"idle" | "loading" | "uploading" | "saved" | "error">(
      initialCloudReport ? "idle" : "idle",
    ),
    [cloudProgress, setCloudProgress] = useState(0),
    [cloudError, setCloudError] = useState("");
  const [message, setMessage] = useState(""),
    [busy, setBusy] = useState(false),
    [row, setRow] = useState<ClashResult>(),
    [activeMembers, setActiveMembers] = useState<ClashResult[] | undefined>(),
    [batchRequest, setBatchRequest] = useState<{ targets: ClashTarget[]; preview: BatchClashCreatePreview } | null>(null);
  const [options, setOptions] = useState({
    dimOther: true,
    hideOther: false,
    showItem1: true,
    showItem2: true,
  });
  const worker = useRef<Worker | null>(null),
    epoch = useRef(0),
    creating = useRef(false),
    loadedScopeRef = useRef(""),
    lastUploadRef = useRef<{ files: ImportableClashFile[]; parsed: ClashExchange } | null>(null);
  const test = data?.tests.find((t) => t.guid === testId),
    th = lang === "th";
  const linkedIssueCounts = useMemo(
    () => data && !test ? countLinkedClashIssues(data.tests, data.reportItems, issues) : new Map<string, number>(),
    [data, issues, test],
  );
  useEffect(() => {
    const scope = `${projectId || ""}:${buildingId || ""}`;
    if (loadedScopeRef.current && loadedScopeRef.current !== scope) {
      setData(null);
      setCloudMeta(initialCloudReport);
      setCloudState("idle");
      setCloudError("");
      lastUploadRef.current = null;
      loadedScopeRef.current = "";
    }
  }, [projectId, buildingId, initialCloudReport]);
  useEffect(() => {
    if (!active) {
      setProgress(null);
      setBusy(false);
    } else if (projectId && buildingId) {
      const scope = `${projectId}:${buildingId}`;
      if (loadedScopeRef.current !== scope) {
        void loadFromCloud(scope);
      }
    }
    return () => {
      epoch.current++;
      worker.current?.terminate();
      worker.current = null;
    };
  }, [active, projectId, buildingId]);
  function authHeaders(extra?: Record<string, string>): Record<string, string> {
    const tok = getAccessToken?.();
    return { ...(extra ?? {}), ...(tok ? { Authorization: `Bearer ${tok}` } : {}) };
  }
  async function loadFromCloud(scopeOverride?: string) {
    if (!projectId || !buildingId) return;
    const scope = scopeOverride ?? `${projectId}:${buildingId}`;
    loadedScopeRef.current = scope;
    const generation = epoch.current;
    setCloudState("loading");
    setCloudError("");
    try {
      const res = await fetch(
        `/api/cloud-clash-reports?projectId=${encodeURIComponent(projectId)}&buildingId=${encodeURIComponent(buildingId)}`,
        { cache: "no-store", headers: authHeaders() },
      );
      const json = (await res.json()) as {
        ok: boolean;
        error?: string;
        report?: CloudClashReportMeta | null;
        downloadUrl?: string;
      };
      if (generation !== epoch.current) return;
      if (!res.ok || !json.ok) {
        setCloudState("error");
        setCloudError(json.error || `HTTP ${res.status}`);
        return;
      }
      setCloudMeta(json.report ?? null);
      if (!json.report || !json.downloadUrl) {
        setCloudState("idle");
        return;
      }
      const isInternalDownload = json.downloadUrl.startsWith("/api/");
      const dl = await fetch(json.downloadUrl, {
        cache: "no-store",
        ...(isInternalDownload ? { headers: authHeaders() } : {}),
      });
      if (!dl.ok) {
        setCloudState("error");
        setCloudError(`Download failed (HTTP ${dl.status})`);
        return;
      }
      const blob = await dl.blob();
      const file = new File([blob], json.report.fileName, {
        type: blob.type || "application/zip",
      });
      const parsed = await importClashFiles([file]);
      if (generation !== epoch.current) return;
      setData(parsed);
      setCloudMeta(json.report);
      setCloudState("saved");
    } catch (e) {
      if (generation !== epoch.current) return;
      setCloudState("error");
      setCloudError(e instanceof Error ? e.message : String(e));
    }
  }
  async function uploadToCloud(files: ImportableClashFile[], parsed: ClashExchange) {
    if (!projectId || !buildingId || !canUploadCloud) return;
    const generation = epoch.current;
    setCloudState("uploading");
    setCloudProgress(0);
    setCloudError("");
    try {
      const pkg = await packageClashFilesAsZip(files);
      if (generation !== epoch.current) return;
      const imgTotal =
        parsed.reportItems.filter((r) => r.beforeImage).length +
        parsed.reportGroups.filter((g) => g.beforeImage).length;
      const metaFields = {
        mode: parsed.mode,
        batchName: parsed.batchName,
        testCount: parsed.tests.length,
        clashCount: parsed.reportItems.length,
        groupCount: parsed.reportGroups.length,
        imageCount: imgTotal,
      };
      const preRes = await fetch("/api/cloud-clash-reports", {
        method: "POST",
        headers: authHeaders({ "Content-Type": "application/json" }),
        body: JSON.stringify({
          action: "presign",
          projectId,
          buildingId,
          fileName: pkg.fileName,
        }),
      });
      const preJson = (await preRes.json()) as {
        ok: boolean;
        r2Configured?: boolean;
        localDevAllowed?: boolean;
        error?: string;
        reportId?: string;
        storageKey?: string;
        uploadUrl?: string;
        uploadReceipt?: string;
      };
      if (generation !== epoch.current) return;
      let commitJson: { ok: boolean; error?: string; report?: CloudClashReportMeta };
      if (preRes.status === 503 && preJson.r2Configured === false && preJson.localDevAllowed) {
        setCloudProgress(40);
        const archiveBase64 = await blobToBase64(pkg.blob);
        const locRes = await fetch("/api/cloud-clash-reports", {
          method: "POST",
          headers: authHeaders({ "Content-Type": "application/json" }),
          body: JSON.stringify({
            action: "upload_local",
            projectId,
            buildingId,
            fileName: pkg.fileName,
            archiveBase64,
            ...metaFields,
          }),
        });
        commitJson = (await locRes.json()) as typeof commitJson;
        if (!locRes.ok || !commitJson.ok) {
          throw new Error(commitJson.error || `HTTP ${locRes.status}`);
        }
      } else {
        if (!preRes.ok || !preJson.ok || !preJson.uploadUrl || !preJson.reportId || !preJson.storageKey) {
          throw new Error(preJson.error || `Presign failed (HTTP ${preRes.status})`);
        }
        const putRes = await uploadFileToPresignedUrl(preJson.uploadUrl, pkg.blob, (p) => {
          if (generation === epoch.current) setCloudProgress(p.percent);
        });
        if (!putRes.ok) {
          throw new Error(`R2 upload failed (HTTP ${putRes.status})`);
        }
        const commitRes = await fetch("/api/cloud-clash-reports", {
          method: "POST",
          headers: authHeaders({ "Content-Type": "application/json" }),
          body: JSON.stringify({
            action: "commit",
            projectId,
            buildingId,
            reportId: preJson.reportId,
            fileName: pkg.fileName,
            storageKey: preJson.storageKey,
            uploadReceipt: preJson.uploadReceipt,
            sizeBytes: pkg.blob.size,
            ...metaFields,
          }),
        });
        commitJson = (await commitRes.json()) as typeof commitJson;
        if (!commitRes.ok || !commitJson.ok) {
          throw new Error(commitJson.error || `Commit failed (HTTP ${commitRes.status})`);
        }
      }
      if (generation !== epoch.current) return;
      setCloudMeta(commitJson.report ?? null);
      onCloudReportChange?.(commitJson.report ?? null);
      setCloudProgress(100);
      setCloudState("saved");
    } catch (e) {
      if (generation !== epoch.current) return;
      setCloudState("error");
      setCloudError(e instanceof Error ? e.message : String(e));
    }
  }
  async function deleteFromCloud() {
    if (!projectId || !buildingId || !canDeleteCloud) return;
    const msg = th
      ? "ต้องการลบรายงาน Clash ที่บันทึกไว้บน Cloud สำหรับอาคารนี้หรือไม่?"
      : "Delete the saved Cloud clash report for this building?";
    if (!window.confirm(msg)) return;
    setCloudState("loading");
    setCloudError("");
    try {
      const res = await fetch(
        `/api/cloud-clash-reports?projectId=${encodeURIComponent(projectId)}&buildingId=${encodeURIComponent(buildingId)}`,
        { method: "DELETE", headers: authHeaders() },
      );
      const json = (await res.json()) as { ok: boolean; error?: string };
      if (!res.ok || !json.ok) throw new Error(json.error || `HTTP ${res.status}`);
      setCloudMeta(null);
      onCloudReportChange?.(null);
      setCloudState("idle");
    } catch (e) {
      setCloudState("error");
      setCloudError(e instanceof Error ? e.message : String(e));
    }
  }
  function select(r: ClashResult, members?: ClashResult[]) {
    setRow(r);
    setActiveMembers(members);
    onHighlight({ ...options, row: r, members });
    if (r.pointMeters) api.current?.focusClashPoint(r.pointMeters);
  }
  function switchTest(id: string) {
    onTest(id);
    const first = id ? data?.reportItems.find((r) => r.testGuid === id) : undefined;
    setRow(first);
    setActiveMembers(undefined);
    onHighlight(first ? { ...options, row: first } : null);
    setMessage("");
  }
  function cancel() {
    worker.current?.terminate();
    worker.current = null;
    setProgress(null);
  }
  async function importFile(files: FileList | File[]) {
    const generation = ++epoch.current;
    const fileArr = Array.from(files);
    try {
      const imported = await importClashFiles(fileArr);
      if (generation !== epoch.current) return;
      setData(imported);
      switchTest("");
      lastUploadRef.current = { files: fileArr, parsed: imported };
      if (
        imported.mode === "clash_report" &&
        imported.reportItems.some((r) => r.imageHref) &&
        imported.reportItems.every((r) => !r.beforeImage)
      ) {
        setMessage(
          th
            ? "นำเข้า XML สำเร็จ แต่ยังไม่มีรูปภาพประกอบ (นำเข้าเป็น .zip หรือกดปุ่มเลือกโฟลเดอร์รายงานเพื่อดึงรูป *_files/*.jpg)"
            : "XML imported without snapshot images. Import a .zip or use Report Folder to pair *_files/*.jpg.",
        );
      }
      if (canUploadCloud && projectId && buildingId) {
        void uploadToCloud(fileArr, imported);
      }
    } catch (e) {
      if (generation === epoch.current) setMessage(String(e));
    }
  }
  function run(tests: ClashTest[]) {
    const context = api.current?.getLoadedBatchesForClash();
    if (!data || !context?.batches.length) {
      setMessage(th ? "โหลดโมเดล IFC ก่อนรัน" : "Load an IFC model before running tests.");
      return;
    }
    if (data.warnings.some((w) => tests.some((t) => t.guid === w.testGuid))) {
      setMessage(
        th
          ? "แก้ชุดเลือกซ้าย/ขวาที่เตือนก่อนรัน"
          : "Resolve the left/right selection warning before running.",
      );
      return;
    }
    cancel();
    setMessage("");
    setProgress(0);
    const w = new Worker(new URL("../lib/clash-engine.worker.ts", import.meta.url));
    worker.current = w;
    const updates = new Map<string, ClashResult[]>();
    const matches = new Map<string, { matchedLeft: number; matchedRight: number }>();
    w.onmessage = (e) => {
      if (worker.current !== w) return;
      if (e.data.error) {
        setMessage(e.data.error);
        cancel();
        return;
      }
      if (e.data.progress != null) setProgress(e.data.progress);
      if (e.data.results) {
        updates.set(e.data.testGuid, e.data.results);
        matches.set(e.data.testGuid, { matchedLeft: e.data.matchedLeft, matchedRight: e.data.matchedRight });
      }
      if (e.data.done) {
        setData((prev) => {
          if (!prev) return prev;
          const items = prev.reportItems.filter((r) => !updates.has(r.testGuid));
          for (const [guid, results] of updates) {
            const old = new Map(prev.reportItems.filter((r) => r.testGuid === guid).map((r) => [r.id, r]));
            for (const r of results) {
              const prior = old.get(r.id);
              items.push(
                prior
                  ? {
                      ...r,
                      status: prior.status,
                      assignedTo: prior.assignedTo,
                      name: prior.name,
                      groupGuid: prior.groupGuid,
                      groupName: prior.groupName,
                    }
                  : r,
              );
            }
          }
          return {
            ...prev,
            tests: prev.tests.map((t) =>
              updates.has(t.guid)
                ? { ...t, ...matches.get(t.guid), summary: undefined, lastRun: new Date().toISOString() }
                : t,
            ),
            reportItems: items,
          };
        });
        setRow(undefined);
        onHighlight(null);
        cancel();
      }
    };
    w.onerror = (e) => {
      if (worker.current !== w) return;
      setMessage(e.message);
      cancel();
    };
    try {
      w.postMessage({ tests, sets: data.selectionSets, context });
    } catch (e) {
      setMessage(String(e));
      cancel();
    }
  }
  const ref = (target: ClashTarget) =>
    clashReference(
      data?.tests.find((t) => t.guid === target.row.testGuid)?.name ?? "",
      target.row,
      target.group,
    );
  function refs(target: ClashTarget) {
    const entries = (target.members ?? [target.row]).flatMap(sideRefs);
    return Array.from(new Map(entries.map((r) => [[r.role, r.model, r.elementId].join("|"), r])).values());
  }
  function guard(t: ClashTarget, added: BimIssueModel[] = []) {
    return clashGuard(ref(t), refs(t), t.row.pointMeters, [...issues, ...added], deleted);
  }
  function formatClashDescription(tName: string, r: ClashResult) {
    const lines = [`Clash Test: ${tName} (${r.name})`];
    if (r.gridLocation || r.level) {
      lines.push(`Location: ${[r.gridLocation, r.level].filter(Boolean).join(" : ")}`);
    }
    if (r.penetrationMeters != null) {
      lines.push(`Penetration: ${(r.penetrationMeters * 1000).toFixed(1)} mm`);
    }
    r.sides.forEach((s, idx) => {
      const tag = idx === 0 ? "Side A" : "Side B";
      const parts = [s.name, s.category, s.model, s.elementId ? `#${s.elementId}` : ""].filter(Boolean);
      if (parts.length) lines.push(`${tag}: ${parts.join(" · ")}`);
    });
    if (r.comments?.length) {
      lines.push("Navisworks Log:");
      r.comments.forEach((c) => {
        lines.push(`- [${c.createdAt || "-"}] ${c.user}: ${c.body}`);
      });
    }
    return lines.join("\n");
  }
  function resolveGroupMeta(t: ClashTarget): ClashReportGroup | undefined {
    if (!t.group || !data?.reportGroups.length) return undefined;
    return findClashReportGroup(data.reportGroups, t.row.testGuid, t.row.groupGuid, t.row.name);
  }
  const testPriority = (t: ClashTest): IssuePriority =>
    t.priorityRank === 1 ? "High" : t.priorityRank === 3 ? "Low" : "Normal";
  /** Batch create opens the pre-fill modal first; a single clash goes straight to the issue form. */
  function requestCreate(targets: ClashTarget[], batch: boolean) {
    if (!batch) {
      void create(targets, false);
      return;
    }
    if (!test || !targets.length || creating.current) return;
    let skipCount = 0;
    let ruleMatchedCount = 0;
    for (const t of targets) {
      const { duplicate, tombstone } = guard(t);
      if (duplicate || tombstone) {
        skipCount++;
        continue;
      }
      const assignment = resolveClashIssueAssignment({
        clashTestName: test.name,
        clashAssignee: resolveGroupMeta(t)?.assignedTo || t.row.assignedTo,
        fallbackPriority: testPriority(test),
        rules: autoAssignRules,
      });
      if (assignment.assigneeFromRule || assignment.priorityFromRule) ruleMatchedCount++;
    }
    setBatchRequest({
      targets,
      preview: { total: targets.length, createCount: targets.length - skipCount, skipCount, ruleMatchedCount, testName: test.name },
    });
  }
  async function create(targets: ClashTarget[], batch: boolean, overrides?: BatchClashIssueOverrides) {
    if (creating.current || !active || !api.current || !test) return;
    creating.current = true;
    setBusy(true);
    setMessage("");
    const generation = epoch.current;
    try {
      const drafts: BimIssueModel[] = [];
      let altSnap: { labelEn: string; labelTh: string; dataUrl: string } | undefined;
      let firstPenetration: number | undefined;
      let autoAssign: ClashAutoAssignPrefill | undefined;
      let skipped = 0;
      for (const t of targets) {
        const { duplicate, tombstone } = guard(t, drafts);
        if (duplicate) {
          if (!batch) onLinked(duplicate.id);
          skipped++;
          continue;
        }
        if (
          tombstone &&
          (batch ||
            !window.confirm(
              (th ? "ประเด็นนี้เคยถูกลบ สร้างใหม่หรือไม่? " : "Recreate the previously deleted issue? ") +
                tombstone.issueId,
            ))
        ) {
          skipped++;
          continue;
        }
        const gMeta = resolveGroupMeta(t);
        const r: ClashResult = gMeta
          ? {
              ...t.row,
              level: gMeta.level || t.row.level,
              gridLocation: gMeta.gridLocation || t.row.gridLocation,
              assignedTo: gMeta.assignedTo || t.row.assignedTo,
              penetrationMeters: gMeta.penetrationMeters ?? t.row.penetrationMeters,
              pointMeters: gMeta.pointMeters ?? t.row.pointMeters,
              sides: gMeta.sides.length ? gMeta.sides : t.row.sides,
              beforeImage: gMeta.beforeImage || t.row.beforeImage,
            }
          : t.row;
        const p = r.pointMeters;
        const context = api.current.getLoadedBatchesForClash();
        const hasModel = context.batches.length > 0;
        const reportImage = r.beforeImage;
        if (!p || (!hasModel && !reportImage)) {
          throw new Error(
            th
              ? "ต้องมีตำแหน่ง Clash และโมเดล IFC หรือภาพจาก Clash Report เพื่อบันทึกภาพ Before"
              : "A clash point and either a loaded IFC model or a report snapshot are required for the Before image.",
          );
        }
        let spatial = { level: "", gridLocation: "" };
        let capture: { image: string; cameraPose: ReturnType<typeof clashViewpoint> };
        if (hasModel) {
          flushSync(() => select(r, t.members));
          await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
          if (epoch.current !== generation || !api.current) return;
          const freshCtx = api.current.getLoadedBatchesForClash();
          spatial = spatialLocation(p, freshCtx.storeys, freshCtx.grids);
          const liveCapture = api.current.captureCurrentViewportDataUrl();
          if (reportImage) {
            capture = { image: reportImage, cameraPose: liveCapture.cameraPose };
            if (!batch && !altSnap) {
              altSnap = {
                labelEn: "Live 3D View",
                labelTh: "ภาพจากโมเดล 3D สด",
                dataUrl: liveCapture.image,
              };
            }
          } else {
            capture = liveCapture;
          }
        } else {
          capture = { image: reportImage!, cameraPose: clashViewpoint(p) };
        }
        if (firstPenetration == null) firstPenetration = r.penetrationMeters;
        const itemRefs = refs({ ...t, row: r });
        // Navisworks parity: empty assignees are filled from the matching Auto-Assign Rule.
        const assignment = resolveClashIssueAssignment({
          clashTestName: test.name,
          clashAssignee: r.assignedTo,
          fallbackPriority: testPriority(test),
          rules: autoAssignRules,
          overrides,
        });
        if (!batch && !autoAssign && assignment.rule && (assignment.assigneeFromRule || assignment.priorityFromRule)) {
          autoAssign = {
            pattern: assignment.rule.pattern,
            assignee: assignment.assigneeFromRule ? assignment.assignee : undefined,
            priority: assignment.priorityFromRule ? assignment.priority : undefined,
          };
        }
        drafts.push(
          newSpatialIssue(p, capture, {
            sourceType: "Clash",
            sourceReference: ref(t),
            clashTestName: test.name,
            title: `${test.name.split("_")[0]} · ${r.name}`,
            issueType: overrides?.issueType || "Clash",
            priority: assignment.priority,
            level: r.level || spatial.level,
            location: r.gridLocation || spatial.gridLocation,
            assignee: assignment.assignee,
            description: formatClashDescription(test.name, r),
            elementRefs: itemRefs,
            ...(overrides?.watchers?.length ? { watchers: [...overrides.watchers] } : {}),
            ...(overrides?.dueDate ? { dueDate: overrides.dueDate } : {}),
            ...(overrides?.rootCause ? { rootCause: overrides.rootCause } : {}),
            ...(overrides?.isPublished === false ? { isPublished: false } : {}),
          }),
        );
      }
      if (batch) {
        if (drafts.length) await onSave(drafts);
        setMessage(
          th ? `สร้าง ${drafts.length} · ข้าม ${skipped}` : `Created ${drafts.length} · Skipped ${skipped}`,
        );
      } else if (drafts.length) {
        onDraft(drafts[0], firstPenetration, guard(targets[0]).tombstone?.issueId, altSnap, autoAssign);
      }
    } catch (e) {
      setMessage(String(e));
    } finally {
      creating.current = false;
      setBusy(false);
    }
  }
  return (
    <div className="flex min-h-0 min-w-0 flex-col gap-2">
      <div className="flex items-center gap-2">
        <ClashButton
          lang={lang}
          label={["Model & issues", "โมเดลและประเด็น"]}
          description={["Return to the building issue list.", "กลับไปรายการประเด็นของอาคาร"]}
          onClick={onExit}
        >
          <ArrowLeft size={14} />
        </ClashButton>
        {progress !== null && test && (
          <ClashButton
            lang={lang}
            label={["Cancel " + progress + "%", "ยกเลิก " + progress + "%"]}
            description={["Stop detection.", "หยุดตรวจ Clash"]}
            onClick={cancel}
          />
        )}
      </div>
      {message && (
        <p role="status" className="rounded border bg-amber-50 p-2 text-xs">
          {message}
        </p>
      )}
      {test && data ? (
        <ClashDrillDownSplitView
          key={test.guid}
          {...{
            lang,
            test,
            tests: data.tests,
            rows: data.reportItems.filter((r) => r.testGuid === test.guid),
            reportGroups: data.reportGroups.filter((g) => g.testGuid === test.guid),
            current: row,
            currentIsGroup: Boolean(activeMembers),
            onSelect: select,
            onTest: switchTest,
            onBack: () => switchTest(""),
            onRun: () => run([test]),
            guard,
            onCreate: requestCreate,
            busy: busy || progress !== null,
            onLinked,
            options,
            onOptions: (o) => {
              setOptions(o);
              if (row) onHighlight({ ...o, row, members: activeMembers });
            },
            onEdit: (id, change) =>
              setData(
                (prev) =>
                  prev && {
                    ...prev,
                    reportItems: prev.reportItems.map((r) =>
                      r.testGuid === test.guid && r.id === id ? { ...r, ...change } : r,
                    ),
                  },
              ),
          }}
        />
      ) : (
        <ClashMasterTable
          {...{
            lang,
            exchange: data,
            onImport: importFile,
            onRun: run,
            onOpen: switchTest,
            linkedIssueCounts,
            progress,
            onCancel: cancel,
            cloudStatus: projectId && buildingId
              ? {
                  meta: cloudMeta,
                  state: cloudState,
                  progress: cloudProgress,
                  error: cloudError,
                  canDelete: canDeleteCloud,
                  onReload: () => void loadFromCloud(),
                  onRetryUpload:
                    cloudState === "error" && lastUploadRef.current && canUploadCloud
                      ? () => {
                          const last = lastUploadRef.current;
                          if (last) void uploadToCloud(last.files, last.parsed);
                        }
                      : undefined,
                  onDelete: () => void deleteFromCloud(),
                }
              : undefined,
            onFix: (id) =>
              setData((prev) => {
                const right = prev?.warnings.find((w) => w.testGuid === id)?.suggestedRightLocator;
                if (!prev || !right) return prev;
                return {
                  ...prev,
                  warnings: prev.warnings.filter((w) => w.testGuid !== id),
                  tests: prev.tests.map((t) => (t.guid === id ? { ...t, rightLocator: right } : t)),
                };
              }),
          }}
        />
      )}
      {batchRequest && (
        <BatchClashCreateModal
          lang={lang}
          preview={batchRequest.preview}
          memberOptions={memberOptions}
          rootCauseOptions={rootCauseOptions}
          hasAutoAssignRules={autoAssignRules.some((r) => r.isActive && r.pattern.trim())}
          busy={busy}
          onCancel={() => setBatchRequest(null)}
          onConfirm={(overrides) => {
            const { targets } = batchRequest;
            setBatchRequest(null);
            void create(targets, true, overrides);
          }}
        />
      )}
    </div>
  );
}
