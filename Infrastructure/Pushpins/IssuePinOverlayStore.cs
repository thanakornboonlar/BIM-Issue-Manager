using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Pushpins
{
    internal sealed class IssuePinEntry
    {
        public IssuePinEntry(
            Guid issueId,
            long issueNumber,
            string title,
            IssueStatus status,
            IssuePriority priority,
            double x,
            double y,
            double z)
        {
            IssueId = issueId;
            IssueNumber = issueNumber;
            Title = title ?? string.Empty;
            Status = status;
            Priority = priority;
            X = x;
            Y = y;
            Z = z;
        }

        public Guid IssueId { get; }

        public long IssueNumber { get; }

        public string Title { get; }

        public IssueStatus Status { get; }

        public IssuePriority Priority { get; }

        public double X { get; }

        public double Y { get; }

        public double Z { get; }

        public string BadgeText => string.Format(CultureInfo.InvariantCulture, "#{0}", IssueNumber);

        public string TooltipText
        {
            get
            {
                string statusText = IssueStatusDisplay.GetDisplayName(Status);
                return string.IsNullOrWhiteSpace(Title)
                    ? string.Format(CultureInfo.CurrentCulture, "#{0} ({1})", IssueNumber, statusText)
                    : string.Format(CultureInfo.CurrentCulture, "#{0} {1} ({2})", IssueNumber, Title.Trim(), statusText);
            }
        }

        public Point3D ToPoint3D()
        {
            return new Point3D(X, Y, Z);
        }
    }

    internal sealed class ProjectedIssuePin
    {
        public ProjectedIssuePin(IssuePinEntry pin, double screenX, double screenY, double depth)
        {
            Pin = pin ?? throw new ArgumentNullException(nameof(pin));
            ScreenX = screenX;
            ScreenY = screenY;
            Depth = depth;
        }

        public IssuePinEntry Pin { get; }

        public double ScreenX { get; }

        public double ScreenY { get; }

        public double Depth { get; }
    }

    internal enum PinPlacementMode
    {
        None = 0,
        NewIssue = 1,
        UpdateIssuePin = 2
    }

    internal sealed class PinPlacementPreview
    {
        public PinPlacementPreview(double x, double y, double z, string elementName)
        {
            X = x;
            Y = y;
            Z = z;
            ElementName = elementName ?? string.Empty;
        }

        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public string ElementName { get; }

        public Point3D ToPoint3D()
        {
            return new Point3D(X, Y, Z);
        }
    }

    internal sealed class PinPlacementResult
    {
        public PinPlacementResult(
            PinPlacementMode mode,
            Guid? targetIssueId,
            double x,
            double y,
            double z,
            string elementName,
            IEnumerable<IssueElementRef> elementRefs = null)
        {
            Mode = mode;
            TargetIssueId = targetIssueId;
            X = x;
            Y = y;
            Z = z;
            ElementName = elementName ?? string.Empty;
            ElementRefs = SpatialMetadataSerializer.NormalizeElementRefs(elementRefs);
        }

        public PinPlacementMode Mode { get; }
        public Guid? TargetIssueId { get; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public string ElementName { get; }
        public IReadOnlyList<IssueElementRef> ElementRefs { get; }
    }

    internal static class IssuePinOverlayStore
    {
        public const string RenderPluginId = "BIMIssueManagerPushpinRender.BIMI";
        public const string PinToolPluginId = "BIMIssueManagerPinTool.BIMI";
        public const double DefaultPinHitRadiusPixels = 16.0;
        public const double PinHeadCenterOffsetY = 27.0;

        private static readonly object SyncRoot = new object();
        private static IReadOnlyList<IssuePinEntry> _pins = Array.Empty<IssuePinEntry>();
        private static IReadOnlyList<ProjectedIssuePin> _projectedPins = Array.Empty<ProjectedIssuePin>();
        private static bool _isEnabled = true;
        private static double? _maxDistanceMeters;
        private static Guid? _selectedIssueId;
        private static Guid? _hoveredIssueId;
        private static PinPlacementMode _placementMode = PinPlacementMode.None;
        private static Guid? _placementTargetIssueId;
        private static PinPlacementPreview _placementPreview;
        private static bool _restorePinToolAfterPlacement;
        private static Tool _previousTool = Tool.Select;
        private static bool _hasPreviousTool;
        private static WeakReference<Document> _placementDocument;
        private static bool _escapeHookAttached;
        private static bool _toolChangedHookAttached;

        public static bool IsEnabled
        {
            get
            {
                lock (SyncRoot)
                {
                    return _isEnabled;
                }
            }
            set
            {
                lock (SyncRoot)
                {
                    _isEnabled = value;
                    if (!value)
                    {
                        _projectedPins = Array.Empty<ProjectedIssuePin>();
                        _hoveredIssueId = null;
                    }
                }
            }
        }

        public static double? MaxDistanceMeters
        {
            get
            {
                lock (SyncRoot)
                {
                    return _maxDistanceMeters;
                }
            }
            set
            {
                lock (SyncRoot)
                {
                    _maxDistanceMeters = value.HasValue && value.Value > 0 && IsFinite(value.Value)
                        ? value
                        : null;
                    _projectedPins = Array.Empty<ProjectedIssuePin>();
                }
            }
        }

        public static Guid? SelectedIssueId
        {
            get
            {
                lock (SyncRoot)
                {
                    return _selectedIssueId;
                }
            }
            set
            {
                lock (SyncRoot)
                {
                    _selectedIssueId = value;
                }
            }
        }

        public static Guid? HoveredIssueId
        {
            get
            {
                lock (SyncRoot)
                {
                    return _hoveredIssueId;
                }
            }
            set
            {
                lock (SyncRoot)
                {
                    _hoveredIssueId = value;
                }
            }
        }

        public static int Count
        {
            get
            {
                lock (SyncRoot)
                {
                    return _pins.Count;
                }
            }
        }

        public static void SetPins(IEnumerable<Issue> issues, Units units = Units.Meters)
        {
            var next = new List<IssuePinEntry>();
            var unitsPerMeter = 1.0 / GetMetersPerUnit(units);
            if (issues != null)
            {
                foreach (Issue issue in issues)
                {
                    if (issue == null || (!issue.HasPinMeters && !issue.HasPinPosition))
                    {
                        continue;
                    }

                    double x = issue.HasPinMeters ? issue.PinMetersX.Value * unitsPerMeter : issue.PinX.Value;
                    double y = issue.HasPinMeters ? issue.PinMetersY.Value * unitsPerMeter : issue.PinY.Value;
                    double z = issue.HasPinMeters ? issue.PinMetersZ.Value * unitsPerMeter : issue.PinZ.Value;
                    if (!IsFinitePoint(x, y, z))
                    {
                        continue;
                    }

                    next.Add(new IssuePinEntry(
                        issue.Id,
                        issue.IssueNumber,
                        issue.Title,
                        issue.Status,
                        issue.Priority,
                        x,
                        y,
                        z));
                }
            }

            lock (SyncRoot)
            {
                _pins = next;
                _projectedPins = Array.Empty<ProjectedIssuePin>();
                if (_hoveredIssueId.HasValue && next.All(pin => pin.IssueId != _hoveredIssueId.Value))
                {
                    _hoveredIssueId = null;
                }
            }
        }

        public static void Clear()
        {
            Document doc = null;
            bool shouldDetachHooks;
            WeakReference<Document> docRef;
            lock (SyncRoot)
            {
                shouldDetachHooks = _toolChangedHookAttached || _placementMode != PinPlacementMode.None;
                docRef = _placementDocument;
                _pins = Array.Empty<IssuePinEntry>();
                _projectedPins = Array.Empty<ProjectedIssuePin>();
                _selectedIssueId = null;
                _hoveredIssueId = null;
                _placementMode = PinPlacementMode.None;
                _placementTargetIssueId = null;
                _placementPreview = null;
                _restorePinToolAfterPlacement = false;
                _hasPreviousTool = false;
                _placementDocument = null;
            }

            if (shouldDetachHooks)
            {
                if (docRef != null && docRef.TryGetTarget(out Document trackedDoc))
                {
                    doc = trackedDoc;
                }

                DetachPlacementCancelHooks(doc);
            }
        }

        public static PinPlacementMode PlacementMode
        {
            get
            {
                lock (SyncRoot)
                {
                    return _placementMode;
                }
            }
        }

        public static Guid? PlacementTargetIssueId
        {
            get
            {
                lock (SyncRoot)
                {
                    return _placementTargetIssueId;
                }
            }
        }

        public static bool IsPlacingPin => PlacementMode != PinPlacementMode.None;

        public static PinPlacementPreview GetPlacementPreviewSnapshot()
        {
            lock (SyncRoot)
            {
                return _placementPreview;
            }
        }

        public static void SetPlacementPreview(
            double? x,
            double? y,
            double? z,
            string elementName)
        {
            lock (SyncRoot)
            {
                if (_placementMode != PinPlacementMode.None
                    && x.HasValue
                    && y.HasValue
                    && z.HasValue
                    && IsFinitePoint(x.Value, y.Value, z.Value))
                {
                    _placementPreview = new PinPlacementPreview(
                        x.Value,
                        y.Value,
                        z.Value,
                        elementName);
                }
                else
                {
                    _placementPreview = null;
                }
            }
        }

        public static bool BeginPinPlacement(
            Document document,
            PinPlacementMode mode,
            Guid? targetIssueId = null)
        {
            if (document == null
                || document.IsClear
                || document.Tool == null
                || mode == PinPlacementMode.None)
            {
                return false;
            }

            bool wasPinToolActive = IsPinToolActive(document);
            Tool currentTool = Tool.Select;
            bool hasCurrentTool = false;
            if (!wasPinToolActive)
            {
                try
                {
                    currentTool = document.Tool.Value;
                    hasCurrentTool = currentTool != Tool.CustomToolPlugin;
                }
                catch
                {
                    currentTool = Tool.Select;
                    hasCurrentTool = false;
                }
            }

            lock (SyncRoot)
            {
                if (_placementMode == PinPlacementMode.None)
                {
                    _restorePinToolAfterPlacement = wasPinToolActive;
                    _previousTool = currentTool;
                    _hasPreviousTool = hasCurrentTool;
                }

                _isEnabled = true;
                _placementMode = mode;
                _placementTargetIssueId = targetIssueId;
                _placementPreview = null;
                _placementDocument = new WeakReference<Document>(document);
            }

            if (!SetPinToolActive(document, true))
            {
                lock (SyncRoot)
                {
                    _placementMode = PinPlacementMode.None;
                    _placementTargetIssueId = null;
                    _placementPreview = null;
                    _placementDocument = null;
                }

                return false;
            }

            AttachPlacementCancelHooks(document);
            RequestOverlayRedraw(document);
            return true;
        }

        public static void CancelPinPlacement(Document document = null)
        {
            CancelPinPlacement(document, restorePreviousTool: true);
        }

        private static void CancelPinPlacement(Document document, bool restorePreviousTool)
        {
            Document targetDoc = document ?? TryGetPlacementDocument();
            DetachPlacementCancelHooks(targetDoc);

            bool restorePinTool;
            Tool previousTool;
            bool hasPreviousTool;
            lock (SyncRoot)
            {
                if (_placementMode == PinPlacementMode.None)
                {
                    return;
                }

                _placementMode = PinPlacementMode.None;
                _placementTargetIssueId = null;
                _placementPreview = null;
                restorePinTool = _restorePinToolAfterPlacement;
                previousTool = _previousTool;
                hasPreviousTool = _hasPreviousTool;
                _restorePinToolAfterPlacement = false;
                _hasPreviousTool = false;
                _placementDocument = null;
            }

            if (restorePreviousTool)
            {
                RestoreToolAfterPlacement(targetDoc, restorePinTool, previousTool, hasPreviousTool);
            }

            RequestOverlayRedraw(targetDoc);
        }

        public static PinPlacementResult CompletePinPlacement(
            Document document,
            double x,
            double y,
            double z,
            string elementName,
            IEnumerable<IssueElementRef> elementRefs = null)
        {
            if (!IsFinitePoint(x, y, z))
            {
                return null;
            }

            Document targetDoc = document ?? TryGetPlacementDocument();
            DetachPlacementCancelHooks(targetDoc);

            PinPlacementMode mode;
            Guid? targetIssueId;
            bool restorePinTool;
            Tool previousTool;
            bool hasPreviousTool;
            lock (SyncRoot)
            {
                mode = _placementMode;
                targetIssueId = _placementTargetIssueId;
                _placementMode = PinPlacementMode.None;
                _placementTargetIssueId = null;
                _placementPreview = null;
                restorePinTool = _restorePinToolAfterPlacement;
                previousTool = _previousTool;
                hasPreviousTool = _hasPreviousTool;
                _restorePinToolAfterPlacement = false;
                _hasPreviousTool = false;
                _placementDocument = null;
            }

            RestoreToolAfterPlacement(targetDoc, restorePinTool, previousTool, hasPreviousTool);
            RequestOverlayRedraw(targetDoc);

            if (mode == PinPlacementMode.None)
            {
                return null;
            }

            return new PinPlacementResult(mode, targetIssueId, x, y, z, elementName, elementRefs);
        }

        private static Document TryGetPlacementDocument()
        {
            WeakReference<Document> docRef;
            lock (SyncRoot)
            {
                docRef = _placementDocument;
            }

            if (docRef != null && docRef.TryGetTarget(out Document doc) && doc != null && !doc.IsClear)
            {
                return doc;
            }

            try
            {
                Document active = Application.ActiveDocument;
                return active != null && !active.IsClear ? active : null;
            }
            catch
            {
                return null;
            }
        }

        private static void AttachPlacementCancelHooks(Document document)
        {
            if (!_escapeHookAttached)
            {
                try
                {
                    ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;
                    _escapeHookAttached = true;
                }
                catch
                {
                    // Ignore in headless environments without a WPF dispatcher.
                }
            }

            if (!_toolChangedHookAttached && document?.Tool != null)
            {
                try
                {
                    document.Tool.Changed += OnDocumentToolChanged;
                    _toolChangedHookAttached = true;
                }
                catch
                {
                    // Ignore if Tool.Changed is unsupported in current host.
                }
            }
        }

        private static void DetachPlacementCancelHooks(Document document)
        {
            if (_escapeHookAttached)
            {
                try
                {
                    ComponentDispatcher.ThreadPreprocessMessage -= OnThreadPreprocessMessage;
                }
                catch
                {
                }

                _escapeHookAttached = false;
            }

            if (_toolChangedHookAttached)
            {
                try
                {
                    if (document != null && !document.IsClear && document.Tool != null)
                    {
                        document.Tool.Changed -= OnDocumentToolChanged;
                    }
                }
                catch
                {
                }

                _toolChangedHookAttached = false;
            }
        }

        private static void OnThreadPreprocessMessage(ref MSG msg, ref bool handled)
        {
            const int wmKeyDown = 0x0100;
            const int wmSysKeyDown = 0x0104;
            const long vkEscape = 0x1B;

            if ((msg.message == wmKeyDown || msg.message == wmSysKeyDown)
                && (msg.wParam.ToInt64() & 0xFFFF) == vkEscape
                && IsPlacingPin)
            {
                CancelPinPlacement(TryGetPlacementDocument(), restorePreviousTool: true);
                BIMIssueManagerDockPanePlugin.NotifyPinPlacementCancelled();
                handled = true;
            }
        }

        private static void OnDocumentToolChanged(object sender, EventArgs e)
        {
            if (!IsPlacingPin)
            {
                return;
            }

            Document doc = TryGetPlacementDocument();
            if (doc != null && !IsPinToolActive(doc))
            {
                CancelPinPlacement(doc, restorePreviousTool: false);
                BIMIssueManagerDockPanePlugin.NotifyPinPlacementCancelled();
            }
        }

        private static void RestoreToolAfterPlacement(
            Document document,
            bool restorePinTool,
            Tool previousTool,
            bool hasPreviousTool)
        {
            if (document == null || document.IsClear || document.Tool == null)
            {
                return;
            }

            try
            {
                if (restorePinTool)
                {
                    SetPinToolActive(document, true);
                }
                else
                {
                    document.Tool.Set(hasPreviousTool ? previousTool : Tool.Select);
                }
            }
            catch
            {
                // Ignore if document is closing or read-only.
            }
        }

        public static IReadOnlyList<IssuePinEntry> GetPinsSnapshot()
        {
            lock (SyncRoot)
            {
                return _pins;
            }
        }

        public static void SetProjectedPins(IReadOnlyList<ProjectedIssuePin> projectedPins)
        {
            lock (SyncRoot)
            {
                _projectedPins = projectedPins ?? Array.Empty<ProjectedIssuePin>();
            }
        }

        public static IReadOnlyList<ProjectedIssuePin> GetProjectedPinsSnapshot()
        {
            lock (SyncRoot)
            {
                return _projectedPins;
            }
        }

        public static double GetMetersPerUnit(Units units)
        {
            switch (units)
            {
                case Units.Meters:
                    return 1.0;
                case Units.Centimeters:
                    return 0.01;
                case Units.Millimeters:
                    return 0.001;
                case Units.Feet:
                    return 0.3048;
                case Units.Inches:
                    return 0.0254;
                case Units.Yards:
                    return 0.9144;
                case Units.Kilometers:
                    return 1000.0;
                case Units.Miles:
                    return 1609.344;
                case Units.Micrometers:
                    return 1e-6;
                case Units.Mils:
                    return 0.0000254;
                case Units.Microinches:
                    return 2.54e-8;
                default:
                    return 1.0;
            }
        }

        public static double ComputeDistanceMeters(
            double x1,
            double y1,
            double z1,
            double x2,
            double y2,
            double z2,
            Units units)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double dz = z2 - z1;
            double rawDistance = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            return rawDistance * GetMetersPerUnit(units);
        }

        public static IReadOnlyList<IssuePinEntry> FilterByDistance(
            IReadOnlyList<IssuePinEntry> pins,
            double cameraX,
            double cameraY,
            double cameraZ,
            Units units,
            double? maxDistanceMeters)
        {
            if (pins == null || pins.Count == 0)
            {
                return Array.Empty<IssuePinEntry>();
            }

            if (!maxDistanceMeters.HasValue || maxDistanceMeters.Value <= 0 || !IsFinitePoint(cameraX, cameraY, cameraZ))
            {
                return pins;
            }

            double limit = maxDistanceMeters.Value;
            var filtered = new List<IssuePinEntry>(pins.Count);
            for (int i = 0; i < pins.Count; i++)
            {
                IssuePinEntry pin = pins[i];
                double distanceMeters = ComputeDistanceMeters(
                    cameraX,
                    cameraY,
                    cameraZ,
                    pin.X,
                    pin.Y,
                    pin.Z,
                    units);
                if (distanceMeters <= limit)
                {
                    filtered.Add(pin);
                }
            }

            return filtered;
        }

        public static IReadOnlyList<IssuePinEntry> GetVisiblePins(
            double cameraX,
            double cameraY,
            double cameraZ,
            Units units)
        {
            IReadOnlyList<IssuePinEntry> pins;
            bool enabled;
            double? maxDistance;
            lock (SyncRoot)
            {
                enabled = _isEnabled;
                pins = _pins;
                maxDistance = _maxDistanceMeters;
            }

            if (!enabled || pins.Count == 0)
            {
                return Array.Empty<IssuePinEntry>();
            }

            return FilterByDistance(pins, cameraX, cameraY, cameraZ, units, maxDistance);
        }

        public static IReadOnlyList<IssuePinEntry> GetVisiblePins(View view)
        {
            IReadOnlyList<IssuePinEntry> pins;
            bool enabled;
            double? maxDistance;
            lock (SyncRoot)
            {
                enabled = _isEnabled;
                pins = _pins;
                maxDistance = _maxDistanceMeters;
            }

            if (!enabled || pins.Count == 0 || view == null || view.IsDisposed)
            {
                return Array.Empty<IssuePinEntry>();
            }

            if (!maxDistance.HasValue)
            {
                return pins;
            }

            try
            {
                using var viewpoint = view.CreateViewpointCopy();
                if (viewpoint == null || viewpoint.Position == null)
                {
                    return pins;
                }

                Units units = view.Document != null && !view.Document.IsClear
                    ? view.Document.Units
                    : Units.Meters;
                Point3D pos = viewpoint.Position;
                return FilterByDistance(pins, pos.X, pos.Y, pos.Z, units, maxDistance);
            }
            catch
            {
                return pins;
            }
        }

        public static bool TryHitTest(
            IReadOnlyList<ProjectedIssuePin> projectedPins,
            int screenX,
            int screenY,
            double hitRadius,
            out IssuePinEntry hitPin)
        {
            hitPin = null;
            if (projectedPins == null || projectedPins.Count == 0 || hitRadius <= 0)
            {
                return false;
            }

            double scaleMult = 1.0;
            try
            {
                scaleMult = (Loc.GetCurrentSettings()?.GetPinScaleMultiplier()) ?? 1.0;
            }
            catch
            {
                scaleMult = 1.0;
            }

            double effectiveHitRadius = hitRadius * scaleMult;
            double headOffset = PinHeadCenterOffsetY * scaleMult;
            double radiusSquared = effectiveHitRadius * effectiveHitRadius;
            double bestDepth = double.PositiveInfinity;
            double bestDistanceSquared = double.PositiveInfinity;

            for (int i = 0; i < projectedPins.Count; i++)
            {
                ProjectedIssuePin candidate = projectedPins[i];
                if (candidate == null)
                {
                    continue;
                }

                double dx = candidate.ScreenX - screenX;
                double minY = candidate.ScreenY;
                double maxY = candidate.ScreenY + headOffset;
                double clampedY = screenY < minY ? minY : (screenY > maxY ? maxY : screenY);
                double dy = clampedY - screenY;
                double distSq = (dx * dx) + (dy * dy);
                if (distSq > radiusSquared)
                {
                    continue;
                }

                bool closerDepth = candidate.Depth < bestDepth - 1e-6;
                bool sameDepthCloserPixel =
                    Math.Abs(candidate.Depth - bestDepth) <= 1e-6 &&
                    distSq < bestDistanceSquared;
                if (closerDepth || sameDepthCloserPixel || hitPin == null)
                {
                    hitPin = candidate.Pin;
                    bestDepth = candidate.Depth;
                    bestDistanceSquared = distSq;
                }
            }

            return hitPin != null;
        }

        public static bool TryHitTest(
            View view,
            int screenX,
            int screenY,
            double hitRadius,
            out IssuePinEntry hitPin)
        {
            IReadOnlyList<ProjectedIssuePin> cached = GetProjectedPinsSnapshot();
            if (cached.Count > 0 && TryHitTest(cached, screenX, screenY, hitRadius, out hitPin))
            {
                return true;
            }

            if (view == null || view.IsDisposed || !IsEnabled)
            {
                hitPin = null;
                return false;
            }

            IReadOnlyList<IssuePinEntry> visiblePins = GetVisiblePins(view);
            if (visiblePins.Count == 0)
            {
                hitPin = null;
                return false;
            }

            var freshProjected = new List<ProjectedIssuePin>(visiblePins.Count);
            for (int i = 0; i < visiblePins.Count; i++)
            {
                IssuePinEntry pin = visiblePins[i];
                try
                {
                    ProjectionResult proj = view.ProjectPoint(pin.ToPoint3D(), true, true);
                    if (proj != null && IsFinite(proj.X) && IsFinite(proj.Y) && IsFinite(proj.Depth))
                    {
                        freshProjected.Add(new ProjectedIssuePin(pin, proj.X, proj.Y, proj.Depth));
                    }
                }
                catch
                {
                    // Skip unprojectable pin in non-interactive views.
                }
            }

            return TryHitTest(freshProjected, screenX, screenY, hitRadius, out hitPin);
        }

        public static void RotateVector(
            double qx,
            double qy,
            double qz,
            double qw,
            double vx,
            double vy,
            double vz,
            out double rx,
            out double ry,
            out double rz)
        {
            double normSq = (qx * qx) + (qy * qy) + (qz * qz) + (qw * qw);
            if (normSq < 1e-12 || !IsFinite(normSq))
            {
                rx = vx;
                ry = vy;
                rz = vz;
                return;
            }

            double invNorm = 1.0 / Math.Sqrt(normSq);
            qx *= invNorm;
            qy *= invNorm;
            qz *= invNorm;
            qw *= invNorm;

            double dotUV = (qx * vx) + (qy * vy) + (qz * vz);
            double dotUU = (qx * qx) + (qy * qy) + (qz * qz);
            double s2MinusUU = (qw * qw) - dotUU;

            double crossX = (qy * vz) - (qz * vy);
            double crossY = (qz * vx) - (qx * vz);
            double crossZ = (qx * vy) - (qy * vx);

            rx = (2.0 * dotUV * qx) + (s2MinusUU * vx) + (2.0 * qw * crossX);
            ry = (2.0 * dotUV * qy) + (s2MinusUU * vy) + (2.0 * qw * crossY);
            rz = (2.0 * dotUV * qz) + (s2MinusUU * vz) + (2.0 * qw * crossZ);
        }

        public static bool TryComputeCameraForwardFocus(
            double posX,
            double posY,
            double posZ,
            double qx,
            double qy,
            double qz,
            double qw,
            double? focalDistance,
            Units units,
            out double outX,
            out double outY,
            out double outZ)
        {
            outX = 0;
            outY = 0;
            outZ = 0;

            if (!IsFinitePoint(posX, posY, posZ))
            {
                return false;
            }

            // Navisworks Viewpoint base camera orientation looks along -Z.
            RotateVector(qx, qy, qz, qw, 0.0, 0.0, -1.0, out double fx, out double fy, out double fz);
            if (!IsFinitePoint(fx, fy, fz))
            {
                return false;
            }

            double metersPerUnit = GetMetersPerUnit(units);
            double maxReasonableUnits = 1000.0 / metersPerUnit;
            double distance = focalDistance.HasValue &&
                              IsFinite(focalDistance.Value) &&
                              focalDistance.Value > 0.001 &&
                              focalDistance.Value <= maxReasonableUnits
                ? focalDistance.Value
                : (3.0 / metersPerUnit);

            outX = posX + (fx * distance);
            outY = posY + (fy * distance);
            outZ = posZ + (fz * distance);
            return IsFinitePoint(outX, outY, outZ);
        }

        public static bool TryComputeViewpointFocusPoint(
            Viewpoint viewpoint,
            Units units,
            out double outX,
            out double outY,
            out double outZ)
        {
            outX = 0;
            outY = 0;
            outZ = 0;
            if (viewpoint == null || viewpoint.Position == null || viewpoint.Rotation == null)
            {
                return false;
            }

            Point3D pos = viewpoint.Position;
            Rotation3D rot = viewpoint.Rotation;
            double? focal = viewpoint.HasFocalDistance ? viewpoint.FocalDistance : (double?)null;

            return TryComputeCameraForwardFocus(
                pos.X,
                pos.Y,
                pos.Z,
                rot.A,
                rot.B,
                rot.C,
                rot.D,
                focal,
                units,
                out outX,
                out outY,
                out outZ);
        }

        public static bool TryPickViewportSurfaceItem(
            Document document,
            out double x,
            out double y,
            out double z,
            out ModelItem hitItem,
            out string sourceLabel,
            bool useCurrentSelection = true)
        {
            x = 0;
            y = 0;
            z = 0;
            hitItem = null;
            sourceLabel = null;

            if (document == null || document.IsClear)
            {
                return false;
            }

            // Priority 1: Center of currently selected model items
            try
            {
                ModelItemCollection selectedItems = useCurrentSelection ? document.CurrentSelection?.SelectedItems : null;
                if (selectedItems != null && selectedItems.Count > 0)
                {
                    BoundingBox3D bounds = selectedItems.BoundingBox();
                    if (bounds != null && !bounds.IsEmpty && IsFinitePoint(bounds.Center))
                    {
                        x = bounds.Center.X;
                        y = bounds.Center.Y;
                        z = bounds.Center.Z;
                        hitItem = selectedItems[0];
                        sourceLabel = Loc.Text("selected elements", "วัตถุที่เลือก");
                        return true;
                    }
                }
            }
            catch
            {
                // Fall back to viewport center raycast.
            }

            // Priority 2: Raycast surface point at center of active view (with small spiral offsets)
            try
            {
                View view = document.ActiveView;
                if (view != null && !view.IsDisposed && view.Width > 0 && view.Height > 0)
                {
                    int cx = view.Width / 2;
                    int cy = view.Height / 2;
                    int[,] offsets =
                    {
                        { 0, 0 },
                        { 0, -24 },
                        { 0, 24 },
                        { -24, 0 },
                        { 24, 0 },
                        { -48, -32 },
                        { 48, -32 },
                        { -48, 32 },
                        { 48, 32 }
                    };

                    for (int i = 0; i < offsets.GetLength(0); i++)
                    {
                        int px = Math.Max(1, Math.Min(view.Width - 2, cx + offsets[i, 0]));
                        int py = Math.Max(1, Math.Min(view.Height - 2, cy + offsets[i, 1]));
                        PickItemResult pick = view.PickItemFromPoint(px, py);
                        if (pick?.Point != null && IsFinitePoint(pick.Point))
                        {
                            x = pick.Point.X;
                            y = pick.Point.Y;
                            z = pick.Point.Z;
                            hitItem = pick.ModelItem;
                            sourceLabel = Loc.Text("viewport target", "จุดเป้าหมายกลางหน้าจอ");
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Fall back to camera focal point.
            }

            // Priority 3: Active camera focus point
            try
            {
                using var viewpoint = document.ActiveView != null && !document.ActiveView.IsDisposed
                    ? document.ActiveView.CreateViewpointCopy()
                    : document.CurrentViewpoint?.ToViewpoint();
                if (TryComputeViewpointFocusPoint(viewpoint, document.Units, out x, out y, out z))
                {
                    sourceLabel = Loc.Text("camera focus", "จุดโฟกัสของกล้อง");
                    return true;
                }
            }
            catch
            {
                // Ignore read failure.
            }

            return false;
        }

        public static bool TryCaptureManualPinPoint(
            Document document,
            out double x,
            out double y,
            out double z,
            out string sourceLabel)
        {
            return TryPickViewportSurfaceItem(document, out x, out y, out z, out _, out sourceLabel);
        }

        public static void RequestOverlayRedraw(Document document)
        {
            try
            {
                View view = document?.ActiveView;
                if (view != null && !view.IsDisposed)
                {
                    view.RequestDelayedRedraw(ViewRedrawRequests.OverlayRender);
                }
            }
            catch
            {
                // Ignore if document is headless or closing.
            }
        }

        public static bool IsPinToolActive(Document document)
        {
            try
            {
                return document != null &&
                       !document.IsClear &&
                       string.Equals(
                           document.Tool?.CustomToolPluginId,
                           PinToolPluginId,
                           StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        public static bool SetPinToolActive(Document document, bool active)
        {
            if (document == null || document.IsClear || document.Tool == null)
            {
                return false;
            }

            try
            {
                if (!active)
                {
                    if (IsPinToolActive(document))
                    {
                        document.Tool.Set(Tool.Select);
                    }

                    return true;
                }

                PluginRecord record = Application.Plugins.FindPlugin(PinToolPluginId);
                if (record is ToolPluginRecord toolRecord)
                {
                    ToolPlugin plugin = toolRecord.LoadPlugin();
                    if (plugin != null)
                    {
                        document.Tool.SetCustomToolPlugin(plugin);
                        return true;
                    }
                }
            }
            catch
            {
                // Ignore plugin activation errors in non-interactive sessions.
            }

            return false;
        }

        public static bool IsFinitePoint(Point3D point)
        {
            return point != null && IsFinitePoint(point.X, point.Y, point.Z);
        }

        public static bool IsFinitePoint(double x, double y, double z)
        {
            return IsFinite(x) && IsFinite(y) && IsFinite(z);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
