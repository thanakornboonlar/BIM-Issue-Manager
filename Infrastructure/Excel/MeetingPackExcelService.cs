using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Reporting;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Excel
{
    /// <summary>
    /// Exports a 5-sheet BIM Coordination Meeting Workbook (.xlsx) combining multiple
    /// buildings/NWF models: Meeting Agenda, Minutes of Meeting, Issue Log (with Place-in-Cell
    /// thumbnails and Root Cause), Clash Detection (% Done + KPI cards), and Roles Directory.
    /// Uses the Executive Navy &amp; ACC Slate visual system (Design #1).
    /// </summary>
    internal sealed class MeetingPackExcelService
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string DrawNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        private const string DmlMainNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";

        // cellXfs indices matching BuildStylesXml()
        private const int StyleBanner = 1;
        private const int StyleSubBanner = 2;
        private const int StyleSectionHeader = 3;
        private const int StyleTableHeader = 4;
        private const int StyleDataWhite = 5;
        private const int StyleDataZebra = 6;
        private const int StyleNumberWhite = 7;
        private const int StyleNumberZebra = 8;
        private const int StylePercentWhite = 9;
        private const int StylePercentZebra = 10;
        private const int StyleKeyLabel = 11;
        private const int StyleKeyCenter = 12;
        private const int StyleTotalText = 13;
        private const int StyleTotalNumber = 14;
        private const int StyleTotalPercent = 15;
        private const int StyleStatusOpen = 16;
        private const int StyleStatusInProgress = 17;
        private const int StyleStatusPending = 18;
        private const int StyleStatusInReview = 19;
        private const int StyleStatusClosed = 20;
        private const int StyleAlertText = 21;
        private const int StyleAlertNumber = 22;
        private const int StyleGreenText = 23;
        private const int StyleGreenNumber = 24;
        private const int StyleCenterWhite = 25;
        private const int StyleCenterZebra = 26;
        private const int StyleSubTotalText = 27;
        private const int StyleSubTotalNumber = 28;
        private const int StyleSubTotalPercent = 29;
        private const int StyleOverdueDateWhite = 30;
        private const int StyleOverdueDateZebra = 31;
        private const int StyleRightTotalText = 32;
        private const int StylePriorityCritical = 33;
        private const int StylePriorityHigh = 34;
        private const int StylePriorityNormal = 35;
        private const int StylePriorityLow = 36;

        private sealed class CellSpec
        {
            public int Col;
            public string Text;
            public double? Number;
            public string Formula;
            public int? RichValueMetadataIndex;
            public int Style;
        }

        private sealed class SheetImageSpec
        {
            public int RowOneBased;
            public int ColZeroBased;
            public byte[] PngBytes;
            public long WidthEmu;
            public long HeightEmu;
            public int OffsetXEmu;
            public int OffsetYEmu;
        }

        private sealed class ChartSpec
        {
            public string Title;
            public string SheetName;
            public int CategoryHeaderRow;
            public int FirstDataRow;
            public int LastDataRow;
            public int FromColZeroBased;
            public int FromRowZeroBased;
            public int ToColZeroBased;
            public int ToRowZeroBased;
            public string OpenedTitle;
            public string ClosedTitle;
            public string BacklogTitle;
        }

        private sealed class SheetSpec
        {
            public string Name;
            public string TabColorRgb;
            public int FreezeTopRows;
            public string AutoFilterRef;
            public string PrintTitleRows;
            public bool EnablePrintReady = true;
            public string HeaderLeft;
            public string HeaderRight;
            public ChartSpec Chart;
            public List<double> ColWidths = new List<double>();
            public SortedDictionary<int, double> RowHeights = new SortedDictionary<int, double>();
            public SortedDictionary<int, List<CellSpec>> Rows = new SortedDictionary<int, List<CellSpec>>();
            public List<string> Merges = new List<string>();
            public List<SheetImageSpec> Images = new List<SheetImageSpec>();

            public void SetText(int row, int col, string text, int style = StyleDataWhite)
            {
                GetRow(row).Add(new CellSpec { Col = col, Text = text ?? string.Empty, Style = style });
            }

            public void SetNumber(int row, int col, double value, int style = StyleNumberWhite)
            {
                GetRow(row).Add(new CellSpec { Col = col, Number = value, Style = style });
            }

            public void SetFormula(int row, int col, string formula, int style = StyleNumberWhite)
            {
                GetRow(row).Add(new CellSpec { Col = col, Formula = formula, Style = style });
            }

            public void SetRichImage(int row, int col, int richValueMetadataIndex, int style = StyleCenterWhite)
            {
                GetRow(row).Add(new CellSpec { Col = col, RichValueMetadataIndex = richValueMetadataIndex, Style = style });
            }

            public void Merge(int r1, int c1, int r2, int c2, int? fillEmptyStyle = null)
            {
                Merges.Add(ColName(c1) + r1.ToString(CultureInfo.InvariantCulture) + ":" + ColName(c2) + r2.ToString(CultureInfo.InvariantCulture));
                if (!fillEmptyStyle.HasValue)
                {
                    return;
                }

                for (int r = r1; r <= r2; r++)
                {
                    var rowCells = GetRow(r);
                    for (int c = c1; c <= c2; c++)
                    {
                        if (!rowCells.Any(cell => cell.Col == c))
                        {
                            rowCells.Add(new CellSpec { Col = c, Text = string.Empty, Style = fillEmptyStyle.Value });
                        }
                    }
                }
            }

            private List<CellSpec> GetRow(int row)
            {
                List<CellSpec> cells;
                if (!Rows.TryGetValue(row, out cells))
                {
                    cells = new List<CellSpec>();
                    Rows[row] = cells;
                }

                return cells;
            }
        }

        internal void ExportWorkbook(MeetingPackDataset dataset, string filePath, ExcelImageExportMode? imageModeOverride = null)
        {
            if (dataset == null) throw new ArgumentNullException(nameof(dataset));
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("File path is required.", nameof(filePath));

            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var profile = dataset.Profile ?? new MeetingPackProfile();
            var imageMode = imageModeOverride ?? profile.ImageExportMode;
            var richImages = new List<byte[]>();

            var sheetList = new List<SheetSpec>();
            if (profile.IncludeSheetAgenda) sheetList.Add(BuildAgendaSheet(dataset, profile));
            if (profile.IncludeSheetMinutes) sheetList.Add(BuildMinutesSheet(dataset, profile));
            if (profile.IncludeSheetIssueLog) sheetList.Add(BuildIssueLogSheet(dataset, profile, imageMode, richImages));
            if (profile.IncludeSheetClashDetection) sheetList.Add(BuildClashDetectionSheet(dataset, profile));
            if (profile.IncludeSheetRolesDirectory) sheetList.Add(BuildRolesDirectorySheet(profile));
            if (profile.IncludeSheetWeeklyKpi) sheetList.Add(BuildWeeklyKpiSheet(dataset, profile));

            if (sheetList.Count == 0)
            {
                throw new InvalidOperationException("At least one workbook sheet must be selected for export.");
            }

            var sheets = sheetList.ToArray();
            var headerLeft = string.Format(
                CultureInfo.InvariantCulture,
                "{0} · {1}",
                string.IsNullOrWhiteSpace(profile.ProjectName) ? "BIM Project" : profile.ProjectName.Trim(),
                string.IsNullOrWhiteSpace(profile.MeetingNumber) ? "Meeting Pack" : profile.MeetingNumber.Trim());
            var headerRight = profile.MeetingDate ?? string.Empty;
            foreach (var sheet in sheets)
            {
                sheet.EnablePrintReady = profile.EnablePrintReadySetup;
                sheet.HeaderLeft = headerLeft;
                sheet.HeaderRight = headerRight;
            }

            var tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    var drawingIndex = 0;
                    var chartIndex = 0;
                    var sheetDrawingMap = new Dictionary<int, int>();
                    var nextImgId = 1;
                    var hasRichImages = imageMode == ExcelImageExportMode.PlaceInCell && richImages.Count > 0;

                    if (hasRichImages)
                    {
                        ExcelRichImageWriter.WriteRichDataPackageParts(zip, richImages);
                    }

                    for (int i = 0; i < sheets.Length; i++)
                    {
                        var sheetHasFloatingImages = !hasRichImages && sheets[i].Images.Count > 0;
                        var sheetHasChart = sheets[i].Chart != null;
                        if (sheetHasFloatingImages || sheetHasChart)
                        {
                            drawingIndex++;
                            sheetDrawingMap[i + 1] = drawingIndex;
                            WriteDrawingAndChartParts(
                                zip,
                                drawingIndex,
                                sheetHasFloatingImages ? sheets[i].Images : new List<SheetImageSpec>(),
                                sheets[i].Chart,
                                ref nextImgId,
                                ref chartIndex);
                            WriteEntry(
                                zip,
                                string.Format(CultureInfo.InvariantCulture, "xl/worksheets/_rels/sheet{0}.xml.rels", i + 1),
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\"><Relationship Id=\"rIdDraw1\" Type=\"{1}/drawing\" Target=\"../drawings/drawing{2}.xml\"/></Relationships>",
                                    PkgRelNs,
                                    RelNs,
                                    drawingIndex));
                        }

                        WriteEntry(
                            zip,
                            string.Format(CultureInfo.InvariantCulture, "xl/worksheets/sheet{0}.xml", i + 1),
                            BuildWorksheetXml(sheets[i], sheetDrawingMap.ContainsKey(i + 1)));
                    }

                    WriteEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Length, drawingIndex, chartIndex, hasRichImages));
                    WriteEntry(
                        zip,
                        "_rels/.rels",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\"><Relationship Id=\"rId1\" Type=\"{1}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
                            PkgRelNs,
                            RelNs));
                    WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets, profile.EnablePrintReadySetup));
                    WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Length, hasRichImages));
                    WriteEntry(zip, "xl/styles.xml", BuildStylesXml());
                }

                if (File.Exists(filePath))
                {
                    File.Replace(tempPath, filePath, null);
                }
                else
                {
                    File.Move(tempPath, filePath);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        internal IList<string> ExportSplitWorkbooksByDepartment(
            MeetingPackDataset masterDataset,
            string masterFilePath,
            ExcelImageExportMode? imageModeOverride = null)
        {
            if (masterDataset == null) throw new ArgumentNullException(nameof(masterDataset));
            if (string.IsNullOrWhiteSpace(masterFilePath)) throw new ArgumentException("File path is required.", nameof(masterFilePath));

            var directory = Path.GetDirectoryName(masterFilePath) ?? string.Empty;
            var baseName = Path.GetFileNameWithoutExtension(masterFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var teamMembers = LoadTeamMembersSafe();
            var allTaggedIssues = masterDataset.Buildings
                .SelectMany(b => (b.Issues ?? new List<Issue>()).Select(issue => new
                {
                    Building = b,
                    Issue = issue,
                    TeamCode = IssueKpiAnalytics.ResolveDisciplineCode(issue, teamMembers)
                }))
                .ToList();

            var groupedCodes = allTaggedIssues
                .Select(x => string.IsNullOrWhiteSpace(x.TeamCode) ? "Unassigned" : x.TeamCode.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var exportedFiles = new List<string>();
            foreach (var teamCode in groupedCodes)
            {
                var teamIssueIdsByBuilding = new Dictionary<MeetingBuildingDataset, HashSet<Guid>>();
                foreach (var entry in allTaggedIssues.Where(x => string.Equals(
                    string.IsNullOrWhiteSpace(x.TeamCode) ? "Unassigned" : x.TeamCode.Trim(),
                    teamCode,
                    StringComparison.OrdinalIgnoreCase)))
                {
                    HashSet<Guid> idSet;
                    if (!teamIssueIdsByBuilding.TryGetValue(entry.Building, out idSet))
                    {
                        idSet = new HashSet<Guid>();
                        teamIssueIdsByBuilding[entry.Building] = idSet;
                    }

                    idSet.Add(entry.Issue.Id);
                }

                var subDataset = new MeetingPackDataset
                {
                    Profile = masterDataset.Profile,
                    Delta = masterDataset.Delta
                };

                foreach (var b in masterDataset.Buildings)
                {
                    HashSet<Guid> matchedIds;
                    teamIssueIdsByBuilding.TryGetValue(b, out matchedIds);
                    var subIssues = matchedIds == null
                        ? new List<Issue>()
                        : b.Issues.Where(i => matchedIds.Contains(i.Id)).ToList();
                    if (subIssues.Count == 0)
                    {
                        continue;
                    }

                    subDataset.Buildings.Add(new MeetingBuildingDataset
                    {
                        Source = b.Source,
                        BuildingCode = b.BuildingCode,
                        AttachmentRootDirectory = b.AttachmentRootDirectory,
                        Issues = subIssues,
                        LatestCommentsByIssueId = b.LatestCommentsByIssueId,
                        PrimaryImageRelativePaths = b.PrimaryImageRelativePaths,
                        AfterImageRelativePaths = b.AfterImageRelativePaths,
                        ClashTests = b.ClashTests,
                        ClashDataOrigin = b.ClashDataOrigin,
                        DatabaseWarning = b.DatabaseWarning
                    });
                }

                if (subDataset.TotalIssues == 0)
                {
                    continue;
                }

                var safeCode = ActionDigestBuilder.SanitizeFileNamePart(teamCode);
                var subPath = Path.Combine(directory, $"{baseName}_{safeCode}.xlsx");
                ExportWorkbook(subDataset, subPath, imageModeOverride);
                exportedFiles.Add(subPath);
            }

            return exportedFiles;
        }

        private static SheetSpec BuildAgendaSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Meeting Agenda",
                TabColorRgb = "FF1D4ED8",
                FreezeTopRows = 2,
                PrintTitleRows = "$1:$2",
                ColWidths = { 12, 30, 48, 26, 15, 16 }
            };
            var teamMembers = LoadTeamMembersSafe();

            WriteBannerPair(
                s,
                6,
                Loc.Text("BIM Coordination Meeting Agenda", "วาระการประชุมประสานงานแบบ BIM (BIM Coordination Meeting Agenda)"),
                FormatProjectSubtitle(p));

            s.RowHeights[3] = 21;
            s.SetText(3, 1, Loc.Text("Project", "โครงการ"), StyleKeyLabel); s.SetText(3, 2, p.ProjectName, StyleDataWhite); s.Merge(3, 2, 3, 3, StyleDataWhite);
            s.SetText(3, 4, Loc.Text("Meeting", "การประชุม"), StyleKeyLabel); s.SetText(3, 5, p.MeetingNumber, StyleDataWhite); s.Merge(3, 5, 3, 6, StyleDataWhite);

            s.RowHeights[4] = 21;
            s.SetText(4, 1, Loc.Text("Topic", "หัวข้อประชุม"), StyleKeyLabel); s.SetText(4, 2, p.MeetingTopic, StyleDataWhite); s.Merge(4, 2, 4, 3, StyleDataWhite);
            s.SetText(4, 4, Loc.Text("Cycle", "รอบตรวจ"), StyleKeyLabel); s.SetText(4, 5, p.ReviewCycle, StyleDataWhite); s.Merge(4, 5, 4, 6, StyleDataWhite);

            s.RowHeights[5] = 21;
            s.SetText(5, 1, Loc.Text("Date", "วันที่ประชุม"), StyleKeyLabel); s.SetText(5, 2, p.MeetingDate, StyleDataWhite); s.Merge(5, 2, 5, 3, StyleDataWhite);
            s.SetText(5, 4, Loc.Text("Time", "เวลา"), StyleKeyLabel); s.SetText(5, 5, p.MeetingTimeRange, StyleDataWhite); s.Merge(5, 5, 5, 6, StyleDataWhite);

            s.RowHeights[6] = 21;
            s.SetText(6, 1, Loc.Text("Location", "สถานที่"), StyleKeyLabel); s.SetText(6, 2, p.Location, StyleDataWhite); s.Merge(6, 2, 6, 3, StyleDataWhite);
            s.SetText(6, 4, Loc.Text("Start Time", "เวลาเริ่ม"), StyleKeyLabel); s.SetText(6, 5, p.StartTime, StyleDataWhite); s.Merge(6, 5, 6, 6, StyleDataWhite);

            // Quick executive summary strip
            s.RowHeights[8] = 24;
            s.SetText(8, 1, Loc.Text("Summary", "สรุปภาพรวม"), StyleKeyCenter);
            s.SetText(8, 2, Loc.TextFormat("Unclosed Issues: {0:N0}", "ประเด็นค้าง: {0:N0} รายการ", ds.UnclosedCount), StyleStatusOpen);
            s.SetText(8, 3, Loc.TextFormat("Overdue: {0:N0}", "เกินกำหนด: {0:N0} รายการ", ds.OverdueUnclosedCount), ds.OverdueUnclosedCount > 0 ? StyleAlertText : StyleGreenText);
            s.SetText(8, 4, Loc.TextFormat("Clash Resolved: {0:N0}", "Clash Resolved: {0:N0} จุด", ds.TotalClashResolved), StyleGreenText);
            s.SetText(8, 5, Loc.TextFormat("Clash Remaining: {0:N0}", "Clash คงค้าง: {0:N0} จุด", ds.TotalClashRemaining), ds.TotalClashRemaining > 0 ? StyleStatusInProgress : StyleGreenText);
            s.Merge(8, 5, 8, 6, ds.TotalClashRemaining > 0 ? StyleStatusInProgress : StyleGreenText);

            s.RowHeights[10] = 24;
            s.SetText(10, 1, Loc.Text("1. Agenda Schedule", "1. ตารางวาระการประชุม (Agenda Schedule)"), StyleSectionHeader);
            s.Merge(10, 1, 10, 6, StyleSectionHeader);

            string[] headers =
            {
                Loc.Text("No.", "ลำดับ"),
                Loc.Text("Agenda Topic", "วาระ"),
                Loc.Text("Details", "รายละเอียด"),
                Loc.Text("Presenter", "ผู้นำเสนอ"),
                Loc.Text("Duration (min)", "เวลา (นาที)"),
                Loc.Text("Start Time", "เริ่มเวลา")
            };
            s.RowHeights[11] = 25;
            for (int c = 0; c < headers.Length; c++)
            {
                s.SetText(11, c + 1, headers[c], StyleTableHeader);
            }

            var startSeconds = ParseStartTimeOfDay(p.StartTime);
            var agendaItems = p.AgendaItems != null && p.AgendaItems.Count > 0
                ? p.AgendaItems
                : MeetingStandardDirectory.CreateDefaultAgendaItems();

            int row = 12;
            int firstAgendaRow = row;
            for (int i = 0; i < agendaItems.Count; i++)
            {
                var item = agendaItems[i];
                bool zebra = (i % 2) == 1;
                int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                int numStyle = zebra ? StyleNumberZebra : StyleNumberWhite;

                s.RowHeights[row] = 30;
                var detailText = item.Details ?? string.Empty;
                if (p.InjectLiveStatsIntoAgenda)
                {
                    var statsKind = MeetingStandardDirectory.ResolveLiveStatsKind(item);
                    if (string.Equals(statsKind, "Clash", StringComparison.OrdinalIgnoreCase))
                    {
                        detailText = Loc.TextFormat(
                            "Total {0:N0} clash(es) | New {1:N0} | Active {2:N0} | Reviewed {3:N0} | Approved {4:N0} | Resolved {5:N0} | Remaining {6:N0}",
                            "พบทั้งหมด {0:N0} จุด | New {1:N0} | Active {2:N0} | Reviewed {3:N0} | Approved {4:N0} | Resolved {5:N0} | ยังไม่ Resolved {6:N0} จุด",
                            ds.TotalClashes,
                            ds.TotalClashNew,
                            ds.TotalClashActive,
                            ds.TotalClashReviewed,
                            ds.TotalClashApproved,
                            ds.TotalClashResolved,
                            ds.TotalClashRemaining);
                    }
                    else if (string.Equals(statsKind, "Issue", StringComparison.OrdinalIgnoreCase))
                    {
                        detailText = Loc.TextFormat(
                            "Open {0} | In Progress {1} | Pending {2} | In Review {3} | Closed {4} | Total {5} issue(s)",
                            "Open {0} | In Progress {1} | Pending {2} | In Review {3} | Closed {4} | รวม {5} รายการ",
                            ds.OpenCount,
                            ds.InProgressCount,
                            ds.PendingCount,
                            ds.InReviewCount,
                            ds.ClosedCount,
                            ds.TotalIssues);
                    }
                    else if (string.Equals(statsKind, "Action", StringComparison.OrdinalIgnoreCase))
                    {
                        detailText = Loc.TextFormat(
                            "Unclosed {0} | Unassigned {1} | No Due Date {2} | Overdue {3}",
                            "ยังไม่ปิด {0} รายการ | ยังไม่มีผู้รับผิดชอบ {1} | ยังไม่กำหนดวันเสร็จ {2} | เกินกำหนด {3} รายการ",
                            ds.UnclosedCount,
                            ds.UnassignedUnclosedCount,
                            ds.MissingDueDateUnclosedCount,
                            ds.OverdueUnclosedCount);
                    }
                }

                s.SetNumber(row, 1, i + 1, ctrStyle);
                s.SetText(row, 2, item.Topic, txtStyle);
                s.SetText(row, 3, detailText, txtStyle);
                s.SetText(row, 4, item.Presenter, txtStyle);
                s.SetNumber(row, 5, Math.Max(0, item.DurationMinutes), numStyle);
                s.SetText(row, 6, startSeconds.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture), ctrStyle);
                startSeconds = startSeconds.Add(TimeSpan.FromMinutes(Math.Max(0, item.DurationMinutes)));
                row++;
            }

            int lastAgendaRow = row - 1;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("Total Meeting Duration", "รวมเวลาประชุมทั้งหมด"), StyleRightTotalText);
            s.Merge(row, 1, row, 4, StyleRightTotalText);
            if (lastAgendaRow >= firstAgendaRow)
            {
                s.SetFormula(row, 5, string.Format(CultureInfo.InvariantCulture, "SUM(E{0}:E{1})", firstAgendaRow, lastAgendaRow), StyleTotalNumber);
            }
            else
            {
                s.SetNumber(row, 5, 0, StyleTotalNumber);
            }
            s.SetText(row, 6, Loc.Text("End ", "สิ้นสุด ") + startSeconds.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture), StyleTotalText);

            row += 2;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("2. Open Action Items Across Buildings", "2. รายการประเด็นที่ยังไม่ปิด (Open Action Items Across Buildings)"), StyleSectionHeader);
            s.Merge(row, 1, row, 6, StyleSectionHeader);
            row++;

            string[] openHeaders =
            {
                "Issue ID",
                Loc.Text("Title", "รายการปัญหา"),
                Loc.Text("Building / Root Cause", "อาคาร / สาเหตุหลัก"),
                Loc.Text("Assignee", "ผู้รับผิดชอบ"),
                Loc.Text("Due Date", "กำหนดเสร็จ"),
                Loc.Text("Status", "สถานะ")
            };
            s.RowHeights[row] = 25;
            for (int c = 0; c < openHeaders.Length; c++)
            {
                s.SetText(row, c + 1, openHeaders[c], StyleTableHeader);
            }
            row++;

            var unclosed = ds.Buildings
                .SelectMany(b => b.Issues
                    .Where(i => i.Status != IssueStatus.Closed)
                    .Select(i => new { Building = b.BuildingCode, Issue = i }))
                .ToList();

            if (unclosed.Count == 0)
            {
                s.RowHeights[row] = 24;
                s.SetText(row, 1, Loc.Text("✓ No open issues remaining", "✓ ไม่มีรายการ Issue ที่ค้างดำเนินการ"), StyleGreenText);
                s.Merge(row, 1, row, 6, StyleGreenText);
            }
            else
            {
                var today = DateTime.Today;
                for (int i = 0; i < unclosed.Count; i++)
                {
                    var entry = unclosed[i];
                    var iss = entry.Issue;
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                    bool overdue = iss.DueDate.HasValue && iss.DueDate.Value.Date < today;

                    var rcLabel = FormatRootCauseDisplay(iss.RootCause);
                    var bldAndCause = string.IsNullOrWhiteSpace(rcLabel)
                        ? entry.Building
                        : entry.Building + " · " + rcLabel;
                    var assignee = FormatCanonicalAssignee(teamMembers, iss.Assignee, Loc.Text("Unassigned", "ยังไม่ระบุ"));
                    var due = iss.DueDate.HasValue
                        ? iss.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : Loc.Text("Unset", "ยังไม่ระบุ");

                    s.RowHeights[row] = 24;
                    s.SetText(row, 1, iss.DisplayId, StyleKeyCenter);
                    s.SetText(row, 2, iss.Title, txtStyle);
                    s.SetText(row, 3, bldAndCause, txtStyle);
                    s.SetText(row, 4, assignee, txtStyle);
                    s.SetText(row, 5, due, overdue ? (zebra ? StyleOverdueDateZebra : StyleOverdueDateWhite) : ctrStyle);
                    s.SetText(row, 6, IssueStatusDisplay.GetDisplayName(iss.Status), GetStatusStyle(iss.Status));
                    row++;
                }
            }

            return s;
        }

        private static SheetSpec BuildMinutesSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Minutes of Meeting",
                TabColorRgb = "FF4338CA",
                FreezeTopRows = 2,
                PrintTitleRows = "$1:$2",
                ColWidths = { 24, 34, 24, 24, 18 }
            };

            WriteBannerPair(
                s,
                5,
                Loc.Text("Minutes of Meeting", "บันทึกการประชุม (Minutes of Meeting)"),
                FormatProjectSubtitle(p));

            s.RowHeights[3] = 21;
            s.SetText(3, 1, Loc.Text("Project", "โครงการ"), StyleKeyLabel); s.SetText(3, 2, p.ProjectName, StyleDataWhite);
            s.SetText(3, 3, Loc.Text("Meeting", "การประชุม"), StyleKeyLabel); s.SetText(3, 4, p.MeetingNumber, StyleDataWhite); s.Merge(3, 4, 3, 5, StyleDataWhite);

            s.RowHeights[4] = 21;
            s.SetText(4, 1, Loc.Text("Topic", "หัวข้อประชุม"), StyleKeyLabel); s.SetText(4, 2, p.MeetingTopic, StyleDataWhite);
            s.SetText(4, 3, Loc.Text("Cycle", "รอบตรวจ"), StyleKeyLabel); s.SetText(4, 4, p.ReviewCycle, StyleDataWhite); s.Merge(4, 4, 4, 5, StyleDataWhite);

            s.RowHeights[5] = 21;
            s.SetText(5, 1, Loc.Text("Date", "วันที่ประชุม"), StyleKeyLabel); s.SetText(5, 2, p.MeetingDate, StyleDataWhite);
            s.SetText(5, 3, Loc.Text("Time", "เวลา"), StyleKeyLabel); s.SetText(5, 4, p.MeetingTimeRange, StyleDataWhite); s.Merge(5, 4, 5, 5, StyleDataWhite);

            s.RowHeights[6] = 21;
            s.SetText(6, 1, Loc.Text("Location", "สถานที่"), StyleKeyLabel); s.SetText(6, 2, p.Location, StyleDataWhite); s.Merge(6, 2, 6, 5, StyleDataWhite);

            int row = 8;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("1. Purpose", "1. วัตถุประสงค์การประชุม (Purpose)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;

            var purposeLines = (p.PurposeText ?? string.Empty)
                .Replace("\r\n", "\n")
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < purposeLines.Length; i++)
            {
                bool zebra = (i % 2) == 1;
                s.RowHeights[row] = 22;
                var line = purposeLines[i].Trim();
                var textOnly = RegexStripLeadingNumber(line);
                s.SetNumber(row, 1, i + 1, zebra ? StyleCenterZebra : StyleCenterWhite);
                s.SetText(row, 2, textOnly, zebra ? StyleDataZebra : StyleDataWhite);
                s.Merge(row, 2, row, 5, zebra ? StyleDataZebra : StyleDataWhite);
                row++;
            }

            row++;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("2. Executive Overview", "2. สรุปภาพรวมประเด็นปัญหา (Executive Overview)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;

            var overviewText = string.IsNullOrWhiteSpace(p.ExecutiveOverview)
                ? MeetingPackDataBuilder.GenerateExecutiveOverview(ds)
                : p.ExecutiveOverview;
            var overviewLines = overviewText.Replace("\r\n", "\n").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < overviewLines.Length; i++)
            {
                var line = overviewLines[i].Trim();
                bool isRisk = line.StartsWith("ความเสี่ยง", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Risk:", StringComparison.OrdinalIgnoreCase);
                bool zebra = (i % 2) == 1;
                s.RowHeights[row] = 32;
                int rowStyle = isRisk ? StyleAlertText : (zebra ? StyleDataZebra : StyleDataWhite);
                s.SetText(row, 1, isRisk ? "⚠ " + line : "• " + line, rowStyle);
                s.Merge(row, 1, row, 5, rowStyle);
                row++;
            }

            if (p.IncludeWowDelta && ds.Delta != null && ds.Delta.HasBaseline)
            {
                row++;
                s.RowHeights[row] = 22;
                s.SetText(
                    row,
                    1,
                    Loc.TextFormat("Week-over-Week KPI Delta (vs {0})", "สรุปผลต่าง KPI เทียบรอบก่อน ({0})", ds.Delta.BaselineLabel),
                    StyleSectionHeader);
                s.Merge(row, 1, row, 5, StyleSectionHeader);
                row++;

                s.RowHeights[row] = 22;
                s.SetText(row, 1, Loc.Text("Baseline", "เทียบกับรอบ"), StyleTableHeader);
                s.SetText(row, 2, Loc.Text("Closed Issues Δ", "ปิดงาน Δ"), StyleTableHeader);
                s.SetText(row, 3, Loc.Text("Unclosed Issues Δ", "งานค้าง Δ"), StyleTableHeader);
                s.SetText(row, 4, Loc.Text("Overdue Δ", "เลยกำหนด Δ"), StyleTableHeader);
                s.SetText(row, 5, Loc.Text("Clashes Remaining Δ", "Clash คงค้าง Δ"), StyleTableHeader);
                row++;

                s.RowHeights[row] = 22;
                s.SetText(row, 1, ds.Delta.BaselineLabel, StyleCenterWhite);
                s.SetText(row, 2, MeetingPackDataBuilder.FormatSignedDelta(ds.Delta.ClosedDelta), ds.Delta.ClosedDelta > 0 ? StyleGreenText : (ds.Delta.ClosedDelta < 0 ? StyleAlertText : StyleCenterWhite));
                s.SetText(row, 3, MeetingPackDataBuilder.FormatSignedDelta(ds.Delta.UnclosedDelta), ds.Delta.UnclosedDelta < 0 ? StyleGreenText : (ds.Delta.UnclosedDelta > 0 ? StyleAlertText : StyleCenterWhite));
                s.SetText(row, 4, MeetingPackDataBuilder.FormatSignedDelta(ds.Delta.OverdueDelta), ds.Delta.OverdueDelta < 0 ? StyleGreenText : (ds.Delta.OverdueDelta > 0 ? StyleAlertText : StyleCenterWhite));
                s.SetText(row, 5, MeetingPackDataBuilder.FormatSignedDelta(ds.Delta.RemainingClashDelta), ds.Delta.RemainingClashDelta < 0 ? StyleGreenText : (ds.Delta.RemainingClashDelta > 0 ? StyleAlertText : StyleCenterWhite));
                row++;
            }

            row++;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("3. Attendees", "3. ผู้เข้าร่วมการประชุม (Attendees)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            string[] attHeaders =
            {
                Loc.Text("Full Name", "ชื่อ-นามสกุล"),
                Loc.Text("Role", "ตำแหน่ง"),
                Loc.Text("Department", "หน่วยงาน / ฝ่าย"),
                Loc.Text("Email", "อีเมล (Email)"),
                Loc.Text("Status", "สถานะ")
            };
            s.RowHeights[row] = 25;
            for (int c = 0; c < attHeaders.Length; c++)
            {
                s.SetText(row, c + 1, attHeaders[c], StyleTableHeader);
            }
            row++;

            if (p.Attendees != null && p.Attendees.Count > 0)
            {
                for (int i = 0; i < p.Attendees.Count; i++)
                {
                    var att = p.Attendees[i];
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    var attStatus = string.IsNullOrWhiteSpace(att.Status) ? Loc.Text("Present", "เข้าร่วม") : att.Status.Trim();
                    bool present = string.Equals(attStatus, "เข้าร่วม", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(attStatus, "Present", StringComparison.OrdinalIgnoreCase);
                    s.RowHeights[row] = 22;
                    s.SetText(row, 1, att.FullName, txtStyle);
                    s.SetText(row, 2, att.Role, txtStyle);
                    s.SetText(row, 3, att.Department, txtStyle);
                    s.SetText(row, 4, att.Email, txtStyle);
                    s.SetText(row, 5, attStatus, present ? StyleGreenText : StyleStatusClosed);
                    row++;
                }
            }
            else
            {
                s.RowHeights[row] = 22;
                s.SetText(row, 1, Loc.Text("(No attendees listed)", "(ยังไม่ได้ระบุรายชื่อผู้เข้าร่วม)"), StyleDataWhite);
                s.Merge(row, 1, row, 5, StyleDataWhite);
                row++;
            }

            row++;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("4. ACC 5-Status Summary", "4. สรุปสถานะประเด็นปัญหา 5 สถานะ (ACC Issue Status Summary)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Text("Status", "สถานะ"), StyleTableHeader);
            s.SetText(row, 2, Loc.Text("Description", "คำอธิบาย"), StyleTableHeader);
            s.SetText(row, 3, Loc.Text("Count", "จำนวน"), StyleTableHeader);
            s.SetText(row, 4, Loc.Text("Share (%)", "สัดส่วน (%)"), StyleTableHeader);
            s.SetText(row, 5, Loc.Text("Notes", "หมายเหตุ"), StyleTableHeader);
            row++;

            int statusStartRow = row;
            var statusDefs = new[]
            {
                new { Status = IssueStatus.Open, Name = IssueStatusDisplay.GetDisplayName(IssueStatus.Open), Count = ds.OpenCount, Desc = Loc.Text("Open / newly created issue", "รอดำเนินการ / เปิดใหม่") },
                new { Status = IssueStatus.InProgress, Name = IssueStatusDisplay.GetDisplayName(IssueStatus.InProgress), Count = ds.InProgressCount, Desc = Loc.Text("Actively being resolved", "กำลังดำเนินการแก้ไขแบบ") },
                new { Status = IssueStatus.Pending, Name = IssueStatusDisplay.GetDisplayName(IssueStatus.Pending), Count = ds.PendingCount, Desc = Loc.Text("Waiting for info / RFI", "รอข้อมูลเพิ่มเติม / ติด RFI") },
                new { Status = IssueStatus.InReview, Name = IssueStatusDisplay.GetDisplayName(IssueStatus.InReview), Count = ds.InReviewCount, Desc = Loc.Text("Fixed, awaiting approval review", "แก้ไขแล้ว รอตรวจอนุมัติ") },
                new { Status = IssueStatus.Closed, Name = IssueStatusDisplay.GetDisplayName(IssueStatus.Closed), Count = ds.ClosedCount, Desc = Loc.Text("Resolved & closed", "แก้ไขเสร็จสิ้น / ปิดงาน") }
            };
            int statusTotalRow = statusStartRow + statusDefs.Length;
            for (int i = 0; i < statusDefs.Length; i++)
            {
                var st = statusDefs[i];
                bool zebra = (i % 2) == 1;
                s.RowHeights[row] = 22;
                s.SetText(row, 1, st.Name, GetStatusStyle(st.Status));
                s.SetText(row, 2, st.Desc, zebra ? StyleDataZebra : StyleDataWhite);
                s.SetNumber(row, 3, st.Count, zebra ? StyleNumberZebra : StyleNumberWhite);
                s.SetFormula(
                    row,
                    4,
                    string.Format(CultureInfo.InvariantCulture, "IF($C${0}>0, C{1}/$C${0}, 0)", statusTotalRow, row),
                    zebra ? StylePercentZebra : StylePercentWhite);
                s.SetText(row, 5, string.Empty, zebra ? StyleDataZebra : StyleDataWhite);
                row++;
            }

            int statusEndRow = row - 1;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("Total Issues", "รวมประเด็นทั้งหมด"), StyleTotalText);
            s.SetText(row, 2, Loc.Text("All Buildings", "รวมทุกอาคาร"), StyleTotalText);
            s.SetFormula(row, 3, string.Format(CultureInfo.InvariantCulture, "SUM(C{0}:C{1})", statusStartRow, statusEndRow), StyleTotalNumber);
            s.SetFormula(row, 4, string.Format(CultureInfo.InvariantCulture, "IF(C{0}>0, SUM(D{1}:D{2}), 0)", row, statusStartRow, statusEndRow), StyleTotalPercent);
            s.SetText(row, 5, string.Empty, StyleTotalText);
            row += 2;

            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("5. Next Meeting", "5. กำหนดการประชุมครั้งถัดไป (Next Meeting)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 21;
            s.SetText(row, 1, Loc.Text("Date", "กำหนดการ"), StyleKeyLabel); s.SetText(row, 2, p.NextMeetingDate, StyleDataWhite);
            s.SetText(row, 3, Loc.Text("Time", "เวลา"), StyleKeyLabel); s.SetText(row, 4, p.NextMeetingTime, StyleDataWhite); s.Merge(row, 4, row, 5, StyleDataWhite);
            row++;
            s.RowHeights[row] = 21;
            s.SetText(row, 1, Loc.Text("Location", "สถานที่"), StyleKeyLabel); s.SetText(row, 2, p.NextMeetingLocation, StyleDataWhite);
            s.SetText(row, 3, Loc.Text("Key Agenda", "วาระสำคัญ"), StyleKeyLabel); s.SetText(row, 4, p.NextMeetingTopic, StyleDataWhite); s.Merge(row, 4, row, 5, StyleDataWhite);
            row += 2;

            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("6. Recorder", "6. ผู้บันทึกการประชุม (Recorder)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 21;
            s.SetText(row, 1, Loc.Text("Name", "ชื่อ"), StyleKeyLabel); s.SetText(row, 2, p.RecorderName, StyleDataWhite);
            s.SetText(row, 3, Loc.Text("Role", "ตำแหน่ง"), StyleKeyLabel); s.SetText(row, 4, p.RecorderRole, StyleDataWhite); s.Merge(row, 4, row, 5, StyleDataWhite);

            return s;
        }

        private static SheetSpec BuildIssueLogSheet(
            MeetingPackDataset ds,
            MeetingPackProfile p,
            ExcelImageExportMode imageMode,
            IList<byte[]> richImages)
        {
            var includeAfter = p.IncludeBeforeAfterPhotos;
            var includePriorityWatchers = p.IncludePriorityAndWatchers;
            var useFlatAutoFilter = p.EnableAutoFilter;

            var s = new SheetSpec
            {
                Name = "Issue Log",
                TabColorRgb = "FFD97706",
                FreezeTopRows = useFlatAutoFilter ? 4 : 2,
                PrintTitleRows = useFlatAutoFilter ? "$1:$4" : "$1:$2"
            };

            s.ColWidths.Add(12); // Issue ID
            s.ColWidths.Add(22); // Primary / Before Image
            if (includeAfter) s.ColWidths.Add(22); // After Image
            s.ColWidths.Add(28); // Issue Title
            s.ColWidths.Add(10); // Building
            s.ColWidths.Add(17); // Location
            if (includePriorityWatchers)
            {
                s.ColWidths.Add(12); // Priority
                s.ColWidths.Add(22); // Watchers
            }
            s.ColWidths.Add(20); // Root Cause
            s.ColWidths.Add(20); // Revit Element IDs
            s.ColWidths.Add(22); // Assignee
            s.ColWidths.Add(20); // Created / Closed By
            s.ColWidths.Add(32); // Resolution / Action
            s.ColWidths.Add(13); // Due Date
            s.ColWidths.Add(14); // Status

            var headersList = new List<string>
            {
                "Issue ID",
                includeAfter ? Loc.Text("Before Image", "รูปก่อนแก้ (Before)") : Loc.Text("Image", "รูปภาพ")
            };
            if (includeAfter)
            {
                headersList.Add(Loc.Text("After Image", "รูปหลังแก้ (After)"));
            }
            headersList.Add(Loc.Text("Issue Title", "รายการปัญหา"));
            headersList.Add(Loc.Text("Building", "อาคาร"));
            headersList.Add(Loc.Text("Location", "ตำแหน่ง"));
            if (includePriorityWatchers)
            {
                headersList.Add(Loc.Text("Priority", "ความสำคัญ"));
                headersList.Add(Loc.Text("Watchers", "ผู้ติดตาม"));
            }
            headersList.Add(Loc.Text("Root Cause", "สาเหตุหลัก"));
            headersList.Add("Revit Element IDs");
            headersList.Add(Loc.Text("Assignee", "ผู้รับผิดชอบ"));
            headersList.Add(Loc.Text("Created / Closed By", "ผู้บันทึก / ปิดงาน"));
            headersList.Add(Loc.Text("Resolution / Action", "แนวทางแก้ไข / มติที่ประชุม"));
            headersList.Add(Loc.Text("Due Date", "กำหนดเสร็จ"));
            headersList.Add(Loc.Text("Status", "สถานะ"));

            int colCount = headersList.Count;
            var teamMembers = LoadTeamMembersSafe();

            var subtitleSuffix = imageMode == ExcelImageExportMode.PlaceInCell
                ? Loc.Text("Place in cell", "ภาพฝังในเซลล์ (Place in cell)")
                : Loc.Text("Floating picture in cell", "ภาพลอยในเซลล์ (Floating)");
            WriteBannerPair(
                s,
                colCount,
                Loc.Text("Federated BIM Issue & Action Tracking Log", "ประเด็นปัญหาและการแก้ไขรวมทุกอาคาร (BIM Issue & Action Tracking Log)"),
                FormatProjectSubtitle(p) + " · " + subtitleSuffix);

            int row = 4;
            var today = DateTime.Today;

            if (useFlatAutoFilter)
            {
                s.RowHeights[4] = 25;
                for (int c = 0; c < headersList.Count; c++)
                {
                    s.SetText(4, c + 1, headersList[c], StyleTableHeader);
                }

                row = 5;
                int flatIdx = 0;
                foreach (var building in ds.Buildings)
                {
                    for (int i = 0; i < building.Issues.Count; i++)
                    {
                        WriteIssueLogDataRow(
                            s,
                            row,
                            flatIdx,
                            building,
                            building.Issues[i],
                            imageMode,
                            includeAfter,
                            includePriorityWatchers,
                            teamMembers,
                            today,
                            richImages);
                        row++;
                        flatIdx++;
                    }
                }

                if (flatIdx == 0)
                {
                    s.RowHeights[5] = 24;
                    s.SetText(5, 1, Loc.Text("No issues match the selected export scope", "ไม่พบรายการประเด็นตามขอบเขตที่เลือก"), StyleDataWhite);
                    s.Merge(5, 1, 5, colCount, StyleDataWhite);
                }
                else
                {
                    s.AutoFilterRef = "A4:" + ColName(colCount) + (row - 1).ToString(CultureInfo.InvariantCulture);
                }

                return s;
            }

            foreach (var building in ds.Buildings)
            {
                int closedInBld = building.Issues.Count(i => i.Status == IssueStatus.Closed);
                int openInBld = building.Issues.Count - closedInBld;

                s.RowHeights[row] = 24;
                s.SetText(
                    row,
                    1,
                    Loc.TextFormat(
                        "Building {0} — {1} issue(s) ({2} open · {3} closed)",
                        "อาคาร {0} — ทั้งหมด {1} รายการ (ค้าง {2} · ปิดแล้ว {3})",
                        building.BuildingCode,
                        building.Issues.Count,
                        openInBld,
                        closedInBld),
                    StyleSectionHeader);
                s.Merge(row, 1, row, colCount, StyleSectionHeader);
                row++;

                s.RowHeights[row] = 25;
                for (int c = 0; c < headersList.Count; c++)
                {
                    s.SetText(row, c + 1, headersList[c], StyleTableHeader);
                }
                row++;

                if (building.Issues.Count == 0)
                {
                    s.RowHeights[row] = 24;
                    s.SetText(row, 1, Loc.TextFormat("No issues for Building {0}", "ไม่มีรายการประเด็นสำหรับอาคาร {0}", building.BuildingCode), StyleDataWhite);
                    s.Merge(row, 1, row, colCount, StyleDataWhite);
                    row += 2;
                    continue;
                }

                for (int i = 0; i < building.Issues.Count; i++)
                {
                    WriteIssueLogDataRow(
                        s,
                        row,
                        i,
                        building,
                        building.Issues[i],
                        imageMode,
                        includeAfter,
                        includePriorityWatchers,
                        teamMembers,
                        today,
                        richImages);
                    row++;
                }

                row += 2;
            }

            if (ds.Buildings.Count == 0)
            {
                s.RowHeights[4] = 26;
                s.SetText(4, 1, Loc.Text("No buildings selected for Issue Log export", "ไม่มีข้อมูลอาคารที่เลือกสำหรับออกรายงาน Issue Log"), StyleDataWhite);
                s.Merge(4, 1, 4, colCount, StyleDataWhite);
            }

            return s;
        }

        private static void WriteIssueLogDataRow(
            SheetSpec s,
            int row,
            int visualIndex,
            MeetingBuildingDataset building,
            Issue issue,
            ExcelImageExportMode imageMode,
            bool includeAfter,
            bool includePriorityWatchers,
            IList<TeamMemberEntry> teamMembers,
            DateTime today,
            IList<byte[]> richImages)
        {
            bool zebra = (visualIndex % 2) == 1;
            int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
            int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
            bool overdue = issue.Status != IssueStatus.Closed && issue.DueDate.HasValue && issue.DueDate.Value.Date < today;

            var location = CombineLevelAndLocation(issue.Level, issue.Location);
            var rootCause = FormatRootCauseDisplay(issue.RootCause);
            var elementIds = SpatialMetadataSerializer.FormatCopyableElementIds(issue.ElementRefs);
            var assignee = FormatCanonicalAssignee(teamMembers, issue.Assignee, string.Empty);
            var actorSummary = FormatActorSummary(issue);
            string comment;
            building.LatestCommentsByIssueId.TryGetValue(issue.Id, out comment);

            string beforeRel = null;
            string afterRel = null;
            building.PrimaryImageRelativePaths.TryGetValue(issue.Id, out beforeRel);
            if (includeAfter)
            {
                building.AfterImageRelativePaths.TryGetValue(issue.Id, out afterRel);
            }

            bool hasBeforeImg = EmbedIssueThumbnail(s, row, 2, building.AttachmentRootDirectory, beforeRel, imageMode, ctrStyle, richImages);
            bool hasAfterImg = includeAfter && EmbedIssueThumbnail(s, row, 3, building.AttachmentRootDirectory, afterRel, imageMode, ctrStyle, richImages);
            s.RowHeights[row] = (hasBeforeImg || hasAfterImg) ? 74 : 26;

            int c = 1;
            s.SetText(row, c++, issue.DisplayId, StyleKeyCenter);
            c++; // Before / primary image col already populated at col 2
            if (includeAfter) c++; // After image col already populated at col 3
            s.SetText(row, c++, issue.Title, txtStyle);
            s.SetText(row, c++, building.BuildingCode, ctrStyle);
            s.SetText(row, c++, location, txtStyle);
            if (includePriorityWatchers)
            {
                s.SetText(row, c++, Loc.Priority(issue.Priority), GetPriorityStyle(issue.Priority));
                var canonicalWatchers = WatcherDisciplineResolver.CanonicalizeWatchers(issue.Watchers, teamMembers);
                s.SetText(row, c++, canonicalWatchers.Count > 0 ? string.Join(", ", canonicalWatchers) : string.Empty, txtStyle);
            }
            s.SetText(row, c++, rootCause, txtStyle);
            s.SetText(row, c++, elementIds, ctrStyle);
            s.SetText(row, c++, assignee, txtStyle);
            s.SetText(row, c++, actorSummary, txtStyle);
            s.SetText(row, c++, comment ?? string.Empty, txtStyle);
            s.SetText(
                row,
                c++,
                issue.DueDate.HasValue ? issue.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty,
                overdue ? (zebra ? StyleOverdueDateZebra : StyleOverdueDateWhite) : ctrStyle);
            s.SetText(row, c, IssueStatusDisplay.GetDisplayName(issue.Status), GetStatusStyle(issue.Status));
        }

        private static bool EmbedIssueThumbnail(
            SheetSpec s,
            int rowOneBased,
            int colOneBased,
            string attachmentRootDir,
            string relativePath,
            ExcelImageExportMode imageMode,
            int cellStyle,
            IList<byte[]> richImages)
        {
            int imgW;
            int imgH;
            byte[] thumbBytes = TryLoadThumbnailBytesFromRelPath(attachmentRootDir, relativePath, out imgW, out imgH);
            if (thumbBytes == null)
            {
                s.SetText(rowOneBased, colOneBased, string.Empty, cellStyle);
                return false;
            }

            const double emusPerPixel = 9525.0;
            const double imageColumnWidthPixels = 154.0;
            const double imageRowHeightPixels = 98.0;
            const double cellPaddingPixels = 4.0;

            if (imageMode == ExcelImageExportMode.PlaceInCell)
            {
                richImages.Add(thumbBytes);
                s.SetRichImage(rowOneBased, colOneBased, richImages.Count, cellStyle);
            }
            else
            {
                var scale = Math.Min(
                    1.0,
                    Math.Min(
                        (imageColumnWidthPixels - (cellPaddingPixels * 2)) / imgW,
                        (imageRowHeightPixels - (cellPaddingPixels * 2)) / imgH));
                var widthEmu = Math.Max(1L, (long)Math.Round(imgW * scale * emusPerPixel));
                var heightEmu = Math.Max(1L, (long)Math.Round(imgH * scale * emusPerPixel));
                var offsetX = Math.Max(0, (int)Math.Round(((imageColumnWidthPixels * emusPerPixel) - widthEmu) / 2.0));
                var offsetY = Math.Max(0, (int)Math.Round(((imageRowHeightPixels * emusPerPixel) - heightEmu) / 2.0));
                s.Images.Add(new SheetImageSpec
                {
                    RowOneBased = rowOneBased,
                    ColZeroBased = colOneBased - 1,
                    PngBytes = thumbBytes,
                    WidthEmu = widthEmu,
                    HeightEmu = heightEmu,
                    OffsetXEmu = offsetX,
                    OffsetYEmu = offsetY
                });
                s.SetText(rowOneBased, colOneBased, string.Empty, cellStyle);
            }

            return true;
        }

        private static SheetSpec BuildClashDetectionSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Clash Detection",
                TabColorRgb = "FFB91C1C",
                FreezeTopRows = 4,
                PrintTitleRows = "$1:$4",
                ColWidths = { 10, 32, 12, 13, 10, 10, 8, 8, 10, 10, 10, 11, 3, 18, 13 }
            };

            WriteBannerPair(
                s,
                12,
                Loc.Text("Federated Clash Detection Summary", "รายงานผล Clash Detection รวมทุกอาคาร (Federated Summary)"),
                FormatProjectSubtitle(p));

            string[] headers = { "Test ID", "Clash Test Name", "Clash Type", "Tol (mm)", "Priority", "Clashes", "New", "Active", "Reviewed", "Approved", "Resolved", "% Done" };
            s.RowHeights[4] = 25;
            for (int c = 0; c < headers.Length; c++)
            {
                s.SetText(4, c + 1, headers[c], StyleTableHeader);
            }

            int row = 5;
            var buildingSummaryRows = new List<Tuple<string, int>>();

            foreach (var building in ds.Buildings)
            {
                s.RowHeights[row] = 24;
                s.SetText(row, 1, Loc.Text("Building ", "อาคาร ") + building.BuildingCode + " (" + building.ClashDataOrigin + ")", StyleSectionHeader);
                s.Merge(row, 1, row, 12, StyleSectionHeader);
                row++;

                int firstTestRow = row;
                if (building.ClashTests.Count == 0)
                {
                    s.RowHeights[row] = 22;
                    s.SetText(row, 1, string.Empty, StyleCenterWhite);
                    s.SetText(row, 2, Loc.Text("(No Clash Test data — refresh snapshot or import Clash XML)", "(ไม่มีข้อมูล Clash Test — กด Refresh Snapshot หรือ Import Clash XML)"), StyleDataWhite);
                    s.SetText(row, 3, string.Empty, StyleCenterWhite);
                    s.SetText(row, 4, string.Empty, StyleNumberWhite);
                    s.SetText(row, 5, string.Empty, StyleCenterWhite);
                    s.SetFormula(row, 6, string.Format(CultureInfo.InvariantCulture, "SUM(G{0}:K{0})", row), StyleNumberWhite);
                    for (int c = 7; c <= 11; c++) s.SetNumber(row, c, 0, StyleNumberWhite);
                    s.SetFormula(row, 12, string.Format(CultureInfo.InvariantCulture, "IF(F{0}>0, K{0}/F{0}, 0)", row), StylePercentWhite);
                    row++;
                }
                else
                {
                    for (int i = 0; i < building.ClashTests.Count; i++)
                    {
                        var ct = building.ClashTests[i];
                        bool zebra = (i % 2) == 1;
                        int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                        int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                        int numStyle = zebra ? StyleNumberZebra : StyleNumberWhite;
                        int pctStyle = zebra ? StylePercentZebra : StylePercentWhite;
                        bool isHighPriority = string.Equals(ct.Priority, "High", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(ct.Priority, "Critical", StringComparison.OrdinalIgnoreCase);

                        s.RowHeights[row] = 22;
                        s.SetText(row, 1, ct.TestCode, ctrStyle);
                        s.SetText(row, 2, ct.TestName, txtStyle);
                        s.SetText(row, 3, ct.ClashType, ctrStyle);
                        s.SetNumber(row, 4, ct.ToleranceMm, numStyle);
                        s.SetText(row, 5, ct.Priority, isHighPriority ? StyleAlertText : ctrStyle);
                        s.SetFormula(row, 6, string.Format(CultureInfo.InvariantCulture, "SUM(G{0}:K{0})", row), numStyle);
                        s.SetNumber(row, 7, ct.NewCount, numStyle);
                        s.SetNumber(row, 8, ct.ActiveCount, ct.ActiveCount > 0 ? StyleAlertNumber : numStyle);
                        s.SetNumber(row, 9, ct.ReviewedCount, numStyle);
                        s.SetNumber(row, 10, ct.ApprovedCount, numStyle);
                        s.SetNumber(row, 11, ct.ResolvedCount, ct.ResolvedCount > 0 ? StyleGreenNumber : numStyle);
                        s.SetFormula(row, 12, string.Format(CultureInfo.InvariantCulture, "IF(F{0}>0, K{0}/F{0}, 0)", row), pctStyle);
                        row++;
                    }
                }

                int lastTestRow = row - 1;
                s.RowHeights[row] = 23;
                s.SetText(row, 1, Loc.Text("Subtotal — Bldg ", "สรุป อาคาร ") + building.BuildingCode, StyleSubTotalText);
                s.Merge(row, 1, row, 5, StyleSubTotalText);
                for (int c = 6; c <= 11; c++)
                {
                    s.SetFormula(row, c, string.Format(CultureInfo.InvariantCulture, "SUM({0}{1}:{0}{2})", ColName(c), firstTestRow, lastTestRow), StyleSubTotalNumber);
                }
                s.SetFormula(row, 12, string.Format(CultureInfo.InvariantCulture, "IF(F{0}>0, K{0}/F{0}, 0)", row), StyleSubTotalPercent);

                buildingSummaryRows.Add(Tuple.Create(building.BuildingCode, row));
                row += 2;
            }

            int grandTotalRow = row;
            s.RowHeights[grandTotalRow] = 25;
            s.SetText(grandTotalRow, 1, Loc.Text("Grand Total (All Buildings)", "รวมทั้งหมด (ทุกอาคาร)"), StyleTotalText);
            s.Merge(grandTotalRow, 1, grandTotalRow, 5, StyleTotalText);
            if (buildingSummaryRows.Count > 0)
            {
                for (int c = 6; c <= 11; c++)
                {
                    var col = ColName(c);
                    var sumExpr = string.Join("+", buildingSummaryRows.Select(b => col + b.Item2.ToString(CultureInfo.InvariantCulture)));
                    s.SetFormula(grandTotalRow, c, sumExpr, StyleTotalNumber);
                }
                s.SetFormula(grandTotalRow, 12, string.Format(CultureInfo.InvariantCulture, "IF(F{0}>0, K{0}/F{0}, 0)", grandTotalRow), StyleTotalPercent);
            }
            else
            {
                for (int c = 6; c <= 11; c++) s.SetNumber(grandTotalRow, c, 0, StyleTotalNumber);
                s.SetNumber(grandTotalRow, 12, 0, StyleTotalPercent);
            }

            if (p.EnableAutoFilter && grandTotalRow > 5)
            {
                s.AutoFilterRef = "A4:L" + (grandTotalRow - 1).ToString(CultureInfo.InvariantCulture);
            }

            // Right-side KPI boxes (Cols N-O, Grand Total + each building)
            int kpiRow = 4;
            WriteClashKpiCard(s, ref kpiRow, Loc.Text("All Buildings KPI", "KPI รวมทุกอาคาร"), grandTotalRow);
            kpiRow++;
            foreach (var bSum in buildingSummaryRows)
            {
                WriteClashKpiCard(s, ref kpiRow, Loc.Text("Building ", "อาคาร ") + bSum.Item1, bSum.Item2);
                kpiRow++;
            }

            return s;
        }

        private static void WriteClashKpiCard(SheetSpec s, ref int row, string title, int sumRow)
        {
            s.RowHeights[row] = 22;
            s.SetText(row, 14, title, StyleSectionHeader);
            s.Merge(row, 14, row, 15, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 22;
            s.SetText(row, 14, Loc.Text("Status", "สถานะ"), StyleTableHeader);
            s.SetText(row, 15, Loc.Text("Count", "จำนวนจุด"), StyleTableHeader);
            row++;

            var items = new[]
            {
                new { Label = "New", Col = "G", LabelStyle = StyleDataWhite, NumStyle = StyleNumberWhite },
                new { Label = "Active", Col = "H", LabelStyle = StyleAlertText, NumStyle = StyleAlertNumber },
                new { Label = "Reviewed", Col = "I", LabelStyle = StyleStatusInProgress, NumStyle = StyleNumberWhite },
                new { Label = "Approved", Col = "J", LabelStyle = StyleStatusClosed, NumStyle = StyleNumberWhite },
                new { Label = "Resolved", Col = "K", LabelStyle = StyleGreenText, NumStyle = StyleGreenNumber }
            };
            foreach (var item in items)
            {
                s.RowHeights[row] = 20;
                s.SetText(row, 14, item.Label, item.LabelStyle);
                s.SetFormula(row, 15, item.Col + sumRow.ToString(CultureInfo.InvariantCulture), item.NumStyle);
                row++;
            }

            s.RowHeights[row] = 21;
            s.SetText(row, 14, Loc.Text("Total", "รวมทั้งหมด"), StyleTotalText);
            s.SetFormula(row, 15, "F" + sumRow.ToString(CultureInfo.InvariantCulture), StyleTotalNumber);
            row++;

            s.RowHeights[row] = 21;
            s.SetText(row, 14, "% Resolved", StyleSubTotalText);
            s.SetFormula(row, 15, "L" + sumRow.ToString(CultureInfo.InvariantCulture), StyleSubTotalPercent);
            row++;
        }

        private static SheetSpec BuildRolesDirectorySheet(MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Roles Directory",
                TabColorRgb = "FF047857",
                FreezeTopRows = 2,
                PrintTitleRows = "$1:$2",
                ColWidths = { 10, 28, 30, 34, 14 }
            };

            WriteBannerPair(
                s,
                5,
                Loc.Text("Team & BIM Roles Directory", "ทำเนียบทีมและตำแหน่งมาตรฐาน (Team & BIM Roles Directory)"),
                FormatProjectSubtitle(p) + " · " + Loc.Text("Synced across Navisworks, Revit & Meeting Pack", "ซิงก์อัตโนมัติระหว่าง Navisworks, Revit และ Meeting Pack"));

            var dirDoc = TeamDirectoryService.Load();
            var teamMembers = dirDoc?.Members ?? new List<TeamMemberEntry>();

            int row = 4;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("0. Shared Project Team Directory", "0. ทำเนียบทีมโครงการ (Shared Project Team Directory)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Text("No.", "ลำดับ"), StyleTableHeader);
            s.SetText(row, 2, Loc.Text("Display Name", "ชื่อ-สกุล (Display Name)"), StyleTableHeader);
            s.SetText(row, 3, Loc.Text("Email", "อีเมล (Email)"), StyleTableHeader);
            s.SetText(row, 4, Loc.Text("Role / Department", "ตำแหน่ง / หน่วยงาน"), StyleTableHeader);
            s.SetText(row, 5, "Code", StyleTableHeader);
            row++;

            if (teamMembers.Count == 0)
            {
                s.RowHeights[row] = 21;
                s.SetText(row, 1, "-", StyleCenterWhite);
                s.SetText(row, 2, Loc.Text("(No members in shared team directory yet)", "(ยังไม่มีรายชื่อในทำเนียบทีมกลาง)"), StyleDataWhite);
                s.Merge(row, 2, row, 5, StyleDataWhite);
                row++;
            }
            else
            {
                for (int i = 0; i < teamMembers.Count; i++)
                {
                    var m = teamMembers[i];
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                    var roleAndDept = string.IsNullOrWhiteSpace(m.Department)
                        ? m.Role
                        : (string.IsNullOrWhiteSpace(m.Role) ? m.Department : m.Role + " · " + m.Department);

                    s.RowHeights[row] = 21;
                    s.SetNumber(row, 1, i + 1, ctrStyle);
                    s.SetText(row, 2, m.DisplayName, txtStyle);
                    s.SetText(row, 3, m.Email, txtStyle);
                    s.SetText(row, 4, roleAndDept, txtStyle);
                    s.SetText(row, 5, m.DisciplineCode, ctrStyle);
                    row++;
                }
            }

            row++;
            var roles = (p != null && p.HasCustomRolesDirectory)
                ? MeetingStandardDirectory.ResolveEffectiveRoles(p)
                : (dirDoc?.RolePresets != null && dirDoc.RolePresets.Count > 0
                    ? (IList<RoleDirectoryEntry>)dirDoc.RolePresets
                    : MeetingStandardDirectory.CreateDefaultRolesDirectory());
            var coreRoles = roles.Where(r => r != null && r.IsCore).ToList();
            var specialistRoles = roles.Where(r => r != null && !r.IsCore).ToList();

            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("1. Core Coordination Roles", "1. ตำแหน่งหลักในการประสานงาน (Core Coordination Roles)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Text("No.", "ลำดับ"), StyleTableHeader);
            s.SetText(row, 2, Loc.Text("Role", "ตำแหน่ง (Role)"), StyleTableHeader);
            s.Merge(row, 2, row, 3, StyleTableHeader);
            s.SetText(row, 4, Loc.Text("Department", "หน่วยงาน / ฝ่าย (Department)"), StyleTableHeader);
            s.SetText(row, 5, "Code", StyleTableHeader);
            row++;

            if (coreRoles.Count == 0)
            {
                s.RowHeights[row] = 21;
                s.SetText(row, 1, "-", StyleCenterWhite);
                s.SetText(row, 2, Loc.Text("(No roles in this section)", "(ไม่มีตำแหน่งในหมวดนี้)"), StyleDataWhite);
                s.Merge(row, 2, row, 5, StyleDataWhite);
                row++;
            }
            else
            {
                for (int i = 0; i < coreRoles.Count; i++)
                {
                    var entry = coreRoles[i];
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                    s.RowHeights[row] = 21;
                    s.SetNumber(row, 1, i + 1, ctrStyle);
                    s.SetText(row, 2, entry.RoleName, txtStyle);
                    s.Merge(row, 2, row, 3, txtStyle);
                    s.SetText(row, 4, entry.DepartmentName, txtStyle);
                    s.SetText(row, 5, entry.DisciplineCode, ctrStyle);
                    row++;
                }
            }

            row++;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("2. Specialist Roles", "2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ (Specialist Roles)"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;
            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Text("No.", "ลำดับ"), StyleTableHeader);
            s.SetText(row, 2, Loc.Text("Role", "ตำแหน่ง (Role)"), StyleTableHeader);
            s.Merge(row, 2, row, 3, StyleTableHeader);
            s.SetText(row, 4, Loc.Text("Department", "หน่วยงาน / ฝ่าย (Department)"), StyleTableHeader);
            s.SetText(row, 5, "Code", StyleTableHeader);
            row++;

            if (specialistRoles.Count == 0)
            {
                s.RowHeights[row] = 21;
                s.SetText(row, 1, "-", StyleCenterWhite);
                s.SetText(row, 2, Loc.Text("(No roles in this section)", "(ไม่มีตำแหน่งในหมวดนี้)"), StyleDataWhite);
                s.Merge(row, 2, row, 5, StyleDataWhite);
                row++;
            }
            else
            {
                for (int i = 0; i < specialistRoles.Count; i++)
                {
                    var entry = specialistRoles[i];
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                    s.RowHeights[row] = 21;
                    s.SetNumber(row, 1, i + 1, ctrStyle);
                    s.SetText(row, 2, entry.RoleName, txtStyle);
                    s.Merge(row, 2, row, 3, txtStyle);
                    s.SetText(row, 4, entry.DepartmentName, txtStyle);
                    s.SetText(row, 5, entry.DisciplineCode, ctrStyle);
                    row++;
                }
            }

            return s;
        }

        private static SheetSpec BuildWeeklyKpiSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Weekly KPI Trend",
                TabColorRgb = "FF0F6CBD",
                FreezeTopRows = 2,
                PrintTitleRows = "$1:$2",
                ColWidths = { 14, 16, 16, 16, 16, 4, 13, 13, 13, 13, 13, 13, 13 }
            };

            WriteBannerPair(
                s,
                7,
                Loc.Text("Weekly Coordination Trend & Discipline KPI", "แนวโน้มการเปิด-ปิดประเด็นรายสัปดาห์ & ดัชนีชี้วัด (KPI)"),
                FormatProjectSubtitle(p) + " · " + Loc.Text("Computed from CreatedAtUtc & ClosedAtUtc", "คำนวณจาก CreatedAtUtc และ ClosedAtUtc"));

            var allIssues = (ds?.Buildings ?? new List<MeetingBuildingDataset>())
                .SelectMany(b => b?.Issues ?? new List<Issue>())
                .ToList();
            var members = LoadTeamMembersSafe();
            var report = IssueKpiAnalytics.Compute(allIssues, members, weeks: 8);

            // Summary KPI Strip
            int row = 4;
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Text("8-Week Summary KPI", "สรุปผลรอบ 8 สัปดาห์ล่าสุด"), StyleSectionHeader);
            s.Merge(row, 1, row, 7, StyleSectionHeader);
            row++;

            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Get("Kpi.LegendOpened"), StyleTableHeader);
            s.SetText(row, 2, Loc.Get("Kpi.LegendClosed"), StyleTableHeader);
            s.SetText(row, 3, Loc.Format("Kpi.ClosureBadge", report.ClosureRatePercent), StyleTableHeader);
            s.SetText(row, 4, Loc.Get("Kpi.AvgTurnaround"), StyleTableHeader);
            s.SetText(row, 5, Loc.Get("Kpi.OverdueActive"), StyleTableHeader);
            s.Merge(row, 5, row, 7, StyleTableHeader);
            row++;

            s.RowHeights[row] = 24;
            s.SetNumber(row, 1, report.OpenedInPeriod, StyleTotalNumber);
            s.SetNumber(row, 2, report.ClosedInPeriod, StyleGreenNumber);
            s.SetNumber(row, 3, report.ClosureRatePercent / 100.0, StyleTotalPercent);
            s.SetText(row, 4, report.AverageTurnaroundDays.ToString("0.0", CultureInfo.InvariantCulture) + Loc.Get("Kpi.DaysSuffix"), StyleCenterWhite);
            s.SetNumber(row, 5, report.OverdueActiveCount, report.OverdueActiveCount > 0 ? StyleAlertNumber : StyleTotalNumber);
            s.Merge(row, 5, row, 7, report.OverdueActiveCount > 0 ? StyleAlertNumber : StyleTotalNumber);
            row += 2;

            // Table 1: Weekly Opened vs Closed vs Net Backlog
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Get("Kpi.ChartTitle"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;

            int weeklyHeaderRow = row;
            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Text("Week", "สัปดาห์"), StyleTableHeader);
            s.SetText(row, 2, Loc.Text("Week Start", "วันเริ่มต้นสัปดาห์"), StyleTableHeader);
            s.SetText(row, 3, Loc.Get("Kpi.LegendOpened"), StyleTableHeader);
            s.SetText(row, 4, Loc.Get("Kpi.LegendClosed"), StyleTableHeader);
            s.SetText(row, 5, Loc.Get("Kpi.LegendBacklog"), StyleTableHeader);
            row++;

            int weeklyFirstDataRow = row;
            for (int i = 0; i < report.WeeklyBuckets.Count; i++)
            {
                var b = report.WeeklyBuckets[i];
                bool zebra = (i % 2) == 1;
                int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                s.RowHeights[row] = 21;
                s.SetText(row, 1, b.WeekLabel, ctrStyle);
                s.SetText(row, 2, Loc.FormatShortDate(b.WeekStartUtc), ctrStyle);
                s.SetNumber(row, 3, b.OpenedCount, txtStyle);
                s.SetNumber(row, 4, b.ClosedCount, StyleGreenNumber);
                s.SetNumber(row, 5, b.NetBacklog, txtStyle);
                row++;
            }

            int weeklyLastDataRow = row - 1;
            if (p.EmbedWeeklyKpiChart && weeklyLastDataRow >= weeklyFirstDataRow)
            {
                s.Chart = new ChartSpec
                {
                    Title = Loc.Get("Kpi.ChartTitle"),
                    SheetName = s.Name,
                    CategoryHeaderRow = weeklyHeaderRow,
                    FirstDataRow = weeklyFirstDataRow,
                    LastDataRow = weeklyLastDataRow,
                    FromColZeroBased = 6,
                    FromRowZeroBased = 7,
                    ToColZeroBased = 13,
                    ToRowZeroBased = 24,
                    OpenedTitle = Loc.Get("Kpi.LegendOpened"),
                    ClosedTitle = Loc.Get("Kpi.LegendClosed"),
                    BacklogTitle = Loc.Get("Kpi.LegendBacklog")
                };
            }

            row++;

            // Table 2: Per-Discipline Resolution KPI
            s.RowHeights[row] = 24;
            s.SetText(row, 1, Loc.Get("Kpi.TableTitle"), StyleSectionHeader);
            s.Merge(row, 1, row, 5, StyleSectionHeader);
            row++;

            s.RowHeights[row] = 25;
            s.SetText(row, 1, Loc.Get("Kpi.ColDiscipline"), StyleTableHeader);
            s.SetText(row, 2, Loc.Get("Kpi.ColClosed"), StyleTableHeader);
            s.SetText(row, 3, Loc.Get("Kpi.ColAvgDays"), StyleTableHeader);
            s.SetText(row, 4, Loc.Get("Kpi.ColOverdue"), StyleTableHeader);
            s.SetText(row, 5, Loc.Get("Kpi.ColActive"), StyleTableHeader);
            row++;

            if (report.DisciplineRows.Count == 0)
            {
                s.RowHeights[row] = 22;
                s.SetText(row, 1, "-", StyleCenterWhite);
                s.SetText(row, 2, Loc.Text("No published issues in scope", "ไม่พบประเด็นที่ Publish ในชุดข้อมูลนี้"), StyleDataWhite);
                s.Merge(row, 2, row, 5, StyleDataWhite);
            }
            else
            {
                for (int i = 0; i < report.DisciplineRows.Count; i++)
                {
                    var d = report.DisciplineRows[i];
                    bool zebra = (i % 2) == 1;
                    int txtStyle = zebra ? StyleDataZebra : StyleDataWhite;
                    int ctrStyle = zebra ? StyleCenterZebra : StyleCenterWhite;
                    s.RowHeights[row] = 21;
                    s.SetText(row, 1, d.DisplayName, txtStyle);
                    s.SetNumber(row, 2, d.ClosedInPeriod, StyleGreenNumber);
                    s.SetText(row, 3, d.AverageTurnaroundDays.ToString("0.0", CultureInfo.InvariantCulture), ctrStyle);
                    s.SetNumber(row, 4, d.OverdueActiveCount, d.OverdueActiveCount > 0 ? StyleAlertNumber : txtStyle);
                    s.SetNumber(row, 5, d.ActiveCount, txtStyle);
                    row++;
                }
            }

            return s;
        }

        private static void WriteBannerPair(SheetSpec s, int colSpan, string title, string subtitle)
        {
            s.RowHeights[1] = 34;
            s.SetText(1, 1, title, StyleBanner);
            s.Merge(1, 1, 1, colSpan, StyleBanner);

            s.RowHeights[2] = 22;
            s.SetText(2, 1, subtitle, StyleSubBanner);
            s.Merge(2, 1, 2, colSpan, StyleSubBanner);
        }

        private static string FormatProjectSubtitle(MeetingPackProfile p)
        {
            var project = string.IsNullOrWhiteSpace(p.ProjectName) ? "BIM Project" : p.ProjectName.Trim();
            var meeting = string.IsNullOrWhiteSpace(p.MeetingNumber) ? string.Empty : " · " + p.MeetingNumber.Trim();
            var cycle = string.IsNullOrWhiteSpace(p.ReviewCycle) ? string.Empty : " · " + p.ReviewCycle.Trim();
            return Loc.Text("Project ", "โครงการ ") + project + meeting + cycle;
        }

        private static IList<TeamMemberEntry> LoadTeamMembersSafe()
        {
            try
            {
                return TeamDirectoryService.Load()?.Members;
            }
            catch
            {
                return null;
            }
        }

        private static string FormatCanonicalAssignee(
            IList<TeamMemberEntry> teamMembers,
            string rawAssignee,
            string fallbackWhenEmpty)
        {
            if (string.IsNullOrWhiteSpace(rawAssignee))
            {
                return fallbackWhenEmpty ?? string.Empty;
            }

            if (teamMembers != null && teamMembers.Count > 0)
            {
                var canonical = TeamDirectoryService.ResolveCanonicalMemberName(teamMembers, rawAssignee, out var matched);
                return TeamDirectoryService.FormatMemberCompactBadge(matched, canonical);
            }

            return rawAssignee.Trim();
        }

        private static string FormatActorSummary(Issue issue)
        {
            if (issue == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(issue.CreatedBy))
            {
                parts.Add(Loc.Text("By", "สร้าง") + ": " + issue.CreatedBy);
            }

            if (!string.IsNullOrWhiteSpace(issue.ClosedBy))
            {
                parts.Add(Loc.Text("Closed", "ปิด") + ": " + issue.ClosedBy);
            }

            return string.Join(" · ", parts);
        }

        private static int GetPriorityStyle(IssuePriority priority)
        {
            switch (priority)
            {
                case IssuePriority.Critical: return StylePriorityCritical;
                case IssuePriority.High: return StylePriorityHigh;
                case IssuePriority.Low: return StylePriorityLow;
                default: return StylePriorityNormal;
            }
        }

        private static int GetStatusStyle(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open: return StyleStatusOpen;
                case IssueStatus.InProgress: return StyleStatusInProgress;
                case IssueStatus.Pending: return StyleStatusPending;
                case IssueStatus.InReview: return StyleStatusInReview;
                default: return StyleStatusClosed;
            }
        }

        private static string FormatRootCauseDisplay(string rootCause)
        {
            if (string.IsNullOrWhiteSpace(rootCause))
            {
                return string.Empty;
            }

            return Loc.RootCausePresetLabel(rootCause);
        }

        private static byte[] TryLoadThumbnailBytesFromRelPath(string attachmentRootDirectory, string relPath, out int pixelWidth, out int pixelHeight)
        {
            pixelWidth = 0;
            pixelHeight = 0;
            if (string.IsNullOrWhiteSpace(attachmentRootDirectory) || string.IsNullOrWhiteSpace(relPath))
            {
                return null;
            }

            var fullPath = Path.Combine(attachmentRootDirectory, relPath);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            try
            {
                using (var raw = Image.FromFile(fullPath))
                {
                    if (raw.Width <= 0 || raw.Height <= 0)
                    {
                        return null;
                    }

                    var ratio = Math.Min(1.0, Math.Min(480.0 / raw.Width, 360.0 / raw.Height));
                    pixelWidth = Math.Max(1, (int)Math.Round(raw.Width * ratio));
                    pixelHeight = Math.Max(1, (int)Math.Round(raw.Height * ratio));

                    using (var resized = new Bitmap(pixelWidth, pixelHeight))
                    using (var g = Graphics.FromImage(resized))
                    using (var ms = new MemoryStream())
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(raw, 0, 0, pixelWidth, pixelHeight);
                        resized.Save(ms, ImageFormat.Png);
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                pixelWidth = 0;
                pixelHeight = 0;
                return null;
            }
        }

        private static string CombineLevelAndLocation(string level, string location)
        {
            var hasLevel = !string.IsNullOrWhiteSpace(level);
            var hasLocation = !string.IsNullOrWhiteSpace(location);
            if (hasLevel && hasLocation) return level.Trim() + " · " + location.Trim();
            if (hasLevel) return level.Trim();
            return hasLocation ? location.Trim() : string.Empty;
        }

        private static string FormatEnglishStatus(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.InProgress: return "In Progress";
                case IssueStatus.InReview: return "In Review";
                default: return status.ToString();
            }
        }

        private static TimeSpan ParseStartTimeOfDay(string text)
        {
            TimeSpan ts;
            if (!string.IsNullOrWhiteSpace(text) && TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out ts))
            {
                return ts;
            }

            return new TimeSpan(14, 0, 0);
        }

        private static string RegexStripLeadingNumber(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return string.Empty;
            int idx = 0;
            while (idx < line.Length && char.IsDigit(line[idx])) idx++;
            if (idx > 0 && idx < line.Length && (line[idx] == '.' || line[idx] == ')'))
            {
                return line.Substring(idx + 1).Trim();
            }

            return line;
        }

        private static void WriteDrawingAndChartParts(
            ZipArchive zip,
            int drawingIndex,
            List<SheetImageSpec> images,
            ChartSpec chart,
            ref int nextImgId,
            ref int chartIndex)
        {
            var rels = new StringBuilder();
            rels.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\">", PkgRelNs);
            var draw = new StringBuilder();
            draw.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><xdr:wsDr xmlns:xdr=\"{0}\" xmlns:a=\"{1}\">", DrawNs, DmlMainNs);

            if (images != null)
            {
                foreach (var img in images)
                {
                    int id = nextImgId++;
                    int r0 = Math.Max(0, img.RowOneBased - 1);
                    var imgFileName = string.Format(CultureInfo.InvariantCulture, "image{0}.png", id);
                    using (var entryStream = zip.CreateEntry("xl/media/" + imgFileName).Open())
                    {
                        entryStream.Write(img.PngBytes, 0, img.PngBytes.Length);
                    }

                    rels.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "<Relationship Id=\"rId{0}\" Type=\"{1}/image\" Target=\"../media/{2}\"/>",
                        id,
                        RelNs,
                        imgFileName);

                    draw.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "<xdr:twoCellAnchor editAs=\"twoCell\">"
                        + "<xdr:from><xdr:col>{0}</xdr:col><xdr:colOff>{1}</xdr:colOff><xdr:row>{2}</xdr:row><xdr:rowOff>{3}</xdr:rowOff></xdr:from>"
                        + "<xdr:to><xdr:col>{0}</xdr:col><xdr:colOff>{4}</xdr:colOff><xdr:row>{2}</xdr:row><xdr:rowOff>{5}</xdr:rowOff></xdr:to>"
                        + "<xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"{6}\" name=\"IssueImg{6}\"/><xdr:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></xdr:cNvPicPr></xdr:nvPicPr>"
                        + "<xdr:blipFill><a:blip xmlns:r=\"{7}\" r:embed=\"rId{6}\"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill>"
                        + "<xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{8}\" cy=\"{9}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr>"
                        + "</xdr:pic><xdr:clientData/></xdr:twoCellAnchor>",
                        img.ColZeroBased,
                        img.OffsetXEmu,
                        r0,
                        img.OffsetYEmu,
                        img.OffsetXEmu + img.WidthEmu,
                        img.OffsetYEmu + img.HeightEmu,
                        id,
                        RelNs,
                        img.WidthEmu,
                        img.HeightEmu);
                }
            }

            if (chart != null)
            {
                chartIndex++;
                int chartAnchorId = nextImgId++;
                var chartRelId = "rIdChart" + chartIndex.ToString(CultureInfo.InvariantCulture);
                WriteEntry(
                    zip,
                    string.Format(CultureInfo.InvariantCulture, "xl/charts/chart{0}.xml", chartIndex),
                    BuildChartXml(chart));

                rels.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<Relationship Id=\"{0}\" Type=\"{1}/chart\" Target=\"../charts/chart{2}.xml\"/>",
                    chartRelId,
                    RelNs,
                    chartIndex);

                draw.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<xdr:twoCellAnchor>"
                    + "<xdr:from><xdr:col>{0}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>"
                    + "<xdr:to><xdr:col>{2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>"
                    + "<xdr:graphicFrame macro=\"\">"
                    + "<xdr:nvGraphicFramePr><xdr:cNvPr id=\"{4}\" name=\"WeeklyKpiChart\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>"
                    + "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>"
                    + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">"
                    + "<c:chart xmlns:c=\"{5}\" xmlns:r=\"{6}\" r:id=\"{7}\"/>"
                    + "</a:graphicData></a:graphic>"
                    + "</xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>",
                    chart.FromColZeroBased,
                    chart.FromRowZeroBased,
                    chart.ToColZeroBased,
                    chart.ToRowZeroBased,
                    chartAnchorId,
                    ChartNs,
                    RelNs,
                    chartRelId);
            }

            rels.Append("</Relationships>");
            draw.Append("</xdr:wsDr>");

            WriteEntry(zip, string.Format(CultureInfo.InvariantCulture, "xl/drawings/_rels/drawing{0}.xml.rels", drawingIndex), rels.ToString());
            WriteEntry(zip, string.Format(CultureInfo.InvariantCulture, "xl/drawings/drawing{0}.xml", drawingIndex), draw.ToString());
        }

        private static string BuildChartXml(ChartSpec chart)
        {
            var quotedSheet = "'" + (chart.SheetName ?? "Weekly KPI Trend").Replace("'", "''") + "'";
            var catRange = string.Format(CultureInfo.InvariantCulture, "{0}!$A${1}:$A${2}", quotedSheet, chart.FirstDataRow, chart.LastDataRow);
            var openedNameRef = string.Format(CultureInfo.InvariantCulture, "{0}!$C${1}", quotedSheet, chart.CategoryHeaderRow);
            var openedValRef = string.Format(CultureInfo.InvariantCulture, "{0}!$C${1}:$C${2}", quotedSheet, chart.FirstDataRow, chart.LastDataRow);
            var closedNameRef = string.Format(CultureInfo.InvariantCulture, "{0}!$D${1}", quotedSheet, chart.CategoryHeaderRow);
            var closedValRef = string.Format(CultureInfo.InvariantCulture, "{0}!$D${1}:$D${2}", quotedSheet, chart.FirstDataRow, chart.LastDataRow);
            var backlogNameRef = string.Format(CultureInfo.InvariantCulture, "{0}!$E${1}", quotedSheet, chart.CategoryHeaderRow);
            var backlogValRef = string.Format(CultureInfo.InvariantCulture, "{0}!$E${1}:$E${2}", quotedSheet, chart.FirstDataRow, chart.LastDataRow);

            var sb = new StringBuilder();
            sb.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><c:chartSpace xmlns:c=\"{0}\" xmlns:a=\"{1}\" xmlns:r=\"{2}\">", ChartNs, DmlMainNs, RelNs);
            sb.Append("<c:roundedCorners val=\"0\"/><c:chart>");
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\" sz=\"1100\" b=\"1\"><a:solidFill><a:srgbClr val=\"0F172A\"/></a:solidFill></a:rPr><a:t>{0}</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>",
                Esc(chart.Title ?? "Weekly KPI Trend"));
            sb.Append("<c:plotArea><c:layout/>");

            // Bar Chart: Opened (Amber) & Closed (Green)
            sb.Append("<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>");
            AppendChartSeries(sb, 0, chart.OpenedTitle, openedNameRef, catRange, openedValRef, "B45309");
            AppendChartSeries(sb, 1, chart.ClosedTitle, closedNameRef, catRange, closedValRef, "15803D");
            sb.Append("<c:axId val=\"100\"/><c:axId val=\"200\"/></c:barChart>");

            // Line Chart: Net Backlog (Brand Blue)
            sb.Append("<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>");
            sb.Append("<c:ser><c:idx val=\"2\"/><c:order val=\"2\"/>");
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:tx><c:strRef><c:f>{0}</c:f></c:strRef></c:tx>", Esc(backlogNameRef));
            sb.Append("<c:spPr><a:ln w=\"28575\"><a:solidFill><a:srgbClr val=\"0F6CBD\"/></a:solidFill></a:ln></c:spPr>");
            sb.Append("<c:marker><c:symbol val=\"circle\"/><c:size val=\"5\"/></c:marker>");
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:cat><c:strRef><c:f>{0}</c:f></c:strRef></c:cat>", Esc(catRange));
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:val><c:numRef><c:f>{0}</c:f></c:numRef></c:val></c:ser>", Esc(backlogValRef));
            sb.Append("<c:axId val=\"100\"/><c:axId val=\"200\"/></c:lineChart>");

            sb.Append("<c:catAx><c:axId val=\"100\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"200\"/><c:crosses val=\"autoZero\"/></c:catAx>");
            sb.Append("<c:valAx><c:axId val=\"200\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:majorGridlines/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"100\"/><c:crosses val=\"autoZero\"/></c:valAx>");
            sb.Append("</c:plotArea>");
            sb.Append("<c:legend><c:legendPos val=\"b\"/><c:overlay val=\"0\"/></c:legend>");
            sb.Append("<c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>");
            return sb.ToString();
        }

        private static void AppendChartSeries(
            StringBuilder sb,
            int idx,
            string fallbackTitle,
            string nameRef,
            string catRange,
            string valRef,
            string fillHex)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:ser><c:idx val=\"{0}\"/><c:order val=\"{0}\"/>", idx);
            if (!string.IsNullOrWhiteSpace(nameRef))
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<c:tx><c:strRef><c:f>{0}</c:f></c:strRef></c:tx>", Esc(nameRef));
            }
            else
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<c:tx><c:v>{0}</c:v></c:tx>", Esc(fallbackTitle ?? string.Empty));
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:spPr><a:solidFill><a:srgbClr val=\"{0}\"/></a:solidFill></c:spPr>", fillHex);
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:cat><c:strRef><c:f>{0}</c:f></c:strRef></c:cat>", Esc(catRange));
            sb.AppendFormat(CultureInfo.InvariantCulture, "<c:val><c:numRef><c:f>{0}</c:f></c:numRef></c:val></c:ser>", Esc(valRef));
        }

        private static void WriteEntry(ZipArchive zip, string path, string content)
        {
            using (var stream = zip.CreateEntry(path).Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private static string BuildContentTypesXml(int sheetCount, int drawingCount, int chartCount, bool hasRichImages)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Default Extension=\"png\" ContentType=\"image/png\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<Override PartName=\"/xl/worksheets/sheet{0}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>", i);
            }

            if (hasRichImages)
            {
                sb.Append(ExcelRichImageWriter.GetRichContentTypeOverridesXml());
            }

            for (int d = 1; d <= drawingCount; d++)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<Override PartName=\"/xl/drawings/drawing{0}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>", d);
            }

            for (int c = 1; c <= chartCount; c++)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<Override PartName=\"/xl/charts/chart{0}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>", c);
            }

            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string BuildWorkbookXml(SheetSpec[] sheets, bool enablePrintReady)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"{0}\" xmlns:r=\"{1}\"><sheets>", MainNs, RelNs);
            for (int i = 0; i < sheets.Length; i++)
            {
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<sheet name=\"{0}\" sheetId=\"{1}\" r:id=\"rId{1}\"/>",
                    Esc(sheets[i].Name),
                    i + 1);
            }

            sb.Append("</sheets>");
            if (enablePrintReady)
            {
                var printTitleNames = new List<Tuple<int, string, string>>();
                for (int i = 0; i < sheets.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(sheets[i].PrintTitleRows))
                    {
                        printTitleNames.Add(Tuple.Create(i, sheets[i].Name, sheets[i].PrintTitleRows));
                    }
                }

                if (printTitleNames.Count > 0)
                {
                    sb.Append("<definedNames>");
                    foreach (var pt in printTitleNames)
                    {
                        var quotedName = "'" + (pt.Item2 ?? string.Empty).Replace("'", "''") + "'";
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "<definedName name=\"_xlnm.Print_Titles\" localSheetId=\"{0}\">{1}!{2}</definedName>",
                            pt.Item1,
                            Esc(quotedName),
                            Esc(pt.Item3));
                    }

                    sb.Append("</definedNames>");
                }
            }

            sb.Append("</workbook>");
            return sb.ToString();
        }

        private static string BuildWorkbookRelsXml(int sheetCount, bool hasRichImages)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\">", PkgRelNs);
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<Relationship Id=\"rId{0}\" Type=\"{1}/worksheet\" Target=\"worksheets/sheet{0}.xml\"/>",
                    i,
                    RelNs);
            }

            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "<Relationship Id=\"rId{0}\" Type=\"{1}/styles\" Target=\"styles.xml\"/>",
                sheetCount + 1,
                RelNs);
            if (hasRichImages)
            {
                sb.Append(ExcelRichImageWriter.GetRichWorkbookRelationshipsXml(sheetCount + 2));
            }

            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string BuildStylesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<styleSheet xmlns=\"" + MainNs + "\">"
                + "<numFmts count=\"2\">"
                + "<numFmt numFmtId=\"164\" formatCode=\"#,##0\"/>"
                + "<numFmt numFmtId=\"165\" formatCode=\"0.0%\"/>"
                + "</numFmts>"
                + "<fonts count=\"12\">"
                // 0: Body
                + "<font><sz val=\"10\"/><color rgb=\"FF0F172A\"/><name val=\"Segoe UI\"/></font>"
                // 1: Banner White 14pt Bold
                + "<font><b/><sz val=\"14\"/><color rgb=\"FFFFFFFF\"/><name val=\"Segoe UI\"/></font>"
                // 2: Table Header White 10pt Bold
                + "<font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Segoe UI\"/></font>"
                // 3: Bold Dark
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF0F172A\"/><name val=\"Segoe UI\"/></font>"
                // 4: Section Navy Bold
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF1E3A5F\"/><name val=\"Segoe UI\"/></font>"
                // 5: Open Blue
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF1D4ED8\"/><name val=\"Segoe UI\"/></font>"
                // 6: InProgress Orange
                + "<font><b/><sz val=\"10\"/><color rgb=\"FFC2410C\"/><name val=\"Segoe UI\"/></font>"
                // 7: Pending/Green
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF15803D\"/><name val=\"Segoe UI\"/></font>"
                // 8: InReview Gold
                + "<font><b/><sz val=\"10\"/><color rgb=\"FFA16207\"/><name val=\"Segoe UI\"/></font>"
                // 9: Closed Slate
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF475569\"/><name val=\"Segoe UI\"/></font>"
                // 10: Grand Total Dark Amber
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF78350F\"/><name val=\"Segoe UI\"/></font>"
                // 11: Risk/Overdue/Active Alert Red
                + "<font><b/><sz val=\"10\"/><color rgb=\"FFB91C1C\"/><name val=\"Segoe UI\"/></font>"
                + "</fonts>"
                + "<fills count=\"13\">"
                + "<fill><patternFill patternType=\"none\"/></fill>"                                                   // 0
                + "<fill><patternFill patternType=\"gray125\"/></fill>"                                                // 1
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF0F2744\"/></patternFill></fill>"          // 2: Deep Navy Banner
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFEBF3FB\"/></patternFill></fill>"          // 3: SubBanner / Building Subtotal
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1E3A5F\"/></patternFill></fill>"          // 4: Slate Navy Table Header
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDBEAFE\"/></patternFill></fill>"          // 5: Section Header / Open
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF8FAFC\"/></patternFill></fill>"          // 6: Zebra Row
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF1F5F9\"/></patternFill></fill>"          // 7: Key Label / Closed
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFEF3C7\"/></patternFill></fill>"          // 8: Grand Total Gold
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFEDD5\"/></patternFill></fill>"          // 9: InProgress Orange
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDCFCE7\"/></patternFill></fill>"          // 10: Pending / Resolved Green
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFEF9C3\"/></patternFill></fill>"          // 11: InReview Gold
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFEE2E2\"/></patternFill></fill>"          // 12: Alert Rose
                + "</fills>"
                + "<borders count=\"4\">"
                + "<border/>"
                // 1: Thin Slate Grid
                + "<border><left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left><right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right><top style=\"thin\"><color rgb=\"FFCBD5E1\"/></top><bottom style=\"thin\"><color rgb=\"FFCBD5E1\"/></bottom></border>"
                // 2: Section Header w/ Accent Blue bottom
                + "<border><left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left><right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right><top style=\"thin\"><color rgb=\"FFCBD5E1\"/></top><bottom style=\"medium\"><color rgb=\"FF2563EB\"/></bottom></border>"
                // 3: Total Row w/ Amber top & bottom
                + "<border><left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left><right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right><top style=\"medium\"><color rgb=\"FFD97706\"/></top><bottom style=\"medium\"><color rgb=\"FFD97706\"/></bottom></border>"
                + "</borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"37\">"
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/>" // 0: Default
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"left\" indent=\"1\"/></xf>" // 1: StyleBanner
                + "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"left\" indent=\"1\"/></xf>" // 2: StyleSubBanner
                + "<xf numFmtId=\"0\" fontId=\"5\" fillId=\"5\" borderId=\"2\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"left\"/></xf>" // 3: StyleSectionHeader
                + "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"4\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\" wrapText=\"1\"/></xf>" // 4: StyleTableHeader
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" // 5: StyleDataWhite
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"6\" borderId=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" // 6: StyleDataZebra
                + "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 7: StyleNumberWhite
                + "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"6\" borderId=\"1\" applyNumberFormat=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 8: StyleNumberZebra
                + "<xf numFmtId=\"165\" fontId=\"3\" fillId=\"0\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 9: StylePercentWhite
                + "<xf numFmtId=\"165\" fontId=\"3\" fillId=\"6\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 10: StylePercentZebra
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"7\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" // 11: StyleKeyLabel
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"7\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 12: StyleKeyCenter
                + "<xf numFmtId=\"0\" fontId=\"10\" fillId=\"8\" borderId=\"3\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" // 13: StyleTotalText
                + "<xf numFmtId=\"164\" fontId=\"10\" fillId=\"8\" borderId=\"3\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 14: StyleTotalNumber
                + "<xf numFmtId=\"165\" fontId=\"10\" fillId=\"8\" borderId=\"3\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 15: StyleTotalPercent
                + "<xf numFmtId=\"0\" fontId=\"5\" fillId=\"5\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 16: StyleStatusOpen
                + "<xf numFmtId=\"0\" fontId=\"6\" fillId=\"9\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 17: StyleStatusInProgress
                + "<xf numFmtId=\"0\" fontId=\"7\" fillId=\"10\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 18: StyleStatusPending
                + "<xf numFmtId=\"0\" fontId=\"8\" fillId=\"11\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 19: StyleStatusInReview
                + "<xf numFmtId=\"0\" fontId=\"9\" fillId=\"7\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 20: StyleStatusClosed
                + "<xf numFmtId=\"0\" fontId=\"11\" fillId=\"12\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\" wrapText=\"1\"/></xf>" // 21: StyleAlertText
                + "<xf numFmtId=\"164\" fontId=\"11\" fillId=\"12\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 22: StyleAlertNumber
                + "<xf numFmtId=\"0\" fontId=\"7\" fillId=\"10\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 23: StyleGreenText
                + "<xf numFmtId=\"164\" fontId=\"7\" fillId=\"10\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 24: StyleGreenNumber
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\" wrapText=\"1\"/></xf>" // 25: StyleCenterWhite
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"6\" borderId=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\" wrapText=\"1\"/></xf>" // 26: StyleCenterZebra
                + "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" // 27: StyleSubTotalText
                + "<xf numFmtId=\"164\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 28: StyleSubTotalNumber
                + "<xf numFmtId=\"165\" fontId=\"4\" fillId=\"3\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 29: StyleSubTotalPercent
                + "<xf numFmtId=\"0\" fontId=\"11\" fillId=\"0\" borderId=\"1\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 30: StyleOverdueDateWhite
                + "<xf numFmtId=\"0\" fontId=\"11\" fillId=\"6\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 31: StyleOverdueDateZebra
                + "<xf numFmtId=\"0\" fontId=\"10\" fillId=\"8\" borderId=\"3\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>" // 32: StyleRightTotalText
                + "<xf numFmtId=\"0\" fontId=\"11\" fillId=\"12\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 33: StylePriorityCritical
                + "<xf numFmtId=\"0\" fontId=\"6\" fillId=\"9\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 34: StylePriorityHigh
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"1\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 35: StylePriorityNormal
                + "<xf numFmtId=\"0\" fontId=\"9\" fillId=\"7\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" horizontal=\"center\"/></xf>" // 36: StylePriorityLow
                + "</cellXfs></styleSheet>";
        }

        private static string BuildWorksheetXml(SheetSpec sheet, bool hasDrawing)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"{0}\" xmlns:r=\"{1}\">", MainNs, RelNs);
            sb.Append("<sheetPr>");
            if (!string.IsNullOrWhiteSpace(sheet.TabColorRgb))
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<tabColor rgb=\"{0}\"/>", sheet.TabColorRgb);
            }
            sb.Append("<pageSetUpPr fitToPage=\"1\"/>");
            sb.Append("</sheetPr>");

            sb.Append("<sheetViews><sheetView workbookViewId=\"0\">");
            if (sheet.FreezeTopRows > 0)
            {
                var topLeft = "A" + (sheet.FreezeTopRows + 1).ToString(CultureInfo.InvariantCulture);
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<pane ySplit=\"{0}\" topLeftCell=\"{1}\" activePane=\"bottomLeft\" state=\"frozen\"/>",
                    sheet.FreezeTopRows,
                    topLeft);
            }
            sb.Append("</sheetView></sheetViews>");

            if (sheet.ColWidths.Count > 0)
            {
                sb.Append("<cols>");
                for (int c = 0; c < sheet.ColWidths.Count; c++)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture, "<col min=\"{0}\" max=\"{0}\" width=\"{1}\" customWidth=\"1\"/>", c + 1, sheet.ColWidths[c]);
                }

                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");
            foreach (var kv in sheet.Rows)
            {
                double height;
                var htAttr = sheet.RowHeights.TryGetValue(kv.Key, out height)
                    ? string.Format(CultureInfo.InvariantCulture, " ht=\"{0}\" customHeight=\"1\"", height)
                    : string.Empty;
                sb.AppendFormat(CultureInfo.InvariantCulture, "<row r=\"{0}\"{1}>", kv.Key, htAttr);
                kv.Value.Sort((a, b) => a.Col.CompareTo(b.Col));
                foreach (var cell in kv.Value)
                {
                    var cellRef = ColName(cell.Col) + kv.Key.ToString(CultureInfo.InvariantCulture);
                    if (cell.RichValueMetadataIndex.HasValue)
                    {
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "<c r=\"{0}\" s=\"{1}\" t=\"e\" vm=\"{2}\"><v>#VALUE!</v></c>",
                            cellRef,
                            cell.Style,
                            cell.RichValueMetadataIndex.Value);
                    }
                    else if (!string.IsNullOrEmpty(cell.Formula))
                    {
                        sb.AppendFormat(CultureInfo.InvariantCulture, "<c r=\"{0}\" s=\"{1}\"><f>{2}</f></c>", cellRef, cell.Style, Esc(cell.Formula));
                    }
                    else if (cell.Number.HasValue)
                    {
                        sb.AppendFormat(CultureInfo.InvariantCulture, "<c r=\"{0}\" s=\"{1}\"><v>{2}</v></c>", cellRef, cell.Style, cell.Number.Value);
                    }
                    else
                    {
                        sb.AppendFormat(CultureInfo.InvariantCulture, "<c r=\"{0}\" s=\"{1}\" t=\"inlineStr\"><is><t>{2}</t></is></c>", cellRef, cell.Style, Esc(cell.Text));
                    }
                }

                sb.Append("</row>");
            }

            sb.Append("</sheetData>");
            if (!string.IsNullOrWhiteSpace(sheet.AutoFilterRef))
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<autoFilter ref=\"{0}\"/>", Esc(sheet.AutoFilterRef));
            }
            if (sheet.Merges.Count > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<mergeCells count=\"{0}\">", sheet.Merges.Count);
                foreach (var m in sheet.Merges)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture, "<mergeCell ref=\"{0}\"/>", m);
                }

                sb.Append("</mergeCells>");
            }

            sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.55\" bottom=\"0.55\" header=\"0.22\" footer=\"0.22\"/>");
            sb.Append("<pageSetup orientation=\"landscape\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
            if (sheet.EnablePrintReady)
            {
                var oddHeader = string.Format(
                    CultureInfo.InvariantCulture,
                    "&L{0}&R{1}",
                    sheet.HeaderLeft ?? string.Empty,
                    sheet.HeaderRight ?? string.Empty);
                var oddFooter = "&LBIM Issue Manager — Meeting Pack&RPage &P of &N";
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<headerFooter><oddHeader>{0}</oddHeader><oddFooter>{1}</oddFooter></headerFooter>",
                    Esc(oddHeader),
                    Esc(oddFooter));
            }

            if (hasDrawing)
            {
                sb.Append("<drawing r:id=\"rIdDraw1\"/>");
            }

            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static string ColName(int idx)
        {
            var sb = new StringBuilder();
            while (idx > 0)
            {
                idx--;
                sb.Insert(0, (char)('A' + (idx % 26)));
                idx /= 26;
            }

            return sb.ToString();
        }

        private static string Esc(string text)
        {
            return SecurityElement.Escape(text ?? string.Empty) ?? string.Empty;
        }
    }
}
