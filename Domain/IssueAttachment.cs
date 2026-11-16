using System;
using System.Globalization;
using System.IO;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class IssueAttachment
    {
        public Guid Id { get; }
        public Guid IssueId { get; }
        public string OriginalFileName { get; }
        public string RelativePath { get; }
        public long FileSizeBytes { get; }
        public DateTime CreatedAtUtc { get; }

        public string FileExtension
        {
            get
            {
                if (string.IsNullOrWhiteSpace(OriginalFileName))
                {
                    return string.Empty;
                }

                return (Path.GetExtension(OriginalFileName) ?? string.Empty).ToLowerInvariant();
            }
        }

        public string FormattedSize => FormatSize(FileSizeBytes);

        public static string FormatSize(long fileSizeBytes)
        {
            if (fileSizeBytes < 1024)
            {
                return fileSizeBytes.ToString(CultureInfo.InvariantCulture) + " B";
            }

            if (fileSizeBytes < 1024L * 1024)
            {
                return (fileSizeBytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB";
            }

            return (fileSizeBytes / (1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture) + " MB";
        }

        public IssueAttachment(
            Guid id,
            Guid issueId,
            string originalFileName,
            string relativePath,
            long fileSizeBytes,
            DateTime createdAtUtc)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(id));
            }

            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (string.IsNullOrWhiteSpace(originalFileName))
            {
                throw new ArgumentException("Original file name is required.", nameof(originalFileName));
            }

            if (string.IsNullOrWhiteSpace(relativePath))
            {
                throw new ArgumentException("Relative path is required.", nameof(relativePath));
            }

            if (fileSizeBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(fileSizeBytes));
            }

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Creation time must be UTC.", nameof(createdAtUtc));
            }

            Id = id;
            IssueId = issueId;
            OriginalFileName = originalFileName.Trim();
            RelativePath = relativePath.Trim();
            FileSizeBytes = fileSizeBytes;
            CreatedAtUtc = createdAtUtc;
        }
    }
}
