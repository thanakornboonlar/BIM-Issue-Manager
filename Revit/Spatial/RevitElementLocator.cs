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
        internal static IReadOnlyList<(RevitLinkInstance Instance, Document Doc, Transform Transform)> CollectLinks(Document hostDoc)
        {
            using var collector = new FilteredElementCollector(hostDoc);
            return collector.OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Select(link => (Instance: link, Doc: link.GetLinkDocument(), Transform: link.GetTotalTransform()))
                .Where(link => link.Doc != null).ToList();
        }

        public static IReadOnlyList<LocatedRevitElement> LocateElements(
            Document hostDoc,
            IReadOnlyList<IssueElementRef> refs,
            IReadOnlyList<(RevitLinkInstance Instance, Document Doc, Transform Transform)> linkInstances = null)
        {
            var results = new List<LocatedRevitElement>();
            if (hostDoc == null || refs == null || refs.Count == 0)
            {
                return results;
            }

            var hostNames = new[] { hostDoc.Title, hostDoc.PathName };
            linkInstances ??= CollectLinks(hostDoc);

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var itemRef in refs)
            {
                if (itemRef?.CanLocateInRevit != true)
                {
                    continue;
                }

                var hasModelFilter = !string.IsNullOrWhiteSpace(itemRef.SourceModelFile);
                var matchesHost = !hasModelFilter
                    || hostNames.Any(name => RevitCoordinateMath.MatchesModelFileName(itemRef.SourceModelFile, name));
                var matchedStrict = false;
                var hasUniqueId = !string.IsNullOrWhiteSpace(itemRef.RevitUniqueId);

                // Pass A: try exact RevitUniqueId match across eligible documents BEFORE integer ElementId fallback
                // so a coincidental ElementId in the host document cannot shadow an exact UniqueId in a link.
                var allowIdPasses = hasUniqueId ? new[] { false, true } : new[] { true };
                foreach (var allowElementIdFallback in allowIdPasses)
                {
                    if (matchesHost)
                    {
                        var hostElem = ResolveElement(hostDoc, itemRef, allowElementIdFallback);
                        if (hostElem != null && IsPhysicalModelElement(hostElem))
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

                            matchedStrict = true;
                            break;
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

                        var linkElem = ResolveElement(link.Doc, itemRef, allowElementIdFallback);
                        if (linkElem != null && IsPhysicalModelElement(linkElem))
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

                            matchedStrict = true;
                            break;
                        }
                    }

                    if (matchedStrict)
                    {
                        break;
                    }
                }

                if (matchedStrict)
                {
                    continue;
                }

                // Fallback when NWC filename differs from the Revit host/link filename (e.g. "ITG_T5C_ST_ALL_V26.nwc" vs "02-ST_For Shop Drawing...rvt").
                if (!matchedStrict && hasModelFilter)
                {
                    LocatedRevitElement bestFallback = null;
                    string bestKey = null;
                    int bestScore = int.MinValue;

                    if (TryResolveModelFallbackElement(hostDoc, itemRef, out var fbHostElem, out var fbHostBox, out var fbHostScore))
                    {
                        bestFallback = new LocatedRevitElement(fbHostElem, hostDoc, null, fbHostBox);
                        bestKey = "HOST:" + fbHostElem.Id.Value;
                        bestScore = fbHostScore + 2; // Slight host preference when score ties
                    }

                    foreach (var link in linkInstances)
                    {
                        if (TryResolveModelFallbackElement(link.Doc, itemRef, out var fbLinkElem, out var fbLinkBox, out var fbLinkScore)
                            && fbLinkScore > bestScore)
                        {
                            bestFallback = new LocatedRevitElement(
                                fbLinkElem,
                                link.Doc,
                                link.Instance,
                                TransformBoundingBox(fbLinkBox, link.Transform));
                            bestKey = "LINK:" + link.Instance.Id.Value + ":" + fbLinkElem.Id.Value;
                            bestScore = fbLinkScore;
                        }
                    }

                    if (bestFallback != null && !string.IsNullOrEmpty(bestKey) && seenKeys.Add(bestKey))
                    {
                        results.Add(bestFallback);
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

        private static bool IsPhysicalModelElement(Element candidate)
        {
            return candidate != null
                && !(candidate is ElementType)
                && !(candidate is Autodesk.Revit.DB.View)
                && !(candidate is Autodesk.Revit.DB.Material);
        }

        private static bool TryResolveModelFallbackElement(
            Document doc,
            IssueElementRef itemRef,
            out Element element,
            out BoundingBoxXYZ box,
            out int score)
        {
            element = null;
            box = null;
            score = 0;

            var candidate = ResolveElement(doc, itemRef);
            if (!IsPhysicalModelElement(candidate))
            {
                return false;
            }

            var matchedByUniqueId = !string.IsNullOrWhiteSpace(itemRef.RevitUniqueId)
                && string.Equals(candidate.UniqueId, itemRef.RevitUniqueId, StringComparison.OrdinalIgnoreCase);
            var candidateBox = candidate.get_BoundingBox(null);
            if (candidateBox == null && !matchedByUniqueId)
            {
                return false;
            }

            var candidateScore = matchedByUniqueId ? 100 : 10;
            var categoryMatched = false;
            if (!string.IsNullOrWhiteSpace(itemRef.CategoryName) && candidate.Category != null)
            {
                var catName = candidate.Category.Name ?? string.Empty;
                if (string.Equals(catName, itemRef.CategoryName, StringComparison.OrdinalIgnoreCase))
                {
                    candidateScore += 20;
                    categoryMatched = true;
                }
                else if (catName.IndexOf(itemRef.CategoryName, StringComparison.OrdinalIgnoreCase) >= 0
                    || itemRef.CategoryName.IndexOf(catName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidateScore += 10;
                    categoryMatched = true;
                }
            }

            var nameMatched = !string.IsNullOrWhiteSpace(itemRef.ElementName)
                && !string.IsNullOrWhiteSpace(candidate.Name)
                && (candidate.Name.IndexOf(itemRef.ElementName, StringComparison.OrdinalIgnoreCase) >= 0
                    || itemRef.ElementName.IndexOf(candidate.Name, StringComparison.OrdinalIgnoreCase) >= 0);

            if (!matchedByUniqueId
                && !string.IsNullOrWhiteSpace(itemRef.CategoryName)
                && candidate.Category != null
                && !string.IsNullOrWhiteSpace(candidate.Category.Name)
                && !categoryMatched
                && !nameMatched)
            {
                return false;
            }

            element = candidate;
            box = candidateBox;
            score = candidateScore;
            return true;
        }

        private static Element ResolveElement(Document doc, IssueElementRef itemRef, bool allowElementIdFallback = true)
        {
            if (doc == null || itemRef == null)
            {
                return null;
            }

            foreach (var strategy in RevitCoordinateMath.GetElementLookupOrder(itemRef, allowElementIdFallback))
            {
                switch (strategy)
                {
                    case ElementLookupStrategy.UniqueId:
                        var byUid = doc.GetElement(itemRef.RevitUniqueId);
                        if (byUid != null)
                        {
                            return byUid;
                        }
                        break;

                    case ElementLookupStrategy.ElementId:
                        if (itemRef.RevitElementId.HasValue && itemRef.RevitElementId.Value > 0)
                        {
                            var byId = doc.GetElement(new ElementId(itemRef.RevitElementId.Value));
                            if (byId != null)
                            {
                                return byId;
                            }
                        }
                        break;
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
