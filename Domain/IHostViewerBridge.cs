using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public enum HostSectionBoxMode
    {
        Clear = 0,
        Apply = 1,
        Keep = 2
    }

    public enum HostNewIssueCaptureMode
    {
        SmartAuto = 0,
        PickPin = 1,
        FromSelection = 2,
        DirectForm = 3
    }

    public sealed class JumpToIssueOptions
    {
        public double SectionBoxPaddingMeters { get; set; } = 3.0;
        public HostSectionBoxMode SectionBoxMode { get; set; } = HostSectionBoxMode.Keep;
        public bool FitMatchedElementsBounds { get; set; } = false;
        public bool UseActive3DViewIfAvailable { get; set; } = false;
        public bool SelectMatchedElements { get; set; } = true;
        public bool ApplyHighlightOverrides { get; set; } = true;
        public bool SwitchToIssue3DView { get; set; } = true;
    }

    public sealed class HostJumpResult
    {
        public HostJumpResult(
            bool succeeded,
            int matchedHostCount,
            int matchedLinkCount,
            bool usedPinFallback,
            string message,
            bool isSectionBoxActive = false)
        {
            Succeeded = succeeded;
            MatchedHostCount = matchedHostCount;
            MatchedLinkCount = matchedLinkCount;
            UsedPinFallback = usedPinFallback;
            Message = message ?? string.Empty;
            IsSectionBoxActive = isSectionBoxActive;
        }

        public bool Succeeded { get; }
        public int MatchedHostCount { get; }
        public int MatchedLinkCount { get; }
        public bool UsedPinFallback { get; }
        public string Message { get; }
        public bool IsSectionBoxActive { get; }
        public int TotalMatchedCount => MatchedHostCount + MatchedLinkCount;
    }

    public readonly struct HostPinPickResult
    {
        public HostPinPickResult(Guid? issueId, bool canceled = false)
        {
            IssueId = issueId;
            Canceled = canceled;
        }

        public Guid? IssueId { get; }
        public bool Canceled { get; }
    }

    public sealed class HostNewIssueContext
    {
        public bool Succeeded { get; set; }
        public bool Canceled { get; set; }
        public HostNewIssueCaptureMode CaptureModeUsed { get; set; } = HostNewIssueCaptureMode.FromSelection;
        public string Message { get; set; } = string.Empty;
        public CoordinateSystemMode CoordinateMode { get; set; } = CoordinateSystemMode.Shared;
        public double? PinX { get; set; }
        public double? PinY { get; set; }
        public double? PinZ { get; set; }
        public double? PinMetersX { get; set; }
        public double? PinMetersY { get; set; }
        public double? PinMetersZ { get; set; }
        public IssueCameraPose CameraPose { get; set; }
        public IList<IssueElementRef> ElementRefs { get; set; } = new List<IssueElementRef>();
        public string SuggestedLevel { get; set; } = string.Empty;
        public string SnapshotPngPath { get; set; } = string.Empty;
        public string SnapshotTempDir { get; set; } = string.Empty;
    }

    /// <summary>
    /// Host-agnostic viewer bridge implemented per CAD platform (Navisworks / Revit).
    /// </summary>
    public interface IHostViewerBridge
    {
        bool IsHostAvailable { get; }
        string ActiveDocumentKey { get; }
        string ActiveDocumentName { get; }
        CoordinateSystemMode ActiveCoordinateMode { get; set; }
        bool PushpinsVisible { get; set; }

        void JumpToIssue(Issue issue, JumpToIssueOptions options = null, Action<HostJumpResult> onCompleted = null);
        void ClearActiveSectionBox(Action<HostJumpResult> onCompleted = null);
        void SelectElementIds(IReadOnlyList<IssueElementRef> elementRefs, Action<int> onCompleted = null);
        void UpdatePushpins(IReadOnlyList<Issue> visibleIssues, Guid? selectedIssueId);
        void SetPushpinsEnabled(bool enabled, Action<bool> onCompleted = null);
        void PickPushpinInViewport(Action<HostPinPickResult> onIssuePicked);
        void CaptureActiveViewSnapshot(Action<string, string> onCapturedTempPngPath);
        void CaptureNewIssueContext(Action<HostNewIssueContext> onCompleted);
        void CaptureNewIssueContext(HostNewIssueCaptureMode mode, Action<HostNewIssueContext> onCompleted);
    }
}
