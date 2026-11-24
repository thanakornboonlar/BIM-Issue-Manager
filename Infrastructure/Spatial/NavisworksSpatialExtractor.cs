using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Spatial
{
    /// <summary>
    /// Extracts normalized 3D camera poses (meters) and Revit element identities (UniqueId / ElementId / source file)
    /// from Navisworks viewpoints, selections, pinned items, and Clash Detective results.
    /// </summary>
    internal static class NavisworksSpatialExtractor
    {
        private const int MaxAncestorHops = 20;
        private const int MaxDescendantInspectCount = 64;
        private const int MaxElementNameLength = 80;

        internal static IssueCameraPose BuildCameraPoseFromVectors(
            double posX,
            double posY,
            double posZ,
            double qx,
            double qy,
            double qz,
            double qw,
            bool isPerspective,
            double heightField,
            double metersPerUnit,
            double[] sectionBoxMeters = null)
        {
            if (!IssueCameraPose.IsFinite(posX)
                || !IssueCameraPose.IsFinite(posY)
                || !IssueCameraPose.IsFinite(posZ)
                || !IssueCameraPose.IsFinite(metersPerUnit)
                || metersPerUnit <= 0)
            {
                return null;
            }

            IssuePinOverlayStore.RotateVector(qx, qy, qz, qw, 0.0, 0.0, -1.0, out var fx, out var fy, out var fz);
            IssuePinOverlayStore.RotateVector(qx, qy, qz, qw, 0.0, 1.0, 0.0, out var ux, out var uy, out var uz);

            if (!TryNormalizeVector(fx, fy, fz, out var dirX, out var dirY, out var dirZ)
                || !TryNormalizeVector(ux, uy, uz, out var upX, out var upY, out var upZ))
            {
                return null;
            }

            double fovDegrees = 45.0;
            double viewToWorldScale = 1.0;
            if (isPerspective)
            {
                if (IssueCameraPose.IsFinite(heightField) && heightField > 0)
                {
                    double deg = heightField * 180.0 / Math.PI;
                    fovDegrees = Math.Max(10.0, Math.Min(120.0, deg));
                }
            }
            else
            {
                if (IssueCameraPose.IsFinite(heightField) && heightField > 0)
                {
                    viewToWorldScale = heightField * metersPerUnit;
                }
            }

            var pose = new IssueCameraPose
            {
                IsPerspective = isPerspective,
                PosX = posX * metersPerUnit,
                PosY = posY * metersPerUnit,
                PosZ = posZ * metersPerUnit,
                DirX = dirX,
                DirY = dirY,
                DirZ = dirZ,
                UpX = upX,
                UpY = upY,
                UpZ = upZ,
                FieldOfViewDegrees = fovDegrees,
                ViewToWorldScale = viewToWorldScale
            };

            ApplySectionBox(pose, sectionBoxMeters);
            return pose.IsValid() ? pose.Clone() : null;
        }

        internal static double[] ComputePointSectionBoxMeters(
            double cx,
            double cy,
            double cz,
            double halfExtentMeters = 1.25)
        {
            if (!IssueCameraPose.IsFinite(cx)
                || !IssueCameraPose.IsFinite(cy)
                || !IssueCameraPose.IsFinite(cz)
                || !IssueCameraPose.IsFinite(halfExtentMeters)
                || halfExtentMeters <= 0)
            {
                return null;
            }

            return new[]
            {
                cx - halfExtentMeters,
                cy - halfExtentMeters,
                cz - halfExtentMeters,
                cx + halfExtentMeters,
                cy + halfExtentMeters,
                cz + halfExtentMeters
            };
        }

        internal static double[] ComputeBoundsSectionBoxMeters(
            double minX,
            double minY,
            double minZ,
            double maxX,
            double maxY,
            double maxZ,
            double? fallbackCenterX,
            double? fallbackCenterY,
            double? fallbackCenterZ,
            double metersPerUnit,
            double paddingMeters = 0.75,
            double minSpanMeters = 2.5,
            double maxRawSpanMeters = 20.0)
        {
            if (!IssueCameraPose.IsFinite(minX) || !IssueCameraPose.IsFinite(minY) || !IssueCameraPose.IsFinite(minZ)
                || !IssueCameraPose.IsFinite(maxX) || !IssueCameraPose.IsFinite(maxY) || !IssueCameraPose.IsFinite(maxZ)
                || !IssueCameraPose.IsFinite(metersPerUnit) || metersPerUnit <= 0)
            {
                return fallbackCenterX.HasValue && fallbackCenterY.HasValue && fallbackCenterZ.HasValue
                    ? ComputePointSectionBoxMeters(fallbackCenterX.Value, fallbackCenterY.Value, fallbackCenterZ.Value)
                    : null;
            }

            double loX = Math.Min(minX, maxX) * metersPerUnit;
            double hiX = Math.Max(minX, maxX) * metersPerUnit;
            double loY = Math.Min(minY, maxY) * metersPerUnit;
            double hiY = Math.Max(minY, maxY) * metersPerUnit;
            double loZ = Math.Min(minZ, maxZ) * metersPerUnit;
            double hiZ = Math.Max(minZ, maxZ) * metersPerUnit;

            double rawSpanX = hiX - loX;
            double rawSpanY = hiY - loY;
            double rawSpanZ = hiZ - loZ;

            if ((rawSpanX > maxRawSpanMeters || rawSpanY > maxRawSpanMeters || rawSpanZ > maxRawSpanMeters)
                && fallbackCenterX.HasValue && fallbackCenterY.HasValue && fallbackCenterZ.HasValue)
            {
                return ComputePointSectionBoxMeters(fallbackCenterX.Value, fallbackCenterY.Value, fallbackCenterZ.Value);
            }

            loX -= paddingMeters;
            hiX += paddingMeters;
            loY -= paddingMeters;
            hiY += paddingMeters;
            loZ -= paddingMeters;
            hiZ += paddingMeters;

            EnsureMinAxisSpan(ref loX, ref hiX, minSpanMeters);
            EnsureMinAxisSpan(ref loY, ref hiY, minSpanMeters);
            EnsureMinAxisSpan(ref loZ, ref hiZ, minSpanMeters);

            return new[] { loX, loY, loZ, hiX, hiY, hiZ };
        }

        internal static IssueCameraPose BuildCameraPoseFromBcf(
            double posX,
            double posY,
            double posZ,
            double dirX,
            double dirY,
            double dirZ,
            double upX,
            double upY,
            double upZ,
            bool isPerspective,
            double fovDegrees,
            double viewToWorldScale)
        {
            if (!IssueCameraPose.IsFinite(posX) || !IssueCameraPose.IsFinite(posY) || !IssueCameraPose.IsFinite(posZ))
            {
                return null;
            }

            if (!TryNormalizeVector(dirX, dirY, dirZ, out var ndx, out var ndy, out var ndz)
                || !TryNormalizeVector(upX, upY, upZ, out var nux, out var nuy, out var nuz))
            {
                return null;
            }

            double clampedFov = IssueCameraPose.IsFinite(fovDegrees) && fovDegrees > 0
                ? Math.Max(10.0, Math.Min(120.0, fovDegrees))
                : 45.0;
            double validScale = IssueCameraPose.IsFinite(viewToWorldScale) && viewToWorldScale > 0
                ? viewToWorldScale
                : 1.0;

            var pose = new IssueCameraPose
            {
                IsPerspective = isPerspective,
                PosX = posX,
                PosY = posY,
                PosZ = posZ,
                DirX = ndx,
                DirY = ndy,
                DirZ = ndz,
                UpX = nux,
                UpY = nuy,
                UpZ = nuz,
                FieldOfViewDegrees = clampedFov,
                ViewToWorldScale = validScale
            };

            var focusBox = ComputePointSectionBoxMeters(
                posX + (ndx * 3.0),
                posY + (ndy * 3.0),
                posZ + (ndz * 3.0));
            ApplySectionBox(pose, focusBox);
            return pose.IsValid() ? pose.Clone() : null;
        }

        internal static bool TryParseElementIdText(string text, out long elementId)
        {
            elementId = 0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var cleaned = text.Trim();
            if (cleaned.StartsWith("#", StringComparison.Ordinal))
            {
                cleaned = cleaned.Substring(1).Trim();
            }

            if (cleaned.IndexOf(',') >= 0)
            {
                cleaned = cleaned.Replace(",", string.Empty);
            }

            return long.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out elementId)
                && elementId > 0;
        }

        internal static CoordinateSystemMode ResolveCoordinateMode(IssueDatabase database)
        {
            try
            {
                var settings = AppSettingsService.Load();
                if (database != null && settings?.OneDriveSyncBindings != null)
                {
                    var dbId = database.Owner?.DatabaseId.ToString("D") ?? string.Empty;
                    var hash = database.ModelKeyHash ?? string.Empty;
                    var binding = settings.OneDriveSyncBindings.FirstOrDefault(b =>
                        b != null
                        && ((dbId.Length > 0 && string.Equals(b.DatabaseId, dbId, StringComparison.OrdinalIgnoreCase))
                            || (hash.Length > 0 && string.Equals(b.ModelKeyHash, hash, StringComparison.OrdinalIgnoreCase))));
                    if (binding != null && Enum.IsDefined(typeof(CoordinateSystemMode), binding.CoordinateMode))
                    {
                        return binding.CoordinateMode;
                    }
                }
            }
            catch
            {
                // Fall back to Shared default when settings are unavailable.
            }

            return CoordinateSystemMode.Shared;
        }

        internal static bool TryConvertPointToMeters(
            Document document,
            double? x,
            double? y,
            double? z,
            out double? mx,
            out double? my,
            out double? mz)
        {
            mx = null;
            my = null;
            mz = null;

            if (!x.HasValue || !y.HasValue || !z.HasValue
                || !IssueCameraPose.IsFinite(x.Value)
                || !IssueCameraPose.IsFinite(y.Value)
                || !IssueCameraPose.IsFinite(z.Value))
            {
                return false;
            }

            try
            {
                var units = document != null && !document.IsClear ? document.Units : Units.Meters;
                var metersPerUnit = IssuePinOverlayStore.GetMetersPerUnit(units);
                mx = x.Value * metersPerUnit;
                my = y.Value * metersPerUnit;
                mz = z.Value * metersPerUnit;
                return IssueCameraPose.IsFinite(mx.Value)
                    && IssueCameraPose.IsFinite(my.Value)
                    && IssueCameraPose.IsFinite(mz.Value);
            }
            catch
            {
                mx = null;
                my = null;
                mz = null;
                return false;
            }
        }

        internal static IssueCameraPose ExtractCameraPose(
            Document document,
            Viewpoint viewpoint,
            double? pinMetersX = null,
            double? pinMetersY = null,
            double? pinMetersZ = null,
            BoundingBox3D preferredBounds = null)
        {
            Viewpoint ownedCopy = null;
            try
            {
                var vp = viewpoint;
                if (vp == null && document != null && !document.IsClear)
                {
                    if (document.ActiveView != null && !document.ActiveView.IsDisposed)
                    {
                        ownedCopy = document.ActiveView.CreateViewpointCopy();
                        vp = ownedCopy;
                    }
                    else if (document.CurrentViewpoint != null)
                    {
                        vp = document.CurrentViewpoint.ToViewpoint();
                    }
                }

                if (vp == null || vp.Position == null || vp.Rotation == null)
                {
                    return null;
                }

                var units = document != null && !document.IsClear ? document.Units : Units.Meters;
                var metersPerUnit = IssuePinOverlayStore.GetMetersPerUnit(units);

                double[] sectionBox = null;
                if (preferredBounds != null && !preferredBounds.IsEmpty
                    && preferredBounds.Min != null && preferredBounds.Max != null)
                {
                    sectionBox = ComputeBoundsSectionBoxMeters(
                        preferredBounds.Min.X,
                        preferredBounds.Min.Y,
                        preferredBounds.Min.Z,
                        preferredBounds.Max.X,
                        preferredBounds.Max.Y,
                        preferredBounds.Max.Z,
                        pinMetersX,
                        pinMetersY,
                        pinMetersZ,
                        metersPerUnit);
                }
                else if (pinMetersX.HasValue && pinMetersY.HasValue && pinMetersZ.HasValue)
                {
                    sectionBox = ComputePointSectionBoxMeters(pinMetersX.Value, pinMetersY.Value, pinMetersZ.Value, 3.0);
                }
                else if (IssuePinOverlayStore.TryComputeViewpointFocusPoint(vp, units, out var fx, out var fy, out var fz))
                {
                    sectionBox = ComputePointSectionBoxMeters(fx * metersPerUnit, fy * metersPerUnit, fz * metersPerUnit, 3.0);
                }

                bool isPersp = vp.Projection == ViewpointProjection.Perspective;
                double heightField = 0;
                try
                {
                    heightField = vp.HeightField;
                }
                catch
                {
                    heightField = isPersp ? (45.0 * Math.PI / 180.0) : (5.0 / metersPerUnit);
                }

                return BuildCameraPoseFromVectors(
                    vp.Position.X,
                    vp.Position.Y,
                    vp.Position.Z,
                    vp.Rotation.A,
                    vp.Rotation.B,
                    vp.Rotation.C,
                    vp.Rotation.D,
                    isPersp,
                    heightField,
                    metersPerUnit,
                    sectionBox);
            }
            catch
            {
                return null;
            }
            finally
            {
                ownedCopy?.Dispose();
            }
        }

        internal static IssueElementRef ExtractFromModelItem(ModelItem item, string role = "Primary")
        {
            if (item == null)
            {
                return null;
            }

            try
            {
                var liveItem = ResolveLiveDocumentItem(GetActiveDocumentSafe(), item) ?? item;
                ModelItem elementNode = null;
                ModelItem guidFallbackNode = null;
                long? resolvedElementId = null;
                string resolvedUniqueId = string.Empty;

                var current = liveItem;
                ModelItem leafFallbackNode = null;
                long? leafFallbackId = null;
                ModelItem collectionFallbackNode = null;
                long? collectionFallbackId = null;
                for (int hop = 0; hop < MaxAncestorHops && current != null; hop++, current = current.Parent)
                {
                    if (current.IsLayer || current.HasModel)
                    {
                        break;
                    }

                    var isCollection = string.Equals(current.ClassName, "LcRevitCollection", StringComparison.OrdinalIgnoreCase);
                    if (isCollection && elementNode != null)
                    {
                        // Reached Family Type / Family / Category container above the outermost element instance.
                        break;
                    }

                    var isInstanceNode = !isCollection && IsRevitElementInstanceNode(current);

                    // Priority 1: Outermost Revit Element Instance (LcRevitComposite / IsComposite / has Revit "Element" tab)
                    // below LcRevitCollection. Keep climbing if a nested sub-component sits under a parent LcRevitComposite.
                    if (isInstanceNode && TryReadRevitElementIdFromItem(current, out var instanceId))
                    {
                        elementNode = current;
                        resolvedElementId = instanceId;
                        resolvedUniqueId = ReadUniqueIdOrGuidFromItem(current);
                    }

                    if (!isCollection && leafFallbackNode == null
                        && TryReadRevitElementIdFromItem(current, out var leafId))
                    {
                        leafFallbackNode = current;
                        leafFallbackId = leafId;
                    }

                    if (isCollection && collectionFallbackNode == null
                        && TryReadRevitElementIdFromItem(current, out var colId))
                    {
                        collectionFallbackNode = current;
                        collectionFallbackId = colId;
                    }

                    if (guidFallbackNode == null)
                    {
                        var fallbackGuid = ReadUniqueIdOrGuidFromItem(current);
                        if (!string.IsNullOrWhiteSpace(fallbackGuid))
                        {
                            guidFallbackNode = current;
                            resolvedUniqueId = fallbackGuid;
                        }
                    }
                }

                // Some NWC hierarchies place the Element ID tab on a child beneath a composite/group node.
                if (elementNode == null && TryFindDescendantRevitElementId(liveItem, out var descendantNode, out var descendantId))
                {
                    elementNode = descendantNode;
                    resolvedElementId = descendantId;
                    var descendantUid = ReadUniqueIdOrGuidFromItem(descendantNode);
                    if (!string.IsNullOrWhiteSpace(descendantUid))
                    {
                        resolvedUniqueId = descendantUid;
                    }
                }

                if (elementNode == null && leafFallbackNode != null)
                {
                    elementNode = leafFallbackNode;
                    resolvedElementId = leafFallbackId;
                    var leafUid = ReadUniqueIdOrGuidFromItem(leafFallbackNode);
                    if (!string.IsNullOrWhiteSpace(leafUid))
                    {
                        resolvedUniqueId = leafUid;
                    }
                }

                if (elementNode == null && collectionFallbackNode != null)
                {
                    elementNode = collectionFallbackNode;
                    resolvedElementId = collectionFallbackId;
                    var colUid = ReadUniqueIdOrGuidFromItem(collectionFallbackNode);
                    if (!string.IsNullOrWhiteSpace(colUid))
                    {
                        resolvedUniqueId = colUid;
                    }
                }

                var targetNode = elementNode ?? guidFallbackNode;
                if (targetNode == null)
                {
                    return null;
                }

                if (string.IsNullOrWhiteSpace(resolvedUniqueId)
                    && targetNode.InstanceGuid != Guid.Empty)
                {
                    resolvedUniqueId = targetNode.InstanceGuid.ToString("D");
                }

                var sourceModelFile = FindSourceModelFile(targetNode);
                if (string.IsNullOrEmpty(sourceModelFile) && !ReferenceEquals(targetNode, liveItem))
                {
                    sourceModelFile = FindSourceModelFile(liveItem);
                }

                if (string.IsNullOrEmpty(sourceModelFile) && !ReferenceEquals(liveItem, item))
                {
                    sourceModelFile = FindSourceModelFile(item);
                }

                var categoryName = FindCategoryName(targetNode);
                var elementName = FindElementName(targetNode);

                var elementRef = new IssueElementRef
                {
                    Role = string.IsNullOrWhiteSpace(role) ? "Primary" : role.Trim(),
                    SourceModelFile = sourceModelFile,
                    RevitUniqueId = resolvedUniqueId,
                    RevitElementId = resolvedElementId,
                    CategoryName = categoryName,
                    ElementName = elementName
                };

                return elementRef.HasIdentity ? elementRef.Clone() : null;
            }
            catch
            {
                return null;
            }
        }

        private static Document GetActiveDocumentSafe()
        {
            try
            {
                var doc = Autodesk.Navisworks.Api.Application.ActiveDocument;
                return doc != null && !doc.IsClear ? doc : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsLiveDocumentItem(ModelItem item)
        {
            if (item == null)
            {
                return false;
            }

            try
            {
                foreach (var _ in item.PropertyCategories)
                {
                    break;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ClashResult items in Navisworks 2026/2027 can be detached snapshots whose PropertyCategories
        /// throw "Only valid for ModelItem in a document". Resolves them back to the live ModelItem
        /// inside document.Models so Element ID and Revit properties can be read cleanly.
        /// </summary>
        private static ModelItem ResolveLiveDocumentItem(Document document, ModelItem item)
        {
            if (item == null)
            {
                return null;
            }

            if (IsLiveDocumentItem(item))
            {
                return item;
            }

            if (document == null || document.IsClear)
            {
                return item;
            }

            // 1. Direct index path resolution
            try
            {
                var indexPath = document.Models.CreateIndexPath(item);
                if (indexPath != null && indexPath.Count > 0)
                {
                    var resolved = document.Models.ResolveIndexPath(indexPath);
                    if (IsLiveDocumentItem(resolved))
                    {
                        return resolved;
                    }
                }
            }
            catch
            {
            }

            // 2. Direct path-id resolution
            try
            {
                var pathId = document.Models.CreatePathId(item);
                if (pathId != null)
                {
                    var resolved = document.Models.ResolvePathId(pathId);
                    if (IsLiveDocumentItem(resolved))
                    {
                        return resolved;
                    }
                }
            }
            catch
            {
            }

            // 3. Fast ancestor-chain tree walk from document.Models.RootItems (matches DisplayName/ClassName + InstanceGuid)
            try
            {
                var chain = new List<ModelItem>();
                for (var cur = item; cur != null && chain.Count < MaxAncestorHops; cur = cur.Parent)
                {
                    chain.Add(cur);
                    if (cur.HasModel && !string.IsNullOrWhiteSpace(cur.DisplayName))
                    {
                        break;
                    }
                }

                if (chain.Count > 0)
                {
                    chain.Reverse();
                    var rootModel = chain[0];
                    var candidateRoots = new List<ModelItem>();
                    foreach (ModelItem docRoot in document.Models.RootItems)
                    {
                        if (docRoot == null) continue;
                        if (string.Equals(docRoot.DisplayName, rootModel.DisplayName, StringComparison.OrdinalIgnoreCase))
                        {
                            candidateRoots.Insert(0, docRoot);
                        }
                        else
                        {
                            candidateRoots.Add(docRoot);
                        }
                    }

                    foreach (var liveRoot in candidateRoots)
                    {
                        var walked = WalkChainFromLiveNode(liveRoot, chain, 1);
                        if (IsLiveDocumentItem(walked))
                        {
                            return walked;
                        }
                    }
                }
            }
            catch
            {
            }

            // 4. Fallback: Search by InstanceGuid (LcOaNodeGuid) on the item or nearest composite parent
            try
            {
                Guid targetGuid = Guid.Empty;
                for (var cur = item; cur != null; cur = cur.Parent)
                {
                    if (cur.IsLayer || cur.HasModel)
                    {
                        break;
                    }

                    if (cur.InstanceGuid != Guid.Empty)
                    {
                        targetGuid = cur.InstanceGuid;
                        break;
                    }
                }

                if (targetGuid != Guid.Empty)
                {
                    var search = new Search();
                    search.Selection.SelectAll();
                    search.SearchConditions.Add(
                        SearchCondition.HasPropertyByName("LcOaNode", "LcOaNodeGuid")
                            .EqualValue(VariantData.FromDisplayString(targetGuid.ToString("D"))));
                    var found = search.FindFirst(document, false);
                    if (IsLiveDocumentItem(found))
                    {
                        return found;
                    }
                }
            }
            catch
            {
            }

            return item;
        }

        private static ModelItem WalkChainFromLiveNode(ModelItem liveNode, List<ModelItem> chain, int stepIndex)
        {
            if (liveNode == null)
            {
                return null;
            }

            if (stepIndex >= chain.Count)
            {
                return liveNode;
            }

            var target = chain[stepIndex];
            var targetGuid = Guid.Empty;
            try { targetGuid = target.InstanceGuid; } catch { }
            var targetName = string.Empty;
            var targetClass = string.Empty;
            try { targetName = target.DisplayName ?? string.Empty; } catch { }
            try { targetClass = target.ClassName ?? string.Empty; } catch { }

            var nameAndClassMatches = new List<ModelItem>();
            var nameOnlyMatches = new List<ModelItem>();

            try
            {
                foreach (ModelItem child in liveNode.Children)
                {
                    if (child == null) continue;

                    if (targetGuid != Guid.Empty)
                    {
                        try
                        {
                            if (child.InstanceGuid == targetGuid)
                            {
                                var exact = WalkChainFromLiveNode(child, chain, stepIndex + 1);
                                if (exact != null)
                                {
                                    return exact;
                                }
                            }
                        }
                        catch
                        {
                        }
                    }

                    var cName = string.Empty;
                    var cClass = string.Empty;
                    try { cName = child.DisplayName ?? string.Empty; } catch { }
                    try { cClass = child.ClassName ?? string.Empty; } catch { }

                    if (string.Equals(cName, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(cClass, targetClass, StringComparison.OrdinalIgnoreCase))
                        {
                            nameAndClassMatches.Add(child);
                        }
                        else
                        {
                            nameOnlyMatches.Add(child);
                        }
                    }
                }
            }
            catch
            {
                return null;
            }

            // If target had a non-empty InstanceGuid and wasn't found among direct children, don't return a wrong sibling.
            if (targetGuid != Guid.Empty)
            {
                return null;
            }

            // Cap branching to avoid slow scans on huge sibling lists when walking without a GUID.
            var checkedCount = 0;
            foreach (var match in nameAndClassMatches)
            {
                if (++checkedCount > 8) break;
                var next = WalkChainFromLiveNode(match, chain, stepIndex + 1);
                if (next != null)
                {
                    return next;
                }
            }

            foreach (var match in nameOnlyMatches)
            {
                if (++checkedCount > 12) break;
                var next = WalkChainFromLiveNode(match, chain, stepIndex + 1);
                if (next != null)
                {
                    return next;
                }
            }

            return null;
        }

        internal static IReadOnlyList<IssueElementRef> ExtractFromModelItems(
            IEnumerable<ModelItem> items,
            string role = "Primary",
            int maxCount = 16)
        {
            if (items == null || maxCount <= 0)
            {
                return Array.Empty<IssueElementRef>();
            }

            var extracted = new List<IssueElementRef>();
            foreach (var item in items)
            {
                if (item == null)
                {
                    continue;
                }

                var elRef = ExtractFromModelItem(item, role);
                if (elRef != null)
                {
                    extracted.Add(elRef);
                    if (extracted.Count >= maxCount * 2)
                    {
                        // Normalize will deduplicate geometry sub-pieces sharing the same Revit element.
                        var norm = SpatialMetadataSerializer.NormalizeElementRefs(extracted, maxCount);
                        if (norm.Count >= maxCount)
                        {
                            return norm;
                        }
                    }
                }
            }

            return SpatialMetadataSerializer.NormalizeElementRefs(extracted, maxCount);
        }

        internal static IReadOnlyList<IssueElementRef> ExtractFromClashResult(IClashResult clash)
        {
            if (clash == null)
            {
                return Array.Empty<IssueElementRef>();
            }

            try
            {
                var sideA = new ModelItemCollection();
                var sideB = new ModelItemCollection();
                CollectClashSideCandidates(clash, isFirstSide: true, sideA);
                CollectClashSideCandidates(clash, isFirstSide: false, sideB);

                if (sideA.Count == 0 && sideB.Count == 0)
                {
                    ClashHighlightService.CollectClashSides(clash, out sideA, out sideB);
                }

                var refs = new List<IssueElementRef>();
                if (sideA != null && sideA.Count > 0)
                {
                    refs.AddRange(PreferNumericElementRefs(ExtractFromModelItems(sideA, "ClashA", 16)));
                }

                if (sideB != null && sideB.Count > 0)
                {
                    refs.AddRange(PreferNumericElementRefs(ExtractFromModelItems(sideB, "ClashB", 16)));
                }

                var normalized = SpatialMetadataSerializer.NormalizeElementRefs(refs, 32);
                if (!normalized.Any(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0))
                {
                    TryWriteClashElementDiagnostics(clash, sideA, sideB, normalized);
                }

                return normalized;
            }
            catch
            {
                return Array.Empty<IssueElementRef>();
            }
        }

        private static void TryWriteClashElementDiagnostics(
            IClashResult clash,
            ModelItemCollection sideA,
            ModelItemCollection sideB,
            IReadOnlyList<IssueElementRef> extracted)
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMIssueManager");
                Directory.CreateDirectory(dir);
                var logPath = Path.Combine(dir, "spatial-extract-diag.log");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Clash='{clash?.DisplayName}' Extracted={extracted?.Count ?? 0}");
                DumpSideDiagnostics(sb, "SideA", sideA);
                DumpSideDiagnostics(sb, "SideB", sideB);
                File.WriteAllText(logPath, sb.ToString());
            }
            catch
            {
            }
        }

        private static void DumpSideDiagnostics(System.Text.StringBuilder sb, string label, ModelItemCollection items)
        {
            sb.AppendLine($"  {label}: count={items?.Count ?? 0}");
            if (items == null) return;
            int idx = 0;
            foreach (ModelItem item in items)
            {
                if (item == null || idx >= 3) break;
                sb.AppendLine($"    Item[{idx}]: Display='{item.DisplayName}' Class='{item.ClassName}/{item.ClassDisplayName}' IsLayer={item.IsLayer} IsComp={item.IsComposite} HasModel={item.HasModel} Guid={item.InstanceGuid}");
                var cur = item;
                for (int hop = 0; hop < 8 && cur != null; hop++, cur = cur.Parent)
                {
                    sb.Append($"      Hop[{hop}] '{cur.DisplayName}' (Class='{cur.ClassName}', IsLayer={cur.IsLayer}, HasModel={cur.HasModel}): ");
                    try
                    {
                        var catSummaries = new List<string>();
                        foreach (var cat in cur.PropertyCategories)
                        {
                            if (cat == null) continue;
                            var propSummaries = new List<string>();
                            try
                            {
                                foreach (var p in cat.Properties)
                                {
                                    if (p == null) continue;
                                    var valStr = p.Value == null ? "null" : $"{p.Value.DataType}:'{p.Value}'";
                                    if (propSummaries.Count < 6)
                                    {
                                        propSummaries.Add($"{p.Name}/{p.DisplayName}={valStr}");
                                    }
                                }
                            }
                            catch { }
                            catSummaries.Add($"[{cat.Name}/{cat.DisplayName}: {string.Join(", ", propSummaries)}]");
                        }
                        sb.AppendLine(string.Join(" ; ", catSummaries));
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine("ERR:" + ex.Message);
                    }
                }
                idx++;
            }
        }

        internal static IReadOnlyList<IssueElementRef> PreferNumericElementRefs(IReadOnlyList<IssueElementRef> refs)
        {
            if (refs == null || refs.Count == 0)
            {
                return Array.Empty<IssueElementRef>();
            }

            var withElementIds = refs
                .Where(r => r != null && r.RevitElementId.HasValue && r.RevitElementId.Value > 0)
                .ToList();
            return withElementIds.Count > 0 ? withElementIds : refs;
        }

        private static void CollectClashSideCandidates(
            IClashResult clash,
            bool isFirstSide,
            ModelItemCollection target)
        {
            if (clash == null || target == null)
            {
                return;
            }

            var seen = new HashSet<ModelItem>(target);

            void TryAdd(ModelItem item)
            {
                if (item != null && seen.Add(item))
                {
                    target.Add(item);
                }
            }

            void TryAddRange(ModelItemCollection col)
            {
                if (col == null)
                {
                    return;
                }

                foreach (ModelItem item in col)
                {
                    TryAdd(item);
                }
            }

            // Collect raw selection items first (closest to the exact clashing Revit element),
            // then composite selections and explicit Item1/Item2 properties.
            try { TryAddRange(isFirstSide ? clash.Selection1 : clash.Selection2); } catch { }
            try { TryAddRange(isFirstSide ? clash.CompositeItemSelection1 : clash.CompositeItemSelection2); } catch { }

            if (clash is ClashResult single)
            {
                try { TryAdd(isFirstSide ? single.Item1 : single.Item2); } catch { }
                try { TryAdd(isFirstSide ? single.CompositeItem1 : single.CompositeItem2); } catch { }
                return;
            }

            if (clash is ClashResultGroup group)
            {
                try
                {
                    if (group.RepresentativeResult != null)
                    {
                        CollectClashSideCandidates(group.RepresentativeResult, isFirstSide, target);
                    }
                }
                catch
                {
                }

                if (group.Children != null)
                {
                    foreach (SavedItem child in group.Children)
                    {
                        if (child is IClashResult childClash)
                        {
                            CollectClashSideCandidates(childClash, isFirstSide, target);
                        }
                    }
                }
            }
        }

        private static bool TryFindDescendantRevitElementId(
            ModelItem root,
            out ModelItem matchedNode,
            out long elementId)
        {
            matchedNode = null;
            elementId = 0;
            if (root == null)
            {
                return false;
            }

            try
            {
                var queue = new Queue<ModelItem>();
                foreach (ModelItem child in root.Children)
                {
                    if (child != null)
                    {
                        queue.Enqueue(child);
                    }
                }

                var inspected = 0;
                while (queue.Count > 0 && inspected < MaxDescendantInspectCount)
                {
                    var node = queue.Dequeue();
                    inspected++;

                    if (TryReadRevitElementIdFromItem(node, out var candidateId))
                    {
                        matchedNode = node;
                        elementId = candidateId;
                        return true;
                    }

                    try
                    {
                        foreach (ModelItem grandChild in node.Children)
                        {
                            if (grandChild != null && inspected + queue.Count < MaxDescendantInspectCount)
                            {
                                queue.Enqueue(grandChild);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static bool IsRevitElementInstanceNode(ModelItem item)
        {
            if (item == null)
            {
                return false;
            }

            try
            {
                if (item.IsComposite
                    || string.Equals(item.ClassName, "LcRevitComposite", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
            }

            try
            {
                foreach (var cat in item.PropertyCategories)
                {
                    if (cat == null) continue;
                    var catName = cat.Name ?? string.Empty;
                    var catDisplay = cat.DisplayName ?? string.Empty;
                    if (string.Equals(catName, "LcRevitData_Element", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Element", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static bool TryReadRevitElementIdFromItem(ModelItem item, out long elementId)
        {
            elementId = 0;
            if (item == null)
            {
                return false;
            }

            long elementTabFallbackId = 0;
            long otherTabFallbackId = 0;

            try
            {
                foreach (var cat in item.PropertyCategories)
                {
                    if (cat == null)
                    {
                        continue;
                    }

                    string catName;
                    string catDisplay;
                    string catCombinedName = string.Empty;
                    string catCombinedDisplay = string.Empty;
                    try
                    {
                        catName = cat.Name ?? string.Empty;
                        catDisplay = cat.DisplayName ?? string.Empty;
                        catCombinedName = cat.CombinedName?.Name ?? string.Empty;
                        catCombinedDisplay = cat.CombinedName?.DisplayName ?? string.Empty;
                    }
                    catch
                    {
                        continue;
                    }

                    // Critical guard: Exclude referenced-object Revit tabs (Type, Material, Level, Phase, Rebar Cover, Reference Plane)
                    // because their "Id" property holds the Material/Type/Level/Phase ElementId (e.g. Structural Material #3239044),
                    // NOT the host element's own Element ID (e.g. #3068584).
                    if (string.Equals(catName, "LcRevitData_Type", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Type", StringComparison.OrdinalIgnoreCase)
                        || catName.IndexOf("Material", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Material", StringComparison.OrdinalIgnoreCase) >= 0
                        || catName.IndexOf("Level", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Level", StringComparison.OrdinalIgnoreCase) >= 0
                        || catName.IndexOf("Phase", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Phase", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Reference", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Rebar Cover", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    bool isRevitIdCategory =
                        string.Equals(catName, "LcRevitId", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Element ID", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catCombinedName, "LcRevitId", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catCombinedDisplay, "Element ID", StringComparison.OrdinalIgnoreCase)
                        || catName.IndexOf("ElementId", StringComparison.OrdinalIgnoreCase) >= 0
                        || catName.IndexOf("LcOaNat64Attribute", StringComparison.OrdinalIgnoreCase) >= 0
                        || catDisplay.IndexOf("Element ID", StringComparison.OrdinalIgnoreCase) >= 0;

                    bool isRevitElementCategory =
                        string.Equals(catName, "LcRevitData_Element", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Element", StringComparison.OrdinalIgnoreCase);

                    DataPropertyCollection props;
                    try
                    {
                        props = cat.Properties;
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var prop in props)
                    {
                        if (prop == null)
                        {
                            continue;
                        }

                        try
                        {
                            if (prop.Value == null || prop.Value.IsNone)
                            {
                                continue;
                            }

                            var pName = prop.Name ?? string.Empty;
                            var pDisplay = prop.DisplayName ?? string.Empty;

                            if (isRevitIdCategory)
                            {
                                // Tier 1 (authoritative): Dedicated "Element ID" (LcRevitId) tab -> return immediately.
                                if (TryReadPositiveLongVariant(prop.Value, out elementId))
                                {
                                    return true;
                                }
                            }
                            else if (isRevitElementCategory)
                            {
                                // Tier 2: "Element" (LcRevitData_Element) tab -> keep as fallback until all tabs are scanned.
                                if (elementTabFallbackId <= 0
                                    && (MatchesAny(pName, "Id", "Element ID", "ElementId", "LcRevitPropertyElementId", "LcOaNat64AttributeValue")
                                        || MatchesAny(pDisplay, "Id", "Element ID", "ElementId"))
                                    && TryReadPositiveLongVariant(prop.Value, out var elTabId))
                                {
                                    elementTabFallbackId = elTabId;
                                }
                            }
                            else if (otherTabFallbackId <= 0
                                && (MatchesAny(pName, "Element ID", "ElementId", "LcRevitPropertyElementId", "LcOaNat64AttributeValue")
                                    || MatchesAny(pDisplay, "Element ID", "ElementId"))
                                && TryReadPositiveLongVariant(prop.Value, out var otherId))
                            {
                                // Tier 3: Explicit Element ID property on another tab -> lowest priority fallback.
                                otherTabFallbackId = otherId;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }

            if (elementTabFallbackId > 0)
            {
                elementId = elementTabFallbackId;
                return true;
            }

            if (otherTabFallbackId > 0)
            {
                elementId = otherTabFallbackId;
                return true;
            }

            elementId = 0;
            return false;
        }

        private static string ReadUniqueIdOrGuidFromItem(ModelItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            string preferredUniqueId = string.Empty;
            string fallbackGuid = string.Empty;

            try
            {
                foreach (var cat in item.PropertyCategories)
                {
                    if (cat == null)
                    {
                        continue;
                    }

                    var catName = cat.Name ?? string.Empty;
                    if (string.Equals(catName, "LcRevitData_Type", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var prop in cat.Properties)
                    {
                        if (prop == null || prop.Value == null || prop.Value.IsNone)
                        {
                            continue;
                        }

                        var pName = prop.Name ?? string.Empty;
                        var pDisplay = prop.DisplayName ?? string.Empty;

                        if (string.IsNullOrEmpty(preferredUniqueId)
                            && (MatchesAny(pName, "UniqueId", "Unique Id", "LcRevitPropertyUniqueId")
                                || MatchesAny(pDisplay, "UniqueId", "Unique Id")))
                        {
                            var text = ReadVariantText(prop.Value).Trim();
                            if (!string.IsNullOrEmpty(text))
                            {
                                preferredUniqueId = text;
                            }
                        }
                        else if (string.IsNullOrEmpty(fallbackGuid)
                            && (MatchesAny(pName, "GUID", "Guid", "LcOaNodeGuid")
                                || MatchesAny(pDisplay, "GUID", "Guid")))
                        {
                            var text = ReadVariantText(prop.Value).Trim();
                            if (!string.IsNullOrEmpty(text)
                                && (!Guid.TryParse(text, out var g) || g != Guid.Empty))
                            {
                                fallbackGuid = text;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore category inspection failures.
            }

            if (!string.IsNullOrEmpty(preferredUniqueId))
            {
                return preferredUniqueId;
            }

            if (!string.IsNullOrEmpty(fallbackGuid))
            {
                return fallbackGuid;
            }

            try
            {
                if (item.InstanceGuid != Guid.Empty)
                {
                    return item.InstanceGuid.ToString("D");
                }
            }
            catch
            {
                // Ignore InstanceGuid read failures.
            }

            return string.Empty;
        }

        private static string FindSourceModelFile(ModelItem item)
        {
            for (var current = item; current != null;)
            {
                try
                {
                    if (current.HasModel && current.Model != null)
                    {
                        var candidate = !string.IsNullOrWhiteSpace(current.Model.SourceFileName)
                            ? current.Model.SourceFileName
                            : current.Model.FileName;
                        var fileName = ExtractFileNameSafe(candidate);
                        if (!string.IsNullOrEmpty(fileName))
                        {
                            return fileName;
                        }
                    }
                }
                catch
                {
                }

                try
                {
                    foreach (var cat in current.PropertyCategories)
                    {
                        if (cat == null)
                        {
                            continue;
                        }

                        if (string.Equals(cat.Name, "LcOaNode", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cat.DisplayName, "Item", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var prop in cat.Properties)
                            {
                                if (prop == null || prop.Value == null || prop.Value.IsNone)
                                {
                                    continue;
                                }

                                if (MatchesAny(prop.Name, "Source File", "SourceFile")
                                    || MatchesAny(prop.DisplayName, "Source File"))
                                {
                                    var text = ReadVariantText(prop.Value);
                                    var fileName = ExtractFileNameSafe(text);
                                    if (!string.IsNullOrEmpty(fileName)
                                        && HasSupportedModelExtension(fileName))
                                    {
                                        return fileName;
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                }

                try
                {
                    current = current.Parent;
                }
                catch
                {
                    break;
                }
            }

            return string.Empty;
        }

        private static bool HasSupportedModelExtension(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return false;
            }

            try
            {
                var ext = Path.GetExtension(fileName);
                return MatchesAny(ext, ".rvt", ".rfa", ".nwc", ".nwd", ".nwf", ".ifc", ".dwg", ".dxf", ".dgn", ".skp", ".fbx");
            }
            catch
            {
                return false;
            }
        }

        private static string FindCategoryName(ModelItem targetNode)
        {
            try
            {
                foreach (var cat in targetNode.PropertyCategories)
                {
                    if (cat == null)
                    {
                        continue;
                    }

                    if (string.Equals(cat.Name, "LcRevitData_Element", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(cat.DisplayName, "Element", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var prop in cat.Properties)
                        {
                            if (prop == null || prop.Value == null || prop.Value.IsNone)
                            {
                                continue;
                            }

                            if (MatchesAny(prop.Name, "Category", "LcRevitPropertyCategory")
                                || MatchesAny(prop.DisplayName, "Category"))
                            {
                                var val = ReadVariantText(prop.Value).Trim();
                                if (!string.IsNullOrEmpty(val))
                                {
                                    return val;
                                }
                            }
                        }
                    }
                }

                ModelItem lastCollectionBelowLayer = null;
                for (var ancestor = targetNode.Parent; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (string.Equals(ancestor.ClassName, "LcRevitCategory", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = (ancestor.DisplayName ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(label) && label.IndexOf('.') < 0)
                        {
                            return label;
                        }
                    }

                    if (ancestor.IsLayer)
                    {
                        if (lastCollectionBelowLayer != null)
                        {
                            var catLabel = (lastCollectionBelowLayer.DisplayName ?? string.Empty).Trim();
                            if (!string.IsNullOrEmpty(catLabel) && catLabel.IndexOf('.') < 0)
                            {
                                return catLabel;
                            }
                        }

                        var layerLabel = (ancestor.DisplayName ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(layerLabel) && layerLabel.IndexOf('.') < 0)
                        {
                            return layerLabel;
                        }
                    }

                    if (string.Equals(ancestor.ClassName, "LcRevitCollection", StringComparison.OrdinalIgnoreCase))
                    {
                        lastCollectionBelowLayer = ancestor;
                    }
                }

                var classDisplay = (targetNode.ClassDisplayName ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(classDisplay)
                    && !MatchesAny(classDisplay, "Geometry", "Composite", "File", "Document", "Layer", "Group", "Collection", "Insert"))
                {
                    return classDisplay;
                }
            }
            catch
            {
                // Ignore category inspection failure.
            }

            return string.Empty;
        }

        private static string FindElementName(ModelItem targetNode)
        {
            try
            {
                string typeFallback = string.Empty;
                foreach (var cat in targetNode.PropertyCategories)
                {
                    if (cat == null)
                    {
                        continue;
                    }

                    if (string.Equals(cat.Name, "LcRevitData_Element", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(cat.DisplayName, "Element", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var prop in cat.Properties)
                        {
                            if (prop == null || prop.Value == null || prop.Value.IsNone)
                            {
                                continue;
                            }

                            if (MatchesAny(prop.Name, "Name", "LcOaSceneBaseUserName")
                                || MatchesAny(prop.DisplayName, "Name"))
                            {
                                var text = ReadVariantText(prop.Value).Trim();
                                if (!string.IsNullOrEmpty(text))
                                {
                                    return Truncate(text, MaxElementNameLength);
                                }
                            }
                            else if (string.IsNullOrEmpty(typeFallback)
                                && (MatchesAny(prop.Name, "Type") || MatchesAny(prop.DisplayName, "Type")))
                            {
                                typeFallback = ReadVariantText(prop.Value).Trim();
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(typeFallback))
                {
                    return Truncate(typeFallback, MaxElementNameLength);
                }

                var displayName = (targetNode.DisplayName ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(displayName))
                {
                    return Truncate(displayName, MaxElementNameLength);
                }
            }
            catch
            {
                // Ignore element name inspection failure.
            }

            return string.Empty;
        }

        private static bool TryReadPositiveLongVariant(VariantData value, out long result)
        {
            result = 0;
            try
            {
                switch (value.DataType)
                {
                    case VariantDataType.Int32:
                        result = value.ToInt32();
                        return result > 0;
                    case VariantDataType.Int64:
                        result = value.ToInt64();
                        return result > 0;
                    case VariantDataType.Nat32:
                        result = value.ToNat32();
                        return result > 0;
                    case VariantDataType.Nat64:
                        var nat = value.ToNat64();
                        if (nat > 0 && nat <= long.MaxValue)
                        {
                            result = (long)nat;
                            return true;
                        }
                        return false;
                    case VariantDataType.DisplayString:
                        return TryParseElementIdText(value.ToDisplayString(), out result);
                    case VariantDataType.IdentifierString:
                        return TryParseElementIdText(value.ToIdentifierString(), out result);
                    case VariantDataType.NamedConstant:
                        var nc = value.ToNamedConstant();
                        return TryParseElementIdText(nc.DisplayName, out result)
                            || TryParseElementIdText(nc.Name, out result);
                    case VariantDataType.Double:
                    case VariantDataType.DoubleLength:
                    case VariantDataType.DoubleArea:
                    case VariantDataType.DoubleVolume:
                    case VariantDataType.DoubleAngle:
                        var d = value.ToAnyDouble();
                        if (IssueCameraPose.IsFinite(d) && d > 0 && Math.Abs(d - Math.Round(d)) < 1e-6)
                        {
                            result = (long)Math.Round(d);
                            return result > 0;
                        }
                        return false;
                    default:
                        return TryParseElementIdText(value.ToString(), out result);
                }
            }
            catch
            {
                result = 0;
                return false;
            }
        }

        private static string ReadVariantText(VariantData value)
        {
            if (value == null || value.IsNone)
            {
                return string.Empty;
            }

            try
            {
                switch (value.DataType)
                {
                    case VariantDataType.DisplayString:
                        return value.ToDisplayString() ?? string.Empty;
                    case VariantDataType.IdentifierString:
                        return value.ToIdentifierString() ?? string.Empty;
                    case VariantDataType.NamedConstant:
                        var nc = value.ToNamedConstant();
                        return string.IsNullOrWhiteSpace(nc.DisplayName) ? (nc.Name ?? string.Empty) : nc.DisplayName;
                    case VariantDataType.Int32:
                        return value.ToInt32().ToString(CultureInfo.InvariantCulture);
                    case VariantDataType.Int64:
                        return value.ToInt64().ToString(CultureInfo.InvariantCulture);
                    case VariantDataType.Nat32:
                        return value.ToNat32().ToString(CultureInfo.InvariantCulture);
                    case VariantDataType.Nat64:
                        return value.ToNat64().ToString(CultureInfo.InvariantCulture);
                    default:
                        return string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool MatchesAny(string value, params string[] candidates)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value.Trim();
            foreach (var candidate in candidates)
            {
                if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ExtractFileNameSafe(string pathOrName)
        {
            if (string.IsNullOrWhiteSpace(pathOrName))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFileName(pathOrName.Trim()) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string Truncate(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, maxLength).TrimEnd();
        }

        private static bool TryNormalizeVector(
            double x,
            double y,
            double z,
            out double nx,
            out double ny,
            out double nz)
        {
            nx = ny = nz = 0;
            if (!IssueCameraPose.IsFinite(x) || !IssueCameraPose.IsFinite(y) || !IssueCameraPose.IsFinite(z))
            {
                return false;
            }

            double lenSq = (x * x) + (y * y) + (z * z);
            if (lenSq < 1e-12 || !IssueCameraPose.IsFinite(lenSq))
            {
                return false;
            }

            double invLen = 1.0 / Math.Sqrt(lenSq);
            nx = x * invLen;
            ny = y * invLen;
            nz = z * invLen;
            return IssueCameraPose.IsFinite(nx) && IssueCameraPose.IsFinite(ny) && IssueCameraPose.IsFinite(nz);
        }

        private static void EnsureMinAxisSpan(ref double minVal, ref double maxVal, double minSpanMeters)
        {
            double span = maxVal - minVal;
            if (span < minSpanMeters)
            {
                double halfPad = (minSpanMeters - span) * 0.5;
                minVal -= halfPad;
                maxVal += halfPad;
            }
        }

        private static void ApplySectionBox(IssueCameraPose pose, double[] box)
        {
            if (pose == null || box == null || box.Length != 6)
            {
                return;
            }

            for (int i = 0; i < 6; i++)
            {
                if (!IssueCameraPose.IsFinite(box[i]))
                {
                    return;
                }
            }

            pose.SectionBoxMinX = Math.Min(box[0], box[3]);
            pose.SectionBoxMinY = Math.Min(box[1], box[4]);
            pose.SectionBoxMinZ = Math.Min(box[2], box[5]);
            pose.SectionBoxMaxX = Math.Max(box[0], box[3]);
            pose.SectionBoxMaxY = Math.Max(box[1], box[4]);
            pose.SectionBoxMaxZ = Math.Max(box[2], box[5]);
        }
    }
}
