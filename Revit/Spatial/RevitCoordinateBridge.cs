using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;
using BIMIssueManager.AddIn.Revit.Events;
using BIMIssueManager.AddIn.Revit.Pushpins;

namespace BIMIssueManager.AddIn.Revit.Spatial
{
    /// <summary>
    /// Bridges Issue spatial coordinates, Element IDs, 3D Pushpins, and camera/snapshot APIs into Revit.
    /// </summary>
    internal sealed class RevitCoordinateBridge : IHostViewerBridge
    {
        public const string IssueViewName = "BIM Issue View";
        private const string LegacyIssueViewName = "{BIM Issue View}";

        private readonly RevitAsyncCommandQueue _queue;
        private readonly RevitPushpinContextServer _pushpinServer = new RevitPushpinContextServer();
        private readonly Dictionary<string, List<ElementId>> _lastHighlightedByDoc = new Dictionary<string, List<ElementId>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SpatialBoundingBox3D?> _cachedModelExtentsByDoc = new Dictionary<string, SpatialBoundingBox3D?>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SpatialPoint3D?> _calibratedRawToInternalDeltaByDoc = new Dictionary<string, SpatialPoint3D?>(StringComparer.OrdinalIgnoreCase);

        private volatile bool _hasActiveDocument;
        private volatile string _activeDocKey = string.Empty;
        private volatile string _activeDocName = string.Empty;
        private CoordinateSystemMode _activeCoordinateMode = CoordinateSystemMode.Shared;
        private readonly object _pushpinUpdateGate = new object();
        private (string DocumentKey, List<Issue> Issues, Guid? SelectedIssueId)? _pendingPushpinUpdate;

        public RevitCoordinateBridge(RevitAsyncCommandQueue queue)
        {
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
            try
            {
                _pushpinServer.IsEnabled = Loc.GetCurrentSettings().DefaultShowPushpins;
            }
            catch
            {
                _pushpinServer.IsEnabled = true;
            }
        }

        public bool IsHostAvailable => _hasActiveDocument;
        public string ActiveDocumentKey => _activeDocKey;
        public string ActiveDocumentName => _activeDocName;
        public CoordinateSystemMode ActiveCoordinateMode
        {
            get => _activeCoordinateMode;
            set => _activeCoordinateMode = value;
        }
        public bool PushpinsVisible
        {
            get => _pushpinServer.IsEnabled;
            set => _pushpinServer.IsEnabled = value;
        }
        public bool LastActiveViewWasRealistic { get; private set; }

        public void RegisterPushpinServer()
        {
            _pushpinServer.Register();
        }

        public void UnregisterPushpinServer()
        {
            _pushpinServer.Unregister();
        }

        public void UpdateActiveDocument(Document doc)
        {
            if (doc == null || doc.IsFamilyDocument)
            {
                _cachedModelExtentsByDoc.Remove(_activeDocKey);
                _calibratedRawToInternalDeltaByDoc.Remove(_activeDocKey);
                _lastHighlightedByDoc.Remove(_activeDocKey);
                _pushpinServer.SetMarkers(Array.Empty<PushpinMarker3D>());
                _hasActiveDocument = false;
                _activeDocKey = string.Empty;
                _activeDocName = doc?.Title ?? string.Empty;
                return;
            }

            _hasActiveDocument = true;
            _activeDocKey = string.IsNullOrWhiteSpace(doc.PathName) ? (doc.Title ?? string.Empty) : doc.PathName;
            _activeDocName = string.IsNullOrWhiteSpace(doc.PathName)
                ? (doc.Title ?? string.Empty)
                : System.IO.Path.GetFileName(doc.PathName);
        }

        public void JumpToIssue(Issue issue, JumpToIssueOptions options = null, Action<HostJumpResult> onCompleted = null)
        {
            if (issue == null)
            {
                onCompleted?.Invoke(new HostJumpResult(false, 0, 0, false, "No issue selected."));
                return;
            }

            var opts = options ?? new JumpToIssueOptions();
            var targetKey = _activeDocKey;
            _queue.Enqueue(uiApp =>
            {
                var doc = uiApp?.ActiveUIDocument?.Document;
                if (doc == null || !string.Equals(targetKey, GetDocCacheKey(doc), StringComparison.OrdinalIgnoreCase))
                    return;
                var result = ExecuteJumpToIssue(uiApp, issue, opts);
                onCompleted?.Invoke(result);
            });
        }

        public void ClearActiveSectionBox(Action<HostJumpResult> onCompleted = null)
        {
            _queue.Enqueue(uiApp =>
            {
                var result = ExecuteClearActiveSectionBox(uiApp);
                onCompleted?.Invoke(result);
            });
        }

        public void SelectElementIds(IReadOnlyList<IssueElementRef> elementRefs, Action<int> onCompleted = null)
        {
            if (elementRefs == null || elementRefs.Count == 0)
            {
                onCompleted?.Invoke(0);
                return;
            }

            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    onCompleted?.Invoke(0);
                    return;
                }

                var located = RevitElementLocator.LocateElements(uidoc.Document, elementRefs);
                var hostIds = located
                    .Where(x => !x.IsLinked && x.Element != null)
                    .Select(x => x.Element.Id)
                    .Distinct()
                    .ToList();

                if (hostIds.Count > 0)
                {
                    uidoc.Selection.SetElementIds(hostIds);
                    try
                    {
                        uidoc.ShowElements(hostIds);
                    }
                    catch
                    {
                    }
                }

