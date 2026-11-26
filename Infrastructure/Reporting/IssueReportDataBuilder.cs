using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Reporting
{
    internal static class IssueReportDataBuilder
    {
        public static ReportDataSet Build(
            IssueDatabase database,
            IssueImageService imageService,
            IssueAttachmentService attachmentService,
            IList<CustomFieldDefinition> activeCustomFields,
            IEnumerable<Issue> scopedIssues,
            bool includeDrafts)
        {
            var items = new List<ReportIssueItem>();
            if (database == null || scopedIssues == null)
            {
                return new ReportDataSet(items);
            }

            var fields = activeCustomFields != null
                ? activeCustomFields
                    .Where(f => f != null && f.IsActive)
                    .OrderBy(f => f.DisplayOrder)
                    .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<CustomFieldDefinition>();

            IList<TeamMemberEntry> teamMembers = null;
            try
            {
                teamMembers = TeamDirectoryService.Load()?.Members;
            }
            catch
            {
                teamMembers = null;
            }

            foreach (var issue in scopedIssues)
            {
                if (issue == null)
                {
                    continue;
                }

                if (!includeDrafts && !issue.IsPublished)
                {
                    continue;
                }

                byte[] imageBytes = null;
                byte[] secondaryImageBytes = null;
                if (imageService != null)
                {
                    var issueImages = imageService.GetIssueImages(issue.Id);
                    imageBytes = ReadIssueImageBytes(imageService, issueImages, 0);
                    if (issueImages != null && issueImages.Count >= 2)
                    {
                        secondaryImageBytes = ReadIssueImageBytes(imageService, issueImages, issueImages.Count - 1);
                    }
                }

                var cfPairs = new List<KeyValuePair<string, string>>();
                foreach (var field in fields)
                {
                    var raw = issue.GetCustomFieldValue(field.Id);
                    var formatted = FormatCustomFieldValue(field, raw);
                    if (!string.IsNullOrWhiteSpace(formatted))
                    {
                        cfPairs.Add(new KeyValuePair<string, string>(field.Name, formatted));
                    }
                }

                IssueComment latestComment = null;
                try
                {
                    var comments = database.GetComments(issue.Id);
                    if (comments != null && comments.Count > 0)
                    {
                        latestComment = comments[comments.Count - 1];
                    }
                }
                catch
                {
                }

                IList<IssueAttachment> attachments = new List<IssueAttachment>();
                if (attachmentService != null)
                {
                    try
                    {
                        attachments = attachmentService.GetAttachments(issue.Id);
                    }
                    catch
                    {
                        attachments = new List<IssueAttachment>();
                    }
                }

                var assigneeDisplay = string.Empty;
                if (!string.IsNullOrWhiteSpace(issue.Assignee))
                {
                    if (teamMembers != null && teamMembers.Count > 0)
                    {
                        var canonical = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, issue.Assignee, out var matched);
                        assigneeDisplay = TeamDirectoryService.FormatMemberCompactBadge(matched, canonical);
                    }
                    else
                    {
                        assigneeDisplay = issue.Assignee.Trim();
                    }
                }

                items.Add(new ReportIssueItem(
                    issue,
                    imageBytes,
                    cfPairs,
                    latestComment,
                    attachments,
                    assigneeDisplay,
                    secondaryImageBytes));
            }

            return new ReportDataSet(items);
        }

        private static byte[] ReadIssueImageBytes(IssueImageService imageService, IList<IssueImage> images, int index)
        {
            if (imageService == null || images == null || index < 0 || index >= images.Count)
            {
                return null;
            }

            var path = imageService.GetImagePath(images[index]);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static string FormatCustomFieldValue(CustomFieldDefinition field, string raw)
        {
            if (field == null || string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            switch (field.FieldType)
            {
                case CustomFieldType.Checkbox:
                    return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase)
                        ? Loc.Get("Common.Yes")
                        : Loc.Get("Common.No");

                case CustomFieldType.Date:
                    if (DateTime.TryParseExact(
                            raw,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out var date)
                        || DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
                    {
                        return Loc.FormatShortDate(date);
                    }

                    return raw;

                default:
                    return raw;
            }
        }
    }
}
