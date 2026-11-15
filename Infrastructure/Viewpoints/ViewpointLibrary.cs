using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.DocumentParts;
using Autodesk.Navisworks.Api.Interop;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Viewpoints
{
    /// <summary>
    /// Keeps the saved viewpoints created for issues inside one folder of the
    /// Navisworks document so the model tree stays tidy and every issue can jump
    /// back to the view it was reported from.
    /// </summary>
    internal static class ViewpointLibrary
    {
        internal const string FolderName = "BIM Issue Manager";

        private const int MaxNameLength = 120;
        private const string NameSeparator = " \u00B7 ";

        internal static string CreateIssueName(Issue issue)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            var title = NormaliseName(issue.Title);
            var displayId = issue.DisplayId;
            var name = string.IsNullOrEmpty(displayId)
                ? title
                : displayId + NameSeparator + title;

            return name.Length > MaxNameLength
                ? name.Substring(0, MaxNameLength)
                : name;
        }

        internal static SavedViewpoint SaveFromCurrentView(
            Document document,
            string displayName)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            return Add(document, CaptureCurrentView(document), displayName);
        }

        internal static SavedViewpoint SaveFromViewpoint(
            Document document,
            Viewpoint viewpoint,
            string displayName)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (viewpoint == null)
            {
                throw new ArgumentNullException(nameof(viewpoint));
            }

            return Add(document, new SavedViewpoint(viewpoint), displayName);
        }

        /// <summary>
        /// Overwrites an existing issue viewpoint with the current view. Returns
        /// null when the referenced viewpoint is no longer in the document.
        /// </summary>
        internal static SavedViewpoint ReplaceFromCurrentView(
            Document document,
            Guid viewpointId,
            string displayName)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (viewpointId == Guid.Empty)
            {
                return null;
            }

            var savedViewpoints = document.SavedViewpoints;
            if (savedViewpoints == null || savedViewpoints.RootItem == null)
            {
                return null;
            }

            if (!TryFindInGroup(
                savedViewpoints.RootItem,
                viewpointId,
                out var parent,
                out var existingItem,
                out var index)
                || !(existingItem is SavedViewpoint existing)
                || index < 0)
            {
                return null;
            }

            var targetName = MakeUniqueName(parent, existing, displayName);
            try
            {
                savedViewpoints.ReplaceFromCurrentView(existing);
            }
            catch (ArgumentException)
            {
                // ReplaceFromCurrentView(SavedViewpoint) only searches the top-level Value
                // collection; items inside folders must be replaced via their parent group.
                ClearCurrentSavedViewpointIfMatching(savedViewpoints, viewpointId);
                using (var captured = CaptureCurrentView(document))
                {
                    captured.DisplayName = targetName;
                    ReplaceWithParent(savedViewpoints, parent, index, captured);
                }
            }

            return ResolveReplacedViewpoint(
                savedViewpoints,
                parent ?? savedViewpoints.RootItem,
                index,
                viewpointId,
                targetName);
        }

        /// <summary>
        /// Overwrites an existing issue viewpoint with a captured Viewpoint
        /// snapshot. Returns null when the referenced viewpoint is no longer in
        /// the document.
        /// </summary>
        internal static SavedViewpoint ReplaceFromViewpoint(
            Document document,
            Guid viewpointId,
            Viewpoint viewpoint,
            string displayName)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (viewpoint == null)
            {
                throw new ArgumentNullException(nameof(viewpoint));
            }

            if (viewpointId == Guid.Empty)
            {
                return null;
            }

            var savedViewpoints = document.SavedViewpoints;
            if (savedViewpoints == null || savedViewpoints.RootItem == null)
            {
                return null;
            }

            if (!TryFindInGroup(
                savedViewpoints.RootItem,
                viewpointId,
                out var parent,
                out var existingItem,
                out var index)
                || !(existingItem is SavedViewpoint)
                || index < 0)
            {
                return null;
            }

            var targetName = MakeUniqueName(parent, existingItem, displayName);
            ClearCurrentSavedViewpointIfMatching(savedViewpoints, viewpointId);

            using (var replacement = new SavedViewpoint(viewpoint) { DisplayName = targetName })
            {
                ReplaceWithParent(savedViewpoints, parent, index, replacement);
            }

            return ResolveReplacedViewpoint(
                savedViewpoints,
                parent ?? savedViewpoints.RootItem,
                index,
                viewpointId,
                targetName);
        }

        private static void ReplaceWithParent(
            DocumentSavedViewpoints savedViewpoints,
            GroupItem parent,
            int index,
            SavedViewpoint replacement)
        {
            if (parent == null || ReferenceEquals(parent, savedViewpoints.RootItem))
            {
                savedViewpoints.ReplaceWithCopy(index, replacement);
            }
            else
            {
                savedViewpoints.ReplaceWithCopy(parent, index, replacement);
            }
        }

        private static SavedViewpoint ResolveReplacedViewpoint(
            DocumentSavedViewpoints savedViewpoints,
            GroupItem container,
            int index,
            Guid originalGuid,
            string targetName)
        {
            SavedViewpoint updated = null;
            if (container != null && index >= 0 && index < container.Children.Count)
            {
                updated = container.Children[index] as SavedViewpoint;
            }

            if (updated == null && originalGuid != Guid.Empty)
            {
                updated = TryResolveByGuid(savedViewpoints, originalGuid) as SavedViewpoint;
            }

            if (updated != null && !string.Equals(updated.DisplayName, targetName, StringComparison.Ordinal))
            {
                savedViewpoints.EditDisplayName(updated, targetName);
            }

            return updated;
        }

        internal static bool TryRename(Document document, Issue issue)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            Guid viewpointId;
            if (!Guid.TryParse(issue.ViewpointReference, out viewpointId))
            {
                return false;
            }

            return TryRename(document, viewpointId, CreateIssueName(issue));
        }

        internal static bool TryRename(
            Document document,
            Guid viewpointId,
            string displayName)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (viewpointId == Guid.Empty)
            {
                return false;
            }

            var savedViewpoints = document.SavedViewpoints;
            if (savedViewpoints == null || savedViewpoints.RootItem == null)
            {
                return false;
            }

            if (!TryFindInGroup(
                savedViewpoints.RootItem,
                viewpointId,
                out var parent,
                out var existingItem,
                out _)
                || !(existingItem is SavedViewpoint))
            {
                return false;
            }

            var targetName = MakeUniqueName(parent, existingItem, displayName);
            if (!string.Equals(existingItem.DisplayName, targetName, StringComparison.Ordinal))
            {
                savedViewpoints.EditDisplayName(existingItem, targetName);
            }

            return true;
        }

        internal static bool TryRemove(Document document, Guid viewpointId)
        {
            return RemoveIfPresent(document, viewpointId);
        }

        /// <summary>
        /// Removes the viewpoint when it is still in the document.
        /// </summary>
        /// <returns>
        /// False only when a viewpoint was found but Navisworks refused to remove
        /// it; a viewpoint that is already gone counts as removed.
        /// </returns>
        internal static bool RemoveIfPresent(Document document, Guid viewpointId)
        {
            if (document == null || viewpointId == Guid.Empty)
            {
                return true;
            }

            var savedViewpoints = document.SavedViewpoints;
            if (savedViewpoints == null)
            {
                return true;
            }

            var item = TryResolveByGuid(savedViewpoints, viewpointId);
            GroupItem parent = null;
            var index = -1;

            if (item == null
                && !TryFindInGroup(
                    savedViewpoints.RootItem,
                    viewpointId,
                    out parent,
                    out item,
                    out index))
            {
                return true;
            }

            ClearCurrentSavedViewpointIfMatching(savedViewpoints, viewpointId);

            // SavedViewpoints.Remove(SavedItem) only searches the top-level Value
            // collection; viewpoints inside "BIM Issue Manager" (or any folder)
            // must be removed with their parent group.
            try
            {
                if (TryRemoveItem(savedViewpoints, item.Parent, item))
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            if (!TryFindInGroup(
                savedViewpoints.RootItem,
                viewpointId,
                out parent,
                out item,
                out index))
            {
                return true;
            }

            try
            {
                if (TryRemoveItem(savedViewpoints, parent, item))
                {
                    return true;
                }

                if (index >= 0)
                {
                    savedViewpoints.RemoveAt(parent, index);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            return !TryFindInGroup(
                savedViewpoints.RootItem,
                viewpointId,
                out _,
                out _,
                out _);
        }

        private static bool TryRemoveItem(
            DocumentSavedViewpoints savedViewpoints,
            GroupItem parent,
            SavedItem item)
        {
            if (item == null)
            {
                return true;
            }

            if (savedViewpoints.Remove(parent, item))
            {
                return true;
            }

            if (parent == null || ReferenceEquals(parent, savedViewpoints.RootItem))
            {
                return savedViewpoints.Remove(item);
            }

            return false;
        }

        private static void ClearCurrentSavedViewpointIfMatching(
            DocumentSavedViewpoints savedViewpoints,
            Guid viewpointId)
        {
            try
            {
                var current = savedViewpoints.CurrentSavedViewpoint;
                if (current != null && current.Guid == viewpointId)
                {
                    savedViewpoints.CurrentSavedViewpoint = null;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static SavedItem TryResolveByGuid(
            DocumentSavedViewpoints savedViewpoints,
            Guid viewpointId)
        {
            try
            {
                return savedViewpoints.ResolveGuid(viewpointId);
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

        private static bool TryFindInGroup(
            GroupItem group,
            Guid viewpointId,
            out GroupItem parent,
            out SavedItem found,
            out int index)
        {
            parent = null;
            found = null;
            index = -1;
            if (group == null)
            {
                return false;
            }

            var children = group.Children;
            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                if (child == null)
                {
                    continue;
                }

                if (child.Guid == viewpointId)
                {
                    parent = group;
                    found = child;
                    index = i;
                    return true;
                }

                var childGroup = child as GroupItem;
                if (childGroup != null
                    && TryFindInGroup(
                        childGroup,
                        viewpointId,
                        out parent,
                        out found,
                        out index))
                {
                    return true;
                }
            }

            return false;
        }

        private static SavedViewpoint Add(
            Document document,
            SavedViewpoint viewpoint,
            string displayName)
        {
            var savedViewpoints = document.SavedViewpoints;
            var folder = EnsureFolder(document);
            var knownGuids = new HashSet<Guid>();
            foreach (SavedItem child in folder.Children)
            {
                knownGuids.Add(child.Guid);
            }

            var previousCount = folder.Children.Count;
            savedViewpoints.AddCopy(folder, viewpoint);

            var created = FindNewChild(folder, knownGuids, previousCount);
            if (created == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not add the saved viewpoint to the \""
                        + FolderName
                        + "\" folder.");
            }

            savedViewpoints.EditDisplayName(
                created,
                MakeUniqueName(folder, created, displayName));
            return created;
        }

        private static GroupItem EnsureFolder(Document document)
        {
            var savedViewpoints = document.SavedViewpoints;
            var existing = FindFolder(savedViewpoints.RootItem);
            if (existing != null)
            {
                return existing;
            }

            var created = AddFolder(savedViewpoints);
            if (created == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not create the \"" + FolderName + "\" folder.");
            }

            try
            {
                created.SetGuiExpanded(LcOpSavedItemGuiState.eFLAG_GUI_EXPANDED);
            }
            catch (InvalidOperationException)
            {
            }
            catch (ArgumentException)
            {
            }

            return created;
        }

        private static GroupItem AddFolder(DocumentSavedViewpoints savedViewpoints)
        {
            var folder = new FolderItem { DisplayName = FolderName };

            try
            {
                savedViewpoints.Value.Add(folder);
                var added = FindFolder(savedViewpoints.RootItem);
                if (added != null)
                {
                    return added;
                }
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (NotSupportedException)
            {
            }

            savedViewpoints.AddCopy(folder);
            return FindFolder(savedViewpoints.RootItem);
        }

        private static GroupItem FindFolder(GroupItem root)
        {
            if (root == null)
            {
                return null;
            }

            foreach (SavedItem child in root.Children)
            {
                var group = child as GroupItem;
                if (group != null
                    && string.Equals(
                        (group.DisplayName ?? string.Empty).Trim(),
                        FolderName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return group;
                }
            }

            return null;
        }

        private static SavedViewpoint FindNewChild(
            GroupItem folder,
            ICollection<Guid> knownGuids,
            int previousCount)
        {
            foreach (SavedItem child in folder.Children)
            {
                var viewpoint = child as SavedViewpoint;
                if (viewpoint != null && !knownGuids.Contains(viewpoint.Guid))
                {
                    return viewpoint;
                }
            }

            if (folder.Children.Count > previousCount)
            {
                return folder.Children[folder.Children.Count - 1] as SavedViewpoint;
            }

            return null;
        }

        private static SavedViewpoint CaptureCurrentView(Document document)
        {
            if (document.ActiveView == null)
            {
                throw new InvalidOperationException(
                    "Navisworks does not have an active view.");
            }

            var captured = document.SavedViewpoints.CaptureRuntimeOverrides();
            if (captured == null)
            {
                throw new InvalidOperationException(
                    "Navisworks did not return a viewpoint for the current view.");
            }

            return captured;
        }

        private static string MakeUniqueName(
            GroupItem folder,
            SavedItem item,
            string displayName)
        {
            var name = NormaliseName(displayName);
            if (folder == null)
            {
                return name;
            }

            var candidate = name;
            var suffix = 2;
            while (HasSiblingName(folder, item, candidate))
            {
                candidate = name
                    + " ("
                    + suffix.ToString(CultureInfo.InvariantCulture)
                    + ")";
                suffix++;
            }

            return candidate;
        }

        private static bool HasSiblingName(
            GroupItem folder,
            SavedItem item,
            string displayName)
        {
            foreach (SavedItem child in folder.Children)
            {
                if (ReferenceEquals(child, item))
                {
                    continue;
                }

                if (string.Equals(
                    (child.DisplayName ?? string.Empty).Trim(),
                    displayName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NormaliseName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "Issue";
            }

            var builder = new StringBuilder(value.Length);
            foreach (var character in value.Trim())
            {
                builder.Append(char.IsControl(character) ? ' ' : character);
            }

            var name = builder.ToString().Trim();
            return name.Length == 0 ? "Issue" : name;
        }
    }
}
