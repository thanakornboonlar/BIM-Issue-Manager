export type WorkspaceRouteTab = "3d" | "report" | "sync" | "settings";

export type PortalLinkContext = { mode?: string | null; token?: string | null };
type BuildingLinkContext = PortalLinkContext & { issue?: string | null };
type Search = URLSearchParams | Record<string, string | string[] | undefined>;

export function isWorkspaceRouteTab(value?: string | null): value is WorkspaceRouteTab {
  return value === "3d" || value === "report" || value === "sync" || value === "settings";
}

export function resolveBuildingRouteTab(
  requested: WorkspaceRouteTab | null,
  unlocked: boolean,
  isAdmin: boolean
): WorkspaceRouteTab {
  if (!unlocked) return "settings";
  if (!requested || (!isAdmin && (requested === "settings" || requested === "sync"))) return "3d";
  return requested;
}

export function mapLegacyTabToRouteTab(tab?: string | null): WorkspaceRouteTab {
  switch (tab?.trim().toLowerCase()) {
    case "report": return "report";
    case "sync": return "sync";
    case "settings":
    case "setup": return "settings";
    default: return "3d";
  }
}

function pathSegment(value: string): string {
  const clean = value.trim();
  return !clean || clean === "." || clean === ".." ? "" : encodeURIComponent(clean);
}

function withContext(path: string, options: BuildingLinkContext = {}): string {
  const params = new URLSearchParams();
  if (options.issue?.trim()) params.set("issue", options.issue.trim());
  if (options.mode === "view") {
    params.set("mode", "view");
    if (options.token?.trim()) params.set("token", options.token.trim());
  }
  return params.size ? `${path}?${params}` : path;
}

export function buildProjectsUrl(options?: PortalLinkContext): string {
  return withContext("/projects", options);
}

export function buildProjectUrl(projectId: string, options?: PortalLinkContext): string {
  const id = pathSegment(projectId);
  return withContext(id ? `/projects/${id}` : "/projects", options);
}

export function buildBuildingTabUrl(
  projectId: string,
  buildingId: string,
  tab: WorkspaceRouteTab = "3d",
  options?: BuildingLinkContext
): string {
  const project = pathSegment(projectId);
  const building = pathSegment(buildingId);
  return project && building
    ? withContext(`/projects/${project}/buildings/${building}/${tab}`, options)
    : buildProjectUrl(projectId, options);
}

export function resolveLegacyRootRedirect(search: Search): string {
  const get = (key: string) => {
    if (search instanceof URLSearchParams) return search.get(key);
    const value = search[key];
    return Array.isArray(value) ? value[0] : value;
  };
  const project = get("project")?.trim();
  const building = get("building")?.trim();
  const options = { mode: get("mode"), token: get("token"), issue: get("issue") };
  if (project && building) return buildBuildingTabUrl(project, building, mapLegacyTabToRouteTab(get("tab")), options);
  return project
    ? withContext(buildProjectUrl(project), options)
    : withContext("/projects", options);
}

function isSafeReturnPath(value: string): boolean {
  // Only the path can change the request origin. Keep encoded query values intact.
  const path = value.split(/[?#]/, 1)[0];
  if (!path.startsWith("/") || path.startsWith("//") || /[\\\u0000-\u001f\u007f]/.test(value)) return false;
  let decoded = path;
  while (/%(?:25|2f|5c|0[0-9a-f]|1[0-9a-f]|7f)/i.test(decoded)) {
    try {
      const next = decodeURIComponent(decoded);
      if (next === decoded) break;
      decoded = next;
    } catch {
      return false;
    }
    if (decoded.startsWith("//") || /[\\\u0000-\u001f\u007f]/.test(decoded)) return false;
  }
  return true;
}

export function sanitizeReturnPath(candidate: string | null | undefined, fallback = "/"): string {
  const value = candidate?.trim() ?? "";
  if (isSafeReturnPath(value)) return value;
  return isSafeReturnPath(fallback) ? fallback : "/";
}
