import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";
import ts from "typescript";

const require = createRequire(import.meta.url);
const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const rootDir = path.resolve(__dirname, "..");

const moduleCache = new Map();

function loadTsModule(relOrAlias, extraMocks = {}) {
  const relPath = relOrAlias.startsWith("@/")
    ? path.join("src", relOrAlias.slice(2))
    : relOrAlias;
  const resolved = fs.existsSync(path.join(rootDir, relPath))
    ? path.join(rootDir, relPath)
    : path.join(rootDir, relPath + ".ts");

  if (!Object.keys(extraMocks).length && moduleCache.has(resolved)) {
    return moduleCache.get(resolved);
  }

  const src = fs.readFileSync(resolved, "utf8");
  const { outputText } = ts.transpileModule(src, {
    compilerOptions: {
      module: ts.ModuleKind.CommonJS,
      target: ts.ScriptTarget.ES2022,
      esModuleInterop: true,
    },
  });
  const mod = { exports: {} };
  if (!Object.keys(extraMocks).length) {
    moduleCache.set(resolved, mod.exports);
  }
  const customRequire = (spec) => {
    if (spec in extraMocks) return extraMocks[spec];
    if (spec.startsWith("@/")) return loadTsModule(spec, extraMocks);
    if (spec.startsWith(".")) {
      const candidate = path.relative(rootDir, path.resolve(path.dirname(resolved), spec));
      return loadTsModule(candidate, extraMocks);
    }
    return require(spec);
  };
  const fn = new Function("exports", "require", "module", outputText);
  fn(mod.exports, customRequire, mod);
  return mod.exports;
}

const { applyCloudDirectMutations } = loadTsModule("src/lib/cloud-direct-mutate.ts");
const { signUploadReceipt, verifyUploadReceipt } = loadTsModule("src/lib/r2-storage.ts");
const {
  evaluateClientHandshake,
  DEFAULT_LATEST_CLIENT_VERSION,
  DEFAULT_LATEST_SCHEMA_VERSION,
} = loadTsModule("src/lib/cloud-client-handshake.ts");

function sampleIssue(overrides = {}) {
  return {
    id: "11111111-1111-4111-8111-111111111111",
    displayId: "ISSUE-029",
    title: "Pipe clashes with duct",
    description: "Need offset",
    status: "Open",
    priority: "Normal",
    assignee: "Somchai",
    watchers: ["Thanakorn"],
    level: "L2",
    location: "Grid B-4",
    rootCause: "Design Conflict",
    isPublished: true,
    coordinateMode: "Shared",
    elementRefs: [],
    images: [],
    timeline: [],
    createdBy: "Coordinator",
    updatedBy: "Coordinator",
    createdAtUtc: "2026-12-08T01:00:00.000Z",
    updatedAtUtc: "2026-12-08T01:00:00.000Z",
    ...overrides,
  };
}

const teamMembers = [
  { displayName: "Somchai", email: "somchai@bim.test", role: "Assignee", department: "MEP", disciplineCode: "ME", isAdmin: false },
  { displayName: "Thanakorn", email: "thanakorn@bim.test", role: "Watcher", department: "ARC", disciplineCode: "AR", isAdmin: false },
  { displayName: "Admin User", email: "admin@bim.test", role: "TeamAdmin", department: "BIM", disciplineCode: "BM", isAdmin: true },
];

test("Cloud-Direct field-level merge preserves untouched fields across concurrent edits", () => {
  const base = sampleIssue({
    watchers: ["Thanakorn", "Niran"],
    updatedAtUtc: "2026-12-08T02:00:00.000Z",
  });

  // Assignee changes ONLY status (note patch omits watchers and does not erase them)
  const res = applyCloudDirectMutations({
    existingIssues: [base],
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      mutations: [
        {
          id: base.id,
          mode: "patch",
          changedFields: ["Status", "closedBy"], // Desktop PascalCase alias works
          issue: {
            id: base.id,
            status: "Closed",
            watchers: [], // even if stale array sent, watchers is NOT in changedFields!
            updatedAtUtc: "2026-12-08T02:01:00.000Z",
          },
          newTimeline: [
            {
              id: "tl-1",
              kind: "StatusChanged",
              category: "STATUS",
              actor: "Somchai",
              occurredAtUtc: "2026-12-08T02:01:00.000Z",
              fieldName: "Status",
              previousValue: "Open",
              newValue: "Closed",
            },
          ],
        },
      ],
    },
    actor: { displayName: "Somchai", email: "somchai@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T02:02:00.000Z",
  });

  assert.equal(res.ok, true);
  assert.equal(res.issues.length, 1);
  assert.equal(res.issues[0].status, "Closed");
  assert.deepEqual(res.issues[0].watchers, ["Thanakorn", "Niran"]);
  assert.equal(res.issues[0].closedBy, "Somchai");
  assert.ok(res.issues[0].closedAtUtc);

  // Reopening clears closedBy and closedAtUtc
  const reopen = applyCloudDirectMutations({
    existingIssues: res.issues,
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      mutations: [
        {
          id: base.id,
          mode: "patch",
          changedFields: ["status"],
          issue: { id: base.id, status: "InProgress", updatedAtUtc: "2026-12-08T02:05:00.000Z" },
        },
      ],
    },
    actor: { displayName: "Somchai", email: "somchai@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T02:05:00.000Z",
  });
  assert.equal(reopen.ok, true);
  assert.equal(reopen.issues[0].status, "InProgress");
  assert.equal(reopen.issues[0].closedBy, "");
  assert.equal(reopen.issues[0].closedAtUtc, "");
});

