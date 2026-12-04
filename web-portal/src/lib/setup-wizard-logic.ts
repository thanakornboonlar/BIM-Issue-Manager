import type {
  BimIssueModel,
  BuildingWorkspace,
  SyncImportSummary,
} from "./types";

export interface WizardGateSummary {
  step1Pass: boolean;
  step2Pass: boolean;
  step3Pass: boolean;
  step4Pass: boolean;
  maxUnlockedStep: 1 | 2 | 3 | 4;
  totalFloorCount: number;
  isWorkspaceUnlocked: boolean;
}

export type BimsyncBlockReason =
  | "empty_delta"
  | "coord_mode_mismatch"
  | "out_of_bounds"
  | null;

export interface BimsyncPreflightReport {
  ok: boolean;
  blockReason: BimsyncBlockReason;
  errorMessageTh: string;
  errorMessageEn: string;
  expectedCoordMode: "Shared" | "ProjectInternal";
  packageCoordMode: "Shared" | "ProjectInternal";
  issueCount: number;
  pinnedCount: number;
  inBoundsCount: number;
  matchPct: number;
  beforeCount: number;
  afterCount: number;
  teamCount: number;
  deletedCount: number;
  levelBreakdown: Array<{ level: string; count: number }>;
}

/**
 * Evaluates strict 4-step sequential gates for a building.
 * - Buildings created without `setupState` (legacy/demo) default to unlocked unless opened in the wizard.
 * - New buildings initialized with `setupState.launched = false` strictly stay locked until Step 4 Launch.
 */
export function evaluateWizardGates(building: BuildingWorkspace): WizardGateSummary {
  const setup = building.setupState;

  const hasBasicInfo =
    building.buildingCode.trim().length > 0 &&
    building.buildingName.trim().length > 0;
  const step1Pass = hasBasicInfo && (setup ? Boolean(setup.step1Confirmed) : true);

  const hasRealIfc = building.federatedModels.some((m) => m.sourceKind !== "demo");
  const hasLegacyModels = Boolean(setup?.launched) && building.federatedModels.length > 0;
  const step2Pass =
    (hasRealIfc && (building.ifcMeshCount ?? 0) > 0) || hasLegacyModels;

  const step3Pass =
    Boolean(setup?.bimsyncSkipped) ||
    (Boolean(building.lastSync) && building.issues.length > 0) ||
    (building.issueSummary?.totalIssues ?? 0) > 0;

  const step4Pass = Boolean(setup?.launched) || setup === undefined;

  let maxUnlockedStep: 1 | 2 | 3 | 4 = 1;
  if (step1Pass) {
    maxUnlockedStep = 2;
    if (step2Pass) {
      maxUnlockedStep = 3;
      if (step3Pass) {
        maxUnlockedStep = 4;
      }
    }
  }

  const isWorkspaceUnlocked =
    setup === undefined ? true : Boolean(setup.launched);

  return {
    step1Pass,
    step2Pass,
    step3Pass,
    step4Pass,
    maxUnlockedStep,
    totalFloorCount: building.floors.length,
    isWorkspaceUnlocked,
  };
}

/**
 * Strict 3A Pre-Flight Check for `.bimsync` packages:
 * 1) Rejects empty packages (0 issues)
 * 2) Rejects Coordinate Mode mismatches (`Shared` vs `ProjectInternal`)
 * 3) Rejects packages whose pinned coordinates fall outside the building's `.ifc` bounding box
 */
