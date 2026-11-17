using System;

namespace BIMIssueManager.AddIn.Domain
{
    /// <summary>
    /// Cached summary of a single Navisworks Clash Detective test for cross-building
    /// coordination reporting when other NWF models are not currently active.
    /// </summary>
    internal sealed class ClashTestSnapshot
    {
        public ClashTestSnapshot(
            int testOrder,
            string testGuid,
            string testName,
            string clashType,
            double toleranceMm,
            string priority,
            int newCount,
            int activeCount,
            int reviewedCount,
            int approvedCount,
            int resolvedCount,
            DateTime capturedAtUtc)
        {
            TestOrder = testOrder;
            TestGuid = testGuid ?? string.Empty;
            TestName = testName ?? string.Empty;
            ClashType = string.IsNullOrWhiteSpace(clashType) ? "Hard" : clashType.Trim();
            ToleranceMm = toleranceMm;
            Priority = string.IsNullOrWhiteSpace(priority) ? "Medium" : priority.Trim();
            NewCount = Math.Max(0, newCount);
            ActiveCount = Math.Max(0, activeCount);
            ReviewedCount = Math.Max(0, reviewedCount);
            ApprovedCount = Math.Max(0, approvedCount);
            ResolvedCount = Math.Max(0, resolvedCount);
            CapturedAtUtc = capturedAtUtc;
        }

        public int TestOrder { get; }
        public string TestGuid { get; }
        public string TestName { get; }
        public string ClashType { get; }
        public double ToleranceMm { get; }
        public string Priority { get; }
        public int NewCount { get; }
        public int ActiveCount { get; }
        public int ReviewedCount { get; }
        public int ApprovedCount { get; }
        public int ResolvedCount { get; }
        public DateTime CapturedAtUtc { get; }

        public int TotalClashes
        {
            get { return NewCount + ActiveCount + ReviewedCount + ApprovedCount + ResolvedCount; }
        }

        public string TestCode
        {
            get { return string.Format("CT{0:00}", TestOrder); }
        }
    }
}
