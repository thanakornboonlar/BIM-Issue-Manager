using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    internal sealed class AutoVerifyClashCandidate
    {
        public AutoVerifyClashCandidate(
            Issue issue,
            ClashResultStatus clashStatus,
            int imageCount,
            bool hasVerificationPhoto,
            bool canCurrentUserClose,
            bool isSelected)
        {
            Issue = issue ?? throw new ArgumentNullException(nameof(issue));
            ClashStatus = clashStatus;
            ImageCount = imageCount;
            HasVerificationPhoto = hasVerificationPhoto;
            CanCurrentUserClose = canCurrentUserClose;
            IsSelected = isSelected;
        }

        public Issue Issue { get; }
        public ClashResultStatus ClashStatus { get; }
        public int ImageCount { get; }
        public bool HasVerificationPhoto { get; }
        public bool CanCurrentUserClose { get; }
        public bool IsSelected { get; set; }

        public string IssueDisplayId => Issue.DisplayId;
        public string Title => Issue.Title;
        public string Assignee => Issue.Assignee;
    }

    /// <summary>
    /// Detects open issues whose linked Navisworks Clash Detective results have become
    /// Resolved or Approved (typically after an updated NWC reload and Clash re-run).
    /// </summary>
    internal static class ClashAutoVerifyService
    {
        public static IList<AutoVerifyClashCandidate> FindResolvedOpenIssues(
            Document document,
            IssueDatabase database,
            Func<Issue, bool> canCloseIssue,
            bool requirePhotoDefaultSelection = true)
        {
            if (document == null || document.IsClear || database == null)
            {
                return new List<AutoVerifyClashCandidate>();
            }

            var syncRows = ClashIntegrationService.LoadSyncRows(document, database, compareForPush: false);
            var imageService = new IssueImageService(database);
            return BuildCandidatesFromSyncRows(
                syncRows,
                id => imageService.GetIssueImages(id),
                canCloseIssue,
                requirePhotoDefaultSelection);
        }

        internal static IList<AutoVerifyClashCandidate> BuildCandidatesFromSyncRows(
            IEnumerable<ClashSyncRow> syncRows,
            Func<Guid, IList<IssueImage>> imageLookup,
            Func<Issue, bool> canCloseIssue,
            bool requirePhotoDefaultSelection = true)
        {
            var result = new List<AutoVerifyClashCandidate>();
            if (syncRows == null)
            {
                return result;
            }

            foreach (var row in syncRows)
            {
                if (row?.Issue == null || !row.ClashStatus.HasValue)
                {
                    continue;
                }

                if (row.Issue.Status == IssueStatus.Closed)
                {
                    continue;
                }

                var clashStatus = row.ClashStatus.Value;
                if (clashStatus != ClashResultStatus.Resolved && clashStatus != ClashResultStatus.Approved)
                {
                    continue;
                }

                var images = imageLookup?.Invoke(row.Issue.Id) ?? new List<IssueImage>();
                var hasVerificationPhoto = images.Count >= 2
                    || images.Any(img => img != null && img.CreatedAtUtc > row.Issue.CreatedAtUtc.AddMinutes(1));
                var canClose = canCloseIssue == null || canCloseIssue(row.Issue);
                var defaultSelected = canClose && (!requirePhotoDefaultSelection || hasVerificationPhoto);

                result.Add(new AutoVerifyClashCandidate(
                    row.Issue,
                    clashStatus,
                    images.Count,
                    hasVerificationPhoto,
                    canClose,
                    defaultSelected));
            }

            return result;
        }
    }
}
