using System;
using Autodesk.Navisworks.Api;

namespace BIMIssueManager.AddIn.Infrastructure.Viewpoints
{
    /// <summary>
    /// A Navisworks Saved Viewpoint that can be converted into an issue.
    /// </summary>
    internal sealed class ViewpointImportCandidate
    {
        public ViewpointImportCandidate(
            Guid viewpointGuid,
            string folderPath,
            string title,
            string description,
            string commentPreview,
            string level,
            string location,
            string sourceReference,
            bool isAlreadyImported,
            SavedViewpoint savedViewpoint)
        {
            ViewpointGuid = viewpointGuid;
            FolderPath = folderPath ?? string.Empty;
            Title = title ?? string.Empty;
            Description = description ?? string.Empty;
            CommentPreview = commentPreview ?? string.Empty;
            Level = level ?? string.Empty;
            Location = location ?? string.Empty;
            SourceReference = sourceReference ?? string.Empty;
            IsAlreadyImported = isAlreadyImported;
            SavedViewpoint = savedViewpoint
                ?? throw new ArgumentNullException(nameof(savedViewpoint));
        }

        public bool IsSelected { get; set; }
        public Guid ViewpointGuid { get; }
        public string FolderPath { get; }
        public string Title { get; set; }
        public string Description { get; }
        public string CommentPreview { get; }
        public string Level { get; set; }
        public string Location { get; set; }
        public string SourceReference { get; }
        public bool IsAlreadyImported { get; set; }

        public string FolderDisplay
        {
            get { return FolderPath.Length == 0 ? "(root)" : FolderPath; }
        }

        public string StateDisplay
        {
            get { return IsAlreadyImported ? "Already Imported" : "Ready"; }
        }

        public SavedViewpoint SavedViewpoint { get; }
    }
}
