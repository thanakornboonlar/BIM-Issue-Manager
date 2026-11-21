using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;

namespace BIMIssueManager.AddIn.Revit.Pushpins
{
    /// <summary>
    /// Renders non-intrusive 3D issue pushpins in Revit 3D views via IDirectContext3DServer
    /// without adding any model geometry or families to the Revit document.
    /// </summary>
    internal sealed class RevitPushpinContextServer : IDirectContext3DServer
    {
        public static readonly Guid ServerGuid = new Guid("9E61C24F-58A4-4E19-83B7-42F10D6C8A53");

        private const double StemHeightFeet = 3.5;
        private const double HeadRadiusFeet = 0.85;

        private readonly object _gate = new object();
        private List<PushpinMarker3D> _markers = new List<PushpinMarker3D>();
        private volatile bool _isEnabled = true;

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
        public string GetDescription() => "Renders 3D issue markers in Revit 3D views without modifying project geometry.";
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

            var minX = double.PositiveInfinity;
            var minY = double.PositiveInfinity;
            var minZ = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            var maxY = double.NegativeInfinity;
            var maxZ = double.NegativeInfinity;

            foreach (var m in snapshot)
            {
                var p = m.PositionFeet;
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Z < minZ) minZ = p.Z;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
                if (p.Z + StemHeightFeet + HeadRadiusFeet > maxZ) maxZ = p.Z + StemHeightFeet + HeadRadiusFeet;
            }

