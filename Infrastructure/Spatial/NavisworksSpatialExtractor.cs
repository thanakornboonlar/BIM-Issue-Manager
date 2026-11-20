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
        private const int MaxAncestorHops = 12;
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
                    sectionBox = ComputePointSectionBoxMeters(pinMetersX.Value, pinMetersY.Value, pinMetersZ.Value);
                }
                else if (IssuePinOverlayStore.TryComputeViewpointFocusPoint(vp, units, out var fx, out var fy, out var fz))
                {
                    sectionBox = ComputePointSectionBoxMeters(fx * metersPerUnit, fy * metersPerUnit, fz * metersPerUnit);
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
                ModelItem elementNode = null;
                ModelItem guidFallbackNode = null;
                long? resolvedElementId = null;
                string resolvedUniqueId = string.Empty;

                var current = item;
                for (int hop = 0; hop < MaxAncestorHops && current != null; hop++, current = current.Parent)
                {
                    // Stop walking before crossing into another file's root if it is strictly a file wrapper without Revit ID.
                    if (TryReadRevitElementIdFromItem(current, out var candidateId))
                    {
                        elementNode = current;
                        resolvedElementId = candidateId;
                        resolvedUniqueId = ReadUniqueIdOrGuidFromItem(current);
                        break;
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

                var sourceModelFile = FindSourceModelFile(item);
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
                ClashHighlightService.CollectClashSides(clash, out var sideA, out var sideB);
                var refs = new List<IssueElementRef>();
                if (sideA != null && sideA.Count > 0)
                {
                    refs.AddRange(ExtractFromModelItems(sideA, "ClashA", 16));
                }

                if (sideB != null && sideB.Count > 0)
                {
                    refs.AddRange(ExtractFromModelItems(sideB, "ClashB", 16));
                }

                return SpatialMetadataSerializer.NormalizeElementRefs(refs, 32);
            }
            catch
            {
                return Array.Empty<IssueElementRef>();
            }
        }

        private static bool TryReadRevitElementIdFromItem(ModelItem item, out long elementId)
        {
            elementId = 0;
            if (item == null)
            {
                return false;
            }

            try
            {
                foreach (var cat in item.PropertyCategories)
                {
                    if (cat == null)
                    {
                        continue;
                    }

                    var catName = cat.Name ?? string.Empty;
                    var catDisplay = cat.DisplayName ?? string.Empty;

                    // Critical guard: LcRevitData_Type ("Type") carries the Family Type Id, NOT the Element Id.
                    if (string.Equals(catName, "LcRevitData_Type", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Type", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    bool isRevitIdCategory =
                        string.Equals(catName, "LcRevitId", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Element ID", StringComparison.OrdinalIgnoreCase);

                    bool isRevitElementCategory =
                        string.Equals(catName, "LcRevitData_Element", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(catDisplay, "Element", StringComparison.OrdinalIgnoreCase);

                    bool isOtherRevitCategory =
                        !isRevitIdCategory
                        && !isRevitElementCategory
                        && (catName.IndexOf("Revit", StringComparison.OrdinalIgnoreCase) >= 0
                            || catDisplay.IndexOf("Revit", StringComparison.OrdinalIgnoreCase) >= 0)
                        && catName.IndexOf("Type", StringComparison.OrdinalIgnoreCase) < 0
                        && catDisplay.IndexOf("Type", StringComparison.OrdinalIgnoreCase) < 0;

                    if (!isRevitIdCategory && !isRevitElementCategory && !isOtherRevitCategory)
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

                        bool nameMatches;
                        if (isRevitIdCategory)
                        {
                            nameMatches =
                                MatchesAny(pName, "Value", "Id", "Element ID", "LcOaNat64AttributeValue", "LcRevitPropertyElementId")
                                || MatchesAny(pDisplay, "Value", "Id", "Element ID");
                        }
                        else
                        {
                            nameMatches =
                                MatchesAny(pName, "Id", "Element ID", "ElementId", "LcRevitPropertyElementId")
                                || MatchesAny(pDisplay, "Id", "Element ID", "ElementId");
                        }

                        if (!nameMatches)
                        {
                            continue;
                        }

                        if (TryReadPositiveLongVariant(prop.Value, out elementId))
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
                elementId = 0;
            }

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
            try
            {
                for (var current = item; current != null; current = current.Parent)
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

                                if (MatchesAny(prop.Name, "Source File", "LcOaSceneBaseUserName", "SourceFile")
                                    || MatchesAny(prop.DisplayName, "Source File"))
                                {
                                    var text = ReadVariantText(prop.Value);
                                    var fileName = ExtractFileNameSafe(text);
                                    if (!string.IsNullOrEmpty(fileName)
                                        && fileName.IndexOf('.') >= 0)
                                    {
                                        return fileName;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore source file lookup failure.
            }

            return string.Empty;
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

                for (var ancestor = targetNode.Parent; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (string.Equals(ancestor.ClassName, "LcRevitCategory", StringComparison.OrdinalIgnoreCase)
                        || ancestor.IsLayer)
                    {
                        var label = (ancestor.DisplayName ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(label) && label.IndexOf('.') < 0)
                        {
                            return label;
                        }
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
                        return false;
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
