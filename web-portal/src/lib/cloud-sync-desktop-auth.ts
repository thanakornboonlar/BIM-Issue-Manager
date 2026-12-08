import fs from "node:fs";
import path from "node:path";
import type { NextRequest } from "next/server";
import { normalizeEmail, type ProjectRole } from "./auth-rbac";
import { verifyPairingToken, type CloudStoreOptions } from "./cloud-sync-store";
import type { CloudSyncPackageItem } from "./cloud-sync-shared";
import {
  listCloudWorkspace,
  type CloudWorkspaceStoreOptions,
} from "./cloud-workspace-store";
import {
  authenticateDesktopSyncRequest,
  type DesktopAuthUserProfile,
  type VerifiedDesktopTokenResult,
} from "./desktop-auth-store";
import { isLocalDevFallbackAllowed, type MinimumProjectRole } from "./server-auth";
import { createServiceSupabase } from "./supabase";
import type { BuildingSetupState } from "./types";

export type CoordinateMode = BuildingSetupState["coordinateMode"];

export type EffectiveDesktopSyncRole = "SuperAdmin" | ProjectRole;

export interface DesktopBuildingStats {
  issueCount: number;
  lastSyncAtUtc: string | null;
}

export interface DesktopCatalogBuildingItem {
  id: string;
  buildingCode: string;
  buildingName: string;
  coordinateMode: CoordinateMode;
  modelCount: number;
  issueCount: number;
  lastSyncAtUtc: string | null;
}

export interface DesktopCatalogProjectItem {
  id: string;
  projectCode: string;
  projectName: string;
  status: string;
  effectiveRole: EffectiveDesktopSyncRole;
  canWrite: boolean;
  buildings: DesktopCatalogBuildingItem[];
}

export interface DesktopCatalogResult {
  ok: boolean;
  mode: "supabase" | "local_dev";
  status?: number;
  error?: string;
  projects: DesktopCatalogProjectItem[];
}

export type AuthorizeDesktopCloudSyncResult =
  | {
      ok: true;
      mode: "supabase" | "local_dev";
      authKind: "account" | "pairing";
      projectId: string;
      buildingId: string;
      projectCode: string;
      projectName: string;
      buildingCode: string;
      buildingName: string;
      coordinateMode: CoordinateMode;
      label: string;
      user: DesktopAuthUserProfile;
      verifiedActor: string;
      effectiveRole: EffectiveDesktopSyncRole;
      canWrite: boolean;
    }
  | {
      ok: false;
      status: number;
      error: string;
    };

export interface DesktopCloudAuthOptions
  extends CloudWorkspaceStoreOptions,
    CloudStoreOptions {
  desktopTokenOverride?: string;
  verifyDesktopTokenFn?: (
    token: string
  ) => Promise<VerifiedDesktopTokenResult | null>;
}

function resolveSupabase(options?: DesktopCloudAuthOptions) {
  if (options?.forceLocal) return null;
  if (options && "supabaseOverride" in options) {
    return options.supabaseOverride ?? null;
  }
  return createServiceSupabase();
}

function canUseLocalDevStore(options?: DesktopCloudAuthOptions): boolean {
  if (options?.forceLocal) return true;
  if (typeof options?.allowLocalFallbackOverride === "boolean") {
    return options.allowLocalFallbackOverride;
  }
  return isLocalDevFallbackAllowed();
}

function resolveDevStoreDir(overrideDir?: string): string {
  if (overrideDir && overrideDir.trim()) return overrideDir.trim();
  if (process.env.CLOUD_SYNC_DEV_DIR && process.env.CLOUD_SYNC_DEV_DIR.trim()) {
    return process.env.CLOUD_SYNC_DEV_DIR.trim();
  }
  return path.join(process.cwd(), ".cloud-sync-dev");
}

function parseSetupCoordinateMode(raw: unknown): CoordinateMode {
  if (raw && typeof raw === "object" && !Array.isArray(raw)) {
    return (raw as { coordinateMode?: unknown }).coordinateMode === "ProjectInternal"
      ? "ProjectInternal"
      : "Shared";
  }
  if (typeof raw === "string" && raw.trim()) {
    try {
      const parsed = JSON.parse(raw) as { coordinateMode?: unknown };
      return parsed?.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared";
    } catch {
      return "Shared";
    }
  }
  return "Shared";
}

