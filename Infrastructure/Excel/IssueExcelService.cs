using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Excel
{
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
        private const string SpreadsheetNamespace =
            "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string OfficeRelationshipNamespace =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRelationshipNamespace =
            "http://schemas.openxmlformats.org/package/2006/relationships";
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
            "Location"
        };

        public void Export(IEnumerable<Issue> issues, string filePath)
        {
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Export file path is required.", nameof(filePath));
            }

            var issueList = issues.ToList();
            using (var file = new FileStream(
                filePath,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false))
            {
                WritePackageXml(archive, "[Content_Types].xml", WriteContentTypes);
                WritePackageXml(archive, "_rels/.rels", WriteRootRelationships);
                WritePackageXml(archive, "xl/workbook.xml", WriteWorkbook);
                WritePackageXml(archive, "xl/_rels/workbook.xml.rels", WriteWorkbookRelationships);
                WritePackageXml(
                    archive,
                    "xl/worksheets/sheet1.xml",
                    writer => WriteWorksheet(writer, issueList));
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

                    ValidateHeaders(worksheetDocument, sharedStrings);
                    ReadWorksheetRows(
                        worksheetDocument,
                        sharedStrings,
                        knownSources,
                        rows);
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

        private static void ValidateHeaders(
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
            for (var column = 0; column < 7; column++)
            {
                string actualHeader;
                headerValues.TryGetValue(column + 1, out actualHeader);
                actualHeader = (actualHeader ?? string.Empty).Trim();
                if (!string.Equals(
                    actualHeader,
                    Headers[column],
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "The Issues worksheet must use the standard BIM Issue Manager template. Column {0} must be '{1}'.",
                            column + 1,
                            Headers[column]));
                }
            }

            var missingOptionalHeader = false;
            for (var column = 7; column < Headers.Length; column++)
            {
                string actualHeader;
                headerValues.TryGetValue(column + 1, out actualHeader);
                actualHeader = (actualHeader ?? string.Empty).Trim();
                if (actualHeader.Length == 0)
                {
                    missingOptionalHeader = true;
                    continue;
                }

                if (missingOptionalHeader
                    || !string.Equals(
                        actualHeader,
                        Headers[column],
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Optional columns must be DueDate, Level, and Location in that order.");
                }
            }
        }

        private static void ReadWorksheetRows(
            XmlDocument worksheet,
            IList<string> sharedStrings,
            ISet<string> knownSources,
            IList<IssueExcelImportRow> rows)
        {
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
                    string value;
                    values[column] = rowValues.TryGetValue(column + 1, out value)
                        ? (value ?? string.Empty).Trim()
                        : string.Empty;
                }

                if (values.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }

                rows.Add(CreatePreviewRow(rowNumber, values, knownSources));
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

        private static void WriteContentTypes(XmlWriter writer)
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

        private static void WriteWorkbookRelationships(XmlWriter writer)
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString(
                "Type",
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet");
            writer.WriteAttributeString("Target", "worksheets/sheet1.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteWorksheet(
            XmlWriter writer,
            IList<Issue> issues)
        {
            var lastRow = issues.Count + 1;
            var lastColumnReference = GetCellReference(Headers.Length, 1);
            var lastColumn = lastColumnReference.Substring(
                0,
                lastColumnReference.Length - 1);
            writer.WriteStartElement("worksheet", SpreadsheetNamespace);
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
            writer.WriteStartElement("sheetData");
            WriteRow(writer, 1, Headers);
            for (var index = 0; index < issues.Count; index++)
            {
                var issue = issues[index];
                if (issue == null)
                {
                    throw new ArgumentException(
                        "The issue collection contains an empty entry.",
                        nameof(issues));
                }

                WriteRow(
                    writer,
                    index + 2,
                    new[]
                    {
                        issue.Title,
                        issue.Description,
                        IssueStatusDisplay.GetDisplayName(issue.Status),
                        issue.Priority.ToString(),
                        issue.Assignee,
                        issue.SourceType.ToString(),
                        issue.SourceReference,
                        issue.DueDate.HasValue
                            ? issue.DueDate.Value.ToString(
                                "yyyy-MM-dd",
                                CultureInfo.InvariantCulture)
                            : string.Empty,
                        issue.Level,
                        issue.Location
                    });
            }

            writer.WriteEndElement();
            writer.WriteStartElement("autoFilter");
            writer.WriteAttributeString(
                "ref",
                "A1:" + lastColumn + lastRow.ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteRow(
            XmlWriter writer,
            int rowNumber,
            IList<string> values)
        {
            writer.WriteStartElement("row");
            writer.WriteAttributeString(
                "r",
                rowNumber.ToString(CultureInfo.InvariantCulture));
            for (var column = 0; column < values.Count; column++)
            {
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
            var errors = new List<string>();
            var status = IssueStatus.Open;
            var priority = IssuePriority.Normal;
            var sourceType = IssueSourceType.Manual;
            DateTime? dueDate = null;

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
                errors.Add("SourceType must be Manual, Clash, or Bcf.");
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
                    location);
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
    }
}
