using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Viewpoints
{
    /// <summary>
    /// Reads Navisworks Saved Viewpoints and turns them into issue candidates
    /// ("Views to Issues"). Original viewpoints are never modified or deleted;
    /// each imported issue gets its own copy in the BIM Issue Manager folder.
    /// </summary>
    internal static class ViewpointIntegrationService
    {
        private const string SourcePrefix = "Viewpoint/";
        private const string PathSeparator = " / ";
        private const int MaxCommentPreviewLength = 120;

        internal static string CreateSourceReference(Guid viewpointGuid)
        {
            return SourcePrefix + viewpointGuid.ToString("D");
        }

        internal static IList<ViewpointImportCandidate> LoadCandidates(
            Document document,
            IssueDatabase database)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            var candidates = new List<ViewpointImportCandidate>();
            var root = document.SavedViewpoints.RootItem;
            if (root == null)
            {
                return candidates;
            }

            Collect(document, database, root, string.Empty, true, candidates);
            return candidates;
        }

        private static void Collect(
            Document document,
            IssueDatabase database,
            GroupItem group,
            string path,
            bool isRoot,
            ICollection<ViewpointImportCandidate> candidates)
        {
            foreach (SavedItem child in group.Children)
            {
                var childGroup = child as GroupItem;
                if (childGroup != null)
                {
                    var name = (childGroup.DisplayName ?? string.Empty).Trim();

                    // Never re-import viewpoints that BIM Issue Manager created.
                    if (isRoot
                        && string.Equals(
                            name,
                            ViewpointLibrary.FolderName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Collect(
                        document,
                        database,
                        childGroup,
                        path.Length == 0 ? name : path + PathSeparator + name,
                        false,
                        candidates);
                    continue;
                }

                var viewpoint = child as SavedViewpoint;
                if (viewpoint == null || viewpoint.Guid == Guid.Empty)
                {
                    continue;
                }

                candidates.Add(CreateCandidate(document, database, viewpoint, path));
            }
        }

        private static ViewpointImportCandidate CreateCandidate(
            Document document,
            IssueDatabase database,
            SavedViewpoint viewpoint,
            string folderPath)
        {
            var title = string.IsNullOrWhiteSpace(viewpoint.DisplayName)
                ? "Saved Viewpoint"
                : viewpoint.DisplayName.Trim();

            string level = string.Empty;
            string location = string.Empty;
            try
            {
                if (viewpoint.Viewpoint != null)
                {
                    ClashIntegrationService.GetGridDataForPoint(
                        document,
                        viewpoint.Viewpoint.Position,
                        out level,
                        out location);
                }
            }
            catch (Exception exception) when (IsViewpointReadError(exception))
            {
            }

            string commentText;
            string commentPreview;
            ReadComments(viewpoint, out commentText, out commentPreview);

            var sourceReference = CreateSourceReference(viewpoint.Guid);
            var alreadyImported = database.ContainsSourceReference(
                IssueSourceType.Viewpoint,
                sourceReference);

            return new ViewpointImportCandidate(
                viewpoint.Guid,
                folderPath,
                title,
                BuildDescription(folderPath, commentText),
                commentPreview,
                level,
                location,
                sourceReference,
                alreadyImported,
                viewpoint);
        }

        private static void ReadComments(
            SavedViewpoint viewpoint,
            out string fullText,
            out string preview)
        {
            var builder = new StringBuilder();
            try
            {
                foreach (Comment comment in viewpoint.Comments)
                {
                    var body = (comment.Body ?? string.Empty).Trim();
                    if (body.Length == 0)
                    {
                        continue;
                    }

                    var author = comment.Author == null
                        ? string.Empty
                        : (comment.Author.DisplayName ?? string.Empty).Trim();
                    if (builder.Length > 0)
                    {
                        builder.AppendLine();
                    }

                    builder.Append(author.Length == 0 ? body : author + ": " + body);
                }
            }
            catch (Exception exception) when (IsViewpointReadError(exception))
            {
            }

            fullText = builder.ToString();
            var single = fullText.Replace("\r", " ").Replace("\n", " ").Trim();
            preview = single.Length > MaxCommentPreviewLength
                ? single.Substring(0, MaxCommentPreviewLength) + "…"
                : single;
        }

        private static string BuildDescription(string folderPath, string commentText)
        {
            var builder = new StringBuilder();
            builder.Append("Imported from Navisworks Saved Viewpoint");
            if (!string.IsNullOrEmpty(folderPath))
            {
                builder.Append(" (").Append(folderPath).Append(")");
            }

            builder.Append(".");
            if (!string.IsNullOrEmpty(commentText))
            {
                builder.AppendLine();
                builder.AppendLine();
                builder.Append(commentText);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Jumps to the saved viewpoint and renders a snapshot of it. The caller
        /// is responsible for restoring the user's previous view afterwards.
        /// </summary>
        internal static Bitmap CaptureSnapshot(
            Document document,
            SavedViewpoint savedViewpoint)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (savedViewpoint == null)
            {
                throw new ArgumentNullException(nameof(savedViewpoint));
            }

            var view = document.ActiveView;
            if (view == null)
            {
                throw new InvalidOperationException(
                    "Navisworks does not have an active view.");
            }

            view.CopyViewpointFrom(savedViewpoint.Viewpoint, ViewChange.JumpCut);
            var image = view.GenerateImage(
                ImageGenerationStyle.ScenePlusOverlay,
                1280,
                720,
                true);
            if (image == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not return an image for this viewpoint.");
            }

            return image;
        }

        /// <summary>
        /// Copies the saved viewpoint into the BIM Issue Manager folder and links
        /// the copy to the issue, so deleting the issue never removes the user's
        /// original viewpoint.
        /// </summary>
        internal static bool TryLinkViewpointCopy(
            IssueDatabase database,
            Document document,
            SavedViewpoint original,
            Issue issue,
            out string errorMessage)
        {
            errorMessage = null;
            SavedViewpoint copy = null;
            try
            {
                copy = ViewpointLibrary.SaveFromViewpoint(
                    document,
                    original.Viewpoint,
                    ViewpointLibrary.CreateIssueName(issue));

                if (copy.Guid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "Navisworks did not assign an identifier to the saved viewpoint.");
                }

                database.UpdateViewpointReference(
                    issue.Id,
                    copy.Guid.ToString("D"));
                return true;
            }
            catch (Exception exception) when (IsViewpointOperationError(exception))
            {
                if (copy != null)
                {
                    ViewpointLibrary.TryRemove(document, copy.Guid);
                }

                errorMessage = exception.Message;
                return false;
            }
        }

        private static bool IsViewpointReadError(Exception exception)
        {
            return exception is InvalidOperationException
                || exception is ArgumentException
                || exception is ExternalException
                || exception is NullReferenceException;
        }

        private static bool IsViewpointOperationError(Exception exception)
        {
            return exception is DbException
                || exception is IOException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is NotSupportedException
                || exception is CanceledOperationException
                || exception is ExternalException;
        }
    }
}
