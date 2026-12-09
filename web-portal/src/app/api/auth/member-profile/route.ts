import { NextRequest, NextResponse } from "next/server";
import {
  DEFAULT_USER_NOTIF_PREFS,
  isBuiltInSuperAdminEmail,
  normalizeEmail,
  parseTeamMemberJsonList,
  parseUserProfileMetadata,
  sanitizeProfilePatchInput,
  upsertTeamMemberProfile,
  type TeamMemberProfileEntry,
} from "@/lib/auth-rbac";
import { authenticateWebRequest } from "@/lib/server-auth";
import { createServiceSupabase } from "@/lib/supabase";
import {
  loadCloudTeamDirectory,
  loadKnownDepartmentsForUser,
  updateCloudTeamDirectory,
  type CloudTeamDirectory,
} from "@/lib/cloud-team-directory";
import { appendCustomRolePreset } from "@/lib/role-presets";

export const dynamic = "force-dynamic";

const NO_STORE_HEADERS = { "Cache-Control": "no-store, max-age=0" };

async function resolveTargetUserIdForEmail(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  email: string,
  hintedUserId?: string | null
): Promise<string | null> {
  const cleanUid = (hintedUserId ?? "").trim();
  if (cleanUid) {
    try {
      const { data } = await supabase.auth.admin.getUserById(cleanUid);
      if (data?.user && normalizeEmail(data.user.email ?? "") === email) {
        return data.user.id;
      }
    } catch {
      // fall through to DB lookup
    }
  }

  try {
    const { data: rows } = await supabase
      .from("project_members")
      .select("user_id")
      .ilike("email", email)
      .not("user_id", "is", null)
      .limit(1);
    const uid = rows?.[0]?.user_id ? String(rows[0].user_id).trim() : "";
    if (uid) return uid;
  } catch {
    // ignore
  }

  try {
    const { data: adminRows } = await supabase
      .from("app_admins")
      .select("user_id")
      .ilike("email", email)
      .not("user_id", "is", null)
      .limit(1);
    const uid = adminRows?.[0]?.user_id ? String(adminRows[0].user_id).trim() : "";
    if (uid) return uid;
  } catch {
    // ignore
  }

  return null;
}

async function isTargetSuperAdminInDb(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  email: string,
  targetUserId?: string | null
): Promise<boolean> {
  if (isBuiltInSuperAdminEmail(email)) return true;
  try {
    const { data: byEmail } = await supabase
      .from("app_admins")
      .select("id")
      .ilike("email", email)
      .limit(1);
    if ((byEmail ?? []).length > 0) return true;
  } catch {
    // ignore
  }
  const cleanUid = (targetUserId ?? "").trim();
  if (cleanUid) {
    try {
      const { data: byUid } = await supabase
        .from("app_admins")
        .select("id")
        .eq("user_id", cleanUid)
        .limit(1);
      if ((byUid ?? []).length > 0) return true;
    } catch {
      // ignore
    }
  }
  return false;
}

async function isEmailMemberOfProject(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  projectId: string,
  email: string
): Promise<boolean> {
  if (!projectId || !email) return false;
  try {
    const { data } = await supabase
      .from("project_members")
      .select("id")
      .eq("project_id", projectId)
      .ilike("email", email)
      .limit(1);
    return (data ?? []).length > 0;
  } catch {
    return false;
  }
}

async function findPreconfiguredMemberFromProjects(
  supabase: NonNullable<ReturnType<typeof createServiceSupabase>>,
  email: string,
  projectId?: string
): Promise<TeamMemberProfileEntry | null> {
  const cleanProjId = (projectId ?? "").trim();
  if (cleanProjId) {
    try {
      const { data } = await supabase
        .from("projects")
        .select("team_members_json")
        .eq("id", cleanProjId)
        .maybeSingle();
      const hit = parseTeamMemberJsonList(data?.team_members_json).find(
        (m) => normalizeEmail(m.email) === email
      );
      if (hit) return hit;
    } catch {
      // ignore
    }
  }

  try {
    const { data: memRows } = await supabase
      .from("project_members")
      .select("project_id")
      .ilike("email", email)
      .limit(10);
    const projIds = Array.from(
      new Set((memRows ?? []).map((r) => String(r.project_id ?? "")).filter(Boolean))
    );
    if (projIds.length === 0) return null;
    const { data: projRows } = await supabase
      .from("projects")
      .select("team_members_json")
      .in("id", projIds);
    for (const pr of projRows ?? []) {
      const hit = parseTeamMemberJsonList(pr.team_members_json).find(
        (m) => normalizeEmail(m.email) === email
      );
      if (hit) return hit;
    }
  } catch {
    // ignore
  }

  return null;
}

