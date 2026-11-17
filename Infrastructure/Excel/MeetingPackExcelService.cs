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

namespace BIMIssueManager.AddIn.Infrastructure.Excel
{
    /// <summary>
    /// Exports a 5-sheet BIM Coordination Meeting Workbook (.xlsx) combining multiple
    /// buildings/NWF models: Meeting Agenda, Minutes of Meeting, Issue Log (with thumbnails),
    /// Clash Detection (all buildings + KPI formulas), and Roles Directory.
    /// </summary>
    internal sealed class MeetingPackExcelService
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string DrawNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        private const string DmlMainNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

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

        private sealed class SheetSpec
        {
            public string Name;
            public List<double> ColWidths = new List<double>();
            public SortedDictionary<int, double> RowHeights = new SortedDictionary<int, double>();
            public SortedDictionary<int, List<CellSpec>> Rows = new SortedDictionary<int, List<CellSpec>>();
            public List<string> Merges = new List<string>();
            public List<SheetImageSpec> Images = new List<SheetImageSpec>();

            public void SetText(int row, int col, string text, int style = 4)
            {
                GetRow(row).Add(new CellSpec { Col = col, Text = text ?? string.Empty, Style = style });
            }

            public void SetNumber(int row, int col, double value, int style = 5)
            {
                GetRow(row).Add(new CellSpec { Col = col, Number = value, Style = style });
            }

            public void SetFormula(int row, int col, string formula, int style = 5)
            {
                GetRow(row).Add(new CellSpec { Col = col, Formula = formula, Style = style });
            }

            public void SetRichImage(int row, int col, int richValueMetadataIndex, int style = 4)
            {
                GetRow(row).Add(new CellSpec { Col = col, RichValueMetadataIndex = richValueMetadataIndex, Style = style });
            }

