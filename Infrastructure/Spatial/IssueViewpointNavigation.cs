using System;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Spatial
{
    internal enum IssueCameraFallbackSource
    {
        None,
        CameraPose,
        PinMeters,
        ModelPin
    }

    /// <summary>
    /// A Navisworks camera expressed in active-document units, free of Navisworks API types so the
    /// math stays testable without a live Navisworks runtime. The rotation is the quaternion
    /// Navisworks expects (camera looks down local -Z with local +Y up).
    /// </summary>
    internal sealed class NavisworksCameraTarget
    {
        public IssueCameraFallbackSource Source { get; set; }
        public double PosX { get; set; }
        public double PosY { get; set; }
        public double PosZ { get; set; }
        public double RotX { get; set; }
        public double RotY { get; set; }
        public double RotZ { get; set; }
        public double RotW { get; set; } = 1.0;
        public bool IsPerspective { get; set; } = true;

        /// <summary>Vertical field of view in radians (perspective) or view height in document units (orthographic).</summary>
        public double HeightField { get; set; }
    }

    /// <summary>
    /// Single source of truth for "can this issue be navigated to in Navisworks" (R12) and for the
    /// inverse of <see cref="NavisworksSpatialExtractor.BuildCameraPoseFromVectors"/>: canonical-meter
    /// <see cref="IssueCameraPose"/> / pins (from Web Portal or Revit) back to Navisworks document units.
    /// </summary>
    internal static class IssueViewpointNavigation
    {
        internal const double PinFramingDistanceMeters = 8.0;
        internal const double DefaultFieldOfViewDegrees = 45.0;
        internal const double MinFieldOfViewDegrees = 10.0;
        internal const double MaxFieldOfViewDegrees = 120.0;
        internal const double DefaultOrthographicHeightMeters = 5.0;

        internal static bool HasSavedViewpointReference(Issue issue) =>
            issue != null && !string.IsNullOrWhiteSpace(issue.ViewpointReference);

        internal static bool CanNavigateToIssueViewpoint(Issue issue)
        {
            if (issue == null)
            {
                return false;
            }

            return HasSavedViewpointReference(issue)
                || (issue.CameraPose != null && issue.CameraPose.IsValid())
                || HasFinitePinMeters(issue)
                || HasFiniteModelPin(issue);
        }

        /// <summary>
        /// Builds the fallback camera for an issue without a resolvable saved viewpoint:
        /// CameraPose first, then the canonical meter pin, then the raw model pin.
        /// </summary>
        internal static bool TryResolveFallbackCamera(Issue issue, double metersPerUnit, out NavisworksCameraTarget target)
        {
            target = null;
            if (issue == null || !IsValidScale(metersPerUnit))
            {
                return false;
            }

            if (issue.CameraPose != null && issue.CameraPose.IsValid()
                && TryBuildFromCameraPose(issue.CameraPose, metersPerUnit, out target))
            {
                return true;
            }

            if (HasFinitePinMeters(issue)
                && TryBuildFramingPinMeters(issue.PinMetersX.Value, issue.PinMetersY.Value, issue.PinMetersZ.Value, metersPerUnit, out target))
            {
                target.Source = IssueCameraFallbackSource.PinMeters;
                return true;
            }

            if (HasFiniteModelPin(issue)
                && TryBuildFramingPinMeters(
                    issue.PinX.Value * metersPerUnit,
                    issue.PinY.Value * metersPerUnit,
                    issue.PinZ.Value * metersPerUnit,
                    metersPerUnit,
                    out target))
            {
                target.Source = IssueCameraFallbackSource.ModelPin;
                return true;
            }

            target = null;
            return false;
        }

        /// <summary>Inverse of <see cref="NavisworksSpatialExtractor.BuildCameraPoseFromVectors"/>.</summary>
        internal static bool TryBuildFromCameraPose(IssueCameraPose pose, double metersPerUnit, out NavisworksCameraTarget target)
        {
            target = null;
            if (pose == null || !pose.IsValid() || !IsValidScale(metersPerUnit))
            {
                return false;
            }

            if (!TryBuildRotation(pose.DirX, pose.DirY, pose.DirZ, pose.UpX, pose.UpY, pose.UpZ, out var q))
            {
                return false;
            }

            double heightField;
            if (pose.IsPerspective)
            {
                var fov = IssueCameraPose.IsFinite(pose.FieldOfViewDegrees) && pose.FieldOfViewDegrees > 0
                    ? pose.FieldOfViewDegrees
                    : DefaultFieldOfViewDegrees;
                heightField = Clamp(fov, MinFieldOfViewDegrees, MaxFieldOfViewDegrees) * Math.PI / 180.0;
            }
            else
            {
                var viewHeightMeters = IssueCameraPose.IsFinite(pose.ViewToWorldScale) && pose.ViewToWorldScale > 0
                    ? pose.ViewToWorldScale
                    : DefaultOrthographicHeightMeters;
                heightField = viewHeightMeters / metersPerUnit;
            }

            target = new NavisworksCameraTarget
            {
                Source = IssueCameraFallbackSource.CameraPose,
                PosX = pose.PosX / metersPerUnit,
                PosY = pose.PosY / metersPerUnit,
                PosZ = pose.PosZ / metersPerUnit,
                RotX = q[0],
                RotY = q[1],
                RotZ = q[2],
                RotW = q[3],
                IsPerspective = pose.IsPerspective,
                HeightField = heightField
            };
            return IsFiniteTarget(target);
        }

        /// <summary>
        /// Frames a perspective camera on a canonical-meter pin from a fixed isometric offset
        /// (Z-up, looking down toward the pin from <see cref="PinFramingDistanceMeters"/> away).
        /// </summary>
        internal static bool TryBuildFramingPinMeters(
            double pinMetersX,
            double pinMetersY,
            double pinMetersZ,
            double metersPerUnit,
            out NavisworksCameraTarget target)
        {
            target = null;
            if (!IssueCameraPose.IsFinite(pinMetersX) || !IssueCameraPose.IsFinite(pinMetersY)
                || !IssueCameraPose.IsFinite(pinMetersZ) || !IsValidScale(metersPerUnit))
            {
                return false;
            }

            var dirLen = Math.Sqrt(1.0 + 1.0 + (0.75 * 0.75));
            var dirX = -1.0 / dirLen;
            var dirY = -1.0 / dirLen;
            var dirZ = -0.75 / dirLen;
            if (!TryBuildRotation(dirX, dirY, dirZ, 0.0, 0.0, 1.0, out var q))
            {
                return false;
            }

            target = new NavisworksCameraTarget
            {
                Source = IssueCameraFallbackSource.PinMeters,
                PosX = (pinMetersX - (dirX * PinFramingDistanceMeters)) / metersPerUnit,
                PosY = (pinMetersY - (dirY * PinFramingDistanceMeters)) / metersPerUnit,
                PosZ = (pinMetersZ - (dirZ * PinFramingDistanceMeters)) / metersPerUnit,
                RotX = q[0],
                RotY = q[1],
                RotZ = q[2],
                RotW = q[3],
                IsPerspective = true,
                HeightField = DefaultFieldOfViewDegrees * Math.PI / 180.0
            };
            return IsFiniteTarget(target);
        }

        /// <summary>
        /// Quaternion (x, y, z, w) of the rotation whose matrix columns are the given orthonormal axes.
        /// Shared with <c>BcfService.CreateRotation</c>.
        /// </summary>
        internal static double[] QuaternionFromBasis(
            double xAxisX, double xAxisY, double xAxisZ,
            double yAxisX, double yAxisY, double yAxisZ,
            double zAxisX, double zAxisY, double zAxisZ)
        {
            var m00 = xAxisX;
            var m01 = yAxisX;
            var m02 = zAxisX;
            var m10 = xAxisY;
            var m11 = yAxisY;
            var m12 = zAxisY;
            var m20 = xAxisZ;
            var m21 = yAxisZ;
            var m22 = zAxisZ;
            double x;
            double y;
            double z;
            double w;
            var trace = m00 + m11 + m22;
            if (trace > 0)
            {
                var s = Math.Sqrt(trace + 1.0) * 2.0;
                w = 0.25 * s;
                x = (m21 - m12) / s;
                y = (m02 - m20) / s;
                z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                var s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                w = (m21 - m12) / s;
                x = 0.25 * s;
                y = (m01 + m10) / s;
                z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                var s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                w = (m02 - m20) / s;
                x = (m01 + m10) / s;
                y = 0.25 * s;
                z = (m12 + m21) / s;
            }
            else
            {
                var s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                w = (m10 - m01) / s;
                x = (m02 + m20) / s;
                y = (m12 + m21) / s;
                z = 0.25 * s;
            }

            var length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
            return new[] { x / length, y / length, z / length, w / length };
        }

        private static bool TryBuildRotation(
            double dirX, double dirY, double dirZ,
            double upX, double upY, double upZ,
            out double[] quaternion)
        {
            quaternion = null;
            if (!TryNormalize(ref dirX, ref dirY, ref dirZ))
            {
                return false;
            }

            // right = dir x up; then re-orthogonalize up = right x dir (same convention as BCF import).
            var rightX = (dirY * upZ) - (dirZ * upY);
            var rightY = (dirZ * upX) - (dirX * upZ);
            var rightZ = (dirX * upY) - (dirY * upX);
            if (!TryNormalize(ref rightX, ref rightY, ref rightZ))
            {
                // Up parallel to direction: fall back to world Z, or world Y when looking straight up/down.
                var lookingVertical = Math.Abs(dirZ) >= 0.9;
                const double altUpX = 0.0;
                var altUpY = lookingVertical ? 1.0 : 0.0;
                var altUpZ = lookingVertical ? 0.0 : 1.0;
                rightX = (dirY * altUpZ) - (dirZ * altUpY);
                rightY = (dirZ * altUpX) - (dirX * altUpZ);
                rightZ = (dirX * altUpY) - (dirY * altUpX);
                if (!TryNormalize(ref rightX, ref rightY, ref rightZ))
                {
                    return false;
                }
            }

            var trueUpX = (rightY * dirZ) - (rightZ * dirY);
            var trueUpY = (rightZ * dirX) - (rightX * dirZ);
            var trueUpZ = (rightX * dirY) - (rightY * dirX);
            if (!TryNormalize(ref trueUpX, ref trueUpY, ref trueUpZ))
            {
                return false;
            }

            quaternion = QuaternionFromBasis(
                rightX, rightY, rightZ,
                trueUpX, trueUpY, trueUpZ,
                -dirX, -dirY, -dirZ);
            return IssueCameraPose.IsFinite(quaternion[0]) && IssueCameraPose.IsFinite(quaternion[1])
                && IssueCameraPose.IsFinite(quaternion[2]) && IssueCameraPose.IsFinite(quaternion[3]);
        }

        private static bool HasFinitePinMeters(Issue issue) =>
            issue.HasPinMeters
            && IssueCameraPose.IsFinite(issue.PinMetersX.Value)
            && IssueCameraPose.IsFinite(issue.PinMetersY.Value)
            && IssueCameraPose.IsFinite(issue.PinMetersZ.Value);

        private static bool HasFiniteModelPin(Issue issue) =>
            issue.PinX.HasValue && issue.PinY.HasValue && issue.PinZ.HasValue
            && IssueCameraPose.IsFinite(issue.PinX.Value)
            && IssueCameraPose.IsFinite(issue.PinY.Value)
            && IssueCameraPose.IsFinite(issue.PinZ.Value);

        private static bool IsValidScale(double metersPerUnit) =>
            IssueCameraPose.IsFinite(metersPerUnit) && metersPerUnit > 0;

        private static bool IsFiniteTarget(NavisworksCameraTarget t) =>
            IssueCameraPose.IsFinite(t.PosX) && IssueCameraPose.IsFinite(t.PosY) && IssueCameraPose.IsFinite(t.PosZ)
            && IssueCameraPose.IsFinite(t.HeightField) && t.HeightField > 0;

        private static bool TryNormalize(ref double x, ref double y, ref double z)
        {
            var lenSq = (x * x) + (y * y) + (z * z);
            if (!IssueCameraPose.IsFinite(lenSq) || lenSq < 1e-12)
            {
                return false;
            }

            var inv = 1.0 / Math.Sqrt(lenSq);
            x *= inv;
            y *= inv;
            z *= inv;
            return true;
        }

        private static double Clamp(double value, double min, double max) =>
            value < min ? min : (value > max ? max : value);
    }
}
