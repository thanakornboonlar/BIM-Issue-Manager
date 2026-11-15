using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;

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

            var prefix = item is ClashResultGroup ? "ClashGroup" : "Clash";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1:D}/{2:D}",
                prefix,
                test.Guid,
                item.Guid);
        }

        internal static string BuildLegacyClashReference(ClashTest test, SavedItem item)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Clash/{0:D}/{1:D}",
                test.Guid,
                item.Guid);
        }

        internal static HashSet<string> GetExistingClashReferences(IssueDatabase database)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (database == null)
            {
                return existing;
            }

            var allIssues = database.GetAll();
            foreach (var issue in allIssues)
            {
                if (issue.SourceType == IssueSourceType.Clash
                    && !string.IsNullOrWhiteSpace(issue.SourceReference))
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
                        clashResult));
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

            var snapshot = tests.TestsImageForResult(
                clashItem,
                ImageGenerationStyle.ScenePlusOverlay,
                1280,
                720);

            if (snapshot == null
                && clashItem is ClashResultGroup group
                && group.RepresentativeResult != null)
            {
                snapshot = tests.TestsImageForResult(
                    group.RepresentativeResult,
                    ImageGenerationStyle.ScenePlusOverlay,
                    1280,
                    720);
            }

            if (snapshot == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not return an image for this clash result.");
            }

            return snapshot;
        }

        internal static Viewpoint GetClashViewpoint(Document document, IClashResult clashItem)
        {
            if (document == null || clashItem == null)
            {
                return null;
            }

            try
            {
                var clashDocument = document.Clash as DocumentClash;
                var tests = clashDocument == null ? null : clashDocument.TestsData;
                if (tests == null)
                {
                    return null;
                }

                var viewpoint = tests.TestsViewpointForResult(clashItem);
                if (viewpoint == null
                    && clashItem is ClashResultGroup group
                    && group.RepresentativeResult != null)
                {
                    viewpoint = tests.TestsViewpointForResult(group.RepresentativeResult);
                }

                return viewpoint;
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
            Issue issue)
        {
            string errorMessage;
            if (!TrySaveIssueViewpoint(database, document, clashItem, issue, out errorMessage))
            {
                MessageBox.Show(
                    "The clash issue was created, but its Navisworks viewpoint could not be saved."
                        + Environment.NewLine
                        + errorMessage
                        + Environment.NewLine
                        + "You can link a viewpoint later with Save viewpoint in BIM Issue Manager.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        internal static bool TrySaveIssueViewpoint(
            IssueDatabase database,
            Document document,
            IClashResult clashItem,
            Issue issue,
            out string errorMessage)
        {
            errorMessage = null;
            SavedViewpoint savedViewpoint = null;
            try
            {
                var name = ViewpointLibrary.CreateIssueName(issue);
                var clashViewpoint = GetClashViewpoint(document, clashItem);
                savedViewpoint = clashViewpoint == null
                    ? ViewpointLibrary.SaveFromCurrentView(document, name)
                    : ViewpointLibrary.SaveFromViewpoint(document, clashViewpoint, name);

                if (savedViewpoint.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign an identifier to the saved viewpoint.");
                }

                database.UpdateViewpointReference(
                    issue.Id,
                    savedViewpoint.Guid.ToString("D"));
                return true;
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                if (savedViewpoint != null)
                {
                    ViewpointLibrary.TryRemove(document, savedViewpoint.Guid);
                }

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

                var intersection = gridSystem.ClosestIntersection(result.Center);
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
            if (item == null)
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
