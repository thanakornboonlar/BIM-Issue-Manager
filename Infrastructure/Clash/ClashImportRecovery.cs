using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Viewpoints;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    internal static class ClashImportRecovery
    {
        private const string Field = "Clash import";
        internal static Guid Snapshot(Guid issue, int n) =>
            ImportIdentity.For(issue.ToString("D"), "clash capture " + n.ToString(CultureInfo.InvariantCulture));

        internal static IList<IssueHistoryChange> Intent(IClashResult item, bool media, int editorImages)
        {
            return new[]
            {
                new IssueHistoryChange(Field, "", media ? "Pending capture" : "Pending push"),
                new IssueHistoryChange("Original clash status", "", item.Status.ToString()),
                new IssueHistoryChange("Original clash assignee", "", item.AssignedTo?.DisplayName ?? ""),
                new IssueHistoryChange("Requested editor images", "", editorImages.ToString(CultureInfo.InvariantCulture))
            };
        }

        internal static bool IsPending(IssueDatabase db, Issue issue)
        {
            if (issue == null || issue.SourceType != IssueSourceType.Clash) return false;
            var history = db.GetHistory(issue.Id);
            return history.Any(h => h.Action == IssueHistoryAction.Created && h.Changes.Any(c => c.FieldName == Field)) &&
                !history.Any(h => h.Id == ImportIdentity.For("clash completed", issue.Id.ToString("D")));
        }

        // Replay uses the current issue and only fills missing steps. A conflicting external edit stays pending.
        internal static IList<string> Resume(IssueDatabase db, Document doc, IClashResult clash, Issue issue, Viewpoint view = null, System.Drawing.Bitmap captured = null)
        {
            using var write = db.BeginWrite();
            void CheckOwner()
            {
                db.EnsureWritable();
                DocumentRecovery.Key(db, doc);
            }
            CheckOwner();
            var warnings = new List<string>();
            var intent = db.GetHistory(issue.Id).Single(h => h.Action == IssueHistoryAction.Created).Changes;
            string Value(string key) => intent.First(c => c.FieldName == key).NewValue;
            var pushed = ImportIdentity.For("clash pushed", issue.Id.ToString("D"));
            if (!db.HistoryExists(issue.Id, pushed))
            {
                string assignee = (clash.AssignedTo?.DisplayName ?? "").Trim();
                if ((ClashIntegrationService.ShouldPushIssueStatus(issue.Status, clash.Status, true) &&
                    clash.Status.ToString() != Value("Original clash status")) ||
                    (assignee != Value("Original clash assignee").Trim() && assignee != (issue.Assignee ?? "").Trim()))
                    warnings.Add("The clash was edited after import. Review its status and assignee.");
                else if (!ClashIntegrationService.TryPushIssueToClash(doc, issue, out var detail, preserveResolvedClashStatus: true, beforeMutation: CheckOwner))
                    warnings.Add("Clash update pending: " + detail);
                else db.RecordImportStep(issue.Id, Field, "Clash updated", pushed);
            }
            if (Value(Field) == "Pending capture")
            {
                clash = ClashIntegrationService.FindClashResultByReference(doc, issue.SourceReference);
                if (clash == null)
                {
                    warnings.Add("The clash could not be found for snapshot and viewpoint capture.");
                    return warnings;
                }
                var images = new IssueImageService(db);
                var ids = db.GetIssueImages(issue.Id).Select(i => i.Id).ToList();
                if (!ids.Contains(Snapshot(issue.Id, -1)))
                {
                    try
                    {
                        CheckOwner();
                        using var bitmap = captured == null ? ClashIntegrationService.CaptureClashSnapshot(doc, clash) : null;
                        images.AddSnapshot(issue.Id, captured ?? bitmap, Snapshot(issue.Id, -1));
                    }
                    catch (Exception e) when (ClashIntegrationService.IsImageOperationError(e))
                    { warnings.Add("Clash snapshot pending: " + e.Message); }
                }
                var count = int.Parse(Value("Requested editor images"), CultureInfo.InvariantCulture);
                for (int n = 0; n < count; n++)
                    if (!ids.Contains(Snapshot(issue.Id, n))) warnings.Add("Editor capture " + (n + 1) + " needs recapture.");
                if (string.IsNullOrWhiteSpace(issue.ViewpointReference) &&
                    !ClashIntegrationService.TrySaveIssueViewpoint(db, doc, clash, issue, out var detail, view))
                    warnings.Add("Viewpoint pending: " + detail);
            }
            if (warnings.Count == 0)
                db.RecordImportStep(issue.Id, Field, "Completed", ImportIdentity.For("clash completed", issue.Id.ToString("D")));
            return warnings;
        }
    }
}
