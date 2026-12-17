using System;
using System.Collections.Generic;
using System.IO;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Spatial
{
    public readonly struct SpatialPoint3D
    {
        public SpatialPoint3D(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        public bool IsFinite =>
            !double.IsNaN(X) && !double.IsInfinity(X) &&
            !double.IsNaN(Y) && !double.IsInfinity(Y) &&
            !double.IsNaN(Z) && !double.IsInfinity(Z);

        public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

        public SpatialPoint3D Add(SpatialPoint3D other)
            => new SpatialPoint3D(X + other.X, Y + other.Y, Z + other.Z);

        public SpatialPoint3D Subtract(SpatialPoint3D other)
            => new SpatialPoint3D(X - other.X, Y - other.Y, Z - other.Z);

        public SpatialPoint3D Scale(double factor)
            => new SpatialPoint3D(X * factor, Y * factor, Z * factor);

        public double Dot(SpatialPoint3D other)
            => (X * other.X) + (Y * other.Y) + (Z * other.Z);

        public SpatialPoint3D Cross(SpatialPoint3D other)
            => new SpatialPoint3D(
                (Y * other.Z) - (Z * other.Y),
                (Z * other.X) - (X * other.Z),
                (X * other.Y) - (Y * other.X));

        public bool TryNormalize(out SpatialPoint3D unit)
        {
            var len = Length;
            if (len < 1e-9 || double.IsNaN(len) || double.IsInfinity(len))
            {
                unit = default;
                return false;
            }

            unit = new SpatialPoint3D(X / len, Y / len, Z / len);
            return true;
        }
    }

    /// <summary>
    /// Host-agnostic 3D rigid/affine transform using column basis vectors (BasisX, BasisY, BasisZ) and Origin.
    /// Equivalent to Autodesk.Revit.DB.Transform without taking a RevitAPI dependency in pure unit tests.
    /// </summary>
    public readonly struct AffineTransform3D
    {
        public static readonly AffineTransform3D Identity = new AffineTransform3D(
            new SpatialPoint3D(0, 0, 0),
            new SpatialPoint3D(1, 0, 0),
            new SpatialPoint3D(0, 1, 0),
            new SpatialPoint3D(0, 0, 1));

        public AffineTransform3D(
            SpatialPoint3D origin,
            SpatialPoint3D basisX,
            SpatialPoint3D basisY,
            SpatialPoint3D basisZ)
        {
            Origin = origin;
            BasisX = basisX;
            BasisY = basisY;
            BasisZ = basisZ;
        }

        public SpatialPoint3D Origin { get; }
        public SpatialPoint3D BasisX { get; }
        public SpatialPoint3D BasisY { get; }
        public SpatialPoint3D BasisZ { get; }
    }

    public readonly struct SpatialBoundingBox3D
    {
        public SpatialBoundingBox3D(SpatialPoint3D min, SpatialPoint3D max)
        {
            Min = min;
            Max = max;
        }

        public SpatialPoint3D Min { get; }
        public SpatialPoint3D Max { get; }
    }

    public readonly struct OrthogonalCameraBasis
    {
        public OrthogonalCameraBasis(SpatialPoint3D eyeFeet, SpatialPoint3D forward, SpatialPoint3D up)
        {
            EyeFeet = eyeFeet;
            Forward = forward;
            Up = up;
        }

        public SpatialPoint3D EyeFeet { get; }
        public SpatialPoint3D Forward { get; }
        public SpatialPoint3D Up { get; }
    }

    public enum IssueParticipantRole
    {
        None = 0,
        Watcher = 1,
        Assignee = 2
    }

    public static class RevitCoordinateMath
    {
        public const double MetersPerFoot = 0.3048;
        public const double FeetPerMeter = 1.0 / MetersPerFoot;
        public const double MinimumBoxSpanFeet = 1.0;

        public static double MetersToFeet(double meters)
        {
            return meters * FeetPerMeter;
        }

        public static double FeetToMeters(double feet)
        {
            return feet * MetersPerFoot;
        }

        public static SpatialPoint3D MetersToFeet(double xMeters, double yMeters, double zMeters)
        {
            return new SpatialPoint3D(
                MetersToFeet(xMeters),
                MetersToFeet(yMeters),
                MetersToFeet(zMeters));
        }

        public static SpatialPoint3D TransformPoint3D(AffineTransform3D transform, SpatialPoint3D point)
        {
            return new SpatialPoint3D(
                transform.Origin.X + (transform.BasisX.X * point.X) + (transform.BasisY.X * point.Y) + (transform.BasisZ.X * point.Z),
                transform.Origin.Y + (transform.BasisX.Y * point.X) + (transform.BasisY.Y * point.Y) + (transform.BasisZ.Y * point.Z),
                transform.Origin.Z + (transform.BasisX.Z * point.X) + (transform.BasisY.Z * point.Y) + (transform.BasisZ.Z * point.Z));
        }

        public static SpatialPoint3D TransformVector3D(AffineTransform3D transform, SpatialPoint3D vector)
        {
            return new SpatialPoint3D(
                (transform.BasisX.X * vector.X) + (transform.BasisY.X * vector.Y) + (transform.BasisZ.X * vector.Z),
                (transform.BasisX.Y * vector.X) + (transform.BasisY.Y * vector.Y) + (transform.BasisZ.Y * vector.Z),
                (transform.BasisX.Z * vector.X) + (transform.BasisY.Z * vector.Y) + (transform.BasisZ.Z * vector.Z));
        }

        public static bool TryTransformMetersBoxToInternalFeetAabb(
            double minXMeters,
            double minYMeters,
            double minZMeters,
            double maxXMeters,
            double maxYMeters,
            double maxZMeters,
            AffineTransform3D sharedToInternalFeet,
            bool applyTransform,
            out SpatialBoundingBox3D internalFeetBox)
        {
            var loX = Math.Min(minXMeters, maxXMeters);
            var loY = Math.Min(minYMeters, maxYMeters);
            var loZ = Math.Min(minZMeters, maxZMeters);
            var hiX = Math.Max(minXMeters, maxXMeters);
            var hiY = Math.Max(minYMeters, maxYMeters);
            var hiZ = Math.Max(minZMeters, maxZMeters);

            var cornersMeters = new[]
            {
                new SpatialPoint3D(loX, loY, loZ),
                new SpatialPoint3D(loX, loY, hiZ),
                new SpatialPoint3D(loX, hiY, loZ),
                new SpatialPoint3D(loX, hiY, hiZ),
                new SpatialPoint3D(hiX, loY, loZ),
                new SpatialPoint3D(hiX, loY, hiZ),
                new SpatialPoint3D(hiX, hiY, loZ),
                new SpatialPoint3D(hiX, hiY, hiZ)
            };

            var minX = double.PositiveInfinity;
            var minY = double.PositiveInfinity;
            var minZ = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            var maxY = double.NegativeInfinity;
            var maxZ = double.NegativeInfinity;

            for (var i = 0; i < cornersMeters.Length; i++)
            {
                var corner = cornersMeters[i];
                if (!corner.IsFinite)
                {
                    internalFeetBox = default;
                    return false;
                }

                var feetCorner = MetersToFeet(corner.X, corner.Y, corner.Z);
                var mapped = applyTransform ? TransformPoint3D(sharedToInternalFeet, feetCorner) : feetCorner;
                if (!mapped.IsFinite)
                {
                    internalFeetBox = default;
                    return false;
                }

                if (mapped.X < minX) minX = mapped.X;
                if (mapped.Y < minY) minY = mapped.Y;
                if (mapped.Z < minZ) minZ = mapped.Z;
                if (mapped.X > maxX) maxX = mapped.X;
                if (mapped.Y > maxY) maxY = mapped.Y;
                if (mapped.Z > maxZ) maxZ = mapped.Z;
            }

            if ((maxX - minX) < MinimumBoxSpanFeet)
            {
                var mid = 0.5 * (minX + maxX);
                minX = mid - (0.5 * MinimumBoxSpanFeet);
                maxX = mid + (0.5 * MinimumBoxSpanFeet);
            }

            if ((maxY - minY) < MinimumBoxSpanFeet)
            {
                var mid = 0.5 * (minY + maxY);
                minY = mid - (0.5 * MinimumBoxSpanFeet);
                maxY = mid + (0.5 * MinimumBoxSpanFeet);
            }

            if ((maxZ - minZ) < MinimumBoxSpanFeet)
            {
                var mid = 0.5 * (minZ + maxZ);
                minZ = mid - (0.5 * MinimumBoxSpanFeet);
                maxZ = mid + (0.5 * MinimumBoxSpanFeet);
            }

            internalFeetBox = new SpatialBoundingBox3D(
                new SpatialPoint3D(minX, minY, minZ),
                new SpatialPoint3D(maxX, maxY, maxZ));
            return true;
        }

        public static bool TryComputeIssueTargetCenterMeters(
            Issue issue,
            out SpatialPoint3D centerMeters)
        {
            if (issue == null)
            {
                centerMeters = default;
                return false;
            }

            if (issue.PinMetersX.HasValue && issue.PinMetersY.HasValue && issue.PinMetersZ.HasValue)
            {
                var pin = new SpatialPoint3D(issue.PinMetersX.Value, issue.PinMetersY.Value, issue.PinMetersZ.Value);
                if (pin.IsFinite)
                {
                    centerMeters = pin;
                    return true;
                }
            }

            if (issue.CameraPose != null)
            {
                var pose = issue.CameraPose;
                if (pose.HasSectionBox)
                {
                    var mid = new SpatialPoint3D(
                        0.5 * (pose.SectionBoxMinX.Value + pose.SectionBoxMaxX.Value),
                        0.5 * (pose.SectionBoxMinY.Value + pose.SectionBoxMaxY.Value),
                        0.5 * (pose.SectionBoxMinZ.Value + pose.SectionBoxMaxZ.Value));
                    if (mid.IsFinite)
                    {
                        centerMeters = mid;
                        return true;
                    }
                }

                var pos = new SpatialPoint3D(pose.PosX, pose.PosY, pose.PosZ);
                if (pos.IsFinite)
                {
                    var fwd = new SpatialPoint3D(pose.DirX, pose.DirY, pose.DirZ);
                    if (fwd.TryNormalize(out var unitFwd))
                    {
                        centerMeters = pos.Add(unitFwd.Scale(3.0));
                        return true;
                    }

                    centerMeters = pos;
                    return true;
                }
            }

            centerMeters = default;
            return false;
        }

        public static bool TryOrthogonalizeCameraAxes(
            IssueCameraPose pose,
            AffineTransform3D sharedToInternalFeet,
            bool applyTransform,
            out OrthogonalCameraBasis basis)
        {
            if (pose == null || !pose.IsValid())
            {
                basis = default;
                return false;
            }

            var eyeMeters = new SpatialPoint3D(pose.PosX, pose.PosY, pose.PosZ);
            var forwardInput = new SpatialPoint3D(pose.DirX, pose.DirY, pose.DirZ);
            if (!eyeMeters.IsFinite || !forwardInput.IsFinite)
            {
                basis = default;
                return false;
            }

            var eyeFeet = MetersToFeet(eyeMeters.X, eyeMeters.Y, eyeMeters.Z);
            var mappedEye = applyTransform ? TransformPoint3D(sharedToInternalFeet, eyeFeet) : eyeFeet;
            var mappedForwardRaw = applyTransform ? TransformVector3D(sharedToInternalFeet, forwardInput) : forwardInput;
            if (!mappedForwardRaw.TryNormalize(out var forward))
            {
                basis = default;
                return false;
            }

            var upInput = new SpatialPoint3D(pose.UpX, pose.UpY, pose.UpZ);
            var upCandidate = upInput.IsFinite && upInput.Length > 1e-9
                ? (applyTransform ? TransformVector3D(sharedToInternalFeet, upInput) : upInput)
                : new SpatialPoint3D(0, 0, 1);

            // Gram-Schmidt orthogonalization against forward vector so Revit ViewOrientation3D always sees orthogonal unit vectors.
            var projected = upCandidate.Subtract(forward.Scale(upCandidate.Dot(forward)));
            if (!projected.TryNormalize(out var up))
            {
                var fallbackAxis = Math.Abs(forward.Z) < 0.9
                    ? new SpatialPoint3D(0, 0, 1)
                    : new SpatialPoint3D(0, 1, 0);
                var fallbackProjected = fallbackAxis.Subtract(forward.Scale(fallbackAxis.Dot(forward)));
                if (!fallbackProjected.TryNormalize(out up))
                {
                    basis = default;
                    return false;
                }
            }

            basis = new OrthogonalCameraBasis(mappedEye, forward, up);
            return true;
        }

        public static string NormalizeModelFileStem(string pathOrTitle)
        {
            if (string.IsNullOrWhiteSpace(pathOrTitle))
            {
                return string.Empty;
            }

            var trimmed = pathOrTitle.Trim().Trim('"');
            var lastSlash = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\'));
            var fileName = lastSlash >= 0 ? trimmed.Substring(lastSlash + 1) : trimmed;
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return string.Empty;
            }

            // Handle Navisworks composite/detached suffix e.g. "Model_Detached.rvt" vs "Model"
            var stem = Path.GetFileNameWithoutExtension(fileName);
            return string.IsNullOrWhiteSpace(stem)
                ? fileName.ToLowerInvariant()
                : stem.Trim().ToLowerInvariant();
        }

        public static bool MatchesModelFileName(string referenceModelName, string candidateModelName)
        {
            var left = NormalizeModelFileStem(referenceModelName);
            var right = NormalizeModelFileStem(candidateModelName);
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }

            if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Support versioned or detached file names such as "PROJ_MEP_v2" matching "PROJ_MEP"
            return right.StartsWith(left + "_", StringComparison.OrdinalIgnoreCase)
                || right.StartsWith(left + "-", StringComparison.OrdinalIgnoreCase)
                || left.StartsWith(right + "_", StringComparison.OrdinalIgnoreCase)
                || left.StartsWith(right + "-", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAssigneeMatchForUser(string assigneeField, string userName, string userEmail = null)
        {
            if (string.IsNullOrWhiteSpace(assigneeField))
            {
                return false;
            }

            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddUserToken(candidates, userName);
            AddUserToken(candidates, userEmail);
            if (!string.IsNullOrWhiteSpace(userEmail))
            {
                var atIndex = userEmail.IndexOf('@');
                if (atIndex > 0)
                {
                    AddUserToken(candidates, userEmail.Substring(0, atIndex));
                }
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            var tokens = assigneeField.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in tokens)
            {
                var token = raw.Trim();
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                if (candidates.Contains(token))
                {
                    return true;
                }

                var tokenAt = token.IndexOf('@');
                if (tokenAt > 0 && candidates.Contains(token.Substring(0, tokenAt).Trim()))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddUserToken(HashSet<string> set, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            set.Add(raw.Trim());
        }

        public static IssueParticipantRole GetUserIssueRole(Issue issue, params string[] userIdentityTokens)
        {
            return GetUserIssueRole(issue, null, false, userIdentityTokens);
        }

        public static IssueParticipantRole GetUserIssueRole(
            Issue issue,
            IList<TeamMemberEntry> teamMembers,
            bool isUserAdmin,
            params string[] userIdentityTokens)
        {
            if (issue == null || userIdentityTokens == null || userIdentityTokens.Length == 0)
            {
                return IssueParticipantRole.None;
            }

            var cleanTokens = new List<string>();
            foreach (var tok in userIdentityTokens)
            {
                if (!string.IsNullOrWhiteSpace(tok))
                {
                    cleanTokens.Add(tok.Trim());
                }
            }

            if (cleanTokens.Count == 0)
            {
                return IssueParticipantRole.None;
            }

            if (MatchesAnyToken(issue.Assignee, cleanTokens))
            {
                return IssueParticipantRole.Assignee;
            }

            if (issue.Watchers != null)
            {
                foreach (var watcher in issue.Watchers)
                {
                    if (WatcherDisciplineResolver.MatchesWatcherToken(watcher, cleanTokens, teamMembers, isUserAdmin))
                    {
                        return IssueParticipantRole.Watcher;
                    }
                }
            }

            return IssueParticipantRole.None;
        }

        public static bool CanChangeStatusInRevit(IssueParticipantRole role, bool isTeamAdmin = false, bool isOwnDraft = false)
        {
            return isTeamAdmin || role == IssueParticipantRole.Assignee || isOwnDraft;
        }

        public static bool CanAttachMediaInRevit(IssueParticipantRole role, bool isTeamAdmin = false)
        {
            return isTeamAdmin || role == IssueParticipantRole.Assignee || role == IssueParticipantRole.Watcher;
        }

        public static bool CanContributeToIssue(
            bool isTeamAdmin,
            Issue issue,
            IList<TeamMemberEntry> teamMembers,
            params string[] userIdentityTokens)
        {
            if (issue == null)
            {
                return false;
            }

            if (isTeamAdmin || IsIssueDraftCreator(issue, userIdentityTokens))
            {
                return true;
            }

            return CanAttachMediaInRevit(
                GetUserIssueRole(issue, teamMembers, isTeamAdmin, userIdentityTokens),
                isTeamAdmin);
        }

        public static bool IsIssueDraftCreator(Issue issue, params string[] userIdentityTokens)
        {
            if (issue == null || issue.IsPublished)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(issue.CreatedBy))
            {
                return true;
            }

            var cleanTokens = CleanIdentityTokens(userIdentityTokens);
            return cleanTokens.Count > 0 && MatchesAnyToken(issue.CreatedBy, cleanTokens);
        }

        public static bool CanChangeStatusInNavisworks(
            bool isTeamAdmin,
            Issue issue,
            params string[] userIdentityTokens)
        {
            return CanChangeStatusInNavisworks(isTeamAdmin, issue, null, userIdentityTokens);
        }

        public static bool CanChangeStatusInNavisworks(
            bool isTeamAdmin,
            Issue issue,
            IList<TeamMemberEntry> teamMembers,
            params string[] userIdentityTokens)
        {
            if (issue == null)
            {
                return false;
            }

            if (isTeamAdmin || IsIssueDraftCreator(issue, userIdentityTokens))
            {
                return true;
            }

            return GetUserIssueRole(issue, teamMembers, isTeamAdmin, userIdentityTokens) == IssueParticipantRole.Assignee;
        }

        public static bool CanEditIssueMetadata(
            bool isTeamAdmin,
            Issue issue,
            params string[] userIdentityTokens)
        {
            return CanEditIssueMetadata(isTeamAdmin, issue, null, userIdentityTokens);
        }

        public static bool CanEditIssueMetadata(
            bool isTeamAdmin,
            Issue issue,
            IList<TeamMemberEntry> teamMembers,
            params string[] userIdentityTokens)
        {
            if (issue == null)
            {
                return false;
            }

            if (isTeamAdmin || IsIssueDraftCreator(issue, userIdentityTokens))
            {
                return true;
            }

            return GetUserIssueRole(issue, teamMembers, isTeamAdmin, userIdentityTokens) == IssueParticipantRole.Assignee;
        }

        public static bool CanChangeIssueVisibility(
            bool isTeamAdmin,
            Issue issue,
            bool targetPublished,
            params string[] userIdentityTokens)
        {
            if (issue == null)
            {
                return false;
            }

            if (issue.IsPublished == targetPublished)
            {
                return true;
            }

            if (isTeamAdmin)
            {
                return true;
            }

            // Non-admins may only publish their own unpublished Drafts; they cannot unpublish team issues.
            return !issue.IsPublished && targetPublished && IsIssueDraftCreator(issue, userIdentityTokens);
        }

        public static bool CanDeleteIssueInNavisworks(
            bool isTeamAdmin,
            Issue issue,
            params string[] userIdentityTokens)
        {
            if (issue == null)
            {
                return false;
            }

            return isTeamAdmin || IsIssueDraftCreator(issue, userIdentityTokens);
        }

        private static List<string> CleanIdentityTokens(string[] userIdentityTokens)
        {
            var cleanTokens = new List<string>();
            if (userIdentityTokens != null)
            {
                foreach (var tok in userIdentityTokens)
                {
                    if (!string.IsNullOrWhiteSpace(tok))
                    {
                        cleanTokens.Add(tok.Trim());
                    }
                }
            }

            return cleanTokens;
        }

        internal static bool MatchesAnyToken(string field, IList<string> tokens)
        {
            if (string.IsNullOrWhiteSpace(field))
            {
                return false;
            }

            foreach (var tok in tokens)
            {
                var isEmail = tok.IndexOf('@') >= 0;
                if (IsAssigneeMatchForUser(field, isEmail ? null : tok, isEmail ? tok : null))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool TryComputeIssuePinInternalFeet(
            Issue issue,
            AffineTransform3D sharedToInternalFeet,
            bool applyTransform,
            out SpatialPoint3D positionFeet)
        {
            if (!TryComputeIssueTargetCenterMeters(issue, out var centerMeters))
            {
                positionFeet = default;
                return false;
            }

            var feet = MetersToFeet(centerMeters.X, centerMeters.Y, centerMeters.Z);
            var mapped = applyTransform ? TransformPoint3D(sharedToInternalFeet, feet) : feet;
            if (!mapped.IsFinite)
            {
                positionFeet = default;
                return false;
            }

            positionFeet = mapped;
            return true;
        }

        public static CoordinateSystemMode SelectCoordinateModeForModelExtents(
            Issue issue,
            CoordinateSystemMode preferredMode,
            AffineTransform3D sharedToInternalFeet,
            SpatialBoundingBox3D? modelExtentsInternalFeet,
            out bool usedOppositeFallback,
            double marginFeet = 100.0)
        {
            usedOppositeFallback = false;
            if (issue == null
                || !modelExtentsInternalFeet.HasValue
                || !TryComputeIssueTargetCenterMeters(issue, out var centerMeters))
            {
                return preferredMode;
            }

            var ext = modelExtentsInternalFeet.Value;
            var rawFeet = MetersToFeet(centerMeters.X, centerMeters.Y, centerMeters.Z);
            var preferredFeet = preferredMode == CoordinateSystemMode.Shared
                ? TransformPoint3D(sharedToInternalFeet, rawFeet)
                : rawFeet;

            if (IsPointNearExtents(preferredFeet, ext, marginFeet))
            {
                return preferredMode;
            }

            var oppositeMode = preferredMode == CoordinateSystemMode.Shared
                ? CoordinateSystemMode.ProjectInternal
                : CoordinateSystemMode.Shared;
            var oppositeFeet = oppositeMode == CoordinateSystemMode.Shared
                ? TransformPoint3D(sharedToInternalFeet, rawFeet)
                : rawFeet;

            if (IsPointNearExtents(oppositeFeet, ext, marginFeet))
            {
                usedOppositeFallback = true;
                return oppositeMode;
            }

            return preferredMode;
        }

        private static bool IsPointNearExtents(
            SpatialPoint3D pointFeet,
            SpatialBoundingBox3D extentsFeet,
            double marginFeet)
        {
            if (!pointFeet.IsFinite || !extentsFeet.Min.IsFinite || !extentsFeet.Max.IsFinite)
            {
                return false;
            }

            var xyPad = Math.Max(10.0, marginFeet);
            var zPad = xyPad * 1.5;
            return pointFeet.X >= extentsFeet.Min.X - xyPad
                && pointFeet.X <= extentsFeet.Max.X + xyPad
                && pointFeet.Y >= extentsFeet.Min.Y - xyPad
                && pointFeet.Y <= extentsFeet.Max.Y + xyPad
                && pointFeet.Z >= extentsFeet.Min.Z - zPad
                && pointFeet.Z <= extentsFeet.Max.Z + zPad;
        }

        public static Guid? FindNearestPushpin(
            IReadOnlyList<PushpinMarker3D> pins,
            SpatialPoint3D pickedPointFeet,
            double maxSnapDistanceFeet = 25.0)
        {
            if (pins == null || pins.Count == 0 || !pickedPointFeet.IsFinite)
            {
                return null;
            }

            Guid? bestId = null;
            var bestDistSq = maxSnapDistanceFeet * maxSnapDistanceFeet;

            foreach (var pin in pins)
            {
                if (pin.IssueId == Guid.Empty || !pin.PositionFeet.IsFinite)
                {
                    continue;
                }

                var dx = pickedPointFeet.X - pin.PositionFeet.X;
                var dy = pickedPointFeet.Y - pin.PositionFeet.Y;
                var clampedZ = Math.Max(pin.PositionFeet.Z, Math.Min(pin.PositionFeet.Z + 0.85, pickedPointFeet.Z));
                var dz = pickedPointFeet.Z - clampedZ;

                var minDistSq = (dx * dx) + (dy * dy) + (dz * dz);
                if (minDistSq <= bestDistSq)
                {
                    bestDistSq = minDistSq;
                    bestId = pin.IssueId;
                }
            }

            return bestId;
        }

        public static IReadOnlyList<ElementLookupStrategy> GetElementLookupOrder(
            IssueElementRef itemRef,
            bool allowElementIdFallback = true)
        {
            if (itemRef == null)
            {
                return Array.Empty<ElementLookupStrategy>();
            }

            var order = new List<ElementLookupStrategy>(2);
            if (!string.IsNullOrWhiteSpace(itemRef.RevitUniqueId))
            {
                order.Add(ElementLookupStrategy.UniqueId);
            }

            if (allowElementIdFallback && itemRef.RevitElementId.HasValue && itemRef.RevitElementId.Value > 0)
            {
                order.Add(ElementLookupStrategy.ElementId);
            }

            return order;
        }
    }

    public enum ElementLookupStrategy
    {
        UniqueId = 0,
        ElementId = 1
    }

    public readonly struct PushpinMarker3D
    {
        public PushpinMarker3D(
            Guid issueId,
            string displayId,
            IssueStatus status,
            IssuePriority priority,
            SpatialPoint3D positionFeet,
            bool isSelected)
        {
            IssueId = issueId;
            DisplayId = displayId ?? string.Empty;
            Status = status;
            Priority = priority;
            PositionFeet = positionFeet;
            IsSelected = isSelected;
        }

        public Guid IssueId { get; }
        public string DisplayId { get; }
        public IssueStatus Status { get; }
        public IssuePriority Priority { get; }
        public SpatialPoint3D PositionFeet { get; }
        public bool IsSelected { get; }
    }
}
