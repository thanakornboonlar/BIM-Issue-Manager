using System;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class IssueImage
    {
        public Guid Id { get; }
        public Guid IssueId { get; }
        public string RelativePath { get; }
        public DateTime CreatedAtUtc { get; }
        public int DisplayOrder { get; }

        internal IssueImage(
            Guid id,
            Guid issueId,
            string relativePath,
            DateTime createdAtUtc,
            int displayOrder = 0)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(id));
            }

            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (string.IsNullOrWhiteSpace(relativePath))
            {
                throw new ArgumentException("Image path is required.", nameof(relativePath));
            }

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Image creation time must be UTC.", nameof(createdAtUtc));
            }

            Id = id;
            IssueId = issueId;
            RelativePath = relativePath;
            CreatedAtUtc = createdAtUtc;
            DisplayOrder = displayOrder;
        }
    }
}
