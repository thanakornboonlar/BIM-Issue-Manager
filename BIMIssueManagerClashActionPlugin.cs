using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Images;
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
            var clashItem = item as IClashResult;

            return clashItem != null
                && item != null
                && item.Guid != Guid.Empty
                && document != null
                && !string.IsNullOrWhiteSpace(document.FileName)
                && ClashIntegrationService.FindContainingTest(item) != null;
        }

        public override void BeginExecute()
        {
        }

        public override bool ExecuteAction(SavedItem item)
        {
            var clashItem = item as IClashResult;
            if (clashItem == null || item == null)
            {
                throw new ArgumentException(
                    "A clash result or clash group must be selected.",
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

            var test = ClashIntegrationService.FindContainingTest(item);
            if (test == null)
            {
                MessageBox.Show(
                    "The source clash test could not be identified.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            if (test.Guid == Guid.Empty || item.Guid == Guid.Empty)
            {
                MessageBox.Show(
                    "Navisworks did not provide a stable identifier for this clash result.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            var sourceReference = ClashIntegrationService.BuildSourceReference(test, item);
            var legacyReference = ClashIntegrationService.BuildLegacyClashReference(test, item);

            try
            {
                var database = BIMIssueManagerPlugin.CreateIssueDatabase(document.FileName);
                if (database.ContainsSourceReference(IssueSourceType.Clash, sourceReference)
                    || (item is ClashResultGroup
                        && database.ContainsSourceReference(IssueSourceType.Clash, legacyReference)))
                {
                    ShowDuplicateMessage();
                    return false;
                }

                var group = item as ClashResultGroup;
                var isGroup = group != null;
                var childCount = isGroup ? ClashIntegrationService.CountGroupClashes(group) : 0;

                var title = string.IsNullOrWhiteSpace(item.DisplayName)
                    ? (isGroup ? "Clash group" : "Clash issue")
                    : item.DisplayName;

                var level = string.Empty;
                var location = string.Empty;
                var propertyReadErrors = new List<string>();
                ClashIntegrationService.GetClashGridData(
                    document,
                    clashItem,
                    out level,
                    out location,
                    propertyReadErrors);
                ShowClashPropertyWarnings(level, location, propertyReadErrors);

                var assignee = clashItem.AssignedTo != null
                    && clashItem.AssignedTo.Assigned
                    && !string.IsNullOrWhiteSpace(clashItem.AssignedTo.DisplayName)
                    ? clashItem.AssignedTo.DisplayName.Trim()
                    : null;

                ClashHighlightService.TryGetClashCenter(
                    clashItem,
                    out double? pinX,
                    out double? pinY,
                    out double? pinZ);

                var draft = new Issue(
                    title,
                    ClashIntegrationService.BuildClashDescription(test, clashItem, isGroup, childCount),
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    assignee: assignee,
                    sourceType: IssueSourceType.Clash,
                    sourceReference: sourceReference,
                    level: level,
                    location: location,
                    pinX: pinX,
                    pinY: pinY,
                    pinZ: pinZ);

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
                        snapshot = ClashIntegrationService.CaptureClashSnapshot(document, clashItem);
                    }
                    catch (Exception exception) when (ClashIntegrationService.IsImageOperationError(exception))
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

                        ClashIntegrationService.TryPushIssueToClash(document, issue, out _);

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
                            catch (Exception exception) when (ClashIntegrationService.IsImageOperationError(exception))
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
                        catch (Exception exception) when (ClashIntegrationService.IsImageOperationError(exception))
                        {
                            ShowSnapshotSaveError(exception);
                        }

                        ClashIntegrationService.SaveIssueViewpoint(database, document, clashItem, issue);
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
