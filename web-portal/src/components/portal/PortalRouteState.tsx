"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import Link from "next/link";
import { usePortal } from "./PortalProvider";
import { buildProjectsUrl } from "@/lib/portal-routes";

export function PortalRouteState({ kind }: { kind: "project" | "building" }) {
  const { cloudWorkspaceStatus, guestToken, guestLoading, retryGuestWorkspace, isTH, linkContext, loadCloudWorkspaceNow } = usePortal();
  const error = cloudWorkspaceStatus === "error";
  const loading = guestToken ? guestLoading : cloudWorkspaceStatus === "loading" || cloudWorkspaceStatus === "idle";
  const message = loading ? (isTH ? "กำลังโหลดข้อมูลโครงการ…" : "Loading the project…")
    : error ? (isTH ? "โหลดข้อมูลโครงการไม่สำเร็จ" : "Could not load the project")
      : kind === "building" ? (isTH ? "ไม่พบอาคารหรือคุณไม่มีสิทธิ์เข้าถึง" : "Building unavailable")
        : (isTH ? "ไม่พบโครงการหรือคุณไม่มีสิทธิ์เข้าถึง" : "Project unavailable");
  return (
    <section className="mx-auto my-10 w-full max-w-md rounded-lg border border-bim-line bg-bim-surface p-5 text-sm text-bim-ink">
      <p role="status">{message}</p>
      {!loading && (
        <div className="mt-3 flex items-center gap-3">
          {(error || guestToken) && <RichTooltip layout="contents" title={isTH ? "ลองใหม่" : "Try again"}
            description={isTH ? "ลองโหลด Workspace ของหน้านี้อีกครั้ง" : "Retry loading the workspace for this page."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button type="button" className="h-9 cursor-pointer rounded-md bg-bim-brand px-3 text-white focus-visible:ring-2 focus-visible:ring-bim-brand" onClick={() => guestToken ? retryGuestWorkspace() : void loadCloudWorkspaceNow()}>{isTH ? "ลองใหม่" : "Try again"}</button>
          </RichTooltip>}
          <Link className="cursor-pointer font-semibold text-bim-brandDark hover:underline focus-visible:ring-2 focus-visible:ring-bim-brand" href={buildProjectsUrl(linkContext)}>{isTH ? "กลับไปหน้าโครงการ" : "Back to projects"}</Link>
        </div>
      )}
    </section>
  );
}
