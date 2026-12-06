using System;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    /// <summary>
    /// Cross-System Risk Roadmap Phase 2 / Round 3 regressions: R4 (Cloud Sync and OneDrive Channel
    /// must never both run background auto-sync for the same database).
    /// </summary>
    internal static partial class Program
    {
        private static readonly Guid Round3DatabaseId = new Guid("3c3c3c3c-0000-4000-8000-000000000004");

        private static CloudSyncBinding Round3Cloud(bool autoSync, bool configured = true)
        {
            return new CloudSyncBinding
            {
                DatabaseId = Round3DatabaseId.ToString("D"),
                ModelKeyHash = "model-r4",
                ApiBaseUrl = configured ? "https://portal.example.test" : string.Empty,
                ProjectId = "proj-r4",
                BuildingId = "bldg-r4",
                AutoSyncEnabled = autoSync
            };
        }

        private static OneDriveSyncBinding Round3OneDrive(bool autoSync, string folder = @"C:\OneDrive\Channel", Guid? channelId = null)
        {
            return new OneDriveSyncBinding
            {
                DatabaseId = Round3DatabaseId.ToString("D"),
                ModelKeyHash = "model-r4",
                ChannelId = channelId ?? new Guid("3c3c3c3c-0000-4000-8000-0000000000cc"),
                FolderPath = folder,
                AutoSyncEnabled = autoSync,
                LastPushWatermarkUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)
            };
        }

        private static void RunCrossSystemPhase2Round3Tests()
        {
            RunPure("Cloud-first UI exposes OneDrive through a configured binding or the advanced setting", () =>
            {
                var settings = new AppSettings();
                True(!SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings, null), "Cloud-first default");
                True(!SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings, Round3OneDrive(false, folder: "")), "incomplete binding");
                True(SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings, Round3OneDrive(false)), "connected manual binding");
                settings.ShowLegacyOneDriveSync = true;
                True(SyncTransportPolicy.ShouldShowLegacyOneDriveUi(settings.Clone(), null), "advanced preference survives cloning");
            });

            RunFiles("Cloud-first settings retain the old XML default and serialize both explicit values", scope =>
            {
                var previous = AppSettingsService.CustomSettingsFilePath;
                try
                {
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "legacy-ui.xml");
                    File.WriteAllText(AppSettingsService.CustomSettingsFilePath, "<Settings><Language>English</Language></Settings>");
                    var settings = AppSettingsService.Load();
                    True(!settings.ShowLegacyOneDriveSync, "old settings file uses Cloud-first default");
                    foreach (var value in new[] { true, false })
                    {
                        settings.ShowLegacyOneDriveSync = value;
                        AppSettingsService.Save(settings);
                        Equal(value, AppSettingsService.Load().ShowLegacyOneDriveSync);
                    }
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = previous;
                }
            });

            RunFiles("Cloud team cache replaces the roster by email and retains only machine-local bindings", scope =>
            {
                var previous = AppSettingsService.CustomSettingsFilePath;
                try
                {
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "team-cache.xml");
                    var binding = Round3Cloud(false);
                    var scopeKey = TeamDirectoryService.GetDirectoryScope(binding);
                    var otherBuilding = binding.Clone();
                    otherBuilding.BuildingId = "other-building";
                    Equal(scopeKey, TeamDirectoryService.GetDirectoryScope(otherBuilding));
                    var otherProject = binding.Clone();
                    otherProject.ProjectId = "other-project";
                    var oldChannel = Path.Combine(scope.Root, "old-channel");
                    Directory.CreateDirectory(oldChannel);
                    File.WriteAllText(Path.Combine(oldChannel, TeamDirectoryService.DirectoryFileName),
                        TeamDirectoryService.SerializeJson(new TeamDirectoryDocument
                        {
                            Members = { new TeamMemberEntry { Email = "invited@example.test", DisplayName = "Legacy remote", WindowsUser = @"ONE_DRIVE\other" } }
                        }));

                    File.WriteAllText(TeamDirectoryService.GetLocalCachePath(), TeamDirectoryService.SerializeJson(new TeamDirectoryDocument
                    {
                        Members =
                        {
                            new TeamMemberEntry { Email = "person@example.test", DisplayName = "Old name", WindowsUser = @"PC\local" },
                            new TeamMemberEntry { Email = "removed@example.test", DisplayName = "Local only", WindowsUser = @"PC\old" }
                        }
                    }));
                    var roster = new TeamDirectoryDocument
                    {
                        CloudSchemaReady = true,
                        Members =
                        {
                            new TeamMemberEntry { Email = "PERSON@example.test", DisplayName = "Profile name", WindowsUser = @"REMOTE\wrong", Role = "Coordinator" },
                            new TeamMemberEntry { Email = "person@example.test", DisplayName = "Duplicate" },
                            new TeamMemberEntry { Email = "removed@example.test", DisplayName = "Soon removed" },
                            new TeamMemberEntry { Email = "invited@example.test", DisplayName = "New invite", WindowsUser = @"REMOTE\other" }
                        },
                        RolePresets = { new RoleDirectoryEntry("Project", "Coordinator", "Digital", true, "BIM") },
                        AutoAssignRules = { new ClashAutoAssignRule { Id = "rule", Pattern = "MEP", Assignee = "Profile name" } }
                    };
                    TeamDirectoryService.ApplyCloudTeamDirectory(binding, roster, oldChannel);
                    roster.Members.RemoveAt(2);
                    TeamDirectoryService.ApplyCloudTeamDirectory(binding, roster);

                    var cache = TeamDirectoryService.Load(scopeKey);
                    Equal(2, cache.Members.Count);
                    var member = cache.Members.Single(m => m.Email == "person@example.test");
                    Equal("Profile name", member.DisplayName);
                    Equal("Coordinator", member.Role);
                    Equal(@"PC\local", member.WindowsUser);
                    Equal("", cache.Members.Single(m => m.Email == "invited@example.test").WindowsUser);
                    Equal(0, TeamDirectoryService.Load(TeamDirectoryService.GetDirectoryScope(otherProject)).Members.Count);
                    True(TeamDirectoryService.Load().Members.Any(m => m.Email == "removed@example.test"), "global local roster is preserved");
                    Equal("BIM", cache.RolePresets.Single().DisciplineCode);
                    Equal("rule", cache.AutoAssignRules.Single().Id);
                    True(cache.CloudSchemaReady, "schema marker persists");
                    roster.AutoAssignRules.Clear();
                    TeamDirectoryService.ApplyCloudTeamDirectory(binding, roster);
                    Equal(0, TeamDirectoryService.Load(scopeKey).AutoAssignRules.Count);
                    True(!TeamDirectoryService.SerializeJson(cache, binding.ProjectId).Contains("winUser"), "machine identity stays out of the Cloud payload");
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = previous;
                }
            });

            RunPure("R4 dual auto-sync is detected and resolved: Cloud keeps auto, OneDrive becomes manual", () =>
            {
                var cloud = Round3Cloud(true);
                var oneDrive = Round3OneDrive(true);
                True(SyncTransportPolicy.HasDualAutoSyncConflict(cloud, oneDrive), "Both auto-sync transports conflict");

                var resolution = SyncTransportPolicy.ResolveActiveAutoSyncConflict(cloud, oneDrive);
                True(resolution.ConflictResolved, "Conflict reported as resolved");
                True(resolution.Cloud.AutoSyncEnabled, "Cloud Sync keeps background auto-sync");
                True(!resolution.OneDrive.AutoSyncEnabled, "OneDrive Channel downgraded to manual-only");
                Equal(oneDrive.ChannelId, resolution.OneDrive.ChannelId);
                Equal(oneDrive.FolderPath, resolution.OneDrive.FolderPath);
                Equal(oneDrive.LastPushWatermarkUtc, resolution.OneDrive.LastPushWatermarkUtc);
                True(oneDrive.AutoSyncEnabled && cloud.AutoSyncEnabled, "Inputs are not mutated");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(resolution.Cloud, resolution.OneDrive), "Resolved pair no longer conflicts");
            });

            RunPure("R4 one auto + one manual / disconnected / unconfigured transport is not a conflict", () =>
            {
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(true), Round3OneDrive(false)), "Cloud auto + OneDrive manual");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(false), Round3OneDrive(true)), "Cloud manual + OneDrive auto");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(true), Round3OneDrive(true, folder: string.Empty)), "OneDrive without folder is disconnected");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(true), Round3OneDrive(true, channelId: Guid.Empty)), "OneDrive without channel is disconnected");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(true, configured: false), Round3OneDrive(true)), "Unconfigured Cloud binding");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(null, Round3OneDrive(true)), "No Cloud binding");
                True(!SyncTransportPolicy.HasDualAutoSyncConflict(Round3Cloud(true), null), "No OneDrive binding");

                var cloud = Round3Cloud(true);
                var manual = Round3OneDrive(false);
                var resolution = SyncTransportPolicy.ResolveActiveAutoSyncConflict(cloud, manual);
                True(!resolution.ConflictResolved, "Nothing to resolve");
                True(ReferenceEquals(cloud, resolution.Cloud) && ReferenceEquals(manual, resolution.OneDrive), "Unchanged inputs are passed through");
            });

            RunPure("R4 startup enforcement rewrites persisted settings with both auto-syncs on", () =>
            {
                var settings = new AppSettings();
                settings.UpsertCloudSyncBinding(Round3Cloud(true));
                settings.UpsertOneDriveBinding(Round3OneDrive(true));

                var first = SyncTransportPolicy.EnforceSingleAutoSyncTransport(settings, Round3DatabaseId, "model-r4");
                True(first.ConflictResolved, "Persisted dual auto-sync resolved on startup");
                True(settings.FindCloudSyncBinding(Round3DatabaseId, "model-r4").AutoSyncEnabled, "Stored Cloud binding stays auto");
                var storedOneDrive = settings.FindOneDriveBinding(Round3DatabaseId, "model-r4");
                True(!storedOneDrive.AutoSyncEnabled, "Stored OneDrive binding is now manual");
                Equal(1, settings.OneDriveSyncBindings.Count);

                var second = SyncTransportPolicy.EnforceSingleAutoSyncTransport(settings, Round3DatabaseId, "model-r4");
                True(!second.ConflictResolved, "Enforcement is idempotent (no repeated notice)");
                True(!SyncTransportPolicy.EnforceSingleAutoSyncTransport(null, Round3DatabaseId, "model-r4").ConflictResolved, "Null settings are a no-op");
            });

            RunPure("R4 stale coordinator persists keep the stored manual mode; connect-time switch prompt rules", () =>
            {
                var settings = new AppSettings();
                settings.UpsertOneDriveBinding(Round3OneDrive(false));
                settings.UpsertCloudSyncBinding(Round3Cloud(false));

                var staleOneDrive = Round3OneDrive(true);
                staleOneDrive.LastPushWatermarkUtc = new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);
                SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, staleOneDrive);
                True(!staleOneDrive.AutoSyncEnabled, "Running OneDrive coordinator cannot re-enable auto-sync");
                Equal(new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc), staleOneDrive.LastPushWatermarkUtc);

                var otherChannel = Round3OneDrive(true, channelId: Guid.NewGuid());
                SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, otherChannel);
                True(otherChannel.AutoSyncEnabled, "A newly connected channel keeps its chosen mode");

                var staleCloud = Round3Cloud(true);
                SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, staleCloud);
                True(!staleCloud.AutoSyncEnabled, "Running Cloud coordinator cannot re-enable auto-sync");

                var retargeted = Round3Cloud(true);
                retargeted.BuildingId = "bldg-other";
                SyncTransportPolicy.PreserveStoredAutoSyncMode(settings, retargeted);
                True(retargeted.AutoSyncEnabled, "A different Cloud target keeps its chosen mode");

                True(SyncTransportPolicy.RequiresSwitchToManual(SyncTransportKind.Cloud, true, null, Round3OneDrive(true)), "Cloud auto over OneDrive auto prompts");
                True(SyncTransportPolicy.RequiresSwitchToManual(SyncTransportKind.OneDrive, true, Round3Cloud(true), null), "OneDrive auto over Cloud auto prompts");
                True(!SyncTransportPolicy.RequiresSwitchToManual(SyncTransportKind.Cloud, false, null, Round3OneDrive(true)), "Manual Cloud connect never prompts");
                True(!SyncTransportPolicy.RequiresSwitchToManual(SyncTransportKind.OneDrive, true, Round3Cloud(false), null), "Manual Cloud does not block OneDrive auto");
                True(!SyncTransportPolicy.RequiresSwitchToManual(SyncTransportKind.Cloud, true, null, Round3OneDrive(true, folder: string.Empty)), "Disconnected OneDrive does not block Cloud auto");
            });
        }
    }
}
