using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Pushpins
{
    /// <summary>
    /// Renders customizable 3D issue pushpins in Revit 3D views matching Navisworks 100%
    /// (4 shapes: Lollipop, Teardrop, Hexagon, Pill; Sizes S/M/L; centered #number / IS-xx labels;
    /// Crosshair reticle (+); Camera-Facing Billboard or World-Z upright; custom Status colors)
    /// using unlit VertexPositionColored geometry visible across Shaded, Consistent Colors,
    /// Textures, Hidden Line, and Wireframe styles.
    /// </summary>
    internal sealed class RevitPushpinContextServer : IDirectContext3DServer
    {
        public static readonly Guid ServerGuid = new Guid("9E61C24F-58A4-4E19-83B7-42F10D6C8A53");

        private const double PixelsToFeet = 0.0195;
        private const double LayerStepFeet = 0.0024;
        private const int CircleSegments = 44;
        private const int ReticleSegments = 28;

        private readonly object _gate = new object();
        private List<PushpinMarker3D> _markers = new List<PushpinMarker3D>();
        private SpatialBoundingBox3D? _modelExtentsFeet;
        private volatile bool _isEnabled = true;

        private readonly struct RgbColor : IEquatable<RgbColor>
        {
            public readonly byte R;
            public readonly byte G;
            public readonly byte B;

            public RgbColor(byte r, byte g, byte b)
            {
                R = r;
                G = g;
                B = b;
            }

            public bool Equals(RgbColor other) => R == other.R && G == other.G && B == other.B;
            public override bool Equals(object obj) => obj is RgbColor other && Equals(other);
            public override int GetHashCode() => (R << 16) | (G << 8) | B;
        }

        private readonly struct ColoredVertex3D
        {
            public readonly XYZ Position;
            public readonly RgbColor Color;

            public ColoredVertex3D(XYZ position, RgbColor color)
            {
                Position = position;
                Color = color;
            }
        }

        private sealed class BatchGeometryBuilder
        {
            public readonly List<ColoredVertex3D> Vertices = new List<ColoredVertex3D>(4096);
            public readonly List<int> TriIndices = new List<int>(8192);
            public readonly List<ColoredVertex3D> LineVertices = new List<ColoredVertex3D>(1024);
            public readonly List<int> LineIndices = new List<int>(2048);

            public void Clear()
            {
                Vertices.Clear();
                TriIndices.Clear();
                LineVertices.Clear();
                LineIndices.Clear();
            }

            public void AddDoubleSidedTriangle(XYZ a, XYZ b, XYZ c, RgbColor color)
            {
                int baseIdx = Vertices.Count;
                Vertices.Add(new ColoredVertex3D(a, color));
                Vertices.Add(new ColoredVertex3D(b, color));
                Vertices.Add(new ColoredVertex3D(c, color));

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 1);
                TriIndices.Add(baseIdx + 2);

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 2);
                TriIndices.Add(baseIdx + 1);
            }

            public void AddDoubleSidedQuad(XYZ a, XYZ b, XYZ c, XYZ d, RgbColor color)
            {
                int baseIdx = Vertices.Count;
                Vertices.Add(new ColoredVertex3D(a, color));
                Vertices.Add(new ColoredVertex3D(b, color));
                Vertices.Add(new ColoredVertex3D(c, color));
                Vertices.Add(new ColoredVertex3D(d, color));

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 1);
                TriIndices.Add(baseIdx + 2);

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 2);
                TriIndices.Add(baseIdx + 3);

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 2);
                TriIndices.Add(baseIdx + 1);

                TriIndices.Add(baseIdx);
                TriIndices.Add(baseIdx + 3);
                TriIndices.Add(baseIdx + 2);
            }

            public void AddLine(XYZ a, XYZ b, RgbColor color)
            {
                int baseIdx = LineVertices.Count;
                LineVertices.Add(new ColoredVertex3D(a, color));
                LineVertices.Add(new ColoredVertex3D(b, color));
                LineIndices.Add(baseIdx);
                LineIndices.Add(baseIdx + 1);
            }
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set => _isEnabled = value;
        }

        public void SetMarkers(IReadOnlyList<PushpinMarker3D> markers)
        {
            lock (_gate)
            {
                _markers = markers != null
                    ? new List<PushpinMarker3D>(markers)
                    : new List<PushpinMarker3D>();
            }
        }

        public void SetModelExtents(SpatialBoundingBox3D? extentsFeet)
        {
            lock (_gate)
            {
                _modelExtentsFeet = extentsFeet;
            }
        }

        public IReadOnlyList<PushpinMarker3D> GetMarkersSnapshot()
        {
            lock (_gate)
            {
                return _markers.ToArray();
            }
        }

        public int GetMarkerCount()
        {
            lock (_gate)
            {
                return _markers.Count;
            }
        }

        public void Register()
        {
            try
            {
                var service = ExternalServiceRegistry.GetService(
                    ExternalServices.BuiltInExternalServices.DirectContext3DService) as MultiServerService;
                if (service == null)
                {
                    return;
                }

                if (!service.IsRegisteredServerId(ServerGuid))
                {
                    service.AddServer(this);
                }

                var activeIds = new List<Guid>(service.GetActiveServerIds());
                if (!activeIds.Contains(ServerGuid))
                {
                    activeIds.Add(ServerGuid);
                    service.SetActiveServers(activeIds);
                }
            }
            catch
            {
            }
        }

        public void Unregister()
        {
            try
            {
                var service = ExternalServiceRegistry.GetService(
                    ExternalServices.BuiltInExternalServices.DirectContext3DService) as MultiServerService;
                if (service == null || !service.IsRegisteredServerId(ServerGuid))
                {
                    return;
                }

                var activeIds = new List<Guid>(service.GetActiveServerIds());
                if (activeIds.Remove(ServerGuid))
                {
                    service.SetActiveServers(activeIds);
                }

                service.RemoveServer(ServerGuid);
            }
            catch
            {
            }
        }

        public Guid GetServerId() => ServerGuid;
        public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
        public string GetName() => "BIM Issue Manager 3D Pushpins";
        public string GetVendorId() => "BIMM";
        public string GetDescription() => "Renders customizable 3D issue pushpins in Revit 3D views synchronized with Navisworks.";
        public string GetApplicationId() => "BIMIssueManager.Revit";
        public string GetSourceId() => string.Empty;
        public bool UsesHandles() => false;
        public bool UseInTransparentPass(View dBView) => false;

        public bool CanExecute(View dBView)
        {
            return _isEnabled
                && dBView is View3D view3D
                && !view3D.IsTemplate
                && GetMarkerCount() > 0;
        }

        public Outline GetBoundingBox(View dBView)
        {
            IReadOnlyList<PushpinMarker3D> snapshot;
            lock (_gate)
            {
                if (_markers.Count == 0)
                {
                    return new Outline(new XYZ(-1, -1, -1), new XYZ(1, 1, 1));
                }

                snapshot = _markers.ToArray();
            }

            double padFeet = 2.0;
            if (TryGetWorldSectionBoxBounds(dBView, out var sbWorld))
            {
                var minX = double.PositiveInfinity;
                var minY = double.PositiveInfinity;
                var minZ = double.PositiveInfinity;
                var maxX = double.NegativeInfinity;
                var maxY = double.NegativeInfinity;
                var maxZ = double.NegativeInfinity;
                var anyInSection = false;

                foreach (var m in snapshot)
                {
                    var p = m.PositionFeet;
                    if (!IsInsideBounds(p, sbWorld, 3.0))
                    {
                        continue;
                    }

                    anyInSection = true;
                    if (p.X < minX) minX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Z < minZ) minZ = p.Z;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y > maxY) maxY = p.Y;
                    if (p.Z + 1.5 > maxZ) maxZ = p.Z + 1.5;
                }

                if (!anyInSection)
                {
                    return sbWorld;
                }

                return new Outline(
                    new XYZ(minX - padFeet, minY - padFeet, minZ - padFeet),
                    new XYZ(maxX + padFeet, maxY + padFeet, maxZ + padFeet));
            }

            var allMinX = double.PositiveInfinity;
            var allMinY = double.PositiveInfinity;
            var allMinZ = double.PositiveInfinity;
            var allMaxX = double.NegativeInfinity;
            var allMaxY = double.NegativeInfinity;
            var allMaxZ = double.NegativeInfinity;

            foreach (var m in snapshot)
            {
                var p = m.PositionFeet;
                if (p.X < allMinX) allMinX = p.X;
                if (p.Y < allMinY) allMinY = p.Y;
                if (p.Z < allMinZ) allMinZ = p.Z;
                if (p.X > allMaxX) allMaxX = p.X;
                if (p.Y > allMaxY) allMaxY = p.Y;
                if (p.Z + 1.5 > allMaxZ) allMaxZ = p.Z + 1.5;
            }

            SpatialBoundingBox3D? modelExtents;
            lock (_gate)
            {
                modelExtents = _modelExtentsFeet;
            }

            if (modelExtents.HasValue && modelExtents.Value.Min.IsFinite && modelExtents.Value.Max.IsFinite)
            {
                var ext = modelExtents.Value;
                allMinX = Math.Min(allMinX, ext.Min.X);
                allMinY = Math.Min(allMinY, ext.Min.Y);
                allMinZ = Math.Min(allMinZ, ext.Min.Z);
                allMaxX = Math.Max(allMaxX, ext.Max.X);
                allMaxY = Math.Max(allMaxY, ext.Max.Y);
                allMaxZ = Math.Max(allMaxZ, ext.Max.Z);
            }

            return new Outline(
                new XYZ(allMinX - 10.0, allMinY - 10.0, allMinZ - 10.0),
                new XYZ(allMaxX + 10.0, allMaxY + 10.0, allMaxZ + 10.0));
        }

        private static bool TryGetWorldSectionBoxBounds(View dBView, out Outline worldBox)
        {
            worldBox = null;
            if (!(dBView is View3D v3d) || !v3d.IsSectionBoxActive)
            {
                return false;
            }

            try
            {
                var sb = v3d.GetSectionBox();
                if (sb == null)
                {
                    return false;
                }

                var t = sb.Transform ?? Transform.Identity;
                var min = sb.Min;
                var max = sb.Max;
                var corners = new[]
                {
                    new XYZ(min.X, min.Y, min.Z),
                    new XYZ(min.X, min.Y, max.Z),
                    new XYZ(min.X, max.Y, min.Z),
                    new XYZ(min.X, max.Y, max.Z),
                    new XYZ(max.X, min.Y, min.Z),
                    new XYZ(max.X, min.Y, max.Z),
                    new XYZ(max.X, max.Y, min.Z),
                    new XYZ(max.X, max.Y, max.Z)
                };

                var wMinX = double.PositiveInfinity;
                var wMinY = double.PositiveInfinity;
                var wMinZ = double.PositiveInfinity;
                var wMaxX = double.NegativeInfinity;
                var wMaxY = double.NegativeInfinity;
                var wMaxZ = double.NegativeInfinity;
                foreach (var c in corners)
                {
                    var w = t.OfPoint(c);
                    if (w.X < wMinX) wMinX = w.X;
                    if (w.Y < wMinY) wMinY = w.Y;
                    if (w.Z < wMinZ) wMinZ = w.Z;
                    if (w.X > wMaxX) wMaxX = w.X;
                    if (w.Y > wMaxY) wMaxY = w.Y;
                    if (w.Z > wMaxZ) wMaxZ = w.Z;
                }

                worldBox = new Outline(new XYZ(wMinX, wMinY, wMinZ), new XYZ(wMaxX, wMaxY, wMaxZ));
                return true;
            }
            catch
            {
                worldBox = null;
                return false;
            }
        }

        private static bool IsInsideBounds(SpatialPoint3D p, Outline bounds, double marginFeet)
        {
            if (bounds == null || !p.IsFinite)
            {
                return false;
            }

            var min = bounds.MinimumPoint;
            var max = bounds.MaximumPoint;
            return p.X >= min.X - marginFeet && p.X <= max.X + marginFeet
                && p.Y >= min.Y - marginFeet && p.Y <= max.Y + marginFeet
                && p.Z >= min.Z - marginFeet && p.Z <= max.Z + marginFeet;
        }

        public void RenderScene(View dBView, DisplayStyle displayStyle)
        {
            if (!_isEnabled || dBView == null)
            {
                return;
            }

            try
            {
                if (DrawContext.IsTransparentPass())
                {
                    return;
                }
            }
            catch
            {
            }

            var markers = GetMarkersSnapshot();
            if (markers.Count == 0)
            {
                return;
            }

            AppSettings settings = Loc.GetCurrentSettings() ?? new AppSettings();

            if (TryGetWorldSectionBoxBounds(dBView, out var activeSectionWorld))
            {
                var filtered = new List<PushpinMarker3D>(markers.Count);
                for (var i = 0; i < markers.Count; i++)
                {
                    if (IsInsideBounds(markers[i].PositionFeet, activeSectionWorld, 2.0))
                    {
                        filtered.Add(markers[i]);
                    }
                }

                if (filtered.Count == 0)
                {
                    return;
                }

                markers = filtered;
            }

            // Optional perspective camera distance culling when configured in Settings
            XYZ perspectiveEye = null;
            bool isPerspective = false;
            if (dBView is View3D v3d && v3d.IsPerspective)
            {
                try
                {
                    isPerspective = true;
                    perspectiveEye = v3d.GetOrientation()?.EyePosition;
                }
                catch
                {
                    perspectiveEye = null;
                }
            }

            if (isPerspective && perspectiveEye != null && settings.DefaultPushpinDistanceMeters.HasValue)
            {
                double maxDistFeet = settings.DefaultPushpinDistanceMeters.Value / 0.3048;
                double maxDistSq = maxDistFeet * maxDistFeet;
                var nearList = new List<PushpinMarker3D>(markers.Count);
                for (int i = 0; i < markers.Count; i++)
                {
                    var p = markers[i].PositionFeet;
                    double dx = p.X - perspectiveEye.X;
                    double dy = p.Y - perspectiveEye.Y;
                    double dz = p.Z - perspectiveEye.Z;
                    if (((dx * dx) + (dy * dy) + (dz * dz)) <= maxDistSq)
                    {
                        nearList.Add(markers[i]);
                    }
                }

                if (nearList.Count == 0)
                {
                    return;
                }

                markers = nearList;
            }

            XYZ camRight = SafeNormalize(SafeGetDirection(() => dBView.RightDirection), XYZ.BasisX);
            XYZ camUp = SafeNormalize(SafeGetDirection(() => dBView.UpDirection), XYZ.BasisZ);
            XYZ camTowardsViewer = SafeNormalize(
                SafeGetDirection(() => dBView.ViewDirection),
                SafeNormalize(camRight.CrossProduct(camUp), new XYZ(0, -1, 0)));

            BoundingBoxXYZ activeSectionBox = null;
            Transform invSectionTransform = Transform.Identity;
            if (dBView is View3D v3dSb && v3dSb.IsSectionBoxActive)
            {
                try
                {
                    activeSectionBox = v3dSb.GetSectionBox();
                    if (activeSectionBox?.Transform != null && !activeSectionBox.Transform.IsIdentity)
                    {
                        invSectionTransform = activeSectionBox.Transform.Inverse;
                    }
                }
                catch
                {
                    activeSectionBox = null;
                }
            }

            SpatialBoundingBox3D? modelExtentsSnapshot;
            lock (_gate)
            {
                modelExtentsSnapshot = _modelExtentsFeet;
            }

            double maxAnchorDepth = double.NegativeInfinity;
            for (int i = 0; i < markers.Count; i++)
            {
                var p = markers[i].PositionFeet;
                if (!p.IsFinite) continue;
                double d = (p.X * camTowardsViewer.X) + (p.Y * camTowardsViewer.Y) + (p.Z * camTowardsViewer.Z);
                if (d > maxAnchorDepth) maxAnchorDepth = d;
            }

            const int maxMarkersTotal = 1500;
            int totalCount = Math.Min(markers.Count, maxMarkersTotal);
            bool isWireframe = displayStyle == DisplayStyle.Wireframe;

            // Keep vertex count per FlushBuffer well below Int16.MaxValue (32,767).
            const int maxPinsPerBatch = 12;
            var batch = new BatchGeometryBuilder();

            using (var fmt = new VertexFormat(VertexFormatBits.PositionColored))
            using (var eff = new EffectInstance(VertexFormatBits.PositionColored))
            {
                for (int batchStart = 0; batchStart < totalCount; batchStart += maxPinsPerBatch)
                {
                    int batchEnd = Math.Min(totalCount, batchStart + maxPinsPerBatch);
                    batch.Clear();

                    for (int i = batchStart; i < batchEnd; i++)
                    {
                        var marker = markers[i];
                        double anchorDepth = (marker.PositionFeet.X * camTowardsViewer.X)
                            + (marker.PositionFeet.Y * camTowardsViewer.Y)
                            + (marker.PositionFeet.Z * camTowardsViewer.Z);
                        double depthBackoff = double.IsInfinity(maxAnchorDepth)
                            ? 0.0
                            : Math.Min(0.35, Math.Max(0.0, maxAnchorDepth - anchorDepth) * 0.002);

                        AppendPinGeometry(
                            batch,
                            marker,
                            settings,
                            camRight,
                            camUp,
                            camTowardsViewer,
                            isPerspective ? perspectiveEye : null,
                            isWireframe,
                            activeSectionBox,
                            invSectionTransform,
                            modelExtentsSnapshot,
                            depthBackoff);

                        if (batch.Vertices.Count > 24000)
                        {
                            FlushBatch(batch, fmt, eff, isWireframe);
                            batch.Clear();
                        }
                    }

                    FlushBatch(batch, fmt, eff, isWireframe);
                }
            }
        }

        private static void AppendPinGeometry(
            BatchGeometryBuilder batch,
            PushpinMarker3D marker,
            AppSettings settings,
            XYZ camRight,
            XYZ camUp,
            XYZ camTowardsViewer,
            XYZ perspectiveEye,
            bool emitWireframe,
            BoundingBoxXYZ activeSectionBox,
            Transform invSectionTransform,
            SpatialBoundingBox3D? modelExtentsSnapshot,
            double depthBackoffFeet)
        {
            SpatialPoint3D rawAnchor = marker.PositionFeet;
            if (!rawAnchor.IsFinite)
            {
                return;
            }

            XYZ right;
            XYZ up;
            XYZ front;

            XYZ rayToEye = camTowardsViewer;
            double distToEye = 0.0;
            if (perspectiveEye != null)
            {
                var toEye = new XYZ(
                    perspectiveEye.X - rawAnchor.X,
                    perspectiveEye.Y - rawAnchor.Y,
                    perspectiveEye.Z - rawAnchor.Z);
                distToEye = toEye.GetLength();
                rayToEye = SafeNormalize(toEye, camTowardsViewer);
            }

            if (settings.PinBillboardFaceCamera)
            {
                right = camRight;
                up = camUp;
                front = rayToEye;
            }
            else
            {
                // World-Z upright sign plane (tilts naturally in 3D orbit while keeping text readable from front & back)
                up = XYZ.BasisZ;
                bool facingPositiveY = rayToEye.DotProduct(XYZ.BasisY) >= 0.0;
                right = facingPositiveY ? new XYZ(-1, 0, 0) : XYZ.BasisX;
                front = facingPositiveY ? XYZ.BasisY : new XYZ(0, -1, 0);
            }

            double baseScale = settings.GetPinScaleMultiplier() * (marker.IsSelected ? 1.15 : 1.0);
            PushpinShapeStyle shape = settings.PinShapeStyle;
            long issueNum = AppSettings.ParseIssueNumberFromDisplayId(marker.DisplayId);
            string badgeLabel = AppSettings.FormatPinBadgeLabel(issueNum, settings.PinLabelFormat);
            double headCenterY = PushpinVectorGeometry.GetHeadCenterOffsetPixels(shape, baseScale);
            double headRadius = 11.6 * baseScale;
            double bezelPadding = 2.1 * baseScale;
            double outerPad = marker.IsSelected ? (4.8 * baseScale) : bezelPadding;
            double pillExtra = PushpinVectorGeometry.GetPillExtraHalfWidthPixels(badgeLabel, baseScale);

            double pullFeet = ComputeDepthPullFeet(
                rawAnchor,
                rayToEye,
                right,
                up,
                headCenterY,
                headRadius + outerPad,
                pillExtra,
                baseScale,
                activeSectionBox,
                invSectionTransform,
                modelExtentsSnapshot,
                depthBackoffFeet,
                marker.IsSelected);

            double s = baseScale;
            double layerStep = LayerStepFeet;
            if (perspectiveEye != null && distToEye > 1e-6)
            {
                pullFeet = Math.Min(pullFeet, Math.Max(0.0, distToEye - 1.5));
                double perspScale = PushpinVectorGeometry.ComputePerspectiveCompensationScale(distToEye, pullFeet);
                s *= perspScale;
                layerStep *= perspScale;
                headCenterY = PushpinVectorGeometry.GetHeadCenterOffsetPixels(shape, s);
                headRadius = 11.6 * s;
                bezelPadding = 2.1 * s;
                outerPad = marker.IsSelected ? (4.8 * s) : bezelPadding;
                pillExtra = PushpinVectorGeometry.GetPillExtraHalfWidthPixels(badgeLabel, s);
            }

            var anchor = new SpatialPoint3D(
                rawAnchor.X + (rayToEye.X * pullFeet),
                rawAnchor.Y + (rayToEye.Y * pullFeet),
                rawAnchor.Z + (rayToEye.Z * pullFeet));

            settings.GetPinStatusRgbBytes(marker.Status, out byte sr, out byte sg, out byte sb);
            var statusCol = new RgbColor(sr, sg, sb);
            var whiteCol = new RgbColor(255, 255, 255);
            var slateCol = new RgbColor(15, 23, 42);
            var stemCoreCol = new RgbColor(30, 41, 59);
            var subtleHairCol = new RgbColor(100, 116, 139);
            var goldCol = new RgbColor(250, 204, 21);

            double z0 = 0.0 * layerStep;
            double z1 = 1.0 * layerStep;
            double z2 = 2.0 * layerStep;
            double z3 = 3.0 * layerStep;
            double z4 = 4.0 * layerStep;

            // 1. Anchor Reticle + Crosshair (+) or minimal dot at (0, 0)
            if (settings.PinShowCrosshairReticle)
            {
                double retR = 5.4 * s;
                double tickIn = 5.6 * s;
                double tickOut = 8.8 * s;

                // White tick casing (z0) + Slate tick core (z1)
                Add2DThickSegment(batch, anchor, right, up, front, -tickOut, 0, -tickIn, 0, 1.15 * s, z0, whiteCol);
                Add2DThickSegment(batch, anchor, right, up, front, tickIn, 0, tickOut, 0, 1.15 * s, z0, whiteCol);
                Add2DThickSegment(batch, anchor, right, up, front, 0, -tickOut, 0, -tickIn, 1.15 * s, z0, whiteCol);
                Add2DThickSegment(batch, anchor, right, up, front, 0, tickIn, 0, tickOut, 1.15 * s, z0, whiteCol);

                Add2DThickSegment(batch, anchor, right, up, front, -tickOut, 0, -tickIn, 0, 0.58 * s, z1, slateCol);
                Add2DThickSegment(batch, anchor, right, up, front, tickIn, 0, tickOut, 0, 0.58 * s, z1, slateCol);
                Add2DThickSegment(batch, anchor, right, up, front, 0, -tickOut, 0, -tickIn, 0.58 * s, z1, slateCol);
                Add2DThickSegment(batch, anchor, right, up, front, 0, tickIn, 0, tickOut, 0.58 * s, z1, slateCol);

                // White ring backing (z0) + Status/Gold inner ring (z1) + Precision center dot (z2)
                AddCircleRingBand(batch, anchor, right, up, front, 0, 0, retR - (1.15 * s), retR + (1.15 * s), ReticleSegments, z0, whiteCol);
                AddCircleRingBand(batch, anchor, right, up, front, 0, 0, retR - (0.68 * s), retR + (0.68 * s), ReticleSegments, z1, marker.IsSelected ? goldCol : statusCol);
                AddFilledCircleFan(batch, anchor, right, up, front, 0, 0, 2.1 * s, 18, z2, statusCol);
            }
            else
            {
                AddFilledCircleFan(batch, anchor, right, up, front, 0, 0, 2.6 * s, 18, z0, whiteCol);
                AddFilledCircleFan(batch, anchor, right, up, front, 0, 0, 1.8 * s, 18, z1, statusCol);
            }

            // 2. Trimmed Vertical Stem
            double bezelRadius = headRadius + bezelPadding;
            double bottomOffset = PushpinVectorGeometry.GetHeadBottomBoundaryOffsetPixels(shape, headRadius, outerPad);

            double stemStartY = settings.PinShowCrosshairReticle ? (5.5 * s) : (2.0 * s);
            double stemEndY = headCenterY - bottomOffset;
            if (stemEndY > stemStartY)
            {
                Add2DThickSegment(batch, anchor, right, up, front, 0, stemStartY, 0, stemEndY, 1.75 * s, z0, whiteCol);
                Add2DThickSegment(batch, anchor, right, up, front, 0, stemStartY, 0, stemEndY, 0.88 * s, z1, stemCoreCol);

                if (emitWireframe)
                {
                    batch.AddLine(
                        ToWorld(anchor, right, up, front, 0, stemStartY, z1),
                        ToWorld(anchor, right, up, front, 0, stemEndY, z1),
                        stemCoreCol);
                }
            }

            // 3. Outer Gold Selection Ring or Unselected Contrast Hairline (z1)
            PushpinVec2D[] bezelPoly = PushpinVectorGeometry.BuildHeadPolygon(
                shape, 0, headCenterY, bezelRadius, pillExtra, CircleSegments);
            PushpinVec2D[] bodyPoly = PushpinVectorGeometry.BuildHeadPolygon(
                shape, 0, headCenterY, headRadius, pillExtra, CircleSegments);

            if (marker.IsSelected)
            {
                PushpinVec2D[] goldOuterPoly = PushpinVectorGeometry.BuildHeadPolygon(
                    shape, 0, headCenterY, headRadius + (4.9 * s), pillExtra, CircleSegments);
                AddClosedPolygonBand(batch, anchor, right, up, front, bezelPoly, goldOuterPoly, z1, goldCol);

                if (emitWireframe)
                {
                    AddContourLines(batch, anchor, right, up, front, goldOuterPoly, z1, goldCol);
                }
            }
            else
            {
                PushpinVec2D[] hairOuterPoly = PushpinVectorGeometry.BuildHeadPolygon(
                    shape, 0, headCenterY, bezelRadius + (0.7 * s), pillExtra, CircleSegments);
                AddClosedPolygonBand(batch, anchor, right, up, front, bezelPoly, hairOuterPoly, z1, subtleHairCol);
            }

            // 4. Crisp White Bezel (z2) + Status Head Fill (z3)
            AddStarPolygonFan(batch, anchor, right, up, front, 0, headCenterY, bezelPoly, z2, whiteCol);
            AddStarPolygonFan(batch, anchor, right, up, front, 0, headCenterY, bodyPoly, z3, statusCol);

            if (emitWireframe)
            {
                AddContourLines(batch, anchor, right, up, front, bezelPoly, z2, slateCol);
                AddContourLines(batch, anchor, right, up, front, bodyPoly, z3, statusCol);
            }

            // 5. Centered Issue Number / Code inside Pin Head (z4)
            if (!string.IsNullOrEmpty(badgeLabel))
            {
                double capH;
                if (badgeLabel.Length <= 2)
                {
                    capH = 8.8 * s;
                }
                else if (badgeLabel.Length == 3)
                {
                    capH = 7.4 * s;
                }
                else if (badgeLabel.Length == 4)
                {
                    capH = 6.4 * s;
                }
                else
                {
                    capH = shape == PushpinShapeStyle.Pill ? (7.4 * s) : (5.5 * s);
                }

                double textCy = shape == PushpinShapeStyle.Teardrop
                    ? (headCenterY + (headRadius * 0.08))
                    : headCenterY;
                List<PushpinVec2D> glyphTris = PushpinVectorGeometry.BuildBadgeLabelTriangles(
                    badgeLabel,
                    0.0,
                    textCy,
                    capH);

                for (int t = 0; t + 2 < glyphTris.Count; t += 3)
                {
                    XYZ a = ToWorld(anchor, right, up, front, glyphTris[t].X, glyphTris[t].Y, z4);
                    XYZ b = ToWorld(anchor, right, up, front, glyphTris[t + 1].X, glyphTris[t + 1].Y, z4);
                    XYZ c = ToWorld(anchor, right, up, front, glyphTris[t + 2].X, glyphTris[t + 2].Y, z4);
                    batch.AddDoubleSidedTriangle(a, b, c, whiteCol);
                }
            }
        }

        private static ColorWithTransparency GetOrCreateNativeColor(
            Dictionary<RgbColor, ColorWithTransparency> cache,
            RgbColor rgb)
        {
            if (!cache.TryGetValue(rgb, out var nativeColor))
            {
                nativeColor = new ColorWithTransparency(rgb.R, rgb.G, rgb.B, 0);
                cache[rgb] = nativeColor;
            }

            return nativeColor;
        }

        private static void FlushBatch(
            BatchGeometryBuilder batch,
            VertexFormat fmt,
            EffectInstance eff,
            bool isWireframe)
        {
            var nativeColorCache = new Dictionary<RgbColor, ColorWithTransparency>(16);
            try
            {
                int vertCount = batch.Vertices.Count;
                int triCount = batch.TriIndices.Count / 3;
                if (vertCount > 0 && triCount > 0 && vertCount < short.MaxValue)
                {
                    int floatCount = vertCount * VertexPositionColored.GetSizeInFloats();
                    int shortCount = triCount * IndexTriangle.GetSizeInShortInts();

                    using (var vb = new VertexBuffer(floatCount))
                    using (var ib = new IndexBuffer(shortCount))
                    {
                        vb.Map(floatCount);
                        var vStream = vb.GetVertexStreamPositionColored();
                        for (int i = 0; i < vertCount; i++)
                        {
                            ColoredVertex3D v = batch.Vertices[i];
                            vStream.AddVertex(new VertexPositionColored(
                                v.Position,
                                GetOrCreateNativeColor(nativeColorCache, v.Color)));
                        }

                        ib.Map(shortCount);
                        var iStream = ib.GetIndexStreamTriangle();
                        for (int t = 0; t < batch.TriIndices.Count; t += 3)
                        {
                            iStream.AddTriangle(new IndexTriangle(
                                batch.TriIndices[t],
                                batch.TriIndices[t + 1],
                                batch.TriIndices[t + 2]));
                        }

                        vb.Unmap();
                        ib.Unmap();

                        DrawContext.FlushBuffer(
                            vb,
                            vertCount,
                            ib,
                            triCount * 3,
                            fmt,
                            eff,
                            PrimitiveType.TriangleList,
                            0,
                            triCount);
                    }
                }

                if (isWireframe && batch.LineVertices.Count > 0 && batch.LineIndices.Count >= 2 && batch.LineVertices.Count < short.MaxValue)
                {
                    int lineVertCount = batch.LineVertices.Count;
                    int lineCount = batch.LineIndices.Count / 2;
                    int lineFloats = lineVertCount * VertexPositionColored.GetSizeInFloats();
                    int lineShorts = lineCount * IndexLine.GetSizeInShortInts();

                    using (var lvb = new VertexBuffer(lineFloats))
                    using (var lib = new IndexBuffer(lineShorts))
                    {
                        lvb.Map(lineFloats);
                        var lvStream = lvb.GetVertexStreamPositionColored();
                        for (int i = 0; i < lineVertCount; i++)
                        {
                            ColoredVertex3D v = batch.LineVertices[i];
                            lvStream.AddVertex(new VertexPositionColored(
                                v.Position,
                                GetOrCreateNativeColor(nativeColorCache, v.Color)));
                        }

                        lib.Map(lineShorts);
                        var liStream = lib.GetIndexStreamLine();
                        for (int l = 0; l < batch.LineIndices.Count; l += 2)
                        {
                            liStream.AddLine(new IndexLine(batch.LineIndices[l], batch.LineIndices[l + 1]));
                        }

                        lvb.Unmap();
                        lib.Unmap();

                        DrawContext.FlushBuffer(
                            lvb,
                            lineVertCount,
                            lib,
                            lineCount * 2,
                            fmt,
                            eff,
                            PrimitiveType.LineList,
                            0,
                            lineCount);
                    }
                }
            }
            finally
            {
                foreach (var nativeColor in nativeColorCache.Values)
                {
                    nativeColor?.Dispose();
                }
            }
        }

        private static void Add2DThickSegment(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            double x0Px,
            double y0Px,
            double x1Px,
            double y1Px,
            double halfWidthPx,
            double zFeet,
            RgbColor color)
        {
            double dx = x1Px - x0Px;
            double dy = y1Px - y0Px;
            double len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < 1e-6)
            {
                return;
            }

            double nx = (-dy / len) * halfWidthPx;
            double ny = (dx / len) * halfWidthPx;

            XYZ a = ToWorld(anchor, right, up, front, x0Px - nx, y0Px - ny, zFeet);
            XYZ b = ToWorld(anchor, right, up, front, x1Px - nx, y1Px - ny, zFeet);
            XYZ c = ToWorld(anchor, right, up, front, x1Px + nx, y1Px + ny, zFeet);
            XYZ d = ToWorld(anchor, right, up, front, x0Px + nx, y0Px + ny, zFeet);
            batch.AddDoubleSidedQuad(a, b, c, d, color);
        }

        private static void AddFilledCircleFan(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            double cxPx,
            double cyPx,
            double radiusPx,
            int segments,
            double zFeet,
            RgbColor color)
        {
            XYZ center = ToWorld(anchor, right, up, front, cxPx, cyPx, zFeet);
            for (int i = 0; i < segments; i++)
            {
                double a0 = (2.0 * Math.PI * i) / segments;
                double a1 = (2.0 * Math.PI * (i + 1)) / segments;
                XYZ p0 = ToWorld(anchor, right, up, front, cxPx + (Math.Cos(a0) * radiusPx), cyPx + (Math.Sin(a0) * radiusPx), zFeet);
                XYZ p1 = ToWorld(anchor, right, up, front, cxPx + (Math.Cos(a1) * radiusPx), cyPx + (Math.Sin(a1) * radiusPx), zFeet);
                batch.AddDoubleSidedTriangle(center, p0, p1, color);
            }
        }

        private static void AddCircleRingBand(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            double cxPx,
            double cyPx,
            double innerRPx,
            double outerRPx,
            int segments,
            double zFeet,
            RgbColor color)
        {
            double inR = Math.Max(0.1, innerRPx);
            for (int i = 0; i < segments; i++)
            {
                double a0 = (2.0 * Math.PI * i) / segments;
                double a1 = (2.0 * Math.PI * (i + 1)) / segments;
                double c0 = Math.Cos(a0), s0 = Math.Sin(a0);
                double c1 = Math.Cos(a1), s1 = Math.Sin(a1);

                XYZ i0 = ToWorld(anchor, right, up, front, cxPx + (c0 * inR), cyPx + (s0 * inR), zFeet);
                XYZ o0 = ToWorld(anchor, right, up, front, cxPx + (c0 * outerRPx), cyPx + (s0 * outerRPx), zFeet);
                XYZ o1 = ToWorld(anchor, right, up, front, cxPx + (c1 * outerRPx), cyPx + (s1 * outerRPx), zFeet);
                XYZ i1 = ToWorld(anchor, right, up, front, cxPx + (c1 * inR), cyPx + (s1 * inR), zFeet);
                batch.AddDoubleSidedQuad(i0, o0, o1, i1, color);
            }
        }

        private static void AddStarPolygonFan(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            double cxPx,
            double cyPx,
            PushpinVec2D[] poly,
            double zFeet,
            RgbColor color)
        {
            if (poly == null || poly.Length < 3)
            {
                return;
            }

            XYZ center = ToWorld(anchor, right, up, front, cxPx, cyPx, zFeet);
            for (int i = 0; i < poly.Length; i++)
            {
                int next = (i + 1) % poly.Length;
                XYZ p0 = ToWorld(anchor, right, up, front, poly[i].X, poly[i].Y, zFeet);
                XYZ p1 = ToWorld(anchor, right, up, front, poly[next].X, poly[next].Y, zFeet);
                batch.AddDoubleSidedTriangle(center, p0, p1, color);
            }
        }

        private static void AddClosedPolygonBand(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            PushpinVec2D[] innerPoly,
            PushpinVec2D[] outerPoly,
            double zFeet,
            RgbColor color)
        {
            if (innerPoly == null || outerPoly == null || innerPoly.Length < 3 || innerPoly.Length != outerPoly.Length)
            {
                return;
            }

            int n = innerPoly.Length;
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                XYZ i0 = ToWorld(anchor, right, up, front, innerPoly[i].X, innerPoly[i].Y, zFeet);
                XYZ o0 = ToWorld(anchor, right, up, front, outerPoly[i].X, outerPoly[i].Y, zFeet);
                XYZ o1 = ToWorld(anchor, right, up, front, outerPoly[next].X, outerPoly[next].Y, zFeet);
                XYZ i1 = ToWorld(anchor, right, up, front, innerPoly[next].X, innerPoly[next].Y, zFeet);
                batch.AddDoubleSidedQuad(i0, o0, o1, i1, color);
            }
        }

        private static void AddContourLines(
            BatchGeometryBuilder batch,
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            PushpinVec2D[] poly,
            double zFeet,
            RgbColor color)
        {
            if (poly == null || poly.Length < 2)
            {
                return;
            }

            for (int i = 0; i < poly.Length; i++)
            {
                int next = (i + 1) % poly.Length;
                batch.AddLine(
                    ToWorld(anchor, right, up, front, poly[i].X, poly[i].Y, zFeet),
                    ToWorld(anchor, right, up, front, poly[next].X, poly[next].Y, zFeet),
                    color);
            }
        }

        private static double ComputeDepthPullFeet(
            SpatialPoint3D rawAnchor,
            XYZ rayDir,
            XYZ right,
            XYZ up,
            double headCenterYPx,
            double outerHeadRadiusPx,
            double pillExtraHalfPx,
            double scale,
            BoundingBoxXYZ activeSectionBox,
            Transform invSectionTransform,
            SpatialBoundingBox3D? modelExtentsSnapshot,
            double depthBackoffFeet,
            bool isSelected)
        {
            double selectedLead = isSelected ? 0.025 : 0.0;
            if (activeSectionBox != null)
            {
                var sbMin = activeSectionBox.Min;
                var sbMax = activeSectionBox.Max;
                var localDir = invSectionTransform.OfVector(rayDir);
                var originWorld = new XYZ(rawAnchor.X, rawAnchor.Y, rawAnchor.Z);
                var localOrigin = invSectionTransform.OfPoint(originWorld);

                if (!PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                    localOrigin.X, localOrigin.Y, localOrigin.Z,
                    localDir.X, localDir.Y, localDir.Z,
                    sbMin.X, sbMin.Y, sbMin.Z,
                    sbMax.X, sbMax.Y, sbMax.Z,
                    out double minExit))
                {
                    return 0.0;
                }

                double topFeet = (headCenterYPx + outerHeadRadiusPx) * PixelsToFeet;
                double bottomFeet = (9.5 * scale) * PixelsToFeet;
                double halfWidthFeet = Math.Max(9.5 * scale, outerHeadRadiusPx + pillExtraHalfPx) * PixelsToFeet;

                XYZ[] footprintOffsets =
                {
                    up * topFeet,
                    -up * bottomFeet,
                    right * halfWidthFeet,
                    -right * halfWidthFeet
                };

                for (int i = 0; i < footprintOffsets.Length; i++)
                {
                    var cornerLocal = invSectionTransform.OfPoint(originWorld + footprintOffsets[i]);
                    if (PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                        cornerLocal.X, cornerLocal.Y, cornerLocal.Z,
                        localDir.X, localDir.Y, localDir.Z,
                        sbMin.X, sbMin.Y, sbMin.Z,
                        sbMax.X, sbMax.Y, sbMax.Z,
                        out double cornerExit))
                    {
                        if (cornerExit < minExit)
                        {
                            minExit = cornerExit;
                        }
                    }
                }

                double safeCap = Math.Max(0.0, minExit - 0.15);
                double ordered = Math.Max(0.0, safeCap - depthBackoffFeet + selectedLead);
                return Math.Min(safeCap, ordered);
            }

            if (modelExtentsSnapshot.HasValue
                && modelExtentsSnapshot.Value.Min.IsFinite
                && modelExtentsSnapshot.Value.Max.IsFinite)
            {
                var ext = modelExtentsSnapshot.Value;
                if (PushpinVectorGeometry.TryComputeRayAabbExitDistance(
                    rawAnchor.X, rawAnchor.Y, rawAnchor.Z,
                    rayDir.X, rayDir.Y, rayDir.Z,
                    ext.Min.X - 4.0, ext.Min.Y - 4.0, ext.Min.Z - 4.0,
                    ext.Max.X + 4.0, ext.Max.Y + 4.0, ext.Max.Z + 4.0,
                    out double modelExit))
                {
                    double safePull = Math.Max(0.0, modelExit - 0.5);
                    return Math.Max(0.0, safePull - depthBackoffFeet + selectedLead);
                }

                return 0.0;
            }

            return Math.Max(0.0, 3.0 - depthBackoffFeet + selectedLead);
        }

        private static XYZ ToWorld(
            SpatialPoint3D anchor,
            XYZ right,
            XYZ up,
            XYZ front,
            double xPx,
            double yPx,
            double zFeet)
        {
            double xFt = xPx * PixelsToFeet;
            double yFt = yPx * PixelsToFeet;
            return new XYZ(
                anchor.X + (right.X * xFt) + (up.X * yFt) + (front.X * zFeet),
                anchor.Y + (right.Y * xFt) + (up.Y * yFt) + (front.Y * zFeet),
                anchor.Z + (right.Z * xFt) + (up.Z * yFt) + (front.Z * zFeet));
        }

        private static XYZ SafeGetDirection(Func<XYZ> getter)
        {
            try
            {
                return getter();
            }
            catch
            {
                return null;
            }
        }

        private static XYZ SafeNormalize(XYZ vec, XYZ fallback)
        {
            if (vec == null)
            {
                return fallback;
            }

            double len = Math.Sqrt((vec.X * vec.X) + (vec.Y * vec.Y) + (vec.Z * vec.Z));
            if (len < 1e-8 || double.IsNaN(len) || double.IsInfinity(len))
            {
                return fallback;
            }

            return new XYZ(vec.X / len, vec.Y / len, vec.Z / len);
        }
    }
}