test("Cloud-Direct enforces R7 RBAC for Watcher, Assignee, non-participant, and draft delete", () => {
  const existing = sampleIssue();

  // Watcher cannot change status
  const watcherStatusRes = applyCloudDirectMutations({
    existingIssues: [existing],
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: {
      projectId: "p",
      buildingId: "b",
      mutations: [{ id: existing.id, mode: "patch", changedFields: ["status"], issue: { id: existing.id, status: "Closed" } }],
    },
    actor: { displayName: "Thanakorn", email: "thanakorn@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T03:00:00.000Z",
  });
  assert.equal(watcherStatusRes.ok, false);
  assert.equal(watcherStatusRes.status, 403);
  assert.deepEqual(watcherStatusRes.violatedIssueIds, [existing.id]);

  // Watcher CAN comment & attach image
  const watcherCommentRes = applyCloudDirectMutations({
    existingIssues: [existing],
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: {
      projectId: "p",
      buildingId: "b",
      mutations: [
        {
          id: existing.id,
          mode: "patch",
          changedFields: [],
          issue: { id: existing.id },
          newTimeline: [
            {
              id: "c-1",
              kind: "CommentAdded",
              category: "COMMENT",
              actor: "Thanakorn",
              occurredAtUtc: "2026-12-08T03:01:00.000Z",
              commentBody: "Checked on site",
            },
          ],
          upsertImages: [
            {
              id: "img-1",
              imageRole: "After",
              displayOrder: 0,
              createdAtUtc: "2026-12-08T03:01:00.000Z",
              archivePackageId: "direct",
              archivePath: "images/issue_img1.png",
              contentSha256: "a".repeat(64),
            },
          ],
        },
      ],
    },
    actor: { displayName: "Thanakorn", email: "thanakorn@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T03:02:00.000Z",
  });
  assert.equal(watcherCommentRes.ok, true);
  assert.equal(watcherCommentRes.issues[0].timeline.length, 1);
  assert.equal(watcherCommentRes.issues[0].images.length, 1);

  // Non-admin cannot delete published issue
  const nonAdminDel = applyCloudDirectMutations({
    existingIssues: [existing],
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: { projectId: "p", buildingId: "b", deleteIssueIds: [existing.id] },
    actor: { displayName: "Somchai", email: "somchai@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T03:03:00.000Z",
  });
  assert.equal(nonAdminDel.ok, false);
  assert.equal(nonAdminDel.status, 403);

  // Creator CAN delete own unpublished draft
  const draft = sampleIssue({
    id: "22222222-2222-4222-8222-222222222222",
    displayId: "ISSUE-030",
    isPublished: false,
    createdBy: "Somchai",
    sourceType: "Clash",
    sourceReference: "Clash/t/g",
  });
  const ownDraftDel = applyCloudDirectMutations({
    existingIssues: [existing, draft],
    existingTombstones: [],
    teamMembers,
    lastSync: null,
    request: { projectId: "p", buildingId: "b", deleteIssueIds: [draft.id] },
    actor: { displayName: "Somchai", email: "somchai@bim.test" },
    isAdmin: false,
    serverTimeUtc: "2026-12-08T03:04:00.000Z",
  });
  assert.equal(ownDraftDel.ok, true);
  assert.equal(ownDraftDel.issues.length, 1);
  assert.ok(ownDraftDel.tombstones.includes(draft.id));
  assert.equal(ownDraftDel.lastSync.deletedSourceTombstones.length, 1);
});

test("Cloud-Direct blocks tombstone resurrection and allocates canonical display IDs on collision", () => {
  const deletedId = "99999999-9999-4999-8999-999999999999";
  const existing = sampleIssue({ displayId: "ISSUE-005" });
  const newId = "33333333-3333-4333-8333-333333333333";

  const res = applyCloudDirectMutations({
    existingIssues: [existing],
    existingTombstones: [deletedId],
    teamMembers,
    lastSync: null,
    request: {
      projectId: "p",
      buildingId: "b",
      mutations: [
        { id: deletedId, mode: "upsert", issue: { id: deletedId, title: "Zombie issue" } },
        { id: newId, mode: "upsert", issue: { id: newId, displayId: "ISSUE-005", title: "New clash issue" } },
      ],
    },
    actor: { displayName: "Admin User", email: "admin@bim.test" },
    isAdmin: true,
    serverTimeUtc: "2026-12-08T04:00:00.000Z",
  });

  assert.equal(res.ok, true);
  assert.equal(res.issues.length, 2);
  assert.equal(res.issues.some((i) => i.id === deletedId), false);
  assert.equal(res.canonicalDisplayIds[newId], "ISSUE-006");
});

test("issue_media upload receipt verifies matching scope and rejects tampering", () => {
  const receipt = signUploadReceipt(
    {
      scope: "issue_media",
      projectId: "proj-a",
      buildingId: "bld-a",
      storageKey: "media/proj-a/" + "b".repeat(64) + ".png",
      fileName: "",
      packageId: "img-1",
    },
    "test-secret"
  );

  assert.equal(
    verifyUploadReceipt(
      receipt,
      {
        scope: "issue_media",
        projectId: "proj-a",
        buildingId: "bld-a",
        storageKey: "media/proj-a/" + "b".repeat(64) + ".png",
        fileName: "",
        packageId: "img-1",
      },
      "test-secret"
    ),
    true
  );

  assert.equal(
    verifyUploadReceipt(
      receipt,
      {
        scope: "issue_media",
        projectId: "proj-a",
        buildingId: "bld-other",
        storageKey: "media/proj-a/" + "b".repeat(64) + ".png",
        fileName: "",
        packageId: "img-1",
      },
      "test-secret"
    ),
    false
  );
});

test("R12: Desktop csproj versions, SQLite CurrentSchemaVersion, AboutForm, CHANGELOG, and Web handshake stay synchronized", () => {
  assert.match(DEFAULT_LATEST_CLIENT_VERSION, /^\d+\.\d+\.\d+\.\d+$/);
  const schemaNum = Number(DEFAULT_LATEST_SCHEMA_VERSION);
  assert.ok(Number.isInteger(schemaNum) && schemaNum >= 22);

  const status = evaluateClientHandshake({
    clientVersion: DEFAULT_LATEST_CLIENT_VERSION,
    schemaVersion: schemaNum,
    hostApp: "Navisworks",
  });
  assert.equal(status.clientUpdateStatus, "up_to_date");

  const repoRoot = path.resolve(rootDir, "..");
  const navisCsprojPath = path.join(repoRoot, "BIMIssueManager.AddIn.csproj");
  if (!fs.existsSync(navisCsprojPath)) return; // Web-only sparse checkout fallback

  const readVersionTags = (filePath) => {
    const xml = fs.readFileSync(filePath, "utf8");
    const tags = ["Version", "AssemblyVersion", "FileVersion", "InformationalVersion"];
    return tags.map((tag) => {
      const m = xml.match(new RegExp(`<${tag}>([^<]+)</${tag}>`));
      assert.ok(m, `Missing <${tag}> in ${path.basename(filePath)}`);
      return m[1].trim();
    });
  };

  for (const ver of readVersionTags(navisCsprojPath)) {
    assert.equal(ver, DEFAULT_LATEST_CLIENT_VERSION, "Navisworks .csproj version must match Web handshake");
  }
  const revitCsprojPath = path.join(repoRoot, "Revit", "BIMIssueManager.Revit.csproj");
  for (const ver of readVersionTags(revitCsprojPath)) {
    assert.equal(ver, DEFAULT_LATEST_CLIENT_VERSION, "Revit .csproj version must match Web handshake");
  }

  const issueDbSrc = fs.readFileSync(path.join(repoRoot, "Infrastructure", "SQLite", "IssueDatabase.cs"), "utf8");
  const schemaMatch = issueDbSrc.match(/internal\s+const\s+int\s+CurrentSchemaVersion\s*=\s*(\d+)\s*;/);
  assert.ok(schemaMatch, "IssueDatabase.CurrentSchemaVersion constant must be present");
  assert.equal(Number(schemaMatch[1]), schemaNum, "IssueDatabase.CurrentSchemaVersion must match DEFAULT_LATEST_SCHEMA_VERSION");

  const escapedVersion = DEFAULT_LATEST_CLIENT_VERSION.replace(/\./g, "\\.");
  const aboutSrc = fs.readFileSync(path.join(repoRoot, "Presentation", "AboutForm.cs"), "utf8");
  const aboutMatches = aboutSrc.match(new RegExp(`v${escapedVersion}`, "g")) ?? [];
  assert.ok(aboutMatches.length >= 2, `AboutForm.cs must mention v${DEFAULT_LATEST_CLIENT_VERSION} in both EN and TH highlights`);

  const changelogSrc = fs.readFileSync(path.join(repoRoot, "CHANGELOG.md"), "utf8");
  assert.match(changelogSrc, new RegExp(escapedVersion), `CHANGELOG.md must mention ${DEFAULT_LATEST_CLIENT_VERSION}`);
});

test("N05: commitDirectBuildingIssueSnapshotMutation deduplicates retried batchId and keeps recentDirectBatchIds ring buffer", async () => {
  const scope = {
    projectId: "11111111-1111-4111-8111-111111111111",
    buildingId: "22222222-2222-4222-8222-222222222222",
  };
  let committedRow = {
    project_id: scope.projectId,
    building_id: scope.buildingId,
    revision: 10,
    package_cursor: 1,
    watermark_package_id: "direct:batch-first",
    watermark_created_utc: "2026-12-13T10:00:00.000Z",
    issues_json: [sampleIssue({ id: scope.projectId, displayId: "ISSUE-001", assignee: "Somchai", status: "Open" })],
    tombstones_json: [],
    team_members_json: [],
    last_sync_json: {
      packageId: "direct:batch-first",
      sourceModelName: "m.nwf",
      sourceHostApp: "Autodesk Navisworks",
      coordinateMode: "Shared",
      issueCount: 1,
      imageCount: 0,
      beforeCount: 0,
      afterCount: 0,
      teamMemberCount: 0,
      tombstoneCount: 0,
      recentDirectBatchIds: ["batch-old-1", "batch-first"],
      deletedSourceTombstones: [],
    },
    issue_summary_json: { totalIssues: 1, openIssues: 1, closedIssues: 0 },
    updated_at_utc: "2026-12-13T10:00:00.000Z",
  };

  let rpcCalls = 0;
  const fakeSvc = {
    from: () => {
      const q = {
        select: () => q,
        eq: () => q,
        abortSignal: () => q,
        maybeSingle: async () => ({ data: [], error: null }),
        then: (resolve) => resolve({ data: [], error: null }),
      };
      return q;
    },
    rpc: (fn, args) => ({
      abortSignal: async () => {
        if (fn === "fn_commit_building_issue_snapshot") {
          rpcCalls++;
          committedRow = args.payload;
          return { data: true, error: null };
        }
        return { data: true, error: null };
      },
    }),
  };

  const cloudDirectStore = loadTsModule("src/lib/cloud-direct-store.ts", {
    "./building-issue-cache": loadTsModule("src/lib/building-issue-cache.ts"),
    "./cloud-direct-mutate": { applyCloudDirectMutations },
    "./cloud-issues-store": {
      decorateIssueMedia: (issues) => issues,
      excludeSuspendedTeamMembers: (m) => m,
      getBuildingIssueSnapshot: async () => ({ unchanged: true, revision: committedRow.revision, serverTimeUtc: "2026-12-13T10:00:00.000Z" }),
      isIssueWorkspaceId: () => true,
      isMissingIssueSnapshotSchema: () => false,
      listSuspendedProjectMembers: async () => [],
      loadSnapshot: async () => committedRow,
      syncCommittedProjection: async () => {},
    },
    "./r2-storage": signUploadReceipt ? loadTsModule("src/lib/r2-storage.ts") : {},
    "./supabase": { createServiceSupabase: () => fakeSvc },
  });

  // Retrying an older batch present in recentDirectBatchIds must return deduplicated without bumping revision
  const dupOld = await cloudDirectStore.commitDirectBuildingIssueSnapshotMutation({
    scope,
    request: { projectId: scope.projectId, buildingId: scope.buildingId, batchId: "batch-old-1", mutations: [] },
    actor: { displayName: "Somchai", email: "somchai@example.com" },
    isAdmin: true,
    client: fakeSvc,
  });
  assert.equal(dupOld.ok, true);
  assert.equal(dupOld.deduplicated, true);
  assert.equal(dupOld.revision, 10);
  assert.equal(rpcCalls, 0);

  // Fresh batch commits normally and appends batchId to recentDirectBatchIds
  const fresh = await cloudDirectStore.commitDirectBuildingIssueSnapshotMutation({
    scope,
    request: {
      projectId: scope.projectId,
      buildingId: scope.buildingId,
      batchId: "batch-new-1",
      mutations: [
        {
          id: scope.projectId,
          mode: "patch",
          changedFields: ["status"],
          issue: { id: scope.projectId, status: "InProgress", updatedAtUtc: "2026-12-13T10:01:00.000Z" },
        },
      ],
    },
    actor: { displayName: "Somchai", email: "somchai@example.com" },
    isAdmin: true,
    client: fakeSvc,
  });
  assert.equal(fresh.ok, true);
  assert.equal(fresh.revision, 11);
  assert.equal(rpcCalls, 1);
  assert.equal(committedRow.last_sync_json.recentDirectBatchIds.includes("batch-new-1"), true);

  // Retrying the newly committed batch also deduplicates cleanly
  const dupNew = await cloudDirectStore.commitDirectBuildingIssueSnapshotMutation({
    scope,
    request: { projectId: scope.projectId, buildingId: scope.buildingId, batchId: "batch-new-1", mutations: [] },
    actor: { displayName: "Somchai", email: "somchai@example.com" },
    isAdmin: true,
    client: fakeSvc,
  });
  assert.equal(dupNew.ok, true);
  assert.equal(dupNew.deduplicated, true);
  assert.equal(dupNew.revision, 11);
  assert.equal(rpcCalls, 1);
});

test("N05: /api/cloud-sync/mutate verifies multiple R2 objects in bounded parallel via mapWithConcurrency", async () => {
  const { NextRequest, NextResponse } = require("next/server");
  const buildingIssueCache = loadTsModule("src/lib/building-issue-cache.ts");
  const projectId = "11111111-1111-4111-8111-111111111111";
  const buildingId = "22222222-2222-4222-8222-222222222222";
  const r2Lib = loadTsModule("src/lib/r2-storage.ts");

  let inFlight = 0;
  let peakConcurrency = 0;
  let checkedKeys = 0;
  const images = Array.from({ length: 6 }, (_, i) => {
    const sha = String(i + 1).repeat(64).slice(0, 64);
    const id = `img-${i}`;
    return {
      img: { id, archivePackageId: "direct", archivePath: `images/i_${id}.png`, contentSha256: sha, imageRole: "Before", displayOrder: i },
      receipt: r2Lib.signUploadReceipt(
        { scope: "issue_media", projectId, buildingId, storageKey: `media/${projectId}/${sha}.png`, fileName: "", packageId: id },
        "test-secret"
      ),
    };
  });

  const route = loadTsModule("src/app/api/cloud-sync/mutate/route.ts", {
    "next/server": { NextResponse },
    "@/lib/building-issue-cache": buildingIssueCache,
    "@/lib/cloud-direct-mutate": loadTsModule("src/lib/cloud-direct-mutate.ts"),
    "@/lib/cloud-direct-store": {
      DIRECT_MEDIA_PACKAGE_ID: "direct",
      commitDirectBuildingIssueSnapshotMutation: async () => ({
        ok: true, revision: 2, serverTimeUtc: "2026-12-13T10:00:00.000Z", canonicalDisplayIds: {}, committedIssues: [], deletedIssueIds: [],
      }),
    },
    "@/lib/cloud-issues-store": { isIssueWorkspaceId: () => true },
    "@/lib/cloud-sync-desktop-auth": { authorizeDesktopCloudSync: async () => ({ ok: true, effectiveRole: "TeamAdmin", verifiedActor: "Admin", user: { email: "a@b.com" } }) },
    "@/lib/r2-storage": {
      ...r2Lib,
      isR2Configured: () => true,
      verifyUploadReceipt: (r, exp) => r2Lib.verifyUploadReceipt(r, exp, "test-secret"),
      verifyR2ObjectExists: async () => {
        checkedKeys++;
        inFlight++;
        peakConcurrency = Math.max(peakConcurrency, inFlight);
        await new Promise((r) => setTimeout(r, 15));
        inFlight--;
        return { ok: true, contentLength: 100 };
      },
    },
    "@/lib/server-auth": {
      extractBearerToken: () => "tok",
      authenticateWebRequest: async () => ({ ok: true, user: { displayName: "Admin", email: "a@b.com", isSuperAdmin: true, projectRole: "TeamAdmin" } }),
    },
  });

  const mediaReceipts = Object.fromEntries(images.map(({ img, receipt }) => [img.id, receipt]));
  const resp = await route.POST(new NextRequest("https://portal.test/api/cloud-sync/mutate", {
    method: "POST",
    body: JSON.stringify({
      projectId,
      buildingId,
      sourceClient: "navisworks",
      mutations: [{ id: "iss-1", mode: "upsert", issue: { id: "iss-1", title: "T" }, upsertImages: images.map((x) => x.img), mediaReceipts }],
    }),
  }));
  const json = await resp.json();
  assert.equal(json.ok, true);
  assert.equal(checkedKeys, 6);
  assert.ok(peakConcurrency >= 2, `Expected parallel R2 existence checks, observed peak=${peakConcurrency}`);
});

test("N01: applyCloudDirectMutations protects lastSync.customFields from non-admins and empty arrays", () => {
  const existingFields = [
    { id: "cf-1", name: "Discipline", fieldType: "Text", displayOrder: 1, isRequired: false, isActive: true },
  ];
  const baseIssue = sampleIssue({ assignee: "Somchai", status: "Open" });
  const nonAdminRes = applyCloudDirectMutations({
    existingIssues: [baseIssue],
    existingTombstones: [],
    teamMembers: [],
    lastSync: {
      packageId: "direct:p0",
      sourceModelName: "m.nwf",
      sourceHostApp: "Autodesk Navisworks",
      coordinateMode: "Shared",
      issueCount: 1,
      imageCount: 0,
      beforeCount: 0,
      afterCount: 0,
      teamMemberCount: 0,
      tombstoneCount: 0,
      customFields: existingFields,
      deletedSourceTombstones: [],
    },
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-nonadmin",
      customFields: [],
      mutations: [
        {
          id: baseIssue.id,
          mode: "patch",
          changedFields: ["status"],
          issue: { id: baseIssue.id, status: "InProgress", updatedAtUtc: "2026-12-13T10:05:00.000Z" },
        },
      ],
    },
    actor: { displayName: "Somchai", email: "somchai@example.com" },
    isAdmin: false,
    serverTimeUtc: "2026-12-13T10:05:00.000Z",
  });
  assert.equal(nonAdminRes.ok, true);
  assert.deepEqual(nonAdminRes.lastSync?.customFields, existingFields);

  const nonAdminReplaceRes = applyCloudDirectMutations({
    existingIssues: [baseIssue],
    existingTombstones: [],
    teamMembers: [],
    lastSync: nonAdminRes.lastSync,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-nonadmin-2",
      customFields: [
        { id: "cf-evil", name: "Tampered", fieldType: "Text", displayOrder: 1, isRequired: false, isActive: true },
      ],
      mutations: [
        {
          id: baseIssue.id,
          mode: "patch",
          changedFields: ["status"],
          issue: { id: baseIssue.id, status: "Pending", updatedAtUtc: "2026-12-13T10:06:00.000Z" },
        },
      ],
    },
    actor: { displayName: "Somchai", email: "somchai@example.com" },
    isAdmin: false,
    serverTimeUtc: "2026-12-13T10:06:00.000Z",
  });
  assert.equal(nonAdminReplaceRes.ok, true);
  assert.deepEqual(nonAdminReplaceRes.lastSync?.customFields, existingFields);

  const adminEmptyRes = applyCloudDirectMutations({
    existingIssues: [baseIssue],
    existingTombstones: [],
    teamMembers: [],
    lastSync: nonAdminRes.lastSync,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-admin-empty",
      customFields: [],
      mutations: [],
    },
    actor: { displayName: "Admin", email: "admin@example.com" },
    isAdmin: true,
    serverTimeUtc: "2026-12-13T10:07:00.000Z",
  });
  assert.equal(adminEmptyRes.ok, true);
  assert.deepEqual(adminEmptyRes.lastSync?.customFields, existingFields);

  const updatedFields = [
    ...existingFields,
    { id: "cf-2", name: "Zone", fieldType: "Text", displayOrder: 2, isRequired: true, isActive: true },
  ];
  const adminUpdateRes = applyCloudDirectMutations({
    existingIssues: [baseIssue],
    existingTombstones: [],
    teamMembers: [],
    lastSync: nonAdminRes.lastSync,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-admin-update",
      customFields: updatedFields,
      mutations: [],
    },
    actor: { displayName: "Admin", email: "admin@example.com" },
    isAdmin: true,
    serverTimeUtc: "2026-12-13T10:08:00.000Z",
  });
  assert.equal(adminUpdateRes.ok, true);
  assert.deepEqual(adminUpdateRes.lastSync?.customFields, updatedFields);
});

