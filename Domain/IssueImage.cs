using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public enum IssueImageRole
    {
        None = 0,
        Before = 1,
        After = 2
    }

    public sealed class IssueImage
    {
        public Guid Id { get; }
        public Guid IssueId { get; }
        public string RelativePath { get; }
        public DateTime CreatedAtUtc { get; }
        public int DisplayOrder { get; }
        public IssueImageRole ImageRole { get; }

        internal IssueImage(
            Guid id,
            Guid issueId,
            string relativePath,
            DateTime createdAtUtc,
            int displayOrder = 0,
            IssueImageRole imageRole = IssueImageRole.None)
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
            ImageRole = imageRole;
        }
    }

    internal static class IssueImageRoleHelper
    {
        internal static IssueImageRole ParseStorageString(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return IssueImageRole.None;
            }

            var trimmed = raw.Trim();
            if (string.Equals(trimmed, "Before", StringComparison.OrdinalIgnoreCase))
            {
                return IssueImageRole.Before;
            }

            if (string.Equals(trimmed, "After", StringComparison.OrdinalIgnoreCase))
            {
                return IssueImageRole.After;
            }

            return IssueImageRole.None;
        }

        internal static string ToStorageString(IssueImageRole role)
        {
            switch (role)
            {
                case IssueImageRole.Before: return "Before";
                case IssueImageRole.After: return "After";
                default: return string.Empty;
            }
        }

        internal static string NormalizeStorageString(string raw)
        {
            return ToStorageString(ParseStorageString(raw));
        }

        internal static void ResolveBeforeAfterIndices(
            IList<IssueImage> images,
            out int beforeIndex,
            out int afterIndex)
        {
            beforeIndex = -1;
            afterIndex = -1;
            if (images == null || images.Count == 0)
            {
                return;
            }

            for (int i = 0; i < images.Count; i++)
            {
                if (images[i] != null && images[i].ImageRole == IssueImageRole.Before)
                {
                    beforeIndex = i;
                    break;
                }
            }

            if (beforeIndex < 0)
            {
                // Pick earliest CreatedAtUtc; tie-break by highest DisplayOrder (oldest position)
                for (int i = 0; i < images.Count; i++)
                {
                    if (images[i] == null) continue;
                    if (beforeIndex < 0
                        || images[i].CreatedAtUtc < images[beforeIndex].CreatedAtUtc
                        || (images[i].CreatedAtUtc == images[beforeIndex].CreatedAtUtc
                            && images[i].DisplayOrder >= images[beforeIndex].DisplayOrder))
                    {
                        beforeIndex = i;
                    }
                }
            }

            for (int i = 0; i < images.Count; i++)
            {
                if (images[i] != null && i != beforeIndex && images[i].ImageRole == IssueImageRole.After)
                {
                    afterIndex = i;
                    break;
                }
            }

            if (afterIndex < 0 && images.Count >= 2)
            {
                // Pick latest CreatedAtUtc distinct from beforeIndex; tie-break by lowest DisplayOrder (newest position)
                for (int i = 0; i < images.Count; i++)
                {
                    if (images[i] == null || i == beforeIndex) continue;
                    if (afterIndex < 0
                        || images[i].CreatedAtUtc > images[afterIndex].CreatedAtUtc
                        || (images[i].CreatedAtUtc == images[afterIndex].CreatedAtUtc
                            && images[i].DisplayOrder < images[afterIndex].DisplayOrder))
                    {
                        afterIndex = i;
                    }
                }
            }
        }

        internal static void ResolveBeforeAfter(
            IList<IssueImage> images,
            out IssueImage beforeImage,
            out IssueImage afterImage)
        {
            int bIdx;
            int aIdx;
            ResolveBeforeAfterIndices(images, out bIdx, out aIdx);
            beforeImage = bIdx >= 0 && bIdx < images.Count ? images[bIdx] : null;
            afterImage = aIdx >= 0 && aIdx < images.Count ? images[aIdx] : null;
        }
    }
}
