using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunOneDriveSyncTests()
        {
            RunSqlite("OneDrive channel syncs issues, comments, and images between peers without echo", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "Project_T5AB");
                var keyA = @"C:\Users\Ball\OneDrive - Co\Models\V26.nwf";
                var keyB = @"C:\Users\Somchai\OneDrive - Co\Models\V26.nwf";

                using var dbA = CreatePeerDatabase(scope.Root, "peerA", keyA);
                using var dbB = CreatePeerDatabase(scope.Root, "peerB", keyB);

                var issue1 = new Issue("Pipe vs Beam", "Hard clash", IssueStatus.Open, IssuePriority.Critical, "Somchai");
                var issue2 = new Issue("Duct clearance", "Check +4.30", IssueStatus.InProgress, IssuePriority.Normal, "Ball");
                dbA.Add(issue1);
                dbA.Add(issue2);
                dbA.AddComment(issue1.Id, "Please check level +4.30", "Ball");
                using (var bmp = new Bitmap(4, 4))
                {
                    new IssueImageService(dbA).AddSnapshot(issue1.Id, bmp, Guid.NewGuid());
                }

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Project T5AB", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding
                {
                    DatabaseId = dbA.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbA.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false,
                    CoordinateMode = meta.CoordinateMode
                };
                var bindingB = new OneDriveSyncBinding
                {
                    DatabaseId = dbB.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbB.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false,
                    CoordinateMode = meta.CoordinateMode
                };

                Thread.Sleep(25);
                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "V26.nwf", null, false);
                True(coordA.PushPendingNow(true), "Peer A baseline pushed");

                Thread.Sleep(25);
                using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "V26.nwf", null, false);
                var pullB = coordB.PullPendingNow();
                Equal(1, pullB.PackagesApplied);
                Equal(2, pullB.AddedCount);
                Equal(0, pullB.ConflictsDeferred);

                var peerBIssues = dbB.GetAll().OrderBy(i => i.IssueNumber).ToList();
                Equal(2, peerBIssues.Count);
                Equal("ISSUE-001", peerBIssues[0].DisplayId);
                Equal("ISSUE-002", peerBIssues[1].DisplayId);
                Equal(1, dbB.GetComments(issue1.Id).Count);
                Equal(1, dbB.GetIssueImages(issue1.Id).Count);

                // Anti-echo check: Peer B must not re-export the issues just pulled from Peer A.
                True(!coordB.PushPendingNow(false), "Peer B does not echo pulled issues back");
            });

            RunSqlite("OneDrive channel re-numbers colliding ISSUE-001 on receiver while preserving GUID identity", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "CollisionProject");
                var keyA = @"C:\Users\Ball\OneDrive\Model.nwf";
                var keyB = @"C:\Users\Somchai\OneDrive\Model.nwf";

                using var dbA = CreatePeerDatabase(scope.Root, "colA", keyA);
                using var dbB = CreatePeerDatabase(scope.Root, "colB", keyB);

                var fromA = new Issue("From Peer A");
                var fromB = new Issue("From Peer B");
                dbA.Add(fromA);
                dbB.Add(fromB);
                Equal("ISSUE-001", dbA.GetAll().Single().DisplayId);
                Equal("ISSUE-001", dbB.GetAll().Single().DisplayId);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Collision", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding
                {
                    DatabaseId = dbA.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbA.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false
                };
                var bindingB = new OneDriveSyncBinding
                {
                    DatabaseId = dbB.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbB.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false
                };

                Thread.Sleep(25);
                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "Model.nwf", null, false);
                True(coordA.PushPendingNow(true), "Peer A baseline pushed");

                Thread.Sleep(25);
                using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "Model.nwf", null, false);
                var pullB = coordB.PullPendingNow();
                Equal(1, pullB.AddedCount);
                Equal(0, pullB.ConflictsDeferred);

                var bIssues = dbB.GetAll().ToDictionary(i => i.Id);
                Equal(2, bIssues.Count);
                Equal("ISSUE-001", bIssues[fromB.Id].DisplayId);
                Equal("From Peer B", bIssues[fromB.Id].Title);
                Equal("ISSUE-002", bIssues[fromA.Id].DisplayId);
                Equal("From Peer A", bIssues[fromA.Id].Title);
            });

            RunSqlite("OneDrive channel applies fast-forward metadata updates and tombstone deletes across peers", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "FastForwardProject");
                var keyA = @"C:\Users\Ball\OneDrive\FF.nwf";
                var keyB = @"C:\Users\Somchai\OneDrive\FF.nwf";

                using var dbA = CreatePeerDatabase(scope.Root, "ffA", keyA);
                using var dbB = CreatePeerDatabase(scope.Root, "ffB", keyB);

                var keepIssue = new Issue("Keep & Update", "Initial", IssueStatus.Open, IssuePriority.Normal, "Ball");
                var deleteIssue = new Issue("Will Be Deleted");
                dbA.Add(keepIssue);
                dbA.Add(deleteIssue);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "FF", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding { DatabaseId = dbA.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbA.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                var bindingB = new OneDriveSyncBinding { DatabaseId = dbB.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbB.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "FF.nwf", null, false);
                using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "FF.nwf", null, false);

                Thread.Sleep(25);
                True(coordA.PushPendingNow(true), "Baseline pushed");
                Thread.Sleep(25);
                Equal(2, coordB.PullPendingNow().AddedCount);

                Thread.Sleep(30);
                var latestA = dbA.GetAll().Single(i => i.Id == keepIssue.Id);
                latestA.Update("Keep & Update", "Updated by Peer A", IssueStatus.InReview, IssuePriority.High, "Somchai");
                dbA.Update(latestA);
                dbA.DeleteIssue(deleteIssue.Id);

                Thread.Sleep(25);
                True(coordA.PushPendingNow(false), "Delta with update and tombstone pushed");

                Thread.Sleep(25);
                var deltaPull = coordB.PullPendingNow();
                Equal(0, deltaPull.ConflictsDeferred);
                Equal(1, deltaPull.UpdatedCount);
                Equal(1, deltaPull.DeletedCount);

                var bRemaining = dbB.GetAll().Single();
                Equal(keepIssue.Id, bRemaining.Id);
                Equal(IssueStatus.InReview, bRemaining.Status);
                Equal("Somchai", bRemaining.Assignee);
                Equal(IssuePriority.High, bRemaining.Priority);
            });

            RunSqlite("OneDrive channel defers true same-field conflict without overwriting local edit", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "ConflictProject");
                var keyA = @"C:\Users\Ball\OneDrive\CF.nwf";
                var keyB = @"C:\Users\Somchai\OneDrive\CF.nwf";

                using var dbA = CreatePeerDatabase(scope.Root, "cfA", keyA);
                using var dbB = CreatePeerDatabase(scope.Root, "cfB", keyB);

                var sharedIssue = new Issue("Shared Initial Title");
                dbA.Add(sharedIssue);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "CF", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding { DatabaseId = dbA.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbA.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                var bindingB = new OneDriveSyncBinding { DatabaseId = dbB.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbB.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "CF.nwf", null, false);
                using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "CF.nwf", null, false);

                Thread.Sleep(25);
                True(coordA.PushPendingNow(true), "Baseline pushed");
                Thread.Sleep(25);
                Equal(1, coordB.PullPendingNow().AddedCount);

                Thread.Sleep(30);
                var editA = dbA.GetAll().Single();
                editA.Update("Peer A Title", editA.Description, editA.Status, editA.Priority, editA.Assignee);
                dbA.Update(editA);
                Thread.Sleep(25);
                True(coordA.PushPendingNow(false), "Peer A conflict delta pushed");

                Thread.Sleep(30);
                var editB = dbB.GetAll().Single();
                editB.Update("Peer B Title", editB.Description, editB.Status, editB.Priority, editB.Assignee);
                dbB.Update(editB);

                Thread.Sleep(25);
                var pullResult = coordB.PullPendingNow();
                Equal(1, pullResult.ConflictsDeferred);
                Equal(1, pullResult.PendingConflictFiles.Count);
                Equal("Peer B Title", dbB.GetAll().Single().Title);
            });

            RunSqlite("OneDrive channel compaction archives old deltas and new peer syncs from single baseline", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "CompactProject");
                var keyA = @"C:\Users\Ball\OneDrive\CMP.nwf";
                var keyC = @"C:\Users\Nida\OneDrive\CMP.nwf";

                using var dbA = CreatePeerDatabase(scope.Root, "cmpA", keyA);
                using var dbC = CreatePeerDatabase(scope.Root, "cmpC", keyC);

                var issue1 = new Issue("Baseline Issue 1");
                dbA.Add(issue1);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "CMP", CoordinateSystemMode.Shared, "Ball");
                var bindingA = new OneDriveSyncBinding { DatabaseId = dbA.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbA.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "CMP.nwf", null, false);
                Thread.Sleep(25);
                True(coordA.PushPendingNow(true), "First delta pushed");

                Thread.Sleep(30);
                var issue2 = new Issue("Delta Issue 2");
                dbA.Add(issue2);
                Thread.Sleep(25);
                True(coordA.PushPendingNow(false), "Second delta pushed");

                Equal(2, Directory.GetFiles(Path.Combine(channelDir, OneDriveSyncChannelStore.PackagesDirectoryName), "*.bimsync").Length);

                var archived = OneDriveSyncChannelStore.CompactChannel(
                    channelDir,
                    Sync(dbA),
                    "CMP.nwf",
                    keyA,
                    meta.ChannelId,
                    CoordinateSystemMode.Shared);
                Equal(2, archived);
                Equal(0, Directory.GetFiles(Path.Combine(channelDir, OneDriveSyncChannelStore.PackagesDirectoryName), "*.bimsync").Length);
                Equal(1, Directory.GetFiles(Path.Combine(channelDir, OneDriveSyncChannelStore.SnapshotsDirectoryName), "*.bimsync").Length);
                Equal(2, Directory.GetFiles(Path.Combine(channelDir, OneDriveSyncChannelStore.ArchiveDirectoryName), "*.bimsync").Length);

                var bindingC = new OneDriveSyncBinding { DatabaseId = dbC.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbC.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                using var coordC = new OneDriveAutoSyncCoordinator(dbC, Sync(dbC), bindingC, keyC, "CMP.nwf", null, false);
                var pullC = coordC.PullPendingNow();
                Equal(1, pullC.PackagesApplied);
                Equal(2, pullC.AddedCount);
                Equal(2, dbC.GetAll().Count);
            });

            RunSqlite("OneDrive channel preserves CreatedBy, UpdatedBy, ClosedBy, ClosedAtUtc, UserDisplayName, and IssueHistory across peers", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "ActorTrackingProject");
                var keyA = @"C:\Users\Alice\Models\Coord.nwf";
                var keyB = @"C:\Users\Bob\Models\Arch.rvt";
                var originalSettings = Loc.GetCurrentSettings();

                try
                {
                    using var dbA = CreatePeerDatabase(scope.Root, "actorA", keyA);
                    using var dbB = CreatePeerDatabase(scope.Root, "actorB", keyB);

                    Loc.ApplySettings(new AppSettings { UserDisplayName = "Coordinator Alice" }, false);
                    var issue = new Issue("Check beam penetration", "Pipe hits beam", IssueStatus.Open, IssuePriority.High, "Bob");
                    dbA.Add(issue);
                    var createdA = dbA.GetAll().Single();
                    Equal("Coordinator Alice", createdA.CreatedBy);
                    Equal("Coordinator Alice", createdA.UpdatedBy);
                    Equal(string.Empty, createdA.ClosedBy);
                    True(!createdA.ClosedAtUtc.HasValue, "Open issue has no ClosedAtUtc");

                    var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Actors", CoordinateSystemMode.Shared, "Coordinator Alice");
                    var bindingA = new OneDriveSyncBinding { DatabaseId = dbA.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbA.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                    var bindingB = new OneDriveSyncBinding { DatabaseId = dbB.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbB.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                    using var coordA = new OneDriveAutoSyncCoordinator(dbA, Sync(dbA), bindingA, keyA, "Coord.nwf", null, false);
                    using var coordB = new OneDriveAutoSyncCoordinator(dbB, Sync(dbB), bindingB, keyB, "Arch.rvt", null, false);

                    Thread.Sleep(25);
                    True(coordA.PushPendingNow(true), "Peer A baseline pushed");

                    // Peer B pulls as Modeler Bob; CreatedBy must remain Coordinator Alice
                    Loc.ApplySettings(new AppSettings { UserDisplayName = "Modeler Bob" }, false);
                    var pullB1 = coordB.PullPendingNow();
                    Equal(1, pullB1.AddedCount);
                    var onB1 = dbB.GetAll().Single();
                    Equal("Coordinator Alice", onB1.CreatedBy);
                    Equal("Coordinator Alice", onB1.UpdatedBy);
                    Equal("Coordinator Alice", dbB.GetHistory(issue.Id).Single().Actor);

                    // Peer B moves to InReview and posts a comment
                    Thread.Sleep(25);
                    onB1.Update(onB1.Title, onB1.Description, IssueStatus.InReview, onB1.Priority, onB1.Assignee);
                    dbB.Update(onB1);
                    dbB.AddComment(onB1.Id, "Lowered pipe 150mm", Loc.ResolveActorName());
                    True(coordB.PushPendingNow(false), "Peer B update pushed");

                    // Peer A pulls update, verifies history shows Modeler Bob, then closes the issue as Coordinator Alice
                    Loc.ApplySettings(new AppSettings { UserDisplayName = "Coordinator Alice" }, false);
                    var pullA1 = coordA.PullPendingNow();
                    Equal(1, pullA1.UpdatedCount);
                    var onA1 = dbA.GetAll().Single();
                    Equal("Coordinator Alice", onA1.CreatedBy);
                    Equal("Modeler Bob", onA1.UpdatedBy);
                    Equal("Modeler Bob", dbA.GetComments(issue.Id).Single().Author);

                    Thread.Sleep(25);
                    onA1.Update(onA1.Title, onA1.Description, IssueStatus.Closed, onA1.Priority, onA1.Assignee);
                    dbA.Update(onA1);
                    var closedA = dbA.GetAll().Single();
                    Equal("Coordinator Alice", closedA.ClosedBy);
                    True(closedA.ClosedAtUtc.HasValue, "ClosedAtUtc recorded");
                    True(coordA.PushPendingNow(false), "Peer A close pushed");

                    // Peer B pulls closure and sees ClosedBy = Coordinator Alice + full cross-peer history
                    Loc.ApplySettings(new AppSettings { UserDisplayName = "Modeler Bob" }, false);
                    var pullB2 = coordB.PullPendingNow();
                    Equal(1, pullB2.UpdatedCount);
                    var onB2 = dbB.GetAll().Single();
                    Equal("Coordinator Alice", onB2.CreatedBy);
                    Equal("Coordinator Alice", onB2.UpdatedBy);
                    Equal("Coordinator Alice", onB2.ClosedBy);
                    True(onB2.ClosedAtUtc.HasValue, "Peer B received ClosedAtUtc");

                    var historyActorsB = dbB.GetHistory(issue.Id).Select(h => h.Actor).ToList();
                    True(historyActorsB.Contains("Coordinator Alice"), "History retains Coordinator Alice");
                    True(historyActorsB.Contains("Modeler Bob"), "History retains Modeler Bob");

                    // Reopening clears ClosedBy & ClosedAtUtc and preserves CreatedBy
                    onB2.Update(onB2.Title, onB2.Description, IssueStatus.Open, onB2.Priority, onB2.Assignee);
                    dbB.Update(onB2);
                    var reopenedB = dbB.GetAll().Single();
                    Equal("Coordinator Alice", reopenedB.CreatedBy);
                    Equal("Modeler Bob", reopenedB.UpdatedBy);
                    Equal(string.Empty, reopenedB.ClosedBy);
                    True(!reopenedB.ClosedAtUtc.HasValue, "Reopening clears ClosedAtUtc");
                }
                finally
                {
                    Loc.ApplySettings(originalSettings, false);
                }
            });
        }

        private static IssueDatabase CreatePeerDatabase(string root, string folderName, string modelKey)
        {
            var location = new DatabaseLocationInfo
            {
                DatabasePath = Path.Combine(root, folderName, "issues.db"),
                RequestedMode = DatabaseStorageMode.LocalAppData,
                EffectiveMode = DatabaseStorageMode.LocalAppData
            };
            return new IssueDatabase(modelKey, DatabaseStorageMode.LocalAppData, null, location);
        }
    }
}
