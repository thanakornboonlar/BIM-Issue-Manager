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

        public Guid ReplaceImage(Guid issueId, IssueImage image, Bitmap replacement, Guid? editId = null)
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
            if (editId.HasValue && _database.HistoryExists(issueId, editId.Value))
            {
                var entry = _database.GetHistory(issueId).First(h => h.Id == editId.Value);
                var changed = entry.Changes.FirstOrDefault(change => change.FieldName == "ImageEdited");
                return Guid.TryParse(changed?.NewValue, out var existing) ? existing : image.Id;
            }
            if (!File.Exists(imagePath))
                throw new FileNotFoundException("Original image is missing.", imagePath);
            var newImageId = Guid.NewGuid();
            var newPath = GetImagePath(issueId, newImageId);
            MediaJournal.Add(_database, newPath, stage => replacement.Save(stage, ImageFormat.Png), () =>
            {
                MediaJournal.Remove(_database, new[] { imagePath },
                    () => _database.ReplaceIssueImageIdentity(issueId, image.Id, newImageId, editId ?? Guid.NewGuid()));
                return true;
            });
            return newImageId;
        }

        public IssueImage AddSnapshot(Guid issueId, Bitmap snapshot, Guid? importId = null, IssueImageRole? roleOverride = null)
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
                () => _database.AddIssueImage(issueId, imageId, roleOverride));
        }

        public bool SetImageRole(Guid issueId, Guid imageId, IssueImageRole role)
        {
            using var operation = _database.BeginWrite();
            return _database.SetIssueImageRole(issueId, imageId, role);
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

        internal void ApplySyncTombstone(DeletedIssueTombstone tombstone, Issue victim)
        {
            if (victim == null)
            {
                _database.ApplySyncTombstone(tombstone);
                return;
            }

            DatabaseDocumentDelete(victim, () => _database.ApplySyncTombstone(tombstone));
        }

        private void DatabaseDocumentDelete(Issue victim, Action delete)
        {
            Infrastructure.Viewpoints.DocumentRecovery.PrepareDelete(_database, victim);
            var attachments = new Infrastructure.Attachments.IssueAttachmentService(_database);
            var files = _database.GetIssueImages(victim.Id).Select(GetImagePath)
                .Concat(_database.GetIssueAttachments(victim.Id).Select(attachments.GetAttachmentPath));
            MediaJournal.Remove(_database, files.ToList(), delete);
        }

        private string GetImagePath(Guid issueId, Guid imageId)
        {
            return GetImagePath(
                issueId,
                imageId,
                IssueDatabase.GetRelativeImagePath(issueId, imageId));
        }

        internal bool ImportRemoteImageBytes(
            Guid issueId,
            Guid imageId,
            byte[] rawBytes,
            DateTime createdAtUtc,
            int? displayOrder = null,
            string imageRole = null)
        {
            if (issueId == Guid.Empty || imageId == Guid.Empty || rawBytes == null || rawBytes.Length == 0)
            {
                return false;
            }

            using var operation = _database.BeginWrite();
            var existing = _database.GetIssueImages(issueId).FirstOrDefault(i => i.Id == imageId);
            var targetPath = GetImagePath(issueId, imageId);
            if (existing != null && File.Exists(targetPath))
            {
                return false;
            }

            var isPng = rawBytes.Length >= 8
                && rawBytes[0] == 0x89
                && rawBytes[1] == 0x50
                && rawBytes[2] == 0x4E
                && rawBytes[3] == 0x47
                && rawBytes[4] == 0x0D
                && rawBytes[5] == 0x0A
                && rawBytes[6] == 0x1A
                && rawBytes[7] == 0x0A;

            byte[] pngBytes = null;
            if (isPng)
            {
                pngBytes = rawBytes;
            }
            else
            {
                try
                {
                    using var ms = new MemoryStream(rawBytes);
                    using var img = Image.FromStream(ms, useEmbeddedColorManagement: true, validateImageData: true);
                    using var outStream = new MemoryStream();
                    img.Save(outStream, ImageFormat.Png);
                    pngBytes = outStream.ToArray();
                }
                catch
                {
                    return false;
                }
            }

            if (existing != null)
            {
                MediaJournal.Add(_database, targetPath, stage => File.WriteAllBytes(stage, pngBytes), () => true);
                return false;
            }

            return MediaJournal.Add(
                _database,
                targetPath,
                stage => File.WriteAllBytes(stage, pngBytes),
                () => _database.ImportImageFromSync(issueId, imageId, createdAtUtc, displayOrder, imageRole));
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
