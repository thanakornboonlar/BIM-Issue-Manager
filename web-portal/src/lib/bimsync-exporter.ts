import JSZip from "jszip";
import { desktopSourceReference } from "./clash-dedup";
import type { BimIssueModel, DeletedSourceTombstone, SyncImportSummary, TeamMemberModel } from "./types";

function escXml(raw: unknown): string {
  return String(raw ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&apos;");
}

const GUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function ensureGuid(raw: string, namespacePrefix: string): string {
  const clean = (raw || "").trim();
  if (GUID_REGEX.test(clean)) return clean.toLowerCase();
  const input = `${namespacePrefix}:${clean || "empty"}`;
  let h1 = 0x811c9dc5;
  let h2 = 0x9e3779b9;
  let h3 = 0x85ebca6b;
  let h4 = 0xc2b2ae35;
  for (let i = 0; i < input.length; i++) {
    const c = input.charCodeAt(i);
    h1 = Math.imul(h1 ^ c, 0x01000193) >>> 0;
    h2 = Math.imul(h2 ^ (c + i), 0x85ebca6b) >>> 0;
    h3 = Math.imul(h3 ^ (c * 31 + i), 0xc2b2ae35) >>> 0;
    h4 = Math.imul(h4 ^ (c + (i << 3)), 0x27d4eb2f) >>> 0;
  }
  const hex = (n: number) => (n >>> 0).toString(16).padStart(8, "0");
  const p1 = hex(h1);
  const p2 = hex(h2).slice(0, 4);
  const p3 = `4${hex(h2).slice(5, 8)}`;
  const variant = ((8 + (h3 & 3)) & 0xf).toString(16);
  const p4 = `${variant}${hex(h3).slice(1, 4)}`;
  const p5 = `${hex(h3).slice(4, 8)}${hex(h4)}`;
  return `${p1}-${p2}-${p3}-${p4}-${p5}`.toLowerCase();
}

function anyDataUrlToBinary(dataUrl: string): { ext: string; bytes: Uint8Array } | null {
  const m = /^data:([^;]+);base64,(.+)$/.exec(dataUrl.trim());
  if (!m) return null;
  const mime = m[1].toLowerCase();
  const ext = mime.includes("pdf")
    ? "pdf"
    : mime.includes("spreadsheet")
      ? "xlsx"
      : mime.includes("png")
        ? "png"
        : mime.includes("jpeg") || mime.includes("jpg")
          ? "jpg"
          : "bin";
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
  teamMembers: TeamMemberModel[] = [],
  options: { isDelta?: boolean; deletedIssueIds?: string[]; deletedSourceTombstones?: DeletedSourceTombstone[] } = {},
): Promise<Uint8Array> {
  const zip = new JSZip();
  const nowUtc = new Date().toISOString();
  const packageId = ensureGuid(summary.packageId || `web-${Date.now()}`, "pkg");
  const sourceModelName = summary.sourceModelName || "BIM_Unified_Portal";
  const sourceHostApp = summary.sourceHostApp || "BIMUnifiedWebPortal";
  const coordinateMode = summary.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared";

  const lines: string[] = [
    `<?xml version="1.0" encoding="utf-8"?>`,
    `<BimSyncPackage version="1.0" schemaVersion="21" exportedAtUtc="${escXml(nowUtc)}">`,
    `  <PackageId>${escXml(packageId)}</PackageId>`,
    `  <CreatedAtUtc>${escXml(nowUtc)}</CreatedAtUtc>`,
    `  <CreatedBy>${escXml(sourceHostApp)}</CreatedBy>`,
    `  <SourceModelName>${escXml(sourceModelName)}</SourceModelName>`,
    `  <SourceHostApp>${escXml(sourceHostApp)}</SourceHostApp>`,
    `  <CoordinateMode>${escXml(coordinateMode)}</CoordinateMode>`,
    `  <Issues>`,
  ];

  for (const iss of issues) {
    const issueGuid = ensureGuid(iss.id, "issue");
    lines.push(`    <Issue id="${escXml(issueGuid)}" displayId="${escXml(iss.displayId)}">`);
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
    } else {
      // Always emit the element — even when empty. Desktop `IssueSyncService.cs`
      // only overwrites local watchers when `el["Watchers"] != null`, so omitting
      // it would make "clear all watchers" impossible to sync to Navisworks/Revit.
      lines.push(`      <Watchers></Watchers>`);
    }

    if (iss.dueDate) lines.push(`      <DueDate>${escXml(iss.dueDate)}</DueDate>`);
    if (iss.level) lines.push(`      <Level>${escXml(iss.level)}</Level>`);
    if (iss.location) lines.push(`      <Location>${escXml(iss.location)}</Location>`);
    if (iss.rootCause) lines.push(`      <RootCause>${escXml(iss.rootCause)}</RootCause>`);
    lines.push(`      <IsPublished>${iss.isPublished ? "true" : "false"}</IsPublished>`);
    lines.push(`      <CoordinateMode>${escXml(iss.coordinateMode)}</CoordinateMode>`);

    for (const [tag, value] of Object.entries({ SourceType: iss.sourceType, SourceReference: desktopSourceReference(iss.sourceReference), ClashTestName: iss.clashTestName, IssueType: iss.issueType })) {
      if (value) lines.push(`      <${tag}>${escXml(value)}</${tag}>`);
    }
    if (iss.pinMetersX != null) lines.push("      <PinUnit>Meters</PinUnit>", `      <PinMetersX>${iss.pinMetersX}</PinMetersX>`);
    if (iss.pinMetersY != null) lines.push(`      <PinMetersY>${iss.pinMetersY}</PinMetersY>`);
    if (iss.pinMetersZ != null) lines.push(`      <PinMetersZ>${iss.pinMetersZ}</PinMetersZ>`);

    if (iss.cameraPose) {
      const c = iss.cameraPose;
      lines.push(
        `      <Camera isPerspective="${c.isPerspective ? "true" : "false"}" fov="${c.fov}" viewToWorldScale="1">`
      );
      lines.push(`        <Position x="${c.posX}" y="${c.posY}" z="${c.posZ}" />`);
      lines.push(`        <Direction x="${c.dirX}" y="${c.dirY}" z="${c.dirZ}" />`);
      lines.push(`        <Up x="${c.upX}" y="${c.upY}" z="${c.upZ}" />`);
      if (c.sectionBox) {
        const sb = c.sectionBox;
        lines.push(
          `        <SectionBox minX="${sb.minX}" minY="${sb.minY}" minZ="${sb.minZ}" maxX="${sb.maxX}" maxY="${sb.maxY}" maxZ="${sb.maxZ}" />`
        );
      }
      lines.push(`      </Camera>`);
    }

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
      const imageTags: string[] = [];
      for (const im of iss.images) {
        if (!im.dataUrl) continue;
        const decoded = dataUrlToBinary(im.dataUrl);
        if (!decoded) continue;
        const imgGuid = ensureGuid(im.id, `img-${issueGuid}`);
        const relPath = decoded.ext === "jpg" ? `media/${issueGuid}/${imgGuid}.jpg` : `images/${issueGuid}/${imgGuid}.png`;
        zip.file(relPath, decoded.bytes);
        imageTags.push(
          `        <Image id="${escXml(imgGuid)}" path="${escXml(relPath)}" createdAtUtc="${escXml(im.createdAtUtc || nowUtc)}" order="${escXml(im.displayOrder)}" role="${escXml(im.imageRole)}" />`
        );
      }
      if (imageTags.length > 0) {
        lines.push(`      <Images>`);
        lines.push(...imageTags);
        lines.push(`      </Images>`);
      }
    }

    if (iss.attachments && iss.attachments.length > 0) {
      const attTags: string[] = [];
      for (const att of iss.attachments) {
        if (!att.dataUrl) continue;
        const decoded = anyDataUrlToBinary(att.dataUrl);
        if (!decoded) continue;
        const attGuid = ensureGuid(att.id, `att-${issueGuid}`);
        const rawLeaf = (att.fileName || `attachment.${decoded.ext}`).split(/[\\/]/).pop() || `attachment.${decoded.ext}`;
        const dotIdx = rawLeaf.lastIndexOf(".");
        const ext = dotIdx > 0 && dotIdx < rawLeaf.length - 1 ? rawLeaf.slice(dotIdx).toLowerCase() : "";
        const relPath = `files/${issueGuid}/${attGuid}${ext}`;
        zip.file(relPath, decoded.bytes);
        attTags.push(
          `        <Attachment id="${escXml(attGuid)}" name="${escXml(rawLeaf)}" path="${escXml(relPath)}" size="${decoded.bytes.byteLength}" createdAtUtc="${escXml(att.createdAtUtc || nowUtc)}" />`
        );
      }
      if (attTags.length > 0) {
        lines.push(`      <Attachments>`);
        lines.push(...attTags);
        lines.push(`      </Attachments>`);
      }
    }

    if (iss.deletedImageIds && iss.deletedImageIds.length > 0) {
      lines.push(`      <DeletedImages>`);
      for (const delImgId of iss.deletedImageIds) {
        lines.push(`        <Media id="${escXml(ensureGuid(delImgId, `img-${issueGuid}`))}" />`);
      }
      lines.push(`      </DeletedImages>`);
    }
    if (iss.deletedAttachmentIds?.length) {
      lines.push("      <DeletedAttachments>");
      for (const id of iss.deletedAttachmentIds) {
        lines.push(`        <Media id="${escXml(ensureGuid(id, `att-${issueGuid}`))}" />`);
      }
      lines.push("      </DeletedAttachments>");
    }

    const comments = iss.timeline.filter((t) => t.category === "COMMENT");
    if (comments.length > 0) {
      lines.push(`      <Comments>`);
      for (const c of comments) {
        const commentGuid = ensureGuid(c.id, `cmt-${issueGuid}`);
        lines.push(
          `        <Comment id="${escXml(commentGuid)}" author="${escXml(c.actor)}" createdAtUtc="${escXml(c.occurredAtUtc || nowUtc)}">${escXml(c.commentBody ?? "")}</Comment>`
        );
      }
      lines.push(`      </Comments>`);
    }

    const history = iss.timeline.filter((t) => t.category !== "COMMENT");
    if (history.length > 0) {
      lines.push(`      <History>`);
      for (const h of history) {
        const histGuid = ensureGuid(h.id, `hist-${issueGuid}`);
        lines.push(
          `        <Entry id="${escXml(histGuid)}" action="${escXml(h.kind)}" actor="${escXml(h.actor)}" occurredAtUtc="${escXml(h.occurredAtUtc || nowUtc)}">`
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
    lines.push(`      <CreatedAtUtc>${escXml(iss.updatedAtUtc || nowUtc)}</CreatedAtUtc>`);
    lines.push(`      <UpdatedBy>${escXml(iss.updatedBy)}</UpdatedBy>`);
    lines.push(`      <UpdatedAtUtc>${escXml(iss.updatedAtUtc || nowUtc)}</UpdatedAtUtc>`);
    lines.push(`    </Issue>`);
  }

  lines.push(`  </Issues>`);
  const sources = new Map((options.deletedSourceTombstones ?? summary.deletedSourceTombstones ?? []).map(t => [t.issueId, t]));
  const deletedIds = new Set([...(options.deletedIssueIds ?? []), ...sources.keys()]);
  if (deletedIds.size) {
    lines.push("  <Tombstones>");
    for (const id of deletedIds) {
      const t = sources.get(id);
      const metadata = t ? ` sourceType="${escXml(t.sourceType)}" sourceReference="${escXml(desktopSourceReference(t.sourceReference))}" deletedBy="${escXml(t.deletedBy)}"` : "";
      lines.push(`    <DeletedIssue id="${escXml(ensureGuid(id, "issue"))}" deletedAtUtc="${escXml(t?.deletedAtUtc || nowUtc)}"${metadata} />`);
    }
    lines.push("  </Tombstones>");
  }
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

  return zip.generateAsync({ type: "uint8array", ...(options.isDelta ? { compression: "DEFLATE" as const } : {}) });
}
