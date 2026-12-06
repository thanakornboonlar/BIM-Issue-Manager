using System;
using System.Globalization;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.RegressionTests
{
    /// <summary>
    /// Web Orbit / Clash / Viewpoint parity round: 3A (CameraPose section box restored on the
    /// Navisworks fallback camera) and 3B (Materialize Viewpoints candidate selection + EN/TH keys).
    /// </summary>
    internal static partial class Program
    {
        private static void RunViewpointParityTests()
        {
            // Literal meters-per-unit scales keep these tests free of the Navisworks runtime.
            var unitScales = new[] { Tuple.Create("Meters", 1.0), Tuple.Create("Millimeters", 0.001), Tuple.Create("Feet", 0.3048) };

            RunPure("3A TryResolveFallbackCamera converts the CameraPose section box to m, mm, and ft document units", () =>
            {
                foreach (var unit in unitScales)
                {
                    var mpu = unit.Item2;
                    var issue = new Issue("Boxed");
                    issue.SetCameraPose(ParityBoxedPose(-1.5, 2.0, 0.0, 3.048, 6.096, 3.0));
                    True(IssueViewpointNavigation.TryResolveFallbackCamera(issue, mpu, out var target), unit.Item1 + " camera resolved");
                    Equal(IssueCameraFallbackSource.CameraPose, target.Source);
                    True(target.HasSectionBox, unit.Item1 + " section box carried");
                    Phase1Near(-1.5 / mpu, target.SectionMinX, unit.Item1 + " MinX");
                    Phase1Near(2.0 / mpu, target.SectionMinY, unit.Item1 + " MinY");
                    Phase1Near(0.0, target.SectionMinZ, unit.Item1 + " MinZ");
                    Phase1Near(3.048 / mpu, target.SectionMaxX, unit.Item1 + " MaxX");
                    Phase1Near(6.096 / mpu, target.SectionMaxY, unit.Item1 + " MaxY");
                    Phase1Near(3.0 / mpu, target.SectionMaxZ, unit.Item1 + " MaxZ");

                    var json = IssueViewpointNavigation.BuildSectionBoxClippingJson(target);
                    True(json != null && json.Contains("\"OrientedBox3D\"") && json.Contains("\"Enabled\":true"), unit.Item1 + " clipping JSON");
                    True(json.Contains("[[" + (-1.5 / mpu).ToString("R", CultureInfo.InvariantCulture) + ","), unit.Item1 + " JSON min in document units");
                }

                // Explicit numbers: 3.048 m -> 3048 mm -> 10 ft.
                var explicitIssue = new Issue("Explicit");
                explicitIssue.SetCameraPose(ParityBoxedPose(0, 0, 0, 3.048, 3.048, 3.048));
                True(IssueViewpointNavigation.TryResolveFallbackCamera(explicitIssue, 0.001, out var mm), "mm resolved");
                Phase1Near(3048.0, mm.SectionMaxX, "mm MaxX");
                True(IssueViewpointNavigation.TryResolveFallbackCamera(explicitIssue, 0.3048, out var ft), "ft resolved");
                Phase1Near(10.0, ft.SectionMaxZ, "ft MaxZ");
            });

            RunPure("3A degenerate, inverted, or NaN section boxes are dropped without losing the camera", () =>
            {
                var cases = new[]
                {
                    Tuple.Create("flat X", ParityBoxedPose(1, 0, 0, 1, 2, 2)),
                    Tuple.Create("NaN", ParityBoxedPose(double.NaN, 0, 0, 2, 2, 2)),
                    Tuple.Create("Infinity", ParityBoxedPose(0, 0, 0, double.PositiveInfinity, 2, 2)),
                };
                foreach (var c in cases)
                {
                    var issue = new Issue("Bad box " + c.Item1);
                    issue.SetCameraPose(c.Item2);
                    True(IssueViewpointNavigation.TryResolveFallbackCamera(issue, 1.0, out var target), c.Item1 + ": camera still resolves");
                    True(!target.HasSectionBox, c.Item1 + ": box rejected");
                    True(IssueViewpointNavigation.BuildSectionBoxClippingJson(target) == null, c.Item1 + ": no clipping JSON");
                }

                // IssueCameraPose.Clone (via Issue.SetCameraPose) normalizes a swapped min/max, so a stored
                // inverted box is restored correctly; a raw inverted pose is still rejected by the converter.
                var swapped = new Issue("Swapped Z");
                swapped.SetCameraPose(ParityBoxedPose(0, 0, 5, 2, 2, 1));
                True(IssueViewpointNavigation.TryResolveFallbackCamera(swapped, 1.0, out var swappedTarget) && swappedTarget.HasSectionBox, "Stored swapped box normalized");
                Phase1Near(1.0, swappedTarget.SectionMinZ, "Normalized MinZ");
                Phase1Near(5.0, swappedTarget.SectionMaxZ, "Normalized MaxZ");
                True(!IssueViewpointNavigation.TryAssignSectionBox(ParityBoxedPose(0, 0, 5, 2, 2, 1), 1.0, new NavisworksCameraTarget()), "Raw inverted Z rejected");

                // Overflow during conversion (huge meters / tiny scale) must not produce an infinite box.
                var overflowTarget = new NavisworksCameraTarget();
                True(!IssueViewpointNavigation.TryAssignSectionBox(ParityBoxedPose(-1e308, 0, 0, 1e308, 1, 1), 1e-10, overflowTarget), "Overflow rejected");
                True(!overflowTarget.HasSectionBox, "Overflow leaves no box");
                True(!IssueViewpointNavigation.TryAssignSectionBox(ParityBoxedPose(0, 0, 0, 1, 1, 1), double.NaN, new NavisworksCameraTarget()), "NaN scale rejected");
                True(!IssueViewpointNavigation.TryAssignSectionBox(null, 1.0, new NavisworksCameraTarget()), "Null pose rejected");
                True(!IssueViewpointNavigation.TryAssignSectionBox(ParityBoxedPose(0, 0, 0, 1, 1, 1), 1.0, null), "Null target is a no-op");
            });

            RunPure("3A issues without a section box (CameraPose, PinMeters, model pin) navigate with no clipping", () =>
            {
                var camera = new Issue("Camera");
                camera.SetCameraPose(Phase1Pose(1, 2, 3));
                True(IssueViewpointNavigation.TryResolveFallbackCamera(camera, 0.001, out var cameraTarget), "Camera resolved");
                True(!cameraTarget.HasSectionBox, "CameraPose without box");

                var partial = Phase1Pose(1, 2, 3);
                partial.SectionBoxMinX = 0; partial.SectionBoxMaxX = 1; // incomplete box
                var partialIssue = new Issue("Partial box");
                partialIssue.SetCameraPose(partial);
                True(IssueViewpointNavigation.TryResolveFallbackCamera(partialIssue, 1.0, out var partialTarget), "Partial box camera resolved");
                True(!partialTarget.HasSectionBox, "Partial box ignored");

                var pin = new Issue("Pin");
                pin.SetPinMeters(1.0, 2.0, 3.0);
                True(IssueViewpointNavigation.TryResolveFallbackCamera(pin, 1.0, out var pinTarget), "Pin resolved");
                True(!pinTarget.HasSectionBox, "Pin framing has no box");
                True(IssueViewpointNavigation.BuildSectionBoxClippingJson(pinTarget) == null, "No JSON for pin");
                True(IssueViewpointNavigation.BuildSectionBoxClippingJson(null) == null, "No JSON for null target");
            });

            RunPure("3B Materialize Viewpoints selects only unlinked CameraPose / PinMeters issues", () =>
            {
                var camera = new Issue("Camera");
                camera.SetCameraPose(Phase1Pose(1, 2, 3));
                var pin = new Issue("Pin");
                pin.SetPinMeters(1.0, 2.0, 3.0);
                var linked = new Issue("Linked", viewpointReference: Guid.NewGuid().ToString("D"));
                linked.SetCameraPose(Phase1Pose(4, 5, 6));
                var rawPin = new Issue("Raw model pin");
                rawPin.SetPinPosition(10.0, 20.0, 30.0);
                var empty = new Issue("Nothing");

                var candidates = IssueViewpointNavigation.SelectMaterializeCandidates(
                    new[] { camera, pin, linked, rawPin, empty, null }, 0.001, out var unresolved);
                Equal(2, candidates.Count);
                True(candidates.Any(c => c.Key == camera && c.Value.Source == IssueCameraFallbackSource.CameraPose), "CameraPose candidate");
                True(candidates.Any(c => c.Key == pin && c.Value.Source == IssueCameraFallbackSource.PinMeters), "PinMeters candidate");
                Phase1Near(1000.0, candidates.First(c => c.Key == camera).Value.PosX, "Candidate camera in mm");
                Equal(2, unresolved);

                True(IssueViewpointNavigation.SelectMaterializeCandidates(null, 1.0, out var none).Count == 0 && none == 0, "Null list is safe");
                True(IssueViewpointNavigation.SelectMaterializeCandidates(new[] { camera }, double.NaN, out var badScale).Count == 0 && badScale == 1, "Invalid scale yields no candidates");
            });

            RunPure("3B Materialize Viewpoints EN/TH menu, rich tooltip, and dialog keys exist", () =>
            {
                foreach (var key in new[]
                {
                    "Menu.Tools.MaterializeViewpoints", "Tip.Menu.Tools.MaterializeViewpoints",
                    "Materialize.RequiresNwf", "Materialize.NoneFound", "Materialize.Confirm", "Materialize.Summary"
                })
                {
                    True(StringsEn.All.ContainsKey(key) && !string.IsNullOrWhiteSpace(StringsEn.All[key]), "EN " + key);
                    True(StringsTh.All.ContainsKey(key) && !string.IsNullOrWhiteSpace(StringsTh.All[key]), "TH " + key);
                }

                foreach (var tip in new[] { StringsEn.All["Tip.Menu.Tools.MaterializeViewpoints"], StringsTh.All["Tip.Menu.Tools.MaterializeViewpoints"] })
                {
                    True(tip.Split('\n').Length >= 2, "Rich tooltip has title + description");
                }

                foreach (var p in new[] { "{0}", "{1}" })
                {
                    True(StringsEn.All["Materialize.Confirm"].Contains(p) && StringsTh.All["Materialize.Confirm"].Contains(p), "Confirm placeholder " + p);
                }

                foreach (var p in new[] { "{0}", "{1}", "{2}" })
                {
                    True(StringsEn.All["Materialize.Summary"].Contains(p) && StringsTh.All["Materialize.Summary"].Contains(p), "Summary placeholder " + p);
                }
            });
        }

        private static IssueCameraPose ParityBoxedPose(double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
        {
            var pose = Phase1Pose(0, -10, 2);
            pose.SectionBoxMinX = minX;
            pose.SectionBoxMinY = minY;
            pose.SectionBoxMinZ = minZ;
            pose.SectionBoxMaxX = maxX;
            pose.SectionBoxMaxY = maxY;
            pose.SectionBoxMaxZ = maxZ;
            return pose;
        }
    }
}