                onCompleted?.Invoke(located.Count);
            });
        }

        private HostJumpResult ExecuteJumpToIssue(UIApplication uiApp, Issue issue, JumpToIssueOptions opts)
        {
            var uidoc = uiApp?.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null)
            {
                return new HostJumpResult(false, 0, 0, false, "Open a Revit project model before jumping to an issue.");
            }

            if (doc.IsFamilyDocument)
            {
                return new HostJumpResult(false, 0, 0, false, "Switch from a Family document to a Revit Project (.rvt) view.");
            }

            if (doc.IsReadOnly)
            {
                return new HostJumpResult(false, 0, 0, false, "Active Revit document is read-only.");
            }

            var located = RevitElementLocator.LocateElements(doc, issue.ElementRefs);
            var hostIds = located.Where(x => !x.IsLinked && x.Element != null).Select(x => x.Element.Id).Distinct().ToList();
            var linkCount = located.Count(x => x.IsLinked);
            var elementBounds = RevitElementLocator.CombineWorldBoundingBoxes(located);

            var modelExtents = GetModelExtentsInternalFeet(doc);
            _pushpinServer.SetModelExtents(modelExtents);
            var hasResolvedPin = TryResolveBestPinInternalFeet(
                doc,
                issue,
                elementBounds,
                modelExtents,
                out var resolvedPinFeet,
                out var winningTransform,
                out var applyWinningTransform,
                out var coordLabel);

            var halfMeters = opts.SectionBoxPaddingMeters > 0.25 ? opts.SectionBoxPaddingMeters : 3.0;
            var halfFeet = RevitCoordinateMath.MetersToFeet(halfMeters);
            var fitPadFeet = RevitCoordinateMath.MetersToFeet(0.5);

            BoundingBoxXYZ targetSectionBox = null;
            var usedPinFallback = false;

            if (opts.FitMatchedElementsBounds && elementBounds != null)
            {
                targetSectionBox = new BoundingBoxXYZ
                {
                    Min = new XYZ(
                        elementBounds.Min.X - fitPadFeet,
                        elementBounds.Min.Y - fitPadFeet,
                        elementBounds.Min.Z - fitPadFeet),
                    Max = new XYZ(
                        elementBounds.Max.X + fitPadFeet,
                        elementBounds.Max.Y + fitPadFeet,
                        elementBounds.Max.Z + fitPadFeet)
                };
            }
            else if (hasResolvedPin)
            {
                usedPinFallback = hostIds.Count == 0 && linkCount == 0;
                targetSectionBox = new BoundingBoxXYZ
                {
                    Min = new XYZ(
                        resolvedPinFeet.X - halfFeet,
                        resolvedPinFeet.Y - halfFeet,
                        resolvedPinFeet.Z - halfFeet),
                    Max = new XYZ(
                        resolvedPinFeet.X + halfFeet,
                        resolvedPinFeet.Y + halfFeet,
                        resolvedPinFeet.Z + halfFeet)
                };
            }
            else if (elementBounds != null)
            {
                targetSectionBox = new BoundingBoxXYZ
                {
                    Min = new XYZ(
                        elementBounds.Min.X - halfFeet,
                        elementBounds.Min.Y - fitPadFeet,
                        elementBounds.Min.Z - halfFeet),
                    Max = new XYZ(
                        elementBounds.Max.X + halfFeet,
                        elementBounds.Max.Y + halfFeet,
                        elementBounds.Max.Z + halfFeet)
                };
            }

            // Fix Y-min padding when elementBounds fallback was used without pin: keep uniform halfFeet.
            if (!opts.FitMatchedElementsBounds && !hasResolvedPin && elementBounds != null && targetSectionBox != null)
            {
                targetSectionBox.Min = new XYZ(
                    elementBounds.Min.X - halfFeet,
                    elementBounds.Min.Y - halfFeet,
                    elementBounds.Min.Z - halfFeet);
            }

            View3D issueView = null;
            var finalSectionBoxActive = false;
            try
            {
                using (var tx = new Transaction(
                    doc,
                    opts.SectionBoxMode == HostSectionBoxMode.Apply
                        ? "BIM Issue Manager: Apply Section Box"
                        : "BIM Issue Manager: Zoom to Issue"))
                {
                    tx.Start();

                    issueView = ResolveTarget3DView(uidoc, doc, opts.UseActive3DViewIfAvailable);
                    if (issueView == null)
                    {
                        tx.RollBack();
                        return new HostJumpResult(false, hostIds.Count, linkCount, usedPinFallback, "Could not create or find a Revit 3D view.");
                    }

                    if (string.Equals(issueView.Name, IssueViewName, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if (IsRealisticDisplayStyle(issueView.DisplayStyle))
                            {
                                issueView.DisplayStyle = DisplayStyle.ShadingWithEdges;
                            }
                        }
                        catch
                        {
                        }
                    }

                    if (opts.SectionBoxMode == HostSectionBoxMode.Apply && targetSectionBox != null)
                    {
                        if (!TrySetViewSectionBox(issueView, active: true, box: targetSectionBox))
                        {
                            var fallbackView = EnsureOrGetIssue3DView(doc);
                            if (fallbackView != null && fallbackView.Id != issueView.Id)
                            {
                                issueView = fallbackView;
                                TrySetViewSectionBox(issueView, active: true, box: targetSectionBox);
                            }
                        }
                    }
                    else if (opts.SectionBoxMode == HostSectionBoxMode.Clear && issueView.IsSectionBoxActive)
                    {
                        if (!TrySetViewSectionBox(issueView, active: false, box: null))
                        {
                            var fallbackView = EnsureOrGetIssue3DView(doc);
                            if (fallbackView != null && fallbackView.Id != issueView.Id)
                            {
                                issueView = fallbackView;
                                TrySetViewSectionBox(issueView, active: false, box: null);
                            }
                        }
                    }

                    if (opts.ApplyHighlightOverrides)
                    {
                        var docKey = GetDocCacheKey(doc);
                        _lastHighlightedByDoc.TryGetValue(docKey, out var previousIds);
                        RevitElementLocator.ApplyViewHighlightOverrides(doc, issueView, previousIds, hostIds);
                        _lastHighlightedByDoc[docKey] = hostIds;
                    }

                    XYZ targetPt = null;
                    if (hasResolvedPin)
                    {
                        targetPt = new XYZ(resolvedPinFeet.X, resolvedPinFeet.Y, resolvedPinFeet.Z);
                    }
                    else if (targetSectionBox != null)
                    {
                        targetPt = new XYZ(
                            0.5 * (targetSectionBox.Min.X + targetSectionBox.Max.X),
                            0.5 * (targetSectionBox.Min.Y + targetSectionBox.Max.Y),
                            0.5 * (targetSectionBox.Min.Z + targetSectionBox.Max.Z));
                    }

                    var dist = Math.Max(16.0, halfFeet * 2.8);
                    if (issue.CameraPose != null
                        && RevitCoordinateMath.TryOrthogonalizeCameraAxes(issue.CameraPose, winningTransform, applyWinningTransform, out var camBasis))
                    {
                        try
                        {
                            var eyePoint = targetPt != null
                                ? new XYZ(
                                    targetPt.X - (camBasis.Forward.X * dist),
                                    targetPt.Y - (camBasis.Forward.Y * dist),
                                    targetPt.Z - (camBasis.Forward.Z * dist))
                                : new XYZ(camBasis.EyeFeet.X, camBasis.EyeFeet.Y, camBasis.EyeFeet.Z);

                            var orientation = new ViewOrientation3D(
                                eyePoint,
                                new XYZ(camBasis.Up.X, camBasis.Up.Y, camBasis.Up.Z),
                                new XYZ(camBasis.Forward.X, camBasis.Forward.Y, camBasis.Forward.Z));
                            issueView.SetOrientation(orientation);
                        }
                        catch
                        {
                            // Keep default isometric orientation if perspective constraints reject the imported vector.
                        }
                    }
                    else if (targetPt != null)
                    {
                        try
                        {
                            const double fVal = 0.5773502691896258;
                            var forward = new XYZ(-fVal, fVal, -fVal);
                            var up = new XYZ(-0.4082482904638631, 0.4082482904638631, 0.8164965809277261);
                            var eyePoint = new XYZ(
                                targetPt.X - (forward.X * dist),
                                targetPt.Y - (forward.Y * dist),
                                targetPt.Z - (forward.Z * dist));
                            issueView.SetOrientation(new ViewOrientation3D(eyePoint, up, forward));
                        }
                        catch
                        {
                        }
                    }

                    finalSectionBoxActive = issueView.IsSectionBoxActive;
                    tx.Commit();
                }

                if (hasResolvedPin && _pushpinServer.IsEnabled)
                {
                    EnsureSelectedMarkerPositionInServer(issue, resolvedPinFeet);
                }

                if (opts.SwitchToIssue3DView && issueView != null && uidoc.ActiveView?.Id != issueView.Id)
                {
                    uidoc.ActiveView = issueView;
                }

                if (opts.SelectMatchedElements && hostIds.Count > 0)
                {
                    uidoc.Selection.SetElementIds(hostIds);
                }
                else
                {
                    uidoc.Selection.SetElementIds(Array.Empty<ElementId>());
                }

                if (targetSectionBox != null && issueView != null)
                {
                    var uiViews = uidoc.GetOpenUIViews();
                    try
                    {
                        var activeUiView = uiViews.FirstOrDefault(v => v.ViewId == issueView.Id);
                        if (opts.SectionBoxMode == HostSectionBoxMode.Apply && finalSectionBoxActive)
                        {
                            // Do NOT call uidoc.ShowElements(hostIds) over a Pin-Centered Section Box
                            // so large floors/beams/pipes never pull the zoom out past the cropped box.
                            try
                            {
                                activeUiView?.ZoomToFit();
                            }
                            catch
                            {
                                if (activeUiView != null)
                                    ZoomToViewAlignedBounds(activeUiView, issueView, targetSectionBox);
                            }
                        }
                        else
                        {
                            // Zoom 3D only (Keep or Clear Section Box): frame target zone directly.
                            try
                            {
                                if (activeUiView != null)
                                {
                                    ZoomToViewAlignedBounds(activeUiView, issueView, targetSectionBox);
                                }
                                else if (opts.SelectMatchedElements && hostIds.Count > 0)
                                {
                                    uidoc.ShowElements(hostIds);
                                }
                            }
                            catch
                            {
                                if (opts.SelectMatchedElements && hostIds.Count > 0)
                                {
                                    try { uidoc.ShowElements(hostIds); } catch { }
                                }
                            }
                        }

                    }
                    finally
                    {
                        foreach (var view in uiViews)
                            view.Dispose();
                    }

                    try
                    {
                        uidoc.RefreshActiveView();
                    }
                    catch
                    {
                    }
                }
                else if (opts.SelectMatchedElements && hostIds.Count > 0)
                {
                    uidoc.ShowElements(hostIds);
                }

                if (targetSectionBox == null && hostIds.Count == 0 && linkCount == 0)
                {
                    return new HostJumpResult(
                        false,
                        0,
                        0,
                        false,
                        "Issue has no Element IDs, 3D Pin, or Camera coordinates yet.",
                        finalSectionBoxActive);
                }

                string actionVerb;
                if (opts.SectionBoxMode == HostSectionBoxMode.Apply && finalSectionBoxActive)
                {
                    actionVerb = opts.FitMatchedElementsBounds && elementBounds != null
                        ? $"Section Box (Fit Elements) on '{issueView.Name}'"
                        : $"Section Box (±{halfMeters:0.#} m) on '{issueView.Name}'";
                }
                else if (opts.SectionBoxMode == HostSectionBoxMode.Keep)
                {
                    actionVerb = $"Zoomed in '{issueView.Name}'" + (finalSectionBoxActive ? " (kept Section Box)" : string.Empty);
                }
                else
                {
                    actionVerb = $"Zoomed in '{issueView.Name}'" + (finalSectionBoxActive ? string.Empty : " (Section Box off)");
                }

                string msg;
                if (hostIds.Count > 0 || linkCount > 0)
                {
                    msg = $"{actionVerb} · Matched {hostIds.Count} host + {linkCount} link element(s).";
                }
                else if (issue.ElementRefs != null && issue.ElementRefs.Count > 0)
                {
                    var distinctModels = issue.ElementRefs
                        .Where(r => r != null && !string.IsNullOrWhiteSpace(r.SourceModelFile))
                        .Select(r => Path.GetFileNameWithoutExtension(r.SourceModelFile))
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(2)
                        .ToList();
                    msg = distinctModels.Count > 0
                        ? $"Element is in '{string.Join(", ", distinctModels)}' — {actionVerb} ({coordLabel})."
                        : $"Element ID not found in active model — {actionVerb} ({coordLabel}).";
                }
                else
                {
                    msg = $"{actionVerb} ({coordLabel}).";
                }

                return new HostJumpResult(true, hostIds.Count, linkCount, usedPinFallback, msg, finalSectionBoxActive);
            }
            catch (Exception ex)
            {
                return new HostJumpResult(false, hostIds.Count, linkCount, usedPinFallback, ex.Message, finalSectionBoxActive);
            }
        }

        private HostJumpResult ExecuteClearActiveSectionBox(UIApplication uiApp)
        {
            var uidoc = uiApp?.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null)
            {
                return new HostJumpResult(false, 0, 0, false, "Open a Revit project model before clearing Section Box.");
            }

            if (doc.IsFamilyDocument || doc.IsReadOnly)
            {
                return new HostJumpResult(false, 0, 0, false, "Active Revit project is read-only or not a project document.");
            }

            try
            {
                View3D targetView = FindExistingIssue3DView(doc);
                if (targetView == null && uidoc.ActiveView is View3D active3d && !active3d.IsTemplate && !active3d.IsPerspective)
                {
                    targetView = active3d;
                }

                if (targetView == null)
                {
                    return new HostJumpResult(true, 0, 0, false, "No active Section Box in BIM Issue View.", isSectionBoxActive: false);
                }

                var wasActive = targetView.IsSectionBoxActive;
                if (wasActive)
                {
                    using (var tx = new Transaction(doc, "BIM Issue Manager: Clear Section Box"))
                    {
                        tx.Start();
                        TrySetViewSectionBox(targetView, active: false, box: null);
                        tx.Commit();
                    }
                }

                if (uidoc.ActiveView?.Id != targetView.Id)
                {
                    try
                    {
                        uidoc.ActiveView = targetView;
                    }
                    catch
                    {
                    }
                }

                if (wasActive)
                {
                    try
                    {
                        uidoc.RefreshActiveView();
                    }
                    catch
                    {
                    }
                }

                var stillActive = targetView.IsSectionBoxActive;
                var msg = stillActive
                    ? $"Could not turn off Section Box on '{targetView.Name}' (check View Template)."
                    : $"Section Box turned off in '{targetView.Name}'.";
                return new HostJumpResult(!stillActive, 0, 0, false, msg, isSectionBoxActive: stillActive);
            }
            catch (Exception ex)
            {
                return new HostJumpResult(false, 0, 0, false, ex.Message);
            }
        }

        private static bool TrySetViewSectionBox(View3D view, bool active, BoundingBoxXYZ box)
        {
            if (view == null || view.IsTemplate || view.IsPerspective)
            {
                return false;
            }

            try
            {
                view.IsSectionBoxActive = active;
                if (active && box != null)
                {
                    view.SetSectionBox(box);
                }

                return view.IsSectionBoxActive == active;
            }
            catch
            {
                return false;
            }
        }

        private static View3D ResolveTarget3DView(UIDocument uidoc, Document doc, bool useActive3DViewIfAvailable)
        {
            if (useActive3DViewIfAvailable
                && uidoc?.ActiveView is View3D active3d
                && !active3d.IsTemplate
                && !active3d.IsPerspective
                && !active3d.IsLocked)
            {
                return active3d;
            }

            return EnsureOrGetIssue3DView(doc);
        }

        private static View3D FindExistingIssue3DView(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate
                    && (string.Equals(v.Name, IssueViewName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v.Name, LegacyIssueViewName, StringComparison.OrdinalIgnoreCase)));
        }

        private CoordinateSystemMode DetermineCoordinateMode(Issue issue)
        {
            // Always honor the active Revit model's configured coordinate mode (Shared vs Project Internal)
            // so switching mode in OneDrive Folder... immediately affects Zoom 3D and 3D pushpins for all issues.
            return _activeCoordinateMode;
        }

        private static AffineTransform3D ToAffine(Transform t)
        {
            if (t == null)
            {
                return AffineTransform3D.Identity;
            }

            return new AffineTransform3D(
                new SpatialPoint3D(t.Origin.X, t.Origin.Y, t.Origin.Z),
                new SpatialPoint3D(t.BasisX.X, t.BasisX.Y, t.BasisX.Z),
                new SpatialPoint3D(t.BasisY.X, t.BasisY.Y, t.BasisY.Z),
                new SpatialPoint3D(t.BasisZ.X, t.BasisZ.Y, t.BasisZ.Z));
        }

        private static void GetSharedTransforms(
            Document doc,
            out AffineTransform3D directSharedToInternal,
            out AffineTransform3D inverseFallback)
        {
            directSharedToInternal = AffineTransform3D.Identity;
            inverseFallback = AffineTransform3D.Identity;
            try
            {
                var location = doc?.ActiveProjectLocation;
                if (location == null)
                {
                    return;
                }

                var t = location.GetTotalTransform();
                if (t == null)
                {
                    return;
                }

                // In Revit API, ProjectLocation.GetTotalTransform() converts Shared -> Internal directly.
                directSharedToInternal = ToAffine(t);
                inverseFallback = ToAffine(t.Inverse);
            }
            catch
            {
            }
        }

        private static bool IsPointNearBoundingBox(SpatialPoint3D pt, XYZ min, XYZ max, double marginFeet)
        {
            if (!pt.IsFinite || min == null || max == null)
            {
                return false;
            }

            return pt.X >= min.X - marginFeet && pt.X <= max.X + marginFeet
                && pt.Y >= min.Y - marginFeet && pt.Y <= max.Y + marginFeet
                && pt.Z >= min.Z - marginFeet && pt.Z <= max.Z + marginFeet;
        }

        private static bool IsPointNearExtents(SpatialPoint3D pt, SpatialBoundingBox3D extents)
        {
            if (!pt.IsFinite || !extents.Min.IsFinite || !extents.Max.IsFinite)
            {
                return false;
            }

            const double xyMarginFeet = 100.0;
            const double zMarginFeet = 150.0;
            return pt.X >= extents.Min.X - xyMarginFeet && pt.X <= extents.Max.X + xyMarginFeet
                && pt.Y >= extents.Min.Y - xyMarginFeet && pt.Y <= extents.Max.Y + xyMarginFeet
                && pt.Z >= extents.Min.Z - zMarginFeet && pt.Z <= extents.Max.Z + zMarginFeet;
        }

        private bool TryResolveBestPinInternalFeet(
            Document doc,
            Issue issue,
            BoundingBoxXYZ matchedElementBounds,
            SpatialBoundingBox3D? modelExtents,
            out SpatialPoint3D resolvedPinFeet,
            out AffineTransform3D winningTransform,
            out bool applyWinningTransform,
            out string coordLabel,
            (AffineTransform3D Direct, AffineTransform3D Inverse)? cachedTransforms = null)
        {
            var mode = DetermineCoordinateMode(issue);
            AffineTransform3D directShared;
            AffineTransform3D inverseShared;
            if (cachedTransforms.HasValue)
            {
                directShared = cachedTransforms.Value.Direct;
                inverseShared = cachedTransforms.Value.Inverse;
            }
            else
            {
                GetSharedTransforms(doc, out directShared, out inverseShared);
            }

            var candidates = mode == CoordinateSystemMode.Shared
                ? new (AffineTransform3D Transform, bool Apply, string Label)[]
                {
                    (directShared, true, "Shared"),
                    (AffineTransform3D.Identity, false, "Internal · auto-matched"),
                    (inverseShared, true, "Shared-Inv · auto-matched")
                }
                : new (AffineTransform3D Transform, bool Apply, string Label)[]
                {
                    (AffineTransform3D.Identity, false, "Internal"),
                    (directShared, true, "Shared · auto-matched"),
                    (inverseShared, true, "Shared-Inv · auto-matched")
                };

            var hasCenterMeters = RevitCoordinateMath.TryComputeIssueTargetCenterMeters(issue, out var centerMeters);
            var rawFeet = hasCenterMeters
                ? RevitCoordinateMath.MetersToFeet(centerMeters.X, centerMeters.Y, centerMeters.Z)
                : default;

            if (matchedElementBounds != null)
            {
                if (hasCenterMeters && rawFeet.IsFinite)
                {
                    for (var i = 0; i < candidates.Length; i++)
                    {
                        var cand = candidates[i];
                        var pt = cand.Apply ? RevitCoordinateMath.TransformPoint3D(cand.Transform, rawFeet) : rawFeet;
                        if (IsPointNearBoundingBox(pt, matchedElementBounds.Min, matchedElementBounds.Max, 15.0))
                        {
                            resolvedPinFeet = pt;
                            winningTransform = cand.Transform;
                            applyWinningTransform = cand.Apply;
                            coordLabel = cand.Label;
                            return true;
                        }
                    }

                    // Fallback when NWC was manually translated in Navisworks: anchor onto matched Revit element
                    // and cache the translation delta so cross-discipline pins can calibrate from this model.
                    resolvedPinFeet = new SpatialPoint3D(
                        0.5 * (matchedElementBounds.Min.X + matchedElementBounds.Max.X),
                        0.5 * (matchedElementBounds.Min.Y + matchedElementBounds.Max.Y),
                        matchedElementBounds.Max.Z);
                    _calibratedRawToInternalDeltaByDoc[GetDocCacheKey(doc)] = resolvedPinFeet.Subtract(rawFeet);
                    winningTransform = candidates[0].Transform;
                    applyWinningTransform = candidates[0].Apply;
                    coordLabel = candidates[0].Label;
                    return true;
                }

                resolvedPinFeet = new SpatialPoint3D(
                    0.5 * (matchedElementBounds.Min.X + matchedElementBounds.Max.X),
                    0.5 * (matchedElementBounds.Min.Y + matchedElementBounds.Max.Y),
                    matchedElementBounds.Max.Z);
                winningTransform = candidates[0].Transform;
                applyWinningTransform = candidates[0].Apply;
                coordLabel = candidates[0].Label;
                return true;
            }

            if (!hasCenterMeters || !rawFeet.IsFinite)
            {
                resolvedPinFeet = default;
                winningTransform = candidates[0].Transform;
                applyWinningTransform = candidates[0].Apply;
                coordLabel = candidates[0].Label;
                return false;
            }

            if (modelExtents.HasValue)
            {
                for (var i = 0; i < candidates.Length; i++)
                {
                    var cand = candidates[i];
                    var pt = cand.Apply ? RevitCoordinateMath.TransformPoint3D(cand.Transform, rawFeet) : rawFeet;
                    if (IsPointNearExtents(pt, modelExtents.Value))
                    {
                        resolvedPinFeet = pt;
                        winningTransform = cand.Transform;
                        applyWinningTransform = cand.Apply;
                        coordLabel = cand.Label;
                        return true;
                    }
                }

                if (_calibratedRawToInternalDeltaByDoc.TryGetValue(GetDocCacheKey(doc), out var calDelta)
                    && calDelta.HasValue)
                {
                    var calPt = rawFeet.Add(calDelta.Value);
                    if (IsPointNearExtents(calPt, modelExtents.Value))
                    {
                        resolvedPinFeet = calPt;
                        winningTransform = new AffineTransform3D(
                            calDelta.Value,
                            new SpatialPoint3D(1.0, 0.0, 0.0),
                            new SpatialPoint3D(0.0, 1.0, 0.0),
                            new SpatialPoint3D(0.0, 0.0, 1.0));
                        applyWinningTransform = true;
                        coordLabel = "Calibrated";
                        return true;
                    }
                }
            }

            var fallbackCand = candidates[0];
            resolvedPinFeet = fallbackCand.Apply
                ? RevitCoordinateMath.TransformPoint3D(fallbackCand.Transform, rawFeet)
                : rawFeet;
            winningTransform = fallbackCand.Transform;
            applyWinningTransform = fallbackCand.Apply;
            coordLabel = fallbackCand.Label;
            return resolvedPinFeet.IsFinite;
        }

        private void EnsureSelectedMarkerPositionInServer(Issue issue, SpatialPoint3D resolvedPinFeet)
        {
            if (issue == null || !resolvedPinFeet.IsFinite)
            {
                return;
            }

            var current = _pushpinServer.GetMarkersSnapshot();
            var updated = new List<PushpinMarker3D>(current.Count + 1);
            var replaced = false;

            for (var i = 0; i < current.Count; i++)
            {
                var m = current[i];
                if (m.IssueId == issue.Id)
                {
                    updated.Add(new PushpinMarker3D(
                        issue.Id,
                        issue.DisplayId,
                        issue.Status,
                        issue.Priority,
                        resolvedPinFeet,
                        true));
                    replaced = true;
                }
                else
                {
                    updated.Add(new PushpinMarker3D(
                        m.IssueId,
                        m.DisplayId,
                        m.Status,
                        m.Priority,
                        m.PositionFeet,
                        false));
                }
            }

            if (!replaced)
            {
                updated.Add(new PushpinMarker3D(
                    issue.Id,
                    issue.DisplayId,
                    issue.Status,
                    issue.Priority,
                    resolvedPinFeet,
                    true));
            }

            _pushpinServer.SetMarkers(updated);
        }

        private static View3D EnsureOrGetIssue3DView(Document doc)
        {
            var existing = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate
                    && (string.Equals(v.Name, IssueViewName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v.Name, LegacyIssueViewName, StringComparison.OrdinalIgnoreCase)));
            if (existing != null)
            {
                return existing;
            }

            var viewType = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional);
            if (viewType == null)
            {
                return null;
            }

            var created = View3D.CreateIsometric(doc, viewType.Id);
            if (created != null)
            {
                try
                {
                    created.Name = IssueViewName;
                }
                catch
                {
                }

                try
                {
                    created.DisplayStyle = DisplayStyle.ShadingWithEdges;
                }
                catch
                {
                }
            }

            return created;
        }

        private static BoundingBoxXYZ ExpandContextSectionBox(SpatialBoundingBox3D rawBox, SpatialPoint3D? pinFeet)
        {
            const double minContextHalfXYFeet = 14.8; // ~4.5 m so surrounding columns/beams/slabs stay visible
            const double minContextDownZFeet = 10.0;
            const double minContextUpZFeet = 14.8;

            var midX = 0.5 * (rawBox.Min.X + rawBox.Max.X);
            var midY = 0.5 * (rawBox.Min.Y + rawBox.Max.Y);
            var midZ = 0.5 * (rawBox.Min.Z + rawBox.Max.Z);

            var minX = Math.Min(rawBox.Min.X, midX - minContextHalfXYFeet);
            var maxX = Math.Max(rawBox.Max.X, midX + minContextHalfXYFeet);
            var minY = Math.Min(rawBox.Min.Y, midY - minContextHalfXYFeet);
            var maxY = Math.Max(rawBox.Max.Y, midY + minContextHalfXYFeet);
            var minZ = Math.Min(rawBox.Min.Z, midZ - minContextDownZFeet);
            var maxZ = Math.Max(rawBox.Max.Z, midZ + minContextUpZFeet);

            if (pinFeet.HasValue && pinFeet.Value.IsFinite && Math.Abs(pinFeet.Value.Z - maxZ) < 40.0)
            {
                maxZ = Math.Max(maxZ, pinFeet.Value.Z + 4.5);
            }

            return new BoundingBoxXYZ
            {
                Min = new XYZ(minX, minY, minZ),
                Max = new XYZ(maxX, maxY, maxZ)
            };
        }

        private static void ZoomToViewAlignedBounds(UIView uiView, View3D view, BoundingBoxXYZ box)
        {
            var right = view.RightDirection.Normalize();
            var up = view.UpDirection.Normalize();
            var transform = box.Transform;
            var center = transform.OfPoint(box.Min.Add(box.Max).Multiply(0.5));
            var width = 0.0;
            var height = 0.0;
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new XYZ((corner & 1) == 0 ? box.Min.X : box.Max.X,
                    (corner & 2) == 0 ? box.Min.Y : box.Max.Y,
                    (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
                var offset = transform.OfPoint(point).Subtract(center);
                width = Math.Max(width, Math.Abs(offset.DotProduct(right)));
                height = Math.Max(height, Math.Abs(offset.DotProduct(up)));
            }

            var diagonal = right.Multiply(Math.Max(width, 0.1)).Add(up.Multiply(Math.Max(height, 0.1)));
            uiView.ZoomAndCenterRectangle(center.Subtract(diagonal), center.Add(diagonal));
        }

        private SpatialBoundingBox3D? GetModelExtentsInternalFeet(Document doc)
        {
            if (doc == null)
            {
                return null;
            }

            var docKey = GetDocCacheKey(doc);
            if (_cachedModelExtentsByDoc.TryGetValue(docKey, out var cached) && cached.HasValue)
            {
                return cached;
            }

            try
            {
                var categories = new List<BuiltInCategory>
                {
                    BuiltInCategory.OST_StructuralColumns,
                    BuiltInCategory.OST_StructuralFraming,
                    BuiltInCategory.OST_StructuralFoundation,
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_Walls,
                    BuiltInCategory.OST_Roofs,
                    BuiltInCategory.OST_Grids,
                    BuiltInCategory.OST_RvtLinks,
                    BuiltInCategory.OST_PipeCurves,
                    BuiltInCategory.OST_DuctCurves,
                    BuiltInCategory.OST_MechanicalEquipment,
                    BuiltInCategory.OST_PlumbingFixtures
                };

                var filter = new ElementMulticategoryFilter(categories);
                var minX = double.PositiveInfinity;
                var minY = double.PositiveInfinity;
                var minZ = double.PositiveInfinity;
                var maxX = double.NegativeInfinity;
                var maxY = double.NegativeInfinity;
                var maxZ = double.NegativeInfinity;
                var foundAny = false;

                using var collector = new FilteredElementCollector(doc);
                foreach (var elem in collector.WherePasses(filter).WhereElementIsNotElementType())
                {
                    using var box = elem?.get_BoundingBox(null);
                    if (box == null)
                    {
                        continue;
                    }

                    foundAny = true;
                    if (box.Min.X < minX) minX = box.Min.X;
                    if (box.Min.Y < minY) minY = box.Min.Y;
                    if (box.Min.Z < minZ) minZ = box.Min.Z;
                    if (box.Max.X > maxX) maxX = box.Max.X;
                    if (box.Max.Y > maxY) maxY = box.Max.Y;
                    if (box.Max.Z > maxZ) maxZ = box.Max.Z;

                }

                if (!foundAny)
                {
                    return null;
                }

                var result = new SpatialBoundingBox3D(
                    new SpatialPoint3D(minX, minY, minZ),
                    new SpatialPoint3D(maxX, maxY, maxZ));
                _cachedModelExtentsByDoc[docKey] = result;
                return result;
            }
            catch
            {
                return null;
            }
        }

        private static string GetDocCacheKey(Document doc)
        {
            return !string.IsNullOrWhiteSpace(doc.PathName) ? doc.PathName : (doc.Title ?? "untitled");
        }

        public void UpdatePushpins(IReadOnlyList<Issue> visibleIssues, Guid? selectedIssueId)
        {
            var issuesCopy = visibleIssues != null ? visibleIssues.ToList() : new List<Issue>();
            lock (_pushpinUpdateGate)
            {
                var alreadyQueued = _pendingPushpinUpdate.HasValue;
                _pendingPushpinUpdate = (_activeDocKey, issuesCopy, selectedIssueId);
                if (alreadyQueued)
                    return;
            }

            try
            {
                _queue.Enqueue(DrainPendingPushpinUpdates);
            }
            catch
            {
                lock (_pushpinUpdateGate)
                {
                    _pendingPushpinUpdate = null;
                }
                throw;
            }
        }

        private void DrainPendingPushpinUpdates(UIApplication uiApp)
        {
            while (true)
            {
                (string DocumentKey, List<Issue> Issues, Guid? SelectedIssueId) update;
                lock (_pushpinUpdateGate)
                {
                    if (!_pendingPushpinUpdate.HasValue)
                    {
                        return;
                    }

                    update = _pendingPushpinUpdate.Value;
                    _pendingPushpinUpdate = null;
                }

                try
                {
                    ApplyPushpinUpdate(uiApp, update.DocumentKey, update.Issues, update.SelectedIssueId);
                }
                catch
                {
                }
            }
        }

        private void ApplyPushpinUpdate(UIApplication uiApp, string documentKey, List<Issue> issuesCopy, Guid? selectedIssueId)
        {
            var uidoc = uiApp?.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument)
            {
                _pushpinServer.SetMarkers(Array.Empty<PushpinMarker3D>());
                return;
            }
            if (!string.Equals(documentKey, GetDocCacheKey(doc), StringComparison.OrdinalIgnoreCase))
                return;

            var modelExtents = GetModelExtentsInternalFeet(doc);
            _pushpinServer.SetModelExtents(modelExtents);
            var matchedPass = new List<(Issue Issue, BoundingBoxXYZ Bounds)>(issuesCopy.Count);
            var unmatchedPass = new List<Issue>(issuesCopy.Count);
            var links = RevitElementLocator.CollectLinks(doc);

            foreach (var issue in issuesCopy)
            {
                if (issue == null)
                {
                    continue;
                }

                var located = RevitElementLocator.LocateElements(doc, issue.ElementRefs, links);
                var bounds = RevitElementLocator.CombineWorldBoundingBoxes(located);
                if (bounds != null)
                {
                    matchedPass.Add((issue, bounds));
                }
                else
                {
                    unmatchedPass.Add(issue);
                }
            }

            var markers = new List<PushpinMarker3D>(issuesCopy.Count);
            GetSharedTransforms(doc, out var sharedDirect, out var sharedInverse);
            var cachedTransforms = (sharedDirect, sharedInverse);

            // Pass 1: Issues matching active model elements (also populates calibration delta if needed)
            foreach (var item in matchedPass)
            {
                if (!TryResolveBestPinInternalFeet(
                    doc,
                    item.Issue,
                    item.Bounds,
                    modelExtents,
                    out var pinFeet,
                    out _,
                    out _,
                    out _,
                    cachedTransforms))
                {
                    continue;
                }

                markers.Add(new PushpinMarker3D(
                    item.Issue.Id,
                    item.Issue.DisplayId,
                    item.Issue.Status,
                    item.Issue.Priority,
                    pinFeet,
                    selectedIssueId.HasValue && item.Issue.Id == selectedIssueId.Value));
            }

            // Pass 2: Cross-discipline / pin-only issues
            foreach (var issue in unmatchedPass)
            {
                if (!TryResolveBestPinInternalFeet(
                    doc,
                    issue,
                    null,
                    modelExtents,
                    out var pinFeet,
                    out _,
                    out _,
                    out _,
                    cachedTransforms))
                {
                    continue;
                }

                markers.Add(new PushpinMarker3D(
                    issue.Id,
                    issue.DisplayId,
                    issue.Status,
                    issue.Priority,
                    pinFeet,
                    selectedIssueId.HasValue && issue.Id == selectedIssueId.Value));
            }

            _pushpinServer.SetMarkers(markers);
            try
            {
                LastActiveViewWasRealistic = uidoc.ActiveView is View3D activeV3d
                    && IsRealisticDisplayStyle(activeV3d.DisplayStyle);
            }
            catch
            {
                LastActiveViewWasRealistic = false;
            }

            try
            {
                uidoc.RefreshActiveView();
            }
            catch
            {
            }
        }

        public void SetPushpinsEnabled(bool enabled, Action<bool> onCompleted = null)
        {
            _pushpinServer.IsEnabled = enabled;
            _queue.Enqueue(uiApp =>
            {
                try
                {
                    var uidoc = uiApp?.ActiveUIDocument;
                    LastActiveViewWasRealistic = uidoc?.ActiveView is View3D activeV3d
                        && IsRealisticDisplayStyle(activeV3d.DisplayStyle);
                    uidoc?.RefreshActiveView();
                }
                catch
                {
                }

                onCompleted?.Invoke(_pushpinServer.IsEnabled);
            });
        }

        private static bool IsRealisticDisplayStyle(DisplayStyle style)
        {
            return style == DisplayStyle.Realistic || style == DisplayStyle.RealisticWithEdges;
        }

        public void PickPushpinInViewport(Action<HostPinPickResult> onIssuePicked)
        {
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    onIssuePicked?.Invoke(new HostPinPickResult(null));
                    return;
                }

                if (!_pushpinServer.IsEnabled)
                {
                    _pushpinServer.IsEnabled = true;
                    try
                    {
                        uidoc.RefreshActiveView();
                    }
                    catch
                    {
                    }
                }

                try
                {
                    var prompt = Loc.Get("Revit.PickPinStatusPrompt");
                    var view = uidoc.ActiveView as View3D;
                    var picked = view != null && !view.IsPerspective
                        ? PickOnViewPlaneOrElement(uidoc, view, prompt)
                        : uidoc.Selection.PickObject(ObjectType.PointOnElement, prompt)?.GlobalPoint;
                    var matchId = picked == null ? null : FindPushpinAtPick(uidoc.ActiveView, picked);
                    onIssuePicked?.Invoke(new HostPinPickResult(matchId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    onIssuePicked?.Invoke(new HostPinPickResult(null, canceled: true));
                }
                catch
                {
                    onIssuePicked?.Invoke(new HostPinPickResult(null));
                }
            });
        }

        private static XYZ PickOnViewPlaneOrElement(UIDocument uidoc, View3D view, string prompt)
        {
            var doc = uidoc.Document;
            using (var group = new TransactionGroup(doc, "BIM Issue Manager Pick Pin"))
            {
                try
                {
                    if (group.Start() == TransactionStatus.Started)
                    {
                        using var transaction = new Transaction(doc, "Set temporary pick plane");
                        if (transaction.Start() == TransactionStatus.Started)
                        {
                            var orientation = view.GetOrientation();
                            var origin = orientation.EyePosition.Add(orientation.ForwardDirection.Multiply(10));
                            using var plane = Plane.CreateByNormalAndOrigin(orientation.ForwardDirection, origin);
                            view.SketchPlane = SketchPlane.Create(doc, plane);
                            if (transaction.Commit() == TransactionStatus.Committed)
                                return uidoc.Selection.PickPoint(ObjectSnapTypes.None, prompt);
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
                finally
                {
                    if (group.GetStatus() == TransactionStatus.Started)
                        group.RollBack();
                }
            }

            return uidoc.Selection.PickObject(ObjectType.PointOnElement, prompt)?.GlobalPoint;
        }

        private Guid? FindPushpinAtPick(View view, XYZ point)
        {
            var view3D = view as View3D;
            var eye = view3D?.IsPerspective == true ? view3D.GetOrientation().EyePosition : null;
            var origin = eye ?? point;
            var direction = (eye == null ? view.ViewDirection.Negate() : point.Subtract(eye)).Normalize();
            var settings = Loc.GetCurrentSettings();
            var up = settings.PinBillboardFaceCamera ? view.UpDirection.Normalize() : XYZ.BasisZ;
            var scale = settings.GetPinScaleMultiplier();
            var bestDistance = 0.45 * scale;
            Guid? match = null;
            foreach (var marker in _pushpinServer.GetMarkersSnapshot())
            {
                var anchor = new XYZ(marker.PositionFeet.X, marker.PositionFeet.Y, marker.PositionFeet.Z);
                var offset = anchor.Subtract(origin);
                var depth = offset.DotProduct(direction);
                if (eye != null && depth <= 0)
                    continue;
                var across = offset.Subtract(direction.Multiply(depth));
                var projectedUp = up.Subtract(direction.Multiply(up.DotProduct(direction)));
                var upLengthSq = projectedUp.DotProduct(projectedUp);
                var rise = upLengthSq > 1e-8 ? Math.Max(0, Math.Min(0.85 * scale, -across.DotProduct(projectedUp) / upLengthSq)) : 0;
                var distance = across.Add(projectedUp.Multiply(rise)).GetLength();
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    match = marker.IssueId;
                }
            }
            return match;
        }

        public void CaptureActiveViewSnapshot(Action<string, string> onCapturedTempPngPath)
        {
            var targetKey = _activeDocKey;
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                var doc = uidoc?.Document;
                if (doc != null && !string.Equals(targetKey, GetDocCacheKey(doc), StringComparison.OrdinalIgnoreCase))
                {
                    onCapturedTempPngPath?.Invoke(null, null);
                    return;
                }
                if (doc == null || uidoc.ActiveView == null)
                {
                    onCapturedTempPngPath?.Invoke(null, "Open a Revit 3D view before capturing a snapshot.");
                    return;
                }

                var tempDir = Path.Combine(Path.GetTempPath(), "BIMIssueSnap_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tempDir);
                    var basePath = Path.Combine(tempDir, "snapshot");
                    var options = new ImageExportOptions
                    {
                        FilePath = basePath,
                        ZoomType = ZoomFitType.FitToPage,
                        PixelSize = 1600,
                        HLRandWFViewsFileType = ImageFileType.PNG,
                        ShadowViewsFileType = ImageFileType.PNG,
                        ImageResolution = ImageResolution.DPI_150,
                        ExportRange = ExportRange.CurrentView
                    };

                    doc.ExportImage(options);

                    var png = Directory.GetFiles(tempDir, "*.png").FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(png) || !File.Exists(png))
                    {
                        onCapturedTempPngPath?.Invoke(null, "Revit did not produce a snapshot image file.");
                        return;
                    }

                    onCapturedTempPngPath?.Invoke(png, null);
                }
                catch (Exception ex)
                {
                    onCapturedTempPngPath?.Invoke(null, ex.Message);
                }
            });
        }

        public void CaptureNewIssueContext(Action<HostNewIssueContext> onCompleted)
        {
            CaptureNewIssueContext(HostNewIssueCaptureMode.SmartAuto, onCompleted);
        }

        public void CaptureNewIssueContext(HostNewIssueCaptureMode mode, Action<HostNewIssueContext> onCompleted)
        {
            var targetKey = _activeDocKey;
            var activeMode = _activeCoordinateMode;
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                var doc = uidoc?.Document;
                if (doc == null || doc.IsFamilyDocument)
                {
                    onCompleted?.Invoke(new HostNewIssueContext
                    {
                        Succeeded = false,
                        Message = "Open a Revit project model before creating a new issue."
                    });
                    return;
                }

                if (!string.IsNullOrWhiteSpace(targetKey)
                    && !string.Equals(targetKey, GetDocCacheKey(doc), StringComparison.OrdinalIgnoreCase))
                {
                    onCompleted?.Invoke(new HostNewIssueContext
                    {
                        Succeeded = false,
                        Message = "Active Revit document changed."
                    });
                    return;
                }

                var effectiveMode = mode;
                if (effectiveMode == HostNewIssueCaptureMode.SmartAuto)
                {
                    var hasSelection = false;
                    var selRefsCheck = uidoc.Selection?.GetReferences();
                    if (selRefsCheck != null)
                    {
                        foreach (var r in selRefsCheck)
                        {
                            if (r != null && r.LinkedElementId != ElementId.InvalidElementId)
                            {
                                hasSelection = true;
                                break;
                            }
                        }
                    }

                    if (!hasSelection)
                    {
                        var selIdsCheck = uidoc.Selection?.GetElementIds();
                        if (selIdsCheck != null)
                        {
                            foreach (var eid in selIdsCheck)
                            {
                                var elem = doc.GetElement(eid);
                                if (elem != null && !(elem is RevitLinkInstance))
                                {
                                    hasSelection = true;
                                    break;
                                }
                            }
                        }
                    }

                    effectiveMode = hasSelection
                        ? HostNewIssueCaptureMode.FromSelection
                        : (uidoc.ActiveView is View3D
                            ? HostNewIssueCaptureMode.PickPin
                            : HostNewIssueCaptureMode.DirectForm);
                }

                var ctx = new HostNewIssueContext
                {
                    Succeeded = true,
                    CaptureModeUsed = effectiveMode,
                    CoordinateMode = activeMode
                };

                try
                {
                    var docFileName = string.IsNullOrWhiteSpace(doc.PathName)
                        ? (doc.Title ?? string.Empty)
                        : Path.GetFileName(doc.PathName);
                    var refs = new List<IssueElementRef>();
                    var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
                    double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
                    var hasBounds = false;
                    string firstLevel = null;

                    void AccumulateBox(BoundingBoxXYZ box)
                    {
                        if (box == null || box.Min == null || box.Max == null)
                        {
                            return;
                        }

                        var corners = new[]
                        {
                            new XYZ(box.Min.X, box.Min.Y, box.Min.Z),
                            new XYZ(box.Min.X, box.Min.Y, box.Max.Z),
                            new XYZ(box.Min.X, box.Max.Y, box.Min.Z),
                            new XYZ(box.Min.X, box.Max.Y, box.Max.Z),
                            new XYZ(box.Max.X, box.Min.Y, box.Min.Z),
                            new XYZ(box.Max.X, box.Min.Y, box.Max.Z),
                            new XYZ(box.Max.X, box.Max.Y, box.Min.Z),
                            new XYZ(box.Max.X, box.Max.Y, box.Max.Z)
                        };

                        var t = box.Transform ?? Transform.Identity;
                        foreach (var corner in corners)
                        {
                            var w = t.OfPoint(corner);
                            if (w.X < minX) minX = w.X;
                            if (w.Y < minY) minY = w.Y;
                            if (w.Z < minZ) minZ = w.Z;
                            if (w.X > maxX) maxX = w.X;
                            if (w.Y > maxY) maxY = w.Y;
                            if (w.Z > maxZ) maxZ = w.Z;
                            hasBounds = true;
                        }
                    }

                    void TryAddLinkRef(Reference r)
                    {
                        var linkInst = doc.GetElement(r.ElementId) as RevitLinkInstance;
                        var linkDoc = linkInst?.GetLinkDocument();
                        var linkElem = linkDoc?.GetElement(r.LinkedElementId);
                        if (linkElem == null)
                        {
                            return;
                        }

                        var linkFile = string.IsNullOrWhiteSpace(linkDoc.PathName)
                            ? (linkDoc.Title ?? string.Empty)
                            : Path.GetFileName(linkDoc.PathName);
                        var key = "LINK:" + linkFile + ":" + linkElem.Id.Value;
                        if (seenKeys.Add(key))
                        {
                            refs.Add(new IssueElementRef
                            {
                                RevitElementId = linkElem.Id.Value,
                                RevitUniqueId = linkElem.UniqueId ?? string.Empty,
                                CategoryName = linkElem.Category?.Name ?? string.Empty,
                                ElementName = linkElem.Name ?? string.Empty,
                                SourceModelFile = linkFile
                            });
                        }

                        var box = linkElem.get_BoundingBox(null);
                        if (box != null)
                        {
                            var linkTx = linkInst.GetTotalTransform() ?? Transform.Identity;
                            AccumulateBox(new BoundingBoxXYZ
                            {
                                Min = box.Min,
                                Max = box.Max,
                                Transform = linkTx.Multiply(box.Transform ?? Transform.Identity)
                            });
                        }

                        if (string.IsNullOrWhiteSpace(firstLevel) && linkElem.LevelId != ElementId.InvalidElementId)
                        {
                            firstLevel = (linkDoc.GetElement(linkElem.LevelId) as Level)?.Name;
                        }
                    }

                    void TryAddHostElement(Element elem)
                    {
                        if (elem == null || elem is RevitLinkInstance)
                        {
                            return;
                        }

                        var key = "HOST:" + docFileName + ":" + elem.Id.Value;
                        if (seenKeys.Add(key))
                        {
                            refs.Add(new IssueElementRef
                            {
                                RevitElementId = elem.Id.Value,
                                RevitUniqueId = elem.UniqueId ?? string.Empty,
                                CategoryName = elem.Category?.Name ?? string.Empty,
                                ElementName = elem.Name ?? string.Empty,
                                SourceModelFile = docFileName
                            });
                        }

                        AccumulateBox(elem.get_BoundingBox(null));
                        if (string.IsNullOrWhiteSpace(firstLevel) && elem.LevelId != ElementId.InvalidElementId)
                        {
                            firstLevel = (doc.GetElement(elem.LevelId) as Level)?.Name;
                        }
                    }

                    XYZ pickedInternalPoint = null;
                    if (effectiveMode == HostNewIssueCaptureMode.PickPin)
                    {
                        Reference pickedRef;
                        try
                        {
                            pickedRef = uidoc.Selection.PickObject(
                                ObjectType.PointOnElement,
                                Loc.Get("RevitNew.PickPinStatusPrompt"));
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            onCompleted?.Invoke(new HostNewIssueContext
                            {
                                Succeeded = false,
                                Canceled = true,
                                CaptureModeUsed = HostNewIssueCaptureMode.PickPin
                            });
                            return;
                        }

                        if (pickedRef == null)
                        {
                            onCompleted?.Invoke(new HostNewIssueContext
                            {
                                Succeeded = false,
                                Canceled = true,
                                CaptureModeUsed = HostNewIssueCaptureMode.PickPin
                            });
                            return;
                        }

                        pickedInternalPoint = pickedRef.GlobalPoint;
                        if (pickedRef.LinkedElementId != ElementId.InvalidElementId)
                        {
                            TryAddLinkRef(pickedRef);
                        }
                        else if (pickedRef.ElementId != ElementId.InvalidElementId)
                        {
                            TryAddHostElement(doc.GetElement(pickedRef.ElementId));
                        }
                    }
                    else if (effectiveMode == HostNewIssueCaptureMode.FromSelection)
                    {
                        // Collect selected references (both host & linked elements).
                        var selRefs = uidoc.Selection?.GetReferences();
                        if (selRefs != null)
                        {
                            foreach (var r in selRefs)
                            {
                                if (r != null && r.LinkedElementId != ElementId.InvalidElementId)
                                {
                                    TryAddLinkRef(r);
                                }
                            }
                        }

                        // Collect direct host element selection.
                        var selIds = uidoc.Selection?.GetElementIds();
                        if (selIds != null)
                        {
                            foreach (var eid in selIds)
                            {
                                TryAddHostElement(doc.GetElement(eid));
                            }
                        }
                    }

                    ctx.ElementRefs = refs;
                    ctx.SuggestedLevel = firstLevel ?? (uidoc.ActiveView?.GenLevel?.Name ?? string.Empty);

                    XYZ centerInternal;
                    if (pickedInternalPoint != null)
                    {
                        centerInternal = pickedInternalPoint;
                    }
                    else if (hasBounds)
                    {
                        centerInternal = new XYZ((minX + maxX) * 0.5, (minY + maxY) * 0.5, (minZ + maxZ) * 0.5);
                    }
                    else if (uidoc.ActiveView is View3D v3dTarget)
                    {
                        var ori = v3dTarget.GetOrientation();
                        centerInternal = ori.EyePosition.Add(ori.ForwardDirection.Multiply(15.0));
                    }
                    else
                    {
                        centerInternal = XYZ.Zero;
                    }

                    GetSharedTransforms(doc, out _, out var internalToShared);
                    var centerSpatial = new SpatialPoint3D(centerInternal.X, centerInternal.Y, centerInternal.Z);
                    var pinFeet = activeMode == CoordinateSystemMode.Shared
                        ? RevitCoordinateMath.TransformPoint3D(internalToShared, centerSpatial)
                        : centerSpatial;
                    if (pinFeet.IsFinite)
                    {
                        ctx.PinX = pinFeet.X;
                        ctx.PinY = pinFeet.Y;
                        ctx.PinZ = pinFeet.Z;
                        ctx.PinMetersX = RevitCoordinateMath.FeetToMeters(pinFeet.X);
                        ctx.PinMetersY = RevitCoordinateMath.FeetToMeters(pinFeet.Y);
                        ctx.PinMetersZ = RevitCoordinateMath.FeetToMeters(pinFeet.Z);
                    }

                    if (uidoc.ActiveView is View3D v3d)
                    {
                        var ori = v3d.GetOrientation();
                        var eyeSpatial = new SpatialPoint3D(ori.EyePosition.X, ori.EyePosition.Y, ori.EyePosition.Z);
                        var fwdSpatial = new SpatialPoint3D(ori.ForwardDirection.X, ori.ForwardDirection.Y, ori.ForwardDirection.Z);
                        var upSpatial = new SpatialPoint3D(ori.UpDirection.X, ori.UpDirection.Y, ori.UpDirection.Z);
                        var posFeet = activeMode == CoordinateSystemMode.Shared
                            ? RevitCoordinateMath.TransformPoint3D(internalToShared, eyeSpatial)
                            : eyeSpatial;
                        var dirNorm = activeMode == CoordinateSystemMode.Shared
                            ? RevitCoordinateMath.TransformVector3D(internalToShared, fwdSpatial)
                            : fwdSpatial;
                        var upNorm = activeMode == CoordinateSystemMode.Shared
                            ? RevitCoordinateMath.TransformVector3D(internalToShared, upSpatial)
                            : upSpatial;

                        if (posFeet.IsFinite && dirNorm.TryNormalize(out var dirUnit) && upNorm.TryNormalize(out var upUnit))
                        {
                            ctx.CameraPose = new IssueCameraPose
                            {
                                IsPerspective = v3d.IsPerspective,
                                PosX = RevitCoordinateMath.FeetToMeters(posFeet.X),
                                PosY = RevitCoordinateMath.FeetToMeters(posFeet.Y),
                                PosZ = RevitCoordinateMath.FeetToMeters(posFeet.Z),
                                DirX = dirUnit.X,
                                DirY = dirUnit.Y,
                                DirZ = dirUnit.Z,
                                UpX = upUnit.X,
                                UpY = upUnit.Y,
                                UpZ = upUnit.Z,
                                FieldOfViewDegrees = 45.0,
                                ViewToWorldScale = 1.0
                            };
                        }
                    }

                    if (uidoc.ActiveView != null && uidoc.ActiveView is View3D)
                    {
                        var tempDir = Path.Combine(Path.GetTempPath(), "BIMIssueSnap_" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(tempDir);
                        var basePath = Path.Combine(tempDir, "snapshot");
                        var options = new ImageExportOptions
                        {
                            FilePath = basePath,
                            ZoomType = ZoomFitType.FitToPage,
                            PixelSize = 1280,
                            HLRandWFViewsFileType = ImageFileType.PNG,
                            ShadowViewsFileType = ImageFileType.PNG,
                            ImageResolution = ImageResolution.DPI_150,
                            ExportRange = ExportRange.CurrentView
                        };
                        doc.ExportImage(options);
                        var png = Directory.GetFiles(tempDir, "*.png").FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(png) && File.Exists(png))
                        {
                            ctx.SnapshotPngPath = png;
                            ctx.SnapshotTempDir = tempDir;
                        }
                    }
                }
                catch (Exception ex)
                {
                    ctx.Message = ex.Message;
                }

                onCompleted?.Invoke(ctx);
            });
        }
    }
}