            return new Outline(
                new XYZ(minX - 10.0, minY - 10.0, minZ - 10.0),
                new XYZ(maxX + 10.0, maxY + 10.0, maxZ + 10.0));
        }

        public void RenderScene(View dBView, DisplayStyle displayStyle)
        {
            if (!_isEnabled)
            {
                return;
            }

            var markers = GetMarkersSnapshot();
            if (markers.Count == 0)
            {
                return;
            }

            // Cap batch per flush to keep DirectContext3D buffers compact and stable.
            const int maxMarkersPerPass = 1500;
            var count = Math.Min(markers.Count, maxMarkersPerPass);

            // Each marker has 6 octahedron head vertices + 2 stem vertices + optional 6 halo vertices (always allocate 14 vertices to index uniformly; non-selected skip halo lines)
            const int vertsPerPin = 12;
            const int trisPerPin = 8;
            const int linesPerPinBase = 13; // 12 octahedron edges + 1 stem

            var totalVerts = count * vertsPerPin;
            var totalTris = count * trisPerPin;
            var selectedCount = 0;
            for (var i = 0; i < count; i++)
            {
                if (markers[i].IsSelected)
                {
                    selectedCount++;
                }
            }

            var totalLines = (count * linesPerPinBase) + (selectedCount * 4);

            var floatCount = totalVerts * VertexPositionColored.GetSizeInFloats();
            var triIndexShorts = totalTris * IndexTriangle.GetSizeInShortInts();
            var lineIndexShorts = totalLines * IndexLine.GetSizeInShortInts();

            using (var fmt = new VertexFormat(VertexFormatBits.PositionColored))
            using (var eff = new EffectInstance(VertexFormatBits.PositionColored))
            using (var vb = new VertexBuffer(floatCount))
            using (var triIb = new IndexBuffer(triIndexShorts))
            using (var lineIb = new IndexBuffer(lineIndexShorts))
            {
                vb.Map(floatCount);
                var vStream = vb.GetVertexStreamPositionColored();

                triIb.Map(triIndexShorts);
                var tStream = triIb.GetIndexStreamTriangle();

                lineIb.Map(lineIndexShorts);
                var lStream = lineIb.GetIndexStreamLine();

                for (var i = 0; i < count; i++)
                {
                    var m = markers[i];
                    var basePt = m.PositionFeet;
                    var r = m.IsSelected ? HeadRadiusFeet * 1.25 : HeadRadiusFeet;
                    var cz = basePt.Z + StemHeightFeet;

                    var fillColor = GetStatusColor(m.Status);
                    var accentColor = m.IsSelected
                        ? new ColorWithTransparency(250, 204, 21, 0)
                        : new ColorWithTransparency(15, 23, 42, 0);

                    // 0..5: Octahedron vertices around (basePt.X, basePt.Y, cz)
                    var vBase = i * vertsPerPin;
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y, cz + r), fillColor)); // +Z top (0)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y, cz - r), fillColor)); // -Z bottom (1)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X + r, basePt.Y, cz), fillColor)); // +X (2)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X - r, basePt.Y, cz), fillColor)); // -X (3)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y + r, cz), fillColor)); // +Y (4)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y - r, cz), fillColor)); // -Y (5)

                    // 6..7: Stem line
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y, basePt.Z), accentColor)); // (6)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y, cz - r), accentColor));  // (7)

                    // 8..11: Highlight ring around head equator
                    var hr = r * 1.55;
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X + hr, basePt.Y, cz), accentColor)); // (8)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y + hr, cz), accentColor)); // (9)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X - hr, basePt.Y, cz), accentColor)); // (10)
                    vStream.AddVertex(new VertexPositionColored(new XYZ(basePt.X, basePt.Y - hr, cz), accentColor)); // (11)

                    // 8 Triangles forming closed diamond head
                    tStream.AddTriangle(new IndexTriangle(vBase + 0, vBase + 2, vBase + 4));
                    tStream.AddTriangle(new IndexTriangle(vBase + 0, vBase + 4, vBase + 3));
                    tStream.AddTriangle(new IndexTriangle(vBase + 0, vBase + 3, vBase + 5));
                    tStream.AddTriangle(new IndexTriangle(vBase + 0, vBase + 5, vBase + 2));
                    tStream.AddTriangle(new IndexTriangle(vBase + 1, vBase + 4, vBase + 2));
                    tStream.AddTriangle(new IndexTriangle(vBase + 1, vBase + 3, vBase + 4));
                    tStream.AddTriangle(new IndexTriangle(vBase + 1, vBase + 5, vBase + 3));
                    tStream.AddTriangle(new IndexTriangle(vBase + 1, vBase + 2, vBase + 5));

                    // Stem + crisp diamond wireframe edges
                    lStream.AddLine(new IndexLine(vBase + 6, vBase + 7));
                    lStream.AddLine(new IndexLine(vBase + 0, vBase + 2));
                    lStream.AddLine(new IndexLine(vBase + 0, vBase + 3));
                    lStream.AddLine(new IndexLine(vBase + 0, vBase + 4));
                    lStream.AddLine(new IndexLine(vBase + 0, vBase + 5));
                    lStream.AddLine(new IndexLine(vBase + 1, vBase + 2));
                    lStream.AddLine(new IndexLine(vBase + 1, vBase + 3));
                    lStream.AddLine(new IndexLine(vBase + 1, vBase + 4));
                    lStream.AddLine(new IndexLine(vBase + 1, vBase + 5));
                    lStream.AddLine(new IndexLine(vBase + 2, vBase + 4));
                    lStream.AddLine(new IndexLine(vBase + 4, vBase + 3));
                    lStream.AddLine(new IndexLine(vBase + 3, vBase + 5));
                    lStream.AddLine(new IndexLine(vBase + 5, vBase + 2));

                    if (m.IsSelected)
                    {
                        lStream.AddLine(new IndexLine(vBase + 8, vBase + 9));
                        lStream.AddLine(new IndexLine(vBase + 9, vBase + 10));
                        lStream.AddLine(new IndexLine(vBase + 10, vBase + 11));
                        lStream.AddLine(new IndexLine(vBase + 11, vBase + 8));
                    }
                }

                vb.Unmap();
                triIb.Unmap();
                lineIb.Unmap();

                DrawContext.FlushBuffer(
                    vb,
                    totalVerts,
                    triIb,
                    totalTris * 3,
                    fmt,
                    eff,
                    PrimitiveType.TriangleList,
                    0,
                    totalTris);

                DrawContext.FlushBuffer(
                    vb,
                    totalVerts,
                    lineIb,
                    totalLines * 2,
                    fmt,
                    eff,
                    PrimitiveType.LineList,
                    0,
                    totalLines);
            }
        }

        private static ColorWithTransparency GetStatusColor(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return new ColorWithTransparency(220, 38, 38, 0);
                case IssueStatus.InProgress:
                    return new ColorWithTransparency(234, 88, 12, 0);
                case IssueStatus.InReview:
                    return new ColorWithTransparency(2, 132, 199, 0);
                case IssueStatus.Pending:
                    return new ColorWithTransparency(22, 163, 74, 0);
                default:
                    return new ColorWithTransparency(100, 116, 139, 0);
            }
        }
    }
}
