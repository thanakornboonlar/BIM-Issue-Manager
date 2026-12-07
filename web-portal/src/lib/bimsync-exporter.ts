import JSZip from "jszip";
import { desktopSourceReference } from "./clash-dedup";
import type { BimIssueModel, DeletedSourceTombstone, IssueDeletion, SyncImportSummary, TeamMemberModel } from "./types";

function escXml(raw: unknown): string {
  return String(raw ?? "")
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&apos;");
}

const GUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const EMPTY_GUID = "00000000-0000-0000-0000-000000000000";

/** True for a canonical, non-empty `xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx` GUID (case-insensitive). */
export function isCanonicalGuid(raw: string | null | undefined): boolean {
  const clean = (raw ?? "").trim();
  return GUID_REGEX.test(clean) && clean !== EMPTY_GUID;
}

/**
 * Shared Cloud Sync channel identity (R11). MUST stay identical to Desktop
 * `Infrastructure/Sync/CloudChannelIdentity.FromBuildingId`: the channel is the building UUID itself
 * when it is a canonical non-empty GUID (emitted lowercase); any other id yields no channel and the
 * package omits `<ChannelId>` (Desktop then treats it like a legacy same-building package).
 */
export function cloudChannelIdForBuilding(buildingId: string | null | undefined): string | undefined {
  return isCanonicalGuid(buildingId) ? (buildingId as string).trim().toLowerCase() : undefined;
}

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
  options: {
    isDelta?: boolean;
    deletedIssueIds?: string[];
    deletions?: IssueDeletion[];
    deletedSourceTombstones?: DeletedSourceTombstone[];
    /** Building UUID for Cloud Sync pushes; normalized via `cloudChannelIdForBuilding` (R11). */
    channelId?: string;
  } = {},
): Promise<Uint8Array> {
  const zip = new JSZip();
  const nowUtc = new Date().toISOString();
  const packageId = ensureGuid(summary.packageId || `web-${Date.now()}`, "pkg");
  const sourceModelName = summary.sourceModelName || "BIM_Unified_Portal";
  const sourceHostApp = summary.sourceHostApp || "BIMUnifiedWebPortal";
  const coordinateMode = summary.coordinateMode === "ProjectInternal" ? "ProjectInternal" : "Shared";
  const channelId = cloudChannelIdForBuilding(options.channelId);

  const lines: string[] = [
    `<?xml version="1.0" encoding="utf-8"?>`,
    `<BimSyncPackage version="1.0" schemaVersion="21" exportedAtUtc="${escXml(nowUtc)}">`,
    `  <PackageId>${escXml(packageId)}</PackageId>`,
    `  <CreatedAtUtc>${escXml(nowUtc)}</CreatedAtUtc>`,
    `  <CreatedBy>${escXml(sourceHostApp)}</CreatedBy>`,
    `  <SourceModelName>${escXml(sourceModelName)}</SourceModelName>`,
    ...(channelId ? [`  <ChannelId>${escXml(channelId)}</ChannelId>`] : []),
    `  <SourceHostApp>${escXml(sourceHostApp)}</SourceHostApp>`,
    `  <CoordinateMode>${escXml(coordinateMode)}</CoordinateMode>`,
  ];

  const customFields = (summary.customFields ?? []).filter((f) => isCanonicalGuid(f.id));
  if (customFields.length > 0) {
    lines.push(`  <CustomFields>`);
    for (const f of customFields) {
      lines.push(
        `    <Field id="${escXml(f.id.trim().toLowerCase())}" type="${escXml(f.fieldType)}" order="${escXml(f.displayOrder)}" required="${f.isRequired ? "true" : "false"}" active="${f.isActive ? "true" : "false"}">`,
        `      <Name>${escXml(f.name)}</Name>`,
        `      <OptionsText>${escXml(f.optionsText)}</OptionsText>`,
        `    </Field>`
      );
    }
    lines.push(`  </CustomFields>`);
  }
  lines.push(`  <Issues>`);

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

    // R1 presence contract with Desktop IssueSyncService: an omitted element keeps the Desktop value,
    // an emitted (even empty) element overwrites it. Level/Location/RootCause are always known to the
    // Web, so they are always emitted (which also lets Web clear them); optional Desktop metadata is
    // emitted only when the Web actually holds it.
    if (iss.dueDate !== undefined && iss.dueDate !== null) lines.push(`      <DueDate>${escXml(iss.dueDate)}</DueDate>`);
    lines.push(`      <Level>${escXml(iss.level)}</Level>`);
    lines.push(`      <Location>${escXml(iss.location)}</Location>`);
    lines.push(`      <RootCause>${escXml(iss.rootCause)}</RootCause>`);
    for (const [tag, value] of [
      ["StartDate", iss.startDate],
      ["IssueType", iss.issueType],
      ["IssueSubtype", iss.issueSubtype],
      ["ClosedBy", iss.closedBy],
      ["ClosedAtUtc", iss.closedAtUtc],
      ["ViewpointReference", iss.viewpointReference],
    ] as const) {
      if (value !== undefined && value !== null) lines.push(`      <${tag}>${escXml(value)}</${tag}>`);
    }
    if (iss.customFieldValues) {
      lines.push(`      <CustomFieldValues>`);
      for (const [fieldId, value] of Object.entries(iss.customFieldValues)) {
        if (!isCanonicalGuid(fieldId)) continue;
        lines.push(`        <Value fieldId="${escXml(fieldId.trim().toLowerCase())}">${escXml(value)}</Value>`);
      }
      lines.push(`      </CustomFieldValues>`);
    }
    if (iss.isPublished !== undefined) {
      lines.push(`      <IsPublished>${iss.isPublished}</IsPublished>`);
    }
    lines.push(`      <CoordinateMode>${escXml(iss.coordinateMode)}</CoordinateMode>`);

    for (const [tag, value] of Object.entries({ SourceType: iss.sourceType, SourceReference: desktopSourceReference(iss.sourceReference), ClashTestName: iss.clashTestName })) {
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
          `        <Ref role="${escXml(ref.role)}" model="${escXml(ref.model)}" elementId="${escXml(ref.elementId)}" idKind="${ref.idKind ?? "revit"}"${ref.ifcGlobalId ? ` ifcGlobalId="${escXml(ref.ifcGlobalId)}"` : ""} />`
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
    lines.push(`      <CreatedAtUtc>${escXml(iss.createdAtUtc || iss.updatedAtUtc || nowUtc)}</CreatedAtUtc>`);
    lines.push(`      <UpdatedBy>${escXml(iss.updatedBy)}</UpdatedBy>`);
    lines.push(`      <UpdatedAtUtc>${escXml(iss.updatedAtUtc || nowUtc)}</UpdatedAtUtc>`);
    lines.push(`    </Issue>`);
  }

  lines.push(`  </Issues>`);
  const sources = new Map((options.deletedSourceTombstones ?? (options.isDelta ? [] : summary.deletedSourceTombstones) ?? [])
    .map((t) => [t.issueId.toLowerCase(), t]));
  const deletions = new Map((options.deletions ?? []).map((t) => [t.issueId.toLowerCase(), t]));
  const deletedIds = new Set([...(options.deletedIssueIds ?? []).map((id) => id.toLowerCase()), ...sources.keys(), ...deletions.keys()]);
  if (deletedIds.size) {
    lines.push("  <Tombstones>");
    for (const id of deletedIds) {
      const source = sources.get(id);
      const deletion = deletions.get(id) ?? source;
      const metadata = source
        ? ` sourceType="${escXml(source.sourceType)}" sourceReference="${escXml(desktopSourceReference(source.sourceReference))}"`
        : "";
      lines.push(`    <DeletedIssue id="${escXml(ensureGuid(id, "issue"))}" deletedAtUtc="${escXml(deletion?.deletedAtUtc || nowUtc)}" deletedBy="${escXml(deletion?.deletedBy ?? "")}"${metadata} />`);
    }
    lines.push("  </Tombstones>");
  }
  lines.push(`</BimSyncPackage>`);

  zip.file("sync-manifest.xml", lines.join("\n"));

  if (teamMembers.length > 0) {
    // Desktop TeamDirectoryService reads keys case-insensitively, so PascalCase round-trips.
    const rules = summary.clashAutoAssignRules;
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
          // Omitted (not []) when unknown, so an older directory without rules never clears Desktop's.
          ...(rules !== undefined
            ? {
                AutoAssignRules: rules.map((r) => ({
                  Id: r.id,
                  IsActive: r.isActive,
                  Pattern: r.pattern,
                  Assignee: r.assignee,
                  DefaultPriority: r.defaultPriority ?? "",
                  UpdatedAtUtc: r.updatedAtUtc ?? "",
                })),
              }
            : {}),
        },
        null,
        2
      )
    );
  }

  return zip.generateAsync({ type: "uint8array", ...(options.isDelta ? { compression: "DEFLATE" as const } : {}) });
}