test("Audit #1/#2/#3/#4: Attachment archivePath parity, RBAC collision block, RLS lockdown & global suspend", () => {
  const bimsyncParser = loadTsModule("src/lib/bimsync-parser.ts");
  assert.equal(bimsyncParser.isIssueMediaArchivePath("files/iss_att_spec.pdf", "attachment"), true);
  assert.equal(bimsyncParser.isIssueMediaArchivePath("attachments/iss_att_spec.pdf", "attachment"), true);
  assert.equal(bimsyncParser.isIssueMediaArchivePath("files/iss_att_spec.pdf", "image"), false);

  const presignSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-sync/media-presign/route.ts"), "utf8");
  assert.match(presignSrc, /`files\/\$\{sanitizeR2Segment\(issueId/);
  assert.match(presignSrc, /endsWith\(`\.\$\{ext\}`\)/);

  // Audit #2: Colliding displayName ("Alice") for bob@corp.com must NOT gain Alice's Assignee or Draft rights.
  const team = [
    { id: "tm-alice", displayName: "Alice", email: "alice@corp.com", role: "MEP" },
    { id: "tm-bob", displayName: "Bob", email: "bob@corp.com", role: "AR" },
  ];
  const aliceAssigned = sampleIssue({ id: "aaaaaaaa-1111-4111-8111-111111111111", assignee: "Alice", status: "Open", isPublished: true });
  const aliceDraft = sampleIssue({ id: "aaaaaaaa-2222-4111-8111-111111111111", createdBy: "Alice", assignee: "Alice", status: "Open", isPublished: false });

  const spoofEdit = applyCloudDirectMutations({
    existingIssues: [aliceAssigned, aliceDraft],
    existingTombstones: [],
    teamMembers: team,
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-spoof-edit",
      mutations: [{ id: aliceAssigned.id, mode: "patch", changedFields: ["status"], issue: { id: aliceAssigned.id, status: "Pending", updatedAtUtc: "2026-12-13T10:10:00.000Z" } }],
    },
    actor: { displayName: "Alice", email: "bob@corp.com" },
    isAdmin: false,
    serverTimeUtc: "2026-12-13T10:10:00.000Z",
  });
  assert.equal(spoofEdit.ok, false);
  assert.equal(spoofEdit.status, 403);

  const spoofDraftDel = applyCloudDirectMutations({
    existingIssues: [aliceAssigned, aliceDraft],
    existingTombstones: [],
    teamMembers: team,
    request: { projectId: "proj-1", buildingId: "bld-1", batchId: "b-spoof-del", mutations: [], deleteIssueIds: [aliceDraft.id] },
    actor: { displayName: "Alice", email: "bob@corp.com" },
    isAdmin: false,
    serverTimeUtc: "2026-12-13T10:11:00.000Z",
  });
  assert.equal(spoofDraftDel.ok, false);
  assert.equal(spoofDraftDel.status, 403);

  // Audit #3 & #4: Migration 017 revokes direct raw snapshot SELECT, pull requires admin, global suspend updates project_members.
  const mig017 = fs.readFileSync(path.join(rootDir, "supabase/migrations/017_lockdown_snapshot_rls_and_realtime_signal.sql"), "utf8");
  assert.ok(mig017.includes("REVOKE ALL ON public.cloud_building_issue_snapshots FROM anon, authenticated"));
  assert.ok(mig017.includes("ALTER PUBLICATION supabase_realtime ADD TABLE public.cloud_building_revision_signals"));
  const pullSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-sync/pull/route.ts"), "utf8");
  assert.ok(!pullSrc.includes('minRole: "member"'));
  const memberStatusSrc = fs.readFileSync(path.join(rootDir, "src/app/api/auth/member-status/route.ts"), "utf8");
  assert.ok(memberStatusSrc.includes("is_suspended: action === \"suspend\""));
});

test("Audit #13/#14: Mutate checks real R2 contentLength, media proxy streams, and stale status patch preserves closedBy/closedAtUtc", () => {
  const mutateSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-sync/mutate/route.ts"), "utf8");
  assert.match(mutateSrc, /exists\.contentLength\s*>\s*maxBytes/);
  const mediaRouteSrc = fs.readFileSync(path.join(rootDir, "src/app/api/issues/media/route.ts"), "utf8");
  assert.match(mediaRouteSrc, /proxied\.body/);

  const closedIssue = sampleIssue({
    id: "bbbbbbbb-1111-4111-8111-111111111111",
    assignee: "Bob",
    status: "Closed",
    closedBy: "Alice",
    closedAtUtc: "2026-12-13T10:05:00.000Z",
    updatedAtUtc: "2026-12-13T10:05:00.000Z",
    timeline: [
      { id: "tl-close", kind: "StatusChanged", category: "STATUS", actor: "Alice", occurredAtUtc: "2026-12-13T10:05:00.000Z", fieldName: "Status", previousValue: "Open", newValue: "Closed" },
    ],
  });

  const stalePatchRes = applyCloudDirectMutations({
    existingIssues: [closedIssue],
    existingTombstones: [],
    teamMembers: [{ id: "tm-bob", displayName: "Bob", email: "bob@corp.com", role: "MEP" }],
    request: {
      projectId: "proj-1",
      buildingId: "bld-1",
      batchId: "b-stale-status",
      mutations: [
        {
          id: closedIssue.id,
          mode: "patch",
          changedFields: ["status"],
          issue: { id: closedIssue.id, status: "InProgress", updatedAtUtc: "2026-12-13T10:00:00.000Z" },
        },
      ],
    },
    actor: { displayName: "Bob", email: "bob@corp.com" },
    isAdmin: false,
    serverTimeUtc: "2026-12-13T10:06:00.000Z",
  });
  assert.equal(stalePatchRes.ok, true);
  const resulting = stalePatchRes.issues.find((i) => i.id === closedIssue.id);
  assert.equal(resulting?.status, "Closed");
  assert.equal(resulting?.closedBy, "Alice");
  assert.equal(resulting?.closedAtUtc, "2026-12-13T10:05:00.000Z");
});

test("Audit round-2 #4/#5: Cloud model R2 cleanup uses after(), workspace store bounds auth lookups & deletes parent first, presign blocks dangerous extensions", () => {
  const modelsRouteSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-models/route.ts"), "utf8");
  assert.match(modelsRouteSrc, /after\(async\s*\(\)\s*=>/);
  const wsStoreSrc = fs.readFileSync(path.join(rootDir, "src/lib/cloud-workspace-store.ts"), "utf8");
  assert.match(wsStoreSrc, /mapWithConcurrency\(uniqueUids,\s*8/);
  assert.ok(wsStoreSrc.indexOf('svc.from("projects").delete()') < wsStoreSrc.indexOf('svc.from("cloud_sync_tokens").delete()'));
  const sharedSrc = fs.readFileSync(path.join(rootDir, "src/lib/cloud-sync-shared.ts"), "utf8");
  for (const ext of ["chm", "iso", "jar", "vhd", "url"]) {
    assert.ok(sharedSrc.includes(`"${ext}"`), `Blocked extension '${ext}' must be in cloud-sync-shared`);
  }
});

test("Refactor v4.1.0.2: Upload limits and blocklist share cloud-sync-shared (25 MB) and dead libs are removed", () => {
  const shared = loadTsModule("src/lib/cloud-sync-shared.ts");
  assert.equal(shared.MAX_IMAGE_BYTES, 25 * 1024 * 1024);
  assert.equal(shared.MAX_ATTACHMENT_BYTES, 25 * 1024 * 1024);
  assert.ok(shared.BLOCKED_ATTACHMENT_EXTENSIONS.has("chm"));

  const presignSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-sync/media-presign/route.ts"), "utf8");
  const mutateSrc = fs.readFileSync(path.join(rootDir, "src/app/api/cloud-sync/mutate/route.ts"), "utf8");
  assert.match(presignSrc, /from "@\/lib\/cloud-sync-shared"/);
  assert.match(mutateSrc, /from "@\/lib\/cloud-sync-shared"/);
  assert.ok(!presignSrc.includes("const MAX_ATTACHMENT_BYTES"));
  assert.ok(!mutateSrc.includes("const MAX_ATTACHMENT_BYTES"));

  for (const rel of ["src/lib/gas-import.ts", "src/lib/room-csv-export.ts", "src/lib/cloud-issues-relational.ts"]) {
    assert.equal(fs.existsSync(path.join(rootDir, rel)), false, `${rel} should be deleted`);
  }
});
