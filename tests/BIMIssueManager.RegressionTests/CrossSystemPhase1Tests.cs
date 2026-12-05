using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    /// <summary>
    /// Cross-System Risk Roadmap Phase 1 / Round 1 regressions: R11 (Cloud peer identity),
    /// R1 (round-trip presence flags) and R12 (Navisworks viewpoint fallback).
    /// </summary>
    internal static partial class Program
    {
        private static readonly Guid Phase1BuildingId = Guid.Parse("5f0c2a1e-7b3d-4c8e-9a61-2d4b8e6f1c37");

        private static void RunCrossSystemPhase1Tests()
        {
            // ---------------- R11: shared Cloud channel identity ----------------
            RunPure("R11 CloudChannelIdentity uses canonical building GUID and rejects non-canonical ids", () =>
            {
                Equal(Phase1BuildingId, CloudChannelIdentity.FromBuildingId("5F0C2A1E-7B3D-4C8E-9A61-2D4B8E6F1C37"));
                Equal(Phase1BuildingId, CloudChannelIdentity.FromBuildingId("  5f0c2a1e-7b3d-4c8e-9a61-2d4b8e6f1c37 "));
                True(!CloudChannelIdentity.FromBuildingId("{5f0c2a1e-7b3d-4c8e-9a61-2d4b8e6f1c37}").HasValue, "Braced GUID is not canonical");
                True(!CloudChannelIdentity.FromBuildingId("5f0c2a1e7b3d4c8e9a612d4b8e6f1c37").HasValue, "N-format GUID is not canonical");
                True(!CloudChannelIdentity.FromBuildingId(Guid.Empty.ToString("D")).HasValue, "Empty GUID yields no channel");
                True(!CloudChannelIdentity.FromBuildingId("bld-local-dev").HasValue, "Non-GUID dev id yields no channel");
                True(!CloudChannelIdentity.FromBuildingId(null).HasValue, "Null yields no channel");

                var other = Guid.Parse("11111111-2222-4333-8444-555555555555");
                True(CloudChannelIdentity.IsSameCloudChannel(Phase1BuildingId, Phase1BuildingId), "Matching channel is a peer");
                True(CloudChannelIdentity.IsSameCloudChannel(null, Phase1BuildingId), "Legacy package without ChannelId is a peer");
                True(CloudChannelIdentity.IsSameCloudChannel(null, null), "Non-GUID building legacy package is a peer");
                True(!CloudChannelIdentity.IsSameCloudChannel(other, Phase1BuildingId), "Different channel is never a peer");
                True(!CloudChannelIdentity.IsSameCloudChannel(other, null), "Stamped package is not a peer of a channel-less building");
            });

            RunSqlite("R11 Cloud peer import keeps Web Clash SourceType and SourceReference", scope =>
            {
                var sync = Sync(scope.Database);
                var issueId = Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001");
                var created = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
                var pkg = WritePhase1Package(scope.Root, "web-clash.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(issueId, "Open", "Somchai", created,
                        "<SourceType>Clash</SourceType><SourceReference>MEP vs STR|Clash12</SourceReference><IssueType>Clash</IssueType>"));

                var outcome = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, null, analysis =>
                {
                    True(analysis.IsSameChannelPeer, "Matching <ChannelId> is a same-channel peer");
                    True(analysis.IsCloudChannelPeer, "Analysis is flagged as Cloud peer");
                });
                Equal(1, outcome.Merge.AddedCount);
                Equal(0, outcome.Conflicts);

                var imported = scope.Database.GetAll().Single(i => i.Id == issueId);
                Equal(IssueSourceType.Clash, imported.SourceType);
                Equal("MEP vs STR|Clash12", imported.SourceReference);
            });

            RunSqlite("R11 Cloud peer Status/Assignee/Watchers update fast-forwards without conflict", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var pkg = WritePhase1Package(scope.Root, "web-status.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(local.Id, "InProgress", "Karn W.", baseline.AddMinutes(5),
                        "<Watchers><Watcher>Karn W.</Watcher><Watcher>Ploy S.</Watcher></Watchers>"));

                var outcome = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, baseline);
                Equal(1, outcome.Merge.UpdatedCount);
                Equal(0, outcome.Conflicts);

                var updated = scope.Database.GetAll().Single(i => i.Id == local.Id);
                Equal(IssueStatus.InProgress, updated.Status);
                Equal("Karn W.", updated.Assignee);
                Equal("Karn W.|Ploy S.", string.Join("|", updated.Watchers));
            });

            RunSqlite("R11 Cloud peer comment + After-photo update merges without cross-model exception", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var reloaded = scope.Database.GetAll().Single(i => i.Id == local.Id);
                var imageId = Guid.Parse("b2b2b2b2-0000-4000-8000-000000000002");
                var commentId = Guid.Parse("c3c3c3c3-0000-4000-8000-000000000003");
                var imagePath = "images/" + local.Id.ToString("D") + "/" + imageId.ToString("D") + ".png";
                var stamp = reloaded.UpdatedAtUtc.ToString("o", CultureInfo.InvariantCulture);
                var pkg = WritePhase1Package(scope.Root, "web-comment.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(local.Id, "Open", "Somchai", reloaded.UpdatedAtUtc,
                        "<Images><Image id=\"" + imageId.ToString("D") + "\" path=\"" + imagePath + "\" createdAtUtc=\"" + stamp + "\" order=\"0\" role=\"After\" /></Images>"
                        + "<Comments><Comment id=\"" + commentId.ToString("D") + "\" author=\"Karn W.\" createdAtUtc=\"" + stamp + "\">Fixed on site</Comment></Comments>"),
                    imagePath);

                var outcome = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, reloaded.UpdatedAtUtc, analysis =>
                {
                    var item = analysis.Items.Single();
                    Equal(SyncItemActionKind.FastForwardUpdate, item.Kind);
                    Equal(SyncResolutionDecision.MergeCommentsOnly, item.Decision);
                });
                Equal(1, outcome.Merge.CommentsAppended);
                Equal(1, outcome.Merge.ImagesAdded);
                Equal(IssueImageRole.After, scope.Database.GetIssueImages(local.Id).Single().ImageRole);
            });

            RunSqlite("R11 Legacy Cloud package without ChannelId is still applied as a building peer", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var pkg = WritePhase1Package(scope.Root, "legacy-cloud.bimsync", Guid.NewGuid(), null,
                    Phase1IssueXml(local.Id, "InReview", "Somchai", baseline.AddMinutes(1), string.Empty));

                var outcome = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, baseline, analysis =>
                    True(analysis.IsSameChannelPeer && analysis.IsCloudChannelPeer, "Legacy package is a Cloud peer"));
                Equal(1, outcome.Merge.UpdatedCount);
                Equal(IssueStatus.InReview, scope.Database.GetAll().Single(i => i.Id == local.Id).Status);
            });

            RunSqlite("R11 Negative: foreign channel and manual cross-model import keep cross-model guards", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var collidingXml = Phase1IssueXml(local.Id, "Closed", "Intruder", baseline.AddMinutes(5), string.Empty);

                // Cloud feed package stamped with ANOTHER building's channel is not a peer.
                var foreignChannel = WritePhase1Package(scope.Root, "foreign-channel.bimsync", Guid.NewGuid(),
                    Guid.Parse("99999999-8888-4777-8666-555555555555"), collidingXml);
                var foreignAnalysis = sync.AnalyzePackage(foreignChannel, scope.ModelKey, "TestModel.nwf",
                    expectedChannelId: Phase1BuildingId, lastChannelSyncUtc: baseline, isCloudChannel: true);
                try
                {
                    True(!foreignAnalysis.IsSameChannelPeer && !foreignAnalysis.IsCloudChannelPeer, "Foreign channel is not a peer");
                    Equal(SyncItemActionKind.Conflict, foreignAnalysis.Items.Single().Kind);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(foreignAnalysis);
                }

                // Manual Sync Hub import (no expected channel, no cloud flag) of an unrelated package.
                var manual = WritePhase1Package(scope.Root, "manual-foreign.bimsync", Guid.NewGuid(), Phase1BuildingId, collidingXml);
                var manualAnalysis = sync.AnalyzePackage(manual, scope.ModelKey, "TestModel.nwf");
                try
                {
                    True(!manualAnalysis.IsSameChannelPeer, "Manual import ignores the package ChannelId without an expected channel");
                    var item = manualAnalysis.Items.Single();
                    Equal(SyncItemActionKind.Conflict, item.Kind);
                    Throws<InvalidDataException>(() => sync.ApplyMerge(manualAnalysis),
                        e => e.Message.Contains("Cross-model import requires confirmation"));

                    manualAnalysis.CrossModelApproved = true;
                    item.Included = true;
                    item.Decision = SyncResolutionDecision.ApplyIncoming;
                    Throws<InvalidDataException>(() => sync.ApplyMerge(manualAnalysis),
                        e => e.Message.Contains("Cross-model merge can import new issues only"));
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(manualAnalysis);
                }

                var unchanged = scope.Database.GetAll().Single(i => i.Id == local.Id);
                Equal(IssueStatus.Open, unchanged.Status);
                Equal("Somchai", unchanged.Assignee);

                // Manual cross-model NEW clash issue is still downgraded to Manual.
                var newId = Guid.Parse("d4d4d4d4-0000-4000-8000-000000000004");
                var manualNew = WritePhase1Package(scope.Root, "manual-new.bimsync", Guid.NewGuid(), null,
                    Phase1IssueXml(newId, "Open", "Somchai", baseline,
                        "<SourceType>Clash</SourceType><SourceReference>Foreign|Clash1</SourceReference>"));
                var newAnalysis = sync.AnalyzePackage(manualNew, scope.ModelKey, "TestModel.nwf");
                try
                {
                    newAnalysis.CrossModelApproved = true;
                    Equal(1, sync.ApplyMerge(newAnalysis).AddedCount);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(newAnalysis);
                }

                var downgraded = scope.Database.GetAll().Single(i => i.Id == newId);
                Equal(IssueSourceType.Manual, downgraded.SourceType);
                True(string.IsNullOrEmpty(downgraded.SourceReference), "Foreign SourceReference is cleared");
            });

            RunSqlite("R11 Cloud push stamps <ChannelId> with the building GUID", scope =>
            {
                var sync = Sync(scope.Database);
                Phase1SeedIssue(scope);
                var output = Path.Combine(scope.Root, "cloud-push.bimsync");
                var manifest = sync.ExportPackage(output, SyncExportScope.AllPublished, null, null,
                    includeImages: false, includeAttachments: false, includeTombstones: true,
                    modelDisplayName: "TestModel.nwf", modelKey: scope.ModelKey,
                    channelId: CloudChannelIdentity.FromBuildingId(Phase1BuildingId.ToString("D").ToUpperInvariant()),
                    isCloudChannel: true);
                Equal(Phase1BuildingId, manifest.ChannelId);
                Equal(0, manifest.HiddenIssues.Count);
                using (var archive = System.IO.Compression.ZipFile.OpenRead(output))
                using (var reader = new StreamReader(archive.GetEntry("sync-manifest.xml").Open()))
                {
                    var xml = reader.ReadToEnd();
                    True(xml.Contains("<ChannelId>" + Phase1BuildingId.ToString("D") + "</ChannelId>"), "Lowercase building channel is written");
                }
            });

            // ---------------- R1: presence flags preserve omitted Desktop fields ----------------
            RunSqlite("R1 Partial Web package preserves omitted fields; explicit empty elements clear them", scope =>
            {
                var sync = Sync(scope.Database);
                var local = Phase1SeedIssue(scope);
                var baseline = scope.Database.GetAll().Single(i => i.Id == local.Id).UpdatedAtUtc;
                var first = baseline.AddMinutes(5);
                var pkg = WritePhase1Package(scope.Root, "partial.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(local.Id, "InProgress", "Somchai", first, string.Empty));

                Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, baseline, analysis =>
                {
                    var changed = analysis.Items.Single().FieldDiffs.Where(d => d.IsDifferent).Select(d => d.FieldLabel).ToList();
                    Equal(1, changed.Count);
                });

                var kept = scope.Database.GetAll().Single(i => i.Id == local.Id);
                Equal(IssueStatus.InProgress, kept.Status);
                Equal(new DateTime(2026, 1, 10), kept.StartDate);
                Equal(new DateTime(2026, 2, 20), kept.DueDate);
                Equal("Hard Clash", kept.IssueSubtype);
                Equal("Clash", kept.IssueType);
                Equal("L2", kept.Level);
                Equal("Grid A/3", kept.Location);
                Equal("Design", kept.RootCause);

                var clear = WritePhase1Package(scope.Root, "clear.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(local.Id, "InProgress", "Somchai", first.AddMinutes(5),
                        "<StartDate></StartDate><IssueSubtype></IssueSubtype><Level></Level>"));
                Phase1CloudApply(sync, scope, clear, Phase1BuildingId, kept.UpdatedAtUtc);

                var cleared = scope.Database.GetAll().Single(i => i.Id == local.Id);
                True(!cleared.StartDate.HasValue, "Explicit empty <StartDate> clears");
                Equal(string.Empty, cleared.IssueSubtype);
                Equal(string.Empty, cleared.Level);
                Equal("Grid A/3", cleared.Location);
                Equal(new DateTime(2026, 2, 20), cleared.DueDate);
            });

            // ---------------- R12: Navisworks viewpoint fallback ----------------
            RunPure("R12 CanNavigateToIssueViewpoint accepts saved viewpoint, CameraPose, PinMeters, or model pin", () =>
            {
                True(!IssueViewpointNavigation.CanNavigateToIssueViewpoint(null), "Null issue");
                True(!IssueViewpointNavigation.CanNavigateToIssueViewpoint(new Issue("None")), "No spatial data");
                True(IssueViewpointNavigation.CanNavigateToIssueViewpoint(
                    new Issue("Saved", viewpointReference: Guid.NewGuid().ToString("D"))), "Saved viewpoint");

                var camera = new Issue("Camera");
                camera.SetCameraPose(Phase1Pose(1, 2, 3));
                True(IssueViewpointNavigation.CanNavigateToIssueViewpoint(camera), "CameraPose only");

                var pin = new Issue("Pin");
                pin.SetPinMeters(1.0, 2.0, 3.0);
                True(IssueViewpointNavigation.CanNavigateToIssueViewpoint(pin), "PinMeters only");

                var raw = new Issue("Raw");
                raw.SetPinPosition(10.0, 20.0, 30.0);
                True(IssueViewpointNavigation.CanNavigateToIssueViewpoint(raw), "Model pin only");

                var partial = new Issue("Partial");
                partial.SetPinPosition(10.0, 20.0, null);
                True(!IssueViewpointNavigation.CanNavigateToIssueViewpoint(partial), "Incomplete pin is not navigable");
            });

            // Navisworks document-unit scales (meters per unit) as mapped by IssuePinOverlayStore.GetMetersPerUnit.
            // Literal values keep these tests free of the Navisworks runtime.
            var unitScales = new[] { Tuple.Create("Meters", 1.0), Tuple.Create("Millimeters", 0.001), Tuple.Create("Feet", 0.3048) };

            RunPure("R12 CameraPose -> Navisworks camera round-trips across Meters, Millimeters, and Feet", () =>
            {
                foreach (var unit in unitScales)
                {
                    var mpu = unit.Item2;
                    foreach (var perspective in new[] { true, false })
                    {
                        // A tilted camera looking down toward -X/-Y with a non-vertical up vector.
                        var pose = new IssueCameraPose
                        {
                            IsPerspective = perspective,
                            PosX = 12.5, PosY = -3.25, PosZ = 4.0,
                            DirX = -0.48, DirY = -0.64, DirZ = -0.6,
                            UpX = -0.36, UpY = -0.48, UpZ = 0.8,
                            FieldOfViewDegrees = 50.0,
                            ViewToWorldScale = 20.0
                        };
                        True(IssueViewpointNavigation.TryBuildFromCameraPose(pose, mpu, out var target), unit.Item1 + " target built");
                        Equal(IssueCameraFallbackSource.CameraPose, target.Source);
                        Equal(perspective, target.IsPerspective);
                        Phase1Near(12.5 / mpu, target.PosX, unit.Item1 + " PosX");
                        Phase1Near(-3.25 / mpu, target.PosY, unit.Item1 + " PosY");
                        Phase1Near(4.0 / mpu, target.PosZ, unit.Item1 + " PosZ");
                        Phase1Near(perspective ? 50.0 * Math.PI / 180.0 : 20.0 / mpu, target.HeightField, unit.Item1 + " HeightField");

                        // Navisworks camera looks down local -Z with local +Y up.
                        var forward = Phase1Rotate(target, 0, 0, -1);
                        var up = Phase1Rotate(target, 0, 1, 0);
                        Phase1Near(pose.DirX, forward[0], "DirX"); Phase1Near(pose.DirY, forward[1], "DirY"); Phase1Near(pose.DirZ, forward[2], "DirZ");
                        Phase1Near(pose.UpX, up[0], "UpX"); Phase1Near(pose.UpY, up[1], "UpY"); Phase1Near(pose.UpZ, up[2], "UpZ");
                    }
                }

                // Explicit unit conversion: 3.048 m -> 3048 mm -> 10 ft.
                var metersPose = Phase1Pose(3.048, 0, 0);
                True(IssueViewpointNavigation.TryBuildFromCameraPose(metersPose, 0.001, out var mm), "mm");
                Phase1Near(3048.0, mm.PosX, "mm PosX");
                True(IssueViewpointNavigation.TryBuildFromCameraPose(metersPose, 0.3048, out var ft), "ft");
                Phase1Near(10.0, ft.PosX, "ft PosX");
                True(!IssueViewpointNavigation.TryBuildFromCameraPose(metersPose, 0.0, out _), "Zero scale rejected");
                True(!IssueViewpointNavigation.TryBuildFromCameraPose(metersPose, double.NaN, out _), "NaN scale rejected");

                // Shared quaternion builder (also used by BCF import): identity basis -> identity rotation.
                var identity = IssueViewpointNavigation.QuaternionFromBasis(1, 0, 0, 0, 1, 0, 0, 0, 1);
                Phase1Near(0.0, identity[0], "qx"); Phase1Near(0.0, identity[1], "qy");
                Phase1Near(0.0, identity[2], "qz"); Phase1Near(1.0, identity[3], "qw");
            });

            RunPure("R12 Pin fallback frames PinMeters/model pin in document units and prefers CameraPose", () =>
            {
                foreach (var unit in unitScales)
                {
                    var mpu = unit.Item2;
                    var pinIssue = new Issue("Pin");
                    pinIssue.SetPinMeters(4.0, -2.0, 1.5);
                    True(IssueViewpointNavigation.TryResolveFallbackCamera(pinIssue, mpu, out var target), unit.Item1 + " pin target");
                    Equal(IssueCameraFallbackSource.PinMeters, target.Source);
                    var forward = Phase1Rotate(target, 0, 0, -1);
                    var up = Phase1Rotate(target, 0, 1, 0);
                    var reach = IssueViewpointNavigation.PinFramingDistanceMeters / mpu;
                    Phase1Near(4.0 / mpu, target.PosX + (forward[0] * reach), unit.Item1 + " looks at pin X");
                    Phase1Near(-2.0 / mpu, target.PosY + (forward[1] * reach), unit.Item1 + " looks at pin Y");
                    Phase1Near(1.5 / mpu, target.PosZ + (forward[2] * reach), unit.Item1 + " looks at pin Z");
                    True(forward[2] < 0 && up[2] > 0, "Framing looks down with world-Z up");

                    var rawIssue = new Issue("Raw");
                    rawIssue.SetPinPosition(100.0, 200.0, 30.0);
                    True(IssueViewpointNavigation.TryResolveFallbackCamera(rawIssue, mpu, out var rawTarget), unit.Item1 + " raw target");
                    Equal(IssueCameraFallbackSource.ModelPin, rawTarget.Source);
                    var rawForward = Phase1Rotate(rawTarget, 0, 0, -1);
                    Phase1Near(100.0, rawTarget.PosX + (rawForward[0] * reach), unit.Item1 + " raw pin stays in document units");
                }

                var both = new Issue("Both");
                both.SetPinMeters(4.0, -2.0, 1.5);
                both.SetCameraPose(Phase1Pose(9, 9, 9));
                True(IssueViewpointNavigation.TryResolveFallbackCamera(both, 1.0, out var preferred), "both");
                Equal(IssueCameraFallbackSource.CameraPose, preferred.Source);
                True(!IssueViewpointNavigation.TryResolveFallbackCamera(new Issue("None"), 1.0, out _), "No fallback data");
            });
        }

        private static (SyncMergeResult Merge, int Conflicts) Phase1CloudApply(
            IssueSyncService sync,
            Scope scope,
            string packagePath,
            Guid buildingChannel,
            DateTime? lastPullWatermarkUtc,
            Action<SyncPackageAnalysis> inspect = null)
        {
            // Mirrors CloudSyncCoordinator.ExecuteSyncInternal pull handling.
            var analysis = sync.AnalyzePackage(packagePath, scope.ModelKey, "TestModel.nwf",
                expectedChannelId: buildingChannel, lastChannelSyncUtc: lastPullWatermarkUtc, isCloudChannel: true);
            try
            {
                inspect?.Invoke(analysis);
                analysis.CrossModelApproved = true;
                var actionable = analysis.Items.Count(i => i.Included && i.Decision != SyncResolutionDecision.Skip);
                var conflicts = analysis.Items.Count(i => i.Kind == SyncItemActionKind.Conflict);
                var merge = actionable > 0 ? sync.ApplyMerge(analysis, isPartialAutoApply: conflicts > 0) : new SyncMergeResult();
                return (merge, conflicts);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }
        }

        private static Issue Phase1SeedIssue(Scope scope)
        {
            var issue = new Issue(
                "Duct clashes with beam",
                "Seeded on Desktop",
                IssueStatus.Open,
                IssuePriority.Normal,
                "Somchai",
                dueDate: new DateTime(2026, 2, 20),
                level: "L2",
                location: "Grid A/3",
                rootCause: "Design",
                issueType: "Clash",
                issueSubtype: "Hard Clash",
                startDate: new DateTime(2026, 1, 10));
            scope.Database.Add(issue);
            return issue;
        }

        private static string Phase1IssueXml(Guid id, string status, string assignee, DateTime updatedAtUtc, string extraXml)
        {
            var stamp = updatedAtUtc.ToString("o", CultureInfo.InvariantCulture);
            return "    <Issue id=\"" + id.ToString("D") + "\" displayId=\"ISSUE-900\">\n"
                + "      <Title>Duct clashes with beam</Title>\n"
                + "      <Description>Seeded on Desktop</Description>\n"
                + "      <Status>" + status + "</Status>\n"
                + "      <Priority>Normal</Priority>\n"
                + "      <Assignee>" + assignee + "</Assignee>\n"
                + "      <IsPublished>true</IsPublished>\n"
                + "      <CoordinateMode>Shared</CoordinateMode>\n"
                + (extraXml.Contains("<SourceType>") ? string.Empty : "      <SourceType>Manual</SourceType>\n")
                + "      " + extraXml + "\n"
                + "      <CreatedBy>Web User</CreatedBy>\n"
                + "      <CreatedAtUtc>2026-01-01T00:00:00.0000000Z</CreatedAtUtc>\n"
                + "      <UpdatedBy>Web User</UpdatedBy>\n"
                + "      <UpdatedAtUtc>" + stamp + "</UpdatedAtUtc>\n"
                + "    </Issue>\n";
        }

        private static string WritePhase1Package(string root, string fileName, Guid packageId, Guid? channelId, string issuesXml, params string[] imagePaths)
        {
            return WriteWebCloudFixture(root, fileName, packageId, channelId, issuesXml, string.Empty, imagePaths);
        }

        private static string WriteWebCloudFixture(string root, string fileName, Guid packageId, Guid? channelId, string issuesXml, string tombstonesXml, params string[] imagePaths)
        {
            var nowUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var manifestXml =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<BimSyncPackage version=\"1.0\" schemaVersion=\"21\" exportedAtUtc=\"" + nowUtc + "\">\n" +
                "  <PackageId>" + packageId.ToString("D") + "</PackageId>\n" +
                "  <CreatedAtUtc>" + nowUtc + "</CreatedAtUtc>\n" +
                "  <CreatedBy>BIMUnifiedWebPortal</CreatedBy>\n" +
                "  <SourceModelName>BIM_Unified_Portal</SourceModelName>\n" +
                (channelId.HasValue ? "  <ChannelId>" + channelId.Value.ToString("D") + "</ChannelId>\n" : string.Empty) +
                "  <SourceHostApp>BIMUnifiedWebPortal</SourceHostApp>\n" +
                "  <CoordinateMode>Shared</CoordinateMode>\n" +
                "  <Issues>\n" + issuesXml + "  </Issues>\n" +
                tombstonesXml +
                "</BimSyncPackage>";

            var path = Path.Combine(root, fileName);
            using (var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("sync-manifest.xml").Open(), new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(manifestXml);
                }

                foreach (var imagePath in imagePaths)
                {
                    using (var bmp = new Bitmap(4, 4))
                    using (var stream = archive.CreateEntry(imagePath).Open())
                    {
                        bmp.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }

            return path;
        }

        /// <summary>Independent test oracle: rotates v by the target quaternion (v' = q v q*).</summary>
        private static double[] Phase1Rotate(NavisworksCameraTarget t, double vx, double vy, double vz)
        {
            double qx = t.RotX, qy = t.RotY, qz = t.RotZ, qw = t.RotW;
            // t = 2 * (q.xyz x v); v' = v + w * t + q.xyz x t
            double tx = 2 * ((qy * vz) - (qz * vy));
            double ty = 2 * ((qz * vx) - (qx * vz));
            double tz = 2 * ((qx * vy) - (qy * vx));
            return new[]
            {
                vx + (qw * tx) + ((qy * tz) - (qz * ty)),
                vy + (qw * ty) + ((qz * tx) - (qx * tz)),
                vz + (qw * tz) + ((qx * ty) - (qy * tx))
            };
        }

        private static IssueCameraPose Phase1Pose(double x, double y, double z) => new IssueCameraPose
        {
            PosX = x,
            PosY = y,
            PosZ = z,
            DirX = 0,
            DirY = 1,
            DirZ = 0,
            UpX = 0,
            UpY = 0,
            UpZ = 1,
            FieldOfViewDegrees = 45
        };

        private static void Phase1Near(double expected, double actual, string label)
        {
            var tolerance = 1e-6 * Math.Max(1.0, Math.Abs(expected));
            True(Math.Abs(expected - actual) <= tolerance, label + ": expected " + expected.ToString("R", CultureInfo.InvariantCulture)
                + ", got " + actual.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
