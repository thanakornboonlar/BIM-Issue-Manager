using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace BIMIssueManager.AddIn.Domain
{
    public enum IssueHistoryAction
    {
        Created,
        Updated,
        ViewpointSaved
    }

    public sealed class IssueHistoryChange
    {
        public string FieldName { get; }
        public string PreviousValue { get; }
        public string NewValue { get; }

        internal IssueHistoryChange(
            string fieldName,
            string previousValue,
            string newValue)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
            {
                throw new ArgumentException("Field name is required.", nameof(fieldName));
            }

            FieldName = fieldName;
            PreviousValue = previousValue;
            NewValue = newValue;
        }
    }

    public sealed class IssueHistoryEntry
    {
        private readonly List<IssueHistoryChange> _changes;

        public Guid Id { get; }
        public Guid IssueId { get; }
        public IssueHistoryAction Action { get; }
        public string Actor { get; }
        public DateTime OccurredAtUtc { get; }
        public IList<IssueHistoryChange> Changes { get; }

        internal IssueHistoryEntry(
            Guid id,
            Guid issueId,
            IssueHistoryAction action,
            string actor,
            DateTime occurredAtUtc)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("History entry ID is required.", nameof(id));
            }

            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (!Enum.IsDefined(typeof(IssueHistoryAction), action))
            {
                throw new ArgumentOutOfRangeException(nameof(action));
            }

            if (string.IsNullOrWhiteSpace(actor))
            {
                throw new ArgumentException("Actor is required.", nameof(actor));
            }

            if (occurredAtUtc.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException("History time must be UTC.", nameof(occurredAtUtc));
            }

            Id = id;
            IssueId = issueId;
            Action = action;
            Actor = actor;
            OccurredAtUtc = occurredAtUtc;
            _changes = new List<IssueHistoryChange>();
            Changes = new ReadOnlyCollection<IssueHistoryChange>(_changes);
        }

        internal void AddChange(IssueHistoryChange change)
        {
            if (change == null)
            {
                throw new ArgumentNullException(nameof(change));
            }

            _changes.Add(change);
        }
    }
}
