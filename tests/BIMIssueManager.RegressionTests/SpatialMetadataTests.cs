using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunSpatialMetadataTests()
        {
            RunPure("R14 preserves typed IFC JSON and excludes it from Revit lookup and copy", () =>
            {
                const string json = "[{\"elementId\":42},{\"elementId\":42,\"idKind\":\"ifcExpress\",\"ifcGlobalId\":\"IfcId42\"}]";
                var refs = SpatialMetadataSerializer.DeserializeElementRefs(json);
                Equal(2, refs.Count);
                Equal("revit", refs[0].IdKind);
                True(refs[0].CanLocateInRevit, "Legacy numeric ref remains selectable");
                True(!refs[1].CanLocateInRevit && refs[1].RevitElementId == null, "IFC identity cannot be used for Revit lookup");
                Equal(42L, refs[1].IfcExpressId.Value);
                Equal("IfcId42", refs[1].IfcGlobalId);
                Equal(string.Empty, SpatialMetadataSerializer.FormatCopyableElementIds(new[] { refs[1] }));
                True(SpatialMetadataSerializer.ElementRefsEqual(refs,
                    SpatialMetadataSerializer.DeserializeElementRefs(SpatialMetadataSerializer.SerializeElementRefs(refs))),
                    "Typed JSON round-trip");
            });

            RunPure("R6 detects only known conflicting coordinate modes", () =>
            {
                True(CloudSyncCoordinator.HasCoordinateModeMismatch(CoordinateSystemMode.Shared, " ProjectInternal "), "Shared host mismatch");
                True(CloudSyncCoordinator.HasCoordinateModeMismatch(CoordinateSystemMode.ProjectInternal, "shared"), "Internal host mismatch");
                True(!CloudSyncCoordinator.HasCoordinateModeMismatch(CoordinateSystemMode.Shared, "Shared"), "Matching mode");
                True(!CloudSyncCoordinator.HasCoordinateModeMismatch(null, "Shared"), "Unknown host");
                True(!CloudSyncCoordinator.HasCoordinateModeMismatch(CoordinateSystemMode.Shared, "Unknown"), "Unknown cloud mode");
                True(!CloudSyncCoordinator.HasCoordinateModeMismatch(CoordinateSystemMode.Shared, "1"), "Reject numeric enum values");
            });

            RunPure("SpatialMetadataSerializer round-trips camera poses and element refs safely", () =>
            {
                var pose = new IssueCameraPose
                {
                    IsPerspective = true,
                    PosX = 123.456789,
                    PosY = -45.6789,
                    PosZ = 18.25,
                    DirX = 0.6,
                    DirY = -0.8,
                    DirZ = 0.0,
                    UpX = 0.0,
                    UpY = 0.0,
                    UpZ = 1.0,
                    FieldOfViewDegrees = 52.5,
                    ViewToWorldScale = 1.0,
                    SectionBoxMinX = 130.0,
                    SectionBoxMinY = -40.0,
                    SectionBoxMinZ = 15.0,
                    SectionBoxMaxX = 125.0, // deliberately inverted to verify min/max normalization
                    SectionBoxMaxY = -44.0,
                    SectionBoxMaxZ = 17.5
                };

                var camJson = SpatialMetadataSerializer.SerializeCamera(pose);
                True(!string.IsNullOrEmpty(camJson), "Camera JSON serialized");
                var parsedPose = SpatialMetadataSerializer.DeserializeCamera(camJson);
                True(parsedPose != null && parsedPose.HasSectionBox, "Camera JSON deserialized with SectionBox");
                True(SpatialMetadataSerializer.CameraEquals(pose, parsedPose), "Camera round-trip matches");
                Equal(125.0, parsedPose.SectionBoxMinX.Value);
                Equal(130.0, parsedPose.SectionBoxMaxX.Value);

                var ortho = new IssueCameraPose
                {
                    IsPerspective = false,
                    PosX = 1.0,
                    PosY = 2.0,
                    PosZ = 3.0,
                    DirX = 0.0,
                    DirY = 1.0,
                    DirZ = 0.0,
                    UpX = 0.0,
                    UpY = 0.0,
                    UpZ = 1.0,
                    ViewToWorldScale = 14.5
                };
                var parsedOrtho = SpatialMetadataSerializer.DeserializeCamera(SpatialMetadataSerializer.SerializeCamera(ortho));
                True(parsedOrtho != null && !parsedOrtho.IsPerspective && !parsedOrtho.HasSectionBox, "Ortho camera preserved");
                Equal(14.5, parsedOrtho.ViewToWorldScale);

                True(SpatialMetadataSerializer.DeserializeCamera("not json") == null, "Malformed camera returns null");
                True(SpatialMetadataSerializer.DeserializeCamera("{\"posX\":0,\"posY\":0,\"posZ\":0,\"dirX\":0,\"dirY\":0,\"dirZ\":0,\"upX\":0,\"upY\":0,\"upZ\":1}") == null,
                    "Zero direction vector rejected");

                var invalidNanPose = new IssueCameraPose { PosX = double.NaN, DirZ = -1, UpY = 1 };
                True(SpatialMetadataSerializer.SerializeCamera(invalidNanPose) == null, "NaN camera rejected");

                var refs = new[]
                {
                    new IssueElementRef
                    {
                        Role = "ClashA",
                        SourceModelFile = "MEP_L04.nwc",
                        RevitUniqueId = "3f2a10c4-1122-3344-5566-abcdef123456-00075a1f",
                        RevitElementId = 9000000482191L,
                        CategoryName = "Pipes",
                        ElementName = "Chilled \"Supply\"\nØ150mm \\ ท่อน้ำเย็น"
                    },
                    // Duplicate key should collapse during normalization
                    new IssueElementRef
                    {
                        Role = "ClashA",
                        SourceModelFile = "MEP_L04.nwc",
                        RevitUniqueId = "3f2a10c4-1122-3344-5566-abcdef123456-00075a1f",
                        RevitElementId = 9000000482191L,
                        CategoryName = "Pipes",
                        ElementName = "Duplicate"
                    },
                    new IssueElementRef
                    {
                        Role = "ClashB",
                        SourceModelFile = "STR_Tower.nwc",
                        RevitUniqueId = "a1b2c3d4-0001-0002-0003-000000000009",
                        RevitElementId = 109422L,
                        CategoryName = "Structural Framing",
                        ElementName = "RC Beam B1"
                    },
                    new IssueElementRef
                    {
                        Role = "Primary",
                        SourceModelFile = "Empty.nwc"
                    }
                };

                var refsJson = SpatialMetadataSerializer.SerializeElementRefs(refs);
                var parsedRefs = SpatialMetadataSerializer.DeserializeElementRefs(refsJson);
                Equal(2, parsedRefs.Count);
                Equal(9000000482191L, parsedRefs[0].RevitElementId.Value);
                Equal("Chilled \"Supply\"\nØ150mm \\ ท่อน้ำเย็น", parsedRefs[0].ElementName);
                True(SpatialMetadataSerializer.ElementRefsEqual(refs, parsedRefs), "ElementRefs equal");

                var summary = SpatialMetadataSerializer.FormatElementRefsSummary(parsedRefs);
                True(summary.Contains("#9000000482191") && summary.Contains("#109422"), "Summary includes both IDs: " + summary);
                Equal("9000000482191, 109422", SpatialMetadataSerializer.FormatCopyableElementIds(parsedRefs));
            });

            RunPure("NavisworksSpatialExtractor camera math handles unit conversion and section box limits", () =>
            {
                // Identity quaternion -> Forward (0,0,-1), Up (0,1,0); feet -> meters (* 0.3048)
                var boxFt = NavisworksSpatialExtractor.ComputePointSectionBoxMeters(3.048, 6.096, 1.5, 1.25);
                var feetCam = NavisworksSpatialExtractor.BuildCameraPoseFromVectors(
                    10.0, 20.0, 5.0,
                    0.0, 0.0, 0.0, 1.0,
                    isPerspective: true,
                    heightField: Math.PI / 3.0,
                    metersPerUnit: 0.3048,
                    sectionBoxMeters: boxFt);
                True(feetCam != null && feetCam.HasSectionBox, "Feet camera extracted");
                True(Math.Abs(feetCam.PosX - 3.048) < 1e-6, "PosX scaled to meters");
                True(Math.Abs(feetCam.PosY - 6.096) < 1e-6, "PosY scaled to meters");
                True(Math.Abs(feetCam.DirZ - (-1.0)) < 1e-6, "Identity quaternion looks along -Z");
                True(Math.Abs(feetCam.UpY - 1.0) < 1e-6, "Identity quaternion up +Y");
                True(Math.Abs(feetCam.FieldOfViewDegrees - 60.0) < 1e-6, "FOV converted to degrees");

                // Millimeter bounds small box pads + enforces minimum 2.5m span
                var tightMmBox = NavisworksSpatialExtractor.ComputeBoundsSectionBoxMeters(
                    1000.0, 2000.0, 3000.0,
                    1200.0, 2200.0, 3100.0,
                    null, null, null,
                    metersPerUnit: 0.001,
                    paddingMeters: 0.75,
                    minSpanMeters: 2.5);
                True(tightMmBox != null && Math.Abs((tightMmBox[3] - tightMmBox[0]) - 2.5) < 1e-6, "Minimum 2.5m X span enforced");

                // Oversized raw bounds > 20m fall back cleanly to +/-1.25m around pin point
                var hugeBox = NavisworksSpatialExtractor.ComputeBoundsSectionBoxMeters(
                    0.0, 0.0, 0.0,
                    50.0, 5.0, 5.0,
                    10.0, 20.0, 30.0,
                    metersPerUnit: 1.0);
                True(hugeBox != null && Math.Abs(hugeBox[0] - 8.75) < 1e-6 && Math.Abs(hugeBox[3] - 11.25) < 1e-6,
                    "Oversized bounds clamped around pin center");

                // BCF camera already in meters adds +/-1.25m focus section box
                var bcfCam = NavisworksSpatialExtractor.BuildCameraPoseFromBcf(
                    0.0, 0.0, 0.0,
                    2.0, 0.0, 0.0,
                    0.0, 0.0, 2.0,
                    isPerspective: false,
                    fovDegrees: 45.0,
                    viewToWorldScale: 12.0);
                True(bcfCam != null && bcfCam.HasSectionBox && Math.Abs(bcfCam.SectionBoxMinX.Value - 1.75) < 1e-6,
                    "BCF focus section box built at +3m ahead");

                True(NavisworksSpatialExtractor.TryParseElementIdText("#482191", out var eid1) && eid1 == 482191L, "Parses #482191");
                True(NavisworksSpatialExtractor.TryParseElementIdText(" 9000000482191 ", out var eid2) && eid2 == 9000000482191L, "Parses 64-bit ID");
                True(NavisworksSpatialExtractor.TryParseElementIdText("989,430", out var eid3) && eid3 == 989430L, "Parses comma-formatted ID");
                True(!NavisworksSpatialExtractor.TryParseElementIdText("-5", out _), "Rejects negative ID");
                True(!NavisworksSpatialExtractor.TryParseElementIdText("abc", out _), "Rejects non-numeric ID");

                var preferredRefs = NavisworksSpatialExtractor.PreferNumericElementRefs(new[]
                {
                    new IssueElementRef { Role = "ClashA", RevitUniqueId = "808b45f8-5bcd-4685-99cf-35ea9fda18a5" },
                    new IssueElementRef { Role = "ClashA", SourceModelFile = "ITG_T5C_ST_ALL_V26.nwc", RevitElementId = 989430L }
                });
                Equal(1, preferredRefs.Count);
                Equal(989430L, preferredRefs[0].RevitElementId.Value);

                var guidOnlyRefs = NavisworksSpatialExtractor.PreferNumericElementRefs(new[]
                {
                    new IssueElementRef { Role = "ClashA", RevitUniqueId = "808b45f8-5bcd-4685-99cf-35ea9fda18a5" }
                });
                Equal(1, guidOnlyRefs.Count);
                Equal("808b45f8-5bcd-4685-99cf-35ea9fda18a5", guidOnlyRefs[0].RevitUniqueId);
            });

            RunSqlite("SQLite v19 persists and updates spatial metadata including 64-bit Revit IDs", scope =>
            {
                var pose = new IssueCameraPose
                {
                    IsPerspective = true,
                    PosX = 10.5,
                    PosY = 20.25,
                    PosZ = 4.5,
                    DirX = 0.0,
                    DirY = 0.70710678,
                    DirZ = -0.70710678,
                    UpX = 0.0,
                    UpY = 0.70710678,
                    UpZ = 0.70710678,
                    FieldOfViewDegrees = 50.0,
                    SectionBoxMinX = 9.0,
                    SectionBoxMinY = 19.0,
                    SectionBoxMinZ = 3.0,
                    SectionBoxMaxX = 12.0,
                    SectionBoxMaxY = 22.0,
                    SectionBoxMaxZ = 6.0
                };
                var refs = new[]
                {
                    new IssueElementRef
                    {
                        Role = "Primary",
                        SourceModelFile = "ARC_L02.nwc",
                        RevitUniqueId = "12345678-1234-1234-1234-1234567890ab-0001a2b3",
                        RevitElementId = 9000000107187L,
                        CategoryName = "Walls",
                        ElementName = "Basic Wall"
                    }
                };

                var issue = new Issue(
                    "Wall penetration missing",
                    coordinateMode: CoordinateSystemMode.ProjectInternal,
                    pinMetersX: 10.5,
                    pinMetersY: 21.0,
                    pinMetersZ: 4.0,
                    cameraPose: pose,
                    elementRefs: refs);
                scope.Database.Add(issue);

                var loaded = scope.Database.GetAll().Single();
                Equal(CoordinateSystemMode.ProjectInternal, loaded.CoordinateMode);
                True(loaded.HasPinMeters && Math.Abs(loaded.PinMetersX.Value - 10.5) < 1e-6, "PinMetersX persisted");
                True(SpatialMetadataSerializer.CameraEquals(pose, loaded.CameraPose), "CameraPose persisted");
                Equal(1, loaded.ElementRefs.Count);
                Equal(9000000107187L, loaded.ElementRefs[0].RevitElementId.Value);

                var updatedPose = pose.Clone();
                updatedPose.PosZ = 8.75;
                scope.Database.UpdateSpatialMetadata(
                    issue.Id,
                    CoordinateSystemMode.Shared,
                    pinMetersX: 11.0,
                    pinMetersY: 22.0,
                    pinMetersZ: 5.0,
                    updatePinMeters: true,
                    cameraPose: updatedPose,
                    updateCameraPose: true,
                    touchUpdatedAt: true);

                var reloaded = scope.Database.GetAll().Single();
                Equal(CoordinateSystemMode.Shared, reloaded.CoordinateMode);
                Equal(8.75, reloaded.CameraPose.PosZ);
                Equal(11.0, reloaded.PinMetersX.Value);

                // ReadIssuesFromFileReadOnly supports both v19 DB and older v18 DB without spatial columns
                var roV19 = IssueDatabase.ReadIssuesFromFileReadOnly(scope.Database.DatabasePath, out _, out _, out _);
                Equal(1, roV19.Count);
                True(roV19[0].CameraPose != null && Math.Abs(roV19[0].CameraPose.PosZ - 8.75) < 1e-6, "ReadOnly v19 reads CameraPose");

                var v18Fixture = CreateFixture(scope, 18);
                var roV18 = IssueDatabase.ReadIssuesFromFileReadOnly(v18Fixture, out _, out _, out _);
                Equal(1, roV18.Count);
                Equal(CoordinateSystemMode.Shared, roV18[0].CoordinateMode);
            });

            RunSqlite("OneDrive channel syncs CameraPose, PinMeters, and ElementRefs end-to-end without losing spatial metadata", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "SpatialProject");
                var keyA = @"C:\Users\Ball\OneDrive\Combine.nwf";
                var keyB = @"C:\Users\Somchai\OneDrive\MEP.rvt";

                using var dbA = CreatePeerDatabase(scope.Root, "spA", keyA);
                using var dbB = CreatePeerDatabase(scope.Root, "spB", keyB);

                var poseA = new IssueCameraPose
                {
                    IsPerspective = true,
                    PosX = 24.5,
                    PosY = -12.0,
                    PosZ = 7.2,
                    DirX = 0.0,
                    DirY = 0.0,
                    DirZ = -1.0,
                    UpX = 0.0,
                    UpY = 1.0,
                    UpZ = 0.0,
                    FieldOfViewDegrees = 48.0,
                    SectionBoxMinX = 23.25,
                    SectionBoxMinY = -13.25,
                    SectionBoxMinZ = 5.95,
                    SectionBoxMaxX = 25.75,
                    SectionBoxMaxY = -10.75,
                    SectionBoxMaxZ = 8.45
                };
                var refsA = new[]
                {
                    new IssueElementRef
                    {
                        Role = "ClashA",
                        SourceModelFile = "MEP.nwc",
                        RevitUniqueId = "uid-clash-a",
                        RevitElementId = 482191L,
                        CategoryName = "Pipes",
                        ElementName = "CHWS Ø200"
                    },
                    new IssueElementRef
                    {
                        Role = "ClashB",
                        SourceModelFile = "STR.nwc",
                        RevitUniqueId = "uid-clash-b",
                        RevitElementId = 109422L,
                        CategoryName = "Structural Framing",
                        ElementName = "Beam B12"
                    },
                    new IssueElementRef
                    {
                        Role = "ClashB", SourceModelFile = "STR.ifc", IdKind = "ifcExpress",
                        IfcExpressId = 109422L, IfcGlobalId = "IfcBeam42"
                    }
                };

                var issueA = new Issue(
                    "Pipe vs Beam #1",
                    "Move pipe down 150mm",
                    IssueStatus.Open,
                    IssuePriority.High,
                    "Somchai",
                    IssueSourceType.Clash,
                    "Clash/11111111-1111-1111-1111-111111111111/22222222-2222-2222-2222-222222222222",
                    pinX: 24500.0,
                    pinY: -12000.0,
                    pinZ: 7200.0,
                    coordinateMode: CoordinateSystemMode.Shared,
                    pinMetersX: 24.5,
                    pinMetersY: -12.0,
                    pinMetersZ: 7.2,
                    cameraPose: poseA,
                    elementRefs: refsA);
                dbA.Add(issueA);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "SpatialProject", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding { DatabaseId = dbA.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbA.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                var bindingB = new OneDriveSyncBinding { DatabaseId = dbB.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbB.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                Thread.Sleep(25);
                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "Combine.nwf", null, false);
                True(coordA.PushPendingNow(true), "Peer A baseline pushed");

                Thread.Sleep(25);
                using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "MEP.rvt", null, false);
                var pullB = coordB.PullPendingNow();
                Equal(1, pullB.AddedCount);
                Equal(0, pullB.ConflictsDeferred);

                var onB = dbB.GetAll().Single();
                Equal(CoordinateSystemMode.Shared, onB.CoordinateMode);
                True(onB.HasPinMeters && Math.Abs(onB.PinMetersX.Value - 24.5) < 1e-6, "Peer B received PinMetersX");
                True(SpatialMetadataSerializer.CameraEquals(poseA, onB.CameraPose), "Peer B received CameraPose");
                True(SpatialMetadataSerializer.ElementRefsEqual(refsA, onB.ElementRefs), "Peer B received ElementRefs");
                var ifcOnB = onB.ElementRefs.Single(r => r.IsIfcExpress);
                Equal("IfcBeam42", ifcOnB.IfcGlobalId);
                Equal(109422L, ifcOnB.IfcExpressId.Value);
                True(!ifcOnB.CanLocateInRevit, "Cloud-compatible XML does not revive a colliding Revit ID");

                // Peer B (Revit Modeler) marks InReview + adds comment; Peer A retains spatial data and receives status
                Thread.Sleep(30);
                onB.Update(onB.Title, onB.Description, IssueStatus.InReview, onB.Priority, onB.Assignee, onB.DueDate);
                dbB.Update(onB);
                dbB.AddComment(onB.Id, "Shifted pipe -150mm in Revit", "Somchai");
                True(coordB.PushPendingNow(false), "Peer B pushed reply delta");

                Thread.Sleep(25);
                var pullA = coordA.PullPendingNow();
                Equal(1, pullA.UpdatedCount);
                Equal(1, pullA.CommentsAppended);
                var onA = dbA.GetAll().Single();
                Equal(IssueStatus.InReview, onA.Status);
                True(SpatialMetadataSerializer.CameraEquals(poseA, onA.CameraPose), "Peer A kept CameraPose");
                True(SpatialMetadataSerializer.ElementRefsEqual(refsA, onA.ElementRefs), "Peer A kept ElementRefs");

                // Peer A updates CameraPose -> Peer B pulls updated camera
                Thread.Sleep(30);
                var movedPose = poseA.Clone();
                movedPose.PosX = 31.25;
                dbA.UpdateSpatialMetadata(onA.Id, cameraPose: movedPose, updateCameraPose: true, touchUpdatedAt: true);
                True(coordA.PushPendingNow(false), "Peer A pushed updated camera");

                Thread.Sleep(25);
                var pullB2 = coordB.PullPendingNow();
                Equal(1, pullB2.UpdatedCount);
                Equal(31.25, dbB.GetAll().Single().CameraPose.PosX);

                // Peer A moves pin onto a new Revit element via Update pin (SetPinPosition + SetElementRefs + TouchUpdatedAt)
                Thread.Sleep(30);
                var movedRefs = new[]
                {
                    new IssueElementRef
                    {
                        Role = "Primary",
                        SourceModelFile = "02-ST_For Shop Drawing.rvt",
                        RevitElementId = 3068584L,
                        CategoryName = "Structural Framing",
                        ElementName = "LC-150x50x20x3.2mm"
                    }
                };
                var latestOnA = dbA.GetAll().Single();
                latestOnA.SetPinPosition(40.5, 22.0, 9.5);
                latestOnA.SetPinMeters(40.5, 22.0, 9.5);
                latestOnA.SetElementRefs(movedRefs);
                latestOnA.TouchUpdatedAt();
                dbA.Update(latestOnA);
                True(coordA.PushPendingNow(false), "Peer A pushed updated pin and ElementRefs");

                Thread.Sleep(25);
                var pullB3 = coordB.PullPendingNow();
                Equal(1, pullB3.UpdatedCount);
                var afterPinMoveOnB = dbB.GetAll().Single();
                Equal(1, afterPinMoveOnB.ElementRefs.Count);
                Equal(3068584L, afterPinMoveOnB.ElementRefs[0].RevitElementId.Value);
                True(afterPinMoveOnB.PinX.HasValue && Math.Abs(afterPinMoveOnB.PinX.Value - 40.5) < 1e-6, "Peer B received moved PinX");
                True(afterPinMoveOnB.HasPinMeters && Math.Abs(afterPinMoveOnB.PinMetersX.Value - 40.5) < 1e-6, "Peer B received moved PinMetersX");

                // Restore refsA for legacy partial manifest check below
                refsA = movedRefs;

                // Legacy/partial manifest omitting Camera and ElementRefs does NOT wipe local spatial metadata
                Thread.Sleep(30);
                var refreshedOnB = dbB.GetAll().Single();
                refreshedOnB.Update("Renamed remotely", refreshedOnB.Description, IssueStatus.Closed, refreshedOnB.Priority, refreshedOnB.Assignee, refreshedOnB.DueDate);
                dbB.Update(refreshedOnB);

                var legacyZip = Path.Combine(scope.Root, "legacy-partial.bimsync");
                Sync(dbB).ExportPackage(legacyZip, SyncExportScope.IncrementalDelta, null, null, false, false, false, "MEP.rvt", keyB, meta.ChannelId, CoordinateSystemMode.Shared);
                StripSpatialNodesFromBimsync(legacyZip);

                var applyLegacy = Sync(dbA).TryAutoApplyChannelPackage(legacyZip, keyA, "Combine.nwf", meta.ChannelId, null);
                Equal(ChannelPackageApplyStatus.Applied, applyLegacy.Status);
                var afterLegacy = dbA.GetAll().Single();
                Equal(IssueStatus.Closed, afterLegacy.Status);
                True(SpatialMetadataSerializer.CameraEquals(movedPose, afterLegacy.CameraPose), "Legacy sync did not wipe CameraPose");
                True(SpatialMetadataSerializer.ElementRefsEqual(refsA, afterLegacy.ElementRefs), "Legacy sync did not wipe ElementRefs");
            });

            RunPure("RevitCoordinateMath converts meters/feet, transforms shared AABB, orthogonalizes cameras, and matches models/assignees", () =>
            {
                True(Math.Abs(0.3048 - RevitCoordinateMath.FeetToMeters(1.0)) < 1e-9, "FeetToMeters conversion");
                True(Math.Abs((1.0 / 0.3048) - RevitCoordinateMath.MetersToFeet(1.0)) < 1e-9, "MetersToFeet conversion");

                // 90-degree yaw rotation around Z plus origin shift in internal feet
                var sharedToInternal = new AffineTransform3D(
                    new SpatialPoint3D(10.0, 20.0, 5.0),
                    new SpatialPoint3D(0.0, 1.0, 0.0),
                    new SpatialPoint3D(-1.0, 0.0, 0.0),
                    new SpatialPoint3D(0.0, 0.0, 1.0));

                var pFeet = RevitCoordinateMath.MetersToFeet(0.3048, 0.6096, 0.9144); // (1, 2, 3) ft
                var mapped = RevitCoordinateMath.TransformPoint3D(sharedToInternal, pFeet);
                True(Math.Abs(8.0 - mapped.X) < 1e-6, "Transformed X");   // 10 + 0*1 + (-1)*2
                True(Math.Abs(21.0 - mapped.Y) < 1e-6, "Transformed Y");  // 20 + 1*1 + 0*2
                True(Math.Abs(8.0 - mapped.Z) < 1e-6, "Transformed Z");   // 5 + 3

                // Box around zero-thickness point expands to >= MinimumBoxSpanFeet
                True(RevitCoordinateMath.TryTransformMetersBoxToInternalFeetAabb(
                    1.0, 2.0, 3.0, 1.0, 2.0, 3.0, sharedToInternal, true, out var zeroBox), "Zero-thickness AABB padded");
                True((zeroBox.Max.X - zeroBox.Min.X) >= RevitCoordinateMath.MinimumBoxSpanFeet - 1e-9, "X padded");
                True((zeroBox.Max.Y - zeroBox.Min.Y) >= RevitCoordinateMath.MinimumBoxSpanFeet - 1e-9, "Y padded");
                True((zeroBox.Max.Z - zeroBox.Min.Z) >= RevitCoordinateMath.MinimumBoxSpanFeet - 1e-9, "Z padded");

                // Camera axes slightly non-orthogonalized must produce strictly orthogonal unit Forward/Up
                var skewedPose = new IssueCameraPose
                {
                    PosX = 3.048,
                    PosY = 0.0,
                    PosZ = 1.524,
                    DirX = 1.0,
                    DirY = 0.0,
                    DirZ = 0.0,
                    UpX = 0.2,
                    UpY = 0.0,
                    UpZ = 0.98
                };
                True(RevitCoordinateMath.TryOrthogonalizeCameraAxes(skewedPose, AffineTransform3D.Identity, false, out var cam), "Skewed camera orthogonalized");
                True(Math.Abs(cam.Forward.Dot(cam.Up)) < 1e-9, "Camera forward/up orthogonal");
                True(Math.Abs(1.0 - cam.Forward.Length) < 1e-9, "Camera forward unit length");
                True(Math.Abs(1.0 - cam.Up.Length) < 1e-9, "Camera up unit length");

                // Pin center fallback
                var pinIssue = new Issue("Pin Issue", "", IssueStatus.Open, IssuePriority.Normal, "ball", IssueSourceType.Manual,
                    pinMetersX: 12.0, pinMetersY: 24.0, pinMetersZ: 4.5);
                True(RevitCoordinateMath.TryComputeIssueTargetCenterMeters(pinIssue, out var center), "Pin center computed");
                True(Math.Abs(12.0 - center.X) < 1e-9, "Pin X");
                True(Math.Abs(24.0 - center.Y) < 1e-9, "Pin Y");
                True(Math.Abs(4.5 - center.Z) < 1e-9, "Pin Z");

                // Filename & user matching
                True(RevitCoordinateMath.MatchesModelFileName(@"C:\Share\MEP_L04.nwc", "MEP_L04"), "NWC matches RVT stem");
                True(RevitCoordinateMath.MatchesModelFileName("PROJ_ARCH.rvt", "PROJ_ARCH_Detached.rvt"), "Detached suffix matches");
                True(!RevitCoordinateMath.MatchesModelFileName("PROJ_STR.rvt", "PROJ_MEP.rvt"), "Distinct models do not match");

                True(RevitCoordinateMath.IsAssigneeMatchForUser("Architect; best.ball", "best.ball"), "Exact assignee token match");
                True(RevitCoordinateMath.IsAssigneeMatchForUser("best.ball@company.com, MEP", "best.ball"), "Email local part match");
                True(!RevitCoordinateMath.IsAssigneeMatchForUser("Structural Lead", "best.ball"), "Unmatched assignee rejected");

                // Phase D: Pushpin internal feet computation & viewport nearest-pin snap
                True(RevitCoordinateMath.TryComputeIssuePinInternalFeet(pinIssue, sharedToInternal, true, out var mappedPinFeet), "Pin mapped to internal feet");
                var pinMarkers = new[]
                {
                    new PushpinMarker3D(pinIssue.Id, "ISSUE-001", IssueStatus.Open, IssuePriority.High, mappedPinFeet, false),
                    new PushpinMarker3D(Guid.NewGuid(), "ISSUE-002", IssueStatus.Closed, IssuePriority.Low, new SpatialPoint3D(500.0, 500.0, 0.0), false)
                };
                var nearHead = new SpatialPoint3D(mappedPinFeet.X + 1.0, mappedPinFeet.Y - 1.0, mappedPinFeet.Z + 3.5);
                var snapped = RevitCoordinateMath.FindNearestPushpin(pinMarkers, nearHead, 10.0);
                True(snapped.HasValue && snapped.Value == pinIssue.Id, "Clicked point near pin head snaps to ISSUE-001");
                var miss = RevitCoordinateMath.FindNearestPushpin(pinMarkers, new SpatialPoint3D(1000.0, 1000.0, 0.0), 10.0);
                True(!miss.HasValue, "Distant click returns null");

                // Smart coordinate-mode fallback when Shared transforms an Internal point outside active model extents
                var modelExtents = new SpatialBoundingBox3D(
                    new SpatialPoint3D(0.0, 0.0, -20.0),
                    new SpatialPoint3D(200.0, 200.0, 80.0));
                var shiftedAffine = new AffineTransform3D(
                    new SpatialPoint3D(5000.0, 5000.0, 0.0),
                    new SpatialPoint3D(1.0, 0.0, 0.0),
                    new SpatialPoint3D(0.0, 1.0, 0.0),
                    new SpatialPoint3D(0.0, 0.0, 1.0));
                var internalPointIssue = new Issue(
                    "Cross-Model Point",
                    "",
                    IssueStatus.Open,
                    IssuePriority.High,
                    "ball",
                    IssueSourceType.Manual,
                    pinMetersX: RevitCoordinateMath.FeetToMeters(50.0),
                    pinMetersY: RevitCoordinateMath.FeetToMeters(60.0),
                    pinMetersZ: RevitCoordinateMath.FeetToMeters(10.0));
                var chosenForInternal = RevitCoordinateMath.SelectCoordinateModeForModelExtents(
                    internalPointIssue,
                    CoordinateSystemMode.Shared,
                    shiftedAffine,
                    modelExtents,
                    out var usedOppositeFallback);
                True(chosenForInternal == CoordinateSystemMode.ProjectInternal && usedOppositeFallback,
                    "Falls back to ProjectInternal when Shared shifts point far outside model extents");

                var chosenAlreadyInside = RevitCoordinateMath.SelectCoordinateModeForModelExtents(
                    internalPointIssue,
                    CoordinateSystemMode.Shared,
                    AffineTransform3D.Identity,
                    modelExtents,
                    out var usedOppositeWhenInside);
                True(chosenAlreadyInside == CoordinateSystemMode.Shared && !usedOppositeWhenInside,
                    "Preserves Shared when Shared already lands inside model extents");
                var jumpOpts = new JumpToIssueOptions();
                True(Math.Abs(3.0 - jumpOpts.SectionBoxPaddingMeters) < 1e-9,
                    "Default SectionBox padding is ±3.0 m");
                True(jumpOpts.SectionBoxMode == HostSectionBoxMode.Keep,
                    "Default JumpToIssueOptions SectionBoxMode is Keep (Zoom Camera only)");
                True(!jumpOpts.UseActive3DViewIfAvailable,
                    "Default JumpToIssueOptions always targets BIM Issue View");
                True(!jumpOpts.FitMatchedElementsBounds,
                    "Default JumpToIssueOptions FitMatchedElementsBounds is false");
                var jumpRes = new HostJumpResult(true, 1, 0, false, "ok", isSectionBoxActive: true);
                True(jumpRes.IsSectionBoxActive, "HostJumpResult preserves IsSectionBoxActive flag");
            });

            RunPure("3D Pushpin customization model, badge formatter, and 4-shape vector glyph geometry", () =>
            {
                Equal(1L, AppSettings.ParseIssueNumberFromDisplayId("ISSUE-001"));
                Equal(99L, AppSettings.ParseIssueNumberFromDisplayId("ISSUE-099"));
                Equal(256L, AppSettings.ParseIssueNumberFromDisplayId("ISSUE-256"));
                Equal(12L, AppSettings.ParseIssueNumberFromDisplayId("#12"));
                Equal(0L, AppSettings.ParseIssueNumberFromDisplayId(""));

                Equal("#1", AppSettings.FormatPinBadgeLabel(1, PushpinLabelFormat.ShortNumber));
                Equal("#99", AppSettings.FormatPinBadgeLabel(99, PushpinLabelFormat.ShortNumber));
                Equal("256", AppSettings.FormatPinBadgeLabel(256, PushpinLabelFormat.ShortNumber));
                Equal("IS-01", AppSettings.FormatPinBadgeLabel(1, PushpinLabelFormat.PrefixCode));
                Equal("IS-256", AppSettings.FormatPinBadgeLabel(256, PushpinLabelFormat.PrefixCode));
                Equal(string.Empty, AppSettings.FormatPinBadgeLabel(1, PushpinLabelFormat.None));

                var custom = new AppSettings
                {
                    ClashSideAColorHex = "#112233",
                    PinShapeStyle = PushpinShapeStyle.Hexagon,
                    PinSizePreset = PushpinSizePreset.Large,
                    PinLabelFormat = PushpinLabelFormat.PrefixCode,
                    PinShowCrosshairReticle = false,
                    PinBillboardFaceCamera = false,
                    PinStatusOpenColorHex = "#ef4444",
                    PinStatusPendingColorHex = "#10b981"
                };
                Equal("#EF4444", custom.PinStatusOpenColorHex);
                True(Math.Abs(1.44 - custom.GetPinScaleMultiplier()) < 1e-6, "Large pin scale multiplier is 1.44");

                var cloned = custom.Clone();
                True(custom.HasSamePushpinAppearance(cloned), "Cloned settings preserve pushpin appearance");

                cloned.ResetPushpinDefaults();
                Equal("#112233", cloned.ClashSideAColorHex);
                Equal(PushpinShapeStyle.Lollipop, cloned.PinShapeStyle);
                Equal(PushpinSizePreset.Small, cloned.PinSizePreset);
                True(cloned.PinShowCrosshairReticle && cloned.PinBillboardFaceCamera, "ResetPushpinDefaults restores reticle & billboard");
                True(!custom.HasSamePushpinAppearance(cloned), "Detects changed pushpin appearance");

                foreach (PushpinShapeStyle shape in Enum.GetValues(typeof(PushpinShapeStyle)))
                {
                    var poly = PushpinVectorGeometry.BuildHeadPolygon(shape, 0.0, 27.0, 11.6, 6.0, 36);
                    True(poly != null && poly.Length >= 6, "Polygon built for " + shape);
                    for (int i = 0; i < poly.Length; i++)
                    {
                        True(!double.IsNaN(poly[i].X) && !double.IsInfinity(poly[i].X)
                            && !double.IsNaN(poly[i].Y) && !double.IsInfinity(poly[i].Y),
                            "Finite vertex in " + shape);
                    }
                }

                var glyphTris = PushpinVectorGeometry.BuildBadgeLabelTriangles("IS-0123456789#", 0.0, 27.0, 8.5);
                True(glyphTris.Count >= 90 && (glyphTris.Count % 3) == 0, "All glyph characters triangulate cleanly in multiples of 3");

                // Camera-ray depth-pull projection math for always-visible Revit DirectContext3D pushpins
                True(PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                        5, 5, 5, 1, 0, 0, 0, 0, 0, 10, 10, 10, out double axisExit)
                    && Math.Abs(axisExit - 5.0) < 1e-6,
                    "Axis-aligned ray from cube center exits at +5.0 ft");

                double invSqrt3 = 1.0 / Math.Sqrt(3.0);
                True(PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                        5, 5, 5, invSqrt3, invSqrt3, invSqrt3, 0, 0, 0, 10, 10, 10, out double diagExit)
                    && Math.Abs(diagExit - (5.0 * Math.Sqrt(3.0))) < 1e-5,
                    "Diagonal isometric ray from cube center exits at corner distance 5*sqrt(3)");

                True(!PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                        12, 5, 5, 1, 0, 0, 0, 0, 0, 10, 10, 10, out _),
                    "Point already past viewer side of box requires zero pull");

                True(Math.Abs(0.75 - PushpinVectorGeometry.ComputePerspectiveCompensationScale(20.0, 5.0)) < 1e-6,
                    "Perspective scale shrinks linearly with pull distance to maintain apparent screen size");
            });
        }

        private static void StripSpatialNodesFromBimsync(string bimsyncPath)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "BIMStrip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                ZipFile.ExtractToDirectory(bimsyncPath, tempDir);
                var manifestPath = Path.Combine(tempDir, "sync-manifest.xml");
                var doc = XDocument.Load(manifestPath);
                foreach (var issEl in doc.Root.Element("Issues").Elements("Issue"))
                {
                    issEl.Element("CoordinateMode")?.Remove();
                    issEl.Element("PinUnit")?.Remove();
                    issEl.Element("PinMetersX")?.Remove();
                    issEl.Element("PinMetersY")?.Remove();
                    issEl.Element("PinMetersZ")?.Remove();
                    issEl.Element("Camera")?.Remove();
                    issEl.Element("ElementRefs")?.Remove();
                }

                doc.Save(manifestPath);
                File.Delete(bimsyncPath);
                ZipFile.CreateFromDirectory(tempDir, bimsyncPath, CompressionLevel.Optimal, false);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }
    }
}