            public void Merge(int r1, int c1, int r2, int c2)
            {
                Merges.Add(ColName(c1) + r1.ToString(CultureInfo.InvariantCulture) + ":" + ColName(c2) + r2.ToString(CultureInfo.InvariantCulture));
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

            var agendaSheet = BuildAgendaSheet(dataset, profile);
            var minutesSheet = BuildMinutesSheet(dataset, profile);
            var issueLogSheet = BuildIssueLogSheet(dataset, profile, imageMode, richImages);
            var clashSheet = BuildClashDetectionSheet(dataset, profile);
            var rolesSheet = BuildRolesDirectorySheet();

            var sheets = new[] { agendaSheet, minutesSheet, issueLogSheet, clashSheet, rolesSheet };

            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var drawingIndex = 0;
                var sheetDrawingMap = new Dictionary<int, int>();
                var nextImgId = 1;
                var hasRichImages = imageMode == ExcelImageExportMode.PlaceInCell && richImages.Count > 0;

                if (hasRichImages)
                {
                    ExcelRichImageWriter.WriteRichDataPackageParts(zip, richImages);
                }

                for (int i = 0; i < sheets.Length; i++)
                {
                    if (!hasRichImages && sheets[i].Images.Count > 0)
                    {
                        drawingIndex++;
                        sheetDrawingMap[i + 1] = drawingIndex;
                        WriteDrawingParts(zip, drawingIndex, sheets[i].Images, ref nextImgId);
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

                WriteEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Length, drawingIndex, hasRichImages));
                WriteEntry(
                    zip,
                    "_rels/.rels",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\"><Relationship Id=\"rId1\" Type=\"{1}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
                        PkgRelNs,
                        RelNs));
                WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets));
                WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Length, hasRichImages));
                WriteEntry(zip, "xl/styles.xml", BuildStylesXml());
            }
        }

        private static SheetSpec BuildAgendaSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Meeting Agenda",
                ColWidths = { 8, 32, 56, 30, 14, 15 }
            };

            s.RowHeights[1] = 26;
            s.SetText(1, 1, "วาระการประชุม (Meeting Agenda)", 1);
            s.Merge(1, 1, 1, 6);
            s.SetText(2, 1, p.ProjectName, 2);
            s.Merge(2, 1, 2, 6);

            s.SetText(3, 1, "โครงการ", 7); s.SetText(3, 2, p.ProjectName, 4); s.Merge(3, 2, 3, 3);
            s.SetText(3, 4, "การประชุม", 7); s.SetText(3, 5, p.MeetingNumber, 4); s.Merge(3, 5, 3, 6);

            s.SetText(4, 1, "หัวข้อประชุม", 7); s.SetText(4, 2, p.MeetingTopic, 4); s.Merge(4, 2, 4, 3);
            s.SetText(4, 4, "รอบตรวจ", 7); s.SetText(4, 5, p.ReviewCycle, 4); s.Merge(4, 5, 4, 6);

            s.SetText(5, 1, "วันที่ประชุม", 7); s.SetText(5, 2, p.MeetingDate, 4); s.Merge(5, 2, 5, 3);
            s.SetText(5, 4, "เวลา", 7); s.SetText(5, 5, p.MeetingTimeRange, 4); s.Merge(5, 5, 5, 6);

            s.SetText(6, 1, "สถานที่", 7); s.SetText(6, 2, p.Location, 4); s.Merge(6, 2, 6, 3);
            s.SetText(6, 4, "เวลาเริ่ม", 7); s.SetText(6, 5, p.StartTime, 4); s.Merge(6, 5, 6, 6);

            s.SetText(8, 1, "วาระการประชุม (Agenda Items)", 2);
            s.Merge(8, 1, 8, 6);

            string[] headers = { "ลำดับ", "วาระ", "รายละเอียด", "ผู้นำเสนอ", "เวลา (นาที)", "เริ่ม" };
            for (int c = 0; c < headers.Length; c++)
            {
                s.SetText(9, c + 1, headers[c], 3);
            }

            var startSeconds = ParseStartTimeOfDay(p.StartTime);
            var agendaItems = p.AgendaItems != null && p.AgendaItems.Count > 0
                ? p.AgendaItems
                : MeetingStandardDirectory.CreateDefaultAgendaItems();

            int row = 10;
            int firstAgendaRow = row;
            foreach (var item in agendaItems)
            {
                s.RowHeights[row] = 30;
                var detailText = item.Details ?? string.Empty;
                if (p.InjectLiveStatsIntoAgenda)
                {
                    if (item.Order == 3)
                    {
                        detailText = string.Format(
                            CultureInfo.InvariantCulture,
                            "พบทั้งหมด {0:N0} จุด | New {1:N0} | Active {2:N0} | Reviewed {3:N0} | Approved {4:N0} | Resolved {5:N0} | ยังไม่ Resolved {6:N0} จุด",
                            ds.TotalClashes,
                            ds.TotalClashNew,
                            ds.TotalClashActive,
                            ds.TotalClashReviewed,
                            ds.TotalClashApproved,
                            ds.TotalClashResolved,
                            ds.TotalClashRemaining);
                    }
                    else if (item.Order == 4)
                    {
                        detailText = string.Format(
                            CultureInfo.InvariantCulture,
                            "Open {0} | In Progress {1} | Pending {2} | In Review {3} | Closed {4} | รวม {5} รายการ",
                            ds.OpenCount,
                            ds.InProgressCount,
                            ds.PendingCount,
                            ds.InReviewCount,
                            ds.ClosedCount,
                            ds.TotalIssues);
                    }
                    else if (item.Order == 5)
                    {
                        detailText = string.Format(
                            CultureInfo.InvariantCulture,
                            "ยังไม่ปิด {0} รายการ | ยังไม่มีผู้รับผิดชอบ {1} | ยังไม่กำหนดวันเสร็จ {2} | เกินกำหนด {3} รายการ (รายละเอียดด้านล่าง)",
                            ds.UnclosedCount,
                            ds.UnassignedUnclosedCount,
                            ds.MissingDueDateUnclosedCount,
                            ds.OverdueUnclosedCount);
                    }
                }

                s.SetNumber(row, 1, item.Order, 5);
                s.SetText(row, 2, item.Topic, 4);
                s.SetText(row, 3, detailText, 4);
                s.SetText(row, 4, item.Presenter, 4);
                s.SetNumber(row, 5, Math.Max(0, item.DurationMinutes), 5);
                s.SetText(row, 6, startSeconds.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture), 4);
                startSeconds = startSeconds.Add(TimeSpan.FromMinutes(Math.Max(0, item.DurationMinutes)));
                row++;
            }

            int lastAgendaRow = row - 1;
            s.SetText(row, 4, "รวมเวลา", 6);
            if (lastAgendaRow >= firstAgendaRow)
            {
                s.SetFormula(row, 5, string.Format(CultureInfo.InvariantCulture, "SUM(E{0}:E{1})", firstAgendaRow, lastAgendaRow), 6);
            }
            else
            {
                s.SetNumber(row, 5, 0, 6);
            }
            s.SetText(row, 6, "สิ้นสุด " + startSeconds.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture), 6);

            row += 2;
            s.SetText(row, 1, "รายการ Issue ที่ยังไม่ปิด (ต้องหารือ / ติดตาม)", 2);
            s.Merge(row, 1, row, 6);
            row++;

            string[] openHeaders = { "Issue ID", "รายการปัญหา", "อาคาร", "ผู้รับผิดชอบ", "กำหนดเสร็จ", "สถานะ" };
            for (int c = 0; c < openHeaders.Length; c++)
            {
                s.SetText(row, c + 1, openHeaders[c], 3);
            }
            row++;

            var unclosed = ds.Buildings
                .SelectMany(b => b.Issues
                    .Where(i => i.Status != IssueStatus.Closed)
                    .Select(i => new { Building = b.BuildingCode, Issue = i }))
                .ToList();

            if (unclosed.Count == 0)
            {
                s.SetText(row, 1, "ไม่มีรายการ Issue ที่ค้างดำเนินการ", 4);
                s.Merge(row, 1, row, 6);
            }
            else
            {
                foreach (var entry in unclosed)
                {
                    var iss = entry.Issue;
                    var assignee = string.IsNullOrWhiteSpace(iss.Assignee) ? "ยังไม่ระบุ" : iss.Assignee;
                    var due = iss.DueDate.HasValue ? iss.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "ยังไม่ระบุ";
                    s.SetText(row, 1, iss.DisplayId, 7);
                    s.SetText(row, 2, iss.Title, 4);
                    s.SetText(row, 3, entry.Building, 4);
                    s.SetText(row, 4, assignee, 4);
                    s.SetText(row, 5, due, 4);
                    s.SetText(row, 6, FormatEnglishStatus(iss.Status), iss.Status == IssueStatus.Open ? 8 : 4);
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
                ColWidths = { 26, 44, 24, 28 }
            };

            s.RowHeights[1] = 26;
            s.SetText(1, 1, "บันทึกการประชุม (Minutes of Meeting)", 1);
            s.Merge(1, 1, 1, 4);

            s.SetText(3, 1, "โครงการ", 7); s.SetText(3, 2, p.ProjectName, 4);
            s.SetText(3, 3, "การประชุม", 7); s.SetText(3, 4, p.MeetingNumber, 4);

            s.SetText(4, 1, "หัวข้อประชุม", 7); s.SetText(4, 2, p.MeetingTopic, 4);
            s.SetText(4, 3, "รอบตรวจ", 7); s.SetText(4, 4, p.ReviewCycle, 4);

            s.SetText(5, 1, "วันที่ประชุม", 7); s.SetText(5, 2, p.MeetingDate, 4);
            s.SetText(5, 3, "เวลา", 7); s.SetText(5, 4, p.MeetingTimeRange, 4);

            s.SetText(6, 1, "สถานที่", 7); s.SetText(6, 2, p.Location, 4);

            int row = 8;
            s.SetText(row, 1, "วัตถุประสงค์การประชุม (Purpose)", 2);
            s.Merge(row, 1, row, 4);
            row++;

            var purposeLines = (p.PurposeText ?? string.Empty)
                .Replace("\r\n", "\n")
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < purposeLines.Length; i++)
            {
                var line = purposeLines[i].Trim();
                var textOnly = RegexStripLeadingNumber(line);
                s.SetNumber(row, 1, i + 1, 5);
                s.SetText(row, 2, textOnly, 4);
                s.Merge(row, 2, row, 4);
                row++;
            }

            row++;
            s.SetText(row, 1, "สรุปภาพรวมประเด็นปัญหา (Executive Overview)", 2);
            s.Merge(row, 1, row, 4);
            row++;

            var overviewText = string.IsNullOrWhiteSpace(p.ExecutiveOverview)
                ? MeetingPackDataBuilder.GenerateExecutiveOverview(ds)
                : p.ExecutiveOverview;
            var overviewLines = overviewText.Replace("\r\n", "\n").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in overviewLines)
            {
                s.RowHeights[row] = 34;
                s.SetText(row, 1, line.Trim(), line.StartsWith("ความเสี่ยง", StringComparison.OrdinalIgnoreCase) ? 8 : 4);
                s.Merge(row, 1, row, 4);
                row++;
            }

            row++;
            s.SetText(row, 1, "ผู้เข้าร่วมการประชุม (Attendees)", 2);
            s.Merge(row, 1, row, 4);
            row++;
            string[] attHeaders = { "ชื่อ-นามสกุล", "ตำแหน่ง", "หน่วยงาน / ฝ่าย", "สถานะ" };
            for (int c = 0; c < attHeaders.Length; c++)
            {
                s.SetText(row, c + 1, attHeaders[c], 3);
            }
            row++;

            if (p.Attendees != null && p.Attendees.Count > 0)
            {
                foreach (var att in p.Attendees)
                {
                    s.SetText(row, 1, att.FullName, 4);
                    s.SetText(row, 2, att.Role, 4);
                    s.SetText(row, 3, att.Department, 4);
                    s.SetText(row, 4, string.IsNullOrWhiteSpace(att.Status) ? "เข้าร่วม" : att.Status, 4);
                    row++;
                }
            }
            else
            {
                s.SetText(row, 1, "(ยังไม่ได้ระบุรายชื่อผู้เข้าร่วม)", 4);
                s.Merge(row, 1, row, 4);
                row++;
            }

            row++;
            s.SetText(row, 1, "สรุปสถานะประเด็นปัญหา (Issue Status Summary)", 2);
            s.Merge(row, 1, row, 3);
            row++;
            s.SetText(row, 1, "สถานะ", 3);
            s.SetText(row, 2, "จำนวน", 3);
            s.SetText(row, 3, "คำอธิบาย", 3);
            row++;

            int statusStartRow = row;
            var statusDefs = new[]
            {
                new { Name = "Open", Count = ds.OpenCount, Desc = "รอดำเนินการ" },
                new { Name = "In Progress", Count = ds.InProgressCount, Desc = "กำลังแก้ไข" },
                new { Name = "Pending", Count = ds.PendingCount, Desc = "รอข้อมูล / ติด RFI" },
                new { Name = "In Review", Count = ds.InReviewCount, Desc = "แก้ไขแล้ว รอตรวจอนุมัติ" },
                new { Name = "Closed", Count = ds.ClosedCount, Desc = "แก้ไขเสร็จสิ้น / ปิดงาน (รวมที่ Pull Resolved)" }
            };
            foreach (var st in statusDefs)
            {
                s.SetText(row, 1, st.Name, 4);
                s.SetNumber(row, 2, st.Count, 5);
                s.SetText(row, 3, st.Desc, 4);
                row++;
            }
            int statusEndRow = row - 1;
            s.SetText(row, 1, "ประเด็นทั้งหมด", 6);
            s.SetFormula(row, 2, string.Format(CultureInfo.InvariantCulture, "SUM(B{0}:B{1})", statusStartRow, statusEndRow), 6);
            s.SetText(row, 3, "รวมทุกอาคาร", 6);
            row += 2;

            s.SetText(row, 1, "กำหนดการประชุมครั้งถัดไป (Next Meeting)", 2);
            s.Merge(row, 1, row, 4);
            row++;
            s.SetText(row, 1, "กำหนดการ", 7); s.SetText(row, 2, p.NextMeetingDate, 4);
            s.SetText(row, 3, "เวลา", 7); s.SetText(row, 4, p.NextMeetingTime, 4);
            row++;
            s.SetText(row, 1, "สถานที่", 7); s.SetText(row, 2, p.NextMeetingLocation, 4);
            s.SetText(row, 3, "วาระสำคัญ", 7); s.SetText(row, 4, p.NextMeetingTopic, 4);
            row += 2;

            s.SetText(row, 1, "ผู้บันทึกการประชุม", 2);
            s.Merge(row, 1, row, 4);
            row++;
            s.SetText(row, 1, "ชื่อ", 7); s.SetText(row, 2, p.RecorderName, 4);
            s.SetText(row, 3, "ตำแหน่ง", 7); s.SetText(row, 4, p.RecorderRole, 4);

            return s;
        }

        private static SheetSpec BuildIssueLogSheet(
            MeetingPackDataset ds,
            MeetingPackProfile p,
            ExcelImageExportMode imageMode,
            IList<byte[]> richImages)
        {
            var s = new SheetSpec
            {
                Name = "Issue Log",
                ColWidths = { 12, 22, 30, 10, 18, 20, 34, 13, 14 }
            };

            const double emusPerPixel = 9525.0;
            const double imageColumnWidthPixels = 154.0;
            const double imageRowHeightPixels = 98.0;
            const double cellPaddingPixels = 4.0;

            string[] headers = { "Issue ID", "รูปภาพ", "รายการปัญหา", "อาคาร", "ตำแหน่ง", "ผู้รับผิดชอบ", "แนวทางแก้ไข / มติที่ประชุม", "กำหนดเสร็จ", "สถานะ" };
            int row = 1;

            foreach (var building in ds.Buildings)
            {
                s.RowHeights[row] = 24;
                s.SetText(row, 1, "ประเด็นปัญหาและการแก้ไข (BIM Issue & Action Tracking Log) — อาคาร " + building.BuildingCode, 1);
                s.Merge(row, 1, row, 9);
                row++;

                s.SetText(row, 1, string.Format(CultureInfo.InvariantCulture, "โครงการ {0} , {1}, {2}", p.ProjectName, p.MeetingNumber, p.ReviewCycle), 2);
                s.Merge(row, 1, row, 9);
                row += 2;

                for (int c = 0; c < headers.Length; c++)
                {
                    s.SetText(row, c + 1, headers[c], 3);
                }
                row++;

                if (building.Issues.Count == 0)
                {
                    s.SetText(row, 1, "ไม่มีรายการประเด็นสำหรับอาคาร " + building.BuildingCode, 4);
                    s.Merge(row, 1, row, 9);
                    row += 2;
                    continue;
                }

                foreach (var issue in building.Issues)
                {
                    var location = CombineLevelAndLocation(issue.Level, issue.Location);
                    string comment;
                    building.LatestCommentsByIssueId.TryGetValue(issue.Id, out comment);

                    int imgW;
                    int imgH;
                    byte[] thumbBytes = TryLoadThumbnailBytes(building, issue.Id, out imgW, out imgH);
                    if (thumbBytes != null)
                    {
                        s.RowHeights[row] = 74;
                        if (imageMode == ExcelImageExportMode.PlaceInCell)
                        {
                            richImages.Add(thumbBytes);
                            s.SetRichImage(row, 2, richImages.Count, 4);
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
                                RowOneBased = row,
                                ColZeroBased = 1,
                                PngBytes = thumbBytes,
                                WidthEmu = widthEmu,
                                HeightEmu = heightEmu,
                                OffsetXEmu = offsetX,
                                OffsetYEmu = offsetY
                            });
                            s.SetText(row, 2, string.Empty, 4);
                        }
                    }
                    else
                    {
                        s.RowHeights[row] = 26;
                        s.SetText(row, 2, string.Empty, 4);
                    }

                    s.SetText(row, 1, issue.DisplayId, 7);
                    s.SetText(row, 3, issue.Title, 4);
                    s.SetText(row, 4, building.BuildingCode, 4);
                    s.SetText(row, 5, location, 4);
                    s.SetText(row, 6, issue.Assignee, 4);
                    s.SetText(row, 7, comment ?? string.Empty, 4);
                    s.SetText(row, 8, issue.DueDate.HasValue ? issue.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty, 4);
                    s.SetText(row, 9, FormatEnglishStatus(issue.Status), issue.Status == IssueStatus.Open ? 8 : 4);
                    row++;
                }

                row += 2;
            }

            if (ds.Buildings.Count == 0)
            {
                s.SetText(1, 1, "ไม่มีข้อมูลอาคารที่เลือกสำหรับออกรายงาน Issue Log", 2);
                s.Merge(1, 1, 1, 9);
            }

            return s;
        }

        private static SheetSpec BuildClashDetectionSheet(MeetingPackDataset ds, MeetingPackProfile p)
        {
            var s = new SheetSpec
            {
                Name = "Clash Detection",
                ColWidths = { 10, 34, 12, 14, 10, 10, 8, 8, 10, 10, 10, 3, 18, 12 }
            };

            s.RowHeights[1] = 26;
            s.SetText(1, 1, "ประเด็นพบจุดขัดแย้ง (Clash Detection)", 1);
            s.Merge(1, 1, 1, 11);
            s.SetText(2, 1, string.Format(CultureInfo.InvariantCulture, "โครงการ {0} , {1}, {2}", p.ProjectName, p.MeetingNumber, p.ReviewCycle), 2);
            s.Merge(2, 1, 2, 11);

            string[] headers = { "Test ID", "Clash Test Name", "Clash Type", "Tolerance (mm)", "Priority", "Clashes", "New", "Active", "Reviewed", "Approved", "Resolved" };
            for (int c = 0; c < headers.Length; c++)
            {
                s.SetText(4, c + 1, headers[c], 3);
            }

            int row = 5;
            var buildingSummaryRows = new List<Tuple<string, int>>();

            foreach (var building in ds.Buildings)
            {
                s.SetText(row, 2, "อาคาร " + building.BuildingCode, 2);
                s.Merge(row, 1, row, 11);
                row++;

                int firstTestRow = row;
                if (building.ClashTests.Count == 0)
                {
                    s.SetText(row, 2, "(ไม่มีข้อมูล Clash Test — กด Refresh Snapshot หรือ Import Clash XML)", 4);
                    s.SetFormula(row, 6, string.Format(CultureInfo.InvariantCulture, "SUM(G{0}:K{0})", row), 5);
                    for (int c = 7; c <= 11; c++) s.SetNumber(row, c, 0, 5);
                    row++;
                }
                else
                {
                    foreach (var ct in building.ClashTests)
                    {
                        s.SetText(row, 1, ct.TestCode, 4);
                        s.SetText(row, 2, ct.TestName, 4);
                        s.SetText(row, 3, ct.ClashType, 4);
                        s.SetNumber(row, 4, ct.ToleranceMm, 5);
                        s.SetText(row, 5, ct.Priority, 4);
                        s.SetFormula(row, 6, string.Format(CultureInfo.InvariantCulture, "SUM(G{0}:K{0})", row), 5);
                        s.SetNumber(row, 7, ct.NewCount, 5);
                        s.SetNumber(row, 8, ct.ActiveCount, 5);
                        s.SetNumber(row, 9, ct.ReviewedCount, 5);
                        s.SetNumber(row, 10, ct.ApprovedCount, 5);
                        s.SetNumber(row, 11, ct.ResolvedCount, 5);
                        row++;
                    }
                }

                int lastTestRow = row - 1;
                s.SetText(row, 2, "สรุป อาคาร " + building.BuildingCode, 6);
                for (int c = 6; c <= 11; c++)
                {
                    s.SetFormula(row, c, string.Format(CultureInfo.InvariantCulture, "SUM({0}{1}:{0}{2})", ColName(c), firstTestRow, lastTestRow), 6);
                }

                buildingSummaryRows.Add(Tuple.Create(building.BuildingCode, row));
                row += 2;
            }

            int grandTotalRow = row;
            s.SetText(grandTotalRow, 2, "ทั้งหมด", 6);
            if (buildingSummaryRows.Count > 0)
            {
                for (int c = 6; c <= 11; c++)
                {
                    var col = ColName(c);
                    var sumExpr = string.Join("+", buildingSummaryRows.Select(b => col + b.Item2.ToString(CultureInfo.InvariantCulture)));
                    s.SetFormula(grandTotalRow, c, sumExpr, 6);
                }
            }
            else
            {
                for (int c = 6; c <= 11; c++) s.SetNumber(grandTotalRow, c, 0, 6);
            }

            // Right-side KPI boxes (Grand Total + each building)
            int kpiRow = 4;
            WriteClashKpiCard(s, ref kpiRow, "ทั้งหมด", grandTotalRow);
            kpiRow++;
            foreach (var bSum in buildingSummaryRows)
            {
                WriteClashKpiCard(s, ref kpiRow, "อาคาร " + bSum.Item1, bSum.Item2);
                kpiRow++;
            }

            return s;
        }

        private static void WriteClashKpiCard(SheetSpec s, ref int row, string title, int sumRow)
        {
            s.SetText(row, 13, title, 2);
            s.Merge(row, 13, row, 14);
            row++;
            s.SetText(row, 13, "สถานะ", 3);
            s.SetText(row, 14, "จำนวนจุด", 3);
            row++;

            var labels = new[] { "New", "Active", "Reviewed", "Approved", "Resolved" };
            var cols = new[] { "G", "H", "I", "J", "K" };
            for (int i = 0; i < labels.Length; i++)
            {
                s.SetText(row, 13, labels[i], 4);
                s.SetFormula(row, 14, cols[i] + sumRow.ToString(CultureInfo.InvariantCulture), 5);
                row++;
            }
        }

        private static SheetSpec BuildRolesDirectorySheet()
        {
            var s = new SheetSpec
            {
                Name = "Roles Directory",
                ColWidths = { 44, 46 }
            };

            s.RowHeights[1] = 26;
            s.SetText(1, 1, "ตำแหน่งและหน่วยงาน / ฝ่ายที่ควรมีในการประชุม BIM Coordination", 1);
            s.Merge(1, 1, 1, 2);

            s.SetText(3, 1, "1. ตำแหน่งหลักในการประสานงาน", 2);
            s.Merge(3, 1, 3, 2);
            s.SetText(4, 1, "ตำแหน่ง", 3);
            s.SetText(4, 2, "หน่วยงาน / ฝ่าย", 3);

            int row = 5;
            foreach (var entry in MeetingStandardDirectory.CoreRoles)
            {
                s.SetText(row, 1, entry.RoleName, 4);
                s.SetText(row, 2, entry.DepartmentName, 4);
                row++;
            }

            row++;
            s.SetText(row, 1, "2. ผู้เชี่ยวชาญเพิ่มเติมตามวาระและขอบเขตโครงการ", 2);
            s.Merge(row, 1, row, 2);
            row++;
            s.SetText(row, 1, "ตำแหน่ง", 3);
            s.SetText(row, 2, "หน่วยงาน / ฝ่าย", 3);
            row++;

            foreach (var entry in MeetingStandardDirectory.SpecialistRoles)
            {
                s.SetText(row, 1, entry.RoleName, 4);
                s.SetText(row, 2, entry.DepartmentName, 4);
                row++;
            }

            return s;
        }

        private static byte[] TryLoadThumbnailBytes(MeetingBuildingDataset building, Guid issueId, out int pixelWidth, out int pixelHeight)
        {
            pixelWidth = 0;
            pixelHeight = 0;
            string relPath;
            if (building == null
                || string.IsNullOrWhiteSpace(building.AttachmentRootDirectory)
                || !building.PrimaryImageRelativePaths.TryGetValue(issueId, out relPath)
                || string.IsNullOrWhiteSpace(relPath))
            {
                return null;
            }

            var fullPath = Path.Combine(building.AttachmentRootDirectory, relPath);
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
                case IssueStatus.Pending: return "Pending";
                case IssueStatus.InReview: return "In Review";
                case IssueStatus.Closed: return "Closed";
                default: return "Open";
            }
        }

        private static TimeSpan ParseStartTimeOfDay(string text)
        {
            TimeSpan parsed;
            if (!string.IsNullOrWhiteSpace(text) && TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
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

        private static void WriteDrawingParts(
            ZipArchive zip,
            int drawingIndex,
            List<SheetImageSpec> images,
            ref int nextImgId)
        {
            var rels = new StringBuilder();
            rels.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"{0}\">", PkgRelNs);
            var draw = new StringBuilder();
            draw.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><xdr:wsDr xmlns:xdr=\"{0}\" xmlns:a=\"{1}\">", DrawNs, DmlMainNs);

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

            rels.Append("</Relationships>");
            draw.Append("</xdr:wsDr>");

            WriteEntry(zip, string.Format(CultureInfo.InvariantCulture, "xl/drawings/_rels/drawing{0}.xml.rels", drawingIndex), rels.ToString());
            WriteEntry(zip, string.Format(CultureInfo.InvariantCulture, "xl/drawings/drawing{0}.xml", drawingIndex), draw.ToString());
        }

        private static void WriteEntry(ZipArchive zip, string path, string content)
        {
            using (var stream = zip.CreateEntry(path).Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private static string BuildContentTypesXml(int sheetCount, int drawingCount, bool hasRichImages)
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

            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string BuildWorkbookXml(SheetSpec[] sheets)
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

            sb.Append("</sheets></workbook>");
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
                + "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0\"/></numFmts>"
                + "<fonts count=\"4\">"
                + "<font><sz val=\"10\"/><color rgb=\"FF0F172A\"/><name val=\"Segoe UI\"/></font>"
                + "<font><b/><sz val=\"13\"/><color rgb=\"FF0B5AA0\"/><name val=\"Segoe UI\"/></font>"
                + "<font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Segoe UI\"/></font>"
                + "<font><b/><sz val=\"10\"/><color rgb=\"FF0F172A\"/><name val=\"Segoe UI\"/></font>"
                + "</fonts>"
                + "<fills count=\"7\">"
                + "<fill><patternFill patternType=\"none\"/></fill>"
                + "<fill><patternFill patternType=\"gray125\"/></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE8F1FB\"/></patternFill></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF0F6CBD\"/></patternFill></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFEF9C3\"/></patternFill></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF1F5F9\"/></patternFill></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFDECEA\"/></patternFill></fill>"
                + "</fills>"
                + "<borders count=\"2\"><border/><border><left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left><right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right><top style=\"thin\"><color rgb=\"FFCBD5E1\"/></top><bottom style=\"thin\"><color rgb=\"FFCBD5E1\"/></bottom></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"9\">"
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/>"
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" applyFont=\"1\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"2\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"><alignment vertical=\"center\" horizontal=\"center\" wrapText=\"1\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyBorder=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>"
                + "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" applyNumberFormat=\"1\" applyBorder=\"1\"><alignment vertical=\"center\" horizontal=\"right\"/></xf>"
                + "<xf numFmtId=\"164\" fontId=\"3\" fillId=\"4\" borderId=\"1\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"5\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"6\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>"
                + "</cellXfs></styleSheet>";
        }

        private static string BuildWorksheetXml(SheetSpec sheet, bool hasDrawing)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"{0}\" xmlns:r=\"{1}\">", MainNs, RelNs);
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
            if (sheet.Merges.Count > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<mergeCells count=\"{0}\">", sheet.Merges.Count);
                foreach (var m in sheet.Merges)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture, "<mergeCell ref=\"{0}\"/>", m);
                }

                sb.Append("</mergeCells>");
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
