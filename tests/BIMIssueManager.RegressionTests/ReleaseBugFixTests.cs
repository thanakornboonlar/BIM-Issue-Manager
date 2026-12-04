using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunReleaseBugFixTests()
        {
            RunFiles("Attachment preview is read-only and backup excludes viewer artifacts", scope =>
            {
                var issue = new Issue("Attachment preview");
                scope.Database.Add(issue);
                var source = Path.Combine(scope.Root, "original.txt");
                File.WriteAllText(source, "managed contents");
                var attachments = new IssueAttachmentService(scope.Database);
                var attachment = attachments.AddAttachment(issue.Id, source);
                var stored = attachments.GetAttachmentPath(attachment);
                var preview = IssueAttachmentService.CreatePreviewCopy(stored, attachment.Id, attachment.OriginalFileName);
                try
                {
                    Equal("original.txt", Path.GetFileName(preview));
                    Equal("managed contents", File.ReadAllText(preview));
                    True(stored != preview && File.GetAttributes(preview).HasFlag(FileAttributes.ReadOnly), "Separate read-only preview");
                    foreach (var name in new[] { "~$original.txt", "Thumbs.db", "desktop.ini", ".DS_Store", "office.tmp" })
                        File.WriteAllText(Path.Combine(Path.GetDirectoryName(stored), name), name);
                    var file = Path.Combine(scope.Root, "clean.bimbackup");
                    scope.Backups.CreateBackup(file);
                    using var zip = ZipFile.OpenRead(file);
                    True(zip.Entries.Any(entry => entry.Name == Path.GetFileName(stored)), "Managed attachment retained");
                    True(!zip.Entries.Any(entry => entry.Name.StartsWith("~$") || entry.Name == "Thumbs.db" ||
                        entry.Name == "desktop.ini" || entry.Name == ".DS_Store" || entry.Name == "office.tmp"), "No viewer artifacts");
                }
                finally
                {
                    File.SetAttributes(preview, FileAttributes.Normal);
                    File.Delete(preview);
                    Directory.Delete(Path.GetDirectoryName(preview));
                }
            });

            RunFiles("Concurrent settings changes preserve independent bindings and intentional disconnects", scope =>
            {
                var previous = AppSettingsService.CustomSettingsFilePath;
                var original = Loc.GetCurrentSettings();
                try
                {
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "release-settings.xml");
                    Loc.ReloadFromDisk();
                    var first = Loc.GetCurrentSettings();
                    var second = Loc.GetCurrentSettings();
                    var idA = Guid.NewGuid();
                    var idB = Guid.NewGuid();
                    first.UpsertOneDriveBinding(NewBinding(idA, Path.Combine(scope.Root, "A")));
                    second.UpsertOneDriveBinding(NewBinding(idB, Path.Combine(scope.Root, "B")));
                    Parallel.Invoke(() => Loc.ApplySettings(first), () => Loc.ApplySettings(second), () =>
                    {
                        for (var i = 0; i < 20; i++)
                            _ = Loc.CurrentLanguage;
                    });
                    Equal(2, AppSettingsService.Load().OneDriveSyncBindings.Count);
                    var disconnect = Loc.GetCurrentSettings();
                    var stale = Loc.GetCurrentSettings();
                    disconnect.RemoveOneDriveBinding(idA, null);
                    Loc.ApplySettings(disconnect);
                    stale.FindOneDriveBinding(idA, null).LastPushWatermarkUtc = DateTime.UtcNow;
                    Loc.ApplySettings(stale);
                    Equal(idB.ToString("D"), AppSettingsService.Load().OneDriveSyncBindings.Single().DatabaseId);

                    var settingsPath = AppSettingsService.GetSettingsFilePath();
                    File.WriteAllText(settingsPath, "<Settings broken");
                    Throws<System.Xml.XmlException>(() => AppSettingsService.Save(new AppSettings()));
                    Equal("<Settings broken", File.ReadAllText(settingsPath));
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = previous;
                    Loc.ApplySettings(original, persist: false);
                }
            });

            RunSqlite("Batch import skips deleted clash aliases and saved filters retain UTC and order", scope =>
            {
                var database = scope.Database;
                var testId = Guid.NewGuid();
                var groupId = Guid.NewGuid();
                Issue Clash(string title, bool group) => new Issue(title, sourceType: IssueSourceType.Clash,
                    sourceReference: SourceIdentity.Clash(testId, groupId, group));
                var original = Clash("Old group", false);
                database.AddFromSource(original);
                True(database.ContainsSourceReference(IssueSourceType.Clash, Clash("Alias", true).SourceReference), "Live group alias");
                new IssueImageService(database).DeleteIssue(original.Id);
                Equal(1, database.AddImportedIssues(new[] { Clash("Reimport", true), new Issue("Unrelated") }, out var skipped));
                Equal(1, skipped);

                var local = new DateTime(2026, 5, 2, 10, 30, 0, DateTimeKind.Local);
                var view = new SavedFilterView { Name = "Model review", DisplayOrder = 4, CreatedAtUtc = local };
                database.SaveFilterView(view);
                database.SaveFilterView(new SavedFilterView { Name = "model review", SearchText = "Beam", CreatedAtUtc = local });
                var saved = database.GetSavedFilterViews().Single();
                Equal(view.Id, saved.Id);
                Equal(4, saved.DisplayOrder);
                Equal(local.ToUniversalTime(), saved.CreatedAtUtc);
                Equal(DateTimeKind.Utc, saved.CreatedAtUtc.Kind);
            });

            RunSqlite("Manual sync pushes an unpushed delete after pulling and preserves peer tombstone metadata", scope =>
            {
                using var a = CreatePeerDatabase(scope.Root, "delA", Path.Combine(scope.Root, "A.nwf"));
                using var b = CreatePeerDatabase(scope.Root, "delB", Path.Combine(scope.Root, "B.nwf"));
                var channel = NewChannel(scope);
                using var pushA = PeerCoordinator(a, channel, Path.Combine(scope.Root, "A.nwf"));
                using var pushB = PeerCoordinator(b, channel, Path.Combine(scope.Root, "B.nwf"));
                var issue = new Issue("Delete on A");
                a.Add(issue);
                True(pushA.PushPendingNow(), "Initial issue pushed");
                Equal(1, pushB.PullPendingNow().AddedCount);
                pushA.Dispose();
                new IssueImageService(a).DeleteIssue(issue.Id);
                var sender = a.GetDeletedIssueTombstones().Single();
                b.Add(new Issue("Unrelated incoming issue"));
                True(pushB.PushPendingNow(), "Peer change waiting in channel");

                using var reopenedA = new OneDriveAutoSyncCoordinator(a, Sync(a), pushA.Binding,
                    Path.Combine(scope.Root, "A.nwf"), "A.nwf", null, false);
                True(reopenedA.SyncNow().PushedDelta, "Delete survived a pull with auto-sync off");
                Equal(1, pushB.PullPendingNow().DeletedCount);
                var received = b.GetDeletedIssueTombstones().Single();
                Equal(sender.OriginDatabase, received.OriginDatabase);
                Equal(sender.OriginModel, received.OriginModel);
                Equal(sender.DeletedAtUtc, received.DeletedAtUtc);
                Equal(sender.DeletedBy, received.DeletedBy);
                True(!pushB.PushPendingNow(), "Receiver did not re-export the delete");

                using var c = CreatePeerDatabase(scope.Root, "delC", Path.Combine(scope.Root, "C.nwf"));
                var files = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(channel.FolderPath);
                var service = Sync(c);
                service.TryAutoApplyChannelPackage(files.Last(), Path.Combine(scope.Root, "C.nwf"), "C.nwf", channel.ChannelId, null);
                service.TryAutoApplyChannelPackage(files.First(), Path.Combine(scope.Root, "C.nwf"), "C.nwf", channel.ChannelId, null);
                True(c.GetAll().All(item => item.Id != issue.Id), "An older creation cannot resurrect the deleted issue");
                Equal(sender.OriginDatabase, c.GetDeletedIssueTombstones().Single().OriginDatabase);
            });

            RunSqlite("Edited image IDs, primary order and deleted media converge across peers", scope =>
            {
                var keyA = Path.Combine(scope.Root, "A.nwf");
                var keyB = Path.Combine(scope.Root, "B.nwf");
                using var a = CreatePeerDatabase(scope.Root, "medA", keyA);
                using var b = CreatePeerDatabase(scope.Root, "medB", keyB);
                var channel = NewChannel(scope);
                using var pushA = PeerCoordinator(a, channel, keyA);
                using var pushB = PeerCoordinator(b, channel, keyB);
                var issue = new Issue("Media changes");
                a.Add(issue);
                using var bitmap = new Bitmap(2, 2);
                var images = new IssueImageService(a);
                var old = images.AddSnapshot(issue.Id, bitmap);
                var retained = images.AddSnapshot(issue.Id, bitmap);
                var attachments = new IssueAttachmentService(a);
                var source = Path.Combine(scope.Root, "delete.txt");
                File.WriteAllText(source, "attachment contents");
                var attachment = attachments.AddAttachment(issue.Id, source);
                True(pushA.PushPendingNow(), "Baseline was exported");
                Equal(1, pushB.PullPendingNow().AddedCount);
                Equal(retained.Id, b.GetIssueImages(issue.Id).First().Id);
                var staleFile = OneDriveSyncChannelStore.EnumerateOrderedPackageFiles(channel.FolderPath).Single();

                bitmap.SetPixel(0, 0, Color.Red);
                var edited = images.ReplaceImage(issue.Id, old, bitmap);
                True(edited != old.Id, "New content gets a new media ID");
                Equal(retained.Id, a.GetIssueImages(issue.Id).First().Id);
                images.ReorderImages(issue.Id, new[] { edited, retained.Id });
                attachments.RemoveAttachment(issue.Id, attachment);
                True(pushA.PushPendingNow(), "Media delta exported");
                var inbound = pushB.PullPendingNow();
                Equal(string.Empty, inbound.ErrorMessage ?? string.Empty);
                True(b.GetIssueImages(issue.Id).Select(image => image.Id).SequenceEqual(new[] { edited, retained.Id }), "Receiver primary order matches sender");
                Equal(0, b.GetIssueAttachments(issue.Id).Count);
                True(!File.Exists(new IssueImageService(b).GetImagePath(old)), "Old image file removed");
                Sync(b).TryAutoApplyChannelPackage(staleFile, keyB, "B.nwf", channel.ChannelId, null);
                Equal(2, b.GetIssueImages(issue.Id).Count);
                Equal(0, b.GetIssueAttachments(issue.Id).Count);
            });

            RunSqlite("Keep Local records resolution without absorbing comments and Merge Comments Only keeps issue fields", scope =>
            {
                var keyA = Path.Combine(scope.Root, "A.nwf");
                var keyB = Path.Combine(scope.Root, "B.nwf");
                using var a = CreatePeerDatabase(scope.Root, "confA", keyA);
                using var b = CreatePeerDatabase(scope.Root, "confB", keyB);
                var channel = NewChannel(scope);
                using var pushA = PeerCoordinator(a, channel, keyA);
                using var pushB = PeerCoordinator(b, channel, keyB);
                var issue = new Issue("Original");
                a.Add(issue);
                pushA.PushPendingNow();
                pushB.PullPendingNow();
                UpdateTitle(a, issue.Id, "Incoming title");
                b.AddComment(issue.Id, "Unpushed local change");
                UpdateTitle(b, issue.Id, "Local title");
                a.AddComment(issue.Id, "Incoming comment");
                True(pushA.PushPendingNow(), "Incoming conflict sent");
                var path = pushB.PullPendingNow().PendingConflictFiles.Single();
                var previous = b.GetAll().Single().UpdatedAtUtc;
                ResolvePeerConflict(b, keyB, channel.ChannelId, path, SyncResolutionDecision.KeepLocal);
                Equal("Local title", b.GetAll().Single().Title);
                Equal(1, b.GetComments(issue.Id).Count);
                True(b.GetAll().Single().UpdatedAtUtc > previous, "Local resolution can be pushed");
                Equal(0, pushB.PullPendingNow().PendingConflictFiles.Count);

                UpdateTitle(a, issue.Id, "Next incoming title");
                True(pushA.PushPendingNow(), "Second conflict sent");
                path = pushB.PullPendingNow().PendingConflictFiles.Single();
                ResolvePeerConflict(b, keyB, channel.ChannelId, path, SyncResolutionDecision.MergeCommentsOnly);
                Equal("Local title", b.GetAll().Single().Title);
                Equal(2, b.GetComments(issue.Id).Count);
            });

            RunSqlite("Incoming snapshot clears watchers, custom fields, viewpoint and pins and propagates a draft transition", scope =>
            {
                var keyA = Path.Combine(scope.Root, "A.nwf");
                var keyB = Path.Combine(scope.Root, "B.nwf");
                using var a = CreatePeerDatabase(scope.Root, "clearA", keyA);
                using var b = CreatePeerDatabase(scope.Root, "clearB", keyB);
                var channel = NewChannel(scope);
                using var coordA = PeerCoordinator(a, channel, keyA);
                using var coordB = PeerCoordinator(b, channel, keyB);
                var cf = new CustomFieldDefinition { Name = "Review stage" };
                a.SaveCustomFieldDefinitions(new[] { cf });
                var issue = new Issue("Clear", viewpointReference: Guid.NewGuid().ToString("D"), pinX: 1, pinY: 2, pinZ: 3,
                    pinMetersX: 1, pinMetersY: 2, pinMetersZ: 3, watchers: new[] { "Reviewer" },
                    customFieldValues: new Dictionary<Guid, string> { [cf.Id] = "Gate 1" },
                    elementRefs: new[] { new IssueElementRef { RevitElementId = 42 } });
                a.Add(issue);
                coordA.PushPendingNow();
                Equal(1, coordB.PullPendingNow().AddedCount);
                var cleared = new Issue(issue.Id, issue.Title, issue.Description, issue.Status, issue.Priority, issue.Assignee,
                    issue.CreatedAtUtc, DateTime.UtcNow, issue.SourceType, issue.SourceReference, null,
                    issueNumber: issue.IssueNumber);
                a.Update(cleared);
                cf.Name = "Review milestone";
                a.SaveCustomFieldDefinitions(new[] { cf });
                True(coordA.PushPendingNow(), "Cleared snapshot exported");
                Equal(1, coordB.PullPendingNow().UpdatedCount);
                var received = b.GetAll().Single();
                Equal(0, received.Watchers.Count);
                Equal(0, received.CustomFieldValues.Count);
                Equal(string.Empty, received.ViewpointReference);
                True(!received.HasPinMeters && !received.HasPinPosition && received.ElementRefs.Count == 0, "Spatial metadata cleared");
                Equal(cf.Name, b.GetCustomFieldDefinitions().Single().Name);

                cleared.SetPublished(false);
                a.Update(cleared);
                True(coordA.PushPendingNow(), "Visibility-only package exported");
                Equal(1, coordB.PullPendingNow().UpdatedCount);
                True(!b.GetAll().Single().IsPublished, "Peer moved the issue back to Draft");
            });

            RunSqlite("Channel compaction incorporates pending remote packages and blocks unresolved conflicts", scope =>
            {
                var keyA = Path.Combine(scope.Root, "A.nwf");
                var keyB = Path.Combine(scope.Root, "B.nwf");
                using var a = CreatePeerDatabase(scope.Root, "compactA", keyA);
                using var b = CreatePeerDatabase(scope.Root, "compactB", keyB);
                var channel = NewChannel(scope);
                using var coordA = PeerCoordinator(a, channel, keyA);
                using var coordB = PeerCoordinator(b, channel, keyB);
                var issue = new Issue("Teammate issue");
                b.Add(issue);
                True(coordB.PushPendingNow(), "Teammate delta is waiting in the channel");
                Equal(0, a.GetAll().Count);
                Equal(1, coordA.CompactChannel());
                Equal(issue.Id, a.GetAll().Single().Id);

                UpdateTitle(a, issue.Id, "Local edit");
                UpdateTitle(b, issue.Id, "Incoming edit");
                True(coordB.PushPendingNow(), "Another teammate delta is waiting");
                Throws<InvalidOperationException>(() => coordA.CompactChannel());
                var root = channel.FolderPath;
                Equal(1, Directory.GetFiles(Path.Combine(root, OneDriveSyncChannelStore.PackagesDirectoryName)).Length);
                Equal(1, Directory.GetFiles(Path.Combine(root, OneDriveSyncChannelStore.SnapshotsDirectoryName)).Length);
            });

            RunSqlite("Renumbered issue IDs and timestamps propagate over OneDrive", scope =>
            {
                var keyA = Path.Combine(scope.Root, "A.nwf");
                var keyB = Path.Combine(scope.Root, "B.nwf");
                using var a = CreatePeerDatabase(scope.Root, "numberA", keyA);
                using var b = CreatePeerDatabase(scope.Root, "numberB", keyB);
                var channel = NewChannel(scope);
                using var coordA = PeerCoordinator(a, channel, keyA);
                using var coordB = PeerCoordinator(b, channel, keyB);
                var first = new Issue("First");
                var second = new Issue("Second");
                a.Add(first);
                a.Add(second);
                coordA.PushPendingNow();
                Equal(2, coordB.PullPendingNow().AddedCount);
                new IssueImageService(a).DeleteIssue(first.Id);
                Equal(1, a.RenumberIssues());
                True(a.GetAll().Single().UpdatedAtUtc > coordA.Binding.LastPushWatermarkUtc.Value, "Renumber advances the delta timestamp");
                True(coordA.PushPendingNow(), "Renumber and deletion package exported");
                var pull = coordB.PullPendingNow();
                Equal(string.Empty, pull.ErrorMessage ?? string.Empty);
                Equal(1L, b.GetAll().Single().IssueNumber);
            });

            RunFiles("Team directory keeps channels isolated and concurrent self-registrations survive", scope =>
            {
                var oldPath = AppSettingsService.CustomSettingsFilePath;
                try
                {
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "directory-settings.xml");
                    var channelA = Path.Combine(scope.Root, "project-A");
                    var channelB = Path.Combine(scope.Root, "project-B");
                    Directory.CreateDirectory(channelA);
                    Directory.CreateDirectory(channelB);
                    Parallel.Invoke(
                        () => TeamDirectoryService.UpsertSelfFromNavisworks(new TeamMemberEntry { DisplayName = "Admin A" }, channelA, @"Domain\adminA", false),
                        () => TeamDirectoryService.UpsertSelfFromRevit(new TeamMemberEntry { DisplayName = "Reviewer A" }, channelA, @"Domain\reviewerA", false),
                        () => TeamDirectoryService.UpsertSelfFromNavisworks(new TeamMemberEntry { DisplayName = "Admin B" }, channelB, @"Domain\adminB", false));
                    Equal(2, TeamDirectoryService.Load(channelA).Members.Count);
                    Equal("Admin B", TeamDirectoryService.Load(channelB).Members.Single().DisplayName);
                    Equal(0, TeamDirectoryService.Load().Members.Count);
                    True(TeamDirectoryService.GetLocalCachePath(channelA) != TeamDirectoryService.GetLocalCachePath(channelB), "Per-project cache");
                    var admin = TeamDirectoryService.IsCurrentUserAdmin(null, channelB, @"Domain\adminB");
                    True(admin && RevitCoordinateMath.CanChangeStatusInRevit(IssueParticipantRole.None, admin) &&
                        RevitCoordinateMath.CanAttachMediaInRevit(IssueParticipantRole.None, admin), "Revit admin permissions match team directory");
                }
                finally { AppSettingsService.CustomSettingsFilePath = oldPath; }
            });

            RunSqlite("Activity uses the recorded creator and marks edits with an unread update badge", scope =>
            {
                var issue = new Issue("Activity", createdBy: "Recorded creator");
                scope.Database.Add(issue);
                UpdateTitle(scope.Database, issue.Id, "Activity edited");
                var events = scope.Database.GetRecentTeamActivity(2);
                Equal("Recorded creator", events.Single(item => item.Kind == TeamActivityKind.Created).Actor);
                var store = new ActivityReadStateStore("activity-fix", Path.Combine(scope.Root, "activity.xml"), DateTime.UtcNow.AddDays(-1));
                Equal(IssueUnreadBadgeKind.Updated, store.GetIssueBadge(issue.Id, events.Where(item => item.Kind == TeamActivityKind.Updated), Array.Empty<string>()));
            });

            RunFiles("Activity selection does not mark read on open and the popover counts off-screen unread", scope =>
            {
                var issues = Enumerable.Range(0, 40).Select(i => new Issue("Activity " + i)).ToArray();
                var now = DateTime.UtcNow;
                var events = issues.Select((issue, index) => new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(), IssueId = issue.Id, IssueTitle = issue.Title, Actor = "Peer",
                    Kind = TeamActivityKind.Updated, OccurredAtUtc = now.AddMinutes(-index)
                }).ToArray();
                var store = new ActivityReadStateStore("activity-fix-ui", Path.Combine(scope.Root, "activity.xml"), now.AddDays(-1));
                Exception failure = null;
                var sta = new Thread(() =>
                {
                    try
                    {
                        using var form = new TeamActivityForm(events, issues, store, Array.Empty<string>(), null, initialSelectedIssueId: issues[1].Id);
                        True(events.All(item => store.IsUnread(item, Array.Empty<string>())), "Opening or preselecting an issue does not acknowledge it");
                        var search = (System.Windows.Forms.TextBox)typeof(TeamActivityForm).GetField("_searchBox",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(form);
                        search.Text = "Activity 30";
                        True(store.IsUnread(events[30], Array.Empty<string>()), "Filtering does not acknowledge the first search result");
                        using var popover = new ActivityNotificationPopoverControl();
                        popover.Bind(events, issues, store, Array.Empty<string>());
                        Equal(30, popover.VisibleCardCount);
                        Equal(40, popover.UnreadCardCount);
                        foreach (var item in events.Take(30)) store.MarkIssueRead(item.IssueId);
                        popover.Bind(events, issues, store, Array.Empty<string>());
                        Equal(10, popover.UnreadCardCount);
                        popover.SimulateMarkAllRead();
                        Equal(0, popover.UnreadCardCount);
                        True(events.All(item => !store.IsUnread(item, Array.Empty<string>())), "Mark all covers off-screen activity");
                    }
                    catch (Exception error) { failure = error; }
                });
                sta.SetApartmentState(ApartmentState.STA);
                sta.Start();
                True(sta.Join(TimeSpan.FromSeconds(15)), "Activity form test completed");
                if (failure != null) throw failure;
            });

            RunPure("CloudSyncClient R2 Presigned DTO serialization and ResolvePackageBytes", () =>
            {
                var presignReqJson = CloudSyncClient.Serialize(new CloudPresignRequestDto
                {
                    ProjectId = "prj-t5c",
                    BuildingId = "bld-t5c",
                    PackageId = "pkg-1",
                    Client = "navisworks"
                });
                True(presignReqJson.Contains("\"projectId\":\"prj-t5c\""), "Presign projectId serialized");
                True(presignReqJson.Contains("\"client\":\"navisworks\""), "Presign client serialized");

                var presignResp = CloudSyncClient.TryDeserialize<CloudPresignResponseDto>(
                    "{\"ok\":true,\"mode\":\"r2\",\"packageId\":\"pkg-1\",\"storageKey\":\"bimsync-packages/prj-t5c/bld-t5c/pkg-1.bimsync\",\"uploadUrl\":\"https://example.r2.cloudflarestorage.com/put\"}");
                True(presignResp != null && presignResp.Ok, "Presign response ok");
                Equal("r2", presignResp.Mode);
                Equal("bimsync-packages/prj-t5c/bld-t5c/pkg-1.bimsync", presignResp.StorageKey);

                var pushJson = CloudSyncClient.Serialize(new CloudPushRequestDto
                {
                    ProjectId = "prj-t5c",
                    BuildingId = "bld-t5c",
                    PackageId = "pkg-1",
                    PackageBase64 = string.Empty,
                    StorageProvider = "r2",
                    StorageKey = "bimsync-packages/prj-t5c/bld-t5c/pkg-1.bimsync",
                    ByteSize = 11250000
                });
                True(pushJson.Contains("\"storageProvider\":\"r2\""), "Push carries storageProvider r2");
                True(pushJson.Contains("\"byteSize\":11250000"), "Push carries byteSize");

                var sampleBytes = new byte[] { 80, 75, 3, 4 };
                var inlinePkg = CloudSyncClient.TryDeserialize<CloudPullPackageDto>(
                    "{\"packageId\":\"pkg-2\",\"storageProvider\":\"inline\",\"packageBase64\":\"" + Convert.ToBase64String(sampleBytes) + "\"}");
                var resolved = CloudSyncClient.ResolvePackageBytes(inlinePkg);
                True(resolved != null && resolved.SequenceEqual(sampleBytes), "Inline base64 resolves cleanly");

                var emptyPkg = new CloudPullPackageDto { PackageId = "pkg-empty" };
                True(CloudSyncClient.ResolvePackageBytes(emptyPkg) == null, "Empty pull package returns null");
            });

            RunPure("CloudPullWatermarkTracker halts watermark on transient failure and ignores ServerTimeUtc until clean", () =>
            {
                var t0 = new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);
                var t1 = t0.AddMinutes(5);
                var t2 = t0.AddMinutes(10);
                var t3 = t0.AddMinutes(15);
                var srv = t0.AddMinutes(20);

                var tracker = new CloudPullWatermarkTracker(t0);
                tracker.RecordSuccess(t1);
                Equal(t1, tracker.CurrentWatermarkUtc);

                // Package 2 fails temporarily -> watermark must remain at t1 even if package 3 or ServerTimeUtc is newer
                tracker.RecordFailure("pkg-2", "Simulated SQLite lock");
                tracker.RecordSuccess(t3);
                tracker.FinalizeWithServerTime(srv);

                True(tracker.HasFailure, "Tracker records failure");
                Equal("pkg-2", tracker.FailedPackageIds.Single());
                Equal(t1, tracker.CurrentWatermarkUtc);

                // Clean cycle with all successes advances to ServerTimeUtc
                var cleanTracker = new CloudPullWatermarkTracker(t1);
                cleanTracker.RecordSuccess(t2);
                cleanTracker.RecordSuccess(t3);
                cleanTracker.FinalizeWithServerTime(srv);
                True(!cleanTracker.HasFailure, "Clean tracker has no failure");
                Equal(srv, cleanTracker.CurrentWatermarkUtc);
            });

            RunSqlite("Cloud Sync HasRecordedSyncPackage identifies local exports for pre-download dedup", scope =>
            {
                scope.Database.Add(new Issue("Revit Cloud Issue", "Test", IssueStatus.Open, IssuePriority.Normal, "Coordinator"));
                var pkgPath = Path.Combine(scope.Root, "cloud_self_check.bimsync");
                var sync = Sync(scope.Database);
                var manifest = sync.ExportPackage(
                    pkgPath,
                    SyncExportScope.AllPublished,
                    null,
                    null,
                    includeImages: false,
                    includeAttachments: false,
                    includeTombstones: false,
                    modelDisplayName: Path.GetFileName(scope.ModelKey),
                    modelKey: scope.ModelKey,
                    channelId: null,
                    coordinateMode: CoordinateSystemMode.Shared);

                True(scope.Database.HasRecordedSyncPackage(manifest.PackageId), "Local export PackageId is recorded in SyncHistoryLog");
                True(!scope.Database.HasRecordedSyncPackage(Guid.NewGuid()), "Random remote PackageId is not recorded locally");
                True(!scope.Database.HasRecordedSyncPackage(Guid.Empty), "Empty Guid returns false");
            });
        }

        private static OneDriveSyncBinding NewBinding(Guid databaseId, string folder) => new OneDriveSyncBinding
        {
            DatabaseId = databaseId.ToString("D"), FolderPath = folder, ChannelId = Guid.NewGuid(), AutoSyncEnabled = false
        };

        private static OneDriveSyncBinding NewChannel(Scope scope)
        {
            var folder = Path.Combine(scope.Root, "channel");
            var metadata = OneDriveSyncChannelStore.CreateOrOpenChannel(folder, "Release test", CoordinateSystemMode.Shared, "Fixture");
            return new OneDriveSyncBinding { FolderPath = folder, ChannelId = metadata.ChannelId, AutoSyncEnabled = false };
        }

        private static OneDriveAutoSyncCoordinator PeerCoordinator(IssueDatabase database, OneDriveSyncBinding binding, string key) =>
            new OneDriveAutoSyncCoordinator(database, Sync(database), binding, key, Path.GetFileName(key), null, false);

        private static void UpdateTitle(IssueDatabase database, Guid id, string title)
        {
            var issue = database.GetAll().Single(item => item.Id == id);
            issue.Update(title, issue.Description, issue.Status, issue.Priority, issue.Assignee, issue.DueDate);
            database.Update(issue);
        }

        private static void ResolvePeerConflict(IssueDatabase database, string modelKey, Guid channel, string path, SyncResolutionDecision decision)
        {
            var sync = Sync(database);
            var analysis = sync.AnalyzePackage(path, modelKey, Path.GetFileName(modelKey), channel);
            try
            {
                var conflict = analysis.Items.Single(item => item.Kind == SyncItemActionKind.Conflict);
                conflict.Included = true;
                conflict.Decision = decision;
                sync.ApplyMerge(analysis);
            }
            finally { IssueSyncService.CleanupAnalysis(analysis); }
        }
    }
}
