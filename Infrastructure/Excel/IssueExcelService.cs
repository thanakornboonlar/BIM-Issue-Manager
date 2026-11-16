using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Excel
{
    public enum ExcelImageExportMode
    {
        FloatingInCell,
        PlaceInCell
    }

    public sealed class IssueExcelImportRow
    {
        public int RowNumber { get; }
        public string Title { get; }
        public string Status { get; }
        public string Priority { get; }
        public string Assignee { get; }
        public string DueDate { get; }
        public string Level { get; }
        public string Location { get; }
        public string SourceType { get; }
        public string Result { get; }
        public string Details { get; }
        public Issue Issue { get; }
        public bool IsImportable { get; }

        internal IssueExcelImportRow(
            int rowNumber,
            string title,
            string status,
            string priority,
            string assignee,
            string dueDate,
            string level,
            string location,
            string sourceType,
            string result,
            string details,
            Issue issue,
            bool isImportable)
        {
            RowNumber = rowNumber;
            Title = title;
            Status = status;
            Priority = priority;
            Assignee = assignee;
            DueDate = dueDate;
            Level = level;
            Location = location;
            SourceType = sourceType;
            Result = result;
            Details = details;
            Issue = issue;
            IsImportable = isImportable;
        }
    }

    public sealed class IssueExcelService
    {
        private const string SpreadsheetNamespace =            "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string SpreadsheetDrawingNamespace =
            "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        private const string DrawingNamespace =
            "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string OfficeRelationshipNamespace =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRelationshipNamespace =
            "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string RichDataNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
        private const string RichDataTypesNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata2";
        private const string RichValueRelNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2022/richvaluerel";
        private const string RichValueExtensionUri =
            "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}";
        private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

        private static readonly string[] Headers =
        {
            "Title",
            "Description",
            "Status",
            "Priority",
            "Assignee",
            "SourceType",
            "SourceReference",
            "DueDate",
            "Level",
            "Location",
            "RootCause",
            "IssueType",
            "IssueSubtype",
            "StartDate",
            "Visibility",
            "Watchers"
        };

        private static readonly string[] ExportHeaders =
        {
            "ISSUE ID",
            "Image",
            "Title",
            "Level",
            "Location",
            "Status",
            "Priority",
            "Assignee",
            "Due date",
            "Source",
            "Description",
            "SourceReference",
            "Root cause",
            "Type",
            "Subtype",
            "Start date",
            "Visibility",
            "Watchers"
        };

        public void Export(IEnumerable<Issue> issues, string filePath)
        {
            Export(issues, new Dictionary<Guid, byte[]>(), filePath);
        }

        public void Export(
            IEnumerable<Issue> issues,
            IDictionary<Guid, byte[]> imagesByIssueId,
            string filePath)
        {
            Export(issues, imagesByIssueId, filePath, ExcelImageExportMode.FloatingInCell);
        }

        public void Export(
            IEnumerable<Issue> issues,
            IDictionary<Guid, byte[]> imagesByIssueId,
            string filePath,
            ExcelImageExportMode imageMode)
        {
            Export(issues, imagesByIssueId, filePath, imageMode, null);
        }

        public void Export(
            IEnumerable<Issue> issues,
            IDictionary<Guid, byte[]> imagesByIssueId,
            string filePath,
            ExcelImageExportMode imageMode,
            IList<CustomFieldDefinition> customFields)
        {
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            if (imagesByIssueId == null)
            {
                throw new ArgumentNullException(nameof(imagesByIssueId));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Export file path is required.", nameof(filePath));
            }

            if (!Enum.IsDefined(typeof(ExcelImageExportMode), imageMode))
            {
                throw new ArgumentOutOfRangeException(nameof(imageMode));
            }

            var issueList = issues.ToList();
            var images = CreateExportImages(issueList, imagesByIssueId);
            var includeDrawing = images.Count > 0
                && imageMode == ExcelImageExportMode.FloatingInCell;
            var includeRichImages = images.Count > 0
                && imageMode == ExcelImageExportMode.PlaceInCell;
            using (var file = new FileStream(
                filePath,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false))
            {
                WritePackageXml(
                    archive,
                    "[Content_Types].xml",
                    writer => WriteContentTypes(writer, images.Count > 0, imageMode));
                WritePackageXml(archive, "_rels/.rels", WriteRootRelationships);
                WritePackageXml(archive, "xl/workbook.xml", WriteWorkbook);
                WritePackageXml(
                    archive,
                    "xl/_rels/workbook.xml.rels",
                    writer => WriteWorkbookRelationships(writer, includeRichImages));
                WritePackageXml(
                    archive,
                    "xl/worksheets/sheet1.xml",
                    writer => WriteWorksheet(writer, issueList, images, imageMode, customFields));
                if (includeDrawing)
                {
                    WritePackageXml(
                        archive,
                        "xl/worksheets/_rels/sheet1.xml.rels",
                        WriteWorksheetRelationships);
                    WritePackageXml(
                        archive,
                        "xl/drawings/drawing1.xml",
                        writer => WriteDrawing(writer, images));
                    WritePackageXml(
                        archive,
                        "xl/drawings/_rels/drawing1.xml.rels",
                        writer => WriteDrawingRelationships(writer, images));
                }

                if (includeRichImages)
                {
                    WritePackageXml(
                        archive,
                        "xl/metadata.xml",
                        writer => WriteMetadata(writer, images.Count));
                    WritePackageXml(
                        archive,
                        "xl/richData/rdrichvalue.xml",
                        writer => WriteRichValueData(writer, images.Count));
                    WritePackageXml(
                        archive,
                        "xl/richData/rdrichvaluestructure.xml",
                        WriteRichValueStructure);
                    WritePackageXml(
                        archive,
                        "xl/richData/richValueRel.xml",
                        writer => WriteRichValueRelationships(writer, images.Count));
                    WritePackageXml(
                        archive,
                        "xl/richData/_rels/richValueRel.xml.rels",
                        writer => WriteRichValueRelationshipParts(writer, images.Count));
                    WritePackageXml(
                        archive,
                        "xl/richData/rdRichValueTypes.xml",
                        WriteRichValueTypes);
                }

                for (var index = 0; index < images.Count; index++)
                {
                    WritePackageBytes(
                        archive,
                        "xl/media/image" + (index + 1).ToString(CultureInfo.InvariantCulture)
                            + ".png",
                        images[index].Data);
                }
            }
        }

        public void ExportTemplate(string filePath)
        {
            Export(new List<Issue>(), filePath);
        }

        public IList<IssueExcelImportRow> ReadImportPreview(
            string filePath,
            IEnumerable<Issue> existingIssues)
        {
            return ReadImportPreview(filePath, existingIssues, null);
        }

        public IList<IssueExcelImportRow> ReadImportPreview(
            string filePath,
            IEnumerable<Issue> existingIssues,
            IList<CustomFieldDefinition> customFields)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Import file path is required.", nameof(filePath));
            }

            if (existingIssues == null)
            {
                throw new ArgumentNullException(nameof(existingIssues));
            }

            var knownSources = new HashSet<string>(
                existingIssues
                    .Where(issue => issue.SourceType != IssueSourceType.Manual
                        && !string.IsNullOrWhiteSpace(issue.SourceReference))
                    .Select(issue => GetSourceKey(issue.SourceType, issue.SourceReference)),
                StringComparer.Ordinal);
            var rows = new List<IssueExcelImportRow>();

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("The Excel import file was not found.", filePath);
            }

            try
            {
                using (var file = File.OpenRead(filePath))
                using (var archive = new ZipArchive(file, ZipArchiveMode.Read, false))
                {
                    var workbookDocument = ReadXmlDocument(
                        GetRequiredEntry(archive, "xl/workbook.xml"));
                    var relationshipsDocument = ReadXmlDocument(
                        GetRequiredEntry(archive, "xl/_rels/workbook.xml.rels"));
                    var worksheetPath = FindWorksheetPath(
                        workbookDocument,
                        relationshipsDocument);
                    var worksheetDocument = ReadXmlDocument(
                        GetRequiredEntry(archive, worksheetPath));
                    var sharedStrings = ReadSharedStrings(
                        archive,
                        relationshipsDocument);

                    var headerColumns = ValidateHeaders(
                        worksheetDocument,
                        sharedStrings);
                    ReadWorksheetRows(
                        worksheetDocument,
                        sharedStrings,
                        headerColumns,
                        knownSources,
                        rows,
                        customFields);
                }
            }
            catch (XmlException exception)
            {
                throw new InvalidDataException(
                    "The Excel workbook contains invalid XML.",
                    exception);
            }

            return rows;
        }

        private static IDictionary<string, int> ValidateHeaders(
            XmlDocument worksheet,
            IList<string> sharedStrings)
        {
            var rows = worksheet.GetElementsByTagName("row", SpreadsheetNamespace);
            XmlElement headerRow = null;
            foreach (XmlNode row in rows)
            {
                if (GetRowNumber(row) == 1)
                {
                    headerRow = row as XmlElement;
                    break;
                }
            }

            if (headerRow == null)
            {
                throw new InvalidDataException(
                    "The Issues worksheet must contain the standard header row.");
            }

            var headerValues = ReadRowValues(headerRow, sharedStrings);
            var recognizedHeaders = new HashSet<string>(
                Headers.Concat(new[]
                {
                    "ISSUE ID",
                    "Image",
                    "Due date",
                    "Source",
                    "Root cause",
                    "Type",
                    "Subtype",
                    "Start date"
                }),
                StringComparer.OrdinalIgnoreCase);
            var headerColumns = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var header in headerValues)
            {
                var actualHeader = (header.Value ?? string.Empty).Trim();
                if (actualHeader.Length == 0)
                {
                    continue;
                }

                if (!recognizedHeaders.Contains(actualHeader)
                    && !actualHeader.StartsWith("CF:", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "The Issues worksheet contains an unsupported column: "
                            + actualHeader);
                }

                var canonicalHeader = GetCanonicalHeader(actualHeader);
                if (headerColumns.ContainsKey(canonicalHeader))
                {
                    throw new InvalidDataException(
                        "The Issues worksheet contains a duplicate column: "
                            + actualHeader);
                }

                headerColumns.Add(canonicalHeader, header.Key);
            }

            for (var column = 0; column < 7; column++)
            {
                if (!headerColumns.ContainsKey(Headers[column]))
                {
                    throw new InvalidDataException(
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "The Issues worksheet must include the '{0}' column.",
                            Headers[column]));
                }
            }

            return headerColumns;
        }

        private static string GetCanonicalHeader(string header)
        {
            if (string.Equals(header, "Due date", StringComparison.OrdinalIgnoreCase))
            {
                return "DueDate";
            }

            if (string.Equals(header, "Source", StringComparison.OrdinalIgnoreCase))
            {
                return "SourceType";
            }

            if (string.Equals(header, "Root cause", StringComparison.OrdinalIgnoreCase))
            {
                return "RootCause";
            }

            if (string.Equals(header, "Type", StringComparison.OrdinalIgnoreCase))
            {
                return "IssueType";
            }

            if (string.Equals(header, "Subtype", StringComparison.OrdinalIgnoreCase))
            {
                return "IssueSubtype";
            }

            if (string.Equals(header, "Start date", StringComparison.OrdinalIgnoreCase))
            {
                return "StartDate";
            }

            return header;
        }

        private static void ReadWorksheetRows(
            XmlDocument worksheet,
            IList<string> sharedStrings,
            IDictionary<string, int> headerColumns,
            ISet<string> knownSources,
            IList<IssueExcelImportRow> rows,
            IList<CustomFieldDefinition> customFields = null)
        {
            var customFieldsByHeader = new Dictionary<string, CustomFieldDefinition>(
                StringComparer.OrdinalIgnoreCase);
            if (customFields != null)
            {
                foreach (var cf in customFields.Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name)))
                {
                    customFieldsByHeader["CF: " + cf.Name.Trim()] = cf;
                    customFieldsByHeader["CF:" + cf.Name.Trim()] = cf;
                }
            }

            var rowNodes = worksheet.GetElementsByTagName("row", SpreadsheetNamespace);
            foreach (XmlNode rowNode in rowNodes)
            {
                var rowNumber = GetRowNumber(rowNode);
                if (rowNumber < 2)
                {
                    continue;
                }

                var rowValues = ReadRowValues(rowNode as XmlElement, sharedStrings);
                var values = new string[Headers.Length];
                for (var column = 0; column < values.Length; column++)
                {
                    int columnNumber;
                    string value;
                    values[column] = headerColumns.TryGetValue(
                            Headers[column],
                            out columnNumber)
                        && rowValues.TryGetValue(columnNumber, out value)
                        ? (value ?? string.Empty).Trim()
                        : string.Empty;
                }

                if (values.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }

                var row = CreatePreviewRow(rowNumber, values, knownSources);
                if (row.Issue != null && customFieldsByHeader.Count > 0)
                {
                    var cfValues = new Dictionary<Guid, string>();
                    foreach (var headerPair in headerColumns)
                    {
                        if (!headerPair.Key.StartsWith("CF:", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        CustomFieldDefinition def;
                        string rawCfVal;
                        if (customFieldsByHeader.TryGetValue(headerPair.Key.Trim(), out def)
                            && rowValues.TryGetValue(headerPair.Value, out rawCfVal)
                            && !string.IsNullOrWhiteSpace(rawCfVal))
                        {
                            cfValues[def.Id] = rawCfVal.Trim();
                        }
                    }

                    if (cfValues.Count > 0)
                    {
                        row.Issue.SetCustomFieldValues(cfValues);
                    }
                }

                rows.Add(row);
            }
        }

        private static Dictionary<int, string> ReadRowValues(
            XmlElement row,
            IList<string> sharedStrings)
        {
            var values = new Dictionary<int, string>();
            var nextColumn = 1;
            foreach (XmlNode child in row.ChildNodes)
            {
                var cell = child as XmlElement;
                if (cell == null || cell.LocalName != "c")
                {
                    continue;
                }

                var reference = cell.GetAttribute("r");
                var column = string.IsNullOrWhiteSpace(reference)
                    ? nextColumn
                    : GetColumnNumber(reference);
                values[column] = ReadCellValue(cell, sharedStrings);
                nextColumn = column + 1;
            }

            return values;
        }

        private static string ReadCellValue(
            XmlElement cell,
            IList<string> sharedStrings)
        {
            var formula = cell.GetElementsByTagName("f", SpreadsheetNamespace);
            if (formula.Count > 0)
            {
                throw new InvalidDataException(
                    "Formulas are not supported in the Issues import worksheet.");
            }

            var cellType = cell.GetAttribute("t");
            if (string.Equals(cellType, "inlineStr", StringComparison.Ordinal))
            {
                return GetDescendantText(cell, "t");
            }

            var valueNodes = cell.GetElementsByTagName("v", SpreadsheetNamespace);
            if (valueNodes.Count == 0)
            {
                return string.Empty;
            }

            var rawValue = valueNodes[0].InnerText;
            if (!string.Equals(cellType, "s", StringComparison.Ordinal))
            {
                return rawValue;
            }

            int sharedStringIndex;
            if (!int.TryParse(
                rawValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out sharedStringIndex)
                || sharedStrings == null
                || sharedStringIndex < 0
                || sharedStringIndex >= sharedStrings.Count)
            {
                throw new InvalidDataException(
                    "The workbook contains an invalid shared-string reference.");
            }

            return sharedStrings[sharedStringIndex];
        }

        private static IList<string> ReadSharedStrings(
            ZipArchive archive,
            XmlDocument relationshipsDocument)
        {
            var relationship = FindRelationship(
                relationshipsDocument,
                "/sharedStrings");
            if (relationship == null)
            {
                return null;
            }

            var path = ResolvePackagePath("xl/workbook.xml", relationship.GetAttribute("Target"));
            var document = ReadXmlDocument(GetRequiredEntry(archive, path));
            var strings = new List<string>();
            var items = document.GetElementsByTagName("si", SpreadsheetNamespace);
            foreach (XmlNode item in items)
            {
                strings.Add(GetDescendantText(item, "t"));
            }

            return strings;
        }

        private static string FindWorksheetPath(
            XmlDocument workbookDocument,
            XmlDocument relationshipsDocument)
        {
            var sheets = workbookDocument.GetElementsByTagName("sheet", SpreadsheetNamespace);
            XmlElement issueSheet = null;
            foreach (XmlNode sheet in sheets)
            {
                if (string.Equals(
                    sheet.Attributes["name"] == null
                        ? string.Empty
                        : sheet.Attributes["name"].Value,
                    "Issues",
                    StringComparison.OrdinalIgnoreCase))
                {
                    issueSheet = sheet as XmlElement;
                    break;
                }
            }

            if (issueSheet == null)
            {
                throw new InvalidDataException(
                    "The workbook must contain a worksheet named 'Issues'.");
            }

            var relationshipId = issueSheet.GetAttribute("id", OfficeRelationshipNamespace);
            var relationship = FindRelationshipById(
                relationshipsDocument,
                relationshipId);
            if (relationship == null)
            {
                throw new InvalidDataException(
                    "The workbook Issues worksheet relationship is missing.");
            }

            return ResolvePackagePath(
                "xl/workbook.xml",
                relationship.GetAttribute("Target"));
        }

        private static XmlElement FindRelationship(
            XmlDocument relationshipsDocument,
            string relationshipTypeSuffix)
        {
            var relationships = relationshipsDocument.GetElementsByTagName(
                "Relationship",
                PackageRelationshipNamespace);
            foreach (XmlNode relationship in relationships)
            {
                var element = relationship as XmlElement;
                if (element != null
                    && element.GetAttribute("Type").EndsWith(
                        relationshipTypeSuffix,
                        StringComparison.Ordinal))
                {
                    return element;
                }
            }

            return null;
        }

        private static XmlElement FindRelationshipById(
            XmlDocument relationshipsDocument,
            string relationshipId)
        {
            var relationships = relationshipsDocument.GetElementsByTagName(
                "Relationship",
                PackageRelationshipNamespace);
            foreach (XmlNode relationship in relationships)
            {
                var element = relationship as XmlElement;
                if (element != null
                    && string.Equals(
                        element.GetAttribute("Id"),
                        relationshipId,
                        StringComparison.Ordinal))
                {
                    return element;
                }
            }

            return null;
        }

        private static string ResolvePackagePath(string sourcePart, string target)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new InvalidDataException(
                    "The workbook contains an empty package relationship target.");
            }

            var segments = new List<string>();
            if (!target.StartsWith("/", StringComparison.Ordinal))
            {
                var sourceDirectory = sourcePart.Substring(
                    0,
                    sourcePart.LastIndexOf('/') + 1);
                foreach (var segment in sourceDirectory.Split('/'))
                {
                    if (segment.Length > 0)
                    {
                        segments.Add(segment);
                    }
                }
            }

            foreach (var segment in target.TrimStart('/').Split('/'))
            {
                if (segment.Length == 0 || segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    if (segments.Count == 0)
                    {
                        throw new InvalidDataException(
                            "The workbook contains an invalid package path.");
                    }

                    segments.RemoveAt(segments.Count - 1);
                }
                else
                {
                    segments.Add(segment);
                }
            }

            return string.Join("/", segments);
        }

        private static int GetRowNumber(XmlNode row)
        {
            int rowNumber;
            return int.TryParse(
                row.Attributes == null || row.Attributes["r"] == null
                    ? string.Empty
                    : row.Attributes["r"].Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out rowNumber)
                ? rowNumber
                : 0;
        }

        private static int GetColumnNumber(string cellReference)
        {
            var columnNumber = 0;
            foreach (var character in cellReference)
            {
                if (character < 'A' || character > 'Z')
                {
                    if (character >= 'a' && character <= 'z')
                    {
                        columnNumber = checked(columnNumber * 26 + character - 'a' + 1);
                        continue;
                    }

                    break;
                }

                columnNumber = checked(columnNumber * 26 + character - 'A' + 1);
            }

            if (columnNumber < 1)
            {
                throw new InvalidDataException(
                    "The worksheet contains an invalid cell reference.");
            }

            return columnNumber;
        }

        private static string GetDescendantText(XmlNode node, string localName)
        {
            var values = node.SelectNodes(
                ".//*[local-name()='" + localName
                    + "' and namespace-uri()='" + SpreadsheetNamespace + "']");
            var text = new System.Text.StringBuilder();
            foreach (XmlNode value in values)
            {
                text.Append(value.InnerText);
            }

            return text.ToString();
        }

        private static XmlDocument ReadXmlDocument(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            }))
            {
                var document = new XmlDocument
                {
                    XmlResolver = null
                };
                document.Load(reader);
                return document;
            }
        }

        private static ZipArchiveEntry GetRequiredEntry(
            ZipArchive archive,
            string path)
        {
            var entry = archive.GetEntry(path);
            if (entry == null)
            {
                throw new InvalidDataException(
                    "The workbook is missing required part '" + path + "'.");
            }

            return entry;
        }

        private static void WritePackageXml(
            ZipArchive archive,
            string path,
            Action<XmlWriter> writeXml)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(false),
                CloseOutput = false,
                Indent = false
            }))
            {
                writer.WriteStartDocument();
                writeXml(writer);
                writer.WriteEndDocument();
            }
        }

        private static void WritePackageBytes(
            ZipArchive archive,
            string path,
            byte[] data)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            {
                stream.Write(data, 0, data.Length);
            }
        }

        private static IList<ExcelExportImage> CreateExportImages(
            IList<Issue> issues,
            IDictionary<Guid, byte[]> imagesByIssueId)
        {
            const double emusPerPixel = 9525;
            // Matches the Image column width (20 characters) and the 60pt data row height.
            const double imageColumnWidthPixels = 140;
            const double imageRowHeightPixels = 80;
            const double cellPaddingPixels = 4;
            var images = new List<ExcelExportImage>();
            for (var index = 0; index < issues.Count; index++)
            {
                var issue = issues[index];
                if (issue == null)
                {
                    throw new ArgumentException(
                        "The issue collection contains an empty entry.",
                        nameof(issues));
                }

                byte[] data;
                if (!imagesByIssueId.TryGetValue(issue.Id, out data))
                {
                    continue;
                }

                if (data == null || data.Length == 0)
                {
                    throw new InvalidDataException(
                        "The Excel thumbnail for " + issue.DisplayId + " is empty.");
                }

                try
                {
                    using (var stream = new MemoryStream(data, false))
                    using (var image = Image.FromStream(stream, true, true))
                    {
                        if (image.Width <= 0 || image.Height <= 0)
                        {
                            throw new InvalidDataException(
                                "The Excel thumbnail for "
                                    + issue.DisplayId
                                    + " has invalid dimensions.");
                        }

                        var scale = Math.Min(
                            1.0,
                            Math.Min(
                                (imageColumnWidthPixels - (cellPaddingPixels * 2)) / image.Width,
                                (imageRowHeightPixels - (cellPaddingPixels * 2)) / image.Height));
                        var widthEmu = Math.Max(
                            1L,
                            (long)Math.Round(image.Width * scale * emusPerPixel));
                        var heightEmu = Math.Max(
                            1L,
                            (long)Math.Round(image.Height * scale * emusPerPixel));
                        images.Add(new ExcelExportImage(
                            index + 2,
                            issue.DisplayId,
                            data,
                            widthEmu,
                            heightEmu,
                            Math.Max(
                                0,
                                (int)Math.Round(
                                    ((imageColumnWidthPixels * emusPerPixel) - widthEmu) / 2.0)),
                            Math.Max(
                                0,
                                (int)Math.Round(
                                    ((imageRowHeightPixels * emusPerPixel) - heightEmu) / 2.0))));
                    }
                }
                catch (Exception exception) when (
                    exception is ArgumentException
                    || exception is ExternalException
                    || exception is OutOfMemoryException)
                {
                    throw new InvalidDataException(
                        "The Excel thumbnail for " + issue.DisplayId + " is invalid.",
                        exception);
                }
            }

            return images;
        }

        private static void WriteContentTypes(
            XmlWriter writer,
            bool includeImages,
            ExcelImageExportMode imageMode)
        {
            writer.WriteStartElement(
                "Types",
                "http://schemas.openxmlformats.org/package/2006/content-types");
            writer.WriteStartElement("Default");
            writer.WriteAttributeString("Extension", "rels");
            writer.WriteAttributeString(
                "ContentType",
                "application/vnd.openxmlformats-package.relationships+xml");
            writer.WriteEndElement();
            writer.WriteStartElement("Default");
            writer.WriteAttributeString("Extension", "xml");
            writer.WriteAttributeString("ContentType", "application/xml");
            writer.WriteEndElement();
            writer.WriteStartElement("Override");
            writer.WriteAttributeString("PartName", "/xl/workbook.xml");
            writer.WriteAttributeString(
                "ContentType",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
            writer.WriteEndElement();
            writer.WriteStartElement("Override");
            writer.WriteAttributeString("PartName", "/xl/worksheets/sheet1.xml");
            writer.WriteAttributeString(
                "ContentType",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
            writer.WriteEndElement();
            if (includeImages)
            {
                writer.WriteStartElement("Default");
                writer.WriteAttributeString("Extension", "png");
                writer.WriteAttributeString("ContentType", "image/png");
                writer.WriteEndElement();
                if (imageMode == ExcelImageExportMode.PlaceInCell)
                {
                    WriteContentTypeOverride(
                        writer,
                        "/xl/metadata.xml",
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml");
                    WriteContentTypeOverride(
                        writer,
                        "/xl/richData/richValueRel.xml",
                        "application/vnd.ms-excel.richvaluerel+xml");
                    WriteContentTypeOverride(
                        writer,
                        "/xl/richData/rdrichvalue.xml",
                        "application/vnd.ms-excel.rdrichvalue+xml");
                    WriteContentTypeOverride(
                        writer,
                        "/xl/richData/rdrichvaluestructure.xml",
                        "application/vnd.ms-excel.rdrichvaluestructure+xml");
                    WriteContentTypeOverride(
                        writer,
                        "/xl/richData/rdRichValueTypes.xml",
                        "application/vnd.ms-excel.rdrichvaluetypes+xml");
                }
                else
                {
                    WriteContentTypeOverride(
                        writer,
                        "/xl/drawings/drawing1.xml",
                        "application/vnd.openxmlformats-officedocument.drawing+xml");
                }
            }

            writer.WriteEndElement();
        }

        private static void WriteContentTypeOverride(
            XmlWriter writer,
            string partName,
            string contentType)
        {
            writer.WriteStartElement("Override");
            writer.WriteAttributeString("PartName", partName);
            writer.WriteAttributeString("ContentType", contentType);
            writer.WriteEndElement();
        }

        private static void WriteRootRelationships(XmlWriter writer)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString(
                "Type",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument");
            writer.WriteAttributeString("Target", "xl/workbook.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteWorkbook(XmlWriter writer)
        {
            writer.WriteStartElement("workbook", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);
            writer.WriteStartElement("bookViews");
            writer.WriteStartElement("workbookView");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteStartElement("sheets");
            writer.WriteStartElement("sheet");
            writer.WriteAttributeString("name", "Issues");
            writer.WriteAttributeString("sheetId", "1");
            writer.WriteAttributeString("r", "id", OfficeRelationshipNamespace, "rId1");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteWorkbookRelationships(
            XmlWriter writer,
            bool includeRichImages)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString(
                "Type",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet");
            writer.WriteAttributeString("Target", "worksheets/sheet1.xml");
            writer.WriteEndElement();
            if (includeRichImages)
            {
                WriteWorkbookRelationship(
                    writer,
                    "rId2",
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata",
                    "metadata.xml");
                WriteWorkbookRelationship(
                    writer,
                    "rId3",
                    "http://schemas.microsoft.com/office/2022/10/relationships/richValueRel",
                    "richData/richValueRel.xml");
                WriteWorkbookRelationship(
                    writer,
                    "rId4",
                    "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue",
                    "richData/rdrichvalue.xml");
                WriteWorkbookRelationship(
                    writer,
                    "rId5",
                    "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure",
                    "richData/rdrichvaluestructure.xml");
                WriteWorkbookRelationship(
                    writer,
                    "rId6",
                    "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueTypes",
                    "richData/rdRichValueTypes.xml");
            }

            writer.WriteEndElement();
        }

        private static void WriteWorkbookRelationship(
            XmlWriter writer,
            string id,
            string type,
            string target)
        {
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", id);
            writer.WriteAttributeString("Type", type);
            writer.WriteAttributeString("Target", target);
            writer.WriteEndElement();
        }

        private static void WriteWorksheetRelationships(XmlWriter writer)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString(
                "Type",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing");
            writer.WriteAttributeString("Target", "../drawings/drawing1.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteDrawing(
            XmlWriter writer,
            IList<ExcelExportImage> images)
        {
            writer.WriteStartElement(
                "xdr",
                "wsDr",
                SpreadsheetDrawingNamespace);
            writer.WriteAttributeString("xmlns", "a", null, DrawingNamespace);
            writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);
            for (var index = 0; index < images.Count; index++)
            {
                var image = images[index];
                writer.WriteStartElement("xdr", "twoCellAnchor", SpreadsheetDrawingNamespace);
                writer.WriteAttributeString("editAs", "twoCell");
                writer.WriteStartElement("xdr", "from", SpreadsheetDrawingNamespace);
                WriteDrawingMarker(writer, "col", 1);
                WriteDrawingMarker(writer, "colOff", image.OffsetXEmu);
                WriteDrawingMarker(writer, "row", image.RowNumber - 1);
                WriteDrawingMarker(writer, "rowOff", image.OffsetYEmu);
                writer.WriteEndElement();
                writer.WriteStartElement("xdr", "to", SpreadsheetDrawingNamespace);
                WriteDrawingMarker(writer, "col", 1);
                WriteDrawingMarker(
                    writer,
                    "colOff",
                    image.OffsetXEmu + checked((int)image.WidthEmu));
                WriteDrawingMarker(writer, "row", image.RowNumber - 1);
                WriteDrawingMarker(
                    writer,
                    "rowOff",
                    image.OffsetYEmu + checked((int)image.HeightEmu));
                writer.WriteEndElement();

                writer.WriteStartElement("xdr", "pic", SpreadsheetDrawingNamespace);
                writer.WriteStartElement("xdr", "nvPicPr", SpreadsheetDrawingNamespace);
                writer.WriteStartElement("xdr", "cNvPr", SpreadsheetDrawingNamespace);
                writer.WriteAttributeString(
                    "id",
                    (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "name",
                    "Issue image " + (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("descr", image.IssueDisplayId);
                writer.WriteEndElement();
                writer.WriteStartElement("xdr", "cNvPicPr", SpreadsheetDrawingNamespace);
                writer.WriteStartElement("a", "picLocks", DrawingNamespace);
                writer.WriteAttributeString("noChangeAspect", "1");
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();

                writer.WriteStartElement("xdr", "blipFill", SpreadsheetDrawingNamespace);
                writer.WriteStartElement("a", "blip", DrawingNamespace);
                writer.WriteAttributeString(
                    "r",
                    "embed",
                    OfficeRelationshipNamespace,
                    "rId" + (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteStartElement("a", "stretch", DrawingNamespace);
                writer.WriteStartElement("a", "fillRect", DrawingNamespace);
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();

                writer.WriteStartElement("xdr", "spPr", SpreadsheetDrawingNamespace);
                writer.WriteStartElement("a", "xfrm", DrawingNamespace);
                writer.WriteStartElement("a", "off", DrawingNamespace);
                writer.WriteAttributeString("x", "0");
                writer.WriteAttributeString("y", "0");
                writer.WriteEndElement();
                writer.WriteStartElement("a", "ext", DrawingNamespace);
                writer.WriteAttributeString(
                    "cx",
                    image.WidthEmu.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "cy",
                    image.HeightEmu.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteStartElement("a", "prstGeom", DrawingNamespace);
                writer.WriteAttributeString("prst", "rect");
                writer.WriteStartElement("a", "avLst", DrawingNamespace);
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteStartElement("xdr", "clientData", SpreadsheetDrawingNamespace);
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteDrawingMarker(
            XmlWriter writer,
            string name,
            int value)
        {
            writer.WriteElementString(
                "xdr",
                name,
                SpreadsheetDrawingNamespace,
                value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteDrawingRelationships(
            XmlWriter writer,
            IList<ExcelExportImage> images)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            for (var index = 0; index < images.Count; index++)
            {
                writer.WriteStartElement("Relationship");
                writer.WriteAttributeString(
                    "Id",
                    "rId" + (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "Type",
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image");
                writer.WriteAttributeString(
                    "Target",
                    "../media/image"
                        + (index + 1).ToString(CultureInfo.InvariantCulture)
                        + ".png");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteMetadata(XmlWriter writer, int imageCount)
        {
            writer.WriteStartElement("metadata", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", "xlrd", null, RichDataNamespace);
            writer.WriteStartElement("metadataTypes");
            writer.WriteAttributeString(
                "count",
                "1");
            writer.WriteStartElement("metadataType");
            writer.WriteAttributeString("name", "XLRICHVALUE");
            writer.WriteAttributeString("minSupportedVersion", "120000");
            writer.WriteAttributeString("copy", "1");
            writer.WriteAttributeString("pasteAll", "1");
            writer.WriteAttributeString("pasteValues", "1");
            writer.WriteAttributeString("merge", "1");
            writer.WriteAttributeString("splitFirst", "1");
            writer.WriteAttributeString("rowColShift", "1");
            writer.WriteAttributeString("clearFormats", "1");
            writer.WriteAttributeString("clearComments", "1");
            writer.WriteAttributeString("assign", "1");
            writer.WriteAttributeString("coerce", "1");
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteStartElement("futureMetadata");
            writer.WriteAttributeString("name", "XLRICHVALUE");
            writer.WriteAttributeString(
                "count",
                imageCount.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("bk");
                writer.WriteStartElement("extLst");
                writer.WriteStartElement("ext");
                writer.WriteAttributeString("uri", RichValueExtensionUri);
                writer.WriteStartElement("xlrd", "rvb", RichDataNamespace);
                writer.WriteAttributeString(
                    "i",
                    index.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();

            writer.WriteStartElement("valueMetadata");
            writer.WriteAttributeString(
                "count",
                imageCount.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("bk");
                writer.WriteStartElement("rc");
                writer.WriteAttributeString("t", "1");
                writer.WriteAttributeString(
                    "v",
                    index.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteRichValueData(XmlWriter writer, int imageCount)
        {
            writer.WriteStartElement("rvData", RichDataNamespace);
            writer.WriteAttributeString(
                "count",
                imageCount.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("rv", RichDataNamespace);
                writer.WriteAttributeString("s", "0");
                writer.WriteStartElement("v", RichDataNamespace);
                writer.WriteString(index.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteStartElement("v", RichDataNamespace);
                writer.WriteString("5");
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteRichValueStructure(XmlWriter writer)
        {
            writer.WriteStartElement("rvStructures", RichDataNamespace);
            writer.WriteAttributeString("count", "1");
            writer.WriteStartElement("s", RichDataNamespace);
            writer.WriteAttributeString("t", "_localImage");
            writer.WriteStartElement("k", RichDataNamespace);
            writer.WriteAttributeString("n", "_rvRel:LocalImageIdentifier");
            writer.WriteAttributeString("t", "i");
            writer.WriteEndElement();
            writer.WriteStartElement("k", RichDataNamespace);
            writer.WriteAttributeString("n", "CalcOrigin");
            writer.WriteAttributeString("t", "i");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteRichValueRelationships(
            XmlWriter writer,
            int imageCount)
        {
            writer.WriteStartElement("richValueRels", RichValueRelNamespace);
            writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("rel", RichValueRelNamespace);
                writer.WriteAttributeString(
                    "r",
                    "id",
                    OfficeRelationshipNamespace,
                    "rId" + (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteRichValueRelationshipParts(
            XmlWriter writer,
            int imageCount)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("Relationship");
                writer.WriteAttributeString(
                    "Id",
                    "rId" + (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "Type",
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image");
                writer.WriteAttributeString(
                    "Target",
                    "../media/image"
                        + (index + 1).ToString(CultureInfo.InvariantCulture)
                        + ".png");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteRichValueTypes(XmlWriter writer)
        {
            writer.WriteStartElement("rvTypesInfo", RichDataTypesNamespace);
            writer.WriteStartElement("global", RichDataTypesNamespace);
            writer.WriteStartElement("keyFlags", RichDataTypesNamespace);
            WriteRichValueTypeKey(writer, "_Self", true, true);
            WriteRichValueTypeKey(writer, "_DisplayString", false, true);
            WriteRichValueTypeKey(writer, "_Flags", false, true);
            WriteRichValueTypeKey(writer, "_Format", false, true);
            WriteRichValueTypeKey(writer, "_SubLabel", false, true);
            WriteRichValueTypeKey(writer, "_Attribution", false, true);
            WriteRichValueTypeKey(writer, "_Icon", false, true);
            WriteRichValueTypeKey(writer, "_Display", false, true);
            WriteRichValueTypeKey(writer, "_CanonicalPropertyNames", false, true);
            WriteRichValueTypeKey(writer, "_ClassificationId", false, true);
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteRichValueTypeKey(
            XmlWriter writer,
            string name,
            bool excludeFromFile,
            bool excludeFromCalcComparison)
        {
            writer.WriteStartElement("key", RichDataTypesNamespace);
            writer.WriteAttributeString("name", name);
            if (excludeFromFile)
            {
                writer.WriteStartElement("flag", RichDataTypesNamespace);
                writer.WriteAttributeString("name", "ExcludeFromFile");
                writer.WriteAttributeString("value", "1");
                writer.WriteEndElement();
            }

            if (excludeFromCalcComparison)
            {
                writer.WriteStartElement("flag", RichDataTypesNamespace);
                writer.WriteAttributeString("name", "ExcludeFromCalcComparison");
                writer.WriteAttributeString("value", "1");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteWorksheet(
            XmlWriter writer,
            IList<Issue> issues,
            IList<ExcelExportImage> images,
            ExcelImageExportMode imageMode,
            IList<CustomFieldDefinition> customFields = null)
        {
            var exportCustomFields = customFields == null
                ? new List<CustomFieldDefinition>()
                : customFields.Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name)).ToList();
            var allHeaders = ExportHeaders
                .Concat(exportCustomFields.Select(f => "CF: " + f.Name.Trim()))
                .ToArray();

            var includeDrawing = images.Count > 0
                && imageMode == ExcelImageExportMode.FloatingInCell;
            var includeRichImages = images.Count > 0
                && imageMode == ExcelImageExportMode.PlaceInCell;
            var richMetadataByRow = new Dictionary<int, int>();
            if (includeRichImages)
            {
                for (var index = 0; index < images.Count; index++)
                {
                    richMetadataByRow[images[index].RowNumber] = index + 1;
                }
            }

            var lastRow = issues.Count + 1;
            var lastColumnReference = GetCellReference(allHeaders.Length, 1);
            var lastColumn = lastColumnReference.Substring(
                0,
                lastColumnReference.Length - 1);
            writer.WriteStartElement("worksheet", SpreadsheetNamespace);
            if (includeDrawing)
            {
                writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);
            }

            writer.WriteStartElement("dimension");
            writer.WriteAttributeString(
                "ref",
                "A1:" + lastColumn + lastRow.ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
            writer.WriteStartElement("sheetViews");
            writer.WriteStartElement("sheetView");
            writer.WriteAttributeString("workbookViewId", "0");
            writer.WriteStartElement("pane");
            writer.WriteAttributeString("ySplit", "1");
            writer.WriteAttributeString("topLeftCell", "A2");
            writer.WriteAttributeString("activePane", "bottomLeft");
            writer.WriteAttributeString("state", "frozen");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteStartElement("cols");
            WriteColumnWidth(writer, 1, 1, 14);
            WriteColumnWidth(writer, 2, 2, 20);
            WriteColumnWidth(writer, 3, 3, 32);
            WriteColumnWidth(writer, 4, 4, 20);
            WriteColumnWidth(writer, 5, 5, 20);
            WriteColumnWidth(writer, 6, 8, 16);
            WriteColumnWidth(writer, 9, 10, 18);
            WriteColumnWidth(writer, 11, 11, 40);
            WriteColumnWidth(writer, 12, 12, 36);
            WriteColumnWidth(writer, 13, 13, 24);
            WriteColumnWidth(writer, 14, 14, 16);
            WriteColumnWidth(writer, 15, 15, 20);
            WriteColumnWidth(writer, 16, 17, 14);
            WriteColumnWidth(writer, 18, 18, 28);
            if (exportCustomFields.Count > 0)
            {
                WriteColumnWidth(
                    writer,
                    ExportHeaders.Length + 1,
                    allHeaders.Length,
                    20);
            }

            writer.WriteEndElement();
            writer.WriteStartElement("sheetData");
            WriteRow(writer, 1, allHeaders);
            for (var index = 0; index < issues.Count; index++)
            {
                var issue = issues[index];
                if (issue == null)
                {
                    throw new ArgumentException(
                        "The issue collection contains an empty entry.",
                        nameof(issues));
                }

                var rowCells = new List<string>(allHeaders.Length)
                {
                    issue.DisplayId,
                    string.Empty,
                    issue.Title,
                    issue.Level,
                    issue.Location,
                    IssueStatusDisplay.GetDisplayName(issue.Status),
                    issue.Priority.ToString(),
                    issue.Assignee,
                    issue.DueDate.HasValue
                        ? issue.DueDate.Value.ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                        : string.Empty,
                    issue.SourceType.ToString(),
                    issue.Description,
                    issue.SourceReference,
                    issue.RootCause,
                    issue.IssueType,
                    issue.IssueSubtype,
                    issue.StartDate.HasValue
                        ? issue.StartDate.Value.ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                        : string.Empty,
                    issue.IsPublished ? "Published" : "Draft",
                    issue.WatchersDisplay
                };
                foreach (var cf in exportCustomFields)
                {
                    rowCells.Add(issue.GetCustomFieldValue(cf.Id));
                }

                WriteRow(
                    writer,
                    index + 2,
                    rowCells.ToArray(),
                    60,
                    GetImageMetadataIndex(richMetadataByRow, index + 2));
            }

            writer.WriteEndElement();
            writer.WriteStartElement("autoFilter");
            writer.WriteAttributeString(
                "ref",
                "A1:" + lastColumn + lastRow.ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
            if (includeDrawing)
            {
                writer.WriteStartElement("drawing", SpreadsheetNamespace);
                writer.WriteAttributeString(
                    "r",
                    "id",
                    OfficeRelationshipNamespace,
                    "rId1");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static void WriteColumnWidth(
            XmlWriter writer,
            int firstColumn,
            int lastColumn,
            int width)
        {
            writer.WriteStartElement("col");
            writer.WriteAttributeString(
                "min",
                firstColumn.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString(
                "max",
                lastColumn.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString(
                "width",
                width.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("customWidth", "1");
            writer.WriteEndElement();
        }

        private static int? GetImageMetadataIndex(
            IDictionary<int, int> metadataByRow,
            int rowNumber)
        {
            int metadataIndex;
            return metadataByRow.TryGetValue(rowNumber, out metadataIndex)
                ? (int?)metadataIndex
                : null;
        }

        private static void WriteRow(
            XmlWriter writer,
            int rowNumber,
            IList<string> values,
            double? height = null,
            int? richImageMetadataIndex = null)
        {
            writer.WriteStartElement("row");
            writer.WriteAttributeString(
                "r",
                rowNumber.ToString(CultureInfo.InvariantCulture));
            if (height.HasValue)
            {
                writer.WriteAttributeString(
                    "ht",
                    height.Value.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("customHeight", "1");
            }

            for (var column = 0; column < values.Count; column++)
            {
                if (column == 1 && richImageMetadataIndex.HasValue)
                {
                    writer.WriteStartElement("c");
                    writer.WriteAttributeString(
                        "r",
                        GetCellReference(column + 1, rowNumber));
                    writer.WriteAttributeString("t", "e");
                    writer.WriteAttributeString(
                        "vm",
                        richImageMetadataIndex.Value.ToString(
                            CultureInfo.InvariantCulture));
                    writer.WriteStartElement("v");
                    writer.WriteString("#VALUE!");
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    continue;
                }

                writer.WriteStartElement("c");
                writer.WriteAttributeString(
                    "r",
                    GetCellReference(column + 1, rowNumber));
                writer.WriteAttributeString("t", "inlineStr");
                writer.WriteStartElement("is");
                writer.WriteStartElement("t");
                writer.WriteAttributeString("xml", "space", XmlNamespace, "preserve");
                writer.WriteString(values[column] ?? string.Empty);
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static string GetCellReference(int columnNumber, int rowNumber)
        {
            var column = columnNumber;
            var letters = string.Empty;
            while (column > 0)
            {
                column--;
                letters = (char)('A' + column % 26) + letters;
                column /= 26;
            }

            return letters + rowNumber.ToString(CultureInfo.InvariantCulture);
        }

        private static IssueExcelImportRow CreatePreviewRow(
            int rowNumber,
            string[] values,
            ISet<string> knownSources)
        {
            var title = values[0];
            var description = values[1];
            var statusText = values[2];
            var priorityText = values[3];
            var assignee = values[4];
            var sourceTypeText = values[5];
            var sourceReference = values[6];
            var dueDateText = values[7];
            var level = values[8];
            var location = values[9];
            var rootCause = values[10];
            var issueType = values[11];
            var issueSubtype = values[12];
            var startDateText = values[13];
            var visibilityText = values[14];
            var watchersText = values[15];
            var errors = new List<string>();
            var status = IssueStatus.Open;
            var priority = IssuePriority.Normal;
            var sourceType = IssueSourceType.Manual;
            DateTime? dueDate = null;
            DateTime? startDate = null;
            var isPublished = !string.Equals(visibilityText, "Draft", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(visibilityText, "Unpublished", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(visibilityText, "false", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(visibilityText, "0", StringComparison.OrdinalIgnoreCase);

            if (title.Length == 0)
            {
                errors.Add("Title is required.");
            }

            if (statusText.Length > 0
                && !TryParseStatus(statusText, out status))
            {
                errors.Add("Status must be Open, In Progress, Resolved, or Closed.");
            }

            if (priorityText.Length > 0
                && !Enum.TryParse(priorityText, true, out priority))
            {
                errors.Add("Priority must be Low, Normal, High, or Critical.");
            }

            if (sourceTypeText.Length > 0
                && (!Enum.TryParse(sourceTypeText, true, out sourceType)
                    || !Enum.IsDefined(typeof(IssueSourceType), sourceType)))
            {
                errors.Add("SourceType must be Manual, Clash, Bcf, or Viewpoint.");
            }

            if (sourceType == IssueSourceType.Clash
                && sourceReference.Length == 0)
            {
                errors.Add("SourceReference is required for Clash issues.");
            }
            else if (sourceType == IssueSourceType.Bcf
                && sourceReference.Length == 0)
            {
                errors.Add("SourceReference is required for Bcf issues.");
            }
            else if (sourceType == IssueSourceType.Viewpoint
                && sourceReference.Length == 0)
            {
                errors.Add("SourceReference is required for Viewpoint issues.");
            }
            else if (sourceType == IssueSourceType.Manual
                && sourceReference.Length > 0)
            {
                errors.Add("SourceReference must be blank for Manual issues.");
            }

            if (!string.IsNullOrWhiteSpace(dueDateText))
            {
                DateTime parsedDueDate;
                if (TryParseDueDate(dueDateText, out parsedDueDate))
                {
                    dueDate = parsedDueDate;
                }
                else
                {
                    errors.Add("DueDate must be a valid date, preferably yyyy-MM-dd.");
                }
            }

            if (!string.IsNullOrWhiteSpace(startDateText))
            {
                DateTime parsedStartDate;
                if (TryParseDueDate(startDateText, out parsedStartDate))
                {
                    startDate = parsedStartDate;
                }
                else
                {
                    errors.Add("StartDate must be a valid date, preferably yyyy-MM-dd.");
                }
            }

            if (errors.Count > 0)
            {
                return new IssueExcelImportRow(
                    rowNumber,
                    title,
                    statusText,
                    priorityText,
                    assignee,
                    dueDateText,
                    level,
                    location,
                    sourceType.ToString(),
                    "Invalid",
                    string.Join(" ", errors),
                    null,
                    false);
            }

            Issue issue;
            try
            {
                issue = new Issue(
                    title,
                    description,
                    status,
                    priority,
                    assignee,
                    sourceType,
                    sourceReference,
                    null,
                    dueDate,
                    level,
                    location,
                    rootCause,
                    null,
                    null,
                    null,
                    issueType,
                    issueSubtype,
                    startDate,
                    isPublished,
                    Issue.ParseWatchersText(watchersText));
            }
            catch (ArgumentException exception)
            {
                return new IssueExcelImportRow(
                    rowNumber,
                    title,
                    statusText,
                    priorityText,
                    assignee,
                    dueDateText,
                    level,
                    location,
                    sourceType.ToString(),
                    "Invalid",
                    exception.Message,
                    null,
                    false);
            }

            if (sourceType != IssueSourceType.Manual
                && !knownSources.Add(GetSourceKey(sourceType, sourceReference)))
            {
                return new IssueExcelImportRow(
                    rowNumber,
                    title,
                    statusText,
                    priorityText,
                    assignee,
                    dueDate.HasValue
                        ? dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : string.Empty,
                    level,
                    location,
                    sourceType.ToString(),
                    "Duplicate source - skipped",
                    "An issue with this source already exists in the database or import file.",
                    issue,
                    false);
            }

            return new IssueExcelImportRow(
                rowNumber,
                title,
                IssueStatusDisplay.GetDisplayName(status),
                priority.ToString(),
                assignee,
                dueDate.HasValue
                    ? dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : string.Empty,
                level,
                location,
                sourceType.ToString(),
                "Ready to import",
                string.Empty,
                issue,
                true);
        }

        private static bool TryParseStatus(string value, out IssueStatus status)
        {
            var normalized = string.Equals(
                value,
                "In Progress",
                StringComparison.OrdinalIgnoreCase)
                ? "InProgress"
                : value;
            return Enum.TryParse(normalized, true, out status)
                && Enum.IsDefined(typeof(IssueStatus), status);
        }

        private static bool TryParseDueDate(string value, out DateTime dueDate)
        {
            if (DateTime.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out dueDate))
            {
                dueDate = dueDate.Date;
                return true;
            }

            double excelSerial;
            if (double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out excelSerial)
                && excelSerial >= 1
                && excelSerial <= 2958465)
            {
                dueDate = DateTime.FromOADate(excelSerial).Date;
                return true;
            }

            if (DateTime.TryParse(
                value,
                CultureInfo.CurrentCulture,
                DateTimeStyles.None,
                out dueDate))
            {
                dueDate = dueDate.Date;
                return true;
            }

            dueDate = default(DateTime);
            return false;
        }

        private static string GetSourceKey(
            IssueSourceType sourceType,
            string sourceReference)
        {
            return sourceType + "\0" + sourceReference;
        }

        private sealed class ExcelExportImage
        {
            public int RowNumber { get; }
            public string IssueDisplayId { get; }
            public byte[] Data { get; }
            public long WidthEmu { get; }
            public long HeightEmu { get; }
            public int OffsetXEmu { get; }
            public int OffsetYEmu { get; }

            public ExcelExportImage(
                int rowNumber,
                string issueDisplayId,
                byte[] data,
                long widthEmu,
                long heightEmu,
                int offsetXEmu,
                int offsetYEmu)
            {
                RowNumber = rowNumber;
                IssueDisplayId = issueDisplayId;
                Data = data;
                WidthEmu = widthEmu;
                HeightEmu = heightEmu;
                OffsetXEmu = offsetXEmu;
                OffsetYEmu = offsetYEmu;
            }
        }
    }
}
