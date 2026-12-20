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
        public IssueImage AddIssueImage(Guid issueId, Guid imageId, IssueImageRole? roleOverride = null)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            var relativePath = GetRelativeImagePath(issueId, imageId);
            var createdAtUtc = DateTime.UtcNow;
            IssueImageRole effectiveRole;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                int existingCount;
                bool hasExistingBefore;
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.Transaction = transaction;
                    countCmd.CommandText =
                        @"SELECT COUNT(*),
                                 COALESCE(SUM(CASE WHEN ImageRole = 'Before' THEN 1 ELSE 0 END), 0)
                          FROM IssueImages
                          WHERE IssueId = @IssueId;";
                    countCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using (var r = countCmd.ExecuteReader())
                    {
                        r.Read();
                        existingCount = Convert.ToInt32(r.GetValue(0), CultureInfo.InvariantCulture);
                        hasExistingBefore = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture) > 0;
                    }
                }

                effectiveRole = roleOverride.HasValue
                    ? roleOverride.Value
                    : (existingCount == 0 ? IssueImageRole.Before : IssueImageRole.After);
                var roleStr = IssueImageRoleHelper.ToStorageString(effectiveRole);

                if (effectiveRole == IssueImageRole.After && existingCount > 0 && !hasExistingBefore)
                {
                    using (var ensureBeforeCmd = connection.CreateCommand())
                    {
                        ensureBeforeCmd.Transaction = transaction;
                        ensureBeforeCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = 'Before'
                              WHERE Id = (
                                  SELECT Id FROM IssueImages
                                  WHERE IssueId = @IssueId
                                  ORDER BY CreatedAtUtc ASC, DisplayOrder DESC, rowid ASC
                                  LIMIT 1
                              );";
                        ensureBeforeCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        ensureBeforeCmd.ExecuteNonQuery();
                    }
                }

                if (effectiveRole == IssueImageRole.Before || effectiveRole == IssueImageRole.After)
                {
                    using (var clearRoleCmd = connection.CreateCommand())
                    {
                        clearRoleCmd.Transaction = transaction;
                        clearRoleCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = ''
                              WHERE IssueId = @IssueId AND ImageRole = @Role;";
                        clearRoleCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        clearRoleCmd.Parameters.AddWithValue("@Role", roleStr);
                        clearRoleCmd.ExecuteNonQuery();
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"UPDATE IssueImages
                          SET DisplayOrder = DisplayOrder + 1
                          WHERE IssueId = @IssueId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.ExecuteNonQuery();
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueImages
                              (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole)
                          SELECT @Id, @IssueId, @RelativePath, @CreatedAtUtc, 0, @ImageRole
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@RelativePath", relativePath);
                    command.Parameters.AddWithValue(
                        "@CreatedAtUtc",
                        FormatUtc(createdAtUtc));
                    command.Parameters.AddWithValue("@ImageRole", roleStr);

                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The snapshot could not be attached because the issue no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, createdAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    createdAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Images", null, imageId.ToString("D"))
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
                transaction.Commit();
            }

            return new IssueImage(imageId, issueId, relativePath, createdAtUtc, 0, effectiveRole);
        }

        public bool SetIssueImageRole(Guid issueId, Guid imageId, IssueImageRole role)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            var newRoleStr = IssueImageRoleHelper.ToStorageString(role);
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                string prevRoleStr = null;
                using (var readCmd = connection.CreateCommand())
                {
                    readCmd.Transaction = transaction;
                    readCmd.CommandText =
                        "SELECT COALESCE(ImageRole, '') FROM IssueImages WHERE IssueId = @IssueId AND Id = @ImageId;";
                    readCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    readCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    var scalar = readCmd.ExecuteScalar();
                    if (scalar == null || scalar == DBNull.Value)
                    {
                        transaction.Commit();
                        return false;
                    }

                    prevRoleStr = IssueImageRoleHelper.NormalizeStorageString(Convert.ToString(scalar, CultureInfo.InvariantCulture));
                }

                if (string.Equals(prevRoleStr, newRoleStr, StringComparison.Ordinal))
                {
                    transaction.Commit();
                    return true;
                }

                if (role == IssueImageRole.Before || role == IssueImageRole.After)
                {
                    using (var clearCmd = connection.CreateCommand())
                    {
                        clearCmd.Transaction = transaction;
                        clearCmd.CommandText =
                            @"UPDATE IssueImages
                              SET ImageRole = ''
                              WHERE IssueId = @IssueId AND ImageRole = @Role AND Id <> @ImageId;";
                        clearCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        clearCmd.Parameters.AddWithValue("@Role", newRoleStr);
                        clearCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                        clearCmd.ExecuteNonQuery();
                    }
                }

                using (var updateCmd = connection.CreateCommand())
                {
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText =
                        @"UPDATE IssueImages
                          SET ImageRole = @Role
                          WHERE IssueId = @IssueId AND Id = @ImageId;";
                    updateCmd.Parameters.AddWithValue("@Role", newRoleStr);
                    updateCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    updateCmd.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    updateCmd.ExecuteNonQuery();
                }

                var nowUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, nowUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    nowUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageRole",
                            prevRoleStr,
                            imageId.ToString("D") + ":" + newRoleStr)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
                transaction.Commit();
                return true;
            }
        }

        public IList<IssueImage> GetIssueImages(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var images = new List<IssueImage>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder, ImageRole
                      FROM IssueImages
                      WHERE IssueId = @IssueId
                      ORDER BY DisplayOrder, CreatedAtUtc DESC, rowid DESC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var imageId = Guid.Parse(reader.GetString(0));
                        var storedIssueId = Guid.Parse(reader.GetString(1));
                        var relativePath = reader.GetString(2);
                        if (!string.Equals(
                            relativePath,
                            GetRelativeImagePath(storedIssueId, imageId),
                            StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid issue image path.");
                        }

                        var role = reader.IsDBNull(5)
                            ? IssueImageRole.None
                            : IssueImageRoleHelper.ParseStorageString(reader.GetString(5));

                        images.Add(new IssueImage(
                            imageId,
                            storedIssueId,
                            relativePath,
                            ParseUtc(reader.GetString(3)),
                            reader.GetInt32(4),
                            role));
                    }
                }
            }

            return images;
        }

        public bool ReorderIssueImages(
            Guid issueId,
            IList<Guid> orderedImageIds)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (orderedImageIds == null)
            {
                throw new ArgumentNullException(nameof(orderedImageIds));
            }

            var requestedOrder = orderedImageIds.ToList();
            if (requestedOrder.Any(imageId => imageId == Guid.Empty)
                || requestedOrder.Distinct().Count() != requestedOrder.Count)
            {
                throw new ArgumentException(
                    "Image order must contain unique, non-empty image IDs.",
                    nameof(orderedImageIds));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (command.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "Images could not be reordered because the issue no longer exists.");
                    }
                }

                var currentOrder = new List<Guid>();
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT Id
                          FROM IssueImages
                          WHERE IssueId = @IssueId
                          ORDER BY DisplayOrder, CreatedAtUtc DESC, rowid DESC;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            currentOrder.Add(Guid.Parse(reader.GetString(0)));
                        }
                    }
                }

                if (currentOrder.Count != requestedOrder.Count
                    || !new HashSet<Guid>(currentOrder).SetEquals(requestedOrder))
                {
                    throw new InvalidOperationException(
                        "The issue's image list changed. Reload the images and try again.");
                }

                if (currentOrder.SequenceEqual(requestedOrder))
                {
                    transaction.Commit();
                    return false;
                }

                for (var index = 0; index < requestedOrder.Count; index++)
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText =
                            @"UPDATE IssueImages
                              SET DisplayOrder = @DisplayOrder
                              WHERE IssueId = @IssueId AND Id = @ImageId;";
                        command.Parameters.AddWithValue("@DisplayOrder", index);
                        command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                        command.Parameters.AddWithValue(
                            "@ImageId",
                            requestedOrder[index].ToString("D"));
                        if (command.ExecuteNonQuery() != 1)
                        {
                            throw new InvalidOperationException(
                                "An issue image could not be reordered because it no longer exists.");
                        }
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageOrder",
                            FormatImageOrder(currentOrder),
                            FormatImageOrder(requestedOrder))
                    });
                if (requestedOrder.Count > 0)
                {
                    EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: "order");
                }
                transaction.Commit();
                return true;
            }
        }

        public void UpdateIssueImage(Guid issueId, Guid imageId) => UpdateIssueImage(issueId, imageId, Guid.NewGuid());

        internal void ReplaceIssueImageIdentity(Guid issueId, Guid previousId, Guid newId, Guid operationId)
        {
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"UPDATE IssueImages SET Id = @NewId, RelativePath = @Path
                    WHERE IssueId = @Issue AND Id = @OldId;";
                command.Parameters.AddWithValue("@Issue", issueId.ToString("D"));
                command.Parameters.AddWithValue("@OldId", previousId.ToString("D"));
                command.Parameters.AddWithValue("@NewId", newId.ToString("D"));
                command.Parameters.AddWithValue("@Path", GetRelativeImagePath(issueId, newId));
                if (command.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("The image to replace no longer exists.");
            }
            var now = DateTime.UtcNow;
            UpdateIssueImageTimestamp(connection, transaction, issueId, now);
            InsertHistory(connection, transaction, issueId, IssueHistoryAction.Updated, GetActorName(), now,
                new[] { new IssueHistoryChange("ImageEdited", previousId.ToString("D"), newId.ToString("D")) }, operationId);
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "image:" + previousId.ToString("D"));
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: newId.ToString("D"));
            transaction.Commit();
        }

        internal void UpdateIssueImage(Guid issueId, Guid imageId, Guid operationId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT 1
                          FROM IssueImages
                          WHERE IssueId = @IssueId AND Id = @ImageId;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@ImageId", imageId.ToString("D"));
                    if (command.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "The image could not be updated because it no longer exists.");
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange(
                            "ImageEdited",
                            null,
                            imageId.ToString("D"))
                    }, operationId);
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: imageId.ToString("D"));
                transaction.Commit();
            }
        }

        public IssueImage RemoveIssueImage(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                IssueImage image;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"SELECT RelativePath, CreatedAtUtc
                          FROM IssueImages
                          WHERE IssueId = @IssueId AND Id = @Id;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));

                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            throw new InvalidOperationException(
                                "The snapshot could not be removed because it no longer exists.");
                        }

                        var relativePath = reader.GetString(0);
                        if (!string.Equals(
                            relativePath,
                            GetRelativeImagePath(issueId, imageId),
                            StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid issue image path.");
                        }

                        image = new IssueImage(
                            imageId,
                            issueId,
                            relativePath,
                            ParseUtc(reader.GetString(1)));
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        "DELETE FROM IssueImages WHERE IssueId = @IssueId AND Id = @Id;";
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@Id", imageId.ToString("D"));
                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The snapshot could not be removed because it no longer exists.");
                    }
                }

                var occurredAtUtc = DateTime.UtcNow;
                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Images", imageId.ToString("D"), null)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "image:" + imageId.ToString("D"));
                transaction.Commit();
                return image;
            }
        }

        public static string GetRelativeImagePath(Guid issueId, Guid imageId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (imageId == Guid.Empty)
            {
                throw new ArgumentException("Image ID is required.", nameof(imageId));
            }

            return "images/"
                + issueId.ToString("D")
                + "/"
                + imageId.ToString("D")
                + ".png";
        }

        public static string GetRelativeAttachmentPath(
            Guid issueId,
            Guid attachmentId,
            string fileExtension)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            var ext = (fileExtension ?? string.Empty).Trim().ToLowerInvariant();
            if (ext.Length > 0 && !ext.StartsWith(".", StringComparison.Ordinal))
            {
                ext = "." + ext;
            }

            if (ext.IndexOf('/') >= 0 || ext.IndexOf('\\') >= 0)
            {
                throw new ArgumentException("Invalid file extension.", nameof(fileExtension));
            }

            return "files/"
                + issueId.ToString("D")
                + "/"
                + attachmentId.ToString("D")
                + ext;
        }

        public IList<SavedFilterView> GetSavedFilterViews()
        {
            var result = new List<SavedFilterView>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                var hasRootCauseCol = HasTableColumn(connection, null, "SavedFilterViews", "RootCausesCsv");
                command.CommandText = hasRootCauseCol
                    ? @"SELECT Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                               AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                               VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc, RootCausesCsv
                        FROM SavedFilterViews
                        ORDER BY DisplayOrder, CreatedAtUtc;"
                    : @"SELECT Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                               AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                               VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc
                        FROM SavedFilterViews
                        ORDER BY DisplayOrder, CreatedAtUtc;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new SavedFilterView
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Name = reader.GetString(1),
                            IconTag = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            SearchText = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            StatusesCsv = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                            PrioritiesCsv = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                            AssigneesCsv = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                            DueFiltersCsv = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                            SourcesCsv = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                            TypesCsv = reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                            VisibilityCsv = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                            WatchersCsv = reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
                            DisplayOrder = Convert.ToInt32(reader.GetValue(12), CultureInfo.InvariantCulture),
                            CreatedAtUtc = ParseUtc(reader.GetString(13)),
                            RootCausesCsv = hasRootCauseCol && !reader.IsDBNull(14) ? reader.GetString(14) : string.Empty
                        });
                    }
                }
            }

            return result;
        }

        private static bool HasTableColumn(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            string tableName,
            string columnName)
        {
            using (var check = connection.CreateCommand())
            {
                check.Transaction = transaction;
                check.CommandText = "PRAGMA table_info(" + tableName + ");";
                using (var reader = check.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        public void SaveFilterView(SavedFilterView view)
        {
            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            var name = (view.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Saved view name is required.", nameof(view));
            }

            if (view.Id == Guid.Empty)
            {
                view.Id = Guid.NewGuid();
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText =
                        "SELECT Id, DisplayOrder FROM SavedFilterViews WHERE LOWER(Name) = LOWER(@Name) OR Id = @Id ORDER BY Id <> @Id DESC LIMIT 1;";
                    check.Parameters.AddWithValue("@Name", name);
                    check.Parameters.AddWithValue("@Id", view.Id.ToString("D"));
                    using (var reader = check.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            view.Id = Guid.Parse(reader.GetString(0));
                            view.DisplayOrder = reader.GetInt32(1);
                        }
                    }
                }

                if (view.DisplayOrder <= 0)
                {
                    using (var maxCmd = connection.CreateCommand())
                    {
                        maxCmd.Transaction = transaction;
                        maxCmd.CommandText = "SELECT COALESCE(MAX(DisplayOrder), 0) + 1 FROM SavedFilterViews;";
                        view.DisplayOrder = Convert.ToInt32(maxCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                    }
                }

                var hasRootCauseCol = HasTableColumn(connection, transaction, "SavedFilterViews", "RootCausesCsv");
                if (!hasRootCauseCol && !string.IsNullOrEmpty(view.RootCausesCsv))
                {
                    using (var alter = connection.CreateCommand())
                    {
                        alter.Transaction = transaction;
                        alter.CommandText = "ALTER TABLE SavedFilterViews ADD COLUMN RootCausesCsv TEXT NOT NULL DEFAULT '';";
                        alter.ExecuteNonQuery();
                    }

                    hasRootCauseCol = true;
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandText = hasRootCauseCol
                        ? @"INSERT OR REPLACE INTO SavedFilterViews
                            (Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                             AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv, RootCausesCsv,
                             VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc)
                            VALUES
                            (@Id, @Name, @IconTag, @SearchText, @StatusesCsv, @PrioritiesCsv,
                             @AssigneesCsv, @DueFiltersCsv, @SourcesCsv, @TypesCsv, @RootCausesCsv,
                             @VisibilityCsv, @WatchersCsv, @DisplayOrder, @CreatedAtUtc);"
                        : @"INSERT OR REPLACE INTO SavedFilterViews
                            (Id, Name, IconTag, SearchText, StatusesCsv, PrioritiesCsv,
                             AssigneesCsv, DueFiltersCsv, SourcesCsv, TypesCsv,
                             VisibilityCsv, WatchersCsv, DisplayOrder, CreatedAtUtc)
                            VALUES
                            (@Id, @Name, @IconTag, @SearchText, @StatusesCsv, @PrioritiesCsv,
                             @AssigneesCsv, @DueFiltersCsv, @SourcesCsv, @TypesCsv,
                             @VisibilityCsv, @WatchersCsv, @DisplayOrder, @CreatedAtUtc);";
                    cmd.Parameters.AddWithValue("@Id", view.Id.ToString("D"));
                    cmd.Parameters.AddWithValue("@Name", name);
                    cmd.Parameters.AddWithValue("@IconTag", view.IconTag ?? string.Empty);
                    cmd.Parameters.AddWithValue("@SearchText", view.SearchText ?? string.Empty);
                    cmd.Parameters.AddWithValue("@StatusesCsv", view.StatusesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@PrioritiesCsv", view.PrioritiesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@AssigneesCsv", view.AssigneesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@DueFiltersCsv", view.DueFiltersCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@SourcesCsv", view.SourcesCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@TypesCsv", view.TypesCsv ?? string.Empty);
                    if (hasRootCauseCol)
                    {
                        cmd.Parameters.AddWithValue("@RootCausesCsv", view.RootCausesCsv ?? string.Empty);
                    }
                    cmd.Parameters.AddWithValue("@VisibilityCsv", view.VisibilityCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@WatchersCsv", view.WatchersCsv ?? string.Empty);
                    cmd.Parameters.AddWithValue("@DisplayOrder", view.DisplayOrder);
                    cmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(view.CreatedAtUtc == default(DateTime) ? DateTime.UtcNow : view.CreatedAtUtc));
                    cmd.ExecuteNonQuery();
                }

                transaction.Commit();
            }
        }

        public void DeleteSavedFilterView(Guid viewId)
        {
            if (viewId == Guid.Empty)
            {
                return;
            }

            using (var connection = OpenWriteConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM SavedFilterViews WHERE Id = @Id;";
                command.Parameters.AddWithValue("@Id", viewId.ToString("D"));
                command.ExecuteNonQuery();
            }
        }

        public IList<CustomFieldDefinition> GetCustomFieldDefinitions(bool activeOnly = false)
        {
            var result = new List<CustomFieldDefinition>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = activeOnly
                    ? @"SELECT Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc
                        FROM CustomFieldDefinitions
                        WHERE IsActive = 1
                        ORDER BY DisplayOrder, Name;"
                    : @"SELECT Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc
                        FROM CustomFieldDefinitions
                        ORDER BY DisplayOrder, Name;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new CustomFieldDefinition
                        {
                            Id = Guid.Parse(reader.GetString(0)),
                            Name = reader.GetString(1),
                            FieldType = ParseEnum<CustomFieldType>(reader.GetString(2)),
                            Options = CustomFieldDefinition.ParseOptionsText(
                                reader.IsDBNull(3) ? string.Empty : reader.GetString(3)).ToList(),
                            DisplayOrder = Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture),
                            IsRequired = Convert.ToInt64(reader.GetValue(5), CultureInfo.InvariantCulture) != 0,
                            IsActive = Convert.ToInt64(reader.GetValue(6), CultureInfo.InvariantCulture) != 0,
                            CreatedAtUtc = ParseUtc(reader.GetString(7))
                        });
                    }
                }
            }

            return result;
        }

        public void SaveCustomFieldDefinitions(IList<CustomFieldDefinition> definitions)
        {
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            var normalized = new List<CustomFieldDefinition>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < definitions.Count; index++)
            {
                var item = definitions[index];
                if (item == null || string.IsNullOrWhiteSpace(item.Name))
                {
                    throw new ArgumentException("Each custom field must have a name.", nameof(definitions));
                }

                var trimmedName = item.Name.Trim();
                if (!seenNames.Add(trimmedName))
                {
                    throw new ArgumentException(
                        "Duplicate custom field name: " + trimmedName,
                        nameof(definitions));
                }

                var clone = item.Clone();
                clone.Name = trimmedName;
                clone.DisplayOrder = index;
                if (clone.CreatedAtUtc.Kind != DateTimeKind.Utc)
                {
                    clone.CreatedAtUtc = DateTime.UtcNow;
                }

                normalized.Add(clone);
            }

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var keepIds = new HashSet<Guid>(normalized.Select(d => d.Id));
                var existingIds = new List<Guid>();
                using (var selectCmd = connection.CreateCommand())
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText = "SELECT Id FROM CustomFieldDefinitions;";
                    using (var reader = selectCmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            existingIds.Add(Guid.Parse(reader.GetString(0)));
                        }
                    }
                }

                foreach (var oldId in existingIds)
                {
                    if (!keepIds.Contains(oldId))
                    {
                        using (var delValCmd = connection.CreateCommand())
                        {
                            delValCmd.Transaction = transaction;
                            delValCmd.CommandText =
                                @"DELETE FROM IssueCustomFieldValues WHERE FieldId = @FieldId;
                                  DELETE FROM CustomFieldDefinitions WHERE Id = @FieldId;";
                            delValCmd.Parameters.AddWithValue("@FieldId", oldId.ToString("D"));
                            delValCmd.ExecuteNonQuery();
                        }
                    }
                }

                foreach (var def in normalized)
                {
                    using (var upsertCmd = connection.CreateCommand())
                    {
                        upsertCmd.Transaction = transaction;
                        upsertCmd.CommandText =
                            @"INSERT INTO CustomFieldDefinitions
                                  (Id, Name, FieldType, OptionsText, DisplayOrder, IsRequired, IsActive, CreatedAtUtc)
                              VALUES
                                  (@Id, @Name, @FieldType, @OptionsText, @DisplayOrder, @IsRequired, @IsActive, @CreatedAtUtc)
                              ON CONFLICT(Id) DO UPDATE SET
                                  Name = excluded.Name,
                                  FieldType = excluded.FieldType,
                                  OptionsText = excluded.OptionsText,
                                  DisplayOrder = excluded.DisplayOrder,
                                  IsRequired = excluded.IsRequired,
                                  IsActive = excluded.IsActive;";
                        upsertCmd.Parameters.AddWithValue("@Id", def.Id.ToString("D"));
                        upsertCmd.Parameters.AddWithValue("@Name", def.Name);
                        upsertCmd.Parameters.AddWithValue("@FieldType", def.FieldType.ToString());
                        upsertCmd.Parameters.AddWithValue("@OptionsText", def.OptionsText);
                        upsertCmd.Parameters.AddWithValue("@DisplayOrder", def.DisplayOrder);
                        upsertCmd.Parameters.AddWithValue("@IsRequired", def.IsRequired ? 1 : 0);
                        upsertCmd.Parameters.AddWithValue("@IsActive", def.IsActive ? 1 : 0);
                        upsertCmd.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(def.CreatedAtUtc));
                        upsertCmd.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
        }

        public IssueAttachment AddIssueAttachment(
            Guid issueId,
            Guid attachmentId,
            string originalFileName,
            long fileSizeBytes)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            if (string.IsNullOrWhiteSpace(originalFileName))
            {
                throw new ArgumentException("File name is required.", nameof(originalFileName));
            }

            var safeName = Path.GetFileName(originalFileName.Trim());
            var relativePath = GetRelativeAttachmentPath(
                issueId,
                attachmentId,
                Path.GetExtension(safeName));
            var createdAtUtc = DateTime.UtcNow;

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueAttachments
                              (Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc)
                          SELECT @Id, @IssueId, @OriginalFileName, @RelativePath, @FileSizeBytes, @CreatedAtUtc
                          WHERE EXISTS (SELECT 1 FROM Issues WHERE Id = @IssueId);";
                    command.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    command.Parameters.AddWithValue("@OriginalFileName", safeName);
                    command.Parameters.AddWithValue("@RelativePath", relativePath);
                    command.Parameters.AddWithValue("@FileSizeBytes", fileSizeBytes);
                    command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));

                    if (command.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The file could not be attached because the issue no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, createdAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    createdAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Attachments", null, safeName)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Media", payloadJson: attachmentId.ToString("D"));
                transaction.Commit();
            }

            return new IssueAttachment(
                attachmentId,
                issueId,
                safeName,
                relativePath,
                fileSizeBytes,
                createdAtUtc);
        }

        public IList<IssueAttachment> GetIssueAttachments(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var list = new List<IssueAttachment>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc
                      FROM IssueAttachments
                      WHERE IssueId = @IssueId
                      ORDER BY CreatedAtUtc DESC, rowid DESC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var attId = Guid.Parse(reader.GetString(0));
                        var storedIssueId = Guid.Parse(reader.GetString(1));
                        var origName = reader.GetString(2);
                        var relPath = reader.GetString(3);
                        var expected = GetRelativeAttachmentPath(
                            storedIssueId,
                            attId,
                            Path.GetExtension(origName));
                        if (!string.Equals(relPath, expected, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid attachment path.");
                        }

                        list.Add(new IssueAttachment(
                            attId,
                            storedIssueId,
                            origName,
                            relPath,
                            Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture),
                            ParseUtc(reader.GetString(5))));
                    }
                }
            }

            return list;
        }

        public IDictionary<Guid, int> GetAttachmentCounts()
        {
            var counts = new Dictionary<Guid, int>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT IssueId, COUNT(*)
                      FROM IssueAttachments
                      GROUP BY IssueId;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        Guid issueId;
                        if (Guid.TryParse(reader.GetString(0), out issueId))
                        {
                            counts[issueId] = Convert.ToInt32(
                                reader.GetValue(1),
                                CultureInfo.InvariantCulture);
                        }
                    }
                }
            }

            return counts;
        }

        public IssueAttachment DeleteIssueAttachment(Guid issueId, Guid attachmentId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (attachmentId == Guid.Empty)
            {
                throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
            }

            var occurredAtUtc = DateTime.UtcNow;
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                IssueAttachment attachment = null;
                using (var selectCmd = connection.CreateCommand())
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText =
                        @"SELECT OriginalFileName, RelativePath, FileSizeBytes, CreatedAtUtc
                          FROM IssueAttachments
                          WHERE IssueId = @IssueId AND Id = @Id;";
                    selectCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    selectCmd.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    using (var reader = selectCmd.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            throw new InvalidOperationException(
                                "The attachment could not be deleted because it no longer exists.");
                        }

                        var origName = reader.GetString(0);
                        var relPath = reader.GetString(1);
                        var expected = GetRelativeAttachmentPath(
                            issueId,
                            attachmentId,
                            Path.GetExtension(origName));
                        if (!string.Equals(relPath, expected, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException(
                                "The database contains an invalid attachment path.");
                        }

                        attachment = new IssueAttachment(
                            attachmentId,
                            issueId,
                            origName,
                            relPath,
                            Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture),
                            ParseUtc(reader.GetString(3)));
                    }
                }

                using (var delCmd = connection.CreateCommand())
                {
                    delCmd.Transaction = transaction;
                    delCmd.CommandText =
                        "DELETE FROM IssueAttachments WHERE IssueId = @IssueId AND Id = @Id;";
                    delCmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    delCmd.Parameters.AddWithValue("@Id", attachmentId.ToString("D"));
                    if (delCmd.ExecuteNonQuery() != 1)
                    {
                        throw new InvalidOperationException(
                            "The attachment could not be deleted because it no longer exists.");
                    }
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, occurredAtUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    GetActorName(),
                    occurredAtUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Attachments", attachment.OriginalFileName, null),
                        new IssueHistoryChange("AttachmentRemovedId", attachment.Id.ToString("D"), null)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "MediaDelete", payloadJson: "attachment:" + attachment.Id.ToString("D"));
                transaction.Commit();
                return attachment;
            }
        }

        public IssueComment AddComment(
            Guid issueId,
            string body,
            string author = null,
            DateTime? createdAtUtc = null)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                throw new ArgumentException("Comment text is required.", nameof(body));
            }

            var resolvedAuthor = string.IsNullOrWhiteSpace(author)
                ? GetActorName()
                : author.Trim();
            var timestampUtc = createdAtUtc.HasValue
                ? (createdAtUtc.Value.Kind == DateTimeKind.Utc
                    ? createdAtUtc.Value
                    : createdAtUtc.Value.ToUniversalTime())
                : DateTime.UtcNow;
            var comment = new IssueComment(
                Guid.NewGuid(),
                issueId,
                resolvedAuthor,
                body,
                timestampUtc);

            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var existsCommand = connection.CreateCommand())
                {
                    existsCommand.Transaction = transaction;
                    existsCommand.CommandText = "SELECT 1 FROM Issues WHERE Id = @IssueId;";
                    existsCommand.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                    if (existsCommand.ExecuteScalar() == null)
                    {
                        throw new InvalidOperationException(
                            "The comment could not be saved because the issue no longer exists.");
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText =
                        @"INSERT INTO IssueComments (Id, IssueId, Author, Body, CreatedAtUtc)
                          VALUES (@Id, @IssueId, @Author, @Body, @CreatedAtUtc);";
                    command.Parameters.AddWithValue("@Id", comment.Id.ToString("D"));
                    command.Parameters.AddWithValue("@IssueId", comment.IssueId.ToString("D"));
                    command.Parameters.AddWithValue("@Author", comment.Author);
                    command.Parameters.AddWithValue("@Body", comment.Body);
                    command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(comment.CreatedAtUtc));
                    command.ExecuteNonQuery();
                }

                UpdateIssueImageTimestamp(connection, transaction, issueId, timestampUtc);
                InsertHistory(
                    connection,
                    transaction,
                    issueId,
                    IssueHistoryAction.Updated,
                    resolvedAuthor,
                    timestampUtc,
                    new List<IssueHistoryChange>
                    {
                        new IssueHistoryChange("Comment", null, comment.Body)
                    });
                EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Comment", payloadJson: comment.Id.ToString("D"));
                transaction.Commit();
            }

            return comment;
        }

        public IList<IssueComment> GetComments(Guid issueId)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            var comments = new List<IssueComment>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT Id, IssueId, Author, Body, CreatedAtUtc
                      FROM IssueComments
                      WHERE IssueId = @IssueId
                      ORDER BY CreatedAtUtc ASC, rowid ASC;";
                command.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        comments.Add(new IssueComment(
                            Guid.Parse(reader.GetString(0)),
                            Guid.Parse(reader.GetString(1)),
                            reader.GetString(2),
                            reader.GetString(3),
                            ParseUtc(reader.GetString(4))));
                    }
                }
            }

            return comments;
        }

        public IDictionary<Guid, int> GetCommentCounts()
        {
            var counts = new Dictionary<Guid, int>();
            using (var connection = OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    @"SELECT IssueId, COUNT(*)
                      FROM IssueComments
                      GROUP BY IssueId;";

                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var issueId = Guid.Parse(reader.GetString(0));
                        var count = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture);
                        counts[issueId] = count;
                    }
                }
            }

            return counts;
        }

    }
}
