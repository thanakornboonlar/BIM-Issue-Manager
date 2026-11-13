using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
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

        public IssueImage AddSnapshot(Guid issueId, Bitmap snapshot)
        {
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
            var temporaryPath = imagePath + ".tmp";
            try
            {
                snapshot.Save(temporaryPath, ImageFormat.Png);
                File.Move(temporaryPath, imagePath);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }

            try
            {
                return _database.AddIssueImage(issueId, imageId);
            }
            catch (Exception exception) when (IsDatabaseOperationError(exception))
            {
                try
                {
                    File.Delete(imagePath);
                }
                catch (Exception cleanupException) when (
                    cleanupException is IOException
                    || cleanupException is UnauthorizedAccessException)
                {
                    throw new IOException(
                        "The issue image could not be registered, and its temporary file could not be removed: "
                            + imagePath,
                        new AggregateException(exception, cleanupException));
                }

                throw;
            }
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
            _database.RemoveIssueImage(issueId, image.Id);
            try
            {
                File.Delete(imagePath);
            }
            catch (IOException exception)
            {
                throw new IOException(
                    "The snapshot was removed from the issue, but its image file could not be deleted: "
                        + imagePath,
                    exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                throw new IOException(
                    "The snapshot was removed from the issue, but its image file could not be deleted: "
                        + imagePath,
                    exception);
            }
        }

        public void DeleteIssue(Guid issueId)
        {
            var images = _database.DeleteIssue(issueId);
            var failures = new List<string>();
            foreach (var image in images)
            {
                var imagePath = GetImagePath(image);
                try
                {
                    File.Delete(imagePath);
                }
                catch (IOException exception)
                {
                    failures.Add(imagePath + ": " + exception.Message);
                }
                catch (UnauthorizedAccessException exception)
                {
                    failures.Add(imagePath + ": " + exception.Message);
                }
            }

            if (failures.Count > 0)
            {
                throw new IOException(
                    "The issue was deleted, but some attached image files could not be deleted: "
                        + string.Join(Environment.NewLine, failures));
            }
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
