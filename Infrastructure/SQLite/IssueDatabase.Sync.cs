using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Settings;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    public sealed partial class IssueDatabase
    {
        public long PeekNextIssueNumber()
        {
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COALESCE(NextNumber, 1) FROM IssueNumberSequence WHERE Id = 1;";
                var scalar = command.ExecuteScalar();
                return scalar == null || scalar == DBNull.Value
                    ? 1L
                    : Math.Max(1L, Convert.ToInt64(scalar, CultureInfo.InvariantCulture));
            }
        }

        public void AddFromSync(Issue issue, string remoteDisplayId) => AddFromSync(issue, remoteDisplayId, null, null, null, false);

        internal void AddFromSync(
            Issue issue,
            string remoteDisplayId,
            Guid? receipt,
            long? preferredIssueNumber = null,
            string actorOverride = null,
            bool allowDeletedSourceReuse = false,
            bool allowDeletedIssueReuse = false)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                if (allowDeletedIssueReuse)
                {
                    // Authoritative Cloud-Direct server snapshot recovery (e.g. after a 403-rejected local delete
                    // or binding with a stale local tombstone): clear the local GUID tombstone before inserting.
                    using (var delTombCmd = connection.CreateCommand())
                    {
                        delTombCmd.Transaction = transaction;
                        delTombCmd.CommandText = "DELETE FROM DeletedIssueTombstones WHERE IssueId = @IssueId COLLATE NOCASE;";
                        delTombCmd.Parameters.AddWithValue("@IssueId", issue.Id.ToString("D"));
                        delTombCmd.ExecuteNonQuery();
                    }
                }

                if (allowDeletedSourceReuse
                    && issue.SourceType != IssueSourceType.Manual
                    && !string.IsNullOrWhiteSpace(issue.SourceReference))
                {
                    // Allow a peer's brand-new Issue GUID to reuse a Clash/Viewpoint source
                    // whose prior issue was deleted, while keeping the old GUID tombstone intact.
                    ReleaseDeletedSourceTombstone(
                        connection,
                        transaction,
                        issue.SourceType,
                        issue.SourceReference);

                    // If a stale local issue (different GUID) still holds the same source link
                    // because its tombstone was never received, detach its source link so the
                    // recreated peer issue can be inserted cleanly without UX_Issues_Source failure.
                    using (var detachCmd = connection.CreateCommand())
                    {
                        detachCmd.Transaction = transaction;
                        detachCmd.CommandText =
                            @"UPDATE Issues
                              SET SourceType = 'Manual',
                                  SourceReference = NULL
                              WHERE Id <> @Id
                                AND " + SourceMatchPredicate() + ";";
                        detachCmd.Parameters.AddWithValue("@Id", issue.Id.ToString("D"));
                        detachCmd.Parameters.AddWithValue("@SourceType", issue.SourceType.ToString());
                        detachCmd.Parameters.AddWithValue(
                            "@SourceReference",
                            SourceIdentity.Normalize(issue.SourceType, issue.SourceReference));
                        detachCmd.ExecuteNonQuery();
                    }
                }

                var issueToInsert = issue;
                if (allowDeletedSourceReuse && !string.IsNullOrWhiteSpace(issueToInsert.ViewpointReference))
                {
                    using (var vpCheck = connection.CreateCommand())
                    {
                        vpCheck.Transaction = transaction;
                        vpCheck.CommandText = "SELECT 1 FROM Issues WHERE Id <> @Id AND ViewpointReference = @ViewpointReference LIMIT 1;";
                        vpCheck.Parameters.AddWithValue("@Id", issueToInsert.Id.ToString("D"));
                        vpCheck.Parameters.AddWithValue("@ViewpointReference", issueToInsert.ViewpointReference);
                        if (vpCheck.ExecuteScalar() != null)
                        {
                            issueToInsert = new Issue(
                                issueToInsert.Id,
                                issueToInsert.Title,
                                issueToInsert.Description,
                                issueToInsert.Status,
                                issueToInsert.Priority,
                                issueToInsert.Assignee,
                                issueToInsert.CreatedAtUtc,
                                issueToInsert.UpdatedAtUtc,
                                issueToInsert.SourceType,
                                issueToInsert.SourceReference,
                                null,
                                issueToInsert.DueDate,
                                issueToInsert.Level,
                                issueToInsert.Location,
                                issueToInsert.IssueNumber,
                                issueToInsert.RootCause,
                                issueToInsert.PinX,
                                issueToInsert.PinY,
                                issueToInsert.PinZ,
                                issueToInsert.IssueType,
                                issueToInsert.IssueSubtype,
                                issueToInsert.StartDate,
                                issueToInsert.IsPublished,
                                issueToInsert.Watchers,
                                issueToInsert.CustomFieldValues,
                                issueToInsert.CoordinateMode,
                                issueToInsert.PinMetersX,
                                issueToInsert.PinMetersY,
                                issueToInsert.PinMetersZ,
                                issueToInsert.CameraPose,
                                issueToInsert.ElementRefs,
                                issueToInsert.CreatedBy,
                                issueToInsert.UpdatedBy,
                                issueToInsert.ClosedBy,
                                issueToInsert.ClosedAtUtc);
                        }
                    }
                }

                var effectiveActor = !string.IsNullOrWhiteSpace(actorOverride)
                    ? actorOverride.Trim()
                    : (!string.IsNullOrWhiteSpace(issueToInsert.CreatedBy) ? issueToInsert.CreatedBy.Trim() : GetActorName());
                issueToInsert.StampActorsForCreate(effectiveActor);
                var issueNumber = InsertIssueWithOptionalNumber(connection, transaction, issueToInsert, preferredIssueNumber);
                var fieldNames = issueToInsert.CustomFieldValues != null && issueToInsert.CustomFieldValues.Count > 0
                    ? LoadCustomFieldNamesById(connection, transaction)
                    : null;
                var changes = CreateCreationChanges(issueToInsert, fieldNames);
                if (!string.IsNullOrWhiteSpace(remoteDisplayId))
                {
                    changes.Add(new IssueHistoryChange(
                        "IssueId",
                        remoteDisplayId,
                        Issue.FormatDisplayId(issueNumber)));
                }

                InsertHistory(
                    connection,
                    transaction,
                    issueToInsert.Id,
                    IssueHistoryAction.Created,
                    issueToInsert.CreatedBy,
                    issueToInsert.CreatedAtUtc,
                    changes, receipt);
                transaction.Commit();
                issue.AssignIssueNumber(issueNumber);
                if (!ReferenceEquals(issueToInsert, issue))
                {
                    issueToInsert.AssignIssueNumber(issueNumber);
                }
            }
        }

        internal int ImportHistoryFromSync(Guid issueId, IEnumerable<IssueHistoryEntry> entries)
        {
            if (issueId == Guid.Empty || entries == null)
            {
                return 0;
            }

            var ordered = entries
                .Where(e => e != null && e.IssueId == issueId && e.Action != IssueHistoryAction.Created)
                .OrderBy(e => e.OccurredAtUtc)
                .ToList();
            if (ordered.Count == 0)
            {
                return 0;
            }

            int importedCount = 0;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var issueExistsCmd = connection.CreateCommand())
                {
                    issueExistsCmd.Transaction = transaction;
                    issueExistsCmd.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId LIMIT 1;";
                    issueExistsCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (issueExistsCmd.ExecuteScalar() == null)
                    {
                        transaction.Commit();
                        return 0;
                    }
                }

                foreach (var entry in ordered)
                {
                    var stamp = FormatUtc(entry.OccurredAtUtc);
                    using (var existsCmd = connection.CreateCommand())
                    {
                        existsCmd.Transaction = transaction;
                        existsCmd.CommandText =
                            @"SELECT 1 FROM IssueHistory
                              WHERE Id = @Id
                                 OR (IssueId = @IssueId AND Action = @Action AND Actor = @Actor AND OccurredAtUtc = @OccurredAtUtc)
                              LIMIT 1;";
                        existsCmd.Parameters.AddWithValue("@Id", entry.Id.ToString("D"));
                        existsCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        existsCmd.Parameters.AddWithValue("@Action", entry.Action.ToString());
                        existsCmd.Parameters.AddWithValue("@Actor", entry.Actor);
                        existsCmd.Parameters.AddWithValue("@OccurredAtUtc", stamp);
                        if (existsCmd.ExecuteScalar() != null)
                        {
                            continue;
                        }
                    }

                    InsertHistory(
                        connection,
                        transaction,
                        issueId,
                        entry.Action,
                        entry.Actor,
                        entry.OccurredAtUtc,
                        entry.Changes ?? Array.Empty<IssueHistoryChange>(),
                        entry.Id);
                    importedCount++;
                }

                transaction.Commit();
            }

            return importedCount;
        }

        public bool ImportCommentFromSync(IssueComment comment)
        {
            if (comment == null)
            {
                throw new ArgumentNullException(nameof(comment));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT IssueId,Author,Body,Id FROM IssueComments WHERE Id IN (@Id,@legacy) ORDER BY Id=@Id DESC LIMIT 1;";
                    check.Parameters.AddWithValue("@legacy", (object)comment.LegacyImportId?.ToString("D") ?? DBNull.Value);
                    check.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    using var existing = check.ExecuteReader();
                    if (existing.Read())
                    {
                        if (existing.GetString(0) != comment.IssueId.ToString("D") || (existing.GetString(1) != comment.Author && !(existing.GetString(3) == comment.LegacyImportId?.ToString("D") && comment.Author == "BCF")) || existing.GetString(2) != comment.Body)
                            throw new InvalidDataException("Conflicting comment identity.");
                        existing.Close();
                        transaction.Commit();
                        return false;
                    }
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueComments (Id, IssueId, Author, Body, CreatedAtUtc)
                          SELECT @Id, @IssueId, @Author, @Body, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", comment.IssueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@Author", comment.Author);
                    cmd.Parameters.AddWithValue("@Body", comment.Body);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(comment.CreatedAtUtc));
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        internal void ApplyMediaDeletionsFromSync(Guid issueId, ISet<Guid> images, ISet<Guid> attachments,
            string actor, DateTime occurredAtUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            foreach (var deletion in images.Select(id => (Id: id, Image: true)).Concat(attachments.Select(id => (Id: id, Image: false))))
            {
                var field = deletion.Image ? "Images" : "AttachmentRemovedId";
                var receipt = ContentIdentity.Id("sync-media-delete", issueId.ToString("D"), field, deletion.Id.ToString("D"));
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT 1 FROM IssueHistory WHERE Id = @Receipt AND IssueId = @Issue;";
                command.Parameters.AddWithValue("@Receipt", receipt.ToString("D"));
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                if (command.ExecuteScalar() != null)
                    continue;
                command.CommandText = "DELETE FROM " + (deletion.Image ? "IssueImages" : "IssueAttachments") +
                    " WHERE Id = @Media AND IssueId = @Issue;";
                command.Parameters.AddWithValue("@Media", deletion.Id.ToString("D"));
                command.ExecuteNonQuery();
                InsertHistory(connection, transaction, issueId, IssueHistoryAction.Updated,
                    string.IsNullOrWhiteSpace(actor) ? "Sync" : actor, occurredAtUtc,
                    new[] { new IssueHistoryChange(field, deletion.Id.ToString("D"), null) }, receipt);
            }
            transaction.Commit();
        }

        internal void ApplyImageOrderFromSync(Guid issueId, IDictionary<Guid, int> orders, DateTime incomingUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var issue = GetIssue(connection, transaction, issueId);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE IssueImages SET DisplayOrder = @Position WHERE IssueId = @Issue AND Id = @Media;";
            command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
            var position = command.Parameters.AddWithValue("@Position", 0);
            var id = command.Parameters.AddWithValue("@Media", string.Empty);
            foreach (var pair in orders)
            {
                position.Value = pair.Value;
                id.Value = pair.Key.ToString("D");
                command.ExecuteNonQuery();
            }
            if (incomingUtc > issue.UpdatedAtUtc)
                UpdateIssueImageTimestamp(connection, transaction, issueId, incomingUtc);
            transaction.Commit();
        }

        internal void ApplyImageRolesFromSync(Guid issueId, IDictionary<Guid, string> roles, DateTime incomingUtc)
        {
            if (roles == null || roles.Count == 0)
            {
                return;
            }

            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var issue = GetIssue(connection, transaction, issueId);

            foreach (var pair in roles)
            {
                var normalized = IssueImageRoleHelper.NormalizeStorageString(pair.Value);
                if (normalized == "Before" || normalized == "After")
                {
                    using var clearCmd = connection.CreateCommand();
                    clearCmd.Transaction = transaction;
                    clearCmd.CommandText =
                        "UPDATE IssueImages SET ImageRole = '' WHERE IssueId = @Issue AND ImageRole = @Role AND Id <> @Media;";
                    clearCmd.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                    clearCmd.Parameters.AddWithValue("@Role", normalized);
                    clearCmd.Parameters.AddWithValue("@Media", pair.Key.ToString("D"));
                    clearCmd.ExecuteNonQuery();
                }

                using var updateCmd = connection.CreateCommand();
                updateCmd.Transaction = transaction;
                updateCmd.CommandText = "UPDATE IssueImages SET ImageRole = @Role WHERE IssueId = @Issue AND Id = @Media;";
                updateCmd.Parameters.AddWithValue("@Role", normalized);
                updateCmd.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                updateCmd.Parameters.AddWithValue("@Media", pair.Key.ToString("D"));
                updateCmd.ExecuteNonQuery();
            }

            if (incomingUtc > issue.UpdatedAtUtc)
            {
                UpdateIssueImageTimestamp(connection, transaction, issueId, incomingUtc);
            }

            transaction.Commit();
        }

        public bool ImportImageFromSync(Guid issueId, Guid imageId, DateTime createdAtUtc, int? displayOrder = null, string imageRole = null)
        {
            if (issueId == Guid.Empty || imageId == Guid.Empty)
            {
                return false;
            }

            var relativePath = GetRelativeImagePath(issueId, imageId);
            var normalizedRole = IssueImageRoleHelper.NormalizeStorageString(imageRole);
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT IssueId,RelativePath FROM IssueImages WHERE Id=@Id";
                    check.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    using var found = check.ExecuteReader();
                    var exists = found.Read();
                    if (exists && (found.GetString(0) != issueId.ToString("D") || found.GetString(1) != relativePath))
                        throw new InvalidDataException("Sync image owner or path conflict.");
                    found.Close();
                    if (exists)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                long nextOrder = 0;
                bool hasBefore = false;
                bool hasAfter = false;
                using (var ordCmd = connection.CreateCommand())
                {
                    ordCmd.Transaction = transaction;
                    ordCmd.CommandText =
                        @"SELECT COALESCE(MAX(DisplayOrder), -1) + 1,
                                 COALESCE(SUM(CASE WHEN ImageRole = 'Before' THEN 1 ELSE 0 END), 0),
                                 COALESCE(SUM(CASE WHEN ImageRole = 'After' THEN 1 ELSE 0 END), 0)
                          FROM IssueImages
                          WHERE IssueId = @IssueId;";
                    ordCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using var r = ordCmd.ExecuteReader();
                    r.Read();
                    nextOrder = Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture);
                    hasBefore = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture) > 0;
                    hasAfter = Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture) > 0;
                }

                if ((normalizedRole == "Before" && hasBefore) || (normalizedRole == "After" && hasAfter))
                {
                    // Avoid clearing another peer's existing role on simple insert; ApplyImageRolesFromSync resolves winner explicitly.
                    normalizedRole = string.Empty;
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueImages (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, @DisplayOrder, @ImageRole
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@RelativePath", relativePath);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));
                    cmd.Parameters.AddWithValue("@DisplayOrder", displayOrder ?? nextOrder);
                    cmd.Parameters.AddWithValue("@ImageRole", normalizedRole);
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        public bool ImportAttachmentFromSync(IssueAttachment attachment)
        {
            if (attachment == null)
            {
                throw new ArgumentNullException(nameof(attachment));
            }

            var relativePath = GetRelativeAttachmentPath(
                attachment.IssueId,
                attachment.Id,
                Path.GetExtension(attachment.OriginalFileName));
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "SELECT IssueId,RelativePath,OriginalFileName,FileSizeBytes FROM IssueAttachments WHERE Id=@Id";
                    check.Parameters.AddWithValue("@Id", attachment.Id.ToString("D"));
                    using var found = check.ExecuteReader();
                    var exists = found.Read();
                    if (exists && (found.GetString(0) != attachment.IssueId.ToString("D") || found.GetString(1) != relativePath ||
                        found.GetString(2) != attachment.OriginalFileName || found.GetInt64(3) != attachment.FileSizeBytes))
                        throw new InvalidDataException("Sync attachment identity conflict.");
                    found.Close();
                    if (exists)
                    {
                        transaction.Commit();
                        return false;
                    }
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText =
                        @"INSERT INTO IssueAttachments
                              (Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc)
                          SELECT @Id, @IssueId, @OriginalFileName, @RelativePath, @FileSizeBytes, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    cmd.Parameters.AddWithValue("@Id", attachment.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@IssueId", attachment.IssueId.ToString("D"));
                    cmd.Parameters.AddWithValue("@OriginalFileName", attachment.OriginalFileName);
                    cmd.Parameters.AddWithValue("@RelativePath", relativePath);
                    cmd.Parameters.AddWithValue("@FileSizeBytes", attachment.FileSizeBytes);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(attachment.CreatedAtUtc));
                    var inserted = cmd.ExecuteNonQuery() == 1;
                    transaction.Commit();
                    return inserted;
                }
            }
        }

        public IList<SyncHistoryEntry> GetSyncHistoryLog(int limit = 25)
        {
            var list = new List<SyncHistoryEntry>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary, WatermarkUtc
                      FROM SyncHistoryLog
                      WHERE PackageId NOT LIKE 'visibility:%'
                      ORDER BY OccurredAtUtc DESC
                      LIMIT @Limit;";
                command.Parameters.AddWithValue("@Limit", Math.Max(1, limit));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new SyncHistoryEntry
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Direction = reader.GetString(1),
                            PartnerOrFile = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            PackageId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            OccurredAtUtc = ParseUtc(reader.GetString(4)),
                            ItemSummary = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                            WatermarkUtc = reader.IsDBNull(6) || string.IsNullOrWhiteSpace(reader.GetString(6))
                                ? (DateTime?)null
                                : ParseUtc(reader.GetString(6))
                        });
                    }
                }
            }

            return list;
        }

        internal bool HasSyncReceipt(Guid id)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM SyncHistoryLog WHERE Id=@id AND Direction='Import'";
            command.Parameters.AddWithValue("@id", id.ToString("D"));
            return command.ExecuteScalar() != null;
        }

        internal IDictionary<Guid, DateTime> GetSyncedHiddenIssues(Guid channelId)
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ItemSummary, OccurredAtUtc FROM SyncHistoryLog WHERE PackageId = @Channel;";
            command.Parameters.AddWithValue("@Channel", "visibility:" + channelId.ToString("D"));
            using var reader = command.ExecuteReader();
            var result = new Dictionary<Guid, DateTime>();
            while (reader.Read())
                result.Add(Guid.Parse(reader.GetString(0)), ParseUtc(reader.GetString(1)));
            return result;
        }

        internal bool HideIssueFromSync(Guid channelId, Guid issueId, DateTime hiddenUtc)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT OR REPLACE INTO SyncHistoryLog
                    (Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary)
                    SELECT @Receipt, 'Import', '', @Channel, @Hidden, @Issue
                    WHERE NOT EXISTS (SELECT 1 FROM SyncHistoryLog WHERE Id = @Receipt AND OccurredAtUtc >= @Hidden);";
                command.Parameters.AddWithValue("@Receipt", ContentIdentity.Id("sync-visibility", channelId.ToString("D"), issueId.ToString("D")).ToString("D"));
                command.Parameters.AddWithValue("@Channel", "visibility:" + channelId.ToString("D"));
                command.Parameters.AddWithValue("@Hidden", FormatUtc(hiddenUtc));
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                command.ExecuteNonQuery();

                command.CommandText = "UPDATE Issues SET IsPublished = 0, UpdatedAtUtc = @Hidden WHERE Id = @Issue AND IsPublished = 1 AND UpdatedAtUtc <= @Hidden;";
                var changed = command.ExecuteNonQuery() != 0;
                transaction.Commit();
                return changed;
            }
        }

        public void RecordSyncLogEntry(SyncHistoryEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            using (var connection = OpenWriteConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"INSERT INTO SyncHistoryLog
                      (Id, Direction, PartnerOrFile, PackageId, OccurredAtUtc, ItemSummary, WatermarkUtc)
                      VALUES
                      (@Id, @Direction, @PartnerOrFile, @PackageId, @OccurredAtUtc, @ItemSummary, @WatermarkUtc);";
                command.Parameters.AddWithValue("@Id", (entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id).ToString("D"));
                command.Parameters.AddWithValue("@Direction", entry.Direction == "Import" ? "Import" : "Export");
                command.Parameters.AddWithValue("@PartnerOrFile", entry.PartnerOrFile ?? string.Empty);
                command.Parameters.AddWithValue("@PackageId", entry.PackageId ?? string.Empty);
                command.Parameters.AddWithValue("@OccurredAtUtc", FormatUtc(entry.OccurredAtUtc));
                command.Parameters.AddWithValue("@ItemSummary", entry.ItemSummary ?? string.Empty);
                command.Parameters.AddWithValue(
                    "@WatermarkUtc",
                    entry.WatermarkUtc.HasValue ? (object)FormatUtc(entry.WatermarkUtc.Value) : DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        public DateTime? GetLastSyncWatermarkUtc(string direction)
        {
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT WatermarkUtc
                      FROM SyncHistoryLog
                      WHERE Direction = @Direction AND WatermarkUtc IS NOT NULL
                      ORDER BY OccurredAtUtc DESC
                      LIMIT 1;";
                command.Parameters.AddWithValue("@Direction", direction);
                var scalar = command.ExecuteScalar() as string;
                return string.IsNullOrWhiteSpace(scalar) ? (DateTime?)null : ParseUtc(scalar);
            }
        }

        public IList<DeletedIssueTombstone> GetDeletedIssueTombstones(DateTime? sinceUtc = null)
        {
            var result = new List<DeletedIssueTombstone>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sinceUtc.HasValue
                    ? @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel, SourceType, SourceReference
                        FROM DeletedIssueTombstones
                        WHERE DeletedAtUtc > @SinceUtc
                        ORDER BY DeletedAtUtc DESC;"
                    : @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel, SourceType, SourceReference
                        FROM DeletedIssueTombstones
                        ORDER BY DeletedAtUtc DESC;";
                if (sinceUtc.HasValue)
                {
                    command.Parameters.AddWithValue("@SinceUtc", FormatUtc(sinceUtc.Value));
                }

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new DeletedIssueTombstone
                        {
                            IssueId = Guid.Parse(reader.GetString(0)),
                            Title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                            DisplayId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            DeletedBy = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            OriginDatabase = reader.IsDBNull(5) ? null : reader.GetString(5),
                            OriginModel = reader.IsDBNull(6) ? null : reader.GetString(6),
                            SourceType = reader.IsDBNull(7) ? null : DeletedIssueTombstone.ParseSourceType(reader.GetString(7)),
                            SourceReference = reader.IsDBNull(8) ? null : reader.GetString(8),
                            DeletedAtUtc = ParseUtc(reader.GetString(4))
                        });
                    }
                }
            }

            return result;
        }

        internal DeletedIssueTombstone FindDeletedSourceTombstone(
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (sourceType == IssueSourceType.Manual || string.IsNullOrWhiteSpace(sourceReference))
            {
                return null;
            }

            using var connection = OpenConnection();
            return FindDeletedSourceTombstone(connection, null, sourceType, sourceReference);
        }

        private static DeletedIssueTombstone FindDeletedSourceTombstone(SQLiteConnection connection,
            SQLiteTransaction transaction, IssueSourceType sourceType, string sourceReference)
        {
            var normalized = SourceIdentity.Normalize(sourceType, sourceReference);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"SELECT IssueId, Title, DisplayId, DeletedBy, DeletedAtUtc, OriginDatabase, OriginModel
                      FROM DeletedIssueTombstones
                      WHERE " + SourceMatchPredicate() + @"
                      ORDER BY DeletedAtUtc DESC
                      LIMIT 1;";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", normalized);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        return null;
                    }

                    return new DeletedIssueTombstone
                    {
                        IssueId = Guid.Parse(reader.GetString(0)),
                        Title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                        DisplayId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        DeletedBy = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                        OriginDatabase = reader.IsDBNull(5) ? null : reader.GetString(5),
                        OriginModel = reader.IsDBNull(6) ? null : reader.GetString(6),
                        SourceType = sourceType,
                        SourceReference = normalized,
                        DeletedAtUtc = ParseUtc(reader.GetString(4))
                    };
                }
            }
        }

        private static void ReleaseDeletedSourceTombstone(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            IssueSourceType sourceType,
            string sourceReference)
        {
            if (sourceType == IssueSourceType.Manual || string.IsNullOrWhiteSpace(sourceReference))
            {
                return;
            }

            var normalized = SourceIdentity.Normalize(sourceType, sourceReference);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                // Keep IssueId in DeletedIssueTombstones so the deleted GUID cannot be
                // resurrected, while allowing an explicit new issue for the same source.
                command.CommandText =
                    @"UPDATE DeletedIssueTombstones
                      SET SourceType = NULL,
                          SourceReference = NULL
                      WHERE " + SourceMatchPredicate() + ";";
                command.Parameters.AddWithValue("@SourceType", sourceType.ToString());
                command.Parameters.AddWithValue("@SourceReference", normalized);
                command.ExecuteNonQuery();
            }
        }

        private static string SourceMatchPredicate()
        {
            return @"(SourceReference <> ''
                      AND SourceType = @SourceType
                      AND (SourceReference = @SourceReference
                           OR (@SourceType = 'Clash'
                               AND @SourceReference LIKE 'ClashGroup/%'
                               AND SourceReference = 'Clash/' || substr(@SourceReference, 12))
                           OR (@SourceType = 'Clash'
                               AND @SourceReference LIKE 'Clash/%'
                               AND SourceReference = 'ClashGroup/' || substr(@SourceReference, 7))))";
        }
    }
}
