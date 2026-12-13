using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    public sealed partial class IssueDatabase
    {
        // ---------------- Cloud-Direct Sync State & Outbox (Schema v22/v23) ----------------

        internal void GetCloudSyncState(out string projectId, out string buildingId, out long lastRevision, out DateTime? lastSyncedAtUtc)
        {
            GetCloudSyncState(out projectId, out buildingId, out lastRevision, out _, out lastSyncedAtUtc);
        }

        internal void GetCloudSyncState(
            out string projectId,
            out string buildingId,
            out long lastAppliedRevision,
            out long lastPushedRevision,
            out DateTime? lastSyncedAtUtc)
        {
            projectId = string.Empty;
            buildingId = string.Empty;
            lastAppliedRevision = 0;
            lastPushedRevision = 0;
            lastSyncedAtUtc = null;

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc FROM CloudSyncState WHERE Id = 1 LIMIT 1;";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return;
            projectId = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            buildingId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            lastAppliedRevision = reader.IsDBNull(2) ? 0L : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture);
            lastPushedRevision = reader.IsDBNull(3) ? 0L : Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture);
            if (!reader.IsDBNull(4))
            {
                var stamp = reader.GetString(4);
                if (!string.IsNullOrWhiteSpace(stamp))
                {
                    lastSyncedAtUtc = ParseUtc(stamp);
                }
            }
        }

        internal void SetCloudSyncState(string projectId, string buildingId, long lastRevision, DateTime? lastSyncedAtUtc)
        {
            if (IsReadOnly) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"INSERT INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc)
                      VALUES (1, @ProjectId, @BuildingId, @LastRevision, @LastRevision, @LastSyncedAtUtc)
                      ON CONFLICT(Id) DO UPDATE SET
                          ProjectId = excluded.ProjectId,
                          BuildingId = excluded.BuildingId,
                          LastRevision = excluded.LastRevision,
                          LastPushedRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN MAX(CloudSyncState.LastPushedRevision, excluded.LastRevision)
                              ELSE excluded.LastRevision
                          END,
                          LastSyncedAtUtc = excluded.LastSyncedAtUtc;";
                cmd.Parameters.AddWithValue("@ProjectId", (projectId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@BuildingId", (buildingId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@LastRevision", Math.Max(0L, lastRevision));
                cmd.Parameters.AddWithValue("@LastSyncedAtUtc", lastSyncedAtUtc.HasValue ? (object)FormatUtc(lastSyncedAtUtc.Value) : DBNull.Value);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void SetCloudLastPushedRevision(string projectId, string buildingId, long pushedRevision, DateTime? pushedAtUtc)
        {
            if (IsReadOnly) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                // R03: Never advance LastRevision (LastAppliedRevision) on Push ACK.
                cmd.CommandText =
                    @"INSERT INTO CloudSyncState (Id, ProjectId, BuildingId, LastRevision, LastPushedRevision, LastSyncedAtUtc)
                      VALUES (1, @ProjectId, @BuildingId, 0, @LastPushedRevision, @LastSyncedAtUtc)
                      ON CONFLICT(Id) DO UPDATE SET
                          ProjectId = excluded.ProjectId,
                          BuildingId = excluded.BuildingId,
                          LastRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN CloudSyncState.LastRevision
                              ELSE 0
                          END,
                          LastPushedRevision = CASE
                              WHEN UPPER(CloudSyncState.ProjectId) = UPPER(excluded.ProjectId)
                               AND UPPER(CloudSyncState.BuildingId) = UPPER(excluded.BuildingId)
                              THEN MAX(CloudSyncState.LastPushedRevision, excluded.LastPushedRevision)
                              ELSE excluded.LastPushedRevision
                          END,
                          LastSyncedAtUtc = COALESCE(excluded.LastSyncedAtUtc, CloudSyncState.LastSyncedAtUtc);";
                cmd.Parameters.AddWithValue("@ProjectId", (projectId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@BuildingId", (buildingId ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@LastPushedRevision", Math.Max(0L, pushedRevision));
                cmd.Parameters.AddWithValue("@LastSyncedAtUtc", pushedAtUtc.HasValue ? (object)FormatUtc(pushedAtUtc.Value) : DBNull.Value);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal int GetPendingCloudMutationCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingCloudMutations WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingCloudMutations;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<PendingCloudMutation> GetPendingCloudMutations(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            var result = new List<PendingCloudMutation>();
            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = scoped
                ? @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                           ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                    FROM PendingCloudMutations
                    WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                    ORDER BY Seq ASC;"
                : @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                           ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                    FROM PendingCloudMutations
                    ORDER BY Seq ASC;";
            if (scoped)
            {
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var parsed = ReadPendingCloudMutation(reader);
                if (parsed != null) result.Add(parsed);
            }
            return result;
        }

        private static PendingCloudMutation ReadPendingCloudMutation(SQLiteDataReader reader)
        {
            if (!Guid.TryParse(reader.GetString(1), out var mutationId)) return null;
            if (!Guid.TryParse(reader.GetString(4), out var issueId)) return null;
            return new PendingCloudMutation
            {
                Seq = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                MutationId = mutationId,
                ProjectId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                BuildingId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                IssueId = issueId,
                Kind = reader.GetString(5),
                State = reader.IsDBNull(6) ? "Pending" : reader.GetString(6),
                InFlightBatchId = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                MutationVersion = reader.IsDBNull(8) ? 1L : Convert.ToInt64(reader.GetValue(8), CultureInfo.InvariantCulture),
                ChangedFields = DeserializeStringList(reader.IsDBNull(9) ? null : reader.GetString(9)),
                PayloadJson = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                CreatedAtUtc = ParseUtc(reader.GetString(11)),
                AttemptCount = reader.IsDBNull(12) ? 0 : Convert.ToInt32(reader.GetValue(12), CultureInfo.InvariantCulture),
                LastError = reader.IsDBNull(13) ? string.Empty : reader.GetString(13)
            };
        }

        internal IList<PendingCloudMutation> ClaimPendingCloudMutations(string projectId, string buildingId, string batchId, int maxIssues = 0)
        {
            if (IsReadOnly) return new List<PendingCloudMutation>();
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var cleanBatch = (batchId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld) || string.IsNullOrEmpty(cleanBatch))
            {
                return new List<PendingCloudMutation>();
            }

            var claimed = new List<PendingCloudMutation>();
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                // 1. Recover any stale InFlight rows left by an aborted/crashed sync run for this building.
                using (var recover = connection.CreateCommand())
                {
                    recover.Transaction = transaction;
                    recover.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending', InFlightBatchId = NULL
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'InFlight';";
                    recover.Parameters.AddWithValue("@ProjectId", proj);
                    recover.Parameters.AddWithValue("@BuildingId", bld);
                    recover.ExecuteNonQuery();
                }

                // 2. Adopt legacy unscoped rows ONLY when the database has not previously bound to a different building.
                string stateProj = string.Empty, stateBld = string.Empty;
                using (var stateCmd = connection.CreateCommand())
                {
                    stateCmd.Transaction = transaction;
                    stateCmd.CommandText = "SELECT ProjectId, BuildingId FROM CloudSyncState WHERE Id = 1 LIMIT 1;";
                    using var sr = stateCmd.ExecuteReader();
                    if (sr.Read())
                    {
                        stateProj = sr.IsDBNull(0) ? string.Empty : sr.GetString(0);
                        stateBld = sr.IsDBNull(1) ? string.Empty : sr.GetString(1);
                    }
                }

                var canAdoptUnscoped =
                    (string.IsNullOrWhiteSpace(stateProj) && string.IsNullOrWhiteSpace(stateBld))
                    || (string.Equals(stateProj, proj, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(stateBld, bld, StringComparison.OrdinalIgnoreCase));
                if (canAdoptUnscoped)
                {
                    using var adopt = connection.CreateCommand();
                    adopt.Transaction = transaction;
                    adopt.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET ProjectId = @ProjectId, BuildingId = @BuildingId, State = 'Pending', InFlightBatchId = NULL
                          WHERE ProjectId = '' AND BuildingId = '';";
                    adopt.Parameters.AddWithValue("@ProjectId", proj);
                    adopt.Parameters.AddWithValue("@BuildingId", bld);
                    adopt.ExecuteNonQuery();
                }

                // R04: When chunking, cap distinct IssueIds claimed per batch without splitting one issue across batches.
                HashSet<Guid> allowedIssueIds = null;
                if (maxIssues > 0)
                {
                    allowedIssueIds = new HashSet<Guid>();
                    using var capCmd = connection.CreateCommand();
                    capCmd.Transaction = transaction;
                    capCmd.CommandText =
                        @"SELECT IssueId
                          FROM PendingCloudMutations
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending'
                          GROUP BY IssueId
                          ORDER BY MIN(Seq) ASC
                          LIMIT @MaxIssues;";
                    capCmd.Parameters.AddWithValue("@ProjectId", proj);
                    capCmd.Parameters.AddWithValue("@BuildingId", bld);
                    capCmd.Parameters.AddWithValue("@MaxIssues", maxIssues);
                    using var cr = capCmd.ExecuteReader();
                    while (cr.Read())
                    {
                        if (Guid.TryParse(cr.GetString(0), out var gid) && gid != Guid.Empty)
                        {
                            allowedIssueIds.Add(gid);
                        }
                    }

                    if (allowedIssueIds.Count == 0)
                    {
                        transaction.Commit();
                        return claimed;
                    }
                }

                // 3. Read Pending rows for this exact binding and atomically mark them InFlight.
                using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText =
                        @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                                 ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                          FROM PendingCloudMutations
                          WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending'
                          ORDER BY Seq ASC;";
                    select.Parameters.AddWithValue("@ProjectId", proj);
                    select.Parameters.AddWithValue("@BuildingId", bld);
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var parsed = ReadPendingCloudMutation(reader);
                        if (parsed != null && (allowedIssueIds == null || allowedIssueIds.Contains(parsed.IssueId)))
                        {
                            claimed.Add(parsed);
                        }
                    }
                }

                if (claimed.Count > 0)
                {
                    using var mark = connection.CreateCommand();
                    mark.Transaction = transaction;
                    mark.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'InFlight', InFlightBatchId = @BatchId
                          WHERE Seq = @Seq AND State = 'Pending';";
                    mark.Parameters.AddWithValue("@BatchId", cleanBatch);
                    var pSeq = mark.Parameters.AddWithValue("@Seq", 0L);
                    foreach (var row in claimed)
                    {
                        pSeq.Value = row.Seq;
                        mark.ExecuteNonQuery();
                        row.State = "InFlight";
                        row.InFlightBatchId = cleanBatch;
                    }
                }

                transaction.Commit();
            }

            return claimed;
        }

        internal void CompleteInFlightCloudMutations(string batchId, IEnumerable<PendingCloudMutation> claimedRows)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId) || claimedRows == null) return;
            var targets = claimedRows.Where(r => r != null && r.Seq > 0).ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                // R02: Delete ONLY the exact MutationVersion acknowledged for this batch.
                cmd.CommandText =
                    @"DELETE FROM PendingCloudMutations
                      WHERE Seq = @Seq
                        AND State = 'InFlight'
                        AND InFlightBatchId = @BatchId
                        AND MutationVersion = @MutationVersion;";
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                var pVer = cmd.Parameters.AddWithValue("@MutationVersion", 1L);
                foreach (var row in targets)
                {
                    pSeq.Value = row.Seq;
                    pVer.Value = row.MutationVersion;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void ReleaseInFlightCloudMutations(string batchId, string error, bool incrementAttempts)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId)) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                if (incrementAttempts)
                {
                    cmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending',
                              InFlightBatchId = NULL,
                              AttemptCount = AttemptCount + 1,
                              LastError = @Err
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight';";
                    cmd.Parameters.AddWithValue("@Err", (error ?? string.Empty).Trim());
                }
                else
                {
                    cmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET State = 'Pending',
                              InFlightBatchId = NULL
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight';";
                }
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void DeleteInFlightCloudMutationsForIssue(string batchId, Guid issueId)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId) || issueId == Guid.Empty) return;
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingCloudMutations
                      WHERE InFlightBatchId = @BatchId
                        AND State = 'InFlight'
                        AND IssueId = @IssueId;";
                cmd.Parameters.AddWithValue("@BatchId", batchId.Trim());
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        // ---------------- R05: 403 Quarantine & Recovery (Schema v24) ----------------

        internal int QuarantineInFlightCloudMutations(string batchId, IEnumerable<Guid> issueIds, string reason, string scope)
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(batchId)) return 0;
            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var cleanBatch = batchId.Trim();
            var cleanReason = (reason ?? string.Empty).Trim();
            var cleanScope = string.IsNullOrWhiteSpace(scope) ? "IssueRbac" : scope.Trim();
            var quarantinedAt = FormatUtc(DateTime.UtcNow);
            var candidates = new List<PendingCloudMutation>();

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText =
                        @"SELECT Seq, MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion,
                                 ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError
                          FROM PendingCloudMutations
                          WHERE InFlightBatchId = @BatchId AND State = 'InFlight'
                          ORDER BY Seq ASC;";
                    select.Parameters.AddWithValue("@BatchId", cleanBatch);
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                    {
                        var row = ReadPendingCloudMutation(reader);
                        if (row != null && (filter == null || filter.Contains(row.IssueId)))
                        {
                            candidates.Add(row);
                        }
                    }
                }

                if (candidates.Count == 0)
                {
                    transaction.Commit();
                    return 0;
                }

                using (var ins = connection.CreateCommand())
                {
                    ins.Transaction = transaction;
                    ins.CommandText =
                        @"INSERT INTO QuarantinedCloudMutations
                          (MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope)
                          VALUES (@MutationId, @ProjectId, @BuildingId, @IssueId, @Kind, @ChangedFieldsJson, @PayloadJson, @CreatedAtUtc, @QuarantinedAtUtc, @Reason, @Scope);";
                    var pMutId = ins.Parameters.AddWithValue("@MutationId", string.Empty);
                    var pProj = ins.Parameters.AddWithValue("@ProjectId", string.Empty);
                    var pBld = ins.Parameters.AddWithValue("@BuildingId", string.Empty);
                    var pIss = ins.Parameters.AddWithValue("@IssueId", string.Empty);
                    var pKind = ins.Parameters.AddWithValue("@Kind", string.Empty);
                    var pFields = ins.Parameters.AddWithValue("@ChangedFieldsJson", (object)DBNull.Value);
                    var pPayload = ins.Parameters.AddWithValue("@PayloadJson", (object)DBNull.Value);
                    var pCreated = ins.Parameters.AddWithValue("@CreatedAtUtc", string.Empty);
                    ins.Parameters.AddWithValue("@QuarantinedAtUtc", quarantinedAt);
                    ins.Parameters.AddWithValue("@Reason", string.IsNullOrEmpty(cleanReason) ? (object)DBNull.Value : cleanReason);
                    ins.Parameters.AddWithValue("@Scope", cleanScope);

                    using var del = connection.CreateCommand();
                    del.Transaction = transaction;
                    del.CommandText = "DELETE FROM PendingCloudMutations WHERE Seq = @Seq AND State = 'InFlight' AND InFlightBatchId = @BatchId;";
                    del.Parameters.AddWithValue("@BatchId", cleanBatch);
                    var pDelSeq = del.Parameters.AddWithValue("@Seq", 0L);

                    foreach (var row in candidates)
                    {
                        var cfJson = row.ChangedFields != null && row.ChangedFields.Count > 0
                            ? SerializeStringList(row.ChangedFields)
                            : null;
                        pMutId.Value = row.MutationId.ToString("D");
                        pProj.Value = row.ProjectId ?? string.Empty;
                        pBld.Value = row.BuildingId ?? string.Empty;
                        pIss.Value = row.IssueId.ToString("D");
                        pKind.Value = row.Kind ?? string.Empty;
                        pFields.Value = string.IsNullOrEmpty(cfJson) ? (object)DBNull.Value : cfJson;
                        pPayload.Value = string.IsNullOrEmpty(row.PayloadJson) ? (object)DBNull.Value : row.PayloadJson;
                        pCreated.Value = FormatUtc(row.CreatedAtUtc);
                        ins.ExecuteNonQuery();

                        pDelSeq.Value = row.Seq;
                        del.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }

            return candidates.Count;
        }

        internal int GetQuarantinedCloudMutationCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM QuarantinedCloudMutations WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM QuarantinedCloudMutations;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<QuarantinedCloudMutation> GetQuarantinedCloudMutations(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            var result = new List<QuarantinedCloudMutation>();
            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = scoped
                ? @"SELECT Id, MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope
                    FROM QuarantinedCloudMutations
                    WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                    ORDER BY Id ASC;"
                : @"SELECT Id, MutationId, ProjectId, BuildingId, IssueId, Kind, ChangedFieldsJson, PayloadJson, CreatedAtUtc, QuarantinedAtUtc, Reason, Scope
                    FROM QuarantinedCloudMutations
                    ORDER BY Id ASC;";
            if (scoped)
            {
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(1), out var mutId)) continue;
                if (!Guid.TryParse(reader.GetString(4), out var issueId)) continue;
                result.Add(new QuarantinedCloudMutation
                {
                    Id = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                    MutationId = mutId,
                    ProjectId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    BuildingId = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    IssueId = issueId,
                    Kind = reader.GetString(5),
                    ChangedFields = DeserializeStringList(reader.IsDBNull(6) ? null : reader.GetString(6)),
                    PayloadJson = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    CreatedAtUtc = ParseUtc(reader.GetString(8)),
                    QuarantinedAtUtc = ParseUtc(reader.GetString(9)),
                    Reason = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                    Scope = reader.IsDBNull(11) ? "IssueRbac" : reader.GetString(11)
                });
            }
            return result;
        }

        internal int RequeueQuarantinedCloudMutations(string projectId, string buildingId, IEnumerable<Guid> issueIds = null)
        {
            if (IsReadOnly) return 0;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return 0;

            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var toRestore = GetQuarantinedCloudMutations(proj, bld)
                .Where(q => filter == null || filter.Contains(q.IssueId))
                .ToList();
            if (toRestore.Count == 0) return 0;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                using var del = connection.CreateCommand();
                del.Transaction = transaction;
                del.CommandText = "DELETE FROM QuarantinedCloudMutations WHERE Id = @Id;";
                var pDelId = del.Parameters.AddWithValue("@Id", 0L);

                foreach (var q in toRestore)
                {
                    var cfJson = q.ChangedFields != null && q.ChangedFields.Count > 0
                        ? SerializeStringList(q.ChangedFields)
                        : null;
                    InsertOutboxRow(
                        connection,
                        transaction,
                        q.ProjectId,
                        q.BuildingId,
                        q.IssueId.ToString("D"),
                        q.Kind,
                        cfJson,
                        q.PayloadJson,
                        FormatUtc(q.CreatedAtUtc));

                    pDelId.Value = q.Id;
                    del.ExecuteNonQuery();
                }

                transaction.Commit();
            }

            return toRestore.Count;
        }

        internal int DiscardQuarantinedCloudMutations(string projectId, string buildingId, IEnumerable<Guid> issueIds = null)
        {
            if (IsReadOnly) return 0;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return 0;

            HashSet<Guid> filter = null;
            if (issueIds != null)
            {
                filter = new HashSet<Guid>(issueIds.Where(g => g != Guid.Empty));
                if (filter.Count == 0) return 0;
            }

            var targets = GetQuarantinedCloudMutations(proj, bld)
                .Where(q => filter == null || filter.Contains(q.IssueId))
                .ToList();
            if (targets.Count == 0) return 0;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM QuarantinedCloudMutations WHERE Id = @Id;";
                var pId = cmd.Parameters.AddWithValue("@Id", 0L);
                foreach (var t in targets)
                {
                    pId.Value = t.Id;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            return targets.Count;
        }

        // ---------------- R06: Persistent Media Download Retry Queue (Schema v24) ----------------

        internal void UpsertPendingMediaDownload(PendingMediaDownload item)
        {
            if (IsReadOnly || item == null || item.IssueId == Guid.Empty || item.MediaId == Guid.Empty) return;
            var proj = (item.ProjectId ?? string.Empty).Trim();
            var bld = (item.BuildingId ?? string.Empty).Trim();
            var kind = string.Equals(item.Kind, "attachment", StringComparison.OrdinalIgnoreCase) ? "attachment" : "image";
            var nowText = FormatUtc(DateTime.UtcNow);
            var createdText = FormatUtc(item.CreatedAtUtc == default ? DateTime.UtcNow : item.CreatedAtUtc);

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"INSERT INTO PendingMediaDownloads
                      (ProjectId, BuildingId, IssueId, MediaId, Kind, MediaUrl, ImageRole, DisplayOrder, FileName, CreatedAtUtc, AttemptCount, LastError, UpdatedAtUtc)
                      VALUES (@ProjectId, @BuildingId, @IssueId, @MediaId, @Kind, @MediaUrl, @ImageRole, @DisplayOrder, @FileName, @CreatedAtUtc, 1, @LastError, @UpdatedAtUtc)
                      ON CONFLICT(ProjectId, BuildingId, IssueId, MediaId, Kind) DO UPDATE SET
                          MediaUrl = CASE WHEN excluded.MediaUrl <> '' THEN excluded.MediaUrl ELSE PendingMediaDownloads.MediaUrl END,
                          ImageRole = CASE WHEN excluded.ImageRole IS NOT NULL AND excluded.ImageRole <> '' THEN excluded.ImageRole ELSE PendingMediaDownloads.ImageRole END,
                          DisplayOrder = excluded.DisplayOrder,
                          FileName = CASE WHEN excluded.FileName IS NOT NULL AND excluded.FileName <> '' THEN excluded.FileName ELSE PendingMediaDownloads.FileName END,
                          AttemptCount = PendingMediaDownloads.AttemptCount + 1,
                          LastError = excluded.LastError,
                          UpdatedAtUtc = excluded.UpdatedAtUtc;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", item.IssueId.ToString("D"));
                cmd.Parameters.AddWithValue("@MediaId", item.MediaId.ToString("D"));
                cmd.Parameters.AddWithValue("@Kind", kind);
                cmd.Parameters.AddWithValue("@MediaUrl", (item.MediaUrl ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("@ImageRole", string.IsNullOrWhiteSpace(item.ImageRole) ? (object)DBNull.Value : item.ImageRole.Trim());
                cmd.Parameters.AddWithValue("@DisplayOrder", item.DisplayOrder);
                cmd.Parameters.AddWithValue("@FileName", string.IsNullOrWhiteSpace(item.FileName) ? (object)DBNull.Value : item.FileName.Trim());
                cmd.Parameters.AddWithValue("@CreatedAtUtc", createdText);
                cmd.Parameters.AddWithValue("@LastError", string.IsNullOrWhiteSpace(item.LastError) ? (object)DBNull.Value : item.LastError.Trim());
                cmd.Parameters.AddWithValue("@UpdatedAtUtc", nowText);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void RemovePendingMediaDownload(string projectId, string buildingId, Guid issueId, Guid mediaId, string kind)
        {
            if (IsReadOnly || issueId == Guid.Empty || mediaId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var cleanKind = string.Equals(kind, "attachment", StringComparison.OrdinalIgnoreCase) ? "attachment" : "image";

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingMediaDownloads
                      WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND IssueId = @IssueId
                        AND MediaId = @MediaId
                        AND Kind = @Kind;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.Parameters.AddWithValue("@MediaId", mediaId.ToString("D"));
                cmd.Parameters.AddWithValue("@Kind", cleanKind);
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void RemovePendingMediaDownloadsForIssue(string projectId, string buildingId, Guid issueId)
        {
            if (IsReadOnly || issueId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText =
                    @"DELETE FROM PendingMediaDownloads
                      WHERE UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND IssueId = @IssueId;";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal int GetPendingMediaDownloadCount(string projectId = null, string buildingId = null)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            if (scoped)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingMediaDownloads WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId);";
                cmd.Parameters.AddWithValue("@ProjectId", proj);
                cmd.Parameters.AddWithValue("@BuildingId", bld);
            }
            else
            {
                cmd.CommandText = "SELECT COUNT(*) FROM PendingMediaDownloads;";
            }
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        internal IList<PendingMediaDownload> GetPendingMediaDownloads(string projectId, string buildingId)
        {
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var result = new List<PendingMediaDownload>();
            if (string.IsNullOrEmpty(proj) || string.IsNullOrEmpty(bld)) return result;

            using var connection = OpenConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                @"SELECT Id, ProjectId, BuildingId, IssueId, MediaId, Kind, MediaUrl, ImageRole, DisplayOrder, FileName, CreatedAtUtc, AttemptCount, LastError, UpdatedAtUtc
                  FROM PendingMediaDownloads
                  WHERE UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId)
                  ORDER BY AttemptCount ASC, Id ASC;";
            cmd.Parameters.AddWithValue("@ProjectId", proj);
            cmd.Parameters.AddWithValue("@BuildingId", bld);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(3), out var issueId)) continue;
                if (!Guid.TryParse(reader.GetString(4), out var mediaId)) continue;
                result.Add(new PendingMediaDownload
                {
                    Id = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                    ProjectId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    BuildingId = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    IssueId = issueId,
                    MediaId = mediaId,
                    Kind = reader.GetString(5),
                    MediaUrl = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    ImageRole = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    DisplayOrder = reader.IsDBNull(8) ? 0 : Convert.ToInt32(reader.GetValue(8), CultureInfo.InvariantCulture),
                    FileName = reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                    CreatedAtUtc = ParseUtc(reader.GetString(10)),
                    AttemptCount = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader.GetValue(11), CultureInfo.InvariantCulture),
                    LastError = reader.IsDBNull(12) ? string.Empty : reader.GetString(12),
                    UpdatedAtUtc = ParseUtc(reader.GetString(13))
                });
            }
            return result;
        }

        internal void RemovePendingCloudMutations(IEnumerable<long> seqs)
        {
            if (IsReadOnly || seqs == null) return;
            var targets = seqs.Where(s => s > 0).Distinct().ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingCloudMutations WHERE Seq = @Seq;";
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                foreach (var seq in targets)
                {
                    pSeq.Value = seq;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void DeletePendingCloudMutationsForIssue(Guid issueId, string projectId = null, string buildingId = null)
        {
            if (IsReadOnly || issueId == Guid.Empty) return;
            var proj = (projectId ?? string.Empty).Trim();
            var bld = (buildingId ?? string.Empty).Trim();
            var scoped = !string.IsNullOrEmpty(proj) && !string.IsNullOrEmpty(bld);

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = scoped
                    ? "DELETE FROM PendingCloudMutations WHERE IssueId = @IssueId AND UPPER(ProjectId) = UPPER(@ProjectId) AND UPPER(BuildingId) = UPPER(@BuildingId) AND State = 'Pending';"
                    : "DELETE FROM PendingCloudMutations WHERE IssueId = @IssueId AND State = 'Pending';";
                cmd.Parameters.AddWithValue("@IssueId", issueId.ToString("D"));
                if (scoped)
                {
                    cmd.Parameters.AddWithValue("@ProjectId", proj);
                    cmd.Parameters.AddWithValue("@BuildingId", bld);
                }
                cmd.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        internal void IncrementPendingMutationAttempts(IEnumerable<long> seqs, string error)
        {
            if (IsReadOnly || seqs == null) return;
            var targets = seqs.Where(s => s > 0).Distinct().ToList();
            if (targets.Count == 0) return;

            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "UPDATE PendingCloudMutations SET AttemptCount = AttemptCount + 1, LastError = @Err WHERE Seq = @Seq;";
                cmd.Parameters.AddWithValue("@Err", (error ?? string.Empty).Trim());
                var pSeq = cmd.Parameters.AddWithValue("@Seq", 0L);
                foreach (var seq in targets)
                {
                    pSeq.Value = seq;
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        internal void EnqueueCloudUpsert(Guid issueId, string projectId = null, string buildingId = null)
        {
            if (IsReadOnly || issueId == Guid.Empty || !CloudOutboxEnabled) return;
            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            EnqueueCloudMutationInTransaction(connection, transaction, issueId, "Upsert", forceWhenSuppressed: false, projectIdOverride: projectId, buildingIdOverride: buildingId);
            transaction.Commit();
        }

        internal void UpdateIssueFromCloudSnapshot(Issue issue)
        {
            if (issue == null) throw new ArgumentNullException(nameof(issue));
            if (IsReadOnly) return;

            using var connection = OpenWriteConnection();
            using var transaction = connection.BeginTransaction();
            var previous = GetIssue(connection, transaction, issue.Id, required: false);
            if (previous == null)
            {
                transaction.Commit();
                return;
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    @"UPDATE Issues
                      SET Title = @Title,
                          Description = @Description,
                          Status = @Status,
                          Priority = @Priority,
                          Assignee = @Assignee,
                          UpdatedAtUtc = @UpdatedAtUtc,
                          SourceType = @SourceType,
                          SourceReference = @SourceReference,
                          ViewpointReference = @ViewpointReference,
                          DueDate = @DueDate,
                          Level = @Level,
                          Location = @Location,
                          RootCause = @RootCause,
                          PinX = @PinX,
                          PinY = @PinY,
                          PinZ = @PinZ,
                          IssueType = @IssueType,
                          IssueSubtype = @IssueSubtype,
                          StartDate = @StartDate,
                          IsPublished = @IsPublished,
                          CoordinateMode = @CoordinateMode,
                          PinMetersX = @PinMetersX,
                          PinMetersY = @PinMetersY,
                          PinMetersZ = @PinMetersZ,
                          CameraJson = @CameraJson,
                          ElementRefsJson = @ElementRefsJson,
                          CreatedBy = @CreatedBy,
                          UpdatedBy = @UpdatedBy,
                          ClosedBy = @ClosedBy,
                          ClosedAtUtc = @ClosedAtUtc
                      WHERE Id = @Id;";
                AddIssueParameters(command, issue, false);
                command.ExecuteNonQuery();
            }

            ReplaceWatchers(connection, transaction, issue.Id, issue.Watchers);
            ReplaceCustomFieldValues(connection, transaction, issue.Id, issue.CustomFieldValues);
            transaction.Commit();
        }

        private void EnqueueCloudMutationInTransaction(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            Guid issueId,
            string kind,
            IEnumerable<string> changedFields = null,
            string payloadJson = null,
            bool forceWhenSuppressed = false,
            string projectIdOverride = null,
            string buildingIdOverride = null)
        {
            if (!CloudOutboxEnabled || issueId == Guid.Empty) return;
            if (!forceWhenSuppressed && _suppressMutationDepth.Value > 0) return;

            var proj = (projectIdOverride ?? CloudOutboxProjectId ?? string.Empty).Trim();
            var bld = (buildingIdOverride ?? CloudOutboxBuildingId ?? string.Empty).Trim();
            var issueKey = issueId.ToString("D");
            var nowText = FormatUtc(DateTime.UtcNow);
            var cleanPayload = payloadJson ?? string.Empty;

            if (kind == "Delete")
            {
                using (var del = connection.CreateCommand())
                {
                    del.Transaction = transaction;
                    del.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND State = 'Pending';";
                    del.Parameters.AddWithValue("@IssueId", issueKey);
                    del.Parameters.AddWithValue("@ProjectId", proj);
                    del.Parameters.AddWithValue("@BuildingId", bld);
                    del.ExecuteNonQuery();
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Delete", null, cleanPayload, nowText);
                return;
            }

            if (kind == "Upsert")
            {
                using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText =
                        @"SELECT 1 FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Upsert'
                            AND State = 'Pending'
                          LIMIT 1;";
                    check.Parameters.AddWithValue("@IssueId", issueKey);
                    check.Parameters.AddWithValue("@ProjectId", proj);
                    check.Parameters.AddWithValue("@BuildingId", bld);
                    if (check.ExecuteScalar() != null) return;
                }

                using (var delPatch = connection.CreateCommand())
                {
                    delPatch.Transaction = transaction;
                    delPatch.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Patch'
                            AND State = 'Pending';";
                    delPatch.Parameters.AddWithValue("@IssueId", issueKey);
                    delPatch.Parameters.AddWithValue("@ProjectId", proj);
                    delPatch.Parameters.AddWithValue("@BuildingId", bld);
                    delPatch.ExecuteNonQuery();
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Upsert", null, cleanPayload, nowText);
                return;
            }

            if (kind == "Patch")
            {
                var normalizedFields = (changedFields ?? Array.Empty<string>())
                    .Where(f => !string.IsNullOrWhiteSpace(f))
                    .Select(f => f.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (normalizedFields.Count == 0) return;

                using (var upsertCheck = connection.CreateCommand())
                {
                    upsertCheck.Transaction = transaction;
                    upsertCheck.CommandText =
                        @"SELECT 1 FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind IN ('Upsert', 'Delete')
                            AND State = 'Pending'
                          LIMIT 1;";
                    upsertCheck.Parameters.AddWithValue("@IssueId", issueKey);
                    upsertCheck.Parameters.AddWithValue("@ProjectId", proj);
                    upsertCheck.Parameters.AddWithValue("@BuildingId", bld);
                    if (upsertCheck.ExecuteScalar() != null) return;
                }

                long existingSeq = 0;
                List<string> mergedFields = null;
                using (var patchCheck = connection.CreateCommand())
                {
                    patchCheck.Transaction = transaction;
                    patchCheck.CommandText =
                        @"SELECT Seq, ChangedFieldsJson FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Patch'
                            AND State = 'Pending'
                          ORDER BY Seq ASC
                          LIMIT 1;";
                    patchCheck.Parameters.AddWithValue("@IssueId", issueKey);
                    patchCheck.Parameters.AddWithValue("@ProjectId", proj);
                    patchCheck.Parameters.AddWithValue("@BuildingId", bld);
                    using var r = patchCheck.ExecuteReader();
                    if (r.Read())
                    {
                        existingSeq = Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture);
                        mergedFields = DeserializeStringList(r.IsDBNull(1) ? null : r.GetString(1));
                    }
                }

                if (existingSeq > 0)
                {
                    foreach (var f in normalizedFields)
                    {
                        if (!mergedFields.Contains(f, StringComparer.OrdinalIgnoreCase))
                        {
                            mergedFields.Add(f);
                        }
                    }

                    using var updateCmd = connection.CreateCommand();
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText =
                        @"UPDATE PendingCloudMutations
                          SET ChangedFieldsJson = @Fields,
                              CreatedAtUtc = @Utc,
                              MutationVersion = MutationVersion + 1
                          WHERE Seq = @Seq AND State = 'Pending';";
                    updateCmd.Parameters.AddWithValue("@Fields", SerializeStringList(mergedFields));
                    updateCmd.Parameters.AddWithValue("@Utc", nowText);
                    updateCmd.Parameters.AddWithValue("@Seq", existingSeq);
                    updateCmd.ExecuteNonQuery();
                    return;
                }

                InsertOutboxRow(connection, transaction, proj, bld, issueKey, "Patch", SerializeStringList(normalizedFields), cleanPayload, nowText);
                return;
            }

            // Comment, Media, MediaDelete: skip if issue itself is marked Delete (Pending).
            using (var delCheck = connection.CreateCommand())
            {
                delCheck.Transaction = transaction;
                delCheck.CommandText =
                    @"SELECT 1 FROM PendingCloudMutations
                      WHERE IssueId = @IssueId
                        AND UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND Kind = 'Delete'
                        AND State = 'Pending'
                      LIMIT 1;";
                delCheck.Parameters.AddWithValue("@IssueId", issueKey);
                delCheck.Parameters.AddWithValue("@ProjectId", proj);
                delCheck.Parameters.AddWithValue("@BuildingId", bld);
                if (delCheck.ExecuteScalar() != null) return;
            }

            if (kind == "MediaDelete" && cleanPayload.IndexOf(':') > 0)
            {
                var rawId = cleanPayload.Substring(cleanPayload.IndexOf(':') + 1);
                if (!string.IsNullOrEmpty(rawId))
                {
                    using var cleanQueuedMedia = connection.CreateCommand();
                    cleanQueuedMedia.Transaction = transaction;
                    cleanQueuedMedia.CommandText =
                        @"DELETE FROM PendingCloudMutations
                          WHERE IssueId = @IssueId
                            AND UPPER(ProjectId) = UPPER(@ProjectId)
                            AND UPPER(BuildingId) = UPPER(@BuildingId)
                            AND Kind = 'Media'
                            AND State = 'Pending'
                            AND PayloadJson = @RawId;";
                    cleanQueuedMedia.Parameters.AddWithValue("@IssueId", issueKey);
                    cleanQueuedMedia.Parameters.AddWithValue("@ProjectId", proj);
                    cleanQueuedMedia.Parameters.AddWithValue("@BuildingId", bld);
                    cleanQueuedMedia.Parameters.AddWithValue("@RawId", rawId);
                    cleanQueuedMedia.ExecuteNonQuery();
                }
            }

            if (kind == "Media" && !string.IsNullOrEmpty(cleanPayload))
            {
                using var dupMedia = connection.CreateCommand();
                dupMedia.Transaction = transaction;
                dupMedia.CommandText =
                    @"SELECT 1 FROM PendingCloudMutations
                      WHERE IssueId = @IssueId
                        AND UPPER(ProjectId) = UPPER(@ProjectId)
                        AND UPPER(BuildingId) = UPPER(@BuildingId)
                        AND Kind = 'Media'
                        AND State = 'Pending'
                        AND PayloadJson = @Payload
                      LIMIT 1;";
                dupMedia.Parameters.AddWithValue("@IssueId", issueKey);
                dupMedia.Parameters.AddWithValue("@ProjectId", proj);
                dupMedia.Parameters.AddWithValue("@BuildingId", bld);
                dupMedia.Parameters.AddWithValue("@Payload", cleanPayload);
                if (dupMedia.ExecuteScalar() != null) return;
            }

            InsertOutboxRow(connection, transaction, proj, bld, issueKey, kind, null, cleanPayload, nowText);
        }

        private static void InsertOutboxRow(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            string projectId,
            string buildingId,
            string issueId,
            string kind,
            string changedFieldsJson,
            string payloadJson,
            string createdAtUtc)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText =
                @"INSERT INTO PendingCloudMutations
                  (MutationId, ProjectId, BuildingId, IssueId, Kind, State, InFlightBatchId, MutationVersion, ChangedFieldsJson, PayloadJson, CreatedAtUtc, AttemptCount, LastError)
                  VALUES (@MutationId, @ProjectId, @BuildingId, @IssueId, @Kind, 'Pending', NULL, 1, @ChangedFieldsJson, @PayloadJson, @CreatedAtUtc, 0, NULL);";
            cmd.Parameters.AddWithValue("@MutationId", Guid.NewGuid().ToString("D"));
            cmd.Parameters.AddWithValue("@ProjectId", projectId ?? string.Empty);
            cmd.Parameters.AddWithValue("@BuildingId", buildingId ?? string.Empty);
            cmd.Parameters.AddWithValue("@IssueId", issueId);
            cmd.Parameters.AddWithValue("@Kind", kind);
            cmd.Parameters.AddWithValue("@ChangedFieldsJson", string.IsNullOrEmpty(changedFieldsJson) ? (object)DBNull.Value : changedFieldsJson);
            cmd.Parameters.AddWithValue("@PayloadJson", string.IsNullOrEmpty(payloadJson) ? (object)DBNull.Value : payloadJson);
            cmd.Parameters.AddWithValue("@CreatedAtUtc", createdAtUtc);
            cmd.ExecuteNonQuery();
        }

        // ---------------- R10: Backup Restore / Clone Sync Recovery Reset ----------------

        internal Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryState(bool clearBindingOrigin = false)
        {
            if (IsReadOnly) return new Domain.CloudSyncRecoveryResetResult();
            using (SuppressLocalMutationNotifications())
            using (var connection = OpenWriteConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var result = ResetCloudSyncRecoveryState(connection, transaction, clearBindingOrigin);
                transaction.Commit();
                return result;
            }
        }

        internal static Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryStateOnFile(
            string databasePath,
            bool clearBindingOrigin = false)
        {
            if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            {
                return new Domain.CloudSyncRecoveryResetResult();
            }

            var connStr = new SQLiteConnectionStringBuilder
            {
                DataSource = databasePath,
                Version = 3,
                FailIfMissing = true,
                Pooling = false,
                BusyTimeout = 5000
            }.ToString();

            using var connection = new SQLiteConnection(connStr);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var result = ResetCloudSyncRecoveryState(connection, transaction, clearBindingOrigin);
            transaction.Commit();
            return result;
        }

        internal static Domain.CloudSyncRecoveryResetResult ResetCloudSyncRecoveryState(
            SQLiteConnection connection,
            SQLiteTransaction transaction,
            bool clearBindingOrigin)
        {
            var result = new Domain.CloudSyncRecoveryResetResult
            {
                BindingOriginCleared = clearBindingOrigin
            };
            if (connection == null) return result;

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = clearBindingOrigin
                    ? "DELETE FROM CloudSyncState;"
                    : "UPDATE CloudSyncState SET LastRevision = 0, LastPushedRevision = 0, LastSyncedAtUtc = NULL;";
                result.CloudSyncStateReset = cmd.ExecuteNonQuery() > 0;
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingCloudMutations;";
                result.PendingMutationsCleared = cmd.ExecuteNonQuery();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM QuarantinedCloudMutations;";
                result.QuarantinedMutationsCleared = cmd.ExecuteNonQuery();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "DELETE FROM PendingMediaDownloads;";
                result.PendingMediaDownloadsCleared = cmd.ExecuteNonQuery();
            }

            return result;
        }

        private static string SerializeStringList(List<string> items)
        {
            var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(List<string>));
            using var ms = new MemoryStream();
            serializer.WriteObject(ms, items ?? new List<string>());
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static List<string> DeserializeStringList(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<string>();
            try
            {
                var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(List<string>));
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
                return (serializer.ReadObject(ms) as List<string>) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }
    }
}
