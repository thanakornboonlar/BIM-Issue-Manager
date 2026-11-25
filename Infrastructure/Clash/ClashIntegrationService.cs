using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Media;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using Autodesk.Navisworks.Api.Interop;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    internal enum ClashGroupingMode
    {
        GroupsAndUngrouped = 0,
        GroupsOnly = 1,
        AllIndividualClashes = 2
    }

    /// <summary>
    /// Shared service for reading Navisworks Clash Detective tests, groups, and results,
    /// extracting level/grid location data, and converting clashes into issues with snapshots and viewpoints.
    /// </summary>
    internal static class ClashIntegrationService
    {
        internal static IList<ClashTest> GetClashTests(Document document)
        {
            var results = new List<ClashTest>();
            if (document == null)
            {
                return results;
            }

            var clashDocument = document.Clash as DocumentClash;
            var testsRoot = clashDocument?.TestsData?.Value?.TestsRoot;
            if (testsRoot == null)
            {
                return results;
            }

            CollectClashTests(testsRoot, results);
            return results;
        }

        private static void CollectClashTests(GroupItem folder, IList<ClashTest> results)
        {
            if (folder == null)
            {
                return;
            }

            foreach (SavedItem item in folder.Children)
            {
                if (item is ClashTest test)
                {
                    results.Add(test);
                }
                else if (item is GroupItem childFolder)
                {
                    CollectClashTests(childFolder, results);
                }
            }
        }

        internal static ClashTest FindContainingTest(SavedItem item)
        {
            var parent = item == null ? null : item.Parent;
            while (parent != null)
            {
                if (parent is ClashTest test)
                {
                    return test;
                }

                parent = parent.Parent;
            }

            return null;
        }

        internal static string BuildSourceReference(ClashTest test, SavedItem item)
        {
            if (test == null)
            {
                throw new ArgumentNullException(nameof(test));
            }

            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }

            return SourceIdentity.Clash(test.Guid, item.Guid, item is ClashResultGroup);
        }

        internal static string BuildLegacyClashReference(ClashTest test, SavedItem item)
        {
            return SourceIdentity.Clash(test.Guid, item.Guid, false);
        }

        internal static HashSet<string> GetExistingClashReferences(IssueDatabase database)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (database == null)
            {
                return existing;
            }

            var allIssues = database.GetAll();
            var pending = database.GetPendingClashImports();
            foreach (var issue in allIssues)
            {
                if (issue.SourceType == IssueSourceType.Clash
                    && !string.IsNullOrWhiteSpace(issue.SourceReference) && !pending.Contains(issue.Id))
                {
                    existing.Add(issue.SourceReference);
                }
            }

            return existing;
        }

        internal static IList<ClashImportCandidate> LoadCandidates(
            Document document,
            IssueDatabase database,
            Guid? filterTestGuid,
            ClashGroupingMode groupingMode)
        {
            var candidates = new List<ClashImportCandidate>();
            if (document == null)
            {
                return candidates;
            }

            var tests = GetClashTests(document);
            var existingRefs = GetExistingClashReferences(database);

            foreach (var test in tests)
            {
                if (filterTestGuid.HasValue
                    && filterTestGuid.Value != Guid.Empty
                    && test.Guid != filterTestGuid.Value)
                {
                    continue;
                }

                if (test.Guid == Guid.Empty)
                {
                    continue;
                }

                var items = CollectTestItems(test, groupingMode);
                foreach (var savedItem in items)
                {
                    if (savedItem.Guid == Guid.Empty)
                    {
                        continue;
                    }

                    var clashResult = savedItem as IClashResult;
                    if (clashResult == null)
                    {
                        continue;
                    }

                    var group = savedItem as ClashResultGroup;
                    var isGroup = group != null;
                    var childCount = isGroup ? CountGroupClashes(group) : 0;

                    var sourceRef = BuildSourceReference(test, savedItem);
                    var legacyRef = BuildLegacyClashReference(test, savedItem);
                    var isAlreadyImported = existingRefs.Contains(sourceRef)
                        || (isGroup && existingRefs.Contains(legacyRef));

                    var level = string.Empty;
                    var location = string.Empty;
                    var errors = new List<string>();
                    GetClashGridData(document, clashResult, out level, out location, errors);

                    var assignee = clashResult.AssignedTo != null && clashResult.AssignedTo.Assigned
                        ? (clashResult.AssignedTo.DisplayName ?? string.Empty).Trim()
                        : string.Empty;

                    var title = string.IsNullOrWhiteSpace(savedItem.DisplayName)
                        ? (isGroup ? "Clash group" : "Clash issue")
                        : savedItem.DisplayName.Trim();

                    var description = BuildClashDescription(test, clashResult, isGroup, childCount);
                    ResolveIssueTypeAndSubtype(test, out var clashIssueType, out var clashIssueSubtype);

                    candidates.Add(new ClashImportCandidate(
                        test.Guid,
                        string.IsNullOrWhiteSpace(test.DisplayName) ? "Clash Test" : test.DisplayName.Trim(),
                        savedItem.Guid,
                        isGroup,
                        childCount,
                        title,
                        description,
                        clashResult.Status,
                        assignee,
                        clashResult.Distance,
                        level,
                        location,
                        sourceRef,
                        isAlreadyImported,
                        clashResult,
                        clashIssueType,
                        clashIssueSubtype));
                }
            }

            return candidates;
        }

        private static IList<SavedItem> CollectTestItems(ClashTest test, ClashGroupingMode groupingMode)
        {
            var items = new List<SavedItem>();
            foreach (SavedItem child in test.Children)
            {
                if (child is ClashResultGroup group)
                {
                    if (groupingMode == ClashGroupingMode.GroupsAndUngrouped
                        || groupingMode == ClashGroupingMode.GroupsOnly)
                    {
                        items.Add(group);
                    }
                    else if (groupingMode == ClashGroupingMode.AllIndividualClashes)
                    {
                        CollectIndividualClashes(group, items);
                    }
                }
                else if (child is ClashResult result)
                {
                    if (groupingMode == ClashGroupingMode.GroupsAndUngrouped
                        || groupingMode == ClashGroupingMode.AllIndividualClashes)
                    {
                        items.Add(result);
                    }
                }
            }

            return items;
        }

        private static void CollectIndividualClashes(GroupItem group, IList<SavedItem> items)
        {
            foreach (SavedItem child in group.Children)
            {
                if (child is ClashResult result)
                {
                    items.Add(result);
                }
                else if (child is GroupItem nestedGroup)
                {
                    CollectIndividualClashes(nestedGroup, items);
                }
            }
        }

        internal static int CountGroupClashes(ClashResultGroup group)
        {
            if (group == null)
            {
                return 0;
            }

            var count = 0;
            foreach (SavedItem child in group.Children)
            {
                if (child is ClashResult)
                {
                    count++;
                }
                else if (child is ClashResultGroup nestedGroup)
                {
                    count += CountGroupClashes(nestedGroup);
                }
            }

            return count;
        }

        internal static void ResolveIssueTypeAndSubtype(
            ClashTest test,
            out string issueType,
            out string issueSubtype)
        {
            issueType = "Clash";
            issueSubtype = ResolveIssueSubtype(test);
        }

        internal static string ResolveIssueSubtype(ClashTest test)
        {
            return test == null
                ? string.Empty
                : ResolveIssueSubtype(test.TestType, test.CustomTestName);
        }

        internal static string ResolveIssueSubtype(ClashTestType testType, string customTestName)
        {
            switch (testType)
            {
                case ClashTestType.Hard:
                case ClashTestType.HardConservative:
                    return "Hard Clash";
                case ClashTestType.Clearance:
                    return "Clearance";
                case ClashTestType.Duplicate:
                    return "Duplicate";
                case ClashTestType.Custom:
                    return string.IsNullOrWhiteSpace(customTestName)
                        ? string.Empty
                        : customTestName.Trim();
                default:
                    return string.Empty;
            }
        }

        internal static string BuildClashDescription(
            ClashTest test,
            IClashResult clashItem,
            bool isGroup = false,
            int childCount = 0)
        {
            var testName = test == null || string.IsNullOrWhiteSpace(test.DisplayName)
                ? string.Empty
                : test.DisplayName.Trim();
            var resultDescription = clashItem == null || string.IsNullOrWhiteSpace(clashItem.Description)
                ? string.Empty
                : clashItem.Description.Trim();

            var headerLine = testName;
            if (isGroup && childCount > 0)
            {
                headerLine = string.IsNullOrEmpty(testName)
                    ? string.Format(CultureInfo.InvariantCulture, "Clash Group ({0} clashes)", childCount)
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "Clash Test: {0} (Group · {1} clashes)",
                        testName,
                        childCount);
            }
            else if (!string.IsNullOrEmpty(testName))
            {
                headerLine = resultDescription.Length == 0
                    || string.Equals(resultDescription, testName, StringComparison.OrdinalIgnoreCase)
                    ? testName
                    : "Clash Test: " + testName;
            }

            if (string.IsNullOrEmpty(headerLine))
            {
                return resultDescription;
            }

            if (resultDescription.Length == 0
                || string.Equals(resultDescription, testName, StringComparison.OrdinalIgnoreCase))
            {
                return headerLine;
            }

            var builder = new StringBuilder();
            builder.Append(headerLine);
            builder.AppendLine();
            builder.AppendLine();
            builder.Append(resultDescription);
            return builder.ToString();
        }

        internal static Bitmap CaptureClashSnapshot(Document document, IClashResult clashItem)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (clashItem == null)
            {
                throw new ArgumentNullException(nameof(clashItem));
            }

            var clashDocument = document.Clash as DocumentClash;
            if (clashDocument == null)
            {
                throw new InvalidOperationException(
                    "The Navisworks clash document data is unavailable.");
            }

            var tests = clashDocument.TestsData;
            if (tests == null)
            {
                throw new InvalidOperationException(
                    "The Navisworks clash test data is unavailable.");
            }

            var snapshot = TryCaptureClashImage(tests, clashItem);

            if (snapshot == null && clashItem is ClashResultGroup group)
            {
                if (group.RepresentativeResult != null)
                {
                    snapshot = TryCaptureClashImage(tests, group.RepresentativeResult);
                }

                if (snapshot == null && group.Children != null)
                {
                    foreach (SavedItem child in group.Children)
                    {
                        if (child is IClashResult childClash)
                        {
                            snapshot = TryCaptureClashImage(tests, childClash);
                            if (snapshot != null)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            if (snapshot == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not return an image for this clash result.");
            }

            return snapshot;
        }

        private static Bitmap TryCaptureClashImage(DocumentClashTests tests, IClashResult clashItem)
        {
            if (tests == null || clashItem == null)
            {
                return null;
            }

            try
            {
                return tests.TestsImageForResult(
                    clashItem,
                    ImageGenerationStyle.ScenePlusOverlay,
                    1280,
                    720);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        internal static Viewpoint GetClashViewpoint(Document document, IClashResult clashItem)
        {
            if (document == null || clashItem == null)
            {
                return null;
            }

            var clashDocument = document.Clash as DocumentClash;
            var tests = clashDocument == null ? null : clashDocument.TestsData;
            if (tests == null)
            {
                return null;
            }

            var viewpoint = TryGetViewpointForItem(tests, clashItem);
            if (viewpoint == null && clashItem is ClashResultGroup group)
            {
                if (group.RepresentativeResult != null)
                {
                    viewpoint = TryGetViewpointForItem(tests, group.RepresentativeResult);
                }

                if (viewpoint == null && group.Children != null)
                {
                    foreach (SavedItem child in group.Children)
                    {
                        if (child is IClashResult childClash)
                        {
                            viewpoint = TryGetViewpointForItem(tests, childClash);
                            if (viewpoint != null)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            return viewpoint;
        }

        private static Viewpoint TryGetViewpointForItem(DocumentClashTests tests, IClashResult clashItem)
        {
            if (tests == null || clashItem == null)
            {
                return null;
            }

            try
            {
                return tests.TestsViewpointForResult(clashItem);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        internal static void SaveIssueViewpoint(
            IssueDatabase database,
            Document document,
            IClashResult clashItem,
            Issue issue,
            Viewpoint preferredViewpoint = null)
        {
            string errorMessage;
            if (!TrySaveIssueViewpoint(
                database,
                document,
                clashItem,
                issue,
                out errorMessage,
                preferredViewpoint))
            {
                MessageBox.Show(
                    Loc.Text(
                        "The clash issue was created, but its Navisworks viewpoint could not be saved.",
                        "สร้างประเด็นจาก Clash แล้ว แต่ไม่สามารถบันทึกมุมมอง Navisworks ได้")
                        + Environment.NewLine
                        + errorMessage
                        + Environment.NewLine
                        + Loc.Text(
                            "You can link a viewpoint later with Save viewpoint in BIM Issue Manager.",
                            "คุณสามารถเชื่อมมุมมองภายหลังด้วยปุ่ม Save viewpoint ใน BIM Issue Manager"),
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        internal static bool TrySaveIssueViewpoint(
            IssueDatabase database,
            Document document,
            IClashResult clashItem,
            Issue issue,
            out string errorMessage,
            Viewpoint preferredViewpoint = null)
        {
            errorMessage = null;
            try
            {
                var target = preferredViewpoint ?? GetClashViewpoint(document, clashItem);
                var saved = DocumentRecovery.Save(database, document, issue, target, false, ViewpointLibrary.CreateIssueName(issue));
                double? pinMetersX = issue.PinMetersX;
                double? pinMetersY = issue.PinMetersY;
                double? pinMetersZ = issue.PinMetersZ;
                if (!pinMetersX.HasValue && clashItem != null
                    && ClashHighlightService.TryGetClashCenter(clashItem, out var cx, out var cy, out var cz))
                {
                    NavisworksSpatialExtractor.TryConvertPointToMeters(document, cx, cy, cz, out pinMetersX, out pinMetersY, out pinMetersZ);
                }

                var pose = NavisworksSpatialExtractor.ExtractCameraPose(
                    document,
                    saved?.Viewpoint ?? target,
                    pinMetersX,
                    pinMetersY,
                    pinMetersZ,
                    ClashHighlightService.GetPreferredBounds(clashItem));
                if (pose != null)
                {
                    issue.SetCameraPose(pose);
                    database.UpdateSpatialMetadata(issue.Id, cameraPose: pose, updateCameraPose: true, touchUpdatedAt: false);
                }
                return true;
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                errorMessage = exception.Message;
                return false;
            }
        }

        internal static void GetClashGridData(
            Document document,
            IClashResult result,
            out string level,
            out string location,
            IList<string> propertyReadErrors)
        {
            level = GetClashItemLevel(result, propertyReadErrors);
            location = string.Empty;
            if (document == null || result == null)
            {
                return;
            }

            try
            {
                var gridSystem = document.Grids.ActiveSystem;
                if (gridSystem == null)
                {
                    propertyReadErrors.Add(
                        "The document does not have an active Navisworks Grid System.");
                    return;
                }

                if (!ClashHighlightService.TryGetClashCenter(result, out var cx, out var cy, out var cz))
                {
                    return;
                }

                var intersection = gridSystem.ClosestIntersection(new Point3D(cx.Value, cy.Value, cz.Value));
                if (intersection == null)
                {
                    propertyReadErrors.Add(
                        "The active Grid System found no intersection at the clash center.");
                    return;
                }

                if (intersection.Level != null)
                {
                    var gridLevel = ParseLevelName(intersection.Level.DisplayName);
                    if (!string.IsNullOrWhiteSpace(gridLevel))
                    {
                        level = gridLevel;
                    }
                }

                var firstLine = intersection.Line1 == null
                    ? string.Empty
                    : intersection.Line1.DisplayName;
                var secondLine = intersection.Line2 == null
                    ? string.Empty
                    : intersection.Line2.DisplayName;
                location = FormatGridIntersection(firstLine, secondLine);
                if (string.IsNullOrWhiteSpace(location))
                {
                    location = intersection.DisplayName;
                }
            }
            catch (Exception exception) when (IsClashPropertyReadError(exception))
            {
                propertyReadErrors.Add(
                    "Calculating the Grid Intersection failed: " + exception.Message);
            }
        }

        /// <summary>
        /// Resolves the Level and Grid intersection nearest to a model-space point
        /// (for example a Saved Viewpoint camera position). Never throws for
        /// missing grids; both outputs are empty when nothing can be resolved.
        /// </summary>
        internal static void GetGridDataForPoint(
            Document document,
            Point3D point,
            out string level,
            out string location)
        {
            level = string.Empty;
            location = string.Empty;
            if (document == null)
            {
                return;
            }

            try
            {
                var gridSystem = document.Grids.ActiveSystem;
                if (gridSystem == null)
                {
                    return;
                }

                var intersection = gridSystem.ClosestIntersection(point);
                if (intersection == null)
                {
                    return;
                }

                if (intersection.Level != null)
                {
                    level = ParseLevelName(intersection.Level.DisplayName);
                }

                var firstLine = intersection.Line1 == null
                    ? string.Empty
                    : intersection.Line1.DisplayName;
                var secondLine = intersection.Line2 == null
                    ? string.Empty
                    : intersection.Line2.DisplayName;
                location = FormatGridIntersection(firstLine, secondLine);
                if (string.IsNullOrWhiteSpace(location))
                {
                    location = intersection.DisplayName ?? string.Empty;
                }
            }
            catch (Exception exception) when (IsClashPropertyReadError(exception))
            {
            }
        }

        private static string GetClashItemLevel(
            IClashResult result,
            IList<string> propertyReadErrors)
        {
            if (result is ClashResult singleResult)
            {
                return GetSingleClashLevel(singleResult, propertyReadErrors);
            }

            if (result is ClashResultGroup group)
            {
                if (group.RepresentativeResult != null)
                {
                    var repLevel = GetSingleClashLevel(group.RepresentativeResult, propertyReadErrors);
                    if (!string.IsNullOrWhiteSpace(repLevel))
                    {
                        return repLevel;
                    }
                }

                foreach (SavedItem child in group.Children)
                {
                    if (child is ClashResult childClash)
                    {
                        var childLevel = GetSingleClashLevel(childClash, propertyReadErrors);
                        if (!string.IsNullOrWhiteSpace(childLevel))
                        {
                            return childLevel;
                        }
                    }
                }

                var sel1Item = group.CompositeItemSelection1?.FirstOrDefault()
                    ?? group.Selection1?.FirstOrDefault();
                var level = GetModelItemLevel(sel1Item, propertyReadErrors);
                if (!string.IsNullOrWhiteSpace(level))
                {
                    return level;
                }

                var sel2Item = group.CompositeItemSelection2?.FirstOrDefault()
                    ?? group.Selection2?.FirstOrDefault();
                return GetModelItemLevel(sel2Item, propertyReadErrors);
            }

            return string.Empty;
        }

        private static string GetSingleClashLevel(
            ClashResult result,
            IList<string> propertyReadErrors)
        {
            if (result == null)
            {
                return string.Empty;
            }

            var item1 = result.CompositeItem1 ?? result.Item1;
            var item2 = result.CompositeItem2 ?? result.Item2;
            var level = GetModelItemLevel(item1, propertyReadErrors);
            return string.IsNullOrWhiteSpace(level)
                ? GetModelItemLevel(item2, propertyReadErrors)
                : level;
        }

        private static string GetModelItemLevel(
            ModelItem item,
            IList<string> propertyReadErrors)
        {
            if (item == null || item.IsDisposed)
            {
                return string.Empty;
            }

            var levelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var category in item.PropertyCategories)
                {
                    foreach (var property in category.Properties)
                    {
                        if (!string.Equals(
                                NormalizePropertyName(property.Name),
                                "LEVEL",
                                StringComparison.Ordinal)
                            && !string.Equals(
                                NormalizePropertyName(property.DisplayName),
                                "LEVEL",
                                StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var value = property.Value;
                        if (!value.IsNone)
                        {
                            var levelName = ParseLevelName(GetVariantDataText(value));
                            if (!string.IsNullOrWhiteSpace(levelName))
                            {
                                levelNames.Add(levelName);
                            }
                        }
                    }
                }
            }
            catch (Exception exception) when (IsClashPropertyReadError(exception))
            {
                propertyReadErrors.Add(
                    "Reading the Level property failed: " + exception.Message);
            }

            return string.Join(", ", levelNames);
        }

        private static string FormatGridIntersection(
            string firstLine,
            string secondLine)
        {
            if (string.IsNullOrWhiteSpace(firstLine))
            {
                return secondLine ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(secondLine))
            {
                return firstLine;
            }

            if (string.Equals(
                    firstLine.Trim(),
                    secondLine.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                return firstLine.Trim();
            }

            return firstLine.Trim() + "-" + secondLine.Trim();
        }

        private static string ParseLevelName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            const string levelPrefix = "Level \"";
            var prefixIndex = value.IndexOf(
                levelPrefix,
                StringComparison.OrdinalIgnoreCase);
            if (prefixIndex >= 0)
            {
                var nameStart = prefixIndex + levelPrefix.Length;
                var nameEnd = value.IndexOf('"', nameStart);
                if (nameEnd > nameStart)
                {
                    return value.Substring(nameStart, nameEnd - nameStart).Trim();
                }
            }

            var trimmedValue = value.Trim();
            return trimmedValue.StartsWith("#", StringComparison.Ordinal)
                ? string.Empty
                : trimmedValue;
        }

        private static string GetVariantDataText(VariantData value)
        {
            switch (value.DataType)
            {
                case VariantDataType.DisplayString:
                    return value.ToDisplayString();
                case VariantDataType.IdentifierString:
                    return value.ToIdentifierString();
                case VariantDataType.Boolean:
                    return value.ToBoolean().ToString();
                case VariantDataType.Int32:
                    return value.ToInt32().ToString(CultureInfo.InvariantCulture);
                case VariantDataType.Int64:
                    return value.ToInt64().ToString(CultureInfo.InvariantCulture);
                case VariantDataType.Nat32:
                    return value.ToNat32().ToString(CultureInfo.InvariantCulture);
                case VariantDataType.Nat64:
                    return value.ToNat64().ToString(CultureInfo.InvariantCulture);
                case VariantDataType.Double:
                case VariantDataType.DoubleLength:
                case VariantDataType.DoubleArea:
                case VariantDataType.DoubleVolume:
                case VariantDataType.DoubleAngle:
                    return value.ToAnyDouble().ToString(
                        "G",
                        CultureInfo.InvariantCulture);
                case VariantDataType.DateTime:
                    return value.ToDateTime().ToString(
                        "o",
                        CultureInfo.InvariantCulture);
                case VariantDataType.NamedConstant:
                    var namedConstant = value.ToNamedConstant();
                    return string.IsNullOrWhiteSpace(namedConstant.DisplayName)
                        ? namedConstant.Name
                        : namedConstant.DisplayName;
                case VariantDataType.Point2D:
                    var point2D = value.ToPoint2D();
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:G}, {1:G}",
                        point2D.X,
                        point2D.Y);
                case VariantDataType.Point3D:
                    var point3D = value.ToPoint3D();
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:G}, {1:G}, {2:G}",
                        point3D.X,
                        point3D.Y,
                        point3D.Z);
                default:
                    throw new NotSupportedException(
                        "The Navisworks property value type is not supported: "
                            + value.DataType);
            }
        }

        private static string NormalizePropertyName(string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                return string.Empty;
            }

            return new string(
                propertyName
                    .Where(char.IsLetterOrDigit)
                    .Select(char.ToUpperInvariant)
                    .ToArray());
        }

        internal static ClashResultStatus MapIssueStatusToClashStatus(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open:
                    return ClashResultStatus.Active;
                case IssueStatus.InProgress:
                case IssueStatus.Pending:
                case IssueStatus.InReview:
                    return ClashResultStatus.Reviewed;
                case IssueStatus.Closed:
                    return ClashResultStatus.Approved;
                default:
                    return ClashResultStatus.Active;
            }
        }

        internal static IssueStatus MapClashStatusToIssueStatus(
            ClashResultStatus status,
            IssueStatus currentIssueStatus = IssueStatus.Open)
        {
            switch (status)
            {
                case ClashResultStatus.New:
                case ClashResultStatus.Active:
                    return IssueStatus.Open;
                case ClashResultStatus.Reviewed:
                    if (currentIssueStatus == IssueStatus.InProgress
                        || currentIssueStatus == IssueStatus.Pending
                        || currentIssueStatus == IssueStatus.InReview)
                    {
                        return currentIssueStatus;
                    }

                    return IssueStatus.InProgress;
                case ClashResultStatus.Resolved:
                case ClashResultStatus.Approved:
                    return IssueStatus.Closed;
                default:
                    return IssueStatus.Open;
            }
        }

        internal static bool AreStatusesEquivalent(IssueStatus issueStatus, ClashResultStatus clashStatus)
        {
            if (issueStatus == IssueStatus.Open)
            {
                return clashStatus == ClashResultStatus.Active || clashStatus == ClashResultStatus.New;
            }

            if (issueStatus == IssueStatus.Closed)
            {
                return clashStatus == ClashResultStatus.Approved
                    || clashStatus == ClashResultStatus.Resolved;
            }

            return MapIssueStatusToClashStatus(issueStatus) == clashStatus;
        }

        internal static bool ShouldPushIssueStatus(
            IssueStatus issueStatus,
            ClashResultStatus clashStatus,
            bool preserveResolvedClashStatus)
        {
            if (issueStatus == IssueStatus.Open && clashStatus == ClashResultStatus.New)
                return true;
            if (AreStatusesEquivalent(issueStatus, clashStatus))
            {
                return false;
            }

            var isClashAlreadyDone = clashStatus == ClashResultStatus.Resolved
                || clashStatus == ClashResultStatus.Approved;
            return !(preserveResolvedClashStatus && isClashAlreadyDone
                && issueStatus != IssueStatus.Closed);
        }

        internal static IList<ClashTestSnapshot> CaptureLiveClashSnapshots(Document document)
        {
            var snapshots = new List<ClashTestSnapshot>();
            var tests = GetClashTests(document);
            if (tests.Count == 0)
            {
                return snapshots;
            }

            var nowUtc = DateTime.UtcNow;
            var units = document != null && !document.IsClear ? document.Units : Units.Meters;
            var metersPerUnit = Pushpins.IssuePinOverlayStore.GetMetersPerUnit(units);

            for (int i = 0; i < tests.Count; i++)
            {
                var test = tests[i];
                int newCount = 0;
                int activeCount = 0;
                int reviewedCount = 0;
                int approvedCount = 0;
                int resolvedCount = 0;
                CountTestResultStatuses(
                    test,
                    ref newCount,
                    ref activeCount,
                    ref reviewedCount,
                    ref approvedCount,
                    ref resolvedCount);

                var toleranceMm = Math.Round(Math.Max(0d, test.Tolerance) * metersPerUnit * 1000.0, 2);
                var clashType = test.TestType == ClashTestType.Custom && !string.IsNullOrWhiteSpace(test.CustomTestName)
                    ? test.CustomTestName.Trim()
                    : test.TestType.ToString();
                var priorityText = test.Priority <= 0
                    ? "Low"
                    : (test.Priority == 1 ? "Medium" : "High");

                snapshots.Add(new ClashTestSnapshot(
                    i + 1,
                    test.Guid.ToString("D"),
                    test.DisplayName ?? string.Empty,
                    clashType,
                    toleranceMm,
                    priorityText,
                    newCount,
                    activeCount,
                    reviewedCount,
                    approvedCount,
                    resolvedCount,
                    nowUtc));
            }

            return snapshots;
        }

        private static void CountTestResultStatuses(
            GroupItem container,
            ref int newCount,
            ref int activeCount,
            ref int reviewedCount,
            ref int approvedCount,
            ref int resolvedCount)
        {
            if (container == null)
            {
                return;
            }

            foreach (SavedItem child in container.Children)
            {
                if (child is ClashResultGroup group)
                {
                    if (group.Children.Count == 0)
                    {
                        AccumulateResultStatus(group.Status, ref newCount, ref activeCount, ref reviewedCount, ref approvedCount, ref resolvedCount);
                    }
                    else
                    {
                        CountTestResultStatuses(group, ref newCount, ref activeCount, ref reviewedCount, ref approvedCount, ref resolvedCount);
                    }
                }
                else if (child is ClashResult result)
                {
                    AccumulateResultStatus(result.Status, ref newCount, ref activeCount, ref reviewedCount, ref approvedCount, ref resolvedCount);
                }
            }
        }

        private static void AccumulateResultStatus(
            ClashResultStatus status,
            ref int newCount,
            ref int activeCount,
            ref int reviewedCount,
            ref int approvedCount,
            ref int resolvedCount)
        {
            switch (status)
            {
                case ClashResultStatus.New:
                    newCount++;
                    break;
                case ClashResultStatus.Active:
                    activeCount++;
                    break;
                case ClashResultStatus.Reviewed:
                    reviewedCount++;
                    break;
                case ClashResultStatus.Approved:
                    approvedCount++;
                    break;
                case ClashResultStatus.Resolved:
                    resolvedCount++;
                    break;
            }
        }

        internal static bool TryParseSourceReference(
            string sourceReference,
            out Guid testGuid,
            out Guid itemGuid)
        {
            testGuid = Guid.Empty;
            itemGuid = Guid.Empty;

            if (string.IsNullOrWhiteSpace(sourceReference))
            {
                return false;
            }

            var parts = sourceReference.Trim().Split('/');
            if (parts.Length != 3)
            {
                return false;
            }

            if (!string.Equals(parts[0], "Clash", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(parts[0], "ClashGroup", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return Guid.TryParse(parts[1], out testGuid)
                && testGuid != Guid.Empty
                && Guid.TryParse(parts[2], out itemGuid)
                && itemGuid != Guid.Empty;
        }

        internal static IClashResult FindClashResultByReference(Document document, string sourceReference)
        {
            if (document == null)
            {
                return null;
            }

            Guid testGuid;
            Guid itemGuid;
            if (!TryParseSourceReference(sourceReference, out testGuid, out itemGuid))
            {
                return null;
            }

            var clashDoc = document.Clash as DocumentClash;
            var testsData = clashDoc == null ? null : clashDoc.TestsData;
            if (testsData == null)
            {
                return null;
            }

            try
            {
                var resolved = testsData.ResolveGuid(itemGuid) as IClashResult;
                if (resolved != null)
                {
                    return resolved;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }

            var tests = GetClashTests(document);
            foreach (var test in tests)
            {
                if (test.Guid != testGuid)
                {
                    continue;
                }

                var found = FindClashResultInGroup(test, itemGuid);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static IClashResult FindClashResultInGroup(GroupItem container, Guid itemGuid)
        {
            if (container == null)
            {
                return null;
            }

            foreach (SavedItem child in container.Children)
            {
                if (child.Guid == itemGuid && child is IClashResult matched)
                {
                    return matched;
                }

                if (child is GroupItem childGroup)
                {
                    var nested = FindClashResultInGroup(childGroup, itemGuid);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        internal static bool TryPushIssueToClash(
            Document document,
            Issue issue,
            out string errorMessage,
            bool syncStatus = true,
            bool syncAssignee = true,
            bool preserveResolvedClashStatus = false,
            Action beforeMutation = null)
        {
            errorMessage = null;
            if (document == null || issue == null || issue.SourceType != IssueSourceType.Clash || string.IsNullOrWhiteSpace(issue.SourceReference))
            {
                errorMessage = "The issue is not linked to a Navisworks clash.";
                return false;
            }

            var clashItem = FindClashResultByReference(document, issue.SourceReference);
            if (clashItem == null)
            {
                errorMessage = "Linked clash was not found in the active document.";
                return false;
            }

            var clashDoc = document.Clash as DocumentClash;
            var testsData = clashDoc == null ? null : clashDoc.TestsData;
            if (testsData == null)
            {
                errorMessage = "Navisworks Clash Detective data is unavailable.";
                return false;
            }

            try
            {
                if (syncStatus && ShouldPushIssueStatus(
                    issue.Status, clashItem.Status, preserveResolvedClashStatus))
                {
                    var targetStatus = MapIssueStatusToClashStatus(issue.Status);
                    var userName = string.IsNullOrWhiteSpace(Environment.UserName)
                        ? "BIM Issue Manager"
                        : Environment.UserName.Trim();
                    var currentUser = new Assignee(userName);
                    beforeMutation?.Invoke();
                    testsData.TestsEditResultStatus(clashItem, targetStatus, currentUser);
                    if (syncAssignee)
                    {
                        clashItem = FindClashResultByReference(document, issue.SourceReference);
                        if (clashItem == null)
                        {
                            errorMessage = "The linked clash could not be found after updating its status.";
                            return false;
                        }
                    }
                }

                if (syncAssignee)
                {
                    var currentAssignee = GetClashAssignee(clashItem);
                    var desiredAssignee = NormalizeClashAssignee(issue.Assignee);

                    if (!string.Equals(currentAssignee, desiredAssignee, StringComparison.OrdinalIgnoreCase))
                    {
                        var assigneeObj = string.IsNullOrEmpty(desiredAssignee)
                            ? new Assignee()
                            : new Assignee(desiredAssignee);
                        beforeMutation?.Invoke();
                        testsData.TestsEditResultAssignedTo(clashItem, assigneeObj);
                    }
                }

                return true;
            }
            catch (Exception exception) when (IsClashEditError(exception))
            {
                errorMessage = exception.Message;
                return false;
            }
        }

        internal static bool TryPullClashToIssue(
            Document document,
            IssueDatabase database,
            Issue issue,
            IClashResult clashItem,
            out bool changed,
            out bool permissionDenied,
            out string errorMessage,
            Func<Issue, bool> canChangeIssue,
            bool syncStatus = true,
            bool syncAssignee = true)
        {
            changed = false;
            permissionDenied = false;
            errorMessage = null;

            if (database == null || issue == null || clashItem == null)
            {
                errorMessage = "Missing issue, database, or clash reference.";
                return false;
            }

            try
            {
                var mappedStatus = syncStatus
                    ? MapClashStatusToIssueStatus(clashItem.Status, issue.Status)
                    : issue.Status;
                var clashAssignee = syncAssignee ? GetClashAssignee(clashItem) : issue.Assignee;

                changed = issue.Status != mappedStatus
                    || !string.Equals(NormalizeClashAssignee(issue.Assignee), NormalizeClashAssignee(clashAssignee), StringComparison.OrdinalIgnoreCase);

                if (changed)
                {
                    if (!canChangeIssue(issue))
                    {
                        changed = false;
                        permissionDenied = true;
                        return false;
                    }
                    issue.Update(
                        issue.Title,
                        issue.Description,
                        mappedStatus,
                        issue.Priority,
                        clashAssignee,
                        issue.DueDate,
                        issue.Level,
                        issue.Location);
                    database.Update(issue);
                }

                return true;
            }
            catch (Exception exception) when (IsClashSyncStorageError(exception))
            {
                errorMessage = exception.Message;
                return false;
            }
        }

        internal static IList<ClashSyncRow> LoadSyncRows(Document document, IssueDatabase database, bool compareForPush)
        {
            var rows = new List<ClashSyncRow>();
            if (database == null)
            {
                return rows;
            }

            var allIssues = database.GetAll();
            foreach (var issue in allIssues)
            {
                if (issue.SourceType != IssueSourceType.Clash
                    || string.IsNullOrWhiteSpace(issue.SourceReference))
                {
                    continue;
                }

                var clashItem = FindClashResultByReference(document, issue.SourceReference);
                ClashResultStatus? clashStatus = clashItem != null ? clashItem.Status : (ClashResultStatus?)null;
                var clashAssignee = GetClashAssignee(clashItem);

                var isStatusMatch = clashItem != null && (compareForPush
                    ? !ShouldPushIssueStatus(issue.Status, clashItem.Status, preserveResolvedClashStatus: false)
                    : AreStatusesEquivalent(issue.Status, clashItem.Status));
                var issueAssignee = NormalizeClashAssignee(issue.Assignee);
                var isAssigneeMatch = string.Equals(issueAssignee, clashAssignee, StringComparison.OrdinalIgnoreCase);
                var isSelected = clashItem != null && (!isStatusMatch || !isAssigneeMatch);

                rows.Add(new ClashSyncRow(
                    issue,
                    clashItem,
                    clashStatus,
                    clashAssignee,
                    isStatusMatch,
                    isAssigneeMatch,
                    isSelected));
            }

            return rows;
        }

        private static string GetClashAssignee(IClashResult clashItem)
        {
            var assignee = clashItem?.AssignedTo;
            return assignee != null && assignee.Assigned ? NormalizeClashAssignee(assignee.DisplayName) : string.Empty;
        }

        private static string NormalizeClashAssignee(string value)
        {
            var name = (value ?? string.Empty).Trim();
            return string.Equals(name, "Unassigned", StringComparison.OrdinalIgnoreCase) ? string.Empty : name;
        }

        internal static bool TryLocateClashInDetective(
            Document document,
            Issue issue,
            out string failureReason)
        {
            failureReason = null;
            if (document == null || document.IsClear)
            {
                failureReason = Loc.Text(
                    "Open a Navisworks model before locating a clash.",
                    "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนค้นหาตำแหน่ง Clash");
                return false;
            }

            if (issue == null
                || issue.SourceType != IssueSourceType.Clash
                || string.IsNullOrWhiteSpace(issue.SourceReference))
            {
                failureReason = Loc.Text(
                    "Selected issue is not linked to a Clash Detective result.",
                    "ประเด็นที่เลือกไม่ได้เชื่อมโยงกับผล Clash Detective");
                return false;
            }

            try
            {
                var clashItem = FindClashResultByReference(document, issue.SourceReference);
                var test = FindContainingTest(clashItem as SavedItem);
                if (test == null || !TryParseSourceReference(issue.SourceReference, out var testId, out _)
                    || test.Guid != testId)
                {
                    failureReason = Loc.Text("The linked clash result or group was not found in this test.",
                        "ไม่พบผล Clash หรือกลุ่มที่ผูกไว้ใน Clash Test นี้");
                    return false;
                }

                var record = Autodesk.Navisworks.Api.Application.Plugins
                    .FindPlugin("ClashDockPane.Navisworks") as DockPanePluginRecord;
                var pane = record?.LoadedPlugin ?? record?.LoadPlugin();
                if (pane == null)
                {
                    failureReason = Loc.Text("Clash Detective is unavailable.", "ไม่สามารถเปิด Clash Detective ได้");
                    return false;
                }

                pane.Visible = true;
                pane.ActivatePane();
                if (!ClashCurrentIssue.IsInitialised()) ClashCurrentIssue.Initialise();
                if (!SyncClashDockPaneSelection(pane, test, clashItem))
                {
                    failureReason = Loc.Text("Clash Detective could not select the linked row. Check the filters in Results.",
                        "เลือกแถว Clash ที่ผูกไว้ไม่ได้ กรุณาตรวจตัวกรองในหน้า Results");
                    return false;
                }
                return true;
            }
            catch (Exception exception) when (IsClashEditError(exception) || exception is TargetInvocationException)
            {
                failureReason = exception is TargetInvocationException tie && tie.InnerException != null
                    ? tie.InnerException.Message
                    : exception.Message;
                return false;
            }
        }

        private static bool SyncClashDockPaneSelection(DockPanePlugin pane, ClashTest test, IClashResult clashItem)
        {
            // Navisworks exposes the current clash publicly, but row scrolling lives on its WPF control.
            const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var dockType = pane.GetType();
            var visual = dockType.GetProperty("UI", members)?.GetValue(pane) as System.Windows.FrameworkElement;
            var windowVm = dockType.GetProperty("VM", members)?.GetValue(pane);
            var serviceProperty = dockType.Assembly.GetType("Autodesk.Navisworks.Clash.ClashServiceHolder")
                ?.GetProperty("Service");
            var service = serviceProperty?.GetValue(null);
            if (visual == null || windowVm == null || service == null) return false;

            var testVm = serviceProperty.PropertyType.GetMethod("FindVMFromTest")?.Invoke(service, new object[] { test });
            var uiProperty = dockType.Assembly.GetType("Autodesk.Navisworks.Clash.UIServiceHolder")?.GetProperty("Service");
            var ui = uiProperty?.GetValue(null);
            var setTest = uiProperty?.PropertyType.GetMethod("SetCurrentTest");
            if (ui == null || setTest == null || testVm == null) return false;
            // Use the same test switch as Clash Detective's Open Test command.
            setTest.Invoke(ui, new[] { testVm });
            windowVm.GetType().GetProperty("ShowResults")?.SetValue(windowVm, true);
            visual.UpdateLayout();

            var findIssue = serviceProperty.PropertyType.GetMethod("FindVMFromIssue");
            var issueVm = findIssue?.Invoke(service, new object[] { clashItem });
            if (issueVm == null) return false;
            var ancestors = new Stack<ClashResultGroup>();
            for (var group = (clashItem as SavedItem)?.Parent as ClashResultGroup;
                 group != null; group = group.Parent as ClashResultGroup)
                ancestors.Push(group);
            foreach (var group in ancestors)
            {
                var groupVm = findIssue.Invoke(service, new object[] { group });
                groupVm?.GetType().GetProperty("IsExpanded")?.SetValue(groupVm, true);
            }

            visual.UpdateLayout();
            var results = FindVisualDescendant(visual, "Autodesk.Navisworks.Clash.ResultsGrid") as System.Windows.FrameworkElement;
            var grid = results?.FindName("DataGrid_Results") as System.Windows.FrameworkElement;
            var scroll = results?.GetType().GetMethod("ScrollIntoView", members, null,
                new[] { issueVm.GetType() }, null);
            if (grid == null || !grid.IsVisible || scroll == null) return false;
            scroll.Invoke(results, new[] { issueVm });
            grid.UpdateLayout();
            var gridType = grid.GetType();
            var rowResolver = gridType.Assembly.GetType("Syncfusion.UI.Xaml.TreeGrid.TreeGridIndexResolver")
                ?.GetMethod("ResolveToRowIndex", new[] { gridType, typeof(object) });
            if (!(rowResolver?.Invoke(null, new[] { grid, issueVm }) is int row) || row < 0) return false;

            var selected = gridType.GetProperty("SelectedItem");
            var current = gridType.GetProperty("CurrentItem");
            if (selected == null || current == null) return false;
            selected.SetValue(grid, issueVm);
            current.SetValue(grid, issueVm);
            ClashCurrentIssue.SetCurrentIssue(clashItem, false);
            return Equals(selected.GetValue(grid), issueVm) && Equals(current.GetValue(grid), issueVm);
        }

        private static System.Windows.DependencyObject FindVisualDescendant(
            System.Windows.DependencyObject root,
            string fullTypeName)
        {
            if (root == null)
            {
                return null;
            }

            if (string.Equals(root.GetType().FullName, fullTypeName, StringComparison.Ordinal))
            {
                return root;
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var index = 0; index < count; index++)
            {
                var found = FindVisualDescendant(VisualTreeHelper.GetChild(root, index), fullTypeName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        internal static bool IsClashEditError(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is ExternalException
                || exception is CanceledOperationException
                || exception is NotSupportedException;
        }

        internal static bool IsClashSyncStorageError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException;
        }

        internal static bool IsClashPropertyReadError(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is FormatException
                || exception is ExternalException
                || exception is NotSupportedException;
        }

        internal static bool IsViewpointOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is BadImageFormatException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is NotSupportedException
                || exception is CanceledOperationException
                || exception is ExternalException;
        }

        internal static bool IsImageOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is CanceledOperationException
                || exception is ExternalException
                || exception is OutOfMemoryException;
        }
    }
}
