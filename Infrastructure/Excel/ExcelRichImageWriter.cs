using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace BIMIssueManager.AddIn.Infrastructure.Excel
{
    /// <summary>
    /// Shared OpenXML writer helpers for native Excel "Place in Cell" (XLRICHVALUE) images
    /// and package/relationship helpers used by both IssueExcelService and MeetingPackExcelService.
    /// </summary>
    internal static class ExcelRichImageWriter
    {
        internal const string OfficeRelationshipNamespace =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        internal const string PackageRelationshipNamespace =
            "http://schemas.openxmlformats.org/package/2006/relationships";
        internal const string SpreadsheetNamespace =
            "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        internal const string RichDataNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
        internal const string RichDataTypesNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata2";
        internal const string RichValueRelNamespace =
            "http://schemas.microsoft.com/office/spreadsheetml/2022/richvaluerel";
        internal const string RichValueExtensionUri =
            "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}";

        internal static void WritePackageXml(
            ZipArchive archive,
            string path,
            Action<XmlWriter> writeXml)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                CloseOutput = false,
                Indent = false
            }))
            {
                writer.WriteStartDocument();
                writeXml(writer);
                writer.WriteEndDocument();
            }
        }

        internal static void WritePackageBytes(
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

        internal static void WriteRichDataPackageParts(
            ZipArchive archive,
            IList<byte[]> orderedImageBytes)
        {
            if (archive == null || orderedImageBytes == null || orderedImageBytes.Count == 0)
            {
                return;
            }

            var count = orderedImageBytes.Count;
            WritePackageXml(archive, "xl/metadata.xml", w => WriteMetadata(w, count));
            WritePackageXml(archive, "xl/richData/rdrichvalue.xml", w => WriteRichValueData(w, count));
            WritePackageXml(archive, "xl/richData/rdrichvaluestructure.xml", WriteRichValueStructure);
            WritePackageXml(archive, "xl/richData/richValueRel.xml", w => WriteRichValueRelationships(w, count));
            WritePackageXml(archive, "xl/richData/_rels/richValueRel.xml.rels", w => WriteRichValueRelationshipParts(w, count));
            WritePackageXml(archive, "xl/richData/rdRichValueTypes.xml", WriteRichValueTypes);

            for (var index = 0; index < count; index++)
            {
                WritePackageBytes(
                    archive,
                    "xl/media/image" + (index + 1).ToString(CultureInfo.InvariantCulture) + ".png",
                    orderedImageBytes[index]);
            }
        }

        internal static void WriteRichContentTypeOverrides(XmlWriter writer)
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

        internal static string GetRichContentTypeOverridesXml()
        {
            return "<Override PartName=\"/xl/metadata.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml\"/>"
                + "<Override PartName=\"/xl/richData/richValueRel.xml\" ContentType=\"application/vnd.ms-excel.richvaluerel+xml\"/>"
                + "<Override PartName=\"/xl/richData/rdrichvalue.xml\" ContentType=\"application/vnd.ms-excel.rdrichvalue+xml\"/>"
                + "<Override PartName=\"/xl/richData/rdrichvaluestructure.xml\" ContentType=\"application/vnd.ms-excel.rdrichvaluestructure+xml\"/>"
                + "<Override PartName=\"/xl/richData/rdRichValueTypes.xml\" ContentType=\"application/vnd.ms-excel.rdrichvaluetypes+xml\"/>";
        }

        internal static void WriteRichWorkbookRelationships(XmlWriter writer, int firstRelIndex)
        {
            WriteWorkbookRelationship(
                writer,
                "rId" + firstRelIndex.ToString(CultureInfo.InvariantCulture),
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata",
                "metadata.xml");
            WriteWorkbookRelationship(
                writer,
                "rId" + (firstRelIndex + 1).ToString(CultureInfo.InvariantCulture),
                "http://schemas.microsoft.com/office/2022/10/relationships/richValueRel",
                "richData/richValueRel.xml");
            WriteWorkbookRelationship(
                writer,
                "rId" + (firstRelIndex + 2).ToString(CultureInfo.InvariantCulture),
                "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue",
                "richData/rdrichvalue.xml");
            WriteWorkbookRelationship(
                writer,
                "rId" + (firstRelIndex + 3).ToString(CultureInfo.InvariantCulture),
                "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure",
                "richData/rdrichvaluestructure.xml");
            WriteWorkbookRelationship(
                writer,
                "rId" + (firstRelIndex + 4).ToString(CultureInfo.InvariantCulture),
                "http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueTypes",
                "richData/rdRichValueTypes.xml");
        }

        internal static string GetRichWorkbookRelationshipsXml(int firstRelIndex)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "<Relationship Id=\"rId{0}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata\" Target=\"metadata.xml\"/>"
                + "<Relationship Id=\"rId{1}\" Type=\"http://schemas.microsoft.com/office/2022/10/relationships/richValueRel\" Target=\"richData/richValueRel.xml\"/>"
                + "<Relationship Id=\"rId{2}\" Type=\"http://schemas.microsoft.com/office/2017/06/relationships/rdRichValue\" Target=\"richData/rdrichvalue.xml\"/>"
                + "<Relationship Id=\"rId{3}\" Type=\"http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueStructure\" Target=\"richData/rdrichvaluestructure.xml\"/>"
                + "<Relationship Id=\"rId{4}\" Type=\"http://schemas.microsoft.com/office/2017/06/relationships/rdRichValueTypes\" Target=\"richData/rdRichValueTypes.xml\"/>",
                firstRelIndex,
                firstRelIndex + 1,
                firstRelIndex + 2,
                firstRelIndex + 3,
                firstRelIndex + 4);
        }

        internal static void WriteContentTypeOverride(
            XmlWriter writer,
            string partName,
            string contentType)
        {
            writer.WriteStartElement("Override");
            writer.WriteAttributeString("PartName", partName);
            writer.WriteAttributeString("ContentType", contentType);
            writer.WriteEndElement();
        }

        internal static void WriteWorkbookRelationship(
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

        private static void WriteMetadata(XmlWriter writer, int imageCount)
        {
            writer.WriteStartElement("metadata", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", "xlrd", null, RichDataNamespace);
            writer.WriteStartElement("metadataTypes");
            writer.WriteAttributeString("count", "1");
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
            writer.WriteAttributeString("count", imageCount.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("bk");
                writer.WriteStartElement("extLst");
                writer.WriteStartElement("ext");
                writer.WriteAttributeString("uri", RichValueExtensionUri);
                writer.WriteStartElement("xlrd", "rvb", RichDataNamespace);
                writer.WriteAttributeString("i", index.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();

            writer.WriteStartElement("valueMetadata");
            writer.WriteAttributeString("count", imageCount.ToString(CultureInfo.InvariantCulture));
            for (var index = 0; index < imageCount; index++)
            {
                writer.WriteStartElement("bk");
                writer.WriteStartElement("rc");
                writer.WriteAttributeString("t", "1");
                writer.WriteAttributeString("v", index.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteRichValueData(XmlWriter writer, int imageCount)
        {
            writer.WriteStartElement("rvData", RichDataNamespace);
            writer.WriteAttributeString("count", imageCount.ToString(CultureInfo.InvariantCulture));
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

        private static void WriteRichValueRelationships(XmlWriter writer, int imageCount)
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

        private static void WriteRichValueRelationshipParts(XmlWriter writer, int imageCount)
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
                    "../media/image" + (index + 1).ToString(CultureInfo.InvariantCulture) + ".png");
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
    }
}
