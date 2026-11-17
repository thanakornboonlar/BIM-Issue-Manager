using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    /// <summary>
    /// Parses Navisworks Clash Detective exported XML reports into ClashTestSnapshot entries
    /// so external buildings can be aggregated into multi-building reports without opening their NWF.
    /// </summary>
    internal static class NavisworksClashXmlReader
    {
        internal static IList<ClashTestSnapshot> ParseFile(string xmlFilePath)
        {
            if (string.IsNullOrWhiteSpace(xmlFilePath) || !File.Exists(xmlFilePath))
            {
                throw new FileNotFoundException("Clash XML report file was not found.", xmlFilePath);
            }

            XDocument doc;
            using (var stream = File.OpenRead(xmlFilePath))
            {
                doc = XDocument.Load(stream, LoadOptions.None);
            }

            var root = doc.Root;
            if (root == null)
            {
                return new List<ClashTestSnapshot>();
            }

            var unitScaleToMm = ResolveMillimetersPerUnit((string)root.Attribute("units"));
            var capturedAtUtc = File.GetLastWriteTimeUtc(xmlFilePath);
            var snapshots = new List<ClashTestSnapshot>();
            var order = 1;

            foreach (var testEl in root.Descendants("clashtest"))
            {
                var name = ((string)testEl.Attribute("name") ?? string.Empty).Trim();
                var guid = ((string)testEl.Attribute("guid") ?? string.Empty).Trim();
                var testType = ((string)testEl.Attribute("test_type") ?? "Hard").Trim();
                var toleranceMm = ParseToleranceMm((string)testEl.Attribute("tolerance"), unitScaleToMm);
                var priority = ParsePriority((string)testEl.Attribute("priority"));

                int newCount = 0;
                int activeCount = 0;
                int reviewedCount = 0;
                int approvedCount = 0;
                int resolvedCount = 0;

                var summaryEl = testEl.Element("summary");
                if (summaryEl != null)
                {
                    newCount = ParseIntAttr(summaryEl, "new");
                    activeCount = ParseIntAttr(summaryEl, "active");
                    reviewedCount = ParseIntAttr(summaryEl, "reviewed");
                    approvedCount = ParseIntAttr(summaryEl, "approved");
                    resolvedCount = ParseIntAttr(summaryEl, "resolved");
                }
                else
                {
                    var resultsEl = testEl.Element("clashresults");
                    if (resultsEl != null)
                    {
                        foreach (var resultEl in resultsEl.Descendants("clashresult"))
                        {
                            var st = ((string)resultEl.Attribute("status") ?? string.Empty).Trim();
                            if (string.Equals(st, "new", StringComparison.OrdinalIgnoreCase)) newCount++;
                            else if (string.Equals(st, "active", StringComparison.OrdinalIgnoreCase)) activeCount++;
                            else if (string.Equals(st, "reviewed", StringComparison.OrdinalIgnoreCase)) reviewedCount++;
                            else if (string.Equals(st, "approved", StringComparison.OrdinalIgnoreCase)) approvedCount++;
                            else if (string.Equals(st, "resolved", StringComparison.OrdinalIgnoreCase)) resolvedCount++;
                        }
                    }
                }

                snapshots.Add(new ClashTestSnapshot(
                    order++,
                    string.IsNullOrWhiteSpace(guid) ? Guid.NewGuid().ToString("D") : guid,
                    name,
                    NormalizeClashType(testType),
                    toleranceMm,
                    priority,
                    newCount,
                    activeCount,
                    reviewedCount,
                    approvedCount,
                    resolvedCount,
                    capturedAtUtc));
            }

            return snapshots;
        }

        private static double ResolveMillimetersPerUnit(string units)
        {
            if (string.IsNullOrWhiteSpace(units))
            {
                return 1000.0;
            }

            switch (units.Trim().ToLowerInvariant())
            {
                case "mm":
                case "millimeters":
                    return 1.0;
                case "cm":
                case "centimeters":
                    return 10.0;
                case "m":
                case "meters":
                    return 1000.0;
                case "ft":
                case "feet":
                    return 304.8;
                case "in":
                case "inches":
                    return 25.4;
                default:
                    return 1000.0;
            }
        }

        private static double ParseToleranceMm(string raw, double unitScaleToMm)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return 0;
            }

            double val;
            if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
            {
                return Math.Round(Math.Max(0d, val) * unitScaleToMm, 2);
            }

            return 0;
        }

        private static int ParseIntAttr(XElement el, string attrName)
        {
            var raw = (string)el.Attribute(attrName);
            int val;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val)
                ? Math.Max(0, val)
                : 0;
        }

        private static string ParsePriority(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "Medium";
            }

            var trimmed = raw.Trim();
            int num;
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out num))
            {
                return num <= 0 ? "Low" : (num == 1 ? "Medium" : "High");
            }

            return trimmed;
        }

        private static string NormalizeClashType(string raw)
        {
            if (string.Equals(raw, "hard_conservative", StringComparison.OrdinalIgnoreCase))
            {
                return "Hard (Conservative)";
            }

            if (string.Equals(raw, "hard", StringComparison.OrdinalIgnoreCase))
            {
                return "Hard";
            }

            if (string.Equals(raw, "clearance", StringComparison.OrdinalIgnoreCase))
            {
                return "Clearance";
            }

            if (string.Equals(raw, "duplicate", StringComparison.OrdinalIgnoreCase))
            {
                return "Duplicate";
            }

            return raw;
        }
    }
}
