using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunCrossSystemPhase2Round5Tests()
        {
            RunSqlite("R15 Web Cloud tombstones delete, reserve missing sources, and block replay", scope =>
            {
                var sync = Sync(scope.Database);
                var victim = Phase1SeedIssue(scope);
                var missingId = Guid.NewGuid();
                var source = SourceIdentity.Clash(Guid.NewGuid(), Guid.NewGuid(), group: true);
                var deletedAt = victim.UpdatedAtUtc.AddSeconds(-1);
                var stamp = deletedAt.ToString("o", CultureInfo.InvariantCulture);
                var tombstones = $@"<Tombstones>
                    <DeletedIssue id=""{victim.Id:D}"" deletedAtUtc=""{stamp}"" deletedBy=""Web Admin"" />
                    <DeletedIssue id=""{missingId:D}"" deletedAtUtc=""{stamp}"" deletedBy=""Web Admin""
                      sourceType=""Clash"" sourceReference=""{source}"" />
                  </Tombstones>";
                var pkg = WriteWebCloudFixture(scope.Root, "web-delete.bimsync", Guid.NewGuid(),
                    Phase1BuildingId, string.Empty, tombstones);
                var applied = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, null, analysis =>
                {
                    True(analysis.IsCloudChannelPeer, "Same building shares Cloud tombstones");
                    Equal(2, analysis.Items.Count(item => item.Kind == SyncItemActionKind.DeletedTombstone
                        && item.Decision == SyncResolutionDecision.DeleteLocal));
                });
                Equal(1, applied.Merge.DeletedCount);
                Equal(0, scope.Database.GetAll().Count);
                var recorded = scope.Database.GetDeletedIssueTombstones();
                Equal(2, recorded.Count);
                Equal("Web Admin", recorded.Single(t => t.IssueId == victim.Id).DeletedBy);
                Equal(deletedAt.Ticks / TimeSpan.TicksPerMillisecond,
                    recorded.Single(t => t.IssueId == victim.Id).DeletedAtUtc.Ticks / TimeSpan.TicksPerMillisecond);
                Equal(source, recorded.Single(t => t.IssueId == missingId).SourceReference);
                Equal(missingId, scope.Database.FindDeletedSourceTombstone(IssueSourceType.Clash, source).IssueId);

                var replay = WritePhase1Package(scope.Root, "old-issue.bimsync", Guid.NewGuid(), Phase1BuildingId,
                    Phase1IssueXml(victim.Id, "Open", "Somchai", victim.UpdatedAtUtc, string.Empty));
                Equal(0, Phase1CloudApply(sync, scope, replay, Phase1BuildingId, null).Merge.AddedCount);
                Equal(0, scope.Database.GetAll().Count);
            });

            RunSqlite("R15 Cloud visibility applies explicitly and preserves Draft for legacy packages", scope =>
            {
                var sync = Sync(scope.Database);
                var issue = Phase1SeedIssue(scope);
                var basis = scope.Database.GetAll().Single().UpdatedAtUtc;

                void Apply(string file, bool? published, string status, int step)
                {
                    const string visibility = "<IsPublished>true</IsPublished>";
                    var xml = Phase1IssueXml(issue.Id, status, "Somchai", basis.AddMinutes(step), string.Empty)
                        .Replace(visibility, published == null ? string.Empty : $"<IsPublished>{published.Value.ToString().ToLowerInvariant()}</IsPublished>");
                    var pkg = WritePhase1Package(scope.Root, file, Guid.NewGuid(), Phase1BuildingId, xml);
                    var outcome = Phase1CloudApply(sync, scope, pkg, Phase1BuildingId, basis.AddMinutes(step - 1), analysis =>
                        Equal(published.HasValue, analysis.Manifest.Issues.Single().HasIsPublished));
                    Equal(1, outcome.Merge.UpdatedCount);
                }

                Apply("draft.bimsync", false, "Open", 1);
                True(!scope.Database.GetAll().Single().IsPublished, "Web change withdrew the issue");
                Apply("legacy.bimsync", null, "InProgress", 2);
                var legacy = scope.Database.GetAll().Single();
                Equal(IssueStatus.InProgress, legacy.Status);
                True(!legacy.IsPublished, "Legacy update preserves Draft");
                Apply("publish.bimsync", true, "InProgress", 3);
                True(scope.Database.GetAll().Single().IsPublished, "Explicit remote Publish is applied");
            });

            RunSqlite("R15 Cloud export includes withdrawn issues and keeps local-only drafts private", scope =>
            {
                var sync = Sync(scope.Database);
                var withdrawn = Phase1SeedIssue(scope);
                var localDraft = new Issue("Local draft", isPublished: false);
                scope.Database.Add(localDraft);
                var since = withdrawn.UpdatedAtUtc.AddSeconds(-1);
                withdrawn.SetPublished(false);
                scope.Database.Update(withdrawn);

                var output = Path.Combine(scope.Root, "withdrawn.bimsync");
                sync.ExportPackage(output, SyncExportScope.IncrementalDelta, null, since,
                    includeImages: false, includeAttachments: false, includeTombstones: true,
                    modelDisplayName: "TestModel.nwf", modelKey: scope.ModelKey, channelId: Phase1BuildingId, isCloudChannel: true);
                var analysis = sync.AnalyzePackage(output, scope.ModelKey, "TestModel.nwf", Phase1BuildingId, isCloudChannel: true);
                try
                {
                    var exported = analysis.Manifest.Issues.Single();
                    Equal(withdrawn.Id, exported.Issue.Id);
                    True(exported.HasIsPublished && !exported.Issue.IsPublished, "Withdrawal has an explicit Draft value");
                    Equal(0, analysis.Manifest.Tombstones.Count);
                    Equal(0, analysis.Manifest.HiddenIssues.Count);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                }
            });

            RunPure("R16 unlinked restore is a no-op", () =>
            {
                var settings = new AppSettings();
                settings.UpsertCloudSyncBinding(Round3Cloud(true));
                var result = SyncTransportPolicy.PrepareBackupRestore(settings, Guid.NewGuid(), "unlinked", resetWatermarks: true);
                True(!result.CloudBindingReset && !result.OneDriveBindingReset && !result.AutoSyncPaused, "No matching bindings");
                True(settings.CloudSyncBindings.Single().AutoSyncEnabled, "Other auto sync stays enabled");
            });

            RunFiles("R16 real backup restore resets only its own persisted Cloud and OneDrive watermarks", scope =>
            {
                var savedPath = AppSettingsService.CustomSettingsFilePath;
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "restore-settings.xml");
                try
                {
                    var id = scope.Database.Owner.DatabaseId;
                    var hash = scope.Database.ModelKeyHash;
                    var retained = DateTime.UtcNow.Date;
                    var settings = new AppSettings();
                    settings.UpsertCloudSyncBinding(new CloudSyncBinding {
                        DatabaseId = id.ToString("D"), ModelKeyHash = hash, AutoSyncEnabled = true,
                        ApiBaseUrl = "https://portal.example.test", ProjectId = "active", BuildingId = "active",
                        LastPullWatermarkUtc = retained, LastPushWatermarkUtc = retained
                    });
                    var otherCloud = Round3Cloud(true);
                    otherCloud.LastPullWatermarkUtc = retained;
                    otherCloud.LastPushWatermarkUtc = retained;
                    settings.UpsertCloudSyncBinding(otherCloud);
                    var oneDrive = Round3OneDrive(true);
                    settings.UpsertOneDriveBinding(oneDrive);
                    settings.UpsertOneDriveBinding(new OneDriveSyncBinding {
                        DatabaseId = id.ToString("D"), ModelKeyHash = hash, FolderPath = scope.Root,
                        ChannelId = Guid.NewGuid(), LastPushWatermarkUtc = retained
                    });
                    AppSettingsService.Save(settings);

                    var archived = new Issue("Archived issue");
                    scope.Database.Add(archived);
                    var backup = Path.Combine(scope.Root, "before-edit.bimbackup");
                    scope.Backups.CreateBackup(backup);
                    scope.Database.Add(new Issue("After backup"));

                    var baseline = AppSettingsService.Load();
                    var paused = baseline.Clone();
                    True(SyncTransportPolicy.PrepareBackupRestore(paused, id, hash, resetWatermarks: false).AutoSyncPaused,
                        "Active Cloud auto sync is paused");
                    AppSettingsService.Save(paused, baseline);
                    Equal(retained, AppSettingsService.Load().FindCloudSyncBinding(id, hash).LastPullWatermarkUtc);
                    True(File.Exists(scope.Backups.RestoreBackup(backup)), "Restore created the safety archive");
                    Equal(archived.Id, scope.Database.GetAll().Single().Id);

                    baseline = AppSettingsService.Load();
                    var reset = baseline.Clone();
                    var result = SyncTransportPolicy.PrepareBackupRestore(reset, id, hash, resetWatermarks: true);
                    True(result.CloudBindingReset && result.OneDriveBindingReset, "Both matching bindings are reset");
                    AppSettingsService.Save(reset, baseline);
                    var persisted = AppSettingsService.Load();
                    var cloud = persisted.FindCloudSyncBinding(id, hash);
                    True(cloud.LastPullWatermarkUtc == null && cloud.LastPushWatermarkUtc == null && !cloud.AutoSyncEnabled,
                        "Cloud cursors clear and mode stays manual on disk");
                    True(persisted.FindOneDriveBinding(id, hash).LastPushWatermarkUtc == null, "OneDrive cursor clears");
                    Equal(retained, persisted.FindCloudSyncBinding(Round3DatabaseId, "model-r4").LastPullWatermarkUtc);
                    Equal(retained, persisted.FindCloudSyncBinding(Round3DatabaseId, "model-r4").LastPushWatermarkUtc);
                    Equal(oneDrive.LastPushWatermarkUtc, persisted.FindOneDriveBinding(Round3DatabaseId, "model-r4").LastPushWatermarkUtc);
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = savedPath;
                }
            });
        }
    }
}
