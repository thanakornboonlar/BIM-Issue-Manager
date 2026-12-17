import { NextRequest, NextResponse } from "next/server";
import { authorizeDesktopCloudSync } from "@/lib/cloud-sync-desktop-auth";
import { DIRECT_MEDIA_PACKAGE_ID } from "@/lib/cloud-direct-store";
import { isIssueWorkspaceId } from "@/lib/cloud-issues-store";
import {
  buildContentAddressedMediaR2Key,
  createR2PresignedUrl,
  isR2Configured,
  sanitizeR2Segment,
  signUploadReceipt,
  verifyR2ObjectExists,
} from "@/lib/r2-storage";
import { authenticateWebRequest, extractBearerToken } from "@/lib/server-auth";

export const dynamic = "force-dynamic";

const MAX_FILES_PER_REQUEST = 50;
const MAX_IMAGE_BYTES = 25 * 1024 * 1024;
const MAX_ATTACHMENT_BYTES = 50 * 1024 * 1024;
const IMAGE_EXTENSIONS = new Set(["png", "jpg", "jpeg", "webp"]);
const BLOCKED_ATTACHMENT_EXTENSIONS = new Set([
  "exe", "dll", "bat", "cmd", "ps1", "msi", "msp", "scr", "vbs", "vbe", "js", "jse",
  "wsf", "wsh", "com", "pif", "cpl", "hta", "reg", "lnk", "chm", "iso", "vhd", "vhdx", "jar", "msc", "url", "scf",
]);

interface MediaPresignFileInput {
  mediaId?: string;
  issueId?: string;
  kind?: "image" | "attachment";
  sha256?: string;
  ext?: string;
  fileName?: string;
  byteSize?: number;
}

export async function POST(req: NextRequest) {
  const fail = (error: string, status: number) =>
    NextResponse.json({ ok: false, error }, { status });

  try {
    const body = (await req.json()) as {
      projectId?: string;
      buildingId?: string;
      client?: "web" | "navisworks" | "revit";
      files?: MediaPresignFileInput[];
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    if (!isIssueWorkspaceId(projectId) || !isIssueWorkspaceId(buildingId)) {
      return fail("Valid projectId and buildingId are required.", 400);
    }

    const client = (body.client || "web").toLowerCase();
    const hasDesktopToken = Boolean((req.headers.get("x-bim-desktop-token") || "").trim());
    const isDesktop = hasDesktopToken || client === "navisworks" || client === "revit";
    let userId: string | undefined;

    if (isDesktop) {
      const authz = await authorizeDesktopCloudSync(req, {
        projectId,
        buildingId,
        minRole: "writer",
        rawPairingToken: extractBearerToken(req),
      });
      if (!authz.ok) return fail(authz.error, authz.status);
      userId = authz.user.id;
    } else {
      const auth = await authenticateWebRequest(req, { projectId, minRole: "writer" });
      if (!auth.ok) return fail(auth.error, auth.status);
      userId = auth.user.id;
    }

    if (!isR2Configured()) {
      return fail("R2 cloud media storage is not configured on this server.", 503);
    }

    const files = Array.isArray(body.files) ? body.files : [];
    if (files.length === 0 || files.length > MAX_FILES_PER_REQUEST) {
      return fail(`Provide between 1 and ${MAX_FILES_PER_REQUEST} files per presign request.`, 400);
    }

    const items = await Promise.all(
      files.map(async (file) => {
        const mediaId = (file.mediaId || "").trim();
        const issueId = (file.issueId || "").trim();
        const kind = file.kind === "attachment" ? "attachment" : "image";
        const sha256 = (file.sha256 || "").trim().toLowerCase();
        const ext = (file.ext || "").trim().replace(/^\./, "").toLowerCase();
        const fileName = (file.fileName || "").trim();
        const byteSize = typeof file.byteSize === "number" ? file.byteSize : 0;

        if (!mediaId || !issueId || !/^[a-f0-9]{64}$/.test(sha256) || !/^[a-z0-9]{1,10}$/.test(ext)) {
          throw new Error("Invalid media metadata (mediaId, issueId, sha256, ext).");
        }
        if (kind === "image" && !IMAGE_EXTENSIONS.has(ext)) {
          throw new Error(`Unsupported image extension '.${ext}'.`);
        }
        if (kind === "attachment" && BLOCKED_ATTACHMENT_EXTENSIONS.has(ext)) {
          throw new Error(`Executable attachment '.${ext}' is blocked.`);
        }
        const maxBytes = kind === "image" ? MAX_IMAGE_BYTES : MAX_ATTACHMENT_BYTES;
        if (byteSize < 0 || byteSize > maxBytes) {
          throw new Error(`Media file '${mediaId}' exceeds size limit.`);
        }

        const r2Key = buildContentAddressedMediaR2Key(projectId, sha256, ext);
        const safeAttachmentName = sanitizeR2Segment(fileName || `file.${ext}`, `file.${ext}`);
        const attachmentNameWithExt = safeAttachmentName.toLowerCase().endsWith(`.${ext}`)
          ? safeAttachmentName
          : `${safeAttachmentName}.${ext}`;
        const archivePath =
          kind === "image"
            ? `images/${sanitizeR2Segment(issueId, "issue")}_${sanitizeR2Segment(mediaId, "img")}.${ext}`
            : `files/${sanitizeR2Segment(issueId, "issue")}_${sanitizeR2Segment(mediaId, "att")}_${attachmentNameWithExt}`;

        const uploadReceipt = signUploadReceipt({
          scope: "issue_media",
          projectId,
          buildingId,
          storageKey: r2Key,
          fileName: kind === "attachment" ? fileName : "",
          packageId: mediaId,
          userId,
        });

        const existing = await verifyR2ObjectExists(r2Key);
        if (existing.ok) {
          return {
            mediaId,
            alreadyExists: true,
            uploadUrl: "",
            r2Key,
            archivePackageId: DIRECT_MEDIA_PACKAGE_ID,
            archivePath,
            uploadReceipt,
          };
        }

        const uploadUrl = createR2PresignedUrl({
          method: "PUT",
          key: r2Key,
          expiresInSeconds: 900,
        });
        if (!uploadUrl) {
          throw new Error("Could not sign R2 upload URL.");
        }

        return {
          mediaId,
          alreadyExists: false,
          uploadUrl,
          r2Key,
          archivePackageId: DIRECT_MEDIA_PACKAGE_ID,
          archivePath,
          uploadReceipt,
        };
      })
    );

    return NextResponse.json({ ok: true, items });
  } catch (err) {
    return fail(
      err instanceof Error ? err.message : "Failed to presign media upload.",
      400
    );
  }
}