function buildCanonicalLabel(
  explicitLabel: string | undefined,
  projectCode: string,
  buildingCode: string,
  buildingName: string,
  buildingId: string
): string {
  const cleanExplicit = (explicitLabel || "").trim();
  if (cleanExplicit) return cleanExplicit;
  if (projectCode && buildingCode) return `${projectCode} / ${buildingCode}`;
  if (buildingCode) return buildingCode;
  if (buildingName) return buildingName;
  return buildingId;
}

async function resolveBuildingMetadataFromStore(
  projectId: string,
  buildingId: string,
  user: DesktopAuthUserProfile,
  options?: DesktopCloudAuthOptions
): Promise<
  | {
      ok: true;
      mode: "supabase" | "local_dev";
      projectCode: string;
      projectName: string;
      buildingCode: string;
      buildingName: string;
      coordinateMode: CoordinateMode;
    }
  | {
      ok: false;
      status: number;
      error: string;
    }
> {
  const svc = resolveSupabase(options);
  if (svc) {
    const [projRes, bldRes] = await Promise.all([
      svc
        .from("projects")
        .select("id,project_code,project_name")
        .eq("id", projectId)
        .maybeSingle(),
      svc
        .from("buildings")
        .select("id,project_id,building_code,building_name,setup_state_json")
        .eq("id", buildingId)
        .eq("project_id", projectId)
        .maybeSingle(),
    ]);

    if (projRes.error) {
      return {
        ok: false,
        status: 502,
        error: `Failed to verify project metadata: ${projRes.error.message}`,
      };
    }
    if (bldRes.error) {
      return {
        ok: false,
        status: 502,
        error: `Failed to verify building metadata: ${bldRes.error.message}`,
      };
    }
    if (!projRes.data || !bldRes.data) {
      return {
        ok: false,
        status: 404,
        error: "Target project or building was not found.",
      };
    }

    return {
      ok: true,
      mode: "supabase",
      projectCode: String(projRes.data.project_code ?? ""),
      projectName: String(projRes.data.project_name ?? ""),
      buildingCode: String(bldRes.data.building_code ?? ""),
      buildingName: String(bldRes.data.building_name ?? ""),
      coordinateMode: parseSetupCoordinateMode(bldRes.data.setup_state_json),
    };
  }

  if (!canUseLocalDevStore(options)) {
    return {
      ok: false,
      status: 503,
      error: "Supabase cloud database is not configured.",
    };
  }

  const ws = await listCloudWorkspace(
    {
      userId: user.id,
      email: user.email,
      isSuperAdmin: user.isSuperAdmin,
    },
    options
  );
  if (!ws.ok) {
    return {
      ok: false,
      status: ws.status ?? 502,
      error: ws.error || "Failed to load cloud workspace.",
    };
  }

  const proj = ws.projects.find((p) => p.id === projectId);
  const bld = proj?.buildings.find((b) => b.id === buildingId);
  if (!proj || !bld) {
    return {
      ok: false,
      status: 404,
      error: "Target project or building was not found.",
    };
  }

  return {
    ok: true,
    mode: "local_dev",
    projectCode: proj.projectCode || "",
    projectName: proj.projectName || "",
    buildingCode: bld.buildingCode || "",
    buildingName: bld.buildingName || "",
    coordinateMode:
      bld.setupState?.coordinateMode === "ProjectInternal"
        ? "ProjectInternal"
        : "Shared",
  };
}

