using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BIMIssueManager.AddIn.Domain
{
    /// <summary>
    /// Normalized 3D camera viewpoint and section box stored in model meters
    /// (interpreted according to <see cref="Issue.CoordinateMode"/>) for cross-app navigation.
    /// </summary>
    public sealed class IssueCameraPose
    {
        public bool IsPerspective { get; set; } = true;
        public double PosX { get; set; }
        public double PosY { get; set; }
        public double PosZ { get; set; }
        public double DirX { get; set; }
        public double DirY { get; set; }
        public double DirZ { get; set; }
        public double UpX { get; set; }
        public double UpY { get; set; }
        public double UpZ { get; set; }
        public double FieldOfViewDegrees { get; set; } = 45.0;
        public double ViewToWorldScale { get; set; } = 1.0;
        public double? SectionBoxMinX { get; set; }
        public double? SectionBoxMinY { get; set; }
        public double? SectionBoxMinZ { get; set; }
        public double? SectionBoxMaxX { get; set; }
        public double? SectionBoxMaxY { get; set; }
        public double? SectionBoxMaxZ { get; set; }

        public bool HasSectionBox =>
            IsFiniteNullable(SectionBoxMinX)
            && IsFiniteNullable(SectionBoxMinY)
            && IsFiniteNullable(SectionBoxMinZ)
            && IsFiniteNullable(SectionBoxMaxX)
            && IsFiniteNullable(SectionBoxMaxY)
            && IsFiniteNullable(SectionBoxMaxZ);

        public bool IsValid()
        {
            if (!IsFinite(PosX) || !IsFinite(PosY) || !IsFinite(PosZ)
                || !IsFinite(DirX) || !IsFinite(DirY) || !IsFinite(DirZ)
                || !IsFinite(UpX) || !IsFinite(UpY) || !IsFinite(UpZ)
                || !IsFinite(FieldOfViewDegrees) || !IsFinite(ViewToWorldScale))
            {
                return false;
            }

            double dirLenSq = (DirX * DirX) + (DirY * DirY) + (DirZ * DirZ);
            double upLenSq = (UpX * UpX) + (UpY * UpY) + (UpZ * UpZ);
            return dirLenSq > 1e-12 && upLenSq > 1e-12;
        }

        public IssueCameraPose Clone()
        {
            var copy = new IssueCameraPose
            {
                IsPerspective = IsPerspective,
                PosX = PosX,
                PosY = PosY,
                PosZ = PosZ,
                DirX = DirX,
                DirY = DirY,
                DirZ = DirZ,
                UpX = UpX,
                UpY = UpY,
                UpZ = UpZ,
                FieldOfViewDegrees = FieldOfViewDegrees,
                ViewToWorldScale = ViewToWorldScale
            };

            if (HasSectionBox)
            {
                copy.SectionBoxMinX = Math.Min(SectionBoxMinX.Value, SectionBoxMaxX.Value);
                copy.SectionBoxMaxX = Math.Max(SectionBoxMinX.Value, SectionBoxMaxX.Value);
                copy.SectionBoxMinY = Math.Min(SectionBoxMinY.Value, SectionBoxMaxY.Value);
                copy.SectionBoxMaxY = Math.Max(SectionBoxMinY.Value, SectionBoxMaxY.Value);
                copy.SectionBoxMinZ = Math.Min(SectionBoxMinZ.Value, SectionBoxMaxZ.Value);
                copy.SectionBoxMaxZ = Math.Max(SectionBoxMinZ.Value, SectionBoxMaxZ.Value);
            }

            return copy;
        }

        internal static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFiniteNullable(double? value) => value.HasValue && IsFinite(value.Value);
    }

    /// <summary>
    /// Reference to a BIM element (typically exported from Revit into NWC) associated with an issue.
    /// </summary>
    public sealed class IssueElementRef
    {
        public string Role { get; set; } = "Primary";
        public string SourceModelFile { get; set; } = string.Empty;
        public string RevitUniqueId { get; set; } = string.Empty;
        public long? RevitElementId { get; set; }
        public string IdKind { get; set; } = "revit";
        public string IfcGlobalId { get; set; } = string.Empty;
        public long? IfcExpressId { get; set; }
        public bool IsIfcExpress => string.Equals(IdKind, "ifcExpress", StringComparison.OrdinalIgnoreCase);
        public long? ElementId => IsIfcExpress ? IfcExpressId ?? RevitElementId : RevitElementId;
        public bool CanLocateInRevit => !IsIfcExpress && HasIdentity;
        public string CategoryName { get; set; } = string.Empty;
        public string ElementName { get; set; } = string.Empty;

        public bool HasIdentity =>
            IsIfcExpress
                ? ElementId.GetValueOrDefault() > 0 || !string.IsNullOrWhiteSpace(IfcGlobalId)
                : !string.IsNullOrWhiteSpace(RevitUniqueId) || RevitElementId.GetValueOrDefault() > 0;

        public IssueElementRef Clone()
        {
            return new IssueElementRef
            {
                Role = string.IsNullOrWhiteSpace(Role) ? "Primary" : Role.Trim(),
                SourceModelFile = (SourceModelFile ?? string.Empty).Trim(),
                RevitUniqueId = IsIfcExpress ? string.Empty : (RevitUniqueId ?? string.Empty).Trim(),
                IdKind = IsIfcExpress ? "ifcExpress" : "revit",
                IfcGlobalId = (IfcGlobalId ?? string.Empty).Trim(),
                IfcExpressId = IsIfcExpress && ElementId.GetValueOrDefault() > 0 ? ElementId : null,
                RevitElementId = !IsIfcExpress && RevitElementId.GetValueOrDefault() > 0 ? RevitElementId : null,
                CategoryName = (CategoryName ?? string.Empty).Trim(),
                ElementName = (ElementName ?? string.Empty).Trim()
            };
        }
    }

    /// <summary>
    /// Zero-dependency JSON serializer, normalizer, comparator, and display formatter
    /// for <see cref="IssueCameraPose"/> and <see cref="IssueElementRef"/>.
    /// </summary>
    public static class SpatialMetadataSerializer
    {
        private const double CameraTolerance = 1e-5;

        public static string SerializeCamera(IssueCameraPose pose)
        {
            if (pose == null || !pose.IsValid())
            {
                return null;
            }

            var p = pose.Clone();
            var sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"isPerspective\":").Append(p.IsPerspective ? "true" : "false");
            AppendDouble(sb, "posX", p.PosX);
            AppendDouble(sb, "posY", p.PosY);
            AppendDouble(sb, "posZ", p.PosZ);
            AppendDouble(sb, "dirX", p.DirX);
            AppendDouble(sb, "dirY", p.DirY);
            AppendDouble(sb, "dirZ", p.DirZ);
            AppendDouble(sb, "upX", p.UpX);
            AppendDouble(sb, "upY", p.UpY);
            AppendDouble(sb, "upZ", p.UpZ);
            AppendDouble(sb, "fov", p.FieldOfViewDegrees);
            AppendDouble(sb, "scale", p.ViewToWorldScale);
            if (p.HasSectionBox)
            {
                AppendDouble(sb, "minX", p.SectionBoxMinX.Value);
                AppendDouble(sb, "minY", p.SectionBoxMinY.Value);
                AppendDouble(sb, "minZ", p.SectionBoxMinZ.Value);
                AppendDouble(sb, "maxX", p.SectionBoxMaxX.Value);
                AppendDouble(sb, "maxY", p.SectionBoxMaxY.Value);
                AppendDouble(sb, "maxZ", p.SectionBoxMaxZ.Value);
            }

            sb.Append('}');
            return sb.ToString();
        }

        public static IssueCameraPose DeserializeCamera(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                var reader = new JsonScanner(json);
                var obj = reader.ReadObject();
                if (obj == null)
                {
                    return null;
                }

                if (!TryGetDouble(obj, "posX", out var posX)
                    || !TryGetDouble(obj, "posY", out var posY)
                    || !TryGetDouble(obj, "posZ", out var posZ)
                    || !TryGetDouble(obj, "dirX", out var dirX)
                    || !TryGetDouble(obj, "dirY", out var dirY)
                    || !TryGetDouble(obj, "dirZ", out var dirZ)
                    || !TryGetDouble(obj, "upX", out var upX)
                    || !TryGetDouble(obj, "upY", out var upY)
                    || !TryGetDouble(obj, "upZ", out var upZ))
                {
                    return null;
                }

                var pose = new IssueCameraPose
                {
                    IsPerspective = !TryGetBool(obj, "isPerspective", out var isPersp) || isPersp,
                    PosX = posX,
                    PosY = posY,
                    PosZ = posZ,
                    DirX = dirX,
                    DirY = dirY,
                    DirZ = dirZ,
                    UpX = upX,
                    UpY = upY,
                    UpZ = upZ,
                    FieldOfViewDegrees = TryGetDouble(obj, "fov", out var fov) ? fov : 45.0,
                    ViewToWorldScale = TryGetDouble(obj, "scale", out var scale) ? scale : 1.0
                };

                if (TryGetDouble(obj, "minX", out var minX)
                    && TryGetDouble(obj, "minY", out var minY)
                    && TryGetDouble(obj, "minZ", out var minZ)
                    && TryGetDouble(obj, "maxX", out var maxX)
                    && TryGetDouble(obj, "maxY", out var maxY)
                    && TryGetDouble(obj, "maxZ", out var maxZ))
                {
                    pose.SectionBoxMinX = minX;
                    pose.SectionBoxMinY = minY;
                    pose.SectionBoxMinZ = minZ;
                    pose.SectionBoxMaxX = maxX;
                    pose.SectionBoxMaxY = maxY;
                    pose.SectionBoxMaxZ = maxZ;
                }

                return pose.IsValid() ? pose.Clone() : null;
            }
            catch
            {
                return null;
            }
        }

        public static string SerializeElementRefs(IReadOnlyList<IssueElementRef> refs)
        {
            var normalized = NormalizeElementRefs(refs);
            if (normalized.Count == 0)
            {
                return null;
            }

            var sb = new StringBuilder(256);
            sb.Append('[');
            for (int i = 0; i < normalized.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                var item = normalized[i];
                sb.Append('{');
                AppendString(sb, "role", item.Role, first: true);
                if (!string.IsNullOrEmpty(item.SourceModelFile))
                {
                    AppendString(sb, "model", item.SourceModelFile, first: false);
                }

                if (!string.IsNullOrEmpty(item.RevitUniqueId))
                {
                    AppendString(sb, "uniqueId", item.RevitUniqueId, first: false);
                }

                AppendString(sb, "idKind", item.IdKind, first: false);
                if (!string.IsNullOrEmpty(item.IfcGlobalId))
                {
                    AppendString(sb, "ifcGlobalId", item.IfcGlobalId, first: false);
                }

                if (item.ElementId.GetValueOrDefault() > 0)
                {
                    sb.Append(",\"elementId\":").Append(item.ElementId.Value.ToString(CultureInfo.InvariantCulture));
                }

                if (!string.IsNullOrEmpty(item.CategoryName))
                {
                    AppendString(sb, "category", item.CategoryName, first: false);
                }

                if (!string.IsNullOrEmpty(item.ElementName))
                {
                    AppendString(sb, "name", item.ElementName, first: false);
                }

                sb.Append('}');
            }

            sb.Append(']');
            return sb.ToString();
        }

        public static IReadOnlyList<IssueElementRef> DeserializeElementRefs(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Array.Empty<IssueElementRef>();
            }

            try
            {
                var scanner = new JsonScanner(json);
                var items = scanner.ReadObjectArray();
                if (items == null || items.Count == 0)
                {
                    return Array.Empty<IssueElementRef>();
                }

                var parsed = new List<IssueElementRef>(items.Count);
                foreach (var obj in items)
                {
                    if (obj == null)
                    {
                        continue;
                    }

                    long? elementId = null;
                    if (TryGetLong(obj, "elementId", out var eid) && eid > 0)
                    {
                        elementId = eid;
                    }

                    var idKind = GetString(obj, "idKind", "revit");
                    var isIfc = string.Equals(idKind, "ifcExpress", StringComparison.OrdinalIgnoreCase);
                    parsed.Add(new IssueElementRef
                    {
                        Role = GetString(obj, "role", "Primary"),
                        SourceModelFile = GetString(obj, "model", string.Empty),
                        RevitUniqueId = GetString(obj, "uniqueId", string.Empty),
                        IdKind = idKind,
                        IfcGlobalId = GetString(obj, "ifcGlobalId", string.Empty),
                        IfcExpressId = isIfc ? elementId : null,
                        RevitElementId = isIfc ? null : elementId,
                        CategoryName = GetString(obj, "category", string.Empty),
                        ElementName = GetString(obj, "name", string.Empty)
                    });
                }

                return NormalizeElementRefs(parsed);
            }
            catch
            {
                return Array.Empty<IssueElementRef>();
            }
        }

        public static IReadOnlyList<IssueElementRef> NormalizeElementRefs(
            IEnumerable<IssueElementRef> refs,
            int maxCount = 32)
        {
            if (refs == null || maxCount <= 0)
            {
                return Array.Empty<IssueElementRef>();
            }

            var list = new List<IssueElementRef>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in refs)
            {
                if (raw == null || !raw.HasIdentity)
                {
                    continue;
                }

                var cleaned = raw.Clone();
                if (!cleaned.HasIdentity)
                {
                    continue;
                }

                var key = string.Concat(
                    cleaned.Role,
                    "|",
                    cleaned.SourceModelFile,
                    "|",
                    cleaned.RevitUniqueId,
                    "|",
                    cleaned.IdKind,
                    "|",
                    cleaned.ElementId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    "|",
                    cleaned.IfcGlobalId);

                if (seen.Add(key))
                {
                    list.Add(cleaned);
                    if (list.Count >= maxCount)
                    {
                        break;
                    }
                }
            }

            return list.AsReadOnly();
        }

        public static bool CameraEquals(IssueCameraPose a, IssueCameraPose b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a == null || b == null)
            {
                return false;
            }

            if (a.IsPerspective != b.IsPerspective
                || !NearlyEqual(a.PosX, b.PosX)
                || !NearlyEqual(a.PosY, b.PosY)
                || !NearlyEqual(a.PosZ, b.PosZ)
                || !NearlyEqual(a.DirX, b.DirX)
                || !NearlyEqual(a.DirY, b.DirY)
                || !NearlyEqual(a.DirZ, b.DirZ)
                || !NearlyEqual(a.UpX, b.UpX)
                || !NearlyEqual(a.UpY, b.UpY)
                || !NearlyEqual(a.UpZ, b.UpZ)
                || !NearlyEqual(a.FieldOfViewDegrees, b.FieldOfViewDegrees)
                || !NearlyEqual(a.ViewToWorldScale, b.ViewToWorldScale))
            {
                return false;
            }

            if (a.HasSectionBox != b.HasSectionBox)
            {
                return false;
            }

            if (!a.HasSectionBox)
            {
                return true;
            }

            var ca = a.Clone();
            var cb = b.Clone();
            return NearlyEqual(ca.SectionBoxMinX.Value, cb.SectionBoxMinX.Value)
                && NearlyEqual(ca.SectionBoxMinY.Value, cb.SectionBoxMinY.Value)
                && NearlyEqual(ca.SectionBoxMinZ.Value, cb.SectionBoxMinZ.Value)
                && NearlyEqual(ca.SectionBoxMaxX.Value, cb.SectionBoxMaxX.Value)
                && NearlyEqual(ca.SectionBoxMaxY.Value, cb.SectionBoxMaxY.Value)
                && NearlyEqual(ca.SectionBoxMaxZ.Value, cb.SectionBoxMaxZ.Value);
        }

        public static bool ElementRefsEqual(IReadOnlyList<IssueElementRef> a, IReadOnlyList<IssueElementRef> b)
        {
            var na = NormalizeElementRefs(a);
            var nb = NormalizeElementRefs(b);
            if (na.Count != nb.Count)
            {
                return false;
            }

            for (int i = 0; i < na.Count; i++)
            {
                var x = na[i];
                var y = nb[i];
                if (!string.Equals(x.Role, y.Role, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(x.SourceModelFile, y.SourceModelFile, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(x.RevitUniqueId, y.RevitUniqueId, StringComparison.OrdinalIgnoreCase)
                    || x.ElementId != y.ElementId
                    || !string.Equals(x.IdKind, y.IdKind, StringComparison.Ordinal)
                    || !string.Equals(x.IfcGlobalId, y.IfcGlobalId, StringComparison.Ordinal)
                    || !string.Equals(x.CategoryName, y.CategoryName, StringComparison.Ordinal)
                    || !string.Equals(x.ElementName, y.ElementName, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        public static string FormatElementRefsSummary(IReadOnlyList<IssueElementRef> refs, int maxInline = 2)
        {
            var normalized = NormalizeElementRefs(refs);
            if (normalized.Count == 0)
            {
                return string.Empty;
            }

            var take = Math.Max(1, maxInline);
            var parts = new List<string>(Math.Min(take, normalized.Count));
            for (int i = 0; i < normalized.Count && i < take; i++)
            {
                parts.Add(FormatSingleElementRef(normalized[i]));
            }

            var joined = string.Join(" | ", parts);
            if (normalized.Count > take)
            {
                joined += string.Format(
                    CultureInfo.InvariantCulture,
                    " (+{0})",
                    normalized.Count - take);
            }

            return joined;
        }

        public static string FormatCopyableElementIds(IReadOnlyList<IssueElementRef> refs)
        {
            var normalized = NormalizeElementRefs(refs);
            if (normalized.Count == 0)
            {
                return string.Empty;
            }

            var numericIds = new List<string>();
            var seenNumeric = new HashSet<long>();
            foreach (var r in normalized)
            {
                if (r.RevitElementId.HasValue && r.RevitElementId.Value > 0 && seenNumeric.Add(r.RevitElementId.Value))
                {
                    numericIds.Add(r.RevitElementId.Value.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (numericIds.Count > 0)
            {
                return string.Join(", ", numericIds);
            }

            var uniqueIds = new List<string>();
            var seenUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in normalized)
            {
                if (!string.IsNullOrWhiteSpace(r.RevitUniqueId) && seenUnique.Add(r.RevitUniqueId))
                {
                    uniqueIds.Add(r.RevitUniqueId);
                }
            }

            return string.Join(", ", uniqueIds);
        }

        public static string FormatSpatialTooltip(Issue issue)
        {
            if (issue == null)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            var refs = NormalizeElementRefs(issue.ElementRefs);
            if (refs.Count > 0)
            {
                foreach (var r in refs)
                {
                    var rolePrefix = FormatRolePrefix(r.Role);
                    var idText = r.RevitElementId.HasValue && r.RevitElementId.Value > 0
                        ? "#" + r.RevitElementId.Value.ToString(CultureInfo.InvariantCulture)
                        : "(no numeric ID)";
                    var metaParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(r.CategoryName))
                    {
                        metaParts.Add(r.CategoryName);
                    }
                    if (!string.IsNullOrWhiteSpace(r.ElementName))
                    {
                        metaParts.Add(r.ElementName);
                    }
                    if (!string.IsNullOrWhiteSpace(r.SourceModelFile))
                    {
                        metaParts.Add(r.SourceModelFile);
                    }
                    if (!string.IsNullOrWhiteSpace(r.RevitUniqueId))
                    {
                        metaParts.Add("UniqueId: " + r.RevitUniqueId);
                    }

                    lines.Add(metaParts.Count > 0
                        ? $"{rolePrefix}{idText} · {string.Join(" · ", metaParts)}"
                        : $"{rolePrefix}{idText}");
                }
            }
            else
            {
                lines.Add("No Revit Element IDs captured.");
            }

            lines.Add("Coordinate Mode: " + issue.CoordinateMode);
            if (issue.HasPinMeters)
            {
                lines.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "Pin (m): ({0:F2}, {1:F2}, {2:F2})",
                    issue.PinMetersX.Value,
                    issue.PinMetersY.Value,
                    issue.PinMetersZ.Value));
            }

            if (issue.CameraPose != null && issue.CameraPose.IsValid())
            {
                var cam = issue.CameraPose;
                if (cam.HasSectionBox)
                {
                    var sx = Math.Abs(cam.SectionBoxMaxX.Value - cam.SectionBoxMinX.Value);
                    var sy = Math.Abs(cam.SectionBoxMaxY.Value - cam.SectionBoxMinY.Value);
                    var sz = Math.Abs(cam.SectionBoxMaxZ.Value - cam.SectionBoxMinZ.Value);
                    lines.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Camera (m): Pos ({0:F2}, {1:F2}, {2:F2}) · SectionBox {3:F2}×{4:F2}×{5:F2} m",
                        cam.PosX,
                        cam.PosY,
                        cam.PosZ,
                        sx,
                        sy,
                        sz));
                }
                else
                {
                    lines.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Camera (m): Pos ({0:F2}, {1:F2}, {2:F2})",
                        cam.PosX,
                        cam.PosY,
                        cam.PosZ));
                }
            }

            return string.Join(Environment.NewLine, lines);
        }

        private static string FormatSingleElementRef(IssueElementRef r)
        {
            var rolePrefix = FormatRolePrefix(r.Role);
            var idPart = r.RevitElementId.HasValue && r.RevitElementId.Value > 0
                ? "#" + r.RevitElementId.Value.ToString(CultureInfo.InvariantCulture)
                : ShortUniqueId(r.RevitUniqueId);

            var detailParts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(r.CategoryName))
            {
                detailParts.Add(r.CategoryName);
            }
            if (!string.IsNullOrWhiteSpace(r.SourceModelFile))
            {
                detailParts.Add(r.SourceModelFile);
            }

            return detailParts.Count > 0
                ? $"{rolePrefix}{idPart} ({string.Join(" · ", detailParts)})"
                : $"{rolePrefix}{idPart}";
        }

        private static string FormatRolePrefix(string role)
        {
            if (string.Equals(role, "ClashA", StringComparison.OrdinalIgnoreCase))
            {
                return "A: ";
            }
            if (string.Equals(role, "ClashB", StringComparison.OrdinalIgnoreCase))
            {
                return "B: ";
            }
            return string.Empty;
        }

        private static string ShortUniqueId(string uniqueId)
        {
            if (string.IsNullOrWhiteSpace(uniqueId))
            {
                return string.Empty;
            }

            var trimmed = uniqueId.Trim();
            return trimmed.Length > 12 ? trimmed.Substring(0, 12) + "…" : trimmed;
        }

        private static bool NearlyEqual(double a, double b) => Math.Abs(a - b) <= CameraTolerance;

        private static void AppendDouble(StringBuilder sb, string key, double value)
        {
            sb.Append(",\"")
              .Append(key)
              .Append("\":")
              .Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void AppendString(StringBuilder sb, string key, string value, bool first)
        {
            if (!first)
            {
                sb.Append(',');
            }

            sb.Append('"').Append(EscapeJson(key)).Append("\":\"")
              .Append(EscapeJson(value ?? string.Empty)).Append('"');
        }

        private static string EscapeJson(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length + 8);
            foreach (var ch in text)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ')
                        {
                            sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }

            return sb.ToString();
        }

        private static bool TryGetDouble(IDictionary<string, object> obj, string key, out double value)
        {
            value = 0;
            if (!obj.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            if (raw is double d)
            {
                value = d;
                return IssueCameraPose.IsFinite(value);
            }

            if (raw is long l)
            {
                value = l;
                return true;
            }

            if (raw is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                value = parsed;
                return IssueCameraPose.IsFinite(value);
            }

            return false;
        }

        private static bool TryGetLong(IDictionary<string, object> obj, string key, out long value)
        {
            value = 0;
            if (!obj.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            if (raw is long l)
            {
                value = l;
                return true;
            }

            if (raw is double d && IssueCameraPose.IsFinite(d))
            {
                value = (long)Math.Round(d);
                return true;
            }

            if (raw is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static bool TryGetBool(IDictionary<string, object> obj, string key, out bool value)
        {
            value = false;
            if (!obj.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            if (raw is bool b)
            {
                value = b;
                return true;
            }

            if (raw is string s && bool.TryParse(s, out var parsed))
            {
                value = parsed;
                return true;
            }

            return false;
        }

        private static string GetString(IDictionary<string, object> obj, string key, string fallback)
        {
            if (obj.TryGetValue(key, out var raw) && raw != null)
            {
                return Convert.ToString(raw, CultureInfo.InvariantCulture) ?? fallback;
            }

            return fallback;
        }

        private sealed class JsonScanner
        {
            private readonly string _json;
            private int _pos;

            internal JsonScanner(string json)
            {
                _json = json ?? string.Empty;
            }

            internal Dictionary<string, object> ReadObject()
            {
                SkipWhitespace();
                if (!Consume('{'))
                {
                    return null;
                }

                var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                SkipWhitespace();
                if (Peek() == '}')
                {
                    _pos++;
                    return dict;
                }

                while (_pos < _json.Length)
                {
                    SkipWhitespace();
                    var key = ReadString();
                    if (key == null)
                    {
                        return null;
                    }

                    SkipWhitespace();
                    if (!Consume(':'))
                    {
                        return null;
                    }

                    SkipWhitespace();
                    var val = ReadPrimitiveValue();
                    dict[key] = val;

                    SkipWhitespace();
                    if (Consume('}'))
                    {
                        return dict;
                    }

                    if (!Consume(','))
                    {
                        return null;
                    }
                }

                return null;
            }

            internal List<Dictionary<string, object>> ReadObjectArray()
            {
                SkipWhitespace();
                if (!Consume('['))
                {
                    return null;
                }

                var list = new List<Dictionary<string, object>>();
                SkipWhitespace();
                if (Peek() == ']')
                {
                    _pos++;
                    return list;
                }

                while (_pos < _json.Length)
                {
                    var obj = ReadObject();
                    if (obj == null)
                    {
                        return null;
                    }

                    list.Add(obj);
                    SkipWhitespace();
                    if (Consume(']'))
                    {
                        return list;
                    }

                    if (!Consume(','))
                    {
                        return null;
                    }
                }

                return null;
            }

            private object ReadPrimitiveValue()
            {
                SkipWhitespace();
                if (_pos >= _json.Length)
                {
                    return null;
                }

                var ch = _json[_pos];
                if (ch == '"')
                {
                    return ReadString();
                }

                if (ch == 't' && MatchKeyword("true"))
                {
                    return true;
                }

                if (ch == 'f' && MatchKeyword("false"))
                {
                    return false;
                }

                if (ch == 'n' && MatchKeyword("null"))
                {
                    return null;
                }

                if (ch == '-' || char.IsDigit(ch))
                {
                    return ReadNumber();
                }

                throw new FormatException("Unsupported JSON token.");
            }

            private object ReadNumber()
            {
                var start = _pos;
                var isFloat = false;
                if (_pos < _json.Length && _json[_pos] == '-')
                {
                    _pos++;
                }

                while (_pos < _json.Length)
                {
                    var c = _json[_pos];
                    if (char.IsDigit(c))
                    {
                        _pos++;
                    }
                    else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
                    {
                        isFloat = true;
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }

                var raw = _json.Substring(start, _pos - start);
                if (!isFloat && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                {
                    return l;
                }

                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                {
                    return d;
                }

                throw new FormatException("Invalid JSON number: " + raw);
            }

            private string ReadString()
            {
                if (!Consume('"'))
                {
                    return null;
                }

                var sb = new StringBuilder();
                while (_pos < _json.Length)
                {
                    var c = _json[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }

                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }

                    if (_pos >= _json.Length)
                    {
                        return null;
                    }

                    var esc = _json[_pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_pos + 4 > _json.Length)
                            {
                                return null;
                            }

                            var hex = _json.Substring(_pos, 4);
                            _pos += 4;
                            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                            {
                                return null;
                            }

                            sb.Append((char)code);
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }

                return null;
            }

            private bool MatchKeyword(string keyword)
            {
                if (_pos + keyword.Length > _json.Length)
                {
                    return false;
                }

                if (!string.Equals(_json.Substring(_pos, keyword.Length), keyword, StringComparison.Ordinal))
                {
                    return false;
                }

                _pos += keyword.Length;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_pos < _json.Length && char.IsWhiteSpace(_json[_pos]))
                {
                    _pos++;
                }
            }

            private char Peek() => _pos < _json.Length ? _json[_pos] : '\0';

            private bool Consume(char expected)
            {
                if (_pos < _json.Length && _json[_pos] == expected)
                {
                    _pos++;
                    return true;
                }

                return false;
            }
        }
    }
}
