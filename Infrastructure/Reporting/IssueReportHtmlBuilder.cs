using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Reporting
{
    internal static class IssueReportHtmlBuilder
    {
        public static string BuildHtml(ReportOptions options, ReportDataSet dataSet)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (dataSet == null)
            {
                throw new ArgumentNullException(nameof(dataSet));
            }

            var pageSizeCss = options.Landscape ? "A4 landscape" : "A4 portrait";
            var projectName = string.IsNullOrWhiteSpace(options.ProjectName)
                ? Loc.Get("Common.AppTitle")
                : options.ProjectName.Trim();
            var docCode = string.IsNullOrWhiteSpace(options.DocumentCode)
                ? "BIM-ISSUE-REPORT"
                : options.DocumentCode.Trim();
            var preparedBy = string.IsNullOrWhiteSpace(options.PreparedBy)
                ? Loc.ResolveActorName()
                : options.PreparedBy.Trim();
            var dateStr = Loc.FormatShortDate(DateTime.Today);
            var logoTag = TryBuildLogoImgTag(options.LogoPath);

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"" + (Loc.IsThai ? "th" : "en") + "\">");
            sb.AppendLine("<head>");
            sb.AppendLine("  <meta charset=\"UTF-8\" />");
            sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\" />");
            sb.AppendLine("  <title>" + Enc(projectName) + " - " + Enc(docCode) + "</title>");
            sb.AppendLine("  <style>");
            sb.AppendLine("    @page { size: " + pageSizeCss + "; margin: 12mm; }");
            sb.AppendLine("    * { box-sizing: border-box; }");
            sb.AppendLine("    body { margin: 0; padding: 20px; background: #EEF2F7; color: #0F172A; font-family: 'Segoe UI', Tahoma, sans-serif; font-size: 12.5px; line-height: 1.45; }");
            sb.AppendLine("    .sheet { max-width: " + (options.Landscape ? "1060px" : "800px") + "; margin: 0 auto; background: #FFFFFF; padding: 28px 32px; border: 1px solid #CBD5E1; box-shadow: 0 8px 24px rgba(15,23,42,0.12); }");
            sb.AppendLine("    .toolbar-print { max-width: " + (options.Landscape ? "1060px" : "800px") + "; margin: 0 auto 12px; display: flex; justify-content: flex-end; gap: 8px; }");
            sb.AppendLine("    .btn-print { background: #0F6CBD; color: #FFFFFF; border: none; border-radius: 5px; padding: 8px 16px; font-family: inherit; font-weight: 600; cursor: pointer; }");
            sb.AppendLine("    .hdr { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #0F6CBD; padding-bottom: 12px; margin-bottom: 16px; gap: 16px; }");
            sb.AppendLine("    .hdr-brand { display: flex; align-items: flex-start; gap: 12px; }");
            sb.AppendLine("    .hdr-logo { max-height: 48px; max-width: 140px; object-fit: contain; }");
            sb.AppendLine("    .hdr-kicker { font-size: 10.5px; font-weight: 700; color: #0F6CBD; text-transform: uppercase; letter-spacing: 0.5px; }");
            sb.AppendLine("    .hdr h1 { margin: 2px 0 4px; font-size: 18px; }");
            sb.AppendLine("    .hdr-meta { font-size: 11.5px; color: #475569; text-align: right; white-space: nowrap; }");
            sb.AppendLine("    .kpi-grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px; margin-bottom: 14px; }");
            sb.AppendLine("    .kpi-card { background: #F7F9FC; border: 1px solid #E2E8F0; border-radius: 6px; padding: 8px 12px; }");
            sb.AppendLine("    .kpi-lbl { font-size: 10px; font-weight: 700; color: #7B8794; text-transform: uppercase; }");
            sb.AppendLine("    .kpi-val { font-size: 20px; font-weight: 700; margin-top: 2px; }");
            sb.AppendLine("    .chart-box { background: #F7F9FC; border: 1px solid #E2E8F0; border-radius: 6px; padding: 10px 14px; margin-bottom: 16px; }");
            sb.AppendLine("    .pill { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 10.5px; font-weight: 700; white-space: nowrap; }");
            sb.AppendLine("    .st-Open { background: #E6F6F9; color: #0E7490; }");
            sb.AppendLine("    .st-InProgress { background: #FDF3E3; color: #B45309; }");
            sb.AppendLine("    .st-Pending { background: #E7F6EC; color: #15803D; }");
            sb.AppendLine("    .st-InReview { background: #FEF9C3; color: #9A6700; }");
            sb.AppendLine("    .st-Closed { background: #EEF1F5; color: #475569; }");
            sb.AppendLine("    .pr-Critical { background: #FDECEA; color: #991B1B; }");
            sb.AppendLine("    .pr-High { background: #FDF3E3; color: #B45309; }");
            sb.AppendLine("    .pr-Normal { background: #E8F1FB; color: #0B5AA0; }");
            sb.AppendLine("    .pr-Low { background: #EEF1F5; color: #475569; }");
            sb.AppendLine("    .draft-badge { background: #FDF3E3; color: #B45309; border: 1px dashed #D97706; }");
            sb.AppendLine("    table { width: 100%; border-collapse: collapse; margin-top: 8px; }");
            sb.AppendLine("    th { background: #F7F9FC; border-bottom: 2px solid #CBD5E1; padding: 7px 8px; text-align: left; font-size: 10.5px; color: #475569; text-transform: uppercase; }");
            sb.AppendLine("    td { padding: 7px 8px; border-bottom: 1px solid #E2E8F0; vertical-align: top; font-size: 12px; }");
            sb.AppendLine("    .issue-card { border: 1px solid #CBD5E1; border-radius: 6px; padding: 12px; margin-bottom: 12px; display: grid; grid-template-columns: 220px 1fr; gap: 14px; break-inside: avoid; page-break-inside: avoid; }");
            sb.AppendLine("    .issue-card.no-img { grid-template-columns: 1fr; }");
            sb.AppendLine("    .issue-thumb { width: 100%; max-height: 165px; object-fit: contain; background: #0F172A; border-radius: 4px; border: 1px solid #E2E8F0; }");
            sb.AppendLine("    .ba-pair { display: grid; grid-template-columns: 1fr 1fr; gap: 6px; }");
            sb.AppendLine("    .ba-slot { display: flex; flex-direction: column; gap: 3px; }");
            sb.AppendLine("    .ba-tag { font-size: 9.5px; font-weight: 700; text-align: center; border-radius: 999px; padding: 1px 6px; }");
            sb.AppendLine("    .ba-before { background: #FDECEA; color: #B42318; }");
            sb.AppendLine("    .ba-after { background: #E7F6EC; color: #15803D; }");
            sb.AppendLine("    .ba-thumb { width: 100%; height: 112px; object-fit: contain; background: #0F172A; border-radius: 4px; border: 1px solid #E2E8F0; }");
            sb.AppendLine("    .card-top { display: flex; justify-content: space-between; align-items: flex-start; gap: 8px; margin-bottom: 6px; }");
            sb.AppendLine("    .card-title { font-weight: 700; font-size: 13.5px; }");
            sb.AppendLine("    .meta-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 6px 10px; margin-top: 6px; font-size: 11.5px; }");
            sb.AppendLine("    .meta-k { font-size: 10px; font-weight: 700; color: #7B8794; text-transform: uppercase; }");
            sb.AppendLine("    .comment-box { margin-top: 8px; padding: 6px 9px; background: #F7F9FC; border-left: 3px solid #0F6CBD; font-size: 11.5px; }");
            sb.AppendLine("    .att-line { margin-top: 6px; font-size: 11px; color: #475569; }");
            sb.AppendLine("    .empty-msg { padding: 36px; text-align: center; color: #7B8794; border: 1px dashed #CBD5E1; border-radius: 6px; }");
            sb.AppendLine("    @media print { body { background: #FFF; padding: 0; } .toolbar-print { display: none; } .sheet { border: none; box-shadow: none; padding: 0; max-width: 100%; } }");
            sb.AppendLine("  </style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");
            sb.AppendLine("  <div class=\"toolbar-print\"><button class=\"btn-print\" onclick=\"window.print()\">" + Enc(Loc.Get("Report.PrintDirect")) + " (PDF)</button></div>");
            sb.AppendLine("  <div class=\"sheet\">");

            // Document Header
            sb.AppendLine("    <div class=\"hdr\">");
            sb.AppendLine("      <div class=\"hdr-brand\">");
            if (!string.IsNullOrEmpty(logoTag))
            {
                sb.AppendLine("        " + logoTag);
            }
            sb.AppendLine("        <div>");
            sb.AppendLine("          <div class=\"hdr-kicker\">BIM COORDINATION ISSUE REPORT</div>");
            sb.AppendLine("          <h1>" + Enc(projectName) + "</h1>");
            sb.AppendLine("          <div style=\"font-size:11.5px;color:#475569;\">" + Enc(options.ModelName) + " · " + Enc(docCode) + "</div>");
            sb.AppendLine("        </div>");
            sb.AppendLine("      </div>");
            sb.AppendLine("      <div class=\"hdr-meta\">");
            sb.AppendLine("        <div><b>" + Enc(Loc.Get("Report.PreparedBy")) + ":</b> " + Enc(preparedBy) + "</div>");
            sb.AppendLine("        <div><b>" + Enc(Loc.Text("Date", "วันที่")) + ":</b> " + Enc(dateStr) + " · <b>" + Enc(Loc.Text("Items", "รายการ")) + ":</b> " + dataSet.TotalCount + "</div>");
            sb.AppendLine("      </div>");
            sb.AppendLine("    </div>");

            if (options.Template != ReportTemplateStyle.MeetingCards)
            {
                AppendKpiAndChart(sb, dataSet);
            }

            if (dataSet.TotalCount == 0)
            {
                sb.AppendLine("    <div class=\"empty-msg\">" + Enc(Loc.Get("Report.EmptyScope")) + "</div>");
            }
            else if (options.Template == ReportTemplateStyle.ExecutiveSummary)
            {
                AppendSummaryTable(sb, dataSet);
            }
            else
            {
                AppendIssueCards(sb, options, dataSet);
            }

            sb.AppendLine("  </div>");
            sb.AppendLine("</body>");
            sb.AppendLine("</html>");
            return sb.ToString();
        }

        private static void AppendKpiAndChart(StringBuilder sb, ReportDataSet dataSet)
        {
            sb.AppendLine("    <div class=\"kpi-grid\">");
            sb.AppendLine("      <div class=\"kpi-card\"><div class=\"kpi-lbl\">" + Enc(Loc.Get("Dash.KpiTotal")) + "</div><div class=\"kpi-val\">" + dataSet.TotalCount + "</div></div>");
            sb.AppendLine("      <div class=\"kpi-card\"><div class=\"kpi-lbl\">" + Enc(Loc.Get("Dash.KpiOpen")) + "</div><div class=\"kpi-val\" style=\"color:#0E7490;\">" + dataSet.OpenCount + "</div></div>");
            sb.AppendLine("      <div class=\"kpi-card\"><div class=\"kpi-lbl\">" + Enc(Loc.Get("Dash.KpiInProgress")) + "</div><div class=\"kpi-val\" style=\"color:#B45309;\">" + dataSet.InProgressCount + "</div></div>");
            sb.AppendLine("      <div class=\"kpi-card\"><div class=\"kpi-lbl\">" + Enc(Loc.Text("OVERDUE", "เกินกำหนด")) + "</div><div class=\"kpi-val\" style=\"color:#B42318;\">" + dataSet.OverdueCount + "</div></div>");
            sb.AppendLine("    </div>");

            var max = Math.Max(
                1,
                Math.Max(
                    dataSet.OpenCount,
                    Math.Max(
                        dataSet.InProgressCount,
                        Math.Max(
                            dataSet.PendingCount,
                            Math.Max(dataSet.InReviewCount, dataSet.ResolvedOrClosedCount)))));
            int BarW(int n) => (int)Math.Round((n / (double)max) * 340.0);

            sb.AppendLine("    <div class=\"chart-box\">");
            sb.AppendLine("      <div style=\"font-size:10.5px;font-weight:700;color:#7B8794;margin-bottom:6px;\">" + Enc(Loc.Get("Dash.StatusBreakdown")) + "</div>");
            sb.AppendLine("      <svg width=\"100%\" height=\"118\" viewBox=\"0 0 600 118\">");
            sb.AppendLine("        <text x=\"0\" y=\"16\" font-size=\"11\" fill=\"#475569\">" + Enc(Loc.Status(IssueStatus.Open)) + " (" + dataSet.OpenCount + ")</text>");
            sb.AppendLine("        <rect x=\"155\" y=\"6\" width=\"" + BarW(dataSet.OpenCount) + "\" height=\"12\" rx=\"3\" fill=\"#0E7490\"/>");
            sb.AppendLine("        <text x=\"0\" y=\"38\" font-size=\"11\" fill=\"#475569\">" + Enc(Loc.Status(IssueStatus.InProgress)) + " (" + dataSet.InProgressCount + ")</text>");
            sb.AppendLine("        <rect x=\"155\" y=\"28\" width=\"" + BarW(dataSet.InProgressCount) + "\" height=\"12\" rx=\"3\" fill=\"#B45309\"/>");
            sb.AppendLine("        <text x=\"0\" y=\"60\" font-size=\"11\" fill=\"#475569\">" + Enc(Loc.Status(IssueStatus.Pending)) + " (" + dataSet.PendingCount + ")</text>");
            sb.AppendLine("        <rect x=\"155\" y=\"50\" width=\"" + BarW(dataSet.PendingCount) + "\" height=\"12\" rx=\"3\" fill=\"#15803D\"/>");
            sb.AppendLine("        <text x=\"0\" y=\"82\" font-size=\"11\" fill=\"#475569\">" + Enc(Loc.Status(IssueStatus.InReview)) + " (" + dataSet.InReviewCount + ")</text>");
            sb.AppendLine("        <rect x=\"155\" y=\"72\" width=\"" + BarW(dataSet.InReviewCount) + "\" height=\"12\" rx=\"3\" fill=\"#9A6700\"/>");
            sb.AppendLine("        <text x=\"0\" y=\"104\" font-size=\"11\" fill=\"#475569\">" + Enc(Loc.Status(IssueStatus.Closed)) + " (" + dataSet.ResolvedOrClosedCount + ")</text>");
            sb.AppendLine("        <rect x=\"155\" y=\"94\" width=\"" + BarW(dataSet.ResolvedOrClosedCount) + "\" height=\"12\" rx=\"3\" fill=\"#475569\"/>");
            sb.AppendLine("      </svg>");
            sb.AppendLine("    </div>");
        }

        private static void AppendSummaryTable(StringBuilder sb, ReportDataSet dataSet)
        {
            sb.AppendLine("    <table>");
            sb.AppendLine("      <thead><tr>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.IssueId")) + "</th>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.Title")) + "</th>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.Status")) + "</th>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.Priority")) + "</th>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.Assignee")) + "</th>");
            sb.AppendLine("        <th>" + Enc(Loc.Get("Grid.DueDate")) + "</th>");
            sb.AppendLine("      </tr></thead><tbody>");

            foreach (var item in dataSet.Items)
            {
                var issue = item.Issue;
                var dueText = issue.DueDate.HasValue ? Loc.FormatShortDate(issue.DueDate.Value) : "-";
                var assignee = !string.IsNullOrWhiteSpace(item.AssigneeDisplay)
                    ? item.AssigneeDisplay
                    : (string.IsNullOrWhiteSpace(issue.Assignee) ? Loc.Get("Common.Unassigned") : issue.Assignee);
                sb.AppendLine("      <tr>");
                sb.AppendLine("        <td style=\"font-weight:700;white-space:nowrap;\">" + Enc(issue.DisplayId) + "</td>");
                sb.AppendLine("        <td>" + Enc(issue.Title) + (issue.IsPublished ? "" : " <span class=\"pill draft-badge\">" + Enc(Loc.Get("Card.DraftBadge")) + "</span>") + "</td>");
                sb.AppendLine("        <td><span class=\"pill st-" + issue.Status + "\">" + Enc(IssueStatusDisplay.GetDisplayName(issue.Status)) + "</span></td>");
                sb.AppendLine("        <td><span class=\"pill pr-" + issue.Priority + "\">" + Enc(Loc.Priority(issue.Priority)) + "</span></td>");
                sb.AppendLine("        <td>" + Enc(assignee) + "</td>");
                sb.AppendLine("        <td style=\"white-space:nowrap;\">" + Enc(dueText) + "</td>");
                sb.AppendLine("      </tr>");
            }

            sb.AppendLine("      </tbody></table>");
        }

        private static void AppendIssueCards(StringBuilder sb, ReportOptions options, ReportDataSet dataSet)
        {
            foreach (var item in dataSet.Items)
            {
                var issue = item.Issue;
                var hasImg = options.IncludeImages && item.PrimaryImageBytes != null && item.PrimaryImageBytes.Length > 0;
                var hasPair = hasImg && options.IncludeBeforeAfterImages && item.SecondaryImageBytes != null && item.SecondaryImageBytes.Length > 0;
                sb.AppendLine("    <div class=\"issue-card" + (hasImg ? string.Empty : " no-img") + "\">");
                if (hasPair)
                {
                    var b1 = Convert.ToBase64String(item.PrimaryImageBytes);
                    var b2 = Convert.ToBase64String(item.SecondaryImageBytes);
                    sb.AppendLine("      <div class=\"ba-pair\">");
                    sb.AppendLine("        <div class=\"ba-slot\"><span class=\"ba-tag ba-before\">" + Enc(Loc.Get("Compare.BeforeTag")) + "</span><img class=\"ba-thumb\" src=\"data:image/png;base64," + b1 + "\" alt=\"before\" /></div>");
                    sb.AppendLine("        <div class=\"ba-slot\"><span class=\"ba-tag ba-after\">" + Enc(Loc.Get("Compare.AfterTag")) + "</span><img class=\"ba-thumb\" src=\"data:image/png;base64," + b2 + "\" alt=\"after\" /></div>");
                    sb.AppendLine("      </div>");
                }
                else if (hasImg)
                {
                    var b64 = Convert.ToBase64String(item.PrimaryImageBytes);
                    sb.AppendLine("      <div><img class=\"issue-thumb\" src=\"data:image/png;base64," + b64 + "\" alt=\"snapshot\" /></div>");
                }

                sb.AppendLine("      <div>");
                sb.AppendLine("        <div class=\"card-top\">");
                sb.AppendLine("          <div class=\"card-title\">" + Enc(issue.DisplayId) + " · " + Enc(issue.Title)
                    + (issue.IsPublished ? string.Empty : " <span class=\"pill draft-badge\">" + Enc(Loc.Get("Card.DraftBadge")) + "</span>") + "</div>");
                sb.AppendLine("          <div style=\"display:flex;gap:4px;flex-shrink:0;\"><span class=\"pill st-" + issue.Status + "\">"
                    + Enc(IssueStatusDisplay.GetDisplayName(issue.Status)) + "</span><span class=\"pill pr-" + issue.Priority + "\">"
                    + Enc(Loc.Priority(issue.Priority)) + "</span></div>");
                sb.AppendLine("        </div>");

                if (!string.IsNullOrWhiteSpace(issue.Description))
                {
                    sb.AppendLine("        <div style=\"font-size:12px;color:#334155;\">" + Enc(issue.Description) + "</div>");
                }

                sb.AppendLine("        <div class=\"meta-grid\">");
                var assignee = !string.IsNullOrWhiteSpace(item.AssigneeDisplay)
                    ? item.AssigneeDisplay
                    : (string.IsNullOrWhiteSpace(issue.Assignee) ? Loc.Get("Common.Unassigned") : issue.Assignee);
                var dueText = issue.DueDate.HasValue ? Loc.FormatShortDate(issue.DueDate.Value) : Loc.Get("Common.None");
                var locText = string.Join(" · ", new[] { issue.Level, issue.Location }.Where(x => !string.IsNullOrWhiteSpace(x)));
                sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Get("Detail.Assignee")) + "</div>" + Enc(assignee) + "</div>");
                sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Get("Detail.Level")) + " / " + Enc(Loc.Get("Detail.Location")) + "</div>" + Enc(string.IsNullOrEmpty(locText) ? "-" : locText) + "</div>");
                sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Get("Detail.DueDate")) + "</div>" + Enc(dueText) + "</div>");

                if (!string.IsNullOrWhiteSpace(issue.RootCause))
                {
                    sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Text("Root Cause", "สาเหตุหลัก")) + "</div>" + Enc(Loc.RootCausePresetLabel(issue.RootCause)) + "</div>");
                }

                var typeParts = new[]
                {
                    Loc.IssueTypeLabel(issue.IssueType),
                    Loc.IssueSubtypeLabel(issue.IssueSubtype)
                }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
                if (typeParts.Length > 0)
                {
                    sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Text("Type / Subtype", "ประเภท / ประเภทย่อย")) + "</div>" + Enc(string.Join(" / ", typeParts)) + "</div>");
                }

                var elementIdsText = SpatialMetadataSerializer.FormatCopyableElementIds(issue.ElementRefs);
                if (!string.IsNullOrWhiteSpace(elementIdsText))
                {
                    sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Text("Revit Elements", "รหัสชิ้นงาน Revit")) + "</div>" + Enc(elementIdsText) + "</div>");
                }

                if (!string.IsNullOrWhiteSpace(issue.CreatedBy) || !string.IsNullOrWhiteSpace(issue.ClosedBy))
                {
                    var actorParts = new System.Collections.Generic.List<string>();
                    if (!string.IsNullOrWhiteSpace(issue.CreatedBy))
                    {
                        actorParts.Add(Loc.Text("By", "สร้าง") + ": " + issue.CreatedBy);
                    }
                    if (!string.IsNullOrWhiteSpace(issue.ClosedBy))
                    {
                        actorParts.Add(Loc.Text("Closed", "ปิด") + ": " + issue.ClosedBy);
                    }
                    sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(Loc.Text("Actor Audit", "ผู้บันทึก / ปิดงาน")) + "</div>" + Enc(string.Join(" · ", actorParts)) + "</div>");
                }

                if (options.IncludeCustomFields && item.CustomFieldValues.Count > 0)
                {
                    foreach (var cf in item.CustomFieldValues)
                    {
                        sb.AppendLine("          <div><div class=\"meta-k\">" + Enc(cf.Key) + "</div>" + Enc(cf.Value) + "</div>");
                    }
                }

                sb.AppendLine("        </div>");

                if (options.IncludeComments && item.LatestComment != null)
                {
                    sb.AppendLine("        <div class=\"comment-box\"><b>" + Enc(item.LatestComment.Author) + ":</b> " + Enc(item.LatestComment.Body) + "</div>");
                }

                if (options.IncludeAttachments && item.Attachments.Count > 0)
                {
                    var names = string.Join(", ", item.Attachments.Select(a => a.OriginalFileName + " (" + a.FormattedSize + ")"));
                    sb.AppendLine("        <div class=\"att-line\"><b>" + Enc(Loc.Get("Action.ManageAttachments")) + "</b> " + Enc(names) + "</div>");
                }

                sb.AppendLine("      </div>");
                sb.AppendLine("    </div>");
            }
        }

        public static string WriteAndOpenInBrowser(string htmlContent, string documentCode)
        {
            var dir = Path.Combine(Path.GetTempPath(), "BIMIssueManagerReports");
            Directory.CreateDirectory(dir);
            var safePrefix = string.IsNullOrWhiteSpace(documentCode)
                ? "BIMReport"
                : new string(documentCode.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            var filePath = Path.Combine(
                dir,
                safePrefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".html");
            File.WriteAllText(filePath, htmlContent, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            return filePath;
        }

        private static string TryBuildLogoImgTag(string logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath) || !File.Exists(logoPath))
            {
                return string.Empty;
            }

            try
            {
                var ext = Path.GetExtension(logoPath).ToLowerInvariant();
                var mime = ext == ".png" ? "image/png" : (ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png");
                var bytes = File.ReadAllBytes(logoPath);
                return "<img class=\"hdr-logo\" src=\"data:" + mime + ";base64," + Convert.ToBase64String(bytes) + "\" alt=\"logo\" />";
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string Enc(string text)
        {
            return WebUtility.HtmlEncode(text ?? string.Empty);
        }
    }
}
