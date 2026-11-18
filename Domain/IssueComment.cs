using System;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class IssueComment
    {
        public Guid Id { get; }
        internal Guid? LegacyImportId { get; }
        public Guid IssueId { get; }
        public string Author { get; }
        public string Body { get; }
        public DateTime CreatedAtUtc { get; }

        public IssueComment(Guid issueId, string author, string body)
            : this(Guid.NewGuid(), issueId, author, body, DateTime.UtcNow)
        {
        }

        internal IssueComment(
            Guid id,
            Guid issueId,
            string author,
            string body,
            DateTime createdAtUtc, Guid? legacyImportId = null)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("Comment ID is required.", nameof(id));
            }

            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                throw new ArgumentException("Comment text is required.", nameof(body));
            }

            if (createdAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("Creation time must be UTC.", nameof(createdAtUtc));
            }

            var resolvedAuthor = string.IsNullOrWhiteSpace(author)
                ? Environment.UserName
                : author;
            if (string.IsNullOrWhiteSpace(resolvedAuthor))
            {
                resolvedAuthor = "User";
            }

            Id = id;
            LegacyImportId = legacyImportId;
            IssueId = issueId;
            Author = resolvedAuthor.Trim();
            Body = body.Trim();
            CreatedAtUtc = createdAtUtc;
        }
    }
}
