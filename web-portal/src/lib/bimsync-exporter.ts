import JSZip from "jszip";
import type { BimIssueModel, SyncImportSummary, TeamMemberModel } from "./types";

function escXml(raw: unknown): string {
  return String(raw ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&apos;");
}

function dataUrlToBinary(dataUrl: string): { ext: string; bytes: Uint8Array } | null {
  const m = /^data:image\/([a-zA-Z0-9+]+);base64,(.+)$/.exec(dataUrl.trim());
  if (!m) return null;
  const ext = m[1].toLowerCase() === "jpeg" ? "jpg" : m[1].toLowerCase() === "png" ? "png" : "png";
  const b64 = m[2];
  if (typeof Buffer !== "undefined") {
    return { ext, bytes: Uint8Array.from(Buffer.from(b64, "base64")) };
  }
  const binStr = atob(b64);
  const arr = new Uint8Array(binStr.length);
  for (let i = 0; i < binStr.length; i++) {
    arr[i] = binStr.charCodeAt(i);
  }
  return { ext, bytes: arr };
}

/**
 * Exports Web Portal Issues, Before/After photos (including 3D captures), Timeline comments,
 * and Team Directory into a Two-Way .bimsync ZIP archive compatible with parseBimsyncArchive and Desktop Add-ins.
 */
export async function exportBimsyncArchive(
  issues: BimIssueModel[],
  summary: Partial<SyncImportSummary> = {},
  teamMembers: TeamMemberModel[] = []
): Promise<Uint8Array> {
  const zip = new JSZip();
  const packageId = summary.packageId || `web-${Date.now()}`;
  const sourceModelName = summary.sourceModelName || "BIM_Unified_Portal";
  const sourceHostApp = summary.sourceHostApp || "BIMUnifiedWebPortal";
  const coordinateMode = summary.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared";

  const lines: string[] = [
    `<?xml version="1.0" encoding="utf-8"?>`,
    `<BimSyncPackage formatVersion="2" schemaVersion="21" exportedAtUtc="${escXml(new Date().toISOString())}">`,
    `  <PackageId>${escXml(packageId)}</PackageId>`,
    `  <SourceModelName>${escXml(sourceModelName)}</SourceModelName>`,
    `  <SourceHostApp>${escXml(sourceHostApp)}</SourceHostApp>`,
    `  <CoordinateMode>${escXml(coordinateMode)}</CoordinateMode>`,
    `  <Issues>`,
  ];

  for (const iss of issues) {
    lines.push(`    <Issue id="${escXml(iss.id)}" displayId="${escXml(iss.displayId)}">`);
    lines.push(`      <Title>${escXml(iss.title)}</Title>`);
    lines.push(`      <Description>${escXml(iss.description)}</Description>`);
    lines.push(`      <Status>${escXml(iss.status)}</Status>`);
    lines.push(`      <Priority>${escXml(iss.priority)}</Priority>`);
    lines.push(`      <Assignee>${escXml(iss.assignee)}</Assignee>`);

    if (iss.watchers.length > 0) {
      lines.push(`      <Watchers>`);
      for (const w of iss.watchers) {
        lines.push(`        <Watcher>${escXml(w)}</Watcher>`);
      }
      lines.push(`      </Watchers>`);
    }

    if (iss.dueDate) lines.push(`      <DueDate>${escXml(iss.dueDate)}</DueDate>`);
    if (iss.level) lines.push(`      <Level>${escXml(iss.level)}</Level>`);
    if (iss.location) lines.push(`      <Location>${escXml(iss.location)}</Location>`);
    if (iss.rootCause) lines.push(`      <RootCause>${escXml(iss.rootCause)}</RootCause>`);
    lines.push(`      <IsPublished>${iss.isPublished ? "true" : "false"}</IsPublished>`);
    lines.push(`      <CoordinateMode>${escXml(iss.coordinateMode)}</CoordinateMode>`);

    if (iss.pinMetersX != null) lines.push(`      <PinMetersX>${iss.pinMetersX}</PinMetersX>`);
    if (iss.pinMetersY != null) lines.push(`      <PinMetersY>${iss.pinMetersY}</PinMetersY>`);
    if (iss.pinMetersZ != null) lines.push(`      <PinMetersZ>${iss.pinMetersZ}</PinMetersZ>`);

    if (iss.elementRefs.length > 0) {
      lines.push(`      <ElementRefs>`);
      for (const ref of iss.elementRefs) {
        lines.push(
          `        <Ref role="${escXml(ref.role)}" model="${escXml(ref.model)}" elementId="${escXml(ref.elementId)}" />`
        );
      }
      lines.push(`      </ElementRefs>`);
    }

    if (iss.images.length > 0) {
      lines.push(`      <Images>`);
      for (const im of iss.images) {
        let relPath = "";
        if (im.dataUrl) {
          const decoded = dataUrlToBinary(im.dataUrl);
          if (decoded) {
            relPath = `media/${iss.id}/${im.id}.${decoded.ext}`;
            zip.file(relPath, decoded.bytes);
          }
        }
        lines.push(
          `        <Image id="${escXml(im.id)}" path="${escXml(relPath)}" createdAtUtc="${escXml(im.createdAtUtc)}" order="${escXml(im.displayOrder)}" role="${escXml(im.imageRole)}" />`
        );
      }
      lines.push(`      </Images>`);
    }

    const comments = iss.timeline.filter((t) => t.category === "COMMENT");
    if (comments.length > 0) {
      lines.push(`      <Comments>`);
      for (const c of comments) {
        lines.push(
          `        <Comment id="${escXml(c.id)}" author="${escXml(c.actor)}" createdAtUtc="${escXml(c.occurredAtUtc)}">${escXml(c.commentBody ?? "")}</Comment>`
        );
      }
      lines.push(`      </Comments>`);
    }

    const history = iss.timeline.filter((t) => t.category !== "COMMENT");
    if (history.length > 0) {
      lines.push(`      <History>`);
      for (const h of history) {
        lines.push(
          `        <Entry id="${escXml(h.id)}" action="${escXml(h.kind)}" actor="${escXml(h.actor)}" occurredAtUtc="${escXml(h.occurredAtUtc)}">`
        );
        if (h.kind === "StatusChanged") {
          lines.push(
            `          <Change field="Status" old="${escXml(h.previousValue ?? "")}" new="${escXml(h.newValue ?? "")}" />`
          );
        } else if (h.fieldName) {
          lines.push(
            `          <Change field="${escXml(h.fieldName)}" old="${escXml(h.previousValue ?? "")}" new="${escXml(h.newValue ?? "")}" />`
          );
        }
        lines.push(`        </Entry>`);
      }
      lines.push(`      </History>`);
    }

    lines.push(`      <CreatedBy>${escXml(iss.createdBy)}</CreatedBy>`);
    lines.push(`      <UpdatedBy>${escXml(iss.updatedBy)}</UpdatedBy>`);
    lines.push(`      <UpdatedAtUtc>${escXml(iss.updatedAtUtc)}</UpdatedAtUtc>`);
    lines.push(`    </Issue>`);
  }

  lines.push(`  </Issues>`);
  lines.push(`</BimSyncPackage>`);

  zip.file("sync-manifest.xml", lines.join("\n"));

  if (teamMembers.length > 0) {
    zip.file(
      "team_directory.json",
      JSON.stringify(
        {
          Members: teamMembers.map((m) => ({
            DisplayName: m.displayName,
            Email: m.email,
            Role: m.role,
            Department: m.department,
            DisciplineCode: m.disciplineCode,
            IsAdmin: m.isAdmin,
          })),
        },
        null,
        2
      )
    );
  }

  return zip.generateAsync({ type: "uint8array" });
}
