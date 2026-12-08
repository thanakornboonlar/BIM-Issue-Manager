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

test("cloud-client-handshake defaults match v4.0.0.0 and schema v22", () => {
  assert.equal(DEFAULT_LATEST_CLIENT_VERSION, "4.0.0.0");
  assert.equal(DEFAULT_LATEST_SCHEMA_VERSION, "22");
  const status = evaluateClientHandshake({
    clientVersion: "4.0.0.0",
    schemaVersion: 22,
    hostApp: "Navisworks",
  });
  assert.equal(status.clientUpdateStatus, "up_to_date");
});
