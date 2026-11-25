using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Reporting
{
    internal sealed class IssueReportPrintDocument : PrintDocument
    {
        private readonly ReportOptions _options;
        private readonly ReportDataSet _dataSet;
        private readonly Dictionary<Guid, Image> _cachedImages = new Dictionary<Guid, Image>();
        private Image _logoImage;
        private int _itemIndex;
        private int _pageNumber;

        private static readonly Font DocTitleFont = new Font("Segoe UI", 14F, FontStyle.Bold);
        private static readonly Font SubMetaFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);
        private static readonly Font KickerFont = new Font("Segoe UI", 7.5F, FontStyle.Bold);
        private static readonly Font KpiValFont = new Font("Segoe UI", 16F, FontStyle.Bold);
        private static readonly Font CardTitleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        private static readonly Font BodySmallFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);
        private static readonly Font LabelBoldFont = new Font("Segoe UI", 8F, FontStyle.Bold);

        public IssueReportPrintDocument(ReportOptions options, ReportDataSet dataSet)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _dataSet = dataSet ?? throw new ArgumentNullException(nameof(dataSet));

            DefaultPageSettings.PaperSize = new PaperSize("A4", 827, 1169);
            DefaultPageSettings.Landscape = _options.Landscape;
            DefaultPageSettings.Margins = new Margins(45, 45, 45, 45);
            DocumentName = string.IsNullOrWhiteSpace(_options.DocumentCode)
                ? "BIM Issue Report"
                : _options.DocumentCode;

            LoadCachedImages();
        }

        private void LoadCachedImages()
        {
            if (_options.IncludeImages)
            {
                foreach (var item in _dataSet.Items)
                {
                    if (item.PrimaryImageBytes == null || item.PrimaryImageBytes.Length == 0)
                    {
                        continue;
                    }

                    try
                    {
                        using (var ms = new MemoryStream(item.PrimaryImageBytes))
                        using (var img = Image.FromStream(ms))
                        {
                            _cachedImages[item.Issue.Id] = new Bitmap(img);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(_options.LogoPath) && File.Exists(_options.LogoPath))
            {
                try
                {
                    using (var fs = new FileStream(_options.LogoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var img = Image.FromStream(fs))
                    {
                        _logoImage = new Bitmap(img);
                    }
                }
                catch
                {
                    _logoImage = null;
                }
            }
        }

        protected override void OnBeginPrint(PrintEventArgs e)
        {
            base.OnBeginPrint(e);
            _itemIndex = 0;
            _pageNumber = 0;
        }

        protected override void OnPrintPage(PrintPageEventArgs e)
        {
            base.OnPrintPage(e);
            _pageNumber++;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var margin = e.MarginBounds;
            var y = (float)margin.Top;
            var bottomLimit = margin.Bottom - 26f;

            y = DrawDocumentHeader(g, margin, y);

            if (_pageNumber == 1 && _options.Template != ReportTemplateStyle.MeetingCards)
            {
                y = DrawKpiAndStatusChart(g, margin, y);
            }

            if (_dataSet.TotalCount == 0)
            {
                DrawTextGdiPlus(
                    g,
                    Loc.Get("Report.EmptyScope"),
                    CardTitleFont,
                    UiTheme.Ink3,
                    new RectangleF(margin.Left, y + 20f, margin.Width, 40f),
                    StringAlignment.Center,
                    StringAlignment.Center);
                DrawPageFooter(g, margin);
                e.HasMorePages = false;
                return;
            }

            if (_options.Template == ReportTemplateStyle.ExecutiveSummary)
            {
                y = DrawSummaryTableHeader(g, margin, y);
                while (_itemIndex < _dataSet.Items.Count)
                {
                    const float rowH = 30f;
                    if (y + rowH > bottomLimit)
                    {
                        DrawPageFooter(g, margin);
                        e.HasMorePages = true;
                        return;
                    }

                    DrawSummaryTableRow(g, margin, y, rowH, _dataSet.Items[_itemIndex]);
                    y += rowH;
                    _itemIndex++;
                }
            }
            else
            {
                while (_itemIndex < _dataSet.Items.Count)
                {
                    var item = _dataSet.Items[_itemIndex];
                    var cardH = MeasureCardHeight(g, margin.Width, item);
                    if (y + cardH > bottomLimit && y > margin.Top + 95f)
                    {
                        DrawPageFooter(g, margin);
                        e.HasMorePages = true;
                        return;
                    }

                    DrawIssueCard(g, margin.Left, y, margin.Width, cardH, item);
                    y += cardH + 10f;
                    _itemIndex++;
                }
            }

            DrawPageFooter(g, margin);
            e.HasMorePages = false;
        }

        private float DrawDocumentHeader(Graphics g, Rectangle margin, float startY)
        {
            var leftX = (float)margin.Left;
            if (_logoImage != null)
            {
                var logoH = 42f;
                var logoW = Math.Min(110f, _logoImage.Width * (logoH / Math.Max(1, _logoImage.Height)));
                g.DrawImage(_logoImage, leftX, startY, logoW, logoH);
                leftX += logoW + 10f;
            }

            var projectName = string.IsNullOrWhiteSpace(_options.ProjectName)
                ? Loc.Get("Common.AppTitle")
                : _options.ProjectName.Trim();
            var docCode = string.IsNullOrWhiteSpace(_options.DocumentCode)
                ? "BIM-ISSUE-REPORT"
                : _options.DocumentCode.Trim();
            var preparedBy = string.IsNullOrWhiteSpace(_options.PreparedBy)
                ? Loc.ResolveActorName()
                : _options.PreparedBy.Trim();

            var rightW = 220f;
            var leftW = Math.Max(180f, margin.Right - leftX - rightW - 10f);

            DrawTextGdiPlus(g, "BIM COORDINATION ISSUE REPORT", KickerFont, UiTheme.Brand, new RectangleF(leftX, startY, leftW, 14f));
            DrawTextGdiPlus(g, projectName, DocTitleFont, UiTheme.Ink, new RectangleF(leftX, startY + 13f, leftW, 26f));
            DrawTextGdiPlus(g, (_options.ModelName ?? string.Empty) + " · " + docCode, SubMetaFont, UiTheme.Ink2, new RectangleF(leftX, startY + 39f, leftW, 16f));

            var rightInfo = Loc.Get("Report.PreparedBy") + ": " + preparedBy + "\n"
                + Loc.FormatShortDate(DateTime.Today) + " · " + _dataSet.TotalCount + " " + Loc.Text("items", "รายการ");
            DrawTextGdiPlus(
                g,
                rightInfo,
                SubMetaFont,
                UiTheme.Ink2,
                new RectangleF(margin.Right - rightW, startY + 4f, rightW, 44f),
                StringAlignment.Far,
                StringAlignment.Near,
                wrap: true);

            var dividerY = startY + 58f;
            using (var pen = new Pen(UiTheme.Brand, 2f))
            {
                g.DrawLine(pen, margin.Left, dividerY, margin.Right, dividerY);
            }

            return dividerY + 10f;
        }

        private float DrawKpiAndStatusChart(Graphics g, Rectangle margin, float startY)
        {
            var boxWidth = (margin.Width - 24f) / 4f;
            var boxes = new[]
            {
                (Label: Loc.Get("Dash.KpiTotal"), Val: _dataSet.TotalCount, Color: UiTheme.Ink),
                (Label: Loc.Get("Dash.KpiOpen"), Val: _dataSet.OpenCount, Color: UiTheme.Info),
                (Label: Loc.Get("Dash.KpiInProgress"), Val: _dataSet.InProgressCount, Color: UiTheme.Warn),
                (Label: Loc.Text("OVERDUE", "เกินกำหนด"), Val: _dataSet.OverdueCount, Color: UiTheme.Danger)
            };

            for (var i = 0; i < 4; i++)
            {
                var x = margin.Left + (i * (boxWidth + 8f));
                var rect = new RectangleF(x, startY, boxWidth, 50f);
                using (var fill = new SolidBrush(UiTheme.SurfaceAlt))
                using (var border = new Pen(UiTheme.Line))
                {
                    g.FillRectangle(fill, rect);
                    g.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);
                }

                DrawTextGdiPlus(g, boxes[i].Label, KickerFont, UiTheme.Ink3, new RectangleF(rect.X + 8f, rect.Y + 5f, rect.Width - 16f, 14f));
                DrawTextGdiPlus(g, boxes[i].Val.ToString(), KpiValFont, boxes[i].Color, new RectangleF(rect.X + 8f, rect.Y + 20f, rect.Width - 16f, 26f));
            }

            var chartY = startY + 58f;
            var chartRect = new RectangleF(margin.Left, chartY, margin.Width, 106f);
            using (var fill = new SolidBrush(UiTheme.SurfaceAlt))
            using (var border = new Pen(UiTheme.Line))
            {
                g.FillRectangle(fill, chartRect);
                g.DrawRectangle(border, chartRect.X, chartRect.Y, chartRect.Width, chartRect.Height);
            }

            var max = Math.Max(
                1,
                Math.Max(
                    _dataSet.OpenCount,
                    Math.Max(
                        _dataSet.InProgressCount,
                        Math.Max(
                            _dataSet.PendingCount,
                            Math.Max(_dataSet.InReviewCount, _dataSet.ResolvedOrClosedCount)))));
            var barMaxW = Math.Max(100f, margin.Width - 210f);
            var bars = new[]
            {
                (Label: Loc.Status(IssueStatus.Open) + " (" + _dataSet.OpenCount + ")", Count: _dataSet.OpenCount, Color: UiTheme.GetStatusForeColor(IssueStatus.Open)),
                (Label: Loc.Status(IssueStatus.InProgress) + " (" + _dataSet.InProgressCount + ")", Count: _dataSet.InProgressCount, Color: UiTheme.GetStatusForeColor(IssueStatus.InProgress)),
                (Label: Loc.Status(IssueStatus.Pending) + " (" + _dataSet.PendingCount + ")", Count: _dataSet.PendingCount, Color: UiTheme.GetStatusForeColor(IssueStatus.Pending)),
                (Label: Loc.Status(IssueStatus.InReview) + " (" + _dataSet.InReviewCount + ")", Count: _dataSet.InReviewCount, Color: UiTheme.GetStatusForeColor(IssueStatus.InReview)),
                (Label: Loc.Status(IssueStatus.Closed) + " (" + _dataSet.ResolvedOrClosedCount + ")", Count: _dataSet.ResolvedOrClosedCount, Color: UiTheme.GetStatusForeColor(IssueStatus.Closed))
            };

            for (var i = 0; i < bars.Length; i++)
            {
                var rowY = chartRect.Y + 7f + (i * 19f);
                DrawTextGdiPlus(g, bars[i].Label, BodySmallFont, UiTheme.Ink2, new RectangleF(chartRect.X + 10f, rowY, 165f, 16f));
                var barW = (float)((bars[i].Count / (double)max) * barMaxW);
                if (barW > 0.5f)
                {
                    using (var barBrush = new SolidBrush(bars[i].Color))
                    {
                        g.FillRectangle(barBrush, chartRect.X + 182f, rowY + 3f, barW, 10f);
                    }
                }
            }

            return chartY + 116f;
        }

        private float DrawSummaryTableHeader(Graphics g, Rectangle margin, float y)
        {
            var rect = new RectangleF(margin.Left, y, margin.Width, 24f);
            using (var fill = new SolidBrush(UiTheme.SurfaceAlt))
            using (var line = new Pen(UiTheme.LineStrong))
            {
                g.FillRectangle(fill, rect);
                g.DrawLine(line, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
            }

            var cols = GetSummaryColumnWidths(margin.Width);
            var headers = new[]
            {
                Loc.Get("Grid.IssueId"),
                Loc.Get("Grid.Title"),
                Loc.Get("Grid.Status"),
                Loc.Get("Grid.Priority"),
                Loc.Get("Grid.Assignee"),
                Loc.Get("Grid.DueDate")
            };

            var x = (float)margin.Left + 4f;
            for (var i = 0; i < cols.Length; i++)
            {
                DrawTextGdiPlus(g, headers[i], LabelBoldFont, UiTheme.Ink2, new RectangleF(x, rect.Y + 4f, cols[i] - 6f, 16f));
                x += cols[i];
            }

            return y + 24f;
        }

        private void DrawSummaryTableRow(Graphics g, Rectangle margin, float y, float rowH, ReportIssueItem item)
        {
            var issue = item.Issue;
            using (var pen = new Pen(UiTheme.Line))
            {
                g.DrawLine(pen, margin.Left, y + rowH, margin.Right, y + rowH);
            }

            var cols = GetSummaryColumnWidths(margin.Width);
            var assignee = !string.IsNullOrWhiteSpace(item.AssigneeDisplay)
                ? item.AssigneeDisplay
                : (string.IsNullOrWhiteSpace(issue.Assignee) ? Loc.Get("Common.Unassigned") : issue.Assignee);
            var due = issue.DueDate.HasValue ? Loc.FormatShortDate(issue.DueDate.Value) : "-";
            var cells = new[]
            {
                issue.DisplayId ?? string.Empty,
                issue.Title ?? string.Empty,
                IssueStatusDisplay.GetDisplayName(issue.Status),
                Loc.Priority(issue.Priority),
                assignee,
                due
            };

            var x = (float)margin.Left + 4f;
            var rY = y + 5f;
            var h = rowH - 10f;
            for (var i = 0; i < cols.Length; i++)
            {
                if (i == 2)
                {
                    DrawPrintPill(g, new RectangleF(x, rY, Math.Min(92f, cols[i] - 6f), 19f), cells[i], UiTheme.GetStatusForeColor(issue.Status), UiTheme.GetStatusBackColor(issue.Status), KickerFont);
                }
                else if (i == 3)
                {
                    DrawPrintPill(g, new RectangleF(x, rY, Math.Min(78f, cols[i] - 6f), 19f), cells[i], UiTheme.GetPriorityForeColor(issue.Priority), UiTheme.GetPriorityBackColor(issue.Priority), KickerFont);
                }
                else
                {
                    DrawTextGdiPlus(g, cells[i], i == 0 ? LabelBoldFont : BodySmallFont, UiTheme.Ink, new RectangleF(x, rY, cols[i] - 6f, h), StringAlignment.Near, StringAlignment.Center);
                }

                x += cols[i];
            }
        }

        private static int[] GetSummaryColumnWidths(int totalWidth)
        {
            var idW = 82;
            var stW = 98;
            var prW = 82;
            var asgW = 110;
            var dueW = 82;
            var titleW = Math.Max(140, totalWidth - idW - stW - prW - asgW - dueW);
            return new[] { idW, titleW, stW, prW, asgW, dueW };
        }

        private float MeasureCardHeight(Graphics g, int cardWidth, ReportIssueItem item)
        {
            var hasImg = _options.IncludeImages && _cachedImages.ContainsKey(item.Issue.Id);
            var textW = Math.Max(220f, cardWidth - (hasImg ? 200f : 24f));
            var h = 36f;

            if (!string.IsNullOrWhiteSpace(item.Issue.Description))
            {
                var descSize = g.MeasureString(item.Issue.Description, BodySmallFont, (int)textW);
                h += Math.Min(42f, Math.Max(18f, descSize.Height + 4f));
            }

            h += 24f; // core meta line

            if (!string.IsNullOrWhiteSpace(BuildExtendedMetaLine(item.Issue)))
            {
                h += 18f;
            }

            if (!string.IsNullOrWhiteSpace(BuildActorMetaLine(item.Issue)))
            {
                h += 18f;
            }

            if (_options.IncludeCustomFields && item.CustomFieldValues.Count > 0)
            {
                h += 20f;
            }

            if (_options.IncludeComments && item.LatestComment != null)
            {
                h += 24f;
            }

            if (_options.IncludeAttachments && item.Attachments.Count > 0)
            {
                h += 18f;
            }

            var minImgH = hasImg ? 132f : 86f;
            return Math.Max(minImgH, h + 12f);
        }

        private void DrawIssueCard(Graphics g, float x, float y, float width, float height, ReportIssueItem item)
        {
            var issue = item.Issue;
            var cardRect = new RectangleF(x, y, width, height);
            using (var fill = new SolidBrush(Color.White))
            using (var border = new Pen(UiTheme.LineStrong))
            {
                g.FillRectangle(fill, cardRect);
                g.DrawRectangle(border, cardRect.X, cardRect.Y, cardRect.Width, cardRect.Height);
            }

            var textX = x + 12f;
            Image img = null;
            var hasImg = _options.IncludeImages && _cachedImages.TryGetValue(issue.Id, out img);
            if (hasImg && img != null)
            {
                var thumbBox = new RectangleF(x + 10f, y + 10f, 174f, height - 20f);
                using (var bg = new SolidBrush(Color.FromArgb(0x0F, 0x17, 0x2A)))
                {
                    g.FillRectangle(bg, thumbBox);
                }

                var scale = Math.Min(thumbBox.Width / Math.Max(1, img.Width), thumbBox.Height / Math.Max(1, img.Height));
                var drawW = Math.Max(1f, img.Width * scale);
                var drawH = Math.Max(1f, img.Height * scale);
                g.DrawImage(img, thumbBox.X + ((thumbBox.Width - drawW) / 2f), thumbBox.Y + ((thumbBox.Height - drawH) / 2f), drawW, drawH);
                textX = thumbBox.Right + 12f;
            }

            var textW = Math.Max(120f, cardRect.Right - textX - 10f);
            var curY = y + 10f;

            var statusText = IssueStatusDisplay.GetDisplayName(issue.Status);
            var priorityText = Loc.Priority(issue.Priority);
            var prRect = new RectangleF(cardRect.Right - 80f, curY, 70f, 19f);
            var stRect = new RectangleF(prRect.X - 96f, curY, 92f, 19f);
            DrawPrintPill(g, stRect, statusText, UiTheme.GetStatusForeColor(issue.Status), UiTheme.GetStatusBackColor(issue.Status), KickerFont);
            DrawPrintPill(g, prRect, priorityText, UiTheme.GetPriorityForeColor(issue.Priority), UiTheme.GetPriorityBackColor(issue.Priority), KickerFont);

            var titlePrefix = (issue.DisplayId ?? string.Empty) + " · " + (issue.Title ?? string.Empty);
            if (!issue.IsPublished)
            {
                titlePrefix += " [" + Loc.Get("Card.DraftBadge") + "]";
            }

            var titleW = Math.Max(80f, stRect.X - textX - 8f);
            DrawTextGdiPlus(g, titlePrefix, CardTitleFont, UiTheme.Ink, new RectangleF(textX, curY, titleW, 22f));
            curY += 24f;

            if (!string.IsNullOrWhiteSpace(issue.Description))
            {
                var descH = Math.Min(40f, Math.Max(18f, g.MeasureString(issue.Description, BodySmallFont, (int)textW).Height + 2f));
                DrawTextGdiPlus(g, issue.Description, BodySmallFont, UiTheme.Ink2, new RectangleF(textX, curY, textW, descH), StringAlignment.Near, StringAlignment.Near, wrap: true);
                curY += descH + 4f;
            }

            var assignee = !string.IsNullOrWhiteSpace(item.AssigneeDisplay)
                ? item.AssigneeDisplay
                : (string.IsNullOrWhiteSpace(issue.Assignee) ? Loc.Get("Common.Unassigned") : issue.Assignee);
            var due = issue.DueDate.HasValue ? Loc.FormatShortDate(issue.DueDate.Value) : Loc.Get("Common.None");
            var locPart = string.Join(" / ", new[] { issue.Level, issue.Location }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var metaLine = string.Format(
                "{0}: {1}   |   {2}: {3}   |   {4}: {5}",
                Loc.Get("Detail.Assignee"),
                assignee,
                Loc.Get("Detail.DueDate"),
                due,
                Loc.Get("Detail.Location"),
                string.IsNullOrEmpty(locPart) ? "-" : locPart);
            DrawTextGdiPlus(g, metaLine, BodySmallFont, UiTheme.Ink, new RectangleF(textX, curY, textW, 17f));
            curY += 20f;

            var extMeta = BuildExtendedMetaLine(issue);
            if (!string.IsNullOrWhiteSpace(extMeta))
            {
                DrawTextGdiPlus(g, extMeta, BodySmallFont, UiTheme.Ink2, new RectangleF(textX, curY, textW, 16f));
                curY += 18f;
            }

            var actorMeta = BuildActorMetaLine(issue);
            if (!string.IsNullOrWhiteSpace(actorMeta))
            {
                DrawTextGdiPlus(g, actorMeta, BodySmallFont, UiTheme.Ink3, new RectangleF(textX, curY, textW, 16f));
                curY += 18f;
            }

            if (_options.IncludeCustomFields && item.CustomFieldValues.Count > 0)
            {
                var cfSummary = string.Join(" · ", item.CustomFieldValues.Select(p => p.Key + ": " + p.Value));
                DrawTextGdiPlus(g, cfSummary, LabelBoldFont, UiTheme.BrandDark, new RectangleF(textX, curY, textW, 17f));
                curY += 19f;
            }

            if (_options.IncludeComments && item.LatestComment != null)
            {
                var cmtRect = new RectangleF(textX, curY, textW, 20f);
                using (var bg = new SolidBrush(UiTheme.SurfaceAlt))
                using (var accent = new SolidBrush(UiTheme.Brand))
                {
                    g.FillRectangle(bg, cmtRect);
                    g.FillRectangle(accent, cmtRect.X, cmtRect.Y, 3f, cmtRect.Height);
                }

                DrawTextGdiPlus(g, item.LatestComment.Author + ": " + item.LatestComment.Body, BodySmallFont, UiTheme.Ink2, new RectangleF(textX + 7f, curY + 2f, textW - 10f, 16f));
                curY += 23f;
            }

            if (_options.IncludeAttachments && item.Attachments.Count > 0)
            {
                var attLine = Loc.Get("Action.ManageAttachments") + " " + string.Join(", ", item.Attachments.Select(a => a.OriginalFileName));
                DrawTextGdiPlus(g, attLine, BodySmallFont, UiTheme.Ink3, new RectangleF(textX, curY, textW, 16f));
            }
        }

        private static string BuildExtendedMetaLine(Issue issue)
        {
            if (issue == null)
            {
                return string.Empty;
            }

            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(issue.RootCause))
            {
                parts.Add(Loc.Text("Root Cause", "สาเหตุ") + ": " + Loc.RootCausePresetLabel(issue.RootCause));
            }

            var typeParts = new[]
            {
                Loc.IssueTypeLabel(issue.IssueType),
                Loc.IssueSubtypeLabel(issue.IssueSubtype)
            }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            if (typeParts.Length > 0)
            {
                parts.Add(Loc.Text("Type", "ประเภท") + ": " + string.Join("/", typeParts));
            }

            var elementIds = SpatialMetadataSerializer.FormatCopyableElementIds(issue.ElementRefs);
            if (!string.IsNullOrWhiteSpace(elementIds))
            {
                parts.Add("Revit ID: " + elementIds);
            }

            return string.Join("   |   ", parts);
        }

        private static string BuildActorMetaLine(Issue issue)
        {
            if (issue == null)
            {
                return string.Empty;
            }

            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(issue.CreatedBy))
            {
                parts.Add(Loc.Text("Created by", "สร้างโดย") + ": " + issue.CreatedBy);
            }

            if (!string.IsNullOrWhiteSpace(issue.ClosedBy))
            {
                parts.Add(Loc.Text("Closed by", "ปิดโดย") + ": " + issue.ClosedBy);
            }

            return string.Join("   |   ", parts);
        }

        private void DrawPageFooter(Graphics g, Rectangle margin)
        {
            var footerY = margin.Bottom - 16f;
            using (var pen = new Pen(UiTheme.Line))
            {
                g.DrawLine(pen, margin.Left, footerY - 3f, margin.Right, footerY - 3f);
            }

            var left = string.IsNullOrWhiteSpace(_options.DocumentCode) ? Loc.Get("Common.AppTitle") : _options.DocumentCode;
            var right = Loc.Format("Report.PageInfo", _pageNumber);
            DrawTextGdiPlus(g, left, BodySmallFont, UiTheme.Ink3, new RectangleF(margin.Left, footerY, margin.Width / 2f, 16f));
            DrawTextGdiPlus(g, right, BodySmallFont, UiTheme.Ink3, new RectangleF(margin.Left + (margin.Width / 2f), footerY, margin.Width / 2f, 16f), StringAlignment.Far);
        }

        private static void DrawPrintPill(Graphics g, RectangleF bounds, string text, Color foreColor, Color backColor, Font font)
        {
            var intBounds = Rectangle.Round(bounds);
            using (var path = UiTheme.CreateRoundedRectangle(intBounds, Math.Max(4, intBounds.Height / 2)))
            using (var fill = new SolidBrush(backColor))
            {
                g.FillPath(fill, path);
            }

            DrawTextGdiPlus(g, text, font, foreColor, bounds, StringAlignment.Center, StringAlignment.Center);
        }

        private static void DrawTextGdiPlus(
            Graphics g,
            string text,
            Font font,
            Color color,
            RectangleF bounds,
            StringAlignment hAlign = StringAlignment.Near,
            StringAlignment vAlign = StringAlignment.Near,
            bool wrap = false)
        {
            if (bounds.Width <= 1f || bounds.Height <= 1f)
            {
                return;
            }

            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat(wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap))
            {
                fmt.Alignment = hAlign;
                fmt.LineAlignment = vAlign;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text ?? string.Empty, font, brush, bounds, fmt);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var img in _cachedImages.Values)
                {
                    img?.Dispose();
                }
                _cachedImages.Clear();
                _logoImage?.Dispose();
                _logoImage = null;
            }

            base.Dispose(disposing);
        }
    }
}
