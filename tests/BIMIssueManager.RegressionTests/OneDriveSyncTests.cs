using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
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

            RunPure("MeetingStandardDirectory has 24 default roles including BIM Modeler and BIM Modelor alias + Revit permission matrix", () =>
            {
                var defaults = MeetingStandardDirectory.CreateDefaultRolesDirectory();
                Equal(24, defaults.Count);
                True(defaults.Any(r => string.Equals(r.RoleName, "BIM Modeler", StringComparison.Ordinal)), "Contains BIM Modeler");

                True(MeetingStandardDirectory.TryFindPresetByRole("BIM Modelor", defaults, out var matchedAlias), "Matches BIM Modelor alias");
                Equal("BIM Modeler", matchedAlias.RoleName);
                Equal("ทีมบริหารงาน BIM Central", matchedAlias.DepartmentName);
                Equal("BIM", matchedAlias.DisciplineCode);

                var issue = new Issue(
                    "Duct vs Slab",
                    assignee: "Somchai S.",
                    watchers: new[] { "Wipawee P.", "anan@bimm.co.th" });

                var asgRole = RevitCoordinateMath.GetUserIssueRole(issue, "somchai", "Somchai S.");
                Equal(IssueParticipantRole.Assignee, asgRole);
                True(RevitCoordinateMath.CanChangeStatusInRevit(asgRole), "Assignee can change status in Revit");
                True(RevitCoordinateMath.CanAttachMediaInRevit(asgRole), "Assignee can attach photos/3D in Revit");

                var watRole = RevitCoordinateMath.GetUserIssueRole(issue, "wipawee", "Wipawee P.");
                Equal(IssueParticipantRole.Watcher, watRole);
                True(!RevitCoordinateMath.CanChangeStatusInRevit(watRole), "Watcher status is locked in Revit");
                True(RevitCoordinateMath.CanAttachMediaInRevit(watRole), "Watcher can attach photos and capture 3D in Revit");

                var watEmailRole = RevitCoordinateMath.GetUserIssueRole(issue, "anan@bimm.co.th");
                Equal(IssueParticipantRole.Watcher, watEmailRole);

                var otherRole = RevitCoordinateMath.GetUserIssueRole(issue, "stranger", "Stranger T.");
                Equal(IssueParticipantRole.None, otherRole);
                True(!RevitCoordinateMath.CanChangeStatusInRevit(otherRole), "Other cannot change status in Revit");
                True(!RevitCoordinateMath.CanAttachMediaInRevit(otherRole), "Other cannot attach media in Revit");

                // Navisworks Level-1 Admin vs Non-Admin permissions
                True(RevitCoordinateMath.CanChangeStatusInNavisworks(true, issue, "stranger", "Stranger T."), "Admin can change status on any issue in Navisworks");
                True(RevitCoordinateMath.CanChangeStatusInNavisworks(false, issue, "somchai", "Somchai S."), "Non-Admin Assignee can change status in Navisworks");
                True(!RevitCoordinateMath.CanChangeStatusInNavisworks(false, issue, "wipawee", "Wipawee P."), "Non-Admin Watcher cannot change status in Navisworks");
                True(!RevitCoordinateMath.CanChangeStatusInNavisworks(false, issue, "stranger", "Stranger T."), "Non-Admin Other cannot change status in Navisworks");

                var somchaiPublished = new Issue(
                    "Published MEP Issue",
                    assignee: "Wipawee P.",
                    isPublished: true,
                    createdBy: "Somchai S.");
                var somchaiDraft = new Issue(
                    "Somchai Personal Draft",
                    assignee: "Wipawee P.",
                    isPublished: false,
                    createdBy: "Somchai S.");

                True(RevitCoordinateMath.CanDeleteIssueInNavisworks(true, somchaiPublished, "boss", "Admin B."), "Admin can delete any published issue in Navisworks");
                True(RevitCoordinateMath.CanDeleteIssueInNavisworks(true, somchaiDraft, "boss", "Admin B."), "Admin can delete any draft in Navisworks");
                True(!RevitCoordinateMath.CanDeleteIssueInNavisworks(false, somchaiPublished, "somchai", "Somchai S."), "Non-Admin cannot delete published issue even if creator");
                True(RevitCoordinateMath.CanDeleteIssueInNavisworks(false, somchaiDraft, "somchai", "Somchai S."), "Non-Admin can delete own draft in Navisworks");
                True(!RevitCoordinateMath.CanDeleteIssueInNavisworks(false, somchaiDraft, "wipawee", "Wipawee P."), "Non-Admin cannot delete another user's draft");
            });

            RunSqlite("TeamDirectoryService syncs Navisworks full directory & custom presets while Revit only upserts self", scope =>
            {
                var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
                var originalSettings = Loc.GetCurrentSettings();
                try
                {
                    var peerADir = Path.Combine(scope.Root, "PeerA");
                    var peerBDir = Path.Combine(scope.Root, "PeerB");
                    var channelDir = Path.Combine(scope.Root, "OneDrive", "TeamDirProj");
                    Directory.CreateDirectory(peerADir);
                    Directory.CreateDirectory(peerBDir);
                    Directory.CreateDirectory(channelDir);

                    AppSettingsService.CustomSettingsFilePath = Path.Combine(peerADir, "settings.xml");
                    Loc.ApplySettings(new AppSettings { UserDisplayName = "Somchai S." }, true);

                    // Navisworks adds custom preset & saves full team directory
                    var presets = MeetingStandardDirectory.CreateDefaultRolesDirectory();
                    presets.Add(new RoleDirectoryEntry(MeetingStandardDirectory.SpecialistGroupTitle, "Acoustic Consultant", "Acoustics (AC)", false, "AC"));

                    var nwDoc = new TeamDirectoryDocument
                    {
                        HasCustomRolePresets = true,
                        RolePresets = presets,
                        Members = new System.Collections.Generic.List<TeamMemberEntry>
                        {
                            new TeamMemberEntry
                            {
                                DisplayName = "Somchai S.",
                                Email = "somchai@bimm.co.th",
                                Role = "BIM Coordinator",
                                Department = "ทีมบริหารงาน BIM Central",
                                DisciplineCode = "BIM",
                                WindowsUser = "BIM-01\\somchai"
                            }
                        }
                    };
                    var savedNw = TeamDirectoryService.SaveFullDirectoryFromNavisworks(nwDoc, channelDir, "Somchai S.");
                    Equal(1, savedNw.Members.Count);
                    Equal(25, savedNw.RolePresets.Count);
                    True(File.Exists(Path.Combine(channelDir, TeamDirectoryService.DirectoryFileName)), "team_directory.json written to OneDrive folder");

                    // Peer B (Revit workstation REVIT-09\suda) pulls channel and adds ONLY herself
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(peerBDir, "settings.xml");
                    Loc.ApplySettings(new AppSettings(), true);
                    var syncedOnB = TeamDirectoryService.SyncWithChannelFolder(channelDir, applyMatchedSelfToSettings: false);
                    Equal(1, syncedOnB.Members.Count);
                    Equal(25, syncedOnB.RolePresets.Count);

                    var afterRevitAdd = TeamDirectoryService.UpsertSelfFromRevit(
                        new TeamMemberEntry
                        {
                            DisplayName = "Suda M.",
                            Email = "suda@bimm.co.th",
                            Role = "BIM Modeler",
                            Department = "ทีมบริหารงาน BIM Central",
                            DisciplineCode = "BIM"
                        },
                        channelDir,
                        "REVIT-09\\suda",
                        applyToSettings: true);

                    Equal(2, afterRevitAdd.Members.Count);
                    Equal(25, afterRevitAdd.RolePresets.Count);
                    Equal("Suda M.", Loc.GetCurrentSettings().UserDisplayName);
                    Equal("suda@bimm.co.th", Loc.GetCurrentSettings().UserEmail);
                    True(afterRevitAdd.Members.Any(m => m.DisplayName == "Somchai S."), "Navisworks member preserved");
                    var suda = afterRevitAdd.Members.Single(m => m.WindowsUser == "REVIT-09\\suda");
                    Equal("Revit", suda.RegisteredVia);

                    // Peer A (BIM-01\somchai) was auto-bootstrapped as first Admin; Revit peer (REVIT-09\suda) cannot become Admin on self-upsert
                    True(savedNw.Members.Single(m => m.WindowsUser == "BIM-01\\somchai").IsAdmin, "First Navisworks member auto-promoted to Admin");
                    True(!suda.IsAdmin, "Revit self-registered user is not Admin");
                    True(TeamDirectoryService.IsCurrentUserAdmin(afterRevitAdd, null, "BIM-01\\somchai"), "Somchai recognized as Team Admin");
                    True(!TeamDirectoryService.IsCurrentUserAdmin(afterRevitAdd, null, "REVIT-09\\suda", "Suda M.", "suda@bimm.co.th"), "Suda recognized as Non-Admin");

                    // Peer C (Navisworks non-admin NAVIS-02\kanya) self-upserts via Navisworks; stays Non-Admin and preserves Admin + presets
                    var afterNwSelfAdd = TeamDirectoryService.UpsertSelfFromNavisworks(
                        new TeamMemberEntry
                        {
                            DisplayName = "Kanya R.",
                            Email = "kanya@bimm.co.th",
                            Role = "Senior Architect",
                            Department = "ฝ่ายสถาปัตยกรรม (AR)",
                            DisciplineCode = "AR",
                            IsAdmin = true
                        },
                        channelDir,
                        "NAVIS-02\\kanya",
                        applyToSettings: false);
                    Equal(3, afterNwSelfAdd.Members.Count);
                    var kanya = afterNwSelfAdd.Members.Single(m => m.WindowsUser == "NAVIS-02\\kanya");
                    True(!kanya.IsAdmin, "Non-Admin self-upsert in Navisworks cannot self-promote to Admin once an Admin exists");
                    True(TeamDirectoryService.IsCurrentUserAdmin(afterNwSelfAdd, null, "BIM-01\\somchai"), "Existing Admin preserved");
                    True(!TeamDirectoryService.IsCurrentUserAdmin(afterNwSelfAdd, null, "NAVIS-02\\kanya", "Kanya R.", "kanya@bimm.co.th"), "Kanya recognized as Non-Admin in Navisworks");

                    // Peer A syncs and receives Suda & Kanya cleanly
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(peerADir, "settings.xml");
                    var refreshedOnA = TeamDirectoryService.SyncWithChannelFolder(channelDir, applyMatchedSelfToSettings: false);
                    Equal(3, refreshedOnA.Members.Count);
                    True(refreshedOnA.Members.Any(m => m.DisplayName == "Suda M." && m.Email == "suda@bimm.co.th"), "Navisworks sees Revit self-registered teammate");
                    True(refreshedOnA.Members.Any(m => m.DisplayName == "Kanya R." && !m.IsAdmin), "Navisworks sees Kanya as Non-Admin");
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                    Loc.ApplySettings(originalSettings, false);
                }
            });

            RunSqlite("OneDrive channel syncs ClashGroup issues (including startup unpushed detection and XML control-char sanitization)", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "ClashGroupProject");
                var keyNw = @"C:\Projects\Coord.nwf";
                var keyRvt = @"C:\Projects\MEP.rvt";

                using var dbNw = CreatePeerDatabase(scope.Root, "nw_cg", keyNw);
                using var dbRvt = CreatePeerDatabase(scope.Root, "rvt_cg", keyRvt);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Clash Group Project", CoordinateSystemMode.Shared, "Coord");
                var bindingNw = new OneDriveSyncBinding
                {
                    DatabaseId = dbNw.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbNw.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = true,
                    CoordinateMode = CoordinateSystemMode.Shared,
                    LastPushWatermarkUtc = DateTime.UtcNow.AddMinutes(-5)
                };
                var bindingRvt = new OneDriveSyncBinding
                {
                    DatabaseId = dbRvt.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbRvt.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false,
                    CoordinateMode = CoordinateSystemMode.Shared
                };

                var testGuid = Guid.NewGuid();
                var groupGuid = Guid.NewGuid();
                var groupRef = SourceIdentity.Clash(testGuid, groupGuid, group: true);
                var groupIssue = new Issue(
                    "Clash\u0001 Group Pipes",
                    "Clash Test: MEP vs STR (Group · 3 clashes)\r\nDetail\u0007Info",
                    IssueStatus.Open,
                    IssuePriority.High,
                    assignee: "Somchai",
                    sourceType: IssueSourceType.Clash,
                    sourceReference: groupRef,
                    coordinateMode: CoordinateSystemMode.Shared,
                    pinMetersX: 12.5,
                    pinMetersY: -4.2,
                    pinMetersZ: 3.8,
                    elementRefs: new[]
                    {
                        new IssueElementRef { Role = "ClashA", SourceModelFile = "MEP.rvt", RevitElementId = 1001, CategoryName = "Pipes", ElementName = "Pipe\u0002Segment" },
                        new IssueElementRef { Role = "ClashB", SourceModelFile = "STR.rvt", RevitElementId = 2002, CategoryName = "Structural Framing", ElementName = "Beam" }
                    });

                // Simulate issue saved before OneDriveAutoSyncCoordinator attached (e.g. closed DockPane)
                True(dbNw.AddFromSource(groupIssue), "Group clash added to Navisworks DB");

                using var coordNw = new OneDriveAutoSyncCoordinator(dbNw, Sync(dbNw), bindingNw, keyNw, "Coord.nwf", null, false);
                True(coordNw.HasPendingLocalChanges(), "Detects unpushed Group Clash created before coordinator init");
                True(coordNw.PushPendingNow(false), "Group Clash with sanitized control chars pushed cleanly");

                using var coordRvt = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "MEP.rvt", null, false);
                var pullRvt = coordRvt.PullPendingNow();
                Equal(1, pullRvt.PackagesApplied);
                Equal(1, pullRvt.AddedCount);

                var received = dbRvt.GetAll().Single();
                Equal(IssueSourceType.Clash, received.SourceType);
                Equal(groupRef, received.SourceReference);
                Equal(2, received.ElementRefs.Count);
                True(received.HasPinMeters, "Revit received Group Clash 3D pin meters");
                Equal("Clash Group Pipes", received.Title);
            });

            RunSqlite("OneDrive channel syncs deleted-then-recreated ClashGroup across separate packages and same package", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "RecreateClashProject");
                var keyNw = @"C:\Projects\RecreateCoord.nwf";
                var keyRvt = @"C:\Projects\RecreateMEP.rvt";

                using var dbNw = CreatePeerDatabase(scope.Root, "nw_rc", keyNw);
                using var dbRvt = CreatePeerDatabase(scope.Root, "rvt_rc", keyRvt);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Recreate Clash", CoordinateSystemMode.Shared, "Coord");
                var bindingNw = new OneDriveSyncBinding
                {
                    DatabaseId = dbNw.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbNw.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false,
                    CoordinateMode = CoordinateSystemMode.Shared
                };
                var bindingRvt = new OneDriveSyncBinding
                {
                    DatabaseId = dbRvt.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = dbRvt.ModelKeyHash,
                    ChannelId = meta.ChannelId,
                    FolderPath = channelDir,
                    AutoSyncEnabled = false,
                    CoordinateMode = CoordinateSystemMode.Shared
                };

                using var coordNw = new OneDriveAutoSyncCoordinator(dbNw, Sync(dbNw), bindingNw, keyNw, "RecreateCoord.nwf", null, false);
                using var coordRvt = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "RecreateMEP.rvt", null, false);

                var testGuid = Guid.NewGuid();
                var groupGuid = Guid.NewGuid();
                var groupRef = SourceIdentity.Clash(testGuid, groupGuid, group: true);

                // Step 1: Create initial Group Clash issue -> sync to Revit
                var first = new Issue("Group Clash v1", "Initial", IssueStatus.Open, IssuePriority.Normal, "Somchai",
                    sourceType: IssueSourceType.Clash, sourceReference: groupRef);
                True(dbNw.AddFromSource(first), "Initial group clash created");
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(true), "Initial baseline pushed");
                Thread.Sleep(25);
                Equal(1, coordRvt.PullPendingNow().AddedCount);
                Equal(first.Id, dbRvt.GetAll().Single().Id);

                // Step 2: Delete v1 and sync tombstone to Revit first (creates DeletedIssueTombstones with SourceReference on Revit)
                Thread.Sleep(30);
                dbNw.DeleteIssue(first.Id);
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(false), "Delete tombstone pushed");
                Thread.Sleep(25);
                Equal(1, coordRvt.PullPendingNow().DeletedCount);
                Equal(0, dbRvt.GetAll().Count);
                Equal(1, dbRvt.GetDeletedIssueTombstones().Count);

                // Step 3: Recreate v2 from the SAME Group Clash -> sync to Revit (previously crashed on PreventIssueResurrection!)
                Thread.Sleep(30);
                var second = new Issue("Group Clash v2", "Recreated after delete", IssueStatus.Open, IssuePriority.High, "Somchai",
                    sourceType: IssueSourceType.Clash, sourceReference: groupRef);
                True(dbNw.AddFromSource(second, null, allowDeletedSourceReuse: true), "Recreated group clash saved in Navisworks");
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(false), "Recreated group clash pushed");
                Thread.Sleep(25);
                var pullSecond = coordRvt.PullPendingNow();
                True(string.IsNullOrWhiteSpace(pullSecond.ErrorMessage), "No sync error on recreated clash pull: " + pullSecond.ErrorMessage);
                Equal(1, pullSecond.AddedCount);
                Equal(second.Id, dbRvt.GetAll().Single().Id);
                Equal("Group Clash v2", dbRvt.GetAll().Single().Title);

                // Old deleted GUID must still be protected against resurrection on Revit
                Throws<System.Data.SQLite.SQLiteException>(() =>
                    dbRvt.Add(new Issue(first.Id, "Resurrect v1", "", IssueStatus.Open, IssuePriority.Normal, "", DateTime.UtcNow, DateTime.UtcNow)));

                // Step 4: Delete v2 AND recreate v3 in the SAME .bimsync delta package (delete must run before insert!)
                Thread.Sleep(30);
                dbNw.DeleteIssue(second.Id);
                var third = new Issue("Group Clash v3", "Same-package delete+recreate", IssueStatus.Open, IssuePriority.Critical, "Somchai",
                    sourceType: IssueSourceType.Clash, sourceReference: groupRef);
                True(dbNw.AddFromSource(third, null, allowDeletedSourceReuse: true), "v3 created in same push window");
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(false), "Combined delete+recreate delta pushed");
                Thread.Sleep(25);
                var pullThird = coordRvt.PullPendingNow();
                True(string.IsNullOrWhiteSpace(pullThird.ErrorMessage), "No sync error on same-package delete+recreate pull: " + pullThird.ErrorMessage);
                Equal(1, pullThird.DeletedCount);
                Equal(1, pullThird.AddedCount);
                Equal(third.Id, dbRvt.GetAll().Single().Id);
                Equal("Group Clash v3", dbRvt.GetAll().Single().Title);
            });

            RunSqlite("OneDrive channel recovers previously failed SyncPackages entry, isolates corrupt packages, and auto-applies non-conflicting new issues", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "RecoveryAndPartialProject");
                var keyNw = @"C:\Projects\RecovCoord.nwf";
                var keyRvt = @"C:\Projects\RecovMEP.rvt";

                using var dbNw = CreatePeerDatabase(scope.Root, "nw_rec", keyNw);
                using var dbRvt = CreatePeerDatabase(scope.Root, "rvt_rec", keyRvt);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Recovery", CoordinateSystemMode.Shared, "Coord");
                var bindingNw = new OneDriveSyncBinding { DatabaseId = dbNw.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbNw.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };
                var bindingRvt = new OneDriveSyncBinding { DatabaseId = dbRvt.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbRvt.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = false };

                using var coordNw = new OneDriveAutoSyncCoordinator(dbNw, Sync(dbNw), bindingNw, keyNw, "RecovCoord.nwf", null, false);
                using var coordRvt = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "RecovMEP.rvt", null, false);

                var shared = new Issue("Shared Issue");
                dbNw.Add(shared);
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(true), "Baseline pushed");
                Thread.Sleep(25);
                Equal(1, coordRvt.PullPendingNow().AddedCount);

                // Drop a corrupt older .bimsync package into packages folder to ensure per-file isolation
                var corruptPath = Path.Combine(channelDir, OneDriveSyncChannelStore.PackagesDirectoryName, "20200101_000000_corrupt_00000000.bimsync");
                File.WriteAllText(corruptPath, "not-a-valid-zip");

                // Simulate a package containing BOTH a conflict on `shared` AND a brand-new issue `brandNew`,
                // and pre-register its PackageId+Digest in Revit's SyncPackages (simulating an interrupted v3.2.3.4 apply).
                Thread.Sleep(30);
                var editNw = dbNw.GetAll().Single(i => i.Id == shared.Id);
                editNw.Update("Shared NW Edit", editNw.Description, editNw.Status, editNw.Priority, editNw.Assignee);
                dbNw.Update(editNw);
                var brandNew = new Issue("New Group Issue Alongside Conflict", "Must still appear in Revit");
                dbNw.Add(brandNew);
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(false), "Mixed conflict + new issue delta pushed");

                // Edit `shared` locally on Revit to trigger a true conflict on `shared`
                Thread.Sleep(30);
                var editRvt = dbRvt.GetAll().Single(i => i.Id == shared.Id);
                editRvt.Update("Shared Revit Edit", editRvt.Description, editRvt.Status, editRvt.Priority, editRvt.Assignee);
                dbRvt.Update(editRvt);

                // Pre-register the newest package's digest in Revit SyncPackages without SyncHistoryLog completion
                var newestPkg = Directory.GetFiles(Path.Combine(channelDir, OneDriveSyncChannelStore.PackagesDirectoryName), "*.bimsync")
                    .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
                    .First();
                var preAnalysis = Sync(dbRvt).AnalyzePackage(newestPkg, keyRvt, "RecovMEP.rvt", meta.ChannelId, null);
                try
                {
                    dbRvt.VerifySyncPackage(preAnalysis.Manifest.PackageId, preAnalysis.ContentDigest, register: true);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(preAnalysis);
                }

                // Pull on Revit: must skip corrupt file without aborting, retry the pre-registered package,
                // apply `brandNew` immediately, and keep `shared` conflict deferred!
                var pullMixed = coordRvt.PullPendingNow();
                Equal(1, pullMixed.AddedCount);
                Equal(1, pullMixed.ConflictsDeferred);
                True(dbRvt.GetAll().Any(i => i.Id == brandNew.Id), "Non-conflicting new issue applied despite corrupt earlier file, pre-registered SyncPackages row, and sibling conflict");
                Equal("Shared Revit Edit", dbRvt.GetAll().Single(i => i.Id == shared.Id).Title);
            });

            RunSqlite("OneDrive channel skips already-tombstoned issue GUIDs in older packages without Sync Error", scope =>
            {
                var channelDir = Path.Combine(scope.Root, "OneDrive", "StaleDeletedPkgProject");
                var keyNw = @"C:\Projects\StaleDelCoord.nwf";
                var keyRvt = @"C:\Projects\StaleDelMEP.rvt";

                using var dbNw = CreatePeerDatabase(scope.Root, "nw_sdel", keyNw);
                using var dbRvt = CreatePeerDatabase(scope.Root, "rvt_sdel", keyRvt);

                var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Stale Deleted Pkg", CoordinateSystemMode.Shared, "Coord");
                var bindingNw = new OneDriveSyncBinding { DatabaseId = dbNw.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbNw.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = true };
                var bindingRvt = new OneDriveSyncBinding { DatabaseId = dbRvt.Owner.DatabaseId.ToString("D"), ModelKeyHash = dbRvt.ModelKeyHash, ChannelId = meta.ChannelId, FolderPath = channelDir, AutoSyncEnabled = true };

                using var coordNw = new OneDriveAutoSyncCoordinator(dbNw, Sync(dbNw), bindingNw, keyNw, "StaleDelCoord.nwf", null, false);

                // Package 1 (older): contains both oldDeleted and liveSibling
                var oldDeleted = new Issue("Old Issue That Gets Deleted", "Will be deleted");
                var liveSibling = new Issue("Live Sibling Issue", "Must still import cleanly");
                dbNw.Add(oldDeleted);
                dbNw.Add(liveSibling);
                Thread.Sleep(25);
                True(coordNw.PushPendingNow(true), "Older package containing oldDeleted + liveSibling pushed");

                // Simulate Revit already having oldDeleted in its DeletedIssueTombstones (e.g. deleted in a later cycle
                // before re-reading an older un-archived package from OneDrive).
                dbRvt.Add(new Issue(oldDeleted.Id, oldDeleted.Title, oldDeleted.Description, oldDeleted.Status, oldDeleted.Priority, oldDeleted.Assignee, oldDeleted.CreatedAtUtc, oldDeleted.UpdatedAtUtc));
                dbRvt.DeleteIssue(oldDeleted.Id);
                Equal(0, dbRvt.GetAll().Count);
                Equal(1, dbRvt.GetDeletedIssueTombstones().Count);

                using var coordRvt = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "StaleDelMEP.rvt", null, false);
                var pull1 = coordRvt.PullPendingNow();
                True(string.IsNullOrWhiteSpace(pull1.ErrorMessage), "No 'Issue was deleted' Sync Error: " + pull1.ErrorMessage);
                Equal(ChannelAutoSyncStatus.Synced, coordRvt.CurrentSnapshot.Status);
                Equal(1, pull1.AddedCount);
                Equal(liveSibling.Id, dbRvt.GetAll().Single().Id);

                // Re-running sync on a fresh coordinator instance must stay Synced and never resurrect oldDeleted
                using var coordRvt2 = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "StaleDelMEP.rvt", null, false);
                var pull2 = coordRvt2.PullPendingNow();
                True(string.IsNullOrWhiteSpace(pull2.ErrorMessage), "Second sync stays error-free: " + pull2.ErrorMessage);
                Equal(ChannelAutoSyncStatus.Synced, coordRvt2.CurrentSnapshot.Status);
                Equal(1, dbRvt.GetAll().Count);
                Equal(liveSibling.Id, dbRvt.GetAll().Single().Id);
            });

            RunPure("CloudSyncBinding parses and round-trips bimcloud://v1 pairing code", () =>
            {
                var binding = new CloudSyncBinding
                {
                    ApiBaseUrl = "https://bim.example.com/api/cloud-sync/",
                    ProjectId = "prj-alpha",
                    BuildingId = "bld-tower-1",
                    Token = "bimsync_live_999aaa"
                };

                var code = binding.BuildConnectionCode();
                True(code.StartsWith("bimcloud://v1?", StringComparison.Ordinal), "Valid pairing code prefix");

                True(CloudSyncBinding.TryParseConnectionCode(code, out var apiUrl, out var projId, out var bldId, out var tok), "Parses round-tripped code");
                Equal("https://bim.example.com", apiUrl);
                Equal("prj-alpha", projId);
                Equal("bld-tower-1", bldId);
                Equal("bimsync_live_999aaa", tok);

                True(!CloudSyncBinding.TryParseConnectionCode("bimcloud://v1?url=ftp://bad&project=p&building=b&token=t", out _, out _, out _, out _), "Rejects non-http scheme");
                True(!CloudSyncBinding.TryParseConnectionCode("bimcloud://v1?url=https://x.com&project=p", out _, out _, out _, out _), "Rejects incomplete code");
            });

            RunFiles("AppSettingsService saves, merges, and removes CloudSyncBindings without clobbering OneDriveSyncBindings", scope =>
            {
                var prevCustom = AppSettingsService.CustomSettingsFilePath;
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "settings.xml");
                try
                {
                    var dbId = Guid.NewGuid().ToString("D");
                    var baseline = AppSettingsService.Load();

                    // Save OneDrive binding first
                    var oneDriveEdit = baseline.Clone();
                    oneDriveEdit.UpsertOneDriveBinding(new OneDriveSyncBinding
                    {
                        DatabaseId = dbId,
                        ModelKeyHash = "HASH-1",
                        ChannelId = Guid.NewGuid(),
                        FolderPath = Path.Combine(scope.Root, "OneDriveChannel"),
                        AutoSyncEnabled = true
                    });
                    AppSettingsService.Save(oneDriveEdit, baseline);

                    // Save CloudSync binding using stale baseline — must preserve OneDrive binding!
                    var cloudEdit = baseline.Clone();
                    var pushTime = new DateTime(2026, 12, 3, 1, 0, 0, DateTimeKind.Utc);
                    var pullTime = new DateTime(2026, 12, 3, 1, 5, 0, DateTimeKind.Utc);
                    cloudEdit.UpsertCloudSyncBinding(new CloudSyncBinding
                    {
                        DatabaseId = dbId,
                        ModelKeyHash = "HASH-1",
                        ApiBaseUrl = "http://localhost:3000",
                        ProjectId = "prj-1",
                        BuildingId = "bld-1",
                        Token = "bimsync_live_tok1",
                        Label = "Coord",
                        AutoSyncEnabled = true,
                        LastPushWatermarkUtc = pushTime,
                        LastPullWatermarkUtc = pullTime
                    });
                    AppSettingsService.Save(cloudEdit, baseline);

                    var reloaded = AppSettingsService.Load();
                    Equal(1, reloaded.OneDriveSyncBindings.Count);
                    Equal(1, reloaded.CloudSyncBindings.Count);
                    var loadedCloud = reloaded.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-1");
                    True(loadedCloud != null, "Cloud binding reloaded from settings.xml");
                    Equal("http://localhost:3000", loadedCloud.ApiBaseUrl);
                    Equal("prj-1", loadedCloud.ProjectId);
                    Equal("bld-1", loadedCloud.BuildingId);
                    Equal("bimsync_live_tok1", loadedCloud.Token);
                    True(loadedCloud.LastPushWatermarkUtc.HasValue, "LastPushWatermarkUtc persisted");
                    True(loadedCloud.LastPullWatermarkUtc.HasValue, "LastPullWatermarkUtc persisted");

                    // Remove CloudSync binding cleanly while retaining OneDrive binding
                    var afterRemove = reloaded.Clone();
                    True(afterRemove.RemoveCloudSyncBinding(Guid.Parse(dbId), "HASH-1"), "Removed CloudSyncBinding");
                    AppSettingsService.Save(afterRemove, reloaded);

                    var finalLoad = AppSettingsService.Load();
                    Equal(1, finalLoad.OneDriveSyncBindings.Count);
                    Equal(0, finalLoad.CloudSyncBindings.Count);
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = prevCustom;
                }
            });

            RunPure("Account-bound CloudSyncBinding supports empty token, endpoint= codes, Watcher pull-only, and catalog DTOs", () =>
            {
                var binding = new CloudSyncBinding
                {
                    DatabaseId = Guid.NewGuid().ToString("D"),
                    ModelKeyHash = "HASH-ACC",
                    ApiBaseUrl = "https://bim.example.com",
                    ProjectId = "proj_11879",
                    BuildingId = "bldg_t5c",
                    ProjectCode = "11879",
                    ProjectName = "INTEQC TOWER 5",
                    BuildingCode = "T5C",
                    BuildingName = "Main",
                    CoordinateMode = "Shared",
                    EffectiveRole = "Watcher",
                    Token = string.Empty
                };

                True(binding.IsConfigured, "Account-bound binding is configured without pairing token");
                True(!binding.UsesPairingToken, "Empty token means account-bound auth");
                True(binding.IsReadOnlyPullOnly, "Watcher role marks binding Pull-Only");
                Equal("11879/T5C", binding.ShortTargetTag);
                Equal("11879 · INTEQC TOWER 5 / T5C · Main", binding.DisplayTargetLabel);

                var endpointCode = "bimcloud://v1?endpoint=https%3A%2F%2Fbim.example.com&projectId=proj_11879&buildingId=bldg_t5c&token=tok_abc";
                True(CloudSyncBinding.TryParseConnectionCode(endpointCode, out var ep, out var pid, out var bid, out var tok), "Parses endpoint= format");
                Equal("https://bim.example.com", ep);
                Equal("proj_11879", pid);
                Equal("bldg_t5c", bid);
                Equal("tok_abc", tok);

                var session = new BIMIssueManager.AddIn.Domain.DesktopAuthSession
                {
                    PortalBaseUrl = "https://bim.example.com",
                    DesktopToken = "dtok_123",
                    Email = "mep@cn-thai.co.th",
                    ProjectRoles = new System.Collections.Generic.List<BIMIssueManager.AddIn.Domain.DesktopProjectRoleEntry>
                    {
                        new BIMIssueManager.AddIn.Domain.DesktopProjectRoleEntry { ProjectId = "p-admin", Role = "TeamAdmin" },
                        new BIMIssueManager.AddIn.Domain.DesktopProjectRoleEntry { ProjectId = "p-edit", Role = "Assignee" },
                        new BIMIssueManager.AddIn.Domain.DesktopProjectRoleEntry { ProjectId = "p-view", Role = "Watcher" }
                    }
                };
                True(session.CanWriteProject("p-admin"), "TeamAdmin can write");
                True(session.CanWriteProject("p-edit"), "Assignee can write");
                True(!session.CanWriteProject("p-view"), "Watcher cannot write");
                True(!session.CanWriteProject("p-other"), "Unassigned project cannot write");

                var catalogJson = "{\"ok\":true,\"mode\":\"supabase\",\"projects\":[{\"id\":\"p1\",\"projectCode\":\"11879\",\"projectName\":\"Tower 5\",\"status\":\"Active\",\"effectiveRole\":\"Assignee\",\"canWrite\":true,\"buildings\":[{\"id\":\"b1\",\"buildingCode\":\"T5C\",\"buildingName\":\"Main\",\"coordinateMode\":\"Shared\",\"modelCount\":2,\"issueCount\":30,\"lastSyncAtUtc\":\"2026-12-04T06:00:00Z\"}]}]}";
                var dto = CloudSyncClient.TryDeserialize<CloudCatalogResponseDto>(catalogJson);
                True(dto != null && dto.Ok, "Catalog JSON deserialized");
                Equal(1, dto.Projects.Count);
                Equal("11879", dto.Projects[0].ProjectCode);
                True(dto.Projects[0].CanWrite, "Assignee project canWrite=true");
                Equal(1, dto.Projects[0].Buildings.Count);
                Equal(30, dto.Projects[0].Buildings[0].IssueCount);
            });

            RunPure("IssueSyncService validates canonical and legacy Web media archive paths strictly", () =>
            {
                var issId = Guid.Parse("11111111-1111-4111-8111-111111111111");
                var imgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
                var attId = Guid.Parse("33333333-3333-4333-8333-333333333333");
                var otherId = Guid.Parse("99999999-9999-4999-8999-999999999999");

                var canonImg = IssueDatabase.GetRelativeImagePath(issId, imgId);
                var canonAtt = IssueDatabase.GetRelativeAttachmentPath(issId, attId, ".pdf");

                True(IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, canonImg, canonImg, true), "Accepts canonical image path");
                True(IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "media/" + issId.ToString("D") + "/" + imgId.ToString("D") + ".png", canonImg, true), "Accepts legacy web png");
                True(IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "media/" + issId.ToString("D") + "/" + imgId.ToString("D") + ".jpg", canonImg, true), "Accepts legacy web jpg");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "media/" + otherId.ToString("D") + "/" + imgId.ToString("D") + ".png", canonImg, true), "Rejects mismatched issue GUID");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "media/" + issId.ToString("D") + "/" + otherId.ToString("D") + ".png", canonImg, true), "Rejects mismatched image GUID");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "evil/" + issId.ToString("D") + "/" + imgId.ToString("D") + ".png", canonImg, true), "Rejects unexpected root folder");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, imgId, "../" + canonImg, canonImg, true), "Rejects path traversal");

                True(IssueSyncService.IsAllowedSyncMediaArchivePath(issId, attId, canonAtt, canonAtt, false), "Accepts canonical attachment path");
                True(IssueSyncService.IsAllowedSyncMediaArchivePath(issId, attId, "attachments/" + issId.ToString("D") + "/" + attId.ToString("D") + "_report.pdf", canonAtt, false), "Accepts legacy web attachment");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, attId, "attachments/" + issId.ToString("D") + "/" + attId.ToString("D") + "_sub/report.pdf", canonAtt, false), "Rejects nested attachment folder");
                True(!IssueSyncService.IsAllowedSyncMediaArchivePath(issId, attId, "attachments/" + issId.ToString("D") + "/" + otherId.ToString("D") + "_report.pdf", canonAtt, false), "Rejects mismatched attachment GUID");
            });

            RunSqlite("IssueSyncService imports legacy Web .bimsync package containing media/ and attachments/ paths", scope =>
            {
                var db = scope.Database;
                var sync = Sync(db);
                var issId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
                var imgId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
                var attId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
                var pkgId = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");

                var legacyImgPath = "media/" + issId.ToString("D") + "/" + imgId.ToString("D") + ".png";
                var legacyAttPath = "attachments/" + issId.ToString("D") + "/" + attId.ToString("D") + "_ShopDWG.pdf";
                byte[] imgBytes;
                using (var bmp = new Bitmap(4, 4))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    imgBytes = ms.ToArray();
                }
                var attBytes = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4\nlegacy-test");
                var nowUtc = "2026-12-04T07:00:00.0000000Z";

                var manifestXml =
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                    "<BimSyncPackage version=\"1.0\" schemaVersion=\"21\" exportedAtUtc=\"" + nowUtc + "\">\n" +
                    "  <PackageId>" + pkgId.ToString("D") + "</PackageId>\n" +
                    "  <CreatedAtUtc>" + nowUtc + "</CreatedAtUtc>\n" +
                    "  <CreatedBy>BIMUnifiedWebPortal</CreatedBy>\n" +
                    "  <SourceModelName>BIM_Unified_Portal</SourceModelName>\n" +
                    "  <SourceHostApp>BIMUnifiedWebPortal</SourceHostApp>\n" +
                    "  <CoordinateMode>Shared</CoordinateMode>\n" +
                    "  <Issues>\n" +
                    "    <Issue id=\"" + issId.ToString("D") + "\" displayId=\"ISSUE-001\">\n" +
                    "      <Title>Legacy Web Media Test</Title>\n" +
                    "      <Description></Description>\n" +
                    "      <Status>InReview</Status>\n" +
                    "      <Priority>Normal</Priority>\n" +
                    "      <Assignee>BestBall</Assignee>\n" +
                    "      <IsPublished>true</IsPublished>\n" +
                    "      <CoordinateMode>Shared</CoordinateMode>\n" +
                    "      <Images>\n" +
                    "        <Image id=\"" + imgId.ToString("D") + "\" path=\"" + legacyImgPath + "\" createdAtUtc=\"" + nowUtc + "\" order=\"0\" role=\"After\" />\n" +
                    "      </Images>\n" +
                    "      <Attachments>\n" +
                    "        <Attachment id=\"" + attId.ToString("D") + "\" name=\"ShopDWG.pdf\" path=\"" + legacyAttPath + "\" size=\"" + attBytes.Length + "\" createdAtUtc=\"" + nowUtc + "\" />\n" +
                    "      </Attachments>\n" +
                    "      <CreatedAtUtc>" + nowUtc + "</CreatedAtUtc>\n" +
                    "      <UpdatedAtUtc>" + nowUtc + "</UpdatedAtUtc>\n" +
                    "    </Issue>\n" +
                    "  </Issues>\n" +
                    "</BimSyncPackage>";

                var pkgPath = Path.Combine(scope.Root, "legacy-web-media.bimsync");
                using (var archive = System.IO.Compression.ZipFile.Open(pkgPath, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var mfEntry = archive.CreateEntry("sync-manifest.xml");
                    using (var sw = new StreamWriter(mfEntry.Open(), new System.Text.UTF8Encoding(false)))
                        sw.Write(manifestXml);

                    var imgEntry = archive.CreateEntry(legacyImgPath);
                    using (var s = imgEntry.Open())
                        s.Write(imgBytes, 0, imgBytes.Length);

                    var attEntry = archive.CreateEntry(legacyAttPath);
                    using (var s = attEntry.Open())
                        s.Write(attBytes, 0, attBytes.Length);
                }

                var analysis = sync.AnalyzePackage(pkgPath, scope.ModelKey, "TestModel.nwf");
                try
                {
                    analysis.CrossModelApproved = true;
                    var merge = sync.ApplyMerge(analysis);
                    Equal(1, merge.AddedCount);
                    Equal(1, merge.ImagesAdded);
                    Equal(1, merge.AttachmentsAdded);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                }

                var imgs = db.GetIssueImages(issId);
                Equal(1, imgs.Count);
                Equal(IssueImageRole.After, imgs[0].ImageRole);
                True(File.Exists(Path.Combine(db.ImageStorageDirectory, imgs[0].RelativePath.Replace('/', Path.DirectorySeparatorChar))), "Imported image stored at canonical path");

                var atts = db.GetIssueAttachments(issId);
                Equal(1, atts.Count);
                Equal("ShopDWG.pdf", atts[0].OriginalFileName);
                True(File.Exists(Path.Combine(db.ImageStorageDirectory, atts[0].RelativePath.Replace('/', Path.DirectorySeparatorChar))), "Imported attachment stored at canonical path");
            });

            RunFiles("AppSettingsService persists account-bound CloudSyncBinding without Token and merges metadata", scope =>
            {
                var prevCustom = AppSettingsService.CustomSettingsFilePath;
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "settings.xml");
                try
                {
                    var dbId = Guid.NewGuid().ToString("D");
                    var baseline = AppSettingsService.Load();

                    var edit = baseline.Clone();
                    edit.UpsertCloudSyncBinding(new CloudSyncBinding
                    {
                        DatabaseId = dbId,
                        ModelKeyHash = "HASH-ACC-XML",
                        ApiBaseUrl = "https://bim.example.com",
                        ProjectId = "proj_11879",
                        BuildingId = "bldg_t5c",
                        ProjectCode = "11879",
                        ProjectName = "INTEQC TOWER 5",
                        BuildingCode = "T5C",
                        BuildingName = "Main",
                        CoordinateMode = "Shared",
                        EffectiveRole = "Watcher",
                        Token = string.Empty,
                        Label = "11879 / T5C",
                        AutoSyncEnabled = true
                    });
                    AppSettingsService.Save(edit, baseline);

                    var loaded = AppSettingsService.Load();
                    Equal(1, loaded.CloudSyncBindings.Count);
                    var acc = loaded.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-ACC-XML");
                    True(acc != null, "Account-bound CloudBinding loaded with empty Token");
                    True(acc.IsConfigured, "Reloaded binding IsConfigured");
                    Equal("11879", acc.ProjectCode);
                    Equal("INTEQC TOWER 5", acc.ProjectName);
                    Equal("T5C", acc.BuildingCode);
                    Equal("Main", acc.BuildingName);
                    Equal("Shared", acc.CoordinateMode);
                    Equal("Watcher", acc.EffectiveRole);
                    Equal(string.Empty, acc.Token);
                    True(acc.IsReadOnlyPullOnly, "Reloaded Watcher role remains Pull-Only");
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = prevCustom;
                }
            });

            RunPure("Wave 2 #10 & #11: CloudSyncBinding Token encrypts via DPAPI, migrates plaintext, and MergeCloudBindings preserves quarantine rewind", () =>
            {
                var prevCustom = AppSettingsService.CustomSettingsFilePath;
                var scopeRoot = Path.Combine(Path.GetTempPath(), "BIMWave2Settings_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(scopeRoot);
                try
                {
                    var customPath = Path.Combine(scopeRoot, "settings.xml");
                    AppSettingsService.CustomSettingsFilePath = customPath;

                    var dbId = Guid.NewGuid().ToString("D");
                    var baseline = AppSettingsService.Load();
                    var wm1 = new DateTime(2026, 12, 3, 2, 0, 0, DateTimeKind.Utc);
                    var wm2 = new DateTime(2026, 12, 3, 2, 10, 0, DateTimeKind.Utc);
                    var edit1 = baseline.Clone();
                    edit1.UpsertCloudSyncBinding(new CloudSyncBinding
                    {
                        DatabaseId = dbId,
                        ModelKeyHash = "HASH-SEC",
                        ApiBaseUrl = "https://bim.example.com",
                        ProjectId = "prj-sec",
                        BuildingId = "bld-sec",
                        Token = "bimsync_live_supersecret_token",
                        AutoSyncEnabled = true,
                        LastPullWatermarkUtc = wm2
                    });
                    AppSettingsService.Save(edit1, baseline);

                    var rawXml = File.ReadAllText(customPath);
                    True(!rawXml.Contains("bimsync_live_supersecret_token"), "Plaintext Cloud token must not be written to settings.xml");
                    True(rawXml.Contains("Token=\"dpapi:"), "settings.xml must store DPAPI-protected Cloud token");
                    var loaded1 = AppSettingsService.Load();
                    var b1 = loaded1.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC");
                    Equal("bimsync_live_supersecret_token", b1.Token);

                    // Quarantine rewind (wm2 -> wm1) persists when disk.LastPullWatermarkUtc == baseline.LastPullWatermarkUtc
                    var rewindEdit = loaded1.Clone();
                    rewindEdit.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").LastPullWatermarkUtc = wm1;
                    AppSettingsService.Save(rewindEdit, loaded1);
                    var afterRewind = AppSettingsService.Load();
                    Equal(wm1, afterRewind.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").LastPullWatermarkUtc.Value);

                    // Stale baseline backward overwrite stays blocked if another writer moved disk ahead of baseline (wm1 -> wm2)
                    var staleBaseline = afterRewind.Clone();
                    var advanceEdit = afterRewind.Clone();
                    advanceEdit.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").LastPullWatermarkUtc = wm2;
                    AppSettingsService.Save(advanceEdit, afterRewind);

                    var staleRewindAttempt = staleBaseline.Clone();
                    staleRewindAttempt.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").LastPullWatermarkUtc = wm1.AddMinutes(-5);
                    AppSettingsService.Save(staleRewindAttempt, staleBaseline);
                    Equal(wm2, AppSettingsService.Load().FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").LastPullWatermarkUtc.Value);

                    // Legacy plaintext token migrates to dpapi: on Save
                    var currentXml = File.ReadAllText(customPath);
                    var legacyXml = System.Text.RegularExpressions.Regex.Replace(currentXml, "Token=\"dpapi:[^\"]+\"", "Token=\"bimsync_live_legacy_plain\"");
                    File.WriteAllText(customPath, legacyXml);
                    var migratedLoad = AppSettingsService.Load();
                    Equal("bimsync_live_legacy_plain", migratedLoad.FindCloudSyncBinding(Guid.Parse(dbId), "HASH-SEC").Token);
                    AppSettingsService.Save(migratedLoad, migratedLoad);
                    True(File.ReadAllText(customPath).Contains("Token=\"dpapi:"), "Legacy plaintext token upgraded to DPAPI on Save");
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = prevCustom;
                    try { Directory.Delete(scopeRoot, true); } catch { }
                }
            });

            RunSqlite("Wave 2 #9 & #12: CloudSyncCoordinator and OneDriveAutoSyncCoordinator track dirty sequence and Dispose promptly", scope =>
            {
                var modelKey = @"C:\Models\W2.nwf";
                using var db = CreatePeerDatabase(scope.Root, "cloudW2", modelKey);
                var syncSvc = Sync(db);
                var binding = new CloudSyncBinding
                {
                    DatabaseId = db.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = db.ModelKeyHash,
                    ApiBaseUrl = "https://bim.example.com",
                    ProjectId = "prj-w2",
                    BuildingId = "bld-w2",
                    AutoSyncEnabled = false,
                    LastPushWatermarkUtc = DateTime.UtcNow
                };

                using (var coord = new CloudSyncCoordinator(db, syncSvc, binding, modelKey, "W2.nwf", enableBackgroundTimers: false))
                {
                    True(!coord.HasPendingLocalChanges, "Initially clean when LastPushWatermarkUtc is set");
                    coord.MarkLocalDirtyAndSchedulePush();
                    True(coord.HasPendingLocalChanges, "Dirty sequence marks pending local changes");

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    coord.Dispose();
                    sw.Stop();
                    True(sw.ElapsedMilliseconds < 1500, "CloudSyncCoordinator.Dispose should return immediately");
                    Equal(0, coord.SyncNow().AddedCount);
                }

                var odBinding = new OneDriveSyncBinding
                {
                    DatabaseId = db.Owner.DatabaseId.ToString("D"),
                    ModelKeyHash = db.ModelKeyHash,
                    ChannelId = Guid.NewGuid(),
                    FolderPath = Path.Combine(scope.Root, "odW2"),
                    AutoSyncEnabled = false,
                    LastPushWatermarkUtc = DateTime.UtcNow
                };
                using (var odCoord = new OneDriveAutoSyncCoordinator(db, syncSvc, odBinding, modelKey, "W2.nwf", null, enableBackgroundTimers: false))
                {
                    odCoord.MarkLocalDirtyAndSchedulePush();
                    True(odCoord.HasPendingPushSequence, "OneDriveAutoSyncCoordinator marks pending sequence");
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
