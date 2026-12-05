import { randomUUID } from "node:crypto";
import { NextRequest, NextResponse } from "next/server";
import {
  deleteCloudClashReport,
  deleteLocalDevClashReportBytes,
  getCloudClashReport,
  readLocalDevClashReportBytes,
  saveCloudClashReport,
  writeLocalDevClashReportBytes,
} from "@/lib/cloud-clash-report-store";
import {
  buildClashReportR2Key,
  createR2PresignedUrl,
  deleteR2Object,
  isR2Configured,
  isValidClashReportR2Key,
  signUploadReceipt,
  verifyR2ObjectExists,
  verifyUploadReceipt,
} from "@/lib/r2-storage";
import { authenticateWebRequest, isLocalDevFallbackAllowed } from "@/lib/server-auth";
import type { CloudClashReportMeta } from "@/lib/types";

export const dynamic = "force-dynamic";

const MAX_LOCAL_ARCHIVE_BYTES = 64 * 1024 * 1024;

export async function GET(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  const download = req.nextUrl.searchParams.get("download") === "1";

  if (!projectId || !buildingId) {
    return NextResponse.json(
      { ok: false, error: "projectId and buildingId are required." },
      { status: 400 }
    );
  }

  const auth = await authenticateWebRequest(req, { projectId, minRole: "member" });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const res = await getCloudClashReport(projectId, buildingId);
  if (!res.ok) {
    return NextResponse.json(
      { ok: false, error: res.error || "Failed to load cloud clash report." },
      { status: res.status ?? 502 }
    );
  }

  if (download) {
    if (!res.report?.storageKey) {
      return NextResponse.json({ ok: false, error: "No cloud clash report saved." }, { status: 404 });
    }
    if (!isLocalDevFallbackAllowed()) {
      return NextResponse.json(
        { ok: false, error: "Local clash report download is disabled outside dev fallback." },
        { status: 403 }
      );
    }
    const bytes = readLocalDevClashReportBytes(res.report.storageKey);
    if (!bytes) {
      return NextResponse.json({ ok: false, error: "Local clash report archive not found." }, { status: 404 });
    }
    const isXml = /\.xml$/i.test(res.report.fileName);
    return new NextResponse(Buffer.from(bytes), {
      status: 200,
      headers: {
        "Content-Type": isXml ? "application/xml; charset=utf-8" : "application/zip",
        "Cache-Control": "no-store",
      },
    });
  }

  return NextResponse.json({
    ...res,
    r2Configured: isR2Configured(),
  });
}