export function checkBimsyncPreflight(
  parsed: {
    summary: SyncImportSummary;
    issues: BimIssueModel[];
    deletedIssueIds?: string[];
  },
  building: BuildingWorkspace
): BimsyncPreflightReport {
  const expectedCoordMode = building.setupState?.coordinateMode ?? "Shared";
  const packageCoordMode = parsed.summary.coordinateMode;
  const issues = parsed.issues ?? [];

  const levelMap = new Map<string, number>();
  for (const iss of issues) {
    const lvl = iss.level?.trim() || "(No Level)";
    levelMap.set(lvl, (levelMap.get(lvl) ?? 0) + 1);
  }
  const levelBreakdown = Array.from(levelMap.entries())
    .sort((a, b) => a[0].localeCompare(b[0]))
    .map(([level, count]) => ({ level, count }));

  const baseReport = {
    expectedCoordMode,
    packageCoordMode,
    issueCount: issues.length,
    beforeCount: parsed.summary.beforeCount,
    afterCount: parsed.summary.afterCount,
    teamCount: parsed.summary.teamMemberCount,
    deletedCount: parsed.deletedIssueIds?.length ?? parsed.summary.tombstoneCount ?? 0,
    levelBreakdown,
  };

  if (issues.length === 0) {
    return {
      ...baseReport,
      ok: false,
      blockReason: "empty_delta",
      pinnedCount: 0,
      inBoundsCount: 0,
      matchPct: 0,
      errorMessageTh:
        "ไฟล์ .bimsync นี้มี 0 Issues (อาจเป็นแพ็กเกจเปลี่ยนแปลงย่อยแบบว่าง) กรุณา Export แบบ Full Package จาก Navisworks/Revit แล้วนำเข้าใหม่",
      errorMessageEn:
        "This .bimsync package contains 0 issues (possibly an empty incremental delta). Please export a Full Package from Navisworks/Revit and re-import.",
    };
  }

  const pinnedIssues = issues.filter(
    (i) =>
      typeof i.pinMetersX === "number" &&
      Number.isFinite(i.pinMetersX) &&
      typeof i.pinMetersY === "number" &&
      Number.isFinite(i.pinMetersY)
  );

  let inBoundsCount = pinnedIssues.length;
  let matchPct = 100;

  if (building.ifcBoundsMeters && pinnedIssues.length > 0) {
    const b = building.ifcBoundsMeters;
    const padX = Math.max(25, (b.maxX - b.minX) * 0.25);
    const padY = Math.max(25, (b.maxY - b.minY) * 0.25);
    inBoundsCount = 0;
    for (const iss of pinnedIssues) {
      const x = iss.pinMetersX!;
      const y = iss.pinMetersY!;
      if (
        x >= b.minX - padX &&
        x <= b.maxX + padX &&
        y >= b.minY - padY &&
        y <= b.maxY + padY
      ) {
        inBoundsCount++;
      }
    }
    matchPct = Math.round((inBoundsCount / pinnedIssues.length) * 100);
  }

  if (expectedCoordMode !== packageCoordMode) {
    return {
      ...baseReport,
      ok: false,
      blockReason: "coord_mode_mismatch",
      pinnedCount: pinnedIssues.length,
      inBoundsCount,
      matchPct,
      errorMessageTh: `โหมดพิกัดไม่ตรงกัน: อาคารนี้ตั้งไว้เป็น "${expectedCoordMode}" แต่ไฟล์ .bimsync เป็น "${packageCoordMode}" กรุณา Export .ifc หรือ .bimsync ใหม่ด้วยระบบพิกัดเดียวกัน (หรือย้อนไปแก้ใน Step 1)`,
      errorMessageEn: `Coordinate mode mismatch: building expects "${expectedCoordMode}" but .bimsync package is "${packageCoordMode}". Re-export IFC or .bimsync with the same Coordinate Base (or update Step 1).`,
    };
  }

  if (pinnedIssues.length > 0 && matchPct < 50) {
    return {
      ...baseReport,
      ok: false,
      blockReason: "out_of_bounds",
      pinnedCount: pinnedIssues.length,
      inBoundsCount,
      matchPct,
      errorMessageTh: `พบหมุด Issue อยู่ในขอบเขตโมเดล .ifc เพียง ${inBoundsCount}/${pinnedIssues.length} (${matchPct}%) หมุดส่วนใหญ่หลุดนอกกรอบอาคาร กรุณาตรวจสอบ Coordinate Base ตอน Export .ifc และ .bimsync ให้ตรงกัน`,
      errorMessageEn: `Only ${inBoundsCount}/${pinnedIssues.length} (${matchPct}%) issue pins fall inside the .ifc model bounds. Re-export both IFC and .bimsync using matching Coordinate Base.`,
    };
  }

  return {
    ...baseReport,
    ok: true,
    blockReason: null,
    pinnedCount: pinnedIssues.length,
    inBoundsCount,
    matchPct,
    errorMessageTh: "",
    errorMessageEn: "",
  };
}
