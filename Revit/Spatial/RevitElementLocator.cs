using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;

namespace BIMIssueManager.AddIn.Revit.Spatial
{
    internal sealed class LocatedRevitElement
    {
        public LocatedRevitElement(
            Element element,
            Document ownerDocument,
            RevitLinkInstance linkInstance,
            BoundingBoxXYZ worldBoundingBox)
        {
            Element = element;
            OwnerDocument = ownerDocument;
            LinkInstance = linkInstance;
            WorldBoundingBox = worldBoundingBox;
        }

        public Element Element { get; }
        public Document OwnerDocument { get; }
        public RevitLinkInstance LinkInstance { get; }
        public BoundingBoxXYZ WorldBoundingBox { get; }
        public bool IsLinked => LinkInstance != null;
    }

    internal static class RevitElementLocator
    {
        public static IReadOnlyList<LocatedRevitElement> LocateElements(
            Document hostDoc,
            IReadOnlyList<IssueElementRef> refs)
        {
            var results = new List<LocatedRevitElement>();
            if (hostDoc == null || refs == null || refs.Count == 0)
            {
                return results;
            }

            var hostNames = new[] { hostDoc.Title, hostDoc.PathName };
            var linkInstances = new FilteredElementCollector(hostDoc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Select(link => new
                {
                    Instance = link,
                    Doc = link.GetLinkDocument(),
                    Transform = link.GetTotalTransform()
                })
                .Where(x => x.Doc != null)
                .ToList();

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var itemRef in refs)
            {
                if (itemRef == null)
                {
                    continue;
                }

                var hasModelFilter = !string.IsNullOrWhiteSpace(itemRef.SourceModelFile);
                var matchesHost = !hasModelFilter
                    || hostNames.Any(name => RevitCoordinateMath.MatchesModelFileName(itemRef.SourceModelFile, name));

                if (matchesHost)
                {
                    var hostElem = ResolveElement(hostDoc, itemRef);
                    if (hostElem != null)
                    {
                        var key = "HOST:" + hostElem.Id.Value;
                        if (seenKeys.Add(key))
                        {
                            results.Add(new LocatedRevitElement(
                                hostElem,
                                hostDoc,
                                null,
                                hostElem.get_BoundingBox(null)));
                        }

                        continue;
                    }
                }

                foreach (var link in linkInstances)
                {
                    var matchesLink = !hasModelFilter
                        || RevitCoordinateMath.MatchesModelFileName(itemRef.SourceModelFile, link.Doc.Title)
                        || RevitCoordinateMath.MatchesModelFileName(itemRef.SourceModelFile, link.Doc.PathName)
                        || RevitCoordinateMath.MatchesModelFileName(itemRef.SourceModelFile, link.Instance.Name);

                    if (!matchesLink)
                    {
                        continue;
                    }

                    var linkElem = ResolveElement(link.Doc, itemRef);
                    if (linkElem != null)
                    {
                        var key = "LINK:" + link.Instance.Id.Value + ":" + linkElem.Id.Value;
                        if (seenKeys.Add(key))
                        {
                            var worldBox = TransformBoundingBox(linkElem.get_BoundingBox(null), link.Transform);
                            results.Add(new LocatedRevitElement(
                                linkElem,
                                link.Doc,
                                link.Instance,
                                worldBox));
                        }

                        break;
                    }
                }
            }

            return results;
        }

        public static BoundingBoxXYZ CombineWorldBoundingBoxes(IEnumerable<LocatedRevitElement> located)
        {
            if (located == null)
            {
                return null;
            }

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;
            double maxZ = double.NegativeInfinity;
            var found = false;

            foreach (var item in located)
            {
                var box = item?.WorldBoundingBox;
                if (box == null)
                {
                    continue;
                }

                found = true;
                if (box.Min.X < minX) minX = box.Min.X;
                if (box.Min.Y < minY) minY = box.Min.Y;
                if (box.Min.Z < minZ) minZ = box.Min.Z;
                if (box.Max.X > maxX) maxX = box.Max.X;
                if (box.Max.Y > maxY) maxY = box.Max.Y;
                if (box.Max.Z > maxZ) maxZ = box.Max.Z;
            }

            if (!found)
            {
                return null;
            }

            return new BoundingBoxXYZ
            {
                Min = new XYZ(minX, minY, minZ),
                Max = new XYZ(maxX, maxY, maxZ)
            };
        }

