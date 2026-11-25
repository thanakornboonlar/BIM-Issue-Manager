using System;
using System.Collections.Generic;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Bcf
{
    public sealed class BcfCamera
    {
        public double PositionX { get; }
        public double PositionY { get; }
        public double PositionZ { get; }
        public double DirectionX { get; }
        public double DirectionY { get; }
        public double DirectionZ { get; }
        public double UpX { get; }
        public double UpY { get; }
        public double UpZ { get; }
        public bool IsPerspective { get; }
        public double FieldOfViewDegrees { get; }
        public double ViewToWorldScale { get; }

        internal BcfCamera(
            double positionX,
            double positionY,
            double positionZ,
            double directionX,
            double directionY,
            double directionZ,
            double upX,
            double upY,
            double upZ,
            bool isPerspective,
            double fieldOfViewDegrees,
            double viewToWorldScale)
        {
            PositionX = positionX;
            PositionY = positionY;
            PositionZ = positionZ;
            DirectionX = directionX;
            DirectionY = directionY;
            DirectionZ = directionZ;
            UpX = upX;
            UpY = upY;
            UpZ = upZ;
            IsPerspective = isPerspective;
            FieldOfViewDegrees = fieldOfViewDegrees;
            ViewToWorldScale = viewToWorldScale;
        }
    }

    public sealed class BcfImportRow
    {
        public int RowNumber { get; }
        public string TopicGuid { get; }
        internal string ContentDigest { get; set; }
        public string Title { get; }
        public string Status { get; }
        public string Priority { get; }
        public string Assignee { get; }
        public string DueDate { get; }
        public string Level { get; }
        public string Location { get; }
        public int ElementCount { get; }
        public string Result { get; }
        public string Details { get; }
        public Issue Issue { get; }
        public BcfCamera Camera { get; }
        public IList<byte[]> Snapshots { get; }
        public IList<IssueComment> Comments { get; }
        public bool IsImportable { get; }

        internal BcfImportRow(
            int rowNumber,
            string topicGuid,
            string title,
            string status,
            string priority,
            string assignee,
            string result,
            string details,
            Issue issue,
            BcfCamera camera,
            IList<byte[]> snapshots,
            bool isImportable,
            IList<IssueComment> comments = null)
        {
            RowNumber = rowNumber;
            TopicGuid = topicGuid ?? string.Empty;
            Title = title ?? string.Empty;
            Status = status ?? string.Empty;
            Priority = priority ?? string.Empty;
            Assignee = assignee ?? string.Empty;
            DueDate = issue != null && issue.DueDate.HasValue
                ? issue.DueDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;
            Level = issue != null ? (issue.Level ?? string.Empty) : string.Empty;
            Location = issue != null ? (issue.Location ?? string.Empty) : string.Empty;
            ElementCount = issue != null && issue.ElementRefs != null ? issue.ElementRefs.Count : 0;
            Result = result ?? string.Empty;
            Details = details ?? string.Empty;
            Issue = issue;
            Camera = camera;
            Snapshots = snapshots ?? new List<byte[]>();
            Comments = comments ?? new List<IssueComment>();
            IsImportable = isImportable;
        }
    }
}