export async function authorizeDesktopCloudSync(
  req: Pick<NextRequest, "headers">,
  opts: {
    projectId?: string;
    buildingId?: string;
    minRole: MinimumProjectRole;
    rawPairingToken?: string;
    options?: DesktopCloudAuthOptions;
  }
): Promise<AuthorizeDesktopCloudSyncResult> {
  const cleanPairingToken = (opts.rawPairingToken || "").trim();
  let projectId = (opts.projectId || "").trim();
  let buildingId = (opts.buildingId || "").trim();
  let explicitLabel = "";
  let tokenMode: "supabase" | "local_dev" | undefined;

  if (cleanPairingToken) {
    const verified = await verifyPairingToken(
      cleanPairingToken,
      projectId || undefined,
      buildingId || undefined,
      opts.options
    );
    if (!verified) {
      return {
        ok: false,
        status: 401,
        error: "Invalid or revoked pairing token.",
      };
    }

    tokenMode = verified.mode;
    if (!projectId) projectId = verified.token.projectId;
    if (!buildingId) buildingId = verified.token.buildingId;
    explicitLabel = verified.token.label || "";
  }

  if (!projectId || !buildingId) {
    return {
      ok: false,
      status: 400,
      error: "projectId and buildingId are required.",
    };
  }

  const desktopAuth = await authenticateDesktopSyncRequest(req, {
    projectId,
    minRole: opts.minRole,
    desktopTokenOverride: opts.options?.desktopTokenOverride,
    verifyDesktopTokenFn: opts.options?.verifyDesktopTokenFn,
  });
  if (!desktopAuth.ok) {
    return {
      ok: false,
      status: desktopAuth.status,
      error: desktopAuth.error,
    };
  }

  const effectiveRole: EffectiveDesktopSyncRole = desktopAuth.user.isSuperAdmin
    ? "SuperAdmin"
    : desktopAuth.user.projectRoles.find((r) => r.projectId === projectId)?.role ??
      "Watcher";
  const canWrite = effectiveRole !== "Watcher";

  if (cleanPairingToken) {
    const meta = await resolveBuildingMetadataFromStore(
      projectId,
      buildingId,
      desktopAuth.user,
      opts.options
    );
    if (meta.ok) {
      return {
        ok: true,
        mode: meta.mode,
        authKind: "pairing",
        projectId,
        buildingId,
        projectCode: meta.projectCode,
        projectName: meta.projectName,
        buildingCode: meta.buildingCode,
        buildingName: meta.buildingName,
        coordinateMode: meta.coordinateMode,
        label: buildCanonicalLabel(
          explicitLabel,
          meta.projectCode,
          meta.buildingCode,
          meta.buildingName,
          buildingId
        ),
        user: desktopAuth.user,
        verifiedActor: desktopAuth.verifiedActor,
        effectiveRole,
        canWrite,
      };
    }

    // Legacy pairing tokens in tests or minimal relays may exist without a project/building catalog entry.
    return {
      ok: true,
      mode: tokenMode ?? (resolveSupabase(opts.options) ? "supabase" : "local_dev"),
      authKind: "pairing",
      projectId,
      buildingId,
      projectCode: "",
      projectName: "",
      buildingCode: "",
      buildingName: "",
      coordinateMode: "Shared",
      label: buildCanonicalLabel(explicitLabel, "", "", "", buildingId),
      user: desktopAuth.user,
      verifiedActor: desktopAuth.verifiedActor,
      effectiveRole,
      canWrite,
    };
  }

  const meta = await resolveBuildingMetadataFromStore(
    projectId,
    buildingId,
    desktopAuth.user,
    opts.options
  );
  if (!meta.ok) {
    return meta;
  }

  return {
    ok: true,
    mode: meta.mode,
    authKind: "account",
    projectId,
    buildingId,
    projectCode: meta.projectCode,
    projectName: meta.projectName,
    buildingCode: meta.buildingCode,
    buildingName: meta.buildingName,
    coordinateMode: meta.coordinateMode,
    label: buildCanonicalLabel(
      "",
      meta.projectCode,
      meta.buildingCode,
      meta.buildingName,
      buildingId
    ),
    user: desktopAuth.user,
    verifiedActor: desktopAuth.verifiedActor,
    effectiveRole,
    canWrite,
  };
}

