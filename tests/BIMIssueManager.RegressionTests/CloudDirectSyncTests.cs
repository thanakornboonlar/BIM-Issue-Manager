using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunCloudDirectSyncTests()
        {
            RunPure("CloudDirect: MapHistoryFieldsToCloudFields maps Desktop history fields and custom fields accurately", () =>
            {
                var mapped = CloudDirectSyncEngine.MapHistoryFieldsToCloudFields(new[]
                {
                    "Status",
                    "Watchers",
                    "CF:Discipline",
                    "PinMeters",
                    "ViewpointReference",
                    "CameraPose",
                    "ElementRefs"
                });

                True(mapped.Contains("status"), "Expected status");
                True(mapped.Contains("closedBy"), "Expected closedBy");
                True(mapped.Contains("closedAtUtc"), "Expected closedAtUtc");
                True(mapped.Contains("watchers"), "Expected watchers");
                True(mapped.Contains("customFieldValues"), "Expected customFieldValues");
                True(mapped.Contains("pinMetersX"), "Expected pinMetersX");
                True(mapped.Contains("pinMetersY"), "Expected pinMetersY");
                True(mapped.Contains("pinMetersZ"), "Expected pinMetersZ");
                True(mapped.Contains("viewpointReference"), "Expected viewpointReference");
                True(mapped.Contains("cameraPose"), "Expected cameraPose");
                True(mapped.Contains("elementRefs"), "Expected elementRefs");
            });

            RunPure("CloudDirect: DataContractJsonSerializer round-trips nullable spatial metadata and dictionaries", () =>
            {
                var dto = new CloudDirectSnapshotResponseDto
                {
                    Ok = true,
                    Revision = 42,
                    ServerTimeUtc = "2026-12-08T06:00:00.000Z",
                    Issues = new List<CloudDirectIssueDto>
                    {
                        new CloudDirectIssueDto
                        {
                            Id = Guid.NewGuid().ToString("D"),
                            DisplayId = "ISSUE-029",
                            Title = "Siding clash",
                            Status = "Open",
                            Priority = "Normal",
                            IsPublished = true,
                            PinMetersX = 12.345,
                            PinMetersY = -6.78,
                            PinMetersZ = 3.2,
                            Watchers = new List<string> { "Thanakorn" },
                            CustomFieldValues = new Dictionary<string, string>
                            {
                                { Guid.Empty.ToString("D"), "Zone A" }
                            }
                        }
                    }
                };

                var json = CloudSyncClient.Serialize(dto);
                True(json.Contains("\"pinMetersX\":12.345"), "Expected nullable pinMetersX JSON");
                True(json.Contains("\"isPublished\":true"), "Expected nullable isPublished JSON");

                var roundTrip = CloudSyncClient.TryDeserialize<CloudDirectSnapshotResponseDto>(json);
                True(roundTrip != null, "Deserialized DTO should not be null");
                Equal(42L, roundTrip.Revision);
                Equal(1, roundTrip.Issues.Count);
                Equal(12.345, roundTrip.Issues[0].PinMetersX.Value);
                Equal(true, roundTrip.Issues[0].IsPublished.Value);
                Equal("Zone A", roundTrip.Issues[0].CustomFieldValues[Guid.Empty.ToString("D")]);
            });

            RunSqlite("CloudDirect: Schema v22 CloudSyncState & PendingCloudMutations coalescing, suppression, and guard", scope =>
            {
                var db = scope.Database;
                db.CloudOutboxEnabled = false;

                var disabledIssue = new Issue("No outbox issue", "desc", IssueStatus.Open, IssuePriority.Normal, "Alice");
                db.Add(disabledIssue);
                Equal(0, db.GetPendingCloudMutationCount());

                db.CloudOutboxEnabled = true;

                // Suppressed writes must never enqueue outbox rows.
                using (db.SuppressLocalMutationNotifications())
                {
                    var suppressedIssue = new Issue("Suppressed issue", "desc", IssueStatus.Open, IssuePriority.Normal, "Alice");
                    db.Add(suppressedIssue);
                }
                Equal(0, db.GetPendingCloudMutationCount());

                // Add + Update coalesces into single Upsert.
                var issueA = new Issue("Issue A", "desc A", IssueStatus.Open, IssuePriority.Normal, "Somchai", watchers: new[] { "Thanakorn" });
                db.Add(issueA);
                issueA.Update("Issue A", "desc A", IssueStatus.InProgress, IssuePriority.High, "Somchai");
                db.Update(issueA);

                var pending = db.GetPendingCloudMutations();
                Equal(1, pending.Count);
                Equal("Upsert", pending[0].Kind);
                Equal(issueA.Id, pending[0].IssueId);
                db.RemovePendingCloudMutations(new[] { pending[0].Seq });
                Equal(0, db.GetPendingCloudMutationCount());

                // Sequential Patches union ChangedFields cleanly without overwriting untouched fields.
                issueA.Update("Issue A", "desc A", IssueStatus.Closed, IssuePriority.High, "Somchai");
                db.Update(issueA);
                issueA.Update("Issue A", "desc A", IssueStatus.Closed, IssuePriority.High, "Somchai", level: "L02", location: "Grid B");
                db.Update(issueA);

                pending = db.GetPendingCloudMutations();
                Equal(1, pending.Count);
                Equal("Patch", pending[0].Kind);
                True(pending[0].ChangedFields.Contains("Status"), "Expected Status field");
                True(pending[0].ChangedFields.Contains("Location"), "Expected Location field");
                True(pending[0].ChangedFields.Contains("Level"), "Expected Level field");

                // Delete supersedes prior Patch/Comment/Media rows.
                db.DeleteIssue(issueA.Id);
                pending = db.GetPendingCloudMutations();
                Equal(1, pending.Count);
                Equal("Delete", pending[0].Kind);

                // CloudSyncState round-trip preserves Project/Building/Revision without dirtying outbox.
                db.SetCloudSyncState("proj-1", "bld-1", 17, DateTime.UtcNow);
                db.GetCloudSyncState(out var pId, out var bId, out var rev, out var syncedUtc);
                Equal("proj-1", pId);
                Equal("bld-1", bId);
                Equal(17L, rev);
                True(syncedUtc.HasValue, "Expected syncedUtc to be set");
            });

            RunFiles("CloudDirect: BuildMutateRequestFromOutbox & FlushOutbox handle 200 OK, 403 RBAC, and Offline errors", scope =>
            {
                var db = scope.Database;
                var imgSvc = new IssueImageService(db);
                var attSvc = new IssueAttachmentService(db);
                db.CloudOutboxEnabled = true;

                var binding = new CloudSyncBinding
                {
                    ApiBaseUrl = "https://portal.test",
                    ProjectId = "11111111-1111-4111-8111-111111111111",
                    BuildingId = "22222222-2222-4222-8222-222222222222",
                    EffectiveRole = "Assignee"
                };

                var issue = new Issue("Patch test", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai", watchers: new[] { "Thanakorn" });
                using (db.SuppressLocalMutationNotifications())
                {
                    db.Add(issue);
                }
                Equal(0, db.GetPendingCloudMutationCount());

                // Edit ONLY Status and attach an image
                issue.Update("Patch test", "desc", IssueStatus.InProgress, IssuePriority.Normal, "Somchai");
                db.Update(issue);

                using (var bmp = new Bitmap(4, 4))
                {
                    imgSvc.AddSnapshot(issue.Id, bmp);
                }

                var engine = new CloudDirectSyncEngine(db, imgSvc, attSvc, scope.ModelKey, "model.nwf", "navisworks", "Autodesk Navisworks");

                // 1. Transient failure retains outbox and increments attempt count.
                CloudDirectMutateRequestDto capturedReq = null;
                var runErr = new ChannelSyncRunResult();
                Throws<InvalidOperationException>(() =>
                {
                    engine.FlushOutbox(
                        binding,
                        req => new CloudDirectMediaPresignResponseDto
                        {
                            Ok = true,
                            Items = req.Files.Select(f => new CloudDirectMediaPresignItemDto
                            {
                                MediaId = f.MediaId,
                                AlreadyExists = true,
                                R2Key = "media/p/" + f.Sha256 + ".png",
                                ArchivePackageId = "direct",
                                ArchivePath = "images/" + f.IssueId + "_" + f.MediaId + ".png",
                                UploadReceipt = "receipt-1"
                            }).ToList()
                        },
                        (u, b, ct) => { },
                        req =>
                        {
                            capturedReq = req;
                            return new CloudDirectMutateResponseDto
                            {
                                Ok = false,
                                StatusCode = HttpStatusCode.ServiceUnavailable,
                                Error = "Server busy"
                            };
                        },
                        runErr,
                        out _);
                });

                True(capturedReq != null, "Mutate request should be captured");
                Equal(1, capturedReq.Mutations.Count);
                Equal("patch", capturedReq.Mutations[0].Mode);
                True(capturedReq.Mutations[0].ChangedFields.Contains("status"), "Expected status in changedFields");
                True(!capturedReq.Mutations[0].ChangedFields.Contains("watchers"), "Untouched watchers must not be in changedFields");
                Equal(1, capturedReq.Mutations[0].UpsertImages.Count);
                True(db.GetPendingCloudMutationCount() > 0, "Transient error must retain outbox rows");

                // 2. 200 OK flushes outbox cleanly and adopts canonical display ID.
                var runOk = new ChannelSyncRunResult();
                var flushed = engine.FlushOutbox(
                    binding,
                    req => new CloudDirectMediaPresignResponseDto
                    {
                        Ok = true,
                        Items = req.Files.Select(f => new CloudDirectMediaPresignItemDto
                        {
                            MediaId = f.MediaId,
                            AlreadyExists = true,
                            R2Key = "media/p/" + f.Sha256 + ".png",
                            ArchivePackageId = "direct",
                            ArchivePath = "images/" + f.IssueId + "_" + f.MediaId + ".png",
                            UploadReceipt = "receipt-1"
                        }).ToList()
                    },
                    (u, b, ct) => { },
                    req => new CloudDirectMutateResponseDto
                    {
                        Ok = true,
                        StatusCode = HttpStatusCode.OK,
                        Revision = 5,
                        CanonicalDisplayIds = new Dictionary<string, string>
                        {
                            { issue.Id.ToString("D").ToLowerInvariant(), "ISSUE-099" }
                        }
                    },
                    runOk,
                    out var refreshNeeded);

                True(flushed, "Expected outbox flush to succeed");
                True(!refreshNeeded, "200 OK should not require RBAC rollback pull");
                True(runOk.PushedDelta, "Expected PushedDelta=true");
                Equal(0, db.GetPendingCloudMutationCount());
                Equal("ISSUE-099", db.GetAll().Single(i => i.Id == issue.Id).DisplayId);

                // 3. 403 RBAC clears rejected outbox rows and requests full snapshot refresh.
                issue.Update("Patch test", "desc", IssueStatus.Closed, IssuePriority.Normal, "Somchai");
                db.Update(issue);
                True(db.GetPendingCloudMutationCount() > 0, "Expected patch queued before 403 test");

                var runForbidden = new ChannelSyncRunResult();
                var ok403 = engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    req => new CloudDirectMutateResponseDto
                    {
                        Ok = false,
                        StatusCode = HttpStatusCode.Forbidden,
                        Error = "Watcher cannot change status",
                        ViolatedIssueIds = new List<string> { issue.Id.ToString("D") }
                    },
                    runForbidden,
                    out var rbacRefresh);

                True(!ok403, "403 should return false");
                True(rbacRefresh, "403 should request snapshot rollback refresh");
                Equal(0, db.GetPendingCloudMutationCount());
                True(runForbidden.ErrorMessage.Contains("Watcher"), "Expected 403 error message on runResult");
            });

            RunFiles("CloudDirect: ApplySnapshotToDatabase hydrates issues, preserves .nwf ViewpointReference & initial local issues", scope =>
            {
                var db = scope.Database;
                var imgSvc = new IssueImageService(db);
                var attSvc = new IssueAttachmentService(db);
                db.CloudOutboxEnabled = true;

                var binding = new CloudSyncBinding
                {
                    ApiBaseUrl = "https://portal.test",
                    ProjectId = "11111111-1111-4111-8111-111111111111",
                    BuildingId = "22222222-2222-4222-8222-222222222222"
                };

                var vpId = Guid.NewGuid().ToString("D");
                var sharedIssue = new Issue(
                    Guid.NewGuid(),
                    "Original title",
                    "Original desc",
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    "Somchai",
                    DateTime.UtcNow.AddMinutes(-20),
                    DateTime.UtcNow.AddMinutes(-10),
                    IssueSourceType.Manual,
                    null,
                    vpId);
                var localOnlyIssue = new Issue("Local before cloud connect", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                var deletedOnServer = new Issue("To delete from server", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");

                using (db.SuppressLocalMutationNotifications())
                {
                    db.Add(sharedIssue);
                    db.Add(localOnlyIssue);
                    db.Add(deletedOnServer);
                }
                Equal(0, db.GetPendingCloudMutationCount());

                byte[] fakePng;
                using (var bmp = new Bitmap(4, 4))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    fakePng = ms.ToArray();
                }

                var newRemoteId = Guid.NewGuid();
                var remoteImgId = Guid.NewGuid();
                var remoteAttId = Guid.NewGuid();
                var snap = new CloudDirectSnapshotResponseDto
                {
                    Ok = true,
                    Revision = 12,
                    DeletedIssueIds = new List<string> { deletedOnServer.Id.ToString("D") },
                    Issues = new List<CloudDirectIssueDto>
                    {
                        new CloudDirectIssueDto
                        {
                            Id = sharedIssue.Id.ToString("D"),
                            DisplayId = "ISSUE-005",
                            Title = "Updated from Web",
                            Status = "InReview",
                            Priority = "High",
                            Assignee = "Somchai",
                            Watchers = new List<string> { "Thanakorn" },
                            ViewpointReference = "",
                            UpdatedAtUtc = DateTime.UtcNow.ToString("o")
                        },
                        new CloudDirectIssueDto
                        {
                            Id = newRemoteId.ToString("D"),
                            DisplayId = "ISSUE-020",
                            Title = "Created on Web",
                            Status = "Open",
                            Priority = "Normal",
                            Assignee = "Somchai",
                            CreatedBy = "Web User",
                            UpdatedBy = "Web User",
                            UpdatedAtUtc = DateTime.UtcNow.ToString("o"),
                            Timeline = new List<CloudDirectTimelineEntryDto>
                            {
                                new CloudDirectTimelineEntryDto
                                {
                                    Id = "c-" + Guid.NewGuid().ToString("D"),
                                    Kind = "CommentAdded",
                                    Category = "COMMENT",
                                    Actor = "Web User",
                                    OccurredAtUtc = DateTime.UtcNow.ToString("o"),
                                    CommentBody = "Please check duct clearance"
                                }
                            },
                            Images = new List<CloudDirectMediaRefDto>
                            {
                                new CloudDirectMediaRefDto
                                {
                                    Id = remoteImgId.ToString("D"),
                                    ImageRole = "After",
                                    DisplayOrder = 0,
                                    MediaUrl = "/api/issues/media?kind=image&id=" + remoteImgId.ToString("D")
                                }
                            },
                            Attachments = new List<CloudDirectMediaRefDto>
                            {
                                new CloudDirectMediaRefDto
                                {
                                    Id = remoteAttId.ToString("D"),
                                    FileName = "spec.txt",
                                    FileSizeBytes = 5,
                                    MediaUrl = "/api/issues/media?kind=attachment&id=" + remoteAttId.ToString("D")
                                }
                            }
                        }
                    }
                };

                var engine = new CloudDirectSyncEngine(db, imgSvc, attSvc, scope.ModelKey, "model.nwf", "navisworks", "Autodesk Navisworks");
                var run = new ChannelSyncRunResult();
                engine.ApplySnapshotToDatabase(
                    binding,
                    snap,
                    url => url.Contains("kind=image") ? fakePng : Encoding.UTF8.GetBytes("hello"),
                    isPullOnly: false,
                    previousRevision: 0,
                    runResult: run);

                var all = db.GetAll().ToDictionary(i => i.Id);
                True(!all.ContainsKey(deletedOnServer.Id), "Deleted server issue must be removed");
                True(all.ContainsKey(newRemoteId), "New remote issue must be inserted");
                Equal("ISSUE-020", all[newRemoteId].DisplayId);
                Equal("ISSUE-005", all[sharedIssue.Id].DisplayId);
                Equal("Updated from Web", all[sharedIssue.Id].Title);
                Equal(IssueStatus.InReview, all[sharedIssue.Id].Status);
                Equal(vpId, all[sharedIssue.Id].ViewpointReference);
                Equal(1, db.GetComments(newRemoteId).Count);
                Equal(1, db.GetIssueImages(newRemoteId).Count);
                Equal(1, db.GetIssueAttachments(newRemoteId).Count);

                // Initial upgrade (previousRevision == 0) must auto-enqueue local-only issue as Upsert.
                var pending = db.GetPendingCloudMutations();
                Equal(1, pending.Count);
                Equal("Upsert", pending[0].Kind);
                Equal(localOnlyIssue.Id, pending[0].IssueId);
                Equal(1, run.AddedCount);
                Equal(1, run.DeletedCount);
                Equal(1, run.CommentsAppended);
                Equal(1, run.ImagesAdded);
                Equal(1, run.AttachmentsAdded);
            });

            RunFiles("CloudDirect: clears obsolete v3.x retained conflict files when Cloud-Direct revision is active", scope =>
            {
                var db = scope.Database;
                var imgSvc = new IssueImageService(db);
                var attSvc = new IssueAttachmentService(db);
                var syncSvc = new IssueSyncService(db, imgSvc, attSvc);
                var conflictRoot = Path.Combine(scope.Root, "cloud-conflicts-cleanup");

                var binding = new CloudSyncBinding
                {
                    ApiBaseUrl = "https://portal.test",
                    ProjectId = "11111111-1111-4111-8111-111111111111",
                    BuildingId = "22222222-2222-4222-8222-222222222222",
                    Token = "test-token",
                    AutoSyncEnabled = true
                };

                // 1. Before initial Cloud-Direct revision (rev == 0), retained conflict packages stay intact until explicitly cleared.
                string retainedPkg;
                string retainedBasis;
                using (var seedCoord = new CloudSyncCoordinator(
                    db,
                    syncSvc,
                    binding,
                    scope.ModelKey,
                    "model.nwf",
                    persistBinding: null,
                    enableBackgroundTimers: false,
                    conflictRetentionRoot: conflictRoot))
                {
                    Directory.CreateDirectory(seedCoord.ConflictDirectory);
                    var legacyId = Guid.NewGuid().ToString("D");
                    retainedPkg = Path.Combine(seedCoord.ConflictDirectory, legacyId + ".bimsync");
                    retainedBasis = Path.Combine(seedCoord.ConflictDirectory, legacyId + ".basis");
                    File.WriteAllText(retainedPkg, "legacy-package");
                    File.WriteAllText(retainedBasis, DateTime.UtcNow.ToString("o"));
                }

                using (var preMigration = new CloudSyncCoordinator(
                    db,
                    syncSvc,
                    binding,
                    scope.ModelKey,
                    "model.nwf",
                    persistBinding: null,
                    enableBackgroundTimers: false,
                    conflictRetentionRoot: conflictRoot))
                {
                    Equal(1, preMigration.PendingConflictCount);
                    Equal(ChannelAutoSyncStatus.Conflict, preMigration.CurrentSnapshot.Status);
                    Equal(1, preMigration.ClearLegacyConflictPackages());
                    Equal(0, preMigration.PendingConflictCount);
                    Equal(ChannelAutoSyncStatus.Synced, preMigration.CurrentSnapshot.Status);
                    True(!File.Exists(retainedPkg), "Explicit cleanup should delete legacy .bimsync");
                    True(!File.Exists(retainedBasis), "Explicit cleanup should delete legacy .basis");

                    // 2. Once Cloud-Direct revision > 0 is persisted, coordinator startup clears any stale v3.x files automatically.
                    db.SetCloudSyncState(binding.ProjectId, binding.BuildingId, 7, DateTime.UtcNow);
                    Directory.CreateDirectory(preMigration.ConflictDirectory);
                    File.WriteAllText(retainedPkg, "stale-v3-package");
                    File.WriteAllText(retainedBasis, DateTime.UtcNow.ToString("o"));
                }

                using (var postMigration = new CloudSyncCoordinator(
                    db,
                    syncSvc,
                    binding,
                    scope.ModelKey,
                    "model.nwf",
                    persistBinding: null,
                    enableBackgroundTimers: false,
                    conflictRetentionRoot: conflictRoot))
                {
                    Equal(0, postMigration.PendingConflictCount);
                    Equal(ChannelAutoSyncStatus.Synced, postMigration.CurrentSnapshot.Status);
                    True(!File.Exists(retainedPkg), "Startup cleanup should delete stale .bimsync when Cloud-Direct revision > 0");
                    True(!File.Exists(retainedBasis), "Startup cleanup should delete stale .basis when Cloud-Direct revision > 0");
                }
            });

            RunFiles("CloudDirect Phase 1: R01 binding isolation & safe switch, R02/N03 InFlight outbox, R03 LastPushedRevision, N01 customFields, N02 AsyncLocal", scope =>
            {
                var db = scope.Database;
                var imgSvc = new IssueImageService(db);
                var attSvc = new IssueAttachmentService(db);
                var engine = new CloudDirectSyncEngine(db, imgSvc, attSvc, scope.ModelKey, "model.nwf", "navisworks", "Autodesk Navisworks");

                var proj = "11111111-1111-4111-8111-111111111111";
                var bldA = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
                var bldB = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb";

                // Seed a local Building A issue + Pending mutation while bound to Building A.
                db.SetCloudSyncState(proj, bldA, 100, DateTime.UtcNow);
                db.CloudOutboxEnabled = true;
                db.CloudOutboxProjectId = proj;
                db.CloudOutboxBuildingId = bldA;

                var issueA = new Issue("Building A Issue", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                db.Add(issueA);
                Equal(1, db.GetPendingCloudMutationCount(proj, bldA));
                Equal(0, db.GetPendingCloudMutationCount(proj, bldB));

                // R01: Switching to Building B must NOT claim Building A outbox or auto-enqueue Building A issues onto Building B.
                var bindingB = new CloudSyncBinding { ApiBaseUrl = "https://portal.test", ProjectId = proj, BuildingId = bldB, EffectiveRole = "TeamAdmin" };
                var claimedB = db.ClaimPendingCloudMutations(proj, bldB, "batch-b");
                Equal(0, claimedB.Count);

                var runSwitch = new ChannelSyncRunResult();
                engine.ApplySnapshotToDatabase(
                    bindingB,
                    new CloudDirectSnapshotResponseDto { Ok = true, Revision = 3, Issues = new List<CloudDirectIssueDto>() },
                    downloadMediaFn: null,
                    isPullOnly: false,
                    previousRevision: 0,
                    runResult: runSwitch,
                    enqueueLocalOnlyOnInitialSync: false);
                Equal(0, db.GetPendingCloudMutationCount(proj, bldB));
                Equal(1, db.GetPendingCloudMutationCount(proj, bldA));

                // Restore binding A context & flush issueA (test R03 + R02 + N03).
                var bindingA = new CloudSyncBinding { ApiBaseUrl = "https://portal.test", ProjectId = proj, BuildingId = bldA, EffectiveRole = "Assignee" };
                db.SetCloudSyncState(proj, bldA, 100, DateTime.UtcNow);
                db.CloudOutboxProjectId = proj;
                db.CloudOutboxBuildingId = bldA;

                // Seed a custom field to test N01 on BuildMutateRequestFromOutbox
                db.SaveCustomFieldDefinitions(new[] { new CustomFieldDefinition { Id = Guid.NewGuid(), Name = "Zone", FieldType = CustomFieldType.Text, DisplayOrder = 1, IsActive = true } });

                // N03: While issueA Upsert is InFlight during FlushOutbox, concurrent UI Patch MUST NOT be swallowed!
                var upsertReqs = new List<CloudDirectMutateRequestDto>();
                var sawInFlightAndPendingUpsert = false;
                var flushedUpsert = engine.FlushOutbox(
                    bindingA,
                    null,
                    null,
                    req =>
                    {
                        upsertReqs.Add(req);
                        // N01 check: non-admin Assignee must emit null CustomFields
                        True(req.CustomFields == null, "Non-admin binding must not send CustomFields in Mutate request");
                        if (upsertReqs.Count == 1)
                        {
                            // Simulate user editing Priority on UI while Upsert HTTP call is InFlight
                            issueA.Update("Building A Issue", "desc", IssueStatus.Open, IssuePriority.Critical, "Somchai");
                            db.Update(issueA);
                            var midRows = db.GetPendingCloudMutations(proj, bldA);
                            sawInFlightAndPendingUpsert =
                                midRows.Any(r => r.Kind == "Upsert" && r.State == "InFlight")
                                && midRows.Any(r => r.Kind == "Patch" && r.State == "Pending" && r.ChangedFields.Contains("Priority"));
                        }
                        return new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = 102 };
                    },
                    new ChannelSyncRunResult(),
                    out _);
                True(flushedUpsert, "Expected initial Upsert flush to succeed");
                True(sawInFlightAndPendingUpsert, "Upsert InFlight and concurrent Priority Patch Pending must coexist safely");
                Equal(2, upsertReqs.Count);
                Equal("upsert", upsertReqs[0].Mutations[0].Mode);
                Equal("patch", upsertReqs[1].Mutations[0].Mode);
                True(upsertReqs[1].Mutations[0].ChangedFields.Contains("priority"), "Concurrent Priority edit during InFlight Upsert must reach Cloud");
                Equal(0, db.GetPendingCloudMutationCount(proj, bldA));

                // R03 check: LastAppliedRevision must remain 100 while LastPushedRevision became 102.
                db.GetCloudSyncState(out _, out _, out var appliedRev, out var pushedRev, out _);
                Equal(100L, appliedRev);
                Equal(102L, pushedRev);

                // R02: Now Patch (Priority) goes InFlight; simulate concurrent Status edit mid-flight + TeamAdmin N01 check!
                issueA.Update("Building A Issue", "desc", IssueStatus.Open, IssuePriority.High, "Somchai");
                db.Update(issueA);
                var adminBindingA = new CloudSyncBinding { ApiBaseUrl = "https://portal.test", ProjectId = proj, BuildingId = bldA, EffectiveRole = "TeamAdmin" };
                var patchReqs = new List<CloudDirectMutateRequestDto>();
                var sawInFlightAndPendingPatch = false;
                True(engine.FlushOutbox(
                    adminBindingA,
                    null,
                    null,
                    req =>
                    {
                        patchReqs.Add(req);
                        if (patchReqs.Count == 1)
                        {
                            // Simulate user editing Status while Priority Patch is InFlight
                            issueA.Update("Building A Issue", "desc", IssueStatus.InProgress, IssuePriority.High, "Somchai");
                            db.Update(issueA);
                            var midRows = db.GetPendingCloudMutations(proj, bldA);
                            sawInFlightAndPendingPatch =
                                midRows.Count(r => r.Kind == "Patch") == 2
                                && midRows.Any(r => r.State == "InFlight" && r.ChangedFields.Contains("Priority"))
                                && midRows.Any(r => r.State == "Pending" && r.ChangedFields.Contains("Status"));
                        }
                        return new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = 104 };
                    },
                    new ChannelSyncRunResult(),
                    out _), "Admin flush should succeed");
                True(sawInFlightAndPendingPatch, "InFlight Priority Patch and concurrent Pending Status Patch must remain separate rows");
                Equal(2, patchReqs.Count);
                True(patchReqs[0].CustomFields != null && patchReqs[0].CustomFields.Count == 1, "Admin binding should include CustomFields");
                True(patchReqs[0].Mutations[0].ChangedFields.Contains("priority"), "First batch must push Priority");
                True(patchReqs[1].Mutations[0].ChangedFields.Contains("status"), "Second batch must push concurrent Status edit");
                Equal(0, db.GetPendingCloudMutationCount(proj, bldA));

                // N02: Cross-thread UI edit running while ApplySnapshotToDatabase downloads media must NOT be suppressed.
                var remoteImgId = Guid.NewGuid();
                var snapWithMedia = new CloudDirectSnapshotResponseDto
                {
                    Ok = true,
                    Revision = 105,
                    Issues = new List<CloudDirectIssueDto>
                    {
                        new CloudDirectIssueDto
                        {
                            Id = issueA.Id.ToString("D"),
                            DisplayId = "ISSUE-001",
                            Title = "Building A Issue",
                            Status = "InProgress",
                            Priority = "Critical",
                            UpdatedAtUtc = DateTime.UtcNow.ToString("o"),
                            Images = new List<CloudDirectMediaRefDto>
                            {
                                new CloudDirectMediaRefDto { Id = remoteImgId.ToString("D"), ImageRole = "Before", MediaUrl = "/api/issues/media?test=1" }
                            }
                        }
                    }
                };
                var concurrentIssue = new Issue("UI edit during download", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                byte[] fakePngBytes;
                using (var bmp = new Bitmap(2, 2))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    fakePngBytes = ms.ToArray();
                }
                engine.ApplySnapshotToDatabase(
                    bindingA,
                    snapWithMedia,
                    downloadMediaFn: _ =>
                    {
                        Task.Run(() => db.Add(concurrentIssue)).GetAwaiter().GetResult();
                        return fakePngBytes;
                    },
                    isPullOnly: false,
                    previousRevision: 100,
                    runResult: new ChannelSyncRunResult());
                True(db.GetPendingCloudMutations(proj, bldA).Any(m => m.IssueId == concurrentIssue.Id), "UI edit during media download must be captured in PendingCloudMutations");
                db.GetCloudSyncState(out _, out _, out appliedRev, out _, out _);
                Equal(105L, appliedRev);

                // Crash recovery: any lingering InFlight rows are recovered back to Pending on next Claim.
                var claimedForCrash = db.ClaimPendingCloudMutations(proj, bldA, "crash-batch");
                Equal(1, claimedForCrash.Count);
                var reclaimedAfterCrash = db.ClaimPendingCloudMutations(proj, bldA, "retry-batch");
                Equal(1, reclaimedAfterCrash.Count);
                Equal("retry-batch", reclaimedAfterCrash[0].InFlightBatchId);
            });

            RunFiles("CloudDirect Phase 2: R04/N05 chunking + byte split, R05 quarantine/recovery, R06 media retry, R09/N06 delta presign, N04 hydration", scope =>
            {
                var db = scope.Database;
                var imgSvc = new IssueImageService(db);
                var attSvc = new IssueAttachmentService(db);
                var engine = new CloudDirectSyncEngine(db, imgSvc, attSvc, scope.ModelKey, "model.nwf", "navisworks", "Autodesk Navisworks");

                var proj = "11111111-1111-4111-8111-111111111111";
                var bld = "22222222-2222-4222-8222-222222222222";
                var binding = new CloudSyncBinding { ApiBaseUrl = "https://portal.test", ProjectId = proj, BuildingId = bld, EffectiveRole = "TeamAdmin" };
                db.SetCloudSyncState(proj, bld, 10, DateTime.UtcNow);
                db.CloudOutboxEnabled = true;
                db.CloudOutboxProjectId = proj;
                db.CloudOutboxBuildingId = bld;

                // 1. R04: 55 issues chunked by maxIssuesPerBatch=20 -> 3 sequential batches (20 + 20 + 15)
                for (var i = 0; i < 55; i++)
                {
                    db.Add(new Issue("Chunked #" + i, "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai"));
                }
                Equal(55, db.GetPendingCloudMutationCount(proj, bld));

                var batchCounts = new List<int>();
                var rev = 11L;
                var chunkFlushed = engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    req =>
                    {
                        batchCounts.Add(req.Mutations.Count);
                        return new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = rev++ };
                    },
                    new ChannelSyncRunResult(),
                    out _,
                    maxIssuesPerBatch: 20,
                    maxPayloadBytes: CloudDirectSyncEngine.MaxDirectMutatePayloadBytes);
                True(chunkFlushed, "Chunked FlushOutbox should succeed");
                Equal(3, batchCounts.Count);
                Equal(20, batchCounts[0]);
                Equal(20, batchCounts[1]);
                Equal(15, batchCounts[2]);
                Equal(0, db.GetPendingCloudMutationCount(proj, bld));

                // 2. N05 (Desktop byte-size split): 4 issues split cleanly when maxPayloadBytes is small
                for (var i = 0; i < 4; i++)
                {
                    db.Add(new Issue("Sized #" + i + " " + new string('X', 250), "long payload body", IssueStatus.Open, IssuePriority.Normal, "Somchai"));
                }
                var subBatchCounts = new List<int>();
                var subBatchIds = new List<string>();
                True(engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    req =>
                    {
                        subBatchCounts.Add(req.Mutations.Count);
                        subBatchIds.Add(req.BatchId);
                        return new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = rev++ };
                    },
                    new ChannelSyncRunResult(),
                    out _,
                    maxIssuesPerBatch: 20,
                    maxPayloadBytes: 1200), "Byte-split FlushOutbox should succeed");
                True(subBatchCounts.Count >= 2, "Expected multiple byte-bounded sub-batches");
                Equal(subBatchIds.Distinct().Count(), subBatchIds.Count);
                Equal(0, db.GetPendingCloudMutationCount(proj, bld));

                // 3. R05: 403 Quarantine & Requeue Recovery (both RoleOrProject empty ViolatedIssueIds and partial IssueRbac)
                var q1 = new Issue("Quarantine 1", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                var q2 = new Issue("Quarantine 2", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                db.Add(q1);
                db.Add(q2);

                // Partial RBAC 403 quarantines ONLY q1 and releases q2 back to Pending
                var runPartial403 = new ChannelSyncRunResult();
                var resPartial403 = engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    _ => new CloudDirectMutateResponseDto
                    {
                        Ok = false,
                        StatusCode = HttpStatusCode.Forbidden,
                        Error = "Cannot edit q1",
                        ViolatedIssueIds = new List<string> { q1.Id.ToString("D") }
                    },
                    runPartial403,
                    out var refreshOnIssue403);
                True(!resPartial403, "403 should stop flush");
                True(refreshOnIssue403, "Per-issue 403 should request snapshot refresh");
                Equal(1, db.GetQuarantinedCloudMutationCount(proj, bld));
                Equal(q1.Id, db.GetQuarantinedCloudMutations(proj, bld)[0].IssueId);
                Equal("IssueRbac", db.GetQuarantinedCloudMutations(proj, bld)[0].Scope);
                Equal(1, db.GetPendingCloudMutationCount(proj, bld));
                Equal(q2.Id, db.GetPendingCloudMutations(proj, bld)[0].IssueId);

                // Role/suspension 403 (empty ViolatedIssueIds) preserves q2 in QuarantinedCloudMutations instead of wiping!
                var runRole403 = new ChannelSyncRunResult();
                var resRole403 = engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    _ => new CloudDirectMutateResponseDto
                    {
                        Ok = false,
                        StatusCode = HttpStatusCode.Forbidden,
                        Error = "Access suspended"
                    },
                    runRole403,
                    out var refreshOnRole403);
                True(!resRole403, "Suspension 403 should stop flush");
                True(!refreshOnRole403, "Role/suspension 403 should not force RBAC rollback refresh");
                Equal(0, db.GetPendingCloudMutationCount(proj, bld));
                Equal(2, db.GetQuarantinedCloudMutationCount(proj, bld));

                // Requeue restores quarantined offline mutations back to PendingCloudMutations and flushes cleanly!
                Equal(1, db.RequeueQuarantinedCloudMutations(proj, bld, new[] { q2.Id }));
                Equal(1, db.GetQuarantinedCloudMutationCount(proj, bld));
                Equal(1, db.GetPendingCloudMutationCount(proj, bld));
                True(engine.FlushOutbox(
                    binding,
                    null,
                    null,
                    _ => new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = rev++ },
                    new ChannelSyncRunResult(),
                    out _), "Requeued mutation should flush cleanly");
                Equal(1, db.DiscardQuarantinedCloudMutations(proj, bld, new[] { q1.Id }));
                Equal(0, db.GetQuarantinedCloudMutationCount(proj, bld));

                // 4. R09 + N06: Delta-only Media Presign (only queued MediaId presigned) + fail-closed when presign fails
                var mIssue = new Issue("Delta Media Issue", "desc", IssueStatus.Open, IssuePriority.Normal, "Somchai");
                using (db.SuppressLocalMutationNotifications())
                {
                    db.Add(mIssue);
                }
                IssueImage firstImg;
                IssueImage secondImg;
                using (var bmp = new Bitmap(4, 4))
                {
                    using (db.SuppressLocalMutationNotifications())
                    {
                        firstImg = imgSvc.AddSnapshot(mIssue.Id, bmp);
                    }
                    // Queue ONLY secondImg via normal AddSnapshot
                    secondImg = imgSvc.AddSnapshot(mIssue.Id, bmp);
                }

                // Failing presign must throw and preserve Pending outbox (never upload issue without its photo)
                Throws<InvalidOperationException>(() => engine.FlushOutbox(
                    binding,
                    _ => new CloudDirectMediaPresignResponseDto { Ok = false, Error = "Presign unavailable" },
                    null,
                    _ => new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = rev++ },
                    new ChannelSyncRunResult(),
                    out _));
                Equal(1, db.GetPendingCloudMutationCount(proj, bld));

                // Successful presign must request ONLY secondImg.Id (not firstImg.Id)
                var presignedMediaIds = new List<string>();
                True(engine.FlushOutbox(
                    binding,
                    req =>
                    {
                        presignedMediaIds.AddRange(req.Files.Select(f => f.MediaId));
                        return new CloudDirectMediaPresignResponseDto
                        {
                            Ok = true,
                            Items = req.Files.Select(f => new CloudDirectMediaPresignItemDto
                            {
                                MediaId = f.MediaId,
                                AlreadyExists = true,
                                R2Key = "media/p/" + f.Sha256 + "." + f.Ext,
                                ArchivePackageId = "direct",
                                ArchivePath = "images/" + f.IssueId + "_" + f.MediaId + "." + f.Ext,
                                UploadReceipt = "rcpt-" + f.MediaId
                            }).ToList()
                        };
                    },
                    (u, b, ct) => { },
                    _ => new CloudDirectMutateResponseDto { Ok = true, StatusCode = HttpStatusCode.OK, Revision = rev++ },
                    new ChannelSyncRunResult(),
                    out _), "Delta media flush should succeed");
                Equal(1, presignedMediaIds.Count);
                Equal(secondImg.Id.ToString("D"), presignedMediaIds[0]);

                // 5. N04 + R06: Pending local issue retains local Priority edit while absorbing remote comment + media retry queue!
                mIssue.Update("Delta Media Issue", "desc", IssueStatus.Open, IssuePriority.Critical, "Somchai");
                db.Update(mIssue);
                Equal(1, db.GetPendingCloudMutationCount(proj, bld));

                var teammateCommentId = "c-" + Guid.NewGuid().ToString("D");
                var remoteAfterImgId = Guid.NewGuid();
                var remoteAttId = Guid.NewGuid();
                var snapN04 = new CloudDirectSnapshotResponseDto
                {
                    Ok = true,
                    Revision = rev++,
                    Issues = new List<CloudDirectIssueDto>
                    {
                        new CloudDirectIssueDto
                        {
                            Id = mIssue.Id.ToString("D"),
                            DisplayId = "ISSUE-010",
                            Title = "Remote Overwrite Attempt",
                            Status = "Open",
                            Priority = "Low",
                            UpdatedAtUtc = DateTime.UtcNow.ToString("o"),
                            Timeline = new List<CloudDirectTimelineEntryDto>
                            {
                                new CloudDirectTimelineEntryDto
                                {
                                    Id = teammateCommentId,
                                    Kind = "CommentAdded",
                                    Category = "COMMENT",
                                    Actor = "Teammate",
                                    OccurredAtUtc = DateTime.UtcNow.ToString("o"),
                                    CommentBody = "Added photo from web"
                                }
                            },
                            Images = new List<CloudDirectMediaRefDto>
                            {
                                new CloudDirectMediaRefDto
                                {
                                    Id = remoteAfterImgId.ToString("D"),
                                    ImageRole = "After",
                                    DisplayOrder = 0,
                                    MediaUrl = "/api/issues/media?id=" + remoteAfterImgId.ToString("D")
                                }
                            },
                            Attachments = new List<CloudDirectMediaRefDto>
                            {
                                new CloudDirectMediaRefDto
                                {
                                    Id = remoteAttId.ToString("D"),
                                    FileName = "detail.pdf",
                                    FileSizeBytes = 4,
                                    MediaUrl = "/api/issues/media?id=" + remoteAttId.ToString("D")
                                }
                            }
                        }
                    }
                };

                // Simulate network failure on media download during ApplySnapshotToDatabase -> R06 queues both failed downloads + N04 keeps local Priority + adds comment!
                var runN04 = new ChannelSyncRunResult();
                engine.ApplySnapshotToDatabase(
                    binding,
                    snapN04,
                    downloadMediaFn: _ => throw new IOException("Simulated network drop"),
                    isPullOnly: false,
                    previousRevision: rev - 2,
                    runResult: runN04);

                var reloadedIssue = db.GetAll().Single(i => i.Id == mIssue.Id);
                Equal(IssuePriority.Critical, reloadedIssue.Priority); // N04: Local pending priority preserved!
                Equal("Delta Media Issue", reloadedIssue.Title);
                Equal(1, db.GetComments(mIssue.Id).Count); // N04: Remote comment hydrated despite pending edit!
                Equal(2, db.GetPendingMediaDownloadCount(proj, bld)); // R06: Failed image + attachment persisted in retry queue!

                // R06 Retry when URL returns null -> signals needsUrlRefresh == true and increments AttemptCount
                engine.RetryPendingMediaDownloads(binding, _ => null, new ChannelSyncRunResult(), out var needsUrlRefresh);
                True(needsUrlRefresh, "Null media download should trigger URL refresh");
                True(db.GetPendingMediaDownloads(proj, bld).All(d => d.AttemptCount == 2), "Retry attempt counter should increment");

                // R06 Retry when network recovers -> downloads and clears PendingMediaDownloads even without new snapshot revision!
                byte[] validPng;
                using (var bmp = new Bitmap(2, 2))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    validPng = ms.ToArray();
                }
                var runRetryOk = new ChannelSyncRunResult();
                var hydratedCount = engine.RetryPendingMediaDownloads(
                    binding,
                    url => url.Contains(remoteAfterImgId.ToString("D")) ? validPng : Encoding.UTF8.GetBytes("%PDF"),
                    runRetryOk,
                    out var refreshAfterRecovery);
                Equal(2, hydratedCount);
                True(!refreshAfterRecovery, "Successful retry should not need URL refresh");
                Equal(0, db.GetPendingMediaDownloadCount(proj, bld));
                Equal(1, runRetryOk.ImagesAdded);
                Equal(1, runRetryOk.AttachmentsAdded);
                True(db.GetIssueImages(mIssue.Id).Any(im => im.Id == remoteAfterImgId), "Retried After image must exist locally");
                True(db.GetIssueAttachments(mIssue.Id).Any(at => at.Id == remoteAttId), "Retried attachment must exist locally");
            });
        }
    }
}
