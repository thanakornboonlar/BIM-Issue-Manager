using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Images
{
    internal sealed class IssueImageService
    {
        private readonly IssueDatabase _database;

        public IssueImageService(IssueDatabase database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        public IList<IssueImage> GetIssueImages(Guid issueId)
        {
            return _database.GetIssueImages(issueId);
        }

        public bool ReorderImages(Guid issueId, IList<Guid> orderedImageIds)
        {
            return _database.ReorderIssueImages(issueId, orderedImageIds);
        }

        public void RegisterImageEdit(Guid issueId, IssueImage image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            if (image.IssueId != issueId)
            {
                throw new ArgumentException(
                    "The image does not belong to the selected issue.",
                    nameof(image));
            }

            _database.UpdateIssueImage(issueId, image.Id);
        }

        public void ReplaceImage(Guid issueId, IssueImage image, Bitmap replacement, Guid? editId = null)
        {
            using var operation = _database.BeginWrite();
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            if (replacement == null)
            {
                throw new ArgumentNullException(nameof(replacement));
            }

            if (image.IssueId != issueId)
            {
                throw new ArgumentException(
                    "The image does not belong to the selected issue.",
                    nameof(image));
            }

            var imagePath = GetImagePath(image);
            if (editId.HasValue && _database.HistoryExists(issueId, editId.Value)) return;
            MediaJournal.Replace(_database, imagePath, stage => replacement.Save(stage, ImageFormat.Png),
                operationId => _database.UpdateIssueImage(issueId, image.Id, operationId), editId);
        }

        public IssueImage AddSnapshot(Guid issueId, Bitmap snapshot, Guid? importId = null)
        {
            using var operation = _database.BeginWrite();
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var imageId = importId ?? Guid.NewGuid();
            if (importId.HasValue)
            {
                _database.HasMediaReference(true, issueId, imageId, IssueDatabase.GetRelativeImagePath(issueId, imageId));
                var existing = _database.GetIssueImages(issueId).SingleOrDefault(i => i.Id == imageId);
                if (existing != null)
                {
                    if (!File.Exists(GetImagePath(existing))) throw new IOException("Imported snapshot file is missing.");
                    using var encoded = new MemoryStream();
                    snapshot.Save(encoded, ImageFormat.Png);
                    encoded.Position = 0;
                    if (ContentIdentity.Digest(encoded) != ContentIdentity.DigestFile(GetImagePath(existing)))
                        throw new InvalidDataException("Snapshot identity conflict.");
                    return existing;
                }
            }
            var imagePath = GetImagePath(issueId, imageId);
            return MediaJournal.Add(_database, imagePath, stage => snapshot.Save(stage, ImageFormat.Png),
                () => _database.AddIssueImage(issueId, imageId));
        }

        public string GetImagePath(IssueImage image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            return GetImagePath(image.IssueId, image.Id, image.RelativePath);
        }

        public void RemoveImage(Guid issueId, IssueImage image)
        {
            using var operation = _database.BeginWrite();
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            if (image.IssueId != issueId)
            {
                throw new ArgumentException(
                    "The image does not belong to the selected issue.",
                    nameof(image));
            }

            var imagePath = GetImagePath(image);
            MediaJournal.Remove(_database, new[] { imagePath }, () => _database.RemoveIssueImage(issueId, image.Id));
        }

        public void DeleteIssue(Guid issueId)
        {
            DeleteIssues(new[] { issueId });
        }

        public void DeleteIssues(IEnumerable<Guid> issueIds)
        {
            using var operation = _database.BeginWrite();
            if (issueIds == null)
            {
                throw new ArgumentNullException(nameof(issueIds));
            }

            var targets = issueIds.Where(id => id != Guid.Empty).Distinct().ToList();
            if (targets.Count == 0)
            {
                return;
            }

            var ids = new HashSet<Guid>(targets);
            foreach (var issue in _database.GetAll().Where(i => ids.Contains(i.Id)))
                Infrastructure.Viewpoints.DocumentRecovery.PrepareDelete(_database, issue);
            var attachments = new Infrastructure.Attachments.IssueAttachmentService(_database);
            var files = targets.SelectMany(id => _database.GetIssueImages(id).Select(GetImagePath)
                .Concat(_database.GetIssueAttachments(id).Select(attachments.GetAttachmentPath)));
            MediaJournal.Remove(_database, files.ToList(), () => _database.BatchDeleteIssues(targets));
        }

        private string GetImagePath(Guid issueId, Guid imageId)
        {
            return GetImagePath(
                issueId,
                imageId,
                IssueDatabase.GetRelativeImagePath(issueId, imageId));
        }

        private string GetImagePath(Guid issueId, Guid imageId, string relativePath)
        {
            var expectedPath = IssueDatabase.GetRelativeImagePath(issueId, imageId);
            if (!string.Equals(relativePath, expectedPath, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "The database contains an invalid issue image path.");
            }

            return Path.Combine(
                _database.ImageStorageDirectory,
                "images",
                issueId.ToString("D"),
                imageId.ToString("D") + ".png");
        }

    }
}