async function loadLatestBuildingStats(
  projectIds: string[],
  options?: DesktopCloudAuthOptions
): Promise<Map<string, DesktopBuildingStats>> {
  const stats = new Map<string, DesktopBuildingStats>();
  if (projectIds.length === 0) return stats;

  const svc = resolveSupabase(options);
  if (svc) {
    try {
      const { data: snapRows, error: snapErr } = await svc
        .from("cloud_building_issue_snapshots")
        .select("building_id,issue_summary_json,updated_at_utc")
        .in("project_id", projectIds)
        .limit(500);

      if (!snapErr && Array.isArray(snapRows)) {
        for (const row of snapRows) {
          const bId = String(row.building_id ?? "").trim();
          if (!bId || stats.has(bId)) continue;
          const summary = (row.issue_summary_json ?? {}) as {
            totalIssues?: number;
            lastSyncUtc?: string | null;
          };
          stats.set(bId, {
            issueCount: Number(summary.totalIssues ?? 0) || 0,
            lastSyncAtUtc:
              (summary.lastSyncUtc ? String(summary.lastSyncUtc) : null) ??
              (row.updated_at_utc ? String(row.updated_at_utc) : null),
          });
        }
      }

      const { data, error } = await svc
        .from("cloud_sync_packages")
        .select("building_id,issue_count,created_at_utc")
        .in("project_id", projectIds)
        .order("created_at_utc", { ascending: false })
        .limit(500);

      if (!error && Array.isArray(data)) {
        for (const row of data) {
          const bId = String(row.building_id ?? "").trim();
          if (!bId || stats.has(bId)) continue;
          stats.set(bId, {
            issueCount: Number(row.issue_count ?? 0) || 0,
            lastSyncAtUtc: row.created_at_utc ? String(row.created_at_utc) : null,
          });
        }
      }
    } catch {
      // Non-fatal: catalog still lists projects and buildings without stats
    }
    return stats;
  }

  if (canUseLocalDevStore(options)) {
    try {
      const syncStatePath = path.join(
        resolveDevStoreDir(options?.devDir),
        "cloud-sync-state.json"
      );
      if (fs.existsSync(syncStatePath)) {
        const parsed = JSON.parse(
          fs.readFileSync(syncStatePath, "utf8")
        ) as { packages?: CloudSyncPackageItem[] };
        const allowed = new Set(projectIds);
        const ordered = (Array.isArray(parsed.packages) ? parsed.packages : [])
          .filter((p) => p && allowed.has(p.projectId))
          .sort((a, b) =>
            String(b.createdAtUtc || "").localeCompare(String(a.createdAtUtc || ""))
          );
        for (const pkg of ordered) {
          if (!pkg.buildingId || stats.has(pkg.buildingId)) continue;
          stats.set(pkg.buildingId, {
            issueCount: Number(pkg.issueCount ?? 0) || 0,
            lastSyncAtUtc: pkg.createdAtUtc || null,
          });
        }
      }
    } catch {
      // Non-fatal
    }
  }

  return stats;
}

export async function buildDesktopCloudCatalog(
  user: DesktopAuthUserProfile,
  options?: DesktopCloudAuthOptions
): Promise<DesktopCatalogResult> {
  const ws = await listCloudWorkspace(
    {
      userId: user.id,
      email: user.email,
      isSuperAdmin: user.isSuperAdmin,
    },
    options
  );
  if (!ws.ok) {
    return {
      ok: false,
      mode: ws.mode,
      status: ws.status ?? 502,
      error: ws.error || "Failed to load cloud projects.",
      projects: [],
    };
  }

  const projectIds = ws.projects.map((p) => p.id);
  const statsByBuilding = await loadLatestBuildingStats(projectIds, options);
  const cleanEmail = normalizeEmail(user.email || "");
  const cleanUserId = (user.id || "").trim();

  const projects: DesktopCatalogProjectItem[] = ws.projects.map((proj) => {
    let effectiveRole: EffectiveDesktopSyncRole = "Watcher";
    if (user.isSuperAdmin) {
      effectiveRole = "SuperAdmin";
    } else {
      const memberMatch = ws.projectMembers.find(
        (m) =>
          m.projectId === proj.id &&
          ((cleanUserId && m.userId === cleanUserId) ||
            (cleanEmail && normalizeEmail(m.email) === cleanEmail))
      );
      if (memberMatch) {
        effectiveRole = memberMatch.role;
      } else {
        const tokenRole = user.projectRoles.find((r) => r.projectId === proj.id)?.role;
        if (tokenRole) {
          effectiveRole = tokenRole;
        }
      }
    }

    return {
      id: proj.id,
      projectCode: proj.projectCode,
      projectName: proj.projectName,
      status: proj.status,
      effectiveRole,
      canWrite: effectiveRole !== "Watcher",
      buildings: (proj.buildings || []).map((bld) => {
        const bStats = statsByBuilding.get(bld.id);
        return {
          id: bld.id,
          buildingCode: bld.buildingCode,
          buildingName: bld.buildingName,
          coordinateMode:
            bld.setupState?.coordinateMode === "ProjectInternal"
              ? "ProjectInternal"
              : "Shared",
          modelCount: Array.isArray(bld.federatedModels)
            ? bld.federatedModels.length
            : 0,
          issueCount: bStats?.issueCount ?? 0,
          lastSyncAtUtc: bStats?.lastSyncAtUtc ?? null,
        };
      }),
    };
  });

  return {
    ok: true,
    mode: ws.mode,
    projects,
  };
}
