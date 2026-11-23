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

        private volatile bool _hasActiveDocument;
        private volatile string _activeDocKey = string.Empty;
        private volatile string _activeDocName = string.Empty;
        private CoordinateSystemMode _activeCoordinateMode = CoordinateSystemMode.Shared;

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
            _queue.Enqueue(uiApp =>
            {
                var result = ExecuteJumpToIssue(uiApp, issue, opts);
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

            var coordMode = DetermineCoordinateMode(issue);
            var applySharedTransform = coordMode == CoordinateSystemMode.Shared;
            var affine = GetSharedToInternalAffine(doc);

            BoundingBoxXYZ targetSectionBox = null;
            var usedPinFallback = false;

            if (elementBounds != null)
            {
                var padFeet = Math.Max(3.0, RevitCoordinateMath.MetersToFeet(1.0));
                targetSectionBox = new BoundingBoxXYZ
                {
                    Min = new XYZ(elementBounds.Min.X - padFeet, elementBounds.Min.Y - padFeet, elementBounds.Min.Z - padFeet),
                    Max = new XYZ(elementBounds.Max.X + padFeet, elementBounds.Max.Y + padFeet, elementBounds.Max.Z + padFeet)
                };
            }
            else if (issue.CameraPose != null
                && issue.CameraPose.HasSectionBox
                && RevitCoordinateMath.TryTransformMetersBoxToInternalFeetAabb(
                    issue.CameraPose.SectionBoxMinX.Value,
                    issue.CameraPose.SectionBoxMinY.Value,
                    issue.CameraPose.SectionBoxMinZ.Value,
                    issue.CameraPose.SectionBoxMaxX.Value,
                    issue.CameraPose.SectionBoxMaxY.Value,
                    issue.CameraPose.SectionBoxMaxZ.Value,
                    affine,
                    applySharedTransform,
                    out var camSectionBox))
            {
                usedPinFallback = true;
                targetSectionBox = new BoundingBoxXYZ
                {
                    Min = new XYZ(camSectionBox.Min.X, camSectionBox.Min.Y, camSectionBox.Min.Z),
                    Max = new XYZ(camSectionBox.Max.X, camSectionBox.Max.Y, camSectionBox.Max.Z)
                };
            }
            else if (RevitCoordinateMath.TryComputeIssueTargetCenterMeters(issue, out var centerMeters))
            {
                var halfExtent = opts.SectionBoxPaddingMeters > 0.25 ? opts.SectionBoxPaddingMeters : 2.5;
                if (RevitCoordinateMath.TryTransformMetersBoxToInternalFeetAabb(
                    centerMeters.X - halfExtent,
                    centerMeters.Y - halfExtent,
                    centerMeters.Z - halfExtent,
                    centerMeters.X + halfExtent,
                    centerMeters.Y + halfExtent,
                    centerMeters.Z + halfExtent,
                    affine,
                    applySharedTransform,
                    out var internalBox))
                {
                    usedPinFallback = true;
                    targetSectionBox = new BoundingBoxXYZ
                    {
                        Min = new XYZ(internalBox.Min.X, internalBox.Min.Y, internalBox.Min.Z),
                        Max = new XYZ(internalBox.Max.X, internalBox.Max.Y, internalBox.Max.Z)
                    };
                }
            }

            View3D issueView = null;
            try
            {
                using (var tx = new Transaction(doc, "BIM Issue Manager: Zoom to Issue"))
                {
                    tx.Start();

                    issueView = EnsureOrGetIssue3DView(doc);
                    if (issueView == null)
                    {
                        tx.RollBack();
                        return new HostJumpResult(false, hostIds.Count, linkCount, usedPinFallback, "Could not create or find a Revit 3D view.");
                    }

                    if (targetSectionBox != null)
                    {
                        issueView.IsSectionBoxActive = true;
                        issueView.SetSectionBox(targetSectionBox);
                    }

                    if (opts.ApplyHighlightOverrides)
                    {
                        var docKey = GetDocCacheKey(doc);
                        _lastHighlightedByDoc.TryGetValue(docKey, out var previousIds);
                        RevitElementLocator.ApplyViewHighlightOverrides(doc, issueView, previousIds, hostIds);
                        _lastHighlightedByDoc[docKey] = hostIds;
                    }

                    if (issue.CameraPose != null
                        && RevitCoordinateMath.TryOrthogonalizeCameraAxes(issue.CameraPose, affine, applySharedTransform, out var camBasis))
                    {
                        try
                        {
                            XYZ eyePoint;
                            if (elementBounds != null)
                            {
                                // Anchor the camera onto the real matched Revit element so viewing direction matches
                                // Navisworks even when NWC/Revit origins are offset.
                                var midX = 0.5 * (elementBounds.Min.X + elementBounds.Max.X);
                                var midY = 0.5 * (elementBounds.Min.Y + elementBounds.Max.Y);
                                var midZ = 0.5 * (elementBounds.Min.Z + elementBounds.Max.Z);
                                var diag = Math.Sqrt(
                                    Math.Pow(elementBounds.Max.X - elementBounds.Min.X, 2)
                                    + Math.Pow(elementBounds.Max.Y - elementBounds.Min.Y, 2)
                                    + Math.Pow(elementBounds.Max.Z - elementBounds.Min.Z, 2));
                                var dist = Math.Max(12.0, diag * 1.5);
                                eyePoint = new XYZ(
                                    midX - (camBasis.Forward.X * dist),
                                    midY - (camBasis.Forward.Y * dist),
                                    midZ - (camBasis.Forward.Z * dist));
                            }
                            else
                            {
                                eyePoint = new XYZ(camBasis.EyeFeet.X, camBasis.EyeFeet.Y, camBasis.EyeFeet.Z);
                            }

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

                    tx.Commit();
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
                    if (opts.SelectMatchedElements && hostIds.Count > 0)
                    {
                        try
                        {
                            uidoc.ShowElements(hostIds);
                        }
                        catch
                        {
                        }
                    }

                    var activeUiView = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == issueView.Id);
                    try
                    {
                        activeUiView?.ZoomToFit();
                    }
                    catch
                    {
                        activeUiView?.ZoomAndCenterRectangle(targetSectionBox.Min, targetSectionBox.Max);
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
                        "Issue has no Element IDs, 3D Pin, or Camera coordinates yet.");
                }

                string msg;
                if (hostIds.Count > 0 || linkCount > 0)
                {
                    msg = $"Matched {hostIds.Count} host + {linkCount} link element(s).";
                }
                else if (issue.ElementRefs != null && issue.ElementRefs.Count > 0)
                {
                    msg = $"Element ID not found in active model — zoomed to 3D coordinates ({coordMode}).";
                }
                else
                {
                    msg = $"Zoomed to 3D Section Box ({coordMode}).";
                }

                return new HostJumpResult(true, hostIds.Count, linkCount, usedPinFallback, msg);
            }
            catch (Exception ex)
            {
                return new HostJumpResult(false, hostIds.Count, linkCount, usedPinFallback, ex.Message);
            }
        }

        private CoordinateSystemMode DetermineCoordinateMode(Issue issue)
        {
            // Always honor the active Revit model's configured coordinate mode (Shared vs Project Internal)
            // so switching mode in OneDrive Folder... immediately affects Zoom 3D and 3D pushpins for all issues.
            return _activeCoordinateMode;
        }

        private static AffineTransform3D GetSharedToInternalAffine(Document doc)
        {
            try
            {
                var location = doc.ActiveProjectLocation;
                if (location == null)
                {
                    return AffineTransform3D.Identity;
                }

                var sharedToInternal = location.GetTotalTransform().Inverse;
                return new AffineTransform3D(
                    new SpatialPoint3D(sharedToInternal.Origin.X, sharedToInternal.Origin.Y, sharedToInternal.Origin.Z),
                    new SpatialPoint3D(sharedToInternal.BasisX.X, sharedToInternal.BasisX.Y, sharedToInternal.BasisX.Z),
                    new SpatialPoint3D(sharedToInternal.BasisY.X, sharedToInternal.BasisY.Y, sharedToInternal.BasisY.Z),
                    new SpatialPoint3D(sharedToInternal.BasisZ.X, sharedToInternal.BasisZ.Y, sharedToInternal.BasisZ.Z));
            }
            catch
            {
                return AffineTransform3D.Identity;
            }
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
            }

            return created;
        }

        private static string GetDocCacheKey(Document doc)
        {
            return !string.IsNullOrWhiteSpace(doc.PathName) ? doc.PathName : (doc.Title ?? "untitled");
        }

        public void UpdatePushpins(IReadOnlyList<Issue> visibleIssues, Guid? selectedIssueId)
        {
            var issuesCopy = visibleIssues != null ? visibleIssues.ToList() : new List<Issue>();
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                var doc = uidoc?.Document;
                if (doc == null || doc.IsFamilyDocument)
                {
                    _pushpinServer.SetMarkers(Array.Empty<PushpinMarker3D>());
                    return;
                }

                var affine = GetSharedToInternalAffine(doc);
                var markers = new List<PushpinMarker3D>(issuesCopy.Count);

                foreach (var issue in issuesCopy)
                {
                    if (issue == null)
                    {
                        continue;
                    }

                    var mode = DetermineCoordinateMode(issue);
                    var applyShared = mode == CoordinateSystemMode.Shared;

                    SpatialPoint3D pinFeet;
                    var hasPinFromCoords = RevitCoordinateMath.TryComputeIssuePinInternalFeet(issue, affine, applyShared, out pinFeet);
                    var located = RevitElementLocator.LocateElements(doc, issue.ElementRefs);
                    var bounds = RevitElementLocator.CombineWorldBoundingBoxes(located);

                    if (bounds != null)
                    {
                        // If Navisworks pin coordinates are far from the matched Revit element (e.g. coordinate offset),
                        // snap the 3D pushpin onto the matched element so it stays visible right on the clash.
                        const double snapToleranceFeet = 30.0;
                        var pinFarFromBounds = !hasPinFromCoords
                            || pinFeet.X < bounds.Min.X - snapToleranceFeet || pinFeet.X > bounds.Max.X + snapToleranceFeet
                            || pinFeet.Y < bounds.Min.Y - snapToleranceFeet || pinFeet.Y > bounds.Max.Y + snapToleranceFeet
                            || pinFeet.Z < bounds.Min.Z - snapToleranceFeet || pinFeet.Z > bounds.Max.Z + snapToleranceFeet;
                        if (pinFarFromBounds)
                        {
                            pinFeet = new SpatialPoint3D(
                                0.5 * (bounds.Min.X + bounds.Max.X),
                                0.5 * (bounds.Min.Y + bounds.Max.Y),
                                bounds.Max.Z);
                            hasPinFromCoords = true;
                        }
                    }

                    if (!hasPinFromCoords)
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
                    uidoc.RefreshActiveView();
                }
                catch
                {
                }
            });
        }

        public void SetPushpinsEnabled(bool enabled, Action<bool> onCompleted = null)
        {
            _pushpinServer.IsEnabled = enabled;
            _queue.Enqueue(uiApp =>
            {
                try
                {
                    uiApp?.ActiveUIDocument?.RefreshActiveView();
                }
                catch
                {
                }

                onCompleted?.Invoke(_pushpinServer.IsEnabled);
            });
        }

        public void PickPushpinInViewport(Action<Guid?> onIssuePicked)
        {
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    onIssuePicked?.Invoke(null);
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
                    var picked = uidoc.Selection.PickPoint(
                        ObjectSnapTypes.Points | ObjectSnapTypes.Nearest,
                        Loc.Get("Revit.PickPinStatusPrompt"));
                    var matchId = RevitCoordinateMath.FindNearestPushpin(
                        _pushpinServer.GetMarkersSnapshot(),
                        new SpatialPoint3D(picked.X, picked.Y, picked.Z));
                    onIssuePicked?.Invoke(matchId);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    onIssuePicked?.Invoke(null);
                }
                catch
                {
                    onIssuePicked?.Invoke(null);
                }
            });
        }

        public void CaptureActiveViewSnapshot(Action<string, string> onCapturedTempPngPath)
        {
            _queue.Enqueue(uiApp =>
            {
                var uidoc = uiApp?.ActiveUIDocument;
                var doc = uidoc?.Document;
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
    }
}
