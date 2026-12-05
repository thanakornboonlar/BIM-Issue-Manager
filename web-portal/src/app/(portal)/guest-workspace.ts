"use server";

import { loadGuestProject } from "@/lib/cloud-workspace-store";

export async function getGuestWorkspace(projectId: string, token: string) {
  if (typeof projectId !== "string" || typeof token !== "string") return null;
  return loadGuestProject(projectId, token);
}