        public static void ApplyViewHighlightOverrides(
            Document hostDoc,
            View3D view3D,
            IReadOnlyList<ElementId> previousHighlightedIds,
            IReadOnlyList<ElementId> newHostElementIds)
        {
            if (hostDoc == null || view3D == null)
            {
                return;
            }

            var emptyOverride = new OverrideGraphicSettings();
            if (previousHighlightedIds != null)
            {
                foreach (var oldId in previousHighlightedIds)
                {
                    if (oldId != null && oldId != ElementId.InvalidElementId)
                    {
                        try
                        {
                            view3D.SetElementOverrides(oldId, emptyOverride);
                        }
                        catch
                        {
                        }
                    }
                }
            }

            if (newHostElementIds == null || newHostElementIds.Count == 0)
            {
                return;
            }

            var highlight = new OverrideGraphicSettings();
            var accentOrange = new Autodesk.Revit.DB.Color(249, 115, 22);
            highlight.SetProjectionLineColor(accentOrange);
            highlight.SetProjectionLineWeight(6);
            highlight.SetCutLineColor(accentOrange);

            var solidFillId = FindSolidFillPatternId(hostDoc);
            if (solidFillId != ElementId.InvalidElementId)
            {
                highlight.SetSurfaceForegroundPatternId(solidFillId);
                highlight.SetSurfaceForegroundPatternColor(new Autodesk.Revit.DB.Color(251, 146, 60));
                highlight.SetSurfaceTransparency(15);
            }

            foreach (var elemId in newHostElementIds)
            {
                if (elemId == null || elemId == ElementId.InvalidElementId)
                {
                    continue;
                }

                try
                {
                    view3D.SetElementOverrides(elemId, highlight);
                }
                catch
                {
                }
            }
        }

        private static Element ResolveElement(Document doc, IssueElementRef itemRef)
        {
            if (doc == null || itemRef == null)
            {
                return null;
            }

            if (itemRef.RevitElementId.HasValue && itemRef.RevitElementId.Value > 0)
            {
                var byId = doc.GetElement(new ElementId(itemRef.RevitElementId.Value));
                if (byId != null)
                {
                    return byId;
                }
            }

            if (!string.IsNullOrWhiteSpace(itemRef.RevitUniqueId))
            {
                var byUid = doc.GetElement(itemRef.RevitUniqueId);
                if (byUid != null)
                {
                    return byUid;
                }
            }

            return null;
        }

        private static BoundingBoxXYZ TransformBoundingBox(BoundingBoxXYZ localBox, Transform transform)
        {
            if (localBox == null)
            {
                return null;
            }

            if (transform == null || transform.IsIdentity)
            {
                return localBox;
            }

            var min = localBox.Min;
            var max = localBox.Max;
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

            double outMinX = double.PositiveInfinity;
            double outMinY = double.PositiveInfinity;
            double outMinZ = double.PositiveInfinity;
            double outMaxX = double.NegativeInfinity;
            double outMaxY = double.NegativeInfinity;
            double outMaxZ = double.NegativeInfinity;

            foreach (var corner in corners)
            {
                var world = transform.OfPoint(corner);
                if (world.X < outMinX) outMinX = world.X;
                if (world.Y < outMinY) outMinY = world.Y;
                if (world.Z < outMinZ) outMinZ = world.Z;
                if (world.X > outMaxX) outMaxX = world.X;
                if (world.Y > outMaxY) outMaxY = world.Y;
                if (world.Z > outMaxZ) outMaxZ = world.Z;
            }

            return new BoundingBoxXYZ
            {
                Min = new XYZ(outMinX, outMinY, outMinZ),
                Max = new XYZ(outMaxX, outMaxY, outMaxZ)
            };
        }

        private static ElementId FindSolidFillPatternId(Document doc)
        {
            try
            {
                var solid = new FilteredElementCollector(doc)
                    .OfClass(typeof(FillPatternElement))
                    .Cast<FillPatternElement>()
                    .FirstOrDefault(fp =>
                    {
                        var pattern = fp.GetFillPattern();
                        return pattern != null && pattern.IsSolidFill;
                    });
                return solid?.Id ?? ElementId.InvalidElementId;
            }
            catch
            {
                return ElementId.InvalidElementId;
            }
        }
    }
}
