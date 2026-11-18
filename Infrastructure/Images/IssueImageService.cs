using System;
using System.Collections.Generic;
using System.Data.Common;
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

        public void ReplaceImage(Guid issueId, IssueImage image, Bitmap replacement)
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
            var temporaryPath = imagePath + ".tmp";
            var backupPath = imagePath + ".bak";
            var keepBackup = false;
            try
            {
                replacement.Save(temporaryPath, ImageFormat.Png);
                if (File.Exists(imagePath))
                {
                    File.Replace(temporaryPath, imagePath, backupPath, true);
                }
                else
                {
                    File.Move(temporaryPath, imagePath);
                }

                try
                {
                    _database.UpdateIssueImage(issueId, image.Id);
                }
                catch (Exception exception) when (IsDatabaseOperationError(exception))
                {
                    try
                    {
                        if (File.Exists(backupPath))
                        {
                            File.Replace(backupPath, imagePath, null);
                        }
                    }
                    catch (Exception rollbackException) when (
                        rollbackException is IOException
                        || rollbackException is UnauthorizedAccessException)
                    {
                        keepBackup = true;
                        throw new IOException(
                            "The image was updated but the issue could not record the change, "
                                + "and the previous image could not be restored. "
                                + "The previous image is kept at: "
                                + backupPath,
                            new AggregateException(exception, rollbackException));
                    }

                    throw;
                }
            }
            finally
            {
                TryDeleteFile(temporaryPath);
                if (!keepBackup)
                {
                    TryDeleteFile(backupPath);
                }
            }
        }

        public IssueImage AddSnapshot(Guid issueId, Bitmap snapshot)
        {
            using var operation = _database.BeginWrite();
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var imageId = Guid.NewGuid();
            var relativePath = IssueDatabase.GetRelativeImagePath(issueId, imageId);
            var imageDirectory = Path.Combine(
                _database.ImageStorageDirectory,
                "images",
                issueId.ToString("D"));
            Directory.CreateDirectory(imageDirectory);

            var imagePath = GetImagePath(issueId, imageId);
            return ManagedMediaFiles.Add(imagePath, stage => snapshot.Save(stage, ImageFormat.Png),
                () => _database.AddIssueImage(issueId, imageId),
                () => _database.GetIssueImages(issueId).Any(x => x.Id == imageId));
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
            ManagedMediaFiles.Remove(new[] { imagePath }, () => _database.RemoveIssueImage(issueId, image.Id));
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

            var attachments = new Infrastructure.Attachments.IssueAttachmentService(_database);
            var files = targets.SelectMany(id => _database.GetIssueImages(id).Select(GetImagePath)
                .Concat(_database.GetIssueAttachments(id).Select(attachments.GetAttachmentPath)));
            ManagedMediaFiles.Remove(files.ToList(), () => _database.BatchDeleteIssues(targets));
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

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is UnauthorizedAccessException)
            {
                // Keep the original exception; leftover temp/backup files are harmless.
            }
        }

        private static bool IsDatabaseOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidOperationException
                || exception is InvalidDataException
                || exception is FormatException
                || exception is ArgumentException
                || exception is IOException
                || exception is UnauthorizedAccessException;
        }
    }
}
