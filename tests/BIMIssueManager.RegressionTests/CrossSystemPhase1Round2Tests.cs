using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    /// <summary>
    /// Cross-System Risk Roadmap Phase 1 / Round 2 regressions: R2 (canonical Cloud display ids)
    /// and R3 (Cloud conflict package retention + cleanup).
    /// </summary>
    internal static partial class Program
    {
        private static void RunCrossSystemPhase1Round2Tests()
        {
            // ---------------- R2: canonical display ids ----------------
            RunPure("R2 Cloud responses deserialize optional canonicalDisplayIds and parse canonical numbers", () =>
            {
                var withIds = CloudSyncClient.TryDeserialize<CloudPullResponseDto>(
                    "{\"mode\":\"supabase\",\"serverTimeUtc\":\"2026-12-05T00:00:00Z\",\"packages\":[],"
                    + "\"canonicalDisplayIds\":{\"aaaaaaaa-0000-4000-8000-000000000001\":\"ISSUE-033\"}}");
                True(withIds != null, "Pull response with canonicalDisplayIds deserializes");
                Equal("ISSUE-033", withIds.CanonicalDisplayIds["aaaaaaaa-0000-4000-8000-000000000001"]);

                var legacy = CloudSyncClient.TryDeserialize<CloudPullResponseDto>("{\"mode\":\"local_dev\",\"packages\":[]}");
                True(legacy != null && legacy.CanonicalDisplayIds == null, "Older portal response (no field) still deserializes");
                Equal(0, legacy.Packages.Count);

                var push = CloudSyncClient.TryDeserialize<CloudPushResponseDto>(
                    "{\"ok\":true,\"mode\":\"supabase\",\"packageId\":\"p\",\"createdAtUtc\":\"x\",\"canonicalDisplayIds\":{}}");
                True(push != null && push.Ok && push.CanonicalDisplayIds != null && push.CanonicalDisplayIds.Count == 0, "Push response");

                Equal(32L, CloudSyncCoordinator.ParseCanonicalIssueNumber("ISSUE-032"));
                Equal(32L, CloudSyncCoordinator.ParseCanonicalIssueNumber("iss-032"));
                Equal(1200L, CloudSyncCoordinator.ParseCanonicalIssueNumber("ISSUE-1200"));
                Equal(0L, CloudSyncCoordinator.ParseCanonicalIssueNumber("ISSUE-"));
                Equal(0L, CloudSyncCoordinator.ParseCanonicalIssueNumber("ISSUE-000"));
                Equal(0L, CloudSyncCoordinator.ParseCanonicalIssueNumber("BUG-7"));
                Equal(0L, CloudSyncCoordinator.ParseCanonicalIssueNumber("ISSUE--3"));
                Equal(0L, CloudSyncCoordinator.ParseCanonicalIssueNumber(null));
            });

            RunSqlite("R2 CanonicalDisplayIds renumber local issues without leaving Cloud changes pending", scope =>
            {
                var a = new Issue("Concurrent A");
                var b = new Issue("Concurrent B");
                scope.Database.Add(a);
                scope.Database.Add(b);
                var numberA = scope.Database.GetAll().Single(i => i.Id == a.Id).IssueNumber;

                using (var coordinator = Round2Coordinator(scope, Path.Combine(scope.Root, "conflicts-r2"), DateTime.UtcNow.AddMinutes(-1)))
                {
                    True(!coordinator.HasPendingLocalChanges, "Baseline has no pending Cloud push");
                    var canonical = new Dictionary<string, string>
                    {
                        [b.Id.ToString("D").ToLowerInvariant()] = "ISSUE-033",
                        [a.Id.ToString("D")] = Issue.FormatDisplayId(numberA),
                        ["not-a-guid"] = "ISSUE-050",
                        [Guid.NewGuid().ToString("D")] = "ISSUE-051",
                        [Guid.NewGuid().ToString("D")] = "garbage"
                    };

                    Equal(1, coordinator.ApplyCanonicalDisplayIds(canonical));
                    var renumbered = scope.Database.GetAll().Single(i => i.Id == b.Id);
                    Equal(33L, renumbered.IssueNumber);
                    Equal("ISSUE-033", renumbered.DisplayId);
                    Equal(numberA, scope.Database.GetAll().Single(i => i.Id == a.Id).IssueNumber);
                    True(!coordinator.HasPendingLocalChanges, "Server renumber must not schedule a re-push");

                    Equal(0, coordinator.ApplyCanonicalDisplayIds(canonical));
                    Equal(0, coordinator.ApplyCanonicalDisplayIds(null));

                    // Swap: the server may exchange two local numbers in one response.
                    Equal(2, coordinator.ApplyCanonicalDisplayIds(new Dictionary<string, string>
                    {
                        [a.Id.ToString("D")] = "ISSUE-033",
                        [b.Id.ToString("D")] = Issue.FormatDisplayId(numberA)
                    }));
                    Equal(33L, scope.Database.GetAll().Single(i => i.Id == a.Id).IssueNumber);
                    Equal(numberA, scope.Database.GetAll().Single(i => i.Id == b.Id).IssueNumber);
                    True(!coordinator.HasPendingLocalChanges, "Swap stays silent too");
                    Equal(2, scope.Database.GetAll().Select(i => i.IssueNumber).Distinct().Count());
                }
            });

            // ---------------- R3: conflict package retention ----------------
            RunSqlite("R3 Cloud conflict package is retained across the watermark and cleaned up after Keep Local", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var root = Path.Combine(scope.Root, "conflicts-r3");
                var packageId = Guid.NewGuid();

                using (var coordinator = Round2Coordinator(scope, root, baseline.AddMinutes(-1)))
                {
                    Equal(0, coordinator.PendingConflictCount);
                    var temp = WritePhase1Package(scope.Root, "web-conflict.bimsync", packageId, Phase1BuildingId,
                        Phase1IssueXml(local.Id, "Closed", "Karn W.", baseline.AddMinutes(5), string.Empty));
                    var run = new ChannelSyncRunResult();
                    Equal(1, coordinator.ProcessPulledPackageFile(temp, run));
                    File.Delete(temp); // the coordinator deletes its temp download right after processing

                    Equal(1, run.ConflictsDeferred);
                    Equal(1, coordinator.PendingConflictCount);
                    var retained = coordinator.PendingConflictPackagePaths.Single();
                    Equal(Path.Combine(coordinator.ConflictDirectory, packageId.ToString("D") + ".bimsync"), retained);
                    Equal(retained, run.PendingConflictFiles.Single());
                    True(File.Exists(Path.ChangeExtension(retained, ".basis")), "Analysis watermark basis saved");
                    Equal(IssueStatus.Open, scope.Database.GetAll().Single(i => i.Id == local.Id).Status);

                    // Cancel / no decision: reconciliation keeps the package (it is still a conflict).
                    Equal(1, coordinator.ReconcilePendingConflicts());
                    Equal(1, coordinator.CompleteConflictResolution(null));
                    Equal(ChannelAutoSyncStatus.Conflict, coordinator.CurrentSnapshot.Status);
                    Equal(1, coordinator.CurrentSnapshot.PendingConflictFiles.Count);

                    // A second coordinator instance (e.g. Sync Hub's short-lived one) sees the same retained package.
                    using (var peer = Round2Coordinator(scope, root, DateTime.UtcNow))
                    {
                        Equal(1, peer.PendingConflictCount);
                        Equal(1, peer.ReconcilePendingConflicts());
                    }

                    var analysis = coordinator.AnalyzePendingConflict(retained);
                    SyncMergeResult merge;
                    try
                    {
                        var conflict = analysis.Items.Single(item => item.Kind == SyncItemActionKind.Conflict);
                        conflict.Included = true;
                        conflict.Decision = SyncResolutionDecision.KeepLocal;
                        merge = sync.ApplyMerge(analysis);
                    }
                    finally
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                    }

                    Equal(0, coordinator.CompleteConflictResolution(merge));
                    Equal(0, coordinator.PendingConflictCount);
                    True(!File.Exists(retained), "Resolved package removed");
                    True(!File.Exists(Path.ChangeExtension(retained, ".basis")), "Basis sidecar removed");
                    Equal(0, coordinator.CurrentSnapshot.PendingConflictFiles.Count);
                    True(coordinator.CurrentSnapshot.Status != ChannelAutoSyncStatus.Conflict, "Conflict status cleared");
                    Equal(IssueStatus.Open, scope.Database.GetAll().Single(i => i.Id == local.Id).Status);
                    True(coordinator.HasPendingLocalChanges, "Keep Local resolution is scheduled for push");
                }
            });

            RunSqlite("R3 Accept Incoming resolution and a corrupt retained package both clear the pending count", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var root = Path.Combine(scope.Root, "conflicts-r3b");

                using (var coordinator = Round2Coordinator(scope, root, baseline.AddMinutes(-1)))
                {
                    var temp = WritePhase1Package(scope.Root, "web-conflict-b.bimsync", Guid.NewGuid(), Phase1BuildingId,
                        Phase1IssueXml(local.Id, "InReview", "Ploy S.", baseline.AddMinutes(5), string.Empty));
                    Equal(1, coordinator.ProcessPulledPackageFile(temp, new ChannelSyncRunResult()));
                    var retained = coordinator.PendingConflictPackagePaths.Single();

                    // A non-conflicting package is never retained.
                    var clean = WritePhase1Package(scope.Root, "web-new.bimsync", Guid.NewGuid(), Phase1BuildingId,
                        Phase1IssueXml(Guid.NewGuid(), "Open", "Somchai", baseline, string.Empty));
                    Equal(0, coordinator.ProcessPulledPackageFile(clean, new ChannelSyncRunResult()));
                    Equal(1, coordinator.PendingConflictCount);

                    var analysis = coordinator.AnalyzePendingConflict(retained);
                    SyncMergeResult merge;
                    try
                    {
                        var conflict = analysis.Items.Single(item => item.Kind == SyncItemActionKind.Conflict);
                        conflict.Included = true;
                        conflict.Decision = SyncResolutionDecision.ApplyIncoming;
                        merge = sync.ApplyMerge(analysis);
                    }
                    finally
                    {
                        IssueSyncService.CleanupAnalysis(analysis);
                    }

                    Equal(0, coordinator.CompleteConflictResolution(merge));
                    Equal(IssueStatus.InReview, scope.Database.GetAll().Single(i => i.Id == local.Id).Status);

                    Directory.CreateDirectory(coordinator.ConflictDirectory);
                    var corrupt = Path.Combine(coordinator.ConflictDirectory, Guid.NewGuid().ToString("D") + ".bimsync");
                    File.WriteAllText(corrupt, "not a zip archive");
                    Equal(1, coordinator.PendingConflictCount);
                    Equal(0, coordinator.ReconcilePendingConflicts());
                    True(!File.Exists(corrupt), "A structurally unreadable package can never be reviewed and is dropped");
                }
            });
        }

        private static CloudSyncCoordinator Round2Coordinator(Scope scope, string conflictRoot, DateTime? lastPullWatermarkUtc)
        {
            var binding = new CloudSyncBinding
            {
                ApiBaseUrl = "http://127.0.0.1:9",
                ProjectId = "11111111-2222-4333-8444-555555555555",
                BuildingId = Phase1BuildingId.ToString("D"),
                Token = "round2-test-token",
                AutoSyncEnabled = false,
                LastPushWatermarkUtc = DateTime.UtcNow,
                LastPullWatermarkUtc = lastPullWatermarkUtc
            };
            return new CloudSyncCoordinator(
                scope.Database,
                Sync(scope.Database),
                binding,
                scope.ModelKey,
                "TestModel.nwf",
                persistBinding: null,
                enableBackgroundTimers: false,
                conflictRetentionRoot: conflictRoot);
        }
    }
}
