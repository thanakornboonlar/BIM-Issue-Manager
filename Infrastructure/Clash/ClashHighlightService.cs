using System;
using System.Collections.Generic;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Clash
{
    internal sealed class ClashHighlightService
    {
        private WeakReference<Document> _lastDocument;

        public bool IsHighlighted { get; private set; }

        public bool IsIsolated { get; private set; }

        public ClashIsolateMode IsolateMode { get; set; } = ClashIsolateMode.HideOthers;

        public Guid? ActiveIssueId { get; private set; }

        public bool HasActiveOverride => IsHighlighted || IsIsolated;

        public static bool CanHighlightIssue(Issue issue)
        {
            return issue != null &&
                   issue.SourceType == IssueSourceType.Clash &&
                   !string.IsNullOrWhiteSpace(issue.SourceReference);
        }

        public static bool TryCollectClashItems(
            Document document,
            Issue issue,
            out ModelItemCollection sideA,
            out ModelItemCollection sideB,
            out Point3D center,
            out string failureReason)
        {
            sideA = null;
            sideB = null;
            center = null;
            failureReason = null;

            if (document == null || document.IsClear)
            {
                failureReason = Loc.Text(
                    "Open a Navisworks model before highlighting clash elements.",
                    "กรุณาเปิดไฟล์โมเดล Navisworks ก่อนไฮไลต์ชิ้นงาน Clash");
                return false;
            }

            if (!CanHighlightIssue(issue))
            {
                failureReason = Loc.Text(
                    "Selected issue is not linked to a Clash Detective result.",
                    "ประเด็นที่เลือกไม่ได้เชื่อมโยงกับผล Clash Detective");
                return false;
            }

            IClashResult clash = ClashIntegrationService.FindClashResultByReference(
                document,
                issue.SourceReference);
            if (clash == null)
            {
                failureReason = Loc.Text(
                    "The linked clash result could not be found in the current document.",
                    "ไม่พบผล Clash ที่เชื่อมไว้ในไฟล์ Navisworks ปัจจุบัน");
                return false;
            }

            sideA = new ModelItemCollection();
            sideB = new ModelItemCollection();
            CollectSideItems(clash, isFirstSide: true, target: sideA);
            CollectSideItems(clash, isFirstSide: false, target: sideB);

            if (sideA.Count == 0 && sideB.Count == 0)
            {
                failureReason = Loc.Text(
                    "No model geometry items were found on this clash result.",
                    "ไม่พบชิ้นงานเรขาคณิตในผล Clash นี้");
                return false;
            }

            center = TryExtractCenter(clash);
            return true;
        }

        public bool ApplyState(
            Document document,
            Issue issue,
            bool highlight,
            bool isolate,
            ClashIsolateMode isolateMode,
            out string failureReason)
        {
            failureReason = null;
            IsolateMode = isolateMode;

            if (!highlight && !isolate)
            {
                Clear(document);
                return true;
            }

            if (!TryCollectClashItems(
                document,
                issue,
                out ModelItemCollection sideA,
                out ModelItemCollection sideB,
                out _,
                out failureReason))
            {
                Clear(document);
                return false;
            }

            try
            {
                ResetModelOverrides(document);

                AppSettings settings = Loc.GetCurrentSettings();
                double dimTransparency = settings.ClashDimTransparencyPercent / 100.0;
                Autodesk.Navisworks.Api.Color sideAColor = ToNavisworksColor(
                    settings.ClashSideAColorHex,
                    new Autodesk.Navisworks.Api.Color(0.92, 0.22, 0.22));
                Autodesk.Navisworks.Api.Color sideBColor = ToNavisworksColor(
                    settings.ClashSideBColorHex,
                    new Autodesk.Navisworks.Api.Color(0.16, 0.72, 0.34));

                if (isolate)
                {
                    var combined = new ModelItemCollection();
                    AddDistinctItems(combined, sideA);
                    AddDistinctItems(combined, sideB);

                    if (combined.Count > 0)
                    {
                        var others = new ModelItemCollection(combined);
                        others.Invert(document);
                        if (others.Count > 0)
                        {
                            if (isolateMode == ClashIsolateMode.HideOthers)
                            {
                                document.Models.SetHidden(others, true);
                            }
                            else
                            {
                                document.Models.OverrideTemporaryTransparency(
                                    others,
                                    dimTransparency);
                            }
                        }
                    }
                }

                if (highlight)
                {
                    if (sideA.Count > 0)
                    {
                        document.Models.OverrideTemporaryColor(sideA, sideAColor);
                    }

                    if (sideB.Count > 0)
                    {
                        document.Models.OverrideTemporaryColor(sideB, sideBColor);
                    }
                }

                IsHighlighted = highlight;
                IsIsolated = isolate;
                ActiveIssueId = issue.Id;
                _lastDocument = new WeakReference<Document>(document);
                return true;
            }
            catch (Exception ex) when (ClashIntegrationService.IsClashEditError(ex) ||
                                       ex is InvalidOperationException ||
                                       ex is ObjectDisposedException)
            {
                failureReason = ex.Message;
                ClearStateFlags();
                return false;
            }
        }

        public void Clear(Document document = null)
        {
            Document target = document;
            if (target == null && _lastDocument != null)
            {
                _lastDocument.TryGetTarget(out target);
            }

            if (target != null && !target.IsClear)
            {
                try
                {
                    ResetModelOverrides(target);
                }
                catch
                {
                    // Ignore errors if Navisworks document is closing or read-only.
                }
            }

            ClearStateFlags();
        }

        private void ClearStateFlags()
        {
            IsHighlighted = false;
            IsIsolated = false;
            ActiveIssueId = null;
            _lastDocument = null;
        }

        public static void ResetModelOverrides(Document document)
        {
            if (document == null || document.IsClear)
            {
                return;
            }

            document.Models.ResetAllTemporaryMaterials();
            document.Models.ResetAllHiddenToModelState();
        }

        private static Autodesk.Navisworks.Api.Color ToNavisworksColor(
            string hex,
            Autodesk.Navisworks.Api.Color fallback)
        {
            return AppSettings.TryParseHexColorBytes(hex, out byte r, out byte g, out byte b)
                ? new Autodesk.Navisworks.Api.Color(r / 255.0, g / 255.0, b / 255.0)
                : fallback;
        }

        internal static void CollectClashSides(
            IClashResult clash,
            out ModelItemCollection sideA,
            out ModelItemCollection sideB)
        {
            sideA = new ModelItemCollection();
            sideB = new ModelItemCollection();
            if (clash == null)
            {
                return;
            }

            CollectSideItems(clash, isFirstSide: true, target: sideA);
            CollectSideItems(clash, isFirstSide: false, target: sideB);
        }

        private static void CollectSideItems(
            IClashResult clash,
            bool isFirstSide,
            ModelItemCollection target)
        {
            if (clash == null || target == null)
            {
                return;
            }

            ModelItemCollection preferred = isFirstSide
                ? clash.CompositeItemSelection1
                : clash.CompositeItemSelection2;
            if (preferred != null && preferred.Count > 0)
            {
                AddDistinctItems(target, preferred);
                return;
            }

            ModelItemCollection raw = isFirstSide ? clash.Selection1 : clash.Selection2;
            if (raw != null && raw.Count > 0)
            {
                AddDistinctItems(target, raw);
                return;
            }

            if (clash is ClashResult singleResult)
            {
                ModelItem item = isFirstSide
                    ? (singleResult.CompositeItem1 ?? singleResult.Item1)
                    : (singleResult.CompositeItem2 ?? singleResult.Item2);
                if (item != null)
                {
                    target.Add(item);
                }

                return;
            }

            if (clash is ClashResultGroup group && group.Children != null)
            {
                foreach (SavedItem child in group.Children)
                {
                    if (child is IClashResult childResult)
                    {
                        CollectSideItems(childResult, isFirstSide, target);
                    }
                }
            }
        }

        private static void AddDistinctItems(
            ModelItemCollection target,
            IEnumerable<ModelItem> items)
        {
            if (target == null || items == null)
            {
                return;
            }

            var seen = new HashSet<ModelItem>(target);
            foreach (ModelItem item in items)
            {
                if (item != null && seen.Add(item))
                {
                    target.Add(item);
                }
            }
        }

        public static bool TryGetClashCenter(
            IClashResult clash,
            out double? pinX,
            out double? pinY,
            out double? pinZ)
        {
            Point3D center = TryExtractCenter(clash);
            if (center != null)
            {
                pinX = center.X;
                pinY = center.Y;
                pinZ = center.Z;
                return true;
            }

            pinX = null;
            pinY = null;
            pinZ = null;
            return false;
        }

        internal static BoundingBox3D GetPreferredBounds(IClashResult clash)
        {
            if (clash == null)
            {
                return null;
            }

            var bounds = clash.BoundingBox;
            if (bounds != null && !bounds.IsEmpty)
            {
                return bounds;
            }

            if (clash is ClashResultGroup group)
            {
                if (group.RepresentativeResult != null)
                {
                    var repBounds = GetPreferredBounds(group.RepresentativeResult);
                    if (repBounds != null)
                    {
                        return repBounds;
                    }
                }

                if (group.Children != null)
                {
                    foreach (SavedItem child in group.Children)
                    {
                        if (child is IClashResult childResult)
                        {
                            var childBounds = GetPreferredBounds(childResult);
                            if (childBounds != null)
                            {
                                return childBounds;
                            }
                        }
                    }
                }
            }

            return null;
        }

        private static Point3D TryExtractCenter(IClashResult clash)
        {
            if (clash == null)
            {
                return null;
            }

            if (clash.Center != null && IsFinitePoint(clash.Center))
            {
                return clash.Center;
            }

            BoundingBox3D bounds = clash.BoundingBox;
            if (bounds != null && !bounds.IsEmpty && IsFinitePoint(bounds.Center))
            {
                return bounds.Center;
            }

            if (clash is ClashResultGroup group)
            {
                if (group.RepresentativeResult != null)
                {
                    var repCenter = TryExtractCenter(group.RepresentativeResult);
                    if (repCenter != null)
                    {
                        return repCenter;
                    }
                }

                if (group.Children != null)
                {
                    foreach (SavedItem child in group.Children)
                    {
                        if (child is IClashResult childResult)
                        {
                            var childCenter = TryExtractCenter(childResult);
                            if (childCenter != null)
                            {
                                return childCenter;
                            }
                        }
                    }
                }
            }

            return null;
        }

        private static bool IsFinitePoint(Point3D point)
        {
            return !double.IsNaN(point.X) && !double.IsInfinity(point.X) &&
                   !double.IsNaN(point.Y) && !double.IsInfinity(point.Y) &&
                   !double.IsNaN(point.Z) && !double.IsInfinity(point.Z);
        }
    }
}
