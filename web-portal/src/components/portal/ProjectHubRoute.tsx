"use client";

import { ProjectHubPanel } from "@/components/ProjectHubPanel";
import { usePortal } from "@/components/portal/PortalProvider";
import { PortalRouteState } from "./PortalRouteState";

export function ProjectHubRoute() {
  const {
    lang,
    isReadOnly,
    guestToken,
    openProject,
    setMembersModalOpen,
    setMembersModalProjectId,
    accessibleProjects,
    activeProject,
    userRoleByProject,
    effectiveCanCreateProject,
    updateProject,
    persistProjectToCloud,
    handleCreateProject,
    handleDeleteProject,
  } = usePortal();
  if (guestToken && accessibleProjects.length === 0) return <PortalRouteState kind="project" />;
  return (
    <ProjectHubPanel
      lang={lang}
      isReadOnly={isReadOnly}
      canCreateProject={effectiveCanCreateProject}
      userRoleByProject={userRoleByProject}
      projects={accessibleProjects}
      activeProjectId={activeProject?.id ?? ""}
      onSelectProject={openProject}
      onCreateProject={handleCreateProject}
      onUpdateProject={(projId, patch) => {
        updateProject(projId, (p) => ({ ...p, ...patch }));
        void persistProjectToCloud(projId, patch);
      }}
      onDeleteProject={handleDeleteProject}
      onOpenMembers={(projId) => {
        setMembersModalProjectId(projId);
        setMembersModalOpen(true);
      }}
    />
  );
}
