"use client";

import React, { useEffect, useState } from "react";
import dynamic from "next/dynamic";
import { usePortal } from "@/components/portal/PortalProvider";
import { buildBuildingTabUrl, resolveBuildingRouteTab } from "@/lib/portal-routes";
import { BuildingWorkspaceProvider } from "./BuildingWorkspaceProvider";
import { PortalRouteState } from "@/components/portal/PortalRouteState";

const Building3dWorkspace = dynamic(() => import("./Building3dWorkspace").then((mod) => mod.Building3dWorkspace), {
  ssr: false,
  loading: () => <p role="status" className="p-4 text-sm">Loading 3D workspace…</p>,
});

export function BuildingRouteLayout({ children }: { children: React.ReactNode }) {
  const { activeProject, activeBuilding } = usePortal();
  if (!activeProject || !activeBuilding) return <PortalRouteState kind="building" />;
  return (
    <BuildingRouteContent key={activeProject.id + ":" + activeBuilding.id} projectId={activeProject.id} buildingId={activeBuilding.id}>
      {children}
    </BuildingRouteContent>
  );
}

function BuildingRouteContent({ children, projectId, buildingId }: { children: React.ReactNode; projectId: string; buildingId: string }) {
  const { activeBuildingGates, routeTab, isProjectAdmin, linkContext, router, search, isTH, showActionToast } = usePortal();
  const unlocked = Boolean(activeBuildingGates?.isWorkspaceUnlocked);
  const restricted = !isProjectAdmin && (routeTab === "sync" || (unlocked && routeTab === "settings"));
  const tab = resolveBuildingRouteTab(routeTab, unlocked, isProjectAdmin);
  const target = routeTab === tab ? null : buildBuildingTabUrl(projectId, buildingId, tab, {
    ...linkContext, issue: search.get("issue"),
  });
  const is3d = !target && routeTab === "3d";
  const [hasOpened3d, setHasOpened3d] = useState(is3d);
  useEffect(() => {
    if (is3d) setHasOpened3d(true);
  }, [is3d]);
  useEffect(() => {
    if (!target) return;
    if (restricted || !unlocked) {
      showActionToast(!unlocked
        ? (isTH ? "ตั้งค่าอาคารให้ครบก่อนเปิด Workspace" : "Complete building setup to open the workspace.")
        : (isTH ? "หน้านี้ใช้ได้เฉพาะผู้ดูแลโครงการ" : "This view requires a project administrator."));
    }
    router.replace(target, { scroll: false });
  }, [target, restricted, unlocked, router, showActionToast, isTH]);

  return (
    <BuildingWorkspaceProvider>
      {(hasOpened3d || is3d) && (
        <div data-active-3d-workspace={is3d || undefined} className={is3d ? "flex min-h-0 flex-1 flex-col print:hidden" : "hidden print:hidden"} aria-hidden={!is3d}>
          <Building3dWorkspace isActive={is3d} />
        </div>
      )}
      {!target && children}
    </BuildingWorkspaceProvider>
  );
}
