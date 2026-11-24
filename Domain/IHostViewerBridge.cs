using System;
using System.Collections.Generic;

namespace BIMIssueManager.AddIn.Domain
{
    public sealed class JumpToIssueOptions
    {
        public double SectionBoxPaddingMeters { get; set; } = 3.0;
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
            string message)
        {
            Succeeded = succeeded;
            MatchedHostCount = matchedHostCount;
            MatchedLinkCount = matchedLinkCount;
            UsedPinFallback = usedPinFallback;
            Message = message ?? string.Empty;
        }

        public bool Succeeded { get; }
        public int MatchedHostCount { get; }
        public int MatchedLinkCount { get; }
        public bool UsedPinFallback { get; }
        public string Message { get; }
        public int TotalMatchedCount => MatchedHostCount + MatchedLinkCount;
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
        void SelectElementIds(IReadOnlyList<IssueElementRef> elementRefs, Action<int> onCompleted = null);
        void UpdatePushpins(IReadOnlyList<Issue> visibleIssues, Guid? selectedIssueId);
        void SetPushpinsEnabled(bool enabled, Action<bool> onCompleted = null);
        void PickPushpinInViewport(Action<Guid?> onIssuePicked);
        void CaptureActiveViewSnapshot(Action<string, string> onCapturedTempPngPath);
    }
}