export async function POST(req: NextRequest) {
  try {
    const body = (await req.json()) as {
      action?: "presign" | "commit" | "upload_local";
      projectId?: string;
      buildingId?: string;
      reportId?: string;
      fileName?: string;
      storageKey?: string;
      uploadReceipt?: string;
      sizeBytes?: number;
      mode?: "test_definitions" | "clash_report";
      batchName?: string;
      testCount?: number;
      clashCount?: number;
      groupCount?: number;
      imageCount?: number;
      archiveBase64?: string;
    };

    const projectId = (body.projectId || "").trim();
    const buildingId = (body.buildingId || "").trim();
    const fileName = (body.fileName || "").trim();

    if (!projectId || !buildingId || !fileName) {
      return NextResponse.json(
        { ok: false, error: "projectId, buildingId, and fileName are required." },
        { status: 400 }
      );
    }
    if (!/\.(zip|xml)$/i.test(fileName)) {
      return NextResponse.json(
        { ok: false, error: "Clash report archive must be a .zip or .xml file." },
        { status: 400 }
      );
    }

    const auth = await authenticateWebRequest(req, { projectId, minRole: "writer" });
    if (!auth.ok) {
      return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
    }

    const actor = auth.user.displayName || auth.user.email || "Coordinator";

    if (body.action === "presign") {
      if (!isR2Configured()) {
        return NextResponse.json(
          {
            ok: false,
            r2Configured: false,
            localDevAllowed: isLocalDevFallbackAllowed(),
            error: "Cloudflare R2 is not configured.",
          },
          { status: 503 }
        );
      }
      const reportId = randomUUID();
      const storageKey = buildClashReportR2Key(projectId, buildingId, reportId, fileName);
      const expiresInSeconds = 1800;
      const uploadUrl = createR2PresignedUrl({
        method: "PUT",
        key: storageKey,
        expiresInSeconds,
      });
      if (!uploadUrl) {
        return NextResponse.json(
          { ok: false, error: "Failed to generate R2 presigned upload URL." },
          { status: 500 }
        );
      }
      const uploadReceipt = signUploadReceipt({
        scope: "clash_report",
        projectId,
        buildingId,
        storageKey,
        fileName,
        packageId: reportId,
        userId: auth.user.id,
      });
      return NextResponse.json({
        ok: true,
        r2Configured: true,
        reportId,
        storageKey,
        uploadUrl,
        uploadReceipt,
        expiresInSeconds,
      });
    }

    if (body.action === "upload_local") {
      if (isR2Configured()) {
        return NextResponse.json(
          { ok: false, error: "Direct R2 upload must be used when Cloudflare R2 is configured." },
          { status: 400 }
        );
      }
      if (!isLocalDevFallbackAllowed()) {
        return NextResponse.json(
          { ok: false, error: "Cloudflare R2 is not configured in production." },
          { status: 503 }
        );
      }
      const rawB64 = (body.archiveBase64 || "").trim();
      if (!rawB64) {
        return NextResponse.json({ ok: false, error: "archiveBase64 is required." }, { status: 400 });
      }
      const bytes = Buffer.from(rawB64, "base64");
      if (bytes.byteLength === 0 || bytes.byteLength > MAX_LOCAL_ARCHIVE_BYTES) {
        return NextResponse.json(
          { ok: false, error: "Invalid or oversized local clash archive." },
          { status: 400 }
        );
      }
      const reportId = randomUUID();
      const storageKey = buildClashReportR2Key(projectId, buildingId, reportId, fileName);
      writeLocalDevClashReportBytes(storageKey, bytes);

      const meta: CloudClashReportMeta = {
        id: reportId,
        fileName,
        storageKey,
        sizeBytes: bytes.byteLength,
        mode: body.mode === "test_definitions" ? "test_definitions" : "clash_report",
        batchName: String(body.batchName ?? ""),
        testCount: Math.max(0, Number(body.testCount ?? 0) || 0),
        clashCount: Math.max(0, Number(body.clashCount ?? 0) || 0),
        groupCount: Math.max(0, Number(body.groupCount ?? 0) || 0),
        imageCount: Math.max(0, Number(body.imageCount ?? 0) || 0),
        uploadedAtUtc: new Date().toISOString(),
        uploadedBy: actor,
      };
      const saved = await saveCloudClashReport(projectId, buildingId, meta, actor);
      if (!saved.ok) {
        deleteLocalDevClashReportBytes(storageKey);
        return NextResponse.json(
          { ok: false, error: saved.error || "Failed to save clash report metadata." },
          { status: saved.status ?? 502 }
        );
      }
      if (saved.previousStorageKey) {
        deleteLocalDevClashReportBytes(saved.previousStorageKey);
      }
      return NextResponse.json(saved);
    }

    // action === "commit"
    const reportId = (body.reportId || "").trim();
    const storageKey = (body.storageKey || "").trim();
    if (!reportId || !storageKey || !isValidClashReportR2Key(storageKey, projectId, buildingId, reportId, fileName)) {
      return NextResponse.json(
        { ok: false, error: "storageKey does not match server-issued clash report path." },
        { status: 403 }
      );
    }
    if (
      !verifyUploadReceipt(body.uploadReceipt || "", {
        scope: "clash_report",
        projectId,
        buildingId,
        storageKey,
        fileName,
        packageId: reportId,
      })
    ) {
      return NextResponse.json(
        { ok: false, error: "Invalid or expired clash report upload receipt." },
        { status: 403 }
      );
    }

    let verifiedSizeBytes = Math.max(0, Number(body.sizeBytes ?? 0) || 0);
    if (isR2Configured()) {
      const check = await verifyR2ObjectExists(storageKey);
      if (!check.ok) {
        return NextResponse.json(
          { ok: false, error: check.error || "Uploaded clash report was not found in Cloudflare R2." },
          { status: 400 }
        );
      }
      if (typeof check.contentLength === "number" && check.contentLength > 0) {
        verifiedSizeBytes = check.contentLength;
      }
    }

    const meta: CloudClashReportMeta = {
      id: reportId,
      fileName,
      storageKey,
      sizeBytes: verifiedSizeBytes,
      mode: body.mode === "test_definitions" ? "test_definitions" : "clash_report",
      batchName: String(body.batchName ?? ""),
      testCount: Math.max(0, Number(body.testCount ?? 0) || 0),
      clashCount: Math.max(0, Number(body.clashCount ?? 0) || 0),
      groupCount: Math.max(0, Number(body.groupCount ?? 0) || 0),
      imageCount: Math.max(0, Number(body.imageCount ?? 0) || 0),
      uploadedAtUtc: new Date().toISOString(),
      uploadedBy: actor,
    };

    const saved = await saveCloudClashReport(projectId, buildingId, meta, actor);
    if (!saved.ok) {
      return NextResponse.json(
        { ok: false, error: saved.error || "Failed to save clash report metadata." },
        { status: saved.status ?? 502 }
      );
    }
    if (saved.previousStorageKey && isR2Configured()) {
      try {
        await deleteR2Object(saved.previousStorageKey);
      } catch (err) {
        console.warn("Could not delete replaced cloud clash report in R2:", err);
      }
    }
    return NextResponse.json(saved);
  } catch (err) {
    return NextResponse.json(
      { ok: false, error: err instanceof Error ? err.message : "Failed to save cloud clash report." },
      { status: 500 }
    );
  }
}

export async function DELETE(req: NextRequest) {
  const projectId = (req.nextUrl.searchParams.get("projectId") || "").trim();
  const buildingId = (req.nextUrl.searchParams.get("buildingId") || "").trim();
  if (!projectId || !buildingId) {
    return NextResponse.json(
      { ok: false, error: "projectId and buildingId are required." },
      { status: 400 }
    );
  }

  const auth = await authenticateWebRequest(req, { projectId, minRole: "admin" });
  if (!auth.ok) {
    return NextResponse.json({ ok: false, error: auth.error }, { status: auth.status });
  }

  const actor = auth.user.displayName || auth.user.email || "Admin";
  const del = await deleteCloudClashReport(projectId, buildingId, actor);
  if (!del.ok) {
    return NextResponse.json(
      { ok: false, error: del.error || "Failed to delete cloud clash report." },
      { status: del.status ?? 502 }
    );
  }

  if (del.deletedStorageKey) {
    if (isR2Configured()) {
      try {
        await deleteR2Object(del.deletedStorageKey);
      } catch (err) {
        console.warn("Could not delete clash report from R2:", err);
      }
    } else if (isLocalDevFallbackAllowed()) {
      deleteLocalDevClashReportBytes(del.deletedStorageKey);
    }
  }

  return NextResponse.json({ ok: true, mode: del.mode });
}
