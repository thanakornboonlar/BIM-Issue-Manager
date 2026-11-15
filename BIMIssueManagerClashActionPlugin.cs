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
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;
using BIMIssueManager.AddIn.Presentation;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerCreateIssueFromClash",
        "BIMI",
        DisplayName = "Create BIM Issue"
    )]
    public sealed class BIMIssueManagerClashActionPlugin : ClashResultActionPlugin
    {
        public override bool CanExecute(SavedItem item)
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            var result = item as ClashResult;

            return result != null
                && document != null
                && !string.IsNullOrWhiteSpace(document.FileName)
                && FindContainingTest(result) != null;
        }

        public override void BeginExecute()
        {
        }

        public override bool ExecuteAction(SavedItem item)
        {
            var result = item as ClashResult;
            if (result == null)
            {
                throw new ArgumentException(
                    "A clash result must be selected.",
                    nameof(item));
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || string.IsNullOrWhiteSpace(document.FileName))
            {
                MessageBox.Show(
                    "Save the Navisworks document before creating an issue from a clash.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return false;
            }

            var test = FindContainingTest(result);
            if (test == null)
            {
                MessageBox.Show(
                    "The source clash test could not be identified.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            if (test.Guid == Guid.Empty || result.Guid == Guid.Empty)
            {
                MessageBox.Show(
                    "Navisworks did not provide a stable identifier for this clash result.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            var sourceReference = string.Format(
                CultureInfo.InvariantCulture,
                "Clash/{0:D}/{1:D}",
                test.Guid,
                result.Guid);

            try
            {
                var database = BIMIssueManagerPlugin.CreateIssueDatabase(document.FileName);
                if (database.ContainsSourceReference(
                    IssueSourceType.Clash,
                    sourceReference))
                {
                    ShowDuplicateMessage();
                    return false;
                }

                var title = string.IsNullOrWhiteSpace(result.DisplayName)
                    ? "Clash issue"
                    : result.DisplayName;
                var level = string.Empty;
                var location = string.Empty;
                var propertyReadErrors = new List<string>();
                GetClashGridData(
                    document,
                    result,
                    out level,
                    out location,
                    propertyReadErrors);
                ShowClashPropertyWarnings(level, location, propertyReadErrors);

                var draft = new Issue(
                    title,
                    BuildClashDescription(test, result),
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    sourceType: IssueSourceType.Clash,
                    sourceReference: sourceReference,
                    level: level,
                    location: location);

                using (var dialog = new IssueEditorForm(
                    draft,
                    true,
                    document.FileName))
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return false;
                    }

                    Bitmap snapshot;
                    try
                    {
                        snapshot = CaptureClashSnapshot(document, result);
                    }
                    catch (Exception exception) when (IsImageOperationError(exception))
                    {
                        ShowSnapshotError(exception);
                        return false;
                    }

                    using (snapshot)
                    {
                        var issue = dialog.ResultIssue;
                        if (!database.AddFromSource(issue))
                        {
                            ShowDuplicateMessage();
                            return false;
                        }

                        var imageService = new IssueImageService(database);
                        var imageFailures = new List<string>();
                        for (var index = 0; index < dialog.CapturedSnapshots.Count; index++)
                        {
                            try
                            {
                                imageService.AddSnapshot(
                                    issue.Id,
                                    dialog.CapturedSnapshots[index]);
                            }
                            catch (Exception exception) when (IsImageOperationError(exception))
                            {
                                imageFailures.Add(
                                    "Captured view "
                                        + (index + 1)
                                        + ": "
                                        + exception.Message);
                            }
                        }

                        if (imageFailures.Count > 0)
                        {
                            ShowSelectedImageSaveError(imageFailures);
                        }

                        try
                        {
                            imageService.AddSnapshot(issue.Id, snapshot);
                        }
                        catch (Exception exception) when (IsImageOperationError(exception))
                        {
                            ShowSnapshotSaveError(exception);
                        }

                        SaveIssueViewpoint(database, document, result, issue);
                        BIMIssueManagerDockPanePlugin.RefreshActivePane();
                    }
                }
            }
            catch (DbException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (BadImageFormatException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (FileLoadException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidDataException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (IOException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidOperationException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }

            BIMIssueManagerPlugin.OpenIssueManager();
            return true;
        }

        public override void EndExecute()
        {
        }

        public override bool SupportsMultipleItems()
        {
            return false;
        }

        private static string BuildClashDescription(ClashTest test, ClashResult result)
        {
            // The clash test name identifies where the result came from; keep the
            // result's own description as a second paragraph when it exists.
            var testName = test == null || string.IsNullOrWhiteSpace(test.DisplayName)
                ? string.Empty
                : test.DisplayName.Trim();
            var resultDescription = result == null || string.IsNullOrWhiteSpace(result.Description)
                ? string.Empty
                : result.Description.Trim();

            if (testName.Length == 0)
            {
                return resultDescription;
            }

            if (resultDescription.Length == 0
                || string.Equals(resultDescription, testName, StringComparison.OrdinalIgnoreCase))
            {
                return testName;
            }

            var builder = new StringBuilder();
            builder.Append("Clash Test: ").Append(testName);
            builder.AppendLine();
            builder.AppendLine();
            builder.Append(resultDescription);
            return builder.ToString();
        }

        /// <summary>
        /// Gives the new clash issue its own viewpoint inside the "BIM Issue
        /// Manager" folder. The issue is already stored, so a failure only warns.
        /// </summary>
        private static void SaveIssueViewpoint(
            IssueDatabase database,
            Document document,
            ClashResult result,
            Issue issue)
        {
            SavedViewpoint savedViewpoint = null;
            try
            {
                var name = ViewpointLibrary.CreateIssueName(issue);
                var clashViewpoint = GetClashViewpoint(document, result);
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
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                if (savedViewpoint != null)
                {
                    ViewpointLibrary.TryRemove(document, savedViewpoint.Guid);
                }

                ShowViewpointSaveWarning(exception);
            }
        }

        private static Viewpoint GetClashViewpoint(Document document, ClashResult result)
        {
            try
            {
                // The clash viewpoint frames the clash itself, which is what the
                // user expects to see when they jump back from the issue.
                var clashDocument = document.Clash as DocumentClash;
                var tests = clashDocument == null ? null : clashDocument.TestsData;
                return tests == null ? null : tests.TestsViewpointForResult(result);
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

        private static bool IsViewpointOperationError(Exception exception)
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

        private static void ShowViewpointSaveWarning(Exception exception)
        {
            MessageBox.Show(
                "The clash issue was created, but its Navisworks viewpoint could not be saved."
                    + Environment.NewLine
                    + exception.Message
                    + Environment.NewLine
                    + "You can link a viewpoint later with Save viewpoint in BIM Issue Manager.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static ClashTest FindContainingTest(ClashResult result)
        {
            var parent = result.Parent;
            while (parent != null)
            {
                var test = parent as ClashTest;
                if (test != null)
                {
                    return test;
                }

                parent = parent.Parent;
            }

            return null;
        }

        private static Bitmap CaptureClashSnapshot(Document document, ClashResult result)
        {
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
                result,
                ImageGenerationStyle.ScenePlusOverlay,
                1280,
                720);
            if (snapshot == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not return an image for this clash result.");
            }

            return snapshot;
        }

        private static void GetClashGridData(
            Document document,
            ClashResult result,
            out string level,
            out string location,
            IList<string> propertyReadErrors)
        {
            level = GetClashItemLevel(result, propertyReadErrors);
            location = string.Empty;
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
            ClashResult result,
            IList<string> propertyReadErrors)
        {
            var item1 = result.CompositeItem1 ?? result.Item1;
            var item2 = result.CompositeItem2 ?? result.Item2;
            var level = GetClashItemLevel(item1, propertyReadErrors);
            return string.IsNullOrWhiteSpace(level)
                ? GetClashItemLevel(item2, propertyReadErrors)
                : level;
        }

        private static string GetClashItemLevel(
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

        private static bool IsClashPropertyReadError(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is FormatException
                || exception is ExternalException
                || exception is NotSupportedException;
        }

        private static void ShowClashPropertyWarnings(
            string level,
            string location,
            IList<string> propertyReadErrors)
        {
            var missingProperties = new List<string>();
            if (string.IsNullOrWhiteSpace(level))
            {
                missingProperties.Add("Level");
            }

            if (string.IsNullOrWhiteSpace(location))
            {
                missingProperties.Add("Grid Intersection");
            }

            if (missingProperties.Count == 0)
            {
                return;
            }

            var message =
                "Navisworks could not determine " + string.Join(" and ", missingProperties)
                    + " for this clash. "
                    + "You can enter these values in the issue form.";
            if (propertyReadErrors.Count > 0)
            {
                message += Environment.NewLine
                    + string.Join(
                        Environment.NewLine,
                        propertyReadErrors.Distinct(StringComparer.Ordinal).Take(3));
            }

            MessageBox.Show(
                message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static bool IsImageOperationError(Exception exception)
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

        private static void ShowDuplicateMessage()
        {
            MessageBox.Show(
                "This clash result has already been added as an issue.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static void ShowSnapshotError(Exception exception)
        {
            MessageBox.Show(
                "The clash snapshot could not be captured. The issue was not created."
                    + Environment.NewLine
                    + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static void ShowSnapshotSaveError(Exception exception)
        {
            MessageBox.Show(
                "The issue was created, but its clash snapshot could not be attached."
                    + Environment.NewLine
                    + exception.Message
                    + Environment.NewLine
                    + "You can try capturing the image from Manage images in BIM Issue Manager.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static void ShowSelectedImageSaveError(IList<string> failures)
        {
            MessageBox.Show(
                "The clash issue was created, but some captured views could not be attached:"
                    + Environment.NewLine
                    + string.Join(Environment.NewLine, failures),
                "Image attachment warning",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static void ShowDatabaseError(Exception exception)
        {
            MessageBox.Show(
                "The clash issue could not be saved to the issue database."
                    + Environment.NewLine
                    + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