export async function GET(req: NextRequest) {
  const sp = req.nextUrl.searchParams;
  const email = normalizeEmail(sp.get("email") ?? "");
  const hintedUserId = (sp.get("userId") ?? "").trim() || null;
  const projectId = (sp.get("projectId") ?? "").trim();

  const auth = await authenticateWebRequest(
    req,
    projectId ? { projectId, minRole: "admin" } : undefined
  );
  if (!auth.ok) {
    return NextResponse.json(
      { error: auth.error },
      { status: auth.status, headers: NO_STORE_HEADERS }
    );
  }

  const isActorSuperAdmin = Boolean(auth.user.isSuperAdmin);
  if (!isActorSuperAdmin && (!projectId || auth.user.projectRole !== "TeamAdmin")) {
    return NextResponse.json(
      { error: "TeamAdmin or SuperAdmin role is required to manage member profiles." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }

  if (!email || !email.includes("@")) {
    return NextResponse.json(
      { error: "Valid member email is required." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  if (auth.mode === "local_dev") {
    if (!isActorSuperAdmin && isBuiltInSuperAdminEmail(email)) {
      return NextResponse.json(
        { error: "TeamAdmin cannot view or edit a Super Admin's profile." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
    return NextResponse.json(
      {
        ok: true,
        mode: "local_dev",
        status: hintedUserId ? "Active" : "Invited",
        targetUserId: hintedUserId,
        email,
        profile: {
          displayName: email.split("@")[0] || email,
          jobRole: "",
          company: "",
          avatarTone: "brand",
          defaultLang: "th",
          notifPrefs: { ...DEFAULT_USER_NOTIF_PREFS },
        },
      },
      { headers: NO_STORE_HEADERS }
    );
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json(
      { error: "Supabase service client unavailable." },
      { status: 503, headers: NO_STORE_HEADERS }
    );
  }

  const targetUserId = await resolveTargetUserIdForEmail(supabase, email, hintedUserId);
  if (!isActorSuperAdmin) {
    const targetIsSuper = await isTargetSuperAdminInDb(supabase, email, targetUserId);
    if (targetIsSuper) {
      return NextResponse.json(
        { error: "TeamAdmin cannot view or edit a Super Admin's profile." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
    const belongsToProject = await isEmailMemberOfProject(supabase, projectId, email);
    if (!belongsToProject) {
      return NextResponse.json(
        { error: "TeamAdmin can only edit profiles of members within their project." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
  }
  const preconfigured = await findPreconfiguredMemberFromProjects(supabase, email, projectId);

  if (targetUserId) {
    const { data: userData, error: userErr } = await supabase.auth.admin.getUserById(targetUserId);
    if (!userErr && userData?.user) {
      const parsed = parseUserProfileMetadata(
        userData.user.user_metadata as Record<string, unknown> | undefined
      );
      return NextResponse.json(
        {
          ok: true,
          mode: "supabase",
          status: "Active" as const,
          targetUserId,
          email,
          profile: {
            displayName:
              parsed.displayName || preconfigured?.displayName || email.split("@")[0] || email,
            jobRole: parsed.jobRole || (preconfigured?.role && preconfigured.role !== "BIM Member" ? preconfigured.role : ""),
            company: parsed.company || preconfigured?.department || "",
            avatarTone: parsed.avatarTone,
            defaultLang: parsed.defaultLang,
            notifPrefs: parsed.notifPrefs,
          },
        },
        { headers: NO_STORE_HEADERS }
      );
    }
  }

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      status: "Invited" as const,
      targetUserId: null,
      email,
      profile: {
        displayName: preconfigured?.displayName || email.split("@")[0] || email,
        jobRole:
          preconfigured?.role && preconfigured.role !== "BIM Member" ? preconfigured.role : "",
        company: preconfigured?.department || "",
        avatarTone: "brand" as const,
        defaultLang: "th" as const,
        notifPrefs: { ...DEFAULT_USER_NOTIF_PREFS },
      },
    },
    { headers: NO_STORE_HEADERS }
  );
}

export async function PATCH(req: NextRequest) {
  let body: Record<string, unknown>;
  try {
    const parsed = await req.json();
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return NextResponse.json(
        { error: "Invalid JSON body." },
        { status: 400, headers: NO_STORE_HEADERS }
      );
    }
    body = parsed as Record<string, unknown>;
  } catch {
    return NextResponse.json(
      { error: "Invalid JSON body." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  const hintedUserId = typeof body.userId === "string" ? body.userId.trim() || null : null;
  const projectId = typeof body.projectId === "string" ? body.projectId.trim() : "";

  const auth = await authenticateWebRequest(
    req,
    projectId ? { projectId, minRole: "admin" } : undefined
  );
  if (!auth.ok) {
    return NextResponse.json(
      { error: auth.error },
      { status: auth.status, headers: NO_STORE_HEADERS }
    );
  }

  const isActorSuperAdmin = Boolean(auth.user.isSuperAdmin);
  if (!isActorSuperAdmin && (!projectId || auth.user.projectRole !== "TeamAdmin")) {
    return NextResponse.json(
      { error: "TeamAdmin or SuperAdmin role is required to edit member profiles." },
      { status: 403, headers: NO_STORE_HEADERS }
    );
  }

  const email = normalizeEmail(String(body.email ?? ""));
  if (!email || !email.includes("@")) {
    return NextResponse.json(
      { error: "Valid target member email is required." },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  const sanitized = sanitizeProfilePatchInput(body);
  if (!sanitized.ok) {
    return NextResponse.json(
      { error: sanitized.error },
      { status: 400, headers: NO_STORE_HEADERS }
    );
  }

  const profile = sanitized.data;

  if (auth.mode === "local_dev") {
    if (!isActorSuperAdmin && isBuiltInSuperAdminEmail(email)) {
      return NextResponse.json(
        { error: "TeamAdmin cannot modify role, remove, or edit the profile of a Super Admin." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
    return NextResponse.json(
      {
        ok: true,
        mode: "local_dev",
        status: hintedUserId ? "Active" : "Invited",
        targetUserId: hintedUserId,
        email,
        profile,
      },
      { headers: NO_STORE_HEADERS }
    );
  }

  const supabase = createServiceSupabase();
  if (!supabase) {
    return NextResponse.json(
      { error: "Supabase service client unavailable." },
      { status: 503, headers: NO_STORE_HEADERS }
    );
  }

  const targetUserId = await resolveTargetUserIdForEmail(supabase, email, hintedUserId);
  if (!isActorSuperAdmin) {
    const targetIsSuper = await isTargetSuperAdminInDb(supabase, email, targetUserId);
    if (targetIsSuper) {
      return NextResponse.json(
        { error: "TeamAdmin cannot modify role, remove, or edit the profile of a Super Admin." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
    const belongsToProject = await isEmailMemberOfProject(supabase, projectId, email);
    if (!belongsToProject) {
      return NextResponse.json(
        { error: "TeamAdmin can only edit profiles of members within their project." },
        { status: 403, headers: NO_STORE_HEADERS }
      );
    }
  }
  let resolvedStatus: "Active" | "Invited" = "Invited";

  if (targetUserId) {
    const { data: existingData, error: fetchErr } = await supabase.auth.admin.getUserById(
      targetUserId
    );
    if (fetchErr || !existingData?.user) {
      return NextResponse.json(
        { error: fetchErr?.message ?? "Failed to load target user record." },
        { status: 502, headers: NO_STORE_HEADERS }
      );
    }

    const existingMeta =
      existingData.user.user_metadata &&
      typeof existingData.user.user_metadata === "object" &&
      !Array.isArray(existingData.user.user_metadata)
        ? existingData.user.user_metadata
        : {};

    resolvedStatus = "Active";

    // Only Super Admins (or the user themselves) may overwrite global auth user_metadata or app_admins;
    // a TeamAdmin scoped to one project updates project_members and projects.team_members_json below.
    if (isActorSuperAdmin || targetUserId === auth.user.id) {
      const nextMeta = {
        ...existingMeta,
        bim_display_name: profile.displayName,
        full_name: profile.displayName,
        job_role: profile.jobRole,
        company: profile.company,
        avatar_tone: profile.avatarTone,
        default_lang: profile.defaultLang,
        notif_prefs: profile.notifPrefs,
      };

      const { error: updateErr } = await supabase.auth.admin.updateUserById(targetUserId, {
        user_metadata: nextMeta,
      });

      if (updateErr) {
        return NextResponse.json(
          { error: `Failed to save member profile: ${updateErr.message}` },
          { status: 502, headers: NO_STORE_HEADERS }
        );
      }

      try {
        await supabase
          .from("app_admins")
          .update({ display_name: profile.displayName })
          .eq("user_id", targetUserId);
      } catch {
        // non-fatal
      }
    }
  }

  if (isActorSuperAdmin) {
    try {
      await supabase
        .from("app_admins")
        .update({ display_name: profile.displayName })
        .ilike("email", email);
    } catch {
      // non-fatal
    }
  }

  // Sync displayName / jobRole / company into projects.team_members_json (all projects for Super Admin, or scoped projectId for TeamAdmin)
  try {
    let memQuery = supabase
      .from("project_members")
      .select("project_id, role")
      .ilike("email", email);
    if (!isActorSuperAdmin && projectId) {
      memQuery = memQuery.eq("project_id", projectId);
    }
    const { data: memRows } = await memQuery;

    const roleByProjId = new Map<string, string>();
    for (const r of memRows ?? []) {
      const pid = String(r.project_id ?? "");
      if (pid) roleByProjId.set(pid, String(r.role ?? "Assignee"));
    }
    if (projectId && !roleByProjId.has(projectId)) {
      roleByProjId.set(projectId, "Assignee");
    }

    const projIds = isActorSuperAdmin
      ? Array.from(roleByProjId.keys())
      : projectId
        ? [projectId]
        : [];
    if (projIds.length > 0) {
      const { data: projRows } = await supabase
        .from("projects")
        .select("id, team_members_json")
        .in("id", projIds);

      for (const pr of projRows ?? []) {
        const pid = String(pr.id);
        const curTeam = parseTeamMemberJsonList(pr.team_members_json);
        const nextTeam = upsertTeamMemberProfile(curTeam, {
          email,
          displayName: profile.displayName,
          jobRole: profile.jobRole,
          company: profile.company,
          isAdmin: roleByProjId.get(pid) === "TeamAdmin",
        });
        await supabase
          .from("projects")
          .update({ team_members_json: nextTeam })
          .eq("id", pid);
      }
    }
  } catch {
    // non-fatal project team_members_json sync
  }

  // Persist the saved profile name on project_members.display_name so the Web Portal @Mention picker,
  // activity actors and assignee pickers follow the database profile instead of the stale `.bimsync`
  // team snapshot name. Best-effort: the column arrives with migration 012.
  try {
    let memberNameQuery = supabase
      .from("project_members")
      .update({ display_name: profile.displayName })
      .ilike("email", email);
    if (!isActorSuperAdmin && projectId) {
      memberNameQuery = memberNameQuery.eq("project_id", projectId);
    }
    await memberNameQuery;
  } catch {
    // non-fatal member display_name sync
  }

  let updatedDirectory: CloudTeamDirectory | null = null;
  if (
    projectId &&
    body.projectDirectory &&
    typeof body.projectDirectory === "object" &&
    !Array.isArray(body.projectDirectory)
  ) {
    const dir = body.projectDirectory as Record<string, unknown>;
    const directoryRole =
      typeof dir.directoryRole === "string" ? dir.directoryRole.trim().slice(0, 180) : undefined;
    const department =
      typeof dir.department === "string" ? dir.department.trim().slice(0, 180) : undefined;
    const disciplineCode =
      typeof dir.disciplineCode === "string"
        ? dir.disciplineCode.trim().toUpperCase().slice(0, 32)
        : undefined;
    const saveAsPreset = dir.saveAsPreset === true;

    if (
      directoryRole !== undefined ||
      department !== undefined ||
      disciplineCode !== undefined
    ) {
      try {
        const curDir = await loadCloudTeamDirectory(supabase, projectId, true);
        if (curDir?.schemaReady) {
          const nextPresets =
            saveAsPreset && directoryRole
              ? appendCustomRolePreset(curDir.rolePresets, {
                  role: directoryRole,
                  department: department ?? "",
                  code: disciplineCode ?? "",
                })
              : undefined;
          const saveRes = await updateCloudTeamDirectory(supabase, projectId, {
            members: [
              {
                email,
                displayName: profile.displayName,
                directoryRole,
                department,
                disciplineCode,
              },
            ],
            rolePresets: nextPresets,
          });
          if (saveRes === "saved") {
            updatedDirectory = await loadCloudTeamDirectory(supabase, projectId, true);
            if (updatedDirectory) {
              const knownDepartments = await loadKnownDepartmentsForUser(
                supabase,
                auth.user.email,
                isActorSuperAdmin
              );
              if (knownDepartments.length > 0) {
                updatedDirectory.knownDepartments = knownDepartments;
              }
            }
          }
        }
      } catch (err) {
        return NextResponse.json(
          {
            error:
              err instanceof Error
                ? err.message
                : "Failed to save project team directory.",
          },
          { status: 502, headers: NO_STORE_HEADERS }
        );
      }
    }
  }

  return NextResponse.json(
    {
      ok: true,
      mode: "supabase",
      status: resolvedStatus,
      targetUserId,
      email,
      profile,
      ...(updatedDirectory ? { directory: updatedDirectory } : {}),
    },
    { headers: NO_STORE_HEADERS }
  );
}
